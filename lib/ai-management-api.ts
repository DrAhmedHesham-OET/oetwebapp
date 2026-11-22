/**
 * API client for the AI Usage Management subsystem (Slices 1-7).
 *
 * All calls authenticate via the shared apiRequest() helper in ./api so
 * they pick up JWT refresh, CSP, and retry behaviour automatically.
 *
 * See docs/AI-USAGE-POLICY.md for the policy model and behaviour.
 */

import { env } from './env';
import { ensureFreshAccessToken } from './auth-client';
import { fetchWithTimeout } from './network/fetch-with-timeout';

// ═════════════════════════════════════════════════════════════════════════
// Types — mirror .NET contracts 1:1 so the UI never invents fields.
// ═════════════════════════════════════════════════════════════════════════

export type AiKeySource = 'None' | 'Platform' | 'Byok' | 'PlatformFallback';
export type AiCallOutcome =
  | 'Success'
  | 'ProviderError'
  | 'GatewayRefused'
  | 'Cancelled'
  | 'Timeout'
  | 'PlatformError';

export type AiQuotaPeriod = 'Monthly' | 'Daily' | 'Weekly' | 'Rolling30d' | 'NeverExpire';
export type AiQuotaRolloverPolicy = 'Expire' | 'RolloverCapped' | 'RolloverFull';
export type AiOveragePolicy = 'Deny' | 'AllowWithCharge' | 'AutoUpgrade' | 'DegradeToSmallerModel';
export type AiKillSwitchScope = 'PlatformKeysOnly' | 'AllCalls';
export type AiProviderDialect =
  | 'OpenAiCompatible'
  | 'Anthropic'
  | 'Cloudflare'
  | 'Copilot'
  | 'GeminiNative'
  | 'AzureTts'
  | 'ElevenLabsTts'
  | 'AzureAsr'
  | 'WhisperAsr'
  | 'AzurePhoneme'
  | 'ElevenLabsStt'
  | 'TypeSafeJev'
  | 'Mock';
export type AiProviderCategory = 'TextChat' | 'Tts' | 'Asr' | 'Phoneme' | 'Ocr' | 'PdfExtraction' | 'Judgment';
export type AiCredentialStatus = 'Active' | 'Invalid' | 'Revoked';

export interface AiUsageRow {
  id: string;
  userId: string | null;
  featureCode: string;
  providerId: string | null;
  accountId: string | null;
  failoverTrace: string | null;
  model: string | null;
  keySource: AiKeySource;
  rulebookVersion: string | null;
  promptTokens: number;
  completionTokens: number;
  totalTokens: number;
  costEstimateUsd: number;
  outcome: AiCallOutcome;
  errorCode: string | null;
  errorMessage: string | null;
  latencyMs: number;
  retryCount: number;
  policyTrace: string | null;
  createdAt: string;
  periodMonthKey: string;
  periodDayKey: string;
}

export interface AiUsagePage {
  page: number;
  pageSize: number;
  total: number;
  rows: AiUsageRow[];
}

export interface AiUsageSummaryRow {
  key: string;
  calls: number;
  totalTokens: number;
  costEstimateUsd?: number;
  successes?: number;
  failures?: number;
  /** Phase 3: when groupBy=account, the parent providerId for the account. */
  providerId?: string;
  /** Phase 3: when groupBy=account, the count of records that recorded a multi-account failover trail. */
  failovers?: number;
}

export interface AiQuotaPlan {
  id: string;
  code: string;
  name: string;
  description: string;
  period: AiQuotaPeriod;
  monthlyTokenCap: number;
  dailyTokenCap: number;
  maxConcurrentRequests: number;
  rolloverPolicy: AiQuotaRolloverPolicy;
  rolloverCapPct: number;
  overagePolicy: AiOveragePolicy;
  overageRatePer1kTokens: number | null;
  autoUpgradeTargetPlanCode: string | null;
  degradeModel: string | null;
  allowedFeaturesCsv: string;
  allowedModelsCsv: string;
  isActive: boolean;
  displayOrder: number;
  createdAt: string;
  updatedAt: string;
}

export interface AiGlobalPolicy {
  id: string;
  killSwitchEnabled: boolean;
  killSwitchScope: AiKillSwitchScope;
  killSwitchReason: string | null;
  /**
   * CSV of specific feature codes to disable without flipping the global
   * kill-switch (e.g. `conversation.evaluation,speaking.grade`). Empty → no
   * per-feature disable.
   */
  disabledFeaturesCsv: string;
  monthlyBudgetUsd: number;
  softWarnPct: number;
  hardKillPct: number;
  currentSpendUsd: number;
  /**
   * Owner directive 2026-10-02: the platform USD caps refuse AI calls only
   * while this is true. Default false — spend is still recorded.
   */
  enforceSpendCaps: boolean;
  allowByokOnScoringFeatures: boolean;
  allowByokOnNonScoringFeatures: boolean;
  defaultPlatformProviderId: string;
  byokErrorCooldownHours: number;
  byokTransientRetryCount: number;
  anomalyDetectionEnabled: boolean;
  anomalyMultiplierX: number;
  rowVersion: number;
  updatedAt: string;
  updatedByAdminId: string | null;
}

