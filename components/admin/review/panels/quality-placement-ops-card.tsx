'use client';

import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { CheckCircle2, RefreshCw } from 'lucide-react';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { readErrorMessage } from '@/lib/read-error-message';
import {
  fetchPlacementOps,
  type PlacementOpsAlert,
  type PlacementOpsCost,
  type PlacementOpsCostWindow,
  type PlacementOpsProcessing,
  type PlacementOpsSnapshot,
  type PlacementOpsTraffic,
  type PlacementOpsTruth,
} from '@/lib/api/admin-placement';

/**
 * Placement operations: production truth, assessment latency and backlog, media /
 * upload / error health, cost per completed attempt and the launch alert rules
 * (owner closure specification, sections 13, 14 and 18). Read-only; the report is
 * built on the server from stored sessions, the AI usage log and in-process counters
 * and calls no AI provider. It loads on its own, so a failure here never blanks the
 * review queue or the item bank below it.
 */

type Tone = 'default' | 'good' | 'warn' | 'bad';

const TONE_CLASS: Record<Tone, string> = {
  default: 'text-navy',
  good: 'text-success-strong',
  warn: 'text-warning-strong',
  bad: 'text-danger-strong',
};

const ALERT_ORDER: Record<PlacementOpsAlert['severity'], number> = { critical: 0, warning: 1, info: 2 };

const ALERT_STYLE: Record<
  PlacementOpsAlert['severity'],
  { label: string; variant: 'danger' | 'warning' | 'info'; box: string }
> = {
  critical: { label: 'Critical', variant: 'danger', box: 'border-danger/30 bg-danger/5' },
  warning: { label: 'Warning', variant: 'warning', box: 'border-warning/30 bg-warning/5' },
  info: { label: 'Info', variant: 'info', box: 'border-info/30 bg-info/5' },
};

const COST_ROWS: Array<{ label: string; pick: (cost: PlacementOpsCost) => PlacementOpsCostWindow | null }> = [
  { label: 'Last 24 hours', pick: (cost) => cost.last24h },
  { label: 'Previous 14 days (baseline)', pick: (cost) => cost.baseline14d },
  { label: 'Last 30 days', pick: (cost) => cost.last30d },
];

const NO_VALUE = '—';

function formatInt(value: number | null): string {
  return value === null ? NO_VALUE : Math.round(value).toLocaleString();
}

function formatPercent(value: number | null): string {
  return value === null ? NO_VALUE : `${value.toFixed(1)}%`;
}

function formatUsd(value: number | null): string {
  if (value === null) return NO_VALUE;
  return `$${value.toFixed(value !== 0 && Math.abs(value) < 1 ? 4 : 2)}`;
}

/** 45 s, 4 min, 3.2 h, 2.5 d. */
function formatDuration(seconds: number | null): string {
  if (seconds === null) return NO_VALUE;
  if (seconds < 90) return `${Math.round(seconds)} s`;
  if (seconds < 5400) return `${Math.round(seconds / 60)} min`;
  if (seconds < 172800) return `${(seconds / 3600).toFixed(1)} h`;
  return `${(seconds / 86400).toFixed(1)} d`;
}

function formatTime(iso: string): string {
  const date = new Date(iso);
  return Number.isNaN(date.getTime()) ? iso : date.toLocaleString();
}

function yesNo(value: boolean | null): string {
  return value === null ? NO_VALUE : value ? 'Yes' : 'No';
}

function textOrDash(value: string): string {
  return value ? value : NO_VALUE;
}

function Stat({ label, value, tone = 'default', hint }: { label: string; value: ReactNode; tone?: Tone; hint?: string }) {
  return (
    <div className="min-w-0 rounded-lg border border-border px-3 py-2">
      <dt className="text-xs text-muted">{label}</dt>
      <dd className={`mt-0.5 break-words text-sm font-semibold tabular-nums ${TONE_CLASS[tone]}`}>
        {value}
        {hint ? <span className="block text-xs font-normal text-muted">{hint}</span> : null}
      </dd>
    </div>
  );
}

