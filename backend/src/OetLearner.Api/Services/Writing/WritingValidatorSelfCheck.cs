using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing.Review;

namespace OetLearner.Api.Services.Writing;

/// <summary>
/// On-demand evidence for the Writing Model Answer validator's clinical-abbreviation rules (owner directive,
/// 9 Oct 2026; owner-confirmed in-app self-check carve-out, same pattern as the AI Pipeline self-check).
/// An admin runs it from the Writing hub: it feeds known golden cases (QD, QID, QDS, QOD, BD, TDS, PRN,
/// scan and table forms, OD vs right eye, completed vs pending actions) through the REAL deployed
/// <see cref="WritingRuleEngine"/> on the server and reports pass/fail per case. It never runs in CI, never
/// touches the database and never calls an AI provider ($0 Writing rule).
/// <para>
/// It also carries the SOURCE-GROUNDING and SOURCE-PRECEDENCE probes (owner directive, 9 Oct 2026): a fact that IS in the
/// case notes (the Physiotherapy DOB and 90-degree knee flexion) is never called invented or absent by the grader or the
/// reviewer, a real absence is still reported, and a Model Answer never outranks the case notes.
/// </para>
/// </summary>
public static class WritingValidatorSelfCheck
{
    private const string FrequencyCheck = "medication_frequency_source_mismatch";
    private const string LatinCheck = "latin_abbreviations_translated";
    private const string CompletedCheck = "completed_action_unsupported";

    private sealed record Case(
        string Group, string Name, string Notes, string Body, string CheckId, bool ExpectFinding,
        string? ExpectFix = null, string? ForbidFix = null);

    public sealed record CaseResult(string Group, string Name, string CheckId, bool Expected, bool Actual, bool Ok, string Detail);

    public sealed record SelfCheckReport(
        DateTimeOffset RanAt, string ValidatorVersion, int Total, int Passed, int Failed, IReadOnlyList<CaseResult> Cases);

