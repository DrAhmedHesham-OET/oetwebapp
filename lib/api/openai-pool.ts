import { apiClient } from '@/lib/api';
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
  grants: OpenAiPoolGrantView[];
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
