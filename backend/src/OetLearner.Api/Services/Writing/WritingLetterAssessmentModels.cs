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
/// <param name="Transcribed">The letter text came from a page read (a photo or scan), so the grader is told it reads a transcript of handwriting.</param>
/// <param name="TranscriptConfirmed">The administrator confirmed the transcript against the pages.</param>
/// <param name="WriterRole">The writer's role, when the letter is assessed against a linked platform task that records one.</param>
/// <param name="AllowedProviders">Command Centre only (funding gate A-01): the providers of the saved grading order that passed the gate. The grader runs on these only and never falls
/// over to another one. Null = no limit, which is what every candidate run uses.</param>
/// <param name="SkipSecondaryReview">The reviewer would run but its order is not funded, so this run stops at the primary grade; <paramref name="SecondaryReviewSkipNote"/> says why.</param>
public sealed record WritingLetterAssessmentRequest(
    string Profession,
    string LetterType,
    string TaskText,
    string CaseNotes,
    string LetterText,
    string? TodayDate = null,
    bool Transcribed = false,
    bool TranscriptConfirmed = false,
    string? WriterRole = null,
    IReadOnlyList<string>? AllowedProviders = null,
    bool SkipSecondaryReview = false,
    string? SecondaryReviewSkipNote = null);

/// <summary>What kind of point a finding is. Only <c>error</c> is a fault of the candidate's letter.</summary>
public static class WritingFindingClassifications
{
    public const string Error = "error";
    public const string HouseStyle = "house_style";
    public const string AcceptableAlternative = "acceptable_alternative";
    public const string VerifyTranscription = "verify_transcription";

    public static string Normalise(string? value) => (value ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_') switch
    {
        HouseStyle or "house" or "style" => HouseStyle,
        AcceptableAlternative or "acceptable" or "alternative" => AcceptableAlternative,
        VerifyTranscription or "transcription" or "verify" => VerifyTranscription,
        _ => Error,
    };

    /// <summary>What kind of non-error a valid-wording verdict is, from the guard's own definition of it (WritingValidWordingGuard.Describe):
    /// a house preference is house style, anything else an acceptable alternative. Its owner rule is the info's RuleId.</summary>
    public static string For(WritingValidWordingKindInfo guard) => guard.HouseStyle ? HouseStyle : AcceptableAlternative;
}

/// <summary>The body of a letter as the admin letter test counts it: the text between the reference block and the sign-off. A "DOB: ..." line
/// directly under the Re: line is part of the reference block (owner rule WA-07: the three Re:/DOB layouts are equally correct), so it is not body text.</summary>
public static class WritingLetterBody
{
    private static readonly System.Text.RegularExpressions.Regex DobLine = new(
        @"^\s*(?:D\.?\s?O\.?\s?B\.?|Date\s+of\s+birth)\s*[:\-]",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    public static bool IsDobLine(string? line)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(line) && DobLine.IsMatch(line);
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return false;
        }
    }

    public static string Extract(string? letter)
    {
        var lines = WritingModelAnswerWordCounter.ExtractBody(letter).Replace("\r\n", "\n").Split('\n').ToList();
        var first = lines.FindIndex(l => l.Trim().Length > 0);
        if (first >= 0 && IsDobLine(lines[first])) lines.RemoveAt(first);
        return string.Join('\n', lines).Trim();
    }
}

/// <summary>The marks a page read leaves in a transcript where the handwriting was not certain: an unread word ([?]) and struck-through text ([crossed out: ...]).</summary>
public static class WritingTranscriptMarks
{
    public const string VerifyNote = "Check the handwriting before treating this as the candidate's error.";

    private static readonly System.Text.RegularExpressions.Regex Mark = new(
        @"\[\?\]|\[crossed out:[^\]\n]*\]",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>Every mark in the text, as character positions.</summary>
    public static IReadOnlyList<(int Start, int Length)> Find(string? text)
    {
        var list = new List<(int Start, int Length)>();
        if (string.IsNullOrEmpty(text)) return list;
        try
        {
            foreach (System.Text.RegularExpressions.Match m in Mark.Matches(text)) list.Add((m.Index, m.Length));
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            // An unusually long text simply reports the marks found so far.
        }

        return list;
    }

    /// <summary>True when a quoted wording holds a mark, or its position in the letter overlaps one.</summary>
    public static bool Touches(IReadOnlyList<(int Start, int Length)> marks, string? quote, int? start, int? end)
    {
        if (!string.IsNullOrEmpty(quote) && Find(quote).Count > 0) return true;
        if (start is not { } s || end is not { } e || e <= s) return false;
        foreach (var (markStart, markLength) in marks)
        {
            if (markStart < e && markStart + markLength > s) return true;
        }

        return false;
    }
}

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
    bool IsGroupedDuplicate,
    // error | house_style | acceptable_alternative | verify_transcription (WritingFindingClassifications). A run stored before these existed reads as "error".
    string Classification = WritingFindingClassifications.Error,
    // The rulebook row (for example OWN-W-021, WA-06) or "criterion:<name>" for a grader finding. Set by the Command Centre, which holds the rulebook.
    string? RuleId = null,
    string? Note = null,
    // The case-note line this finding changes, set by WritingFactMapService.Reconcile on the admin "Assess a candidate letter" path only (5 Dec 2026, W-06).
    string? SourceReference = null);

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
    string Method,
    string? HouseStyleVersion = null,
    string? RuleProvenanceVersion = null,
    // The rulebook rule ids the grading prompt carried (the grounded prompt's metadata), kept so the report can list them (5 Dec 2026, W-07). Absent on older runs.
    IReadOnlyList<string>? RuleIds = null,
    // The provider that served the grade (the gateway's resolved provider), so the ledger row and the report name the real route; absent on older runs.
    string? GradingProvider = null);

/// <summary>The primary grade and its findings as they stood before the secondary reviewer, kept so a stored run shows what the review changed.</summary>
public sealed record WritingLetterAssessmentPrimary(
    IReadOnlyList<int> Scores,
    int RawTotal,
    int EstimatedScaledScore,
    IReadOnlyList<WritingLetterAssessmentFinding> Findings);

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
    IReadOnlyList<string> Notes,
    WritingLetterAssessmentPrimary? Primary = null,
    // The provider cost of this run's AI usage rows, when they could be tied to the run (see AssessLetterAsync); null when they could not.
    decimal? ActualCostUsd = null,
    int UsageRowsCounted = 0,
    bool Transcribed = false);
