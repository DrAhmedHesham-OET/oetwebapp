/**
 * Admin-only Sami LIVE RESPONSE run (on demand, never CI, never scheduled). Mirrors
 * `SamiLiveRunEndpoints` / `SamiLiveRunService` in the API (camelCase JSON):
 *
 *   POST /v1/admin/companion/live-run/start            -> { runId, run }
 *   GET  /v1/admin/companion/live-run/status           -> { run, lastRunId }
 *   POST /v1/admin/companion/live-run/{runId}/cancel   -> { runId, cancelling }
 *   GET  /v1/admin/companion/live-run/{runId}/results  -> { runId, total, skip, items }
 *
 * Unlike the navigation Self-check, this drives the REAL candidate path in-process and calls the paid
 * AI provider whenever a question reaches the model. Answers are stored server-side (one audit row per
 * question), so results are read back from the database, not from the running process.
 */

import { apiClient } from '@/lib/api';

const BASE = '/v1/admin/companion/live-run';

export type LiveRunWording = 'en' | 'ar' | 'mixed';

export type LiveRunState = 'running' | 'completed' | 'cancelled' | 'interrupted' | 'failed';

/**
 * What a turn was classified as. `setup_failed` is a question that needs a previous turn and was not
 * asked because that turn failed. Skipped questions use needs_attachment or no_wording.
 */
export type LiveRunOutcome =
  | 'ok'
  | 'provider_busy_or_unavailable'
  | 'access_denied'
  | 'timeout'
  | 'error'
  | 'cancelled'
  | 'setup_failed'
  | 'needs_attachment'
  | 'no_wording';

export interface LiveRunStatus {
  runId: string;
  state: LiveRunState;
  userId: string;
  wordings: LiveRunWording[];
  /** Planned questions (intent x wording), including the ones that will be skipped. */
  total: number;
  done: number;
  executed: number;
  skipped: number;
  turnsExecuted: number;
  plannedTurns: number;
  currentIntentId: string | null;
  currentWording: string | null;
  startedAt: string;
  finishedAt: string | null;
  elapsedSeconds: number;
  outcomes: Record<string, number>;
  handledBy: Record<string, number>;
  promptTokens: number;
  completionTokens: number;
  costUsd: number;
  /** Model calls the matcher's intent classifier made across the run. */
  classifierCalls: number;
  /** Turns inferred to have met an exhausted classifier budget: they may differ from production. */
  classifierRateLimited: number;
  persistFailures: number;
  planCode: string | null;
  planName: string | null;
  cancelledBy: string | null;
  error: string | null;
}

export interface LiveRunToolCall {
  name: string;
  arguments: string | null;
  isError: boolean;
}

export interface LiveRunUsage {
  featureCode: string;
  provider: string | null;
  model: string | null;
  outcome: string;
  errorCode: string | null;
  promptTokens: number;
  completionTokens: number;
  latencyMs: number;
  costUsd: number;
}

export interface LiveRunTurn {
  question: string;
  threadId: string;
  userMessageId: string | null;
  assistantMessageId: string | null;
  outcome: LiveRunOutcome;
  errorCode: string | null;
  /** A fixed message or an exception type name, never raw exception text. */
  errorMessage: string | null;
  /** The completed turn's final text; empty when the turn was withheld, failed or timed out. */
  answerText: string;
  answerTruncated: boolean;
  /** Characters streamed live, whether or not they were kept. */
  streamedChars: number;
  /**
   * deterministic (server answered, no model for the answer) | assisted (confident match, verified block) |
   * model_hint (plausible match, candidates as hints only) | model_unresolved | model_only | none
   */
  handledBy: string;
  navSource: string | null;
  navOutcome: string | null;
  navReason: string | null;
  resolvedIntentId: string | null;
  resolvedIntentNumber: number | null;
  matchMethod: string | null;
  matchCached: boolean | null;
  score: number | null;
  resourceId: string | null;
  route: string | null;
  joinedOn: string | null;
  links: string[];
  toolCalls: LiveRunToolCall[];
  citations: string[];
  latencyMs: number;
  promptTokens: number;
  completionTokens: number;
  costUsd: number;
  /** Provider and model of the ANSWERING call (the classifier call is excluded). */
  servedProvider: string | null;
  servedModel: string | null;
  failedAttempts: number;
  classifierCalls: number;
  classifierTokens: number;
  /** Classifier calls the learner had already made in the 10 minutes before this turn. */
  classifierBudgetUsedAtStart: number;
  /** Inferred, not recorded: the classifier budget was spent and the turn ended unmatched. */
  classifierRateLimited: boolean;
  usage: LiveRunUsage[];
}

