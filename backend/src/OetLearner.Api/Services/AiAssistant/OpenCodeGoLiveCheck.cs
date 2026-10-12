using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.AiAssistant;

/// <summary>One OpenCode Go model the admin Sami may offer, with the reasoning efforts it ACCEPTED.</summary>
public sealed record OpenCodeGoModel(string Id, string Label, bool Free, string[] Efforts);

/// <summary>
/// The OpenCode Go models admin Sami offers (owner directive 12 Oct 2026). Once the live check has run,
/// the list is exactly what that check observed on the owner's own key: every model that answered, and
/// per model only the reasoning efforts the gateway actually accepted. Before it has run, the built-in
/// chat-completions list is shown with the efforts documented for each family.
/// </summary>
public static class OpenCodeGoCatalog
{
    /// <summary>Starts <c>AiProviderModelCapability.ProbeDetail</c> on rows written by the live check, so
    /// they are never confused with the Z.AI-shaped generic capability probe.</summary>
    public const string LiveCheckMarker = "livecheck;";

    /// <summary>The effort values tried against every model. A model keeps the ones it accepted.</summary>
    public static readonly string[] EffortLadder = ["low", "medium", "high", "xhigh", "max"];

    private static readonly Regex ModelIdPattern = new("^[a-z0-9][a-z0-9._-]{1,63}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsPlausibleModelId(string? id) => !string.IsNullOrWhiteSpace(id) && ModelIdPattern.IsMatch(id);

    /// <summary>OpenCode marks its no-cost preview models with a <c>-free</c> suffix.</summary>
    public static bool IsFree(string id) => id.EndsWith("-free", StringComparison.Ordinal);

    private static readonly Dictionary<string, string> WordCase = new(StringComparer.Ordinal)
    {
        ["gpt"] = "GPT", ["glm"] = "GLM", ["mimo"] = "MiMo", ["deepseek"] = "DeepSeek", ["minimax"] = "MiniMax",
        ["kimi"] = "Kimi", ["qwen"] = "Qwen", ["grok"] = "Grok", ["claude"] = "Claude", ["muse"] = "Muse",
        ["longcat"] = "LongCat", ["hy"] = "Hy", ["moe"] = "MoE",
    };

    /// <summary>Plain-language name: the curated label when there is one, otherwise the id made readable.</summary>
    public static string LabelFor(string id)
    {
        var curated = OpenCodeProviderDefaults.GoChatModels.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal)).Label;
        var free = IsFree(id);
        var core = free ? id[..^"-free".Length] : id;
        var label = curated ?? string.Join(' ', core.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => WordCase.TryGetValue(w, out var cased) ? cased : char.ToUpperInvariant(w[0]) + w[1..]));
        return free ? label + " (free)" : label;
    }

    public static IReadOnlyList<OpenCodeGoModel> BuiltIn()
        => OpenCodeProviderDefaults.GoChatModels
            .Select(m => new OpenCodeGoModel(m.Id, m.Label, false, OpenCodeProviderDefaults.ReasoningEfforts(m.Id)))
            .ToArray();

    /// <summary>
    /// The models to offer right now. <c>Verified</c> is true when the list comes from a live check.
    /// A check that found nothing usable yields an EMPTY verified list on purpose: offering models the
    /// owner's key could not run would be worse than offering none.
    /// </summary>
    public static async Task<(IReadOnlyList<OpenCodeGoModel> Models, bool Verified)> LoadAsync(
        LearnerDbContext db, CancellationToken ct)
    {
        var rows = await db.AiProviderModelCapabilities
            .AsNoTracking()
            .Where(c => c.ProviderCode == OpenCodeProviderDefaults.ProviderCode
                        && c.ProbeDetail != null && c.ProbeDetail.StartsWith(LiveCheckMarker))
            .ToListAsync(ct);
        if (rows.Count == 0) return (BuiltIn(), false);

        var models = rows
            .Where(r => r.ProbeStatus == "ok" && IsPlausibleModelId(r.Model))
            .OrderBy(r => r.Model, StringComparer.OrdinalIgnoreCase)
            .Select(r => new OpenCodeGoModel(
                r.Model,
                LabelFor(r.Model),
                IsFree(r.Model),
                r.AllowedReasoningEffortsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            .ToArray();
        return (models, true);
    }
}

/// <summary>What the gateway did with one reasoning-effort value on one model.</summary>
public sealed record OpenCodeGoEffortResult(
    string Effort, bool Accepted, int? CompletionTokens, int? ReasoningTokens, int LatencyMs, string? Error);

/// <summary>Everything the live check observed about one model.</summary>
/// <param name="Protocol">chat (usable now), messages or responses (served on another protocol), none.</param>
/// <param name="Status">ok (offered), partial (answers but not through Sami), other_protocol, failed.</param>
public sealed record OpenCodeGoModelResult(
    string Model,
    string Label,
    bool Free,
    string Protocol,
    string Status,
    bool ChatOk,
    int ChatLatencyMs,
    bool ReturnedReasoning,
    bool StreamingOk,
    bool ToolsAccepted,
    bool ToolCalled,
    bool VisionOk,
    IReadOnlyList<OpenCodeGoEffortResult> Efforts,
    bool EndToEndOk,
    int EndToEndLatencyMs,
    string? EndToEndError,
    string? Note);

public sealed class OpenCodeGoCheckRun
{
    private readonly object gate = new();
    private readonly List<OpenCodeGoModelResult> results = [];

    public required string Id { get; init; }
    public required string AdminUserId { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public string Status { get; private set; } = "running";
    public string? Error { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public int Total { get; private set; }
    public string? DiscoverySource { get; private set; }

    public void SetTargets(int total, string source)
    {
        lock (gate) { Total = total; DiscoverySource = source; }
    }

    public void Add(OpenCodeGoModelResult result)
    {
        lock (gate) results.Add(result);
    }

    public IReadOnlyList<OpenCodeGoModelResult> Snapshot()
    {
        lock (gate) return results.OrderBy(r => r.Model, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public void Complete(string? error = null)
    {
        lock (gate)
        {
            Status = error is null ? "completed" : "failed";
            Error = error;
            CompletedAt = DateTimeOffset.UtcNow;
        }
    }
}

public interface IOpenCodeGoLiveCheck
{
    /// <summary>Starts a check in the background; returns the run already in progress if there is one.</summary>
    OpenCodeGoCheckRun Start(string adminUserId);

    OpenCodeGoCheckRun? Latest();
}

/// <summary>
/// On-demand, admin-only live check of the OpenCode Go subscription (owner directive 12 Oct 2026:
/// "test everything end to end"; owner-confirmed in-app self-check, the same pattern as the Pipeline
/// self-check and the provider capability probe: never CI, never a schedule).
///
/// <para>
/// For every model the key can see it measures, against the live gateway with the stored key: whether
/// chat-completions answers (and, if not, whether the model is on the messages or responses protocol);
/// which reasoning-effort values the gateway ACCEPTS, with the reasoning tokens each produced;
/// streaming; tool acceptance; image input; and one turn through the real Sami gateway (qualified id,
/// native model, effort) so the wiring is exercised, not just the vendor. Results are persisted so the
/// admin picker offers exactly what worked, with exactly the efforts that were accepted.
/// </para>
///
/// <para>
/// Nothing here writes the provider key anywhere; error text goes through the provider-error parser,
/// which redacts keys and caps length. Cost: a few hundred tiny requests on a flat subscription.
/// </para>
/// </summary>
public sealed class OpenCodeGoLiveCheck(
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    ILogger<OpenCodeGoLiveCheck> logger) : IOpenCodeGoLiveCheck
{
    private const int Concurrency = 3;
    private const int ProbeMaxTokens = 1024;
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(90);
    private const string TinyPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    private readonly object gate = new();
    private OpenCodeGoCheckRun? latest;

    public OpenCodeGoCheckRun? Latest()
    {
        lock (gate) return latest;
    }

    public OpenCodeGoCheckRun Start(string adminUserId)
    {
        lock (gate)
        {
            if (latest is { Status: "running" }) return latest;
            var run = new OpenCodeGoCheckRun
            {
                Id = Guid.NewGuid().ToString("N"),
                AdminUserId = adminUserId,
                StartedAt = DateTimeOffset.UtcNow,
            };
            latest = run;
            _ = Task.Run(() => ExecuteAsync(run));
            return run;
        }
    }

    private async Task ExecuteAsync(OpenCodeGoCheckRun run)
    {
        try
        {
            string baseUrl;
            string apiKey;
            await using (var scope = scopeFactory.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
                var registry = scope.ServiceProvider.GetRequiredService<IAiProviderRegistry>();
                var row = await db.AiProviders.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Code == OpenCodeProviderDefaults.ProviderCode);
                if (row is null) { run.Complete("The OpenCode provider row does not exist."); return; }
                if (!row.IsActive) { run.Complete("OpenCode is switched off (Active is off)."); return; }
                if (!OpenCodeProviderDefaults.IsDirectGatewayBaseUrl(row.BaseUrl))
                { run.Complete("OpenCode's Base URL is not the OpenCode gateway."); return; }
                baseUrl = row.BaseUrl;
                apiKey = await registry.GetPlatformKeyAsync(row.Code, CancellationToken.None) ?? string.Empty;
                if (string.IsNullOrWhiteSpace(apiKey)) { run.Complete("No API key is saved for OpenCode."); return; }
            }

            var (ids, source) = await DiscoverAsync(baseUrl, apiKey);
            run.SetTargets(ids.Count, source);

            await Parallel.ForEachAsync(
                ids,
                new ParallelOptions { MaxDegreeOfParallelism = Concurrency },
                async (id, ct) =>
                {
                    OpenCodeGoModelResult result;
                    try
                    {
                        result = await CheckModelAsync(id, baseUrl, apiKey, run.AdminUserId, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "OpenCode Go live check threw for {Model}.", id);
                        result = Failed(id, "exception", "The check itself failed for this model.");
                    }
                    run.Add(result);
                });

            await PersistAsync(run.Snapshot());
            run.Complete();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "OpenCode Go live check failed.");
            run.Complete("The live check stopped unexpectedly. See the server log.");
        }
    }

    private HttpClient NewClient(string baseUrl, string apiKey, string sessionKey)
    {
        var client = httpClientFactory.CreateClient(AiProviderCapabilityProbe.HttpClientName);
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        client.Timeout = CallTimeout;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        OpenCodeGatewayHeaders.Apply(client.DefaultRequestHeaders, sessionKey);
        return client;
    }

    /// <summary>Every model id the key can see (<c>GET /models</c>), plus the built-in list so a partial
    /// listing never hides a known model.</summary>
    private async Task<(List<string> Ids, string Source)> DiscoverAsync(string baseUrl, string apiKey)
    {
        var ids = new List<string>();
        var source = "built-in list";
        try
        {
            using var client = NewClient(baseUrl, apiKey, "livecheck-discovery");
            using var response = await client.GetAsync("models");
            if (response.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in data.EnumerateArray())
                    {
                        if (item.TryGetProperty("id", out var idProp) && idProp.GetString() is { } id
                            && OpenCodeGoCatalog.IsPlausibleModelId(id))
                            ids.Add(id);
                    }

                    if (ids.Count > 0) source = "live /models listing";
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "OpenCode Go model discovery failed; using the built-in list.");
        }

        ids.AddRange(OpenCodeProviderDefaults.GoChatModels.Select(m => m.Id));
        return (ids.Distinct(StringComparer.Ordinal).OrderBy(i => i, StringComparer.Ordinal).ToList(), source);
    }

    // ── one model ─────────────────────────────────────────────────────────────────────────────

    private async Task<OpenCodeGoModelResult> CheckModelAsync(
        string id, string baseUrl, string apiKey, string adminUserId, CancellationToken ct)
    {
        using var client = NewClient(baseUrl, apiKey, "livecheck-" + id);
        var label = OpenCodeGoCatalog.LabelFor(id);
        var free = OpenCodeGoCatalog.IsFree(id);

        var chat = await PostAsync(client, "chat/completions", ChatPayload(id, "Reply with the single word: ready"), apiKey, stream: false, null, ct);
        if (!chat.Ok)
        {
            // Not answerable on chat-completions: find out which protocol it IS on, so the next
            // adapter is built from evidence rather than from a documentation page.
            var messages = await PostAsync(client, "messages", new Dictionary<string, object?>
            {
                ["model"] = id,
                ["max_tokens"] = ProbeMaxTokens,
                ["messages"] = new[] { new { role = "user", content = "Reply with the single word: ready" } },
            }, apiKey, stream: false,
            h => { h.TryAddWithoutValidation("x-api-key", apiKey); h.TryAddWithoutValidation("anthropic-version", "2023-06-01"); }, ct);
            if (messages.Ok)
                return Failed(id, "messages", chat.Error, status: "other_protocol", label: label, free: free,
                    note: "Answers on the Anthropic messages protocol only; Sami needs an adapter for it.");

            var responses = await PostAsync(client, "responses", new Dictionary<string, object?>
            {
                ["model"] = id,
                ["input"] = "Reply with the single word: ready",
                ["max_output_tokens"] = ProbeMaxTokens,
            }, apiKey, stream: false, null, ct);
            if (responses.Ok)
                return Failed(id, "responses", chat.Error, status: "other_protocol", label: label, free: free,
                    note: "Answers on the OpenAI responses protocol only; Sami needs an adapter for it.");

            return Failed(id, "none", chat.Error ?? "no answer", label: label, free: free);
        }

        // Reasoning efforts: ask for each value and record whether it was accepted and what it cost.
        var efforts = new List<OpenCodeGoEffortResult>();
        foreach (var effort in OpenCodeGoCatalog.EffortLadder)
        {
            var payload = ChatPayload(id, "What is 37 times 43? Reply with only the number.");
            payload["reasoning_effort"] = effort;
            var call = await PostAsync(client, "chat/completions", payload, apiKey, stream: false, null, ct);
            efforts.Add(new OpenCodeGoEffortResult(effort, call.Ok, call.CompletionTokens, call.ReasoningTokens, call.LatencyMs, call.Ok ? null : call.Error));
        }

        var streamPayload = ChatPayload(id, "Reply with the single word: ready");
        streamPayload["stream"] = true;
        var stream = await PostAsync(client, "chat/completions", streamPayload, apiKey, stream: true, null, ct);

        var toolPayload = ChatPayload(id, "What is the weather in Paris? Use the tool.");
        toolPayload["tool_choice"] = "auto";
        toolPayload["tools"] = new[]
        {
            new
            {
                type = "function",
                function = new
                {
                    name = "get_weather",
                    description = "Get the weather for a city.",
                    parameters = new
                    {
                        type = "object",
                        properties = new { city = new { type = "string" } },
                        required = new[] { "city" },
                    },
                },
            },
        };
        var tools = await PostAsync(client, "chat/completions", toolPayload, apiKey, stream: false, null, ct);

        var visionPayload = ChatPayload(id, "Is this image blank? One word.");
        visionPayload["messages"] = new object[]
        {
            new
            {
                role = "user",
                content = new object[]
                {
                    new { type = "text", text = "Is this image blank? One word." },
                    new { type = "image_url", image_url = new { url = "data:image/png;base64," + TinyPng } },
                },
            },
        };
        var vision = await PostAsync(client, "chat/completions", visionPayload, apiKey, stream: false, null, ct);

        // One turn through the real Sami gateway: qualified id -> native model -> effort -> adapter.
        var accepted = efforts.Where(e => e.Accepted).Select(e => e.Effort).ToList();
        var e2e = await RunEndToEndAsync(id, effort: null, adminUserId, ct);
        string? e2eEffort = null;
        if (e2e.Ok && accepted.Count > 0)
        {
            // Prove the effort suffix reaches the gateway too, using the strongest accepted value.
            e2eEffort = accepted[^1];
            var withEffort = await RunEndToEndAsync(id, e2eEffort, adminUserId, ct);
            if (!withEffort.Ok) e2e = (false, e2e.LatencyMs + withEffort.LatencyMs, $"with effort {e2eEffort}: {withEffort.Error}");
            else e2e = (true, e2e.LatencyMs + withEffort.LatencyMs, null);
        }

        var offered = chat.Ok && stream.Ok && e2e.Ok;
        var status = offered ? "ok" : "partial";
        string? note = null;
        if (!stream.Ok) note = "Streaming failed: " + stream.Error;
        else if (!e2e.Ok) note = "Through Sami: " + e2e.Error;
        else if (accepted.Count == 0) note = "Accepts no reasoning-effort value (no dropdown is shown).";

        return new OpenCodeGoModelResult(
            id, label, free, "chat", status,
            ChatOk: true, ChatLatencyMs: chat.LatencyMs, ReturnedReasoning: chat.Reasoning is { Length: > 0 } || efforts.Any(e => e.ReasoningTokens > 0),
            StreamingOk: stream.Ok, ToolsAccepted: tools.Ok, ToolCalled: tools.ToolCalled, VisionOk: vision.Ok,
            Efforts: efforts, EndToEndOk: e2e.Ok, EndToEndLatencyMs: e2e.LatencyMs, EndToEndError: e2e.Ok ? null : e2e.Error,
            Note: note);
    }

    private static Dictionary<string, object?> ChatPayload(string model, string prompt) => new()
    {
        ["model"] = model,
        ["messages"] = new[] { new { role = "user", content = prompt } },
        ["max_tokens"] = ProbeMaxTokens,
        ["stream"] = false,
    };

    private static OpenCodeGoModelResult Failed(
        string id, string protocol, string? error, string status = "failed", string? label = null, bool? free = null, string? note = null)
        => new(
            id, label ?? OpenCodeGoCatalog.LabelFor(id), free ?? OpenCodeGoCatalog.IsFree(id), protocol, status,
            ChatOk: false, ChatLatencyMs: 0, ReturnedReasoning: false, StreamingOk: false, ToolsAccepted: false,
            ToolCalled: false, VisionOk: false, Efforts: [], EndToEndOk: false, EndToEndLatencyMs: 0,
            EndToEndError: null, Note: note ?? error);

    /// <summary>A real Sami admin turn on this model through the production gateway.</summary>
    private async Task<(bool Ok, int LatencyMs, string? Error)> RunEndToEndAsync(
        string id, string? effort, string adminUserId, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(CallTimeout);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var gateway = scope.ServiceProvider.GetRequiredService<IAiAssistantGateway>();
            var model = AssistantModelCatalog.OpenCodeModelPrefix + id + (effort is null ? string.Empty : "|effort=" + effort);
            var messages = new List<LlmMessage>
            {
                new("system", "You are a connectivity test for an OET platform. Answer in one short sentence."),
                new("user", "Name the four OET sub-tests."),
            };

            var text = new StringBuilder();
            string? servedProvider = null;
            await foreach (var chunk in gateway.StreamCompleteWithToolsAsync(
                AiFeatureCodes.AiAssistantAdmin,
                adminUserId,
                messages,
                Array.Empty<AiToolDefinition>(),
                model,
                timeout.Token,
                inputRoute: "opencode-go-live-check"))
            {
                switch (chunk)
                {
                    case LlmTextChunk t: text.Append(t.Text); break;
                    case LlmServedModel served: servedProvider = served.ProviderCode; break;
                }
            }

            sw.Stop();
            if (!string.Equals(servedProvider, OpenCodeProviderDefaults.ProviderCode, StringComparison.OrdinalIgnoreCase))
                return (false, (int)sw.ElapsedMilliseconds, Shorten(text.Length > 0 ? text.ToString() : "no provider answered"));
            return text.Length == 0
                ? (false, (int)sw.ElapsedMilliseconds, "empty answer")
                : (true, (int)sw.ElapsedMilliseconds, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            return (false, (int)sw.ElapsedMilliseconds, "timed out");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "OpenCode Go end-to-end turn threw for {Model}.", id);
            return (false, (int)sw.ElapsedMilliseconds, "exception");
        }
    }

    // ── raw call ──────────────────────────────────────────────────────────────────────────────

    private sealed record RawCall(
        bool Ok, string? Error, string? Content, string? Reasoning, int? CompletionTokens, int? ReasoningTokens,
        bool ToolCalled, int LatencyMs);

    private static async Task<RawCall> PostAsync(
        HttpClient client, string path, Dictionary<string, object?> payload, string apiKey, bool stream,
        Action<HttpRequestHeaders>? headers, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            };
            headers?.Invoke(request.Headers);
            using var response = await client.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            sw.Stop();
            if (!response.IsSuccessStatusCode)
            {
                var error = AiProviderErrorParser.Parse(
                    AiProviderErrorDialect.OpenAi, (int)response.StatusCode, body, response.Headers, apiKey, retainProviderText: true);
                var text = string.IsNullOrWhiteSpace(error.Message) ? string.Empty : ": " + error.Message;
                return new RawCall(false, $"HTTP {(int)response.StatusCode} {error.Class.ToCode()}{text}", null, null, null, null, false, (int)sw.ElapsedMilliseconds);
            }

            return stream ? ReadStream(body, sw) : Read(body, path, sw);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            return new RawCall(false, "timed out", null, null, null, null, false, (int)sw.ElapsedMilliseconds);
        }
        catch (HttpRequestException ex)
        {
            return new RawCall(false, "network error: " + Shorten(ex.Message), null, null, null, null, false, (int)sw.ElapsedMilliseconds);
        }
    }

    private static RawCall Read(string body, string path, Stopwatch sw)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string? content = null;
            string? reasoning = null;
            var toolCalled = false;
            int? completion = null;
            int? reasoningTokens = null;

            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                if (usage.TryGetProperty("completion_tokens", out var ct1) && ct1.TryGetInt32(out var c)) completion = c;
                else if (usage.TryGetProperty("output_tokens", out var ct2) && ct2.TryGetInt32(out var o)) completion = o;
                if (usage.TryGetProperty("completion_tokens_details", out var details) && details.ValueKind == JsonValueKind.Object
                    && details.TryGetProperty("reasoning_tokens", out var rt) && rt.TryGetInt32(out var r)) reasoningTokens = r;
                else if (usage.TryGetProperty("output_tokens_details", out var odetails) && odetails.ValueKind == JsonValueKind.Object
                    && odetails.TryGetProperty("reasoning_tokens", out var rt2) && rt2.TryGetInt32(out var r2)) reasoningTokens = r2;
            }

            if (path.StartsWith("chat", StringComparison.Ordinal))
            {
                if (root.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0
                    && choices[0].TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
                {
                    content = message.TryGetProperty("content", out var c0) && c0.ValueKind == JsonValueKind.String ? c0.GetString() : null;
                    reasoning = message.TryGetProperty("reasoning_content", out var r0) && r0.ValueKind == JsonValueKind.String ? r0.GetString() : null;
                    toolCalled = message.TryGetProperty("tool_calls", out var tc) && tc.ValueKind == JsonValueKind.Array && tc.GetArrayLength() > 0;
                }
            }
            else if (path == "messages")
            {
                if (root.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (var block in blocks.EnumerateArray())
                    {
                        if (block.TryGetProperty("type", out var type) && type.GetString() == "text"
                            && block.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) sb.Append(t.GetString());
                    }
                    content = sb.ToString();
                }
            }
            else if (path == "responses")
            {
                if (root.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (var item in output.EnumerateArray())
                    {
                        if (!item.TryGetProperty("content", out var parts) || parts.ValueKind != JsonValueKind.Array) continue;
                        foreach (var part in parts.EnumerateArray())
                        {
                            if (part.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) sb.Append(t.GetString());
                        }
                    }
                    content = sb.ToString();
                }
            }

            var ok = !string.IsNullOrWhiteSpace(content) || !string.IsNullOrWhiteSpace(reasoning) || toolCalled;
            return new RawCall(ok, ok ? null : "answered with no content", content, reasoning, completion, reasoningTokens, toolCalled, (int)sw.ElapsedMilliseconds);
        }
        catch (JsonException)
        {
            return new RawCall(false, "response was not JSON", null, null, null, null, false, (int)sw.ElapsedMilliseconds);
        }
    }

    private static RawCall ReadStream(string body, Stopwatch sw)
    {
        var content = new StringBuilder();
        var reasoning = new StringBuilder();
        var sawData = false;
        foreach (var raw in body.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("data:", StringComparison.Ordinal)) continue;
            var payload = line["data:".Length..].Trim();
            if (payload.Length == 0 || payload == "[DONE]") continue;
            sawData = true;
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (!doc.RootElement.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0) continue;
                if (!choices[0].TryGetProperty("delta", out var delta)) continue;
                if (delta.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String) content.Append(c.GetString());
                if (delta.TryGetProperty("reasoning_content", out var r) && r.ValueKind == JsonValueKind.String) reasoning.Append(r.GetString());
            }
            catch (JsonException) { /* a partial delta is not a failure */ }
        }

        var ok = sawData && (content.Length > 0 || reasoning.Length > 0);
        return new RawCall(ok, ok ? null : "no streamed data", content.ToString(), reasoning.ToString(), null, null, false, (int)sw.ElapsedMilliseconds);
    }

    // ── persistence ───────────────────────────────────────────────────────────────────────────

    private async Task PersistAsync(IReadOnlyList<OpenCodeGoModelResult> results)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = DateTimeOffset.UtcNow;
        var existing = await db.AiProviderModelCapabilities
            .Where(c => c.ProviderCode == OpenCodeProviderDefaults.ProviderCode)
            .ToListAsync();

        foreach (var r in results)
        {
            var row = existing.FirstOrDefault(c => string.Equals(c.Model, r.Model, StringComparison.OrdinalIgnoreCase));
            if (row is null)
            {
                row = new AiProviderModelCapability
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ProviderCode = OpenCodeProviderDefaults.ProviderCode,
                    Model = r.Model,
                    CreatedAt = now,
                };
                db.AiProviderModelCapabilities.Add(row);
            }

            var accepted = r.Efforts.Where(e => e.Accepted).Select(e => e.Effort).ToArray();
            row.SupportsTools = r.ToolsAccepted;
            row.SupportsVision = r.VisionOk;
            row.SupportsDocuments = false;
            row.SupportsJsonMode = false;
            row.SupportsEmbeddings = false;
            row.SupportsStreaming = r.StreamingOk;
            row.SupportsThinking = r.ReturnedReasoning || accepted.Length > 0;
            row.ThinkingCanBeDisabled = false;
            row.AllowedReasoningEffortsCsv = string.Join(',', accepted);
            row.ProbeStatus = r.Status == "ok" ? "ok" : r.Status == "partial" ? "partial" : "rejected";
            var detail = $"{OpenCodeGoCatalog.LiveCheckMarker}proto={r.Protocol};chat={(r.ChatOk ? "ok" : "no")};stream={(r.StreamingOk ? "ok" : "no")};"
                         + $"tools={(r.ToolsAccepted ? (r.ToolCalled ? "called" : "accepted") : "no")};vision={(r.VisionOk ? "ok" : "no")};"
                         + $"e2e={(r.EndToEndOk ? "ok" : "no")}"
                         + (r.Note is null ? string.Empty : ";note=" + r.Note);
            row.ProbeDetail = detail.Length <= 512 ? detail : detail[..512];
            row.ProbedAtUtc = now;
            row.UpdatedAt = now;
        }

        // The registry enforces the row's allow-list on every request, so a model the check verified
        // must be on it. An EMPTY list already means "no restriction" and is left alone.
        var provider = await db.AiProviders.FirstOrDefaultAsync(p => p.Code == OpenCodeProviderDefaults.ProviderCode);
        if (provider is not null && !string.IsNullOrWhiteSpace(provider.AllowedModelsCsv))
        {
            var current = provider.AllowedModelsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var merged = current
                .Concat(results.Where(r => r.Status == "ok").Select(r => r.Model))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var csv = string.Join(',', merged);
            if (csv.Length <= 4096 && !string.Equals(csv, provider.AllowedModelsCsv, StringComparison.Ordinal))
            {
                provider.AllowedModelsCsv = csv;
                provider.UpdatedAt = now;
            }
        }

        await db.SaveChangesAsync();
    }

    private static string Shorten(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var oneLine = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return oneLine.Length <= 200 ? oneLine : oneLine[..200] + "…";
    }
}
