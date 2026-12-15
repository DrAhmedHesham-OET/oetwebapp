'use client';

import { useCallback, useEffect, useState } from 'react';
import { BarChart3, Clock, AlertTriangle, DollarSign, Gauge, Users, Wrench, ShieldCheck } from 'lucide-react';
import { AdminOperationsLayout, KpiStrip, BentoGrid, BentoCell } from '@/components/admin/layout/admin-operations-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { DataTable, type ColumnDef } from '@/components/admin/ui/data-table';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { TableSkeleton } from '@/components/admin/ui/skeleton';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { TabPanel, Tabs, type Tab } from '@/components/ui/tabs';
import { ProviderComparisonPanel } from '@/components/domain/admin/ai-assistant/provider-comparison-panel';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { apiClient } from '@/lib/api';
import {
  fetchAssistantProviderTelemetry,
  type AssistantProviderTelemetry,
  type AssistantProviderTelemetryRow,
  type AssistantRecentCall,
} from '@/lib/ai-assistant/telemetry-api';

interface DailyMessageCount {
  date: string;
  count: number;
}

interface ToolUsageStat {
  tool: string;
  callCount: number;
  avgDurationMs: number;
  errorCount: number;
}

interface AnalyticsData {
  messagesPerDay: DailyMessageCount[];
  avgResponseTimeMs: number;
  toolUsage: ToolUsageStat[];
  errorRate: number;
  totalErrors: number;
  totalRequests: number;
  tokenCostEstimate: number;
  threadsPerUser: number;
  messagesPerThread: number;
  activeUsers7d: number;
  totalUsers: number;
}

type PageStatus = 'loading' | 'success' | 'error';

const USAGE_TABS: Tab[] = [
  { id: 'usage-activity', label: 'Activity' },
  { id: 'usage-providers', label: 'Providers' },
  { id: 'usage-compare', label: 'Compare' },
];

function BarChart({ data, maxValue }: { data: DailyMessageCount[]; maxValue: number }) {
  return (
    <div className="flex items-end gap-1" style={{ height: '160px' }} role="group" aria-label="Messages per day">
      {data.map((d) => {
        const height = maxValue > 0 ? (d.count / maxValue) * 100 : 0;
        const day = new Date(d.date).toLocaleDateString(undefined, { month: 'short', day: 'numeric' });
        return (
          <div
            key={d.date}
            tabIndex={0}
            aria-label={`${d.count} messages on ${day}`}
            className="group relative flex h-full flex-1 flex-col items-center justify-end rounded-t focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]"
          >
            <div
              aria-hidden="true"
              className="w-full min-w-[4px] rounded-t bg-[var(--admin-primary)] opacity-70 transition-opacity group-hover:opacity-100 group-focus-visible:opacity-100"
              style={{ height: `${Math.max(height, 2)}%` }}
            />
            <div aria-hidden="true" className="absolute -top-8 hidden rounded bg-admin-bg-elevated px-2 py-1 text-xs text-admin-fg-strong shadow-lg group-hover:block group-focus-visible:block">
              {d.count} msgs
              <br />
              {day}
            </div>
          </div>
        );
      })}
    </div>
  );
}

// ── Provider and model comparison ───────────────────────────────────────────
// Every figure comes from recorded AiUsageRecord rows. A dash means "nothing
// was recorded", never a measured zero.

const TELEMETRY_WINDOW_DAYS = 30;
const DASH = '-';

function formatMs(value: number | null): string {
  return value == null || value <= 0 ? DASH : `${Math.round(value).toLocaleString()} ms`;
}

function formatCount(value: number): string {
  return value > 0 ? value.toLocaleString() : DASH;
}

function formatUsd(value: number): string {
  return value > 0 ? `$${value.toFixed(4)}` : DASH;
}

function formatRate(value: number | null): string {
  return value == null ? DASH : `${(value * 100).toFixed(1)}%`;
}

const numericCell = 'tabular-nums text-admin-fg-default';

/** The policy decision that routed a call, plus the failover trail when it retried. */
function routeTrace(call: AssistantRecentCall): string {
  return [call.policyTrace, call.failoverTrace ? `failover: ${call.failoverTrace}` : null]
    .filter(Boolean)
    .join(' | ');
}

