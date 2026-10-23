namespace OetLearner.Api.Services.Companion;

public interface ISamiIntentMatcher
{
    /// <summary>
    /// Maps a learner message to a canonical intent using the static catalog plus
    /// the admin-added wordings. No model call and no network: pure CPU.
    /// </summary>
    Task<SamiIntentMatchResult> MatchAsync(string? text, CancellationToken ct);

    /// <summary>Catalog only (no admin wordings). Used by the self-check.</summary>
    SamiIntentMatchResult MatchCatalogOnly(string? text);
}

/// <summary>
/// Weighted-overlap intent matcher over language-neutral concepts.
///
/// <para>
/// <b>First stage of a hybrid.</b> This is the cheap, deterministic stage: it
/// answers location, entitlement and boundary questions <i>without</i> model
/// memory, at no token cost, identically on every call, and its score is
/// explainable (the admin view shows the matched wording). It is deliberately
/// not the whole pipeline: a wording it does not recognise goes on to a
/// remembered-wording lookup, a multilingual embedding match
/// (<see cref="ISamiSemanticIndex"/>) and, rarely, a model classifier
/// (<see cref="ISamiIntentClassifier"/>), orchestrated in
/// <see cref="SamiTurnResolver"/>. Every stage only chooses an intent; the
/// registry resolves, entitles and verifies the route afterwards.
/// </para>
///
/// <para>
/// <b>Score.</b> Weighted Dice between the message's concept set and one variant's
/// concept set, weights being inverse intent frequency, so "recalls" and
/// "tutorbook" outweigh "where". Dice (not containment) punishes unexplained
/// extra words, which is exactly what stops a long, multi-part message from being
/// short-circuited to a one-line navigation answer.
/// </para>
/// </summary>
public sealed class SamiIntentMatcher(ISamiMappingOverrides? mappings = null) : ISamiIntentMatcher
{
    // Admin tunables (area Sami, keys sami.matcher_*); the defaults are the original constants.
    /// <summary>Score at or above which a clear winner may be answered deterministically (default 0.78).</summary>
    public static double ConfidentScore => OetLearner.Api.Services.TunableConfig.Tunables.SamiMatcherConfidentScore.Value;

    /// <summary>Minimum lead over the nearest rival that would give a different answer (default 0.08).</summary>
    public static double ConfidentMargin => OetLearner.Api.Services.TunableConfig.Tunables.SamiMatcherConfidentMargin.Value;

    /// <summary>Score at or above which the candidate is offered to the model as a hint (default 0.50).</summary>
    public static double HintScore => OetLearner.Api.Services.TunableConfig.Tunables.SamiMatcherHintScore.Value;

    private static double CandidateFloor => OetLearner.Api.Services.TunableConfig.Tunables.SamiMatcherCandidateFloor.Value;
    private static int MaxCandidates => OetLearner.Api.Services.TunableConfig.Tunables.SamiMatcherMaxCandidates.Value;

    // One extended index is kept; it is rebuilt only when the admin overrides change.
    private static readonly Lazy<SamiIntentIndex> CatalogIndex = new(() => SamiIntentIndex.Build(SamiIntentCatalog.All, null));
    private static readonly object ExtendedLock = new();
    private static string? _extendedSignature;
    private static SamiIntentIndex? _extendedIndex;

    public async Task<SamiIntentMatchResult> MatchAsync(string? text, CancellationToken ct)
    {
        var index = CatalogIndex.Value;

        if (mappings is not null)
        {
            var signature = await mappings.GetSignatureAsync(ct);
            if (!string.Equals(signature, "none", StringComparison.Ordinal))
            {
                var cached = _extendedIndex;
                if (cached is null || !string.Equals(_extendedSignature, signature, StringComparison.Ordinal))
                {
                    var extras = await mappings.GetIntentVariantsAsync(ct);
                    var built = SamiIntentIndex.Build(SamiIntentCatalog.All, extras);
                    lock (ExtendedLock)
                    {
                        _extendedIndex = built;
                        _extendedSignature = signature;
                    }

                    cached = built;
                }

                index = cached;
            }
        }

        return Match(index, text);
    }

    public SamiIntentMatchResult MatchCatalogOnly(string? text) => Match(CatalogIndex.Value, text);

