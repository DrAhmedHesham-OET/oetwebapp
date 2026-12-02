import { apiRequest, asRecord, isApiError, type ApiRecord } from './client';
import { fetchAuthorizedBlob, fetchAuthorizedObjectUrl } from './binary';

/**
 * Placement test (free General-English assessment). The engine runs inside the
 * OET API (`/v1/placement/*`); the proxy enforces the `Placement.Enabled` flag
 * + learner identity on every call.
 */

export type PlacementModule = 'LS' | 'RD' | 'LSN';

export interface PlacementStatus {
  enabled: boolean;
  betaOnly?: boolean;
  /** 'not_in_beta' while the controlled beta excludes this account. */
  access?: 'granted' | 'not_in_beta';
  /** Admin-approved extra time (% on timed sections) for this account, else
   *  null. Read-only for the candidate — it is never a client-side setting. */
  extraTimePercent?: number | null;
  /** False when an admin has switched the four stand-alone skill tests off (the complete test still runs). */
  standaloneTestsEnabled?: boolean;
}

// ── Five ways in ─────────────────────────────────────────────────────

/** The Complete Placement Test and the four stand-alone skill tests: one engine, five entry points. */
export type PlacementEntryMode = 'complete' | 'listening' | 'reading' | 'speaking' | 'writing';

export const PLACEMENT_SKILL_MODES: readonly Exclude<PlacementEntryMode, 'complete'>[] = [
  'listening',
  'reading',
  'speaking',
  'writing',
];

/** Where the newest attempt of one kind stands (the landing page). */
export type PlacementModeStatus = 'not_started' | 'in_progress' | 'submitted' | 'result_available';

export interface PlacementModeOverview {
  mode: PlacementEntryMode;
  status: PlacementModeStatus;
  /** The attempt to continue or open (the open one, else the newest finished one). */
  sessionId: string | null;
  /** The newest finished attempt of this kind, when there is one. */
  resultSessionId: string | null;
  completedParts: number;
  totalParts: number;
}

/** True when this learner can actually open the test (flag on, and inside
 *  the beta allowlist while the beta is active). */
export function canAccessPlacement(status: PlacementStatus | null | undefined): boolean {
  return Boolean(status?.enabled) && (status?.access ?? 'granted') === 'granted';
}

// ── Goal ─────────────────────────────────────────────────────────────

/** What the learner is preparing for. Guidance only: it never changes the
 *  questions, the difficulty or the scoring. */
export type PlacementGoal = 'General English' | 'IELTS' | 'TOEFL' | 'PTE' | 'OET';

export interface PlacementGoalOption {
  value: PlacementGoal;
  label: string;
  /** Short, guidance-only description shown on the goal step. */
  description: string;
}

export const PLACEMENT_GOALS: readonly PlacementGoalOption[] = [
  { value: 'General English', label: 'General English', description: 'Everyday, study and work English. Next-step guidance for improving across the four skills.' },
  { value: 'IELTS', label: 'IELTS', description: 'Next-step guidance for IELTS preparation.' },
  { value: 'TOEFL', label: 'TOEFL', description: 'Next-step guidance for TOEFL preparation.' },
  { value: 'PTE', label: 'PTE', description: 'Next-step guidance for PTE preparation.' },
  { value: 'OET', label: 'OET', description: 'Next-step guidance for OET preparation.' },
];

export const PLACEMENT_DEFAULT_GOAL: PlacementGoal = 'General English';

/** Longest optional target text the server accepts. */
export const PLACEMENT_GOAL_DETAIL_MAX = 80;

// ── Session ──────────────────────────────────────────────────────────

export interface PlacementAccommodations {
  extended_time?: boolean;
  extra_time_percent?: number | null;
  [key: string]: unknown;
}

export interface PlacementSessionState {
  session_id: string;
  candidate_uid: string;
  mode: string;
  device_class?: string;
  state_version: number;
  target_goal: string;
  target_detail?: string | null;
  ui_language?: string;
  accommodations?: PlacementAccommodations | null;
  flags: string[];
  created_at: string;
  ruleset_version: string;
  /** Which test the attempt is. Absent on an attempt stored before stand-alone tests existed: a complete attempt. */
  entry_mode?: PlacementEntryMode;
  /** The candidate finished a complete attempt with the parts they had done. */
  finished_early?: boolean;
  ls_status: string;
  rd_status: string;
  lsn_status: string;
  spk_status: string;
  wrt_status: string;
  /** 1..5 for the part in progress (1 Language Systems, 2 Reading, 3 Listening,
   *  4 Speaking, 5 Writing), 6 when every part is complete. Absent on an
   *  engine that predates the field. */
  current_part?: number;
  has_result: boolean;
}

export interface PlacementDeliveryUnit {
  stimulus_id: string | null;
  stimulus_text: string | null;
  stimulus_type: string | null;
  audio_url: string | null;
  items: Array<{
    item_id: string;
    module: string;
    stem: string;
    options: Array<{ option_id: string; text: string }>;
  }>;
  deadline_at: string;
  module_complete: boolean;
  /** Full allowance for the unit in seconds (engine-owned). Optional so an
   *  engine that predates unit timing still parses. */
  time_budget_sec?: number;
  /** Null until the client calls startPlacementUnit. */
  started_at?: string | null;
  /** Listening only. */
  audio_duration_sec?: number | null;
  max_plays?: number | null;
  /** Listening only: how many times this unit's audio has already been started (survives a reload). */
  plays_used?: number | null;
  /** Number of the unit's first question inside its part, stamped by the server so the numbering survives a reload. */
  first_number?: number | null;
}

export type PlacementTechnicalReason =
  | 'audio_unavailable'
  | 'audio_decode_error'
  | 'audio_zero_duration'
  | 'media_timeout';

/** localStorage key holding the in-progress session id (fast path for resume
 *  and the dashboard card; the server's active-session answer is the truth). */
export const PLACEMENT_ACTIVE_SESSION_KEY = 'oet_placement_active_session';

/** The stored in-progress session id, or null (also when storage is blocked). */
export function readStoredPlacementSession(): string | null {
  try {
    return window.localStorage.getItem(PLACEMENT_ACTIVE_SESSION_KEY);
  } catch {
    return null;
  }
}

/** Stores (or, with null, clears) the in-progress session id. */
export function writeStoredPlacementSession(sessionId: string | null): void {
  try {
    if (sessionId) window.localStorage.setItem(PLACEMENT_ACTIVE_SESSION_KEY, sessionId);
    else window.localStorage.removeItem(PLACEMENT_ACTIVE_SESSION_KEY);
  } catch {
    // Storage blocked (private mode): the server still knows the open attempt.
  }
}

export interface PlacementDiagnosticArea {
  correct: number;
  total: number;
  strengths: string[];
  weaknesses: string[];
}

/** Prompt audio the candidate hears for a Speaking task (engine TaskAudio). */
export interface PlacementSpeakingTaskAudio {
  /** Engine-relative, e.g. "/api/media/audio/<task_id>.mp3" — resolve with
   *  resolvePlacementAudioUrl and fetch through fetchAuthorizedObjectUrl. */
  storagePath: string;
  durationSec: number;
}

