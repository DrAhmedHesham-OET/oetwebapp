export type ReviewStatus = 
  | 'queued' 
  | 'assigned' 
  | 'in_progress' 
  | 'draft_saved' 
  | 'awaiting_transcript' 
  | 'awaiting_ai' 
  | 'submitted' 
  | 'rework_requested' 
  | 'completed' 
  | 'overdue' 
  | 'blocked';

export type SubmissionType = 'writing' | 'speaking' | 'listening';

export type Profession = 'medicine' | 'nursing' | 'dentistry' | 'pharmacy' | 'physiotherapy' | 'veterinary' | 'occupational_therapy' | 'dietetics' | 'speech_pathology' | 'radiography' | 'podiatry' | 'optometry';

export type SubTest = 'reading' | 'listening' | 'writing' | 'speaking';

export type AIConfidence = 'high' | 'medium' | 'low' | 'unknown';

export interface ExpertMe {
  userId: string;
  role: 'expert';
  displayName: string;
  email: string;
  timezone: string;
  isActive: boolean;
  specialties: string[];
  createdAt: string;
  isOnboardingComplete?: boolean;
}

export interface ExpertOnboardingProfile {
  displayName: string;
  bio: string;
  photoUrl?: string;
}

export interface ExpertOnboardingQualifications {
  qualifications: string;
  certifications: string;
  experienceYears: number;
}

export interface ExpertOnboardingRates {
  hourlyRateMinorUnits: number;
  sessionRateMinorUnits: number;
  currency: string;
}

export interface ExpertOnboardingStatus {
  isComplete: boolean;
  completedSteps: string[];
  profile?: ExpertOnboardingProfile | null;
  qualifications?: ExpertOnboardingQualifications | null;
  rates?: ExpertOnboardingRates | null;
}

export interface ExpertReviewActions {
  canClaim: boolean;
  canRelease: boolean;
  canOpen: boolean;
  canSaveDraft: boolean;
  canSubmit: boolean;
  canRequestRework: boolean;
  readOnly: boolean;
}

export interface ExpertArtifactState {
  state: 'queued' | 'processing' | 'completed' | 'failed' | 'stale' | 'empty' | 'partial';
  isStale: boolean;
  message?: string | null;
}

export interface ExpertChecklistItem {
  id: string;
  label: string;
  checked: boolean;
}

export type WritingCriterionKey = 'purpose' | 'content' | 'conciseness' | 'genre' | 'organization' | 'language';

/**
 * OET Speaking — 9 scoreable criteria per official CBLA assessment format
 * (source: Dr. Ahmed Hesham corrections, April 2026).
 *
 * Linguistic (4) — scale 0–6 each
 *   intelligibility, fluency, appropriateness, grammar (Resources of Grammar & Expression)
 *
 * Clinical Communication (5) — scale 0–3 each
 *   relationshipBuilding, patientPerspective, providingStructure,
 *   informationGathering, informationGiving
 *
 * A separate OET Assessor grades the recording after the exam against all 9;
 * the interlocutor never grades. The legacy combined "clinicalCommunication"
 * code is DEPRECATED and retained only for backward-compat read of old drafts.
 */
export const SPEAKING_LINGUISTIC_CRITERIA = [
  'intelligibility',
  'fluency',
  'appropriateness',
  'grammar',
] as const;

export const SPEAKING_CLINICAL_CRITERIA = [
  'relationshipBuilding',
  'patientPerspective',
  'providingStructure',
  'informationGathering',
  'informationGiving',
] as const;

export type SpeakingLinguisticCriterionKey = typeof SPEAKING_LINGUISTIC_CRITERIA[number];
export type SpeakingClinicalCriterionKey = typeof SPEAKING_CLINICAL_CRITERIA[number];
export type SpeakingCriterionKey = SpeakingLinguisticCriterionKey | SpeakingClinicalCriterionKey;


export interface ReviewRequest {
  id: string;
  learnerId: string;
  learnerName: string;
  profession: Profession;
  subTest: SubTest;
  type: SubmissionType;
  aiConfidence: AIConfidence;
  priority: 'high' | 'normal' | 'low';
  slaDue: string; // ISO Date String
  assignedReviewerId?: string;
  assignedReviewerName?: string;
  assignmentState?: 'unassigned' | 'assigned' | 'claimed' | 'reassigned';
  slaState?: 'on_track' | 'at_risk' | 'overdue' | 'completed_on_time' | 'completed_late';
  isOverdue?: boolean;
  availableActions?: ExpertReviewActions;
  status: ReviewStatus;
  contentId?: string;
  attemptId?: string;
  createdAt: string;
}

