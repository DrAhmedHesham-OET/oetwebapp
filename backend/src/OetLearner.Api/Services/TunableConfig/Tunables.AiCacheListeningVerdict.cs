namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Listening Part A verdict cache (owner programme 2026-10-24): the tutor-facing advisory verdict of an identical answer to the same gap is reused. One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaAiListeningVerdictCache = "AI Listening Part A verdict cache";

    public static readonly Tunable<bool> AiListeningPartAVerdictCacheEnabled = Bool(
        "ai.listening_parta_verdict_cache.enabled", AreaAiListeningVerdictCache, "Listening Part A review cache",
        "Off (default): every Part A advisory review sends all of its gaps to the provider. On: when a candidate's identical answer to the same gap (same question revision, official answer, accepted answers, approved rationale and model) was already reviewed, the stored tutor-facing verdict and note are reused and only the other gaps are sent. The mark is never affected. Only the Anthropic route is stored; failed or incomplete reviews are never stored. It also stops while the main result cache switch (AI result cache) is off. Turn it on after checking the Cache tab.",
        false);

    public static readonly Tunable<int> AiListeningPartAVerdictCacheDays = Int(
        "ai.listening_parta_verdict_cache.ttl_days", AreaAiListeningVerdictCache, "Listening Part A review cache: how long a verdict is kept",
        "A stored advisory verdict is reused for this long (default 30 days, 1 to 365), then the gap is reviewed by the provider again the next time it is needed.",
        30, 1, 365, "days");
}
