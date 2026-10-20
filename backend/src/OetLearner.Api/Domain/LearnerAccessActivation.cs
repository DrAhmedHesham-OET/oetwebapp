using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

/// <summary>What an activation row points at.</summary>
public static class LearnerAccessActivationKinds
{
    /// <summary>A <see cref="Subscription"/> (course / package / recalls plan) that became usable.</summary>
    public const string Subscription = "subscription";

    /// <summary>A <see cref="SubscriptionItem"/> (add-on, assessment pack, credits package) that became usable.</summary>
    public const string Item = "item";

    /// <summary>
    /// One admin action that changed what a learner can reach (content added or removed, a package removed or paused,
    /// dates changed). Carries its own item-level description in <see cref="LearnerAccessActivation.DetailsJson"/>.
    /// </summary>
    public const string Change = "change";
}

/// <summary>Where the access-confirmation e-mail for a delivered activation stands.</summary>
public static class LearnerAccessEmailStates
{
    /// <summary>The e-mail event was handed to the notification pipeline (once).</summary>
    public const string Sent = "sent";

    /// <summary>
    /// The learner's address is not verified: no access e-mail goes to it. The dashboard confirmation and the bell are
    /// unaffected, a verification request was sent, and the one consolidated e-mail follows automatically on verification.
    /// </summary>
    public const string HeldUnverified = "held_unverified";

    /// <summary>The held e-mail was dropped (the access is no longer usable, or the hold outlived its window).</summary>
    public const string Skipped = "skipped";
}

/// <summary>Delivery state of one activation. Stored as plain lower-case text so it stays readable in SQL.</summary>
public static class LearnerAccessActivationStatuses
{
    /// <summary>Recorded in the same transaction as the grant; waiting for the worker (or for a future start date).</summary>
    public const string Pending = "pending";

    /// <summary>Claimed by a worker tick. A claim older than a few minutes is treated as abandoned and re-claimed.</summary>
    public const string Processing = "processing";

    /// <summary>The in-app record and the email were handed to the notification pipeline.</summary>
    public const string Delivered = "delivered";

    /// <summary>Deliberately not communicated (not usable access, replaced scaffold, stale, kill switch...). See StatusReason.</summary>
    public const string Skipped = "skipped";
}

/// <summary>How the learner is told about the change. Never invents a purchase for a restoration or an extension.</summary>
public static class LearnerAccessActivationLabels
{
    public const string New = "new";
    public const string Restored = "restored";
    public const string Extended = "extended";

    /// <summary>An admin modified existing access (content added or removed, package removed or paused, dates changed).</summary>
    public const string Updated = "updated";
}

/// <summary>Which authoritative state change produced the activation (developer evidence only).</summary>
public static class LearnerAccessActivationTriggers
{
    /// <summary>Subscription row created already Active/Trial (admin Quick Grant, manual allocation).</summary>
    public const string DirectGrant = "direct_grant";

    /// <summary>Draft to Active: verified payment with automatic digital fulfilment.</summary>
    public const string PaymentAuto = "payment_auto";

    /// <summary>Pending to Active: approval / Mark Fulfilled / manual payment approval released real access.</summary>
    public const string PendingReleased = "pending_released";

    /// <summary>Suspended, Cancelled or Expired back to Active.</summary>
    public const string Restored = "restored";

    /// <summary>An add-on / assessment / credits item row created Active.</summary>
    public const string ItemAdded = "item_added";

    /// <summary>Admin changed the learner's content scope (Recalls sets, materials, videos) or module switches.</summary>
    public const string ContentChanged = "content_changed";

    /// <summary>Admin removed a package from the learner.</summary>
    public const string PackageRemoved = "package_removed";

    /// <summary>Admin paused (suspended) a package.</summary>
    public const string PackageSuspended = "package_suspended";

    /// <summary>Admin changed a package's start or end date.</summary>
    public const string DatesChanged = "dates_changed";

