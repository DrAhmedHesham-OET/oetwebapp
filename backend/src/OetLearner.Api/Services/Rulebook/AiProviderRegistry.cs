using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Rulebook;

// Registry-backed providers (Slice 5). Resolve config from the DB at call
// time so admins can rotate keys, change base URLs, and add providers
// without a redeploy.
//
// Two concrete dialects are supported out of the box:
//  • OpenAI-compatible (DigitalOcean Serverless, OpenAI Platform, OpenRouter,
//    DeepSeek, Groq, Together, Gemini OpenAI-compat endpoint, …).
//  • Anthropic (native Messages API).

public interface IAiProviderRegistry
{
    Task<AiProvider?> FindByCodeAsync(string code, CancellationToken ct);
    Task<IReadOnlyList<AiProvider>> ListActiveAsync(CancellationToken ct);
    /// <summary>Phase 6b — list active rows for a single capability category
    /// (e.g. <see cref="AiProviderCategory.Tts"/>). Used by voice selectors
    /// and the admin UI to surface the per-category provider pool without
    /// loading every text-chat row.</summary>
    Task<IReadOnlyList<AiProvider>> ListByCategoryAsync(AiProviderCategory category, CancellationToken ct);
    /// <summary>Return platform-held API key plaintext, decrypted.</summary>
    Task<string?> GetPlatformKeyAsync(string providerCode, CancellationToken ct);
    /// <summary>
    /// The live-probed capability record for one model on one provider row, or <see langword="null"/>
    /// when the model has never been probed.
    ///
    /// <para>
    /// Null is meaningful and must stay meaningful: it means "not established", and every consumer
    /// treats it as "no evidence" rather than as "capable". It is what keeps the payload shims from
    /// changing behaviour for the providers nobody has probed yet.
    /// </para>
    /// </summary>
    Task<AiProviderModelCapability?> FindCapabilityAsync(string? providerCode, string? model, CancellationToken ct);
}

