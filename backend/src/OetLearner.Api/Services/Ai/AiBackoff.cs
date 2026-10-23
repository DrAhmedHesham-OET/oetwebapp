using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Ai;

/// <summary>Random spread for the wait before a retry of a transient provider error, so retries do not synchronise (admin tunable ai.backoff_jitter_percent).</summary>
public static class AiBackoff
{
    public static TimeSpan WithJitter(TimeSpan wait)
    {
        var percent = Tunables.AiBackoffJitterPercent.Value;
        if (percent <= 0 || wait <= TimeSpan.Zero) return wait;
        var factor = 1d + (Random.Shared.NextDouble() * 2d - 1d) * percent / 100d;
        return TimeSpan.FromTicks((long)(wait.Ticks * Math.Max(0.1d, factor)));
    }
}
