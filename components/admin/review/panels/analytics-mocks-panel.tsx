'use client';

import { useEffect, useState } from 'react';
import {
  AlertTriangle,
  CheckCircle2,
  Clock,
  DollarSign,
  Gauge,
  Target,
  Users,
} from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { TabPanel, Tabs, type Tab } from '@/components/ui/tabs';
import { AdminOperationsLayout, KpiStrip, BentoGrid, BentoCell } from '@/components/admin/layout/admin-operations-layout';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import {
  fetchAdminMocksAnalytics,
  type AdminMocksAnalyticsAttemptsCompletion,
  type AdminMocksAnalyticsAverageReadiness,
  type AdminMocksAnalyticsLowQualityRow,
  type AdminMocksAnalyticsMarkingDelay,
  type AdminMocksAnalyticsPassPrediction,
  type AdminMocksAnalyticsReadingSection,
  type AdminMocksAnalyticsResponse,
  type AdminMocksAnalyticsRevenueRow,
  type AdminMocksAnalyticsTutorWorkloadRow,
} from '@/lib/api';

type PageStatus = 'loading' | 'success' | 'empty' | 'error';

const MOCK_TABS: Tab[] = [
  { id: 'bundles', label: 'Bundles' },
  { id: 'tutors', label: 'Tutors' },
  { id: 'readiness', label: 'Readiness' },
];

function formatRevenue(amount: number, currency: string) {
  try {
    return new Intl.NumberFormat(undefined, {
      style: 'currency',
      currency: currency || 'USD',
      maximumFractionDigits: 0,
    }).format(amount);
  } catch {
    return `${currency} ${amount.toFixed(0)}`;
  }
}

function sumRevenue(rows: AdminMocksAnalyticsRevenueRow[]): { total: number; currency: string } {
  if (rows.length === 0) return { total: 0, currency: 'USD' };
  const currency = rows[0].currency || 'USD';
  let total = 0;
  for (const row of rows) {
    if ((row.currency || 'USD') === currency) {
      total += row.totalRevenue;
    }
  }
  return { total, currency };
}

function sumWorkload(rows: AdminMocksAnalyticsTutorWorkloadRow[]): { pending: number; completed: number } {
  let pending = 0;
  let completed = 0;
  for (const row of rows) {
    pending += row.pendingBookings;
    completed += row.completedThisWeek;
  }
  return { pending, completed };
}

