/**
 * Mock Examination Centre, Admin > Mock Exams (owner brief v1.0, 7 Dec 2026). Types mirror the anonymous objects of
 * backend/src/OetLearner.Api/Services/MockExams/MockExamService.*.cs (camelCase of the C# names) and the routes of
 * Endpoints/MockExamEndpoints.cs (MapAdmin). Assessment scoring itself is the shared workspace component.
 */
import { apiBlobRequest, apiRequest } from './client';

export type MockExamReleaseMode = 'coming_soon' | 'staff_only' | 'public';
export type MockExamSittingState =
  | 'selected' | 'in_progress' | 'awaiting_speaking' | 'awaiting_results' | 'published' | 'incomplete' | 'invalidated' | 'cancelled';
export type MockExamEntitlementKind = 'full_mock' | 'writing_personal' | 'speaking_mentor';
export type MockExamSetAction = 'submit_review' | 'return_draft' | 'approve' | 'publish' | 'retire';
export type MockExamProductStatus = 'draft' | 'active' | 'inactive' | 'archived';

type Tone = 'default' | 'success' | 'warning' | 'danger' | 'info';
type LabelMap = Record<string, { label: string; tone: Tone }>;

export const SITTING_STATE_LABEL: LabelMap = {
  selected: { label: 'Routes chosen', tone: 'default' },
  in_progress: { label: 'In progress', tone: 'info' },
  awaiting_speaking: { label: 'Awaiting Speaking', tone: 'warning' },
  awaiting_results: { label: 'Awaiting results', tone: 'warning' },
  published: { label: 'Published', tone: 'success' },
  incomplete: { label: 'Incomplete summary', tone: 'warning' },
  invalidated: { label: 'Invalidated', tone: 'danger' },
  cancelled: { label: 'Cancelled', tone: 'default' },
};

export const SECTION_STATE_LABEL: LabelMap = {
  locked: { label: 'Locked', tone: 'default' },
  ready: { label: 'Ready', tone: 'info' },
  in_progress: { label: 'In progress', tone: 'info' },
  assessing: { label: 'Assessing', tone: 'warning' },
  scored: { label: 'Scored', tone: 'success' },
  forfeited: { label: 'Forfeited', tone: 'danger' },
  not_completed: { label: 'Not completed', tone: 'danger' },
};

export const ASSESSMENT_STATE_LABEL: LabelMap = {
  pending: { label: 'Pending', tone: 'warning' },
  draft: { label: 'Draft saved', tone: 'info' },
  published: { label: 'Published', tone: 'success' },
  cancelled: { label: 'Cancelled', tone: 'default' },
};

export const BOOKING_STATUS_LABEL: LabelMap = {
  confirmed: { label: 'Confirmed', tone: 'info' },
  completed: { label: 'Completed', tone: 'success' },
  no_show: { label: 'No-show', tone: 'danger' },
  incomplete: { label: 'Incomplete', tone: 'danger' },
  forfeited: { label: 'Forfeited', tone: 'danger' },
  cancelled_platform: { label: 'Cancelled (platform)', tone: 'default' },
};

export const MESSAGE_STATUS_LABEL: LabelMap = {
  queued: { label: 'Queued', tone: 'info' },
  sending: { label: 'Sending', tone: 'info' },
  sent: { label: 'Sent', tone: 'success' },
  failed: { label: 'Failed', tone: 'danger' },
};

export const SET_STATUS_LABEL: LabelMap = {
  draft: { label: 'Draft', tone: 'default' },
  review: { label: 'In review', tone: 'info' },
  approved: { label: 'Approved', tone: 'warning' },
  published: { label: 'Published', tone: 'success' },
  retired: { label: 'Retired', tone: 'default' },
};

export const RELEASE_MODE_LABEL: LabelMap = {
  coming_soon: { label: 'Coming soon (closed)', tone: 'default' },
  staff_only: { label: 'Staff test accounts only', tone: 'warning' },
  public: { label: 'Public', tone: 'success' },
};

