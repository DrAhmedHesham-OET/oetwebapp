using OetLearner.Api.Services.Performance;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Services.Assessment;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.FreePractice;
using OetLearner.Api.Services.MockExams;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Reading;

// ═════════════════════════════════════════════════════════════════════════════
// Reading Attempt Service — Slice R4
//
// Lifecycle:
//   Start   → ReadingAttempt row, InProgress, DeadlineAt set, policy snapshot.
//   Autosave → Upserts ReadingAnswer row for (attempt, question).
//   Submit  → Grading service runs; idempotent on replay.
//   Expire  → Background worker or submit-time check flips abandoned attempts.
//
// Policy (see READING-AUTHORING-POLICY.md):
//   - Per-paper attempt cap + cooldown enforced at Start.
//   - Multiple-concurrent-attempts gate enforced at Start.
//   - Policy snapshotted on the attempt so in-flight state is insulated.
// ═════════════════════════════════════════════════════════════════════════════

public interface IReadingAttemptService
{
    /// <summary>
    /// Start a full-paper Exam attempt. <paramref name="isMockSection"/> is set
    /// when this attempt is the Reading section of a mock — the mock is already
    /// billed once via <c>DeductMockAsync</c>, so the per-paper objective-practice
    /// credit is skipped to avoid double-charging.
    /// </summary>
    Task<ReadingAttemptStarted> StartAsync(string userId, string paperId, CancellationToken ct, bool isMockSection = false);

    /// <summary>
    /// Phase 3: start an attempt in a non-exam mode (Learning / Drill /
    /// MiniTest / ErrorBank). <paramref name="scopeJson"/> is persisted
    /// verbatim on the attempt and must be valid JSON when provided.
    /// Caller is responsible for any question-subset prerequisites; this
    /// service only enforces the per-mode lifecycle rules.
    /// When <paramref name="billObjectivePractice"/> is false the per-paper
    /// objective-practice credit is not consumed (used for mock sections, which
    /// bill a mock credit instead).
    /// When <paramref name="untimed"/> is true this is a Final Developer Brief
    /// item-7 Untimed Practice run: no timer is enforced, and the caller must
    /// already have a prior attempt on this paper or the call throws.
    /// </summary>
    Task<ReadingAttemptStarted> StartInModeAsync(
        string userId,
        string paperId,
        ReadingAttemptMode mode,
        string? scopeJson,
        CancellationToken ct,
        bool billObjectivePractice = true,
        bool untimed = false);

    Task<ReadingAttempt> GetAsync(string userId, string attemptId, CancellationToken ct);

    /// <summary>
    /// Autosave one answer.
    /// </summary>
    /// <param name="elapsedMs">Optional milliseconds the learner spent on
    /// this question between focus and save. Server caps at 14_400_000 ms
    /// (4 h). When supplied, the row's <c>ElapsedMs</c> is set to this
    /// value and <c>TotalElapsedMs</c> is incremented atomically. Pass
    /// <c>null</c> (the default) for legacy callers that do not yet
    /// capture timing.</param>
    /// <param name="confidence">F-070 — optional self-reported confidence in
    /// this answer. When supplied it is stored on the answer row (last value
    /// wins). When <c>null</c> any previously stored rating is left
    /// <b>untouched</b>, so a legacy client, or a save caused only by changing
    /// the answer text, can never erase a rating the learner gave. Null is the
    /// only correct value for "not rated" — it is never defaulted to a level,
    /// because a defaulted rating would later be analysed as a self-report.</param>
    Task SaveAnswerAsync(
        string userId,
        string attemptId,
        string questionId,
        string userAnswerJson,
        int? elapsedMs = null,
        ReadingConfidence? confidence = null,
        CancellationToken ct = default);

    /// <summary>
    /// R08 parity with Listening — persist the learner's rule-out
    /// (strikethrough) + highlight annotations for an in-progress attempt.
    /// <paramref name="annotationsJson"/> is an opaque payload capped at
    /// <see cref="ReadingAttemptService.MaxAnnotationsBytes"/> bytes;
    /// blank/whitespace clears it. Whole-payload last-write-wins; deliberately
    /// never bumps the attempt's <c>RowVersion</c> so it cannot race a
    /// concurrent answer autosave.
    /// </summary>
    Task SaveAnnotationsAsync(
        string userId,
        string attemptId,
        string? annotationsJson,
        CancellationToken ct = default);

    /// <summary>R08 parity — read back the learner's saved annotations payload
    /// (null when none). Owner-scoped.</summary>
    Task<string?> GetAnnotationsAsync(
        string userId,
        string attemptId,
        CancellationToken ct = default);

    Task<ReadingAttemptBreakState> ResumePartABreakAsync(string userId, string attemptId, CancellationToken ct);

    /// <summary>
    /// Ends Part A early at the candidate's request ("Submit Part A" in the
    /// Full Reading Exam), locking Part A immediately and opening the existing
    /// optional break.
    ///
    /// Returns the same <see cref="ReadingAttemptBreakState"/> shape as
    /// <see cref="ResumePartABreakAsync"/> because an early lock lands the
    /// attempt in exactly the pre-break state:
    /// <c>PartABreakResumed: false</c>, <c>PartBCTimerPausedAt</c> = the lock
    /// instant, <c>PartBCPausedSeconds: 0</c>.
    ///
    /// Idempotent: calling it twice, or after Part A's scheduled deadline has
    /// already passed, is a no-op that returns the current state without
    /// writing. Parts B and C still get their full
    /// <c>PartBCTimerMinutes</c> once the candidate resumes -- the unused
    /// Part A time is forfeited, not carried over.
    /// </summary>
    Task<ReadingAttemptBreakState> LockPartAAsync(string userId, string attemptId, CancellationToken ct);

    /// <summary>
    /// Submit an attempt for grading. Idempotent: concurrent or replayed
    /// requests for the same (userId, attemptId) return the same
    /// <see cref="ReadingGradingResult"/> and never re-grade or
    /// double-write audit events. The optional
    /// <paramref name="idempotencyKey"/> is the caller-supplied
    /// <c>Idempotency-Key</c> header; when null a deterministic key is
    /// derived from the attempt id.
    /// </summary>
    Task<ReadingGradingResult> SubmitAsync(
        string userId,
        string attemptId,
        string? idempotencyKey = null,
        CancellationToken ct = default);

    /// <summary>
    /// The learner-side effects of a normal submit, run once for an attempt an administrator released from a revision hold (owner
    /// decision R8, 10 Dec 2026): the matching assignment, the achievement check and the Error DNA evidence. Idempotent: an
    /// assignment completes once, an achievement is awarded once and an Error DNA occurrence is keyed by this attempt, so a
    /// repeated call (or a release retried after a timeout) adds nothing. Best-effort: it never throws.
    /// </summary>
    Task ApplyReleaseFollowUpsAsync(string attemptId, ReadingGradingResult result, CancellationToken ct);

    Task<int> SweepExpiredAsync(CancellationToken ct);

    /// <summary>
    /// The learner closes their own unfinished attempt (bug report 12 Dec 2026). Nothing is marked and credits already used to
    /// start it stay used. Idempotent; refused for a held attempt and for a mock section.
    /// </summary>
    Task AbandonAsync(string userId, string attemptId, CancellationToken ct);
}

public sealed class ReadingAttemptException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}

public sealed record ReadingAttemptStarted(
    string AttemptId,
    DateTimeOffset StartedAt,
    DateTimeOffset DeadlineAt,
    DateTimeOffset PartADeadlineAt,
    DateTimeOffset PartBCDeadlineAt,
    int AnsweredCount,
    bool CanResume,
    ReadingResolvedPolicy Policy,
    string PaperTitle,
    int PartATimerMinutes,
    int PartBCTimerMinutes,
    bool PartABreakAvailable,
    bool PartABreakResumed,
    DateTimeOffset? PartBCTimerPausedAt,
    int PartBCPausedSeconds,
    int PartABreakMaxSeconds,
    DateTimeOffset ServerNow,
    string? FeedbackMessage = null,
    bool IsUntimed = false);

public sealed record ReadingAttemptBreakState(
    string AttemptId,
    DateTimeOffset DeadlineAt,
    DateTimeOffset PartADeadlineAt,
    DateTimeOffset PartBCDeadlineAt,
    bool PartABreakAvailable,
    bool PartABreakResumed,
    DateTimeOffset? PartBCTimerPausedAt,
    int PartBCPausedSeconds,
    int PartABreakMaxSeconds,
    DateTimeOffset ServerNow);

