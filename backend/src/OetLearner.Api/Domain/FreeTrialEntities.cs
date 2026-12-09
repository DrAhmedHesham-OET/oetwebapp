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

/// <summary>How a wallet came to exist (<see cref="FreeTrialAccount.GrantSource"/>).</summary>
public static class FreeTrialGrantSources
{
    /// <summary>The learner's own claim under the saved policy.</summary>
    public const string Auto = "auto";

    /// <summary>One account, by an administrator (enable, grant, support correction).</summary>
    public const string Admin = "admin";

    /// <summary>A bulk audience action by an administrator.</summary>
    public const string Bulk = "bulk";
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

    /// <summary>How the wallet came to exist: <c>auto</c> (the learner's own claim under the policy), <c>admin</c> (one account) or <c>bulk</c> (a bulk audience grant). Null until granted.</summary>
    [MaxLength(24)]
    public string? GrantSource { get; set; }

    /// <summary>The eligibility policy version this decision was last made under (0 = before any saved policy). A saved policy makes excluded accounts re-evaluate on their next touch.</summary>
    public int PolicyVersion { get; set; }

    /// <summary>True when support confirmed a device match on this account was a false one: the account is then exempt from the same-device checks (audited).</summary>
    public bool DeviceCleared { get; set; }

    /// <summary>
    /// Optional end of validity (owner brief 9 Dec 2026, "optional validity and expiry controls"). Null = no expiry (the default). Stamped at grant from
    /// <c>free_trial.validity_days</c>; after it the unspent balance cannot start new free attempts (the ledger and balance are kept, never zeroed).
    /// </summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// One saved version of the owner-managed eligibility policy (who may receive the one-time trial). Versions are append-only: a save writes a
/// new row, the highest version is in force, and an older version can be re-saved as a new one (a rollback is a new audited version).
/// Hand-authored migration 20270330090000_FreeTrialAdminControl.
/// </summary>
public class FreeTrialPolicyVersion
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary>1, 2, 3 ... unique. Version 0 is the built-in strict default that applies until the owner saves a policy.</summary>
    public int Version { get; set; }

    /// <summary>The policy as JSON (see FreeTrialPolicy).</summary>
    public string PolicyJson { get; set; } = "{}";

    /// <summary>The preset the policy started from (<c>strict</c>, <c>proposal</c>, <c>open</c>) or <c>custom</c>.</summary>
    [MaxLength(24)]
    public string Preset { get; set; } = "custom";

    /// <summary>Eligibility counts by reason at the moment of the save (JSON), kept so the owner can compare what each version would have granted.</summary>
    public string? CountsJson { get; set; }

    [MaxLength(400)]
    public string Reason { get; set; } = string.Empty;

    [MaxLength(64)]
    public string CreatedBy { get; set; } = default!;

    [MaxLength(128)]
    public string CreatedByName { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// An explicit allow or deny for one verified account (matched by email, and by account id once the address belongs to an account). Deny always
/// wins. An allow lifts only the ordinary commercial and date rules: it never bypasses the verified-email, VPN, device or one-time-grant protections.
/// </summary>
public class FreeTrialOverride
{
    public const string Allow = "allow";
    public const string Deny = "deny";

    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary>The account's email address, lower case. Unique: one override per address.</summary>
    [MaxLength(320)]
    public string EmailKey { get; set; } = default!;

    /// <summary>The account this address belonged to when the override was written (null for an address with no account yet).</summary>
    [MaxLength(64)]
    public string? UserId { get; set; }

    [MaxLength(8)]
    public string Action { get; set; } = Allow;

    [MaxLength(400)]
    public string? Note { get; set; }

    [MaxLength(64)]
    public string CreatedBy { get; set; } = default!;

    [MaxLength(128)]
    public string CreatedByName { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// A hashed device association of an account, written when the account claims the trial (<see cref="Claim"/> true) and when a new device is seen
/// later. A confirmed device (the server-issued device cookie or the app's persistent device id) that already claimed a trial for another account
/// automatically denies the second account; the browser fingerprint is kept as evidence only. Raw identifiers are never stored.
/// </summary>
public class FreeTrialDeviceLink
{
    public const string KindServer = "server";
    public const string KindClient = "client";
    public const string KindPrint = "print";

    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string UserId { get; set; } = default!;

    /// <summary><c>server</c> (server-issued cookie), <c>client</c> (the app's device id) or <c>print</c> (browser fingerprint, evidence only).</summary>
    [MaxLength(8)]
    public string Kind { get; set; } = default!;

    /// <summary>Keyed hash of the identifier.</summary>
    [MaxLength(64)]
    public string Hash { get; set; } = default!;

    /// <summary>True when this device was present at this account's claim (the association the same-device rule compares). False after a support correction.</summary>
    public bool Claim { get; set; }

    public DateTimeOffset FirstSeenAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }

    public int SeenCount { get; set; }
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

    /// <summary>The planning estimate of this attempt's provider cost in USD, fixed when the credits were reserved (migration 20270401090000).</summary>
    public decimal EstimatedCostUsd { get; set; }

    /// <summary>
    /// What the spend caps and the cost dashboard count for this attempt: the estimate at reservation, then the larger of the estimate and the
    /// reconciled provider usage once it is known. A refunded attempt is excluded by its status, never by editing this value.
    /// </summary>
    public decimal CountedCostUsd { get; set; }

    /// <summary>The provider usage recorded for this attempt (the learner's AI usage rows of the skill family inside the attempt window). Null until reconciled.</summary>
    public decimal? ActualCostUsd { get; set; }

    public DateTimeOffset? CostReconciledAt { get; set; }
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