function Group({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section aria-label={title} className="space-y-2">
      <h4 className="text-xs font-semibold uppercase tracking-wide text-muted">{title}</h4>
      {children}
    </section>
  );
}

function Unreported() {
  return <p className="text-sm text-muted">Not reported by the server.</p>;
}

function AlertsGroup({ alerts }: { alerts: PlacementOpsAlert[] }) {
  const sorted = [...alerts].sort((a, b) => ALERT_ORDER[a.severity] - ALERT_ORDER[b.severity]);
  return (
    <Group title="Alerts">
      {sorted.length === 0 ? (
        <p className="flex items-center gap-2 text-sm text-success-strong">
          <CheckCircle2 className="h-4 w-4 shrink-0" aria-hidden /> No active placement alerts.
        </p>
      ) : (
        <ul className="space-y-2">
          {sorted.map((alert, index) => {
            const style = ALERT_STYLE[alert.severity];
            return (
              <li key={`${alert.code}-${index}`} className={`rounded-lg border px-3 py-2 ${style.box}`}>
                <div className="flex flex-wrap items-center gap-2">
                  <Badge variant={style.variant}>{style.label}</Badge>
                  <span className="text-sm font-medium text-navy">{alert.title || alert.code}</span>
                </div>
                {alert.detail ? <p className="mt-1 break-words text-xs text-muted">{alert.detail}</p> : null}
                {alert.code && alert.title ? <p className="mt-0.5 text-xs text-muted">{alert.code}</p> : null}
              </li>
            );
          })}
        </ul>
      )}
    </Group>
  );
}

function TruthGroup({ truth }: { truth: PlacementOpsTruth | null }) {
  return (
    <Group title="Production truth">
      {!truth ? (
        <Unreported />
      ) : (
        <>
          <dl className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
            <Stat
              label="Enabled"
              value={yesNo(truth.enabled)}
              tone={truth.enabled === null ? 'default' : truth.enabled ? 'good' : 'warn'}
            />
            <Stat
              label="Beta only"
              value={
                truth.betaOnly === null
                  ? NO_VALUE
                  : truth.betaOnly
                    ? `On · ${formatInt(truth.betaEmailCount)} on the allowlist`
                    : 'Off'
              }
              tone={truth.betaOnly === null ? 'default' : truth.betaOnly ? 'good' : truth.enabled ? 'warn' : 'default'}
              hint={truth.betaOnly === false && truth.enabled ? 'Every learner can start the test.' : undefined}
            />
            <Stat
              label="Retention"
              value={truth.retentionDays === null ? NO_VALUE : `${formatInt(truth.retentionDays)} days`}
            />
            <Stat label="Ruleset version" value={textOrDash(truth.rulesetVersion)} />
            <Stat label="Method version" value={textOrDash(truth.methodVersion)} />
            <Stat label="Speaking rater prompt" value={textOrDash(truth.speakingPromptVersion)} />
            <Stat label="Writing rater prompt" value={textOrDash(truth.writingPromptVersion)} />
            <Stat
              label="Engine"
              value={truth.engineReady === null ? NO_VALUE : truth.engineReady ? 'Ready' : 'Not ready'}
              tone={truth.engineReady === null ? 'default' : truth.engineReady ? 'good' : 'bad'}
            />
            <Stat
              label="Manifest checksums"
              value={truth.manifestChecksumsOk === null ? NO_VALUE : truth.manifestChecksumsOk ? 'OK' : 'Mismatch'}
              tone={truth.manifestChecksumsOk === null ? 'default' : truth.manifestChecksumsOk ? 'good' : 'bad'}
            />
            <Stat
              label="Bank problems"
              value={formatInt(truth.bankProblemCount)}
              tone={truth.bankProblemCount === null ? 'default' : truth.bankProblemCount === 0 ? 'good' : 'bad'}
            />
            <Stat
              label="Readiness gate"
              value={truth.readinessGateDisabled === null ? NO_VALUE : truth.readinessGateDisabled ? 'Bypassed' : 'Active'}
              tone={truth.readinessGateDisabled === null ? 'default' : truth.readinessGateDisabled ? 'bad' : 'good'}
              hint={truth.readinessGateDisabled ? 'The engine can serve even when it reports not ready.' : undefined}
            />
            <Stat
              label="Speaking rater"
              value={
                truth.speakingRaterConfigured === null
                  ? NO_VALUE
                  : truth.speakingRaterConfigured
                    ? 'Configured'
                    : 'Not configured'
              }
              tone={truth.speakingRaterConfigured === null ? 'default' : truth.speakingRaterConfigured ? 'good' : 'warn'}
              hint={truth.speakingRaterConfigured === false ? 'Speaking responses go to human review.' : undefined}
            />
            <Stat
              label="Writing rater"
              value={
                truth.writingRaterConfigured === null
                  ? NO_VALUE
                  : truth.writingRaterConfigured
                    ? 'Configured'
                    : 'Not configured'
              }
              tone={truth.writingRaterConfigured === null ? 'default' : truth.writingRaterConfigured ? 'good' : 'warn'}
              hint={truth.writingRaterConfigured === false ? 'Writing responses go to human review.' : undefined}
            />
          </dl>
          <p className="text-xs text-muted">
            Release SHA: not exposed by this API - read the X-Oet-Release header of the live gateway or the Deploy
            production run.
          </p>
        </>
      )}
    </Group>
  );
}