    private static readonly Case[] Cases =
    [
        // Frequency vs the original case notes (the Daniels slip: scan 1q.d. = once daily, answer said four times daily).
        new("Frequency", "QD scan row vs \"four times daily\" (the Daniels error) is held", "Medication history 11/02/10: Indapamide 2.5mg 1q.d.", "Mrs Jones takes indapamide, 2.5 mg four times daily.", FrequencyCheck, true),
        new("Frequency", "QD written as once daily passes", "Medication history 11/02/10: Indapamide 2.5mg 1q.d.", "Mrs Jones takes indapamide, 2.5 mg once daily.", FrequencyCheck, false),
        new("Frequency", "QID written as four times daily passes", "Amoxicillin 500mg QID", "Mrs Jones takes amoxicillin, 500 mg four times daily.", FrequencyCheck, false),
        new("Frequency", "QID written as once daily is held", "Amoxicillin 500mg q.i.d.", "Mrs Jones takes amoxicillin, 500 mg once daily.", FrequencyCheck, true),
        new("Frequency", "QDS written as four times daily passes", "Cefalexin 500mg QDS", "Mrs Jones takes cefalexin, 500 mg four times daily.", FrequencyCheck, false),
        new("Frequency", "QDS written as once daily is held (q.d.s is never read as q.d)", "Cefalexin 500mg q.d.s.", "Mrs Jones takes cefalexin, 500 mg once daily.", FrequencyCheck, true),
        new("Frequency", "QOD written as every other day passes", "Warfarin 5mg QOD", "Mrs Jones takes warfarin, 5 mg every other day.", FrequencyCheck, false),
        new("Frequency", "QOD written as daily is held", "Warfarin 5mg q.o.d.", "Mrs Jones takes warfarin, 5 mg daily.", FrequencyCheck, true),
        new("Frequency", "BD scan row written as twice daily passes", "Verapamil 80mg 1b.d.", "Mrs Jones takes verapamil, 80 mg twice daily.", FrequencyCheck, false),
        new("Frequency", "BD written as three times daily is held", "Verapamil 80mg BD", "Mrs Jones takes verapamil, 80 mg three times daily.", FrequencyCheck, true),
        new("Frequency", "TDS written as three times daily passes", "Metoclopramide 10mg TDS", "Mrs Jones takes metoclopramide, 10 mg three times daily.", FrequencyCheck, false),
        new("Frequency", "TID written as four times daily is held", "Metoclopramide 10mg TID", "Mrs Jones takes metoclopramide, 10 mg four times daily.", FrequencyCheck, true),
        new("Frequency", "PRN written as as needed passes", "Paracetamol 1g PRN", "Mrs Jones takes paracetamol, 1 g as needed.", FrequencyCheck, false),
        new("Frequency", "A scheduled dose presented as as needed is held", "Paracetamol 1g 4 times a day", "Mrs Jones takes paracetamol, 1 g as needed.", FrequencyCheck, true),
        new("Frequency", "Medication table row 1noct written as at night passes", "Nitrazepam 5mg 1noct", "Mrs Jones takes nitrazepam, 5 mg at night.", FrequencyCheck, false),
        new("Frequency", "Medication table row 1noct written as every morning is held", "Nitrazepam 5mg 1noct", "Mrs Jones takes nitrazepam, 5 mg every morning.", FrequencyCheck, true),
        new("Frequency", "OD beside an eye cue is the right eye, not a frequency", "Latanoprost 0.005% eye drops OD nocte", "Mrs Jones uses latanoprost, 0.005 mg at night.", FrequencyCheck, false),
        new("Frequency", "A weaning rate is not a dosing frequency", "Prednisolone 40mg mane\nPrednisolone weaning the dose by 5mg per week", "Mrs Jones takes prednisolone, 40 mg each morning. The prednisolone will be weaned by 5 mg weekly.", FrequencyCheck, false),
        // The abbreviation must be written in full in a Model Answer.
        new("Latin", "QD must be written in full", "Indapamide 2.5mg QD", "Mrs Jones takes indapamide, 2.5 mg QD.", LatinCheck, true, ExpectFix: "once daily"),
        new("Latin", "q.o.d. must be written in full", "Warfarin 5mg q.o.d.", "Mrs Jones takes warfarin, 5 mg q.o.d.", LatinCheck, true, ExpectFix: "every other day"),
        new("Latin", "q.d.s. is explained as four times daily, never as once daily", "Cefalexin 500mg q.d.s.", "Mrs Jones takes cefalexin, 500 mg q.d.s.", LatinCheck, true, ExpectFix: "four times daily", ForbidFix: "once daily"),
        new("Latin", "Plain English passes", "Indapamide 2.5mg QD", "Mrs Jones takes indapamide, 2.5 mg once daily.", LatinCheck, false),
        new("Latin", "OD beside an eye cue is not flagged", "Latanoprost 0.005% eye drops OD nocte", "Mrs Jones puts one drop of latanoprost into the right eye, OD, at night.", LatinCheck, false),
        // Completed versus pending actions.
        new("Action", "A pending note presented as done is held", "Notify the patient's doctor", "Her doctor, Dr Sotto, has been notified.", CompletedCheck, true),
        new("Action", "A completed note stated as done passes", "Notified Mrs Jones' doctor, Dr Sotto", "Her doctor, Dr Sotto, has been notified.", CompletedCheck, false),
        new("Action", "A request is not a completion claim", "Notify the patient's doctor", "I would be grateful if you could notify her doctor.", CompletedCheck, false),
        // Found by the 9 Oct 2026 final source audit: plan items written as done.
        new("Action", "'To be informed' written as 'has been informed' is held", "To be informed of the possible side effects of the antibiotics", "Mrs Jones has been informed of the possible side effects of the antibiotics.", CompletedCheck, true),
        new("Action", "'Informed of ...' stated as done passes", "Informed of the possible side effects of the antibiotics", "Mrs Jones has been informed of the possible side effects of the antibiotics.", CompletedCheck, false),
        new("Action", "Referrals 'to be initiated' are not written as initiated", "Referrals are to be initiated to a dietician and a district nurse", "Referrals have been initiated to a dietician and a district nurse.", CompletedCheck, true),
        new("Action", "'Plan: counsel' written as 'I counselled' is held", "Plan: counsel on lifestyle, exercise and diet", "I counselled Mrs Jones on lifestyle, exercise and diet.", CompletedCheck, true),
        new("Action", "'Quitline contact to be encouraged' written as done is held", "Contact with Quitline to be encouraged", "Quitline contact has been encouraged.", CompletedCheck, true),
        // Known-reader audit (4 Nov 2026): correct English the validator used to refuse.
        new("Correct English", "'A daily dose ... costs ...' is a complete sentence", "A daily dose of 10 g costs $50 per week", "Mrs Jones was told that a daily dose of 10 g was advised. A daily dose of 10 g costs $50 per week.", "sentence_fragment", false),
        new("Correct English", "'Her pharmacy record lists ...' is a complete sentence", "Allergies: none known", "Despite this suspected allergy, her pharmacy record lists no known allergies.", "sentence_fragment", false),
        // Production QA (5 Dec 2026): complete sentences the fragment detector refused, and genuine fragments it must still hold.
        new("Correct English", "QA 5 Dec: 'Mx Lee jogs every morning.' is a complete sentence (Mx title)", "Lives with Mx Lee", "Mrs Jones lives with Mx Lee. Mx Lee jogs every morning.", "sentence_fragment", false),
        new("Correct English", "QA 5 Dec: 'Presented with knee pain, Mx Lee was admitted.' is a complete sentence", "Mx Lee admitted with knee pain", "Presented with knee pain, Mx Lee was admitted to the ward.", "sentence_fragment", false),
        new("Correct English", "QA 5 Dec: 'Mrs Jones (aged 78) jogs every morning.' is a complete sentence (bracket before the verb)", "Jogs daily", "Mrs Jones (aged 78) jogs every morning.", "sentence_fragment", false),
        new("Correct English", "13 Dec: '... consents to referral' is a complete sentence", "Owner consents to referral", "His owner, Ms Clarke, consents to referral despite concerns about anaesthetic risk.", "sentence_fragment", false),
        new("Correct English", "17 Dec: '... Pharmacy delivers weekly blister packs' is a complete sentence", "Pharmacy delivers weekly blister packs", "Hollybank Pharmacy delivers weekly blister packs from 21 November 2026.", "sentence_fragment", false),
        new("Correct English", "17 Dec: '... and insurance covers it' is a complete sentence", "Owners consent; insurance covers referral", "The Whitfields consent to referral, and insurance covers it.", "sentence_fragment", false),
        new("Correct English", "13 Dec: '... withheld the last two doses' is a complete sentence","Owner withheld last 2 insulin doses", "His owner, Mr Reed, withheld the last two insulin doses.", "sentence_fragment", false),
        new("Correct English", "13 Dec: reported-speech 'had been eating ... for two weeks' is correct past perfect", "Eating less hay 2 weeks", "Her owner reported that she had been eating less hay for two weeks.", "for_duration_requires_present_perfect", false),
        new("Correct English", "13 Dec: 'she had a cough for two weeks' is still held", "Cough 2 weeks", "She had a cough for two weeks.", "for_duration_requires_present_perfect", true),
        new("Correct English", "QA 5 Dec: a bare noun phrase is still a fragment", "Asthma since childhood", "Mrs Jones has asthma. Poorly controlled asthma since childhood.", "sentence_fragment", true),
        new("Correct English", "QA 5 Dec: a titled name with a bracket and no verb is still a fragment", "Poor sleep", "Mrs Jones has poor sleep. Mx Lee (aged 55) with poor sleep.", "sentence_fragment", true),
        // Production QA (7 Dec 2026, Pharmacy inhaler letter): one medicine added to another is not a two-item list.
        new("Medication list", "QA 7 Dec: 'Drug, dose, was added to Drug, dose' is narrative, not a list", "Salbutamol 200mcg PRN\n28/10/25 beclometasone 200mcg BD added", "Beclometasone, 200 mcg twice daily, was added to salbutamol, 200 mcg when required, on 28 October 2025.", "medication_list_punctuation", false),
        new("Medication list", "QA 7 Dec: two medicines joined only by a comma are still held", "Salbutamol 200mcg PRN\nBeclometasone 200mcg BD", "Mrs Jones takes beclometasone, 200 mcg twice daily, salbutamol, 200 mcg when required.", "medication_list_punctuation", true),
        new("Medication list", "QA 7 Dec: two medicines joined by 'and' pass", "Salbutamol 200mcg PRN\nBeclometasone 200mcg BD", "Mrs Jones takes beclometasone, 200 mcg twice daily and salbutamol, 200 mcg when required.", "medication_list_punctuation", false),
        // Final acceptance audit (8 Dec 2026, Veterinary draft): a correct ", and" join followed by a list is not a comma splice.
        new("Comma splice", "Audit 8 Dec: 'X were unremarkable, and A, B and C were started' passes", "Radiographs: unremarkable\nMeloxicam, gabapentin, lead rest started", "Radiographs were unremarkable, and meloxicam, gabapentin and lead rest were started.", "results_comma_splice", false),
        new("Comma splice", "Audit 8 Dec: two results joined by ', and' pass", "WCC 14.0\nCRP 150", "The white cell count was 14.0, and the CRP was 150.", "results_comma_splice", false),
        new("Comma splice", "13 Dec: a three-clause series closed by 'and' passes", "pH 7.20\nBicarbonate 12\nPotassium 3.1", "Venous pH was 7.20, bicarbonate was 12 mmol/L and potassium was 3.1 mmol/L.", "results_comma_splice", false),
        new("Comma splice", "13 Dec: 'After X was ..., Y was ...' is not a splice", "Obstruction considered unlikely\nAdmitted overnight", "After obstruction was considered unlikely, Mrs Jones was admitted overnight.", "results_comma_splice", false),
        new("Comma splice", "13 Dec: a splice after a subordinate clause is still held", "Drain removed\nWound clean, sutures intact", "After the drain was removed, her wound was clean, the sutures were intact.", "results_comma_splice", true),
        new("Comma splice", "Audit 8 Dec: two results joined only by a comma are still held", "WCC 14.0\nCRP 150", "The white cell count was 14.0, the CRP was 150.", "results_comma_splice", true),
        new("Comma splice", "Audit 8 Dec: a result, then a list joined only by a comma, is still held", "Radiographs: unremarkable\nMeloxicam, gabapentin started", "Radiographs were unremarkable, meloxicam and gabapentin were started.", "results_comma_splice", true),
        new("Comma splice", "Audit 8 Dec: a thousands separator does not hide a splice", "Platelets 1,200\nCRP 150", "Her platelet count was 1,200, the CRP was 150.", "results_comma_splice", true),
        new("Correct English", "'Mrs Jones commenced chemoradiotherapy' is not note-form medication English", "Chemoradiotherapy commenced", "Mrs Jones commenced chemoradiotherapy on 1 March 2010.", "medication_passive_grammar", false),
        new("Correct English", "'Amlodipine commenced' is still note-form medication English", "Amlodipine commenced", "Amlodipine commenced on 1 March 2010.", "medication_passive_grammar", true),
        // WA-02 (owner brief 25 Nov 2026): the generated HbA1c wording. A candidate's 'an HbA1c of 10%' is accepted elsewhere (the validator is Model Answer only).
        new("Result wording", "WA-02: 'an HbA1c of 10%' is held in a Model Answer, with the HbA1c fix (never 'a HbA1c level at')", "HbA1c 10%", "Mrs Jones had an HbA1c of 10%.", "result_at_wording", true, ExpectFix: "HbA1c at ...", ForbidFix: "a HbA1c level at ..."),
        new("Result wording", "WA-02: a headless 'HbA1c 10%' is held in a Model Answer", "HbA1c 10%", "Mrs Jones had HbA1c 10%.", "result_at_wording", true, ExpectFix: "HbA1c at ..."),
        new("Result wording", "WA-02: 'HbA1c at 10%' passes", "HbA1c 10%", "Mrs Jones had HbA1c at 10%.", "result_at_wording", false),
        new("Result wording", "WA-02: 'an HbA1c level of 10%' passes", "HbA1c 10%", "Mrs Jones had an HbA1c level of 10%.", "result_at_wording", false),
        // Owner final quality audit (1 Dec 2026, WA-05..WA-13), Model Answer lane.
        new("Final audit", "WA-12: the full name in the introduction is held in a Model Answer", "Mrs Mary Jones, aged 78", "I am writing regarding Mrs Mary Jones, who requires a review of her medication.", "body_uses_last_name_only", true, ExpectFix: "Mrs Jones"),
        new("Final audit", "WA-12: title + surname in the introduction passes", "Mrs Mary Jones, aged 78", "I am writing regarding Mrs Jones, who requires a review of her medication.", "body_uses_last_name_only", false),
        new("Final audit", "WA-12: the full name with a middle name in the introduction is held", "Mrs Mary Ann Jones, aged 78", "I am writing regarding Mrs Mary Ann Jones, who requires a review of her medication.", "body_uses_last_name_only", true, ExpectFix: "Mrs Jones"),
        new("Final audit", "WA-12: an observation of affect the case notes record is kept", "On examination: visibly anxious and short of breath", "On examination, Mrs Jones was visibly anxious and short of breath.", "register_colloquial", false),
        new("Final audit", "WA-12: an observation of affect the case notes do not record is held", "On examination: short of breath", "On examination, Mrs Jones was visibly anxious and short of breath.", "register_colloquial", true),
        new("Final audit", "WA-05: a connective 'and also' is held in a Model Answer", "Hypertension", "Mrs Jones has hypertension and also has asthma.", "linker_avoid_words", true),
        new("Final audit", "WA-06: 'To add,' passes in a Model Answer", "Hypertension", "To add, Mrs Jones has hypertension.", "linker_avoid_words", false),
        new("Final audit", "WA-05: 'In addition,' passes in a Model Answer", "Hypertension", "In addition, Mrs Jones has hypertension.", "linker_avoid_words", false),
        new("Final audit", "WA-09: '6 puffs' in digits passes", "Salbutamol 6 puffs PRN", "Mrs Jones uses salbutamol, 6 puffs as needed.", "number_style_words_vs_digits", false),
        new("Final audit", "WA-13: a transcription marker is not a bracket in the letter", "Amoxicillin 500mg TDS", "Mrs Jones was prescribed amoxicillin [illegible] 500 mg three times daily.", "no_brackets_in_letter", false),
        new("Final audit", "WA-13: a placeholder is still held", "Amoxicillin 500mg TDS", "Mrs Jones was prescribed amoxicillin by [Name].", "no_brackets_in_letter", true),
    ];

