using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Writing;

/// <summary>
/// The regression matrix T01-T15 of the owner's P0 Model Answer handover (6 Nov 2026), run on an admin click as extra rows of the
/// Validator self-check (the same owner-confirmed carve-out): positive, negative and source-conflict cases through the REAL deployed
/// editorial check, sign-off rules and validator. All text here is invented. It never calls an AI provider, never touches the database,
/// never runs in CI and writes nothing. These rows are evidence for the code; they do not stand in for the per-letter review.
/// </summary>
public static class WritingModelAnswerEditorialSelfCheck
{
    private const string Group = "Accuracy audit";

    private static readonly ExamProfession[] Professions =
    [
        ExamProfession.Medicine, ExamProfession.Nursing, ExamProfession.Pharmacy, ExamProfession.Physiotherapy, ExamProfession.Dentistry,
        ExamProfession.Dietetics, ExamProfession.OccupationalTherapy, ExamProfession.Optometry, ExamProfession.Podiatry,
        ExamProfession.Radiography, ExamProfession.SpeechPathology,
    ];

    private const string GpTask =
        "Using the information given in the case notes, write to the patient's GP, Dr Ian Ward, Hill Medical Practice, 3 Hill Road, Newtown. Inform him of his patient's condition and why she needs a cardiology review on an outpatient basis.";

    private const string NewGpTask =
        "Using the information given in the case notes, write a letter to Mrs Lowe's new GP, Dr Ian Ward, Hill Medical Practice, 3 Hill Road, Newtown, asking him to continue her care.";

    private const string UnclearTask =
        "Write a referral letter to Dr Ian Ward, Medical Practitioner at Hill Medical Practice, 3 Hill Road, Newtown, requesting review of your patient.";

    private const string HistoryTask =
        "Using the information given in the case notes, write to the patient's GP, Dr Ian Ward, Hill Medical Practice, 3 Hill Road, Newtown, outlining her recent history and current medications.";

    private static readonly string[] CompletedNotes =
    [
        "Patient: Mrs Ada Lowe, aged 61, retired teacher",
        "Medical history: hypertension since 2001",
        "Diagnosed with coeliac disease in 1998; in remission since 1998",
        "Current medications: ramipril 5 mg daily",
        "Smokes 20 cigarettes a day",
        "6 May 2026: admitted for overnight observation with palpitations",
        "ECG showed frequent atrial ectopic beats",
        "Assessment: possible paroxysmal atrial fibrillation or possible thyroid disorder related to coeliac disease",
        "7 May 2026: patient discharged",
        "Plan: refer for outpatient cardiology review",
    ];

    private static string[] PlannedNotes => CompletedNotes.Select(l => l.Replace("7 May 2026: patient discharged", "7 May 2026: discharge patient tomorrow", StringComparison.Ordinal)).ToArray();

    private static readonly string[] NoAdmissionNotes =
    [
        "Patient: Mrs Ada Lowe, aged 61, retired teacher",
        "Seen in clinic on 6 May 2026 with palpitations",
        "ECG showed frequent atrial ectopic beats",
        "Plan: refer for outpatient cardiology review",
    ];

    private const string Finding =
        "Mrs Lowe presented on 6 May 2026 with palpitations and was admitted for overnight observation. An electrocardiogram showed frequent atrial ectopic beats.";

    private const string Reason =
        "Possible paroxysmal atrial fibrillation or a possible thyroid disorder is suspected, so she needs a cardiology review on an outpatient basis. She is being referred for this review.";

    private const string Contact = "Should there be any queries, kindly do not hesitate to contact me.";

    private static string Letter(params string[] paragraphs)
        => "Dr Ian Ward\nHill Medical Practice\n3 Hill Road\nNewtown\n\n7 May 2026\n\nDear Dr Ward,\nRe: Mrs Ada Lowe, aged 61\n\n"
            + string.Join("\n\n", paragraphs) + "\n\nYours sincerely,\n\nDoctor";

    private const string CompletedOpening = "I am writing to update you on Mrs Ada Lowe, who was discharged from our hospital today following an overnight admission, and to explain why she needs an outpatient cardiology review.";
    private const string PresentOpening = "I am writing to update you on Mrs Ada Lowe, who is being discharged from our hospital following an overnight admission, and to explain why she needs an outpatient cardiology review.";
    private const string CompressedOpening = "I am writing to update you regarding Mrs Ada Lowe, discharged today, and request your ongoing care pending outpatient cardiology review.";

    private static string Clean => Letter(CompletedOpening, Finding, Reason, Contact);

