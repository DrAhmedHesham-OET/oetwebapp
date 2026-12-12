using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Security;
using OetLearner.Api.Services.Listening;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>
/// Which free practice runs now: off, the legacy weekly campaign, or the one-time trial. They are mutually exclusive (owner specifications of
/// 8 Dec 2026): the master switch (<c>free_trial.master_enabled</c>, OFF by default) gates everything, and the selected mode runs only while the
/// master switch is ON and, for the one-time trial, inside its optional start and stop dates and with a positive allocation.
/// </summary>
public static class FreeTrialMode
{
    public const string Off = "off";
    public const string Weekly = "weekly";
    public const string OneTime = "one_time";

    /// <summary>Credits move in steps of this size: the welcome allocation, an individual adjustment and a bulk adjustment are all multiples of it (owner specification, 8 Dec 2026).</summary>
    public const int CreditStep = 100;

    /// <summary>The free practice mode that is in force at <paramref name="now"/>: <c>off</c>, <c>weekly</c> or <c>one_time</c>. An unreadable date never switches a mode on.</summary>
    public static string Effective(DateTimeOffset now)
    {
        if (!Tunables.FreeTrialMaster.Value) return Off;
        var mode = Tunables.FreeTrialMode.Value;
        if (string.Equals(mode, Weekly, StringComparison.Ordinal)) return Weekly;
        if (!string.Equals(mode, OneTime, StringComparison.Ordinal)) return Off;
        return Tunables.FreeTrialAllocation.Value > 0 && InWindow(now) ? OneTime : Off;
    }

    /// <summary>True from the start date (if any) up to, not including, the stop date (if any). An unreadable date means "not inside".</summary>
    public static bool InWindow(DateTimeOffset now)
    {
        var starts = Tunables.FreeTrialStartsAt.Value?.Trim();
        if (!string.IsNullOrEmpty(starts)
            && !(DateTimeOffset.TryParse(starts, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var from) && from <= now)) return false;
        var ends = Tunables.FreeTrialEndsAt.Value?.Trim();
        if (!string.IsNullOrEmpty(ends)
            && !(DateTimeOffset.TryParse(ends, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var until) && now < until)) return false;
        return true;
    }

    /// <summary>True when the one-time trial is live: master ON, mode <c>one_time</c>, inside its dates, allocation above 0.</summary>
    public static bool IsOneTime(DateTimeOffset now) => string.Equals(Effective(now), OneTime, StringComparison.Ordinal);

    /// <summary>True when the legacy weekly campaign is allowed to grant: master ON and mode <c>weekly</c> (an explicit owner choice).</summary>
    public static bool IsWeekly(DateTimeOffset now) => string.Equals(Effective(now), Weekly, StringComparison.Ordinal);

    public static bool IsOneTimeNow => IsOneTime(DateTimeOffset.UtcNow);

    public static bool IsWeeklyNow => IsWeekly(DateTimeOffset.UtcNow);

    /// <summary>The credits one activity costs. Listening and Reading are full tests; Writing is one letter; Speaking is one Live Virtual Patient card.</summary>
    public static int CostOf(string skill) => skill switch
    {
        FreePracticeSkills.Listening => Tunables.FreeTrialCostListening.Value,
        FreePracticeSkills.Reading => Tunables.FreeTrialCostReading.Value,
        FreePracticeSkills.Writing => Tunables.FreeTrialCostWriting.Value,
        FreePracticeSkills.Speaking => Tunables.FreeTrialCostSpeaking.Value,
        _ => int.MaxValue,
    };

    public static string Label(string skill) => skill switch
    {
        FreePracticeSkills.Listening => "Full Listening test",
        FreePracticeSkills.Reading => "Full Reading test",
        FreePracticeSkills.Writing => "Writing assessment",
        FreePracticeSkills.Speaking => "Live Virtual Patient Speaking",
        _ => skill,
    };

    public static readonly string[] Skills = [FreePracticeSkills.Listening, FreePracticeSkills.Reading, FreePracticeSkills.Writing, FreePracticeSkills.Speaking];

    /// <summary>
    /// Whether the trial pays for this kind of start. Listening and Reading only as a full timed test (Listening exam or home, Reading exam
    /// with no part scope); Writing on computer or paper; Speaking as one Live Virtual Patient card (never the AI two-card exam).
    /// </summary>
    public static bool Covers(string skill, string mode, string attemptKey) => skill switch
    {
        FreePracticeSkills.Listening => mode is "exam" or "home",
        FreePracticeSkills.Reading => mode == "exam" && attemptKey.Contains(":exam:-:", StringComparison.Ordinal),
        FreePracticeSkills.Writing => mode is "computer" or "paper",
        FreePracticeSkills.Speaking => mode == "practice",
        _ => false,
    };

    public static int ActiveMinutes(string skill) => skill switch
    {
        FreePracticeSkills.Listening => Tunables.FreeTrialActiveMinutesListening.Value,
        FreePracticeSkills.Reading => Tunables.FreeTrialActiveMinutesReading.Value,
        FreePracticeSkills.Writing => Tunables.FreeTrialActiveMinutesWriting.Value,
        _ => Tunables.FreeTrialActiveMinutesSpeaking.Value,
    };

    public static int CatalogMax(string skill) => skill switch
    {
        FreePracticeSkills.Listening => Tunables.FreeTrialMaxListening.Value,
        FreePracticeSkills.Reading => Tunables.FreeTrialMaxReading.Value,
        FreePracticeSkills.Writing => Tunables.FreeTrialMaxWriting.Value,
        _ => Tunables.FreeTrialMaxSpeaking.Value,
    };

    /// <summary>The page a catalogue item opens in the learner app.</summary>
    /// <param name="mode">The mode of the attempt being resumed: a Listening "home" attempt only reopens in home mode.</param>
    /// <param name="attemptKey">The hold being resumed. A Speaking hold is keyed "practice:{sessionId}", so it reopens that session.</param>
    public static string LearnerUrl(string skill, string contentId, string? mode = null, string? attemptKey = null) => skill switch
    {
        FreePracticeSkills.Listening => $"/listening/paper/{Uri.EscapeDataString(contentId)}?mode={(mode == "home" ? "home" : "exam")}",
        FreePracticeSkills.Reading => $"/reading/paper/{Uri.EscapeDataString(contentId)}",
        FreePracticeSkills.Writing => $"/writing/practice/session/{Uri.EscapeDataString(contentId)}{(mode == "paper" ? "?format=paper" : "")}",
        _ when SpeakingSessionIdOf(attemptKey) is { } sessionId => $"/speaking/sessions/{Uri.EscapeDataString(sessionId)}",
        _ => $"/speaking/roleplay/{Uri.EscapeDataString(contentId)}",
    };

    internal static string? SpeakingSessionIdOf(string? attemptKey)
        => attemptKey?.StartsWith("practice:", StringComparison.Ordinal) == true ? attemptKey["practice:".Length..] : null;

    /// <summary>The time-limited offer of the upgrade message, only while it is live and has text.</summary>
    public static (string Title, string Text, DateTimeOffset EndsAt)? LivePromo(DateTimeOffset now)
    {
        var text = Tunables.FreeTrialPromoText.Value?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (!DateTimeOffset.TryParse(Tunables.FreeTrialPromoStartsAt.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var start)) return null;
        if (!DateTimeOffset.TryParse(Tunables.FreeTrialPromoEndsAt.Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var end)) return null;
        if (now < start || now >= end) return null;
        var title = string.IsNullOrWhiteSpace(Tunables.FreeTrialPromoTitle.Value) ? "Limited-time offer" : Tunables.FreeTrialPromoTitle.Value.Trim();
        return (title, text, end);
    }
}

