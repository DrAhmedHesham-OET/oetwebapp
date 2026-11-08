using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

// Admin > Email Campaigns (owner handover V4.0, 8 Nov 2026): one reusable campaign tool. Nothing here knows about a particular
// season, offer or coupon: the subject matter is data. See docs/EMAIL-CAMPAIGNS.md.

/// <summary>Where the single call-to-action button goes.</summary>
public static class EmailCampaignDestinationKinds
{
    /// <summary>No button.</summary>
    public const string None = "none";

    /// <summary>The real Subscription &amp; Packages page of the Web App.</summary>
    public const string Packages = "packages";

    /// <summary>A page from the approved in-app destination list (the companion's verified route registry).</summary>
    public const string AppPage = "app_page";

    /// <summary>A verified public https address.</summary>
    public const string CustomUrl = "custom_url";

    public static readonly IReadOnlyList<string> All = [None, Packages, AppPage, CustomUrl];
}

/// <summary>Who a campaign may reach before the per-person suppression rules are applied.</summary>
public static class EmailCampaignAudienceModes
{
    /// <summary>Every registered, verified account that has not unsubscribed or been suppressed (Google and Apple sign-ins included).</summary>
    public const string AllRegistered = "all_registered";

    /// <summary>Only accounts that ticked the marketing box at sign-up.</summary>
    public const string OptedIn = "opted_in";

    public static readonly IReadOnlyList<string> All = [AllRegistered, OptedIn];
}

/// <summary>How a send round picks its people.</summary>
public static class EmailCampaignRoundModes
{
    /// <summary>The next people not yet targeted by this campaign.</summary>
    public const string Next = "next";

    /// <summary>An intentional repeat to people already targeted.</summary>
    public const string Resend = "resend";
}

/// <summary>Which previous people a resend repeats.</summary>
public static class EmailCampaignResendScopes
{
    /// <summary>Everyone in one earlier round.</summary>
    public const string Round = "round";

    /// <summary>Everyone the campaign ever targeted.</summary>
    public const string All = "all";

    /// <summary>People whose send failed and who have no accepted send in this campaign.</summary>
    public const string Failed = "failed";
}

/// <summary>Lifecycle of one send round. Stored as lower-case text so it stays readable in SQL.</summary>
public static class EmailCampaignRoundStates
{
    /// <summary>People are chosen and queued; nothing is sent before the scheduled time.</summary>
    public const string Scheduled = "scheduled";
    public const string Sending = "sending";
    public const string Paused = "paused";
    public const string Completed = "completed";
    public const string Cancelled = "cancelled";

    /// <summary>A round in one of these states blocks the next one: rounds never overlap.</summary>
    public static bool IsActive(string state) => state is Scheduled or Sending or Paused;
}

/// <summary>Per-person delivery state. "Sent" means the provider accepted the message; only a delivery event makes it "delivered".</summary>
public static class EmailCampaignRecipientStatuses
{
    public const string Queued = "queued";
    public const string Sending = "sending";
    public const string Sent = "sent";
    public const string Delivered = "delivered";
    public const string Failed = "failed";
    public const string Bounced = "bounced";

    /// <summary>Dropped at send time (unsubscribed, suppressed, no longer eligible). Counts as targeted.</summary>
    public const string Skipped = "skipped";

    /// <summary>Never attempted because the round was cancelled. Does not count as targeted: the person can be chosen again.</summary>
    public const string Cancelled = "cancelled";
}

