using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.Ai;

namespace OetLearner.Api.Services.AiAssistant;

/// <summary>
/// Chatbot model picker catalogs. Claude (Anthropic API), UBAG (browser), Z.AI (GLM) and
/// OpenCode (inference gateway) are separate on purpose — a UBAG id must never be sent to
/// Anthropic, and a GLM id must never be sent to either. <c>claude_web</c> is a UBAG browser target,
/// not an Anthropic model.
/// <para>
/// OpenCode is per-thread only: <see cref="IsThreadSelectable"/> accepts it,
/// <see cref="IsSelectable"/> (also the admin default-model check) does not, so an OpenCode id can
/// never be saved as a feature-route default. Z.AI is in BOTH — it is the owner's directed default
/// for the learner and staff assistants, so it must be saveable as a default, and unlike OpenCode it
/// has no terms gate that argues for hiding it behind a per-thread pick.
/// </para>
/// </summary>
public static class AssistantModelCatalog
{
    public const string AnthropicProviderCode = "anthropic";
    public const string LearnerAssistantLabel = "Sami";

    /// <summary>
    /// The learner's model when no admin default is saved.
    ///
    /// <para>
    /// <b>This used to be a hardcoded pin.</b> Both the model and its provider were pinned in code
    /// (<c>deepseek-v4.1-flash</c> on <c>opencode</c>), so nothing in the database, the environment
    /// or any admin screen could change the chatbot every real learner uses. It is now a DEFAULT
    /// rather than a pin: an admin default saved through <c>/admin/ai-assistant/config</c> wins, and
    /// this is only the fallback.
    /// </para>
    ///
    /// <para>
    /// The value moved to <c>glm-5.3-flash</c> on Z.AI (owner directive 2026-10-09). It is the
    /// multimodal model: the assistant sends image and document attachments and several tools emit
    /// strict JSON, and the text-only <c>glm-5.3</c> cannot serve an image-bearing turn.
    /// </para>
    /// </summary>
    public const string LearnerDefaultModel = ZaiProviderDefaults.DefaultModel;

    /// <summary>
    /// The learner's provider when no admin default is saved. Derived from the model rather than
    /// written out, so the two cannot drift.
    /// </summary>
    public static string LearnerDefaultProviderCode
        => ProviderCodeForModel(LearnerDefaultModel) ?? ZaiProviderDefaults.ProviderCode;


    public static readonly string[] ClaudeApiModels =
        CoreAiProviderSeeder.AnthropicAllowedModelsCsv.Split(',');

    public static readonly string[] ClaudeEfforts = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>
    /// Owner decision (12 Oct 2026): Sami must NEVER reach Claude through the paid Anthropic API. This
    /// closes the API row (<see cref="AnthropicProviderCode"/>) for the assistants: not offered, not
    /// accepted as a default or a pin, not a failover hop, and refused by the gateway if a stale route
    /// still names it. Claude for STAFF Sami comes from the owner's Claude Max subscription instead
    /// (<see cref="ClaudeSubscriptionProviderCode"/>).
    /// </summary>
    public static bool ClaudeApiEnabledForAssistants => false;

    /// <summary>
    /// The owner's Claude Max subscription accounts, reached through the existing subscription
    /// sidecars (owner decision 12 Oct 2026: "use that same account"; no new sidecar). Staff Sami
    /// (admin and tutor) only; a candidate is never served by Claude. ONE Max account (15 Dec 2026): the second
    /// account code below is retired and kept only so a previously stored choice still reads as a Max code.
    /// </summary>
    public const string ClaudeSubscriptionProviderCode = "writing-claude-sub";
    public const string ClaudeSubscriptionProviderCode2 = "writing-claude-sub-2";
    public static bool ClaudeSubscriptionEnabledForStaff => true;

    public static bool IsClaudeSubscriptionCode(string? providerCode)
        => !string.IsNullOrWhiteSpace(providerCode)
           && (string.Equals(providerCode.Trim(), ClaudeSubscriptionProviderCode, StringComparison.OrdinalIgnoreCase)
               || string.Equals(providerCode.Trim(), ClaudeSubscriptionProviderCode2, StringComparison.OrdinalIgnoreCase));

