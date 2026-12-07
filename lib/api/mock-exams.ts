/**
 * Mock Examination Centre, candidate side. Types mirror the anonymous objects in
 * backend/src/OetLearner.Api/Services/MockExams/MockExamService*.cs and the routes in Endpoints/MockExamEndpoints.cs.
 */
import { apiBlobRequest, apiRequest } from './client';

const BASE = '/v1/mock-exams';
const NO_RETRY = { maxRetries: 0 } as const;

export type MockExamEntitlementKind = 'full_mock' | 'writing_personal' | 'speaking_mentor';
export type MockExamWritingRoute = 'standard' | 'personal';
export type MockExamSpeakingRoute = 'virtual' | 'mentor';
export type MockExamComponent = 'listening' | 'reading' | 'writing' | 'speaking';
export type MockExamSittingState =
  | 'selected' | 'in_progress' | 'awaiting_speaking' | 'awaiting_results' | 'published' | 'incomplete' | 'invalidated' | 'cancelled';
export type MockExamSectionState = 'locked' | 'ready' | 'in_progress' | 'assessing' | 'scored' | 'forfeited' | 'not_completed';

export interface MockExamStatus {
  releaseMode: 'coming_soon' | 'staff_only' | 'public';
  comingSoon: boolean;
  available: boolean;
}

export interface MockExamBalance {
  kind: MockExamEntitlementKind;
  available: number;
  inUse: number;
  granted: number;
  nextExpiry: string | null;
}

export interface MockExamPolicy {
  version: string;
  warning: string;
  rescheduleLimit: number;
  rescheduleMinNoticeHours: number;
  noShowPolicy: string;
  sla: { standardWritingMinutes: number; personalWritingHours: number; virtualSpeakingMinutes: number; mentorSpeakingMinutes: number };
}

export interface MockExamProduct {
  code: string;
  name: string;
  description: string | null;
  price: number;
  currency: string;
  originalPrice: number | null;
  fullMocks: number;
  writingPersonal: number;
  speakingMentor: number;
  validityDays: number;
  professions: string[];
  kind: 'bundle' | 'upgrade';
  eligible: boolean;
  maxQuantity: number | null;
}

export interface MockExamCatalogue {
  profession: string | null;
  computerBasedOnly: boolean;
  acknowledgedAt: string | null;
  acknowledgementVersion: string;
  purchasableFullMocks: number;
  balances: MockExamBalance[];
  products: MockExamProduct[];
  policy: MockExamPolicy;
}

export interface MockExamFeedback {
  written: string | null;
  hasVoice: boolean;
  hasDocument: boolean;
  criteria: Record<string, number>;
  assessmentId: string;
}

export interface MockExamSection {
  component: MockExamComponent;
  order: number;
  route: string;
  state: MockExamSectionState;
  startedAt: string | null;
  deadlineAt: string | null;
  submittedAt: string | null;
  assessmentDueAt: string | null;
  overdue: boolean;
  scaledScore: number | null;
  grade: string | null;
  rawScore: number | null;
  rawMax: number | null;
  scoreReleased: boolean;
  notCompletedReason: string | null;
  feedback: MockExamFeedback | null;
  writingSubmissionId: string | null;
}

export interface MockExamBooking {
  id: string;
  status: string;
  startUtc: string;
  endUtc: string;
  timezone: string | null;
  mentor: string | null;
  rescheduleCount: number;
  rescheduleLimit: number;
  canReschedule: boolean;
  rescheduleDeadline: string;
  joinOpen: boolean;
  joinUrl: string | null;
  meetingReady: boolean;
  policyVersion: string | null;
  policyAcceptedAt: string | null;
}

export interface MockExamSkillScore { raw?: number | null; scaled: number | null; grade: string | null }

