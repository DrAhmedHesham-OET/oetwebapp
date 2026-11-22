/**
 * Webinars Management System (owner brief 21 Nov 2026, docs/WEBINARS.md): public directory and registration, the candidate's
 * own webinars, and Admin > Webinars. Types mirror backend/src/OetLearner.Api/Services/Webinars/WebinarContracts.cs.
 */
import { apiBlobRequest, apiRequest, resolveApiUrl } from './client';

export type WebinarPhase = 'draft' | 'upcoming' | 'live' | 'completed' | 'cancelled' | 'archived';
export type WebinarRegistrationState =
  | 'open' | 'not_open_yet' | 'closed' | 'sold_out' | 'live' | 'completed' | 'cancelled' | 'unavailable';
export type WebinarFieldMode = 'hidden' | 'optional' | 'required';
export type WebinarZoomMode = 'none' | 'api' | 'manual';
export type WebinarZoomEventType = 'meeting' | 'webinar';
export type WebinarRegistrationStatus = 'provisioning' | 'confirmed' | 'pending_approval' | 'failed' | 'cancelled';
export type WebinarAttendanceStatus = 'registered' | 'attended' | 'not_attended' | 'unverified';

/** Poster and speaker photos come through the same-origin API proxy (CSP img-src 'self'). */
export function webinarImageSrc(path: string | null | undefined): string | null {
  return path ? resolveApiUrl(path) : null;
}

// ── Public ────────────────────────────────────────────────────────────────

export interface WebinarPublicCard {
  slug: string;
  title: string;
  subtitle: string | null;
  presenterName: string;
  presenterTitle: string | null;
  startsAt: string;
  endsAt: string;
  durationMinutes: number;
  timeZoneId: string;
  timeZoneLabel: string;
  localStartText: string;
  summary: string;
  posterUrl: string | null;
  posterAltText: string | null;
  isFeatured: boolean;
  phase: WebinarPhase;
  registrationState: WebinarRegistrationState;
  registrationOpensAt: string | null;
  hasReplay: boolean;
}

export interface WebinarFormConfig {
  phoneField: WebinarFieldMode;
  professionField: WebinarFieldMode;
  countryField: WebinarFieldMode;
  professions: string[];
  privacyNotice: string;
  privacyPolicyUrl: string;
  marketingConsentLabel: string;
  formToken: string;
}

export interface WebinarPublicDetail {
  card: WebinarPublicCard;
  descriptionMarkup: string;
  agendaMarkup: string;
  audience: string | null;
  professions: string[];
  language: string;
  presenterBio: string | null;
  speakerPhotoUrl: string | null;
  conversions: string[];
  recordingUrl: string | null;
  resourcesMarkup: string | null;
  supportEmail: string;
  calendarUrl: string;
  form: WebinarFormConfig | null;
  isPreview: boolean;
}

export interface WebinarRegisterRequest {
  firstName: string;
  lastName: string;
  email: string;
  phone?: string;
  profession?: string;
  country?: string;
  marketingConsent: boolean;
  privacyAccepted: boolean;
  source?: string;
  sourceCampaign?: string;
  formToken: string;
  website?: string;
}

export interface WebinarRegisterResult {
  outcome: 'registered' | 'registered_again' | 'already_registered';
  registrationStatus: WebinarRegistrationStatus;
  title: string;
  message: string;
  startsAt: string;
  timeZoneId: string;
  whenText: string;
  canResend: boolean;
}

export function fetchPublicWebinars(view: 'upcoming' | 'past') {
  return apiRequest<WebinarPublicCard[]>(`/v1/public/webinars?view=${view}`);
}

export function fetchPublicWebinar(slug: string) {
  return apiRequest<WebinarPublicDetail>(`/v1/public/webinars/${encodeURIComponent(slug)}`);
}

export function registerForWebinar(slug: string, body: WebinarRegisterRequest) {
  return apiRequest<WebinarRegisterResult>(`/v1/public/webinars/${encodeURIComponent(slug)}/register`, {
    method: 'POST',
    body: JSON.stringify(body),
  }, { maxRetries: 0 });
}

/** The one-click public join link: returns the visitor's own Zoom link (no form). POST so link-preview crawlers never trigger it. */
export function joinWebinarFromPublicLink(slug: string, guestKey?: string | null) {
  return apiRequest<{ url: string; guestKey: string }>(`/v1/public/webinars/${encodeURIComponent(slug)}/public-join`, {
    method: 'POST',
    body: JSON.stringify({ guestKey: guestKey || null }),
  }, { maxRetries: 0, timeoutMs: 45_000 });
}

