/**
 * Typed client for the AI Pipeline Control Center (`/v1/admin/ai/pipelines`).
 * The server returns provider codes, models and flags only: no key material, ever.
 */
import { apiClient } from '@/lib/api';
import { apiRequest } from '@/lib/api/client';

export type PipelineStageKey =
  | 'writing.grade'
  | 'writing.grade.review'
  | 'speaking.grade'
  | 'speaking.grade.review'
  | 'speaking.live_voice';

export interface PipelineHop {
  provider: string;
  model: string | null;
  enabled: boolean;
  attempts: number;
  budgetSeconds: number;
  /**
   * The reasoning effort of a GRADING stage. One value for the whole stage (owner directive 2026-10-21):
   * every step runs at it, so the same candidate is never graded at a different depth depending on which
   * route served the run. null = the default depth ("high").
   */
  effort: string | null;
}

export interface PipelineHopView extends PipelineHop {
  /** ready | disabled | or the reason a step is left out of the next run. */
  status: string;
}

/** A model a stage's route really sent in the last 7 days (the model id the provider received). */
export interface PipelineRecentModel {
  provider: string | null;
  model: string | null;
  calls: number;
  succeeded: number;
  lastAt: string;
}

export interface PipelineStage {
  stageKey: PipelineStageKey;
  label: string;
  kind: 'grading' | 'reviewer' | 'voice';
  stageEnabled: boolean;
  version: number;
  /** Saved | LastKnownGood | InitialDefault */
  source: string;
  hops: PipelineHopView[];
  nextRunStartsOn: string | null;
  lastServed: { providerId: string | null; model: string | null; createdAt: string } | null;
  /** True when a grading stage's first enabled step is not the paid Anthropic API (permanent order, 2026-10-15). */
  apiNotFirst: boolean;
  maxDisabled: boolean;
  lastChange: { version: number; kind: string; changedBy: string | null; reason: string | null; at: string } | null;
  /** The approved Claude model for the paid-API route (claude-opus-5-5). */
  approvedClaudeModel?: string;
  /** Plain-language statement of the effort each Claude route runs at (null for stages with none). */
  effortNote?: string | null;
  /** Models actually sent in the last 7 days; null for live voice. */
  recentModels?: PipelineRecentModel[] | null;
}

export interface PipelineProvider {
  code: string;
  name: string;
  dialect: string;
  defaultModel: string;
  isActive: boolean;
  hasKey: boolean;
  lastTestStatus: string | null;
  lastTestedAt: string | null;
  isSubscriptionBridge: boolean;
}

/** pending | applying | applied | cancelled | failed (owner directive 2026-10-11). */
export type PipelineScheduleStatus = 'pending' | 'applying' | 'applied' | 'cancelled' | 'failed';

/**
 * An owner-authored future change of one stage's order and on/off switches. The server applies it as a normal new
 * saved version the moment it falls due; until then it changes nothing.
 */
export interface PipelineSchedule {
  id: string;
  stageKey: PipelineStageKey;
  effectiveAt: string;
  status: PipelineScheduleStatus;
  title: string | null;
  reason: string | null;
  /** What happened when it fell due (applied version, or why it could not be applied). */
  outcome: string | null;
  appliedVersion: number | null;
  appliedAt: string | null;
  createdBy: string | null;
  createdAt: string;
  stageEnabled: boolean;
  hops: PipelineHop[];
}

export interface CreatePipelineScheduleInput {
  stageKey: string;
  /** ISO instant (UTC). Must be in the future. */
  effectiveAt: string;
  stageEnabled: boolean;
  hops: PipelineHopInput[];
  title?: string;
  reason?: string;
  confirmation?: string;
}

export interface PipelinesResponse {
  stages: PipelineStage[];
  providers: PipelineProvider[];
  disableMaxConfirmation: string;
  /** Scheduled order changes, newest effective time first. */
  schedules?: PipelineSchedule[];
  serverNow?: string;
}

export interface PipelineHopInput extends PipelineHop {
  benchmarkRunId?: string | null;
}

export interface SavePipelineInput {
  stageEnabled: boolean;
  hops: PipelineHopInput[];
  expectedVersion: number;
  reason?: string;
  confirmation?: string;
}

