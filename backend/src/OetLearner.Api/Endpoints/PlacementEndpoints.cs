using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Placement;
using OetLearner.Api.Services.Placement.Engine;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Learner + reviewer surface for the free General-English placement test
/// (private GEPA engine). Everything here is gated behind the
/// <c>Placement.Enabled</c> runtime flag; the engine itself additionally
/// enforces its approved-form readiness gate and per-request session
/// ownership against the OET learner id.
/// </summary>
public static class PlacementEndpoints
{
    public static IEndpointRouteBuilder MapPlacementEndpoints(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/v1");

        var placement = v1.MapGroup("/placement")
            .RequireAuthorization("LearnerOnly")
            .AddEndpointFilter<PlacementEnabledFilter>()
            .AddEndpointFilter<PlacementMetricsFilter>();

        // ── Availability (used by the web app to reveal the entry) ──────
        placement.MapGet("/status", async (
            HttpContext http, IRuntimeSettingsProvider settings, PlacementGateway gateway,
            LearnerDbContext db, CancellationToken ct) =>
        {
            var placement = (await settings.GetAsync()).Placement;
            var access = placement.BetaOnly
                ? (placement.IsBetaEmail(http.User.FindFirstValue(ClaimTypes.Email)
                    ?? http.User.FindFirst("email")?.Value)
                    ? "granted"
                    : "not_in_beta")
                : "granted";
            // Extra time is admin-approved only; the candidate UI just needs to
            // know THAT (and how much) it was approved. The approver is never
            // exposed on a learner route.
            var grant = await ActiveAccommodationAsync(db, http.UserId(), ct);
            return Results.Ok(new
            {
                enabled = placement.PlacementEnabled,
                betaOnly = placement.BetaOnly,
                access,
                extraTimePercent = grant?.ExtraTimePercent,
                standaloneTestsEnabled = OetLearner.Api.Services.TunableConfig.Tunables.PlacementStandaloneTestsEnabled.Value,
            });
        });

        // ── Session lifecycle ────────────────────────────────────────────
        placement.MapPost("/session", async (
            HttpContext http, PlacementGateway gateway, LearnerDbContext db, TimeProvider clock,
            ILoggerFactory loggerFactory, [FromBody] PlacementCreateSessionRequest request, CancellationToken ct) =>
        {
            var learnerId = http.UserId();

            // Extra time comes ONLY from an admin-approved grant looked up here
            // by the authenticated learner id. The request DTO has no
            // accommodations member, so nothing the client sends can reach the
            // engine's accommodations block.
            var grant = await ActiveAccommodationAsync(db, learnerId, ct);
            var parameters = new PlacementCreateSessionParams
            {
                TargetGoal = request.TargetGoal,
                TargetDetail = request.TargetDetail,
                DeviceClass = request.DeviceClass,
                EntryMode = request.EntryMode,
                MayGrantExtraTime = true,
            };
            if (grant is not null)
            {
                parameters.Accommodations = new PlacementAccommodations
                {
                    ExtendedTime = true,
                    ExtraTimePercent = grant.ExtraTimePercent,
                    ExtraTimeApproval = new PlacementExtraTimeApproval
                    {
                        ApprovalId = grant.Id,
                        ApprovedBy = grant.ApprovedByUserId,
                        ApprovedByName = grant.ApprovedByName,
                        ApprovedAt = Iso(grant.ApprovedAt),
                    },
                };
            }

            var created = await gateway.CreateSessionAsync(learnerId, parameters, ct);
            var sessionId = created.SessionId;
            var logger = loggerFactory.CreateLogger("Placement.Session");

            // Fail closed: an approved grant must be confirmed by the engine's
            // accommodations_applied echo (same percent AND approval id). A
            // missing or different echo means the attempt would run WITHOUT the
            // approved extra time, so it is refused rather than silently handed a
            // standard clock. The session that was just created is never
            // returned to the learner, so it can never be started.
            if (grant is not null && !AccommodationEchoMatches(created, grant))
            {
                logger.LogError(
                    "PLACEMENT_ACCOMMODATION_NOT_APPLIED session={SessionId} accommodation={AccommodationId} expectedPercent={ExpectedPercent} echoedPercent={EchoedPercent}",
                    sessionId, grant.Id, grant.ExtraTimePercent, created.AccommodationsApplied?.ExtraTimePercent);
                // retryable: false - the browser client auto-retries retryable 5xx
                // responses, and every retry would create another session.
                throw ApiException.ServiceUnavailable(
                    "placement_accommodation_not_applied",
                    "Your approved extra time could not be applied to this attempt, so it was not started. Please try again, or contact support if this keeps happening.",
                    retryable: false);
            }

            // Record which attempt used the grant (idempotent on session id).
            if (grant is not null && sessionId.Length > 0)
            {
                try
                {
                    if (!await db.PlacementAccommodationUses.AnyAsync(u => u.SessionId == sessionId, ct))
                    {
                        db.PlacementAccommodationUses.Add(new PlacementAccommodationUse
                        {
                            Id = $"pacu_{Guid.NewGuid():N}",
                            AccommodationId = grant.Id,
                            LearnerUserId = learnerId,
                            SessionId = sessionId,
                            ExtraTimePercent = grant.ExtraTimePercent,
                            AppliedAt = clock.GetUtcNow(),
                        });
                        await db.SaveChangesAsync(ct);
                    }
                }
                catch (Exception ex)
                {
                    // The session already exists with extra time applied. Failing
                    // here would make the client retry and create a SECOND
                    // extra-time session with no use record, so swallow, shout,
                    // and return the created session.
                    logger.LogError(
                        ex,
                        "PLACEMENT_ACCOMMODATION_USE_NOT_RECORDED session={SessionId} accommodation={AccommodationId}",
                        sessionId, grant.Id);
                }
            }

            // The learner sees THAT (and how much) extra time applies, never the approval record.
            return Results.Ok(new
            {
                session_id = sessionId,
                ruleset_version = created.RulesetVersion,
                accommodations_applied = created.AccommodationsApplied is null
                    ? null
                    : new { extra_time_percent = created.AccommodationsApplied.ExtraTimePercent },
            });
        }).RequireRateLimiting("PerUserWrite");

        // The learner's newest unfinished attempt (cross-device resume). The
        // literal segment wins over {sessionId}, so this must not be renamed.
        placement.MapGet("/session/active", async (
            HttpContext http, PlacementGateway gateway, CancellationToken ct) =>
            Results.Ok((await gateway.GetActiveSessionAsync(http.UserId(), ct)).RootElement));

        // The session state never carries the approval record (the native engine
        // builds a learner-safe accommodations block).
        placement.MapGet("/session/{sessionId}", async (
            HttpContext http, PlacementGateway gateway, string sessionId, CancellationToken ct) =>
            Results.Ok((await gateway.GetSessionStateAsync(http.UserId(), sessionId, ct)).RootElement));

        placement.MapPost("/session/{sessionId}/module/{module}/start", async (
            HttpContext http, PlacementGateway gateway, string sessionId, string module, CancellationToken ct) =>
            Results.Ok((await gateway.StartModuleAsync(http.UserId(), sessionId, module, ct)).RootElement));

        placement.MapPost("/session/{sessionId}/responses", async (
            HttpContext http, PlacementGateway gateway, string sessionId,
            [FromBody] JsonElement body, CancellationToken ct) =>
            Results.Ok((await gateway.SubmitResponsesAsync(http.UserId(), sessionId, body, ct)).RootElement));

        // Starts the server clock on the currently delivered unit. The client
        // calls it once the unit is actually usable (for Listening: once the
        // audio has loaded and begun), so buffering and permission prompts
        // are never charged to the candidate. Idempotent engine-side.
        placement.MapPost("/session/{sessionId}/module/{module}/unit/start", async (
            HttpContext http, PlacementGateway gateway, string sessionId, string module, CancellationToken ct) =>
            Results.Ok((await gateway.StartUnitAsync(http.UserId(), sessionId, module, ct)).RootElement));

        // Records one audio start on the current unit (best effort), so a reload cannot
        // reset the replay allowance. A report for a unit that has already moved on is ignored.
        placement.MapPost("/session/{sessionId}/module/{module}/unit/play", async (
            HttpContext http, PlacementGateway gateway, string sessionId, string module,
            [FromBody] PlacementUnitPlayRequest? request, CancellationToken ct) =>
            Results.Ok((await gateway.RecordUnitPlayAsync(http.UserId(), sessionId, module, request?.UnitKey, request?.PlayNumber, ct)).RootElement));

        // A unit whose media could not be delivered is excluded from scoring
        // (never counted as wrong) and the engine serves a replacement.
        placement.MapPost("/session/{sessionId}/module/{module}/unit/technical", async (
            HttpContext http, PlacementGateway gateway, string sessionId, string module,
            [FromBody] PlacementUnitTechnicalRequest request, CancellationToken ct) =>
        {
            if (request.Reason is null || !PlacementUnitTechnicalRequest.AllowedReasons.Contains(request.Reason))
            {
                throw ApiException.Validation("placement_technical_reason_invalid", "Unknown technical failure reason.");
            }
            return Results.Ok((await gateway.ReportUnitTechnicalAsync(http.UserId(), sessionId, module, request.Reason, ct)).RootElement);
        });

        // ── Five ways of taking the test (landing page) ──────────────────
        // Where the complete test and each stand-alone skill test stand for this candidate. The literal segment
        // wins over the {sessionId} routes, so this must not be renamed.
        placement.MapGet("/overview", async (
            HttpContext http, PlacementGateway gateway, CancellationToken ct) =>
            Results.Ok((await gateway.GetOverviewAsync(http.UserId(), ct)).RootElement));

        // The candidate finishes a complete attempt with the parts done. Idempotent.
        placement.MapPost("/session/{sessionId}/finish", async (
            HttpContext http, PlacementGateway gateway, string sessionId, CancellationToken ct) =>
            Results.Ok((await gateway.FinishAttemptAsync(http.UserId(), sessionId, ct)).RootElement))
            .RequireRateLimiting("PerUserWrite");

        // ── Results ──────────────────────────────────────────────────────
        // The report so far for an open attempt: never stored, never an overall level.
        placement.MapGet("/session/{sessionId}/result/progress", async (
            HttpContext http, PlacementGateway gateway, string sessionId, CancellationToken ct) =>
        {
            var report = await gateway.GetProgressResultAsync(http.UserId(), sessionId, ct);
            return Results.Content(PlacementCandidateView.Sanitise(report.RootElement.GetRawText()), "application/json");
        });

        placement.MapGet("/session/{sessionId}/result/receptive", async (
            HttpContext http, PlacementGateway gateway, string sessionId, CancellationToken ct) =>
        {
            var report = await gateway.GetReceptiveResultAsync(http.UserId(), sessionId, ct);
            return Results.Content(PlacementCandidateView.Sanitise(report.RootElement.GetRawText()), "application/json");
        });

        placement.MapGet("/session/{sessionId}/result/status", async (
            HttpContext http, PlacementGateway gateway, string sessionId, CancellationToken ct) =>
            Results.Ok((await gateway.GetResultsStatusAsync(http.UserId(), sessionId, ct)).RootElement));

        // The candidate's own "Retry assessment": restarts the parts whose automatic retries ended, at no cost and with
        // no new test. The saved responses are reused.
        placement.MapPost("/session/{sessionId}/result/retry", async (
            HttpContext http, PlacementGateway gateway, string sessionId, CancellationToken ct) =>
            Results.Ok((await gateway.RetryAssessmentAsync(http.UserId(), sessionId, ct)).RootElement))
            .RequireRateLimiting("PerUserWrite");

        // The candidate's downloadable report (PDF): the same sanitised data as the result screen.
        placement.MapGet("/session/{sessionId}/result/pdf", async (
            HttpContext http, PlacementGateway gateway, string sessionId, CancellationToken ct) =>
        {
            var bytes = await gateway.GetResultPdfAsync(http.UserId(), sessionId, ct);
            // A personal document: never kept by a shared cache.
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.File(bytes, "application/pdf", "placement-test-report.pdf");
        })
        .RequireRateLimiting("PerUserWrite");

        // Full result: proxied AND persisted into the OET-owned history so
        // engine-side retention can never erase the learner's verifiable
        // result. Upsert keeps the freshest engine assembly (incl. staff
        // rescores) under the same unique session id.
        placement.MapGet("/session/{sessionId}/result/full", async (
            HttpContext http, PlacementGateway gateway, LearnerDbContext db, string sessionId, CancellationToken ct) =>
        {
            var learnerId = http.UserId();
            var report = await gateway.GetFullResultAsync(learnerId, sessionId, ct);
            // The stored copy keeps every rating (staff viewer); the candidate's copy withholds the
            // indicators of a skill that has no committed result.
            // A report labelled "partial" is progress on an attempt that is still open: it never becomes a history row.
            var isProgressOnly = report.RootElement.TryGetProperty("profileType", out var profileType)
                && profileType.ValueKind == JsonValueKind.String
                && string.Equals(profileType.GetString(), "partial", StringComparison.Ordinal);
            if (!isProgressOnly)
            {
                await UpsertPlacementResultAsync(db, learnerId, sessionId, report.RootElement, ct);
            }
            return Results.Content(PlacementCandidateView.Sanitise(report.RootElement.GetRawText()), "application/json");
        });

        // ── Learner's result history (account-linked, survives engine
        //    retention) ──────────────────────────────────────────────────
        // Each row carries the report's version, skill profile, confidence, goal
        // and the change since the learner's previous attempt, so the history
        // page can show progress without opening every report.
        placement.MapGet("/history", async (
            HttpContext http, LearnerDbContext db, CancellationToken ct) =>
        {
            var learnerId = http.UserId();
            var rows = await db.PlacementResults
                .AsNoTracking()
                .Where(r => r.LearnerUserId == learnerId)
                .OrderByDescending(r => r.CreatedAt)
                .Take(60)
                .ToListAsync(ct);
            return Results.Ok(PlacementHistoryBuilder.Build(rows));
        });

        placement.MapGet("/history/{resultId}", async (
            HttpContext http, LearnerDbContext db, string resultId, CancellationToken ct) =>
        {
            var learnerId = http.UserId();
            var row = await db.PlacementResults
                .AsNoTracking()
                .SingleOrDefaultAsync(r => r.Id == resultId && r.LearnerUserId == learnerId, ct);
            return row is null
                ? new ApiErrorResult(404, "placement_result_not_found", "Placement result not found.")
                : Results.Content(PlacementCandidateView.Sanitise(row.ResultJson), "application/json");
        });

        // ── Shipped audio: Listening stimuli, Speaking prompts, sound check ─
        // Learner-gated (the player fetches it with the learner's bearer token).
        // A shipped recording, or an APPROVED accent variant of one (the file name carries ~variantId).
        placement.MapGet("/audio/{fileName}", async (HttpContext http, PlacementGateway gateway, string fileName, CancellationToken ct) =>
        {
            var audio = await gateway.OpenAudioAsync(fileName, ct);
            // A clip file name carries its variant id and is written once under it, so its content never changes: a day in
            // the browser's own cache is safe (and a slow connection does not download it again on a refresh). A shipped
            // file can be replaced by a deploy, so it is kept for an hour only. Private: the route is bearer-gated.
            http.Response.Headers.CacheControl = fileName.Contains('~') ? "private, max-age=86400" : "private, max-age=3600";
            return audio.Bytes is not null
                ? Results.File(audio.Bytes, audio.ContentType, enableRangeProcessing: true)
                : Results.File(audio.Path!, audio.ContentType, enableRangeProcessing: true);
        });

        // ── Speaking ─────────────────────────────────────────────────────
        placement.MapGet("/session/{sessionId}/speaking/tasks", async (
            HttpContext http, PlacementGateway gateway, string sessionId, CancellationToken ct) =>
            Results.Ok((await gateway.GetSpeakingTasksAsync(http.UserId(), sessionId, ct)).RootElement));

        // One recording attempt. Multipart fields: file, sessionId, taskId and an
        // optional purpose. purpose=readiness measures the clip and throws it away
        // (the pre-test microphone check); any other upload is a Speaking attempt
        // for (sessionId, taskId) and is capped at two attempts per task. The form
        // is read by hand, like the other recording uploads, to stay off the
        // antiforgery requirement of IFormFile binding.
        placement.MapPost("/upload", async (
            HttpContext http, PlacementGateway gateway, ILoggerFactory loggerFactory, CancellationToken ct) =>
        {
            var logger = loggerFactory.CreateLogger("Placement.Upload");
            if (!http.Request.HasFormContentType)
            {
                throw ApiException.Validation("placement_recording_required", "A recording file is required.");
            }
            var form = await http.Request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (file is null || file.Length == 0)
            {
                throw ApiException.Validation("placement_recording_required", "A recording file is required.");
            }
            if (file.Length > PlacementLimits.MaxRecordingBytes)
            {
                logger.LogWarning("Placement recording rejected: {Bytes} bytes ({ContentType}) exceeds 20 MB", file.Length, file.ContentType);
                throw ApiException.Validation("placement_recording_too_large", "Recordings are limited to 20 MB.");
            }

            byte[] bytes;
            await using (var stream = file.OpenReadStream())
            using (var buffer = new MemoryStream())
            {
                await stream.CopyToAsync(buffer, ct);
                bytes = buffer.ToArray();
            }

            var purpose = form["purpose"].ToString();
            if (string.Equals(purpose, "readiness", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Ok(gateway.ProbeRecording(bytes).RootElement);
            }

            var sessionId = form["sessionId"].ToString();
            var taskId = form["taskId"].ToString();
            if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(taskId))
            {
                throw ApiException.Validation("placement_recording_task_required",
                    "Say which Speaking response this recording belongs to.");
            }
            JsonDocument uploaded;
            try
            {
                uploaded = await gateway.UploadRecordingAsync(http.UserId(), sessionId, taskId, bytes, ct);
            }
            catch (ApiException ex) when (string.Equals(ex.ErrorCode, "placement_request_invalid", StringComparison.Ordinal)
                && ex.Message.Contains("unsupported recording format", StringComparison.OrdinalIgnoreCase))
            {
                // Measured, not guessed: how often a browser sends a container the engine cannot read
                // (it should never happen), and from what - the launch alert reads this counter.
                PlacementOpsMetrics.Record(PlacementOpsMetrics.UploadRejectedFormat);
                var agent = http.Request.Headers.UserAgent.ToString();
                logger.LogWarning(
                    "Placement recording rejected as an unsupported format: {ContentType}, {Bytes} bytes, signature {Signature}, agent {UserAgent}",
                    file.ContentType,
                    file.Length,
                    Convert.ToHexString(bytes.AsSpan(0, Math.Min(4, bytes.Length))),
                    agent.Length <= 120 ? agent : agent.Substring(0, 120));
                throw;
            }
            PlacementOpsMetrics.Record(PlacementOpsMetrics.UploadStored);

            // Debugging trail: browser MIME, size and the server-measured audio
            // metrics (no audio content, no ids).
            var metrics = uploaded.RootElement.TryGetProperty("metrics", out var m) && m.ValueKind == JsonValueKind.Object ? m : default;
            logger.LogInformation(
                "Placement recording stored: {ContentType}, {Bytes} bytes, duration {DurationSec}s, container {Container}, provenance {Provenance}",
                file.ContentType,
                file.Length,
                metrics.ValueKind == JsonValueKind.Object && metrics.TryGetProperty("duration_sec", out var d) ? d.ToString() : "unknown",
                metrics.ValueKind == JsonValueKind.Object && metrics.TryGetProperty("container", out var c) ? c.ToString() : "unknown",
                metrics.ValueKind == JsonValueKind.Object && metrics.TryGetProperty("metrics_provenance", out var p) ? p.ToString() : "unknown");
            return Results.Ok(uploaded.RootElement);
        }).RequireRateLimiting("PerUserWrite").DisableAntiforgery();

        placement.MapPost("/session/{sessionId}/speaking/{taskId}/submit", async (
            HttpContext http, PlacementGateway gateway, string sessionId, string taskId,
            [FromBody] PlacementSpeakingSubmitRequest request, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(request.StoragePath))
            {
                throw ApiException.Validation("placement_recording_required",
                    "Upload the recording via /v1/placement/upload before submitting.");
            }
            return Results.Ok((await gateway.SubmitSpeakingAsync(
                http.UserId(), sessionId, taskId, request.StoragePath, request.UploadFailures ?? 0, ct)).RootElement);
        });

