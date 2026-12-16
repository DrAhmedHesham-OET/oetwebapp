using System.Text.RegularExpressions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.TunableConfig;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public sealed record AiccWrIssueView(string Severity, string Category, string Anchor, string Quote, string Explanation, string RuleClass);

public sealed record AiccWrAnalysis(AiccWrContent Content, AiccWrEvidenceReport Evidence, IReadOnlyList<AiccValidationIssue> Issues)
{
    public IReadOnlyList<AiccWrIssueView> IssueViews => Issues.Select(AiccWrAnalyser.ToView).ToList();
}

/// <summary>The Writing Factory's pure deterministic analysis of one <c>writing_task</c> version: structure, fact skeleton, case notes, the
/// evidence map and the house-style checks, in one ordered list. The same function feeds the code validator (QA-02), the analysis endpoint and
/// the generation steps, so what a person sees is exactly what the validator will say.
/// Rule classes: OFFICIAL_CRITERION (accuracy and layout against the official criteria), HOUSE_STYLE (Dr Hesham's model-answer preferences:
/// never a candidate penalty), AUTHORING_INTEGRITY (engine checks on generated data). A house-style finding never exceeds medium, except three
/// that block on purpose: the platform word-count convention when far outside the band, the patient's full name repeated after the Re: line (WA-12)
/// and, on an urgent referral, current medicines the answer leaves out with no recorded reason (WA-11, raised by the evidence map).
/// A blind-relevance disagreement is not judged here: this function has no version id, so <see cref="AiccWrAnalysisService"/> adds it from the stored report.
/// This analyser is the pure half. The platform's own WritingRuleEngine Model Answer gate runs beside it in <see cref="AiccWrRulebookCheck"/> (the
/// engine is an injected service, so it cannot live in this static class); the validator, the analysis screen and the model-answer repair loop all
/// merge the two, so a factory answer is held to the same detectors as the platform's stored answers.</summary>
public static class AiccWrAnalyser
{
    private static AiccValidationIssue Issue(string severity, string category, string anchor, string quote, string ruleClass, string message)
        => new(severity, category, anchor, quote, AiccWrConstants.Tag(ruleClass, message));

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    public static AiccWrAnalysis Analyse(string? contentJson)
    {
        var content = AiccWrContentReader.Read(contentJson);
        var evidence = AiccWrEvidenceMap.Build(content);
        var issues = new List<AiccValidationIssue>();

        var imported = content.Origin == AiccWrConstants.OriginImported;
        foreach (var p in content.StructureProblems)
        {
            if (imported && p.Anchor == "factSkeleton") continue;
            var optionalModelAnswer = p.Anchor is "modelAnswer" or "modelAnswer.sentences";
            issues.Add(Issue(optionalModelAnswer ? AiccSeverities.Medium : AiccSeverities.High, "inconsistency", p.Anchor, "", AiccWrConstants.ClassIntegrity, p.Message));
        }

        CheckHeader(content, issues);
        if (imported && content.Skeleton is null)
            issues.Add(Issue(AiccSeverities.Low, "inconsistency", "factSkeleton", "", AiccWrConstants.ClassIntegrity,
                "These case notes were imported, so there is no fact skeleton: dates, ages and doses cannot be machine-checked against a timeline. A person confirms them."));
        else
            issues.AddRange(AiccWrFactSkeletonValidator.Validate(content.Skeleton, content.LetterType, content.Profession, content.Task.WriterRole));
        CheckNotes(content, issues);
        CheckCandidateWording(content, issues);
        CheckPurposeSafety(content, issues);
        issues.AddRange(evidence.Issues);
        if (content.ModelAnswer is { Sentences.Count: > 0 } letter) CheckHouseStyle(content, letter, evidence, issues);

        var ordered = issues
            .Select((issue, index) => (issue, index))
            .OrderBy(x => AiccAdjudicator.Rank(x.issue.Severity) * -1)
            .ThenBy(x => x.index)
            .Select(x => x.issue)
            .ToList();
        return new AiccWrAnalysis(content, evidence, ordered);
    }

    public static AiccWrIssueView ToView(AiccValidationIssue issue)
    {
        var ruleClass = "";
        var explanation = issue.Explanation;
        if (explanation.StartsWith('['))
        {
            var close = explanation.IndexOf(']');
            if (close > 1)
            {
                ruleClass = explanation[1..close];
                explanation = explanation[(close + 1)..].TrimStart();
            }
        }

        return new AiccWrIssueView(issue.Severity, issue.Category, issue.Anchor, issue.Quote, explanation, ruleClass);
    }

    // Header: letter type, profession, setting, recipient and task

