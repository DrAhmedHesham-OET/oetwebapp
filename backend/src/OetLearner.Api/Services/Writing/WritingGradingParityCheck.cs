using System.Security.Cryptography;
using System.Text;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing.Review;

namespace OetLearner.Api.Services.Writing;

/// <summary>
/// On-demand, server-side evidence that every profession is graded under ONE contract (owner brief 5 Nov 2026, "Writing grading
/// parity across professions"; owner-confirmed in-app self-check carve-out, same pattern as the validator self-check it extends).
/// It runs the paired fairness cases (T01-T10: valid wording vs genuine defects) through the REAL deployed valid-wording guard and the REAL
/// reviewer applier once per profession, and builds the REAL grounded grading prompt and reviewer prompt for every profession and
/// letter type to prove their candidate-grading contract is byte-identical. It never calls an AI provider, never touches the
/// database, never runs in CI and writes nothing.
/// </summary>
public static class WritingGradingParityCheck
{
    private const string Group = "Parity";

    private sealed record FairnessCase(
        string Id, string Name, string Quote, string Message, string? ExpectKind, string? ExpectCriterion = null,
        string? Fix = null, string? ExpectFix = null, string? ForLetter = null);

    private const string LadyMessage = "'Lady' is informal for professional correspondence. Her marital status is not relevant to the medication history and adds nothing for the reader.";
    private const string AgeWordsMessage = "The age should be written in words rather than digits.";

