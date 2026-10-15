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

        // ── Assets: the files the attachment pack (SCN_ATTACH) puts on a turn ─────────────────────
        // Held in memory in this process. Synthetic ones are generated on the server (documents and images
        // with no provider call, voice notes with the platform's own text-to-speech); real ones are uploaded.
        group.MapGet("/assets", (SamiLiveAssetStore store) =>
            Results.Ok(new
            {
                roles = SamiLiveAssetRoles.All,
                items = store.All().Select(a => a.ToInfo()).ToList(),
            }));

        group.MapPost("/assets/synthetic", async (
            SamiLiveAssetStore store,
            ICompanionVoiceService voice,
            CancellationToken ct) =>
        {
            var notes = new List<string>();
            var added = new List<SamiLiveAssetInfo>();

            foreach (var asset in SamiSyntheticAssets.BuildDocuments())
            {
                var kept = store.Add(asset, out var refusal);
                if (kept is not null) added.Add(kept.ToInfo());
                else notes.Add($"{asset.Name}: {refusal}");
            }

            foreach (var asset in await SamiSyntheticAssets.BuildVoiceAsync(voice, notes, ct))
            {
                var kept = store.Add(asset, out var refusal);
                if (kept is not null) added.Add(kept.ToInfo());
                else notes.Add($"{asset.Name}: {refusal}");
            }

            return Results.Ok(new { added, notes, total = store.All().Count });
        })
        .RequireRateLimiting("PerUserWrite");

        group.MapPost("/assets", (SamiLiveAssetUpload body, SamiLiveAssetStore store) =>
        {
            if (body is null || string.IsNullOrWhiteSpace(body.Name) || string.IsNullOrWhiteSpace(body.DataBase64))
            {
                return new ApiErrorResult(400, "asset_required", "Send a file name and the file as base64.");
            }

            var role = body.Role?.Trim();
            if (string.IsNullOrEmpty(role) || !SamiLiveAssetRoles.All.Contains(role, StringComparer.OrdinalIgnoreCase))
            {
                return new ApiErrorResult(400, "unknown_role",
                    "Give the asset a role so the pack knows which questions it answers: " + string.Join(", ", SamiLiveAssetRoles.All));
            }

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(body.DataBase64);
            }
            catch (FormatException)
            {
                return new ApiErrorResult(400, "invalid_base64", "The file is not valid base64.");
            }

            var mime = string.IsNullOrWhiteSpace(body.MimeType) ? "application/octet-stream" : body.MimeType.Trim();
            var kind = SamiLiveAssetRoles.KindOfRole(role);
            if (kind == SamiLiveAsset.KindImage && !mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                mime = SamiSyntheticAssets.SniffImageMime(bytes);
            }

            var facts = (body.ExpectedFacts ?? [])
                .Select(f => (IReadOnlyList<string>)(f ?? []).Where(a => !string.IsNullOrWhiteSpace(a)).ToList())
                .Where(f => f.Count > 0)
                .ToList();

            var asset = new SamiLiveAsset(
                Guid.NewGuid().ToString("N"),
                body.Name.Trim(),
                kind,
                mime,
                bytes,
                SamiLiveAsset.SourceUploaded,
                role.ToLowerInvariant(),
                string.IsNullOrWhiteSpace(body.Description) ? "Uploaded by the owner." : body.Description.Trim(),
                facts,
                body.ExpectedText,
                DateTimeOffset.UtcNow);

            var kept = store.Add(asset, out var refusal);
            return kept is null
                ? new ApiErrorResult(409, "asset_refused", refusal ?? "The asset was not accepted.")
                : Results.Ok(new { asset = kept.ToInfo() });
        })
        .RequireRateLimiting("PerUserWrite");

        group.MapDelete("/assets/{id}", (string id, SamiLiveAssetStore store) =>
            store.Remove(id)
                ? Results.Ok(new { removed = id })
                : Results.NotFound(new { code = "unknown_asset", message = "That asset is not in the store." }))
        .RequireRateLimiting("PerUserWrite");

        // ── Clean state: put the TEST learner on a fixed baseline (A0 or A1) and show its fingerprint ──
        group.MapPost("/state/reset", async (
            SamiLiveStateRequest body,
            LearnerDbContext db,
            ISamiTestLearnerState state,
            CancellationToken ct) =>
        {
            var userId = body?.UserId?.Trim();
            if (string.IsNullOrEmpty(userId)
                || !string.Equals(userId, body?.ConfirmUserId?.Trim(), StringComparison.Ordinal))
            {
                return new ApiErrorResult(400, "confirm_user_id_mismatch",
                    "Type the test learner id twice, exactly the same, to confirm the account.");
            }

            if (body?.Confirm != true)
            {
                return new ApiErrorResult(400, "confirmation_required",
                    "Confirm: this deletes the learner's companion memory, availability, journeys, preferences and every study plan.");
            }

            var learner = await db.Users.AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new { u.Role, u.AccountStatus })
                .FirstOrDefaultAsync(ct);
            if (learner is null || !string.Equals(learner.Role, "learner", StringComparison.OrdinalIgnoreCase))
            {
                return new ApiErrorResult(404, "not_a_learner", "That id is not a candidate (learner) account.");
            }

            var baseline = body.Baseline?.Trim();
            if (!SamiTestLearnerState.IsBaseline(baseline))
            {
                return new ApiErrorResult(400, "unknown_baseline", "Baseline must be A0 or A1.");
            }

            var outcome = await state.ResetAsync(userId, baseline!, ct);
            return outcome.Ok
                ? Results.Ok(new { baseline = outcome.Fingerprint!.Baseline, hash = outcome.Fingerprint.Hash, facts = outcome.Fingerprint.Facts, deleted = outcome.Deleted })
                : new ApiErrorResult(500, "state_reset_failed", outcome.Error ?? "The reset failed.");
        })
        .RequireRateLimiting("PerUserWrite");

        group.MapGet("/state/{userId}", async (
            string userId,
            string? baseline,
            ISamiTestLearnerState state,
            CancellationToken ct) =>
        {
            var fingerprint = await state.FingerprintAsync(userId, baseline ?? "current", ct);
            return Results.Ok(new { baseline = fingerprint.Baseline, hash = fingerprint.Hash, facts = fingerprint.Facts });
        });

        return app;
    }

    private static string AdminId(HttpContext http) =>
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown-admin";
}
