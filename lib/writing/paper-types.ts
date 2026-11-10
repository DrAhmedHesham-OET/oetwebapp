/**
 * Paper-Based Writing Assessment — TypeScript mirror of
 * `backend/src/OetLearner.Api/Contracts/WritingPaperContracts.cs`.
 * The C# records are the source of truth; contract notes live in docs/WRITING-PAPER-BASED.md.
 */

/** The single value the learner UI switches on. */
export type WritingPaperState =
  | 'reading'
  | 'writing'
  | 'upload'
  | 'late_upload'
  | 'checking_image'
  | 'reading_handwriting'
  | 'verification_needed'
  | 'check_transcript'
  | 'needs_reupload'
  | 'assessing'
  | 'temporary_delay'
  | 'unable_to_assess'
  | 'abandoned'
  | 'expired';

/** The clock phase (server-derived). */
export type WritingPaperPhase = 'reading' | 'writing' | 'upload' | 'late_upload' | 'closed';

export type WritingPaperPageQuality = 'ok' | 'warn' | 'retake';

export interface WritingPaperAvailability {
  enabled: boolean;
  disabledReason: string | null;
  creditsPerAssessment: number;
  /** Whole Writing letters still fundable; very large when unlimited. */
  remainingAssessments: number;
  unlimited: boolean;
  readingSeconds: number;
  writingSeconds: number;
  uploadSeconds: number;
  maxPages: number;
  maxTotalBytes: number;
  retentionDays: number;
  /**
   * The Free Practice Campaign covers this learner right now, so a start is not blocked for lack of paid credits and no paid
   * balance or credit rule is described. A flag only: never a count; the server still decides at start.
   */
  freePractice?: boolean;
}

export interface WritingPaperPage {
  id: string;
  pageNo: number;
  contentType: string;
  bytes: number;
  width: number | null;
  height: number | null;
  source: 'web' | 'phone';
  quality: WritingPaperPageQuality;
  qualityMessage: string | null;
  uploadedAt: string;
}

export interface WritingPaperAttempt {
  id: string;
  scenarioId: string;
  profession: string;
  state: WritingPaperState;
  phase: WritingPaperPhase;
  serverNow: string;
  readingStartedAt: string;
  writingStartsAt: string;
  writingEndsAt: string | null;
  uploadEndsAt: string | null;
  readingSeconds: number;
  writingSeconds: number;
  uploadSeconds: number;
  readingSecondsRemaining: number;
  writingSecondsRemaining: number;
  uploadSecondsRemaining: number;
  pages: WritingPaperPage[];
  maxPages: number;
  maxTotalBytes: number;
  submissionId: string | null;
  message: string | null;
  nextAction: string | null;
  submittedLate: boolean;
  uploadCompletedAt: string | null;
  transcriptAvailable: boolean;
}

export type WritingPaperCorrectionStatus = 'none' | 'submitted' | 'pending' | 'applied' | 'not_confirmed';

export interface WritingPaperTranscript {
  attemptId: string;
  pages: { pageNo: number; text: string }[];
  text: string;
  source: string;
  verified: boolean;
  /** After the result: the candidate's correction of misread words (owner decision 10 Nov 2026). */
  correctionStatus?: WritingPaperCorrectionStatus;
  correctionsLeft?: number;
  correctionMessage?: string | null;
  /** Printed booklet lines (instructions, page numbers) left out before grading. */
  excludedPrintedLines?: number;
  maxChangePercent?: number;
}

/** One point the candidate is asked to check ("Check your transcript"). Page 0 = anywhere in the letter. */
export interface WritingPaperConfirmationItem {
  page: number;
  text: string;
  note: string;
}

/** State `check_transcript`: the transcript, the candidate's last draft, the points to check and the page photos. */
export interface WritingPaperConfirmation {
  attemptId: string;
  transcript: string;
  draft: string;
  items: WritingPaperConfirmationItem[];
  pages: WritingPaperPage[];
  round: number;
  maxRounds: number;
  maxChangePercent: number;
  message: string;
}

