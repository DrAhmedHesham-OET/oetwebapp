using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiReporting;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.Marketing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Candidates;

/// <summary>Every candidate filter. Null means "any". Bound from the page, saved views and the export request alike.</summary>
public sealed record CandidateFilter
{
    public string? Search { get; init; }
    public string? CandidateId { get; init; }
    public IReadOnlyList<string>? Professions { get; init; }
    public string? ExamFormat { get; init; }
    public string? BookingStatus { get; init; }
    public int? ExamWithinDays { get; init; }
    public string? RegistrationMethod { get; init; }
    public DateOnly? RegisteredFrom { get; init; }
    public DateOnly? RegisteredTo { get; init; }
    public bool? EmailVerified { get; init; }
    public string? PhoneCountry { get; init; }
    public string? TargetCountry { get; init; }
    public string? Access { get; init; }
    public string? Plan { get; init; }
    public DateOnly? PurchasedFrom { get; init; }
    public DateOnly? PurchasedTo { get; init; }
    public int? ExpiringWithinDays { get; init; }
    public int? MinWritingCredits { get; init; }
    public int? MinSpeakingCredits { get; init; }
    public string? Source { get; init; }
    public string? Campaign { get; init; }
    public bool? EmailConsent { get; init; }
    public bool? WhatsAppConsent { get; init; }
    public bool? ExcludeSuppressed { get; init; }
    public bool? OnlineNow { get; init; }
    public int? ActiveWithinDays { get; init; }
    public bool? NeverPractised { get; init; }
    public bool? HasAssessment { get; init; }
    public bool? MissingPhone { get; init; }
    public bool? MissingExamDate { get; init; }
    public bool? PossibleDuplicate { get; init; }
    public bool? IncludeTestAccounts { get; init; }
}

public sealed record CandidateSearchRequest(CandidateFilter? Filter, int Page = 1, int PageSize = 25, string? Sort = null);

public sealed record CandidateExportRequest(
    string Scope,
    CandidateFilter? Filter,
    IReadOnlyList<string>? SelectedIds,
    IReadOnlyList<string> Columns,
    string Format,
    string? ViewName,
    string? Purpose);

public sealed record CandidateViewRequest(string Name, CandidateFilter? Filter, IReadOnlyList<string>? Columns);

