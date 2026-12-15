using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Webinars;

/// <summary>Extra per-message content stored on the outbox row.</summary>
public sealed record MessagePayload(
    string? PreviousTime = null,
    string? AdminMessage = null,
    int? ReminderHours = null,
    int? ScheduleVersion = null,
    string? AlertSubject = null,
    string? AlertBody = null);

/// <summary>Webinar emails: the outbox, rendering per message kind, claim-before-send delivery, retries and admin alerts.</summary>
public sealed partial class WebinarService
{
    private static readonly JsonSerializerOptions PayloadOptions = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> LinkKinds =
    [
        WebinarMessageKinds.Confirmation, WebinarMessageKinds.Resend, WebinarMessageKinds.Rescheduled, WebinarMessageKinds.Updated, WebinarMessageKinds.Reminder,
    ];

    internal const string AlertKind = "alert";

    internal static string ConfirmationKey(WebinarRegistration registration)
        => $"{registration.Id}:confirmation:{registration.JoinToken[..Math.Min(8, registration.JoinToken.Length)]}";

    /// <summary>The personal fallback address (redirects to the registrant's current Zoom link). Never shown to anyone else.</summary>
    internal string JoinFallbackUrl(WebinarRegistration registration) => links.BuildApiUrl($"/v1/public/webinars/join/{registration.JoinToken}");

    internal string CalendarUrl(Webinar webinar) => links.BuildApiUrl($"/v1/public/webinars/{webinar.Slug}/calendar.ics");

