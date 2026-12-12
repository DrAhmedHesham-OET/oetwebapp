import { apiClient, isApiError } from './api';
import { FREE_SAMPLE_FEEDBACK } from './free-sample';
import type { ReadingPaperAnnotationDto, ReadingPaperAnnotationKind } from './reading-authoring-api';
import { createEventBatcher, type EventBatcher } from './telemetry/event-batcher';

export interface ListeningHomePaperDto {
  id: string;
  title: string;
  slug: string;
  difficulty: string;
  estimatedDurationMinutes: number;
  publishedAt: string | null;
  route: string;
  sourceKind: 'content_paper';
  objectiveReady: boolean;
  questionCount: number;
  /**
   * True when the current learner's subscription does not grant access to this
   * paper. Surfaced by the home endpoint so the UI can render a Premium lock
   * badge instead of letting the learner click through to a 402.
   */
  requiresSubscription?: boolean;
  /**
   * Backend B4 work — coarse access tier projected by
   * `IContentEntitlementService` so the home grid can render a tier-aware
   * affordance (Free / Preview / Premium) without re-querying entitlement.
   * `requiresSubscription` remains the authoritative gate; `accessTier` only
   * influences the lock badge visual.
   */
  accessTier?: 'free' | 'preview' | 'premium';
  /** Catalog tags used to place the paper in Atlas / Nova Listening folders. */
  tagsCsv?: string | null;
  partACount?: number;
  partBCount?: number;
  partCCount?: number;
  assetReadiness: {
    audio: boolean;
    questionPaper: boolean;
    answerKey: boolean;
    audioScript: boolean;
  };
  lastAttempt: {
    attemptId: string;
    status: string;
    startedAt: string;
    submittedAt: string | null;
    mode?: ListeningSessionMode;
    route: string;
  } | null;
}

export interface ListeningHomeTaskDto {
  id: string;
  contentId: string;
  title: string;
  difficulty: string;
  estimatedDurationMinutes: number;
  scenarioType?: string | null;
  route: string;
  sourceKind: 'legacy_content_item';
  objectiveReady: boolean;
  questionCount: number;
}

export interface ListeningHomeAttemptDto {
  attemptId: string;
  paperId: string;
  paperTitle: string;
  status: string;
  mode: ListeningSessionMode;
  startedAt: string;
  lastClientSyncAt: string | null;
  answeredCount: number;
  route: string;
}

export interface ListeningHomeResultDto {
  attemptId: string;
  paperId: string;
  paperTitle: string;
  rawScore: number;
  maxRawScore: number;
  scaledScore: number | null;
  grade: string;
  passed: boolean | null;
  scoreConversionTableVersionKey?: string | null;
  scoreConversionErrorCode?: string | null;
  requiresAdminReview?: boolean;
  adminReviewReason?: string | null;
  submittedAt: string | null;
  scoreDisplay: string;
  route: string;
  practiceRoute: string;
  mode: 'exam' | 'home' | 'diagnostic' | 'practice' | (string & {});
  attemptKind: 'full' | 'part';
  partCode: 'A' | 'B' | 'C' | null;
}

export interface ListeningDrillDto {
  drillId: string;
  title: string;
  focusLabel: string;
  description: string;
  errorType: string;
  estimatedMinutes: number;
  highlights: string[];
  launchRoute: string;
  reviewRoute: string;
}

export interface ListeningHomeDto {
  intro: string;
  papers: ListeningHomePaperDto[];
  featuredTasks: ListeningHomeTaskDto[];
  activeAttempts: ListeningHomeAttemptDto[];
  recentResults: ListeningHomeResultDto[];
  /** Owner-selected progress score (best/latest/average/first). */
  progressScoreDisplay?: string | null;
  progressScoreDisplayMode?: 'best' | 'latest' | 'average' | 'first';
  partCollections: Array<{ id: string; title: string; description: string; available: boolean; route: string | null }>;
  transcriptBackedReview: {
    title: string;
    route: string | null;
    availableAfterAttempt: boolean;
    latestAttemptId: string | null;
    latestScoreDisplay: string | null;
  };
  distractorDrills: ListeningDrillDto[];
  drillGroups: ListeningDrillDto[];
  accessPolicyHints: {
    policy: string;
    state: 'deferred' | 'available' | 'partial' | 'restricted';
    rationale: string;
    availableAfterAttempt: boolean;
  };
  mockSets: Array<{ id: string; title: string; route?: string; mode: 'practice' | 'exam'; strictTimer: boolean }>;
  emptyStates: {
    papers: string | null;
    activeAttempts: string | null;
    recentResults: string | null;
  };
}

