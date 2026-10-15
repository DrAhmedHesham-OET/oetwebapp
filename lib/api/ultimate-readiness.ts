import { apiClient } from '@/lib/api';

/**
 * On-demand Ultimate OET Course readiness report (owner order 2026-10-16). The server reads production content and plan
 * configuration per profession and reports PASS / WARN / FAIL. Read-only: no write, no AI call, never CI.
 */
export type UltimateReadinessStatus = 'PASS' | 'WARN' | 'FAIL';

export interface UltimateReadinessItem {
  id: string;
  label: string;
  status: UltimateReadinessStatus;
  detail: string;
}

export interface UltimateReadinessProfession {
  planCode: string;
  profession: string;
  label: string;
  overall: UltimateReadinessStatus;
  checks: UltimateReadinessItem[];
}

export interface UltimateReadinessReport {
  generatedAt: string;
  overall: UltimateReadinessStatus;
  professions: UltimateReadinessProfession[];
}

export function fetchUltimateReadiness(): Promise<UltimateReadinessReport> {
  return apiClient.get<UltimateReadinessReport>('/v1/admin/ultimate-readiness');
}
