import { apiRequest, toNullableString, type ApiRecord } from './client';

/**
 * Admin surface for the placement test: the pending-review queue, the item-bank
 * inventory, the engine health and the on-demand engine self-check. The
 * placement engine runs inside the OET API (native since 2026-10-20), so
 * reviewers act here and never log into anything else.
 */

export interface PlacementReviewEntry {
  sessionId: string;
  flagType: string;
  module: string;
  details: string;
  timestamp: string;
  /** The task the flag is about; null on an engine that predates the field. */
  taskId: string | null;
}

/** One submitted Speaking/Writing task of a review session. */
export interface PlacementReviewTask {
  taskId: string;
  module: string;
  taskType: string;
  /** 'pending_review' | 'rated' | 'human_scored' | 'unusable' (kept as sent). */
  status: string;
  hasRecording: boolean;
}

export interface PlacementReviewSession {
  sessionId: string;
  taskId: string;
  /** 'SPK' | 'WRT'; '' on an engine that predates the field. */
  module: string;
  taskType: string;
  taskPrompt: string | null;
  candidateAudioUrl: string | null;
  candidateDraft: string | null;
  transcript: string | null;
  atLower: Record<string, number>;
  atUpper: Record<string, number>;
  aiRationale: string | null;
  ratingId: string;
  rater: string;
  flags: string[];
  /** The exact rubric trait keys for this task's module - the only valid keys
   *  of a human score. Empty when the engine predates the field. */
  traits: string[];
  /** Every submitted task of the session; empty when the engine predates the field. */
  tasks: PlacementReviewTask[];
}

export interface PlacementEngineHealth {
  ready: boolean;
  checks?: Record<string, unknown>;
  /** Whether an automated rater is configured for Speaking and Writing. */
  rating?: {
    speaking: boolean;
    writing: boolean;
    speaking_provider?: string | null;
    writing_provider?: string | null;
  };
}

export async function fetchPlacementReviewQueue(): Promise<PlacementReviewEntry[]> {
  const rows = await apiRequest<ApiRecord[]>('/v1/admin/placement/review/queue');
  return (Array.isArray(rows) ? rows : []).map((row) => ({
    sessionId: String(row.session_id ?? ''),
    flagType: String(row.flag_type ?? ''),
    module: String(row.module ?? ''),
    details: String(row.details ?? ''),
    timestamp: String(row.timestamp ?? ''),
    taskId: toNullableString(row.task_id),
  }));
}

/** One review session. `taskId` picks the task to open; without it the engine
 *  opens the first task needing human attention. */
export async function fetchPlacementReviewSession(
  sessionId: string,
  taskId?: string,
): Promise<PlacementReviewSession> {
  const query = taskId ? `?taskId=${encodeURIComponent(taskId)}` : '';
  const row = await apiRequest<ApiRecord>(`/v1/admin/placement/review/${encodeURIComponent(sessionId)}${query}`);
  return {
    sessionId,
    taskId: String(row.task_id ?? taskId ?? ''),
    module: String(row.module ?? ''),
    taskType: String(row.task_type ?? ''),
    taskPrompt: typeof row.task_prompt === 'string' ? row.task_prompt : null,
    candidateAudioUrl: typeof row.candidate_audio_url === 'string' ? row.candidate_audio_url : null,
    candidateDraft: typeof row.candidate_draft === 'string' ? row.candidate_draft : null,
    transcript: typeof row.transcript === 'string' ? row.transcript : null,
    atLower: (row.at_lower ?? {}) as Record<string, number>,
    atUpper: (row.at_upper ?? {}) as Record<string, number>,
    aiRationale: typeof row.ai_rationale === 'string' ? row.ai_rationale : null,
    ratingId: String(row.rating_id ?? ''),
    rater: String(row.rater ?? ''),
    flags: Array.isArray(row.flags) ? row.flags.map(String) : [],
    traits: Array.isArray(row.traits) ? row.traits.map(String) : [],
    tasks: (Array.isArray(row.tasks) ? (row.tasks as ApiRecord[]) : []).map((task) => ({
      taskId: String(task.task_id ?? ''),
      module: String(task.module ?? ''),
      taskType: String(task.task_type ?? ''),
      status: String(task.status ?? ''),
      hasRecording: task.has_recording === true,
    })),
  };
}

/** Staff-only streaming of the candidate's recording through the OET proxy. */
/**
 * API path of a candidate recording for the review console. The route is
 * Bearer-authorised (AdminOnly), which a bare `<audio src>` cannot satisfy —
 * fetch it with `fetchAuthorizedObjectUrl` and play the object URL.
 */
export function resolvePlacementReviewAudioUrl(sessionId: string, taskId: string): string {
  return `/v1/admin/placement/review/${encodeURIComponent(sessionId)}/audio/${encodeURIComponent(taskId)}`;
}