/// <summary>One candidate joined from the tables that already hold these facts. Nothing here is stored or duplicated.</summary>
public sealed class CandidateRow
{
    public required string Id { get; init; }
    public string? AccountId { get; init; }
    public string? FirstName { get; set; }
    public string? LastName { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public bool EmailVerified { get; set; }
    public string? MobileE164 { get; set; }
    public string? MobileRaw { get; set; }
    public string? PhoneCountry { get; set; }
    public string? TargetCountry { get; set; }
    public string? ProfessionId { get; set; }
    public string? ProfessionLabel { get; set; }
    public string? BookingStatus { get; set; }
    public DateOnly? ExamDate { get; set; }
    public string? ExamFormat { get; set; }
    public int? TargetWriting { get; set; }
    public int? TargetSpeaking { get; set; }
    public int? TargetReading { get; set; }
    public int? TargetListening { get; set; }
    public DateTimeOffset RegisteredAt { get; set; }
    public string? RegistrationMethod { get; set; }
    public string AccountStatus { get; set; } = "active";
    public DateTimeOffset? LastLogin { get; set; }
    public DateTimeOffset? LastActive { get; set; }
    public bool Online { get; set; }
    public bool IsTest { get; set; }
    public string Access { get; set; } = "Free";
    public bool EverPaid { get; set; }
    public bool ActivePaid { get; set; }
    public List<string> Packages { get; } = [];
    public string? CurrentPackage { get; set; }
    public string? CurrentPlanKey { get; set; }
    public DateTimeOffset? PurchaseDate { get; set; }
    public DateTimeOffset? AccessStart { get; set; }
    public DateTimeOffset? Expiry { get; set; }
    public string? SubscriptionStatus { get; set; }
    public bool Frozen { get; set; }
    public DateTimeOffset? FreezeEnd { get; set; }
    public int? ListeningRemaining { get; set; }
    public int? ReadingRemaining { get; set; }
    public int WritingRemaining { get; set; }
    public int SpeakingRemaining { get; set; }
    public int? SharedCredits { get; set; }
    public bool UnlimitedPractice { get; set; }
    public int? SamiUsed { get; set; }
    public int? SamiLimit { get; set; }
    public string? UtmSource { get; set; }
    public string? UtmMedium { get; set; }
    public string? UtmCampaign { get; set; }
    public string? UtmContent { get; set; }
    public string? UtmTerm { get; set; }
    public string? Referrer { get; set; }
    public string? LandingPath { get; set; }
    public bool MarketingEmail { get; set; }
    public bool MarketingWhatsApp { get; set; }
    public bool LegacyOptIn { get; set; }
    public DateTimeOffset? ConsentAt { get; set; }
    public string? ConsentSource { get; set; }
    public bool EmailSuppressed { get; set; }
    public bool WhatsAppSuppressed { get; set; }
    public bool Practised { get; set; }
    public bool HasAssessment { get; set; }
    public bool PossibleDuplicate { get; set; }

    public int ProfileCompletion => new object?[] { FirstName, Email, MobileE164, ProfessionId, BookingStatus ?? (ExamDate is null ? null : "date") }.Count(v => v is not null) * 20;

    public IEnumerable<string> Flags()
    {
        if (string.IsNullOrWhiteSpace(MobileRaw)) yield return "Missing phone";
        else if (MobileE164 is null) yield return "Phone number not valid";
        if (BookingStatus == "booked" && ExamDate is null) yield return "Missing exam date";
        if (BookingStatus == "not_booked") yield return "Exam not booked";
        if (PossibleDuplicate) yield return "Possible duplicate";
    }
}

public sealed record CandidateColumn(string Key, string Group, string Label, Func<CandidateRow, object?> Read, bool MarketingSafe = false);

/// <summary>
/// The candidate database behind Admin > Users (owner brief 6 Nov 2026): one in-memory join of the live tables, so the list, the counters and
/// every export read the same rows and an export can never be limited by the page size. Passwords, tokens, payment details, IPs, chat and
/// letter contents are not selected at all.
/// </summary>
public sealed class CandidateDirectoryService(
    LearnerDbContext db,
    CandidatePresenceTracker presence,
    IMemoryCache cache,
    TimeProvider clock)
{
    public const string NotProvided = "Not provided";
    public const string ExportAuditAction = "candidates.export";
    private const string CacheKey = "candidates:rows";
    private static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(20);

    private static readonly Regex E164Pattern = new(@"^\+[1-9]\d{5,14}$", RegexOptions.Compiled);

    private static string Date(DateTimeOffset? value)
        => value is { } v ? TimeZoneInfo.ConvertTimeFromUtc(v.UtcDateTime, CairoTime.Zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : NotProvided;

    private static string Day(DateOnly? value) => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? NotProvided;

    private static string YesNo(bool value) => value ? "Yes" : "No";

    private static string FormatLabel(string? mode) => mode switch
    {
        "computer" => "Computer-Based",
        "paper" => "Paper-Based",
        "home" => "OET@Home",
        "unsure" => "Not sure",
        _ => NotProvided,
    };

    private static string BookingLabel(string? status) => status switch
    {
        "booked" => "Booked",
        "not_booked" => "Not booked",
        "not_sure" => "Not sure",
        _ => NotProvided,
    };

    public static readonly IReadOnlyList<CandidateColumn> Columns =
    [
        new("user_id", "Contact", "User ID", r => r.Id),
        new("first_name", "Contact", "First Name", r => r.FirstName, true),
        new("last_name", "Contact", "Last Name", r => r.LastName, true),
        new("full_name", "Contact", "Full Name", r => r.FullName, true),
        new("email", "Contact", "Email", r => r.Email, true),
        new("email_verified", "Contact", "Email Verified", r => YesNo(r.EmailVerified)),
        new("mobile", "Contact", "Mobile (E.164)", r => r.MobileE164 ?? r.MobileRaw, true),
        new("mobile_verified", "Contact", "Mobile Verified", _ => null),
        new("phone_country", "Contact", "Phone Country", r => r.PhoneCountry, true),
        new("target_country", "Contact", "Target Work Country", r => r.TargetCountry),

        new("profession", "OET & Study", "OET Profession", r => r.ProfessionLabel, true),
        new("booking_status", "OET & Study", "Exam Booking Status", r => BookingLabel(r.BookingStatus)),
        new("exam_date", "OET & Study", "Exam Date", r => Day(r.ExamDate)),
        new("exam_format", "OET & Study", "Exam Format", r => FormatLabel(r.ExamFormat)),
        new("target_writing", "OET & Study", "Target Writing Score", r => r.TargetWriting),
        new("target_speaking", "OET & Study", "Target Speaking Score", r => r.TargetSpeaking),
        new("target_reading", "OET & Study", "Target Reading Score", r => r.TargetReading),
        new("target_listening", "OET & Study", "Target Listening Score", r => r.TargetListening),

        new("registered_at", "Account", "Registration Date", r => Date(r.RegisteredAt)),
        new("registration_method", "Account", "Registration Method", r => r.RegistrationMethod),
        new("account_status", "Account", "Account Status", r => r.AccountStatus),
        new("last_login", "Engagement", "Last Login", r => Date(r.LastLogin)),
        new("last_active", "Engagement", "Last Meaningful Activity", r => Date(r.LastActive)),
        new("online", "Engagement", "Currently Online (snapshot)", r => YesNo(r.Online)),
        new("profile_completion", "Account", "Profile Completion", r => $"{r.ProfileCompletion}%"),
        new("practised", "Engagement", "Has Practised", r => YesNo(r.Practised)),
        new("has_assessment", "Engagement", "Has Assessment Submissions", r => YesNo(r.HasAssessment)),

        new("free_or_paid", "Membership", "Free or Paid", r => r.Access),
        new("ever_paid", "Membership", "Ever Purchased", r => YesNo(r.EverPaid)),
        new("packages", "Membership", "Purchased Package(s)", r => r.Packages.Count == 0 ? null : string.Join("; ", r.Packages)),
        new("current_package", "Membership", "Current Active Package", r => r.CurrentPackage),
        new("purchase_date", "Membership", "Purchase Date", r => Date(r.PurchaseDate)),
        new("access_start", "Membership", "Access Start Date", r => Date(r.AccessStart)),
        new("expiry", "Membership", "Expiry Date", r => Date(r.Expiry)),
        new("subscription_status", "Membership", "Subscription Status", r => r.SubscriptionStatus),
        new("freeze_status", "Membership", "Freeze Status", r => YesNo(r.Frozen)),
        new("freeze_end", "Membership", "Freeze End Date", r => Date(r.FreezeEnd)),

        new("listening_credits", "Credits", "Listening Exams Remaining", r => r.UnlimitedPractice ? "Unlimited" : r.ListeningRemaining),
        new("reading_credits", "Credits", "Reading Exams Remaining", r => r.UnlimitedPractice ? "Unlimited" : r.ReadingRemaining),
        new("writing_credits", "Credits", "Writing Assessments Remaining", r => r.UnlimitedPractice ? "Unlimited" : r.WritingRemaining),
        new("speaking_credits", "Credits", "Speaking Sessions Remaining", r => r.UnlimitedPractice ? "Unlimited" : r.SpeakingRemaining),
        new("shared_credits", "Credits", "Shared Credits", r => r.SharedCredits),
        new("sami_used", "Credits", "Sami Free Messages Used", r => r.SamiUsed),
        new("sami_remaining", "Credits", "Sami Free Messages Remaining", r => r.SamiLimit is { } limit ? Math.Max(0, limit - (r.SamiUsed ?? 0)) : null),

        new("utm_source", "Attribution & Consent", "First-touch Source", r => r.UtmSource),
        new("utm_medium", "Attribution & Consent", "First-touch Medium", r => r.UtmMedium),
        new("utm_campaign", "Attribution & Consent", "First-touch Campaign", r => r.UtmCampaign),
        new("utm_content", "Attribution & Consent", "UTM Content", r => r.UtmContent),
        new("utm_term", "Attribution & Consent", "UTM Term", r => r.UtmTerm),
        new("referrer", "Attribution & Consent", "Referring Channel", r => r.Referrer),
        new("landing_path", "Attribution & Consent", "Landing Path", r => r.LandingPath),
        new("email_consent", "Attribution & Consent", "Email Marketing Consent", r => YesNo(r.MarketingEmail), true),
        new("whatsapp_consent", "Attribution & Consent", "WhatsApp Marketing Consent", r => YesNo(r.MarketingWhatsApp), true),
        new("consent_date", "Attribution & Consent", "Consent Date", r => Date(r.ConsentAt)),
        new("consent_source", "Attribution & Consent", "Consent Source", r => r.ConsentSource),
        new("legacy_opt_in", "Attribution & Consent", "Old Reminders Opt-in", r => YesNo(r.LegacyOptIn)),
        new("email_suppressed", "Attribution & Consent", "Email Suppressed", r => YesNo(r.EmailSuppressed)),
    ];

    private static readonly string[] ContactColumns = ["first_name", "last_name", "email", "mobile", "profession"];

    /// <summary>The recommended views of the brief. Saved rows from the page sit beside these.</summary>
    public static IReadOnlyList<object> BuiltInViews() =>
    [
        View("all", "All Candidates", new CandidateFilter(), ["full_name", "email", "mobile", "profession", "exam_format", "free_or_paid"]),
        View("contacts", "Contacts Database", new CandidateFilter(), ContactColumns),
        View("paper", "Paper Exam Candidates", new CandidateFilter { ExamFormat = "paper" }, [.. ContactColumns, "exam_format", "exam_date"]),
        View("computer", "Computer Exam Candidates", new CandidateFilter { ExamFormat = "computer" }, [.. ContactColumns, "exam_format", "exam_date"]),
        View("exam30", "Exam Within 30 Days", new CandidateFilter { ExamWithinDays = 30 }, [.. ContactColumns, "exam_format", "exam_date"]),
        View("active_paid", "Active Paid Members", new CandidateFilter { Access = "paid" }, [.. ContactColumns, "current_package", "expiry"]),
        View("expiring", "Expiring Subscriptions", new CandidateFilter { ExpiringWithinDays = 30 }, [.. ContactColumns, "current_package", "expiry"]),
        View("whatsapp", "WhatsApp Marketing - Consented Only", new CandidateFilter { WhatsAppConsent = true, ExcludeSuppressed = true }, ["full_name", "mobile", "whatsapp_consent"]),
        View("email_marketing", "Email Marketing - Consented Only", new CandidateFilter { EmailConsent = true, ExcludeSuppressed = true }, ["full_name", "email", "email_consent"]),
        View("new_today", "New Today", new CandidateFilter { RegisteredFrom = CairoTime.DayOf(DateTimeOffset.UtcNow) }, ["full_name", "email", "mobile", "registered_at"]),
    ];

    private static object View(string id, string name, CandidateFilter filter, string[] columns)
        => new { id = $"builtin:{id}", name, filter, columns, builtIn = true };

    // ── Data ────────────────────────────────────────────────────────────

    private async Task<List<CandidateRow>> LoadAsync(bool fresh, CancellationToken ct)
    {
        List<CandidateRow>? rows = null;
        if (fresh || !cache.TryGetValue(CacheKey, out rows) || rows is null)
        {
            rows = await QueryRowsAsync(ct);
            cache.Set(CacheKey, rows, CacheFor);
        }

        var online = presence.Read(EmptySet).OnlineIds;
        foreach (var row in rows) row.Online = online.Contains(row.Id);
        return rows;
    }

    private static readonly IReadOnlySet<string> EmptySet = new HashSet<string>();

    private async Task<List<CandidateRow>> QueryRowsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var learners = await db.Users.AsNoTracking()
            .Where(u => u.Role == ApplicationUserRoles.Learner && u.AccountStatus != "deleted")
            .Select(u => new { u.Id, u.AuthAccountId, u.DisplayName, u.Email, u.ActiveProfessionId, u.CreatedAt, u.LastActiveAt, u.AccountStatus })
            .ToListAsync(ct);

        var accounts = await db.ApplicationUserAccounts.AsNoTracking()
            .Select(a => new { a.Id, a.EmailVerifiedAt, a.LastLoginAt, a.DeletedAt })
            .ToDictionaryAsync(a => a.Id, StringComparer.Ordinal, ct);
        var profiles = (await db.LearnerRegistrationProfiles.AsNoTracking().ToListAsync(ct))
            .GroupBy(p => p.LearnerUserId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var goals = (await db.Goals.AsNoTracking()
                .Select(g => new { g.UserId, g.ProfessionId, g.TargetExamDate, g.TargetExamDateSetByUser, g.TargetExamMode, g.TargetCountry, g.TargetWritingScore, g.TargetSpeakingScore, g.TargetReadingScore, g.TargetListeningScore })
                .ToListAsync(ct))
            .GroupBy(g => g.UserId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.TargetExamDateSetByUser).First(), StringComparer.Ordinal);
        var links = (await db.ExternalIdentityLinks.AsNoTracking().Select(l => new { l.ApplicationUserAccountId, l.Provider }).ToListAsync(ct))
            .GroupBy(l => l.ApplicationUserAccountId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Provider, StringComparer.Ordinal);
        var professionLabels = await db.SignupProfessionCatalog.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Label, StringComparer.Ordinal, ct);

        var planNames = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var plan in await db.BillingPlans.AsNoTracking().Select(p => new { p.Id, p.Code, p.Name }).ToListAsync(ct))
        {
            planNames[plan.Id] = plan.Name;
            planNames[plan.Code] = plan.Name;
        }