export interface PlacementSpeakingTask {
  taskId: string;
  taskType: string;
  route: string;
  /** Candidate-safe instruction (the engine strips scripts). */
  prompt: string;
  prepSeconds?: number;
  speakingSeconds?: number;
  /** False when the candidate must hear, not read, the task. Undefined on an
   *  engine that predates the field. */
  candidateSeesText?: boolean;
  /** 'text_read_aloud' | 'audio_only_repeat' | 'text_prompt' |
   *  'audio_then_speak' | 'interlocutor_audio_then_speak'; '' when absent. */
  delivery: string;
  /** Null when the task has no prompt audio (yet). */
  audio: PlacementSpeakingTaskAudio | null;
  /** Recording attempts allowed for this task (two). Undefined on an older engine. */
  maxAttempts?: number;
  /** Attempts already uploaded for this task, so a reload keeps the count. */
  attemptsUsed?: number;
  /** Storage path of this task's most recent stored recording, so a reload with
   *  attempts used and nothing submitted can still submit it. Omitted by the
   *  server while there is none (and by an engine that predates the field). */
  lastStoragePath?: string;
  /** 1-based position of this task in the full 8-task route, so the "Response X
   *  of 8" label survives a reload (submitted tasks are omitted on resume).
   *  Absent on a server that predates the field. */
  responseNumber?: number;
  /** Size of the full route (8). Absent on a server that predates the field. */
  responseTotal?: number;
}

export interface PlacementWritingTask {
  taskId: string;
  taskType: string;
  route: string;
  prompt: string;
  minWords?: number;
  minutes?: number;
  /** Authoritative duration for the countdown (extra time already applied
   *  server-side); `minutes` is the same value rounded, for display only. */
  timeLimitSeconds?: number;
  /** Server-clock instant (ISO UTC) the candidate started this task; absent or
   *  null until started, and on a server that predates server-anchored clocks. */
  startedAt?: string | null;
  /** Server-clock deadline (ISO UTC) of this task, when it has been started. */
  deadlineAt?: string | null;
  /** Server-clock instant (ISO UTC) at response time, to correct for a skewed
   *  device clock. */
  serverNow?: string | null;
  /** `deadlineAt` expressed on THIS device's clock (corrected by the offset to
   *  `serverNow` at receipt), ready for a countdown. Null when the server sent
   *  no deadline. Derived on the client, never sent by the server. */
  clientDeadlineAt?: string | null;
  /** Last text the server holds for this task (autosave), so a refresh on another
   *  device or with cleared storage can restore it. */
  draft?: string | null;
}

// ── Result report ────────────────────────────────────────────────────

export interface PlacementSkillResult {
  /** 'RD' | 'LSN' | 'SPK' | 'WRT' — Language Systems is never a skill. */
  skill: string;
  /** 'measured' | 'insufficient_evidence' | 'not_measured' | 'processing'
   *  ('processing' = the assessment is still running). */
  status: string;
  band: string | null;
  range: [string, string] | null;
  notes: string[];
  /** The engine serializes camelCase; snake_case kept for older rows. */
  canDo?: string[];
  can_do?: string[];
  growthAreas?: string[];
  growth_areas?: string[];
}

/** One sub-skill indicator inside a skill. */
export interface PlacementSubskillItem {
  key: string;
  label: string;
  correct: number;
  total: number;
  /** 'items' (objective questions) | 'tasks' (Speaking / Writing tasks). */
  basis: string;
  /** 'strength' | 'developing' | 'priority' | 'not_enough_evidence'. */
  indicator: string;
}

export interface PlacementSubskillGroup {
  /** 'RD' | 'LSN' | 'SPK' | 'WRT'. */
  skill: string;
  items: PlacementSubskillItem[];
}

export interface PlacementActionStep {
  title: string;
  detail: string;
  skill: string;
}

/** Goal-specific study guidance. It never changes a level or a score. */
export interface PlacementGoalGuidance {
  goal: string;
  detail?: string | null;
  steps?: string[];
  note?: string | null;
}

/**
 * The engine serializes report-level fields in camelCase (with snake_case
 * aliases on deserialize only) while some nested fields stay snake_case —
 * every report reader must tolerate both (verified against live output).
 * Reports stored before the Final Closure release lack the newer fields
 * (`goal`, `subskills`, `strengths`, `priorities`, `actionPlan`,
 * `processing`): every one of them is optional.
 */
export interface PlacementResultReport {
  session_id: string;
  sessionId?: string;
  profile_type?: string;
  profileType?: string;
  rulesetVersion?: string;
  skills: PlacementSkillResult[];
  headline: { kind: string; band: string | null; range: [string, string] | null };
  confidence: string;
  confidence_reasons?: string[];
  confidenceReasons?: string[];
  readiness: {
    target: string;
    text: string;
    disclaimer: string;
    /** The engine serializes camelCase; snake_case kept for older rows. */
    currency_note?: string | null;
    currencyNote?: string | null;
  } | null;
  retest_advice?: string;
  retestAdvice?: string;
  wording_version?: string;
  wordingVersion?: string;
  generated_at?: string;
  generatedAt?: string;
  /** True while Speaking / Writing are still being assessed. */
  processing?: boolean;
  goal?: PlacementGoalGuidance | null;
  subskills?: PlacementSubskillGroup[];
  strengths?: string[];
  priorities?: string[];
  actionPlan?: PlacementActionStep[];
  /** Grammar/Vocabulary diagnostics — never a fifth skill. */
  diagnostics?: {
    /** Grammar vs vocabulary breakdown (engine D-032); absent on older reports. */
    language_systems?: {
      grammar?: PlacementDiagnosticArea;
      vocabulary?: PlacementDiagnosticArea;
    } | null;
    /** Construct-level Language Systems diagnostic present on every report. */
    languageSystems?: {
      band?: string | null;
      range?: [string, string] | null;
      constructsStrong?: string[];
      constructsWeak?: string[];
    };
    pronunciationNotes?: string[];
    fluencyNotes?: string[];
  };
}

/** The exact notes the engine leads a non-measured Speaking/Writing skill with (kept equal to `PlacementLimits` in the backend).
 *  Matched exactly: any other insufficient-evidence note is a real evidence gap and is shown as-is. */
export const PLACEMENT_ASSESSING_NOTE = 'Being assessed - your result appears here in a moment.';
export const PLACEMENT_TECHNICAL_NOTE =
  'This part could not be assessed because of a technical problem on our side. Your answer is saved: select Retry assessment to try again at no cost.';
export const PLACEMENT_NOT_ASSESSABLE_NOTE =
  "This part could not be assessed because the response was blank, silent or unreadable. You can take this skill's test again at any time.";

/** True when a part ended in a technical problem the candidate can retry (it arrives as a skill still "processing"). */
export function placementReportNeedsRetry(report: PlacementResultReport | null | undefined): boolean {
  return (report?.skills ?? []).some(
    (skill) => skill.status !== 'measured' && (skill.notes ?? []).includes(PLACEMENT_TECHNICAL_NOTE),
  );
}

