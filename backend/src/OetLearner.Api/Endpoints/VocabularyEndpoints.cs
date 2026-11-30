using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Entitlements;

namespace OetLearner.Api.Endpoints;

public static class VocabularyEndpoints
{
    public static IEndpointRouteBuilder MapVocabularyEndpoints(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/v1").RequireAuthorization("LearnerOnly");
        var vocab = v1.MapGroup("/vocabulary");

        // ── Term browse (auth required) ──────────────────────────────────
        vocab.MapGet("/terms", async (
            HttpContext http,
            [FromQuery] string? examTypeCode,
            [FromQuery] string? category,
            [FromQuery] string? profession,
            [FromQuery] string? search,
            [FromQuery] string? recallSet,
            // Nullable on purpose: a non-nullable value-type query param is REQUIRED
            // in minimal APIs (missing → 400). Callers omit this unless the "Free
            // Preview Recalls" filter is active, so it must be optional. Null → false.
            [FromQuery] bool? freePreviewOnly,
            // "compound-words" or "hyphenated-words": an extra list alongside the category.
            [FromQuery] string? wordList,
            // Adds the counts beside the filters, from the same request as the list.
            [FromQuery] bool? includeFacets,
            [FromQuery] int page,
            [FromQuery] int pageSize,
            VocabularyService svc,
            IEffectiveEntitlementResolver entitlements,
            CancellationToken ct) =>
            Results.Ok(await svc.GetTermsAsync(
                string.IsNullOrWhiteSpace(examTypeCode) ? "oet" : examTypeCode,
                category, profession, search,
                page <= 0 ? 1 : page,
                // 500 matches the largest page size the Recalls catalogue offers.
                pageSize <= 0 ? 20 : Math.Min(pageSize, 500),
                ct,
                recallSet,
                await http.IsPremiumAsync(entitlements, ct),
                freePreviewOnly == true,
                userId: http.UserId(),
                wordList: wordList,
                includeFacets: includeFacets == true)));

        // Recall-set registry (year/source dimension). Public to authenticated
        // learners so the browse + recalls UI can render filter chips.
        vocab.MapGet("/recall-sets", async (
            HttpContext http,
            [FromQuery] string? examTypeCode,
            [FromQuery] string? profession,
            VocabularyService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetRecallSetsAsync(examTypeCode, profession, ct, http.UserId())));

        vocab.MapGet("/terms/lookup", async (
            HttpContext http,
            [FromQuery] string q,
            [FromQuery] string? examTypeCode,
            VocabularyService svc,
            IEffectiveEntitlementResolver entitlements,
            CancellationToken ct) =>
            Results.Ok(await svc.LookupAsync(q, examTypeCode, ct, await http.IsPremiumAsync(entitlements, ct))));

        vocab.MapGet("/terms/{termId}", async (HttpContext http, string termId, VocabularyService svc, IEffectiveEntitlementResolver entitlements, CancellationToken ct) =>
            Results.Ok(await svc.GetTermAsync(termId, ct, await http.IsPremiumAsync(entitlements, ct))));

        vocab.MapGet("/categories", async (
            HttpContext http,
            [FromQuery] string? examTypeCode,
            [FromQuery] string? profession,
            [FromQuery] string? recallSet,
            VocabularyService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetCategoriesAsync(examTypeCode, profession, ct, recallSet, http.UserId())));

        // ── Learner list ─────────────────────────────────────────────────
        vocab.MapGet("/my-list", async (
            HttpContext http,
            [FromQuery] string? mastery,
            [FromQuery] string? termId,
            [FromQuery] int? page,
            [FromQuery] int? pageSize,
            VocabularyService svc,
            IEffectiveEntitlementResolver entitlements,
            CancellationToken ct) =>
        {
            var isPremium = await http.IsPremiumAsync(entitlements, ct);

            // No pagination parameters keeps the original top-level array shape
            // for external/legacy callers. Supplying either parameter opts into
            // the version-safe page envelope.
            if (page is null && pageSize is null)
            {
                return Results.Ok(await svc.GetMyVocabularyAsync(
                    http.UserId(), mastery, ct, isPremium, termId));
            }

            return Results.Ok(await svc.GetMyVocabularyPageAsync(
                http.UserId(),
                mastery,
                page is > 0 ? page.Value : 1,
                pageSize is > 0 ? Math.Min(pageSize.Value, 100) : 20,
                ct,
                isPremium,
                termId));
        });

        vocab.MapPost("/my-list/{termId}", async (HttpContext http, string termId, AddToMyVocabularyRequest? body, VocabularyService svc, IEffectiveEntitlementResolver entitlements, CancellationToken ct) =>
        {
            var isPremium = await http.IsPremiumAsync(entitlements, ct);
            return Results.Ok(await svc.AddToMyVocabularyAsync(http.UserId(), termId, body?.SourceRef, isPremium, ct));
        });

        vocab.MapDelete("/my-list/{termId}", async (HttpContext http, string termId, VocabularyService svc, CancellationToken ct) =>
            Results.Ok(await svc.RemoveFromMyVocabularyAsync(http.UserId(), termId, ct)));

        // ── Flashcards ───────────────────────────────────────────────────
        vocab.MapGet("/flashcards/due", async (HttpContext http, [FromQuery] int limit, VocabularyService svc, IEffectiveEntitlementResolver entitlements, CancellationToken ct) =>
            Results.Ok(await svc.GetDueFlashcardsAsync(http.UserId(), limit <= 0 ? 20 : Math.Min(limit, 100), ct, await http.IsPremiumAsync(entitlements, ct))));

        vocab.MapPost("/flashcards/{lvId}/review", async (HttpContext http, Guid lvId, FlashcardReviewRequestV2 request, VocabularyService svc, CancellationToken ct) =>
            Results.Ok(await svc.SubmitFlashcardReviewAsync(http.UserId(), lvId, request.Quality, ct)));

        // ── Daily set ────────────────────────────────────────────────────
        vocab.MapGet("/daily-set", async (HttpContext http, [FromQuery] int count, VocabularyService svc, IEffectiveEntitlementResolver entitlements, CancellationToken ct) =>
            Results.Ok(await svc.GetDailySetAsync(http.UserId(), count <= 0 ? 10 : Math.Min(count, 50), ct, await http.IsPremiumAsync(entitlements, ct))));

        // ── Stats ────────────────────────────────────────────────────────
        vocab.MapGet("/stats", async (HttpContext http, VocabularyService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetStatsAsync(http.UserId(), ct)));

        // ── Quiz ─────────────────────────────────────────────────────────
        vocab.MapGet("/quiz", async (HttpContext http, [FromQuery] int count, [FromQuery] string? format, VocabularyService svc, IEffectiveEntitlementResolver entitlements, CancellationToken ct) =>
        {
            var resolvedFormat = string.IsNullOrWhiteSpace(format) ? "definition_match" : format.ToLowerInvariant();
            var isPremium = await http.IsPremiumAsync(entitlements, ct);
            if (!isPremium && resolvedFormat != "definition_match")
            {
                return Results.Json(new
                {
                    code = "VOCAB_PREMIUM_REQUIRED",
                    message = "This quiz format is part of the premium plan.",
                    freeFormat = "definition_match",
                }, statusCode: 402);
            }
            return Results.Ok(await svc.GetQuizAsync(http.UserId(), count <= 0 ? 10 : Math.Min(count, 25), resolvedFormat, ct, isPremium));
        });

        vocab.MapPost("/quiz/submit", async (HttpContext http, VocabQuizSubmissionV2 submission, VocabularyService svc, CancellationToken ct) =>
            Results.Ok(await svc.SubmitQuizAsync(http.UserId(), submission, ct)));

        vocab.MapGet("/quiz/history", async (HttpContext http, [FromQuery] int page, [FromQuery] int pageSize, VocabularyService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetQuizHistoryAsync(
                http.UserId(),
                page <= 0 ? 1 : page,
                pageSize <= 0 ? 20 : Math.Min(pageSize, 100),
                ct)));

        // ── Gloss (grounded AI) ──────────────────────────────────────────
        vocab.MapPost("/gloss", async (HttpContext http, VocabularyGlossRequest request, VocabularyGlossService svc, CancellationToken ct) =>
            Results.Ok(await svc.GlossAsync(http.UserId(), request, ct)))
            .RequireRateLimiting("PerUserWrite");

        return app;
    }
}