export interface PipelineRevision {
  version: number;
  kind: string;
  stageEnabled: boolean;
  hops: PipelineHop[];
  reason: string | null;
  changedBy: string | null;
  at: string;
}

export interface SelfCheckCheck {
  name: string;
  ok: boolean;
  detail?: string | null;
  violations?: Array<{ provider: string; disabledAt: string | null; callsAfterGrace: number; callsInsideGrace: number }>;
  since?: string;
  served?: Array<{ providerId: string | null; outcome: string; calls: number }>;
  probes?: Array<{ provider: string; status: string; latencyMs: number; errorMessage: string | null }>;
}

export interface SelfCheckResponse {
  ranAt: string;
  live: boolean;
  results: Array<{ stageKey: string; label: string; version: number; checks: SelfCheckCheck[] }>;
}

const base = '/v1/admin/ai/pipelines';

export function fetchPipelines(): Promise<PipelinesResponse> {
  return apiClient.get<PipelinesResponse>(base);
}

export function savePipelineStage(stageKey: string, input: SavePipelineInput): Promise<{ stageKey: string; version: number }> {
  return apiClient.put(`${base}/${encodeURIComponent(stageKey)}`, input);
}

export function fetchPipelineHistory(stageKey: string): Promise<PipelineRevision[]> {
  return apiClient.get<PipelineRevision[]>(`${base}/${encodeURIComponent(stageKey)}/history`);
}

export function rollbackPipelineStage(
  stageKey: string,
  toVersion: number,
  expectedVersion: number,
  reason?: string,
): Promise<{ stageKey: string; version: number }> {
  return apiClient.post(`${base}/${encodeURIComponent(stageKey)}/rollback`, { toVersion, expectedVersion, reason });
}

export function restorePipelineDefault(
  stageKey: string,
  expectedVersion: number,
  reason?: string,
): Promise<{ stageKey: string; version: number }> {
  return apiClient.post(`${base}/${encodeURIComponent(stageKey)}/restore-default`, { expectedVersion, reason });
}

/** Schedules a future order change for one stage. Same checks as Save order; applied automatically when due. */
export function createPipelineSchedule(input: CreatePipelineScheduleInput): Promise<PipelineSchedule> {
  return apiClient.post<PipelineSchedule>(`${base}/schedules`, input);
}

/** Cancels a pending scheduled change (audited). */
export function cancelPipelineSchedule(id: string): Promise<void> {
  return apiClient.delete<void>(`${base}/schedules/${encodeURIComponent(id)}`);
}

export function runPipelineSelfCheck(live: boolean): Promise<SelfCheckResponse> {
  return apiClient.post<SelfCheckResponse>(`${base}/self-check?live=${live ? 'true' : 'false'}`);
}

// Phase 2: usage/cost overview, subscriptions, credits
// Every USD figure the overview returns is INTERNALLY TRACKED (our rate-card
// estimate over AiUsageRecords); subscription figures come from our own
// sidecars. Nothing here is provider-verified — the UI must keep saying so.

export type OverviewWindow = 'today' | '7d' | '30d' | 'all';

export interface PipelineBucketUsage {
  bucket: string;
  calls: number;
  successes: number;
  costUsd: number;
}

export interface PipelineProviderUsage {
  providerId: string;
  calls: number;
  successes: number;
  failures: number;
  promptTokens: number;
  completionTokens: number;
  costUsd: number;
  stages: PipelineBucketUsage[];
}

export interface PipelineCostPerUnit {
  count: number;
  totalUsd: number;
  avgUsd: number | null;
}

export interface PipelineLiveVoiceUsage {
  provider: string;
  sessions: number;
}

export interface PipelineClaudeMaxSnapshot {
  utilizationPct: number | null;
  resetsAt: string | null;
  /** reported = our sidecar's counter; estimated = computed from usage rows; unknown = sidecar down. */
  source: string;
  weeklyTokensUsed: number;
  weeklyTokenCap: number;
  writingTokens7d: number;
  speakingTokens7d: number;
}