public sealed class AiProviderRegistry(
    LearnerDbContext db,
    IDataProtectionProvider dpProvider,
    Microsoft.Extensions.Options.IOptions<OetLearner.Api.Configuration.LiveVoiceOptions>? liveVoice = null)
    : IAiProviderRegistry
{
    /// <summary>Registry code of the OpenAI audio-chat model that judges Speaking audio
    /// (<c>speaking.audio_assess</c>). Seeded keyless by <c>CoreAiProviderSeeder</c>.</summary>
    public const string SpeakingAudioProviderCode = "openai-audio";

    private const string ProtectorPurpose = "AiProvider.PlatformKey.v1";
    private readonly IDataProtector _protector = dpProvider.CreateProtector(ProtectorPurpose);

    public async Task<AiProvider?> FindByCodeAsync(string code, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        code = code.Trim().ToLowerInvariant();
        return await db.AiProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Code == code && p.IsActive, ct);
    }

    public async Task<IReadOnlyList<AiProvider>> ListActiveAsync(CancellationToken ct)
        => await db.AiProviders.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.FailoverPriority)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<AiProvider>> ListByCategoryAsync(AiProviderCategory category, CancellationToken ct)
        => await db.AiProviders.AsNoTracking()
            .Where(p => p.IsActive && p.Category == category)
            .OrderBy(p => p.FailoverPriority)
            .ToListAsync(ct);

    public async Task<string?> GetPlatformKeyAsync(string providerCode, CancellationToken ct)
    {
        var p = await FindByCodeAsync(providerCode, ct);
        if (p is null) return null;
        if (string.IsNullOrEmpty(p.EncryptedApiKey))
        {
            // Two rows run on an account that already funds live voice, so the key is not pasted twice; a key
            // pasted on the row (below) still wins: the Speaking audio judge (OpenAI) and the Gemini text
            // grading fallback (Gemini, owner directive 2026-10-11).
            string? shared = null;
            if (string.Equals(p.Code, SpeakingAudioProviderCode, StringComparison.OrdinalIgnoreCase))
                shared = liveVoice?.Value.OpenAiApiKey;
            else if (string.Equals(p.Code, OetLearner.Api.Services.AiPipeline.AiPipelineDefaults.GeminiProvider, StringComparison.OrdinalIgnoreCase))
                shared = liveVoice?.Value.GeminiApiKey;
            shared = shared?.Trim();
            return string.IsNullOrEmpty(shared) ? null : shared;
        }
        // Keyless subscription sidecar rows store a literal marker, not ciphertext; the sidecar
        // ignores the key header, so hand the marker back instead of failing to decrypt it. Only
        // while the row still points at an allow-listed INTERNAL host (OET_INTERNAL_AI_HOSTS): a
        // vendor row that an admin re-pointed at a public URL must not keep looking credentialed
        // (null = the same "platform key missing" path as an undecryptable key).
        if (WritingSubscriptionProviderDefaults.IsMarkerKey(p.EncryptedApiKey))
            return IsInternalBaseUrl(p.BaseUrl) ? p.EncryptedApiKey : null;
        try { return _protector.Unprotect(p.EncryptedApiKey); }
        catch { return null; }
    }

    private static bool IsInternalBaseUrl(string? baseUrl)
        => Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
           && AiProviderConnectionTester.IsInternalAiHost(uri.Host);

    public async Task<AiProviderModelCapability?> FindCapabilityAsync(string? providerCode, string? model, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(providerCode) || string.IsNullOrWhiteSpace(model)) return null;
        var code = providerCode.Trim().ToLowerInvariant();
        var wanted = model.Trim();
        // EF translates this to a case-sensitive equality on a unique index, so match in memory
        // instead: model ids are stored exactly as sent, but callers vary the casing.
        var candidates = await db.AiProviderModelCapabilities.AsNoTracking()
            .Where(c => c.ProviderCode == code)
            .ToListAsync(ct);
        return candidates.FirstOrDefault(c => string.Equals(c.Model, wanted, StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Universal provider: chooses dispatch by the <see cref="AiProvider.Dialect"/>
/// column so one registered row can target any OpenAI-compatible endpoint
/// (DO Serverless, OpenAI, OpenRouter, …) without adding a new class.
/// </summary>
public sealed class RegistryBackedProvider(
    IHttpClientFactory httpClientFactory,
    IAiProviderRegistry registry,
    Microsoft.Extensions.Options.IOptions<OetLearner.Api.Configuration.AiProviderOptions> options,
    OetLearner.Api.Services.Ai.AiPlatformConcurrencyGate? platformGate = null,
    IDataProtectionProvider? stateProtection = null,
    OetLearner.Api.Services.AiPipeline.ICodexAccessTokenStore? codexTokens = null) : IAiModelProvider
{
    public string Name => "registry";

    // 100s was too short for a genuinely long single generation (a large code
    // dump, deep multi-step reasoning) -- it fails the whole ReAct turn with a
    // generic "error communicating with the AI service" mid-way through what
    // looks to the learner/admin like a long-running task hanging. 300s gives
    // real headroom without being unbounded; still comfortably under the
    // reverse-proxy layers' own read/send timeouts (raised alongside this).
    // Admin tunables (ai.standard_provider_timeout_seconds / ai.ubag_facade_timeout_seconds), read per call.
    private static TimeSpan StandardProviderTimeout => TimeSpan.FromSeconds(Tunables.AiStandardProviderTimeoutSeconds.Value);

    private static TimeSpan UbagFacadeTimeout => TimeSpan.FromSeconds(Tunables.AiUbagFacadeTimeoutSeconds.Value);

    // OpenCode inference gateway (owner directive 2026-10-04). Slow paid-gateway calls get their own
    // small lane instead of the shared platform gate, so they cannot stall Claude/Writing traffic;
    // a full lane fails fast (the learner sees the busy message) rather than queueing.
    // SAMI UAT finding (2026-10-07): one max-effort ReAct turn holds a slot across SEVERAL
    // sequential gateway calls, so a lane of 4 saturated with two learners chatting. The
    // capacity is now an admin tunable with a
    // higher default; the lane still protects Claude/Writing traffic by staying separate.
    // Admin tunable ai.opencode_max_in_flight (default 8), re-read on every acquire so a change applies live.
    public static int OpenCodeMaxInFlight => Tunables.AiOpenCodeMaxInFlight.Value;
    // UAT finding (2026-10-07): 5s of queueing failed whole turns while slots were
    // held by slow max-effort calls. 90s of bounded queueing answers instead — the
    // learner waits longer rather than seeing the busy message. (Admin tunable ai.opencode_lane_wait_seconds.)
    private static TimeSpan OpenCodeLaneWait => TimeSpan.FromSeconds(Tunables.AiOpenCodeLaneWaitSeconds.Value);

    private static readonly OetLearner.Api.Services.Ai.AdjustableConcurrencyGate OpenCodeLane = new(() => Tunables.AiOpenCodeMaxInFlight.Value);

    // Below the ~120 s edge read limit for a non-streamed call, so a stall surfaces as our own timeout.
    // (Admin tunable ai.opencode_call_timeout_seconds, default 100.)
    private static TimeSpan OpenCodeProviderTimeout => TimeSpan.FromSeconds(Tunables.AiOpenCodeCallTimeoutSeconds.Value);

    // Forced thinking can spend the whole output budget before the first answer token.
    // SAMI UAT finding (2026-10-07): at effort=max deepseek-v4.1-flash exhausts 6,144
    // tokens reasoning on long learner turns and returns finish_reason=length with no
    // content. The model supports up to 64k output; floor raised to 16,384 so the
    // answer survives the thinking budget.
    // Admin tunable ai.opencode_min_output_tokens (default 16384).
    private static int OpenCodeMinMaxTokens => Tunables.AiOpenCodeMinOutputTokens.Value;

    // Hard ceiling for the length-retry ladder. The model's own documented output
    // maximum is 64k, so this is the point past which another raise would be asking
    // for more than the provider can return.
    // Admin tunable ai.opencode_max_output_tokens (default 65536).
    private static int OpenCodeMaxMaxTokens => Tunables.AiOpenCodeMaxOutputTokens.Value;

    // SAMI UAT finding (2026-10-08, D-SAMI-003): one raise was not enough. Pack 2 on
    // a9a9fcc07 still logged `output limit` AFTER the retry, so the heaviest turns
    // (the initial diagnostic plan among them) exceed 32,768 output tokens once
    // reasoning is included. Ladder is now 16,384 -> 32,768 -> 65,536, i.e. at most two
    // raises, then the honest failure. A learner waiting longer is the intended trade
    // against refusing the hardest turns outright.
    // Admin tunable ai.opencode_length_retry_ceilings (comma-separated, default "32768,65536"); an unreadable item is skipped.
    private static int[] OpenCodeLengthRetryCeilings => Tunables.AiOpenCodeLengthRetryCeilings.Value
        .Select(s => int.TryParse(s, out var n) && n > 0 ? n : 0)
        .Where(n => n > 0)
        .ToArray();

    private static bool IsUbagFacadeRequest(string baseUrl, AiProviderRequest request)
        => string.Equals(request.ProviderCode, "ubag", StringComparison.OrdinalIgnoreCase)
            || (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
                && string.Equals(uri.Host, "ubag-vps-gateway-1", StringComparison.OrdinalIgnoreCase));

    public async Task<AiProviderCompletion> CompleteAsync(AiProviderRequest request, CancellationToken ct)
    {
        var (baseUrl, apiKey, rowReasoningEffort) = await ResolveCredentialsAsync(request, ct);
        var openCode = OpenCodeProviderDefaults.IsOpenCodeBaseUrl(baseUrl);
        // OpenCode sends reasoning_effort only when its own row sets one: the env default is tuned
        // for other vendors' models and must not leak onto the gateway.
        var reasoningEffort = openCode ? (request.FeatureCode == AiFeatureCodes.OwnerQa ? null : rowReasoningEffort) : rowReasoningEffort ?? options.Value.ReasoningEffort;
        // An admin's per-conversation / per-audience effort pick (Sami on OpenCode Go) wins over the row's
        // setting. Only the assistant gateway sets ThinkingEffort for this provider.
        if (openCode && !string.IsNullOrWhiteSpace(request.ThinkingEffort))
        {
            // "none" means the model accepts no effort value at all, so none is sent (the row's own
            // default would otherwise be applied and rejected).
            // QA validates explicit "none" against the live catalog. Only "default" omits the field there.
            reasoningEffort = !request.OwnerQaCatalogModel && string.Equals(request.ThinkingEffort.Trim(), "none", StringComparison.OrdinalIgnoreCase)
                ? null
                : request.ThinkingEffort.Trim().ToLowerInvariant();
        }

        // The probed capability for the model we are about to call. Resolved ONCE here because three
        // decisions depend on it (streaming, response_format, max_tokens) and the previous arrangement
        // could not make the streaming decision at all — it needed the answer before it was fetched.
        var capability = await registry.FindCapabilityAsync(request.ProviderCode, request.Model, ct);
        // Z.AI streams (measured: ZaiProviderDefaults), so a caller that wants live deltas gets them
        // from it without waiting for a capability probe row to exist.
        var supportsStreaming = openCode || capability?.SupportsStreaming == true
            || (request.OnTextDelta is not null && ZaiProviderDefaults.IsZaiBaseUrl(baseUrl));

        Task<AiProviderCompletion> Invoke() => CallOpenAiCompatibleAsync(baseUrl, apiKey, reasoningEffort, capability, supportsStreaming, request, ct);
        if (openCode)
        {
            var completed = await RunOnOpenCodeLaneAsync(Invoke, ct);
            if (stateProtection is null) throw new InvalidOperationException("Gateway state protection is unavailable.");
            return new AiProviderCompletion
            {
                Text = completed.Text, Usage = completed.Usage, ToolCalls = completed.ToolCalls,
                ServedModel = completed.ServedModel, FinishReason = completed.FinishReason,
                ReasoningObserved = completed.ReasoningObserved || !string.IsNullOrWhiteSpace(completed.ReasoningContent),
                ProviderState = OpenCodeProviderState.Protect(stateProtection, request.SessionKey, completed.ReasoningContent ?? ""),
            };
        }
        // The keyless subscription sidecar (writing-codex-sub) serialises every request on its own
        // CLI lane: a permit here would only be held while the call queues behind other grades and
        // would starve every other platform-key call in this process. The lane is its limiter.
        if (platformGate is null
            || !string.IsNullOrWhiteSpace(request.ApiKeyOverride)
            || WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey))
            return await Invoke();
        return await platformGate.RunAsync(_ => Invoke(), ct);
    }

    private static async Task<AiProviderCompletion> RunOnOpenCodeLaneAsync(
        Func<Task<AiProviderCompletion>> work, CancellationToken ct)
    {
        if (!await OpenCodeLane.WaitAsync(OpenCodeLaneWait, ct))
            throw new InvalidOperationException(
                $"OpenCode provider is at its concurrency limit ({OpenCodeMaxInFlight} in flight); the request was not sent.");
        try
        {
            return await work();
        }
        finally
        {
            OpenCodeLane.Release();
        }
    }

    private async Task<(string baseUrl, string apiKey, string? reasoningEffort)> ResolveCredentialsAsync(AiProviderRequest request, CancellationToken ct)
    {
        var baseUrl = request.BaseUrlOverride;
        var apiKey = request.ApiKeyOverride;
        string? reasoningEffort = null;

        // Filter by OpenAI-compatible dialect so a Cloudflare or Anthropic row
        // sitting at a lower failover priority does not get called via the
        // OpenAI dispatch path with a request shape it cannot understand.
        var providers = (await registry.ListActiveAsync(ct))
            .Where(p => p.Dialect == AiProviderDialect.OpenAiCompatible)
            .ToList();
        var explicitProviderCode = !string.IsNullOrWhiteSpace(request.ProviderCode);
        // An explicit code still selects its row, even an explicit-only one (OpenCode) or a keyless
        // sidecar. With no code only default-eligible rows qualify, so a request that names no
        // provider can never land on a row nobody chose.
        var first = explicitProviderCode
            ? providers.FirstOrDefault(p => string.Equals(p.Code, request.ProviderCode, StringComparison.OrdinalIgnoreCase))
            : providers.FirstOrDefault(AiProviderDefaultEligibility.IsDefaultEligible);
        if (explicitProviderCode && first is null)
        {
            throw new InvalidOperationException($"Requested OpenAI-compatible AI provider '{request.ProviderCode}' is not active or is not OpenAI-compatible.");
        }
        if (first is not null)
        {
            // Model allow-list enforcement (owner directive 2026-10-09).
            //
            // This used to be guarded by `first.Code == "opencode"`, which made the column a lie on
            // every other row: stored, displayed in the admin editor, and never checked. A stored
            // allow-list that is not enforced is worse than none, because an admin reads it as a
            // guarantee — so it is now enforced for ANY row that declares one.
            //
            // Empty means "no restriction" (the documented meaning of the column), so only a
            // NON-empty list constrains. The OpenCode branch keeps its extra direct-gateway base-URL
            // check, which is a property of that gateway's protocol and not of the model list.
            var declaredModels = first.AllowedModelsCsv
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            // The transcription endpoint's compatibility alias is not a chat
            // model and must never appear in the assistant's chooser.
            var transcriptionAlias = first.Code == "ubag" && request.AudioAttachments is { Count: > 0 } && request.Model == "whisper-1";
            // Owner QA validates a separate live chat catalog before each turn, including zero-cost Zen only.
            var qaCatalog = request.OwnerQaCatalogModel && request.FeatureCode == AiFeatureCodes.OwnerQa &&
                first.Code == OpenCodeProviderDefaults.ProviderCode && OpenCodeProviderDefaults.IsDirectGatewayBaseUrl(baseUrl ?? "");
            if (!qaCatalog && !transcriptionAlias && declaredModels.Length > 0 && !declaredModels.Contains(request.Model, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"Model '{request.Model}' is not in the allow-list for provider '{first.Code}'. Check /admin/ai-providers.");
            if (OpenCodeProviderDefaults.ProviderCode.Equals(first.Code, StringComparison.OrdinalIgnoreCase)
                && !OpenCodeProviderDefaults.IsDirectGatewayBaseUrl(first.BaseUrl))
                throw new InvalidOperationException("The selected OpenCode gateway or model is unavailable. Check /admin/ai-providers.");

            // Per-provider ReasoningEffort overrides env default when set.
            if (!string.IsNullOrWhiteSpace(first.ReasoningEffort))
                reasoningEffort = first.ReasoningEffort!.Trim().ToLowerInvariant();
        }

        // The per-row value only: CompleteAsync applies the env default, and only to non-OpenCode hosts.
        if (!string.IsNullOrWhiteSpace(baseUrl) && !string.IsNullOrWhiteSpace(apiKey))
            return (baseUrl, apiKey, reasoningEffort);

        if (first is null)
            throw new InvalidOperationException("No active OpenAI-compatible AI provider registered.");

        baseUrl ??= first.BaseUrl;
        apiKey ??= await registry.GetPlatformKeyAsync(first.Code, ct)
            ?? throw new InvalidOperationException($"Platform API key missing for provider {first.Code}.");
        return (baseUrl, apiKey, reasoningEffort);
    }

    private async Task<AiProviderCompletion> CallOpenAiCompatibleAsync(
        string baseUrl, string apiKey, string? reasoningEffort,
        AiProviderModelCapability? capability, bool supportsStreaming,
        AiProviderRequest request, CancellationToken ct)
    {
        if (request.OnBeforeInference is { } authorize) await authorize(ct);
        var unsafeBaseUrlReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl);
        if (unsafeBaseUrlReason is not null)
            throw new InvalidOperationException(unsafeBaseUrlReason);

        // UBAG facade transcription divert: the facade has no Whisper weights —
        // it serves audio/transcriptions by attaching the clip to a native job
        // and letting the provider web UI listen. Route here (instead of the
        // Whisper-only OpenAiCompatibleProvider branch) when the resolved
        // provider is the ubag row, so every STT caller keeps working with
        // zero call-site changes.
        if (request.AudioAttachments is { Count: > 0 }
            && !request.AudioAsChatInput
            && string.Equals(request.ProviderCode, "ubag", StringComparison.OrdinalIgnoreCase))
        {
            return await CallUbagTranscriptionAsync(baseUrl, apiKey, request, ct);
        }

        var ubagFacade = IsUbagFacadeRequest(baseUrl, request);
        var openCode = OpenCodeProviderDefaults.IsOpenCodeBaseUrl(baseUrl);

        var client = httpClientFactory.CreateClient("AiRegistryClient");
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        client.Timeout = openCode ? OpenCodeProviderTimeout
            : ubagFacade ? UbagFacadeTimeout
            : WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey) ? TimeSpan.FromSeconds(Tunables.AiSubscriptionSidecarTimeoutSeconds.Value)
            : StandardProviderTimeout;
        if (openCode) OpenCodeGatewayHeaders.Apply(client.DefaultRequestHeaders, request.SessionKey);
        // Package 32 / OET Mastery priority lane (owner directive 13 Oct 2026): ask the keyless subscription sidecar
        // (marker key only) to start this job ahead of standard jobs. A public vendor never receives the header.
        if (request.LanePriority && WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                WritingSubscriptionProviderDefaults.LaneHeaderName,
                WritingSubscriptionProviderDefaults.LanePriorityValue);
        }

        // Codex access token (owner directive 2026-10-21): a keyless Codex subscription row whose admin pasted a token
        // sends it to ITS OWN sidecar for this one call. Marker-key rows on an internal host only, so no public vendor
        // ever receives it; with no usable token nothing is added and the sidecar's stored login serves the call.
        var codexAccount = codexTokens is not null && WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey)
            && OetLearner.Api.Services.AiPipeline.CodexAccessTokenStore.IsCodexAccount(request.ProviderCode)
            ? request.ProviderCode!.Trim().ToLowerInvariant()
            : null;
        var codexTokenSent = false;
        if (codexAccount is not null)
        {
            var codexToken = await codexTokens!.GetActiveTokenAsync(codexAccount, ct);
            if (codexToken is not null)
            {
                client.DefaultRequestHeaders.TryAddWithoutValidation(
                    WritingSubscriptionProviderDefaults.AccessTokenHeaderName, codexToken);
                codexTokenSent = true;
            }
        }

        var model = request.Model;
        var maxTokens = request.MaxTokens ?? 4096;
        if (openCode) maxTokens = Math.Max(maxTokens, OpenCodeMinMaxTokens);
        var effort = string.IsNullOrWhiteSpace(reasoningEffort) ? "high" : reasoningEffort!.ToLowerInvariant();
        // OpenCode models are not in the name-based capability list: the row's own setting decides.
        var sendReasoning = openCode ? !string.IsNullOrWhiteSpace(reasoningEffort) : IsReasoningCapable(model);

        // OpenAI's first-party reasoning models reject a non-default temperature outright
        // ("Unsupported parameter", like max_tokens), so they are omitted for them.
        var openAiReasoning = AiProviderPayloadBuilder.IsOpenAiReasoningModel(model);