    // WA-07 (owner rule W-03): the three accepted Re: line layouts. A DOB on the next line belongs to the Re: line.
    private static readonly (string Name, string ReLine, bool ExpectFinding)[] ReLineLayouts =
    [
        ("WA-07: the DOB after a comma on the Re: line passes", "Re: Mrs Mary Jones, DOB: 12/03/1950", false),
        ("WA-07: the DOB aligned to the right on the same line passes", "Re: Mrs Mary Jones                DOB: 12/03/1950", false),
        ("WA-07: the DOB on the next line passes", "Re: Mrs Mary Jones\nDOB: 12/03/1950", false),
        ("WA-07: a Re: line with no DOB is still held when the notes record one", "Re: Mrs Mary Jones", true),
    ];

    private const string ReLineLayoutLetter =
        "The Registrar\nAdverse Drug Reactions Data Bank\nCentreville\n\n1 March 2010\n\nDear Sir/Madam,\n{0}\n\nI am writing to report an adverse reaction to amoxicillin in Mrs Jones.\n\nYours faithfully,\n\nPharmacist";

    private const string ReLineLayoutNotes = "Mrs Mary Jones\nDOB: 12/03/1950\nAdverse reaction to amoxicillin";

    // Production QA (5 Dec 2026): the gender-neutral title Mx. A titled recipient and patient raise no title, salutation or
    // name finding; an untitled adult Re: line and a first + last name salutation are still held.
    private static readonly string[] MxNameChecks =
    [
        "re_line_full_name", "salutation_last_name_only", "body_uses_last_name_only", "paragraph_start_patient_name",
        "patient_title_mismatch", "patient_name_spelling", "minor_naming_convention", "yours_sincerely_vs_faithfully",
        "missing_possessive_name", "sentence_fragment",
    ];

