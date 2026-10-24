using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.Rulebook;

/// <summary>One physical call of the prompt-cache probe.</summary>
public sealed record PromptCacheCall(
    string Variant,
    int Number,
    DateTimeOffset StartedAt,
    int LatencyMs,
    bool Accepted,
    int? HttpStatus,
    string? Error,
    int PromptTokens,
    int CachedTokens,
    string? CacheField,
    IReadOnlyList<string> CacheFields);

/// <summary>What the probe observed. <see cref="Outcome"/> is <c>cache_reported</c>, <c>no_cache_reported</c> or <c>failed</c>;
/// <see cref="PromptCacheKey"/> is <c>accepted</c>, <c>rejected</c> or <c>not_tried</c>.</summary>
public sealed record PromptCacheProbeResult(
    string ProviderCode,
    string Model,
    string Protocol,
    int RequestedPromptTokens,
    int PauseSeconds,
    DateTimeOffset ProbedAt,
    IReadOnlyList<PromptCacheCall> Calls,
    string Outcome,
    string? CacheField,
    int CachedTokens,
    int PromptTokens,
    string? CacheVariant,
    string PromptCacheKey,
    string? PromptCacheKeyDetail,
    string Summary)
{
    private static readonly JsonSerializerOptions AuditJson = new(JsonSerializerDefaults.Web);

    /// <summary>The persisted form: the audit event's details, read back by the admin page.</summary>
    public string ToAuditJson() => JsonSerializer.Serialize(this, AuditJson);
}

/// <summary>
/// Observes what a provider's prompt cache REALLY reports, with the provider's own stored key.
///
/// <para>
/// <b>Why this exists.</b> Vendors name the cached-token field differently (Anthropic
/// <c>cache_read_input_tokens</c>, OpenAI <c>prompt_tokens_details.cached_tokens</c>, DeepSeek
/// <c>prompt_cache_hit_tokens</c>, the Responses API <c>input_tokens_details.cached_tokens</c>, Gemini
/// <c>cachedContentTokenCount</c>), enforce different minimum prompt lengths, and documentation is not
/// reliable for any of it. One observed pair of calls settles it: the same stable prefix is sent twice
/// with a different tiny question, a few seconds apart, and the second answer's raw usage is read.
/// </para>
///
/// <para>
/// <b>Scope.</b> Admin click only, never a schedule, never CI (owner carve-out in AGENTS.md). Like the
/// capability probe and the connection test it bypasses the gateway on purpose and writes no
/// <c>AiUsageRecord</c>; it writes nothing at all (the endpoint stores the result as its one audit
/// event) and changes no routing, order or setting. The prefix is fixed neutral text with no learner
/// data. A model that reports nothing yields "no cache reported", never a guess.
/// </para>
/// </summary>
public interface IAiProviderPromptCacheProbe
{
    /// <param name="model">Null/blank = the row's default model.</param>
    /// <param name="protocol"><c>chat</c>, <c>messages</c>, <c>responses</c> or <c>gemini</c>; null/blank = by the row's dialect.</param>
    /// <param name="promptTokens">Approximate prefix size; null = the default. Clamped to a safe range.</param>
    /// <param name="pauseSeconds">Wait between the two calls; null = the default. Clamped to a safe range.</param>
    Task<PromptCacheProbeResult> ProbeAsync(
        string providerCode, string? model, string? protocol, int? promptTokens, int? pauseSeconds, CancellationToken ct);
}