        var subscriptions = (await db.Subscriptions.AsNoTracking()
                .Select(s => new { s.UserId, s.PlanId, s.Status, s.StartedAt, s.ExpiresAt, s.FrozenSince, s.PreservedRemainingDays, s.WritingAssessmentsRemaining, s.SpeakingSessionsRemaining })
                .ToListAsync(ct))
            .GroupBy(s => s.UserId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var credits = await db.AiPackageCreditAccounts.AsNoTracking()
            .Select(c => new { c.UserId, c.SharedCredits, c.FlexibleCredits, c.WritingOnlyCredits, c.SpeakingOnlyCredits, c.ListeningTestsRemaining, c.ReadingTestsRemaining })
            .ToDictionaryAsync(c => c.UserId, StringComparer.Ordinal, ct);
        var trials = await db.CompanionFreeTrials.AsNoTracking()
            .Select(t => new { t.UserId, t.MessagesUsed, t.MessageLimit })
            .ToDictionaryAsync(t => t.UserId, StringComparer.Ordinal, ct);
        var lastPayment = (await db.PaymentTransactions.AsNoTracking()
                .Where(t => t.TransactionType != "refund" && t.Status == "completed" && t.Amount > 0)
                .Select(t => new { t.LearnerUserId, t.CreatedAt })
                .ToListAsync(ct))
            .GroupBy(t => t.LearnerUserId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Max(x => x.CreatedAt), StringComparer.Ordinal);
        var suppressions = await db.NotificationSuppressions.AsNoTracking()
            .Where(s => s.IsActive && s.EventKey == null && (s.Channel == NotificationChannel.Email || s.Channel == NotificationChannel.WhatsApp))
            .Select(s => new { s.AuthAccountId, s.Channel })
            .ToListAsync(ct);
        var emailSuppressed = suppressions.Where(s => s.Channel == NotificationChannel.Email).Select(s => s.AuthAccountId).ToHashSet(StringComparer.Ordinal);
        var whatsAppSuppressed = suppressions.Where(s => s.Channel == NotificationChannel.WhatsApp).Select(s => s.AuthAccountId).ToHashSet(StringComparer.Ordinal);

        var practised = new HashSet<string>(StringComparer.Ordinal);
        practised.UnionWith(await db.Attempts.AsNoTracking().Select(a => a.UserId).Distinct().ToListAsync(ct));
        practised.UnionWith(await db.ListeningAttempts.AsNoTracking().Select(a => a.UserId).Distinct().ToListAsync(ct));
        practised.UnionWith(await db.ReadingAttempts.AsNoTracking().Select(a => a.UserId).Distinct().ToListAsync(ct));
        var assessed = new HashSet<string>(StringComparer.Ordinal);
        assessed.UnionWith(await db.WritingSubmissions.AsNoTracking().Select(s => s.UserId).Distinct().ToListAsync(ct));
        assessed.UnionWith(await db.SpeakingSessions.AsNoTracking().Select(s => s.UserId).Distinct().ToListAsync(ct));
        practised.UnionWith(assessed);

        var testIds = await MarketingEventSender.TestLearnerIdsAsync(db, ct);

        var rows = new List<CandidateRow>(learners.Count);
        foreach (var u in learners)
        {
            if (u.AuthAccountId is { } accountKey && accounts.TryGetValue(accountKey, out var deletedCheck) && deletedCheck.DeletedAt is not null) continue;

            var account = u.AuthAccountId is { } ak && accounts.TryGetValue(ak, out var a) ? a : null;
            profiles.TryGetValue(u.Id, out var profile);
            goals.TryGetValue(u.Id, out var goal);
            // An older row never had the E.164 columns: read its number here, without changing what is stored.
            var mobile = profile?.MobileE164 is { } storedMobile
                ? new PhoneNumberPolicy.ParsedPhone(storedMobile, profile.MobileCountryIso)
                : PhoneNumberPolicy.TryParse(profile?.MobileNumber, null);
            var row = new CandidateRow
            {
                Id = u.Id,
                AccountId = u.AuthAccountId,
                FirstName = Blank(profile?.FirstName),
                LastName = Blank(profile?.LastName),
                FullName = u.DisplayName,
                Email = u.Email,
                EmailVerified = account?.EmailVerifiedAt is not null,
                MobileE164 = mobile?.E164,
                MobileRaw = Blank(profile?.MobileNumber),
                PhoneCountry = mobile?.CountryIso,
                TargetCountry = Blank(goal?.TargetCountry) ?? Blank(profile?.CountryTarget),
                ProfessionId = Blank(u.ActiveProfessionId) ?? Blank(profile?.ProfessionId),
                BookingStatus = profile?.ExamBookingStatus,
                ExamDate = goal is { TargetExamDateSetByUser: true } ? goal.TargetExamDate : null,
                ExamFormat = goal?.TargetExamMode,
                TargetWriting = goal?.TargetWritingScore,
                TargetSpeaking = goal?.TargetSpeakingScore,
                TargetReading = goal?.TargetReadingScore,
                TargetListening = goal?.TargetListeningScore,
                RegisteredAt = profile?.CreatedAt ?? u.CreatedAt,
                RegistrationMethod = profile?.RegistrationMethod
                    ?? (u.AuthAccountId is { } lk && links.TryGetValue(lk, out var provider) ? provider : profile is null ? null : "email"),
                AccountStatus = u.AccountStatus,
                LastLogin = account?.LastLoginAt,
                LastActive = u.LastActiveAt,
                IsTest = testIds.Contains(u.Id),
                UtmSource = profile?.UtmSource,
                UtmMedium = profile?.UtmMedium,
                UtmCampaign = profile?.UtmCampaign,
                UtmContent = profile?.UtmContent,
                UtmTerm = profile?.UtmTerm,
                Referrer = profile?.ReferrerUrl,
                LandingPath = profile?.LandingPath,
                MarketingEmail = profile?.MarketingEmailOptIn ?? false,
                MarketingWhatsApp = profile?.MarketingWhatsAppOptIn ?? false,
                LegacyOptIn = profile?.MarketingOptIn ?? false,
                ConsentAt = profile?.MarketingConsentAt,
                ConsentSource = profile?.MarketingConsentSource,
                EmailSuppressed = u.AuthAccountId is not null && emailSuppressed.Contains(u.AuthAccountId),
                WhatsAppSuppressed = u.AuthAccountId is not null && whatsAppSuppressed.Contains(u.AuthAccountId),
                Practised = practised.Contains(u.Id),
                HasAssessment = assessed.Contains(u.Id),
            };
            row.ProfessionLabel = row.ProfessionId is { } pid && professionLabels.TryGetValue(pid, out var label) ? label : row.ProfessionId;

            if (lastPayment.TryGetValue(u.Id, out var paidAt))
            {
                row.EverPaid = true;
                row.PurchaseDate = paidAt;
            }

            if (subscriptions.TryGetValue(u.Id, out var subs))
            {
                foreach (var name in subs.Where(s => !IsFreePlan(s.PlanId)).Select(s => PlanName(planNames, s.PlanId)).Distinct()) row.Packages.Add(name);
                // Most packages were granted or imported with no payment row, so a package alone also means purchased.
                if (row.Packages.Count > 0) row.EverPaid = true;

                var current = subs
                    .Where(s => !IsFreePlan(s.PlanId)
                        && (s.Status is SubscriptionStatus.Frozen or SubscriptionStatus.FreezeRequested
                            || (s.Status is SubscriptionStatus.Active or SubscriptionStatus.Trial && (s.ExpiresAt is null || s.ExpiresAt > now))))
                    .OrderByDescending(s => s.ExpiresAt ?? DateTimeOffset.MaxValue)
                    .ToList();
                if (current.Count > 0)
                {
                    // A hidden add-on container is not a package name, so prefer a real plan for the label.
                    var main = current.FirstOrDefault(s => s.PlanId != Subscription.StandaloneAddonPlanId) ?? current[0];
                    row.ActivePaid = true;
                    row.CurrentPlanKey = main.PlanId;
                    row.CurrentPackage = PlanName(planNames, main.PlanId);
                    row.AccessStart = main.StartedAt;
                    row.Expiry = main.ExpiresAt;
                    row.SubscriptionStatus = main.Status.ToString();
                    row.Frozen = current.Any(s => s.Status == SubscriptionStatus.Frozen);
                    var frozen = current.FirstOrDefault(s => s.Status == SubscriptionStatus.Frozen);
                    row.FreezeEnd = frozen?.FrozenSince is { } since && frozen.PreservedRemainingDays is { } days ? since.AddDays(days) : null;
                    row.WritingRemaining = current.Sum(s => s.WritingAssessmentsRemaining);
                    row.SpeakingRemaining = current.Sum(s => s.SpeakingSessionsRemaining);
                    row.UnlimitedPractice = current.Any(s => UltimateCoursePolicy.IsUltimatePlanCode(s.PlanId));
                }
                else
                {
                    var last = subs.Where(s => !IsFreePlan(s.PlanId)).OrderByDescending(s => s.StartedAt).FirstOrDefault();
                    row.SubscriptionStatus = last?.Status.ToString();
                    row.Expiry = last?.ExpiresAt;
                    row.AccessStart = last?.StartedAt;
                }
            }
            row.Access = row.Frozen ? "Frozen" : row.ActivePaid ? "Paid" : row.Packages.Count > 0 ? "Expired" : "Free";

            if (credits.TryGetValue(u.Id, out var credit))
            {
                row.SharedCredits = credit.SharedCredits;
                row.ListeningRemaining = credit.ListeningTestsRemaining;
                row.ReadingRemaining = credit.ReadingTestsRemaining;
                row.WritingRemaining += credit.WritingOnlyCredits + credit.FlexibleCredits;
                row.SpeakingRemaining += credit.SpeakingOnlyCredits + credit.FlexibleCredits;
            }
            if (trials.TryGetValue(u.Id, out var trial))
            {
                row.SamiUsed = trial.MessagesUsed;
                row.SamiLimit = trial.MessageLimit;
            }

            rows.Add(row);
        }

        // Flag only. Accounts sharing a number are listed for a person to review and are never merged.
        foreach (var group in rows.Where(r => r.MobileE164 is not null).GroupBy(r => r.MobileE164, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            foreach (var row in group) row.PossibleDuplicate = true;
        }

        return rows;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static bool IsFreePlan(string? planId)
        => string.IsNullOrWhiteSpace(planId) || planId.Contains("free", StringComparison.OrdinalIgnoreCase);

    private static string PlanName(IReadOnlyDictionary<string, string> names, string planId)
        => planId == Subscription.StandaloneAddonPlanId ? "Add-on package" : names.TryGetValue(planId, out var name) ? name : planId;

    // ── Filtering ───────────────────────────────────────────────────────

    private IEnumerable<CandidateRow> Apply(IEnumerable<CandidateRow> rows, CandidateFilter? filter)
    {
        var f = filter ?? new CandidateFilter();
        var now = clock.GetUtcNow();
        var today = CairoTime.DayOf(now);
        return rows.Where(r => Matches(r, f, now, today));
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool Matches(CandidateRow r, CandidateFilter f, DateTimeOffset now, DateOnly today)
    {
        if (f.IncludeTestAccounts != true && r.IsTest) return false;
        if (!string.IsNullOrWhiteSpace(f.Search) && !MatchesSearch(r, f.Search.Trim())) return false;
        if (!string.IsNullOrWhiteSpace(f.CandidateId) && !Same(r.Id, f.CandidateId.Trim())) return false;
        if (f.Professions is { Count: > 0 } && !f.Professions.Contains(r.ProfessionId ?? string.Empty, StringComparer.OrdinalIgnoreCase)) return false;
        if (!string.IsNullOrWhiteSpace(f.ExamFormat) && !Same(r.ExamFormat, f.ExamFormat)) return false;
        if (!string.IsNullOrWhiteSpace(f.BookingStatus) && !Same(r.BookingStatus, f.BookingStatus)) return false;
        if (f.ExamWithinDays is { } examDays && (r.ExamDate is not { } exam || exam < today || exam > today.AddDays(examDays))) return false;
        if (!string.IsNullOrWhiteSpace(f.RegistrationMethod) && !Same(r.RegistrationMethod, f.RegistrationMethod)) return false;
        var registered = CairoTime.DayOf(r.RegisteredAt);
        if (f.RegisteredFrom is { } rf && registered < rf) return false;
        if (f.RegisteredTo is { } rt && registered > rt) return false;
        if (f.EmailVerified is { } verified && r.EmailVerified != verified) return false;
        if (!string.IsNullOrWhiteSpace(f.PhoneCountry) && !Same(r.PhoneCountry, f.PhoneCountry)) return false;
        if (!string.IsNullOrWhiteSpace(f.TargetCountry) && !Same(r.TargetCountry, f.TargetCountry)) return false;
        if (!string.IsNullOrWhiteSpace(f.Access) && !MatchesAccess(r, f.Access)) return false;
        if (!string.IsNullOrWhiteSpace(f.Plan) && !r.Packages.Contains(f.Plan, StringComparer.OrdinalIgnoreCase)) return false;
        if (f.PurchasedFrom is { } pf && (r.PurchaseDate is not { } pd1 || CairoTime.DayOf(pd1) < pf)) return false;
        if (f.PurchasedTo is { } pt && (r.PurchaseDate is not { } pd2 || CairoTime.DayOf(pd2) > pt)) return false;
        if (f.ExpiringWithinDays is { } expiring && (!r.ActivePaid || r.Expiry is not { } expiry || expiry < now || expiry > now.AddDays(expiring))) return false;
        if (f.MinWritingCredits is { } minWriting && r.WritingRemaining < minWriting) return false;
        if (f.MinSpeakingCredits is { } minSpeaking && r.SpeakingRemaining < minSpeaking) return false;
        if (!string.IsNullOrWhiteSpace(f.Source) && !Same(SourceGroup(r), f.Source) && !Same(r.UtmSource, f.Source)) return false;
        if (!string.IsNullOrWhiteSpace(f.Campaign) && !Same(r.UtmCampaign, f.Campaign)) return false;
        if (f.EmailConsent is { } emailConsent && r.MarketingEmail != emailConsent) return false;
        if (f.WhatsAppConsent is { } whatsAppConsent && r.MarketingWhatsApp != whatsAppConsent) return false;
        if (f.ExcludeSuppressed == true && (r.EmailSuppressed && f.EmailConsent == true || r.WhatsAppSuppressed && f.WhatsAppConsent == true)) return false;
        if (f.OnlineNow == true && !r.Online) return false;
        if (f.ActiveWithinDays is { } activeDays && (r.LastActive is not { } active || active < now.AddDays(-activeDays))) return false;
        if (f.NeverPractised == true && r.Practised) return false;
        if (f.HasAssessment == true && !r.HasAssessment) return false;
        if (f.MissingPhone == true && r.MobileRaw is not null) return false;
        if (f.MissingExamDate == true && r.ExamDate is not null) return false;
        if (f.PossibleDuplicate == true && !r.PossibleDuplicate) return false;
        return true;
    }

    private static bool MatchesAccess(CandidateRow r, string access) => access.ToLowerInvariant() switch
    {
        "free" => !r.ActivePaid && r.Packages.Count == 0,
        "paid" or "active" => r.ActivePaid,
        "expired" => !r.ActivePaid && r.Packages.Count > 0,
        "frozen" => r.Frozen,
        "ever_paid" => r.EverPaid,
        "never_paid" => !r.EverPaid,
        _ => true,
    };

    private static bool MatchesSearch(CandidateRow r, string term)
    {
        if (r.FullName.Contains(term, StringComparison.OrdinalIgnoreCase)
            || r.Email.Contains(term, StringComparison.OrdinalIgnoreCase)
            || r.Id.Contains(term, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var digits = new string(term.Where(char.IsDigit).ToArray());
        return digits.Length >= 3 && (r.MobileE164 ?? r.MobileRaw ?? string.Empty).Contains(digits, StringComparison.Ordinal);
    }

    /// <summary>The campaign tag first, then the referrer. No signal is Unknown, never guessed as Direct.</summary>
    private static string SourceGroup(CandidateRow r)
    {
        var signal = $"{r.UtmSource} {r.Referrer}".ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(signal)) return "unknown";
        if (signal.Contains("facebook") || signal.Contains("instagram") || signal.Contains("meta") || signal.Contains("fb")) return "meta";
        if (signal.Contains("google")) return "google";
        if (signal.Contains("direct")) return "direct";
        return "other";
    }

    // ── Page reads ──────────────────────────────────────────────────────

    private static string MaskEmail(string email)
    {
        var at = email.IndexOf('@');
        return at <= 0 ? "***" : $"{email[0]}***{email[at..]}";
    }

    private static string? MaskPhone(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        if (phone.Length <= 7) return "****";
        var dial = phone.StartsWith('+') ? phone[..3] : phone[..2];
        return $"{dial} **** {phone[^4..]}";
    }

    public async Task<object> SearchAsync(CandidateSearchRequest request, CancellationToken ct)
    {
        var rows = await LoadAsync(fresh: false, ct);
        var matched = Apply(rows, request.Filter);
        matched = request.Sort switch
        {
            "last_active" => matched.OrderByDescending(r => r.LastActive),
            "name" => matched.OrderBy(r => r.FullName, StringComparer.OrdinalIgnoreCase),
            "exam_date" => matched.OrderBy(r => r.ExamDate ?? DateOnly.MaxValue),
            _ => matched.OrderByDescending(r => r.RegisteredAt),
        };

        var list = matched.ToList();
        var pageSize = Math.Clamp(request.PageSize, 10, 200);
        var page = Math.Max(1, request.Page);
        return new
        {
            total = list.Count,
            page,
            pageSize,
            items = list.Skip((page - 1) * pageSize).Take(pageSize).Select(r => new
            {
                id = r.Id,
                name = r.FullName,
                email = MaskEmail(r.Email),
                mobile = MaskPhone(r.MobileE164 ?? r.MobileRaw),
                profession = r.ProfessionLabel,
                exam = r.ExamFormat is null ? BookingLabel(r.BookingStatus) : FormatLabel(r.ExamFormat),
                examDate = r.ExamDate,
                access = r.Access,
                package = r.CurrentPackage,
                registeredAt = r.RegisteredAt,
                lastActive = r.LastActive,
                online = r.Online,
                flags = r.Flags().ToList(),
            }),
        };
    }

    public async Task<object> GetFilterValuesAsync(CancellationToken ct)
    {
        var rows = await LoadAsync(fresh: false, ct);
        return new
        {
            packages = rows.SelectMany(r => r.Packages).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList(),
            phoneCountries = rows.Where(r => r.PhoneCountry is not null).Select(r => r.PhoneCountry!).Distinct().OrderBy(x => x).ToList(),
            targetCountries = rows.Where(r => r.TargetCountry is not null).Select(r => r.TargetCountry!).Distinct().OrderBy(x => x).ToList(),
            campaigns = rows.Where(r => r.UtmCampaign is not null).Select(r => r.UtmCampaign!).Distinct().OrderBy(x => x).Take(200).ToList(),
        };
    }

    public async Task<object> GetLiveAsync(CancellationToken ct)
    {
        var testIds = await MarketingEventSender.TestLearnerIdsAsync(db, ct);
        var rows = (await LoadAsync(fresh: false, ct)).Where(r => !r.IsTest).ToList();
        var now = clock.GetUtcNow();
        var startOfToday = CairoTime.DayBoundsUtc(CairoTime.DayOf(now)).StartUtc;
        object? live = null;
        if (Tunables.PresenceEnabled.Value)
        {
            presence.ExcludeFromHistory(testIds);
            var snapshot = presence.Read(testIds);
            live = new
            {
                onlineNow = snapshot.Online,
                activeRecently = snapshot.ActiveRecently,
                practising = snapshot.Practising,
                updatedAt = snapshot.At,
                onlineWindowSeconds = Tunables.PresenceOnlineWindowSeconds.Value,
                activeWindowMinutes = Tunables.PresenceActiveWindowMinutes.Value,
                history = presence.History().Select(h => new { at = h.At, online = h.Online }),
            };
        }

        return new
        {
            presenceAvailable = live is not null,
            live,
            totalRegistered = rows.Count,
            activePaid = rows.Count(r => r.ActivePaid),
            activeToday = rows.Count(r => r.LastActive >= startOfToday),
            active7Days = rows.Count(r => r.LastActive >= now.AddDays(-7)),
            active30Days = rows.Count(r => r.LastActive >= now.AddDays(-30)),
            newToday = rows.Count(r => r.RegisteredAt >= startOfToday),
            generatedAt = now,
        };
    }

    public async Task<object> GetOverviewAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var rangeTo = to ?? CairoTime.DayOf(now);
        var rangeFrom = from ?? rangeTo.AddDays(-29);
        var fromUtc = CairoTime.DayBoundsUtc(rangeFrom).StartUtc;
        var toUtc = CairoTime.DayBoundsUtc(rangeTo).EndUtc;

        var all = (await LoadAsync(fresh: false, ct)).Where(r => !r.IsTest).ToList();
        var inRange = all.Where(r => r.RegisteredAt >= fromUtc && r.RegisteredAt < toUtc).ToList();
        var ids = all.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

        var purchaseRows = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.TransactionType != "refund" && t.Status == "completed" && t.Amount > 0 && t.CreatedAt >= fromUtc && t.CreatedAt < toUtc)
            .Select(t => new { t.Id, t.LearnerUserId })
            .ToListAsync(ct);
        var purchases = purchaseRows.Where(t => ids.Contains(t.LearnerUserId)).ToList();
        var buyersInRange = purchases.Select(p => p.LearnerUserId).ToHashSet(StringComparer.Ordinal);
        var mockUsers = (await db.MockAttempts.AsNoTracking().Select(m => m.UserId).Distinct().ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

        static IEnumerable<object> Breakdown(IEnumerable<string?> values) => values
            .GroupBy(v => string.IsNullOrWhiteSpace(v) ? NotProvided : v!)
            .OrderByDescending(g => g.Count())
            .Select(g => new { label = g.Key, count = g.Count() });

        return new
        {
            from = rangeFrom,
            to = rangeTo,
            acquisition = new
            {
                registrations = inRange.Count,
                mobileCaptured = inRange.Count(r => r.MobileRaw is not null),
                mobileValid = inRange.Count(r => r.MobileE164 is not null),
                mobileVerified = (int?)null,
                signupStarts = (int?)null,
                byMethod = Breakdown(inRange.Select(r => r.RegistrationMethod)),
                bySource = Breakdown(inRange.Select(SourceGroup)),
                byPhoneCountry = Breakdown(inRange.Select(r => r.PhoneCountry)),
                byProfession = Breakdown(inRange.Select(r => r.ProfessionLabel)),
            },
            engagement = new
            {
                active24Hours = all.Count(r => r.LastActive >= now.AddHours(-24)),
                active7Days = all.Count(r => r.LastActive >= now.AddDays(-7)),
                active30Days = all.Count(r => r.LastActive >= now.AddDays(-30)),
                firstPracticeAttempted = all.Count(r => r.Practised),
                mocksAttempted = all.Count(r => mockUsers.Contains(r.Id)),
                samiIntroUsed = all.Count(r => r.SamiUsed > 0),
            },
            commercial = new
            {
                free = all.Count(r => !r.EverPaid),
                everPaid = all.Count(r => r.EverPaid),
                activePaid = all.Count(r => r.ActivePaid),
                purchasesInRange = purchases.Select(p => p.Id).Distinct().Count(),
                purchasesLast7Days = (await db.PaymentTransactions.AsNoTracking()
                        .Where(t => t.TransactionType != "refund" && t.Status == "completed" && t.Amount > 0 && t.CreatedAt >= now.AddDays(-7))
                        .Select(t => new { t.Id, t.LearnerUserId })
                        .ToListAsync(ct))
                    .Count(t => ids.Contains(t.LearnerUserId)),
                expiringIn7Days = all.Count(r => r.ActivePaid && r.Expiry >= now && r.Expiry <= now.AddDays(7)),
                expiringIn30Days = all.Count(r => r.ActivePaid && r.Expiry >= now && r.Expiry <= now.AddDays(30)),
                packageMix = Breakdown(all.Where(r => r.ActivePaid).Select(r => r.CurrentPackage)),
                sourceToPaid = inRange.GroupBy(SourceGroup).Select(g => new
                {
                    source = g.Key,
                    registrations = g.Count(),
                    paid = g.Count(r => r.EverPaid || buyersInRange.Contains(r.Id)),
                }),
            },
        };
    }

    public async Task<object?> GetCandidateAsync(string id, CancellationToken ct)
    {
        var row = (await LoadAsync(fresh: true, ct)).FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.Ordinal));
        if (row is null) return null;
        return new
        {
            id = row.Id,
            flags = row.Flags().ToList(),
            groups = Columns.GroupBy(c => c.Group).Select(g => new
            {
                group = g.Key,
                fields = g.Select(c => new { label = c.Label, value = Display(c.Read(row)) }),
            }),
        };
    }

    private static string Display(object? value) => value switch
    {
        null => NotProvided,
        string s when string.IsNullOrWhiteSpace(s) => NotProvided,
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? NotProvided,
    };

    // ── Saved views ─────────────────────────────────────────────────────

    public async Task<object> ListViewsAsync(CancellationToken ct)
    {
        var saved = await db.CandidateSavedViews.AsNoTracking().OrderBy(v => v.Name).ToListAsync(ct);
        var custom = saved.Select(v => (object)new
        {
            id = v.Id,
            name = v.Name,
            filter = JsonSerializer.Deserialize<CandidateFilter>(v.FiltersJson) ?? new CandidateFilter(),
            columns = JsonSerializer.Deserialize<string[]>(v.ColumnsJson) ?? [],
            builtIn = false,
        });
        return BuiltInViews().Concat(custom).ToList();
    }

    public async Task<object> SaveViewAsync(CandidateViewRequest request, string actorName, CancellationToken ct)
    {
        var name = (request.Name ?? string.Empty).Trim();
        if (name.Length is 0 or > 120)
        {
            throw ApiException.Validation("view_name_invalid", "Give the view a name of up to 120 characters.");
        }

        var known = Columns.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        var columns = (request.Columns ?? []).Where(key => known.Contains(key)).Distinct().ToList();
        var now = clock.GetUtcNow();
        var view = await db.CandidateSavedViews.FirstOrDefaultAsync(v => v.Name == name, ct);
        if (view is null)
        {
            view = new CandidateSavedView { Id = $"cview_{Guid.NewGuid():N}", Name = name, CreatedBy = Clip(actorName, 128), CreatedAt = now };
            db.CandidateSavedViews.Add(view);
        }
        view.FiltersJson = JsonSerializer.Serialize(request.Filter ?? new CandidateFilter());
        view.ColumnsJson = JsonSerializer.Serialize(columns);
        view.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        return new { id = view.Id, name = view.Name };
    }

    public async Task<bool> DeleteViewAsync(string id, CancellationToken ct)
    {
        var view = await db.CandidateSavedViews.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (view is null) return false;
        db.CandidateSavedViews.Remove(view);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    // ── Export ──────────────────────────────────────────────────────────

    public sealed record ExportFile(byte[] Bytes, string ContentType, string FileName, int Rows);

    /// <summary>
    /// Builds the file and writes the audit row (who, when, scope, count, columns, filters). No file is kept. A marketing export can only
    /// ever hold contacts with current consent for that channel, whatever filter or selection was sent.
    /// </summary>
    public async Task<ExportFile> ExportAsync(CandidateExportRequest request, bool operationalAllowed, string actorId, string actorName, CancellationToken ct)
    {
        if (!Tunables.CandidateExportEnabled.Value)
        {
            throw ApiException.Forbidden("candidate_export_disabled", "Candidate export is switched off in Admin > Settings.");
        }

        var purpose = string.IsNullOrWhiteSpace(request.Purpose) ? "operational" : request.Purpose.Trim().ToLowerInvariant();
        if (purpose is not ("operational" or "marketing_email" or "marketing_whatsapp"))
        {
            throw ApiException.Validation("export_purpose_invalid", "Choose a valid export purpose.");
        }
        if (purpose == "operational" && !operationalAllowed)
        {
            throw ApiException.Forbidden("candidate_export_marketing_only", "Your role can export consented marketing contacts only.");
        }

        var format = (request.Format ?? string.Empty).Trim().ToLowerInvariant();
        if (format is not ("xlsx" or "csv"))
        {
            throw ApiException.Validation("export_format_invalid", "Choose Excel (.xlsx) or CSV (.csv).");
        }

        var selectedColumns = (request.Columns ?? [])
            .Select(key => Columns.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.Ordinal)))
            .OfType<CandidateColumn>()
            .Where(c => purpose == "operational" || c.MarketingSafe)
            .ToList();
        if (selectedColumns.Count == 0)
        {
            throw ApiException.Validation("export_columns_required", "Choose at least one column to export.");
        }

        var scope = (request.Scope ?? string.Empty).Trim().ToLowerInvariant();
        var rows = await LoadAsync(fresh: true, ct);
        IEnumerable<CandidateRow> chosen = scope switch
        {
            "all" => rows,
            "filtered" => Apply(rows, request.Filter),
            "selected" => SelectedRows(rows, request.SelectedIds),
            _ => throw ApiException.Validation("export_scope_invalid", "Choose All users, Filtered results or Selected rows."),
        };
        chosen = purpose switch
        {
            "marketing_email" => chosen.Where(r => r.MarketingEmail && !r.EmailSuppressed && !r.IsTest && r.AccountStatus == "active"),
            "marketing_whatsapp" => chosen.Where(r => r.MarketingWhatsApp && !r.WhatsAppSuppressed && !r.IsTest && r.MobileE164 is not null && r.AccountStatus == "active"),
            _ => chosen,
        };

        var list = chosen.OrderByDescending(r => r.RegisteredAt).ToList();
        if (list.Count > Tunables.CandidateExportMaxRows.Value)
        {
            throw ApiException.Validation(
                "export_too_large",
                $"This export has {list.Count} rows, above the {Tunables.CandidateExportMaxRows.Value} row limit in Admin > Settings. Narrow the filters or raise the limit.");
        }

        var headers = selectedColumns.Select(c => c.Label).ToList();
        var now = clock.GetUtcNow();
        var label = string.IsNullOrWhiteSpace(request.ViewName) ? (scope == "filtered" ? "filtered" : scope) : request.ViewName;
        var purposePart = purpose == "operational" ? string.Empty : $"{purpose}_";
        var fileBase = $"OET_candidates_{purposePart}{MarketingExportWriter.Slug(label)}_{scope}_{CairoTime.DayOf(now):yyyy-MM-dd}";

        byte[] bytes;
        string contentType;
        if (format == "csv")
        {
            bytes = BuildCsv(headers, list, selectedColumns);
            contentType = "text/csv; charset=utf-8";
        }
        else
        {
            var data = list.Select(r => selectedColumns.Select(c => (object?)Display(c.Read(r))).ToArray());
            object?[][] info =
            [
                ["Generated", Date(now)],
                ["Scope", scope],
                ["Purpose", purpose],
                ["Rows", list.Count],
                ["Note", "Appearing in this file is not marketing permission. Use the email and WhatsApp consent columns."],
            ];
            bytes = MarketingExportWriter.XlsxRows(headers, data, info);
            contentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        }

        var fileName = $"{fileBase}.{format}";
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            ActorId = actorId,
            ActorName = Clip(actorName, 128),
            Action = ExportAuditAction,
            ResourceType = "CandidateExport",
            ResourceId = Clip(scope, 64),
            OccurredAt = now,
            Details = JsonSerializer.Serialize(new
            {
                scope,
                purpose,
                format,
                rows = list.Count,
                fileName,
                view = request.ViewName,
                columns = selectedColumns.Select(c => c.Key),
                filter = scope == "filtered" ? request.Filter : null,
                selected = scope == "selected" ? request.SelectedIds?.Count : null,
            }),
        });
        await db.SaveChangesAsync(ct);
        return new ExportFile(bytes, contentType, fileName, list.Count);
    }

    private static IEnumerable<CandidateRow> SelectedRows(IEnumerable<CandidateRow> rows, IReadOnlyList<string>? ids)
    {
        if (ids is null || ids.Count == 0)
        {
            throw ApiException.Validation("export_selection_required", "Select at least one row first.");
        }

        var set = ids.ToHashSet(StringComparer.Ordinal);
        return rows.Where(r => set.Contains(r.Id));
    }

    /// <summary>UTF-8 with a BOM so Arabic names open correctly. A checked E.164 number keeps its + as plain text; every other cell goes through the formula guard.</summary>
    private static byte[] BuildCsv(IReadOnlyList<string> headers, IReadOnlyList<CandidateRow> rows, IReadOnlyList<CandidateColumn> columns)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(',', headers.Select(MarketingExportWriter.CsvText))).Append("\r\n");
        foreach (var row in rows)
        {
            sb.Append(string.Join(',', columns.Select(c =>
            {
                var text = Display(c.Read(row));
                return E164Pattern.IsMatch(text) ? text : MarketingExportWriter.CsvText(text);
            }))).Append("\r\n");
        }

        var body = Encoding.UTF8.GetBytes(sb.ToString());
        return [.. Encoding.UTF8.GetPreamble(), .. body];
    }

    public async Task<object> ExportHistoryAsync(CancellationToken ct)
    {
        var events = await db.AuditEvents.AsNoTracking()
            .Where(e => e.Action == ExportAuditAction)
            .OrderByDescending(e => e.OccurredAt)
            .Take(100)
            .Select(e => new { e.Id, e.OccurredAt, e.ActorName, e.Details })
            .ToListAsync(ct);

        return events.Select(e => new
        {
            id = e.Id,
            at = e.OccurredAt,
            by = e.ActorName,
            details = string.IsNullOrEmpty(e.Details) ? null : JsonSerializer.Deserialize<JsonElement?>(e.Details),
        }).ToList();
    }
}
