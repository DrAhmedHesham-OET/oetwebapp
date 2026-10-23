using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using OetLearner.Api.Data;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiAssistant;
using OetLearner.Api.Services.Companion;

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
    private const int MaxCustomPrompts = 3;
    private const int MaxCustomPromptChars = 6000;
    private static int MaxAudioBytes => OetLearner.Api.Services.TunableConfig.Tunables.AiLeftComparisonMaxAudioMb.Value * 1024 * 1024;

    public static IEndpointRouteBuilder MapAiAssistantProviderComparisonEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/ai-assistant/provider-comparison")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser")
            .WithTags("AI Assistant Admin");

        group.MapGet("/options", async (
            [FromServices] LearnerDbContext db,
            CancellationToken ct) =>
        {
            // Includes the OpenCode Go models the live check verified (qualified `opencode|<id>`).
            var models = await AssistantComparisonRunner.OptionsAsync(db, ct);
            return Results.Ok(new
            {
                models,
                prompts = AssistantComparisonPack.Prompts.Select(p => new { p.Id, p.Title, p.Expectation, p.Test }),
                maxModels = MaxModels,
            });
        });

        group.MapPost("/", async (
            [FromBody] StartProviderComparisonRequest? request,
            [FromServices] IAssistantComparisonRunner runner,
            [FromServices] LearnerDbContext db,
            HttpContext ctx,
            CancellationToken ct) =>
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

            var allowed = (await AssistantComparisonRunner.OptionsAsync(db, ct)).Select(o => o.Model).ToHashSet(StringComparer.Ordinal);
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

            // Admin-supplied prompts (for example a transcribed voice note) are sent to every model
            // exactly like the fixed pack. Capped so a run stays a handful of calls per model.
            var custom = (request?.CustomPrompts ?? [])
                .Where(c => !string.IsNullOrWhiteSpace(c.Text))
                .Take(MaxCustomPrompts)
                .Select((c, i) => new ComparisonPrompt(
                    $"custom-{i + 1}",
                    string.IsNullOrWhiteSpace(c.Title) ? $"Custom prompt {i + 1}" : c.Title.Trim(),
                    string.IsNullOrWhiteSpace(c.Expectation) ? "Judge against the brief you gave." : c.Expectation.Trim(),
                    c.Text.Trim().Length > MaxCustomPromptChars ? c.Text.Trim()[..MaxCustomPromptChars] : c.Text.Trim(),
                    Test: c.Test ?? 0))
                .ToList();

            var run = runner.Start(adminId, requested, prompts.Concat(custom).ToList());
            return Results.Accepted($"/v1/admin/ai-assistant/provider-comparison/{run.Id}", new { runId = run.Id });
        }).RequireRateLimiting("PerUserWrite");

        // The voice-note test. The platform's own speech-to-text path (the same service Sami's voice
        // input uses) transcribes the file ONCE; the admin adds that transcript as a custom prompt so
        // every model receives the identical text. The response names the STT provider and duration,
        // which is the "which speech-to-text path was used" record.
        group.MapPost("/transcribe", async (
            IFormFile? audio,
            [FromForm] string? script,
            [FromForm] string? ttsLocale,
            [FromForm] string? reference,
            [FromServices] ICompanionVoiceService voice,
            CancellationToken ct) =>
        {
            byte[] bytes;
            string mime;
            var synthetic = false;

            if (audio is { Length: > 0 })
            {
                if (audio.Length > MaxAudioBytes)
                    return new ApiErrorResult(413, "audio_too_large", "That recording is larger than 15 MB.");

                await using var buffer = new MemoryStream((int)audio.Length);
                await audio.CopyToAsync(buffer, ct);
                bytes = buffer.ToArray();
                mime = string.IsNullOrWhiteSpace(audio.ContentType) ? "audio/webm" : audio.ContentType;
            }
            else if (!string.IsNullOrWhiteSpace(script))
            {
                // A known script spoken by the platform's own text-to-speech: a repeatable voice note
                // whose true text is known, so the transcript can be scored. Synthetic speech is cleaner
                // than a real recording; the response says so.
                var spoken = await voice.SpeakAsync(
                    script.Trim(),
                    string.IsNullOrWhiteSpace(ttsLocale) ? "en-GB" : ttsLocale.Trim(),
                    ct);
                if (!spoken.Ok)
                {
                    return Results.Ok(new
                    {
                        ok = false,
                        text = string.Empty,
                        provider = (string?)null,
                        language = (string?)null,
                        durationMs = 0,
                        locale = CompanionVoiceService.AutoLanguage,
                        synthetic = true,
                        wer = (double?)null,
                        referenceWords = (int?)null,
                        error = "tts_" + (spoken.Error ?? "failed"),
                    });
                }

                bytes = spoken.Audio;
                mime = string.IsNullOrWhiteSpace(spoken.MimeType) ? "audio/mpeg" : spoken.MimeType;
                synthetic = true;
            }
            else
            {
                return new ApiErrorResult(400, "audio_empty", "Choose an audio file or give a script to speak.");
            }

            // The same automatic-language request the production voice-note path now sends.
            var transcript = await voice.TranscribeAsync(bytes, mime, CompanionVoiceService.AutoLanguage, ct);

            double? wer = null;
            int? referenceWords = null;
            if (transcript.Ok && !string.IsNullOrWhiteSpace(reference))
            {
                var scored = ComparisonTextMetrics.WordErrorRate(reference, transcript.Text);
                wer = scored.Rate;
                referenceWords = scored.ReferenceWords;
            }

            return Results.Ok(new
            {
                ok = transcript.Ok,
                text = transcript.Text,
                provider = transcript.Provider,
                language = transcript.Language,
                durationMs = transcript.DurationMs,
                locale = CompanionVoiceService.AutoLanguage,
                synthetic,
                wer,
                referenceWords,
                error = transcript.Error,
            });
        }).RequireRateLimiting("PerUserWrite").DisableAntiforgery();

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
                prompts = run.Prompts.Select(p => new { p.Id, p.Title, p.Expectation, p.Test, p.ChainId }),
                perModel,
                results,
            });
        });

        return app;
    }
}

public sealed record StartProviderComparisonRequest(
    List<string>? Models,
    List<string>? PromptIds,
    List<ComparisonCustomPrompt>? CustomPrompts = null);

/// <summary>An admin-supplied prompt (for example the transcript of a voice note).</summary>
public sealed record ComparisonCustomPrompt(string? Title, string Text, string? Expectation = null, int? Test = null);
