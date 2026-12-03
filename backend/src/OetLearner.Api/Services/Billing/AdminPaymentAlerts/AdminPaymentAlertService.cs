using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing.AdminPaymentAlerts;

/// <summary>
/// Admin payment alerts (ads funnel spec 1 Dec 2026, docs/ADS-FUNNEL-2026-12-01.md section 1). Events are found by SCANNING
/// <c>ManualPaymentRequests</c> and <c>PaymentTransactions</c>, never by hooks in the payment code, and each event writes one
/// <see cref="AdminPaymentAlert"/> per channel under a unique dedupe key, so webhook retries, re-scans and several API
/// processes never send twice. E-mail goes only to <see cref="AdminPaymentAlertRecipients.Email"/>.
/// </summary>
public sealed class AdminPaymentAlertService(
    LearnerDbContext db,
    AdminPaymentAlertComposer composer,
    IEmailSender email,
    IRuntimeSettingsProvider runtimeSettings,
    IHttpClientFactory httpClients,
    NotificationService notifications,
    ILogger<AdminPaymentAlertService> log)
{
    public const string WhatsAppHttpClientName = "admin-payment-alerts-whatsapp";

    /// <summary>A row claimed this long ago and never finished is marked failed ("unconfirmed") and never re-sent automatically.</summary>
    public static readonly TimeSpan StaleSendingAfter = TimeSpan.FromMinutes(15);

    private const string WatermarkKey = "watermark";
    private const int MaxEventsPerScan = 100;

    private static readonly string[] PendingReceiptStatuses = ["pending", "needs_review"];
    private static readonly string[] ApprovedStatuses = ["approved", "paid"];
    private static readonly string[] PurchaseTransactionTypes = ["subscription_payment", "one_time_purchase", "wallet_top_up"];

    private sealed record PendingEvent(string EventKey, string Kind, DateTimeOffset At, Func<Task<AdminPaymentAlertContent>> Compose);

    /// <summary>
    /// True when <paramref name="row"/> is a corrected file for an order whose earlier receipt the support mailbox was ALREADY told
    /// about (owner QA 2 Dec 2026): a correction is not a second payment, so it sends no second e-mail. The admin still sees it
    /// in the app and in the pending queue, and its own SLA reminders still run. A first receipt is never suppressed.
    /// </summary>
    private async Task<bool> ReplacesAlertedReceiptAsync(ManualPaymentRequest row, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(row.QuoteId)) return false;
        var replaced = await db.ManualPaymentRequests.AsNoTracking()
            .Where(r => r.UserId == row.UserId && r.QuoteId == row.QuoteId && r.Id != row.Id
                && r.Status == "cancelled" && r.AdminNotes == ManualPaymentService.SupersededNote)
            .Select(r => r.Id)
            .ToListAsync(ct);
        foreach (var id in replaced)
        {
            var prefix = $"receipt:{id}";
            if (await db.AdminPaymentAlerts.AsNoTracking().AnyAsync(a => a.DedupeKey.StartsWith(prefix), ct)) return true;
        }

        return false;
    }

    // ── Scan ─────────────────────────────────────────────────────────

    /// <summary>Finds new payment events and queues their alerts. Returns how many events were queued.</summary>
    public async Task<int> ScanAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var watermark = await EnsureWatermarkAsync(now, ct);
        var lookBack = now.AddHours(-Tunables.PaymentAlertsLookBackHours.Value);
        var since = watermark > lookBack ? watermark : lookBack;

        // Every alert of an event in the window was created after the event itself, so this set covers the whole window.
        var known = (await db.AdminPaymentAlerts.AsNoTracking()
                .Where(a => a.CreatedAt >= since)
                .Select(a => a.DedupeKey)
                .ToListAsync(ct))
            .Select(EventKeyOf)
            .ToHashSet(StringComparer.Ordinal);

        var events = new List<PendingEvent>();

        // (a) a learner uploaded a receipt.
        var submitted = await db.ManualPaymentRequests.AsNoTracking()
            .Where(r => r.Kind == PaymentProofKinds.LearnerUpload && r.SubmittedAt >= since && PendingReceiptStatuses.Contains(r.Status))
            .OrderBy(r => r.SubmittedAt)
            .Take(MaxEventsPerScan)
            .ToListAsync(ct);
        foreach (var row in submitted)
        {
            var key = $"receipt:{row.Id}";
            if (!known.Contains(key) && !await ReplacesAlertedReceiptAsync(row, ct))
                events.Add(new(key, AdminPaymentAlertKinds.ReceiptSubmitted, row.SubmittedAt,
                    () => composer.ForManualRequestAsync(row, AdminPaymentAlertKinds.ReceiptSubmitted, null, now, ct)));
        }

        // (b) an admin approved or rejected a receipt.
        var decided = await db.ManualPaymentRequests.AsNoTracking()
            .Where(r => r.Kind == PaymentProofKinds.LearnerUpload && r.ReviewedAt != null && r.ReviewedAt >= since
                && (ApprovedStatuses.Contains(r.Status) || r.Status == "rejected"))
            .OrderBy(r => r.ReviewedAt)
            .Take(MaxEventsPerScan)
            .ToListAsync(ct);
        foreach (var row in decided)
        {
            var approved = ApprovedStatuses.Contains(row.Status);
            var key = approved
                ? $"decision:{row.Id}:approved"
                : $"decision:{row.Id}:rejected:{row.ReviewedAt!.Value.UtcTicks}";
            var kind = approved ? AdminPaymentAlertKinds.ReceiptApproved : AdminPaymentAlertKinds.ReceiptRejected;
            if (!known.Contains(key))
                events.Add(new(key, kind, row.ReviewedAt!.Value, () => composer.ForManualRequestAsync(row, kind, null, now, ct)));
        }

        // (c) an online gateway confirmed a payment.
        var paid = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.Status == "completed" && t.Gateway != "manual" && t.Amount > 0m
                && PurchaseTransactionTypes.Contains(t.TransactionType) && t.UpdatedAt >= since)
            .OrderBy(t => t.UpdatedAt)
            .Take(MaxEventsPerScan)
            .ToListAsync(ct);
        foreach (var tx in paid)
        {
            var key = $"paid:{tx.Id:N}";
            if (!known.Contains(key))
                events.Add(new(key, AdminPaymentAlertKinds.PaymentConfirmed, tx.UpdatedAt, () => composer.ForTransactionAsync(tx, ct)));
        }

        // (d) a receipt is still waiting past the SLA.
        var sla = TimeSpan.FromMinutes(Tunables.PaymentAlertsSlaMinutes.Value);
        var repeat = Tunables.PaymentAlertsRepeatMinutes.Value;
        var maxReminders = Tunables.PaymentAlertsMaxReminders.Value;
        var overdueBefore = now - sla;
        var overdue = await db.ManualPaymentRequests.AsNoTracking()
            .Where(r => r.Kind == PaymentProofKinds.LearnerUpload && PendingReceiptStatuses.Contains(r.Status)
                && r.SubmittedAt >= since && r.SubmittedAt <= overdueBefore)
            .OrderBy(r => r.SubmittedAt)
            .Take(MaxEventsPerScan)
            .ToListAsync(ct);
        foreach (var row in overdue)
        {
            var elapsedMinutes = (now - row.SubmittedAt - sla).TotalMinutes;
            var n = repeat <= 0 ? 1 : (int)Math.Floor(elapsedMinutes / repeat) + 1;
            n = Math.Clamp(n, 1, maxReminders);
            var key = $"sla:{row.Id}:{n}";
            var number = n;
            if (!known.Contains(key))
                events.Add(new(key, AdminPaymentAlertKinds.SlaReminder, now,
                    () => composer.ForManualRequestAsync(row, AdminPaymentAlertKinds.SlaReminder, number, now, ct)));
        }

        var queued = 0;
        foreach (var evt in events)
        {
            if (evt.At < watermark) continue;
            try
            {
                var content = await evt.Compose();
                if (await EnqueueAsync(evt.EventKey, evt.Kind, content, "system", now, ct) > 0)
                {
                    queued++;
                    if (evt.Kind == AdminPaymentAlertKinds.PaymentConfirmed) await NotifyAdminsInAppAsync(content, ct);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogWarning(ex, "Admin payment alert for {EventKey} could not be queued; retried on the next scan.", evt.EventKey);
                db.ChangeTracker.Clear();
            }
        }
        return queued;
    }

    /// <summary>
    /// The Admin Panel notification of a verified online payment (owner, 2 Dec 2026: every verified online payment reaches the Admin
    /// Panel, the support inbox and the admin WhatsApp). It is raised once, when the alert rows of the event are first written, so a
    /// webhook retry or a re-scan never repeats it, and a failure here never stops the e-mail or WhatsApp alert. The notification
    /// service also dedupes on the payment id.
    /// </summary>
    private async Task NotifyAdminsInAppAsync(AdminPaymentAlertContent content, CancellationToken ct)
    {
        if (content.PaymentTransactionId is not { } transactionId) return;
        try
        {
            await notifications.CreateForAdminsAsync(
                NotificationEventKey.AdminOnlinePaymentVerified,
                "payment_transaction",
                transactionId.ToString("N"),
                transactionId.ToString("N"),
                new Dictionary<string, object?>
                {
                    ["learnerName"] = content.CustomerName,
                    ["total"] = content.AmountLine,
                    ["orderId"] = content.OrderId,
                    ["message"] = content.PlainText,
                },
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "The Admin Panel notification for payment {TransactionId} could not be created.", transactionId);
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// The first-run guard: alerts only cover events at or after the moment alerts were first switched on, so the first
    /// deploy never sends a flood of alerts for old payments.
    /// </summary>
    private async Task<DateTimeOffset> EnsureWatermarkAsync(DateTimeOffset now, CancellationToken ct)
    {
        var existing = await db.AdminPaymentAlerts.AsNoTracking()
            .Where(a => a.DedupeKey == WatermarkKey)
            .Select(a => (DateTimeOffset?)a.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (existing is { } mark) return mark;

        db.AdminPaymentAlerts.Add(new AdminPaymentAlert
        {
            Id = Guid.NewGuid().ToString("N"),
            DedupeKey = WatermarkKey,
            EventKind = AdminPaymentAlertKinds.Watermark,
            Channel = AdminPaymentAlertKinds.ChannelNone,
            Recipient = string.Empty,
            Status = "skipped",
            LastError = "Alerts cover payment events from this moment on.",
            CreatedAt = now,
            UpdatedAt = now,
        });
        try
        {
            await db.SaveChangesAsync(ct);
            return now;
        }
        catch (DbUpdateException)
        {
            // Another process wrote it first: use theirs.
            db.ChangeTracker.Clear();
            return await db.AdminPaymentAlerts.AsNoTracking()
                .Where(a => a.DedupeKey == WatermarkKey)
                .Select(a => a.CreatedAt)
                .FirstAsync(ct);
        }
    }

    /// <summary>
    /// Writes one row per enabled channel for an event (email -> support@ only; WhatsApp -> each configured number). With no
    /// channel enabled the event is still recorded (status skipped) so switching a channel on later never replays old events.
    /// Returns the number of rows written (0 when the event was already recorded).
    /// </summary>
    private async Task<int> EnqueueAsync(string eventKey, string kind, AdminPaymentAlertContent content, string requestedBy, DateTimeOffset now, CancellationToken ct)
    {
        var rows = new List<AdminPaymentAlert>();
        if (Tunables.PaymentAlertsEmailEnabled.Value)
        {
            rows.Add(NewRow(eventKey + "|email", kind, AdminPaymentAlertKinds.ChannelEmail, AdminPaymentAlertRecipients.Email, content.Subject, content.Html, content, requestedBy, now));
        }

        if (Tunables.PaymentAlertsWhatsAppEnabled.Value)
        {
            var skipReason = await WhatsAppSkipReasonAsync(ct);
            foreach (var number in WhatsAppNumbers())
            {
                var row = NewRow($"{eventKey}|wa:{number}", kind, AdminPaymentAlertKinds.ChannelWhatsApp, number, content.Subject, content.WhatsAppText, content, requestedBy, now);
                if (skipReason is not null)
                {
                    row.Status = "skipped";
                    row.LastError = skipReason;
                }
                rows.Add(row);
            }
        }

        if (rows.Count == 0)
        {
            var row = NewRow(eventKey + "|none", kind, AdminPaymentAlertKinds.ChannelNone, string.Empty, content.Subject, content.Html, content, requestedBy, now);
            row.Status = "skipped";
            row.LastError = "No alert channel is switched on (payalerts.email_enabled / payalerts.whatsapp_enabled).";
            rows.Add(row);
        }

        var written = 0;
        foreach (var row in rows)
        {
            if (await db.AdminPaymentAlerts.AnyAsync(a => a.DedupeKey == row.DedupeKey, ct)) continue;
            db.AdminPaymentAlerts.Add(row);
            try
            {
                await db.SaveChangesAsync(ct);
                written++;
            }
            catch (DbUpdateException)
            {
                // The unique dedupe key: another process queued the same alert first.
                db.ChangeTracker.Clear();
            }
        }
        return written;
    }

    private static AdminPaymentAlert NewRow(
        string dedupeKey, string kind, string channel, string recipient, string subject, string body,
        AdminPaymentAlertContent content, string requestedBy, DateTimeOffset now)
        => new()
        {
            Id = Guid.NewGuid().ToString("N"),
            DedupeKey = dedupeKey.Length > 200 ? dedupeKey[..200] : dedupeKey,
            EventKind = kind,
            Channel = channel,
            QuoteId = content.QuoteId,
            ManualPaymentRequestId = content.ManualPaymentRequestId,
            PaymentTransactionId = content.PaymentTransactionId,
            Recipient = recipient,
            Subject = subject,
            Body = body,
            Status = "pending",
            RequestedBy = requestedBy.Length > 128 ? requestedBy[..128] : requestedBy,
            CreatedAt = now,
            UpdatedAt = now,
        };

    private static string EventKeyOf(string dedupeKey)
    {
        var bar = dedupeKey.IndexOf('|');
        return bar < 0 ? dedupeKey : dedupeKey[..bar];
    }

    // ── Send ─────────────────────────────────────────────────────────

    /// <summary>A row claimed long ago and never finished: marked failed "unconfirmed", never re-sent automatically.</summary>
    public async Task<int> SweepStaleAsync(CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var before = now - StaleSendingAfter;
        return await db.AdminPaymentAlerts
            .Where(a => a.Status == "sending" && a.ClaimedAt != null && a.ClaimedAt < before)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, "failed")
                .SetProperty(a => a.LastError, "unconfirmed: the send started but never finished (for example a restart). Not re-sent automatically because it may have been delivered; use Resend.")
                .SetProperty(a => a.UpdatedAt, now), ct);
    }

    /// <summary>Sends the queued rows that are due. Returns how many were sent.</summary>
    public async Task<int> SendDueAsync(int max, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var dueIds = await db.AdminPaymentAlerts.AsNoTracking()
            .Where(a => a.Status == "pending" && (a.NextAttemptAt == null || a.NextAttemptAt <= now))
            .OrderBy(a => a.CreatedAt)
            .Select(a => a.Id)
            .Take(max)
            .ToListAsync(ct);
        var sent = 0;
        foreach (var id in dueIds)
        {
            if (await SendOneAsync(id, ct)) sent++;
        }
        return sent;
    }

    /// <summary>Claims one pending row (guarded update, so two processes never send it) and sends it.</summary>
    public async Task<bool> SendOneAsync(string id, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var claimed = await db.AdminPaymentAlerts
            .Where(a => a.Id == id && a.Status == "pending" && (a.NextAttemptAt == null || a.NextAttemptAt <= now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, "sending")
                .SetProperty(a => a.ClaimedAt, (DateTimeOffset?)now)
                .SetProperty(a => a.Attempts, a => a.Attempts + 1)
                .SetProperty(a => a.UpdatedAt, now), ct);
        if (claimed == 0) return false;

        var row = await db.AdminPaymentAlerts.FirstAsync(a => a.Id == id, ct);
        // The row may already be tracked (just queued in this scope): read the claimed values back from the database.
        await db.Entry(row).ReloadAsync(ct);
        string? skipped = null;
        try
        {
            if (row.Channel == AdminPaymentAlertKinds.ChannelEmail)
            {
                await SendEmailAsync(row, ct);
            }
            else if (row.Channel == AdminPaymentAlertKinds.ChannelWhatsApp)
            {
                skipped = await SendWhatsAppAsync(row, ct);
            }
            else
            {
                skipped = "No channel.";
            }

            row.Status = skipped is null ? "sent" : "skipped";
            row.SentAt = skipped is null ? DateTimeOffset.UtcNow : null;
            row.LastError = skipped;
            row.NextAttemptAt = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var error = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
            row.LastError = error;
            if (row.Attempts >= Tunables.PaymentAlertsMaxAttempts.Value)
            {
                row.Status = "failed";
                row.NextAttemptAt = null;
            }
            else
            {
                row.Status = "pending";
                // 30 s, 1 min, 2 min, 4 min ... capped at 1 hour.
                var wait = TimeSpan.FromSeconds(Math.Min(3600, 30 * Math.Pow(2, Math.Max(0, row.Attempts - 1))));
                row.NextAttemptAt = DateTimeOffset.UtcNow + wait;
            }
            log.LogWarning(ex, "Admin payment alert {AlertId} ({Channel}) failed on attempt {Attempt}.", row.Id, row.Channel, row.Attempts);
        }

        row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(CancellationToken.None);
        return row.Status == "sent";
    }

    private async Task SendEmailAsync(AdminPaymentAlert row, CancellationToken ct)
    {
        // The recipient is the owner's fixed support inbox, whatever the row says. No CC or BCC exists on EmailMessage.
        await email.SendAsync(new EmailMessage(
            To: AdminPaymentAlertRecipients.Email,
            Subject: row.Subject ?? "Payment alert",
            TextBody: HtmlToText(row.Body),
            HtmlBody: row.Body,
            Lane: EmailLane.Support,
            Category: "operations",
            EventKey: "AdminPaymentAlert",
            CorrelationId: row.Id), ct);
    }

    /// <summary>Sends one template message. Returns a skip reason when WhatsApp is not set up (nothing sent).</summary>
    private async Task<string?> SendWhatsAppAsync(AdminPaymentAlert row, CancellationToken ct)
    {
        var skip = await WhatsAppSkipReasonAsync(ct);
        if (skip is not null) return skip;
        if (!WhatsAppNumbers().Contains(row.Recipient, StringComparer.Ordinal))
        {
            return "This number is no longer in payalerts.whatsapp_numbers.";
        }

        var opts = (await runtimeSettings.GetAsync(ct)).Messaging;
        var parameters = AdminPaymentAlertComposer.WhatsAppParameters(row.Body)
            .Select(text => new { type = "text", text })
            .ToArray();
        var payload = new
        {
            messaging_product = "whatsapp",
            to = row.Recipient,
            type = "template",
            template = new
            {
                name = Tunables.PaymentAlertsWhatsAppTemplate.Value.Trim(),
                language = new { code = string.IsNullOrWhiteSpace(Tunables.PaymentAlertsWhatsAppLanguage.Value) ? "en" : Tunables.PaymentAlertsWhatsAppLanguage.Value.Trim() },
                components = new[] { new { type = "body", parameters } },
            },
        };

        var url = $"{opts.WhatsAppApiBaseUrl.TrimEnd('/')}/{opts.WhatsAppPhoneNumberId}/messages";
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opts.WhatsAppAccessToken);
        request.Content = JsonContent.Create(payload);
        var http = httpClients.CreateClient(WhatsAppHttpClientName);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (body.Length > 400) body = body[..400];
            throw new InvalidOperationException($"WhatsApp send failed ({(int)response.StatusCode}): {body}");
        }
        return null;
    }

    private async Task<string?> WhatsAppSkipReasonAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(Tunables.PaymentAlertsWhatsAppTemplate.Value))
        {
            return "WhatsApp is not set up: no approved template name in payalerts.whatsapp_template.";
        }
        MessagingSettings opts;
        try
        {
            opts = (await runtimeSettings.GetAsync(ct)).Messaging;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return "WhatsApp settings could not be read: " + ex.Message;
        }
        if (!opts.IsWhatsAppConfigured || string.IsNullOrWhiteSpace(opts.WhatsAppAccessToken) || string.IsNullOrWhiteSpace(opts.WhatsAppPhoneNumberId))
        {
            return "WhatsApp is not set up: add the WhatsApp Cloud credentials in Admin > Settings > Messaging.";
        }
        return null;
    }

    private static IReadOnlyList<string> WhatsAppNumbers()
        => Tunables.PaymentAlertsWhatsAppNumbers.Value
            .Select(n => new string(n.Where(char.IsDigit).ToArray()))
            .Where(n => n.Length >= 8 && n.Length <= 15)
            .Distinct(StringComparer.Ordinal)
            .ToList();

    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);

    private static string HtmlToText(string html)
    {
        var text = (html ?? string.Empty)
            .Replace("<br>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("</tr>", "\n", StringComparison.OrdinalIgnoreCase)
            .Replace("</td><td", ": </td><td", StringComparison.OrdinalIgnoreCase)
            .Replace("</h2>", "\n\n", StringComparison.OrdinalIgnoreCase)
            .Replace("</p>", "\n\n", StringComparison.OrdinalIgnoreCase);
        var hrefMatch = Regex.Match(html ?? string.Empty, "href=\"([^\"]+)\"");
        text = System.Net.WebUtility.HtmlDecode(Tags.Replace(text, string.Empty));
        if (hrefMatch.Success)
        {
            text += "\nOpen in Admin: " + System.Net.WebUtility.HtmlDecode(hrefMatch.Groups[1].Value);
        }
        return text.Trim();
    }

    // ── Admin actions ────────────────────────────────────────────────

    /// <summary>Queues a copy of an alert under a new key and tries it at once. Null when the alert does not exist.</summary>
    public async Task<AdminPaymentAlert?> ResendAsync(string id, string adminId, string adminName, CancellationToken ct)
    {
        var original = await db.AdminPaymentAlerts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, ct);
        if (original is null
            || original.Channel is not (AdminPaymentAlertKinds.ChannelEmail or AdminPaymentAlertKinds.ChannelWhatsApp))
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var copy = new AdminPaymentAlert
        {
            Id = Guid.NewGuid().ToString("N"),
            DedupeKey = $"resend:{original.Id}:{now.UtcTicks}",
            EventKind = original.EventKind,
            Channel = original.Channel,
            QuoteId = original.QuoteId,
            ManualPaymentRequestId = original.ManualPaymentRequestId,
            PaymentTransactionId = original.PaymentTransactionId,
            Recipient = original.Channel == AdminPaymentAlertKinds.ChannelEmail ? AdminPaymentAlertRecipients.Email : original.Recipient,
            Subject = original.Subject,
            Body = original.Body,
            Status = "pending",
            RequestedBy = adminId.Length > 128 ? adminId[..128] : adminId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.AdminPaymentAlerts.Add(copy);
        AddAudit(adminId, adminName, "admin_payment_alert.resend", copy.Id,
            $"Resent {original.Channel} alert {original.Id} ({original.EventKind}) for order {original.QuoteId ?? "-"} as {copy.Id}.", now);
        await db.SaveChangesAsync(ct);

        await SendOneAsync(copy.Id, ct);
        return await db.AdminPaymentAlerts.AsNoTracking().FirstAsync(a => a.Id == copy.Id, ct);
    }

    /// <summary>Sends a test alert to the support inbox and, when set up, to each WhatsApp number. Returns the rows.</summary>
    public async Task<IReadOnlyList<AdminPaymentAlert>> SendTestAsync(string adminId, string adminName, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var content = composer.ForTest(now);
        var eventKey = $"test:{now.UtcTicks}";
        var rows = new List<AdminPaymentAlert>
        {
            NewRow(eventKey + "|email", AdminPaymentAlertKinds.Test, AdminPaymentAlertKinds.ChannelEmail, AdminPaymentAlertRecipients.Email, content.Subject, content.Html, content, adminId, now),
        };
        var skip = await WhatsAppSkipReasonAsync(ct);
        foreach (var number in WhatsAppNumbers())
        {
            var row = NewRow($"{eventKey}|wa:{number}", AdminPaymentAlertKinds.Test, AdminPaymentAlertKinds.ChannelWhatsApp, number, content.Subject, content.WhatsAppText, content, adminId, now);
            if (skip is not null)
            {
                row.Status = "skipped";
                row.LastError = skip;
            }
            rows.Add(row);
        }

        db.AdminPaymentAlerts.AddRange(rows);
        AddAudit(adminId, adminName, "admin_payment_alert.test", eventKey,
            $"Test payment alert: e-mail to {AdminPaymentAlertRecipients.Email}, WhatsApp to {Math.Max(0, rows.Count - 1)} number(s).", now);
        await db.SaveChangesAsync(ct);

        foreach (var row in rows.Where(r => r.Status == "pending"))
        {
            await SendOneAsync(row.Id, ct);
        }
        var ids = rows.Select(r => r.Id).ToList();
        return await db.AdminPaymentAlerts.AsNoTracking().Where(a => ids.Contains(a.Id)).OrderBy(a => a.Channel).ToListAsync(ct);
    }

    private void AddAudit(string actorId, string actorName, string action, string resourceId, string details, DateTimeOffset at)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = at,
            ActorId = actorId,
            ActorName = actorName,
            Action = action,
            ResourceType = "AdminPaymentAlert",
            ResourceId = resourceId,
            Details = details,
        });
}