public sealed class ReadingAttemptService(
    LearnerDbContext db,
    IReadingPolicyService policyService,
    IReadingGradingService grader,
    IContentEntitlementService entitlements,
    ILogger<ReadingAttemptService> logger,
    IAiPackageCreditService? aiPackageCreditService = null,
    IAssessmentMarkingPolicyService? markingPolicyService = null,
    GamificationService? gamification = null,
    OetLearner.Api.Services.Companion.IErrorDnaService? errorDna = null,
    OetLearner.Api.Services.FreePractice.IFreePracticeService? freePractice = null) : IReadingAttemptService
{
    public const int PartABreakMaxSeconds = 600;
    private const int MaxIdempotencyRecordKeyLength = 128;
    private const string ReadingExamModeRulebookProfession = "_exam-mode";
    private const string FallbackReadingRulebookVersion = "1.0.0";

    public Task<ReadingAttemptStarted> StartAsync(string userId, string paperId, CancellationToken ct, bool isMockSection = false)
        => StartInModeAsync(userId, paperId, ReadingAttemptMode.Exam, scopeJson: null, ct, billObjectivePractice: !isMockSection);

    /// <summary>Effectively-forever timer budget for Untimed Practice (Final
    /// Developer Brief item 7) — long enough that neither the visible deadline
    /// nor the hourly expiry sweep ever fires, without needing a nullable
    /// DeadlineAt column.</summary>
    private const int UntimedBudgetMinutes = 60 * 24 * 365 * 10;

    public async Task<ReadingAttemptStarted> StartInModeAsync(
        string userId,
        string paperId,
        ReadingAttemptMode mode,
        string? scopeJson,
        CancellationToken ct,
        bool billObjectivePractice = true,
        bool untimed = false)
    {
        if (string.IsNullOrWhiteSpace(userId)) throw new ArgumentException("userId required");

        // Untimed Practice eligibility: only a paper the candidate has already
        // opened/attempted (i.e. the normal 1 Reading credit is already spent)
        // may be reopened untimed — never the full, unattempted library.
        if (untimed)
        {
            var hasPriorAttempt = await db.ReadingAttempts
                .AnyAsync(a => a.UserId == userId && a.PaperId == paperId, ct);
            if (!hasPriorAttempt)
            {
                throw new ReadingAttemptException(
                    "untimed_practice_requires_prior_attempt",
                    "Untimed Practice is only available for papers you have already opened.");
            }
        }

        if (!string.IsNullOrWhiteSpace(scopeJson))
        {
            try { using var _ = JsonDocument.Parse(scopeJson); }
            catch (JsonException)
            {
                throw new ReadingAttemptException("scope_json_invalid", "ScopeJson must be valid JSON.");
            }
        }

        if (IsSubsetMode(mode) && !HasNonEmptyQuestionScope(scopeJson))
        {
            throw new ReadingAttemptException(
                "scope_question_ids_required",
                "Subset practice attempts require at least one scoped question.");
        }

        var isPracticeMode = mode != ReadingAttemptMode.Exam;
        var globalPolicy = await policyService.GetGlobalAsync(ct);

        // A Mock Exam Centre paper opens only as the exam-mode attempt bound to the candidate's own Centre attempt
        // (billObjectivePractice is false only for a mock-bound start); practice, part practice and untimed never reach it.
        var paper = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == paperId && p.SubtestCode == "reading")
            .WhereAttemptableOrOwnMockExam(db, userId, globalPolicy.AllowAttemptOnArchivedPaper,
                allowOwnMockExam: mode == ReadingAttemptMode.Exam && !billObjectivePractice && !untimed)
            .FirstOrDefaultAsync(ct)
            ?? throw new InvalidOperationException("Paper not found.");

        if (!await CanLearnerSeePaperAsync(userId, paper, ct))
            throw new InvalidOperationException("Paper not found.");

        // Gate 0 (Phase 3): subscription / content entitlement. Throws
        // ApiException.PaymentRequired with code "content_locked" when the
        // learner's plan does not grant access to this paper. Free papers
        // (tag "access:free") and admins bypass automatically.
        await entitlements.RequireAccessAsync(userId, paper, ct);

        var policy = await policyService.ResolveForUserAsync(userId, ct);
        var markingPolicyResolver = markingPolicyService ?? new AssessmentMarkingPolicyService(db);
        var markingPolicy = await markingPolicyResolver.ResolveAsync("reading", "default", cancellationToken: ct);
        if (!markingPolicy.IsAvailable || markingPolicy.ErrorCode is not null)
        {
            throw new ReadingAttemptException(
                "reading_marking_policy_unavailable",
                "Reading attempts are unavailable until an owner-approved marking policy is effective.");
        }
        var scoreConversionService = new AssessmentScoreConversionService(db);
        var scoreConversionAtStart = IsSubsetMode(mode)
            ? AssessmentScoreConversionResult.Unavailable(
                "reading",
                "default",
                0,
                "subset_practice_no_conversion")
            : await scoreConversionService.ResolveAsync(
                "reading",
                rawScore: 0,
                scopeKey: "default",
                cancellationToken: ct);
        var scoreConversionSnapshot = AssessmentScoreConversionSnapshot
            .Capture(scoreConversionAtStart)
            .Serialize();
        // Gate 1: archived paper
        if (paper.Status == ContentStatus.Archived && !globalPolicy.AllowAttemptOnArchivedPaper)
            throw new InvalidOperationException("This paper has been archived and cannot be attempted.");

        // Gate 2: user-level block
        var userOverride = await policyService.GetUserOverrideAsync(userId, ct);
        if (IsActiveUserOverride(userOverride) && userOverride is { BlockAttempts: true })
            throw new InvalidOperationException(
                userOverride.Reason ?? "Your account is blocked from starting Reading attempts.");

        // Gate 3: max concurrent attempts. Practice modes are excluded —
        // a learner may run a Learning / Drill / MiniTest / ErrorBank
        // attempt alongside an in-flight Exam attempt without affecting it.
        if (!policy.AllowMultipleConcurrentAttempts && !isPracticeMode)
        {
            var openCount = await db.ReadingAttempts
                .CountAsync(a => a.UserId == userId
                    && a.Status == ReadingAttemptStatus.InProgress
                    && a.Mode == ReadingAttemptMode.Exam, ct);
            if (openCount > 0)
                throw new InvalidOperationException(
                    "You have another Reading attempt in progress. Submit it first.");
        }

        // Gate 4: per-paper attempt cap + cooldown. Skipped for practice
        // modes — drills and learning runs do not consume an exam attempt.
        if (policy.AttemptsPerPaperPerUser > 0 && !isPracticeMode)
        {
            var paperAttemptsQuery = db.ReadingAttempts
                .Where(a => a.UserId == userId && a.PaperId == paperId
                    && a.Status != ReadingAttemptStatus.Abandoned);
            // A paper submitted with nothing answered counts as started only (management review 8 Dec 2026), so it
            // does not use up an exam attempt; the "count blank papers as results" switch puts it back.
            if (BlankPapers.ExcludedFromLimits)
                paperAttemptsQuery = paperAttemptsQuery.Where(BlankPapers.ReadingNotSubmittedBlank);
            var paperAttempts = await paperAttemptsQuery
                .OrderByDescending(a => a.StartedAt)
                .Take(policy.AttemptsPerPaperPerUser + 1)
                .ToListAsync(ct);
            if (paperAttempts.Count >= policy.AttemptsPerPaperPerUser)
            {
                throw new InvalidOperationException(
                    $"You have reached the attempt cap ({policy.AttemptsPerPaperPerUser}) for this paper.");
            }
            if (policy.AttemptCooldownMinutes > 0 && paperAttempts.Count > 0)
            {
                var last = paperAttempts[0].SubmittedAt ?? paperAttempts[0].StartedAt;
                var gap = DateTimeOffset.UtcNow - last;
                if (gap.TotalMinutes < policy.AttemptCooldownMinutes)
                {
                    throw new InvalidOperationException(
                        $"Please wait {policy.AttemptCooldownMinutes - Math.Floor(gap.TotalMinutes)} minute(s) before retrying.");
                }
            }
        }

        // Gate 5: a full Reading exam may only run against a structurally
        // startable paper. Subset/learning modes remain available for
        // controlled practice. The scored path stays /42. Owner-approved
        // C1-only papers (20/6/8) may start without inventing C2.
        if (!isPracticeMode)
        {
            var structureReport = await new ReadingStructureService(db)
                .ValidatePaperAsync(paper.Id, ct);
            if (!ReadingStructureService.CanStartFullExam(structureReport))
            {
                throw new ReadingAttemptException(
                    "reading_paper_not_publish_ready",
                    "This Reading paper is not available for a full exam until its authored structure passes the publish gate.");
            }
        }

        var attemptId = Guid.NewGuid().ToString("N");

        // Read before the allowance is taken, so nothing that can fail sits between the debit and the attempt being
        // saved (a Free Practice unit is given back if that save fails).
        var rulebookVersion = await ResolveReadingRulebookVersionAsync(ct);

        // Gate 6: reading test-credit allowance. Runs last, after every other
        // gate has passed, so a credit is only ever consumed for an attempt
        // that is actually about to be created. Accounts that have never
        // purchased a Reading package bypass harmlessly (unmetered — access
        // is already governed by Gate 0's subscription check above). The paper
        // (sample) is the billing unit: the reference is per-(user, paper), so
        // the first attempt on any part or the full paper debits exactly one
        // test and every other part / re-attempt of that same paper is free.
        // Skipped for mock sections (billObjectivePractice == false), which are
        // billed once via the mock credit instead.
        string? feedbackMessage = null;
        string? promoKey = null;
        // Reading makes a fresh attempt on every start, so the Free Practice key is shared by a double click on the same paper,
        // mode and scope.
        var promoAttemptKey = FreePracticeKeys.Reading(
            userId, paperId, mode.ToString().ToLowerInvariant(), scopeJson, DateTimeOffset.UtcNow);
        // Final rules of 11 Nov 2026: while a Free Practice Campaign covers the account the tagged free-sample paper is an ordinary Reading
        // activity that spends its normal units from the campaign pool, so it never grants free access beside the allowance.
        if (billObjectivePractice
            && ContentEntitlementService.IsFreeSample(paper.TagsCsv)
            && !await FreePracticeCoverage.SamplesStandDownAsync(db, userId, ct))
        {
            // Owner "Free Mocks": the tagged free-sample paper never debits.
            feedbackMessage = ContentEntitlementService.FreeSampleFeedback;
            if (freePractice is not null)
            {
                await freePractice.RecordFundingAsync(
                    userId, FreePracticeSkills.Reading, mode.ToString().ToLowerInvariant(), promoAttemptKey, FreePracticeFunding.PermanentFree, ct);
            }
        }
        else
        {
            // Free Practice Campaign, priority 1: taken before any paid balance, which then stays untouched.
            var promo = billObjectivePractice && freePractice is not null
                ? await freePractice.TryReserveAsync(
                    userId, FreePracticeSkills.Reading, mode.ToString().ToLowerInvariant(), promoAttemptKey, paperId, ct)
                : FreePracticeGrant.NotEligible;
            if (promo.Covered)
            {
                promoKey = promoAttemptKey;
            }
            else if (billObjectivePractice && aiPackageCreditService is not null)
            {
                var creditResult = await aiPackageCreditService.DeductObjectivePracticeAsync(
                    userId, "reading",
                    CreditGateExtensions.ObjectivePaperReference("reading", userId, paperId),
                    ct);
                // No free attempt left and no paid access: a covered account sees the free-limit answer, never the paywall.
                if (!creditResult.Debited && promo.CoolingDown)
                {
                    throw FreePracticeLimit.Create(promo);
                }
                creditResult.EnsureDebited();
                feedbackMessage = creditResult.FeedbackMessage;
                if (freePractice is not null)
                {
                    await freePractice.RecordFundingAsync(
                        userId, FreePracticeSkills.Reading, mode.ToString().ToLowerInvariant(), promoAttemptKey, FreePracticeFunding.Paid, ct);
                }
            }
        }

        var maxRaw = ReadingStructureService.CanonicalMaxRawScore;

        // Timer budget. Exam = canonical Part A + Part B+C. Learning =
        // generous default budget (no hard lock). Drill / MiniTest take
        // their minutes from ScopeJson when present.
        int totalMinutes;
        var miniTestMinutes = TryReadMinutesFromScope(scopeJson);
        if (untimed)
        {
            totalMinutes = UntimedBudgetMinutes;
        }
        else
        {
            switch (mode)
            {
                case ReadingAttemptMode.Learning:
                    totalMinutes = Math.Max(60, policy.PartATimerMinutes + policy.PartBCTimerMinutes) * 4;
                    break;
                case ReadingAttemptMode.MiniTest when miniTestMinutes is int m && m > 0:
                    totalMinutes = m;
                    break;
                case ReadingAttemptMode.Drill:
                case ReadingAttemptMode.ErrorBank:
                    totalMinutes = miniTestMinutes ?? Math.Max(15, policy.PartATimerMinutes);
                    break;
                default:
                    totalMinutes = policy.PartATimerMinutes + policy.PartBCTimerMinutes;
                    break;
            }
        }

        var now = DateTimeOffset.UtcNow;
        var partADeadline = now.AddMinutes(
            mode == ReadingAttemptMode.Exam ? policy.PartATimerMinutes : totalMinutes);
        var partBCDeadline = now.AddMinutes(totalMinutes);
        var graceSeconds = Math.Max(0, policy.GracePeriodSeconds);
        var initialDeadline = mode == ReadingAttemptMode.Exam
            ? partBCDeadline.AddSeconds(PartABreakMaxSeconds + graceSeconds)
            : partBCDeadline.AddSeconds(graceSeconds);
        var attempt = new ReadingAttempt
        {
            Id = attemptId,
            UserId = userId,
            PaperId = paperId,
            StartedAt = now,
            LastActivityAt = now,
            DeadlineAt = initialDeadline,
            PartBCTimerPausedAt = mode == ReadingAttemptMode.Exam ? partADeadline : null,
            PartBCPausedSeconds = 0,
            PartABreakUsed = mode != ReadingAttemptMode.Exam,
            Status = ReadingAttemptStatus.InProgress,
            MaxRawScore = maxRaw,
            MarkingPolicyVersionId = markingPolicy.PolicyId,
            PolicySnapshotJson = CreatePolicySnapshot(policy, markingPolicy),
            ScoreConversionTableId = scoreConversionAtStart.TableId,
            ScoreConversionTableVersionKey = scoreConversionAtStart.TableVersionKey,
            ScoreConversionSnapshotJson = scoreConversionSnapshot,
            PaperRevisionId = paper.PublishedRevisionId,
            RulebookVersion = rulebookVersion,
            Mode = mode,
            ScopeJson = scopeJson,
        };
        db.ReadingAttempts.Add(attempt);

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now, ActorId = userId, ActorName = userId,
            Action = mode == ReadingAttemptMode.Exam
                ? "ReadingAttemptStarted"
                : $"ReadingAttemptStarted_{mode}",
            ResourceType = "ReadingAttempt",
            ResourceId = attempt.Id,
            Details = $"paper={paperId}; mode={mode}",
        });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            // Double click: the first request's exam attempt is already open. It normally shares this request's Free Practice
            // key, so nothing is released. An older open attempt (multiple-attempts policy, or a click across the key's
            // 30-second boundary) has another key: this request's own units are then given back.
            if (promoKey is not null && freePractice is not null)
            {
                var openedAt = await db.ReadingAttempts.AsNoTracking()
                    .Where(a => a.UserId == userId && a.PaperId == paperId && a.Mode == ReadingAttemptMode.Exam
                        && a.Status == ReadingAttemptStatus.InProgress)
                    .Select(a => (DateTimeOffset?)a.StartedAt)
                    .FirstOrDefaultAsync(ct);
                if (openedAt is DateTimeOffset opened && promoKey != FreePracticeKeys.Reading(
                        userId, paperId, mode.ToString().ToLowerInvariant(), scopeJson, opened))
                {
                    await freePractice.ReleaseAsync(promoKey, "attempt_create_failed", CancellationToken.None);
                }
            }
            throw new InvalidOperationException("You have another Reading attempt in progress. Submit it first.");
        }
        catch when (promoKey is not null && freePractice is not null)
        {
            // The attempt never became usable: give the free attempt back (never touches a finished or abandoned one).
            await freePractice.ReleaseAsync(promoKey, "attempt_create_failed", CancellationToken.None);
            throw;
        }
        // Lock the owner-approved policy only after the attempt is durable.
        // Failed gates or persistence must not consume a governance version.
        await markingPolicyResolver.MarkUsedAsync(markingPolicy.PolicyId!, ct);
        if (scoreConversionAtStart.TableId is not null && scoreConversionAtStart.IsAvailable)
            await scoreConversionService.MarkUsedAsync(scoreConversionAtStart.TableId, ct);

        return new ReadingAttemptStarted(
            AttemptId: attempt.Id,
            StartedAt: attempt.StartedAt,
            DeadlineAt: attempt.DeadlineAt!.Value,
            PartADeadlineAt: partADeadline,
            PartBCDeadlineAt: partBCDeadline,
            AnsweredCount: 0,
            CanResume: true,
            Policy: policy,
            PaperTitle: paper.Title,
            PartATimerMinutes: mode == ReadingAttemptMode.Exam ? policy.PartATimerMinutes : totalMinutes,
            PartBCTimerMinutes: mode == ReadingAttemptMode.Exam ? policy.PartBCTimerMinutes : 0,
            PartABreakAvailable: mode == ReadingAttemptMode.Exam,
            PartABreakResumed: mode != ReadingAttemptMode.Exam,
            PartBCTimerPausedAt: attempt.PartBCTimerPausedAt,
            PartBCPausedSeconds: attempt.PartBCPausedSeconds,
            PartABreakMaxSeconds: mode == ReadingAttemptMode.Exam ? PartABreakMaxSeconds : 0,
            ServerNow: DateTimeOffset.UtcNow,
            FeedbackMessage: feedbackMessage,
            IsUntimed: untimed);
    }

    private async Task<string> ResolveReadingRulebookVersionAsync(CancellationToken ct)
    {
        var version = await db.RulebookVersions.AsNoTracking()
            .Where(rulebook => rulebook.Kind == "reading"
                && rulebook.Profession == ReadingExamModeRulebookProfession
                && rulebook.Status == RulebookStatus.Published)
            .OrderByDescending(rulebook => rulebook.PublishedAt ?? rulebook.UpdatedAt)
            .Select(rulebook => rulebook.Version)
            .FirstOrDefaultAsync(ct);

        return string.IsNullOrWhiteSpace(version) ? FallbackReadingRulebookVersion : version;
    }

    private static int? TryReadMinutesFromScope(string? scopeJson)
    {
        if (string.IsNullOrWhiteSpace(scopeJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(scopeJson);
            if (doc.RootElement.TryGetProperty("minutes", out var m)
                && m.ValueKind == JsonValueKind.Number
                && m.TryGetInt32(out var minutes)
                && minutes > 0 && minutes <= 240)
            {
                return minutes;
            }
        }
        catch (JsonException) { /* ignore — fall through */ }
        return null;
    }

    public async Task<ReadingAttempt> GetAsync(string userId, string attemptId, CancellationToken ct)
        => await db.ReadingAttempts
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
            ?? throw new InvalidOperationException("Attempt not found.");

    /// <summary>Server-side cap on per-save elapsed milliseconds. Defeats
    /// runaway clocks or hostile clients claiming hours per autosave.
    /// 4 hours = 14_400_000 ms.</summary>
    private static int MaxElapsedMsPerSave => Tunables.ReadingAttemptMaxElapsedMsPerSave.Value;

    public async Task SaveAnswerAsync(
        string userId,
        string attemptId,
        string questionId,
        string userAnswerJson,
        int? elapsedMs = null,
        ReadingConfidence? confidence = null,
        CancellationToken ct = default)
    {
        var attempt = await db.ReadingAttempts
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
            ?? throw new InvalidOperationException("Attempt not found.");

        EnsureAttemptNotOnAdminReviewHold(attempt);

        if (attempt.Status != ReadingAttemptStatus.InProgress)
            throw new ReadingAttemptException(
                "attempt_not_in_progress",
                $"Cannot save to an attempt that is {attempt.Status}.");

        var now = DateTimeOffset.UtcNow;

        // Deadline respected (inclusive of grace period — DeadlineAt already
        // has it baked in).
        if (attempt.DeadlineAt is DateTimeOffset deadline && now >= deadline)
        {
            // Auto-expire on next action — the grader handles idempotency.
            attempt.Status = ReadingAttemptStatus.Expired;
            attempt.LastActivityAt = now;
            attempt.RowVersion++;
            await db.SaveChangesAsync(ct);
            throw new ReadingAttemptException("attempt_deadline_passed", "Attempt deadline has passed.");
        }

        // Validate the question exists and belongs to the paper. Read-only, so untracked;
        // Include(Part) already carries the owning PaperId (a separate ReadingParts query
        // used to re-read the same row on every autosave).
        var q = await db.ReadingQuestions.AsNoTracking()
            .Include(x => x.Part)
            .FirstOrDefaultAsync(x => x.Id == questionId, ct);
        ReadingPartCode? livePartCode = q?.Part is { } livePart && livePart.PaperId == attempt.PaperId ? livePart.PartCode : null;

        // Full revision pinning (owner decision R3, 10 Dec 2026): when the paper was republished after this attempt started, a
        // question belongs to the attempt only if the stored copy of the revision it started on holds it, so a question the
        // republish added is refused and a question the republish moved keeps its original part. An attempt on a revision with no
        // stored copy keeps the live rows (it is held at submit, never marked from them).
        var pin = await ReadingRevisionPinning.ResolveAsync(db, attempt, ct);
        ReadingPartCode? questionPart;
        if (pin.Moved && pin.Snapshot is not null)
        {
            var stored = pin.Snapshot.Questions.FirstOrDefault(e => string.Equals(e.Id, questionId, StringComparison.Ordinal));
            questionPart = stored is null ? null : ReadingRevisionSnapshot.PartCodeOf(stored) ?? livePartCode;
        }
        else
        {
            questionPart = livePartCode;
        }

        if (questionPart is null)
        {
            if (q is null && !(pin.Moved && pin.Snapshot is not null))
                throw new ReadingAttemptException("question_not_found", "Question not found.");
            throw new ReadingAttemptException(
                "question_paper_mismatch",
                "Question does not belong to this attempt's paper.");
        }

        if (IsSubsetMode(attempt.Mode)
            && !IsQuestionInScope(attempt.ScopeJson, questionId))
        {
            throw new ReadingAttemptException(
                "question_out_of_scope",
                "Question is not part of this practice attempt.");
        }

        var resolvedPolicy = ResolvePolicySnapshot(attempt.PolicySnapshotJson);
        var partADeadline = ResolvePartADeadline(attempt, resolvedPolicy);
        var answerWindowDeadline = ResolveAnswerWindowDeadline(attempt, resolvedPolicy, now);
        if (now >= answerWindowDeadline)
        {
            throw new ReadingAttemptException(
                "answer_window_closed",
                "The Reading answer window has ended. Submit grace only allows final grading.");
        }

        // The v1.1 computer-based Exam contract always hard-locks Part A at
        // its server-owned deadline. PartATimerStrictness remains available
        // for non-exam practice policy compatibility, but it must never relax
        // the scored Exam boundary or create a client/server mismatch.
        if (questionPart == ReadingPartCode.A
            && attempt.Mode == ReadingAttemptMode.Exam
            && now >= partADeadline)
        {
            throw new ReadingAttemptException(
                "part_a_locked",
                "Part A is locked because the 15-minute window has ended.");
        }

        if (questionPart is ReadingPartCode.B or ReadingPartCode.C
            && attempt.Mode == ReadingAttemptMode.Exam)
        {
            if (now < partADeadline)
            {
                throw new ReadingAttemptException(
                    "part_bc_not_open",
                    "Parts B and C are not available until the Part A window has ended.");
            }

            if (IsPartABreakPending(attempt, resolvedPolicy, now))
            {
                throw new ReadingAttemptException(
                    "part_bc_break_not_resumed",
                    "Resume the test before answering Parts B and C.");
            }
        }

        // Reject malformed JSON (the parse is only a validity check: dispose it)
        try { using var _ = JsonDocument.Parse(userAnswerJson); }
        catch (JsonException)
        {
            throw new ReadingAttemptException(
                "answer_json_invalid",
                "UserAnswerJson must be valid JSON.");
        }

        now = DateTimeOffset.UtcNow;

        // Phase 1 closure — capture per-save and accumulated time-on-question.
        // Negative or absurd values are discarded silently (client clock skew,
        // hostile payload). Cap at MaxElapsedMsPerSave to bound write impact.
        int? sanitisedElapsedMs = null;
        if (elapsedMs is int e && e > 0)
        {
            sanitisedElapsedMs = Math.Min(e, MaxElapsedMsPerSave);
        }

        var relational = db.Database.IsRelational();

        // P0-H 2026-05 hardening: TotalElapsedMs increment must be atomic at
        // DB level so two tabs autosaving the same question do not race and
        // lose increments. Strategy:
        //   1. Fast-path SELECT: if the (attempt, question) row already
        //      exists, jump straight to UPDATE. Saves a doomed INSERT on the
        //      common hot path and side-steps the EF Core in-memory
        //      provider's lack of unique-index enforcement (relational
        //      providers still close the race via the unique index).
        //   2. INSERT path: catch DbUpdateException for the case where a
        //      concurrent writer inserted between our SELECT and our INSERT,
        //      then fall through to the UPDATE path.
        //   3. UPDATE uses ExecuteUpdateAsync (SET col = col + @delta) so
        //      the accumulator is incremented by the database, not by EF
        //      change-tracking after a read.
        // One transaction: when the attempt is submitted while this save is in flight, the guarded bump below matches
        // nothing and the answer write is rolled back with it. (A failed INSERT only rolls back to EF's savepoint.)
        await using var transaction = relational ? await db.Database.BeginTransactionAsync(ct) : null;

        var existingRow = await db.ReadingAnswers
            .Where(a => a.ReadingAttemptId == attemptId && a.ReadingQuestionId == questionId)
            .Select(a => new { a.Id, a.UserAnswerJson, a.Confidence })
            .FirstOrDefaultAsync(ct);
        var existingRowId = existingRow?.Id;
        var previousUserAnswerJson = existingRow?.UserAnswerJson;

        // F-070 — confidence is only ever written when this save carries one.
        // A save that omits it must not erase a rating the learner already gave
        // (the "keep what is stored" arm below), and the column is never given a
        // default, because a defaulted rating would be indistinguishable from a
        // real self-report in companion_learning_fingerprint.
        var effectiveConfidence = confidence ?? existingRow?.Confidence;
        var isNewAnswer = false;

        // Wave 1 — record changed-answer history. A revision is appended when
        // the saved value differs from the currently-stored value (or there
        // was no prior value). Only InProgress attempts reach this point.
        var answerChanged = existingRowId is null
            || !string.Equals(previousUserAnswerJson, userAnswerJson, StringComparison.Ordinal);

        if (existingRowId is null)
        {
            ReadingAnswer? insertRow = null;
            try
            {
                insertRow = new ReadingAnswer
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ReadingAttemptId = attemptId,
                    ReadingQuestionId = questionId,
                    UserAnswerJson = userAnswerJson,
                    AnsweredAt = now,
                    ElapsedMs = sanitisedElapsedMs,
                    TotalElapsedMs = sanitisedElapsedMs,
                    Confidence = confidence,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                db.ReadingAnswers.Add(insertRow);
                await db.SaveChangesAsync(ct);
                isNewAnswer = true;
            }
            catch (DbUpdateException)
            {
                // Concurrent insert beat us. Fall through to UPDATE. Detach only the
                // failed insert: ChangeTracker.Clear() also detached the tracked attempt,
                // so the later attempt bump (LastActivityAt / RowVersion) modified a
                // detached entity and was silently never written on this race.
                if (insertRow is not null)
                {
                    db.Entry(insertRow).State = EntityState.Detached;
                }

                // Re-read the row that won the race with the SAME projection, so
                // the confidence rule below ("keep what is stored when this save
                // carries no rating") also holds on the race path instead of
                // writing null over the winner's rating.
                existingRow = await db.ReadingAnswers
                    .Where(a => a.ReadingAttemptId == attemptId && a.ReadingQuestionId == questionId)
                    .Select(a => new { a.Id, a.UserAnswerJson, a.Confidence })
                    .FirstOrDefaultAsync(ct);
                existingRowId = existingRow?.Id;
                effectiveConfidence = confidence ?? existingRow?.Confidence;
            }
        }

        if (!isNewAnswer && existingRowId is not null)
        {
            var deltaSql = sanitisedElapsedMs ?? 0;

            // ExecuteUpdateAsync is the atomic, race-safe path on Postgres
            // (and every other relational provider). The EF Core in-memory
            // provider does NOT support it, so we fall back to a tracked
            // load + save there. In-memory tests don't exercise concurrent
            // writes anyway, so the lack of atomicity is acceptable in that
            // path; production is on Postgres.
            if (db.Database.IsRelational())
            {
                var rowsAffected = await db.ReadingAnswers
                    .Where(a => a.ReadingAttemptId == attemptId && a.ReadingQuestionId == questionId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(a => a.UserAnswerJson, _ => userAnswerJson)
                        .SetProperty(a => a.AnsweredAt, _ => now)
                        .SetProperty(a => a.UpdatedAt, _ => now)
                        .SetProperty(a => a.IsCorrect, _ => (bool?)null)
                        .SetProperty(a => a.PointsEarned, _ => 0)
                        .SetProperty(a => a.ElapsedMs, _ => sanitisedElapsedMs)
                        .SetProperty(a => a.TotalElapsedMs, a => (a.TotalElapsedMs ?? 0) + deltaSql)
                        .SetProperty(a => a.Confidence, _ => effectiveConfidence),
                        ct);
                if (rowsAffected == 0)
                {
                    throw new InvalidOperationException(
                        "Failed to persist Reading answer (concurrent delete?).");
                }
            }
            else
            {
                var tracked = await db.ReadingAnswers.FirstOrDefaultAsync(
                    a => a.ReadingAttemptId == attemptId && a.ReadingQuestionId == questionId, ct)
                    ?? throw new InvalidOperationException(
                        "Failed to persist Reading answer (concurrent delete?).");
                tracked.UserAnswerJson = userAnswerJson;
                tracked.AnsweredAt = now;
                tracked.UpdatedAt = now;
                tracked.IsCorrect = null;
                tracked.PointsEarned = 0;
                // Same rule as the relational path: writing a rating is opt-in
                // per save, and the tracked entity already carries the stored
                // value, so an omitted confidence must not overwrite it.
                if (confidence is not null) tracked.Confidence = confidence;
                if (sanitisedElapsedMs is int delta)
                {
                    tracked.ElapsedMs = delta;
                    tracked.TotalElapsedMs = (tracked.TotalElapsedMs ?? 0) + delta;
                }
            }
        }

        // Bump the attempt's RowVersion AFTER the answer is written. That order is the draft
        // protection: a submit / grade that read the attempt (and its answers) before this
        // answer landed carries the old RowVersion, so its own guarded save conflicts and is
        // retried (the grader treats that as a lost race) instead of grading without the answer
        // while this autosave reports success. Bumping before the write would open exactly that
        // lost-update window.
        //
        // Overlapping autosaves (two tabs, a retry racing the original) used to 409 here: the
        // attempt was saved as a TRACKED RowVersion++ guarded by the RowVersion read at the top
        // of this method, so whichever save landed second failed with
        // DbUpdateConcurrencyException AFTER its answer was already committed (and an automatic
        // retry then re-applied the TotalElapsedMs delta). The bump is now one targeted UPDATE
        // (RowVersion = RowVersion + 1) that does not depend on the RowVersion read earlier, so
        // concurrent autosaves commute. It is guarded on Status = InProgress: if the attempt was
        // submitted / expired while this save was in flight, the bump touches nothing, the
        // transaction rolls the answer back and the save is reported as rejected.
        // The EF in-memory provider (unit tests) has no ExecuteUpdate, so it keeps the tracked
        // bump, saved below, exactly as before.
        if (relational)
        {
            var bumped = await db.ReadingAttempts
                .Where(a => a.Id == attemptId && a.UserId == userId && a.Status == ReadingAttemptStatus.InProgress)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.LastActivityAt, _ => now)
                    .SetProperty(a => a.RowVersion, a => a.RowVersion + 1),
                    ct);
            if (bumped == 0)
            {
                throw new ReadingAttemptException(
                    "attempt_not_in_progress",
                    "Cannot save to an attempt that is no longer in progress.");
            }
        }
        else
        {
            attempt.LastActivityAt = now;
            attempt.RowVersion++;
        }

        // Wave 1 — append a changed-answer revision row when the value moved.
        // attempt.Status was InProgress when this save began (asserted at entry).
        // The revision rows ARE the audit trail of what the learner answered and when.
        // The per-save "ReadingAnswerSaved" AuditEvent (and the per-save COUNT that only
        // fed its detail string) is intentionally gone: owner-approved 2026-10-05, it was
        // one extra row and one extra query on every autosave of a 42-question exam.
        if (answerChanged)
        {
            db.ReadingAnswerRevisions.Add(new ReadingAnswerRevision
            {
                Id = Guid.NewGuid().ToString("N"),
                ReadingAttemptId = attemptId,
                ReadingQuestionId = questionId,
                UserAnswerJson = userAnswerJson,
                RecordedAt = now,
            });
        }

        await db.SaveChangesAsync(ct);
        if (transaction is not null) await transaction.CommitAsync(ct);
    }

    /// <summary>Hard cap on the per-attempt annotations payload (UTF-8 bytes).
    /// Mirrors <c>ListeningSessionService.MaxAnnotationsBytes</c>. Generous but
    /// bounded so a hostile client cannot stuff arbitrary blobs onto the row.
    /// Oversized payloads are rejected with <c>reading_annotations_too_large</c>.</summary>
    public static int MaxAnnotationsBytes => Tunables.ReadingAnnotationsMaxKb.Value * 1024;

    public async Task SaveAnnotationsAsync(
        string userId,
        string attemptId,
        string? annotationsJson,
        CancellationToken ct = default)
    {
        // Prove ownership + status without tracking — the relational write goes
        // through ExecuteUpdateAsync (which bypasses the change tracker), and a
        // 404-style "not found" must not depend on whether the row is tracked.
        var attempt = await db.ReadingAttempts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
            ?? throw new InvalidOperationException("Attempt not found.");

        if (attempt.Status != ReadingAttemptStatus.InProgress)
            throw new ReadingAttemptException(
                "attempt_not_in_progress",
                $"Cannot annotate an attempt that is {attempt.Status}.");

        // Blank / whitespace clears the column (matches the Listening contract).
        var normalized = string.IsNullOrWhiteSpace(annotationsJson) ? null : annotationsJson;
        if (normalized is not null)
        {
            // UTF-8 byte length so a single multibyte char (e.g. a non-Latin
            // highlight label) is counted fairly against the cap.
            var bytes = System.Text.Encoding.UTF8.GetByteCount(normalized);
            if (bytes > MaxAnnotationsBytes)
                throw new ReadingAttemptException(
                    "reading_annotations_too_large",
                    $"Annotations payload is {bytes} bytes; limit is {MaxAnnotationsBytes}.");

            // Cheap shape guard — must parse as JSON so a garbled payload cannot
            // crash the frontend on hydrate.
            try { using var _ = JsonDocument.Parse(normalized); }
            catch (JsonException)
            {
                throw new ReadingAttemptException(
                    "reading_annotations_invalid_json",
                    "Annotations payload must be valid JSON.");
            }
        }

        var now = DateTimeOffset.UtcNow;

        // Persist ONLY AnnotationsJson + LastActivityAt. This is deliberately a
        // targeted update that does NOT bump RowVersion: a concurrent answer
        // autosave may be incrementing that [ConcurrencyCheck] token, and
        // rule-out annotations are whole-payload last-write-wins — they must
        // neither lose to nor clobber that race. ExecuteUpdateAsync sidesteps
        // change-tracking + the concurrency token entirely. The EF in-memory
        // provider (tests) does not support it, so fall back to a tracked save
        // there — mirrors SaveAnswerAsync's relational/in-memory split.
        if (db.Database.IsRelational())
        {
            await db.ReadingAttempts
                .Where(a => a.Id == attemptId && a.UserId == userId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.AnnotationsJson, _ => normalized)
                    .SetProperty(a => a.LastActivityAt, _ => now),
                    ct);
        }
        else
        {
            var tracked = await db.ReadingAttempts
                .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
                ?? throw new InvalidOperationException("Attempt not found.");
            tracked.AnnotationsJson = normalized;
            tracked.LastActivityAt = now;
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<string?> GetAnnotationsAsync(
        string userId,
        string attemptId,
        CancellationToken ct = default)
    {
        // Materialise the row then return the column — never LINQ into the
        // jsonb payload (see LearnerDbContext + ef-core-sqlite-translation memo).
        var attempt = await db.ReadingAttempts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
            ?? throw new InvalidOperationException("Attempt not found.");
        return attempt.AnnotationsJson;
    }

    /// <summary>Phase 1 closure — kebab-case scope for the
    /// IdempotencyRecord rows that cover Reading attempt submission.</summary>
    private const string SubmitIdempotencyScope = "reading-submit";

    public async Task<ReadingGradingResult> SubmitAsync(
        string userId,
        string attemptId,
        string? idempotencyKey = null,
        CancellationToken ct = default)
    {
        var attempt = await db.ReadingAttempts
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
            ?? throw new InvalidOperationException("Attempt not found.");

        EnsureAttemptNotOnAdminReviewHold(attempt);

        // Build the replay key only after ownership is proven. Client keys
        // are namespaced by user + attempt so a guessed/reused header cannot
        // return another learner's cached grading result.
        var key = BuildSubmitIdempotencyKey(userId, attemptId, idempotencyKey);

        // Fast path — cached grading result from a previous successful submit.
        var existingRecord = await db.IdempotencyRecords.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Scope == SubmitIdempotencyScope && r.Key == key, ct);
        if (existingRecord is not null)
        {
            var cached = TryDeserializeGradingResult(existingRecord.ResponseJson);
            if (cached is not null) return cached;
            // Fall through to re-grade if cached JSON is unreadable; this
            // can only happen after a forward-incompatible schema change.
            logger.LogWarning(
                "Reading submit idempotency record {Key} unreadable; re-grading.", key);
        }

        if (attempt.Status is ReadingAttemptStatus.Submitted)
        {
            // Already submitted but no idempotency row (pre-Phase-1 attempts).
            // Backfill the row from a fresh grading so future replays hit cache.
            var graded = await grader.GradeAttemptAsync(attemptId, ct);
            await TryPersistSubmitIdempotencyAsync(key, graded, ct);
            return graded;
        }

        if (attempt.Status is ReadingAttemptStatus.Abandoned)
            throw new InvalidOperationException("This attempt was abandoned and cannot be submitted.");

        var resolvedPolicyForBreak = ResolvePolicySnapshot(attempt.PolicySnapshotJson);
        if (IsPartABreakPending(attempt, resolvedPolicyForBreak, DateTimeOffset.UtcNow))
        {
            throw new ReadingAttemptException(
                "part_bc_break_not_resumed",
                "Resume the test before submitting the Reading attempt.");
        }

        // Expired? OnExpirySubmitPolicy decides.
        var resolved = JsonSerializer.Deserialize<ReadingResolvedPolicy>(attempt.PolicySnapshotJson);
        var expired = attempt.DeadlineAt is DateTimeOffset dl && DateTimeOffset.UtcNow >= dl;
        if (expired && !attempt.RequiresAdminReview && resolved?.OnExpirySubmitPolicy == "auto_submit_abandoned")
        {
            attempt.Status = ReadingAttemptStatus.Abandoned;
            attempt.SubmittedAt = DateTimeOffset.UtcNow;
            attempt.RowVersion++;
            await db.SaveChangesAsync(ct);
            throw new InvalidOperationException("Attempt expired and was marked abandoned by policy.");
        }
        if (expired && resolved?.OnExpirySubmitPolicy == "keep_open_until_user_submits")
        {
            logger.LogInformation("Attempt {AttemptId} past deadline but policy allows late submit.", attemptId);
        }

        var result = await grader.GradeAttemptAsync(attemptId, ct);

        // Re-read: a lost grading race clears the change tracker and leaves the instance above stale.
        attempt = await db.ReadingAttempts.AsNoTracking().FirstAsync(a => a.Id == attemptId, ct);
        EnsureAttemptNotOnAdminReviewHold(attempt);

        // Wave 2 — best-effort: fulfil any open assignment that targets this
        // paper for this learner. Never block submit on failure.
        await TryCompleteMatchingAssignmentsAsync(userId, attempt, ct);

        // Persist the cache row AFTER grading succeeded so transient failures
        // do not lock us out of retrying. On unique-index collision (two
        // concurrent submits raced), prefer the row already written by the
        // peer and return its cached result.
        var cachedAfterRace = await TryPersistSubmitIdempotencyAsync(key, result, ct);

        // A graded Reading attempt is the authoritative transition the grade
        // criteria read; evaluate after the graded result is durably saved.
        if (gamification is not null)
        {
            await gamification.TryAwardSafeAsync(userId, "reading_completed", ct);
        }

        await FeedErrorDnaAsync(userId, attempt.Id, result, ct);

        return cachedAfterRace ?? result;
    }

    /// <summary>
    /// F-044: wrong official-paper answers are evidenced weaknesses. Pattern is
    /// the stable question type so recurrence aggregates across papers, and the
    /// occurrence row (source = this attempt) makes a replayed submit free.
    /// Invalid answers are payload problems, not weaknesses — never fed.
    /// </summary>
    private async Task FeedErrorDnaAsync(string userId, string attemptId, ReadingGradingResult result, CancellationToken ct)
    {
        if (errorDna is null) return;
        foreach (var answer in result.Answers)
        {
            if (answer.IsCorrect || answer.IsInvalid) continue;
            try
            {
                await errorDna.RecordEvidenceAsync(
                    userId,
                    "reading",
                    answer.QuestionType.ToLowerInvariant(),
                    "reading",
                    "reading_attempt",
                    attemptId,
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Best-effort by contract: a feeder failure never fails the submit.
            }
        }
    }

    public async Task ApplyReleaseFollowUpsAsync(string attemptId, ReadingGradingResult result, CancellationToken ct)
    {
        try
        {
            var attempt = await db.ReadingAttempts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == attemptId, ct);
            if (attempt is null || attempt.RawScore is null) return;

            await TryCompleteMatchingAssignmentsAsync(attempt.UserId, attempt, ct);
            if (gamification is not null) await gamification.TryAwardSafeAsync(attempt.UserId, "reading_completed", ct);
            await FeedErrorDnaAsync(attempt.UserId, attempt.Id, result, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Release follow-ups for Reading attempt {AttemptId} failed; the result itself is saved.", attemptId);
        }
    }

    /// <summary>
    /// Wave 2 — when a learner submits an attempt matching an open Reading
    /// assignment (same paper, still <c>assigned</c>), mark the assignment
    /// <c>completed</c> and record the fulfilling attempt. Best-effort: any
    /// failure is logged and swallowed so it never blocks the submit.
    /// </summary>
    private async Task TryCompleteMatchingAssignmentsAsync(
        string userId, ReadingAttempt attempt, CancellationToken ct)
    {
        try
        {
            var open = await db.ReadingAssignments
                .Where(x => x.AssignedToUserId == userId
                    && x.PaperId == attempt.PaperId
                    && x.Status == "assigned")
                .OrderBy(x => x.CreatedAt)
                .ToListAsync(ct);
            if (open.Count == 0) return;

            var now = DateTimeOffset.UtcNow;
            foreach (var assignment in open.Where(assignment => AssignmentMatchesAttempt(assignment, attempt)))
            {
                assignment.Status = "completed";
                assignment.CompletedAttemptId = attempt.Id;
                assignment.UpdatedAt = now;
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    OccurredAt = now,
                    ActorId = userId,
                    ActorName = userId,
                    Action = "ReadingAssignmentCompleted",
                    ResourceType = "ReadingAssignment",
                    ResourceId = assignment.Id,
                    Details = $"attemptId={attempt.Id} paperId={attempt.PaperId}",
                });
            }
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Reading assignment auto-completion failed for attempt {AttemptId}; ignoring.", attempt.Id);
        }
    }

    private static bool AssignmentMatchesAttempt(ReadingAssignment assignment, ReadingAttempt attempt)
    {
        var kind = (assignment.Kind ?? "full").Trim().ToLowerInvariant();
        if (kind is "full" or "exam" or "retake")
            return attempt.Mode == ReadingAttemptMode.Exam;

        if (kind is "learning") return attempt.Mode == ReadingAttemptMode.Learning;
        if (kind is "mini-test" or "minitest") return attempt.Mode == ReadingAttemptMode.MiniTest;
        if (kind is "error-bank" or "errorbank") return attempt.Mode == ReadingAttemptMode.ErrorBank;
        if (kind is "drill") return attempt.Mode == ReadingAttemptMode.Drill;

        if (kind is "part" or "part-practice")
        {
            return attempt.Mode == ReadingAttemptMode.Drill
                && string.Equals(
                    TryReadPartCode(assignment.ScopeJson),
                    TryReadPartCode(attempt.ScopeJson),
                    StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static string? TryReadPartCode(string? scopeJson)
    {
        if (string.IsNullOrWhiteSpace(scopeJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(scopeJson);
            return doc.RootElement.TryGetProperty("partCode", out var part)
                && part.ValueKind == JsonValueKind.String
                ? part.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<ReadingGradingResult?> TryPersistSubmitIdempotencyAsync(
        string key,
        ReadingGradingResult result,
        CancellationToken ct)
    {
        var record = new IdempotencyRecord
        {
            Id = $"idem-{Guid.NewGuid():N}",
            Scope = SubmitIdempotencyScope,
            Key = key,
            ResponseJson = JsonSerializer.Serialize(result),
            CreatedAt = DateTimeOffset.UtcNow,
        };
        db.IdempotencyRecords.Add(record);
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateException)
        {
            // Concurrent submit beat us to the unique (Scope, Key) row.
            db.Entry(record).State = EntityState.Detached;
            var winner = await db.IdempotencyRecords.AsNoTracking()
                .FirstOrDefaultAsync(r => r.Scope == SubmitIdempotencyScope && r.Key == key, ct);
            return winner is null ? null : TryDeserializeGradingResult(winner.ResponseJson);
        }
    }

    private static ReadingGradingResult? TryDeserializeGradingResult(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<ReadingGradingResult>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string BuildSubmitIdempotencyKey(
        string userId,
        string attemptId,
        string? callerSuppliedKey)
    {
        var suffix = string.IsNullOrWhiteSpace(callerSuppliedKey)
            ? "default"
            : callerSuppliedKey.Trim();
        var rawKey = $"{userId}:{attemptId}:{suffix}";
        if (rawKey.Length <= MaxIdempotencyRecordKeyLength)
            return rawKey;

        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawKey))).ToLowerInvariant();
        var scopedDigestKey = $"{userId}:{attemptId}:sha256:{digest}";
        return scopedDigestKey.Length <= MaxIdempotencyRecordKeyLength
            ? scopedDigestKey
            : $"sha256:{digest}";
    }

    private static bool IsActiveUserOverride(ReadingUserPolicyOverride? userOverride)
        => userOverride is not null
            && (userOverride.ExpiresAt is null || userOverride.ExpiresAt > DateTimeOffset.UtcNow);

    private static DateTimeOffset ResolveAnswerWindowDeadline(
        ReadingAttempt attempt,
        ReadingResolvedPolicy policy,
        DateTimeOffset now)
    {
        if (attempt.Mode == ReadingAttemptMode.Exam)
        {
            return ResolvePartBCDeadline(
                attempt,
                policy,
                ResolveEffectivePartBCPausedSeconds(attempt, policy, now));
        }

        if (attempt.DeadlineAt is DateTimeOffset deadline)
        {
            return deadline.AddSeconds(-Math.Max(0, policy.GracePeriodSeconds));
        }

        var minutes = TryReadMinutesFromScope(attempt.ScopeJson)
            ?? (attempt.Mode == ReadingAttemptMode.Learning
                ? Math.Max(60, policy.PartATimerMinutes + policy.PartBCTimerMinutes) * 4
                : policy.PartATimerMinutes + policy.PartBCTimerMinutes);
        return attempt.StartedAt.AddMinutes(minutes);
    }

    private static bool IsSubsetMode(ReadingAttemptMode mode)
        => mode is ReadingAttemptMode.Drill or ReadingAttemptMode.MiniTest or ReadingAttemptMode.ErrorBank;

    private static void EnsureAttemptNotOnAdminReviewHold(ReadingAttempt attempt)
    {
        if (!attempt.RequiresAdminReview)
            return;

        var reason = string.IsNullOrWhiteSpace(attempt.AdminReviewReason)
            ? "review_required"
            : attempt.AdminReviewReason;
        throw new ReadingAttemptException(
            "reading_attempt_requires_admin_review",
            $"This Reading attempt requires administrator review before scoring. Reason: {reason}.");
    }

    private static bool HasNonEmptyQuestionScope(string? scopeJson)
    {
        if (string.IsNullOrWhiteSpace(scopeJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(scopeJson);
            if (!doc.RootElement.TryGetProperty("questionIds", out var questionIds)
                || questionIds.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            return questionIds.EnumerateArray().Any(item =>
                item.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(item.GetString()));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsQuestionInScope(string? scopeJson, string questionId)
    {
        if (string.IsNullOrWhiteSpace(scopeJson)) return false;
        try
        {
            using var doc = JsonDocument.Parse(scopeJson);
            if (!doc.RootElement.TryGetProperty("questionIds", out var questionIds)
                || questionIds.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            return questionIds.EnumerateArray().Any(item =>
                item.ValueKind == JsonValueKind.String
                && string.Equals(item.GetString(), questionId, StringComparison.Ordinal));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public async Task<ReadingAttemptBreakState> ResumePartABreakAsync(string userId, string attemptId, CancellationToken ct)
    {
        var attempt = await db.ReadingAttempts
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
            ?? throw new InvalidOperationException("Attempt not found.");

        if (attempt.Status != ReadingAttemptStatus.InProgress)
        {
            throw new ReadingAttemptException(
                "attempt_not_in_progress",
                $"Cannot resume a break for an attempt that is {attempt.Status}.");
        }

        if (attempt.Mode != ReadingAttemptMode.Exam)
        {
            throw new ReadingAttemptException(
                "optional_break_unavailable",
                "The optional Part A break is only available in Exam mode.");
        }

        if (attempt.PartABreakUsed)
        {
            throw new ReadingAttemptException(
                "optional_break_already_used",
                "The optional Part A break has already been resumed.");
        }

        var policy = ResolvePolicySnapshot(attempt.PolicySnapshotJson);
        var now = DateTimeOffset.UtcNow;
        var partADeadline = ResolvePartADeadline(attempt, policy);
        if (now < partADeadline)
        {
            throw new ReadingAttemptException(
                "optional_break_unavailable",
                "The optional break is available only after Part A has ended.");
        }

        var pausedSeconds = Math.Clamp((int)Math.Floor((now - partADeadline).TotalSeconds), 0, PartABreakMaxSeconds);
        var partBCDeadline = ResolvePartBCDeadline(attempt, policy, pausedSeconds);
        var deadline = partBCDeadline.AddSeconds(Math.Max(0, policy.GracePeriodSeconds));
        if (now >= deadline)
        {
            attempt.Status = ReadingAttemptStatus.Expired;
            attempt.LastActivityAt = now;
            attempt.RowVersion++;
            await db.SaveChangesAsync(ct);
            throw new ReadingAttemptException(
                "attempt_deadline_passed",
                "The Reading answer window has ended.");
        }

        attempt.PartABreakUsed = true;
        attempt.PartBCPausedSeconds = pausedSeconds;
        attempt.PartBCTimerPausedAt = null;
        attempt.DeadlineAt = deadline;
        attempt.LastActivityAt = now;
        attempt.RowVersion++;

        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = userId,
            ActorName = userId,
            Action = "ReadingPartABreakResumed",
            ResourceType = "ReadingAttempt",
            ResourceId = attempt.Id,
            Details = $"pausedSeconds={pausedSeconds}",
        });
        await db.SaveChangesAsync(ct);

        return new ReadingAttemptBreakState(
            AttemptId: attempt.Id,
            DeadlineAt: deadline,
            PartADeadlineAt: partADeadline,
            PartBCDeadlineAt: partBCDeadline,
            PartABreakAvailable: true,
            PartABreakResumed: true,
            PartBCTimerPausedAt: null,
            PartBCPausedSeconds: pausedSeconds,
            PartABreakMaxSeconds: PartABreakMaxSeconds,
            ServerNow: DateTimeOffset.UtcNow);
    }

    public async Task<ReadingAttemptBreakState> LockPartAAsync(string userId, string attemptId, CancellationToken ct)
    {
        var attempt = await db.ReadingAttempts
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
            ?? throw new InvalidOperationException("Attempt not found.");

        if (attempt.Status != ReadingAttemptStatus.InProgress)
        {
            throw new ReadingAttemptException(
                "attempt_not_in_progress",
                $"Cannot submit Part A for an attempt that is {attempt.Status}.");
        }

        if (attempt.Mode != ReadingAttemptMode.Exam)
        {
            throw new ReadingAttemptException(
                "part_a_lock_unavailable",
                "Submitting Part A early is only available in Exam mode.");
        }

        var policy = ResolvePolicySnapshot(attempt.PolicySnapshotJson);
        var now = DateTimeOffset.UtcNow;
        var scheduledPartADeadline = attempt.StartedAt.AddMinutes(policy.PartATimerMinutes);

        // Idempotent no-op. A double-click, a retried request, or a click that
        // races the natural 15-minute expiry all land here: return the current
        // state without writing, bumping RowVersion, or logging a second audit
        // event. The caller cannot tell the difference, which is the point.
        if (attempt.PartALockedAt is not null || now >= scheduledPartADeadline)
        {
            return BuildBreakState(attempt, policy, now);
        }

        attempt.PartALockedAt = now;
        // Anchor the optional-break countdown at the lock instant, mirroring
        // what StartAsync does with the scheduled Part A deadline.
        attempt.PartBCTimerPausedAt = now;
        attempt.LastActivityAt = now;

        // Never extend the overall window: assign only when the recomputed
        // deadline is strictly earlier than the one already on the row.
        var tightenedDeadline = ResolvePartBCDeadline(attempt, policy, pausedSeconds: 0)
            .AddSeconds(PartABreakMaxSeconds + Math.Max(0, policy.GracePeriodSeconds));
        if (attempt.DeadlineAt is null || tightenedDeadline < attempt.DeadlineAt)
        {
            attempt.DeadlineAt = tightenedDeadline;
        }

        attempt.RowVersion++;

        var remainingPartASeconds = Math.Max(0, (int)Math.Floor((scheduledPartADeadline - now).TotalSeconds));
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now,
            ActorId = userId,
            ActorName = userId,
            Action = "ReadingPartALockedEarly",
            ResourceType = "ReadingAttempt",
            ResourceId = attempt.Id,
            Details = $"lockedAt={now:O}; forfeitedPartASeconds={remainingPartASeconds}",
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another writer (a second tab, or the expiry sweep) touched the
            // row first. Re-read: if Part A is locked either way the candidate
            // got what they asked for, so report success.
            db.ChangeTracker.Clear();
            var current = await db.ReadingAttempts.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
                ?? throw new InvalidOperationException("Attempt not found.");
            if (current.PartALockedAt is not null)
            {
                return BuildBreakState(current, policy, DateTimeOffset.UtcNow);
            }

            throw new ReadingAttemptException(
                "part_a_lock_conflict",
                "Could not submit Part A because the attempt changed. Please try again.");
        }

        return BuildBreakState(attempt, policy, now);
    }

    /// <summary>
    /// Projects an attempt into the break-state contract the Reading player
    /// patches its timers from. <c>PartBCTimerPausedAt</c> is read straight off
    /// the row rather than re-derived, because at the lock instant
    /// <c>now &gt;= partADeadline</c> is a knife-edge comparison.
    /// </summary>
    private static ReadingAttemptBreakState BuildBreakState(
        ReadingAttempt attempt,
        ReadingResolvedPolicy policy,
        DateTimeOffset now)
    {
        var pausedSeconds = ResolveEffectivePartBCPausedSeconds(attempt, policy, now);
        var partBCDeadline = ResolvePartBCDeadline(attempt, policy, pausedSeconds);
        return new ReadingAttemptBreakState(
            AttemptId: attempt.Id,
            DeadlineAt: attempt.DeadlineAt
                ?? partBCDeadline.AddSeconds(Math.Max(0, policy.GracePeriodSeconds)),
            PartADeadlineAt: ResolvePartADeadline(attempt, policy),
            PartBCDeadlineAt: partBCDeadline,
            PartABreakAvailable: attempt.Mode == ReadingAttemptMode.Exam,
            PartABreakResumed: attempt.Mode != ReadingAttemptMode.Exam || attempt.PartABreakUsed,
            PartBCTimerPausedAt: attempt.PartBCTimerPausedAt,
            PartBCPausedSeconds: pausedSeconds,
            PartABreakMaxSeconds: attempt.Mode == ReadingAttemptMode.Exam ? PartABreakMaxSeconds : 0,
            ServerNow: now);
    }

    public async Task AbandonAsync(string userId, string attemptId, CancellationToken ct)
    {
        var attempt = await db.ReadingAttempts
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct)
            ?? throw new InvalidOperationException("Attempt not found.");
        if (attempt.Status == ReadingAttemptStatus.Abandoned) return;
        EnsureAttemptNotOnAdminReviewHold(attempt);
        if (attempt.Status != ReadingAttemptStatus.InProgress)
            throw new InvalidOperationException("Only an attempt in progress can be abandoned.");
        if (await db.MockSectionAttempts.AnyAsync(s => s.ContentAttemptId == attemptId, ct)
            || await db.MockExamSections.AnyAsync(s => s.ContentAttemptId == attemptId, ct))
            throw new InvalidOperationException("A mock section cannot be abandoned. Finish it and submit.");

        var now = DateTimeOffset.UtcNow;
        attempt.Status = ReadingAttemptStatus.Abandoned;
        attempt.SubmittedAt = now;
        attempt.LastActivityAt = now;
        attempt.RowVersion++;
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            OccurredAt = now, ActorId = userId, ActorName = userId,
            Action = "ReadingAttemptAbandoned",
            ResourceType = "ReadingAttempt",
            ResourceId = attempt.Id,
            Details = $"paper={attempt.PaperId}; by=learner",
        });
        await db.SaveChangesAsync(ct);
    }

    public async Task<int> SweepExpiredAsync(CancellationToken ct)
    {
        var policy = await policyService.GetGlobalAsync(ct);
        if (!policy.AutoExpireWorkerEnabled) return 0;

        var now = DateTimeOffset.UtcNow;
        var inactivityCutoff = now.AddMinutes(-policy.AutoExpireAfterMinutes);
        var candidates = await db.ReadingAttempts
            .Where(a => a.Status == ReadingAttemptStatus.InProgress
                // A held attempt (paper_revision_changed_no_snapshot) is never abandoned or expired by the sweep: an
                // administrator must release it with reviewed keys (incident 8 Dec 2026).
                && !a.RequiresAdminReview)
            .ToListAsync(ct);
        var stale = candidates
            .Where(a => a.DeadlineAt <= now || a.LastActivityAt <= inactivityCutoff)
            .Take(Tunables.ReadingExpireSweepBatch.Value)
            .ToList();
        if (stale.Count == 0) return 0;

        // Only what was really saved is graded below: a skipped attempt is still in progress.
        var savedIds = new List<string>(stale.Count);
        foreach (var a in stale)
        {
            a.Status = policy.OnExpirySubmitPolicy == "auto_submit_graded"
                ? ReadingAttemptStatus.Expired
                : ReadingAttemptStatus.Abandoned;
            a.SubmittedAt = now;
            a.RowVersion++;

            try
            {
                await db.SaveChangesAsync(ct);
                savedIds.Add(a.Id);
            }
            catch (DbUpdateConcurrencyException)
            {
                // A concurrent autosave modified this attempt since we read it.
                // The learner is still active — skip and let the next sweep
                // re-evaluate. Detach the stale entity so the context stays clean.
                db.Entry(a).State = EntityState.Detached;
                logger.LogInformation(
                    "ReadingAttemptExpireWorker skipped attempt {AttemptId} due to concurrent modification.",
                    a.Id);
            }
        }

        // If we chose auto_submit_graded, grade each expired attempt now.
        if (policy.OnExpirySubmitPolicy == "auto_submit_graded")
        {
            foreach (var id in savedIds)
            {
                try { await grader.GradeAttemptAsync(id, ct); }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to grade auto-expired attempt {AttemptId}.", id);
                }
            }
        }
        return savedIds.Count;
    }

    private static string CreatePolicySnapshot(
        ReadingResolvedPolicy policy,
        AssessmentMarkingPolicyResolution markingPolicy)
    {
        var node = JsonSerializer.SerializeToNode(policy)?.AsObject() ?? new JsonObject();
        node["markingPolicy"] = JsonSerializer.SerializeToNode(markingPolicy.Document);
        node["markingPolicyVersionKey"] = markingPolicy.PolicyVersionKey;
        node["markingPolicyErrorCode"] = markingPolicy.ErrorCode;
        return node.ToJsonString();
    }
    private static ReadingResolvedPolicy ResolvePolicySnapshot(string json)
    {
        try
        {
            var policy = JsonSerializer.Deserialize<ReadingResolvedPolicy>(json);
            if (policy is not null) return policy;
        }
        catch (JsonException)
        {
            // Fall back to the safe defaults below.
        }

        return new ReadingResolvedPolicy(
            AttemptsPerPaperPerUser: 0,
            AttemptCooldownMinutes: 0,
            PartATimerStrictness: "hard_lock",
            PartATimerMinutes: 15,
            PartBCTimerMinutes: 45,
            GracePeriodSeconds: 10,
            OnExpirySubmitPolicy: "auto_submit_graded",
            CountdownWarnings: new[] { 300, 60, 15 },
            EnabledQuestionTypes: new[]
            {
                nameof(ReadingQuestionType.MatchingTextReference),
                nameof(ReadingQuestionType.ShortAnswer),
                nameof(ReadingQuestionType.SentenceCompletion),
                nameof(ReadingQuestionType.MultipleChoice3),
                nameof(ReadingQuestionType.MultipleChoice4),
                nameof(ReadingQuestionType.FillInBlank),
                nameof(ReadingQuestionType.ShortAnswerLabeled),
                nameof(ReadingQuestionType.MultipleChoiceFlexible),
            },
            ShortAnswerNormalisation: "trim_only",
            // OET-faithful default. Synonym acceptance is non-standard mode.
            ShortAnswerAcceptSynonyms: false,
            MatchingAllowPartialCredit: false,
            UnknownTypeFallbackPolicy: "skip_with_zero",
            ShowExplanationsAfterSubmit: false,
            ShowExplanationsOnlyIfWrong: false,
            ShowCorrectAnswerOnReview: false,
            SubmitRateLimitPerMinute: 5,
            AutosaveRateLimitPerMinute: 120,
            ExtraTimeEntitlementPct: 0,
            AllowMultipleConcurrentAttempts: false,
            AllowPausingAttempt: false,
            AllowResumeAfterExpiry: false,
            AllowPaperReadingMode: false);
    }

    /// <summary>
    /// The effective end of Part A: the scheduled boundary
    /// (<c>StartedAt + PartATimerMinutes</c>), or the moment the candidate
    /// ended Part A early via "Submit Part A" -- whichever comes FIRST.
    /// Taking the minimum keeps the operation monotonic: an early lock can
    /// only shorten Part A, never extend it, and a NULL
    /// <see cref="ReadingAttempt.PartALockedAt"/> reproduces the pre-feature
    /// behaviour exactly.
    /// </summary>
    internal static DateTimeOffset ResolvePartADeadline(ReadingAttempt attempt, ReadingResolvedPolicy policy)
    {
        var scheduled = attempt.StartedAt.AddMinutes(policy.PartATimerMinutes);
        return attempt.PartALockedAt is DateTimeOffset lockedAt && lockedAt < scheduled
            ? lockedAt
            : scheduled;
    }

    /// <summary>
    /// The end of the shared Parts B/C window, anchored to the EFFECTIVE Part A
    /// deadline rather than to <c>StartedAt</c>. Identical arithmetic whenever
    /// Part A ran its full window, and the reason an early Part A submission
    /// still leaves Parts B and C exactly <c>PartBCTimerMinutes</c> to run.
    /// </summary>
    internal static DateTimeOffset ResolvePartBCDeadline(
        ReadingAttempt attempt,
        ReadingResolvedPolicy policy,
        int pausedSeconds)
        => ResolvePartADeadline(attempt, policy)
            .AddMinutes(policy.PartBCTimerMinutes)
            .AddSeconds(pausedSeconds);

    private static bool IsPartABreakPending(
        ReadingAttempt attempt,
        ReadingResolvedPolicy policy,
        DateTimeOffset now)
    {
        if (attempt.Mode != ReadingAttemptMode.Exam || attempt.PartABreakUsed)
        {
            return false;
        }

        var partADeadline = ResolvePartADeadline(attempt, policy);
        var breakWindowEndsAt = partADeadline.AddSeconds(PartABreakMaxSeconds);
        if (attempt.DeadlineAt is DateTimeOffset deadline && deadline < breakWindowEndsAt)
        {
            breakWindowEndsAt = deadline;
        }

        return now >= partADeadline && now < breakWindowEndsAt;
    }

    /// <summary>
    /// Seconds the Parts B/C clock has been paused for the optional break.
    /// Shared with <c>ReadingLearnerEndpoints</c> and <c>LearnerEndpoints</c>
    /// so all four former copies of this arithmetic stay in lockstep.
    /// </summary>
    internal static int ResolveEffectivePartBCPausedSeconds(
        ReadingAttempt attempt,
        ReadingResolvedPolicy policy,
        DateTimeOffset now)
    {
        var persisted = Math.Clamp(attempt.PartBCPausedSeconds, 0, PartABreakMaxSeconds);
        if (attempt.Mode != ReadingAttemptMode.Exam || attempt.PartABreakUsed)
        {
            return persisted;
        }

        var elapsedBreakSeconds = (int)Math.Floor((now - ResolvePartADeadline(attempt, policy)).TotalSeconds);
        return Math.Clamp(Math.Max(persisted, elapsedBreakSeconds), 0, PartABreakMaxSeconds);
    }

    private async Task<bool> CanLearnerSeePaperAsync(string userId, ContentPaper paper, CancellationToken ct)
    {
        if (paper.AppliesToAllProfessions)
        {
            return true;
        }

        var profession = await db.Users
            .AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => user.ActiveProfessionId)
            .SingleOrDefaultAsync(ct);

        return !string.IsNullOrWhiteSpace(profession)
            && string.Equals(paper.ProfessionId, profession, StringComparison.OrdinalIgnoreCase);
    }
}
