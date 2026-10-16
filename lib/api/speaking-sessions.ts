/**
 * Typed API client for the OET Speaking session lifecycle (Phase 2).
 *
 * Backed by `SpeakingSessionEndpoints.cs` (created in parallel by the
 * P2 agent — see plan section C.2). The endpoints surfaced here are:
 *
 *   POST   /v1/speaking/sessions
 *   GET    /v1/speaking/sessions/{id}
 *   POST   /v1/speaking/sessions/{id}/start-roleplay
 *   POST   /v1/speaking/sessions/{id}/end
 *   POST   /v1/speaking/sessions/{id}/consent
 *   POST   /v1/speaking/sessions/{id}/ai-assess            (AI scoring trigger)
 *   GET    /v1/speaking/sessions/{id}/ai-assessment        (latest AI scoring)
 *   GET    /v1/speaking/sessions/{id}/transcript           (LearnerSpeakingTranscript)
 *
 * Wraps the shared `apiClient` from `lib/api.ts` so retry, CSRF, and
 * Authorization headers stay consistent across the codebase. Do NOT
 * fold these into `lib/api.ts` — that file is owned by the core team
 * and edits there would conflict with parallel work.
 */
import { ApiError, apiClient } from '@/lib/api';
import type {
  RolePlayCardLearnerDetail,
  ResistanceLevelCode,
} from '@/lib/api/speaking-role-play-cards';
import type { SpeakingInputKind } from '@/lib/speaking/input-kind';
import type { SpeakingLiveAdmission } from '@/lib/api/speaking-admission';

// ─────────────────────────────────────────────────────────────────────────────
// Enums
// ─────────────────────────────────────────────────────────────────────────────

export type SpeakingSessionMode = 'ai_self_practice' | 'ai_exam' | 'live_tutor';

export type SpeakingSessionState =
  | 'PrepInProgress'
  | 'RolePlayInProgress'
  | 'PendingAssessment'
  | 'Scored'
  | 'Reviewed'
  | 'Cancelled'
  | 'Failed';

export type SpeakingAiAssessmentStatus =
  | 'Pending'
  | 'Processing'
  | 'Completed'
  | 'Failed';

// ─────────────────────────────────────────────────────────────────────────────
// Request / response DTOs (mirror SpeakingSessionContracts.cs)
// ─────────────────────────────────────────────────────────────────────────────

export interface CreateSpeakingSessionInput {
  rolePlayCardId: string;
  mode: SpeakingSessionMode;
  /** Required when `mode === 'ai_exam'` and the session is part of a full mock. */
  mockSetId?: string | null;
  /** Required when `mode === 'live_tutor'` and the session is launched from a booking. */
  bookingId?: string | null;
  consentVersion: string;
}

export interface SpeakingSessionTimingDetail {
  sessionId: string;
  state: SpeakingSessionState | string;
  mode: SpeakingSessionMode | string;
  prepStartedAt: string;
  prepEndsAt: string;
  /** Set on create; the read endpoint may omit it or send null. */
  rolePlayEndsAt?: string | null;
  rolePlayStartedAt: string | null;
  endedAt: string | null;
  /** WS4 (§14.2) — stamped once the learner submits the role-play for marking. */
  submittedAt: string | null;
  consentVersion: string;
  card: RolePlayCardLearnerDetail;
  /** True only when a live voice provider is configured AND probe-verified. False = recorder fallback. */
  liveVoiceAvailable: boolean;
  /** Server-decided: this session is the learner's designated free sample. */
  isFreeSample: boolean;
  /** Recording/AI-processing consent was recorded for this session (before any timer). */
  consentAccepted: boolean;
}

export interface SpeakingSessionDetail extends SpeakingSessionTimingDetail {
  /** Available when AI scoring is complete; null otherwise. */
  aiAssessmentStatus: SpeakingAiAssessmentStatus | string | null;
  liveRoomId: string | null;
  mockSetId: string | null;
  bookingId: string | null;
  /** Wallet copy after a real debit at finish-warmup. */
  feedbackMessage?: string | null;
  /**
   * Present only while the live AI session cap is full and this practice card is waiting in the line: the
   * session stays in warm-up, nothing is held or timed, and the page repeats `finish-warmup` until a place is free.
   */
  admission?: SpeakingLiveAdmission | null;
}

export interface CriterionScore {
  /** Stable criterion code, e.g. `intelligibility`, `relationshipBuilding`. */
  code: string;
  /** Localised label for display. */
  label: string;
  /** Band score on the OET Speaking scale (typically 0-6 or 0-7). */
  score: number;
  /** Optional 1-2 sentence rationale from the AI. */
  rationale: string | null;
}

