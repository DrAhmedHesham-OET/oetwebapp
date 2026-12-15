'use client';

import { useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccQaApi, type QaEntryView, type QaEvaluationDetail, type QaEvaluationPreview, type QaMissedDefect } from '@/lib/api/aicc-qa';
import {
  Notice,
  StatusBadge,
  errorText,
  fieldClass,
  formatTime,
  tableClass,
  tdClass,
  thClass,
  useAccData,
  useCanEdit,
  usd,
} from './shared';
import QaMetricsView from './qa-lab-metrics';
import { Field, roleLabel, useAutoRefresh } from './qa-lab-shared';

function toggle(set: Set<string>, id: string): Set<string> {
  const next = new Set(set);
  if (next.has(id)) next.delete(id);
  else next.add(id);
  return next;
}

function EntryRow({ entry }: { entry: QaEntryView }) {
  return (
    <tr>
      <td className={tdClass}>
        {entry.name}
        <span className="mt-1 flex flex-wrap gap-1">
          <Badge variant="outline">{entry.caseKind === 'regression' ? `regression, ${entry.variant}` : entry.isClean ? 'clean' : 'planted'}</Badge>
          {entry.isCanary ? <Badge variant="info">canary</Badge> : null}
        </span>
      </td>
      <td className={tdClass}>
        {entry.state === 'finished' ? <Badge variant="success">finished</Badge> : null}
        {entry.state === 'pending' ? <Badge variant="info">running</Badge> : null}
        {entry.state === 'not_started' ? <Badge variant="danger">did not start</Badge> : null}
        {entry.startError ? <p className="mt-1 max-w-xs text-xs text-admin-fg-muted">{entry.startError}</p> : null}
      </td>
      <td className={tdClass}>{entry.validatorStatus ? <StatusBadge status={entry.validatorStatus} /> : 'None'}</td>
      <td className={tdClass}>
        {entry.finalResult ? <StatusBadge status={entry.finalResult} /> : 'None'}
        {entry.degraded ? <Badge variant="danger" className="ml-1">incomplete</Badge> : null}
      </td>
      <td className={tdClass}>
        {entry.findingCount} ({entry.criticalHighFindings} critical or high)
      </td>
      <td className={tdClass}>
        {entry.defects.length > 0 ? (
          <ul className="space-y-1">
            {entry.defects.map((o) => (
              <li key={o.defect.id} className="text-xs">
                {o.detected ? (
                  <Badge variant="success">found by {roleLabel(o.detectedByRole ?? 'unknown')}</Badge>
                ) : entry.validatorStatus === 'blocked' && !o.defect.machineCheckable ? (
                  <Badge variant="muted">no model reviewed it (blocked by the validators)</Badge>
                ) : (
                  <Badge variant="danger">missed</Badge>
                )}{' '}
                <span className="text-admin-fg-default">{o.defect.description}</span>
                {o.defect.machineCheckable ? (
                  <span className="text-admin-fg-muted"> (machine-checkable: {o.caughtByValidator ? 'caught by the validators' : 'not caught by the validators'})</span>
                ) : null}
              </li>
            ))}
          </ul>
        ) : entry.falseAlarm === null ? (
          'No data'
        ) : entry.falseAlarm ? (
          <Badge variant="danger">false alarm</Badge>
        ) : (
          <Badge variant="success">no false alarm</Badge>
        )}
      </td>
    </tr>
  );
}

