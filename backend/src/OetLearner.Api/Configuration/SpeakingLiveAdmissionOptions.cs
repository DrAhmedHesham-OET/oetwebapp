using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Configuration;

/// <summary>
/// The queue timings below (heartbeat, waits, line length, claim window, TTLs, poll, retention) are admin-panel tunables
/// (owner directive 2026-10-23): those properties read the tunable and ignore any bound configuration value.
/// Live AI Speaking admission control (owner decision 5 Oct 2026). Bound from <c>Speaking:LiveAdmission</c>
/// configuration. NOTE: the production compose file has a closed environment list and forwards no
/// <c>Speaking__LiveAdmission__*</c> key, so in production these keys are NOT reachable from the environment and the
/// shipped defaults apply; the operational levers are the cap and the kill switch in the
/// <c>SpeakingLiveAdmissionSettings</c> row (admin API, no restart). These values are the defaults when that row
/// is absent, plus the timing of the queue itself.
///
/// The gate counts live AI patient sessions (an AI exam or a standalone AI practice card) that were
/// ADMITTED and are still running. It never evicts a running session, never starts a clock and never
/// holds a credit for a waiting learner.
/// </summary>
public sealed class SpeakingLiveAdmissionOptions
{
    public const string SectionName = "Speaking:LiveAdmission";

    /// <summary>Configuration-level kill switch, on top of the admin one. False = the gate never queues. (Only
    /// reachable where a configuration source other than the production compose environment is used.)</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Concurrent live AI Speaking sessions when no admin setting exists (owner target: 100). A value
    /// below 1 is a misconfiguration and falls back to 100 (never to 1, which would throttle everyone); a value
    /// above 10000 is capped. To switch the gate off use <see cref="Enabled"/> or the admin kill switch.</summary>
    public int DefaultMaxConcurrent { get => Tunables.SpeakingLeftAdmissionDefaultMaxConcurrent.Value; set { } }

    /// <summary>A waiter that has not polled for this long has left the line (clamped 15..600 s). The
    /// learner page polls every <see cref="PollAfterSeconds"/> while visible and every 20 s while hidden.</summary>
    public int WaiterHeartbeatSeconds { get => Tunables.SpeakingAdmissionWaiterHeartbeatSeconds.Value; set { } }

    /// <summary>Safety bound on how long a place in the line is kept for a learner who keeps polling (clamped
    /// 60..14400 s; default 2 h). It exists so a forgotten tab cannot hold a place (and later start a session
    /// unattended) for ever, never as a routine expiry: the line is never allowed to grow longer than this can
    /// serve at the average session length (<see cref="MaxLineLengthFor"/>), so a waiter that keeps polling is served
    /// before it and is not sent to the back of the line.</summary>
    public int MaxWaitSeconds { get => Tunables.SpeakingAdmissionMaxWaitSeconds.Value; set { } }

    /// <summary>Largest line (clamped 1..100000). Beyond it (or beyond <see cref="MaxLineLengthFor"/>, whichever is
    /// smaller) a new waiter is refused with a retryable 503.</summary>
    public int MaxQueueLength { get => Tunables.SpeakingAdmissionMaxQueueLength.Value; set { } }

    /// <summary>How long a freshly admitted session counts as holding a slot before its subject has
    /// started (clamped 30..900 s). It bridges the gap between the admission and the credit hold and
    /// state change that follow it, and frees a slot whose start failed without any compensation step.</summary>
    public int ClaimWindowSeconds { get => Tunables.SpeakingAdmissionClaimWindowSeconds.Value; set { } }

    /// <summary>Safety TTL of an admitted AI exam (clamped 10..240 minutes). Nominal length is 16 minutes.</summary>
    public int ExamAdmittedTtlMinutes { get => Tunables.SpeakingAdmissionExamTtlMinutes.Value; set { } }

    /// <summary>Safety TTL of an admitted AI practice card (clamped 10..240 minutes). Nothing advances an
    /// abandoned practice card out of prep on the server, so this is what frees its place; a normal card
    /// (3 min prep, at most 10.5 min role-play) finishes well inside it.</summary>
    public int PracticeAdmittedTtlMinutes { get => Tunables.SpeakingAdmissionPracticeTtlMinutes.Value; set { } }

    /// <summary>Average time a slot is held, used only to estimate a waiter's remaining wait (clamped 60..3600 s).</summary>
    public int AverageSessionSeconds { get => Tunables.SpeakingAdmissionAverageSessionSeconds.Value; set { } }

    /// <summary>Seconds the learner page waits between admission retries (clamped 2..30 s).</summary>
    public int PollAfterSeconds { get => Tunables.SpeakingAdmissionPollSeconds.Value; set { } }

    /// <summary>Days an ended admission row is kept before the sweeper purges it (clamped 1..90).</summary>
    public int RetentionDays { get => Tunables.SpeakingAdmissionRetentionDays.Value; set { } }

    public int DefaultMaxConcurrentResolved()
        => DefaultMaxConcurrent < MinConcurrent ? OwnerTargetConcurrent : Math.Min(DefaultMaxConcurrent, MaxConcurrent);
    public TimeSpan WaiterHeartbeat() => TimeSpan.FromSeconds(Math.Clamp(WaiterHeartbeatSeconds, 15, 600));
    public TimeSpan MaxWait() => TimeSpan.FromSeconds(Math.Clamp(MaxWaitSeconds, 60, 14400));
    public int MaxQueueLengthResolved() => Math.Clamp(MaxQueueLength, 1, 100000);

    /// <summary>
    /// The longest line that can still be served within <see cref="MaxWait"/> at <paramref name="cap"/> places and the
    /// average session length (places free at about <c>cap / AverageSessionSeconds</c> per second), bounded by
    /// <see cref="MaxQueueLength"/>. A new waiter beyond it is refused up front with a retryable 503 instead of
    /// being queued for a wait the server could not honour.
    /// </summary>
    public int MaxLineLengthFor(int cap)
    {
        var servable = (long)MaxWait().TotalSeconds * Math.Max(1, cap) / AverageSessionSecondsResolved();
        return (int)Math.Clamp(servable, 1L, (long)MaxQueueLengthResolved());
    }
    public TimeSpan ClaimWindow() => TimeSpan.FromSeconds(Math.Clamp(ClaimWindowSeconds, 30, 900));
    public TimeSpan ExamAdmittedTtl() => TimeSpan.FromMinutes(Math.Clamp(ExamAdmittedTtlMinutes, 10, 240));
    public TimeSpan PracticeAdmittedTtl() => TimeSpan.FromMinutes(Math.Clamp(PracticeAdmittedTtlMinutes, 10, 240));
    public int AverageSessionSecondsResolved() => Math.Clamp(AverageSessionSeconds, 60, 3600);
    public int PollAfterSecondsResolved() => Math.Clamp(PollAfterSeconds, 2, 30);
    public TimeSpan Retention() => TimeSpan.FromDays(Math.Clamp(RetentionDays, 1, 90));

    /// <summary>Bounds of the admin-editable cap.</summary>
    public const int MinConcurrent = 1;
    public const int MaxConcurrent = 10000;

    /// <summary>The owner target (decision 5 Oct 2026): 100 concurrent live AI sessions.</summary>
    public const int OwnerTargetConcurrent = 100;
}
