using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.MockExams;
using OetLearner.Api.Services.Reading;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Learner-facing Reading endpoints (Slice R4).
///
/// MISSION CRITICAL:
/// Question payloads served to learners NEVER include correct answers,
/// explanations, or accepted-synonyms. Two separate DTOs — projection
/// enforced at the endpoint layer, not relied on at call sites.
///
/// See docs/READING-AUTHORING-PLAN.md.
/// </summary>
public static class ReadingLearnerEndpoints
{
    public static IEndpointRouteBuilder MapReadingLearnerEndpoints(this IEndpointRouteBuilder app)
    {
        // NOTE: under /v1/reading-papers/ (not /v1/reading/) to avoid collision
        // with the legacy LearnerService-backed /v1/reading/attempts/* routes
        // used by the ContentItem / Diagnostic flow.
        var group = app.MapGroup("/v1/reading-papers")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUser");

        group.MapGet("/home", async (
            HttpContext http,
            LearnerDbContext db,
            IReadingPolicyService policy,
            IContentEntitlementService contentEntitlements,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            return Results.Ok(await LearnerEndpoints.GetStructuredReadingHomeAsync(
                userId, db, policy, contentEntitlements, ct));
        });

        // ── Fetch structure (no answers, no explanations) ───────────────────
        group.MapGet("/papers/{paperId}/structure", async (
            string paperId,
            string? attemptId,
            HttpContext http,
            LearnerDbContext db,
            IReadingPolicyService policyService,
            IContentEntitlementService entitlements,
            CancellationToken ct) =>
        {
            var globalPolicy = await policyService.GetGlobalAsync(ct);
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");

            // Full revision pinning (owner decision R3, 10 Dec 2026): a player that resumes an attempt passes its attempt id. If
            // the paper was republished after the attempt started, the learner is shown the stored copy of the revision the
            // attempt started on, never the changed paper; with no stored copy the answer is a refusal, never the current rows.
            if (!string.IsNullOrWhiteSpace(attemptId))
            {
                var pinAttempt = await db.ReadingAttempts.AsNoTracking()
                    .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId && a.PaperId == paperId, ct);
                if (pinAttempt is not null)
                {
                    var pin = await ReadingRevisionPinning.ResolveAsync(db, pinAttempt, ct);
                    if (pin.Moved)
                    {
                        var pinnedPaper = await db.ContentPapers.AsNoTracking()
                            .FirstOrDefaultAsync(p => p.Id == paperId && p.SubtestCode == "reading", ct);
                        if (pinnedPaper is null) throw PaperUnavailable();
                        await entitlements.RequireAccessAsync(userId, pinnedPaper, ct);
                        var view = ReadingLearnerView.TryRead(pin.Snapshot?.ViewJson);
                        if (view is null)
                        {
                            return new ApiErrorResult(409, "reading_attempt_revision_content_unavailable",
                                "This paper was updated after your attempt started. Your saved answers are safe and your attempt is being reviewed; it cannot be continued on the updated paper.");
                        }

                        var pinnedPolicy = await policyService.ResolveForUserAsync(userId, ct);

                        // Owner P0 13 Dec 2026: the player can end up with nothing to
                        // render (blank Part A pane, no document request) when the
                        // stored revision copy carries no document the player can
                        // use. That happens when the copy was written before the
                        // question-paper PDFs were attached, and also when it carries
                        // entries whose part code or download path the player cannot
                        // match. The frozen copy protects the QUESTIONS and the
                        // ANSWERS; the booklet is the paper's own document, so any
                        // part the stored copy cannot serve falls back to the live
                        // ready document for that part. Parts it can serve stay
                        // exactly as stored.
                        var liveDocuments = await ReadingLearnerView.BuildAsync(db, paperId, ct);
                        var questionPaperAssets = StoredOrLiveDocuments(
                            view.Value.QuestionPaperAssets,
                            liveDocuments.QuestionPaperAssets);

                        return Results.Ok(new
                        {
                            paper = new
                            {
                                pinnedPaper.Id,
                                pinnedPaper.Title,
                                pinnedPaper.Slug,
                                pinnedPaper.SubtestCode,
                                allowPaperReadingMode = pinnedPolicy.AllowPaperReadingMode,
                                questionPaperAssets,
                                policy = new
                                {
                                    fontScaleUserControl = pinnedPolicy.FontScaleUserControl,
                                    highContrastMode = pinnedPolicy.HighContrastMode,
                                    screenReaderOptimised = pinnedPolicy.ScreenReaderOptimised,
                                },
                            },
                            parts = view.Value.Parts,
                        });
                    }
                }
            }

            // A Mock Exam Centre paper is hidden from practice; its own candidate reaches it in the exam player.
            var paper = await db.ContentPapers.AsNoTracking()
                .Where(p => p.Id == paperId && p.SubtestCode == "reading")
                .WhereAttemptableOrOwnMockExam(db, userId, globalPolicy.AllowAttemptOnArchivedPaper, allowOwnMockExam: true)
                .FirstOrDefaultAsync(ct);
            if (paper is null)
                throw PaperUnavailable();

            if (!await CanLearnerSeePaperAsync(db, http, userId, paper, ct))
                throw PaperUnavailable();

            await entitlements.RequireAccessAsync(userId, paper, ct);
            var resolvedPolicy = await policyService.ResolveForUserAsync(userId, ct);

            // The same builder produces the copy stored with each published revision, so the live view and the pinned view of an
            // attempt that started on an older revision can never drift apart (owner decision R3, 10 Dec 2026).
            var built = await ReadingLearnerView.BuildAsync(db, paperId, ct);

            // The learner's unfinished exam attempt (this paper first), so the paper page reopens it instead of offering a start
            // that the server refuses (bug report 12 Dec 2026).
            var openAttempt = string.IsNullOrWhiteSpace(attemptId)
                ? await db.ReadingAttempts.AsNoTracking()
                    .Where(a => a.UserId == userId
                        && a.Status == ReadingAttemptStatus.InProgress
                        && a.Mode == ReadingAttemptMode.Exam)
                    .OrderByDescending(a => a.PaperId == paperId)
                    .ThenByDescending(a => a.StartedAt)
                    .Select(a => new { attemptId = a.Id, paperId = a.PaperId })
                    .FirstOrDefaultAsync(ct)
                : null;

            // Every question is projected to the learner-safe shape inside the builder. Critical.
            return Results.Ok(new
            {
                paper = new
                {
                    paper.Id,
                    paper.Title,
                    paper.Slug,
                    paper.SubtestCode,
                    allowPaperReadingMode = resolvedPolicy.AllowPaperReadingMode,
                    questionPaperAssets = built.QuestionPaperAssets,
                    // Phase 5 closure — surface three a11y opt-ins to the
                    // learner client so the player can render its settings
                    // panel only when the policy explicitly enables each
                    // toggle. Mirrors the AllowPaperReadingMode pattern
                    // immediately above.
                    policy = new
                    {
                        fontScaleUserControl = resolvedPolicy.FontScaleUserControl,
                        highContrastMode = resolvedPolicy.HighContrastMode,
                        screenReaderOptimised = resolvedPolicy.ScreenReaderOptimised,
                    },
                },
                parts = built.Parts,
                openAttempt,
            });
        });

        // ── Start attempt ──────────────────────────────────────────────────

        group.MapGet("/papers/{paperId}/annotations", async (
            string paperId,
            LearnerDbContext db,
            IReadingPolicyService policyService,
            IContentEntitlementService entitlements,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            if (!await CanAccessReadingPaperAsync(db, http, policyService, entitlements, userId, paperId, ct))
                return Results.NotFound();

            var rows = await db.ReadingPaperAnnotations.AsNoTracking()
                .Where(a => a.UserId == userId && a.PaperId == paperId)
                .OrderBy(a => a.ContentPaperAssetId)
                .ThenBy(a => a.PageNumber)
                .ThenBy(a => a.CreatedAt)
                .Take(2000)
                .ToListAsync(ct);
            return Results.Ok(rows.Select(a => new ReadingPaperAnnotationDto(
                a.Id,
                a.PaperId,
                a.ContentPaperAssetId,
                a.PageNumber,
                a.Kind.ToString(),
                SafeParseJson(a.GeometryJson),
                a.CreatedAt,
                a.UpdatedAt)));
        });

