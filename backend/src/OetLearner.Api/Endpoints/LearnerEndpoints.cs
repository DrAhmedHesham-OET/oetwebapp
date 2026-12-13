using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Contracts;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Billing;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Listening;
using OetLearner.Api.Services.Reading;
using OetLearner.Api.Services.Readiness;
using OetLearner.Api.Services.Settings;
using System.Text.Json;

namespace OetLearner.Api.Endpoints;

public static class LearnerEndpoints
{
    public static IEndpointRouteBuilder MapLearnerEndpoints(this IEndpointRouteBuilder app)
    {
        // Public endpoints (no auth required). Anonymous is explicit so the
        // route-auth guard test can tell "public on purpose" from "forgot auth".
        var publicV1 = app.MapGroup("/v1/public").AllowAnonymous();
        publicV1.MapGet("/plans", async (LearnerService service, CancellationToken ct) => Results.Ok(await service.GetBillingPlansAsync(string.Empty, ct)));
        // Wave 5 — secret-free public runtime config so the browser can read boot
        // values (Sentry DSN, Soketi public key, VAPID public key, platform URLs)
        // from the DB at runtime instead of build-time NEXT_PUBLIC_* bundle values.
        publicV1.MapPublicRuntimeConfig();
        // Hosted-checkout return page. The browser that comes back from the gateway may hold no learner session, so the page
        // cannot read the order through the signed-in endpoint. The signed prt token names exactly one quote, so this read can
        // only ever return that order's status - never another learner's - and it expires by itself.
        publicV1.MapGet("/billing/payment-status", async (
            [FromQuery] string? token,
            LearnerService service,
            IPaymentReturnTokenService returnTokens,
            CancellationToken ct) =>
        {
            var quoteId = returnTokens.Read(token);
            if (quoteId is null)
            {
                return Results.NotFound(new
                {
                    code = "payment_status_link_invalid",
                    message = "This payment status link is no longer valid. Open Billing to check your order.",
                });
            }

            return Results.Ok(await service.GetBillingPaymentStatusForQuoteAsync(quoteId, ct));
        });
        app.MapGet("/v1/billing/ai-packages", async (HttpContext http, LearnerService service) =>
        {
            // Package copy is admin-editable; no WebView or CDN may hold a stale list.
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await service.GetAiPackagesAsync());
        }).AllowAnonymous();
        app.MapGet("/v1/billing/content", async (LearnerService service, CancellationToken ct) => Results.Ok(await service.GetBillingContentAsync(ct))).AllowAnonymous();

        var participantV1 = app.MapGroup("/v1").RequireAuthorization("RulebookReader");
        participantV1.MapGet("/speaking/compliance", async (
            Microsoft.Extensions.Options.IOptions<OetLearner.Api.Configuration.SpeakingComplianceOptions> opts,
            OetLearner.Api.Services.Settings.IRuntimeSettingsProvider runtimeSettings,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var o = opts.Value;
            var approvedV11RetentionDays = await db.SpeakingSimulationV11OwnerApprovals
                .AsNoTracking()
                .Where(x => x.ApprovalKey == "retention_days"
                    && x.ScopeKey == "global"
                    && x.SpecVersion == SpeakingSimulationV11Contracts.SpecVersion
                    && x.RubricVersion == SpeakingSimulationV11Contracts.RubricVersion
                    && x.Status == SpeakingSimulationV11ApprovalStatus.Approved
                    && x.NumericValue.HasValue
                    && x.NumericValue.Value > 0)
                .OrderByDescending(x => x.ApprovedAt ?? x.UpdatedAt)
                .Select(x => x.NumericValue)
                .FirstOrDefaultAsync(ct);
            var v11RetentionDays = approvedV11RetentionDays is > 0
                ? (int)Math.Min((decimal)int.MaxValue, approvedV11RetentionDays.Value)
                : Math.Max(1, (await runtimeSettings.GetAsync(ct)).SpeakingCompliance.RetentionDaysDefault);

            return Results.Ok(new
            {
                consentText = o.ConsentText,
                consentVersion = SpeakingConsentVersions.Effective(o.CurrentConsentVersion),
                scoreDisclaimer = o.ScoreDisclaimer,
                audioRetentionDays = o.AudioRetentionDays,
                speakingSimulationV11RetentionDays = v11RetentionDays,
                speakingSimulationV11RetentionNotice =
                    $"For this AI simulation, original audio and transcript evidence are retained for up to {v11RetentionDays} days, then deleted according to the retention policy. A recording selected as an anonymised example for quality assurance and grader calibration is kept for up to {(int)OetLearner.Api.Services.Speaking.SpeakingGraderCalibrationService.CalibrationAudioRetention.TotalDays} days. You may request deletion sooner.",
            });
        });

        var v1 = app.MapGroup("/v1").RequireAuthorization("LearnerOnly");