export interface WritingPaperHandoff {
  token: string;
  url: string;
  expiresAt: string;
}

export interface WritingPaperHandoffState {
  attemptId: string;
  phase: WritingPaperPhase;
  uploadSecondsRemaining: number;
  maxPages: number;
  maxTotalBytes: number;
  canUpload: boolean;
  pages: WritingPaperPage[];
  expiresAt: string;
}

export interface WritingPaperTranscriptionErrorInput {
  pageNo?: number;
  span?: string;
  note?: string;
}

// ─── Admin ────────────────────────────────────────────────────────────────────

export interface WritingPaperSettings {
  globalEnabled: boolean;
  uploadSeconds: number;
  lateGraceMinutes: number;
  maxPages: number;
  maxTotalBytes: number;
  ocrTimeoutSeconds: number;
  ocrMaxRetries: number;
  fallbackEnabled: boolean;
  secondReadEnabled: boolean;
  driftThresholdPercent: number;
  retentionDays: number;
  handoffTokenMinutes: number;
  updatedAt: string;
  updatedBy: string | null;
  ocrProvider: string;
  secondReadProvider: string;
  secondReadConfigured: boolean;
}

export type WritingPaperSettingsUpdate = Partial<
  Omit<WritingPaperSettings, 'updatedAt' | 'updatedBy' | 'ocrProvider' | 'secondReadProvider' | 'secondReadConfigured'>
>;

export type WritingPaperRuleScope = 'profession' | 'plan' | 'user';

export interface WritingPaperAccessRule {
  id: string;
  scope: WritingPaperRuleScope;
  key: string;
  enabled: boolean;
  note: string | null;
  updatedAt: string;
  updatedBy: string | null;
}

export interface WritingPaperRuleUpsert {
  scope: WritingPaperRuleScope;
  key: string;
  enabled: boolean;
  note?: string | null;
}

export type WritingPaperWindow = 'today' | '7d' | '30d' | 'all';

export interface WritingPaperStageStat {
  stage: string;
  total: number;
  failed: number;
  failPercent: number;
}

export interface WritingPaperProfessionStat {
  profession: string;
  uploads: number;
  held: number;
  ready: number;
}

export interface WritingPaperOverview {
  window: WritingPaperWindow;
  started: number;
  uploads: number;
  ocrPassed: number;
  retakes: number;
  heldForReview: number;
  assessing: number;
  unable: number;
  lateUploads: number;
  processingP50Seconds: number | null;
  processingP95Seconds: number | null;
  oldestQueueAgeSeconds: number | null;
  ocrCostUsd: number;
  gradingCostUsd: number;
  totalCostUsd: number;
  costPerCompletedLetterUsd: number | null;
  apiCostUsd: number;
  subscriptionCostUsd: number;
  stages: WritingPaperStageStat[];
  professions: WritingPaperProfessionStat[];
  integrity?: WritingPaperIntegrityStats | null;
}

// ─── OCR monitoring (GET /v1/admin/writing/paper/ocr-monitor) ────────────────

export type MonitoringSeverity = 'critical' | 'warning' | 'info' | string;

export interface MonitoringAlert {
  code: string;
  severity: MonitoringSeverity;
  title: string;
  detail: string;
  route: string;
}

export interface OcrMonitorStatus {
  paperEnabled: boolean;
  secondReadEnabled: boolean;
  secondReadConfigured: boolean;
  fallbackEnabled: boolean;
  primaryProvider: string;
  secondReadProvider: string;
}

export interface OcrProviderLine {
  role: string;
  providerId: string;
  model: string | null;
  reads: number;
  successes: number;
  failures: number;
  retries: number;
  avgLatencyMs: number | null;
  p95LatencyMs: number | null;
  costUsd: number;
}

export interface OcrErrorLine {
  role: string;
  providerId: string;
  errorCode: string;
  count: number;
}

