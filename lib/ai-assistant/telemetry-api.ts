/**
 * Admin-only provider/model telemetry for the AI assistant.
 * Mirrors `GET /v1/admin/ai-assistant/stats/providers`
 * (AiAssistantProviderTelemetryEndpoints), aggregated from real AiUsageRecord rows.
 *
 * A metric with no underlying samples is `null`, never `0`.
 */

import { apiClient } from '@/lib/api';

export interface AssistantTelemetryErrorCount {
  /** Machine error code; null when a failed call recorded none (see `outcome`). */
  errorCode: string | null;
  /** AiCallOutcome name: ProviderError, GatewayRefused, Cancelled, Timeout, PlatformError. */
  outcome: string;
  count: number;
}

export interface AssistantProviderTelemetryRow {
  /** Null = refused before any provider was contacted. */
  providerId: string | null;
  model: string | null;
  calls: number;
  successes: number;
  failures: number;
  /** 0..1; null only when `calls` is 0. */
  successRate: number | null;
  /** Number of successful calls the latency figures are computed from. */
  latencySamples: number;
  avgLatencyMs: number | null;
  p50LatencyMs: number | null;
  p95LatencyMs: number | null;
  inputTokens: number;
  outputTokens: number;
  /** CalculatedCostUsd when present, otherwise the call-time CostEstimateUsd. */
  costUsd: number;
  topErrors: AssistantTelemetryErrorCount[];
  firstCallAt: string;
  lastCallAt: string;
}

export interface AssistantRecentCall {
  id: string;
  createdAt: string;
  providerId: string | null;
  model: string | null;
  featureCode: string;
  latencyMs: number;
  inputTokens: number;
  outputTokens: number;
  costUsd: number;
  /** AiCallOutcome name, e.g. Success, ProviderError, GatewayRefused. */
  outcome: string;
  success: boolean;
  errorCode: string | null;
  /** Route trace: which policy rule decided the credential source. */
  policyTrace: string | null;
  /** Failover trail across accounts, when the call retried. */
  failoverTrace: string | null;
}

export interface AssistantProviderTelemetry {
  generatedAt: string;
  windowDays: number;
  windowStart: string;
  /** Start of the data actually counted; later than `windowStart` when `sampleCapped`. */
  coveredFrom: string;
  /** True when the window held more rows than `sampleLimit`; only the newest were counted. */
  sampleCapped: boolean;
  sampleLimit: number;
  featureCodes: string[];
  providers: AssistantProviderTelemetryRow[];
  /** Latest 100 calls in the same filter, newest first. */
  recent: AssistantRecentCall[];
}

export interface AssistantProviderTelemetryParams {
  /** 1-365, server default 30. */
  days?: number;
  featureCode?: string;
  providerId?: string;
  model?: string;
}

export async function fetchAssistantProviderTelemetry(
  params: AssistantProviderTelemetryParams = {},
): Promise<AssistantProviderTelemetry> {
  const query = new URLSearchParams();
  if (params.days != null) query.set('days', String(params.days));
  if (params.featureCode) query.set('featureCode', params.featureCode);
  if (params.providerId) query.set('providerId', params.providerId);
  if (params.model) query.set('model', params.model);
  const qs = query.toString();
  return apiClient.get<AssistantProviderTelemetry>(
    `/v1/admin/ai-assistant/stats/providers${qs ? `?${qs}` : ''}`,
  );
}