        // A Speaking response whose recording cannot be found on the server (both attempts used, nothing
        // stored to submit). It is closed as an honest "could not be assessed" outcome, so the candidate is
        // never stuck. A stored recording is never discarded this way: the server refuses and it is submitted.
        placement.MapPost("/session/{sessionId}/speaking/{taskId}/unavailable", async (
            HttpContext http, PlacementGateway gateway, string sessionId, string taskId, CancellationToken ct) =>
            Results.Ok((await gateway.ReportSpeakingRecordingUnavailableAsync(
                http.UserId(), sessionId, taskId, ct)).RootElement));

        // ── Writing ──────────────────────────────────────────────────────
        placement.MapGet("/session/{sessionId}/writing/tasks", async (
            HttpContext http, PlacementGateway gateway, string sessionId, CancellationToken ct) =>
            Results.Ok((await gateway.GetWritingTasksAsync(http.UserId(), sessionId, ct)).RootElement));

        placement.MapPut("/session/{sessionId}/writing/{taskId}/draft", async (
            HttpContext http, PlacementGateway gateway, string sessionId, string taskId,
            [FromBody] PlacementWritingTextRequest request, CancellationToken ct) =>
            Results.Ok((await gateway.SaveWritingDraftAsync(http.UserId(), sessionId, taskId, request.Text, ct)).RootElement));