export interface ReviewQueueResponse {
  items: ReviewRequest[];
  totalCount: number;
  page: number;
  pageSize: number;
  lastUpdatedAt: string;
}

export interface AnchoredComment {
  id: string;
  criterion?: WritingCriterionKey;
  text: string;
  startOffset: number;
  endOffset: number;
  createdAt: string;
}

export interface TimestampComment {
  id: string;
  criterion?: SpeakingCriterionKey;
  text: string;
  timestampStart: number; // seconds
  timestampEnd?: number;
  createdAt: string;
}

export interface ExpertTranscriptLine {
  id: string;
  speaker: 'interlocutor' | 'candidate';
  startTime: number;
  endTime: number;
  text: string;
}

export interface AIFlag {
  id: string;
  type: string;
  message: string;
  timestampStart: number;
  timestampEnd?: number;
  severity: 'info' | 'warning' | 'error';
}

export interface WritingPaperAsset {
  id: string;
  mediaAssetId: string;
  fileName: string;
  mimeType: string;
  format: string;
  sizeBytes: number;
  pageNumber: number;
  extractionState: 'queued' | 'processing' | 'completed' | 'failed' | string;
  extractedCharCount: number;
  extractionMessage?: string | null;
  url: string;
}

export interface ReviewVoiceNote {
  id: string;
  reviewRequestId: string;
  mediaAssetId: string;
  fileName: string;
  mimeType: string;
  durationSeconds?: number | null;
  transcriptText: string;
  writtenNotes: string;
  rubricScores: Record<string, number>;
  status: string;
  createdAt: string;
  url: string;
}

export interface WritingReviewDetail extends ReviewRequest {
  learnerResponse: string;
  caseNotes: string;
  aiDraftFeedback: string;
  aiSuggestedScores?: Partial<Record<WritingCriterionKey, number>>;
  modelAnswer?: string;
  existingDraft?: ExpertSavedDraft | null;
  permissions?: ExpertReviewActions;
  artifactStatus?: Record<string, ExpertArtifactState>;
  paperAssets?: WritingPaperAsset[];
  voiceNotes?: ReviewVoiceNote[];
}

export interface SpeakingReviewDetail extends ReviewRequest {
  audioUrl: string;
  transcriptLines: ExpertTranscriptLine[];
  roleCard: {
    role: string;
    setting: string;
    patient: string;
    task: string;
    background?: string;
    tasks?: string[];
    patientEmotion?: string;
    communicationGoal?: string;
    clinicalTopic?: string;
    warmUpQuestions?: string[];
    prepTimeSeconds?: number;
    roleplayTimeSeconds?: number;
    interlocutorCard?: {
      patientProfile?: string;
      background?: string;
      hiddenInformation?: string;
      cuePrompts?: string[];
      prompts?: string[];
      objectives?: string[];
      privateNotes?: string;
    } | Record<string, unknown> | null;
    disclaimer?: string;
  };
  aiFlags: AIFlag[];
  aiSuggestedScores?: Partial<Record<SpeakingCriterionKey, number>>;
  existingDraft?: ExpertSavedDraft | null;
  permissions?: ExpertReviewActions;
  artifactStatus?: Record<string, ExpertArtifactState>;
}

export interface ExpertSavedDraft {
  version: number;
  state: string;
  scores: Record<string, number>;
  criterionComments: Record<string, string>;
  finalComment: string;
  anchoredComments: AnchoredComment[];
  timestampComments: TimestampComment[];
  scratchpad: string;
  checklistItems: ExpertChecklistItem[];
  savedAt: string;
}

export interface ReviewDraft {
  reviewRequestId: string;
  scores: Record<string, number>;
  criterionComments: Record<string, string>;
  finalComment: string;
  comments: AnchoredComment[] | TimestampComment[];
  scratchpad?: string;
  checklistItems?: ExpertChecklistItem[];
  savedAt: string;
  version?: number;
}

export type CalibrationCaseStatus = 'pending' | 'draft' | 'completed';

