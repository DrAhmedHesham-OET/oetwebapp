using System.Globalization;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>
/// The owner-managed eligibility policy of the one-time Free Practice Trial (owner handover of 8 Dec 2026, section 03): who may receive the one
/// welcome allocation. It replaces the former fixed exclusions (paid access, previous weekly use). It only ever READS paid, weekly and sample
/// records; it never changes paid access. It decides ordinary commercial and date eligibility only: the verified-email, VPN, device and
/// one-time-grant protections, and an explicit account denial, sit around it and cannot be bypassed by any value here.
/// </summary>
public sealed record FreeTrialPolicy
{
    public const string Allow = "allow";
    public const string Exclude = "exclude";

    /// <summary>A learner holding a LIVE paid package: <c>allow</c> or <c>exclude</c>.</summary>
    public string PaidActive { get; init; } = Exclude;

    /// <summary>A learner whose paid access has ENDED (expired, cancelled, refunded, lapsed): <c>allow</c> or <c>exclude</c>.</summary>
    public string PaidPast { get; init; } = Exclude;

    /// <summary>Which products count as paid access: <c>all</c> (every paid course, bundle, package and add-on) or <c>selected</c> (only <see cref="PaidProductCodes"/>).</summary>
    public string PaidProducts { get; init; } = "all";

    public List<string> PaidProductCodes { get; init; } = [];

    /// <summary>Products that never count as paid access (for example Nursing Full), whatever the setting above.</summary>
    public List<string> PaidExceptionCodes { get; init; } = [];

    /// <summary>A learner who spent weekly free-practice credits (the historic weekly ledger).</summary>
    public string WeeklyUsed { get; init; } = Exclude;

    /// <summary>A learner who was enrolled in the weekly campaign but never used a credit.</summary>
    public string WeeklyNeverUsed { get; init; } = Allow;

    /// <summary>A learner who only used an old public free sample (a sample is not proof of free-credit use). Sample access itself is never changed.</summary>
    public string SampleUsers { get; init; } = Allow;

    /// <summary><c>all</c>, <c>from</c> (registered at or after <see cref="RegistrationFrom"/>), <c>before</c> (before <see cref="RegistrationTo"/>), <c>range</c> (between the two) or <c>last_days</c> (within the last N days).</summary>
    public string RegistrationMode { get; init; } = "all";

    /// <summary>A local date-time in <see cref="TimeZone"/> (for example <c>2026-12-01T09:00</c>), or an ISO instant with an offset or Z.</summary>
    public string? RegistrationFrom { get; init; }

    public string? RegistrationTo { get; init; }

    public int RegistrationLastDays { get; init; } = 14;

    /// <summary>True: an account registered exactly at a boundary is inside. False: it is outside.</summary>
    public bool InclusiveBoundary { get; init; } = true;

    /// <summary>The IANA zone the dates above are written in (default UTC). Shown next to every boundary.</summary>
    public string TimeZone { get; init; } = "UTC";

    /// <summary>Accounts registered before <see cref="NewAccountsFrom"/> (or before the trial was activated) may receive the trial.</summary>
    public bool AllowExisting { get; init; } = true;

    /// <summary>Accounts registered at or after the new-accounts boundary may receive the trial (after verification).</summary>
    public bool AllowNew { get; init; } = true;

    /// <summary>The boundary between existing and new accounts. Blank: the moment the trial was last activated (nobody is "new" until it was).</summary>
    public string? NewAccountsFrom { get; init; }
}

/// <summary>A learner's facts the policy judges. Built from real account, entitlement and usage records, never from a cached count.</summary>
public sealed record FreeTrialFacts(
    string UserId,
    DateTimeOffset RegisteredAt,
    string Email,
    IReadOnlyCollection<string> ActivePaidCodes,
    IReadOnlyCollection<string> PastPaidCodes,
    bool UnattributedPayment,
    bool WeeklyUsed,
    bool WeeklyEnrolled,
    bool SampleUser);

public sealed record FreeTrialEligibility(bool Eligible, IReadOnlyList<string> Reasons);

