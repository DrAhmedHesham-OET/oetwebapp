namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Conversation reply audio in the learner's browser (owner programme 2026-10-24). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaConversationMedia = "Conversation audio";

    public static readonly Tunable<int> ConversationMediaCacheMaxAgeDays = Int(
        "conversation.media_cache_max_age_days", AreaConversationMedia, "Reply audio: days the browser keeps a spoken reply",
        "How many days a learner's browser keeps a spoken reply from the speaking partner, so replaying it does not download the file again (default 30, 0 to 365). 0 sends no cache header and the file is fetched on every play. Only the partner's own voice files are kept this way; a learner's own recording is never marked for keeping.",
        30, 0, 365, "days");
}
