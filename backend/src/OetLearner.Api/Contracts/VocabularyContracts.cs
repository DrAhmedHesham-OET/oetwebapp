namespace OetLearner.Api.Contracts;

// ══════════════════════════════════════════════════════════════════════════════
//  Vocabulary module — typed response and request DTOs
//  (retire the old anonymous-object responses in VocabularyService)
// ══════════════════════════════════════════════════════════════════════════════

public sealed record VocabularyTermResponse(
    string Id,
    string Term,
    string? Definition,
    string ExampleSentence,
    string? ContextNotes,
    string ExamTypeCode,
    string? ProfessionId,
    string Category,
    string? IpaPronunciation,
    string? AmericanSpelling,
    string? AudioUrl,
    string? AudioSlowUrl,
    string? AudioSentenceUrl,
    string? AudioMediaAssetId,
    string? ImageUrl,
    string[] Synonyms,
    string[] Collocations,
    string[] RelatedTerms,
    string? SourceProvenance,
    string Status,
    /// <summary>
    /// Recalls Content Pack v1: year/source dimension. Multi-tag — a term may
    /// appear in several historical recall PDFs (e.g. ["old","2026"]).
    /// Empty array means the term is not part of any curated recall set yet.
    /// </summary>
    string[] RecallSetCodes,
    /// <summary>
    /// How many times this term appeared across CSV imports.
    /// Higher count = higher exam importance.
    /// </summary>
    int ExamFrequencyCount,
    /// <summary>
    /// True when this term is part of the curated free-preview Recall
    /// Vocabulary Bank (admin-selected). Independent of the requesting user.
    /// </summary>
    bool IsFreePreview = false,
    /// <summary>
    /// True when the requesting learner may NOT access this term's content
    /// (free tier + not a preview word). When locked, content fields
    /// (definition, example, audio, etc.) are redacted server-side and the UI
    /// must blur the card and prompt the learner to subscribe.
    /// </summary>
    bool IsLocked = false,
    /// <summary>
    /// Per-recall-set occurrence breakdown behind <see cref="ExamFrequencyCount"/>:
    /// set code → times the term appears in that set, e.g. {"old":2,"2026":3}.
    /// The sum equals ExamFrequencyCount. Null when redacted or not yet rebuilt.
    /// Powers the ×N badge breakdown tooltip.
    /// </summary>
    IReadOnlyDictionary<string, int>? RecallSetOccurrences = null,
    /// <summary>
    /// When this term's content or ×N frequency was last touched. Lets the UI
    /// identify recently-repeated words without treating them as brand new.
    /// </summary>
    DateTimeOffset UpdatedAt = default,
    /// <summary>Extra word lists this same record appears in: "compound-words", "hyphenated-words".</summary>
    string[]? WordLists = null
);

/// <summary>
/// Counts beside the Recall filters, worked out from the same words as the list in the same request: each group is
/// counted with every OTHER selected filter applied. One word is counted once.
/// </summary>
public sealed record RecallFacetsResponse(
    /// <summary>False when the admin has hidden the numbers.</summary>
    bool ShowCounts,
    /// <summary>The "All" recall-set chip: the selected category or word list, in any set.</summary>
    int AllSets,
    /// <summary>The "Free Preview Recalls" chip under the selected category or word list.</summary>
    int FreePreview,
    /// <summary>Per recall-set code under the selected category or word list.</summary>
    IReadOnlyDictionary<string, int> Sets,
    /// <summary>The "All categories" chip: the selected recall set or free preview, any category.</summary>
    int AllCategories,
    /// <summary>Every category the learner can see (stable order), counted under the selected set.</summary>
    IReadOnlyList<VocabularyCategoryItem> Categories,
    /// <summary>The extra word lists, counted under the selected set.</summary>
    IReadOnlyList<VocabularyCategoryItem> WordLists
);

/// <summary>One row in the canonical recall-set registry response.</summary>
public sealed record RecallSetSummaryResponse(
    string Code,
    string DisplayName,
    string ShortLabel,
    string Description,
    int SortOrder,
    int TermCount
);