export const KIND_LABEL: Record<string, string> = {
  full_mock: 'Full Mock',
  writing_personal: 'Personal Writing upgrade',
  speaking_mentor: 'Real Speaking Mentor upgrade',
};

export const ROUTE_LABEL: Record<string, string> = {
  standard: 'Standard Writing',
  personal: 'Personal Writing (Dr Ahmed Hesham)',
  virtual: 'Live Virtual Patient',
  mentor: 'Real Speaking Mentor',
};

export function labelOf(map: LabelMap, key: string | null | undefined): { label: string; tone: Tone } {
  return (key && map[key]) || { label: key || '-', tone: 'default' };
}

// ── Shapes ─────────────────────────────────────────────────────────────────

export interface MockExamPolicy {
  version: string;
  warning: string;
  rescheduleLimit: number;
  rescheduleMinNoticeHours: number;
  noShowPolicy: string;
  sla: { standardWritingMinutes: number; personalWritingHours: number; virtualSpeakingMinutes: number; mentorSpeakingMinutes: number };
}

export interface MockExamInventory {
  unsatFullMocks: number;
  professions: Array<{ profession: string; published: number; drifted: number; inPipeline: number }>;
  sets: Array<{ id: string; code: string; version: number; title: string; status: string; contentChangedSinceApproval: boolean }>;
}

export interface MockExamOverview {
  serverNow: string;
  releaseMode: MockExamReleaseMode;
  sittings: Array<{ state: string; count: number }>;
  queue: {
    pendingHuman: number;
    overdueHuman: number;
    oldestDueAt: string | null;
    assessing: Array<{ key: string; count: number; overdue: number }>;
  };
  messages: Array<{ status: string; count: number }>;
  bookings: { upcoming: number; zoomFailures: number; awaitingCompletion: number };
  inventory: MockExamInventory;
  /** status is the raw enum (number) here; the Products tab reads the named one. */
  products: Array<{ code: string; name: string; price: number; currency: string; status: number | string }>;
  sla: MockExamPolicy;
}

export interface MockExamSittingRow {
  id: string;
  reference: string;
  state: MockExamSittingState;
  candidate: string | null;
  email: string | null;
  profession: string;
  set: string;
  writingRoute: string;
  speakingRoute: string;
  createdAt: string;
  startedAt: string | null;
  completedAt: string | null;
}

