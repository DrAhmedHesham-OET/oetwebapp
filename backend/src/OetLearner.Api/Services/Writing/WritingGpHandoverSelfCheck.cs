using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing.Review;

namespace OetLearner.Api.Services.Writing;

/// <summary>
/// Zero-cost regression probes for the owner's 18 December 2026 GP-handover addendum. These run inside
/// <see cref="WritingValidatorSelfCheck"/> on an admin click only. They prove deterministic contract facts (reader
/// classification, the shared policy text, and the reviewer evidence gate); they do not pretend to be the live
/// semantic grading run that still needs a provider call.
/// </summary>
public static class WritingGpHandoverSelfCheck
{
    private const string Group = "GP handover 18 Dec";
    private const string CheckId = "gp_handover_contract";

    private const string GpTask =
        "Using the information in the case notes, write a discharge letter to Dr Helen Moore, her regular GP, summarising Mrs Collins's recent admission.";
    private const string GpNotes =
        "Her regular GP is Dr Helen Moore.\nMedical history: osteoarthritis since 2010.\nSocial history: lives alone; retired teacher.\nDischarged home on 3 March.";
    private const string UnclearTask =
        "Using the information in the case notes, write a discharge letter to Dr Helen Moore, General Practitioner, Riverside Medical Centre, 8 Cowbridge Road, Cardiff, summarising Mrs Collins's treatment.";
    private const string UnclearNotes =
        "GP: Dr Helen Moore\nDischarged home on 3 March.";
    private const string NewGpTask =
        "Using the information in the case notes, write a discharge letter to Mrs Collins's new GP, Dr Helen Moore, summarising her treatment and ongoing care.";
    private const string ReviewLetter =
        "Dear Dr Moore,\nRe: Mrs Alison Collins\n\n"
        + "I am writing to update you on Mrs Collins's admission and discharge.\n\n"
        + "She has a history of osteoarthritis since 2010. She lives alone.\n\n"
        + "Please arrange a medication review.\n\n"
        + "Yours sincerely,\nDoctor";