export interface PipelineReviewerQueueItem {
  assessmentType: string;
  arrived: number;
  inFlight: number;
  codexTotal: number;
  codexSuccess: number;
  codexQuota: number;
  codexTimeout: number;
  apiFallbacks: number;
  completed: number;
  lastFallbackReason: string | null;
}

export interface PipelineCodexReviewerSnapshot {
  source: string;
  requestsThisWeek: number;
  inputTokensThisWeek: number;
  outputTokensThisWeek: number;
  utilizationPct: number | null;
  weekStartedAt: string | null;
  queue: PipelineReviewerQueueItem[];
}

export type CreditGrantKind = 'api_credit' | 'session_credit';

export interface PipelineCreditGrantView {
  id: string;
  providerCode: string;
  /** api_credit (drives the guard) | session_credit (kept separate, never mixed). */
  kind: CreditGrantKind;
  grantUsd: number;
  startsAt: string;
  /** Operator-entered expected expiry; null = unknown. Never provider-verified. */
  expiresAt: string | null;
  /** Months between renewals for a recurring allocation; null = one-off. */
  renewalMonths: number | null;
  note: string | null;
  spentSinceStartUsd: number;
  /** null when spend already exceeds the grant (shown as exhausted, not negative). */
  remainingUsd: number | null;
  createdByAdminName: string;
  createdAt: string;
  /** End of this grant's own window (its expiry or the next grant's start); null = open. */
  windowEnd?: string | null;
  /** A newer grant took over: the credit left here is forfeited, never carried forward. */
  superseded?: boolean;
  expired?: boolean;
  /** The grant that counts right now (not expired, not replaced). Only live grants are added into a bucket. */
  live?: boolean;
  /** "ledger_estimate" or "console_anchored". */
  basis?: string;
  uncoveredUsd?: number;
  forfeitedUsd?: number;
  consoleOrganization?: string | null;
  consoleProject?: string | null;
  consoleGrantRef?: string | null;
  consoleBalanceUsd?: number | null;
  consoleBalanceAt?: string | null;
  /** Ledger-only figure minus the Console reading, at the reading's instant. */
  consoleDeltaUsd?: number | null;
  /** Hours since a live API-credit balance was last verified (the anchoring Console reading, else the grant entry). */
  consoleAgeHours?: number | null;
  /** True when that age is past the credit reading maximum age setting. */
  consoleStale?: boolean;
}

/** One credit bucket (API credits or Cloud Session Credits) — never summed together. */
export interface PipelineCreditEntitlement {
  kind: CreditGrantKind;
  label: string;
  providerCode: string;
  allocatedUsd: number;
  consumedUsd: number;
  remainingUsd: number | null;
  nextRenewalOrExpiryAt: string | null;
  renewalMonths: number | null;
  activeGrants: number;
  /** Always false: neither vendor exposes a balance API. */
  providerVerified: boolean;
}

/** Best-effort Anthropic credit probe result — availability only, never a balance. */
export interface AnthropicCreditProbe {
  /**
   * The server's enum name (PascalCase), e.g. "Available" | "Exhausted" | "KeyInvalid" | "KeyMissing" |
   * "RateLimited" | "Unreachable" | "Unknown". Compare case-insensitively.
   */
  status: string;
  creditAvailable: boolean | null;
  httpStatus: number | null;
  detail: string | null;
  checkedAt: string;
  model: string | null;
}

export interface PipelineEntitlements {
  apiCredits: PipelineCreditEntitlement[];
  sessionCredits: PipelineCreditEntitlement[];
  guard: CreditGuardState | null;
  anyApiCreditRecorded: boolean;
  note: string;
  creditProbe: AnthropicCreditProbe | null;
}

/** One fallback reason and how many reviews used it. */
export interface ReviewerFallbackReasonCount {
  reason: string;
  count: number;
}

/**
 * Reviewer performance over the selected window, from the durable reviewer-run rows (survives restarts and can be
 * grouped by submission, unlike the in-process counters). Every percentage is null when it cannot be computed —
 * render it as "Unknown", never as 0.
 */