export interface ListeningSessionQuestionDto {
  id: string;
  number: number;
  partCode: string;
  text: string;
  type: string;
  options: string[];
  /**
   * Positional option keys (A/B/C) parallel to `options`. The player submits the
   * KEY, not the display text, so option prose is grading-neutral. Absent on
   * cached/legacy sessions — consumers fall back to the derived letter.
   */
  optionKeys?: string[];
  points: number;
}

/** Phase 5 tail — speaker descriptor inside an extract metadata row. */
export interface ListeningSpeakerDto {
  id: string;
  role: string;
  gender?: 'm' | 'f' | 'nb' | null;
  accent?: string | null;
}

/**
 * Per-sub-section part code emitted by the backend session DTO. The exam
 * player treats every Part B extract as a distinct navigable sub-section, so
 * this is the full ordered set A1, A2, B1..B6, C1, C2 (not the legacy rolled-up
 * "B"). The bare "B" alias is retained for forward-compat with any not-yet-split
 * paper the backend still floors to "B1".
 */
export type ListeningExtractPartCode =
  | 'A1' | 'A2'
  | 'B' | 'B1' | 'B2' | 'B3' | 'B4' | 'B5' | 'B6'
  | 'C1' | 'C2';

/** Phase 5 tail — paper-level extract metadata. One row per extract. */
export interface ListeningExtractMetadataDto {
  partCode: ListeningExtractPartCode;
  displayOrder: number;
  kind: 'consultation' | 'workplace' | 'presentation';
  title: string;
  accentCode: string | null;
  speakers: ListeningSpeakerDto[];
  audioStartMs: number | null;
  audioEndMs: number | null;
  /**
   * Per-sub-section audio URL resolved by the backend (uploaded-asset-first via
   * `/v1/media/{id}/content`, then a TTS `/v1/listening/audio/{sha}.wav`
   * fallback; null when neither exists). NOTE: the exam player now loads its
   * playback source from `paper.audioUrlByPart[section]`; this per-extract field
   * is retained for tooling/diagnostics and is not the player's audio source.
   */
  audioUrl?: string | null;
  /** Per-sub-section countdown (seconds). Null → the player applies a default. */
  timeLimitSeconds?: number | null;
  /**
   * Part A note-completion body (markdown-ish grammar defined in
   * `lib/listening-part-a-notes.ts`). Null / absent for Part B/C extracts or
   * when the body has not yet been authored. The player renders this via
   * `parseNotesDocument` when present.
   */
  notesBody?: string | null;
  /**
   * Part A authoring method: 'wysiwyg' (default/null — render `notesBody`) or
   * 'pdf_overlay' (render the question-paper PDF with inputs positioned per
   * `partAOverlayBlanksJson`).
   */
  authoringMethod?: string | null;
  /**
   * Part A 'pdf_overlay' only — JSON array of normalized blank placements
   * `[{page,xPct,yPct,wPct,hPct,gapOrdinal}]` over the question-paper PDF.
   */
  partAOverlayBlanksJson?: string | null;
  /**
   * Part B/C printed scenario/intro line ("You hear a nurse briefing…"), rendered
   * once per extract above the question cards so the question-paper PDF can be
   * dropped once the questions are authored inline. Null/absent when unauthored.
   */
  contextIntro?: string | null;
}

