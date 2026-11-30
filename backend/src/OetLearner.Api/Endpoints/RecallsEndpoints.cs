using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Entitlements;
using OetLearner.Api.Services.Content;
using OetLearner.Api.Services.Recalls;
using OetLearner.Api.Services.VoiceDesign;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Unified Recalls endpoints. See <c>docs/RECALLS-MODULE-PLAN.md</c> §3.
/// All routes require <c>LearnerOnly</c> authorization.
/// </summary>
public static class RecallsEndpoints
{
    public static IEndpointRouteBuilder MapRecallsEndpoints(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/v1").RequireAuthorization("LearnerOnly");
        var recalls = v1.MapGroup("/recalls");

        // Free-preview access: the recalls snapshot / queue / favourites are open
        // to every logged-in learner. Content is scoped to free-preview terms for
        // non-premium learners inside RecallsService (locked content never leaks),
        // so no subscription gate is applied here. See docs/RECALLS-MODULE-PLAN.md.
        recalls.MapGet("/today", async (HttpContext http, RecallsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetTodayAsync(http.UserId(), ct)));

        recalls.MapGet("/queue", async (
            HttpContext http,
            [FromQuery] int limit,
            IEffectiveEntitlementResolver entitlements,
            RecallsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetQueueAsync(
                http.UserId(), limit, await ResolveIsPremiumAsync(http, entitlements, ct), ct)));

        recalls.MapPost("/star", async (
            HttpContext http,
            RecallsStarRequest request,
            IEffectiveEntitlementResolver entitlements,
            RecallsService svc, CancellationToken ct) =>
            Results.Ok(await svc.StarAsync(
                http.UserId(), request, await ResolveIsPremiumAsync(http, entitlements, ct), ct)));

        recalls.MapGet("/audio/{termId}", async (
            HttpContext http,
            string termId,
            [FromQuery] string? speed,
            RecallsService svc,
            IFileStorage storage,
            IEffectiveEntitlementResolver entitlements,
            CancellationToken ct) =>
        {
            // Click-to-hear pronunciation is a paid-tier feature EXCEPT on curated
            // free-preview terms, which every logged-in learner may use in full.
            // Gate order: admin bypass → eligible subscription → free-preview term;
            // otherwise 402 so the frontend can prompt for upgrade.
            var userId = http.UserId();
            http.Response.Headers.CacheControl = "private, no-store";
            http.Response.Headers.Vary = "Authorization";
            var isAdmin = http.User.IsInRole(ApplicationUserRoles.Admin);
            if (!isAdmin)
            {
                var snapshot = await entitlements.ResolveAsync(userId, ct);
                var eligible = snapshot.HasEligibleSubscription && !snapshot.IsFrozen
                    && snapshot.IsModuleEnabled(ModuleKeys.Recalls);
                if (!eligible && !await svc.IsFreePreviewTermAsync(termId, ct))
                {
                    return Results.Json(
                        new
                        {
                            code = "subscription_required",
                            message = "Pronunciation audio is available for paid candidates only.",
                        },
                        statusCode: StatusCodes.Status402PaymentRequired);
                }
            }

            var audio = await svc.EnsureAudioAsync(userId, termId, speed ?? "normal", ct);
            if (!await storage.ExistsAsync(audio.StorageKey, ct)) return Results.NotFound();

            var stream = await storage.OpenReadAsync(audio.StorageKey, ct);
            return Results.Stream(stream, audio.ContentType, enableRangeProcessing: false);
        });

        recalls.MapGet("/library", async (
            HttpContext http,
            [FromQuery] string? bucket,
            [FromQuery] string? topic,
            IEffectiveEntitlementResolver entitlements,
            RecallsService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetLibraryAsync(
                http.UserId(), bucket, topic, await ResolveIsPremiumAsync(http, entitlements, ct), ct)));

        // ── Spelling practice / test (§3B, §3C, §3D) ──────────────────────────
        // Grading is a direct string comparison against the stored recall word —
        // no AI gateway, no TTS, no credit ledger. Open to every logged-in learner
        // (non-premium learners are scoped to free-preview words inside the
        // service), so a spelling answer never deducts AI credits.
        recalls.MapPost("/spelling/check", async (
            HttpContext http,
            RecallSpellingCheckRequest request,
            IEffectiveEntitlementResolver entitlements,
            RecallSpellingService svc, CancellationToken ct) =>
            Results.Ok(await svc.CheckAsync(
                http.UserId(), request, await ResolveIsPremiumAsync(http, entitlements, ct), ct)));

        // Review Mistakes list — persisted per learner, so it survives logout,
        // app restart and switching device.
        recalls.MapGet("/spelling/mistakes", async (
            HttpContext http,
            IEffectiveEntitlementResolver entitlements,
            RecallSpellingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetMistakesAsync(
                http.UserId(), await ResolveIsPremiumAsync(http, entitlements, ct), ct)));

        // Word set for a mini Spelling Test. Returns ids only — the canonical
        // spelling is withheld until Check so the answer stays hidden.
        recalls.MapGet("/spelling/set", async (
            HttpContext http,
            [FromQuery] string? size,
            [FromQuery] string? source,
            IEffectiveEntitlementResolver entitlements,
            RecallSpellingService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetSetAsync(
                http.UserId(), size, source, await ResolveIsPremiumAsync(http, entitlements, ct), ct)));

        // ── Resume Learning (Listening Recalls) ───────────────────────────────
        // Per-account saved place and studied words per recall set. Open to every
        // learner; counts and words are scoped to what the learner can access.
        var progress = recalls.MapGroup("/progress");

        progress.MapGet("", async (
            HttpContext http,
            IEffectiveEntitlementResolver entitlements,
            RecallProgressService svc, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await svc.GetOverviewAsync(
                http.UserId(), await ResolveIsPremiumAsync(http, entitlements, ct), ct));
        });

