/**
 * Admin client for embedding spend (owner order, 23 Oct 2026).
 * Backend: backend/src/OetLearner.Api/Endpoints/EmbeddingUsageAdminEndpoints.cs
 */
import { apiRequest } from './client';

export interface EmbeddingUsageTotals {
  calls: number;
  failedCalls?: number;
  tokens: number;
  estimatedCostUsd: number;
}

export interface EmbeddingStoreHealth {
  total: number;
  semantic: number;
  pending: number;
}

export interface EmbeddingUsageReport {
  windowDays: number;
  sinceUtc: string;
  totals: EmbeddingUsageTotals;
  bySource: Array<EmbeddingUsageTotals & { source: string }>;
  byProvider: Array<EmbeddingUsageTotals & { providerId: string }>;
  failureReasons?: Array<{ source: string; errorCode: string; calls: number }>;
  perDay: Array<EmbeddingUsageTotals & { day: string }>;
  voyageAllTime: {
    calls: number;
    tokens: number;
    internalEstimateUsd: number;
    publishedFreeAllowanceTokens: number;
    freeAllowanceRemainingTokens: number;
    estimatedBillableUsdAfterFreeAllowance: number;
    note: string;
  };
  pending: {
    companionKnowledge: { chunks: number; semantic: number; unverified: number; withoutVector: number };
    codebase: EmbeddingStoreHealth;
    writingScenarios: EmbeddingStoreHealth;
    recordings: EmbeddingStoreHealth;
    model: string | null;
  };
  backoff: Array<{ job: string; failures: number; retryAt: string }>;
  settings: {
    backgroundEmbeddingEnabled: boolean;
    backgroundEmbeddingIntervalMinutes: number;
    codebaseIndexIntervalHours: number;
  };
}

export const getEmbeddingUsage = (days = 7): Promise<EmbeddingUsageReport> =>
  apiRequest<EmbeddingUsageReport>(`/v1/admin/ai/embeddings/usage?days=${days}`);