public sealed record RecallSetsListResponse(
    string ExamTypeCode,
    string? ProfessionId,
    IReadOnlyList<RecallSetSummaryResponse> Sets,
    /// <summary>
    /// Count of active terms flagged <c>IsFreePreview</c> for this exam/profession.
    /// Powers the "Free Preview Recalls" filter chip badge. Independent of the
    /// requesting learner's subscription.
    /// </summary>
    int FreePreviewCount = 0
);

public sealed record VocabularyTermSummary(
    string Id,
    string Term,
    string Definition,
    string Category,
    string? IpaPronunciation,
    string? AmericanSpelling,
    string? AudioUrl,
    string? ExampleSentence
);

public sealed record VocabularyTermsPageResponse(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<VocabularyTermResponse> Terms,
    IReadOnlyList<VocabularyTermResponse> Items,     // alias for legacy callers
    RecallFacetsResponse? Facets = null              // only when the caller asks (includeFacets)
);

public sealed record MyVocabularyItem(
    Guid Id,
    string TermId,
    string Term,
    string Definition,
    string Mastery,
    double EaseFactor,
    int IntervalDays,
    int ReviewCount,
    int CorrectCount,
    DateOnly? NextReviewDate,
    string? DueAt,
    DateTimeOffset? LastReviewedAt,
    DateTimeOffset AddedAt,
    string? SourceRef
);

public sealed record MyVocabularyPageResponse(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<MyVocabularyItem> Items
);

public sealed record MyVocabularyAddResponse(
    bool Added,
    MyVocabularyItem Item
);

public sealed record VocabularyFlashcardDto(
    Guid Id,
    string TermId,
    string Term,
    string Definition,
    string? ExampleSentence,
    string? ContextNotes,
    string? IpaPronunciation,
    string? AudioUrl,
    string[] Synonyms,
    string Mastery,
    int ExamFrequencyCount,
    /// <summary>
    /// Per-recall-set occurrence breakdown behind <see cref="ExamFrequencyCount"/>
    /// (set code → count). Sum equals ExamFrequencyCount. Null until rebuilt.
    /// </summary>
    IReadOnlyDictionary<string, int>? RecallSetOccurrences = null,
    /// <summary>When this term's content or ×N frequency last changed.</summary>
    DateTimeOffset UpdatedAt = default
);

public sealed record FlashcardReviewResponse(
    Guid Id,
    string Mastery,
    DateOnly NextReviewDate,
    int IntervalDays,
    double EaseFactor,
    int ReviewCount
);

public sealed record VocabularyQuizQuestionDto(
    string TermId,
    string Term,
    string Format,
    string Prompt,
    IReadOnlyList<string> Options,
    int CorrectIndex,
    string CorrectAnswer,
    string? ExampleSentence,
    string? AudioUrl
);

public sealed record VocabularyQuizResponse(
    string Format,
    IReadOnlyList<VocabularyQuizQuestionDto> Questions
);

public sealed record VocabularyQuizSubmissionResponse(
    Guid Id,
    string Format,
    int TermsQuizzed,
    int CorrectCount,
    double Score,
    int DurationSeconds,
    int XpAwarded,
    DateTimeOffset CompletedAt,
    IReadOnlyList<string> NewlyMasteredTermIds
);

public sealed record VocabularyQuizHistoryItem(
    Guid Id,
    string Format,
    int TermsQuizzed,
    int CorrectCount,
    double Score,
    int DurationSeconds,
    DateTimeOffset CompletedAt
);

public sealed record VocabularyQuizHistoryResponse(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<VocabularyQuizHistoryItem> Items
);

public sealed record VocabularyStatsResponse(
    int TotalInList,
    int Mastered,
    int Reviewing,
    int Learning,
    int New,
    int DueToday,
    int DueThisWeek,
    int StreakDays,
    int TotalTermsInCatalog
);

public sealed record VocabularyCategoryItem(
    string Category,
    int TermCount
);

public sealed record VocabularyCategoriesResponse(
    string ExamTypeCode,
    string? ProfessionId,
    IReadOnlyList<VocabularyCategoryItem> Categories
);

public sealed record VocabularyDailySetResponse(
    DateOnly Date,
    int NewCount,
    int DueCount,
    IReadOnlyList<VocabularyFlashcardDto> Cards
);