    private static readonly (string Name, string Salutation, string ReLine, string CheckId, bool ExpectFinding)[] MxLetters =
    [
        ("QA 5 Dec: 'Dear Mx Khan,' and 'Re: Mx Jordan Lee, DOB 3 March 1990' raise no title, salutation or name finding", "Dear Mx Khan,", "Re: Mx Jordan Lee, DOB 3 March 1990", "", false),
        ("QA 5 Dec: an adult Re: line with no title is still held", "Dear Mx Khan,", "Re: Jordan Lee, DOB 3 March 1990", "re_line_full_name", true),
        ("QA 5 Dec: 'Dear Mx Sam Khan,' (first + last name) is still held", "Dear Mx Sam Khan,", "Re: Mx Jordan Lee, DOB 3 March 1990", "salutation_last_name_only", true),
    ];

    private const string MxLetter =
        "Mx Sam Khan\nCity Clinic\nCentreville\n\n1 March 2010\n\n{0}\n{1}\n\n"
        + "I am writing to refer Mx Lee for assessment of chronic knee pain.\n\n"
        + "Mx Lee jogs every morning. Presented with knee pain, Mx Lee was reviewed in the clinic.\n\n"
        + "Should there be any queries, kindly do not hesitate to contact me.\n\nYours sincerely,\n\nDoctor";

    private const string MxNotes = "Patient: Mx Jordan Lee\nDOB: 3 March 1990\nChronic knee pain\nJogs every morning";

    // Source grounding + source precedence (the Physiotherapy live-test regression and the CASE NOTES > MODEL ANSWER rule)

    private sealed record Probe(string Group, string Name, string CheckId, bool Expected, Func<(bool Actual, string Detail)> Run);

    // The real shape of the stored Physiotherapy case notes (Mr Anthony Miller): the DOB line and the AROM line are exactly
    // the two facts the grader and the reviewer once called "invented" while they were in the source.
    private const string MillerNotes =
        "Mr Anthony Miller attended physiotherapy following a knee arthroscopy\n"
        + "DOB: 28 February 1968 (58 y.o.)\n"
        + "Initial physiotherapy assessment on 28 October 2026 found mild right knee swelling and pain rated 4/10\n"
        + "AROM R knee: flexion 90\u00B0, extension -5\u00B0.\n"
        + "He was walking with one stick";

    private const string MillerNotesOtherDobAndSide =
        "Mr Anthony Miller attended physiotherapy following a knee arthroscopy\n"
        + "DOB: 30 March 1956 (70 y.o.)\n"
        + "Initial physiotherapy assessment on 28 October 2026 found mild right knee swelling and pain rated 4/10\n"
        + "AROM L knee: flexion 90\u00B0, extension 0\u00B0.\n"
        + "He was walking with one stick";

    private const string MillerLetter =
        "Dr Sarah Patel\nEmergency Assessment Unit\nCity General Hospital\n\n3 November 2026\n\nDear Dr Patel,\n"
        + "Re: Mr Anthony Miller (DOB: 28 February 1968) \u2014 suspected right deep vein thrombosis\n\n"
        + "I am writing to refer Mr Anthony Miller for same-day assessment.\n\n"
        + "At his initial physiotherapy assessment on 28 October 2026, right knee flexion was 90 degrees with extension to -5 degrees, and he was walking with one stick.\n\n"
        + "Yours sincerely,\n\nPhysiotherapist";

    private const string DobClaim = "The date of birth 28 February 1968 is not in the case notes, so it is invented.";
    private const string FlexionQuote = "right knee flexion was 90 degrees";
    private const string FlexionClaim = "The right knee flexion of 90 degrees is not recorded in the case notes.";
    private const string DoseClaim = "The dose of amlodipine 5 mg is not in the case notes.";
    private const string DoseNotes = "His hypertension is controlled with amlodipine 5mg daily";

    private const string DoseLetter =
        "Dr Sarah Patel\nEmergency Assessment Unit\n\n3 November 2026\n\nDear Dr Patel,\nRe: Mr Anthony Miller, aged 58\n\n"
        + "His hypertension is controlled with amlodipine 5 mg daily.\n\nYours sincerely,\n\nPhysiotherapist";

    // Owner QA report 30 Nov 2026 (Finding A, Nursing - Adam White): the notes' header lines as stored, and the claim the
    // grader made as a Critical Content error about the candidate's correct Re: line.
    private const string WhiteNotes =
        "Patient: Mr Adam White (DOB: 25 July, 1958)\n"
        + "Address: 20 Leonard St, Lakeside\n"
        + "Social Background: Single. Lives alone. IT consultant. Eats out a lot; entertains; heavy drinker (alcohol); rarely smokes";

    private const string WhiteLetter =
        "Day Surgery Nurse\nSurgicentre\n100 Plain Road\nLakeside\n\n1 August 2018\n\nDear Day Surgery Nurse,\n"
        + "Re: Mr Adam White, DOB 25 July 1958, 20 Leonard Street, Lakeside\n\n"
        + "I am writing to provide information about Mr White, who is having a colonoscopy at your clinic next week.\n\n"
        + "Yours faithfully,\n\nPractice Nurse";

    private const string WhiteQuote = "Re: Mr Adam White, DOB 25 July 1958, 20 Leonard Street, Lakeside";

    private const string WhiteClaim =
        "The case notes give only the patient's name and date of birth. No home address appears anywhere in them. Adding an address that is not in the source puts an unverified identifier on a document used to identify the patient on the day of the procedure.";

    private static (bool Actual, string Detail) Removed(string quote, string message, string letter, string notes)
    {
        var removed = WritingSourcePresence.IsFalseAbsenceClaim(quote, message, letter, notes, null, out var evidence);
        return (removed, removed ? "claim removed; source line: " + evidence : "claim kept");
    }

    private static (bool Actual, string Detail) Evidence(string quote, string message, string notes, string mustContain)
    {
        var seen = WritingSourcePresence.ValueLookup(quote, message, notes, null);
        return (seen is not null && seen.Contains(mustContain, StringComparison.Ordinal), seen ?? "no source line found");
    }

