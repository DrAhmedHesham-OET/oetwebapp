using OetLearner.Api.Services.Writing;
using OetLearner.Api.Services.Writing.Paper;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>On-demand admin evidence for the "Assess a candidate letter" part of the owner's 5 Dec 2026 brief ("Writing &amp; Speaking Factory - Final fixes and
/// acceptance criteria", W-04 to W-07). Every row runs the REAL pure function on an invented, anonymous fixture: no database, no provider, no model call. The
/// detection rows use a fixed list of every platform profession, so they test the code and not the admin's profession list; the other thresholds are the
/// tunables' current values (stated in the detail where they matter). Each detail states what was expected and what happened.</summary>
public static class AiccWrAssessSelfCheck
{
    private const string Detection = "Letter detection";
    private const string Completeness = "Transcript completeness";
    private const string Coverage = "Coverage reconciliation";
    private const string Rules = "Rule IDs";
    private const string Gate = "Assessment gate";

    private static readonly string[] AllProfessions =
    [
        "Medicine", "Nursing", "Dentistry", "Pharmacy", "Physiotherapy", "Veterinary", "Optometry", "Radiography", "OccupationalTherapy", "SpeechPathology",
        "Podiatry", "Dietetics", "OtherAlliedHealth",
    ];

    public static void Run(Action<string, string, bool, string> check)
    {
        Guarded(check, Detection, DetectionRows);
        Guarded(check, Completeness, CompletenessRows);
        Guarded(check, Coverage, CoverageRows);
        Guarded(check, Rules, RuleRows);
        Guarded(check, Gate, GateRows);
    }

    // Production QA, 6 Dec 2026: the Command Centre sends the rulebooks' CamelCase code, and the gate read "OccupationalTherapy" as no profession at all.
    private static void GateRows(Action<string, string, bool, string> check)
    {
        var refused = AllProfessions.Concat(new[] { "occupational-therapy", "Occupational Therapy", "occupational_therapy", "speech_pathology", "other_allied_health" })
            .Where(p => !WritingAssessmentPreflightService.IsSupportedProfession(p)).ToList();
        check(Gate, "The full assessment gate accepts every profession the Command Centre offers, in every spelling",
            refused.Count == 0, "Expected none refused. Refused: " + (refused.Count == 0 ? "none" : string.Join(", ", refused)) + ".");
        check(Gate, "A profession no rulebook knows is still refused", !WritingAssessmentPreflightService.IsSupportedProfession("Astrology"),
            "Expected \"Astrology\" to be refused.");
    }

