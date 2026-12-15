'use client';

import { useCallback, useEffect, useState } from 'react';
import { CircleDollarSign, RefreshCw } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { InlineAlert } from '@/components/ui/alert';
import { fetchFreeTrialCosts, type FreeTrialCostPeriod, type FreeTrialCosts } from '@/lib/api/admin-free-practice';
import { errorMessage, formatBoth, SKILL_LABELS } from './format';

const panelClass = 'rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5';

const usd = (value: number) => `$${value.toFixed(2)}`;

function limitText(on: boolean, value: number, unit: string): string {
  if (!on) return 'OFF';
  return value > 0 ? `${value} ${unit}` : 'ON, no value set';
}

function PeriodCard({ period, zone }: { period: FreeTrialCostPeriod; zone: string }) {
  const capNote = !period.capEnabled
    ? 'Spend cap OFF'
    : period.capUsd > 0
      ? `Cap ${usd(period.capUsd)}${period.percentOfCap !== null ? ` · ${period.percentOfCap}% used` : ''}`
      : 'Cap ON, no amount set';
  return (
    <div className="rounded-admin border border-admin-border bg-admin-bg-subtle p-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-sm font-semibold capitalize text-admin-fg-default">{period.scope} ({period.key})</h3>
        <Badge variant={period.capEnabled ? 'warning' : 'muted'}>{capNote}</Badge>
      </div>
      <p className="mt-1 text-xs text-admin-fg-muted">
        Resets {formatBoth(period.resetsAt)} ({zone} midnight). Usage limits: {period.usageLimitsEnabled ? 'ON' : 'OFF'}
        {period.usageLimitsEnabled ? ` · starts ${limitText(true, period.startsLimit, 'starts')} · new grants ${limitText(true, period.claimsLimit, 'grants')}` : ''}.
      </p>
      <div className="mt-3 grid grid-cols-2 gap-3 md:grid-cols-4">
        <KpiTile label="Counted cost" value={usd(period.countedUsd)} size="sm" tone={period.percentOfCap !== null && period.percentOfCap >= 90 ? 'warning' : 'default'} />
        <KpiTile label="Attempts started" value={period.attempts} size="sm" />
        <KpiTile label="Wallets granted" value={period.claims} size="sm" />
        <KpiTile label="Percent of cap" value={period.percentOfCap === null ? 'No cap' : `${period.percentOfCap}%`} size="sm" />
      </div>
      <div className="mt-3 overflow-x-auto">
        <table className="w-full min-w-[36rem] text-left text-xs">
          <thead className="text-admin-fg-muted">
            <tr>
              <th className="py-1.5 pr-3 font-medium">Skill</th>
              <th className="py-1.5 pr-3 font-medium">Attempts</th>
              <th className="py-1.5 pr-3 font-medium">Counted</th>
              <th className="py-1.5 pr-3 font-medium">Estimated</th>
              <th className="py-1.5 pr-3 font-medium">Actual (reconciled)</th>
              <th className="py-1.5 pr-3 font-medium">Skill cap</th>
              <th className="py-1.5 pr-3 font-medium">Skill start limit</th>
            </tr>
          </thead>
          <tbody className="divide-y divide-admin-border">
            {period.bySkill.map((row) => (
              <tr key={row.skill}>
                <td className="py-1.5 pr-3 text-admin-fg-default">{SKILL_LABELS[row.skill] ?? row.skill}</td>
                <td className="py-1.5 pr-3 tabular-nums">{row.attempts}</td>
                <td className="py-1.5 pr-3 tabular-nums">{usd(row.countedUsd)}</td>
                <td className="py-1.5 pr-3 tabular-nums">{usd(row.estimatedUsd)}</td>
                <td className="py-1.5 pr-3 tabular-nums">{row.reconciled > 0 ? `${usd(row.actualUsd)} (${row.reconciled})` : 'None'}</td>
                <td className="py-1.5 pr-3 tabular-nums">{period.capEnabled && row.capUsd > 0 ? usd(row.capUsd) : 'No cap'}</td>
                <td className="py-1.5 pr-3 tabular-nums">{period.usageLimitsEnabled && row.startsLimit > 0 ? row.startsLimit : 'No limit'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

/**
 * Admin > Marketing > Free practice > One-time trial: cost and spend-cap monitoring (owner directive of 9 Dec 2026, sections 06 and 07).
 * Read-only. Shows exactly what the optional spend caps count (estimate at reservation, then the larger of the estimate and the provider
 * usage recorded for the attempt; refunded attempts are not counted), outstanding reservations, the daily and monthly totals, grants,
 * per-skill consumption, the refund rate and the recorded alerts. The limits and caps themselves are edited under "Trial settings"; both
 * default to OFF, a breach only defers a free start, and it never deducts credits or touches paid access.
 */
export function FreeTrialCostPanel() {
  const [data, setData] = useState<FreeTrialCosts | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setData(await fetchFreeTrialCosts());
    } catch (err) {
      setError(errorMessage(err, 'The cost report could not be loaded.'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  return (
    <section className={panelClass} aria-labelledby="free-trial-costs">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="free-trial-costs" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
          <CircleDollarSign className="h-5 w-5 text-admin-primary" aria-hidden="true" />
          Cost and spend caps
        </h2>
        <Button variant="outline" size="sm" startIcon={<RefreshCw className="h-4 w-4" aria-hidden="true" />} onClick={() => void load()} loading={loading}>
          Refresh
        </Button>
      </div>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {data ? (
        <div className="mt-3 space-y-4">
          <p className="text-xs text-admin-fg-muted">
            Periods and resets follow {data.timeZone} ({data.timeZoneLabel}). Estimates per attempt:{' '}
            {Object.entries(data.estimates).map(([skill, value]) => `${SKILL_LABELS[skill] ?? skill} ${usd(value)}`).join(', ')}. Alert levels:{' '}
            {data.alertPercents.join('%, ')}% of a cap (alerts never stop a start). {data.note}
          </p>
          {!data.switches.grants || !data.switches.redemption || Object.values(data.switches.skills).some((on) => !on) ? (
            <InlineAlert variant="warning">
              Paused right now: {[
                !data.switches.grants ? 'new grants' : null,
                !data.switches.redemption ? 'redemption (all skills)' : null,
                ...Object.entries(data.switches.skills).filter(([, on]) => !on).map(([skill]) => SKILL_LABELS[skill] ?? skill),
              ].filter(Boolean).join(', ')}.
            </InlineAlert>
          ) : null}

          <div className="grid gap-4 xl:grid-cols-2">
            {data.periods.map((period) => <PeriodCard key={period.scope} period={period} zone={data.timeZone} />)}
          </div>

          <div className="grid grid-cols-2 gap-3 md:grid-cols-4 xl:grid-cols-6">
            <KpiTile label="Outstanding reservations" value={data.outstanding.reservations} hint={`${usd(data.outstanding.countedUsd)} counted`} size="sm" />
            <KpiTile label="Attempts, last 30 days" value={data.last30Days.attempts} hint={`${data.last30Days.refunded} refunded (${data.last30Days.refundRatePercent}%)`} size="sm" />
            <KpiTile label="Counted cost, 30 days" value={usd(data.last30Days.countedUsd)} hint={`${data.last30Days.reconciledAttempts} reconciled`} size="sm" />
            <KpiTile label="Estimated, 30 days" value={usd(data.last30Days.estimatedUsd)} size="sm" />
            <KpiTile label="Actual, 30 days" value={usd(data.last30Days.actualUsd)} hint="provider usage records" size="sm" />
            <KpiTile label="Wallets granted" value={data.grants.total} hint={`${data.grants.thisMonth} this month (${data.grants.byAuto} auto, ${data.grants.byAdmin} admin, ${data.grants.byBulk} bulk)`} size="sm" />
          </div>

          <div>
            <p className="text-sm font-semibold text-admin-fg-default">Recent alerts (spend caps and unusual activity)</p>
            {data.alerts.length === 0 ? (
              <p className="text-xs text-admin-fg-muted">None recorded. Alerts appear when a period&apos;s counted cost passes a configured percentage of its cap.</p>
            ) : (
              <ul className="mt-1 space-y-1 text-xs text-admin-fg-muted">
                {data.alerts.map((alert) => (
                  <li key={`${alert.createdAt}:${alert.detail}`}>{formatBoth(alert.createdAt)} · <span className="text-admin-fg-default">{alert.detail ?? 'cap alert'}</span></li>
                ))}
              </ul>
            )}
          </div>
          <p className="text-xs text-admin-fg-muted">Generated {formatBoth(data.generatedAt)}. Upgrades and conversion to paid are in Analytics below.</p>
        </div>
      ) : null}
    </section>
  );
}