export interface LiveRunResult {
  runId: string;
  seq: number;
  at: string;
  intentId: string;
  intentNumber: number;
  group: string;
  kind: string;
  p0: boolean;
  deterministic: boolean;
  expectedResourceId: string | null;
  expectedBehaviour: string;
  wording: LiveRunWording;
  question: string;
  status: 'executed' | 'skipped';
  outcome: LiveRunOutcome;
  note: string | null;
  turn: LiveRunTurn | null;
  setupTurn: LiveRunTurn | null;
}

export interface LiveRunStartRequest {
  userId: string;
  /** The same id typed a second time; the server refuses unless it matches exactly. */
  confirmUserId: string;
  wordings: LiveRunWording[];
  /** Only these canonical intent ids. Omit for all 200. */
  intentIds?: string[];
  /** Must be true: the run calls the paid AI provider on production. */
  confirm: true;
}

export async function startSamiLiveRun(request: LiveRunStartRequest): Promise<LiveRunStatus> {
  const body = await apiClient.post<{ runId: string; run: LiveRunStatus }>(`${BASE}/start`, request);
  return body.run;
}

export async function fetchSamiLiveRunStatus(): Promise<{ run: LiveRunStatus | null; lastRunId: string | null }> {
  const body = await apiClient.get<{ run: LiveRunStatus | null; lastRunId: string | null }>(`${BASE}/status`);
  return { run: body.run ?? null, lastRunId: body.lastRunId ?? null };
}

export async function cancelSamiLiveRun(runId: string): Promise<void> {
  await apiClient.post(`${BASE}/${encodeURIComponent(runId)}/cancel`, {});
}

export async function fetchSamiLiveRunResults(
  runId: string,
  skip = 0,
  take = 200,
): Promise<{ total: number; items: LiveRunResult[] }> {
  const body = await apiClient.get<{ runId: string; total: number; skip: number; items: LiveRunResult[] }>(
    `${BASE}/${encodeURIComponent(runId)}/results?skip=${skip}&take=${take}`,
  );
  return { total: body.total ?? 0, items: body.items ?? [] };
}

// ── Assets for the SCN_ATTACH pack (PDFs, scans, screenshots, voice notes) ───────────────────────────

export interface LiveRunAsset {
  id: string;
  name: string;
  kind: 'pdf' | 'image' | 'voice';
  mimeType: string;
  bytes: number;
  source: 'synthetic' | 'uploaded';
  role: string;
  description: string | null;
  expectedFactCount: number;
  createdAt: string;
}

export async function fetchLiveRunAssets(): Promise<{ roles: string[]; items: LiveRunAsset[] }> {
  const body = await apiClient.get<{ roles: string[]; items: LiveRunAsset[] }>(`${BASE}/assets`);
  return { roles: body.roles ?? [], items: body.items ?? [] };
}

export async function generateSyntheticLiveRunAssets(): Promise<{
  added: LiveRunAsset[];
  notes: string[];
  total: number;
}> {
  return apiClient.post(`${BASE}/assets/synthetic`, {});
}

export async function uploadLiveRunAsset(input: {
  name: string;
  mimeType: string;
  dataBase64: string;
  role: string;
  description?: string;
  /** Each inner list is one fact's acceptable spellings, for scoring the extraction layer. */
  expectedFacts?: string[][];
}): Promise<LiveRunAsset> {
  const body = await apiClient.post<{ asset: LiveRunAsset }>(`${BASE}/assets`, input);
  return body.asset;
}

export async function deleteLiveRunAsset(id: string): Promise<void> {
  await apiClient.delete(`${BASE}/assets/${encodeURIComponent(id)}`);
}