public sealed record VocabularyLookupResult(
    bool Found,
    VocabularyTermResponse? Term,
    IReadOnlyList<VocabularyTermSummary> Suggestions
);

// ── Request DTOs ──────────────────────────────────────────────────────────

public sealed record AddToMyVocabularyRequest(string? SourceRef, string? Context);

public sealed record FlashcardReviewRequestV2(int Quality);

public sealed record VocabQuizSubmissionV2(
    string? Format,
    IReadOnlyList<VocabQuizAnswerV2> Answers,
    int? DurationSeconds
);

public sealed record VocabQuizAnswerV2(
    string TermId,
    bool Correct,
    string? UserAnswer
);

public sealed record VocabularyGlossRequest(
    string Word,
    string? Context,
    string? LetterType,
    string? Profession
);

public sealed record VocabularyGlossResponse(
    string Term,
    string? IpaPronunciation,
    string ShortDefinition,
    string ExampleSentence,
    string? ContextNotes,
    IReadOnlyList<string> Synonyms,
    string Register,
    IReadOnlyList<string> AppliedRuleIds,
    string RulebookVersion,
    bool MatchedExistingTerm,
    string? ExistingTermId
);

// ── Admin DTOs ────────────────────────────────────────────────────────────

public sealed record AdminVocabularyItemCreateRequestV2(
    string Term,
    string Definition,
    string ExampleSentence,
    string? ContextNotes,
    string ExamTypeCode,
    string? ProfessionId,
    string Category,
    string? IpaPronunciation,
    string? AmericanSpelling,
    string? AudioUrl,
    string? AudioSlowUrl,
    string? AudioSentenceUrl,
    string? AudioMediaAssetId,
    string? ImageUrl,
    IReadOnlyList<string>? Synonyms,
    IReadOnlyList<string>? Collocations,
    IReadOnlyList<string>? RelatedTerms,
    IReadOnlyList<string>? RecallSetCodes,
    IReadOnlyList<string>? CommonMistakes,
    IReadOnlyList<string>? SimilarSounding,
    string? SourceProvenance,
    string? Status,
    bool? IsFreePreview = null,
    bool? IsCompoundWord = null
);

public sealed record AdminVocabularyItemUpdateRequestV2(
    string? Term,
    string? Definition,
    string? ExampleSentence,
    string? ContextNotes,
    string? ExamTypeCode,
    string? ProfessionId,
    string? Category,
    string? IpaPronunciation,
    string? AmericanSpelling,
    string? AudioUrl,
    string? AudioSlowUrl,
    string? AudioSentenceUrl,
    string? AudioMediaAssetId,
    string? ImageUrl,
    IReadOnlyList<string>? Synonyms,
    IReadOnlyList<string>? Collocations,
    IReadOnlyList<string>? RelatedTerms,
    IReadOnlyList<string>? RecallSetCodes,
    IReadOnlyList<string>? CommonMistakes,
    IReadOnlyList<string>? SimilarSounding,
    string? SourceProvenance,
    string? Status,
    bool? IsFreePreview = null,
    bool? IsCompoundWord = null
);

public sealed record AdminVocabularyImportPreviewRow(
    int LineNumber,
    bool Valid,
    string? Term,
    string? Definition,
    string? Category,
    string? ProfessionId,
    string? AmericanSpelling,
    string? ExampleSentence,
    string? Error
);

public sealed record AdminVocabularyImportPreviewResponse(
    string ImportBatchId,
    int TotalRows,
    int ValidRows,
    int InvalidRows,
    int DuplicateRows,
    // Existing-in-bank words NOT yet in the chosen recall set — they WILL be
    // added to it on commit (the productive outcome for a recalls re-import).
    int ExistingToTagRows,
    // Existing-in-bank words already carrying the chosen recall set — genuinely
    // redundant; commit leaves them unchanged.
    int AlreadyInSetRows,
    IReadOnlyList<AdminVocabularyImportPreviewRow> Rows,
    IReadOnlyList<string> Warnings
);

public sealed record AdminVocabularyImportResponse(
    string ImportBatchId,
    int Imported,
    int Skipped,
    int Duplicates,
    int FailedRows,
    IReadOnlyList<string> Errors
);