export async function rescorePlacementSession(
  sessionId: string,
  options: { taskId?: string; rubricVersion?: string; reason?: string } = {},
): Promise<ApiRecord> {
  return apiRequest(`/v1/admin/placement/review/${encodeURIComponent(sessionId)}/rescore`, {
    method: 'POST',
    body: JSON.stringify({
      task_id: options.taskId ?? null,
      rubric_version: options.rubricVersion ?? null,
      reason: options.reason ?? 'Reviewer requested rescore',
    }),
  });
}

export async function humanScorePlacementSession(
  sessionId: string,
  taskId: string,
  atLower: Record<string, number>,
  atUpper: Record<string, number>,
  rationale: string,
): Promise<ApiRecord> {
  return apiRequest(`/v1/admin/placement/review/${encodeURIComponent(sessionId)}/human-score`, {
    method: 'POST',
    body: JSON.stringify({
      task_id: taskId,
      at_lower: atLower,
      at_upper: atUpper,
      rationale,
    }),
  });
}

export async function fetchPlacementEngineHealth(): Promise<PlacementEngineHealth> {
  return apiRequest<PlacementEngineHealth>('/v1/admin/placement/health');
}

export interface PlacementInventoryCell {
  module: string;
  band: string;
  total: number;
  active: number;
  inactive: number;
}

export interface PlacementInventoryTask {
  route: string;
  taskType: string;
  total: number;
  active: number;
}

/** A cell of the item bank that is too thin to rely on (module x band, optionally x sub-skill). */
export interface PlacementThinCell {
  module: string;
  band: string;
  subskill: string | null;
  count: number;
  reason: string;
}

export interface PlacementInventory {
  generatedAt: string;
  rulesetVersion: string;
  objective: PlacementInventoryCell[];
  speaking: PlacementInventoryTask[];
  writing: PlacementInventoryTask[];
  totals: Record<string, number>;
  /** Reading / Listening: module -> band -> sub-skill -> operational item count. */
  subskillMatrix: Record<string, Record<string, Record<string, number>>>;
  /** Language Systems: band -> grammar / vocabulary operational item counts. */
  lsConstructs: Record<string, Record<string, number>>;
  thinCells: PlacementThinCell[];
}

function toCount(value: unknown): number {
  return typeof value === 'number' && Number.isFinite(value) ? value : 0;
}

function toTasks(rows: unknown): PlacementInventoryTask[] {
  return (Array.isArray(rows) ? (rows as ApiRecord[]) : []).map((row) => ({
    route: String(row.route ?? ''),
    taskType: String(row.task_type ?? ''),
    total: toCount(row.total),
    active: toCount(row.active),
  }));
}

function toBandCounts(value: unknown): Record<string, Record<string, number>> {
  const out: Record<string, Record<string, number>> = {};
  if (!value || typeof value !== 'object') return out;
  for (const [band, cell] of Object.entries(value as ApiRecord)) {
    const counts: Record<string, number> = {};
    if (cell && typeof cell === 'object') {
      for (const [key, count] of Object.entries(cell as ApiRecord)) counts[key] = toCount(count);
    }
    out[band] = counts;
  }
  return out;
}

function toNestedCounts(value: unknown): Record<string, Record<string, Record<string, number>>> {
  const out: Record<string, Record<string, Record<string, number>>> = {};
  if (!value || typeof value !== 'object') return out;
  for (const [module, bands] of Object.entries(value as ApiRecord)) out[module] = toBandCounts(bands);
  return out;
}

/** Active item counts by skill × CEFR band (objective) and route (speaking /
 *  writing) — owner spec §8.1 content-completeness check. */
export async function fetchPlacementInventory(): Promise<PlacementInventory> {
  const payload = await apiRequest<ApiRecord>('/v1/admin/placement/inventory');
  const totals = (payload.totals ?? {}) as ApiRecord;
  return {
    generatedAt: String(payload.generated_at ?? ''),
    rulesetVersion: String(payload.ruleset_version ?? 'unknown'),
    objective: (Array.isArray(payload.objective) ? (payload.objective as ApiRecord[]) : []).map((row) => ({
      module: String(row.module ?? ''),
      band: String(row.band ?? ''),
      total: toCount(row.total),
      active: toCount(row.active),
      inactive: toCount(row.inactive),
    })),
    speaking: toTasks(payload.speaking),
    writing: toTasks(payload.writing),
    totals: Object.fromEntries(Object.entries(totals).map(([key, value]) => [key, toCount(value)])),
    subskillMatrix: toNestedCounts(payload.subskill_matrix) as PlacementInventory['subskillMatrix'],
    lsConstructs: toBandCounts(payload.ls_constructs),
    thinCells: (Array.isArray(payload.thin_cells) ? (payload.thin_cells as ApiRecord[]) : []).map((row) => ({
      module: String(row.module ?? ''),
      band: String(row.band ?? ''),
      subskill: toNullableString(row.subskill),
      count: toCount(row.count),
      reason: String(row.reason ?? ''),
    })),
  };
}

// ── Extra-time accommodations ────────────────────────────────────────