/** True while any part of the report is still being assessed. */
export function isPlacementReportProcessing(report: PlacementResultReport | null | undefined): boolean {
  if (!report) return false;
  return report.processing === true || (report.skills ?? []).some((skill) => skill.status === 'processing');
}

// ── History ──────────────────────────────────────────────────────────

export interface PlacementHistorySkill {
  skill: string;
  status: string;
  band: string | null;
  /** Display text such as "B1-B2"; null when the skill has a single band. */
  range: string | null;
  /** True when this skill has no assessed result (a response that could not be assessed, or a technical outcome the
   *  candidate can retry): not measured, not a gap. */
  notAssessed?: boolean;
}

export type PlacementChangeKind = 'up' | 'down' | 'same' | 'new' | 'unknown';

export interface PlacementHistorySkillChange {
  skill: string;
  previousBand: string | null;
  band: string | null;
  change: PlacementChangeKind;
}

export interface PlacementHistoryChange {
  previousResultId: string;
  previousCreatedAt: string;
  skills: PlacementHistorySkillChange[];
  headlineChange: string | null;
  /** False when the two attempts were produced by different method versions and
   *  must not be compared. Absent on a server that predates the field (treated
   *  as comparable, as before). */
  comparable?: boolean;
  /** Plain-language reason shown when `comparable` is false. */
  comparableNote?: string | null;
}

export interface PlacementHistoryItem {
  id: string;
  sessionId: string;
  /** The assessment method that produced this attempt (for example "2.1.0-beta"). */
  methodVersion?: string | null;
  rulesetVersion: string;
  /** 'completed' | 'partial' | 'processing'. */
  status: string;
  createdAt: string;
  wordingVersion: string | null;
  targetGoal: string | null;
  confidence: string | null;
  headlineKind: string | null;
  headlineBand: string | null;
  headlineRange: string | null;
  skills: PlacementHistorySkill[];
  changeSincePrevious: PlacementHistoryChange | null;
  retestAdvice: string | null;
  processing: boolean;
}

// ── Helpers ──────────────────────────────────────────────────────────

function asString(value: unknown): string | null {
  return typeof value === 'string' && value.length > 0 ? value : null;
}

/** First argument that is a finite number — lets a reader accept both wire spellings. */
function firstNumber(...values: unknown[]): number | undefined {
  for (const value of values) {
    if (typeof value === 'number' && Number.isFinite(value)) return value;
  }
  return undefined;
}

/** A band range on the wire is either ["B1","B2"] or already text. */
function rangeText(value: unknown): string | null {
  if (Array.isArray(value)) {
    const from = value[0];
    const to = value[1];
    if (typeof from === 'string' && typeof to === 'string' && from && to) return from === to ? from : `${from}–${to}`;
    return null;
  }
  return asString(value);
}

/** A server instant (ISO 8601) as epoch milliseconds, or null when it does not
 *  parse. Nanosecond fractions are trimmed to three digits (Safari rejects more)
 *  and a value with no zone designator is read as UTC, never as device-local. */
function parseServerInstant(value: unknown): number | null {
  if (typeof value !== 'string' || value.length === 0) return null;
  let text = value.replace(/(\.\d{3})\d+/, '$1');
  if (!/(?:[zZ]|[+-]\d{2}:?\d{2})$/.test(text)) text = `${text}Z`;
  const parsed = Date.parse(text);
  return Number.isNaN(parsed) ? null : parsed;
}

/**
 * A server-issued deadline expressed on THIS device's clock. The time left at
 * the moment the response arrived is `deadline - serverNow`; adding it to the
 * local arrival time makes the countdown immune to a skewed device clock, and
 * (because the deadline is stamped by the server) to cleared storage, another
 * device or a private window. Without `serverNow` the deadline is used as an
 * absolute instant. Null when there is no usable deadline.
 */
export function clientDeadlineFromServer(
  deadlineAt: string | null | undefined,
  serverNow: string | null | undefined,
  receivedAtMs: number,
): string | null {
  const deadline = parseServerInstant(deadlineAt);
  if (deadline === null) return null;
  const now = parseServerInstant(serverNow);
  const clientDeadline = now === null ? deadline : receivedAtMs + (deadline - now);
  return Number.isFinite(clientDeadline) ? new Date(clientDeadline).toISOString() : null;
}

/** The error code the API attached to a failed call, when it is an API error. */
export function placementErrorCode(error: unknown): string | null {
  return isApiError(error) ? error.code : null;
}

/** HTTP 409 `placement_attempt_limit`: a third recording for one Speaking task. */
export function isPlacementAttemptLimitError(error: unknown): boolean {
  return placementErrorCode(error) === 'placement_attempt_limit';
}

/** The attempt (or one of its parts) no longer exists on the server. */
export function isPlacementNotFoundError(error: unknown): boolean {
  return isApiError(error) && (error.status === 404 || error.code === 'placement_not_found');
}

export async function fetchPlacementStatus(): Promise<PlacementStatus> {
  return apiRequest<PlacementStatus>('/v1/placement/status');
}

/**
 * Times one small authenticated request, for the readiness check. No retries:
 * a retry would hide the very slowness the check is there to report.
 */
export async function probePlacementConnection(): Promise<{ ok: boolean; elapsedMs: number }> {
  const startedAt = performance.now();
  try {
    await apiRequest('/v1/placement/status', undefined, { maxRetries: 0, timeoutMs: 8_000 });
    return { ok: true, elapsedMs: Math.round(performance.now() - startedAt) };
  } catch {
    return { ok: false, elapsedMs: Math.round(performance.now() - startedAt) };
  }
}

// ── Client telemetry ─────────────────────────────────────────────────

/** The event types the server accepts; it ignores anything else. */
export type PlacementTelemetryType =
  | 'readiness_result'
  | 'mic_denied'
  | 'mic_quiet'
  | 'mic_clipping'
  | 'recorder_unsupported'
  | 'upload_failed'
  | 'upload_retry'
  | 'prompt_audio_failed'
  | 'autosave_error'
  | 'auto_submit'
  | 'slow_request'
  | 'resume_server_wins'
  | 'leave_confirm';

export interface PlacementTelemetryEvent {
  type: PlacementTelemetryType;
  sessionId?: string | null;
  /** 'LS' | 'RD' | 'LSN' | 'SPK' | 'WRT'. */
  module?: string;
  taskId?: string;
  /** Short machine string (at most 40 characters), never free text or candidate content. */
  code?: string;
  /** An integer measure (milliseconds, a count, a percentage). */
  value?: number;
}

/** One failure streak sends at most one event of the same kind (type, module, task and code) per this window. */
const TELEMETRY_DEBOUNCE_MS = 30_000;
const telemetryLastSent = new Map<string, number>();