    private static IReadOnlyList<WritingEditorialFlag> Flags(string task, IReadOnlyList<string> notes, string letter, string letterType = "LT-DG")
        => WritingModelAnswerEditorialCheck.Review(task, notes, letter, letterType);

    private static (bool Actual, string Detail) Has(string code, string task, IReadOnlyList<string> notes, string letter, string letterType = "LT-DG")
    {
        var flags = Flags(task, notes, letter, letterType);
        return (flags.Any(f => f.Code == code), flags.Count == 0 ? "no flag" : string.Join(", ", flags.Select(f => f.Key)));
    }

    private static List<string> LintChecks(WritingRuleEngine engine, string letter, string letterType, IReadOnlyList<string> notes, string task, ExamProfession profession, bool isModelAnswer)
    {
        var caseNotes = string.Join("\n", notes);
        return engine.Lint(new WritingLintInput(
                LetterText: letter,
                LetterType: letterType,
                CaseNotesMarkers: WritingCaseNotesMarkerExtractor.Derive(caseNotes),
                CaseNotesText: caseNotes,
                TaskText: task,
                TodayDate: "7 May 2026",
                DateAnchor: LetterDateAnchor.Day,
                Profession: profession,
                IsModelAnswer: isModelAnswer))
            .Select(f => f.RuleId.StartsWith("BUILTIN.", StringComparison.Ordinal) ? f.RuleId["BUILTIN.".Length..] : engine.CheckIdForRule(profession, f.RuleId) ?? f.RuleId)
            .ToList();
    }

    private static WritingModelAnswerSignOffRequest Request(
        string decision = WritingModelAnswerSignOffDecision.Approved, string recipient = "known_treating_doctor", string? humanDecision = null,
        string source = "ocr_reading", string reviewerA = "Reviewer A", string reviewerB = "Reviewer B", IReadOnlyDictionary<string, string>? dispositions = null)
        => new(decision, "hash", recipient, "task names the patient's GP", humanDecision, "discharge_completed", "notes record the discharge",
            source, "PDF, task, notes and letter compared", null, null, dispositions, reviewerA, reviewerB, null, null, null);

    private static WritingModelAnswerSignOff SignOff(string text, string sourceHash = "source", string pdf = "pdf", string decision = WritingModelAnswerSignOffDecision.Approved, bool owner = false)
        => new()
        {
            AnswerSha256 = WritingModelAnswerSignOffs.Sha256(text),
            SourceContentHash = sourceHash,
            SourcePdfSha256 = pdf,
            Decision = decision,
            OwnerSignedAt = owner ? DateTimeOffset.UnixEpoch : null,
        };

    private static (bool Actual, string Detail) ReadsLiveAnswer()
    {
        // The per-submission snapshot of an older answer is on the report's side; the result must show the task's live answer.
        var report = new WritingAssessmentReportV11 { Status = WritingAssessmentV11Status.CandidateReady, CandidateReportVisible = true };
        var live = new WritingTaskModelAnswer
        {
            Status = WritingAssessmentModelAnswerStatus.Ready,
            IsCandidateVisible = true,
            ValidatorVersion = WritingRuleEngine.ValidatorVersion,
            ModelAnswerText = "REVIEWED TEXT",
        };
        var shown = WritingAssessmentV11ResultService.Map(report, live).ModelAnswer?.ModelAnswerText;
        var hidden = WritingAssessmentV11ResultService.Map(report, new WritingTaskModelAnswer
        {
            Status = WritingAssessmentModelAnswerStatus.HeldForReview,
            ModelAnswerText = "HELD TEXT",
        }).ModelAnswer;
        var ok = shown == "REVIEWED TEXT" && hidden is null;
        return (ok, ok ? "the result shows the live verified row and nothing for a held row" : "shown: " + shown);
    }

    private sealed record Row(string Id, string Name, string CheckId, bool Expected, Func<(bool Actual, string Detail)> Run);

