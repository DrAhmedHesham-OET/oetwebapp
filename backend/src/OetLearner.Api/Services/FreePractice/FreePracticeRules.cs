using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.FreePractice;

/// <summary>An account's allowance window as plain data, so the rule below is a pure function the service and the self-check both run.</summary>
internal sealed record FreePracticeWindowState(
    DateTimeOffset StartedAt,
    int Used,
    DateTimeOffset? EighthUsedAt,
    DateTimeOffset? CooldownUntil);

/// <summary>
/// The Free Practice Campaign's timing and audience rules, with no database and no clock of their own (brief of 10 Nov 2026,
/// sections 03 and 04). <see cref="FreePracticeService"/> applies them to the stored rows and <see cref="FreePracticeSelfCheck"/>
/// proves them on the brief's own examples, so the check can never test a copy that differs from the code that runs.
/// </summary>
internal static class FreePracticeRules
{
    internal readonly record struct WindowView(bool Reset, DateTimeOffset? BlockedUntil);

    /// <summary>What the stored window means at <paramref name="now"/>: whether it starts afresh, or until when it blocks.</summary>
    internal static WindowView Evaluate(FreePracticeWindowState? window, DateTimeOffset now, int allowance, TimeSpan span)
    {
        if (window is null) return new WindowView(true, null);

        // An exhausted window: the hard cooldown wins over the normal refresh time.
        if (window.CooldownUntil is { } cooldown)
        {
            return now >= cooldown ? new WindowView(true, null) : new WindowView(false, cooldown);
        }

        if (now >= window.StartedAt + span) return new WindowView(true, null);

        // Defensive: the allowance was lowered by an admin below what the window already used.
        return window.Used >= allowance
            ? new WindowView(false, window.StartedAt + span)
            : new WindowView(false, null);
    }

    /// <summary>
    /// Spends one unit at <paramref name="now"/>. Blocked: the window is unchanged and <c>BlockedUntil</c> says when free practice
    /// returns. Otherwise the new window; the last allowed unit starts the cooldown at that exact moment, one window long.
    /// </summary>
    internal static (FreePracticeWindowState? State, DateTimeOffset? BlockedUntil) ConsumeUnit(
        FreePracticeWindowState? window, DateTimeOffset now, int allowance, TimeSpan span)
    {
        var view = Evaluate(window, now, allowance, span);
        if (view.BlockedUntil is { } blocked) return (window, blocked);

        var start = window is null || view.Reset ? new FreePracticeWindowState(now, 0, null, null) : window;
        var used = start.Used + 1;
        return used >= allowance
            ? (start with { Used = used, EighthUsedAt = now, CooldownUntil = now + span }, null)
            : (start with { Used = used }, null);
    }

    /// <summary>
    /// Compensation: gives back a unit spent at <paramref name="unitSpentAt"/>. Only a unit of the window that is still open is
    /// returned (an older window is gone), and giving back from an exhausted window lifts its cooldown.
    /// </summary>
    internal static FreePracticeWindowState GiveBackUnit(FreePracticeWindowState window, DateTimeOffset unitSpentAt, int allowance)
    {
        if (window.Used <= 0 || unitSpentAt < window.StartedAt) return window;

        var used = window.Used - 1;
        return used < allowance
            ? window with { Used = used, EighthUsedAt = null, CooldownUntil = null }
            : window with { Used = used };
    }

    /// <summary>
    /// Wave 1 covers every account; any later wave only accounts created at or after that wave's ON. Derived on every check, so an
    /// older account can never be re-granted and an account registered while the campaign was OFF never qualifies.
    /// </summary>
    internal static bool InAudience(string audienceMode, DateTimeOffset waveActivatedAt, DateTimeOffset accountCreatedAt)
        => audienceMode == FreePracticeAudience.FirstAll || accountCreatedAt >= waveActivatedAt;

    /// <summary>The audience of the next ON: everyone for the first-ever one, new accounts only for every later one.</summary>
    internal static string AudienceForNextOn(int existingWaves, bool everActivated)
        => existingWaves == 0 && !everActivated ? FreePracticeAudience.FirstAll : FreePracticeAudience.LaterNewOnly;
}