export interface ListeningSessionDto {
  /** Server timestamp used only to correct learner-facing clock display. */
  serverNow?: string;
  paper: {
    id: string;
    sourceKind: string;
    title: string;
    slug: string;
    difficulty: string;
    estimatedDurationMinutes: number;
    scenarioType: string;
    audioUrl: string | null;
    questionPaperUrl: string | null;
    /** Per-part learner-facing QuestionPaper PDF URLs, keyed by uppercased
     * part/section code (A | B | C and overrides A1/A2 | B1..B6 | C1/C2). The
     * player resolves the current section to a URL (exact code → parent part
     * fallback). Empty object when no per-part QuestionPaper assets exist. */
    questionPaperUrlByPart?: Record<string, string>;
    /** Per-section audio URLs keyed by the five learner sections (A1 | A2 | B |
     * C1 | C2). Part B plays one shared file across its sub-parts; every other
     * section plays its own. The player loads `audioUrlByPart[currentSection]`,
     * falling back to the combined `audioUrl`. Empty when a paper relies on the
     * legacy combined audio. */
    audioUrlByPart?: Record<string, string>;
    /** Full audio script PDF (AudioScript role) — marker reference + post-submit
     * learner review. Null/absent when no AudioScript asset is attached. The
     * media endpoint gates it to entitled + profession-visible learners. */
    audioScriptUrl?: string | null;
    audioAvailable: boolean;
    audioUnavailableReason: string | null;
    assetReadiness: {
      audio: boolean;
      questionPaper: boolean;
      answerKey: boolean;
      audioScript: boolean;
    };
    transcriptPolicy: string;
    /** Phase 5 tail — paper-level extract metadata. One row per extract:
     * A1, A2, B (one per workplace clip), C1, C2. Empty list when not
     * yet authored. */
    extracts?: ListeningExtractMetadataDto[];
    /** True for the paper tagged `free-sample` (Free Listening Mock). The
     * server skips the tech-readiness + audio-check gates for it, so the
     * client starts the real exam directly with no readiness check. */
    isFreeSample?: boolean;
  };
  /** Same flag as `paper.isFreeSample`; either location is honoured. */
  isFreeSample?: boolean;
  attempt: ListeningAttemptDto | null;
  questions: ListeningSessionQuestionDto[];
  modePolicy: {
    mode: 'practice' | 'exam' | 'home';
    canPause: boolean;
    canScrub: boolean;
    onePlayOnly: boolean;
    autosave: boolean;
    transcriptPolicy: string;
    /** Owner-configured whole-attempt warning thresholds, in seconds. */
    countdownWarningsSeconds?: number[];
    /** Owner-configured accessibility hint for additional live status text. */
    screenReaderOptimised?: boolean;
    /** Phase 9 tail — UI hint. Server is the source of truth for integrity
     * invariants (onePlayOnly / canScrub / canPause). */
    presentationStyle?: 'practice' | 'exam_standard' | 'kiosk_fullscreen';
    /** Legacy compatibility field; current modes never enforce fullscreen. */
    integrityLockRequired?: boolean;
    /** Non-blocking device/focus/fullscreen guidance telemetry is enabled. */
    technicalGuidanceTelemetryEnabled?: boolean;
    /** Owner policy hint: a printable answer booklet is offered for this attempt. Always false today. */
    printableBooklet?: boolean;
    /** R07/R06 policy hint: learning/diagnostic modes may navigate across sections. */
    freeNavigation?: boolean;
    /** R06.11 policy hint: show exact unanswered numbers before lock/submit. */
    unansweredWarningRequired?: boolean;
  };
  scoring: {
    maxRawScore: number;
    passRawScore: number | null;
    passScaledScore: number | null;
  };
  preflight?: {
    candidate: {
      displayName: string;
      professionId: string | null;
      professionLabel: string | null;
    };
    selectedTest: {
      id: string;
      title: string;
      mode: ListeningSessionMode;
    };
    eligibility: {
      checkedAtServer: boolean;
      eligible: boolean;
      reason: string | null;
    };
  };
  readiness: {
    objectiveReady: boolean;
    questionCount: number;
    audioAvailable: boolean;
    missingReason: string | null;
  };
}

export interface ListeningAttemptDto {
  attemptId: string;
  paperId: string;
  state: string;
  mode: ListeningSessionMode;
  startedAt: string;
  submittedAt: string | null;
  completedAt: string | null;
  elapsedSeconds: number;
  lastClientSyncAt: string | null;
  /** True when a scored media failure placed this attempt on an admin-review hold. */
  requiresAdminReview?: boolean;
  adminReviewReason?: string | null;
  adminReviewFlaggedAt?: string | null;
  answers: Record<string, string | null>;
  /**
   * Server-authoritative deadline for this attempt (ISO-8601). Drives the
   * policy-defined whole-attempt countdown in the player chrome and the
   * exam/home auto-submit on expiry. Optional for back-compat with legacy
   * sessions that have not yet been re-projected.
   */
  expiresAt?: string | null;
  /** Server timestamp used only to correct learner-facing clock display. */
  serverNow?: string;
  /** Server-authoritative one-way cursor for the canonical exam surface. */
  sectionCursor?: number;
  /** Last persisted scored-audio lifecycle state for refresh/reconnect. */
  audioPlaybackState?: 'not_started' | 'active' | 'ended';
  audioResumeAtMs?: number | null;
  audioPlaybackSection?: string | null;
  audioQuestionIndex?: number | null;
  feedbackMessage?: string | null;
}

