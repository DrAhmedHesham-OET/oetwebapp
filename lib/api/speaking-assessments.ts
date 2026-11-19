/**
 * Typed API client for the Speaking dual-scoring (AI + Tutor) surface.
 *
 * Uses the shared `apiRequest`/`apiBlobRequest` pipeline from `./client`
 * (Bearer-token auth, CSRF, retry on 5xx/408/429) so auth handling stays
 * consistent with the rest of the app.
 *
 * Backend endpoints targeted (see plan section E):
 *   GET    /v1/speaking/sessions/{id}/assessments
 *   GET    /v1/expert/speaking/sessions/{id}/assessments
 *   GET    /v1/expert/speaking/sessions/{id}/context
 *   GET    /v1/expert/speaking/sessions/{id}/recording
 *   POST   /v1/expert/speaking/sessions/{id}/tutor-assessment              (create draft)
 *   PATCH  /v1/expert/speaking/sessions/{id}/tutor-assessments/{aid}
 *   POST   /v1/expert/speaking/sessions/{id}/tutor-assessments/{aid}/submit
 *   POST   /v1/expert/speaking/sessions/{id}/comments
 *   GET    /v1/expert/speaking/queue?professionId=
 *   POST   /v1/expert/speaking/queue/{sessionId}/claim
 *   POST   /v1/expert/speaking/queue/{sessionId}/release
 */

import { apiBlobRequest, apiRequest } from './client';

// ─────────────────────────────────────────────────────────────────────────────
// Types — public surface
// ─────────────────────────────────────────────────────────────────────────────

/**
 * The 9 OET Speaking criteria. The first four are scored 0-6 (linguistic);
 * the remaining five are scored 0-3 (clinical communication).
 */
export type SpeakingCriterionCode =
  | 'intelligibility'
  | 'fluency'
  | 'appropriateness'
  | 'grammarExpression'
  | 'relationshipBuilding'
  | 'patientPerspective'
  | 'structure'
  | 'informationGathering'
  | 'informationGiving';

export const LINGUISTIC_CRITERIA: SpeakingCriterionCode[] = [
  'intelligibility',
  'fluency',
  'appropriateness',
  'grammarExpression',
];

export const CLINICAL_CRITERIA: SpeakingCriterionCode[] = [
  'relationshipBuilding',
  'patientPerspective',
  'structure',
  'informationGathering',
  'informationGiving',
];

export const CRITERION_MAX: Record<SpeakingCriterionCode, number> = {
  intelligibility: 6,
  fluency: 6,
  appropriateness: 6,
  grammarExpression: 6,
  relationshipBuilding: 3,
  patientPerspective: 3,
  structure: 3,
  informationGathering: 3,
  informationGiving: 3,
};

export const CRITERION_LABEL: Record<SpeakingCriterionCode, string> = {
  intelligibility: 'Intelligibility',
  fluency: 'Fluency',
  appropriateness: 'Appropriateness of language',
  grammarExpression: 'Resources of grammar & expression',
  relationshipBuilding: 'Relationship building',
  patientPerspective: 'Understanding patient perspective',
  structure: 'Providing structure',
  informationGathering: 'Information gathering',
  informationGiving: 'Information giving',
};

