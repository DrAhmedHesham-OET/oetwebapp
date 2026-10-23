using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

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
// Two things it does own, both learned from the first production run:
//   • Memory. A section's audio is up to about 8 MB. The request body is built as ONE byte array (JSON prefix, the
//     audio base64-encoded straight into it, JSON suffix) instead of through strings and a serializer, which held
//     several 20 MB copies per call and ran the worker out of memory when papers ran side by side.
//   • Pace. Calls from this process start at least MinimumSpacing apart, so a burst of papers cannot trip a
//     per-minute quota, and a 429 reports how long the provider asked callers to wait.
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

    /// <summary>How long the provider asked callers to wait before asking again, when it said.</summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>The provider's own error body, bounded (it holds no key and none of the request). Diagnostic only.</summary>
    public string? ProviderBody { get; init; }
}

public interface IGeminiAudioTranscriber
{
    string ProviderCode { get; }

    /// <summary>The provider row exists, is active and a platform key resolves for it.</summary>
    Task<bool> IsConfiguredAsync(CancellationToken ct);

    /// <summary>
    /// The model the next call should use: the provider row's model, or, while its daily quota is spent, the next Gemini
    /// Flash model this key can see whose quota is not (a separate quota applies to each model).
    /// </summary>
    Task<string> ResolveModelAsync(CancellationToken ct);

    /// <summary>
    /// True while a Gemini model that is not a "lite" model can still answer (its quota is not marked spent). A lite model
    /// writes a transcript when nothing better can; once a full model can answer, those transcripts are written again.
    /// </summary>
    Task<bool> HasFullModelAsync(CancellationToken ct);

    /// <summary>
    /// The provider row's own model when it is a full model whose quota is not marked spent, else null. A transcript written
    /// by any other model is written again by this one (the owner's chosen model, on a funded key).
    /// </summary>
    Task<string?> PreferredModelAsync(CancellationToken ct);

    Task<GeminiAudioTranscript> TranscribeAsync(
        byte[] audio, string mimeType, string instruction, string? modelOverride, CancellationToken ct);
}