        placement.MapPost("/session/{sessionId}/writing/{taskId}/submit", async (
            HttpContext http, PlacementGateway gateway, string sessionId, string taskId,
            [FromBody] PlacementWritingTextRequest request, CancellationToken ct) =>
            Results.Ok((await gateway.SubmitWritingAsync(
                http.UserId(), sessionId, taskId, request.Text,
                request.AutoSubmitted ?? false, request.AutosaveErrors ?? 0, ct)).RootElement));

        // Starts the SERVER clock of one Writing task (idempotent): the first call stamps the start and
        // the deadline, later calls - a refresh, another device - return the same stamp, so the
        // countdown can never be reset by clearing the browser's storage.
        placement.MapPost("/session/{sessionId}/writing/{taskId}/start", async (
            HttpContext http, PlacementGateway gateway, string sessionId, string taskId, CancellationToken ct) =>
            Results.Ok((await gateway.StartWritingTaskAsync(http.UserId(), sessionId, taskId, ct)).RootElement));

        // ── Browser telemetry ────────────────────────────────────────────
        // Counters and short machine codes for failures only the browser can see. Fire-and-forget on
        // the client; unknown event types are ignored and nothing here can fail a candidate's attempt.
        placement.MapPost("/telemetry", async (
            HttpContext http, PlacementGateway gateway,
            [FromBody] PlacementTelemetryRequest request, CancellationToken ct) =>
            Results.Ok((await gateway.RecordTelemetryAsync(
                http.UserId(), request.SessionId, request.Events ?? new List<PlacementClientEvent>(), ct)).RootElement))
            .RequireRateLimiting("PerUserWrite");