    // T01-T08: each pair is a valid wording the guard must recognise next to a genuine defect it must leave alone.
    private static readonly FairnessCase[] Cases =
    [
        new("T01a", "The reported Pharmacy finding: 'a 20-year-old married lady' is coaching, with the relevance point under Conciseness", "a 20-year-old married lady", LadyMessage, "person_descriptor_register", "conciseness_clarity"),
        new("T01b", "The Medicine twin: 'Pregnant lady' register note is coaching", "Pregnant lady", "'Lady' is a social, informal word. Professional clinical correspondence uses 'woman' or simply the patient's name.", "person_descriptor_register"),
        new("T01c", "A descriptor shown to be demeaning for this reader keeps its finding", "a 20-year-old lady", "'Lady' is patronising and dismissive of an adult patient in this letter.", null),
        new("T01d", "An invented fact next to a descriptor keeps its finding (occupation not in the notes)", "a housekeeper lady", "'Lady' is informal, and the occupation housekeeper does not appear in the case notes.", null),
        new("T02a", "'a 20-year-old woman' needs no change", "a 20-year-old woman", AgeWordsMessage, "age_notation"),
        new("T02b", "'a 20-year-old lady' needs no age change", "a 20-year-old lady", AgeWordsMessage, "age_notation"),
        new("T02c", "'Mrs Aoki, aged 20' needs no change", "Mrs Aoki, aged 20", AgeWordsMessage, "age_notation"),
        new("T02d", "'she is 20 years old' needs no change", "she is 20 years old", AgeWordsMessage, "age_notation"),
        new("T02e", "A missing hyphen in 'a 20 years old woman' is a real fault and keeps its finding", "a 20 years old woman", "Use hyphens when the age comes before the noun: a 20-year-old woman.", null),
        new("T02f", "An age that contradicts the date of birth keeps its finding", "aged 20", "The age should be 21; the date of birth is 3 May 2005.", null),
        new("T02g", "A complaint about another number in the same quote keeps its finding", "Mrs Aoki, aged 20, took 2 tablets", "Numbers should be written in words; write two tablets.", null),
        new("T02h", "Missing spaces after commas around a correct age are a real fault and keep their finding", "Mr Mathis,a 61-year-old retired cabinet maker,who", "There is no space after commas or full stops, both here and throughout the letter.", null),
        new("T02i", "'space' in its everyday sense is not a spacing complaint: an unfinished phrase keeps its finding", "a 38-year-old,", "The age is already in the reference line. Use the space for information the surgeon needs, such as his occupation.", null),
        new("T03a", "'70 kg' needs no number-format change", "weighs 70 kg", "Numbers should be written in words; write seventy kilograms.", "measurement_notation"),
        new("T03b", "'37.8 °C' needs no number-format change", "a temperature of 37.8 °C", "Write the number in words and check the digits.", "measurement_notation"),
        new("T03c", "'70kg' without a space is a real fault and keeps its finding", "weighs 70kg", "Leave a space between the number and its unit.", null),
        new("T07a", "A wrong dose keeps its finding", "2mg three times a day", "The case notes record 25 mg three times daily; writing 2 mg changes the dose.", null),
        new("T07b", "An unsupported fact keeps its finding", "On 17/06/2014", "The case notes record only the month; the day is an invented fact.", null),

        // Owner brief 25 Nov 2026 (WA-01..WA-04), regression matrix T01-T06. Accepted variants must come back as coaching;
        // each negative control must keep its finding.
        new("WA-T01a", "WA-01: 'HbA1c at 10%' and 'LDL-C at 3.7 mmol/L' after 'Investigations revealed' need no at-to-of swap", "Investigations revealed HbA1c at 10% and LDL-C at 3.7 mmol/L.", "Use 'of' instead of 'at' for investigation values.", Wording),
        new("WA-T01b", "WA-01: 'an HbA1c level of 10%' needs no of-to-at swap", "Investigations revealed an HbA1c level of 10%.", "Use 'at' rather than 'of' after investigations.", Wording),
        new("WA-T01c", "WA-01: 'a blood pressure of 140/90 mmHg' needs no of-to-at swap", "She had a blood pressure of 140/90 mmHg.", "'of' should be 'at' here: a blood pressure at 140/90 mmHg.", Wording),
        new("WA-T01d", "WA-01: 'blood pressure remained at 140/90 mmHg' needs no at-to-of swap", "Her blood pressure remained at 140/90 mmHg.", "Replace 'at' with 'of'.", Wording),
        new("WA-T01e", "WA-01: a swap that exists only in the Suggested fix is still recognised", "HbA1c at 10%", "Reword for a more natural investigation phrase.", Wording, Fix: "an HbA1c of 10%"),
        new("WA-T01f", "WA-01: a claim that the preposition itself is 'grammatically incorrect' is still recognised as the same complaint", "Investigations revealed an HbA1c level of 10%.", "The preposition 'of' is grammatically incorrect after investigations; use 'at'.", Wording),
        new("WA-T02a", "WA-02: 'HbA1c at 10%' needs no forced article or 'level'", "HbA1c at 10%", "Add an article and the word 'level': an HbA1c level of 10%.", Wording),
        new("WA-T02b", "WA-02: 'an HbA1c of 10%' needs no forced 'level'", "an HbA1c of 10%", "The word 'level' is missing: write an HbA1c level of 10%.", Wording),
        new("WA-T02c", "WA-02: 'an HbA1c level of 10%' needs no deletion of 'level'", "an HbA1c level of 10%", "Delete 'level': an HbA1c of 10% is shorter.", Wording),
        new("WA-T03a", "WA-02: the reported card (HBA1C and LDLC, fix swaps at to of) becomes a notation tip that keeps 'at' and invents no unit", "HBA1C at 10% ... LDLC at 3.7",
            "The endocrinologist can understand these abbreviations. For conventional presentation, use 'HbA1c' and 'LDL cholesterol'.", Wording,
            Fix: "an HbA1c of 10% and an LDL cholesterol level of 3.7", ExpectFix: "HbA1c at 10% ... LDL-C at 3.7"),
        new("WA-T03b", "WA-02: expansion of HbA1c and LDL-C is never forced on a clinician reader", "HbA1c and LDL-C were reviewed.", "Expand the abbreviations HbA1c and LDL-C on first use.", Wording),
        new("WA-T03c", "WA-02: 'LDLC' capitalisation or hyphenation is a notation tip only", "LDLC at 3.7", "Capitalisation and hyphenation: write LDL-C.", Wording, ExpectFix: "LDL-C at 3.7"),
        new("WA-T04a", "WA-03: 'related to her mother' is not automatically non-concise", "She has a family history of myocardial infarction related to her mother.", "'related to her mother' is wordy. Use 'in her mother'.", FamilyWording),
        new("WA-T04b", "WA-03: 'through her mother' is not automatically non-concise", "She has a family history of myocardial infarction through her mother.", "This phrase is unnecessarily wordy; use 'in her mother'.", FamilyWording),
        new("WA-T04c", "WA-03: 'in her mother' is the idiomatic form and is never wordy", "She has a family history of myocardial infarction in her mother.", "This is longer than necessary.", FamilyWording),
        new("WA-T05a", "WA-04: 'who has presented with symptoms suggestive of' keeps its uncertainty", "who has presented with symptoms suggestive of", "This introduction is wordy; remove 'suggestive of' and state the diagnosis directly.", Diagnostic),
        new("WA-T05b", "WA-04: 'who has presented with symptoms consistent with' keeps its uncertainty", "who has presented with symptoms consistent with", "This introduction is wordy; remove 'consistent with' and state the diagnosis directly.", Diagnostic),
        new("WA-T05c", "WA-04: 'who has features suggestive of' keeps its uncertainty", "who has features suggestive of", "Too wordy: the clause should be shortened.", Diagnostic),
        new("WA-T05d", "WA-04: 'who has features consistent with' keeps its uncertainty", "who has features consistent with", "Wordy introduction; simplify it.", Diagnostic),
        new("WA-T06a", "Negative control: a changed lab value keeps its finding", "HbA1c at 10%", "The value should be 7.5%; use 'of' instead of 'at'.", null),
        new("WA-T06b", "Negative control: a changed unit keeps its finding", "LDL-C at 3.7 mmol/L", "The unit should be mg/dL, not mmol/L; 'at' should be 'of'.", null),
        new("WA-T06c", "Negative control: the wrong relative keeps its finding", "She has a family history of myocardial infarction related to her father.", "The case notes record the mother, not the father.", null),
        new("WA-T06d", "Negative control: a suspected diagnosis written as confirmed keeps its finding", "who has presented with symptoms consistent with gout", "The case notes record only suspected gout; 'consistent with' reads as a confirmed diagnosis.", null),
        new("WA-T06e", "Negative control: an unclear abbreviation keeps its finding", "HBA1C at 10% and LDLC at 3.7", "'LDLC' is an unclear abbreviation here.", null),
        new("WA-T06f", "Negative control: a genuinely ungrammatical frame keeps its finding", "Her blood pressure remained of 140/90 mmHg.", "'of' is ungrammatical after 'remained'; use 'at'.", null),
        new("WA-T06g", "Negative control: a reader who may not know the abbreviation keeps its finding", "HbA1c at 10%", "The reader is a school nurse who may not know the abbreviation HbA1c; expand it.", null),
        new("WA-T06h", "Negative control: a genuinely ambiguous family history keeps its finding", "She has a family history of cancer related to her mother.", "It is unclear which cancer is meant, and the phrase is wordy.", null),
        new("WA-T06i", "Negative control: an irrelevant family history keeps its finding", "She has a family history of asthma related to her mother.", "The family history is irrelevant to this request and wordy.", null),
        new("WA-T06j", "Negative control: a second, genuine grammar claim bundled with an at/of complaint keeps its finding", "HbA1c at 10% and LDL-C at 3.7 were noted.", "'at' should be 'of', and 'were' is ungrammatical.", null),
        new("WA-T06k", "Negative control: a capitalisation claim about something else in the same quote keeps its finding", "HbA1c at 10% was reviewed by dr smith", "Capitalise 'Dr Smith'.", null),
        new("WA-T06l", "Negative control: a family history the reader does not need keeps its finding", "She has a family history of asthma in her mother.", "The family history is unnecessary here and can be removed.", null),
        new("WA-T06m", "Negative control: a non-clinical recipient (an employer) keeps an abbreviation-expansion finding", "HbA1c at 10%", "Expand HbA1c on first use.", null,
            ForLetter: "Human Resources Manager\nAcme Pty Ltd\n\nDear Ms Lee,\nRe: Mr Kim\n\nI am writing about Mr Kim. His HbA1c at 10% was reviewed.\n\nYours sincerely,\nDoctor"),
        new("WA-T03d", "WA-02: the same request to a clinician recipient is optional coaching only", "HbA1c at 10%", "Expand HbA1c on first use.", Wording,
            ForLetter: "Dr Anne Rao\nEndocrinologist\nCity Hospital\n\nDear Dr Rao,\nRe: Mr Kim\n\nI am writing about Mr Kim. His HbA1c at 10% was reviewed.\n\nYours sincerely,\nDoctor"),
        // Owner final quality audit 1 Dec 2026 (WA-05..WA-12 = W-01..W-08), Gate A: the rejected Donoghue and Sullivan
        // findings come back as coaching; every negative control keeps its finding.
        new("AU-W01a", "WA-06 (Donoghue 9): 'To add,' is an accepted linker, never an error", "To add, she has been taking sertraline.", "'To add' is not a standard linker; use 'In addition'.", Linker),
        new("AU-W01b", "WA-05: a grammatical additive 'also' is a house preference, shown as coaching", "She also has hypertension.", "Avoid 'also' as a linking word.", Linker, Fix: "In addition, she has hypertension."),
        new("AU-W01c", "WA-06: a 'Grammar error' label on 'To add' is still the rejected claim", "To add, her sodium was 128 mmol/L.", "Grammar error: 'To add' is incorrect here.", Linker),
        new("AU-W03a", "WA-07 (Donoghue 11): the DOB without a comma on the Re: line is accepted", "Re: Mrs Ann Donoghue DOB: 12/03/1950", "The DOB should follow the name after a comma on the Re: line.", Reference),
        new("AU-W03b", "WA-07: the DOB on the next line is accepted", "DOB: 12/03/1950", "Place the date of birth on the same line as the patient name.", Reference),
        new("AU-W04", "WA-08 (Donoghue, 168 words): length alone is information only", "", "The letter body is 168 words, below the recommended 180-200-word range, so relevant information may be missing.", Length),
        new("AU-W05", "WA-09 (Sullivan 19): 'Salbutamol, 6 puffs' stays in digits", "Salbutamol, 6 puffs", "Numbers under ten should be written in words.", Dose, Fix: "Salbutamol, six puffs"),
        new("AU-W06a", "WA-10 (Donoghue 5): a mixed date family is house consistency only", "On 01 January 2024", "Mixed date formats: use the same style as 08/01/2024 elsewhere in the letter.", DateFamily),
        new("AU-W06b", "WA-10 (Sullivan 18): 'a.m.' and 'am' are both accepted", "at 2 a.m.", "Use 'am' without full stops.", DateFamily),
        new("AU-W08", "WA-12 (Sullivan 20): a neutral observation of affect is a clinical finding", "He was visibly anxious and short of breath.", "'Visibly anxious' is an emotional observation; keep the letter neutral and remove it.", Observation),
        new("AU-N01", "Negative control (Donoghue 1): a missing auxiliary next to 'also' keeps its finding", "She also experiencing nausea.", "Missing auxiliary verb: write 'She has also been experiencing nausea' or 'In addition, she has been experiencing nausea'.", null),
        new("AU-N02", "Negative control (Sullivan 13): a fragment after 'To add,' keeps its finding", "To add, episode subsiding", "Sentence fragment: 'episode subsiding' has no verb; write 'To add, the episode subsided'.", null),
        new("AU-N03", "Negative control: a DOB that contradicts the case notes keeps its finding", "Re: Mrs Ann Lee DOB: 12/03/1950", "The case notes record DOB 12/03/1951; the year is wrong.", null),
        new("AU-N04", "Negative control: a named omission keeps its finding whatever the length", "", "At 168 words the letter leaves out the allergy to penicillin recorded in the case notes.", null),
        new("AU-N05", "Negative control: a changed dose keeps its finding", "Salbutamol, 6 puffs", "The case notes record 2 puffs; the dose is wrong.", null),
        new("AU-N06", "Negative control: a date that differs from the case notes keeps its finding", "On 01 January 2024", "The case notes date this visit 02 January 2024.", null),
        new("AU-N07", "Negative control: an affect the case notes do not record keeps its finding", "She was visibly anxious.", "This observation is not recorded in the case notes.", null),
        new("AU-N08", "Negative control: a judgemental label keeps its finding", "an anxious woman", "Judgemental label; describe the finding neutrally.", null),
        new("AU-N09", "Negative control: a sentence that is too long is a clarity point, not a word-count point", "She was reviewed in the clinic, her sodium was low, her bruising was noted and her medicines were changed.", "This sentence is too long and hard to follow; split it.", null),
        new("AU-N10", "Negative control: an extra full stop after 'a.m.' keeps its finding", "at 2 a.m. .", "Remove the extra full stop after a.m.", null),
    ];

