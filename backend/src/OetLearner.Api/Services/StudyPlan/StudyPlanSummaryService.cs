using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.Planner;

/// <summary>
/// What the candidate has REALLY done in one OET subtest, counted from the recorded attempts and graded results.
/// Attempted, completed, graded, pending and failed are kept apart on purpose: an opened page, a spent credit or an empty
/// placeholder is never progress.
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
    string Source);

/// <summary>
/// The one factual summary the dashboard's "My Study Plan" section, the Study Plan page and Sami all read: the saved goal,
/// the state of the plan and the verified four-subtest progress. It reads the same stored goal and attempts every other
/// surface uses; it grants nothing and changes nothing.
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
    DateTimeOffset GeneratedAt);

public interface IStudyPlanSummaryService
{
    Task<StudyPlanSummary> GetAsync(string userId, CancellationToken ct);
}

public sealed class StudyPlanSummaryService(
    LearnerDbContext db,
    ILearnerAttemptHistoryService attemptHistory,
    IErrorDnaService errorDna,
    TimeProvider clock) : IStudyPlanSummaryService
{
    public const string StateNotSetUp = "not_set_up";
    public const string StatePlanPending = "plan_pending";
    public const string StateReady = "ready";

    private const string SetUpLabel = "Set Up My Study Plan";
    private const string OpenLabel = "Open My Study Plan";

    private static readonly Regex ScoreOutOf500 = new(@"^\s*(\d{1,3})\s*/\s*500\s*$", RegexOptions.Compiled);

    // The Writing criteria and their printed maxima (Purpose 0-3, the other five 0-7). A weak criterion is judged against its own
    // maximum, so a perfect Purpose 3/3 is never "weaker" than a Content 5/7.
    private static readonly (string Name, int Max)[] WritingCriteria =
    [
        ("Purpose", 3),
        ("Content", 7),
        ("Conciseness and clarity", 7),
        ("Genre and style", 7),
        ("Organisation and layout", 7),
        ("Language", 7),
    ];

    public async Task<StudyPlanSummary> GetAsync(string userId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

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
                .Where(i => i.StudyPlanId == plan.Id && i.Status != StudyPlanItemStatus.Replaced)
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
        DateOnly? examDate = hasGoals ? goal!.TargetExamDate : null;
        int? daysToExam = examDate is { } date && date >= today ? date.DayNumber - today.DayNumber : null;

        var weakPatterns = await LoadWeakPatternsAsync(userId, ct);
        var progress = new List<StudyPlanSubtestProgress>
        {
            await ObjectiveProgressAsync(userId, "listening", "Listening", goal?.TargetListeningScore, weakPatterns, ct),
            await ObjectiveProgressAsync(userId, "reading", "Reading", goal?.TargetReadingScore, weakPatterns, ct),
            await WritingProgressAsync(userId, goal?.TargetWritingScore, now, ct),
            await SpeakingProgressAsync(userId, goal?.TargetSpeakingScore, weakPatterns, ct),
        };

        return new StudyPlanSummary(
            state,
            hasGoals,
            hasPlan,
            examDate,
            daysToExam,
            goal is { StudyHoursPerWeek: > 0 } ? goal.StudyHoursPerWeek : null,
            total,
            completedItems,
            Math.Max(0, total - completedItems),
            state == StateNotSetUp ? SetUpLabel : OpenLabel,
            state == StateNotSetUp ? "/goals" : "/study-plan",
            progress,
            now);
    }

    // ── Weak areas from the learner's own evidenced errors ───────────────────────────────────────

    private async Task<Dictionary<string, List<string>>> LoadWeakPatternsAsync(string userId, CancellationToken ct)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var entry in await errorDna.TopWeaknessesAsync(userId, 40, ct))
            {
                var key = (entry.Subtest ?? string.Empty).Trim().ToLowerInvariant();
                if (key.Length == 0 || string.IsNullOrWhiteSpace(entry.Pattern))
                {
                    continue;
                }

                if (!map.TryGetValue(key, out var list))
                {
                    map[key] = list = [];
                }

                if (list.Count < 3 && !list.Contains(entry.Pattern, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(entry.Pattern.Trim());
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Weak areas are an enhancement of the counts, never a reason to lose them.
            map.Clear();
        }

        return map;
    }

    private static IReadOnlyList<string> WeakFor(IReadOnlyDictionary<string, List<string>> map, string subtest)
        => map.TryGetValue(subtest, out var list) ? list : Array.Empty<string>();

    private static string TrendOf(int? latest, int? previous)
    {
        if (latest is null || previous is null)
        {
            return "not_enough_data";
        }

        return latest > previous ? "improving" : latest < previous ? "declining" : "steady";
    }

    // ── Listening and Reading: the paper attempts, deterministically marked ──────────────────────

    private async Task<StudyPlanSubtestProgress> ObjectiveProgressAsync(
        string userId,
        string subtest,
        string label,
        int? target,
        IReadOnlyDictionary<string, List<string>> weakPatterns,
        CancellationToken ct)
    {
        // Status 0 is "in progress"; 1 is "submitted". Anything else (expired, abandoned) was started and not finished. Only a FULL
        // 42-question paper is a test: a drill, a part practice or an error-bank round never counts as one (the server scales a
        // score only for a full paper with an approved conversion, so a partial attempt has none).
        List<(int Status, int Max, int? Scaled, DateTimeOffset? SubmittedAt)> rows;
        if (subtest == "listening")
        {
            rows = (await db.ListeningAttempts.AsNoTracking()
                    .Where(a => a.UserId == userId)
                    .Select(a => new { Status = (int)a.Status, a.MaxRawScore, a.ScaledScore, a.SubmittedAt })
                    .ToListAsync(ct))
                .Select(a => (a.Status, a.MaxRawScore, a.ScaledScore, a.SubmittedAt))
                .ToList();
        }
        else
        {
            rows = (await db.ReadingAttempts.AsNoTracking()
                    .Where(a => a.UserId == userId)
                    .Select(a => new { Status = (int)a.Status, a.MaxRawScore, a.ScaledScore, a.SubmittedAt })
                    .ToListAsync(ct))
                .Select(a => (a.Status, a.MaxRawScore, a.ScaledScore, a.SubmittedAt))
                .ToList();
        }

        var attempted = rows.Count(r => r.Max == OetScoring.ListeningReadingRawMax || r.Status == 0);
        var completed = rows.Where(r => r.Status == 1 && r.Max == OetScoring.ListeningReadingRawMax).ToList();
        var graded = completed
            .Where(r => r.Scaled is not null && r.SubmittedAt is not null)
            .OrderByDescending(r => r.SubmittedAt)
            .ToList();
        var latest = graded.Count > 0 ? graded[0] : default;
        var previous = graded.Count > 1 ? graded[1] : default;
        int? latestScore = graded.Count > 0 ? latest.Scaled : null;
        int? previousScore = graded.Count > 1 ? previous.Scaled : null;

        return new StudyPlanSubtestProgress(
            subtest,
            label,
            attempted,
            completed.Count,
            graded.Count,
            completed.Count - graded.Count,
            0,
            latestScore,
            latestScore is { } l ? $"{l}/500" : null,
            graded.Count > 0 ? latest.SubmittedAt : null,
            previousScore,
            previousScore is { } p ? $"{p}/500" : null,
            TrendOf(latestScore, previousScore),
            target,
            WeakFor(weakPatterns, subtest),
            $"Your submitted full {label} papers (42 questions); a drill or part practice is not counted as a test.");
    }

    // ── Writing: released graded letters only ────────────────────────────────────────────────────

    private async Task<StudyPlanSubtestProgress> WritingProgressAsync(
        string userId,
        int? target,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var submissions = await db.WritingSubmissions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .Select(s => new { s.Id, s.Status })
            .ToListAsync(ct);

        // A letter still inside its release window never moves a score, a trend or a weak area early.
        var released = await WritingResultRelease.ReleasedSubmissionsAsync(db, userId, now, ct);
        var grades = await db.WritingGrades.AsNoTracking()
            .Join(released, g => g.SubmissionId, s => s.Id, (g, s) => g)
            .OrderByDescending(g => g.GradedAt)
            .Take(60)
            .ToListAsync(ct);

        // One result per letter (an appeal adds a newer grade for the same letter): the newest wins.
        var perLetter = grades
            .GroupBy(g => g.SubmissionId)
            .Select(group => group.OrderByDescending(g => g.GradedAt).First())
            .OrderByDescending(g => g.GradedAt)
            .ToList();

        var failed = submissions.Count(s => s.Status == WritingSubmissionStatuses.Failed);
        var gradedCount = perLetter.Count;
        var latest = perLetter.Count > 0 ? perLetter[0] : null;
        var previous = perLetter.Count > 1 ? perLetter[1] : null;

        var weak = new List<string>();
        if (latest is not null)
        {
            var scores = new[] { latest.C1Purpose, latest.C2Content, latest.C3Conciseness, latest.C4Genre, latest.C5Organisation, latest.C6Language };
            weak = WritingCriteria
                .Select((criterion, index) => (criterion.Name, Ratio: criterion.Max == 0 ? 1d : (double)scores[index] / criterion.Max))
                .Where(c => c.Ratio < 0.7)
                .OrderBy(c => c.Ratio)
                .Take(3)
                .Select(c => c.Name)
                .ToList();
        }

        return new StudyPlanSubtestProgress(
            "writing",
            "Writing",
            submissions.Count,
            submissions.Count,
            gradedCount,
            Math.Max(0, submissions.Count - gradedCount - failed),
            failed,
            null,
            latest?.BandLabel,
            latest?.GradedAt,
            null,
            previous?.BandLabel,
            TrendOf(latest?.EstimatedBand, previous?.EstimatedBand),
            target,
            weak,
            "Your submitted letters; only letters whose result has been released are scored.");
    }

    // ── Speaking: the same results the History page shows ────────────────────────────────────────

    private async Task<StudyPlanSubtestProgress> SpeakingProgressAsync(
        string userId,
        int? target,
        IReadOnlyDictionary<string, List<string>> weakPatterns,
        CancellationToken ct)
    {
        var history = await attemptHistory.GetHistoryAsync(userId, 200, "speaking", ct);
        var items = history.Items
            .Where(i => string.Equals(i.Subtest, "speaking", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // "ended" (cancelled / expired unstarted) and "in_progress" attempts were started, not completed.
        var completed = items.Where(i => string.Equals(i.Status, "completed", StringComparison.OrdinalIgnoreCase)).ToList();
        var scored = completed
            .Select(i => (Item: i, Score: ParseScore(i.ResultLabel)))
            .Where(x => x.Score is not null)
            .OrderByDescending(x => x.Item.SubmittedAt ?? x.Item.StartedAt)
            .ToList();
        var failed = completed.Count(i => i.ResultLabel is { } l && l.StartsWith("Grading didn't finish", StringComparison.OrdinalIgnoreCase));
        var latest = scored.Count > 0 ? scored[0] : default;
        var previous = scored.Count > 1 ? scored[1] : default;
        int? latestScore = scored.Count > 0 ? latest.Score : null;
        int? previousScore = scored.Count > 1 ? previous.Score : null;

        return new StudyPlanSubtestProgress(
            "speaking",
            "Speaking",
            items.Count,
            completed.Count,
            scored.Count,
            Math.Max(0, completed.Count - scored.Count - failed),
            failed,
            latestScore,
            latestScore is { } l2 ? $"{l2}/500" : null,
            scored.Count > 0 ? latest.Item.SubmittedAt ?? latest.Item.StartedAt : null,
            previousScore,
            previousScore is { } p2 ? $"{p2}/500" : null,
            TrendOf(latestScore, previousScore),
            target,
            WeakFor(weakPatterns, "speaking"),
            "Your finished Speaking cards and mock exams with a recorded score.");
    }

    private static int? ParseScore(string? resultLabel)
    {
        if (string.IsNullOrWhiteSpace(resultLabel))
        {
            return null;
        }

        var match = ScoreOutOf500.Match(resultLabel);
        return match.Success && int.TryParse(match.Groups[1].Value, out var score) ? score : null;
    }
}
