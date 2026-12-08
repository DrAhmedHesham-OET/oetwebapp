namespace OetLearner.Api.Services.Planner;

/// <summary>
/// What caused the generator to fire. Used in audit + drift cooldown logic.
/// </summary>
public enum StudyPlanGenerationTrigger
{
    OnboardingComplete,
    Manual,
    WeeklyCadence,
    DriftRecovery,
    AdminForce,
    PostAttempt,
    Companion
}

public sealed record StudyPlanGenerationResult(
    string PlanId,
    int Version,
    int ItemsCreated,
    int ItemsPreservedFromPrior,
    string InputsHash,
    bool SkippedBecauseUnchanged,
    string? TemplateId,
    // Tasks the learner moved, swapped in or added with Sami that the rebuilt plan could not keep (their date is past or
    // beyond the new plan). Management review 8 Dec 2026, Study Plan decision 3: the learner is told when this is not zero.
    int LearnerTasksNotKept = 0);

/// <summary>
/// Core engine that materialises a personalised study plan for a learner. Deterministic
/// over a snapshot of inputs (goal, recent attempts, due review items, tier, profession,
/// content-catalog version) so identical inputs produce identical plans — making it
/// testable and cheap to skip when nothing has changed.
/// </summary>
public sealed record StudyPlanGoalOverrides(
    DateOnly? ExamDate = null,
    int? StudyHoursPerWeek = null,
    IReadOnlyList<string>? WeakSubtests = null);

public sealed record StudyPlanPreviewResult(
    int TotalWeeks,
    int MinutesPerDay,
    string Tier,
    bool TemplateFound,
    string? TemplateSlug,
    int? TemplateWeekFrom,
    int? TemplateWeekTo,
    int PendingItemCount,
    int CompletedItemCount,
    int LearnerAddedItemCount,
    int ApproxTaskCount,
    string? NoTemplateReason);

public interface IStudyPlanGenerator
{
    Task<StudyPlanGenerationResult> GenerateAsync(
        string userId,
        StudyPlanGenerationTrigger trigger,
        CancellationToken cancellationToken);

    Task<StudyPlanPreviewResult> PreviewAsync(
        string userId,
        StudyPlanGoalOverrides? overrides,
        CancellationToken cancellationToken);
}
