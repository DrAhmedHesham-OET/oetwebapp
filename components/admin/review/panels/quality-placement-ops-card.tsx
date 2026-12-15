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
  retryPlacementRatingNow,
  runPlacementRatingLiveCheck,
  type PlacementLiveCheckStage,
  type PlacementLiveCheckStep,
  type PlacementOpsAlert,
  type PlacementOpsCost,
  type PlacementOpsCostReport,
  type PlacementOpsCostWindow,
  type PlacementOpsProcessing,
  type PlacementOpsRetryTask,
  type PlacementOpsSkillCost,
  type PlacementOpsSnapshot,
  type PlacementOpsTraffic,
  type PlacementOpsTracking,
  type PlacementOpsTruth,
} from '@/lib/api/admin-placement';

/**
 * Placement operations: production truth, assessment latency and backlog, media /
 * upload / error health, cost per completed attempt and the launch alert rules
 * (owner closure specification, sections 13, 14 and 18). The report is read-only: it
 * is built on the server from stored sessions, the AI usage log and in-process
 * counters and calls no AI provider. The one action is the explicit rating check (an
 * admin click that runs a real rating through OpenCode). It loads on its own, so a failure
 * here never blanks the item bank below it.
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

const NO_VALUE = 'Not recorded';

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

/** 820 KB, 1.4 MB, 2.31 GB. */
function formatBytes(value: number | null): string {
  if (value === null) return NO_VALUE;
  if (value < 1024) return `${Math.round(value)} B`;
  if (value < 1024 * 1024) return `${Math.round(value / 1024)} KB`;
  if (value < 1024 * 1024 * 1024) return `${(value / (1024 * 1024)).toFixed(1)} MB`;
  return `${(value / (1024 * 1024 * 1024)).toFixed(2)} GB`;
}

const NOT_MEASURED = 'not measured';