    private const string Wording = "clinical_value_wording";
    private const string FamilyWording = "family_history_wording";
    private const string Diagnostic = "diagnostic_introduction";
    private const string Linker = "additive_linker";
    private const string Reference = "reference_line_layout";
    private const string Length = "word_count_guide";
    private const string Dose = "dose_digits";
    private const string DateFamily = "date_format_family";
    private const string Observation = "neutral_observation";

    // The grader and reviewer text every profession must carry unchanged.
    private static readonly string[] ContractMarkers =
    [
        "28. Known reader",
        "WR-GP-01",
        "WR-REQ-02",
        "WR-PUR-03",
        "29. Person descriptors",
        "30. Age notation",
        "31. Value and unit notation",
        "32. Optional personal details",
        "33. One finding, one problem",
        "34. One standard for every profession",
        "35. WA-01 Investigation and vital-sign values",
        "36. WA-02 HbA1c, LDL-C and the article",
        "37. WA-03 Family history and relationship",
        "38. WA-04 Clinical introductions and diagnostic certainty",
        "39. Already-done actions",
        "40. Quote only the candidate's own text",
        "41. WA-05 Additive linkers",
        "42. WA-06 \"To add,\"",
        "43. WA-07 Re: line and DOB layout",
        "44. WA-08 Word count",
        "45. WA-09 Numbers",
        "46. WA-10 Dates and layout",
        "47. WA-11 Urgent referrals",
        "48. WA-12 Patient reference and neutral observations",
        "49. WA-13 Professional output",
        "Never double-count",
        "SOURCE-GROUNDING CHECK",
        "ADDENDUM FIVE",
        "severity advisory",
    ];