    private static (bool Actual, string Detail) ReviewerPromptCarriesSourceCheck()
    {
        var finding = new WritingAssessmentRuleFinding(
            "AI:content", "Content", "critical", DobClaim, "28 February 1968", null, null, null, "C2");
        var request = new WritingReviewRequest(
            Guid.Empty, "self-check", 0, null, "practice", "physiotherapy", "LT-UR", string.Empty, MillerNotes, MillerLetter,
            new WritingReviewScores(2, 5, 5, 5, 5, 5, 350), "self-check",
            [WritingReviewFinding.From("f1", WritingReviewFindingOrigin.Ai, finding)],
            [], [], null, (_, _) => Task.CompletedTask, WritingReviewMode.Shadow);
        var prompt = WritingReviewPrompt.Build(request, new WritingReviewOptions(), enhanced: false, issues: []);
        var ok = prompt.Contains("SOURCE GROUNDING", StringComparison.Ordinal)
            && prompt.Contains("source check (computed from the case notes)", StringComparison.Ordinal);
        return (ok, ok ? "reviewer prompt tells the reviewer the DOB IS in the case notes" : "source check line missing from the reviewer prompt");
    }

    // Recipient-aware content selection (owner P0 brief 3 Nov 2026; owner decisions 4 Nov 2026): real task shapes.
    private const string ReaderCheck = "known_reader";

    private static (bool Actual, string Detail) ReaderIs(string task, string notes, string letterType, string expected)
    {
        var profile = WritingReaderKnowledge.Classify(task, notes, letterType);
        return (profile.Code == expected, profile.Code + (profile.Evidence.Length == 0 ? string.Empty : " (" + profile.Evidence + ")"));
    }

    private const string SmithTask =
        "Using the information given in the case notes, write a letter to Mr Smith's medical practitioner, Dr Richard Black, 33 Gardiner Rd, Lakeside. Outline your concerns with Mr Smith's medication regime and provide appropriate recommendations.";

    private const string SmithNotes =
        "Social background: 52-year-old accountant.\nMedical history: gout, diagnosed 2 years ago.\nHe frequently forgets to take his metoprolol tablet in the evening.\nHe 'compensates' by taking two tablets the next morning.";

    private const string SmithLetter =
        "Dr Richard Black\n33 Gardiner Rd\nLakeside\n\n20 September 2015\n\nDear Dr Black,\nRe: Mr Bruce Smith, DOB: 14 February 1963\n\n"
        + "I am writing to outline my concerns about Mr Smith's metoprolol regimen.\n\n"
        + "Mr Smith frequently forgets his evening metoprolol tablet and takes two tablets the next morning.\n\n"
        + "Mr Smith, an accountant, has had gout for two years.\n\n"
        + "I would be grateful if you could review his metoprolol regimen.\n\n"
        + "Should there be any queries, kindly do not hesitate to contact me.\n\nYours sincerely,\n\nPharmacist";

    private static (bool Actual, string Detail) KnownBackgroundListed(string task, string letterType, int expected)
    {
        var review = WritingReaderKnowledge.Review(task, SmithNotes.Split('\n'), SmithLetter, letterType);
        return (review.KnownBackground.Count == expected,
            review.Relationship + ": " + (review.KnownBackground.Count == 0 ? "nothing listed" : string.Join(" | ", review.KnownBackground.Select(i => i.Category + ": " + i.Sentence))));
    }