    private static IEnumerable<Row> Rows(WritingRuleEngine engine)
    {
        // T01 Existing GP, unchanged history: no chronic-history dump; new findings kept.
        yield return new("T01", "A known GP told unchanged history is flagged", "known_background", true,
            () => Has("known_background", GpTask, CompletedNotes, Letter(CompletedOpening, Finding, Reason, "Mrs Lowe has hypertension, takes ramipril, 5 mg daily, and smokes twenty cigarettes daily.", Contact)));
        yield return new("T01", "New findings for a known GP are not flagged", "known_background", false,
            () => Has("known_background", GpTask, CompletedNotes, Clean));

        // T02 New GP needs history.
        yield return new("T02", "A new GP left without history or medicines is flagged", "new_reader_background_missing", true,
            () => Has("new_reader_background_missing", NewGpTask, CompletedNotes, Letter(CompletedOpening, Finding, Reason, Contact)));
        yield return new("T02", "A new GP given relevant history and medicines is not flagged", "new_reader_background_missing", false,
            () => Has("new_reader_background_missing", NewGpTask, CompletedNotes, Letter(CompletedOpening, Finding, Reason, "Mrs Lowe has hypertension and takes ramipril, 5 mg daily.", Contact)));

        // T03 Unclear GP relationship: human-review flag, no silent assumption.
        yield return new("T03", "An unstated GP relationship raises the human-review flag", "reader_unclear", true,
            () => Has("reader_unclear", UnclearTask, NoAdmissionNotes, Letter(Finding, Contact), "LT-RR"));
        yield return new("T03", "An approval without a human decision on the reader is refused", "sign_off", true,
            () =>
            {
                var refusals = WritingModelAnswerSignOffs.Refusals(Request(dispositions: new Dictionary<string, string>()), [], classifierUnclear: true);
                return (refusals.Any(r => r.Contains("human decision", StringComparison.Ordinal)), string.Join(" ", refusals));
            });
        yield return new("T03", "The same approval with a recorded human decision goes through", "sign_off", false,
            () =>
            {
                var refusals = WritingModelAnswerSignOffs.Refusals(Request(humanDecision: "Owner: treat as known"), [], classifierUnclear: true);
                return (refusals.Count > 0, refusals.Count == 0 ? "accepted" : string.Join(" ", refusals));
            });

        // T04 Task explicitly requests history.
        yield return new("T04", "A task asking for history, answered with none, is flagged despite the known GP", "task_history_missing", true,
            () => Has("task_history_missing", HistoryTask, CompletedNotes, Letter(CompletedOpening, Finding, Reason, Contact)));
        yield return new("T04", "The requested history given concisely is not flagged", "task_history_missing", false,
            () => Has("task_history_missing", HistoryTask, CompletedNotes, Letter(CompletedOpening, Finding, "Mrs Lowe has hypertension and takes ramipril, 5 mg daily.", Reason, Contact)));

        // T05 Current vs completed discharge; no invented transfer.
        yield return new("T05", "'Is being discharged' when the notes record the discharge as done is flagged", "discharge_tense", true,
            () => Has("discharge_tense", GpTask, CompletedNotes, Letter(PresentOpening, Finding, Reason, Contact)));
        yield return new("T05", "'Was discharged' when the notes record it as done is not flagged", "discharge_tense", false,
            () => Has("discharge_tense", GpTask, CompletedNotes, Clean));
        yield return new("T05", "'Was discharged' when the notes only plan it is flagged", "discharge_tense", true,
            () => Has("discharge_tense", GpTask, PlannedNotes, Clean));
        yield return new("T05", "'Is being discharged' when the notes plan it is not flagged", "discharge_tense", false,
            () => Has("discharge_tense", GpTask, PlannedNotes, Letter(PresentOpening, Finding, Reason, Contact)));
        yield return new("T05", "'Into your care' with no supported transfer is flagged", "into_care_unsupported", true,
            () => Has("into_care_unsupported", GpTask, CompletedNotes, Letter(CompletedOpening.Replace("from our hospital", "into your care", StringComparison.Ordinal), Finding, Reason, Contact)));
        yield return new("T05", "A compressed opening is flagged", "compressed_opening", true,
            () => Has("compressed_opening", GpTask, CompletedNotes, Letter(CompressedOpening, Finding, Reason, Contact)));

        // T06 No actual admission.
        yield return new("T06", "'Discharged' under LT-DG with no proven discharge is flagged", "discharge_unproven", true,
            () => Has("discharge_unproven", GpTask, NoAdmissionNotes, Letter(CompletedOpening, Reason, Contact)));
        yield return new("T06", "'Following admission' with no proven admission is flagged", "admission_unproven", true,
            () => Has("admission_unproven", GpTask, NoAdmissionNotes, Letter(CompletedOpening, Reason, Contact)));
        yield return new("T06", "A simple update with no proven admission raises neither flag", "discharge_unproven", false,
            () => Has("discharge_unproven", GpTask, NoAdmissionNotes, Letter("I am writing to update you on Mrs Ada Lowe, who was seen in clinic on 6 May 2026, and to explain why she needs an outpatient cardiology review.", Reason, Contact)));

        // T07 Duplicate request paraphrase.
        var repeatOpening = "I am writing to update you on Mrs Ada Lowe, who was discharged from our hospital today following an overnight admission, and to request your ongoing care pending outpatient cardiology review.";
        var repeatClosure = "I would be grateful if you could continue her ongoing care until her cardiology review.";
        yield return new("T07", "A closure repeating the introduction's request in other words is flagged", "closure_may_repeat_intro", true,
            () => Has("closure_may_repeat_intro", GpTask, CompletedNotes, Letter(repeatOpening, Finding, Reason, repeatClosure, Contact)));
        yield return new("T07", "A letter asking for a distinct documented step is not flagged", "closure_may_repeat_intro", false,
            () => Has("closure_may_repeat_intro", GpTask, CompletedNotes, Letter(repeatOpening, Finding, Reason, "I would be grateful if you could refer her for an echocardiogram.", Contact)));

        // T08 Only one justified request: nothing invented to satisfy a template.
        yield return new("T08", "With one request stated in the introduction the validator no longer demands a second", "closure_request_paragraph", false,
            () =>
            {
                var checks = LintChecks(engine, Clean, "LT-DG", CompletedNotes, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("closure_request_paragraph"), checks.Contains("closure_request_paragraph") ? "closure_request_paragraph fired" : "no closure_request_paragraph finding");
            });
        yield return new("T08", "GP handover may omit a second closure request when the documented action is already stated", "closure_no_request", false,
            () => Has("closure_no_request", GpTask, CompletedNotes, Clean));
        yield return new("T08", "An invented encouragement request is flagged", "closure_action_unsupported", true,
            () => Has("closure_action_unsupported", GpTask, CompletedNotes, Letter(CompletedOpening, Finding, Reason, "I would be grateful if you could encourage Mrs Lowe to attend her appointment.", Contact)));
        yield return new("T08", "An invented monitoring request is refused by the validator", "request_action_unsupported", true,
            () =>
            {
                var letter = Letter(CompletedOpening, Finding, Reason, "I would be grateful if you could monitor her electrolytes.", Contact);
                var checks = LintChecks(engine, letter, "LT-DG", CompletedNotes, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("request_action_unsupported"), string.Join(", ", checks.Distinct()));
            });

        // T09 The WR-0130 shape (invented wording): the live letter itself is judged in the register.
        var oldBackground = "Mrs Lowe has had hypertension since 2001, takes ramipril, 5 mg daily, and smokes twenty cigarettes daily.";
        var isolatedRemission = "Mrs Lowe's coeliac disease has been in remission since 1998.";
        yield return new("T09", "The long-background version is flagged as known background", "known_background", true,
            () =>
            {
                var flags = Flags(GpTask, CompletedNotes, Letter(CompressedOpening, Finding, Reason, oldBackground, Contact));
                return (flags.Any(f => f.Code == "known_background"), string.Join(", ", flags.Select(f => f.Key)));
            });
        yield return new("T09", "A stand-alone remote-remission paragraph needs a written relevance decision", "known_background", true,
            () => Has("known_background", GpTask, CompletedNotes, Letter(CompressedOpening, Finding, Reason, isolatedRemission, Contact)));
        yield return new("T09", "The same fact inside the sentence stating the differential is not flagged", "known_background", false,
            () => Has("known_background", GpTask, CompletedNotes, Letter(CompletedOpening, Finding, "Possible paroxysmal atrial fibrillation or a possible thyroid disorder related to her coeliac disease, which has been in remission since 1998, is suspected, so she needs a cardiology review on an outpatient basis.", Contact)));

        // T10 Medications, results and safety: no fabricated diagnoses, doses, routes, frequencies, interventions or dates.
        yield return new("T10", "A medicine frequency that disagrees with the notes is refused", "medication_frequency_source_mismatch", true,
            () =>
            {
                var letter = Letter(CompletedOpening, Finding, "Mrs Lowe takes ramipril, 5 mg four times daily.", Reason, Contact);
                var checks = LintChecks(engine, letter, "LT-DG", CompletedNotes, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("medication_frequency_source_mismatch"), string.Join(", ", checks.Distinct()));
            });
        yield return new("T10", "An invented treatment sentence is not grounded in the notes", "grounding", true,
            () =>
            {
                var result = WritingModelAnswerGroundingValidator.Validate(Letter(CompletedOpening, "Warfarin therapy was commenced, with regular haematology clinic attendance.", Contact), CompletedNotes);
                return (result.UnmappedSentences.Any(s => s.Contains("Warfarin", StringComparison.Ordinal)), string.Join(" | ", result.UnmappedSentences));
            });

        // T11 Medicine, Nursing, Pharmacy, Physiotherapy and every other profession: the same fixtures give the same answer.
        var ruleChecks = new HashSet<string>(StringComparer.Ordinal) { "closure_request_paragraph", "request_action_unsupported", "no_duplicated_request" };
        var invented = Letter(CompletedOpening, Finding, Reason, "I would be grateful if you could monitor her electrolytes.", Contact);
        yield return new("T11", "The request rules give one answer in every profession", "cross_profession", true,
            () =>
            {
                var signature = (ExamProfession p) => string.Join("|", new[] { Clean, invented }.Select(letter =>
                    string.Join(",", LintChecks(engine, letter, "LT-DG", CompletedNotes, GpTask, p, isModelAnswer: true).Where(ruleChecks.Contains).Distinct().OrderBy(x => x, StringComparer.Ordinal))));
                var first = signature(Professions[0]);
                var odd = Professions.Where(p => signature(p) != first).Select(p => p.ToString()).ToList();
                return (odd.Count == 0, odd.Count == 0 ? Professions.Length + " professions: " + first : "differs: " + string.Join(", ", odd));
            });

        // T12 Allied and rare professions, paper and scanned notes: the same release gate and source fidelity.
        yield return new("T12", "A sign-off that names no way of reading the source is refused", "sign_off", true,
            () =>
            {
                var refusals = WritingModelAnswerSignOffs.Refusals(Request(source: "none"), [], classifierUnclear: false);
                return (refusals.Count > 0, string.Join(" ", refusals));
            });
        yield return new("T12", "A scanned source read from the page image goes through the same gate", "sign_off", false,
            () =>
            {
                var refusals = WritingModelAnswerSignOffs.Refusals(Request(source: "page_image"), [], classifierUnclear: false);
                return (refusals.Count > 0, refusals.Count == 0 ? "accepted" : string.Join(" ", refusals));
            });
        yield return new("T12", "A flag with no written disposition blocks an approval, in any profession", "sign_off", true,
            () =>
            {
                var flags = Flags(GpTask, CompletedNotes, Letter(CompressedOpening, Finding, Reason, Contact));
                var refusals = WritingModelAnswerSignOffs.Refusals(Request(), flags, classifierUnclear: false);
                return (refusals.Any(r => r.Contains("no written disposition", StringComparison.Ordinal)), string.Join(" ", refusals));
            });
        yield return new("T12", "The second reviewer must be independent of the first", "sign_off", true,
            () =>
            {
                var refusals = WritingModelAnswerSignOffs.Refusals(Request(reviewerB: "reviewer a"), [], classifierUnclear: false);
                return (refusals.Any(r => r.Contains("independent", StringComparison.Ordinal)), string.Join(" ", refusals));
            });

        // T13 Candidate alternative English: house style is never a candidate penalty.
        yield return new("T13", "A candidate who repeats the request or adds a closure is not penalised by the request rules", "candidate_lane", false,
            () =>
            {
                var checks = LintChecks(engine, Letter(CompressedOpening, Finding, Reason, "I would be grateful if you could monitor her electrolytes.", Contact), "LT-DG", CompletedNotes, GpTask, ExamProfession.Medicine, isModelAnswer: false)
                    .Where(ruleChecks.Contains).Distinct().ToList();
                return (checks.Count > 0, checks.Count == 0 ? "no request finding in the candidate lane" : string.Join(", ", checks));
            });
        yield return new("T13", "The candidate rules say Model Answer similarity contributes nothing", "candidate_lane", true,
            () =>
            {
                var ok = WritingRev8HouseStyle.CandidateGradingRules.Contains("Model Answer similarity contributes ZERO", StringComparison.Ordinal)
                    && WritingRev8HouseStyle.CandidateGradingRules.Contains("28. Known reader", StringComparison.Ordinal)
                    && !WritingRev8HouseStyle.CandidateGradingRules.Contains("44. One justified request", StringComparison.Ordinal);
                return (ok, ok ? "the firewall stands and the Model Answer rules are not in the candidate rules" : "candidate rules changed");
            });

        // T14 Live answer version.
        yield return new("T14", "The candidate result reads the task's live verified answer", "live_answer", true, ReadsLiveAnswer);
        yield return new("T14", "A sign-off is current only for its exact text, source and PDF", "live_answer", true,
            () =>
            {
                var signOff = SignOff("text");
                var states = new[]
                {
                    WritingModelAnswerSignOffs.Describe(signOff, "text", "source", "pdf"),
                    WritingModelAnswerSignOffs.Describe(signOff, "changed", "source", "pdf"),
                    WritingModelAnswerSignOffs.Describe(signOff, "text", "changed", "pdf"),
                    WritingModelAnswerSignOffs.Describe(signOff, "text", "source", "changed"),
                    WritingModelAnswerSignOffs.Describe(SignOff("text", owner: true), "text", "source", "pdf"),
                };
                var expected = new List<string>
                {
                    WritingModelAnswerSignOffs.StateIndependentlyReviewed, WritingModelAnswerSignOffs.StateStale, WritingModelAnswerSignOffs.StateStale,
                    WritingModelAnswerSignOffs.StateStale, WritingModelAnswerSignOffs.StateOwnerSigned,
                };
                var ok = string.Join(",", states) == string.Join(",", expected);
                return (ok, string.Join(", ", states));
            });
        yield return new("T14", "An approved text with an open clinical question may go live but cannot be owner-signed", "live_answer", true,
            () =>
            {
                var signOff = SignOff("text");
                signOff.ExceptionRef = "open-question";
                var state = WritingModelAnswerSignOffs.Describe(signOff, "text", "source", "pdf");
                return (state == WritingModelAnswerSignOffs.StateOpenException && WritingModelAnswerSignOffs.AllowsPublishing(state), state);
            });
        yield return new("T14", "Only a current approval allows publishing", "live_answer", false,
            () =>
            {
                var blocked = new[]
                {
                    WritingModelAnswerSignOffs.StateAwaitingReview, WritingModelAnswerSignOffs.StateStale, WritingModelAnswerSignOffs.StateNeedsSourceReview,
                    WritingModelAnswerSignOffs.StateNeedsClinicalReview, WritingModelAnswerSignOffs.StateRejected,
                };
                var open = blocked.Where(WritingModelAnswerSignOffs.AllowsPublishing).ToList();
                return (open.Count > 0, open.Count == 0 ? "all five states refuse" : string.Join(", ", open));
            });

        // Validator weaknesses the audit exposed (every one only removes a false finding): the correct letter stays clean, and a real defect still fires.
        var dayEight = Letter(CompletedOpening, Finding, "Her haemoglobin will be checked on day 8.", Reason, Contact);
        yield return new("T15", "'Haemoglobin on day 8' is a date, not a value without a unit", "numerical_values_have_units", false,
            () =>
            {
                var checks = LintChecks(engine, dayEight, "LT-DG", CompletedNotes, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("numerical_values_have_units"), string.Join(", ", checks.Distinct()));
            });
        var unitless = new[] { "Patient: Mrs Ada Lowe, aged 61", "6 May 2026: admitted for overnight observation", "K+ = 4.0 on discharge", "7 May 2026: patient discharged" };
        var unitsNoted = new[] { "Patient: Mrs Ada Lowe, aged 61", "6 May 2026: admitted for overnight observation", "K+ = 4.0 mmol/L on discharge", "7 May 2026: patient discharged" };
        var potassium = Letter(CompletedOpening, "Her potassium level was 4.0 on discharge.", Reason, Contact);
        yield return new("T15", "A value the source prints without a unit is not given an invented one", "numerical_values_have_units", false,
            () =>
            {
                var checks = LintChecks(engine, potassium, "LT-DG", unitless, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("numerical_values_have_units"), string.Join(", ", checks.Distinct()));
            });
        yield return new("T15", "A value the source gives with a unit must keep it", "numerical_values_have_units", true,
            () =>
            {
                var checks = LintChecks(engine, potassium, "LT-DG", unitsNoted, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("numerical_values_have_units"), string.Join(", ", checks.Distinct()));
            });
        yield return new("T15", "A long or qualified role closes 'Yours faithfully'", "yours_sincerely_vs_faithfully", true,
            () =>
            {
                var ok = WritingRuleEngine.SalutationIsUnnamedRecipient("Dear ED Doctor,")
                    && WritingRuleEngine.SalutationIsUnnamedRecipient("Dear Community Midwifery Team,")
                    && WritingRuleEngine.SalutationIsUnnamedRecipient("Dear Maternal and Child Health Nurse,")
                    && !WritingRuleEngine.SalutationIsUnnamedRecipient("Dear Dr Ward,");
                return (ok, ok ? "roles recognised, a named doctor is still a person" : "salutation rule changed");
            });
        yield return new("T15", "A past 'at review on' visit is not a follow-up still to come", "closure_mentions_review_if_required", false,
            () =>
            {
                var marker = WritingCaseNotesMarkerExtractor.Derive("At review on 12 February 2026, neck pain had improved").FollowUpDate;
                return (marker is not null, marker ?? "no follow-up marker");
            });
        yield return new("T15", "'Review in 2 weeks' is still a follow-up", "closure_mentions_review_if_required", true,
            () =>
            {
                var marker = WritingCaseNotesMarkerExtractor.Derive("Review in 2 weeks").FollowUpDate;
                return (marker is not null, marker ?? "no follow-up marker");
            });
        yield return new("T15", "A documented follow-up left out of a Model Answer asks for a written decision, not a hard failure", "follow_up_not_mentioned", true,
            () => Has("follow_up_not_mentioned", GpTask, [.. CompletedNotes, "Review in 2 weeks"], Letter("I am writing to update you on Mrs Ada Lowe, who was discharged from our hospital today following an overnight admission.", Contact)));
        yield return new("T15", "'The dose depends on ...' is a complete sentence", "sentence_fragment", false,
            () =>
            {
                var checks = LintChecks(engine, Letter(CompletedOpening, Finding, "The dose depends on age and weight, up to seven squares.", Reason, Contact), "LT-DG", CompletedNotes, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("sentence_fragment"), string.Join(", ", checks.Distinct()));
            });
        yield return new("T15", "A child of 22 months takes no title on the Re: line", "re_line_full_name", false,
            () =>
            {
                string[] notes = ["Patient: Ann Ballard, 22 months old.", "Lives with her mother and brother", "6 May 2026: admitted with burns", "7 May 2026: patient discharged"];
                var letter = Letter(CompletedOpening, Finding, Reason, Contact).Replace("Re: Mrs Ada Lowe, aged 61", "Re: Ann Ballard, 22 months old", StringComparison.Ordinal);
                var checks = LintChecks(engine, letter, "LT-DG", notes, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("re_line_full_name"), string.Join(", ", checks.Distinct()));
            });
        yield return new("T15", "A patient the notes call a teenager takes no title on the Re: line", "re_line_full_name", false,
            () =>
            {
                string[] notes = ["Patient is Greg Whitby, a teenager.", "Father: Rob Whitby.", "6 May 2026: seen with severe acne"];
                var letter = Letter(CompletedOpening, Finding, Reason, Contact).Replace("Re: Mrs Ada Lowe, aged 61", "Re: Greg Whitby", StringComparison.Ordinal);
                var checks = LintChecks(engine, letter, "LT-RR", notes, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("re_line_full_name"), string.Join(", ", checks.Distinct()));
            });
        yield return new("T15", "'On discharge' in the notes proves a discharge", "discharge_language_unsupported", false,
            () =>
            {
                string[] notes = [.. NoAdmissionNotes, "On discharge she was advised to continue a low-fat diet"];
                var checks = LintChecks(engine, Letter(PresentOpening, Finding, Reason, Contact), "LT-RR", notes, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("discharge_language_unsupported"), string.Join(", ", checks.Distinct()));
            });
        yield return new("T15", "A discharge date grounds 'is being discharged today'", "grounding", false,
            () =>
            {
                var result = WritingModelAnswerGroundingValidator.Validate(Letter("After her admission on 10 July 2018, she is being discharged today."), ["Admission date: 10 July 2018; discharge date: 11 July 2018."]);
                return (result.UnmappedSentences.Count > 0, result.UnmappedSentences.Count == 0 ? "grounded" : string.Join(" | ", result.UnmappedSentences));
            });
        yield return new("T15", "'query arrhythmia' in the notes grounds 'a suspected arrhythmia' without the patient's full name", "grounding", false,
            () =>
            {
                var result = WritingModelAnswerGroundingValidator.Validate(Letter("I am writing to refer Mrs Lowe for assessment and management of a suspected arrhythmia."), ["Mrs Ann Lowe, DOB 15/07/1950, new patient.", "Diagnosis: query arrhythmia."]);
                return (result.UnmappedSentences.Count > 0, result.UnmappedSentences.Count == 0 ? "grounded" : string.Join(" | ", result.UnmappedSentences));
            });
        yield return new("T15", "A true sentence with a written date is grounded when the notes write the date in figures", "grounding", false,
            () =>
            {
                var result = WritingModelAnswerGroundingValidator.Validate(Letter("On 5 August 2026, Mrs Lowe's weight was 84 kg."), ["05/08/26 Dietetic assessment", "Weight 84 kg; BMI 28"]);
                return (result.UnmappedSentences.Count > 0, result.UnmappedSentences.Count == 0 ? "grounded" : string.Join(" | ", result.UnmappedSentences));
            });
        yield return new("T15", "A plain-English X-ray result is grounded in 'no pulmonary oedema on chest radiographs'", "grounding", false,
            () =>
            {
                var result = WritingModelAnswerGroundingValidator.Validate(Letter("Her chest X-rays showed no fluid in the lungs."), ["No pulmonary oedema on chest radiographs."]);
                return (result.UnmappedSentences.Count > 0, result.UnmappedSentences.Count == 0 ? "grounded" : string.Join(" | ", result.UnmappedSentences));
            });
        yield return new("T15", "'She now weighs ... previously' and an 'In addition' request are grounded in the weight and diagnosis notes", "grounding", false,
            () =>
            {
                var result = WritingModelAnswerGroundingValidator.Validate(Letter("She now weighs 11.4 kg, compared with 12.8 kg previously.", "In addition, I would appreciate your assessment of Mrs Lowe for possible pancreatitis."), ["Weight 11.4 kg", "Previous weight 12.8 kg", "Concurrent pancreatitis possible"]);
                return (result.UnmappedSentences.Count > 0, result.UnmappedSentences.Count == 0 ? "grounded" : string.Join(" | ", result.UnmappedSentences));
            });
        yield return new("T15", "A temperature in Fahrenheit carries its unit", "numerical_values_have_units", false,
            () =>
            {
                var checks = LintChecks(engine, Letter(CompletedOpening, Finding, "The hospital should be contacted if her temperature rises above 101 \u00b0F.", Reason, Contact), "LT-DG", CompletedNotes, GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("numerical_values_have_units"), string.Join(", ", checks.Distinct()));
            });
        yield return new("T15", "A signed consent form is a consent statement", "closure_mentions_consent_if_flagged", false,
            () =>
            {
                var checks = LintChecks(engine, Letter(CompletedOpening, Finding, "She signed the consent form.", Reason, Contact), "LT-DG", [.. CompletedNotes, "Patient signed the consent form"], GpTask, ExamProfession.Medicine, isModelAnswer: true);
                return (checks.Contains("closure_mentions_consent_if_flagged"), string.Join(", ", checks.Distinct()));
            });
        yield return new("T15", "GP handover may state the documented action only in the closure after a purpose-led opening", "intro_no_reader_action", false,
            () => Has("intro_no_reader_action", GpTask, CompletedNotes, Letter("I am writing to explain why Mrs Lowe needs an outpatient cardiology review.", Finding, Reason, "I would be grateful if you could arrange an echocardiogram.", Contact)));
        yield return new("T15", "A closure stating the Writing Task's own request is grounded in the task", "grounding", false,
            () =>
            {
                var closure = "I would be grateful if you could visit and assess her swallowing function and nutritional status.";
                var task = "Write to the community dietitian asking her to visit and assess swallowing function and nutritional status.";
                var result = WritingModelAnswerGroundingValidator.Validate(Letter(closure, Contact), [.. NoAdmissionNotes, task]);
                return (result.UnmappedSentences.Count > 0, result.UnmappedSentences.Count == 0 ? "grounded" : string.Join(" | ", result.UnmappedSentences));
            });

        // T15 Adverse injection: each confirmed defect class is put back, its check fires, and the clean control stays clean.
        foreach (var (code, injected) in new (string Code, string Letter)[]
                 {
                     ("compressed_opening", Letter(CompressedOpening, Finding, Reason, Contact)),
                     ("known_background", Letter(CompletedOpening, Finding, Reason, oldBackground, Contact)),
                     ("closure_action_unsupported", Letter(CompletedOpening, Finding, Reason, "I would be grateful if you could encourage Mrs Lowe to attend her appointment.", Contact)),
                     ("closure_may_repeat_intro", Letter(repeatOpening, Finding, Reason, repeatClosure, Contact)),
                     ("into_care_unsupported", Letter(CompletedOpening.Replace("from our hospital", "into your care", StringComparison.Ordinal), Finding, Reason, Contact)),
                 })
        {
            yield return new("T15", "Injected: " + code, code, true, () => Has(code, GpTask, CompletedNotes, injected));
            yield return new("T15", "Clean control: " + code, code, false, () => Has(code, GpTask, CompletedNotes, Clean));
        }
    }

    public static IEnumerable<WritingValidatorSelfCheck.CaseResult> Run(WritingRuleEngine engine)
    {
        foreach (var row in Rows(engine))
        {
            WritingValidatorSelfCheck.CaseResult result;
            try
            {
                var (actual, detail) = row.Run();
                result = new(Group, row.Id + ": " + row.Name, row.CheckId, row.Expected, actual, actual == row.Expected, detail);
            }
            catch (Exception ex)
            {
                result = new(Group, row.Id + ": " + row.Name, row.CheckId, row.Expected, false, false, "check crashed: " + ex.GetType().Name);
            }
            yield return result;
        }
    }
}
