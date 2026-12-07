using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>
/// One policy version as plain data: the allowance of a window, its length and what each activity costs from the promotional pool.
/// Version 1 is the launch rule (8 attempts, one unit each); version 2 is the owner's 11 Nov 2026 weighted rule. From 5 Dec 2026 a
/// policy also says how long its window is by <see cref="Period"/> (a day, a week or a calendar month from the learner's own first use)
/// and which <see cref="Cohort"/> it is for.
/// </summary>
internal sealed record FreePracticePolicy(
    int Version,
    int Allowance,
    TimeSpan Span,
    int CostListening,
    int CostReading,
    int CostWriting,
    int CostSpeakingCard,
    int CostSpeakingExam,
    string Period = FreePracticePeriod.Hours,
    string Cohort = FreePracticeCohort.Both,
    bool Retired = false)
{
    /// <summary>
    /// When a window that started at <paramref name="start"/> ends. A day, week or month ends exactly one calendar day, seven calendar days or
    /// one calendar month later on the learner's own clock (<paramref name="zone"/>; UTC when none), so a Tuesday start ends the following
    /// Tuesday and 12 Oct ends 12 Nov. The fixed-length (<c>hours</c>) rule ends one <see cref="Span"/> later.
    /// </summary>
    internal DateTimeOffset EndOf(DateTimeOffset start, TimeZoneInfo? zone = null)
        => FreePracticeRules.WindowEnd(start, Period, Span, zone);

    /// <summary>
    /// When free practice returns for an account that has just used the allowance up: always the end of the window that started at
    /// <paramref name="windowStart"/>, whatever the period. A window starts at the learner's own first use and nothing after it moves that
    /// start - not a later debit and not a refused attempt - so a week that began at 00:25 returns at 00:25 seven days later even when the
    /// last unit was spent at 00:29. (The earlier fixed-length rule started its cooldown at the debit that used the allowance up, which
    /// pushed the return time by however long the learner took to spend the window; the owner's rule of 7 Dec 2026 is that the window
    /// starts at first use and is never pushed, and that one rule now holds for every period.)
    /// </summary>
    internal DateTimeOffset ReturnAfterUse(DateTimeOffset windowStart, TimeZoneInfo? zone = null)
        => EndOf(windowStart, zone);

    /// <summary>
    /// What the learner is told the window is (the wording of "today", "this week", "this month"): day, week or month; a fixed length of
    /// exactly 24 or 168 hours reads as a day or a week; any other length reads as <c>other</c> and gets neutral wording.
    /// </summary>
    internal string Label => Period switch
    {
        FreePracticePeriod.Day or FreePracticePeriod.Week or FreePracticePeriod.Month => Period,
        _ when Span == TimeSpan.FromHours(24) => FreePracticePeriod.Day,
        _ when Span == TimeSpan.FromHours(168) => FreePracticePeriod.Week,
        _ => "other",
    };

    /// <summary>The units one activity costs. A client never supplies this: the server derives it from the skill and mode it is starting.</summary>
    internal int Cost(string skill, string mode) => skill switch
    {
        FreePracticeSkills.Listening => CostListening,
        FreePracticeSkills.Reading => CostReading,
        FreePracticeSkills.Writing => CostWriting,
        FreePracticeSkills.Speaking => string.Equals(mode, "exam", StringComparison.OrdinalIgnoreCase) ? CostSpeakingExam : CostSpeakingCard,
        _ => 1,
    };

    /// <summary>The cheapest activity: the amount an account needs to be able to start anything at all.</summary>
    internal int MinCost => Math.Min(
        Math.Min(CostListening, CostReading),
        Math.Min(CostWriting, Math.Min(CostSpeakingCard, CostSpeakingExam)));

    internal static FreePracticePolicy FromRow(FreePracticePolicyVersion row)
        => new(row.VersionNumber, row.Allowance, TimeSpan.FromHours(row.WindowHours),
            row.CostListening, row.CostReading, row.CostWriting, row.CostSpeakingCard, row.CostSpeakingExam,
            row.Period, row.Cohort, row.RetiredAt is not null);

    /// <summary>The canonical weighted rule: Listening 1, Reading 1, Writing letter 2, Speaking card 2, a two-card exam 4.</summary>
    internal static FreePracticePolicy Weighted(int version, int allowance, TimeSpan span, string period = FreePracticePeriod.Hours)
        => new(version, allowance, span, 1, 1, 2, 2, 4, period);

    /// <summary>The launch rule: 8 attempts, one unit per attempt whatever the skill. Windows already open at deployment finish under it.</summary>
    internal static FreePracticePolicy Launch { get; } = new(1, 8, TimeSpan.FromHours(24), 1, 1, 1, 1, 1);
}

