using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Reading;

public sealed record ReadingRemarkException(string AttemptId, string Reason, string? Detail);

public sealed record ReadingRemarkReport(
    int Candidates,
    int Remarked,
    int Unchanged,
    int Skipped,
    int Failed,
    IReadOnlyList<ReadingRemarkException>? Exceptions = null);

public sealed record ReadingRemarkedAttempt(
    string AttemptId,
    DateTimeOffset At,
    int? RawBefore,
    int? RawAfter,
    int? ScaledBefore,
    int? ScaledAfter,
    int Answers);

/// <summary>What is left to re-mark and what has been, read from the live data and the audit trail.</summary>
public sealed record ReadingRemarkStatus(
    DateTimeOffset GeneratedAt,
    int QuestionsWithAlternatives,
    int OutstandingAnswers,
    int OutstandingAttempts,
    int OverriddenAttempts,
    int RemarkedAttempts,
    int RemarkedMarks,
    IReadOnlyList<ReadingRemarkedAttempt> Remarked,
    IReadOnlyList<string> OutstandingAttemptIds);

/// <summary>
/// Re-marks Reading attempts that lost a mark for an answer equal to one of the question's authored accepted answers, now that
/// authored alternatives always earn credit (owner decision 23 Oct 2026, as in Listening).
///
/// Controlled: each attempt is re-marked by the real grader inside one transaction and is kept only when the ONLY difference is
/// the candidate answers going from incorrect to correct and the raw score rising by exactly those marks. Any other change
/// (another answer, a question that left the paper, a different raw total) rolls the attempt back untouched and lists it as an
/// exception for an administrator. A score the learner's admin overrode by hand is never touched. Every kept change is one
/// audit event naming each answer (question, the learner's words, before, after) and the raw and scaled score before and after,
/// so the original marking history stays readable and the change is reversible. Idempotent: a re-marked answer no longer matches.
/// </summary>
public static class ReadingAuthoredVariantRemark
{
    internal const string Action = "reading.marking.authored_variant_remark";

    private sealed record Candidate(string QuestionId, string UserAnswer);

    private sealed record AnswerState(string QuestionId, bool? IsCorrect, int Points);

    private sealed record OpenAttempt(string Id, bool Overridden);

