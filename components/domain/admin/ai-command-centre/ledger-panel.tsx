'use client';

import { useState } from 'react';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import { Notice, fieldClass, tableClass, tdClass, thClass, useAccData, usd } from './shared';

const GROUPS = ['day', 'provider', 'model', 'agent', 'asset', 'job', 'kind', 'user', 'reviewer'];
const RANGES = [
  { label: 'Last 24 hours', days: 1 },
  { label: 'Last 7 days', days: 7 },
  { label: 'Last 30 days', days: 30 },
];

/** One logical entry per actual generation / review / audio call, grouped by day, model, provider, user, agent, asset or reviewer (spec section 12). */
export default function LedgerPanel() {
  const [groupBy, setGroupBy] = useState('day');
  const [days, setDays] = useState(7);
  const { data, error, loading } = useAccData(
    () => {
      // Only the start is sent: the server uses its own clock for the end, so a browser clock that runs behind never hides the newest calls.
      const since = new Date(Date.now() - days * 24 * 3600 * 1000);
      return aiCommandCentreApi.ledger({ groupBy, since: since.toISOString() });
    },
    `${groupBy}|${days}`,
  );
  const report = data?.report;

  return (
    <Card>
      <CardHeader>
        <CardTitle>Usage ledger</CardTitle>
        <CardDescription>
          Estimated cost is the platform&apos;s calculation. Actual charge appears only where a provider reported one. Reconcile against each provider&apos;s own
          dashboard statement; a chat or app subscription is never API usage.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3">
        <div className="flex flex-wrap gap-2">
          <select aria-label="Group by" className={`${fieldClass} w-auto`} value={groupBy} onChange={(e) => setGroupBy(e.target.value)}>
            {(data?.groupKeys ?? GROUPS).map((g) => (
              <option key={g} value={g}>
                by {g}
              </option>
            ))}
          </select>
          <select aria-label="Range" className={`${fieldClass} w-auto`} value={days} onChange={(e) => setDays(Number(e.target.value))}>
            {RANGES.map((r) => (
              <option key={r.days} value={r.days}>
                {r.label}
              </option>
            ))}
          </select>
        </div>
        {error ? <Notice tone="error">{error}</Notice> : null}
        {loading && !report ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
        {report ? (
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>{report.groupBy}</th>
                  <th className={thClass}>Calls</th>
                  <th className={thClass}>Input</th>
                  <th className={thClass}>Output</th>
                  <th className={thClass}>Cached</th>
                  <th className={thClass}>Audio s</th>
                  <th className={thClass}>Failed</th>
                  <th className={thClass}>Retries</th>
                  <th className={thClass}>Avg ms</th>
                  <th className={thClass}>Estimated</th>
                  <th className={thClass}>Actual</th>
                </tr>
              </thead>
              <tbody>
                {[...report.rows, report.total].map((r, i, all) => (
                  <tr key={`${i}:${r.key}`} className={i === all.length - 1 ? 'font-semibold' : undefined}>
                    <td className={tdClass}>{r.key}</td>
                    <td className={tdClass}>{r.calls}</td>
                    <td className={tdClass}>{r.inputUnits}</td>
                    <td className={tdClass}>{r.outputUnits}</td>
                    <td className={tdClass}>{r.cachedUnits}</td>
                    <td className={tdClass}>{r.audioSeconds.toFixed(1)}</td>
                    <td className={tdClass}>{r.failures}</td>
                    <td className={tdClass}>{r.retries}</td>
                    <td className={tdClass}>{Math.round(r.averageLatencyMs)}</td>
                    <td className={tdClass}>{usd(r.estimatedCostUsd)}</td>
                    <td className={tdClass}>{r.actualChargeUsd === null ? 'not reported' : usd(r.actualChargeUsd)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {report.truncated ? <p className="mt-2 text-xs text-admin-fg-muted">Showing the first 20,000 calls of the range. Narrow the range for a complete view.</p> : null}
            <p className="mt-2 text-xs text-admin-fg-muted">{report.reconciliationNote}</p>
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
