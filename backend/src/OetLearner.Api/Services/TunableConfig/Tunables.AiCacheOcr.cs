namespace OetLearner.Api.Services.TunableConfig;

/// <summary>OCR reading cache (owner programme 2026-10-24): a platform-content document the OCR provider already read is reused. One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaAiOcrCache = "AI OCR cache";

    public static readonly Tunable<bool> AiOcrCacheEnabled = Bool(
        "ai.ocr_cache.enabled", AreaAiOcrCache, "OCR cache",
        "On (default): when the platform reads the same Listening paper or admin content PDF again, the stored reading is used instead of paying the OCR provider a second time. Learner uploads, staff documents and handwriting are never stored or reused. Off: every read calls the OCR provider. It also stops while the main result cache switch (AI result cache) is off. Stored readings are kept and expire on their own.",
        true);

    public static readonly Tunable<int> AiOcrCacheDays = Int(
        "ai.ocr_cache.days", AreaAiOcrCache, "OCR cache: how long a reading is kept",
        "A stored OCR reading is reused for this long (default 365 days, 1 to 3650), then the document is read again the next time it is needed.",
        365, 1, 3650, "days");

    public static readonly Tunable<int> AiOcrCacheEpoch = Int(
        "ai.ocr_cache.epoch", AreaAiOcrCache, "OCR cache: invalidate everything",
        "Leave at 1 normally. Raise it by one to make every stored OCR reading stop matching at once, so each document is read again by the OCR provider the next time it is needed (for example after a bad reading was stored). Stored rows are not deleted by this; they expire on their own.",
        1, 1, 1000000);
}