export function resendWebinarInvitation(slug: string, email: string, formToken: string, website?: string) {
  return apiRequest<{ message: string }>(`/v1/public/webinars/${encodeURIComponent(slug)}/resend`, {
    method: 'POST',
    body: JSON.stringify({ email, formToken, website }),
  }, { maxRetries: 0 });
}

// ── Candidate account ─────────────────────────────────────────────────────

export interface MyWebinarRegistration {
  id: string;
  status: WebinarRegistrationStatus;
  attendanceStatus: Exclude<WebinarAttendanceStatus, 'registered'> | null;
  emailStatus: string;
  canJoin: boolean;
  joinOpensAt: string;
  joinClosesAt: string;
  registeredAt: string;
}

export interface MyWebinarItem {
  webinar: WebinarPublicCard;
  registration: MyWebinarRegistration | null;
}

export interface MyWebinars {
  upcoming: MyWebinarItem[];
  past: MyWebinarItem[];
  registered: MyWebinarItem[];
  emailVerified: boolean;
}

export function fetchMyWebinars() {
  return apiRequest<MyWebinars>('/v1/me/webinars');
}

export function fetchMyWebinarJoinUrl(registrationId: string) {
  return apiRequest<{ url: string }>(`/v1/me/webinars/registrations/${encodeURIComponent(registrationId)}/join`, { method: 'POST' }, { maxRetries: 0 });
}

// ── Admin ─────────────────────────────────────────────────────────────────

export interface WebinarIssue { field: string; code: string; message: string; blocking: boolean }

export interface WebinarCounts {
  registered: number;
  confirmed: number;
  pendingApproval: number;
  provisioning: number;
  zoomFailed: number;
  cancelled: number;
  attended: number;
  notAttended: number;
  unverified: number;
  awaitingAttendance: number;
  emailSent: number;
  emailFailed: number;
  emailPending: number;
  totalDurationSeconds: number;
}

export interface WebinarListItem {
  id: string;
  slug: string;
  title: string;
  status: string;
  phase: WebinarPhase;
  registrationState: WebinarRegistrationState;
  startsAt: string;
  durationMinutes: number;
  timeZoneId: string;
  localStartText: string;
  visibility: string;
  isFeatured: boolean;
  capacity: number | null;
  zoomMode: WebinarZoomMode;
  attendanceSyncStatus: string;
  counts: WebinarCounts;
}

export interface WebinarReadiness {
  zoomReady: boolean;
  zoomSandbox: boolean;
  zoomMessage: string | null;
  defaultZoomHost: string | null;
  supportEmail: string;
  professions: string[];
  defaultTimeZone: string;
  defaultDurationMinutes: number;
  templateVariables: string[];
}

/** The Zoom host as Zoom reports it. userType: 1 Basic, 2 Licensed, 4 Unassigned. */
export interface ZoomHostAccount {
  host: string;
  email: string | null;
  displayName: string | null;
  status: string | null;
  role: string | null;
  userType: number | null;
  meetingCapacity: number | null;
  accountIdTail: string | null;
  profileError: string | null;
  settingsError: string | null;
}

export interface WebinarOverview {
  totalWebinars: number;
  drafts: number;
  upcoming: number;
  live: number;
  completed: number;
  cancelled: number;
  archived: number;
  registrationsUpcoming: number;
  attendedCompleted: number;
  registeredCompleted: number;
  emailFailures: number;
  emailUnconfirmed: number;
  zoomFailures: number;
  attendanceSyncProblems: number;
  nextEvents: WebinarListItem[];
  readiness: WebinarReadiness;
}

/** The editor form: the page always sends every field. */
export interface WebinarInput {
  title: string;
  subtitle: string | null;
  slug: string;
  descriptionMarkup: string;
  agendaMarkup: string;
  presenterName: string;
  presenterTitle: string | null;
  presenterBio: string | null;
  posterAltText: string | null;
  audience: string | null;
  professions: string[];
  language: string;
  startsAt: string;
  durationMinutes: number;
  timeZoneId: string;
  registrationOpensAt: string | null;
  registrationClosesAt: string | null;
  visibility: string;
  isFeatured: boolean;
  capacity: number | null;
  registrationDisabled: boolean;
  phoneField: WebinarFieldMode;
  professionField: WebinarFieldMode;
  countryField: WebinarFieldMode;
  confirmationSubject: string;
  confirmationPreheader: string | null;
  confirmationBodyMarkup: string;
  confirmationCtaLabel: string;
  senderDisplayName: string | null;
  remindersEnabled: boolean;
  reminderHoursCsv: string;
  followUpEnabled: boolean;
  followUpSubject: string | null;
  followUpBodyMarkup: string;
  followUpHoursAfter: number;
  recordingUrl: string | null;
  resourcesMarkup: string;
  replayPublished: boolean;
  postEventNotes: string | null;
}

