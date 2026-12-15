using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Writing;

/// <summary>What the platform rulebook gate said about one model answer: whether it ran, under which versions, and how many findings it raised.</summary>
public sealed record AiccWrEngineCheckInfo(bool Ran, string? ValidatorVersion, string? RulebookVersion, string? RulePack, int Findings, string Note);

/// <summary>
/// The Writing Factory's link to the platform's own Model Answer rulebook gate. It makes the SAME call the existing Model Answer tables make
/// (<c>WritingRuleEngine.Lint</c> in Model Answer mode, filtered by <c>ModelAnswerBlockingFindings</c>, with the case notes and the task as source),
/// so a factory answer and a stored answer are held to one set of detectors, one rulebook version and one severity policy. Every finding the engine
/// raises blocks approval here exactly as it holds an answer there: High, tagged AUTHORING_INTEGRITY (an engine check on generated data, never a
/// candidate penalty). The factory's own analyser stays in place for what the engine does not cover (fact skeleton, evidence map, platform word band).
/// The rulebook is loaded once per process and cached by the loader, so the check is as pure as the validator contract needs.
/// </summary>
public sealed class AiccWrRulebookCheck(WritingRuleEngine engine)
{
    private static AiccValidationIssue Issue(string severity, string quote, string message)
        => new(severity, "rule_violation", "modelAnswer", quote, AiccWrConstants.Tag(AiccWrConstants.ClassIntegrity, message));

    private static bool TryProfession(AiccWrContent content, out ExamProfession profession)
        => RulebookProfessionParser.TryParse(content.Profession, out profession);

    /// <summary>The engine's findings on the model answer of <paramref name="content"/>. Empty when there is no model answer or the profession is unknown
    /// (the header check already reports an unknown profession).</summary>
    public IReadOnlyList<AiccValidationIssue> Check(AiccWrContent content)
    {
        if (content.ModelAnswer is not { Sentences.Count: > 0 } letter || !TryProfession(content, out var profession)) return [];
        var notes = string.Join('\n', content.Notes.Select(n => n.Text));
        try
        {
            var patientAge = WritingScenarioSourceExceptions.PatientAge(Guid.Empty, notes);
            var findings = WritingRuleEngine.ModelAnswerBlockingFindings(engine.Lint(new WritingLintInput(
                LetterText: AiccWrContentReader.LetterText(letter),
                LetterType: content.LetterType ?? string.Empty,
                PatientAge: patientAge,
                PatientIsMinor: patientAge is < 18,
                CaseNotesMarkers: WritingCaseNotesMarkerExtractor.Derive(notes),
                CaseNotesText: notes,
                TaskText: content.Task.Instruction,
                TodayDate: WritingScenarioSourceExceptions.TodayDate(Guid.Empty, content.Task.TodayDate),
                Profession: profession,
                IsModelAnswer: true,
                DateAnchor: WritingScenarioSourceExceptions.DateAnchor(Guid.Empty, content.Task.TodayDate, notes, content.Task.Instruction),
                PatientAgeContradicted: WritingScenarioSourceExceptions.PatientAgeContradicted(Guid.Empty))));
            // The same trace the website's publish step requires (model_answer_unmapped_sentence): without it a letter is
            // approved here and then refused when the learner task is created.
            var untraced = WritingModelAnswerGroundingValidator.Validate(AiccWrContentReader.LetterText(letter),
                [.. content.Notes.Where(n => !string.IsNullOrWhiteSpace(n.Text)).Select(n => n.Text), content.Task.Instruction ?? string.Empty]).UnmappedSentences;
            return findings.Select(f => Issue(
                f.Severity is RuleSeverity.Info ? AiccSeverities.Low : f.Severity is RuleSeverity.Minor ? AiccSeverities.Medium : AiccSeverities.High,
                f.Quote ?? string.Empty,
                $"Platform Model Answer rulebook ({f.RuleId}): {f.Message}" + (string.IsNullOrWhiteSpace(f.FixSuggestion) ? string.Empty : $" Suggested fix: {f.FixSuggestion}")))
                .Concat(untraced.Select(s => Issue(AiccSeverities.High, s,
                    "The website will refuse to publish this sentence: it cannot be traced to a case note or the task (model_answer_unmapped_sentence). Reword it using the note's own words.")))
                .ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed check is never a silent pass: it is a blocking finding that says the gate could not run.
            return [Issue(AiccSeverities.High, string.Empty, $"The platform Model Answer rulebook check could not run ({ex.GetType().Name}), so this answer has not been checked against it.")];
        }
    }

    /// <summary>The versions the check ran under, for the analysis screen and the report.</summary>
    public AiccWrEngineCheckInfo Info(AiccWrContent content, int findings)
    {
        if (content.ModelAnswer is not { Sentences.Count: > 0 })
            return new AiccWrEngineCheckInfo(false, WritingRuleEngine.ValidatorVersion, null, null, 0, "There is no model answer yet, so the platform rulebook check has nothing to read.");
        if (!TryProfession(content, out var profession))
            return new AiccWrEngineCheckInfo(false, WritingRuleEngine.ValidatorVersion, null, null, 0, "The profession is not one the platform rulebooks know, so the platform rulebook check did not run.");
        return new AiccWrEngineCheckInfo(
            true, WritingRuleEngine.ValidatorVersion, engine.RulebookVersion(profession), engine.RulePackFingerprint(profession), findings,
            "The model answer was checked by the same Model Answer rulebook gate the platform's stored answers use.");
    }

    /// <summary>The analyser's issues plus the engine's, most severe first (stable within a severity).</summary>
    public static IReadOnlyList<AiccValidationIssue> Merge(IReadOnlyList<AiccValidationIssue> analyser, IReadOnlyList<AiccValidationIssue> rulebook)
        => rulebook.Count == 0
            ? analyser
            : analyser.Concat(rulebook).Select((issue, index) => (issue, index))
                .OrderBy(x => AiccAdjudicator.Rank(x.issue.Severity) * -1).ThenBy(x => x.index).Select(x => x.issue).ToList();
}