/// <summary>The email campaign itself: wording, poster, optional coupon, button and audience setting. Every field is editable and reusable.</summary>
[Index(nameof(IsTemplate), nameof(UpdatedAt))]
public class EmailCampaign
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(200)]
    public string Name { get; set; } = default!;

    [MaxLength(300)]
    public string Subject { get; set; } = default!;

    /// <summary>Optional inbox preview text.</summary>
    [MaxLength(300)]
    public string? Preheader { get; set; }

    /// <summary>Optional large headline above the message.</summary>
    [MaxLength(200)]
    public string? Headline { get; set; }

    /// <summary>The owner-written message in the small safe markup read by <c>EmailCampaignMarkup</c>.</summary>
    public string BodyMarkup { get; set; } = string.Empty;

    /// <summary>File name under the public campaign image path (token + extension); null when there is no poster.</summary>
    [MaxLength(300)]
    public string? ImageStorageKey { get; set; }

    [MaxLength(300)]
    public string? ImageAltText { get; set; }

    [MaxLength(80)]
    public string? CtaLabel { get; set; }

    /// <summary><see cref="EmailCampaignDestinationKinds"/>.</summary>
    [MaxLength(24)]
    public string DestinationKind { get; set; } = EmailCampaignDestinationKinds.None;

    /// <summary>The approved page id for <c>app_page</c>, the address for <c>custom_url</c>.</summary>
    [MaxLength(1000)]
    public string? DestinationValue { get; set; }

    /// <summary>The existing discount code (BillingCoupon id) this campaign carries to checkout. Null = no coupon.</summary>
    [MaxLength(64)]
    public string? CouponId { get; set; }

    [MaxLength(64)]
    public string? CouponCode { get; set; }

    /// <summary>Optional applicable terms shown under the code.</summary>
    [MaxLength(500)]
    public string? TermsText { get; set; }

    /// <summary><see cref="EmailCampaignAudienceModes"/>.</summary>
    [MaxLength(24)]
    public string AudienceMode { get; set; } = EmailCampaignAudienceModes.AllRegistered;

    /// <summary>The same segment filter notification campaigns use ("{}" = every learner).</summary>
    [MaxLength(2000)]
    public string SegmentJson { get; set; } = "{}";

    /// <summary>Starts at 1 and rises with every change to what the recipient sees.</summary>
    public int ContentVersion { get; set; } = 1;

    public bool IsTemplate { get; set; }

    [MaxLength(64)]
    public string? DuplicatedFromId { get; set; }

    /// <summary>The content version a test email was last sent for. A real round needs it to equal <see cref="ContentVersion"/>.</summary>
    public int LastTestVersion { get; set; }

    public DateTimeOffset? LastTestAt { get; set; }

    [MaxLength(256)]
    public string? LastTestTo { get; set; }

    [MaxLength(64)]
    public string CreatedByAdminId { get; set; } = default!;

    [MaxLength(128)]
    public string CreatedByAdminName { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One approved send: an exact cohort, the exact content that goes to it, and who approved it.</summary>
[Index(nameof(CampaignId), nameof(Number), IsUnique = true)]
[Index(nameof(CampaignId), nameof(RequestKey), IsUnique = true)]
[Index(nameof(State), nameof(ScheduledAt))]
public class EmailCampaignRound
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string CampaignId { get; set; } = default!;

    /// <summary>1, 2, 3 ... within the campaign.</summary>
    public int Number { get; set; }

    /// <summary><see cref="EmailCampaignRoundModes"/>.</summary>
    [MaxLength(16)]
    public string Mode { get; set; } = EmailCampaignRoundModes.Next;

    /// <summary><see cref="EmailCampaignResendScopes"/>; null for a "next" round.</summary>
    [MaxLength(16)]
    public string? ResendScope { get; set; }

    [MaxLength(64)]
    public string? ResendOfRoundId { get; set; }

    /// <summary>The number the owner asked for (100, 200, a custom number); null = all remaining / the whole resend scope.</summary>
    public int? RequestedBatchSize { get; set; }

    /// <summary>People actually queued.</summary>
    public int IntendedCount { get; set; }

    /// <summary>Counts the owner confirmed on screen when approving.</summary>
    public int EligibleAtSelection { get; set; }

    public int PreviouslyTargeted { get; set; }

    /// <summary><see cref="EmailCampaignRoundStates"/>.</summary>
    [MaxLength(16)]
    public string State { get; set; } = EmailCampaignRoundStates.Sending;

    public int ContentVersion { get; set; }

    /// <summary>Everything the recipient sees, frozen when the round is approved: later edits never change a round already approved.</summary>
    public string ContentSnapshotJson { get; set; } = "{}";

    [MaxLength(24)]
    public string AudienceMode { get; set; } = EmailCampaignAudienceModes.AllRegistered;

    [MaxLength(2000)]
    public string SegmentJson { get; set; } = "{}";

    /// <summary>Client-generated key: a double click, a reload or a retried request returns this round and never creates a second.</summary>
    [MaxLength(64)]
    public string RequestKey { get; set; } = default!;

    [MaxLength(64)]
    public string ApprovedByAdminId { get; set; } = default!;

    [MaxLength(128)]
    public string ApprovedByAdminName { get; set; } = default!;

    public DateTimeOffset ApprovedAt { get; set; }

    public DateTimeOffset? ScheduledAt { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? PausedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One person in one round: the ledger line. The unique (round, address) index and the unique idempotency key stop a second line for
/// the same person in the same round; the claim from queued to sending (one conditional update) stops a second send of one line.
/// </summary>
[Index(nameof(RoundId), nameof(NormalizedEmail), IsUnique = true)]
[Index(nameof(IdempotencyKey), IsUnique = true)]
[Index(nameof(ClickToken), IsUnique = true)]
[Index(nameof(CampaignId), nameof(NormalizedEmail))]
[Index(nameof(RoundId), nameof(Status))]
[Index(nameof(ProviderMessageId))]
public class EmailCampaignRecipient
{
    /// <summary>"ecr-" + 32 hex. Sent to the provider as the correlation header, so its delivery event finds this exact line.</summary>
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string CampaignId { get; set; } = default!;

    [MaxLength(64)]
    public string RoundId { get; set; } = default!;

    [MaxLength(64)]
    public string AccountId { get; set; } = default!;

    /// <summary>The address as stored on the account.</summary>
    [MaxLength(256)]
    public string Email { get; set; } = default!;

    /// <summary>The deduplication key across rounds (the account's normalised address).</summary>
    [MaxLength(256)]
    public string NormalizedEmail { get; set; } = default!;

    /// <summary><see cref="EmailCampaignRecipientStatuses"/>.</summary>
    [MaxLength(16)]
    public string Status { get; set; } = EmailCampaignRecipientStatuses.Queued;

    [MaxLength(120)]
    public string IdempotencyKey { get; set; } = default!;

    /// <summary>Opaque random token in this person's links (button, unsubscribe). It names no address and no account.</summary>
    [MaxLength(32)]
    public string ClickToken { get; set; } = default!;

    public int Attempts { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    [MaxLength(200)]
    public string? ProviderMessageId { get; set; }

    [MaxLength(64)]
    public string? ErrorCode { get; set; }

    [MaxLength(300)]
    public string? ErrorMessage { get; set; }

    public DateTimeOffset? ClaimedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public DateTimeOffset? DeliveredAt { get; set; }

    public DateTimeOffset? BouncedAt { get; set; }

    public DateTimeOffset? ClickedAt { get; set; }

    public DateTimeOffset? UnsubscribedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
