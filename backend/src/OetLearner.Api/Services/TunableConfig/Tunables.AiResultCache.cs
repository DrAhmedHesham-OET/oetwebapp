namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Platform AI result cache (owner programme 2026-10-24): the master switch and key epoch of <c>AiResultCaches</c>. One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaAiResultCache = "AI result cache";

    public static readonly Tunable<bool> AiResultCacheEnabled = Bool(
        "ai.result_cache.enabled", AreaAiResultCache, "Result cache",
        "On (default): a result the platform already generated or read (for example a Reading or Listening explanation) is served again instead of calling the provider a second time. Off: nothing is looked up and nothing is stored, so every request calls the provider. Rows already stored are kept and expire on their own. Grading is never served from this cache.",
        true);

    public static readonly Tunable<int> AiResultCacheEpoch = Int(
        "ai.result_cache.epoch", AreaAiResultCache, "Result cache: invalidate everything",
        "Leave at 1 normally. Raise it by one to make every stored result stop matching at once, so each is generated or read again the next time it is needed. Stored rows are not deleted by this; they expire on their own.",
        1, 1, 1000000);

    public static readonly Tunable<int> AiResultCacheHitFlushSeconds = Int(
        "ai.result_cache.hit_flush_seconds", AreaAiResultCache, "Result cache: hit counter write interval",
        "Cache hits are counted in memory and written to the database together at most this often, instead of one write per hit. Reports of how often a result was served can lag by up to this long.",
        30, 1, 600, "seconds");
}