export type AiProviderTestStatus = 'ok' | 'auth' | 'rate_limited' | 'network' | 'unknown';

export interface AiProviderTestResult {
  status: AiProviderTestStatus;
  errorMessage: string | null;
  latencyMs: number;
  testedAt: string;
}

export interface AiProviderRow {
  id: string;
  code: string;
  name: string;
  dialect: AiProviderDialect;
  category: AiProviderCategory;
  baseUrl: string;
  apiKeyHint: string;
  defaultModel: string;
  reasoningEffort?: string | null;
  allowedModelsCsv: string;
  pricePer1kPromptTokens: number;
  pricePer1kCompletionTokens: number;
  retryCount: number;
  circuitBreakerThreshold: number;
  circuitBreakerWindowSeconds: number;
  failoverPriority: number;
  isActive: boolean;
  /**
   * May this row be picked implicitly for a feature nobody routed? Stored per row
   * (owner directive 2026-10-09). False = reachable only where a route points at it.
   */
  participatesInAutoSelection: boolean;
  /** Phase 4: last admin-initiated connection probe outcome. */
  lastTestedAt: string | null;
  lastTestStatus: AiProviderTestStatus | null;
  lastTestError: string | null;
  createdAt: string;
  updatedAt: string;
}

/** One model's OBSERVED abilities. Every flag comes from a live probe, never from vendor docs. */
export interface AiProviderModelCapabilityRow {
  model: string;
  supportsTools: boolean;
  supportsVision: boolean;
  supportsDocuments: boolean;
  supportsJsonMode: boolean;
  supportsEmbeddings: boolean;
  supportsStreaming: boolean;
  supportsThinking: boolean;
  /** False when the model is forced-on and cannot be turned off (Z.AI GLM-5.3 / 5.3-FLASH). */
  thinkingCanBeDisabled: boolean;
  /** Null or absent when the accepted levels were not observed. */
  allowedReasoningEffortsCsv?: string | null;
  maxTokensCeiling: number;
  contextTokens: number;
  /** ok | partial | auth | rate_limited | network | rejected | unknown */
  probeStatus: string;
  probeDetail: string | null;
  probedAtUtc: string | null;
}

export interface AiProviderAutoSelectionSnapshot {
  /** The row an unrouted feature would resolve to right now; null means none is eligible. */
  winner: {
    id: string;
    code: string;
    name: string;
    dialect: AiProviderDialect;
    defaultModel: string;
    failoverPriority: number;
  } | null;
  eligible: { code: string; name: string; failoverPriority: number }[];
  all: {
    id: string;
    code: string;
    name: string;
    dialect: AiProviderDialect;
    isActive: boolean;
    failoverPriority: number;
    participatesInAutoSelection: boolean;
    hasKey: boolean;
    /** Why this row cannot win the implicit-default pick; null when it can. */
    reason: string | null;
  }[];
}

export interface AiUserPolicySnapshot {
  planCode: string;
  planName: string;
  monthlyTokenCap: number;
  dailyTokenCap: number;
  tokensUsedThisMonth: number;
  tokensUsedToday: number;
  requestsThisMonth: number;
  costEstimateUsdThisMonth: number;
  overagePolicy: AiOveragePolicy;
  aiDisabled: boolean;
  killSwitchActive: boolean;
  killSwitchScope: AiKillSwitchScope;
}

export interface AiCreditLedgerRow {
  id: string;
  userId: string;
  tokensDelta: number;
  costDeltaUsd: number;
  source: 'PlanRenewal' | 'Promo' | 'Purchase' | 'AdminAdjustment' | 'UsageDebit' | 'Expiration';
  description: string | null;
  referenceId: string | null;
  expiresAt: string | null;
  expiredByEntryId: string | null;
  createdAt: string;
  createdByAdminId: string | null;
}

export interface AiCreditBalance {
  tokensAvailable: number;
  costAvailableUsd: number;
  tokensGrantedLifetime: number;
  tokensConsumedLifetime: number;
}

// ═════════════════════════════════════════════════════════════════════════
// Thin wrapper — mirrors the shape of apiRequest() in ./api without pulling
// in its 4000-line file. Enough for the AI management pages.
// ═════════════════════════════════════════════════════════════════════════

function resolveUrl(path: string): string {
  if (path.startsWith('http')) return path;
  const base = env.apiBaseUrl || '';
  if (base) return `${base.replace(/\/$/, '')}${path}`;
  return path;
}

const CSRF_SAFE_METHODS = new Set(['GET', 'HEAD', 'OPTIONS']);

/**
 * Reads the double-submit CSRF cookie set by the auth flow. The Next.js
 * backend proxy at /api/backend/* requires `x-csrf-token` matching the
 * `oet_csrf` cookie for any state-changing method when a refresh-token
 * cookie is present, otherwise it returns 403 before the request reaches
 * the .NET API. See lib/backend-proxy.ts:validateProxyCsrf.
 */