        // ── Reviewer / admin surface (staff never log into the engine) ──
        var adminPlacement = v1.MapGroup("/admin/placement")
            .RequireAuthorization("AdminOnly");

        // Admin evidence and operations added by the 1 Dec 2026 specification (each lives in its own file).
        adminPlacement.MapPlacementCostAdmin();
        adminPlacement.MapPlacementAudioManifest();

        // Granular permissions (the group-level AdminOnly alone is not enough;
        // AdminEndpointAuthorizationInventoryTests). Every console route maps
        // to ReviewOps, matching lib/admin-permissions.ts for /admin/placement:
        // the page loads health + inventory alongside the viewer, so a
        // ReviewOps-only reviewer must be able to read them (system_admin
        // passes every policy).
        adminPlacement.MapGet("/health", async (PlacementGateway gateway, CancellationToken ct) =>
            Results.Ok((await gateway.GetReadyZAsync(ct)).RootElement))
            .WithAdminRead("AdminReviewOps");

        // On-demand self-check of the native engine (admin click only; never on a
        // schedule, never in CI): golden routing/scoring/claims cases through the pure
        // engine functions plus item-bank and audio integrity. Writes nothing and
        // calls no AI provider.
        adminPlacement.MapPost("/self-check", (PlacementGateway gateway) =>
            Results.Ok(gateway.RunSelfCheck().RootElement))
            .WithAdminWrite("AdminReviewOps");

        // Active item counts by skill × CEFR band / route, so empty route
        // cells are visible before public launch (owner spec §8.1).
        adminPlacement.MapGet("/inventory", async (PlacementGateway gateway, CancellationToken ct) =>
            Results.Ok((await gateway.GetInventoryAsync(ct)).RootElement))
            .WithAdminRead("AdminReviewOps");

        // Operations report: production truth (flags, versions, retention, rater state), assessment latency
        // and queue age, media / upload / error rates, cost per completed attempt and the launch alert
        // rules. Read-only; calls no AI provider.
        adminPlacement.MapGet("/ops", async (PlacementOpsService ops, CancellationToken ct) =>
            Results.Ok(await ops.GetSnapshotAsync(ct)))
            .WithAdminRead("AdminReviewOps");

        // Per-task response viewer: an optional ?taskId= selects one submitted task and is
        // forwarded to the engine as ?task_id=. Engine-issued task ids are short
        // slugs, so anything else is refused here and never reaches the engine.
        adminPlacement.MapGet("/review/{sessionId}", async (
            PlacementGateway gateway, string sessionId, string? taskId, CancellationToken ct) =>
        {
            if (taskId is not null && !IsValidReviewTaskId(taskId))
            {
                throw ApiException.Validation("placement_review_task_invalid",
                    "taskId must be 1 to 64 characters: letters, digits, underscore, dot or hyphen.");
            }
            return Results.Ok((await gateway.GetReviewSessionAsync(sessionId, taskId, ct)).RootElement);
        }).WithAdminRead("AdminReviewOps");

