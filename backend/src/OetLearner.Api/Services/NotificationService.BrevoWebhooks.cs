using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services;

public sealed partial class NotificationService
{
    public async Task<int> HandleBrevoWebhookEventsAsync(string rawPayload, string? providedSecret, CancellationToken ct)
    {
        var settings = await runtimeSettingsProvider.GetAsync(ct);
        var configuredSecret = settings.Email.BrevoWebhookSecret;
        if (string.IsNullOrWhiteSpace(configuredSecret) || !FixedTimeSecretEquals(configuredSecret, providedSecret ?? string.Empty))
        {
            throw ApiException.Unauthorized("invalid_webhook_secret", "The Brevo webhook secret is missing or incorrect.");
        }

        var events = ParseBrevoWebhookEvents(rawPayload);
        var now = timeProvider.GetUtcNow();
        var suppressedCount = 0;

        foreach (var webhookEvent in events)
        {
            if (string.IsNullOrWhiteSpace(webhookEvent.Email) || string.IsNullOrWhiteSpace(webhookEvent.Event)
                || !BrevoTrackedEvents.Contains(webhookEvent.Event))
            {
                continue;
            }

            string normalizedEmail;
            try
            {
                normalizedEmail = AuthEmailAddress.NormalizeOrThrow(webhookEvent.Email);
            }
            catch (ApiException)
            {
                continue;
            }

            var account = await db.ApplicationUserAccounts
                .FirstOrDefaultAsync(a => a.NormalizedEmail == normalizedEmail && a.DeletedAt == null, ct);
            if (account is null)
            {
                continue;
            }

            // A campaign email carries its own ledger line id, so its delivery event updates that line and nothing else: it must
            // never be credited to a sign-in code or to an unrelated notification sent around the same time.
            if (!await RecordCampaignDeliveryOutcomeAsync(webhookEvent, now, ct))
            {
                await RecordOtpDeliveryOutcomeAsync(account.Id, webhookEvent, now, ct);
                await RecordNotificationDeliveryOutcomeAsync(account.Id, webhookEvent, now, ct);
            }

            var eventName = webhookEvent.Event.ToLowerInvariant();
            var isUnsubscribe = string.Equals(eventName, "unsubscribed", StringComparison.OrdinalIgnoreCase);
            var isReputation = BrevoReputationEvents.Contains(eventName);
            if (!isUnsubscribe && !isReputation)
            {
                continue;
            }

            // Marketing unsubscribe must never become a global email kill-switch.
            // Auth/OTP/password-reset keep sending from auth@ regardless.
            var scopedEventKey = isUnsubscribe
                ? EmailLanes.MarketingSuppressionEventKey
                : EmailLanes.NonAuthSuppressionEventKey;

            if (isUnsubscribe)
            {
                var registration = await db.LearnerRegistrationProfiles
                    .FirstOrDefaultAsync(profile => profile.ApplicationUserAccountId == account.Id, ct);
                if (registration is { MarketingOptIn: true })
                {
                    registration.MarketingOptIn = false;
                }
            }

            var alreadySuppressed = await db.NotificationSuppressions.AnyAsync(
                s => s.AuthAccountId == account.Id
                    && s.Channel == NotificationChannel.Email
                    && s.IsActive
                    && s.EventKey == scopedEventKey,
                ct);
            if (alreadySuppressed)
            {
                continue;
            }

            db.NotificationSuppressions.Add(new NotificationSuppression
            {
                Id = Guid.NewGuid(),
                AuthAccountId = account.Id,
                Channel = NotificationChannel.Email,
                EventKey = scopedEventKey,
                IsActive = true,
                ReasonCode = $"brevo_{eventName}",
                Reason = string.IsNullOrWhiteSpace(webhookEvent.Reason)
                    ? $"Brevo reported '{webhookEvent.Event}' for this address."
                    : $"Brevo reported '{webhookEvent.Event}': {webhookEvent.Reason}",
                CreatedByAdminId = "system:brevo-webhook",
                CreatedByAdminName = "Brevo Webhook",
                StartsAt = now,
                ExpiresAt = null,
                CreatedAt = now,
                UpdatedAt = now
            });
            suppressedCount++;
        }

        if (suppressedCount > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Brevo webhook recorded scoped email suppression for {Count} account(s).", suppressedCount);
        }
        else
        {
            await db.SaveChangesAsync(ct);
        }

        return suppressedCount;
    }

