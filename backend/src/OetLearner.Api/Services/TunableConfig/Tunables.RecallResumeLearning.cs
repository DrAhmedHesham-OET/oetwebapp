namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Listening Recalls "Resume Learning" (owner brief 28 Nov 2026). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaRecalls = "Recalls";

    public static readonly Tunable<bool> RecallResumeLearningEnabled = Bool(
        "recalls.resume_learning_enabled", AreaRecalls, "Resume Learning (Listening Recalls)",
        "Saves each learner's place and studied words per recall set and shows the progress card, the Stop here bookmark and the Studied marks on Listening Recalls. Turn off to hide the card and buttons and stop saving; saved history is kept and returns when it is switched back on.",
        true);

    public static readonly Tunable<bool> RecallWordListNeedsPackage = Bool(
        "recalls.word_list_needs_recalls_package", AreaRecalls, "Full word list needs a package with Recalls",
        "On (default): the full Recall word list, flashcards and quizzes need a package that includes Listening Recalls, the same rule as audio and spelling; everyone else sees the free preview. Off: any active subscription sees the full word list. To give one candidate access, switch Recalls on for that candidate instead.",
        true);

    public static readonly Tunable<string> RecallPlaceholderDefinitions = Text(
        "recalls.placeholder_definitions", AreaRecalls, "Filler definitions hidden from learners",
        "Sentence beginnings that are filler, not a definition. A word whose stored definition starts with one of them (any capitals) shows no definition to learners; the stored text is not changed. Separate entries with |. Blank returns to the built-in list.",
        "A general OET vocabulary item used in healthcare communication."
        + "|A symptom or patient-reported complaint that may require clinical assessment."
        + "|A medical condition or diagnosis relevant to patient history and clinical communication."
        + "|A clinical test, procedure, treatment, or intervention used in healthcare."
        + "|A descriptive word or phrase used to characterise symptoms, severity, timing, feelings, or appearance."
        + "|A food, drink, supplement, or dietary item relevant to health advice or history-taking."
        + "|An occupation or professional role relevant to patient background information."
        + "|A medicine or therapeutic agent mentioned in healthcare communication."
        + "|A body part or anatomical structure relevant to clinical assessment."
        + "|A sport, exercise, or daily activity relevant to lifestyle history and patient advice."
        + "|A functional ability or sensory feature relevant to history-taking and clinical assessment."
        + "|An occupation or work-related term used in patient history-taking."
        + "|Means or is closely related to"
        + "|(pending");
}
