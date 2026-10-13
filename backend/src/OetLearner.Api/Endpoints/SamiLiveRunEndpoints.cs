using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin surface for the Sami LIVE RESPONSE run (owner order, 13 Oct 2026): ask the production candidate
/// chatbot the owner's 200 canonical questions and store what it actually answered. Not the Self-check:
/// that one never calls a generation model; this one drives the real candidate path and spends provider
/// budget, so it needs an acknowledgement and the test learner's id typed a second time, runs one
/// conversation at a time, and is never scheduled and never run in CI.
/// See <c>docs/ai-learning-companion/SAMI-LIVE-RUN.md</c>.
///
/// <para>
/// Authorised like the rest of the companion admin surface (<c>AdminAiConfig</c>); start and cancel use
/// the write limiter. Every answer is stored as an <c>AuditEvent</c> (no schema change), so results
/// survive a restart and are read back from the database, not from memory.
/// </para>
/// </summary>
public static class SamiLiveRunEndpoints
{
    public static IEndpointRouteBuilder MapSamiLiveRunEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/companion/live-run")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        // ── Start (explicit click, acknowledgement and re-typed learner id; never automatic) ──
        group.MapPost("/start", async (
            SamiLiveRunStartRequest request,
            HttpContext http,
            ISamiLiveRunService service,
            CancellationToken ct) =>
        {
            if (request is null)
            {
                return new ApiErrorResult(400, "request_required", "A request body is required.");
            }

            var adminId = AdminId(http);
            var outcome = await service.StartAsync(adminId, http.User.Identity?.Name ?? adminId, request, ct);
            if (outcome.Run is null)
            {
                return new ApiErrorResult(
                    outcome.StatusCode,
                    outcome.Code ?? "refused",
                    outcome.Message ?? "The run was refused.");
            }

            return Results.Ok(new { runId = outcome.Run.RunId, run = outcome.Run });
        })
        .RequireRateLimiting("PerUserWrite");

        // ── Progress: the latest run in this process, else the last recorded run id ──
        group.MapGet("/status", async (
            ISamiLiveRunService service,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var run = service.Get(null);
            string? lastRunId = null;
            if (run is null)
            {
                // No run in memory (a deploy replaced the process): the stored rows are still readable.
                lastRunId = await db.AuditEvents.AsNoTracking()
                    .Where(a => a.ResourceType == SamiLiveRunService.ResourceType
                        && a.Action == SamiLiveRunService.StartedAction)
                    .OrderByDescending(a => a.OccurredAt)
                    .Select(a => a.ResourceId)
                    .FirstOrDefaultAsync(ct);
            }

            return Results.Ok(new { run, lastRunId });
        });

        group.MapGet("/{runId}/status", (string runId, ISamiLiveRunService service) =>
        {
            var run = service.Get(runId);
            return run is null
                ? Results.NotFound(new
                {
                    code = "unknown_run",
                    message = "That run is not in memory on this server. Its stored results can still be read.",
                })
                : Results.Ok(new { run });
        });

        // ── Cancel ───────────────────────────────────────────────────────────
        group.MapPost("/{runId}/cancel", (string runId, HttpContext http, ISamiLiveRunService service) =>
        {
            return service.Cancel(runId, AdminId(http))
                ? Results.Ok(new { runId, cancelling = true })
                : Results.NotFound(new { code = "no_active_run", message = "That run is not running." });
        })
        .RequireRateLimiting("PerUserWrite");

        // ── Results: read from the stored rows, in question order ────────────
        group.MapGet("/{runId}/results", async (
            string runId,
            int? skip,
            int? take,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var offset = Math.Max(0, skip ?? 0);
            var source = db.AuditEvents.AsNoTracking()
                .Where(a => a.ResourceType == SamiLiveRunService.ResourceType
                    && a.ResourceId == runId
                    && a.Action == SamiLiveRunService.ResultAction);

            var total = await source.CountAsync(ct);
            var rows = await source
                .OrderBy(a => a.OccurredAt)
                .ThenBy(a => a.Id)
                .Skip(offset)
                .Take(Math.Clamp(take ?? 200, 1, 1000))
                .Select(a => a.Details)
                .ToListAsync(ct);

            var items = new List<SamiLiveRunResult>(rows.Count);
            foreach (var raw in rows)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;

                try
                {
                    var item = JsonSerializer.Deserialize<SamiLiveRunResult>(raw, SamiLiveRunService.Json);
                    if (item is not null) items.Add(item);
                }
                catch (JsonException)
                {
                    // A row this build cannot read is skipped, never fatal to the page.
                }
            }

            return Results.Ok(new { runId, total, skip = offset, items });
        });

        return app;
    }

    private static string AdminId(HttpContext http) =>
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown-admin";
}