/// <summary>The reason codes the policy and the protections write (shown to the admin, never to a candidate).</summary>
public static class FreeTrialReasons
{
    public const string PaidActive = "paid_active";
    public const string PaidPast = "paid_past";
    public const string WeeklyUsed = "weekly_used";
    public const string WeeklyNeverUsed = "weekly_never_used";
    public const string SampleUser = "sample_user";
    public const string RegistrationWindow = "registration_window";
    public const string ExistingAccountsOff = "existing_accounts_off";
    public const string NewAccountsOff = "new_accounts_off";
    public const string OverrideDeny = "override_deny";
    public const string OverrideAllow = "override_allow";
    public const string SharedDevice = "shared_device";
    public const string SameMailbox = "same_mailbox";
    public const string LinkedAccount = "linked_account";

    public static readonly IReadOnlyDictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [PaidActive] = "Holds a live paid package",
        [PaidPast] = "Had paid access that has ended",
        [WeeklyUsed] = "Used weekly free practice credits",
        [WeeklyNeverUsed] = "Enrolled in weekly free practice but never used it",
        [SampleUser] = "Used an old public free sample",
        [RegistrationWindow] = "Registered outside the allowed dates",
        [ExistingAccountsOff] = "Existing accounts are switched off",
        [NewAccountsOff] = "New accounts are switched off",
        [OverrideDeny] = "Denied by an individual override",
        [OverrideAllow] = "Allowed by an individual override",
        [SharedDevice] = "Same confirmed device as another trial account",
        [SameMailbox] = "Same mailbox as another account",
        [LinkedAccount] = "Linked by an administrator to an account that already had free practice or paid access",
    };

    /// <summary>The stored status for an account the policy excluded: weekly use reads as "redeemed", every other commercial or date reason as "not offered".</summary>
    public static string StatusFor(IEnumerable<string> reasons)
        => reasons.Contains(WeeklyUsed, StringComparer.Ordinal) ? FreeTrialStatuses.Redeemed : FreeTrialStatuses.NotOffered;
}

public static class FreeTrialPolicyRules
{
    public const int MaxProductCodes = 300;

