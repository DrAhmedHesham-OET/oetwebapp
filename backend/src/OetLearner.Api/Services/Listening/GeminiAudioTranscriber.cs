using System.Diagnostics;
using System.Text;
using System.Text.Json;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// One audio-in, text-out call to Google Gemini's native GenerateContent endpoint, used to transcribe a
// Listening paper's own audio when its Audio Script was never supplied (owner brief, 21 Oct 2026).
//
// It is deliberately thin: it sends the audio and the instruction, reads the answer, and reports what the provider
// said (text, why it stopped, token counts). It does NOT decide whether a transcript is acceptable, record usage or
// retry; ListeningScriptTranscriptionService owns the operation lease, the usage record and every check, so that
// exactly one usage row exists per physical provider call.
//
// The key is the platform's: the `gemini-text` row's own key, or the live-voice Gemini key it shares when none is
// pasted on the row (AiProviderRegistry.GetPlatformKeyAsync). It is never read from, written to or logged by
// anything else here.
// ═════════════════════════════════════════════════════════════════════════════

/// <summary>What one finished audio transcription call returned.</summary>
/// <param name="Text">Everything the model wrote (thinking parts excluded); empty when it wrote nothing.</param>
/// <param name="FinishReason"><c>STOP</c> when the model finished by itself; anything else (<c>MAX_TOKENS</c>, <c>SAFETY</c>, <c>BLOCKED:...</c>) means the text is not a complete transcript.</param>
public sealed record GeminiAudioTranscript(
    string Text,
    string? FinishReason,
    int PromptTokens,
    int CompletionTokens,
    string Model,
    int LatencyMs,
    decimal CostUsd);

/// <summary>The provider could not be asked, or answered with an error status.</summary>
public sealed class GeminiAudioTranscriptionException(string code, string message, bool retryable) : Exception(message)
{
    public string Code { get; } = code;

    /// <summary>True for a status that is worth asking again (rate limit, overload, server error).</summary>
    public bool Retryable { get; } = retryable;
}

public interface IGeminiAudioTranscriber
{
    string ProviderCode { get; }

    /// <summary>The provider row exists, is active and a platform key resolves for it.</summary>
    Task<bool> IsConfiguredAsync(CancellationToken ct);

    /// <summary>The model a call will use, as read from the provider row.</summary>
    Task<string> ResolveModelAsync(CancellationToken ct);

    Task<GeminiAudioTranscript> TranscribeAsync(byte[] audio, string mimeType, string instruction, CancellationToken ct);
}

