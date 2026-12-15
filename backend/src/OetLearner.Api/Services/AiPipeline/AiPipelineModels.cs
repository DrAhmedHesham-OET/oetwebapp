using System.Text.Json;
using System.Text.Json.Serialization;

namespace OetLearner.Api.Services.AiPipeline;

/// <summary>Stage keys of the AI Pipeline Control Center. The first four are also AI feature codes.</summary>
public static class AiPipelineStageKeys
{
    public const string WritingGrade = "writing.grade";
    public const string WritingReview = "writing.grade.review";
    public const string SpeakingGrade = "speaking.grade";
    public const string SpeakingReview = "speaking.grade.review";
    public const string LiveVoice = "speaking.live_voice";

    public static readonly IReadOnlyList<string> All =
        [WritingGrade, WritingReview, SpeakingGrade, SpeakingReview, LiveVoice];

    public static bool IsKnown(string? key) => key is not null && All.Contains(key);

    /// <summary>Grading stages can never be switched off as a whole; reviewers can.</summary>
    public static bool IsGrading(string key) => key is WritingGrade or SpeakingGrade;

    public static bool IsReviewer(string key) => key is WritingReview or SpeakingReview;

    /// <summary>Stages whose provider choices are real AiProvider rows (live voice uses its own provider keys).</summary>
    public static bool UsesProviderRegistry(string key) => key != LiveVoice;

    public static string Label(string key) => key switch
    {
        WritingGrade => "Writing grading",
        WritingReview => "Writing reviewer",
        SpeakingGrade => "Speaking grading",
        SpeakingReview => "Speaking reviewer",
        LiveVoice => "Speaking live voice",
        _ => key,
    };
}

/// <summary>One step of a stage, in priority order. Provider is an AiProvider.Code (live voice: openai | gemini).</summary>
public sealed record AiPipelineHop(
    string Provider,
    string? Model,
    bool Enabled,
    int Attempts,
    int BudgetSeconds,
    /// <param name="Effort">The reasoning effort of a GRADING stage, saved once for the whole stage (owner
    /// directive 2026-10-21). Null = the default depth ("high"). Every hop of a grading stage runs at the SAME
    /// effort, so a candidate is never graded at a different depth depending on which route served the run: the
    /// paid API hop and the Claude Max sidecar hop both use it.</param>
    string? Effort = null);

/// <summary>The reasoning efforts a Claude 5 / OpenAI-style reasoning model accepts. A grading stage runs
/// every hop at ONE of them (owner directive 2026-10-21).</summary>
public static class AiPipelineEffort
{
    /// <summary>The proven-working depth (owner directive 2026-10-10) and the fallback the Claude Max
    /// sidecar uses when the configured effort answers nothing.</summary>
    public static string Default => OetLearner.Api.Services.TunableConfig.Tunables.AiGradingEffortFallback.Value;

    public static readonly IReadOnlyList<string> Allowed = ["low", "medium", "high", "xhigh", "max"];

    /// <summary>Normalises an owner-entered effort. Null/blank -> null (the default applies). An unknown
    /// value -> null, so an unusable string is never sent to a provider; the save path rejects it earlier
    /// with a clear error.</summary>
    public static string? Normalise(string? value)
    {
        var text = (value ?? string.Empty).Trim().ToLowerInvariant();
        return Allowed.Contains(text) ? text : null;
    }

    /// <summary>True when the value is an effort a provider accepts.</summary>
    public static bool IsValid(string? value) => Normalise(value) is not null;
}

/// <summary>Where a resolved configuration came from. Only the first setup may come from the built-in default.</summary>
public enum AiPipelineSource
{
    /// <summary>The saved row (the normal case).</summary>
    Saved,
    /// <summary>The last version this process read successfully (the database could not be read now).</summary>
    LastKnownGood,
    /// <summary>No row has ever been saved and nothing was read before: first setup.</summary>
    InitialDefault,
}

public sealed record AiPipelineStageConfig(
    string StageKey,
    bool StageEnabled,
    int Version,
    IReadOnlyList<AiPipelineHop> Hops,
    AiPipelineSource Source);

/// <summary>A hop that passed the run-start checks (enabled, provider row active and credentialed).</summary>
public sealed record AiPipelineResolvedHop(
    int Index,
    string Provider,
    string Model,
    int Attempts,
    int BudgetSeconds,
    /// <param name="Effort">The effort this hop runs at. For a grading stage it is the SAME value on every hop
    /// of the stage (see <see cref="AiPipelineEffort"/>), so the depth never depends on which route served the
    /// run. Null = the default depth.</param>
    string? Effort = null);

/// <summary>The plan of one run. <see cref="Skipped"/> lists hops left out and why, for logs and the self-check.</summary>
public sealed record AiPipelinePlan(
    string StageKey,
    bool StageEnabled,
    int Version,
    AiPipelineSource Source,
    IReadOnlyList<AiPipelineResolvedHop> Hops,
    IReadOnlyList<string> Skipped);

public static class AiPipelineJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static string Serialize(IReadOnlyList<AiPipelineHop> hops) => JsonSerializer.Serialize(hops, Options);

    public static IReadOnlyList<AiPipelineHop> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        return JsonSerializer.Deserialize<List<AiPipelineHop>>(json, Options) ?? [];
    }
}