/**
 * Fire-and-forget failure telemetry for the placement journey. It never throws,
 * never blocks the UI, never retries (a lost event is fine) and swallows every
 * error, including 404 / 405 from a server that predates the route. A repeated
 * event of the same type inside 30 seconds is dropped.
 */
export function reportPlacementEvent(event: PlacementTelemetryEvent): void {
  try {
    if (typeof window === 'undefined') return;
    const now = Date.now();
    const key = `${event.type}|${event.module ?? ''}|${event.taskId ?? ''}|${event.code ?? ''}`;
    const last = telemetryLastSent.get(key);
    if (last !== undefined && now - last < TELEMETRY_DEBOUNCE_MS) return;
    telemetryLastSent.set(key, now);

    const entry: Record<string, string | number> = { type: event.type };
    if (event.module) entry.module = event.module.slice(0, 8);
    if (event.taskId) entry.taskId = event.taskId.slice(0, 64);
    if (event.code) entry.code = event.code.replace(/[^A-Za-z0-9_.:-]/g, '_').slice(0, 40);
    if (typeof event.value === 'number' && Number.isFinite(event.value)) entry.value = Math.round(event.value);

    const body: Record<string, unknown> = { events: [entry] };
    if (event.sessionId) body.sessionId = event.sessionId;

    void apiRequest(
      '/v1/placement/telemetry',
      { method: 'POST', body: JSON.stringify(body), keepalive: true },
      { maxRetries: 0, timeoutMs: 5_000 },
    ).catch(() => undefined);
  } catch {
    // Telemetry must never disturb the candidate.
  }
}

export type PlacementDeviceClass = 'mobile' | 'tablet' | 'desktop';

/** Pure rule: a narrow viewport is mobile; a mid-width viewport is a tablet
 *  only when its primary pointer is touch (a small desktop window is not). */
export function derivePlacementDeviceClass(viewportWidth: number, coarsePointer: boolean): PlacementDeviceClass {
  if (viewportWidth < 768) return 'mobile';
  if (viewportWidth < 1024 && coarsePointer) return 'tablet';
  return 'desktop';
}

/** Reads the live viewport; guards window/matchMedia for SSR. */
export function detectPlacementDeviceClass(): PlacementDeviceClass {
  if (typeof window === 'undefined' || !Number.isFinite(window.innerWidth)) return 'desktop';
  const coarse =
    typeof window.matchMedia === 'function'
      ? window.matchMedia('(pointer: coarse)').matches
      : typeof navigator !== 'undefined' && navigator.maxTouchPoints > 0;
  return derivePlacementDeviceClass(window.innerWidth, coarse);
}

export async function createPlacementSession(
  options: { goal?: PlacementGoal; detail?: string; entryMode?: PlacementEntryMode } = {},
): Promise<{ sessionId: string; rulesetVersion: string }> {
  const detail = (options.detail ?? '').trim().slice(0, PLACEMENT_GOAL_DETAIL_MAX);
  const body: Record<string, string> = {
    targetGoal: options.goal ?? PLACEMENT_DEFAULT_GOAL,
    deviceClass: detectPlacementDeviceClass(),
  };
  if (detail) body.targetDetail = detail;
  if (options.entryMode && options.entryMode !== 'complete') body.entryMode = options.entryMode;
  // `maxRetries: 0`: creating a session is not idempotent, so a silent replay after a network blip could
  // open a second attempt; the screen shows the error and the candidate presses Start again.
  const created = await apiRequest<ApiRecord>(
    '/v1/placement/session',
    {
      method: 'POST',
      body: JSON.stringify(body),
    },
    { maxRetries: 0 },
  );
  return {
    sessionId: String(created.session_id ?? ''),
    rulesetVersion: String(created.ruleset_version ?? 'unknown'),
  };
}

export async function fetchPlacementSessionState(sessionId: string): Promise<PlacementSessionState> {
  return apiRequest<PlacementSessionState>(`/v1/placement/session/${encodeURIComponent(sessionId)}`);
}

/** The learner's newest unfinished attempt on any device, or null. */
export async function fetchPlacementActiveSession(): Promise<PlacementSessionState | null> {
  const payload = await apiRequest<ApiRecord | null | undefined>('/v1/placement/session/active');
  const session = payload ? payload.session : null;
  if (!session || typeof session !== 'object') return null;
  return session as PlacementSessionState;
}

export async function startPlacementModule(sessionId: string, module: PlacementModule): Promise<PlacementDeliveryUnit> {
  return apiRequest<PlacementDeliveryUnit>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/module/${encodeURIComponent(module)}/start`,
    { method: 'POST' },
  );
}

export async function submitPlacementResponses(
  sessionId: string,
  responses: Array<{
    itemId: string;
    selectedOptionId: string | null;
    responseMs: number;
    /** True when the countdown ran out and the screen submitted the answer
     *  itself; sent on the wire as `timed_out`. */
    timedOut?: boolean;
  }>,
  replayCount = 0,
): Promise<{ next: PlacementDeliveryUnit | null }> {
  // `maxRetries: 0`: a silent replay of a write can make a slow submit look
  // frozen for ~90 s; the screen keeps the answer and offers a manual retry.
  return apiRequest<{ next: PlacementDeliveryUnit | null }>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/responses`,
    {
      method: 'POST',
      body: JSON.stringify({
        responses: responses.map((r) => ({
          item_id: r.itemId,
          selected_option_id: r.selectedOptionId,
          response_ms: r.responseMs,
          ...(r.timedOut ? { timed_out: true } : {}),
        })),
        replay_count: replayCount,
      }),
    },
    { maxRetries: 0 },
  );
}

/**
 * Start the server clock on the module's current unit — call it when the
 * unit is actually usable (Listening: once audio playback has begun), so
 * buffering is never charged to the candidate. Idempotent engine-side.
 * Returns the updated unit, or null if this engine predates unit timing.
 */
export async function startPlacementUnit(
  sessionId: string,
  module: PlacementModule,
): Promise<PlacementDeliveryUnit | null> {
  try {
    return await apiRequest<PlacementDeliveryUnit>(
      `/v1/placement/session/${encodeURIComponent(sessionId)}/module/${encodeURIComponent(module)}/unit/start`,
      { method: 'POST' },
    );
  } catch {
    // Older engine without the start route: the build-time deadline (which
    // already carries a load allowance) stays authoritative.
    return null;
  }
}

/**
 * Records one audio start on the current unit so the replay allowance does
 * not reset when the page reloads. Best effort: a failed report never blocks
 * playback or the submit, and an answer from a unit the engine has already
 * moved past is ignored server-side.
 */
