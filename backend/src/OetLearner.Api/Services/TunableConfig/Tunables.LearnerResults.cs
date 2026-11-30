namespace OetLearner.Api.Services.TunableConfig;

/// <summary>What counts as a learner result (Dashboard, Progress, Readiness, Study Plan, Sami).</summary>
public static partial class Tunables
{
    private const string AreaLearnerResults = "Learner results";

    public static readonly Tunable<bool> PerformanceCountBlankPapers = Bool(
        "performance.count_blank_papers", AreaLearnerResults, "Count blank Listening and Reading papers as results",
        "Off (default): a paper submitted with nothing answered stays in history but is not a completed test or a score. On: it counts as a 0 result.",
        false);
}