export interface MockExamSittingRecord {
  id: string;
  reference: string;
  userId: string;
  profession: string;
  targetCountry: string | null;
  setCode: string;
  setVersion: number;
  writingRoute: string;
  speakingRoute: string;
  state: MockExamSittingState;
  mockAttemptId: string | null;
  candidateTimezone: string | null;
  equipmentCheckedAt: string | null;
  startedAt: string | null;
  lrwCompletedAt: string | null;
  speakingCompletedAt: string | null;
  completedAt: string | null;
  closedAt: string | null;
  startBy: string | null;
  invalidatedAt: string | null;
  invalidatedBy: string | null;
  invalidationReason: string | null;
  restoredFromSittingId: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface MockExamSectionAdmin {
  id: string;
  component: string;
  route: string | null;
  state: string;
  contentPaperId: string | null;
  contentAttemptId: string | null;
  writingSubmissionId: string | null;
  startedAt: string | null;
  readingEndsAt: string | null;
  deadlineAt: string | null;
  submittedAt: string | null;
  submitTrigger: string | null;
  rawScore: number | null;
  rawMax: number | null;
  scaledScore: number | null;
  grade: string | null;
  scoreSource: string | null;
  scoringVersion: string | null;
  assessmentDueAt: string | null;
  scoredAt: string | null;
  failureReason: string | null;
  responseRevision: number;
  responseSavedAt: string | null;
  letterLength: number;
}

export interface MockExamBookingAdmin {
  id: string;
  status: string;
  mentorId: string;
  startUtc: string;
  endUtc: string;
  candidateTimezone: string;
  rescheduleCount: number;
  policyVersion: string;
  policyAcceptedAt: string;
  zoomStatus: string;
  zoomError: string | null;
  zoomMeetingId: string | null;
  hasJoinUrl: boolean;
  completionConfirmedAt: string | null;
  completionConfirmedBy: string | null;
  remindersSent: string;
  forfeitedAt: string | null;
  createdAt: string;
}

export interface MockExamAssessmentAdmin {
  id: string;
  component: string;
  route: string;
  state: string;
  assessorUserId: string | null;
  submittedAt: string;
  dueAt: string;
  scaledScore: number | null;
  grade: string | null;
  draftSavedAt: string | null;
  publishedAt: string | null;
  publishedBy: string | null;
  overdueEscalatedAt: string | null;
  hasVoice: boolean;
  hasDocument: boolean;
}

export interface MockExamResultRecord {
  id: string;
  reference: string;
  status: 'partial' | 'complete' | 'incomplete';
  listeningRaw: number | null;
  listeningScaled: number | null;
  listeningGrade: string | null;
  readingRaw: number | null;
  readingScaled: number | null;
  readingGrade: string | null;
  writingScaled: number | null;
  writingGrade: string | null;
  speakingScaled: number | null;
  speakingGrade: string | null;
  writingRoute: string;
  speakingRoute: string;
  speakingStatus: string | null;
  completedAt: string | null;
  publishedAt: string | null;
  emailStatus: string;
  emailSentAt: string | null;
}

export interface MockExamUse {
  id: string;
  lotId: string;
  kind: string;
  sittingId: string;
  state: string;
  reservedAt: string;
  consumedAt: string | null;
  releasedAt: string | null;
  reason: string | null;
}

/** The latest Speaking appointment as the sitting view reports it (admin view: join URL included). */
export interface MockExamViewBooking {
  id: string;
  status: string;
  startUtc: string;
  endUtc: string;
  timezone: string;
  mentor: string | null;
  rescheduleCount: number;
  rescheduleLimit: number;
  joinUrl: string | null;
  meetingReady: boolean;
}

export interface MockExamSittingDetail {
  sitting: MockExamSittingRecord;
  candidate: { id: string; displayName: string; email: string; timezone: string | null } | null;
  view: { booking: MockExamViewBooking | null; startBy: string | null };
  sections: MockExamSectionAdmin[];
  bookings: MockExamBookingAdmin[];
  assessments: MockExamAssessmentAdmin[];
  entitlementUses: MockExamUse[];
  events: Array<{ kind: string; severity: string; actorId: string | null; occurredAt: string; details: string }>;
  messages: Array<{ id: string; kind: string; status: string; toEmail: string; attempts: number; sentAt: string | null; lastError: string | null; createdAt: string }>;
  result: MockExamResultRecord | null;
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

export interface MockExamMaterials {
  reference: string;
  profession: string;
  cards: Array<{
    number: number;
    title: string | null;
    setting: string | null;
    candidateRole: string | null;
    interlocutorRole: string | null;
    patientName: string | null;
    patientAge: number | string | null;
    background: string | null;
    tasks: unknown;
    prepSeconds: number | null;
    rolePlaySeconds: number | null;
    rolePlayer: { background: string | null; tasks: unknown; opening: string | null } | null;
  }>;
}

export interface MockExamAssessmentQueueItem {
  id: string;
  component: string;
  route: string;
  state: string;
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

export interface MockExamValidationIssue { severity: 'error' | 'warning'; code: string; message: string }

/** Empty object until the server has validated the set once. */
export interface MockExamValidation {
  checkedAt?: string;
  errors?: number;
  warnings?: number;
  issues?: MockExamValidationIssue[];
  fingerprint?: string | null;
}

export interface MockExamSetSummary {
  id: string;
  code: string;
  version: number;
  title: string;
  status: string;
  professions: string[];
  scoringMappingVersion: string;
  calibrationReference: string | null;
  createdBy: string;
  createdAt: string;
  reviewedBy: string | null;
  approvedBy: string | null;
  approvedAt: string | null;
  publishedAt: string | null;
  retiredAt: string | null;
  validation: MockExamValidation | null;
}

export interface MockExamSetList { sets: Array<{ summary: MockExamSetSummary; sittings: number }>; inventory: MockExamInventory }
export interface MockExamSetDetail { summary: MockExamSetSummary; manifest: unknown; contentHash: string; mockBundleId: string | null }

export interface MockExamProduct {
  id: string;
  code: string;
  name: string;
  description: string | null;
  price: number;
  currency: string;
  originalPriceGbp: number | null;
  /** C# enum name: Draft | Active | Inactive | Archived. */
  status: string;
  displayOrder: number;
  maxQuantity: number | null;
  fullMocks: number;
  writingPersonal: number;
  speakingMentor: number;
  validityDays: number;
  professions: string[];
  orders: number;
}

export interface MockExamProducts { releaseMode: MockExamReleaseMode; products: MockExamProduct[] }

export interface MockExamProductInput {
  code: string;
  name: string;
  description: string;
  price: number;
  currency: string;
  fullMocks: number;
  writingPersonal: number;
  speakingMentor: number;
  validityDays: number;
  professions: string[];
  status: MockExamProductStatus;
  displayOrder: number;
  maxQuantity: number | null;
  originalPriceGbp: number | null;
}

export interface MockExamMentor {
  id: string;
  expertUserId: string;
  tutorProfileId: string;
  displayName: string;
  email: string | null;
  timezone: string | null;
  expertActive: boolean;
  professions: string[];
  isActive: boolean;
  upcomingBookings: number;
}

export interface MockExamMentorList { mentors: MockExamMentor[]; experts: Array<{ id: string; displayName: string; email: string }> }
export interface MockExamMentorInput { expertUserId: string; displayName: string; professions: string[]; isActive: boolean }

export interface MockExamAvailability {
  mentorId: string;
  timezone: string;
  sharedWithPrivateSpeaking: boolean;
  /** dayOfWeek: 0 = Sunday ... 6 = Saturday; times are HH:mm in the mentor's time zone. */
  rules: Array<{ id: string; dayOfWeek: number; startTime: string; endTime: string; effectiveFrom: string | null; effectiveTo: string | null }>;
  overrides: Array<{ id: string; date: string; type: 'blocked' | 'extra'; startTime: string | null; endTime: string | null; reason: string | null }>;
}

export interface MockExamRuleInput { dayOfWeek: number; startTime: string; endTime: string; effectiveFrom: string | null; effectiveTo: string | null }
export interface MockExamOverrideInput { date: string; type: 'blocked' | 'extra'; startTime: string | null; endTime: string | null; reason: string | null }

export interface MockExamCalendar {
  serverNow: string;
  bookings: Array<{ id: string; sittingId: string; mentorId: string; startUtc: string; endUtc: string; status: string; zoomStatus: string }>;
  /** Only when a profession was given. */
  slots: Array<{ mentorId: string; mentor: string; startUtc: string; endUtc: string }> | null;
}

export interface MockExamLot {
  id: string;
  kind: string;
  quantity: number;
  source: string;
  sourceReference: string;
  productCode: string | null;
  productName: string | null;
  unitPricePaid: number | null;
  currency: string | null;
  validFrom: string;
  expiresAt: string | null;
  reversedAt: string | null;
  restoredForSittingId: string | null;
  createdBy: string;
  note: string | null;
  createdAt: string;
}

export interface MockExamLedger {
  user: { id: string; displayName: string; email: string; activeProfessionId: string | null };
  acknowledgedAt: string | null;
  balances: Array<{ kind: string; granted: number; inUse: number; available: number; nextExpiry: string | null }>;
  lots: MockExamLot[];
  uses: MockExamUse[];
}

export interface MockExamGrantInput { userIdOrEmail: string; kind: MockExamEntitlementKind; quantity: number; validityDays: number | null; reason: string }

// ── Calls ──────────────────────────────────────────────────────────────────

const ADMIN = '/v1/admin/mock-exams';
const noRetry = { maxRetries: 0 } as const;
const enc = encodeURIComponent;

function query(params: Record<string, string | number | boolean | null | undefined>): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null && String(value).trim() !== '') search.set(key, String(value));
  }
  const text = search.toString();
  return text ? `?${text}` : '';
}

