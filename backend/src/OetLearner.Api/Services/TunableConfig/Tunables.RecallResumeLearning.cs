namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Listening Recalls "Resume Learning" (owner brief 28 Nov 2026). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaRecalls = "Recalls";

    public static readonly Tunable<bool> RecallResumeLearningEnabled = Bool(
        "recalls.resume_learning_enabled", AreaRecalls, "Resume Learning (Listening Recalls)",
        "Saves each learner's place and studied words per recall set and shows the progress card, the Stop here bookmark and Mark as studied on Listening Recalls. Turn off to hide the card and buttons and stop saving; saved history is kept and returns when it is switched back on.",
        true);
}