    /// <summary>
    /// Records a provider event on the Email Campaigns ledger. The line is found by the id we sent as "X-Mailin-custom", then by the
    /// provider's message id. Returns false (touching nothing) when the event is not for a campaign email. "Delivered" is only ever set
    /// here, from the provider's own event: an accepted message stays "sent" until then.
    /// </summary>
    private async Task<bool> RecordCampaignDeliveryOutcomeAsync(BrevoWebhookEvent webhookEvent, DateTimeOffset now, CancellationToken ct)
    {
        var correlationId = ReadJsonString(webhookEvent.CustomHeader)?.Trim();
        var providerMessageId = EmailSendReceipt.NormalizeMessageId(
            ReadJsonString(webhookEvent.MessageIdHyphenated) ?? ReadJsonString(webhookEvent.MessageIdCamel));

        // "ect-" marks a campaign TEST email: it has no ledger line, but its event must still never be credited to a sign-in code
        // or to an unrelated notification.
        var isCampaignMail = !string.IsNullOrWhiteSpace(correlationId)
            && (correlationId.StartsWith("ecr-", StringComparison.Ordinal) || correlationId.StartsWith("ect-", StringComparison.Ordinal));

        EmailCampaignRecipient? line = null;
        if (!string.IsNullOrWhiteSpace(correlationId) && correlationId.StartsWith("ecr-", StringComparison.Ordinal))
        {
            line = await db.EmailCampaignRecipients.FirstOrDefaultAsync(item => item.Id == correlationId, ct);
        }

        if (line is null && providerMessageId is not null)
        {
            line = await db.EmailCampaignRecipients
                .Where(item => item.ProviderMessageId == providerMessageId)
                .OrderByDescending(item => item.SentAt)
                .FirstOrDefaultAsync(ct);
        }

        if (line is null)
        {
            return isCampaignMail;
        }

        var reason = string.IsNullOrWhiteSpace(webhookEvent.Reason) ? null : webhookEvent.Reason.Trim();
        var finalNegative = line.Status is EmailCampaignRecipientStatuses.Bounced or EmailCampaignRecipientStatuses.Failed;
        switch (webhookEvent.Event!.ToLowerInvariant())
        {
            case "delivered":
                // The provider's word wins over our own bookkeeping: a line the sender could not confirm (marked failed after a restart)
                // that the provider says was delivered is a delivered line.
                if (line.Status == EmailCampaignRecipientStatuses.Sent
                    || (line.Status == EmailCampaignRecipientStatuses.Failed && line.ErrorCode == "interrupted_unconfirmed"))
                {
                    line.Status = EmailCampaignRecipientStatuses.Delivered;
                    line.DeliveredAt = now;
                    line.ErrorCode = null;
                    line.ErrorMessage = null;
                }

                break;
            case "hard_bounce":
            case "invalid_email":
            case "blocked":
            case "spam":
                line.Status = EmailCampaignRecipientStatuses.Bounced;
                line.BouncedAt = now;
                line.ErrorCode = $"brevo_{webhookEvent.Event.ToLowerInvariant()}";
                line.ErrorMessage = reason is null ? webhookEvent.Event : reason.Length <= 300 ? reason : reason[..300];
                break;
            case "soft_bounce":
                // Temporary: the provider keeps trying. Keep the state, remember why.
                line.ErrorCode = "brevo_soft_bounce";
                line.ErrorMessage = reason is null ? "soft_bounce" : reason.Length <= 300 ? reason : reason[..300];
                break;
            case "error":
                if (!finalNegative && line.Status != EmailCampaignRecipientStatuses.Delivered)
                {
                    line.Status = EmailCampaignRecipientStatuses.Failed;
                    line.ErrorCode = "brevo_error";
                    line.ErrorMessage = reason is null ? "error" : reason.Length <= 300 ? reason : reason[..300];
                }

                break;
            case "click":
                line.ClickedAt ??= now;
                break;
            case "unsubscribed":
                line.UnsubscribedAt ??= now;
                break;
        }

        line.UpdatedAt = now;
        return true;
    }

