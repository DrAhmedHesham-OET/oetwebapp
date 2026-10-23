'use client';

import { useCallback, useEffect, useState } from 'react';
import { SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Button } from '@/components/ui/button';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { getEmbeddingUsage, type EmbeddingUsageReport } from '@/lib/api/embedding-usage';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';

type PageStatus = 'loading' | 'success' | 'error';

const nf = new Intl.NumberFormat('en-GB');
const usd = (n: number) => `$${n.toFixed(n < 1 ? 4 : 2)}`;

/**
 * Where the embeddings calls come from, in calls, tokens and the INTERNAL cost estimate, plus what is still waiting to be
 * embedded. The provider's own dashboard is the only record of what was actually charged.
 */
export function EmbeddingUsagePanel() {
  const { isAuthenticated, role } = useAdminAuth();
  const [status, setStatus] = useState<PageStatus>('loading');
  const [days, setDays] = useState(7);
  const [report, setReport] = useState<EmbeddingUsageReport | null>(null);

  const load = useCallback(async (window: number) => {
    setStatus('loading');
    try {
      setReport(await getEmbeddingUsage(window));
      setStatus('success');
    } catch {
      setStatus('error');
    }
  }, []);

  useEffect(() => {
    if (!isAuthenticated || role !== 'admin') return;
    queueMicrotask(() => { void load(days); });
  }, [isAuthenticated, role, days, load]);

  if (!isAuthenticated || role !== 'admin') return null;

  const pending = report?.pending;
  const stores = pending
    ? [
        { name: 'Sami knowledge chunks', total: pending.companionKnowledge.chunks, waiting: pending.companionKnowledge.unverified },
        { name: 'Admin code-search chunks', total: pending.codebase.total, waiting: pending.codebase.pending },
        { name: 'Writing scenario vectors', total: pending.writingScenarios.total, waiting: pending.writingScenarios.pending },
        { name: 'Class recording chunks', total: pending.recordings.total, waiting: pending.recordings.pending },
      ]
    : [];

  return (
    <SettingsSection
      title="Embedding usage"
      description={'Calls, tokens and estimated cost by source. Pause or tune the background jobs in Settings > All backend tunables (area "AI cost and failures").'}
    >
      <AsyncStateWrapper status={status}>
        {report && (
          <div className="space-y-5">
            <div className="flex flex-wrap items-center gap-2">
              <span className="text-xs text-admin-fg-muted">Period:</span>
              {[1, 7, 14].map((d) => (
                <Button key={d} size="sm" variant={days === d ? 'primary' : 'outline'} onClick={() => setDays(d)}>
                  {d === 1 ? 'Last 24 h' : `${d} days`}
                </Button>
              ))}
            </div>

            <div className="grid grid-cols-2 gap-4 lg:grid-cols-4">
              <KpiTile label="Calls" value={nf.format(report.totals.calls)} size="sm" hint={`${nf.format(report.totals.failedCalls ?? 0)} failed`} />
              <KpiTile label="Tokens" value={nf.format(report.totals.tokens)} size="sm" />
              <KpiTile label="Estimated cost" value={usd(report.totals.estimatedCostUsd)} size="sm" hint="Internal estimate" />
              <KpiTile
                label="Background repair"
                value={report.settings.backgroundEmbeddingEnabled ? 'On' : 'Paused'}
                tone={report.settings.backgroundEmbeddingEnabled ? 'success' : 'warning'}
                size="sm"
                hint={`Every ${report.settings.backgroundEmbeddingIntervalMinutes} min`}
              />
            </div>

            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead>
                  <tr className="text-left text-admin-fg-muted">
                    <th className="py-2 pr-3">Source</th>
                    <th className="py-2 pr-3">Calls</th>
                    <th className="py-2 pr-3">Failed</th>
                    <th className="py-2 pr-3">Tokens</th>
                    <th className="py-2">Estimated cost</th>
                  </tr>
                </thead>
                <tbody>
                  {report.bySource.map((row) => (
                    <tr key={row.source} className="border-t border-admin-border">
                      <td className="py-2 pr-3 font-mono text-xs">{row.source}</td>
                      <td className="py-2 pr-3 tabular-nums">{nf.format(row.calls)}</td>
                      <td className="py-2 pr-3 tabular-nums">{nf.format(row.failedCalls ?? 0)}</td>
                      <td className="py-2 pr-3 tabular-nums">{nf.format(row.tokens)}</td>
                      <td className="py-2 tabular-nums">{usd(row.estimatedCostUsd)}</td>
                    </tr>
                  ))}
                  {report.bySource.length === 0 && (
                    <tr><td colSpan={5} className="py-3 text-admin-fg-muted">No embedding calls in this period.</td></tr>
                  )}
                </tbody>
              </table>
              <p className="mt-2 text-xs text-admin-fg-muted">
                &quot;other&quot; is any call made before sources were tagged, or by a caller that names none.
              </p>
            </div>

            {(report.failureReasons ?? []).length > 0 && (
              <div className="overflow-x-auto">
                <table className="w-full text-sm">
                  <thead>
                    <tr className="text-left text-admin-fg-muted">
                      <th className="py-2 pr-3">Why calls failed</th>
                      <th className="py-2 pr-3">Error code</th>
                      <th className="py-2">Calls</th>
                    </tr>
                  </thead>
                  <tbody>
                    {(report.failureReasons ?? []).map((f) => (
                      <tr key={`${f.source}-${f.errorCode}`} className="border-t border-admin-border">
                        <td className="py-2 pr-3 font-mono text-xs">{f.source}</td>
                        <td className="py-2 pr-3 font-mono text-xs">{f.errorCode}</td>
                        <td className="py-2 tabular-nums">{nf.format(f.calls)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                <p className="mt-2 text-xs text-admin-fg-muted">
                  http_429 = rate limit, http_401/403 = rejected key or account, timeout / network_error = no answer. Rate limits and
                  rejected keys pause the background jobs instead of being retried.
                </p>
              </div>
            )}

            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead>
                  <tr className="text-left text-admin-fg-muted">
                    <th className="py-2 pr-3">Stored vectors</th>
                    <th className="py-2 pr-3">Total</th>
                    <th className="py-2">Waiting for the current model</th>
                  </tr>
                </thead>
                <tbody>
                  {stores.map((s) => (
                    <tr key={s.name} className="border-t border-admin-border">
                      <td className="py-2 pr-3">{s.name}</td>
                      <td className="py-2 pr-3 tabular-nums">{nf.format(s.total)}</td>
                      <td className="py-2 tabular-nums">{nf.format(s.waiting)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
              {pending?.model && <p className="mt-2 text-xs text-admin-fg-muted">Current model tag: {pending.model}</p>}
            </div>

            <div className="space-y-1 text-sm">
              <p className="font-medium">Voyage, all time</p>
              <p className="text-admin-fg-muted">
                {nf.format(report.voyageAllTime.calls)} calls, {nf.format(report.voyageAllTime.tokens)} tokens; internal estimate{' '}
                {usd(report.voyageAllTime.internalEstimateUsd)}; after the published {nf.format(report.voyageAllTime.publishedFreeAllowanceTokens)}-token
                free allowance about {usd(report.voyageAllTime.estimatedBillableUsdAfterFreeAllowance)} would be billable
                ({nf.format(report.voyageAllTime.freeAllowanceRemainingTokens)} free tokens left).
              </p>
              <p className="text-xs text-admin-fg-muted">{report.voyageAllTime.note}</p>
            </div>

            {report.backoff.length > 0 && (
              <div className="space-y-1 text-sm">
                <p className="font-medium">Jobs waiting after a pass that achieved nothing</p>
                <ul className="text-admin-fg-muted">
                  {report.backoff.map((b) => (
                    <li key={b.job}>
                      <span className="font-mono text-xs">{b.job}</span>: {b.failures} in a row, next try {new Date(b.retryAt).toLocaleString('en-GB')}
                    </li>
                  ))}
                </ul>
              </div>
            )}
          </div>
        )}
      </AsyncStateWrapper>
    </SettingsSection>
  );
}
