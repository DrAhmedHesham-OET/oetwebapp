'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  aiccPlaygroundApi,
  problemText,
  type PgCase,
  type PgCatalogueModel,
  type PgEstimate,
  type PgFieldDef,
  type PgForecast,
  type PgMoneyLine,
  type PgProviderStatus,
} from '@/lib/api/aicc-playground';
import CostBenchmarkCard from './cost-benchmark-card';
import SpendAlertsCard from './spend-alerts-card';
import { Notice, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit, useIsSuperAdmin, usd } from './shared';

type Section = 'providers' | 'spend' | 'governance' | 'issues' | 'errors' | 'deferred';

const SECTIONS: Array<{ id: Section; label: string }> = [
  { id: 'providers', label: 'Providers and models' },
  { id: 'spend', label: 'Spend and reconciliation' },
  { id: 'governance', label: 'Governance records' },
  { id: 'issues', label: 'Candidate issues' },
  { id: 'errors', label: 'Errors and traces' },
  { id: 'deferred', label: 'Deferred features' },
];

type Msg = { tone: 'error' | 'ok'; text: string } | null;

function ageText(hours: number | null): string {
  if (hours === null) return 'never probed';
  if (hours < 1) return 'under an hour ago';
  if (hours < 48) return `${Math.round(hours)} h ago`;
  return `${Math.round(hours / 24)} days ago`;
}

function pct(value: number | null): string {
  return value === null ? 'n/a' : `${value > 0 ? '+' : ''}${value.toFixed(2)}%`;
}

// ── provider status board ──────────────────────────────────────────────────