        progress.MapPost("/events", async (
            HttpContext http,
            RecallStudyEventRequest request,
            IEffectiveEntitlementResolver entitlements,
            RecallProgressService svc, CancellationToken ct) =>
            Results.Ok(await svc.RecordAsync(
                http.UserId(), request, await ResolveIsPremiumAsync(http, entitlements, ct), ct)))
            .RequireRateLimiting("PerUserWrite");

        progress.MapGet("/{setCode}/resume", async (
            HttpContext http,
            string setCode,
            [FromQuery] int? pageSize,
            IEffectiveEntitlementResolver entitlements,
            RecallProgressService svc, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "private, no-store";
            return Results.Ok(await svc.GetResumeAsync(
                http.UserId(), setCode, pageSize ?? 24, await ResolveIsPremiumAsync(http, entitlements, ct), ct));
        });

        progress.MapPost("/{setCode}/reset", async (
            HttpContext http,
            string setCode,
            IEffectiveEntitlementResolver entitlements,
            RecallProgressService svc, CancellationToken ct) =>
            Results.Ok(await svc.ResetAsync(
                http.UserId(), setCode, await ResolveIsPremiumAsync(http, entitlements, ct), ct)))
            .RequireRateLimiting("PerUserWrite");

        recalls.MapGet("/report/week", async (
            HttpContext http, IEffectiveEntitlementResolver entitlements, RecallsService svc, CancellationToken ct) =>
        {
            if (await RequireRecallEnrolmentAsync(http, entitlements, ct) is { } gate) return gate;
            return Results.Ok(await svc.GetWeeklyReportAsync(http.UserId(), ct));
        });

        recalls.MapGet("/revision-plan", async (
            HttpContext http, IEffectiveEntitlementResolver entitlements, RecallsService svc, CancellationToken ct) =>
        {
            if (await RequireRecallEnrolmentAsync(http, entitlements, ct) is { } gate) return gate;
            return Results.Ok(await svc.GetRevisionPlanAsync(http.UserId(), ct));
        });

        // Admin-only: CSV bulk upload of vocabulary terms (spec §8).
        var adminRecalls = app.MapGroup("/v1/admin/recalls")
            .RequireAuthorization("AdminOnly")
            .RequireRateLimiting("PerUser");
        adminRecalls.MapPost("/bulk-upload", () =>
            Results.Json(new
            {
                code = "legacy_recalls_import_disabled",
                message = "Legacy Recalls bulk upload is disabled for production safety. Use /v1/admin/vocabulary/import/preview and /v1/admin/vocabulary/import with dryRun first."
            }, statusCode: StatusCodes.Status409Conflict))
            .WithAdminWrite("AdminContentWrite");

        // Owner brief 9 Nov 2026: British-English + duplicate audit of every Recall word. Preview runs the real
        // cleanup inside a transaction and rolls it back; apply commits it. Admin click only, never CI, no AI call.
        // 30 Nov 2026: the body may name singular/plural and other variant pairs to merge (none = duplicates only).
        adminRecalls.MapPost("/canonical-audit/preview", async (
            [FromBody] RecallAuditRequest? request,
            HttpContext http,
            RecallCanonicalAuditService audit,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var adminName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
            return Results.Ok(await audit.RunAsync(apply: false, adminId, adminName, ct, request?.MergePairs));
        }).WithAdminWrite("AdminContentWrite");

        adminRecalls.MapPost("/canonical-audit/apply", async (
            [FromBody] RecallAuditRequest? request,
            HttpContext http,
            RecallCanonicalAuditService audit,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var adminName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
            return Results.Ok(await audit.RunAsync(apply: true, adminId, adminName, ct, request?.MergePairs));
        }).WithAdminWrite("AdminContentWrite");