/// <summary>What the trial says about one start. <see cref="Applies"/> false: the trial has nothing to do with it (the paid path decides alone).</summary>
public sealed record FreeTrialDecision(bool Applies, bool Covered, ApiException? Refusal)
{
    public static readonly FreeTrialDecision NotApplicable = new(false, false, null);
    public static readonly FreeTrialDecision Funded = new(true, true, null);
    public static FreeTrialDecision Refuse(ApiException refusal) => new(true, false, refusal);
}

/// <summary>Device and network signals of the request that claims or spends the trial. Raw values never leave this object: they are hashed before storage.</summary>
/// <param name="ServerDeviceId">The server-issued device cookie (<c>oet_ftd</c>): a confirmed device, like the app's persistent device id. The fingerprint is evidence only.</param>
/// <param name="ClaimVerified">True only for the learner's own POST /v1/free-trial/claim after its Turnstile check passed (or was not required). Any other
/// learner request (a status read, the catalogue, the dashboard, a Listening, Reading, Writing or Speaking start) may read a wallet but never creates one,
/// whether or not the claim challenge is switched on.</param>
public sealed record FreeTrialSignals(string? IpAddress, string? DeviceId, string? Fingerprint, string? ServerDeviceId = null, bool ClaimVerified = false);

/// <summary>An administrator's request to grant the welcome allocation to one learner (single or bulk). The same eligibility engine as the learner's own claim decides.</summary>
public sealed record FreeTrialGrantRequest(string Source, FreePracticeActor Actor);

/// <param name="Outcome">granted, already_granted, trial_off, not_learner, email_unverified, disposable_email, no_content, refused, or the stored status (not_offered, redeemed, denied, pending_review).</param>
public sealed record FreeTrialGrantResult(bool Granted, string Outcome, IReadOnlyList<string> Reasons);

public interface IFreeTrialService
{
    /// <summary>Read-only for the wallet (it may grant the trial on first touch, exactly once): can this start be paid by the trial.</summary>
    Task<FreeTrialDecision> CheckAsync(string userId, string skill, string mode, string? contentId, CancellationToken ct);

    /// <summary>Atomically reserves the cost of this attempt from the wallet. Idempotent on the attempt key; never spends twice.</summary>
    Task<FreeTrialDecision> ReserveAsync(string userId, string skill, string mode, string attemptKey, string? contentId, CancellationToken ct);

    /// <summary>True when the trial already holds or paid for this attempt key (a resume, retry or second device).</summary>
    Task<bool> IsFundedAsync(string attemptKey, CancellationToken ct);

    /// <summary>True when the trial holds or paid for an attempt of this learner on this content.</summary>
    Task<bool> HasFundedAttemptOnContentAsync(string userId, string contentId, CancellationToken ct);

    /// <summary>Settles the attempt once: the result was delivered (or the attempt ended). A no-op for an unknown or already settled key.</summary>
    Task SettleAsync(string attemptKey, string reason, CancellationToken ct);

    /// <summary>Refunds the attempt once after a verified platform or provider failure. A no-op for an unknown, settled or refunded key.</summary>
    Task RefundAsync(string attemptKey, string reason, CancellationToken ct);

    /// <summary>The learner's trial: grants it once on first call when eligible.</summary>
    Task<FreeTrialStatusResponse> GetStatusAsync(string userId, FreeTrialSignals? signals, bool claim, CancellationToken ct);

    Task<FreeTrialCatalogResponse> GetCatalogAsync(string userId, CancellationToken ct);

    Task RecordUpgradeClickAsync(string userId, string? source, CancellationToken ct);

    /// <summary>Grants the welcome allocation to one learner from an administrator's action through the same eligibility engine as the learner's own claim.</summary>
    Task<FreeTrialGrantResult> GrantAsync(LearnerDbContext db, string userId, FreeTrialGrantRequest request, CancellationToken ct);

    /// <summary>Settles finished and expired attempts and deletes expired events and old device links. Returns the number of rows changed.</summary>
    Task<int> SweepAsync(CancellationToken ct);
}

/// <param name="Paused">True when an administrator switched this activity off (the learner's balance is untouched; the Centre says it is paused).</param>
public sealed record FreeTrialSkillCost(string Skill, string Label, int Cost, bool Affordable, bool Paused = false);

public sealed record FreeTrialPromoView(string Title, string Text, DateTimeOffset EndsAt);

public sealed record FreeTrialActiveAttemptView(string Skill, string? ContentId, string? ResumeUrl, DateTimeOffset StartedAt, DateTimeOffset ActiveUntil);

/// <param name="State">unavailable (trial not live), not_learner, unclaimed, granted, exhausted, expired, pending_review, redeemed, denied, disabled, shared_device, not_offered, no_content, email_unverified, vpn_detected, disposable_email, grants_paused, deferred.</param>
/// <param name="ExpiresAt">When the wallet stops being usable (null = no expiry, the default).</param>
/// <param name="RedemptionPaused">True when new free attempts are switched off for everyone (credits kept, attempts already started finish).</param>
public sealed record FreeTrialStatusResponse(
    string Mode,
    bool Live,
    string State,
    int Allocation,
    int Balance,
    int Reserved,
    int Spent,
    IReadOnlyList<FreeTrialSkillCost> Costs,
    int LowBalanceThreshold,
    bool LowBalance,
    string UpgradeUrl,
    string SupportUrl,
    FreeTrialPromoView? Promo,
    FreeTrialActiveAttemptView? Active,
    string? Title,
    string? Message,
    DateTimeOffset? ExpiresAt = null,
    bool RedemptionPaused = false,
    string? Reason = null);

public sealed record FreeTrialCatalogItem(string Id, string ContentId, string Title, string Url, int Cost, bool Affordable, bool Resume = false);

public sealed record FreeTrialCatalogSkill(string Skill, string Label, int Cost, IReadOnlyList<FreeTrialCatalogItem> Items);

public sealed record FreeTrialCatalogResponse(FreeTrialStatusResponse Status, string? ProfessionId, IReadOnlyList<FreeTrialCatalogSkill> Skills);

/// <summary>The candidate-facing refusals of the trial (messages of the specification, section "Messages"). Never mention providers or AI.</summary>
public static class FreeTrialMessages
{
    public const string EmailUnverified = "free_trial_email_unverified";
    public const string VpnDetected = "free_trial_vpn_detected";
    public const string VpnCheckUnavailable = "free_trial_vpn_check_unavailable";
    public const string Redeemed = "free_trial_redeemed";
    public const string UnderReview = "free_trial_under_review";
    public const string Exhausted = "free_trial_exhausted";
    public const string Insufficient = "free_trial_insufficient";
    public const string ActiveAttempt = "free_trial_active_attempt";
    public const string DisposableEmail = "free_trial_disposable_email";
    public const string NoContent = "free_trial_no_content";
    public const string Disabled = "free_trial_disabled";
    public const string SharedDevice = "free_trial_shared_device";