export interface ReviewerPerformance {
  assessmentType: string;
  uniqueSubmissions: number;
  totalRuns: number;
  succeeded: number;
  failed: number;
  successPct: number | null;
  codexRuns: number;
  codexSuccess: number;
  codexFailure: number;
  codexSuccessPct: number | null;
  codexFailurePct: number | null;
  apiFallbacks: number;
  apiFallbackPct: number | null;
  fallbackReasons: ReviewerFallbackReasonCount[];
  apiFallbackSpendUsd: number;
  avgDurationMs: number | null;
  p95DurationMs: number | null;
  avgScoreBefore: number | null;
  avgScoreAfter: number | null;
  avgAdjustment: number | null;
  significantChanges: number;
  significantChangePct: number | null;
  significantChangeDefinition: string;
}

/** One usage window of one subscription account: 5h rolling or weekly (owner directive 2026-10-10). */
export interface PipelineSubscriptionAccountWindow {
  label: '5h' | 'weekly';
  usedTokens: number;
  /** The operator-set safety budget for this window; null = no cap, so no estimate is possible. */
  cap: number | null;
  usedPct: number | null;
  resetsAt: string | null;
  windowStartedAt: string | null;
}

export type SubscriptionAccountStanding = 'serving' | 'parked' | 'cooldown' | 'drained';

export interface PipelineSubscriptionAccountView {
  providerCode: string;
  /** claude-max | codex — the pool only ever permutes accounts inside one group. */
  group: 'claude-max' | 'codex';
  name: string | null;
  standing: SubscriptionAccountStanding;
  standingReason: string | null;
  windows: PipelineSubscriptionAccountWindow[];
  lastQuotaErrorAt: string | null;
  lastQuotaErrorKind: string | null;
  cooldownUntil: string | null;
  sampledAt: string;
  /** false = the sidecar gave us no information at all; never "out of quota". */
  reachable: boolean;
  /** A Codex account's pasted access token (owner directive 2026-10-21); never the token itself. Absent for Claude. */
  accessToken?: CodexAccessTokenStatus | null;
}

/** none = nothing pasted; ok/expiring = verified; expired/rejected = the stored login serves the account instead. */
export type CodexAccessTokenState = 'none' | 'ok' | 'expiring' | 'expired' | 'rejected' | 'unverified';

export interface CodexAccessTokenStatus {
  providerCode: string;
  hasToken: boolean;
  state: CodexAccessTokenState;
  /** Last four characters, for recognition only. */
  last4: string | null;
  expiresAt: string | null;
  noExpiry: boolean;
  daysLeft: number | null;
  addedAt: string | null;
  addedBy: string | null;
  lastVerifiedAt: string | null;
  lastVerifyStatus: string | null;
  lastVerifyMessage: string | null;
  /** When a live call last found the token refused and was served by the stored login instead. */
  lastFallbackAt: string | null;
  /** When a live call last came back marked as served by the token (positive evidence). */
  lastServedAt?: string | null;
}

export interface CodexAccessTokenCheck {
  /** ok | quota | rejected | busy | outdated_sidecar | unreachable */
  status: string;
  accepted: boolean;
  message: string | null;
  credential: string | null;
  model: string | null;
  durationMs: number | null;
}

export interface CodexAccessTokenResponse {
  status: CodexAccessTokenStatus;
  check?: CodexAccessTokenCheck;
}

export interface SubscriptionPoolPolicyView {
  switchPercent: number;
  cooldownFloorMinutes: number;
  refreshSeconds: number;
}

export interface PipelineOverview {
  window: OverviewWindow;
  windowStart: string | null;
  generatedAt: string;
  providers: PipelineProviderUsage[];
  stageTotals: PipelineBucketUsage[];
  writingLetter: PipelineCostPerUnit;
  speakingAssessment: PipelineCostPerUnit;
  reviewerRun: PipelineCostPerUnit;
  liveVoiceSessions: PipelineLiveVoiceUsage[];
  claudeMax: PipelineClaudeMaxSnapshot;
  codexReviewer: PipelineCodexReviewerSnapshot;
  credits: PipelineCreditGrantView[];
  subscriptionAccounts: PipelineSubscriptionAccountView[];
  subscriptionPool: SubscriptionPoolPolicyView;
  creditGuard?: CreditGuardState | null;
  /** API credits vs Cloud Session Credits, kept separate, plus the guard and the credit probe. */
  entitlements?: PipelineEntitlements | null;
  /** Durable reviewer performance for the window (unique submissions, P95, score adjustment). */
  reviewerPerformance?: ReviewerPerformance[] | null;
}

