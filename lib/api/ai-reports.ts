/**
 * Typed client for the automated Daily AI Cost & Usage Report (`/v1/admin/ai/reports`).
 * Same permission as the other AI admin pages (`ai_config`).
 */
import { apiClient } from '@/lib/api';
import { apiBlobRequest } from '@/lib/api/client';

const base = '/v1/admin/ai/reports';

export interface AiReportSettings {
  enabled: boolean;
  sendHourCairo: number;
  sendMinuteCairo: number;
  timeZone: string;
  recipients: string[];
  updatedAt: string;
  defaults: { recipients: string[]; sendHourCairo: number; sendMinuteCairo: number };
}

export interface AiReportDeliveryView {
  id: string;
  reportRunId: string;
  recipient: string;
  status: 'sent' | 'failed' | string;
  provider: string | null;
  messageId: string | null;
  errorCode: string | null;
  errorMessage: string | null;
  attemptedAt: string;
  completedAt: string | null;
}

export interface AiReportRunView {
  id: string;
  periodLabel: string;
  periodStart: string;
  periodEnd: string;
  generatedAt: string;
  dataFreshnessAt: string;
  status: 'succeeded' | 'partial' | 'failed' | string;
  trigger: 'scheduled' | 'manual' | string;
  requestedByAdminId: string | null;
  error: string | null;
  hasPdf: boolean;
  hasCsv: boolean;
  alertCount: number;
  deliveries: AiReportDeliveryView[];
}

export function fetchAiReportSettings(): Promise<AiReportSettings> {
  return apiClient.get<AiReportSettings>(`${base}/settings`);
}

export function saveAiReportSettings(input: {
  enabled: boolean;
  sendHourCairo: number;
  sendMinuteCairo: number;
  recipients: string[];
}): Promise<{ enabled: boolean; sendHourCairo: number; sendMinuteCairo: number; recipients: string[] }> {
  return apiClient.put(`${base}/settings`, input);
}

export function fetchAiReportHistory(take = 30): Promise<{ runs: AiReportRunView[] }> {
  return apiClient.get<{ runs: AiReportRunView[] }>(`${base}/history?take=${take}`);
}

export function fetchAiReportDeliveries(take = 50): Promise<{ deliveries: AiReportDeliveryView[] }> {
  return apiClient.get<{ deliveries: AiReportDeliveryView[] }>(`${base}/deliveries?take=${take}`);
}

/** Manual generation. `send: true` also emails the report; `recipients` overrides the configured list. */
export function generateAiReport(input?: {
  send?: boolean;
  recipients?: string[];
}): Promise<{ id: string; periodLabel: string; sent: boolean }> {
  return apiClient.post(`${base}/generate`, input ?? { send: false });
}

export function resendAiReportDelivery(deliveryId: string): Promise<{ deliveries: AiReportDeliveryView[] }> {
  return apiClient.post(`${base}/deliveries/${encodeURIComponent(deliveryId)}/resend`, {});
}

/** Absolute API URL for a stored attachment (the browser follows it with the session cookie). */
export function aiReportDownloadPath(runId: string, kind: 'pdf' | 'csv'): string {
  return `${base}/runs/${encodeURIComponent(runId)}/${kind}`;
}

/**
 * Downloads a stored PDF/CSV attachment. Uses the shared blob pipeline so the Bearer token and CSRF headers are
 * attached exactly as for every other API call, then hands the bytes to the browser.
 */
export async function downloadAiReportAttachment(
  runId: string,
  kind: 'pdf' | 'csv',
  fileName: string,
): Promise<void> {
  const blob = await apiBlobRequest(aiReportDownloadPath(runId, kind));
  const url = URL.createObjectURL(blob);
  try {
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = fileName;
    document.body.appendChild(anchor);
    anchor.click();
    anchor.remove();
  } finally {
    // Revoke on the next tick so the click has started the download.
    setTimeout(() => URL.revokeObjectURL(url), 0);
  }
}

// ─── Reviewer-subscription and candidate-Sami monitoring (owner directive 2026-10-17) ───────────────────────────
// GET /v1/admin/ai/reports/monitoring?window=today|7d|30d|all. Read-only evidence; nothing here changes a reviewer,
// a route or a quota. A subscription review's dollar figure is an INTERNAL ESTIMATE and is never cash.

export type AiMonitoringWindow = 'today' | '7d' | '30d' | 'all';

export interface AiMonitoringAlert {
  code: string;
  severity: 'critical' | 'warning' | 'info' | string;
  title: string;
  detail: string;
  route: string;
}

export interface ReviewerAccountUsage {
  account: string;
  kind: string;
  isSubscription: boolean;
  reviews: number;
  successes: number;
  failures: number;
  retries: number;
  inputTokens: number;
  outputTokens: number;
  avgTokensPerReview: number | null;
  p95TokensPerReview: number | null;
  maxTokensPerReview: number;
  abnormalReviews: number;
  estimatedEquivalentUsd: number;
  cashUsd: number;
}

export interface ReviewerUsageReport {
  window: string;
  reviews: number;
  inputTokens: number;
  outputTokens: number;
  avgTokensPerReview: number | null;
  p95TokensPerReview: number | null;
  cashUsd: number;
  subscriptionEquivalentUsd: number;
  abnormalRule: string;
  accounts: ReviewerAccountUsage[];
  abnormal: Array<{ at: string; account: string; featureCode: string; inputTokens: number; outputTokens: number }>;
  allowances: Array<{ name: string; utilizationPct: number | null; source: string; windowStartedAt: string | null }>;
  fallbacks: Array<{
    assessmentType: string;
    reviews: number;
    apiFallbacks: number;
    apiFallbackPct: number | null;
    apiFallbackSpendUsd: number;
    /** Ledger provider calls (failed and cancelled included) in the same window; `reviews` above counts review runs. */
    providerCalls: number;
    failedCalls: number;
    paidApiCalls: number;
    runsRecordedSince: string | null;
  }>;
  alerts: AiMonitoringAlert[];
}

export interface SamiModelUsage {
  providerId: string;
  model: string;
  isPrimary: boolean;
  requests: number;
  successes: number;
  failures: number;
  successPct: number | null;
  avgLatencyMs: number | null;
  p95LatencyMs: number | null;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
  throttled: number;
  role: 'Primary' | 'Fallback' | 'Other' | string;
}

export interface SamiMonitorReport {
  window: string;
  configuredPrimary: string | null;
  configuredFallback: string | null;
  planName: string;
  requests: number;
  successes: number;
  failures: number;
  fallbackPct: number | null;
  fallbackActivations: number;
  primaryRequests: number;
  /** Free Sami Trial calls inside the totals (reporting only, never a limit). */
  trialRequests?: number;
  trialCostUsd?: number;
  totalCostUsd?: number;
  throttled: number;
  models: SamiModelUsage[];
  allowances: Array<{
    label: string;
    modelKey: string;
    used5hUsd: number;
    limit5hUsd: number;
    used7dUsd: number;
    limit7dUsd: number;
    used30dUsd: number;
    limit30dUsd: number;
    ratio: number;
  }>;
  alerts: AiMonitoringAlert[];
}

export function fetchAiMonitoring(
  window: AiMonitoringWindow,
): Promise<{ window: string; reviewer: ReviewerUsageReport; sami: SamiMonitorReport }> {
  return apiClient.get(`${base}/monitoring?window=${window}`);
}