export interface MockExamResult {
  sittingId: string;
  reference: string;
  status: 'complete' | 'incomplete' | 'partial';
  profession: string | null;
  completedAt: string | null;
  publishedAt: string | null;
  writingRoute: string;
  speakingRoute: string;
  speakingStatus: 'completed' | 'not_completed_forfeited' | 'not_completed' | string;
  listening: MockExamSkillScore;
  reading: MockExamSkillScore;
  writing: MockExamSkillScore;
  speaking: MockExamSkillScore;
  isFullStatement: boolean;
  label: string;
}

export interface MockExamSitting {
  id: string;
  reference: string;
  state: MockExamSittingState;
  profession: string | null;
  writingRoute: MockExamWritingRoute;
  speakingRoute: MockExamSpeakingRoute;
  createdAt: string;
  startBy: string | null;
  equipmentCheckedAt: string | null;
  startedAt: string | null;
  lrwCompletedAt: string | null;
  completedAt: string | null;
  invalidated: boolean;
  invalidationNote: string | null;
  serverNow: string;
  sections: MockExamSection[];
  booking: MockExamBooking | null;
  result: MockExamResult | null;
}

export interface MockExamTargets {
  targetListeningScore: number | null;
  targetReadingScore: number | null;
  targetWritingScore: number | null;
  targetSpeakingScore: number | null;
  targetCountry: string | null;
}

export interface MockExamDashboard {
  serverNow: string;
  balances: MockExamBalance[];
  sittings: MockExamSitting[];
  history: MockExamResult[];
  targets: MockExamTargets | null;
  policy: MockExamPolicy;
}

export interface MockExamWritingTask {
  title: string;
  letterType: string | null;
  writerRole: string | null;
  todayDate: string | null;
  recipient: string | null;
  taskPrompt: string | null;
  wordGuideMin: number | null;
  wordGuideMax: number | null;
  caseNotes: string[];
}

export interface MockExamWriting {
  sittingId: string;
  reference: string;
  route: MockExamWritingRoute;
  state: MockExamSectionState;
  startedAt: string | null;
  readingEndsAt: string | null;
  deadlineAt: string | null;
  serverNow: string;
  readingSeconds: number;
  writingSeconds: number;
  text: string | null;
  revision: number;
  savedAt: string | null;
  submittedAt: string | null;
  task: MockExamWritingTask | null;
}

export interface MockExamWritingSaved { revision: number; savedAt: string; serverNow: string; deadlineAt: string | null }

export interface MockExamWritingReview {
  title: string | null;
  taskPrompt: string | null;
  caseNotes: string[];
  letter: string | null;
  modelAnswer: string | null;
  writingSubmissionId: string | null;
}

export interface MockExamSlot { mentorId: string; mentor: string; startUtc: string; endUtc: string }

export interface MockExamSlots {
  earliestUtc: string;
  timezone: string | null;
  sessionMinutes: number;
  slots: MockExamSlot[];
  policy: MockExamPolicy;
  currentBookingId: string | null;
}

export interface MockExamResultDetail {
  result: MockExamResult;
  sitting: MockExamSitting;
  history: MockExamResult[];
  targets: MockExamTargets | null;
}

export interface MockExamEquipmentCheck {
  audioPlayed: boolean;
  headphonesConfirmed: boolean;
  microphoneWorking: boolean;
  screenSizeOk: boolean;
  connectionOk: boolean;
  userAgent: string | null;
  screenWidth: number | null;
  screenHeight: number | null;
}

const post = <T>(path: string, body?: unknown) =>
  apiRequest<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) }, NO_RETRY);
const sitting = (id: string) => `${BASE}/sittings/${encodeURIComponent(id)}`;

export const fetchMockExamStatus = () => apiRequest<MockExamStatus>(`${BASE}/status`);
export const fetchMockExamCatalogue = () => apiRequest<MockExamCatalogue>(`${BASE}/catalogue`);
export const acknowledgeMockExamComputerBased = () =>
  post<{ acknowledged: boolean; acknowledgedAt: string; version: string }>(`${BASE}/acknowledge-computer-based`);
