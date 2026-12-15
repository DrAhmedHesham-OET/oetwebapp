using System.Security.Claims;
using OetLearner.Api.Contracts;
using OetLearner.Api.Services.Listening;

namespace OetLearner.Api.Endpoints;

// Listening Module Pathway — Phase 1 endpoints (A7)
//
// Surfaces the 5-stage learner flow described in OET_LISTENING_MODULE_PATHWAY.md
// §5–§6 by composing IListeningLearnerPathwayService (A6) with the existing
// IListeningSkillScoringService (A2). All routes mount under
// /v1/listening-pathway and require the LearnerOnly auth policy + the PerUser
// rate-limit partition.
//
// Mirrors ReadingPathwayEndpoints.cs in shape and convention so that audits
// against the Reading pathway can be applied here without translation. Key
// differences from Reading:
//   • Includes the dedicated /audio-check route (the listening flow blocks
//     diagnostic start on audio confirmation).
//   • The diagnostic question fetch derives a base URL from the request so the
//     pathway service can stitch absolute audio playback links.
//   • Cross-user access surfaces as 404, never 403 — the service throws
//     InvalidOperationException("Session not found") for foreign GUIDs so
//     callers cannot probe for the existence of other learners' sessions.
//   • Idempotent diagnostic submission: re-POSTing /diagnostic/submit returns
//     the cached result rather than re-grading.

/// <summary>
/// Maps the OET Listening Module Pathway (Phase 1) endpoints under
/// <c>/v1/listening-pathway</c>. Composes the pathway service (A6) and the
/// skill-scoring service (A2) into a learner-facing HTTP surface.
/// </summary>
public static class ListeningPathwayEndpoints
{
    /// <summary>
    /// Registers all listening pathway routes on the supplied
    /// <paramref name="app"/>. Routes are protected by the
    /// <c>LearnerOnly</c> authorization policy and the <c>PerUser</c>
    /// rate-limit partition.
    /// </summary>
    public static IEndpointRouteBuilder MapListeningPathwayEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/listening-pathway")
            .RequireAuthorization("LearnerOnly")
            .RequireRateLimiting("PerUser");

        // §5.2 Profile & stage

