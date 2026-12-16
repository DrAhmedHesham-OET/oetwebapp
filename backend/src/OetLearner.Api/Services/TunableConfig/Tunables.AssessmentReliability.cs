namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Listening / Reading reliability controls (owner directive: every backend tunable is admin-editable).</summary>
public static partial class Tunables
{
    private const string AreaAssessmentReliability = "Assessment reliability";

    public static readonly Tunable<int> AssessmentTechnicalHoldMaxSeconds = Int(
        "assessment.technical_hold_max_seconds", AreaAssessmentReliability,
        "Technical-failure pause per interruption (seconds)",
        "Longest pause one confirmed audio/passage loading failure can add to a timed Listening or Reading attempt. The server shifts the attempt clock by this allowance while the hold is open and trims any unused part when loading recovers. Default 300, range 30-900.",
        300, 30, 900, "seconds");

    public static readonly Tunable<int> AssessmentTechnicalHoldMaxTotalSeconds = Int(
        "assessment.technical_hold_max_total_seconds", AreaAssessmentReliability,
        "Technical-failure pause total per attempt (seconds)",
        "Most paused time one Listening or Reading attempt can receive across all confirmed loading failures. Beyond this the learner must contact support for an audited recovery. Default 900, range 60-3600.",
        900, 60, 3600, "seconds");
}