export const fetchMockExamDashboard = () => apiRequest<MockExamDashboard>(`${BASE}/dashboard`);
export const fetchMockExamPolicy = () => apiRequest<MockExamPolicy>(`${BASE}/policy`);

export const createMockExamSitting = (writingRoute: MockExamWritingRoute, speakingRoute: MockExamSpeakingRoute, timezone: string) =>
  post<MockExamSitting>(`${BASE}/sittings`, { writingRoute, speakingRoute, timezone });
export const fetchMockExamSitting = (id: string) => apiRequest<MockExamSitting>(sitting(id));
export const changeMockExamRoutes = (id: string, writingRoute: MockExamWritingRoute, speakingRoute: MockExamSpeakingRoute) =>
  apiRequest<MockExamSitting>(`${sitting(id)}/routes`, { method: 'PUT', body: JSON.stringify({ writingRoute, speakingRoute }) }, NO_RETRY);
export const cancelMockExamSitting = (id: string) => post<{ cancelled: boolean }>(`${sitting(id)}/cancel`);
export const recordMockExamEquipmentCheck = (id: string, check: MockExamEquipmentCheck) =>
  post<{ passed: boolean; checkedAt: string }>(`${sitting(id)}/equipment-check`, check);
export const startMockExamSitting = (id: string) => post<MockExamSitting>(`${sitting(id)}/start`);
export const launchMockExamComponent = (id: string, component: 'listening' | 'reading') =>
  post<{ launchRoute: string }>(`${sitting(id)}/launch/${component}`);

export const fetchMockExamWriting = (id: string) => apiRequest<MockExamWriting>(`${sitting(id)}/writing`);
export const startMockExamWriting = (id: string) => post<MockExamWriting>(`${sitting(id)}/writing/start`);
export const saveMockExamWriting = (id: string, text: string, baseRevision: number) =>
  apiRequest<MockExamWritingSaved>(`${sitting(id)}/writing`, { method: 'PUT', body: JSON.stringify({ text, baseRevision }) }, NO_RETRY);
export const submitMockExamWriting = (id: string, text: string, baseRevision: number, trigger: 'candidate' | 'timer_expired') =>
  post<MockExamWriting>(`${sitting(id)}/writing/submit`, { text, baseRevision, trigger });
export const fetchMockExamWritingReview = (id: string) => apiRequest<MockExamWritingReview>(`${sitting(id)}/writing/review`);

export const startMockExamVirtualSpeaking = (id: string) =>
  post<{ examId: string; launchRoute: string }>(`${sitting(id)}/speaking/virtual/start`);
export const fetchMockExamSlots = (id: string) => apiRequest<MockExamSlots>(`${sitting(id)}/speaking/slots`);
export const bookMockExamMentor = (id: string, slot: MockExamSlot, policyVersion: string, timezone: string, reschedule = false) =>
  post<MockExamSitting>(`${sitting(id)}/speaking/${reschedule ? 'reschedule' : 'book'}`, {
    mentorId: slot.mentorId, startUtc: slot.startUtc, acceptPolicy: true, policyVersion, timezone,
  });
export const forfeitMockExamSpeaking = (id: string, policyVersion: string) =>
  post<MockExamSitting>(`${sitting(id)}/speaking/forfeit`, { acceptWarning: true, confirm: 'FORFEIT', policyVersion });

export const fetchMockExamResult = (id: string) => apiRequest<MockExamResultDetail>(`${sitting(id)}/result`);
export const fetchMockExamResultPdf = (id: string) => apiBlobRequest(`${sitting(id)}/result/pdf`);
export const fetchMockExamAssessmentFile = (assessmentId: string, kind: 'voice' | 'document') =>
  apiBlobRequest(`${BASE}/assessments/${encodeURIComponent(assessmentId)}/files/${kind}`);