public sealed class GeminiAudioTranscriber(
    IAiProviderRegistry registry,
    IHttpClientFactory httpClientFactory,
    ILogger<GeminiAudioTranscriber> logger) : IGeminiAudioTranscriber
{
    /// <summary>The registry row of the owner's Gemini route (the same row the Writing grading fallback uses).</summary>
    public const string Provider = "gemini-text";

    private static string DefaultModel => Tunables.ListeningGeminiDefaultModel.Value;

    // The row's own BaseUrl is the OpenAI-compatible endpoint; audio needs the native one.
    private const string NativeBaseUrl = "https://generativelanguage.googleapis.com/v1beta";

    // Generous on purpose: a thinking model spends part of this budget before it writes a word, and a transcript that is
    // cut short is worse than one that cost a few extra tokens. The longest section is about 1,300 spoken words.
    private static int MaxOutputTokens => Tunables.ListeningGeminiMaxOutputTokens.Value;

    /// <summary>Calls from this process start at least this far apart (a per-minute quota is the usual limit on a small plan).</summary>
    internal static TimeSpan MinimumSpacing => TimeSpan.FromSeconds(Tunables.ListeningGeminiMinSpacingSeconds.Value);

    private static readonly SemaphoreSlim Turn = new(1, 1);
    private static DateTimeOffset lastCallStartedAt = DateTimeOffset.MinValue;

    private static readonly Regex RetryDelayField = new(
        @"""retryDelay""\s*:\s*""(?<s>\d+(?:\.\d+)?)s""",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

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
        var key = await registry.GetPlatformKeyAsync(Provider, ct);
        if (!string.IsNullOrWhiteSpace(key)) ResetWhenKeyChanged(key);

        var primary = Canonical(string.IsNullOrWhiteSpace(row?.DefaultModel) ? DefaultModel : row!.DefaultModel);
        if (!IsExhausted(primary)) return primary;

        foreach (var candidate in await DiscoverModelsAsync(ct))
        {
            if (!string.Equals(candidate, primary, StringComparison.OrdinalIgnoreCase) && !IsExhausted(candidate))
            {
                return candidate;
            }
        }

        return primary;
    }

    public async Task<bool> HasFullModelAsync(CancellationToken ct)
    {
        var key = await registry.GetPlatformKeyAsync(Provider, ct);
        if (string.IsNullOrWhiteSpace(key)) return false;
        ResetWhenKeyChanged(key);

        var row = await registry.FindByCodeAsync(Provider, ct);
        var primary = Canonical(string.IsNullOrWhiteSpace(row?.DefaultModel) ? DefaultModel : row!.DefaultModel);
        if (!IsLite(primary) && !IsExhausted(primary)) return true;

        foreach (var candidate in await DiscoverModelsAsync(ct))
        {
            if (!IsLite(candidate) && !IsExhausted(candidate)) return true;
        }

        return false;
    }

    public async Task<string?> PreferredModelAsync(CancellationToken ct)
    {
        var key = await registry.GetPlatformKeyAsync(Provider, ct);
        if (string.IsNullOrWhiteSpace(key)) return null;
        ResetWhenKeyChanged(key);

        var row = await registry.FindByCodeAsync(Provider, ct);
        var primary = Canonical(string.IsNullOrWhiteSpace(row?.DefaultModel) ? DefaultModel : row!.DefaultModel);
        return !IsLite(primary) && !IsExhausted(primary) ? primary : null;
    }

    /// <summary>A "lite" model is the cheapest, least careful tier: usable for a transcript, never preferred.</summary>
    internal static bool IsLite(string model) => model.Contains("lite", StringComparison.OrdinalIgnoreCase);

    // ── Model fallback ──────────────────────────────────────────────────────
    // A plan without billing allows a small number of requests per model per day (observed 21 Oct 2026: 20). When the
    // model in use answers "quota unavailable", the next Flash model this key can see is used instead, and the spent one is
    // remembered until the time the provider named. The transcript is checked the same way whichever model wrote it.

    private static readonly Dictionary<string, DateTimeOffset> ExhaustedUntil = new(StringComparer.OrdinalIgnoreCase);
    private static readonly object ModelGate = new();
    private static DateTimeOffset discoveredAt = DateTimeOffset.MinValue;
    private static IReadOnlyList<string> discoveredModels = Array.Empty<string>();

    // Stable ids only: no preview, experimental, image, audio-output or live variants.
    private static readonly Regex UsableModelName = new(
        @"^models/(?<id>gemini-(?<v>\d+(?:\.\d+)?)-flash(?<lite>-lite)?)$",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>The model id without the "models/" prefix the admin's model picker and the provider's own list add.</summary>
    internal static string Canonical(string model)
    {
        var trimmed = model.Trim();
        return trimmed.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? trimmed[7..] : trimmed;
    }

    private static bool IsExhausted(string model)
    {
        lock (ModelGate)
        {
            return ExhaustedUntil.TryGetValue(Canonical(model), out var until) && until > DateTimeOffset.UtcNow;
        }
    }

    // A spent model is tried again after at most twenty minutes whatever the provider's own "retry in 3h46m" says: a refused
    // call costs nothing, the owner can move the key's project to a paid plan at any moment (the marks were made under the
    // old plan), and the daily quota resets at a fixed hour, so a long wait would leave a funded or reset account unused.
    private static void MarkExhausted(string model, double? retrySeconds)
        => MarkUnavailable(model, TimeSpan.FromSeconds(Math.Clamp(retrySeconds ?? SpentModelRetrySeconds, Math.Min(10 * 60d, SpentModelRetrySeconds), SpentModelRetrySeconds)));

    private static double SpentModelRetrySeconds => Tunables.ListeningGeminiSpentModelRetryMinutes.Value * 60d;

    private static string keyStamp = string.Empty;

    /// <summary>
    /// A different key is a different quota. When the owner pastes a funded key the models marked spent were spent on the old
    /// one, so the marks and the discovered model list start again (the first key this process sees only records its stamp).
    /// </summary>
    private static void ResetWhenKeyChanged(string apiKey)
    {
        var stamp = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)))[..16];
        lock (ModelGate)
        {
            if (string.Equals(keyStamp, stamp, StringComparison.Ordinal)) return;
            var first = keyStamp.Length == 0;
            keyStamp = stamp;
            if (first) return;

            ExhaustedUntil.Clear();
            discoveredAt = DateTimeOffset.MinValue;
            discoveredModels = Array.Empty<string>();
        }
    }

    /// <summary>A model that is overloaded (5xx) is left alone for a few minutes and another is used meanwhile.</summary>
    private static void MarkCooling(string model) => MarkUnavailable(model, TimeSpan.FromMinutes(Tunables.ListeningGeminiCoolingMinutes.Value));

    private static void MarkUnavailable(string model, TimeSpan wait)
    {
        lock (ModelGate)
        {
            var until = DateTimeOffset.UtcNow + wait;
            var key = Canonical(model);
            if (!ExhaustedUntil.TryGetValue(key, out var existing) || existing < until) ExhaustedUntil[key] = until;
        }
    }

    private async Task<IReadOnlyList<string>> DiscoverModelsAsync(CancellationToken ct)
    {
        lock (ModelGate)
        {
            if (DateTimeOffset.UtcNow - discoveredAt < TimeSpan.FromMinutes(Tunables.ListeningGeminiDiscoveryCacheMinutes.Value)) return discoveredModels;
        }

        var apiKey = await registry.GetPlatformKeyAsync(Provider, ct);
        if (string.IsNullOrWhiteSpace(apiKey)) return Array.Empty<string>();

        var found = new List<(double Version, bool Lite, string Id)>();
        var everyName = new List<string>();
        var status = "not_requested";
        try
        {
            var client = httpClientFactory.CreateClient("GeminiNativeClient");
            client.BaseAddress = new Uri(NativeBaseUrl + "/");
            using var request = new HttpRequestMessage(HttpMethod.Get, "models?pageSize=200");
            request.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
            using var response = await client.SendAsync(request, ct);
            status = ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture);
            if (response.IsSuccessStatusCode)
            {
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                if (document.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
                {
                    foreach (var model in models.EnumerateArray())
                    {
                        if (!model.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String) continue;
                        var fullName = name.GetString() ?? string.Empty;
                        if (SupportsGenerateContent(model)) everyName.Add(fullName);
                        var match = UsableModelName.Match(fullName);
                        if (!match.Success || !SupportsGenerateContent(model)) continue;
                        if (!double.TryParse(match.Groups["v"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var version)) continue;
                        found.Add((version, match.Groups["lite"].Success, match.Groups["id"].Value));
                    }
                }
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            // Discovery is a convenience; with no list the provider row's model is the only candidate.
            status = ex.GetType().Name;
        }

        // Logged at Warning so it is visible at the production log level: it is the only way to see what the key can use.
        logger.LogWarning(
            "{Event} status={Status} generateContent={Names} usable={Usable}",
            "gemini.models.discovered",
            status,
            string.Join(',', everyName.Select(n => n.StartsWith("models/", StringComparison.Ordinal) ? n[7..] : n).Take(60)),
            string.Join(',', found.Select(m => m.Id)));

        var ordered = found
            .OrderBy(m => m.Lite)
            .ThenByDescending(m => m.Version)
            .Select(m => m.Id)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        lock (ModelGate)
        {
            discoveredModels = ordered;
            discoveredAt = DateTimeOffset.UtcNow;
        }

        return ordered;
    }

    private static bool SupportsGenerateContent(JsonElement model)
    {
        if (!model.TryGetProperty("supportedGenerationMethods", out var methods) || methods.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var method in methods.EnumerateArray())
        {
            if (method.ValueKind == JsonValueKind.String
                && string.Equals(method.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public async Task<GeminiAudioTranscript> TranscribeAsync(
        byte[] audio, string mimeType, string instruction, string? modelOverride, CancellationToken ct)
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

        ResetWhenKeyChanged(apiKey);

        var model = !string.IsNullOrWhiteSpace(modelOverride)
            ? modelOverride.Trim()
            : string.IsNullOrWhiteSpace(row.DefaultModel) ? DefaultModel : row.DefaultModel.Trim();
        var modelPath = model.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? model : $"models/{model}";

        var body = BuildRequestBody(audio, mimeType, instruction);

        await WaitForTurnAsync(ct);

        var client = httpClientFactory.CreateClient("GeminiNativeClient");
        client.BaseAddress = new Uri(NativeBaseUrl + "/");

        var stopwatch = Stopwatch.StartNew();
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{modelPath}:generateContent") { Content = content };
        request.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
        using var response = await client.SendAsync(request, ct);
        var responseBody = await response.Content.ReadAsStringAsync(ct);
        stopwatch.Stop();

        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            var lower = responseBody.ToLowerInvariant();

            // A quota that is zero (or spent for the day) is not cured by asking again in a minute; say so, so the caller
            // stops instead of spending its attempts. A per-minute limit is worth another try after the asked-for wait.
            var code = $"http_{status}";
            var retryable = status is 408 or 429 or >= 500;
            if (status == 429 && (lower.Contains("limit: 0", StringComparison.Ordinal)
                    || lower.Contains("perday", StringComparison.Ordinal)
                    || lower.Contains("per day", StringComparison.Ordinal)
                    // A spend cap or an empty prepayment balance is also not cured by waiting: it was retried six times
                    // per section, for every section, every cycle.
                    || lower.Contains("spending cap", StringComparison.Ordinal)
                    || lower.Contains("spend cap", StringComparison.Ordinal)
                    || lower.Contains("monthly", StringComparison.Ordinal) && lower.Contains("cap", StringComparison.Ordinal)
                    || lower.Contains("depleted", StringComparison.Ordinal)
                    || lower.Contains("billing", StringComparison.Ordinal) && lower.Contains("prepay", StringComparison.Ordinal)))
            {
                code = "quota_unavailable";
                retryable = false;
                MarkExhausted(model, ReadRetrySeconds(responseBody));
            }
            else if (status is 500 or 502 or 503 or 504)
            {
                MarkCooling(model);
            }
            else if (status == 404)
            {
                // "No longer available to new users" and the like: that model will not answer today (or ever).
                MarkUnavailable(model, TimeSpan.FromHours(Tunables.ListeningGeminiUnavailableHours.Value));
            }

            throw new GeminiAudioTranscriptionException(code, $"Gemini returned {status}: {ReadErrorMessage(responseBody)}", retryable)
            {
                RetryAfter = ReadRetryAfter(responseBody),
                ProviderBody = Truncate(responseBody, 2500),
            };
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(responseBody);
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

                if (first.TryGetProperty("content", out var content2)
                    && content2.ValueKind == JsonValueKind.Object
                    && content2.TryGetProperty("parts", out var parts)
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

    /// <summary>
    /// The request as one UTF-8 byte array: <c>{"contents":[{"role":"user","parts":[{"text":...},{"inline_data":{...,"data":"</c>,
    /// the audio base64-encoded straight into the array, then the closing JSON. No intermediate string holds the audio.
    /// </summary>
    internal static byte[] BuildRequestBody(byte[] audio, string mimeType, string instruction)
    {
        var prefix = Encoding.UTF8.GetBytes(
            "{\"contents\":[{\"role\":\"user\",\"parts\":[{\"text\":" + JsonSerializer.Serialize(instruction)
            + "},{\"inline_data\":{\"mime_type\":" + JsonSerializer.Serialize(mimeType) + ",\"data\":\"");
        var suffix = Encoding.UTF8.GetBytes(
            "\"}}]}],\"generationConfig\":{\"temperature\":0,\"maxOutputTokens\":"
            + MaxOutputTokens.ToString(CultureInfo.InvariantCulture) + "}}");

        var encodedLength = Base64.GetMaxEncodedToUtf8Length(audio.Length);
        var body = new byte[prefix.Length + encodedLength + suffix.Length];
        prefix.CopyTo(body, 0);
        var status = Base64.EncodeToUtf8(audio, body.AsSpan(prefix.Length, encodedLength), out _, out var written);
        if (status != OperationStatus.Done)
        {
            throw new GeminiAudioTranscriptionException("audio_encode_failed", "The audio could not be encoded for the request.", retryable: false);
        }

        suffix.CopyTo(body, prefix.Length + written);
        return written == encodedLength ? body : body[..(prefix.Length + written + suffix.Length)];
    }

    private static async Task WaitForTurnAsync(CancellationToken ct)
    {
        await Turn.WaitAsync(ct);
        try
        {
            var wait = lastCallStartedAt + MinimumSpacing - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            lastCallStartedAt = DateTimeOffset.UtcNow;
        }
        finally
        {
            Turn.Release();
        }
    }

    /// <summary>The wait the provider asked for, in seconds, exactly as stated; null when it did not say.</summary>
    private static double? ReadRetrySeconds(string body)
    {
        var match = RetryDelayField.Match(body);
        return match.Success
            && double.TryParse(match.Groups["s"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            && seconds > 0
                ? seconds
                : null;
    }

    /// <summary>The same wait, capped at two minutes: how long a caller is willing to hold a run for it.</summary>
    private static TimeSpan? ReadRetryAfter(string body)
        => ReadRetrySeconds(body) is double seconds ? TimeSpan.FromSeconds(Math.Min(seconds + 2, 120)) : null;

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
                return Truncate($"{status} {message}".Trim(), 1200);
            }
        }
        catch (JsonException)
        {
            // Not JSON: fall through to the raw, bounded text.
        }

        return Truncate(body.Trim(), 1200);
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
