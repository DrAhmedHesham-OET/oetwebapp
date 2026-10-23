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
/// <param name="Protocol">chat (chat-completions), messages (Anthropic) or responses (OpenAI) — measured.</param>
public sealed record OpenCodeGoModel(string Id, string Label, bool Free, string[] Efforts, string Protocol = "chat");

/// <summary>
/// The OpenCode Go models admin Sami offers (owner directive 12 Oct 2026). Once the live check has run,
/// the list is exactly what that check observed on the owner's own key: every model that answered, its
/// protocol, and per model only the reasoning efforts the gateway actually accepted. Before it has run,
/// the built-in chat-completions list is shown with the efforts documented for each family.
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

    /// <summary>
    /// Meta sells Muse Spark in a Standard and a discounted Contributor tier (<c>muse-spark-1.3-contributor</c>).
    /// Meta's model page says <c>max</c> reasoning is available on the Standard tier only, and the Contributor
    /// tier tops out at <c>xhigh</c>. The gateway still answers HTTP 200 to a <c>max</c> it does not honour,
    /// so "accepted by the gateway" is not "offered by the vendor" for these ids and the list is capped here.
    /// </summary>
    public static bool IsContributorTier(string id)
        => id.StartsWith("muse-spark-", StringComparison.Ordinal) && id.Contains("-contributor", StringComparison.Ordinal);

    /// <summary>The efforts the vendor documents for this model, out of the ones the gateway accepted.</summary>
    public static string[] WithinVendorLimit(string id, IEnumerable<string> efforts)
        => IsContributorTier(id) ? efforts.Where(e => !string.Equals(e, "max", StringComparison.Ordinal)).ToArray() : efforts.ToArray();

    /// <summary>An effort already pinned on a thread or route (<c>|effort=max</c>) is sent as <c>xhigh</c> on a tier that has no <c>max</c>.</summary>
    public static string? ClampEffort(string id, string? effort)
        => string.Equals(effort, "max", StringComparison.Ordinal) && IsContributorTier(id) ? "xhigh" : effort;

    private static readonly Dictionary<string, string> WordCase = new(StringComparer.Ordinal)
    {
        ["gpt"] = "GPT", ["glm"] = "GLM", ["mimo"] = "MiMo", ["deepseek"] = "DeepSeek", ["minimax"] = "MiniMax",
        ["kimi"] = "Kimi", ["qwen"] = "Qwen", ["grok"] = "Grok", ["claude"] = "Claude", ["muse"] = "Muse",
        ["longcat"] = "LongCat", ["hy"] = "Hy", ["moe"] = "MoE",
    };

    /// <summary>Plain-language name: the curated label when there is one, otherwise the id made readable.</summary>
    public static string LabelFor(string id)
    {
        var curated = OpenCodeProviderDefaults.GoChatModels.Concat(OpenCodeProviderDefaults.GoFreeModels)
            .FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal)).Label;
        var free = IsFree(id);
        var core = free ? id[..^"-free".Length] : id;
        var label = curated ?? string.Join(' ', core.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => WordCase.TryGetValue(w, out var cased) ? cased : char.ToUpperInvariant(w[0]) + w[1..]));
        return free ? label + " (free)" : label;
    }

    /// <summary>The protocol recorded in a live-check <c>ProbeDetail</c> (<c>proto=messages;</c>), default chat.</summary>
    public static string ProtocolOf(string? probeDetail)
    {
        if (string.IsNullOrWhiteSpace(probeDetail)) return "chat";
        var at = probeDetail.IndexOf("proto=", StringComparison.Ordinal);
        if (at < 0) return "chat";
        var rest = probeDetail[(at + "proto=".Length)..];
        var end = rest.IndexOf(';');
        var value = end < 0 ? rest : rest[..end];
        return value is "messages" or "responses" ? value : "chat";
    }

    private static string DetailValue(string? detail, string key)
    {
        if (string.IsNullOrWhiteSpace(detail)) return string.Empty;
        var token = key + "=";
        var at = detail.IndexOf(token, StringComparison.Ordinal);
        if (at < 0) return string.Empty;
        var rest = detail[(at + token.Length)..];
        var end = rest.IndexOf(';');
        return end < 0 ? rest : rest[..end];
    }

    /// <summary>
    /// The last saved live-check results, rebuilt from the persisted capability rows. A run lives in
    /// the memory of one API process, and a deploy replaces that process, so this is what the screen
    /// shows when no run is in memory. Per-effort token counts are not stored, only which efforts were
    /// accepted.
    /// </summary>
    public static async Task<IReadOnlyList<OpenCodeGoModelResult>> SavedResultsAsync(LearnerDbContext db, CancellationToken ct)
    {
        var rows = await db.AiProviderModelCapabilities
            .AsNoTracking()
            .Where(c => c.ProviderCode == OpenCodeProviderDefaults.ProviderCode
                        && c.ProbeDetail != null && c.ProbeDetail.StartsWith(LiveCheckMarker))
            .OrderBy(c => c.Model)
            .ToListAsync(ct);

        return rows.Select(r =>
        {
            var protocol = DetailValue(r.ProbeDetail, "proto");
            var e2e = DetailValue(r.ProbeDetail, "e2e") == "ok";
            var tools = DetailValue(r.ProbeDetail, "tools");
            var status = r.ProbeStatus switch { "ok" => "ok", "partial" => "partial", _ => "failed" };
            var accepted = WithinVendorLimit(
                    r.Model,
                    r.AllowedReasoningEffortsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Select(e => new OpenCodeGoEffortResult(e, true, null, null, 0, null))
                .ToArray();
            var note = DetailValue(r.ProbeDetail, "note");
            return new OpenCodeGoModelResult(
                r.Model, LabelFor(r.Model), IsFree(r.Model),
                string.IsNullOrEmpty(protocol) ? "chat" : protocol, status,
                ChatOk: DetailValue(r.ProbeDetail, "chat") == "ok" || status != "failed", ChatLatencyMs: 0,
                ReturnedReasoning: r.SupportsThinking, StreamingOk: r.SupportsStreaming,
                ToolsAccepted: r.SupportsTools, ToolCalled: tools == "called", VisionOk: r.SupportsVision,
                Efforts: accepted, EndToEndOk: e2e, EndToEndLatencyMs: 0, EndToEndError: null,
                Note: string.IsNullOrEmpty(note) ? null : note);
        }).ToArray();
    }

    public static IReadOnlyList<OpenCodeGoModel> BuiltIn()
        => OpenCodeProviderDefaults.GoChatModels
            .Concat(OpenCodeProviderDefaults.GoFreeModels)
            .Select(m => new OpenCodeGoModel(m.Id, LabelFor(m.Id), IsFree(m.Id), OpenCodeProviderDefaults.ReasoningEfforts(m.Id)))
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
                WithinVendorLimit(
                    r.Model,
                    r.AllowedReasoningEffortsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)),
                ProtocolOf(r.ProbeDetail)))
            .ToList();

        // Free models are ALWAYS in the list (owner directive 12 Oct 2026: never leave one behind), so a
        // check that could not verify one - a rate limit, a gateway blip - must not make it vanish. It is
        // labelled "not verified" until a check passes it, which is the honest middle: present, never
        // claimed to work when it was not seen working.
        var freeIds = OpenCodeProviderDefaults.GoFreeModels.Select(m => m.Id)
            .Concat(rows.Where(r => IsFree(r.Model) && IsPlausibleModelId(r.Model)).Select(r => r.Model))
            .Distinct(StringComparer.Ordinal);
        foreach (var id in freeIds)
        {
            if (models.Any(m => string.Equals(m.Id, id, StringComparison.Ordinal))) continue;
            var seen = rows.FirstOrDefault(r => string.Equals(r.Model, id, StringComparison.Ordinal));
            var efforts = seen is null
                ? OpenCodeProviderDefaults.ReasoningEfforts(id)
                : WithinVendorLimit(
                    id,
                    seen.AllowedReasoningEffortsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            models.Add(new OpenCodeGoModel(id, LabelFor(id) + " · not verified", true, efforts, seen is null ? "chat" : ProtocolOf(seen.ProbeDetail)));
        }

        return (models.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToArray(), true);
    }
}