function readCsrfCookie(): string | null {
  if (typeof document === 'undefined') return null;
  const m = document.cookie.match(/(?:^|;\s*)oet_csrf=([^;]+)/);
  return m ? decodeURIComponent(m[1]) : null;
}

async function aiApi<T>(path: string, init?: RequestInit, timeoutMs?: number): Promise<T> {
  const token = await ensureFreshAccessToken();
  const headers = new Headers(init?.headers);
  headers.set('Accept', 'application/json');
  if (token) headers.set('Authorization', `Bearer ${token}`);
  if (init?.body && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }
  const method = (init?.method ?? 'GET').toUpperCase();
  if (!CSRF_SAFE_METHODS.has(method) && !headers.has('x-csrf-token')) {
    const csrf = readCsrfCookie();
    if (csrf) headers.set('x-csrf-token', csrf);
  }
  const response = await fetchWithTimeout(resolveUrl(path), {
    ...init,
    headers,
    credentials: init?.credentials ?? 'include',
  }, timeoutMs);
  if (!response.ok) {
    let detail: unknown = null;
    try {
      detail = await response.json();
    } catch {
      /* ignore */
    }
    const err = new Error(`HTTP ${response.status}`) as Error & { status?: number; detail?: unknown };
    err.status = response.status;
    err.detail = detail;
    throw err;
  }
  if (response.status === 204) return undefined as T;
  return (await response.json()) as T;
}

// ═════════════════════════════════════════════════════════════════════════
// Admin — usage, trend, anomalies
// ═════════════════════════════════════════════════════════════════════════

export function fetchAiUsage(filters: {
  page?: number;
  pageSize?: number;
  userId?: string;
  featureCode?: string;
  providerId?: string;
  accountId?: string;
  outcome?: string;
  periodMonthKey?: string;
  periodDayKey?: string;
}) {
  const qs = new URLSearchParams();
  Object.entries(filters).forEach(([k, v]) => {
    if (v !== undefined && v !== null && v !== '') qs.append(k, String(v));
  });
  return aiApi<AiUsagePage>(`/v1/admin/ai/usage?${qs.toString()}`);
}

export function fetchAiUsageSummary(periodMonthKey?: string, groupBy: 'feature' | 'provider' | 'outcome' | 'user' | 'account' = 'feature') {
  const qs = new URLSearchParams({ groupBy });
  if (periodMonthKey) qs.append('periodMonthKey', periodMonthKey);
  return aiApi<{ periodMonthKey: string; groupBy: string; rows: AiUsageSummaryRow[] }>(
    `/v1/admin/ai/usage/summary?${qs.toString()}`,
  );
}

// ═════════════════════════════════════════════════════════════════════════
// Admin — Writing AI subscription provider (owner directive 2026-09-29)
// ═════════════════════════════════════════════════════════════════════════

export type WritingAiProviderMode = 'auto' | 'claude' | 'codex';

export interface WritingAiProviderStatus {
  mode: WritingAiProviderMode;
  warnPct: number;
  failoverPct: number;
  quota: {
    utilizationPct: number | null;
    resetsAt: string | null;
    source: 'reported' | 'estimated' | 'unknown';
    weeklyTokensUsed: number;
    weeklyTokenCap: number;
    sampledAt: string;
  };
  quotaExceededUntil: string | null;
  /** Always false: Claude Max is never switched off or bypassed (owner hard rule MAX-ALWAYS-ON, 2 Oct 2026). */
  failoverActive: boolean;
  currentPrimary: { provider: string; model: string };
  gradedToday: number;
  gradedWeek: number;
  fallbackCountWeek: number;
  /** Secondary reviewer (writing.grade.review, GPT-6.1 Sol on the Codex route): provider calls and successes in the last 7 days. */
  reviewerCallsWeek?: number;
  reviewerSuccessesWeek?: number;
  /**
   * Package 32 / OET Mastery priority lane (owner directive 13 Oct 2026): what the recovery sweep would pick up right now,
   * split by lane. `enabled` is the kill switch (FeatureFlags `writing_priority_queue`, default on).
   */
  queue?: {
    enabled: boolean;
    dueNow: number;
    priorityDue: number;
    normalDue: number;
    oldestDueAgeSeconds: number;
  };
  /** Grading runs per lane (one audit row per run), today (UTC) and the last 7 days. */
  lanes?: {
    priorityToday: number;
    normalToday: number;
    priority7d: number;
    normal7d: number;
  };
  claude: { callsWeek: number; tokensWeek: number };
  /** Level 2 — pay-as-you-go Anthropic API (real $ spend). */
  claudeApi: { callsWeek: number; tokensWeek: number; costWeekUsd: number };
  codex: { callsWeek: number; tokensWeek: number; recordedCostWeekUsd: number };
}

export function fetchWritingAiProvider() {
  return aiApi<WritingAiProviderStatus>('/v1/admin/ai/writing-provider');
}

