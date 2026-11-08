using System.Net.Sockets;
using System.Text.Json;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.EmailCampaigns;

/// <summary>
/// Sends the queued people of approved rounds, a few at a time. The guarantees that keep a campaign from ever emailing the same person
/// twice:
/// <list type="bullet">
/// <item>One ledger line per person per round (unique index), created when the round is approved.</item>
/// <item>A line is <b>claimed</b> with one conditional update (queued to sending) before anything is sent, so two senders, a restart or a
/// retry can never both send it.</item>
/// <item>A line stuck in "sending" is never sent again by this worker: it becomes "failed - unconfirmed" and a human decides.</item>
/// <item>Only a refusal that proves the mail server did NOT take the message (a 4xx answer, a connection that never opened) is retried.</item>
/// </list>
/// Every message is checked against the current suppression and opt-out rules immediately before it is sent.
/// </summary>
public sealed class EmailCampaignSendWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<EmailCampaignSendWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(45), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Email campaign sender pass failed");
            }

            try { await Task.Delay(TimeSpan.FromSeconds(Tunables.EmailCampaignWorkerIntervalSeconds.Value), stoppingToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One pass: tidy stuck lines, start due scheduled rounds, send what the speed limit and the allowance allow.</summary>
    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = clock.GetUtcNow();

        // Housekeeping runs even while sending is switched off.
        var staleBefore = now.AddMinutes(-Tunables.EmailCampaignStaleSendingMinutes.Value);
        var stale = await db.EmailCampaignRecipients
            .Where(r => r.Status == EmailCampaignRecipientStatuses.Sending && r.ClaimedAt < staleBefore)
            .ExecuteUpdateAsync(set => set
                .SetProperty(r => r.Status, EmailCampaignRecipientStatuses.Failed)
                .SetProperty(r => r.ErrorCode, "interrupted_unconfirmed")
                .SetProperty(r => r.ErrorMessage, "The server stopped before this message was confirmed. It is not sent again automatically because the mail server may already have accepted it. Use Send Again > failed to retry on purpose.")
                .SetProperty(r => r.UpdatedAt, now), ct);
        if (stale > 0) log.LogWarning("Email campaign: {Count} unconfirmed message(s) marked failed", stale);

        if (!Tunables.EmailCampaignSendingEnabled.Value) return;

        var dueRounds = await db.EmailCampaignRounds.AsNoTracking()
            .Where(round => round.State == EmailCampaignRoundStates.Scheduled && round.ScheduledAt <= now).ToListAsync(ct);
        foreach (var due in dueRounds)
        {
            // The code is checked again at the moment a scheduled round actually starts: it may have expired since it was approved.
            var snapshot = ReadSnapshot(due);
            var issue = snapshot?.CouponId is { Length: > 0 } couponId
                ? await scope.ServiceProvider.GetRequiredService<EmailCampaignService>().CouponIssueAsync(couponId, now, ct)
                : null;
            if (issue is not null)
            {
                await AutoPauseAsync(db, [due], issue.Message, now, ct, EmailCampaignRoundStates.Scheduled);
                continue;
            }

            await db.EmailCampaignRounds
                .Where(round => round.Id == due.Id && round.State == EmailCampaignRoundStates.Scheduled)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(round => round.State, EmailCampaignRoundStates.Sending)
                    .SetProperty(round => round.StartedAt, (DateTimeOffset?)now)
                    .SetProperty(round => round.UpdatedAt, now), ct);
        }

        var rounds = await db.EmailCampaignRounds.AsNoTracking()
            .Where(round => round.State == EmailCampaignRoundStates.Sending)
            .OrderBy(round => round.ApprovedAt).ToListAsync(ct);
        if (rounds.Count == 0) return;

        var audience = scope.ServiceProvider.GetRequiredService<EmailCampaignAudience>();
        var renderer = scope.ServiceProvider.GetRequiredService<EmailCampaignService>();

        // A code that expired while a round was running stops that round (checked once per code per pass).
        var couponChecked = new Dictionary<string, EmailCampaignIssue?>(StringComparer.Ordinal);
        var live = new List<EmailCampaignRound>();
        foreach (var round in rounds)
        {
            var couponId = ReadSnapshot(round)?.CouponId;
            if (!string.IsNullOrEmpty(couponId))
            {
                if (!couponChecked.TryGetValue(couponId, out var couponIssue))
                {
                    couponIssue = await renderer.CouponIssueAsync(couponId, now, ct);
                    couponChecked[couponId] = couponIssue;
                }

                if (couponIssue is not null)
                {
                    await AutoPauseAsync(db, [round], couponIssue.Message, now, ct);
                    continue;
                }
            }

            live.Add(round);
        }

        if (live.Count == 0) return;

        // The allowance is checked on every pass, so a send can never run past what the plan allows (and so can never cause a charge).
        var capacity = await audience.CapacityAsync(ct);
        var usable = capacity.Ready ? Math.Max(0, capacity.Entered - capacity.SentSince - capacity.Reserve) : 0;
        if (usable <= 0)
        {
            await AutoPauseAsync(db, live, capacity.Problem ?? "The provider's usable email allowance is used up.", now, ct);
            return;
        }

        // The speed limit is read from the ledger, not from this process, so every server that runs the sender shares one limit.
        var perMinute = Tunables.EmailCampaignSendsPerMinute.Value;
        var perPass = (int)Math.Max(1, Math.Ceiling(perMinute * Tunables.EmailCampaignWorkerIntervalSeconds.Value / 60.0));
        var minuteAgo = now.AddMinutes(-1);
        var sentLastMinute = await db.EmailCampaignRecipients.AsNoTracking().CountAsync(r => r.SentAt >= minuteAgo, ct);
        var budget = Math.Min(Math.Min(perPass, usable), Math.Max(0, perMinute - sentLastMinute));

        var links = scope.ServiceProvider.GetRequiredService<EmailCampaignLinks>();
        var sender = scope.ServiceProvider.GetRequiredService<IEmailSender>();

        foreach (var round in live)
        {
            if (budget > 0)
            {
                budget -= await SendRoundAsync(db, audience, renderer, links, sender, round, budget, ct);
            }

            await CompleteIfDoneAsync(db, round.Id, clock.GetUtcNow(), ct);
        }
    }

    private static EmailCampaignContent? ReadSnapshot(EmailCampaignRound round)
    {
        try
        {
            return JsonSerializer.Deserialize<EmailCampaignContent>(round.ContentSnapshotJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<int> SendRoundAsync(
        LearnerDbContext db, EmailCampaignAudience audience, EmailCampaignService renderer, EmailCampaignLinks links, IEmailSender sender,
        EmailCampaignRound round, int budget, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var content = ReadSnapshot(round);
        if (content is null)
        {
            log.LogError("Email campaign round {RoundId} has an unreadable content snapshot; it was left untouched", round.Id);
            return 0;
        }

        var due = await db.EmailCampaignRecipients.AsNoTracking()
            .Where(r => r.RoundId == round.Id && r.Status == EmailCampaignRecipientStatuses.Queued && (r.NextAttemptAt == null || r.NextAttemptAt <= now))
            .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id)
            .Take(budget).ToListAsync(ct);
        if (due.Count == 0) return 0;

        var replyTo = string.IsNullOrWhiteSpace(Tunables.EmailCampaignReplyTo.Value) ? null : Tunables.EmailCampaignReplyTo.Value.Trim();
        var maxAttempts = Tunables.EmailCampaignMaxAttempts.Value;
        var handled = 0;
        var consecutiveFailures = 0;
        var stop = false;

        // Opt-outs and suppressions are re-read every 20 messages, so a long pass never works from a stale answer.
        foreach (var chunk in due.Chunk(20))
        {
            var allowed = await audience.StillDeliverableAsync(chunk.Select(r => r.AccountId).ToList(), round.AudienceMode, ct);
            foreach (var recipient in chunk)
            {
                if (ct.IsCancellationRequested || !Tunables.EmailCampaignSendingEnabled.Value)
                {
                    stop = true;
                    break;
                }

                // Pause and cancel take effect before the next message, not after the whole pass.
                var state = await db.EmailCampaignRounds.AsNoTracking().Where(r => r.Id == round.Id).Select(r => r.State).FirstOrDefaultAsync(ct);
                if (state != EmailCampaignRoundStates.Sending)
                {
                    stop = true;
                    break;
                }

                var claimedAt = clock.GetUtcNow();
                var claimed = await db.EmailCampaignRecipients
                    .Where(r => r.Id == recipient.Id && r.Status == EmailCampaignRecipientStatuses.Queued)
                    .ExecuteUpdateAsync(set => set
                        .SetProperty(r => r.Status, EmailCampaignRecipientStatuses.Sending)
                        .SetProperty(r => r.ClaimedAt, claimedAt)
                        .SetProperty(r => r.Attempts, r => r.Attempts + 1)
                        .SetProperty(r => r.UpdatedAt, claimedAt), ct);
                if (claimed == 0) continue; // another process has this line

                if (!allowed.Contains(recipient.AccountId))
                {
                    await FinishAsync(db, recipient.Id, EmailCampaignRecipientStatuses.Skipped, "not_eligible",
                        "Skipped: this person has unsubscribed, been suppressed or is no longer eligible.", null, ct);
                    handled++;
                    continue;
                }

                string? messageId = null;
                try
                {
                    var rendered = renderer.RenderContent(content, recipient.ClickToken, isTest: false);
                    var message = new EmailMessage(
                        To: recipient.Email, Subject: rendered.Subject, TextBody: rendered.Text, HtmlBody: rendered.Html,
                        Lane: EmailLane.Marketing, Category: "email-campaign", EventKey: "EmailCampaign",
                        CorrelationId: recipient.Id,
                        Headers: EmailCampaignService.UnsubscribeHeaders(links.UnsubscribeUrl(recipient.ClickToken)),
                        ReplyTo: replyTo);

                    if (sender is IEmailReceiptSender receiptSender)
                    {
                        messageId = (await receiptSender.SendWithReceiptAsync(message, ct)).MessageId;
                    }
                    else
                    {
                        await sender.SendAsync(message, ct);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // The host is stopping. The line stays "sending" and the stale rule settles it: never an automatic resend.
                    throw;
                }
                catch (Exception ex)
                {
                    handled++;
                    consecutiveFailures++;
                    var kind = Classify(ex);
                    var attempts = recipient.Attempts + 1;
                    if (kind == FailureKind.ProviderUnavailable)
                    {
                        // The provider is misconfigured or refusing us: hold the line (not counted as an attempt) and stop this pass.
                        await RequeueAsync(db, recipient.Id, now.AddMinutes(5), attempts - 1, "provider_unavailable", ex, ct);
                        log.LogWarning(ex, "Email campaign sender paused its pass: the mail provider is unavailable");
                        stop = true;
                        break;
                    }

                    if (kind == FailureKind.Retryable && attempts < maxAttempts)
                    {
                        var delay = TimeSpan.FromMinutes(Math.Min(30, 2 * Math.Pow(2, attempts)));
                        await RequeueAsync(db, recipient.Id, clock.GetUtcNow().Add(delay), attempts, "retry_later", ex, ct);
                    }
                    else
                    {
                        await FinishAsync(db, recipient.Id, EmailCampaignRecipientStatuses.Failed, Truncate(ex.GetType().Name, 64), Truncate(ex.Message, 300), null, ct);
                    }

                    if (kind == FailureKind.Retryable && consecutiveFailures >= 3)
                    {
                        stop = true;
                        break;
                    }

                    continue;
                }

                // The mail server has the message. Whatever happens to our own bookkeeping from here, it must never be queued again.
                await RecordAcceptedAsync(db, recipient.Id, messageId, ct);
                consecutiveFailures = 0;
                handled++;
            }

            if (stop) break;
        }

        return handled;
    }

    /// <summary>Writes "sent". If the database write fails the line stays "sending" and the stale rule settles it: never requeued, never resent.</summary>
    private async Task RecordAcceptedAsync(LearnerDbContext db, string recipientId, string? messageId, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                await FinishAsync(db, recipientId, EmailCampaignRecipientStatuses.Sent, null, null, messageId, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Email campaign: the mail server accepted line {RecipientId} but recording it failed (attempt {Attempt})", recipientId, attempt);
            }
        }
    }

    private enum FailureKind { Final, Retryable, ProviderUnavailable }

    /// <summary>
    /// Only an answer that proves the message was NOT accepted is retried. Anything ambiguous (a connection dropped while the message
    /// was being sent) is final, because a retry could deliver the same email twice. The order of the cases matters: the specific
    /// mail-library errors come before the general "not configured" family.
    /// </summary>
    private static FailureKind Classify(Exception ex)
    {
        switch (ex)
        {
            case SmtpCommandException command when (int)command.StatusCode is >= 400 and < 500:
                return FailureKind.Retryable;
            case SmtpCommandException:
                return FailureKind.Final;
            case SocketException:
            case SslHandshakeException:
                return FailureKind.Retryable;
            // The Brevo API path reports every refusal as this type; one bad address must not hold the whole round.
            case InvalidOperationException when ex.Message.StartsWith("Brevo email send failed", StringComparison.Ordinal):
                return FailureKind.Final;
            // Also "SMTP disabled / not configured" and MailKit's "not authenticated" errors.
            case InvalidOperationException:
            case AuthenticationException:
                return FailureKind.ProviderUnavailable;
            default:
                return FailureKind.Final;
        }
    }

    private static async Task FinishAsync(
        LearnerDbContext db, string recipientId, string status, string? errorCode, string? errorMessage, string? messageId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var providerId = messageId is null ? null : Truncate(messageId, 200);
        var query = db.EmailCampaignRecipients.Where(r => r.Id == recipientId && r.Status == EmailCampaignRecipientStatuses.Sending);
        if (status == EmailCampaignRecipientStatuses.Sent)
        {
            await query.ExecuteUpdateAsync(set => set
                .SetProperty(r => r.Status, status)
                .SetProperty(r => r.SentAt, (DateTimeOffset?)now)
                .SetProperty(r => r.ProviderMessageId, providerId)
                .SetProperty(r => r.ErrorCode, (string?)null)
                .SetProperty(r => r.ErrorMessage, (string?)null)
                .SetProperty(r => r.NextAttemptAt, (DateTimeOffset?)null)
                .SetProperty(r => r.UpdatedAt, now), CancellationToken.None);
            return;
        }

        await query.ExecuteUpdateAsync(set => set
            .SetProperty(r => r.Status, status)
            .SetProperty(r => r.ErrorCode, errorCode)
            .SetProperty(r => r.ErrorMessage, errorMessage)
            .SetProperty(r => r.NextAttemptAt, (DateTimeOffset?)null)
            .SetProperty(r => r.UpdatedAt, now), CancellationToken.None);
    }

    private static async Task RequeueAsync(
        LearnerDbContext db, string recipientId, DateTimeOffset next, int attemptsSoFar, string code, Exception ex, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var message = Truncate(ex.Message, 300);
        await db.EmailCampaignRecipients
            .Where(r => r.Id == recipientId && r.Status == EmailCampaignRecipientStatuses.Sending)
            .ExecuteUpdateAsync(set => set
                .SetProperty(r => r.Status, EmailCampaignRecipientStatuses.Queued)
                .SetProperty(r => r.Attempts, Math.Max(0, attemptsSoFar))
                .SetProperty(r => r.NextAttemptAt, (DateTimeOffset?)next)
                .SetProperty(r => r.ErrorCode, code)
                .SetProperty(r => r.ErrorMessage, message)
                .SetProperty(r => r.UpdatedAt, now), CancellationToken.None);
    }

    private static async Task CompleteIfDoneAsync(LearnerDbContext db, string roundId, DateTimeOffset now, CancellationToken ct)
    {
        var pending = await db.EmailCampaignRecipients.AsNoTracking().AnyAsync(r => r.RoundId == roundId
            && (r.Status == EmailCampaignRecipientStatuses.Queued || r.Status == EmailCampaignRecipientStatuses.Sending), ct);
        if (pending) return;
        await db.EmailCampaignRounds
            .Where(round => round.Id == roundId && round.State == EmailCampaignRoundStates.Sending)
            .ExecuteUpdateAsync(set => set
                .SetProperty(round => round.State, EmailCampaignRoundStates.Completed)
                .SetProperty(round => round.CompletedAt, now)
                .SetProperty(round => round.UpdatedAt, now), ct);
    }

    private async Task AutoPauseAsync(
        LearnerDbContext db, IReadOnlyList<EmailCampaignRound> rounds, string reason, DateTimeOffset now, CancellationToken ct,
        string fromState = EmailCampaignRoundStates.Sending)
    {
        foreach (var round in rounds)
        {
            var paused = await db.EmailCampaignRounds
                .Where(item => item.Id == round.Id && item.State == fromState)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(item => item.State, EmailCampaignRoundStates.Paused)
                    .SetProperty(item => item.PausedAt, now)
                    .SetProperty(item => item.UpdatedAt, now), ct);
            if (paused == 0) continue;

            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                ActorId = "system:email-campaign-sender",
                ActorName = "Email campaign sender",
                Action = "email_campaign.round_auto_paused",
                ResourceType = "EmailCampaign",
                ResourceId = round.CampaignId,
                Details = JsonSerializer.Serialize(new { roundId = round.Id, reason }),
                OccurredAt = now,
            });
            log.LogWarning("Email campaign round {RoundId} paused automatically: {Reason}", round.Id, reason);
        }

        await db.SaveChangesAsync(ct);
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