    // Incident hotfix 11 Dec 2026: state-specific, truthful wording. A learner is never told they "redeemed" a trial unless their history says so.
    public const string NotOfferedActive = "free_trial_not_offered_active";
    public const string NotOfferedPast = "free_trial_not_offered_past";
    public const string NotOfferedOther = "free_trial_not_offered_other";
    public const string NotAvailable = "free_trial_not_available";

    // Owner directive of 9 Dec 2026 (switches, usage limits, spend caps, expiry): every one is a temporary or configured pause. None deducts credits,
    // none mentions a budget, and none touches paid access.
    public const string Paused = "free_trial_paused";
    public const string SkillPaused = "free_trial_skill_paused";
    public const string GrantsPaused = "free_trial_grants_paused";
    public const string Expired = "free_trial_expired";
    public const string AttemptLimit = "free_trial_attempt_limit";
    public const string Deferred = "free_trial_deferred";

    public const string ExhaustedTitle = "Ready to Take Your OET Preparation Further?";

    public static (string Title, string Message) Text(string code, int balance = 0) => code switch
    {
        EmailUnverified => ("Verify your email to unlock your free credits",
            "Please verify your email address to unlock your free practice credits. Check your inbox for the verification code, or resend it."),
        VpnDetected => ("VPN or Proxy Detected",
            "For the fairness and security of the free trial, please turn off your VPN, proxy or Tor connection and select Check Connection Again. Your account and any paid access are not affected."),
        VpnCheckUnavailable => ("We could not check your connection yet",
            "We could not confirm your connection just now, so your free practice is on hold for a moment. Your free credits are safe and unchanged, and nothing is lost. Please try again shortly. Your account and any paid access are not affected."),
        Redeemed => ("Free Trial Already Redeemed",
            "This account has already used its free practice trial. Continue your preparation with one of our subscriptions or packages."),
        UnderReview => ("Your Free Trial Is Under Review",
            "We are reviewing your free trial to keep it fair for everyone. You can start practising as soon as it is approved. If you need help, please contact our support team."),
        Exhausted => (ExhaustedTitle,
            "You have used your free practice credits. Ready to keep practising? Explore Subscriptions & Packages."),
        DisposableEmail => ("Use a permanent email address",
            "Free practice credits are not available for temporary email addresses. Change your account email to a permanent address and verify it to unlock your free credits."),
        NoContent => ("Your free practice is being prepared",
            "Your free practice activities for your profession are not ready yet. They will appear here as soon as they are available. Your account and any paid access are not affected."),
        Disabled => ("Free practice is not available on your account",
            "Please contact Support if you think this is a mistake. Paid access remains unchanged."),
        NotAvailable => ("Free offer not available",
            "This free offer is not available on your account. Your paid access, if you have any, is not affected."),
        NotOfferedActive => ("Your course is active",
            "This free offer is for eligible candidates. Your paid access is unchanged."),
        NotOfferedPast => ("Free offer not available",
            "This free offer is not available on your account under the current eligibility rules."),
        NotOfferedOther => ("Free offer not available",
            "This free offer is not available on your account."),
        SharedDevice => ("Free Trial Already Used on This Device",
            "A free practice trial has already been used on this device with another account, so this account cannot use free credits here. Your account and any paid access are not affected. If you think this is a mistake, please contact our support team."),
        ActiveAttempt => ("Finish your current free activity first",
            "You can have one free practice activity in progress at a time. Finish or submit your current activity, then start the next one."),
        Paused => ("Free practice is paused for now",
            "Free practice activities are temporarily paused. Your free credits are safe and unchanged. Please check back soon, or choose a subscription or package to keep practising now."),
        SkillPaused => ("This free activity is paused for now",
            "This type of free practice is temporarily paused. Your free credits are unchanged: you can choose another activity or check back soon."),
        GrantsPaused => ("Free credits are not being issued right now",
            "New free practice credits are paused at the moment. Nothing is lost: please check back soon, or choose a subscription or package to start practising now."),
        Expired => ("Your free practice credits have expired",
            "Your free practice credits are no longer valid. Choose a subscription or package to keep practising."),
        AttemptLimit => ("You have used the free attempts for this activity",
            "You have used all the free attempts available for this activity. Your remaining free credits are unchanged: choose another activity, or choose a subscription or package to keep practising."),
        Deferred => ("Free practice will reopen soon",
            "Free practice for this activity has reached its limit for the moment. Your free credits are safe and unchanged. Please try again after the reset time, or choose a subscription or package to keep practising now."),
        _ => ("Not enough free credits for this activity", $"You have {balance} free credits left."),
    };

    /// <summary>
    /// A temporary pause (a usage limit or spend cap): the message and a <c>resetsAt</c> field state when free practice for this activity opens
    /// again. Never says why in terms of money, never mentions a limit amount, and never changes the learner's credits.
    /// </summary>
    internal static ApiException DeferredUntil(DateTimeOffset resetsAt)
    {
        var zone = FreeTrialLimits.Zone();
        var when = TimeZoneInfo.ConvertTime(resetsAt, zone).ToString("ddd d MMM, HH:mm", CultureInfo.InvariantCulture);
        var (title, _) = Text(Deferred);
        var message = $"Free practice for this activity has reached its limit for the moment. Your free credits are safe and unchanged. Please try again after {when} ({FreeTrialLimits.ZoneLabel(zone)}), or choose a subscription or package to keep practising now.";
        var fields = new List<ApiFieldError>
        {
            new("title", "free_trial_title", title),
            new("upgradeUrl", "free_trial_upgrade_url", Tunables.FreeTrialUpgradeUrl.Value),
            new("resetsAt", "free_trial_resets_at", resetsAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)),
        };
        return ApiException.PaymentRequired(Deferred, $"{title}. {message}", fields);
    }

    internal static ApiException Create(string code, IEnumerable<ApiFieldError>? extra = null, int balance = 0)
    {
        var (title, message) = Text(code, balance);
        var fields = new List<ApiFieldError>
        {
            new("title", "free_trial_title", title),
            new("upgradeUrl", "free_trial_upgrade_url", Tunables.FreeTrialUpgradeUrl.Value),
        };
        if (code is UnderReview or Disabled or SharedDevice) fields.Add(new("supportUrl", "free_trial_support_url", Tunables.FreeTrialSupportUrl.Value));
        if (code is Exhausted or Insufficient or Redeemed or Expired && FreeTrialMode.LivePromo(DateTimeOffset.UtcNow) is { } promo)
        {
            fields.Add(new("promoTitle", "free_trial_promo_title", promo.Title));
            fields.Add(new("promoText", "free_trial_promo_text", promo.Text));
            fields.Add(new("promoEndsAt", "free_trial_promo_ends_at", promo.EndsAt.UtcDateTime.ToString("O")));
        }
        if (extra is not null) fields.AddRange(extra);
        return ApiException.PaymentRequired(code, $"{title}. {message}", fields);
    }

    internal static ApiException InsufficientFor(int cost, int balance)
    {
        var options = FreeTrialMode.Skills
            .Where(s => FreeTrialMode.CostOf(s) <= balance)
            .Select(s => $"{FreeTrialMode.Label(s)} ({FreeTrialMode.CostOf(s)} credits)")
            .ToList();
        var (title, _) = Text(Insufficient, balance);
        var message = options.Count == 0
            ? $"This activity needs {cost} credits and you have {balance} free credits left."
            : $"This activity needs {cost} credits and you have {balance} free credits left. You can still start: " + string.Join(", ", options) + ".";
        var fields = new List<ApiFieldError>
        {
            new("title", "free_trial_title", title),
            new("upgradeUrl", "free_trial_upgrade_url", Tunables.FreeTrialUpgradeUrl.Value),
            new("cost", "free_trial_cost", cost.ToString(CultureInfo.InvariantCulture)),
            new("balance", "free_trial_balance", balance.ToString(CultureInfo.InvariantCulture)),
            new("options", "free_trial_options", string.Join("|", options)),
        };
        return ApiException.PaymentRequired(Insufficient, $"{title}. {message}", fields);
    }
}