/** Per-criterion descriptors used by both AI and Tutor rubric UIs. */
export const CRITERION_LEVEL_DESCRIPTORS: Record<SpeakingCriterionCode, Record<number, string>> = {
  intelligibility: {
    0: 'Almost unintelligible; communication breaks down.',
    1: 'Frequent strain; many features impede understanding.',
    2: 'Some strain; several pronunciation features impede understanding.',
    3: 'Generally intelligible; occasional strain on listener.',
    4: 'Easily understood; some pronunciation slips that do not impede communication.',
    5: 'Easily understood; minor mispronunciation that never impedes communication.',
    6: 'Highly intelligible; pronunciation does not impede communication at any point.',
  },
  fluency: {
    0: 'Speech breaks down repeatedly; lengthy pauses.',
    1: 'Frequent hesitation; speech is fragmented.',
    2: 'Noticeable hesitation; uneven pace impedes listener.',
    3: 'Generally fluent with some hesitation that rarely impedes.',
    4: 'Fluent with occasional hesitation searching for words.',
    5: 'Fluent with only natural pauses for thought.',
    6: 'Highly fluent; natural rate, smooth flow, no strain.',
  },
  appropriateness: {
    0: 'Inappropriate register throughout; jargon or insensitive tone.',
    1: 'Frequently inappropriate; little adaptation to patient.',
    2: 'Some inappropriate moments; limited register awareness.',
    3: 'Generally appropriate; some lapses in tone or jargon use.',
    4: 'Appropriate register with minor lapses; mostly patient-centred.',
    5: 'Consistently appropriate; clear sensitivity to patient context.',
    6: 'Highly appropriate; nuanced adaptation across the encounter.',
  },
  grammarExpression: {
    0: 'Pervasive errors; meaning is frequently obscured.',
    1: 'Many basic errors; limited range.',
    2: 'Frequent errors; restricted range of structures.',
    3: 'Generally accurate; some errors when attempting more complex forms.',
    4: 'Mostly accurate with a good range; minor slips.',
    5: 'Accurate with a wide range of structures; rare slips.',
    6: 'Highly accurate; very wide range of structures used naturally.',
  },
  relationshipBuilding: {
    0: 'No rapport; tone may alienate the patient.',
    1: 'Limited rapport; minimal acknowledgement of patient.',
    2: 'Some rapport-building; partial acknowledgement of feelings.',
    3: 'Clear rapport; warm tone, active acknowledgement of patient throughout.',
  },
  patientPerspective: {
    0: 'No attempt to elicit or acknowledge patient perspective.',
    1: 'Minimal exploration of perspective; mostly clinician-led.',
    2: 'Some exploration of patient ideas, concerns and expectations.',
    3: 'Thorough exploration of patient perspective; responses tailored accordingly.',
  },
  structure: {
    0: 'Disorganised; patient is left confused about flow.',
    1: 'Poorly signposted; gaps between phases.',
    2: 'Generally structured; some signposting.',
    3: 'Clearly structured; signposted phases and clear transitions throughout.',
  },
  informationGathering: {
    0: 'Information gathered is inadequate or irrelevant.',
    1: 'Some gaps; limited use of open/closed questions.',
    2: 'Adequate gathering; reasonable use of question types.',
    3: 'Thorough, focused gathering with effective use of open/closed questions.',
  },
  informationGiving: {
    0: 'Information given is unclear or misleading.',
    1: 'Some clarity issues; minimal chunking.',
    2: 'Generally clear; some chunking and checking of understanding.',
    3: 'Clear, chunked information with regular checking of understanding.',
  },
};

export type ReadinessBand = 'not_ready' | 'developing' | 'on_track' | 'exam_ready' | 'exceeds';

export interface AiCriterionScore {
  score: number;
  maxScore: number;
  rationale: string;
  evidenceQuotes: string[];
}

/** One strength or priority weakness in the candidate's report. `criterion` is a criterion code or `overall`. */
export interface SpeakingFeedbackItem {
  criterion: string;
  text: string;
  /** The candidate's own words, when the grader found some. */
  quote?: string | null;
  /** The one concrete thing to do differently next attempt (weaknesses only). */
  action?: string | null;
}

/** One personalised practice drill built from this attempt. */
export interface SpeakingReportDrill {
  title: string;
  criterion: string;
  /** What the candidate did in this attempt. */
  weakPoint: string;
  /** What to rehearse next. */
  practise: string;
  /** A short example phrase or question to use. */
  example?: string | null;
}

/** The coaching half of an AI result (owner spec 4 Oct 2026, sections 4 and 10). */
export interface SpeakingFeedbackReport {
  strengths: SpeakingFeedbackItem[];
  priorityWeaknesses: SpeakingFeedbackItem[];
  drills: SpeakingReportDrill[];
}

/** One thing the audio judge heard that affected Intelligibility: which clip, about which second, what. */
export interface SpeakingAudioObservation {
  clip: number;
  approxSecond: number;
  issue: string;
  example?: string | null;
}

/**
 * What the Intelligibility score was judged from (owner spec 4 Oct 2026). `audio` = judged from the recording;
 * `transcript_only` = estimated from the transcript, which is limited evidence and is said plainly.
 */
export interface SpeakingIntelligibilityEvidence {
  source: 'audio' | 'transcript_only' | string;
  /** Machine code for why there was no audio evidence (never shown as is). */
  reason?: string | null;
  /** The same reason in plain words, ready to show. */
  reasonText?: string | null;
  confidence: string;
  observations: SpeakingAudioObservation[];
}

