using System.Text.Json;

namespace OetLearner.Api.Services.Rulebook;

/// <summary>
/// Reads a provider's usage object into <see cref="AiUsage"/>, keeping the part of the prompt the vendor served from its
/// prompt cache apart: <see cref="AiUsage.PromptTokens"/> is the uncached prompt and <see cref="AiUsage.CacheReadTokens"/> the
/// cached part, so the two buckets stay disjoint exactly as the Anthropic reader already reports them. The cache field names
/// are the vendors' documented ones but are not all confirmed against live calls, so every cache field fails closed: it counts
/// only when it is present, a whole number and no larger than the prompt total. Anything else leaves the call accounted as it
/// was before (cache tokens 0). No request is ever changed by reading these fields.
/// </summary>
internal static class AiProviderUsageReader
{
    /// <summary>OpenAI-compatible chat-completions usage (also a streamed chunk's usage object).</summary>
    public static AiUsage ReadChatCompletions(JsonElement usage)
    {
        var prompt = Count(usage, "prompt_tokens") ?? 0;
        var completion = Count(usage, "completion_tokens") ?? 0;
        var composed = Compose(prompt, completion, CachedPromptTokens(usage));
        var uncounted = (long)(Count(usage, "total_tokens") ?? 0) - prompt - completion;
        return new AiUsage
        {
            PromptTokens = composed.PromptTokens,
            CompletionTokens = composed.CompletionTokens,
            CacheReadTokens = composed.CacheReadTokens,
            ReasoningTokens = uncounted > 0 ? (int)Math.Min(uncounted, int.MaxValue) : 0,
        };
    }

    /// <summary>
    /// The raw cached part of an OpenAI-compatible prompt: <c>prompt_tokens_details.cached_tokens</c> (OpenAI and compatible
    /// vendors), else <c>prompt_cache_hit_tokens</c> (DeepSeek). Null when neither is a usable number. Not yet checked against
    /// the prompt total: <see cref="Compose"/> does that, so a streamed call can read it before the final totals arrive.
    /// </summary>
    public static int? CachedPromptTokens(JsonElement usage)
        => Nested(usage, "prompt_tokens_details", "cached_tokens") ?? Count(usage, "prompt_cache_hit_tokens");

    /// <summary>OpenAI <c>/responses</c> usage (<c>input_tokens_details.cached_tokens</c>).</summary>
    public static AiUsage ReadResponses(JsonElement usage)
        => Compose(Count(usage, "input_tokens") ?? 0, Count(usage, "output_tokens") ?? 0, Nested(usage, "input_tokens_details", "cached_tokens"));

    /// <summary>Gemini native <c>usageMetadata</c>; thinking tokens are billed as output and reported beside the candidates.</summary>
    public static AiUsage ReadGemini(JsonElement usageMetadata)
    {
        var completion = (long)(Count(usageMetadata, "candidatesTokenCount") ?? 0) + (Count(usageMetadata, "thoughtsTokenCount") ?? 0);
        return Compose(
            Count(usageMetadata, "promptTokenCount") ?? 0,
            (int)Math.Min(completion, int.MaxValue),
            Count(usageMetadata, "cachedContentTokenCount"));
    }

    /// <summary>Builds the usage from a prompt total that includes the cached part. A cached figure larger than the prompt is ignored.</summary>
    public static AiUsage Compose(int promptTokens, int completionTokens, int? cachedTokens)
    {
        var cached = cachedTokens is { } c && c <= promptTokens ? c : 0;
        return new AiUsage { PromptTokens = promptTokens - cached, CompletionTokens = completionTokens, CacheReadTokens = cached };
    }

    private static int? Count(JsonElement parent, string name)
        => parent.ValueKind == JsonValueKind.Object
           && parent.TryGetProperty(name, out var value)
           && value.ValueKind == JsonValueKind.Number
           && value.TryGetInt32(out var n)
           && n >= 0
            ? n
            : null;

    private static int? Nested(JsonElement parent, string objectName, string name)
        => parent.ValueKind == JsonValueKind.Object
           && parent.TryGetProperty(objectName, out var inner)
            ? Count(inner, name)
            : null;
}
