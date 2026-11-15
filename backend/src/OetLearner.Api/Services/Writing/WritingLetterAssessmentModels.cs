namespace OetLearner.Api.Services.Writing;

/// <summary>
/// An admin's own letter test (AI Command Centre, Writing Factory: "Assess a candidate letter"). The task, the case notes and the letter are
/// typed or pasted by the admin; nothing is read from, or written to, a candidate's record.
/// </summary>
/// <param name="Profession">Any profession the Writing rulebook supports (for example medicine, nursing, pharmacy, physiotherapy).</param>
/// <param name="LetterType">The catalogue letter type code (for example LT-RR).</param>
/// <param name="TaskText">The writing task the candidate was given.</param>
/// <param name="CaseNotes">The case notes, one fact per line. They are the only source of truth for the assessment.</param>
/// <param name="LetterText">The candidate-written letter.</param>
/// <param name="TodayDate">The task's stated "today" date, when it has one.</param>
public sealed record WritingLetterAssessmentRequest(
    string Profession,
    string LetterType,
    string TaskText,
    string CaseNotes,
    string LetterText,
    string? TodayDate = null);

public sealed record WritingLetterAssessmentCriterion(
    string Code,
    string Label,
    int Score,
    int MaxScore,
    string Strength,
    string Limitation,
    string Improvement);

public sealed record WritingLetterAssessmentFinding(
    string Criterion,
    string Severity,
    string Category,
    string? Quote,
    string Message,
    string? Correction,
    string? RuleSource,
    string Origin,
    int? StartOffset,
    int? EndOffset,
    bool IsGroupedDuplicate);

public sealed record WritingLetterAssessmentFact(
    string Classification,
    string FactText,
    string SourceReference,
    string CandidateStatus,
    string? CandidateExcerpt,
    string? Explanation);

public sealed record WritingLetterAssessmentWords(
    int TotalWords,
    int BodyWords,
    int GuideMin,
    int GuideMax,
    bool BodyWithinGuide,
    string Convention);

public sealed record WritingLetterAssessmentVersions(
    string GradingModel,
    string? ReviewProvider,
    string? ReviewModel,
    string? ReviewerVersion,
    string RulebookVersion,
    int RulebookRulesApplied,
    string RulePackVersion,
    string? CanonVersion,
    string Method);

public sealed record WritingLetterAssessmentResult(
    DateTimeOffset AssessedAt,
    string Profession,
    string LetterType,
    IReadOnlyList<WritingLetterAssessmentCriterion> Criteria,
    int RawTotal,
    int RawMax,
    int EstimatedScaledScore,
    string GradeLetter,
    bool MeetsPassAnchor,
    string ReviewStatus,
    string ReviewNote,
    IReadOnlyList<WritingLetterAssessmentFinding> Findings,
    IReadOnlyList<WritingLetterAssessmentFact> Facts,
    IReadOnlyList<string> Priorities,
    IReadOnlyList<string> Strengths,
    WritingLetterAssessmentWords Words,
    WritingLetterAssessmentVersions Versions,
    IReadOnlyList<string> Notes);