/**
 * Listening Part A miss classification surfaced on the review page. Matches
 * the backend `ListeningMissReason` enum populated by the grader when an
 * answer fails to match canonical + accepted variants. Null for MCQ items
 * and for legacy attempts graded before the column existed.
 */
export type ListeningMissReason =
  | 'Match'
  | 'Empty'
  | 'SpellingError'
  | 'WrongNumber'
  | 'ExtraInfo'
  | 'WrongSection'
  | 'Paraphrase'
  | 'Other';

export interface ListeningReviewItemDto {
  questionId: string;
  number: number;
  partCode: string;
  prompt: string;
  type: string;
  learnerAnswer: string;
  correctAnswer: string;
  isCorrect: boolean;
  /** Corrupt multiple-selection MCQ; excluded from ordinary wrong-answer counts. */
  isInvalid?: boolean;
  pointsEarned: number;
  maxPoints: number;
  /** Author-approved rationale; null means no approved explanation exists. */
  explanation: string | null;
  errorType: string | null;
  /**
   * Structured miss classification from the relational grader. Drives the
   * "Missed because…" chip on the review page. Coexists with the legacy
   * free-form `errorType` (which is computed from the JSON-pathway DTOs).
   */
  missReason?: ListeningMissReason | null;
  options: string[];
  transcript: {
    allowed: boolean;
    excerpt: string | null;
    distractorExplanation: string | null;
  } | null;
  distractorExplanation: string | null;
  optionAnalysis?: Array<{
    optionLabel: string;
    optionText: string;
    isCorrect: boolean;
    distractorCategory: string | null;
    whyMarkdown: string | null;
  }> | null;
  speakerAttitude?: string | null;
  transcriptEvidenceStartMs?: number | null;
  transcriptEvidenceEndMs?: number | null;
  /** MCQ: key (A/B/C) of the correct option. Marking compares keys; the text is only the readable supplement. */
  correctOptionKey?: string | null;
  /** MCQ: key (A/B/C) of the option the learner chose; null when unanswered or not an option. */
  learnerOptionKey?: string | null;
  /** Short answer: every alternative the paper's printed key also accepts (the canonical answer excluded). */
  acceptedAlternatives?: string[] | null;
  /** Audio / script section this item belongs to: A1 | A2 | B | C1 | C2. */
  sectionCode?: string | null;
}

/** One printable line of a script: spoken text, a pause/sound cue, or a heading. */
export interface ListeningScriptLineDto {
  kind: 'turn' | 'cue' | 'heading' | string;
  speaker: string | null;
  text: string;
}

export interface ListeningScriptSectionDto {
  /** A1 | A2 | A | B | C1 | C2 | C */
  code: string;
  /** Parent part: A | B | C */
  part: 'A' | 'B' | 'C' | string;
  title: string;
  lines: ListeningScriptLineDto[];
}

/**
 * What the learner may read after submitting: verified plain-text sections of the paper's own script, or (full
 * exam only) the original script PDF. Never needs time-coded segments.
 */
export interface ListeningScriptAccessDto {
  state: 'available' | 'partial' | 'unavailable' | string;
  source: 'text' | 'pdf' | 'none' | string;
  sections: ListeningScriptSectionDto[];
  pdfUrl: string | null;
  missingParts: string[];
  message: string | null;
}

export interface ListeningReviewDto {
  evaluationId: string | null;
  attemptId: string;
  paper: ListeningSessionDto['paper'];
  rawScore: number;
  maxRawScore: number;
  scaledScore: number | null;
  grade: string;
  passed: boolean | null;
  scoreConversionTableVersionKey?: string | null;
  scoreConversionErrorCode?: string | null;
  scoreDisplay: string;
  correctCount: number;
  incorrectCount: number;
  unansweredCount: number;
  invalidCount?: number;
  requiresAdminReview?: boolean;
  adminReviewReason?: string | null;
  itemReview: ListeningReviewItemDto[];
  errorClusters: Array<{ errorType: string; label: string; count: number; affectedQuestionIds: string[] }>;
  recommendedNextDrill?: ListeningDrillDto | null;
  transcriptAccess: {
    policy: string;
    state: 'restricted' | 'partial' | 'available';
    allowedQuestionIds: string[];
    reason: string;
  };
  transcriptSegments: Array<{
    startMs: number;
    endMs: number;
    partCode: string | null;
    speakerId: string | null;
    text: string;
  }>;
  strengths: string[];
  issues: string[];
  generatedAt: string | null;
  timeUsed?: {
    totalMilliseconds: number | null;
    sections: Array<{
      sectionCode: string;
      elapsedMilliseconds: number | null;
    }>;
  } | null;
  /** The script of what was submitted (spec LIS-01). Absent on responses cached before it existed. */
  scriptAccess?: ListeningScriptAccessDto | null;
}

