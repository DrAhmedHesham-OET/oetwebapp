'use client';

import { useEffect, useState } from 'react';
import { BarChart, Bar, CartesianGrid, ResponsiveContainer, Tooltip, XAxis, YAxis, LineChart, Line } from '@/components/charts/dynamic-recharts';
import { Shield, Target, TrendingUp, BarChart3, Scale, ClipboardCheck } from 'lucide-react';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { Card, CardContent } from '@/components/ui/card';
import { CardSkeleton } from '@/components/ui/skeleton';
import { Select } from '@/components/ui/form-controls';
import {
  ExpertRouteHero,
  ExpertRouteSectionHeader,
  ExpertRouteSummaryCard,
  ExpertRouteWorkspace,
} from '@/components/domain/expert-route-surface';
import { analytics } from '@/lib/analytics';
import { apiClient } from '@/lib/api';
import {
  fetchMySpeakingTutorConsistency,
  type SpeakingTutorConsistency,
} from '@/lib/api/speaking-compliance';

type AsyncStatus = 'loading' | 'error' | 'success';
type ConsistencyStatus = AsyncStatus | 'empty';

interface ScoringDistribution {
  criterion: string;
  mean: number;
  stdDev: number;
  min: number;
  max: number;
  count: number;
}

interface AiHumanAgreement {
  comparisons: number;
  averageDifference: number;
  maxDifference: number;
  agreementRate: number;
}

interface CalibrationPoint {
  date: string;
  averageScore: number;
}

interface ScoringQualityData {
  totalReviewsInWindow: number;
  days: number;
  scoringDistribution: ScoringDistribution[];
  aiHumanAgreement: AiHumanAgreement;
  calibrationTrend: CalibrationPoint[];
  reworkRate: number;
}

async function fetchScoringQuality(days: number): Promise<ScoringQualityData> {
  return apiClient.get<ScoringQualityData>(`/v1/expert/scoring-quality?days=${days}`);
}

