using System.Text.Json;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Speaking;

/// <summary>
/// What the card says about how the consultation begins and what kind of results visit it is, derived on the server from the
/// card (owner handover "Speaking AI critical scoring fixes", 19 Nov 2026, item 2 of the patch sequence). The grader reads it
/// before applying any opening, results or closing expectation, so an examination that has already happened, a patient who is
/// already known, a routine results visit and a bad-news visit are never marked against one fixed consultation script.
/// Never inferred from the word "examination" alone: only an explicit completed-examination cue makes it a post-examination card.
/// </summary>
internal sealed record SpeakingScenarioContext(string Opening, string Results)
{
    // Opening
    internal const string PostExamination = "post_examination";
    internal const string ExaminationPlanned = "examination_planned";
    internal const string KnownPatient = "known_patient";
    internal const string FollowUp = "follow_up";
    internal const string FirstEncounter = "first_encounter";
    internal const string Unspecified = "unspecified";

    // Results
    internal const string NoResults = "none";
    internal const string RoutineResults = "routine_results";
    internal const string SensitiveNews = "sensitive_news";

    internal static SpeakingScenarioContext Derive(RolePlayCard card)
    {
        var text = SpeakingCardClassifier.CandidateText(new SpeakingCardClassifiable(
            ScenarioTitle: card.ScenarioTitle,
            Setting: card.Setting,
            Background: card.Background,
            Tasks: card.Tasks?.ToArray(),
            ClinicalTopic: card.ClinicalTopic,
            PatientEmotion: card.PatientEmotion,
            PatientName: card.PatientName,
            CandidateRole: card.CandidateRole,
            InterlocutorRole: card.InterlocutorRole,
            CommunicationGoal: card.CommunicationGoal));
        return Derive(card.PrimaryCategory, card.SecondaryTagsJson, text);
    }

    /// <summary>The pure rule, so the on-demand golden self-check can run it on written-out cards.</summary>
    internal static SpeakingScenarioContext Derive(string? primaryCategory, string? secondaryTagsJson, string cardText)
    {
        var knownOrReturning = Is(primaryCategory, "Already Known Patient") || Is(primaryCategory, "Second Visit / Follow-up");
        var sensitive = Is(primaryCategory, "Breaking Bad News") || HasTag(secondaryTagsJson, "Breaking Bad News");

        string opening;
        if (SpeakingCardClassifier.ExaminationCompleted(cardText) && (!knownOrReturning || Is(primaryCategory, "Examination Card")))
            opening = PostExamination;
        else if (Is(primaryCategory, "Already Known Patient")) opening = KnownPatient;
        else if (Is(primaryCategory, "Second Visit / Follow-up")) opening = FollowUp;
        else if (SpeakingCardClassifier.ExaminationPlanned(cardText)) opening = ExaminationPlanned; // an "Examination Card" label alone proves nothing either way
        else if (Is(primaryCategory, "First Visit") || Is(primaryCategory, "Emergency / Emergency Department")) opening = FirstEncounter;
        else opening = SpeakingCardClassifier.ReturnVisit(cardText) ? FollowUp : Unspecified;

        var returning = opening is FollowUp or KnownPatient;
        var results = sensitive
            ? SensitiveNews
            : (returning && SpeakingCardClassifier.ReturnsForResults(cardText)) ? RoutineResults : NoResults;
        return new SpeakingScenarioContext(opening, results);
    }

    /// <summary>The scenario block appended to the grader's user message after the card: the derived context and its plain-language consequences.</summary>
    /// <param name="label">Names the card in a two-card test (for example <c> OF ROLE-PLAY 1</c>); empty for a single card.</param>
    internal string ToPromptBlock(string label = "") => $"---- SCENARIO CONTEXT{label} (server-derived hidden marking guidance) ----\n"
        + JsonSerializer.Serialize(new { opening = Opening, results = Results, guidance = Guidance() }, PromptJson);

    // Relaxed escaping keeps apostrophes and quotation marks readable in the prompt instead of ' sequences.
    private static readonly JsonSerializerOptions PromptJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal IReadOnlyList<string> Guidance()
    {
        var lines = new List<string>
        {
            "Apply only the opening and results expectations below; the card background and the patient's replies decide what is appropriate, not a fixed consultation script.",
        };
        lines.Add(Opening switch
        {
            PostExamination => "The examination has already been completed before this role-play. No greeting or self-introduction is required (OET Clinical Communication guide). A direct transition such as \"Thank you for letting me examine you. Before we go any further, may I ask you a couple of questions about your condition?\" followed by an open question or the first task is a complete opening, and so is discussing the examination findings directly. Do not mention or penalise a missing introduction.",
            ExaminationPlanned => "An examination is still to come in this scenario, so explaining it and seeking consent is relevant. The opening follows the visit type on the card; do not assume the examination is already done.",
            KnownPatient => "The patient is already known to the clinician. A greeting alone is enough, \"As a reminder, I am Dr Smith\" is also fine, and \"I can see from my notes that you have come back for ...\" is valid. Do not require a first-visit introduction or a restart of the full history.",
            FollowUp => "This is a return or follow-up visit. A greeting alone is enough, repeating one's name is fine, and \"I can see from my notes that you have come back for ...\" is a valid way to establish the visit, followed by an open progress question such as \"How have you been since we last met?\". Do not require a restart of the full first-visit history.",
            FirstEncounter => "This is a first meeting: an appropriate greeting and introduction is credited, and a missing introduction may affect Relationship Building only if it is meaningful in context.",
            _ => "The card does not state the visit type: read its background. If it says the examination is already complete or the patient is already known, no first-visit introduction is required; otherwise credit an appropriate greeting and introduction without making it a deduction.",
        });
        lines.Add(Results switch
        {
            RoutineResults => "This is a routine results visit. \"I can see from my notes that you are here for the results of your tests. Is that right?\" followed by \"I have the results with me, and they show ...\" is valid, explained in accessible language with understanding checked and concerns answered. Do not require asking why the test was done, re-establishing the whole history, or asking about a support person.",
            SensitiveNews => "This is a sensitive or bad-news scenario: a support-person question, warning shots and room for the patient's reaction are appropriate.",
            _ => "No results visit is indicated: do not require or penalise any results-specific sequence.",
        });
        return lines;
    }

    private static bool Is(string? value, string expected)
        => string.Equals(value?.Trim(), expected, StringComparison.OrdinalIgnoreCase);

    private static bool HasTag(string? secondaryTagsJson, string tag)
    {
        if (string.IsNullOrWhiteSpace(secondaryTagsJson)) return false;
        try
        {
            var tags = JsonSerializer.Deserialize<string[]>(secondaryTagsJson);
            return tags is not null && tags.Any(t => string.Equals(t?.Trim(), tag, StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
