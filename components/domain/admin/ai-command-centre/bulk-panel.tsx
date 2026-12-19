'use client';

import { useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccBulkApi, type BulkActionResult, type BulkItem, type BulkSkill, type BulkStage } from '@/lib/api/aicc-bulk';
import type { SpLibraryPreview, SpLibraryPublishResult } from '@/lib/api/aicc-speaking';
import { Notice, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit, useIsSuperAdmin, usd } from './shared';
import { askToSpend } from './spend-confirm-dialog';
import { useAccUrlState } from './url-state';

const STAGES: Record<BulkStage, { label: string; tone: 'success' | 'warning' | 'danger' | 'info' | 'muted' | 'default' }> = {
  importing: { label: 'Importing', tone: 'muted' },
  to_convert: { label: 'Ready to convert', tone: 'default' },
  converting: { label: 'Converting', tone: 'info' },
  failed: { label: 'Failed', tone: 'danger' },
  duplicate: { label: 'Duplicate', tone: 'muted' },
  imported: { label: 'Imported', tone: 'muted' },
  validated: { label: 'Checked - ready for review', tone: 'info' },
  queued: { label: 'Queued', tone: 'default' },
  reviewing: { label: 'Reviewing', tone: 'info' },
  passed: { label: 'Passed', tone: 'success' },
  requires_corrections: { label: 'Requires corrections', tone: 'warning' },
  ready_for_testing: { label: 'Ready for testing', tone: 'info' },
  approved: { label: 'Approved', tone: 'success' },
  published: { label: 'Published', tone: 'success' },
  archived: { label: 'Archived', tone: 'muted' },
};

const PROFILES: Record<BulkSkill, Array<[string, string]>> = {
  writing: [
    ['standard', 'Standard review'],
    ['light', 'Light review'],
    ['deep', 'Deep review'],
  ],
  speaking: [
    ['light', 'Light review (no simulations)'],
    ['standard', 'Standard review (with simulated candidates)'],
    ['deep', 'Deep review'],
  ],
};

const BUSY_STAGES: BulkStage[] = ['importing', 'converting', 'queued', 'reviewing'];
const FILE_TYPES = '.json,application/json,.docx,.pdf,.txt,.md';

/**
 * Bulk upload and batch review for the Writing and Speaking factories (owner feature request, 8 Dec 2026). Every item becomes an ordinary
 * factory item and goes through the same automatic checks, independent review, patient testing (Speaking), approval and publication gates
 * as the single-item screens, which stay unchanged. Progress is stored on the server: closing or refreshing this page loses nothing.
 */