export function fetchAiUsageTrend(fromMonth?: string, toMonth?: string) {
  const qs = new URLSearchParams();
  if (fromMonth) qs.append('fromMonth', fromMonth);
  if (toMonth) qs.append('toMonth', toMonth);
  return aiApi<{
    fromMonth: string;
    toMonth: string;
    rows: Array<{ day: string; calls: number; totalTokens: number; successes: number; failures: number; costUsd: number }>;
  }>(`/v1/admin/ai/usage/trend${qs.toString() ? `?${qs}` : ''}`);
}

export function fetchAiAnomalies() {
  return aiApi<{
    enabled: boolean;
    multiplier?: number;
    rows: Array<{ userId: string; tokensToday: number; median7d: number }>;
  }>(`/v1/admin/ai/usage/anomalies`);
}

// ═════════════════════════════════════════════════════════════════════════
// Admin — plans, global policy, user override
// ═════════════════════════════════════════════════════════════════════════

export const fetchAiPlans = () => aiApi<AiQuotaPlan[]>('/v1/admin/ai/plans');
export const createAiPlan = (body: Partial<AiQuotaPlan>) =>
  aiApi<AiQuotaPlan>('/v1/admin/ai/plans', { method: 'POST', body: JSON.stringify(body) });
export const updateAiPlan = (id: string, body: Partial<AiQuotaPlan>) =>
  aiApi<AiQuotaPlan>(`/v1/admin/ai/plans/${id}`, { method: 'PUT', body: JSON.stringify(body) });
export const deactivateAiPlan = (id: string) =>
  aiApi<void>(`/v1/admin/ai/plans/${id}`, { method: 'DELETE' });

export const fetchAiGlobalPolicy = () => aiApi<AiGlobalPolicy>('/v1/admin/ai/global-policy');
export const updateAiGlobalPolicy = (body: Partial<AiGlobalPolicy>) =>
  aiApi<AiGlobalPolicy>('/v1/admin/ai/global-policy', { method: 'PUT', body: JSON.stringify(body) });
export const toggleAiKillSwitch = (enabled: boolean, scope: AiKillSwitchScope, reason?: string) =>
  aiApi<AiGlobalPolicy>('/v1/admin/ai/kill-switch', {
    method: 'POST',
    body: JSON.stringify({ enabled, scope, reason }),
  });

// ═════════════════════════════════════════════════════════════════════════
// Admin — provider registry
// ═════════════════════════════════════════════════════════════════════════

// Minimal API responses can serialize enums as numbers. Normalize at the boundary
// so editing a native provider cannot silently select the first (OpenAI) option.
type AiProviderWireRow = Omit<AiProviderRow, 'dialect' | 'category'> & {
  dialect: AiProviderDialect | number;
  category: AiProviderCategory | number;
};
const providerDialects: Record<number, AiProviderDialect> = {
  0: 'OpenAiCompatible', 1: 'Anthropic', 2: 'Cloudflare', 3: 'Copilot', 4: 'GeminiNative',
  10: 'AzureTts', 11: 'ElevenLabsTts', 12: 'AzureAsr', 13: 'WhisperAsr',
  14: 'AzurePhoneme', 15: 'ElevenLabsStt', 16: 'TypeSafeJev', 99: 'Mock',
};
const providerCategories: Record<number, AiProviderCategory> = {
  0: 'TextChat', 1: 'Tts', 2: 'Asr', 3: 'Phoneme', 4: 'Ocr', 5: 'PdfExtraction', 6: 'Judgment',
};
function normalizeProvider(row: AiProviderWireRow): AiProviderRow {
  const dialect = typeof row.dialect === 'number' ? providerDialects[row.dialect] : row.dialect;
  const category = typeof row.category === 'number' ? providerCategories[row.category] : row.category;
  if (!dialect || !category) throw new Error('Unsupported AI provider dialect or category.');
  return { ...row, dialect, category };
}
export const fetchAiProviders = async () =>
  (await aiApi<AiProviderWireRow[]>('/v1/admin/ai/providers')).map(normalizeProvider);
// The create/update endpoints answer { id, code, apiKeyHint } only, with no dialect or category, so the
// response must NOT go through normalizeProvider: that threw after the server had already saved the row
// and showed a red "Save failed" for a save that had succeeded. Callers reload the list instead.
export type AiProviderSaveResult = { id: string; code: string; apiKeyHint: string };
// The API binds `dialect` and `category` as numbers: those two enums carry no JsonStringEnumConverter and
// there is no global one, so a name such as "OpenAiCompatible" is rejected with HTTP 400 before the
// handler runs. The editor holds the names (see normalizeProvider), so convert back at the boundary.
const wireCode = (names: Record<number, string>, value: unknown) => {
  if (typeof value !== 'string') return value;
  const hit = Object.entries(names).find(([, name]) => name === value);
  return hit ? Number(hit[0]) : value;
};
const toWireProviderBody = (body: Record<string, unknown>): Record<string, unknown> => ({
  ...body,
  dialect: wireCode(providerDialects, body.dialect),
  category: wireCode(providerCategories, body.category),
});
export const createAiProvider = (body: Record<string, unknown>) =>
  aiApi<AiProviderSaveResult>('/v1/admin/ai/providers', { method: 'POST', body: JSON.stringify(toWireProviderBody(body)) });