export interface CalibrationCase {
  id: string;
  title: string;
  profession: Profession;
  subTest: SubTest;
  type: SubmissionType;
  benchmarkScore: number;
  reviewerScore?: number;
  alignmentScore?: number | null;
  status: CalibrationCaseStatus;
  createdAt: string;
}

export interface CalibrationArtifact {
  kind: string;
  title: string;
  content: string;
}

export interface CalibrationRubricEntry {
  criterion: string;
  benchmarkScore: number;
  rationale: string;
}

export interface CalibrationSubmission {
  reviewerId: string;
  reviewerName: string;
  reviewerScore: number;
  alignmentScore: number;
  disagreementSummary: string;
  notes: string;
  submittedScores: Record<string, number>;
  submittedAt: string;
  isDraft?: boolean;
  updatedAt?: string | null;
}

export interface CalibrationCaseDetail extends CalibrationCase {
  benchmarkLabel: string;
  difficulty: string;
  artifacts: CalibrationArtifact[];
  benchmarkRubric: CalibrationRubricEntry[];
  referenceNotes: string[];
  existingSubmission?: CalibrationSubmission | null;
}

export interface CalibrationNote {
  id: string;
  type: 'completed' | 'comment' | 'system';
  message: string;
  caseId?: string;
  createdAt: string;
}

export interface ExpertMetrics {
  totalReviewsCompleted: number;
  draftReviews: number;
  averageSlaCompliance: number;
  averageCalibrationAlignment: number;
  reworkRate: number;
  averageTurnaroundHours: number;
}

export interface ExpertCompletionData {
  day: string;
  count: number;
}

export interface ExpertDashboardAvailability {
  timezone: string;
  todayKey: string;
  activeToday: boolean;
  todayWindow?: string | null;
  lastUpdatedAt?: string | null;
}

export interface ExpertDashboardActivity {
  timestamp: string;
  type: string;
  title: string;
  description?: string | null;
  route?: string | null;
}

export interface ExpertDashboardData {
  metrics: ExpertMetrics;
  activeAssignedReviews: number;
  overdueAssignedReviews: number;
  savedDraftCount: number;
  calibrationDueCount: number;
  assignedLearnerCount: number;
  generatedAt: string;
  availability: ExpertDashboardAvailability;
  assignedReviews: ReviewRequest[];
  resumeDrafts: ReviewRequest[];
  recentActivity: ExpertDashboardActivity[];
}

export interface ExpertQueueFilterMetadata {
  types: string[];
  professions: string[];
  priorities: string[];
  statuses: string[];
  confidenceBands: string[];
  assignmentStates: string[];
}

export interface ExpertScheduleDay {
  active: boolean;
  start: string;
  end: string;
}

export type ExpertSchedule = {
  timezone: string;
  days: Record<string, ExpertScheduleDay>;
  lastUpdatedAt?: string | null;
};

export interface ScheduleException {
  id: string;
  date: string;
  isBlocked: boolean;
  startTime?: string | null;
  endTime?: string | null;
  reason?: string | null;
  createdAt: string;
}

export interface LearnerProfile {
  id: string;
  name: string;
  profession: Profession;
  goalScore: string;
  examDate?: string;
  attemptsCount: number;
  joinedAt: string;
}

export interface SubTestScore {
  subTest: SubTest;
  latestScore?: number;
  latestGrade?: string;
  attempts: number;
}

export interface PriorReview {
  id: string;
  type: SubmissionType;
  reviewerName: string;
  date: string;
  overallComment: string;
}

export interface LearnerProfileExpanded extends LearnerProfile {
  totalReviews: number;
  subTestScores: SubTestScore[];
  priorReviews: PriorReview[];
  visibilityScope?: string;
}

export interface ExpertLearnerReviewContext {
  id: string;
  name: string;
  profession: Profession;
  goalScore: string;
  examDate?: string;
  reviewsInScope: number;
  subTestScores: SubTestScore[];
  priorReviews: PriorReview[];
}

export interface ExpertLearnerListItem {
  id: string;
  name: string;
  profession: Profession;
  goalScore: string;
  examDate?: string;
  reviewsInScope: number;
  subTests: string[];
  lastReviewId: string;
  lastReviewType: string;
  lastReviewState: string;
  lastReviewAt: string;
}