    /// <summary>Adds an outbox row (saved with the caller's change). Webinar emails are transactional: no marketing switch applies.</summary>
    private WebinarMessage Enqueue(Webinar webinar, WebinarRegistration? registration, string kind, string dedupeKey, MessagePayload? payload, string requestedBy, string? toEmail = null)
    {
        var now = clock.GetUtcNow();
        var message = new WebinarMessage
        {
            Id = WebinarRules.NewId("wbm"),
            WebinarId = webinar.Id,
            RegistrationId = registration?.Id,
            Kind = kind,
            DedupeKey = Truncate(dedupeKey, 200),
            ToEmail = Truncate(toEmail ?? registration?.Email ?? string.Empty, 256),
            PayloadJson = JsonSerializer.Serialize(payload ?? new MessagePayload(), PayloadOptions),
            Status = WebinarMessageStatuses.Queued,
            RequestedBy = Truncate(requestedBy, 128),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.WebinarMessages.Add(message);
        if (registration is not null && kind == WebinarMessageKinds.Confirmation && registration.EmailStatus != "sent")
        {
            registration.EmailStatus = "pending";
        }

        return message;
    }

    /// <summary>Raises an admin alert email (at most one per webinar, kind and hour) and logs it in the webinar's send log.</summary>
    private async Task RaiseAlertAsync(Webinar webinar, string type, string subject, string body, CancellationToken ct)
    {
        var to = Tunables.WebinarAlertEmail.Value.Trim();
        if (!WebinarRules.IsEmail(to)) to = Tunables.WebinarSupportEmail.Value.Trim();
        if (!WebinarRules.IsEmail(to)) return;
        var key = $"alert:{webinar.Id}:{type}:{clock.GetUtcNow():yyyyMMddHH}";
        if (await db.WebinarMessages.AnyAsync(m => m.DedupeKey == key, ct)) return;
        Enqueue(webinar, null, AlertKind, key, new MessagePayload(AlertSubject: subject, AlertBody: body), "system", to);
    }

    // ── Delivery ─────────────────────────────────────────────────────────

    /// <summary>Marks messages stuck in "sending" as unconfirmed (never re-sent automatically).</summary>
    public async Task<int> SweepStaleMessagesAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var staleBefore = now.AddMinutes(-Tunables.WebinarEmailStaleSendingMinutes.Value);
        var stale = await db.WebinarMessages
            .Where(m => m.Status == WebinarMessageStatuses.Sending && m.ClaimedAt < staleBefore)
            .Select(m => new { m.Id, m.RegistrationId, m.Kind })
            .ToListAsync(ct);
        foreach (var item in stale)
        {
            await db.WebinarMessages.Where(m => m.Id == item.Id && m.Status == WebinarMessageStatuses.Sending)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(m => m.Status, WebinarMessageStatuses.Unconfirmed)
                    .SetProperty(m => m.LastError, "The send was interrupted and may or may not have been delivered. It was not re-sent automatically; use Resend if needed.")
                    .SetProperty(m => m.UpdatedAt, now), ct);
            if (item.RegistrationId is not null && item.Kind == WebinarMessageKinds.Confirmation)
            {
                await db.WebinarRegistrations.Where(r => r.Id == item.RegistrationId && r.EmailStatus != "sent")
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(r => r.EmailStatus, "failed")
                        .SetProperty(r => r.LastEmailError, "Send interrupted (unconfirmed)")
                        .SetProperty(r => r.UpdatedAt, now), ct);
            }
        }

        return stale.Count;
    }

    /// <summary>Sends due queued messages, oldest first.</summary>
    public async Task<int> SendDueMessagesAsync(int max, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var due = await db.WebinarMessages.AsNoTracking()
            .Where(m => m.Status == WebinarMessageStatuses.Queued && (m.NextAttemptAt == null || m.NextAttemptAt <= now))
            .OrderBy(m => m.CreatedAt)
            .Take(max)
            .Select(m => m.Id)
            .ToListAsync(ct);
        var sent = 0;
        foreach (var id in due)
        {
            if (ct.IsCancellationRequested) break;
            if (await SendMessageAsync(id, ct) == SendOutcome.ProviderUnavailable) break;
            sent++;
        }

        return sent;
    }

    private enum SendOutcome { NotClaimed, Sent, Skipped, Retrying, Failed, Unconfirmed, ProviderUnavailable }

    /// <summary>Claims one queued message (queued → sending) and sends it. Safe to call from a request and the worker at once.</summary>
    private async Task<SendOutcome> SendMessageAsync(string messageId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var claimed = await db.WebinarMessages
            .Where(m => m.Id == messageId && m.Status == WebinarMessageStatuses.Queued && (m.NextAttemptAt == null || m.NextAttemptAt <= now))
            .ExecuteUpdateAsync(set => set
                .SetProperty(m => m.Status, WebinarMessageStatuses.Sending)
                .SetProperty(m => m.ClaimedAt, now)
                .SetProperty(m => m.Attempts, m => m.Attempts + 1)
                .SetProperty(m => m.UpdatedAt, now), ct);
        if (claimed == 0) return SendOutcome.NotClaimed;

        var message = await db.WebinarMessages.AsNoTracking().FirstAsync(m => m.Id == messageId, ct);
        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Id == message.WebinarId, ct);
        var registration = message.RegistrationId is null
            ? null
            : await db.WebinarRegistrations.AsNoTracking().FirstOrDefaultAsync(r => r.Id == message.RegistrationId, ct);
        var payload = ReadPayload(message.PayloadJson);

        if (webinar is null)
        {
            await FinishMessageAsync(message, WebinarMessageStatuses.Skipped, "The webinar no longer exists.", null, null, ct);
            return SendOutcome.Skipped;
        }

        var (skipReason, kind) = Applicability(message, webinar, registration, payload, now);
        if (skipReason is not null)
        {
            await FinishMessageAsync(message, WebinarMessageStatuses.Skipped, skipReason, null, null, ct);
            return SendOutcome.Skipped;
        }

        EmailMessage email;
        try
        {
            email = BuildEmail(message, kind, webinar, registration, payload, isTest: false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogError(ex, "Webinar email {MessageId} could not be rendered", messageId);
            await FinishMessageAsync(message, WebinarMessageStatuses.Failed, "Could not build the email: " + ex.Message, null, null, ct);
            await AfterFailureAsync(webinar, registration, message, "Could not build the email.", ct);
            return SendOutcome.Failed;
        }

        try
        {
            string? providerMessageId = null;
            if (sender is IEmailReceiptSender receiptSender)
            {
                providerMessageId = (await receiptSender.SendWithReceiptAsync(email, ct)).MessageId;
            }
            else
            {
                await sender.SendAsync(email, ct);
            }

            await FinishMessageAsync(message, WebinarMessageStatuses.Sent, null, email.Subject, providerMessageId, ct);
            if (registration is not null) await AfterSendAsync(registration.Id, kind, ct);
            return SendOutcome.Sent;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The host is stopping: the row stays "sending" and the stale sweep marks it unconfirmed. Never an automatic resend.
            throw;
        }
        catch (Exception ex)
        {
            var attempts = message.Attempts;
            var failure = ClassifySendFailure(ex);
            var error = Truncate(ex.Message, 300);
            log.LogWarning(ex, "Webinar email {MessageId} ({Kind}) failed: {Failure}", messageId, message.Kind, failure);
            switch (failure)
            {
                case SendFailure.Unconfirmed:
                    await FinishMessageAsync(message, WebinarMessageStatuses.Unconfirmed,
                        "The mail provider did not answer in time; the email may still arrive. It was not re-sent automatically.", null, null, ct);
                    await AfterFailureAsync(webinar, registration, message, "Unconfirmed: the provider timed out.", ct);
                    return SendOutcome.Unconfirmed;
                case SendFailure.ProviderUnavailable when attempts < Tunables.WebinarEmailMaxAttempts.Value:
                case SendFailure.Retryable when attempts < Tunables.WebinarEmailMaxAttempts.Value:
                    var delay = TimeSpan.FromMinutes(Math.Min(60, Math.Pow(2, attempts)));
                    await db.WebinarMessages.Where(m => m.Id == message.Id && m.Status == WebinarMessageStatuses.Sending)
                        .ExecuteUpdateAsync(set => set
                            .SetProperty(m => m.Status, WebinarMessageStatuses.Queued)
                            .SetProperty(m => m.NextAttemptAt, clock.GetUtcNow().Add(delay))
                            .SetProperty(m => m.LastError, "Will retry: " + error)
                            .SetProperty(m => m.UpdatedAt, clock.GetUtcNow()), ct);
                    if (registration is not null)
                    {
                        await db.WebinarRegistrations.Where(r => r.Id == registration.Id)
                            .ExecuteUpdateAsync(set => set
                                .SetProperty(r => r.LastEmailAttemptAt, clock.GetUtcNow())
                                .SetProperty(r => r.LastEmailError, "Retrying: " + Truncate(error, 280)), ct);
                    }

                    if (failure == SendFailure.ProviderUnavailable)
                    {
                        await RaiseAlertAsync(webinar, "provider", "Webinar emails are waiting: the mail provider is unavailable",
                            $"Webinar emails for **{webinar.Title}** could not be sent because the mail provider is unavailable or not configured ({error}). They are queued and will be retried automatically. Check Admin > Settings > Email.",
                            ct);
                        await db.SaveChangesAsync(ct);
                        return SendOutcome.ProviderUnavailable;
                    }

                    return SendOutcome.Retrying;
                default:
                    await FinishMessageAsync(message, WebinarMessageStatuses.Failed, error, null, null, ct);
                    await AfterFailureAsync(webinar, registration, message, error, ct);
                    return SendOutcome.Failed;
            }
        }
    }

    private async Task FinishMessageAsync(WebinarMessage message, string status, string? error, string? subject, string? providerMessageId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.WebinarMessages.Where(m => m.Id == message.Id)
            .ExecuteUpdateAsync(set => set
                .SetProperty(m => m.Status, status)
                .SetProperty(m => m.LastError, error == null ? null : Truncate(error, 500))
                .SetProperty(m => m.Subject, subject == null ? message.Subject : Truncate(subject, 300))
                .SetProperty(m => m.ProviderMessageId, providerMessageId == null ? null : Truncate(providerMessageId, 256))
                .SetProperty(m => m.SentAt, status == WebinarMessageStatuses.Sent ? now : (DateTimeOffset?)null)
                .SetProperty(m => m.NextAttemptAt, (DateTimeOffset?)null)
                .SetProperty(m => m.UpdatedAt, now), ct);
    }

    private async Task AfterSendAsync(string registrationId, string kind, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (kind is WebinarMessageKinds.Confirmation or WebinarMessageKinds.Resend or WebinarMessageKinds.Updated or WebinarMessageKinds.Rescheduled)
        {
            await db.WebinarRegistrations.Where(r => r.Id == registrationId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(r => r.EmailStatus, "sent")
                    .SetProperty(r => r.ConfirmationSentAt, r => r.ConfirmationSentAt ?? now)
                    .SetProperty(r => r.LastEmailAttemptAt, now)
                    .SetProperty(r => r.LastEmailError, (string?)null)
                    .SetProperty(r => r.UpdatedAt, now), ct);
        }
        else
        {
            await db.WebinarRegistrations.Where(r => r.Id == registrationId)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.LastEmailAttemptAt, now), ct);
        }
    }

    private async Task AfterFailureAsync(Webinar webinar, WebinarRegistration? registration, WebinarMessage message, string error, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (registration is not null)
        {
            var confirmationKind = message.Kind is WebinarMessageKinds.Confirmation or WebinarMessageKinds.Resend or WebinarMessageKinds.Updated;
            await db.WebinarRegistrations.Where(r => r.Id == registration.Id)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(r => r.EmailStatus, r => confirmationKind && r.EmailStatus != "sent" ? "failed" : r.EmailStatus)
                    .SetProperty(r => r.LastEmailAttemptAt, now)
                    .SetProperty(r => r.LastEmailError, Truncate(error, 300))
                    .SetProperty(r => r.UpdatedAt, now), ct);
        }

        if (message.Kind != AlertKind && message.Kind != WebinarMessageKinds.Test)
        {
            await RaiseAlertAsync(webinar, "email", $"A webinar email failed: {webinar.Title}",
                $"A **{message.Kind.Replace('_', ' ')}** email for **{webinar.Title}** could not be delivered ({error}). Open the webinar's Registrants tab to see the reason and use Resend.",
                ct);
            await db.SaveChangesAsync(ct);
        }
    }

    private enum SendFailure { Retryable, ProviderUnavailable, Unconfirmed, Final }

    [GeneratedRegex(@"Brevo email send failed with status (\d{3})", RegexOptions.CultureInvariant)]
    private static partial Regex BrevoStatusPattern();

    private static SendFailure ClassifySendFailure(Exception ex)
    {
        switch (ex)
        {
            case SmtpCommandException command when (int)command.StatusCode is >= 400 and < 500:
                return SendFailure.Retryable;
            case SmtpCommandException:
                return SendFailure.Final;
            case SocketException:
            case SslHandshakeException:
            case HttpRequestException:
            case SmtpProtocolException:
                return SendFailure.Retryable;
            // An HTTP client time-out: the provider may still deliver the message, so it is never re-sent automatically.
            case TaskCanceledException:
            case TimeoutException:
                return SendFailure.Unconfirmed;
            case InvalidOperationException when BrevoStatusPattern().Match(ex.Message) is { Success: true } match:
                var status = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                return status is 429 or >= 500 ? SendFailure.Retryable : SendFailure.Final;
            case InvalidOperationException:
            case AuthenticationException:
                return SendFailure.ProviderUnavailable;
            default:
                return SendFailure.Final;
        }
    }

    // ── What may be sent, and as what ────────────────────────────────────

    private static (string? SkipReason, string Kind) Applicability(WebinarMessage message, Webinar webinar, WebinarRegistration? registration, MessagePayload payload, DateTimeOffset now)
    {
        var kind = message.Kind;
        if (kind is AlertKind or WebinarMessageKinds.Test) return (null, kind);
        if (registration is null) return ("The registration no longer exists.", kind);
        if (registration.Source == WebinarRules.PublicJoinSource) return ("Joined through the public link: there is no real email address.", kind);
        if (registration.AnonymisedAt is not null) return ("The registrant's personal data was erased.", kind);
        if (registration.Status == WebinarRegistrationStatuses.Cancelled) return ("The registration was cancelled.", kind);
        if (webinar.Status == WebinarStatuses.Cancelled && kind != WebinarMessageKinds.Cancelled) return ("The webinar was cancelled.", kind);
        if (kind == WebinarMessageKinds.Cancelled) return (null, kind);

        if (LinkKinds.Contains(kind) && registration.Status != WebinarRegistrationStatuses.Confirmed)
        {
            if (kind == WebinarMessageKinds.Resend && registration.Status == WebinarRegistrationStatuses.PendingApproval) return (null, WebinarMessageKinds.Pending);
            return ("No working joining link yet (the Zoom registration is " + registration.Status.Replace('_', ' ') + ").", kind);
        }

        if (kind == WebinarMessageKinds.Pending && registration.Status != WebinarRegistrationStatuses.PendingApproval) return ("The registration is no longer pending.", kind);

        if (kind == WebinarMessageKinds.Reminder)
        {
            if (webinar.Status != WebinarStatuses.Published) return ("The webinar is not published.", kind);
            if (payload.ScheduleVersion is { } version && version != webinar.ScheduleVersion) return ("The webinar was rescheduled after this reminder was queued.", kind);
            if (now >= webinar.StartsAt) return ("The webinar has already started.", kind);
        }

        if (kind == WebinarMessageKinds.FollowUp && (!webinar.FollowUpEnabled || webinar.Status != WebinarStatuses.Published)) return ("The follow-up email is switched off.", kind);
        return (null, kind);
    }

    private static MessagePayload ReadPayload(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<MessagePayload>(json, PayloadOptions) ?? new MessagePayload();
        }
        catch (JsonException)
        {
            return new MessagePayload();
        }
    }

    /// <summary>Builds the email a message represents. <paramref name="isTest"/> uses sample registrant details.</summary>
    private EmailMessage BuildEmail(WebinarMessage message, string kind, Webinar webinar, WebinarRegistration? registration, MessagePayload payload, bool isTest)
    {
        var replyTo = WebinarRules.IsEmail(Tunables.WebinarReplyTo.Value) ? Tunables.WebinarReplyTo.Value.Trim() : null;
        var rendered = Render(kind, webinar, registration, payload, isTest, out var ics, out var icsCancel);
        IReadOnlyCollection<EmailAttachment>? attachments = ics is null
            ? null
            : [new EmailAttachment(icsCancel ? "webinar-cancelled.ics" : "webinar.ics", icsCancel ? "text/calendar; method=CANCEL" : "text/calendar; method=PUBLISH", ics)];
        return new EmailMessage(
            To: message.ToEmail,
            Subject: rendered.Subject,
            TextBody: rendered.Text,
            HtmlBody: rendered.Html,
            Attachments: attachments,
            Lane: kind == AlertKind ? EmailLane.Support : EmailLane.Product,
            Category: kind == AlertKind ? "operations" : "webinar",
            EventKey: kind == AlertKind ? "WebinarAdminAlert" : "WebinarRegistration",
            CorrelationId: message.Id,
            ReplyTo: kind == AlertKind ? null : replyTo,
            FromName: kind == AlertKind ? null : webinar.SenderDisplayName);
    }

    internal WebinarRenderedEmail Render(string kind, Webinar w, WebinarRegistration? registration, MessagePayload payload, bool isTest, out byte[]? ics, out bool icsCancel)
    {
        ics = null;
        icsCancel = false;
        var brand = Tunables.WebinarBrandName.Value.Trim().Length > 0 ? Tunables.WebinarBrandName.Value.Trim() : "OET with Dr Ahmed Hesham";
        var support = Tunables.WebinarSupportEmail.Value.Trim();
        var now = clock.GetUtcNow();

        if (kind == AlertKind)
        {
            return WebinarEmail.Render(payload.AlertSubject ?? $"Webinar alert: {w.Title}", null, payload.AlertBody ?? string.Empty, "Admin alert", "danger",
                [new("Webinar", w.Title), new("Starts", WebinarRules.FormatFull(w.StartsAt, w.TimeZoneId))],
                "Open in Admin", links.BuildWebUrl($"/admin/webinars/{w.Id}"), brand, support, false);
        }

        var sample = registration is null || isTest;
        var firstName = sample ? "Sample" : WebinarRules.PlainValue(registration!.FirstName);
        var fallback = sample ? links.BuildApiUrl("/v1/public/webinars/join/sample-personal-link") : JoinFallbackUrl(registration!);
        var cta = sample
            ? (w.ZoomMode == WebinarZoomModes.Api ? "https://zoom.us/w/00000000000?tk=sample-personal-link" : fallback)
            : w.ZoomMode == WebinarZoomModes.Api && !string.IsNullOrWhiteSpace(registration!.ZoomJoinUrl) ? registration.ZoomJoinUrl! : fallback;

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["first_name"] = firstName.Length > 0 ? firstName : "there",
            ["last_name"] = sample ? "Registrant" : WebinarRules.PlainValue(registration!.LastName),
            ["webinar_title"] = w.Title,
            ["presenter"] = w.PresenterName,
            ["webinar_date"] = WebinarRules.FormatDate(w.StartsAt, w.TimeZoneId),
            ["webinar_time"] = WebinarRules.FormatTime(w.StartsAt, w.TimeZoneId),
            ["timezone"] = WebinarRules.ZoneLabel(w.TimeZoneId, w.StartsAt),
            ["duration"] = WebinarRules.FormatDuration(w.DurationMinutes),
            ["join_url"] = fallback,
            ["support_email"] = support,
            ["calendar_url"] = CalendarUrl(w),
            ["account_url"] = links.BuildWebUrl("/my-webinars"),
            ["recording_url"] = w.ReplayPublished && !string.IsNullOrWhiteSpace(w.RecordingUrl) ? w.RecordingUrl! : string.Empty,
            ["starts_in"] = payload.ReminderHours is { } hours ? WebinarRules.FormatLead(TimeSpan.FromHours(hours)) : (isTest ? "24 hours" : string.Empty),
            ["previous_time"] = payload.PreviousTime ?? (isTest ? "Friday 5 December 2026, 18:00 UK time (GMT)" : string.Empty),
            ["admin_message"] = payload.AdminMessage ?? string.Empty,
        };

        var when = WebinarRules.FormatFull(w.StartsAt, w.TimeZoneId);
        var conversions = WebinarRules.Conversions(w.StartsAt, w.TimeZoneId, Tunables.WebinarEmailExtraTimeZones.Value);
        var whenText = conversions.Count == 0 ? when : when + "\n" + string.Join("\n", conversions.Select(c => "= " + c));
        var presenter = string.IsNullOrWhiteSpace(w.PresenterTitle) ? w.PresenterName : $"{w.PresenterName}, {w.PresenterTitle}";
        var standardFacts = new List<KeyValuePair<string, string>>
        {
            new("When", whenText),
            new("Duration", WebinarRules.FormatDuration(w.DurationMinutes)),
            new("Presenter", presenter),
        };

        string subject, body;
        string? preheader = null, banner, ctaLabel = w.ConfirmationCtaLabel, ctaUrl = cta;
        var tone = "success";
        var facts = standardFacts;
        var detailsUrl = links.BuildWebUrl($"/webinars/{w.Slug}");
        switch (kind)
        {
            case WebinarMessageKinds.Confirmation:
            case WebinarMessageKinds.Resend:
                subject = w.ConfirmationSubject;
                preheader = w.ConfirmationPreheader;
                body = w.ConfirmationBodyMarkup;
                banner = "Your registration is confirmed";
                ics = WebinarEmail.BuildIcs(w, fallback, detailsUrl, now);
                break;
            case WebinarMessageKinds.Pending:
                subject = Tunables.WebinarPendingSubject.Value;
                body = Tunables.WebinarPendingBody.Value;
                banner = "Registration received - pending approval";
                tone = "warning";
                ctaLabel = null;
                ctaUrl = null;
                break;
            case WebinarMessageKinds.Rescheduled:
                subject = Tunables.WebinarRescheduledSubject.Value;
                body = Tunables.WebinarRescheduledBody.Value;
                banner = "New date and time";
                tone = "info";
                facts = [standardFacts[0], new("Previous time", values["previous_time"] + " (no longer valid)"), standardFacts[1], standardFacts[2]];
                ics = WebinarEmail.BuildIcs(w, fallback, detailsUrl, now);
                break;
            case WebinarMessageKinds.Updated:
                subject = Tunables.WebinarUpdatedSubject.Value;
                body = Tunables.WebinarUpdatedBody.Value;
                banner = "Your joining link has changed";
                tone = "info";
                ics = WebinarEmail.BuildIcs(w, fallback, detailsUrl, now);
                break;
            case WebinarMessageKinds.Cancelled:
                subject = Tunables.WebinarCancelledSubject.Value;
                body = Tunables.WebinarCancelledBody.Value;
                banner = "This webinar has been cancelled";
                tone = "danger";
                ctaLabel = null;
                ctaUrl = null;
                facts = [new("Was planned for", when)];
                ics = WebinarEmail.BuildIcs(w, null, null, now, cancelled: true);
                icsCancel = true;
                break;
            case WebinarMessageKinds.Reminder:
                subject = Tunables.WebinarReminderSubject.Value;
                body = Tunables.WebinarReminderBody.Value;
                banner = "Starts in " + values["starts_in"];
                tone = "info";
                break;
            case WebinarMessageKinds.FollowUp:
                subject = w.FollowUpSubject ?? Tunables.WebinarDefaultFollowUpSubject.Value;
                body = w.FollowUpBodyMarkup;
                banner = null;
                facts = [];
                var hasReplay = values["recording_url"].Length > 0;
                ctaLabel = hasReplay ? "Watch the replay" : null;
                ctaUrl = hasReplay ? values["recording_url"] : null;
                break;
            default:
                throw new InvalidOperationException($"Unknown webinar message kind '{kind}'.");
        }

        return WebinarEmail.Render(
            WebinarEmail.ApplyPlain(subject, values),
            string.IsNullOrWhiteSpace(preheader) ? null : WebinarEmail.ApplyPlain(preheader, values),
            WebinarEmail.ApplyMarkup(body, values),
            banner,
            tone,
            facts,
            ctaLabel,
            ctaUrl,
            brand,
            support,
            isTest);
    }

    // ── Admin: preview, test, retry ──────────────────────────────────────

    private static readonly HashSet<string> PreviewKinds =
    [
        WebinarMessageKinds.Confirmation, WebinarMessageKinds.Pending, WebinarMessageKinds.Reminder, WebinarMessageKinds.Rescheduled,
        WebinarMessageKinds.Updated, WebinarMessageKinds.Cancelled, WebinarMessageKinds.FollowUp,
    ];

    public async Task<WebinarRenderedEmail> PreviewEmailAsync(string id, WebinarEmailPreviewRequest request, CancellationToken ct)
    {
        var webinar = await db.Webinars.AsNoTracking().FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        var kind = string.IsNullOrWhiteSpace(request.Kind) ? WebinarMessageKinds.Confirmation : request.Kind.Trim();
        if (!PreviewKinds.Contains(kind)) throw ApiException.Validation("kind_invalid", "Choose an email to preview.");
        if (request.Input is { } input)
        {
            // Unsaved edits from the editor (wording only; nothing is stored).
            webinar.Title = string.IsNullOrWhiteSpace(input.Title) ? webinar.Title : input.Title.Trim();
            webinar.PresenterName = string.IsNullOrWhiteSpace(input.PresenterName) ? webinar.PresenterName : input.PresenterName.Trim();
            webinar.ConfirmationSubject = input.ConfirmationSubject ?? webinar.ConfirmationSubject;
            webinar.ConfirmationPreheader = input.ConfirmationPreheader;
            webinar.ConfirmationBodyMarkup = input.ConfirmationBodyMarkup ?? webinar.ConfirmationBodyMarkup;
            webinar.ConfirmationCtaLabel = input.ConfirmationCtaLabel ?? webinar.ConfirmationCtaLabel;
            webinar.FollowUpSubject = input.FollowUpSubject ?? webinar.FollowUpSubject;
            webinar.FollowUpBodyMarkup = input.FollowUpBodyMarkup ?? webinar.FollowUpBodyMarkup;
            webinar.RecordingUrl = input.RecordingUrl ?? webinar.RecordingUrl;
            webinar.ReplayPublished = input.ReplayPublished;
        }

        return Render(kind, webinar, null, new MessagePayload(ReminderHours: 24, AdminMessage: kind is WebinarMessageKinds.Rescheduled or WebinarMessageKinds.Cancelled or WebinarMessageKinds.Updated
            ? "(Your optional note to registrants appears here.)" : null), isTest: true, out _, out _);
    }

    public async Task<WebinarMessageView> SendTestEmailAsync(WebinarAdmin admin, string id, WebinarEmailTestRequest request, CancellationToken ct)
    {
        var webinar = await db.Webinars.FirstOrDefaultAsync(w => w.Id == id, ct) ?? throw NotFound();
        var to = string.IsNullOrWhiteSpace(request.To) ? admin.Email : request.To.Trim();
        if (!WebinarRules.IsEmail(to)) throw ApiException.Validation("test_address_invalid", "Enter a valid address for the test email.");
        var kind = string.IsNullOrWhiteSpace(request.Kind) ? WebinarMessageKinds.Confirmation : request.Kind.Trim();
        if (!PreviewKinds.Contains(kind)) throw ApiException.Validation("kind_invalid", "Choose an email to test.");

        var now = clock.GetUtcNow();
        var since = now.AddHours(-24);
        var prefix = $"test:{admin.Id}:";
        var used = await db.WebinarMessages.CountAsync(m => m.Kind == WebinarMessageKinds.Test && m.DedupeKey.StartsWith(prefix) && m.CreatedAt >= since, ct);
        if (used >= Tunables.WebinarTestEmailsPerDay.Value)
        {
            throw ApiException.TooManyRequests("test_limit", $"You have sent {used} webinar test emails in the last 24 hours (limit {Tunables.WebinarTestEmailsPerDay.Value}).");
        }

        var message = new WebinarMessage
        {
            Id = WebinarRules.NewId("wbm"),
            WebinarId = id,
            Kind = WebinarMessageKinds.Test,
            DedupeKey = $"{prefix}{Guid.NewGuid():N}",
            ToEmail = Truncate(to, 256),
            Status = WebinarMessageStatuses.Sending,
            Attempts = 1,
            ClaimedAt = now,
            RequestedBy = Truncate(admin.Name, 128),
            PayloadJson = JsonSerializer.Serialize(new { kind }, PayloadOptions),
            CreatedAt = now,
            UpdatedAt = now,
        };
        var payload = new MessagePayload(ReminderHours: 24, AdminMessage: kind is WebinarMessageKinds.Rescheduled or WebinarMessageKinds.Cancelled or WebinarMessageKinds.Updated
            ? "(Your optional note to registrants appears here.)" : null);
        var rendered = Render(kind, webinar, null, payload, isTest: true, out var ics, out var icsCancel);
        message.Subject = Truncate(rendered.Subject, 300);
        db.WebinarMessages.Add(message);
        await db.SaveChangesAsync(ct);

        try
        {
            var email = new EmailMessage(
                To: to!, Subject: rendered.Subject, TextBody: rendered.Text, HtmlBody: rendered.Html,
                Attachments: ics is null ? null : [new EmailAttachment(icsCancel ? "webinar-cancelled.ics" : "webinar.ics", "text/calendar", ics)],
                Lane: EmailLane.Product, Category: "webinar", EventKey: "WebinarTest", CorrelationId: message.Id, FromName: webinar.SenderDisplayName,
                ReplyTo: WebinarRules.IsEmail(Tunables.WebinarReplyTo.Value) ? Tunables.WebinarReplyTo.Value.Trim() : null);
            string? providerId = null;
            if (sender is IEmailReceiptSender receiptSender) providerId = (await receiptSender.SendWithReceiptAsync(email, ct)).MessageId;
            else await sender.SendAsync(email, ct);
            message.Status = WebinarMessageStatuses.Sent;
            message.SentAt = clock.GetUtcNow();
            message.ProviderMessageId = providerId is null ? null : Truncate(providerId, 256);
            if (kind == WebinarMessageKinds.Confirmation)
            {
                webinar.LastTestEmailVersion = webinar.EmailVersion;
                webinar.LastTestEmailAt = message.SentAt;
                webinar.LastTestEmailTo = Truncate(to, 256);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            message.Status = WebinarMessageStatuses.Failed;
            message.LastError = Truncate(ex.Message, 500);
        }

        message.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "webinar.test_email", id, new { kind, to, status = message.Status, emailVersion = webinar.EmailVersion });
        await db.SaveChangesAsync(ct);
        if (message.Status == WebinarMessageStatuses.Failed)
        {
            throw ApiException.ServiceUnavailable("test_failed", "The test email could not be sent: " + message.LastError);
        }

        return ToMessageView(message);
    }

    /// <summary>Puts a failed or unconfirmed message back in the queue (an explicit, audited admin decision).</summary>
    public async Task<WebinarMessageView> RetryMessageAsync(WebinarAdmin admin, string id, string messageId, CancellationToken ct)
    {
        var message = await db.WebinarMessages.FirstOrDefaultAsync(m => m.Id == messageId && m.WebinarId == id, ct)
            ?? throw ApiException.NotFound("message_not_found", "That email is not in this webinar's send log.");
        if (message.Status is not (WebinarMessageStatuses.Failed or WebinarMessageStatuses.Unconfirmed) || message.Kind is WebinarMessageKinds.Test)
        {
            throw ApiException.Conflict("message_not_retryable", "Only a failed or unconfirmed email can be sent again.");
        }

        message.Status = WebinarMessageStatuses.Queued;
        message.NextAttemptAt = null;
        message.Attempts = 0;
        message.LastError = null;
        message.UpdatedAt = clock.GetUtcNow();
        Audit(admin, "webinar.email_retried", id, new { messageId, message.Kind, message.RegistrationId });
        await db.SaveChangesAsync(ct);
        await SendMessageAsync(message.Id, ct);
        var reloaded = await db.WebinarMessages.AsNoTracking().FirstAsync(m => m.Id == messageId, ct);
        return ToMessageView(reloaded);
    }

    public async Task<IReadOnlyList<WebinarMessageView>> MessagesAsync(string id, string? status, CancellationToken ct)
    {
        if (!await db.Webinars.AnyAsync(w => w.Id == id, ct)) throw NotFound();
        var query = db.WebinarMessages.AsNoTracking().Where(m => m.WebinarId == id);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(m => m.Status == status);
        var rows = await query.OrderByDescending(m => m.CreatedAt).Take(1000).ToListAsync(ct);
        return rows.Select(ToMessageView).ToList();
    }

    private static WebinarMessageView ToMessageView(WebinarMessage m)
        => new(m.Id, m.RegistrationId, m.Kind, m.ToEmail, m.Subject, m.Status, m.Attempts, m.NextAttemptAt, m.SentAt, m.LastError, m.RequestedBy, m.CreatedAt);

    // ── Scheduled emails (reminders, follow-ups) ─────────────────────────

    /// <summary>Queues due reminders and follow-ups. Each is de-duplicated per registration, reminder time and schedule version.</summary>
    public async Task<int> QueueScheduledEmailsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var horizon = now.AddDays(15);
        var recentEnd = now.AddDays(-30);
        var webinars = await db.Webinars
            .Where(w => w.Status == WebinarStatuses.Published
                        && ((w.RemindersEnabled && w.StartsAt > now && w.StartsAt <= horizon) || (w.FollowUpEnabled && w.StartsAt >= recentEnd && w.StartsAt <= now)))
            .ToListAsync(ct);
        var queued = 0;
        foreach (var webinar in webinars)
        {
            var targets = new List<(string Suffix, string Kind, MessagePayload Payload, DateTimeOffset DueAt)>();
            if (webinar.RemindersEnabled && webinar.StartsAt > now)
            {
                foreach (var hours in WebinarRules.ParseReminderHours(webinar.ReminderHoursCsv))
                {
                    var dueAt = webinar.StartsAt.AddHours(-hours);
                    // Never a stale reminder: due now, and not more than two hours late (for example after downtime).
                    if (now >= dueAt && now < dueAt.AddHours(2))
                    {
                        targets.Add(($"reminder:{hours}:v{webinar.ScheduleVersion}", WebinarMessageKinds.Reminder,
                            new MessagePayload(ReminderHours: hours, ScheduleVersion: webinar.ScheduleVersion), dueAt));
                    }
                }
            }

            if (webinar.FollowUpEnabled)
            {
                var dueAt = WebinarRules.EndsAt(webinar).AddHours(webinar.FollowUpHoursAfter);
                if (now >= dueAt && now < dueAt.AddHours(72))
                {
                    targets.Add(("follow_up", WebinarMessageKinds.FollowUp, new MessagePayload(), dueAt));
                }
            }

            if (targets.Count == 0) continue;
            var registrations = await db.WebinarRegistrations
                .Where(r => r.WebinarId == webinar.Id && r.Status == WebinarRegistrationStatuses.Confirmed && r.AnonymisedAt == null
                            && (r.Source == null || r.Source != WebinarRules.PublicJoinSource))
                .ToListAsync(ct);
            if (registrations.Count == 0) continue;
            var keys = registrations.SelectMany(r => targets.Select(t => $"{r.Id}:{t.Suffix}")).ToList();
            var existing = (await db.WebinarMessages.AsNoTracking().Where(m => keys.Contains(m.DedupeKey)).Select(m => m.DedupeKey).ToListAsync(ct)).ToHashSet();
            foreach (var registration in registrations)
            {
                foreach (var target in targets)
                {
                    var key = $"{registration.Id}:{target.Suffix}";
                    if (existing.Contains(key)) continue;
                    // A reminder is for people who registered before it was due; someone registering 30 minutes before the start
                    // does not get a "starts in 1 hour" email.
                    if (target.Kind == WebinarMessageKinds.Reminder && registration.CreatedAt >= target.DueAt) continue;
                    Enqueue(webinar, registration, target.Kind, key, target.Payload, "system");
                    queued++;
                }
            }

            await db.SaveChangesAsync(ct);
        }

        return queued;
    }
}
