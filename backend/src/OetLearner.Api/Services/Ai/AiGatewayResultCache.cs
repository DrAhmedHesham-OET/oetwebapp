using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Ai;

/// <summary>
/// Allow-listed content-hash cache for the AI gateway (owner programme 2026-10-24, WP-20). Used only from
/// <see cref="AiGatewayService"/>, after every refusal gate (feature policy, kill switch and kill list, per-user disable,
/// plan feature check, credit balance, budget) and before the first provider call, so a stored answer never skips a gate.
/// Default allow-list (<c>ai.result_cache.features</c>) is empty, which leaves every call exactly as it was. Stores through
/// <see cref="IAiResultCacheService"/>, so its master switch and key epoch apply. A hit is not a physical provider call and
/// writes no usage row.
/// </summary>
internal static class AiGatewayResultCache
{
    public const string Module = "gateway";

    private const string KeyKind = "gateway";
    private const string ParamsVersion = "gw1";
    private const int ColumnCap = 64;

    // Case-insensitive fragments of a feature code that can never use this cache, whatever the admin list says.
    private static readonly string[] DeniedFragments =
    [
        "writing", "speaking", "conversation", "ai_assistant", "jev", "ocr", "stt", "tts",
        "placement", "mock", "grading", "pronunciation", "score",
        // AI Command Centre generation, simulation and review output is never stored in the shared result cache.
        "aicc",
    ];

    // Only a reply the provider says it finished on its own is stored (never length, content filter, refusal or tool use).
    private static readonly HashSet<string> FinishedReasons = new(StringComparer.OrdinalIgnoreCase)
    {
        "stop", "end_turn", "stop_sequence",
    };

    internal sealed record Stored(int V, string Text);

    /// <summary>
    /// The key scope ("platform", or "user:{id}" for a user-scoped feature) when this request may use the cache, else null.
    /// Null for: a feature not on the allow-list or matching a denied fragment, any assessment context (practice or mock),
    /// a reserved or free-sample learner credit, audio, a Claude Max retry, and a user-scoped feature with no user.
    /// </summary>
    public static string? ScopeFor(AiGatewayRequest request, string featureCode)
    {
        var allowed = Tunables.AiResultCacheFeatures.Value;
        if (allowed.Count == 0 || !Tunables.AiResultCacheEnabled.Value
            || !allowed.Contains(featureCode, StringComparer.OrdinalIgnoreCase)) return null;

        if (DeniedFragments.Any(fragment => featureCode.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            || Tunables.AiResultCacheExtraExcludedFragments.Value
                .Any(fragment => featureCode.Contains(fragment, StringComparison.OrdinalIgnoreCase)))
            return null;

        if (request.Prompt is null
            || request.AssessmentContext != AiAssessmentContext.None
            || !string.IsNullOrWhiteSpace(request.CreditReservationId)
            || request.FreeSampleGrant
            || request.AudioAttachments is { Count: > 0 }
            || request.AttemptNumberOffset > 0)
            return null;

        if (!Tunables.AiResultCacheUserScopedFeatures.Value.Contains(featureCode, StringComparer.OrdinalIgnoreCase))
            return "platform";

        return string.IsNullOrWhiteSpace(request.UserId) ? null : "user:" + request.UserId.Trim();
    }

    /// <summary>
    /// Key over the provider and model the route RESOLVED to (never the blank request value), everything that changes what
    /// the provider is asked to do or how it answers, and a SHA-256 of the exact system prompt, task instruction and input.
    /// </summary>
    public static string BuildKey(
        IAiResultCacheService cache,
        AiGatewayRequest request,
        string featureCode,
        string scope,
        string providerCode,
        string model)
    {
        var prompt = request.Prompt!;
        var input = new StringBuilder();
        AppendField(input, prompt.SystemPrompt);
        AppendField(input, prompt.TaskInstruction);
        AppendField(input, request.UserInput);

        var parameters = string.Join(
            ';',
            ParamsVersion,
            "feature=" + featureCode.Trim().ToLowerInvariant(),
            "effort=" + (request.ThinkingEffort?.Trim().ToLowerInvariant() ?? string.Empty),
            "thinking=" + (request.EnableExtendedThinking ? "1" : "0"),
            "temp=" + request.Temperature.ToString("F4", CultureInfo.InvariantCulture),
            "max=" + (request.MaxTokens?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
            "format=" + (string.IsNullOrWhiteSpace(request.ResponseFormatJson) ? string.Empty : Sha256Hex(request.ResponseFormatJson)[..16]),
            "template=" + (request.PromptTemplateId?.Trim().ToLowerInvariant() ?? string.Empty),
            "rulebook=" + prompt.Metadata.RulebookVersion);

        return cache.BuildProviderKey(
            KeyKind,
            providerCode.Trim().ToLowerInvariant(),
            model.Trim().ToLowerInvariant(),
            parameters,
            Sha256Hex(input.ToString()),
            scope);
    }

    /// <summary>
    /// True only for a finished, non-empty, single-turn reply from the route that was asked: no tool call, no account
    /// failover, no effort fallback, and (when JSON is expected or the reply looks like JSON) valid JSON.
    /// </summary>
    public static bool IsStorable(AiGatewayRequest request, AiProviderCompletion completion)
    {
        if (string.IsNullOrWhiteSpace(completion.Text)
            || completion.ToolCalls is { Count: > 0 }
            || !string.IsNullOrWhiteSpace(completion.FailoverTrace)
            || !string.IsNullOrWhiteSpace(completion.ServedEffortFallback)
            || string.IsNullOrWhiteSpace(completion.FinishReason)
            || !FinishedReasons.Contains(completion.FinishReason.Trim()))
            return false;

        var text = completion.Text.TrimStart();
        if (!string.IsNullOrWhiteSpace(request.ResponseFormatJson) || text.StartsWith('{') || text.StartsWith('['))
        {
            try
            {
                using var parsed = JsonDocument.Parse(completion.Text);
            }
            catch (JsonException)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Fail-soft: the result cache never throws, and the reply was already paid for and delivered.</summary>
    public static Task StoreAsync(
        IAiResultCacheService cache,
        string cacheKey,
        string featureCode,
        AiGatewayRequest request,
        string text)
        => cache.StoreAsync(
            cacheKey,
            Cap(featureCode)!,
            Module,
            JsonSerializer.Serialize(new Stored(1, text)),
            promptVersion: Cap(request.PromptTemplateId),
            rulebookVersion: Cap(request.Prompt!.Metadata.RulebookVersion),
            resourceVersion: null,
            ttl: TimeSpan.FromHours(Tunables.AiResultCacheTtlHours.Value),
            ct: CancellationToken.None);

    /// <summary>The stored reply text, or null when the payload is missing or unreadable (the call then goes to the provider).</summary>
    public static string? ReadText(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload)) return null;

        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(payload);
            return stored is { V: 1 } && !string.IsNullOrWhiteSpace(stored.Text) ? stored.Text : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Length-prefixed so one field can never run into the next.
    private static void AppendField(StringBuilder builder, string? value)
    {
        value ??= string.Empty;
        builder.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append('|');
    }

    private static string Sha256Hex(string value)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    // The cache columns are 64 characters wide.
    private static string? Cap(string? value)
        => value is null || value.Length <= ColumnCap ? value : value[..ColumnCap];
}
