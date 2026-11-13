namespace OetLearner.Api.Contracts;

// Paper-Based Writing: the owner's word-level review (owner directive 13 Nov 2026, docs/WRITING-PAPER-WORD-REVIEW-2026-11-13.md).
// Admin only (Super Admin). Nothing here is ever sent to a candidate. TypeScript mirror: lib/writing/word-review-types.ts.

/// <summary>The Admin Home card: how many letters wait for a word decision and for how long.</summary>
/// <param name="Status">clear | pending | overdue.</param>
public sealed record WordReviewSummaryResponse(
    int PendingLetters,
    int PendingWords,
    int? OldestAgeMinutes,
    string Status,
    int OverdueLetters,
    int OverdueAfterHours,
    int ResolvedLast7Days,
    Guid? OldestAttemptId);

/// <param name="Status">open | resolved | cancelled.</param>
public sealed record WordReviewTaskRow(
    Guid AttemptId,
    string Profession,
    string Status,
    DateTimeOffset CreatedAt,
    int AgeMinutes,
    int OpenWords,
    int TotalWords,
    bool Overdue,
    DateTimeOffset? ResolvedAt);

public sealed record WordReviewTaskListResponse(IReadOnlyList<WordReviewTaskRow> Items, int Total);

public sealed record WordReviewPageRef(Guid PageId, int PageNo, int? Width, int? Height, string ContentType);

/// <summary>
/// One word to decide. <c>Box</c> is [ymin,xmin,ymax,xmax] on a 0-1000 grid of the page photograph (null: show the whole page). The page
/// photograph is served by the existing admin route <c>/v1/admin/writing/paper/attempts/{attemptId}/pages/{pageId}/content</c>; the page
/// crops and enlarges it, so no copy of the photograph is made.
/// </summary>
/// <param name="Reading">The reading that is in the transcript now.</param>
/// <param name="Suggestion">The best other reading, which the owner may confirm in one click; null when there is none.</param>
/// <param name="Status">open | confirmed | entered | struck | illegible | removed | memory | auto.</param>
/// <param name="Source">owner | memory_exact | writer_memory | global_memory | crop_reread, once decided.</param>
/// <param name="WordBox">An ESTIMATED box of the word inside the line box (same 0-1000 grid), or null when the word cannot be placed inside its line: the page then shows the line and says the position is approximate.</param>
public sealed record WordReviewItemDto(
    string Id,
    int Page,
    Guid? PageId,
    int Line,
    string Kind,
    string KindLabel,
    bool HighRisk,
    bool IsLine,
    string Reading,
    string? Suggestion,
    IReadOnlyList<string> Alternatives,
    string ContextBefore,
    string ContextAfter,
    int[]? Box,
    int WideSteps,
    int[]? WideBox,
    string Status,
    string? ResolvedText,
    string? ResolvedBy,
    DateTimeOffset? ResolvedAt,
    string? Source,
    string? Note,
    int[]? WordBox);

/// <param name="Status">open | resolved | cancelled.</param>
/// <param name="AttemptStatus">The attempt's own status (awaiting_word_review, assessing, ...), so the page can say whether grading has resumed.</param>
public sealed record WordReviewTaskDetail(
    Guid AttemptId,
    string Profession,
    string Status,
    string AttemptStatus,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ResolvedAt,
    IReadOnlyList<WordReviewPageRef> Pages,
    IReadOnlyList<WordReviewItemDto> Items,
    IReadOnlyList<WordReviewImpact> Impacted,
    string Message);

/// <summary>Another letter that was settled from a verified entry that has since been retracted: the owner may re-check it with Correct and regrade.</summary>
public sealed record WordReviewImpact(Guid AttemptId, string AttemptStatus, string Note);

/// <param name="Decision">confirm (the transcription is right as it stands) | enter (Text: what is actually written) | crossed_out (deliberately struck through: excluded from the assessed text) | illegible | remove (printed or not the candidate's writing) | wider (show a wider crop). Note is optional on every decision.</param>
public sealed record WordReviewDecisionRequest(string Decision, string? Text, string? Note);

public sealed record WordReviewReopenRequest(string? Reason);

public sealed record WordReviewMemoryRow(
    Guid Id,
    string Kind,
    bool HighRisk,
    string Decision,
    string ConfirmedText,
    string Context,
    DateTimeOffset ReviewedAt,
    string Status,
    int ExactHits,
    int WriterHits,
    int GlobalAutoHits,
    int ShadowAgreements,
    int ShadowDisagreements,
    string RetentionStatus);

public sealed record WordReviewMemoryListResponse(IReadOnlyList<WordReviewMemoryRow> Items, int Total);

public sealed record WordReviewMemoryDisableRequest(string? Reason);

/// <summary>The programme's own measures (owner directive 13 Nov 2026, section 09): escalation per 100 letters, memory hit rates, false auto-match rate, saved calls, resolution times.</summary>
public sealed record WordReviewMetricsResponse(
    string Window,
    int PaperLetters,
    int LettersEscalated,
    double? EscalationsPer100Letters,
    int WordsPutToOwner,
    int WordsSettledInternally,
    int WordsSettledByMemory,
    int MemoryExactHits,
    int MemoryWriterHits,
    int MemoryGlobalAutoHits,
    int ShadowMatches,
    int ShadowAgreements,
    int ShadowDisagreements,
    double? FalseAutoMatchPercent,
    int LibraryEntries,
    int LibraryActive,
    double? MedianResolutionMinutes,
    double? P95ResolutionMinutes,
    int BlindReadCalls,
    decimal BlindReadCostUsd,
    int EstimatedCallsSaved,
    decimal EstimatedCostSavedUsd);