const providerColumns: ColumnDef<AssistantProviderTelemetryRow, unknown>[] = [
  {
    id: 'provider',
    header: 'Provider',
    cell: ({ row }) => (
      <div className="min-w-0">
        <p className="font-medium text-admin-fg-strong">{row.original.providerId ?? 'Refused before provider'}</p>
        <p className="font-mono text-xs text-admin-fg-muted">{row.original.model ?? DASH}</p>
      </div>
    ),
  },
  {
    id: 'calls',
    header: 'Calls',
    cell: ({ row }) => <span className={numericCell}>{row.original.calls.toLocaleString()}</span>,
  },
  {
    id: 'success',
    header: 'Success',
    cell: ({ row }) => (
      <div className={numericCell}>
        <p>{formatRate(row.original.successRate)}</p>
        <p className="text-xs text-admin-fg-muted">
          {row.original.successes.toLocaleString()} ok / {row.original.failures.toLocaleString()} failed
        </p>
      </div>
    ),
  },
  {
    id: 'latency',
    header: 'Latency',
    cell: ({ row }) => (
      <div
        className={numericCell}
        title={`p95 computed from ${row.original.latencySamples.toLocaleString()} successful call(s)`}
      >
        <p>{formatMs(row.original.avgLatencyMs)} avg</p>
        <p className="text-xs text-admin-fg-muted">
          p50 {formatMs(row.original.p50LatencyMs)} / p95 {formatMs(row.original.p95LatencyMs)}
        </p>
      </div>
    ),
  },
  {
    id: 'tokensCost',
    header: 'Tokens and cost',
    cell: ({ row }) => (
      <div className={numericCell}>
        <p>
          {formatCount(row.original.inputTokens)} in / {formatCount(row.original.outputTokens)} out
        </p>
        <p className="text-xs text-admin-fg-muted">{formatUsd(row.original.costUsd)}</p>
      </div>
    ),
  },
  {
    id: 'topErrors',
    header: 'Errors',
    cell: ({ row }) =>
      row.original.topErrors.length === 0 ? (
        <span className="text-admin-fg-muted">{DASH}</span>
      ) : (
        <div className="flex flex-wrap gap-1">
          {row.original.topErrors.map((e) => (
            <Badge key={`${e.errorCode ?? ''}:${e.outcome}`} variant="danger" intensity="tinted" size="sm">
              {e.errorCode ?? e.outcome} ({e.count.toLocaleString()})
            </Badge>
          ))}
        </div>
      ),
  },
];

const recentColumns: ColumnDef<AssistantRecentCall, unknown>[] = [
  {
    accessorKey: 'createdAt',
    header: 'Time',
    cell: ({ row }) => (
      <span className="whitespace-nowrap tabular-nums text-admin-fg-muted">
        {new Date(row.original.createdAt).toLocaleString()}
      </span>
    ),
  },
  // Nullable text columns use accessorFn so the table's search can index them:
  // TanStack decides a column is searchable from the first row's value, and a
  // null there would silently drop the whole column from the search.
  // Provider + model share one cell and one searchable value, so searching a model name still works.
  {
    id: 'providerId',
    accessorFn: (call) => `${call.providerId ?? ''} ${call.model ?? ''}`.trim(),
    header: 'Provider',
    cell: ({ row }) => (
      <div className="min-w-0">
        <p className="font-medium text-admin-fg-strong">{row.original.providerId ?? DASH}</p>
        <p className="font-mono text-xs text-admin-fg-muted">{row.original.model ?? DASH}</p>
      </div>
    ),
  },
  {
    accessorKey: 'featureCode',
    header: 'Feature',
    cell: ({ row }) => <span className="font-mono text-xs">{row.original.featureCode}</span>,
  },
  {
    id: 'usage',
    header: 'Latency, tokens, cost',
    cell: ({ row }) => (
      <div className={numericCell}>
        <p>{formatMs(row.original.latencyMs)}</p>
        <p className="text-xs text-admin-fg-muted">
          {formatCount(row.original.inputTokens)} in / {formatCount(row.original.outputTokens)} out
          {' · '}
          {formatUsd(row.original.costUsd)}
        </p>
      </div>
    ),
  },
  // Outcome + error code share one searchable value for the same reason.
  {
    id: 'outcome',
    accessorFn: (call) => `${call.outcome} ${call.errorCode ?? ''}`.trim(),
    header: 'Outcome',
    cell: ({ row }) => (
      <div className="space-y-0.5">
        <Badge variant={row.original.success ? 'success' : 'danger'} intensity="tinted" size="sm">
          {row.original.outcome}
        </Badge>
        {row.original.errorCode ? <p className="font-mono text-xs">{row.original.errorCode}</p> : null}
      </div>
    ),
  },
  {
    id: 'routeTrace',
    accessorFn: (call) => routeTrace(call),
    header: 'Route trace',
    cell: ({ row }) => {
      const full = routeTrace(row.original);
      if (!full) return <span className="text-admin-fg-muted">{DASH}</span>;
      return (
        <span className="block max-w-[320px] truncate text-xs text-admin-fg-muted" title={full}>
          {full}
        </span>
      );
    },
  },
];