export interface WebinarAdminView extends WebinarInput {
  id: string;
  speakerPhotoUrl: string | null;
  posterUrl: string | null;
  endsAt: string;
  timeZoneLabel: string;
  localStartText: string;
  conversions: string[];
  status: string;
  phase: WebinarPhase;
  registrationState: WebinarRegistrationState;
  zoomMode: WebinarZoomMode;
  zoomEventType: WebinarZoomEventType;
  zoomEventId: string | null;
  zoomOccurrenceId: string | null;
  zoomHostUserId: string | null;
  zoomApprovalType: number | null;
  zoomJoinUrl: string | null;
  zoomSyncStatus: string;
  zoomSyncError: string | null;
  zoomSyncedAt: string | null;
  emailVersion: number;
  testEmailIsCurrent: boolean;
  lastTestEmailAt: string | null;
  lastTestEmailTo: string | null;
  attendanceSyncStatus: string;
  attendanceSyncedAt: string | null;
  attendanceSyncError: string | null;
  attendanceSyncDueAt: string | null;
  unmatchedParticipants: number;
  scheduleVersion: number;
  publishedAt: string | null;
  cancelledAt: string | null;
  cancellationReason: string | null;
  archivedAt: string | null;
  rescheduledAt: string | null;
  duplicatedFromId: string | null;
  createdByAdminName: string;
  createdAt: string;
  updatedAt: string;
  publicUrl: string;
  counts: WebinarCounts;
  issues: WebinarIssue[];
}

export interface WebinarRegistrant {
  id: string;
  webinarId: string;
  webinarTitle: string;
  firstName: string;
  lastName: string;
  email: string;
  phone: string | null;
  profession: string | null;
  country: string | null;
  marketingConsent: boolean;
  marketingConsentAt: string | null;
  privacyPolicyVersion: string;
  source: string | null;
  sourceCampaign: string | null;
  linkedAccount: boolean;
  status: WebinarRegistrationStatus;
  zoomRegistrantId: string | null;
  zoomStatus: string | null;
  zoomError: string | null;
  zoomAttempts: number;
  emailStatus: string;
  confirmationSentAt: string | null;
  lastEmailAttemptAt: string | null;
  lastEmailError: string | null;
  resendCount: number;
  attendanceStatus: WebinarAttendanceStatus;
  attendanceSource: string | null;
  firstJoinAt: string | null;
  lastLeaveAt: string | null;
  totalDurationSeconds: number | null;
  joinCount: number;
  attendanceSyncedAt: string | null;
  attendanceOverrideReason: string | null;
  attendanceOverrideBy: string | null;
  attendanceOverrideAt: string | null;
  cancelledAt: string | null;
  cancelledReason: string | null;
  anonymisedAt: string | null;
  createdAt: string;
}

export interface WebinarMessage {
  id: string;
  registrationId: string | null;
  kind: string;
  toEmail: string;
  subject: string | null;
  status: string;
  attempts: number;
  nextAttemptAt: string | null;
  sentAt: string | null;
  lastError: string | null;
  requestedBy: string;
  createdAt: string;
}

export interface WebinarSegment {
  id: string;
  registrationId: string | null;
  displayName: string | null;
  email: string | null;
  joinAt: string | null;
  leaveAt: string | null;
  durationSeconds: number;
  matchedBy: string;
  zoomInstanceUuid: string | null;
  syncedAt: string;
}

export interface WebinarRegistrantDetail {
  registration: WebinarRegistrant;
  messages: WebinarMessage[];
  segments: WebinarSegment[];
}

export interface WebinarFunnelStep { label: string; count: number; percentOfRegistrations: number | null }
export interface WebinarBreakdownRow { label: string; registrations: number; attended: number }