    private static void Guarded(Action<string, string, bool, string> check, string group, Action<Action<string, string, bool, string>> rows)
    {
        try
        {
            rows(check);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            check(group, "The checks of this group ran to the end", false, "The group stopped with " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static string Said(AiccWrProfessionGuess p) => (p.Value ?? "none") + " (" + p.Level + ", source " + p.Source + ")";

    private static void DetectionRows(Action<string, string, bool, string> check)
    {
        // An unsigned letter: its last sentence names the GP (the reader). Only short lines without a full stop are read as a sign-off.
        const string unsigned =
            "Dear Dr Reed,\nRe: Mr Tom Hart\nI am writing about Mr Hart, who has completed six sessions for his left knee. His range of movement has improved to "
            + "110 degrees of flexion and he now follows a home exercise programme.\nHe walks without a limp.\nIf you have any questions, please contact the GP.";
        var plain = AiccWrLetterTypeDetector.Detect(null, null, unsigned, AllProfessions);
        check(Detection, "An unsigned letter is not read as Medicine from its last sentence", plain.Profession.Value == "Physiotherapy",
            "Expected Physiotherapy from the body wording (range of movement, flexion), not Medicine from \"please contact the GP.\". Got " + Said(plain.Profession) + ".");

        // DET-17 of the 5 Dec 2026 evidence run: an unsigned dietetics letter without a task was read as Medicine (low).
        const string diet =
            "Dear Dr Reed,\nRe: Mrs Ann Lowe\nI reviewed Mrs Lowe's food diary today. Her carbohydrate intake is spread unevenly through the day, and we agreed a meal "
            + "plan with three regular meals.\nHer BMI is 31.\nIf you have any questions, please contact the GP.";
        var dietPlain = AiccWrLetterTypeDetector.Detect(null, null, diet, AllProfessions);
        check(Detection, "An unsigned dietetics letter is Dietetics, not Medicine", dietPlain.Profession.Value == "Dietetics",
            "Expected Dietetics from \"food diary\", \"carbohydrate intake\" and \"meal plan\". Got " + Said(dietPlain.Profession) + ".");
        var gpDiet = AiccWrLetterTypeDetector.Detect(null, null, diet.Replace("If you have any questions, please contact the GP.", "Yours sincerely,\nDr J Moss, GP"), AllProfessions);
        check(Detection, "A doctor's signed letter about a meal plan stays Medicine", gpDiet.Profession.Value == "Medicine",
            "The writer's own sign-off outweighs dietetic wording in the body. Got " + Said(gpDiet.Profession) + ".");

        const string khan =
            "Dear Dr Reed,\nRe: Mrs Ann Lowe\nI reviewed Mrs Lowe's medicines today and found two products that both contain paracetamol. I have advised her to stop "
            + "one of them.\nPlease review her pain relief at her next appointment.\nYours sincerely,\nDr A Khan, Pharmacist";
        var pharm = AiccWrLetterTypeDetector.Detect(null, null, khan, AllProfessions);
        check(Detection, "\"Dr A Khan, Pharmacist\" in the sign-off is Pharmacy", pharm.Profession.Value == "Pharmacy",
            "Expected Pharmacy: a specific role outranks \"Dr\" in the same sign-off. Got " + Said(pharm.Profession) + ".");

        const string cut =
            "Dear Dr Reed,\nRe: Mr Tom Hart\nThank you for seeing Mr Hart, whose knee pain has not settled after six weeks of treatment.\nYours sincerely,\nJ Patel\nPhysio";
        var physio = AiccWrLetterTypeDetector.Detect(null, null, cut, AllProfessions);
        check(Detection, "A sign-off cut short to \"Physio\" is Physiotherapy", physio.Profession.Value == "Physiotherapy",
            "Expected Physiotherapy from the handwritten \"Physio\". Got " + Said(physio.Profession) + ".");

        const string pharmTask =
            "You are a pharmacist at a community pharmacy. Your patient, Mrs Ann Lowe, has asked for advice. Write a letter to her GP, Dr Reed, about her medicines.";
        const string pharmLetter =
            "Dear Dr Reed,\nRe: Mrs Ann Lowe\nMrs Lowe takes two products that both contain paracetamol. Please contact the GP practice nurse if a dose check is needed.\n"
            + "Yours sincerely,\nA Khan";
        var toGp = AiccWrLetterTypeDetector.Detect(pharmTask, "Mrs Ann Lowe, 71\nTakes two paracetamol products", pharmLetter, AllProfessions);
        check(Detection, "A pharmacist writing to a GP is Pharmacy", toGp.Profession.Value == "Pharmacy",
            "Expected Pharmacy from the task's \"You are a pharmacist\" (the GP is the reader). Got " + Said(toGp.Profession) + ".");

        const string physioTask = "You are a physiotherapist at a sports injury clinic. Write a letter to the patient's GP, Dr Reed.";
        const string physioLetter =
            "Dear Dr Reed,\nRe: Mr Tom Hart\nMr Hart has finished his treatment. His range of movement is now full, and the GP may review him if pain returns.\n"
            + "Yours sincerely,\nJ Patel";
        var physioToGp = AiccWrLetterTypeDetector.Detect(physioTask, "Mr Tom Hart, 34\nLeft knee sprain", physioLetter, AllProfessions);
        check(Detection, "A physiotherapist writing to a GP is Physiotherapy", physioToGp.Profession.Value == "Physiotherapy",
            "Expected Physiotherapy from the task's \"You are a physiotherapist\". Got " + Said(physioToGp.Profession) + ".");

        // The model check: an unsure or unsupported answer refuses; it never defaults to Medicine.
        var neutral = AiccWrLetterTypeDetector.Detect(null, null, "Dear Mr Reed,\nRe: Ms Ann Lowe\nThank you for seeing Ms Lowe.\nYours sincerely,\nA Khan", AllProfessions);
        string refusal;
        try
        {
            var merged = AiccWrContextCheck.Merge(neutral, new AiccWrContextCheck.Reply("Medicine", "LT-RR", 0.9, string.Empty, "The reader is a doctor."), true, false);
            refusal = "not refused: " + Said(merged.Profession);
        }
        catch (ApiException ex)
        {
            refusal = ex.ErrorCode;
        }

        check(Detection, "A model answer without the writer's own words is refused, never used as Medicine", refusal == "writing_assess_profession_unclear",
            "The text check found no profession; the model said Medicine with no evidence of the writer's role. Expected writing_assess_profession_unclear. Got " + refusal + ".");

        var agreed = AiccWrContextCheck.Merge(plain, new AiccWrContextCheck.Reply("Physiotherapy", "LT-OT", 0.9, "home exercise programme", "Physiotherapy wording."), true, false);
        check(Detection, "A model answer that agrees raises the confidence and is marked as a model check",
            agreed.Profession.Value == "Physiotherapy" && agreed.Profession.Source == AiccWrContextCheck.SourceModel && agreed.Profession.Level == "high",
            "Expected Physiotherapy, high, source model (model confidence 0.9; Tunables: Letter-type detection: confidence called high). Got " + Said(agreed.Profession) + ".");
    }

    private static PaperReadLine Line(int top, string text, int left = 80, int right = 560) => new(text, "handwritten", [top, left, top + 30, right], false);

    private static void CompletenessRows(Action<string, string, bool, string> check)
    {
        // The defaults (3 times the usual spacing; a line over 0.6 of the width with fewer than 3 words), so the rows test the code, not the settings.
        var gap = new[]
        {
            Line(100, "She has had a cough"), Line(140, "for three weeks and it"), Line(180, "is worse at night when"), Line(220, "she lies down to sleep"),
            Line(400, "She does not smoke and"), Line(440, "drinks no alcohol at all"),
        };
        var gapNotes = AiccWrPageCompleteness.ForLines(gap, 3, 0.6, 3);
        check(Completeness, "A gap far larger than the usual line spacing is flagged as possible skipped lines",
            gapNotes.Any(n => n.StartsWith(AiccWrPageCompleteness.SkippedLines, StringComparison.Ordinal)),
            "Lines 40 units apart with one gap of 180 (4.5 times). Expected a \"possible skipped lines\" note. Got: " + (gapNotes.Count == 0 ? "none" : string.Join(" | ", gapNotes)));

        var normal = new[]
        {
            Line(100, "She has had a cough"), Line(140, "for three weeks and it"), Line(180, "is worse at night when"), Line(220, "she lies down to sleep"),
            Line(260, "She does not smoke and"), Line(300, "drinks no alcohol at all"),
        };
        var normalNotes = AiccWrPageCompleteness.ForLines(normal, 3, 0.6, 3);
        check(Completeness, "An evenly written page raises no completeness note", normalNotes.Count == 0,
            "Six lines 40 units apart, each under 0.6 of the width. Expected none. Got: " + (normalNotes.Count == 0 ? "none" : string.Join(" | ", normalNotes)));

        var wide = new[] { Line(100, "She has had a cough"), Line(140, "and", 60, 900), Line(180, "is worse at night when") };
        var wideNotes = AiccWrPageCompleteness.ForLines(wide, 3, 0.6, 3);
        check(Completeness, "A line across most of the page read as one word is flagged as possibly truncated",
            wideNotes.Any(n => n.StartsWith(AiccWrPageCompleteness.TruncatedLine, StringComparison.Ordinal)),
            "A line spanning 0.84 of the width read as \"and\". Expected a \"possible truncated line\" note. Got: " + (wideNotes.Count == 0 ? "none" : string.Join(" | ", wideNotes)));
    }

    private static void CoverageRows(Action<string, string, bool, string> check)
    {
        // An MRI the notes record as requested, written as "urgent" in the letter, with the grader's Content correction on those words.
        const string letter =
            "Dear Dr Jones,\nRe: Mr Paul Hall\nI am writing to refer Mr Hall, who has had low back pain for three months. I have arranged an urgent MRI scan of his "
            + "lumbar spine.\nYours sincerely,\nDr Lee";
        var facts = new List<WritingLetterAssessmentFact>
        {
            new("required", "Low back pain for three months", "case-note-line:2", "included_accurately", "low back pain for three months", "The candidate included a matching case-note fact."),
            new("required", "MRI requested", "case-note-line:3", "included_accurately", "MRI scan", "The candidate included a matching case-note fact."),
        };
        var findings = new List<WritingLetterAssessmentFinding>
        {
            new("content", "major", "accuracy", "urgent MRI", "The case notes say an MRI was requested; they do not say it is urgent.", "an MRI scan", "AI.content", "grader",
                null, null, false),
        };
        var (outFacts, outFindings) = WritingFactMapService.Reconcile(facts, letter, findings);
        var mri = outFacts[1];
        var pain = outFacts[0];
        var linked = outFindings[0].SourceReference;
        check(Coverage, "A case-note line the letter changes (\"MRI requested\" written as \"urgent MRI\") is Included, but altered",
            mri.CandidateStatus == WritingFactMapService.StatusIncludedAltered && pain.CandidateStatus == "included_accurately" && linked == "case-note-line:3",
            "Expected MRI requested -> included_altered, the back-pain line unchanged, and the finding linked to case-note-line:3. Got " + mri.CandidateStatus + ", "
            + pain.CandidateStatus + ", finding linked to " + (linked ?? "nothing") + ". " + (mri.Explanation ?? string.Empty));

        var compound = new List<WritingLetterAssessmentFact>
        {
            new("required", "Chest pain; shortness of breath; ankle swelling", "case-note-line:4", "included_accurately", "chest pain", "The candidate included a matching case-note fact."),
        };
        var (partFacts, _) = WritingFactMapService.Reconcile(compound,
            "Dear Dr Jones,\nRe: Mrs Jean Ray\nMrs Ray reported chest pain and shortness of breath on exertion.\nYours sincerely,\nDr Lee", []);
        var part = partFacts[0];
        check(Coverage, "A compound case-note line the letter covers only in part is Partly included, naming the missing part",
            part.CandidateStatus == WritingFactMapService.StatusPartiallyIncluded && (part.Explanation ?? string.Empty).Contains("ankle swelling", StringComparison.Ordinal),
            "Expected partially_included with \"ankle swelling\" named as missing. Got " + part.CandidateStatus + ". " + (part.Explanation ?? string.Empty));

        var figure = new List<WritingLetterAssessmentFact>
        {
            new("required", "BP 150/90", "case-note-line:5", "included_accurately", "blood pressure", "The candidate included a matching case-note fact."),
        };
        var (figureFacts, _) = WritingFactMapService.Reconcile(figure,
            "Dear Dr Jones,\nRe: Mrs Jean Ray\nHer BP was 150/95 at the clinic.\nYours sincerely,\nDr Lee", []);
        check(Coverage, "A figure in the notes that the letter does not contain makes the line Included, but altered",
            figureFacts[0].CandidateStatus == WritingFactMapService.StatusIncludedAltered && (figureFacts[0].Explanation ?? string.Empty).Contains("90", StringComparison.Ordinal),
            "Notes BP 150/90, letter 150/95. Expected included_altered naming 90. Got " + figureFacts[0].CandidateStatus + ". " + (figureFacts[0].Explanation ?? string.Empty));
    }

    private static void RuleRows(Action<string, string, bool, string> check)
    {
        var all = new List<string> { "WA-01", "WA-02", "WA-03", "WA-04" };
        all.AddRange(AiccWrOwnerRules.Expected);
        var full = AiccWrOwnerRules.Line(all);
        check(Rules, "A rule list with WA-05 to WA-13 reads \"present: yes\"", full == "yes", "Expected yes. Got " + full + ".");

        var short13 = AiccWrOwnerRules.Missing(AiccWrOwnerRules.Expected.Where(r => r != "WA-13").ToList());
        check(Rules, "A rule list without WA-13 reports WA-13 missing", short13.Count == 1 && short13[0] == "WA-13",
            "Expected [WA-13]. Got [" + string.Join(", ", short13) + "].");

        var none = AiccWrOwnerRules.Missing(null);
        check(Rules, "A run that recorded no rules reports all nine missing", none.Count == AiccWrOwnerRules.Expected.Count,
            "Expected " + AiccWrOwnerRules.Expected.Count + " missing. Got " + none.Count + ": " + string.Join(", ", none) + ".");
    }
}