export async function recordPlacementUnitPlay(
  sessionId: string,
  module: PlacementModule,
  unitKey: string,
  playNumber?: number,
): Promise<number | null> {
  const path = `/v1/placement/session/${encodeURIComponent(sessionId)}/module/${encodeURIComponent(module)}/unit/play`;
  // The play number makes a retried report idempotent (the same play is never counted twice). Both spellings
  // are sent so the field binds whichever naming style the server reads.
  const body = JSON.stringify({
    unitKey,
    unit_key: unitKey,
    ...(playNumber && playNumber > 0 ? { playNumber, play_number: playNumber } : {}),
  });
  for (let attempt = 1; attempt <= 3; attempt += 1) {
    try {
      const unit = await apiRequest<{ plays_used?: number | null }>(path, { method: 'POST', body }, { maxRetries: 0 });
      return typeof unit?.plays_used === 'number' ? unit.plays_used : null;
    } catch (error) {
      // The unit is gone (the engine moved on) or the route does not exist: nothing to record.
      if (isApiError(error) && (error.status === 404 || error.status === 405)) return null;
      if (attempt < 3) await waitMs(300 * attempt);
    }
  }
  return null;
}

function waitMs(ms: number): Promise<void> {
  return new Promise((resolve) => {
    setTimeout(resolve, ms);
  });
}

/**
 * Tells the server that the current unit's audio has started and keeps trying (four short attempts) when the request
 * fails or loses a race with another request of the same attempt. `ok` is true only when the server answered (or
 * the unit is no longer current), so the caller knows whether the start is on record; the unit it returns carries
 * the server's deadline. A failed acknowledgement never blocks the candidate: the answers stay on screen and the
 * submit sends the acknowledgement again before it asks the server to accept them.
 */
export async function acknowledgePlacementUnitStart(
  sessionId: string,
  module: PlacementModule,
): Promise<{ unit: PlacementDeliveryUnit | null; ok: boolean }> {
  const path = `/v1/placement/session/${encodeURIComponent(sessionId)}/module/${encodeURIComponent(module)}/unit/start`;
  for (let attempt = 1; attempt <= 4; attempt += 1) {
    try {
      const unit = await apiRequest<PlacementDeliveryUnit>(path, { method: 'POST' }, { maxRetries: 0 });
      return { unit, ok: true };
    } catch (error) {
      // No current unit (the engine moved on) or an engine without the route: there is nothing to acknowledge.
      if (isApiError(error) && (error.status === 404 || error.status === 405)) return { unit: null, ok: true };
      if (attempt < 4) await waitMs(300 * attempt);
    }
  }
  return { unit: null, ok: false };
}

/** Report that the current unit's media could not be delivered. The unit is
 *  excluded from scoring and the engine serves a replacement. */
export async function reportPlacementUnitTechnical(
  sessionId: string,
  module: PlacementModule,
  reason: PlacementTechnicalReason,
): Promise<{ next: PlacementDeliveryUnit | null }> {
  // Each report counts toward the repeated-failure limit, so it is never
  // replayed silently; the screen offers a manual reload instead.
  return apiRequest<{ next: PlacementDeliveryUnit | null }>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/module/${encodeURIComponent(module)}/unit/technical`,
    { method: 'POST', body: JSON.stringify({ reason }) },
    { maxRetries: 0 },
  );
}

/** Where the background assessment of Speaking / Writing stands. */
export interface PlacementResultStatus {
  sessionId: string;
  /** Every part has been submitted. */
  complete: boolean;
  /** Every submitted Speaking / Writing response has been assessed. */
  assessed: boolean;
  speakingRatings: number;
  writingRatings: number;
  speakingSubmitted: number;
  writingSubmitted: number;
  pendingAssessment: number;
  /** Pending responses waiting for an automatic retry after a provider problem. */
  retrying: number;
  nextRetryAt: string | null;
  /** The server's clock when this was read: the countdown is drawn from it, never from the browser's clock. */
  serverNow: string | null;
  /** When the final submission was stored (the start of the service clock). */
  submittedAt: string | null;
  /** The persisted server deadline of the service target. A refresh, an exit or a new sign-in never moves it. */
  resultsDueAt: string | null;
  /** The service target in minutes (an admin setting; 20 by default). */
  targetMinutes: number;
  /** True once the target has passed and the result is still not ready (never a restarted countdown). */
  delayed: boolean;
  /** True when a part ended in a technical outcome the candidate can retry at no cost. */
  canRetry: boolean;
  /** Committed results per skill (a validated score or an honest "could not be assessed" outcome). */
  skills: PlacementSkillProgress[];
}

export interface PlacementSkillProgress {
  skill: 'SPK' | 'WRT';
  total: number;
  committed: number;
  state: 'waiting' | 'assessing' | 'retrying' | 'done';
}

export async function fetchPlacementResultStatus(sessionId: string): Promise<PlacementResultStatus> {
  const status = await apiRequest<ApiRecord>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/result/status`,
  );
  return {
    sessionId: String(status.session_id ?? status.sessionId ?? sessionId),
    complete: status.complete === true,
    assessed: status.assessed === true,
    speakingRatings: firstNumber(status.speaking_ratings, status.speakingRatings) ?? 0,
    writingRatings: firstNumber(status.writing_ratings, status.writingRatings) ?? 0,
    speakingSubmitted: firstNumber(status.speaking_submitted, status.speakingSubmitted) ?? 0,
    writingSubmitted: firstNumber(status.writing_submitted, status.writingSubmitted) ?? 0,
    pendingAssessment: firstNumber(status.pending_assessment, status.pendingAssessment) ?? 0,
    retrying: firstNumber(status.retrying) ?? 0,
    nextRetryAt: typeof (status.next_retry_at ?? status.nextRetryAt) === 'string' ? String(status.next_retry_at ?? status.nextRetryAt) : null,
    serverNow: asString(status.server_now ?? status.serverNow),
    submittedAt: asString(status.submitted_at ?? status.submittedAt),
    resultsDueAt: asString(status.results_due_at ?? status.resultsDueAt),
    targetMinutes: firstNumber(status.target_minutes, status.targetMinutes) ?? 20,
    delayed: status.delayed === true,
    canRetry: (status.can_retry ?? status.canRetry) === true,
    skills: (Array.isArray(status.skills) ? (status.skills as unknown[]) : []).map((entry) => {
      const item = asRecord(entry);
      const state = String(item.state ?? 'waiting');
      return {
        skill: item.skill === 'WRT' ? 'WRT' : 'SPK',
        total: firstNumber(item.total) ?? 0,
        committed: firstNumber(item.committed) ?? 0,
        state: (['waiting', 'assessing', 'retrying', 'done'].includes(state) ? state : 'waiting') as PlacementSkillProgress['state'],
      };
    }),
  };
}

/** The candidate's own "Retry assessment": restarts, at no cost and with no new test, the parts whose automatic retries
 *  ended. The saved responses are reused. */
export async function retryPlacementAssessment(sessionId: string): Promise<void> {
  await apiRequest<ApiRecord>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/result/retry`,
    { method: 'POST' },
    { maxRetries: 0 },
  );
}

export async function fetchPlacementReceptiveResult(sessionId: string): Promise<PlacementResultReport> {
  return apiRequest<PlacementResultReport>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/result/receptive`,
  );
}

/** The candidate's downloadable Placement Test report (PDF): the same data as the result screen. */
export async function fetchPlacementResultPdf(sessionId: string): Promise<Blob> {
  return fetchAuthorizedBlob(`/v1/placement/session/${encodeURIComponent(sessionId)}/result/pdf`);
}