const send = (method: 'POST' | 'PUT' | 'DELETE', value?: unknown): RequestInit =>
  value === undefined ? { method } : { method, body: JSON.stringify(value) };

async function saveBlob(path: string, fileName: string): Promise<void> {
  const blob = await apiBlobRequest(path);
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}

/** Admin-click scoring self-check (owner addendum v1.2): mapping checks + read-only audit of published results. */
export interface MockExamScoringSelfCheck {
  passed: boolean;
  ranAt: string;
  checks: Array<{ check: string; pass: boolean; detail: string }>;
}

export const adminMockExams = {
  overview: () => apiRequest<MockExamOverview>(`${ADMIN}/overview`),
  scoringSelfCheck: () => apiRequest<MockExamScoringSelfCheck>(`${ADMIN}/scoring-self-check`, send('POST'), noRetry),

  sittings: (state?: string, q?: string) => apiRequest<MockExamSittingRow[]>(`${ADMIN}/sittings${query({ state, q })}`),
  sitting: (id: string) => apiRequest<MockExamSittingDetail>(`${ADMIN}/sittings/${enc(id)}`),
  sync: (id: string) => apiRequest<MockExamSittingDetail>(`${ADMIN}/sittings/${enc(id)}/sync`, send('POST'), noRetry),
  invalidate: (id: string, reason: string) =>
    apiRequest<{ invalidated: boolean; restored: Array<{ kind: string; quantity: number; expiresAt: string | null }> }>(
      `${ADMIN}/sittings/${enc(id)}/invalidate`, send('POST', { reason }), noRetry),
  reopenSpeaking: (id: string, reason: string) => apiRequest<{ reopened: boolean }>(`${ADMIN}/sittings/${enc(id)}/reopen-speaking`, send('POST', { reason }), noRetry),
  closeSpeaking: (id: string, reason: string) => apiRequest<{ closed: boolean }>(`${ADMIN}/sittings/${enc(id)}/close-speaking`, send('POST', { reason }), noRetry),
  retryWriting: (id: string) => apiRequest<{ queued: boolean }>(`${ADMIN}/sittings/${enc(id)}/retry-writing`, send('POST'), noRetry),
  slots: (id: string) => apiRequest<MockExamSlots>(`${ADMIN}/sittings/${enc(id)}/speaking/slots`),
  /** Platform-responsible rebook: no policy acceptance, no reschedule counted, no charge. */
  rebook: (id: string, mentorId: string, startUtc: string) =>
    apiRequest<unknown>(`${ADMIN}/sittings/${enc(id)}/speaking/rebook`, send('POST', { mentorId, startUtc, acceptPolicy: false }), noRetry),
  downloadStatement: (id: string, reference: string) => saveBlob(`${ADMIN}/sittings/${enc(id)}/statement.pdf`, `mock-statement-${reference}.pdf`),

  setMeeting: (bookingId: string, value: { joinUrl?: string; hostUrl?: string; retryAutomatic: boolean }) =>
    apiRequest<{ id: string; zoomStatus: string }>(`${ADMIN}/bookings/${enc(bookingId)}/meeting`, send('POST', value), noRetry),
  materials: (bookingId: string) => apiRequest<MockExamMaterials>(`${ADMIN}/bookings/${enc(bookingId)}/materials`),
  completeBooking: (bookingId: string) =>
    apiRequest<{ confirmed: boolean; assessmentDueAt: string }>(`${ADMIN}/bookings/${enc(bookingId)}/complete`, send('POST'), noRetry),
  reportProblem: (bookingId: string, kind: 'no_show' | 'incomplete', note: string) =>
    apiRequest<{ recorded: string; policy: string }>(`${ADMIN}/bookings/${enc(bookingId)}/problem`, send('POST', { kind, note }), noRetry),
  resendMessage: (messageId: string) => apiRequest<{ queued: boolean }>(`${ADMIN}/messages/${enc(messageId)}/resend`, send('POST'), noRetry),

  ledger: (q: string) => apiRequest<MockExamLedger>(`${ADMIN}/candidates/ledger${query({ q })}`),
  grant: (input: MockExamGrantInput) =>
    apiRequest<{ id: string; kind: string; quantity: number; expiresAt: string | null }>(`${ADMIN}/grants`, send('POST', input), noRetry),

  sets: () => apiRequest<MockExamSetList>(`${ADMIN}/sets`),
  set: (id: string) => apiRequest<MockExamSetDetail>(`${ADMIN}/sets/${enc(id)}`),
  importSet: (manifest: unknown) => apiRequest<MockExamSetDetail>(`${ADMIN}/sets/import`, send('POST', { manifest }), noRetry),
  updateSet: (id: string, manifest: unknown) => apiRequest<MockExamSetDetail>(`${ADMIN}/sets/${enc(id)}`, send('PUT', { manifest }), noRetry),
  validateSet: (id: string) => apiRequest<MockExamSetDetail>(`${ADMIN}/sets/${enc(id)}/validate`, send('POST'), noRetry),
  transitionSet: (id: string, action: MockExamSetAction) =>
    apiRequest<MockExamSetDetail>(`${ADMIN}/sets/${enc(id)}/transition`, send('POST', { action }), noRetry),

  products: () => apiRequest<MockExamProducts>(`${ADMIN}/products`),
  createProduct: (input: MockExamProductInput) => apiRequest<MockExamProducts>(`${ADMIN}/products`, send('POST', input), noRetry),
  updateProduct: (addOnId: string, input: MockExamProductInput) =>
    apiRequest<MockExamProducts>(`${ADMIN}/products/${enc(addOnId)}`, send('PUT', input), noRetry),

  mentors: () => apiRequest<MockExamMentorList>(`${ADMIN}/mentors`),
  saveMentor: (input: MockExamMentorInput) => apiRequest<{ id: string; tutorProfileId: string }>(`${ADMIN}/mentors`, send('POST', input), noRetry),
  availability: (mentorId: string) => apiRequest<MockExamAvailability>(`${ADMIN}/mentors/${enc(mentorId)}/availability`),
  setTimezone: (mentorId: string, timezone: string) =>
    apiRequest<MockExamAvailability>(`${ADMIN}/mentors/${enc(mentorId)}/timezone`, send('PUT', { timezone }), noRetry),
  addRule: (mentorId: string, input: MockExamRuleInput) =>
    apiRequest<MockExamAvailability>(`${ADMIN}/mentors/${enc(mentorId)}/availability/rules`, send('POST', input), noRetry),
  deleteRule: (mentorId: string, ruleId: string) =>
    apiRequest<MockExamAvailability>(`${ADMIN}/mentors/${enc(mentorId)}/availability/rules/${enc(ruleId)}`, send('DELETE'), noRetry),
  addOverride: (mentorId: string, input: MockExamOverrideInput) =>
    apiRequest<MockExamAvailability>(`${ADMIN}/mentors/${enc(mentorId)}/availability/overrides`, send('POST', input), noRetry),
  deleteOverride: (mentorId: string, overrideId: string) =>
    apiRequest<MockExamAvailability>(`${ADMIN}/mentors/${enc(mentorId)}/availability/overrides/${enc(overrideId)}`, send('DELETE'), noRetry),
  calendar: (profession?: string, days?: number) => apiRequest<MockExamCalendar>(`${ADMIN}/calendar${query({ profession, days })}`),

  assessments: (component?: string, includePublished?: boolean) =>
    apiRequest<{ serverNow: string; items: MockExamAssessmentQueueItem[] }>(`${ADMIN}/assessments${query({ component, includePublished: includePublished || undefined })}`),
};
