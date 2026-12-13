using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Services.Reading;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Wave 2 — privileged Reading tutor endpoints (manual override,
/// accepted-answer recalculation, non-redacted attempt review, attempt
/// feedback CRUD, and the assignment workflow). The same surface is exposed
/// under the admin route group (gated by dedicated candidate-results permissions) and the
/// expert route group (gated by the existing <c>ExpertOnly</c> policy that
/// tutors already use), plus a learner-facing read of active assignments.
///
/// MISSION CRITICAL: scores are converted via <c>OetScoring</c> inside
/// <see cref="ReadingTutorService"/>; this layer only validates input and
/// shapes responses. Every mutation writes an <c>AuditEvent</c>.
/// </summary>
public static class ReadingTutorAdminEndpoints
{
    /// <summary>The revision export is serialised in snake_case: the envelope the offline comparator reads
    /// (<c>export_context</c>, <c>questions</c>, <c>paper_revisions</c>).</summary>
    private static readonly JsonSerializerOptions RevisionExportJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public static IEndpointRouteBuilder MapReadingTutorAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin/reading")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");
        MapShared(admin, isAdmin: true);

        var expert = app.MapGroup("/v1/expert/reading")
            .RequireAuthorization("ExpertOnly")
            .RequireRateLimiting("PerUser");
        MapShared(expert, isAdmin: false);

        // Learner-facing: read-only list of the caller's active assignments.
        app.MapGet("/v1/reading/assignments", async (
            HttpContext http, IReadingTutorService svc, CancellationToken ct) =>
        {
            var userId = CurrentUserId(http);
            return Results.Ok(await svc.ListActiveAssignmentsForLearnerAsync(userId, ct));
        })
        .RequireAuthorization("LearnerOnly")
        .RequireRateLimiting("PerUser");

        return app;
    }

    private static void MapShared(RouteGroupBuilder group, bool isAdmin)
    {
        // ── Manual override ──────────────────────────────────────────────
        Write(group.MapPost("/attempts/{attemptId}/override", async (
            string attemptId,
            ReadingScoreOverrideRequest body,
            HttpContext http,
            IReadingTutorService svc,
            CancellationToken ct) =>
        {
            if (body is null || string.IsNullOrWhiteSpace(body.Reason))
                return new ApiErrorResult(400, "reading_override_reason_required", "reason is required.");
            if (!body.RawScore.HasValue && !body.ScaledScore.HasValue)
                return new ApiErrorResult(400, "reading_override_score_required", "rawScore or scaledScore is required.");

            if (!isAdmin && !await svc.CanExpertAccessAttemptAsync(attemptId, CurrentUserId(http), ct))
                return Results.NotFound();

            var review = await svc.ApplyScoreOverrideAsync(attemptId, body, CurrentUserId(http), ct);
            return review is null ? Results.NotFound() : Results.Ok(review);
        }), isAdmin);

        Write(group.MapDelete("/attempts/{attemptId}/override", async (
            string attemptId, HttpContext http, IReadingTutorService svc, CancellationToken ct) =>
        {
            if (!isAdmin && !await svc.CanExpertAccessAttemptAsync(attemptId, CurrentUserId(http), ct))
                return Results.NotFound();

            var review = await svc.ClearScoreOverrideAsync(attemptId, CurrentUserId(http), ct);
            return review is null ? Results.NotFound() : Results.Ok(review);
        }), isAdmin);

        // ── Accepted-answer recalculation ────────────────────────────────
        Write(group.MapPost("/papers/{paperId}/recalc", async (
            string paperId,
            ReadingRecalcRequest body,
            HttpContext http,
            IReadingTutorService svc,
            CancellationToken ct) =>
        {
            try
            {
                if (!isAdmin)
                {
                    if (!string.Equals(body.Scope, "thisAttempt", StringComparison.OrdinalIgnoreCase)
                        || string.IsNullOrWhiteSpace(body.AttemptId))
                    {
                        return new ApiErrorResult(400, "reading_recalc_scope_invalid", "Expert recalculation requires scope 'thisAttempt' and attemptId.");
                    }

                    if (!await svc.CanExpertAccessAttemptAsync(body.AttemptId, CurrentUserId(http), ct))
                        return Results.NotFound();
                }

                var result = await svc.RecalcAsync(paperId, body, CurrentUserId(http), ct);
                return Results.Ok(result);
            }
            catch (InvalidOperationException ex)
            {
                return new ApiErrorResult(400, "reading_recalc_rejected", ApiErrorResult.SafeMessage(ex, "The recalculation request was rejected.")) { Exception = ex };
            }
        }), isAdmin);

        // ── Privileged (non-redacted) attempt review ─────────────────────
        Read(group.MapGet("/attempts/{attemptId}", async (
            string attemptId, HttpContext http, IReadingTutorService svc, CancellationToken ct) =>
        {
            if (!isAdmin && !await svc.CanExpertAccessAttemptAsync(attemptId, CurrentUserId(http), ct))
                return Results.NotFound();

            var review = await svc.GetPrivilegedReviewAsync(attemptId, ct);
            return review is null ? Results.NotFound() : Results.Ok(review);
        }), isAdmin);

        // ── Feedback CRUD ────────────────────────────────────────────────
        Read(group.MapGet("/attempts/{attemptId}/feedback", async (
            string attemptId, HttpContext http, IReadingTutorService svc, CancellationToken ct) =>
        {
            if (!isAdmin && !await svc.CanExpertAccessAttemptAsync(attemptId, CurrentUserId(http), ct))
                return Results.NotFound();

            return Results.Ok(await svc.ListFeedbackAsync(attemptId, ct));
        }), isAdmin);

        Write(group.MapPost("/attempts/{attemptId}/feedback", async (
            string attemptId,
            ReadingFeedbackRequest body,
            HttpContext http,
            IReadingTutorService svc,
            CancellationToken ct) =>
        {
            if (body is null || string.IsNullOrWhiteSpace(body.FeedbackText))
                return new ApiErrorResult(400, "reading_feedback_text_required", "feedbackText is required.");
            if (!ReadingFeedbackScopeExtensions.IsValidScope(body.Scope))
                return new ApiErrorResult(400, "reading_feedback_scope_invalid", "scope must be one of: test, section, question, skill.");

            if (!isAdmin && !await svc.CanExpertAccessAttemptAsync(attemptId, CurrentUserId(http), ct))
                return Results.NotFound();

            var created = await svc.CreateFeedbackAsync(attemptId, body, CurrentUserId(http), ct);
            return created is null ? Results.NotFound() : Results.Ok(created);
        }), isAdmin);

        Write(group.MapPut("/attempts/{attemptId}/feedback/{feedbackId}", async (
            string attemptId,
            string feedbackId,
            ReadingFeedbackRequest body,
            HttpContext http,
            IReadingTutorService svc,
            CancellationToken ct) =>
        {
            if (body is null || string.IsNullOrWhiteSpace(body.FeedbackText))
                return new ApiErrorResult(400, "reading_feedback_text_required", "feedbackText is required.");
            if (!ReadingFeedbackScopeExtensions.IsValidScope(body.Scope))
                return new ApiErrorResult(400, "reading_feedback_scope_invalid", "scope must be one of: test, section, question, skill.");

            if (!isAdmin && !await svc.CanExpertAccessAttemptAsync(attemptId, CurrentUserId(http), ct))
                return Results.NotFound();

            var updated = await svc.UpdateFeedbackAsync(attemptId, feedbackId, body, CurrentUserId(http), ct);
            return updated is null ? Results.NotFound() : Results.Ok(updated);
        }), isAdmin);

        Write(group.MapDelete("/attempts/{attemptId}/feedback/{feedbackId}", async (
            string attemptId, string feedbackId, HttpContext http, IReadingTutorService svc, CancellationToken ct) =>
        {
            if (!isAdmin && !await svc.CanExpertAccessAttemptAsync(attemptId, CurrentUserId(http), ct))
                return Results.NotFound();

            var removed = await svc.DeleteFeedbackAsync(attemptId, feedbackId, CurrentUserId(http), ct);
            return removed ? Results.NoContent() : Results.NotFound();
        }), isAdmin);

        // ── Assignment workflow ──────────────────────────────────────────
        if (isAdmin)
        {
            // ── Revision hold (incident 8 Dec 2026) ──────────────────────
            // An attempt whose paper was republished after it started and that has no stored answer-key snapshot is held
            // (no mark, answers / time / credits untouched). GET shows the revision ids and a one-to-one mapping of every
            // answered question to the current paper; POST releases it against a reviewed key for EVERY answered question.
            Read(group.MapGet("/attempts/{attemptId}/revision-hold", async (
                string attemptId, IReadingGradingService grading, CancellationToken ct) =>
            {
                var view = await grading.GetRevisionHoldAsync(attemptId, ct);
                return view is null ? Results.NotFound() : Results.Ok(view);
            }), isAdmin);

            Write(group.MapPost("/attempts/{attemptId}/revision-hold/release", async (
                string attemptId,
                ReadingRevisionHoldReleaseRequest body,
                HttpContext http,
                IReadingGradingService grading,
                IReadingAttemptService attempts,
                OetLearner.Api.Data.LearnerDbContext db,
                OetLearner.Api.Services.NotificationService notifications,
                CancellationToken ct) =>
            {
                if (body is null || string.IsNullOrWhiteSpace(body.Reason))
                    return new ApiErrorResult(400, "reading_revision_release_reason_required", "reason is required.");

                try
                {
                    var graded = await grading.ReleaseRevisionHoldAsync(attemptId, body, CurrentUserId(http), ct);

                    // Owner decision R8 (10 Dec 2026): the effects a normal submit has (assignment, achievement, Error DNA) and a
                    // one-time "your result is ready" notice. The notice is keyed by the attempt, so a release repeated after a
                    // timeout never tells the candidate twice; a failure here never undoes the release.
                    await attempts.ApplyReleaseFollowUpsAsync(attemptId, graded, ct);
                    try
                    {
                        var owner = await db.ReadingAttempts.AsNoTracking()
                            .Where(a => a.Id == attemptId)
                            .Select(a => new { a.UserId, a.PaperId })
                            .FirstOrDefaultAsync(ct);
                        if (owner is not null)
                        {
                            await notifications.CreateForLearnerAsync(
                                OetLearner.Api.Domain.NotificationEventKey.LearnerReadingResultReleased,
                                owner.UserId,
                                "reading_attempt",
                                attemptId,
                                "released",
                                new Dictionary<string, object?> { ["attemptId"] = attemptId, ["paperId"] = owner.PaperId },
                                ct);
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // The result is saved and visible; a missed notice is not worth failing the release.
                        _ = ex;
                    }

                    return Results.Ok(new
                    {
                        attemptId,
                        rawScore = graded.RawScore,
                        maxRawScore = graded.MaxRawScore,
                        scaledScore = graded.ScaledScore,
                        grade = graded.GradeLetter,
                        correctCount = graded.CorrectCount,
                        incorrectCount = graded.IncorrectCount,
                        unansweredCount = graded.UnansweredCount,
                        invalidCount = graded.InvalidCount,
                        scoreConversionErrorCode = graded.ScoreConversionErrorCode,
                    });
                }
                catch (ReadingRevisionHoldException ex)
                {
                    return new ApiErrorResult(ex.Status, ex.Code, ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    return new ApiErrorResult(400, "reading_revision_release_rejected", ApiErrorResult.SafeMessage(ex, "The release was rejected.")) { Exception = ex };
                }
            }), isAdmin);

            // ── Read-only revision / answer-data export (pre-release gate G3, 9 Dec 2026) ─────────────────────
            // The exact question ids, published revision ids, visibility and stored answer data (key + ordered variants) of
            // Reading papers, with per-revision attempt COUNTS and the stored answer-key snapshots. No learner data. Writes
            // one audit row; changes nothing. ?paperIds=a,b,c (omitted = every Reading paper).
            // ?format=comparator (default) | rpa_v2 (the input of the package's stage_guarded_plan.py). The POST form takes
            // { paperIds, questionIds, format } so a long id list (the 807 package questions) fits; it is just as read-only.
            Read(group.MapGet("/revision-export", async (
                HttpContext http,
                IReadingRevisionExportService exporter,
                CancellationToken ct,
                [FromQuery] string? paperIds = null,
                [FromQuery] string? format = null) =>
            {
                var ids = (paperIds ?? string.Empty)
                    .Split(new[] { ',', ';', ' ', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                try
                {
                    var export = await exporter.ExportAsync(ids, null, format, CurrentUserId(http), ct);
                    return Results.Json(export, RevisionExportJson);
                }
                catch (InvalidOperationException ex)
                {
                    return new ApiErrorResult(400, "reading_revision_export_rejected", ApiErrorResult.SafeMessage(ex, "The export request was rejected.")) { Exception = ex };
                }
            }), isAdmin);

            Read(group.MapPost("/revision-export", async (
                ReadingRevisionExportRequest body,
                HttpContext http,
                IReadingRevisionExportService exporter,
                CancellationToken ct) =>
            {
                try
                {
                    var export = await exporter.ExportAsync(body?.PaperIds, body?.QuestionIds, body?.Format, CurrentUserId(http), ct);
                    return Results.Json(export, RevisionExportJson);
                }
                catch (InvalidOperationException ex)
                {
                    return new ApiErrorResult(400, "reading_revision_export_rejected", ApiErrorResult.SafeMessage(ex, "The export request was rejected.")) { Exception = ex };
                }
            }), isAdmin);

            // ── Read-only safety evidence (final verification, 9 Dec 2026, items 4 and 6) ─────────────────────────
            // Is automatic re-marking EFFECTIVELY off in this running instance, does every published Reading paper hold an
            // answer-key snapshot, and how many attempts are open or held. Counts only; changes nothing.
            Read(group.MapGet("/revision-safety", async (
                OetLearner.Api.Data.LearnerDbContext db,
                CancellationToken ct) =>
                Results.Json(await ReadingRevisionSafetyReport.BuildAsync(db, ct), RevisionExportJson)), isAdmin);

            // ── Held-attempt review plan (owner decision R5, 10 Dec 2026) ───────────────────────────────────────
            // One row per attempt that is held because its paper was republished mid-attempt: where it stands and what the next
            // step is. Ids, states and counts only (no learner identity, answer or key). Read-only; each release stays a separate,
            // reviewed, audited action (POST .../revision-hold/release): there is no batch release.
            Read(group.MapGet("/revision-hold/plan", async (
                OetLearner.Api.Data.LearnerDbContext db,
                IReadingGradingService grading,
                CancellationToken ct) =>
            {
                var ids = await db.ReadingAttempts.AsNoTracking()
                    .Where(a => a.RequiresAdminReview && a.RawScore == null && a.AdminReviewReason != null
                        && a.AdminReviewReason.StartsWith("paper_revision_changed"))
                    .OrderBy(a => a.StartedAt)
                    .Select(a => new { a.Id, a.StartedAt, a.LastActivityAt })
                    .Take(500)
                    .ToListAsync(ct);
                var rows = new List<object>(ids.Count);
                var byCategory = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var held in ids)
                {
                    var view = await grading.GetRevisionHoldAsync(held.Id, ct);
                    if (view is null) continue;
                    var category = view.CanRelease ? "needs_reviewed_key"
                        : view.SnapshotUsable ? "stored_keys_can_mark"
                        : view.MissingFromCurrentPaperCount > 0 ? "answered_question_not_in_paper"
                        : view.Marked ? "already_marked" : "not_releasable";
                    byCategory[category] = byCategory.GetValueOrDefault(category) + 1;
                    rows.Add(new
                    {
                        attempt_id = view.AttemptId,
                        paper_id = view.PaperId,
                        status = view.Status,
                        started_at = held.StartedAt,
                        last_activity_at = held.LastActivityAt,
                        pinned_revision_id = view.PinnedRevisionId,
                        current_revision_id = view.CurrentRevisionId,
                        answered = view.AnsweredCount,
                        missing_from_current_paper = view.MissingFromCurrentPaperCount,
                        snapshot_available = view.SnapshotAvailable,
                        snapshot_usable = view.SnapshotUsable,
                        can_release = view.CanRelease,
                        category,
                        next_step = view.NextStep,
                    });
                }

                return Results.Json(new
                {
                    captured_at = DateTimeOffset.UtcNow,
                    held = rows.Count,
                    by_category = byCategory,
                    note = "Read-only. Review each attempt against the question the learner saw, then release it one by one with a reviewed key per answered question; there is no batch release. Time, answers and credits are never changed by a release.",
                    attempts = rows,
                }, RevisionExportJson);
            }), isAdmin);

            // ── Safe coverage of the published papers' stored revision copies (gate G1) ─────────────────────────
            // dryRun (the default) reports what would be written; applying also needs the typed confirmation. A paper whose
            // rows cannot be proved unchanged since it was published is reported unsafe and left alone: nothing is invented,
            // unless capture_current_rows_paper_ids names it (its current rows are then stored, labelled as not proven).
            Write(group.MapPost("/revision-snapshots/backfill", async (
                ReadingSnapshotBackfillRequest body,
                HttpContext http,
                OetLearner.Api.Data.LearnerDbContext db,
                CancellationToken ct) =>
            {
                var dryRun = body?.DryRun ?? true;
                if (!dryRun && !string.Equals(body?.Confirm?.Trim(), "BACKFILL READING SNAPSHOTS", StringComparison.Ordinal))
                    return new ApiErrorResult(400, "reading_snapshot_backfill_confirmation_required", "Type \"BACKFILL READING SNAPSHOTS\" to confirm; nothing was changed.");
                var result = await ReadingSnapshotBackfill.RunAsync(db, body?.PaperIds, body?.CaptureCurrentRowsPaperIds, dryRun, CurrentUserId(http), ct);
                return Results.Json(result, RevisionExportJson);
            }), isAdmin);

            // ── Guarded apply of reviewed corrections, with backup and rollback (owner decision R1; gate G4) ────
            // Preview by default. An apply needs reading.guarded_apply_enabled ON, the recorded written-approval reference, the
            // typed confirmation and the plan hash of a fresh preview. Off by default; see ReadingCorrectionApplyService.
            Write(group.MapPost("/correction-apply", async (
                ReadingCorrectionApplyRequest body,
                HttpContext http,
                IReadingCorrectionApplyService apply,
                CancellationToken ct) =>
            {
                try
                {
                    var result = await apply.RunAsync(body, CurrentUserId(http), ct);
                    return Results.Json(result, RevisionExportJson);
                }
                catch (InvalidOperationException ex)
                {
                    return new ApiErrorResult(409, ErrorCodeOf(ex, "reading_correction_apply_rejected"), ApiErrorResult.SafeMessage(ex, "The apply request was rejected.")) { Exception = ex };
                }
            }), isAdmin);

            Write(group.MapPost("/correction-rollback", async (
                ReadingCorrectionRollbackRequest body,
                HttpContext http,
                IReadingCorrectionApplyService apply,
                CancellationToken ct) =>
            {
                try
                {
                    var result = await apply.RollbackAsync(body, CurrentUserId(http), ct);
                    return Results.Json(result, RevisionExportJson);
                }
                catch (InvalidOperationException ex)
                {
                    return new ApiErrorResult(409, ErrorCodeOf(ex, "reading_correction_rollback_rejected"), ApiErrorResult.SafeMessage(ex, "The rollback request was rejected.")) { Exception = ex };
                }
            }), isAdmin);

            // ── Guarded DRY RUN of the Part A correction package (owner hold, 9 Dec 2026) ───────────────────────
            // Posts the package proposal rows, compares them with the live stored data and reports what a guarded apply WOULD
            // do or why it is blocked. No apply path exists; it changes nothing (two audit rows only).
            Read(group.MapPost("/correction-dry-run", async (
                ReadingCorrectionDryRunRequest body,
                HttpContext http,
                IReadingCorrectionDryRunService dryRun,
                CancellationToken ct) =>
            {
                try
                {
                    var result = await dryRun.RunAsync(body, CurrentUserId(http), ct);
                    return Results.Json(result, RevisionExportJson);
                }
                catch (InvalidOperationException ex)
                {
                    return new ApiErrorResult(400, "reading_correction_dry_run_rejected", ApiErrorResult.SafeMessage(ex, "The dry-run request was rejected.")) { Exception = ex };
                }
            }), isAdmin);

            Write(group.MapPost("/assignments", async (
                ReadingAssignmentCreateRequest body,
                HttpContext http,
                IReadingTutorService svc,
                CancellationToken ct) =>
            {
                if (body is null
                    || string.IsNullOrWhiteSpace(body.AssignedToUserId)
                    || string.IsNullOrWhiteSpace(body.PaperId))
                {
                    return new ApiErrorResult(400, "reading_assignment_fields_required", "assignedToUserId and paperId are required.");
                }

                try
                {
                    var created = await svc.CreateAssignmentAsync(body, CurrentUserId(http), ct);
                    return created is null ? Results.NotFound() : Results.Ok(created);
                }
                catch (InvalidOperationException ex)
                {
                    return new ApiErrorResult(400, "reading_assignment_rejected", ApiErrorResult.SafeMessage(ex, "The assignment could not be created.")) { Exception = ex };
                }
            }), isAdmin);

            Read(group.MapGet("/assignments", async (
                IReadingTutorService svc, CancellationToken ct, [FromQuery] string? assignedToUserId = null) =>
            {
                return Results.Ok(await svc.ListAssignmentsAsync(assignedToUserId, ct));
            }), isAdmin);

            Write(group.MapDelete("/assignments/{id}", async (
                string id, HttpContext http, IReadingTutorService svc, CancellationToken ct) =>
            {
                var cancelled = await svc.CancelAssignmentAsync(id, CurrentUserId(http), ct);
                return cancelled ? Results.NoContent() : Results.NotFound();
            }), isAdmin);
        }
        else
        {
            Read(group.MapGet("/assignments", async (
                HttpContext http,
                IReadingTutorService svc,
                CancellationToken ct,
                [FromQuery] string? assignedToUserId = null) =>
            {
                return Results.Ok(await svc.ListAssignmentsForExpertAsync(CurrentUserId(http), assignedToUserId, ct));
            }), isAdmin);
        }
    }

    /// <summary>Apply the write-endpoint policy for the given route group:
    /// admin endpoints layer dedicated candidate-results permissions
    /// (and write-bucket limit); expert endpoints inherit <c>ExpertOnly</c>
    /// from the group and only add the write rate limit.</summary>
    private static void Write(RouteHandlerBuilder builder, bool isAdmin)
    {
        if (isAdmin) builder.WithAdminWrite("AdminAssessmentResultsWrite");
        else builder.RequireRateLimiting("PerUserWrite");
    }

    /// <summary>Apply the read-endpoint policy. Admin reads layer the
    /// granular permission used by the Reading authoring surface; expert
    /// reads inherit <c>ExpertOnly</c> + the group read limit.</summary>
    private static void Read(RouteHandlerBuilder builder, bool isAdmin)
    {
        if (isAdmin) builder.WithAdminRead("AdminAssessmentResultsRead");
    }

    /// <summary>The leading <c>code:</c> of one of this assembly's refusal messages, or the fallback code.</summary>
    private static string ErrorCodeOf(Exception ex, string fallback)
    {
        var message = ex.Message;
        var colon = message.IndexOf(':');
        if (colon <= 0 || colon > 64) return fallback;
        var code = message[..colon];
        return code.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_') ? code : fallback;
    }

    private static string CurrentUserId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}

/// <summary>Body of POST /v1/admin/reading/revision-snapshots/backfill: dryRun defaults to true; applying needs the typed confirmation.</summary>
public sealed record ReadingSnapshotBackfillRequest(
    IReadOnlyList<string>? PaperIds,
    bool? DryRun,
    string? Confirm,
    [property: JsonPropertyName("capture_current_rows_paper_ids")] IReadOnlyList<string>? CaptureCurrentRowsPaperIds);