export interface AiAssessmentDetail {
  sessionId: string;
  status: SpeakingAiAssessmentStatus | string;
  overallBand: number | null;
  criteria: CriterionScore[];
  resistanceLevelInferred: ResistanceLevelCode | string | null;
  summary: string | null;
  failureReason: string | null;
  startedAt: string | null;
  completedAt: string | null;
  modelVersion: string | null;
  disclaimer: string;
}

export interface TranscriptSegment {
  /** Stable ordering index. */
  index: number;
  /** Either `candidate` or `interlocutor` (AI partner OR tutor). */
  speaker: 'candidate' | 'interlocutor' | string;
  startSeconds: number;
  endSeconds: number;
  text: string;
}

export interface TranscriptDetail {
  sessionId: string;
  transcriptVersion: string;
  generatedAt: string;
  segments: TranscriptSegment[];
}

export interface ConsentAckResponse {
  consentVersion: string;
  acceptedAt: string;
}

// ─────────────────────────────────────────────────────────────────────────────
// API functions
// ─────────────────────────────────────────────────────────────────────────────

export async function createSpeakingSession(
  body: CreateSpeakingSessionInput,
): Promise<SpeakingSessionTimingDetail> {
  return apiClient.post<SpeakingSessionTimingDetail>('/v1/speaking/sessions', body);
}

export async function getSpeakingSession(sessionId: string): Promise<SpeakingSessionDetail> {
  return apiClient.get<SpeakingSessionDetail>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}`,
  );
}

/**
 * WS1 — the authoritative server-computed session clock. The client
 * NEVER trusts its own countdown; it polls this endpoint (and re-polls on
 * reconnect) so prep/role-play timing cannot be gamed by a skewed or
 * paused client clock. `secondsRemaining` is null for untimed stages
 * (warmup/finished). `stage` is one of warmup | prep | active | finished
 * | cancelled | expired.
 */
export type SpeakingClockStage =
  | 'warmup'
  | 'prep'
  | 'active'
  | 'finished'
  | 'cancelled'
  | 'expired';

export interface SpeakingSessionClock {
  stage: SpeakingClockStage;
  roleplayIndex: number;
  serverNow: string;
  stageStartedAt: string | null;
  stageEndsAt: string | null;
  secondsRemaining: number | null;
  expired: boolean;
  canAdvanceTo: string[];
  /** ISO time the server force-ends an active role-play (deadline plus grace). Absent on an older server. */
  hardStopAt?: string | null;
}

export interface SpeakingTranscriptionStatus {
  speakingSessionId: string;
  state: string;
  statusReasonCode: string;
  statusMessage: string;
  retryable: boolean;
  retryCount: number;
  queuedAt: string | null;
  completedAt: string | null;
  latestTranscriptId: string | null;
  provider: string | null;
  language: string | null;
  wordCount: number | null;
  meanConfidence: number | null;
}

export interface SpeakingTranscriptSegment {
  speaker: 'candidate' | 'interlocutor' | 'system' | string;
  startMs: number;
  endMs: number;
  text: string;
  confidence?: number;
  words?: SpeakingTranscriptWord[];
}

export interface SpeakingTranscriptWord {
  word: string;
  startMs: number;
  endMs: number;
  confidence: number;
}

export interface SpeakingTranscriptPayload {
  id: string;
  provider: string;
  language: string;
  segments: SpeakingTranscriptSegment[];
  wordCount: number;
  meanConfidence: number;
  generatedAt: string;
}

export interface SpeakingTranscriptResponse {
  speakingSessionId: string;
  status: SpeakingTranscriptionStatus;
  transcript: SpeakingTranscriptPayload | null;
}

export async function getSpeakingSessionClock(
  sessionId: string,
): Promise<SpeakingSessionClock> {
  return apiClient.get<SpeakingSessionClock>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/clock`,
  );
}

export async function getSpeakingSessionTranscript(
  sessionId: string,
): Promise<SpeakingTranscriptResponse> {
  return apiClient.get<SpeakingTranscriptResponse>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/transcript`,
  );
}

/** WS1 / §22.5 — flag a technical issue on the session (never affects scoring). */
export async function reportSpeakingTechnicalIssue(
  sessionId: string,
  note?: string,
): Promise<SpeakingSessionDetail> {
  return apiClient.post<SpeakingSessionDetail>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/technical-issue`,
    { note: note ?? null },
  );
}

export async function startRolePlay(sessionId: string): Promise<SpeakingSessionDetail> {
  return apiClient.post<SpeakingSessionDetail>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/start-roleplay`,
    {},
  );
}

/** Phase 3 P3.4 — mark warm-up as started. */
export async function startSpeakingWarmup(sessionId: string): Promise<SpeakingSessionDetail> {
  return apiClient.post<SpeakingSessionDetail>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/start-warmup`,
    {},
  );
}

