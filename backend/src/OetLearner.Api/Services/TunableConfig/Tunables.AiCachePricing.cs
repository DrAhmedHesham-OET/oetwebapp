namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Prompt-cache cost accounting (owner programme 2026-10-24). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaAiCachePricing = "AI prompt cache pricing";

    public static readonly Tunable<IReadOnlyList<string>> AiCacheCachedInputPercentByProvider = Csv(
        "ai.cache.cached_input_percent_by_provider", AreaAiCachePricing, "Cached input price by provider",
        "What cached input tokens cost compared with normal input tokens, per provider, as providercode=percent pairs separated by commas (for example opencode=10,deepseek=10: 100 means the same price, 10 means a tenth). A provider that is not listed, a blank list, and any item that is malformed or outside 0 to 100 all mean 100, which keeps today's cost. It applies to providers priced from their registry row, and to a Claude model that is not on the rate card; a Claude model that is on the rate card uses its own cache read price (AI extras: the model's cache read price). It changes the cost recorded for new calls only, never past rows, and never limits a call.",
        "");
}
