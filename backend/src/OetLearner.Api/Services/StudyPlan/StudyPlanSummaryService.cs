using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Performance;

namespace OetLearner.Api.Services.Planner;

/// <summary>
/// What the candidate has REALLY done in one OET subtest, counted from the recorded attempts and graded results by the
/// one performance service. Attempted, completed, graded, pending and failed are kept apart on purpose: an opened page, a
/// spent credit or an empty placeholder is never progress, and a missing score is never shown as 0.
/// </summary>
public sealed record StudyPlanSubtestProgress(
    string Subtest,
    string Label,
    int Attempted,
    int Completed,
    int Graded,
    int Pending,
    int Failed,
    int? LatestScore,
    string? LatestDisplay,
    DateTimeOffset? LatestAt,
    int? PreviousScore,
    string? PreviousDisplay,
    string Trend,
    int? TargetScore,
    IReadOnlyList<string> WeakAreas,
    string Source,
    string Status,
    string StatusLabel,
    int? BestScore,
    string? BestDisplay);

/// <summary>
/// The one factual summary the dashboard's "My Study Plan" section, the Study Plan page and Sami all read: the saved goal,
/// the state of the plan, the verified four-subtest progress, the Weekly Study Recommendation and the Daily Learning Streak.
/// It reads the same stored goal and attempts every other surface uses; it grants nothing and changes nothing.
/// </summary>
public sealed record StudyPlanSummary(
    string State,
    bool HasGoals,
    bool HasPlan,
    DateOnly? ExamDate,
    int? DaysToExam,
    int? StudyHoursPerWeek,
    int PlanItemsTotal,
    int PlanItemsCompleted,
    int PlanItemsPending,
    string CtaLabel,
    string CtaHref,
    IReadOnlyList<StudyPlanSubtestProgress> Progress,
    DateTimeOffset GeneratedAt,
    WeeklyRecommendation WeeklyRecommendation,
    DailyLearningStreak Streak);

public interface IStudyPlanSummaryService
{
    Task<StudyPlanSummary> GetAsync(string userId, CancellationToken ct);
}

public sealed class StudyPlanSummaryService(
    LearnerDbContext db,
    ILearnerPerformanceService performance) : IStudyPlanSummaryService
{
    public const string StateNotSetUp = "not_set_up";
    public const string StatePlanPending = "plan_pending";
    public const string StateReady = "ready";

    private const string SetUpLabel = "Set Up My Study Plan";
    private const string OpenLabel = "Open My Study Plan";

    public async Task<StudyPlanSummary> GetAsync(string userId, CancellationToken ct)
    {
        var goal = await db.Goals.AsNoTracking().FirstOrDefaultAsync(g => g.UserId == userId, ct);
        var plan = await db.StudyPlans.AsNoTracking()
            .Where(p => p.UserId == userId && p.IsActive)
            .OrderByDescending(p => p.Version)
            .FirstOrDefaultAsync(ct);

        var total = 0;
        var completedItems = 0;
        if (plan is not null)
        {
            var counts = await db.StudyPlanItems.AsNoTracking()
                .Where(i => i.StudyPlanId == plan.Id && i.Status != StudyPlanItemStatus.Replaced && i.ReplacedById == null) // a swapped-away task is history, as on the plan page
                .GroupBy(i => i.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync(ct);
            total = counts.Sum(c => c.Count);
            completedItems = counts.Where(c => c.Status == StudyPlanItemStatus.Completed).Sum(c => c.Count);
        }

        // The "+3 months" date stamped at onboarding is a placeholder the learner never chose: it is not their exam date.
        var hasGoals = goal is { TargetExamDateSetByUser: true };
        var hasPlan = total > 0;
        var state = hasPlan ? StateReady : hasGoals ? StatePlanPending : StateNotSetUp;

        // Every figure below is the performance service's: the same facts the Progress page and Readiness page show.
        var facts = await performance.GetAsync(userId, null, ct);
        DateOnly? examDate = facts.ExamDate is { } text
            ? DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;

        return new StudyPlanSummary(
            state,
            hasGoals,
            hasPlan,
            examDate,
            facts.DaysToExam,
            goal is { StudyHoursPerWeek: > 0 } ? goal.StudyHoursPerWeek : null,
            total,
            completedItems,
            Math.Max(0, total - completedItems),
            state == StateNotSetUp ? SetUpLabel : OpenLabel,
            state == StateNotSetUp ? "/goals" : "/study-plan",
            facts.Subtests.Select(ToProgress).ToList(),
            facts.GeneratedAt,
            facts.WeeklyRecommendation,
            facts.Streak);
    }

    private static StudyPlanSubtestProgress ToProgress(SubtestPerformance subtest)
    {
        var latest = subtest.Latest;
        var previous = subtest.Recent.Count > 1 ? subtest.Recent[1] : null;
        return new StudyPlanSubtestProgress(
            subtest.Subtest,
            subtest.Label,
            subtest.Started,
            subtest.Completed,
            subtest.Scored,
            subtest.Pending,
            subtest.Failed,
            latest?.Score,
            latest?.Display,
            latest?.At,
            previous?.Score,
            previous?.Display,
            subtest.Trend,
            subtest.Target,
            subtest.WeakAreas,
            subtest.Source,
            subtest.Status,
            subtest.StatusLabel,
            subtest.Best?.Score,
            subtest.Best?.Display);
    }
}