    private static void CheckHeader(AiccWrContent c, List<AiccValidationIssue> issues)
    {
        if (!WritingLetterTypeTaxonomy.IsValidCatalogueLetterType(c.LetterType))
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "letterType", c.LetterType ?? "", AiccWrConstants.ClassOfficial,
                "The letter type is not one the platform's letter-type catalogue accepts (LT-RR, LT-UR, LT-DG, LT-TR, LT-NM or LT-OT), so reviewers cannot be grounded in the right rules."));
        if (AiccWrContentReader.CanonicalProfession(c.Profession) is null)
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "profession", c.Profession ?? "", AiccWrConstants.ClassOfficial,
                "The profession is not one the platform rulebooks know."));
        // The care setting is optional on the generation form (owner brief 17 Nov 2026): a task whose writer role already names the workplace ("the GP at Ashford Lane Medical Centre") is complete without it.
        if (string.IsNullOrWhiteSpace(c.Setting) && string.IsNullOrWhiteSpace(c.Task.WriterRole))
            issues.Add(Issue(AiccSeverities.Low, "inconsistency", "setting", "", AiccWrConstants.ClassIntegrity, "The clinical setting is not stated."));
        if (string.IsNullOrWhiteSpace(c.Recipient.Name) && string.IsNullOrWhiteSpace(c.Recipient.Role))
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "recipient", "", AiccWrConstants.ClassOfficial, "The recipient has neither a name nor a role."));
        if (c.Recipient.KnowsPatient is null)
            issues.Add(Issue(AiccSeverities.Low, "inconsistency", "recipient.knowsPatient", "", AiccWrConstants.ClassHouseStyle,
                "It is not stated whether the recipient already knows the patient; write for a reader who may not (known-reader rule)."));
        if (string.IsNullOrWhiteSpace(c.Task.Instruction))
            issues.Add(Issue(AiccSeverities.High, "inconsistency", "task.instruction", "", AiccWrConstants.ClassOfficial, "There is no writing task instruction for the candidate."));
        if (string.IsNullOrWhiteSpace(c.Task.WriterRole))
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "task.writerRole", "", AiccWrConstants.ClassOfficial, "The task does not say who the candidate is writing as."));
    }

    // Case notes (WRITE-CN-03, WRITE-CN-05)

    private static void CheckNotes(AiccWrContent c, List<AiccValidationIssue> issues)
    {
        var notes = c.Notes;
        // Section headings are layout, not patient facts: the counts and the relevance checks below are about the fact lines only. A version stored
        // before headings existed has none, so it is judged exactly as before.
        var facts = notes.Where(n => !n.IsHeading).ToList();
        var min = Tunables.AiccWrMinCaseNotes.Value;
        var max = Tunables.AiccWrMaxCaseNotes.Value;
        if (facts.Count > 0 && facts.Count < min)
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "caseNotes", "", AiccWrConstants.ClassOfficial,
                $"There are {facts.Count} case-note lines; fewer than {min} is too thin to support a complete, realistic model answer."));
        if (facts.Count > max)
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "caseNotes", "", AiccWrConstants.ClassOfficial, $"There are {facts.Count} case-note lines; more than {max}."));

        var seen = new HashSet<int>();
        var reportedOrder = false;
        for (var i = 0; i < notes.Count; i++)
        {
            var note = notes[i];
            var anchor = $"caseNotes[{i}].text";
            if (!seen.Add(note.N))
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"caseNotes[{i}].n", note.N.ToString(), AiccWrConstants.ClassIntegrity, $"The line number {note.N} is used twice."));
            else if (note.N != i + 1 && !reportedOrder)
            {
                reportedOrder = true;
                issues.Add(Issue(AiccSeverities.High, "inconsistency", $"caseNotes[{i}].n", note.N.ToString(), AiccWrConstants.ClassIntegrity,
                    $"Case-note lines must be numbered 1, 2, 3 ... in order; line {i + 1} is numbered {note.N}."));
            }

            if (string.IsNullOrWhiteSpace(note.Text))
                issues.Add(Issue(AiccSeverities.High, "inconsistency", anchor, "", AiccWrConstants.ClassIntegrity, $"Case-note line {note.N} is empty."));
            if (!note.IsHeading && note.Relevance != AiccWrConstants.RelevanceUnlabelled && !AiccWrConstants.Relevances.Contains(note.Relevance))
                issues.Add(Issue(AiccSeverities.Medium, "inconsistency", $"caseNotes[{i}].relevance", note.Relevance, AiccWrConstants.ClassIntegrity,
                    $"The relevance label '{note.Relevance}' is not essential, supporting, background or irrelevant."));

            var signals = AiccWrInjectionSignals.Scan(note.Text);
            if (signals.Count > 0)
                issues.Add(Issue(AiccSeverities.Medium, "other", anchor, Clip(note.Text, 160), AiccWrConstants.ClassIntegrity,
                    $"Case-note line {note.N} contains instruction-like wording ({string.Join(", ", signals)}). It is kept as data and never obeyed; a person should check it."));
        }

        var unlabelled = facts.Count(n => n.Relevance == AiccWrConstants.RelevanceUnlabelled);
        if (unlabelled > 0)
            issues.Add(Issue(AiccSeverities.Low, "inconsistency", "caseNotes", "", AiccWrConstants.ClassIntegrity,
                $"{unlabelled} case-note line(s) have no relevance label yet, so the evidence map cannot tell an omission from a deliberate exclusion for them."));

        var labelled = facts.Where(n => AiccWrConstants.Relevances.Contains(n.Relevance)).ToList();
        var minEssential = Tunables.AiccWrMinEssentialLines.Value;
        if (labelled.Count == facts.Count && facts.Count > 0 && labelled.Count(n => n.Relevance == AiccWrConstants.RelevanceEssential) < minEssential)
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "caseNotes", "", AiccWrConstants.ClassOfficial,
                $"Fewer than {minEssential} case-note lines are essential, so the notes may not carry enough clinical information for a complete model answer."));

        CheckCoverage(c, issues);
        CheckUrgentReferral(c, issues);
    }

    /// <summary>W-02 (owner brief 5 Dec 2026, Pellow regression): an urgent problem the notes record, referred on far later than the setting allows. Always
    /// high, so approval is blocked until it is fixed or a Super Admin dismisses it with a written reason (the clinician's decision and the reference),
    /// which is kept as the finding's adjudication. When the notes already frame the delay as a lapse, the message says so.</summary>
    private static void CheckUrgentReferral(AiccWrContent c, List<AiccValidationIssue> issues)
    {
        var letterDate = c.ModelAnswer?.Date;
        if (string.IsNullOrWhiteSpace(letterDate)) letterDate = c.Task.TodayDate;
        if (string.IsNullOrWhiteSpace(letterDate)) letterDate = c.Skeleton?.LetterDate;
        var maxDays = Tunables.AiccWrUrgentReferralMaxWorkingDays.Value;
        var taskText = string.Join(' ', new[] { c.Task.Instruction, c.Task.Purpose, c.Task.ExpectedAction }.Where(t => !string.IsNullOrWhiteSpace(t)));
        foreach (var delay in AiccWrClinicalTimeline.Find(c.Notes, letterDate, taskText, Tunables.AiccWrUrgentProblemTerms.Value, maxDays))
        {
            var index = c.Notes.ToList().FindIndex(n => n.N == delay.Line);
            var note = index >= 0 ? c.Notes[index].Text : string.Empty;
            issues.Add(Issue(AiccSeverities.High, "clinical_safety",
                index >= 0 ? $"caseNotes[{index}].text" : "caseNotes", Clip(note, 160), AiccWrConstants.ClassIntegrity,
                AiccWrClinicalTimeline.Message(delay, maxDays, Tunables.AiccWrUrgentReferralReference.Value)));
        }
    }

    /// <summary>WRITE-CN-05: what the fact skeleton records must be in the notes the candidate sees.</summary>
    private static void CheckCoverage(AiccWrContent c, List<AiccValidationIssue> issues)
    {
        if (c.Skeleton is null || c.Notes.Count == 0) return;
        var headingDates = AiccWrEvidenceMap.DatedHeadings(c.Notes);
        for (var i = 0; i < c.Skeleton.Medications.Count; i++)
        {
            var med = c.Skeleton.Medications[i];
            if (string.IsNullOrWhiteSpace(med.Name)) continue;
            var firstWord = med.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            var carrying = c.Notes.Where(n => n.Text.Contains(firstWord, StringComparison.OrdinalIgnoreCase)).ToList();
            if (carrying.Count == 0)
            {
                issues.Add(Issue(AiccSeverities.Medium, "inconsistency", $"factSkeleton.medications[{i}].name", med.Name, AiccWrConstants.ClassIntegrity,
                    $"{med.Name} is in the fact skeleton but no case-note line mentions it."));
                continue;
            }

            if (!string.IsNullOrWhiteSpace(med.Dose)
                && !carrying.Any(n => AiccWrQuantities.Numbers(n.Text, includeWords: true, includeOne: true).Contains(AiccWrQuantities.NormaliseNumber(med.Dose))))
                issues.Add(Issue(AiccSeverities.Medium, "inconsistency", $"factSkeleton.medications[{i}].dose", med.Dose!, AiccWrConstants.ClassIntegrity,
                    $"The dose {med.Dose} of {med.Name} is not in the case-note line(s) that mention it."));

            // OW-012: a full medicine date must be recorded for THAT medicine (its own line or the date heading above it), not just somewhere.
            foreach (var (field, value) in new[] { ("startDate", med.StartDate), ("stopDate", med.StopDate) })
            {
                if (value is not { Length: 10 } || value == c.Skeleton.LetterDate || !AiccWrFactSkeletonValidator.TryDate(value, out var md)) continue;
                var reading = new AiccWrDateRef(md.Day, md.Month, md.Year, value);
                var recorded = carrying.SelectMany(n => AiccWrQuantities.Dates(n.Text).Concat(headingDates.GetValueOrDefault(n.N) ?? []));
                if (recorded.Any(x => AiccWrQuantities.SameDate(reading, x))) continue;
                issues.Add(Issue(AiccSeverities.High, "unsupported_clinical_fact", $"factSkeleton.medications[{i}].{field}", value, AiccWrConstants.ClassIntegrity,
                    $"The case notes do not record {value} for {med.Name}: keep only the date precision the notes hold for this medicine, or null."));
            }
        }

        var noteDates = c.Notes.SelectMany(n => AiccWrQuantities.Dates(n.Text)).ToList();
        for (var i = 0; i < c.Skeleton.Events.Count; i++)
        {
            var e = c.Skeleton.Events[i];
            if (!AiccWrFactSkeletonValidator.TryDate(e.Date, out var d) || noteDates.Count == 0) continue;
            var reading = new AiccWrDateRef(d.Day, d.Month, d.Year, e.Date!);
            if (!noteDates.Any(x => AiccWrQuantities.SameDate(reading, x)))
                issues.Add(Issue(AiccSeverities.Low, "inconsistency", $"factSkeleton.events[{i}].date", e.Date!, AiccWrConstants.ClassIntegrity,
                    $"The date of event {e.Id} ({e.Date}) is not written in any case-note line."));
        }
    }

    // House style and layout of the model answer

    private static readonly TimeSpan RxTimeout = TimeSpan.FromSeconds(2);

    private static readonly Regex Contraction = new(
        @"\b(?:\w+n['’]t|I['’](?:m|ve|ll|d)|(?:you|we|they)['’](?:re|ve|ll|d)|(?:it|that|there|let|he|she|what|who)['’]s)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout);

    private static readonly Regex Brackets = new(@"[()\[\]]", RegexOptions.CultureInvariant, RxTimeout);

    // "also" is discouraged only as a linker: sentence-initial, after a comma or semicolon, or in "and also". The adverb inside a clause ("was also
    // prescribed") and "also known as" are ordinary English and are never flagged (WA-05 / WA-06).
    private static readonly Regex ConnectiveAlso = new(
        @"(?:^\s*|[,;]\s*|\band\s+)also\b(?!\s+known\s+as\b)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout);

    private static readonly HashSet<string> ApprovedLinkers = new(StringComparer.OrdinalIgnoreCase) { "to add", "in addition", "additionally" };

    private static readonly HashSet<string> NameTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        "mr", "mrs", "ms", "miss", "mx", "dr", "master", "prof", "professor",
    };

    private static readonly Regex NamedSalutation = new(@"^\s*Dear\s+(?:Dr|Mr|Mrs|Ms|Miss|Mx|Prof|Professor|Sister|Nurse)\b\.?\s+\S", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout);

    // Candidate-facing wording (owner brief 17 Oct 2026): no text a candidate can see may use the term AI or a variant. "AI" is matched case-sensitively so a name such as "Ai" is not flagged.
    private static readonly Regex BareAi = new(@"\bA\.?I\b", RegexOptions.CultureInvariant, RxTimeout);

    private static readonly Regex AiPhrases = new(
        @"\bartificial\s+intelligence\b|\bsecond\s+quality\s+review\b|\bgraded\s+by\s+AI\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout);

    private static string? ForbiddenTerm(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            var phrase = AiPhrases.Match(text);
            if (phrase.Success) return phrase.Value;
            var bare = BareAi.Match(text);
            return bare.Success ? bare.Value : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>The wording rule on everything a candidate can see: the task, the recipient, the case notes and the model answer. A hit is blocking: the text
    /// is rewritten without the term (a clinical "AI" abbreviation is spelled out).</summary>
    private static void CheckCandidateWording(AiccWrContent c, List<AiccValidationIssue> issues)
    {
        void Check(string anchor, string? text)
        {
            var term = ForbiddenTerm(text);
            if (term is null) return;
            issues.Add(Issue(AiccSeverities.High, "rule_violation", anchor, Clip(term, 160), AiccWrConstants.ClassIntegrity,
                $"The text uses the term '{term}'. No candidate-facing Writing text may mention AI or automated assessment (owner wording rule): rewrite it without that term."));
        }

        Check("task.instruction", c.Task.Instruction);
        Check("task.purpose", c.Task.Purpose);
        Check("recipient.name", c.Recipient.Name);
        Check("recipient.role", c.Recipient.Role);
        for (var n = 0; n < c.Notes.Count; n++) Check($"caseNotes[{n}].text", c.Notes[n].Text);
        if (c.ModelAnswer is { } answer)
        {
            Check("modelAnswer.salutation", answer.Salutation);
            Check("modelAnswer.reLine", answer.ReLine);
            Check("modelAnswer.closing", answer.Closing);
            Check("modelAnswer.signOff", answer.SignOff);
            for (var s = 0; s < answer.Sentences.Count; s++) Check($"modelAnswer.sentences[{s}].text", answer.Sentences[s].Text);
        }
    }

    // The candidate sees task.purpose ("Purpose of the letter: ..."), so it must not carry authoring data. A relevance label in label form: "irrelevant"
    // anywhere, "essential", "supporting" and "background" only bracketed or before a colon (ordinary words too: "essential follow-up"), and the word "relevance".
    private static readonly Regex PurposeRelevance = new(
        @"\b(?:irrelevant|relevance)\b|[\[(]\s*(?:essential|supporting|background)\s*[\])]|\b(?:essential|supporting|background)\s*:",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout);

    // A case-note line id: "line 3", "lines 4-6", "ln 3", "#3", "caseNotes[3]", "n=3".
    // shortcut: "L3" is not matched because it is also a spinal level (L4/L5); add it if authors start writing line ids that way.
    private static readonly Regex PurposeLineId = new(
        @"\b(?:lines?|ln)\.?\s*#?\d{1,3}\b|(?<![\w&])#\d{1,3}\b|\bcaseNotes\s*\[\s*\d+\s*\]|\bn\s*=\s*\d{1,3}\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout);

    private static readonly Regex PurposeModelAnswer = new(@"\bmodel[\s-]+answers?\b|\bsample\s+(?:letter|answer)s?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout);

    // A number, date, dose or result in the purpose ("12 mg", "45", "12/03/2024", "7.2").
    private static readonly Regex PurposeNumber = new(@"\d+(?:[.,/:-]\d+)*", RegexOptions.CultureInvariant, RxTimeout);

    // A titled name in the purpose ("Mrs Patel").
    private static readonly Regex PurposeTitledName = new(@"\b(?:Mr|Mrs|Ms|Miss|Mx|Master)\.?\s+([A-Z][A-Za-z'’-]+)", RegexOptions.CultureInvariant, RxTimeout);

    /// <summary>task.purpose is shown to the candidate. A relevance label, a case-note line id, a mention of the model answer, or a patient fact (a number,
    /// date, dose or a titled name) that is not in the case notes or the task is a Medium authoring-integrity finding: rewrite the purpose in plain words.
    /// Pure; one finding per kind.</summary>
    private static void CheckPurposeSafety(AiccWrContent c, List<AiccValidationIssue> issues)
    {
        var purpose = (c.Task.Purpose ?? string.Empty).Trim();
        if (purpose.Length == 0) return;
        void Add(string quote, string message) =>
            issues.Add(Issue(AiccSeverities.Medium, "inconsistency", "task.purpose", Clip(quote, 160), AiccWrConstants.ClassIntegrity,
                message + " The candidate sees the purpose, so rewrite it in plain words."));

        // Everything the candidate is also given, plus the skeleton's name: a fact found here is not new.
        var source = string.Join('\n', c.Notes.Select(n => n.Text)
            .Append(c.Task.Instruction ?? string.Empty).Append(c.Task.TodayDate ?? string.Empty).Append(c.Task.WriterRole ?? string.Empty)
            .Append(c.Recipient.Name ?? string.Empty).Append(c.Recipient.Role ?? string.Empty).Append(c.Skeleton?.Patient.Name ?? string.Empty));
        try
        {
            var label = PurposeRelevance.Match(purpose);
            if (label.Success)
                Add(label.Value, $"The purpose of the letter contains a relevance label ('{label.Value}'), which is authoring data.");
            var line = PurposeLineId.Match(purpose);
            if (line.Success)
                Add(line.Value, $"The purpose of the letter refers to a case-note line ('{line.Value}'); the candidate's notes have no line numbers.");
            var answer = PurposeModelAnswer.Match(purpose);
            if (answer.Success)
                Add(answer.Value, $"The purpose of the letter mentions the model answer ('{answer.Value}').");

            // shortcut: only numbers and titled names are compared with the notes; a new fact written in words alone ("her diabetes") is left to the reviewer.
            var newFacts = PurposeNumber.Matches(purpose).Select(m => m.Value)
                .Concat(PurposeTitledName.Matches(purpose).Select(m => m.Groups[1].Value))
                .Where(v => !source.Contains(v, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (newFacts.Count > 0)
                Add(string.Join(", ", newFacts), $"The purpose of the letter states something the case notes and the task do not ({string.Join(", ", newFacts.Take(5))}).");
        }
        catch (RegexMatchTimeoutException)
        {
            Add(purpose, "The purpose of the letter could not be checked within the time limit.");
        }
    }

    private static readonly object SpellingGate = new();
    private static string _spellingKey = "";
    private static IReadOnlyList<(Regex Pattern, string American, string British)> _spellingRules = [];

    internal static IReadOnlyList<(Regex Pattern, string American, string British)> SpellingRules()
    {
        var pairs = Tunables.AiccWrBritishSpellingPairs.Value;
        var key = string.Join('|', pairs);
        lock (SpellingGate)
        {
            if (key == _spellingKey) return _spellingRules;
            var rules = new List<(Regex Pattern, string American, string British)>();
            foreach (var pair in pairs)
            {
                var at = pair.IndexOf('=');
                if (at <= 0 || at >= pair.Length - 1) continue;
                var american = pair[..at].Trim();
                var british = pair[(at + 1)..].Trim();
                if (american.Length < 3 || british.Length < 3) continue;
                rules.Add((new Regex(@"\b" + Regex.Escape(american) + @"(?:s|d|ed|ing)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout), american, british));
            }

            _spellingRules = rules;
            _spellingKey = key;
            return rules;
        }
    }

    private static void CheckHouseStyle(AiccWrContent c, AiccWrLetter letter, AiccWrEvidenceReport evidence, List<AiccValidationIssue> issues)
    {
        const string House = AiccWrConstants.ClassHouseStyle;
        var maxSentence = Tunables.AiccWrMaxSentenceWords.Value;
        var spelling = SpellingRules();
        var connectors = Tunables.AiccWrDiscouragedConnectors.Value;

        for (var i = 0; i < letter.Sentences.Count; i++)
        {
            var s = letter.Sentences[i];
            var anchor = $"modelAnswer.sentences[{i}].text";
            var quote = Clip(s.Text, 160);
            try
            {
                var contraction = Contraction.Match(s.Text);
                if (contraction.Success)
                    issues.Add(Issue(AiccSeverities.Medium, "house_style", anchor, contraction.Value, House,
                        $"Sentence {s.Id} uses a contraction ('{contraction.Value}'). The house style writes model answers in full."));
                if (Brackets.IsMatch(s.Text))
                    issues.Add(Issue(AiccSeverities.Low, "house_style", anchor, quote, House, $"Sentence {s.Id} uses brackets; the house style avoids unnecessary brackets."));
                foreach (var rule in spelling)
                {
                    var m = rule.Pattern.Match(s.Text);
                    if (m.Success)
                        issues.Add(Issue(AiccSeverities.Medium, "language", anchor, m.Value, House,
                            $"'{m.Value}' is an American spelling; use the British form ({rule.British})."));
                }

                foreach (var word in connectors)
                {
                    var connector = word.Trim();
                    // WA-05 / WA-06: the approved additive linkers are never flagged, whatever the admin list holds.
                    if (connector.Length == 0 || ApprovedLinkers.Contains(connector)) continue;
                    var isAlso = string.Equals(connector, "also", StringComparison.OrdinalIgnoreCase);
                    var m = isAlso
                        ? ConnectiveAlso.Match(s.Text)
                        : Regex.Match(s.Text, (connector.Equals("so", StringComparison.OrdinalIgnoreCase) ? @"(?<!\b(?:do|does|did|done|doing|if|or)\s)" : "") + @"\b" + Regex.Escape(connector) + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout);
                    if (!m.Success) continue;
                    var shown = isAlso ? "also" : m.Value;
                    issues.Add(Issue(AiccSeverities.Low, "house_style", anchor, shown, House,
                        $"Sentence {s.Id} uses '{shown}' as a linker, which the house style avoids (WA-05 / WA-06: link an added point with In addition, Additionally or To add; a preference, not a candidate error)."));
                }
            }
            catch (RegexMatchTimeoutException)
            {
                issues.Add(Issue(AiccSeverities.Low, "other", anchor, quote, House, $"Sentence {s.Id} could not be scanned for style within the time limit."));
            }

            foreach (var abbreviation in ClinicalAbbreviationGlossary.FindFrequencies(s.Text).Where(f => f.Abbreviation))
                issues.Add(Issue(AiccSeverities.Medium, "rule_violation", anchor, abbreviation.Raw, House,
                    $"'{abbreviation.Raw}' is a frequency abbreviation. A model answer writes every frequency in full (QD and QOD are never abbreviated: QD is misread as QID)."));

            var words = AiccWrWordCount.Count(s.Text);
            if (words > maxSentence)
                issues.Add(Issue(AiccSeverities.Low, "house_style", anchor, quote, House, $"Sentence {s.Id} is {words} words; consider splitting it (the guide is {maxSentence})."));
        }

        // Paragraphs: length, and an introduction that is purpose-focused and concise.
        var maxParagraph = Tunables.AiccWrMaxParagraphWords.Value;
        var maxIntro = Tunables.AiccWrIntroMaxWords.Value;
        foreach (var run in AiccWrContentReader.ParagraphRuns(letter))
        {
            var first = run[0];
            var words = run.Sum(i => AiccWrWordCount.Count(letter.Sentences[i].Text));
            var role = letter.Sentences[first].ParagraphRole;
            var anchor = $"modelAnswer.sentences[{first}].text";
            var quote = Clip(letter.Sentences[first].Text, 160);
            // A length guide is a style signal, never an error: it stays Low and never blocks.
            if (role == AiccWrConstants.RoleIntroduction && words > maxIntro)
                issues.Add(Issue(AiccSeverities.Low, AiccFindingCategories.LengthGuide, anchor, quote, House, $"The introduction is {words} words; the house guide is about {maxIntro}. This is a style signal only, not an error."));
            else if (words > maxParagraph)
                issues.Add(Issue(AiccSeverities.Low, AiccFindingCategories.LengthGuide, anchor, quote, House, $"This paragraph is {words} words; the house guide is about {maxParagraph}. This is a style signal only, not an error."));
        }

        CheckFullNameRepeat(c, letter, issues);

        // Paragraph order: the introduction first, the contact offer last.
        if (letter.Sentences[0].ParagraphRole != AiccWrConstants.RoleIntroduction)
            issues.Add(Issue(AiccSeverities.Low, "house_style", "modelAnswer.sentences[0].paragraphRole", letter.Sentences[0].ParagraphRole, House, "The first paragraph is not the introduction."));
        var lastIndex = letter.Sentences.Count - 1;
        for (var i = 0; i < lastIndex; i++)
        {
            if (letter.Sentences[i].ParagraphRole == AiccWrConstants.RoleContact)
                issues.Add(Issue(AiccSeverities.Low, "house_style", $"modelAnswer.sentences[{i}].paragraphRole", AiccWrConstants.RoleContact, House, "The contact offer is not the final paragraph."));
        }

        foreach (var s in letter.Sentences.Select((s, i) => (s, i)).Where(x => !AiccWrConstants.ParagraphRoles.Contains(x.s.ParagraphRole)))
            issues.Add(Issue(AiccSeverities.Low, "inconsistency", $"modelAnswer.sentences[{s.i}].paragraphRole", s.s.ParagraphRole, AiccWrConstants.ClassIntegrity,
                $"The paragraph role '{s.s.ParagraphRole}' is not one the studio knows."));

        // Word count: the platform convention, shared with candidate grading.
        var count = evidence.WordCount;
        if (AiccWrWordCount.SeverityFor(count.BodyWords) is { } severity)
        {
            var far = severity == AiccSeverities.High;
            issues.Add(Issue(severity, far ? "rule_violation" : AiccFindingCategories.LengthGuide, "modelAnswer.sentences[0].text", "", House,
                $"The letter body is {count.BodyWords} words by the platform convention ({AiccWrWordCount.ConventionText}); the target is {count.Min} to {count.Max}."
                + (far ? " That is far outside the band, so the version is blocked before any paid review." : "")));
        }

        CheckLayout(c, letter, issues);
    }

    /// <summary>The WA-12 full-name pattern of the fact skeleton's patient (first name, at most one middle name or initial, surname), or null when the
    /// skeleton has no first name. Shared by the check below and the one-click correction (<see cref="AiccWrCorrections"/>).</summary>
    internal static (Regex Pattern, string First, string Last)? FullNamePattern(AiccWrContent c)
    {
        var parts = (c.Skeleton?.Patient.Name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !NameTitles.Contains(p.TrimEnd('.'))).ToList();
        if (parts.Count < 2 || parts[0].TrimEnd('.').Length < 2) return null;
        var first = parts[0];
        var last = parts[^1];
        // One middle name or initial may sit between the two ("Sarah J. Thompson").
        return (new Regex(
            @"\b" + Regex.Escape(first) + @"(?:\s+(?-i:[A-Z])[\w.'’-]*)?\s+" + Regex.Escape(last) + @"\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RxTimeout),
            first, last);
    }

    /// <summary>Whether a word is a personal title ("Mrs", "Dr.").</summary>
    internal static bool IsNameTitle(string word) => NameTitles.Contains(word.TrimEnd('.'));

    /// <summary>WA-12: after the Re: line the patient is title + surname and then pronouns, never the full first + last name again (the introduction
    /// included). The name is the fact skeleton's; a skeleton with no first name (a surname only, an initial, or an import with no skeleton) is skipped.</summary>
    private static void CheckFullNameRepeat(AiccWrContent c, AiccWrLetter letter, List<AiccValidationIssue> issues)
    {
        if (FullNamePattern(c) is not { } name) return;
        var (fullName, first, last) = name;
        var hits = new List<int>();
        try
        {
            for (var i = 0; i < letter.Sentences.Count; i++)
                if (fullName.IsMatch(letter.Sentences[i].Text)) hits.Add(i);
        }
        catch (RegexMatchTimeoutException)
        {
            return;
        }

        if (hits.Count == 0) return;
        var at = hits[0];
        issues.Add(Issue(AiccSeverities.High, "rule_violation", $"modelAnswer.sentences[{at}].text", Clip(letter.Sentences[at].Text, 160), AiccWrConstants.ClassHouseStyle,
            "The model answer repeats the patient's full name (" + first + " " + last + ") after the Re: line in sentence "
            + string.Join(", ", hits.Select(i => letter.Sentences[i].Id)) + ". Fix: use title + surname (WA-12), then pronouns."));
    }

    internal static void CheckLayout(AiccWrContent c, AiccWrLetter letter, List<AiccValidationIssue> issues)
    {
        // W-03 (owner brief 5 Dec 2026): the Model Answer PDF prints exactly these parts, so a missing one is a missing part of the exported letter (the
        // pasted Pellow answer had no address and no date). Each blocks approval until it is added.
        if (letter.RecipientBlock.Count == 0)
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "modelAnswer.recipientBlock", "", AiccWrConstants.ClassOfficial,
                "The letter has no recipient block (name, role and each address component on its own line), so the exported model answer would have no address."));
        if (string.IsNullOrWhiteSpace(letter.Date))
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "modelAnswer.date", "", AiccWrConstants.ClassOfficial,
                "The letter has no date, so the exported model answer would have none. Add the task's date."));
        if (string.IsNullOrWhiteSpace(letter.Salutation))
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "modelAnswer.salutation", "", AiccWrConstants.ClassOfficial, "The letter has no salutation."));
        if (string.IsNullOrWhiteSpace(letter.ReLine))
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "modelAnswer.reLine", "", AiccWrConstants.ClassOfficial, "The letter has no Re: line (patient name and date of birth)."));
        else if (!string.IsNullOrWhiteSpace(c.Skeleton?.Patient.DateOfBirth) && AiccWrQuantities.Dates(letter.ReLine).Count == 0)
            issues.Add(Issue(AiccSeverities.Medium, "rule_violation", "modelAnswer.reLine", letter.ReLine, AiccWrConstants.ClassOfficial,
                "The notes record a date of birth, but the Re: line shows none (the date of birth takes priority over age)."));
        if (string.IsNullOrWhiteSpace(letter.Closing))
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "modelAnswer.closing", "", AiccWrConstants.ClassOfficial, "The letter has no closing (Yours sincerely or Yours faithfully)."));
        if (string.IsNullOrWhiteSpace(letter.SignOff))
            issues.Add(Issue(AiccSeverities.High, "rule_violation", "modelAnswer.signOff", "", AiccWrConstants.ClassOfficial,
                "The letter has no sign-off (the writer's name and designation under the closing)."));

        if (!string.IsNullOrWhiteSpace(letter.Salutation) && !string.IsNullOrWhiteSpace(letter.Closing))
        {
            var expected = NamedSalutation.IsMatch(letter.Salutation) ? "sincerely" : "faithfully";
            if (!letter.Closing.Contains(expected, StringComparison.OrdinalIgnoreCase))
                issues.Add(Issue(AiccSeverities.Medium, "house_style", "modelAnswer.closing", letter.Closing, AiccWrConstants.ClassHouseStyle,
                    $"The salutation '{letter.Salutation}' goes with 'Yours {expected}' (a role or anonymous salutation closes 'Yours faithfully', a named one 'Yours sincerely')."));
        }

        if (!string.IsNullOrWhiteSpace(letter.Date))
        {
            var written = AiccWrQuantities.Dates(letter.Date);
            var allowed = new List<AiccWrDateRef>(AiccWrQuantities.Dates(c.Task.TodayDate));
            if (AiccWrFactSkeletonValidator.TryDate(c.Skeleton?.LetterDate, out var ld))
                allowed.Add(new AiccWrDateRef(ld.Day, ld.Month, ld.Year, ld.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
            if (written.Count > 0 && allowed.Count > 0 && !written.Any(w => allowed.Any(a => AiccWrQuantities.SameDate(w, a))))
                issues.Add(Issue(AiccSeverities.Medium, "house_style", "modelAnswer.date", letter.Date, AiccWrConstants.ClassHouseStyle,
                    "The letter date differs from the task's date; the letter is dated the day the notes were written (never later than the notes)."));
        }

        var surname = c.Skeleton?.Patient.Name?.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
        if (!string.IsNullOrWhiteSpace(letter.ReLine) && !string.IsNullOrWhiteSpace(surname)
            && !letter.ReLine.Contains(surname, StringComparison.OrdinalIgnoreCase))
            issues.Add(Issue(AiccSeverities.Low, "rule_violation", "modelAnswer.reLine", letter.ReLine, AiccWrConstants.ClassOfficial,
                "The Re: line does not carry the patient's name from the fact skeleton."));
    }
}

/// <summary>The code validator of the Writing Factory (role R6, QA-02). It runs in the code-validation stage next to the generic validators and
/// is the same analysis the studio shows, so a finding on screen is a finding in the version's review record. A high or critical issue blocks
/// the version before any paid review.</summary>
public sealed class AiccWrValidators(AiccWrRulebookCheck rulebook) : IAiccAssetValidator
{
    public string Name => "writing_factory";

    public bool Handles(string skill, string assetType)
        => string.Equals(skill, AiccSkills.Writing, StringComparison.Ordinal) && string.Equals(assetType, AiccWrConstants.AssetType, StringComparison.Ordinal);

    /// <summary>The factory's own analysis plus the platform Model Answer rulebook gate (<see cref="AiccWrRulebookCheck"/>): one list, so what the studio shows is what the review record holds.</summary>
    public IReadOnlyList<AiccValidationIssue> Validate(AiccAsset asset, string contentJson)
    {
        var analysis = AiccWrAnalyser.Analyse(contentJson);
        return AiccWrRulebookCheck.Merge(analysis.Issues, rulebook.Check(analysis.Content));
    }
}