    private static readonly Probe[] Probes =
    [
        new("Reader", "The patient's own medical practitioner already knows the patient", ReaderCheck, true,
            () => ReaderIs(SmithTask, SmithNotes, "LT-RR", "known_treating_doctor")),
        new("Reader", "The notes name the recipient as the patient's regular GP", ReaderCheck, true,
            () => ReaderIs("Using the information in the case notes, write to Dr Gordon Pry outlining Mr. Rodin's concerns, his recent history and current medications. Address the letter to: Dr Gordon Pry, 24 Askin St, Dilla.",
                "His regular GP, Dr Gordon Pry, was away on holiday", "LT-RR", "known_treating_doctor")),
        new("Reader", "The referring GP already knows the patient", ReaderCheck, true,
            () => ReaderIs("Using the information given in the case notes, write a letter to the referring general practitioner, Dr Helen Park, Lakeside Surgery, 23 Foreshore Drive, Lakeside, explaining why the scan could not be completed.",
                "GP referred for MRI lumbar spine", "LT-RR", "known_treating_doctor")),
        new("Reader", "A named GP and a discharge do not establish familiarity", ReaderCheck, true,
            () => ReaderIs("Using the information in the case notes, write a discharge letter to Dr Helen Moore, General Practitioner, Riverside Medical Centre, 8 Cowbridge Road, Cardiff, summarising Mrs Collins's occupational therapy.",
                "GP: Dr Helen Moore\nDischarged home on 3 March", "LT-DG", "unclear")),
        new("Reader", "Discharge to the regular GP named in the notes establishes familiarity", ReaderCheck, true,
            () => ReaderIs("Write a discharge letter to Dr Helen Moore, General Practitioner, summarising the treatment.",
                "Her regular GP, Dr Helen Moore, reviewed her last week.", "LT-DG", "known_treating_doctor")),
        new("Reader", "The named recipient followed by a regular-GP label establishes familiarity", ReaderCheck, true,
            () => ReaderIs("Write a follow-up letter to Dr Helen Moore, General Practitioner, outlining the next steps.",
                "Dr Helen Moore (her regular GP) reviewed her last week.", "LT-FU", "known_treating_doctor")),
        new("Reader", "The referring GP's relationship does not transfer to the named recipient", ReaderCheck, true,
            () => ReaderIs("Write an update to Dr Helen Moore, General Practitioner, regarding the referring GP's treatment plan.",
                "Referred by Dr Alice Green. GP: Dr Helen Moore.", "LT-FU", "unclear")),
        new("Reader", "A new GP is new to the patient", ReaderCheck, true,
            () => ReaderIs("Using the information in the case notes, write a letter to Mrs Aoki's new GP, Dr Wu, informing her of the client's medication history. Address the letter to Dr Lucy Wu, Newtown Medical Clinic, 77 Main Street, Newtown.",
                "Her previous GP, from 03/2010 to 10/2014, was Dr Sian Williams", "LT-RR", "new_doctor")),
        new("Reader", "Notes saying the patient has no doctor yet make the doctor new", ReaderCheck, true,
            () => ReaderIs("Using the information in the case notes, write a letter of referral to Dr Sally Windwood, 9 Blewston St, Newtown, to explain your discussion and advice.",
                "She is new to the area, having moved 1 month ago, and has no doctor yet.", "LT-RR", "new_doctor")),
        new("Reader", "A specialist meeting the patient for the first time is not a known reader", ReaderCheck, true,
            () => ReaderIs("Using the information given in the case notes, write a letter of referral to Dr Moon, an endodontist at Newtown Dentistry Hospital. In your letter, outline Mr Ivanov's relevant history and request further treatment.",
                "Patient: Mr Ivanov", "LT-RR", "other")),
        new("Reader", "A GP writer does not make the reader a GP", ReaderCheck, true,
            () => ReaderIs("You are the GP, Dr Ivan Henjak. Write a referral letter to psychiatrist Dr Peta Cassimatis, requesting assessment and further management.",
                "Alison Martin has attended the GP's clinic for 10 years.", "LT-RR", "other")),
        new("Reader", "A GP whose relationship is not stated is flagged for human review", ReaderCheck, true,
            () => ReaderIs("Write a referral letter to Dr Silver Ballet, Medical Practitioner at the Prospect Medical Centre 22 Prospect Road, Prospect 5086 requesting review of your patient.",
                "Referred to GP for further testing and contraceptive advice.", "LT-RR", "unclear")),
        new("Reader", "A task asking for recent history is recorded as a task requirement", ReaderCheck, true,
            () =>
            {
                var profile = WritingReaderKnowledge.Classify("write to Dr Gordon Pry outlining Mr. Rodin's concerns, his recent history and current medications", null);
                return (profile.TaskAsksForHistory && profile.TaskAsksForMedicines, "history " + profile.TaskAsksForHistory + ", medicines " + profile.TaskAsksForMedicines);
            }),
        new("Reader", "Known background in a letter to the patient's own doctor is listed for review", ReaderCheck, true,
            () => KnownBackgroundListed(SmithTask, "LT-RR", 1)),
        new("Reader", "The same sentence is not listed for a new GP", ReaderCheck, true,
            () => KnownBackgroundListed("Using the information in the case notes, write a letter to Mr Smith's new GP, Dr Black.", "LT-RR", 0)),
        new("Reader", "The generator rules carry the known-reader rule", ReaderCheck, true,
            () =>
            {
                var ok = WritingRev8HouseStyle.ModelAnswerCanonicalRules.Contains(
                    "establish who the actual recipient is to the patient from the task or notes", StringComparison.Ordinal);
                return (ok, ok ? "rule 42 is in the Model Answer rules" : "rule 42 missing");
            }),
        new("Reader", "The grader never counts known-reader history as an omission (firewall item 28 and the R4 guard)", ReaderCheck, true,
            () =>
            {
                var rules = WritingRev8HouseStyle.CandidateGradingRules;
                var ok = rules.Contains("28. Known reader", StringComparison.Ordinal)
                    && rules.Contains("GUARD (owner decision 4 Nov 2026, firewall item 28)", StringComparison.Ordinal);
                return (ok, ok ? "firewall item 28 and the R4 guard are in the candidate grading rules" : "known-reader grading guard missing");
            }),
        // The two facts the owner saw wrongly flagged in live Physiotherapy testing.
        new("SourceGrounding", "DOB is in the case notes: the 'invented DOB' claim is removed", "source_grounding", true,
            () => Removed("28 February 1968", DobClaim, MillerLetter, MillerNotes)),
        new("SourceGrounding", "Right knee flexion 90 degrees is in the case notes: the 'not recorded' claim is removed (the real sentence, with extension to -5 degrees)", "source_grounding", true,
            () => Removed(FlexionQuote, FlexionClaim, MillerLetter, MillerNotes)),
        // A real absence is still reported (the guard only ever removes a claim it can prove false).
        new("SourceGrounding", "A DOB the notes do not carry is still reported", "source_grounding", false,
            () => Removed("28 February 1968", DobClaim, MillerLetter, MillerNotesOtherDobAndSide)),
        new("SourceGrounding", "A value recorded for the other side (left knee) never proves the right knee", "source_grounding", false,
            () => Removed(FlexionQuote, FlexionClaim, MillerLetter, MillerNotesOtherDobAndSide)),
        new("SourceGrounding", "A dose is never suppressed by code, even when the dose is in the notes", "source_grounding", false,
            () => Removed("amlodipine 5 mg daily", DoseClaim, DoseLetter, DoseNotes)),
        // Owner QA report 30 Nov 2026, Finding A: the address the grader called absent (St = Street).
        new("SourceGrounding", "QA 30 Nov: '20 Leonard Street, Lakeside' is in the notes as '20 Leonard St, Lakeside': the 'no address in the notes' claim is removed", "source_grounding", true,
            () => Removed(WhiteQuote, WhiteClaim, WhiteLetter, WhiteNotes)),
        new("SourceGrounding", "QA 30 Nov: a different house number (22 Leonard Street) is still reported", "source_grounding", false,
            () => Removed(WhiteQuote.Replace("20 Leonard", "22 Leonard", StringComparison.Ordinal), WhiteClaim,
                WhiteLetter.Replace("20 Leonard", "22 Leonard", StringComparison.Ordinal), WhiteNotes)),
        new("SourceGrounding", "QA 30 Nov: a different town is still reported", "source_grounding", false,
            () => Removed(WhiteQuote.Replace("Street, Lakeside", "Street, Newtown", StringComparison.Ordinal), WhiteClaim,
                WhiteLetter.Replace("Street, Lakeside", "Street, Newtown", StringComparison.Ordinal), WhiteNotes)),
        new("SourceGrounding", "QA 30 Nov: a message that calls the address wrong (not absent) keeps its finding", "source_grounding", false,
            () => Removed(WhiteQuote, "The address is wrong: it is not the address in the notes.", WhiteLetter, WhiteNotes)),
        // Management review 8 Dec 2026 (Writing A): more equivalent abbreviations, an omitted address and an address the
        // notes genuinely do not contain. Only the equivalent forms may lose their finding.
        new("SourceGrounding", "Review 8 Dec: 'Rd' in the notes is 'Road' in the letter: the 'no address in the notes' claim is removed", "source_grounding", true,
            () => Removed(WhiteQuote.Replace("Leonard Street", "Plain Road", StringComparison.Ordinal), WhiteClaim,
                WhiteLetter.Replace("20 Leonard Street", "20 Plain Road", StringComparison.Ordinal),
                WhiteNotes.Replace("20 Leonard St", "20 Plain Rd", StringComparison.Ordinal))),
        new("SourceGrounding", "Review 8 Dec: 'Ave' in the notes is 'Avenue' in the letter: the claim is removed", "source_grounding", true,
            () => Removed(WhiteQuote.Replace("Leonard Street", "Leonard Avenue", StringComparison.Ordinal), WhiteClaim,
                WhiteLetter.Replace("20 Leonard Street", "20 Leonard Avenue", StringComparison.Ordinal),
                WhiteNotes.Replace("20 Leonard St", "20 Leonard Ave", StringComparison.Ordinal))),
        new("SourceGrounding", "Review 8 Dec: a letter that leaves the address out keeps its 'missing from your letter' finding", "source_grounding", false,
            () => Removed("Address: 20 Leonard St, Lakeside", "The letter omits the patient's address recorded in the case notes.",
                WhiteLetter.Replace(", 20 Leonard Street, Lakeside", string.Empty, StringComparison.Ordinal), WhiteNotes)),
        new("SourceGrounding", "Review 8 Dec: an address the case notes do not contain at all is still reported", "source_grounding", false,
            () => Removed(WhiteQuote, WhiteClaim, WhiteLetter,
                WhiteNotes.Replace("Address: 20 Leonard St, Lakeside\n", string.Empty, StringComparison.Ordinal))),
        new("SourceGrounding", "QA 30 Nov: the grader and reviewer rules carry the already-done and own-words-quote rules", "source_grounding", true,
            () =>
            {
                var rules = WritingRev8HouseStyle.CandidateGradingRules;
                var reviewer = WritingReviewPrompt.Build(
                    new WritingReviewRequest(
                        Guid.Empty, "self-check", 0, null, "practice", "nursing", "LT-RR", string.Empty, WhiteNotes, WhiteLetter,
                        new WritingReviewScores(3, 5, 5, 7, 7, 6, 350), "self-check", [], [], [], null,
                        (_, _) => Task.CompletedTask, WritingReviewMode.Shadow),
                    new WritingReviewOptions(), enhanced: false, issues: []);
                var ok = rules.Contains("39. Already-done actions", StringComparison.Ordinal)
                    && rules.Contains("40. Quote only the candidate's own text", StringComparison.Ordinal)
                    && reviewer.Contains("ALREADY DONE", StringComparison.Ordinal);
                return (ok, ok ? "firewall items 39 and 40 and the reviewer's already-done rule are present" : "a rule is missing");
            }),
        // Management review 8 Dec 2026 (Writing C and D): no fixed severity cap for an already-done action, and no
        // count-based Language band.
        new("SourceGrounding", "Review 8 Dec: an already-done action takes the severity of its clinical consequence (Critical when it could harm; no 'never Critical' cap)", "source_grounding", true,
            () =>
            {
                var rules = WritingRev8HouseStyle.CandidateGradingRules;
                var reviewer = WritingReviewPrompt.Build(
                    new WritingReviewRequest(
                        Guid.Empty, "self-check", 0, null, "practice", "nursing", "LT-RR", string.Empty, WhiteNotes, WhiteLetter,
                        new WritingReviewScores(3, 5, 5, 7, 7, 6, 350), "self-check", [], [], [], null,
                        (_, _) => Task.CompletedTask, WritingReviewMode.Shadow),
                    new WritingReviewOptions(), enhanced: false, issues: []);
                var ok = rules.Contains("CRITICAL when acting on it could directly harm the patient", StringComparison.Ordinal)
                    && rules.Contains("A harmless repetition stays MINOR", StringComparison.Ordinal)
                    && !rules.Contains("It is never Critical", StringComparison.Ordinal)
                    && reviewer.Contains("Critical when acting on it could directly harm the patient", StringComparison.Ordinal)
                    && !reviewer.Contains("Minor, never Critical", StringComparison.Ordinal);
                return (ok, ok ? "grader and reviewer escalate by consequence; no unconditional cap" : "a fixed cap or the escalation text is wrong");
            }),
        new("SourceGrounding", "Review 8 Dec: Language is judged by meaning, frequency, distribution and impact, never from a count of slips", "source_grounding", true,
            () =>
            {
                var d = WritingOetDescriptors.DescriptorEngine;
                var ok = d.Contains("never award a band from the number of errors", StringComparison.Ordinal)
                    && d.Contains("FREQUENCY, DISTRIBUTION and IMPACT", StringComparison.Ordinal)
                    && !d.Contains("one to three", StringComparison.Ordinal)
                    && d.Contains("INACCURATE content", StringComparison.Ordinal);
                return (ok, ok ? "descriptor v3 calibration present; no count rule" : "the count rule or the v3 calibration text is wrong");
            }),
        // Owner QA report 30 Nov 2026, Finding B: only the candidate's own text is ever quoted back.
        new("SourceGrounding", "QA 30 Nov: a sentence the candidate never wrote is not letter text and is labelled as an omission", "letter_quote", true,
            () =>
            {
                const string quote = "He has been advised to immediately stop smoking and reduce his alcohol intake.";
                const string message = "The letter omits the advice already given about smoking and alcohol.";
                var inLetter = WritingLetterQuote.IsInLetter(WhiteLetter, quote);
                var omission = WritingLetterQuote.IsOmission(message);
                return (!inLetter && omission, (inLetter ? "treated as letter text" : "not letter text") + "; " + (omission ? "omission" : "not an omission"));
            }),
        new("SourceGrounding", "QA 30 Nov: the candidate's own Re: line is letter text (case, spacing and punctuation aside)", "letter_quote", true,
            () => (WritingLetterQuote.IsInLetter(WhiteLetter, "re: mr adam white DOB 25 July 1958 20 Leonard Street Lakeside"), "quote checked against the letter")),
        // The reviewer is given the matching source line for every absence claim.
        new("SourceGrounding", "The reviewer is shown the DOB source line", "source_grounding", true,
            () => Evidence("28 February 1968", DobClaim, MillerNotes, "dob: 28 february 1968")),
        new("SourceGrounding", "The reviewer is shown the knee-flexion source line", "source_grounding", true,
            () => Evidence(FlexionQuote, FlexionClaim, MillerNotes, "flexion 90deg")),
        new("SourceGrounding", "The reviewer is shown the dose source line", "source_grounding", true,
            () => Evidence("amlodipine 5 mg daily", DoseClaim, DoseNotes, "amlodipine 5mg")),
        new("SourceGrounding", "The reviewer prompt carries the computed source check", "source_grounding", true,
            ReviewerPromptCarriesSourceCheck),
        new("SourceGrounding", "The grader prompt orders a full case-note check before any 'invented' finding", "source_grounding", true,
            () =>
            {
                var ok = WritingRev8HouseStyle.CandidateGradingRules.Contains("SOURCE-GROUNDING CHECK", StringComparison.Ordinal);
                return (ok, ok ? "SOURCE-GROUNDING CHECK is in the candidate grading rules" : "rule missing from the candidate grading rules");
            }),
        // Source precedence: CASE NOTES / SOURCE PDF > MODEL ANSWER.
        new("Precedence", "Every Writing AI prompt says the original notes outrank any Model Answer", "source_precedence", true,
            () =>
            {
                var text = ClinicalAbbreviationGlossary.PromptSection(false);
                var ok = text.Contains("primary source of truth", StringComparison.Ordinal)
                    && text.Contains("never overrides", StringComparison.Ordinal);
                return (ok, ok ? "candidate prompt: notes are the primary source of truth, a Model Answer never overrides them" : "precedence wording missing");
            }),
        new("Precedence", "A medicine-frequency disagreement with the notes blocks publishing and holds a published answer", "source_precedence", true,
            () => (WritingTaskModelAnswerService.IsSourceFidelityCheck(FrequencyCheck), FrequencyCheck)),
        new("Precedence", "A pending action shown as done blocks publishing and holds a published answer", "source_precedence", true,
            () => (WritingTaskModelAnswerService.IsSourceFidelityCheck(CompletedCheck), CompletedCheck)),
        new("Precedence", "A style-only finding never holds a published answer", "source_precedence", false,
            () => (WritingTaskModelAnswerService.IsSourceFidelityCheck("dob_colon_format"), "dob_colon_format")),
    ];