export interface AiAssessment {
  assessmentId: string;
  provider: string;
  modelId: string;
  promptTemplateId: string;
  criterionScores: Record<string, AiCriterionScore>;
  estimatedScaledScore: number;
  readinessBand: string;
  overallSummary: string;
  confidenceBand: string;
  generatedAt: string;
  isAdvisory: boolean;
  /** OET letter for `estimatedScaledScore` (A | B | C+ | C | D | E); there is no B+. */
  grade?: string | null;
  /** `provisional` until the grader is calibrated, then `ai_practice_estimate`. Missing = provisional. */
  scoreLabel?: string | null;
  /** Strengths, priority weaknesses (each ending in an action) and personalised drills for this attempt. */
  report?: SpeakingFeedbackReport | null;
  /** What Intelligibility was judged from: the recording, or the transcript only (limited evidence). */
  intelligibilityEvidence?: SpeakingIntelligibilityEvidence | null;
  /** Optional: recommended remedial drills (slugs/ids); the learner page renders them on a tab. */
  recommendedDrills?: string[];
  /** Set when an admin re-grade produced this result (handover 19 Nov 2026): the date of the "reassessed" label. Missing = first grade. */
  reassessedAt?: string | null;
}

export interface TutorAssessment {
  assessmentId: string;
  tutorId: string;
  tutorName?: string;
  tutorPhotoUrl?: string;
  intelligibility: number;
  fluency: number;
  appropriateness: number;
  grammarExpression: number;
  relationshipBuilding: number;
  patientPerspective: number;
  structure: number;
  informationGathering: number;
  informationGiving: number;
  estimatedScaledScore: number;
  readinessBand: string;
  overallFeedbackMarkdown?: string;
  strengths: string[];
  improvements: string[];
  recommendedDrills: string[];
  recommendedRulebookEntries?: string[];
  isFinal: boolean;
  submittedAt?: string;
  createdAt?: string;
  updatedAt?: string;
}

export type AgreementBand = 'close' | 'moderate' | 'wide';

export interface DivergenceSummary {
  /** Per-criterion delta = tutor - ai. Positive = tutor scored higher. */
  perCriterion: Record<string, number>;
  /** Scaled-score delta (tutor.estimatedScaledScore - ai.estimatedScaledScore). */
  scaledDelta: number;
  agreementBand: AgreementBand;
}

export interface DualAssessmentResponse {
  sessionId: string;
  ai: AiAssessment | null;
  tutor: TutorAssessment | null;
  tutorHistory: TutorAssessment[];
  divergence: DivergenceSummary | null;
}

export interface TutorQueueItem {
  sessionId: string;
  userId?: string;
  learnerDisplayName: string;
  professionId: string;
  rolePlayCardId?: string;
  scenarioTitle?: string | null;
  cardId: string;
  cardTitle: string;
  endedAt: string;
  elapsedSeconds?: number;
  durationSeconds: number;
  aiReadinessBand?: string;
  aiScaledScore?: number;
  hasDraft: boolean;
  claimedByMe: boolean;
  claimedBySomeoneElse: boolean;
  claimExpiresAt?: string | null;
}

export interface TutorQueueResponse {
  items: TutorQueueItem[];
  totalCount: number;
}

interface RawTutorQueueItem {
  sessionId: string;
  userId?: string;
  learnerDisplayName?: string;
  professionId: string;
  rolePlayCardId?: string;
  scenarioTitle?: string | null;
  cardTitle?: string;
  endedAt?: string | null;
  elapsedSeconds?: number;
  durationSeconds?: number;
  aiReadinessBand?: string;
  aiScaledScore?: number;
  hasDraft?: boolean;
  claimedByMe?: boolean;
  claimedBySomeoneElse?: boolean;
  claimExpiresAt?: string | null;
}

interface RawTutorQueueResponse {
  items?: RawTutorQueueItem[];
  totalCount?: number;
}

export interface TutorQueueFilters {
  professionId?: string;
  agePreset?: string;
}

export interface CreateTutorDraftInput {
  /** Optional initial draft body (all fields optional). */
  intelligibility?: number | null;
  fluency?: number | null;
  appropriateness?: number | null;
  grammarExpression?: number | null;
  relationshipBuilding?: number | null;
  patientPerspective?: number | null;
  structure?: number | null;
  informationGathering?: number | null;
  informationGiving?: number | null;
  overallFeedbackMarkdown?: string | null;
  strengths?: string[];
  improvements?: string[];
  recommendedDrills?: string[];
  recommendedRulebookEntries?: string[];
}