// Vendor request limits (owner directive 2026-10-09). Z.AI rejects these outright with a 400,
        // so the values are resolved here rather than at each call site. `capability` was resolved
        // once by CompleteAsync so the streaming decision could be made before this call.
        maxTokens = AiProviderPayloadBuilder.ClampMaxTokens(maxTokens, baseUrl, capability, model);

        // Names the vendor in a streaming failure. OpenCode first because that is the historic
        // wording operators have seen; every other provider gets its own name so a Z.AI outage is
        // not reported as an OpenCode one.
        var providerLabel = openCode ? "OpenCode" : (request.ProviderCode ?? "the AI provider");

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = AiProviderPayloadBuilder.BuildOpenAiMessages(request, stateProtection),
            [AiProviderPayloadBuilder.MaxTokensParameter(model)] = maxTokens,
            ["stream"] = false,
        };
        if (!openAiReasoning && !request.MinimalProviderOptions)
        {
            var temperature = AiProviderPayloadBuilder.ResolveTemperature(request.Temperature, baseUrl);
            if (temperature is not null) payload["temperature"] = temperature;
        }
        if (ubagFacade)
        {
            payload["ubag_nonce"] = Guid.NewGuid().ToString("N");
        }
        var responseFormat = AiProviderPayloadBuilder.BuildOpenAiResponseFormat(request.ResponseFormatJson);
        if (responseFormat is not null && AiProviderPayloadBuilder.ShouldSendResponseFormat(capability, model))
        {
            payload["response_format"] = responseFormat;
        }
        if (sendReasoning)
        {
            payload["reasoning_effort"] = effort;
        }
        var tools = AiProviderPayloadBuilder.BuildOpenAiTools(request.Tools);
        if (ubagFacade && tools.Count > 0)
        {
            UbagToolBridge.Prepare((List<Dictionary<string, object?>>)payload["messages"]!, request);
        }
        if (!ubagFacade && tools.Count > 0)
        {
            payload["tools"] = tools;
            var toolChoice = AiProviderPayloadBuilder.ResolveToolChoice(request.ToolChoice, baseUrl);
            if (toolChoice is not null) payload["tool_choice"] = toolChoice;
        }

        // SAMI UAT finding (2026-10-07): max-effort turns exceed the ~100s non-streamed
        // HttpClient timeout and the gateway's ~120s edge read cap. Streaming keeps the
        // connection alive. An accepted stream is never automatically replayed.
        //
        // Owner directive 2026-10-09: the gate is now the PROBED capability, not the OpenCode
        // host. A long reasoning turn hits the same wall on any vendor, and the buffered fallback
        // is what made the learner chatbot stall and then dump the whole answer at once.
        //
        // SAMI UAT finding (2026-10-08, D-SAMI-003): raising the budget once on a
        // length-truncation is the difference between an answer and a refusal. Nine of
        // twenty Pack 2 turns died as "provider busy" because effort=max reasoning
        // consumed the whole 16_384-token floor and returned finish_reason=length with no
        // answer. Turns that interleaved tool calls stayed under the floor and were fine,
        // which made it look like a capacity problem rather than a budget one.
        var lengthRetryCeilings = OpenCodeLengthRetryCeilings;
        for (var attempt = 0; ; attempt++)
        {
            if (openCode) maxTokens = Math.Max(request.MaxTokens ?? 4096, OpenCodeMinMaxTokens);
            payload[AiProviderPayloadBuilder.MaxTokensParameter(model)] = maxTokens;

            try
            {
                if (!ubagFacade && supportsStreaming && OetLearner.Api.Services.Ai.StreamingChatCompletionsCall.IsStreamingEnabled())
                {
                    var streamed = await OetLearner.Api.Services.Ai.StreamingChatCompletionsCall.CompleteStreamingAsync(
                        client, payload, request, providerLabel, sendStreamOptions: openCode, ct);
                    if (streamed is not null)
                    {
                        return streamed;
                    }
                }

                using var response = await client.PostAsync(
                    "chat/completions",
                    new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
                    ct);

                var body = await response.Content.ReadAsStringAsync(ct);
                string? servedCredential = null;
                if (codexTokenSent && response.IsSuccessStatusCode
                    && response.Headers.TryGetValues(WritingSubscriptionProviderDefaults.CredentialHeaderName, out var servedBy))
                {
                    servedCredential = servedBy.FirstOrDefault();
                    if (servedCredential == WritingSubscriptionProviderDefaults.CredentialStoredLogin)
                    {
                        // The sidecar refused the pasted token and served this call from its stored login. The call is fine;
                        // the dashboard is told so the owner can replace the token.
                        await codexTokens!.NoteFallbackAsync(codexAccount!, ct);
                    }
                    else if (servedCredential == WritingSubscriptionProviderDefaults.CredentialAccessToken)
                    {
                        // Positive evidence for the dashboard (throttled inside the store): the token served a live call.
                        await codexTokens!.NoteServedAsync(codexAccount!, ct);
                    }
                }

                if (!response.IsSuccessStatusCode)
                {
                    var status = (int)response.StatusCode;
                    if (openCode)
                    {
                        // The body is parsed into allow-listed tokens plus a redacted, capped text and never
                        // enters the exception Message; the class (quota/auth/rate/...) drives usage records.
                        var providerError = AiProviderErrorParser.Parse(
                            AiProviderErrorDialect.OpenAi,
                            status,
                            body,
                            response.Headers,
                            apiKey,
                            retainProviderText: true);
                        throw new AiProviderHttpException("OpenCode", status, response.ReasonPhrase, providerError.RetryAfter, providerError);
                    }

                    if (ubagFacade)
                    {
                        // Preserve safe error codes such as wait_timeout; a submitted browser
                        // job may still be running and must never be automatically resubmitted.
                        var providerError = AiProviderErrorParser.Parse(
                            AiProviderErrorDialect.OpenAi, status, body, response.Headers, apiKey,
                            retainProviderText: false);
                        throw new AiProviderHttpException("UBAG", status, response.ReasonPhrase, providerError.RetryAfter, providerError);
                    }

                    // The message stays exactly as before (callers parse it), and the typed error rides as the inner
                    // exception: without it a daily-quota or spend-cap 429 looked like a per-minute rate limit and was
                    // retried (Gemini, every other OpenAI-compatible row).
                    var genericError = AiProviderErrorParser.Parse(
                        AiProviderErrorDialect.OpenAi, status, body, response.Headers, apiKey, retainProviderText: false);
                    throw new InvalidOperationException(
                        AiProviderErrorMessages.HttpFailure(
                            ubagFacade ? "UBAG provider" : "AI provider",
                            status,
                            response.ReasonPhrase,
                            ExtractUbagErrorDetail(body)),
                        new AiProviderHttpException("AI provider", status, response.ReasonPhrase, genericError.RetryAfter, genericError));
                }

                using var doc = JsonDocument.Parse(body);
                return ReadNonStreamedCompletion(doc.RootElement, request, ubagFacade, openCode, servedCredential);
            }
            catch (InvalidOperationException ex) when (openCode
                                                       && attempt < lengthRetryCeilings.Length
                                                       && IsOutputLengthFailure(ex))
            {
                // Bounded ladder: 16,384 -> 32,768 -> 65,536. A truncation past the last
                // ceiling is a genuine runaway generation and surfaces the honest failure
                // instead of looping.
                maxTokens = Math.Min(lengthRetryCeilings[attempt], OpenCodeMaxMaxTokens);
            }
        }
    }

    /// <summary>
    /// Classifies a length-truncation so the caller can raise the output budget once.
    /// Matches only our own truncation messages — never a generic
    /// <see cref="InvalidOperationException"/>, so a real provider fault is not retried.
    /// </summary>
    private static bool IsOutputLengthFailure(InvalidOperationException ex)
    {
        var message = ex.Message;
        return message.Contains("output limit", StringComparison.OrdinalIgnoreCase)
               || message.Contains("output tokens", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Turns a non-streamed chat-completions body into a completion, or throws the same
    /// faults the streaming path throws so both routes behave identically.
    /// </summary>
    private static AiProviderCompletion ReadNonStreamedCompletion(
        JsonElement root, AiProviderRequest request, bool ubagFacade, bool openCode, string? servedCredential = null)
    {
        AiProviderPayloadBuilder.ReadOpenAiChoiceMessage(root, ubagFacade ? "UBAG provider" : "AI provider", out var choice, out var message);
        var text = AiProviderPayloadBuilder.ReadOpenAiMessageContent(message);
        // Tool calls are read BEFORE the empty-text check: a normal tool-calling reply has
        // content:null, and only "no text AND no tool calls" is an empty completion.
        var toolCalls = AiProviderPayloadBuilder.ReadOpenAiToolCalls(message);
        if (openCode && choice.TryGetProperty("finish_reason", out var finishLimit) && finishLimit.GetString() == "length")
        {
            throw new InvalidOperationException("OpenCode reached its output limit. No automatic replay was attempted.");
        }
        if (string.IsNullOrWhiteSpace(text) && toolCalls is null)
        {
            var emptyFinish = choice.TryGetProperty("finish_reason", out var emptyFinishEl) && emptyFinishEl.ValueKind == JsonValueKind.String
                ? emptyFinishEl.GetString()
                : null;
            throw new InvalidOperationException(ubagFacade
                ? $"UBAG provider call failed: the browser job finished but returned no text (finish_reason={emptyFinish ?? "stop"}). Retry the request."
                : $"AI provider call failed: the provider returned no text and no tool calls (finish_reason={emptyFinish ?? "stop"}).");
        }
        var servedModel = root.TryGetProperty("model", out var servedEl) && servedEl.ValueKind == JsonValueKind.String
            ? servedEl.GetString()
            : null;
        if (ubagFacade && request.Tools is { Count: > 0 })
        {
            (text, toolCalls) = UbagToolBridge.Parse(text, request);
        }
        else if (toolCalls is null)
        {
            toolCalls = AiProviderPayloadBuilder.CoerceToolCallsFromJsonText(
                text, request.Tools, request.ToolChoice);
        }
        var usage = root.TryGetProperty("usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Object
            ? AiProviderUsageReader.ReadChatCompletions(usageEl)
            : null;

        var finishReason = choice.TryGetProperty("finish_reason", out var finish) ? finish.GetString() : null;
        var providerJobId = ubagFacade && root.TryGetProperty("ubag_job_id", out var jobEl) && jobEl.ValueKind == JsonValueKind.String
            ? jobEl.GetString()
            : null;
        return new AiProviderCompletion
        {
            Text = text, Usage = usage, ToolCalls = toolCalls, FinishReason = toolCalls is { Count: > 0 } ? "tool_calls" : finishReason, ServedModel = servedModel,
            ReasoningObserved = openCode && AiProviderCompletion.HasReasoningTokens(usageEl, "completion_tokens_details"),
            ServedCredential = servedCredential, ProviderJobId = providerJobId,
            ReasoningContent = openCode && message.TryGetProperty("reasoning_content", out var reasoning)
                && reasoning.ValueKind == JsonValueKind.String ? reasoning.GetString() : null,
        };
    }

    /// <summary>Pulls the facade's machine-readable error detail out of a
    /// non-2xx OpenAI-facade body (<c>error.message</c>, else <c>error.code</c>,
    /// else the raw body truncated). Lets learners/admins see WHY the browser
    /// job failed (login drift, wait timeout, cancelled) instead of a bare
    /// "HTTP 503" with the reason phrase.</summary>
    public static string? ExtractUbagErrorDetail(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("error", out var error)
                && error.ValueKind == JsonValueKind.Object)
            {
                if (error.TryGetProperty("message", out var message)
                    && message.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(message.GetString()))
                {
                    var text = message.GetString()!.Trim();
                    return text.Length <= 512 ? text : text[..512];
                }
                if (error.TryGetProperty("code", out var code)
                    && code.ValueKind == JsonValueKind.String
                    && !string.IsNullOrWhiteSpace(code.GetString()))
                {
                    return $"UBAG error code: {code.GetString()!.Trim()}";
                }
            }
        }
        catch (JsonException)
        {
        }
        var trimmed = body.Trim();
        return trimmed.Length <= 512 ? trimmed : trimmed[..512];
    }

    private static bool IsReasoningCapable(string model)
    {
        if (string.IsNullOrWhiteSpace(model)) return false;
        var m = model.ToLowerInvariant();
        if (m.Contains("claude-opus") || m.Contains("claude-4") || m.Contains("claude-5")) return true;
        if (m.Contains("opus-4")) return true;
        if (m.Contains("openai-o1") || m.Contains("openai-o3") || m.Contains("openai-o4")) return true;
        if (m.StartsWith("o1") || m.StartsWith("o3") || m.StartsWith("o4")) return true;
        if (m.Contains("gpt-5")) return true;
        // GPT-6 family (owner directive 2026-10-09: the grading fallback runs gpt-6.1-sol at HIGH —
        // without this branch reasoning_effort was never sent and the API applied its own default).
        if (m.Contains("gpt-6")) return true;
        if (m.Contains("thinking")) return true;
        // Z.AI GLM (owner directive 2026-10-09). Without this branch no glm-* model matched, so
        // `reasoning_effort` was never sent and Z.AI applied its own DEFAULT of "max" on every turn —
        // the most expensive setting, unmetered by us, on the surface with the most traffic. GLM-4.5
        // and later all support reasoning_effort; the value ladder differs from OpenAI's, which is
        // why the offered set is per-model and driven by the capability probe.
        if (ZaiProviderDefaults.IsZaiModel(m)) return true;
        return false;
    }

    /// <summary>POSTs one audio attachment to the UBAG facade's
    /// <c>audio/transcriptions</c> endpoint (multipart <c>file</c> + model +
    /// language) and returns the transcript as the completion text. The
    /// facade answers <c>{text, ubag_job_id}</c>; verbose_json segment detail
    /// is unavailable by design, so downstream confidence falls back to the
    /// callers' existing defaults.</summary>
    private async Task<AiProviderCompletion> CallUbagTranscriptionAsync(
        string baseUrl, string apiKey, AiProviderRequest request, CancellationToken ct)
    {
        var audio = request.AudioAttachments!
            .FirstOrDefault(attachment => attachment.Data is { Length: > 0 })
            ?? throw new InvalidOperationException("UBAG transcription requires a non-empty audio attachment.");

        var client = httpClientFactory.CreateClient("AiRegistryClient");
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using var form = new MultipartFormDataContent();
        var audioContent = new ByteArrayContent(audio.Data);
        audioContent.Headers.ContentType =
            new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(audio.MimeType) ? "audio/webm" : audio.MimeType);
        form.Add(audioContent, "file", FileNameForAudioMimeType(audio.MimeType));
        form.Add(new StringContent(string.IsNullOrWhiteSpace(request.Model) ? "whisper-1" : request.Model), "model");
        if (!string.IsNullOrWhiteSpace(request.UserPrompt))
        {
            form.Add(new StringContent(request.UserPrompt), "prompt");
        }

        using var response = await client.PostAsync("audio/transcriptions", form, ct);
        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(AiProviderErrorMessages.HttpFailure("UBAG transcription", (int)response.StatusCode, response.ReasonPhrase));

        var text = body.Trim();
        if (text.StartsWith('{'))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("text", out var textElement))
            {
                text = textElement.GetString()?.Trim() ?? string.Empty;
            }
        }

        return new AiProviderCompletion { Text = text };
    }

    private static string FileNameForAudioMimeType(string? mimeType)
        => mimeType?.ToLowerInvariant() switch
        {
            "audio/mpeg" => "recording.mp3",
            "audio/mp4" => "recording.m4a",
            "video/mp4" => "recording.mp4",
            "audio/ogg" => "recording.ogg",
            "audio/wav" or "audio/x-wav" => "recording.wav",
            "audio/webm" => "recording.webm",
            _ => "recording.bin",
        };
}