export interface WebinarReport {
  webinarId: string;
  title: string;
  startsAt: string;
  phase: WebinarPhase;
  zoomMode: WebinarZoomMode;
  attendanceTrackingLimited: boolean;
  registrations: number;
  confirmed: number;
  attended: number;
  noShow: number;
  unverified: number;
  awaitingAttendance: number;
  cancelled: number;
  showUpRate: number | null;
  showUpDenominator: number;
  totalDurationSeconds: number;
  averageDurationSeconds: number | null;
  durationKnownFor: number;
  emailSent: number;
  emailFailed: number;
  emailPending: number;
  lastDeliveryAttemptAt: string | null;
  attendanceSyncStatus: string;
  attendanceSyncedAt: string | null;
  unmatchedParticipants: number;
  funnel: WebinarFunnelStep[];
  byProfession: WebinarBreakdownRow[];
  byCountry: WebinarBreakdownRow[];
  bySource: WebinarBreakdownRow[];
  /** People who came in through the public join link (no form). Not counted as registrations. */
  publicLinkOpened?: number;
  publicLinkAttended?: number;
}

export interface WebinarReportsSummary {
  events: WebinarReport[];
  registrations: number;
  confirmed: number;
  attended: number;
  noShow: number;
  unverified: number;
  showUpRate: number | null;
  funnel: WebinarFunnelStep[];
}

export interface WebinarReportFilter {
  webinarId?: string;
  from?: string;
  to?: string;
  eventStatus?: string;
  country?: string;
  profession?: string;
  registrationStatus?: string;
  attendanceStatus?: string;
  q?: string;
}

export interface WebinarAuditEntry { id: string; occurredAt: string; actorName: string; action: string; details: string }
export interface WebinarSyncResult { status: string; message: string; matched: number; unmatched: number; attended: number; notAttended: number; unverified: number }
export interface WebinarRenderedEmail { subject: string; html: string; text: string }

const ADMIN = '/v1/admin/webinars';
const post = { method: 'POST' } as const;
const noRetry = { maxRetries: 0 } as const;

function query(filter: WebinarReportFilter | Record<string, string | undefined>): string {
  const params = new URLSearchParams();
  for (const [key, value] of Object.entries(filter)) {
    if (value !== undefined && value !== null && String(value).trim() !== '') params.set(key, String(value));
  }
  const text = params.toString();
  return text ? `?${text}` : '';
}

function body(value: unknown): RequestInit {
  return { method: 'POST', body: JSON.stringify(value ?? {}) };
}

