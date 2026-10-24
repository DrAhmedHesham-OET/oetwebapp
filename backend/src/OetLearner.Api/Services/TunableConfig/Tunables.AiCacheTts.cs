namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Speech audio cache (owner programme 2026-10-24): Listening audio the voice provider already made is reused. One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaAiTtsCache = "AI speech audio cache";

    public static readonly Tunable<bool> AiTtsCacheEnabled = Bool(
        "ai.tts_cache.enabled", AreaAiTtsCache, "Speech audio cache",
        "On (default): when Listening audio is made again for the same sentence with the same voice, model and settings, the stored audio is used instead of paying the voice provider a second time. Pressing Synthesize again on a transcript nobody edited still makes a fresh take. Off: every sentence is sent to the voice provider. It also stops while the main result cache switch (AI result cache) is off. Stored audio is kept.",
        true);

    public static readonly Tunable<int> AiTtsCacheMaxChars = Int(
        "ai.tts_cache.max_chars", AreaAiTtsCache, "Speech audio cache: longest text stored",
        "Text longer than this many characters is always sent to the voice provider and never stored (default 2000, 100 to 20000).",
        2000, 100, 20000, "characters");

    public static readonly Tunable<int> AiTtsCacheMinMsPerLetter = Int(
        "ai.tts_cache.min_ms_per_letter", AreaAiTtsCache, "Speech audio cache: shortest plausible audio",
        "Audio that is shorter than this many milliseconds for each letter or digit of its text is treated as cut off and is neither stored nor reused (default 25, 1 to 500). Raise it to be stricter.",
        25, 1, 500, "milliseconds");

    public static readonly Tunable<int> AiTtsCacheEpoch = Int(
        "ai.tts_cache.epoch", AreaAiTtsCache, "Speech audio cache: invalidate everything",
        "Leave at 1 normally. Raise it by one to make all stored speech audio stop matching at once, so each sentence is made again by the voice provider the next time it is needed (for example after a voice or pronunciation change that the cache cannot see). Stored audio is not deleted by this and is never removed automatically.",
        1, 1, 1000000);
}