    private static readonly string[] LetterTypes =
        ["routine_referral", "urgent_referral", "discharge", "transfer_letter", "non_medical_referral", "other_letters"];

    // A line of the prompt's rulebook that comes from a shared family. Profession rows (MED-W, NUR-W, PRD-...) differ on purpose.
    private static readonly System.Text.RegularExpressions.Regex SharedRuleLine = new(
        @"^- \*\*(?:OW|DH-W|G-W|OWN-W|OA\d?|WA)-[^*]+\*\*.*$",
        System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly System.Text.RegularExpressions.Regex LegacyRuleLine = new(
        @"^- \*\*R\d\d\.\d+\*\*",
        System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static IReadOnlyList<WritingValidatorSelfCheck.CaseResult> Run(Func<AiGroundingContext, AiGroundedPrompt>? buildPrompt)
    {
        var results = new List<WritingValidatorSelfCheck.CaseResult>();

        foreach (var c in Cases)
        {
            var verdict = WritingValidWordingGuard.Check(c.Quote, c.Message, c.ForLetter, c.Fix);
            var ok = c.ExpectKind is null
                ? verdict is null
                : verdict is not null && verdict.Kind == c.ExpectKind && (c.ExpectCriterion is null || verdict.Criterion == c.ExpectCriterion)
                    && (c.ExpectFix is null || verdict.Fix == c.ExpectFix);
            results.Add(new(Group, $"{c.Id}: {c.Name}", "valid_wording_guard", c.ExpectKind is not null, verdict is not null, ok,
                verdict is null ? "finding kept" : "advisory (" + verdict.Kind + ")" + (verdict.Fix is null ? string.Empty : "; fix: " + verdict.Fix)));
        }

        results.Add(Row("T08a: A quote that is not in the letter, the case notes or the task is flagged for the reviewer", true,
            WritingValidWordingGuard.QuoteIsUnanchored("We recommend an urgent cardiology review immediately", Letter, Notes, string.Empty), "unanchored quote detected"));
        results.Add(Row("T08b: A real quote from the letter is anchored", false,
            WritingValidWordingGuard.QuoteIsUnanchored("Mrs Aoki has been diagnosed with infertility", Letter, Notes, string.Empty), "quote found in the letter"));
        results.Add(Row("T08c: An omission described from the case notes is anchored", false,
            WritingValidWordingGuard.QuoteIsUnanchored("Allergies: penicillin and some metals", Letter, Notes, string.Empty), "quote found in the case notes"));
        results.Add(Row("T08d: An omitted-element marker is never called fabricated", false,
            WritingValidWordingGuard.QuoteIsUnanchored("[Omitted] closing phrase and designation", Letter, Notes, string.Empty), "omission marker"));

        var contractHashes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var profession in Enum.GetValues<ExamProfession>())
        {
            results.Add(ApplierRow(profession));
            results.Add(WaApplierRow(profession));
            results.Add(ContractRow(profession, buildPrompt, contractHashes));
        }

        if (buildPrompt is not null)
        {
            var identical = contractHashes.Count == 1;
            results.Add(new(Group, "All professions: the candidate-grading contract is byte-identical", "grading_contract", true, identical, identical,
                identical ? "one contract hash " + contractHashes.First() : "different contracts: " + string.Join(", ", contractHashes)));
            results.Add(SharedCoreRow(buildPrompt));
        }

        results.Add(ReviewerContractRow());
        return results;
    }

    private static WritingValidatorSelfCheck.CaseResult Row(string name, bool expected, bool actual, string detail)
        => new(Group, name, "valid_wording_guard", expected, actual, expected == actual, detail);

    private const string Letter =
        "Dear Dr Wu,\nRe: Mrs Tomomi Aoki, aged 20\n\nI am writing to provide the history of a 20-year-old married lady. Mrs Aoki has been diagnosed with infertility. Her managment was reviewed.\n\nYours sincerely,\nPharmacist";

    private const string Notes = "Mrs Tomomi Aoki, 20\nDiagnosed with infertility\nAllergies: penicillin, surgical stainless steel and some metals";

    // T09/T10: the real reviewer applier, per profession. A grader finding that calls valid wording a fault is advisory after
    // review, the genuine fault next to it keeps its severity, and a reviewer score rise it justifies is accepted with the
    // raw total, band and report rows agreeing.
    private static WritingValidatorSelfCheck.CaseResult ApplierRow(ExamProfession profession)
    {
        var name = $"{profession}: T09/T10 reviewer applier turns a valid-wording finding into coaching and keeps a genuine defect";
        try
        {
            var lady = new WritingAssessmentRuleFinding(
                "AI:OW-017", "register_jargon", "minor", LadyMessage, "a 20-year-old married lady", null, null, null, "genre_style",
                ProvenanceTag: WritingProvenanceTags.OetOfficial, CandidateBehavior: WritingCandidateBehaviors.ScoreBearing);
            var spelling = new WritingAssessmentRuleFinding(
                "AI:G-W-139", "language", "minor", "'managment' is misspelt.", "managment", null, null, null, "language",
                ProvenanceTag: WritingProvenanceTags.OetOfficial, CandidateBehavior: WritingCandidateBehaviors.ScoreBearing);
            var request = new WritingReviewRequest(
                Guid.Empty, "self-check", 0, null, "practice", profession.ToString().ToLowerInvariant(), "LT-RR", string.Empty, Notes, Letter,
                new WritingReviewScores(2, 4, 5, 3, 5, 3, 300), "self-check",
                [
                    WritingReviewFinding.From("f1", WritingReviewFindingOrigin.Ai, lady),
                    WritingReviewFinding.From("f2", WritingReviewFindingOrigin.Ai, spelling),
                ],
                [], [], null, (_, _) => Task.CompletedTask, WritingReviewMode.Shadow);
            var decision = new WritingReviewDecision(
                "corrected", null, [], [], [],
                new Dictionary<string, int>
                {
                    ["purpose"] = 2, ["content"] = 4, ["conciseness_clarity"] = 5, ["genre_style"] = 4,
                    ["organisation_layout"] = 5, ["language"] = 3,
                },
                [new WritingReviewScoreChange("genre_style", 3, 4, ["f1"])],
                null, [], null, [], "{}");
            var outcome = WritingReviewApplier.Apply(request, decision, new WritingReviewOptions(), enhancedPass: false);

            var ladyAfter = outcome.Findings.FirstOrDefault(f => f.Id == "f1")?.Finding;
            var spellingAfter = outcome.Findings.FirstOrDefault(f => f.Id == "f2")?.Finding;
            var checks = new List<string>();
            if (ladyAfter is not { Severity: "info" }) checks.Add("valid-wording finding is not advisory");
            if (spellingAfter is not { Severity: "minor" }) checks.Add("genuine defect lost its severity");
            if (outcome.Scores.C4 != 4) checks.Add("justified Genre & Style rise was refused");
            if (outcome.Scores.RawTotal != outcome.Scores.C1 + outcome.Scores.C2 + outcome.Scores.C3 + outcome.Scores.C4 + outcome.Scores.C5 + outcome.Scores.C6)
                checks.Add("raw total does not match the criterion scores");
            var ok = checks.Count == 0;
            return new(Group, name, "reviewer_applier", true, ok, ok,
                ok ? $"coaching: 1 finding; kept: 1 defect; Genre & Style 3 -> {outcome.Scores.C4}; raw total {outcome.Scores.RawTotal}/38; grade {outcome.Scores.Band}" : string.Join("; ", checks));
        }
        catch (Exception ex)
        {
            return new(Group, name, "reviewer_applier", true, false, false, "check crashed: " + ex.GetType().Name);
        }
    }

    private const string WaLetter =
        "Dear Dr Rao,\nRe: Mrs Tomomi Aoki, aged 20\n\nI am writing to update you on Mrs Aoki. Investigations revealed HBA1C at 10% and her cholesterol was reviewed. Her LDLC at 3.7 was noted.\n\nYours sincerely,\nPharmacist";

    private const string WaNotes = "Mrs Tomomi Aoki, 20\nHbA1c 10%\nLDL-C 3.7\nRefer to endocrinologist";

    // WA-T07 (owner brief 25 Nov 2026): the reported card, through the real reviewer applier, per profession. The card (quote joined by an
    // ellipsis, a Suggested fix that swaps at to of) becomes advisory with the notation tip and 'at' kept, the criterion it lowered may be
    // raised, and a finding about a changed value next to it keeps its severity.
    private static WritingValidatorSelfCheck.CaseResult WaApplierRow(ExamProfession profession)
    {
        var name = $"{profession}: WA-T07 reviewer applier turns the reported HBA1C/LDLC card into coaching and keeps a changed-value finding";
        try
        {
            var card = new WritingAssessmentRuleFinding(
                "AI:OW-017", "register_jargon", "minor",
                "The endocrinologist can understand these abbreviations. For conventional presentation, use 'HbA1c' and 'LDL cholesterol'.",
                "HBA1C at 10% ... LDLC at 3.7", "an HbA1c of 10% and an LDL cholesterol level of 3.7", null, null, "genre_style",
                ProvenanceTag: WritingProvenanceTags.OetOfficial, CandidateBehavior: WritingCandidateBehaviors.ScoreBearing);
            var value = new WritingAssessmentRuleFinding(
                "AI:G-W-139", "content", "major", "The case notes record HbA1c 7.5%, not 10%, so this value is wrong.", "HBA1C at 10%", "HbA1c at 7.5%", null, null, "content",
                ProvenanceTag: WritingProvenanceTags.OetOfficial, CandidateBehavior: WritingCandidateBehaviors.ScoreBearing);
            var request = new WritingReviewRequest(
                Guid.Empty, "self-check", 0, null, "practice", profession.ToString().ToLowerInvariant(), "LT-RR", string.Empty, WaNotes, WaLetter,
                new WritingReviewScores(2, 4, 5, 3, 5, 3, 300), "self-check",
                [
                    WritingReviewFinding.From("f1", WritingReviewFindingOrigin.Ai, card),
                    WritingReviewFinding.From("f2", WritingReviewFindingOrigin.Ai, value),
                ],
                [], [], null, (_, _) => Task.CompletedTask, WritingReviewMode.Shadow);
            var decision = new WritingReviewDecision(
                "corrected", null, [], [], [],
                new Dictionary<string, int>
                {
                    ["purpose"] = 2, ["content"] = 4, ["conciseness_clarity"] = 5, ["genre_style"] = 4,
                    ["organisation_layout"] = 5, ["language"] = 3,
                },
                [new WritingReviewScoreChange("genre_style", 3, 4, ["f1"])],
                null, [], null, [], "{}");
            var outcome = WritingReviewApplier.Apply(request, decision, new WritingReviewOptions(), enhancedPass: false);

            var cardAfter = outcome.Findings.FirstOrDefault(f => f.Id == "f1")?.Finding;
            var valueAfter = outcome.Findings.FirstOrDefault(f => f.Id == "f2")?.Finding;
            var checks = new List<string>();
            if (cardAfter is not { Severity: "info" }) checks.Add("the reported card is not advisory");
            if (cardAfter?.FixSuggestion != "HbA1c at 10% ... LDL-C at 3.7") checks.Add("the card's fix does not keep 'at' with the conventional notation");
            if (valueAfter is not { Severity: "major" }) checks.Add("the changed-value finding lost its severity");
            if (outcome.Scores.C4 != 4) checks.Add("justified Genre & Style rise was refused");
            var ok = checks.Count == 0;
            return new(Group, name, "reviewer_applier", true, ok, ok,
                ok ? $"coaching: 1 card (fix \"{cardAfter!.FixSuggestion}\"); kept: 1 changed-value finding; Genre & Style 3 -> {outcome.Scores.C4}" : string.Join("; ", checks));
        }
        catch (Exception ex)
        {
            return new(Group, name, "reviewer_applier", true, false, false, "check crashed: " + ex.GetType().Name);
        }
    }

    // T11: the real grounded grading prompt for this profession, across every letter type.
    private static WritingValidatorSelfCheck.CaseResult ContractRow(
        ExamProfession profession, Func<AiGroundingContext, AiGroundedPrompt>? buildPrompt, HashSet<string> allProfessions)
    {
        var name = $"{profession}: one candidate-grading contract (firewall 28-49, source-grounding, advisory severity) in the real grading prompt";
        if (buildPrompt is null) return new(Group, name, "grading_contract", true, false, false, "prompt builder not available");
        try
        {
            var hashes = new HashSet<string>(StringComparer.Ordinal);
            var counts = new List<string>();
            var missing = new List<string>();
            string rulebook = string.Empty;
            foreach (var letterType in LetterTypes)
            {
                var prompt = buildPrompt(new AiGroundingContext
                {
                    Kind = RuleKind.Writing,
                    Profession = profession,
                    LetterType = letterType,
                    Task = AiTaskMode.Score,
                });
                rulebook = prompt.Metadata.RulebookVersion;
                var system = prompt.SystemPrompt;
                var at = system.IndexOf("## Guardrails (STRICT)", StringComparison.Ordinal);
                var contract = at >= 0 ? system[at..] : string.Empty;
                hashes.Add(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(contract)))[..12]);
                foreach (var marker in ContractMarkers)
                {
                    if (!contract.Contains(marker, StringComparison.Ordinal)) missing.Add(letterType + ":" + marker);
                }

                counts.Add($"{letterType} {prompt.Metadata.AppliedRulesCount}");
            }

            allProfessions.UnionWith(hashes);
            var ok = hashes.Count == 1 && missing.Count == 0;
            var detail = $"contract {string.Join(",", hashes)}; rulebook {rulebook}; applied rules: {string.Join(", ", counts)}"
                + (missing.Count > 0 ? "; MISSING " + string.Join(" | ", missing.Take(4)) : string.Empty);
            return new(Group, name, "grading_contract", true, ok, ok, detail);
        }
        catch (Exception ex)
        {
            return new(Group, name, "grading_contract", true, false, false, "check crashed: " + ex.GetType().Name);
        }
    }

    // The rule text itself, not only the contract: every profession reads Medicine's shared rules word for word. The R01-R16
    // legacy block is gone from every profession except Modified Allied Health, which keeps its owner-approved guidance rows.
    private static WritingValidatorSelfCheck.CaseResult SharedCoreRow(Func<AiGroundingContext, AiGroundedPrompt> buildPrompt)
    {
        const string name = "Every profession: the same rulebook version and Medicine's shared rule text word for word";
        try
        {
            var seen = Enum.GetValues<ExamProfession>().Select(profession =>
            {
                var prompt = buildPrompt(new AiGroundingContext
                {
                    Kind = RuleKind.Writing,
                    Profession = profession,
                    LetterType = "routine_referral",
                    Task = AiTaskMode.Score,
                });
                var system = prompt.SystemPrompt;
                var shared = SharedRuleLine.Matches(system).Select(m => m.Value).OrderBy(x => x, StringComparer.Ordinal).ToList();
                return new
                {
                    Profession = profession,
                    Version = prompt.Metadata.RulebookVersion,
                    Count = shared.Count,
                    Hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|", shared))))[..12],
                    Legacy = LegacyRuleLine.Matches(system).Count,
                };
            }).ToList();
            var versions = seen.Select(s => s.Version).Distinct().ToList();
            var hashes = seen.Select(s => s.Hash).Distinct().ToList();
            var stray = seen.Where(s => s.Legacy > 0 && s.Profession != ExamProfession.OtherAlliedHealth).Select(s => s.Profession.ToString()).ToList();
            var ok = versions.Count == 1 && hashes.Count == 1 && seen.All(s => s.Count > 0) && stray.Count == 0;
            return new(Group, name, "shared_rule_core", true, ok, ok,
                $"rulebook {string.Join(",", versions)}; shared text {string.Join(",", hashes)} ({seen[0].Count} rule lines) across {seen.Count} professions"
                + (stray.Count > 0 ? "; LEGACY RULES IN " + string.Join(", ", stray) : string.Empty));
        }
        catch (Exception ex)
        {
            return new(Group, name, "shared_rule_core", true, false, false, "check crashed: " + ex.GetType().Name);
        }
    }

    // The reviewer prompt is built once for all professions; only the context lines differ.
    private static WritingValidatorSelfCheck.CaseResult ReviewerContractRow()
    {
        const string name = "Reviewer prompt: the same valid-wording principles and the computed wording check for every profession";
        try
        {
            var texts = Enum.GetValues<ExamProfession>().Select(p =>
            {
                var finding = new WritingAssessmentRuleFinding(
                    "AI:OW-017", "register_jargon", "minor", LadyMessage, "a 20-year-old married lady", null, null, null, "genre_style");
                var request = new WritingReviewRequest(
                    Guid.Empty, "self-check", 0, null, "practice", p.ToString().ToLowerInvariant(), "LT-RR", string.Empty, Notes, Letter,
                    new WritingReviewScores(2, 4, 5, 3, 5, 3, 300), "self-check",
                    [WritingReviewFinding.From("f1", WritingReviewFindingOrigin.Ai, finding)],
                    [], [], null, (_, _) => Task.CompletedTask, WritingReviewMode.Shadow);
                return WritingReviewPrompt.Build(request, new WritingReviewOptions(), enhanced: false, issues: []);
            }).ToList();
            var doctrine = texts.Select(t => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(t[..t.IndexOf("Profession:", StringComparison.Ordinal)])))[..12]).Distinct().ToList();
            var ok = doctrine.Count == 1
                && texts.All(t => t.Contains("Valid English is never a fault, in any profession", StringComparison.Ordinal)
                    && t.Contains("Owner-taught clinical wording is valid English", StringComparison.Ordinal)
                    && t.Contains("Owner rules of 1 Dec 2026 (WA-05..WA-13)", StringComparison.Ordinal)
                    && t.Contains("WR-GP-01", StringComparison.Ordinal)
                    && t.Contains("WR-REQ-02", StringComparison.Ordinal)
                    && t.Contains("WR-PUR-03", StringComparison.Ordinal)
                    && t.Contains("Never double-count", StringComparison.Ordinal)
                    && t.Contains("wording check (computed)", StringComparison.Ordinal)
                    && t.Contains("Apply the SAME standard to every profession", StringComparison.Ordinal));
            return new(Group, name, "reviewer_contract", true, ok, ok,
                ok ? $"reviewer {WritingReviewPrompt.Version}, doctrine {doctrine[0]} identical for {texts.Count} professions" : "the reviewer doctrine differs between professions or lacks a principle");
        }
        catch (Exception ex)
        {
            return new(Group, name, "reviewer_contract", true, false, false, "check crashed: " + ex.GetType().Name);
        }
    }
}