        // A candidate's raw recording is personal data: who played it, and when, is recorded.
        adminPlacement.MapGet("/review/{sessionId}/audio/{taskId}", async (
            HttpContext http, LearnerDbContext db, TimeProvider clock,
            PlacementGateway gateway, string sessionId, string taskId, CancellationToken ct) =>
        {
            var (contentType, bytes) = await gateway.GetReviewAudioAsync(sessionId, taskId, ct);
            await AuditPlacementAsync(db, http, clock, "PlacementRecordingPlayed", "PlacementSession", sessionId,
                new { taskId }, ct);
            return Results.File(bytes, contentType, enableRangeProcessing: true);
        }).WithAdminRead("AdminReviewOps");

        adminPlacement.MapPost("/review/{sessionId}/rescore", async (
            HttpContext http, LearnerDbContext db, TimeProvider clock,
            PlacementGateway gateway, string sessionId, [FromBody] JsonElement body, CancellationToken ct) =>
        {
            var result = await gateway.RescoreAsync(sessionId, body, new PlacementActor(http.UserId(), http.AdminName()), ct);
            await AuditPlacementAsync(db, http, clock, "PlacementRescored", "PlacementSession", sessionId,
                new { taskId = StringProperty(body, "task_id"), reason = StringProperty(body, "reason") }, ct);
            return Results.Ok(result.RootElement);
        }).WithAdminWrite("AdminReviewOps");

