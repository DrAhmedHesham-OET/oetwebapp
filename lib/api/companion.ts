/**
 * AI Learning Companion learner surface.
 *
 * Kept as its own module rather than added to `lib/api.ts`: the companion is a
 * self-contained programme (docs/ai-learning-companion/) and this file is the
 * only place its wire shapes are described.
 */
import { apiRequest } from './client';

/** Why the companion is or is not usable right now. Server-decided. */
export type CompanionAccessReason =
  | 'ok'
  | 'companion_disabled'
  | 'ai_disabled'
  | 'kill_switch'
  | 'policy_unavailable'
  | 'package_required'
  | 'plan_excludes_companion'
  | 'monthly_cap_reached'
  | 'daily_cap_reached'
  /** An operator switched the companion off for this learner (SAMI §9). */
  | 'manually_disabled'
  /** The learner's per-user grant lapsed and nothing else grants access. */
  | 'expired'
  /** The 10 free Sami messages are used up (Free Sami Trial). */
  | 'free_trial_exhausted';

/**
 * Provenance behind the decision (SAMI §9 per-user access layer). `reason` says
 * which rule decided; `source` says where the entitlement came from, so an
 * operator can see "this learner was enabled by hand" without reading a plan row.
 * Null only while the session endpoint never evaluated the gate (master flag off).
 */
export type CompanionAccessSource =
  | 'package_included'
  | 'admin_enabled'
  | 'promotional'
  | 'manually_disabled'
  | 'expired'
  | 'none'
  /** The introductory 10-message, text-only Free Sami Trial. */
  | 'free_trial';

/**
 * The Free Sami Trial: 10 lifetime, TEXT-ONLY messages for a learner who has never purchased a paid package.
 * Present only while the learner is on it; a learner message counts once, Sami's reply costs nothing.
 */
export interface CompanionFreeTrial {
  state: 'active' | 'exhausted';
  used: number;
  limit: number;
  remaining: number;
  /** True while voice, microphone, images, PDFs, documents and files are not available. */
  textOnly: boolean;
}

export interface CompanionAccess {
  canChat: boolean;
  reason: CompanionAccessReason;
  source: CompanionAccessSource | null;
  planCode: string | null;
  planName: string | null;
  /** Where to go to gain access (Subscription & Packages on the trial). Server-resolved; never composed on the client. */
  upgradeUrl: string | null;
  freeTrial?: CompanionFreeTrial | null;
}

export interface CompanionSession {
  enabled: boolean;
  persona: string;
  retrievalEnabled: boolean;
  actionsEnabled: boolean;
  creditConsumptionEnabled: boolean;
  /** TV-006 / TV-007. While false, never render a numeric band estimate. */
  scoreDisplayEnabled: boolean;
  tier: string;
  hasSubscription: boolean;
  professionId: string | null;
  examTypeCode: string | null;
  examDate: string | null;
  daysUntilExam: number | null;
  locale: string;
  aiCreditsRemaining: number;
  access: CompanionAccess;
  topUpUrl: string | null;
}

export interface CompanionMemoryNote {
  id: string;
  title: string;
  body: string;
  createdAt: string;
}

export interface CompanionMemoryBookmark {
  id: string;
  term: string;
  createdAt: string;
}

export interface CompanionMemory {
  notes: CompanionMemoryNote[];
  bookmarks: CompanionMemoryBookmark[];
}

/** F-011 / F-050 / F-052 — how the learner wants to be taught. */
export type CompanionTeachingStyle = 'Direct' | 'Socratic' | 'Coaching';
export type CompanionExplanationDepth = 'Brief' | 'Standard' | 'Deep';

export interface CompanionPreferences {
  teachingStyle: CompanionTeachingStyle;
  depth: CompanionExplanationDepth;
  /** F-055 — reply in English even to an Arabic message. Opt-in immersion. */
  englishOnly: boolean;
  preferWorkedExamples: boolean;
  updatedAt: string;
}