export const updateAiProvider = (id: string, body: Record<string, unknown>) =>
  aiApi<AiProviderSaveResult>(`/v1/admin/ai/providers/${id}`, { method: 'PUT', body: JSON.stringify(toWireProviderBody(body)) });
export const deactivateAiProvider = (id: string) =>
  aiApi<void>(`/v1/admin/ai/providers/${id}`, { method: 'DELETE' });

/** Claude Max subscription route. Pool accounts (writing-claude-sub-2, ...) share the prefix, as on the Pipelines page. */
export const CLAUDE_MAX_PROVIDER_CODE = 'writing-claude-sub';
/** Typed phrase asked before Claude Max is switched off; mirrors AiPipelineStore.DisableMaxConfirmation (the server stays the real guard). */
export const DISABLE_CLAUDE_MAX_CONFIRMATION = 'DISABLE CLAUDE MAX';
export const isClaudeMaxProvider = (code: string | null | undefined): boolean =>
  !!code && code.toLowerCase().startsWith(CLAUDE_MAX_PROVIDER_CODE);

/**
 * Admin-initiated connectivity probe. Sends the cheapest credential-
 * validating request for the provider's category/dialect (chat completion,
 * Anthropic /v1/messages, OCR/ASR model list, Azure token, etc.) and returns
 * the classifier outcome plus a latency reading. Persisted server-side as
 * `lastTestedAt` / `lastTestStatus` / `lastTestError` on the provider row.
 *
 * @param deep When true (Mistral OCR only), runs a functional probe that
 *   sends a tiny embedded PDF through the real `/v1/ocr` endpoint instead of
 *   the cheap auth-only model-list read. Costs ~1 OCR page.
 */
export const testAiProvider = (code: string, deep = false) =>
  aiApi<AiProviderTestResult>(
    `/v1/admin/ai/providers/${code}/test${deep ? '?deep=true' : ''}`,
    { method: 'POST' },
  );

// ═════════════════════════════════════════════════════════════════════════
// Full-pipeline single-model test (UBAG provider board)
// ═════════════════════════════════════════════════════════════════════════

export interface AiModelTestStep {
  step: string;
  detail: string;
  ok: boolean;
}

export interface AiProviderModelTestResult {
  status: AiProviderTestStatus;
  errorMessage: string | null;
  latencyMs: number;
  testedAt: string;
  model: string;
  steps: AiModelTestStep[];
}

/**
 * Runs a full end-to-end chat completion through the provider for a specific
 * facade model, exercising the whole pipeline (connectivity → auth → model
 * routing → a meaningful completion). Used by the "Test" button on the UBAG
 * provider board after the operator picks a model from the dropdown.
 */
export const testAiProviderModel = (code: string, model: string) =>
  aiApi<AiProviderModelTestResult>(`/v1/admin/ai/providers/${code}/test-model`, {
    method: 'POST',
    body: JSON.stringify({ model }),
  }, 270_000);

/**
 * Calls the provider's OpenAI-compatible `GET /models` endpoint via the
 * admin backend, using the encrypted platform key. Returns the list of
 * model ids the operator can paste into "Default model" / allowed models.
 *
 * Returns `{ models: [] }` when the provider has no /models endpoint or
 * an unexpected JSON shape; throws on 401/403/5xx so the UI can show the
 * cause.
 */
export const discoverAiProviderModels = (code: string) =>
  aiApi<{ models: string[] }>(`/v1/admin/ai/providers/${encodeURIComponent(code)}/models`);

// ═════════════════════════════════════════════════════════════════════════
// Admin — live capability probe + auto-selection (owner directive 2026-10-09)
// ═════════════════════════════════════════════════════════════════════════

/**
 * Probe the provider's REAL capabilities against the LIVE endpoint with the
 * REAL key and store what each model was observed to do.
 *
 * Documentation cannot answer this for Z.AI — its OpenAPI schema and its model
 * page contradict each other about `response_format` — so this exists to settle
 * the question with one observed call. Server-side and on demand; never CI.
 *
 * Omit `models` to probe the row's default model plus every allow-listed model.
 */