/// <summary>
/// Anthropic Messages API adapter. Separate from the OpenAI-compatible
/// path because Anthropic uses <c>x-api-key</c> header, a different
/// request body shape, and a different response structure.
/// </summary>
public sealed class AnthropicProvider(
    IHttpClientFactory httpClientFactory,
    IAiProviderRegistry registry,
    OetLearner.Api.Services.Ai.AiPlatformConcurrencyGate? platformGate = null,
    IDataProtectionProvider? stateProtection = null,
    ILogger<AnthropicProvider>? logger = null) : IAiModelProvider
{
    public string Name => "anthropic";

    public const string DefaultBaseUrl = "https://api.anthropic.com";
    public const string ApiKeyHeaderName = "x-api-key";
    public const string VersionHeaderName = "anthropic-version";
    public const string ApiVersion = "2023-06-01";

    /// <summary>
    /// Normalizes an Anthropic base URL so callers can register it either as
    /// the bare host (<c>https://api.anthropic.com</c>) or with the version
    /// segment (<c>https://api.anthropic.com/v1</c>). Strips a trailing
    /// <c>/v1</c> and any trailing slash; the caller then appends
    /// <c>v1/messages</c>. Shared with the connection tester so the probe
    /// predicts runtime behavior exactly.
    /// </summary>
    public static string NormalizeBaseUrl(string? baseUrl)
    {
        var trimmed = (baseUrl ?? string.Empty).Trim().TrimEnd('/');
        if (trimmed.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[..^3].TrimEnd('/');
        return trimmed;
    }

    /// <summary>
    /// Claude 5-family models (and Opus 4.8+) reject the `temperature`
    /// parameter with HTTP 400 "`temperature` is deprecated for this model."
    /// Known-affected ids are skipped up front; unknown future models are
    /// covered by the strip-and-retry in <see cref="CompleteAsync"/>.
    /// </summary>
    internal static bool ModelRejectsTemperature(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return false;
        var m = model.Trim().ToLowerInvariant();
        return m.StartsWith("claude-sonnet-5", StringComparison.Ordinal)
            || m.StartsWith("claude-fable-5", StringComparison.Ordinal)
            || m.StartsWith("claude-haiku-5", StringComparison.Ordinal)
            || m.StartsWith("claude-opus-4-8", StringComparison.Ordinal)
            || m.StartsWith("claude-opus-5", StringComparison.Ordinal);
    }

    /// <summary>
    /// Maps <see cref="AiProviderRequest.ToolChoice"/> onto Anthropic's
    /// <c>tool_choice</c> object. Empty/<c>auto</c> stays auto; <c>none</c>
    /// and <c>any</c> are honoured; any other value is a forced named tool.
    /// </summary>
    public static Dictionary<string, object?> ResolveAnthropicToolChoice(string? toolChoice)
    {
        var choice = (toolChoice ?? string.Empty).Trim();
        if (choice.Length == 0 || string.Equals(choice, "auto", StringComparison.OrdinalIgnoreCase))
            return new Dictionary<string, object?> { ["type"] = "auto" };
        if (string.Equals(choice, "none", StringComparison.OrdinalIgnoreCase))
            return new Dictionary<string, object?> { ["type"] = "none" };
        if (string.Equals(choice, "any", StringComparison.OrdinalIgnoreCase))
            return new Dictionary<string, object?> { ["type"] = "any" };
        return new Dictionary<string, object?> { ["type"] = "tool", ["name"] = choice };
    }

    /// <summary>
    /// A cache marker. With <paramref name="longTtlMarkers"/> it asks for the 1-hour lifetime (<c>ttl: "1h"</c>) and registers
    /// itself there, so a refusal of the 1-hour setting can be undone on every marker of the request. Without it the marker
    /// is today's 5-minute one. Anthropic requires longer lifetimes to precede shorter ones, so a request uses one or the other.
    /// </summary>
    private static Dictionary<string, object?> EphemeralCacheControl(List<Dictionary<string, object?>>? longTtlMarkers = null)
    {
        var marker = new Dictionary<string, object?> { ["type"] = "ephemeral" };
        if (longTtlMarkers is null) return marker;
        marker["ttl"] = "1h";
        longTtlMarkers.Add(marker);
        return marker;
    }

    /// <summary>Whether the call's feature is on the admin list that asks for the 1-hour prompt-cache lifetime (default: none).</summary>
    private static bool UsesLongCacheTtl(AiProviderRequest request)
    {
        var code = request.FeatureCode?.Trim();
        return !string.IsNullOrEmpty(code)
               && Tunables.AiPromptCacheLongTtlFeatures.Value.Contains(code, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Whether the call's feature is on the admin list that splits the first user message at its shared start (default: none).</summary>
    private static bool UsesUserPrefixBreakpoint(AiProviderRequest request)
    {
        var code = request.FeatureCode?.Trim();
        return !string.IsNullOrEmpty(code)
               && Tunables.AiPromptCacheUserPrefixFeatures.Value.Contains(code, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Splits the first message, when it is a plain user string, into two text blocks at <paramref name="prefixChars"/> and puts
    /// a cache marker on the first. The two blocks add up to the original text exactly, so the model reads the same words. A cut
    /// that is not strictly inside the text, would split a surrogate pair, or would leave a block empty or blank (Anthropic
    /// refuses those) changes nothing.
    /// </summary>
    private static void MarkUserPrefix(List<Dictionary<string, object?>> messages, int prefixChars, List<Dictionary<string, object?>>? longTtlMarkers)
    {
        if (messages.Count == 0
            || !messages[0].TryGetValue("role", out var role) || role is not "user"
            || !messages[0].TryGetValue("content", out var content) || content is not string text) return;
        if (prefixChars <= 0 || prefixChars >= text.Length || char.IsHighSurrogate(text[prefixChars - 1])) return;
        var head = text.Substring(0, prefixChars);
        var tail = text.Substring(prefixChars);
        if (string.IsNullOrWhiteSpace(head) || string.IsNullOrWhiteSpace(tail)) return;
        messages[0]["content"] = new List<object>
        {
            new Dictionary<string, object?> { ["type"] = "text", ["text"] = head, ["cache_control"] = EphemeralCacheControl(longTtlMarkers) },
            new Dictionary<string, object?> { ["type"] = "text", ["text"] = tail },
        };
    }

    /// <summary>
    /// Whether this call may carry prompt-cache markers at all (admin tunables, Admin &gt; Settings &gt; AI prompt cache).
    /// Never for the re-hosted OpenCode path (<see cref="AiProviderRequest.MinimalProviderOptions"/>), and not for a feature
    /// whose instructions differ on every call, where a marker only costs the write premium. A direct call with no feature
    /// code keeps the marker. It only shapes the request bytes; it never changes routing or whether a call is made.
    /// </summary>
    private static bool PromptCacheMarkersAllowed(AiProviderRequest request)
    {
        if (request.MinimalProviderOptions || request.DisablePromptCache || !Tunables.AiPromptCacheEnabled.Value) return false;
        var code = request.FeatureCode?.Trim();
        if (string.IsNullOrEmpty(code)) return true;
        // With the role-play details moved into the user message (conversation.prompt_context_placement = user) the three
        // role-play prompts are stable per profession and task, so the exclusion list stops applying to them.
        if (Tunables.ConversationContextInUserMessage && IsConversationFeature(code)) return true;
        return !Tunables.AiPromptCacheExcludedFeatures.Value.Contains(code, StringComparer.OrdinalIgnoreCase);
    }

    private static bool IsConversationFeature(string code)
        => string.Equals(code, AiFeatureCodes.ConversationReply, StringComparison.OrdinalIgnoreCase)
           || string.Equals(code, AiFeatureCodes.ConversationOpening, StringComparison.OrdinalIgnoreCase)
           || string.Equals(code, AiFeatureCodes.ConversationEvaluation, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Rolling breakpoint: marks the last text or tool_result block of the newest message before the final user turn, so a
    /// tool loop reads its earlier steps from the cache. Walks back to an earlier message when the nearest one has no valid
    /// block (a tool_use-only assistant turn). Empty text, tool_use and thinking blocks are never marked, and native
    /// continuation content (a raw JSON array carrying thinking blocks) is left untouched.
    /// </summary>
    private static void MarkStableHistory(List<Dictionary<string, object?>> messages, List<Dictionary<string, object?>>? longTtlMarkers)
    {
        var finalUser = messages.FindLastIndex(m => m.TryGetValue("role", out var role) && role is "user");
        for (var i = finalUser - 1; i >= 0; i--)
        {
            if (TryMarkLastCacheableBlock(messages[i], longTtlMarkers)) return;
        }
    }

    private static bool TryMarkLastCacheableBlock(Dictionary<string, object?> message, List<Dictionary<string, object?>>? longTtlMarkers)
    {
        if (!message.TryGetValue("content", out var content)) return false;
        if (content is string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            // A string is shorthand for one text block; a marker needs the block form.
            message["content"] = new List<object>
            {
                new Dictionary<string, object?> { ["type"] = "text", ["text"] = text, ["cache_control"] = EphemeralCacheControl(longTtlMarkers) },
            };
            return true;
        }

        if (content is not List<object> blocks) return false;
        for (var i = blocks.Count - 1; i >= 0; i--)
        {
            if (blocks[i] is not Dictionary<string, object?> block || !block.TryGetValue("type", out var type)) continue;
            var cacheable = type switch
            {
                "text" => block.TryGetValue("text", out var blockText) && blockText is string t && !string.IsNullOrWhiteSpace(t),
                "tool_result" => !block.TryGetValue("content", out var result) || result is not string r || !string.IsNullOrWhiteSpace(r),
                _ => false,
            };
            if (!cacheable) continue;
            block["cache_control"] = EphemeralCacheControl(longTtlMarkers);
            return true;
        }

        return false;
    }

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header is null) return null;
        if (header.Delta is { } delta && delta > TimeSpan.Zero) return delta;
        if (header.Date is { } date)
        {
            var wait = date - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero) return wait;
        }
        return null;
    }

    /// <summary>
    /// True only for first-party Anthropic hosts, whose error text is vendor text we may log. Any
    /// other host (the subscription sidecar, a proxy, an unknown gateway) can echo request
    /// fragments or CLI output, so only the head of its message is kept.
    /// </summary>
    internal static bool RetainsVendorText(string? baseUrl)
        => Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)
           && (uri.Host.Equals("anthropic.com", StringComparison.OrdinalIgnoreCase)
               || uri.Host.EndsWith(".anthropic.com", StringComparison.OrdinalIgnoreCase));

    public async Task<AiProviderCompletion> CompleteAsync(AiProviderRequest request, CancellationToken ct)
    {
        var held = false;

        try
        {
        var baseUrl = request.BaseUrlOverride;
        var apiKey = request.ApiKeyOverride;
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(apiKey))
        {
            var providerCode = string.IsNullOrWhiteSpace(request.ProviderCode) ? "anthropic" : request.ProviderCode.Trim().ToLowerInvariant();
            var registered = await registry.FindByCodeAsync(providerCode, ct);
            if (registered is null)
                throw new InvalidOperationException($"Anthropic provider {providerCode} is not registered.");
            baseUrl ??= registered.BaseUrl;
            apiKey ??= await registry.GetPlatformKeyAsync(providerCode, ct)
                ?? throw new InvalidOperationException($"Platform API key missing for Anthropic provider {providerCode}.");
        }

        var unsafeBaseUrlReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl);
        if (unsafeBaseUrlReason is not null)
            throw new InvalidOperationException(unsafeBaseUrlReason);

        // The keyless subscription sidecar serialises every request on its own CLI lane; a permit
        // here would only be held while the call queues behind other grades and would starve every
        // other platform-key call in this process. The lane, not this gate, is its limiter.
        if (platformGate is not null
            && string.IsNullOrWhiteSpace(request.ApiKeyOverride)
            && !WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey))
        {
            await platformGate.WaitAsync(ct);
            held = true;
        }

        var client = httpClientFactory.CreateClient("AiRegistryClient");
        // Normalize so a bare-host BaseUrl (no /v1) still resolves correctly;
        // we always POST the version-qualified "v1/messages" path below.
        client.BaseAddress = new Uri(NormalizeBaseUrl(baseUrl) + "/");
        client.DefaultRequestHeaders.Remove(ApiKeyHeaderName);
        client.DefaultRequestHeaders.Add(ApiKeyHeaderName, apiKey);
        client.DefaultRequestHeaders.Remove(VersionHeaderName);
        client.DefaultRequestHeaders.Add(VersionHeaderName, ApiVersion);
        client.DefaultRequestHeaders.Remove("anthropic-beta");
        if (!request.MinimalProviderOptions && !request.DisablePromptCache && Tunables.AiPromptCacheLegacyBetaHeader.Value)
            client.DefaultRequestHeaders.Add("anthropic-beta", "prompt-caching-2024-07-31");
        // Package 32 / OET Mastery priority lane (owner directive 13 Oct 2026): ask the keyless subscription sidecar
        // (marker key only) to start this job ahead of standard jobs. The Anthropic API and every other host never get it.
        if (request.LanePriority && WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                WritingSubscriptionProviderDefaults.LaneHeaderName,
                WritingSubscriptionProviderDefaults.LanePriorityValue);
        }
        if (request.CallBudget is { } budget && WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey))
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "x-oet-timeout-ms", ((long)budget.TotalMilliseconds).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        // OpenCode Go re-hosts Anthropic-protocol models behind its own gateway, which expects the same
        // identity headers as its chat path (a User-Agent and the pseudonymised x-opencode-session) and
        // accepts the key as a bearer token too. Without them the live check's raw calls passed while the
        // adapter's identical body was refused as an invalid request.
        if (OpenCodeProviderDefaults.IsOpenCodeBaseUrl(baseUrl))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            OpenCodeGatewayHeaders.Apply(client.DefaultRequestHeaders, request.SessionKey);
        }

        // Claude 5-family models reject `temperature` with an HTTP 400
        // ("`temperature` is deprecated for this model."). Omit it for them and
        // keep sending it to older models that still honour it. Extended
        // thinking additionally requires temperature to stay at the API
        // default (1) for every model, so omit it whenever thinking is on.
        var supportsTemperature = !ModelRejectsTemperature(request.Model) && !request.EnableExtendedThinking
                                  && !request.MinimalProviderOptions;
        var messages = AiProviderPayloadBuilder.BuildAnthropicMessages(request, stateProtection);
        var payload = new Dictionary<string, object?>
        {
            ["model"] = request.Model,
            ["messages"] = messages,
            ["max_tokens"] = request.MaxTokens ?? 1024,
        };
        // Cache markers: system 1 + tools 1 + history 1 + shared user start 1 = at most 4 breakpoints, Anthropic's limit.
        var markCache = PromptCacheMarkersAllowed(request);
        // Optional 1-hour lifetime (admin list ai.prompt_cache.long_ttl_features, default none): EVERY marker of a listed feature
        // carries it, so Anthropic's "longer lifetimes first" rule always holds. The keyless subscription sidecar ignores cache
        // markers, so it keeps today's bytes.
        var longTtlMarkers = markCache && UsesLongCacheTtl(request) && !WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey)
            ? new List<Dictionary<string, object?>>()
            : null;
        if (supportsTemperature)
        {
            payload["temperature"] = request.Temperature;
        }
        if (request.EnableExtendedThinking)
        {
            // Claude 5-family models use adaptive thinking, not the older
            // manual token-budget scheme (confirmed live against the
            // Anthropic API: `{"type":"enabled","budget_tokens":N}` is
            // rejected with "not supported for this model" on
            // claude-sonnet-5 — it wants `{"type":"adaptive"}` plus a
            // top-level `output_config.effort`). Extended thinking also
            // requires temperature left at the API default (1) — already
            // satisfied above since supportsTemperature is false whenever
            // EnableExtendedThinking is set.
            payload["thinking"] = new Dictionary<string, object?> { ["type"] = "adaptive" };
            var effort = string.IsNullOrWhiteSpace(request.ThinkingEffort)
                ? "high"
                : request.ThinkingEffort!.Trim().ToLowerInvariant();
            payload["output_config"] = new Dictionary<string, object?> { ["effort"] = effort };
        }
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt) && request.MinimalProviderOptions)
        {
            payload["system"] = request.SystemPrompt;
        }
        else if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            var systemBlock = new Dictionary<string, object?> { ["type"] = "text", ["text"] = request.SystemPrompt };
            if (markCache) systemBlock["cache_control"] = EphemeralCacheControl(longTtlMarkers);
            payload["system"] = new object[] { systemBlock };
        }
        if (request.ChatSession)
        {
            // Read only by the Claude subscription sidecar (see writing-ai-sidecars/claude/server.mjs).
            payload["metadata"] = new Dictionary<string, object?> { ["user_id"] = "oet-assistant-chat" };
        }
        var anthropicTools = AiProviderPayloadBuilder.BuildAnthropicTools(request.Tools);
        if (anthropicTools.Count > 0)
        {
            if (markCache && Tunables.AiPromptCacheToolsBreakpoint.Value)
                anthropicTools[^1]["cache_control"] = EphemeralCacheControl(longTtlMarkers);
            payload["tools"] = anthropicTools;
            payload["tool_choice"] = ResolveAnthropicToolChoice(request.ToolChoice);
        }
        // Grading calls only (admin list ai.prompt_cache.user_prefix_features, default none): the part of the first user message
        // that is identical for every candidate on a task gets its own marker. Never on the keyless subscription sidecar, whose
        // server joins content blocks with a blank line and so would change what the model reads. System 1 + tools 1 + this 1
        // + history 1 = at most 4 breakpoints. Set before the history marker so that one cannot turn the string into blocks first.
        if (markCache && request.UserCachePrefixChars is { } userPrefixChars
            && !request.ChatSession
            && !WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey)
            && UsesUserPrefixBreakpoint(request))
            MarkUserPrefix(messages, userPrefixChars, longTtlMarkers);
        if (markCache && Tunables.AiPromptCacheHistoryBreakpoint.Value)
            MarkStableHistory(messages, longTtlMarkers);

        // Live deltas only for the OpenCode gateway's re-hosted models (MinimalProviderOptions) and for
        // an interactive assistant chat on the Claude subscription sidecar (ChatSession), when the
        // caller wired a delta callback. Writing/Speaking grading sets neither, so it keeps the
        // buffered call. A sidecar that does not stream answers JSON, which is read as before.
        var streamLive = request.OnTextDelta is not null && (request.MinimalProviderOptions || request.ChatSession);
        if (streamLive) payload["stream"] = true;

        // AI Command Centre batch transport (owner audit round 2, 2 Dec 2026): the SAME payload as a one-request Message Batch, on a
        // first-party Anthropic host with a real key only. Never the subscription sidecar, the OpenCode gateway or a live stream.
        if (request.Batch is { } batch
            && !streamLive
            && !WritingSubscriptionProviderDefaults.IsMarkerKey(apiKey)
            && !OpenCodeProviderDefaults.IsOpenCodeBaseUrl(baseUrl)
            && RetainsVendorText(baseUrl))
        {
            // A batch answer can take hours: the platform permit is released first so no other call waits behind this one.
            if (held)
            {
                platformGate!.Release();
                held = false;
            }

            return await CompleteViaBatchAsync(client, payload, batch, request, apiKey, baseUrl, ct);
        }

        async Task<(HttpResponseMessage Response, string Body)> SendAsync()
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "v1/messages")
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            };
            // ResponseHeadersRead keeps a 2xx-with-unreadable-body separable from
            // a send failure: HttpClient.PostAsync buffers the body first.
            var res = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            string resBody;
            try
            {
                resBody = streamLive && res.IsSuccessStatusCode
                          && string.Equals(res.Content.Headers.ContentType?.MediaType, "text/event-stream", StringComparison.OrdinalIgnoreCase)
                    ? await AnthropicStreamAssembler.AssembleAsync(res, request.OnTextDelta!, ct)
                    : await res.Content.ReadAsStringAsync(ct);
            }
            catch (Exception ex)
            {
                var status = (int)res.StatusCode;
                res.Dispose();
                if (status is >= 200 and < 300)
                    throw new AiProviderBodyReadException("Anthropic", ex);
                throw;
            }

            return (res, resBody);
        }

        var (response, body) = await SendAsync();

        // Self-healing for future models: if Anthropic rejects `temperature` as
        // deprecated, strip it and retry once instead of failing the learner turn.
        if (!response.IsSuccessStatusCode
            && payload.ContainsKey("temperature")
            && body.Contains("temperature", StringComparison.OrdinalIgnoreCase)
            && body.Contains("deprecated", StringComparison.OrdinalIgnoreCase))
        {
            response.Dispose();
            payload.Remove("temperature");
            (response, body) = await SendAsync();
        }

        // Self-healing for the optional 1-hour cache lifetime: a host that refuses it (HTTP 400 naming cache_control or ttl,
        // which also covers a missing beta header for it) gets the same request once with the 5-minute marker, so a listed
        // feature falls back to today's behaviour instead of failing. Only the vendor text is read here, never logged.
        if (!response.IsSuccessStatusCode
            && longTtlMarkers is { Count: > 0 }
            && (int)response.StatusCode == 400
            && (body.Contains("cache_control", StringComparison.OrdinalIgnoreCase)
                || body.Contains("ttl", StringComparison.OrdinalIgnoreCase)))
        {
            logger?.LogWarning(
                "Anthropic refused the 1-hour prompt-cache lifetime for {FeatureCode}; the call is repeated once with the 5-minute marker.",
                request.FeatureCode);
            foreach (var marker in longTtlMarkers) marker.Remove("ttl");
            longTtlMarkers.Clear();
            response.Dispose();
            (response, body) = await SendAsync();
        }

        using var _response = response;
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            // The body is parsed into allow-listed tokens plus a redacted, capped text and never
            // enters the exception Message (post-mortem INC-2026-CLAUDE-01).
            throw new AiProviderHttpException(
                "Anthropic",
                status,
                response.ReasonPhrase,
                ReadRetryAfter(response),
                AiProviderErrorParser.Parse(
                    AiProviderErrorDialect.Anthropic,
                    status,
                    body,
                    response.Headers,
                    apiKey,
                    retainProviderText: RetainsVendorText(baseUrl)));
        }

        // The Claude Max sidecar names the effort it fell back to when the requested effort answered
        // nothing (owner directive 2026-10-21). Absent header = the call ran at the effort it asked for.
        string? effortFallback = null;
        if (response.Headers.TryGetValues(WritingSubscriptionProviderDefaults.EffortFallbackHeaderName, out var fallbackHeader))
        {
            effortFallback = fallbackHeader.FirstOrDefault();
        }

        using var doc = JsonDocument.Parse(body);
        return ReadCompletion(doc.RootElement, request, effortFallback, batched: false);
        }
        finally
        {
            if (held)
                platformGate!.Release();
        }
    }

    /// <summary>Reads one Messages API response: a direct call's body, or the <c>message</c> of a succeeded batch result.</summary>
    private AiProviderCompletion ReadCompletion(JsonElement root, AiProviderRequest request, string? effortFallback, bool batched)
    {
        var contentParts = root.GetProperty("content");
        var sb = new StringBuilder();
        foreach (var part in contentParts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var t))
                sb.Append(t.GetString());
        }
        var toolCalls = AiProviderPayloadBuilder.ReadAnthropicToolCalls(contentParts);

        AiUsage? usage = null;
        if (root.TryGetProperty("usage", out var usageEl))
        {
            var cacheWrite = usageEl.TryGetProperty("cache_creation_input_tokens", out var cwt) ? cwt.GetInt32() : 0;
            // cache_creation splits the written tokens by lifetime; the 1-hour part is priced at the 1-hour write price.
            var cacheWrite1h = 0;
            if (usageEl.TryGetProperty("cache_creation", out var created) && created.ValueKind == JsonValueKind.Object
                && created.TryGetProperty("ephemeral_1h_input_tokens", out var oneHour) && oneHour.ValueKind == JsonValueKind.Number)
                oneHour.TryGetInt32(out cacheWrite1h);
            usage = new AiUsage
            {
                PromptTokens = usageEl.TryGetProperty("input_tokens", out var it) ? it.GetInt32() : 0,
                CompletionTokens = usageEl.TryGetProperty("output_tokens", out var ot) ? ot.GetInt32() : 0,
                CacheWriteTokens = cacheWrite,
                CacheReadTokens = usageEl.TryGetProperty("cache_read_input_tokens", out var crt) ? crt.GetInt32() : 0,
                CacheWrite1hTokens = Math.Min(Math.Max(cacheWrite1h, 0), cacheWrite),
            };
        }

        var finishReason = root.TryGetProperty("stop_reason", out var stopReason) ? stopReason.GetString() : null;
        return new AiProviderCompletion
        {
            Text = sb.ToString(), Usage = usage, ToolCalls = toolCalls, FinishReason = finishReason,
            ServedModel = root.TryGetProperty("model", out var served) ? served.GetString() : request.Model,
            ServedEffortFallback = effortFallback,
            ProviderState = stateProtection is not null && !string.IsNullOrWhiteSpace(request.SessionKey)
                ? AnthropicProviderState.Protect(stateProtection, request.SessionKey, contentParts.GetRawText()) : null,
            Batched = batched,
        };
    }

    /// <summary>
    /// AI Command Centre batch transport (owner audit round 2, 2 Dec 2026). Sends <paramref name="payload"/> unchanged as a one-request
    /// Anthropic Message Batch, saves the batch id through <paramref name="batch"/> BEFORE any wait, then polls until the batch ends, the
    /// owner stops waiting, or the maximum wait passes (the batch is then cancelled). A retry finds the saved id and polls the same batch:
    /// it never submits twice. Of a failed result only its allow-listed error type is kept, never the provider's text.
    /// </summary>
    private async Task<AiProviderCompletion> CompleteViaBatchAsync(
        HttpClient client, Dictionary<string, object?> payload, IAiBatchTransport batch, AiProviderRequest request, string? apiKey, string? baseUrl,
        CancellationToken ct)
    {
        var handle = await batch.LoadAsync(ct);
        if (handle is null)
        {
            var create = new Dictionary<string, object?>
            {
                ["requests"] = new object[]
                {
                    new Dictionary<string, object?> { ["custom_id"] = batch.CustomId, ["params"] = payload },
                },
            };
            using var createRequest = new HttpRequestMessage(HttpMethod.Post, "v1/messages/batches")
            {
                Content = new StringContent(JsonSerializer.Serialize(create), Encoding.UTF8, "application/json"),
            };
            using var created = await client.SendAsync(createRequest, ct);
            var createdBody = await created.Content.ReadAsStringAsync(ct);
            if (!created.IsSuccessStatusCode) throw BatchHttpError(created, createdBody, apiKey, baseUrl);
            string? batchId;
            using (var createdDoc = JsonDocument.Parse(createdBody))
            {
                batchId = createdDoc.RootElement.TryGetProperty("id", out var idElement) && idElement.ValueKind == JsonValueKind.String
                    ? idElement.GetString()
                    : null;
            }
            if (string.IsNullOrWhiteSpace(batchId))
                throw new InvalidOperationException("Anthropic accepted the batch but returned no batch id.");

            handle = new AiBatchHandle(batchId, DateTimeOffset.UtcNow);
            try
            {
                await batch.SaveAsync(handle, CancellationToken.None);
            }
            catch
            {
                // A batch whose id cannot be saved could be paid for twice: cancel it instead of waiting on a batch nobody can find again.
                await TryCancelBatchAsync(client, batchId);
                throw;
            }
            logger?.LogInformation("Anthropic Message Batch {BatchId} submitted for {FeatureCode}.", batchId, request.FeatureCode);
        }

        var path = "v1/messages/batches/" + Uri.EscapeDataString(handle.BatchId);
        while (true)
        {
            string? state;
            using (var poll = await client.GetAsync(path, ct))
            {
                var pollBody = await poll.Content.ReadAsStringAsync(ct);
                if ((int)poll.StatusCode == 404)
                {
                    await batch.FinishAsync("failed", CancellationToken.None);
                    throw new InvalidOperationException("The saved Anthropic batch no longer exists; the next attempt sends the call again.");
                }
                if (!poll.IsSuccessStatusCode) throw BatchHttpError(poll, pollBody, apiKey, baseUrl);
                using var pollDoc = JsonDocument.Parse(pollBody);
                state = pollDoc.RootElement.TryGetProperty("processing_status", out var processing) && processing.ValueKind == JsonValueKind.String
                    ? processing.GetString()
                    : null;
            }

            if (string.Equals(state, "ended", StringComparison.Ordinal)) break;

            if (DateTimeOffset.UtcNow - handle.SubmittedAt >= batch.MaxWait)
            {
                await TryCancelBatchAsync(client, handle.BatchId);
                await batch.FinishAsync("expired", CancellationToken.None);
                throw new TimeoutException(
                    "The batch did not finish within " + Math.Round(batch.MaxWait.TotalHours, 1).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " hours and was cancelled.");
            }

            if (!await batch.KeepWaitingAsync(ct))
            {
                await TryCancelBatchAsync(client, handle.BatchId);
                await batch.FinishAsync("cancelled", CancellationToken.None);
                throw new OperationCanceledException("The batch was cancelled because its job or review was stopped.");
            }

            await Task.Delay(batch.PollInterval, ct);
        }

        using var results = await client.GetAsync(path + "/results", ct);
        var resultsBody = await results.Content.ReadAsStringAsync(ct);
        if (!results.IsSuccessStatusCode) throw BatchHttpError(results, resultsBody, apiKey, baseUrl);
        foreach (var line in resultsBody.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            using var row = JsonDocument.Parse(line);
            if (!row.RootElement.TryGetProperty("custom_id", out var customId)
                || !string.Equals(customId.GetString(), batch.CustomId, StringComparison.Ordinal)) continue;
            if (!row.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Object) break;

            var type = result.TryGetProperty("type", out var typeElement) && typeElement.ValueKind == JsonValueKind.String ? typeElement.GetString() : null;
            if (type == "succeeded" && result.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.Object)
            {
                var completion = ReadCompletion(message, request, effortFallback: null, batched: true);
                await batch.FinishAsync("ended", CancellationToken.None);
                return completion;
            }

            var outcome = type is "errored" or "canceled" or "expired" ? type : "failed";
            await batch.FinishAsync(outcome, CancellationToken.None);
            throw new InvalidOperationException("The Anthropic batch request " + outcome + " (" + BatchErrorType(result) + ").");
        }

        await batch.FinishAsync("failed", CancellationToken.None);
        throw new InvalidOperationException("The Anthropic batch ended without a result for this call.");
    }

    private static AiProviderHttpException BatchHttpError(HttpResponseMessage response, string body, string? apiKey, string? baseUrl)
    {
        var status = (int)response.StatusCode;
        return new AiProviderHttpException(
            "Anthropic",
            status,
            response.ReasonPhrase,
            ReadRetryAfter(response),
            AiProviderErrorParser.Parse(AiProviderErrorDialect.Anthropic, status, body, response.Headers, apiKey, retainProviderText: RetainsVendorText(baseUrl)));
    }

    /// <summary>Best effort: asks Anthropic to cancel a batch. A failure is logged and never hides the reason the caller is stopping.</summary>
    private async Task TryCancelBatchAsync(HttpClient client, string batchId)
    {
        try
        {
            using var cancel = new HttpRequestMessage(HttpMethod.Post, "v1/messages/batches/" + Uri.EscapeDataString(batchId) + "/cancel");
            using var response = await client.SendAsync(cancel, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not cancel Anthropic Message Batch {BatchId}.", batchId);
        }
    }

    /// <summary>The error type token of a failed batch result (letters and '_' only, at most 40), never the provider's message.</summary>
    private static string BatchErrorType(JsonElement result)
    {
        static string? TypeOf(JsonElement element)
            => element.ValueKind == JsonValueKind.Object && element.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;

        string? token = null;
        if (result.TryGetProperty("error", out var outer))
        {
            if (outer.ValueKind == JsonValueKind.Object && outer.TryGetProperty("error", out var inner)) token = TypeOf(inner);
            token ??= TypeOf(outer);
        }

        var clean = new string((token ?? "").Where(c => c is (>= 'a' and <= 'z') or '_').Take(40).ToArray());
        return clean.Length == 0 ? "no detail" : clean;
    }
}