export async function fetchPlacementFullResult(sessionId: string): Promise<PlacementResultReport> {
  return apiRequest<PlacementResultReport>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/result/full`,
  );
}

/** The report so far for an attempt that is still open: every skill with evidence, every other skill labelled
 *  as not assessed, no overall level. Reading it never finishes or changes the attempt. */
export async function fetchPlacementProgressResult(sessionId: string): Promise<PlacementResultReport> {
  return apiRequest<PlacementResultReport>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/result/progress`,
  );
}

/** Finish a complete attempt with the parts done: the rest is reported as not assessed. Idempotent. */
export async function finishPlacementAttempt(sessionId: string): Promise<void> {
  await apiRequest<ApiRecord>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/finish`,
    { method: 'POST' },
    { maxRetries: 0 },
  );
}

const PLACEMENT_MODE_STATUSES: readonly PlacementModeStatus[] = ['not_started', 'in_progress', 'submitted', 'result_available'];

/** Where each of the five ways of taking the test stands for this candidate (the landing page). Always returns
 *  one line per way, in the order complete, listening, reading, speaking, writing, even from an older server. */
export async function fetchPlacementOverview(): Promise<PlacementModeOverview[]> {
  const order: PlacementEntryMode[] = ['complete', 'listening', 'reading', 'speaking', 'writing'];
  let lines: unknown[] = [];
  try {
    const payload = await apiRequest<ApiRecord>('/v1/placement/overview');
    lines = Array.isArray(payload?.modes) ? (payload.modes as unknown[]) : [];
  } catch (error) {
    // A server that predates the overview answers 404/405: every way reads as "not started".
    if (!(isApiError(error) && (error.status === 404 || error.status === 405))) throw error;
  }
  return order.map((mode) => {
    const line = asRecord(lines.find((entry) => asRecord(entry).mode === mode));
    const status = String(line.status ?? 'not_started') as PlacementModeStatus;
    return {
      mode,
      status: PLACEMENT_MODE_STATUSES.includes(status) ? status : 'not_started',
      sessionId: typeof line.session_id === 'string' ? line.session_id : null,
      resultSessionId: typeof line.result_session_id === 'string' ? line.result_session_id : null,
      completedParts: typeof line.completed_parts === 'number' ? line.completed_parts : 0,
      totalParts: typeof line.total_parts === 'number' ? line.total_parts : 0,
    };
  });
}

function readHistorySkills(value: unknown): PlacementHistorySkill[] {
  const list: unknown[] = Array.isArray(value) ? value : [];
  return list.map((entry) => {
    const skill = asRecord(entry);
    return {
      skill: String(skill.skill ?? ''),
      status: String(skill.status ?? ''),
      band: asString(skill.band),
      range: rangeText(skill.range),
      notAssessed: skill.notAssessed === true,
    };
  });
}

function readHistoryChange(value: unknown): PlacementHistoryChange | null {
  if (!value || typeof value !== 'object') return null;
  const change = asRecord(value);
  const known: ReadonlySet<string> = new Set(['up', 'down', 'same', 'new', 'unknown']);
  const skillList: unknown[] = Array.isArray(change.skills) ? change.skills : [];
  return {
    previousResultId: String(change.previousResultId ?? ''),
    previousCreatedAt: String(change.previousCreatedAt ?? ''),
    skills: skillList.map((entry) => {
      const skill = asRecord(entry);
      const kind = String(skill.change ?? 'unknown');
      return {
        skill: String(skill.skill ?? ''),
        previousBand: asString(skill.previousBand),
        band: asString(skill.band),
        change: (known.has(kind) ? kind : 'unknown') as PlacementChangeKind,
      };
    }),
    headlineChange: asString(change.headlineChange),
    comparable: typeof change.comparable === 'boolean' ? change.comparable : undefined,
    comparableNote: asString(change.comparableNote),
  };
}

export async function fetchPlacementHistory(): Promise<PlacementHistoryItem[]> {
  const rows = await apiRequest<ApiRecord[]>('/v1/placement/history');
  return (Array.isArray(rows) ? rows : []).map((row) => {
    const status = String(row.status ?? '');
    return {
      id: String(row.id ?? ''),
      sessionId: String(row.sessionId ?? ''),
      methodVersion: asString(row.methodVersion),
      rulesetVersion: String(row.rulesetVersion ?? 'unknown'),
      status,
      createdAt: String(row.createdAt ?? ''),
      wordingVersion: asString(row.wordingVersion),
      targetGoal: asString(row.targetGoal),
      confidence: asString(row.confidence),
      headlineKind: asString(row.headlineKind),
      headlineBand: asString(row.headlineBand),
      headlineRange: rangeText(row.headlineRange),
      skills: readHistorySkills(row.skills),
      changeSincePrevious: readHistoryChange(row.changeSincePrevious),
      retestAdvice: asString(row.retestAdvice),
      processing: row.processing === true || status === 'processing',
    };
  });
}

export async function fetchPlacementStoredResult(resultId: string): Promise<PlacementResultReport> {
  return apiRequest<PlacementResultReport>(`/v1/placement/history/${encodeURIComponent(resultId)}`);
}

// ── Speaking ─────────────────────────────────────────────────────────

export async function fetchPlacementSpeakingTasks(sessionId: string): Promise<PlacementSpeakingTask[]> {
  const payload = await apiRequest<ApiRecord[]>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/speaking/tasks`,
  );
  // The engine serializes SpeakingTask directly: identity fields stay
  // snake_case (task_id, task_type) but the timing fields are renamed
  // camelCase (prepSeconds, maxSpeakSeconds) and the prompt audio is a nested
  // { storagePath, durationSec }. Read both spellings. Tasks already submitted
  // are omitted on a resume.
  return (Array.isArray(payload) ? payload : []).map((task) => {
    const audio = asRecord(task.audio);
    const storagePath = asString(audio.storagePath) ?? asString(audio.storage_path);
    const seesText = task.candidate_sees_text ?? task.candidateSeesText;
    return {
      taskId: String(task.task_id ?? task.taskId ?? ''),
      taskType: String(task.task_type ?? task.taskType ?? ''),
      route: String(task.route ?? ''),
      prompt: String(task.prompt ?? ''),
      prepSeconds: firstNumber(task.prepSeconds, task.prep_seconds),
      speakingSeconds: firstNumber(task.maxSpeakSeconds, task.max_speak_seconds, task.speaking_seconds),
      candidateSeesText: typeof seesText === 'boolean' ? seesText : undefined,
      delivery: String(task.delivery ?? ''),
      audio: storagePath
        ? { storagePath, durationSec: firstNumber(audio.durationSec, audio.duration_sec) ?? 0 }
        : null,
      maxAttempts: firstNumber(task.maxAttempts, task.max_attempts),
      attemptsUsed: firstNumber(task.attemptsUsed, task.attempts_used),
      lastStoragePath: asString(task.lastStoragePath ?? task.last_storage_path) ?? undefined,
      responseNumber: firstNumber(task.responseNumber, task.response_number),
      responseTotal: firstNumber(task.responseTotal, task.response_total),
    };
  });
}

