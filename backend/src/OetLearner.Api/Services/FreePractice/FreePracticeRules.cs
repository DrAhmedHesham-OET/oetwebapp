using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>
/// One policy version as plain data: the allowance of a window, its length and what each activity costs from the promotional pool.
/// Version 1 is the launch rule (8 attempts, one unit each); version 2 is the owner's 11 Nov 2026 weighted rule.
/// </summary>
internal sealed record FreePracticePolicy(
    int Version,
    int Allowance,
    TimeSpan Span,
    int CostListening,
    int CostReading,
    int CostWriting,
    int CostSpeakingCard,
    int CostSpeakingExam)
{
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
            row.CostListening, row.CostReading, row.CostWriting, row.CostSpeakingCard, row.CostSpeakingExam);

    /// <summary>The canonical weighted rule: Listening 1, Reading 1, Writing letter 2, Speaking card 2, a two-card exam 4.</summary>
    internal static FreePracticePolicy Weighted(int version, int allowance, TimeSpan span)
        => new(version, allowance, span, 1, 1, 2, 2, 4);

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

    internal readonly record struct ConsumeResult(
        FreePracticeConsumeKind Kind, FreePracticeWindowState? State, DateTimeOffset? ReturnAt, int Units, int Remaining);

    /// <summary>
    /// What the stored window means at <paramref name="now"/>. An open window keeps the policy it started under
    /// (<paramref name="windowPolicy"/>); a missing or finished one starts afresh under <paramref name="current"/>.
    /// </summary>
    internal static WindowView Evaluate(
        FreePracticeWindowState? window, FreePracticePolicy? windowPolicy, FreePracticePolicy current, DateTimeOffset now)
    {
        if (window is null || windowPolicy is null) return new WindowView(true, null, current.Allowance, null, current);

        var endsAt = window.StartedAt + windowPolicy.Span;

        // An exhausted window: the hard cooldown (from the debit that used the allowance up) wins over the normal refresh time.
        if (window.CooldownUntil is { } cooldown)
        {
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
    /// Spends the weighted cost of one activity at <paramref name="now"/>. Nothing is spent unless the whole cost fits: a Letter or
    /// Card is never split across the free pool and a paid wallet, and the last unit stays for a one-unit activity.
    /// The unit that uses the allowance up starts the cooldown at that exact moment, one window long.
    /// </summary>
    internal static ConsumeResult Consume(
        FreePracticeWindowState? window, FreePracticePolicy? windowPolicy, FreePracticePolicy current,
        DateTimeOffset now, string skill, string mode)
    {
        var view = Evaluate(window, windowPolicy, current, now);
        var cost = view.Policy.Cost(skill, mode);

        if (view.BlockedUntil is { } blocked) return new ConsumeResult(FreePracticeConsumeKind.Exhausted, window, blocked, cost, 0);
        if (cost > view.Policy.Allowance) return new ConsumeResult(FreePracticeConsumeKind.Unfundable, window, null, cost, view.Remaining);
        if (view.Remaining < cost) return new ConsumeResult(FreePracticeConsumeKind.Insufficient, window, view.WindowEndsAt, cost, view.Remaining);

        var start = window is null || view.Reset
            ? new FreePracticeWindowState(now, 0, null, null, view.Policy.Version)
            : window;
        var used = start.Used + cost;
        var next = used >= view.Policy.Allowance
            ? start with { Used = used, ExhaustedAt = now, CooldownUntil = now + view.Policy.Span }
            : start with { Used = used };
        return new ConsumeResult(FreePracticeConsumeKind.Granted, next, null, cost, view.Policy.Allowance - used);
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
