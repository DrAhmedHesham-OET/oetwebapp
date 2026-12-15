'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { withSpendConfirmation } from '@/lib/api/ai-command-centre';
import { saveBlob } from '@/lib/api/aicc-library';
import { aiccPlaygroundApi, problemText, type PgBenchEstimate, type PgBenchRequest } from '@/lib/api/aicc-playground';
import { Notice, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useIsSuperAdmin, usd } from './shared';

const STATUS_TONE: Record<string, 'muted' | 'info' | 'success' | 'warning' | 'danger'> = {
  queued: 'muted',
  running: 'info',
  completed: 'success',
  stopped_budget: 'warning',
  failed: 'danger',
};

const pct = (v: number | null) => (v === null ? 'n/a' : `${v}%`);
const secs = (v: number | null) => (v === null ? 'n/a' : `${(v / 1000).toFixed(1)} s`);
const money = (v: number | null) => (v === null ? 'n/a' : usd(v));
const counts = (v: Record<string, number> | null) =>
  v && Object.keys(v).length > 0
    ? Object.entries(v)
        .map(([k, n]) => `${k} ${n}`)
        .join(', ')
    : 'None';

const EMPTY_FORM = {
  operation: 'letter_only',
  itemIds: '',
  repeats: 1,
  candidate: false,
  provider: '',
  model: '',
  lightRouting: false,
  disablePromptCache: false,
  label: '',
};

/** The on-demand cost benchmark (owner quality audit brief, 1 Dec 2026, section 09). A Super Admin picks one operation and stored inputs; the ai-worker runs each
 *  item the chosen number of times on the baseline (today's routing) and, optionally, on a candidate profile, and reports cost, latency, tokens, cache use and
 *  agreement from the ledger. Every run is a real paid call under the Command Centre's switches and dollar limits. Never scheduled. */
