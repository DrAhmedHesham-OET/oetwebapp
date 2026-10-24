using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.AiManagement;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.AiAssistant;

/// <summary>
/// Streaming gateway adapter for the AI Assistant. Calls through to
/// the existing provider infrastructure with tool definitions but without
/// the gateway's internal tool-calling loop (the orchestrator owns that loop).
/// </summary>
public interface IAiAssistantGateway
{
    /// <param name="conversationKey">Raw conversation (thread) id. Providers that need a stable
    /// per-conversation session header pseudonymise it themselves; it is never logged here.</param>
    /// <param name="isContinuation">True for ReAct iterations after the first. Only the daily
    /// token-cap denial is waived then, so a tool loop that has already acted (e.g. written a
    /// plan) can finish; every other quota refusal still applies.</param>
    IAsyncEnumerable<LlmStreamChunk> StreamCompleteWithToolsAsync(
        string featureCode,
        string? userId,
        List<LlmMessage> messages,
        IReadOnlyList<AiToolDefinition> tools,
        string? modelOverride,
        CancellationToken ct,
        IReadOnlyList<AiProviderImageAttachment>? imageAttachments = null,
        AiProviderDocumentAttachment? documentAttachment = null,
        string? conversationKey = null,
        bool isContinuation = false,
        string? inputRoute = null);
}