// Delegates to the shared API client (lib/api.ts) so every listening call
// inherits auth (Bearer), the CSRF header (required by the /api/backend proxy
// on non-safe methods — listening autosave PUTs and section-transition
// heartbeats 403 without it), credentials, timeout, retry-on-5xx/408/429, and a
// normalized `ApiError` (carries status + code + retryable, and surfaces the
// backend's own prose as the message instead of a bare `HTTP <status>`).
// Call sites keep passing `JSON.stringify(...)` string bodies, forwarded
// verbatim with a JSON Content-Type.
async function api<T>(path: string, init?: RequestInit): Promise<T> {
  return apiClient.request<T>(path, init);
}

// ── Question-paper PDF annotations (Part B/C) ────────────────────────────
//
// Per-learner highlight / strikethrough / freehand marks on the Listening
// question paper, mirroring the Reading client (lib/reading-authoring-api.ts)
// and reusing its DTO types so the shared <QuestionPaperPdfViewer> works
// unchanged. Keyed server-side by the question paper's media asset id.

export const getListeningPaperAnnotations = (paperId: string) =>
  api<ReadingPaperAnnotationDto[]>(`/v1/listening-papers/papers/${paperId}/annotations`);

export const createListeningPaperAnnotation = (
  paperId: string,
  body: {
    contentPaperAssetId: string;
    pageNumber: number;
    kind: ReadingPaperAnnotationKind;
    geometryJson: unknown;
  },
) => api<ReadingPaperAnnotationDto>(`/v1/listening-papers/papers/${paperId}/annotations`, {
  method: 'POST',
  body: JSON.stringify(body),
});

export const deleteListeningPaperAnnotation = (paperId: string, annotationId: string) =>
  api<void>(`/v1/listening-papers/papers/${paperId}/annotations/${annotationId}`, { method: 'DELETE' });

export const getListeningHome = () =>
  api<ListeningHomeDto>('/v1/listening/home');

// Public OET Listening test-rules policy. Anonymous-allowed on the backend;
// structural values are always available, while pass anchors are nullable
// until an
// effective owner-approved conversion table supplies them. The page falls
// back to its static structural copy if this fetch fails.
export interface ListeningTestRulesPolicyDto {
  questionCount: number;
  durationMinutes: number;
  partA: { items: number; extracts: number; itemType: string };
  partB: { items: number; extracts: number; itemType: string };
  partC: { items: number; extracts: number; itemType: string };
  passRawAnchor: number | null;
  passScaledAnchor: number | null;
  scaledMax: number;
  conversionTableVersion?: string | null;
  conversionUnavailableReason?: string | null;
}

export const getListeningTestRulesPolicy = () =>
  api<ListeningTestRulesPolicyDto>('/v1/listening-papers/policy/test-rules');

export type ListeningSessionMode = 'practice' | 'exam' | 'home' | 'diagnostic';

export function getListeningSession(
  paperId: string,
  options: { mode?: ListeningSessionMode; attemptId?: string | null; pathwayStage?: string | null } = {},
) {
  const params = new URLSearchParams();
  if (options.mode) params.set('mode', options.mode);
  if (options.attemptId) params.set('attemptId', options.attemptId);
  if (options.pathwayStage) params.set('pathwayStage', options.pathwayStage);
  const suffix = params.toString() ? `?${params.toString()}` : '';
  return api<ListeningSessionDto>(`/v1/listening-papers/papers/${encodeURIComponent(paperId)}/session${suffix}`);
}