    private const string LetterTemplate =
        "The Registrar\nAdverse Drug Reactions Data Bank\nCentreville\n\n1 March 2010\n\nDear Sir/Madam,\nRe: Mrs Mary Jones, aged 78\n\n{0}\n\nYours faithfully,\n\nPharmacist";

    public static SelfCheckReport Run(WritingRuleEngine engine, DateTimeOffset now, Func<AiGroundingContext, AiGroundedPrompt>? buildPrompt = null)
    {
        var results = new List<CaseResult>();
        foreach (var c in Cases)
        {
            try
            {
                var findings = engine.Lint(new WritingLintInput(
                    LetterText: string.Format(LetterTemplate, c.Body),
                    LetterType: "LT-OT",
                    CaseNotesText: c.Notes,
                    TodayDate: "1 March 2010",
                    DateAnchor: LetterDateAnchor.Day,
                    Profession: ExamProfession.Medicine,
                    IsModelAnswer: true))
                    .Where(f => IsCheck(engine, f, c.CheckId))
                    .ToList();
                var actual = findings.Count > 0;
                var ok = actual == c.ExpectFinding
                    && (c.ExpectFix is null || findings.Any(f => string.Equals(f.FixSuggestion, c.ExpectFix, StringComparison.OrdinalIgnoreCase)))
                    && (c.ForbidFix is null || !findings.Any(f => string.Equals(f.FixSuggestion, c.ForbidFix, StringComparison.OrdinalIgnoreCase)));
                var detail = findings.Count == 0
                    ? "no finding"
                    : string.Join(" | ", findings.Select(f => (f.Quote ?? "?") + " -> " + (f.FixSuggestion ?? "?")));
                results.Add(new CaseResult(c.Group, c.Name, c.CheckId, c.ExpectFinding, actual, ok, detail));
            }
            catch (Exception ex)
            {
                results.Add(new CaseResult(c.Group, c.Name, c.CheckId, c.ExpectFinding, false, false, "check crashed: " + ex.GetType().Name));
            }
        }
        foreach (var (name, reLine, expect) in ReLineLayouts)
        {
            try
            {
                var findings = engine.Lint(new WritingLintInput(
                    LetterText: string.Format(ReLineLayoutLetter, reLine),
                    LetterType: "LT-OT",
                    CaseNotesText: ReLineLayoutNotes,
                    TodayDate: "1 March 2010",
                    DateAnchor: LetterDateAnchor.Day,
                    Profession: ExamProfession.Medicine,
                    IsModelAnswer: true))
                    .Where(f => IsCheck(engine, f, "re_line_dob_priority"))
                    .ToList();
                var actual = findings.Count > 0;
                results.Add(new CaseResult("Final audit", name, "re_line_dob_priority", expect, actual, actual == expect,
                    actual ? string.Join(" | ", findings.Select(f => f.Quote ?? "?")) : "no finding"));
            }
            catch (Exception ex)
            {
                results.Add(new CaseResult("Final audit", name, "re_line_dob_priority", expect, false, false, "check crashed: " + ex.GetType().Name));
            }
        }
        foreach (var (name, salutation, reLine, checkId, expect) in MxLetters)
        {
            var checks = checkId.Length == 0 ? MxNameChecks : new[] { checkId };
            try
            {
                var findings = engine.Lint(new WritingLintInput(
                    LetterText: string.Format(MxLetter, salutation, reLine),
                    LetterType: "LT-RR",
                    CaseNotesText: MxNotes,
                    TodayDate: "1 March 2010",
                    DateAnchor: LetterDateAnchor.Day,
                    Profession: ExamProfession.Medicine,
                    IsModelAnswer: true))
                    .Where(f => checks.Any(id => IsCheck(engine, f, id)))
                    .ToList();
                var actual = findings.Count > 0;
                results.Add(new CaseResult("Mx title", name, checkId.Length == 0 ? "title_and_name_rules" : checkId, expect, actual, actual == expect,
                    actual ? string.Join(" | ", findings.Select(f => f.RuleId + ": " + (f.Quote ?? "?"))) : "no finding"));
            }
            catch (Exception ex)
            {
                results.Add(new CaseResult("Mx title", name, checkId, expect, false, false, "check crashed: " + ex.GetType().Name));
            }
        }
        foreach (var p in Probes)
        {
            try
            {
                var (actual, detail) = p.Run();
                results.Add(new CaseResult(p.Group, p.Name, p.CheckId, p.Expected, actual, actual == p.Expected, detail));
            }
            catch (Exception ex)
            {
                results.Add(new CaseResult(p.Group, p.Name, p.CheckId, p.Expected, false, false, "check crashed: " + ex.GetType().Name));
            }
        }

        // Cross-profession grading parity (owner brief 5 Nov 2026): the same fairness cases, reviewer applier and real grading
        // prompt for every profession. Needs the prompt builder only for the prompt-contract rows.
        results.AddRange(WritingGradingParityCheck.Run(buildPrompt));

        // The owner's P0 Model Answer handover (6 Nov 2026): regression matrix T01-T15.
        results.AddRange(WritingModelAnswerEditorialSelfCheck.Run(engine));

        // Owner GP-handover addendum (18 Dec 2026): the deterministic contract/reader/evidence probes.
        results.AddRange(WritingGpHandoverSelfCheck.Run(engine));

        var passed = results.Count(r => r.Ok);
        return new SelfCheckReport(now, WritingRuleEngine.ValidatorVersion, results.Count, passed, results.Count - passed, results);
    }

    private static bool IsCheck(WritingRuleEngine engine, LintFinding finding, string checkId)
        => string.Equals(finding.RuleId, "BUILTIN." + checkId, StringComparison.Ordinal)
           || string.Equals(engine.CheckIdForRule(ExamProfession.Medicine, finding.RuleId), checkId, StringComparison.Ordinal);
}
