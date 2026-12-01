using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Companion;
using OetLearner.Api.Services.Listening;
using OetLearner.Api.Services.Reading;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.Performance;

public interface ILearnerPerformanceService
{
    /// <param name="clientTimeZone">The browser's IANA zone; only used to capture the learner's zone once (see the streak service).</param>
    Task<LearnerPerformance> GetAsync(string userId, string? clientTimeZone, CancellationToken ct);

    /// <summary>Ids of the learner's submitted Listening or Reading papers that are not results (nothing answered), under the
    /// same rule and admin switch as <see cref="GetAsync"/>.</summary>
    Task<IReadOnlySet<string>> GetUncountedBlankAttemptIdsAsync(string userId, string subtest, CancellationToken ct);
}

/// <summary>
/// THE single source of truth for what a learner has really done and scored. The Dashboard summary, the Progress page, the
/// Readiness page, the Study Plan summary and Sami all read this one object, so they can never disagree.
///
/// Every number is counted from the authoritative attempt and result records and computed on every read (nothing here is
/// cached or snapshotted), so a newly graded assessment is visible everywhere the moment it exists. Rules:
///  - A Listening / Reading TEST is a submitted 42-question paper. A Part A / B / C practice is kept apart and shown with its
///    own raw denominator; a part practice never counts as, or is converted into, a 0-500 test result.
///  - A result is VALID only when a real scaled score exists behind an approved conversion (or, for Writing, a released,
///    candidate-visible numeric score). A missing score is "pending", never a score of 0.
///  - A Listening / Reading paper submitted with nothing answered was opened, not sat: it counts as started only
///    (owner, 30 Nov 2026; those blanks were most of the "0/500" results).
///  - The learner's target is the one saved in Goals. There is no fixed 70% or any other default target.
/// </summary>
public sealed class LearnerPerformanceService(
    LearnerDbContext db,
    ILearnerAttemptHistoryService attemptHistory,
    IErrorDnaService errorDna,
    ILearnerStreakService streaks,
    TimeProvider clock) : ILearnerPerformanceService
{
    private const int RecentCount = 5;
    private const string LowConfidenceFlag = "low";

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

    private static readonly string[] PartCodes = ["A", "B", "C"];

    public async Task<LearnerPerformance> GetAsync(string userId, string? clientTimeZone, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var goal = await db.Goals.AsNoTracking().FirstOrDefaultAsync(g => g.UserId == userId, ct);
        var weak = await LoadWeakPatternsAsync(userId, ct);

        var listening = await ObjectiveAsync(userId, "listening", "Listening", goal?.TargetListeningScore, weak, ct);
        var reading = await ObjectiveAsync(userId, "reading", "Reading", goal?.TargetReadingScore, weak, ct);
        var writing = await WritingAsync(userId, goal?.TargetWritingScore, now, ct);
        var speaking = await SpeakingAsync(userId, goal?.TargetSpeakingScore, weak, ct);
        SubtestPerformance[] subtests = [listening, reading, writing, speaking];

        var streak = await streaks.GetAsync(userId, clientTimeZone, ct);
        var today = DateOnly.ParseExact(streak.Today, "yyyy-MM-dd", CultureInfo.InvariantCulture);

        // The "+3 months" date stamped at onboarding is a placeholder the learner never chose: it is not their exam date.
        var examDateConfirmed = goal is { TargetExamDateSetByUser: true, TargetExamDate: not null };
        DateOnly? examDate = examDateConfirmed ? goal!.TargetExamDate : null;
        int? daysToExam = examDate is { } date && date >= today ? date.DayNumber - today.DayNumber : null;
        int? availability = goal is { StudyHoursPerWeek: > 0 } ? goal.StudyHoursPerWeek : null;

        return new LearnerPerformance(
            subtests,
            Summarise(subtests),
            streak,
            WeeklyStudyRecommendation.Build(availability, today, examDate, examDateConfirmed, subtests),
            examDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            daysToExam,
            examDateConfirmed,
            now);
    }

    // ── Shared composition ───────────────────────────────────────────────────────────────────────

    private static int? NormaliseTarget(int? target) => target is > 0 ? target : null;

    private static (string Status, string Label) StatusOf(int? target, IReadOnlyList<PerformanceResult> validNewestFirst)
    {
        // A low-confidence result is shown in the list but never decides the status on its own.
        var basis = validNewestFirst.FirstOrDefault(r => !r.LowConfidence);
        if (basis is null)
        {
            return (PerformanceStatus.InsufficientEvidence, PerformanceStatus.LabelOf(PerformanceStatus.InsufficientEvidence));
        }

        if (target is null)
        {
            return (PerformanceStatus.NoTarget, PerformanceStatus.LabelOf(PerformanceStatus.NoTarget));
        }

        var status = basis.Score >= target ? PerformanceStatus.TargetMet : PerformanceStatus.BelowTarget;
        return (status, PerformanceStatus.LabelOf(status));
    }

    private static string TrendOf(IReadOnlyList<PerformanceResult> validNewestFirst)
    {
        if (validNewestFirst.Count < 2)
        {
            return "not_enough_data";
        }

        var latest = validNewestFirst[0].Score;
        var previous = validNewestFirst[1].Score;
        return latest > previous ? "improving" : latest < previous ? "declining" : "steady";
    }

    private static SubtestPerformance Compose(
        string subtest,
        string label,
        int started,
        int completed,
        int failed,
        IReadOnlyList<PerformanceResult> validNewestFirst,
        int? target,
        bool provisional,
        IReadOnlyList<PartPracticeSummary> parts,
        IReadOnlyList<string> weakAreas,
        string source)
    {
        var normalisedTarget = NormaliseTarget(target);
        var (status, statusLabel) = StatusOf(normalisedTarget, validNewestFirst);
        return new SubtestPerformance(
            subtest,
            label,
            started,
            completed,
            validNewestFirst.Count,
            Math.Max(0, completed - validNewestFirst.Count - failed),
            failed,
            validNewestFirst.Take(RecentCount).ToList(),
            validNewestFirst.Count > 0 ? validNewestFirst[0] : null,
            validNewestFirst.OrderByDescending(r => r.Score).ThenByDescending(r => r.At).FirstOrDefault(),
            normalisedTarget,
            status,
            statusLabel,
            TrendOf(validNewestFirst),
            provisional,
            parts,
            weakAreas,
            source,
            $"/{subtest}");
    }

    private static ReadinessSummary Summarise(IReadOnlyList<SubtestPerformance> subtests)
    {
        var met = subtests.Count(s => s.Status == PerformanceStatus.TargetMet);
        var below = subtests.Where(s => s.Status == PerformanceStatus.BelowTarget).ToList();
        var noTarget = subtests.Count(s => s.Status == PerformanceStatus.NoTarget);
        var insufficient = subtests.Count(s => s.Status == PerformanceStatus.InsufficientEvidence);
        var evidenced = met + below.Count;

        var weakest = below
            .OrderByDescending(s => (s.Target ?? 0) - (s.Recent.FirstOrDefault(r => !r.LowConfidence)?.Score ?? 0))
            .Select(s => s.Label)
            .FirstOrDefault();

        string status;
        string headline;
        if (below.Count > 0)
        {
            status = PerformanceStatus.BelowTarget;
            headline = $"Below target in {JoinNames(below.Select(s => s.Label).ToList())}.";
        }
        else if (met == subtests.Count)
        {
            status = PerformanceStatus.TargetMet;
            headline = "Target met in all four sub-tests.";
        }
        else
        {
            status = PerformanceStatus.InsufficientEvidence;
            headline = evidenced == 0
                ? "Complete a full test in each sub-test to see where you stand against your targets."
                : $"{evidenced} of 4 sub-tests have a scored result and a target. Complete the rest to see the full picture.";
        }

        return new ReadinessSummary(status, PerformanceStatus.LabelOf(status), headline, evidenced, met, below.Count, insufficient, noTarget, weakest);
    }

    private static string JoinNames(IReadOnlyList<string> names) => names.Count switch
    {
        0 => string.Empty,
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1],
    };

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
            // Weak areas enrich the counts; they are never a reason to lose them.
            map.Clear();
        }

        return map;
    }

    private static IReadOnlyList<string> WeakFor(IReadOnlyDictionary<string, List<string>> map, string subtest)
        => map.TryGetValue(subtest, out var list) ? list : Array.Empty<string>();

    // ── Listening and Reading: the paper attempts, deterministically marked ──────────────────────

    public async Task<IReadOnlySet<string>> GetUncountedBlankAttemptIdsAsync(string userId, string subtest, CancellationToken ct)
    {
        if (Tunables.PerformanceCountBlankPapers.Value) return new HashSet<string>();
        var rows = subtest == "listening" ? await ListeningRowsAsync(userId, ct) : await ReadingRowsAsync(userId, ct);
        return rows.Where(r => r.Submitted && r.Blank).Select(r => r.Id).ToHashSet();
    }

    private sealed record ObjectiveRow(
        string Id,
        string PaperId,
        string Title,
        bool Submitted,
        int Max,
        int? Raw,
        int? Scaled,
        string? VersionKey,
        bool? Passed,
        string? Grade,
        bool NeedsReview,
        DateTimeOffset? SubmittedAt,
        bool IsPart,
        string? PartCode,
        string Href,
        bool Blank = false);

    private async Task<SubtestPerformance> ObjectiveAsync(
        string userId,
        string subtest,
        string label,
        int? target,
        IReadOnlyDictionary<string, List<string>> weak,
        CancellationToken ct)
    {
        var rows = subtest == "listening"
            ? await ListeningRowsAsync(userId, ct)
            : await ReadingRowsAsync(userId, ct);
        rows.AddRange(await LegacyRowsAsync(userId, subtest, ct));

        // A TEST is a full 42-question paper; a Part A/B/C practice or a drill is a different kind of evidence.
        var fullTests = rows.Where(r => !r.IsPart && r.Max == OetScoring.ListeningReadingRawMax).ToList();
        var countBlank = Tunables.PerformanceCountBlankPapers.Value;
        var completed = fullTests.Where(r => r.Submitted && (countBlank || !r.Blank)).ToList();

        // Valid = a real scaled score behind an approved conversion and not waiting on an admin review.
        var valid = completed
            .Where(r => r.Scaled.HasValue
                && !r.NeedsReview
                && !string.IsNullOrWhiteSpace(r.VersionKey)
                && r.Passed.HasValue
                && r.SubmittedAt.HasValue)
            .OrderByDescending(r => r.SubmittedAt)
            .Select(r => new PerformanceResult(
                r.Id,
                r.Title,
                r.SubmittedAt!.Value,
                r.Scaled!.Value,
                $"{r.Scaled.Value}/{OetScoring.ScaledMax}",
                string.IsNullOrWhiteSpace(r.Grade) ? OetScoring.OetGradeLetterFromScaled(r.Scaled.Value) : r.Grade,
                r.Raw is { } raw ? $"{raw}/{r.Max}" : null,
                null,
                r.Href,
                false))
            .ToList();

        var parts = PartCodes
            .Select(code =>
            {
                var done = rows
                    .Where(r => r.IsPart && r.Submitted && (countBlank || !r.Blank) && r.SubmittedAt.HasValue
                        && string.Equals(r.PartCode, code, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(r => r.SubmittedAt)
                    .ToList();
                var recent = done
                    .Where(r => r.Raw.HasValue && r.Max > 0)
                    .Take(RecentCount)
                    .Select(r => new PartPracticeResult(r.Id, r.Title, r.SubmittedAt!.Value, r.Raw!.Value, r.Max, $"{r.Raw.Value}/{r.Max}", r.Href))
                    .ToList();
                return new PartPracticeSummary(code, $"Part {code}", done.Count, recent);
            })
            .ToList();

        return Compose(
            subtest,
            label,
            fullTests.Count,
            completed.Count,
            0,
            valid,
            target,
            false,
            parts,
            WeakFor(weak, subtest),
            $"Your submitted full {label} papers (42 questions). Part A, B and C practice is listed separately with its own marks and is never converted to a 0-500 result."
                + (countBlank ? string.Empty : " A paper submitted with nothing answered is not counted."));
    }

    private async Task<List<ObjectiveRow>> ListeningRowsAsync(string userId, CancellationToken ct)
    {
        var attempts = await db.ListeningAttempts.AsNoTracking()
            .Where(a => a.UserId == userId)
            .Select(a => new
            {
                a.Id,
                a.PaperId,
                Status = (int)a.Status,
                a.MaxRawScore,
                a.RawScore,
                a.ScaledScore,
                a.ScoreConversionTableVersionKey,
                a.ScoreConversionPassed,
                a.ScoreConversionGrade,
                a.RequiresAdminReview,
                a.SubmittedAt,
                a.ScopeJson,
                Answered = a.Answers.Any(x => x.UserAnswerJson != "" && x.UserAnswerJson != "\"\""
                    && x.UserAnswerJson != "null" && x.UserAnswerJson != "[]"),
            })
            .ToListAsync(ct);
        var titles = await PaperTitlesAsync(attempts.Select(a => a.PaperId), ct);

        return attempts
            .Select(a =>
            {
                var scope = ListeningAttemptScope.ReadPartPractice(a.ScopeJson);
                return new ObjectiveRow(
                    a.Id,
                    a.PaperId,
                    titles.GetValueOrDefault(a.PaperId) ?? "Listening paper",
                    a.Status == (int)ListeningAttemptStatus.Submitted,
                    a.MaxRawScore,
                    a.RawScore,
                    a.ScaledScore,
                    a.ScoreConversionTableVersionKey,
                    a.ScoreConversionPassed,
                    a.ScoreConversionGrade,
                    a.RequiresAdminReview,
                    a.SubmittedAt,
                    scope.IsPartPractice,
                    scope.IsValid ? scope.PartCode : null,
                    $"/listening/results/{Uri.EscapeDataString(a.Id)}",
                    !a.Answered && a.RawScore.GetValueOrDefault() == 0);
            })
            .ToList();
    }

    private async Task<List<ObjectiveRow>> ReadingRowsAsync(string userId, CancellationToken ct)
    {
        var attempts = await db.ReadingAttempts.AsNoTracking()
            .Where(a => a.UserId == userId)
            .Select(a => new
            {
                a.Id,
                a.PaperId,
                Status = (int)a.Status,
                a.MaxRawScore,
                a.RawScore,
                a.ScaledScore,
                a.ScoreOverrideRaw,
                a.ScoreOverrideScaled,
                a.ScoreConversionTableVersionKey,
                a.ScoreConversionPassed,
                a.ScoreConversionGrade,
                a.RequiresAdminReview,
                a.SubmittedAt,
                a.ScopeJson,
                Answered = a.Answers.Any(x => x.UserAnswerJson != "" && x.UserAnswerJson != "\"\""
                    && x.UserAnswerJson != "null" && x.UserAnswerJson != "[]"),
            })
            .ToListAsync(ct);
        var titles = await PaperTitlesAsync(attempts.Select(a => a.PaperId), ct);

        return attempts
            .Select(a =>
            {
                var scope = ReadingAttemptScope.FromJson(a.ScopeJson);
                // A tutor / admin override takes display precedence over the machine-graded score, as everywhere else.
                var overridden = a.ScoreOverrideRaw.HasValue || a.ScoreOverrideScaled.HasValue;
                return new ObjectiveRow(
                    a.Id,
                    a.PaperId,
                    titles.GetValueOrDefault(a.PaperId) ?? "Reading paper",
                    a.Status == (int)ReadingAttemptStatus.Submitted,
                    a.MaxRawScore,
                    overridden ? a.ScoreOverrideRaw : a.RawScore,
                    overridden ? a.ScoreOverrideScaled : a.ScaledScore,
                    a.ScoreConversionTableVersionKey,
                    a.ScoreConversionPassed,
                    a.ScoreConversionGrade,
                    a.RequiresAdminReview,
                    a.SubmittedAt,
                    scope.IsPartPractice,
                    scope.PartCode,
                    $"/reading/results/{Uri.EscapeDataString(a.Id)}",
                    // A tutor / admin override is a real score even with no answers on file.
                    !a.Answered && !overridden && a.RawScore.GetValueOrDefault() == 0);
            })
            .ToList();
    }

    /// <summary>Older generic attempts and their evaluations: a result stays visible only when it was a full 42-question paper.</summary>
    private async Task<List<ObjectiveRow>> LegacyRowsAsync(string userId, string subtest, CancellationToken ct)
    {
        var attempts = await db.Attempts.AsNoTracking()
            .Where(a => a.UserId == userId && a.State == AttemptState.Completed && a.SubtestCode.ToLower() == subtest)
            .Select(a => new { a.Id, a.ContentId, a.SubmittedAt })
            .ToListAsync(ct);
        if (attempts.Count == 0)
        {
            return [];
        }

        var ids = attempts.Select(a => a.Id).ToList();
        var evaluations = (await db.Evaluations.AsNoTracking()
                .Where(e => ids.Contains(e.AttemptId) && e.State == AsyncState.Completed)
                .Select(e => new
                {
                    e.AttemptId,
                    e.ScoreRange,
                    e.MaxRawScore,
                    e.RawScore,
                    e.ScaledScore,
                    e.ScoreConversionTableVersionKey,
                    e.ScoreConversionPassed,
                    e.ScoreConversionGrade,
                    e.GeneratedAt,
                })
                .ToListAsync(ct))
            .GroupBy(e => e.AttemptId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.GeneratedAt).First());

        var contentIds = attempts.Select(a => a.ContentId).Distinct().ToList();
        var titles = await db.ContentItems.AsNoTracking()
            .Where(c => contentIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Title })
            .ToDictionaryAsync(c => c.Id, c => c.Title, ct);

        var rows = new List<ObjectiveRow>();
        foreach (var attempt in attempts)
        {
            if (!evaluations.TryGetValue(attempt.Id, out var evaluation))
            {
                continue;
            }

            var isFullPaper = evaluation.MaxRawScore == OetScoring.ListeningReadingRawMax
                || HasCanonicalRawMaximum(evaluation.ScoreRange);
            if (!isFullPaper)
            {
                continue;
            }

            rows.Add(new ObjectiveRow(
                attempt.Id,
                attempt.ContentId,
                titles.GetValueOrDefault(attempt.ContentId) ?? $"{subtest} paper",
                true,
                OetScoring.ListeningReadingRawMax,
                evaluation.RawScore,
                evaluation.ScaledScore,
                evaluation.ScoreConversionTableVersionKey,
                evaluation.ScoreConversionPassed,
                evaluation.ScoreConversionGrade,
                false,
                attempt.SubmittedAt ?? evaluation.GeneratedAt,
                false,
                null,
                $"/{subtest}/paper/{Uri.EscapeDataString(attempt.ContentId)}?attemptId={Uri.EscapeDataString(attempt.Id)}"));
        }

        return rows;
    }

    private static bool HasCanonicalRawMaximum(string? scoreRange)
    {
        if (string.IsNullOrWhiteSpace(scoreRange))
        {
            return false;
        }

        var rawSegment = scoreRange.Split('•', 2, StringSplitOptions.TrimEntries)[0];
        return rawSegment.EndsWith("/ 42", StringComparison.Ordinal) || rawSegment.EndsWith("/42", StringComparison.Ordinal);
    }

    private async Task<Dictionary<string, string>> PaperTitlesAsync(IEnumerable<string> paperIds, CancellationToken ct)
    {
        var ids = paperIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return await db.ContentPapers.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Title })
            .ToDictionaryAsync(p => p.Id, p => p.Title, StringComparer.Ordinal, ct);
    }

    // ── Writing: released, scored letters only ───────────────────────────────────────────────────

    private async Task<SubtestPerformance> WritingAsync(string userId, int? target, DateTimeOffset now, CancellationToken ct)
    {
        var submissions = await db.WritingSubmissions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .Select(s => new { s.Id, s.ScenarioId, s.Status, s.SubmittedAt })
            .ToListAsync(ct);

        // A letter still inside its release window never moves a score, a trend or a weak area early.
        var released = await WritingResultRelease.ReleasedSubmissionsAsync(db, userId, now, ct);
        var grades = await db.WritingGrades.AsNoTracking()
            .Join(released, g => g.SubmissionId, s => s.Id, (g, s) => g)
            .OrderByDescending(g => g.GradedAt)
            .Take(200)
            .ToListAsync(ct);

        // One result per letter (an appeal adds a newer grade for the same letter): the newest wins.
        var perLetter = grades
            .GroupBy(g => g.SubmissionId)
            .Select(group => group.OrderByDescending(g => g.GradedAt).First())
            .OrderByDescending(g => g.GradedAt)
            .ToList();

        // The candidate-visible numeric score lives on the assessment report; the grade row only keeps the criteria and the band.
        var letterIds = perLetter.Select(g => g.SubmissionId).ToList();
        var scaledByLetter = new Dictionary<Guid, int>();
        if (letterIds.Count > 0)
        {
            var reports = await db.WritingAssessmentReportsV11.AsNoTracking()
                .Where(r => letterIds.Contains(r.SubmissionId))
                .Select(r => new { r.SubmissionId, r.Status, r.CandidateReportVisible, r.CandidateNumericScoreEnabled, r.EstimatedPracticeScore })
                .ToListAsync(ct);
            foreach (var report in reports)
            {
                if (report.Status == WritingAssessmentV11Status.CandidateReady
                    && report.CandidateReportVisible
                    && report.CandidateNumericScoreEnabled
                    && report.EstimatedPracticeScore is { } estimated)
                {
                    scaledByLetter[report.SubmissionId] = OetScoring.OetReportedScaledScore(estimated);
                }
            }
        }

        var submittedAtById = submissions.ToDictionary(s => s.Id, s => s.SubmittedAt);
        var scenarioIds = submissions.Select(s => s.ScenarioId).Distinct().ToList();
        var scenarioById = submissions.ToDictionary(s => s.Id, s => s.ScenarioId);
        var titles = scenarioIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.WritingScenarios.AsNoTracking()
                .Where(s => scenarioIds.Contains(s.Id))
                .Select(s => new { s.Id, s.Title })
                .ToDictionaryAsync(s => s.Id, s => s.Title, ct);

        var valid = perLetter
            .Where(g => scaledByLetter.ContainsKey(g.SubmissionId)
                && submittedAtById.ContainsKey(g.SubmissionId))
            .Select(g =>
            {
                var scaled = scaledByLetter[g.SubmissionId];
                var title = scenarioById.TryGetValue(g.SubmissionId, out var scenarioId) && titles.TryGetValue(scenarioId, out var t)
                    ? t
                    : "Writing letter";
                return new PerformanceResult(
                    g.SubmissionId.ToString(),
                    title,
                    submittedAtById[g.SubmissionId],
                    scaled,
                    $"{scaled}/{OetScoring.ScaledMax}",
                    OetScoring.OetGradeLetterFromScaled(scaled),
                    $"{g.RawTotal}/38",
                    null,
                    $"/writing/submissions/{g.SubmissionId}/results",
                    string.Equals(g.ConfidenceFlag, LowConfidenceFlag, StringComparison.OrdinalIgnoreCase));
            })
            .OrderByDescending(r => r.At)
            .ToList();

        var weak = new List<string>();
        var latestGrade = perLetter.FirstOrDefault();
        if (latestGrade is not null)
        {
            var scores = new[] { latestGrade.C1Purpose, latestGrade.C2Content, latestGrade.C3Conciseness, latestGrade.C4Genre, latestGrade.C5Organisation, latestGrade.C6Language };
            weak = WritingCriteria
                .Select((criterion, index) => (criterion.Name, Ratio: criterion.Max == 0 ? 1d : (double)scores[index] / criterion.Max))
                .Where(c => c.Ratio < 0.7)
                .OrderBy(c => c.Ratio)
                .Take(3)
                .Select(c => c.Name)
                .ToList();
        }

        var failed = submissions.Count(s => s.Status == WritingSubmissionStatuses.Failed);
        return Compose(
            "writing",
            "Writing",
            submissions.Count,
            submissions.Count,
            failed,
            valid,
            target,
            false,
            [],
            weak,
            "Your submitted letters; only letters whose result has been released and carries a score are counted as results.");
    }

    // ── Speaking: the same results the History page shows ────────────────────────────────────────

    private async Task<SubtestPerformance> SpeakingAsync(
        string userId,
        int? target,
        IReadOnlyDictionary<string, List<string>> weak,
        CancellationToken ct)
    {
        var history = await attemptHistory.GetHistoryAsync(userId, 200, "speaking", ct);
        var items = history.Items
            .Where(i => string.Equals(i.Subtest, "speaking", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // "ended" (cancelled / expired unstarted) and "in_progress" attempts were started, not completed.
        var completed = items.Where(i => string.Equals(i.Status, "completed", StringComparison.OrdinalIgnoreCase)).ToList();
        var valid = completed
            .Select(i => (Item: i, Score: ParseScore(i.ResultLabel)))
            .Where(x => x.Score is not null)
            .OrderByDescending(x => x.Item.SubmittedAt ?? x.Item.StartedAt)
            .Select(x => new PerformanceResult(
                x.Item.AttemptId,
                x.Item.Title,
                x.Item.SubmittedAt ?? x.Item.StartedAt,
                x.Score!.Value,
                $"{x.Score.Value}/{OetScoring.ScaledMax}",
                x.Item.Grade ?? OetScoring.OetGradeLetterFromScaled(x.Score.Value),
                null,
                "Provisional",
                x.Item.Route,
                false))
            .ToList();
        var failed = completed.Count(i => i.ResultLabel is { } l && l.StartsWith("Grading didn't finish", StringComparison.OrdinalIgnoreCase));

        return Compose(
            "speaking",
            "Speaking",
            items.Count,
            completed.Count,
            failed,
            valid,
            target,
            true,
            [],
            WeakFor(weak, "speaking"),
            "Your finished Speaking cards and mock exams with a recorded score. Speaking scores are provisional estimates.");
    }

    private static int? ParseScore(string? resultLabel)
    {
        if (string.IsNullOrWhiteSpace(resultLabel))
        {
            return null;
        }

        var match = ScoreOutOf500.Match(resultLabel);
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var score) ? score : null;
    }
}