/// <summary>
/// The built-in order of each stage. Used ONLY to create the saved row the first time (insert-only) and when
/// nothing has ever been read; it never overrides a saved decision.
/// </summary>
public static class AiPipelineDefaults
{
    public const string MaxProvider = "writing-claude-sub";

    /// <summary>The second Claude Max account entry. RETIRED (owner acceptance of 15 Dec 2026: ONE Claude Max account only):
    /// not in any built-in order, never in the account capacity pool, and refused at run time through the admin tunable
    /// <c>ai.retired_provider_codes</c> (<see cref="IsRetired"/>). The record, its history and any saved hop are preserved.</summary>
    public const string MaxProvider2 = "writing-claude-sub-2";

    /// <summary>True when an admin-visible tunable lists the provider code as retired: no AI pipeline stage runs it.</summary>
    public static bool IsRetired(string? providerCode)
        => !string.IsNullOrWhiteSpace(providerCode)
           && OetLearner.Api.Services.TunableConfig.Tunables.AiRetiredProviderCodes.Value
               .Any(c => string.Equals(c?.Trim(), providerCode.Trim(), StringComparison.OrdinalIgnoreCase));

    public const string ClaudeApiProvider = "anthropic";
    public const string CodexProvider = "writing-codex-sub";

    /// <summary>
    /// The owner's Google Gemini API as a TEXT grading route (owner directive 2026-10-11): the final grading fallback,
    /// after Claude Max and the paid Anthropic API, replacing Codex in the two grading stages. Reviewers and live voice
    /// are untouched. Registry row <c>gemini-text</c> (OpenAI-compatible endpoint of the Gemini API); distinct from the
    /// live-voice provider key <c>gemini</c> and from the pronunciation audio row so the three never share a card.
    /// </summary>
    public const string GeminiProvider = "gemini-text";

    /// <summary>
    /// Z.AI / GLM — the owner's LAST-RESORT hop (owner directive 2026-10-09).
    ///
    /// <para>
    /// <b>Placement is not negotiable and is mechanically enforced.</b> It is always AFTER
    /// <see cref="ClaudeApiProvider"/> and <see cref="MaxProvider"/>, so GLM is reached only once the
    /// Anthropic API, Max and Codex have all failed on that submission. Putting it before the API makes
    /// <c>verify-pipeline-contract.mjs</c> fail the build: that guard requires the built-in
    /// <c>WritingGrade</c> and <c>SpeakingGrade</c> order to start with the Anthropic API and to keep a
    /// Claude Max hop present and enabled, which is the static expression of the "API first, Max never off"
    /// rule.
    /// </para>
    ///
    /// <para>
    /// Not present in <c>LiveVoice</c>: that stage is realtime speech and GLM has no realtime speech
    /// pipeline. A hop there would be a stage that cannot work.
    /// </para>
    /// </summary>
    public const string ZaiProvider = "z-ai";

    public const string ClaudeModel = "claude-opus-5-5";
    public const string CodexModel = "gpt-6.3-astra";

    /// <summary>The Gemini model the platform already calls with the owner's key (pronunciation scoring).</summary>
    public const string GeminiModel = "gemini-3.5-flash";

    /// <summary>GLM's multimodal default. Multimodal because a pipeline call can carry an excerpt,
    /// and JSON-capable because every grading/review hop parses a typed DTO.</summary>
    public const string ZaiModel = "glm-5.3-flash";

    public static IReadOnlyList<AiPipelineHop> For(string stageKey) => stageKey switch
    {
        // Grading (owner directive 2026-10-15, FINAL and PERMANENT): paid Anthropic API first (burning the
        // monthly API credit associated with the Claude Max subscription), then the Claude Max subscription
        // pool, then the Gemini API as the final fallback.
        //
        // This is the PERMANENT order, used for first setup and by "Restore built-in order". The runtime
        // credit guard (AiCreditGuard) demotes the API hop behind Max and finally drops it once the credit
        // runs low, so an exhausted or unverifiable credit can never cause unexpected paid spending.
        //
        // The API hop budget is 300 s because it runs extended thinking at the approved HIGH effort
        // (owner directive 2026-10-10). The API hop is the approved claude-opus-5-5, never sonnet-5.
        AiPipelineStageKeys.WritingGrade =>
        [
            new(ClaudeApiProvider, ClaudeModel, true, 1, 300),
            new(MaxProvider, ClaudeModel, true, 2, 420),
            new(GeminiProvider, GeminiModel, true, 2, 240),
        ],
        AiPipelineStageKeys.SpeakingGrade =>
        [
            new(ClaudeApiProvider, ClaudeModel, true, 1, 900),
            new(MaxProvider, ClaudeModel, true, 1, 900),
            new(GeminiProvider, GeminiModel, true, 1, 300),
        ],
        AiPipelineStageKeys.WritingReview or AiPipelineStageKeys.SpeakingReview =>
        [
            new(CodexProvider, CodexModel, true, 2, 240),
            new(ClaudeApiProvider, ClaudeModel, true, 1, 240),
            new(ZaiProvider, ZaiModel, true, 1, 180),
        ],
        AiPipelineStageKeys.LiveVoice =>
        [
            new("openai", null, true, 1, 0),
            new("gemini", null, true, 1, 0),
        ],
        _ => [],
    };
}