export default function CostBenchmarkCard() {
  const isSuper = useIsSuperAdmin();
  const catalogue = useAccData(() => aiccPlaygroundApi.benchmarkCatalogue());
  const list = useAccData(() => aiccPlaygroundApi.benchmarks(20));
  const [form, setForm] = useState(EMPTY_FORM);
  const [estimate, setEstimate] = useState<PgBenchEstimate | null>(null);
  const [busy, setBusy] = useState<'' | 'estimate' | 'start'>('');
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [openId, setOpenId] = useState<string | null>(null);

  const ops = catalogue.data?.operations ?? [];
  const op = ops.find((o) => o.code === form.operation);
  const ids = form.itemIds
    .split(/[\s,]+/)
    .map((s) => s.trim())
    .filter(Boolean);
  const isFull = form.operation === 'full_assessment';
  const maxItems = catalogue.data?.maxItems ?? 10;
  const maxRepeats = catalogue.data?.maxRepeats ?? 3;

  // Any change to the inputs drops the estimate, so a start always follows an estimate of exactly what will run.
  function update(patch: Partial<typeof EMPTY_FORM>) {
    setForm((f) => ({ ...f, ...patch }));
    setEstimate(null);
    setMessage(null);
  }

  function request(): PgBenchRequest {
    return {
      operation: form.operation,
      itemIds: ids,
      repeats: form.repeats,
      label: form.label.trim() || undefined,
      candidate:
        form.candidate && !isFull
          ? {
              provider: form.provider || undefined,
              model: form.model.trim() || undefined,
              lightRouting: form.lightRouting,
              disablePromptCache: form.disablePromptCache,
            }
          : null,
    };
  }

  const inputReason = !isSuper
    ? 'Only a Super Admin can estimate or run a benchmark.'
    : !op?.supported
      ? 'This operation cannot be benchmarked yet.'
      : ids.length === 0
        ? 'Enter at least one item id.'
        : ids.length > maxItems
          ? `At most ${maxItems} items.`
          : null;
  const startReason = inputReason ?? (estimate ? null : 'Get the estimate first.');

  async function getEstimate() {
    setBusy('estimate');
    setMessage(null);
    try {
      setEstimate(await aiccPlaygroundApi.benchmarkEstimate(request()));
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy('');
    }
  }

  async function start() {
    setBusy('start');
    setMessage(null);
    try {
      const row = await withSpendConfirmation((confirmSpend) => aiccPlaygroundApi.startBenchmark({ ...request(), confirmSpend }));
      if (row) {
        setMessage({ tone: 'ok', text: `Benchmark queued: ${row.runsPlanned} run(s). The ai-worker runs it; use Refresh to follow it.` });
        setEstimate(null);
        setOpenId(row.id);
        list.reload();
      }
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy('');
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Cost benchmark</CardTitle>
        <CardDescription>
          Runs stored inputs again on today&apos;s routing (baseline) and, if chosen, on a candidate profile, then compares cost, speed, tokens, cache use and
          agreement. Every run is a real paid call: it counts towards the daily and monthly dollar limits and stops cleanly when one is reached. It runs in the
          background worker, only when a Super Admin starts it.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        {catalogue.error ? <Notice tone="error">{catalogue.error}</Notice> : null}
        {!isSuper ? <p className="text-xs text-admin-fg-muted">Only a Super Admin can start a benchmark. Past benchmarks are listed below.</p> : null}

        {isSuper && catalogue.data ? (
          <div className="space-y-3">
            <div className="grid gap-3 md:grid-cols-2">
              <label className="text-xs font-medium text-admin-fg-muted">
                Operation
                <select className={`${fieldClass} mt-1`} value={form.operation} onChange={(e) => update({ operation: e.target.value })}>
                  {ops.map((o) => (
                    <option key={o.code} value={o.code} disabled={!o.supported}>
                      {o.label}
                      {o.supported ? '' : ' (not supported)'}
                    </option>
                  ))}
                </select>
              </label>
              <label className="text-xs font-medium text-admin-fg-muted">
                Name (optional)
                <input className={`${fieldClass} mt-1`} value={form.label} maxLength={120} onChange={(e) => update({ label: e.target.value })} />
              </label>
            </div>
            {op ? <p className="text-xs text-admin-fg-muted">{op.note}</p> : null}
            <ul className="space-y-0.5 text-xs text-admin-fg-muted">
              {ops
                .filter((o) => !o.supported)
                .map((o) => (
                  <li key={o.code}>
                    Not supported: {o.label}. {o.note}
                  </li>
                ))}
            </ul>

            <label className="block text-xs font-medium text-admin-fg-muted">
              Item ids (one per line or separated by commas; at most {maxItems})
              <textarea
                className={`${fieldClass} mt-1 font-mono`}
                rows={3}
                value={form.itemIds}
                placeholder={op?.itemHint ?? ''}
                onChange={(e) => update({ itemIds: e.target.value })}
              />
              {op ? <span className="mt-1 block font-normal">{op.itemHint}</span> : null}
            </label>

            <label className="block w-40 text-xs font-medium text-admin-fg-muted">
              Repeats of each item (1 to {maxRepeats})
              <input
                type="number"
                className={`${fieldClass} mt-1`}
                min={1}
                max={maxRepeats}
                value={form.repeats}
                onChange={(e) => update({ repeats: Math.min(maxRepeats, Math.max(1, Math.round(Number(e.target.value) || 1))) })}
              />
            </label>

            {isFull ? (
              <p className="text-xs text-admin-fg-muted">
                A full assessment runs on the AI Pipelines grading order, which this tool never changes, so it has no candidate profile: it measures cost and
                consistency between repeats only.
              </p>
            ) : (
              <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                <label className="flex items-center gap-2 text-xs font-medium text-admin-fg-default">
                  <input type="checkbox" checked={form.candidate} onChange={(e) => update({ candidate: e.target.checked })} />
                  Also run a candidate profile
                </label>
                {form.candidate ? (
                  <>
                    <div className="grid gap-3 md:grid-cols-2">
                      <label className="text-xs font-medium text-admin-fg-muted">
                        Provider
                        <select className={`${fieldClass} mt-1`} value={form.provider} onChange={(e) => update({ provider: e.target.value })}>
                          <option value="">same as baseline</option>
                          {catalogue.data.allowedProviders.map((p) => (
                            <option key={p} value={p}>
                              {p}
                            </option>
                          ))}
                        </select>
                      </label>
                      <label className="text-xs font-medium text-admin-fg-muted">
                        Model
                        <input className={`${fieldClass} mt-1`} value={form.model} maxLength={128} placeholder="same as baseline" onChange={(e) => update({ model: e.target.value })} />
                      </label>
                    </div>
                    <p className="text-xs text-admin-fg-muted">Give a provider and a model together, or neither. Only providers allowed for the Command Centre are listed.</p>
                    <label className="flex items-center gap-2 text-xs text-admin-fg-default">
                      <input type="checkbox" checked={form.lightRouting} onChange={(e) => update({ lightRouting: e.target.checked })} />
                      Use the light routing model where the step allows it
                    </label>
                    <label className="flex items-center gap-2 text-xs text-admin-fg-default">
                      <input type="checkbox" checked={form.disablePromptCache} onChange={(e) => update({ disablePromptCache: e.target.checked })} />
                      Send without the prompt-cache marker
                    </label>
                  </>
                ) : null}
              </div>
            )}

            <div className="flex flex-wrap items-center gap-2">
              <Button variant="outline" size="sm" loading={busy === 'estimate'} disabled={inputReason !== null || busy !== ''} onClick={() => void getEstimate()}>
                Estimate
              </Button>
              <Button variant="primary" size="sm" loading={busy === 'start'} disabled={startReason !== null || busy !== ''} onClick={() => void start()}>
                Start benchmark
              </Button>
            </div>
            {startReason ? <p className="text-xs text-admin-fg-muted">{startReason}</p> : null}

            {estimate ? (
              <div className="space-y-1 rounded-admin-lg border border-admin-border p-3">
                <p className="text-admin-fg-default">
                  {estimate.runs} run(s) ({estimate.items} item(s) x {estimate.repeats} repeat(s) x {estimate.profiles} profile(s)): about{' '}
                  <span className="font-semibold">{usd(estimate.totalUsd)}</span>, {usd(estimate.perRunUsd)} a run.
                </p>
                <p className="text-xs text-admin-fg-muted">{estimate.basis}</p>
                {estimate.blockMessage ? <Notice tone="info">{estimate.blockMessage}</Notice> : null}
                {estimate.notes.length > 0 ? (
                  <ul className="list-disc space-y-0.5 pl-5 text-xs text-admin-fg-muted">
                    {estimate.notes.map((n) => (
                      <li key={n}>{n}</li>
                    ))}
                  </ul>
                ) : null}
              </div>
            ) : null}
          </div>
        ) : null}
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

        <section className="space-y-2">
          <div className="flex flex-wrap items-center gap-2">
            <h3 className="text-sm font-semibold text-admin-fg-default">Past benchmarks</h3>
            <Button variant="outline" size="sm" loading={list.loading} onClick={() => list.reload()}>
              Refresh
            </Button>
          </div>
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          {list.data && list.data.items.length === 0 ? <p className="text-xs text-admin-fg-muted">No benchmark has been run yet.</p> : null}
          {list.data && list.data.items.length > 0 ? (
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Started</th>
                    <th className={thClass}>Operation</th>
                    <th className={thClass}>Status</th>
                    <th className={thClass}>Runs</th>
                    <th className={thClass}>Estimate</th>
                    <th className={thClass}>Cost so far</th>
                    <th className={thClass}>By</th>
                    <th className={thClass} />
                  </tr>
                </thead>
                <tbody>
                  {list.data.items.map((b) => (
                    <tr key={b.id}>
                      <td className={tdClass}>{formatTime(b.createdAt)}</td>
                      <td className={tdClass}>
                        {b.operation}
                        {b.label ? <span className="block text-xs text-admin-fg-muted">{b.label}</span> : null}
                      </td>
                      <td className={tdClass}>
                        <Badge variant={STATUS_TONE[b.status] ?? 'muted'}>{b.status.replace(/_/g, ' ')}</Badge>
                      </td>
                      <td className={tdClass}>
                        {b.runsDone} of {b.runsPlanned}
                      </td>
                      <td className={tdClass}>{usd(b.estimateTotalUsd)}</td>
                      <td className={tdClass}>{usd(b.costUsd)}</td>
                      <td className={tdClass}>{b.createdByName}</td>
                      <td className={tdClass}>
                        <Button variant="outline" size="sm" onClick={() => setOpenId(openId === b.id ? null : b.id)}>
                          {openId === b.id ? 'Hide' : 'Open'}
                        </Button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : null}
        </section>

        {openId ? <BenchmarkDetail id={openId} canExport={isSuper} /> : null}
      </CardContent>
    </Card>
  );
}

function BenchmarkDetail({ id, canExport }: { id: string; canExport: boolean }) {
  const { data, error, loading, reload } = useAccData(() => aiccPlaygroundApi.benchmark(id), id);
  const [exporting, setExporting] = useState(false);
  const [exportError, setExportError] = useState<string | null>(null);

  async function exportCsv() {
    setExporting(true);
    setExportError(null);
    try {
      saveBlob(await aiccPlaygroundApi.benchmarkCsv(id), `aicc-benchmark-${id}.csv`);
    } catch (e) {
      setExportError(problemText(e));
    } finally {
      setExporting(false);
    }
  }

  return (
    <section className="space-y-3 rounded-admin-lg border border-admin-border p-3">
      <div className="flex flex-wrap items-center gap-2">
        <h3 className="text-sm font-semibold text-admin-fg-default">Benchmark {id}</h3>
        <Button variant="outline" size="sm" loading={loading} onClick={() => reload()}>
          Refresh
        </Button>
        {canExport ? (
          <Button variant="outline" size="sm" loading={exporting} onClick={() => void exportCsv()}>
            Export CSV
          </Button>
        ) : (
          <span className="text-xs text-admin-fg-muted">Only a Super Admin can export a benchmark as a CSV file.</span>
        )}
      </div>
      {error ? <Notice tone="error">{error}</Notice> : null}
      {exportError ? <Notice tone="error">{exportError}</Notice> : null}
      {data ? (
        <>
          <div className="flex flex-wrap items-center gap-2 text-xs">
            <Badge variant={STATUS_TONE[data.status] ?? 'muted'}>{data.status.replace(/_/g, ' ')}</Badge>
            <span className="text-admin-fg-default">
              {data.operation}, {data.itemIds.length} item(s) x {data.repeats} repeat(s), {data.runs.length} of {data.runsPlanned} run(s) done. Estimate{' '}
              {usd(data.estimateTotalUsd)} ({data.estimateBasis}).
            </span>
          </div>
          <p className="text-xs text-admin-fg-muted">
            Started {formatTime(data.startedAt)}, finished {formatTime(data.finishedAt)}. Started by {data.createdByName}.
          </p>
          {data.error ? <Notice tone="error">{data.error}</Notice> : null}
          <ul className="space-y-0.5 text-xs text-admin-fg-muted">
            {data.profiles.map((p) => (
              <li key={p.name}>
                <span className="font-medium text-admin-fg-default">{p.label}</span>: {p.provider ?? 'routing provider'}, {p.model ?? 'routing model'}
                {p.lightRouting ? ', light routing' : ''}
                {p.disablePromptCache ? ', no prompt-cache marker' : ''}
              </li>
            ))}
          </ul>

          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Profile</th>
                  <th className={thClass}>Runs ok / failed</th>
                  <th className={thClass}>Calls</th>
                  <th className={thClass}>Total cost</th>
                  <th className={thClass}>Cost a run p50 / p95</th>
                  <th className={thClass}>Time p50 / p95</th>
                  <th className={thClass}>Tokens in / out</th>
                  <th className={thClass}>Cache read share</th>
                  <th className={thClass}>Failed calls / retries / fallbacks</th>
                  <th className={thClass}>Repeats agree (criteria / findings)</th>
                  <th className={thClass}>Validator findings</th>
                </tr>
              </thead>
              <tbody>
                {data.summary.profiles.map((s) => (
                  <tr key={s.profile}>
                    <td className={tdClass}>{s.profile}</td>
                    <td className={tdClass}>
                      {s.okRuns} / {s.failedRuns}
                    </td>
                    <td className={tdClass}>{s.calls}</td>
                    <td className={tdClass}>{usd(s.totalCostUsd)}</td>
                    <td className={tdClass}>
                      {money(s.runCostP50Usd)} / {money(s.runCostP95Usd)}
                    </td>
                    <td className={tdClass}>
                      {secs(s.latencyP50Ms)} / {secs(s.latencyP95Ms)}
                    </td>
                    <td className={tdClass}>
                      {s.inputTokens.toLocaleString()} / {s.outputTokens.toLocaleString()}
                    </td>
                    <td className={tdClass}>{pct(s.cacheReadSharePct)}</td>
                    <td className={tdClass}>
                      {s.failedCalls} / {s.retries} / {s.fallbacks}
                    </td>
                    <td className={tdClass}>
                      {pct(s.repeatCriterionAgreementPct)} / {pct(s.repeatFindingOverlapPct)}
                    </td>
                    <td className={tdClass}>{counts(s.validatorFindingsBySeverity)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {data.summary.profiles.length > 1 ? (
            <p className="text-admin-fg-default">
              Baseline and candidate agree on {pct(data.summary.crossCriterionAgreementPct)} of criteria and share {pct(data.summary.crossFindingOverlapPct)} of
              findings (same rule and quote).
            </p>
          ) : null}
          <p className="text-xs text-admin-fg-muted">{data.summary.qualityNote}</p>

          <details>
            <summary className="cursor-pointer text-xs font-medium text-admin-fg-default">Each run ({data.runs.length})</summary>
            <div className="mt-2 overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Profile</th>
                    <th className={thClass}>Item</th>
                    <th className={thClass}>Repeat</th>
                    <th className={thClass}>Outcome</th>
                    <th className={thClass}>Calls</th>
                    <th className={thClass}>Cost</th>
                    <th className={thClass}>Time</th>
                    <th className={thClass}>Draft</th>
                    <th className={thClass}>Error</th>
                  </tr>
                </thead>
                <tbody>
                  {data.runs.map((r) => (
                    <tr key={r.key}>
                      <td className={tdClass}>{r.profile}</td>
                      <td className={tdClass}>
                        {r.item}
                        <span className="block text-xs text-admin-fg-muted">{r.itemId}</span>
                      </td>
                      <td className={tdClass}>{r.repeat}</td>
                      <td className={tdClass}>{r.outcome}</td>
                      <td className={tdClass}>{r.calls}</td>
                      <td className={tdClass}>{usd(r.costUsd)}</td>
                      <td className={tdClass}>{secs(r.latencyMs)}</td>
                      <td className={tdClass}>{r.versionId ?? r.jobId ?? 'None'}</td>
                      <td className={tdClass}>{r.error ?? 'None'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </details>
        </>
      ) : null}
    </section>
  );
}
