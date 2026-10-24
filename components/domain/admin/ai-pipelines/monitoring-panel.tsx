'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Card, CardContent } from '@/components/admin/ui/card';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Tabs, TabPanel } from '@/components/ui/tabs';
import { CachePanel } from './cache-panel';
import { InfoTip } from './info-tip';
import { DASH, errorText, fmtCount, fmtPercent, fmtUsd } from '@/components/domain/admin/writing-paper/format';
import {
  fetchAiMonitoring,
  type AiMonitoringAlert,
  type AiMonitoringWindow,
  type ReviewerUsageReport,
  type SamiMonitorReport,
} from '@/lib/api/ai-reports';

const WINDOWS: Array<{ id: AiMonitoringWindow; label: string }> = [
  { id: 'today', label: 'Today' },
  { id: '7d', label: '7 days' },
  { id: '30d', label: '30 days' },
  { id: 'all', label: 'All time' },
];

// Two views over the same window: reviewer and Sami usage, and cache effectiveness (cache programme 2026-10-24).
const VIEWS = [
  { id: 'monitor-usage', label: 'Usage' },
  { id: 'monitor-cache', label: 'Cache' },
];

const th = 'px-3 py-2 text-end';
const td = 'px-3 py-2 text-end tabular-nums';

function fmtMs(ms: number | null | undefined): string {
  return ms === null || ms === undefined || Number.isNaN(ms) ? DASH : `${Math.round(ms).toLocaleString()} ms`;
}

function Alerts({ alerts }: { alerts: AiMonitoringAlert[] }) {
  if (alerts.length === 0) return null;
  return (
    <div className="space-y-2" role="alert">
      {alerts.map((a) => (
        <Card key={a.code} surface={a.severity === 'critical' ? 'tinted-danger' : 'tinted-warning'}>
          <CardContent className="flex flex-wrap items-center gap-2 p-3 text-sm">
            <Badge variant={a.severity === 'critical' ? 'danger' : 'warning'} intensity="tinted" size="sm">{a.severity}</Badge>
            <span className="font-semibold text-admin-fg-strong">{a.title}</span>
            <span className="text-admin-fg-muted">{a.detail}</span>
          </CardContent>
        </Card>
      ))}
    </div>
  );
}

