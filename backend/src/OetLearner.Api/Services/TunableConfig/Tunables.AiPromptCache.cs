namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Anthropic prompt-cache controls (owner programme 2026-10-24): where the Anthropic adapter puts its cache markers. One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaAiPromptCache = "AI prompt cache";

    public static readonly Tunable<bool> AiPromptCacheEnabled = Bool(
        "ai.prompt_cache.enabled", AreaAiPromptCache, "Prompt cache markers",
        "On (default): Claude calls ask Anthropic to remember the long, repeated start of a request (the instructions) so the next call with the same start is read at a fraction of the price. Off: no call carries a cache marker, so every call pays full price for its whole prompt and nothing is remembered. Turn it off only to rule the cache out while chasing a problem. It changes the request only, never the answer, and never limits a call. Verify on the Cache tab in AI Pipelines.",
        true);

    public static readonly Tunable<IReadOnlyList<string>> AiPromptCacheExcludedFeatures = Csv(
        "ai.prompt_cache.excluded_features", AreaAiPromptCache, "Features that never use the prompt cache",
        "Feature codes, separated by commas, whose instructions are different on every single call (a role-play turn carries its own turn number, timers and the whole transcript so far). A marker on those only adds the cache write surcharge and is never read back. Default: conversation.reply, conversation.opening, conversation.evaluation. Add a code here when the Cache tab in AI Pipelines shows a feature that keeps paying for cache writes and never reads. Remove a code to put its marker back. Saving a blank value restores the default list; to exclude nothing, enter a single code that matches no feature, for example none. Codes are matched exactly, ignoring capital letters. While 'Role-play: where the session details go' is set to user, conversation.reply, conversation.opening and conversation.evaluation are not held back by this list. Calls that do not come through the gateway have no feature code and always keep the marker.",
        "conversation.reply,conversation.opening,conversation.evaluation");

    public static readonly Tunable<bool> AiPromptCacheHistoryBreakpoint = Bool(
        "ai.prompt_cache.history_breakpoint", AreaAiPromptCache, "Prompt cache: remember the conversation so far",
        "Off (default). On: a call that sends earlier messages (an assistant working through several tool steps) also marks the end of the earlier messages, so each new step reads the earlier steps from the cache instead of paying for them again. Turn it on when the Cache tab in AI Pipelines shows tool-using features re-paying for a long history. It adds one cache write each step, so check the Cache tab afterwards and turn it off again if reads do not rise. Never used for a feature in the excluded list.",
        false);

    public static readonly Tunable<bool> AiPromptCacheToolsBreakpoint = Bool(
        "ai.prompt_cache.tools_breakpoint", AreaAiPromptCache, "Prompt cache: remember the tool list",
        "Off (default). On: a call that offers tools to the model also marks the end of the tool list, so a long, unchanging tool list is read from the cache. Turn it on when a tool-using feature sends many or large tools and the Cache tab in AI Pipelines shows little reading. Anthropic ignores a marker when the part before it is too short to cache, so it is harmless on small tool lists. Never used for a feature in the excluded list.",
        false);

    public static readonly Tunable<IReadOnlyList<string>> AiPromptCacheLongTtlFeatures = Csv(
        "ai.prompt_cache.long_ttl_features", AreaAiPromptCache, "Features that remember their instructions for 1 hour",
        "Feature codes, separated by commas, whose cache markers ask Anthropic to remember the instructions for 1 hour instead of 5 minutes. Default: none, so every feature keeps the 5-minute marker exactly as before. The 5-minute memory costs 1.25 times the normal input price to write and is forgotten after 5 idle minutes; the 1-hour memory costs the multiplier below (2 times by default) to write and survives gaps of up to an hour. Use it for features whose calls are more than 5 minutes apart (for example one Writing grade every 20 minutes, which today pays the write price again and never reads); it loses money on a feature called every few minutes. Verify on the Cache tab in AI Pipelines. All markers of a listed feature use the 1-hour setting, and it applies only to calls on the paid Anthropic API that carry cache markers. If Anthropic refuses the 1-hour setting, that call is repeated once with the 5-minute marker. Codes are matched exactly, ignoring capital letters.",
        "");

    public static readonly Tunable<IReadOnlyList<string>> AiPromptCacheUserPrefixFeatures = Csv(
        "ai.prompt_cache.user_prefix_features", AreaAiPromptCache, "Features that remember the shared start of the request",
        "Feature codes, separated by commas, whose request is sent to Anthropic in two parts with a cache marker after the first: the part that is identical for every candidate on the same task (the task, the rules and the case notes for Writing; the card and the patient script for Speaking) and the part that is different every time (the candidate's own work). Default: none, so every request is sent exactly as before. Use writing.grade and speaking.grade to let the next candidate on the same task read that shared part from the cache at a fraction of the price. It changes only how the request is cut into blocks: the text the model reads, the order and the answer are unchanged. It applies only to calls on the paid Anthropic API that already carry cache markers; Claude Max and Codex calls ignore it. It adds one cache write when the shared part is new, so check the Cache tab in AI Pipelines afterwards and remove the code again if reads do not rise. A feature that is also in the 1-hour list uses the 1-hour setting for this marker too. Codes are matched exactly, ignoring capital letters, so list writing.grade and speaking.grade only, not the review codes.",
        "");

    public static readonly Tunable<double> AiPromptCacheWrite1hMultiplier = Decimal(
        "ai.prompt_cache.write_1h_multiplier", AreaAiPromptCache, "Prompt cache: 1-hour write price",
        "Default 2. The price of writing the 1-hour memory as a multiple of the model's normal input price (Anthropic charges 2 times). It is used only to price and report calls that wrote the 1-hour memory, on the cost pages, the credit ledger and the Cache tab; it does not change what Anthropic charges. Change it only if Anthropic changes that price.",
        2.0, 1.0, 10.0, "times the input price");

    public static readonly Tunable<bool> AiPromptCacheLegacyBetaHeader = Bool(
        "ai.prompt_cache.legacy_beta_header", AreaAiPromptCache, "Prompt cache: send the old beta header",
        "On (default): every Claude call still sends the old prompt-caching beta header, exactly as before. Off: the header is left out, which Anthropic no longer needs because prompt caching is generally available. Change it only if Anthropic or a gateway in front of it starts refusing the header, and verify on the Cache tab in AI Pipelines that cache reads continue afterwards.",
        true);
}