export function fetchCompanionPreferences(): Promise<CompanionPreferences> {
  return apiRequest<CompanionPreferences>('/v1/companion/preferences');
}

export function saveCompanionPreferences(
  preferences: Omit<CompanionPreferences, 'updatedAt'>,
): Promise<CompanionPreferences> {
  return apiRequest<CompanionPreferences>('/v1/companion/preferences', {
    method: 'PUT',
    body: JSON.stringify(preferences),
  });
}

/** P11 — a learner's verdict on one companion message. A `report` opens the admin triage queue. */
export type CompanionFeedbackVerdict = 'up' | 'down' | 'report';

export interface CompanionFeedbackRequest {
  threadId: string;
  messageId: string;
  verdict: CompanionFeedbackVerdict;
  /** At most 1024 characters; longer text is cut on the way out. */
  comment?: string;
}

export interface CompanionFeedbackResult {
  feedbackId: string;
  verdict: CompanionFeedbackVerdict;
  triageStatus: string;
}

/** 400 `ids_invalid` and 404 `thread_not_found` come back as an `ApiError` with that code. */
export function postCompanionFeedback(request: CompanionFeedbackRequest): Promise<CompanionFeedbackResult> {
  const comment = request.comment?.trim().slice(0, 1024);
  return apiRequest<CompanionFeedbackResult>('/v1/companion/feedback', {
    method: 'POST',
    body: JSON.stringify({
      threadId: request.threadId,
      messageId: request.messageId,
      verdict: request.verdict,
      ...(comment ? { comment } : {}),
    }),
  });
}

/** Capability snapshot for the current learner. Drives the paywall and the chip. */
export function fetchCompanionSession(): Promise<CompanionSession> {
  return apiRequest<CompanionSession>('/v1/companion/session');
}

/** Everything the companion has saved on this learner's behalf (F-047). */
export function fetchCompanionMemory(): Promise<CompanionMemory> {
  return apiRequest<CompanionMemory>('/v1/companion/memory');
}

export function deleteCompanionNote(noteId: string): Promise<void> {
  return apiRequest<void>(`/v1/companion/memory/notes/${encodeURIComponent(noteId)}`, {
    method: 'DELETE',
  });
}

export function deleteCompanionBookmark(bookmarkId: string): Promise<void> {
  return apiRequest<void>(`/v1/companion/memory/bookmarks/${encodeURIComponent(bookmarkId)}`, {
    method: 'DELETE',
  });
}

/**
 * Downloads the learner's companion memory as a JSON file.
 *
 * Uses a blob URL rather than a plain link because the endpoint is bearer-authed
 * — a native anchor cannot send the token, which is the same reason the rest of
 * this app fetches protected media through `fetchAuthorizedObjectUrl`.
 */
export async function downloadCompanionMemory(): Promise<void> {
  // Reuses the repo's bearer-authed blob fetch — the same helper the app uses
  // for protected audio and images, for the same reason: a native anchor cannot
  // carry the access token.
  const { fetchAuthorizedObjectUrl } = await import('@/lib/api');
  const url = await fetchAuthorizedObjectUrl('/v1/companion/memory/export');
  try {
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = 'companion-memory.json';
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();
  } finally {
    URL.revokeObjectURL(url);
  }
}

/**
 * Resets the learner's companion data and reports what was removed.
 *
 * The response covers derived data as well as notes and bookmarks: structured learning
 * memory and Error DNA are deleted too, and each count is returned so a caller can show the
 * learner exactly what was erased rather than just asserting success.
 */
export interface CompanionMemoryResetResult {
  notesDeleted: number;
  bookmarksDeleted: number;
  memoriesDeleted: number;
  errorDnaDeleted: number;
}

export function resetCompanionMemory(): Promise<CompanionMemoryResetResult> {
  return apiRequest<CompanionMemoryResetResult>('/v1/companion/memory', {
    method: 'DELETE',
  });
}

/* ─── Score evidence surfaces (F-007 / F-008 / F-044 / F-090) ─── */

