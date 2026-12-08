using System.ComponentModel.DataAnnotations;

namespace OetLearner.Api.Domain;

// One-time 600-credit Free Practice Trial (owner specification of 8 Dec 2026, docs/FREE-TRIAL-600-CREDITS-2026-12-08.md).
// A separate promotional wallet beside billing: it never reads or writes a paid balance, an entitlement or an expiry.
// Hand-authored migration 20270328090000_FreeTrialOneTime (ModelSnapshot updated).

public static class FreeTrialStatuses
{
    /// <summary>The wallet was granted (once). Its balance may be anything from the allocation down to 0; it never refills.</summary>
    public const string Granted = "granted";

    /// <summary>Held for an administrator (a shared network or device, a soft link). No credits until approved.</summary>
    public const string PendingReview = "pending_review";

    /// <summary>Refused: a linked duplicate of an account that already had the trial, free practice or paid access, or an admin denial.</summary>
    public const string Denied = "denied";

    /// <summary>The account had paid access (now or before): the trial is not offered and its paid access is untouched.</summary>
    public const string NotOffered = "not_offered";

    /// <summary>The account already used free practice (the weekly campaign): the trial counts as redeemed.</summary>
    public const string Redeemed = "redeemed";

    public static readonly string[] All = [Granted, PendingReview, Denied, NotOffered, Redeemed];
}

public static class FreeTrialLedgerKinds
{
    public const string Allocation = "allocation";
    public const string Reservation = "reservation";
    public const string Settlement = "settlement";
    public const string Refund = "refund";
    public const string Adjustment = "adjustment";
}

public static class FreeTrialReservationStatuses
{
    public const string Reserved = "reserved";
    public const string Settled = "settled";
    public const string Refunded = "refunded";
}