function ProcessingGroup({ processing }: { processing: PlacementOpsProcessing | null }) {
  return (
    <Group title="Assessment">
      {!processing ? (
        <Unreported />
      ) : (
        <dl className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
          <Stat label="Pending tasks" value={formatInt(processing.pendingTasks)} />
          <Stat
            label="Oldest pending"
            value={processing.pendingTasks === 0 ? 'None waiting' : formatDuration(processing.oldestPendingSeconds)}
          />
          <Stat label="Median time to assess" value={formatDuration(processing.medianSeconds)} hint="Last 30 days" />
          <Stat label="95th percentile" value={formatDuration(processing.p95Seconds)} hint="Last 30 days" />
          <Stat label="Assessed tasks" value={formatInt(processing.assessedTasks30d)} hint="Last 30 days" />
          <Stat
            label="Review backlog"
            value={
              processing.openReviewSessions === null && processing.openReviewEntries === null
                ? NO_VALUE
                : `${formatInt(processing.openReviewSessions)} sessions · ${formatInt(processing.openReviewEntries)} entries`
            }
          />
          <Stat
            label="Timed out to review"
            value={formatInt(processing.timedOutToReview30d)}
            tone={processing.timedOutToReview30d !== null && processing.timedOutToReview30d > 0 ? 'warn' : 'default'}
            hint="Last 30 days"
          />
        </dl>
      )}
    </Group>
  );
}

/** Highest counts first; ties alphabetical. */
function CountList({ title, counts, limit }: { title: string; counts: Record<string, number>; limit: number }) {
  const entries = Object.entries(counts).sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]));
  if (entries.length === 0) {
    return (
      <p className="text-xs text-muted">
        {title}: none reported.
      </p>
    );
  }
  return (
    <div className="flex flex-wrap items-center gap-1.5 text-xs">
      <span className="text-muted">{title}:</span>
      {entries.slice(0, limit).map(([key, count]) => (
        <Badge key={key} variant="slate">
          {key} {count.toLocaleString()}
        </Badge>
      ))}
      {entries.length > limit ? <span className="text-muted">+{entries.length - limit} more</span> : null}
    </div>
  );
}