export interface ExpertLearnerDirectoryResponse {
  items: ExpertLearnerListItem[];
  totalCount: number;
  page: number;
  pageSize: number;
  lastUpdatedAt: string;
}

export interface ExpertReviewHistoryEntry {
  timestamp: string;
  action: string;
  actorName?: string | null;
  details?: string | null;
}

export interface ExpertReviewHistory {
  reviewRequestId: string;
  state: string;
  createdAt: string;
  completedAt?: string | null;
  draftVersionCount: number;
  entries: ExpertReviewHistoryEntry[];
}

// ── Amend submitted review ──

export interface ExpertAmendEligibility {
  canAmend: boolean;
  amendsUsed: number;
  maxAmends: number;
  hoursRemaining?: number | null;
  reason?: string | null;
}

export interface ExpertReviewAmendResult {
  reviewRequestId: string;
  amendNumber: number;
  amendedAt: string;
}

// ── Rework chain ──

export interface ExpertReworkChainIteration {
  iteration: number;
  state: string;
  scores: Record<string, number>;
  finalComment: string;
  createdAt: string;
  reviewerName?: string | null;
}

export interface ExpertReworkChain {
  reviewRequestId: string;
  chain: ExpertReworkChainIteration[];
}

// ── Bulk operations ──

export interface ExpertBulkActionResult {
  claimedIds?: string[];
  releasedIds?: string[];
  failedIds: string[];
  warning?: string | null;
}

// ── Messaging ──

export interface ExpertMessageThread {
  id: string;
  title: string;
  status: string;
  linkedReviewRequestId?: string | null;
  linkedCalibrationCaseId?: string | null;
  linkedLearnerId?: string | null;
  replyCount: number;
  createdAt: string;
  updatedAt: string;
}

export interface ExpertMessageReply {
  id: string;
  authorId: string;
  authorRole: string;
  authorName: string;
  body: string;
  createdAt: string;
}

export interface ExpertMessageThreadDetail extends ExpertMessageThread {
  replies: ExpertMessageReply[];
}

// ── Compensation ──

export interface ExpertCompensationSummary {
  pendingEarningsMinorUnits: number;
  paidThisMonthMinorUnits: number;
  lifetimeEarningsMinorUnits: number;
  currency: string;
  completedReviewsThisMonth: number;
  pendingPayoutCount: number;
}

export interface ExpertEarningItem {
  id: string;
  reviewRequestId: string;
  subtestCode: string;
  amountMinorUnits: number;
  currency: string;
  status: string;
  earnedAt: string;
}

export interface ExpertEarningsHistory {
  items: ExpertEarningItem[];
  totalCount: number;
  page: number;
  pageSize: number;
}

export interface ExpertPayoutItem {
  id: string;
  totalAmountMinorUnits: number;
  currency: string;
  status: string;
  createdAt: string;
  approvedAt?: string | null;
}

// ── Listening expert review types ──

export interface ListeningExpertAttemptSummary {
  attemptId: string;
  learnerId: string;
  learnerDisplayName: string;
  paperId: string;
  paperTitle: string;
  submittedAt: string;
  rawScore: number | null;
  scaledScore: number | null;
  maxRawScore: number;
  hasFeedback: boolean;
  requiresAdminReview?: boolean;
  adminReviewReason?: string | null;
}

/**
 * A review this expert has already submitted. Mirrors the backend
 * `ListeningExpertMyReviewSummary` record (GET /v1/expert/listening/my-reviews).
 */
export interface ListeningExpertMyReviewSummary {
  feedbackId: string;
  attemptId: string;
  paperId: string;
  paperTitle: string;
  learnerId: string;
  learnerDisplayName: string;
  rawScoreOverride: number | null;
  submittedAt: string;
  updatedAt: string | null;
}

/**
 * Per-option distractor breakdown surfaced on the tutor/expert review for MCQ
 * (Part B/C) items. Mirrors the backend `ListeningExpertOptionAnalysisItem`
 * record (camelCased on the wire) and the learner review's option-analysis
 * shape so both consoles read identically.
 */
export interface ListeningExpertOptionAnalysisItem {
  key: string; // 'A' | 'B' | 'C'
  text: string;
  isCorrect: boolean | null;
  isInvalid?: boolean;
  missReason?: string | null;
  distractorCategory: string | null; // too_strong | too_weak | wrong_speaker | opposite_meaning | reused_keyword | out_of_scope
  whyWrong: string | null;
}

