/**
 * Paper-Based Writing word-level review (owner directive 13 Nov 2026) — TypeScript mirror of
 * `backend/src/OetLearner.Api/Contracts/WritingPaperWordReviewContracts.cs`.
 * The C# records are the source of truth. Admin only (Super Admin); nothing here is ever shown to a candidate.
 */

/** clear | pending | overdue. */
export type WordReviewSummaryStatus = 'clear' | 'pending' | 'overdue';

/** The Admin Home card: how many letters wait for a word decision and for how long. */
export interface WordReviewSummaryResponse {
  pendingLetters: number;
  pendingWords: number;
  oldestAgeMinutes: number | null;
  status: WordReviewSummaryStatus;
  overdueLetters: number;
  overdueAfterHours: number;
  resolvedLast7Days: number;
  oldestAttemptId: string | null;
}

/** open | resolved | cancelled. */
export type WordReviewTaskStatus = 'open' | 'resolved' | 'cancelled';

export interface WordReviewTaskRow {
  attemptId: string;
  profession: string;
  status: WordReviewTaskStatus;
  createdAt: string;
  ageMinutes: number;
  openWords: number;
  totalWords: number;
  overdue: boolean;
  resolvedAt: string | null;
}

export interface WordReviewTaskListResponse {
  items: WordReviewTaskRow[];
  total: number;
}

export interface WordReviewPageRef {
  pageId: string;
  pageNo: number;
  width: number | null;
  height: number | null;
  contentType: string;
}

/** open | confirmed | entered | struck (crossed out, excluded) | illegible | removed (printed / not the candidate's) | memory | auto. */
export type WordReviewItemStatus = 'open' | 'confirmed' | 'entered' | 'struck' | 'illegible' | 'removed' | 'memory' | 'auto';

/** owner | memory_exact | writer_memory | global_memory | crop_reread, once decided. */
export type WordReviewItemSource = 'owner' | 'memory_exact' | 'writer_memory' | 'global_memory' | 'crop_reread';

/**
 * One word to decide. `box` is [ymin, xmin, ymax, xmax] on a 0-1000 grid of the page photograph (null: show the whole page).
 * The page photograph is served by the existing admin route `/v1/admin/writing/paper/attempts/{attemptId}/pages/{pageId}/content`.
 */
export interface WordReviewItemDto {
  id: string;
  page: number;
  pageId: string | null;
  line: number;
  kind: string;
  kindLabel: string;
  highRisk: boolean;
  isLine: boolean;
  /** The reading that is in the transcript now. */
  reading: string;
  /** The best other reading, which the owner may confirm in one click; null when there is none. */
  suggestion: string | null;
  alternatives: string[];
  contextBefore: string;
  contextAfter: string;
  box: number[] | null;
  wideSteps: number;
  wideBox: number[] | null;
  status: WordReviewItemStatus;
  resolvedText: string | null;
  resolvedBy: string | null;
  resolvedAt: string | null;
  source: WordReviewItemSource | null;
  note: string | null;
  /**
   * An ESTIMATED box of the word inside the line `box` (same grid), or null when the word cannot be placed inside its line.
   * Always drawn as approximate; `box` is the line the word is on.
   */
  wordBox?: number[] | null;
}

/** Another letter settled from a verified entry that has since been retracted. */
export interface WordReviewImpact {
  attemptId: string;
  attemptStatus: string;
  note: string;
}

export interface WordReviewTaskDetail {
  attemptId: string;
  profession: string;
  status: WordReviewTaskStatus;
  /** The attempt's own status (awaiting_word_review, assessing, ...), so the page can say whether grading has resumed. */
  attemptStatus: string;
  createdAt: string;
  resolvedAt: string | null;
  pages: WordReviewPageRef[];
  items: WordReviewItemDto[];
  impacted: WordReviewImpact[];
  message: string;
}

/**
 * The five word decisions, plus a wider crop:
 * confirm (the transcription is right as it stands) | enter (what is actually written) | crossed_out (deliberately struck through: excluded) |
 * illegible | remove (printed or not the candidate's writing) | wider (a wider crop).
 */
export type WordReviewDecision = 'confirm' | 'enter' | 'crossed_out' | 'illegible' | 'remove' | 'wider';

export interface WordReviewDecisionRequest {
  decision: WordReviewDecision;
  text?: string;
  note?: string;
}

export interface WordReviewReopenRequest {
  reason?: string;
}

export type WordReviewMemoryStatus = 'active' | 'disabled';

export interface WordReviewMemoryRow {
  id: string;
  kind: string;
  highRisk: boolean;
  decision: string;
  confirmedText: string;
  context: string;
  reviewedAt: string;
  status: WordReviewMemoryStatus;
  exactHits: number;
  writerHits: number;
  globalAutoHits: number;
  shadowAgreements: number;
  shadowDisagreements: number;
  retentionStatus: string;
}

export interface WordReviewMemoryListResponse {
  items: WordReviewMemoryRow[];
  total: number;
}

export interface WordReviewMemoryDisableRequest {
  reason?: string;
}

export type WordReviewMetricsWindow = '7d' | '30d' | 'all';

/** The programme's own measures: escalation per 100 letters, memory hit rates, false auto-match rate, saved calls, resolution times. */
export interface WordReviewMetricsResponse {
  window: string;
  paperLetters: number;
  lettersEscalated: number;
  escalationsPer100Letters: number | null;
  wordsPutToOwner: number;
  wordsSettledInternally: number;
  wordsSettledByMemory: number;
  memoryExactHits: number;
  memoryWriterHits: number;
  memoryGlobalAutoHits: number;
  shadowMatches: number;
  shadowAgreements: number;
  shadowDisagreements: number;
  falseAutoMatchPercent: number | null;
  libraryEntries: number;
  libraryActive: number;
  medianResolutionMinutes: number | null;
  p95ResolutionMinutes: number | null;
  blindReadCalls: number;
  blindReadCostUsd: number;
  estimatedCallsSaved: number;
  estimatedCostSavedUsd: number;
}