    private async Task RecordOtpDeliveryOutcomeAsync(
        string authAccountId,
        BrevoWebhookEvent webhookEvent,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var challenge = await db.EmailOtpChallenges
            .Where(item => item.ApplicationUserAccountId == authAccountId
                && item.DeliveryChannel == "email"
                && item.VerifiedAt == null)
            .OrderByDescending(item => item.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (challenge is null)
        {
            return;
        }

        challenge.DeliveryStatus = webhookEvent.Event.ToLowerInvariant();
        challenge.DeliveryReason = string.IsNullOrWhiteSpace(webhookEvent.Reason) ? null : webhookEvent.Reason.Trim();
        challenge.DeliveryUpdatedAt = now;
    }

    private async Task RecordNotificationDeliveryOutcomeAsync(
        string authAccountId,
        BrevoWebhookEvent webhookEvent,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var status = MapBrevoDeliveryStatus(webhookEvent.Event);
        if (status is null)
        {
            return;
        }

        var providerMessageId = EmailSendReceipt.NormalizeMessageId(
            ReadJsonString(webhookEvent.MessageIdHyphenated) ?? ReadJsonString(webhookEvent.MessageIdCamel));
        var correlationId = ReadJsonString(webhookEvent.CustomHeader)?.Trim();

        NotificationDeliveryAttempt? target = null;

        // 1. The attempt id we sent as "X-Mailin-custom" comes back in the provider's event: the exact attempt, nothing else.
        if (!string.IsNullOrWhiteSpace(correlationId) && correlationId.StartsWith("nda-", StringComparison.Ordinal))
        {
            target = await db.NotificationDeliveryAttempts
                .Where(attempt => attempt.Id == correlationId && attempt.Channel == NotificationChannel.Email)
                .FirstOrDefaultAsync(ct);
        }

        // 2. The provider's own message id, when the send reply gave it to us.
        if (target is null && providerMessageId is not null)
        {
            target = await db.NotificationDeliveryAttempts
                .Where(attempt => attempt.Channel == NotificationChannel.Email && attempt.MessageId == providerMessageId)
                .OrderByDescending(attempt => attempt.AttemptedAt)
                .FirstOrDefaultAsync(ct);
        }

        // 3. Neither matched (an older send, or a relay that does not echo the header): keep the previous behaviour and credit
        //    the newest accepted e-mail of the last 24 hours. This never overrides 1 or 2.
        if (target is null)
        {
            target = await db.NotificationDeliveryAttempts
                .Where(attempt =>
                    attempt.AuthAccountId == authAccountId
                    && attempt.Channel == NotificationChannel.Email
                    && attempt.Status == NotificationDeliveryStatus.Sent
                    && attempt.AttemptedAt >= now.AddHours(-OetLearner.Api.Services.TunableConfig.Tunables.NotifyEmailWebhookFallbackHours.Value))
                .OrderByDescending(attempt => attempt.AttemptedAt)
                .FirstOrDefaultAsync(ct);
        }

        if (target is null || !ShouldAdvanceDeliveryStatus(target.Status, status.Value))
        {
            return;
        }

        target.Status = status.Value;
        target.ErrorCode = $"brevo_{webhookEvent.Event!.ToLowerInvariant()}";
        target.ErrorMessage = string.IsNullOrWhiteSpace(webhookEvent.Reason) ? webhookEvent.Event : webhookEvent.Reason;
        target.CompletedAt = now;
    }

    private static string? ReadJsonString(JsonElement? element)
        => element is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    /// <summary>
    /// A provider event only ever moves an attempt FORWARD (sent, delivered, opened, clicked). A late or repeated
    /// "delivered" never downgrades an opened e-mail, and a bounce or complaint always wins over a delivery.
    /// </summary>
    private static bool ShouldAdvanceDeliveryStatus(NotificationDeliveryStatus current, NotificationDeliveryStatus incoming)
    {
        // A bounce, a complaint or an unsubscribe is final: a later event never turns it back into a delivery.
        if (current == incoming
            || current is NotificationDeliveryStatus.Bounced or NotificationDeliveryStatus.Failed or NotificationDeliveryStatus.Unsubscribed)
        {
            return false;
        }

        static int Rank(NotificationDeliveryStatus status) => status switch
        {
            NotificationDeliveryStatus.Sent => 1,
            NotificationDeliveryStatus.Delivered => 2,
            NotificationDeliveryStatus.Opened => 3,
            NotificationDeliveryStatus.Clicked => 4,
            _ => 0
        };

        var terminalNegative = incoming is NotificationDeliveryStatus.Bounced
            or NotificationDeliveryStatus.Failed
            or NotificationDeliveryStatus.Unsubscribed;
        return terminalNegative || Rank(incoming) > Rank(current);
    }

    private static NotificationDeliveryStatus? MapBrevoDeliveryStatus(string eventName)
        => eventName.ToLowerInvariant() switch
        {
            "delivered" => NotificationDeliveryStatus.Delivered,
            "unique_opened" or "opened" => NotificationDeliveryStatus.Opened,
            "click" => NotificationDeliveryStatus.Clicked,
            "hard_bounce" or "soft_bounce" or "blocked" or "invalid_email" or "error" => NotificationDeliveryStatus.Bounced,
            "unsubscribed" => NotificationDeliveryStatus.Unsubscribed,
            "spam" => NotificationDeliveryStatus.Failed,
            _ => null
        };

    private static bool FixedTimeSecretEquals(string configured, string provided)
    {
        var configuredBytes = System.Text.Encoding.UTF8.GetBytes(configured);
        var providedBytes = System.Text.Encoding.UTF8.GetBytes(provided);
        return configuredBytes.Length == providedBytes.Length
            && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(configuredBytes, providedBytes);
    }

    private static List<BrevoWebhookEvent> ParseBrevoWebhookEvents(string rawPayload)
    {
        if (string.IsNullOrWhiteSpace(rawPayload))
        {
            return [];
        }

        try
        {
            var trimmed = rawPayload.TrimStart();
            if (trimmed.StartsWith('['))
            {
                return System.Text.Json.JsonSerializer.Deserialize<List<BrevoWebhookEvent>>(rawPayload) ?? [];
            }

            var single = System.Text.Json.JsonSerializer.Deserialize<BrevoWebhookEvent>(rawPayload);
            return single is null ? [] : [single];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private sealed record BrevoWebhookEvent(
        [property: System.Text.Json.Serialization.JsonPropertyName("event")] string? Event,
        [property: System.Text.Json.Serialization.JsonPropertyName("email")] string? Email,
        [property: System.Text.Json.Serialization.JsonPropertyName("reason")] string? Reason,
        // Brevo's transactional webhook names the message "message-id" ("<...@smtp-relay.mailin.fr>"); "messageId" is
        // accepted too, because the send API spells it that way.
        // Read as raw JSON: a payload that spells the id as a number must never make the whole batch unreadable.
        [property: System.Text.Json.Serialization.JsonPropertyName("message-id")] JsonElement? MessageIdHyphenated = null,
        [property: System.Text.Json.Serialization.JsonPropertyName("messageId")] JsonElement? MessageIdCamel = null,
        // The value of the "X-Mailin-custom" header we sent (the delivery attempt id), echoed back by the provider.
        [property: System.Text.Json.Serialization.JsonPropertyName("X-Mailin-custom")] JsonElement? CustomHeader = null);
}