export interface ListeningExpertAnswerItem {
  questionNumber: number;
  partCode: string; // 'A1'|'A2'|'B'|'C1'|'C2'
  stem: string;
  userAnswer: string | null;
  correctAnswer: string;
  isCorrect: boolean;
  transcriptEvidence: string | null;
  existingComment?: string;
  /** True when automated correctness is not authoritative for this item and it is held for admin review. */
  isInvalid?: boolean;
  // WORK-STREAM 7a — distractor taxonomy + Part C speaker-attitude.
  selectedDistractorCategory?: string | null; // the category of the distractor the learner chose (MCQ misses only)
  speakerAttitude?: string | null; // Part C only: concerned | optimistic | doubtful | critical | neutral | other
  optionAnalysis?: ListeningExpertOptionAnalysisItem[] | null;
  // Part A AI marking (Claude Sonnet 4.6) — advisory. 'correct'|'acceptable'|'incorrect'.
  /** Post-submit advisory only; deterministic IsCorrect remains authoritative. */
  aiVerdict?: string | null;
  aiRationale?: string | null;
}

/** Part A consultation note (A1/A2) so the tutor can review gaps in context. */
export interface ListeningExpertPartANote {
  partCode: string;
  notesBody: string;
}

export interface ListeningExpertBundle {
  attemptId: string;
  learnerId: string;
  learnerDisplayName: string;
  paperTitle: string;
  submittedAt: string;
  rawScore: number | null;
  scaledScore: number | null;
  maxRawScore: number;
  requiresAdminReview?: boolean;
  adminReviewReason?: string | null;
  invalidCount?: number;
  answers: ListeningExpertAnswerItem[];
  partANotes?: ListeningExpertPartANote[] | null;
  existingFeedback?: {
    overallFeedbackMarkdown: string;
    perQuestionFeedbackJson?: string;
    recommendedAreasJson?: string;
    rawScoreOverride?: number;
    scoreOverrideReason?: string;
    submittedAt: string;
  };
}

export interface SubmitListeningFeedbackRequest {
  overallFeedback: string;
  perQuestionFeedback?: Array<{ questionNumber: number; comment: string }>;
  recommendedAreas?: string[];
  rawScoreOverride?: number;
  scoreOverrideReason?: string;
}

/** F-123 — one row of the tutor's companion sessions worklist
 *  (GET /v1/tutor/companion/sessions): the client surface the pre-session brief
 *  endpoint was written for. Admin sees every session; a tutor sees assigned. */
export interface TutorCompanionSessionItem {
  sessionId: string;
  scheduledAt: string;
  state: string; // booked | confirmed | in_progress | completed | cancelled | no_show
  subtestFocus: string | null;
  durationMinutes: number;
  learnerUserId: string;
  learnerName: string | null;
  professionId: string | null;
  examDate: string | null;
  expertUserId: string;
  expertName: string | null;
  hasLearnerNotes: boolean;
  hasTutorNote: boolean;
}

export interface TutorCompanionSessionsResponse {
  generatedAt: string;
  scope: 'all' | 'assigned';
  states: string[];
  truncated: boolean;
  items: TutorCompanionSessionItem[];
}

/** F-123 — the pre-session brief (GET /v1/tutor/companion/sessions/{id}/brief),
 *  built from the shared evidence projection so it reads exactly what the
 *  handoff summary reads. */
export interface TutorSessionBrief {
  sessionId: string;
  scheduledAt: string;
  subtestFocus: string | null;
  durationMinutes: number;
  learnerNotes: string | null;
  learner: { userId: string; professionId: string | null; examDate: string | null };
  weakSubtests: string[];
  topWeaknesses: Array<{ category: string; subtest: string; pattern: string; evidenceCount: number; masteryScore: number }>;
  recommendedFocus: string[];
  recentScores: Array<{ subtest: string; kind: string; content: string; recordedAt: string }>;
  activePlan: { version: number; weakSkillFocus: string | null; totalWeeks: number } | null;
  adherence: { windowDays: number; itemsDue: number; itemsCompleted: number; completionPercent: number | null } | null;
  openQuestions: Array<{ handoffId: string; route: string | null; status: string; issueSnippet: string; openedAt: string }>;
  openHandoffs: number;
  generatedAt: string;
}
