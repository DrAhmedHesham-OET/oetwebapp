'use client';

import { Badge } from '@/components/admin/ui/badge';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import { Notice, StatusBadge, formatTime, tableClass, tdClass, thClass, useAccData, usd } from './shared';

function Stat({ label, value, hint }: { label: string; value: string | number; hint?: string }) {
  return (
    <div className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-3">
      <p className="text-xs uppercase tracking-wide text-admin-fg-muted">{label}</p>
      <p className="mt-1 text-2xl font-semibold text-admin-fg-default">{value}</p>
      {hint ? <p className="mt-0.5 text-xs text-admin-fg-muted">{hint}</p> : null}
    </div>
  );
}

/** Agent health, queue, approval inbox, spend and release state in one glance (spec section 11, Overview). */
export default function OverviewPanel() {
  const { data, error, loading } = useAccData(() => aiCommandCentreApi.overview());

  if (loading && !data) return <p className="text-sm text-admin-fg-muted">Loading...</p>;
  if (error) return <Notice tone="error">{error}</Notice>;
  if (!data) return null;

  const job = (s: string) => data.jobs.byStatus.find((j) => j.status === s)?.count ?? 0;
  const planned = data.agents.filter((a) => a.activation === 'planned');

  return (
    <div className="space-y-4">
      <div className="grid grid-cols-2 gap-3 md:grid-cols-4">
        <Stat label="Waiting for approval" value={data.assets.awaitingApproval} hint="Reviewed versions with no sign-off yet" />
        <Stat label="Open critical or high findings" value={data.review.openCriticalOrHigh} hint="Each one blocks release" />
        <Stat label="Jobs queued or running" value={job('queued') + job('run_requested') + job('running')} hint={`${job('failed')} failed, ${job('blocked')} blocked`} />
        <Stat
          label="Provider calls, last 24 h"
          value={data.ledgerLast24h.calls}
          hint={`${usd(data.ledgerLast24h.costUsd ?? data.ledgerLast24h.estimatedCostUsd)} recorded (charge, else estimate), ${data.ledgerLast24h.failures} failed`}
        />
      </div>

      <Card>
        <CardHeader>
          <CardTitle>Agents and release state</CardTitle>
          <CardDescription>
            Each agent has Draft, Staging and Production pointers. Promoting or rolling back moves a pointer and is audited. Reading and
            Listening stay PLANNED until you supply and approve their rulebooks.
          </CardDescription>
        </CardHeader>
        <CardContent className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Agent</th>
                <th className={thClass}>Status</th>
                <th className={thClass}>Draft</th>
                <th className={thClass}>Staging</th>
                <th className={thClass}>Production</th>
                <th className={thClass}>Live runtime</th>
              </tr>
            </thead>
            <tbody>
              {data.agents.map((a) => {
                const ptr = (env: string) => a.pointers.find((p) => p.environment === env);
                return (
                  <tr key={a.id}>
                    <td className={tdClass}>
                      <span className="font-medium text-admin-fg-default">{a.displayName}</span>
                      <span className="block text-xs text-admin-fg-muted">{a.skill}</span>
                    </td>
                    <td className={tdClass}>
                      <StatusBadge status={a.activation} />
                    </td>
                    {(['draft', 'staging', 'production'] as const).map((env) => (
                      <td key={env} className={tdClass}>
                        {ptr(env) ? `Bundle ${ptr(env)!.bundleNumber}` : <span className="text-admin-fg-muted">None</span>}
                      </td>
                    ))}
                    <td className={tdClass}>
                      {a.runtimeBinding === 'observe_only' ? (
                        <Badge variant="warning">observe only</Badge>
                      ) : a.runtimeBinding === 'pinned' ? (
                        <Badge variant="success">pinned</Badge>
                      ) : (
                        <span className="text-admin-fg-muted">n/a</span>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </CardContent>
      </Card>

      {planned.length > 0 ? (
        <Card>
          <CardHeader>
            <CardTitle>Planned, with what is still missing</CardTitle>
            <CardDescription>
              Nothing here is marked as built or approved. &quot;owner&quot; items are yours to supply; &quot;build&quot; items are engineering work.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3 text-sm">
            {planned.map((a) => (
              <div key={a.id}>
                <p className="font-medium text-admin-fg-default">{a.displayName}</p>
                <ul className="mt-1 list-disc space-y-0.5 pl-5 text-admin-fg-muted">
                  {a.missingDependencies.map((m) => (
                    <li key={m}>{m}</li>
                  ))}
                </ul>
              </div>
            ))}
          </CardContent>
        </Card>
      ) : null}

      <p className="text-xs text-admin-fg-muted">Specification v{data.specVersion}. Page loaded {formatTime(new Date().toISOString())}.</p>
    </div>
  );
}