/** One confirmed sub-test score entry. `official` is the stored kind (F-077): a real
 * result, not a mock. `evidence` is where on the file the value was read — shown so the
 * learner can check it, never trusted on its own. */
export interface CompanionScoreEntry {
  score: number | null;
  official: boolean;
  testDate: string | null;
  source: string | null;
  evidence: string | null;
  recordedAt: string;
}

export interface CompanionPersonalBest {
  score: number;
  on: string;
  wasOfficial: boolean;
  attemptsRecorded: number;
  /** F-083 — one result is not yet a best to beat; the surface says so. */
  basis: 'multiple_results' | 'single_result';
}

export interface CompanionSubtestScores {
  subtest: 'listening' | 'reading' | 'writing' | 'speaking';
  /** The learner's own stated target (F-005); null = never set, never a default. */
  target: number | null;
  /** Current standing: an official result outranks a mock regardless of date. */
  current: CompanionScoreEntry | null;
  history: CompanionScoreEntry[];
  best: CompanionPersonalBest | null;
}

export interface CompanionScores {
  scores: CompanionSubtestScores[];
  updatedAt: string | null;
}

/** The learner's confirmed scores as a baseline record (F-007/F-090). */
export function fetchCompanionScores(): Promise<CompanionScores> {
  return apiRequest<CompanionScores>('/v1/companion/scores');
}

/** The score preview the server is holding for this learner, across all their threads
 * (F-008/F-090). Values are rendered verbatim from the stored proposal. */
export interface CompanionPendingScoreProposal {
  threadId: string;
  listening: number | null;
  reading: number | null;
  writing: number | null;
  speaking: number | null;
  testDate: string | null;
  source: string;
  evidence: string | null;
  isOfficial: boolean;
  /** Fields the file did not yield confidently: never saved, the learner is asked to type them. */
  needsTyping: string[];
  createdAt: string;
}

export function fetchCompanionPendingScores(): Promise<{ pending: CompanionPendingScoreProposal | null }> {
  return apiRequest<{ pending: CompanionPendingScoreProposal | null }>('/v1/companion/scores/pending');
}

/** F-077/F-078 — the comparison an official result produces against the learner's OWN
 * stated targets. No pass mark is ever invented: a sub-test with no target on file is
 * reported as unknown, and only the regulator or exam board can confirm the outcome. */
export interface CompanionOfficialResult {
  official: boolean;
  targetSource: string;
  met: string[];
  short: Array<{ subtest: string; score: number; target: number; gap: number }>;
  no_target_on_file: string[];
  outcome_by_own_target: 'short_on_at_least_one' | 'incomplete_targets' | 'met_all_recorded';
}

export interface CompanionScoresSaveResult {
  saved: string[];
  isOfficial: boolean;
  result: CompanionOfficialResult | null;
}

/** Values the learner typed themselves (F-007). Saving IS the confirmation — the
 * learner authored the exact values, so there is no later turn to wait for. */
export interface CompanionScoresSubmission {
  listening?: number | null;
  reading?: number | null;
  writing?: number | null;
  speaking?: number | null;
  testDate?: string | null;
  isOfficial?: boolean;
  threadId?: string | null;
}

export function saveCompanionScores(
  submission: CompanionScoresSubmission,
): Promise<CompanionScoresSaveResult> {
  return apiRequest<CompanionScoresSaveResult>('/v1/companion/scores', {
    method: 'POST',
    body: JSON.stringify(submission),
  });
}

/** Applies the pending preview. Only the thread id crosses the wire: the values are
 * re-read server-side at confirm time, and the proposal is consumed afterwards so it
 * can never be applied twice. */
export function confirmCompanionScores(
  threadId: string,
): Promise<CompanionScoresSaveResult & { journey: { id: string; label: string } }> {
  return apiRequest<CompanionScoresSaveResult & { journey: { id: string; label: string } }>(
    '/v1/companion/scores/confirm',
    {
      method: 'POST',
      body: JSON.stringify({ threadId }),
    },
  );
}

