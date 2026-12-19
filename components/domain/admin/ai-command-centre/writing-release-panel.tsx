'use client';

import { useMemo, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccWritingApi, type WrReleaseItem, type WrReleasePreview, type WrReleasePublishResult, type WrReleaseSelection } from '@/lib/api/aicc-writing';
import { Notice, errorText, tableClass, tdClass, thClass, useAccData, useIsSuperAdmin } from './shared';

const STAGE_TONE: Record<string, 'success' | 'warning' | 'info'> = { eligible: 'success', held: 'warning', published: 'info' };
const STAGE_LABEL: Record<string, string> = { eligible: 'Eligible to publish', held: 'Held - see blocker', published: 'Published (no-op on retry)' };

function keyOf(item: { assetId: string; versionId: string }): string {
  return `${item.assetId}|${item.versionId}`;
}

function BlockerList({ item }: { item: WrReleaseItem }) {
  if (item.blockers.length === 0) return <span className="text-xs text-admin-fg-muted">None.</span>;
  const shown = item.blockers.length > 2 ? item.blockers.slice(0, 2) : item.blockers;
  return (
    <ul className="space-y-1 text-xs">
      {shown.map((b, i) => (
        <li key={`${b.code}-${i}`}>
          <span className="font-medium text-admin-fg-default">{b.message}</span>
          <span className="block text-admin-fg-muted">Next: {b.nextAction}</span>
        </li>
      ))}
      {item.blockers.length > shown.length ? (
        <li>
          <details>
            <summary className="cursor-pointer text-admin-fg-muted">{item.blockers.length - shown.length} more blocker(s)</summary>
            <ul className="mt-1 space-y-1 pl-4">
              {item.blockers.slice(shown.length).map((b, i) => (
                <li key={`${b.code}-rest-${i}`}>
                  <span className="font-medium text-admin-fg-default">{b.message}</span>
                  <span className="block text-admin-fg-muted">Next: {b.nextAction}</span>
                </li>
              ))}
            </ul>
          </details>
        </li>
      ) : null}
    </ul>
  );
}

function FindingsList({ items }: { items: WrReleaseItem['wordingSuggestions'] }) {
  if (items.length === 0) return <span className="text-xs text-admin-fg-muted">None.</span>;
  return (
    <ul className="space-y-1 text-xs">
      {items.map((f, i) => (
        <li key={`${f.anchor}-${f.category}-${i}`}>
          <Badge variant={f.severity === 'low' ? 'muted' : 'warning'}>{f.severity}</Badge> <span className="font-medium">{f.category}</span>
          {f.anchor ? <span className="text-admin-fg-muted"> at {f.anchor}</span> : null}: {f.explanation}
        </li>
      ))}
    </ul>
  );
}

/**
 * Writing Factory release path (owner handoff, 19 Dec 2026): every Writing task reconciled by stable asset id and exact current version, with
 * title, exact version, profession, catalogue letter type, intended Computer/Paper availability, material clinical/factual blockers and wording
 * suggestions shown separately, the candidate stimulus sheet page count, and the exact next action. Approve and publish a clean task singly or in
 * a batch without an override or a paid extra test; held items keep their reason; a repeat attempt creates nothing twice.
 */
