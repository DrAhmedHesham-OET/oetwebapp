namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Sami classifier memory and voice re-delivery (owner programme 2026-10-24). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaSamiCache = "Sami";

    public static readonly Tunable<int> SamiClassifierNegativeCacheMinutes = Int(
        "sami.classifier_negative_cache_minutes", AreaSamiCache, "Intent classifier: remember 'no match'",
        "0 (default, off; try 60 after a clean Sami live run). When it is above 0 and the model intent classifier has been asked which of the owner's canonical questions a wording means and has really answered 'none of them' (or picked one below the accepted confidence), the same wording with the same list of candidate questions is not sent to the model again for this long, whoever asks. The turn then goes to Sami exactly as it does after a fresh 'no match', so no navigation, entitlement or boundary answer changes. Only a fingerprint of the wording and the candidates is kept, nothing about a learner. A call that failed, timed out, was held back by the per-learner call limit or returned something unreadable is never remembered. The memory is per server process and starts empty after a restart. 0 (the default) leaves it off, so every unresolved wording asks the classifier again.",
        0, 0, 1440, "minutes");

    public static readonly Tunable<int> SamiClassifierNegativeCacheEntries = Int(
        "sami.classifier_negative_cache_entries", AreaSamiCache, "Intent classifier: 'no match' memory size",
        "Most 'no match' answers kept in memory (see 'Intent classifier: remember no match'). When it is full, expired ones are dropped first and, if every one is still live, the memory is emptied and starts again. It never limits what a learner may ask.",
        2048, 16, 100000, "entries");

    public static readonly Tunable<bool> SamiVoiceRedeliveryReuseEnabled = Bool(
        "sami.voice_redelivery_reuse_enabled", AreaSamiCache, "Voice: reuse a re-delivered message",
        "Off (default). On: when a voice note arrives with the message id of a message already stored in the same conversation for the same learner (a send repeated after a reconnect or a Retry), and that message is already answered or is being answered right now, the stored message is used and the recording is not sent to the speech service a second time. Off (the default): every voice note is transcribed, as before. A recording whose earlier turn has no answer yet is always transcribed again, so Sami still reads back any word the recogniser was unsure of.",
        false);
}