        // 1 Dec 2026: add NEW occurrences (word, count, date) to one recall set. Preview and apply run the same plan;
        // apply refuses anything undecided and any date range already added.
        adminRecalls.MapPost("/increment/preview", async (
            [FromBody] RecallIncrementRequest request,
            HttpContext http,
            RecallIncrementService increments,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var adminName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
            return Results.Ok(await increments.RunAsync(request, apply: false, adminId, adminName, ct));
        }).WithAdminWrite("AdminContentWrite");

        adminRecalls.MapPost("/increment/apply", async (
            [FromBody] RecallIncrementRequest request,
            HttpContext http,
            RecallIncrementService increments,
            CancellationToken ct) =>
        {
            var adminId = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var adminName = http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
            return Results.Ok(await increments.RunAsync(request, apply: true, adminId, adminName, ct));
        }).WithAdminWrite("AdminContentWrite");

        adminRecalls.MapPost("/audio/backfill", async (
            [FromBody] AdminAudioRegenerateRequest? request,
            HttpContext http,
            IVoiceDesignRegenerationService regenService,
            CancellationToken ct) =>
        {
            var body = request ?? new AdminAudioRegenerateRequest(
                AudioType: "recalls",
                Scope: "missing",
                ModelVariant: null,
                VoiceId: null,
                Instructions: null,
                Speed: null,
                Pitch: null,
                Emotion: null,
                ProviderName: "elevenlabs",
                ForceRegenerate: false,
                DryRun: false);

            body = body with
            {
                AudioType = "recalls",
                ProviderName = "elevenlabs",
            };
            var userId = http.User.FindFirst("sub")?.Value ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var result = await regenService.EnqueueBulkRegenerationAsync(body, userId, ct);
            return Results.Ok(result);
        }).WithAdminWrite("AdminAiConfig");

        adminRecalls.MapGet("/audio/batches/{batchId}", async (
            string batchId,
            IVoiceDesignRegenerationService regenService,
            CancellationToken ct) =>
        {
            var batch = await regenService.GetBatchProgressAsync(batchId, ct);
            return batch is null ? Results.NotFound() : Results.Ok(batch);
        }).WithAdminRead("AdminAiConfig");

        adminRecalls.MapPost("/tts/backfill", async (
            [FromQuery] bool? execute,
            HttpContext http,
            IVoiceDesignRegenerationService regenService,
            CancellationToken ct) =>
        {
            var body = new AdminAudioRegenerateRequest(
                AudioType: "recalls",
                Scope: "missing",
                ModelVariant: null,
                VoiceId: null,
                Instructions: null,
                Speed: null,
                Pitch: null,
                Emotion: null,
                ProviderName: "elevenlabs",
                ForceRegenerate: false,
                DryRun: execute != true);
            var userId = http.User.FindFirst("sub")?.Value ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
            var result = await regenService.EnqueueBulkRegenerationAsync(body, userId, ct);
            return Results.Ok(result);
        }).WithAdminWrite("AdminAiConfig");

        return app;
    }

    /// <summary>
    /// Authoritative premium check for content scoping: admins and learners with an
    /// eligible, non-frozen subscription are "premium" (see full content); everyone
    /// else is scoped to free-preview terms. Mirrors the audio endpoint's own gate.
    /// (VocabularyEndpoints' IsPremiumAsync is file-scoped, hence this local twin.)
    /// </summary>
    static async Task<bool> ResolveIsPremiumAsync(
        HttpContext http, IEffectiveEntitlementResolver entitlements, CancellationToken ct)
    {
        if (http.User.IsInRole(ApplicationUserRoles.Admin)) return true;
        var snapshot = await entitlements.ResolveAsync(http.UserId(), ct);
        return snapshot.HasEligibleSubscription && !snapshot.IsFrozen
            && snapshot.IsModuleEnabled(ModuleKeys.Recalls);
    }

    /// <summary>
    /// Locks learner-facing Recalls CONTENT behind active enrolment (spec: recalls
    /// "locked_until_enrolled"). Returns <c>null</c> when access is allowed, otherwise a
    /// 402 result. Admins bypass the gate. Mirrors the audio endpoint's gate: admin role
    /// via <see cref="ClaimsPrincipal.IsInRole"/> and user id via the NameIdentifier claim.
    /// </summary>
    static async Task<IResult?> RequireRecallEnrolmentAsync(
        HttpContext http, IEffectiveEntitlementResolver entitlements, CancellationToken ct)
    {
        if (http.User.IsInRole(ApplicationUserRoles.Admin)) return null;
        var snapshot = await entitlements.ResolveAsync(http.UserId(), ct);
        if (snapshot.HasEligibleSubscription && !snapshot.IsFrozen
            && snapshot.IsModuleEnabled(ModuleKeys.Recalls)) return null;
        return Results.Json(
            new
            {
                code = "enrolment_required",
                message = "Recalls content is available after enrolment.",
            },
            statusCode: StatusCodes.Status402PaymentRequired);
    }
}

file static class RecallsHttpContextExtensions
{
    internal static string UserId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}