/** Prompt-audio plays a Speaking task allows: sentence reconstruction is a
 *  one-shot memory task, every other audio task may be heard twice (matches
 *  the engine's standalone client). */
export function speakingPromptMaxPlays(taskType: string): number {
  return taskType === 'sentence_reconstruction' ? 1 : 2;
}

/** True when the candidate must hear the task (not read it) — its prompt audio
 *  is required, so missing audio is a fault, never a silent screen. */
export function speakingTaskExpectsAudio(task: Pick<PlacementSpeakingTask, 'candidateSeesText' | 'delivery'>): boolean {
  // `includes`, not `startsWith`: the 12 simulated-interaction tasks are
  // delivered as 'interlocutor_audio_then_speak' (and the candidate sees text).
  return task.candidateSeesText === false || task.delivery.includes('audio');
}

/** What the server measured about a clip. Null where a measure was not reported. */
export interface PlacementRecordingMetrics {
  durationSec: number | null;
  clippingRatio: number | null;
  speechRatio: number | null;
  container: string;
  metricsProvenance: string;
  sizeBytes: number | null;
}

/** A Speaking attempt the server stored (at most two per task). */
export interface PlacementUploadedRecording {
  storagePath: string;
  durationSec: number | null;
  container: string;
  metricsProvenance: string;
  metrics: PlacementRecordingMetrics;
  /** 1-based number of this attempt for the task. */
  attempt: number | null;
  maxAttempts: number | null;
  attemptsLeft: number | null;
}

/** A readiness clip: measured and discarded, never stored or scored. */
export interface PlacementReadinessProbe {
  metrics: PlacementRecordingMetrics;
}

export type PlacementUploadTarget = { sessionId: string; taskId: string } | { purpose: 'readiness' };

function readRecordingMetrics(raw: unknown): PlacementRecordingMetrics {
  const metrics = asRecord(raw);
  return {
    durationSec: firstNumber(metrics.duration_sec, metrics.durationSec) ?? null,
    clippingRatio: firstNumber(metrics.clipping_ratio, metrics.clippingRatio) ?? null,
    speechRatio: firstNumber(metrics.speech_ratio, metrics.speechRatio) ?? null,
    container: String(metrics.container ?? 'unknown'),
    metricsProvenance: String(metrics.metrics_provenance ?? metrics.metricsProvenance ?? 'unparsed'),
    sizeBytes: firstNumber(metrics.size_bytes, metrics.sizeBytes) ?? null,
  };
}

/**
 * Upload a recording. With `{ sessionId, taskId }` it is a Speaking attempt
 * (at most two per task; a third answers HTTP 409 `placement_attempt_limit`,
 * see isPlacementAttemptLimitError). With `{ purpose: 'readiness' }` the server
 * only measures the clip and discards it.
 */
export function uploadPlacementRecording(
  file: Blob,
  fileName: string,
  target: { sessionId: string; taskId: string },
): Promise<PlacementUploadedRecording>;
export function uploadPlacementRecording(
  file: Blob,
  fileName: string,
  target: { purpose: 'readiness' },
): Promise<PlacementReadinessProbe>;
export async function uploadPlacementRecording(
  file: Blob,
  fileName: string,
  target: PlacementUploadTarget,
): Promise<PlacementUploadedRecording | PlacementReadinessProbe> {
  const body = new FormData();
  body.append('file', file, fileName);
  if ('purpose' in target) {
    body.append('purpose', target.purpose);
  } else {
    body.append('sessionId', target.sessionId);
    body.append('taskId', target.taskId);
  }
  // `json: false` is load-bearing: getHeaders defaults to setting
  // Content-Type: application/json, which overwrites the browser's generated
  // multipart boundary and makes the .NET IFormFile binder reject the upload
  // with a bodiless 415. Every other FormData call site opts out the same way.
  // The longer timeout matches the other recording uploads — the 30s default
  // aborts a large recording on mobile data mid-flight. `maxRetries: 0`: the
  // server counts every stored attempt, so a silent automatic replay must never
  // be able to spend the candidate's second attempt; the screen offers a retry.
  const uploaded = await apiRequest<ApiRecord>('/v1/placement/upload', {
    method: 'POST',
    body,
  }, { json: false, timeoutMs: 90_000, maxRetries: 0 });
  const metrics = readRecordingMetrics(uploaded.metrics);
  if ('purpose' in target) return { metrics };
  return {
    storagePath: String(uploaded.storage_path ?? uploaded.storagePath ?? ''),
    durationSec: metrics.durationSec,
    container: metrics.container,
    metricsProvenance: metrics.metricsProvenance,
    metrics,
    attempt: firstNumber(uploaded.attempt) ?? null,
    maxAttempts: firstNumber(uploaded.max_attempts, uploaded.maxAttempts) ?? null,
    attemptsLeft: firstNumber(uploaded.attempts_left, uploaded.attemptsLeft) ?? null,
  };
}

/** What the server did with a submitted Speaking / Writing response. */
export type PlacementSubmitStatus = 'assessing' | 'rated' | 'not_assessable';

export interface PlacementSubmitResult {
  accepted: boolean;
  taskId: string | null;
  /** 'assessing' is the normal state: assessment runs in the background. */
  status: PlacementSubmitStatus;
  usable: boolean | null;
  ratingId: string | null;
}

const SUBMIT_STATUSES: ReadonlySet<string> = new Set(['assessing', 'rated', 'not_assessable']);

function readSubmitResult(payload: ApiRecord): PlacementSubmitResult {
  const raw = String(payload.status ?? '');
  return {
    accepted: payload.accepted === true,
    taskId: asString(payload.task_id ?? payload.taskId),
    status: SUBMIT_STATUSES.has(raw) ? (raw as PlacementSubmitStatus) : 'assessing',
    usable: typeof payload.usable === 'boolean' ? payload.usable : null,
    ratingId: asString(payload.rating_id ?? payload.ratingId),
  };
}

export async function submitPlacementSpeaking(
  sessionId: string,
  taskId: string,
  storagePath: string,
  options: {
    /** How many uploads of this task's recording failed before one succeeded;
     *  sent only when above zero. */
    uploadFailures?: number;
  } = {},
): Promise<PlacementSubmitResult> {
  const body: Record<string, string | number> = { storagePath };
  if (typeof options.uploadFailures === 'number' && options.uploadFailures > 0) {
    body.uploadFailures = Math.round(options.uploadFailures);
  }
  // `maxRetries: 0`: the screen keeps the saved recording and offers a manual retry.
  const payload = await apiRequest<ApiRecord>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/speaking/${encodeURIComponent(taskId)}/submit`,
    { method: 'POST', body: JSON.stringify(body) },
    { maxRetries: 0 },
  );
  return readSubmitResult(payload);
}

/**
 * A Speaking response whose recording cannot be found on the server (both attempts used, nothing stored to
 * submit). The server closes it as a response that could not be assessed (an honest outcome) and the test goes on, so the
 * candidate is never stuck. A stored recording is refused here: it has to be submitted instead.
 */
export async function reportPlacementSpeakingUnavailable(
  sessionId: string,
  taskId: string,
): Promise<PlacementSubmitResult> {
  const payload = await apiRequest<ApiRecord>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/speaking/${encodeURIComponent(taskId)}/unavailable`,
    { method: 'POST' },
    { maxRetries: 0 },
  );
  return readSubmitResult(payload);
}

