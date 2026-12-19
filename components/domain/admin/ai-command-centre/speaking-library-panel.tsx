'use client';

import { useMemo, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import { speakingApi, type SpLibraryAuditRow, type SpLibraryItem, type SpLibraryPreview, type SpLibraryPublishResult, type SpLibrarySelection } from '@/lib/api/aicc-speaking';
import { Notice, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useIsSuperAdmin } from './shared';

const STAGE_TONE: Record<string, 'success' | 'warning' | 'info' | 'muted'> = {
  eligible: 'success',
  held: 'warning',
  published: 'info',
};

const STAGE_LABEL: Record<string, string> = {
  eligible: 'Eligible to publish',
  held: 'Held - see blocker',
  published: 'Published (no-op on retry)',
};

function keyOf(item: { assetId: string; versionId: string }): string {
  return `${item.assetId}|${item.versionId}`;
}

function BlockerList({ item }: { item: SpLibraryItem }) {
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

/**
 * Speaking Library release (owner handoff, 19 Dec 2026): every Speaking scenario reconciled by stable asset id and exact current version,
 * with profession, existing card category, eligibility, the exact blocker and next action, a total per profession/category, an exact preview
 * before confirmation, one confirmed release of eligible cards to the candidate practice Library only (never a mock set), a safe repeat
 * attempt and per-card audit/withdraw. It reuses the recorded review and audio coverage; it regenerates nothing and runs no paid check.
 */
export default function SpeakingLibraryPanel() {
  const isSuper = useIsSuperAdmin();
  const [includeExcluded, setIncludeExcluded] = useState(false);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [preview, setPreview] = useState<{ items: SpLibrarySelection[]; data: SpLibraryPreview } | null>(null);
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'ok' | 'error' | 'info'; text: string } | null>(null);
  const [results, setResults] = useState<SpLibraryPublishResult | null>(null);
  const [historyFor, setHistoryFor] = useState<string | null>(null);
  const [history, setHistory] = useState<SpLibraryAuditRow[] | null>(null);
  const [withdrawFor, setWithdrawFor] = useState<string | null>(null);
  const [withdrawReason, setWithdrawReason] = useState('');

  const inventory = useAccData(
    () => speakingApi.libraryInventory(includeExcluded),
    `sp-library:${includeExcluded}`,
  );
  const data = inventory.data;
  const items = data?.items ?? [];
  const libraryItems = useMemo(() => items.filter((i) => i.channel === 'library'), [items]);
  const selectable = useMemo(
    () => libraryItems.filter((i) => i.eligible || i.stage === 'published'),
    [libraryItems],
  );

  function toggle(item: SpLibraryItem) {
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

  const selectedItems = libraryItems.filter((i) => selected.has(keyOf(i)));
  const selectedSelections: SpLibrarySelection[] = selectedItems.map((i) => ({ assetId: i.assetId, versionId: i.versionId }));

  async function runPreview(selections: SpLibrarySelection[], label: string) {
    if (selections.length === 0) return;
    setBusy(true);
    setMessage(null);
    setResults(null);
    try {
      const p = await speakingApi.libraryPreview(selections);
      setPreview({ items: selections, data: p });
      setConfirm(false);
      setMessage({
        tone: 'info',
        text: `${label}: preview of ${p.items.length} exact card version(s) - ${p.eligible} eligible, ${p.held} held, ${p.published} already published. Confirm below to publish the eligible ones only.`,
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
      const r = await speakingApi.libraryPublish(preview.items, true);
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

  async function toggleHistory(item: SpLibraryItem) {
    const key = keyOf(item);
    if (historyFor === key) {
      setHistoryFor(null);
      setHistory(null);
      return;
    }
    setHistoryFor(key);
    setHistory(null);
    setWithdrawFor(null);
    setWithdrawReason('');
    try {
      const h = await speakingApi.libraryHistory(item.versionId);
      setHistory(h.items);
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    }
  }

  async function withdraw(item: SpLibraryItem) {
    if (!withdrawReason.trim()) return;
    setBusy(true);
    setMessage(null);
    try {
      await aiCommandCentreApi.unpublish(item.versionId, true, withdrawReason.trim());
      setMessage({ tone: 'ok', text: `Withdrew "${item.title}" from the candidate Library (version ${item.versionNumber}). It can be restored by rollback or a new reviewed version.` });
      setWithdrawFor(null);
      setWithdrawReason('');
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
        <CardTitle>Library release</CardTitle>
        <CardDescription>
          Every Speaking scenario in the Factory, reconciled by stable asset id and exact current version (not by the rows of a bulk upload batch).
          Each row shows the exact profession, existing platform card category, review evidence, recorded profession-level audio coverage and the one next
          action for any blocker. Mock-bank cards are kept out of the Library. Publish eligible cards only; held cards stay drafts; a repeat attempt is a
          no-op, never a duplicate. No content is regenerated and no paid check is run.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {inventory.error ? <Notice tone="error">{inventory.error}</Notice> : null}

        {!data && inventory.loading ? <p className="text-sm text-admin-fg-muted">Loading the reconciled Library list...</p> : null}
        {data ? (
          <>
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant="muted">{data.total} Library card(s)</Badge>
              <Badge variant="success">{data.eligible} eligible</Badge>
              <Badge variant="warning">{data.held} held</Badge>
              <Badge variant="info">{data.published} published</Badge>
              <Badge variant="muted">{data.excludedMock} mock card(s) excluded</Badge>
              {data.excludedLegacy > 0 ? <Badge variant="muted">{data.excludedLegacy} older Factory card(s) outside the Library set</Badge> : null}
              <span className="text-xs text-admin-fg-muted">
                Current live route: {data.route || 'unknown'}; recorded audio coverage {data.audioRequired ? `${data.neededPerProfession} cards per profession` : 'rule off'}.
              </span>
              <label className="ml-auto flex items-center gap-2 text-xs">
                <input type="checkbox" checked={includeExcluded} onChange={(e) => setIncludeExcluded(e.target.checked)} /> Show excluded mock and older Factory cards too
              </label>
              <Button size="sm" variant="outline" disabled={busy || inventory.loading} onClick={() => inventory.reload()}>
                Refresh
              </Button>
            </div>

            <details className="rounded-admin-lg border border-admin-border p-3">
              <summary className="cursor-pointer text-xs font-medium">Library counts by profession and category ({data.counts.length} row(s))</summary>
              <div className="mt-2 overflow-x-auto">
                <table className={tableClass}>
                  <thead>
                    <tr>
                      <th className={thClass}>Profession</th>
                      <th className={thClass}>Category</th>
                      <th className={thClass}>Total</th>
                      <th className={thClass}>Eligible</th>
                      <th className={thClass}>Published</th>
                      <th className={thClass}>Held</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.counts.map((c) => (
                      <tr key={`${c.profession}|${c.category}`}>
                        <td className={tdClass}>{c.profession || '(not set)'}</td>
                        <td className={tdClass}>{c.category}</td>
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
                onClick={() => void runPreview(selectedSelections, `Selected ${selectedSelections.length} card(s)`)}
              >
                Preview selected ({selectedSelections.length})
              </Button>
              <Button
                size="sm"
                disabled={!isSuper || busy || libraryItems.length === 0}
                onClick={() => void runPreview(libraryItems.map((i) => ({ assetId: i.assetId, versionId: i.versionId })), 'All Library cards')}
              >
                Publish Library Batch (preview all)
              </Button>
              {!isSuper ? <span className="text-xs text-admin-fg-muted">Only a Super Admin can publish to the Library; anyone with review access can read the list and preview.</span> : null}
            </div>

            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>
                      <input
                        type="checkbox"
                        aria-label="Select all publishable cards"
                        checked={selectable.length > 0 && selectable.every((i) => selected.has(keyOf(i)))}
                        onChange={toggleAllEligible}
                      />
                    </th>
                    <th className={thClass}>Title</th>
                    <th className={thClass}>Profession / category</th>
                    <th className={thClass}>Exact version</th>
                    <th className={thClass}>Stage</th>
                    <th className={thClass}>Blocker and next action</th>
                    <th className={thClass}>Checks and evidence</th>
                    <th className={thClass}>Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {items.map((i) => {
                    const k = keyOf(i);
                    const isMock = i.channel !== 'library';
                    return (
                      <tr key={k} className={isMock ? 'opacity-60' : undefined}>
                        <td className={tdClass}>
                          <input
                            type="checkbox"
                            aria-label={`Select ${i.title}`}
                            checked={selected.has(k)}
                            disabled={isMock || !(i.eligible || i.stage === 'published')}
                            onChange={() => toggle(i)}
                          />
                        </td>
                        <td className={tdClass}>
                          <p className="font-medium text-admin-fg-default">{i.title}</p>
                          <p className="text-xs text-admin-fg-muted">
                            {i.cardType || 'no card type'} / {i.difficulty || 'no difficulty'}
                            {i.channel === 'library' ? '' : ` / MOCK EXCLUDED (${i.mockSignals.join(', ')})`}
                          </p>
                        </td>
                        <td className={tdClass}>
                          {i.profession || 'Not set'}
                          <span className="block text-xs text-admin-fg-muted">{i.category}</span>
                        </td>
                        <td className={tdClass}>
                          v{i.versionNumber} <span className="text-xs text-admin-fg-muted">{i.versionStatus.replace(/_/g, ' ')}</span>
                          <span className="block text-xs text-admin-fg-muted" title={i.contentHash}>
                            {i.versionId.slice(0, 12)} / {i.contentHash.slice(0, 12)}
                          </span>
                        </td>
                        <td className={tdClass}>
                          {isMock ? <Badge variant="muted">Excluded mock</Badge> : <Badge variant={STAGE_TONE[i.stage] ?? 'muted'}>{STAGE_LABEL[i.stage] ?? i.stage}</Badge>}
                          {i.linkedCardId ? (
                            <span className="mt-1 block text-xs text-admin-fg-muted">
                              card {i.linkedCardId.slice(0, 12)} {i.linkedCardStatus ?? ''} / {i.linkedCardCategory ?? i.category}
                            </span>
                          ) : null}
                        </td>
                        <td className={tdClass}>
                          <BlockerList item={i} />
                        </td>
                        <td className={tdClass}>
                          <span className="block text-xs text-admin-fg-muted">
                            Review: {i.reviewResult ?? i.reviewStatus ?? 'none'}{i.reviewDegraded ? ' (degraded)' : ''} / open findings {i.openFindings.critical}C {i.openFindings.high}H {i.openFindings.medium}M {i.openFindings.low}L
                          </span>
                          <span className="block text-xs text-admin-fg-muted">
                            Audio coverage: {i.audioCovered ? 'covered' : 'not covered'} on this route ({i.audioHave} of {i.audioNeeded})
                          </span>
                          <span className="block text-xs text-admin-fg-muted">
                            Dialogue test: {i.dialogueTestRequired ? (i.textTestPassed ? 'required, passed' : 'required (flagged risk), not passed') : 'optional for routine card'}
                          </span>
                          <span className="block text-xs text-admin-fg-muted">
                            Exposure {i.exposureOk ? 'pass' : 'fail'} / voice licence {i.licenceOk ? 'ok' : i.licenceReason ?? 'not ok'} / recorded cost {i.spentUsd > 0 ? `USD ${i.spentUsd.toFixed(3)}` : 'none'}
                          </span>
                          {i.dialogueTestReasons.length > 0 ? (
                            <details className="mt-1 text-xs text-admin-fg-muted">
                              <summary className="cursor-pointer">Flagged disclosure/behaviour risk reason(s)</summary>
                              <ul className="mt-1 list-disc space-y-0.5 pl-4">
                                {i.dialogueTestReasons.map((r, n) => (
                                  <li key={n}>{r}</li>
                                ))}
                              </ul>
                            </details>
                          ) : null}
                          {i.warnings.length > 0 ? (
                            <span className="mt-1 block text-xs text-admin-fg-muted">{i.warnings.join(' ')}</span>
                          ) : null}
                        </td>
                        <td className={tdClass}>
                          <div className="flex flex-col items-start gap-1">
                            {!isMock ? (
                              <Button size="sm" variant="outline" disabled={!isSuper || busy} onClick={() => void runPreview([{ assetId: i.assetId, versionId: i.versionId }], `Single card: ${i.title}`)}>
                                Publish single card
                              </Button>
                            ) : null}
                            <Button size="sm" variant="outline" onClick={() => void toggleHistory(i)}>
                              {historyFor === k ? 'Hide audit' : 'Audit'}
                            </Button>
                          </div>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
            {items.length === 0 ? <p className="text-admin-fg-muted">No Speaking scenario is in the Factory yet.</p> : null}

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
                        <th className={thClass}>Profession</th>
                        <th className={thClass}>Existing / intended card category</th>
                        <th className={thClass}>Result / blocker and next action</th>
                      </tr>
                    </thead>
                    <tbody>
                      {preview.data.items.map((i) => (
                        <tr key={keyOf(i)}>
                          <td className={tdClass}>{i.title}</td>
                          <td className={tdClass}>
                            v{i.versionNumber} ({i.versionId.slice(0, 12)})
                          </td>
                          <td className={tdClass}>{i.profession || 'Not set'}</td>
                          <td className={tdClass}>{i.category}</td>
                          <td className={tdClass}>
                            <Badge variant={STAGE_TONE[i.stage] ?? 'muted'}>{i.stage}</Badge>
                            {i.blockers.length > 0 ? <div className="mt-1"><BlockerList item={i} /></div> : null}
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
                    I confirm these exact titles, versions, professions and categories. Publish {preview.data.eligible} eligible card(s) to the candidate Speaking practice
                    Library only; held cards remain drafts with their reasons; this never places a card in a mock set and a repeat is safe.
                  </span>
                </label>
                <div className="flex flex-wrap items-center gap-2">
                  {isSuper ? (
                    <Button size="sm" disabled={busy || !confirm} onClick={() => void publishConfirmed()}>
                      Publish {preview.data.eligible} eligible card(s) to the Library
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
                      {(r.profession || r.category) ? <span className="text-admin-fg-muted"> ({r.profession} / {r.category})</span> : null}
                      {r.cardId ? <span className="text-admin-fg-muted"> card {r.cardId.slice(0, 12)}</span> : null}: {r.message}
                      {r.blockers.length > 0 ? (
                        <span className="block pl-4 text-admin-fg-muted">Next: {r.blockers[0].nextAction}</span>
                      ) : null}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}

            {historyFor ? (
              <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                <p className="font-medium text-admin-fg-default">Per-card audit trail</p>
                {history === null ? (
                  <p className="text-xs text-admin-fg-muted">Loading the audit trail...</p>
                ) : history.length === 0 ? (
                  <p className="text-xs text-admin-fg-muted">No audit event recorded for this version yet.</p>
                ) : (
                  <div className="overflow-x-auto">
                    <table className={tableClass}>
                      <thead>
                        <tr>
                          <th className={thClass}>When</th>
                          <th className={thClass}>Action</th>
                          <th className={thClass}>Actor</th>
                          <th className={thClass}>Reason / summary</th>
                        </tr>
                      </thead>
                      <tbody>
                        {history.map((h) => (
                          <tr key={h.seq}>
                            <td className={tdClass}>{formatTime(h.occurredAt)}</td>
                            <td className={tdClass}>{h.action}</td>
                            <td className={tdClass}>{h.actorName ?? '-'}</td>
                            <td className={tdClass}>
                              {h.reason ?? ''} {h.summary ? <span className="block text-xs text-admin-fg-muted">{h.summary}</span> : null}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                )}
                {(() => {
                  const item = items.find((i) => keyOf(i) === historyFor);
                  if (!item || !item.isPublished || !isSuper) return null;
                  const open = withdrawFor === historyFor;
                  return (
                    <div className="space-y-2 border-t border-admin-border pt-2">
                      <p className="text-xs text-admin-fg-muted">
                        Withdrawing unpublishes the platform card for this exact version and records it in the audit trail; a previously published version can be restored
                        by rollback from the asset&apos;s version workflow.
                      </p>
                      {open ? (
                        <div className="flex flex-wrap items-end gap-2">
                          <label className="space-y-1 text-xs">
                            <span className="block text-admin-fg-muted">Reason for withdrawing</span>
                            <input className={`${fieldClass} w-72`} value={withdrawReason} onChange={(e) => setWithdrawReason(e.target.value)} maxLength={300} />
                          </label>
                          <Button size="sm" variant="outline" disabled={busy || withdrawReason.trim().length < 3} onClick={() => void withdraw(item)}>
                            Confirm withdraw
                          </Button>
                          <Button size="sm" variant="outline" disabled={busy} onClick={() => setWithdrawFor(null)}>
                            Cancel
                          </Button>
                        </div>
                      ) : (
                        <Button size="sm" variant="outline" disabled={busy} onClick={() => setWithdrawFor(historyFor)}>
                          Withdraw from Library...
                        </Button>
                      )}
                    </div>
                  );
                })()}
              </div>
            ) : null}
          </>
        ) : null}
      </CardContent>
    </Card>
  );
}