    private static SamiIntentMatchResult Match(SamiIntentIndex index, string? text)
    {
        var script = SamiText.DetectScript(text);
        var concepts = SamiText.Concepts(text);
        var query = new HashSet<string>(concepts, StringComparer.Ordinal);
        if (query.Count == 0) return SamiIntentMatchResult.Empty(script);

        var queryWeight = 0d;
        foreach (var token in query) queryWeight += index.WeightOf(token);

        var bestByIntent = new Dictionary<string, SamiIntentCandidate>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in index.Entries)
        {
            var overlap = 0d;
            foreach (var token in query)
            {
                if (entry.Tokens.Contains(token)) overlap += index.WeightOf(token);
            }

            if (overlap <= 0) continue;

            var score = 2d * overlap / (queryWeight + entry.Weight);
            if (!bestByIntent.TryGetValue(entry.Intent.IntentId, out var current) || score > current.Score)
            {
                bestByIntent[entry.Intent.IntentId] = new SamiIntentCandidate(entry.Intent, score, entry.Text);
            }
        }

        if (bestByIntent.Count == 0) return SamiIntentMatchResult.Empty(script, query.Count);

        var ranked = bestByIntent.Values
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Intent.Number)
            .ToList();

        var top = ranked[0];
        var rival = ranked.Skip(1).FirstOrDefault(c => c.Intent.HandlerKey != top.Intent.HandlerKey);
        var margin = rival is null ? top.Score : top.Score - rival.Score;

        var candidates = new List<SamiIntentCandidate>(MaxCandidates);
        var seenHandlers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in ranked)
        {
            if (candidate.Score < CandidateFloor || candidates.Count >= MaxCandidates) break;
            if (seenHandlers.Add(candidate.Intent.HandlerKey)) candidates.Add(candidate);
        }

        var tier = SamiMatchTier.None;
        if (top.Score >= ConfidentScore && margin >= ConfidentMargin) tier = SamiMatchTier.Confident;
        else if (top.Score >= HintScore) tier = SamiMatchTier.Hint;

        return new SamiIntentMatchResult(tier, top, margin, candidates, query.Count, script);
    }
}

/// <summary>
/// An immutable, ready-to-score index of every intent wording. Built once for the
/// static catalog and again whenever the admin overrides change.
/// </summary>
internal sealed class SamiIntentIndex
{
    internal sealed record Entry(SamiIntent Intent, string Text, HashSet<string> Tokens, double Weight);

    private readonly Dictionary<string, double> _idf;
    private readonly double _unseen;

    private SamiIntentIndex(List<Entry> entries, Dictionary<string, double> idf, double unseen)
    {
        Entries = entries;
        _idf = idf;
        _unseen = unseen;
    }

    public IReadOnlyList<Entry> Entries { get; }

    /// <summary>Inverse-intent-frequency weight; unseen concepts weigh the most.</summary>
    public double WeightOf(string token) => _idf.TryGetValue(token, out var weight) ? weight : _unseen;

    public static SamiIntentIndex Build(
        IReadOnlyList<SamiIntent> intents,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? extras)
    {
        var raw = new List<(SamiIntent Intent, string Text, HashSet<string> Tokens)>();
        var documentFrequency = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var intent in intents)
        {
            var texts = new List<string>(intent.Variants.Count + 1) { intent.Question };
            texts.AddRange(intent.Variants);
            if (extras is not null && extras.TryGetValue(intent.IntentId, out var added))
            {
                texts.AddRange(added);
            }

            var union = new HashSet<string>(StringComparer.Ordinal);
            foreach (var text in texts)
            {
                if (string.IsNullOrWhiteSpace(text)) continue;
                var tokens = new HashSet<string>(SamiText.Concepts(text), StringComparer.Ordinal);
                if (tokens.Count == 0) continue;
                raw.Add((intent, text, tokens));
                union.UnionWith(tokens);
            }

            foreach (var token in union)
            {
                documentFrequency[token] = documentFrequency.TryGetValue(token, out var count) ? count + 1 : 1;
            }
        }

        var n = Math.Max(1, intents.Count);
        var idf = new Dictionary<string, double>(documentFrequency.Count, StringComparer.Ordinal);
        foreach (var (token, count) in documentFrequency)
        {
            idf[token] = Math.Log(1d + (double)n / count);
        }

        var unseen = Math.Log(1d + n);
        var entries = new List<Entry>(raw.Count);
        foreach (var (intent, text, tokens) in raw)
        {
            var weight = 0d;
            foreach (var token in tokens) weight += idf[token];
            entries.Add(new Entry(intent, text, tokens, weight));
        }

        return new SamiIntentIndex(entries, idf, unseen);
    }
}
