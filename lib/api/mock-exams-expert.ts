/**
 * Mock Examination Centre (owner brief v1.0, 7 Dec 2026): the mentor (expert) console calls, plus the assessment calls
 * shared by the mentor console and the admin hub. Shapes mirror backend/src/OetLearner.Api/Services/MockExams/
 * MockExamService.Mentors.cs, .Speaking.cs and .Assessments.cs (camelCase of the C# names). The assessment helpers take
 * the base path because both consoles expose the same routes: '/v1/expert/mock-exams' or '/v1/admin/mock-exams'.
 */
import { apiBlobRequest, apiRequest } from './client';

const EXPERT = '/v1/expert/mock-exams';
const enc = encodeURIComponent;
const send = (method: string, body?: unknown): RequestInit => ({ method, body: body === undefined ? undefined : JSON.stringify(body) });

// ── Mentor profile and availability ─────────────────────────────────────────────────────────────

export interface MockExamAvailabilityRule {
  id: string;
  /** 0 = Sunday .. 6 = Saturday. */
  dayOfWeek: number;
  startTime: string;
  endTime: string;
  effectiveFrom: string | null;
  effectiveTo: string | null;
}

export interface MockExamAvailabilityOverride {
  id: string;
  date: string;
  type: 'blocked' | 'extra';
  startTime: string | null;
  endTime: string | null;
  reason: string | null;
}

export interface MockExamAvailability {
  mentorId: string;
  timezone: string;
  sharedWithPrivateSpeaking: boolean;
  rules: MockExamAvailabilityRule[];
  overrides: MockExamAvailabilityOverride[];
}

export interface MockExamMentorSelf {
  id: string;
  displayName: string;
  isActive: boolean;
  professions: string[];
  availability: MockExamAvailability;
}

export interface MockExamAvailabilityRuleRequest {
  dayOfWeek: number;
  startTime: string;
  endTime: string;
  effectiveFrom: string | null;
  effectiveTo: string | null;
}

export interface MockExamAvailabilityOverrideRequest {
  date: string;
  type: 'blocked' | 'extra';
  /** Both null on a blocked override = the whole day. */
  startTime: string | null;
  endTime: string | null;
  reason: string | null;
}

/** 404 `mock_exam_not_a_mentor` when this expert is not set up as a Mock Speaking mentor. */
export function fetchMockExamMentorSelf() {
  return apiRequest<MockExamMentorSelf>(`${EXPERT}/me`);
}

export function setMockExamMentorProfessions(professions: string[]) {
  return apiRequest<MockExamMentorSelf>(`${EXPERT}/me/professions`, send('PUT', { professions }));
}

export function setMockExamMentorTimezone(timezone: string) {
  return apiRequest<MockExamAvailability>(`${EXPERT}/me/timezone`, send('PUT', { timezone }));
}

export function addMockExamAvailabilityRule(request: MockExamAvailabilityRuleRequest) {
  return apiRequest<MockExamAvailability>(`${EXPERT}/me/availability/rules`, send('POST', request));
}

export function deleteMockExamAvailabilityRule(ruleId: string) {
  return apiRequest<MockExamAvailability>(`${EXPERT}/me/availability/rules/${enc(ruleId)}`, send('DELETE'));
}

export function addMockExamAvailabilityOverride(request: MockExamAvailabilityOverrideRequest) {
  return apiRequest<MockExamAvailability>(`${EXPERT}/me/availability/overrides`, send('POST', request));
}

export function deleteMockExamAvailabilityOverride(overrideId: string) {
  return apiRequest<MockExamAvailability>(`${EXPERT}/me/availability/overrides/${enc(overrideId)}`, send('DELETE'));
}

// ── Appointments ─────────────────────────────────────────────────────────────────────────────────

export type MockExamBookingStatus = 'confirmed' | 'completed' | 'no_show' | 'incomplete' | 'forfeited' | 'cancelled_platform';

export interface MockExamMentorBooking {
  id: string;
  reference: string | null;
  profession: string | null;
  candidate: string;
  startUtc: string;
  endUtc: string;
  status: MockExamBookingStatus;
  /** Zoom host link: only for a confirmed appointment, from 30 minutes before the start to 30 minutes after the end. */
  hostUrl: string | null;
  meetingReady: boolean;
  zoomStatus: string | null;
  completionConfirmedAt: string | null;
  assessmentId: string | null;
  assessmentState: MockExamAssessmentState | null;
  assessmentDueAt: string | null;
}

export interface MockExamSpeakingCard {
  number: number;
  title: string;
  setting: string;
  candidateRole: string;
  interlocutorRole: string;
  patientName: string | null;
  patientAge: string | null;
  background: string;
  tasks: string[];
  prepSeconds: number;
  rolePlaySeconds: number;
  rolePlayer: { background: string; tasks: string[]; opening: string } | null;
}

export function fetchMockExamMentorBookings() {
  return apiRequest<{ serverNow: string; bookings: MockExamMentorBooking[] }>(`${EXPERT}/bookings`);
}

/** 403 `mock_exam_materials_closed` before 30 minutes ahead of the start or once the assessment is published. */
export function fetchMockExamBookingMaterials(bookingId: string) {
  return apiRequest<{ reference: string; profession: string; cards: MockExamSpeakingCard[] }>(`${EXPERT}/bookings/${enc(bookingId)}/materials`);
}