export type UpdateTutorDraftInput = CreateTutorDraftInput;

export interface SubmitTutorAssessmentInput {
  intelligibility: number;
  fluency: number;
  appropriateness: number;
  grammarExpression: number;
  relationshipBuilding: number;
  patientPerspective: number;
  structure: number;
  informationGathering: number;
  informationGiving: number;
  overallFeedbackMarkdown?: string;
  strengths: string[];
  improvements: string[];
  recommendedDrills: string[];
  recommendedRulebookEntries?: string[];
}

export interface TutorDraftMutationResult {
  assessmentId: string;
}

export interface TimestampedCommentInput {
  transcriptSegmentIndex: number;
  startMs: number;
  endMs: number;
  criterionCode?: SpeakingCriterionCode;
  severity?: 'note' | 'info' | 'praise' | 'minor' | 'major';
  bodyMarkdown: string;
  linkedRulebookEntryCode?: string;
  linkedDrillId?: string;
}

export interface TimestampedComment {
  commentId: string;
  tutorId?: string;
  tutorName?: string;
  segmentStartMs: number;
  segmentEndMs: number;
  criterion?: SpeakingCriterionCode;
  severity?: 'note' | 'info' | 'praise' | 'minor' | 'major';
  body: string;
  createdAt: string;
}

export interface TutorSessionContext {
  recordingUrl?: string | null;
  transcript: {
    segments: Array<{
      segmentId?: string;
      speaker: 'learner' | 'interlocutor' | 'system' | string;
      startMs: number;
      endMs: number;
      text: string;
    }>;
  };
  comments: TimestampedComment[];
}

// ─────────────────────────────────────────────────────────────────────────────
// Learner — dual assessment fetch
// ─────────────────────────────────────────────────────────────────────────────