export const startListeningAttempt = (paperId: string, mode: ListeningSessionMode, options: {
  pathwayStage?: string | null;
  mockAttemptId?: string | null;
  mockSectionId?: string | null;
} = {}) =>
  api<ListeningAttemptDto>(`/v1/listening-papers/papers/${encodeURIComponent(paperId)}/attempts`, {
    method: 'POST',
    body: JSON.stringify({
      mode,
      pathwayStage: options.pathwayStage ?? undefined,
      mockAttemptId: options.mockAttemptId ?? undefined,
      mockSectionId: options.mockSectionId ?? undefined,
    }),
  }).then((attempt) => {
    if (!options.mockAttemptId && !options.mockSectionId && attempt.feedbackMessage !== FREE_SAMPLE_FEEDBACK) {
      // Rule E: every caller toasts the authoritative attempt.feedbackMessage (empty
      // on a free reopen), so only refresh the credit-card caches here; announcing
      // the latest ledger debit as well would double the toast and misreport a
      // reopen. Mocks spend their separate allowance; the free sample has no debit.
      void import('@/lib/credit-feedback').then((m) => m.refreshCreditCards());
    }
    return attempt;
  });

export type ListeningPartPracticeCode = 'A' | 'B' | 'C';

export interface ListeningPartPracticeStartedDto {
  attemptId: string;
  playerRoute: string;
  questionCount: number;
  minutes: number;
  partPractice: { partCode: ListeningPartPracticeCode; title: string };
  feedbackMessage?: string | null;
}

export const startListeningPartPracticeAttempt = (
  paperId: string,
  partCode: ListeningPartPracticeCode,
) =>
  api<ListeningPartPracticeStartedDto>(
    `/v1/listening-papers/papers/${encodeURIComponent(paperId)}/practice/parts/${encodeURIComponent(partCode)}`,
    { method: 'POST' },
  ).then((started) => {
    // Rule E: the backend returns the authoritative consumption copy in
    // feedbackMessage (null when this part of the paper was already covered
    // by an earlier debit) and the page toasts it; refresh the dashboard
    // credit card caches regardless.
    void import('@/lib/credit-feedback').then((m) => m.refreshCreditCards());
    return started;
  });

export const saveListeningAnswer = (attemptId: string, questionId: string, userAnswer: string) =>
  api<void>(`/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/answers/${encodeURIComponent(questionId)}`, {
    method: 'PUT',
    body: JSON.stringify({ userAnswer }),
  });

export const heartbeatListeningAttempt = (attemptId: string, elapsedSeconds: number, deviceType = 'web') =>
  api<{ attemptId: string; elapsedSeconds: number; lastClientSyncAt: string }>(
    `/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/heartbeat`,
    {
      method: 'PATCH',
      body: JSON.stringify({ elapsedSeconds, deviceType }),
    },
  );

export interface ListeningAdvanceSectionResult {
  attemptId: string;
  sectionCursor: number;
  lastClientSyncAt: string;
}

/**
 * One-way section navigation. Stores a monotonically non-decreasing
 * `sectionCursor` on the relational attempt; the server rejects any request
 * that would move it backwards (`listening_section_one_way`). The exam player
 * calls this on every forward advance (Next or timer auto-advance). `toIndex`
 * is the zero-based index of the sub-section being entered in the ordered
 * A1→A2→B1..B6→C1→C2 sequence.
 */
export const advanceListeningSection = (attemptId: string, toIndex: number) =>
  api<ListeningAdvanceSectionResult>(
    `/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/advance-section`,
    {
      method: 'POST',
      body: JSON.stringify({ sectionCursor: toIndex }),
    },
  );

/**
 * Listening attempt / integrity event-type union (spec §17.11). The first
 * group are non-blocking technical-guidance events recorded when
 * `modePolicy.technicalGuidanceTelemetryEnabled` is set (window focus/blur,
 * fullscreen, blocked audio gestures). The second group are the §17.11 attempt-event
 * stream, recorded for any graded attempt — audio lifecycle, reading-time
 * windows, answer changes, annotations, and the timer auto-submit.
 *
 * The string is left open (`| (string & {})`) so callers can still pass an
 * ad-hoc event type during incremental rollout without a type error; the
 * server clamps unknown types to a length-limited passthrough.
 */
export type ListeningIntegrityEventType =
  // OET@Home integrity-lock events (existing semantics — unchanged).
  | 'fullscreen_enter'
  | 'fullscreen_exit'
  | 'fullscreen_request_failed'
  | 'page_hidden'
  | 'page_visible'
  | 'window_blur'
  | 'window_focus'
  | 'audio_seek_blocked'
  | 'audio_pause_blocked'
  | 'audio_replay_blocked'
  | 'audio_speed_change_blocked'
  // §17.11 attempt-event stream (recorded for any graded attempt).
  | 'audio_started'
  | 'audio_stopped'
  | 'audio_ended'
  | 'audio_buffering_start'
  | 'audio_buffering_end'
  | 'audio_stalled'
  | 'audio_error'
  | 'reading_time_started'
  | 'reading_time_ended'
  | 'answer_changed'
  | 'highlight'
  | 'strikethrough'
  | 'section_transition'
  | 'auto_submit'
  | (string & {});