public sealed class AiProviderPromptCacheProbe(
    LearnerDbContext db,
    IAiProviderRegistry registry,
    IHttpClientFactory httpClientFactory,
    ILogger<AiProviderPromptCacheProbe> logger) : IAiProviderPromptCacheProbe
{
    public const int DefaultPromptTokens = 2800;
    public const int MinPromptTokens = 1000;
    public const int MaxPromptTokens = 8000;
    public const int DefaultPauseSeconds = 4;
    public const int MaxPauseSeconds = 20;

    /// <summary>OpenAI's /responses refuses anything smaller; every other protocol accepts it.</summary>
    private const int OutputTokens = 16;

    private const string CacheKeyValue = "oet-prompt-cache-probe";

    private sealed record Target(string Protocol, AiProviderDialect Dialect, string BaseUrl, string ApiKey, string Model, TimeSpan Timeout);

    public async Task<PromptCacheProbeResult> ProbeAsync(
        string providerCode, string? model, string? protocol, int? promptTokens, int? pauseSeconds, CancellationToken ct)
    {
        var row = await db.AiProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Code == providerCode, ct)
                  ?? throw new InvalidOperationException($"Provider '{providerCode}' does not exist.");

        if (row.Category != AiProviderCategory.TextChat
            || row.Dialect is not (AiProviderDialect.OpenAiCompatible or AiProviderDialect.Anthropic
                or AiProviderDialect.Copilot or AiProviderDialect.GeminiNative))
            throw new InvalidOperationException(
                "The prompt cache test works for text-chat providers that speak the OpenAI, Anthropic, GitHub Models or Gemini protocol.");

        var apiKey = await registry.GetPlatformKeyAsync(providerCode, ct);
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException(row.IsActive
                ? $"Provider '{providerCode}' has no usable API key. Paste one on /admin/ai-providers first."
                : $"Provider '{providerCode}' is inactive, so its key cannot be used. Activate it first.");

        // A subscription sidecar (Claude Max, Codex) runs one request at a time and spends plan quota; extra probe calls would
        // queue behind real grading, and its cache numbers are the CLI's own, so there is nothing meaningful to measure.
        if (WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey))
            throw new InvalidOperationException(
                "Subscription providers (Claude Max, Codex) cannot be tested for prompt caching: the test would queue behind real grading and use plan quota.");

        var useModel = string.IsNullOrWhiteSpace(model) ? row.DefaultModel : model.Trim();
        if (string.IsNullOrWhiteSpace(useModel))
            throw new InvalidOperationException("No model to test: type one, or set a default model on the provider.");

        var unsafeReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(row.BaseUrl);
        if (unsafeReason is not null) throw new InvalidOperationException(unsafeReason);

        var wire = ResolveProtocol(row.Dialect, protocol);
        var tokens = Math.Clamp(promptTokens ?? DefaultPromptTokens, MinPromptTokens, MaxPromptTokens);
        var pause = Math.Clamp(pauseSeconds ?? DefaultPauseSeconds, 1, MaxPauseSeconds);
        var target = new Target(
            wire, row.Dialect, row.BaseUrl, apiKey, useModel.Trim(),
            TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiProbeCapabilitySeconds.Value));

        // Run 1: the same stable prefix twice, a different tiny question each time.
        var calls = new List<PromptCacheCall>();
        var prefix = BuildPrefix(tokens, salt: null);
        calls.Add(await SendAsync(target, "baseline", 1, prefix, "Reply with the single word: alpha", null, ct));
        if (calls[0].Accepted)
        {
            await Task.Delay(TimeSpan.FromSeconds(pause), ct);
            calls.Add(await SendAsync(target, "baseline", 2, prefix, "Reply with the single word: beta", null, ct));
        }

        var baselineDone = calls.Count == 2 && calls.All(c => c.Accepted);
        var keyState = "not_tried";
        string? keyDetail;
        if (!baselineDone)
            keyDetail = "Not tried: the plain test did not finish.";
        else if (calls.Any(c => c.CachedTokens > 0))
            keyDetail = "Not needed: the plain test already reported a cache.";
        else if (wire is not ("chat" or "responses"))
            keyDetail = "Not applicable: only OpenAI-style requests take prompt_cache_key.";
        else
        {
            // Run 2: a different prefix (so run 1 cannot warm it) sent with prompt_cache_key.
            var keyedPrefix = BuildPrefix(tokens, salt: "Second check, sent with a prompt cache key.");
            var third = await SendAsync(target, "prompt_cache_key", 3, keyedPrefix, "Reply with the single word: gamma", CacheKeyValue, ct);
            calls.Add(third);
            if (!third.Accepted)
            {
                keyState = "rejected";
                keyDetail = third.Error;
            }
            else
            {
                keyState = "accepted";
                await Task.Delay(TimeSpan.FromSeconds(pause), ct);
                var fourth = await SendAsync(target, "prompt_cache_key", 4, keyedPrefix, "Reply with the single word: delta", CacheKeyValue, ct);
                calls.Add(fourth);
                keyDetail = !fourth.Accepted
                    ? $"Accepted, but the second call failed: {fourth.Error}"
                    : fourth.CachedTokens > 0
                        ? "Accepted, and a cache hit was reported."
                        : "Accepted, but no cache hit was reported.";
            }
        }

        var accepted = calls.Where(c => c.Accepted).ToList();
        var best = accepted.OrderByDescending(c => c.CachedTokens).FirstOrDefault();
        var outcome = best is { CachedTokens: > 0 } ? "cache_reported" : baselineDone ? "no_cache_reported" : "failed";
        var summary = Summarize(outcome, best, calls);

        logger.LogInformation(
            "Prompt cache probe for '{ProviderCode}' model '{Model}' ({Protocol}): {Outcome}",
            providerCode, target.Model, wire, outcome);

        return new PromptCacheProbeResult(
            providerCode, target.Model, wire, tokens, pause, DateTimeOffset.UtcNow, calls, outcome,
            outcome == "cache_reported" ? best!.CacheField : null,
            outcome == "cache_reported" ? best!.CachedTokens : 0,
            best?.PromptTokens ?? 0,
            outcome == "cache_reported" ? best!.Variant : null,
            keyState, keyDetail, summary);
    }

    private static string ResolveProtocol(AiProviderDialect dialect, string? requested)
    {
        var p = requested?.Trim().ToLowerInvariant();
        if (p is "chat" or "messages" or "responses" or "gemini") return p;
        return dialect switch
        {
            AiProviderDialect.Anthropic => "messages",
            AiProviderDialect.GeminiNative => "gemini",
            _ => "chat",
        };
    }

    private static string Summarize(string outcome, PromptCacheCall? best, IReadOnlyList<PromptCacheCall> calls)
    {
        switch (outcome)
        {
            case "cache_reported":
                var hit = $"Reported {N(best!.CachedTokens)} of {N(best.PromptTokens)} prompt tokens as cached via {best.CacheField}.";
                return best.Variant == "prompt_cache_key" ? hit + " This only happened when prompt_cache_key was sent." : hit;
            case "no_cache_reported":
                var size = best?.PromptTokens ?? 0;
                var seen = calls.SelectMany(c => c.CacheFields).Distinct().Take(4).ToList();
                var text = size == 0
                    ? "This provider reported no cache. The answer carried no token counts at all."
                    : $"This provider reported no cache. The prompt was {N(size)} tokens.";
                text += seen.Count == 0
                    ? " The answer had no field with cache in its name."
                    : $" Cache fields in the answer: {string.Join(", ", seen)}.";
                if (size < 4096)
                    text += " Some models only cache prompts of 1,024 to 4,096 tokens or more, so run it again with a larger prompt size to rule that out.";
                return text;
            default:
                var failed = calls.FirstOrDefault(c => !c.Accepted);
                return $"The test could not finish: {failed?.Error ?? "no answer"}";
        }
    }

    private static string N(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    // ── Fixed neutral prefix ──────────────────────────────────────────────

    private static readonly string[] Lines =
    {
        "The harbour ferry leaves at nine and returns before the evening tide.",
        "A calm lake reflects the line of tall pines along the northern shore.",
        "The market opens early, and the bakery sells out of rye bread by noon.",
        "Trains between the two towns run every half hour on weekdays.",
        "The museum keeps a small collection of maps drawn by coastal surveyors.",
        "Spring brings a short rainy season, followed by long and mild evenings.",
        "The library lends tools as well as books, including ladders and drills.",
        "A narrow bridge crosses the river beside the old stone mill.",
        "Volunteers repaint the community hall every second summer.",
        "The orchard on the hill grows apples, pears and a few late plums.",
        "Council meetings are held on the first Tuesday of each month.",
        "Cyclists share the lower road with delivery vans before ten in the morning.",
    };

    /// <summary>Deterministic text of roughly <paramref name="tokens"/> tokens (about four characters each).
    /// Numbered entries keep it non-repeating; <paramref name="salt"/> makes a second variant a different prefix.</summary>
    internal static string BuildPrefix(int tokens, string? salt)
    {
        var target = tokens * 4;
        var text = new StringBuilder(target + 256);
        text.Append("Reference sheet used only to check prompt caching. It holds no personal or clinical data. Read it, then answer the short question that follows.\n");
        if (salt is not null) text.Append(salt).Append('\n');
        for (var i = 1; text.Length < target; i++)
        {
            text.Append("Entry ").Append(i.ToString("D4", CultureInfo.InvariantCulture)).Append(": ")
                .Append(Lines[(i - 1) % Lines.Length]).Append('\n');
        }
        return text.ToString();
    }

    // ── One physical call ─────────────────────────────────────────────────

    private async Task<PromptCacheCall> SendAsync(
        Target t, string variant, int number, string prefix, string question, string? cacheKey, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var startedAt = DateTimeOffset.UtcNow;
        var clock = Stopwatch.StartNew();
        PromptCacheCall Failure(int? status, string error)
            => new(variant, number, startedAt, (int)clock.ElapsedMilliseconds, false, status, error, 0, 0, null, Array.Empty<string>());

        try
        {
            using var client = httpClientFactory.CreateClient(AiProviderCapabilityProbe.HttpClientName);
            client.Timeout = t.Timeout;
            using var request = BuildRequest(t, prefix, question, cacheKey);
            using var response = await client.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
                return Failure(status, $"HTTP {status} {response.ReasonPhrase}: {Shorten(AiProviderConnectionTester.RedactSecrets(body, t.ApiKey))}");

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return Failure(status, "the answer was not a JSON object");
            return Interpret(variant, number, startedAt, (int)clock.ElapsedMilliseconds, status, t.Protocol, doc.RootElement);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return Failure(null, $"timed out after {t.Timeout.TotalSeconds:0}s"); }
        catch (HttpRequestException ex)
        {
            return Failure(null, $"network error: {Shorten(AiProviderConnectionTester.RedactSecrets(ex.Message, t.ApiKey))}");
        }
        catch (JsonException ex) { return Failure(null, $"unparseable answer: {Shorten(ex.Message)}"); }
        catch (UriFormatException ex) { return Failure(null, $"bad address: {Shorten(ex.Message)}"); }
    }

    private static HttpRequestMessage BuildRequest(Target t, string prefix, string question, string? cacheKey)
    {
        var root = t.BaseUrl.Trim().TrimEnd('/');
        var openCode = OpenCodeProviderDefaults.IsOpenCodeBaseUrl(t.BaseUrl);
        string url;
        Dictionary<string, object?> payload;
        switch (t.Protocol)
        {
            case "messages":
                url = AnthropicProvider.NormalizeBaseUrl(t.BaseUrl) + "/v1/messages";
                payload = new()
                {
                    ["model"] = t.Model,
                    ["max_tokens"] = OutputTokens,
                    // As in the production adapter: the system block is marked cacheable, except on the OpenCode
                    // gateway, which gets the plain string.
                    ["system"] = openCode
                        ? (object)prefix
                        : new object[]
                        {
                            new Dictionary<string, object?>
                            {
                                ["type"] = "text",
                                ["text"] = prefix,
                                ["cache_control"] = new Dictionary<string, object?> { ["type"] = "ephemeral" },
                            },
                        },
                    ["messages"] = new object[] { new { role = "user", content = question } },
                };
                break;
            case "responses":
                url = root + "/responses";
                payload = new()
                {
                    ["model"] = t.Model,
                    ["instructions"] = prefix,
                    ["input"] = new object[] { new { role = "user", content = question } },
                    ["max_output_tokens"] = OutputTokens,
                    ["store"] = false,
                };
                if (cacheKey is not null) payload["prompt_cache_key"] = cacheKey;
                break;
            case "gemini":
                var modelPath = t.Model.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? t.Model : "models/" + t.Model;
                url = $"{root}/{modelPath}:generateContent";
                payload = new()
                {
                    ["systemInstruction"] = new { parts = new[] { new { text = prefix } } },
                    ["contents"] = new object[] { new { role = "user", parts = new[] { new { text = question } } } },
                    ["generationConfig"] = new { maxOutputTokens = OutputTokens },
                };
                break;
            default:
                url = root + "/chat/completions";
                payload = new()
                {
                    ["model"] = t.Model,
                    [AiProviderPayloadBuilder.MaxTokensParameter(t.Model)] = OutputTokens,
                    ["messages"] = new object[]
                    {
                        new { role = "system", content = prefix },
                        new { role = "user", content = question },
                    },
                };
                if (cacheKey is not null) payload["prompt_cache_key"] = cacheKey;
                break;
        }

        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        switch (t.Protocol)
        {
            case "messages":
                request.Headers.TryAddWithoutValidation("x-api-key", t.ApiKey);
                request.Headers.TryAddWithoutValidation(AnthropicProvider.VersionHeaderName, AnthropicProvider.ApiVersion);
                if (openCode)
                {
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", t.ApiKey);
                    OpenCodeGatewayHeaders.Apply(request.Headers, sessionKey: null);
                }
                else
                {
                    request.Headers.TryAddWithoutValidation("anthropic-beta", "prompt-caching-2024-07-31");
                }
                break;
            case "gemini":
                request.Headers.TryAddWithoutValidation("x-goog-api-key", t.ApiKey);
                break;
            default:
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", t.ApiKey);
                if (openCode)
                {
                    OpenCodeGatewayHeaders.Apply(request.Headers, sessionKey: null);
                }
                else if (t.Dialect == AiProviderDialect.Copilot)
                {
                    request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
                    request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
                }
                break;
        }
        return request;
    }

    // ── Reading the raw answer ────────────────────────────────────────────

    private static PromptCacheCall Interpret(
        string variant, int number, DateTimeOffset startedAt, int latencyMs, int status, string protocol, JsonElement root)
    {
        var found = new List<(string Path, long Value)>();
        CollectCacheFields(root, string.Empty, 0, found);

        var prompt = PromptTokens(root, protocol);
        string? field = null;
        long cached = 0;
        foreach (var (path, value) in found)
        {
            // Fails closed like AiProviderUsageReader: a cache count larger than the prompt is not a usable count.
            if (value > 0 && value <= prompt && IsCacheHit(path))
            {
                field = path;
                cached = value;
                break;
            }
        }

        return new PromptCacheCall(
            variant, number, startedAt, latencyMs, true, status, null,
            prompt, (int)cached, field, found.Select(f => $"{f.Path}={f.Value}").ToList());
    }

    /// <summary>The full prompt size the vendor counted, cached part included. Anthropic reports the cached part
    /// separately from <c>input_tokens</c>, so the three buckets are added.</summary>
    private static int PromptTokens(JsonElement root, string protocol)
    {
        long total = 0;
        if (protocol == "gemini")
        {
            if (root.TryGetProperty("usageMetadata", out var meta))
                total = Count(meta, "promptTokenCount");
        }
        else if (root.TryGetProperty("usage", out var usage))
        {
            total = protocol switch
            {
                "messages" => Count(usage, "input_tokens") + Count(usage, "cache_read_input_tokens") + Count(usage, "cache_creation_input_tokens"),
                "responses" => Count(usage, "input_tokens"),
                _ => Count(usage, "prompt_tokens"),
            };
        }
        return (int)Math.Min(total, int.MaxValue);
    }

    private static long Count(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object
           && parent.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.Number
           && value.TryGetInt64(out var n)
           && n > 0
            ? n
            : 0;

    /// <summary>Every numeric field in the answer whose path mentions "cache", so a field this class does not know
    /// by name is still reported. Bounded in depth, array length and count.</summary>
    private static void CollectCacheFields(JsonElement element, string path, int depth, List<(string Path, long Value)> into)
    {
        if (depth > 6 || into.Count >= 24) return;
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                    CollectCacheFields(property.Value, path.Length == 0 ? property.Name : path + "." + property.Name, depth + 1, into);
                break;
            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    if (index >= 8) break;
                    CollectCacheFields(item, $"{path}[{index++}]", depth + 1, into);
                }
                break;
            case JsonValueKind.Number:
                if (path.Contains("cache", StringComparison.OrdinalIgnoreCase) && element.TryGetInt64(out var n))
                    into.Add((path, n));
                break;
        }
    }

    /// <summary>A cache READ count, as opposed to a cache write or a miss (Anthropic <c>cache_creation_*</c>,
    /// DeepSeek <c>prompt_cache_miss_tokens</c>).</summary>
    private static bool IsCacheHit(string path)
    {
        var p = path.ToLowerInvariant();
        return p.Contains("cache") && !p.Contains("creat") && !p.Contains("writ") && !p.Contains("miss")
               && (p.Contains("hit") || p.Contains("read") || p.Contains("cached"));
    }

    private static string Shorten(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var oneLine = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return oneLine.Length <= 300 ? oneLine : oneLine[..300] + "…";
    }
}