/**
 * Extra time on the placement test is granted by an administrator and never
 * self-selected by a candidate. Each grant records who approved it, when, the
 * percentage, and which attempts used it. Served by the OET API itself
 * (camelCase JSON), not proxied from the engine.
 */

export interface PlacementAccommodationUse {
  sessionId: string;
  appliedAt: string;
  extraTimePercent: number;
}

export interface PlacementAccommodation {
  id: string;
  learnerUserId: string;
  learnerEmail: string;
  learnerName: string | null;
  extraTimePercent: number;
  reference: string | null;
  status: 'active' | 'revoked';
  approvedByUserId: string;
  approvedByName: string;
  approvedAt: string;
  revokedByUserId: string | null;
  revokedByName: string | null;
  revokedAt: string | null;
  revokedReason: string | null;
  uses: PlacementAccommodationUse[];
}

export interface GrantPlacementAccommodationInput {
  /** Exactly one of the two learner identifiers is expected. */
  learnerEmail?: string;
  learnerUserId?: string;
  /** 1..100. */
  extraTimePercent: number;
  /** Administrative reference only (<= 200 chars) — never health details. */
  reference?: string;
}

function toAccommodation(row: ApiRecord): PlacementAccommodation {
  return {
    id: String(row.id ?? ''),
    learnerUserId: String(row.learnerUserId ?? ''),
    learnerEmail: String(row.learnerEmail ?? ''),
    learnerName: toNullableString(row.learnerName),
    extraTimePercent: toCount(row.extraTimePercent),
    reference: toNullableString(row.reference),
    status: String(row.status ?? '').toLowerCase() === 'revoked' ? 'revoked' : 'active',
    approvedByUserId: String(row.approvedByUserId ?? ''),
    approvedByName: String(row.approvedByName ?? ''),
    approvedAt: String(row.approvedAt ?? ''),
    revokedByUserId: toNullableString(row.revokedByUserId),
    revokedByName: toNullableString(row.revokedByName),
    revokedAt: toNullableString(row.revokedAt),
    revokedReason: toNullableString(row.revokedReason),
    uses: (Array.isArray(row.uses) ? (row.uses as ApiRecord[]) : []).map((use) => ({
      sessionId: String(use.sessionId ?? ''),
      appliedAt: String(use.appliedAt ?? ''),
      extraTimePercent: toCount(use.extraTimePercent),
    })),
  };
}

/** Grants, newest first. `learner` is an email or user id; revoked grants are
 *  omitted unless `includeRevoked` is set. */
export async function fetchPlacementAccommodations(
  opts: { learner?: string; includeRevoked?: boolean } = {},
): Promise<PlacementAccommodation[]> {
  const params = new URLSearchParams();
  const learner = opts.learner?.trim();
  if (learner) params.set('learner', learner);
  params.set('includeRevoked', String(Boolean(opts.includeRevoked)));
  const rows = await apiRequest<ApiRecord[]>(`/v1/admin/placement/accommodations?${params.toString()}`);
  return (Array.isArray(rows) ? rows : []).map(toAccommodation);
}

export async function grantPlacementAccommodation(
  input: GrantPlacementAccommodationInput,
): Promise<PlacementAccommodation> {
  const row = await apiRequest<ApiRecord>('/v1/admin/placement/accommodations', {
    method: 'POST',
    body: JSON.stringify(input),
  });
  return toAccommodation(row ?? {});
}

export async function revokePlacementAccommodation(id: string, reason?: string): Promise<PlacementAccommodation> {
  const row = await apiRequest<ApiRecord>(`/v1/admin/placement/accommodations/${encodeURIComponent(id)}/revoke`, {
    method: 'POST',
    body: JSON.stringify(reason ? { reason } : {}),
  });
  return toAccommodation(row ?? {});
}

// ── Engine self-check ────────────────────────────────────────────────

export interface PlacementSelfCheckItem {
  name: string;
  passed: boolean;
  detail: string;
}

export interface PlacementSelfCheckReport {
  ok: boolean;
  passed: number;
  failed: number;
  engineVersion: string;
  rulesetVersion: string;
  checks: PlacementSelfCheckItem[];
}

/**
 * On-demand self-check of the native placement engine: golden routing, scoring,
 * claims-policy and audio-probe cases plus item-bank and audio integrity. Runs
 * on the server on this click only; writes nothing and calls no AI provider.
 */
export async function runPlacementSelfCheck(): Promise<PlacementSelfCheckReport> {
  const payload = await apiRequest<ApiRecord>('/v1/admin/placement/self-check', { method: 'POST' });
  return {
    ok: payload.ok === true,
    passed: toCount(payload.passed),
    failed: toCount(payload.failed),
    engineVersion: String(payload.engine_version ?? ''),
    rulesetVersion: String(payload.ruleset_version ?? 'unknown'),
    checks: (Array.isArray(payload.checks) ? (payload.checks as ApiRecord[]) : []).map((row) => ({
      name: String(row.name ?? ''),
      passed: row.passed === true,
      detail: String(row.detail ?? ''),
    })),
  };
}