public sealed record AdminVocabularyImportRollbackRequest(
    bool DeleteDraftRows = false
);

public sealed record AdminVocabularyImportRollbackResponse(
    string ImportBatchId,
    int TotalMatched,
    int Deleted,
    int Archived,
    int Blocked,
    IReadOnlyList<string> Errors
);

public sealed record AdminVocabularyBulkDeleteRequest(
    IReadOnlyList<string> ItemIds
);

public sealed record AdminVocabularyBulkIdsRequest(
    IReadOnlyList<string> ItemIds
);

/// <summary>Bulk set/clear the free-preview flag on the given vocabulary items.</summary>
public sealed record AdminVocabularyBulkPreviewRequest(
    IReadOnlyList<string> ItemIds,
    bool IsFreePreview
);

/// <summary>Bulk add or remove the given words from the "Compound Words" list.</summary>
public sealed record AdminVocabularyBulkCompoundRequest(
    IReadOnlyList<string> ItemIds,
    bool IsCompoundWord
);

public sealed record AdminVocabularyBulkCompoundResponse(
    int TotalRequested,
    int Updated,
    int Failed,
    IReadOnlyList<string> Errors
);

public sealed record AdminVocabularyBulkPreviewResponse(
    int TotalRequested,
    int Updated,
    int Failed,
    int FreePreviewTotal,
    IReadOnlyList<string> Errors
);

public sealed record AdminVocabularyBulkDeleteResponse(
    int TotalRequested,
    int Deleted,
    int Archived,
    int Failed,
    IReadOnlyList<string> Errors
);

/// <summary>
/// Enqueue ElevenLabs audio synthesis for a set of vocabulary items.
/// When <see cref="ForceRegenerate"/> is false, items that already have Ready audio are
/// skipped (only absent/broken audio is generated). When true, every found item is
/// re-synthesised, overwriting existing audio. Set <see cref="DryRun"/> to report the
/// counts without enqueuing anything (cost preview).
/// </summary>
public sealed record AdminVocabularyAudioGenerateRequest(
    IReadOnlyList<string> ItemIds,
    bool ForceRegenerate = false,
    bool DryRun = false
);

public sealed record AdminVocabularyAudioGenerateResponse(
    int TotalRequested,
    int Enqueued,
    int Skipped,
    int NotFound,
    bool DryRun,
    string BatchId
);

public sealed record AdminVocabularyImportReconciliationFieldMismatch(
    string Field,
    string? Expected,
    string? Actual
);

public sealed record AdminVocabularyImportReconciliationRow(
    int? LineNumber,
    string Key,
    string Status,
    IReadOnlyList<AdminVocabularyImportReconciliationFieldMismatch> Mismatches,
    string? Error
);

public sealed record AdminVocabularyImportReconciliationResponse(
    string ImportBatchId,
    int ManifestRows,
    int StoredRows,
    int MatchedRows,
    int MissingRows,
    int ExtraRows,
    int MismatchedRows,
    int InvalidManifestRows,
    bool Clean,
    IReadOnlyList<AdminVocabularyImportReconciliationRow> Rows
);

public sealed record AdminVocabularyAiDraftRequest(
    int Count,
    string ExamTypeCode,
    string? ProfessionId,
    string Category,
    string? Difficulty,
    string? SeedPrompt
);

public sealed record AdminVocabularyDraftTerm(
    string Term,
    string Definition,
    string ExampleSentence,
    string? ContextNotes,
    string Category,
    string Difficulty,
    string? IpaPronunciation,
    IReadOnlyList<string> Synonyms,
    IReadOnlyList<string> Collocations,
    IReadOnlyList<string> RelatedTerms,
    IReadOnlyList<string> AppliedRuleIds
);

public sealed record AdminVocabularyAiDraftResponse(
    string RulebookVersion,
    IReadOnlyList<AdminVocabularyDraftTerm> Drafts,
    string? Warning
);

public sealed record AdminVocabularyAiDraftAcceptRequest(
    string ExamTypeCode,
    string? ProfessionId,
    string SourceProvenance,
    IReadOnlyList<AdminVocabularyDraftTerm> Drafts
);
