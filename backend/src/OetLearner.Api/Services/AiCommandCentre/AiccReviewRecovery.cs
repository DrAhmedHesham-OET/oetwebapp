namespace OetLearner.Api.Services.AiCommandCentre;

/// <summary>What a review pass does with a reviewer call when an earlier pass of the SAME run already began that exact call (same role, provider, model and input).</summary>
public enum AiccCallSettlement
{
    /// <summary>Nothing usable is on file: the call may be made.</summary>
    CallProvider,

    /// <summary>The provider's answer was saved before the stop: use it. The call is settled once and the provider is not charged again.</summary>
    UseStored,

    /// <summary>The call was interrupted before its answer was saved, so it cannot be known whether the provider answered and charged. Fail closed: no automatic second call.</summary>
    FailClosed,
}

/// <summary>Settle-once / fail-closed rule for reviewer calls after a worker stop (final engineer handoff 10 Dec 2026, close-out: interruption after the provider answered
/// but before the durable save). Pure, so the on-demand Command Centre self-check runs the real rule.</summary>
public static class AiccReviewRecovery
{
    /// <summary>Snapshot status of a call an earlier pass began and never finished (set by the worker or the reaper, never by a call in progress).</summary>
    public const string InterruptedStatus = "interrupted";

    public const string InterruptedReason =
        "The worker stopped during this call, so the provider's answer, if any, was not saved. It is not repeated automatically: a person retries the review once the cost is reconciled.";

    public static AiccCallSettlement Decide(IEnumerable<(string Status, bool HasOutput)> earlierAttempts)
    {
        var interrupted = false;
        foreach (var (status, hasOutput) in earlierAttempts)
        {
            if (status == "ok" && hasOutput) return AiccCallSettlement.UseStored;
            if (status == InterruptedStatus) interrupted = true;
        }

        return interrupted ? AiccCallSettlement.FailClosed : AiccCallSettlement.CallProvider;
    }

    /// <summary>True when the snapshot's recorded model is the model that was asked for (the provider may report a dated form of it).</summary>
    public static bool SameModel(string recorded, string asked)
        => recorded.Equals(asked, StringComparison.OrdinalIgnoreCase) || recorded.StartsWith(asked, StringComparison.OrdinalIgnoreCase);
}