export default function ScoringQualityPage() {
  const [data, setData] = useState<ScoringQualityData | null>(null);
  const [status, setStatus] = useState<AsyncStatus>('loading');
  const [days, setDays] = useState('30');
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [retryCount, setRetryCount] = useState(0);

  // Scoring consistency is a separate, self-scoped endpoint that takes no
  // time-window parameter, so it loads independently of the `days` selector.
  const [consistency, setConsistency] = useState<SpeakingTutorConsistency | null>(null);
  const [consistencyStatus, setConsistencyStatus] = useState<ConsistencyStatus>('loading');
  const [consistencyError, setConsistencyError] = useState<string | null>(null);
  const [consistencyRetry, setConsistencyRetry] = useState(0);

  useEffect(() => {
    let cancelled = false;

    async function loadConsistency() {
      try {
        setConsistencyStatus('loading');
        const result = await fetchMySpeakingTutorConsistency();
        if (cancelled) return;
        setConsistency(result);
        const hasSamples = result.calibrationSamples > 0 || result.tutorAssessmentsScored > 0;
        setConsistencyStatus(hasSamples ? 'success' : 'empty');
      } catch {
        if (!cancelled) {
          setConsistencyError('Unable to load your scoring consistency data.');
          setConsistencyStatus('error');
        }
      }
    }
    loadConsistency();
    return () => { cancelled = true; };
  }, [consistencyRetry]);

  useEffect(() => {
    let cancelled = false;
    analytics.track('content_view', { page: 'expert-scoring-quality' });

    async function load() {
      try {
        setStatus('loading');
        const result = await fetchScoringQuality(Number(days));
        if (!cancelled) { setData(result); setStatus('success'); }
      } catch {
        if (!cancelled) { setErrorMsg('Unable to load scoring quality data.'); setStatus('error'); }
      }
    }
    load();
    return () => { cancelled = true; };
  }, [days, retryCount]);

  return (
    <ExpertRouteWorkspace>
      <ExpertRouteHero
        title="Scoring Quality"
        description="Track your calibration accuracy, AI-human agreement, and scoring consistency."
      />

      <div className="mb-4 flex justify-end">
        <Select value={days} onChange={(e) => setDays(e.target.value)} options={[
          { value: '7', label: 'Last 7 days' },
          { value: '30', label: 'Last 30 days' },
          { value: '90', label: 'Last 90 days' },
          { value: '180', label: 'Last 180 days' },
        ]} />
      </div>

      <AsyncStateWrapper status={status} errorMessage={errorMsg ?? undefined} onRetry={() => setRetryCount(c => c + 1)}>
        {data && (
          <>
            {/* Summary cards */}
            <div className="grid grid-cols-2 lg:grid-cols-4 gap-4 mb-6">
              <ExpertRouteSummaryCard label="Reviews Analyzed" value={data.totalReviewsInWindow} icon={<BarChart3 className="w-5 h-5" />} />
              <ExpertRouteSummaryCard label="AI Agreement Rate" value={`${data.aiHumanAgreement.agreementRate}%`} icon={<Target className="w-5 h-5" />} />
              <ExpertRouteSummaryCard label="Avg Score Diff" value={data.aiHumanAgreement.averageDifference.toFixed(2)} icon={<Shield className="w-5 h-5" />} />
              <ExpertRouteSummaryCard label="Rework Rate" value={`${data.reworkRate}%`} icon={<TrendingUp className="w-5 h-5" />} />
            </div>

            {/* Scoring Distribution */}
            {data.scoringDistribution.length > 0 && (
              <>
                <ExpertRouteSectionHeader title="Scoring Distribution by Criterion" />
                <Card className="mb-6">
                  <CardContent className="pt-4">
                    <ResponsiveContainer width="100%" height={280}>
                      <BarChart data={data.scoringDistribution}>
                        <CartesianGrid strokeDasharray="3 3" stroke="var(--color-border)" />
                        <XAxis dataKey="criterion" fontSize={12} />
                        <YAxis domain={[0, 6]} />
                        <Tooltip />
                        <Bar dataKey="mean" fill="var(--color-primary)" name="Mean Score" radius={[4, 4, 0, 0]} />
                      </BarChart>
                    </ResponsiveContainer>
                    <div className="grid grid-cols-2 sm:grid-cols-3 gap-3 mt-4">
                      {data.scoringDistribution.map((sd) => (
                        <div key={sd.criterion} className="text-xs p-2 rounded-lg bg-background-light">
                          <p className="font-medium capitalize">{sd.criterion}</p>
                          <p className="text-muted">μ={sd.mean} σ={sd.stdDev} n={sd.count}</p>
                          <p className="text-muted">Range: {sd.min}–{sd.max}</p>
                        </div>
                      ))}
                    </div>
                  </CardContent>
                </Card>
              </>
            )}

            {/* Calibration Trend */}
            {data.calibrationTrend.length > 0 && (
              <>
                <ExpertRouteSectionHeader title="Calibration Trend Over Time" />
                <Card className="mb-6">
                  <CardContent className="pt-4">
                    <div
                      role="img"
                      aria-label={`Average calibration score over time, ${data.calibrationTrend.length} points, from ${data.calibrationTrend[0].averageScore} on ${new Date(data.calibrationTrend[0].date).toLocaleDateString()} to ${data.calibrationTrend[data.calibrationTrend.length - 1].averageScore} on ${new Date(data.calibrationTrend[data.calibrationTrend.length - 1].date).toLocaleDateString()}.`}
                    >
                    <ResponsiveContainer width="100%" height={220}>
                      <LineChart data={data.calibrationTrend}>
                        <CartesianGrid strokeDasharray="3 3" stroke="var(--color-border)" />
                        <XAxis dataKey="date" tickFormatter={(v: string) => new Date(v).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })} fontSize={11} />
                        <YAxis domain={[0, 6]} />
                        <Tooltip labelFormatter={(v) => new Date(String(v)).toLocaleDateString()} />
                        <Line type="monotone" dataKey="averageScore" stroke="var(--color-primary)" strokeWidth={2} dot={false} />
                      </LineChart>
                    </ResponsiveContainer>
                    </div>
                  </CardContent>
                </Card>
              </>
            )}

            {/* AI-Human Agreement Detail */}
            <ExpertRouteSectionHeader title="AI vs. Human Agreement" />
            <Card>
              <CardContent className="pt-4">
                <div className="grid grid-cols-3 gap-4 text-center">
                  <div>
                    <p className="text-xs text-muted">Comparisons</p>
                    <p className="text-xl font-bold text-primary">{data.aiHumanAgreement.comparisons}</p>
                  </div>
                  <div>
                    <p className="text-xs text-muted">Avg Difference</p>
                    <p className="text-xl font-bold text-primary">{data.aiHumanAgreement.averageDifference.toFixed(2)}</p>
                  </div>
                  <div>
                    <p className="text-xs text-muted">Max Difference</p>
                    <p className="text-xl font-bold text-primary">{data.aiHumanAgreement.maxDifference.toFixed(2)}</p>
                  </div>
                </div>
                <p className="text-xs text-muted mt-3 text-center">
                  Agreement is measured as the percentage of reviews where the tutor-AI score difference ≤ 1.0 point.
                </p>
              </CardContent>
            </Card>
          </>
        )}
      </AsyncStateWrapper>

      {/* Scoring consistency (self-scoped tutor-consistency endpoint) */}
      <div className="mt-6">
        <ExpertRouteSectionHeader
          title="Scoring Consistency"
          description="How closely your marking tracks the gold-standard calibration set and the AI marker. All-time figures for your account, not affected by the window above."
        />
        <div className="mt-4">
          <AsyncStateWrapper
            status={consistencyStatus}
            errorMessage={consistencyError ?? undefined}
            onRetry={() => setConsistencyRetry((c) => c + 1)}
            loadingContent={<CardSkeleton />}
            emptyContent={
              <Card>
                <CardContent className="py-10 text-center">
                  <p className="text-sm font-medium text-navy">No scored sessions yet</p>
                  <p className="text-xs text-muted mt-1">
                    Your consistency report appears once you have completed a calibration set or finalised a scored assessment.
                  </p>
                </CardContent>
              </Card>
            }
          >
            {consistency && (
              <>
                <div className="grid grid-cols-2 lg:grid-cols-4 gap-4">
                  {consistency.calibrationSamples > 0 && (
                    <ExpertRouteSummaryCard
                      label="Avg Error vs Gold"
                      value={consistency.meanAbsoluteErrorVsGold.toFixed(2)}
                      hint="per criterion"
                      icon={<Scale className="w-5 h-5" />}
                    />
                  )}
                  {consistency.tutorAssessmentsScored > 0 && (
                    <ExpertRouteSummaryCard
                      label="Avg Error vs AI"
                      value={consistency.meanAbsoluteErrorVsAi.toFixed(2)}
                      hint="per criterion"
                      icon={<Target className="w-5 h-5" />}
                    />
                  )}
                  <ExpertRouteSummaryCard
                    label="Calibration Samples"
                    value={consistency.calibrationSamples}
                    icon={<ClipboardCheck className="w-5 h-5" />}
                  />
                  <ExpertRouteSummaryCard
                    label="Assessments Scored"
                    value={consistency.tutorAssessmentsScored}
                    icon={<BarChart3 className="w-5 h-5" />}
                  />
                </div>
                <p className="text-xs text-muted mt-3">
                  Errors are mean absolute differences averaged across the nine Speaking criteria. Lower means your scoring sits closer to the reference.
                </p>
              </>
            )}
          </AsyncStateWrapper>
        </div>
      </div>
    </ExpertRouteWorkspace>
  );
}