export interface OcrSecondReadStats {
  attemptsCompared: number;
  agreed: number;
  disagreed: number;
  agreementPct: number | null;
  readOneAloneWouldHold: number;
  readOneAloneWouldPass: number;
  readOneAlonePassPct: number | null;
  adminCorrected: number;
  secondReadCostUsd: number;
  secondReadCostPerSubmissionUsd: number | null;
  sampled: boolean;
}

export interface OcrMonitor {
  window: string;
  from: string;
  to: string;
  status: OcrMonitorStatus;
  submissions: number;
  reads: number;
  successes: number;
  failures: number;
  successPct: number | null;
  failurePct: number | null;
  gateProcessed: number;
  gatePassed: number;
  gatePassPct: number | null;
  retakes: number;
  held: number;
  unreadable: number;
  retries: number;
  fallbacks: number;
  avgLatencyMs: number | null;
  p95LatencyMs: number | null;
  costUsd: number;
  costPerSubmissionUsd: number | null;
  costPerReadUsd: number | null;
  providers: OcrProviderLine[];
  errors: OcrErrorLine[];
  secondRead: OcrSecondReadStats;
  alerts: MonitoringAlert[];
}

export interface WritingPaperAdminAttemptRow {
  id: string;
  userId: string;
  profession: string;
  scenarioId: string;
  status: string;
  verificationState: string;
  pageCount: number;
  adminHold: boolean;
  submittedLate: boolean;
  statusReason: string | null;
  processAttempts: number;
  lastErrorCode: string | null;
  createdAt: string;
  uploadCompletedAt: string | null;
  processingCompletedAt: string | null;
  submissionId: string | null;
}

export interface WritingPaperAdminAttemptList {
  items: WritingPaperAdminAttemptRow[];
  total: number;
}

export interface WritingPaperAdminPage {
  id: string;
  pageNo: number;
  contentType: string;
  bytes: number;
  source: string;
  quality: string;
  qualityMessage: string | null;
  removed: boolean;
  fileDeleted: boolean;
  ocrState: string;
  ocrPrimaryText: string | null;
  ocrSecondaryText: string | null;
  ocrError: string | null;
  uploadedAt: string;
  /** How the second read ended; null when no record exists (a read from before 2026-11-04, or no second read). */
  secondReadFinishReason?: string | null;
  secondReadComplete?: boolean | null;
}

export interface WritingPaperAdminSpan {
  page: number;
  kind: string;
  text: string;
  reason: string;
}

export interface WritingPaperAdminAttemptDetail {
  attempt: WritingPaperAdminAttemptRow;
  pages: WritingPaperAdminPage[];
  transcriptText: string | null;
  flags: WritingPaperAdminSpan[];
  crossedOut: WritingPaperAdminSpan[];
  ocrCostUsd: number;
  ocrCalls: number;
  ocrVersion: string | null;
  submission: WritingPaperAdminSubmissionSummary | null;
  /** Grade, review (incl. failed attempts), canon detection and Jev advisory calls of the letter. */
  gradingCalls: WritingPaperAdminGradingCall[];
  gradingCostUsd: number;
  /** The handwriting reads, listed call by call. */
  ocrCallRows: WritingPaperAdminGradingCall[];
  /** Reads + every grading-side call: cash plus subscription-equivalent estimates (not a bill). */
  totalCostUsd: number;
  /** Actually charged to the paid API (subscription routes are $0 here). */
  cashCostUsd: number;
  /** API-equivalent value of the calls a subscription served; never cash. */
  subscriptionEquivalentUsd: number;
  /** A person confirmed this transcript. False on an automatic approval, which nobody checked. */
  adminConfirmed?: boolean;
  excluded?: WritingPaperAdminSpan[] | null;
  provenance?: WritingPaperAdminProvenancePage[] | null;
  sourceChecks?: WritingPaperAdminSourceCheck[] | null;
  candidateRounds?: WritingPaperAdminCandidateRound[] | null;
  trace?: WritingPaperAdminTraceRow[] | null;
  findingMap?: WritingPaperAdminFindingMap[] | null;
  pageOrderNote?: string | null;
}

