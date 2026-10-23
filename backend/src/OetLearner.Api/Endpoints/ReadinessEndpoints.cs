using System.Security.Claims;
using System.Text.Json;
using OetLearner.Api.Contracts;
using OetLearner.Api.Domain;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Readiness;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Learner-facing readiness. It is an EVIDENCE STATUS, not a forecast: each sub-test reads Target met, Below target or
/// Insufficient evidence from the learner's own Goals target and only valid scored results. The 0-100 gauge, the fixed 70%
/// targets and the target-date probability were retired because none of them was validated; the weekly history, forecast and
/// risk-probability endpoints that fed them are gone with them.
/// </summary>
public static class ReadinessEndpoints
{
    public static IEndpointRouteBuilder MapReadinessEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/readiness")
            .RequireAuthorization("LearnerOnly")
            .WithTags("Learner Readiness");

        // Always computed from the live evidence, so a grade that has just landed is visible on the next read.
        group.MapGet(string.Empty, async (
            HttpContext http,
            string? tz,
            ReadinessComputationService service,
            CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.GetLiveAsync(UserId(http), tz, ct));
        });

        // Kept for older app builds that still call it: there is nothing to refresh, the view is already live.
        group.MapPost("/refresh", async (
            HttpContext http,
            string? tz,
            ReadinessComputationService service,
            CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Ok(await service.GetLiveAsync(UserId(http), tz, ct));
        }).RequireRateLimiting("PerUserWrite");

        return app;
    }

    /// <summary>The staff-facing projection of a stored snapshot (Admin > Readiness). Never served to a learner.</summary>
    internal static ReadinessResponse ToResponse(ReadinessSnapshot snapshot)
    {
        var payload = JsonSupport.Deserialize<JsonElement>(snapshot.PayloadJson, default);
        var targetDate = TryGetString(payload, "targetDate") ?? string.Empty;
        var weeksRemaining = TryGetInt(payload, "weeksRemaining") ?? 0;

        SubtestReadinessDto[] subtests = [];
        if (payload.ValueKind == JsonValueKind.Object
            && payload.TryGetProperty("subTests", out var subtestsEl)
            && subtestsEl.ValueKind == JsonValueKind.Array)
        {
            subtests = subtestsEl.EnumerateArray().Select(el =>
            {
                var latest = TryGetInt(el, "latestScore");
                var target = TryGetInt(el, "target");
                var scored = TryGetInt(el, "scored") ?? 0;
                return new SubtestReadinessDto(
                    Code: TryGetString(el, "code") ?? string.Empty,
                    Name: TryGetString(el, "name") ?? string.Empty,
                    Current: latest.HasValue ? Math.Round(latest.Value / 5m, 2) : 0m,
                    Target: target.HasValue ? Math.Round(target.Value / 5m, 2) : 0m,
                    Status: TryGetString(el, "statusLabel") ?? "Insufficient evidence",
                    IsWeakest: string.Equals(TryGetString(el, "name"), TryGetString(payload, "weakestSubtest"), StringComparison.OrdinalIgnoreCase),
                    ConfidenceBand: scored == 0 ? "None" : scored <= 2 ? "Low" : "High",
                    DataPoints: scored);
            }).ToArray();
        }

        BlockerDto[] blockers = [];
        if (payload.ValueKind == JsonValueKind.Object
            && payload.TryGetProperty("actions", out var actionsEl)
            && actionsEl.ValueKind == JsonValueKind.Array)
        {
            blockers = actionsEl.EnumerateArray().Select(el => new BlockerDto(
                Id: TryGetString(el, "id") ?? string.Empty,
                Title: TryGetString(el, "title") ?? string.Empty,
                Description: TryGetString(el, "description") ?? string.Empty,
                ActionLabel: TryGetString(el, "actionLabel") ?? string.Empty,
                ActionHref: TryGetString(el, "actionHref") ?? string.Empty,
                ImpactScore: 0m,
                Severity: TryGetString(el, "severity") ?? "medium")).ToArray();
        }

        return new ReadinessResponse(
            TargetDate: targetDate,
            WeeksRemaining: weeksRemaining,
            OverallReadiness: snapshot.OverallReadiness,
            OverallRisk: snapshot.OverallRisk,
            TargetDateProbability: null,
            WeakestSubtest: snapshot.WeakestSubtest,
            RecommendedStudyHoursPerWeek: snapshot.RecommendedStudyHoursPerWeek,
            RecommendedStudyHoursRationale: string.Empty,
            ConfidenceLevel: snapshot.ConfidenceLevel,
            DataPointCount: snapshot.DataPointCount,
            SubTests: subtests,
            Vocabulary: new VocabularyReadinessDto(snapshot.VocabularyReadiness, 100, 0, ReadinessComputationService.VocabularyMasteryTarget, 0, 0),
            Blockers: blockers,
            RiskFactors: [],
            Evidence: new EvidenceDto(
                snapshot.DataPointCount > 0 ? "live" : "no_evidence",
                0,
                0,
                0,
                0,
                TryGetString(payload, "headline") ?? string.Empty,
                snapshot.ComputedAt),
            ComputedAt: snapshot.ComputedAt,
            ExpiresAt: snapshot.ExpiresAt,
            Version: snapshot.Version);
    }

    private static string? TryGetString(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? TryGetInt(JsonElement el, string name)
        => el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    private static string UserId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}