const RECENT_SEARCH_COLUMNS = ['providerId', 'featureCode', 'outcome', 'routeTrace'];

function ProviderModelComparison({
  status,
  data,
  onRetry,
}: {
  status: PageStatus;
  data: AssistantProviderTelemetry | null;
  onRetry: () => void;
}) {
  return (
    <Card>
      <CardHeader>
        <CardTitle className="flex items-center gap-2">
          <Gauge className="h-4 w-4 text-admin-fg-muted" />
          Providers and models
          <InfoTip label="About this table">
            Recorded calls only. Latency uses successful calls. A dash means nothing was recorded, not a measured zero
            or a free call. Cost is the recorded cost, else the estimate stored at call time.
          </InfoTip>
        </CardTitle>
      </CardHeader>
      <CardContent>
        <div aria-live="polite" aria-busy={status === 'loading'}>
          {status === 'loading' && <TableSkeleton rows={4} columns={6} showHeader />}

          {status === 'error' && (
            <div
              role="alert"
              className="flex flex-wrap items-center justify-between gap-3 rounded-admin border border-[var(--admin-danger-tint-strong)] bg-[var(--admin-danger-tint)] px-3 py-2 text-sm text-danger-strong"
            >
              <span>Provider and model telemetry could not be loaded. No figures are shown.</span>
              <Button variant="secondary" size="sm" onClick={onRetry}>
                Retry
              </Button>
            </div>
          )}

          {status === 'success' && data && data.providers.length === 0 && (
            <EmptyState
              size="sm"
              title="No assistant calls recorded"
              description={`Nothing in the last ${data.windowDays} days.`}
            />
          )}

          {status === 'success' && data && data.providers.length > 0 && (
            <div className="space-y-6">
              <p className="text-xs text-admin-fg-muted">
                Last {data.windowDays} days · {data.featureCodes.join(', ')}
              </p>

              {data.sampleCapped && (
                <div className="rounded-admin border border-[var(--admin-warning-tint-strong)] bg-[var(--admin-warning-tint)] px-3 py-2 text-sm text-warning-strong">
                  Sample capped: only the newest {data.sampleLimit.toLocaleString()} calls are counted, from{' '}
                  {new Date(data.coveredFrom).toLocaleString()}. Older calls in the window are excluded from every figure below.
                </div>
              )}

              <div className="space-y-2">
                <DataTable
                  columns={providerColumns}
                  data={data.providers}
                  enableSorting={false}
                  enableFiltering={false}
                  enablePagination={false}
                  enableColumnVisibility={false}
                  toolbarActions={
                    <span className="text-xs tabular-nums text-admin-fg-muted">
                      {data.providers.length.toLocaleString()} route(s),{' '}
                      {data.providers.reduce((sum, p) => sum + p.calls, 0).toLocaleString()} call(s) counted
                    </span>
                  }
                  emptyMessage="No provider or model rows."
                />
              </div>

              <div className="space-y-2">
                <h3 className="text-sm font-semibold text-admin-fg-strong">
                  Recent calls{' '}
                  <span className="font-normal text-admin-fg-muted">
                    (latest {data.recent.length.toLocaleString()})
                  </span>
                </h3>
                <DataTable
                  columns={recentColumns}
                  data={data.recent}
                  enableSorting={false}
                  searchPlaceholder="Filter recent calls"
                  searchableColumns={RECENT_SEARCH_COLUMNS}
                  initialPageSize={20}
                  emptyMessage="No recent calls."
                />
              </div>
            </div>
          )}
        </div>
      </CardContent>
    </Card>
  );
}

export default function AiAssistantAnalyticsPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [status, setStatus] = useState<PageStatus>('loading');
  const [analytics, setAnalytics] = useState<AnalyticsData | null>(null);
  const [telemetryStatus, setTelemetryStatus] = useState<PageStatus>('loading');
  const [telemetry, setTelemetry] = useState<AssistantProviderTelemetry | null>(null);
  const [tab, setTab] = useState('usage-activity');

  const loadAnalytics = useCallback(async () => {
    try {
      setStatus('loading');
      const data = await apiClient.get<AnalyticsData>('/v1/admin/ai-assistant/stats/analytics');
      setAnalytics(data);
      setStatus('success');
    } catch {
      setStatus('error');
    }
  }, []);

  // Loaded independently so a telemetry failure never blanks the page above it.
  const loadTelemetry = useCallback(async () => {
    try {
      setTelemetryStatus('loading');
      const data = await fetchAssistantProviderTelemetry({ days: TELEMETRY_WINDOW_DAYS });
      setTelemetry(data);
      setTelemetryStatus('success');
    } catch {
      setTelemetryStatus('error');
    }
  }, []);

  useEffect(() => {
    if (isAuthenticated && role === 'admin') {
      // eslint-disable-next-line react-hooks/set-state-in-effect
      loadAnalytics();
      // eslint-disable-next-line react-hooks/set-state-in-effect
      loadTelemetry();
    }
  }, [isAuthenticated, role, loadAnalytics, loadTelemetry]);

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'AI Assistant', href: '/admin' },
    { label: 'Analytics' },
  ];

  if (!isAuthenticated || role !== 'admin') {
    return (
      <AdminOperationsLayout
        title="AI Assistant Analytics"
        eyebrow="AI Assistant"
        breadcrumbs={breadcrumbs}
        primaryGrid={
          <EmptyState
            title="Admin access required"
            description="Sign in as an admin."
            illustration={<ShieldCheck className="h-8 w-8" />}
          />
        }
      />
    );
  }

  return (
    <AdminOperationsLayout
      title="AI Assistant Analytics"
      description="Latency, errors, cost, tools and engagement for Sami."
      eyebrow="AI Assistant"
      breadcrumbs={breadcrumbs}
      actions={
        <Button
          variant="secondary"
          size="sm"
          onClick={() => {
            void loadAnalytics();
            void loadTelemetry();
          }}
        >
          Refresh
        </Button>
      }
      kpis={
        analytics ? (
          <KpiStrip>
            <KpiTile label="Avg response" value={`${analytics.avgResponseTimeMs}ms`} icon={<Clock className="h-4 w-4" />} tone="primary" />
            <KpiTile label="Error rate" value={`${(analytics.errorRate * 100).toFixed(2)}%`} icon={<AlertTriangle className="h-4 w-4" />} tone={analytics.errorRate > 0.05 ? 'danger' : 'success'} />
            <KpiTile label="Cost (30d)" value={`$${analytics.tokenCostEstimate.toFixed(2)}`} icon={<DollarSign className="h-4 w-4" />} tone="warning" />
            <KpiTile label="Active users (7d)" value={analytics.activeUsers7d} icon={<Users className="h-4 w-4" />} tone="info" />
          </KpiStrip>
        ) : null
      }
      primaryGrid={
        <div className="space-y-5">
        <Tabs tabs={USAGE_TABS} activeTab={tab} onChange={setTab} ariaLabel="Usage sections" />

        <TabPanel id="usage-activity" activeTab={tab}>
        <AsyncStateWrapper status={status} onRetry={loadAnalytics}>
          {analytics && (
            <div className="space-y-6">
              <Card>
                <CardHeader>
                  <CardTitle className="flex items-center gap-2">
                    <BarChart3 className="h-4 w-4 text-admin-fg-muted" />
                    Messages (30 days)
                  </CardTitle>
                </CardHeader>
                <CardContent>
                  {analytics.messagesPerDay.length > 0 ? (
                    <>
                      <BarChart data={analytics.messagesPerDay} maxValue={Math.max(...analytics.messagesPerDay.map((d) => d.count))} />
                      <div className="mt-2 flex justify-between text-xs text-admin-fg-muted">
                        <span>{new Date(analytics.messagesPerDay[0].date).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })}</span>
                        <span>{new Date(analytics.messagesPerDay[analytics.messagesPerDay.length - 1].date).toLocaleDateString(undefined, { month: 'short', day: 'numeric' })}</span>
                      </div>
                    </>
                  ) : (
                    <p className="py-8 text-center text-sm text-admin-fg-muted">No messages yet</p>
                  )}
                </CardContent>
              </Card>

              <BentoGrid>
                <BentoCell span={{ default: 12, xl: 8 }}>
                  <Card>
                    <CardHeader>
                      <CardTitle className="flex items-center gap-2">
                        <Wrench className="h-4 w-4 text-admin-fg-muted" />
                        Tools
                      </CardTitle>
                    </CardHeader>
                    <CardContent>
                      {analytics.toolUsage.length > 0 ? (
                        <div className="space-y-2">
                          {analytics.toolUsage
                            .sort((a, b) => b.callCount - a.callCount)
                            .map((tool) => {
                              const maxCalls = analytics.toolUsage[0]?.callCount || 1;
                              const pct = (tool.callCount / maxCalls) * 100;
                              return (
                                <div key={tool.tool} className="flex items-center gap-3">
                                  <span className="w-36 truncate text-xs font-medium text-admin-fg-strong">{tool.tool}</span>
                                  <div className="flex-1">
                                    <div className="h-5 w-full overflow-hidden rounded bg-admin-bg-subtle">
                                      <div className="h-full rounded bg-[var(--admin-primary)] opacity-60" style={{ width: `${pct}%` }} />
                                    </div>
                                  </div>
                                  <span className="w-16 text-right text-xs tabular-nums text-admin-fg-muted">{tool.callCount} calls</span>
                                  <span className="w-16 text-right text-xs tabular-nums text-admin-fg-muted">{tool.avgDurationMs}ms</span>
                                  {tool.errorCount > 0 && (
                                    <Badge variant="danger" intensity="tinted" size="sm">{tool.errorCount} err</Badge>
                                  )}
                                </div>
                              );
                            })}
                        </div>
                      ) : (
                        <p className="py-8 text-center text-sm text-admin-fg-muted">No tool calls yet</p>
                      )}
                    </CardContent>
                  </Card>
                </BentoCell>

                <BentoCell span={{ default: 12, xl: 4 }}>
                  <Card>
                    <CardHeader>
                      <CardTitle className="flex items-center gap-2">
                        <Users className="h-4 w-4 text-admin-fg-muted" />
                        Engagement
                      </CardTitle>
                    </CardHeader>
                    <CardContent>
                      <div className="space-y-3">
                        <div className="rounded-admin bg-admin-bg-subtle p-3">
                          <p className="text-xs text-admin-fg-muted">Threads per user</p>
                          <p className="mt-1 text-xl font-bold tabular-nums text-admin-fg-strong">{analytics.threadsPerUser.toFixed(1)}</p>
                        </div>
                        <div className="rounded-admin bg-admin-bg-subtle p-3">
                          <p className="text-xs text-admin-fg-muted">Messages per thread</p>
                          <p className="mt-1 text-xl font-bold tabular-nums text-admin-fg-strong">{analytics.messagesPerThread.toFixed(1)}</p>
                        </div>
                        <div className="rounded-admin bg-admin-bg-subtle p-3">
                          <p className="text-xs text-admin-fg-muted">7-day retention</p>
                          <p className="mt-1 text-xl font-bold tabular-nums text-admin-fg-strong">
                            {analytics.totalUsers > 0 ? `${((analytics.activeUsers7d / analytics.totalUsers) * 100).toFixed(1)}%` : '-'}
                          </p>
                        </div>
                      </div>
                    </CardContent>
                  </Card>
                </BentoCell>
              </BentoGrid>
            </div>
          )}
        </AsyncStateWrapper>
        </TabPanel>

        <TabPanel id="usage-providers" activeTab={tab}>
          <ProviderModelComparison status={telemetryStatus} data={telemetry} onRetry={loadTelemetry} />
        </TabPanel>

        {/* Kept mounted (hidden, not unmounted): a comparison run polls and holds its results in this panel's state. */}
        <div
          role="tabpanel"
          id="tabpanel-usage-compare"
          aria-labelledby="tab-usage-compare"
          hidden={tab !== 'usage-compare'}
        >
          <ProviderComparisonPanel />
        </div>
        </div>
      }
    />
  );
}
