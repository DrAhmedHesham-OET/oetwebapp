using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Assessment;

namespace OetLearner.Api.Services.Reading;

// ═════════════════════════════════════════════════════════════════════════════
// Reading Grading Service — Slice R5
//
// Single grading pipeline:
//   1. Load attempt + answers + questions
//   2. Grade each answer via type-specific strategy
//   3. Sum PointsEarned → RawScore
//   4. Scaled = owner-approved versioned lookup row, when configured
//   5. Persist on the attempt
//
// MISSION CRITICAL: raw→scaled conversion happens ONLY through the complete
// owner-approved lookup table. No formula, interpolation, or fallback exists.
// ═════════════════════════════════════════════════════════════════════════════

public interface IReadingGradingService
{
    Task<ReadingGradingResult> GradeAttemptAsync(string attemptId, CancellationToken ct);

    /// <summary>
    /// Wave 2 — re-grade an already-Submitted attempt in place from its
    /// stored answers (used by accepted-answer recalculation after an admin
    /// edits a question's correct answer / accepted synonyms). Re-derives
    /// raw + scaled via the owner-approved conversion table, persists, and bumps
    /// RowVersion WITHOUT changing <see cref="ReadingAttempt.SubmittedAt"/>.
    /// Returns null when the attempt is missing or not Submitted.
    /// </summary>
    Task<ReadingGradingResult?> RegradeSubmittedAsync(string attemptId, CancellationToken ct);

    /// <summary>Execute an approved single-question key correction without
    /// mutating the published question row.</summary>
    Task<ReadingGradingResult?> RegradeSubmittedAsync(
        string attemptId,
        string questionRevisionId,
        string newKeySnapshotJson,
        CancellationToken ct);

    /// <summary>
    /// Administrator view of an unmarked attempt whose paper was republished after it started: the revision ids, whether the
    /// stored answer keys of the revision it started on can mark it, and a one-to-one mapping of every answered question to the
    /// current paper. Null when the attempt does not exist. Read-only.
    /// </summary>
    Task<ReadingRevisionHoldView?> GetRevisionHoldAsync(string attemptId, CancellationToken ct);

    /// <summary>
    /// Marks an unmarked attempt that is held because its paper was republished and no answer-key snapshot exists for the
    /// revision it started on, against an answer key an administrator reviewed for EVERY answered question. Refuses while any
    /// answered question lacks a reviewed key or is missing from the current paper. Never changes the attempt's revision, its
    /// answers, its time or any credit.
    /// </summary>
    Task<ReadingGradingResult> ReleaseRevisionHoldAsync(
        string attemptId,
        ReadingRevisionHoldReleaseRequest request,
        string actorId,
        CancellationToken ct);
}

/// <summary>One answer key an administrator reviewed against the question the learner actually answered.</summary>
public sealed record ReadingReviewedKey(
    string QuestionId,
    string CorrectAnswerJson,
    string? AcceptedSynonymsJson,
    bool Reviewed);

public sealed record ReadingRevisionHoldReleaseRequest(
    string Reason,
    IReadOnlyList<ReadingReviewedKey>? Keys);

/// <summary>One answered question of a held attempt, mapped to the current paper (the same question id).</summary>
public sealed record ReadingRevisionHoldQuestion(
    string QuestionId,
    bool InCurrentPaper,
    string? Part,
    int? DisplayOrder,
    string? Type,
    string? Stem,
    string? OptionsJson,
    string LearnerAnswerJson,
    string? CurrentCorrectAnswerJson,
    string? CurrentAcceptedSynonymsJson,
    string? StoredCorrectAnswerJson,
    string? StoredAcceptedSynonymsJson);

public sealed record ReadingRevisionHoldView(
    string AttemptId,
    string PaperId,
    string Status,
    bool Marked,
    string? PinnedRevisionId,
    string? CurrentRevisionId,
    bool RevisionChanged,
    bool Held,
    string? HoldReason,
    bool SnapshotAvailable,
    bool SnapshotUsable,
    string? SnapshotProblem,
    bool CanRelease,
    bool OneToOne,
    int AnsweredCount,
    int MissingFromCurrentPaperCount,
    int CurrentQuestionCount,
    string NextStep,
    IReadOnlyList<ReadingRevisionHoldQuestion> Questions);

/// <summary>A refused revision-hold request. <see cref="Status"/> is the HTTP status the endpoint answers with.</summary>
public sealed class ReadingRevisionHoldException(int status, string code, string message) : InvalidOperationException(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
}

public sealed record ReadingGradingResult(
    int RawScore,
    int MaxRawScore,
    int? ScaledScore,
    string GradeLetter,
    int CorrectCount,
    int IncorrectCount,
    int UnansweredCount,
    IReadOnlyList<ReadingAnswerResult> Answers,
    string? ScoreConversionTableVersionKey = null,
    string? ScoreConversionErrorCode = null,
    string? ScoreConversionGrade = null,
    bool? ScoreConversionPassed = null,
    int InvalidCount = 0);

public sealed record ReadingAnswerResult(
    string QuestionId,
    string QuestionType,
    bool IsCorrect,
    int PointsEarned,
    int MaxPoints,
    string? MissReason = null,
    bool IsInvalid = false);