/** Phase 3 P3.4 — finish warm-up and transition to prep. */
export async function finishSpeakingWarmup(sessionId: string): Promise<SpeakingSessionDetail> {
  return apiClient.post<SpeakingSessionDetail>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/finish-warmup`,
    {},
  );
}

/**
 * Leave the live AI session admission line: releases this card's waiting place at once so it stops counting towards
 * the positions of everyone behind it. The card stays in warm-up. A no-op when the card is not waiting.
 */
export async function leaveSpeakingSessionQueue(sessionId: string): Promise<void> {
  return apiClient.post<void>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/leave-queue`,
    {},
  );
}

/** The candidate's own "End session" for a standalone practice card: abandons it for good and frees the live place. */
export async function abandonSpeakingSession(sessionId: string): Promise<SpeakingSessionDetail> {
  return apiClient.post<SpeakingSessionDetail>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/abandon`,
    {},
  );
}

export async function endSpeakingSession(sessionId: string): Promise<SpeakingSessionDetail> {
  return apiClient.post<SpeakingSessionDetail>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/end`,
    {},
  );
}

/**
 * WS4 (§14.2) — submit the finished role-play for marking. The backend
 * enforces the recording gate: the session must be finished and have
 * assessable role-play evidence (a recording or non-empty transcript)
 * before `submittedAt` is stamped. Idempotent.
 */
export async function submitSpeakingSessionForMarking(
  sessionId: string,
): Promise<SpeakingSessionDetail> {
  return apiClient.post<SpeakingSessionDetail>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/submit`,
    {},
  );
}

export async function recordConsent(
  sessionId: string,
  consentVersion: string,
): Promise<ConsentAckResponse> {
  return apiClient.post<ConsentAckResponse>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/consent`,
    { consentVersion },
  );
}

/**
 * Recorder fallback (`liveVoiceAvailable=false`): upload the finished
 * recording. Must succeed BEFORE `/end` → `/submit` → `/ai-assess`.
 * Idempotent: a repeat upload returns 409 `recording_already_received`,
 * the ONLY 409 the client treats as success. Any other refusal (upload
 * window closed, consent, session state) rejects with the ApiError.
 */
export async function uploadSpeakingSessionRecording(
  sessionId: string,
  audio: Blob,
  durationSeconds?: number,
): Promise<void> {
  const form = new FormData();
  const extension = audio.type.includes('mp4') ? 'm4a' : audio.type.includes('ogg') ? 'ogg' : 'webm';
  form.append('audio', audio, `speaking-${sessionId}.${extension}`);
  if (durationSeconds && durationSeconds > 0) {
    form.append('durationSeconds', String(Math.round(durationSeconds)));
  }
  try {
    await apiClient.request(
      `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/recording`,
      { method: 'POST', body: form },
      { json: false, timeoutMs: 120_000 },
    );
  } catch (caught) {
    if (caught instanceof ApiError && caught.status === 409 && caught.code === 'recording_already_received') return;
    throw caught;
  }
}

export type SpeakingAssessmentState = 'processing' | 'completed' | 'failed';

export interface SpeakingSessionResultsStatus {
  assessmentState: SpeakingAssessmentState | string;
  retryable: boolean;
  failureReason: string | null;
  /** True when the session is scored by the v1.1 simulation assessor (its report endpoints exist). */
  usesV11?: boolean;
  /**
   * What the learner handed in: a live-conversation transcript or an audio recording.
   * null (or absent, on an older server) = nothing received yet; the pages then use neutral wording.
   */
  inputKind?: SpeakingInputKind | null;
}

/** Grading state for the results page. Resolves null on 404 (nothing submitted yet). */
export async function getSpeakingSessionResults(
  sessionId: string,
): Promise<SpeakingSessionResultsStatus | null> {
  return apiClient.request<SpeakingSessionResultsStatus | null>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/results`,
    { method: 'GET' },
    { acceptedStatuses: [404] },
  );
}

/**
 * Kicks off AI scoring for a completed session. Idempotent — calling
 * twice returns the existing assessment (or the in-flight job).
 */
export async function runAiAssessment(sessionId: string): Promise<AiAssessmentDetail> {
  // Grading runs for minutes and keeps going server-side after the browser's
  // timeout, so a client retry only trips the rate limit (429).
  return apiClient.request<AiAssessmentDetail>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/ai-assess`,
    { method: 'POST', body: '{}' },
    { maxRetries: 0 },
  );
}

export async function getAiAssessment(sessionId: string): Promise<AiAssessmentDetail | null> {
  return apiClient.request<AiAssessmentDetail | null>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/ai-assessment`,
    { method: 'GET' },
    { acceptedStatuses: [404] },
  );
}

export async function getTranscript(sessionId: string): Promise<TranscriptDetail | null> {
  return apiClient.request<TranscriptDetail | null>(
    `/v1/speaking/sessions/${encodeURIComponent(sessionId)}/transcript`,
    { method: 'GET' },
    { acceptedStatuses: [404] },
  );
}