export default function WritingReleasePanel() {
  const isSuper = useIsSuperAdmin();
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [preview, setPreview] = useState<{ items: WrReleaseSelection[]; data: WrReleasePreview } | null>(null);
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'ok' | 'error' | 'info'; text: string } | null>(null);
  const [results, setResults] = useState<WrReleasePublishResult | null>(null);

  const inventory = useAccData(() => aiccWritingApi.releaseInventory(), 'wr-release');
  const data = inventory.data;
  const items = data?.items ?? [];
  const selectable = useMemo(() => items.filter((i) => i.eligible || i.stage === 'published'), [items]);

  function toggle(item: WrReleaseItem) {
    setSelected((prev) => {
      const next = new Set(prev);
      const k = keyOf(item);
      if (next.has(k)) next.delete(k);
      else next.add(k);
      return next;
    });
  }

  function toggleAllEligible() {
    const keys = selectable.map(keyOf);
    setSelected((prev) => (keys.every((k) => prev.has(k)) ? new Set() : new Set(keys)));
  }

  const selectedItems = items.filter((i) => selected.has(keyOf(i)));
  const selectedSelections: WrReleaseSelection[] = selectedItems.map((i) => ({ assetId: i.assetId, versionId: i.versionId }));

  async function runPreview(selections: WrReleaseSelection[], label: string) {
    if (selections.length === 0) return;
    setBusy(true);
    setMessage(null);
    setResults(null);
    try {
      const p = await aiccWritingApi.releasePreview(selections);
      setPreview({ items: selections, data: p });
      setConfirm(false);
      setMessage({
        tone: 'info',
        text: `${label}: preview of ${p.items.length} exact task version(s) - ${p.eligible} eligible, ${p.held} held, ${p.published} already published. Confirm below to publish the eligible ones only.`,
      });
    } catch (e) {
      setPreview(null);
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  async function publishConfirmed() {
    if (!preview || !confirm) return;
    setBusy(true);
    setMessage(null);
    try {
      const r = await aiccWritingApi.releasePublish(preview.items, true);
      setResults(r);
      setMessage({ tone: r.held + r.failed > 0 ? 'info' : 'ok', text: r.message ?? `${r.published} published, ${r.alreadyPublished} already published, ${r.held} held.` });
      setSelected(new Set());
      setPreview(null);
      setConfirm(false);
      inventory.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Release to Writing Practice</CardTitle>
        <CardDescription>
          Every Writing Factory task reconciled by stable task id and exact version. Material clinical or factual findings block; wording suggestions are
          listed separately and never force an override. Preview the exact version, profession, catalogue letter type and Computer/Paper availability before a
          person confirms. Publishing approves a clean version, creates the learner task and one readable candidate stimulus PDF (task once, at most two A4 pages)
          and keeps the Model Answer out of the candidate response before submission. Eligible items publish; held items keep their exact reason; a repeat
          attempt creates no duplicate.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {inventory.error ? <Notice tone="error">{inventory.error}</Notice> : null}
        {!data && inventory.loading ? <p className="text-sm text-admin-fg-muted">Loading the reconciled release list...</p> : null}
        {data ? (
          <>
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant="muted">{data.total} task(s)</Badge>
              <Badge variant="success">{data.eligible} eligible</Badge>
              <Badge variant="warning">{data.held} held</Badge>
              <Badge variant="info">{data.published} published</Badge>
              <Button size="sm" variant="outline" className="ml-auto" disabled={busy || inventory.loading} onClick={() => inventory.reload()}>
                Refresh
              </Button>
            </div>
            <p className="text-xs text-admin-fg-muted">{data.note}</p>

            <details className="rounded-admin-lg border border-admin-border p-3">
              <summary className="cursor-pointer text-xs font-medium">Release counts by profession and letter type ({data.counts.length} row(s))</summary>
              <div className="mt-2 overflow-x-auto">
                <table className={tableClass}>
                  <thead>
                    <tr>
                      <th className={thClass}>Profession</th>
                      <th className={thClass}>Letter type</th>
                      <th className={thClass}>Total</th>
                      <th className={thClass}>Eligible</th>
                      <th className={thClass}>Published</th>
                      <th className={thClass}>Held</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.counts.map((c) => (
                      <tr key={`${c.profession}|${c.letterType}`}>
                        <td className={tdClass}>{c.profession || '(not set)'}</td>
                        <td className={tdClass}>{c.letterType || '(not set)'}</td>
                        <td className={tdClass}>{c.total}</td>
                        <td className={tdClass}>{c.eligible}</td>
                        <td className={tdClass}>{c.published}</td>
                        <td className={tdClass}>{c.held}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </details>

            <div className="flex flex-wrap items-center gap-2">
              <Button size="sm" variant="outline" disabled={!isSuper || busy || selectable.length === 0} onClick={toggleAllEligible}>
                {selectable.length > 0 && selectable.every((i) => selected.has(keyOf(i))) ? 'Clear selection' : `Select all publishable (${selectable.length})`}
              </Button>
              <Button
                size="sm"
                variant="secondary"
                disabled={!isSuper || busy || selectedSelections.length === 0}
                onClick={() => void runPreview(selectedSelections, `Selected ${selectedSelections.length} task(s)`)}
              >
                Preview selected ({selectedSelections.length})
              </Button>
              <Button
                size="sm"
                disabled={!isSuper || busy || items.length === 0}
                onClick={() => void runPreview(items.map((i) => ({ assetId: i.assetId, versionId: i.versionId })), 'All Writing tasks')}
              >
                Preview all for batch release
              </Button>
              {!isSuper ? <span className="text-xs text-admin-fg-muted">Only a Super Admin can approve or publish; anyone with review access can read the list and preview.</span> : null}
            </div>

            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>
                      <input
                        type="checkbox"
                        aria-label="Select all publishable tasks"
                        checked={selectable.length > 0 && selectable.every((i) => selected.has(keyOf(i)))}
                        onChange={toggleAllEligible}
                      />
                    </th>
                    <th className={thClass}>Title</th>
                    <th className={thClass}>Profession / letter type</th>
                    <th className={thClass}>Exact version</th>
                    <th className={thClass}>Practice modes</th>
                    <th className={thClass}>Stage</th>
                    <th className={thClass}>Blocker and next action</th>
                    <th className={thClass}>Findings and checks</th>
                    <th className={thClass}>Stimulus / answer</th>
                    <th className={thClass}>Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {items.map((i) => (
                    <tr key={keyOf(i)}>
                      <td className={tdClass}>
                        <input
                          type="checkbox"
                          aria-label={`Select ${i.title}`}
                          checked={selected.has(keyOf(i))}
                          disabled={!(i.eligible || i.stage === 'published')}
                          onChange={() => toggle(i)}
                        />
                      </td>
                      <td className={tdClass}>
                        <p className="font-medium text-admin-fg-default">{i.title}</p>
                        <p className="text-xs text-admin-fg-muted">{i.internalCode ?? 'no internal code'}</p>
                      </td>
                      <td className={tdClass}>
                        {i.profession || 'Not set'}
                        <span className="block text-xs text-admin-fg-muted">{i.letterTypeLabel} ({i.letterType || 'none'})</span>
                      </td>
                      <td className={tdClass}>
                        v{i.versionNumber} <span className="text-xs text-admin-fg-muted">{i.versionStatus.replace(/_/g, ' ')}</span>
                        <span className="block text-xs text-admin-fg-muted" title={i.contentHash}>
                          {i.versionId.slice(0, 12)} / {i.contentHash.slice(0, 12)}
                        </span>
                      </td>
                      <td className={tdClass}>
                        Computer: {i.computerAvailable ? 'yes' : 'no'}
                        <span className="block">Paper: {i.paperAvailable ? 'yes' : 'no'}</span>
                        <span className="block text-xs text-admin-fg-muted">{i.paperEligibleProfession ? 'Paper-eligible profession' : 'Computer-only profession'}</span>
                      </td>
                      <td className={tdClass}>
                        <Badge variant={STAGE_TONE[i.stage] ?? 'muted'}>{STAGE_LABEL[i.stage] ?? i.stage}</Badge>
                        {i.taskStatus ? <span className="mt-1 block text-xs text-admin-fg-muted">learner task: {i.taskStatus}</span> : null}
                      </td>
                      <td className={tdClass}>
                        <BlockerList item={i} />
                      </td>
                      <td className={tdClass}>
                        <span className="block text-xs text-admin-fg-muted">
                          Review: {i.reviewResult ?? i.reviewRunStatus ?? 'none'}{i.reviewDegraded ? ' (degraded)' : ''}; {i.findings.open} open finding(s): {i.findings.materialBlockers} material, {i.findings.wordingSuggestions} suggestion(s)
                        </span>
                        {i.materialBlockers.length > 0 ? (
                          <details className="mt-1 text-xs">
                            <summary className="cursor-pointer font-medium text-admin-fg-default">Material clinical/factual blockers ({i.materialBlockers.length})</summary>
                            <div className="mt-1"><FindingsList items={i.materialBlockers} /></div>
                          </details>
                        ) : null}
                        {i.wordingSuggestions.length > 0 ? (
                          <details className="mt-1 text-xs">
                            <summary className="cursor-pointer text-admin-fg-muted">Wording suggestions, shown separately ({i.wordingSuggestions.length})</summary>
                            <div className="mt-1"><FindingsList items={i.wordingSuggestions} /></div>
                          </details>
                        ) : null}
                        <span className="mt-1 block text-xs text-admin-fg-muted">
                          Sign-off: {i.signOffState}{i.editorialFlagCount > 0 ? ` (${i.editorialFlagCount} editorial flag(s))` : ''}
                          {i.signOffAllowed || !i.signOffRequired ? '' : i.signOffAutoAllowed ? ` - will record as ${i.suggestedRelationship} / ${i.suggestedFunction}` : ''}
                        </span>
                      </td>
                      <td className={tdClass}>
                        <span className="block text-xs">
                          PDF: {i.stimulusPdfAttached ? 'attached' : 'will be created at publication'}; {i.stimulusPdfPages || '?'} page(s), {i.stimulusPdfReady ? 'ready' : 'check layout'}
                        </span>
                        {i.stimulusPdfProblem ? <span className="block text-xs text-admin-fg-muted">Layout check: {i.stimulusPdfProblem}</span> : null}
                        <span className="block text-xs text-admin-fg-muted">
                          Model Answer: {i.modelAnswerStatus ?? 'not created'}{i.modelAnswerWords ? `, ${i.modelAnswerWords} words` : ''}; candidate-visible after publishing, never in the task prompt or stimulus
                        </span>
                        {i.warnings.length > 0 ? <span className="mt-1 block text-xs text-admin-fg-muted">{i.warnings.join(' ')}</span> : null}
                      </td>
                      <td className={tdClass}>
                        <Button
                          size="sm"
                          variant="outline"
                          disabled={!isSuper || busy}
                          onClick={() => void runPreview([{ assetId: i.assetId, versionId: i.versionId }], `Single task: ${i.title}`)}
                        >
                          Publish single task
                        </Button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {items.length === 0 ? <p className="text-admin-fg-muted">No Writing Factory task exists yet. Generate or import one first.</p> : null}

            {preview ? (
              <div className="space-y-3 rounded-admin-lg border border-admin-border p-3">
                <div className="flex flex-wrap items-center gap-2">
                  <p className="font-medium text-admin-fg-default">Exact preview before publishing</p>
                  <Badge variant="success">{preview.data.eligible} eligible</Badge>
                  <Badge variant="warning">{preview.data.held} held</Badge>
                  <Badge variant="info">{preview.data.published} already published</Badge>
                </div>
                <div className="overflow-x-auto">
                  <table className={tableClass}>
                    <thead>
                      <tr>
                        <th className={thClass}>Title</th>
                        <th className={thClass}>Exact version</th>
                        <th className={thClass}>Profession / letter type</th>
                        <th className={thClass}>Computer / Paper</th>
                        <th className={thClass}>Stimulus PDF</th>
                        <th className={thClass}>Result / blocker and next action</th>
                      </tr>
                    </thead>
                    <tbody>
                      {preview.data.items.map((i) => (
                        <tr key={keyOf(i)}>
                          <td className={tdClass}>{i.title}</td>
                          <td className={tdClass}>v{i.versionNumber} ({i.versionId.slice(0, 12)})</td>
                          <td className={tdClass}>
                            {i.profession || 'Not set'} / {i.letterTypeLabel}
                          </td>
                          <td className={tdClass}>
                            Computer {i.computerAvailable ? 'yes' : 'no'}, Paper {i.paperAvailable ? 'yes' : 'no'}
                          </td>
                          <td className={tdClass}>
                            {i.stimulusPdfPages} page(s), {i.stimulusPdfReady ? 'ready' : 'layout held'}; {i.stimulusPdfAttached ? 'attached' : 'created at publication'}; task once, no Model Answer
                          </td>
                          <td className={tdClass}>
                            <Badge variant={STAGE_TONE[i.stage] ?? 'muted'}>{i.stage}</Badge>
                            {i.blockers.length > 0 ? <div className="mt-1"><BlockerList item={i} /></div> : null}
                            {i.signOffRequired && !i.signOffAllowed && i.signOffAutoAllowed ? (
                              <span className="mt-1 block text-xs text-admin-fg-muted">On confirmation the website editorial sign-off will be recorded from the Factory evidence as {i.suggestedRelationship} / {i.suggestedFunction}.</span>
                            ) : null}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
                <p className="text-xs text-admin-fg-muted">{preview.data.note}</p>
                <label className="flex items-start gap-2 text-xs">
                  <input type="checkbox" checked={confirm} onChange={(e) => setConfirm(e.target.checked)} className="mt-0.5" />
                  <span>
                    I confirm these exact titles, versions, professions, letter types and Computer/Paper availability. Publish {preview.data.eligible} eligible
                    task(s) to Writing Practice; held items remain drafts with their reasons; where shown, record the website editorial sign-off from the Factory
                    evidence (the approval and independent review) as the reader relationship and function above; no override is used and a repeat is safe.
                  </span>
                </label>
                <div className="flex flex-wrap items-center gap-2">
                  {isSuper ? (
                    <Button size="sm" disabled={busy || !confirm} onClick={() => void publishConfirmed()}>
                      Publish {preview.data.eligible} eligible task(s) to Writing Practice
                    </Button>
                  ) : (
                    <p className="text-xs text-admin-fg-muted">Only a Super Admin can publish.</p>
                  )}
                  <Button size="sm" variant="outline" disabled={busy} onClick={() => { setPreview(null); setConfirm(false); }}>
                    Cancel preview
                  </Button>
                </div>
              </div>
            ) : null}

            {results ? (
              <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                <p className="font-medium text-admin-fg-default">Release result</p>
                <p className="text-xs text-admin-fg-muted">{results.message}</p>
                <ul className="space-y-1 text-xs">
                  {results.results.map((r, idx) => (
                    <li key={`${r.assetId}-${idx}`}>
                      <Badge variant={r.ok ? 'success' : 'warning'}>{r.ok ? (r.alreadyPublished ? 'already published (no duplicate)' : 'published') : 'held'}</Badge>{' '}
                      <span className="font-medium">{r.title || r.assetId}</span>
                      {(r.profession || r.letterType) ? <span className="text-admin-fg-muted"> ({r.profession} / {r.letterType})</span> : null}
                      {r.scenarioId ? <span className="text-admin-fg-muted"> task {r.scenarioId}</span> : null}: {r.message}
                      {r.blockers.length > 0 ? (
                        <span className="block pl-4 text-admin-fg-muted">Next: {r.blockers[0].nextAction}</span>
                      ) : null}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}
          </>
        ) : null}
      </CardContent>
    </Card>
  );
}