function ReviewerSection({ r }: { r: ReviewerUsageReport }) {
  return (
    <section aria-labelledby="reviewer-usage-heading" className="space-y-4">
      <div>
        <h3 id="reviewer-usage-heading" className="text-sm font-semibold text-admin-fg-strong">Reviewer token and subscription usage</h3>
        <p className="mt-1 text-xs text-admin-fg-muted">
          Flat-rate subscription reviews are NOT cash: their dollar figure is an internal estimate, never added to paid-API spend.
          Measurement only; reviewer logic, scoring and grading priority are unchanged.
        </p>
      </div>
      <Alerts alerts={r.alerts} />
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile size="sm" label="Reviewer provider calls" value={fmtCount(r.reviews)} hint="Cancelled attempts excluded" />
        <KpiTile size="sm" label="Input / output tokens" value={`${fmtCount(r.inputTokens)} / ${fmtCount(r.outputTokens)}`} />
        <KpiTile size="sm" label="Tokens per review avg / P95" value={`${fmtCount(r.avgTokensPerReview)} / ${fmtCount(r.p95TokensPerReview)}`} />
        <KpiTile
          size="sm"
          tone="warning"
          label="Abnormal reviews"
          value={fmtCount(r.accounts.reduce((sum, a) => sum + a.abnormalReviews, 0))}
          hint="Largest 10 listed below"
        />
        <KpiTile size="sm" tone="success" label="Actual cash (paid API)" value={fmtUsd(r.cashUsd)} hint="Reviewer paid-API fallback only" />
        <KpiTile size="sm" label="Subscription internal estimate" value={fmtUsd(r.subscriptionEquivalentUsd)} hint="NOT cash: flat-rate usage" />
        {r.allowances.map((a) => (
          <KpiTile
            key={a.name}
            size="sm"
            label={a.name}
            value={a.utilizationPct === null ? 'Unknown' : `${a.utilizationPct.toFixed(1)}%`}
            hint={`Measurable window used (source: ${a.source})`}
          />
        ))}
      </div>

      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <caption className="sr-only">Reviewer usage by subscription account</caption>
          <thead>
            <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
              <th scope="col" className="px-3 py-2 text-start">Account</th>
              <th scope="col" className={th}>Calls</th>
              <th scope="col" className={th}>Tokens</th>
              <th scope="col" className={th}>Per review</th>
              <th scope="col" className={th}>Estimate (not cash)</th>
              <th scope="col" className={th}>Cash</th>
            </tr>
          </thead>
          <tbody>
            {r.accounts.length === 0 ? (
              <tr><td colSpan={6} className="px-3 py-3 text-admin-fg-muted">No reviewer runs in this window.</td></tr>
            ) : r.accounts.map((a) => (
              <tr key={a.account} className="border-t border-admin-border">
                <th scope="row" className="px-3 py-2 text-start font-medium text-admin-fg-strong">
                  <span className="font-mono text-xs">{a.account}</span>{' '}
                  <Badge variant={a.isSubscription ? 'info' : 'warning'} intensity="tinted" size="sm">
                    {a.isSubscription ? 'subscription' : 'paid API'}
                  </Badge>
                </th>
                <td className={td}>
                  {fmtCount(a.reviews)}
                  <span className="block text-2xs text-admin-fg-muted">{fmtCount(a.failures)} failed · {fmtCount(a.retries)} retries</span>
                </td>
                <td className={td}>
                  {fmtCount(a.inputTokens)} in / {fmtCount(a.outputTokens)} out
                </td>
                <td className={td}>
                  {fmtCount(a.avgTokensPerReview)} avg / {fmtCount(a.p95TokensPerReview)} P95
                  <span className="block text-2xs text-admin-fg-muted">{fmtCount(a.abnormalReviews)} abnormal</span>
                </td>
                <td className={td}>{a.isSubscription ? fmtUsd(a.estimatedEquivalentUsd) : DASH}</td>
                <td className={td}>{a.isSubscription ? DASH : fmtUsd(a.cashUsd)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {r.fallbacks.length > 0 ? (
        <p className="text-xs text-admin-fg-muted">
          Fallback activity:{' '}
          {r.fallbacks
            .map((f) => `${f.assessmentType}: ${fmtCount(f.apiFallbacks)} of ${fmtCount(f.reviews)} review runs on the paid API (${fmtPercent(f.apiFallbackPct)}), paid fallback ${fmtUsd(f.apiFallbackSpendUsd)}; ledger ${fmtCount(f.providerCalls)} provider calls (${fmtCount(f.failedCalls)} failed, ${fmtCount(f.paidApiCalls)} on the paid API)`)
            .join('; ')}
          . A run is one reviewer pass and can make several provider calls.
          {r.fallbacks.find((f) => f.runsRecordedSince)?.runsRecordedSince
            ? ` Runs are recorded only since ${new Date(r.fallbacks.find((f) => f.runsRecordedSince)!.runsRecordedSince!).toLocaleDateString()}.`
            : ''}
        </p>
      ) : null}
      <p className="text-xs text-admin-fg-muted">{r.abnormalRule}</p>
      {r.abnormal.length > 0 ? (
        <ul className="space-y-1 text-xs text-admin-fg-muted">
          {r.abnormal.map((a) => (
            <li key={`${a.at}:${a.account}:${a.inputTokens}`}>
              {new Date(a.at).toLocaleString()} · <span className="font-mono">{a.account}</span> · {a.featureCode} ·{' '}
              {fmtCount(a.inputTokens)} in / {fmtCount(a.outputTokens)} out
            </li>
          ))}
        </ul>
      ) : null}
    </section>
  );
}

function SamiSection({ s }: { s: SamiMonitorReport }) {
  return (
    <section aria-labelledby="sami-monitor-heading" className="space-y-4">
      <div>
        <h3 id="sami-monitor-heading" className="flex items-center gap-1 text-sm font-semibold text-admin-fg-strong">
          Candidate Sami routing
          <InfoTip label="failover">
            A failover is a failed primary call answered by the fallback within two minutes. Rows marked other are
            comparison, benchmark or pinned traffic and are never counted as a failover.
          </InfoTip>
        </h3>
        <p className="mt-1 text-xs text-admin-fg-muted">
          Primary <span className="font-mono">{s.configuredPrimary ?? 'Unknown'}</span>, fallback{' '}
          <span className="font-mono">{s.configuredFallback ?? 'none'}</span>. Claude and Max are never used for candidate Sami.
          Alert-only: nothing here blocks a candidate (no AI token quotas).
        </p>
      </div>
      <Alerts alerts={s.alerts} />
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile size="sm" label="Requests" value={fmtCount(s.requests)} />
        <KpiTile size="sm" tone={s.failures > 0 ? 'danger' : 'default'} label="Failed" value={fmtCount(s.failures)} />
        <KpiTile
          size="sm"
          tone="warning"
          label="Failover rate"
          value={fmtPercent(s.fallbackPct)}
          hint={`${fmtCount(s.fallbackActivations)} of ${fmtCount(s.primaryRequests)} primary calls failed over to the fallback`}
        />
        <KpiTile size="sm" tone={s.throttled > 0 ? 'danger' : 'default'} label="Throttled / quota errors" value={fmtCount(s.throttled)} />
        <KpiTile
          size="sm"
          label="Free-trial calls"
          value={fmtCount(s.trialRequests ?? 0)}
          hint={`Est. cost $${(s.trialCostUsd ?? 0).toFixed(4)} of $${(s.totalCostUsd ?? 0).toFixed(4)} total. Counted, never blocked.`}
        />
      </div>
      <div className="overflow-x-auto">
        <table className="w-full text-sm">
          <caption className="sr-only">Candidate Sami usage by model</caption>
          <thead>
            <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
              <th scope="col" className="px-3 py-2 text-start">Model</th>
              <th scope="col" className={th}>Requests</th>
              <th scope="col" className={th}>Latency</th>
              <th scope="col" className={th}>Tokens</th>
              <th scope="col" className={th}>Est. cost</th>
              <th scope="col" className={th}>Throttled</th>
            </tr>
          </thead>
          <tbody>
            {s.models.length === 0 ? (
              <tr><td colSpan={6} className="px-3 py-3 text-admin-fg-muted">No candidate Sami calls in this window.</td></tr>
            ) : s.models.map((m) => (
              <tr key={`${m.providerId}:${m.model}`} className="border-t border-admin-border">
                <th scope="row" className="px-3 py-2 text-start font-medium text-admin-fg-strong">
                  <span className="font-mono text-xs">{m.model}</span>{' '}
                  <Badge
                    variant={m.role === 'Primary' ? 'success' : m.role === 'Fallback' ? 'info' : 'default'}
                    intensity="tinted"
                    size="sm"
                  >
                    {m.role === 'Primary' ? 'primary' : m.role === 'Fallback' ? 'fallback' : 'other (comparison / pinned)'}
                  </Badge>
                </th>
                <td className={td}>
                  {fmtCount(m.requests)}
                  <span className="block text-2xs text-admin-fg-muted">{fmtPercent(m.successPct)} success</span>
                </td>
                <td className={td}>
                  {fmtMs(m.avgLatencyMs)} avg
                  <span className="block text-2xs text-admin-fg-muted">{fmtMs(m.p95LatencyMs)} P95</span>
                </td>
                <td className={td}>
                  {fmtCount(m.inputTokens)} in / {fmtCount(m.outputTokens)} out
                </td>
                <td className={td}>{fmtUsd(m.costUsd)}</td>
                <td className={td}>{fmtCount(m.throttled)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <div>
        <h4 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">{s.planName} allowance (estimate)</h4>
        <ul className="mt-1 space-y-1 text-sm">
          {s.allowances.map((a) => (
            <li key={a.modelKey} className="text-admin-fg-default">
              <span className="font-medium text-admin-fg-strong">{a.label}</span>: ${a.used5hUsd.toFixed(2)} of ${a.limit5hUsd.toFixed(0)} (5h),{' '}
              ${a.used7dUsd.toFixed(2)} of ${a.limit7dUsd.toFixed(0)} (7d), ${a.used30dUsd.toFixed(2)} of ${a.limit30dUsd.toFixed(0)} (30d) —{' '}
              <span className="font-semibold">{(a.ratio * 100).toFixed(1)}%</span> of the tightest limit
            </li>
          ))}
        </ul>
        <p className="mt-1 text-xs text-admin-fg-muted">
          Estimated from recorded cost; the OpenCode console is the truth. Warning at 75%, critical at 90% of the tightest limit
          (on /admin/alerts and in the daily report).
        </p>
      </div>
    </section>
  );
}

/**
 * Reviewer-subscription and candidate-Sami monitoring (owner directive 2026-10-17). Read-only: it never changes a
 * reviewer, a route or a quota.
 */
export function AiMonitoringPanel() {
  const [range, setRange] = useState<AiMonitoringWindow>('7d');
  const [view, setView] = useState('monitor-usage');
  const [data, setData] = useState<{ reviewer: ReviewerUsageReport; sami: SamiMonitorReport } | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const requestRef = useRef(0);

  const load = useCallback(async (w: AiMonitoringWindow) => {
    const request = ++requestRef.current;
    setLoading(true);
    setError(null);
    try {
      const result = await fetchAiMonitoring(w);
      if (request === requestRef.current) setData({ reviewer: result.reviewer, sami: result.sami });
    } catch (err) {
      if (request === requestRef.current) setError(errorText(err));
    } finally {
      if (request === requestRef.current) setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (view === 'monitor-usage') void load(range);
  }, [load, range, view]);

  return (
    <div className="space-y-6">
      <Tabs
        tabs={WINDOWS}
        activeTab={range}
        onChange={(id) => setRange(id as AiMonitoringWindow)}
        ariaLabel="Monitoring window"
      />
      <Tabs tabs={VIEWS} activeTab={view} onChange={setView} ariaLabel="Monitoring view" />
      <TabPanel id="monitor-usage" activeTab={view} className="space-y-6">
        {error ? (
          <Card surface="tinted-danger">
            <CardContent className="p-4 text-sm text-admin-danger" role="alert">{error}</CardContent>
          </Card>
        ) : null}
        {!data && loading ? (
          <Skeleton className="h-48 w-full" />
        ) : data ? (
          <div className="space-y-8" aria-busy={loading || undefined}>
            <ReviewerSection r={data.reviewer} />
            <SamiSection s={data.sami} />
          </div>
        ) : null}
      </TabPanel>
      <TabPanel id="monitor-cache" activeTab={view}>
        <CachePanel range={range} />
      </TabPanel>
    </div>
  );
}