export function confirmMockExamBookingCompleted(bookingId: string) {
  return apiRequest<{ confirmed: boolean; assessmentDueAt: string }>(`${EXPERT}/bookings/${enc(bookingId)}/complete`, send('POST'), { maxRetries: 0 });
}

export function reportMockExamBookingProblem(bookingId: string, kind: 'no_show' | 'incomplete', note: string) {
  return apiRequest<{ recorded: string; policy: string }>(`${EXPERT}/bookings/${enc(bookingId)}/problem`, send('POST', { kind, note: note || null }), { maxRetries: 0 });
}

// ── Assessments (shared: base = '/v1/expert/mock-exams' or '/v1/admin/mock-exams') ─────────────

export type MockExamAssessmentState = 'pending' | 'draft' | 'published' | 'cancelled';
export type MockExamFileKind = 'voice' | 'document';

export interface MockExamAssessmentQueueItem {
  id: string;
  component: string;
  route: string;
  state: MockExamAssessmentState;
  reference: string | null;
  profession: string | null;
  sittingState: string | null;
  candidate: string;
  submittedAt: string;
  dueAt: string;
  overdue: boolean;
  minutesLeft: number;
  publishedAt: string | null;
  draftSavedAt: string | null;
}

export interface MockExamCriterionDefinition {
  key: string;
  label: string;
  max: number;
}

export interface MockExamAssessmentWriting {
  title: string | null;
  letterType: string | null;
  writerRole: string | null;
  todayDate: string | null;
  recipient: string | null;
  taskPrompt: string | null;
  wordGuideMin: number | null;
  wordGuideMax: number | null;
  caseNotes: string[];
  letter: string;
  wordCount: number;
  modelAnswer: string | null;
  submitTrigger: string | null;
}

export interface MockExamAssessmentDetail {
  id: string;
  component: string;
  route: string;
  state: MockExamAssessmentState;
  reference: string;
  profession: string;
  targetCountry: string | null;
  candidate: string | null;
  candidateTimezone: string | null;
  submittedAt: string;
  dueAt: string;
  overdue: boolean;
  criteriaDefinitions: MockExamCriterionDefinition[];
  criteria: Record<string, number>;
  scaledScore: number | null;
  grade: string | null;
  /** Speaking: the server derives the scaled score from the criteria. Writing: the assessor enters it. */
  scaledIsDerived: boolean;
  writtenFeedback: string | null;
  hasVoice: boolean;
  voiceDurationSeconds: number | null;
  hasDocument: boolean;
  voiceRequired: boolean;
  draftSavedAt: string | null;
  publishedAt: string | null;
  writing: MockExamAssessmentWriting | null;
  speaking: { cards: MockExamSpeakingCard[]; bookingStartUtc: string | null; completionConfirmedAt: string | null } | null;
}

export interface MockExamAssessmentDraft {
  criteria: Record<string, number>;
  scaledScore: number | null;
  writtenFeedback: string;
}

export function fetchMockExamAssessments(base: string, options: { component?: string; includePublished?: boolean } = {}) {
  const params = new URLSearchParams();
  if (options.component) params.set('component', options.component);
  if (options.includePublished) params.set('includePublished', 'true');
  const qs = params.toString();
  return apiRequest<{ serverNow: string; items: MockExamAssessmentQueueItem[] }>(`${base}/assessments${qs ? `?${qs}` : ''}`);
}

export function fetchMockExamAssessment(base: string, id: string) {
  return apiRequest<MockExamAssessmentDetail>(`${base}/assessments/${enc(id)}`);
}

export function saveMockExamAssessmentDraft(base: string, id: string, draft: MockExamAssessmentDraft) {
  return apiRequest<MockExamAssessmentDetail>(`${base}/assessments/${enc(id)}/draft`, send('PUT', draft));
}

export function uploadMockExamAssessmentFile(base: string, id: string, kind: MockExamFileKind, file: Blob, fileName: string, durationSeconds?: number) {
  const form = new FormData();
  form.append('file', file, fileName);
  const qs = kind === 'voice' && durationSeconds && durationSeconds > 0 ? `?durationSeconds=${Math.round(durationSeconds)}` : '';
  // `json: false` is load-bearing: the default Content-Type: application/json would overwrite the multipart boundary.
  return apiRequest<MockExamAssessmentDetail>(
    `${base}/assessments/${enc(id)}/files/${kind}${qs}`,
    { method: 'POST', body: form },
    { json: false, timeoutMs: 120_000, maxRetries: 0 },
  );
}

export function removeMockExamAssessmentFile(base: string, id: string, kind: MockExamFileKind) {
  return apiRequest<MockExamAssessmentDetail>(`${base}/assessments/${enc(id)}/files/${kind}`, send('DELETE'));
}

export function publishMockExamAssessment(base: string, id: string) {
  return apiRequest<MockExamAssessmentDetail>(`${base}/assessments/${enc(id)}/publish`, send('POST'), { maxRetries: 0 });
}

export function fetchMockExamAssessmentFile(base: string, id: string, kind: MockExamFileKind) {
  return apiBlobRequest(`${base}/assessments/${enc(id)}/files/${kind}`);
}