    private static readonly string[] AllowExclude = [FreeTrialPolicy.Allow, FreeTrialPolicy.Exclude];
    private static readonly string[] RegistrationModes = ["all", "from", "before", "range", "last_days"];
    private static readonly Regex OffsetSuffix = new(@"T\d{2}:\d{2}(:\d{2}(\.\d+)?)?(Z|[+-]\d{2}:?\d{2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>The zone for the policy's dates: the server's zone for an IANA id, UTC for an unknown one.</summary>
    public static TimeZoneInfo Zone(FreeTrialPolicy policy) => FreePracticeZones.Find(policy.TimeZone);

    /// <summary>
    /// Reads a policy date. A value with an offset or Z is that exact instant; anything else is a local date-time in <paramref name="zone"/>
    /// (a time that does not exist because of a clock change moves forward one hour). Null when blank or unreadable.
    /// </summary>
    public static DateTimeOffset? ParseInstant(string? raw, TimeZoneInfo zone)
    {
        var text = raw?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (OffsetSuffix.IsMatch(text))
        {
            return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exact) ? exact.ToUniversalTime() : null;
        }

        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)) return null;
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        try
        {
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
        }
        catch (ArgumentException)
        {
            return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local.AddHours(1), zone), TimeSpan.Zero);
        }
    }

    /// <summary>The registration window as exact instants (null = open on that side), judged at <paramref name="now"/>.</summary>
    public static (DateTimeOffset? From, DateTimeOffset? To) RegistrationWindow(FreeTrialPolicy policy, DateTimeOffset now)
    {
        var zone = Zone(policy);
        return policy.RegistrationMode switch
        {
            "from" => (ParseInstant(policy.RegistrationFrom, zone), null),
            "before" => (null, ParseInstant(policy.RegistrationTo, zone)),
            "range" => (ParseInstant(policy.RegistrationFrom, zone), ParseInstant(policy.RegistrationTo, zone)),
            "last_days" => (now.AddDays(-Math.Clamp(policy.RegistrationLastDays, 1, 3650)), null),
            _ => (null, null),
        };
    }

    public static bool InRegistrationWindow(FreeTrialPolicy policy, DateTimeOffset registeredAt, DateTimeOffset now)
    {
        var (start, end) = RegistrationWindow(policy, now);
        if (start is { } s && (policy.InclusiveBoundary ? registeredAt < s : registeredAt <= s)) return false;
        if (end is { } e && (policy.InclusiveBoundary ? registeredAt > e : registeredAt >= e)) return false;
        return true;
    }

    /// <summary>The existing/new boundary: the policy's own date, else the moment the trial was last activated, else none (every account is "existing").</summary>
    public static DateTimeOffset? NewAccountsBoundary(FreeTrialPolicy policy, DateTimeOffset? activatedAt)
        => ParseInstant(policy.NewAccountsFrom, Zone(policy)) ?? activatedAt;

    /// <summary>Whether a product code counts as paid access under the policy.</summary>
    public static bool Counts(FreeTrialPolicy policy, string code)
    {
        if (policy.PaidExceptionCodes.Contains(code, StringComparer.OrdinalIgnoreCase)) return false;
        return string.Equals(policy.PaidProducts, "all", StringComparison.Ordinal)
               || policy.PaidProductCodes.Contains(code, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Judges one learner. Pure: the same policy and facts always give the same answer, so the admin preview and the real grant agree.</summary>
    public static FreeTrialEligibility Evaluate(FreeTrialPolicy policy, FreeTrialFacts facts, DateTimeOffset now, DateTimeOffset? newAccountsBoundary)
    {
        var reasons = new List<string>();

        var activeCounted = facts.ActivePaidCodes.Any(c => Counts(policy, c));
        var pastCounted = facts.PastPaidCodes.Any(c => Counts(policy, c))
                          || (facts.UnattributedPayment && string.Equals(policy.PaidProducts, "all", StringComparison.Ordinal));
        if (activeCounted && policy.PaidActive == FreeTrialPolicy.Exclude) reasons.Add(FreeTrialReasons.PaidActive);
        if (pastCounted && policy.PaidPast == FreeTrialPolicy.Exclude) reasons.Add(FreeTrialReasons.PaidPast);

        if (facts.WeeklyUsed && policy.WeeklyUsed == FreeTrialPolicy.Exclude) reasons.Add(FreeTrialReasons.WeeklyUsed);
        else if (facts.WeeklyEnrolled && !facts.WeeklyUsed && policy.WeeklyNeverUsed == FreeTrialPolicy.Exclude) reasons.Add(FreeTrialReasons.WeeklyNeverUsed);
        if (facts.SampleUser && policy.SampleUsers == FreeTrialPolicy.Exclude) reasons.Add(FreeTrialReasons.SampleUser);

        if (!InRegistrationWindow(policy, facts.RegisteredAt, now)) reasons.Add(FreeTrialReasons.RegistrationWindow);

        var isNew = newAccountsBoundary is { } boundary && facts.RegisteredAt >= boundary;
        if (isNew && !policy.AllowNew) reasons.Add(FreeTrialReasons.NewAccountsOff);
        if (!isNew && !policy.AllowExisting) reasons.Add(FreeTrialReasons.ExistingAccountsOff);

        return new FreeTrialEligibility(reasons.Count == 0, reasons);
    }

    /// <summary>Trims, validates and returns a clean copy. Throws a plain-language <see cref="ApiException"/> for anything the engine cannot judge.</summary>
    public static FreeTrialPolicy Normalize(FreeTrialPolicy policy)
    {
        static string Choice(string? value, string[] allowed, string field)
        {
            var v = (value ?? string.Empty).Trim().ToLowerInvariant();
            return allowed.Contains(v, StringComparer.Ordinal)
                ? v
                : throw ApiException.Validation("free_trial_policy_invalid", $"{field}: choose one of {string.Join(", ", allowed)}.");
        }

        static List<string> Codes(IEnumerable<string>? values, string field)
        {
            var list = (values ?? []).Select(v => (v ?? string.Empty).Trim().ToLowerInvariant()).Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (list.Count > MaxProductCodes) throw ApiException.Validation("free_trial_policy_invalid", $"{field}: at most {MaxProductCodes} products.");
            if (list.Any(v => v.Length > 64)) throw ApiException.Validation("free_trial_policy_invalid", $"{field}: a product code is at most 64 characters.");
            return list;
        }

        var zoneId = LearnerTimeZone.Canonical(policy.TimeZone);
        if (zoneId is null) throw ApiException.Validation("free_trial_policy_invalid", "Time zone: enter an IANA time zone such as UTC or Africa/Cairo.");

        var clean = policy with
        {
            PaidActive = Choice(policy.PaidActive, AllowExclude, "Live paid access"),
            PaidPast = Choice(policy.PaidPast, AllowExclude, "Past paid access"),
            PaidProducts = Choice(policy.PaidProducts, ["all", "selected"], "Paid products"),
            PaidProductCodes = Codes(policy.PaidProductCodes, "Selected paid products"),
            PaidExceptionCodes = Codes(policy.PaidExceptionCodes, "Product exceptions"),
            WeeklyUsed = Choice(policy.WeeklyUsed, AllowExclude, "Weekly free practice users"),
            WeeklyNeverUsed = Choice(policy.WeeklyNeverUsed, AllowExclude, "Weekly enrolled, never used"),
            SampleUsers = Choice(policy.SampleUsers, AllowExclude, "Old free sample users"),
            RegistrationMode = Choice(policy.RegistrationMode, RegistrationModes, "Registration dates"),
            RegistrationFrom = string.IsNullOrWhiteSpace(policy.RegistrationFrom) ? null : policy.RegistrationFrom.Trim(),
            RegistrationTo = string.IsNullOrWhiteSpace(policy.RegistrationTo) ? null : policy.RegistrationTo.Trim(),
            RegistrationLastDays = policy.RegistrationLastDays,
            TimeZone = zoneId,
            NewAccountsFrom = string.IsNullOrWhiteSpace(policy.NewAccountsFrom) ? null : policy.NewAccountsFrom.Trim(),
        };

        var zone = Zone(clean);
        if (clean.PaidProducts == "selected" && clean.PaidProductCodes.Count == 0)
        {
            // Allowed (it simply means no product excludes anyone), but never silently: the admin page warns and the preview shows the count.
        }

        switch (clean.RegistrationMode)
        {
            case "from":
                if (ParseInstant(clean.RegistrationFrom, zone) is null) throw ApiException.Validation("free_trial_policy_invalid", "Registration dates: enter the date and time accounts must have registered from.");
                break;
            case "before":
                if (ParseInstant(clean.RegistrationTo, zone) is null) throw ApiException.Validation("free_trial_policy_invalid", "Registration dates: enter the cutoff date and time.");
                break;
            case "range":
                var rangeStart = ParseInstant(clean.RegistrationFrom, zone);
                var rangeEnd = ParseInstant(clean.RegistrationTo, zone);
                if (rangeStart is null || rangeEnd is null) throw ApiException.Validation("free_trial_policy_invalid", "Registration dates: enter both the start and the end of the range.");
                if (rangeStart >= rangeEnd) throw ApiException.Validation("free_trial_policy_invalid", "Registration dates: the range must end after it starts.");
                break;
            case "last_days":
                if (clean.RegistrationLastDays is < 1 or > 3650) throw ApiException.Validation("free_trial_policy_invalid", "Registration dates: the number of days is between 1 and 3650.");
                break;
        }

        if (!string.IsNullOrWhiteSpace(clean.NewAccountsFrom) && ParseInstant(clean.NewAccountsFrom, zone) is null)
            throw ApiException.Validation("free_trial_policy_invalid", "New accounts: enter a valid date and time, or leave it blank to use the activation time.");
        if (!clean.AllowExisting && !clean.AllowNew)
            throw ApiException.Validation("free_trial_policy_invalid", "Existing and new accounts cannot both be switched off: use the master switch to stop the trial.");

        return clean;
    }

    /// <summary>Plain-language lines describing what the policy does, shown beside the preview so the owner reads the rule before saving it.</summary>
    public static IReadOnlyList<string> Describe(FreeTrialPolicy policy, DateTimeOffset now, DateTimeOffset? newAccountsBoundary)
    {
        var lines = new List<string>();
        var scope = policy.PaidProducts == "all"
            ? "any paid course, bundle, package or add-on"
            : policy.PaidProductCodes.Count == 0 ? "no product (none is selected)" : $"{policy.PaidProductCodes.Count} selected product(s)";
        lines.Add(policy.PaidActive == FreeTrialPolicy.Exclude ? $"Excluded: a learner who holds a live {scope}." : $"Allowed: a learner who holds a live {scope}.");
        lines.Add(policy.PaidPast == FreeTrialPolicy.Exclude ? $"Excluded: a learner whose {scope} has ended." : $"Allowed: a learner whose {scope} has ended.");
        if (policy.PaidExceptionCodes.Count > 0) lines.Add($"Exception: {string.Join(", ", policy.PaidExceptionCodes)} never counts as paid access.");
        lines.Add(policy.WeeklyUsed == FreeTrialPolicy.Exclude ? "Excluded: a learner who used weekly free practice credits." : "Allowed: a learner who used weekly free practice credits (they get one new allocation; old and new balances are never combined).");
        lines.Add(policy.WeeklyNeverUsed == FreeTrialPolicy.Exclude ? "Excluded: a learner enrolled in weekly free practice who never used it." : "Allowed: a learner enrolled in weekly free practice who never used it.");
        lines.Add(policy.SampleUsers == FreeTrialPolicy.Exclude ? "Excluded: a learner who only used an old public free sample." : "Allowed: a learner who only used an old public free sample (a sample is not free-credit use; sample access is never changed).");

        var (windowStart, windowEnd) = RegistrationWindow(policy, now);
        var inclusive = policy.InclusiveBoundary ? "inclusive" : "exclusive";
        lines.Add(policy.RegistrationMode switch
        {
            "from" => $"Registered from {Format(windowStart, policy)} ({inclusive}).",
            "before" => $"Registered before {Format(windowEnd, policy)} ({inclusive}).",
            "range" => $"Registered between {Format(windowStart, policy)} and {Format(windowEnd, policy)} ({inclusive}).",
            "last_days" => $"Registered in the last {policy.RegistrationLastDays} days (from {Format(windowStart, policy)}, {inclusive}).",
            _ => "Registered on any date.",
        });
        lines.Add(newAccountsBoundary is { } b
            ? $"New accounts are those registered from {Format(b, policy)}: {(policy.AllowNew ? "eligible" : "not eligible")}. Existing accounts: {(policy.AllowExisting ? "eligible" : "not eligible")}."
            : $"The trial has not been activated yet, so every account counts as existing: {(policy.AllowExisting ? "eligible" : "not eligible")}.");
        return lines;
    }

    private static string Format(DateTimeOffset? instant, FreeTrialPolicy policy)
    {
        if (instant is null) return "(not set)";
        var zone = Zone(policy);
        var local = TimeZoneInfo.ConvertTime(instant.Value, zone);
        return $"{local.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)} {policy.TimeZone} ({instant.Value.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} UTC)";
    }
}

/// <summary>The two launch configurations the owner may choose between (and a no-restriction one). Presets only fill the form: the owner edits and saves.</summary>
public static class FreeTrialPolicyPresets
{
    public const string Strict = "strict";
    public const string Proposal = "proposal";
    public const string Open = "open";

    /// <summary>
    /// <c>strict</c>: the earlier direct owner instruction - exclude anyone with current or past paid access or previous free-credit use.
    /// <c>proposal</c>: the later review's proposal - exclude holders of the selected packages (the four are chosen in the product picker), keep
    /// Nursing Full as an exception, allow weekly users. <c>open</c>: no commercial restriction at all.
    /// </summary>
    public static FreeTrialPolicy Build(string preset, IEnumerable<string>? nursingFullCodes = null) => preset switch
    {
        Proposal => new FreeTrialPolicy
        {
            PaidActive = FreeTrialPolicy.Exclude,
            PaidPast = FreeTrialPolicy.Allow,
            PaidProducts = "selected",
            PaidProductCodes = [],
            PaidExceptionCodes = (nursingFullCodes ?? []).Select(c => c.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList(),
            WeeklyUsed = FreeTrialPolicy.Allow,
            WeeklyNeverUsed = FreeTrialPolicy.Allow,
        },
        Open => new FreeTrialPolicy
        {
            PaidActive = FreeTrialPolicy.Allow,
            PaidPast = FreeTrialPolicy.Allow,
            WeeklyUsed = FreeTrialPolicy.Allow,
            WeeklyNeverUsed = FreeTrialPolicy.Allow,
        },
        _ => new FreeTrialPolicy(),
    };

    public static readonly IReadOnlyList<(string Key, string Label, string Description)> All =
    [
        (Strict, "Strict: no paid access, no previous free use",
            "The earlier direct owner instruction. Excludes anyone with current or past paid access or who used weekly free practice credits. Everyone else, new or existing, receives the one welcome allocation."),
        (Proposal, "Proposal: selected packages, Nursing Full exception, weekly users allowed",
            "The later review's proposal. Excludes learners with a LIVE selected package (choose the four packages in the picker below), keeps Nursing Full as a product exception, and lets weekly users receive one new allocation. The four packages are not named in the repository, so none is pre-selected."),
        (Open, "Open: no commercial restriction",
            "Paid access and weekly use never exclude anyone. Use the registration dates, the existing/new switches and the individual overrides to target the audience."),
    ];
}
