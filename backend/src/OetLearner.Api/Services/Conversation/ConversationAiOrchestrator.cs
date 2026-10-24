using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Conversation;

public interface IConversationAiOrchestrator
{
    Task<ConversationAiReply> GenerateOpeningAsync(ConversationAiContext context, CancellationToken ct);
    Task<ConversationAiReply> GenerateReplyAsync(ConversationAiContext context, CancellationToken ct);
    Task<ConversationAiEvaluation> EvaluateAsync(ConversationAiContext context, CancellationToken ct);
}

public sealed record ConversationAiContext(
    string SessionId, string UserId, string? AuthAccountId, string? TenantId,
    ExamProfession Profession, string TaskTypeCode, string ScenarioJson, string TranscriptJson,
    int TurnIndex, int ElapsedSeconds, int RemainingSeconds, string? CandidateCountry);

public sealed record ConversationAiReply(
    string Text, string? EmotionHint, bool ShouldEnd,
    IReadOnlyList<string> AppliedRuleIds, string RulebookVersion,
    string? ProviderName = null, string? ModelName = null,
    string? UsageRecordId = null, int LatencyMs = 0,
    decimal EstimatedCostUsd = 0m, int RetryCount = 0,
    int PromptTokens = 0, int CompletionTokens = 0);

public sealed record ConversationAiCriterion(
    string Id, double Score06, string Evidence, IReadOnlyList<string> Quotes);

public sealed record ConversationAiAnnotation(
    int TurnNumber, string Type, string Category, string RuleId, string Evidence, string? Suggestion);

public sealed record ConversationAiEvaluation(
    IReadOnlyList<ConversationAiCriterion> Criteria,
    IReadOnlyList<ConversationAiAnnotation> TurnAnnotations,
    IReadOnlyList<string> Strengths, IReadOnlyList<string> Improvements,
    IReadOnlyList<string> SuggestedPractice, IReadOnlyList<string> AppliedRuleIds,
    string? Advisory, string RulebookVersion);