/// <summary>One per account, ever (unique on <see cref="UserId"/>). Holds the wallet and the eligibility decision.</summary>
public class FreeTrialAccount
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(24)]
    public string Status { get; set; } = FreeTrialStatuses.PendingReview;

    /// <summary>Comma-separated reason codes for the decision (for example <c>shared_network,shared_device</c>). Admin-only.</summary>
    [MaxLength(400)]
    public string? ReasonCodes { get; set; }

    /// <summary>Credits granted (0 until granted). Never changed after the allocation: there is no second allocation.</summary>
    public int Allocated { get; set; }

    /// <summary>Credits the learner can still spend. Never negative (database check constraint).</summary>
    public int Balance { get; set; }

    /// <summary>Credits held by an attempt that is not settled yet.</summary>
    public int Reserved { get; set; }

    /// <summary>Credits used by settled attempts.</summary>
    public int Spent { get; set; }

    /// <summary>Automatic failure refunds received (bounded by <c>free_trial.retry_limit</c>).</summary>
    public int RefundCount { get; set; }

    public DateTimeOffset? GrantedAt { get; set; }

    /// <summary>SHA-256 of the canonical email (lower case; Gmail dots and +tags removed). Finds the same mailbox on another account without storing it twice.</summary>
    [MaxLength(64)]
    public string? EmailHash { get; set; }

    /// <summary>Keyed hash of the app's persistent device ID when the claim was made.</summary>
    [MaxLength(64)]
    public string? DeviceHash { get; set; }

    /// <summary>Keyed hash of the browser fingerprint the client sent with the claim.</summary>
    [MaxLength(64)]
    public string? FingerprintHash { get; set; }

    /// <summary>Keyed hash of the network address the claim came from (the address itself is never stored).</summary>
    [MaxLength(64)]
    public string? IpHash { get; set; }

    [MaxLength(8)]
    public string? CountryCode { get; set; }

    /// <summary>Admin-only JSON evidence for the decision (counts and matched account ids, never raw identifiers).</summary>
    public string? EvidenceJson { get; set; }

    [MaxLength(64)]
    public string? ReviewedBy { get; set; }

    [MaxLength(128)]
    public string? ReviewedByName { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    [MaxLength(400)]
    public string? ReviewNote { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Immutable ledger of the wallet. Every row has its own transaction id and a unique idempotency key, so a retry never writes twice.</summary>
public class FreeTrialLedgerEntry
{
    /// <summary>The transaction id (<c>ftx-...</c>).</summary>
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(16)]
    public string Kind { get; set; } = default!;

    /// <summary>Credits moved by this row (always positive; the kind says the direction).</summary>
    public int Units { get; set; }

    /// <summary>The spendable balance right after this row.</summary>
    public int BalanceAfter { get; set; }

    [MaxLength(64)]
    public string? ReservationId { get; set; }

    [MaxLength(200)]
    public string? AttemptKey { get; set; }

    [MaxLength(16)]
    public string? Skill { get; set; }

    [MaxLength(64)]
    public string? ContentId { get; set; }

    [MaxLength(240)]
    public string IdempotencyKey { get; set; } = default!;

    [MaxLength(200)]
    public string? Reason { get; set; }

    [MaxLength(64)]
    public string? ActorId { get; set; }

    [MaxLength(128)]
    public string? ActorName { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Credits held for one attempt (unique on the attempt key): settled once on delivery, or refunded once on a verified failure.</summary>
public class FreeTrialReservation
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(200)]
    public string AttemptKey { get; set; } = default!;

    [MaxLength(16)]
    public string Skill { get; set; } = default!;

    [MaxLength(32)]
    public string Mode { get; set; } = default!;

    [MaxLength(64)]
    public string? ContentId { get; set; }

    public int Units { get; set; }

    [MaxLength(16)]
    public string Status { get; set; } = FreeTrialReservationStatuses.Reserved;

    /// <summary>Until then this attempt is the wallet's one active free attempt (unless it finished earlier).</summary>
    public DateTimeOffset ActiveUntil { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? SettledAt { get; set; }

    public DateTimeOffset? RefundedAt { get; set; }

    [MaxLength(200)]
    public string? OutcomeReason { get; set; }
}

/// <summary>The curated Free Practice Centre catalogue: content an administrator selected and quality-approved, per skill and profession.</summary>
public class FreeTrialContentItem
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(16)]
    public string Skill { get; set; } = default!;

    /// <summary>A profession id, or <c>all</c> for an item every profession sees (Listening and Reading are shared across professions).</summary>
    [MaxLength(64)]
    public string ProfessionId { get; set; } = "all";

    /// <summary>A Listening/Reading paper id, a Writing scenario id or a Speaking role-play card id.</summary>
    [MaxLength(64)]
    public string ContentId { get; set; } = default!;

    [MaxLength(300)]
    public string Title { get; set; } = default!;

    public int SortOrder { get; set; }

    public bool Active { get; set; } = true;

    public bool QualityApproved { get; set; }

    [MaxLength(64)]
    public string? ApprovedBy { get; set; }

    [MaxLength(128)]
    public string? ApprovedByName { get; set; }

    public DateTimeOffset? ApprovedAt { get; set; }

    [MaxLength(64)]
    public string CreatedBy { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>An administrator's statement that two accounts belong to the same person (one row per direction is not needed: stored once, read both ways).</summary>
public class FreeTrialAccountLink
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    [MaxLength(64)]
    public string LinkedUserId { get; set; } = default!;

    [MaxLength(400)]
    public string? Note { get; set; }

    [MaxLength(64)]
    public string CreatedBy { get; set; } = default!;

    [MaxLength(128)]
    public string CreatedByName { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Protection and analytics events (VPN, unverified email, blocked claim, upgrade click ...). Hashed identifiers only; deleted after the retention period.</summary>
public class FreeTrialEvent
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string? UserId { get; set; }

    [MaxLength(40)]
    public string Kind { get; set; } = default!;

    [MaxLength(400)]
    public string? Detail { get; set; }

    [MaxLength(64)]
    public string? IpHash { get; set; }

    [MaxLength(64)]
    public string? DeviceHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