        v1.MapGet("/me", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetMeAsync(http.UserId(), ct)));
        v1.MapPut("/me/avatar", async (HttpContext http, UpdateAvatarRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.UpdateAvatarAsync(http.UserId(), request, ct)));
        v1.MapGet("/me/bootstrap", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetBootstrapAsync(http.UserId(), ct)));
        v1.MapGet("/freeze", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetFreezeStatusAsync(http.UserId(), ct)));
        v1.MapPost("/freeze/request", async (HttpContext http, FreezeRequestRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.RequestFreezeAsync(http.UserId(), request, ct)));
        v1.MapPost("/freeze/{freezeId}/confirm", async (HttpContext http, string freezeId, LearnerService service, CancellationToken ct) => Results.Ok(await service.ConfirmFreezeAsync(http.UserId(), freezeId, ct)));
        v1.MapPost("/freeze/{freezeId}/cancel", async (HttpContext http, string freezeId, LearnerService service, CancellationToken ct) => Results.Ok(await service.CancelFreezeAsync(http.UserId(), freezeId, ct)));
        // "Resume My Subscriptions": the candidate ends their own running freeze at any time (idempotent).
        v1.MapPost("/freeze/{freezeId}/resume", async (HttpContext http, string freezeId, LearnerService service, CancellationToken ct) => Results.Ok(await service.ResumeFreezeAsync(http.UserId(), freezeId, ct)));
        // Settings > My Subscriptions & Packages: purchases, expiry clocks, credits, add-ons, history and the freeze state.
        v1.MapGet("/me/subscriptions/overview", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSubscriptionsOverviewAsync(http.UserId(), ct)));

        v1.MapGet("/reference/professions", async (LearnerService service, CancellationToken ct) => Results.Ok(await service.GetProfessionsAsync(ct)));
        v1.MapGet("/reference/subtests", async (LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSubtestsAsync(ct)));
        v1.MapGet("/reference/criteria", async ([FromQuery] string? subtest, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetCriteriaAsync(subtest, ct)));
        v1.MapGet("/reference/filters/{surface}", (string surface, LearnerService service) => Results.Ok(service.GetFilters(surface)));

        var onboarding = v1.MapGroup("/learner/onboarding");
        onboarding.MapGet("/state", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetOnboardingStateAsync(http.UserId(), ct)));
        onboarding.MapPost("/start", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.StartOnboardingAsync(http.UserId(), ct)));
        onboarding.MapPost("/complete", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.CompleteOnboardingAsync(http.UserId(), ct)));

        // Product-tour / onboarding-tour state. Rooted off `app` (not the LearnerOnly
        // `v1` group) and gated by RequireAuthorization() so EVERY authenticated role —
        // learner, expert/tutor, and admin — can persist its own guided tours.
        var tours = app.MapGroup("/v1/onboarding/tours").RequireAuthorization();
        tours.MapGet("/", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetTourStateAsync(http.UserId(), ct)));
        tours.MapPatch("/", async (HttpContext http, MarkTourRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.MarkTourAsync(http.UserId(), request, ct)));

        var goals = v1.MapGroup("/learner/goals");
        goals.MapGet("/", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetGoalsAsync(http.UserId(), ct)));
        goals.MapPatch("/", async (HttpContext http, PatchGoalsRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.PatchGoalsAsync(http.UserId(), request, ct)));
        goals.MapPost("/submit", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.SubmitGoalsAsync(http.UserId(), ct)));

        v1.MapGet("/settings", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSettingsAsync(http.UserId(), ct)));
        v1.MapGet("/settings/{section}", async (HttpContext http, string section, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSettingsSectionAsync(http.UserId(), section, ct)));
        v1.MapPatch("/settings/profile", async (HttpContext http, PatchSectionRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.PatchSettingsSectionAsync(http.UserId(), "profile", request, ct)));
        v1.MapPatch("/settings/goals", async (HttpContext http, PatchSectionRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.PatchSettingsSectionAsync(http.UserId(), "goals", request, ct)));
        v1.MapPatch("/settings/notifications", async (HttpContext http, PatchSectionRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.PatchSettingsSectionAsync(http.UserId(), "notifications", request, ct)));
        v1.MapPatch("/settings/privacy", async (HttpContext http, PatchSectionRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.PatchSettingsSectionAsync(http.UserId(), "privacy", request, ct)));
        v1.MapPatch("/settings/accessibility", async (HttpContext http, PatchSectionRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.PatchSettingsSectionAsync(http.UserId(), "accessibility", request, ct)));
        v1.MapPatch("/settings/audio", async (HttpContext http, PatchSectionRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.PatchSettingsSectionAsync(http.UserId(), "audio", request, ct)));
        v1.MapPatch("/settings/study", async (HttpContext http, PatchSectionRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.PatchSettingsSectionAsync(http.UserId(), "study", request, ct)));

        v1.MapGet("/learner/dashboard", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetDashboardAsync(http.UserId(), ct)));
        v1.MapGet("/study-plan", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetStudyPlanAsync(http.UserId(), ct)));
        v1.MapGet("/study-plan/summary", async (HttpContext http, OetLearner.Api.Services.Planner.IStudyPlanSummaryService summary, CancellationToken ct) => Results.Ok(await summary.GetAsync(http.UserId(), ct)));
        v1.MapPost("/study-plan/regenerate", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.RegenerateStudyPlanAsync(http.UserId(), ct)));
        v1.MapPost("/study-plan/items/{itemId}/complete", async (HttpContext http, string itemId, LearnerService service, CancellationToken ct) => Results.Ok(await service.CompleteStudyPlanItemAsync(http.UserId(), itemId, ct)));
        v1.MapPost("/study-plan/items/{itemId}/skip", async (HttpContext http, string itemId, LearnerService service, CancellationToken ct) => Results.Ok(await service.SkipStudyPlanItemAsync(http.UserId(), itemId, ct)));
        v1.MapPost("/study-plan/items/{itemId}/reset", async (HttpContext http, string itemId, LearnerService service, CancellationToken ct) => Results.Ok(await service.ResetStudyPlanItemAsync(http.UserId(), itemId, ct)));
        v1.MapPost("/study-plan/items/{itemId}/reschedule", async (HttpContext http, string itemId, StudyPlanRescheduleRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.RescheduleStudyPlanItemAsync(http.UserId(), itemId, request, ct)));
        v1.MapPost("/study-plan/items/{itemId}/swap", async (HttpContext http, string itemId, StudyPlanSwapRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.SwapStudyPlanItemAsync(http.UserId(), itemId, request, ct)));
        // /v1/readiness moved to dedicated ReadinessEndpoints.cs (full computation engine).
        v1.MapGet("/progress", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetProgressAsync(http.UserId(), ct)));
        v1.MapGet("/submissions", async (HttpContext http, [FromQuery] string? cursor, [FromQuery] int? limit, [FromQuery] string? subtest, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSubmissionsAsync(http.UserId(), cursor, limit, subtest, ct)));
        v1.MapGet("/submissions/compare", async (HttpContext http, [FromQuery] string? leftId, [FromQuery] string? rightId, LearnerService service, CancellationToken ct) => Results.Ok(await service.CompareSubmissionsAsync(http.UserId(), leftId, rightId, ct)));

        var writing = v1.MapGroup("/writing");
        writing.MapGet("/home", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetWritingHomeAsync(http.UserId(), ct)));
        writing.MapGet("/entitlement", async (
            HttpContext http,
            IWritingEntitlementService entitlement,
            OetLearner.Api.Services.FreePractice.IFreePracticeService freePractice,
            CancellationToken ct) =>
        {
            var userId = http.UserId();
            var result = await entitlement.CheckAsync(userId, ct);
            // Free Practice Campaign: a flag only (never a count) so the page does not describe a free start as a paid one.
            var promo = await freePractice.GetAvailabilityAsync(userId, OetLearner.Api.Services.FreePractice.FreePracticeSkills.Writing, "computer", ct);
            return Results.Ok(new
            {
                allowed = result.Allowed || promo.UnitAvailable,
                freePracticeAvailable = promo.UnitAvailable,
                tier = result.Tier,
                remaining = result.Remaining == int.MaxValue ? (int?)null : result.Remaining,
                limitPerWindow = result.LimitPerWindow == int.MaxValue ? (int?)null : result.LimitPerWindow,
                windowDays = result.WindowDays,
                resetAt = result.ResetAt,
                reason = result.Reason,
            });
        });
        writing.MapGet("/tasks", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetWritingTasksAsync(http.UserId(), ct)));
        writing.MapGet("/tasks/{contentId}", async (HttpContext http, string contentId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetWritingTaskAsync(http.UserId(), contentId, ct)));
        writing.MapPost("/attempts", async (HttpContext http, CreateAttemptRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.CreateWritingAttemptAsync(http.UserId(), request, ct)));
        writing.MapGet("/attempts/{attemptId}", async (HttpContext http, string attemptId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetWritingAttemptAsync(http.UserId(), attemptId, ct)));
        writing.MapGet("/attempts/{attemptId}/paper-assets", async (HttpContext http, string attemptId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetWritingPaperAssetsAsync(http.UserId(), attemptId, ct)));
        writing.MapPost("/attempts/{attemptId}/paper-assets", async (HttpContext http, string attemptId, WritingPaperAssetAttachRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.AttachWritingPaperAssetsAsync(http.UserId(), attemptId, request, ct)));
        writing.MapPatch("/attempts/{attemptId}/draft", async (HttpContext http, string attemptId, DraftUpdateRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.UpdateWritingDraftAsync(http.UserId(), attemptId, request, ct)));
        writing.MapPatch("/attempts/{attemptId}/heartbeat", async (HttpContext http, string attemptId, HeartbeatRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.HeartbeatWritingAttemptAsync(http.UserId(), attemptId, request, ct)));
        writing.MapPost("/attempts/{attemptId}/submit", async (HttpContext http, string attemptId, SubmitAttemptRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.SubmitWritingAttemptAsync(http.UserId(), attemptId, request, ct)));
        writing.MapGet("/evaluations/{evaluationId}/summary", async (HttpContext http, string evaluationId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetWritingEvaluationSummaryAsync(http.UserId(), evaluationId, ct)));
        writing.MapGet("/evaluations/{evaluationId}/feedback", async (HttpContext http, string evaluationId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetWritingFeedbackAsync(http.UserId(), evaluationId, ct)));
        writing.MapGet("/revisions/{attemptId}", async (HttpContext http, string attemptId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetWritingRevisionAsync(http.UserId(), attemptId, ct)));
        writing.MapPost("/revisions/{attemptId}/submit", async (HttpContext http, string attemptId, RevisionSubmitRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.SubmitWritingRevisionAsync(http.UserId(), attemptId, request, ct)));
        writing.MapGet("/content/{contentId}/model-answer", async (HttpContext http, string contentId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetWritingModelAnswerAsync(http.UserId(), contentId, ct)));

        var speaking = v1.MapGroup("/speaking");
        speaking.MapGet("/home", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSpeakingHomeAsync(http.UserId(), ct)));
        speaking.MapGet("/tasks", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSpeakingTasksAsync(http.UserId(), ct)));
        speaking.MapGet("/tasks/{contentId}", async (HttpContext http, string contentId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetLegacyFreeSpeakingTaskAsync(http.UserId(), contentId, ct)));
        speaking.MapPost("/attempts", async (HttpContext http, CreateAttemptRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.CreateSpeakingAttemptAsync(http.UserId(), request, ct)));
        speaking.MapGet("/attempts/{attemptId}", async (HttpContext http, string attemptId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSpeakingAttemptAsync(http.UserId(), attemptId, ct)));
        speaking.MapPost("/attempts/{attemptId}/audio/upload-session", async (HttpContext http, string attemptId, LearnerService service, CancellationToken ct, [FromQuery] string? contentId, [FromQuery] string? mockSessionId) => Results.Ok(await service.CreateSpeakingUploadSessionAsync(http.UserId(), attemptId, contentId, mockSessionId, ct)));
        speaking.MapPut("/upload-sessions/{uploadSessionId}/content", async (HttpContext http, string uploadSessionId, LearnerService service, CancellationToken ct) => Results.Ok(await service.UploadSpeakingAudioAsync(http.UserId(), uploadSessionId, http.Request.Body, http.Request.ContentType, ct)));
        speaking.MapPost("/attempts/{attemptId}/audio/complete", async (HttpContext http, string attemptId, UploadCompleteRequest request, LearnerService service, CancellationToken ct, [FromQuery] string? contentId, [FromQuery] string? mockSessionId) => Results.Ok(await service.CompleteSpeakingUploadAsync(http.UserId(), attemptId, request, contentId, mockSessionId, ct)));
        speaking.MapPatch("/attempts/{attemptId}/heartbeat", async (HttpContext http, string attemptId, HeartbeatRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.HeartbeatSpeakingAttemptAsync(http.UserId(), attemptId, request, ct)));
        speaking.MapPost("/attempts/{attemptId}/submit", async (HttpContext http, string attemptId, LearnerService service, CancellationToken ct, [FromQuery] string? contentId, [FromQuery] string? mockSessionId) => Results.Ok(await service.SubmitSpeakingAttemptAsync(http.UserId(), attemptId, contentId, mockSessionId, ct)));
        // P0 (22 Sep 2026): re-run a failed evaluation (e.g. a transient
        // AI-budget/provider blip) without re-recording. See
        // LearnerService.RetrySpeakingEvaluationAsync's doc comment.
        speaking.MapPost("/attempts/{attemptId}/retry-evaluation", async (HttpContext http, string attemptId, LearnerService service, CancellationToken ct) => Results.Ok(await service.RetrySpeakingEvaluationAsync(http.UserId(), attemptId, ct)));
        speaking.MapGet("/attempts/{attemptId}/processing", async (HttpContext http, string attemptId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSpeakingProcessingAsync(http.UserId(), attemptId, ct)));
        speaking.MapGet("/evaluations/{evaluationId}/summary", async (HttpContext http, string evaluationId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSpeakingEvaluationSummaryAsync(http.UserId(), evaluationId, ct)));
        speaking.MapGet("/evaluations/{evaluationId}/review", async (HttpContext http, string evaluationId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetSpeakingReviewAsync(http.UserId(), evaluationId, ct)));
        speaking.MapGet("/evaluations/{evaluationId}/audio", async (HttpContext http, string evaluationId, LearnerService service, CancellationToken ct) =>
        {
            var file = await service.GetSpeakingEvaluationAudioAsync(http.UserId(), evaluationId, ct);
            return Results.File(file.Stream, file.ContentType, enableRangeProcessing: true);
        });
        // Wave 3 of docs/SPEAKING-MODULE-PLAN.md - speaking mock sets
        // (two role-plays attempted as one mock). The free-tier rolling
        // 7-day cap is enforced server-side by StartSpeakingMockSetAsync.
        speaking.MapGet("/mock-sets", async (HttpContext http, LearnerService service, CancellationToken ct) =>
            Results.Ok(await service.ListSpeakingMockSetsAsync(http.UserId(), ct)));
        speaking.MapPost("/mock-sets/{mockSetId}/start", async (HttpContext http, string mockSetId, StartSpeakingMockSetRequest? body, LearnerService service, CancellationToken ct) =>
            Results.Ok(await service.StartSpeakingMockSetAsync(http.UserId(), mockSetId, body?.Mode ?? "exam", ct)));
        speaking.MapGet("/mock-sessions/{sessionId}", async (HttpContext http, string sessionId, LearnerService service, CancellationToken ct) =>
            Results.Ok(await service.GetSpeakingMockSessionAsync(http.UserId(), sessionId, ct)));
        // DEPRECATED (2026-06-11 Speaking rebuild): the two-role-play mock
        // "bridge" handoff is gone. The new two-card exam (Intro → Card A →
        // Card B, /v1/speaking/exams) has NO bridge — Card A auto-closes after
        // 8 minutes and Card B auto-reveals. These endpoints return 410 Gone;
        // the underlying LearnerService.*BridgeAsync methods are retained only
        // for reading legacy mock sessions. The student-facing path is the new
        // exam flow (see SpeakingExamEndpoints).
        static IResult BridgeGone() => new ApiErrorResult(410, "speaking_bridge_removed", "The mock bridge step has been removed. Speaking exams now run as two auto-advancing cards (Card A → Card B). Start a Speaking exam instead.");
        speaking.MapPost("/mock-sessions/{sessionId}/bridge/start", (string sessionId) => BridgeGone());
        speaking.MapPost("/mock-sessions/{sessionId}/bridge/finish", (string sessionId) => BridgeGone());
        // P5 - explicit aggregate trigger for the results page. Returns the
        // combined Speaking band + per-criterion averages; idempotent.
        speaking.MapPost("/mock-sessions/{sessionId}/aggregate", async (HttpContext http, string sessionId, LearnerService service, CancellationToken ct) =>
            Results.Ok(await service.AggregateAsync(http.UserId(), sessionId, ct)));

        // The former text ConversationHub self-practice route is retired.
        // Speaking AI sessions must use the typed native realtime voice flow.
        speaking.MapPost("/tasks/{contentId}/self-practice", (string contentId) => Results.Json(new
        {
            code = "live_voice_required",
            message = "Speaking AI practice now uses the native realtime live voice role-play.",
            redirectPath = $"/speaking/roleplay/{Uri.EscapeDataString(contentId)}",
        }, statusCode: StatusCodes.Status410Gone));

        // Wave 6 of docs/SPEAKING-MODULE-PLAN.md - speaking drills bank.
        // Filterable by drill kind / profession / criterion focus.
        speaking.MapGet("/drills", async (
            HttpContext http,
            string? kind, string? profession, string? criterion,
            LearnerService service, CancellationToken ct) =>
            Results.Ok(await service.ListSpeakingDrillsAsync(http.UserId(), kind, profession, criterion, ct)));

        var reading = v1.MapGroup("/reading");
        reading.MapGet("/home", () => ReadingLegacyGone("/v1/reading-papers/home"));
        reading.MapGet("/tasks/{contentId}", (string contentId) => ReadingLegacyGone($"/v1/reading-papers/papers/{Uri.EscapeDataString(contentId)}/structure"));
        reading.MapPost("/attempts", () => ReadingLegacyGone("/v1/reading-papers/papers/{paperId}/attempts"));
        reading.MapGet("/attempts/{attemptId}", () => ReadingLegacyGone("/v1/reading-papers/attempts/{attemptId}"));
        reading.MapPatch("/attempts/{attemptId}/answers", () => ReadingLegacyGone("/v1/reading-papers/attempts/{attemptId}/answers/{questionId}"));
        reading.MapPatch("/attempts/{attemptId}/heartbeat", () => ReadingLegacyGone(null));
        reading.MapPost("/attempts/{attemptId}/submit", () => ReadingLegacyGone("/v1/reading-papers/attempts/{attemptId}/submit"));
        reading.MapGet("/evaluations/{evaluationId}", () => ReadingLegacyGone("/v1/reading-papers/attempts/{attemptId}/review"));

        var listening = v1.MapGroup("/listening");
        listening.MapGet("/home", async (HttpContext http, ListeningLearnerService service, CancellationToken ct) => Results.Ok(await service.GetHomeAsync(http.UserId(), ct)));
        listening.MapGet("/tasks/{contentId}", async (string contentId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetListeningTaskAsync(contentId, ct)));
        listening.MapPost("/attempts", async (HttpContext http, CreateAttemptRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.CreateListeningAttemptAsync(http.UserId(), request, ct)));
        listening.MapGet("/attempts/{attemptId}", async (HttpContext http, string attemptId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetListeningAttemptAsync(http.UserId(), attemptId, ct)));
        listening.MapPatch("/attempts/{attemptId}/answers", async (HttpContext http, string attemptId, AnswersUpdateRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.UpdateListeningAnswersAsync(http.UserId(), attemptId, request, ct)));
        listening.MapPatch("/attempts/{attemptId}/heartbeat", async (HttpContext http, string attemptId, HeartbeatRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.HeartbeatListeningAttemptAsync(http.UserId(), attemptId, request, ct)));
        listening.MapPost("/attempts/{attemptId}/submit", async (HttpContext http, string attemptId, LearnerService service, CancellationToken ct) => Results.Ok(await service.SubmitListeningAttemptAsync(http.UserId(), attemptId, ct)));
        listening.MapGet("/evaluations/{evaluationId}", async (HttpContext http, string evaluationId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetListeningEvaluationAsync(http.UserId(), evaluationId, ct)));
        listening.MapGet("/drills/{drillId}", async (string drillId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetListeningDrillAsync(drillId, ct)));

        v1.MapGet("/mocks", async (HttpContext http, MockService service, CancellationToken ct) => Results.Ok(await service.GetMocksAsync(http.UserId(), ct)));
        v1.MapGet("/mocks/options", async (HttpContext http, MockService service, CancellationToken ct) => Results.Ok(await service.GetMockOptionsAsync(http.UserId(), ct)));
        v1.MapPost("/mock-attempts", async (HttpContext http, MockAttemptCreateRequest request, MockService service, CancellationToken ct) => Results.Ok(await service.CreateMockAttemptAsync(http.UserId(), request, ct)));
        v1.MapGet("/mock-attempts/{mockAttemptId}", async (HttpContext http, string mockAttemptId, MockService service, CancellationToken ct) => Results.Ok(await service.GetMockAttemptAsync(http.UserId(), mockAttemptId, ct)));
        v1.MapPost("/mock-attempts/{mockAttemptId}/sections/{sectionId}/start", async (HttpContext http, string mockAttemptId, string sectionId, MockSectionStartRequest request, MockService service, CancellationToken ct) => Results.Ok(await service.StartMockSectionAsync(http.UserId(), mockAttemptId, sectionId, request, ct)));
        v1.MapPost("/mock-attempts/{mockAttemptId}/sections/{sectionId}/complete", async (HttpContext http, string mockAttemptId, string sectionId, MockSectionCompleteRequest request, MockService service, CancellationToken ct) => Results.Ok(await service.CompleteMockSectionAsync(http.UserId(), mockAttemptId, sectionId, request, ct)));
        v1.MapPost("/mock-attempts/{mockAttemptId}/submit", async (HttpContext http, string mockAttemptId, MockService service, CancellationToken ct) => Results.Ok(await service.SubmitMockAttemptAsync(http.UserId(), mockAttemptId, ct)));
        v1.MapPost("/mock-attempts/{mockAttemptId}/cancel", async (HttpContext http, string mockAttemptId, MockService service, CancellationToken ct) => Results.Ok(await service.CancelMockAttemptAsync(http.UserId(), mockAttemptId, ct)));
        v1.MapPost("/mock-attempts/{mockAttemptId}/proctoring-events", async (HttpContext http, string mockAttemptId, MockProctoringEventBatchRequest request, MockService service, CancellationToken ct) => Results.Ok(await service.RecordProctoringEventsAsync(http.UserId(), mockAttemptId, request, ct)));
        v1.MapGet("/mock-reports/{reportId}", async (HttpContext http, string reportId, MockService service, CancellationToken ct) => Results.Ok(await service.GetMockReportAsync(http.UserId(), reportId, ct)));

        // Mocks V2 Wave 4 — booking
        v1.MapGet("/mock-bookings", async (HttpContext http, MockBookingService bookings, CancellationToken ct) => Results.Ok(await bookings.ListForUserAsync(http.UserId(), ct)));
        v1.MapGet("/mock-bookings/{bookingId}", async (HttpContext http, string bookingId, MockBookingService bookings, CancellationToken ct) => Results.Ok(await bookings.GetForUserAsync(http.UserId(), bookingId, ct)));
        v1.MapPost("/mock-bookings", async (HttpContext http, MockBookingCreateRequest request, MockBookingService bookings, CancellationToken ct) => Results.Ok(await bookings.CreateAsync(http.UserId(), request, ct)));
        v1.MapPatch("/mock-bookings/{bookingId}/reschedule", async (HttpContext http, string bookingId, MockBookingRescheduleRequest request, MockBookingService bookings, CancellationToken ct) => Results.Ok(await bookings.RescheduleAsync(http.UserId(), bookingId, request, ct)));
        v1.MapPatch("/mock-bookings/{bookingId}", async (HttpContext http, string bookingId, MockBookingUpdateRequest request, MockService service, CancellationToken ct) => Results.Ok(await service.UpdateMockBookingAsync(http.UserId(), bookingId, request, ct)));
        v1.MapPost("/mock-bookings/{bookingId}/cancel", async (HttpContext http, string bookingId, MockBookingService bookings, CancellationToken ct) => Results.Ok(await bookings.CancelAsync(http.UserId(), bookingId, ct)));
        // Mocks V2 Wave 6 — live-room state transitions (audio-only Speaking room).
        v1.MapPost("/mock-bookings/{bookingId}/live-room/transition", async (HttpContext http, string bookingId, LiveRoomTransitionRequest request, MockBookingService bookings, CancellationToken ct) => Results.Ok(await bookings.TransitionLiveRoomAsync(http.UserId(), ApplicationUserRoles.Learner, isAdmin: false, bookingId, request, ct)));
        // Mocks V2 Wave 6 — chunked audio capture from the learner browser.
        // Body is the raw audio chunk; Content-Type carries the mime type.
        // ConsentToRecording must be true on the booking; rejected otherwise.
        // Rate-limited per user (PerUserWrite) so a malicious client cannot
        // spam empty-chunk POSTs and force a DB write per request. Per-chunk
        // size is capped to MaxChunkBytes (8 MiB) inside the service AND at
        // the endpoint via RequestSizeLimit so oversized requests are
        // rejected at the boundary, not after a partial read.
        v1.MapPost("/mock-bookings/{bookingId}/recording-chunk", async (HttpContext http, string bookingId, [FromQuery] int part, MockBookingRecordingService recordings, CancellationToken ct) =>
        {
            // Phase 2 hardening (May 2026) — optional client-supplied
            // SHA-256 over the raw chunk bytes. When present the service
            // verifies it against the bytes it actually receives; absence
            // is tolerated for back-compat with older clients but the
            // monotonic sequence check still runs unconditionally.
            var clientSha256 = http.Request.Headers["X-Chunk-Sha256"].ToString();
            var result = await recordings.AppendChunkAsync(http.UserId(), bookingId, part, http.Request.ContentType, http.Request.Body, clientSha256, ct);
            return Results.Ok(result);
        })
            .WithMetadata(new RequestSizeLimitAttribute(MockBookingRecordingService.MaxChunkBytes + 64L * 1024))
            .RequireRateLimiting("PerUserWrite");
        v1.MapPost("/mock-bookings/{bookingId}/recording/finalize", async (HttpContext http, string bookingId, MockBookingRecordingFinalizeRequest? request, MockBookingRecordingService recordings, CancellationToken ct) =>
            Results.Ok(await recordings.FinalizeAsync(http.UserId(), bookingId, request?.DurationMs, ct)))
            .RequireRateLimiting("PerUserWrite");

        // Mocks V2 Wave 5 — 7-day remediation plan from MockReport
        v1.MapGet("/mocks/remediation-plan", async (HttpContext http, RemediationPlanService plan, CancellationToken ct) => Results.Ok(await plan.GetActivePlanAsync(http.UserId(), ct)));
        v1.MapPost("/mocks/reports/{reportId}/remediation-plan/generate", async (HttpContext http, string reportId, RemediationPlanService plan, CancellationToken ct) => Results.Ok(await plan.GenerateFromReportAsync(http.UserId(), reportId, ct)));
        v1.MapPatch("/remediation-tasks/{taskId}/complete", async (HttpContext http, string taskId, RemediationPlanService plan, CancellationToken ct) => Results.Ok(await plan.CompleteTaskAsync(http.UserId(), taskId, ct)));

        v1.MapPost("/mocks/leak-report", async (HttpContext http, MockLeakReportRequest request, MockService service, CancellationToken ct) => Results.Ok(await service.ReportMockLeakAsync(http.UserId(), request, ct)));
        var reviews = v1.MapGroup("/reviews");
        reviews.MapGet("/", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetReviewsAsync(http.UserId(), ct)));
        reviews.MapGet("/eligibility", async (HttpContext http, [FromQuery] string? attemptId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetReviewEligibilityAsync(http.UserId(), attemptId, ct)));
        reviews.MapPost("/requests", async (HttpContext http, ReviewRequestCreateRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.CreateReviewRequestAsync(http.UserId(), request, ct)));
        reviews.MapGet("/requests/{reviewRequestId}", async (HttpContext http, string reviewRequestId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetReviewRequestAsync(http.UserId(), reviewRequestId, ct)));
        reviews.MapGet("/requests/{reviewRequestId}/result", async (HttpContext http, string reviewRequestId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetReviewResultAsync(http.UserId(), reviewRequestId, ct)));
        reviews.MapGet("/requests/{reviewRequestId}/voice-notes", async (HttpContext http, string reviewRequestId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetReviewVoiceNotesAsync(http.UserId(), reviewRequestId, ct)));

        var billing = v1.MapGroup("/billing");
        billing.MapLearnerNativeIapEndpoints();
        billing.MapGet("/summary", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetBillingSummaryAsync(http.UserId(), ct)));
        billing.MapGet("/plans", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetBillingPlansAsync(http.UserId(), ct)));
        billing.MapGet("/change-preview", async (HttpContext http, [FromQuery] string targetPlanId, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetBillingChangePreviewAsync(http.UserId(), targetPlanId, ct)));
        billing.MapGet("/quote", async (HttpContext http,
            [FromQuery] string productType,
            [FromQuery] int quantity,
            [FromQuery] string? priceId,
            [FromQuery] string? couponCode,
            [FromQuery] string? addOnCodes,
            [FromQuery] string? parentSubscriptionId,
            [FromQuery] string? beneficiaryName,
            [FromQuery] string? beneficiaryEmail,
            [FromQuery] string? beneficiaryNote,
            [FromQuery] string? offer,
            LearnerService service,
            CancellationToken ct)
            => Results.Ok(await service.GetBillingQuoteAsync(http.UserId(), new BillingQuoteRequest(
                productType,
                quantity,
                priceId,
                couponCode,
                string.IsNullOrWhiteSpace(addOnCodes)
                    ? null
                    : addOnCodes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
                parentSubscriptionId,
                string.IsNullOrWhiteSpace(beneficiaryName) && string.IsNullOrWhiteSpace(beneficiaryEmail)
                    ? null
                    : new CartBeneficiaryInput(beneficiaryName, beneficiaryEmail, beneficiaryNote),
                Offer: offer), ct)));
        // The same quote as a POST: an order for another candidate carries that person's name and e-mail, which never go in a URL.
        billing.MapPost("/quote", async (HttpContext http, [FromBody] BillingQuoteRequest request, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingQuoteAsync(http.UserId(), request, ct)));
        billing.MapGet("/payment-status", async (HttpContext http,
            [FromQuery] string? quoteId,
            [FromQuery] string? sessionId,
            LearnerService service,
            CancellationToken ct)
            => Results.Ok(await service.GetBillingPaymentStatusAsync(http.UserId(), quoteId, sessionId, ct)));
        billing.MapGet("/invoices", async (HttpContext http, [FromQuery] string? cursor, [FromQuery] int? limit, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetInvoicesAsync(http.UserId(), cursor, limit, ct)));
        billing.MapGet("/invoices/{invoiceId}/download", async (HttpContext http, string invoiceId, LearnerService service, CancellationToken ct) =>
        {
            var file = await service.GetInvoiceDownloadAsync(http.UserId(), invoiceId, ct);
            return Results.File(file.Stream, file.ContentType, fileDownloadName: file.FileName);
        });
        billing.MapGet("/review-options", (LearnerService service) => Results.Ok(service.GetReviewOptions()));
        billing.MapGet("/extras", async (LearnerService service) => Results.Ok(await service.GetBillingExtrasAsync()));
        billing.MapPost("/checkout-sessions", async (HttpContext http, CheckoutSessionCreateRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.CreateCheckoutSessionAsync(http.UserId(), request, ct)))
            .RequireRateLimiting("PerUserWrite");
        // PayPal Expanded checkout: the browser SDK's onApprove posts the approved order id
        // here to capture + fulfil synchronously (the webhook is a backstop). Owner-scoped,
        // idempotent. Serves plan/add-on checkouts AND wallet top-ups (same PaymentTransaction).
        billing.MapPost("/checkout-sessions/{orderId}/capture", async (HttpContext http, string orderId, LearnerService service, CancellationToken ct) => Results.Ok(await service.FulfillCapturedOrderAsync("paypal", http.UserId(), orderId, ct)))
            .RequireRateLimiting("PerUserWrite");
        billing.MapPost("/cancel", async (HttpContext http, [FromQuery] bool immediate, LearnerService service, CancellationToken ct) => Results.Ok(await service.CancelOwnSubscriptionAsync(http.UserId(), immediate, ct)))
            .RequireRateLimiting("PerUserWrite");
        billing.MapPost("/reactivate", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.ReactivateOwnSubscriptionAsync(http.UserId(), ct)))
            .RequireRateLimiting("PerUserWrite");

        // Engagement endpoints
        v1.MapGet("/learner/engagement", async (HttpContext http, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetEngagementAsync(http.UserId(), ct)));

        // Wallet endpoints
        billing.MapGet("/wallet/transactions", async (HttpContext http, [FromQuery] int? limit, LearnerService service, CancellationToken ct) => Results.Ok(await service.GetWalletTransactionsAsync(http.UserId(), limit ?? 20, ct)));
        billing.MapPost("/wallet/top-up", async (HttpContext http, WalletTopUpRequest request, LearnerService service, CancellationToken ct) => Results.Ok(await service.CreateWalletTopUpAsync(http.UserId(), request, ct)))
            .RequireRateLimiting("PerUserWrite");
        billing.MapGet("/wallet/top-up-tiers", (LearnerService service) => Results.Ok(service.GetWalletTopUpTiers()));

        // Configured + admin-enabled payment gateways. Lets the frontend offer only
        // the gateways that can actually create a checkout session, so a learner
        // never picks an option that would fail with a server error.
        // ?region=global|egypt returns exactly that region's list (its own order and MAIN gateway, the
        // first entry). Without it the caller is an older client: the detected region's list, with the
        // Global gateways first for an Egypt-detected learner (the previous behaviour).
        billing.MapGet("/payment-gateways", async (
            HttpContext http,
            LearnerDbContext db,
            IRegionDetector regionDetector,
            IPaymentGatewayCatalog catalog,
            [FromQuery] string? region,
            CancellationToken ct) =>
        {
            IReadOnlyList<LearnerPaymentMethodDto> methods;
            string effectiveRegion;
            if (!string.IsNullOrWhiteSpace(region))
            {
                effectiveRegion = string.Equals(region.Trim(), PaymentGatewayRegions.Egypt, StringComparison.OrdinalIgnoreCase)
                    ? PaymentGatewayRegions.Egypt
                    : PaymentGatewayRegions.Global;
                methods = await catalog.ListLearnerMethodsAsync(effectiveRegion, ct);
            }
            else
            {
                var account = await db.AccountsForUser(http.UserId()).AsNoTracking()
                    .FirstOrDefaultAsync(ct);
                var detection = regionDetector.Detect(
                    http, account?.Country, account?.PreferredRegion, account?.PreferredCurrency);
                effectiveRegion = string.Equals(detection.Region, BillingRegions.Egypt, StringComparison.OrdinalIgnoreCase)
                    ? PaymentGatewayRegions.Egypt
                    : PaymentGatewayRegions.Global;

                methods = await catalog.ListLearnerMethodsAsync(PaymentGatewayRegions.Global, ct);
                if (effectiveRegion == PaymentGatewayRegions.Egypt)
                {
                    var known = methods.Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var egypt = await catalog.ListLearnerMethodsAsync(PaymentGatewayRegions.Egypt, ct);
                    methods = methods
                        .Concat(egypt.Where(m => !known.Contains(m.Name)).Select(m => m with { Badge = null, Recommended = false }))
                        .ToList();
                }
            }

            return Results.Ok(new
            {
                region = effectiveRegion,
                defaultGateway = methods.FirstOrDefault()?.Name,
                gateways = methods.Select(m => m.Name).ToList(),
                methods = methods.Select(m => new
                {
                    name = m.Name,
                    label = m.Label,
                    iconName = m.IconName,
                    mode = m.Mode,
                    badge = m.Badge,
                    recommended = m.Recommended,
                    region = m.Region,
                }).ToList(),
            });
        });

        // PayPal Expanded (embedded) checkout config for the browser SDK. Exposes ONLY the
        // public client id (never the secret), the transaction currency, the SDK components,
        // the environment, and whether embedded Advanced Card Fields may render. When no
        // client id is configured the embedded UI is disabled and the client falls back to
        // the redirect flow.
        billing.MapGet("/paypal/client-config", async (
            IRuntimeSettingsProvider runtimeSettings,
            IOptions<BillingOptions> billingOptions,
            CancellationToken ct) =>
        {
            var settings = (await runtimeSettings.GetAsync(ct)).Billing;
            var options = billingOptions.Value;
            var clientId = settings.PayPalClientId;
            var enabled = !string.IsNullOrWhiteSpace(clientId);
            return Results.Ok(new
            {
                enabled,
                clientId = enabled ? clientId : null,
                currency = string.IsNullOrWhiteSpace(options.DefaultCurrency) ? "GBP" : options.DefaultCurrency,
                intent = "capture",
                components = "buttons,card-fields",
                // Read the EFFECTIVE (admin-overridable) sandbox flag, not the env default,
                // so this label matches the host the gateway actually calls.
                environment = settings.PayPalUseSandbox ? "sandbox" : "live",
                advancedCardsEnabled = enabled && settings.PayPalAdvancedCardsEnabled,
            });
        });

        // Payment webhook endpoints (no auth required).
        // PAY-02/PAY-03 guard (audit §4.9): these endpoints are DELIBERATELY
        // unthrottled — payment providers retry delivery from rotating IPs and
        // any rate limit here causes missed fulfilment. Do NOT add
        // RequireRateLimiting to this group. Compensating controls: signature
        // verification at ingestion, replay window, and idempotent event dedup.
        var webhooks = app.MapGroup("/v1/payment/webhooks").AllowAnonymous();

        // One status contract for every gateway:
        //   400 — the delivery was refused at ingestion (bad/missing signature,
        //         unconfigured gateway, unparseable body, provider says unpaid).
        //   5xx — accepted and verified, but local fulfilment failed and is still
        //         retryable; per docs/BILLING.md §6.2 this is what asks the provider
        //         to redeliver with backoff. Answering 200 here (the old behaviour)
        //         told the provider "handled" for an order we had NOT fulfilled, so
        //         it never came back and only an admin Retry could recover it.
        //   200 — handled, duplicate, deliberately ignored, or dead-lettered
        //         (terminal: redelivery cannot help and a retry storm would be worse).
        static IResult WebhookOutcomeResult(object outcome)
        {
            if (LearnerService.IsRejectedWebhookOutcome(outcome))
            {
                return Results.StatusCode(StatusCodes.Status400BadRequest);
            }

            return LearnerService.IsRetryableWebhookOutcome(outcome)
                ? Results.Json(outcome, statusCode: StatusCodes.Status503ServiceUnavailable)
                : Results.Ok(outcome);
        }

        webhooks.MapPost("/stripe", async (HttpContext http, LearnerService service, CancellationToken ct) =>
        {
            var payload = await new StreamReader(http.Request.Body).ReadToEndAsync(ct);
            var headers = http.Request.Headers.ToDictionary(
                header => header.Key,
                header => header.Value.ToString(),
                StringComparer.OrdinalIgnoreCase);
            var outcome = await service.HandleStripeWebhookAsync(payload, headers, ct);
            return WebhookOutcomeResult(outcome);
        });
        webhooks.MapPost("/paypal", async (HttpContext http, LearnerService service, CancellationToken ct) =>
        {
            var payload = await new StreamReader(http.Request.Body).ReadToEndAsync(ct);
            var headers = http.Request.Headers.ToDictionary(
                header => header.Key,
                header => header.Value.ToString(),
                StringComparer.OrdinalIgnoreCase);
            var outcome = await service.HandlePayPalWebhookAsync(payload, headers, ct);
            return WebhookOutcomeResult(outcome);
        });

        // Regional gateways — same raw-body → verify → idempotent-fulfil contract as
        // Stripe/PayPal. Dormant until an admin configures the gateway's credentials
        // (the learner availability endpoint only advertises configured gateways).
        async Task<IResult> HandleGatewayWebhook(
            HttpContext http,
            Func<string, IReadOnlyDictionary<string, string>, CancellationToken, Task<object>> handler,
            CancellationToken ct)
        {
            var payload = await new StreamReader(http.Request.Body).ReadToEndAsync(ct);
            var headers = http.Request.Headers.ToDictionary(
                header => header.Key,
                header => header.Value.ToString(),
                StringComparer.OrdinalIgnoreCase);
            var outcome = await handler(payload, headers, ct);
            return WebhookOutcomeResult(outcome);
        }

        webhooks.MapPost("/checkoutcom", (HttpContext http, LearnerService service, CancellationToken ct) =>
            HandleGatewayWebhook(http, service.HandleCheckoutComWebhookAsync, ct));
        webhooks.MapPost("/paymob", (HttpContext http, LearnerService service, CancellationToken ct) =>
            HandleGatewayWebhook(http, service.HandlePaymobWebhookAsync, ct));
        webhooks.MapPost("/paytabs", (HttpContext http, LearnerService service, CancellationToken ct) =>
            HandleGatewayWebhook(http, service.HandlePayTabsWebhookAsync, ct));

        // EasyKash callback. Unlike the other gateways, EasyKash's server-to-server
        // callback is delivered as a GET (fields as query params) per EasyKash's
        // integration guidance — but we also accept POST (JSON or form) defensively.
        // Either way we normalise the EasyKash fields into a canonical JSON object
        // and run the same verify → idempotent-fulfil contract.
        async Task<IResult> HandleFieldCallback(
            HttpContext http,
            Func<string, IReadOnlyDictionary<string, string>, CancellationToken, Task<object>> handler,
            CancellationToken ct)
        {
            var fields = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var kv in http.Request.Query)
            {
                fields[kv.Key] = kv.Value.ToString();
            }

            if (HttpMethods.IsPost(http.Request.Method))
            {
                if (http.Request.HasFormContentType)
                {
                    var form = await http.Request.ReadFormAsync(ct);
                    foreach (var kv in form) fields[kv.Key] = kv.Value.ToString();
                }
                else
                {
                    var body = await new StreamReader(http.Request.Body).ReadToEndAsync(ct);
                    if (!string.IsNullOrWhiteSpace(body))
                    {
                        try
                        {
                            using var bodyDoc = JsonDocument.Parse(body);
                            if (bodyDoc.RootElement.ValueKind == JsonValueKind.Object)
                            {
                                foreach (var p in bodyDoc.RootElement.EnumerateObject())
                                {
                                    fields[p.Name] = p.Value.ValueKind == JsonValueKind.String
                                        ? p.Value.GetString() ?? string.Empty
                                        : p.Value.GetRawText();
                                }
                            }
                        }
                        catch (JsonException) { /* keep whatever the query string provided */ }
                    }
                }
            }

            var payloadJson = JsonSerializer.Serialize(fields);
            var headers = http.Request.Headers.ToDictionary(
                header => header.Key,
                header => header.Value.ToString(),
                StringComparer.OrdinalIgnoreCase);
            var outcome = await handler(payloadJson, headers, ct);
            return WebhookOutcomeResult(outcome);
        }

        webhooks.MapMethods("/easykash", new[] { "GET", "POST" }, (HttpContext http, LearnerService service, CancellationToken ct)
            => HandleFieldCallback(http, service.HandleEasyKashWebhookAsync, ct));
        webhooks.MapPost("/whop", (HttpContext http, LearnerService service, CancellationToken ct) =>
            HandleGatewayWebhook(http, service.HandleWhopWebhookAsync, ct));
        webhooks.MapMethods("/fawaterak", new[] { "GET", "POST" }, (HttpContext http, LearnerService service, CancellationToken ct)
            => HandleFieldCallback(http, service.HandleFawaterakWebhookAsync, ct));

        // Exam family reference
        v1.MapGet("/reference/exam-families", async (LearnerService service, CancellationToken ct) => Results.Ok(await service.GetExamFamiliesAsync(ct)));

        // The one performance picture (per-sub-test results, evidence status, Daily Learning Streak, weekly recommendation):
        // read by the Dashboard summary and the Progress page. Computed live on every read; never cached.
        v1.MapGet("/me/performance", async (HttpContext http, string? tz, OetLearner.Api.Services.Performance.ILearnerPerformanceService performance, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await performance.GetAsync(http.UserId(), tz, ct));
        });

        // The three live-catalogue practice products for the dashboard offer card, filtered by ownership and unlimited entitlement.
        v1.MapGet("/me/practice-offers", async (HttpContext http, OetLearner.Api.Services.Performance.IPracticeOffersService offers, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await offers.GetAsync(http.UserId(), ct));
        });

        // Streak freeze
        v1.MapPost("/learner/engagement/streak-freeze", async (HttpContext http, EngagementService engagement, CancellationToken ct) =>
        {
            var result = await engagement.UseStreakFreezeAsync(http.UserId(), ct);
            return Results.Ok(new { applied = result, message = result ? "Streak freeze applied." : "No streak freeze needed or available." });
        });

        // ── Score Guarantee ─────────────────────────────

        v1.MapGet("/learner/score-guarantee", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetScoreGuaranteeAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        v1.MapPost("/learner/score-guarantee/activate", async (HttpContext http, ScoreGuaranteeActivateRequest request, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.ActivateScoreGuaranteeAsync(http.UserId(), request, ct)))
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUserWrite");

        v1.MapPost("/learner/score-guarantee/claim", async (HttpContext http, ScoreGuaranteeClaimRequest request, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.SubmitScoreGuaranteeClaimAsync(http.UserId(), request, ct)))
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUserWrite");

        // ── Score Cross-Reference Calculator ────────────

        v1.MapGet("/reference/score-equivalences", async (LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetScoreEquivalencesAsync(ct)));

        // ── Study Commitment ────────────────────────────

        v1.MapGet("/learner/study-commitment", async (HttpContext http, GamificationService gamification, CancellationToken ct)
            => Results.Ok(await gamification.GetStudyCommitmentAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        v1.MapPost("/learner/study-commitment", async (HttpContext http, StudyCommitmentRequest request, GamificationService gamification, CancellationToken ct)
            => Results.Ok(await gamification.SetStudyCommitmentAsync(http.UserId(), request, ct)))
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUserWrite");

        // ── Certificates ────────────────────────────────

        v1.MapGet("/learner/certificates", async (HttpContext http, GamificationService gamification, CancellationToken ct)
            => Results.Ok(await gamification.GetCertificatesAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        // ── Referral Program ────────────────────────────

        v1.MapGet("/learner/referral", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetReferralInfoAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        v1.MapPost("/learner/referral/generate", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GenerateReferralCodeAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUserWrite");

        // ── L3: Profession-Specific Learning Paths ──────

        v1.MapGet("/learner/learning-path", async (HttpContext http, [FromQuery] string? professionId, [FromQuery] string? examTypeCode, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetLearningPathAsync(http.UserId(), professionId, OetLearner.Api.Services.Common.ExamCodes.NormalizeOrNull(examTypeCode) ?? OetLearner.Api.Services.Common.ExamCodes.DefaultCode, ct)))
            .RequireAuthorization("LearnerOnly");

        // ── L5: Adaptive Weak-Area Remediation ──────────

        v1.MapGet("/learner/remediation", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetRemediationProfileAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        v1.MapPost("/learner/remediation/start", async (HttpContext http, RemediationStartRequest request, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.StartRemediationSessionAsync(http.UserId(), request.SubtestCode, request.CriterionCode, ct)))
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUserWrite");

        // ── E1: Smart Next Best Action ──────────────────

        v1.MapGet("/learner/next-actions", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetNextBestActionsAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        // ── E4: Speaking Fluency Timeline ───────────────

        v1.MapGet("/learner/speaking/{attemptId}/fluency-timeline", async (string attemptId, HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetFluencyTimelineAsync(http.UserId(), attemptId, ct)))
            .RequireAuthorization("LearnerOnly");

        // ── E5: Comparative Analytics ───────────────────

        v1.MapGet("/learner/comparative-analytics", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetComparativeAnalyticsAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        // ── E6: Exam Simulation Mode ────────────────────

        v1.MapGet("/learner/exam-simulation-config", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetExamSimulationConfigAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        // ── E9: Study Plan Drift Detection ──────────────

        v1.MapGet("/learner/study-plan/drift", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.DetectStudyPlanDriftAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        // ── E10: Billing Upgrade Path ───────────────────

        v1.MapGet("/learner/billing/upgrade-path", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetBillingUpgradePathAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        // ── L9: Interleaved Practice Session ────────────

        v1.MapGet("/learner/interleaved-practice", async (HttpContext http, [FromQuery] int? durationMinutes, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetInterleavedPracticeSessionAsync(http.UserId(), durationMinutes ?? 20, ct)))
            .RequireAuthorization("LearnerOnly");

        // ── L12: Peer Review Exchange ───────────────────

        v1.MapGet("/learner/peer-reviews", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetPeerReviewPoolAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        v1.MapPost("/learner/peer-reviews/submit", async (HttpContext http, PeerReviewSubmitRequest req, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.SubmitForPeerReviewAsync(http.UserId(), req.AttemptId, req.SubtestCode, ct)))
            .RequireAuthorization("LearnerOnly");

        v1.MapPost("/learner/peer-reviews/{peerReviewId}/claim", async (string peerReviewId, HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.ClaimPeerReviewAsync(http.UserId(), peerReviewId, ct)))
            .RequireAuthorization("LearnerOnly");

        v1.MapPost("/learner/peer-reviews/{peerReviewId}/feedback", async (string peerReviewId, HttpContext http, PeerReviewFeedbackRequest req, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.SubmitPeerFeedbackAsync(http.UserId(), peerReviewId, req.OverallRating, req.Comments, req.Strengths, req.Improvements, ct)))
            .RequireAuthorization("LearnerOnly");

        // ── Learner Escalation / Dispute ────────────────

        v1.MapPost("/learner/escalations", async (HttpContext http, LearnerEscalationSubmitRequest req, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.SubmitEscalationAsync(http.UserId(), req.SubmissionId, req.Reason, req.Details, ct)))
            .RequireAuthorization("LearnerOnly");

        v1.MapGet("/learner/escalations", async (HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetMyEscalationsAsync(http.UserId(), ct)))
            .RequireAuthorization("LearnerOnly");

        v1.MapGet("/learner/escalations/{escalationId}", async (string escalationId, HttpContext http, LearnerService service, CancellationToken ct)
            => Results.Ok(await service.GetEscalationDetailsAsync(http.UserId(), escalationId, ct)))
            .RequireAuthorization("LearnerOnly");

        // ── IELTS Mock Evaluation ───────────────────────

        v1.MapPost("/ielts/writing/task1", async (HttpContext http, IeltsWritingTask1Request req, IIeltsMockEngine engine, CancellationToken ct) =>
        {
            var result = engine.EvaluateWritingTask1(new IeltsWritingTask1Input(req.Content, req.GraphType, req.WordCount, req.TargetBand));
            return Results.Ok(result);
        }).RequireAuthorization("LearnerOnly");

        v1.MapPost("/ielts/writing/task2", async (HttpContext http, IeltsWritingTask2Request req, IIeltsMockEngine engine, CancellationToken ct) =>
        {
            var result = engine.EvaluateWritingTask2(new IeltsWritingTask2Input(req.Content, req.Prompt, req.EssayType, req.WordCount, req.TargetBand));
            return Results.Ok(result);
        }).RequireAuthorization("LearnerOnly");

        v1.MapPost("/ielts/overall", async (HttpContext http, IeltsModuleResultsRequest req, IIeltsMockEngine engine, CancellationToken ct) =>
        {
            var overall = engine.ComputeOverall(new IeltsModuleResults(req.ListeningBand, req.ReadingBand, req.WritingBand, req.SpeakingBand));
            var report = engine.GenerateReport(overall, req.Pathway);
            return Results.Ok(new { overall, report });
        }).RequireAuthorization("LearnerOnly");

        return app;
    }

    private static string UserId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");

    internal static async Task<object> GetStructuredReadingHomeAsync(
        string userId,
        LearnerDbContext db,
        IReadingPolicyService policyService,
        IContentEntitlementService contentEntitlements,
        CancellationToken ct)
    {
        var policy = await policyService.ResolveForUserAsync(userId, ct);
        var publishedReadingPapers = await db.ContentPapers.AsNoTracking()
            .WhereCandidateVisible()
            .Where(p => p.SubtestCode.ToLower() == "reading")
            .OrderByDescending(p => p.Priority)
            .ThenByDescending(p => p.PublishedAt)
            .ThenBy(p => p.Title)
            .ToListAsync(ct);

        // Published status guarantees publish-readiness (enforced by ContentPaperService
        // publish gate which calls ValidatePaperAsync and blocks non-ready papers).
        // Skipping re-validation here eliminates an N+1 query (30-60+ DB round-trips).
        var readyPapers = publishedReadingPapers;

        // Batch entitlement checks — still sequential per paper because the service
        // may depend on per-paper state, but avoids the redundant validation overhead.
        var accessByPaper = new Dictionary<string, ContentEntitlementResult>(readyPapers.Count, StringComparer.Ordinal);
        foreach (var paper in readyPapers)
        {
            accessByPaper[paper.Id] = await contentEntitlements.AllowAccessAsync(userId, paper, ct);
        }

        var accessibleReadyPapers = readyPapers
            .Where(p => accessByPaper.TryGetValue(p.Id, out var access) && access.Allowed)
            .ToList();
        var paperIds = readyPapers.Select(p => p.Id).ToList();
        var parts = await db.ReadingParts.AsNoTracking()
            .Where(p => paperIds.Contains(p.PaperId))
            .Include(p => p.Questions)
            .ToListAsync(ct);
        var partsByPaper = parts.GroupBy(p => p.PaperId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var attempts = await db.ReadingAttempts.AsNoTracking()
            .Include(a => a.Answers)
            .Where(a => a.UserId == userId && paperIds.Contains(a.PaperId))
            .OrderByDescending(a => a.LastActivityAt)
            .ToListAsync(ct);
        var attemptsByPaper = attempts.GroupBy(a => a.PaperId)
            .ToDictionary(g => g.Key, g => g.ToList());

        var paperTitles = readyPapers.ToDictionary(p => p.Id, p => p.Title);
        var safeDrills = BuildReadingSafeDrills(accessibleReadyPapers, attempts, partsByPaper, paperTitles, policy);
        var activeAttempts = attempts
            .Where(a => a.Status == ReadingAttemptStatus.InProgress)
            .Take(3)
            .Select(a =>
            {
                var snapshot = ResolveReadingPolicySnapshot(a.PolicySnapshotJson, policy);
                var scopeQuestionIds = ParseReadingScopeQuestionIds(a.ScopeJson);
                var totalQuestions = partsByPaper.TryGetValue(a.PaperId, out var paperParts)
                    ? scopeQuestionIds?.Count ?? paperParts.Sum(p => p.Questions.Count)
                    : 0;
                var now = DateTimeOffset.UtcNow;
                var (partADeadlineAt, partBCDeadlineAt) = ResolveReadingAttemptDeadlines(a, snapshot, now);
                var breakWindowActive = a.Mode == ReadingAttemptMode.Exam
                    && !a.PartABreakUsed
                    && now < partADeadlineAt.AddSeconds(ReadingAttemptService.PartABreakMaxSeconds);
                return new
                {
                    attemptId = a.Id,
                    paperId = a.PaperId,
                    paperTitle = paperTitles.GetValueOrDefault(a.PaperId, "Reading paper"),
                    status = a.Status.ToString(),
                    mode = a.Mode.ToString(),
                    a.StartedAt,
                    a.DeadlineAt,
                    partADeadlineAt,
                    partBCDeadlineAt,
                    partABreakAvailable = a.Mode == ReadingAttemptMode.Exam,
                    partABreakResumed = a.Mode != ReadingAttemptMode.Exam || a.PartABreakUsed,
                    partBCTimerPausedAt = breakWindowActive
                        ? partADeadlineAt
                        : (DateTimeOffset?)null,
                    partBCPausedSeconds = ReadingAttemptService.ResolveEffectivePartBCPausedSeconds(a, snapshot, now),
                    partABreakMaxSeconds = a.Mode == ReadingAttemptMode.Exam
                        ? ReadingAttemptService.PartABreakMaxSeconds
                        : 0,
                    answeredCount = a.Answers.Count,
                    totalQuestions,
                    canResume = a.DeadlineAt is null || a.DeadlineAt >= now || snapshot.AllowResumeAfterExpiry,
                    route = $"/reading/paper/{a.PaperId}?attemptId={a.Id}",
                };
            })
            .ToList();

        var recentResults = attempts
            .Where(a => a.Status == ReadingAttemptStatus.Submitted)
            .OrderByDescending(a => a.SubmittedAt)
            .Select(a =>
            {
                var scope = ReadingAttemptScope.FromJson(a.ScopeJson);
                var baseTitle = paperTitles.GetValueOrDefault(a.PaperId, "Reading paper");
                var displayTitle = scope.PartCode is not null ? $"{baseTitle} — Part {scope.PartCode} practice" : baseTitle;
                return new
                {
                    attemptId = a.Id,
                    paperId = a.PaperId,
                    paperTitle = displayTitle,
                    mode = a.Mode.ToString(),
                    attemptKind = scope.IsPartPractice ? "part" : "full",
                    partCode = scope.PartCode,
                    rawScore = a.RawScore ?? 0,
                    maxRawScore = a.MaxRawScore,
                    scaledScore = HasApprovedReadingScore(a) ? a.ScaledScore : null,
                    gradeLetter = HasApprovedReadingScore(a) ? a.ScoreConversionGrade ?? "—" : "—",
                    requiresAdminReview = a.RequiresAdminReview,
                    adminReviewReason = a.RequiresAdminReview ? a.AdminReviewReason : null,
                    a.SubmittedAt,
                    route = $"/reading/paper/{a.PaperId}/results?attemptId={a.Id}",
                    practiceRoute = BuildReadingHistoryPracticeRoute(a),
                };
            })
            .ToList();

        var papers = new List<object>();
        foreach (var p in readyPapers)
        {
            partsByPaper.TryGetValue(p.Id, out var paperParts);
            paperParts ??= new List<ReadingPart>();
            var lastAttempt = attemptsByPaper.TryGetValue(p.Id, out var paperAttempts)
                ? paperAttempts
                    .Where(a => a.Status == ReadingAttemptStatus.Submitted)
                    .Where(IsCanonicalReadingScoreAttempt)
                    .OrderByDescending(a => a.SubmittedAt ?? a.LastActivityAt)
                    .FirstOrDefault()
                : null;
            var access = accessByPaper.TryGetValue(p.Id, out var resolvedAccess)
                ? resolvedAccess
                : new ContentEntitlementResult(false, "plan_does_not_grant", null, $"subtest:{p.SubtestCode}");
            // Untimed Practice eligibility (Final Developer Brief item 7): a paper is
            // eligible once the candidate has opened/attempted it at least once —
            // any ReadingAttempt row means the normal 1-credit deduction already ran.
            var hasPriorAttempt = attemptsByPaper.TryGetValue(p.Id, out var attemptsForPaper) && attemptsForPaper.Count > 0;
            papers.Add(new
            {
                id = p.Id,
                p.Title,
                p.Slug,
                p.TagsCsv,
                p.Difficulty,
                p.EstimatedDurationMinutes,
                p.PublishedAt,
                route = $"/reading/paper/{p.Id}",
                partACount = CountPartQuestions(paperParts, ReadingPartCode.A),
                partBCount = CountPartQuestions(paperParts, ReadingPartCode.B),
                partCCount = CountPartQuestions(paperParts, ReadingPartCode.C),
                totalPoints = paperParts.Sum(part => part.Questions.Sum(q => q.Points)),
                partATimerMinutes = policy.PartATimerMinutes,
                partBCTimerMinutes = policy.PartBCTimerMinutes,
                hasPriorAttempt,
                entitlement = new
                {
                    // The Free Practice Campaign's free-limit answer is not a paywall: the start call shows it.
                    allowed = ContentEntitlementService.MayAttempt(access),
                    reason = access.Reason,
                    currentTier = access.CurrentTier,
                    requiredScope = access.RequiredScope,
                },
                lastAttempt = lastAttempt is null ? null : new
                {
                    attemptId = lastAttempt.Id,
                    status = lastAttempt.Status.ToString(),
                    lastAttempt.StartedAt,
                    lastAttempt.SubmittedAt,
                    rawScore = lastAttempt.RawScore,
                    scaledScore = HasApprovedReadingScore(lastAttempt) ? lastAttempt.ScaledScore : null,
                    requiresAdminReview = lastAttempt.RequiresAdminReview,
                    adminReviewReason = lastAttempt.RequiresAdminReview ? lastAttempt.AdminReviewReason : null,
                    route = lastAttempt.Status == ReadingAttemptStatus.Submitted
                        ? $"/reading/paper/{p.Id}/results?attemptId={lastAttempt.Id}"
                        : $"/reading/paper/{p.Id}?attemptId={lastAttempt.Id}",
                },
            });
        }

        return new
        {
            intro = "Build Reading accuracy with full structured OET papers before validating it in mocks.",
            papers,
            activeAttempts,
            recentResults,
            policy = new
            {
                policy.PartATimerMinutes,
                policy.PartBCTimerMinutes,
                policy.AllowPausingAttempt,
                policy.AllowResumeAfterExpiry,
                policy.ShowCorrectAnswerOnReview,
                policy.ShowExplanationsAfterSubmit,
                policy.AllowPaperReadingMode,
            },
            safeDrills,
        };
    }

    private static IReadOnlyList<object> BuildReadingSafeDrills(
        IReadOnlyList<ContentPaper> readyPapers,
        IReadOnlyList<ReadingAttempt> attempts,
        IReadOnlyDictionary<string, List<ReadingPart>> partsByPaper,
        IReadOnlyDictionary<string, string> paperTitles,
        ReadingResolvedPolicy policy)
    {
        var actions = new List<object>();
        var latestSubmitted = attempts
            .Where(a => a.Status == ReadingAttemptStatus.Submitted)
            .Where(IsCanonicalReadingScoreAttempt)
            .OrderByDescending(a => a.SubmittedAt)
            .FirstOrDefault();

        if (latestSubmitted is not null && partsByPaper.TryGetValue(latestSubmitted.PaperId, out var latestParts))
        {
            var answersByQuestion = latestSubmitted.Answers
                .GroupBy(a => a.ReadingQuestionId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.AnsweredAt).First());
            var partLosses = latestParts
                .Select(part =>
                {
                    var max = part.Questions.Sum(q => q.Points);
                    var earned = part.Questions.Sum(q =>
                        answersByQuestion.TryGetValue(q.Id, out var answer) ? answer.PointsEarned : 0);
                    var unanswered = part.Questions.Count(q => !answersByQuestion.ContainsKey(q.Id));
                    return new
                    {
                        part.PartCode,
                        Max = max,
                        Earned = earned,
                        Lost = Math.Max(0, max - earned),
                        Unanswered = unanswered,
                    };
                })
                .Where(p => p.Lost > 0)
                .OrderByDescending(p => p.Lost)
                .ThenByDescending(p => p.Unanswered)
                .ToList();

            var weakestPart = partLosses.FirstOrDefault();
            if (weakestPart is not null)
            {
                var partMinutes = weakestPart.PartCode == ReadingPartCode.A
                    ? policy.PartATimerMinutes
                    : Math.Max(15, policy.PartBCTimerMinutes / 2);
                actions.Add(new
                {
                    id = $"review-{latestSubmitted.Id}-part-{weakestPart.PartCode}",
                    title = $"Repair Part {weakestPart.PartCode} score loss",
                    description = $"Review the attempt section where the most Reading marks were lost before starting another full paper.",
                    focusLabel = $"Part {weakestPart.PartCode}",
                    estimatedMinutes = partMinutes,
                    launchRoute = $"/reading/paper/{latestSubmitted.PaperId}/results?attemptId={latestSubmitted.Id}#part-breakdown",
                    highlights = new[]
                    {
                        $"{weakestPart.Earned}/{weakestPart.Max} marks in Part {weakestPart.PartCode}",
                        weakestPart.Unanswered > 0
                            ? $"{weakestPart.Unanswered} unanswered item(s) to review"
                            : $"{weakestPart.Lost} mark(s) lost to incorrect answers",
                    },
                });
            }

            var questionLookup = latestParts
                .SelectMany(part => part.Questions.Select(q => new
                {
                    q.Id,
                    Label = string.IsNullOrWhiteSpace(q.SkillTag) ? q.QuestionType.ToString() : q.SkillTag,
                }))
                .ToDictionary(q => q.Id, q => q.Label);
            var weakestSkillCandidate = latestParts
                .SelectMany(part => part.Questions)
                .Where(q => !answersByQuestion.TryGetValue(q.Id, out var answer) || answer.IsCorrect != true)
                .Select(q => questionLookup.TryGetValue(q.Id, out var label) ? label : null)
                .Where(label => !string.IsNullOrWhiteSpace(label))
                .GroupBy(label => label!)
                .Select(g => new { Label = g.Key, Misses = g.Count() })
                .OrderByDescending(g => g.Misses)
                .ThenBy(g => g.Label)
                .FirstOrDefault();

            if (weakestSkillCandidate is not null)
            {
                actions.Add(new
                {
                    id = $"review-{latestSubmitted.Id}-skill-{SanitiseActionId(weakestSkillCandidate.Label)}",
                    title = $"Target {weakestSkillCandidate.Label}",
                    description = "Use the skill breakdown to revisit the exact item patterns that cost marks.",
                    focusLabel = weakestSkillCandidate.Label,
                    estimatedMinutes = 12,
                    launchRoute = $"/reading/paper/{latestSubmitted.PaperId}/results?attemptId={latestSubmitted.Id}#skill-breakdown",
                    highlights = new[]
                    {
                        $"{weakestSkillCandidate.Misses} missed or unanswered item(s) in this cluster",
                        "Review evidence before repeating a timed paper",
                    },
                });
            }
        }

        var attemptedPaperIds = attempts.Select(a => a.PaperId).ToHashSet();
        var submittedPaperIds = attempts
            .Where(a => a.Status == ReadingAttemptStatus.Submitted)
            .Where(IsCanonicalReadingScoreAttempt)
            .Select(a => a.PaperId)
            .ToHashSet();
        var nextPaper = readyPapers.FirstOrDefault(p => !attemptedPaperIds.Contains(p.Id))
            ?? readyPapers.FirstOrDefault(p => submittedPaperIds.Contains(p.Id))
            ?? readyPapers.FirstOrDefault();
        if (nextPaper is not null && actions.Count < 3)
        {
            actions.Add(new
            {
                id = $"paper-{nextPaper.Id}-full-timed",
                title = "Run a full timed Reading paper",
                description = "Use strict Part A and B/C timing to check whether the latest review work transfers under exam pressure.",
                focusLabel = "Full paper",
                estimatedMinutes = policy.PartATimerMinutes + policy.PartBCTimerMinutes,
                launchRoute = $"/reading/paper/{nextPaper.Id}",
                highlights = new[]
                {
                    paperTitles.GetValueOrDefault(nextPaper.Id, nextPaper.Title),
                    $"{policy.PartATimerMinutes}+{policy.PartBCTimerMinutes} minute timing rhythm",
                },
            });
        }

        return actions.Take(3).ToList();
    }

    private static string SanitiseActionId(string value)
        => new(value.ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')
            .ToArray());

    private static int CountPartQuestions(IReadOnlyCollection<ReadingPart> parts, ReadingPartCode code)
        => parts.FirstOrDefault(part => part.PartCode == code)?.Questions.Count ?? 0;

    private static bool IsCanonicalReadingScoreAttempt(ReadingAttempt attempt)
        => attempt.Mode is ReadingAttemptMode.Exam or ReadingAttemptMode.Learning
            && attempt.MaxRawScore == OetScoring.ListeningReadingRawMax;

    private static bool HasApprovedReadingScore(ReadingAttempt attempt)
        => IsCanonicalReadingScoreAttempt(attempt)
            && !attempt.RequiresAdminReview
            && attempt.ScaledScore.HasValue
            && !string.IsNullOrWhiteSpace(attempt.ScoreConversionTableVersionKey)
            && attempt.ScoreConversionPassed.HasValue;

    private static bool IsReadingPartPracticeAttempt(ReadingAttempt attempt)
    {
        if (attempt.Mode != ReadingAttemptMode.Drill) return false;
        if (string.IsNullOrWhiteSpace(attempt.ScopeJson)) return false;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(attempt.ScopeJson);
            if (!doc.RootElement.TryGetProperty("kind", out var kind)
                || !string.Equals(kind.GetString(), "part-practice", StringComparison.OrdinalIgnoreCase))
                return false;
            if (!doc.RootElement.TryGetProperty("partCode", out var pc)
                || pc.ValueKind != System.Text.Json.JsonValueKind.String)
                return false;
            var part = pc.GetString();
            return part is "A" or "B" or "C";
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    private static string? TryGetReadingPartPracticeCode(ReadingAttempt attempt)
    {
        if (string.IsNullOrWhiteSpace(attempt.ScopeJson)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(attempt.ScopeJson);
            if (!doc.RootElement.TryGetProperty("kind", out var kind)
                || !string.Equals(kind.GetString(), "part-practice", StringComparison.OrdinalIgnoreCase))
                return null;
            if (!doc.RootElement.TryGetProperty("partCode", out var pc)
                || pc.ValueKind != System.Text.Json.JsonValueKind.String)
                return null;
            var part = pc.GetString();
            return part is "A" or "B" or "C" ? part : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static string BuildReadingHistoryPracticeRoute(ReadingAttempt attempt)
    {
        var partCode = ReadingAttemptScope.FromJson(attempt.ScopeJson).PartCode;
        if (partCode is not null)
        {
            return $"/reading/parts/{partCode.ToLowerInvariant()}";
        }

        return attempt.Mode == ReadingAttemptMode.Learning ? "/reading/practice" : "/reading/exam";
    }

    private static (DateTimeOffset PartADeadlineAt, DateTimeOffset PartBCDeadlineAt) ResolveReadingAttemptDeadlines(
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

        var answerDeadline = ResolveReadingPracticeAnswerDeadline(attempt, policy);
        return (answerDeadline, answerDeadline);
    }

    private static DateTimeOffset ResolveReadingPracticeAnswerDeadline(
        ReadingAttempt attempt,
        ReadingResolvedPolicy policy)
    {
        if (attempt.DeadlineAt is DateTimeOffset deadline)
        {
            return deadline.AddSeconds(-Math.Max(0, policy.GracePeriodSeconds));
        }

        var minutes = TryReadReadingScopeMinutes(attempt.ScopeJson)
            ?? (attempt.Mode == ReadingAttemptMode.Learning
                ? Math.Max(60, policy.PartATimerMinutes + policy.PartBCTimerMinutes) * 4
                : policy.PartATimerMinutes + policy.PartBCTimerMinutes);
        return attempt.StartedAt.AddMinutes(minutes);
    }

    private static int? TryReadReadingScopeMinutes(string? scopeJson)
    {
        if (string.IsNullOrWhiteSpace(scopeJson)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(scopeJson);
            if (doc.RootElement.TryGetProperty("minutes", out var minutesElement)
                && minutesElement.ValueKind == System.Text.Json.JsonValueKind.Number
                && minutesElement.TryGetInt32(out var minutes)
                && minutes is > 0 and <= 240)
            {
                return minutes;
            }
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        return null;
    }

    private static HashSet<string>? ParseReadingScopeQuestionIds(string? scopeJson)
    {
        if (string.IsNullOrWhiteSpace(scopeJson)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(scopeJson);
            if (!doc.RootElement.TryGetProperty("questionIds", out var questionIds)
                || questionIds.ValueKind != System.Text.Json.JsonValueKind.Array)
            {
                return null;
            }

            var ids = questionIds.EnumerateArray()
                .Where(item => item.ValueKind == System.Text.Json.JsonValueKind.String)
                .Select(item => item.GetString())
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id!)
                .ToHashSet(StringComparer.Ordinal);
            return ids.Count > 0 ? ids : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static ReadingResolvedPolicy ResolveReadingPolicySnapshot(
        string json,
        ReadingResolvedPolicy fallback)
    {
        try
        {
            var snapshot = System.Text.Json.JsonSerializer.Deserialize<ReadingResolvedPolicy>(json);
            if (snapshot is not null
                && !string.IsNullOrWhiteSpace(snapshot.PartATimerStrictness)
                && !string.IsNullOrWhiteSpace(snapshot.ShortAnswerNormalisation))
            {
                return snapshot;
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // Use the current policy summary for legacy attempts with no usable snapshot.
        }

        return fallback;
    }

    private static IResult ReadingLegacyGone(string? replacementRoute)
        => Results.Json(new
        {
            code = "reading_legacy_gone",
            error = "Legacy Reading tasks are closed. Use the structured Reading paper endpoints.",
            message = "Legacy Reading tasks are closed. Use the structured Reading paper endpoints.",
            replacementRoute,
        }, statusCode: StatusCodes.Status410Gone);
}

public record PeerReviewSubmitRequest(string AttemptId, string SubtestCode);
public record PeerReviewFeedbackRequest(int OverallRating, string Comments, string? Strengths, string? Improvements);
public record LearnerEscalationSubmitRequest(string SubmissionId, string Reason, string Details);