/// <summary>What the gateway did with one reasoning-effort value on one model.</summary>
public sealed record OpenCodeGoEffortResult(
    string Effort, bool Accepted, int? CompletionTokens, int? ReasoningTokens, int LatencyMs, string? Error);

/// <summary>Everything the live check observed about one model.</summary>
/// <param name="Protocol">chat, messages or responses (usable); none = no protocol answered.</param>
/// <param name="Status">ok (offered), partial (answers but not through Sami), failed.</param>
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

    /// <summary>When set, ONLY these models are checked (a one-model check): discovery is skipped and
    /// every other saved row is left exactly as it was.</summary>
    public IReadOnlyList<string>? OnlyModels { get; init; }

    public bool Partial => OnlyModels is { Count: > 0 };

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
    /// <summary>Starts a check in the background; returns the run already in progress if there is one.
    /// <paramref name="onlyModels"/> limits it to those model ids (nothing else is re-measured or touched).</summary>
    OpenCodeGoCheckRun Start(string adminUserId, IReadOnlyList<string>? onlyModels = null);

    OpenCodeGoCheckRun? Latest();
}

/// <summary>
/// On-demand, admin-only live check of the OpenCode Go subscription (owner directive 12 Oct 2026:
/// "test everything end to end"; owner-confirmed in-app self-check, the same pattern as the Pipeline
/// self-check and the provider capability probe: never CI, never a schedule).
///
/// <para>
/// For every model the key can see it measures, against the live gateway with the stored key: which
/// protocol answers (chat-completions, else Anthropic messages, else OpenAI responses); which
/// reasoning-effort values the gateway ACCEPTS, with the reasoning tokens each produced; streaming,
/// tool acceptance and image input on chat-completions; and one turn through the real Sami gateway
/// (qualified id, native model, protocol adapter, effort, a tool definition) so the wiring is
/// exercised, not just the vendor. Results are persisted so the admin picker offers exactly what
/// worked, with exactly the efforts that were accepted.
/// </para>
///
/// <para>
/// The Sami turn runs with the configured fallback model switched off (the gateway recognises
/// <see cref="InputRoute"/>), so a failure is reported as a failure and never answered by another
/// vendor's quota. Nothing here writes the provider key anywhere; error text goes through the
/// provider-error parser, which redacts keys and caps length.
/// </para>
/// </summary>
public sealed class OpenCodeGoLiveCheck(
    IServiceScopeFactory scopeFactory,
    IHttpClientFactory httpClientFactory,
    ILogger<OpenCodeGoLiveCheck> logger) : IOpenCodeGoLiveCheck
{
    /// <summary>The usage-trace tag of a check turn; the gateway skips the configured fallback for it.</summary>
    public const string InputRoute = "opencode-go-live-check";

    private static int Concurrency => OetLearner.Api.Services.TunableConfig.Tunables.AiLeftOpenCodeCheckConcurrency.Value;
    private static int ProbeMaxTokens => OetLearner.Api.Services.TunableConfig.Tunables.AiLeftOpenCodeCheckProbeMaxTokens.Value;
    private static TimeSpan CallTimeout => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.AiOpenCodeCallTimeoutSeconds.Value);
    private const string TinyPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    // A short multi-step problem: a model that honours its effort setting visibly reasons for
    // different lengths, which "37 times 43" never showed.
    private const string EffortPrompt =
        "A bakery sells muffins at 3 for 4.50 and cookies at 5 for 4.00. Maya buys 12 muffins and 15 cookies "
        + "and pays with a 50.00 note. How much change does she get? Give only the final amount.";

    private static readonly AiToolDefinition ProbeTool = new(
        "get_weather", "get_weather", "Get the weather for a city.", AiToolCategory.Read,
        "{\"type\":\"object\",\"properties\":{\"city\":{\"type\":\"string\"}},\"required\":[\"city\"]}");

    private readonly object gate = new();
    private OpenCodeGoCheckRun? latest;

    public OpenCodeGoCheckRun? Latest()
    {
        lock (gate) return latest;
    }

    public OpenCodeGoCheckRun Start(string adminUserId, IReadOnlyList<string>? onlyModels = null)
    {
        lock (gate)
        {
            if (latest is { Status: "running" }) return latest;
            var run = new OpenCodeGoCheckRun
            {
                Id = Guid.NewGuid().ToString("N"),
                AdminUserId = adminUserId,
                StartedAt = DateTimeOffset.UtcNow,
                OnlyModels = onlyModels is { Count: > 0 } ? onlyModels : null,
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

            // A one-model check tests exactly the ids asked for (e.g. a model the Go listing did not
            // show): no discovery, and no other saved row is rewritten.
            var (ids, source) = run.OnlyModels is { Count: > 0 } only
                ? (only.ToList(), "requested model only")
                : await DiscoverAsync(baseUrl, apiKey);
            run.SetTargets(ids.Count, source);

            // The registry refuses a model that is not on the row's allow-list, so every discovered
            // model is added to it BEFORE it is tested (an empty list already means "no restriction").
            await WidenAllowListAsync(ids);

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
                        result = Failed(id, "none", "The check itself failed for this model.");
                    }
                    run.Add(result);
                    // Saved as soon as it is known, so a deploy that replaces this process mid-run
                    // keeps every model already checked and the picker is already right for them.
                    try { await PersistAsync([result]); }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        logger.LogWarning(ex, "Could not save the live-check result for {Model}.", result.Model);
                    }
                });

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

    private async Task WidenAllowListAsync(IReadOnlyList<string> ids)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var provider = await db.AiProviders.FirstOrDefaultAsync(p => p.Code == OpenCodeProviderDefaults.ProviderCode);
        if (provider is null || string.IsNullOrWhiteSpace(provider.AllowedModelsCsv)) return;

        var current = provider.AllowedModelsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var csv = string.Join(',', current.Concat(ids).Distinct(StringComparer.Ordinal));
        if (csv.Length > 4096 || string.Equals(csv, provider.AllowedModelsCsv, StringComparison.Ordinal)) return;
        provider.AllowedModelsCsv = csv;
        provider.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
    }

    // ── one model ─────────────────────────────────────────────────────────────────────────────

    private static (string Path, Dictionary<string, object?> Payload, Action<HttpRequestHeaders>? Headers) ProbeRequest(
        string protocol, string apiKey, string model, string prompt, string? effort)
    {
        switch (protocol)
        {
            case "messages":
            {
                var payload = new Dictionary<string, object?>
                {
                    ["model"] = model,
                    ["max_tokens"] = ProbeMaxTokens,
                    ["messages"] = new[] { new { role = "user", content = prompt } },
                };
                if (effort is not null)
                {
                    payload["thinking"] = new Dictionary<string, object?> { ["type"] = "adaptive" };
                    payload["output_config"] = new Dictionary<string, object?> { ["effort"] = effort };
                }

                return ("messages", payload, h =>
                {
                    h.TryAddWithoutValidation("x-api-key", apiKey);
                    h.TryAddWithoutValidation("anthropic-version", "2023-06-01");
                });
            }
            case "responses":
            {
                var payload = new Dictionary<string, object?>
                {
                    ["model"] = model,
                    ["input"] = prompt,
                    ["max_output_tokens"] = ProbeMaxTokens,
                };
                if (effort is not null) payload["reasoning"] = new Dictionary<string, object?> { ["effort"] = effort };
                return ("responses", payload, null);
            }
            default:
            {
                var payload = ChatPayload(model, prompt);
                if (effort is not null) payload["reasoning_effort"] = effort;
                return ("chat/completions", payload, null);
            }
        }
    }

    private async Task<OpenCodeGoModelResult> CheckModelAsync(
        string id, string baseUrl, string apiKey, string adminUserId, CancellationToken ct)
    {
        using var client = NewClient(baseUrl, apiKey, "livecheck-" + id);
        var label = OpenCodeGoCatalog.LabelFor(id);
        var free = OpenCodeGoCatalog.IsFree(id);

        // Which protocol answers? chat-completions first (the platform's native path), then the two
        // others, so an adapter is only used for a model that genuinely needs one.
        var protocol = "chat";
        var baseline = await Send(client, "chat", id, "Reply with the single word: ready", null, apiKey, ct);
        string? chatError = baseline.Error;
        if (!baseline.Ok)
        {
            var messages = await Send(client, "messages", id, "Reply with the single word: ready", null, apiKey, ct);
            if (messages.Ok) { protocol = "messages"; baseline = messages; }
            else
            {
                var responses = await Send(client, "responses", id, "Reply with the single word: ready", null, apiKey, ct);
                if (responses.Ok) { protocol = "responses"; baseline = responses; }
                else return Failed(id, "none", chatError ?? "no protocol answered", label: label, free: free);
            }
        }

        // Reasoning efforts: ask for each value and record whether it was accepted and what it cost.
        var efforts = new List<OpenCodeGoEffortResult>();
        foreach (var effort in OpenCodeGoCatalog.EffortLadder)
        {
            var call = await Send(client, protocol, id, EffortPrompt, effort, apiKey, ct);
            efforts.Add(new OpenCodeGoEffortResult(effort, call.Ok, call.CompletionTokens, call.ReasoningTokens, call.LatencyMs, call.Ok ? null : call.Error));
        }

        // Streaming, tool acceptance and image input are measured on chat-completions, where the
        // platform streams and attaches tools; the other protocols are buffered adapters whose tool
        // handling is exercised by the Sami turn below.
        var streamingOk = protocol != "chat";
        var toolsAccepted = true;
        var toolCalled = false;
        var visionOk = false;
        if (protocol == "chat")
        {
            var streamPayload = ChatPayload(id, "Reply with the single word: ready");
            streamPayload["stream"] = true;
            var stream = await PostAsync(client, "chat/completions", streamPayload, apiKey, stream: true, null, ct);
            streamingOk = stream.Ok;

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
            toolsAccepted = tools.Ok;
            toolCalled = tools.ToolCalled;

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
            visionOk = (await PostAsync(client, "chat/completions", visionPayload, apiKey, stream: false, null, ct)).Ok;
        }

        // Record protocol and tool support first: the gateway reads them to pick the adapter.
        await RecordCapabilityAsync(id, protocol, toolsAccepted);

        var accepted = OpenCodeGoCatalog.WithinVendorLimit(id, efforts.Where(e => e.Accepted).Select(e => e.Effort)).ToList();
        var e2e = await RunEndToEndAsync(id, effort: null, adminUserId, ct);
        if (!e2e.Ok && toolsAccepted)
        {
            // A model that cannot take a tools array is still usable for chat: record that and retry
            // without them (the gateway then sends none).
            await RecordCapabilityAsync(id, protocol, supportsTools: false);
            var retry = await RunEndToEndAsync(id, effort: null, adminUserId, ct);
            if (retry.Ok) { toolsAccepted = false; e2e = retry; }
            else await RecordCapabilityAsync(id, protocol, supportsTools: true);
        }

        if (e2e.Ok && accepted.Count > 0)
        {
            // Prove the effort suffix reaches the gateway too, using the strongest accepted value.
            var strongest = accepted[^1];
            var withEffort = await RunEndToEndAsync(id, strongest, adminUserId, ct);
            e2e = withEffort.Ok
                ? (true, e2e.LatencyMs + withEffort.LatencyMs, null)
                : (false, e2e.LatencyMs + withEffort.LatencyMs, $"with effort {strongest}: {withEffort.Error}");
        }

        string? diagnosis = null;
        if (!e2e.Ok) diagnosis = await DiagnoseAsync(client, protocol, id, apiKey, ct);

        var offered = protocol == "chat" ? streamingOk && e2e.Ok : e2e.Ok;
        string? note = null;
        if (protocol != "chat") note = $"Served on the {protocol} protocol through an adapter (buffered, not streamed).";
        if (!streamingOk) note = "Streaming failed.";
        else if (!e2e.Ok) note = "Through Sami: " + e2e.Error + (diagnosis is null ? string.Empty : " | " + diagnosis);
        else if (!toolsAccepted) note = "Rejects a tools array: chat only, no platform tools.";
        else if (accepted.Count == 0) note = "Accepts no reasoning-effort value (no dropdown is shown).";

        return new OpenCodeGoModelResult(
            id, label, free, protocol, offered ? "ok" : "partial",
            ChatOk: true, ChatLatencyMs: baseline.LatencyMs,
            ReturnedReasoning: baseline.Reasoning is { Length: > 0 } || efforts.Any(e => e.ReasoningTokens > 0),
            StreamingOk: streamingOk, ToolsAccepted: toolsAccepted, ToolCalled: toolCalled, VisionOk: visionOk,
            Efforts: efforts, EndToEndOk: e2e.Ok, EndToEndLatencyMs: e2e.LatencyMs, EndToEndError: e2e.Ok ? null : e2e.Error,
            Note: note);
    }

    /// <summary>
    /// Replays the shape of a Sami turn straight at the gateway with one feature removed at a time, so a
    /// "provider_invalid_request" that hides the vendor's text is explained by the vendor's own message
    /// and by which single change makes it pass. Runs only for a model whose Sami turn failed.
    /// </summary>
    private async Task<string> DiagnoseAsync(HttpClient client, string protocol, string id, string apiKey, CancellationToken ct)
    {
        var parts = new List<string>();
        async Task Try(string name, string path, Dictionary<string, object?> payload, Action<HttpRequestHeaders>? headers)
        {
            var call = await PostAsync(client, path, payload, apiKey, stream: false, headers, ct);
            parts.Add($"{name}: {(call.Ok ? "ok" : Shorten(call.Error)[..Math.Min(Shorten(call.Error).Length, 110)])}");
        }

        var system = "You are a connectivity test for an OET platform. Answer in one short sentence.";
        var user = "Name the four OET sub-tests.";
        var chatTool = new[]
        {
            new
            {
                type = "function",
                function = new
                {
                    name = "get_weather",
                    description = "Get the weather for a city.",
                    parameters = new { type = "object", properties = new { city = new { type = "string" } }, required = new[] { "city" } },
                },
            },
        };

        if (protocol == "chat")
        {
            Dictionary<string, object?> Chat(bool temperature, bool effort, bool tools)
            {
                var p = new Dictionary<string, object?>
                {
                    ["model"] = id,
                    ["messages"] = new object[] { new { role = "system", content = system }, new { role = "user", content = user } },
                    ["max_tokens"] = 16384,
                    ["stream"] = false,
                };
                if (temperature) p["temperature"] = 0.7;
                if (effort) p["reasoning_effort"] = "max";
                if (tools) { p["tool_choice"] = "auto"; p["tools"] = chatTool; }
                return p;
            }

            await Try("as Sami sent it", "chat/completions", Chat(true, true, true), null);
            await Try("no temperature", "chat/completions", Chat(false, true, true), null);
            await Try("no effort", "chat/completions", Chat(true, false, true), null);
            await Try("no tools", "chat/completions", Chat(true, true, false), null);
            await Try("bare", "chat/completions", Chat(false, false, false), null);
        }
        else if (protocol == "messages")
        {
            var anthropicTool = new[]
            {
                new
                {
                    name = "get_weather",
                    description = "Get the weather for a city.",
                    input_schema = new { type = "object", properties = new { city = new { type = "string" } }, required = new[] { "city" } },
                },
            };

            Dictionary<string, object?> Msg(bool temperature, bool cache, bool tools)
            {
                var p = new Dictionary<string, object?>
                {
                    ["model"] = id,
                    ["max_tokens"] = 4096,
                    ["messages"] = new[] { new { role = "user", content = user } },
                };
                if (temperature) p["temperature"] = 0.7;
                p["system"] = cache
                    ? new object[] { new Dictionary<string, object?> { ["type"] = "text", ["text"] = system, ["cache_control"] = new Dictionary<string, object?> { ["type"] = "ephemeral" } } }
                    : system;
                if (tools) { p["tools"] = anthropicTool; p["tool_choice"] = new Dictionary<string, object?> { ["type"] = "auto" }; }
                return p;
            }

            Action<HttpRequestHeaders> plain = h =>
            {
                h.TryAddWithoutValidation("x-api-key", apiKey);
                h.TryAddWithoutValidation("anthropic-version", "2023-06-01");
            };
            Action<HttpRequestHeaders> beta = h =>
            {
                plain(h);
                h.TryAddWithoutValidation("anthropic-beta", "prompt-caching-2024-07-31");
            };

            await Try("as the adapter sent it", "messages", Msg(true, true, true), beta);
            await Try("no beta header", "messages", Msg(true, true, true), plain);
            await Try("no cache_control", "messages", Msg(true, false, true), plain);
            await Try("no temperature", "messages", Msg(false, true, true), plain);
            await Try("no tools", "messages", Msg(true, true, false), plain);
            await Try("bare", "messages", Msg(false, false, false), plain);
        }

        var text = string.Join(" | ", parts);
        return text.Length <= 430 ? text : text[..430];
    }

    private Task<RawCall> Send(HttpClient client, string protocol, string model, string prompt, string? effort, string apiKey, CancellationToken ct)
    {
        var (path, payload, headers) = ProbeRequest(protocol, apiKey, model, prompt, effort);
        return PostAsync(client, path, payload, apiKey, stream: false, headers, ct);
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
            var toolRequested = false;
            await foreach (var chunk in gateway.StreamCompleteWithToolsAsync(
                AiFeatureCodes.AiAssistantAdmin,
                adminUserId,
                messages,
                new[] { ProbeTool },
                model,
                timeout.Token,
                inputRoute: InputRoute))
            {
                switch (chunk)
                {
                    case LlmTextChunk t: text.Append(t.Text); break;
                    case LlmToolCallChunk: toolRequested = true; break;
                    case LlmServedModel served: servedProvider = served.ProviderCode; break;
                }
            }

            sw.Stop();
            if (!string.Equals(servedProvider, OpenCodeProviderDefaults.ProviderCode, StringComparison.OrdinalIgnoreCase))
                return (false, (int)sw.ElapsedMilliseconds, "not served: " + Shorten(text.Length > 0 ? text.ToString() : "no provider answered"));
            return text.Length == 0 && !toolRequested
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
                    var thinking = new StringBuilder();
                    foreach (var block in blocks.EnumerateArray())
                    {
                        var type = block.TryGetProperty("type", out var ty) ? ty.GetString() : null;
                        if (type == "text" && block.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String) sb.Append(t.GetString());
                        else if (type == "thinking" && block.TryGetProperty("thinking", out var th) && th.ValueKind == JsonValueKind.String) thinking.Append(th.GetString());
                        else if (type == "tool_use") toolCalled = true;
                    }

                    content = sb.ToString();
                    reasoning = thinking.ToString();
                }
            }
            else if (path == "responses")
            {
                if (root.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
                {
                    var sb = new StringBuilder();
                    foreach (var item in output.EnumerateArray())
                    {
                        var type = item.TryGetProperty("type", out var ty) ? ty.GetString() : null;
                        if (type == "function_call") toolCalled = true;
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

    /// <summary>Upserts the minimum the gateway needs before a Sami turn: protocol and tool support.</summary>
    private async Task RecordCapabilityAsync(string model, string protocol, bool supportsTools)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var now = DateTimeOffset.UtcNow;
        var row = await db.AiProviderModelCapabilities
            .FirstOrDefaultAsync(c => c.ProviderCode == OpenCodeProviderDefaults.ProviderCode && c.Model == model);
        if (row is null)
        {
            row = new AiProviderModelCapability
            {
                Id = Guid.NewGuid().ToString("N"),
                ProviderCode = OpenCodeProviderDefaults.ProviderCode,
                Model = model,
                CreatedAt = now,
            };
            db.AiProviderModelCapabilities.Add(row);
        }

        row.SupportsTools = supportsTools;
        row.ProbeStatus = "unknown";
        row.ProbeDetail = $"{OpenCodeGoCatalog.LiveCheckMarker}proto={protocol};pending";
        row.ProbedAtUtc = now;
        row.UpdatedAt = now;
        await db.SaveChangesAsync();
    }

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

            var accepted = OpenCodeGoCatalog.WithinVendorLimit(r.Model, r.Efforts.Where(e => e.Accepted).Select(e => e.Effort));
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

        await db.SaveChangesAsync();
    }

    private static string Shorten(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var oneLine = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return oneLine.Length <= 200 ? oneLine : oneLine[..200] + "…";
    }
}