function RevenuePanel({ rows }: { rows: AdminMocksAnalyticsRevenueRow[] }) {
  if (rows.length === 0) {
    return (
      <p className="text-sm text-admin-fg-muted">
        No mock package revenue yet.
      </p>
    );
  }

  return (
    <div className="overflow-x-auto">
      <table className="min-w-full divide-y divide-admin-border text-sm">
        <thead>
          <tr className="text-left text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">
            <th scope="col" className="py-3 pr-4">Package</th>
            <th scope="col" className="px-4 py-3">Code</th>
            <th scope="col" className="px-4 py-3 text-right">Total revenue</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-admin-border/70">
          {rows.map((row) => (
            <tr key={row.packageCode}>
              <td className="py-3 pr-4">
                <p className="font-semibold text-admin-fg-strong">{row.packageName}</p>
              </td>
              <td className="px-4 py-3">
                <code className="rounded bg-admin-bg-subtle px-1.5 py-0.5 text-xs text-admin-fg-muted">
                  {row.packageCode}
                </code>
              </td>
              <td className="px-4 py-3 text-right font-semibold tabular-nums text-admin-fg-strong">
                {formatRevenue(row.totalRevenue, row.currency)}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function WorkloadPanel({ rows }: { rows: AdminMocksAnalyticsTutorWorkloadRow[] }) {
  if (rows.length === 0) {
    return (
      <p className="text-sm text-admin-fg-muted">
        No tutor activity in this window.
      </p>
    );
  }

  return (
    <div className="overflow-x-auto">
      <table className="min-w-full divide-y divide-admin-border text-sm">
        <thead>
          <tr className="text-left text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">
            <th scope="col" className="py-3 pr-4">Tutor</th>
            <th scope="col" className="px-4 py-3 text-right">Pending</th>
            <th scope="col" className="px-4 py-3 text-right">Completed (7d)</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-admin-border/70">
          {rows.map((row) => (
            <tr key={row.tutorId}>
              <td className="py-3 pr-4">
                <p className="font-semibold text-admin-fg-strong">{row.tutorName}</p>
                <p className="text-xs text-admin-fg-muted">{row.tutorId}</p>
              </td>
              <td className="px-4 py-3 text-right">
                <Badge
                  variant={row.pendingBookings > 5 ? 'warning' : 'outline'}
                  className="text-3xs tabular-nums"
                >
                  {row.pendingBookings}
                </Badge>
              </td>
              <td className="px-4 py-3 text-right font-semibold tabular-nums text-admin-fg-strong">
                {row.completedThisWeek}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function LowQualityPanel({ rows }: { rows: AdminMocksAnalyticsLowQualityRow[] }) {
  if (rows.length === 0) {
    return (
      <p className="text-sm text-admin-fg-muted">
        No bundles flagged.
      </p>
    );
  }

  return (
    <ul className="space-y-2">
      {rows.map((row) => (
        <li
          key={row.bundleId}
          className="flex flex-col gap-2 rounded-2xl border border-admin-border bg-admin-bg-subtle/40 p-3 sm:flex-row sm:items-center sm:justify-between"
        >
          <div className="min-w-0">
            <p className="truncate font-semibold text-admin-fg-strong">{row.bundleTitle}</p>
            <p className="text-xs text-admin-fg-muted">{row.itemCount} item{row.itemCount === 1 ? '' : 's'} flagged</p>
          </div>
          <div className="flex flex-wrap gap-1.5">
            {row.flags.length === 0 ? (
              <Badge variant="muted" className="text-3xs">no flags</Badge>
            ) : (
              row.flags.map((flag) => (
                <Badge key={`${row.bundleId}-${flag}`} variant="warning" className="text-3xs">
                  {flag}
                </Badge>
              ))
            )}
          </div>
        </li>
      ))}
    </ul>
  );
}

function formatPercent(value: number | null): string {
  if (value === null || Number.isNaN(value)) return 'No data';
  return `${Math.round(value * 100)}%`;
}

function formatHours(value: number): string {
  if (!Number.isFinite(value)) return 'No data';
  if (value >= 100) return `${Math.round(value)}h`;
  return `${value.toFixed(1)}h`;
}

function AttemptsCompletionPanel({ data }: { data: AdminMocksAnalyticsAttemptsCompletion }) {
  if (data.started === 0) {
    return (
      <p className="text-sm text-admin-fg-muted">
        No mock sub-test attempts in this window.
      </p>
    );
  }

  return (
    <div className="grid gap-3 sm:grid-cols-3">
      <div className="rounded-2xl border border-admin-border bg-admin-bg-subtle/40 p-3">
        <p className="text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">Started</p>
        <p className="mt-1 text-lg font-semibold tabular-nums text-admin-fg-strong">{data.started}</p>
      </div>
      <div className="rounded-2xl border border-admin-border bg-admin-bg-subtle/40 p-3">
        <p className="text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">Completed</p>
        <p className="mt-1 text-lg font-semibold tabular-nums text-admin-fg-strong">{data.completed}</p>
      </div>
      <div className="rounded-2xl border border-admin-border bg-admin-bg-subtle/40 p-3">
        <p className="text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">Completion rate</p>
        <p className="mt-1 text-lg font-semibold tabular-nums text-admin-fg-strong">
          {formatPercent(data.completionRate)}
        </p>
      </div>
    </div>
  );
}

function AverageReadinessPanel({ data }: { data: AdminMocksAnalyticsAverageReadiness }) {
  if (data.sampleSize === 0) {
    return (
      <p className="text-sm text-admin-fg-muted">
        No mock reports in this window.
      </p>
    );
  }

  const total = data.sampleSize;
  const bars: Array<{ key: string; label: string; count: number; barClass: string }> = [
    { key: 'red', label: 'Red (<320)', count: data.distribution.red, barClass: 'bg-admin-danger' },
    { key: 'amber', label: 'Amber (320–349)', count: data.distribution.amber, barClass: 'bg-admin-warning' },
    { key: 'green', label: 'Green (350–399)', count: data.distribution.green, barClass: 'bg-admin-success' },
    { key: 'darkGreen', label: 'Dark green (≥400)', count: data.distribution.darkGreen, barClass: 'bg-[var(--admin-success-active)]' },
  ];

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-baseline gap-2">
        <span className="text-2xl font-semibold tabular-nums text-admin-fg-strong">
          {data.averageScore !== null ? data.averageScore.toFixed(1) : 'No data'}
        </span>
        <span className="text-xs text-admin-fg-muted">average overall ({data.sampleSize} report{data.sampleSize === 1 ? '' : 's'})</span>
      </div>
      <ul className="space-y-1.5">
        {bars.map((bar) => {
          const pct = total > 0 ? (bar.count / total) * 100 : 0;
          return (
            <li key={bar.key} className="space-y-1">
              <div className="flex items-center justify-between text-xs text-admin-fg-muted">
                <span>{bar.label}</span>
                <span className="tabular-nums">{bar.count} · {pct.toFixed(0)}%</span>
              </div>
              <div className="h-1.5 w-full overflow-hidden rounded-full bg-admin-bg-subtle">
                <div
                  className={`h-full ${bar.barClass}`}
                  style={{ width: `${Math.max(2, pct)}%` }}
                  aria-hidden
                />
              </div>
            </li>
          );
        })}
      </ul>
    </div>
  );
}

function PassPredictionPanel({ data }: { data: AdminMocksAnalyticsPassPrediction }) {
  if (data.sampleSize === 0) {
    return (
      <p className="text-sm text-admin-fg-muted">
        No scored mock reports in this window.
      </p>
    );
  }

  if (data.byProfession.length === 0) {
    return (
      <p className="text-sm text-admin-fg-muted">
        Profession breakdown unavailable. Global predicted pass rate: {formatPercent(data.predictedPassRate)}.
      </p>
    );
  }

  return (
    <div className="overflow-x-auto">
      <table className="min-w-full divide-y divide-admin-border text-sm">
        <thead>
          <tr className="text-left text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">
            <th scope="col" className="py-3 pr-4">Profession</th>
            <th scope="col" className="px-4 py-3 text-right">Sample size</th>
            <th scope="col" className="px-4 py-3 text-right">Predicted pass rate</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-admin-border/70">
          {data.byProfession.map((row) => (
            <tr key={row.profession}>
              <td className="py-3 pr-4 capitalize">
                <p className="font-semibold text-admin-fg-strong">{row.profession}</p>
              </td>
              <td className="px-4 py-3 text-right tabular-nums text-admin-fg-strong">{row.sampleSize}</td>
              <td className="px-4 py-3 text-right">
                <Badge
                  variant={row.predictedPassRate < 0.5 ? 'warning' : 'outline'}
                  className="text-3xs tabular-nums"
                >
                  {formatPercent(row.predictedPassRate)}
                </Badge>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function MarkingDelayPanel({ data }: { data: AdminMocksAnalyticsMarkingDelay }) {
  if (data.perSubtest.length === 0) {
    return (
      <p className="text-sm text-admin-fg-muted">
        No tutor-reviewed mocks closed in this window.
      </p>
    );
  }

  return (
    <div className="overflow-x-auto">
      <table className="min-w-full divide-y divide-admin-border text-sm">
        <thead>
          <tr className="text-left text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">
            <th scope="col" className="py-3 pr-4">Sub-test</th>
            <th scope="col" className="px-4 py-3 text-right">Sample size</th>
            <th scope="col" className="px-4 py-3 text-right">Avg delay</th>
            <th scope="col" className="px-4 py-3 text-right">P95 delay</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-admin-border/70">
          {data.perSubtest.map((row) => (
            <tr key={row.subtest}>
              <td className="py-3 pr-4 capitalize">
                <p className="font-semibold text-admin-fg-strong">{row.subtest}</p>
              </td>
              <td className="px-4 py-3 text-right tabular-nums text-admin-fg-strong">{row.sampleSize}</td>
              <td className="px-4 py-3 text-right tabular-nums text-admin-fg-strong">{formatHours(row.avgDelayHours)}</td>
              <td className="px-4 py-3 text-right">
                <Badge
                  variant={row.p95DelayHours > 48 ? 'warning' : 'outline'}
                  className="text-3xs tabular-nums"
                >
                  {formatHours(row.p95DelayHours)}
                </Badge>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/**
 * Phase 2 closure — Reading subtest cross-reference panel. Reads from
 * `/v1/admin/analytics/mocks` root payload. Lets operators see how
 * Reading is performing inside the mock-session funnel without
 * leaving the mocks dashboard.
 */
function ReadingSectionPanel({ data }: { data: AdminMocksAnalyticsReadingSection }) {
  if (data.started === 0) {
    return (
      <p className="text-sm text-admin-fg-muted">
        No Reading attempts inside mocks yet.
      </p>
    );
  }

  return (
    <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
      <div className="rounded-2xl border border-admin-border bg-admin-bg-subtle/40 p-3">
        <p className="text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">Started</p>
        <p className="mt-1 text-lg font-semibold tabular-nums text-admin-fg-strong">{data.started}</p>
      </div>
      <div className="rounded-2xl border border-admin-border bg-admin-bg-subtle/40 p-3">
        <p className="text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">Submitted</p>
        <p className="mt-1 text-lg font-semibold tabular-nums text-admin-fg-strong">{data.submitted}</p>
        {data.completionRatePercent != null ? (
          <p className="mt-1 text-xs text-admin-fg-muted tabular-nums">
            {data.completionRatePercent.toFixed(1)}% completion
          </p>
        ) : null}
      </div>
      <div className="rounded-2xl border border-admin-border bg-admin-bg-subtle/40 p-3">
        <p className="text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">Avg scaled</p>
        <p className="mt-1 text-lg font-semibold tabular-nums text-admin-fg-strong">
          {data.averageScaledScore != null ? data.averageScaledScore.toFixed(0) : 'No data'}
        </p>
        {data.averageRawScore != null ? (
          <p className="mt-1 text-xs text-admin-fg-muted tabular-nums">
            raw {data.averageRawScore.toFixed(1)} / 42
          </p>
        ) : null}
      </div>
      <div className="rounded-2xl border border-admin-border bg-admin-bg-subtle/40 p-3">
        <p className="text-xs font-bold uppercase tracking-[0.14em] text-admin-fg-muted">Avg time</p>
        <p className="mt-1 text-lg font-semibold tabular-nums text-admin-fg-strong">
          {data.averageCompletionSeconds != null
            ? `${Math.round(data.averageCompletionSeconds / 60)}m`
            : 'No data'}
        </p>
      </div>
    </div>
  );
}

export default function AdminMocksAnalyticsPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [status, setStatus] = useState<PageStatus>('loading');
  const [analytics, setAnalytics] = useState<AdminMocksAnalyticsResponse | null>(null);
  const [tab, setTab] = useState('bundles');

  useEffect(() => {
    if (!isAuthenticated || role !== 'admin') {
      return;
    }

    let cancelled = false;

    async function load() {
      setStatus('loading');
      try {
        const result = await fetchAdminMocksAnalytics();
        if (cancelled) return;

        setAnalytics(result);
        const hasData =
          result.revenueByPackage.length > 0 ||
          result.tutorWorkload.length > 0 ||
          result.lowQualityFlags.length > 0 ||
          result.attemptsCompletion.started > 0 ||
          result.averageReadiness.sampleSize > 0 ||
          result.passPrediction.sampleSize > 0 ||
          result.markingDelay.perSubtest.length > 0 ||
          result.readingSection.started > 0;
        setStatus(hasData ? 'success' : 'empty');
      } catch (error) {
        console.error(error);
        if (!cancelled) {
          setStatus('error');
        }
      }
    }

    load();
    return () => {
      cancelled = true;
    };
  }, [isAuthenticated, role]);

  if (!isAuthenticated || role !== 'admin') return null;

  const revenueSummary = analytics ? sumRevenue(analytics.revenueByPackage) : { total: 0, currency: 'USD' };
  const workloadSummary = analytics ? sumWorkload(analytics.tutorWorkload) : { pending: 0, completed: 0 };
  const lowQualityCount = analytics?.lowQualityFlags.length ?? 0;

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'Analytics', href: '/admin' },
    { label: 'Mocks' },
  ];

  return (
    <AdminOperationsLayout
      title="Mocks Analytics"
      description="Mock revenue, tutors, quality, readiness and marking turnaround."
      eyebrow="Analytics"
      breadcrumbs={breadcrumbs}
      kpis={
        status === 'success' && analytics ? (
          <KpiStrip>
            <KpiTile
              label="Total mock revenue"
              value={formatRevenue(revenueSummary.total, revenueSummary.currency)}
              icon={<DollarSign className="h-4 w-4" />}
              tone={revenueSummary.total > 0 ? 'success' : 'default'}
            />
            <KpiTile
              label="Tutor workload"
              value={workloadSummary.pending}
              icon={<Users className="h-4 w-4" />}
              tone={workloadSummary.pending > 20 ? 'warning' : 'default'}
            />
            <KpiTile
              label="Flagged bundles"
              value={lowQualityCount}
              icon={<AlertTriangle className="h-4 w-4" />}
              tone={lowQualityCount > 0 ? 'warning' : 'success'}
            />
            <KpiTile
              label="Completion rate (30d)"
              value={formatPercent(analytics.attemptsCompletion.completionRate)}
              icon={<CheckCircle2 className="h-4 w-4" />}
              tone={analytics.attemptsCompletion.completionRate < 0.6 ? 'warning' : 'success'}
            />
          </KpiStrip>
        ) : null
      }
      primaryGrid={
        <div className="space-y-6">
          {status === 'loading' ? (
            <>
              <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
                {Array.from({ length: 3 }).map((_, index) => (
                  <Skeleton key={index} className="h-24 rounded-admin" />
                ))}
              </div>
              <div className="grid gap-6 xl:grid-cols-2">
                <Skeleton className="h-64 rounded-admin" />
                <Skeleton className="h-64 rounded-admin" />
              </div>
              <Skeleton className="h-48 rounded-admin" />
            </>
          ) : null}

          {status === 'error' ? (
            <Card>
              <CardHeader>
                <CardTitle>Mocks analytics unavailable</CardTitle>
              </CardHeader>
              <CardContent>
                <p className="text-sm text-admin-fg-muted">Could not load analytics. Try again later.</p>
              </CardContent>
            </Card>
          ) : null}

          {status === 'empty' && analytics ? (
            <Card>
              <CardHeader>
                <CardTitle>No mocks analytics yet</CardTitle>
              </CardHeader>
            </Card>
          ) : null}

          {status === 'success' && analytics ? (
            <>
              <Tabs tabs={MOCK_TABS} activeTab={tab} onChange={setTab} ariaLabel="Mocks analytics sections" />

              <TabPanel id="bundles" activeTab={tab} className="space-y-6">
                <Card>
                  <CardHeader>
                    <div className="flex items-center gap-1">
                      <CardTitle>Revenue by package</CardTitle>
                      <InfoTip label="About revenue by package">
                        Totals come from add-on purchases tied to mock entitlement codes.
                      </InfoTip>
                    </div>
                  </CardHeader>
                  <CardContent>
                    <RevenuePanel rows={analytics.revenueByPackage} />
                  </CardContent>
                </Card>

                <Card>
                  <CardHeader>
                    <div className="flex items-center gap-1">
                      <CardTitle>Flagged bundles</CardTitle>
                      <InfoTip label="About flagged bundles">
                        Item analysis flags a bundle when discrimination or distractor signals fall outside policy.
                      </InfoTip>
                    </div>
                  </CardHeader>
                  <CardContent>
                    <LowQualityPanel rows={analytics.lowQualityFlags} />
                  </CardContent>
                </Card>
              </TabPanel>

              <TabPanel id="tutors" activeTab={tab}>
                <BentoGrid>
                  <BentoCell span={{ default: 12, xl: 6 }}>
                    <Card>
                      <CardHeader>
                        <div className="flex items-center gap-1">
                          <CardTitle>Tutor workload</CardTitle>
                          <InfoTip label="About tutor workload">
                            Pending Speaking bookings and sessions completed in the last seven days.
                          </InfoTip>
                        </div>
                      </CardHeader>
                      <CardContent>
                        <WorkloadPanel rows={analytics.tutorWorkload} />
                      </CardContent>
                    </Card>
                  </BentoCell>
                  <BentoCell span={{ default: 12, xl: 6 }}>
                    <Card>
                      <CardHeader>
                        <div className="flex items-center gap-1">
                          <CardTitle>Marking delay</CardTitle>
                          <InfoTip label="About marking delay">
                            Hours from review reservation to marker consumption, per sub-test.
                          </InfoTip>
                        </div>
                      </CardHeader>
                      <CardContent>
                        <MarkingDelayPanel data={analytics.markingDelay} />
                      </CardContent>
                    </Card>
                  </BentoCell>
                </BentoGrid>
              </TabPanel>

              <TabPanel id="readiness" activeTab={tab} className="space-y-6">
                <KpiStrip>
                  <KpiTile
                    label="Avg readiness (30d)"
                    value={
                      analytics.averageReadiness.averageScore !== null
                        ? analytics.averageReadiness.averageScore.toFixed(0)
                        : 'No data'
                    }
                    icon={<Gauge className="h-4 w-4" />}
                    tone={
                      analytics.averageReadiness.averageScore !== null && analytics.averageReadiness.averageScore < 350
                        ? 'warning'
                        : 'default'
                    }
                  />
                  <KpiTile
                    label="Predicted pass rate (30d)"
                    value={formatPercent(analytics.passPrediction.predictedPassRate)}
                    icon={<Target className="h-4 w-4" />}
                    tone={
                      analytics.passPrediction.predictedPassRate !== null
                      && analytics.passPrediction.predictedPassRate < 0.5
                        ? 'warning'
                        : 'success'
                    }
                  />
                  <KpiTile
                    label="Marking turnaround (avg)"
                    value={
                      analytics.markingDelay.perSubtest.length > 0
                        ? formatHours(
                            analytics.markingDelay.perSubtest.reduce(
                              (acc, row) => acc + row.avgDelayHours * row.sampleSize,
                              0,
                            ) /
                              Math.max(
                                1,
                                analytics.markingDelay.perSubtest.reduce((acc, row) => acc + row.sampleSize, 0),
                              ),
                          )
                        : 'No data'
                    }
                    icon={<Clock className="h-4 w-4" />}
                    tone={
                      analytics.markingDelay.perSubtest.some((row) => row.p95DelayHours > 48)
                        ? 'warning'
                        : 'default'
                    }
                  />
                </KpiStrip>

                <BentoGrid>
                  <BentoCell span={{ default: 12, xl: 6 }}>
                    <Card>
                      <CardHeader>
                        <CardTitle>Attempts completion (30d)</CardTitle>
                      </CardHeader>
                      <CardContent>
                        <AttemptsCompletionPanel data={analytics.attemptsCompletion} />
                      </CardContent>
                    </Card>
                  </BentoCell>
                  <BentoCell span={{ default: 12, xl: 6 }}>
                    <Card>
                      <CardHeader>
                        <CardTitle>Average readiness (30d)</CardTitle>
                      </CardHeader>
                      <CardContent>
                        <AverageReadinessPanel data={analytics.averageReadiness} />
                      </CardContent>
                    </Card>
                  </BentoCell>
                  <BentoCell span={{ default: 12, xl: 6 }}>
                    <Card>
                      <CardHeader>
                        <div className="flex items-center gap-1">
                          <CardTitle>Pass prediction</CardTitle>
                          <InfoTip label="About pass prediction">
                            Reports with overall ≥ 350 (OET Grade-B anchor) are counted as a predicted pass.
                          </InfoTip>
                        </div>
                      </CardHeader>
                      <CardContent>
                        <PassPredictionPanel data={analytics.passPrediction} />
                      </CardContent>
                    </Card>
                  </BentoCell>
                  <BentoCell span={{ default: 12, xl: 6 }}>
                    <Card>
                      <CardHeader>
                        <CardTitle>Reading inside mocks</CardTitle>
                      </CardHeader>
                      <CardContent>
                        <ReadingSectionPanel data={analytics.readingSection} />
                      </CardContent>
                    </Card>
                  </BentoCell>
                </BentoGrid>
              </TabPanel>
            </>
          ) : null}
        </div>
      }
    />
  );
}