public sealed class ConversationAiOrchestrator(
    IAiGatewayService gateway,
    IConversationOptionsProvider optionsProvider,
    ILogger<ConversationAiOrchestrator> logger,
    IServiceScopeFactory? scopeFactory = null,
    IOptions<TypeSafeOptions>? typeSafeOptions = null) : IConversationAiOrchestrator
{
    // Hard bound on one background advisory (the Jev client itself times out at 10 s per attempt).
    private static TimeSpan JevAdvisoryBudget => TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.SpeakingConversationAdvisorySeconds.Value);

    private Task<ConversationOptions> OptionsAsync(CancellationToken ct) => optionsProvider.GetAsync(ct);

    public Task<ConversationAiReply> GenerateOpeningAsync(ConversationAiContext ctx, CancellationToken ct)
        => GenerateReplyInternalAsync(ctx, AiTaskMode.GenerateConversationOpening, AiFeatureCodes.ConversationOpening, ct);

    public Task<ConversationAiReply> GenerateReplyAsync(ConversationAiContext ctx, CancellationToken ct)
        => GenerateReplyInternalAsync(ctx, AiTaskMode.GenerateConversationReply, AiFeatureCodes.ConversationReply, ct);

    private async Task<ConversationAiReply> GenerateReplyInternalAsync(
        ConversationAiContext ctx, AiTaskMode task, string featureCode, CancellationToken ct)
    {
        // Read once per call so the system prompt and the user message agree on where the session details are.
        var detailsInUserMessage = OetLearner.Api.Services.TunableConfig.Tunables.ConversationContextInUserMessage;
        var grounding = new AiGroundingContext
        {
            Kind = RuleKind.Conversation,
            Profession = ctx.Profession,
            Task = task,
            CandidateCountry = ctx.CandidateCountry,
            ConversationScenarioJson = ctx.ScenarioJson,
            ConversationTranscriptJson = ctx.TranscriptJson,
            ConversationTaskTypeCode = ctx.TaskTypeCode,
            ConversationTurnIndex = ctx.TurnIndex,
            ConversationElapsedSeconds = ctx.ElapsedSeconds,
            ConversationRemainingSeconds = ctx.RemainingSeconds,
            ConversationContextInUserMessage = detailsInUserMessage,
        };
        var prompt = gateway.BuildGroundedPrompt(grounding);
        var options = await OptionsAsync(ct);

        // Jev conversation advisory (Phase-2; TypeSafe:ConversationAdvisoryEnabled,
        // default OFF). Judges the LEARNER's latest turn; the signal is only logged,
        // so it runs OFF the turn path (the v1.1 turn latency SLA includes this
        // method) in its own DI scope (the request scope's DbContext is not
        // thread-safe). Flag off = no task, no scope, zero Jev calls.
        if (task == AiTaskMode.GenerateConversationReply
            && !string.IsNullOrWhiteSpace(ctx.TranscriptJson)
            && scopeFactory is { } factory
            && typeSafeOptions?.Value is { Enabled: true, ConversationAdvisoryEnabled: true })
        {
            var (transcriptJson, turnIndex, userId) = (ctx.TranscriptJson, ctx.TurnIndex, ctx.UserId);
            _ = Task.Run(() => AssessJevAdvisoryAsync(factory, transcriptJson, turnIndex, userId));
        }

        var instruction = task == AiTaskMode.GenerateConversationOpening
            ? "Produce the AI partner's first spoken utterance in role. 1–3 sentences. Respond strictly in JSON."
            : $"Produce the AI partner's next in-role reply. Turn: {ctx.TurnIndex}, elapsed {ctx.ElapsedSeconds}s, remaining {ctx.RemainingSeconds}s. 1–3 sentences. Transcript entries marked interrupted:true mean the learner started speaking before you finished that utterance — react naturally to having been cut off; do not repeat your whole line. Respond strictly in JSON.";
        var result = await gateway.CompleteAsync(new AiGatewayRequest
        {
            Prompt = prompt,
            UserInput = detailsInUserMessage ? WithSessionDetails(grounding, instruction) : instruction,
            UserId = ctx.UserId,
            AuthAccountId = ctx.AuthAccountId,
            TenantId = ctx.TenantId,
            FeatureCode = featureCode,
            Model = ResolveReplyModel(options),
            Temperature = options.ReplyTemperature,
            MaxTokens = OetLearner.Api.Services.TunableConfig.Tunables.SpeakingConversationReplyMaxTokens.Value,
            PromptTemplateId = task.ToString(),
        }, ct);

        var (text, emotion, shouldEnd, rules) = ParseReply(result.Completion, prompt.Metadata.AppliedRuleIds);
        if (string.IsNullOrWhiteSpace(text))
            text = task == AiTaskMode.GenerateConversationOpening
                ? "Hello. How can I help you today?"
                : "Could you tell me a little more about that, please?";
        return new ConversationAiReply(
            text,
            emotion,
            shouldEnd,
            rules,
            result.RulebookVersion,
            result.ResolvedProvider,
            result.ResolvedModel,
            result.UsageRecordId,
            result.LatencyMs,
            result.EstimatedCostUsd,
            result.RetryCount,
            result.Usage?.PromptTokens ?? 0,
            result.Usage?.CompletionTokens ?? 0);
    }

    /// <summary>Fire-and-forget body: never throws, never touches the caller's scope.</summary>
    private async Task AssessJevAdvisoryAsync(
        IServiceScopeFactory factory, string transcriptJson, int turnIndex, string userId)
    {
        try
        {
            using var budget = new CancellationTokenSource(JevAdvisoryBudget);
            using var scope = factory.CreateScope();
            var advisor = scope.ServiceProvider.GetService<OetLearner.Api.Services.Ai.TypeSafe.IJevConversationAdvisor>();
            if (advisor is null) return;

            var signal = await advisor.AssessLatestTurnAsync(transcriptJson, turnIndex, userId, budget.Token);
            if (signal is { } s)
            {
                logger.LogInformation(
                    "Jev conversation advisory turn {Turn} user {UserId}: inRole={InRole:F2} appropriate={Appropriate:F2} unsafe={Unsafe:F2}.",
                    turnIndex, userId, s.StaysInRole, s.ClinicallyAppropriate, s.UnsafeContent);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Jev conversation advisory failed for turn {Turn}; conversation unaffected.", turnIndex);
        }
    }

    public async Task<ConversationAiEvaluation> EvaluateAsync(ConversationAiContext ctx, CancellationToken ct)
    {
        // Read once per call so the system prompt and the user message agree on where the session details are.
        var detailsInUserMessage = OetLearner.Api.Services.TunableConfig.Tunables.ConversationContextInUserMessage;
        var grounding = new AiGroundingContext
        {
            Kind = RuleKind.Conversation,
            Profession = ctx.Profession,
            Task = AiTaskMode.EvaluateConversation,
            CandidateCountry = ctx.CandidateCountry,
            ConversationScenarioJson = ctx.ScenarioJson,
            ConversationTranscriptJson = ctx.TranscriptJson,
            ConversationTaskTypeCode = ctx.TaskTypeCode,
            ConversationTurnIndex = ctx.TurnIndex,
            ConversationElapsedSeconds = ctx.ElapsedSeconds,
            ConversationContextInUserMessage = detailsInUserMessage,
        };
        var prompt = gateway.BuildGroundedPrompt(grounding);
        var options = await OptionsAsync(ct);
        // "above" stays true in both layouts: the session details come before this line in the system prompt or in the user message.
        var instruction = "Evaluate the transcript above strictly in the reply format. Learner entries marked interrupted:true cut the AI partner off mid-utterance — factor repeated interruptions into appropriateness, and where present add an improvement advising the candidate to let the other speaker finish before responding.";
        var result = await gateway.CompleteAsync(new AiGatewayRequest
        {
            Prompt = prompt,
            UserInput = detailsInUserMessage ? WithSessionDetails(grounding, instruction) : instruction,
            UserId = ctx.UserId,
            AuthAccountId = ctx.AuthAccountId,
            TenantId = ctx.TenantId,
            FeatureCode = AiFeatureCodes.ConversationEvaluation,
            Model = string.IsNullOrWhiteSpace(options.EvaluationModel) ? "claude-sonnet-5" : options.EvaluationModel,
            Temperature = options.EvaluationTemperature,
            MaxTokens = OetLearner.Api.Services.TunableConfig.Tunables.SpeakingConversationEvalMaxTokens.Value,
            PromptTemplateId = "EvaluateConversation",
        }, ct);

        return ParseEvaluation(result.Completion, prompt.Metadata.AppliedRuleIds, result.RulebookVersion);
    }

    /// <summary>The session details (scenario, turn, timers, transcript), exactly as the system prompt carries them in the default
    /// layout, as a delimited block ahead of the instruction (conversation.prompt_context_placement = user).</summary>
    private static string WithSessionDetails(AiGroundingContext grounding, string instruction)
        => RulebookPromptBuilder.RenderConversationContext(grounding) + "---" + Environment.NewLine + instruction;

    private static string ResolveReplyModel(ConversationOptions options)
    {
        // Opening and reply turns both run on Sonnet 5.0 (owner directive
        // 2026-07-01); admins can still override via ConversationOptions.ReplyModel.
        return string.IsNullOrWhiteSpace(options.ReplyModel) ? "claude-sonnet-5" : options.ReplyModel;
    }

    private (string text, string? emotion, bool shouldEnd, IReadOnlyList<string> rules) ParseReply(
        string completion, IReadOnlyList<string> allowedRules)
    {
        try
        {
            var body = ExtractJson(completion);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var text = root.TryGetProperty("text", out var t) ? (t.GetString() ?? "").Trim() : "";
            var emotion = root.TryGetProperty("emotionHint", out var e) ? e.GetString() : null;
            var shouldEnd = root.TryGetProperty("shouldEnd", out var se) && se.ValueKind == JsonValueKind.True;
            var rules = ExtractStringArray(root, "appliedRuleIds")
                .Where(id => allowedRules.Contains(id, StringComparer.OrdinalIgnoreCase))
                .ToArray();
            return (text, emotion, shouldEnd, rules);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to parse AI reply; using plain text.");
            return (completion.Trim(), null, false, Array.Empty<string>());
        }
    }

    private ConversationAiEvaluation ParseEvaluation(string completion, IReadOnlyList<string> allowedRules, string rulebookVersion)
    {
        try
        {
            var body = ExtractJson(completion);
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;

            var criteria = new List<ConversationAiCriterion>();
            if (root.TryGetProperty("criteria", out var cs) && cs.ValueKind == JsonValueKind.Array)
            {
                foreach (var c in cs.EnumerateArray())
                {
                    var id = c.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                    var score = c.TryGetProperty("score06", out var sEl) && sEl.ValueKind == JsonValueKind.Number ? sEl.GetDouble() : 0.0;
                    var evidence = c.TryGetProperty("evidence", out var evEl) ? (evEl.GetString() ?? "") : "";
                    var quotes = ExtractStringArray(c, "quotes");
                    criteria.Add(new ConversationAiCriterion(id, Math.Clamp(score, 0, 6), evidence, quotes));
                }
            }
            foreach (var need in new[] { "intelligibility", "fluency", "appropriateness", "grammar_expression" })
                if (!criteria.Any(x => string.Equals(x.Id, need, StringComparison.OrdinalIgnoreCase)))
                    criteria.Add(new ConversationAiCriterion(need, 0, "no evidence", Array.Empty<string>()));

            var annotations = new List<ConversationAiAnnotation>();
            if (root.TryGetProperty("turnAnnotations", out var tas) && tas.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in tas.EnumerateArray())
                {
                    var turnNumber = a.TryGetProperty("turnNumber", out var tn) && tn.ValueKind == JsonValueKind.Number ? tn.GetInt32() : 0;
                    var type = a.TryGetProperty("type", out var ty) ? (ty.GetString() ?? "improvement") : "improvement";
                    var category = a.TryGetProperty("category", out var cat) ? (cat.GetString() ?? "general") : "general";
                    var ruleId = a.TryGetProperty("ruleId", out var r) ? (r.GetString() ?? "") : "";
                    var evidence = a.TryGetProperty("evidence", out var ev) ? (ev.GetString() ?? "") : "";
                    var suggestion = a.TryGetProperty("suggestion", out var sg) ? sg.GetString() : null;
                    if (!string.IsNullOrEmpty(ruleId) && !allowedRules.Contains(ruleId, StringComparer.OrdinalIgnoreCase))
                        continue;
                    annotations.Add(new ConversationAiAnnotation(turnNumber, type, category, ruleId, evidence, suggestion));
                }
            }

            return new ConversationAiEvaluation(
                criteria, annotations,
                ExtractStringArray(root, "strengths"),
                ExtractStringArray(root, "improvements"),
                ExtractStringArray(root, "suggestedPractice"),
                ExtractStringArray(root, "appliedRuleIds")
                    .Where(id => allowedRules.Contains(id, StringComparer.OrdinalIgnoreCase)).ToArray(),
                root.TryGetProperty("advisory", out var adv) ? adv.GetString() : "AI-generated — advisory only.",
                rulebookVersion);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to parse evaluation; returning minimum.");
            return new ConversationAiEvaluation(
                new[]
                {
                    new ConversationAiCriterion("intelligibility", 0, "parse error", Array.Empty<string>()),
                    new ConversationAiCriterion("fluency", 0, "parse error", Array.Empty<string>()),
                    new ConversationAiCriterion("appropriateness", 0, "parse error", Array.Empty<string>()),
                    new ConversationAiCriterion("grammar_expression", 0, "parse error", Array.Empty<string>()),
                },
                Array.Empty<ConversationAiAnnotation>(),
                Array.Empty<string>(),
                new[] { "AI evaluator could not parse the response. Please try again." },
                Array.Empty<string>(), Array.Empty<string>(),
                "AI-generated — parse error, scores set to 0.", rulebookVersion);
        }
    }

    private static string[] ExtractStringArray(JsonElement parent, string propertyName)
    {
        if (!parent.TryGetProperty(propertyName, out var el) || el.ValueKind != JsonValueKind.Array)
            return Array.Empty<string>();
        var list = new List<string>();
        foreach (var item in el.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String)
            {
                var s = item.GetString();
                if (!string.IsNullOrWhiteSpace(s)) list.Add(s);
            }
        return list.ToArray();
    }

    private static string ExtractJson(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "{}";
        var s = raw.Trim();
        if (s.StartsWith("```"))
        {
            var first = s.IndexOf('\n');
            if (first > 0) s = s[(first + 1)..];
            var last = s.LastIndexOf("```", StringComparison.Ordinal);
            if (last > 0) s = s[..last];
        }
        var open = s.IndexOf('{');
        var close = s.LastIndexOf('}');
        if (open >= 0 && close > open) return s.Substring(open, close - open + 1);
        return s;
    }
}