public sealed class ReadingGradingService(
    LearnerDbContext db,
    IReadingPolicyService policyService,
    ILogger<ReadingGradingService> logger,
    IAssessmentScoreConversionService? scoreConversion = null) : IReadingGradingService
{
    public const string MultipleSelectionReviewReason = "multiple_selection_review_required";
    public const string QuestionIntegrityReviewReason = "question_integrity_review_required";

    /// <summary>The paper was republished after the attempt started and no answer-key snapshot of its revision exists.</summary>
    public const string RevisionNoSnapshotReason = "paper_revision_changed_no_snapshot";

    /// <summary>A snapshot exists but the paper's questions no longer map one-to-one onto it.</summary>
    public const string RevisionSnapshotUnusableReason = "paper_revision_changed_snapshot_unusable";

    private const string PinnedSnapshotSource = "snapshot";
    private const string ReviewedKeysSource = "reviewed_keys";

    public static bool IsIntegrityReviewReason(string? reason)
        => reason is MultipleSelectionReviewReason or QuestionIntegrityReviewReason;

    private readonly IAssessmentScoreConversionService _scoreConversion =
        scoreConversion ?? new AssessmentScoreConversionService(db);
    public async Task<ReadingGradingResult> GradeAttemptAsync(string attemptId, CancellationToken ct)
    {
        for (var retry = 0; ; retry++)
        {
            try
            {
                return await GradeAttemptOnceAsync(attemptId, ct);
            }
            catch (DbUpdateException ex) when (retry < 2 && (ex is DbUpdateConcurrencyException
                || ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation }))
            {
                // Another submit or an autosave got there first, so nothing of ours was saved. Start again from the stored
                // rows: that returns the winner's result, or grades the newer answers (two of three simultaneous submits
                // answered 500, rehearsal G2-06b, 13 Dec 2026).
                logger.LogInformation("Reading attempt {AttemptId} grade lost a concurrency race; retrying.", attemptId);
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<ReadingGradingResult> GradeAttemptOnceAsync(string attemptId, CancellationToken ct)
    {
        var attempt = await db.ReadingAttempts
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId, ct)
            ?? throw new InvalidOperationException("Attempt not found.");

        // Idempotent: if already graded, return existing result.
        if (attempt.Status == ReadingAttemptStatus.Submitted && attempt.RawScore is int existingRaw)
        {
            var shouldRegradeSubmittedSubset = IsSubsetPracticeMode(attempt.Mode)
                && (attempt.ScaledScore is not null
                    || attempt.MaxRawScore == ReadingStructureService.CanonicalMaxRawScore);
            if (!shouldRegradeSubmittedSubset)
            {
                return await BuildResultFromExistingAsync(attempt, existingRaw, ct);
            }
        }

        // Abandoned between the caller's own check and this read: never turned into a result.
        if (attempt.Status == ReadingAttemptStatus.Abandoned)
            throw new InvalidOperationException("This attempt was abandoned and cannot be submitted.");

        return await GradeAndPersistAsync(attempt, "ReadingAttemptGraded", ct, keyCorrection: null);
    }

    /// <summary>
    /// Wave 2 — force a re-grade of an already-Submitted attempt in place.
    /// Bypasses the idempotent short-circuit in <see cref="GradeAttemptAsync"/>
    /// so an accepted-answer edit can be propagated to historical attempts.
    /// Writes no audit row of its own — the caller (ReadingTutorService)
    /// records the recalculation audit so the action is logged once with
    /// full context.
    /// </summary>
    public async Task<ReadingGradingResult?> RegradeSubmittedAsync(string attemptId, CancellationToken ct)
    {
        var attempt = await db.ReadingAttempts
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId, ct);
        if (attempt is null || attempt.Status != ReadingAttemptStatus.Submitted)
            return null;
        return await GradeAndPersistAsync(attempt, auditAction: null, ct, keyCorrection: null);
    }

    public async Task<ReadingGradingResult?> RegradeSubmittedAsync(
        string attemptId,
        string questionRevisionId,
        string newKeySnapshotJson,
        CancellationToken ct)
    {
        var attempt = await db.ReadingAttempts
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId, ct);
        if (attempt is null || attempt.Status != ReadingAttemptStatus.Submitted)
            return null;
        if (string.IsNullOrWhiteSpace(questionRevisionId))
            throw new InvalidOperationException("remark_question_revision_required");
        return await GradeAndPersistAsync(
            attempt,
            auditAction: null,
            ct,
            new KeyCorrection(questionRevisionId.Trim(), newKeySnapshotJson));
    }

    // ── Revision hold (incident 8 Dec 2026) ─────────────────────────────────────

    public async Task<ReadingRevisionHoldView?> GetRevisionHoldAsync(string attemptId, CancellationToken ct)
    {
        var attempt = await db.ReadingAttempts.AsNoTracking()
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId, ct);
        if (attempt is null) return null;

        var currentRevision = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == attempt.PaperId)
            .Select(p => p.PublishedRevisionId)
            .SingleOrDefaultAsync(ct);
        var revisionChanged = attempt.PaperRevisionId is not null
            && !string.Equals(attempt.PaperRevisionId, currentRevision, StringComparison.Ordinal);
        var marked = attempt.RawScore is not null || attempt.Status == ReadingAttemptStatus.Submitted;

        var (questions, partCodeByPartId) = await LoadPaperQuestionsAsync(attempt.PaperId, ct);
        var questionById = questions.ToDictionary(q => q.Id, StringComparer.Ordinal);
        var isSubset = IsSubsetPracticeMode(attempt.Mode);
        var scopeIds = ParseScopeQuestionIds(attempt);
        var graded = isSubset
            ? questions.Where(q => scopeIds?.Contains(q.Id) == true).ToList()
            : questions;

        ReadingRevisionSnapshot.Keys? snapshot = null;
        (string Reason, string Detail)? problem = null;
        if (revisionChanged)
        {
            snapshot = await ReadingRevisionSnapshot.ReadAsync(db, attempt.PaperId, attempt.PaperRevisionId!, ct);
            problem = DescribeSnapshotProblem(snapshot, attempt, questions, graded, isSubset);
        }

        var storedById = snapshot?.Questions.ToDictionary(e => e.Id, StringComparer.Ordinal);
        var rows = new List<(int PartOrder, int Order, ReadingRevisionHoldQuestion Row)>();
        foreach (var answer in attempt.Answers)
        {
            ReadingRevisionSnapshot.Entry? stored = null;
            storedById?.TryGetValue(answer.ReadingQuestionId, out stored);
            var inCurrent = questionById.TryGetValue(answer.ReadingQuestionId, out var current);
            ReadingPartCode? partCode = inCurrent
                ? partCodeByPartId.GetValueOrDefault(current!.ReadingPartId, ReadingPartCode.A)
                : null;
            rows.Add((
                partCode is null ? int.MaxValue : (int)partCode.Value,
                inCurrent ? current!.DisplayOrder : int.MaxValue,
                new ReadingRevisionHoldQuestion(
                    answer.ReadingQuestionId,
                    inCurrent,
                    partCode?.ToString(),
                    inCurrent ? (int?)current!.DisplayOrder : null,
                    inCurrent ? current!.QuestionType.ToString() : stored?.Type,
                    inCurrent ? current!.Stem : null,
                    inCurrent ? current!.OptionsJson : stored?.OptionsJson,
                    answer.UserAnswerJson,
                    inCurrent ? current!.CorrectAnswerJson : null,
                    inCurrent ? current!.AcceptedSynonymsJson : null,
                    stored?.CorrectAnswerJson,
                    stored?.AcceptedSynonymsJson)));
        }

        var ordered = rows
            .OrderBy(r => r.PartOrder)
            .ThenBy(r => r.Order)
            .ThenBy(r => r.Row.QuestionId, StringComparer.Ordinal)
            .Select(r => r.Row)
            .ToList();
        var missing = ordered.Count(r => !r.InCurrentPaper);
        var snapshotUsable = revisionChanged && problem is null;
        var flaggedForRevision = attempt.RequiresAdminReview
            && attempt.AdminReviewReason?.StartsWith("paper_revision_changed", StringComparison.Ordinal) == true;
        var canRelease = !marked
            && revisionChanged
            && attempt.Status != ReadingAttemptStatus.Abandoned
            && !snapshotUsable
            && missing == 0;

        string nextStep;
        if (marked)
            nextStep = "This attempt already has a result; there is nothing to release.";
        else if (!revisionChanged)
            nextStep = "The paper has not changed since this attempt started; it is marked normally when the learner submits.";
        else if (attempt.Status == ReadingAttemptStatus.Abandoned)
            nextStep = "This attempt was abandoned; it cannot be marked.";
        else if (snapshotUsable)
            nextStep = "The stored answer keys of the revision this attempt started on can mark it; the learner submits again and it is marked from them. No release is needed.";
        else if (missing > 0)
            nextStep = $"{missing} answered question(s) are not in the current paper; this attempt cannot be released.";
        else
            nextStep = "Review the answer key of each answered question against the question the learner saw, then POST "
                + "/v1/admin/reading/attempts/{id}/revision-hold/release with a reviewed key for every answered question.";

        return new ReadingRevisionHoldView(
            attempt.Id,
            attempt.PaperId,
            attempt.Status.ToString(),
            marked,
            attempt.PaperRevisionId,
            currentRevision,
            revisionChanged,
            flaggedForRevision,
            flaggedForRevision ? attempt.AdminReviewReason : null,
            snapshot is not null,
            snapshotUsable,
            problem?.Detail,
            canRelease,
            missing == 0,
            ordered.Count,
            missing,
            questions.Count,
            nextStep,
            ordered);
    }

    public async Task<ReadingGradingResult> ReleaseRevisionHoldAsync(
        string attemptId,
        ReadingRevisionHoldReleaseRequest request,
        string actorId,
        CancellationToken ct)
    {
        var reason = request?.Reason?.Trim();
        if (string.IsNullOrWhiteSpace(reason))
            throw new ReadingRevisionHoldException(400, "reading_revision_release_reason_required", "A reason for releasing this attempt is required.");

        var attempt = await db.ReadingAttempts
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId, ct)
            ?? throw new ReadingRevisionHoldException(404, "reading_attempt_not_found", "Reading attempt not found.");
        if (attempt.RawScore is not null || attempt.Status == ReadingAttemptStatus.Submitted)
            throw new ReadingRevisionHoldException(409, "reading_attempt_already_marked", "This attempt already has a result; there is nothing to release.");
        if (attempt.Status == ReadingAttemptStatus.Abandoned)
            throw new ReadingRevisionHoldException(409, "reading_attempt_abandoned", "This attempt was abandoned; it cannot be marked.");

        var currentRevision = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == attempt.PaperId)
            .Select(p => p.PublishedRevisionId)
            .SingleOrDefaultAsync(ct);
        if (attempt.PaperRevisionId is null
            || string.Equals(attempt.PaperRevisionId, currentRevision, StringComparison.Ordinal))
        {
            throw new ReadingRevisionHoldException(409, "reading_revision_not_changed",
                "The paper has not changed since this attempt started; it is marked normally when the learner submits.");
        }

        var (questions, _) = await LoadPaperQuestionsAsync(attempt.PaperId, ct);
        var questionById = questions.ToDictionary(q => q.Id, StringComparer.Ordinal);
        var isSubset = IsSubsetPracticeMode(attempt.Mode);
        var scopeIds = ParseScopeQuestionIds(attempt);
        var graded = isSubset
            ? questions.Where(q => scopeIds?.Contains(q.Id) == true).ToList()
            : questions;

        // A usable stored snapshot marks the attempt from the keys it was answered against: no administrator key is needed
        // and none is ever preferred to it.
        var snapshot = await ReadingRevisionSnapshot.ReadAsync(db, attempt.PaperId, attempt.PaperRevisionId, ct);
        if (DescribeSnapshotProblem(snapshot, attempt, questions, graded, isSubset) is null)
        {
            throw new ReadingRevisionHoldException(409, "reading_revision_snapshot_available",
                "The stored answer keys of the revision this attempt started on can mark it; the learner submits again. No release is needed.");
        }

        var missing = attempt.Answers
            .Select(a => a.ReadingQuestionId)
            .Where(id => !questionById.ContainsKey(id))
            .ToList();
        if (missing.Count > 0)
        {
            throw new ReadingRevisionHoldException(409, "reading_revision_answer_missing_from_paper",
                $"{missing.Count} answered question(s) are not in the current paper ({string.Join(", ", missing.Take(10))}); this attempt cannot be released.");
        }

        var supplied = new Dictionary<string, ReadingReviewedKey>(StringComparer.Ordinal);
        foreach (var key in request!.Keys ?? [])
        {
            var questionId = key?.QuestionId?.Trim();
            if (key is null || string.IsNullOrWhiteSpace(questionId))
                throw new ReadingRevisionHoldException(400, "reading_revision_key_invalid", "Every reviewed key needs a question id.");
            if (!supplied.TryAdd(questionId, key))
                throw new ReadingRevisionHoldException(400, "reading_revision_key_duplicate", $"More than one key was given for question {questionId}.");
        }

        var answeredIds = attempt.Answers.Select(a => a.ReadingQuestionId).ToHashSet(StringComparer.Ordinal);
        var notAnswered = supplied.Keys.Where(id => !answeredIds.Contains(id)).ToList();
        if (notAnswered.Count > 0)
        {
            throw new ReadingRevisionHoldException(400, "reading_revision_key_not_for_answered_question",
                $"Keys were given for question(s) the learner did not answer: {string.Join(", ", notAnswered.Take(10))}.");
        }

        var unreviewed = answeredIds
            .Where(id => !supplied.TryGetValue(id, out var given) || !given.Reviewed)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();
        if (unreviewed.Count > 0)
        {
            throw new ReadingRevisionHoldException(400, "reading_revision_reviewed_key_required",
                $"A reviewed key is required for every answered question. Missing or not marked reviewed: {string.Join(", ", unreviewed.Take(10))}"
                + (unreviewed.Count > 10 ? $" and {unreviewed.Count - 10} more." : "."));
        }

        var keyed = new Dictionary<string, ReadingQuestion>(StringComparer.Ordinal);
        foreach (var (questionId, key) in supplied)
        {
            if (string.IsNullOrWhiteSpace(key.CorrectAnswerJson))
                throw new ReadingRevisionHoldException(400, "reading_revision_key_invalid", $"The reviewed key for question {questionId} has no correct answer.");

            ReadingQuestion corrected;
            try
            {
                corrected = ApplyKeyCorrection(
                    questionById[questionId],
                    JsonSerializer.Serialize(new
                    {
                        correctAnswerJson = key.CorrectAnswerJson,
                        acceptedSynonymsJson = key.AcceptedSynonymsJson,
                    }));
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException)
            {
                throw new ReadingRevisionHoldException(400, "reading_revision_key_invalid", $"The reviewed key for question {questionId} could not be read.");
            }

            var invalid = GetQuestionIntegrityReason(corrected);
            if (invalid is not null)
            {
                throw new ReadingRevisionHoldException(400, "reading_revision_reviewed_key_invalid",
                    $"The reviewed key for question {questionId} is not a valid key for that question ({invalid}). The key is the stored JSON, for example \"B\" including the quotes.");
            }

            keyed[questionId] = corrected;
        }

        // The hold the grader raised is lifted by the release itself; any other review flag stays and is recomputed below.
        if (attempt.RequiresAdminReview
            && attempt.AdminReviewReason?.StartsWith("paper_revision_changed", StringComparison.Ordinal) == true)
        {
            attempt.RequiresAdminReview = false;
            attempt.AdminReviewReason = null;
            attempt.AdminReviewFlaggedAt = null;
        }

        // The learner pressed submit around their last activity; a release days later must not stretch the attempt's time.
        attempt.SubmittedAt ??= attempt.LastActivityAt;

        return await GradeAndPersistAsync(
            attempt,
            auditAction: null,
            ct,
            keyCorrection: null,
            new PinnedKeys(ReviewedKeysSource, keyed, actorId, reason));
    }

    private async Task<(List<ReadingQuestion> Questions, Dictionary<string, ReadingPartCode> PartCodes)> LoadPaperQuestionsAsync(
        string paperId,
        CancellationToken ct)
    {
        var partCodeByPartId = await db.ReadingParts.AsNoTracking()
            .Where(p => p.PaperId == paperId)
            .ToDictionaryAsync(p => p.Id, p => p.PartCode, ct);
        var partIds = partCodeByPartId.Keys.ToList();
        var questions = await db.ReadingQuestions.AsNoTracking()
            .Where(q => partIds.Contains(q.ReadingPartId))
            .ToListAsync(ct);
        return (questions, partCodeByPartId);
    }

    /// <summary>
    /// Why the stored snapshot cannot mark this attempt, or null when it can: no snapshot, or the paper's questions changed so
    /// much that the stored keys no longer map one-to-one onto it (a question added, removed, replaced or moved to another
    /// part, or an answered question that left the paper). Either way the attempt is held, never marked from the current keys.
    /// </summary>
    private static (string Reason, string Detail)? DescribeSnapshotProblem(
        ReadingRevisionSnapshot.Keys? snapshot,
        ReadingAttempt attempt,
        IReadOnlyList<ReadingQuestion> questions,
        IReadOnlyList<ReadingQuestion> gradedQuestions,
        bool isSubsetPracticeMode)
    {
        if (snapshot is null)
        {
            return (RevisionNoSnapshotReason,
                "No answer-key snapshot was stored for the revision this attempt started on.");
        }

        var stored = snapshot.Questions.ToDictionary(e => e.Id, StringComparer.Ordinal);
        var currentIds = questions.Select(q => q.Id).ToHashSet(StringComparer.Ordinal);
        if (!isSubsetPracticeMode
            && (stored.Count != currentIds.Count || currentIds.Any(id => !stored.ContainsKey(id))))
        {
            return (RevisionSnapshotUnusableReason,
                "The paper's questions changed since the stored revision (a question was added, removed or replaced).");
        }

        foreach (var q in gradedQuestions)
        {
            if (!stored.TryGetValue(q.Id, out var entry))
            {
                return (RevisionSnapshotUnusableReason,
                    $"Question {q.Id} is not in the stored revision.");
            }

            if (!string.Equals(entry.PartId, q.ReadingPartId, StringComparison.Ordinal))
            {
                return (RevisionSnapshotUnusableReason,
                    $"Question {q.Id} moved to a different part since the stored revision.");
            }
        }

        if (attempt.Answers.Any(a => !currentIds.Contains(a.ReadingQuestionId)))
        {
            return (RevisionSnapshotUnusableReason,
                "An answered question is no longer in the paper.");
        }

        return null;
    }

    /// <summary>
    /// Flags an UNMARKED attempt that cannot be marked because its paper was republished (reason code on
    /// <see cref="ReadingAttempt.AdminReviewReason"/>) and records the one-to-one mapping of its answered questions to the
    /// current paper in one audit row. It writes no mark and changes no answer, time or credit. An attempt that already has a
    /// result is only refused, never flagged.
    /// </summary>
    private async Task HoldAttemptAsync(
        ReadingAttempt attempt,
        (string Reason, string Detail) problem,
        string? currentRevision,
        IReadOnlyList<ReadingQuestion> questions,
        IReadOnlyDictionary<string, ReadingPartCode> partCodeByPartId,
        CancellationToken ct)
    {
        if (attempt.RawScore is not null || attempt.Status == ReadingAttemptStatus.Submitted) return;
        // Already held (for this or another reason): the earlier flag and its audit row stand.
        if (attempt.RequiresAdminReview) return;

        var now = DateTimeOffset.UtcNow;
        attempt.RequiresAdminReview = true;
        attempt.AdminReviewReason = problem.Reason;
        attempt.AdminReviewFlaggedAt = now;

        var questionById = questions.ToDictionary(q => q.Id, StringComparer.Ordinal);
        var mapping = attempt.Answers
            .Select(a =>
            {
                var present = questionById.TryGetValue(a.ReadingQuestionId, out var current);
                return new
                {
                    questionId = a.ReadingQuestionId,
                    inCurrentPaper = present,
                    part = present
                        ? partCodeByPartId.GetValueOrDefault(current!.ReadingPartId, ReadingPartCode.A).ToString()
                        : null,
                    displayOrder = present ? (int?)current!.DisplayOrder : null,
                    type = present ? current!.QuestionType.ToString() : null,
                };
            })
            .OrderBy(m => m.part, StringComparer.Ordinal)
            .ThenBy(m => m.displayOrder)
            .ToList();
        var missingCount = mapping.Count(m => !m.inCurrentPaper);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = attempt.UserId,
            ActorName = "ReadingGradingService",
            Action = "reading.marking.revision_hold",
            ResourceType = "ReadingAttempt",
            ResourceId = attempt.Id,
            Details = JsonSerializer.Serialize(new
            {
                attemptId = attempt.Id,
                paperId = attempt.PaperId,
                reason = problem.Reason,
                detail = problem.Detail,
                pinnedRevisionId = attempt.PaperRevisionId,
                currentRevisionId = currentRevision,
                mode = attempt.Mode.ToString(),
                answered = mapping.Count,
                currentQuestionCount = questions.Count,
                oneToOne = missingCount == 0,
                missingFromCurrentPaper = missingCount,
                mapping,
            }),
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A concurrent autosave touched the attempt. The flag is written again on the learner's next submit.
            db.ChangeTracker.Clear();
            logger.LogInformation(
                "Reading attempt {AttemptId} revision-hold flag lost a concurrency race; it is recorded on the next submit.",
                attempt.Id);
        }
    }

    private async Task<ReadingGradingResult> GradeAndPersistAsync(
        ReadingAttempt attempt,
        string? auditAction,
        CancellationToken ct,
        KeyCorrection? keyCorrection,
        PinnedKeys? reviewedKeys = null)
    {
        var currentPaperRevision = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == attempt.PaperId)
            .Select(p => p.PublishedRevisionId)
            .SingleOrDefaultAsync(ct);
        var revisionMoved = attempt.PaperRevisionId is not null
            && !string.Equals(attempt.PaperRevisionId, currentPaperRevision, StringComparison.Ordinal);

        // Load all questions for the paper (single round-trip)
        var partIds = await db.ReadingParts
            .Where(p => p.PaperId == attempt.PaperId)
            .Select(p => p.Id)
            .ToListAsync(ct);
        var partCodeByPartId = await db.ReadingParts.AsNoTracking()
            .Where(p => p.PaperId == attempt.PaperId)
            .ToDictionaryAsync(p => p.Id, p => p.PartCode, ct);
        var questions = await db.ReadingQuestions
            .Where(q => partIds.Contains(q.ReadingPartId))
            .ToListAsync(ct);

        var questionById = questions.ToDictionary(q => q.Id);
        if (keyCorrection is not null && !questionById.ContainsKey(keyCorrection.QuestionRevisionId))
            throw new InvalidOperationException("remark_question_revision_not_found");
        var answersByQuestionId = attempt.Answers.ToDictionary(a => a.ReadingQuestionId);

        // Phase 3b: subset modes (Drill / MiniTest / ErrorBank) only score
        // their in-scope questions; full-paper modes (Exam / Learning) keep
        // the canonical 42-question denominator and OET 0-500 conversion.
        var isSubsetPracticeMode = IsSubsetPracticeMode(attempt.Mode);
        var scopeQuestionIds = ParseScopeQuestionIds(attempt);
        var gradedQuestions = isSubsetPracticeMode
            ? questions.Where(q => scopeQuestionIds?.Contains(q.Id) == true).ToList()
            : questions;

        // The paper was republished after this attempt started (incident 8 Dec 2026). The attempt is marked against the answer
        // keys of the revision it started on, from the snapshot stored when that revision was published; it is NEVER marked
        // against the current keys. With no usable snapshot the attempt is held (flagged, no mark written) until an
        // administrator releases it against reviewed keys. A governed single-key correction (keyCorrection) and an
        // administrator release (reviewedKeys) carry their own authority and skip this.
        var pinned = reviewedKeys;
        if (pinned is null && keyCorrection is null && revisionMoved)
        {
            // An attempt that already has a result is never re-marked here against the current keys (accepted-answer
            // recalculation, subset re-grade): that stays a controlled re-mark (a governed key correction), exactly as before.
            if (attempt.RawScore is not null)
            {
                throw new ReadingAttemptException(
                    "reading_attempt_revision_held",
                    "The published Reading question revision changed after this attempt started. The attempt is held for controlled re-marking.");
            }

            var snapshot = await ReadingRevisionSnapshot.ReadAsync(db, attempt.PaperId, attempt.PaperRevisionId!, ct);
            var problem = DescribeSnapshotProblem(snapshot, attempt, questions, gradedQuestions, isSubsetPracticeMode);
            if (problem is { } blocked)
            {
                await HoldAttemptAsync(attempt, blocked, currentPaperRevision, questions, partCodeByPartId, ct);
                throw new ReadingAttemptException(
                    "reading_attempt_revision_held",
                    "This Reading paper was updated after you started, so your result cannot be calculated automatically. "
                        + "Your answers are saved and your attempt is held for review.");
            }

            var storedByQuestion = snapshot!.Questions.ToDictionary(e => e.Id, StringComparer.Ordinal);
            pinned = new PinnedKeys(
                PinnedSnapshotSource,
                gradedQuestions.ToDictionary(
                    q => q.Id,
                    q => ReadingRevisionSnapshot.ToGradingQuestion(q, storedByQuestion[q.Id]),
                    StringComparer.Ordinal),
                ActorId: null,
                Reason: null);
        }

        var policy = await ResolvePolicyForAttemptAsync(attempt, ct);
        var details = new List<ReadingAnswerResult>(gradedQuestions.Count);
        var multipleSelectionIssues = new List<MultipleSelectionIntegrityIssue>();
        var questionIntegrityIssues = new List<QuestionIntegrityIssue>();

        int raw = 0, correctCount = 0, incorrectCount = 0, invalidCount = 0, unanswered = 0;
        long maxRawTotal = 0;
        foreach (var q in gradedQuestions)
        {
            ReadingAnswer? answer = answersByQuestionId.GetValueOrDefault(q.Id);
            // The question as it is marked: the governed single-key correction, the stored / reviewed key of the revision the
            // attempt started on, or the current row. Points and type come from the same source as the key.
            var gradingQuestion = keyCorrection?.QuestionRevisionId == q.Id
                ? ApplyKeyCorrection(q, keyCorrection.NewKeySnapshotJson)
                : pinned is not null && pinned.Questions.TryGetValue(q.Id, out var pinnedQuestion)
                    ? pinnedQuestion
                    : q;
            maxRawTotal += gradingQuestion.Points;
            var questionIntegrityReason = GetQuestionIntegrityReason(gradingQuestion);
            if (questionIntegrityReason is not null)
            {
                if (answer is not null)
                {
                    answer.IsCorrect = null;
                    answer.PointsEarned = 0;
                    answer.SelectedDistractorCategory = null;
                    answer.MissReason = QuestionIntegrityReviewReason;
                }

                questionIntegrityIssues.Add(new(
                    q.Id,
                    q.DisplayOrder,
                    questionIntegrityReason));
                invalidCount++;
                details.Add(new(
                    q.Id,
                    gradingQuestion.QuestionType.ToString(),
                    false,
                    0,
                    gradingQuestion.Points,
                    QuestionIntegrityReviewReason,
                    IsInvalid: true));
                continue;
            }

            if (answer is null)
            {
                unanswered++;
                details.Add(new(q.Id, gradingQuestion.QuestionType.ToString(), false, 0, gradingQuestion.Points));
                continue;
            }

            var partCode = partCodeByPartId.GetValueOrDefault(q.ReadingPartId, ReadingPartCode.A);
            if (IsMultipleChoice(gradingQuestion.QuestionType)
                && TryReadMultipleSelections(answer.UserAnswerJson, out var selections))
            {
                multipleSelectionIssues.Add(new MultipleSelectionIntegrityIssue(
                    q.Id,
                    q.DisplayOrder,
                    partCode.ToString(),
                    selections));

                // A single-answer MCQ with multiple persisted selections is
                // invalid for automated scoring. Preserve the raw payload for
                // the administrator, but do not persist a normal incorrect
                // mark or a distractor/miss classification for the item.
                answer.IsCorrect = null;
                answer.PointsEarned = 0;
                answer.SelectedDistractorCategory = null;
                answer.MissReason = MultipleSelectionReviewReason;
                invalidCount++;
                details.Add(new(
                    q.Id,
                    gradingQuestion.QuestionType.ToString(),
                    false,
                    0,
                    gradingQuestion.Points,
                    answer.MissReason,
                    IsInvalid: true));
                continue;
            }
            var (isCorrect, pts) = GradeOne(gradingQuestion, answer, policy, attempt.Mode, partCode);
            answer.IsCorrect = isCorrect;
            answer.PointsEarned = pts;
            answer.SelectedDistractorCategory = isCorrect
                ? null
                : ResolveSelectedDistractor(gradingQuestion, answer);
            answer.MissReason = ClassifyMiss(gradingQuestion, answer, policy, partCode, isCorrect);
            var acceptedVariant = isCorrect
                ? FindAcceptedVariant(gradingQuestion, answer, policy)
                : null;
            if (acceptedVariant is not null)
            {
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    OccurredAt = DateTimeOffset.UtcNow,
                    ActorId = attempt.UserId,
                    ActorName = "ReadingGradingService",
                    Action = "reading.marking.accepted_variant_used",
                    ResourceType = "ReadingAttemptAnswer",
                    // AuditEvents.ResourceId is varchar(64): "{attempt id}:{question id}" is 72 characters and aborted the whole
                    // grading save for any credited alternative (the same fault Listening hit on 21 Oct 2026). The question id
                    // is in Details.
                    ResourceId = attempt.Id,
                    Details = JsonSerializer.Serialize(new
                    {
                        attemptId = attempt.Id,
                        questionId = q.Id,
                        questionNumber = q.DisplayOrder,
                        acceptedVariant,
                        policyNormalisation = policy.ShortAnswerNormalisation,
                        caseSensitive = EffectiveCaseSensitive(gradingQuestion, policy),
                        policyVersionId = attempt.MarkingPolicyVersionId,
                    }),
                });
            }
            raw += pts;
            // Typed and then cleared counts as unanswered, not incorrect.
            if (isCorrect) correctCount++;
            else if (ReadingReviewProjection.IsAnswered(answer.UserAnswerJson)) incorrectCount++;
            else unanswered++;
            details.Add(new(q.Id, gradingQuestion.QuestionType.ToString(), isCorrect, pts, gradingQuestion.Points, answer.MissReason));
        }

        var maxRaw = maxRawTotal > int.MaxValue
            ? int.MaxValue
            : maxRawTotal < int.MinValue
                ? int.MinValue
                : (int)maxRawTotal;
        attempt.RawScore = raw;
        attempt.MaxRawScore = maxRaw;

        var requiresAdminReview = multipleSelectionIssues.Count > 0
            || questionIntegrityIssues.Count > 0;
        if (requiresAdminReview)
        {
            attempt.RequiresAdminReview = true;
            attempt.AdminReviewReason ??= multipleSelectionIssues.Count > 0
                ? "multiple_selections_for_single_answer_mcq"
                : QuestionIntegrityReviewReason;
            attempt.AdminReviewFlaggedAt ??= DateTimeOffset.UtcNow;
        }

        var conversion = isSubsetPracticeMode
            ? AssessmentScoreConversionResult.Unavailable(
                "reading",
                "default",
                raw,
                "subset_practice_no_conversion")
            : requiresAdminReview
                ? AssessmentScoreConversionResult.Unavailable(
                    "reading",
                    "default",
                    raw,
                    multipleSelectionIssues.Count > 0
                        ? MultipleSelectionReviewReason
                        : QuestionIntegrityReviewReason)
            : await AssessmentScoreConversionSnapshotResolver.ResolveAsync(
                _scoreConversion,
                "reading",
                raw,
                attempt.ScoreConversionSnapshotJson,
                attempt.ScoreConversionTableId,
                "default",
                ct);
        var hasApprovedConversion = !requiresAdminReview
            && !isSubsetPracticeMode
            && attempt.MaxRawScore == ReadingStructureService.CanonicalMaxRawScore
            && conversion.ConvertedScore.HasValue
            && !string.IsNullOrWhiteSpace(conversion.TableVersionKey)
            && conversion.Passed.HasValue;
        attempt.ScoreConversionTableId = hasApprovedConversion ? conversion.TableId : null;
        attempt.ScoreConversionTableVersionKey = hasApprovedConversion ? conversion.TableVersionKey : null;
        attempt.ScoreConversionGrade = hasApprovedConversion ? conversion.Grade : null;
        attempt.ScoreConversionPassed = hasApprovedConversion ? conversion.Passed : null;
        attempt.ScaledScore = hasApprovedConversion ? conversion.ConvertedScore : null;
        attempt.Status = ReadingAttemptStatus.Submitted;
        attempt.SubmittedAt ??= DateTimeOffset.UtcNow;
        attempt.LastActivityAt = DateTimeOffset.UtcNow;

        if (multipleSelectionIssues.Count > 0)
        {
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = attempt.UserId,
                ActorName = "ReadingGradingService",
                Action = "reading.mcq.multiple_selection_review_required",
                ResourceType = "ReadingAttempt",
                ResourceId = attempt.Id,
                Details = JsonSerializer.Serialize(new
                {
                    requiresAdminReview = true,
                    reason = "multiple_selections_for_single_answer_mcq",
                    attemptId = attempt.Id,
                    issues = multipleSelectionIssues,
                }),
            });
        }

        if (questionIntegrityIssues.Count > 0)
        {
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString(),
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = attempt.UserId,
                ActorName = "ReadingGradingService",
                Action = "reading.question.integrity_review_required",
                ResourceType = "ReadingAttempt",
                ResourceId = attempt.Id,
                Details = JsonSerializer.Serialize(new
                {
                    requiresAdminReview = true,
                    reason = QuestionIntegrityReviewReason,
                    attemptId = attempt.Id,
                    issues = questionIntegrityIssues,
                }),
            });
        }

        if (pinned is not null)
        {
            // The mark came from the keys of the revision the attempt started on, not from the current paper. One audit row
            // names the source so the result can always be traced (reading.marking.pinned_revision_used for the stored
            // snapshot, reading.marking.revision_hold_released for an administrator's reviewed keys).
            var released = pinned.Source == ReviewedKeysSource;
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = pinned.ActorId ?? attempt.UserId,
                ActorName = pinned.ActorId ?? "ReadingGradingService",
                Action = released
                    ? "reading.marking.revision_hold_released"
                    : "reading.marking.pinned_revision_used",
                ResourceType = "ReadingAttempt",
                ResourceId = attempt.Id,
                Details = JsonSerializer.Serialize(new
                {
                    attemptId = attempt.Id,
                    paperId = attempt.PaperId,
                    pinnedRevisionId = attempt.PaperRevisionId,
                    currentRevisionId = currentPaperRevision,
                    source = pinned.Source,
                    reason = pinned.Reason,
                    questionsMarkedFromKeys = pinned.Questions.Count,
                    rawScore = raw,
                    maxRawScore = attempt.MaxRawScore,
                    scaledScore = attempt.ScaledScore,
                    mode = attempt.Mode.ToString(),
                }),
            });
        }

        // P0-F 2026-05 hardening: bump the optimistic-concurrency token so
        // that a concurrent grader running against the same row hits a
        // DbUpdateConcurrencyException on save instead of silently
        // overwriting our final score.
        attempt.RowVersion++;

        await UpdateErrorBankAsync(attempt, questionById, ct);

        if (auditAction is not null)
        {
            db.AuditEvents.Add(new AuditEvent
            {
                Id = Guid.NewGuid().ToString("N"),
                OccurredAt = DateTimeOffset.UtcNow,
                ActorId = attempt.UserId,
                ActorName = attempt.UserId,
                Action = auditAction,
                ResourceType = "ReadingAttempt",
                ResourceId = attempt.Id,
                Details = $"raw={raw}/{attempt.MaxRawScore} scaled={attempt.ScaledScore?.ToString() ?? "n/a"} mode={attempt.Mode}",
            });
        }

        await db.SaveChangesAsync(ct);

        // Only after the protected save: MarkUsedAsync saves this same context, so calling it earlier committed a
        // half-marked attempt.
        if (hasApprovedConversion && conversion.TableId is not null && conversion.IsAvailable)
        {
            await _scoreConversion.MarkUsedAsync(conversion.TableId, ct);
        }

        // A graded result just landed: mark the stored readiness mirror stale so every surface rebuilds from it now.
        await OetLearner.Api.Services.Performance.LearnerEvidenceFreshness.ExpireAsync(db, attempt.UserId, ct);

        return new ReadingGradingResult(
            RawScore: raw,
            MaxRawScore: attempt.MaxRawScore,
            ScaledScore: attempt.ScaledScore,
            GradeLetter: hasApprovedConversion ? conversion.Grade ?? "—" : "—",
            CorrectCount: correctCount,
            IncorrectCount: incorrectCount,
            UnansweredCount: unanswered,
            Answers: details,
            ScoreConversionTableVersionKey: hasApprovedConversion ? conversion.TableVersionKey : null,
            ScoreConversionErrorCode: hasApprovedConversion
                ? conversion.ErrorCode
                : requiresAdminReview
                    ? multipleSelectionIssues.Count > 0
                        ? MultipleSelectionReviewReason
                        : QuestionIntegrityReviewReason
                    : "score_conversion_unavailable",
            ScoreConversionGrade: hasApprovedConversion ? conversion.Grade : null,
            ScoreConversionPassed: hasApprovedConversion ? conversion.Passed : null,
            InvalidCount: invalidCount);
    }

    private static HashSet<string>? ParseScopeQuestionIds(ReadingAttempt attempt)
    {
        if (!IsSubsetPracticeMode(attempt.Mode))
            return null;
        if (string.IsNullOrWhiteSpace(attempt.ScopeJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(attempt.ScopeJson);
            if (!doc.RootElement.TryGetProperty("questionIds", out var arr)
                || arr.ValueKind != JsonValueKind.Array)
                return null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String && el.GetString() is { Length: > 0 } s)
                    ids.Add(s);
            }
            return ids.Count > 0 ? ids : null;
        }
        catch (JsonException) { return null; }
    }

    private static bool IsSubsetPracticeMode(ReadingAttemptMode mode)
        => mode is ReadingAttemptMode.Drill or ReadingAttemptMode.MiniTest or ReadingAttemptMode.ErrorBank;

    private static string? GetQuestionIntegrityReason(ReadingQuestion question)
    {
        if (question.Points != 1)
            return "question_points_not_one";

        try
        {
            using var correctDocument = JsonDocument.Parse(question.CorrectAnswerJson ?? string.Empty);
            var correct = correctDocument.RootElement;
            switch (question.QuestionType)
            {
                case ReadingQuestionType.MultipleChoice3:
                case ReadingQuestionType.MultipleChoice4:
                case ReadingQuestionType.MultipleChoiceFlexible:
                    using (var optionsDocument = JsonDocument.Parse(question.OptionsJson ?? string.Empty))
                    {
                        if (optionsDocument.RootElement.ValueKind != JsonValueKind.Array)
                            return "question_options_invalid";

                        var optionCount = optionsDocument.RootElement.GetArrayLength();
                        var validCount = question.QuestionType switch
                        {
                            ReadingQuestionType.MultipleChoice3 => optionCount == 3,
                            ReadingQuestionType.MultipleChoice4 => optionCount == 4,
                            _ => optionCount is >= 2 and <= 6,
                        };
                        if (!validCount)
                            return "question_option_count_invalid";

                        if (correct.ValueKind != JsonValueKind.String
                            || !IsValidMcqLetter(correct.GetString(), optionCount))
                            return "question_correct_answer_invalid";

                        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var option in optionsDocument.RootElement.EnumerateArray())
                        {
                            var label = ReadOptionLabel(option);
                            if (string.IsNullOrWhiteSpace(label) || !labels.Add(label))
                                return "question_options_invalid";
                        }
                    }
                    return null;

                case ReadingQuestionType.MatchingTextReference:
                    return correct.ValueKind == JsonValueKind.String
                        && correct.GetString() is ("A" or "B" or "C" or "D")
                        ? null
                        : "question_correct_answer_invalid";

                case ReadingQuestionType.ShortAnswer:
                case ReadingQuestionType.SentenceCompletion:
                case ReadingQuestionType.FillInBlank:
                    if (correct.ValueKind != JsonValueKind.String
                        || string.IsNullOrWhiteSpace(correct.GetString()))
                        return "question_correct_answer_invalid";
                    return HasValidAcceptedSynonyms(question.AcceptedSynonymsJson, allowObject: false)
                        ? null
                        : "question_accepted_variants_invalid";

                case ReadingQuestionType.ShortAnswerLabeled:
                {
                    if (correct.ValueKind != JsonValueKind.Object)
                        return "question_correct_answer_invalid";
                    var labeledAnswers = correct.EnumerateObject().ToList();
                    if (labeledAnswers.Count == 0
                        || labeledAnswers.Any(prop =>
                            string.IsNullOrWhiteSpace(prop.Name)
                            || prop.Value.ValueKind != JsonValueKind.String
                            || string.IsNullOrWhiteSpace(prop.Value.GetString())))
                        return "question_correct_answer_invalid";
                    return HasValidAcceptedSynonyms(question.AcceptedSynonymsJson, allowObject: true)
                        ? null
                        : "question_accepted_variants_invalid";
                }

                default:
                    return "question_type_unknown";
            }
        }
        catch (JsonException)
        {
            return "question_answer_key_invalid";
        }
    }

    private static bool IsValidMcqLetter(string? value, int optionCount)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length != 1)
            return false;
        var index = char.ToUpperInvariant(value.Trim()[0]) - 'A';
        return index >= 0 && index < optionCount;
    }

    private static string? ReadOptionLabel(JsonElement option)
    {
        if (option.ValueKind == JsonValueKind.String)
            return option.GetString()?.Trim();
        if (option.ValueKind != JsonValueKind.Object)
            return null;

        foreach (var property in option.EnumerateObject())
        {
            if (property.Name is not ("id" or "value" or "label" or "text" or "title" or "letter" or "key")
                || property.Value.ValueKind != JsonValueKind.String)
                return null;
        }

        foreach (var property in option.EnumerateObject())
        {
            if (property.Name is not ("label" or "text" or "title" or "value" or "letter" or "key")
                || property.Value.ValueKind != JsonValueKind.String)
                continue;
            var value = property.Value.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return null;
    }

    private static bool HasValidAcceptedSynonyms(string? json, bool allowObject)
    {
        if (string.IsNullOrWhiteSpace(json)) return true;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Array)
            {
                return document.RootElement.EnumerateArray().All(item =>
                    item.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(item.GetString()));
            }

            if (!allowObject || document.RootElement.ValueKind != JsonValueKind.Object)
                return false;
            return document.RootElement.EnumerateObject().All(property =>
                !string.IsNullOrWhiteSpace(property.Name)
                && property.Value.ValueKind == JsonValueKind.Array
                && property.Value.EnumerateArray().All(item =>
                    item.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(item.GetString())));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsMultipleChoice(ReadingQuestionType type)
        => type is ReadingQuestionType.MultipleChoice3
            or ReadingQuestionType.MultipleChoice4
            or ReadingQuestionType.MultipleChoiceFlexible;

    private static bool TryReadMultipleSelections(
        string? userAnswerJson,
        out IReadOnlyList<string> selections)
    {
        selections = Array.Empty<string>();
        if (string.IsNullOrWhiteSpace(userAnswerJson)) return false;

        try
        {
            using var document = JsonDocument.Parse(userAnswerJson);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return false;

            var values = document.RootElement.EnumerateArray()
                .Select(item => item.ValueKind == JsonValueKind.String
                    ? item.GetString()
                    : item.GetRawText())
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value!.Trim())
                .ToArray();
            selections = values;
            return values.Length > 1;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    // ── Grader strategies ────────────────────────────────────────────────

    private (bool isCorrect, int points) GradeOne(
        ReadingQuestion q,
        ReadingAnswer a,
        ReadingResolvedPolicy policy,
        ReadingAttemptMode mode,
        ReadingPartCode partCode)
    {
        try
        {
            var strictPartA = partCode == ReadingPartCode.A;
            return q.QuestionType switch
            {
                ReadingQuestionType.MultipleChoice3 or
                ReadingQuestionType.MultipleChoice4 or
                ReadingQuestionType.MultipleChoiceFlexible => GradeMcq(q, a),

                ReadingQuestionType.MatchingTextReference => strictPartA
                    ? GradeStrictSingleLetter(q, a)
                    : GradeMatching(q, a, policy),

                ReadingQuestionType.ShortAnswer or
                ReadingQuestionType.SentenceCompletion => strictPartA
                    ? GradeStrictTextAnswer(q, a, policy)
                    : GradeShortAnswer(q, a, policy),

                ReadingQuestionType.FillInBlank => GradeShortAnswer(q, a, policy),

                ReadingQuestionType.ShortAnswerLabeled => GradeLabeledShortAnswer(q, a, policy),

                _ => ApplyUnknownFallback(q, a, policy),
            };
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Grading exception for question {QuestionId} type {Type} — applying fallback policy.",
                q.Id, q.QuestionType);
            return ApplyUnknownFallback(q, a, policy);
        }
    }

    private static (bool, int) GradeMcq(ReadingQuestion q, ReadingAnswer a)
    {
        var correct = JsonSerializer.Deserialize<string>(q.CorrectAnswerJson)?.Trim().ToUpperInvariant();
        string user;
        try { user = JsonSerializer.Deserialize<string>(a.UserAnswerJson)?.Trim().ToUpperInvariant() ?? ""; }
        catch (JsonException) { user = (a.UserAnswerJson ?? "").Trim().ToUpperInvariant(); }

        // Wave 1.1.1 dual-read: if user answer looks like an option ID, resolve to letter
        if (user.StartsWith("OPT-", StringComparison.OrdinalIgnoreCase))
            user = ResolveOptionIdToLetter(q.OptionsJson, user) ?? user;

        var ok = !string.IsNullOrEmpty(correct) && correct == user;
        return (ok, ok ? q.Points : 0);
    }

    private static (bool, int) GradeLabeledShortAnswer(ReadingQuestion q, ReadingAnswer a, ReadingResolvedPolicy policy)
    {
        if (!TryParseStringMap(q.CorrectAnswerJson, out var correctAnswers)
            || !TryParseStringMap(a.UserAnswerJson, out var userAnswers))
        {
            return GradeShortAnswer(q, a, policy);
        }

        if (correctAnswers.Count == 0 || userAnswers.Count != correctAnswers.Count)
            return (false, 0);

        ParseLabeledSynonyms(q.AcceptedSynonymsJson, out var globalSynonyms, out var labeledSynonyms);

        foreach (var (label, correctValue) in correctAnswers)
        {
            if (!userAnswers.TryGetValue(label, out var userValue))
                return (false, 0);

            var candidates = new List<string> { correctValue };
            if (labeledSynonyms.TryGetValue(label, out var labelSyns))
            {
                candidates.AddRange(labelSyns);
            }
            else if (globalSynonyms is not null)
            {
                candidates.AddRange(globalSynonyms);
            }

            var matched = candidates.Any(candidate =>
                StringsMatch(
                    ApplyTextNormalization(userValue, policy),
                    ApplyTextNormalization(candidate, policy),
                    EffectiveCaseSensitive(q, policy),
                    policy.ShortAnswerNormalisation));
            if (!matched)
                return (false, 0);
        }

        return (true, q.Points);
    }

    /// <summary>
    /// Resolves an option ID (e.g. "opt-abc123def456") to its letter (e.g. "A")
    /// by searching the enriched OptionsJson. Returns null if not found.
    /// </summary>
    private static string? ResolveOptionIdToLetter(string optionsJson, string optionId)
    {
        try
        {
            using var doc = JsonDocument.Parse(optionsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var opt in doc.RootElement.EnumerateArray())
            {
                if (opt.ValueKind != JsonValueKind.Object) continue;
                if (opt.TryGetProperty("id", out var idProp)
                    && string.Equals(idProp.GetString(), optionId, StringComparison.OrdinalIgnoreCase)
                    && opt.TryGetProperty("letter", out var letterProp))
                {
                    return letterProp.GetString()?.Trim().ToUpperInvariant();
                }
            }
        }
        catch (JsonException) { /* malformed options — cannot resolve */ }
        return null;
    }

    /// <summary>
    /// Phase 4 — when a learner picks a wrong MCQ option that the author
    /// tagged with a distractor category, cache it on the answer for fast
    /// analytics. Silent on parse errors / missing metadata: this is purely
    /// informational and must never block grading.
    /// </summary>
    private static ReadingDistractorCategory? ResolveSelectedDistractor(ReadingQuestion q, ReadingAnswer a)
    {
        if (q.QuestionType != ReadingQuestionType.MultipleChoice3
            && q.QuestionType != ReadingQuestionType.MultipleChoice4
            && q.QuestionType != ReadingQuestionType.MultipleChoiceFlexible)
            return null;
        if (string.IsNullOrWhiteSpace(q.OptionDistractorsJson)) return null;

        string user;
        try { user = JsonSerializer.Deserialize<string>(a.UserAnswerJson)?.Trim().ToUpperInvariant() ?? ""; }
        catch (JsonException) { user = (a.UserAnswerJson ?? "").Trim().ToUpperInvariant(); }
        if (user.Length == 0) return null;

        try
        {
            using var doc = JsonDocument.Parse(q.OptionDistractorsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name.Trim(), user, StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.String
                    && Enum.TryParse<ReadingDistractorCategory>(prop.Value.GetString(), ignoreCase: true, out var cat))
                {
                    return cat;
                }
            }
        }
        catch (JsonException) { /* malformed metadata — drop silently */ }
        return null;
    }

    private static (bool, int) GradeMatching(ReadingQuestion q, ReadingAnswer a, ReadingResolvedPolicy policy)
    {
        var correct = ParseStringSet(q.CorrectAnswerJson);
        var user = ParseStringSet(a.UserAnswerJson);
        if (correct.Count == 0) return (false, 0);

        // Listening/Reading v1.1 does not award partial credit for a Part A
        // matching response. The exact set must match the versioned key.
        var allRight = correct.SetEquals(user);
        return (allRight, allRight ? q.Points : 0);
    }

    private static (bool, int) GradeStrictSingleLetter(ReadingQuestion q, ReadingAnswer a)
    {
        var correct = ParseJsonString(q.CorrectAnswerJson)?.Trim();
        var user = ParseJsonString(a.UserAnswerJson)?.Trim();
        var ok = correct is "A" or "B" or "C" or "D"
            && string.Equals(user, correct, StringComparison.Ordinal);
        return (ok, ok ? q.Points : 0);
    }

    /// <summary>
    /// Authored accepted answers (the printed key's alternatives) always earn full credit (owner decision 23 Oct 2026, as in
    /// Listening). The captured <c>ShortAnswerAcceptSynonyms</c> flag no longer switches them off; fuzzy matching, unlisted
    /// synonyms and genuine misspellings are still refused.
    /// </summary>
    private static bool AcceptsAuthoredVariants(ReadingResolvedPolicy policy) => true;

    private static (bool, int) GradeStrictTextAnswer(ReadingQuestion q, ReadingAnswer a, ReadingResolvedPolicy policy)
    {
        var correct = ParseJsonString(q.CorrectAnswerJson);
        var user = ParseJsonString(a.UserAnswerJson);
        if (correct is null || user is null) return (false, 0);

        // STRICT spelling: apply only the captured named normalization profile,
        // then compare. NO punctuation/unit folding, Levenshtein, or inferred
        // synonyms are allowed. Explicitly authored variants are the only
        // additional accepted answers, and the owner policy controls whether
        // those variants are active for this attempt.
        var candidates = new List<string> { correct };
        if (AcceptsAuthoredVariants(policy))
        {
            ParseLabeledSynonyms(q.AcceptedSynonymsJson, out var globalSynonyms, out _);
            if (globalSynonyms is not null)
                candidates.AddRange(globalSynonyms);
        }

        var nu = Normalise(ApplyTextNormalization(user, policy), policy.ShortAnswerNormalisation);
        var caseInsensitive = !EffectiveCaseSensitive(q, policy);
        var ok = candidates.Any(candidate =>
        {
            var nc = Normalise(ApplyTextNormalization(candidate, policy), policy.ShortAnswerNormalisation);
            return caseInsensitive
                ? string.Equals(nu, nc, StringComparison.OrdinalIgnoreCase)
                : string.Equals(nu, nc, StringComparison.Ordinal);
        });
        return (ok, ok ? q.Points : 0);
    }

    private static (bool, int) GradeShortAnswer(ReadingQuestion q, ReadingAnswer a, ReadingResolvedPolicy policy)
    {
        string correct;
        try { correct = JsonSerializer.Deserialize<string>(q.CorrectAnswerJson) ?? ""; }
        catch (JsonException) { correct = q.CorrectAnswerJson; }

        string user;
        try { user = JsonSerializer.Deserialize<string>(a.UserAnswerJson) ?? ""; }
        catch (JsonException) { user = a.UserAnswerJson ?? ""; }

        var candidates = new List<string> { correct };
        if (AcceptsAuthoredVariants(policy) && !string.IsNullOrWhiteSpace(q.AcceptedSynonymsJson))
        {
            try
            {
                var syns = JsonSerializer.Deserialize<string[]>(q.AcceptedSynonymsJson!);
                if (syns is not null) candidates.AddRange(syns);
            }
            catch (JsonException) { /* malformed — fall through with primary only */ }
        }

        foreach (var c in candidates)
        {
            if (StringsMatch(
                    ApplyTextNormalization(user, policy),
                    ApplyTextNormalization(c, policy),
                    EffectiveCaseSensitive(q, policy),
                    policy.ShortAnswerNormalisation))
                return (true, q.Points);
        }
        return (false, 0);
    }

    private static string? FindAcceptedVariant(
        ReadingQuestion q,
        ReadingAnswer a,
        ReadingResolvedPolicy policy)
    {
        if (!AcceptsAuthoredVariants(policy)
            || q.QuestionType is not (ReadingQuestionType.ShortAnswer
                or ReadingQuestionType.SentenceCompletion
                or ReadingQuestionType.FillInBlank
                or ReadingQuestionType.ShortAnswerLabeled))
        {
            return null;
        }

        if (q.QuestionType == ReadingQuestionType.ShortAnswerLabeled
            && TryParseStringMap(q.CorrectAnswerJson, out var correctMap)
            && TryParseStringMap(a.UserAnswerJson, out var userMap))
        {
            ParseLabeledSynonyms(q.AcceptedSynonymsJson, out var globalSynonyms, out var labeledSynonyms);
            foreach (var (label, correctValue) in correctMap)
            {
                if (!userMap.TryGetValue(label, out var userValue)) continue;
                var variants = labeledSynonyms.TryGetValue(label, out var labelVariants)
                    ? labelVariants
                    : globalSynonyms ?? Array.Empty<string>();
                foreach (var variant in variants)
                {
                    if (StringsMatch(
                            ApplyTextNormalization(userValue, policy),
                            ApplyTextNormalization(variant, policy),
                            EffectiveCaseSensitive(q, policy),
                            policy.ShortAnswerNormalisation)
                        && !StringsMatch(
                            ApplyTextNormalization(userValue, policy),
                            ApplyTextNormalization(correctValue, policy),
                            EffectiveCaseSensitive(q, policy),
                            policy.ShortAnswerNormalisation))
                    {
                        return variant.Trim();
                    }
                }
            }

            return null;
        }

        var correct = ParseJsonString(q.CorrectAnswerJson);
        var user = ParseJsonString(a.UserAnswerJson);
        if (correct is null || user is null) return null;

        ParseLabeledSynonyms(q.AcceptedSynonymsJson, out var synonyms, out _);
        foreach (var variant in synonyms ?? Array.Empty<string>())
        {
            if (StringsMatch(
                    ApplyTextNormalization(user, policy),
                    ApplyTextNormalization(variant, policy),
                    EffectiveCaseSensitive(q, policy),
                    policy.ShortAnswerNormalisation)
                && !StringsMatch(
                    ApplyTextNormalization(user, policy),
                    ApplyTextNormalization(correct, policy),
                    EffectiveCaseSensitive(q, policy),
                    policy.ShortAnswerNormalisation))
            {
                return variant.Trim();
            }
        }

        return null;
    }

    private static (bool, int) ApplyUnknownFallback(ReadingQuestion q, ReadingAnswer a, ReadingResolvedPolicy policy)
    {
        return policy.UnknownTypeFallbackPolicy switch
        {
            // Listening/Reading v1.1 is fail-closed: an unknown or corrupt
            // question type must never receive credit from a permissive legacy
            // policy value. Keep the legacy setting readable for snapshot
            // compatibility, but treat it as zero-credit at the grader.
            "grade_as_correct" => (false, 0),
            "fail_grading" => throw new InvalidOperationException(
                $"Grader refused for question {q.Id} type {q.QuestionType} per fallback policy."),
            _ /* skip_with_zero */ => (false, 0),
        };
    }

    private static bool StringsMatch(string a, string b, bool caseSensitive, string normalisation)
    {
        if (a is null || b is null) return false;
        var na = Normalise(a, normalisation);
        var nb = Normalise(b, normalisation);

        // Decision 4 — hard-lock strictness everywhere: NO fuzzy/Levenshtein
        // ACCEPTANCE in any mode/policy. A stale `fuzzy_levenshtein_1`
        // normalisation degrades to exact match. (Levenshtein survives only in
        // ClassifyMiss for analytics labelling, never for grading.)
        return caseSensitive
            ? string.Equals(na, nb, StringComparison.Ordinal)
            : string.Equals(na, nb, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalise(string s, string strategy) => strategy switch
    {
        "exact" => s,
        "trim_only" => s.Trim(),
        "trim_collapse" => CollapseWhitespace(s.Trim()),
        "trim_collapse_case_insensitive" => CollapseWhitespace(s.Trim()),
        // Legacy fuzzy and unknown policy names fail closed to exact matching;
        // neither stale configuration nor malformed snapshots may grant
        // additional normalization or fuzzy acceptance.
        _ => s,
    };

    private static bool EffectiveCaseSensitive(
        ReadingQuestion question,
        ReadingResolvedPolicy policy)
        => question.CaseSensitive
            && !string.Equals(
                policy.ShortAnswerNormalisation,
                "trim_collapse_case_insensitive",
                StringComparison.OrdinalIgnoreCase);

    // R04.2: true when the two normalised answers differ ONLY by a
    // singular/plural inflection (trailing s/es, or y -> ies). Analytics
    // labelling only — such an answer is still graded WRONG.
    private static bool IsNumberFormDifference(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        var x = a.ToUpperInvariant();
        var y = b.ToUpperInvariant();
        if (string.Equals(x, y, StringComparison.Ordinal)) return false;
        foreach (var (s, p) in new[] { (x, y), (y, x) })
        {
            if (p == s + "S" || p == s + "ES") return true;
            if (s.Length > 1 && s.EndsWith("Y", StringComparison.Ordinal) && p == s[..^1] + "IES") return true;
        }
        return false;
    }

    private static bool LevenshteinDistanceAtMostOne(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.Ordinal)) return true;
        if (Math.Abs(a.Length - b.Length) > 1) return false;

        var edits = 0;
        var i = 0;
        var j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] == b[j])
            {
                i++;
                j++;
                continue;
            }

            edits++;
            if (edits > 1) return false;

            if (a.Length == b.Length)
            {
                i++;
                j++;
            }
            else if (a.Length > b.Length)
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        if (i < a.Length || j < b.Length) edits++;
        return edits <= 1;
    }

    private static string CollapseWhitespace(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var sb = new StringBuilder(s.Length);
        var prevSpace = false;
        foreach (var ch in s)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace) sb.Append(' ');
                prevSpace = true;
            }
            else { sb.Append(ch); prevSpace = false; }
        }
        return sb.ToString();
    }

    // ── Wave 1 — text normalisation shared by Part A and B/C grading ─────

    /// <summary>
    /// Legacy text-normalisation hook. v1.1 strict marking deliberately leaves
    /// punctuation, hyphenation, and number/unit forms untouched; allowed
    /// behavior is controlled only by <see cref="ReadingResolvedPolicy.ShortAnswerNormalisation"/>
    /// and explicit authored variants.
    /// </summary>
    private static string ApplyTextNormalization(string s, ReadingResolvedPolicy policy)
    {
        _ = policy;
        return s ?? string.Empty;
    }

    /// <summary>
    /// Wave 1 — classify why a graded answer was missed. Returns null for a
    /// correct answer. Priority order mirrors the documented decision list:
    /// blank → spelling → distractor → wrong_text → incomplete → wrong.
    /// </summary>
    private static string? ClassifyMiss(
        ReadingQuestion q,
        ReadingAnswer a,
        ReadingResolvedPolicy policy,
        ReadingPartCode partCode,
        bool isCorrect)
    {
        if (isCorrect) return null;

        var userRaw = ParseJsonString(a.UserAnswerJson) ?? a.UserAnswerJson ?? string.Empty;
        if (string.IsNullOrWhiteSpace(userRaw)) return "blank";

        var isPartATyped = partCode == ReadingPartCode.A
            && q.QuestionType is ReadingQuestionType.ShortAnswer
                or ReadingQuestionType.SentenceCompletion;

        string? nu = null, nc = null;
        if (isPartATyped)
        {
            var correctRaw = ParseJsonString(q.CorrectAnswerJson) ?? string.Empty;
            nu = CollapseWhitespace(ApplyTextNormalization(userRaw.Trim(), policy));
            nc = CollapseWhitespace(ApplyTextNormalization(correctRaw.Trim(), policy));

            // R04.2 singular/plural — still WRONG, but labelled distinctly for
            // analytics. Checked before "spelling" so a plural inflection is not
            // mislabelled as a one-edit typo.
            if (!string.IsNullOrEmpty(nc) && IsNumberFormDifference(nu, nc))
            {
                return "number_form";
            }

            // "spelling": would have been right but for case/spelling — a
            // case-insensitive normalised match or a single-edit typo.
            if (!string.IsNullOrEmpty(nc)
                && (string.Equals(nu, nc, StringComparison.OrdinalIgnoreCase)
                    || LevenshteinDistanceAtMostOne(nu.ToUpperInvariant(), nc.ToUpperInvariant())))
            {
                return "spelling";
            }
        }

        if ((q.QuestionType is ReadingQuestionType.MultipleChoice3
                or ReadingQuestionType.MultipleChoice4
                or ReadingQuestionType.MultipleChoiceFlexible)
            && a.SelectedDistractorCategory is not null)
        {
            return "distractor";
        }

        if (q.QuestionType == ReadingQuestionType.MatchingTextReference)
        {
            return "wrong_text";
        }

        if (isPartATyped && nu is not null && nc is not null
            && nu.Length > 0 && nc.Length > nu.Length
            && nc.Contains(nu, StringComparison.OrdinalIgnoreCase))
        {
            return "incomplete";
        }

        return "wrong";
    }

    private static HashSet<string> ParseStringSet(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            var root = JsonDocument.Parse(json).RootElement;
            return root.ValueKind switch
            {
                JsonValueKind.Array => root.EnumerateArray()
                    .Select(e => (e.ValueKind == JsonValueKind.String ? e.GetString() : e.GetRawText()) ?? "")
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s.Trim().ToUpperInvariant())
                    .ToHashSet(),
                JsonValueKind.String => new HashSet<string> { root.GetString()!.Trim().ToUpperInvariant() },
                _ => new()
            };
        }
        catch (JsonException) { return new(); }
    }

    private static string? ParseJsonString(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<string>(json); }
        catch (JsonException) { return null; }
    }

    private static bool TryParseStringMap(string? json, out Dictionary<string, string> values)
    {
        values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(json)) return false;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return false;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.String)
                    return false;

                var key = prop.Name.Trim();
                if (key.Length == 0)
                    return false;

                values[key] = prop.Value.GetString() ?? string.Empty;
            }

            return values.Count > 0;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void ParseLabeledSynonyms(
        string? json,
        out string[]? globalSynonyms,
        out Dictionary<string, string[]> labeledSynonyms)
    {
        globalSynonyms = null;
        labeledSynonyms = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(json)) return;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                var global = new List<string>();
                foreach (var item in doc.RootElement.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } s)
                        global.Add(s);
                }

                if (global.Count > 0)
                    globalSynonyms = global.ToArray();
                return;
            }

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(prop.Name) || prop.Value.ValueKind != JsonValueKind.Array)
                    continue;

                var list = new List<string>();
                foreach (var item in prop.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } s)
                        list.Add(s);
                }

                if (list.Count > 0)
                    labeledSynonyms[prop.Name.Trim()] = list.ToArray();
            }
        }
        catch (JsonException)
        {
            // Malformed synonyms are ignored; grading still falls back to the primary answer.
        }
    }

    /// <summary>
    /// Phase 3 Error Bank — keep <see cref="ReadingErrorBankEntry"/> rows
    /// in sync with this attempt's grading. Wrong answers upsert an entry
    /// (incrementing TimesWrong + LastSeenWrongAt). Correct answers on a
    /// previously-missed question resolve the entry.
    /// </summary>
    private async Task UpdateErrorBankAsync(
        ReadingAttempt attempt,
        IReadOnlyDictionary<string, ReadingQuestion> questionById,
        CancellationToken ct)
    {
        if (attempt.Answers.Count == 0) return;

        var questionIds = attempt.Answers.Select(a => a.ReadingQuestionId).ToList();
        var existing = await db.ReadingErrorBankEntries
            .Where(e => e.UserId == attempt.UserId && questionIds.Contains(e.ReadingQuestionId))
            .ToListAsync(ct);
        var byQ = existing.ToDictionary(e => e.ReadingQuestionId);
        var now = DateTimeOffset.UtcNow;

        foreach (var ans in attempt.Answers)
        {
            if (!questionById.TryGetValue(ans.ReadingQuestionId, out var q)) continue;
            var partCode = await ResolvePartCodeAsync(q, ct);
            byQ.TryGetValue(ans.ReadingQuestionId, out var entry);

            // A corrupted single-answer MCQ is held for administrator review,
            // not treated as a learner error. Do not seed or mutate the
            // ordinary Error Bank from an indeterminate mark.
            if (IsIntegrityReviewReason(ans.MissReason))
            {
                continue;
            }

            if (ans.IsCorrect == true)
            {
                if (entry is { IsResolved: false })
                {
                    entry.IsResolved = true;
                    entry.ResolvedAt = now;
                    entry.ResolvedReason = "answered_correctly";
                }
                continue;
            }

            // A cleared answer is unanswered, the same as no answer row: it neither seeds nor bumps the Error Bank.
            if (!ReadingReviewProjection.IsAnswered(ans.UserAnswerJson)) continue;

            if (entry is null)
            {
                entry = new ReadingErrorBankEntry
                {
                    Id = Guid.NewGuid().ToString("N"),
                    UserId = attempt.UserId,
                    ReadingQuestionId = ans.ReadingQuestionId,
                    PaperId = attempt.PaperId,
                    PartCode = partCode,
                    LastWrongAttemptId = attempt.Id,
                    FirstSeenWrongAt = now,
                    LastSeenWrongAt = now,
                    TimesWrong = 1,
                    IsResolved = false,
                };
                db.ReadingErrorBankEntries.Add(entry);
                byQ[ans.ReadingQuestionId] = entry;
            }
            else
            {
                entry.LastWrongAttemptId = attempt.Id;
                entry.LastSeenWrongAt = now;
                entry.TimesWrong += 1;
                entry.PartCode = partCode;
                entry.PaperId = attempt.PaperId;
                if (entry.IsResolved)
                {
                    entry.IsResolved = false;
                    entry.ResolvedAt = null;
                    entry.ResolvedReason = null;
                }
            }
        }
    }

    private async Task<ReadingPartCode> ResolvePartCodeAsync(ReadingQuestion q, CancellationToken ct)
    {
        if (q.Part is not null) return q.Part.PartCode;
        var code = await db.ReadingParts.AsNoTracking()
            .Where(p => p.Id == q.ReadingPartId)
            .Select(p => (ReadingPartCode?)p.PartCode)
            .FirstOrDefaultAsync(ct);
        return code ?? ReadingPartCode.A;
    }

    private async Task<ReadingGradingResult> BuildResultFromExistingAsync(
        ReadingAttempt attempt, int raw, CancellationToken ct)
    {
        var ansMap = attempt.Answers.ToDictionary(x => x.ReadingQuestionId);
        var partIds = await db.ReadingParts
            .Where(p => p.PaperId == attempt.PaperId)
            .Select(p => p.Id)
            .ToListAsync(ct);
        var questions = await db.ReadingQuestions
            .Where(q => partIds.Contains(q.ReadingPartId))
            .ToListAsync(ct);

        // Subset modes only include their in-scope questions in the
        // returned details + counts.
        var isSubsetPracticeMode = IsSubsetPracticeMode(attempt.Mode);
        var scopeIds = ParseScopeQuestionIds(attempt);
        if (isSubsetPracticeMode)
        {
            questions = questions.Where(q => scopeIds?.Contains(q.Id) == true).ToList();
        }

        int correct = 0, wrong = 0, invalid = 0, unans = 0;
        var details = new List<ReadingAnswerResult>(questions.Count);
        foreach (var q in questions)
        {
            if (!ansMap.TryGetValue(q.Id, out var a))
            {
                unans++;
                details.Add(new(q.Id, q.QuestionType.ToString(), false, 0, q.Points));
                continue;
            }
            var isInvalid = IsIntegrityReviewReason(a.MissReason);
            var ok = a.IsCorrect ?? false;
            if (isInvalid) invalid++;
            else if (ok) correct++;
            else if (ReadingReviewProjection.IsAnswered(a.UserAnswerJson)) wrong++;
            else unans++;
            details.Add(new(q.Id, q.QuestionType.ToString(), ok, a.PointsEarned, q.Points, a.MissReason, isInvalid));
        }

        var hasApprovedConversion = !attempt.RequiresAdminReview
            && !IsSubsetPracticeMode(attempt.Mode)
            && attempt.MaxRawScore == ReadingStructureService.CanonicalMaxRawScore
            && attempt.ScaledScore.HasValue
            && !string.IsNullOrWhiteSpace(attempt.ScoreConversionTableVersionKey)
            && attempt.ScoreConversionPassed.HasValue;
        var scaled = hasApprovedConversion ? attempt.ScaledScore : null;
        var grade = hasApprovedConversion ? attempt.ScoreConversionGrade ?? "—" : "—";
        return new ReadingGradingResult(
            raw, attempt.MaxRawScore, scaled, grade,
            correct, wrong, unans, details,
            hasApprovedConversion ? attempt.ScoreConversionTableVersionKey : null,
            hasApprovedConversion
                ? null
                : attempt.RequiresAdminReview
                    ? ResolveReviewReason(attempt)
                    : "score_conversion_unavailable",
            hasApprovedConversion ? attempt.ScoreConversionGrade : null,
            hasApprovedConversion ? attempt.ScoreConversionPassed : null,
            InvalidCount: invalid);
    }

    private static string ResolveReviewReason(ReadingAttempt attempt)
    {
        if (attempt.Answers.Any(a => a.MissReason == MultipleSelectionReviewReason))
            return MultipleSelectionReviewReason;
        if (attempt.Answers.Any(a => a.MissReason == QuestionIntegrityReviewReason))
            return QuestionIntegrityReviewReason;
        return attempt.AdminReviewReason ?? QuestionIntegrityReviewReason;
    }

    private async Task<ReadingResolvedPolicy> ResolvePolicyForAttemptAsync(ReadingAttempt attempt, CancellationToken ct)
    {
        var requiresGovernedSnapshot = !string.IsNullOrWhiteSpace(attempt.MarkingPolicyVersionId);
        if (string.IsNullOrWhiteSpace(attempt.PolicySnapshotJson))
        {
            if (requiresGovernedSnapshot)
                throw new InvalidOperationException("assessment_marking_policy_snapshot_missing");

            return await policyService.ResolveForUserAsync(attempt.UserId, ct);
        }

        try
        {
            using var document = JsonDocument.Parse(attempt.PolicySnapshotJson);
            if (!document.RootElement.TryGetProperty("markingPolicy", out var markingPolicyElement)
                || markingPolicyElement.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                if (requiresGovernedSnapshot)
                    throw new InvalidOperationException("assessment_marking_policy_snapshot_missing");

                return await policyService.ResolveForUserAsync(attempt.UserId, ct);
            }

            if (requiresGovernedSnapshot)
            {
                var versionKey = document.RootElement.TryGetProperty("markingPolicyVersionKey", out var versionElement)
                    && versionElement.ValueKind == JsonValueKind.String
                    ? versionElement.GetString()?.Trim()
                    : null;
                if (string.IsNullOrWhiteSpace(versionKey))
                    throw new InvalidOperationException("assessment_marking_policy_snapshot_missing");

                var storedVersionKey = await db.AssessmentMarkingPolicyVersions
                    .AsNoTracking()
                    .Where(policy => policy.Id == attempt.MarkingPolicyVersionId)
                    .Select(policy => policy.VersionKey)
                    .SingleOrDefaultAsync(ct);
                if (string.IsNullOrWhiteSpace(storedVersionKey))
                    throw new InvalidOperationException("assessment_marking_policy_snapshot_invalid");
                if (!string.Equals(storedVersionKey, versionKey, StringComparison.Ordinal))
                    throw new InvalidOperationException("assessment_marking_policy_snapshot_version_mismatch");
            }

            var snapshot = JsonSerializer.Deserialize<ReadingResolvedPolicy>(attempt.PolicySnapshotJson);
            if (snapshot is not null
                && !string.IsNullOrWhiteSpace(snapshot.PartATimerStrictness)
                && !string.IsNullOrWhiteSpace(snapshot.ShortAnswerNormalisation)
                && !string.IsNullOrWhiteSpace(snapshot.UnknownTypeFallbackPolicy))
            {
                return ApplyGovernedMarkingPolicy(snapshot, attempt.PolicySnapshotJson);
            }

            if (requiresGovernedSnapshot)
                throw new InvalidOperationException("assessment_marking_policy_snapshot_invalid");
        }
        catch (JsonException)
        {
            if (requiresGovernedSnapshot)
                throw new InvalidOperationException("assessment_marking_policy_snapshot_invalid_json");
        }

        // Legacy attempts created before governed policy versioning remain
        // readable. New governed attempts never fall back to mutable policy.
        return await policyService.ResolveForUserAsync(attempt.UserId, ct);
    }

    private static ReadingQuestion ApplyKeyCorrection(ReadingQuestion question, string snapshotJson)
    {
        if (string.IsNullOrWhiteSpace(snapshotJson))
            throw new InvalidOperationException("remark_key_snapshot_required");

        using var document = JsonDocument.Parse(snapshotJson);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("remark_key_snapshot_invalid_json");
        var root = document.RootElement;
        var hasCorrectJson = root.TryGetProperty("correctAnswerJson", out var correctJson);
        var hasCorrect = hasCorrectJson || root.TryGetProperty("correctAnswer", out correctJson);
        var hasAcceptedJson = root.TryGetProperty("acceptedSynonymsJson", out var acceptedJson);
        var hasAccepted = hasAcceptedJson || root.TryGetProperty("acceptedVariants", out acceptedJson);
        if (!hasCorrect && !hasAccepted)
            throw new InvalidOperationException("remark_key_snapshot_missing_key");

        var correctedAnswer = hasCorrect
            ? hasCorrectJson && correctJson.ValueKind == JsonValueKind.String
                ? correctJson.GetString() ?? "null"
                : correctJson.ValueKind == JsonValueKind.String
                    ? JsonSerializer.Serialize(correctJson.GetString())
                    : correctJson.GetRawText()
            : question.CorrectAnswerJson;
        var correctedVariants = hasAccepted
            ? hasAcceptedJson && acceptedJson.ValueKind == JsonValueKind.String
                ? acceptedJson.GetString()
                : acceptedJson.ValueKind == JsonValueKind.Null ? null : acceptedJson.GetRawText()
            : question.AcceptedSynonymsJson;

        return new ReadingQuestion
        {
            Id = question.Id,
            ReadingPartId = question.ReadingPartId,
            ReadingSectionId = question.ReadingSectionId,
            ReadingTextId = question.ReadingTextId,
            DisplayOrder = question.DisplayOrder,
            Points = question.Points,
            QuestionType = question.QuestionType,
            Stem = question.Stem,
            OptionsJson = question.OptionsJson,
            ParagraphIndex = question.ParagraphIndex,
            CorrectAnswerJson = correctedAnswer,
            AcceptedSynonymsJson = correctedVariants,
            CaseSensitive = question.CaseSensitive,
            ExplanationMarkdown = question.ExplanationMarkdown,
            SkillTag = question.SkillTag,
            Difficulty = question.Difficulty,
            EvidenceSentence = question.EvidenceSentence,
            DistractorRationaleJson = question.DistractorRationaleJson,
            OptionDistractorsJson = question.OptionDistractorsJson,
            BoxExplanationsJson = question.BoxExplanationsJson,
            ReviewState = question.ReviewState,
            LatestReviewNote = question.LatestReviewNote,
            CreatedAt = question.CreatedAt,
            UpdatedAt = question.UpdatedAt,
        };
    }

    private sealed record KeyCorrection(string QuestionRevisionId, string NewKeySnapshotJson);

    /// <summary>
    /// The questions as they are marked when the paper was republished after the attempt started: the stored snapshot of the
    /// revision the attempt started on (<see cref="PinnedSnapshotSource"/>) or the keys an administrator reviewed
    /// (<see cref="ReviewedKeysSource"/>). Keyed by question id.
    /// </summary>
    private sealed record PinnedKeys(
        string Source,
        IReadOnlyDictionary<string, ReadingQuestion> Questions,
        string? ActorId,
        string? Reason);

    private sealed record MultipleSelectionIntegrityIssue(
        string QuestionId,
        int QuestionNumber,
        string PartCode,
        IReadOnlyList<string> Selections);

    private sealed record QuestionIntegrityIssue(
        string QuestionId,
        int QuestionNumber,
        string Reason);

    private static ReadingResolvedPolicy ApplyGovernedMarkingPolicy(
        ReadingResolvedPolicy policy,
        string snapshotJson)
    {
        if (string.IsNullOrWhiteSpace(snapshotJson)) return policy;
        try
        {
            using var document = JsonDocument.Parse(snapshotJson);
            if (!document.RootElement.TryGetProperty("markingPolicy", out var element))
                return policy;
            var policyJson = element.ValueKind == JsonValueKind.String
                ? element.GetString()
                : element.GetRawText();
            var marking = AssessmentMarkingPolicyDocument.Parse(policyJson);
            return policy with
            {
                MatchingAllowPartialCredit = marking.ReadingPartAMatchingPartialCredit,
                PartACaseInsensitive = !marking.CaseSensitive,
            };
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("assessment_marking_policy_snapshot_invalid_json");
        }
        catch (InvalidOperationException)
        {
            throw new InvalidOperationException("assessment_marking_policy_snapshot_invalid");
        }
}
}