function TrafficGroup({ traffic }: { traffic: PlacementOpsTraffic | null }) {
  return (
    <Group title="Traffic and media">
      {!traffic ? (
        <Unreported />
      ) : (
        <div className="space-y-3">
          <div className="space-y-1">
            <p className="text-xs font-medium text-muted">Right now (10 and 15 minute windows)</p>
            <dl className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
              <Stat label="Requests, 10 min" value={formatInt(traffic.requests10m)} />
              <Stat
                label="Server errors (5xx), 10 min"
                value={`${formatInt(traffic.errors5xx10m)} · ${formatPercent(traffic.errorRate10mPercent)}`}
                tone={traffic.errors5xx10m !== null && traffic.errors5xx10m > 0 ? 'warn' : 'default'}
              />
              <Stat label="Units delivered, 15 min" value={formatInt(traffic.unitsDelivered15m)} />
              <Stat
                label="Media failures, 15 min"
                value={`${formatInt(traffic.mediaTechnical15m)} · ${formatPercent(traffic.mediaTechnicalRate15mPercent)}`}
                tone={traffic.mediaTechnical15m !== null && traffic.mediaTechnical15m > 0 ? 'warn' : 'default'}
              />
              <Stat label="Uploads stored, 15 min" value={formatInt(traffic.uploadsStored15m)} />
              <Stat
                label="Uploads rejected (format), 15 min"
                value={formatInt(traffic.uploadsRejectedFormat15m)}
                tone={traffic.uploadsRejectedFormat15m !== null && traffic.uploadsRejectedFormat15m > 0 ? 'bad' : 'default'}
              />
              <Stat
                label="Not-ready responses, 10 min"
                value={formatInt(traffic.notReady10m)}
                tone={traffic.notReady10m !== null && traffic.notReady10m > 0 ? 'warn' : 'default'}
              />
            </dl>
          </div>
          <div className="space-y-1">
            <p className="text-xs font-medium text-muted">Last 7 days</p>
            <dl className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
              <Stat label="Attempts started" value={formatInt(traffic.sessionsStarted7d)} />
              <Stat label="Attempts completed" value={formatInt(traffic.sessionsCompleted7d)} />
              <Stat
                label="Technical exclusions"
                value={`${formatInt(traffic.technicalExclusions7d)} of ${formatInt(traffic.unitsAnswered7d)}`}
                hint="Units excluded for a media or technical failure, of units answered"
              />
              <Stat
                label="Upload failures reported"
                value={formatInt(traffic.uploadFailuresReported7d)}
                tone={traffic.uploadFailuresReported7d !== null && traffic.uploadFailuresReported7d > 0 ? 'warn' : 'default'}
              />
              <Stat
                label="Autosave errors reported"
                value={formatInt(traffic.autosaveErrorsReported7d)}
                tone={traffic.autosaveErrorsReported7d !== null && traffic.autosaveErrorsReported7d > 0 ? 'warn' : 'default'}
              />
              <Stat label="Writing auto-submits" value={formatInt(traffic.writingAutoSubmits7d)} hint="Timer ran out" />
              <Stat label="Writing late submits" value={formatInt(traffic.writingLateSubmits7d)} />
            </dl>
            <CountList title="Device split" counts={traffic.deviceClasses7d} limit={6} />
            <CountList title="Top browser events" counts={traffic.clientEvents7d} limit={6} />
          </div>
          <p className="text-xs text-muted">
            The 10 and 15 minute request, error, media and upload counters are in-process: they restart on a deploy and
            cover one server slot. Everything else is read from stored sessions and the AI usage log.
          </p>
        </div>
      )}
    </Group>
  );
}