/** The runtime credit-guard snapshot (owner directive 2026-10-09; permanent-order clarification 2026-10-15). */
export interface CreditGuardState {
  active: boolean;
  /**
   * The server's enum name (PascalCase): "None" | "Demoted" | "Skipped" | "Unverified".
   * "Unverified" = no grant recorded, so the API hop is demoted behind Max (never assume the API is free).
   * Compare case-insensitively.
   */
  mode: string;
  providerCode: string;
  grantId: string | null;
  grantUsd: number;
  spentUsd: number;
  remainingUsd: number;
  reserveUsd: number;
  floorUsd: number;
  grantStartsAt: string | null;
  grantExpiresAt: string | null;
  renewalMonths: number | null;
  checkedAt: string;
  basis?: string;
  uncoveredUsd?: number;
  consoleBalanceUsd?: number | null;
  consoleBalanceAt?: string | null;
  /** Hours since the balance was last verified; stale = past the credit reading maximum age setting. */
  consoleAgeHours?: number | null;
  consoleStale?: boolean;
}

export function fetchPipelineOverview(window: OverviewWindow = '7d'): Promise<PipelineOverview> {
  return apiClient.get<PipelineOverview>(`${base}/overview?window=${encodeURIComponent(window)}`);
}

/** The rotation's own view of every subscription account, refreshed live (not the 60s dashboard cache). */
export function fetchSubscriptionAccounts(): Promise<{
  policy: SubscriptionPoolPolicyView;
  lastRefreshedAt: string | null;
  accounts: PipelineSubscriptionAccountView[];
}> {
  return apiClient.get(`${base}/accounts`);
}

/** Park an account at the back of its engine group (or restore it). Audited. */
export function drainSubscriptionAccount(
  providerCode: string,
  drain: boolean,
  reason?: string,
): Promise<{ providerCode: string; drained: boolean }> {
  return apiClient.put<{ providerCode: string; drained: boolean }>(`${base}/accounts/drain`, {
    providerCode,
    drain,
    reason,
  });
}

/**
 * Paste a Codex access token for one Codex account (owner directive 2026-10-21). The server checks it against that
 * account's sidecar first and saves it only if it authenticated a real call. The token is write-only: it is never
 * returned. Give the expiry date shown when the token was created, or `noExpiry`.
 */
export function saveCodexAccessToken(
  providerCode: string,
  input: { token: string; expiresAt?: string | null; noExpiry?: boolean; reason?: string },
): Promise<CodexAccessTokenResponse> {
  return apiClient.put<CodexAccessTokenResponse>(
    `${base}/accounts/${encodeURIComponent(providerCode)}/access-token`,
    { token: input.token, expiresAt: input.expiresAt ?? null, noExpiry: input.noExpiry ?? false, reason: input.reason },
  );
}

/** One tiny real call on the saved token alone (no stored-login fallback). Admin click only. */
export function verifyCodexAccessToken(providerCode: string): Promise<CodexAccessTokenResponse> {
  return apiClient.post<CodexAccessTokenResponse>(
    `${base}/accounts/${encodeURIComponent(providerCode)}/access-token/verify`,
    {},
  );
}

/**
 * The same tiny call through the dispatch path a live grade uses (the API attaches the saved token), so it proves the
 * production route, not only the token. Admin click only.
 */
export function verifyCodexAccessTokenRoute(providerCode: string): Promise<CodexAccessTokenResponse> {
  return apiClient.post<CodexAccessTokenResponse>(
    `${base}/accounts/${encodeURIComponent(providerCode)}/access-token/verify-route`,
    {},
  );
}