export const adminWebinars = {
  overview: () => apiRequest<WebinarOverview>(`${ADMIN}/overview`),
  readiness: () => apiRequest<WebinarReadiness>(`${ADMIN}/readiness`),
  zoomAccount: (host?: string) => apiRequest<ZoomHostAccount>(`${ADMIN}/zoom-account${query({ host })}`, undefined, { maxRetries: 0, timeoutMs: 30_000 }),
  list: (tab: string, q?: string) => apiRequest<WebinarListItem[]>(`${ADMIN}${query({ tab, q })}`),
  create: (title: string) => apiRequest<WebinarAdminView>(ADMIN, body({ title }), noRetry),
  get: (id: string) => apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}`),
  update: (id: string, input: WebinarInput) =>
    apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}`, { method: 'PUT', body: JSON.stringify(input) }, noRetry),
  preview: (id: string) => apiRequest<WebinarPublicDetail>(`${ADMIN}/${encodeURIComponent(id)}/preview`),
  publish: (id: string) => apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/publish`, post, noRetry),
  unpublish: (id: string) => apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/unpublish`, post, noRetry),
  duplicate: (id: string) => apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/duplicate`, post, noRetry),
  archive: (id: string) => apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/archive`, post, noRetry),
  restore: (id: string) => apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/restore`, post, noRetry),
  reschedule: (id: string, value: { startsAt: string; durationMinutes: number; timeZoneId: string; notifyRegistrants: boolean; adminMessage?: string }) =>
    apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/reschedule`, body(value), noRetry),
  cancel: (id: string, value: { reason?: string; notifyRegistrants: boolean; adminMessage?: string }) =>
    apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/cancel`, body(value), noRetry),
  configureZoom: (id: string, value: { mode: WebinarZoomMode; eventType: WebinarZoomEventType; eventId?: string; occurrenceId?: string; hostUserId?: string; joinUrl?: string; notifyRegistrants: boolean; adminMessage?: string }) =>
    apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/zoom`, { method: 'PUT', body: JSON.stringify(value) }, noRetry),
  createZoom: (id: string, value: { eventType: WebinarZoomEventType; hostUserId?: string; notifyRegistrants: boolean; adminMessage?: string }) =>
    apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/zoom/create`, body(value), { maxRetries: 0, timeoutMs: 60_000 }),
  syncZoom: (id: string) => apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/zoom/sync`, post, noRetry),
  uploadImage: (id: string, kind: 'poster' | 'speaker', file: File) => {
    const form = new FormData();
    form.append('file', file);
    // json: false keeps the browser's multipart boundary.
    return apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/images/${kind}`, { method: 'POST', body: form }, { json: false, timeoutMs: 60_000, maxRetries: 0 });
  },
  removeImage: (id: string, kind: 'poster' | 'speaker') =>
    apiRequest<WebinarAdminView>(`${ADMIN}/${encodeURIComponent(id)}/images/${kind}`, { method: 'DELETE' }, noRetry),
  previewEmail: (id: string, kind: string, input?: WebinarInput) =>
    apiRequest<WebinarRenderedEmail>(`${ADMIN}/${encodeURIComponent(id)}/email/preview`, body({ kind, input }), noRetry),
  testEmail: (id: string, kind: string, to?: string) =>
    apiRequest<WebinarMessage>(`${ADMIN}/${encodeURIComponent(id)}/email/test`, body({ kind, to }), { maxRetries: 0, timeoutMs: 60_000 }),
  messages: (id: string, status?: string) => apiRequest<WebinarMessage[]>(`${ADMIN}/${encodeURIComponent(id)}/messages${query({ status })}`),
  retryMessage: (id: string, messageId: string) =>
    apiRequest<WebinarMessage>(`${ADMIN}/${encodeURIComponent(id)}/messages/${encodeURIComponent(messageId)}/retry`, post, noRetry),
  registrants: (id: string, filter: WebinarReportFilter & { emailStatus?: string }) =>
    apiRequest<WebinarRegistrant[]>(`${ADMIN}/${encodeURIComponent(id)}/registrants${query(filter)}`),
  registrant: (id: string, registrationId: string) =>
    apiRequest<WebinarRegistrantDetail>(`${ADMIN}/${encodeURIComponent(id)}/registrants/${encodeURIComponent(registrationId)}`),
  unmatched: (id: string) => apiRequest<WebinarSegment[]>(`${ADMIN}/${encodeURIComponent(id)}/unmatched`),
  resend: (id: string, registrationId: string) =>
    apiRequest<WebinarRegistrant>(`${ADMIN}/${encodeURIComponent(id)}/registrants/${encodeURIComponent(registrationId)}/resend`, post, noRetry),
  cancelRegistration: (id: string, registrationId: string, reason: string) =>
    apiRequest<WebinarRegistrant>(`${ADMIN}/${encodeURIComponent(id)}/registrants/${encodeURIComponent(registrationId)}/cancel`, body({ reason }), noRetry),
  correctAttendance: (id: string, registrationId: string, status: WebinarAttendanceStatus, reason: string) =>
    apiRequest<WebinarRegistrant>(`${ADMIN}/${encodeURIComponent(id)}/registrants/${encodeURIComponent(registrationId)}/attendance`, body({ status, reason }), noRetry),
  retryZoom: (id: string, registrationId: string) =>
    apiRequest<WebinarRegistrant>(`${ADMIN}/${encodeURIComponent(id)}/registrants/${encodeURIComponent(registrationId)}/retry-zoom`, post, { maxRetries: 0, timeoutMs: 60_000 }),
  erase: (id: string, registrationId: string, reason: string) =>
    apiRequest<WebinarRegistrant>(`${ADMIN}/${encodeURIComponent(id)}/registrants/${encodeURIComponent(registrationId)}/erase`, body({ reason }), noRetry),
  syncAttendance: (id: string) =>
    apiRequest<WebinarSyncResult>(`${ADMIN}/${encodeURIComponent(id)}/attendance/sync`, post, { maxRetries: 0, timeoutMs: 120_000 }),
  report: (id: string) => apiRequest<WebinarReport>(`${ADMIN}/${encodeURIComponent(id)}/report`),
  reports: (filter: WebinarReportFilter) => apiRequest<WebinarReportsSummary>(`${ADMIN}/reports${query(filter)}`),
  audit: (id: string) => apiRequest<WebinarAuditEntry[]>(`${ADMIN}/${encodeURIComponent(id)}/audit`),
  exportCsv: async (filter: WebinarReportFilter, fileName: string) => {
    const blob = await apiBlobRequest(`${ADMIN}/export${query(filter)}`);
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName;
    document.body.appendChild(link);
    link.click();
    link.remove();
    URL.revokeObjectURL(url);
  },
};
