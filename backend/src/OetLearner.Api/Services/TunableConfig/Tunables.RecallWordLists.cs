namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Listening Recalls filter counts and duplicate review (owner brief 30 Nov 2026). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    public static readonly Tunable<bool> RecallShowFilterCounts = Bool(
        "recalls.show_filter_counts", AreaRecalls, "Word counts beside the Recall filters",
        "Shows the number of words beside each recall set, category and word list on Listening Recalls and Browse Vocabulary. The numbers are counted from the same words as the list on screen. Turn off to hide every number.",
        true);

    public static readonly Tunable<string> RecallDistinctWordPairs = Text(
        "recalls.distinct_word_pairs", AreaRecalls, "Look-alike words that are different words",
        "Pairs the Recall spelling audit must never offer to merge, because they are different words although they look like singular and plural. Write each pair as word=word and separate pairs with |. Capitals are ignored. Blank returns to the built-in list.",
        "sore=sores");
}