        group.MapGet("/profile", async (
            HttpContext http,
            IListeningLearnerPathwayService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                var profile = await svc.GetProfileAsync(userId, ct);
                return Results.Ok(profile);
            }
            catch (InvalidOperationException ex) when (IsNotFound(ex))
            {
                // Onboarding hasn't happened yet — the frontend renders the
                // intake form rather than a profile card.
                return NotFound("listening_profile_not_found", ex);
            }
        })
        .WithName("ListeningGetProfile");

        group.MapPost("/audio-check", async (
            AudioCheckRequest request,
            HttpContext http,
            IListeningLearnerPathwayService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                return Results.Ok(await svc.SubmitAudioCheckAsync(userId, request, ct));
            }
            catch (ArgumentException ex)
            {
                return BadRequest("invalid_audio_check", ex);
            }
        })
        .WithName("ListeningSubmitAudioCheck")
        .WithSummary("Record the learner audio sound check before a strict Listening attempt starts")
        .RequireRateLimiting("PerUserWrite");

        group.MapGet("/lessons", async (
            HttpContext http,
            IListeningLessonService svc,
            CancellationToken ct,
            string? skillCode) =>
        {
            var userId = RequireUserId(http);
            return Results.Ok(await svc.ListAsync(userId, skillCode, ct));
        })
        .WithName("ListeningListLessons");

        group.MapGet("/lessons/{slug}", async (
            string slug,
            HttpContext http,
            IListeningLessonService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var lesson = await svc.GetBySlugAsync(userId, slug, ct);
            return lesson is null
                ? new ApiErrorResult(404, "listening_lesson_not_found", "Listening lesson not found.")
                : Results.Ok(lesson);
        })
        .WithName("ListeningGetLesson");

        group.MapPatch("/lessons/{lessonId:guid}/progress", async (
            Guid lessonId,
            LessonProgressUpdate request,
            HttpContext http,
            IListeningLessonService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                return Results.Ok(await svc.UpdateProgressAsync(userId, lessonId, request, ct));
            }
            catch (InvalidOperationException ex)
            {
                return NotFound("listening_lesson_not_found", ex);
            }
            catch (ArgumentException ex)
            {
                return BadRequest("invalid_lesson_progress", ex);
            }
        })
        .WithName("ListeningUpdateLessonProgress")
        .RequireRateLimiting("PerUserWrite");

        group.MapGet("/strategies", async (
            HttpContext http,
            IListeningStrategyService svc,
            CancellationToken ct,
            string? category) =>
        {
            var userId = RequireUserId(http);
            return Results.Ok(await svc.ListAsync(userId, category, ct));
        })
        .WithName("ListeningListStrategies");

        group.MapGet("/strategies/{slug}", async (
            string slug,
            HttpContext http,
            IListeningStrategyService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var strategy = await svc.GetBySlugAsync(userId, slug, ct);
            return strategy is null
                ? new ApiErrorResult(404, "listening_strategy_not_found", "Listening strategy not found.")
                : Results.Ok(strategy);
        })
        .WithName("ListeningGetStrategy");

        group.MapPost("/strategies/{strategyId:guid}/mark-read", async (
            Guid strategyId,
            HttpContext http,
            IListeningStrategyService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                return Results.Ok(await svc.MarkReadAsync(userId, strategyId, ct));
            }
            catch (InvalidOperationException ex)
            {
                return NotFound("listening_strategy_not_found", ex);
            }
            catch (ArgumentException ex)
            {
                return BadRequest("invalid_strategy_progress", ex);
            }
        })
        .WithName("ListeningMarkStrategyRead")
        .RequireRateLimiting("PerUserWrite");

        group.MapPost("/strategies/{strategyId:guid}/favorite", async (
            Guid strategyId,
            HttpContext http,
            IListeningStrategyService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                return Results.Ok(await svc.ToggleFavoriteAsync(userId, strategyId, ct));
            }
            catch (InvalidOperationException ex)
            {
                return NotFound("listening_strategy_not_found", ex);
            }
            catch (ArgumentException ex)
            {
                return BadRequest("invalid_strategy_progress", ex);
            }
        })
        .WithName("ListeningToggleStrategyFavorite")
        .RequireRateLimiting("PerUserWrite");

        group.MapGet("/mocks/sessions/{sessionId:guid}/results", async (
            Guid sessionId,
            HttpContext http,
            IListeningMockService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                return Results.Ok(await svc.GetResultsAsync(userId, sessionId, ct));
            }
            catch (InvalidOperationException ex) when (IsNotFound(ex))
            {
                return NotFound("listening_mock_results_not_found", ex);
            }
            catch (InvalidOperationException ex)
            {
                return BadRequest("listening_mock_results_unavailable", ex);
            }
        })
        .WithName("ListeningGetMockResults");



        // §25.7 Practice/diagnostic — auto-save Part-A scratch notes

        group.MapPost("/practice/sessions/{sessionId:guid}/notes", async (
            Guid sessionId,
            SaveNotesRequest request,
            HttpContext http,
            IListeningLearnerPathwayService svc,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                await svc.SaveSessionNotesAsync(
                    userId, sessionId, request.QuestionId, request.NoteMarkdown, ct);
                return Results.Ok(new { savedAt = clock.GetUtcNow() });
            }
            catch (InvalidOperationException ex) when (IsNotFound(ex))
            {
                return NotFound("practice_session_not_found", ex);
            }
            catch (ArgumentException ex)
            {
                return BadRequest("invalid_notes_request", ex);
            }
        })
        .WithName("ListeningSaveSessionNotes");

        // §6.4 / §27 Multi-week pathway

        group.MapGet("/pathway", async (
            HttpContext http,
            IListeningLearnerPathwayService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                var pathway = await svc.GetPathwayAsync(userId, ct);
                return Results.Ok(pathway);
            }
            catch (InvalidOperationException ex) when (IsNotFound(ex) || IsNoPathwayYet(ex))
            {
                return NotFound("listening_pathway_not_generated", ex);
            }
        })
        .WithName("ListeningGetPathway");

        group.MapGet("/stage", async (
            HttpContext http,
            IListeningLearnerPathwayService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            // GetStageAsync is safe pre-early flow — returns HasProfile=false
            // rather than throwing — so no catch needed.
            var status = await svc.GetStageAsync(userId, ct);
            return Results.Ok(status);
        })
        .WithName("ListeningGetStage");

        // §6.5 / §7.4 Skill + accent dashboards

        group.MapGet("/skills/scores", async (
            HttpContext http,
            IListeningSkillScoringService scoring,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var (skills, _) = await scoring.GetScoresAsync(userId, ct);

            var response = skills
                .Select(s => new SkillScoreDto
                {
                    SkillCode = s.SkillCode,
                    Label = ResolveSkillLabel(s.SkillCode),
                    CurrentScore = s.CurrentScore,
                    DiagnosticScore = s.DiagnosticScore,
                    QuestionsAttempted = s.QuestionsAttempted,
                    QuestionsCorrect = s.QuestionsCorrect,
                })
                .ToList();

            return Results.Ok((IReadOnlyList<SkillScoreDto>)response);
        })
        .WithName("ListeningGetSkillScores");

        group.MapGet("/accents/progress", async (
            HttpContext http,
            IListeningSkillScoringService scoring,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var (_, accents) = await scoring.GetScoresAsync(userId, ct);

            var response = accents
                .Select(a => new AccentProgressDto
                {
                    Accent = a.Accent,
                    Label = ResolveAccentLabel(a.Accent),
                    AccuracyPercentage = a.AccuracyPercentage,
                    QuestionsAttempted = a.QuestionsAttempted,
                    MinutesListened = a.MinutesListened,
                    SelfConfidenceRating = a.SelfConfidenceRating,
                })
                .ToList();

            return Results.Ok((IReadOnlyList<AccentProgressDto>)response);
        })
        .WithName("ListeningGetAccentProgress");

        // §14 Dictation drill subsystem (Phase 4)
        //
        // Three routes power the dictation page:
        //   1. POST /dictation/sessions       — start a new drill set
        //   2. POST /dictation/{id}/submit    — grade one drill answer
        //   3. GET  /dictation/stats          — header stats
        // Mounted on the same /v1/listening-pathway group so LearnerOnly + the
        // PerUser rate-limit partition apply automatically.

        group.MapPost("/dictation/sessions", async (
            DictationSessionRequest request,
            HttpContext http,
            IDictationService dictation,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            // Clamp here as well so a malicious client cannot exhaust the
            // backend by asking for thousands of drills in one go.
            var target = request?.TargetCount is int t && t > 0 ? Math.Min(t, 25) : 8;

            try
            {
                var set = await dictation.SelectDrillSetAsync(userId, target, ct);
                return Results.Ok(set);
            }
            catch (ArgumentException ex)
            {
                return BadRequest("invalid_dictation_request", ex);
            }
        })
        .WithName("ListeningStartDictationSession");

        group.MapPost("/dictation/{drillId:guid}/submit", async (
            Guid drillId,
            DictationSubmitRequest request,
            HttpContext http,
            IDictationService dictation,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var answer = request?.LearnerAnswer ?? string.Empty;

            try
            {
                var result = await dictation.SubmitAnswerAsync(userId, drillId, answer, ct);
                return Results.Ok(result);
            }
            catch (InvalidOperationException ex) when (IsNotFound(ex))
            {
                return NotFound("dictation_drill_not_found", ex);
            }
            catch (ArgumentException ex)
            {
                return BadRequest("invalid_dictation_submission", ex);
            }
        })
        .WithName("ListeningSubmitDictation");

        group.MapGet("/dictation/stats", async (
            HttpContext http,
            IDictationService dictation,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var stats = await dictation.GetStatsAsync(userId, ct);
            return Results.Ok(stats);
        })
        .WithName("ListeningGetDictationStats");

        // §15 Pronunciation library (Phase 4) — SM-2 spaced repetition.
        //
        // Six routes mirror the Reading vocabulary endpoints but operate
        // against the PronunciationCard + LearnerPronunciationCard tables.
        // All routes inherit LearnerOnly auth + the PerUser rate-limit
        // partition from the parent group.

        group.MapGet("/pronunciation", async (
            HttpContext http,
            IPronunciationService pronunciation,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var cards = await pronunciation.GetUserCardsAsync(userId, ct);
            return Results.Ok(cards);
        })
        .WithName("ListeningGetPronunciationCards");

        group.MapPost("/pronunciation", async (
            PronunciationAddRequest request,
            HttpContext http,
            IPronunciationService pronunciation,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var word = request?.Word ?? string.Empty;
            var source = request?.Source ?? "manual";

            try
            {
                var card = await pronunciation.AddCardAsync(userId, word, source, ct);
                return Results.Ok(card);
            }
            catch (ArgumentException ex)
            {
                return BadRequest("invalid_pronunciation_request", ex);
            }
        })
        .WithName("ListeningAddPronunciationCard");

        group.MapGet("/pronunciation/due", async (
            int? max,
            HttpContext http,
            IPronunciationService pronunciation,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var requested = max is int m && m > 0 ? m : 25;
            var cards = await pronunciation.GetDueForReviewAsync(userId, requested, ct);
            return Results.Ok(cards);
        })
        .WithName("ListeningGetPronunciationDue");

        group.MapPost("/pronunciation/{cardId:guid}/review", async (
            Guid cardId,
            PronunciationReviewRequest request,
            HttpContext http,
            IPronunciationService pronunciation,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var quality = request?.Quality ?? -1;

            try
            {
                var result = await pronunciation.SubmitReviewAsync(userId, cardId, quality, ct);
                return Results.Ok(result);
            }
            catch (KeyNotFoundException ex)
            {
                return NotFound("pronunciation_card_not_found", ex);
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return BadRequest("invalid_pronunciation_quality", ex);
            }
            catch (ArgumentException ex)
            {
                return BadRequest("invalid_pronunciation_review", ex);
            }
        })
        .WithName("ListeningSubmitPronunciationReview");

        group.MapDelete("/pronunciation/{cardId:guid}", async (
            Guid cardId,
            HttpContext http,
            IPronunciationService pronunciation,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            await pronunciation.RemoveCardAsync(userId, cardId, ct);
            return Results.NoContent();
        })
        .WithName("ListeningRemovePronunciationCard");

        group.MapGet("/pronunciation/stats", async (
            HttpContext http,
            IPronunciationService pronunciation,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var stats = await pronunciation.GetStatsAsync(userId, ct);
            return Results.Ok(stats);
        })
        .WithName("ListeningGetPronunciationStats");

        // §8.1 / §10 Daily plan engine (Phase 3)
        //
        // The 4 plan routes below mirror the Reading daily-plan endpoints
        // (cf. ReadingPathwayEndpoints.cs §23.2) but use the Listening
        // service surface and an idempotent generator. Cross-user item IDs
        // surface as 404 to prevent enumeration probes.

        group.MapGet("/plan/today", async (
            HttpContext http,
            IListeningDailyPlanService svc,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

            var items = await svc.GetTodayAsync(userId, today, ct);
            if (items.Count == 0)
            {
                // First-touch today → generate + return the freshly created
                // plan items.
                items = await svc.GenerateForTodayIfMissingAsync(userId, today, ct);
            }

            return Results.Ok(items.Select(ToPlanItemDto).ToList());
        })
        .WithName("ListeningGetTodayPlan");

        group.MapPost("/plan/items/{id:guid}/start", async (
            Guid id,
            HttpContext http,
            IListeningDailyPlanService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                var item = await svc.StartItemAsync(userId, id, ct);
                return Results.Ok(ToPlanItemDto(item));
            }
            catch (InvalidOperationException ex) when (IsNotFound(ex))
            {
                return NotFound("listening_plan_item_not_found", ex);
            }
        })
        .WithName("ListeningStartPlanItem");

        group.MapPost("/plan/items/{id:guid}/complete", async (
            Guid id,
            HttpContext http,
            IListeningDailyPlanService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                var item = await svc.CompleteItemAsync(userId, id, ct);
                return Results.Ok(ToPlanItemDto(item));
            }
            catch (InvalidOperationException ex) when (IsNotFound(ex))
            {
                return NotFound("listening_plan_item_not_found", ex);
            }
        })
        .WithName("ListeningCompletePlanItem");

        group.MapPost("/plan/items/{id:guid}/skip", async (
            Guid id,
            ListeningSkipPlanItemRequest? request,
            HttpContext http,
            IListeningDailyPlanService svc,
            CancellationToken ct) =>
        {
            var userId = RequireUserId(http);
            try
            {
                var item = await svc.SkipItemAsync(userId, id, request?.Reason, ct);
                return Results.Ok(ToPlanItemDto(item));
            }
            catch (InvalidOperationException ex) when (IsNotFound(ex))
            {
                return NotFound("listening_plan_item_not_found", ex);
            }
        })
        .WithName("ListeningSkipPlanItem");

        return app;
    }

    // Request DTOs — kept private to the endpoints file because they only
    // exist to shape the JSON body for the dictation + pronunciation routes.

    private sealed record DictationSessionRequest(int? TargetCount);
    private sealed record DictationSubmitRequest(string? LearnerAnswer);
    private sealed record PronunciationAddRequest(string Word, string? Source);
    private sealed record PronunciationReviewRequest(int Quality);
    private sealed record ListeningSkipPlanItemRequest(string? Reason);

    /// <summary>
    /// Lift a <see cref="OetLearner.Api.Domain.ListeningDailyPlanItem"/> into
    /// the camelCase DTO the frontend client expects. We parse the payload JSON
    /// into a <see cref="System.Text.Json.JsonElement"/> so the wire shape is
    /// a JSON object rather than an opaque string. Bad payloads degrade to
    /// an empty object so a corrupt row doesn't break the whole plan fetch.
    /// </summary>
    private static object ToPlanItemDto(OetLearner.Api.Domain.ListeningDailyPlanItem item)
    {
        System.Text.Json.JsonElement payload;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(
                string.IsNullOrWhiteSpace(item.PayloadJson) ? "{}" : item.PayloadJson);
            payload = doc.RootElement.Clone();
        }
        catch (System.Text.Json.JsonException)
        {
            using var doc = System.Text.Json.JsonDocument.Parse("{}");
            payload = doc.RootElement.Clone();
        }

        return new
        {
            id = item.Id,
            planDate = item.PlanDate.ToString("yyyy-MM-dd"),
            ordinal = item.Ordinal,
            itemType = item.ItemType,
            focusSkill = item.FocusSkill,
            focusAccent = item.FocusAccent,
            estimatedMinutes = item.EstimatedMinutes,
            payload,
            status = item.Status,
            startedAt = item.StartedAt,
            completedAt = item.CompletedAt,
        };
    }

    // Helpers

    /// <summary>
    /// Display labels for L1..L8 — mirrors the lookup inside
    /// <see cref="ListeningLearnerPathwayService"/> so the standalone score
    /// endpoints don't rely on the pathway service's private dictionary.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> SkillLabels =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["L1"] = "Detail capture",
            ["L2"] = "Note-taking speed",
            ["L3"] = "Spelling accuracy",
            ["L4"] = "Gist comprehension",
            ["L5"] = "Distractor recognition",
            ["L6"] = "Inference",
            ["L7"] = "Speaker stance",
            ["L8"] = "Accent adaptation",
        };

    /// <summary>Display labels for the 4 accent rows.</summary>
    private static readonly IReadOnlyDictionary<string, string> AccentLabels =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["british"] = "British (UK)",
            ["australian"] = "Australian",
            ["us"] = "North American",
            ["non_native"] = "Non-native",
        };

    /// <summary>
    /// Extract the authenticated learner's ID from the request. Throws when
    /// the route is unexpectedly reached without auth — the auth policy
    /// would have rejected anonymous traffic upstream, so this is a defence
    /// in depth rather than a normal control flow.
    /// </summary>
    private static string RequireUserId(HttpContext http)
    {
        return http.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("auth required");
    }

    /// <summary>
    /// Compose the scheme + host of the inbound request into a base URL
    /// the pathway service can prepend to relative audio paths. We trim a
    /// trailing slash so the service can concatenate without double slashes.
    /// </summary>
    private static string BuildBaseUrl(HttpContext http)
    {
        var request = http.Request;
        var scheme = request.Scheme;
        var host = request.Host.HasValue ? request.Host.Value : string.Empty;
        if (string.IsNullOrWhiteSpace(host))
        {
            return string.Empty;
        }
        var pathBase = request.PathBase.HasValue ? request.PathBase.Value : string.Empty;
        return ($"{scheme}://{host}{pathBase}").TrimEnd('/');
    }

    /// <summary>
    /// Heuristic for "session/profile not found" exceptions thrown by the
    /// service. The service uses InvalidOperationException uniformly — we
    /// pattern-match the message because creating a dedicated exception
    /// type would ripple through the Reading pathway as well.
    /// </summary>
    private static bool IsNotFound(Exception ex)
    {
        var message = ex.Message ?? string.Empty;
        return message.Contains("not found", StringComparison.OrdinalIgnoreCase)
            || message.Contains("no listening profile exists", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Session present but diagnostic not yet submitted.</summary>
    private static bool IsNotCompleted(Exception ex)
    {
        var message = ex.Message ?? string.Empty;
        return message.Contains("has not been submitted", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Pathway row missing because the diagnostic hasn't completed.</summary>
    private static bool IsNoPathwayYet(Exception ex)
    {
        var message = ex.Message ?? string.Empty;
        return message.Contains("no listening pathway", StringComparison.OrdinalIgnoreCase)
            || message.Contains("complete the diagnostic", StringComparison.OrdinalIgnoreCase);
    }

    // Service messages are crafted literals; SafeMessage drops framework text
    // (e.g. ArgumentException.ThrowIfNullOrWhiteSpace) that shares these catches.
    private static ApiErrorResult BadRequest(string code, Exception ex)
        => new(400, code, ApiErrorResult.SafeMessage(ex, "The request is invalid.")) { Exception = ex };

    private static ApiErrorResult NotFound(string code, Exception ex)
        => new(404, code, ApiErrorResult.SafeMessage(ex, "The requested Listening item was not found.")) { Exception = ex };

    private static string ResolveSkillLabel(string code)
        => SkillLabels.TryGetValue(code, out var label) ? label : code;

    private static string ResolveAccentLabel(string code)
        => AccentLabels.TryGetValue(code, out var label) ? label : code;
}



