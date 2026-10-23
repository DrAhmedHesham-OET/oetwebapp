namespace OetLearner.Api.Services.Performance;

/// <summary>The four evidence statuses every surface uses. A numerical readiness model is NOT shown until one is validated.</summary>
public static class PerformanceStatus
{
    public const string TargetMet = "target_met";
    public const string BelowTarget = "below_target";
    public const string InsufficientEvidence = "insufficient_evidence";

    /// <summary>The learner has a valid result but has not saved a target score for this sub-test in Goals.</summary>
    public const string NoTarget = "no_target";

    public static string LabelOf(string status) => status switch
    {
        TargetMet => "Target met",
        BelowTarget => "Below target",
        NoTarget => "Set a target",
        _ => "Insufficient evidence",
    };
}

/// <summary>
/// One valid scored result: a completed full test (or released, scored letter / scored Speaking attempt) with a real
/// 0-500 scaled score. A result whose scaled score is missing never appears here, so a missing score is never shown as 0.
/// </summary>
/// <param name="Detail">The raw marks for a Listening / Reading paper ("30/42"); null elsewhere.</param>
/// <param name="Note">"Provisional" for an AI-estimated Speaking score; null otherwise.</param>
public sealed record PerformanceResult(
    string Id,
    string Title,
    DateTimeOffset At,
    int Score,
    string Display,
    string? Grade,
    string? Detail,
    string? Note,
    string Href,
    bool LowConfidence);

/// <summary>A Listening / Reading Part A, B or C practice, shown with its OWN raw denominator (never a 0-500 equivalent).</summary>
public sealed record PartPracticeResult(string Id, string Title, DateTimeOffset At, int Raw, int Max, string Display, string Href);

public sealed record PartPracticeSummary(string Part, string Label, int Completed, IReadOnlyList<PartPracticeResult> Recent);

public sealed record SubtestPerformance(
    string Subtest,
    string Label,
    int Started,
    int Completed,
    int Scored,
    int Pending,
    int Failed,
    IReadOnlyList<PerformanceResult> Recent,
    PerformanceResult? Latest,
    PerformanceResult? Best,
    int? Target,
    string Status,
    string StatusLabel,
    string Trend,
    bool Provisional,
    IReadOnlyList<PartPracticeSummary> Parts,
    IReadOnlyList<string> WeakAreas,
    string Source,
    string PracticeHref);

public sealed record ReadinessSummary(
    string Status,
    string StatusLabel,
    string Headline,
    int EvidencedCount,
    int TargetMetCount,
    int BelowTargetCount,
    int InsufficientCount,
    int NoTargetCount,
    string? WeakestSubtest);

public sealed record WeeklyAllocation(string Subtest, string Label, double Hours, string Reason);

/// <summary>
/// The Weekly Study Recommendation: hours and weak-skill allocation derived from the confirmed exam date, the saved weekly
/// availability, the real scored results and the learner's own Goals targets. With no valid evidence it is labelled a
/// provisional plan based on the learner's availability.
/// </summary>
public sealed record WeeklyRecommendation(
    string Basis,
    string BasisLabel,
    double? HoursPerWeek,
    int? AvailabilityHours,
    int? WeeksToExam,
    IReadOnlyList<WeeklyAllocation> Allocation,
    string Rationale);

/// <summary>The single factual picture of a learner's performance. Dashboard, Progress, Readiness and Sami all read it.</summary>
public sealed record LearnerPerformance(
    IReadOnlyList<SubtestPerformance> Subtests,
    ReadinessSummary Readiness,
    DailyLearningStreak Streak,
    WeeklyRecommendation WeeklyRecommendation,
    string? ExamDate,
    int? DaysToExam,
    bool ExamDateConfirmed,
    DateTimeOffset GeneratedAt);