function CostGroup({ cost }: { cost: PlacementOpsCost | null }) {
  return (
    <Group title="Cost per completed attempt">
      {!cost ? (
        <Unreported />
      ) : (
        <div className="space-y-2">
          {cost.speakingPriceMissing ? (
            <InlineAlert variant="warning">
              The Speaking rater has no price set on its provider row (Admin &gt; AI providers), so Speaking spend is
              recorded as $0 and the cost per attempt is understated until it is set.
            </InlineAlert>
          ) : null}
          <div className="overflow-x-auto">
            <table className="w-full min-w-[560px] border-collapse text-sm">
              <caption className="sr-only">Placement AI cost by window</caption>
              <thead>
                <tr className="border-b border-border text-left text-xs text-muted">
                  <th scope="col" className="py-1.5 pr-3 font-medium">Window</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">Completed attempts</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">Speaking</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">Writing</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">Total</th>
                  <th scope="col" className="py-1.5 pl-2 text-right font-medium">Per attempt</th>
                </tr>
              </thead>
              <tbody>
                {COST_ROWS.map((row) => {
                  const costWindow = row.pick(cost);
                  return (
                    <tr key={row.label} className="border-b border-border last:border-0">
                      <th scope="row" className="py-1.5 pr-3 text-left font-medium text-navy">{row.label}</th>
                      <td className="px-2 py-1.5 text-right tabular-nums text-muted">
                        {costWindow ? formatInt(costWindow.completedAttempts) : NO_VALUE}
                      </td>
                      <td className="px-2 py-1.5 text-right tabular-nums text-muted">
                        {costWindow ? formatUsd(costWindow.speakingCostUsd) : NO_VALUE}
                      </td>
                      <td className="px-2 py-1.5 text-right tabular-nums text-muted">
                        {costWindow ? formatUsd(costWindow.writingCostUsd) : NO_VALUE}
                      </td>
                      <td className="px-2 py-1.5 text-right tabular-nums text-muted">
                        {costWindow ? formatUsd(costWindow.totalCostUsd) : NO_VALUE}
                      </td>
                      <td className="py-1.5 pl-2 text-right font-medium tabular-nums text-navy">
                        {costWindow ? formatUsd(costWindow.costPerAttemptUsd) : NO_VALUE}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
          <p className="text-xs text-muted">
            Provider calls, last 30 days: Speaking {formatInt(cost.speakingCalls30d)} · Writing{' '}
            {formatInt(cost.writingCalls30d)} · failed {formatInt(cost.failedCalls30d)} · prompt tokens{' '}
            {formatInt(cost.promptTokens30d)} · completion tokens {formatInt(cost.completionTokens30d)} · Speaking audio
            assessed{' '}
            {cost.speakingAudioSeconds30d === null ? NO_VALUE : `${(cost.speakingAudioSeconds30d / 60).toFixed(1)} min`}.
            Spend is read from the AI usage log.
          </p>
        </div>
      )}
    </Group>
  );
}

export function PlacementOpsCard({ reloadSignal = 0 }: { reloadSignal?: number }) {
  const [snapshot, setSnapshot] = useState<PlacementOpsSnapshot | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);

  const load = useCallback(async () => {
    try {
      const next = await fetchPlacementOps();
      setSnapshot(next);
      setError(null);
    } catch (err) {
      setError(readErrorMessage(err, 'The operations report is not available from the server yet.'));
    } finally {
      setLoading(false);
    }
  }, []);

  // The page-level Refresh bumps reloadSignal so this card reloads with the rest of the page.
  useEffect(() => {
    void load();
  }, [load, reloadSignal]);

  return (
    <Card>
      <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <CardTitle>Operations</CardTitle>
          <InfoTip label="About the operations report" className="h-7 w-7">
            Production flags and versions, how long a response takes to assess, media and upload health, the cost of one
            completed attempt and the launch alert rules. Read-only; no AI provider is called.
          </InfoTip>
        </div>
        <div className="flex items-center gap-3">
          {snapshot?.generatedAt ? (
            <span className="text-xs text-muted">Generated {formatTime(snapshot.generatedAt)}</span>
          ) : null}
          <Button
            variant="outline"
            size="sm"
            onClick={() => {
              setLoading(true);
              void load();
            }}
            disabled={loading}
          >
            <RefreshCw className="mr-2 h-4 w-4" aria-hidden /> Refresh
          </Button>
        </div>
      </CardHeader>
      <CardContent className="space-y-5">
        {error ? (
          <InlineAlert variant="warning">{snapshot ? `${error} Showing the previous report.` : error}</InlineAlert>
        ) : null}
        {!snapshot ? (
          loading ? <p className="text-sm text-muted">Loading…</p> : null
        ) : (
          <>
            <AlertsGroup alerts={snapshot.alerts} />
            <TruthGroup truth={snapshot.truth} />
            <ProcessingGroup processing={snapshot.processing} />
            <TrafficGroup traffic={snapshot.traffic} />
            <CostGroup cost={snapshot.cost} />
          </>
        )}
      </CardContent>
    </Card>
  );
}