/// <summary>
/// Google Gemini native GenerateContent adapter used for pronunciation
/// linguistic scoring where the model must inspect the raw learner audio.
/// Text-only providers stay on the existing chat-completions path; this
/// adapter consumes <see cref="AiProviderRequest.AudioAttachments"/>.
/// </summary>
public sealed class GeminiNativeProvider(
    IHttpClientFactory httpClientFactory,
    IAiProviderRegistry registry,
    Microsoft.Extensions.Options.IOptions<OetLearner.Api.Configuration.PronunciationOptions> options) : IAiModelProvider
{
    private const string DefaultProviderCode = "gemini-pronunciation-audio";
    private const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/v1beta";

    public string Name => DefaultProviderCode;

    public async Task<AiProviderCompletion> CompleteAsync(AiProviderRequest request, CancellationToken ct)
    {
        var (baseUrl, apiKey, model) = await ResolveCredentialsAsync(request, ct);

        if (request.AudioAttachments is not { Count: > 0 })
            throw new InvalidOperationException("Gemini native-audio provider requires at least one audio attachment.");

        var unsafeBaseUrlReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl);
        if (unsafeBaseUrlReason is not null)
            throw new InvalidOperationException(unsafeBaseUrlReason);

        var client = httpClientFactory.CreateClient("GeminiNativeClient");
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");

        var textPrompt = string.Join("\n\n", new[] { request.SystemPrompt, request.UserPrompt }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        var parts = new List<Dictionary<string, object?>>
        {
            new() { ["text"] = textPrompt },
        };
        var attachedAudioParts = 0;
        foreach (var audio in request.AudioAttachments)
        {
            if (audio.Data.Length == 0) continue;
            parts.Add(new Dictionary<string, object?>
            {
                ["inline_data"] = new Dictionary<string, object?>
                {
                    ["mime_type"] = string.IsNullOrWhiteSpace(audio.MimeType) ? "audio/webm" : audio.MimeType,
                    ["data"] = Convert.ToBase64String(audio.Data),
                },
            });
            attachedAudioParts++;
        }
        if (attachedAudioParts == 0)
            throw new InvalidOperationException("Gemini native-audio provider requires at least one non-empty audio attachment.");

        var payload = new Dictionary<string, object?>
        {
            ["contents"] = new object[]
            {
                new Dictionary<string, object?>
                {
                    ["role"] = "user",
                    ["parts"] = parts,
                },
            },
            ["generationConfig"] = new Dictionary<string, object?>
            {
                ["temperature"] = request.Temperature,
                ["maxOutputTokens"] = request.MaxTokens ?? 1024,
            },
        };

        var endpoint = $"{ToGeminiModelPath(model)}:generateContent";
        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        requestMessage.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
        using var response = await client.SendAsync(requestMessage, ct);

        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(AiProviderErrorMessages.HttpFailure("Gemini", (int)response.StatusCode, response.ReasonPhrase));

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var text = ReadGeminiText(root);
        var usage = ReadGeminiUsage(root);
        var finishReason = root.TryGetProperty("candidates", out var candidates)
                           && candidates.ValueKind == JsonValueKind.Array
                           && candidates.GetArrayLength() > 0
                           && candidates[0].TryGetProperty("finishReason", out var finish)
            ? finish.GetString()
            : null;
        return new AiProviderCompletion { Text = text, Usage = usage, FinishReason = finishReason };
    }

    private async Task<(string baseUrl, string apiKey, string model)> ResolveCredentialsAsync(AiProviderRequest request, CancellationToken ct)
    {
        var configured = options.Value;
        var providerCode = string.IsNullOrWhiteSpace(request.ProviderCode)
            ? DefaultProviderCode
            : request.ProviderCode.Trim().ToLowerInvariant();
        var row = await registry.FindByCodeAsync(providerCode, ct);
        if (row is not null && row.Dialect != AiProviderDialect.GeminiNative)
            throw new InvalidOperationException($"Provider {providerCode} is not a Gemini native provider.");

        var baseUrl = request.BaseUrlOverride ?? row?.BaseUrl;
        if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = configured.GeminiBaseUrl;
        if (string.IsNullOrWhiteSpace(baseUrl)) baseUrl = DefaultBaseUrl;

        var apiKey = request.ApiKeyOverride;
        if (string.IsNullOrWhiteSpace(apiKey) && row is not null)
        {
            apiKey = await registry.GetPlatformKeyAsync(row.Code, ct);
        }
        if (string.IsNullOrWhiteSpace(apiKey)) apiKey = configured.GeminiApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException($"Platform API key missing for Gemini provider {providerCode}.");

        var model = request.Model;
        if (string.IsNullOrWhiteSpace(model)) model = row?.DefaultModel;
        if (string.IsNullOrWhiteSpace(model)) model = configured.GeminiModel;
        if (string.IsNullOrWhiteSpace(model)) model = "gemini-3.5-flash";

        return (baseUrl!, apiKey!, model!);
    }

    private static string ToGeminiModelPath(string model)
    {
        var trimmed = model.Trim().Trim('/');
        return trimmed.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : $"models/{trimmed}";
    }

    private static string ReadGeminiText(JsonElement root)
    {
        if (!root.TryGetProperty("candidates", out var candidates)
            || candidates.ValueKind != JsonValueKind.Array
            || candidates.GetArrayLength() == 0)
        {
            throw new InvalidOperationException(AiProviderErrorMessages.InvalidResponse("Gemini", "missing candidates[0]"));
        }

        var first = candidates[0];
        if (!first.TryGetProperty("content", out var content)
            || !content.TryGetProperty("parts", out var parts)
            || parts.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException(AiProviderErrorMessages.InvalidResponse("Gemini", "missing candidates[0].content.parts"));
        }

        var output = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
            {
                output.Append(text.GetString());
            }
        }
        return output.ToString();
    }

    private static AiUsage? ReadGeminiUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usageMetadata", out var usage) || usage.ValueKind != JsonValueKind.Object) return null;
        return AiProviderUsageReader.ReadGemini(usage);
    }
}