file static class VocabularyHttpContextExtensions
{
    internal static string UserId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");

    /// <summary>
    /// Heuristic premium check that tolerates environments where the premium
    /// claim isn't wired yet. Accepts any of:
    ///   - claim "subscription_tier" in {premium, pro, sponsor}
    ///   - claim "entitlements" containing "vocabulary_premium"
    ///   - role "admin" (admins bypass the premium gate)
    /// Falls back to <c>false</c> when nothing matches.
    /// </summary>
    internal static bool IsPremium(this HttpContext httpContext)
    {
        var user = httpContext.User;
        if (user.IsInRole(ApplicationUserRoles.Admin) || user.IsInRole("Admin")) return true;
        var tier = user.FindFirstValue("subscription_tier")?.ToLowerInvariant();
        if (tier is "premium" or "pro" or "sponsor" or "paid") return true;
        var entitlements = user.FindAll("entitlement").Select(c => c.Value)
            .Concat(user.FindAll("entitlements").SelectMany(c => (c.Value ?? "").Split(',')))
            .Select(s => s.Trim())
            .ToList();
        return entitlements.Contains("vocabulary_premium", StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Authoritative async premium check. First tries the fast JWT claim path;
    /// if the claim is absent (sessions predating the subscription_tier JWT fix)
    /// it falls back to a real-time DB lookup via <see cref="IEffectiveEntitlementResolver"/>.
    /// This ensures paid subscribers are never locked out regardless of session age.
    /// </summary>
    internal static async Task<bool> IsPremiumAsync(
        this HttpContext httpContext,
        IEffectiveEntitlementResolver resolver,
        CancellationToken ct)
    {
        // Fast path: admin bypass and JWT claim check (no DB hit)
        if (httpContext.IsPremium()) return true;

        // Authoritative fallback: real-time DB subscription check
        // (covers existing sessions that predate the subscription_tier JWT claim)
        var snapshot = await resolver.ResolveAsync(httpContext.UserId(), ct);
        return snapshot.HasEligibleSubscription && !snapshot.IsFrozen;
    }
}