export default function BulkPanel() {
  const url = useAccUrlState();
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const batchId = url.get('batch');
  const [skill, setSkill] = useState<BulkSkill>('writing');
  const [title, setTitle] = useState('');
  const [profession, setProfession] = useState('');
  const [files, setFiles] = useState<File[]>([]);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);
  const [lastResult, setLastResult] = useState<BulkActionResult | null>(null);

  const limits = useAccData(() => aiccBulkApi.limits(), 'limits');
  const list = useAccData(() => aiccBulkApi.list(), 'list');

  async function upload() {
    if (files.length === 0) return;
    setBusy(true);
    setMessage(null);
    try {
      const batch = await aiccBulkApi.create(skill, title.trim(), files, profession.trim());
      setFiles([]);
      setTitle('');
      list.reload();
      url.set({ batch: batch.id });
      setMessage({ tone: 'ok', text: `${batch.total} item(s) uploaded and checked. Review them below.` });
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Bulk upload</CardTitle>
          <CardDescription>
            Upload many Speaking cards, or many Writing tasks (case notes, task and Model Answer), as the factory&apos;s own JSON: one item per file, or many in one
            file (a JSON array, or an object with an &quot;items&quot; array). Each item keeps its profession and its category (Speaking &quot;cardType&quot;, Writing
            &quot;letterType&quot;) and is checked by the free automatic checks at once. Word (.docx), PDF and text files are read now and converted into factory
            items only when you choose Convert documents (one paid model call each; the case notes, tasks and Model Answer are copied word for word). Nothing is
            reviewed or paid for until you choose Review.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          {limits.data ? (
            <p className="text-xs text-admin-fg-muted">
              Limits (admin settings): up to {limits.data.maxItems} items per batch, {limits.data.maxFileMb} MB per file; {limits.data.parallelReviews} review(s) run at the same
              time; converting one document is estimated at {usd(limits.data.convertEstimateUsd)}.
            </p>
          ) : null}
          <div className="flex flex-wrap items-end gap-3">
            <label className="space-y-1">
              <span className="block text-xs text-admin-fg-muted">Factory</span>
              <select className={fieldClass} value={skill} onChange={(e) => setSkill(e.target.value as BulkSkill)} disabled={busy}>
                <option value="writing">Writing Factory</option>
                <option value="speaking">Speaking Factory</option>
              </select>
            </label>
            <label className="min-w-64 flex-1 space-y-1">
              <span className="block text-xs text-admin-fg-muted">Batch name (optional)</span>
              <input className={fieldClass} value={title} onChange={(e) => setTitle(e.target.value)} maxLength={200} disabled={busy} />
            </label>
            <label className="space-y-1">
              <span className="block text-xs text-admin-fg-muted">Profession for Word/PDF files (when the document does not say)</span>
              <input className={fieldClass} value={profession} onChange={(e) => setProfession(e.target.value)} maxLength={32} disabled={busy} placeholder="for example Medicine" />
            </label>
            <label className="space-y-1">
              <span className="block text-xs text-admin-fg-muted">Files (.json, .docx, .pdf, .txt)</span>
              <input
                type="file"
                accept={FILE_TYPES}
                multiple
                disabled={busy || !canEdit}
                onChange={(e) => setFiles(Array.from(e.target.files ?? []))}
                className="block text-sm"
              />
            </label>
            <Button onClick={upload} disabled={busy || !canEdit || files.length === 0}>
              {busy ? 'Uploading and checking...' : `Upload ${files.length || ''} file(s)`}
            </Button>
          </div>
          {!canEdit ? <p className="text-xs text-admin-fg-muted">Uploading needs the Content Editor role.</p> : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Batches</CardTitle>
        </CardHeader>
        <CardContent className="text-sm">
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          {list.data && list.data.items.length === 0 ? <p className="text-admin-fg-muted">No batch yet.</p> : null}
          <div className="flex flex-wrap gap-2">
            {(list.data?.items ?? []).map((b) => (
              <Button key={b.id} size="sm" variant={b.id === batchId ? 'primary' : 'secondary'} onClick={() => url.set({ batch: b.id })}>
                {b.title} ({b.skill}, {b.items})
              </Button>
            ))}
          </div>
        </CardContent>
      </Card>

      {batchId ? (
        <BatchView
          key={batchId}
          batchId={batchId}
          canEdit={canEdit}
          isSuper={isSuper}
          lastResult={lastResult}
          onResult={setLastResult}
          tabHref={url.tabHref}
        />
      ) : null}
    </div>
  );
}

function BatchView({
  batchId,
  canEdit,
  isSuper,
  lastResult,
  onResult,
  tabHref,
}: {
  batchId: string;
  canEdit: boolean;
  isSuper: boolean;
  lastResult: BulkActionResult | null;
  onResult: (r: BulkActionResult | null) => void;
  tabHref: (view: string, values?: Record<string, string | null | undefined>) => string;
}) {
  const batch = useAccData(() => aiccBulkApi.get(batchId), batchId);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [profile, setProfile] = useState('');
  const [practice, setPractice] = useState(true);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);
  const [more, setMore] = useState<File[]>([]);
  const [libPreview, setLibPreview] = useState<SpLibraryPreview | null>(null);
  const [libIds, setLibIds] = useState<string[]>([]);
  const [libConfirm, setLibConfirm] = useState(false);
  const [libResult, setLibResult] = useState<SpLibraryPublishResult | null>(null);

  const data = batch.data;
  const skill = data?.skill ?? 'writing';
  const chosenProfile = profile || PROFILES[skill][0][0];
  const working = (data?.items ?? []).some((i) => BUSY_STAGES.includes(i.stage));

  // While anything is queued or reviewing, the page follows the server every 10 seconds. The state itself lives on the server.
  const { reload } = batch;
  useEffect(() => {
    if (!working) return;
    const t = setInterval(reload, 10_000);
    return () => clearInterval(t);
  }, [working, reload]);

  const ids = useMemo(() => Array.from(selected), [selected]);
  const pick = (stage: BulkStage[]) => (data?.items ?? []).filter((i) => stage.includes(i.stage)).map((i) => i.id);

  async function run(action: () => Promise<BulkActionResult | void>, done: (r: BulkActionResult) => string) {
    setBusy(true);
    setMessage(null);
    try {
      const r = await action();
      if (r) {
        onResult(r);
        setMessage({ tone: r.skipped > 0 ? 'info' : 'ok', text: r.message ?? done(r) });
      }
      setSelected(new Set());
      batch.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  // Review / retry: estimate first, one confirmation for the whole batch, then queue.
  const review = (itemIds: string[] | undefined, retry: boolean) =>
    run(
      async () => {
        if (!retry) {
          const estimate = await aiccBulkApi.review(batchId, { itemIds, profile: chosenProfile, estimateOnly: true });
          const ready = estimate.results.filter((r) => r.ok).length;
          if (ready === 0) return estimate;
          const ok = await askToSpend(
            `Queue ${ready} item(s) for a ${chosenProfile} review? They are reviewed independently, oldest first, a few at a time.`,
            usd(estimate.totalEstimateUsd),
          );
          if (!ok) return;
          return aiccBulkApi.review(batchId, { itemIds, profile: chosenProfile, confirmSpend: true });
        }
        const ok = await askToSpend(
          'Retry the failed items? A failed review gets a fresh copy of the same text, is checked again and is queued again; a failed conversion is run again.',
          null,
        );
        if (!ok) return;
        return aiccBulkApi.retry(batchId, { itemIds, profile: chosenProfile, confirmSpend: true });
      },
      (r) => `${r.succeeded} queued, ${r.skipped} skipped.`,
    );

  // Convert: estimate first, one confirmation for the whole selection, then the ai-worker converts each document.
  const convert = (itemIds: string[] | undefined) =>
    run(
      async () => {
        const estimate = await aiccBulkApi.convert(batchId, { itemIds, estimateOnly: true });
        const ready = estimate.results.filter((r) => r.ok).length;
        if (ready === 0) return estimate;
        const ok = await askToSpend(
          `Convert ${ready} document(s) into factory items? Each is one paid model call; the converted items are then checked for free and wait for your review.`,
          usd(estimate.totalEstimateUsd),
        );
        if (!ok) return;
        return aiccBulkApi.convert(batchId, { itemIds, confirmSpend: true });
      },
      (r) => `${r.succeeded} conversion(s) started, ${r.skipped} skipped.`,
    );

  const addFiles = () =>
    run(
      async () => {
        await aiccBulkApi.addFiles(batchId, more);
        setMore([]);
      },
      () => '',
    );

  // Speaking Library release for the selected items of this batch (owner handoff, 19 Dec 2026): exact preview first, then one
  // confirmed publish of eligible cards to the candidate practice Library only. Held cards keep their exact blocker; a retry is safe.
  const libraryPreview = () =>
    run(
      async () => {
        const chosen = ids;
        setLibIds(chosen);
        const p = await aiccBulkApi.libraryPreview(batchId, chosen);
        setLibPreview(p);
        setLibConfirm(false);
        setLibResult(null);
        setMessage({
          tone: 'info',
          text: `Library preview: ${p.total} exact card version(s) - ${p.eligible} eligible, ${p.held} held, ${p.published} already published. Confirm below to publish the eligible ones only.`,
        });
      },
      () => '',
    );

  const libraryPublish = () =>
    run(
      async () => {
        if (!libConfirm || libIds.length === 0) return;
        const r = await aiccBulkApi.libraryPublish(batchId, libIds, true);
        setLibResult(r);
        setLibPreview(null);
        setLibIds([]);
        setLibConfirm(false);
        setMessage({ tone: r.held + r.failed > 0 ? 'info' : 'ok', text: r.message ?? `${r.published} published, ${r.alreadyPublished} already published, ${r.held} held.` });
      },
      () => '',
    );

  if (batch.error) return <Notice tone="error">{batch.error}</Notice>;
  if (!data) return <p className="text-sm text-admin-fg-muted">Loading the batch...</p>;

  const pct = data.total === 0 ? 0 : Math.round((data.done / data.total) * 100);
  const allSelected = data.items.length > 0 && data.items.every((i) => selected.has(i.id));
  const failedRetryable = pick(['failed']).filter((id) => data.items.find((i) => i.id === id)?.retryable);

  return (
    <Card>
      <CardHeader>
        <CardTitle>{data.title}</CardTitle>
        <CardDescription>
          {data.skill === 'writing' ? 'Writing Factory' : 'Speaking Factory'} batch, created {formatTime(data.createdAt)}. Estimated review cost {usd(data.estimateUsd)}; spent so far{' '}
          {usd(data.spentUsd)}.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

        <div className="space-y-1">
          <div className="h-2 w-full overflow-hidden rounded-full bg-admin-bg-subtle" role="progressbar" aria-valuenow={pct} aria-valuemin={0} aria-valuemax={100}>
            <div className="h-full bg-[var(--admin-primary)]" style={{ width: `${pct}%` }} />
          </div>
          <p className="text-xs text-admin-fg-muted">
            {data.done} of {data.total} settled ({pct}%){working ? ' - updating every 10 seconds' : ''}.
          </p>
          <div className="flex flex-wrap gap-1.5">
            {Object.entries(data.stages).map(([stage, n]) => (
              <Badge key={stage} variant={STAGES[stage as BulkStage]?.tone ?? 'default'}>
                {STAGES[stage as BulkStage]?.label ?? stage}: {n}
              </Badge>
            ))}
          </div>
        </div>

        <div className="flex flex-wrap items-end gap-2 rounded-admin-lg border border-admin-border p-3">
          <label className="space-y-1">
            <span className="block text-xs text-admin-fg-muted">Review profile</span>
            <select className={fieldClass} value={chosenProfile} onChange={(e) => setProfile(e.target.value)} disabled={busy}>
              {PROFILES[skill].map(([v, l]) => (
                <option key={v} value={v}>
                  {l}
                </option>
              ))}
            </select>
          </label>
          <Button size="sm" disabled={busy || ids.length === 0} onClick={() => review(ids, false)}>
            Review selected ({ids.length})
          </Button>
          <Button size="sm" variant="secondary" disabled={busy || pick(['validated']).length === 0} onClick={() => review(pick(['validated']), false)}>
            Review all ready ({pick(['validated']).length})
          </Button>
          <Button size="sm" variant="secondary" disabled={busy || !canEdit || failedRetryable.length === 0} onClick={() => review(ids.length ? ids : failedRetryable, true)}>
            Retry failed ({ids.length ? ids.length : failedRetryable.length})
          </Button>
          {pick(['to_convert']).length > 0 ? (
            <Button size="sm" variant="secondary" disabled={busy || !canEdit} onClick={() => convert(ids.length ? ids : pick(['to_convert']))}>
              Convert documents ({ids.length ? ids.length : pick(['to_convert']).length})
            </Button>
          ) : null}
          {isSuper ? (
            <>
              <Button
                size="sm"
                variant="secondary"
                disabled={busy || ids.length === 0}
                onClick={() => run(() => aiccBulkApi.approve(batchId, ids), (r) => `${r.succeeded} approved, ${r.skipped} not approved.`)}
              >
                Approve selected
              </Button>
              <Button
                size="sm"
                variant="secondary"
                disabled={busy || ids.length === 0}
                onClick={async () => {
                  const ok = await askToSpend(`Publish ${ids.length} selected item(s)? Only approved items that pass every publication gate go live.`, null);
                  if (ok) await run(() => aiccBulkApi.publish(batchId, ids, practice), (r) => `${r.succeeded} published, ${r.skipped} not published.`);
                }}
              >
                Publish selected
              </Button>
              {skill === 'speaking' ? (
                <>
                  <Button size="sm" variant="outline" disabled={busy || ids.length === 0} onClick={() => void libraryPreview()}>
                    Publish Library Batch (preview)
                  </Button>
                  <label className="flex items-center gap-1 text-xs">
                    <input type="checkbox" checked={practice} onChange={(e) => setPractice(e.target.checked)} /> also mark ready for Live Virtual Patient practice
                  </label>
                </>
              ) : null}
            </>
          ) : null}
        </div>

        {lastResult && lastResult.results.some((r) => !r.ok) ? (
          <Notice tone="error">
            <span className="font-medium">Items the last action did not process ({lastResult.results.filter((r) => !r.ok).length}) - exact blocker and next action:</span>
            <ul className="mt-1 list-disc space-y-1 pl-5 text-xs">
              {lastResult.results
                .filter((r) => !r.ok)
                .map((r) => (
                  <li key={r.itemId}>
                    <span className="font-medium">{r.title}</span>: {r.message}
                    {r.nextAction ? <span className="block text-admin-fg-muted">Next: {r.nextAction}</span> : null}
                  </li>
                ))}
            </ul>
          </Notice>
        ) : null}

        {libPreview ? (
          <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
            <p className="font-medium text-admin-fg-default">Library batch preview - exact titles, versions, profession and card category</p>
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Item</th>
                    <th className={thClass}>Exact version</th>
                    <th className={thClass}>Profession</th>
                    <th className={thClass}>Category</th>
                    <th className={thClass}>Stage / blocker and next action</th>
                  </tr>
                </thead>
                <tbody>
                  {libPreview.items.map((i) => (
                    <tr key={`${i.assetId}|${i.versionId}`}>
                      <td className={tdClass}>{i.title}</td>
                      <td className={tdClass}>v{i.versionNumber} ({i.versionId.slice(0, 12)})</td>
                      <td className={tdClass}>{i.profession || 'Not set'}</td>
                      <td className={tdClass}>{i.category}</td>
                      <td className={tdClass}>
                        <Badge variant={i.stage === 'eligible' ? 'success' : i.stage === 'published' ? 'info' : 'warning'}>{i.stage}</Badge>
                        {i.blockers.map((b, n) => (
                          <span key={`${b.code}-${n}`} className="mt-1 block text-xs">
                            {b.message} <span className="text-admin-fg-muted">Next: {b.nextAction}</span>
                          </span>
                        ))}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <p className="text-xs text-admin-fg-muted">{libPreview.note}</p>
            <label className="flex items-start gap-2 text-xs">
              <input type="checkbox" checked={libConfirm} onChange={(e) => setLibConfirm(e.target.checked)} className="mt-0.5" />
              <span>
                I confirm these exact titles, versions, professions and categories. Publish the eligible cards to the candidate Speaking practice Library only; held
                items remain drafts with their reasons; never a mock set; a repeat is safe.
              </span>
            </label>
            <Button size="sm" disabled={busy || !libConfirm} onClick={() => void libraryPublish()}>
              Publish {libPreview.eligible} eligible card(s) to the Library
            </Button>
          </div>
        ) : null}

        {libResult ? (
          <div className="space-y-1 rounded-admin-lg border border-admin-border p-3">
            <p className="font-medium text-admin-fg-default">Library release result: {libResult.message}</p>
            <ul className="space-y-1 text-xs">
              {libResult.results.map((r, n) => (
                <li key={`${r.assetId}-${n}`}>
                  <Badge variant={r.ok ? 'success' : 'warning'}>{r.ok ? (r.alreadyPublished ? 'already published (no duplicate)' : 'published') : 'held'}</Badge>{' '}
                  <span className="font-medium">{r.title || r.assetId}</span>: {r.message}
                  {r.blockers.length > 0 ? <span className="block pl-4 text-admin-fg-muted">Next: {r.blockers[0].nextAction}</span> : null}
                </li>
              ))}
            </ul>
          </div>
        ) : null}

        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>
                  <input
                    type="checkbox"
                    aria-label="Select all items"
                    checked={allSelected}
                    onChange={() => setSelected(allSelected ? new Set() : new Set(data.items.map((i) => i.id)))}
                  />
                </th>
                <th className={thClass}>Item</th>
                <th className={thClass}>Profession / type</th>
                <th className={thClass}>Status</th>
                <th className={thClass}>Estimate</th>
                <th className={thClass}>Spent</th>
                <th className={thClass}>Report</th>
              </tr>
            </thead>
            <tbody>
              {data.items.map((i) => (
                <ItemRow
                  key={i.id}
                  item={i}
                  skill={skill}
                  checked={selected.has(i.id)}
                  onToggle={() => {
                    const next = new Set(selected);
                    if (next.has(i.id)) next.delete(i.id);
                    else next.add(i.id);
                    setSelected(next);
                  }}
                  tabHref={tabHref}
                />
              ))}
            </tbody>
          </table>
        </div>

        {canEdit ? (
          <div className="flex flex-wrap items-end gap-2 border-t border-admin-border pt-3">
            <label className="space-y-1">
              <span className="block text-xs text-admin-fg-muted">
                Add files to this batch. A corrected file with the SAME name replaces that file&apos;s items that failed to import.
              </span>
              <input type="file" accept={FILE_TYPES} multiple disabled={busy} onChange={(e) => setMore(Array.from(e.target.files ?? []))} className="block text-sm" />
            </label>
            <Button size="sm" variant="secondary" disabled={busy || more.length === 0} onClick={addFiles}>
              Add {more.length || ''} file(s)
            </Button>
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}

function ItemRow({
  item,
  skill,
  checked,
  onToggle,
  tabHref,
}: {
  item: BulkItem;
  skill: BulkSkill;
  checked: boolean;
  onToggle: () => void;
  tabHref: (view: string, values?: Record<string, string | null | undefined>) => string;
}) {
  const stage = STAGES[item.stage] ?? { label: item.stage, tone: 'default' as const };
  return (
    <tr>
      <td className={tdClass}>
        <input type="checkbox" aria-label={`Select ${item.title}`} checked={checked} onChange={onToggle} />
      </td>
      <td className={tdClass}>
        <p className="font-medium text-admin-fg-default">{item.title}</p>
        <p className="text-xs text-admin-fg-muted">
          {item.fileName} #{item.index}
          {item.versionNumber ? ` - version ${item.versionNumber}` : ''}
          {item.retries > 0 ? ` - retried ${item.retries}x` : ''}
        </p>
      </td>
      <td className={tdClass}>
        {item.profession ?? 'Not set'}
        <span className="block text-xs text-admin-fg-muted">{item.category ?? ''}</span>
      </td>
      <td className={tdClass}>
        <Badge variant={stage.tone}>{stage.label}</Badge>
        {item.detail ? <p className="mt-1 max-w-md text-xs text-admin-fg-muted">{item.detail}</p> : null}
        {item.nextAction ? <p className="mt-1 max-w-md text-xs text-admin-fg-muted">Next: {item.nextAction}</p> : null}
      </td>
      <td className={tdClass}>{item.estimateUsd != null ? usd(item.estimateUsd) : 'Not available'}</td>
      <td className={tdClass}>{usd(item.spentUsd)}</td>
      <td className={tdClass}>
        {item.assetId ? (
          <Link className="text-xs underline" href={tabHref(skill, { asset: item.assetId, version: item.versionId })}>
            Open item
          </Link>
        ) : item.duplicateOfAssetId ? (
          <Link className="text-xs underline" href={tabHref(skill, { asset: item.duplicateOfAssetId })}>
            Open existing
          </Link>
        ) : null}
        {item.versionId && ['passed', 'requires_corrections', 'ready_for_testing', 'approved', 'published', 'failed'].includes(item.stage) ? (
          <Link className="ml-2 text-xs underline" href={tabHref('review', { version: item.versionId })}>
            Review report
          </Link>
        ) : null}
      </td>
    </tr>
  );
}