public sealed class GeminiAudioTranscriber(
    IAiProviderRegistry registry,
    IHttpClientFactory httpClientFactory) : IGeminiAudioTranscriber
{
    /// <summary>The registry row of the owner's Gemini route (the same row the Writing grading fallback uses).</summary>
    public const string Provider = "gemini-text";

    private const string DefaultModel = "gemini-3.5-flash";

    // The row's own BaseUrl is the OpenAI-compatible endpoint; audio needs the native one.
    private const string NativeBaseUrl = "https://generativelanguage.googleapis.com/v1beta";

    // Generous on purpose: a thinking model spends part of this budget before it writes a word, and a transcript that is
    // cut short is worse than one that cost a few extra tokens. The longest section is about 1,300 spoken words.
    private const int MaxOutputTokens = 32_768;

    public string ProviderCode => Provider;

    public async Task<bool> IsConfiguredAsync(CancellationToken ct)
    {
        var row = await registry.FindByCodeAsync(Provider, ct);
        if (row is null || !row.IsActive) return false;
        return !string.IsNullOrWhiteSpace(await registry.GetPlatformKeyAsync(Provider, ct));
    }

    public async Task<string> ResolveModelAsync(CancellationToken ct)
    {
        var row = await registry.FindByCodeAsync(Provider, ct);
        return string.IsNullOrWhiteSpace(row?.DefaultModel) ? DefaultModel : row!.DefaultModel.Trim();
    }

    public async Task<GeminiAudioTranscript> TranscribeAsync(
        byte[] audio, string mimeType, string instruction, CancellationToken ct)
    {
        if (audio.Length == 0)
        {
            throw new GeminiAudioTranscriptionException("audio_empty", "The audio file is empty.", retryable: false);
        }

        var row = await registry.FindByCodeAsync(Provider, ct);
        if (row is null || !row.IsActive)
        {
            throw new GeminiAudioTranscriptionException("provider_inactive", "The Gemini provider row is missing or inactive.", retryable: false);
        }

        var apiKey = await registry.GetPlatformKeyAsync(Provider, ct);
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new GeminiAudioTranscriptionException("provider_keyless", "No Gemini API key resolves for the platform.", retryable: false);
        }

        var model = string.IsNullOrWhiteSpace(row.DefaultModel) ? DefaultModel : row.DefaultModel.Trim();
        var modelPath = model.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? model : $"models/{model}";

        var payload = new Dictionary<string, object?>
        {
            ["contents"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["role"] = "user",
                    ["parts"] = new object[]
                    {
                        new Dictionary<string, object?> { ["text"] = instruction },
                        new Dictionary<string, object?>
                        {
                            ["inline_data"] = new Dictionary<string, object?>
                            {
                                ["mime_type"] = mimeType,
                                ["data"] = Convert.ToBase64String(audio),
                            },
                        },
                    },
                },
            },
            ["generationConfig"] = new Dictionary<string, object?>
            {
                ["temperature"] = 0,
                ["maxOutputTokens"] = MaxOutputTokens,
            },
        };

        var client = httpClientFactory.CreateClient("GeminiNativeClient");
        client.BaseAddress = new Uri(NativeBaseUrl + "/");

        var stopwatch = Stopwatch.StartNew();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{modelPath}:generateContent")
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
        using var response = await client.SendAsync(request, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        stopwatch.Stop();

        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            throw new GeminiAudioTranscriptionException(
                $"http_{status}",
                $"Gemini returned {status}: {ReadErrorMessage(body)}",
                retryable: status is 408 or 429 or >= 500);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            throw new GeminiAudioTranscriptionException("invalid_response", "Gemini returned a body that is not JSON.", retryable: true);
        }

        using (document)
        {
            var root = document.RootElement;
            var text = new StringBuilder();
            string? finish = null;

            if (root.TryGetProperty("candidates", out var candidates)
                && candidates.ValueKind == JsonValueKind.Array
                && candidates.GetArrayLength() > 0)
            {
                var first = candidates[0];
                if (first.TryGetProperty("finishReason", out var reason) && reason.ValueKind == JsonValueKind.String)
                {
                    finish = reason.GetString();
                }

                if (first.TryGetProperty("content", out var content)
                    && content.ValueKind == JsonValueKind.Object
                    && content.TryGetProperty("parts", out var parts)
                    && parts.ValueKind == JsonValueKind.Array)
                {
                    foreach (var part in parts.EnumerateArray())
                    {
                        // A thinking model may return its reasoning as parts flagged "thought"; they are not transcript.
                        if (part.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True) continue;
                        if (part.TryGetProperty("text", out var piece) && piece.ValueKind == JsonValueKind.String)
                        {
                            text.Append(piece.GetString());
                        }
                    }
                }
            }
            else if (root.TryGetProperty("promptFeedback", out var feedback)
                && feedback.ValueKind == JsonValueKind.Object
                && feedback.TryGetProperty("blockReason", out var block)
                && block.ValueKind == JsonValueKind.String)
            {
                finish = $"BLOCKED:{block.GetString()}";
            }

            var promptTokens = 0;
            var completionTokens = 0;
            if (root.TryGetProperty("usageMetadata", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                promptTokens = ReadInt(usage, "promptTokenCount");
                // Thinking tokens are billed as output.
                completionTokens = ReadInt(usage, "candidatesTokenCount") + ReadInt(usage, "thoughtsTokenCount");
            }

            var cost = row.PricePer1kPromptTokens * promptTokens / 1000m
                       + row.PricePer1kCompletionTokens * completionTokens / 1000m;

            return new GeminiAudioTranscript(
                text.ToString().Trim(),
                finish,
                promptTokens,
                completionTokens,
                model,
                (int)Math.Min(stopwatch.ElapsedMilliseconds, int.MaxValue),
                cost);
        }
    }

    private static int ReadInt(JsonElement parent, string name)
        => parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : 0;

    /// <summary>The provider's own message for an error body, bounded; never the request (which holds no key) or the audio.</summary>
    internal static string ReadErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "empty response body";
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object)
            {
                var status = error.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
                var message = error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                return Truncate($"{status} {message}".Trim(), 300);
            }
        }
        catch (JsonException)
        {
            // Not JSON: fall through to the raw, bounded text.
        }

        return Truncate(body.Trim(), 300);
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
