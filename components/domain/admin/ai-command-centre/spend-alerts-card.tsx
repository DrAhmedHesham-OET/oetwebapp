'use client';

import { Badge } from '@/components/admin/ui/badge';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccPlaygroundApi, type PgSpendAlert } from '@/lib/api/aicc-playground';
import { Notice, useAccData, usd } from './shared';

const LEVEL_TONE: Record<PgSpendAlert['level'], 'info' | 'warning' | 'danger'> = {
  notice: 'info',
  warning: 'warning',
  critical: 'danger',
  limit_reached: 'danger',
};

/** Spend against the daily limit at the alert thresholds (50, 75, 90 and 100 percent by default). Shown on the Operations tab (Spend and reconciliation); it is not on the Overview. Alerts are shown only: they never stop a call. */
export default function SpendAlertsCard() {
  const { data, error, loading } = useAccData(() => aiccPlaygroundApi.spendAlerts());

  return (
    <Card>
      <CardHeader>
        <CardTitle>Spend alerts</CardTitle>
        <CardDescription>
          The Command Centre&apos;s own ledger against the daily dollar limit. The limit itself stops new calls; the alerts only warn before it is reached.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {error ? <Notice tone="error">{error}</Notice> : null}
        {loading && !data ? <p className="text-admin-fg-muted">Loading...</p> : null}
        {data ? (
          <>
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant="muted">today {usd(data.spentTodayUsd)}</Badge>
              {data.capSet ? (
                <>
                  <Badge variant={data.highestThresholdReached >= 90 ? 'danger' : data.highestThresholdReached >= 75 ? 'warning' : 'info'}>
                    {data.pctOfCap}% of {usd(data.dailyCapUsd)}
                  </Badge>
                  <span className="text-xs text-admin-fg-muted">thresholds {data.ladder.join(', ')} percent</span>
                </>
              ) : (
                <Badge variant="warning">no daily limit set</Badge>
              )}
            </div>
            {data.alerts.length === 0 ? (
              <p className="text-xs text-admin-fg-muted">No spend alert in the period.</p>
            ) : (
              <ul className="space-y-1">
                {data.alerts.map((a) => (
                  <li key={a.day} className="flex flex-wrap items-center gap-2 text-xs">
                    <Badge variant={LEVEL_TONE[a.level]}>{a.level.replace(/_/g, ' ')}</Badge>
                    <span className="text-admin-fg-default">{a.message}</span>
                  </li>
                ))}
              </ul>
            )}
            <p className="text-xs text-admin-fg-muted">{data.note}</p>
            {data.truncated ? <p className="text-xs text-admin-fg-muted">The history was too large to read completely; the oldest days may be incomplete.</p> : null}
          </>
        ) : null}
      </CardContent>
    </Card>
  );
}