/** Remove the saved token; the account goes back to its stored device-code login. Audited. */
export function removeCodexAccessToken(providerCode: string, reason?: string): Promise<{ status: CodexAccessTokenStatus }> {
  const query = reason ? `?reason=${encodeURIComponent(reason)}` : '';
  return apiClient.delete<{ status: CodexAccessTokenStatus }>(
    `${base}/accounts/${encodeURIComponent(providerCode)}/access-token${query}`,
  );
}

/**
 * One tiny real call on ONE model id at ONE effort, straight to that subscription account's sidecar, so the
 * owner can prove a model (for example claude-haiku-5-5) is really served by that account's subscription.
 * Admin click only: it writes nothing, never runs on a schedule and never runs in CI.
 */
export function probeSubscriptionModel(
  providerCode: string,
  input: { model?: string | null; effort?: string | null },
): Promise<ClaudeModelProbeResult> {
  return apiClient.post<ClaudeModelProbeResult>(
    `${base}/accounts/${encodeURIComponent(providerCode)}/probe-model`,
    { model: input.model ?? null, effort: input.effort ?? null },
  );
}

export interface ClaudeModelProbeResult {
  /** ok | unsupported_model | empty | quota | auth | busy | outdated_sidecar | unreachable | error */
  status: string;
  accepted: boolean;
  message: string | null;
  /** The model id that was asked for. */
  model: string | null;
  /** The model the account really served (a silent substitution shows up here). */
  servedModel: string | null;
  effort: string | null;
  durationMs: number | null;
  reply: string | null;
}

/** The percent of a window at which the runtime prefers another account. Audited. */
export function setSubscriptionPoolThreshold(
  switchPercent: number,
  reason?: string,
): Promise<{ policy: { switchPercent: number } }> {
  return apiClient.put<{ policy: { switchPercent: number } }>(`${base}/accounts/threshold`, {
    switchPercent,
    reason,
  });
}

export interface CreditGrantInput {
  providerCode: string;
  grantUsd: number;
  startsAt?: string;
  note?: string;
  /** api_credit (default) | session_credit — never mixed in the dashboard or the guard. */
  kind?: CreditGrantKind;
  expiresAt?: string;
  /** Months between renewals for a recurring allocation (e.g. the monthly Max 20x API credit). */
  renewalMonths?: number;
  consoleOrganization?: string;
  consoleProject?: string;
  consoleGrantRef?: string;
  /** Balance read in the Claude Console; needs consoleBalanceAt. */
  consoleBalanceUsd?: number;
  consoleBalanceAt?: string;
}

export interface ConsoleReadingInput {
  balanceUsd: number;
  readAt?: string;
  organization?: string;
  project?: string;
  grantRef?: string;
}

/** What the balance made of a saved reading (API-credit grants only; the server answers 409 ai_credit_console_not_live_window before saving a reading that cannot count). */
export interface ConsoleReadingResult {
  id: string;
  readAt?: string | null;
  /** "console_anchored" when the reading now anchors the balance, else "ledger_estimate". */
  basis?: string | null;
  anchorUsed?: boolean;
  remainingUsd?: number | null;
  /** The guard mode of the guarded provider after the reading, lowercase; absent for other providers. */
  guardMode?: string | null;
}

/** Records a Claude Console balance against one grant (audited): remaining becomes that reading minus usage since. */
export function recordConsoleReading(id: string, input: ConsoleReadingInput): Promise<ConsoleReadingResult> {
  return apiClient.post<ConsoleReadingResult>(`${base}/credit-grants/${encodeURIComponent(id)}/console-reading`, input);
}

export function createCreditGrant(input: CreditGrantInput): Promise<{ id: string }> {
  return apiClient.post<{ id: string }>(`${base}/credit-grants`, input);
}

export function deleteCreditGrant(id: string): Promise<void> {
  return apiClient.delete<void>(`${base}/credit-grants/${encodeURIComponent(id)}`);
}

/**
 * Best-effort Anthropic credit availability check (owner directive 2026-10-15). Anthropic publishes no
 * balance API, so the result can only be available / exhausted / unknown — never an amount.
 * Pass force to bypass the cached result.
 */
export function probeAnthropicCredit(force = false): Promise<AnthropicCreditProbe> {
  return apiClient.post<AnthropicCreditProbe>(`${base}/credit-probe?force=${force ? 'true' : 'false'}`, {});
}