/// <summary>
/// Cloudflare Workers AI native API adapter.
/// <para>
/// Calls <c>POST {BaseUrl}/run/{model}</c> where <c>BaseUrl</c> is stored as
/// <c>https://api.cloudflare.com/client/v4/accounts/{ACCOUNT_ID}/ai</c>. The
/// account id is part of the BaseUrl rather than a separate column so the
/// existing <see cref="AiProvider"/> schema does not need to grow a new field.
/// </para>
/// <para>
/// Auth is a standard Bearer token (Cloudflare API token with Workers AI
/// permission). Models use the CF-prefixed naming convention
/// (e.g. <c>@cf/meta/llama-3.1-8b-instruct</c>).
/// </para>
/// </summary>
public sealed class CloudflareWorkersAiProvider(
    IHttpClientFactory httpClientFactory,
    IAiProviderRegistry registry) : IAiModelProvider
{
    public string Name => "cloudflare";

    public async Task<AiProviderCompletion> CompleteAsync(AiProviderRequest request, CancellationToken ct)
    {
        var (baseUrl, apiKey) = await ResolveCredentialsAsync(request, ct);

        var model = request.Model;
        if (string.IsNullOrWhiteSpace(model))
            throw new InvalidOperationException("Cloudflare Workers AI requires an explicit model (e.g. @cf/meta/llama-3.1-8b-instruct).");

        // CF model ids commonly start with "@cf/...". The path segment is
        // appended verbatim — the leading "@" is valid in URL paths and
        // CF's routing accepts it without escaping.
        var unsafeBaseUrlReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl);
        if (unsafeBaseUrlReason is not null)
            throw new InvalidOperationException(unsafeBaseUrlReason);

        var client = httpClientFactory.CreateClient("AiRegistryClient");
        client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        var payload = new
        {
            messages = new object[]
            {
                new { role = "system", content = request.SystemPrompt },
                new { role = "user", content = request.UserPrompt },
            },
            temperature = request.Temperature,
            max_tokens = request.MaxTokens ?? 1024,
            stream = false,
        };

        using var response = await client.PostAsync(
            $"run/{model}",
            new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
            ct);

        var body = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(AiProviderErrorMessages.HttpFailure("Cloudflare Workers AI", (int)response.StatusCode, response.ReasonPhrase));

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        // CF response shape:
        // { "result": { "response": "...", "usage": { "prompt_tokens": N, "completion_tokens": N } },
        //   "success": true, "errors": [], "messages": [] }
        if (root.TryGetProperty("success", out var successEl) && !successEl.GetBoolean())
        {
            throw new InvalidOperationException(AiProviderErrorMessages.InvalidResponse("Cloudflare Workers AI", "success=false"));
        }

        if (!root.TryGetProperty("result", out var result))
            throw new InvalidOperationException(AiProviderErrorMessages.InvalidResponse("Cloudflare Workers AI", "missing result"));

        // Most chat models return { response: "..." }; some streaming-style
        // models also return choices[]. Handle both shapes defensively.
        string text = string.Empty;
        if (result.TryGetProperty("response", out var resp) && resp.ValueKind == JsonValueKind.String)
        {
            text = resp.GetString() ?? string.Empty;
        }
        else if (result.TryGetProperty("choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
        {
            var msg = choices[0].GetProperty("message");
            text = msg.TryGetProperty("content", out var c) ? c.GetString() ?? string.Empty : string.Empty;
        }

        AiUsage? usage = null;
        if (result.TryGetProperty("usage", out var usageEl) && usageEl.ValueKind == JsonValueKind.Object)
        {
            usage = AiProviderUsageReader.ReadChatCompletions(usageEl);
        }

        return new AiProviderCompletion { Text = text, Usage = usage };
    }

    private async Task<(string baseUrl, string apiKey)> ResolveCredentialsAsync(AiProviderRequest request, CancellationToken ct)
    {
        var baseUrl = request.BaseUrlOverride;
        var apiKey = request.ApiKeyOverride;
        if (!string.IsNullOrWhiteSpace(baseUrl) && !string.IsNullOrWhiteSpace(apiKey))
            return (baseUrl, apiKey);

        // Pick the highest-priority active CF row. Filtering by Dialect keeps
        // this provider tightly bound to its registry rows and prevents an
        // OpenAI-compat row from being fed Cloudflare's request shape.
        var registered = (await registry.ListActiveAsync(ct))
            .FirstOrDefault(p => p.Dialect == AiProviderDialect.Cloudflare)
            ?? throw new InvalidOperationException("Cloudflare Workers AI provider is not registered. Add a row in /admin/ai-providers with Dialect=Cloudflare.");

        baseUrl ??= registered.BaseUrl;
        apiKey ??= await registry.GetPlatformKeyAsync(registered.Code, ct)
            ?? throw new InvalidOperationException("Platform API key missing for Cloudflare Workers AI.");
        return (baseUrl, apiKey);
    }
}
