using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

// Owner spec "Advertising sales funnel & payment conversion upgrade" v1.2 (1 Dec 2026), docs/ADS-FUNNEL-2026-12-01.md.

/// <summary>
/// One admin payment alert (email to support@ or WhatsApp) with its own delivery log: claimed, sent, retried with
/// growing waits, or failed for good. <see cref="DedupeKey"/> is unique, so a repeated event (webhook retry, a second
/// server, a re-scan) never sends twice. A deliberate admin "Resend" writes a new row with its own key.
/// </summary>
[Index(nameof(DedupeKey), IsUnique = true)]
[Index(nameof(Status), nameof(NextAttemptAt))]
[Index(nameof(QuoteId))]
[Index(nameof(CreatedAt))]
public class AdminPaymentAlert
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(200)]
    public string DedupeKey { get; set; } = default!;

    /// <summary>receipt_submitted | payment_confirmed | receipt_approved | receipt_rejected | sla_reminder | test.</summary>
    [MaxLength(32)]
    public string EventKind { get; set; } = default!;

    /// <summary>email | whatsapp.</summary>
    [MaxLength(16)]
    public string Channel { get; set; } = default!;

    [MaxLength(64)]
    public string? QuoteId { get; set; }

    [MaxLength(64)]
    public string? ManualPaymentRequestId { get; set; }

    public Guid? PaymentTransactionId { get; set; }

    [MaxLength(256)]
    public string Recipient { get; set; } = default!;

    [MaxLength(300)]
    public string? Subject { get; set; }

    /// <summary>The rendered message (plain text for WhatsApp, HTML for email). Never a receipt image or an OTP.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>pending | sending | sent | failed | skipped.</summary>
    [MaxLength(16)]
    public string Status { get; set; } = "pending";

    public int Attempts { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    public DateTimeOffset? ClaimedAt { get; set; }

    [MaxLength(1000)]
    public string? LastError { get; set; }

    /// <summary>"system" or the admin id that asked for a resend.</summary>
    [MaxLength(128)]
    public string RequestedBy { get; set; } = "system";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? SentAt { get; set; }
}

/// <summary>
/// A one-time 6-digit email code for the ads checkout ("full name + verified email, no account before payment").
/// It is keyed by email, not by account, so it exists before any account does and never reveals whether one exists.
/// Only the SHA-256 hash of the code is stored.
/// </summary>
[Index(nameof(EmailNormalized), nameof(CreatedAt))]
public class GuestCheckoutChallenge
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(256)]
    public string EmailNormalized { get; set; } = default!;

    [MaxLength(256)]
    public string Email { get; set; } = default!;

    [MaxLength(200)]
    public string FullName { get; set; } = default!;

    [MaxLength(128)]
    public string CodeHash { get; set; } = default!;

    public int AttemptCount { get; set; }

    public int SendCount { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? LastSentAt { get; set; }

    public DateTimeOffset? VerifiedAt { get; set; }

    /// <summary>Set once the verified code has been exchanged for a session, so a code is used once.</summary>
    public DateTimeOffset? ConsumedAt { get; set; }

    [MaxLength(64)]
    public string? IpHash { get; set; }

    /// <summary>Profession, exam format, product and the permitted campaign attribution carried from the ads page.</summary>
    public string ContextJson { get; set; } = "{}";
}

/// <summary>
/// The Ads Landing Page Manager settings (single row, Id "default"): the currency display mode and the featured catalogue
/// (sections, sub-tabs, visibility, eligible professions / exam formats, featured order, labels). Edited only from
/// Admin &gt; Marketing &gt; Ads landing page; every save is audited.
/// </summary>
[Table("AdsLandingSettings")]
public class AdsLandingSettings
{
    [Key]
    [MaxLength(32)]
    public string Id { get; set; } = "default";

    /// <summary>local (detect the visitor's country, fall back to USD) | usd (every price in US dollars).</summary>
    [MaxLength(16)]
    public string CurrencyMode { get; set; } = "local";

    public string ConfigJson { get; set; } = "{}";

    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(128)]
    public string? UpdatedBy { get; set; }
}