/** A cost that was measured, "not measured" when it was not, and flagged when a call recorded tokens but no price. */
function formatCost(value: number | null, priceMissing = false): string {
  if (value === null) return NOT_MEASURED;
  return priceMissing ? `${formatUsd(value)} (price missing)` : formatUsd(value);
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

const MODEL_LABEL: Record<string, string> = {
  'deepseek-v4.1-flash': 'DeepSeek V4.1 Flash',
  'glm-5.3-flash': 'GLM-5.3 Flash',
  'mimo-v2.6-flash': 'MiMo V2.6 Flash',
  'mimo-v2.5': 'MiMo V2.5',
};

/** The model id the AI usage log stores, shown as the name an operator knows. */
function modelLabel(value: string | null): string {
  if (!value) return NO_VALUE;
  return MODEL_LABEL[value] ?? value;
}

/** The stored result status in plain words (never an internal token like "processing"). */
function resultSavedLabel(value: string | null): string {
  if (!value) return 'Not yet';
  if (value === 'completed') return 'Completed';
  if (value === 'partial') return 'Partial';
  if (value === 'processing') return 'Being assessed';
  return value;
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
              hint={truth.speakingRaterConfigured === false ? 'OpenCode is not ready for Speaking. Responses wait and are retried automatically.' : undefined}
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
              hint={truth.writingRaterConfigured === false ? 'OpenCode is not ready for Writing. Responses wait and are retried automatically.' : undefined}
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

/** Opens the saved response of one attempt in the viewer below (the full session id is admin-only). */
function OpenResponseButton({ sessionId, onOpen }: { sessionId: string; onOpen?: (sessionId: string) => void }) {
  if (!onOpen || !sessionId) return null;
  return (
    <button type="button" onClick={() => onOpen(sessionId)} className="mt-1 block text-xs font-medium text-primary underline">
      Open response
    </button>
  );
}

function ProcessingGroup({
  processing,
  onOpenSession,
}: {
  processing: PlacementOpsProcessing | null;
  onOpenSession?: (sessionId: string) => void;
}) {
  const [retrying, setRetrying] = useState<string | null>(null);
  const [retryNotice, setRetryNotice] = useState<{ ok: boolean; text: string } | null>(null);

  // Brings one held rating's next automatic attempt forward (admin click only). The server never calls a provider
  // here: the rating sweep starts the attempt within about two minutes through the claim every attempt takes.
  const retryNow = useCallback(async (task: PlacementOpsRetryTask) => {
    setRetrying(`${task.sessionId}:${task.taskRef}`);
    setRetryNotice(null);
    try {
      const result = await retryPlacementRatingNow(task.sessionId, task.taskRef);
      setRetryNotice({ ok: result.accepted, text: result.message });
    } catch (err) {
      setRetryNotice({ ok: false, text: readErrorMessage(err, 'Retry now could not be requested.') });
    } finally {
      setRetrying(null);
    }
  }, []);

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
            label="Waiting for automatic retry"
            value={formatInt(processing.waitingForRetry)}
            tone={processing.waitingForRetry !== null && processing.waitingForRetry > 0 ? 'warn' : 'default'}
            hint={
              processing.waitingForRetry && processing.nextRetryAt
                ? `Retried automatically until done. Next: ${formatTime(processing.nextRetryAt)}`
                : 'A temporary provider error holds a response and retries it automatically until it is rated'
            }
          />
          <Stat
            label="Could not be assessed"
            value={
              processing.notAssessedRate30dPercent === null
                ? NO_VALUE
                : `${formatPercent(processing.notAssessedRate30dPercent)} (${formatInt(processing.notAssessedTasks30d)} of ${formatInt(processing.ratedTasks30d)})`
            }
            hint="Blank, silent or unreadable responses (an honest outcome, never a score), last 30 days"
          />
          <Stat
            label="Retries ran out"
            value={formatInt(processing.retriesExhausted30d)}
            tone={processing.retriesExhausted30d !== null && processing.retriesExhausted30d > 0 ? 'bad' : 'default'}
            hint="Saved and waiting for the candidate's own Retry assessment (free)"
          />
        </dl>
      )}
      {processing && processing.waitingForRetry ? (
        <CountList title="Last error of the held responses" counts={processing.retryReasons} limit={6} />
      ) : null}
      {processing && processing.retryTasks.length > 0 ? (
        <div className="space-y-1.5">
          <h4 className="text-xs font-semibold uppercase tracking-wide text-muted">Automatic retry log</h4>
          <div className="overflow-x-auto">
            <table className="w-full min-w-[820px] border-collapse text-sm">
              <caption className="sr-only">Tasks in the automatic rating retry loop</caption>
              <thead>
                <tr className="border-b border-border text-left text-xs text-muted">
                  <th scope="col" className="py-1.5 pr-3 font-medium">Task</th>
                  <th scope="col" className="px-2 py-1.5 font-medium">Status</th>
                  <th scope="col" className="px-2 py-1.5 font-medium">Failed attempts</th>
                  <th scope="col" className="px-2 py-1.5 font-medium">First failed</th>
                  <th scope="col" className="px-2 py-1.5 font-medium">Last error</th>
                  <th scope="col" className="px-2 py-1.5 font-medium">Next attempt</th>
                  <th scope="col" className="py-1.5 pl-2 font-medium">Action</th>
                </tr>
              </thead>
              <tbody>
                {processing.retryTasks.map((task) => (
                  <tr key={`${task.sessionRef}-${task.taskRef}`} className="border-b border-border align-top last:border-0">
                    <td className="py-1.5 pr-3 text-muted">
                      <span className="font-mono text-xs">{task.sessionRef}</span> · {task.module} · {task.taskRef}
                      <OpenResponseButton sessionId={task.sessionId} onOpen={onOpenSession} />
                    </td>
                    <td className="px-2 py-1.5 font-medium text-navy">
                      {task.status === 'waiting' ? 'Waiting for retry' : task.status === 'rated' ? 'Rated after retries' : task.status === 'not_assessed' ? 'Could not be assessed' : task.status === 'exhausted' ? 'Waiting for candidate retry' : 'Pending'}
                    </td>
                    <td className="px-2 py-1.5 text-muted">{formatInt(task.failedAttempts)}</td>
                    <td className="px-2 py-1.5 text-muted">{task.firstFailedAt ? formatTime(task.firstFailedAt) : NO_VALUE}</td>
                    <td className="break-words px-2 py-1.5 text-muted">
                      {task.lastError ?? NO_VALUE}
                      {task.log.length > 0 ? (
                        <details className="mt-1 text-xs">
                          <summary className="cursor-pointer text-navy">Every failed attempt ({task.log.length})</summary>
                          <ul className="mt-1 space-y-0.5">
                            {task.log.map((entry, index) => (
                              <li key={`${entry.at}-${index}`}>
                                {formatTime(entry.at)} · {entry.reason}{entry.detail ? ` - ${entry.detail}` : ''}
                              </li>
                            ))}
                          </ul>
                        </details>
                      ) : null}
                    </td>
                    <td className="px-2 py-1.5 text-muted">{task.nextAttemptAt ? formatTime(task.nextAttemptAt) : NO_VALUE}</td>
                    <td className="py-1.5 pl-2">
                      {task.status === 'waiting' && task.sessionId ? (
                        <Button
                          variant="outline"
                          size="xs"
                          onClick={() => void retryNow(task)}
                          disabled={retrying !== null}
                          title="Bring the next automatic attempt forward. It starts within about 2 minutes and never rates the same response twice."
                        >
                          {retrying === `${task.sessionId}:${task.taskRef}` ? 'Requesting…' : 'Retry now'}
                        </Button>
                      ) : (
                        <span className="text-muted">{NO_VALUE}</span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {retryNotice ? (
            <InlineAlert variant={retryNotice.ok ? 'success' : 'warning'}>{retryNotice.text}</InlineAlert>
          ) : null}
        </div>
      ) : null}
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

function TrackingGroup({
  tracking,
  onOpenSession,
}: {
  tracking: PlacementOpsTracking | null;
  onOpenSession?: (sessionId: string) => void;
}) {
  return (
    <Group title="AI request tracking">
      {!tracking ? (
        <Unreported />
      ) : (
        <div className="space-y-3">
          <dl className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
            <Stat label="Calls, last 24 hours" value={formatInt(tracking.calls24h)} hint="Listening step, Speaking and Writing ratings" />
            <Stat
              label="Failed, last 24 hours"
              value={formatInt(tracking.failed24h)}
              tone={tracking.failed24h !== null && tracking.failed24h > 0 ? 'warn' : 'default'}
            />
            <Stat label="Calls, last 30 days" value={formatInt(tracking.calls30d)} />
            <Stat
              label="Failed, last 30 days"
              value={formatInt(tracking.failed30d)}
              tone={tracking.failed30d !== null && tracking.failed30d > 0 ? 'warn' : 'default'}
            />
            <Stat label="Last successful call" value={tracking.lastSuccessAt ? formatTime(tracking.lastSuccessAt) : NO_VALUE} />
          </dl>
          {tracking.summary ? (
            <dl className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
              <Stat label="Speaking success" value={formatPercent(tracking.summary.speakingSuccessRate30dPercent)} hint="Listening step and rating, 30 days" />
              <Stat label="Writing success" value={formatPercent(tracking.summary.writingSuccessRate30dPercent)} hint="30 days" />
              <Stat
                label="OpenCode usage"
                value={`${formatInt(tracking.summary.openCodeCalls30d)} calls · ${formatInt(tracking.summary.openCodeTokens30d)} tokens`}
                hint={`Last 24 hours: ${formatInt(tracking.summary.openCodeCalls24h)} calls · ${formatUsd(tracking.summary.openCodeCostUsd30d)} in 30 days`}
              />
            </dl>
          ) : null}
          {tracking.routes.length > 0 ? (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[700px] border-collapse text-sm">
                <caption className="sr-only">Placement AI calls by provider route</caption>
                <thead>
                  <tr className="border-b border-border text-left text-xs text-muted">
                    <th scope="col" className="py-1.5 pr-3 font-medium">Route</th>
                    <th scope="col" className="px-2 py-1.5 text-right font-medium">Calls (24 h)</th>
                    <th scope="col" className="px-2 py-1.5 text-right font-medium">Calls (30 d)</th>
                    <th scope="col" className="px-2 py-1.5 text-right font-medium">Success (30 d)</th>
                    <th scope="col" className="px-2 py-1.5 text-right font-medium">Success (24 h)</th>
                    <th scope="col" className="px-2 py-1.5 text-right font-medium">Median</th>
                    <th scope="col" className="px-2 py-1.5 text-right font-medium">95th pct</th>
                    <th scope="col" className="py-1.5 pl-2 text-right font-medium">Tokens</th>
                  </tr>
                </thead>
                <tbody>
                  {tracking.routes.map((route) => (
                    <tr key={route.route} className="border-b border-border last:border-0">
                      <th scope="row" className="py-1.5 pr-3 text-left font-medium text-navy">{route.label}</th>
                      <td className="px-2 py-1.5 text-right tabular-nums text-muted">{formatInt(route.calls24h)}</td>
                      <td className="px-2 py-1.5 text-right tabular-nums text-muted">{formatInt(route.calls30d)}</td>
                      <td className="px-2 py-1.5 text-right tabular-nums text-muted">{formatPercent(route.successRate30dPercent)}</td>
                      <td className="px-2 py-1.5 text-right tabular-nums text-muted">{formatPercent(route.successRate24hPercent)}</td>
                      <td className="px-2 py-1.5 text-right tabular-nums text-muted">{route.medianMs === null ? NO_VALUE : formatDuration(route.medianMs / 1000)}</td>
                      <td className="px-2 py-1.5 text-right tabular-nums text-muted">{route.p95Ms === null ? NO_VALUE : formatDuration(route.p95Ms / 1000)}</td>
                      <td className="py-1.5 pl-2 text-right tabular-nums text-muted">{formatInt(route.tokens30d)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : null}
          {tracking.recentAttempts.length > 0 ? (
            <div className="space-y-1.5">
              <h4 className="text-xs font-semibold uppercase tracking-wide text-muted">Recent attempts, task by task</h4>
              <div className="overflow-x-auto">
                <table className="w-full min-w-[820px] border-collapse text-sm">
                  <caption className="sr-only">Models, fallback, latency and saved result for the most recent placement attempts</caption>
                  <thead>
                    <tr className="border-b border-border text-left text-xs text-muted">
                      <th scope="col" className="py-1.5 pr-3 font-medium">Attempt · task</th>
                      <th scope="col" className="px-2 py-1.5 font-medium">Status</th>
                      <th scope="col" className="px-2 py-1.5 font-medium">Listener</th>
                      <th scope="col" className="px-2 py-1.5 font-medium">Rated by</th>
                      <th scope="col" className="px-2 py-1.5 font-medium">Fallback used</th>
                      <th scope="col" className="px-2 py-1.5 font-medium">Failed calls</th>
                      <th scope="col" className="px-2 py-1.5 font-medium">Time to rating</th>
                      <th scope="col" className="py-1.5 pl-2 font-medium">Result saved</th>
                    </tr>
                  </thead>
                  <tbody>
                    {tracking.recentAttempts.map((trace) => (
                      <tr key={`${trace.sessionRef}-${trace.taskRef}`} className="border-b border-border align-top last:border-0">
                        <td className="py-1.5 pr-3 text-muted">
                          <span className="font-mono text-xs">{trace.sessionRef}</span> · {trace.module} · {trace.taskRef}
                          <span className="block text-xs">Started {formatTime(trace.startedAt)}</span>
                          <OpenResponseButton sessionId={trace.sessionId} onOpen={onOpenSession} />
                          {trace.calls.length > 0 ? (
                            <details className="mt-1 text-xs">
                              <summary className="cursor-pointer text-navy">Every call ({trace.calls.length})</summary>
                              <ul className="mt-1 space-y-0.5">
                                {trace.calls.map((call, index) => (
                                  <li key={`${call.at}-${index}`}>
                                    {formatTime(call.at)} · {call.step} · {call.model ?? NO_VALUE} ·{' '}
                                    {call.succeeded ? 'ok' : `failed (${call.errorCode ?? 'unknown'})`} ·{' '}
                                    {call.latencyMs === null ? NO_VALUE : formatDuration(call.latencyMs / 1000)}
                                  </li>
                                ))}
                              </ul>
                            </details>
                          ) : (
                            <span className="block text-xs">No provider call recorded yet.</span>
                          )}
                        </td>
                        <td className="px-2 py-1.5 font-medium text-navy">
                          {trace.outcome === 'rated' ? 'Rated' : trace.outcome === 'not_assessed' ? 'Could not be assessed' : trace.outcome === 'waiting' ? 'Waiting for retry' : trace.outcome === 'exhausted' ? 'Waiting for candidate retry' : 'Pending'}
                        </td>
                        <td className="px-2 py-1.5 text-muted">{modelLabel(trace.listenerModel)}</td>
                        <td className="px-2 py-1.5 text-muted">{modelLabel(trace.ratedBy)}</td>
                        <td className={`px-2 py-1.5 ${trace.fallbackUsed ? 'font-medium text-warning-strong' : 'text-muted'}`}>{trace.fallbackUsed ? 'Yes' : 'No'}</td>
                        <td className={`px-2 py-1.5 tabular-nums ${trace.failedCalls > 0 ? 'font-medium text-warning-strong' : 'text-muted'}`}>{trace.failedCalls}</td>
                        <td className="px-2 py-1.5 tabular-nums text-muted">{formatDuration(trace.assessmentSeconds)}</td>
                        <td className="py-1.5 pl-2 text-muted">{resultSavedLabel(trace.resultSaved)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <p className="text-xs text-muted">
                The <strong>Listener</strong> column is the model that heard a Speaking recording (the rater never hears audio);{' '}
                <strong>Rated by</strong> is the model that made the stored rating, and the second rater appears only when the rater failed.{' '}
                <strong>Fallback used</strong> covers both the listener backup and the second rater. The result is saved automatically when
                the last Speaking or Writing rating lands (the candidate is notified); until then <strong>Result saved</strong>{' '}
                reads &quot;Not yet&quot;. &quot;Partial&quot; means at least one skill is not measured; &quot;Being assessed&quot; means the stored
                result is still processing.
              </p>
            </div>
          ) : null}
          <CountList title="Failures by reason (30 days)" counts={tracking.failuresByReason30d} limit={8} />
          {tracking.recentFailures.length === 0 ? (
            <p className="flex items-center gap-2 text-sm text-success-strong">
              <CheckCircle2 className="h-4 w-4 shrink-0" aria-hidden /> No failed placement AI calls in the last 30 days.
            </p>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full min-w-[640px] border-collapse text-sm">
                <caption className="sr-only">Most recent failed placement AI calls</caption>
                <thead>
                  <tr className="border-b border-border text-left text-xs text-muted">
                    <th scope="col" className="py-1.5 pr-3 font-medium">When</th>
                    <th scope="col" className="px-2 py-1.5 font-medium">Step</th>
                    <th scope="col" className="px-2 py-1.5 font-medium">Reason</th>
                    <th scope="col" className="px-2 py-1.5 font-medium">What happened</th>
                    <th scope="col" className="py-1.5 pl-2 font-medium">Trace (try)</th>
                  </tr>
                </thead>
                <tbody>
                  {tracking.recentFailures.map((failure, index) => (
                    <tr key={`${failure.at}-${index}`} className="border-b border-border align-top last:border-0">
                      <td className="py-1.5 pr-3 text-muted">{formatTime(failure.at)}</td>
                      <td className="px-2 py-1.5 text-muted">{failure.feature.replace('placement.', '')}</td>
                      <td className="px-2 py-1.5 font-medium text-navy">{failure.code}</td>
                      <td className="break-words px-2 py-1.5 text-muted">{failure.message ?? NO_VALUE}</td>
                      <td className="break-all py-1.5 pl-2 font-mono text-xs text-muted">{failure.trace ?? NO_VALUE}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
          <p className="text-xs text-muted">
            Every call is one row in the AI usage log (Admin &gt; AI usage). A temporary failure is retried automatically every 15
            minutes until the response is rated; this list and the retry log above are the record of it.
          </p>
        </div>
      )}
    </Group>
  );
}

const CHECK_STAGES: Array<{ stage: PlacementLiveCheckStage; label: string; hint: string }> = [
  { stage: 'models', label: 'Check OpenCode', hint: 'Confirms the OpenCode row is active with a key, then makes one real GET /models call. Free; no completion and no tokens.' },
  { stage: 'writing', label: 'Check Writing rating', hint: 'One real Writing rating by DeepSeek V4.1 Flash at max reasoning on OpenCode (about 10 seconds).' },
  { stage: 'speaking', label: 'Check Speaking rating', hint: 'One real Speaking rating: MiMo listens to the sample clip, DeepSeek V4.1 Flash rates the report (about 20 seconds).' },
  { stage: 'second-rater', label: 'Check second rater', hint: 'One real Writing rating by the second rater (GLM-5.3 Flash by default) on its own, so it is proven before DeepSeek ever fails.' },
  { stage: 'audio', label: 'Check Speaking audio fallback', hint: 'One real Speaking rating by the paid audio-capable fallback (needs its key).' },
];

/** Comparison steps are named cmp_<task>_<model>_<effort>; show them as a readable line. */
function stepLabelFallback(name: string): string {
  if (!name.startsWith('cmp_')) return name;
  const [, task, model, effort] = name.split('_');
  return ['Compare', task, model, effort].filter(Boolean).join(' · ');
}

const CHECK_STEP_LABEL: Record<string, string> = {
  facade_models: 'OpenCode and its models',
  writing_rating: 'Writing rating (DeepSeek)',
  writing_second_rater_rating: 'Writing second rater (GLM)',
  speaking_rating: 'Speaking rating (MiMo listens, DeepSeek rates)',
  speaking_audio_fallback_rating: 'Speaking audio fallback',
  'opencode_audio_deepseek-v4.1-flash': 'Hears audio: DeepSeek V4.1 Flash',
  'opencode_audio_mimo-v2.6-flash': 'Hears audio: MiMo V2.6 Flash',
  'opencode_audio_mimo-v2.5': 'Hears audio: MiMo V2.5',
  'opencode_audio_glm-5.3-flash': 'Hears audio: GLM-5.3 Flash',
  'opencode_audio_fmt_glm-mp3-input_audio-max': 'GLM-5.3 Flash audio: mp3 input_audio, max effort',
  'opencode_audio_fmt_glm-wav-input_audio': 'GLM-5.3 Flash audio: wav input_audio',
  'opencode_audio_fmt_glm-mp3-audio_url': 'GLM-5.3 Flash audio: audio_url (data URL)',
  'opencode_audio_fmt_glm-zen-free-mp3': 'GLM-5.3 Flash audio: free Zen id (glm-5.3-flash-free)',
  'opencode_audio_fmt_mp3-input_audio-low': 'DeepSeek audio: mp3 input_audio, low effort',
  'opencode_audio_fmt_mp3-input_audio-max': 'DeepSeek audio: mp3 input_audio, max effort',
  'opencode_audio_fmt_wav-input_audio': 'DeepSeek audio: wav input_audio',
  'opencode_audio_fmt_mp3-audio_url': 'DeepSeek audio: audio_url (data URL)',
  'opencode_audio_fmt_mp3-file': 'DeepSeek audio: file part',
  'opencode_audio_fmt_zen-free-mp3': 'DeepSeek audio: free Zen id (deepseek-v4.1-flash-free)',
};

/**
 * On-demand check of the rating chain through the real provider (owner order 2026-10-21). Each button is an
 * explicit admin click that runs one stage; nothing here runs on a schedule. A failure is shown plainly.
 */
function RatingCheckGroup() {
  const [running, setRunning] = useState<PlacementLiveCheckStage | null>(null);
  const [steps, setSteps] = useState<Record<string, PlacementLiveCheckStep>>({});
  const [error, setError] = useState<string | null>(null);

  const run = useCallback(async (stage: PlacementLiveCheckStage) => {
    setRunning(stage);
    setError(null);
    try {
      const result = await runPlacementRatingLiveCheck(stage);
      setSteps((previous) => {
        const next = { ...previous };
        for (const step of result.steps) next[step.name] = step;
        return next;
      });
    } catch (err) {
      setError(readErrorMessage(err, 'The check could not be run.'));
    } finally {
      setRunning(null);
    }
  }, []);

  const shown = Object.values(steps);
  return (
    <Group title="Rating check (OpenCode: DeepSeek V4.1 Flash rates, MiMo listens)">
      <div className="space-y-2">
        <div className="flex flex-wrap gap-2">
          {CHECK_STAGES.map((item) => (
            <Button
              key={item.stage}
              variant="outline"
              size="sm"
              onClick={() => void run(item.stage)}
              disabled={running !== null}
              title={item.hint}
            >
              {running === item.stage ? 'Running…' : item.label}
            </Button>
          ))}
        </div>
        <p className="text-xs text-muted">
          Each button runs one real check through OpenCode when you press it (never on a schedule). Speaking rates one approved
          sample clip: MiMo listens and DeepSeek V4.1 Flash rates what it heard.
        </p>
        {error ? <InlineAlert variant="warning">{error}</InlineAlert> : null}
        {shown.length > 0 ? (
          <ul className="space-y-1.5">
            {shown.map((step) => (
              <li key={step.name} className="rounded-lg border border-border px-3 py-2">
                <div className="flex flex-wrap items-center gap-2">
                  <Badge variant={step.skipped ? 'slate' : step.passed ? 'success' : 'danger'}>
                    {step.skipped ? 'Skipped' : step.passed ? 'Passed' : 'Failed'}
                  </Badge>
                  <span className="text-sm font-medium text-navy">{CHECK_STEP_LABEL[step.name] ?? stepLabelFallback(step.name)}</span>
                  {step.seconds !== null ? <span className="text-xs text-muted">{step.seconds.toFixed(1)} s</span> : null}
                </div>
                {step.detail ? <p className="mt-1 break-words text-xs text-muted">{step.detail}</p> : null}
              </li>
            ))}
          </ul>
        ) : null}
      </div>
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

/** What an attempt moves for one skill: audio played to the candidate and data kept, from measured byte counts. */
function bytesLine(skill: PlacementOpsSkillCost): string {
  const parts: string[] = [];
  if (skill.meanDeliveredBytesPerAttempt !== null) parts.push(`${formatBytes(skill.meanDeliveredBytesPerAttempt)} audio played`);
  if (skill.meanStoredBytesPerAttempt !== null) parts.push(`${formatBytes(skill.meanStoredBytesPerAttempt)} stored`);
  return parts.length > 0 ? parts.join(' · ') : NO_VALUE;
}

const FIXED_BY_DESIGN: string[] = [
  'Listening, Reading and Language Systems are marked from the stored answer key: no AI call at all.',
  'Listening recordings and fixed Speaking prompts are made once. An attempt only plays the stored file: no speech generation per attempt.',
  'Speaking is assessed after submission from one stored recording, re-encoded to a small mono file. No live agent and no streaming.',
  'A submission is stored first and rated once. A retry or a status poll never rates a response that already has its rating; only a staff rescore rates again.',
  'A Writing text longer than the setting below is cut before it is sent, so one response cannot cost without limit.',
];

/**
 * The measured cost report (owner specification C-02): per-skill recurring cost, a complete attempt, what failures and
 * retries cost, a projection at 100 / 1,000 / 10,000 completed tests, stored and delivered bytes, and the budget controls.
 * Every figure is read from recorded provider calls and stored sessions; "not measured" is never shown as zero.
 */
function CostReportGroup({ report }: { report: PlacementOpsCostReport | null }) {
  return (
    <Group title="Measured cost report (last 30 days)">
      {!report ? (
        <Unreported />
      ) : (
        <div className="space-y-4">
          <InlineAlert variant={report.enoughData ? 'info' : 'warning'}>{report.note}</InlineAlert>
          {report.priceMissing ? (
            <InlineAlert variant="warning">
              Some calls recorded tokens but no cost, because the provider row has no price. Every cost below that includes
              them is a lower bound and is marked &quot;price missing&quot;; set the per-token price on the OpenCode row (Admin &gt;
              AI providers).
            </InlineAlert>
          ) : null}

          <div className="overflow-x-auto">
            <table className="w-full min-w-[980px] border-collapse text-sm">
              <caption className="sr-only">Recurring cost per skill</caption>
              <thead>
                <tr className="border-b border-border text-left text-xs text-muted">
                  <th scope="col" className="py-1.5 pr-3 font-medium">Skill</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">AI calls (failed)</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">Tokens in / out</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">Audio assessed</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">Spend</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">Mean per attempt</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">95th pct per attempt</th>
                  <th scope="col" className="px-2 py-1.5 text-right font-medium">Per successful assessment</th>
                  <th scope="col" className="py-1.5 pl-2 font-medium">Per attempt: audio and data</th>
                </tr>
              </thead>
              <tbody>
                {report.skills.map((skill) => {
                  const unpriced = (skill.unpricedCalls ?? 0) > 0;
                  return (
                    <tr key={skill.skill} className="border-b border-border align-top last:border-0">
                      <th scope="row" className="py-1.5 pr-3 text-left font-medium text-navy">
                        {skill.skill}
                        <span className="block text-xs font-normal text-muted">{skill.marking}</span>
                      </th>
                      {skill.aiMarked ? (
                        <>
                          <td className="px-2 py-1.5 text-right tabular-nums text-muted">
                            {formatInt(skill.aiCalls)} ({formatInt(skill.failedCalls)})
                          </td>
                          <td className="px-2 py-1.5 text-right tabular-nums text-muted">
                            {formatInt(skill.promptTokens)} / {formatInt(skill.completionTokens)}
                          </td>
                          <td className="px-2 py-1.5 text-right tabular-nums text-muted">
                            {skill.audioSeconds ? `${(skill.audioSeconds / 60).toFixed(1)} min` : NO_VALUE}
                          </td>
                          <td className="px-2 py-1.5 text-right tabular-nums text-muted">{formatCost(skill.spendUsd, unpriced)}</td>
                          <td className="px-2 py-1.5 text-right tabular-nums font-medium text-navy">{formatCost(skill.meanPerAttemptUsd, unpriced)}</td>
                          <td className="px-2 py-1.5 text-right tabular-nums text-muted">{formatCost(skill.p95PerAttemptUsd, unpriced)}</td>
                          <td className="px-2 py-1.5 text-right tabular-nums text-muted">
                            {formatCost(skill.costPerSuccessfulAssessmentUsd, unpriced)}
                            <span className="block text-xs">{formatInt(skill.successfulAssessments)} assessed</span>
                          </td>
                        </>
                      ) : (
                        <>
                          <td className="px-2 py-1.5 text-right text-muted">none</td>
                          <td className="px-2 py-1.5 text-right text-muted">{NO_VALUE}</td>
                          <td className="px-2 py-1.5 text-right text-muted">{NO_VALUE}</td>
                          <td className="px-2 py-1.5 text-right tabular-nums text-muted">$0</td>
                          <td className="px-2 py-1.5 text-right tabular-nums font-medium text-navy">$0</td>
                          <td className="px-2 py-1.5 text-right tabular-nums text-muted">$0</td>
                          <td className="px-2 py-1.5 text-right text-muted">{NO_VALUE}</td>
                        </>
                      )}
                      <td className="py-1.5 pl-2 text-xs text-muted">{bytesLine(skill)}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>

          {report.attempt ? (
            <div className="space-y-1">
              <p className="text-xs font-medium text-muted">
                A complete four-skill attempt ({formatInt(report.completedAttempts)} completed in {report.windowDays} days)
              </p>
              <dl className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
                <Stat label="Mean cost" value={formatCost(report.attempt.meanUsd, report.priceMissing)} />
                <Stat label="95th percentile" value={formatCost(report.attempt.p95Usd, report.priceMissing)} hint="With few attempts this is close to the highest" />
                <Stat label="Highest single attempt" value={formatCost(report.attempt.maxUsd, report.priceMissing)} />
                <Stat
                  label="Fully loaded mean"
                  value={formatCost(report.attempt.fullyLoadedMeanUsd, report.priceMissing)}
                  hint={`All placement spend (${formatUsd(report.attempt.spendUsd30d)}), including unfinished attempts, per completed one`}
                />
                <Stat
                  label="Data per attempt"
                  value={`${formatBytes(report.attempt.meanDeliveredBytes)} audio played · ${formatBytes(report.attempt.meanStoredBytes)} stored`}
                  hint="One play of each recording at its stored size; recordings and Writing text kept"
                />
              </dl>
            </div>
          ) : null}

          {report.failures ? (
            <div className="space-y-1">
              <p className="text-xs font-medium text-muted">Failures and retries</p>
              <dl className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
                <Stat
                  label="Failed calls"
                  value={`${formatInt(report.failures.failedCalls)} of ${formatInt(report.failures.totalCalls)} (${formatPercent(report.failures.failedSharePercent)})`}
                  tone={report.failures.failedCalls !== null && report.failures.failedCalls > 0 ? 'warn' : 'default'}
                />
                <Stat
                  label="Cost of failed calls"
                  value={formatCost(report.failures.failedCostUsd)}
                  hint={`Per failed call: ${formatCost(report.failures.costPerFailedCallUsd)}. A failed call is usually not billed.`}
                />
                <Stat
                  label="Follow-up calls"
                  value={`${formatInt(report.failures.followUpCalls)} · ${formatCost(report.failures.followUpCostUsd)}`}
                  hint={`Backup listener, second rater and quick retries. Per call: ${formatCost(report.failures.costPerFollowUpCallUsd)}`}
                />
                <Stat
                  label="Tasks that needed a retry"
                  value={`${formatInt(report.failures.tasksRetried)} of ${formatInt(report.failures.tasksRated)} (${formatPercent(report.failures.retriedTaskSharePercent)})`}
                  hint="Responses with at least one failed automatic attempt"
                />
                <Stat
                  label="Calls not tied to a task"
                  value={formatInt(report.failures.unattributedCalls)}
                  hint="Counted in the spend, but in no per-attempt figure"
                />
              </dl>
            </div>
          ) : null}

          {report.projections.length > 0 ? (
            <div className="space-y-1">
              <p className="text-xs font-medium text-muted">
                Projected cost of completed tests, from the measured figures above
                {report.enoughData ? '' : ` (indicative only: ${report.completedAttempts} of ${report.minAttempts} attempts needed)`}
              </p>
              <div className="overflow-x-auto">
                <table className="w-full min-w-[640px] border-collapse text-sm">
                  <caption className="sr-only">Projected cost at 100, 1,000 and 10,000 completed tests</caption>
                  <thead>
                    <tr className="border-b border-border text-left text-xs text-muted">
                      <th scope="col" className="py-1.5 pr-3 font-medium">Completed tests</th>
                      <th scope="col" className="px-2 py-1.5 text-right font-medium">At the mean</th>
                      <th scope="col" className="px-2 py-1.5 text-right font-medium">At the 95th percentile</th>
                      <th scope="col" className="px-2 py-1.5 text-right font-medium">Fully loaded</th>
                      <th scope="col" className="px-2 py-1.5 text-right font-medium">Audio played</th>
                      <th scope="col" className="py-1.5 pl-2 text-right font-medium">Data stored</th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.projections.map((projection) => (
                      <tr key={projection.completedTests} className="border-b border-border last:border-0">
                        <th scope="row" className="py-1.5 pr-3 text-left font-medium text-navy">{projection.completedTests.toLocaleString()}</th>
                        <td className="px-2 py-1.5 text-right tabular-nums text-muted">{formatCost(projection.atMeanUsd, report.priceMissing)}</td>
                        <td className="px-2 py-1.5 text-right tabular-nums text-muted">{formatCost(projection.atP95Usd, report.priceMissing)}</td>
                        <td className="px-2 py-1.5 text-right tabular-nums text-muted">{formatCost(projection.atFullyLoadedUsd, report.priceMissing)}</td>
                        <td className="px-2 py-1.5 text-right tabular-nums text-muted">{formatBytes(projection.deliveredBytes)}</td>
                        <td className="py-1.5 pl-2 text-right tabular-nums text-muted">{formatBytes(projection.storedBytes)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              <p className="text-xs text-muted">
                &quot;At the 95th percentile&quot; assumes every test costs as much as the 95th-percentile attempt, so it is a safe upper
                line, not an expectation. Provider prices and prompt changes move these figures: read them again after a change.
              </p>
            </div>
          ) : null}

          {report.audio ? (
            <div className="space-y-1">
              <p className="text-xs font-medium text-muted">Audio the platform keeps</p>
              <dl className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
                <Stat
                  label="Shipped recordings"
                  value={`${formatInt(report.audio.shippedAssets)} · ${formatBytes(report.audio.shippedBytes)}`}
                  hint="Listening clips and Speaking prompts made once"
                />
                <Stat
                  label="Accent variants"
                  value={`${formatInt(report.audio.variantsApproved)} approved · ${formatInt(report.audio.variantsPending)} waiting · ${formatInt(report.audio.variantsRejected)} rejected`}
                  hint={`${formatBytes(report.audio.variantBytes)} in the platform file storage`}
                />
              </dl>
              <p className="text-xs text-muted">
                What the one-time generation cost in voice-provider credits is not recorded per clip by the audio studio, so it is
                {' '}{NOT_MEASURED} here; read it from the voice provider&apos;s own usage page.
              </p>
            </div>
          ) : null}

          {report.budget ? (
            <div className="space-y-1">
              <p className="text-xs font-medium text-muted">Budget and abuse controls (edit in Admin &gt; Settings &gt; All backend tunables &gt; Placement)</p>
              <dl className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
                <Stat
                  label="Spend today (UTC)"
                  value={formatCost(report.budget.spendTodayUsd, report.priceMissing)}
                  hint={report.budget.spendAlertDayUsd ? `Alert line ${formatUsd(report.budget.spendAlertDayUsd)}` : 'No daily alert line set'}
                  tone={
                    report.budget.spendAlertDayUsd && report.budget.spendTodayUsd !== null && report.budget.spendTodayUsd >= report.budget.spendAlertDayUsd
                      ? 'warn'
                      : 'default'
                  }
                />
                <Stat
                  label="Spend this month (UTC)"
                  value={formatCost(report.budget.spendMonthUsd, report.priceMissing)}
                  hint={report.budget.spendAlertMonthUsd ? `Alert line ${formatUsd(report.budget.spendAlertMonthUsd)}` : 'No monthly alert line set'}
                  tone={
                    report.budget.spendAlertMonthUsd && report.budget.spendMonthUsd !== null && report.budget.spendMonthUsd >= report.budget.spendAlertMonthUsd
                      ? 'warn'
                      : 'default'
                  }
                />
                <Stat
                  label="Attempts started, last 24 hours"
                  value={`${formatInt(report.budget.startsLast24h)} by ${formatInt(report.budget.learnersStarting24h)} learner(s)`}
                  hint={`Most by one learner: ${formatInt(report.budget.maxStartsPerLearner24h)}`}
                />
                <Stat
                  label="Per-learner start limit"
                  value={report.budget.maxStartsPer24h ? `${formatInt(report.budget.maxStartsPer24h)} per 24 hours` : 'Unlimited'}
                  hint="Off until the owner approves a number"
                />
              </dl>
              <p className="text-xs text-muted">
                Spend lines only alert the admins: nothing is ever stopped, delayed or downgraded because of a spend figure.
              </p>
            </div>
          ) : null}

          <div className="space-y-1">
            <p className="text-xs font-medium text-muted">Cost levers already in place</p>
            <ul className="list-disc space-y-0.5 pl-5 text-xs text-muted">
              {FIXED_BY_DESIGN.map((line) => (
                <li key={line}>{line}</li>
              ))}
            </ul>
            {report.levers.length > 0 ? (
              <div className="overflow-x-auto">
                <table className="w-full min-w-[640px] border-collapse text-sm">
                  <caption className="sr-only">Settings that change what the placement test costs</caption>
                  <thead>
                    <tr className="border-b border-border text-left text-xs text-muted">
                      <th scope="col" className="py-1.5 pr-3 font-medium">Setting</th>
                      <th scope="col" className="px-2 py-1.5 font-medium">In force now</th>
                      <th scope="col" className="py-1.5 pl-2 font-medium">What it changes</th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.levers.map((lever) => (
                      <tr key={lever.key} className="border-b border-border align-top last:border-0">
                        <th scope="row" className="py-1.5 pr-3 text-left font-medium text-navy">
                          {lever.label}
                          <span className="block break-all font-mono text-xs font-normal text-muted">{lever.key}</span>
                        </th>
                        <td className="break-words px-2 py-1.5 tabular-nums text-muted">{lever.value}</td>
                        <td className="py-1.5 pl-2 text-xs text-muted">{lever.effect}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : null}
          </div>
        </div>
      )}
    </Group>
  );
}

export function PlacementOpsCard({
  reloadSignal = 0,
  onOpenSession,
}: {
  reloadSignal?: number;
  /** Opens a saved response in the viewer on the same page. */
  onOpenSession?: (sessionId: string) => void;
}) {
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
            completed attempt, the tracking of every AI call and the launch alert rules. The report is read-only; the
            rating check calls the AI provider only when you press one of its buttons.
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
            <ProcessingGroup processing={snapshot.processing} onOpenSession={onOpenSession} />
            <TrackingGroup tracking={snapshot.tracking} onOpenSession={onOpenSession} />
            <RatingCheckGroup />
            <TrafficGroup traffic={snapshot.traffic} />
            <CostGroup cost={snapshot.cost} />
            <CostReportGroup report={snapshot.costReport} />
          </>
        )}
      </CardContent>
    </Card>
  );
}