// Cost breakdown (owner directive 2026-10-10)
// Writing and Speaking cost by processing stage. Every figure is an internally
// tracked estimate (provider-reported tokens x list prices, or connected live
// voice minutes x an operator rate). A subscription route is never an API
// charge: its cost is 0 and its API-equivalent value is reported separately.

export type CostRowKind = 'subscription' | 'api' | 'live_voice';
export type CostBasis =
  | 'subscription'
  | 'rate_card'
  | 'stored_estimate'
  | 'duration_estimate'
  | 'duration_assumed'
  | 'reported_tokens'
  | 'mixed'
  | 'unpriced';

export interface CostRow {
  providerId: string;
  providerName: string;
  model: string;
  kind: CostRowKind;
  requests: number;
  successes: number;
  failedAttempts: number;
  retries: number;
  promptTokens: number;
  completionTokens: number;
  cacheTokens: number;
  costUsd: number;
  apiEquivalentUsd: number | null;
  basis: CostBasis;
  minutes: number | null;
  /** Live voice sessions that carried provider-reported token usage. */
  reportedSessions: number;
}

export interface CostComponent {
  key: string;
  label: string;
  requests: number;
  failedAttempts: number;
  retries: number;
  promptTokens: number;
  completionTokens: number;
  cacheTokens: number;
  subscriptionRequests: number;
  apiRequests: number;
  apiUsd: number;
  subscriptionApiEquivalentUsd: number;
  rows: CostRow[];
}

export interface WritingCostBlock {
  grading: CostComponent;
  reviewer: CostComponent;
  totalUsd: number;
  letters: number;
  avgPerLetterUsd: number | null;
}

export interface SpeakingCostBlock {
  liveVoice: CostComponent;
  grading: CostComponent;
  reviewer: CostComponent;
  audioModel: CostComponent;
  totalUsd: number;
  singleCards: number;
  fullMocks: number;
  avgPerSingleCardUsd: number | null;
  avgPerFullMockUsd: number | null;
  avgPerAssessmentUsd: number | null;
  liveVoiceSessions: number;
  liveVoiceMinutes: number;
  /** Minutes whose provider is no longer recorded: they are not priced. */
  liveVoiceUnpricedMinutes: number;
  liveVoiceReportedSessions: number;
}

export interface PromoGrantCost {
  grantId: string;
  providerCode: string;
  grantUsd: number;
  startsAt: string;
  note: string | null;
  consumedInWindowUsd: number;
  consumedTotalUsd: number;
  remainingUsd: number;
  overflowUsd: number;
}

export interface MoneyBlock {
  grossApiUsd: number;
  pipelineApiUsd: number;
  otherFeaturesApiUsd: number;
  subscriptionApiEquivalentUsd: number;
  promoConsumedUsd: number;
  promoRemainingUsd: number;
  outOfPocketUsd: number;
  grants: PromoGrantCost[];
}

export interface CostBreakdown {
  window: OverviewWindow;
  windowStart: string | null;
  generatedAt: string;
  writing: WritingCostBlock;
  speaking: SpeakingCostBlock;
  money: MoneyBlock;
}

export interface CostWindowSummary {
  window: OverviewWindow;
  label: string;
  writingGradingUsd: number;
  writingReviewerUsd: number;
  writingTotalUsd: number;
  letters: number;
  writingAvgPerLetterUsd: number | null;
  speakingLiveVoiceUsd: number;
  speakingGradingUsd: number;
  speakingReviewerUsd: number;
  speakingAudioUsd: number;
  speakingTotalUsd: number;
  singleCards: number;
  fullMocks: number;
  speakingAvgPerAssessmentUsd: number | null;
  speakingAvgPerFullMockUsd: number | null;
  grossApiUsd: number;
  promoConsumedUsd: number;
  outOfPocketUsd: number;
}

export interface CostRunLeg {
  providerId: string;
  providerName: string;
  model: string;
  kind: CostRowKind;
  calls: number;
  failed: number;
  costUsd: number;
}