function ProviderBoard() {
  const { data, error, loading, reload } = useAccData(() => aiccPlaygroundApi.providerBoard());
  const rows: PgProviderStatus[] = data?.items ?? [];

  return (
    <Card>
      <CardHeader>
        <CardTitle>Provider status board</CardTitle>
        <CardDescription>
          Every active provider row. Only whether a key exists is shown: keys never leave the server and are never displayed or returned. Probe and circuit information is read, not
          changed, here; run the capability probe and change keys on the AI providers page.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3">
        <Button variant="outline" size="sm" onClick={reload}>
          Refresh
        </Button>
        {error ? <Notice tone="error">{error}</Notice> : null}
        {loading && !data ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Provider</th>
                <th className={thClass}>Default model</th>
                <th className={thClass}>Key</th>
                <th className={thClass}>Command Centre</th>
                <th className={thClass}>Circuit</th>
                <th className={thClass}>Last probe</th>
                <th className={thClass}>Last connection test</th>
                <th className={thClass}>Last 24 h</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((p) => (
                <tr key={p.code}>
                  <td className={tdClass}>
                    {p.name}
                    <span className="block text-xs text-admin-fg-muted">
                      {p.code} / {p.dialect} / {p.category}
                    </span>
                  </td>
                  <td className={tdClass}>{p.defaultModel || '-'}</td>
                  <td className={tdClass}>
                    <Badge variant={p.keyPresent ? 'success' : 'warning'}>{p.keyPresent ? 'key stored' : 'no key'}</Badge>
                  </td>
                  <td className={tdClass}>
                    <Badge variant={p.usableByCommandCentre ? 'success' : p.allowedByCommandCentre ? 'warning' : 'muted'}>
                      {p.allowedByCommandCentre ? 'allowed' : 'not allowed'}
                    </Badge>
                    <span className="block text-xs text-admin-fg-muted">{p.usableNote}</span>
                  </td>
                  <td className={tdClass}>
                    {p.circuit === null ? (
                      <span className="text-xs text-admin-fg-muted">no failures recorded</span>
                    ) : p.circuit.alwaysOn ? (
                      <Badge variant="info">always on</Badge>
                    ) : (
                      <>
                        <Badge variant={p.circuit.state === 'closed' ? 'success' : p.circuit.state === 'half_open' ? 'warning' : 'danger'}>{p.circuit.state.replace(/_/g, ' ')}</Badge>
                        <span className="block text-xs text-admin-fg-muted">
                          {p.circuit.failureCount} failure{p.circuit.failureCount === 1 ? '' : 's'}
                          {p.circuit.lastFailureCode ? `, last ${p.circuit.lastFailureCode}` : ''}
                          {p.circuit.state === 'open' && p.circuit.openUntil ? `, open until ${formatTime(p.circuit.openUntil)}` : ''}
                        </span>
                      </>
                    )}
                  </td>
                  <td className={tdClass}>
                    {ageText(p.lastProbeAgeHours)}
                    <span className="block text-xs text-admin-fg-muted">{p.probedModels} model{p.probedModels === 1 ? '' : 's'} probed</span>
                  </td>
                  <td className={tdClass}>
                    {p.lastTestedAt ? formatTime(p.lastTestedAt) : 'never'}
                    {p.lastTestStatus ? <span className="block text-xs text-admin-fg-muted">{p.lastTestStatus}</span> : null}
                  </td>
                  <td className={tdClass}>
                    {p.calls24h} call{p.calls24h === 1 ? '' : 's'}
                    <span className="block text-xs text-admin-fg-muted">{p.failures24h} failed</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!loading && rows.length === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No active provider rows.</p> : null}
        </div>
      </CardContent>
    </Card>
  );
}

// ── model catalogue ────────────────────────────────────────────────────────

function capabilityBadges(m: PgCatalogueModel): string[] {
  if (!m.probed) return [];
  const flags: Array<[boolean, string]> = [
    [m.tools, 'tools'],
    [m.vision, 'vision'],
    [m.documents, 'documents'],
    [m.jsonMode, 'JSON mode'],
    [m.embeddings, 'embeddings'],
    [m.streaming, 'streaming'],
    [m.thinking, m.thinkingCanBeDisabled ? 'thinking' : 'thinking (always on)'],
  ];
  return flags.filter(([on]) => on).map(([, label]) => label);
}

function ModelCatalogue() {
  const { data, error, loading } = useAccData(() => aiccPlaygroundApi.modelCatalogue());

  return (
    <Card>
      <CardHeader>
        <CardTitle>Model catalogue</CardTitle>
        <CardDescription>
          What the live capability probe recorded for each model. A model that was never probed is shown as not live-probed: nothing is inferred from a vendor&apos;s documentation.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4">
        {error ? <Notice tone="error">{error}</Notice> : null}
        {loading && !data ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
        {(data?.items ?? []).map((p) => (
          <div key={p.code} className="space-y-1">
            <p className="text-sm font-semibold text-admin-fg-default">
              {p.name} <span className="font-normal text-admin-fg-muted">({p.code})</span> <Badge variant={p.allowedByCommandCentre ? 'success' : 'muted'}>{p.allowedByCommandCentre ? 'allowed' : 'not allowed'}</Badge>{' '}
              <Badge variant={p.keyPresent ? 'success' : 'warning'}>{p.keyPresent ? 'key stored' : 'no key'}</Badge>
            </p>
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Model</th>
                    <th className={thClass}>Probe</th>
                    <th className={thClass}>Capabilities</th>
                    <th className={thClass}>Reasoning efforts</th>
                    <th className={thClass}>Limits</th>
                    <th className={thClass}>Probed</th>
                  </tr>
                </thead>
                <tbody>
                  {p.models.map((m) => (
                    <tr key={m.model}>
                      <td className={tdClass}>
                        {m.model}
                        {m.isDefaultModel ? <span className="block text-xs text-admin-fg-muted">default model</span> : null}
                      </td>
                      <td className={tdClass}>
                        <Badge variant={m.probed ? 'success' : 'warning'}>{m.probed ? m.probeStatus : 'not live-probed'}</Badge>
                        {m.probeDetail ? <span className="block text-xs text-admin-fg-muted">{m.probeDetail}</span> : null}
                      </td>
                      <td className={tdClass}>
                        <div className="flex flex-wrap gap-1">
                          {capabilityBadges(m).map((c) => (
                            <Badge key={c} variant="muted">
                              {c}
                            </Badge>
                          ))}
                          {m.probed && capabilityBadges(m).length === 0 ? <span className="text-xs text-admin-fg-muted">none recorded</span> : null}
                          {!m.probed ? <span className="text-xs text-admin-fg-muted">unknown</span> : null}
                        </div>
                      </td>
                      <td className={tdClass}>{m.efforts.length > 0 ? m.efforts.join(', ') : '-'}</td>
                      <td className={tdClass}>
                        <span className="text-xs">
                          {m.maxTokensCeiling > 0 ? `max output ${m.maxTokensCeiling.toLocaleString()}` : 'output limit unknown'}
                          {m.contextTokens > 0 ? `, context ${m.contextTokens.toLocaleString()}` : ''}
                        </span>
                      </td>
                      <td className={tdClass}>{m.probedAt ? formatTime(m.probedAt) : '-'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
              {p.models.length === 0 ? <p className="py-2 text-xs text-admin-fg-muted">No model is recorded for this provider.</p> : null}
            </div>
          </div>
        ))}
        {!loading && (data?.items.length ?? 0) === 0 ? <p className="text-sm text-admin-fg-muted">No active text providers.</p> : null}
      </CardContent>
    </Card>
  );
}

// ── batch estimator ────────────────────────────────────────────────────────

function Estimator() {
  const [kind, setKind] = useState('generation');
  const [count, setCount] = useState('100');
  const [provider, setProvider] = useState('');
  const [model, setModel] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<Msg>(null);
  const [result, setResult] = useState<PgEstimate | null>(null);

  async function run() {
    setBusy(true);
    setMessage(null);
    setResult(null);
    try {
      setResult(await aiccPlaygroundApi.estimate({ kind, count: Number(count), provider: provider.trim() || undefined, model: model.trim() || undefined }));
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Batch estimate</CardTitle>
        <CardDescription>
          Before you start a batch: the number of calls times the average cost of the most recent successful calls of that kind in the usage ledger. It is an estimate, never a quote,
          and it reads the ledger only.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3">
        <div className="grid gap-3 md:grid-cols-4">
          <label className="text-xs font-medium text-admin-fg-muted">
            Kind of call
            <select className={`${fieldClass} mt-1`} value={kind} onChange={(e) => setKind(e.target.value)}>
              <option value="generation">Generation</option>
              <option value="review">Review</option>
              <option value="simulation">Simulation</option>
            </select>
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Number of calls
            <input className={`${fieldClass} mt-1`} inputMode="numeric" value={count} onChange={(e) => setCount(e.target.value)} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Provider (optional)
            <input className={`${fieldClass} mt-1`} value={provider} maxLength={64} onChange={(e) => setProvider(e.target.value)} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Model (optional)
            <input className={`${fieldClass} mt-1`} value={model} maxLength={128} onChange={(e) => setModel(e.target.value)} />
          </label>
        </div>
        <Button size="sm" disabled={busy || !/^\d+$/.test(count) || Number(count) < 1} onClick={() => void run()}>
          Estimate
        </Button>
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {result ? (
          <div className="space-y-1 text-sm text-admin-fg-default">
            <p>{result.label}</p>
            {result.estimateUsd !== null ? (
              <p>
                About <span className="font-semibold">{usd(result.estimateUsd)}</span> for {result.calls.toLocaleString()} calls (average {usd(result.averageCostUsd)} over {result.sampleSize} recent calls).
                {result.remainingTodayUsd !== null
                  ? ` ${usd(result.remainingTodayUsd)} is left of today's limit${result.exceedsRemaining ? ': this batch would pass it.' : '.'}`
                  : ' No daily limit is set.'}
              </p>
            ) : null}
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}

// ── period totals, who pays, efficiency ────────────────────────────────────

const DAY = /^\d{4}-\d{2}-\d{2}$/;
const isoDay = (d: Date) => d.toISOString().slice(0, 10);

/** This UTC month so far, or the whole previous UTC month: the same months the monthly spend limit counts. */
function monthPeriod(previous: boolean): { from: string; to: string } {
  const now = new Date();
  const y = now.getUTCFullYear();
  const m = now.getUTCMonth();
  return previous ? { from: isoDay(new Date(Date.UTC(y, m - 1, 1))), to: isoDay(new Date(Date.UTC(y, m, 0))) } : { from: isoDay(new Date(Date.UTC(y, m, 1))), to: isoDay(now) };
}

function MoneyLines({ title, lines }: { title: string; lines: PgMoneyLine[] }) {
  return (
    <div className="min-w-[18rem] flex-1 overflow-x-auto">
      <table className={tableClass}>
        <thead>
          <tr>
            <th className={thClass}>{title}</th>
            <th className={thClass}>Calls</th>
            <th className={thClass}>Cost</th>
            <th className={thClass}>Estimated</th>
            <th className={thClass}>Provider charge</th>
          </tr>
        </thead>
        <tbody>
          {lines.map((l) => (
            <tr key={l.key}>
              <td className={tdClass}>{l.key}</td>
              <td className={tdClass}>{l.calls}</td>
              <td className={tdClass}>{usd(l.ledgerUsd)}</td>
              <td className={tdClass}>{usd(l.estimatedUsd)}</td>
              <td className={tdClass}>{l.actualUsd === null ? 'not reported' : usd(l.actualUsd)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** The monthly forecast: the volumes set on Admin > Settings (aicc.forecast.*) times the mean and the p95 cost per unit measured in the period shown. A
 *  forecast only: it never limits or stops anything. */
function ForecastTable({ forecast }: { forecast: PgForecast }) {
  const money = (v: number | null) => (v === null ? 'not measured' : usd(v));
  return (
    <section className="space-y-2">
      <h3 className="text-sm font-semibold text-admin-fg-default">Monthly forecast</h3>
      <div className="overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>Operation</th>
              <th className={thClass}>Volume a month</th>
              <th className={thClass}>Measured in period</th>
              <th className={thClass}>Mean each</th>
              <th className={thClass}>p95 each</th>
              <th className={thClass}>Forecast (mean)</th>
              <th className={thClass}>Forecast (p95)</th>
            </tr>
          </thead>
          <tbody>
            {forecast.lines.map((l) => (
              <tr key={l.operation}>
                <td className={tdClass}>
                  {l.label}
                  <span className="block text-xs text-admin-fg-muted">{l.tunableKey}</span>
                </td>
                <td className={tdClass}>{l.monthlyVolume.toLocaleString()}</td>
                <td className={tdClass}>{l.measured}</td>
                <td className={tdClass}>{money(l.meanUsd)}</td>
                <td className={tdClass}>{money(l.p95Usd)}</td>
                <td className={tdClass}>{l.monthlyVolume === 0 ? '-' : money(l.forecastMeanUsd)}</td>
                <td className={tdClass}>{l.monthlyVolume === 0 ? '-' : money(l.forecastP95Usd)}</td>
              </tr>
            ))}
            <tr className="font-semibold">
              <td className={tdClass} colSpan={5}>
                Forecast total
              </td>
              <td className={tdClass}>{usd(forecast.totalMeanUsd)}</td>
              <td className={tdClass}>{usd(forecast.totalP95Usd)}</td>
            </tr>
          </tbody>
        </table>
      </div>
      <div className="flex flex-wrap items-center gap-2 text-xs">
        {forecast.monthlyCapUsd > 0 ? (
          <Badge variant={forecast.totalP95Usd > forecast.monthlyCapUsd ? 'danger' : forecast.totalMeanUsd > forecast.monthlyCapUsd ? 'warning' : 'success'}>
            monthly limit {usd(forecast.monthlyCapUsd)}
          </Badge>
        ) : (
          <Badge variant="warning">no monthly limit set</Badge>
        )}
        {forecast.incomplete ? (
          <>
            <Badge variant="warning">incomplete</Badge>
            <span className="text-admin-fg-default">An operation with a volume has nothing measured in this period, so the total leaves it out.</span>
          </>
        ) : null}
      </div>
      <p className="text-xs text-admin-fg-muted">{forecast.note}</p>
    </section>
  );
}

/** One chosen period: ledger totals against the statement figure typed for the same dates, the totals by funding source and billing account, the calls under no
 *  job, the plain statement of what the platform can and cannot know about who pays, and the read-only efficiency figures. Reads the ledger only; calls no model. */
function PeriodReport() {
  const [draft, setDraft] = useState(() => ({ provider: '', ...monthPeriod(false) }));
  const [shown, setShown] = useState(draft);
  const { data, error, loading } = useAccData(
    () => aiccPlaygroundApi.reconciliationPeriod({ provider: shown.provider.trim() || undefined, from: shown.from.trim(), to: shown.to.trim() }),
    `${shown.provider}|${shown.from}|${shown.to}`,
  );
  const e = data?.efficiency;

  function showMonth(previous: boolean) {
    const next = { provider: draft.provider, ...monthPeriod(previous) };
    setDraft(next);
    setShown(next);
  }

  return (
    <>
      <Card>
        <CardHeader>
          <CardTitle>Period totals and who pays</CardTitle>
          <CardDescription>
            The ledger totals of one period, the provider statement figure typed for exactly the same dates, and what the platform can and cannot know about the account
            that pays. Everything here is read from the ledger: opening it calls no model.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <div className="flex flex-wrap items-end gap-2">
            <Button size="sm" variant="outline" onClick={() => showMonth(false)}>
              This month
            </Button>
            <Button size="sm" variant="outline" onClick={() => showMonth(true)}>
              Last month
            </Button>
            <label className="text-xs font-medium text-admin-fg-muted">
              First date (UTC, yyyy-mm-dd)
              <input className={`${fieldClass} mt-1`} value={draft.from} maxLength={10} onChange={(ev) => setDraft({ ...draft, from: ev.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Last date (UTC, yyyy-mm-dd)
              <input className={`${fieldClass} mt-1`} value={draft.to} maxLength={10} onChange={(ev) => setDraft({ ...draft, to: ev.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Provider code (optional)
              <input className={`${fieldClass} mt-1`} placeholder="all providers" value={draft.provider} maxLength={64} onChange={(ev) => setDraft({ ...draft, provider: ev.target.value })} />
            </label>
            <Button size="sm" disabled={!DAY.test(draft.from.trim()) || !DAY.test(draft.to.trim())} onClick={() => setShown(draft)}>
              Show period
            </Button>
          </div>
          {error ? <Notice tone="error">{error}</Notice> : null}
          {loading && !data ? <p className="text-admin-fg-muted">Loading...</p> : null}
          {data ? (
            <>
              <p className="text-admin-fg-default">
                {data.periodFrom} to {data.periodTo} (UTC), {data.provider ?? 'all providers'}: <span className="font-semibold">{usd(data.ledgerUsd)}</span> in {data.calls} call(s).
                <span className="block text-xs text-admin-fg-muted">
                  Platform estimate {usd(data.ledgerEstimatedUsd)}; charge reported by providers {data.ledgerActualUsd === null ? 'none' : usd(data.ledgerActualUsd)}. The total
                  counts the provider&apos;s charge where it reported one, otherwise the estimate.
                </span>
              </p>
              <div className="flex flex-wrap items-center gap-2">
                <Badge variant="muted">tolerance {data.tolerancePct}%</Badge>
                {data.statementUsd !== null ? (
                  <>
                    <Badge variant="info">statement {usd(data.statementUsd)}</Badge>
                    <Badge variant="muted">ledger, same provider(s) {usd(data.statementLedgerUsd)}</Badge>
                    <Badge variant={data.flagged ? 'danger' : 'success'}>
                      difference {(data.diffUsd ?? 0) < 0 ? '-' : '+'}
                      {usd(Math.abs(data.diffUsd ?? 0))} ({pct(data.diffPct)})
                    </Badge>
                  </>
                ) : (
                  <Badge variant="warning">no statement figure for these dates</Badge>
                )}
              </div>
              <p className="text-xs text-admin-fg-muted">{data.statementNote}</p>
              <div className="flex flex-wrap gap-6">
                <MoneyLines title="Funding source (as the platform reads it)" lines={data.byFunding} />
                <MoneyLines title="Billing account (row code and key fingerprint)" lines={data.byAccount} />
              </div>
              <p className="text-admin-fg-default">
                Calls with no job: <span className="font-semibold">{usd(data.noJobUsd)}</span> in {data.noJobCalls} call(s).
                <span className="block text-xs text-admin-fg-muted">{data.noJobNote}</span>
              </p>
              <Notice tone="info">{data.billingNote}</Notice>
              {data.truncated ? (
                <p className="text-xs text-admin-fg-muted">This period has more than 100,000 calls; the oldest are not counted. Choose a shorter period for complete totals.</p>
              ) : null}
            </>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Efficiency</CardTitle>
          <CardDescription>Read-only figures for the period shown above. {e?.note}</CardDescription>
        </CardHeader>
        <CardContent className="space-y-4">
          {e ? (
            <dl className="grid gap-3 text-sm md:grid-cols-3">
              <div>
                <dt className="text-xs font-medium text-admin-fg-muted">Prompt cache: share of input read from cache</dt>
                <dd className="text-admin-fg-default">
                  {e.cacheReadSharePct === null ? 'n/a' : `${e.cacheReadSharePct}%`}
                  <span className="block text-xs text-admin-fg-muted">
                    {e.cacheReadTokens.toLocaleString()} read from cache, {e.cacheWriteTokens.toLocaleString()} written to cache, {e.inputTokens.toLocaleString()} other input tokens
                  </span>
                </dd>
              </div>
              <div>
                <dt className="text-xs font-medium text-admin-fg-muted">Average cost of a generation job</dt>
                <dd className="text-admin-fg-default">
                  {e.averageCostPerGenerationJobUsd === null ? 'n/a' : usd(e.averageCostPerGenerationJobUsd)}
                  <span className="block text-xs text-admin-fg-muted">{e.generationJobs} job(s) with a paid call</span>
                </dd>
              </div>
              <div>
                <dt className="text-xs font-medium text-admin-fg-muted">Average cost of a review run</dt>
                <dd className="text-admin-fg-default">
                  {e.averageCostPerReviewRunUsd === null ? 'n/a' : usd(e.averageCostPerReviewRunUsd)}
                  <span className="block text-xs text-admin-fg-muted">{e.reviewRuns} review run(s)</span>
                </dd>
              </div>
              <div>
                <dt className="text-xs font-medium text-admin-fg-muted">Average cost of a letter assessment</dt>
                <dd className="text-admin-fg-default">
                  {e.averageCostPerAssessmentUsd === null ? 'n/a' : usd(e.averageCostPerAssessmentUsd)}
                  <span className="block text-xs text-admin-fg-muted">{e.assessments} assessment(s)</span>
                </dd>
              </div>
              <div>
                <dt className="text-xs font-medium text-admin-fg-muted">Retries</dt>
                <dd className="text-admin-fg-default">{e.retries}</dd>
              </div>
              <div>
                <dt className="text-xs font-medium text-admin-fg-muted">Failed calls</dt>
                <dd className="text-admin-fg-default">
                  {e.failedCalls}
                  <span className="block text-xs text-admin-fg-muted">{usd(e.failedCallSpendUsd)} recorded against them</span>
                </dd>
              </div>
            </dl>
          ) : (
            <p className="text-sm text-admin-fg-muted">Shown once the period above has loaded.</p>
          )}
          {e?.forecast ? <ForecastTable forecast={e.forecast} /> : null}
        </CardContent>
      </Card>
    </>
  );
}

// ── reconciliation ─────────────────────────────────────────────────────────

function Reconciliation() {
  const isSuperAdmin = useIsSuperAdmin();
  const [days, setDays] = useState(14);
  const { data, error, loading, reload } = useAccData(() => aiccPlaygroundApi.reconciliation({ days, take: 100 }), String(days));
  const [form, setForm] = useState({ provider: '', periodFrom: '', periodTo: '', statementUsd: '', source: '', explanation: '' });
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<Msg>(null);
  const [explainId, setExplainId] = useState<string | null>(null);
  const [explainText, setExplainText] = useState('');

  async function act(fn: () => Promise<unknown>, done: string) {
    setBusy(true);
    setMessage(null);
    try {
      await fn();
      setMessage({ tone: 'ok', text: done });
      reload();
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy(false);
    }
  }

  const amount = Number(form.statementUsd);
  const formReady = form.provider.trim() !== '' && form.periodFrom !== '' && form.periodTo !== '' && form.statementUsd.trim() !== '' && Number.isFinite(amount) && amount >= 0;

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Provider billing reconciliation</CardTitle>
          <CardDescription>{data?.method ?? 'Compare the Command Centre ledger with each provider\'s own dashboard statement.'}</CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <div className="flex flex-wrap items-center gap-2">
            <label className="text-xs font-medium text-admin-fg-muted" htmlFor="acc-recon-days">
              Days of ledger shown
            </label>
            <select id="acc-recon-days" className={`${fieldClass} w-auto`} value={days} onChange={(e) => setDays(Number(e.target.value))}>
              {[7, 14, 30, 60].map((d) => (
                <option key={d} value={d}>
                  Last {d} days
                </option>
              ))}
            </select>
            {data ? <Badge variant="muted">tolerance {data.tolerancePct}%</Badge> : null}
          </div>
          {error ? <Notice tone="error">{error}</Notice> : null}
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          {loading && !data ? <p className="text-admin-fg-muted">Loading...</p> : null}
          {data?.truncated ? <p className="text-xs text-admin-fg-muted">The ledger range was too large to read completely; the oldest days may be incomplete.</p> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Day (UTC)</th>
                  <th className={thClass}>Provider</th>
                  <th className={thClass}>Calls</th>
                  <th className={thClass}>Ledger estimated</th>
                  <th className={thClass}>Ledger actual</th>
                  <th className={thClass}>Provider statement</th>
                  <th className={thClass}>Difference</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(data?.days ?? []).map((d) => (
                  <tr key={`${d.day}|${d.provider}`}>
                    <td className={tdClass}>{d.day}</td>
                    <td className={tdClass}>{d.provider}</td>
                    <td className={tdClass}>
                      {d.calls}
                      {d.failures > 0 ? <span className="block text-xs text-admin-fg-muted">{d.failures} failed</span> : null}
                    </td>
                    <td className={tdClass}>{usd(d.ledgerEstimatedUsd)}</td>
                    <td className={tdClass}>{d.ledgerActualUsd === null ? 'not reported' : usd(d.ledgerActualUsd)}</td>
                    <td className={tdClass}>{d.statementUsd === null ? 'not entered' : usd(d.statementUsd)}</td>
                    <td className={tdClass}>
                      {d.diffPct === null ? '-' : <Badge variant={d.flagged ? 'danger' : 'success'}>{pct(d.diffPct)}</Badge>}
                      {d.flagged && d.explanation ? <span className="block text-xs text-admin-fg-muted">{d.explanation}</span> : null}
                    </td>
                    <td className={tdClass}>
                      {isSuperAdmin && d.statementUsd === null ? (
                        <Button variant="ghost" size="sm" onClick={() => setForm((f) => ({ ...f, provider: d.provider, periodFrom: d.day, periodTo: d.day }))}>
                          Enter statement
                        </Button>
                      ) : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!loading && (data?.days.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No Command Centre calls in this range.</p> : null}
          </div>
        </CardContent>
      </Card>

      {isSuperAdmin ? (
        <Card>
          <CardHeader>
            <CardTitle>Enter a provider statement figure</CardTitle>
            <CardDescription>
              Read the cost for the same UTC dates off the provider&apos;s own dashboard or invoice. One day gives a daily comparison. A chat or app subscription is never API usage, so enter
              API billing only.
            </CardDescription>
          </CardHeader>
          <CardContent className="grid gap-3 md:grid-cols-3">
            <label className="text-xs font-medium text-admin-fg-muted">
              Provider code
              <input className={`${fieldClass} mt-1`} value={form.provider} maxLength={64} onChange={(e) => setForm({ ...form, provider: e.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              First date (yyyy-mm-dd)
              <input className={`${fieldClass} mt-1`} placeholder="2026-11-12" value={form.periodFrom} maxLength={10} onChange={(e) => setForm({ ...form, periodFrom: e.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Last date (yyyy-mm-dd)
              <input className={`${fieldClass} mt-1`} placeholder="2026-11-12" value={form.periodTo} maxLength={10} onChange={(e) => setForm({ ...form, periodTo: e.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Statement amount (US dollars)
              <input className={`${fieldClass} mt-1`} inputMode="decimal" value={form.statementUsd} onChange={(e) => setForm({ ...form, statementUsd: e.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
              Where the figure came from (optional)
              <input className={`${fieldClass} mt-1`} value={form.source} maxLength={200} onChange={(e) => setForm({ ...form, source: e.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted md:col-span-3">
              Explanation of any difference (optional now; required once a difference above the tolerance is flagged)
              <textarea className={`${fieldClass} mt-1`} rows={2} value={form.explanation} maxLength={1000} onChange={(e) => setForm({ ...form, explanation: e.target.value })} />
            </label>
            <div className="md:col-span-3">
              <Button
                size="sm"
                disabled={busy || !formReady}
                onClick={() =>
                  void act(
                    () =>
                      aiccPlaygroundApi.addStatement({
                        provider: form.provider.trim(),
                        periodFrom: form.periodFrom.trim(),
                        periodTo: form.periodTo.trim(),
                        statementUsd: amount,
                        source: form.source.trim() || undefined,
                        explanation: form.explanation.trim() || undefined,
                      }),
                    'Statement figure recorded.',
                  )
                }
              >
                Record statement figure
              </Button>
            </div>
          </CardContent>
        </Card>
      ) : null}

      <Card>
        <CardHeader>
          <CardTitle>Statements and differences</CardTitle>
          <CardDescription>A difference above the tolerance is flagged and needs a written explanation (for example calls made outside the Command Centre on the same key, a price change or late provider reporting).</CardDescription>
        </CardHeader>
        <CardContent className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Provider and period</th>
                <th className={thClass}>Statement</th>
                <th className={thClass}>Ledger</th>
                <th className={thClass}>Difference</th>
                <th className={thClass}>Status</th>
                <th className={thClass}>Explanation</th>
              </tr>
            </thead>
            <tbody>
              {(data?.statements ?? []).map((s) => (
                <tr key={s.id}>
                  <td className={tdClass}>
                    {s.provider}
                    <span className="block text-xs text-admin-fg-muted">
                      {s.periodFrom === s.periodTo ? s.periodFrom : `${s.periodFrom} to ${s.periodTo}`}
                      {s.source ? `, ${s.source}` : ''}
                    </span>
                  </td>
                  <td className={tdClass}>{usd(s.statementUsd)}</td>
                  <td className={tdClass}>
                    {usd(s.ledgerUsd)}
                    <span className="block text-xs text-admin-fg-muted">{s.ledgerCalls} calls</span>
                  </td>
                  <td className={tdClass}>
                    {usd(s.diffUsd)}
                    <span className="block text-xs text-admin-fg-muted">{pct(s.diffPct)}</span>
                  </td>
                  <td className={tdClass}>
                    <Badge variant={s.status === 'within_tolerance' ? 'success' : s.status === 'flagged_explained' ? 'warning' : 'danger'}>{s.status.replace(/_/g, ' ')}</Badge>
                  </td>
                  <td className={tdClass}>
                    {s.explanation ? <span className="text-xs">{s.explanation}</span> : <span className="text-xs text-admin-fg-muted">none</span>}
                    {isSuperAdmin && s.flagged ? (
                      explainId === s.id ? (
                        <div className="mt-1 space-y-1">
                          <textarea className={fieldClass} rows={2} value={explainText} maxLength={1000} onChange={(e) => setExplainText(e.target.value)} />
                          <div className="flex gap-1">
                            <Button
                              size="sm"
                              disabled={busy || explainText.trim().length < 10}
                              onClick={() =>
                                void act(async () => {
                                  await aiccPlaygroundApi.explainStatement(s.id, explainText);
                                  setExplainId(null);
                                  setExplainText('');
                                }, 'Explanation saved.')
                              }
                            >
                              Save
                            </Button>
                            <Button variant="ghost" size="sm" onClick={() => setExplainId(null)}>
                              Cancel
                            </Button>
                          </div>
                        </div>
                      ) : (
                        <Button
                          variant="ghost"
                          size="sm"
                          onClick={() => {
                            setExplainId(s.id);
                            setExplainText(s.explanation ?? '');
                          }}
                        >
                          {s.explanation ? 'Edit explanation' : 'Explain'}
                        </Button>
                      )
                    ) : null}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!loading && (data?.statements.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No statement figures entered yet.</p> : null}
        </CardContent>
      </Card>
    </div>
  );
}

// ── governance registers ───────────────────────────────────────────────────

function FieldInput({ def, value, onChange }: { def: PgFieldDef; value: string; onChange: (v: string) => void }) {
  if (def.type === 'longtext') {
    return <textarea className={`${fieldClass} mt-1`} rows={3} value={value} maxLength={def.maxLength} onChange={(e) => onChange(e.target.value)} />;
  }

  if (def.type === 'choice') {
    return (
      <select className={`${fieldClass} mt-1`} value={value} onChange={(e) => onChange(e.target.value)}>
        <option value="">Choose...</option>
        {def.choices.map((c) => (
          <option key={c} value={c}>
            {c.replace(/_/g, ' ')}
          </option>
        ))}
      </select>
    );
  }

  return <input className={`${fieldClass} mt-1`} value={value} maxLength={def.maxLength} onChange={(e) => onChange(e.target.value)} />;
}

function Governance() {
  const isSuperAdmin = useIsSuperAdmin();
  const schema = useAccData(() => aiccPlaygroundApi.governanceSchema());
  const [key, setKey] = useState('retention');
  const records = useAccData(() => aiccPlaygroundApi.records(key), key);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [values, setValues] = useState<Record<string, string>>({});
  const [status, setStatus] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<Msg>(null);

  const def = schema.data?.registers.find((r) => r.key === key);
  // While another register is loading the hook still holds the previous register's rows: show (and offer to edit) only rows of the register that is selected now.
  const rows = (records.data?.items ?? []).filter((r) => r.register === key);

  function choose(next: string) {
    setKey(next);
    setEditingId(null);
    setValues({});
    setStatus('');
    setMessage(null);
  }

  async function save() {
    if (!def) return;
    setBusy(true);
    setMessage(null);
    try {
      if (editingId) await aiccPlaygroundApi.updateRecord(def.key, editingId, values, status || undefined);
      else await aiccPlaygroundApi.createRecord(def.key, values, status || undefined);
      setMessage({ tone: 'ok', text: editingId ? 'Record updated.' : 'Record added.' });
      setEditingId(null);
      setValues({});
      setStatus('');
      records.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Governance records</CardTitle>
        <CardDescription>
          Retention policy, third-party processors, backups and restore tests (spec section 12 and AT-X8). Everyone with access can read them; only a Super Admin writes, and every change
          is in the audit log. Backup and restore records are evidence: they are never edited, a correction is a new record.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3">
        {schema.error ? <Notice tone="error">{schema.error}</Notice> : null}
        <div className="flex flex-wrap gap-2" role="tablist" aria-label="Register">
          {(schema.data?.registers ?? []).map((r) => (
            <Button key={r.key} size="sm" role="tab" aria-selected={key === r.key} variant={key === r.key ? 'primary' : 'outline'} onClick={() => choose(r.key)}>
              {r.title}
            </Button>
          ))}
        </div>
        {def ? <p className="text-xs text-admin-fg-muted">{def.description}</p> : null}
        {records.error ? <Notice tone="error">{records.error}</Notice> : null}
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

        {def ? (
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  {def.fields.slice(0, 3).map((f) => (
                    <th key={f.name} className={thClass}>
                      {f.label}
                    </th>
                  ))}
                  <th className={thClass}>Status</th>
                  <th className={thClass}>Added</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => (
                  <tr key={r.id}>
                    {def.fields.slice(0, 3).map((f) => (
                      <td key={f.name} className={tdClass}>
                        {r.fields[f.name] ?? ''}
                      </td>
                    ))}
                    <td className={tdClass}>
                      <Badge variant={r.status === 'ok' || r.status === 'active' || r.status === 'recorded' ? 'success' : 'muted'}>{r.status.replace(/_/g, ' ')}</Badge>
                    </td>
                    <td className={tdClass}>
                      {formatTime(r.createdAt)}
                      {r.createdByName ? <span className="block text-xs text-admin-fg-muted">{r.createdByName}</span> : null}
                    </td>
                    <td className={tdClass}>
                      {isSuperAdmin && def.editable ? (
                        <Button
                          variant="ghost"
                          size="sm"
                          onClick={() => {
                            setEditingId(r.id);
                            setValues({ ...r.fields });
                            setStatus(r.status);
                            setMessage(null);
                          }}
                        >
                          Edit
                        </Button>
                      ) : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!records.loading && rows.length === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No records yet.</p> : null}
          </div>
        ) : null}

        {def && isSuperAdmin ? (
          <div className="space-y-3 rounded-admin-lg border border-admin-border p-3">
            <p className="text-sm font-medium text-admin-fg-default">{editingId ? 'Edit the record' : 'Add a record'}</p>
            <div className="grid gap-3 md:grid-cols-2">
              {def.fields.map((f) => (
                <label key={f.name} className={`text-xs font-medium text-admin-fg-muted ${f.type === 'longtext' ? 'md:col-span-2' : ''}`}>
                  {f.label}
                  {f.required ? ' *' : ''}
                  <FieldInput def={f} value={values[f.name] ?? ''} onChange={(v) => setValues((prev) => ({ ...prev, [f.name]: v }))} />
                  {f.hint ? <span className="mt-0.5 block text-[11px] font-normal">{f.hint}</span> : null}
                </label>
              ))}
              {def.statuses.length > 1 ? (
                <label className="text-xs font-medium text-admin-fg-muted">
                  Status
                  <select className={`${fieldClass} mt-1`} value={status || def.defaultStatus} onChange={(e) => setStatus(e.target.value)}>
                    {def.statuses.map((s) => (
                      <option key={s} value={s}>
                        {s.replace(/_/g, ' ')}
                      </option>
                    ))}
                  </select>
                </label>
              ) : null}
            </div>
            <div className="flex gap-2">
              <Button size="sm" disabled={busy} onClick={() => void save()}>
                {editingId ? 'Save changes' : 'Add record'}
              </Button>
              {editingId ? (
                <Button
                  variant="ghost"
                  size="sm"
                  onClick={() => {
                    setEditingId(null);
                    setValues({});
                    setStatus('');
                  }}
                >
                  Cancel
                </Button>
              ) : null}
            </div>
          </div>
        ) : null}
        {def && !isSuperAdmin ? <p className="text-xs text-admin-fg-muted">Only a Super Admin can add or edit records.</p> : null}
      </CardContent>
    </Card>
  );
}

// ── candidate issue intake ─────────────────────────────────────────────────

const CASE_STATUSES = ['open', 'investigating', 'resolved', 'wont_fix'];

function CaseDetail({ item, onChanged }: { item: PgCase; onChanged: () => void }) {
  const canEdit = useCanEdit();
  const [status, setStatus] = useState(item.status as string);
  const [note, setNote] = useState('');
  const [resolution, setResolution] = useState(item.resolution ?? '');
  const [convert, setConvert] = useState(item.convertToRegression);
  const [fixture, setFixture] = useState(item.fixtureText ?? '');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<Msg>(null);

  async function save() {
    setBusy(true);
    setMessage(null);
    try {
      await aiccPlaygroundApi.updateCase(item.id, {
        status: status !== item.status ? status : undefined,
        note: note.trim() || undefined,
        resolution: resolution.trim() && resolution.trim() !== (item.resolution ?? '') ? resolution.trim() : undefined,
        convertToRegression: convert && !item.convertToRegression ? true : undefined,
        fixtureText: fixture.trim() && fixture.trim() !== (item.fixtureText ?? '') ? fixture.trim() : undefined,
      });
      setNote('');
      setMessage({ tone: 'ok', text: 'Case updated.' });
      onChanged();
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          Candidate issue {item.id.slice(0, 8)} <Badge variant={item.status === 'open' ? 'warning' : item.status === 'investigating' ? 'info' : 'success'}>{item.status.replace(/_/g, ' ')}</Badge>
        </CardTitle>
        <CardDescription>
          {item.source.replace(/_/g, ' ')}
          {item.skill ? ` / ${item.skill}` : ''} / severity {item.severity}
          {item.assetTitle ? ` / ${item.assetTitle}${item.versionNumber ? ` v${item.versionNumber}` : ''}` : ''}
          {item.itemRef ? ` / ${item.itemRef}` : ''}
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <p dir="auto" className="whitespace-pre-wrap text-admin-fg-default">
          {item.description}
        </p>
        <p className="text-xs text-admin-fg-muted">
          Opened by {item.createdByName} on {formatTime(item.createdAt)}
          {item.reportedVia ? `, reported via ${item.reportedVia}` : ''}.
        </p>
        {item.notes.length > 0 ? (
          <ul className="space-y-1">
            {item.notes.map((n, i) => (
              <li key={`${n.at}:${i}`} className="text-xs">
                <span className="text-admin-fg-muted">
                  {formatTime(n.at)} {n.byName}:
                </span>{' '}
                <span dir="auto">{n.text}</span>
              </li>
            ))}
          </ul>
        ) : null}
        {item.resolution ? <p className="text-xs text-admin-fg-default">Resolution: {item.resolution}</p> : null}
        {item.convertToRegression ? (
          <Notice tone="info">
            Flagged for a regression case by {item.regressionHandoffByName ?? 'an administrator'} on {formatTime(item.regressionHandoffAt)}. This is a record only: the QA Lab does not read it yet, so a person builds the regression case in the QA Lab from the fixture text.
          </Notice>
        ) : null}
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {canEdit ? (
          <div className="grid gap-3 md:grid-cols-2">
            <label className="text-xs font-medium text-admin-fg-muted">
              Status
              <select className={`${fieldClass} mt-1`} value={status} onChange={(e) => setStatus(e.target.value)}>
                {CASE_STATUSES.map((s) => (
                  <option key={s} value={s}>
                    {s.replace(/_/g, ' ')}
                  </option>
                ))}
              </select>
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Add a note (no candidate names, emails or ID numbers)
              <input className={`${fieldClass} mt-1`} value={note} maxLength={2000} onChange={(e) => setNote(e.target.value)} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
              Resolution (required to resolve or close)
              <textarea className={`${fieldClass} mt-1`} rows={2} value={resolution} maxLength={2000} onChange={(e) => setResolution(e.target.value)} />
            </label>
            <label className="flex items-start gap-2 text-xs text-admin-fg-muted md:col-span-2">
              <input type="checkbox" className="mt-0.5" checked={convert} disabled={item.convertToRegression} onChange={(e) => setConvert(e.target.checked)} />
              <span>Flag this confirmed bug for a regression case (records it with the fixture text below; a person then builds the case in the QA Lab).</span>
            </label>
            <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
              Fixture text (the exact content that reproduces the problem; at least 20 characters when flagging; personal data and candidate identifiers are refused)
              <textarea dir="auto" className={`${fieldClass} mt-1`} rows={4} value={fixture} maxLength={20000} onChange={(e) => setFixture(e.target.value)} />
            </label>
            <div className="md:col-span-2">
              <Button size="sm" disabled={busy} onClick={() => void save()}>
                Save update
              </Button>
            </div>
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}

function CaseIntake() {
  const canEdit = useCanEdit();
  const [filter, setFilter] = useState('');
  const list = useAccData(() => aiccPlaygroundApi.cases(filter || undefined), filter);
  const [caseId, setCaseId] = useState<string | null>(null);
  const detail = useAccData<PgCase | null>(() => (caseId ? aiccPlaygroundApi.caseDetail(caseId) : Promise.resolve(null)), caseId ?? 'none');
  const [form, setForm] = useState({ source: 'exam_item', skill: '', assetId: '', assetVersionId: '', itemRef: '', description: '', severity: 'medium', reportedVia: '' });
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<Msg>(null);

  async function report() {
    setBusy(true);
    setMessage(null);
    try {
      const created = await aiccPlaygroundApi.reportIssue({
        source: form.source as 'exam_item' | 'speaking_card' | 'other',
        skill: form.skill || undefined,
        assetId: form.assetId.trim() || undefined,
        assetVersionId: form.assetVersionId.trim() || undefined,
        itemRef: form.itemRef.trim() || undefined,
        description: form.description.trim(),
        severity: form.severity,
        reportedVia: form.reportedVia.trim() || undefined,
      });
      setMessage({ tone: 'ok', text: `Candidate issue ${created.id.slice(0, 8)} recorded.` });
      setForm((f) => ({ ...f, assetId: '', assetVersionId: '', itemRef: '', description: '', reportedVia: '' }));
      setCaseId(created.id);
      list.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Candidate issue intake</CardTitle>
          <CardDescription>
            Record a problem a candidate reported about an exam item or a Speaking card. It opens a managed candidate issue with notes, a status and a resolution; a confirmed bug can be flagged for a
            regression case with its fixture text (the QA Lab does not read these records yet, so a person builds the case from them). A record describes the item, never the person: emails, phone and ID
            numbers are refused.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <Notice tone="info">
            The learner-facing &quot;Report a problem&quot; control is not part of this build: the learner UI redesign freeze applies until the owner lifts it. Reading and Listening answer-key
            reports already exist separately in the platform.
          </Notice>
          <select aria-label="Status filter" className={`${fieldClass} w-auto`} value={filter} onChange={(e) => setFilter(e.target.value)}>
            <option value="">All issues</option>
            {CASE_STATUSES.map((s) => (
              <option key={s} value={s}>
                {s.replace(/_/g, ' ')}
              </option>
            ))}
          </select>
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Opened</th>
                  <th className={thClass}>About</th>
                  <th className={thClass}>Severity</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(list.data?.items ?? []).map((c) => (
                  <tr key={c.id}>
                    <td className={tdClass}>{formatTime(c.createdAt)}</td>
                    <td className={tdClass}>
                      {c.source.replace(/_/g, ' ')}
                      <span className="block text-xs text-admin-fg-muted">{c.assetTitle ?? c.itemRef ?? '-'}</span>
                    </td>
                    <td className={tdClass}>{c.severity}</td>
                    <td className={tdClass}>
                      <Badge variant={c.status === 'open' ? 'warning' : c.status === 'investigating' ? 'info' : 'success'}>{c.status.replace(/_/g, ' ')}</Badge>
                      {c.convertToRegression ? <span className="block text-xs text-admin-fg-muted">regression handoff</span> : null}
                    </td>
                    <td className={tdClass}>
                      <Button variant="outline" size="sm" onClick={() => setCaseId(c.id)}>
                        Open
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!list.loading && (list.data?.items.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No candidate issues.</p> : null}
          </div>
        </CardContent>
      </Card>

      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}
      {detail.data && detail.data.id === caseId ? (
        <CaseDetail
          key={`${detail.data.id}:${detail.data.updatedAt}`}
          item={detail.data}
          onChanged={() => {
            detail.reload();
            list.reload();
          }}
        />
      ) : null}

      {canEdit ? (
        <Card>
          <CardHeader>
            <CardTitle>Report an issue</CardTitle>
            <CardDescription>Enter what was reported, not who reported it. Point at the asset or version when you know it; otherwise describe the item.</CardDescription>
          </CardHeader>
          <CardContent className="grid gap-3 md:grid-cols-3">
            {message ? (
              <div className="md:col-span-3">
                <Notice tone={message.tone}>{message.text}</Notice>
              </div>
            ) : null}
            <label className="text-xs font-medium text-admin-fg-muted">
              About
              <select className={`${fieldClass} mt-1`} value={form.source} onChange={(e) => setForm({ ...form, source: e.target.value })}>
                <option value="exam_item">An exam item</option>
                <option value="speaking_card">A Speaking card</option>
                <option value="other">Something else</option>
              </select>
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Skill (optional)
              <select className={`${fieldClass} mt-1`} value={form.skill} onChange={(e) => setForm({ ...form, skill: e.target.value })}>
                <option value="">Not stated</option>
                {['writing', 'speaking', 'reading', 'listening'].map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Severity
              <select className={`${fieldClass} mt-1`} value={form.severity} onChange={(e) => setForm({ ...form, severity: e.target.value })}>
                {['critical', 'high', 'medium', 'low'].map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Asset id (optional)
              <input className={`${fieldClass} mt-1`} value={form.assetId} maxLength={64} onChange={(e) => setForm({ ...form, assetId: e.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Asset version id (optional)
              <input className={`${fieldClass} mt-1`} value={form.assetVersionId} maxLength={64} onChange={(e) => setForm({ ...form, assetVersionId: e.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Item description (when there is no asset id)
              <input className={`${fieldClass} mt-1`} value={form.itemRef} maxLength={300} onChange={(e) => setForm({ ...form, itemRef: e.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted md:col-span-3">
              What was reported (10 to 4000 characters)
              <textarea dir="auto" className={`${fieldClass} mt-1`} rows={4} value={form.description} maxLength={4000} onChange={(e) => setForm({ ...form, description: e.target.value })} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
              How it reached you (optional, for example support email on 12 Nov)
              <input className={`${fieldClass} mt-1`} value={form.reportedVia} maxLength={200} onChange={(e) => setForm({ ...form, reportedVia: e.target.value })} />
            </label>
            <div className="md:col-span-3">
              <Button size="sm" disabled={busy || form.description.trim().length < 10} onClick={() => void report()}>
                Record the issue
              </Button>
            </div>
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}

// ── errors and traces ──────────────────────────────────────────────────────

function Errors() {
  const { data, error, loading, reload } = useAccData(() => aiccPlaygroundApi.errors());

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Failed jobs</CardTitle>
          <CardDescription>
            Jobs that failed or were blocked, with the step that failed. A failed job resumes from its failed step on the Jobs tab; steps that already succeeded are never repeated.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <Button variant="outline" size="sm" onClick={reload}>
            Refresh
          </Button>
          {error ? <Notice tone="error">{error}</Notice> : null}
          {loading && !data ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Job</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass}>Error</th>
                  <th className={thClass}>Failed steps</th>
                  <th className={thClass}>Updated</th>
                </tr>
              </thead>
              <tbody>
                {(data?.jobs ?? []).map((j) => (
                  <tr key={j.id}>
                    <td className={tdClass}>
                      {j.kind}
                      <span className="block text-xs text-admin-fg-muted">
                        {j.agentId} / job {j.id.slice(0, 8)} / bundle {j.bundleId.slice(0, 8)}
                      </span>
                    </td>
                    <td className={tdClass}>
                      <Badge variant={j.status === 'failed' ? 'danger' : 'warning'}>{j.status}</Badge>
                    </td>
                    <td className={tdClass}>
                      {j.errorCode ?? '-'}
                      {j.errorMessage ? <span className="block text-xs text-admin-fg-muted">{j.errorMessage}</span> : null}
                    </td>
                    <td className={tdClass}>
                      {j.failedSteps.length === 0 ? (
                        <span className="text-xs text-admin-fg-muted">no failed step recorded</span>
                      ) : (
                        j.failedSteps.map((s) => (
                          <span key={`${j.id}:${s.ordinal}`} className="block text-xs">
                            {s.ordinal}. {s.name}: attempt {s.attemptCount} of {s.maxAttempts}
                            {s.errorMessage ? ` - ${s.errorMessage}` : ''}
                          </span>
                        ))
                      )}
                    </td>
                    <td className={tdClass}>{formatTime(j.updatedAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!loading && (data?.jobs.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No failed or blocked jobs.</p> : null}
          </div>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Failed provider calls</CardTitle>
          <CardDescription>
            Every call the usage ledger recorded as not ok, with its job, agent and version so a failure can be traced. A timeout or a refusal is a failed call, never a pass.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          {(data?.errorCodes.length ?? 0) > 0 ? (
            <div className="flex flex-wrap gap-2">
              {data?.errorCodes.map((c) => (
                <Badge key={c.code} variant="muted">
                  {c.code}: {c.count}
                </Badge>
              ))}
            </div>
          ) : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>When</th>
                  <th className={thClass}>Kind</th>
                  <th className={thClass}>Provider and model</th>
                  <th className={thClass}>Error</th>
                  <th className={thClass}>Latency</th>
                  <th className={thClass}>Trace</th>
                </tr>
              </thead>
              <tbody>
                {(data?.calls ?? []).map((c) => (
                  <tr key={c.id}>
                    <td className={tdClass}>{formatTime(c.createdAt)}</td>
                    <td className={tdClass}>{c.kind}</td>
                    <td className={tdClass}>
                      {c.provider}
                      <span className="block text-xs text-admin-fg-muted">{c.model ?? '(unreported)'}</span>
                    </td>
                    <td className={tdClass}>
                      <Badge variant="danger">{c.status}</Badge>
                      <span className="block text-xs text-admin-fg-muted">{c.errorCode ?? 'no code'}</span>
                    </td>
                    <td className={tdClass}>{c.latencyMs.toLocaleString()} ms</td>
                    <td className={tdClass}>
                      <span className="block text-xs text-admin-fg-muted">entry {c.id.slice(0, 8)}</span>
                      {c.jobId ? <span className="block text-xs text-admin-fg-muted">job {c.jobId.slice(0, 8)}</span> : null}
                      {c.agentId ? <span className="block text-xs text-admin-fg-muted">agent {c.agentId}</span> : null}
                      {c.assetVersionId ? <span className="block text-xs text-admin-fg-muted">version {c.assetVersionId.slice(0, 8)}</span> : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!loading && (data?.calls.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No failed calls recorded.</p> : null}
          </div>
        </CardContent>
      </Card>
    </div>
  );
}

// ── deferred register ──────────────────────────────────────────────────────

function Deferred() {
  const { data, error, loading } = useAccData(() => aiccPlaygroundApi.deferred());

  return (
    <Card>
      <CardHeader>
        <CardTitle>Deferred features</CardTitle>
        <CardDescription>
          Listed in the specification and deliberately not built. The live Writing Assessment and Speaking runtimes stay observe-only: nothing connects to candidate marking until staging
          acceptance and your written release approval.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3">
        {error ? <Notice tone="error">{error}</Notice> : null}
        {loading && !data ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
        {(data?.items ?? []).map((d) => (
          <div key={d.id} className="space-y-1 rounded-admin-lg border border-admin-border p-3 text-sm">
            <p className="font-medium text-admin-fg-default">
              {d.id} {d.title} <Badge variant="muted">{d.status}</Badge>
            </p>
            <p className="text-xs text-admin-fg-default">{d.why}</p>
            <p className="text-xs text-admin-fg-muted">Needs: {d.unblockedBy}</p>
          </div>
        ))}
      </CardContent>
    </Card>
  );
}

// ── the panel ──────────────────────────────────────────────────────────────

/** Provider status, model catalogue, spend alerts and estimates, reconciliation, governance registers, candidate issue intake, errors and the deferred register (spec sections 04, 12 and 13). */
export default function OperationsPanel() {
  const [section, setSection] = useState<Section>('providers');

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap gap-2" role="tablist" aria-label="Operations section">
        {SECTIONS.map((s) => (
          <Button key={s.id} size="sm" role="tab" aria-selected={section === s.id} variant={section === s.id ? 'primary' : 'outline'} onClick={() => setSection(s.id)}>
            {s.label}
          </Button>
        ))}
      </div>

      {section === 'providers' ? (
        <>
          <ProviderBoard />
          <ModelCatalogue />
        </>
      ) : null}
      {section === 'spend' ? (
        <>
          <SpendAlertsCard />
          <Estimator />
          <PeriodReport />
          <CostBenchmarkCard />
          <Reconciliation />
        </>
      ) : null}
      {section === 'governance' ? <Governance /> : null}
      {section === 'issues' ? <CaseIntake /> : null}
      {section === 'errors' ? <Errors /> : null}
      {section === 'deferred' ? <Deferred /> : null}
    </div>
  );
}