    public static IReadOnlyList<WritingValidatorSelfCheck.CaseResult> Run(WritingRuleEngine engine)
    {
        var policy = WritingRev8HouseStyle.GpHandoverPolicy;
        var candidate = WritingRev8HouseStyle.CandidateGradingRules;
        var model = WritingRev8HouseStyle.ModelAnswerCanonicalRules;
        var review = WritingReviewPrompt.Build(
            new WritingReviewRequest(
                Guid.Empty, "self-check", 0, null, "practice", "medicine", "LT-DG", GpTask, GpNotes, ReviewLetter,
                new WritingReviewScores(2, 4, 5, 4, 5, 4, 300), "self-check", [], [], [], null,
                (_, _) => Task.CompletedTask, WritingReviewMode.Shadow),
            new WritingReviewOptions(), enhanced: false, issues: []);
        var shared = candidate.Contains(policy, StringComparison.Ordinal)
            && model.Contains(policy, StringComparison.Ordinal)
            && review.Contains("WR-GP-01", StringComparison.Ordinal)
            && review.Contains("WR-REQ-02", StringComparison.Ordinal)
            && review.Contains("WR-PUR-03", StringComparison.Ordinal);
        var known = WritingReaderKnowledge.Classify(GpTask, GpNotes, "LT-DG");
        var unclear = WritingReaderKnowledge.Classify(UnclearTask, UnclearNotes, "LT-DG");
        var fresh = WritingReaderKnowledge.Classify(NewGpTask, GpNotes, "LT-DG");
        var background = WritingReaderKnowledge.Review(GpTask, GpNotes.Split('\n'), ReviewLetter, "LT-DG");
        var accepted = ApplyAdded(withReason: true, withEvidence: true);
        var noReason = ApplyAdded(withReason: false, withEvidence: true);
        var noEvidence = ApplyAdded(withReason: true, withEvidence: false);

        var rows = new List<WritingValidatorSelfCheck.CaseResult>();

        void Add(string id, string title, bool ok, string detail)
            => rows.Add(new WritingValidatorSelfCheck.CaseResult(Group, $"{id} {title}", CheckId, true, ok, ok, detail));

        Add("G01", "existing GP; unrelated known history is recognised, not treated as missing",
            known.Relationship == WritingReaderRelationship.KnownTreatingDoctor
            && WritingReaderKnowledge.IsGpHandover(GpTask, GpNotes, "LT-DG")
            && background.KnownBackground.Count > 0,
            $"{known.Code}; known-background items {background.KnownBackground.Count}");
        Add("G02", "existing GP; unchanged-had medicines and established history stay omitted with no omission deduction",
            candidate.Contains("omitting unchanged, already-known history, habits or medicines costs nothing", StringComparison.Ordinal),
            "shared policy keeps established care out of the scored omission lane");
        Add("G03", "known background added at length remains reviewable for proportionate Conciseness & Clarity",
            candidate.Contains("Material repetition is a Conciseness & Clarity finding only", StringComparison.Ordinal)
            && background.KnownBackground.Any(x => x.Category == "medical history"),
            "the real reader review lists known background; the policy confines repetition to its own criterion");
        Add("G04", "relevant unchanged history remains permissible when needed for care, risk or continuation",
            candidate.Contains("unless task-required, new or changed, necessary for the next action, or safety-relevant", StringComparison.Ordinal),
            "shared policy retains the relevance exception");
        Add("G05", "changed or new medicines and essential actions stay required",
            candidate.Contains("new or changed", StringComparison.Ordinal)
            && candidate.Contains("Keep genuine omissions, false clinical facts, incorrect medicines, wrong recipients and unsafe changes detectable.", StringComparison.Ordinal),
            "shared policy preserves new/changed medicines and unsafe changes");
        Add("G06", "new GP receives relevant background and essential medicines; no blanket omission",
            fresh.Relationship == WritingReaderRelationship.NewDoctor
            && WritingReaderKnowledge.IsGpHandover(NewGpTask, GpNotes, "LT-DG")
            && WritingReaderKnowledge.PromptSection(fresh).Contains("current medicines with doses and allergies", StringComparison.Ordinal),
            fresh.Code + " / " + fresh.Evidence);
        Add("G07", "named GP without affirmative familiarity evidence is flagged for human review",
            unclear.Relationship == WritingReaderRelationship.Unclear && unclear.NeedsHumanReview
            && WritingReaderKnowledge.IsGpHandover(UnclearTask, UnclearNotes, "LT-DG")
            && !string.Equals(unclear.Code, "known_treating_doctor", StringComparison.Ordinal),
            unclear.Code + " / " + unclear.Evidence);
        Add("R01", "actionable requests before the closure plus a generic takeover close are accepted by the shared rule",
            policy.Contains("An unambiguous actionable instruction or recommendation in the body, discharge plan or closing paragraph counts", StringComparison.Ordinal)
            && policy.Contains("A generic takeover close is acceptable when the actions are clear elsewhere", StringComparison.Ordinal),
            "WR-REQ-02 present in candidate and reviewer rules");
        Add("R02", "moving the same content into the closing paragraph does not change its weight",
            policy.Contains("closing paragraph counts", StringComparison.Ordinal)
            && policy.Contains("Do not require a set phrase, a separate closing request, or repetition.", StringComparison.Ordinal),
            "no closure-location deduction in the shared rule");
        Add("R03", "a clear request only in the discharge plan is accepted once, without duplication",
            policy.Contains("discharge plan", StringComparison.Ordinal)
            && policy.Contains("or repetition", StringComparison.Ordinal),
            "WR-REQ-02 covers the discharge plan explicitly");
        Add("R04", "generic takeover alone does not supply an absent action; a missing-evidence review finding is refused",
            policy.Contains("does not supply an absent or unclear action", StringComparison.Ordinal)
            && policy.Contains("Without that evidence do not deduct", StringComparison.Ordinal)
            && !noReason && !noEvidence,
            "policy + evidence gate: missing reason/evidence was rejected");
        Add("R05", "passive-voice requests with clear assigned actions are not blanket errors",
            policy.Contains("including in the passive voice", StringComparison.Ordinal),
            "WR-REQ-02 assesses clarity, not the voice alone");
        Add("P01", "supported cancellation and relevant depression belong in the early central-purpose assessment",
            policy.Contains("signal it in the opening, with depression when source-supported and relevant to that purpose", StringComparison.Ordinal),
            "WR-PUR-03 case-specific wording present");
        Add("P02", "omission of the central cancellation cue receives proportionate single purpose/organisation feedback",
            policy.Contains("one proportionate Purpose or Organisation finding, not an automatic Major or duplicate Content deduction", StringComparison.Ordinal),
            "no invented automatic Major is authorised");
        Add("P03", "another discharge task is never forced to import a cancellation or depression fact",
            policy.Contains("Never import either fact into another case.", StringComparison.Ordinal),
            "WR-PUR-03 explicitly forbids a universal template");
        Add("X01", "fabricated facts, wrong recipients and unsafe distortions remain flaggable; unsupported GP evidence is rejected",
            policy.Contains("Keep genuine omissions, false clinical facts, incorrect medicines, wrong recipients and unsafe changes detectable.", StringComparison.Ordinal)
            && accepted && !noReason && !noEvidence,
            "shared safety carve-out; evidence-backed finding accepted, unsupported one rejected");
        Add("POLICY", "one versioned policy is carried by both grading lanes and reviewer v8 for all professions",
            WritingRev8HouseStyle.Version == "owner-review-2026-12-18.1" && shared,
            $"version {WritingRev8HouseStyle.Version}; candidate/model/reviewer copies agree");

        // Owner direction 19 Dec 2026: remove the false existing-GP discharge-plan warning that demanded unchanged
        // medicines/doses (WR-0130-B and WR-0020-B). The check still applies to a new or unconfirmed GP.
        var knownGpLetter = GpDischargeWithoutMedicines;
        var knownGpFinding = HasDischargePlanWarning(engine, GpTask, GpDischargeNotes, knownGpLetter, ExamProfession.Medicine);
        var knownGpNursingFinding = HasDischargePlanWarning(engine, GpTask, GpDischargeNotes, knownGpLetter, ExamProfession.Nursing);
        var unclearGpFinding = HasDischargePlanWarning(engine, UnclearTask, UnclearGpDischargeNotes, knownGpLetter, ExamProfession.Medicine);
        var newGpFinding = HasDischargePlanWarning(engine, NewGpTask, GpDischargeNotes, knownGpLetter, ExamProfession.Medicine);
        Add("W01", "known GP discharge: omitting unchanged medicines raises no discharge-plan warning (WR-0130-B / WR-0020-B)",
            !knownGpFinding && !knownGpNursingFinding,
            $"Medicine warning={knownGpFinding}; Nursing warning={knownGpNursingFinding}");
        Add("W02", "new or unconfirmed GP discharge without medicines still raises the discharge-plan warning",
            newGpFinding && unclearGpFinding,
            $"new GP warning={newGpFinding}; unconfirmed GP warning={unclearGpFinding}");
        return rows;
    }