    /// <summary>Admin removed an add-on / assessment item.</summary>
    public const string AddonRemoved = "addon_removed";
}

/// <summary>
/// One "learner access became usable" event, written by <c>LearnerAccessActivationInterceptor</c> in the SAME database
/// transaction as the entitlement change (outbox). A background worker delivers it after the commit, so an email or
/// notification failure can never roll back the granted access, and a duplicate webhook / approval / retry cannot send a
/// second confirmation (the row only exists for a real state change, and <see cref="DedupeKey"/> is unique).
///
/// <para>
/// The row stores identity and timing only. The product name, category, dates and destination are resolved from the
/// saved catalogue and the live entitlement at delivery time, and the worker re-verifies that the access is genuinely
/// usable at that moment (started, within expiry, released, correct status) before saying so.
/// </para>
/// </summary>
public class LearnerAccessActivation
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    /// <summary><see cref="LearnerAccessActivationKinds"/>.</summary>
    [MaxLength(24)]
    public string Kind { get; set; } = default!;

    /// <summary><see cref="Subscription.Id"/> or <see cref="SubscriptionItem.Id"/>.</summary>
    [MaxLength(64)]
    public string EntityId { get; set; } = default!;

    /// <summary>1 for the first time this entitlement became usable, 2 for the next re-activation, and so on.</summary>
    public int ActivationVersion { get; set; }

    /// <summary>Unique: <c>userId|kind|entityId|vN</c>.</summary>
    [MaxLength(200)]
    public string DedupeKey { get; set; } = default!;

    /// <summary>All rows recorded by one save share a batch so they leave as one email.</summary>
    [MaxLength(64)]
    public string BatchId { get; set; } = default!;

    /// <summary><see cref="LearnerAccessActivationLabels"/>.</summary>
    [MaxLength(16)]
    public string Label { get; set; } = LearnerAccessActivationLabels.New;

    /// <summary><see cref="LearnerAccessActivationTriggers"/>.</summary>
    [MaxLength(32)]
    public string Trigger { get; set; } = default!;

    /// <summary><see cref="LearnerAccessActivationStatuses"/>.</summary>
    [MaxLength(16)]
    public string Status { get; set; } = LearnerAccessActivationStatuses.Pending;

    [MaxLength(64)]
    public string? StatusReason { get; set; }

    /// <summary>When the access starts (a future start date schedules the notice for then).</summary>
    public DateTimeOffset EffectiveAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ClaimedAt { get; set; }

    public int Attempts { get; set; }

    // ── Resolved at delivery from the saved catalogue / entitlement ───────────────────────────────

    [MaxLength(64)]
    public string? ProductCode { get; set; }

    [MaxLength(200)]
    public string? ProductName { get; set; }

    /// <summary>course | recalls | assessment | book | package.</summary>
    [MaxLength(24)]
    public string? ProductCategory { get; set; }

    [MaxLength(200)]
    public string? ActionPath { get; set; }

    [MaxLength(48)]
    public string? ActionLabel { get; set; }

    public DateTimeOffset? StartsAt { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    // ── Delivery evidence ────────────────────────────────────────────────────────────────────────

    /// <summary>The in-app (bell / feed) notification event for this item.</summary>
    [MaxLength(64)]
    public string? NotificationEventId { get; set; }

    /// <summary>The single email event shared by every item delivered in the same tick.</summary>
    [MaxLength(64)]
    public string? EmailEventId { get; set; }

    public DateTimeOffset? DeliveredAt { get; set; }

    /// <summary>Server-side acknowledgement of the one-time dashboard confirmation (cross-device, never browser storage).</summary>
    public DateTimeOffset? AcknowledgedAt { get; set; }

    /// <summary><see cref="LearnerAccessEmailStates"/>; null until the delivery decision is made.</summary>
    [MaxLength(24)]
    public string? EmailState { get; set; }

    /// <summary>JSON array of the individual changes for a <see cref="LearnerAccessActivationKinds.Change"/> row.</summary>
    public string? DetailsJson { get; set; }
}