// ── Writing ──────────────────────────────────────────────────────────

export async function fetchPlacementWritingTasks(sessionId: string): Promise<PlacementWritingTask[]> {
  const payload = await apiRequest<ApiRecord[]>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/writing/tasks`,
  );
  // The arrival time anchors every server-issued deadline below to this device's clock.
  const receivedAtMs = Date.now();
  // WritingTask is serialized directly too: the time limit is camelCase
  // (timeLimitSeconds, extra time already applied) and the word guidance is a
  // nested { min, max } object. Newer servers also send the per-task clock
  // (startedAt / deadlineAt / serverNow) and the last saved draft; every one of
  // those is optional.
  return (Array.isArray(payload) ? payload : []).map((task) => {
    const guidance = (task.word_guidance ?? task.wordGuidance ?? null) as ApiRecord | null;
    const limitSeconds = firstNumber(task.timeLimitSeconds, task.time_limit_seconds);
    const deadlineAt = asString(task.deadlineAt ?? task.deadline_at);
    const serverNow = asString(task.serverNow ?? task.server_now);
    return {
      taskId: String(task.task_id ?? task.taskId ?? ''),
      taskType: String(task.task_type ?? task.taskType ?? ''),
      route: String(task.route ?? ''),
      prompt: String(task.prompt ?? ''),
      minWords: firstNumber(guidance?.min, task.min_words),
      minutes: limitSeconds !== undefined ? Math.max(1, Math.round(limitSeconds / 60)) : firstNumber(task.minutes),
      timeLimitSeconds: limitSeconds,
      startedAt: asString(task.startedAt ?? task.started_at),
      deadlineAt,
      serverNow,
      clientDeadlineAt: clientDeadlineFromServer(deadlineAt, serverNow, receivedAtMs),
      draft: typeof task.draft === 'string' ? task.draft : null,
    };
  });
}

/** The server clock for one Writing task, stamped when the candidate starts it. */
export interface PlacementWritingStart {
  taskId: string;
  startedAt: string | null;
  deadlineAt: string | null;
  serverNow: string | null;
  timeLimitSeconds: number | undefined;
  /** `deadlineAt` expressed on this device's clock (see clientDeadlineFromServer). */
  clientDeadlineAt: string;
}

/**
 * Tell the server the candidate has begun a Writing task. The first call stamps
 * the start and every later call returns the same stamp, so the deadline cannot
 * be reset by clearing storage, switching device or reloading. Returns null when
 * the server cannot answer (older server, offline, timeout): the caller then
 * falls back to its local clock and carries on.
 */
export async function startPlacementWritingTask(
  sessionId: string,
  taskId: string,
): Promise<PlacementWritingStart | null> {
  try {
    const payload = await apiRequest<ApiRecord | null | undefined>(
      `/v1/placement/session/${encodeURIComponent(sessionId)}/writing/${encodeURIComponent(taskId)}/start`,
      { method: 'POST' },
      { maxRetries: 0, timeoutMs: 8_000 },
    );
    const receivedAtMs = Date.now();
    const record = asRecord(payload);
    const deadlineAt = asString(record.deadlineAt ?? record.deadline_at);
    const serverNow = asString(record.serverNow ?? record.server_now);
    const clientDeadlineAt = clientDeadlineFromServer(deadlineAt, serverNow, receivedAtMs);
    if (!clientDeadlineAt) return null;
    return {
      taskId: String(record.taskId ?? record.task_id ?? taskId),
      startedAt: asString(record.startedAt ?? record.started_at),
      deadlineAt,
      serverNow,
      timeLimitSeconds: firstNumber(record.timeLimitSeconds, record.time_limit_seconds),
      clientDeadlineAt,
    };
  } catch {
    return null;
  }
}

export async function savePlacementWritingDraft(sessionId: string, taskId: string, text: string): Promise<void> {
  // The editor retries a failed autosave itself (as you type and on a timer), so
  // the shared silent retry would only delay that state by several seconds.
  await apiRequest(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/writing/${encodeURIComponent(taskId)}/draft`,
    { method: 'PUT', body: JSON.stringify({ text }) },
    { maxRetries: 0, timeoutMs: 15_000 },
  );
}

export async function submitPlacementWriting(
  sessionId: string,
  taskId: string,
  text: string,
  options: {
    /** True when the countdown ran out and the screen submitted the text itself. */
    autoSubmitted?: boolean;
    /** Autosave failures seen while this task was open; sent only when above zero. */
    autosaveErrors?: number;
  } = {},
): Promise<PlacementSubmitResult> {
  const body: Record<string, string | number | boolean> = { text };
  if (options.autoSubmitted) body.autoSubmitted = true;
  if (typeof options.autosaveErrors === 'number' && options.autosaveErrors > 0) {
    body.autosaveErrors = Math.round(options.autosaveErrors);
  }
  // `maxRetries: 0`: the text stays on screen and the candidate retries by hand.
  const payload = await apiRequest<ApiRecord>(
    `/v1/placement/session/${encodeURIComponent(sessionId)}/writing/${encodeURIComponent(taskId)}/submit`,
    { method: 'POST', body: JSON.stringify(body) },
    { maxRetries: 0 },
  );
  return readSubmitResult(payload);
}

// ── Audio ────────────────────────────────────────────────────────────

/**
 * Engine audio URLs are engine-relative ("/api/media/audio/x.mp3"); the proxy
 * exposes them under /v1/placement/audio/x.mp3.
 *
 * NOTE: this returns an **API path**, not a URL a browser can fetch directly.
 * It still needs the API base prefix and an Authorization header — put it
 * through `fetchAuthorizedObjectUrl`, never straight into an `<audio src>`.
 */
export function resolvePlacementAudioUrl(audioUrl: string | null): string | null {
  if (!audioUrl) return null;
  const fileName = asString(audioUrl.split('/').pop());
  return fileName ? `/v1/placement/audio/${encodeURIComponent(fileName)}` : null;
}

/** The real sound-check clip the readiness check, the tutorial and the audio
 *  check all play (never browser text-to-speech). */
export const PLACEMENT_SOUND_CHECK_AUDIO_PATH = '/v1/placement/audio/sample_tone.mp3';

/** Fetches the sound-check clip as an authorised blob URL; the caller revokes it. */
export function fetchPlacementSoundCheckUrl(): Promise<string> {
  return fetchAuthorizedObjectUrl(PLACEMENT_SOUND_CHECK_AUDIO_PATH);
}