export async function learnerGetDualAssessment(sessionId: string): Promise<DualAssessmentResponse> {
  return apiRequest<DualAssessmentResponse>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/assessments`,
    undefined,
    { acceptedStatuses: [404] },
  );
}

export async function tutorGetDualAssessment(sessionId: string): Promise<DualAssessmentResponse> {
  return apiRequest<DualAssessmentResponse>(
    `/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/assessments`,
  );
}

export async function tutorGetSessionContext(sessionId: string): Promise<TutorSessionContext> {
  return apiRequest<TutorSessionContext>(
    `/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/context`,
  );
}

export async function tutorGetSessionRecordingObjectUrl(sessionId: string): Promise<string> {
  const blob = await apiBlobRequest(`/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/recording`);
  return URL.createObjectURL(blob);
}

// ─────────────────────────────────────────────────────────────────────────────
// Tutor — queue management
// ─────────────────────────────────────────────────────────────────────────────

export async function tutorListQueue(filters: TutorQueueFilters = {}): Promise<TutorQueueResponse> {
  const qs = new URLSearchParams();
  if (filters.professionId) qs.set('professionId', filters.professionId);
  if (filters.agePreset) qs.set('agePreset', filters.agePreset);
  const query = qs.toString();
  const response = await apiRequest<RawTutorQueueResponse>(`/v1/expert/speaking/queue${query ? `?${query}` : ''}`);
  const items = (response.items ?? []).map((item): TutorQueueItem => ({
    sessionId: item.sessionId,
    userId: item.userId,
    learnerDisplayName: item.learnerDisplayName ?? item.userId ?? 'Learner',
    professionId: item.professionId,
    rolePlayCardId: item.rolePlayCardId,
    scenarioTitle: item.scenarioTitle,
    cardId: item.rolePlayCardId ?? '',
    cardTitle: item.cardTitle ?? item.scenarioTitle ?? 'Speaking session',
    endedAt: item.endedAt ?? new Date().toISOString(),
    elapsedSeconds: item.elapsedSeconds,
    durationSeconds: item.durationSeconds ?? item.elapsedSeconds ?? 0,
    aiReadinessBand: item.aiReadinessBand,
    aiScaledScore: item.aiScaledScore,
    hasDraft: item.hasDraft ?? false,
    claimedByMe: item.claimedByMe ?? false,
    claimedBySomeoneElse: item.claimedBySomeoneElse ?? false,
    claimExpiresAt: item.claimExpiresAt ?? null,
  }));
  return { items, totalCount: response.totalCount ?? items.length };
}

export async function tutorClaimSession(sessionId: string): Promise<void> {
  await apiRequest<void>(
    `/v1/expert/speaking/queue/${encodeURIComponent(sessionId)}/claim`,
    { method: 'POST', body: '{}' },
    { acceptedStatuses: [204] },
  );
}

export async function tutorReleaseSession(sessionId: string): Promise<void> {
  await apiRequest<void>(
    `/v1/expert/speaking/queue/${encodeURIComponent(sessionId)}/release`,
    { method: 'POST', body: '{}' },
  );
}

// ─────────────────────────────────────────────────────────────────────────────
// Tutor — draft + submit
// ─────────────────────────────────────────────────────────────────────────────

export async function tutorCreateDraft(
  sessionId: string,
  body: CreateTutorDraftInput,
): Promise<TutorDraftMutationResult> {
  const created = await apiRequest<{ id: string }>(
    `/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/tutor-assessment`,
    { method: 'POST', body: JSON.stringify(body) },
  );
  return { assessmentId: created.id };
}

export async function tutorUpdateDraft(
  sessionId: string,
  assessmentId: string,
  body: UpdateTutorDraftInput,
): Promise<void> {
  await apiRequest<void>(
    `/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/tutor-assessments/${encodeURIComponent(assessmentId)}`,
    { method: 'PATCH', body: JSON.stringify(body) },
    { acceptedStatuses: [204] },
  );
}

export async function tutorSubmitAssessment(
  sessionId: string,
  assessmentId: string,
  body: SubmitTutorAssessmentInput,
): Promise<TutorAssessment> {
  return apiRequest<TutorAssessment>(
    `/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/tutor-assessments/${encodeURIComponent(assessmentId)}/submit`,
    { method: 'POST', body: JSON.stringify(body) },
  );
}

// ─────────────────────────────────────────────────────────────────────────────
// Tutor — timestamped comments
// ─────────────────────────────────────────────────────────────────────────────

export async function tutorAddTimestampedComment(
  sessionId: string,
  body: TimestampedCommentInput,
): Promise<TimestampedComment> {
  const created = await apiRequest<{ id: string }>(
    `/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/comments`,
    { method: 'POST', body: JSON.stringify(body) },
  );

  return {
    commentId: created.id,
    tutorId: '',
    segmentStartMs: body.startMs,
    segmentEndMs: body.endMs,
    criterion: body.criterionCode,
    severity: body.severity,
    body: body.bodyMarkdown,
    createdAt: new Date().toISOString(),
  };
}

// ─────────────────────────────────────────────────────────────────────────────
// Helpers — agreement band → tone for the divergence banner
// ─────────────────────────────────────────────────────────────────────────────

export function agreementBandTone(band: AgreementBand): 'success' | 'warning' | 'danger' {
  switch (band) {
    case 'close':
      return 'success';
    case 'moderate':
      return 'warning';
    case 'wide':
    default:
      return 'danger';
  }
}

export function readinessBandLabel(band: string): string {
  switch (band) {
    case 'not_ready':
      return 'Not yet ready';
    case 'developing':
      return 'Developing';
    case 'borderline':
      return 'Borderline';
    case 'on_track':
      return 'On track';
    case 'exam_ready':
      return 'Exam ready';
    case 'strong':
      return 'Strong';
    case 'exceeds':
      return 'Exceeds expectations';
    default:
      return band ? band.replace(/_/g, ' ') : 'Unknown';
  }
}

// ─────────────────────────────────────────────────────────────────────────────
// Double-marking + senior moderation (§15.4 / §15.5)
//   GET  /v1/expert/speaking/moderation/queue?professionId=
//   GET  /v1/expert/speaking/sessions/{id}/moderation
//   POST /v1/expert/speaking/sessions/{id}/moderation/open
//   POST /v1/expert/speaking/sessions/{id}/moderation/second-mark
//   POST /v1/expert/speaking/sessions/{id}/moderation/finalize
// ─────────────────────────────────────────────────────────────────────────────

export type SpeakingModerationStatus =
  | 'pending_second'
  | 'pending_moderation'
  | 'finalized'
  | 'reattempt_requested';

export type SpeakingModerationReason = 'tutor_request' | 'wide_divergence' | 'dispute';

export interface SpeakingCriterionScorePayload {
  intelligibility: number;
  fluency: number;
  appropriateness: number;
  grammarExpression: number;
  relationshipBuilding: number;
  patientPerspective: number;
  structure: number;
  informationGathering: number;
  informationGiving: number;
  estimatedScaledScore: number;
}

export interface SpeakingModerationCase {
  id: string;
  sessionId: string;
  reason: SpeakingModerationReason;
  status: SpeakingModerationStatus;
  firstMarkerId?: string | null;
  firstAssessmentId?: string | null;
  firstScore?: SpeakingCriterionScorePayload | null;
  secondMarkerId?: string | null;
  secondAssessmentId?: string | null;
  secondScore?: SpeakingCriterionScorePayload | null;
  moderatorId?: string | null;
  finalAssessmentId?: string | null;
  finalScore?: SpeakingCriterionScorePayload | null;
  variancePoints?: number | null;
  varianceReason?: string | null;
  finalDecisionNote?: string | null;
  requestReattempt: boolean;
  createdAt: string;
  updatedAt: string;
}

export interface SpeakingModerationQueueItem {
  caseId: string;
  sessionId: string;
  professionId: string;
  reason: SpeakingModerationReason;
  status: SpeakingModerationStatus;
  variancePoints?: number | null;
  needsSecondMark: boolean;
  needsModeration: boolean;
  createdAt: string;
  updatedAt: string;
}

/** The nine criterion scores plus optional narrative feedback submitted by a marker. */
export interface SpeakingMarkInput {
  intelligibility: number;
  fluency: number;
  appropriateness: number;
  grammarExpression: number;
  relationshipBuilding: number;
  patientPerspective: number;
  structure: number;
  informationGathering: number;
  informationGiving: number;
  overallFeedbackMarkdown?: string;
  strengths?: string[];
  improvements?: string[];
  recommendedDrills?: string[];
}

export interface SpeakingModerationFinalizeInput {
  intelligibility?: number;
  fluency?: number;
  appropriateness?: number;
  grammarExpression?: number;
  relationshipBuilding?: number;
  patientPerspective?: number;
  structure?: number;
  informationGathering?: number;
  informationGiving?: number;
  overallFeedbackMarkdown?: string;
  decisionNote?: string;
  requestReattempt: boolean;
}

export async function moderationListQueue(professionId?: string): Promise<SpeakingModerationQueueItem[]> {
  const qs = professionId ? `?professionId=${encodeURIComponent(professionId)}` : '';
  const res = await apiRequest<{ items: SpeakingModerationQueueItem[] }>(
    `/v1/expert/speaking/moderation/queue${qs}`,
  );
  return res.items ?? [];
}

export async function moderationGetCase(sessionId: string): Promise<SpeakingModerationCase | null> {
  return apiRequest<SpeakingModerationCase | null>(
    `/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/moderation`,
    undefined,
    { acceptedStatuses: [404] },
  );
}

export async function moderationOpenCase(
  sessionId: string,
  reason?: SpeakingModerationReason,
): Promise<SpeakingModerationCase> {
  return apiRequest<SpeakingModerationCase>(
    `/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/moderation/open`,
    { method: 'POST', body: JSON.stringify({ reason: reason ?? null }) },
  );
}

export async function moderationSubmitSecondMark(
  sessionId: string,
  body: SpeakingMarkInput,
): Promise<SpeakingModerationCase> {
  return apiRequest<SpeakingModerationCase>(
    `/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/moderation/second-mark`,
    { method: 'POST', body: JSON.stringify(body) },
  );
}

export async function moderationFinalize(
  sessionId: string,
  body: SpeakingModerationFinalizeInput,
): Promise<SpeakingModerationCase> {
  return apiRequest<SpeakingModerationCase>(
    `/v1/expert/speaking/sessions/${encodeURIComponent(sessionId)}/moderation/finalize`,
    { method: 'POST', body: JSON.stringify(body) },
  );
}

export function moderationStatusLabel(status: SpeakingModerationStatus): string {
  switch (status) {
    case 'pending_second':
      return 'Awaiting second marker';
    case 'pending_moderation':
      return 'Awaiting senior moderation';
    case 'finalized':
      return 'Finalised';
    case 'reattempt_requested':
      return 'Reattempt requested';
    default:
      return status;
  }
}