/// <summary>The cost of each activity from the same source as the website billing, so the promotional pool and the paid wallet always agree.</summary>
internal static class FreePracticeCosts
{
    internal sealed record Rates(int Listening, int Reading, int Writing, int SpeakingCard, int SpeakingExam);

    internal static Rates Live()
    {
        var card = AiGradingCreditCost.CreditsPerSpeakingActivity;
        return new Rates(
            AiGradingCreditCost.ListeningExam,
            AiGradingCreditCost.ReadingExam,
            AiGradingCreditCost.CreditsPerWritingActivity,
            card,
            card * AiGradingCreditCost.SpeakingExam);
    }
}

/// <summary>A learner's own time zone for the campaign: where a day, week or month ends and what clock the return message shows.</summary>
internal static class FreePracticeZones
{
    /// <summary>The server's zone for an IANA id; UTC for a missing or unknown one (a bad stored value must never fail a start).</summary>
    internal static TimeZoneInfo Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Utc;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    /// <summary>"UTC", "UTC+02:00", "UTC-05:00" or "UTC+05:30" for the offset a clock time was shown in.</summary>
    internal static string Label(TimeSpan offset)
        => offset == TimeSpan.Zero
            ? "UTC"
            : $"UTC{(offset < TimeSpan.Zero ? "-" : "+")}{offset.Duration().ToString("hh\\:mm", System.Globalization.CultureInfo.InvariantCulture)}";
}

/// <summary>An account's allowance window as plain data, so the rules below are pure functions the service and the self-check both run.</summary>
internal sealed record FreePracticeWindowState(
    DateTimeOffset StartedAt,
    int Used,
    DateTimeOffset? ExhaustedAt,
    DateTimeOffset? CooldownUntil,
    int PolicyVersion);

internal enum FreePracticeConsumeKind
{
    /// <summary>The units were spent.</summary>
    Granted,

    /// <summary>The window is used up: free practice returns when the cooldown (or the window) ends.</summary>
    Exhausted,

    /// <summary>Some units remain but fewer than this activity costs: nothing was spent and the cheaper activities still work.</summary>
    Insufficient,

    /// <summary>The activity costs more than a whole window holds, so the campaign can never fund it (a paid route applies).</summary>
    Unfundable,

    /// <summary>
    /// The account already holds paid training and has no window still open (owner brief, 5 Dec 2026): the campaign does not cover it. Nothing
    /// is spent, no window opens and no return time is promised, so the account is an ordinary one and its own paid access applies.
    /// </summary>
    NotCovered,
}

/// <summary>
/// The Free Practice Campaign's timing, weighting and audience rules, with no database and no clock of their own (briefs of
/// 10 Nov and 11 Nov 2026). <see cref="FreePracticeService"/> applies them to the stored rows and <see cref="FreePracticeSelfCheck"/>
/// proves them on the briefs' own examples, so the check can never test a copy that differs from the code that runs.
/// </summary>
internal static class FreePracticeRules
{
    internal readonly record struct WindowView(
        bool Reset, DateTimeOffset? BlockedUntil, int Remaining, DateTimeOffset? WindowEndsAt, FreePracticePolicy Policy);

    /// <param name="Policy">The policy the answer was decided under: what the learner's message words as "today", "this week" or "this month".</param>
    internal readonly record struct ConsumeResult(
        FreePracticeConsumeKind Kind, FreePracticeWindowState? State, DateTimeOffset? ReturnAt, int Units, int Remaining,
        FreePracticePolicy? Policy = null);