export const probeAiProviderCapabilities = async (code: string, models?: string[]) => {
  // The probe's answer uses its own field names (status, detail, an effort ARRAY); the stored-row shape the screen renders uses probeStatus, probeDetail and a
  // CSV. Mapping it here fixes a crash on every successful probe ("Cannot read properties of undefined (reading 'split')", found 22 Nov 2026).
  type ProbeWireRow = Omit<AiProviderModelCapabilityRow, 'allowedReasoningEffortsCsv' | 'probeStatus' | 'probeDetail' | 'probedAtUtc'> & {
    allowedReasoningEfforts?: string[] | null;
    status?: string | null;
    detail?: string | null;
  };
  const wire = await aiApi<{ providerCode: string; probedAt: string; results?: ProbeWireRow[] | null }>(
    `/v1/admin/ai/providers/${encodeURIComponent(code)}/probe-capabilities`,
    {
      method: 'POST',
      body: JSON.stringify({ models: models ?? null }),
    },
  );
  const results: AiProviderModelCapabilityRow[] = (wire.results ?? []).map(({ allowedReasoningEfforts, status, detail, ...rest }) => ({
    ...rest,
    allowedReasoningEffortsCsv: (allowedReasoningEfforts ?? []).join(','),
    probeStatus: status ?? 'unknown',
    probeDetail: detail ?? null,
    probedAtUtc: wire.probedAt ?? null,
  }));
  return { providerCode: wire.providerCode, probedAt: wire.probedAt, results };
};

/** Read stored probe results without re-probing. */
export const fetchAiProviderCapabilities = (code: string) =>
  aiApi<{ providerCode: string; capabilities: AiProviderModelCapabilityRow[] }>(
    `/v1/admin/ai/providers/${encodeURIComponent(code)}/capabilities`,
  );

/** One physical call of the prompt-cache probe. */
export interface AiPromptCacheCall {
  variant: 'baseline' | 'prompt_cache_key';
  number: number;
  startedAt: string;
  latencyMs: number;
  accepted: boolean;
  httpStatus: number | null;
  error: string | null;
  /** Full prompt size the vendor counted, cached part included. */
  promptTokens: number;
  cachedTokens: number;
  /** Name of the field that carried the non-zero cached count; null when none did. */
  cacheField: string | null;
  /** Every numeric field whose name mentions cache, as `name=value`. */
  cacheFields: string[];
}

export interface AiPromptCacheProbeResult {
  providerCode: string;
  model: string;
  protocol: 'chat' | 'messages' | 'responses' | 'gemini';
  requestedPromptTokens: number;
  pauseSeconds: number;
  probedAt: string;
  calls: AiPromptCacheCall[];
  outcome: 'cache_reported' | 'no_cache_reported' | 'failed';
  cacheField: string | null;
  cachedTokens: number;
  promptTokens: number;
  cacheVariant: string | null;
  promptCacheKey: 'accepted' | 'rejected' | 'not_tried';
  promptCacheKeyDetail: string | null;
  /** Plain-words verdict, ready to show. */
  summary: string;
}

/**
 * Prompt-cache probe: sends one stable prompt twice to the provider's own endpoint with its own stored key
 * and reports which field (if any) carried a cached-token count. Costs a few cents; server-side, admin click
 * only, never a schedule or CI. Blank fields use the safe defaults. The result is saved as the audit event.
 */
export const probeAiProviderPromptCache = (
  code: string,
  body: { model?: string; protocol?: string; promptTokens?: number; pauseSeconds?: number } = {},
) =>
  aiApi<AiPromptCacheProbeResult>(
    `/v1/admin/ai/providers/${encodeURIComponent(code)}/probe-prompt-cache`,
    { method: 'POST', body: JSON.stringify(body) },
    150_000,
  );

/** Latest saved prompt-cache probe result (`result` is null when never probed). */
export const fetchAiProviderPromptCache = (code: string) =>
  aiApi<{ providerCode: string; probedAt: string | null; result: AiPromptCacheProbeResult | null }>(
    `/v1/admin/ai/providers/${encodeURIComponent(code)}/prompt-cache`,
  );

/**
 * Who currently wins the implicit ("first active credentialed row") pick, and why
 * each row cannot. Without this the auto-selection toggle is a leap of faith.
 */
export const fetchAiProviderAutoSelection = () =>
  aiApi<AiProviderAutoSelectionSnapshot>('/v1/admin/ai/providers/auto-selection');

/** Turn a row's participation in implicit selection on or off. */
export const updateAiProviderAutoSelection = (code: string, enabled: boolean) =>
  aiApi<{
    id: string;
    code: string;
    participatesInAutoSelection: boolean;
    failoverPriority: number;
    reason: string | null;
  }>(`/v1/admin/ai/providers/${encodeURIComponent(code)}/auto-selection`, {
    method: 'PUT',
    body: JSON.stringify({ enabled }),
  });

/** Which feature codes this provider's current default model could serve, and which it could not. */
export const fetchAiProviderUnsupportedFeatures = (code: string) =>
  aiApi<{
    providerCode: string;
    evaluatedModel: string;
    supported: string[];
    unsupported: { featureCode: string; reason: string }[];
  }>(`/v1/admin/ai/providers/${encodeURIComponent(code)}/unsupported-features`);

// ═════════════════════════════════════════════════════════════════════════
// Admin — provider account pool (multi-PAT failover)
// ═════════════════════════════════════════════════════════════════════════

