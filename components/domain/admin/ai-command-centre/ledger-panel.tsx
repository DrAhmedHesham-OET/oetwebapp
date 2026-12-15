'use client';

import { Fragment, useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccLedgerCall, type AccLedgerRow } from '@/lib/api/ai-command-centre';
import { saveBlob } from '@/lib/api/aicc-library';
import CreditBalanceLine from './credit-balance-line';
import { Notice, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useIsSuperAdmin, usd } from './shared';

const GROUPS = ['provider', 'model', 'agent', 'asset', 'job', 'kind', 'user', 'reviewer', 'day', 'month'];
const RANGES = [
  { id: '1', label: 'Last 24 hours' },
  { id: '7', label: 'Last 7 days' },
  { id: '30', label: 'Last 30 days' },
  { id: 'month', label: 'This month' },
  { id: 'last_month', label: 'Last month' },
];

/** The start (and, for a finished month, the end) of a range. Months are UTC calendar months, like the server's day and month lines and the monthly spend limit. */
function rangeOf(id: string): { since: string; until?: string } {
  const now = new Date();
  const monthStart = Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), 1);
  if (id === 'month') return { since: new Date(monthStart).toISOString() };
  if (id === 'last_month') {
    // The server includes the end instant, so the last millisecond of the month is sent, not the first of the next.
    return { since: new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() - 1, 1)).toISOString(), until: new Date(monthStart - 1).toISOString() };
  }
  // Only the start is sent: the server uses its own clock for the end, so a browser clock that runs behind never hides the newest calls.
  return { since: new Date(now.getTime() - Number(id) * 24 * 3600 * 1000).toISOString() };
}

/** The figure the dollar limits add up: the provider's own charge where it reported one, otherwise the platform's estimate. */
const costOf = (r: AccLedgerRow) => r.costUsd ?? r.estimatedCostUsd;

interface Sum {
  key: string;
  calls: number;
  failures: number;
  costUsd: number;
  rows: AccLedgerRow[];
}

/** Adds the server's lines up under a coarser key (days into months, job steps into jobs) and keeps each group's own lines. */
function sumBy(rows: AccLedgerRow[], keyOf: (r: AccLedgerRow) => string): Sum[] {
  const out = new Map<string, Sum>();
  for (const r of rows) {
    const key = keyOf(r);
    const s = out.get(key) ?? { key, calls: 0, failures: 0, costUsd: 0, rows: [] };
    s.calls += r.calls;
    s.failures += r.failures;
    s.costUsd += costOf(r);
    s.rows.push(r);
    out.set(key, s);
  }
  return Array.from(out.values());
}

// The server's "job_step" line is "<job id> | <step number>. <step name>"; a call made outside a job has the job id "(none)".
const SPLIT = ' | ';
const NO_JOB = '(none)';
const jobOf = (r: AccLedgerRow) => (r.key.includes(SPLIT) ? r.key.slice(0, r.key.indexOf(SPLIT)) : r.key);
const stepOf = (r: AccLedgerRow) => (r.key.includes(SPLIT) ? r.key.slice(r.key.indexOf(SPLIT) + SPLIT.length) : r.key);

