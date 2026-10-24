using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Listening;

// ═════════════════════════════════════════════════════════════════════════════
// Listening Part A advisory review - verdict cache half (owner programme 2026-10-24).
//
// Admin switch ai.listening_parta_verdict_cache.enabled, OFF by default: with it off nothing here
// runs and the scorer is byte-identical to before. When on, the tutor-facing advisory verdict and
// note of a gap are stored in AiResultCaches and reused for the SAME answer to the SAME gap, so a
// repeated wrong answer costs one model verdict. The mark is never touched: this only avoids a
// repeat advisory call. A hit is not a provider call and writes no AiUsageRecord.
//
// The lookup runs AFTER the durable operation lease, so the feature policy and the budget hold
// were already applied. Only the Anthropic route is cached (the UBAG facade and Jev are not).
// The stored entry holds verdict and note only: no user id, no attempt id, and the candidate
// answer itself is not stored, only its hash inside the key.
// ═════════════════════════════════════════════════════════════════════════════

public sealed partial class ListeningPartAAiScoringService
{
    // Bump when the user-prompt layout in CallClaudeVerdictsAsync changes. The system prompt and the
    // tool schema are digested into the key below, so editing either invalidates old entries by itself.
    private const string VerdictCacheLayoutVersion = "parta-verdict-cache.v1";
    private const string VerdictCacheKind = "listening-parta-verdict";
    private const string VerdictCacheModule = "listening";
    private const int StoredVerdictVersion = 1;

    private static readonly string VerdictCacheParamsVersion =
        VerdictCacheLayoutVersion + ";" + ToolName + ";"
        + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(SystemPrompt + "\u001f" + ToolSchemaJson)))
            .ToLowerInvariant()[..16];

    private static readonly IReadOnlyDictionary<int, Verdict> NoCachedVerdicts = new Dictionary<int, Verdict>();

    internal sealed record StoredVerdict(int V, string Outcome, string Rationale);

    private bool VerdictCacheOn => resultCache is not null
        && Tunables.AiListeningPartAVerdictCacheEnabled.Value
        && Tunables.AiResultCacheEnabled.Value;

    /// <summary>Stored advisory verdicts for the gaps that have one, keyed by gap number. Empty when the cache is off.</summary>
    private async Task<IReadOnlyDictionary<int, Verdict>> LoadCachedVerdictsAsync(
        IReadOnlyList<GapItem> items, string model, CancellationToken ct)
    {
        if (!VerdictCacheOn) return NoCachedVerdicts;

        var hits = new Dictionary<int, Verdict>();
        foreach (var item in items)
        {
            var key = BuildVerdictCacheKey(item, model);
            if (key is null) continue;

            var json = await resultCache!.TryGetAsync(key, ct);
            if (json is null) continue;

            var stored = ReadStoredVerdict(json);
            if (stored is not null) hits[item.Number] = new Verdict(item.Number, stored.Outcome, stored.Rationale);
        }

        if (hits.Count > 0)
        {
            logger.LogInformation(
                "Part A AI advisory review: {Hits} of {Total} gap verdicts served from the cache.",
                hits.Count, items.Count);
        }

        return hits;
    }

    /// <summary>Stores the usable fresh verdicts of the gaps that were sent. A failed, verdict-less or note-less gap is never stored.</summary>
    private async Task StoreVerdictsAsync(IReadOnlyList<GapItem> sent, IReadOnlyList<Verdict> fresh, string model)
    {
        if (!VerdictCacheOn) return;

        var ttl = TimeSpan.FromDays(Tunables.AiListeningPartAVerdictCacheDays.Value);
        foreach (var item in sent)
        {
            var verdict = fresh.FirstOrDefault(v => v.Number == item.Number);
            var outcome = (verdict?.Verdict_ ?? string.Empty).Trim().ToLowerInvariant();
            var rationale = Truncate((verdict?.Rationale ?? string.Empty).Trim(), 1024);
            if (outcome is not ("correct" or "incorrect") || rationale.Length == 0) continue;

            var key = BuildVerdictCacheKey(item, model);
            if (key is null) continue;

            await resultCache!.StoreAsync(
                key,
                AiFeatureCodes.ListeningPartAScore,
                VerdictCacheModule,
                JsonSerializer.Serialize(new StoredVerdict(StoredVerdictVersion, outcome, rationale)),
                promptVersion: ToolName,
                rulebookVersion: null,
                resourceVersion: "question-v" + item.QuestionVersion.ToString(CultureInfo.InvariantCulture),
                ttl: ttl,
                CancellationToken.None);
        }
    }

    private static StoredVerdict? ReadStoredVerdict(string json)
    {
        try
        {
            var stored = JsonSerializer.Deserialize<StoredVerdict>(json);
            if (stored is null || stored.V != StoredVerdictVersion
                || stored.Outcome is not ("correct" or "incorrect")
                || string.IsNullOrWhiteSpace(stored.Rationale))
            {
                return null;
            }

            return stored;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Everything the review of one gap depends on: the question and its revision, the official answer, the accepted
    /// answers, the approved rationale, the question text, the consultation note, and the candidate answer exactly as
    /// typed (Unicode NFC only: case, punctuation and inner spacing all count). Null when the text cannot be hashed.
    /// </summary>
    private string? BuildVerdictCacheKey(GapItem item, string model)
    {
        if (string.IsNullOrEmpty(item.QuestionId)) return null;

        var canonical = new StringBuilder();
        void Field(string? value)
        {
            value ??= string.Empty;
            canonical.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value).Append('|');
        }

        try
        {
            Field(item.QuestionId);
            Field(item.QuestionVersion.ToString(CultureInfo.InvariantCulture));
            Field(item.QuestionText);
            Field(item.Context);
            Field(item.Canonical);
            Field(item.CaseSensitive ? "case-sensitive" : "case-insensitive");
            Field(item.Accepted.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var accepted in item.Accepted) Field(accepted);
            Field(item.ApprovedRationale);
            Field(item.UserAnswer.Normalize(NormalizationForm.FormC));
        }
        catch (ArgumentException)
        {
            // Text that is not valid Unicode cannot be normalised; that gap is simply sent to the provider.
            return null;
        }

        var inputSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()))).ToLowerInvariant();
        return resultCache!.BuildProviderKey(
            VerdictCacheKind, AnthropicProviderCode, model, VerdictCacheParamsVersion, inputSha, "platform");
    }
}
