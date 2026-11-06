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

    private sealed record FairnessCase(string Id, string Name, string Quote, string Message, string? ExpectKind, string? ExpectCriterion = null);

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
    ];

    // The grader and reviewer text every profession must carry unchanged.
    private static readonly string[] ContractMarkers =
    [
        "28. Known reader",
        "29. Person descriptors",
        "30. Age notation",
        "31. Value and unit notation",
        "32. Optional personal details",
        "33. One finding, one problem",
        "34. One standard for every profession",
        "SOURCE-GROUNDING CHECK",
        "ADDENDUM FIVE",
        "severity advisory",
    ];

    private static readonly string[] LetterTypes =
        ["routine_referral", "urgent_referral", "discharge", "transfer_letter", "non_medical_referral", "other_letters"];

    // A line of the prompt's rulebook that comes from a shared family. Profession rows (MED-W, NUR-W, PRD-...) differ on purpose.
    private static readonly System.Text.RegularExpressions.Regex SharedRuleLine = new(
        @"^- \*\*(?:OW|DH-W|G-W|OWN-W|OA\d?)-[^*]+\*\*.*$",
        System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly System.Text.RegularExpressions.Regex LegacyRuleLine = new(
        @"^- \*\*R\d\d\.\d+\*\*",
        System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static IReadOnlyList<WritingValidatorSelfCheck.CaseResult> Run(Func<AiGroundingContext, AiGroundedPrompt>? buildPrompt)
    {
        var results = new List<WritingValidatorSelfCheck.CaseResult>();

        foreach (var c in Cases)
        {
            var verdict = WritingValidWordingGuard.Check(c.Quote, c.Message);
            var ok = c.ExpectKind is null
                ? verdict is null
                : verdict is not null && verdict.Kind == c.ExpectKind && (c.ExpectCriterion is null || verdict.Criterion == c.ExpectCriterion);
            results.Add(new(Group, $"{c.Id}: {c.Name}", "valid_wording_guard", c.ExpectKind is not null, verdict is not null, ok,
                verdict is null ? "finding kept" : "advisory (" + verdict.Kind + ")"));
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

    // T11: the real grounded grading prompt for this profession, across every letter type.
    private static WritingValidatorSelfCheck.CaseResult ContractRow(
        ExamProfession profession, Func<AiGroundingContext, AiGroundedPrompt>? buildPrompt, HashSet<string> allProfessions)
    {
        var name = $"{profession}: one candidate-grading contract (firewall 28-34, source-grounding, advisory severity) in the real grading prompt";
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