public sealed class AiAssistantGateway(
    IAiFeatureRouteResolver routeResolver,
    IAiProviderRegistry providerRegistry,
    IEnumerable<IAiModelProvider> providers,
    ILogger<AiAssistantGateway> logger,
    IAiUsageRecorder? usageRecorder = null,
    IAiQuotaService? quotaService = null,
    IAiCreditService? creditService = null,
    IHostEnvironment? hostEnvironment = null,
    IDirectAiCallRecorder? directRecorder = null,
    LearnerDbContext? db = null) : IAiAssistantGateway
{
    /// <summary>
    /// Provider codes whose ABSENCE must refuse a pinned thread rather than fall through to the
    /// mock provider.
    ///
    /// <para>
    /// This used to be <c>OpenCodeProviderDefaults.ExplicitOnlyCodes</c> — the whole mechanism for
    /// "explicit only". That rule is now stored per row
    /// (<c>AiProvider.ParticipatesInAutoSelection</c>), which is strictly better because it is
    /// owner-editable and covers new vendors. It cannot express one case, though: a row that does
    /// not exist carries no state, so "row deleted" and "row opted out" look identical. Deleting a
    /// pinned provider's row must not silently downgrade a thread to the mock, so the absence case
    /// is pinned here. Frozen: add a code only when deleting its row must refuse.
    /// </para>
    /// </summary>
    internal static readonly HashSet<string> RequiredActiveRowCodes =
        new([OpenCodeProviderDefaults.ProviderCode], StringComparer.OrdinalIgnoreCase);

    public async IAsyncEnumerable<LlmStreamChunk> StreamCompleteWithToolsAsync(
        string featureCode,
        string? userId,
        List<LlmMessage> messages,
        IReadOnlyList<AiToolDefinition> tools,
        string? modelOverride,
        [EnumeratorCancellation] CancellationToken ct,
        IReadOnlyList<AiProviderImageAttachment>? imageAttachments = null,
        AiProviderDocumentAttachment? documentAttachment = null,
        string? conversationKey = null,
        bool isContinuation = false,
        string? inputRoute = null)
    {
        var startedAt = DateTimeOffset.UtcNow;
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Resolve provider + model via feature routing. A thread model
        // override is provider-aware: Claude API ids stay on anthropic,
        // UBAG browser ids (duckai_web, claude_web, …) stay on ubag,
        // Z.AI ids stay on z-ai, OpenCode ids stay on opencode.
        var route = await routeResolver.ResolveAsync(featureCode, ct);
        var isLearner = featureCode == AiFeatureCodes.AiAssistantLearner;
        // Owner decision (12 Oct 2026): a candidate never chooses, or is served by, a per-conversation
        // model. Whatever an older thread still carries is ignored and the global admin default applies.
        if (isLearner) modelOverride = null;
        if (modelOverride is not null && (!AssistantModelCatalog.IsThreadSelectable(modelOverride)
            || isLearner && !AssistantModelCatalog.IsLearnerSelectable(modelOverride)))
        {
            yield return new LlmTextChunk("This conversation's selected model is no longer available. Choose a current model before sending another message.");
            yield break;
        }

        // Owner directive 2026-10-09: the learner is UNPINNED. Both the model and its provider used
        // to be hardcoded here, so no admin screen could change the chatbot every real learner uses.
        // An admin default saved on /admin/ai-assistant/config now wins, and the catalog default is
        // only the fallback. The learner's MODEL catalog is still deliberately narrow (see
        // AssistantModelCatalog.IsLearnerSelectable) — unpinning is about who serves the turn, not
        // about widening the learner's entitlement.
        var requestedModel = modelOverride ?? route?.Model
            ?? (isLearner ? AssistantModelCatalog.LearnerDefaultModel : null);
        var requestedProviderCode = AssistantModelCatalog.ProviderCodeForModel(requestedModel)
            ?? route?.ProviderCode
            ?? (isLearner ? AssistantModelCatalog.LearnerDefaultProviderCode : null);

        // The paid Anthropic API is closed for the assistants (see AssistantModelCatalog
        // .ClaudeApiEnabledForAssistants). A stale route that still names it is refused plainly rather
        // than silently billed or silently re-routed. Claude through the Max subscription is a
        // different provider code and is staff-only: a candidate is never served by Claude.
        if ((!AssistantModelCatalog.ClaudeApiEnabledForAssistants
                && string.Equals(requestedProviderCode, AssistantModelCatalog.AnthropicProviderCode, StringComparison.OrdinalIgnoreCase))
            || (isLearner && AssistantModelCatalog.IsClaudeSubscriptionCode(requestedProviderCode)))
        {
            await RecordFailureAsync(
                featureCode,
                userId,
                requestedProviderCode,
                requestedModel,
                AiCallOutcome.GatewayRefused,
                "claude_route_refused",
                "Claude is not available on this assistant route.",
                requestSystemPrompt: null,
                requestUserPrompt: messages.LastOrDefault(m => m.Role == "user")?.Content,
                startedAt,
                stopwatch,
                CancellationToken.None);
            yield return new LlmTextChunk(
                "Claude is not available for this assistant. An admin can choose OpenAI, Gemini or "
                + "GLM-5.3-Flash on the Sami Model & Provider page.");
            yield break;
        }

        // OpenCode models are only offered on the learner and staff assistants.
        var primaryIsOpenCode = IsOpenCodeCode(requestedProviderCode);
        if (primaryIsOpenCode && featureCode != AiFeatureCodes.AiAssistantLearner && featureCode != AiFeatureCodes.AiAssistantAdmin
            && featureCode != AiFeatureCodes.AiAssistantExpert)
        {
            await RecordFailureAsync(
                featureCode,
                userId,
                requestedProviderCode,
                requestedModel,
                AiCallOutcome.GatewayRefused,
                "opencode_role_not_allowed",
                "OpenCode models are only available in the learner and staff assistants.",
                requestSystemPrompt: null,
                requestUserPrompt: messages.LastOrDefault(m => m.Role == "user")?.Content,
                startedAt,
                stopwatch,
                CancellationToken.None);
            yield return new LlmTextChunk("This model is only available in the learner and staff assistants.");
            yield break;
        }

        // NOTE (owner directive 2026-10-09): the single-provider resolution and its
        // "no_provider" early return used to live here. Both are gone — provider resolution is now
        // the failover chain's job, and "answered by X" can no longer be emitted up front because
        // the provider that ends up serving the turn is not known until a call succeeds. Emitting it
        // here would label a failed-over turn with the provider that FAILED.

        string providerCode = string.Empty;
        string model = string.Empty;
        var isOpenCode = false;

        AiQuotaDecision? quotaDecision = null;
        if (quotaService is not null && !IsIncludedCompanionChat(featureCode))
        {
            quotaDecision = await quotaService.TryReserveAsync(userId, featureCode, AiKeySource.Platform, ct);
            if (!quotaDecision.Allowed && isContinuation && IsDailyCapOnlyDenial(quotaDecision))
            {
                // A tool loop that already acted (e.g. wrote a plan) must be able to say so. The
                // reserve is a soft pre-check and the monthly cap is evaluated first, so a daily-only
                // denial means the learner is still inside the monthly allowance.
                logger.LogInformation(
                    "AI Assistant continuing a tool loop past the daily cap for {FeatureCode} ({PolicyTrace}).",
                    featureCode,
                    quotaDecision.PolicyTrace);
                quotaDecision = quotaDecision with
                {
                    Allowed = true,
                    ErrorCode = null,
                    ErrorMessage = null,
                    PolicyTrace = quotaDecision.PolicyTrace + ".continuation_allowed",
                };
            }

            if (!quotaDecision.Allowed)
            {
                await RecordFailureAsync(
                    featureCode,
                    userId,
                    providerCode,
                    model,
                    AiCallOutcome.GatewayRefused,
                    quotaDecision.ErrorCode ?? "quota_denied",
                    quotaDecision.ErrorMessage,
                    requestSystemPrompt: null,
                    requestUserPrompt: messages.LastOrDefault(m => m.Role == "user")?.Content,
                    startedAt,
                    stopwatch,
                    CancellationToken.None,
                    policyTrace: ComposeTrace(quotaDecision.PolicyTrace, inputRoute));

                yield return new LlmTextChunk(quotaDecision.ErrorMessage ?? "This AI assistant request is temporarily unavailable.");
                yield break;
            }
        }

        var shouldDebitLearnerCredit = ShouldDebitAiCredit(featureCode)
            && !string.IsNullOrWhiteSpace(userId);
        if (shouldDebitLearnerCredit)
        {
            if (usageRecorder is null || creditService is null)
            {
                logger.LogError("AI Assistant refused paid feature {FeatureCode} for user {UserId} because AI credit accounting is not configured.", featureCode, userId);
                if (usageRecorder is not null)
                {
                    await RecordFailureAsync(
                        featureCode,
                        userId,
                        providerCode,
                        model,
                        AiCallOutcome.GatewayRefused,
                        "ai_credit_accounting_unavailable",
                        "Credit accounting is not configured.",
                        requestSystemPrompt: null,
                        requestUserPrompt: messages.LastOrDefault(m => m.Role == "user")?.Content,
                        startedAt,
                        stopwatch,
                        CancellationToken.None,
                        policyTrace: ComposeTrace(quotaDecision?.PolicyTrace, inputRoute));
                }
                yield return new LlmTextChunk("Credit accounting is not configured for this paid assistant feature. Please contact an administrator.");
                yield break;
            }

            var balance = await creditService!.GetBalanceAsync(userId!, ct);
            if (balance.TokensAvailable < 1)
            {
                await RecordFailureAsync(
                    featureCode,
                    userId,
                    providerCode,
                    model,
                    AiCallOutcome.GatewayRefused,
                    "ai_credits_insufficient",
                    "Credits are exhausted.",
                    requestSystemPrompt: null,
                    requestUserPrompt: messages.LastOrDefault(m => m.Role == "user")?.Content,
                    startedAt,
                    stopwatch,
                    CancellationToken.None,
                    policyTrace: ComposeTrace(quotaDecision?.PolicyTrace, inputRoute));
                yield return new LlmTextChunk("Your credits are exhausted. Purchase a package or upgrade your plan to continue.");
                yield break;
            }
        }

        // Convert our message format to the provider's AiChatMessage format
        List<AiChatMessage>? chatMessages = null;
        bool malformedToolCallHistory = false;
        try
        {
            chatMessages = messages.Select(m =>
            {
                var msg = new AiChatMessage
                {
                    Role = m.Role,
                    Content = m.Content,
                    ToolCallId = m.ToolCallId,
                    ProviderState = m.ProviderState,
                    ImageAttachments = m.ImageAttachments,
                };
                if (m.ToolCallsJson != null)
                {
                    msg = new AiChatMessage
                    {
                        Role = m.Role,
                        Content = m.Content,
                        ToolCallId = m.ToolCallId,
                        ProviderState = m.ProviderState,
                        ImageAttachments = m.ImageAttachments,
                        ToolCalls = ParseToolCalls(m.ToolCallsJson),
                    };
                }
                return msg;
            }).ToList();
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "AI Assistant refused malformed tool-call history for {FeatureCode}", featureCode);
            malformedToolCallHistory = true;
        }

        if (malformedToolCallHistory)
        {
            await RecordFailureAsync(
                featureCode,
                userId,
                providerCode,
                model,
                AiCallOutcome.GatewayRefused,
                "malformed_tool_call_history",
                "Assistant tool-call history could not be parsed.",
                requestSystemPrompt: null,
                requestUserPrompt: messages.LastOrDefault(m => m.Role == "user")?.Content,
                startedAt,
                stopwatch,
                CancellationToken.None,
                policyTrace: ComposeTrace(quotaDecision?.PolicyTrace, inputRoute));
            yield return new LlmTextChunk("This assistant conversation state could not be resumed. Please start a new assistant turn.");
            yield break;
        }

// Build provider request with explicit messages + tools (skip gateway tool loop)
        var systemMsg = messages.FirstOrDefault(m => m.Role == "system");
        var lastUser = messages.LastOrDefault(m => m.Role == "user");

        // Document text rides in the prompt so even text-only providers (incl.
        // the UBAG chat path) can answer about the file. Images ride as native
        // vision parts via ImageAttachments (UBAG forwards ubag_attachments).
        var userPrompt = lastUser?.Content ?? "";
        if (documentAttachment is not null && !string.IsNullOrWhiteSpace(documentAttachment.Text))
        {
            // The orchestrator already budgets what it hands over (page selection with an explicit
            // "pages not shown" list), so this is only a ceiling. It was 12,000 characters, which cut
            // a PDF to its first few pages without telling the model, who then answered as though it
            // had read the lot.
            var MaxFoldedDocumentChars = OetLearner.Api.Services.TunableConfig.Tunables.AiLeftAssistantFoldedDocumentMaxChars.Value;
            var excerpt = documentAttachment.Text.Length > MaxFoldedDocumentChars
                ? documentAttachment.Text[..MaxFoldedDocumentChars] + "\n…[truncated]"
                : documentAttachment.Text;
            userPrompt = string.IsNullOrWhiteSpace(userPrompt)
                ? $"Attached document \"{documentAttachment.FileName}\" ({documentAttachment.MimeType}):\n\n{excerpt}"
                : $"{userPrompt}\n\nAttached document \"{documentAttachment.FileName}\" ({documentAttachment.MimeType}):\n\n{excerpt}";
        }
        var effectiveImages = (imageAttachments is { Count: > 0 } ? imageAttachments : lastUser?.ImageAttachments)
            ?? Array.Empty<AiProviderImageAttachment>();

        // Owner directive 2026-10-09: REAL FAILOVER.
        //
        // This gateway resolved exactly ONE provider and, when it was unreachable, recorded
        // no_provider and returned nothing. That made whichever provider happened to be the default
        // the ONLY provider — precisely the wrong property for the surface with the most users and
        // the weakest entitlement to a failure.
        //
        // Chains are per-role on purpose. A learner already has a working fallback, so a Z.AI outage
        // costs that learner nothing. Staff can afford a longer chain because a failed admin request
        // is recoverable — and because routing LEARNER traffic to a provider learners are not
        // entitled to would be wrong regardless of availability.
        // The OpenCode Go live check and an admin provider comparison must report a failure as a
        // failure, never have it answered (and billed) by the configured fallback vendor, so they run
        // without that hop.
        var chain = await BuildAssistantFailoverChainAsync(
            featureCode, isLearner, requestedProviderCode, requestedModel, ct,
            skipConfiguredFallback: string.Equals(inputRoute, OpenCodeGoLiveCheck.InputRoute, StringComparison.Ordinal)
                || (inputRoute?.StartsWith(AssistantComparisonRunner.TagPrefix, StringComparison.Ordinal) ?? false));
        if (chain.Count == 0)
        {
            await RecordFailureAsync(
                featureCode, userId, requestedProviderCode, requestedModel,
                AiCallOutcome.GatewayRefused, "no_provider", "No AI provider is configured.",
                requestSystemPrompt: null, requestUserPrompt: messages.LastOrDefault(m => m.Role == "user")?.Content,
                startedAt, stopwatch, CancellationToken.None, policyTrace: ComposeTrace(quotaDecision?.PolicyTrace, inputRoute));
            yield return new LlmTextChunk(isLearner
                ? OpenCodeProviderDefaults.LearnerBusyMessage
                : "No AI provider is configured. Please contact an administrator.");
            yield break;
        }

        AiProviderCompletion? completion = null;
        string? errorMessage = null;
        providerCode = chain[0].ProviderCode;
        model = chain[0].Model;
        isOpenCode = IsOpenCodeCode(providerCode);

        DirectAiOperationLease? lease = null;
        if (directRecorder is not null)
        {
            lease = await directRecorder.BeginOperationAsync(new DirectAiOperationRequest
            {
                FeatureCode = featureCode,
                Module = "assistant",
                UserId = userId,
                // ResourceId is varchar(64); concatenating a feature, user id and timestamp
                // overflowed for real learner ids and refused calls before inference.
                ResourceId = Guid.NewGuid().ToString("N"),
                ResourceType = "assistant_turn",
                RequestHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes($"{providerCode}:{model}:{featureCode}"))),
                // Classified per-feature (admin assistant is AdminBatch, not
                // the learner-shared InteractiveLearning pool) — see
                // AiBudgetClasses.ClassForFeature. Only a fallback: the DB/
                // static AiFeaturePolicy row resolved inside BeginOperationAsync
                // takes precedence whenever one exists.
                OperationClass = AiBudgetClasses.ClassForFeature(featureCode),
                AllowRetryAfterFailure = true,
            }, ct);
            if (!lease.CanProceed)
            {
                await RecordFailureAsync(
                    featureCode,
                    userId,
                    providerCode,
                    model,
                    AiCallOutcome.GatewayRefused,
                    "assistant_unavailable",
                    $"AI assistant is unavailable ({lease.Reason}).",
                    systemMsg?.Content ?? "",
                userPrompt,
                    startedAt,
                    stopwatch,
                    CancellationToken.None,
                    policyTrace: ComposeTrace(quotaDecision?.PolicyTrace, inputRoute));
                yield return new LlmTextChunk("The AI assistant is temporarily unavailable. Please try again shortly.");
                yield break;
            }
        }

        // True once any text has gone to the client live. From then on a failure is final for this
        // turn: failing over would answer the same question again after a half-delivered answer.
        var streamedAny = false;

        for (var attempt = 0; attempt < chain.Count; attempt++)
        {
            var candidate = chain[attempt];
            var candidateIsOpenCode = IsOpenCodeCode(candidate.ProviderCode);
            // A qualified Go id carries its prefix and effort; the gateway gets the native id and the effort.
            var candidateIsOpenCodeGo = candidateIsOpenCode && AssistantModelCatalog.IsOpenCodeGoModel(candidate.Model);
            var isLastCandidate = attempt == chain.Count - 1;

            // Rebuilt per candidate rather than mutated: ProviderCode and Model are init-only, and
            // silently sending the primary's model id to a different vendor is exactly the class of
            // bug the closed model catalog exists to prevent.
            // Claude Max subscription (staff Sami). The CLI bridge reads the model and the reasoning
            // effort per request and answers in text only: it has no tool-calling, so no tools are
            // sent and the model is told, so it never pretends to have looked something up.
            var isClaudeSub = AssistantModelCatalog.IsClaudeSubscriptionCode(candidate.ProviderCode);
            var isAnthropic = isClaudeSub
                || string.Equals(candidate.ProviderCode, AssistantModelCatalog.AnthropicProviderCode, StringComparison.OrdinalIgnoreCase);
            // OpenCode Go: the live check records per model whether the gateway accepts a tools array. A
            // model that does not is still usable for chat, so it is sent none (and told) rather than
            // failing every turn or being left out of the list.
            var goCapability = candidateIsOpenCodeGo ? await OpenCodeGoCapabilityAsync(candidate.Model, ct) : null;
            var goProtocol = goCapability?.Protocol ?? "chat";
            // Free OpenCode models run on shared upstream capacity that comes and goes ("Endpoint is
            // unavailable", HTTP 429). A short bounded retry makes them work through a blip instead of
            // failing the turn; paid models keep the single attempt they always had.
            var retryTransient = candidateIsOpenCodeGo
                && OpenCodeGoCatalog.IsFree(AssistantModelCatalog.NativeOpenCodeModel(candidate.Model));
            var goEffort = candidateIsOpenCodeGo
                ? OpenCodeGoCatalog.ClampEffort(
                    AssistantModelCatalog.NativeOpenCodeModel(candidate.Model),
                    AssistantModelCatalog.ModelEffort(candidate.Model))
                : null;
            // With no effort chosen the OpenCode row's own default ("max") would be sent, and models
            // that top out lower reject it outright. Use the strongest value the live check saw this
            // model accept, or none when it accepts no value at all.
            var goSentEffort = goEffort;
            if (candidateIsOpenCodeGo && goProtocol == "chat" && goEffort is null && goCapability is not null)
            {
                var accepted = goCapability.AcceptedEfforts;
                if (accepted.Length == 0) goSentEffort = "none";
                else if (!accepted.Contains("max", StringComparer.Ordinal))
                    goSentEffort = OpenCodeGoCatalog.EffortLadder.LastOrDefault(e => accepted.Contains(e, StringComparer.Ordinal));
            }
            var openCodeNoTools = goCapability is { SupportsTools: false };
            // A model the live check found on the messages or responses protocol is reached through that
            // protocol's adapter with the OpenCode row's own URL and key (one row, one key).
            string? goBaseUrl = null;
            string? goKey = null;
            IAiModelProvider callProvider = candidate.Provider;
            if (goProtocol is "messages" or "responses")
            {
                var goRow = await providerRegistry.FindByCodeAsync(OpenCodeProviderDefaults.ProviderCode, ct);
                goBaseUrl = goRow?.BaseUrl;
                goKey = await providerRegistry.GetPlatformKeyAsync(OpenCodeProviderDefaults.ProviderCode, ct);
                var adapterName = goProtocol == "messages" ? "anthropic" : "opencode-responses";
                callProvider = providers.FirstOrDefault(p => string.Equals(p.Name, adapterName, StringComparison.OrdinalIgnoreCase))
                               ?? candidate.Provider;
            }

            var candidateTools = isClaudeSub || openCodeNoTools ? Array.Empty<AiToolDefinition>() : tools;
            var candidateSystem = systemMsg?.Content ?? "";
            if (openCodeNoTools)
            {
                candidateSystem += "\n\nNote: in this mode you have no platform tools and cannot look anything up. "
                    + "Answer from the conversation and your general knowledge, and say plainly when you cannot verify something.";
            }
            if (isClaudeSub)
            {
                candidateSystem += "\n\nNote: in this mode you have no platform tools and cannot look anything up. "
                    + "Answer from the conversation and your general knowledge, and say plainly when you cannot verify something.";
            }

            // SAMI query bank 176-178: a model that is KNOWN (by a successful live probe) not to see
            // images must never be allowed to answer as though it had read one. Unknown stays as it
            // was: the capability is assumed, because refusing every unprobed model would be worse.
            if (effectiveImages.Count > 0
                && await ModelKnownToLackVisionAsync(candidate.ProviderCode, candidate.Model, ct))
            {
                candidateSystem += "\n\nNote: the learner attached " + effectiveImages.Count
                    + " image(s) that THIS model cannot view. Say plainly that you cannot read the image(s) right now and ask "
                    + "them to type the text or try again; never describe, transcribe or guess what an image contains.";
            }

            // Live streaming (owner directive 12 Oct 2026: every model, every provider, every
            // audience): a provider that can stream hands each text delta over as it arrives
            // (OpenCode chat-completions, responses and messages, Z.AI, any probed-streaming
            // OpenAI-compatible row). The gateway used to wait for the whole answer and then slice it
            // into 80-character bursts, so nothing was ever real time. A provider that cannot stream
            // (the browser-automation UBAG models, the Claude CLI sidecar) never calls the callback and
            // keeps the buffered behaviour.
            var deltaChannel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });

            var candidateRequest = new AiProviderRequest
            {
                OnTextDelta = (text, token) => deltaChannel.Writer.WriteAsync(text, token).AsTask(),
                ProviderCode = candidate.ProviderCode,
                Model = isAnthropic
                    ? AssistantModelCatalog.NativeClaudeModel(candidate.Model)
                    : candidateIsOpenCodeGo ? AssistantModelCatalog.NativeOpenCodeModel(candidate.Model) : candidate.Model,
                EnableExtendedThinking = isAnthropic || (goProtocol == "messages" && goEffort is not null),
                ThinkingEffort = isAnthropic
                    ? AssistantModelCatalog.ClaudeEffort(candidate.Model) ?? (candidate.Model.Contains("haiku") || candidate.Model.Contains("opus") ? "medium" : "high")
                    : candidateIsOpenCodeGo ? goSentEffort : null,
                MinimalProviderOptions = candidateIsOpenCodeGo,
                BaseUrlOverride = goBaseUrl,
                ApiKeyOverride = goKey,
                ChatSession = isClaudeSub,
                SystemPrompt = candidateSystem,
                UserPrompt = userPrompt,
                Temperature = OetLearner.Api.Services.TunableConfig.Tunables.AiAssistantTemperature.Value,
                MaxTokens = 4096,
                Messages = chatMessages,
                Tools = candidateTools,
                ToolChoice = candidateTools.Count > 0 ? "auto" : null,
                ImageAttachments = effectiveImages,
                DocumentAttachment = documentAttachment,
                SessionKey = conversationKey,
            };

            Task<AiProviderCompletion> InvokeProviderAsync() => directRecorder is not null && lease is not null
                ? DirectAiOperationReconciler.RunAsync(
                    directRecorder,
                    lease,
                    candidate.ProviderCode,
                    async () => await CompleteWithTransientRetryAsync(callProvider, candidateRequest, candidateIsOpenCode, retryTransient, ct),
                    ct)
                : CompleteWithTransientRetryAsync(callProvider, candidateRequest, candidateIsOpenCode, retryTransient, ct);

            // The provider call runs on its own task and writes deltas into the channel; this iterator
            // forwards them as they arrive (no `yield` may sit inside a try that has a catch, so the
            // forwarding loop is outside it and the call's outcome is awaited inside it below).
            var liveCall = Task.Run(async () =>
            {
                try { return await InvokeProviderAsync(); }
                finally { deltaChannel.Writer.TryComplete(); }
            }, CancellationToken.None);

            while (true)
            {
                bool more;
                try { more = await deltaChannel.Reader.WaitToReadAsync(ct); }
                catch (OperationCanceledException) { more = false; }
                if (!more) break;
                while (deltaChannel.Reader.TryRead(out var delta))
                {
                    streamedAny = true;
                    yield return new LlmTextChunk(delta);
                }
            }

            try
            {
                completion = await liveCall;

                providerCode = candidate.ProviderCode;
                model = candidate.Model;
                isOpenCode = candidateIsOpenCode;
                errorMessage = null;
                break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await RecordFailureAsync(
                    featureCode, userId, candidate.ProviderCode, candidate.Model,
                    AiCallOutcome.Cancelled, "cancelled", "Assistant request was cancelled.",
                    systemMsg?.Content ?? "", userPrompt, startedAt, stopwatch, CancellationToken.None,
                    policyTrace: ComposeTrace(quotaDecision?.PolicyTrace, inputRoute));
                throw;
            }
            catch (Exception ex)
            {
                var emptyCompletion = ex is EmptyCompletionException;
                var errorCode = emptyCompletion ? "provider_empty_completion" : AiGatewayService.ClassifyError(ex);

                logger.LogWarning(ex,
                    "AI Assistant provider {ProviderCode} failed for {FeatureCode} ({ErrorCode}); {Remaining} fallback(s) remain.",
                    candidate.ProviderCode, featureCode, errorCode, chain.Count - attempt - 1);

                // Recorded per ATTEMPT so /admin/ai-usage shows the whole chain rather than only the
                // last hop — a permanently broken first provider would otherwise be invisible.
                await RecordFailureAsync(
                    featureCode, userId, candidate.ProviderCode, candidate.Model,
                    AiCallOutcome.ProviderError, errorCode,
                    emptyCompletion
                        ? "Provider returned an empty completion."
                        : AiGatewayService.SanitiseProviderErrorMessage(ex, errorCode),
                    systemMsg?.Content ?? "", userPrompt, startedAt, stopwatch, CancellationToken.None,
                    policyTrace: ComposeTrace(quotaDecision?.PolicyTrace, inputRoute));

                if (isLastCandidate || streamedAny)
                {
                    errorMessage = string.Equals(candidate.ProviderCode, "ubag", StringComparison.OrdinalIgnoreCase)
                        ? UbagFailureMessage(ex)
                        : isLearner
                        ? OpenCodeProviderDefaults.LearnerBusyMessage
                        : $"The AI service is unavailable ({errorCode}). Check provider readiness in /admin/ai-providers.";
                }

                // Text already reached the client: never answer the same turn a second time.
                if (streamedAny) break;
            }
        }

        if (errorMessage != null || completion is null)
        {
            yield return new LlmTextChunk(errorMessage
                ?? "I encountered an error communicating with the AI service. Please try again.");
            yield break;
        }

        if (completion!.ProviderState is { } opaqueState)
            yield return new LlmProviderStateChunk(opaqueState);

        var callPrice = completion!.Usage is not null
            ? await ComputeCostEstimateAsync(providerCode, model, completion.Usage, CancellationToken.None)
            : default;
        var costEstimate = callPrice.Usd;

        var usageRecordId = $"aiu_{Guid.NewGuid():N}";
        string? persistedUsageRecordId = null;

        // Surfaced so callers (orchestrator → message row) can stamp honest
        // model provenance instead of the requested id. The provider answer
        // is authoritative for the model; the row code comes from routing.

        // Record usage
        if (usageRecorder != null)
        {
            try
            {
                var usageCtx = new AiUsageContext(
                    UserId: userId,
                    AuthAccountId: null,
                    TenantId: null,
                    FeatureCode: featureCode,
                    RulebookVersion: null,
                    PromptTemplateId: null,
                    SystemPrompt: systemMsg?.Content ?? "",
                    UserPrompt: userPrompt,
                    StartedAt: startedAt);

                // Same cache breakdown the main gateway stores, so a Sami turn shows its cache tokens and the price that produced the cost.
                var callUsage = completion!.Usage;
                var cacheBreakdown = callUsage is null
                    ? null
                    : new AiCacheTokenBreakdown(
                        callUsage.CacheWriteTokens,
                        callUsage.CacheReadTokens,
                        PricingVersion: callPrice.PricingVersion,
                        CalculatedCostUsd: costEstimate,
                        BilledTokenClass: callUsage.CacheWriteTokens > 0 && callUsage.CacheReadTokens > 0 ? "mixed"
                            : callUsage.CacheWriteTokens > 0 ? "cache_write"
                            : callUsage.CacheReadTokens > 0 ? "cache_read"
                            : "normal");

                persistedUsageRecordId = await usageRecorder.RecordSuccessAsync(
                    usageCtx,
                    providerCode,
                    model,
                    AiKeySource.Platform,
                    callUsage,
                    latencyMs: (int)stopwatch.ElapsedMilliseconds,
                    retryCount: 0,
                    policyTrace: ComposeTrace(quotaDecision?.PolicyTrace, inputRoute),
                    ct: CancellationToken.None,
                    costEstimateUsd: costEstimate,
                    usageRecordId: usageRecordId,
                    cacheTokens: cacheBreakdown);

            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to record AI usage for assistant call");
            }
        }

        if (directRecorder is not null && lease?.OperationId is not null)
        {
            await directRecorder.CompleteOperationAsync(
                lease.OperationId,
                AiOperationState.Completed,
                persistedUsageRecordId,
                providerCode,
                model,
                CancellationToken.None,
                lease.BudgetReservation);
        }

        if (quotaService is not null && completion.Usage is not null && !string.IsNullOrWhiteSpace(userId))
        {
            try
            {
                await quotaService.CommitAsync(
                    userId,
                    featureCode,
                    completion.Usage.PromptTokens,
                    completion.Usage.CompletionTokens,
                    costEstimate,
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to commit AI quota for assistant call");
            }
        }

        if (shouldDebitLearnerCredit)
        {
            if (string.IsNullOrWhiteSpace(persistedUsageRecordId))
            {
                logger.LogWarning("AI assistant usage accounting failed before learner credit debit could be posted for user {UserId}, feature {FeatureCode}, usage record {UsageRecordId}.", userId, featureCode, usageRecordId);
            }
            else
            {
                try
                {
                    var debited = await creditService!.DebitUsageAsync(
                        new AiCreditUsageDebitRequest(
                            UserId: userId!,
                            UsageRecordId: persistedUsageRecordId,
                            FeatureCode: featureCode,
                            Credits: 1,
                            CostUsd: costEstimate,
                            OccurredAt: startedAt),
                        CancellationToken.None);
                    if (!debited)
                    {
                        logger.LogWarning("AI assistant credit debit was not posted for user {UserId}, feature {FeatureCode}, usage record {UsageRecordId}.", userId, featureCode, persistedUsageRecordId);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to debit AI credit for assistant call by user {UserId}, feature {FeatureCode}, usage record {UsageRecordId}.", userId, featureCode, persistedUsageRecordId);
                }
            }
        }

        // Honest per-message provenance for the orchestrator: prefer what the provider says it
        // served, else the model we actually routed to.
        //
        // Emitted ONCE, here, and only now that a call has succeeded. It used to be emitted as soon
        // as routing was known, which was correct when there was exactly one candidate and is wrong
        // the moment there are several: a turn that failed over would have been labelled with the
        // provider that FAILED. The tool-call branch below returns early, so the label is emitted
        // before that branch too — otherwise a tool turn carried no provenance at all.
        var servedModel = completion!.ServedModel;
        if (string.IsNullOrWhiteSpace(servedModel)) servedModel = model;
        yield return new LlmServedModel(servedModel, providerCode);

        // Check for tool calls in the response
        if (completion!.ToolCalls is { Count: > 0 })
        {
            foreach (var tc in completion.ToolCalls)
            {
                yield return new LlmToolCallChunk(tc.Id, tc.ToolCode, tc.ArgsJson);
            }
            yield break;
        }

        // Yield text response in chunks for streaming feel
        var content = completion!.Text ?? "";
        if (!streamedAny && content.Length > 0)
        {
            const int chunkSize = 80;
            for (int i = 0; i < content.Length; i += chunkSize)
            {
                var chunk = content[i..Math.Min(i + chunkSize, content.Length)];
                yield return new LlmTextChunk(chunk);
            }
        }
    }

    private static string UbagFailureMessage(Exception exception)
        => AiProviderErrorParser.FindHttpException(exception)?.ProviderError?.Code switch
        {
            "wait_timeout" => "The selected model has not returned an answer within the allowed wait. Your request may still be processing, so it has not been sent again automatically. You can choose another model for your next message.",
            "provider_login_required" => "The selected model needs its provider session restored by an administrator. Please choose another model for now.",
            _ => "The selected model could not return an answer. Your message has not been sent again automatically. Please choose another model for your next message.",
        };

    /// <summary>
    /// The usage row's <c>PolicyTrace</c> (a 256-character column) with the turn's input route
    /// appended — e.g. <c>...;in=voice+img1+pdf2</c> — so a comparison report can tell a plain
    /// text turn from one that carried a voice note, images or documents. The route is kept in
    /// full and the quota trace is what gives way when the two do not fit.
    /// </summary>
    internal static string? ComposeTrace(string? quotaTrace, string? inputRoute)
    {
        if (string.IsNullOrWhiteSpace(inputRoute)) return quotaTrace;
        var route = inputRoute.Length <= 120 ? inputRoute : inputRoute[..120];
        if (string.IsNullOrWhiteSpace(quotaTrace)) return route;

        var room = 255 - route.Length - 1;
        var quota = quotaTrace.Length <= room ? quotaTrace : quotaTrace[..Math.Max(0, room)];
        return quota.Length == 0 ? route : $"{quota};{route}";
    }

    private async Task RecordFailureAsync(
        string featureCode,
        string? userId,
        string? providerCode,
        string? model,
        AiCallOutcome outcome,
        string errorCode,
        string? errorMessage,
        string? requestSystemPrompt,
        string? requestUserPrompt,
        DateTimeOffset startedAt,
        System.Diagnostics.Stopwatch stopwatch,
        CancellationToken ct,
        string? policyTrace = null)
    {
        if (usageRecorder is null) return;
        try
        {
            await usageRecorder.RecordFailureAsync(
                new AiUsageContext(
                    UserId: userId,
                    AuthAccountId: null,
                    TenantId: null,
                    FeatureCode: featureCode,
                    RulebookVersion: null,
                    PromptTemplateId: null,
                    SystemPrompt: requestSystemPrompt,
                    UserPrompt: requestUserPrompt,
                    StartedAt: startedAt),
                providerCode,
                model,
                AiKeySource.Platform,
                outcome,
                errorCode,
                errorMessage,
                (int)stopwatch.ElapsedMilliseconds,
                retryCount: 0,
                policyTrace: policyTrace,
                ct: ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to record AI assistant failure usage for {FeatureCode}", featureCode);
        }
    }

    /// <summary>One physical call's USD estimate, priced by the same ledger helpers as the main gateway (model rate card for a
    /// Claude route, the registry row's per-1k prices with the cached-input share for any other). Never throws: prices as zero.</summary>
    private async Task<OetLearner.Api.Services.AiPipeline.AiCallPrice> ComputeCostEstimateAsync(string providerCode, string? model, AiUsage usage, CancellationToken ct)
    {
        try
        {
            // A staff Claude model id can carry an "|effort=" suffix; the rate card keys on the native id.
            var rateCardModel = model is null ? null : AssistantModelCatalog.NativeClaudeModel(model);
            if (OetLearner.Api.Services.AiPipeline.AiUsageLedger.TryPriceFromRateCard(providerCode, rateCardModel, usage, out var carded))
                return carded;

            var row = await providerRegistry.FindByCodeAsync(providerCode, ct);
            return OetLearner.Api.Services.AiPipeline.AiUsageLedger.PriceFromProviderRow(providerCode, row, usage);
        }
        catch
        {
            return default;
        }
    }

    // Conversation opening/reply turns are intentionally not debited here:
    // the paid deliverable is the post-session ConversationEvaluation.
    private static bool ShouldDebitAiCredit(string featureCode)
        => string.Equals(featureCode, AiFeatureCodes.WritingGrade, StringComparison.OrdinalIgnoreCase)
           || string.Equals(featureCode, AiFeatureCodes.WritingSampleScore, StringComparison.OrdinalIgnoreCase)
           || string.Equals(featureCode, AiFeatureCodes.SpeakingGrade, StringComparison.OrdinalIgnoreCase)
           || string.Equals(featureCode, AiFeatureCodes.MockFullGrade, StringComparison.OrdinalIgnoreCase)
           || string.Equals(featureCode, AiFeatureCodes.PronunciationScore, StringComparison.OrdinalIgnoreCase)
           || string.Equals(featureCode, AiFeatureCodes.PronunciationFeedback, StringComparison.OrdinalIgnoreCase)
           || string.Equals(featureCode, AiFeatureCodes.ConversationEvaluation, StringComparison.OrdinalIgnoreCase)
           || string.Equals(featureCode, SpeakingAiFeatureCodes.SpeakingScoreV2, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The Sami chat surfaces, which are included with an eligible package rather
    /// than metered (SAMI handover §1.2 and §9: ordinary study planning, course Q&amp;A
    /// and platform help must not depend on a candidate-facing AI-credit or
    /// multi-tier wallet).
    /// </summary>
    ///
    /// <para>
    /// This does NOT remove cost control. The per-feature kill list, the global
    /// emergency kill switch, per-user rate limiting, request volume and the
    /// platform subscription ceiling all still apply; and every call still writes
    /// its <c>AiUsageRecord</c>, so volume, tokens, latency and cost stay fully
    /// measurable. What changes is only that a learner mid-conversation is not
    /// stopped by a token wallet — which is what produced the observed
    /// "Daily AI credits exhausted on plan pro" refusal after four ordinary turns.
    /// </para>
    private static bool IsIncludedCompanionChat(string featureCode)
        => string.Equals(featureCode, AiFeatureCodes.AiAssistantLearner, StringComparison.OrdinalIgnoreCase)
           || string.Equals(featureCode, AiFeatureCodes.CompanionChat, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The ordered list of providers this turn may actually use, primary first (owner directive
    /// 2026-10-09).
    ///
    /// <para>
    /// Each entry is put through <see cref="ResolveProviderAsync"/>, so a fallback only appears if it
    /// is genuinely reachable — active, credentialed, with a compatible dialect. A chain that lists
    /// an unreachable provider would burn a round trip discovering that on the one turn a learner can
    /// least afford to lose.
    /// </para>
    ///
    /// <para>
    /// Deduplicated by provider code, because several GLM ids are offered by more than one vendor and
    /// resolving the same row twice would retry a known-bad provider.
    /// </para>
    /// </summary>
    private async Task<List<ResolvedAssistantProvider>> BuildAssistantFailoverChainAsync(
        string featureCode, bool isLearner, string? primaryProviderCode, string? primaryModel, CancellationToken ct,
        bool skipConfiguredFallback = false)
    {
        // (providerCode, model) pairs, in the order this role is entitled to try them.
        var candidates = new List<(string? Code, string? Model)>();

        void Add(string? code, string? model)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            candidates.Add((code!.Trim(), string.IsNullOrWhiteSpace(model) ? null : model!.Trim()));
        }

        Add(primaryProviderCode, primaryModel);

        // Owner directive (12 Oct 2026): NO silent fallback. The OpenCode gateway (DeepSeek) used to
        // be appended here as an automatic second hop for every non-browser primary — a provider the
        // owner never approved was answering Sami whenever the selected one failed. Until the owner
        // picks the production fallback from the approved candidates (OpenAI, Gemini, GLM-5.3-Flash)
        // after the provider comparison, the chain is the primary only: an unapproved provider must
        // never silently take over, and the Anthropic API is not a hop either (paid Claude is never
        // used for Sami without asking). An explicit per-thread pin stays exactly that — an admin
        // act, not an automatic takeover.
        //
        // Two hops are added, both owner-controlled:
        //  * a primary on the Claude Max subscription may fail over to the SECOND Max account (same
        //    subscription class, same model, no new vendor);
        //  * the FALLBACK model an admin chose on /admin/ai-assistant/config for this audience, if any.
        // With neither set the chain is the primary only.
        if (AssistantModelCatalog.IsClaudeSubscriptionCode(primaryProviderCode))
        {
            Add(AssistantModelCatalog.ClaudeSubscriptionProviderCode2, primaryModel);
        }

        var fallbackModel = skipConfiguredFallback ? null : await ReadConfiguredFallbackModelAsync(featureCode, ct);
        if (fallbackModel is not null
            && AssistantModelCatalog.IsSelectable(fallbackModel)
            && !(isLearner && AssistantModelCatalog.IsClaudeApiModel(fallbackModel)))
        {
            Add(AssistantModelCatalog.ProviderCodeForModel(fallbackModel), fallbackModel);
        }

        var chain = new List<ResolvedAssistantProvider>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (code, model) in candidates)
        {
            ct.ThrowIfCancellationRequested();
            // One entry per provider, except browser targets: two models on the UBAG row (ChatGPT and
            // Gemini) are different services, so a ChatGPT primary may fall back to Gemini.
            // OpenCode likewise: a failing model may fail over to a DIFFERENT model on the same row.
            var dedupeKey = string.Equals(code, "ubag", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(code, OpenCodeProviderDefaults.ProviderCode, StringComparison.OrdinalIgnoreCase)
                ? $"{code}|{model}" : code;
            if (!seen.Add(dedupeKey)) continue;

            // Learner browser execution is limited to the owner's curated choices.
            if (isLearner && string.Equals(code, "ubag", StringComparison.OrdinalIgnoreCase)
                && !AssistantModelCatalog.IsLearnerSelectable(model)) continue;

            var resolved = await ResolveProviderAsync(code, model, ct);
            if (resolved is null) continue;

            chain.Add(resolved);
        }

        return chain;
    }

    /// <summary>
    /// The fallback model an admin saved for this audience on /admin/ai-assistant/config (stored as
    /// the feature flag <c>sami_fallback:&lt;audience&gt;</c>: enabled = on, description = model id),
    /// or null when none is set. Read per turn so a change applies to the next message.
    /// </summary>
    private async Task<string?> ReadConfiguredFallbackModelAsync(string featureCode, CancellationToken ct)
    {
        if (db is null) return null;

        string? audience = null;
        if (string.Equals(featureCode, AiFeatureCodes.AiAssistantLearner, StringComparison.OrdinalIgnoreCase)) audience = "learner";
        else if (string.Equals(featureCode, AiFeatureCodes.AiAssistantAdmin, StringComparison.OrdinalIgnoreCase)) audience = "admin";
        else if (string.Equals(featureCode, AiFeatureCodes.AiAssistantExpert, StringComparison.OrdinalIgnoreCase)) audience = "expert";
        if (audience is null) return null;

        try
        {
            var key = $"sami_fallback:{audience}";
            var model = await db.FeatureFlags.AsNoTracking()
                .Where(f => f.Key == key && f.Enabled)
                .Select(f => f.Description)
                .FirstOrDefaultAsync(ct);
            return string.IsNullOrWhiteSpace(model) ? null : model.Trim();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unreadable setting must never take chat down: no fallback is the safe reading.
            logger.LogWarning(ex, "Could not read the Sami fallback model for {FeatureCode}.", featureCode);
            return null;
        }
    }

    /// <summary>
    /// True only when a successful capability probe (<c>ok</c> or <c>partial</c>) recorded that this
    /// provider/model does NOT accept images. No row, or a failed probe, is "unknown" and returns
    /// false — the legacy behaviour.
    /// </summary>
    private async Task<bool> ModelKnownToLackVisionAsync(string providerCode, string? model, CancellationToken ct)
    {
        if (db is null || string.IsNullOrWhiteSpace(model)) return false;
        try
        {
            var row = await db.AiProviderModelCapabilities.AsNoTracking()
                .Where(c => c.ProviderCode == providerCode && c.Model == model)
                .Select(c => new { c.SupportsVision, c.ProbeStatus })
                .FirstOrDefaultAsync(ct);

            return row is not null
                && (row.ProbeStatus == "ok" || row.ProbeStatus == "partial")
                && !row.SupportsVision;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Vision capability could not be read for {Provider}/{Model}.", providerCode, model);
            return false;
        }
    }

    private sealed record OpenCodeGoCapability(string Protocol, bool SupportsTools, string[] AcceptedEfforts);

    /// <summary>
    /// What the live check recorded for this OpenCode Go model: the protocol it is served on (chat,
    /// messages or responses) and whether it takes a tools array. Null when the check has not seen the
    /// model, which means chat-completions with tools, exactly as before the check existed.
    /// </summary>
    private async Task<OpenCodeGoCapability?> OpenCodeGoCapabilityAsync(string model, CancellationToken ct)
    {
        if (db is null) return null;
        try
        {
            var native = AssistantModelCatalog.NativeOpenCodeModel(model);
            var row = await db.AiProviderModelCapabilities.AsNoTracking()
                .Where(c => c.ProviderCode == OpenCodeProviderDefaults.ProviderCode && c.Model == native
                            && c.ProbeDetail != null && c.ProbeDetail.StartsWith(OpenCodeGoCatalog.LiveCheckMarker))
                .Select(c => new { c.SupportsTools, c.ProbeDetail, c.AllowedReasoningEffortsCsv })
                .FirstOrDefaultAsync(ct);
            return row is null
                ? null
                : new OpenCodeGoCapability(
                    OpenCodeGoCatalog.ProtocolOf(row.ProbeDetail),
                    row.SupportsTools,
                    OpenCodeGoCatalog.WithinVendorLimit(
                        native,
                        row.AllowedReasoningEffortsCsv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unreadable capability row must never take chat down: assume chat-completions with tools.
            logger.LogWarning(ex, "Could not read the OpenCode Go capability row for {Model}.", model);
            return null;
        }
    }

    private async Task<ResolvedAssistantProvider?> ResolveProviderAsync(string? providerCode, string? requestedModel, CancellationToken ct)
    {
        if (!AssistantModelCatalog.ClaudeApiEnabledForAssistants
            && string.Equals(providerCode?.Trim(), AssistantModelCatalog.AnthropicProviderCode, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(providerCode))
        {
            var defaultRow = await FirstCredentialedTextChatRowAsync(ct);
            if (defaultRow is not null)
            {
                var providerName = ProviderNameForDialect(defaultRow.Dialect);
                var provider = providerName is null
                    ? null
                    : providers.FirstOrDefault(p => p.Name.Equals(providerName, StringComparison.OrdinalIgnoreCase));
                if (provider is not null)
                {
                    return new ResolvedAssistantProvider(
                        provider,
                        defaultRow.Code,
                        ResolveModel(requestedModel, defaultRow.DefaultModel, provider.Name));
                }
            }

            if (hostEnvironment?.IsProduction() == true) return null;
            var fallbackMock = providers.FirstOrDefault(p => p.Name.Equals("mock", StringComparison.OrdinalIgnoreCase));
            return fallbackMock is null
                ? null
                : new ResolvedAssistantProvider(fallbackMock, fallbackMock.Name, ResolveModel(requestedModel, null, fallbackMock.Name));
        }

        var routeRow = await providerRegistry.FindByCodeAsync(providerCode, ct);

        // Any row on the Anthropic dialect would run on the Anthropic adapter. The paid API row may
        // not serve the assistants; the owner's two Claude Max subscription rows may (staff only,
        // enforced by the learner guard in the caller).
        if (!AssistantModelCatalog.ClaudeApiEnabledForAssistants
            && routeRow?.Dialect == AiProviderDialect.Anthropic
            && !AssistantModelCatalog.IsClaudeSubscriptionCode(routeRow.Code))
            return null;

        // A provider that does not participate in automatic selection is reached only through its own
        // active row. If the row is missing or inactive (a thread can stay pinned after an admin
        // disables it) the call is refused: it must never fall through to a same-named direct
        // provider, the OpenAI shims or the mock below.
        //
        // Two things are checked, because "does not auto-select" is now per-row state and a missing
        // row therefore carries no state at all:
        //   * MissingOrInactiveRequiresRow — the legacy explicit-only codes, where the ABSENCE of a
        //     row is itself the failure (a deleted row must not silently become the mock provider).
        //     Frozen now that the live rule is stored per row; it exists to preserve that behaviour,
        //     not as the primary mechanism.
        //   * ParticipatesInAutoSelection — the stored rule, for a row that exists but was switched
        //     off automatic selection or deactivated.
        if (routeRow is not { IsActive: true })
        {
            if (AiAssistantGateway.RequiredActiveRowCodes.Contains(providerCode ?? string.Empty))
                return null;
            if (routeRow is not null && !routeRow.ParticipatesInAutoSelection)
                return null;
        }

        if (routeRow is not null)
        {
            var preferredName = ProviderNameForDialect(routeRow.Dialect);
            if (preferredName is not null)
            {
                var provider = providers.FirstOrDefault(p => p.Name.Equals(preferredName, StringComparison.OrdinalIgnoreCase));
                if (provider is not null)
                {
                    return new ResolvedAssistantProvider(
                        provider,
                        routeRow.Code,
                        ResolveModel(requestedModel, routeRow.DefaultModel, provider.Name));
                }
            }
            return null;
        }

        var direct = providers.FirstOrDefault(p => p.Name.Equals(providerCode, StringComparison.OrdinalIgnoreCase));
        if (direct is not null)
        {
            return new ResolvedAssistantProvider(direct, providerCode, ResolveModel(requestedModel, null, direct.Name));
        }

        if (string.Equals(providerCode, "openai", StringComparison.OrdinalIgnoreCase)
            || string.Equals(providerCode, "openai-compatible", StringComparison.OrdinalIgnoreCase))
        {
            var openAiCompatible = providers.FirstOrDefault(p => p.Name.Equals("openai-compatible", StringComparison.OrdinalIgnoreCase));
            if (openAiCompatible is not null)
            {
                return new ResolvedAssistantProvider(openAiCompatible, providerCode, ResolveModel(requestedModel, null, openAiCompatible.Name));
            }

            var registryProvider = providers.FirstOrDefault(p => p.Name.Equals("registry", StringComparison.OrdinalIgnoreCase));
            var registryRow = await FirstCredentialedOpenAiCompatibleRowAsync(ct);
            if (registryProvider is not null && registryRow is not null)
            {
                var model = IsLegacyOpenAiModel(requestedModel) && !string.IsNullOrWhiteSpace(registryRow.DefaultModel)
                    ? registryRow.DefaultModel
                    : requestedModel;
                return new ResolvedAssistantProvider(
                    registryProvider,
                    registryRow.Code,
                    ResolveModel(model, registryRow.DefaultModel, registryProvider.Name));
            }
        }

        if (hostEnvironment?.IsProduction() == true) return null;
        var mock = providers.FirstOrDefault(p => p.Name.Equals("mock", StringComparison.OrdinalIgnoreCase));
        return mock is null
            ? null
            : new ResolvedAssistantProvider(mock, mock.Name, ResolveModel(requestedModel, null, mock.Name));
    }

    private static string? ProviderNameForDialect(AiProviderDialect dialect) => dialect switch
    {
        AiProviderDialect.Cloudflare => "cloudflare",
        AiProviderDialect.Anthropic => "anthropic",
        AiProviderDialect.Copilot => "copilot",
        AiProviderDialect.GeminiNative => "gemini-pronunciation-audio",
        AiProviderDialect.OpenAiCompatible => "registry",
        _ => null,
    };

    // "The first active row with a key" is an implicit pick, so it skips rows that may only be chosen
    // explicitly (AiProviderDefaultEligibility): the owner's Claude/Codex subscription sidecars (marker
    // key; activating one for Speaking grading must not put assistant traffic on the owner's Max quota)
    // and real-key explicit-only rows such as OpenCode.
    private async Task<AiProvider?> FirstCredentialedOpenAiCompatibleRowAsync(CancellationToken ct)
    {
        var rows = await providerRegistry.ListByCategoryAsync(AiProviderCategory.TextChat, ct);
        return rows.FirstOrDefault(row => row.IsActive
                                          && row.Dialect == AiProviderDialect.OpenAiCompatible
                                          && !string.IsNullOrWhiteSpace(row.EncryptedApiKey)
                                          && AiProviderDefaultEligibility.IsDefaultEligible(row));
    }

    private async Task<AiProvider?> FirstCredentialedTextChatRowAsync(CancellationToken ct)
    {
        var rows = await providerRegistry.ListByCategoryAsync(AiProviderCategory.TextChat, ct);
        return rows.FirstOrDefault(row => row.IsActive
                                          && !string.IsNullOrWhiteSpace(row.EncryptedApiKey)
                                          && (AssistantModelCatalog.ClaudeApiEnabledForAssistants
                                              || row.Dialect != AiProviderDialect.Anthropic)
                                          && AiProviderDefaultEligibility.IsDefaultEligible(row));
    }

    private static bool IsOpenCodeCode(string? providerCode)
        => string.Equals(providerCode?.Trim(), OpenCodeProviderDefaults.ProviderCode, StringComparison.OrdinalIgnoreCase);

    // ErrorCode quota_exhausted with a ".daily.deny" trace is the daily safety cap alone: the monthly
    // cap is checked first (AiQuotaService), so a monthly overrun traces ".monthly.deny" and stays refused.
    private static bool IsDailyCapOnlyDenial(AiQuotaDecision decision)
        => string.Equals(decision.ErrorCode, "quota_exhausted", StringComparison.Ordinal)
           && decision.PolicyTrace.EndsWith(".daily.deny", StringComparison.Ordinal);

    // For OpenCode an answer with neither text nor tool calls is a failed call (the learner would
    // otherwise get an empty bubble); other providers keep their existing behaviour.
    private static async Task<AiProviderCompletion> CompleteOnceAsync(
        IAiModelProvider provider, AiProviderRequest request, bool rejectEmpty, CancellationToken ct)
    {
        var result = await provider.CompleteAsync(request, ct);
        if (rejectEmpty && string.IsNullOrWhiteSpace(result.Text) && result.ToolCalls is not { Count: > 0 })
        {
            throw new EmptyCompletionException();
        }

        return result;
    }

    private sealed class EmptyCompletionException() : InvalidOperationException("Provider returned an empty completion.");

    /// <summary>
    /// <see cref="CompleteOnceAsync"/> with up to three bounded retries (2 s, 5 s, 10 s) on a transient
    /// provider answer: rate limited, overloaded or a server error. Only used for free OpenCode Go
    /// models. These are HTTP-status failures that arrive before any answer is produced, so a retry
    /// can never duplicate output; anything else (a bad request, an auth failure, an empty answer)
    /// fails immediately exactly as before.
    /// </summary>
    private static async Task<AiProviderCompletion> CompleteWithTransientRetryAsync(
        IAiModelProvider provider, AiProviderRequest request, bool rejectEmpty, bool retryTransient, CancellationToken ct)
    {
        int[] delaysMs = retryTransient ? [2000, 5000, 10000] : [];
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await CompleteOnceAsync(provider, request, rejectEmpty, ct);
            }
            catch (AiProviderHttpException ex) when (
                attempt < delaysMs.Length
                && !ct.IsCancellationRequested
                && ex.ErrorClass is AiProviderErrorClass.RateLimited or AiProviderErrorClass.Overloaded or AiProviderErrorClass.ServerError)
            {
                await Task.Delay(delaysMs[attempt], ct);
            }
        }
    }

    private static string ResolveModel(string? requestedModel, string? providerDefaultModel, string providerName)
    {
        if (!string.IsNullOrWhiteSpace(requestedModel)) return requestedModel;
        if (!string.IsNullOrWhiteSpace(providerDefaultModel)) return providerDefaultModel;
        return providerName.Equals("mock", StringComparison.OrdinalIgnoreCase) ? "mock" : string.Empty;
    }

    private static List<AiToolCall> ParseToolCalls(string toolCallsJson)
    {
        using var doc = JsonDocument.Parse(toolCallsJson);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("ToolCallsJson must be an array.");
        }

        var output = new List<AiToolCall>();
        foreach (var element in doc.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object) continue;
            var id = ReadString(element, "Id") ?? ReadString(element, "id") ?? Guid.NewGuid().ToString("N");
            var toolCode = ReadString(element, "ToolCode")
                           ?? ReadString(element, "toolCode")
                           ?? ReadString(element, "Name")
                           ?? ReadString(element, "name")
                           ?? ReadNestedString(element, "function", "name")
                           ?? string.Empty;
            if (string.IsNullOrWhiteSpace(toolCode))
            {
                throw new JsonException("ToolCallsJson contains a tool call without a tool name.");
            }

            var args = ReadString(element, "ArgsJson")
                       ?? ReadString(element, "argsJson")
                       ?? ReadString(element, "Arguments")
                       ?? ReadString(element, "arguments")
                       ?? ReadNestedString(element, "function", "arguments")
                       ?? "{}";
            output.Add(new AiToolCall
            {
                Id = id,
                ToolCode = toolCode,
                ArgsJson = string.IsNullOrWhiteSpace(args) ? "{}" : args,
            });
        }
        return output;
    }

    private static string? ReadString(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static string? ReadNestedString(JsonElement element, string objectPropertyName, string nestedPropertyName)
        => element.TryGetProperty(objectPropertyName, out var nested)
           && nested.ValueKind == JsonValueKind.Object
           && nested.TryGetProperty(nestedPropertyName, out var property)
           && property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static bool IsLegacyOpenAiModel(string? model)
        => !string.IsNullOrWhiteSpace(model)
           && (model.StartsWith("gpt-4", StringComparison.OrdinalIgnoreCase)
               || model.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase));

    private sealed record ResolvedAssistantProvider(IAiModelProvider Provider, string ProviderCode, string Model);
}

