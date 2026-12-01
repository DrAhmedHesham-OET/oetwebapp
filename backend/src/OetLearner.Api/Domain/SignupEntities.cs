using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

[Index(nameof(ApplicationUserAccountId), IsUnique = true)]
[Index(nameof(LearnerUserId), IsUnique = true)]
public class LearnerRegistrationProfile
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string ApplicationUserAccountId { get; set; } = default!;

    [MaxLength(64)]
    public string LearnerUserId { get; set; } = default!;

    [MaxLength(128)]
    public string FirstName { get; set; } = default!;

    [MaxLength(128)]
    public string LastName { get; set; } = default!;

    /// <summary>Null for placement-purpose signups, which defer the
    /// healthcare-enrollment block until the learner enrolls for OET.</summary>
    [MaxLength(32)]
    public string? ExamTypeId { get; set; }

    /// <summary>Null for placement-purpose signups (see <see cref="ExamTypeId"/>).</summary>
    [MaxLength(32)]
    public string? ProfessionId { get; set; }

    [MaxLength(64)]
    public string SessionId { get; set; } = default!;

    /// <summary>Null for placement-purpose signups (see <see cref="ExamTypeId"/>).</summary>
    [MaxLength(64)]
    public string? CountryTarget { get; set; }

    /// <summary>Why this account exists: <c>null</c> = standard OET
    /// enrollment signup; <c>"placement"</c> = free General-English
    /// placement test (minimal signup, enrollment deferred).</summary>
    [MaxLength(32)]
    public string? RegistrationPurpose { get; set; }

    /// <summary>Candidate's target OET exam date, collected at registration
    /// (or backfilled by an admin's Add-User form). Read once by
    /// <c>LearnerService.CreateDefaultGoal</c>'s callers the first time the
    /// learner's <see cref="LearnerGoal"/> row is lazily created.</summary>
    public DateOnly? TargetExamDate { get; set; }

    [MaxLength(32)]
    public string MobileNumber { get; set; } = default!;

    public bool AgreeToTerms { get; set; }
    public bool AgreeToPrivacy { get; set; }
    public bool MarketingOptIn { get; set; }

    // ── Candidate registration (owner brief 6 Nov 2026) ─────────────────
    // All nullable or false: a row written before this brief stays exactly as it was,
    // so a legacy member can never be shown the Welcome or be counted as consented.

    /// <summary>The validated number in E.164 form; null when <see cref="MobileNumber"/> could not be parsed.</summary>
    [MaxLength(20)]
    public string? MobileE164 { get; set; }

    /// <summary>ISO 3166-1 alpha-2 region of <see cref="MobileE164"/>.</summary>
    [MaxLength(2)]
    public string? MobileCountryIso { get; set; }

    /// <summary>"Receive OET tips by email". Optional, unticked by default, never implied by holding an email address.</summary>
    public bool MarketingEmailOptIn { get; set; }

    /// <summary>"Receive OET offers on WhatsApp". Optional, unticked by default, never implied by holding a mobile number.</summary>
    public bool MarketingWhatsAppOptIn { get; set; }

    /// <summary>When either marketing choice last changed.</summary>
    public DateTimeOffset? MarketingConsentAt { get; set; }

    /// <summary>Where that choice was made: signup:email, signup:google, signup:apple or settings.</summary>
    [MaxLength(32)]
    public string? MarketingConsentSource { get; set; }

    /// <summary>email | google | apple | facebook | linkedin. Null for accounts created before this brief.</summary>
    [MaxLength(16)]
    public string? RegistrationMethod { get; set; }

    /// <summary>True only for an account created through the new signup, which is the only kind that ever sees the Welcome.</summary>
    public bool WelcomeEligible { get; set; }

    public DateTimeOffset? WelcomeCompletedAt { get; set; }

    public DateTimeOffset? WelcomeDismissedAt { get; set; }

    /// <summary>
    /// True for an account the ads checkout created from a verified email before payment (no password, no profile yet).
    /// Paid access waits until the customer completes registration; false for every other account (ads funnel spec 1 Dec 2026).
    /// </summary>
    public bool AccountSetupPending { get; set; }

    /// <summary>booked | not_booked | not_sure. The exam date and format themselves live on <see cref="LearnerGoal"/>.</summary>
    [MaxLength(16)]
    public string? ExamBookingStatus { get; set; }

    // ── UTM / Acquisition Attribution ──
    [MaxLength(128)]
    public string? UtmSource { get; set; }

    [MaxLength(128)]
    public string? UtmMedium { get; set; }

    [MaxLength(256)]
    public string? UtmCampaign { get; set; }

    [MaxLength(128)]
    public string? UtmTerm { get; set; }

    [MaxLength(128)]
    public string? UtmContent { get; set; }

    [MaxLength(512)]
    public string? ReferrerUrl { get; set; }

    [MaxLength(512)]
    public string? LandingPath { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public ApplicationUserAccount ApplicationUserAccount { get; set; } = default!;
    public LearnerUser LearnerUser { get; set; } = default!;
}

public class SignupExamTypeCatalog
{
    [Key]
    [MaxLength(32)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string Label { get; set; } = default!;

    [MaxLength(16)]
    public string Code { get; set; } = default!;

    [MaxLength(256)]
    public string Description { get; set; } = default!;

    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class SignupProfessionCatalog
{
    [Key]
    [MaxLength(32)]
    public string Id { get; set; } = default!;

    [MaxLength(128)]
    public string Label { get; set; } = default!;

    public string CountryTargetsJson { get; set; } = "[]";
    public string ExamTypeIdsJson { get; set; } = "[]";

    [MaxLength(256)]
    public string Description { get; set; } = default!;

    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

public class SignupSessionCatalog
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(160)]
    public string Name { get; set; } = default!;

    [MaxLength(32)]
    public string ExamTypeId { get; set; } = default!;

    public string ProfessionIdsJson { get; set; } = "[]";

    [MaxLength(32)]
    public string PriceLabel { get; set; } = default!;

    [MaxLength(32)]
    public string StartDate { get; set; } = default!;

    [MaxLength(32)]
    public string EndDate { get; set; } = default!;

    [MaxLength(32)]
    public string DeliveryMode { get; set; } = default!;

    public int Capacity { get; set; }
    public int SeatsRemaining { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>
/// A saved filter and column set on Admin > Users > Candidate database (owner brief 6 Nov 2026).
/// The recommended views ship in code; these rows are the ones an admin saved. Shared by every admin who can open the page.
/// </summary>
[Index(nameof(Name), IsUnique = true)]
public class CandidateSavedView
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(120)]
    public string Name { get; set; } = default!;

    public string FiltersJson { get; set; } = "{}";

    public string ColumnsJson { get; set; } = "[]";

    [MaxLength(128)]
    public string CreatedBy { get; set; } = default!;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