export interface AiProviderAccountRow {
  id: string;
  providerId: string;
  label: string;
  apiKeyHint: string;
  monthlyRequestCap: number | null;
  requestsUsedThisMonth: number;
  priority: number;
  exhaustedUntil: string | null;
  isActive: boolean;
  periodMonthKey: string;
  /** Phase 4: last admin-initiated connection probe outcome. */
  lastTestedAt: string | null;
  lastTestStatus: AiProviderTestStatus | null;
  lastTestError: string | null;
  createdAt: string;
  updatedAt: string;
  updatedByAdminId: string | null;
}

export interface AiProviderAccountUpsertBody {
  label: string;
  apiKey?: string;
  monthlyRequestCap: number | null;
  priority: number;
  isActive: boolean;
}

export const fetchAiProviderAccounts = (providerId: string) =>
  aiApi<AiProviderAccountRow[]>(`/v1/admin/ai/providers/${providerId}/accounts`);

export const createAiProviderAccount = (providerId: string, body: AiProviderAccountUpsertBody) =>
  aiApi<{ id: string; label: string; apiKeyHint: string }>(
    `/v1/admin/ai/providers/${providerId}/accounts`,
    { method: 'POST', body: JSON.stringify(body) },
  );

export const updateAiProviderAccount = (
  providerId: string,
  accountId: string,
  body: AiProviderAccountUpsertBody,
) =>
  aiApi<{ id: string; label: string; apiKeyHint: string }>(
    `/v1/admin/ai/providers/${providerId}/accounts/${accountId}`,
    { method: 'PUT', body: JSON.stringify(body) },
  );

export const deactivateAiProviderAccount = (providerId: string, accountId: string) =>
  aiApi<void>(`/v1/admin/ai/providers/${providerId}/accounts/${accountId}`, { method: 'DELETE' });

export const resetAiProviderAccount = (providerId: string, accountId: string) =>
  aiApi<{ id: string; requestsUsedThisMonth: number; exhaustedUntil: string | null }>(
    `/v1/admin/ai/providers/${providerId}/accounts/${accountId}/reset`,
    { method: 'POST' },
  );

/** Phase 4: per-account connectivity probe — same classifier as testAiProvider. */
export const testAiProviderAccount = (providerId: string, accountId: string) =>
  aiApi<AiProviderTestResult>(
    `/v1/admin/ai/providers/${providerId}/accounts/${accountId}/test`,
    { method: 'POST' },
  );

// ═════════════════════════════════════════════════════════════════════════
// Admin — per-feature routing (Phase 7)
// ═════════════════════════════════════════════════════════════════════════

export interface AiFeatureRouteRow {
  id: string;
  featureCode: string;
  providerCode: string;
  model: string | null;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
  updatedByAdminId: string | null;
}

export interface AiFeatureRoutesResponse {
  rows: AiFeatureRouteRow[];
  knownFeatureCodes: string[];
  copilotBulkRouteTargets: string[];
}

export const fetchAiFeatureRoutes = () =>
  aiApi<AiFeatureRoutesResponse>('/v1/admin/ai/feature-routes');

export const upsertAiFeatureRoute = (input: {
  featureCode: string;
  providerCode: string;
  model?: string | null;
  isActive: boolean;
}) =>
  aiApi<AiFeatureRouteRow>('/v1/admin/ai/feature-routes', {
    method: 'POST',
    body: JSON.stringify(input),
  });

export const deleteAiFeatureRoute = (featureCode: string) =>
  aiApi<void>(`/v1/admin/ai/feature-routes/${encodeURIComponent(featureCode)}`, {
    method: 'DELETE',
  });

/**
 * Bulk-route action — flips the canonical Phase 7 set of feature codes to
 * route through the Copilot provider. Server enforces that the Copilot row
 * is registered + active and refuses with 400 otherwise; the UI uses that
 * to grey out the action.
 */
export const bulkRouteFeaturesToCopilot = () =>
  aiApi<{ changed: string[] }>(
    '/v1/admin/ai/feature-routes/bulk-copilot',
    { method: 'POST' },
  );

// ═════════════════════════════════════════════════════════════════════════
// Admin — credit ledger per user
// REMOVED (Master Catalogue §2/§7): per-user raw provider-token ledgers and
// token grant forms are no longer part of any admin UI. Per-candidate
// entitlements use the package-credit wallet (credits/attempts/unlimited)
// via lib/api.ts fetchAdminUserAiCredits / adjustAdminUserAiCredits; raw
// provider capacity lives only in the platform-level AI/API Usage & Billing
// view (AiProviderAccount caps + budget).
// ═════════════════════════════════════════════════════════════════════════

// ═════════════════════════════════════════════════════════════════════════
// Admin — per-user AI quota / policy overrides
// ═════════════════════════════════════════════════════════════════════════

export interface AiUserQuotaOverride {
  userId: string;
  monthlyTokenCapOverride: number | null;
  dailyTokenCapOverride: number | null;
  forcePlanCode: string | null;
  aiDisabled: boolean;
  reason: string | null;
  expiresAt: string | null;
  grantedByAdminId: string | null;
  createdAt: string;
  updatedAt: string;
}

export const fetchAiUserOverride = (userId: string) =>
  aiApi<AiUserQuotaOverride | null>(`/v1/admin/ai/users/${userId}/override`);