    public static async Task<ReadingRemarkReport> RunAsync(
        LearnerDbContext db,
        IReadingGradingService grader,
        string actorId,
        ILogger logger,
        CancellationToken ct)
    {
        var (_, candidatesByAttempt) = await FindCandidatesAsync(db, ct);
        if (candidatesByAttempt.Count == 0) return new ReadingRemarkReport(0, 0, 0, 0, 0);

        var attemptIds = candidatesByAttempt.Keys.ToList();
        var attempts = await db.ReadingAttempts.AsNoTracking()
            .Where(a => attemptIds.Contains(a.Id) && a.Status == ReadingAttemptStatus.Submitted)
            .Select(a => new
            {
                a.Id,
                a.PaperId,
                a.PaperRevisionId,
                a.RawScore,
                a.ScaledScore,
                a.ScoreOverrideRaw,
                a.ScoreOverrideScaled,
            })
            .ToListAsync(ct);

        var exceptions = new List<ReadingRemarkException>();
        int remarked = 0, unchanged = 0, skipped = 0, failed = 0;
        foreach (var attempt in attempts)
        {
            ct.ThrowIfCancellationRequested();
            if (attempt.ScoreOverrideRaw.HasValue || attempt.ScoreOverrideScaled.HasValue)
            {
                skipped++;
                exceptions.Add(new ReadingRemarkException(attempt.Id, "score_overridden_by_admin", "An administrator set this score by hand; it is never changed automatically."));
                continue;
            }

            if (attempt.RawScore is not int rawBefore)
            {
                skipped++;
                exceptions.Add(new ReadingRemarkException(attempt.Id, "attempt_not_scored", "The attempt has no stored raw score."));
                continue;
            }

            var candidates = candidatesByAttempt[attempt.Id];
            var candidateIds = candidates.Select(c => c.QuestionId).ToHashSet(StringComparer.Ordinal);
            try
            {
                db.ChangeTracker.Clear();
                var before = await ReadAnswersAsync(db, attempt.Id, ct);
                var currentRevision = await db.ContentPapers.AsNoTracking()
                    .Where(p => p.Id == attempt.PaperId)
                    .Select(p => p.PublishedRevisionId)
                    .SingleOrDefaultAsync(ct);
                // An attempt begun on an older published revision is refused by the plain re-grade ("held for controlled
                // re-marking"). Marking it against the question's own current key is allowed here only because the check
                // below proves nothing but the candidate answers changed.
                var revisionMoved = attempt.PaperRevisionId is not null
                    && !string.Equals(attempt.PaperRevisionId, currentRevision, StringComparison.Ordinal);

                await using var tx = await db.Database.BeginTransactionAsync(ct);
                ReadingGradingResult? result;
                if (!revisionMoved)
                {
                    result = await grader.RegradeSubmittedAsync(attempt.Id, ct);
                }
                else
                {
                    var anchor = candidateIds.First();
                    var key = await db.ReadingQuestions.AsNoTracking()
                        .Where(q => q.Id == anchor)
                        .Select(q => new { q.CorrectAnswerJson, q.AcceptedSynonymsJson })
                        .SingleAsync(ct);
                    result = await grader.RegradeSubmittedAsync(
                        attempt.Id,
                        anchor,
                        JsonSerializer.Serialize(new { correctAnswerJson = key.CorrectAnswerJson, acceptedSynonymsJson = key.AcceptedSynonymsJson }),
                        ct);
                }

                if (result is null)
                {
                    await tx.RollbackAsync(ct);
                    skipped++;
                    exceptions.Add(new ReadingRemarkException(attempt.Id, "attempt_not_submitted", null));
                    continue;
                }

                var after = await ReadAnswersAsync(db, attempt.Id, ct);
                var beforeBy = before.ToDictionary(a => a.QuestionId, StringComparer.Ordinal);
                var changes = after
                    .Where(a => !beforeBy.TryGetValue(a.QuestionId, out var b) || b.IsCorrect != a.IsCorrect || b.Points != a.Points)
                    .ToList();
                var pointsGained = changes.Sum(a => a.Points - (beforeBy.TryGetValue(a.QuestionId, out var b) ? b.Points : 0));
                var onlyCandidates = changes.All(a =>
                    candidateIds.Contains(a.QuestionId)
                    && beforeBy.TryGetValue(a.QuestionId, out var b)
                    && b.IsCorrect == false
                    && a.IsCorrect == true);

                if (changes.Count == 0 && result.RawScore == rawBefore)
                {
                    await tx.RollbackAsync(ct);
                    unchanged++;
                    continue;
                }

                if (!onlyCandidates || result.RawScore - rawBefore != pointsGained)
                {
                    await tx.RollbackAsync(ct);
                    db.ChangeTracker.Clear();
                    failed++;
                    exceptions.Add(new ReadingRemarkException(
                        attempt.Id,
                        "unrelated_change_blocked",
                        $"Re-marking would also change other marks (raw {rawBefore} -> {result.RawScore}; {changes.Count} answer(s) differ, {pointsGained} mark(s) gained). Nothing was changed; an administrator should review this attempt."));
                    continue;
                }

                var userWords = candidates.ToDictionary(c => c.QuestionId, c => c.UserAnswer, StringComparer.Ordinal);
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    OccurredAt = DateTimeOffset.UtcNow,
                    ActorId = actorId,
                    ActorName = "ReadingAuthoredVariantRemark",
                    Action = Action,
                    ResourceType = "ReadingAttempt",
                    ResourceId = attempt.Id,
                    Details = JsonSerializer.Serialize(new
                    {
                        reason = "Authored accepted answers now earn credit (owner decision 23 Oct 2026); only the listed answers changed, against the paper's own key.",
                        rawBefore,
                        rawAfter = result.RawScore,
                        scaledBefore = attempt.ScaledScore,
                        scaledAfter = result.ScaledScore,
                        revisionBypassed = revisionMoved,
                        answers = changes.Select(a => new
                        {
                            questionId = a.QuestionId,
                            learnerAnswer = userWords.GetValueOrDefault(a.QuestionId),
                            before = new { correct = false, points = beforeBy[a.QuestionId].Points },
                            after = new { correct = true, points = a.Points },
                        }),
                    }),
                });
                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                remarked++;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                exceptions.Add(new ReadingRemarkException(attempt.Id, "grading_failed", ex.Message.Length > 300 ? ex.Message[..300] : ex.Message));
                logger.LogWarning(ex, "{Event} attempt={AttemptId}", "reading.authored_variant_remark.failed", attempt.Id);
                db.ChangeTracker.Clear();
            }
        }

        return new ReadingRemarkReport(attempts.Count, remarked, unchanged, skipped, failed, exceptions);
    }

    /// <summary>The live picture: answers still marked wrong that equal an authored alternative, and the re-marks already done.</summary>
    public static async Task<ReadingRemarkStatus> BuildStatusAsync(LearnerDbContext db, CancellationToken ct)
    {
        var (alternatives, candidatesByAttempt) = await FindCandidatesAsync(db, ct);

        var attemptIds = candidatesByAttempt.Keys.ToList();
        var open = attemptIds.Count == 0
            ? new List<OpenAttempt>()
            : await db.ReadingAttempts.AsNoTracking()
                .Where(a => attemptIds.Contains(a.Id) && a.Status == ReadingAttemptStatus.Submitted)
                .Select(a => new OpenAttempt(a.Id, a.ScoreOverrideRaw != null || a.ScoreOverrideScaled != null))
                .ToListAsync(ct);

        var events = await db.AuditEvents.AsNoTracking()
            .Where(e => e.Action == Action)
            .OrderBy(e => e.OccurredAt)
            .Select(e => new { e.ResourceId, e.OccurredAt, e.Details })
            .ToListAsync(ct);
        var remarked = new List<ReadingRemarkedAttempt>(events.Count);
        foreach (var e in events)
        {
            int? rawBefore = null, rawAfter = null, scaledBefore = null, scaledAfter = null;
            var answers = 0;
            try
            {
                using var doc = JsonDocument.Parse(e.Details);
                var root = doc.RootElement;
                rawBefore = Int(root, "rawBefore");
                rawAfter = Int(root, "rawAfter");
                scaledBefore = Int(root, "scaledBefore");
                scaledAfter = Int(root, "scaledAfter");
                // Events written before the per-answer list existed: one mark per answer.
                answers = root.TryGetProperty("answers", out var list) && list.ValueKind == JsonValueKind.Array
                    ? list.GetArrayLength()
                    : Math.Max(0, (rawAfter ?? 0) - (rawBefore ?? 0));
            }
            catch (JsonException)
            {
                // A malformed detail still counts as one re-marked attempt.
            }

            remarked.Add(new ReadingRemarkedAttempt(e.ResourceId ?? string.Empty, e.OccurredAt, rawBefore, rawAfter, scaledBefore, scaledAfter, answers));
        }

        return new ReadingRemarkStatus(
            DateTimeOffset.UtcNow,
            alternatives.Count,
            open.Sum(a => candidatesByAttempt[a.Id].Count),
            open.Count,
            open.Count(a => a.Overridden),
            remarked.Count,
            remarked.Sum(r => r.Answers),
            remarked,
            open.Select(a => a.Id).ToList());
    }

    private static int? Int(JsonElement root, string name)
        => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;

    private static async Task<List<AnswerState>> ReadAnswersAsync(LearnerDbContext db, string attemptId, CancellationToken ct)
        => await db.ReadingAnswers.AsNoTracking()
            .Where(a => a.ReadingAttemptId == attemptId)
            .Select(a => new AnswerState(a.ReadingQuestionId, a.IsCorrect, a.PointsEarned))
            .ToListAsync(ct);

    /// <summary>Wrong answers whose words equal an authored accepted answer of their question, grouped by attempt.</summary>
    private static async Task<(Dictionary<string, HashSet<string>> Alternatives, Dictionary<string, List<Candidate>> ByAttempt)> FindCandidatesAsync(
        LearnerDbContext db,
        CancellationToken ct)
    {
        var questions = await db.ReadingQuestions.AsNoTracking()
            .Where(q => q.AcceptedSynonymsJson != null && q.AcceptedSynonymsJson != "" && q.AcceptedSynonymsJson != "[]")
            .Select(q => new { q.Id, q.AcceptedSynonymsJson })
            .ToListAsync(ct);
        var alternatives = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var question in questions)
        {
            var set = ReadAlternatives(question.AcceptedSynonymsJson);
            if (set.Count > 0) alternatives[question.Id] = set;
        }

        var byAttempt = new Dictionary<string, List<Candidate>>(StringComparer.Ordinal);
        if (alternatives.Count == 0) return (alternatives, byAttempt);

        var questionIds = alternatives.Keys.ToList();
        var wrong = await db.ReadingAnswers.AsNoTracking()
            .Where(a => questionIds.Contains(a.ReadingQuestionId) && a.IsCorrect == false)
            .Select(a => new { a.ReadingAttemptId, a.ReadingQuestionId, a.UserAnswerJson })
            .ToListAsync(ct);
        foreach (var answer in wrong)
        {
            var words = ReadUser(answer.UserAnswerJson);
            if (!alternatives[answer.ReadingQuestionId].Contains(Normalise(words))) continue;
            if (!byAttempt.TryGetValue(answer.ReadingAttemptId, out var list)) byAttempt[answer.ReadingAttemptId] = list = [];
            list.Add(new Candidate(answer.ReadingQuestionId, words));
        }

        return (alternatives, byAttempt);
    }

    private static HashSet<string> ReadAlternatives(string? json)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json) || json[0] != '[') return set;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var element in doc.RootElement.EnumerateArray())
            {
                if (element.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(element.GetString()))
                    set.Add(Normalise(element.GetString()!));
            }
        }
        catch (JsonException)
        {
            // A malformed list contributes nothing, exactly as the grader treats it.
        }

        return set;
    }

    private static string ReadUser(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json[0] != '"') return string.Empty;
        try { return JsonSerializer.Deserialize<string>(json) ?? string.Empty; }
        catch (JsonException) { return string.Empty; }
    }

    private static string Normalise(string? value)
        => string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}

