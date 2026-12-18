import { apiClient, fetchAuthorizedBlob } from '@/lib/api';
import type { CodexAccessTokenStatus } from '@/lib/api/ai-pipelines';

export interface OpenAiPoolGrantView {
  id: string;
  accountId: string;
  label: string;
  kind: 'promo' | 'monthly' | 'other' | string;
  amountUsd: number;
  startsAt: string;
  expiresAt: string;
  notes: string | null;
  isActive: boolean;
  state: 'active' | 'upcoming' | 'expired' | 'disabled';
  updatedAt: string;
  updatedBy: string | null;
}

export interface OpenAiPoolApiAccount {
  id: string;
  label: string;
  apiKeyHint: string;
  isActive: boolean;
  priority: number;
  exhaustedUntil: string | null;
  requestsUsedThisMonth: number;
  order: number;
  /** Set only while a provider refusal still parks the account. */
  parkedUntil: string | null;
  /** Derived from the stored state; the pool keeps no refusal text of its own. */
  lastRefusalReason: string | null;
  lastCheckedAt: string | null;
  skippedByRule: boolean;
  grants: OpenAiPoolGrantView[];
}

/** One row of the funding order as the pool really tries it. The last row is the configured paid key. */
export interface OpenAiPoolOrderRow {
  rank: number;
  accountId: string | null;
  label: string;
  reason: string;
  listed: boolean;
  tried: boolean;
  skipped: boolean;
  parkedUntil: string | null;
  capReached: boolean;
}

export interface OpenAiPoolWarning {
  code: 'pool_off' | 'no_gift_route' | string;
  message: string;
}

export interface OpenAiPoolCodexSeat {
  providerCode: string;
  name: string;
  isActive: boolean;
  standing: 'serving' | 'parked' | 'cooldown' | 'drained' | 'unknown' | string;
  reachable: boolean;
  cooldownUntil: string | null;
  lastQuotaErrorAt: string | null;
  lastQuotaErrorKind: string | null;
  windows: { label: string; usedTokens: number; cap: number | null; usedPct: number | null; resetsAt: string | null }[];
  accessToken: CodexAccessTokenStatus | null;
}

export interface OpenAiPoolOverview {
  generatedAt: string;
  /** The owner-approved order saved in openai.pool.account_order (labels or ids); empty means the built-in rule. */
  approvedOrder: string[];
  /** Labels in the order live voice really tries them now, ending with the configured paid key. */
  effectiveOrder: string[];
  orderDisclosure: OpenAiPoolOrderRow[];
  orderMismatch: boolean;
  orderMismatchReasons: string[];
  skipExpiredGrantAccounts: boolean;
  warnings: OpenAiPoolWarning[];
  spendAlerts: {
    geminiMonthlyCapUsd: number;
    geminiAlertPcts: string[];
    maxWindowAlertPct: number;
  };
  switches: {
    liveVoicePoolEnabled: boolean;
    parkHours: number;
    resetAlertEnabled: boolean;
    resetAlertEmail: string;
    resetAlertRepeatHours: number;
    paidAlertEnabled: boolean;
    paidAlertCooldownHours: number;
    alertScanMinutes: number;
  };
  totals: {
    activeCreditUsd: number;
    nextExpiry: string | null;
    apiAccountCount: number;
    codexSeatCount: number;
    codexSeatsServing: number;
    paidFallbackConfigured: boolean;
  };
  apiAccounts: OpenAiPoolApiAccount[];
  grants: OpenAiPoolGrantView[];
  codexSeats: OpenAiPoolCodexSeat[];
  lastCodexAlertAt: string | null;
  alertsSingleRecipient: string | null;
}

export interface OpenAiGrantInput {
  accountId: string;
  label: string;
  kind: 'promo' | 'monthly' | 'other';
  amountUsd: number;
  startsAt: string;
  expiresAt: string;
  notes: string | null;
  isActive: boolean;
}

const base = '/v1/admin/ai/openai-pool';

export function fetchOpenAiPool(): Promise<OpenAiPoolOverview> {
  return apiClient.get<OpenAiPoolOverview>(base);
}

export function createOpenAiGrant(input: OpenAiGrantInput): Promise<OpenAiPoolOverview> {
  return apiClient.post<OpenAiPoolOverview>(`${base}/grants`, input);
}

export function updateOpenAiGrant(id: string, input: OpenAiGrantInput): Promise<OpenAiPoolOverview> {
  return apiClient.put<OpenAiPoolOverview>(`${base}/grants/${encodeURIComponent(id)}`, input);
}

export function deleteOpenAiGrant(id: string): Promise<{ deleted: string }> {
  return apiClient.delete<{ deleted: string }>(`${base}/grants/${encodeURIComponent(id)}`);
}

/** Read-only ledger. Every USD figure is an estimate from the platform's own records, never an invoice. */
export interface OpenAiLedgerLiveRow {
  day: string;
  provider: string;
  fundingLabel: string;
  fundingBasis: 'recorded' | 'inferred_pool_off' | 'single_key' | 'not_recorded' | string;
  sessions: number;
  providerBilledMinutes: number;
  estimatedMinutes: number;
  estimatedUsd: number;
}

export interface OpenAiLedgerRate {
  provider: string;
  perMinuteUsd: number;
  source: string;
}

export interface OpenAiLedgerUsageRow {
  day: string;
  providerId: string | null;
  keySource: string;
  accountId: string | null;
  accountLabel: string;
  calls: number;
  successes: number;
  estimatedUsd: number;
  basis: string;
}

export interface OpenAiLedgerGrantRow {
  id: string;
  accountId: string;
  label: string;
  kind: string;
  faceValueUsd: number;
  startsAt: string;
  expiresAt: string;
  isActive: boolean;
  state: string;
}

export interface OpenAiPoolLedger {
  generatedAt: string;
  range: string;
  from: string;
  to: string;
  basis: string;
  statement: string;
  liveVoice: { title: string; rates: OpenAiLedgerRate[]; rows: OpenAiLedgerLiveRow[]; truncated: boolean };
  aiUsage: { title: string; rows: OpenAiLedgerUsageRow[] };
  recordedGrants: { title: string; rows: OpenAiLedgerGrantRow[] };
  notRecorded: { title: string; liveVoiceSessionsFundingNotRecorded: number; aiUsageCallsWithoutAccount: number; notes: string[] };
  geminiMonth: {
    month: string;
    textUsd: number;
    liveUsd: number;
    totalUsd: number;
    capUsd: number;
    percentOfCap: number | null;
    basis: string;
  };
}

function ledgerPath(from: string, to: string, format?: 'csv'): string {
  const query = `from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}`;
  return `${base}/ledger?${query}${format ? `&format=${format}` : ''}`;
}

export function fetchOpenAiPoolLedger(from: string, to: string): Promise<OpenAiPoolLedger> {
  return apiClient.get<OpenAiPoolLedger>(ledgerPath(from, to));
}

export function fetchOpenAiPoolLedgerCsv(from: string, to: string): Promise<Blob> {
  return fetchAuthorizedBlob(ledgerPath(from, to, 'csv'));
}