        group.MapPost("/papers/{paperId}/annotations", async (
            string paperId,
            ReadingPaperAnnotationMutationDto dto,
            LearnerDbContext db,
            IReadingPolicyService policyService,
            IContentEntitlementService entitlements,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var validation = await ValidateAnnotationMutationAsync(db, http, policyService, entitlements, userId, paperId, dto, ct);
            if (validation is not null) return validation;

            var now = DateTimeOffset.UtcNow;
            var row = new ReadingPaperAnnotation
            {
                Id = $"rpa_{Guid.NewGuid():N}",
                UserId = userId,
                PaperId = paperId,
                ContentPaperAssetId = dto.ContentPaperAssetId,
                PageNumber = dto.PageNumber,
                Kind = Enum.Parse<ReadingPaperAnnotationKind>(dto.Kind, ignoreCase: true),
                GeometryJson = dto.GeometryJson.GetRawText(),
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.ReadingPaperAnnotations.Add(row);
            await db.SaveChangesAsync(ct);
            return Results.Created(
                $"/v1/reading-papers/papers/{paperId}/annotations/{row.Id}",
                new ReadingPaperAnnotationDto(row.Id, row.PaperId, row.ContentPaperAssetId,
                    row.PageNumber, row.Kind.ToString(), SafeParseJson(row.GeometryJson), row.CreatedAt, row.UpdatedAt));
        }).RequireRateLimiting("PerUserWrite");

        group.MapPut("/papers/{paperId}/annotations/{annotationId}", async (
            string paperId,
            string annotationId,
            ReadingPaperAnnotationMutationDto dto,
            LearnerDbContext db,
            IReadingPolicyService policyService,
            IContentEntitlementService entitlements,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var validation = await ValidateAnnotationMutationAsync(db, http, policyService, entitlements, userId, paperId, dto, ct);
            if (validation is not null) return validation;

            var row = await db.ReadingPaperAnnotations
                .FirstOrDefaultAsync(a => a.Id == annotationId && a.UserId == userId && a.PaperId == paperId, ct);
            if (row is null) return Results.NotFound();

            row.ContentPaperAssetId = dto.ContentPaperAssetId;
            row.PageNumber = dto.PageNumber;
            row.Kind = Enum.Parse<ReadingPaperAnnotationKind>(dto.Kind, ignoreCase: true);
            row.GeometryJson = dto.GeometryJson.GetRawText();
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new ReadingPaperAnnotationDto(row.Id, row.PaperId, row.ContentPaperAssetId,
                row.PageNumber, row.Kind.ToString(), SafeParseJson(row.GeometryJson), row.CreatedAt, row.UpdatedAt));
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/papers/{paperId}/annotations/{annotationId}", async (
            string paperId,
            string annotationId,
            LearnerDbContext db,
            IReadingPolicyService policyService,
            IContentEntitlementService entitlements,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            if (!await CanAccessReadingPaperAsync(db, http, policyService, entitlements, userId, paperId, ct))
                return Results.NotFound();
            var row = await db.ReadingPaperAnnotations
                .FirstOrDefaultAsync(a => a.Id == annotationId && a.UserId == userId && a.PaperId == paperId, ct);
            if (row is null) return Results.NotFound();
            db.ReadingPaperAnnotations.Remove(row);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/papers/{paperId}/annotations", async (
            string paperId,
            string scope,
            string? assetId,
            LearnerDbContext db,
            IReadingPolicyService policyService,
            IContentEntitlementService entitlements,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            if (!await CanAccessReadingPaperAsync(db, http, policyService, entitlements, userId, paperId, ct))
                return Results.NotFound();

            var normalizedScope = scope.Trim().ToLowerInvariant();
            if (normalizedScope == "asset")
            {
                if (string.IsNullOrWhiteSpace(assetId))
                    return new ApiErrorResult(400, "reading_annotation_asset_required", "assetId is required when scope=asset.");
                if (!await IsReadingPdfAssetForPaperAsync(db, paperId, assetId, ct))
                    return new ApiErrorResult(400, "reading_annotation_asset_invalid", "Asset does not belong to this Reading paper.");
            }
            else if (normalizedScope != "paper")
            {
                return new ApiErrorResult(400, "reading_annotation_scope_invalid", "scope must be asset or paper.");
            }

            var query = db.ReadingPaperAnnotations.Where(a => a.UserId == userId && a.PaperId == paperId);
            if (normalizedScope == "asset")
                query = query.Where(a => a.ContentPaperAssetId == assetId);
            db.ReadingPaperAnnotations.RemoveRange(await query.ToListAsync(ct));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireRateLimiting("PerUserWrite");

        group.MapPost("/papers/{paperId}/attempts", async (
            string paperId,
            string? mockAttemptId,
            string? mockSectionId,
            IReadingAttemptService svc,
            MockService mockService,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                var hasMockBinding = await mockService.ValidateSectionContentAttemptBindingTargetIfRequestedAsync(
                    userId,
                    mockAttemptId,
                    mockSectionId,
                    "reading",
                    paperId,
                    ct);
                // Mock sections are billed once via the mock credit — skip the
                // per-paper Reading objective-practice debit so they don't
                // double-charge the learner's Reading test allowance.
                var started = await svc.StartAsync(userId, paperId, ct, isMockSection: hasMockBinding);
                await mockService.BindSectionContentAttemptIfRequestedAsync(
                    userId,
                    mockAttemptId,
                    mockSectionId,
                    started.AttemptId,
                    "reading",
                    paperId,
                    ct);
                return Results.Ok(started);
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_attempt_rejected", ApiErrorResult.SafeMessage(ex, "The Reading attempt request was rejected.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        group.MapPost("/attempts/{attemptId}/break/resume", async (
            string attemptId,
            IReadingAttemptService svc,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                var resumed = await svc.ResumePartABreakAsync(userId, attemptId, ct);
                return Results.Ok(resumed);
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_break_rejected", ApiErrorResult.SafeMessage(ex, "The break could not be resumed.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        // ── End Part A early ───────────────────────────────────────────────
        // The candidate finished Part A before its 15-minute window expired
        // and pressed "Submit Part A". Locks Part A at once and opens the
        // existing optional break; "Resume Test" on that screen then starts
        // Parts B and C with their full shared window. Idempotent server-side,
        // so a double-click or a retry is harmless.
        group.MapPost("/attempts/{attemptId}/part-a/lock", async (
            string attemptId,
            IReadingAttemptService svc,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                var locked = await svc.LockPartAAsync(userId, attemptId, ct);
                return Results.Ok(locked);
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_part_a_lock_rejected", ApiErrorResult.SafeMessage(ex, "Part A could not be locked.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        // ── Autosave one answer ────────────────────────────────────────────
        group.MapPut("/attempts/{attemptId}/answers/{questionId}", async (
            string attemptId, string questionId,
            AnswerSaveDto dto,
            IReadingAttemptService svc, HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                // F-070 — optional per-question confidence. Validated here rather
                // than trusted, and passed through as null when the client does
                // not send it, which the service treats as "leave any stored
                // rating alone".
                ReadingConfidence? confidence = null;
                if (dto.Confidence is int requestedConfidence)
                {
                    if (!Enum.IsDefined(typeof(ReadingConfidence), requestedConfidence))
                    {
                        return new ApiErrorResult(
                            400,
                            "reading_confidence_invalid",
                            "confidence must be 0 (guessed), 1 (unsure), 2 (fairly sure) or 3 (certain).");
                    }

                    confidence = (ReadingConfidence)requestedConfidence;
                }

                await svc.SaveAnswerAsync(userId, attemptId, questionId, dto.UserAnswerJson, dto.ElapsedMs, confidence, ct);
                return Results.NoContent();
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_answer_rejected", ApiErrorResult.SafeMessage(ex, "The answer could not be saved.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");
        // P0-B6 2026-05 hardening: autosave was the only write endpoint in
        // the Reading surface without a rate limit. A misbehaving client
        // (stuck retry loop, hostile script) could spam ~36 000 writes per
        // attempt-hour and bloat the DB. The shared PerUserWrite policy
        // enforces a per-user ceiling consistent with submit / break /
        // error-bank deletion.

        // ── Rule-out annotations (R08 parity with Listening) ───────────────
        // Persist the learner's per-question strikethrough / highlight payload
        // so it survives refresh, resume, and section navigation. The client
        // debounces 400 ms and PUTs the whole payload (last-write-wins). Rate-
        // limited for the same anti-abuse reason as autosave above; the GET is
        // a cheap read used for hydration fallback (like GET /attempts/{id}).
        group.MapPut("/attempts/{attemptId}/annotations", async (
            string attemptId,
            SaveReadingAnnotationsDto dto,
            IReadingAttemptService svc, HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                await svc.SaveAnnotationsAsync(userId, attemptId, dto.AnnotationsJson, ct);
                return Results.NoContent();
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_annotations_rejected", ApiErrorResult.SafeMessage(ex, "The annotations could not be saved.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        group.MapGet("/attempts/{attemptId}/annotations", async (
            string attemptId,
            IReadingAttemptService svc, HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                var json = await svc.GetAnnotationsAsync(userId, attemptId, ct);
                return Results.Ok(new { annotationsJson = json });
            }
            catch (InvalidOperationException)
            {
                return Results.NotFound();
            }
        });

        // ── Submit ─────────────────────────────────────────────────────────
        group.MapPost("/attempts/{attemptId}/abandon", async (
            string attemptId,
            IReadingAttemptService svc,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                await svc.AbandonAsync(userId, attemptId, ct);
                return Results.Ok(new { abandoned = true });
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_attempt_rejected", ApiErrorResult.SafeMessage(ex, "This attempt could not be abandoned.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        group.MapPost("/attempts/{attemptId}/submit", async (
            string attemptId,
            IReadingAttemptService svc, LearnerDbContext db,
            HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                var idempotencyKey = http.Request.Headers.TryGetValue("Idempotency-Key", out var hdr)
                    ? hdr.ToString()
                    : null;
                var result = await svc.SubmitAsync(userId, attemptId, idempotencyKey, ct);
                // A Mock Exam Centre attempt never reveals answers or a score at submission (brief section 10).
                if (await MockExamPaperAccess.IsReviewLockedAsync(db, attemptId, ct))
                {
                    return Results.Ok(new { attemptId, reviewLocked = true, reviewRoute = (string?)null });
                }
                var paperId = await db.ReadingAttempts.AsNoTracking()
                    .Where(a => a.Id == attemptId && a.UserId == userId)
                    .Select(a => a.PaperId)
                    .FirstOrDefaultAsync(ct);
                return Results.Ok(new
                {
                    attemptId,
                    result.RawScore,
                    result.MaxRawScore,
                    result.ScaledScore,
                    result.GradeLetter,
                    result.ScoreConversionTableVersionKey,
                    result.ScoreConversionErrorCode,
                    result.ScoreConversionGrade,
                    result.ScoreConversionPassed,
                    result.CorrectCount,
                    result.IncorrectCount,
                    result.InvalidCount,
                    result.UnansweredCount,
                    reviewRoute = string.IsNullOrWhiteSpace(paperId)
                        ? null
                        : $"/reading/paper/{paperId}/results?attemptId={attemptId}",
                    answers = result.Answers,
                });
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_submit_rejected", ApiErrorResult.SafeMessage(ex, "The attempt could not be submitted.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        // ── Read an existing attempt (for resume + results page) ───────────
        group.MapGet("/attempts/{attemptId}", async (
            string attemptId,
            LearnerDbContext db,
            HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var attempt = await db.ReadingAttempts.AsNoTracking()
                .Include(a => a.Answers)
                .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct);
            if (attempt is null) return Results.NotFound();

            var policy = ResolvePolicySnapshot(attempt.PolicySnapshotJson);
            // A Mock Exam Centre attempt keeps marks and correctness hidden until the whole Mock is complete.
            var reviewLocked = await MockExamPaperAccess.IsReviewLockedAsync(db, attempt.Id, ct);
            var isSubmitted = attempt.Status == ReadingAttemptStatus.Submitted && !reviewLocked;
            var showExplain = isSubmitted
                && policy.ShowExplanationsAfterSubmit;
            var scopeIds = ParseScopeQuestionIdsForPlayer(attempt.ScopeJson);
            // The question count of the revision the attempt started on (owner decision R3): the stored copy when the paper was
            // republished since, the current rows otherwise.
            var attemptPin = scopeIds is null ? await ReadingRevisionPinning.ResolveAsync(db, attempt, ct) : null;
            var totalQuestions = scopeIds?.Count
                ?? (attemptPin is { Moved: true, Snapshot: { } pinnedKeys }
                    ? pinnedKeys.Questions.Count
                    : await CountQuestionsForPaperAsync(db, attempt.PaperId, ct));
            var now = DateTimeOffset.UtcNow;
            var (partADeadline, partBCDeadline) = ResolveAttemptDeadlines(attempt, policy, now);
            var breakWindowActive = attempt.Mode == ReadingAttemptMode.Exam
                && !attempt.PartABreakUsed
                && now < partADeadline.AddSeconds(ReadingAttemptService.PartABreakMaxSeconds);
            var hasApprovedConversion = HasApprovedScoreConversion(attempt);
            var isUntimed = ReadingAttemptScope.FromJson(attempt.ScopeJson).IsUntimed;

            return Results.Ok(new
            {
                attempt.Id,
                attempt.PaperId,
                serverNow = now,
                status = attempt.Status.ToString(),
                mode = attempt.Mode.ToString(),
                isUntimed,
                scopeQuestionIds = scopeIds,
                attempt.StartedAt,
                attempt.DeadlineAt,
                attempt.SubmittedAt,
                RawScore = reviewLocked ? null : attempt.RawScore,
                reviewLocked,
                requiresAdminReview = attempt.RequiresAdminReview,
                adminReviewReason = attempt.RequiresAdminReview ? attempt.AdminReviewReason : null,
                scaledScore = hasApprovedConversion && !reviewLocked ? attempt.ScaledScore : null,
                attempt.MaxRawScore,
                partADeadlineAt = partADeadline,
                partBCDeadlineAt = partBCDeadline,
                partABreakAvailable = attempt.Mode == ReadingAttemptMode.Exam,
                partABreakResumed = attempt.Mode != ReadingAttemptMode.Exam || attempt.PartABreakUsed,
                partBCTimerPausedAt = breakWindowActive
                    ? partADeadline
                    : (DateTimeOffset?)null,
                partBCPausedSeconds = ReadingAttemptService.ResolveEffectivePartBCPausedSeconds(attempt, policy, now),
                partABreakMaxSeconds = attempt.Mode == ReadingAttemptMode.Exam
                    ? ReadingAttemptService.PartABreakMaxSeconds
                    : 0,
                answeredCount = attempt.Answers.Count,
                totalQuestions,
                canResume = attempt.Status == ReadingAttemptStatus.InProgress
                    && (attempt.DeadlineAt is null || attempt.DeadlineAt >= now || policy.AllowResumeAfterExpiry),
                answers = attempt.Answers.Select(a => new
                {
                    a.ReadingQuestionId,
                    a.UserAnswerJson,
                    // Never expose correctness or marks while the attempt is
                    // in progress. The player needs the saved answer only;
                    // grading feedback becomes available through the
                    // post-submit review contract.
                    IsCorrect = isSubmitted ? a.IsCorrect : null,
                    PointsEarned = isSubmitted ? a.PointsEarned : 0,
                    a.AnsweredAt,
                }),
                showExplanations = showExplain,
                // R08 — hydrate the learner's saved rule-out / highlight marks
                // when resuming (or reopening a submitted attempt read-only).
                annotationsJson = attempt.AnnotationsJson,
            });
        });

        group.MapPost("/attempts/{attemptId}/answer-reports", async (
            string attemptId,
            AnswerKeyReportCreateRequest request,
            AnswerKeyReportService reports,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            return Results.Ok(await reports.CreateReadingAsync(userId, attemptId, request, ct));
        }).RequireRateLimiting("PerUserWrite").WithMockExamReviewLock();

        group.MapGet("/attempts/{attemptId}/answer-reports", async (
            string attemptId,
            AnswerKeyReportService reports,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            return Results.Ok(new { items = await reports.ListReadingForAttemptAsync(userId, attemptId, ct) });
        }).WithMockExamReviewLock();

        group.MapGet("/attempts/{attemptId}/review", async (
            string attemptId,
            LearnerDbContext db,
            HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            return await BuildReviewAsync(db, userId, attemptId, ct);
        }).WithMockExamReviewLock();

        // ── Per-user policy snapshot (what timer / limits apply to me) ─────
        group.MapGet("/me/policy", async (
            IReadingPolicyService pol, HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var policy = await pol.ResolveForUserAsync(userId, ct);
            return Results.Ok(policy);
        });

        // ── Course pathway snapshot (diagnostic → drills → mocks → ready) ──
        group.MapGet("/me/pathway", async (
            IReadingPathwayService pathway, HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrEmpty(userId)) return Results.Unauthorized();
            var snap = await pathway.GetPathwayAsync(userId, ct);
            return Results.Ok(snap);
        }).RequireAuthorization();

        // ════════════════════════════════════════════════════════════════
        // Phase 3 — Practice Mode + Error Bank
        // ════════════════════════════════════════════════════════════════

        // ── Start a Learning-mode attempt against a published paper ──────
        // `untimed=true` is the Final Developer Brief item-7 "Untimed Practice —
        // Full Exam" launcher: no timer, and StartInModeAsync rejects it unless
        // the candidate already has a prior attempt on this paper.
        group.MapPost("/papers/{paperId}/practice/learning", async (
            string paperId, bool? untimed, IReadingAttemptService svc, HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            try
            {
                var isUntimed = untimed ?? false;
                var scopeJson = JsonSerializer.Serialize(new { kind = "learning", untimed = isUntimed });
                var started = await svc.StartInModeAsync(
                    userId, paperId, ReadingAttemptMode.Learning, scopeJson, ct, untimed: isUntimed);
                return Results.Ok(new
                {
                    mode = "Learning",
                    started.AttemptId,
                    started.StartedAt,
                    started.DeadlineAt,
                    started.PartADeadlineAt,
                    started.PartBCDeadlineAt,
                    started.PaperTitle,
                    started.PartATimerMinutes,
                    started.PartBCTimerMinutes,
                    started.IsUntimed,
                    started.FeedbackMessage,
                    playerRoute = $"/reading/paper/{paperId}?attemptId={started.AttemptId}&mode=learning{(isUntimed ? "&untimed=true" : "")}",
                });
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_attempt_rejected", ApiErrorResult.SafeMessage(ex, "The Reading attempt request was rejected.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        // ── Start a Part-scoped practice attempt against a paper ─────────
        // `untimed=true` is the Final Developer Brief item-7 "Untimed Practice —
        // Part A/B/C only" launcher: no timer, and StartInModeAsync rejects it
        // unless the candidate already has a prior attempt on this paper.
        group.MapPost("/papers/{paperId}/practice/parts/{partCode}", async (
            string paperId,
            string partCode,
            bool? untimed,
            IReadingAttemptService svc,
            LearnerDbContext db,
            IReadingPolicyService policyService,
            IContentEntitlementService contentEntitlements,
            HttpContext http,
            CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");

            if (!Enum.TryParse<ReadingPartCode>(partCode, ignoreCase: true, out var parsedPart)
                || parsedPart is not (ReadingPartCode.A or ReadingPartCode.B or ReadingPartCode.C))
            {
                return new ApiErrorResult(400, "part_code_invalid", "partCode must be A, B, or C.");
            }

            var globalPolicy = await policyService.GetGlobalAsync(ct);
            var paper = await db.ContentPapers.AsNoTracking()
                .Where(p => p.Id == paperId && p.SubtestCode == "reading")
                .WhereAttemptable(globalPolicy.AllowAttemptOnArchivedPaper)
                .FirstOrDefaultAsync(ct);
            if (paper is null || !await CanLearnerSeePaperAsync(db, http, userId, paper, ct))
                return Results.NotFound();

            await contentEntitlements.RequireAccessAsync(userId, paper, ct);

            var questionIds = await db.ReadingQuestions.AsNoTracking()
                .Where(q => q.Part!.PaperId == paperId && q.Part.PartCode == parsedPart)
                .OrderBy(q => q.DisplayOrder)
                .Select(q => q.Id)
                .ToListAsync(ct);
            if (questionIds.Count == 0)
                return new ApiErrorResult(400, "part_practice_no_questions", $"No Part {parsedPart} questions are authored for this paper.");

            var isUntimed = untimed ?? false;
            var minutes = parsedPart switch
            {
                ReadingPartCode.A => 15,
                ReadingPartCode.B => 12,
                ReadingPartCode.C => 33,
                _ => 15,
            };
            var scope = new
            {
                kind = "part-practice",
                label = $"Part {parsedPart} practice",
                partCode = parsedPart.ToString(),
                minutes,
                questionIds,
                untimed = isUntimed,
            };

            try
            {
                var started = await svc.StartInModeAsync(
                    userId, paperId, ReadingAttemptMode.Drill,
                    JsonSerializer.Serialize(scope), ct, untimed: isUntimed);
                return Results.Ok(new
                {
                    mode = "Drill",
                    started.AttemptId,
                    started.StartedAt,
                    started.DeadlineAt,
                    started.PaperTitle,
                    minutes = isUntimed ? (int?)null : minutes,
                    started.IsUntimed,
                    questionCount = questionIds.Count,
                    partPractice = new { partCode = parsedPart.ToString(), title = $"Part {parsedPart} practice" },
                    started.FeedbackMessage,
                    playerRoute = $"/reading/paper/{paperId}?attemptId={started.AttemptId}&mode=part-practice&part={parsedPart}{(isUntimed ? "&untimed=true" : "")}",
                });
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_attempt_rejected", ApiErrorResult.SafeMessage(ex, "The Reading attempt request was rejected.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        // ── AI Reading Performance Snapshot (Final Developer Brief item 8) ──
        // Real per-Part accuracy computed from the candidate's own graded
        // answers — no separate pathway/drill system, just the weakest Part
        // and its most common missed skill/question type.
        group.MapGet("/practice/performance-snapshot", async (
            HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");

            var attemptIds = await db.ReadingAttempts.AsNoTracking()
                .Where(a => a.UserId == userId && a.Status == ReadingAttemptStatus.Submitted)
                .Select(a => a.Id)
                .ToListAsync(ct);

            var graded = await db.ReadingAnswers.AsNoTracking()
                .Where(ans => attemptIds.Contains(ans.ReadingAttemptId) && ans.IsCorrect != null)
                .Join(db.ReadingQuestions.AsNoTracking(), ans => ans.ReadingQuestionId, q => q.Id,
                    (ans, q) => new { ans.IsCorrect, q.ReadingPartId, q.SkillTag, q.QuestionType })
                .Join(db.ReadingParts.AsNoTracking(), x => x.ReadingPartId, p => p.Id,
                    (x, p) => new { x.IsCorrect, x.SkillTag, x.QuestionType, p.PartCode })
                .ToListAsync(ct);

            var byPart = graded
                .GroupBy(x => x.PartCode)
                .Select(g => new
                {
                    partCode = g.Key,
                    total = g.Count(),
                    correct = g.Count(x => x.IsCorrect == true),
                    accuracyPct = (int)Math.Round(100.0 * g.Count(x => x.IsCorrect == true) / g.Count()),
                })
                .OrderBy(x => x.partCode)
                .ToList();

            // Keep this concise and practical (brief item 8) — don't show a
            // snapshot until there's enough graded history to mean something.
            const int MinAnsweredForSnapshot = 5;
            if (graded.Count < MinAnsweredForSnapshot || byPart.Count == 0)
            {
                return Results.Ok(new { available = false });
            }

            var weakest = byPart.OrderBy(x => x.accuracyPct).First();
            var mainIssue = graded
                .Where(x => x.PartCode == weakest.partCode && x.IsCorrect == false)
                .GroupBy(x => string.IsNullOrWhiteSpace(x.SkillTag) ? x.QuestionType.ToString() : x.SkillTag)
                .OrderByDescending(g => g.Count())
                .Select(g => g.Key)
                .FirstOrDefault();

            return Results.Ok(new
            {
                available = true,
                weakestPart = weakest.partCode.ToString(),
                accuracyByPart = byPart.Select(x => new { partCode = x.partCode.ToString(), accuracyPct = x.accuracyPct }),
                mainIssue = mainIssue is null ? null : HumanizeSkillTag(mainIssue),
            });
        });

        // ── List the learner's current Error Bank ────────────────────────
        group.MapGet("/practice/error-bank", async (
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct,
            string? partCode = null,
            int? limit = null) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");

            var take = Math.Clamp(limit ?? 50, 1, 200);
            var query = db.ReadingErrorBankEntries.AsNoTracking()
                .Where(e => e.UserId == userId && !e.IsResolved);
            if (!string.IsNullOrWhiteSpace(partCode)
                && Enum.TryParse<ReadingPartCode>(partCode, ignoreCase: true, out var pc))
            {
                query = query.Where(e => e.PartCode == pc);
            }

            var entries = await query
                .OrderByDescending(e => e.LastSeenWrongAt)
                .Take(take)
                .ToListAsync(ct);

            var questionIds = entries.Select(e => e.ReadingQuestionId).ToList();
            var paperIds = entries.Select(e => e.PaperId).Distinct().ToList();
            var questions = await db.ReadingQuestions.AsNoTracking()
                .Where(q => questionIds.Contains(q.Id))
                .ToDictionaryAsync(q => q.Id, ct);
            var papers = await db.ContentPapers.AsNoTracking()
                .Where(p => paperIds.Contains(p.Id))
                .Select(p => new { p.Id, p.Title, p.Slug })
                .ToDictionaryAsync(p => p.Id, ct);

            var byPart = entries
                .GroupBy(e => e.PartCode)
                .ToDictionary(g => g.Key.ToString(), g => g.Count());

            var summary = await db.ReadingErrorBankEntries.AsNoTracking()
                .Where(e => e.UserId == userId)
                .GroupBy(e => e.IsResolved)
                .Select(g => new { resolved = g.Key, count = g.Count() })
                .ToListAsync(ct);

            return Results.Ok(new
            {
                totals = new
                {
                    open = summary.FirstOrDefault(s => !s.resolved)?.count ?? 0,
                    resolved = summary.FirstOrDefault(s => s.resolved)?.count ?? 0,
                    byPart,
                },
                entries = entries.Select(e =>
                {
                    questions.TryGetValue(e.ReadingQuestionId, out var q);
                    papers.TryGetValue(e.PaperId, out var p);
                    return new
                    {
                        e.Id,
                        e.ReadingQuestionId,
                        partCode = e.PartCode.ToString(),
                        e.TimesWrong,
                        e.LastSeenWrongAt,
                        e.LastWrongAttemptId,
                        questionStem = q?.Stem,
                        questionType = q?.QuestionType.ToString(),
                        skillTag = q?.SkillTag,
                        paper = p is null ? null : new { p.Id, p.Title, p.Slug },
                    };
                }),
            });
        });

        // ── Clear an Error Bank entry (learner is confident) ─────────────
        group.MapDelete("/practice/error-bank/{entryId}", async (
            string entryId,
            LearnerDbContext db,
            HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            var entry = await db.ReadingErrorBankEntries
                .FirstOrDefaultAsync(e => e.Id == entryId && e.UserId == userId, ct);
            if (entry is null) return Results.NotFound();
            if (entry.IsResolved) return Results.NoContent();
            entry.IsResolved = true;
            entry.ResolvedAt = DateTimeOffset.UtcNow;
            entry.ResolvedReason = "cleared_by_user";
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireRateLimiting("PerUserWrite");

        // ── Catalogue: list available drill templates ────────────────────
        group.MapGet("/practice/drills", () =>
        {
            return Results.Ok(new
            {
                drills = ReadingDrillCatalogue.All.Select(d => new
                {
                    d.Code,
                    d.Title,
                    d.Description,
                    partCode = d.PartCode.ToString(),
                    d.SkillTag,
                    d.QuestionCount,
                    d.Minutes,
                }),
                miniTests = new[]
                {
                    new { minutes = 5, label = "5-minute mini-test", questionCount = 6 },
                    new { minutes = 10, label = "10-minute mini-test", questionCount = 12 },
                    new { minutes = 15, label = "15-minute mini-test", questionCount = 18 },
                },
            });
        });

        // ── Start a Drill attempt against a paper ────────────────────────
        group.MapPost("/papers/{paperId}/practice/drills/{drillCode}", async (
            string paperId, string drillCode,
            IReadingAttemptService svc, LearnerDbContext db,
            HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");

            var template = ReadingDrillCatalogue.Find(drillCode);
            if (template is null)
                return new ApiErrorResult(400, "drill_unknown", $"Unknown drill code '{drillCode}'.");

            var sample = await ReadingPracticeSampler.SampleAsync(
                db, paperId, template.PartCode, template.SkillTag, template.QuestionCount, ct);
            if (sample.Count == 0)
                return new ApiErrorResult(400, "drill_no_questions", "No matching questions are authored for this drill on this paper.");

            var scope = new
            {
                kind = "drill",
                drillCode = template.Code,
                label = template.Title,
                partCode = template.PartCode.ToString(),
                skillTag = template.SkillTag,
                minutes = template.Minutes,
                questionIds = sample,
            };
            try
            {
                var started = await svc.StartInModeAsync(
                    userId, paperId, ReadingAttemptMode.Drill,
                    JsonSerializer.Serialize(scope), ct);
                return Results.Ok(new
                {
                    mode = "Drill",
                    started.AttemptId,
                    started.StartedAt,
                    started.DeadlineAt,
                    started.PaperTitle,
                    minutes = template.Minutes,
                    questionCount = sample.Count,
                    started.FeedbackMessage,
                    drill = new { template.Code, template.Title, partCode = template.PartCode.ToString() },
                    playerRoute = $"/reading/paper/{paperId}?attemptId={started.AttemptId}&mode=drill",
                });
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_attempt_rejected", ApiErrorResult.SafeMessage(ex, "The Reading attempt request was rejected.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        // ── Start a 5/10/15-minute Mini-Test against a paper ─────────────
        group.MapPost("/papers/{paperId}/practice/mini-test", async (
            string paperId, MiniTestRequest dto,
            IReadingAttemptService svc, LearnerDbContext db,
            HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");
            if (dto.Minutes is not (5 or 10 or 15))
                return new ApiErrorResult(400, "minitest_minutes_invalid", "Mini-test minutes must be 5, 10, or 15.");

            // Heuristic: ~1 question per 50s of available time (matches OET pace).
            var targetCount = dto.Minutes switch { 5 => 6, 10 => 12, _ => 18 };
            var sample = await ReadingPracticeSampler.SampleMixedAsync(db, paperId, targetCount, ct);
            if (sample.Count == 0)
                return new ApiErrorResult(400, "minitest_no_questions", "This paper has no authored questions to sample.");

            var scope = new
            {
                kind = "mini-test",
                label = $"{dto.Minutes}-minute mini-test",
                minutes = dto.Minutes,
                questionIds = sample,
            };
            try
            {
                var started = await svc.StartInModeAsync(
                    userId, paperId, ReadingAttemptMode.MiniTest,
                    JsonSerializer.Serialize(scope), ct);
                return Results.Ok(new
                {
                    mode = "MiniTest",
                    started.AttemptId,
                    started.StartedAt,
                    started.DeadlineAt,
                    started.PaperTitle,
                    minutes = dto.Minutes,
                    started.FeedbackMessage,
                    questionCount = sample.Count,
                    playerRoute = $"/reading/paper/{paperId}?attemptId={started.AttemptId}&mode=mini-test",
                });
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_attempt_rejected", ApiErrorResult.SafeMessage(ex, "The Reading attempt request was rejected.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        // ── Start an Error-Bank retest run ───────────────────────────────
        group.MapPost("/practice/error-bank/retest", async (
            ErrorBankRetestRequest dto,
            IReadingAttemptService svc, LearnerDbContext db,
            HttpContext http, CancellationToken ct) =>
        {
            var userId = http.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? throw new InvalidOperationException("auth required");

            var take = Math.Clamp(dto.Limit ?? 10, 1, 50);
            var query = db.ReadingErrorBankEntries.AsNoTracking()
                .Where(e => e.UserId == userId && !e.IsResolved);
            if (!string.IsNullOrWhiteSpace(dto.PartCode)
                && Enum.TryParse<ReadingPartCode>(dto.PartCode, ignoreCase: true, out var pc))
            {
                query = query.Where(e => e.PartCode == pc);
            }

            var entries = await query
                .OrderByDescending(e => e.LastSeenWrongAt)
                .Take(take)
                .Select(e => new { e.ReadingQuestionId, e.PaperId })
                .ToListAsync(ct);
            if (entries.Count == 0)
                return new ApiErrorResult(400, "error_bank_empty", "No open Error Bank entries to retest.");

            // Group by paper so the attempt's PaperId is well defined. The
            // first paper with the most missed questions wins.
            var topPaperId = entries
                .GroupBy(e => e.PaperId)
                .OrderByDescending(g => g.Count())
                .First()
                .Key;
            var inPaper = entries.Where(e => e.PaperId == topPaperId)
                .Select(e => e.ReadingQuestionId).ToList();
            // Allow ~30 seconds per question
            var minutes = Math.Clamp((int)Math.Ceiling(inPaper.Count * 0.5), 3, 30);

            var scope = new
            {
                kind = "error-bank",
                label = $"Retest {inPaper.Count} missed question(s)",
                minutes,
                questionIds = inPaper,
            };
            try
            {
                var started = await svc.StartInModeAsync(
                    userId, topPaperId, ReadingAttemptMode.ErrorBank,
                    JsonSerializer.Serialize(scope), ct);
                return Results.Ok(new
                {
                    mode = "ErrorBank",
                    started.AttemptId,
                    started.PaperTitle,
                    started.StartedAt,
                    started.DeadlineAt,
                    minutes,
                    started.FeedbackMessage,
                    questionCount = inPaper.Count,
                    playerRoute = $"/reading/paper/{topPaperId}?attemptId={started.AttemptId}&mode=error-bank",
                });
            }
            catch (ReadingAttemptException ex)
            {
                return new ApiErrorResult(400, ex.Code, ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_attempt_rejected", ApiErrorResult.SafeMessage(ex, "The Reading attempt request was rejected.")) { Exception = ex };
            }
        }).RequireRateLimiting("PerUserWrite");

        return app;
    }

    private sealed record MiniTestRequest(int Minutes);
    private sealed record ErrorBankRetestRequest(string? PartCode, int? Limit);

    private static List<string>? ParseScopeQuestionIdsForPlayer(string? scopeJson)
    {
        if (string.IsNullOrWhiteSpace(scopeJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(scopeJson);
            if (!doc.RootElement.TryGetProperty("questionIds", out var arr)
                || arr.ValueKind != JsonValueKind.Array)
                return null;
            var list = new List<string>();
            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String && el.GetString() is { Length: > 0 } s)
                    list.Add(s);
            }
            return list.Count > 0 ? list : null;
        }
        catch (JsonException) { return null; }
    }

    private static (DateTimeOffset PartADeadlineAt, DateTimeOffset PartBCDeadlineAt) ResolveAttemptDeadlines(
        ReadingAttempt attempt,
        ReadingResolvedPolicy policy,
        DateTimeOffset now)
    {
        if (attempt.Mode == ReadingAttemptMode.Exam)
        {
            var pausedSeconds = ReadingAttemptService.ResolveEffectivePartBCPausedSeconds(attempt, policy, now);
            return (
                ReadingAttemptService.ResolvePartADeadline(attempt, policy),
                ReadingAttemptService.ResolvePartBCDeadline(attempt, policy, pausedSeconds));
        }

        var answerDeadline = ResolvePracticeAnswerDeadline(attempt, policy);
        return (answerDeadline, answerDeadline);
    }

    private static DateTimeOffset ResolvePracticeAnswerDeadline(
        ReadingAttempt attempt,
        ReadingResolvedPolicy policy)
    {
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

    private static int? TryReadMinutesFromScope(string? scopeJson)
    {
        if (string.IsNullOrWhiteSpace(scopeJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(scopeJson);
            if (doc.RootElement.TryGetProperty("minutes", out var minutesElement)
                && minutesElement.ValueKind == JsonValueKind.Number
                && minutesElement.TryGetInt32(out var minutes)
                && minutes is > 0 and <= 240)
            {
                return minutes;
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    /// <summary>Turns an authored SkillTag ("writer_attitude") or a PascalCase
    /// ReadingQuestionType name ("SentenceCompletion") into a short, readable
    /// phrase ("Writer attitude questions") for the AI performance snapshot
    /// (Final Developer Brief item 8) — no invented copy, just the real tag.</summary>
    private static string HumanizeSkillTag(string raw)
    {
        var spaced = System.Text.RegularExpressions.Regex
            .Replace(raw.Replace('_', ' ').Replace('-', ' '), "(?<=[a-z])(?=[A-Z])", " ")
            .Trim();
        var lower = spaced.ToLowerInvariant();
        var phrase = lower.Length > 0 ? char.ToUpperInvariant(lower[0]) + lower[1..] : lower;
        return phrase.EndsWith("questions", StringComparison.OrdinalIgnoreCase) ? phrase : $"{phrase} questions";
    }

    private static object? SafeParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static async Task<IResult?> ValidateAnnotationMutationAsync(
        LearnerDbContext db,
        HttpContext http,
        IReadingPolicyService policyService,
        IContentEntitlementService entitlements,
        string userId,
        string paperId,
        ReadingPaperAnnotationMutationDto dto,
        CancellationToken ct)
    {
        if (!await CanAccessReadingPaperAsync(db, http, policyService, entitlements, userId, paperId, ct))
            return Results.NotFound();

        if (!Enum.TryParse<ReadingPaperAnnotationKind>(dto.Kind, ignoreCase: true, out _))
            return new ApiErrorResult(400, "reading_annotation_kind_invalid", "Annotation kind must be Text, Rectangle, or Freehand.");
        if (dto.PageNumber < 1 || dto.PageNumber > 10_000)
            return new ApiErrorResult(400, "reading_annotation_page_invalid", "Page number is outside the accepted range.");
        if (string.IsNullOrWhiteSpace(dto.ContentPaperAssetId)
            || !await IsReadingPdfAssetForPaperAsync(db, paperId, dto.ContentPaperAssetId, ct))
            return new ApiErrorResult(400, "reading_annotation_asset_invalid", "Asset does not belong to this Reading paper.");

        if (dto.GeometryJson.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return new ApiErrorResult(400, "reading_annotation_geometry_invalid", "Annotation geometry is required.");

        var raw = dto.GeometryJson.GetRawText();
        if (raw.Length > 8192)
            return new ApiErrorResult(400, "reading_annotation_payload_too_large", "Annotation geometry is too large.");
        if (!GeometryCoordinatesAreNormalised(dto.GeometryJson))
            return new ApiErrorResult(400, "reading_annotation_geometry_invalid", "Annotation coordinates must be normalized between 0 and 1.");
        return null;
    }

    private static async Task<bool> CanAccessReadingPaperAsync(
        LearnerDbContext db,
        HttpContext http,
        IReadingPolicyService policyService,
        IContentEntitlementService entitlements,
        string userId,
        string paperId,
        CancellationToken ct)
    {
        var globalPolicy = await policyService.GetGlobalAsync(ct);
        var paper = await db.ContentPapers.AsNoTracking()
            .Where(p => p.Id == paperId && p.SubtestCode == "reading")
            .WhereAttemptableOrOwnMockExam(db, userId, globalPolicy.AllowAttemptOnArchivedPaper, allowOwnMockExam: true)
            .FirstOrDefaultAsync(ct);
        if (paper is null || !await CanLearnerSeePaperAsync(db, http, userId, paper, ct))
            return false;

        await entitlements.RequireAccessAsync(userId, paper, ct);
        return true;
    }

    private static Task<bool> IsReadingPdfAssetForPaperAsync(
        LearnerDbContext db,
        string paperId,
        string assetId,
        CancellationToken ct) =>
        db.ContentPaperAssets.AsNoTracking().AnyAsync(a =>
            a.Id == assetId
            && a.PaperId == paperId
            && a.Role == PaperAssetRole.QuestionPaper
            && a.IsPrimary
            && (a.Part == "A" || a.Part == "B" || a.Part == "C"
                || a.Part == "B1" || a.Part == "B2" || a.Part == "B3"
                || a.Part == "B4" || a.Part == "B5" || a.Part == "B6"
                || a.Part == "C1" || a.Part == "C2"), ct);

    private static bool GeometryCoordinatesAreNormalised(JsonElement element)
    {
        var foundCoordinate = false;
        return Visit(element, ref foundCoordinate) && foundCoordinate;

        static bool Visit(JsonElement el, ref bool found)
        {
            switch (el.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in el.EnumerateObject())
                    {
                        var name = prop.Name.ToLowerInvariant();
                        if (name is "x" or "y" or "width" or "height" or "x1" or "y1" or "x2" or "y2")
                        {
                            if (prop.Value.ValueKind != JsonValueKind.Number
                                || !prop.Value.TryGetDouble(out var value)
                                || value < 0d
                                || value > 1d)
                            {
                                return false;
                            }
                            found = true;
                        }
                        else if (!Visit(prop.Value, ref found))
                        {
                            return false;
                        }
                    }
                    return true;
                case JsonValueKind.Array:
                    foreach (var item in el.EnumerateArray())
                    {
                        if (!Visit(item, ref found)) return false;
                    }
                    return true;
                case JsonValueKind.String:
                case JsonValueKind.Number:
                case JsonValueKind.True:
                case JsonValueKind.False:
                case JsonValueKind.Null:
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// The post-submit review. Every part of it (questions, answers, counts, source papers, saved highlights) is scoped to
    /// what the candidate submitted: Part A only, Part B only, Part C only, or the full exam. A part that was not part of the
    /// attempt is never read, counted or returned (owner brief 21 Oct 2026).
    /// </summary>
    private static async Task<IResult> BuildReviewAsync(
        LearnerDbContext db,
        string userId,
        string attemptId,
        CancellationToken ct)
    {
        var attempt = await db.ReadingAttempts.AsNoTracking()
            .Include(a => a.Answers)
            .FirstOrDefaultAsync(a => a.Id == attemptId && a.UserId == userId, ct);
        if (attempt is null) return Results.NotFound();
        if (attempt.Status != ReadingAttemptStatus.Submitted)
            return new ApiErrorResult(400, "reading_review_unavailable", "Review is available after the attempt is submitted.");

        var paper = await db.ContentPapers.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == attempt.PaperId, ct);
        if (paper is null) return Results.NotFound();

        var policy = ResolvePolicySnapshot(attempt.PolicySnapshotJson);
        var parts = await db.ReadingParts.AsNoTracking()
            .Where(p => p.PaperId == attempt.PaperId)
            .Include(p => p.Questions.OrderBy(q => q.DisplayOrder))
            .OrderBy(p => p.PartCode)
            .ToListAsync(ct);
        // Full revision pinning (owner decision R3, 10 Dec 2026): when the paper was republished after this attempt started, the
        // review shows the stored copy of the revision the attempt was answered and marked on (stems, options, keys, PDFs), never
        // the changed paper. A revision stored before that copy existed cannot be shown exactly: the current paper is shown and
        // the response says so (contentPinned=false), it is never presented as the original.
        var reviewPin = await ReadingRevisionPinning.ResolveAsync(db, attempt, ct);
        var pinnedParts = reviewPin is { Moved: true, Snapshot: { } reviewKeys }
            ? ReadingRevisionSnapshot.ToPinnedParts(reviewKeys, attempt.PaperId)
            : null;
        var pinnedView = reviewPin.Moved ? ReadingLearnerView.TryRead(reviewPin.Snapshot?.ViewJson) : null;
        if (pinnedParts is not null) parts = pinnedParts;
        var answers = attempt.Answers.ToDictionary(a => a.ReadingQuestionId);
        var scopeIds = ParseScopeQuestionIdsForPlayer(attempt.ScopeJson);
        var scopedQuestionIds = scopeIds is { Count: > 0 } ? scopeIds.ToHashSet(StringComparer.Ordinal) : null;
        var attemptScope = ReadingAttemptScope.FromJson(attempt.ScopeJson);
        var now = DateTimeOffset.UtcNow;
        var (partADeadline, partBCDeadline) = ResolveAttemptDeadlines(attempt, policy, now);
        var breakWindowActive = attempt.Mode == ReadingAttemptMode.Exam
            && !attempt.PartABreakUsed
            && now < partADeadline.AddSeconds(ReadingAttemptService.PartABreakMaxSeconds);

        // A question is in the submitted scope when the attempt listed it (or listed none) and, for a Part A/B/C attempt,
        // it belongs to that part. Everything below reads only in-scope questions.
        bool InScope(ReadingPart part, ReadingQuestion question)
            => (scopedQuestionIds is null || scopedQuestionIds.Contains(question.Id))
               && (!attemptScope.IsPartPractice
                   || attemptScope.PartCode is null
                   || string.Equals(part.PartCode.ToString(), attemptScope.PartCode, StringComparison.OrdinalIgnoreCase));

        var scoped = parts
            .SelectMany(part => part.Questions.Where(q => InScope(part, q)).Select(q => (Part: part, Question: q)))
            .OrderBy(x => x.Part.PartCode)
            .ThenBy(x => x.Question.DisplayOrder)
            .ToList();
        var partsInScope = scoped.Select(x => x.Part.PartCode.ToString()).Distinct().ToList();

        // Wave 1 — post-submit disclosure gating. HARD GUARD: correct answers are only ever exposed when the attempt
        // is Submitted (the endpoint already 400s above otherwise). Owner directive (2026-07-05): once Submitted, the
        // review always shows the correct answer beside the learner's own, for every mode.
        var isSubmitted = attempt.Status == ReadingAttemptStatus.Submitted;
        var showCorrectAnswer = isSubmitted;
        var showExplanations = isSubmitted;

        // The stored, validated "Source Evidence & Reasoning" (never generated here: a candidate view calls no model).
        var reasoning = await ReadingReasoningReader.LoadCurrentAsync(
            db, scoped.Select(x => (x.Question, x.Part.PartCode.ToString())), ct, pinned: pinnedParts is not null);

        var items = scoped
            .Select(x =>
            {
                var q = x.Question;
                var partCode = x.Part.PartCode.ToString();
                answers.TryGetValue(q.Id, out var answer);
                var isInvalid = ReadingGradingService.IsIntegrityReviewReason(answer?.MissReason);
                var isCorrect = answer?.IsCorrect == true;
                var answered = answer is not null && ReadingReviewProjection.IsAnswered(answer.UserAnswerJson);
                reasoning.TryGetValue(q.Id, out var stored);
                return new ReadingReviewItem
                {
                    QuestionId = q.Id,
                    PassageId = q.ReadingTextId,
                    PartCode = partCode,
                    DisplayOrder = q.DisplayOrder,
                    QuestionNumber = ReadingQuestionOptions.PublicNumber(partCode, q.DisplayOrder),
                    QuestionType = q.QuestionType.ToString(),
                    Stem = q.Stem,
                    SkillTag = q.SkillTag,
                    UserAnswer = answered ? SafeParseJson(answer!.UserAnswerJson) : null,
                    Status = ReadingReviewProjection.StatusOf(isCorrect, isInvalid, answered),
                    IsCorrect = isCorrect,
                    IsInvalid = isInvalid,
                    PointsEarned = answer?.PointsEarned ?? 0,
                    MaxPoints = q.Points,
                    Options = ReadingQuestionOptions.Parse(q.OptionsJson),
                    CorrectAnswer = showCorrectAnswer ? DecodeCorrectAnswer(q.CorrectAnswerJson) : null,
                    Reasoning = showExplanations ? stored : null,
                    ReasoningStatus = stored is null ? "pending" : "ready",
                    SelectedDistractorCategory = answer?.SelectedDistractorCategory?.ToString(),
                    MissReason = answer?.MissReason,
                    Confidence = answer?.Confidence?.ToString(),
                    ElapsedMs = answer?.ElapsedMs,
                    TotalElapsedMs = answer?.TotalElapsedMs,
                };
            })
            .ToList();

        // F-070 — confidence-vs-accuracy. Only answers the learner actually rated are counted; an unrated answer is
        // excluded, never assumed "unsure". "Confident but wrong" is the calibration signal that matters.
        var rated = items.Where(i => i.Confidence is not null).ToList();
        var confidentLevels = new[] { nameof(ReadingConfidence.FairlySure), nameof(ReadingConfidence.Certain) };
        var confidenceSummary = new
        {
            ratedCount = rated.Count,
            unratedCount = items.Count - rated.Count,
            confidentCorrect = rated.Count(i => confidentLevels.Contains(i.Confidence!) && i.IsCorrect),
            confidentWrong = rated.Count(i => confidentLevels.Contains(i.Confidence!) && i.Status == ReadingReviewProjection.Incorrect),
            unsureCorrect = rated.Count(i => !confidentLevels.Contains(i.Confidence!) && i.IsCorrect),
            unsureWrong = rated.Count(i => !confidentLevels.Contains(i.Confidence!) && i.Status == ReadingReviewProjection.Incorrect),
            byLevel = Enum.GetValues<ReadingConfidence>().Select(level => new
            {
                level = level.ToString(),
                answered = rated.Count(i => i.Confidence == level.ToString()),
                correct = rated.Count(i => i.Confidence == level.ToString() && i.IsCorrect),
            }).ToList(),
            note = "Rated answers only; unrated answers are excluded rather than assumed. "
                + "Confident-but-wrong answers are the ones to review first.",
        };

        // Marks lost on answers that were given. An unanswered question is not an error pattern and is never listed here.
        var clusters = items
            .Where(i => i.Status == ReadingReviewProjection.Incorrect)
            .GroupBy(i => string.IsNullOrWhiteSpace(i.SkillTag) ? i.QuestionType : i.SkillTag)
            .Select(g => new
            {
                label = g.Key,
                incorrectCount = g.Count(),
                questionIds = g.Select(i => i.QuestionId).ToList(),
                questions = g.Select(i => new
                {
                    i.PartCode,
                    i.DisplayOrder,
                    label = $"Part {i.PartCode} Q{i.QuestionNumber}",
                }).ToList(),
            })
            .OrderByDescending(x => x.incorrectCount)
            .ThenBy(x => x.label)
            .ToList();

        var partBreakdown = parts
            .Where(part => items.Any(i => i.PartCode == part.PartCode.ToString()))
            .Select(part =>
            {
                var partCode = part.PartCode.ToString();
                var partItems = items.Where(i => i.PartCode == partCode).ToList();
                var scoredItems = partItems.Where(i => !i.IsInvalid).ToList();
                return new
                {
                    partCode,
                    rawScore = partItems.Sum(i => i.PointsEarned),
                    maxRawScore = partItems.Sum(i => i.MaxPoints),
                    questionCount = partItems.Count,
                    correctCount = partItems.Count(i => i.Status == ReadingReviewProjection.Correct),
                    incorrectCount = partItems.Count(i => i.Status == ReadingReviewProjection.Incorrect),
                    invalidCount = partItems.Count(i => i.Status == ReadingReviewProjection.Invalid),
                    unansweredCount = partItems.Count(i => i.Status == ReadingReviewProjection.Unanswered),
                    accuracyPercent = scoredItems.Count > 0
                        ? Math.Round(100.0 * scoredItems.Count(i => i.IsCorrect) / scoredItems.Count, 1)
                        : 0.0,
                };
            })
            .ToList();

        var recordedPartTimes = partBreakdown
            .Select(part =>
            {
                var totalElapsedMs = items
                    .Where(item => item.PartCode == part.partCode)
                    .Select(item => item.TotalElapsedMs ?? item.ElapsedMs)
                    .Where(value => value is > 0)
                    .Select(value => value!.Value)
                    .Sum(value => (long)value);
                return new
                {
                    partCode = part.partCode,
                    totalElapsedMs = totalElapsedMs > int.MaxValue
                        ? int.MaxValue
                        : totalElapsedMs > 0 ? (int?)totalElapsedMs : null,
                };
            })
            .ToList();
        var summedPartTime = recordedPartTimes
            .Select(part => part.totalElapsedMs)
            .Where(value => value is > 0)
            .Select(value => value!.Value)
            .Sum(value => (long)value);
        var recordedTotalElapsedMs = summedPartTime > int.MaxValue
            ? int.MaxValue
            : summedPartTime > 0 ? (int?)summedPartTime : null;

        var hasApprovedConversion = HasApprovedScoreConversion(attempt);
        var gradeLetter = hasApprovedConversion
            ? attempt.ScoreConversionGrade ?? "—"
            : "—";

        // One summary for the submitted scope: the only place the totals are computed.
        var summary = new
        {
            questionCount = items.Count,
            rawScore = items.Sum(i => i.PointsEarned),
            maxRawScore = items.Sum(i => i.MaxPoints),
            correctCount = items.Count(i => i.Status == ReadingReviewProjection.Correct),
            incorrectCount = items.Count(i => i.Status == ReadingReviewProjection.Incorrect),
            unansweredCount = items.Count(i => i.Status == ReadingReviewProjection.Unanswered),
            invalidCount = items.Count(i => i.Status == ReadingReviewProjection.Invalid),
        };

        var paperQuestionCount = parts.Sum(p => p.Questions.Count);
        var isFullPaper = partsInScope.Count == parts.Count && parts.Count > 0 && items.Count == paperQuestionCount;
        string scopeMode;
        string scopeLabel;
        if (isFullPaper)
        {
            scopeMode = "FULL";
            scopeLabel = "Full Reading Exam";
        }
        else if (partsInScope.Count == 1)
        {
            var only = partsInScope[0];
            var wholePart = items.Count == parts.First(p => p.PartCode.ToString() == only).Questions.Count;
            scopeMode = $"{only}_ONLY";
            scopeLabel = wholePart ? $"Part {only} only" : $"Part {only} · selected questions";
        }
        else
        {
            scopeMode = "CUSTOM";
            scopeLabel = "Selected questions";
        }

        // The question papers and the learner's saved highlights of the submitted parts only. Read at the data layer, so a
        // part that was not attempted is never returned (not merely hidden by the page).
        List<QuestionPaperAssetDto> paperAssets;
        if (pinnedView is { } storedView && pinnedParts is not null)
        {
            var storedAssets = JsonSerializer.Deserialize<List<ReadingLearnerAssetView>>(
                storedView.QuestionPaperAssets.GetRawText(), new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
            paperAssets = storedAssets
                .Where(a => a.Part is not null && (a.Part == "A" || a.Part == "B" || a.Part == "C") && partsInScope.Contains(a.Part))
                .Select(a => new QuestionPaperAssetDto(a.Id, a.Part, a.Title, a.DownloadPath))
                .ToList();
        }
        else
        {
            var paperAssetRows = await db.ContentPaperAssets.AsNoTracking()
                .Where(a => a.PaperId == attempt.PaperId
                    && a.Role == PaperAssetRole.QuestionPaper
                    && a.IsPrimary
                    && (a.Part == "A" || a.Part == "B" || a.Part == "C")
                    && a.MediaAsset != null
                    && a.MediaAsset.Status == MediaAssetStatus.Ready)
                .Include(a => a.MediaAsset)
                .OrderBy(a => a.DisplayOrder)
                .ThenBy(a => a.Part)
                .ToListAsync(ct);
            paperAssets = paperAssetRows
                .Where(a => a.Part is not null && partsInScope.Contains(a.Part))
                .Select(a => new QuestionPaperAssetDto(
                    a.Id,
                    a.Part,
                    a.Title ?? a.MediaAsset!.OriginalFilename,
                    $"/v1/media/{a.MediaAssetId}/content"))
                .ToList();
        }
        var paperAssetIds = paperAssets.Select(a => a.Id).ToList();
        var annotationRows = paperAssetIds.Count == 0
            ? new List<ReadingPaperAnnotation>()
            : await db.ReadingPaperAnnotations.AsNoTracking()
                .Where(a => a.UserId == userId && a.PaperId == attempt.PaperId && paperAssetIds.Contains(a.ContentPaperAssetId))
                .OrderBy(a => a.ContentPaperAssetId)
                .ThenBy(a => a.PageNumber)
                .ThenBy(a => a.CreatedAt)
                .Take(2000)
                .ToListAsync(ct);
        var annotations = annotationRows
            .Select(a => new ReadingPaperAnnotationDto(
                a.Id,
                a.PaperId,
                a.ContentPaperAssetId,
                a.PageNumber,
                a.Kind.ToString(),
                SafeParseJson(a.GeometryJson),
                a.CreatedAt,
                a.UpdatedAt))
            .ToList();

        // Wave 2 — tutor feedback is read-only here and always safe to surface once an attempt is submitted (no answer
        // keys leak via free-text notes; authors are responsible for content).
        var feedback = await db.ReadingAttemptFeedbacks.AsNoTracking()
            .Where(f => f.ReadingAttemptId == attempt.Id)
            .OrderBy(f => f.CreatedAt)
            .Select(f => new
            {
                f.Id,
                scope = f.Scope,
                f.TargetRef,
                f.FeedbackText,
                f.CreatedAt,
                f.UpdatedAt,
            })
            .ToListAsync(ct);

        return Results.Ok(new
        {
            // Full revision pinning (owner decision R3): was the paper republished after this attempt started, and is the review
            // below the exact stored copy of the revision the attempt was answered on?
            revisionMoved = reviewPin.Moved,
            contentPinned = pinnedParts is not null,
            // Set when that stored copy is a later capture of the paper's rows, not proven to be what was served.
            contentCapturedOn = pinnedParts is not null && reviewPin.Snapshot is { CaptureBasis: not null } capture
                ? capture.CapturedAt
                : (DateTimeOffset?)null,
            attempt = new
            {
                attempt.Id,
                attempt.PaperId,
                status = attempt.Status.ToString(),
                mode = attempt.Mode.ToString(),
                scopeQuestionIds = scopeIds,
                attempt.StartedAt,
                attempt.SubmittedAt,
                attempt.RawScore,
                attempt.MaxRawScore,
                requiresAdminReview = attempt.RequiresAdminReview,
                adminReviewReason = attempt.RequiresAdminReview ? attempt.AdminReviewReason : null,
                scaledScore = hasApprovedConversion ? attempt.ScaledScore : null,
                gradeLetter,
                passed = hasApprovedConversion ? attempt.ScoreConversionPassed : null,
                scoreConversionTableVersionKey = hasApprovedConversion ? attempt.ScoreConversionTableVersionKey : null,
                scoreConversionErrorCode = hasApprovedConversion
                    ? null
                    : attempt.RequiresAdminReview
                        ? attempt.Answers.Any(a => a.MissReason == ReadingGradingService.MultipleSelectionReviewReason)
                            ? ReadingGradingService.MultipleSelectionReviewReason
                            : ReadingGradingService.QuestionIntegrityReviewReason
                        : "score_conversion_unavailable",
                partADeadlineAt = partADeadline,
                partBCDeadlineAt = partBCDeadline,
                partABreakAvailable = attempt.Mode == ReadingAttemptMode.Exam,
                partABreakResumed = attempt.Mode != ReadingAttemptMode.Exam || attempt.PartABreakUsed,
                partBCTimerPausedAt = breakWindowActive
                    ? partADeadline
                    : (DateTimeOffset?)null,
                partBCPausedSeconds = ReadingAttemptService.ResolveEffectivePartBCPausedSeconds(attempt, policy, now),
                partABreakMaxSeconds = attempt.Mode == ReadingAttemptMode.Exam
                    ? ReadingAttemptService.PartABreakMaxSeconds
                    : 0,
            },
            paper = new { paper.Id, paper.Title, paper.Slug, paper.SubtestCode },
            scope = new
            {
                mode = scopeMode,
                parts = partsInScope,
                label = scopeLabel,
                questionCount = items.Count,
                isFullPaper,
            },
            summary,
            policy = new
            {
                ShowCorrectAnswerOnReview = showCorrectAnswer,
                ShowExplanationsAfterSubmit = showExplanations,
                policy.ShowExplanationsOnlyIfWrong,
                redactionReason = showCorrectAnswer || showExplanations
                    ? "Answer keys / explanations are disclosed per the resolved post-submit review policy."
                    : "Learner Reading review payloads do not serialize answer keys or explanations.",
            },
            paperAssets,
            annotations,
            items,
            confidenceSummary,
            clusters,
            partBreakdown,
            timeUsed = recordedTotalElapsedMs is null
                ? null
                : new
                {
                    totalElapsedMs = recordedTotalElapsedMs,
                    byPart = recordedPartTimes,
                },
            feedback,
        });
    }

    /// <summary>
    /// Wave 1 — decode a stored <c>CorrectAnswerJson</c> value into a flat
    /// display string for post-submit review. A JSON string yields its raw
    /// value; a JSON array is joined with commas; anything else falls back to
    /// the raw JSON text. Callers MUST policy-gate disclosure before invoking
    /// this — it performs no gating of its own.
    /// </summary>
    private static string? DecodeCorrectAnswer(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind switch
            {
                JsonValueKind.String => doc.RootElement.GetString(),
                JsonValueKind.Array => string.Join(", ", doc.RootElement.EnumerateArray()
                    .Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : e.GetRawText())),
                _ => doc.RootElement.GetRawText(),
            };
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static async Task<int> CountQuestionsForPaperAsync(
        LearnerDbContext db,
        string paperId,
        CancellationToken ct)
    {
        var partIds = await db.ReadingParts.AsNoTracking()
            .Where(p => p.PaperId == paperId)
            .Select(p => p.Id)
            .ToListAsync(ct);
        return await db.ReadingQuestions.AsNoTracking()
            .CountAsync(q => partIds.Contains(q.ReadingPartId), ct);
    }

    /// <summary>
    /// Owner P0 13 Dec 2026. The stored revision copy of a paper is frozen so an
    /// attempt keeps the questions it started on, but a copy written before the
    /// paper's question-paper PDFs were attached carries no usable document, and
    /// the player then renders an empty pane without ever requesting a file. The
    /// player matches documents on the bare part code (A, B, C), so an entry only
    /// counts when it has that code and a non-empty download path.
    ///
    /// Returns the stored array untouched when it serves every part, the live
    /// document list when it serves none, and a merge when it serves some. The
    /// parts the stored copy does serve are returned exactly as stored.
    /// </summary>
    private static object StoredOrLiveDocuments(
        JsonElement stored,
        IReadOnlyList<ReadingLearnerAssetView> live)
    {
        static string? UsablePartCode(JsonElement asset)
        {
            if (asset.ValueKind != JsonValueKind.Object) return null;
            if (!asset.TryGetProperty("part", out var part) || part.ValueKind != JsonValueKind.String) return null;
            if (!asset.TryGetProperty("downloadPath", out var path) || path.ValueKind != JsonValueKind.String) return null;
            var partCode = part.GetString();
            var downloadPath = path.GetString();
            if (string.IsNullOrWhiteSpace(downloadPath)) return null;
            // The player matches the part tab on the exact bare code ("A"), so a
            // stored entry only counts when it matches the same way. Anything else
            // (lowercase, "Part A", "A1") would leave the pane blank in the player.
            return partCode is "A" or "B" or "C" ? partCode : null;
        }

        var kept = new List<JsonElement>();
        var served = new HashSet<string>(StringComparer.Ordinal);
        if (stored.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in stored.EnumerateArray())
            {
                var partCode = UsablePartCode(asset);
                if (partCode is null) continue;
                kept.Add(asset);
                served.Add(partCode);
            }
        }

        var missing = live
            .Where(asset => !string.IsNullOrWhiteSpace(asset.Part) && !served.Contains(asset.Part!))
            .ToList();

        if (kept.Count == 0) return live;
        if (missing.Count == 0) return stored;
        return kept.Cast<object>().Concat(missing).ToList();
    }

    private static ReadingResolvedPolicy ResolvePolicySnapshot(string json)
    {
        try
        {
            var policy = JsonSerializer.Deserialize<ReadingResolvedPolicy>(json);
            if (policy is not null
                && !string.IsNullOrWhiteSpace(policy.PartATimerStrictness)
                && !string.IsNullOrWhiteSpace(policy.ShortAnswerNormalisation)
                && !string.IsNullOrWhiteSpace(policy.UnknownTypeFallbackPolicy))
            {
                return policy;
            }
        }
        catch (JsonException)
        {
            // Fall back to the safest learner-visible defaults below.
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

    /// <summary>A bare 404 reached the learner as "HTTP 404"; this says it in words.</summary>
    private static ApiException PaperUnavailable()
        => ApiException.NotFound("reading_paper_not_found", "This Reading paper is not available.");

    private static async Task<bool> CanLearnerSeePaperAsync(
        LearnerDbContext db,
        HttpContext http,
        string userId,
        ContentPaper paper,
        CancellationToken ct)
    {
        if (paper.AppliesToAllProfessions)
        {
            return true;
        }

        var profession = http.User.FindFirstValue("prof") ?? http.User.FindFirstValue("profession");
        if (string.IsNullOrWhiteSpace(profession))
        {
            profession = await db.Users
                .AsNoTracking()
                .Where(user => user.Id == userId)
                .Select(user => user.ActiveProfessionId)
                .SingleOrDefaultAsync(ct);
        }

        return !string.IsNullOrWhiteSpace(profession)
            && string.Equals(paper.ProfessionId, profession, StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasApprovedScoreConversion(ReadingAttempt attempt)
        => !attempt.RequiresAdminReview
            && attempt.MaxRawScore == ReadingStructureService.CanonicalMaxRawScore
            && attempt.ScaledScore.HasValue
            && !string.IsNullOrWhiteSpace(attempt.ScoreConversionTableVersionKey)
            && attempt.ScoreConversionPassed.HasValue;

    private sealed record QuestionPaperAssetDto(
        string Id,
        string? Part,
        string Title,
        string DownloadPath);

    private sealed record ReadingPaperAnnotationDto(
        string Id,
        string PaperId,
        string ContentPaperAssetId,
        int PageNumber,
        string Kind,
        object? Geometry,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt);

    private sealed record ReadingPaperAnnotationMutationDto(
        string ContentPaperAssetId,
        int PageNumber,
        string Kind,
        JsonElement GeometryJson);

    private sealed class ReadingReviewItem
    {
        public string QuestionId { get; init; } = default!;
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? PassageId { get; init; }
        public string PartCode { get; init; } = default!;
        public int DisplayOrder { get; init; }
        /// <summary>The number printed on the candidate's paper (Part C runs 7-22).</summary>
        public int QuestionNumber { get; init; }
        public string QuestionType { get; init; } = default!;
        public string Stem { get; init; } = default!;
        public string? SkillTag { get; init; }
        public object? UserAnswer { get; init; }
        /// <summary>correct | incorrect | unanswered | invalid. Unanswered is never counted or shown as incorrect.</summary>
        public string Status { get; init; } = default!;
        public bool IsCorrect { get; init; }
        public bool IsInvalid { get; init; }
        public int PointsEarned { get; init; }
        public int MaxPoints { get; init; }
        public IReadOnlyList<ReadingOptionView> Options { get; init; } = Array.Empty<ReadingOptionView>();
        // Wave 1 — the approved key is policy-gated AND only ever populated when the attempt is Submitted (enforced at the
        // projection site). JsonIgnore(WhenWritingNull) keeps the property COMPLETELY ABSENT from the JSON (not just null)
        // when disclosure is forbidden — the drill-review test asserts DoesNotContain("\"correctAnswer\"", ...).
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? CorrectAnswer { get; init; }
        /// <summary>
        /// The stored, validated "Source Evidence &amp; Reasoning" for this question as it is now, or absent while it is still
        /// being prepared or is held for review. The legacy explanation / evidence strings are no longer sent: they were
        /// key-only placeholders ("Printed key ... = B") and are only inputs to the authoring-time pipeline.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public ReadingReasoningView? Reasoning { get; init; }
        /// <summary>ready | pending</summary>
        public string ReasoningStatus { get; init; } = "pending";
        public string? SelectedDistractorCategory { get; init; }
        public string? MissReason { get; init; }
        // F-070 — the learner's own confidence for this answer (Guessed / Unsure / FairlySure / Certain), absent when they
        // did not rate it. Absence is meaningful: it is excluded from the calibration summary rather than counted as "unsure".
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public string? Confidence { get; init; }
        public int? ElapsedMs { get; init; }
        public int? TotalElapsedMs { get; init; }
    }

}

/// <summary>
/// Reading autosave payload. <see cref="ElapsedMs"/> is the per-save
/// milliseconds the learner spent on this question between focus and save.
/// Server caps the value at 14_400_000 (4 h) and ignores non-positive
/// values. Pass <c>null</c> for legacy clients that don't capture timing.
///
/// <para>
/// <see cref="Confidence"/> (F-070) is the learner's optional self-rating for
/// this question, as its stored integer: <c>0</c> = guessed, <c>1</c> =
/// unsure, <c>2</c> = fairly sure, <c>3</c> = certain. Omit it — or send
/// <c>null</c> — to leave any previously stored rating untouched. It is never
/// defaulted: <c>null</c> means "not rated" and analysis counts only rows that
/// carry a real rating, so an assumed value can never be reported back to the
/// learner as their own answer. An out-of-range integer is rejected with
/// <c>reading_confidence_invalid</c>.
/// </para>
/// </summary>
public sealed record AnswerSaveDto(string UserAnswerJson, int? ElapsedMs = null, int? Confidence = null);

/// <summary>R08 rule-out annotations payload — opaque JSON capped at 64 KB
/// (see <see cref="OetLearner.Api.Services.Reading.ReadingAttemptService.MaxAnnotationsBytes"/>).
/// Null / blank clears the learner's saved marks for the attempt.</summary>
public sealed record SaveReadingAnnotationsDto(string? AnnotationsJson);