export const upsertAiUserOverride = (userId: string, body: {
  monthlyTokenCapOverride?: number | null;
  dailyTokenCapOverride?: number | null;
  forcePlanCode?: string | null;
  aiDisabled?: boolean;
  reason?: string | null;
  expiresAt?: string | null;
}) => aiApi<AiUserQuotaOverride>(`/v1/admin/ai/users/${userId}/override`, {
  method: 'PUT', body: JSON.stringify(body),
});

export const removeAiUserOverride = (userId: string) =>
  aiApi<void>(`/v1/admin/ai/users/${userId}/override`, { method: 'DELETE' });

// ═════════════════════════════════════════════════════════════════════════
// Learner — credentials, preferences, usage snapshot, credits
// ═════════════════════════════════════════════════════════════════════════

// Candidates never manage provider keys or routing preferences (owner directive
// 2026-10-19): all AI is platform-managed, so only usage and credits remain.
export const fetchMyAiUsage = () => aiApi<AiUserPolicySnapshot>('/v1/me/ai/usage');
export const fetchMyAiCredits = () =>
  aiApi<{ balance: AiCreditBalance; entries: AiCreditLedgerRow[] }>('/v1/me/ai/credits');


// ═════════════════════════════════════════════════════════════════════════
// Admin — per-feature tool grants (Phase 5: tool calling)
// ═════════════════════════════════════════════════════════════════════════

export interface AiToolRow {
  id: string;
  code: string;
  name: string;
  description: string;
  category: 'Read' | 'Write' | 'External';
  jsonSchemaArgs: string;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
}

export interface AiFeatureToolGrantRow {
  id: string;
  featureCode: string;
  toolCode: string;
  toolName: string;
  toolCategory: 'Read' | 'Write' | 'External' | null;
  toolActive: boolean;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
  updatedByAdminId: string | null;
}

export const fetchAiTools = () =>
  aiApi<{ tools: AiToolRow[] }>('/v1/admin/ai-tools/tools');

export const fetchAiFeatureToolGrants = (featureCode?: string) =>
  aiApi<{ grants: AiFeatureToolGrantRow[] }>(
    featureCode
      ? `/v1/admin/ai-tools/grants?featureCode=${encodeURIComponent(featureCode)}`
      : `/v1/admin/ai-tools/grants`,
  );

export const upsertAiFeatureToolGrant = (body: {
  featureCode: string;
  toolCode: string;
  isActive?: boolean;
}) =>
  aiApi<{ id: string }>(`/v1/admin/ai-tools/grants`, {
    method: 'POST',
    body: JSON.stringify(body),
  });

export const updateAiFeatureToolGrant = (id: string, body: { isActive?: boolean }) =>
  aiApi<{ id: string; isActive: boolean }>(`/v1/admin/ai-tools/grants/${id}`, {
    method: 'PATCH',
    body: JSON.stringify(body),
  });

export const deleteAiFeatureToolGrant = (id: string) =>
  aiApi<void>(`/v1/admin/ai-tools/grants/${id}`, { method: 'DELETE' });

// ═════════════════════════════════════════════════════════════════════════
// Admin — TypeSafe / Jev status (read-only; flags are environment settings)
// ═════════════════════════════════════════════════════════════════════════

export interface TypeSafeUsage {
  featureCode: string;
  /** 7-day window, `typesafe-jev` provider only. */
  calls: number;
  failures: number;
  avgLatencyMs: number;
  costUsd: number;
}

export interface TypeSafeSurface extends TypeSafeUsage {
  /** Option name, e.g. `WritingVerifyEnabled`. */
  flag: string;
  /** Environment variable that sets it, e.g. `TYPESAFE__WRITINGVERIFYENABLED`. */
  envVar: string;
  name: string;
  enabled: boolean;
}

export interface TypeSafeSetting {
  name: string;
  envVar: string;
  value: number;
}

export interface TypeSafeStatus {
  /** Master switch (`TYPESAFE__ENABLED`); every surface is a no-op while false. */
  enabled: boolean;
  /** Pinned model id. */
  model: string;
  providerCode: string;
  /** Writing guard Block may skip the paid grade (owner decision; default false). */
  guardEnforced: boolean;
  /** The API key itself is never returned: presence flags and the provider row's last-4 hint only. */
  key: {
    envKeyConfigured: boolean;
    providerRowExists: boolean;
    providerRowKeyConfigured: boolean;
    providerRowActive: boolean;
    apiKeyHint: string | null;
    /** An active provider-row key wins at call time, the env key is the fallback. */
    effectiveKeyAvailable: boolean;
  };
  surfaces: TypeSafeSurface[];
  /** Jev feature codes seen in the window that no listed surface owns. */
  otherUsage: TypeSafeUsage[];
  thresholds: TypeSafeSetting[];
  limits: TypeSafeSetting[];
  usageWindowDays: number;
}

export const fetchTypeSafeStatus = () =>
  aiApi<TypeSafeStatus>('/v1/admin/ai/typesafe/status');