/** One graded result behind an Error-DNA pattern (F-044 mark-impact provenance). */
export interface CompanionErrorOccurrence {
  sourceKind: string;
  sourceId: string;
  subtestCode: string;
  occurredAt: string;
}

/** One evidenced recurring weakness, with the named F-080 state and read-time decay. */
export interface CompanionMistake {
  id: string;
  category: string;
  subtest: string;
  pattern: string;
  evidenceCount: number;
  mastery: number;
  lastSeenAt: string;
  nextReviewAt: string | null;
  state: 'unfamiliar' | 'emerging' | 'developing' | 'strengthening' | 'mastered';
  effectiveMastery: number;
  decayBands: number;
  occurrenceCount: number;
  occurrences: CompanionErrorOccurrence[];
}

export function fetchCompanionMistakes(): Promise<{ errors: CompanionMistake[] }> {
  return apiRequest<{ errors: CompanionMistake[] }>('/v1/companion/memory/errors');
}

/** F-107 — the learner's tutor/support handoffs with the support-case ticket a
 * SUPPORT handoff opened (companion-{handoffId}), so the learner can track the
 * same case the support team works. Tutor handoffs report a null case. */
export interface CompanionHandoffSupportCase {
  ticketId: string;
  status: string;
  expiresAt: string;
  closedAt: string | null;
}

export interface CompanionHandoffSummary {
  id: string;
  route: string;
  status: string;
  issue: string;
  createdAt: string;
  supportCase: CompanionHandoffSupportCase | null;
}

export function fetchCompanionHandoffs(): Promise<{ handoffs: CompanionHandoffSummary[] }> {
  return apiRequest<{ handoffs: CompanionHandoffSummary[] }>('/v1/companion/handoffs');
}

/**
 * F-117 / owner decision G05 — learner Google Calendar for study planning. Busy times only:
 * event titles and details are never requested. Server-owned; no token ever reaches the client.
 */
export interface CompanionCalendarStatus {
  /** False when the platform has no Google OAuth client configured. */
  configured: boolean;
  connected: boolean;
  connectedEmail: string | null;
  connectedAt: string | null;
  lastCheckedAt: string | null;
  lastError: string | null;
  /** True when the granted scopes allow two-way sync (calendar.events). */
  syncEnabled: boolean;
  /** Connected before two-way sync existed: one reconnect turns sync on. */
  needsReconsent: boolean;
}

/** What one two-way sync pass actually did. Every count is the server's, never optimistic. */
export interface CompanionCalendarSyncResult {
  connected: boolean;
  needsReconsent: boolean;
  pushed: number;
  updated: number;
  removedByLearner: number;
  movedByLearner: number;
  skippedDeclined: number;
  note: string;
}

/**
 * Two-way sync (owner decision G05, 14 Oct 2026): pushes upcoming plan sessions into the learner's
 * Google Calendar and honours what they then do with them — a session they delete is never
 * re-created, one they move is recorded at their time.
 */
export function syncCompanionCalendar(days = 14): Promise<CompanionCalendarSyncResult> {
  return apiRequest<CompanionCalendarSyncResult>(`/v1/companion/calendar/sync?days=${encodeURIComponent(String(days))}`, {
    method: 'POST',
  });
}

export function fetchCompanionCalendarStatus(): Promise<CompanionCalendarStatus> {
  return apiRequest<CompanionCalendarStatus>('/v1/companion/calendar/status');
}

export function startCompanionCalendarConnect(): Promise<{ authorizationUrl: string; expiresAt: string }> {
  return apiRequest<{ authorizationUrl: string; expiresAt: string }>('/v1/companion/calendar/google/connect', {
    method: 'POST',
  });
}

export function disconnectCompanionCalendar(): Promise<{ disconnected: boolean }> {
  return apiRequest<{ disconnected: boolean }>('/v1/companion/calendar/connection', { method: 'DELETE' });
}
