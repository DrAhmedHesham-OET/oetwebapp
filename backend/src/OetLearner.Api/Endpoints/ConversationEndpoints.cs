using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Services;
using OetLearner.Api.Services.Conversation;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

public static class ConversationEndpoints
{
    public static IEndpointRouteBuilder MapConversationEndpoints(this IEndpointRouteBuilder app)
    {
        var v1 = app.MapGroup("/v1").RequireAuthorization("LearnerOnly");
        var conv = v1.MapGroup("/conversations");

        conv.MapGet("/task-types", async (ConversationService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetTaskTypeCatalogAsync(ct)));

        conv.MapGet("/entitlement", async (HttpContext http, ConversationService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetEntitlementAsync(http.UserId(), ct)));

        conv.MapPost("/", async (HttpContext http, ConversationCreateSessionRequest request, ConversationService svc, CancellationToken ct) =>
            Results.Ok(await svc.CreateSessionAsync(http.UserId(), request, ct)));

        conv.MapGet("/{sessionId}", async (string sessionId, HttpContext http, ConversationService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetSessionAsync(http.UserId(), sessionId, ct)));

        conv.MapPost("/{sessionId}/resume", async (string sessionId, ConversationResumeSessionRequest request, HttpContext http, ConversationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ResumeSessionAsync(http.UserId(), sessionId, request, ct)));

        conv.MapGet("/{sessionId}/transcript/export", async (string sessionId, [FromQuery] string? format, HttpContext http, ConversationService svc, IConversationTranscriptExportService exporter, CancellationToken ct) =>
        {
            var export = await svc.ExportTranscriptAsync(http.UserId(), sessionId, format ?? "txt", exporter, ct);
            return Results.File(export.Content, export.ContentType, export.FileName);
        });

        conv.MapPost("/{sessionId}/complete", async (string sessionId, HttpContext http, ConversationService svc, CancellationToken ct) =>
            Results.Ok(await svc.CompleteSessionAsync(http.UserId(), sessionId, ct)));

        conv.MapGet("/{sessionId}/evaluation", async (string sessionId, HttpContext http, ConversationService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetEvaluationAsync(http.UserId(), sessionId, ct)));

        conv.MapGet("/history", async (HttpContext http, [FromQuery] int page, [FromQuery] int pageSize, ConversationService svc, CancellationToken ct) =>
            Results.Ok(await svc.GetHistoryAsync(http.UserId(), page <= 0 ? 1 : page, pageSize <= 0 ? 10 : pageSize, ct)));

        conv.MapGet("/media/{fileName}", async (string fileName, HttpContext http, LearnerDbContext db, IConversationAudioService audio, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(fileName) || !fileName.Contains('.'))
                return new ApiErrorResult(400, "invalid_filename", "Invalid audio file name.");
            var dot = fileName.LastIndexOf('.');
            var sha = fileName[..dot];
            var ext = fileName[(dot + 1)..];
            if (sha.Length < 4 || sha.Any(c => !Uri.IsHexDigit(c)))
                return new ApiErrorResult(400, "invalid_filename", "Invalid audio file name.");
            // Authorisation is capability-based: this endpoint is LearnerOnly
            // (authenticated) and the file name is the SHA-256 content hash of the
            // audio — a 256-bit unguessable token that is only ever sent to the
            // entitled learner's own client over TLS. We therefore stream any
            // existing content-addressed clip to an authenticated learner.
            //
            // The previous ConversationTurn-ownership join only matched the
            // standalone /conversation feature and 404'd EVERY Speaking role-play
            // AI reply, because Speaking produces its audio through the shared
            // ConversationAudioService without ever creating a ConversationTurn row
            // — which is why the AI patient was silent ("voice unavailable").
            // authn is enforced by the LearnerOnly group; no per-row owner check needed
            var key = $"conversation/audio/{sha[..2]}/{sha.Substring(2, 2)}/{sha}.{ext}";
            var stream = await audio.OpenReadAsync(key, ct);
            if (stream is null) return Results.NotFound();
            var mime = ext.ToLowerInvariant() switch
            {
                "mp3" => "audio/mpeg", "webm" => "audio/webm", "ogg" => "audio/ogg",
                "wav" => "audio/wav", "m4a" => "audio/mp4", _ => "application/octet-stream",
            };
            // Only the partner's own voice (the platform-made mp3) may be kept by the browser. A learner's
            // recording is deleted by ConversationAudioRetentionWorker, so it is never marked immutable.
            var maxAgeDays = Tunables.ConversationMediaCacheMaxAgeDays.Value;
            if (maxAgeDays > 0 && ext.Equals("mp3", StringComparison.OrdinalIgnoreCase))
                http.Response.Headers.CacheControl = $"private, max-age={maxAgeDays * 86400}, immutable";
            return Results.Stream(stream, mime);
        });

        // Backwards-compatibility alias kept for clients that shipped the singular
        // route during the phase-2 rollout planning window.
        v1.MapPost("/conversation/sessions/{sessionId}/resume", async (string sessionId, ConversationResumeSessionRequest request, HttpContext http, ConversationService svc, CancellationToken ct) =>
            Results.Ok(await svc.ResumeSessionAsync(http.UserId(), sessionId, request, ct)));

        return app;
    }
}

file static class ConversationHttpContextExtensions
{
    internal static string UserId(this HttpContext httpContext)
        => httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
           ?? throw new InvalidOperationException("Authenticated user id is required.");
}