    private const string GpDischargeNotes =
        "Her regular GP is Dr Helen Moore.\nRegular medicines: ramipril 5 mg once daily.\nMedical history: osteoarthritis since 2010.\nDischarged home on 3 March.";

    private const string UnclearGpDischargeNotes =
        "GP: Dr Helen Moore\nRegular medicines: ramipril 5 mg once daily.\nDischarged home on 3 March.";

    private const string GpDischargeWithoutMedicines =
        "Dear Dr Moore,\nRe: Mrs Collins\n\n"
        + "I am writing to update you on Mrs Collins's recent admission and discharge.\n\n"
        + "She was admitted on 1 March and discharged home on 3 March. Please review her in one week.\n\n"
        + "Yours sincerely,\nDoctor";

    private static bool HasDischargePlanWarning(
        WritingRuleEngine engine, string task, string notes, string letter, ExamProfession profession)
    {
        var profile = WritingReaderKnowledge.Classify(task, notes, "LT-DG");
        var findings = engine.Lint(new WritingLintInput(
            LetterText: letter,
            LetterType: "LT-DG",
            CaseNotesText: notes,
            TaskText: task,
            CaseNotesMarkers: WritingCaseNotesMarkerExtractor.Derive(notes),
            Profession: profession,
            ReaderProfile: profile));
        return findings.Any(f => f.RuleId.Contains("discharge_plan_present", StringComparison.Ordinal));
    }

    private static bool ApplyAdded(bool withReason, bool withEvidence)
    {
        const string evidenceLine = "Medical history: osteoarthritis since 2010.\nThe GP is asked to review the analgesia.";
        var notes = evidenceLine + "\nThe patient remains on regular analgesia.";
        const string task = "Using the information in the case notes, write a discharge letter to Dr Helen Moore, her regular GP.";
        const string letter = "Dear Dr Moore,\nRe: Mrs Collins\n\nI am writing to update you about her recent admission.\n\nYours sincerely,\nDoctor";
        var added = new WritingReviewAddedFinding(
            Criterion: "content", Severity: "major", Quote: "Medical history: osteoarthritis since 2010.",
            Message: "The case notes identify unchanged osteoarthritis that the known GP already holds.",
            Fix: null,
            Evidence: withEvidence ? "Medical history: osteoarthritis since 2010." : null,
            RuleId: "WR-GP-01",
            Reason: withReason ? "The patient's regular GP already holds this unchanged history; omission is not a content omission." : null);
        var decision = new WritingReviewDecision(
            "corrected", null, [], [added], [], null, [], null, [], null, [], "{}");
        var request = new WritingReviewRequest(
            Guid.Empty, "self-check", 0, null, "practice", "medicine", "LT-DG", task, notes, letter,
            new WritingReviewScores(2, 4, 5, 4, 5, 4, 300), "self-check", [], [], [], null,
            (_, _) => Task.CompletedTask, WritingReviewMode.Shadow);
        var outcome = WritingReviewApplier.Apply(request, decision, new WritingReviewOptions(), enhancedPass: false);
        return outcome.Findings.Count(x => x.Origin == WritingReviewFindingOrigin.Reviewer) == 1
            && outcome.Notes.Evidence.Count > 0;
    }
}