/// <summary>
/// The one-time 600-credit Free Practice Trial (owner specification of 8 Dec 2026). One wallet per account, granted once after the
/// eligibility checks, spent across Listening, Reading, Writing and Speaking at fixed costs, and never refilled. A separate wallet beside
/// billing: it never reads or writes a paid balance or entitlement. Every wallet change runs in one transaction under a per-account advisory
/// lock and writes an immutable ledger row with its own transaction id and a unique idempotency key, so two devices or a retry can never
/// spend, settle or refund twice, and the database refuses a negative balance.
/// </summary>
public sealed partial class FreeTrialService(
    IServiceScopeFactory scopeFactory,
    IHttpContextAccessor httpContextAccessor,
    IIpIntelligenceService ipIntelligence,
    IOptions<AuthTokenOptions> authOptions,
    TimeProvider clock,
    ILogger<FreeTrialService> logger) : IFreeTrialService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static string Fit(string value, int max) => value.Length <= max ? value : value[..max];
    internal static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid():N}";
    private static string Norm(string value) => value.Trim().ToLowerInvariant();

    // ── Identifier hashing (privacy: raw network addresses, device ids and fingerprints are never stored) ──────────────

    private byte[]? hashKey;

    private byte[] HashKey => hashKey ??= SHA256.HashData(Encoding.UTF8.GetBytes(
        "oet-free-trial-identifiers|" + (authOptions.Value.AccessTokenSigningKey ?? "oet-free-trial")));

    internal string? HashIdentifier(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return Convert.ToHexString(HMACSHA256.HashData(HashKey, Encoding.UTF8.GetBytes(value.Trim().ToLowerInvariant()))).ToLowerInvariant();
    }

    /// <summary>The server-issued device cookie: a random id the browser sends back on every request (never derived from the learner), so a second account on the same browser is recognised without a fingerprint guess.</summary>
    internal const string DeviceCookie = "oet_ftd";

    private FreeTrialSignals CurrentSignals(string? fingerprint = null)
    {
        var http = httpContextAccessor.HttpContext;
        if (http is null) return new FreeTrialSignals(null, null, fingerprint);
        var device = http.Request.Headers["X-OET-Device-Id"].ToString().Trim();
        var print = fingerprint ?? http.Request.Headers["X-OET-Fingerprint"].ToString().Trim();
        return new FreeTrialSignals(
            http.Connection.RemoteIpAddress?.ToString(),
            string.IsNullOrEmpty(device) ? null : Fit(device, 200),
            string.IsNullOrEmpty(print) ? null : Fit(print, 200),
            ServerDeviceId(http));
    }

    /// <summary>The request's server-issued device id: the cookie it sent, or a new one issued on this response (null when the response already started).</summary>
    internal static string? ServerDeviceId(HttpContext http)
    {
        var server = http.Request.Cookies[DeviceCookie]?.Trim();
        if (!string.IsNullOrEmpty(server) && server.Length is >= 16 and <= 64) return server;
        if (http.Response.HasStarted) return null;
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        http.Response.Cookies.Append(DeviceCookie, id, new CookieOptions
        {
            HttpOnly = true,
            Secure = http.Request.IsHttps,
            // None so the apps (a different origin) send it back too; browsers require Secure with None, so plain http (local development) uses Lax.
            SameSite = http.Request.IsHttps ? SameSiteMode.None : SameSiteMode.Lax,
            Expires = DateTimeOffset.UtcNow.AddYears(2),
            IsEssential = true,
            Path = "/",
        });
        return id;
    }

    // ── Locking ──────────────────────────────────────────────────────────────────────────────────────────────

    internal static async Task<IDbContextTransaction?> BeginLockedAsync(LearnerDbContext db, string userId, CancellationToken ct)
    {
        if (!db.Database.IsNpgsql()) return null;
        var transaction = await db.Database.BeginTransactionAsync(ct);
        var lockKey = $"free-trial:{userId}";
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0));", ct);
        return transaction;
    }

    // ── Catalogue ────────────────────────────────────────────────────────────────────────────────────────────

    internal static string NormalizeContentId(string skill, string contentId)
        => skill == FreePracticeSkills.Writing && Guid.TryParse(contentId, out var g) ? g.ToString("D") : contentId.Trim();

    private static async Task<bool> InCatalogAsync(LearnerDbContext db, string userId, string skill, string contentId, CancellationToken ct)
    {
        var profession = await LearnerProfessionGuard.GetLearnerProfessionAsync(db, userId, ct);
        var id = NormalizeContentId(skill, contentId);
        return await db.FreeTrialContentItems.AsNoTracking().AnyAsync(i =>
            i.Skill == skill && i.ContentId == id && i.Active && i.QualityApproved
            && (i.ProfessionId == "all" || (profession != null && i.ProfessionId == profession)), ct);
    }

    // ── Decisions ────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<FreeTrialDecision> CheckAsync(string userId, string skill, string mode, string? contentId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (string.IsNullOrWhiteSpace(userId) || !FreeTrialMode.IsOneTime(now)) return FreeTrialDecision.NotApplicable;
        skill = Norm(skill);
        mode = Norm(mode);
        // A read gate has no attempt key: a Reading "exam" read is judged as a full test (the start decides the scope).
        if (!FreeTrialMode.Covers(skill, mode, skill == FreePracticeSkills.Reading ? ":exam:-:" : string.Empty)) return FreeTrialDecision.NotApplicable;

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            if (contentId is not null && !await InCatalogAsync(db, userId, skill, contentId, ct)) return FreeTrialDecision.NotApplicable;

            // Only the learner's own request may create the wallet (it records that request's network and device). A study-plan
            // view by an admin or a background plan rebuild reads an existing wallet only (management review 8 Dec 2026 fixes).
            var own = string.Equals(
                httpContextAccessor.HttpContext?.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, userId, StringComparison.Ordinal);
            var signals = own ? CurrentSignals() : null;
            var (account, transient) = own
                ? await EnsureAccountAsync(db, userId, signals!, recordEvents: false, ct)
                : (await db.FreeTrialAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.UserId == userId, ct), (ApiException?)null);
            if (transient is not null) return FreeTrialDecision.Refuse(transient);
            if (account is null) return FreeTrialDecision.NotApplicable;

            var gate = await GateAsync(db, account, signals, ct);
            if (gate is not null) return gate;

            // The network address belongs to the learner's own request only (never an administrator viewing a plan).
            if (own && await VpnRefusalAsync(db, userId, recordEvent: false, ct) is { } vpn) return FreeTrialDecision.Refuse(vpn);

            var open = await OpenReservationsAsync(db, userId, ct);
            var blocking = await FirstBlockingAsync(db, open, null, now, ct);
            if (blocking is not null) return FreeTrialDecision.Refuse(await ActiveRefusalAsync(db, blocking, ct));

            // Switches, wallet expiry, attempt maxima, usage limits and spend caps. Advisory here (no lock): the reservation decides again atomically.
            if (await FreeTrialLimits.StartRestrictionAsync(db, account, skill, now, locked: false, ct) is { } restriction)
                return FreeTrialDecision.Refuse(restriction);

            var cost = FreeTrialMode.CostOf(skill);
            return account.Balance >= cost ? FreeTrialDecision.Funded : FreeTrialDecision.Refuse(BalanceRefusal(account, cost));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Free trial check failed for {UserId}; the paid path decides alone.", userId);
            return FreeTrialDecision.NotApplicable;
        }
    }

    public async Task<FreeTrialDecision> ReserveAsync(string userId, string skill, string mode, string attemptKey, string? contentId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(attemptKey)) return FreeTrialDecision.NotApplicable;
        var key = Fit(attemptKey.Trim(), 200);
        skill = Norm(skill);
        mode = Norm(mode);

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

            // Resume first, whatever the mode says now: an attempt the trial already holds or paid for continues on it.
            var existing = await db.FreeTrialReservations.AsNoTracking().FirstOrDefaultAsync(r => r.AttemptKey == key, ct);
            if (existing is { Status: FreeTrialReservationStatuses.Reserved or FreeTrialReservationStatuses.Settled }) return FreeTrialDecision.Funded;

            if (!FreeTrialMode.IsOneTime(now) || !FreeTrialMode.Covers(skill, mode, key)) return FreeTrialDecision.NotApplicable;
            if (string.IsNullOrWhiteSpace(contentId) || !await InCatalogAsync(db, userId, skill, contentId, ct)) return FreeTrialDecision.NotApplicable;
            var normalizedContent = NormalizeContentId(skill, contentId);

            var signals = CurrentSignals();
            var (_, transient) = await EnsureAccountAsync(db, userId, signals, recordEvents: true, ct);
            if (transient is not null) return FreeTrialDecision.Refuse(transient);

            await using var transaction = await BeginLockedAsync(db, userId, ct);
            var account = await db.FreeTrialAccounts.FirstOrDefaultAsync(a => a.UserId == userId, ct);
            if (account is null) return FreeTrialDecision.NotApplicable;

            // The device locks make "first use claims the device" atomic for a wallet an administrator granted without a recorded device.
            var devices = DevicesOf(signals);
            await LockDevicesAsync(db, devices, ct);
            var gate = await GateAsync(db, account, signals, ct);
            if (gate is not null) return gate;

            if (await VpnRefusalAsync(db, userId, recordEvent: true, ct) is { } vpn)
            {
                await db.SaveChangesAsync(ct);
                if (transaction is not null) await transaction.CommitAsync(ct);
                return FreeTrialDecision.Refuse(vpn);
            }

            // Devices seen at use are kept as evidence; the first device of a wallet granted without one becomes its claim device.
            await UpsertDeviceLinksAsync(db, userId, devices, claim: !await db.FreeTrialDeviceLinks.AnyAsync(l => l.UserId == userId && l.Claim, ct), now, ct);

            // One active free attempt per wallet: finished or expired Listening/Reading holds are settled here, under the lock.
            var open = await db.FreeTrialReservations
                .Where(r => r.UserId == userId && r.Status == FreeTrialReservationStatuses.Reserved)
                .ToListAsync(ct);
            foreach (var hold in open.ToList())
            {
                if (await IsObjectiveDoneAsync(db, hold, now, ct))
                {
                    ApplySettle(db, account, hold, now, hold.ActiveUntil <= now ? "time_elapsed" : "attempt_finished");
                    open.Remove(hold);
                }
            }
            var blocking = await FirstBlockingAsync(db, open, key, now, ct);
            if (blocking is not null)
            {
                await db.SaveChangesAsync(ct);
                if (transaction is not null) await transaction.CommitAsync(ct);
                return FreeTrialDecision.Refuse(await ActiveRefusalAsync(db, blocking, ct));
            }

            // The authoritative decision on the switches, expiry, attempt maxima, usage limits and spend caps. The cap check reads the counted spend
            // under the global budget lock and the reservation below is committed in the same transaction, so two requests can never both pass a cap.
            var restriction = await FreeTrialLimits.StartRestrictionAsync(db, account, skill, now, locked: true, ct);
            if (restriction is not null)
            {
                await db.SaveChangesAsync(ct);
                if (transaction is not null) await transaction.CommitAsync(ct);
                return FreeTrialDecision.Refuse(restriction);
            }

            var cost = FreeTrialMode.CostOf(skill);
            if (account.Balance < cost)
            {
                AddEvent(db, userId, "consume_refused_balance", $"{skill}:{cost}:{account.Balance}", null, null, now);
                await db.SaveChangesAsync(ct);
                if (transaction is not null) await transaction.CommitAsync(ct);
                return FreeTrialDecision.Refuse(BalanceRefusal(account, cost));
            }

            var reservation = await db.FreeTrialReservations.FirstOrDefaultAsync(r => r.AttemptKey == key, ct);
            var sequence = 0;
            if (reservation is null)
            {
                reservation = new FreeTrialReservation { Id = NewId("ftr"), UserId = userId, AttemptKey = key };
                db.FreeTrialReservations.Add(reservation);
            }
            else
            {
                // The same attempt asked again after a refund (a failed create, then a retry): a fresh hold on the same row.
                sequence = await db.FreeTrialLedgerEntries.CountAsync(e => e.ReservationId == reservation.Id && e.Kind == FreeTrialLedgerKinds.Reservation, ct);
            }

            reservation.Skill = skill;
            reservation.Mode = Fit(mode, 32);
            reservation.ContentId = Fit(normalizedContent, 64);
            reservation.Units = cost;
            reservation.Status = FreeTrialReservationStatuses.Reserved;
            reservation.ActiveUntil = now.AddMinutes(FreeTrialMode.ActiveMinutes(skill));
            reservation.CreatedAt = now;
            reservation.SettledAt = null;
            reservation.RefundedAt = null;
            reservation.OutcomeReason = null;
            // The cost estimate of this attempt is fixed now and counted by the spend caps and the cost dashboard until real usage is reconciled.
            reservation.EstimatedCostUsd = FreeTrialLimits.Estimate(skill);
            reservation.CountedCostUsd = reservation.EstimatedCostUsd;
            reservation.ActualCostUsd = null;
            reservation.CostReconciledAt = null;

            account.Balance -= cost;
            account.Reserved += cost;
            account.UpdatedAt = now;
            AddLedger(db, account, FreeTrialLedgerKinds.Reservation, cost, reservation, $"reserve:{reservation.Id}:{sequence}", null, null, now);

            await db.SaveChangesAsync(ct);
            // Alerts at the configured percentages of an enabled cap (Super Admin panel). They never impose a limit.
            await FreeTrialLimits.RecordCapAlertsAsync(db, now, ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return FreeTrialDecision.Funded;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail-open, like the weekly campaign: nothing was committed, so the start continues on the paid path.
            logger.LogError(ex, "Free trial reservation failed for {UserId}, attempt {AttemptKey}; falling back to the paid path.", userId, key);
            return FreeTrialDecision.NotApplicable;
        }
    }

    private static FreeTrialDecision? AccountGate(FreeTrialAccount account)
    {
        var reasons = account.ReasonCodes ?? string.Empty;
        return account.Status switch
        {
            FreeTrialStatuses.Granted => null,
            FreeTrialStatuses.PendingReview => FreeTrialDecision.Refuse(FreeTrialMessages.Create(FreeTrialMessages.UnderReview)),
            FreeTrialStatuses.Denied when reasons.Contains(FreeTrialReasons.SharedDevice, StringComparison.Ordinal)
                => FreeTrialDecision.Refuse(FreeTrialMessages.Create(FreeTrialMessages.SharedDevice)),
            FreeTrialStatuses.Denied when reasons.Contains(FreeTrialReasons.OverrideDeny, StringComparison.Ordinal)
                => FreeTrialDecision.Refuse(FreeTrialMessages.Create(FreeTrialMessages.Disabled)),
            FreeTrialStatuses.Denied or FreeTrialStatuses.Redeemed => FreeTrialDecision.Refuse(FreeTrialMessages.Create(FreeTrialMessages.Redeemed)),
            // Paid access now or before (or excluded by the saved policy): the trial is not offered and the account's own paid path decides.
            _ => FreeTrialDecision.NotApplicable,
        };
    }

    /// <summary>The wallet's gate at every start: its status, an administrator's disabling override, and (for the learner's own request) a confirmed device another account claimed.</summary>
    private async Task<FreeTrialDecision?> GateAsync(LearnerDbContext db, FreeTrialAccount account, FreeTrialSignals? signals, CancellationToken ct)
    {
        var gate = AccountGate(account);
        if (gate is not null) return gate;
        if (await OverrideActionAsync(db, account.UserId, null, ct) == FreeTrialOverride.Deny)
            return FreeTrialDecision.Refuse(FreeTrialMessages.Create(FreeTrialMessages.Disabled));
        if (signals is not null && await SharedDeviceBlocksAsync(db, account, signals, ct))
            return FreeTrialDecision.Refuse(FreeTrialMessages.Create(FreeTrialMessages.SharedDevice));
        return null;
    }

    private static ApiException BalanceRefusal(FreeTrialAccount account, int cost)
        // Never "exhausted" while usable credits remain: a smaller activity may still fit, or a hold may still be refunded.
        => account.Balance <= 0 && account.Reserved <= 0
            ? FreeTrialMessages.Create(FreeTrialMessages.Exhausted)
            : FreeTrialMessages.InsufficientFor(cost, account.Balance);

    private static async Task<ApiException> ActiveRefusalAsync(LearnerDbContext db, FreeTrialReservation blocking, CancellationToken ct)
        => FreeTrialMessages.Create(FreeTrialMessages.ActiveAttempt,
        [
            new ApiFieldError("activeSkill", "free_trial_active_skill", blocking.Skill),
            new ApiFieldError("activeUntil", "free_trial_active_until", blocking.ActiveUntil.UtcDateTime.ToString("O")),
            new ApiFieldError("resumeUrl", "free_trial_resume_url", await ResumeUrlAsync(db, blocking, ct) ?? "/free-practice"),
        ]);

    /// <summary>
    /// The page that reopens a held attempt, or null when the hold has no content. A Listening or Reading part practice reopens the attempt
    /// itself: the exam page cannot, and would leave the learner blocked until the time window ends.
    /// </summary>
    internal static async Task<string?> ResumeUrlAsync(LearnerDbContext db, FreeTrialReservation hold, CancellationToken ct)
    {
        if (hold.ContentId is null) return null;
        if (hold.Skill == FreePracticeSkills.Listening)
        {
            var attempt = await db.ListeningAttempts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == hold.AttemptKey && a.Status == ListeningAttemptStatus.InProgress, ct);
            if (attempt is not null) return ListeningLearnerService.RelationalAttemptRoute(attempt);
        }
        else if (hold.Skill == FreePracticeSkills.Reading)
        {
            // A Reading hold is not keyed by the attempt id: it is the attempt opened on this paper since the credits were reserved.
            var since = hold.CreatedAt.AddMinutes(-2);
            var open = (await db.ReadingAttempts.AsNoTracking()
                    .Where(a => a.UserId == hold.UserId && a.PaperId == hold.ContentId && a.Status == ReadingAttemptStatus.InProgress)
                    .Select(a => new { a.Id, a.StartedAt })
                    .ToListAsync(ct))
                .Where(a => a.StartedAt >= since)
                .OrderByDescending(a => a.StartedAt)
                .FirstOrDefault();
            if (open is not null)
                return $"/reading/paper/{Uri.EscapeDataString(hold.ContentId)}?attemptId={Uri.EscapeDataString(open.Id)}";
        }

        return FreeTrialMode.LearnerUrl(hold.Skill, hold.ContentId, hold.Mode, hold.AttemptKey);
    }

    private async Task<ApiException?> VpnRefusalAsync(LearnerDbContext db, string userId, bool recordEvent, CancellationToken ct)
    {
        if (!Tunables.FreeTrialVpnRestriction.Value) return null;
        var ip = httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
        if (string.IsNullOrWhiteSpace(ip)) return null;
        var outcome = await ipIntelligence.CheckAsync(ip, ct);
        if (!outcome.Verified)
        {
            // Owner brief 10 Dec 2026: when the check cannot run (no key, time-out, quota used up, invalid answer) a free claim or start
            // is deferred, never granted unchecked and never refused for good: credits stay untouched and the learner can retry.
            if (!Tunables.FreeTrialVpnFailClosed.Value) return null;
            if (recordEvent) AddEvent(db, userId, "vpn_check_unavailable", outcome.FailureCode, null, null, clock.GetUtcNow());
            return FreeTrialMessages.Create(FreeTrialMessages.VpnCheckUnavailable);
        }
        var intel = outcome.Intel;
        if (intel is null || !intel.IsAnonymizer) return null;
        if (recordEvent) AddEvent(db, userId, "vpn_detected", intel.Provider, HashIdentifier(ip), null, clock.GetUtcNow());
        return FreeTrialMessages.Create(FreeTrialMessages.VpnDetected);
    }

    // ── Open attempts ────────────────────────────────────────────────────────────────────────────────────────

    private static Task<List<FreeTrialReservation>> OpenReservationsAsync(LearnerDbContext db, string userId, CancellationToken ct)
        => db.FreeTrialReservations.AsNoTracking()
            .Where(r => r.UserId == userId && r.Status == FreeTrialReservationStatuses.Reserved)
            .ToListAsync(ct);

    /// <summary>The open attempt that still blocks a new one (read-only: a finished Listening or Reading test never blocks, even before it is settled).</summary>
    private static async Task<FreeTrialReservation?> FirstBlockingAsync(
        LearnerDbContext db, IEnumerable<FreeTrialReservation> open, string? exceptKey, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var hold in open.Where(r => r.AttemptKey != exceptKey && r.ActiveUntil > now).OrderBy(r => r.CreatedAt))
        {
            if (!await IsObjectiveDoneAsync(db, hold, now, ct) && !await IsSpeakingOverAsync(db, hold, ct)) return hold;
        }
        return null;
    }

    /// <summary>A role-play that ended without being handed in has nothing left to resume, so it stops blocking. The hold itself is unchanged.</summary>
    private static async Task<bool> IsSpeakingOverAsync(LearnerDbContext db, FreeTrialReservation hold, CancellationToken ct)
    {
        if (hold.Skill != FreePracticeSkills.Speaking || FreeTrialMode.SpeakingSessionIdOf(hold.AttemptKey) is not { } sessionId) return false;
        return await db.SpeakingSessions.AsNoTracking()
            .AnyAsync(s => s.Id == sessionId && s.State == SpeakingSessionState.Finished && s.SubmittedAt == null, ct);
    }

    /// <summary>
    /// True when a Listening or Reading test held by the trial is over: submitted, expired or abandoned, or past its time limit. The test was
    /// delivered when it opened, so it is settled (never refunded) once over. Writing and Speaking are settled by their result being delivered.
    /// </summary>
    internal static async Task<bool> IsObjectiveDoneAsync(LearnerDbContext db, FreeTrialReservation hold, DateTimeOffset now, CancellationToken ct)
    {
        if (hold.Skill is not (FreePracticeSkills.Listening or FreePracticeSkills.Reading)) return false;
        if (hold.ActiveUntil <= now) return true;

        if (hold.Skill == FreePracticeSkills.Listening)
        {
            var relational = await db.ListeningAttempts.AsNoTracking()
                .Where(a => a.Id == hold.AttemptKey).Select(a => (ListeningAttemptStatus?)a.Status).FirstOrDefaultAsync(ct);
            if (relational is not null) return relational != ListeningAttemptStatus.InProgress;
            var legacy = await db.Attempts.AsNoTracking()
                .Where(a => a.Id == hold.AttemptKey).Select(a => (AttemptState?)a.State).FirstOrDefaultAsync(ct);
            return legacy is not null and not (AttemptState.InProgress or AttemptState.Paused or AttemptState.NotStarted);
        }

        if (hold.ContentId is null) return false;
        var since = hold.CreatedAt.AddMinutes(-2);
        var attempts = await db.ReadingAttempts.AsNoTracking()
            .Where(a => a.UserId == hold.UserId && a.PaperId == hold.ContentId)
            .Select(a => new { a.StartedAt, a.Status })
            .ToListAsync(ct);
        var mine = attempts.Where(a => a.StartedAt >= since).ToList();
        return mine.Count > 0 && mine.All(a => a.Status != ReadingAttemptStatus.InProgress);
    }

    // ── Funding reads ────────────────────────────────────────────────────────────────────────────────────────

    public async Task<bool> IsFundedAsync(string attemptKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(attemptKey)) return false;
        var key = Fit(attemptKey.Trim(), 200);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            return await db.FreeTrialReservations.AsNoTracking().AnyAsync(r => r.AttemptKey == key
                && (r.Status == FreeTrialReservationStatuses.Reserved || r.Status == FreeTrialReservationStatuses.Settled), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Free trial funding could not be read for attempt {AttemptKey}.", key);
            return false;
        }
    }

    public async Task<bool> HasFundedAttemptOnContentAsync(string userId, string contentId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(contentId)) return false;
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var now = clock.GetUtcNow();
            var holds = await db.FreeTrialReservations.AsNoTracking()
                .Where(r => r.UserId == userId && r.ContentId == contentId
                    && (r.Status == FreeTrialReservationStatuses.Reserved || r.Status == FreeTrialReservationStatuses.Settled))
                .OrderByDescending(r => r.CreatedAt)
                .Take(5)
                .ToListAsync(ct);
            // The attempt keeps its paper open while it runs (and its review afterwards is a paid-or-free read of a finished attempt).
            return holds.Any(r => r.Status == FreeTrialReservationStatuses.Reserved || r.CreatedAt >= now.AddDays(-2));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Free trial content funding could not be read for {UserId}.", userId);
            return false;
        }
    }

    // ── Settlement and refunds ───────────────────────────────────────────────────────────────────────────────

    public Task SettleAsync(string attemptKey, string reason, CancellationToken ct) => CloseAsync(attemptKey, reason, refund: false, ct);

    public Task RefundAsync(string attemptKey, string reason, CancellationToken ct) => CloseAsync(attemptKey, reason, refund: true, ct);

    /// <summary>Attempt-creation failures: nothing was delivered, so they are always refunded and never count towards the refund limit.</summary>
    private static bool IsCreationFailure(string reason)
        => reason is "attempt_create_failed" or "session_start_failed" or "exam_start_failed";

    private async Task CloseAsync(string attemptKey, string reason, bool refund, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(attemptKey)) return;
        var key = Fit(attemptKey.Trim(), 200);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var owner = await db.FreeTrialReservations.AsNoTracking()
                .Where(r => r.AttemptKey == key && r.Status == FreeTrialReservationStatuses.Reserved)
                .Select(r => r.UserId)
                .FirstOrDefaultAsync(ct);
            if (owner is null) return;

            await using var transaction = await BeginLockedAsync(db, owner, ct);
            var hold = await db.FreeTrialReservations.FirstOrDefaultAsync(r => r.AttemptKey == key, ct);
            var account = await db.FreeTrialAccounts.FirstOrDefaultAsync(a => a.UserId == owner, ct);
            if (hold is null || account is null || hold.Status != FreeTrialReservationStatuses.Reserved) return;

            var now = clock.GetUtcNow();
            var creationFailure = IsCreationFailure(reason);
            var abandoned = !creationFailure && now >= hold.CreatedAt.AddHours(Tunables.FreeTrialSettleAbandonedHours.Value);
            var overLimit = !creationFailure && account.RefundCount >= Tunables.FreeTrialRetryLimit.Value;
            if (refund && !abandoned && !overLimit && !await IsLearnerAbandonmentAsync(db, hold, ct))
            {
                ApplyRefund(db, account, hold, now, reason, countTowardsLimit: !creationFailure);
            }
            else
            {
                ApplySettle(db, account, hold, now, refund ? $"{reason}:not_refunded" : reason);
            }

            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Settlement runs beside grading and failure paths: it must never replace their outcome. Logged for an admin correction.
            logger.LogError(ex, "Free trial {Action} failed for attempt {AttemptKey} ({Reason}).", refund ? "refund" : "settlement", key, reason);
        }
    }

    /// <summary>
    /// A Speaking card the learner walked away from is released by the Speaking sweep exactly like one whose grading failed. Abandonment is
    /// not refunded (specification, "Backend"): a card that was never finished and was not ended by the platform is settled instead.
    /// </summary>
    private static async Task<bool> IsLearnerAbandonmentAsync(LearnerDbContext db, FreeTrialReservation hold, CancellationToken ct)
    {
        if (hold.Skill != FreePracticeSkills.Speaking || !hold.AttemptKey.StartsWith("practice:", StringComparison.Ordinal)) return false;
        var sessionId = hold.AttemptKey["practice:".Length..];
        var session = await db.SpeakingSessions.AsNoTracking()
            .Where(s => s.Id == sessionId).Select(s => new { s.State, s.SubmittedAt }).FirstOrDefaultAsync(ct);
        // Still in prep/active, expired by its own timer, or over but never handed in: the learner did not finish it.
        return session is not null && (session.State is SpeakingSessionState.Prep or SpeakingSessionState.Active or SpeakingSessionState.WarmUp
            or SpeakingSessionState.Expired || (session.State == SpeakingSessionState.Finished && session.SubmittedAt == null));
    }

    /// <summary>
    /// True when a submitted letter under this hold is still not graded because the platform failed to deliver (queued, grading, or failed for a platform
    /// reason). A letter the learner made invalid (too long) or one held for a person is not a platform fault and is settled as before.
    /// </summary>
    private static async Task<bool> IsWritingPlatformFailureAsync(LearnerDbContext db, FreeTrialReservation hold, CancellationToken ct)
    {
        var letter = await db.WritingSubmissions.AsNoTracking()
            .Where(s => s.CreditReference == hold.AttemptKey)
            .OrderByDescending(s => s.CreatedAt)
            .Select(s => new { s.Status, s.FailureCode })
            .FirstOrDefaultAsync(ct);
        if (letter is null || letter.Status == WritingSubmissionStatuses.Graded) return false;
        return letter.FailureCode is not (OetLearner.Api.Services.Writing.WritingGradeFailureCodes.LetterInvalid
            or OetLearner.Api.Services.Writing.WritingGradeFailureCodes.ManualReview);
    }

    private void ApplySettle(LearnerDbContext db, FreeTrialAccount account, FreeTrialReservation hold, DateTimeOffset now, string reason)
    {
        hold.Status = FreeTrialReservationStatuses.Settled;
        hold.SettledAt = now;
        hold.OutcomeReason = Fit(reason, 200);
        account.Reserved = Math.Max(0, account.Reserved - hold.Units);
        account.Spent += hold.Units;
        account.UpdatedAt = now;
        AddLedger(db, account, FreeTrialLedgerKinds.Settlement, hold.Units, hold, $"settle:{hold.Id}:{hold.CreatedAt.ToUnixTimeMilliseconds()}", reason, null, now);
    }

    private void ApplyRefund(LearnerDbContext db, FreeTrialAccount account, FreeTrialReservation hold, DateTimeOffset now, string reason, bool countTowardsLimit)
    {
        hold.Status = FreeTrialReservationStatuses.Refunded;
        hold.RefundedAt = now;
        hold.OutcomeReason = Fit(reason, 200);
        account.Reserved = Math.Max(0, account.Reserved - hold.Units);
        account.Balance += hold.Units;
        if (countTowardsLimit) account.RefundCount++;
        account.UpdatedAt = now;
        AddLedger(db, account, FreeTrialLedgerKinds.Refund, hold.Units, hold, $"refund:{hold.Id}:{hold.CreatedAt.ToUnixTimeMilliseconds()}", reason, null, now);
    }

    internal static void AddLedger(
        LearnerDbContext db, FreeTrialAccount account, string kind, int units, FreeTrialReservation? hold,
        string idempotencyKey, string? reason, FreePracticeActor? actor, DateTimeOffset now)
        => db.FreeTrialLedgerEntries.Add(new FreeTrialLedgerEntry
        {
            Id = NewId("ftx"),
            UserId = account.UserId,
            Kind = kind,
            Units = units,
            BalanceAfter = account.Balance,
            ReservationId = hold?.Id,
            AttemptKey = hold?.AttemptKey,
            Skill = hold?.Skill,
            ContentId = hold?.ContentId,
            IdempotencyKey = Fit(idempotencyKey, 240),
            Reason = reason is null ? null : Fit(reason, 200),
            ActorId = actor is null ? null : Fit(actor.Id, 64),
            ActorName = actor is null ? null : Fit(actor.Name ?? "Admin", 128),
            CreatedAt = now,
        });

    internal static void AddEvent(LearnerDbContext db, string? userId, string kind, string? detail, string? ipHash, string? deviceHash, DateTimeOffset now)
        => db.FreeTrialEvents.Add(new FreeTrialEvent
        {
            Id = NewId("fte"),
            UserId = userId,
            Kind = Fit(kind, 40),
            Detail = detail is null ? null : Fit(detail, 400),
            IpHash = ipHash,
            DeviceHash = deviceHash,
            CreatedAt = now,
        });

    // ── Sweep ────────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<int> SweepAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = clock.GetUtcNow();
        var changed = 0;

        var abandonCutoff = now.AddHours(-Tunables.FreeTrialSettleAbandonedHours.Value);
        var candidates = await db.FreeTrialReservations.AsNoTracking()
            .Where(r => r.Status == FreeTrialReservationStatuses.Reserved)
            .OrderBy(r => r.CreatedAt)
            .Take(500)
            .ToListAsync(ct);

        var gradingCutoff = now.AddHours(-Tunables.FreeTrialWritingGradingGraceHours.Value);
        foreach (var hold in candidates)
        {
            // Also clears what a skipped hold left tracked, so the next one never reads a stale wallet.
            db.ChangeTracker.Clear();
            var objective = hold.Skill is FreePracticeSkills.Listening or FreePracticeSkills.Reading;
            var due = objective ? await IsObjectiveDoneAsync(db, hold, now, ct) : hold.CreatedAt <= abandonCutoff;
            if (!due) continue;
            // A letter handed in shortly before the window ended is still being graded: refunding it now would give the result away free.
            if (hold.Skill == FreePracticeSkills.Writing && await db.WritingSubmissions.AsNoTracking().AnyAsync(
                    s => s.CreditReference == hold.AttemptKey && s.Status != WritingSubmissionStatuses.Graded && s.SubmittedAt > gradingCutoff, ct))
                continue;

            await using var transaction = await BeginLockedAsync(db, hold.UserId, ct);
            var row = await db.FreeTrialReservations.FirstOrDefaultAsync(r => r.Id == hold.Id, ct);
            var account = await db.FreeTrialAccounts.FirstOrDefaultAsync(a => a.UserId == hold.UserId, ct);
            if (row is null || account is null || row.Status != FreeTrialReservationStatuses.Reserved) continue;
            // A Writing letter the learner DID submit that the platform could not grade within the window (it keeps its credit hold and is retried
            // meanwhile) is a platform failure, not abandonment: the credits come back once (owner confirmation 10 Dec 2026, refund after verified faults).
            if (!objective && row.Skill == FreePracticeSkills.Writing && await IsWritingPlatformFailureAsync(db, row, ct))
            {
                ApplyRefund(db, account, row, now, "platform_failure_no_result", countTowardsLimit: false);
            }
            else
            {
                ApplySettle(db, account, row, now, objective ? (row.ActiveUntil <= now ? "time_elapsed" : "attempt_finished") : "abandoned_no_result");
            }
            await db.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            changed++;
        }

        db.ChangeTracker.Clear();

        // Real provider usage of finished Writing and Speaking attempts is added up after the late work (review, retries) has landed.
        changed += await FreeTrialLimits.ReconcileCostsAsync(db, now, ct);
        // Abnormal grant velocity and repeated refused claims (alert only; never stops a claim or changes a decision).
        changed += await FreeTrialLimits.RecordAnomalyAlertsAsync(db, now, ct);

        var retention = now.AddDays(-Tunables.FreeTrialEventRetentionDays.Value);
        if (db.Database.IsNpgsql())
        {
            changed += await db.FreeTrialEvents.Where(e => e.CreatedAt < retention).ExecuteDeleteAsync(ct);
            // A device association not seen for the retention period no longer counts (the wallet itself is untouched).
            var linkCutoff = now.AddDays(-Tunables.FreeTrialDeviceLinkRetentionDays.Value);
            changed += await db.FreeTrialDeviceLinks.Where(l => l.LastSeenAt < linkCutoff).ExecuteDeleteAsync(ct);
        }

        return changed;
    }
}