function TotalsTable({ title, rows }: { title: string; rows: Array<{ key: string; calls: number; failures: number; costUsd: number }> }) {
  return (
    <div className="min-w-[16rem] flex-1 overflow-x-auto">
      <table className={tableClass}>
        <thead>
          <tr>
            <th className={thClass}>{title}</th>
            <th className={thClass}>Calls</th>
            <th className={thClass}>Failed</th>
            <th className={thClass}>Cost</th>
          </tr>
        </thead>
        <tbody>
          {rows.length === 0 ? (
            <tr>
              <td className={tdClass} colSpan={4}>
                No calls in this range.
              </td>
            </tr>
          ) : null}
          {rows.map((r) => (
            <tr key={r.key}>
              <td className={tdClass}>{r.key}</td>
              <td className={tdClass}>{r.calls}</td>
              <td className={tdClass}>{r.failures}</td>
              <td className={tdClass}>{usd(r.costUsd)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

const CALLS_PAGE = 50;

type CallRow = AccLedgerCall;

/** One line per paid call of the range, newest first, a page at a time. The server has no operation or outcome filter yet, so those two filters narrow the
 *  loaded page only. */
function CallsTable({ range }: { range: string }) {
  const [page, setPage] = useState(0);
  const [operation, setOperation] = useState('');
  const [outcome, setOutcome] = useState('');
  const calls = useAccData(() => {
    const { since, until } = rangeOf(range);
    return aiCommandCentreApi.ledgerCalls({ from: since, to: until, skip: page * CALLS_PAGE, take: CALLS_PAGE });
  }, `calls|${range}|${page}`);

  const items = (calls.data?.items ?? []) as CallRow[];
  const operations = Array.from(new Set(items.map((c) => c.operation))).sort();
  const outcomes = Array.from(new Set(items.map((c) => c.outcome))).sort();
  const shown = items.filter((c) => (!operation || c.operation === operation) && (!outcome || c.outcome === outcome));
  const total = calls.data?.total ?? 0;
  const pages = Math.max(1, Math.ceil(total / CALLS_PAGE));

  return (
    <section className="space-y-2">
      <div className="flex flex-wrap items-center gap-2">
        <h3 className="text-sm font-semibold text-admin-fg-default">Each call</h3>
        <select aria-label="Operation" className={`${fieldClass} w-auto`} value={operation} onChange={(e) => setOperation(e.target.value)}>
          <option value="">every operation</option>
          {operations.map((o) => (
            <option key={o} value={o}>
              {o}
            </option>
          ))}
        </select>
        <select aria-label="Outcome" className={`${fieldClass} w-auto`} value={outcome} onChange={(e) => setOutcome(e.target.value)}>
          <option value="">every outcome</option>
          {outcomes.map((o) => (
            <option key={o} value={o}>
              {o}
            </option>
          ))}
        </select>
        <Button variant="outline" size="sm" disabled={page === 0 || calls.loading} onClick={() => setPage((p) => Math.max(0, p - 1))}>
          Newer
        </Button>
        <Button variant="outline" size="sm" disabled={page + 1 >= pages || calls.loading} onClick={() => setPage((p) => p + 1)}>
          Older
        </Button>
        <span className="text-xs text-admin-fg-muted">
          Page {page + 1} of {pages} ({total} call(s) in the range)
        </span>
      </div>
      <p className="text-xs text-admin-fg-muted">
        The operation and outcome filters narrow the {CALLS_PAGE} calls of this page only; use Newer and Older to see the rest, or the CSV export for the whole range.
      </p>
      {calls.error ? <Notice tone="error">{calls.error}</Notice> : null}
      {calls.loading && !calls.data ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
      {calls.data ? (
        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Time</th>
                <th className={thClass}>Operation</th>
                <th className={thClass}>Role</th>
                <th className={thClass}>Provider</th>
                <th className={thClass}>Model</th>
                <th className={thClass}>Tokens in / out / cached</th>
                <th className={thClass}>Cost</th>
                <th className={thClass}>Funding</th>
                <th className={thClass}>Outcome</th>
                <th className={thClass}>Failure reason</th>
                <th className={thClass}>Batch</th>
              </tr>
            </thead>
            <tbody>
              {shown.length === 0 ? (
                <tr>
                  <td className={tdClass} colSpan={11}>
                    {items.length === 0 ? 'No calls in this range.' : 'No call on this page matches the filters.'}
                  </td>
                </tr>
              ) : null}
              {shown.map((c) => (
                <tr key={c.id}>
                  <td className={tdClass}>{formatTime(c.createdAt)}</td>
                  <td className={tdClass}>
                    {c.operation}
                    {c.stepName ? <span className="block text-xs text-admin-fg-muted">{c.stepName}</span> : null}
                  </td>
                  <td className={tdClass}>{c.reviewerRole ?? 'None'}</td>
                  <td className={tdClass}>{c.provider}</td>
                  <td className={tdClass}>
                    {c.model ?? 'Not recorded'}
                    {c.fallbackServed ? <span className="block text-xs text-admin-fg-muted">fallback</span> : null}
                  </td>
                  <td className={tdClass}>
                    {c.inputTokens} / {c.outputTokens} / {c.cacheReadTokens}
                  </td>
                  <td className={tdClass}>
                    {usd(c.actualChargeUsd ?? c.estimatedCostUsd)}
                    <span className="block text-xs text-admin-fg-muted">{c.actualChargeUsd === null ? 'estimate' : 'provider charge'}</span>
                  </td>
                  <td className={tdClass}>{c.funding}</td>
                  <td className={tdClass}>{c.outcome}</td>
                  <td className={tdClass}>{c.failureReason ?? c.errorCode ?? (c.stopReason || 'None')}</td>
                  <td className={tdClass}>{c.batch ? (c.batchNote ? `yes (${c.batchNote})` : 'yes') : 'no'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : null}
    </section>
  );
}

/** One entry per paid call (generation, review, page read, rating, voice), with the totals an owner reconciles: by day, by month, by job and step, and the
 *  calls that belong to no job. Every figure is read from the ledger; opening this tab calls no model. */
export default function LedgerPanel() {
  const isSuper = useIsSuperAdmin();
  const [groupBy, setGroupBy] = useState('provider');
  const [range, setRange] = useState('7');
  const [exporting, setExporting] = useState(false);
  const [exportError, setExportError] = useState<string | null>(null);

  const breakdown = useAccData(() => aiCommandCentreApi.ledger({ groupBy, ...rangeOf(range) }), `${groupBy}|${range}`);
  const daily = useAccData(() => aiCommandCentreApi.ledger({ groupBy: 'day', ...rangeOf(range) }), `day|${range}`);
  const steps = useAccData(() => aiCommandCentreApi.ledger({ groupBy: 'job_step', ...rangeOf(range) }), `job_step|${range}`);

  const report = breakdown.data?.report;
  const days = daily.data?.report;
  const stepReport = steps.data?.report;

  const dayRows = (days?.rows ?? []).map((r) => ({ key: r.key, calls: r.calls, failures: r.failures, costUsd: costOf(r) }));
  const monthRows = sumBy(days?.rows ?? [], (r) => r.key.slice(0, 7));
  const byJob = sumBy(stepReport?.rows ?? [], jobOf);
  const jobs = byJob.filter((j) => j.key !== NO_JOB);
  const noJob = byJob.find((j) => j.key === NO_JOB);

  async function exportCsv() {
    setExporting(true);
    setExportError(null);
    try {
      const { since, until } = rangeOf(range);
      const blob = await aiCommandCentreApi.ledgerCsv({ from: since, to: until });
      saveBlob(blob, `aicc-ledger-${since.slice(0, 10)}-to-${(until ?? new Date().toISOString()).slice(0, 10)}.csv`);
    } catch (e) {
      setExportError(errorText(e));
    } finally {
      setExporting(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Usage ledger</CardTitle>
        <CardDescription>
          Cost is the provider&apos;s own charge where it reported one, otherwise the platform&apos;s estimate: the same figure the daily and monthly spend limits add up.
          Reconcile against each provider&apos;s own dashboard statement on the Operations tab; a chat or app subscription is never API usage. Days and months are UTC.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-5">
        <div className="flex flex-wrap items-center gap-2">
          <select aria-label="Range" className={`${fieldClass} w-auto`} value={range} onChange={(e) => setRange(e.target.value)}>
            {RANGES.map((r) => (
              <option key={r.id} value={r.id}>
                {r.label}
              </option>
            ))}
          </select>
          {isSuper ? (
            <Button variant="outline" size="sm" loading={exporting} onClick={() => void exportCsv()}>
              Export CSV
            </Button>
          ) : (
            <span className="text-xs text-admin-fg-muted">Only a Super Admin can export the calls as a CSV file.</span>
          )}
          {days ? (
            <span className="text-sm text-admin-fg-default">
              Total for this range: <span className="font-semibold">{usd(costOf(days.total))}</span> in {days.total.calls} call(s), {days.total.failures} failed.
            </span>
          ) : null}
        </div>
        <CreditBalanceLine />
        {isSuper ? (
          <p className="text-xs text-admin-fg-muted">
            The CSV has one line per call of the chosen range with every recorded field (job, step, review run, model, tokens, cost, billing account, funding source, outcome).
            It never contains a key.
          </p>
        ) : null}
        {exportError ? <Notice tone="error">{exportError}</Notice> : null}
        {daily.error ? <Notice tone="error">{daily.error}</Notice> : null}
        {days?.truncated || stepReport?.truncated || report?.truncated ? (
          <Notice tone="info">This range has more than 20,000 calls: the totals below cover the first 20,000 only. Choose a shorter range for complete totals.</Notice>
        ) : null}

        <section className="space-y-2">
          <h3 className="text-sm font-semibold text-admin-fg-default">Daily and monthly totals</h3>
          {daily.loading && !days ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
          {days ? (
            <div className="flex flex-wrap gap-6">
              <TotalsTable title="Day" rows={dayRows} />
              <TotalsTable title="Month" rows={monthRows} />
            </div>
          ) : null}
        </section>

        <section className="space-y-2">
          <h3 className="text-sm font-semibold text-admin-fg-default">Jobs and their steps</h3>
          {steps.error ? <Notice tone="error">{steps.error}</Notice> : null}
          {steps.loading && !stepReport ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
          {stepReport ? (
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Job / step</th>
                    <th className={thClass}>Calls</th>
                    <th className={thClass}>Failed</th>
                    <th className={thClass}>Cost</th>
                  </tr>
                </thead>
                <tbody>
                  {jobs.length === 0 ? (
                    <tr>
                      <td className={tdClass} colSpan={4}>
                        No job made a paid call in this range.
                      </td>
                    </tr>
                  ) : null}
                  {jobs.map((j) => (
                    <Fragment key={j.key}>
                      <tr className="font-semibold">
                        <td className={tdClass}>
                          Job <code className="text-xs">{j.key}</code>
                        </td>
                        <td className={tdClass}>{j.calls}</td>
                        <td className={tdClass}>{j.failures}</td>
                        <td className={tdClass}>{usd(j.costUsd)}</td>
                      </tr>
                      {j.rows.map((s) => (
                        <tr key={s.key}>
                          <td className={`${tdClass} pl-6 text-admin-fg-muted`}>{stepOf(s)}</td>
                          <td className={tdClass}>{s.calls}</td>
                          <td className={tdClass}>{s.failures}</td>
                          <td className={tdClass}>{usd(costOf(s))}</td>
                        </tr>
                      ))}
                    </Fragment>
                  ))}
                  <tr className="font-semibold">
                    <td className={tdClass}>Calls with no job</td>
                    <td className={tdClass}>{noJob?.calls ?? 0}</td>
                    <td className={tdClass}>{noJob?.failures ?? 0}</td>
                    <td className={tdClass}>{usd(noJob?.costUsd ?? 0)}</td>
                  </tr>
                  <tr className="font-semibold">
                    <td className={tdClass}>Total (jobs and calls with no job)</td>
                    <td className={tdClass}>{stepReport.total.calls}</td>
                    <td className={tdClass}>{stepReport.total.failures}</td>
                    <td className={tdClass}>{usd(costOf(stepReport.total))}</td>
                  </tr>
                </tbody>
              </table>
              <p className="mt-2 text-xs text-admin-fg-muted">
                Calls with no job are paid calls made outside a generation job: review runs, page reads of an uploaded letter or case notes, letter assessments, Playground
                runs, Knowledge document reads and voice previews. They are in the day and month totals but under no job line, which is why the job lines of a day add up to
                less than that day&apos;s total.
              </p>
            </div>
          ) : null}
        </section>

        <section className="space-y-2">
          <div className="flex flex-wrap items-center gap-2">
            <h3 className="text-sm font-semibold text-admin-fg-default">Breakdown</h3>
            <select aria-label="Group by" className={`${fieldClass} w-auto`} value={groupBy} onChange={(e) => setGroupBy(e.target.value)}>
              {(breakdown.data?.groupKeys ?? GROUPS).map((g) => (
                <option key={g} value={g}>
                  by {g.replace(/_/g, ' and ')}
                </option>
              ))}
            </select>
          </div>
          {breakdown.error ? <Notice tone="error">{breakdown.error}</Notice> : null}
          {breakdown.loading && !report ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
          {report ? (
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>{report.groupBy.replace(/_/g, ' and ')}</th>
                    <th className={thClass}>Calls</th>
                    <th className={thClass}>Input</th>
                    <th className={thClass}>Output</th>
                    <th className={thClass}>Cached</th>
                    <th className={thClass}>Audio s</th>
                    <th className={thClass}>Failed</th>
                    <th className={thClass}>Retries</th>
                    <th className={thClass}>Avg ms</th>
                    <th className={thClass}>Cost</th>
                    <th className={thClass}>Estimated</th>
                    <th className={thClass}>Provider charge</th>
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
                      <td className={tdClass}>{usd(costOf(r))}</td>
                      <td className={tdClass}>{usd(r.estimatedCostUsd)}</td>
                      <td className={tdClass}>{r.actualChargeUsd === null ? 'not reported' : usd(r.actualChargeUsd)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
              <p className="mt-2 text-xs text-admin-fg-muted">{report.reconciliationNote}</p>
            </div>
          ) : null}
        </section>

        <CallsTable key={range} range={range} />
      </CardContent>
    </Card>
  );
}
