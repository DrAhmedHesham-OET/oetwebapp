namespace OetLearner.Api.Services.Speaking;

/// <summary>
/// What every Speaking grader (the classic grader, the Full Mock grader, the v1.1 simulation assessor) and the
/// secondary reviewer must NOT penalise automatically (owner handover "Speaking AI critical scoring fixes", 19 Nov 2026).
/// One copy of the wording, so the grader prompt, the reviewer instructions and the user-message coaching rule cannot drift.
/// The nine official OET criteria stay the only scoring model: these guardrails remove false deductions, they add no criterion.
/// </summary>
internal static class SpeakingScoringGuardrails
{
    /// <summary>Recognised verbal empathy, as the grader and the reviewer are told to read it (examples, not a script).</summary>
    internal const string EmpathyPhrases =
        "'I understand your concern', 'I really appreciate your concern', 'I can see where you are coming from', "
        + "'It must be difficult for you', 'I totally understand your concern', 'I am really sorry about that', "
        + "'I'm really sorry to hear that'";

    /// <summary>
    /// The grader's numbered principles 15 onward (the classic principles 1-14 live in <c>AiGatewayService</c>).
    /// They take precedence over any rule wording below them, including a stale admin-published rulebook.
    /// </summary>
    internal static readonly string[] Principles =
    [
        // 1 - empathy
        "Recognised empathy is never penalised automatically. " + EmpathyPhrases + " and similar phrases are valid verbal empathy. A familiar or formulaic phrase is not \"robotic\", scripted or an error because it is familiar. Credit an appropriate acknowledgement of anxiety, fear, sadness or frustration under Relationship Building and the patient-perspective criterion, judging relevance to the patient's cue, sincerity of the response and the ongoing communication. When the patient expresses no worry or emotion, no empathy line is required. Only empathy that is mechanically repeated while ignoring what the patient actually said may justify coaching, and then the coaching must quote the candidate's own words.",
        // 2 - opening follows the card
        "The role card and the patient's responses decide what opening is appropriate: read the SCENARIO CONTEXT in the user message before applying any opening expectation. When the examination has already been completed, no greeting or self-introduction is required (OET Clinical Communication guide): a direct transition such as \"Thank you for letting me examine you. Before we go any further, may I ask you a couple of questions about your condition?\" followed by an open question or the first task is a complete opening, and so is discussing the examination findings directly; the thank-you sentence is a model, not a required string. For a patient already known to the clinician, or a return visit, a greeting alone is enough, \"As a reminder, I am Dr Smith\" is also fine, and \"I can see from my notes that you have come back for ...\" is a valid way to establish the visit, followed by an open progress question such as \"How have you been since we last met?\"; do not require a restart of the full first-visit history. A missing introduction matters only on a true first encounter, and then only when it is meaningful in context.",
        // 3 - results visits
        "No fixed OSCE-style sequence overrides the role card or the official descriptors. For a routine results visit, an efficient \"I can see from my notes that you are here for the results of your blood tests. Is that right?\" then \"I have the results with me, and they show ...\" is valid when the results are explained in accessible language, understanding is checked and concerns are answered: do not require asking why the test was done, or re-establishing the whole history, first. Asking what the patient already knows is helpful when relevant but never compulsory, and a question about a support person belongs to breaking bad news or emotionally sensitive results, not to routine ones.",
        // 4 - recap and concerns order
        "Asking for other questions or concerns before the recap, and recapping before asking, are both acceptable. Questions or concerns, then recap, then a purposeful close is a sound sequence, and no OET criterion requires one literal order, so never describe either order as a major or minor weakness. A new issue the patient raises must be addressed rather than ignored in order to deliver a memorised recap.",
        // 5 - immunisation
        "\"Immunisation\" and \"vaccination\" are common public-health words, not automatic jargon. Judge whether this particular patient understood the word and whether an explanation was needed; at most suggest \"vaccination\" (or, in informal British English, \"jabs\") as a minor style note under Appropriateness of language. Never apply a blanket deduction for the word itself.",
        // 6 - timing and closing
        "The five-minute discussion often ends mid-card. When time expires naturally, apply no automatic deduction for an unfinished task list or a missing scripted farewell; judge the language and communication that were demonstrated. Give timing or structure advice only where the performance shows a genuine problem with structure or timing. This does not permit ignoring a patient concern or the role card: weak coverage can only limit the positive evidence available.",
        // 7 - scoring vs coaching
        "Score with the nine official criteria only: no OSCE or checklist penalty, no rule counted as a cost of its own, and no repeated deduction across criteria for one event. If any rule in the rulebook reads as mandatory but conflicts with principles 15 to 20, these principles win. Every weakness, strength, drill and suggested phrase must be supported by the candidate's actual words in the transcript and by the card context: never say something was missing or wrong when the transcript shows it was done, and never write a negative comment about a valid expression.",
    ];

    /// <summary>One line for the user message's coaching rules: the false weaknesses that must never be reported.</summary>
    internal const string CoachingRule =
        "  * Every `priorityWeaknesses` and `drills` entry must be supported by the candidate's own words and by the card context (see SCENARIO CONTEXT). "
        + "Never report as a weakness: a recognised empathy phrase called \"robotic\"; a missing greeting or self-introduction where the scenario does not call for one; "
        + "the order of \"other questions or concerns\" and the recap; the word \"immunisation\" or \"vaccination\" as jargon; a question about why a routine test was done or about a support person on a routine results visit; "
        + "or an unfinished task list or missing farewell when time simply ran out. If the transcript shows a strength, never report the opposite.";

    /// <summary>The guardrails the secondary reviewer applies (it binds the reviewer exactly as it bound the first assessor).</summary>
    internal const string ReviewerBlock = """
          * Do not penalise valid communication. Recognised empathy ("I understand your concern", "I really appreciate your concern", "I can see where you are
            coming from", "It must be difficult for you", "I totally understand your concern", "I am really sorry about that") is valid verbal empathy, never
            "robotic" merely because it is familiar; no empathy line is required when the patient shows no concern. Read the SCENARIO CONTEXT: after a completed
            examination no greeting or self-introduction is required; for a known or returning patient a greeting alone is enough and "I can see from my notes
            ..." is valid; a routine results visit does not require asking why the test was done or asking about a support person. "Other questions or
            concerns" before the recap, or the recap before it, are both acceptable. "Immunisation" and "vaccination" are not automatic jargon. A discussion that
            ends mid-card when time expires earns no automatic deduction for an unfinished task list or a missing farewell. If the first assessor lowered a score,
            or wrote a rationale, weakness or drill, on any of these grounds, correct it. Do not add a weakness the transcript evidence does not show.
        """;

    /// <summary>
    /// Common public-health words that are never counted as medical jargon, whatever an admin-published rulebook or a
    /// card's authored lay-language list says (owner handover, item 05).
    /// </summary>
    private static readonly HashSet<string> NeverJargon = new(StringComparer.OrdinalIgnoreCase)
    {
        "immunisation", "immunization", "immunise", "immunize", "vaccination", "vaccinate", "vaccine", "vaccines", "jab", "jabs",
    };

    internal static bool IsNeverJargon(string? term) => !string.IsNullOrWhiteSpace(term) && NeverJargon.Contains(term.Trim());
}