    /// <summary>
    /// When a window of <paramref name="period"/> that started at <paramref name="start"/> ends. Day, week and month are counted on the
    /// learner's own calendar in <paramref name="zone"/> (UTC when none): same clock time, one day, seven days or one month later, the
    /// month clamped to its last day (31 Jan -> 28/29 Feb). A clock time that does not exist that day (a spring-forward gap) moves one
    /// hour on, and one that happens twice (an autumn repeat) takes the first. The fixed-length rule is <paramref name="span"/> later.
    /// </summary>
    internal static DateTimeOffset WindowEnd(DateTimeOffset start, string period, TimeSpan span, TimeZoneInfo? zone)
    {
        var (months, days) = period switch
        {
            FreePracticePeriod.Day => (0, 1),
            FreePracticePeriod.Week => (0, 7),
            FreePracticePeriod.Month => (1, 0),
            _ => (0, 0),
        };
        if (months == 0 && days == 0) return start + span;
        if (zone is null) return start.ToUniversalTime().AddMonths(months).AddDays(days);

        var local = TimeZoneInfo.ConvertTime(start, zone).DateTime.AddMonths(months).AddDays(days);
        if (zone.IsInvalidTime(local)) local = local.AddHours(1);
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    /// <summary>The cohort an account belongs to for a campaign activated at <paramref name="activatedAt"/>: before it is existing, at or after it is new.</summary>
    internal static string CohortOf(DateTimeOffset activatedAt, DateTimeOffset accountCreatedAt)
        => accountCreatedAt < activatedAt ? FreePracticeCohort.Existing : FreePracticeCohort.New;

    /// <summary>The newest policy still in force that was written for <paramref name="cohort"/> alone, or null when that cohort has none (it then uses the campaign default).</summary>
    internal static FreePracticePolicy? PolicyForCohort(IEnumerable<FreePracticePolicy> policies, string cohort)
        => policies.Where(p => !p.Retired && p.Cohort == cohort).MaxBy(p => p.Version);

    /// <summary>The cohorts a campaign's audience can reach: new registrations, existing learners, or both.</summary>
    internal static IReadOnlyList<string> CohortsOf(string audienceMode) => audienceMode switch
    {
        FreePracticeAudience.NewOnly or FreePracticeAudience.LaterNewOnly => [FreePracticeCohort.New],
        FreePracticeAudience.ExistingOnly => [FreePracticeCohort.Existing],
        _ => [FreePracticeCohort.New, FreePracticeCohort.Existing],
    };

    /// <summary>
    /// What the stored window means at <paramref name="now"/>. An open window keeps the policy it started under
    /// (<paramref name="windowPolicy"/>); a missing or finished one starts afresh under <paramref name="current"/>.
    /// <paramref name="zone"/> is the learner's own time zone, which decides where a day, week or month window ends.
    /// </summary>
    internal static WindowView Evaluate(
        FreePracticeWindowState? window, FreePracticePolicy? windowPolicy, FreePracticePolicy current, DateTimeOffset now,
        TimeZoneInfo? zone = null)
    {
        if (window is null || windowPolicy is null) return new WindowView(true, null, current.Allowance, null, current);

        var endsAt = windowPolicy.EndOf(window.StartedAt, zone);

        // An exhausted window: the hard cooldown wins over the normal refresh time. What it reads is CooldownEnd, never the raw stored value,
        // so a row written before 7 Dec 2026 cannot hold a learner past their own window.
        if (window.CooldownUntil is not null)
        {
            var cooldown = CooldownEnd(window, windowPolicy, zone);
            return now >= cooldown
                ? new WindowView(true, null, current.Allowance, null, current)
                : new WindowView(false, cooldown, 0, endsAt, windowPolicy);
        }

        if (now >= endsAt) return new WindowView(true, null, current.Allowance, null, current);

        var remaining = Math.Max(0, windowPolicy.Allowance - window.Used);
        return remaining == 0
            ? new WindowView(false, endsAt, 0, endsAt, windowPolicy)
            : new WindowView(false, null, remaining, endsAt, windowPolicy);
    }

    /// <summary>
    /// When a stored, used-up window really returns: the earlier of the rule's end for the window that started at first use and the stored
    /// cooldown. Before 7 Dec 2026 the stored value was anchored on the debit that used the allowance up (last use + the window length), so it can
    /// only ever be later than the rule. Reading the earlier one means no learner waits past their own window because of older data, while a stored
    /// value that is somehow earlier still wins. The correction of the rows already stored (the 20270327 migration) writes the rule's own value.
    /// </summary>
    internal static DateTimeOffset CooldownEnd(FreePracticeWindowState window, FreePracticePolicy windowPolicy, TimeZoneInfo? zone = null)
    {
        var rule = windowPolicy.ReturnAfterUse(window.StartedAt, zone);
        return window.CooldownUntil is { } stored && stored < rule ? stored : rule;
    }

    /// <summary>
    /// Spends the weighted cost of one activity at <paramref name="now"/>. Nothing is spent unless the whole cost fits: a Letter or
    /// Card is never split across the free pool and a paid wallet, and the last unit stays for a one-unit activity.
    /// The unit that uses the allowance up starts the cooldown at that exact moment, one window long (a fixed-length window), or fixes the
    /// return at the end of the learner's own day, week or month window.
    /// </summary>
    internal static ConsumeResult Consume(
        FreePracticeWindowState? window, FreePracticePolicy? windowPolicy, FreePracticePolicy current,
        DateTimeOffset now, string skill, string mode, TimeZoneInfo? zone = null, bool paidTraining = false)
    {
        var plain = ConsumeCore(window, windowPolicy, current, now, skill, mode, zone);
        if (!paidTraining) return plain;

        // Paid training (5 Dec 2026): the learner keeps the units a window already open still holds and never gets a new window. A used-up or
        // too-small window and a window that has ended all answer "not covered", so no "available again at ..." is ever promised to them.
        return plain.Kind == FreePracticeConsumeKind.Granted && WindowIsOpen(window, windowPolicy, now, zone)
            ? plain
            : new ConsumeResult(FreePracticeConsumeKind.NotCovered, window, null, 0, 0, plain.Policy);
    }

    /// <summary>True while the stored window is still running at <paramref name="now"/>: it has not ended and any cooldown has not passed.</summary>
    internal static bool WindowIsOpen(
        FreePracticeWindowState? window, FreePracticePolicy? windowPolicy, DateTimeOffset now, TimeZoneInfo? zone = null)
        => window is not null && windowPolicy is not null && !Evaluate(window, windowPolicy, windowPolicy, now, zone).Reset;

    private static ConsumeResult ConsumeCore(
        FreePracticeWindowState? window, FreePracticePolicy? windowPolicy, FreePracticePolicy current,
        DateTimeOffset now, string skill, string mode, TimeZoneInfo? zone)
    {
        var view = Evaluate(window, windowPolicy, current, now, zone);
        var cost = view.Policy.Cost(skill, mode);

        if (view.BlockedUntil is { } blocked) return new ConsumeResult(FreePracticeConsumeKind.Exhausted, window, blocked, cost, 0, view.Policy);
        if (cost > view.Policy.Allowance) return new ConsumeResult(FreePracticeConsumeKind.Unfundable, window, null, cost, view.Remaining, view.Policy);
        if (view.Remaining < cost) return new ConsumeResult(FreePracticeConsumeKind.Insufficient, window, view.WindowEndsAt, cost, view.Remaining, view.Policy);

        var start = window is null || view.Reset
            ? new FreePracticeWindowState(now, 0, null, null, view.Policy.Version)
            : window;
        var used = start.Used + cost;
        var next = used >= view.Policy.Allowance
            ? start with { Used = used, ExhaustedAt = now, CooldownUntil = view.Policy.ReturnAfterUse(start.StartedAt, zone) }
            : start with { Used = used };
        return new ConsumeResult(FreePracticeConsumeKind.Granted, next, null, cost, view.Policy.Allowance - used, view.Policy);
    }

    /// <summary>
    /// Compensation: gives back exactly the <paramref name="units"/> a failed attempt was charged at <paramref name="unitSpentAt"/>.
    /// Only units of the window that is still open are returned (an older window is gone), and giving back from an exhausted window
    /// lifts its cooldown.
    /// </summary>
    internal static FreePracticeWindowState GiveBack(
        FreePracticeWindowState window, FreePracticePolicy windowPolicy, DateTimeOffset unitSpentAt, int units)
    {
        if (window.Used <= 0 || units <= 0 || unitSpentAt < window.StartedAt) return window;

        var used = Math.Max(0, window.Used - units);
        return used < windowPolicy.Allowance
            ? window with { Used = used, ExhaustedAt = null, CooldownUntil = null }
            : window with { Used = used };
    }

    /// <summary>
    /// Who a campaign covers, derived on every check so an older account can never be re-granted and a stray registration can never
    /// join the wrong cohort. <c>activatedAt</c> is the campaign's activation timestamp: accounts created before it are "existing",
    /// accounts created at or after it are "new". The two legacy values are the original switch's: FIRST_ALL is the same as BOTH
    /// and LATER_NEW_ONLY the same as NEW_ONLY.
    /// </summary>
    internal static bool InAudience(string audienceMode, DateTimeOffset activatedAt, DateTimeOffset accountCreatedAt)
        => audienceMode switch
        {
            FreePracticeAudience.FirstAll or FreePracticeAudience.Both => true,
            FreePracticeAudience.ExistingOnly => accountCreatedAt < activatedAt,
            _ => accountCreatedAt >= activatedAt,
        };

    /// <summary>The state a campaign moves to for an admin action, or null when that action is not allowed from the current state.</summary>
    internal static string? Transition(string state, string action) => (state, action) switch
    {
        (FreePracticeStates.Draft, "schedule") => FreePracticeStates.Scheduled,
        (FreePracticeStates.Draft, "activate") => FreePracticeStates.Active,
        (FreePracticeStates.Scheduled, "activate") => FreePracticeStates.Active,
        (FreePracticeStates.Scheduled, "unschedule") => FreePracticeStates.Draft,
        (FreePracticeStates.Active, "pause") => FreePracticeStates.Paused,
        (FreePracticeStates.Paused, "resume") => FreePracticeStates.Active,
        (FreePracticeStates.Draft or FreePracticeStates.Scheduled or FreePracticeStates.Active or FreePracticeStates.Paused, "end")
            => FreePracticeStates.Ended,
        _ => null,
    };
}