        // ── Content packs (blueprint coverage, parallel forms) ──────────
        // An admin can switch a loaded pack off (or back on) for NEW attempts: a FeatureFlags row, written
        // and audited here. An attempt keeps the packs it started with, so a running test never changes.
        adminPlacement.MapPost("/packs/{packId}/state", async Task<IResult> (
            HttpContext http, LearnerDbContext db, TimeProvider clock, PlacementGateway gateway,
            string packId, [FromBody] PlacementPackStateRequest request, CancellationToken ct) =>
        {
            if (!gateway.LoadedPackIds().Contains(packId, StringComparer.Ordinal))
            {
                throw ApiException.NotFound("placement_pack_not_found", "That content pack is not loaded.");
            }
            var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
            if (reason is { Length: > 200 })
            {
                throw ApiException.Validation("placement_pack_reason_too_long", "The reason must be 200 characters or fewer.");
            }

            var key = PlacementPackLoader.FlagKeyFor(packId);
            var now = clock.GetUtcNow();
            var owner = http.AdminName();
            if (owner.Length > 128)
            {
                owner = owner.Substring(0, 128);
            }
            var flag = await db.FeatureFlags.FirstOrDefaultAsync(f => f.Key == key, ct);
            if (flag is null)
            {
                flag = new FeatureFlag
                {
                    Id = $"FLG-{Guid.NewGuid():N}"[..12],
                    Name = "Placement content pack: " + packId,
                    Key = key,
                    FlagType = FeatureFlagType.Operational,
                    RolloutPercentage = 100,
                    Description = "Switches the placement content pack " + packId
                        + " on or off for new attempts. An attempt keeps the packs it started with. No row means on.",
                    Owner = owner,
                    CreatedAt = now,
                };
                db.FeatureFlags.Add(flag);
            }
            flag.Enabled = request.Enabled;
            flag.UpdatedAt = now;
            AddPlacementAuditEvent(db, http, "PlacementPackSwitched", "PlacementPack", packId, now,
                new { packId, enabled = request.Enabled, reason });
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { pack_id = packId, enabled = request.Enabled });
        }).WithAdminWrite("AdminReviewOps");

        // ── Listening audio and accents ─────────────────────────────────
        // Another recording of the same script in a different, legitimate accent: made here with synthetic
        // voices, listened to by a person and approved here. Only a clip a person listened to AND approved is
        // ever played to a candidate (owner directive 2026-10-24). Runs on an admin click only.
        adminPlacement.MapGet("/audio", async (PlacementAudioStudioService studio, CancellationToken ct) =>
            Results.Ok(await studio.ListAsync(ct)))
            .WithAdminRead("AdminReviewOps");

        adminPlacement.MapGet("/audio/voices", async (PlacementAudioStudioService studio, CancellationToken ct) =>
            Results.Ok(await studio.ListVoicesAsync(ct)))
            .WithAdminRead("AdminReviewOps");

        adminPlacement.MapPost("/audio/{assetId}/variants", async Task<IResult> (
            HttpContext http, LearnerDbContext db, TimeProvider clock, PlacementAudioStudioService studio,
            string assetId, [FromBody] PlacementAudioGenerateRequest request, CancellationToken ct) =>
        {
            var variant = await studio.GenerateAsync(
                assetId,
                request.Accent ?? string.Empty,
                request.VoiceIds ?? new List<string>(),
                request.Label,
                new PlacementActor(http.UserId(), http.AdminName()),
                ct);
            AddPlacementAuditEvent(db, http, "PlacementAudioVariantMade", "PlacementAudio", variant.VariantId, clock.GetUtcNow(),
                new { assetId, variantId = variant.VariantId, accent = variant.Accent, voices = variant.Voices.Count });
            await db.SaveChangesAsync(ct);
            return Results.Ok(variant);
        }).WithAdminWrite("AdminReviewOps").RequireRateLimiting("PerUserWrite");

        adminPlacement.MapPost("/audio/variants/{variantId}/state", async Task<IResult> (
            HttpContext http, LearnerDbContext db, TimeProvider clock, PlacementAudioStudioService studio,
            string variantId, [FromBody] PlacementAudioStateRequest request, CancellationToken ct) =>
        {
            var variant = await studio.SetStatusAsync(
                variantId,
                request.Status ?? string.Empty,
                request.Listened ?? false,
                new PlacementActor(http.UserId(), http.AdminName()),
                ct);
            AddPlacementAuditEvent(db, http, "PlacementAudioVariantReviewed", "PlacementAudio", variantId, clock.GetUtcNow(),
                new { variantId, assetId = variant.AssetId, status = variant.Status, accent = variant.Accent, listened = request.Listened ?? false, serves_candidates = PlacementAudioCatalog.ServesCandidates(variant) });
            await db.SaveChangesAsync(ct);
            return Results.Ok(variant);
        }).WithAdminWrite("AdminReviewOps");

        // One step of "make every missing clip": the recordings with no playable audio get a clip in the given
        // accents and voices. It never approves: each clip waits for a person to listen to it and approve it
        // (owner directive 2026-10-24). The page repeats this call until nothing remains. Admin click only; audited.
        adminPlacement.MapPost("/audio/bulk", async Task<IResult> (
            HttpContext http, LearnerDbContext db, TimeProvider clock, PlacementAudioStudioService studio,
            [FromBody] PlacementAudioBulkRequest request, CancellationToken ct) =>
        {
            var sets = (request.Sets ?? new List<PlacementAudioBulkSet>())
                .Select(set => ((string?)set.Accent, (IReadOnlyList<string>?)set.VoiceIds))
                .ToList();
            var result = await studio.GenerateBatchAsync(
                sets,
                request.BatchSize ?? 2,
                new PlacementActor(http.UserId(), http.AdminName()),
                ct);
            AddPlacementAuditEvent(db, http, "PlacementAudioBulkMade", "PlacementAudio", "bulk",
                clock.GetUtcNow(), new { voiceSets = sets.Count });
            await db.SaveChangesAsync(ct);
            return Results.Ok(result);
        }).WithAdminWrite("AdminReviewOps").RequireRateLimiting("PerUserWrite");

        // Owner order 2026-10-21: on-demand live check of the rating chain through the real provider (OpenCode: the row
        // check, one Writing rating on DeepSeek V4.1 Flash, one Speaking rating = MiMo listens + DeepSeek rates). One stage
        // per call ("models" | "writing" | "speaking") because a call can take a minute. Admin click only; never on a
        // schedule and never in CI; audited; writes nothing but the usual usage rows.
        adminPlacement.MapPost("/rating/live-check", async Task<IResult> (
            HttpContext http, LearnerDbContext db, TimeProvider clock, PlacementGateway gateway,
            string? stage, CancellationToken ct) =>
        {
            var wanted = (stage ?? "models").Trim().ToLowerInvariant();
            if (wanted is not ("models" or "writing" or "speaking" or "second-rater" or "audio" or "opencode-audio" or "opencode-audio-formats" or "compare-writing" or "compare-speaking" or "compare-listening" or "all"))
            {
                throw ApiException.Validation("placement_live_check_stage", "The stage must be models, writing, speaking, second-rater, audio, opencode-audio, opencode-audio-formats, compare-writing, compare-speaking, compare-listening or all.");
            }
            var result = await gateway.RunRatingLiveCheckAsync(wanted, ct);
            AddPlacementAuditEvent(db, http, "PlacementRatingLiveCheck", "PlacementRating", wanted,
                clock.GetUtcNow(), new { stage = wanted });
            await db.SaveChangesAsync(ct);
            return Results.Ok(result);
        }).WithAdminWrite("AdminReviewOps").RequireRateLimiting("PerUserWrite");

        adminPlacement.MapGet("/audio/variants/{variantId}/content", async Task<IResult> (
            PlacementAudioStudioService studio, string variantId, CancellationToken ct) =>
        {
            var (bytes, contentType) = await studio.ReadVariantAsync(variantId, ct);
            return Results.File(bytes, contentType, enableRangeProcessing: true);
        }).WithAdminRead("AdminReviewOps");

        // ── Extra-time accommodations (admin-approved only) ─────────────
        // Candidates cannot enable extra time themselves; an admin grants it
        // to a learner account and every grant/revoke is audited. The grant
        // is applied server-side when the learner starts a session.
        adminPlacement.MapPost("/accommodations", async Task<IResult> (
            HttpContext http, LearnerDbContext db, TimeProvider clock,
            [FromBody] PlacementAccommodationGrantRequest request, CancellationToken ct) =>
        {
            if (request.ExtraTimePercent is < 1 or > 100)
            {
                throw ApiException.Validation("placement_extra_time_invalid",
                    "Extra time must be a whole percentage from 1 to 100.");
            }
            var reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim();
            if (reference is { Length: > 200 })
            {
                throw ApiException.Validation("placement_accommodation_reference_too_long",
                    "The reference must be 200 characters or fewer.");
            }
            var learner = await FindLearnerAsync(db, request.LearnerUserId, request.LearnerEmail, ct)
                ?? throw ApiException.NotFound("placement_learner_not_found", "No learner matches that email or id.");

            var adminId = http.UserId();
            var adminName = http.AdminName();
            var now = clock.GetUtcNow();

            // One active grant per learner: the new grant supersedes any
            // existing one (kept, revoked, for the audit trail).
            var superseded = await db.PlacementAccommodations
                .Where(a => a.LearnerUserId == learner.Id && a.RevokedAt == null)
                .ToListAsync(ct);
            foreach (var previous in superseded)
            {
                previous.RevokedByUserId = adminId;
                previous.RevokedByName = adminName;
                previous.RevokedAt = now;
                previous.RevokedReason = "superseded";
            }

            var grant = new PlacementAccommodation
            {
                Id = $"pacc_{Guid.NewGuid():N}",
                LearnerUserId = learner.Id,
                ExtraTimePercent = request.ExtraTimePercent,
                Reference = reference,
                ApprovedByUserId = adminId,
                ApprovedByName = adminName,
                ApprovedAt = now,
            };
            db.PlacementAccommodations.Add(grant);
            AddAccommodationAudit(db, http, "PlacementAccommodationGranted", grant.Id, now, new
            {
                learnerUserId = learner.Id,
                extraTimePercent = grant.ExtraTimePercent,
                reference = grant.Reference,
                supersededIds = superseded.Select(a => a.Id).ToArray(),
            });
            await db.SaveChangesAsync(ct);

            var dto = (await BuildAccommodationDtosAsync(db, [grant], ct))[0];
            return Results.Created($"/v1/admin/placement/accommodations?learner={Uri.EscapeDataString(learner.Id)}", dto);
        }).WithAdminWrite("AdminLearnerWrite");

        adminPlacement.MapGet("/accommodations", async Task<IResult> (
            LearnerDbContext db, string? learner, bool? includeRevoked, CancellationToken ct) =>
        {
            IQueryable<PlacementAccommodation> query = db.PlacementAccommodations.AsNoTracking();
            if (!string.IsNullOrWhiteSpace(learner))
            {
                var needle = learner.Trim();
                var learnerId = needle.Contains('@')
                    ? (await FindLearnerAsync(db, null, needle, ct))?.Id
                    : needle;
                if (learnerId is null)
                {
                    return Results.Ok(Array.Empty<PlacementAccommodationDto>());
                }
                query = query.Where(a => a.LearnerUserId == learnerId);
            }
            if (includeRevoked != true)
            {
                query = query.Where(a => a.RevokedAt == null);
            }
            // ponytail: hard cap instead of paging; add paging if grants ever outgrow it.
            var grants = await query
                .OrderByDescending(a => a.ApprovedAt)
                .ThenByDescending(a => a.Id)
                .Take(200)
                .ToListAsync(ct);
            return Results.Ok(await BuildAccommodationDtosAsync(db, grants, ct));
        }).WithAdminRead("AdminLearnerRead");

        adminPlacement.MapPost("/accommodations/{id}/revoke", async Task<IResult> (
            HttpContext http, LearnerDbContext db, TimeProvider clock, string id,
            [FromBody] PlacementAccommodationRevokeRequest? request, CancellationToken ct) =>
        {
            var reason = request?.Reason?.Trim();
            if (string.IsNullOrEmpty(reason))
            {
                reason = null;
            }
            if (reason is { Length: > 200 })
            {
                throw ApiException.Validation("placement_accommodation_reason_too_long",
                    "The reason must be 200 characters or fewer.");
            }
            var grant = await db.PlacementAccommodations.SingleOrDefaultAsync(a => a.Id == id, ct)
                ?? throw ApiException.NotFound("placement_accommodation_not_found", "That accommodation does not exist.");

            // Idempotent: revoking an already-revoked grant changes nothing.
            if (grant.RevokedAt is null)
            {
                var now = clock.GetUtcNow();
                grant.RevokedByUserId = http.UserId();
                grant.RevokedByName = http.AdminName();
                grant.RevokedAt = now;
                grant.RevokedReason = reason;
                AddAccommodationAudit(db, http, "PlacementAccommodationRevoked", grant.Id, now, new
                {
                    learnerUserId = grant.LearnerUserId,
                    extraTimePercent = grant.ExtraTimePercent,
                    reason,
                });
                await db.SaveChangesAsync(ct);
            }
            return Results.Ok((await BuildAccommodationDtosAsync(db, [grant], ct))[0]);
        }).WithAdminWrite("AdminLearnerWrite");

        return app;
    }

    // ── Accommodation helpers ────────────────────────────────────────

    /// <summary>True when the engine's create-session <c>accommodations_applied</c>
    /// echo carries the grant's percent and approval id.</summary>
    private static bool AccommodationEchoMatches(PlacementCreateSessionResult created, PlacementAccommodation grant)
        => created.AccommodationsApplied is { } applied
           && applied.ExtraTimePercent == grant.ExtraTimePercent
           && string.Equals(applied.ApprovalId, grant.Id, StringComparison.Ordinal);

    /// <summary>Engine task ids match <c>^[A-Za-z0-9_.-]{1,64}$</c> (spelled out
    /// without a regex so a trailing newline can never slip past <c>$</c>).</summary>
    private static bool IsValidReviewTaskId(string taskId)
        => taskId.Length is >= 1 and <= 64
           && taskId.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-');

    /// <summary>The learner's active (unrevoked) extra-time grant, if any.</summary>
    private static Task<PlacementAccommodation?> ActiveAccommodationAsync(
        LearnerDbContext db, string learnerId, CancellationToken ct)
        => db.PlacementAccommodations
            .AsNoTracking()
            .Where(a => a.LearnerUserId == learnerId && a.RevokedAt == null)
            .OrderByDescending(a => a.ApprovedAt)
            .FirstOrDefaultAsync(ct);

    /// <summary>Resolve a learner by id and/or email (normalized-email lookup
    /// through the auth account, like the other admin user lookups). When both
    /// are supplied they must agree.</summary>
    private static async Task<LearnerUser?> FindLearnerAsync(
        LearnerDbContext db, string? userId, string? email, CancellationToken ct)
    {
        var id = string.IsNullOrWhiteSpace(userId) ? null : userId.Trim();
        var normalizedEmail = string.IsNullOrWhiteSpace(email) ? null : AuthEmailAddress.NormalizeOrThrow(email);
        if (id is null && normalizedEmail is null)
        {
            throw ApiException.Validation("placement_learner_required", "Provide learnerEmail or learnerUserId.");
        }

        var query = db.Users.AsNoTracking().Where(u => u.Role == ApplicationUserRoles.Learner);
        if (id is not null)
        {
            query = query.Where(u => u.Id == id);
        }
        if (normalizedEmail is not null)
        {
            query = query.Where(u => db.ApplicationUserAccounts.Any(a =>
                a.Id == u.AuthAccountId && a.NormalizedEmail == normalizedEmail && a.DeletedAt == null));
        }
        return await query.FirstOrDefaultAsync(ct);
    }

    private static void AddAccommodationAudit(
        LearnerDbContext db, HttpContext http, string action, string resourceId, DateTimeOffset at, object details)
        => AddPlacementAuditEvent(db, http, action, "PlacementAccommodation", resourceId, at, details);

    private static void AddPlacementAuditEvent(
        LearnerDbContext db, HttpContext http, string action, string resourceType, string resourceId,
        DateTimeOffset at, object details)
        => db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid().ToString("N"),
            ActorId = http.UserId(),
            ActorName = http.AdminName(),
            Action = action,
            ResourceType = resourceType,
            ResourceId = resourceId,
            Details = JsonSupport.Serialize(details),
            OccurredAt = at,
        });

    /// <summary>Record a staff action on a placement session (who, what, when). Ids and short codes
    /// only: never a recording, a transcript or candidate text.</summary>
    private static async Task AuditPlacementAsync(
        LearnerDbContext db, HttpContext http, TimeProvider clock, string action, string resourceType,
        string resourceId, object details, CancellationToken ct)
    {
        try
        {
            AddPlacementAuditEvent(db, http, action, resourceType, resourceId, clock.GetUtcNow(), details);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The staff action itself has already happened and cannot be undone here; an audit-write
            // failure is reported loudly instead of hiding that the action took effect.
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Placement.Audit")
                .LogError(ex, "PLACEMENT_AUDIT_NOT_RECORDED action={Action} resource={ResourceId}", action, resourceId);
        }
    }

    private static async Task<List<PlacementAccommodationDto>> BuildAccommodationDtosAsync(
        LearnerDbContext db, IReadOnlyList<PlacementAccommodation> grants, CancellationToken ct)
    {
        if (grants.Count == 0)
        {
            return [];
        }
        var learnerIds = grants.Select(g => g.LearnerUserId).Distinct().ToList();
        var grantIds = grants.Select(g => g.Id).ToList();
        var learners = await db.Users
            .AsNoTracking()
            .Where(u => learnerIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email, u.DisplayName })
            .ToDictionaryAsync(u => u.Id, ct);
        var uses = (await db.PlacementAccommodationUses
            .AsNoTracking()
            .Where(u => grantIds.Contains(u.AccommodationId))
            .OrderBy(u => u.AppliedAt)
            .ToListAsync(ct))
            .ToLookup(u => u.AccommodationId);

        return grants.Select(g =>
        {
            learners.TryGetValue(g.LearnerUserId, out var learner);
            return new PlacementAccommodationDto(
                g.Id,
                g.LearnerUserId,
                learner?.Email ?? string.Empty,
                learner?.DisplayName,
                g.ExtraTimePercent,
                g.Reference,
                g.RevokedAt is null ? "active" : "revoked",
                g.ApprovedByUserId,
                g.ApprovedByName,
                Iso(g.ApprovedAt),
                g.RevokedByUserId,
                g.RevokedByName,
                g.RevokedAt is { } revokedAt ? Iso(revokedAt) : null,
                g.RevokedReason,
                uses[g.Id]
                    .Select(u => new PlacementAccommodationUseDto(u.SessionId, Iso(u.AppliedAt), u.ExtraTimePercent))
                    .ToList());
        }).ToList();
    }

    private static string Iso(DateTimeOffset value)
        => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Persist (or refresh) the OET-owned result history row for a completed placement session
    /// (shared with the rating pipeline, which also writes it when the last rating lands).</summary>
    private static Task UpsertPlacementResultAsync(
        LearnerDbContext db, string learnerId, string sessionId, JsonElement report, CancellationToken ct)
        => PlacementResultStore.UpsertAsync(db, learnerId, sessionId, report, ct);

    private static string? StringProperty(JsonElement element, string name)
        => element.ValueKind == JsonValueKind.Object
           && element.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string UserId(this HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");

    private static string AdminName(this HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}

/// <summary>Endpoint filter: every placement route 404s (as if absent) while
/// the <c>Placement.Enabled</c> flag is off — no feature enumeration for
/// candidates before rollout.</summary>
public sealed class PlacementEnabledFilter : IEndpointFilter
{
    private readonly IRuntimeSettingsProvider _settings;

    public PlacementEnabledFilter(IRuntimeSettingsProvider settings) => _settings = settings;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var snapshot = await _settings.GetAsync();
        if (!snapshot.Placement.PlacementEnabled)
        {
            return new ApiErrorResult(404, "placement_disabled", "The placement test is not available yet.");
        }

        // Controlled beta: enabled, but narrowed to the allowlist. Everyone
        // outside it still sees the route as absent (404) — no feature
        // enumeration, no half-available UX.
        if (snapshot.Placement.BetaOnly)
        {
            var email = context.HttpContext.User.FindFirstValue(ClaimTypes.Email)
                ?? context.HttpContext.User.FindFirst("email")?.Value;
            if (!snapshot.Placement.IsBetaEmail(email))
            {
                return new ApiErrorResult(404, "placement_disabled", "The placement test is not available yet.");
            }
        }

        return await next(context);
    }
}