// Fire-and-forget telemetry (every blur / focus / click / audio tick), so it must
// never use the client's default retry-on-5xx/409 with fixed 1 s / 3 s delays: on
// 30 Sep 2026 a burst of conflicts was replayed in synchronised waves and used up
// every database connection. A dropped event is fine; a retry storm is not.
const postListeningIntegrityEvent = (
  attemptId: string,
  eventType: string,
  details: string | undefined,
  occurredAt: string,
) =>
  apiClient.request<void>(
    `/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/integrity-events`,
    {
      method: 'POST',
      body: JSON.stringify({ eventType, details, occurredAt }),
    },
    { maxRetries: 0 },
  );

/**
 * Attempt events that only RECORD what the learner did. Server side each one stores an audit row
 * (with its own `occurredAt`) and touches the attempt's last-activity time, and nothing else, so
 * sending them a moment later in a group changes nothing the learner or the grader can see. They
 * are the high-volume ones: one per answer change, highlight or strikethrough, plus buffering.
 *
 * Everything else is still sent immediately and individually, exactly as before: the integrity-lock
 * signals (blur, focus, fullscreen, blocked actions), `audio_error` (raises the admin-review hold),
 * `audio_started` / `audio_progress` / `audio_ended` (release that hold and append to the audio cue
 * timeline, where order matters), `section_transition` and `auto_submit`.
 */
const BATCHED_ATTEMPT_EVENT_TYPES: ReadonlySet<string> = new Set([
  'answer_changed',
  'highlight',
  'strikethrough',
  'audio_buffering_start',
  'audio_buffering_end',
  'audio_stalled',
  'reading_time_started',
  'reading_time_ended',
]);

interface QueuedAttemptEvent {
  attemptId: string;
  eventType: string;
  details: string | undefined;
  occurredAt: string;
}

/** Set once the API answers the batch route with "no such route": this page load then sends singly. */
let attemptEventBatchRouteUnavailable = false;

function isMissingRoute(error: unknown): boolean {
  // An unmatched route has no JSON body, so the client labels it 'unknown_error'; a real
  // "attempt not found" carries its own code and is a legitimate answer, not a missing route.
  return isApiError(error)
    && ((error.status === 404 && error.code === 'unknown_error') || error.status === 405 || error.status === 501);
}

async function sendAttemptEventsForOneAttempt(
  attemptId: string,
  events: QueuedAttemptEvent[],
  keepalive: boolean,
): Promise<void> {
  const sendEachSingly = async () => {
    for (const event of events) {
      await postListeningIntegrityEvent(attemptId, event.eventType, event.details, event.occurredAt).catch(() => undefined);
    }
  };

  if (events.length === 1 || attemptEventBatchRouteUnavailable) {
    await sendEachSingly();
    return;
  }

  try {
    await apiClient.request<void>(
      `/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/integrity-events/batch`,
      {
        method: 'POST',
        body: JSON.stringify({
          events: events.map(({ eventType, details, occurredAt }) => ({ eventType, details, occurredAt })),
        }),
        // Lets the request outlive the page when the queue is flushed on hide / unload.
        ...(keepalive ? { keepalive: true } : {}),
      },
      { maxRetries: 0 },
    );
  } catch (error) {
    if (isMissingRoute(error)) {
      // An API without the batch route (older deploy): stop batching and send what we have singly.
      attemptEventBatchRouteUnavailable = true;
      await sendEachSingly();
    }
    // Any other failure drops the batch: telemetry is never retried.
  }
}

async function sendAttemptEventBatch(items: QueuedAttemptEvent[], context: { keepalive: boolean }): Promise<void> {
  // One request per attempt, keeping the order in which the events happened.
  const byAttempt = new Map<string, QueuedAttemptEvent[]>();
  for (const item of items) {
    const group = byAttempt.get(item.attemptId);
    if (group) group.push(item);
    else byAttempt.set(item.attemptId, [item]);
  }

  await Promise.all(
    Array.from(byAttempt, ([attemptId, events]) => sendAttemptEventsForOneAttempt(attemptId, events, context.keepalive)),
  );
}