/** Evaluation runs: send golden and regression cases through the real validators and review engine, then read the live metrics (AT-W3, AT-G7, AT-X7). */
export default function QaEvaluationsSection() {
  const canEdit = useCanEdit();
  const cases = useAccData(() => aiccQaApi.cases({ status: 'active' }));
  const regressions = useAccData(() => aiccQaApi.regressions({ status: 'active' }));
  const runs = useAccData(() => aiccQaApi.evaluations(50));
  const overview = useAccData(() => aiccQaApi.overview());

  const [name, setName] = useState('');
  const [profile, setProfile] = useState<'light' | 'standard' | 'deep'>('standard');
  const [bundleId, setBundleId] = useState('');
  const [pickedCases, setPickedCases] = useState<Set<string>>(new Set());
  const [pickedRegs, setPickedRegs] = useState<Set<string>>(new Set());
  const [preview, setPreview] = useState<QaEvaluationPreview | null>(null);
  const [previewSignature, setPreviewSignature] = useState('');
  const [openId, setOpenId] = useState<string | null>(null);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [converting, setConverting] = useState<QaMissedDefect | null>(null);
  const [convertName, setConvertName] = useState('');
  const [convertCorrected, setConvertCorrected] = useState('');

  const detail = useAccData<{ id: string; d: QaEvaluationDetail } | null>(
    async () => (openId ? { id: openId, d: await aiccQaApi.evaluation(openId) } : null),
    openId ?? 'none',
  );
  // The detail belongs to the run that was asked for; never show the previous run's numbers under a new selection.
  const det: QaEvaluationDetail | null = detail.data && detail.data.id === openId ? detail.data.d : null;
  useAutoRefresh(det?.inProgress === true, detail.reload);

  const signature = JSON.stringify([profile, bundleId.trim(), [...pickedCases].sort(), [...pickedRegs].sort()]);
  const previewIsCurrent = preview !== null && previewSignature === signature;
  const goldenList = cases.data?.items ?? [];
  const regressionList = regressions.data?.items ?? [];
  const nothingPicked = pickedCases.size + pickedRegs.size === 0;

  function request() {
    return {
      name: name.trim() || undefined,
      caseIds: [...pickedCases],
      regressionIds: [...pickedRegs],
      profile,
      bundleId: bundleId.trim() || undefined,
    };
  }

  async function run(label: string, fn: () => Promise<unknown>, reloadAll = true) {
    setBusy(true);
    setMessage(null);
    try {
      const custom = await fn();
      setMessage({ tone: 'ok', text: typeof custom === 'string' ? custom : `${label} done.` });
      if (reloadAll) {
        runs.reload();
        detail.reload();
        overview.reload();
      }
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const blockers = previewIsCurrent && preview ? preview.blockers : [];
  const canStart = canEdit && previewIsCurrent && blockers.length === 0 && !nothingPicked;

  return (
    <div className="space-y-4">
      {cases.error ? <Notice tone="error">{cases.error}</Notice> : null}
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

      <Card>
        <CardHeader>
          <CardTitle>Start an evaluation</CardTitle>
          <CardDescription>
            Each chosen case becomes a QA asset (titled &quot;[QA lab] ...&quot;, never published and never shown to candidates), is checked by the code validators and is queued
            for the real review profile you choose. The paid reviewer calls run in the ai-worker under the usual switches, allowed-provider list and daily dollar limit.
            Planted defects are never given to the reviewers.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Run name (optional)" htmlFor="qa-eval-name">
              <input id="qa-eval-name" className={fieldClass} value={name} maxLength={160} onChange={(e) => setName(e.target.value)} />
            </Field>
            <Field label="Review profile" htmlFor="qa-eval-profile" hint="Reading and Listening need Light until their extra reviewers exist.">
              <select id="qa-eval-profile" className={fieldClass} value={profile} onChange={(e) => setProfile(e.target.value as 'light' | 'standard' | 'deep')}>
                <option value="light">Light: two reviewers</option>
                <option value="standard">Standard: three reviewers, two providers</option>
                <option value="deep">Deep: five reviewers, two providers</option>
              </select>
            </Field>
            <Field label="Bundle id (optional)" htmlFor="qa-eval-bundle" hint="Blank = the agent's staging bundle, else its draft bundle.">
              <input id="qa-eval-bundle" className={fieldClass} value={bundleId} maxLength={64} onChange={(e) => setBundleId(e.target.value)} />
            </Field>
          </div>

          <fieldset className="space-y-1">
            <legend className="text-xs font-medium text-admin-fg-muted">Golden cases ({goldenList.length} active)</legend>
            <div className="flex flex-wrap gap-2 pb-1">
              <Button type="button" variant="outline" size="sm" onClick={() => setPickedCases(new Set(goldenList.filter((c) => !c.isClean).map((c) => c.id)))}>
                All planted
              </Button>
              <Button type="button" variant="outline" size="sm" onClick={() => setPickedCases(new Set(goldenList.filter((c) => c.isClean).map((c) => c.id)))}>
                All clean
              </Button>
              <Button type="button" variant="outline" size="sm" onClick={() => setPickedCases(new Set(goldenList.map((c) => c.id)))}>
                Everything
              </Button>
              <Button type="button" variant="ghost" size="sm" onClick={() => setPickedCases(new Set())}>
                None
              </Button>
            </div>
            <ul className="grid max-h-56 gap-1 overflow-y-auto sm:grid-cols-2">
              {goldenList.map((c) => (
                <li key={c.id}>
                  <label className="flex items-start gap-2 text-sm">
                    <input type="checkbox" checked={pickedCases.has(c.id)} onChange={() => setPickedCases((s) => toggle(s, c.id))} />
                    <span>
                      {c.name} <span className="text-xs text-admin-fg-muted">({c.skill}, {c.isClean ? 'clean' : `${c.defectCount} planted`}{c.isCanary ? ', canary' : ''})</span>
                    </span>
                  </label>
                </li>
              ))}
            </ul>
            {goldenList.length === 0 && !cases.loading ? <p className="text-sm text-admin-fg-muted">No golden case yet. Add some under Golden cases.</p> : null}
          </fieldset>

          {regressionList.length > 0 ? (
            <fieldset className="space-y-1">
              <legend className="text-xs font-medium text-admin-fg-muted">Regression cases ({regressionList.length} active)</legend>
              <ul className="grid max-h-40 gap-1 overflow-y-auto sm:grid-cols-2">
                {regressionList.map((c) => (
                  <li key={c.id}>
                    <label className="flex items-start gap-2 text-sm">
                      <input type="checkbox" checked={pickedRegs.has(c.id)} onChange={() => setPickedRegs((s) => toggle(s, c.id))} />
                      <span>
                        {c.name} <span className="text-xs text-admin-fg-muted">({c.skill}{c.hasCorrectedVersion ? ', with corrected version' : ''})</span>
                      </span>
                    </label>
                  </li>
                ))}
              </ul>
            </fieldset>
          ) : null}

          <div className="flex flex-wrap items-center gap-2">
            <Button
              variant="outline"
              disabled={busy || nothingPicked}
              onClick={() =>
                void run(
                  'Preview',
                  async () => {
                    setPreview(await aiccQaApi.previewEvaluation(request()));
                    setPreviewSignature(signature);
                  },
                  false,
                )
              }
            >
              Preview what would run
            </Button>
            {canEdit ? (
              <Button
                disabled={busy || !canStart}
                onClick={() =>
                  void run('Evaluation start', async () => {
                    const started = await aiccQaApi.startEvaluation(request());
                    setOpenId(started.summary.id);
                    setConverting(null);
                    return `Evaluation started: ${started.summary.entries} entries created. The reviews run in the ai-worker; the results below refresh by themselves.`;
                  })
                }
              >
                {previewIsCurrent && preview ? `Start evaluation (about ${preview.estimatedModelCalls} reviewer calls)` : 'Start evaluation'}
              </Button>
            ) : null}
            {!previewIsCurrent && !nothingPicked ? <span className="text-xs text-admin-fg-muted">Preview again after changing the choice, then start.</span> : null}
          </div>

          {previewIsCurrent && preview ? (
            <div className="space-y-2 rounded-admin-lg border border-admin-border p-3 text-sm">
              <p>
                {preview.cases} case(s), {preview.entries} entries, at least <strong>{preview.estimatedModelCalls}</strong> reviewer calls on the {preview.profile} profile. Spent today:{' '}
                {usd(preview.spentTodayUsd)}
                {preview.dailyCapUsd > 0 ? ` of the ${usd(preview.dailyCapUsd)} daily limit` : ' (no daily limit set)'}.
              </p>
              {preview.blockers.length > 0 ? (
                <Notice tone="error">
                  <span className="block font-medium">This run cannot start yet:</span>
                  <ul className="list-disc pl-5">
                    {preview.blockers.map((b) => (
                      <li key={b}>{b}</li>
                    ))}
                  </ul>
                </Notice>
              ) : (
                <Notice tone="ok">Every switch is in place. Providers allowed: {preview.allowedProviders.join(', ')}.</Notice>
              )}
              <ul className="list-disc space-y-0.5 pl-5 text-xs text-admin-fg-muted">
                {preview.notes.map((n) => (
                  <li key={n}>{n}</li>
                ))}
              </ul>
            </div>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Evaluation runs</CardTitle>
          <CardDescription>Newest first. Open a run to see its live metrics and each case.</CardDescription>
        </CardHeader>
        <CardContent className="overflow-x-auto">
          {runs.error ? <Notice tone="error">{runs.error}</Notice> : null}
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Run</th>
                <th className={thClass}>Profile</th>
                <th className={thClass}>Entries</th>
                <th className={thClass}>Started</th>
                <th className={thClass}>By</th>
                <th className={thClass} />
              </tr>
            </thead>
            <tbody>
              {(runs.data?.items ?? []).map((r) => (
                <tr key={r.id} className={openId === r.id ? 'bg-admin-bg-muted/40' : undefined}>
                  <td className={tdClass}>
                    {r.name}
                    {r.casesArchived ? <Badge variant="muted" className="ml-2">QA assets archived</Badge> : null}
                  </td>
                  <td className={tdClass}>{r.profile}</td>
                  <td className={tdClass}>
                    {r.entries}
                    {r.startErrors > 0 ? <span className="text-xs text-admin-fg-muted"> ({r.startErrors} did not start)</span> : null}
                  </td>
                  <td className={tdClass}>{formatTime(r.createdAt)}</td>
                  <td className={tdClass}>{r.startedByName}</td>
                  <td className={tdClass}>
                    <Button variant="outline" size="sm" onClick={() => { setOpenId(r.id); setConverting(null); setMessage(null); }}>
                      Open
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!runs.loading && !runs.error && (runs.data?.items.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No evaluation has run yet.</p> : null}
        </CardContent>
      </Card>

      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}
      {openId && !det && detail.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
      {det && openId ? (
        <Card>
          <CardHeader>
            <CardTitle>{det.summary.name}</CardTitle>
            <CardDescription>
              {det.summary.profile} profile, started {formatTime(det.summary.createdAt)} by {det.summary.startedByName}.
              {det.bundles.length > 0 ? ` Bundle: ${det.bundles.map((b) => `${b.agentId} #${b.number}${b.label ? ` (${b.label})` : ''}`).join(', ')}.` : ''}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4">
            <div className="flex flex-wrap items-center gap-2">
              <Button variant="outline" size="sm" disabled={detail.loading} onClick={detail.reload}>
                <RefreshCw className="h-4 w-4" aria-hidden="true" />
                Refresh
              </Button>
              {det.inProgress ? <Badge variant="info">refreshing every 15 seconds while reviews run</Badge> : <Badge variant="muted">all reviews have finished</Badge>}
              {canEdit ? (
                <Button
                  variant="outline"
                  size="sm"
                  disabled={busy || det.metrics.pending > 0 || det.summary.casesArchived}
                  onClick={() =>
                    void run('Archiving', async () => {
                      const out = await aiccQaApi.archiveEvaluationCases(det.summary.id);
                      return `Archived ${out.archived} QA asset(s); ${out.alreadyArchived} were already archived${out.stillRunning > 0 ? `; ${out.stillRunning} still running` : ''}${out.failed > 0 ? `; ${out.failed} could not be archived (${out.messages.join(' ')})` : ''}.`;
                    })
                  }
                >
                  Archive this run&apos;s QA assets
                </Button>
              ) : null}
            </div>
            {det.looksInterrupted ? (
              <Notice tone="info">
                Starting this run looks interrupted: not every case was created. The cases that were created are listed below; start a new evaluation for the rest.
              </Notice>
            ) : null}

            <QaMetricsView
              metrics={det.metrics}
              targets={overview.data?.targets}
              matchingRule={det.matchingRule}
              busy={busy}
              onConvert={canEdit ? (missed) => { setConverting(missed); setConvertName(''); setConvertCorrected(''); } : undefined}
            />

            {converting ? (
              <div className="space-y-3 rounded-admin-lg border border-admin-border p-3">
                <h4 className="text-sm font-medium">Convert to regression case</h4>
                <p className="text-xs text-admin-fg-muted">
                  &quot;{converting.caseName}&quot;: {converting.description}. The case&apos;s exact content becomes the fixture, together with the reviewer set that missed it. Later evaluations must
                  find the defect again.
                </p>
                <Field label="Name (optional)" htmlFor="qa-convert-name">
                  <input id="qa-convert-name" className={fieldClass} value={convertName} maxLength={200} onChange={(e) => setConvertName(e.target.value)} />
                </Field>
                <Field label="Corrected version (optional JSON)" htmlFor="qa-convert-corrected" hint="When given, evaluations also run the corrected version as a clean case, so the fix is proven to pass.">
                  <textarea id="qa-convert-corrected" className={`${fieldClass} font-mono`} rows={5} value={convertCorrected} onChange={(e) => setConvertCorrected(e.target.value)} />
                </Field>
                <div className="flex gap-2">
                  <Button
                    disabled={busy}
                    onClick={() =>
                      void run('Conversion', async () => {
                        if (convertCorrected.trim()) JSON.parse(convertCorrected);
                        const created = await aiccQaApi.regressionFromMissed({
                          evaluationId: det.summary.id,
                          caseId: converting.caseId,
                          defectIds: [converting.defectId],
                          name: convertName.trim() || undefined,
                          correctedContentJson: convertCorrected.trim() || undefined,
                        });
                        setConverting(null);
                        return `Regression case "${created.summary.name}" saved. It is now available for every later evaluation.`;
                      })
                    }
                  >
                    Save regression case
                  </Button>
                  <Button variant="ghost" disabled={busy} onClick={() => setConverting(null)}>
                    Cancel
                  </Button>
                </div>
              </div>
            ) : null}

            <div className="space-y-1">
              <h4 className="text-sm font-medium">Each case</h4>
              <div className="overflow-x-auto">
                <table className={tableClass}>
                  <thead>
                    <tr>
                      <th className={thClass}>Case</th>
                      <th className={thClass}>State</th>
                      <th className={thClass}>Validators</th>
                      <th className={thClass}>Review result</th>
                      <th className={thClass}>Findings</th>
                      <th className={thClass}>Planted defects or false alarm</th>
                    </tr>
                  </thead>
                  <tbody>
                    {det.entries.map((entry) => (
                      <EntryRow key={`${entry.caseKind}:${entry.caseId}:${entry.variant}`} entry={entry} />
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