// ── DTOs ─────────────────────────────────────────────────────────────

/// <param name="EntryMode">"complete" (default) or a stand-alone skill test: listening, reading, speaking, writing.</param>
public sealed record PlacementCreateSessionRequest(string? TargetGoal, string? TargetDetail, string? DeviceClass, string? EntryMode = null);
public sealed record PlacementSpeakingSubmitRequest(string? StoragePath, int? UploadFailures = null);
/// <summary>A Writing draft or submission. <c>AutoSubmitted</c> and <c>AutosaveErrors</c> are optional
/// telemetry the browser adds to a submission (a timer auto-submit; failed server autosaves).</summary>
public sealed record PlacementWritingTextRequest(string Text, bool? AutoSubmitted = null, int? AutosaveErrors = null);
public sealed record PlacementTelemetryRequest(string? SessionId, List<PlacementClientEvent>? Events);
/// <summary>Admin request to switch one content pack on or off for new attempts.</summary>
public sealed record PlacementPackStateRequest(bool Enabled, string? Reason);
/// <summary>Admin request to make another recording of a script in a chosen accent and voices.</summary>
public sealed record PlacementAudioGenerateRequest(string? Accent, List<string>? VoiceIds, string? Label);
/// <summary>Admin request to approve, reject or return an audio variant to pending. Approval needs Listened.</summary>
public sealed record PlacementAudioStateRequest(string? Status, bool? Listened);
/// <summary>One voice set of a bulk run: an accent and one voice per speaker.</summary>
public sealed record PlacementAudioBulkSet(string? Accent, List<string>? VoiceIds);
/// <summary>Admin request for one step of "make every missing clip". It only makes clips; a person approves each one.</summary>
public sealed record PlacementAudioBulkRequest(List<PlacementAudioBulkSet>? Sets, int? BatchSize);
/// <summary>One audio start reported by the candidate's player. The unit key is the item set it is playing, so a
/// report that arrives after the engine moved on never consumes the next unit's allowance.</summary>
/// <summary><c>PlayNumber</c> (1 or 2) makes the report idempotent: a retried report of the same play is never counted twice.</summary>
public sealed record PlacementUnitPlayRequest(string? UnitKey, int? PlayNumber = null);
public sealed record PlacementUnitTechnicalRequest(string? Reason)
{
    /// <summary>Mirrors the engine's accepted reasons; anything else is
    /// rejected here rather than forwarded.</summary>
    public static readonly IReadOnlySet<string> AllowedReasons = new HashSet<string>(StringComparer.Ordinal)
    {
        "audio_unavailable", "audio_decode_error", "audio_zero_duration", "media_timeout",
    };
}
/// <summary>Admin request to grant extra time. Identify the learner by
/// <c>learnerEmail</c> and/or <c>learnerUserId</c>.</summary>
public sealed record PlacementAccommodationGrantRequest(
    string? LearnerEmail, string? LearnerUserId, int ExtraTimePercent, string? Reference);
public sealed record PlacementAccommodationRevokeRequest(string? Reason);
public sealed record PlacementAccommodationUseDto(string SessionId, string AppliedAt, int ExtraTimePercent);
public sealed record PlacementAccommodationDto(
    string Id,
    string LearnerUserId,
    string LearnerEmail,
    string? LearnerName,
    int ExtraTimePercent,
    string? Reference,
    string Status,
    string ApprovedByUserId,
    string ApprovedByName,
    string ApprovedAt,
    string? RevokedByUserId,
    string? RevokedByName,
    string? RevokedAt,
    string? RevokedReason,
    IReadOnlyList<PlacementAccommodationUseDto> Uses);