export interface WritingPaperAdminSubmissionSummary {
  id: string;
  status: string;
  gradeEpoch: number;
  autoRetryCount: number;
  failureCode: string | null;
  submittedAt: string;
}

export type WritingPaperCallStage = 'grade' | 'review' | 'canon' | 'advisory' | 'ocr';

export interface WritingPaperAdminGradingCall {
  at: string;
  stage: WritingPaperCallStage;
  /** "exact" = tied through its AI operation; "window" = matched by learner and the letter's processing window. */
  link: 'exact' | 'window';
  featureCode: string;
  provider: string | null;
  model: string | null;
  outcome: string;
  errorCode: string | null;
  /** Model-priced estimate; on a subscription route it is the API-equivalent value, not a charge. */
  costUsd: number;
  /** What was actually charged (0 on a subscription route). */
  cashUsd: number;
  isSubscription: boolean;
  promptTokens: number;
  completionTokens: number;
  latencyMs: number;
  retryCount: number;
  attemptNumber: number | null;
  promptTemplateId: string | null;
}

export interface WritingPaperSelfCheckCase {
  name: string;
  passed: boolean;
  expected: string;
  actual: string;
}

export interface WritingPaperSelfCheck {
  passed: number;
  failed: number;
  cases: WritingPaperSelfCheckCase[];
}

// ─── Booklet-text incident controls (owner brief 10 Nov 2026) ─────────────────

export interface WritingPaperIntegrityStats {
  excludedPrintedSpans: number;
  lettersWithPrintedTextRemoved: number;
  photoChecks: number;
  photoChecksUnavailable: number;
  photoChecksVerified: number;
  candidateChecksRequested: number;
  candidateChecksWaiting: number;
  candidateConfirmed: number;
  selfCorrectionsSubmitted: number;
  selfCorrectionsApplied: number;
  selfCorrectionsNotConfirmed: number;
  feedbackGateBlocks: number;
  heldAlerts: number;
  endToEndP50Minutes: number | null;
  endToEndP95Minutes: number | null;
}

export interface WritingPaperAdminProvenanceLine {
  text: string;
  origin: 'handwritten' | 'printed' | 'uncertain' | string;
  box: number[] | null;
  newParagraph: boolean;
}

export interface WritingPaperAdminProvenancePage {
  pageId: string;
  pageNo: number;
  kind: string | null;
  readable: boolean | null;
  issues: string[];
  printedPageNumber: string | null;
  lines: WritingPaperAdminProvenanceLine[];
}

export interface WritingPaperAdminSourceCheck {
  mode: string;
  verdict: string;
  outcome: string;
  at: string;
  model: string | null;
  notes: string | null;
  asked: string[];
  notHandwritten: string[];
  missing: string[];
  itemResults: string[];
  removedAsPrinted: string[];
}

export interface WritingPaperAdminCandidateRound {
  kind: string;
  at: string;
  changedWords: number;
  changedPercent: number;
  outcome: string;
  message: string | null;
}

export interface WritingPaperAdminTraceRow {
  order: number;
  stage: string;
  invoked: string;
  provider: string | null;
  input: string;
  decision: string;
  detail: string;
  at: string | null;
}

export interface WritingPaperAdminFindingMap {
  criterion: string;
  severity: string;
  wording: string;
  page: number | null;
  origin: string;
  box: number[] | null;
  supported: boolean;
}

export interface WritingPaperBookletAuditRow {
  attemptId: string;
  submissionId: string | null;
  learnerRef: string;
  submittedAt: string | null;
  status: string;
  verificationState: string;
  transcriptLines: string[];
  feedbackLines: string[];
  regraded: boolean;
}

export interface WritingPaperBookletAudit {
  scanned: number;
  affected: number;
  rows: WritingPaperBookletAuditRow[];
}
