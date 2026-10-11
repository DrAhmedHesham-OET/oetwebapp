using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiAssistant;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin-only, on-demand provider comparison for Sami:
/// <c>GET .../provider-comparison/options</c>, <c>POST .../provider-comparison</c> (starts a run),
/// <c>GET .../provider-comparison/{runId}</c> (poll).
///
/// <para>
/// Why it exists: the owner chooses Sami's model on intelligence, accuracy, Arabic / English /
/// mixed understanding, latency and real cost, and vendor claims are not evidence. This sends the
/// SAME fixed pack of prompts, with the SAME system prompt, to each selected route through the
/// real assistant gateway, and reports per call: exact provider, exact model, latency, input and
/// output tokens, cost, success or failure and the answer. Every call is also an ordinary usage
/// row, so it appears in <c>/admin/ai-assistant/analytics</c> with its route tag.
/// </para>
///
/// <para>
/// It runs only when an admin presses the button — never on a schedule, never in CI — and it
/// costs real provider calls (a handful of short prompts per model). It does not touch any
/// learner conversation, entitlement, saved route order or provider setting.
/// </para>
/// </summary>
public static class AiAssistantProviderComparisonEndpoints
{
    private const int MaxModels = 4;

    public static IEndpointRouteBuilder MapAiAssistantProviderComparisonEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/ai-assistant/provider-comparison")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser")
            .WithTags("AI Assistant Admin");

        group.MapGet("/options", () => Results.Ok(new
        {
            models = AssistantComparisonRunner.Options(),
            prompts = AssistantComparisonPack.Prompts.Select(p => new { p.Id, p.Title, p.Expectation }),
            maxModels = MaxModels,
        }));

        group.MapPost("/", (
            [FromBody] StartProviderComparisonRequest? request,
            [FromServices] IAssistantComparisonRunner runner,
            HttpContext ctx) =>
        {
            var adminId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(adminId)) return Results.Unauthorized();

            var requested = (request?.Models ?? [])
                .Where(m => !string.IsNullOrWhiteSpace(m))
                .Select(m => m.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (requested.Count == 0)
                throw ApiException.Validation("COMPARISON_MODELS_REQUIRED", "Choose at least one model to compare.");
            if (requested.Count > MaxModels)
                throw ApiException.Validation("COMPARISON_TOO_MANY_MODELS", $"Compare at most {MaxModels} models at a time.");

            var allowed = AssistantComparisonRunner.Options().Select(o => o.Model).ToHashSet(StringComparer.Ordinal);
            var unknown = requested.Where(m => !allowed.Contains(m)).ToList();
            if (unknown.Count > 0)
                throw ApiException.Validation("COMPARISON_UNKNOWN_MODEL", "Unknown model: " + string.Join(", ", unknown) + ".");

            var prompts = AssistantComparisonPack.Prompts;
            if (request?.PromptIds is { Count: > 0 } ids)
            {
                prompts = AssistantComparisonPack.Prompts.Where(p => ids.Contains(p.Id)).ToList();
                if (prompts.Count == 0)
                    throw ApiException.Validation("COMPARISON_UNKNOWN_PROMPT", "None of the requested prompts exist.");
            }

            var run = runner.Start(adminId, requested, prompts);
            return Results.Accepted($"/v1/admin/ai-assistant/provider-comparison/{run.Id}", new { runId = run.Id });
        }).RequireRateLimiting("PerUserWrite");

        group.MapGet("/{runId}", (
            string runId,
            [FromServices] IAssistantComparisonRunner runner,
            HttpContext ctx) =>
        {
            var adminId = ctx.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(adminId)) return Results.Unauthorized();

            var run = runner.Get(runId, adminId);
            if (run is null) return Results.NotFound();

            var results = run.Snapshot();
            var perModel = run.Models.Select(model =>
            {
                var mine = results.Where(r => string.Equals(r.Model, model, StringComparison.Ordinal)).ToList();
                var ok = mine.Where(r => r.Ok).ToList();
                var latencies = ok.Select(r => r.LatencyMs).OrderBy(x => x).ToArray();
                return new
                {
                    model,
                    providerId = mine.Select(r => r.ProviderId).FirstOrDefault(p => !string.IsNullOrEmpty(p)),
                    done = mine.Count,
                    successes = ok.Count,
                    failures = mine.Count - ok.Count,
                    successRate = mine.Count == 0 ? (double?)null : (double)ok.Count / mine.Count,
                    avgLatencyMs = latencies.Length == 0 ? (double?)null : Math.Round(latencies.Average(), 0),
                    p95LatencyMs = latencies.Length == 0
                        ? (int?)null
                        : latencies[Math.Clamp((int)Math.Ceiling(0.95 * latencies.Length) - 1, 0, latencies.Length - 1)],
                    inputTokens = mine.Sum(r => (long)(r.InputTokens ?? 0)),
                    outputTokens = mine.Sum(r => (long)(r.OutputTokens ?? 0)),
                    costUsd = Math.Round(mine.Sum(r => r.CostUsd ?? 0m), 6),
                    // A call with no usage row has no recorded cost; say how many, so a total
                    // is never read as complete when it is not.
                    callsWithoutUsage = mine.Count(r => r.UsageRecordId is null),
                };
            }).ToArray();

            return Results.Ok(new
            {
                runId = run.Id,
                status = run.Status,
                error = run.Error,
                startedAt = run.StartedAt,
                completedAt = run.CompletedAt,
                totalCalls = run.TotalCalls,
                doneCalls = results.Count,
                models = run.Models,
                prompts = run.Prompts.Select(p => new { p.Id, p.Title, p.Expectation }),
                perModel,
                results,
            });
        });

        return app;
    }
}

public sealed record StartProviderComparisonRequest(List<string>? Models, List<string>? PromptIds);
