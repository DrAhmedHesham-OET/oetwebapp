import { apiRequest, type ApiRecord } from './client';
import type { ReadinessHistoryPoint } from '../mock-data';
import {
  browserTimeZone,
  type DailyLearningStreak,
  type PerformanceStatus,
  type PerformanceSubtest,
  type WeeklyRecommendation,
} from './performance';

/**
 * Readiness is an EVIDENCE STATUS, not a forecast. Each sub-test reads Target met / Below target / Insufficient evidence from
 * the learner's own Goals target and only valid scored results. The 0-100 gauge, the fixed 70% targets and the target-date
 * probability were retired because none of them was validated; an unscored or low-confidence sub-test is never shown as a
 * percentage. Everything here is computed live on the server, so a newly graded assessment appears on the next read.
 */
export interface ReadinessSubtestView {
  code: PerformanceSubtest;
  name: string;
  status: PerformanceStatus;
  statusLabel: string;
  /** The learner's own Goals target (0-500); null when none is saved. */
  target: number | null;
  latestScore: number | null;
  latestDisplay: string | null;
  latestAt: string | null;
  bestScore: number | null;
  completed: number;
  scored: number;
  pending: number;
  provisional: boolean;
  practiceHref: string;
}

export interface ReadinessActionView {
  id: string;
  title: string;
  description: string;
  actionLabel: string;
  actionHref: string;
  severity: 'high' | 'medium' | 'low';
}

export interface ReadinessEvidence {
  version: number;
  mode: string;
  targetDate: string | null;
  targetDateConfirmed: boolean;
  weeksRemaining: number | null;
  daysToExam: number | null;
  overallStatus: PerformanceStatus;
  overallStatusLabel: string;
  headline: string;
  weakestSubtest: string | null;
  subTests: ReadinessSubtestView[];
  weeklyRecommendation: WeeklyRecommendation;
  actions: ReadinessActionView[];
  streak: DailyLearningStreak;
  computedAt: string;
}

export async function fetchReadiness(): Promise<ReadinessEvidence> {
  const tz = browserTimeZone();
  return apiRequest<ReadinessEvidence>(`/v1/readiness${tz ? `?tz=${encodeURIComponent(tz)}` : ''}`);
}

export interface AdminReadinessLearnerRow {
  userId: string;
  displayName: string;
  targetExamDate: string | null;
  overallReadiness: number;
  overallRisk: string;
  weakestSubtest: string | null;
  targetDateProbability: number | null;
  computedAt: string;
  expiresAt: string;
}

export interface AdminReadinessLearnerList {
  page: number;
  pageSize: number;
  total: number;
  items: AdminReadinessLearnerRow[];
}

export interface AdminReadinessMetrics {
  learnersWithSnapshot: number;
  highRisk: number;
  moderateRisk: number;
  lowRisk: number;
  unknownRisk: number;
  interventionCandidates: number;
  staleSnapshots: number;
  avgWriting: number;
  avgSpeaking: number;
  avgReading: number;
  avgListening: number;
  avgVocabulary: number;
  avgOverall: number;
  generatedAt: string;
}

export async function fetchAdminReadinessLearners(params: { risk?: string; page?: number; pageSize?: number } = {}): Promise<AdminReadinessLearnerList> {
  const qs = new URLSearchParams();
  if (params.risk) qs.set('risk', params.risk);
  if (params.page) qs.set('page', String(params.page));
  if (params.pageSize) qs.set('pageSize', String(params.pageSize));
  const url = `/v1/admin/readiness/learners${qs.toString() ? `?${qs}` : ''}`;
  return apiRequest<AdminReadinessLearnerList>(url);
}

export async function fetchAdminReadinessLearner(userId: string): Promise<{ userId: string; displayName: string | null; targetExamDate: string | null; snapshot: ApiRecord; history: ReadinessHistoryPoint[]; reasoningTrace: string }> {
  const result = await apiRequest<ApiRecord>(`/v1/admin/readiness/learners/${encodeURIComponent(userId)}`);
  return {
    userId: result.userId,
    displayName: typeof result.displayName === 'string' ? result.displayName : null,
    targetExamDate: typeof result.targetExamDate === 'string' ? result.targetExamDate : null,
    snapshot: result.snapshot as ApiRecord,
    history: Array.isArray(result.history) ? result.history.map((row: ApiRecord) => ({
      weekStartDate: row.weekStartDate,
      overall: Number(row.overall ?? 0),
      writing: Number(row.writing ?? 0),
      speaking: Number(row.speaking ?? 0),
      reading: Number(row.reading ?? 0),
      listening: Number(row.listening ?? 0),
      vocabulary: Number(row.vocabulary ?? 0),
      risk: row.risk ?? 'Unknown',
      targetDateProbability: typeof row.targetDateProbability === 'number' ? row.targetDateProbability : null,
    })) : [],
    reasoningTrace: typeof result.reasoningTrace === 'string' ? result.reasoningTrace : '',
  };
}

export async function recomputeAdminReadiness(userId: string): Promise<void> {
  await apiRequest(`/v1/admin/readiness/learners/${encodeURIComponent(userId)}/recompute`, { method: 'POST' });
}

export async function fetchAdminReadinessMetrics(): Promise<AdminReadinessMetrics> {
  return apiRequest<AdminReadinessMetrics>('/v1/admin/readiness/metrics');
}