let attemptEventBatcher: EventBatcher<QueuedAttemptEvent> | null = null;

/**
 * Created on first use so importing this module on the server never registers page listeners.
 */
function getAttemptEventBatcher(): EventBatcher<QueuedAttemptEvent> {
  attemptEventBatcher ??= createEventBatcher<QueuedAttemptEvent>({
    send: sendAttemptEventBatch,
    maxBatchSize: 20,
    flushIntervalMs: 1500,
  });
  return attemptEventBatcher;
}

/** Sends any queued attempt events now (also done automatically on a timer and when the page is hidden). */
export const flushListeningAttemptEvents = (): Promise<void> =>
  attemptEventBatcher ? attemptEventBatcher.flush() : Promise.resolve();

export const recordListeningIntegrityEvent = (
  attemptId: string,
  eventType: ListeningIntegrityEventType,
  details?: string,
  occurredAt = new Date().toISOString(),
): Promise<void> => {
  if (!BATCHED_ATTEMPT_EVENT_TYPES.has(eventType)) {
    return postListeningIntegrityEvent(attemptId, eventType, details, occurredAt);
  }

  // Queued: it is sent with its neighbours within a couple of seconds. Callers treat this as
  // fire-and-forget (they `.catch(() => undefined)`), and a dropped event is acceptable here.
  getAttemptEventBatcher().enqueue({ attemptId, eventType, details, occurredAt });
  return Promise.resolve();
};

export const submitListeningAttempt = (attemptId: string, answers?: Record<string, string | null>) =>
  api<ListeningReviewDto>(`/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/submit`, {
    method: 'POST',
    headers: { 'Idempotency-Key': `listening-submit:${attemptId}` },
    body: JSON.stringify({ answers: answers ?? {} }),
  });

export const abandonListeningAttempt = (attemptId: string) =>
  api<{ abandoned: boolean }>(`/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/abandon`, { method: 'POST' });

export const getListeningResult = (attemptId: string) =>
  api<ListeningReviewDto>(`/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/review`);

export const getListeningReview = getListeningResult;

export type ListeningAnswerKeyReportReasonCode =
  | 'wrong_official_answer'
  | 'missing_accepted_variant'
  | 'other';

export interface LearnerListeningAnswerKeyReport {
  id: string;
  assessment: 'reading' | 'listening';
  attemptId: string;
  paperId: string;
  questionId: string;
  questionNumber: number;
  partCode: string;
  reasonCode: ListeningAnswerKeyReportReasonCode | string;
  details: string | null;
  status: 'open' | 'investigating' | 'resolved' | 'dismissed' | string;
  createdAt: string;
}

export const listListeningAnswerKeyReports = (attemptId: string) =>
  api<{ items: LearnerListeningAnswerKeyReport[] }>(
    `/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/answer-reports`,
  );

export const createListeningAnswerKeyReport = (
  attemptId: string,
  body: { questionId: string; reasonCode: ListeningAnswerKeyReportReasonCode | string; details?: string },
) =>
  api<LearnerListeningAnswerKeyReport>(
    `/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/answer-reports`,
    {
      method: 'POST',
      body: JSON.stringify(body),
    },
  );

export interface ListeningGroundedAiExplanationDto {
  explanation: {
    whyCorrect: string;
    whyWrong: string;
    trapName: string;
    avoidTip: string;
    language: string;
  };
  grounded: true;
  advisoryOnly: true;
  marksUnaffected: true;
}

export const getListeningAttemptAiExplanation = (
  attemptId: string,
  questionId: string,
  language = 'en',
) => api<ListeningGroundedAiExplanationDto>(
  `/v1/listening-papers/attempts/${encodeURIComponent(attemptId)}/questions/${encodeURIComponent(questionId)}/ai-explanation?language=${encodeURIComponent(language)}`,
);

export function getListeningDrill(drillId: string, options: { paperId?: string; attemptId?: string } = {}) {
  const params = new URLSearchParams();
  if (options.paperId) params.set('paperId', options.paperId);
  if (options.attemptId) params.set('attemptId', options.attemptId);
  const suffix = params.toString() ? `?${params.toString()}` : '';
  return api<ListeningDrillDto>(`/v1/listening-papers/drills/${encodeURIComponent(drillId)}${suffix}`);
}