    // Persist the atomic model/effort preference in the existing thread override.
    // Only the native model ID is ever sent to Anthropic.
    public static string NativeClaudeModel(string model) => model.Split("|effort=", 2, StringSplitOptions.None)[0];
    public static string? ClaudeEffort(string? model)
        => model?.Split("|effort=", 2, StringSplitOptions.None) is { Length: 2 } parts ? parts[1] : null;

    private static readonly HashSet<string> ClaudeApiModelSet = new(ClaudeApiModels, StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> UbagModelSet = new(
        UbagProviderRouteDefaults.AllowedModelsCsv
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
        StringComparer.Ordinal);

    private static volatile string[] _dynamicUbagModels = Array.Empty<string>();

    public static void SetDynamicUbagModels(IEnumerable<string>? models)
    {
        _dynamicUbagModels = (models ?? Array.Empty<string>())
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<string> UbagModels
    {
        get
        {
            var dynamic = _dynamicUbagModels;
            if (dynamic.Length > 0)
                return dynamic.OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToArray();
            return UbagModelSet.OrderBy(m => m, StringComparer.OrdinalIgnoreCase).ToArray();
        }
    }

    private static readonly HashSet<string> OpenCodeModelSet = new(
        OpenCodeProviderDefaults.CuratedChatModels,
        StringComparer.Ordinal);

    public static IReadOnlyList<string> OpenCodeModels { get; } = OpenCodeProviderDefaults.CuratedChatModels;

    /// <summary>
    /// Z.AI models offered to the assistants. Free-to-call ids are labelled in the picker
    /// (<see cref="ZaiProviderDefaults.IsFreeModel"/>) but never made a default: a vendor's free
    /// tier is the first thing it changes, and the learner chatbot must not depend on that.
    /// </summary>
    public static IReadOnlyList<string> ZaiModels { get; } = ZaiProviderDefaults.CuratedChatModels;

    private static readonly HashSet<string> ZaiModelSet = new(ZaiProviderDefaults.CuratedChatModels, StringComparer.OrdinalIgnoreCase);

    public const string LearnerClaudeModel = "claude-haiku-5-5";
    /// <summary>Owner-approved learner choices; staff catalog additions do not widen this list.</summary>
    // The extra ids are admin-editable (Admin > Settings > All backend tunables); the UBAG ids stay the startup snapshot,
    // exactly as before, so a live UBAG sync can never widen what a candidate may pick.
    private static readonly string[] LearnerUbagSnapshot = UbagModels.ToArray();

    public static IReadOnlyList<string> LearnerModels =>
        new[] { LearnerDefaultModel }
            .Concat(OetLearner.Api.Services.TunableConfig.Tunables.AiAssistantLearnerExtraModels.Value)
            .Concat(LearnerUbagSnapshot)
            .ToArray();

    /// <summary>
    /// The only non-Claude models the staff Sami selector offers (owner decision 8, 11 Oct 2026:
    /// OpenAI, Gemini, GLM-5.3-Flash, Claude). Every other adapter stays built and reachable per
    /// thread, it is simply not offered, so an experiment never clutters the active configuration.
    /// </summary>
    public static readonly string[] StaffSamiNonClaudeModels =
    [
        "chatgpt_web|GPT-6",
        "gemini_web|3.8 Flash High",
        "gemini_web|4 Argon Low",
        ZaiProviderDefaults.DefaultModel,
    ];

    /// <summary>True when a model belongs to one of the four families the staff selector offers.</summary>
    public static bool IsStaffSamiModel(string? model) =>
        !string.IsNullOrWhiteSpace(model)
        && ((ClaudeSubscriptionEnabledForStaff && IsClaudeApiModel(model))
            || IsOpenCodeGoModel(model)
            || StaffSamiNonClaudeModels.Contains(model.Trim(), StringComparer.Ordinal));

    /// <summary>Plain-language label for the config selector; unknown ids show as themselves.</summary>
    public static string SamiModelLabel(string model)
    {
        if (string.Equals(model, "chatgpt_web|GPT-6", StringComparison.Ordinal)) return "OpenAI (ChatGPT): GPT-6";
        if (string.Equals(model, "gemini_web|3.8 Flash High", StringComparison.Ordinal)) return "Google Gemini: 3.8 Flash High";
        if (string.Equals(model, "gemini_web|4 Argon Low", StringComparison.Ordinal)) return "Google Gemini: 4 Argon (Low thinking)";
        if (string.Equals(model, "gemini_web|4 Argon Low", StringComparison.Ordinal)) return "Google Gemini: 4 Argon (Low thinking)";
        if (string.Equals(model, ZaiProviderDefaults.DefaultModel, StringComparison.OrdinalIgnoreCase)) return "GLM-5.3-Flash (Z.AI)";
        if (IsClaudeApiModel(model)) return $"Claude: {NativeClaudeModel(model)}";
        if (IsOpenCodeGoModel(model))
        {
            // Free preview and Contributor-tier models let the provider train on what is sent; say so
            // wherever an admin picks one, since the same list now feeds tutors and candidates.
            var native = NativeOpenCodeModel(model);
            var trains = OpenCodeGoCatalog.IsFree(native) || OpenCodeGoCatalog.IsContributorTier(native);
            return $"{OpenCodeGoCatalog.LabelFor(native)} · OpenCode Go{(trains ? " · may train on data" : string.Empty)}";
        }
        return model;
    }

    public static bool IsClaudeApiModel(string? model) =>
        !string.IsNullOrWhiteSpace(model)
        && ClaudeApiModelSet.Contains(NativeClaudeModel(model.Trim()))
        && (ClaudeEffort(model.Trim()) is not { } effort || ClaudeEfforts.Contains(effort, StringComparer.Ordinal));

    public static bool IsUbagModel(string? model) =>
        !string.IsNullOrWhiteSpace(model)
        && (UbagModelSet.Contains(model.Trim())
            || _dynamicUbagModels.Contains(model.Trim(), StringComparer.Ordinal));

    public static bool IsOpenCodeModel(string? model) =>
        !string.IsNullOrWhiteSpace(model) && OpenCodeModelSet.Contains(model.Trim());

    /// <summary>
    /// True only when the OpenCode gateway is what actually SERVES this id. <see cref="IsOpenCodeModel"/>
    /// is list membership, and <c>glm-5.3-flash</c> / <c>glm-5.3</c> are on the OpenCode list AND the
    /// Z.AI list; <see cref="ProviderCodeForModel"/> gives Z.AI the win. Any rule about OpenCode (who may
    /// pick it, whether its row must be on) must use this, or it fires on the owner's Z.AI default.
    /// </summary>
    public static bool IsServedByOpenCode(string? model) =>
        string.Equals(ProviderCodeForModel(model), OpenCodeProviderDefaults.ProviderCode, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Prefix of an OpenCode Go model chosen from the admin picker (<c>opencode|kimi-k3</c>, with an
    /// optional <c>|effort=high</c>). Qualified because several GLM ids also exist on Z.AI, which serves
    /// the bare id; the prefix is what says "through the OpenCode Go subscription". Admin only.
    /// </summary>
    public const string OpenCodeModelPrefix = "opencode|";

    /// <summary>The gateway's own model id: the prefix and any effort suffix removed.</summary>
    public static string NativeOpenCodeModel(string model)
    {
        var native = model.Split("|effort=", 2, StringSplitOptions.None)[0].Trim();
        return native.StartsWith(OpenCodeModelPrefix, StringComparison.Ordinal) ? native[OpenCodeModelPrefix.Length..] : native;
    }

    /// <summary>The reasoning effort carried by a model id (<c>|effort=</c>), or null.</summary>
    public static string? ModelEffort(string? model) => ClaudeEffort(model);

    /// <summary>A qualified OpenCode Go id whose model is on the Go list and whose effort (if any) is valid for it.</summary>
    public static bool IsOpenCodeGoModel(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return false;
        var trimmed = model.Trim();
        if (!trimmed.StartsWith(OpenCodeModelPrefix, StringComparison.Ordinal)) return false;
        // What is OFFERED is whatever the live check verified on the owner's key, so the id is only
        // shape-checked here; an id the gateway does not serve is refused by the row's allow-list and by
        // the provider itself. The effort must be one of the values the check tries.
        var native = NativeOpenCodeModel(trimmed);
        if (!OpenCodeGoCatalog.IsPlausibleModelId(native)) return false;
        var effort = ModelEffort(trimmed);
        return effort is null || OpenCodeGoCatalog.EffortLadder.Contains(effort, StringComparer.Ordinal);
    }

    /// <summary>The reasoning efforts an admin may choose for this model; empty = no effort control.</summary>
    public static string[] EffortsFor(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return [];
        var trimmed = model.Trim();
        if (trimmed.StartsWith(OpenCodeModelPrefix, StringComparison.Ordinal))
            return OpenCodeModelSet.Contains(NativeOpenCodeModel(trimmed))
                ? OpenCodeProviderDefaults.ReasoningEfforts(NativeOpenCodeModel(trimmed))
                : [];
        return IsClaudeApiModel(trimmed) ? ClaudeEfforts : [];
    }

    public static bool IsZaiModel(string? model) =>
        !string.IsNullOrWhiteSpace(model) && ZaiModelSet.Contains(model.Trim());

    /// <summary>Claude + UBAG + Z.AI. Used by the admin default-model save.</summary>
    public static bool IsSelectable(string? model) =>
        (ClaudeSubscriptionEnabledForStaff && IsClaudeApiModel(model)) || IsUbagModel(model) || IsZaiModel(model)
        || IsOpenCodeGoModel(model);

/// <summary>
    /// Models any staff or learner conversation may be pinned to: everything the picker offers
    /// (Claude API, UBAG, Z.AI) plus the OpenCode gateway.
    ///
    /// <para>
    /// <b>This MUST stay the union of what <c>GET /models</c> offers.</b> A previous version listed
    /// only Z.AI and OpenCode while the picker still listed Claude and UBAG, so selecting
    /// <c>claude-sonnet-5</c> or any <c>chatgpt_web|…</c> model failed with
    /// <c>ai_assistant_model_unknown</c> and the UI showed "Failed to change model" — a validator that
    /// disagrees with the control above it. Deriving this from <see cref="IsSelectable"/> is what
    /// keeps the two in step: the picker can only offer a subset of
    /// <see cref="IsSelectable"/> plus OpenCode.
    /// </para>
    /// </summary>
    public static bool IsThreadSelectable(string? model)
        => IsSelectable(model) || IsOpenCodeModel(model);

    /// <summary>What a LEARNER may be offered. Kept separate from <see cref="IsThreadSelectable"/>
    /// so widening the staff picker can never quietly widen the learner's entitlement.</summary>
    public static bool IsLearnerSelectable(string? model)
        // Owner decision (12 Oct 2026): Claude is staff-only, never a candidate model.
        => !string.IsNullOrWhiteSpace(model)
            && !IsClaudeApiModel(model)
            && LearnerModels.Contains(model.Trim(), StringComparer.OrdinalIgnoreCase);

    public static string? ProviderCodeForModel(string? model)
    {
        // A Claude model id is served by the Claude Max subscription route, never the paid API row.
        if (IsClaudeApiModel(model)) return ClaudeSubscriptionProviderCode;
        if (IsOpenCodeGoModel(model)) return OpenCodeProviderDefaults.ProviderCode;
        if (IsUbagModel(model)) return UbagProviderRouteDefaults.ProviderCode;
        // Z.AI before OpenCode: several GLM ids are offered by BOTH vendors, and Z.AI is the owner's
        // directed provider, so it wins the mapping and the OpenCode gateway keeps only its
        // deepseek id in practice.
        if (IsZaiModel(model)) return ZaiProviderDefaults.ProviderCode;
        if (IsOpenCodeModel(model)) return OpenCodeProviderDefaults.ProviderCode;
        return null;
    }

    /// <summary>Display label for a picker group.</summary>
    public static string ProviderLabelFor(string? providerCode) => providerCode switch
    {
        AnthropicProviderCode => "Claude (API)",
        ClaudeSubscriptionProviderCode => "Claude (Max subscription)",
        ZaiProviderDefaults.ProviderCode => "Z.AI (GLM)",
        OpenCodeProviderDefaults.ProviderCode => "OpenCode Go (subscription)",
        _ when string.Equals(providerCode, UbagProviderRouteDefaults.ProviderCode, StringComparison.OrdinalIgnoreCase) => "UBAG (browser)",
        _ => providerCode ?? "Unknown",
    };
}