export interface CostRunPart {
  costUsd: number;
  calls: number;
  failed: number;
  retries: number;
  legs: CostRunLeg[];
}

export interface CostRun {
  kind: 'writing' | 'speaking_card' | 'speaking_mock';
  at: string;
  learner: string;
  succeeded: boolean;
  grading: CostRunPart;
  reviewer: CostRunPart;
  audio: CostRunPart;
  liveVoice: CostRunPart;
  totalUsd: number;
}

export interface LiveVoiceRateView {
  provider: 'openai' | 'gemini';
  name: string;
  model: string;
  perMinuteUsd: number;
  /** false = the built-in starting assumption is in use, not a figure the owner entered. */
  ownerSet: boolean;
  updatedBy: string | null;
  updatedAt: string | null;
  /** Optional blended USD per 1M tokens; both set = sessions with reported usage are priced from tokens. */
  inputPerMillionUsd: number | null;
  outputPerMillionUsd: number | null;
}

export interface CostBreakdownResponse {
  selected: CostBreakdown;
  summary: CostWindowSummary[];
  runs: CostRun[];
  liveVoiceRates: LiveVoiceRateView[];
  rateCardVerifiedOn: string;
}

export function fetchCostBreakdown(window: OverviewWindow = '7d'): Promise<CostBreakdownResponse> {
  return apiClient.get<CostBreakdownResponse>(`${base}/cost-breakdown?window=${encodeURIComponent(window)}`);
}

/** Sets the per-minute live voice rate used to price connected minutes. Audited. */
export function saveLiveVoiceRate(
  provider: 'openai' | 'gemini',
  perMinuteUsd: number,
  options?: { inputPerMillionUsd?: number | null; outputPerMillionUsd?: number | null; reason?: string },
): Promise<{ provider: string; perMinuteUsd: number }> {
  return apiClient.put<{ provider: string; perMinuteUsd: number }>(`${base}/live-voice-rates`, {
    provider,
    perMinuteUsd,
    inputPerMillionUsd: options?.inputPerMillionUsd ?? null,
    outputPerMillionUsd: options?.outputPerMillionUsd ?? null,
    reason: options?.reason,
  });
}

export interface ReconciliationCheck {
  name: string;
  ok: boolean;
  detail: string;
}

export interface CostReconciliation {
  window: OverviewWindow;
  generatedAt: string;
  checks: ReconciliationCheck[];
}

/** On-demand evidence: recomputes the cost figures through independent paths and compares them. Read-only. */
export function fetchCostReconciliation(window: OverviewWindow = '7d'): Promise<CostReconciliation> {
  return apiClient.get<CostReconciliation>(`${base}/cost-breakdown/reconciliation?window=${encodeURIComponent(window)}`);
}

// Route benchmarks (the gate a model that leaves Claude must pass)

export interface BenchmarkRun {
  id: string;
  featureCode: string;
  providerCode: string;
  model: string;
  corpusVersion: string | null;
  passed: boolean;
  recordedAt: string;
}

export interface BenchmarkResult {
  runId: string;
  passed: boolean;
  failures: string[];
}

const opsBase = '/v1/admin/ai';

export async function fetchBenchmarkRuns(featureCode?: string): Promise<BenchmarkRun[]> {
  const query = featureCode ? `?featureCode=${encodeURIComponent(featureCode)}` : '';
  const response = await apiClient.get<{ rows: BenchmarkRun[] }>(`${opsBase}/benchmark-runs${query}`);
  return response.rows;
}

/**
 * Calls the candidate model on the benchmark corpus through the real dispatch path; spends a few cents.
 * A Codex seat at medium reasoning can take minutes across the corpus, so this request must outlive the
 * shared 30 s API timeout (owner bug found 15 Dec 2026: the client aborted first and the benchmark never recorded).
 */
export function runBenchmark(input: { featureCode: string; providerCode: string; model: string }): Promise<BenchmarkResult> {
  return apiRequest<BenchmarkResult>(
    `${opsBase}/benchmark-runs/run`,
    { method: 'POST', body: JSON.stringify(input) },
    { json: true, maxRetries: 0, timeoutMs: 900_000 },
  );
}