/// <summary>Runs <see cref="ReadingAuthoredVariantRemark"/> once after start (ai-worker only). Switch off in Admin > Settings (Reading).</summary>
public sealed class ReadingAuthoredVariantRemarkWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ReadingAuthoredVariantRemarkWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftReadingRemarkStartDelaySeconds.Value), stoppingToken);
            // Read after the start-up delay so the admin value (loaded within seconds of start) is the one that applies.
            if (!Tunables.ReadingAuthoredVariantRemarkEnabled.Value) return;
            using var scope = scopeFactory.CreateScope();
            var report = await ReadingAuthoredVariantRemark.RunAsync(
                scope.ServiceProvider.GetRequiredService<LearnerDbContext>(),
                scope.ServiceProvider.GetRequiredService<IReadingGradingService>(),
                "system:reading-authored-variant-remark",
                logger,
                stoppingToken);
            if (report.Candidates > 0)
            {
                logger.LogInformation(
                    "{Event} candidates={Candidates} remarked={Remarked} unchanged={Unchanged} skipped={Skipped} failed={Failed}",
                    "reading.authored_variant_remark.run",
                    report.Candidates,
                    report.Remarked,
                    report.Unchanged,
                    report.Skipped,
                    report.Failed);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host is stopping; the next start finds the same attempts and continues.
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Reading authored-variant re-mark failed.");
        }
    }
}
