'use client';

import { useMemo, useState, type FormEvent, type ReactNode } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccAssetDetail } from '@/lib/api/ai-command-centre';
import {
  EXPORTABLE_STATUSES,
  aiccLibraryApi,
  saveBlob,
  zipBlob,
  type LibAssembleInput,
  type LibAssemblyPlan,
  type LibBulkItem,
  type LibComparison,
  type LibCoverageReport,
  type LibCurrencyScan,
  type LibDuplicateBatch,
  type LibDuplicateReport,
  type LibExportFormat,
  type LibExportPart,
  type LibFidelityRecord,
  type LibFidelityReport,
  type LibGapRequest,
  type LibSearchItem,
  type LibSearchParams,
  type LibVersionWhereUsed,
} from '@/lib/api/aicc-library';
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
  useIsSuperAdmin,
} from './shared';
import TeachingPdfButtons from './teaching-pdf-buttons';

type Msg = { tone: 'error' | 'ok'; text: string } | null;

const SKILLS = ['writing', 'speaking', 'reading', 'listening'] as const;
const PAGE = 25;
const FORMATS: Array<{ id: LibExportFormat; label: string }> = [
  { id: 'pdf', label: 'PDF' },
  { id: 'docx', label: 'Editable document (.docx)' },
  { id: 'json', label: 'JSON with metadata' },
  { id: 'markdown', label: 'Markdown' },
];

/** One place that runs an action, shows its outcome and never swallows an error. */
function useAct() {
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<Msg>(null);

  async function act<T>(label: string, fn: () => Promise<T>, okText?: (value: T) => string): Promise<T | undefined> {
    setBusy(true);
    setMessage(null);
    try {
      const value = await fn();
      setMessage({ tone: 'ok', text: okText ? okText(value) : `${label} done.` });
      return value;
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
      return undefined;
    } finally {
      setBusy(false);
    }
  }

  return { busy, message, setMessage, act };
}

function splitList(text: string): string[] {
  return text
    .split(/[\n,]/)
    .map((part) => part.trim())
    .filter(Boolean);
}

const percent = (value: number) => `${Math.round(value * 100)}%`;

function Label({ text, children, className = '' }: { text: string; children: ReactNode; className?: string }) {
  return (
    <label className={`block text-xs font-medium text-admin-fg-muted ${className}`}>
      {text}
      <span className="mt-1 block">{children}</span>
    </label>
  );
}

function BulkResults({ items }: { items: LibBulkItem[] }) {
  if (items.length === 0) return null;
  return (
    <ul className="space-y-1 text-sm" aria-label="Results per item">
      {items.map((item) => (
        <li key={item.id} className="flex items-start gap-2">
          <Badge variant={item.ok ? 'success' : 'danger'}>{item.ok ? 'done' : 'refused'}</Badge>
          <span>
            <span className="font-mono text-xs text-admin-fg-muted">{item.id}</span> {item.message}
          </span>
        </li>
      ))}
    </ul>
  );
}

function DuplicateMatches({ report }: { report: LibDuplicateReport }) {
  return (
    <div className="space-y-2 text-sm">
      <p>
        <Badge variant={report.flagged ? 'warning' : 'success'}>{report.flagged ? 'possible duplicates' : 'no near-duplicates'}</Badge>{' '}
        <span className="text-admin-fg-muted">
          threshold {percent(report.threshold)}, {report.comparedAssets} assets compared{report.truncated ? ' (the bank is larger than the comparison limit)' : ''}
        </span>
        {report.overrideRecorded ? (
          <>
            {' '}
            <Badge variant="info">Super Admin override recorded</Badge>
          </>
        ) : null}
      </p>
      {report.matches.length > 0 ? (
        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Asset</th>
                <th className={thClass}>Type</th>
                <th className={thClass}>Version</th>
                <th className={thClass}>Same</th>
                <th className={thClass}>Live</th>
              </tr>
            </thead>
            <tbody>
              {report.matches.map((m) => (
                <tr key={m.versionId}>
                  <td className={tdClass}>{m.title}</td>
                  <td className={tdClass}>{m.assetType}</td>
                  <td className={tdClass}>
                    v{m.versionNumber} <StatusBadge status={m.status} />
                  </td>
                  <td className={tdClass}>{percent(m.similarity)}</td>
                  <td className={tdClass}>{m.isPublished ? <Badge variant="success">published</Badge> : <span className="text-admin-fg-muted">-</span>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : null}
    </div>
  );
}

// ── Search, selection, version tools ────────────────────────────────────────

interface Filters {
  q: string;
  skill: string;
  profession: string;
  topic: string;
  assetType: string;
  difficulty: string;
  status: string;
  approval: string;
  target: string;
  model: string;
  author: string;
  includeArchived: boolean;
}

const EMPTY_FILTERS: Filters = {
  q: '', skill: '', profession: '', topic: '', assetType: '', difficulty: '', status: '', approval: '', target: '', model: '', author: '', includeArchived: false,
};

function SearchSection() {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const [form, setForm] = useState<Filters>(EMPTY_FILTERS);
  const [applied, setApplied] = useState<Filters>(EMPTY_FILTERS);
  const [skip, setSkip] = useState(0);
  const params: LibSearchParams = { ...applied, q: applied.q || undefined, skip, take: PAGE };
  const search = useAccData(() => aiccLibraryApi.search(params), `${JSON.stringify(applied)}|${skip}`);

  const [selected, setSelected] = useState<Record<string, LibSearchItem>>({});
  const selectedItems = Object.values(selected);
  const bulk = useAct();
  const [bulkReason, setBulkReason] = useState('');
  const [bulkFormat, setBulkFormat] = useState<LibExportFormat>('pdf');
  const [bulkResults, setBulkResults] = useState<LibBulkItem[]>([]);
  const [batch, setBatch] = useState<LibDuplicateBatch | null>(null);

  const [focus, setFocus] = useState<LibSearchItem | null>(null);
  const [versionId, setVersionId] = useState('');
  const assetDetail = useAccData<AccAssetDetail | null>(
    () => (focus ? aiCommandCentreApi.asset(focus.assetId) : Promise.resolve(null)),
    `asset:${focus?.assetId ?? 'none'}`,
  );
  const versions = assetDetail.data && focus && assetDetail.data.asset.id === focus.assetId ? assetDetail.data.versions : [];
  const chosenVersion = versions.find((v) => v.id === versionId);
  const canExport = chosenVersion ? (EXPORTABLE_STATUSES as readonly string[]).includes(chosenVersion.status) : false;
  // A Writing or Speaking draft can still be exported, as a review copy marked DRAFT - NOT APPROVED in the content and the file name.
  const draftExport = !canExport && !!chosenVersion && (focus?.skill === 'writing' || focus?.skill === 'speaking');
  const [exportPart, setExportPart] = useState<LibExportPart | ''>('');

  const whereUsed = useAccData<LibVersionWhereUsed | null>(
    () => (versionId ? aiccLibraryApi.whereUsed(versionId) : Promise.resolve(null)),
    `wu:${versionId || 'none'}`,
  );
  const lastFidelity = useAccData<{ record: LibFidelityRecord | null } | null>(
    () => (versionId ? aiccLibraryApi.lastFidelity(versionId) : Promise.resolve(null)),
    `lf:${versionId || 'none'}`,
  );

  const tools = useAct();
  const [fidelity, setFidelity] = useState<{ versionId: string; report: LibFidelityReport } | null>(null);
  const [dup, setDup] = useState<{ versionId: string; report: LibDuplicateReport } | null>(null);
  const [overrideReason, setOverrideReason] = useState('');
  const [compareFrom, setCompareFrom] = useState('');
  const [compareTo, setCompareTo] = useState('');
  const [comparison, setComparison] = useState<{ key: string; result: LibComparison } | null>(null);

  function openItem(item: LibSearchItem) {
    setFocus(item);
    setVersionId(item.currentVersionId);
    setFidelity(null);
    setDup(null);
    setComparison(null);
    setCompareFrom('');
    setCompareTo(item.currentVersionId);
    tools.setMessage(null);
  }

  function toggle(item: LibSearchItem) {
    setSelected((current) => {
      const next = { ...current };
      if (next[item.assetId]) delete next[item.assetId];
      else next[item.assetId] = item;
      return next;
    });
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    setApplied(form);
    setSkip(0);
  }

  const total = search.data?.total ?? 0;
  const items = search.data?.items ?? [];
  const set = (key: Exclude<keyof Filters, 'includeArchived'>) => (event: { target: { value: string } }) =>
    setForm((f) => ({ ...f, [key]: event.target.value }));
  const lastRecord = lastFidelity.data?.record && lastFidelity.data.record.versionId === versionId ? lastFidelity.data.record : null;
  const comparisonKey = `${compareFrom}|${compareTo}`;

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Universal library search</CardTitle>
          <CardDescription>
            Search every asset by skill, profession, topic, task type, difficulty, author, model, status, approval and publication target. Open one to export it,
            check its text against every format, see where it is used, check duplicates or compare versions.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <form onSubmit={submit} className="grid gap-2 md:grid-cols-4">
            <Label text="Text, id or title">
              <input className={fieldClass} value={form.q} onChange={set('q')} />
            </Label>
            <Label text="Skill">
              <select className={fieldClass} value={form.skill} onChange={set('skill')}>
                <option value="">All skills</option>
                {SKILLS.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </Label>
            <Label text="Profession">
              <input className={fieldClass} value={form.profession} onChange={set('profession')} />
            </Label>
            <Label text="Topic or specialty">
              <input className={fieldClass} value={form.topic} onChange={set('topic')} />
            </Label>
            <Label text="Task or asset type">
              <input className={fieldClass} value={form.assetType} onChange={set('assetType')} />
            </Label>
            <Label text="Difficulty">
              <input className={fieldClass} value={form.difficulty} onChange={set('difficulty')} />
            </Label>
            <Label text="Status of the current version">
              <input className={fieldClass} placeholder="e.g. approved" value={form.status} onChange={set('status')} />
            </Label>
            <Label text="Human approval">
              <select className={fieldClass} value={form.approval} onChange={set('approval')}>
                <option value="">Any</option>
                <option value="approved">Has an approval</option>
                <option value="none">No approval yet</option>
              </select>
            </Label>
            <Label text="Publication target (kind or kind:ref)">
              <input className={fieldClass} value={form.target} onChange={set('target')} />
            </Label>
            <Label text="Model (part of the name)">
              <input className={fieldClass} value={form.model} onChange={set('model')} />
            </Label>
            <Label text="Author (user id)">
              <input className={fieldClass} value={form.author} onChange={set('author')} />
            </Label>
            <label className="flex items-end gap-2 pb-2 text-xs font-medium text-admin-fg-muted">
              <input type="checkbox" checked={form.includeArchived} onChange={(e) => setForm((f) => ({ ...f, includeArchived: e.target.checked }))} />
              Include archived
            </label>
            <div className="flex gap-2 md:col-span-4">
              <Button type="submit" size="sm" disabled={search.loading}>
                Search
              </Button>
              <Button
                type="button"
                variant="outline"
                size="sm"
                onClick={() => {
                  setForm(EMPTY_FILTERS);
                  setApplied(EMPTY_FILTERS);
                  setSkip(0);
                }}
              >
                Clear
              </Button>
            </div>
          </form>

          {search.error ? <Notice tone="error">{search.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>
                    <span className="sr-only">Select</span>
                  </th>
                  <th className={thClass}>Title</th>
                  <th className={thClass}>Skill and type</th>
                  <th className={thClass}>Profession, topic, difficulty</th>
                  <th className={thClass}>Current</th>
                  <th className={thClass}>Live at</th>
                  <th className={thClass}>Model</th>
                  <th className={thClass}>Updated</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {items.map((item) => (
                  <tr key={item.assetId}>
                    <td className={tdClass}>
                      <input type="checkbox" aria-label={`Select ${item.title}`} checked={Boolean(selected[item.assetId])} onChange={() => toggle(item)} />
                    </td>
                    <td className={tdClass}>
                      {item.title}
                      {item.isArchived ? (
                        <Badge variant="muted" className="ml-2">
                          archived
                        </Badge>
                      ) : null}
                      {item.requiresSecondApproval ? (
                        <Badge variant="info" className="ml-2">
                          two approvals
                        </Badge>
                      ) : null}
                    </td>
                    <td className={tdClass}>
                      {item.skill} / {item.assetType}
                    </td>
                    <td className={tdClass}>
                      {[item.profession, item.topic, item.difficulty].filter(Boolean).join(' / ') || <span className="text-admin-fg-muted">-</span>}
                    </td>
                    <td className={tdClass}>
                      v{item.currentVersionNumber} <StatusBadge status={item.currentStatus} />
                      <span className="block text-xs text-admin-fg-muted">{item.approvalCount} approval(s)</span>
                    </td>
                    <td className={tdClass}>
                      {item.targets.length === 0 ? <span className="text-admin-fg-muted">-</span> : item.targets.map((t) => (
                        <span key={t} className="block text-xs">
                          {t}
                        </span>
                      ))}
                    </td>
                    <td className={tdClass}>{item.model ?? <span className="text-admin-fg-muted">-</span>}</td>
                    <td className={tdClass}>{formatTime(item.updatedAt)}</td>
                    <td className={tdClass}>
                      <Button variant="outline" size="sm" onClick={() => openItem(item)}>
                        Open
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!search.loading && items.length === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No assets match.</p> : null}
          </div>
          <div className="flex flex-wrap items-center gap-2 text-sm">
            <Button variant="outline" size="sm" disabled={skip === 0 || search.loading} onClick={() => setSkip(Math.max(0, skip - PAGE))}>
              Previous
            </Button>
            <Button variant="outline" size="sm" disabled={skip + PAGE >= total || search.loading} onClick={() => setSkip(skip + PAGE)}>
              Next
            </Button>
            <span className="text-admin-fg-muted">
              {total === 0 ? '0 assets' : `${skip + 1} to ${Math.min(skip + PAGE, total)} of ${total}`}
            </span>
          </div>
        </CardContent>
      </Card>

      {selectedItems.length > 0 ? (
        <Card>
          <CardHeader>
            <CardTitle>{selectedItems.length} selected</CardTitle>
            <CardDescription>
              Bulk actions report one result per item. Archiving follows the state machine: a draft or reviewed version can be archived by an editor, released content needs a Super Admin.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3">
            <ul className="flex flex-wrap gap-2 text-xs">
              {selectedItems.map((item) => (
                <li key={item.assetId}>
                  <Badge variant="outline">{item.title}</Badge>
                </li>
              ))}
            </ul>
            {bulk.message ? <Notice tone={bulk.message.tone}>{bulk.message.text}</Notice> : null}
            <div className="grid gap-3 md:grid-cols-2">
              {canEdit ? (
                <div className="space-y-2">
                  <Label text="Reason to archive">
                    <input className={fieldClass} value={bulkReason} onChange={(e) => setBulkReason(e.target.value)} maxLength={500} />
                  </Label>
                  <Button
                    variant="destructive"
                    size="sm"
                    disabled={bulk.busy || bulkReason.trim().length < 3}
                    onClick={() =>
                      void bulk.act(
                        'Archive',
                        async () => {
                          const r = await aiccLibraryApi.bulkArchive(selectedItems.map((i) => i.assetId), bulkReason.trim());
                          setBulkResults(r.items);
                          return r;
                        },
                        (r) => `${r.items.filter((i) => i.ok).length} of ${r.items.length} archived.`,
                      ).then(() => search.reload())
                    }
                  >
                    Archive selected
                  </Button>
                </div>
              ) : null}
              {canEdit ? (
                <div className="space-y-2">
                  <Label text="Export the current versions as">
                    <select className={fieldClass} value={bulkFormat} onChange={(e) => setBulkFormat(e.target.value as LibExportFormat)}>
                      {FORMATS.map((f) => (
                        <option key={f.id} value={f.id}>
                          {f.label}
                        </option>
                      ))}
                    </select>
                  </Label>
                  <Button
                    size="sm"
                    disabled={bulk.busy}
                    onClick={() =>
                      void bulk.act(
                        'Export',
                        async () => {
                          const r = await aiccLibraryApi.bulkExport(selectedItems.map((i) => i.currentVersionId), bulkFormat);
                          setBulkResults(r.items);
                          saveBlob(zipBlob(r), r.fileName);
                          return r;
                        },
                        (r) => `${r.items.filter((i) => i.ok).length} of ${r.items.length} exported into a zip with a manifest.`,
                      )
                    }
                  >
                    Export selected (zip)
                  </Button>
                </div>
              ) : null}
            </div>
            <div>
              <Button
                variant="outline"
                size="sm"
                disabled={bulk.busy}
                onClick={() =>
                  void bulk.act('Duplicate check', async () => {
                    const r = await aiccLibraryApi.duplicateBatch(selectedItems.map((i) => i.currentVersionId));
                    setBatch(r);
                    return r;
                  }, (r) => `${r.internalPairs.length} candidate duplicate pair(s) inside the selection.`)
                }
              >
                Check duplicates of the selection
              </Button>
            </div>
            <BulkResults items={bulkResults} />
            {batch ? (
              <div className="space-y-2 text-sm">
                <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Pairs inside the selection (threshold {percent(batch.threshold)})</p>
                {batch.internalPairs.length === 0 ? <p className="text-admin-fg-muted">No pair in the selection is a near-duplicate.</p> : null}
                <ul className="list-disc pl-5">
                  {batch.internalPairs.map((p) => (
                    <li key={`${p.versionIdA}|${p.versionIdB}`}>
                      {p.titleA} and {p.titleB}: {percent(p.similarity)} the same
                    </li>
                  ))}
                </ul>
                {batch.reports.filter((r) => r.flagged).map((r) => (
                  <div key={r.versionId ?? 'x'}>
                    <p className="font-medium">{selectedItems.find((i) => i.currentVersionId === r.versionId)?.title ?? r.versionId} also resembles:</p>
                    <DuplicateMatches report={r} />
                  </div>
                ))}
              </div>
            ) : null}
            <Button variant="ghost" size="sm" onClick={() => { setSelected({}); setBatch(null); setBulkResults([]); }}>
              Clear selection
            </Button>
          </CardContent>
        </Card>
      ) : null}

      {focus ? (
        <Card>
          <CardHeader>
            <CardTitle>{focus.title}</CardTitle>
            <CardDescription>
              {focus.skill} / {focus.assetType}. Choose a version, then export it, prove the export matches the approved text, see where it is used, check duplicates or compare it with another version.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4 text-sm">
            {assetDetail.error ? <Notice tone="error">{assetDetail.error}</Notice> : null}
            {tools.message ? <Notice tone={tools.message.tone}>{tools.message.text}</Notice> : null}

            <Label text="Version" className="max-w-md">
              <select className={fieldClass} value={versionId} onChange={(e) => { setVersionId(e.target.value); setFidelity(null); setDup(null); }}>
                {versions.length === 0 ? <option value={focus.currentVersionId}>Current version</option> : null}
                {versions.map((v) => (
                  <option key={v.id} value={v.id}>
                    v{v.versionNumber} ({v.status.replace(/_/g, ' ')})
                  </option>
                ))}
              </select>
            </Label>

            <div className="space-y-2">
              <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Export</p>
              {!canExport && !draftExport ? (
                <p className="text-admin-fg-muted">Only an approved, staged or published version can be exported in these formats.</p>
              ) : null}
              {draftExport ? (
                <Notice tone="info">
                  This version is not approved. Every file is a review copy marked DRAFT - NOT APPROVED in its content and file name, and the export is recorded.
                </Notice>
              ) : null}
              {focus.skill === 'speaking' ? (
                <Label text="Part" className="max-w-md">
                  <select className={fieldClass} value={exportPart} onChange={(e) => setExportPart(e.target.value as LibExportPart | '')}>
                    <option value="">All three in one file</option>
                    <option value="candidate">Candidate card only</option>
                    <option value="roleplayer">Role-player card only</option>
                    <option value="persona">Internal persona only (confidential)</option>
                  </select>
                </Label>
              ) : null}
              <div className="flex flex-wrap gap-2">
                {FORMATS.map((f) => (
                  <Button
                    key={f.id}
                    variant="outline"
                    size="sm"
                    disabled={
                      tools.busy ||
                      (!canExport && !draftExport) ||
                      (focus.skill === 'speaking' && f.id === 'json' && (exportPart === 'candidate' || exportPart === 'roleplayer'))
                    }
                    title={
                      focus.skill === 'speaking' && f.id === 'json' && (exportPart === 'candidate' || exportPart === 'roleplayer')
                        ? 'A card is not exported as JSON: the JSON file carries the whole scenario, including the internal persona.'
                        : undefined
                    }
                    onClick={() =>
                      void tools.act(
                        `Export ${f.label}`,
                        () =>
                          aiccLibraryApi.downloadExport(versionId, f.id, {
                            part: focus.skill === 'speaking' && exportPart ? exportPart : undefined,
                            reviewCopy: draftExport,
                          }),
                        (r) => `Downloaded ${r.fileName}${r.fingerprint ? ` (text fingerprint ${r.fingerprint.slice(0, 12)})` : ''}.`,
                      )
                    }
                  >
                    {draftExport ? `${f.label} (draft)` : f.label}
                  </Button>
                ))}
                <Button
                  size="sm"
                  disabled={tools.busy || !canExport || !canEdit}
                  title={canEdit ? undefined : 'Running the check records its result, so it needs the Content Editor role.'}
                  onClick={() =>
                    void tools.act('Fidelity check', async () => {
                      const report = await aiccLibraryApi.fidelity(versionId);
                      setFidelity({ versionId, report });
                      lastFidelity.reload();
                      return report;
                    }, (r) => (r.allMatch ? 'All four formats match the approved text and provenance.' : 'At least one format does not match the approved text: see below.'))
                  }
                >
                  Check export fidelity
                </Button>
              </div>
              {(focus.skill === 'writing' || focus.skill === 'speaking') && chosenVersion ? (
                <div className="pt-2">
                  <TeachingPdfButtons key={`pdf-${versionId}`} skill={focus.skill} versionId={versionId} status={chosenVersion.status} />
                </div>
              ) : null}
              {fidelity && fidelity.versionId === versionId ? (
                <ul className="space-y-1">
                  {fidelity.report.checks.map((c) => (
                    <li key={c.format} className="flex items-start gap-2">
                      <Badge variant={c.match ? 'success' : 'danger'}>{c.match ? 'match' : 'MISMATCH'}</Badge>
                      <span>
                        <span className="font-medium">{c.format}</span>: {c.detail}
                      </span>
                    </li>
                  ))}
                </ul>
              ) : lastRecord ? (
                <p className="text-admin-fg-muted">
                  Last check {formatTime(lastRecord.checkedAt)} by {lastRecord.checkedBy}: {lastRecord.allMatch ? 'all formats matched' : 'a mismatch was found'}.
                </p>
              ) : null}
            </div>

            <div className="space-y-2">
              <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Where used</p>
              {whereUsed.error ? <Notice tone="error">{whereUsed.error}</Notice> : null}
              {whereUsed.loading && !whereUsed.data ? <p className="text-admin-fg-muted">Loading...</p> : null}
              {whereUsed.data && whereUsed.data.versionId === versionId ? (
                whereUsed.data.entries.length === 0 ? (
                  <p className="text-admin-fg-muted">This version is not in any publication, Tutor Book, mock plan or export.</p>
                ) : (
                  <ul className="space-y-1">
                    {whereUsed.data.entries.map((e, index) => (
                      <li key={`${e.kind}|${e.reference}|${index}`}>
                        <Badge variant="outline">{e.kind.replace(/_/g, ' ')}</Badge> {e.reference} <StatusBadge status={e.status} />
                        <span className="ml-2 text-xs text-admin-fg-muted">
                          {e.detail}
                          {e.at ? `, ${formatTime(e.at)}` : ''}
                        </span>
                      </li>
                    ))}
                  </ul>
                )
              ) : null}
            </div>

            <div className="space-y-2">
              <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Duplicate check</p>
              <Button
                variant="outline"
                size="sm"
                disabled={tools.busy || !versionId}
                onClick={() =>
                  void tools.act('Duplicate check', async () => {
                    const report = await aiccLibraryApi.checkVersionDuplicates(versionId);
                    setDup({ versionId, report });
                    return report;
                  }, (r) => (r.flagged ? `${r.matches.length} possible near-duplicate(s) found.` : 'No near-duplicate found.'))
                }
              >
                Check this version against the bank
              </Button>
              {dup && dup.versionId === versionId ? <DuplicateMatches report={dup.report} /> : null}
              {dup && dup.versionId === versionId && dup.report.flagged && !dup.report.overrideRecorded && isSuper ? (
                <div className="max-w-xl space-y-2">
                  <Label text="Override reason (at least 20 characters). Recorded permanently against this exact content; needed only when it is a near-duplicate of published content.">
                    <textarea className={`${fieldClass} h-16`} value={overrideReason} onChange={(e) => setOverrideReason(e.target.value)} maxLength={1000} />
                  </Label>
                  <Button
                    variant="destructive"
                    size="sm"
                    disabled={tools.busy || overrideReason.trim().length < 20}
                    onClick={() =>
                      void tools.act('Override', async () => {
                        const report = await aiccLibraryApi.overrideDuplicate(versionId, overrideReason.trim());
                        setDup({ versionId, report });
                        setOverrideReason('');
                        return report;
                      }, () => 'Override recorded for this exact content.')
                    }
                  >
                    Record Super Admin override
                  </Button>
                </div>
              ) : null}
            </div>

            <div className="space-y-2">
              <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Compare two versions</p>
              <div className="flex flex-wrap items-end gap-2">
                <Label text="From">
                  <select className={fieldClass} value={compareFrom} onChange={(e) => setCompareFrom(e.target.value)}>
                    <option value="">Choose a version</option>
                    {versions.map((v) => (
                      <option key={v.id} value={v.id}>
                        v{v.versionNumber}
                      </option>
                    ))}
                  </select>
                </Label>
                <Label text="To">
                  <select className={fieldClass} value={compareTo} onChange={(e) => setCompareTo(e.target.value)}>
                    <option value="">Choose a version</option>
                    {versions.map((v) => (
                      <option key={v.id} value={v.id}>
                        v{v.versionNumber}
                      </option>
                    ))}
                  </select>
                </Label>
                <Button
                  variant="outline"
                  size="sm"
                  disabled={tools.busy || !compareFrom || !compareTo || compareFrom === compareTo}
                  onClick={() =>
                    void tools.act('Compare', async () => {
                      const result = await aiccLibraryApi.compare(compareFrom, compareTo);
                      setComparison({ key: comparisonKey, result });
                      return result;
                    }, (r) => (r.identical ? 'The two versions have identical content.' : `${r.changed} changed, ${r.added} added, ${r.removed} removed.`))
                  }
                >
                  Compare
                </Button>
              </div>
              {comparison && comparison.key === comparisonKey ? (
                <div className="space-y-2">
                  <p className="text-xs text-admin-fg-muted">
                    v{comparison.result.from.versionNumber} to v{comparison.result.to.versionNumber}: {comparison.result.changed} changed, {comparison.result.added} added,{' '}
                    {comparison.result.removed} removed, {comparison.result.unchanged} unchanged{comparison.result.truncated ? ' (list shortened)' : ''}.
                  </p>
                  {comparison.result.lines.map((line) => (
                    <div key={line.path} className="rounded-admin-lg border border-admin-border p-2">
                      <p className="font-mono text-xs text-admin-fg-muted">
                        <Badge variant={line.change === 'changed' ? 'warning' : line.change === 'added' ? 'success' : 'danger'}>{line.change}</Badge> {line.path}
                      </p>
                      {line.change === 'changed' && line.segments.length > 0 ? (
                        <p className="mt-1 whitespace-pre-wrap">
                          {line.segments.map((s, index) =>
                            s.op === 'equal' ? (
                              <span key={index}>{s.text}</span>
                            ) : s.op === 'insert' ? (
                              <ins key={index} className="bg-green-100 text-green-900 no-underline dark:bg-green-950 dark:text-green-100">
                                {s.text}
                              </ins>
                            ) : (
                              <del key={index} className="bg-red-100 text-red-900 dark:bg-red-950 dark:text-red-100">
                                {s.text}
                              </del>
                            ),
                          )}
                        </p>
                      ) : (
                        <p className="mt-1 whitespace-pre-wrap">{line.change === 'removed' ? line.before : line.after}</p>
                      )}
                    </div>
                  ))}
                </div>
              ) : null}
            </div>
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}

// ── Coverage map and generate-from-gap ──────────────────────────────────────

function CoverageSection() {
  const [skill, setSkill] = useState('');
  const coverage = useAccData<LibCoverageReport>(() => aiccLibraryApi.coverage(skill || undefined), `cov:${skill}`);
  const report = coverage.data;
  const [gap, setGap] = useState<LibGapRequest | null>(null);
  const { busy, message, act } = useAct();

  // One row per profession (and topic), one column per skill and difficulty.
  const matrix = useMemo(() => {
    if (!report) return { rows: [] as string[], columns: [] as string[], at: new Map<string, { total: number; missing: boolean }>() };
    const rows: string[] = [];
    const columns: string[] = [];
    const at = new Map<string, { total: number; missing: boolean }>();
    for (const c of report.cells) {
      const row = c.topic ? `${c.profession} / ${c.topic}` : c.profession;
      const column = `${c.skill} / ${c.difficulty}`;
      if (!rows.includes(row)) rows.push(row);
      if (!columns.includes(column)) columns.push(column);
      at.set(`${row}|${column}`, { total: c.total, missing: c.missing });
    }
    return { rows, columns, at };
  }, [report]);

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Coverage map</CardTitle>
          <CardDescription>
            Approved and published assets per profession, skill and difficulty. Only an asset that holds an approved, staged or published version counts: a draft or an unreviewed
            generation never closes a gap. The grid itself (professions, difficulties, topics, the number wanted per cell) is set on the Tunables page.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <Label text="Skill" className="max-w-xs">
            <select className={fieldClass} value={skill} onChange={(e) => { setSkill(e.target.value); setGap(null); }}>
              <option value="">Every skill in the grid</option>
              {SKILLS.map((s) => (
                <option key={s} value={s}>
                  {s}
                </option>
              ))}
            </select>
          </Label>
          {coverage.error ? <Notice tone="error">{coverage.error}</Notice> : null}
          {coverage.loading && !report ? <p className="text-admin-fg-muted">Loading...</p> : null}
          {report ? (
            <>
              <p className="flex flex-wrap gap-2">
                <Badge variant="info">{report.cellCount} cells</Badge>
                <Badge variant={report.missingCount === 0 ? 'success' : 'warning'}>{report.missingCount} missing</Badge>
                <Badge variant="muted">{report.countedAssets} approved or published assets counted</Badge>
                <Badge variant="muted">{report.minPerCell} wanted per cell</Badge>
              </p>
              <div className="overflow-x-auto">
                <table className={tableClass}>
                  <thead>
                    <tr>
                      <th className={thClass}>Profession</th>
                      {matrix.columns.map((c) => (
                        <th key={c} className={thClass}>
                          {c}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {matrix.rows.map((row) => (
                      <tr key={row}>
                        <td className={tdClass}>{row}</td>
                        {matrix.columns.map((column) => {
                          const cell = matrix.at.get(`${row}|${column}`);
                          return (
                            <td key={column} className={tdClass}>
                              {cell ? <Badge variant={cell.missing ? 'danger' : 'success'}>{cell.total}</Badge> : <span className="text-admin-fg-muted">-</span>}
                            </td>
                          );
                        })}
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
              {report.outsideGrid.length > 0 ? (
                <div>
                  <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Counted but outside the grid</p>
                  <ul className="list-disc pl-5">
                    {report.outsideGrid.map((o, index) => (
                      <li key={`${o.skill}|${o.profession}|${o.topic}|${o.difficulty}|${index}`}>
                        {o.count} x {[o.skill, o.profession, o.topic, o.difficulty].filter(Boolean).join(' / ')}
                      </li>
                    ))}
                  </ul>
                </div>
              ) : null}
            </>
          ) : null}
        </CardContent>
      </Card>

      {report && report.gaps.length > 0 ? (
        <Card>
          <CardHeader>
            <CardTitle>Missing cells and generation requests</CardTitle>
            <CardDescription>
              Each missing cell has a prefilled generation request. Nothing is generated or spent from here: the Writing and Speaking factories own generation, and what they produce counts toward
              coverage only after review and human approval.
              {report.gapsTruncated ? ` Only the first ${report.gaps.length} of ${report.missingCount} are listed.` : ''}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3 text-sm">
            {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Skill</th>
                    <th className={thClass}>Profession</th>
                    <th className={thClass}>Topic</th>
                    <th className={thClass}>Difficulty</th>
                    <th className={thClass}>Needed</th>
                    <th className={thClass}>Generation</th>
                    <th className={thClass} />
                  </tr>
                </thead>
                <tbody>
                  {report.gaps.map((g, index) => (
                    <tr key={`${g.skill}|${g.profession}|${g.topic}|${g.difficulty}|${index}`}>
                      <td className={tdClass}>{g.skill}</td>
                      <td className={tdClass}>{g.profession ?? '-'}</td>
                      <td className={tdClass}>{g.topic ?? '-'}</td>
                      <td className={tdClass}>{g.difficulty ?? '-'}</td>
                      <td className={tdClass}>{g.needed}</td>
                      <td className={tdClass}>
                        <Badge variant={g.canGenerate ? 'success' : 'muted'}>{g.canGenerate ? 'available' : 'not available'}</Badge>
                      </td>
                      <td className={tdClass}>
                        <Button
                          variant="outline"
                          size="sm"
                          disabled={busy}
                          onClick={() =>
                            void act('Prefill', () => aiccLibraryApi.gapRequest({
                              skill: g.skill,
                              profession: g.profession ?? undefined,
                              topic: g.topic ?? undefined,
                              difficulty: g.difficulty ?? undefined,
                            }), () => 'Request prefilled below.').then((r) => { if (r) setGap(r); })
                          }
                        >
                          Prefill request
                        </Button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {gap ? (
              <div className="space-y-2">
                {gap.blocker ? <Notice tone="info">{gap.blocker}</Notice> : null}
                <label className="block text-xs font-medium text-admin-fg-muted">
                  Generation request (copy it into the factory when it is available)
                  <textarea className={`${fieldClass} mt-1 h-40 font-mono`} readOnly value={JSON.stringify(gap, null, 2)} />
                </label>
              </div>
            ) : null}
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}

// ── Duplicate guard: arbitrary text and batches ─────────────────────────────

function DuplicatesSection() {
  const { busy, message, act } = useAct();
  const [skill, setSkill] = useState<string>('writing');
  const [text, setText] = useState('');
  const [threshold, setThreshold] = useState('');
  const [textReport, setTextReport] = useState<LibDuplicateReport | null>(null);
  const [ids, setIds] = useState('');
  const [batch, setBatch] = useState<LibDuplicateBatch | null>(null);
  const limit = threshold.trim() === '' ? undefined : Number(threshold);
  const limitInvalid = limit !== undefined && (!Number.isFinite(limit) || limit < 0.05 || limit > 1);

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Originality guard</CardTitle>
          <CardDescription>
            Compares word 5-grams (Jaccard similarity) with the other assets of the same skill in the Command Centre. A near-duplicate of published content cannot be published
            until a Super Admin records a written override. Reference material outside the Command Centre bank is not searched.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          <Label text="Similarity threshold, 0.05 to 1 (empty = the Tunables page value)" className="max-w-xs">
            <input className={fieldClass} inputMode="decimal" value={threshold} onChange={(e) => setThreshold(e.target.value)} />
          </Label>
          {limitInvalid ? <Notice tone="error">The threshold must be between 0.05 and 1.</Notice> : null}

          <div className="space-y-2">
            <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Check a text</p>
            <div className="flex flex-wrap gap-2">
              <Label text="Skill">
                <select className={fieldClass} value={skill} onChange={(e) => setSkill(e.target.value)}>
                  {SKILLS.map((s) => (
                    <option key={s} value={s}>
                      {s}
                    </option>
                  ))}
                </select>
              </Label>
            </div>
            <textarea aria-label="Text to check" className={`${fieldClass} h-28`} value={text} onChange={(e) => setText(e.target.value)} placeholder="Paste the text of a new draft." />
            <Button
              size="sm"
              disabled={busy || !text.trim() || limitInvalid}
              onClick={() =>
                void act('Check', () => aiccLibraryApi.checkTextDuplicates(skill, text, limit), (r) => (r.flagged ? `${r.matches.length} possible near-duplicate(s) found.` : 'No near-duplicate found.')).then((r) => {
                  if (r) setTextReport(r);
                })
              }
            >
              Check text
            </Button>
            {textReport ? <DuplicateMatches report={textReport} /> : null}
          </div>

          <div className="space-y-2">
            <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Check a batch of versions</p>
            <textarea
              aria-label="Version ids"
              className={`${fieldClass} h-20 font-mono`}
              value={ids}
              onChange={(e) => setIds(e.target.value)}
              placeholder="Version ids, one per line or separated by commas (at most 50). Copy them from the search results."
            />
            <Button
              size="sm"
              disabled={busy || splitList(ids).length === 0 || limitInvalid}
              onClick={() =>
                void act('Batch check', () => aiccLibraryApi.duplicateBatch(splitList(ids), limit), (r) => `${r.internalPairs.length} candidate duplicate pair(s) inside the batch.`).then((r) => {
                  if (r) setBatch(r);
                })
              }
            >
              Check batch
            </Button>
            {batch ? (
              <div className="space-y-2">
                <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Pairs inside the batch</p>
                {batch.internalPairs.length === 0 ? <p className="text-admin-fg-muted">No two versions in the batch are near-duplicates.</p> : null}
                <ul className="list-disc pl-5">
                  {batch.internalPairs.map((p) => (
                    <li key={`${p.versionIdA}|${p.versionIdB}`}>
                      {p.titleA} and {p.titleB}: {percent(p.similarity)} the same
                    </li>
                  ))}
                </ul>
                {batch.reports.map((r) => (
                  <div key={r.versionId ?? 'x'} className="rounded-admin-lg border border-admin-border p-2">
                    <p className="font-mono text-xs text-admin-fg-muted">{r.versionId}</p>
                    <DuplicateMatches report={r} />
                  </div>
                ))}
              </div>
            ) : null}
          </div>
        </CardContent>
      </Card>
    </div>
  );
}

// ── Clinical currency ───────────────────────────────────────────────────────

interface ResolveDraft {
  outcome: 'still_current' | 'update_required' | 'dismissed';
  note: string;
  until: string;
}

function CurrencySection() {
  const canEdit = useCanEdit();
  const { busy, message, act } = useAct();
  const tags = useAccData(() => aiccLibraryApi.currencyTags({ take: 300 }));
  const alerts = useAccData(() => aiccLibraryApi.currencyAlerts(true));
  const queue = useAccData(() => aiccLibraryApi.currencyQueue());
  const [scan, setScan] = useState<LibCurrencyScan | null>(null);
  const [tagForm, setTagForm] = useState({ versionId: '', tag: '', tagType: 'guideline', sourceLabel: '', reviewedUntil: '', note: '' });
  const [alertForm, setAlertForm] = useState({ tag: '', tagType: '', changedOn: '', note: '' });
  const [reason, setReason] = useState('');
  const [resolve, setResolve] = useState<Record<string, ResolveDraft>>({});

  const reloadAll = () => {
    tags.reload();
    alerts.reload();
    queue.reload();
  };

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Clinical currency review</CardTitle>
          <CardDescription>
            Tag content with the guidelines and drugs it depends on. A scan lists tagged content whose guideline review date has passed, or whose tag is on the changed-guidance list, and
            sends it to a qualified reviewer. Nothing is rewritten, changed or unpublished automatically: a person checks the guidance and, if needed, creates a new version through the normal
            review and approval.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          {canEdit ? (
            <div className="flex flex-wrap gap-2">
              <Button
                variant="outline"
                size="sm"
                disabled={busy}
                onClick={() => void act('Preview scan', () => aiccLibraryApi.currencyScan(false), (r) => `${r.flags.length} item(s) would need a reviewer; nothing was queued.`).then((r) => { if (r) setScan(r); })}
              >
                Preview scan
              </Button>
              <Button
                size="sm"
                disabled={busy}
                onClick={() =>
                  void act('Scan', () => aiccLibraryApi.currencyScan(true), (r) => `${r.newFlags} new item(s) added to the reviewer queue.`).then((r) => {
                    if (r) {
                      setScan(r);
                      queue.reload();
                    }
                  })
                }
              >
                Scan and queue for review
              </Button>
            </div>
          ) : null}
          {scan ? (
            <div className="space-y-2">
              <p className="text-xs text-admin-fg-muted">
                {scan.tagsChecked} tag(s) checked {formatTime(scan.scannedAt)}. {scan.persisted ? `${scan.newFlags} new flag(s) queued.` : 'Preview only: nothing was queued.'}
              </p>
              {scan.dueSoon.length > 0 ? (
                <div>
                  <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Review due soon</p>
                  <ul className="list-disc pl-5">
                    {scan.dueSoon.map((d) => (
                      <li key={d.tagId}>
                        {d.assetTitle ?? d.versionId}: {d.tag} due {d.reviewedUntil} ({d.daysLeft} days)
                      </li>
                    ))}
                  </ul>
                </div>
              ) : null}
              <ul className="space-y-1">
                {scan.flags.map((f, index) => (
                  <li key={`${f.id}|${index}`}>
                    <StatusBadge status={f.status} /> {f.assetTitle ?? f.versionId}: {f.reason}
                  </li>
                ))}
              </ul>
            </div>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Reviewer queue</CardTitle>
          <CardDescription>
            Flagged content waits here for a qualified reviewer. &ldquo;Still current&rdquo; extends the tag&rsquo;s review date, &ldquo;update required&rdquo; keeps the flag visible for an editor, &ldquo;dismissed&rdquo; closes it. None of these changes the content.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {queue.error ? <Notice tone="error">{queue.error}</Notice> : null}
          {queue.data && queue.data.items.length === 0 ? <p className="text-admin-fg-muted">Nothing is waiting for a reviewer.</p> : null}
          {(queue.data?.items ?? []).map((f) => {
            const draft: ResolveDraft = resolve[f.id] ?? { outcome: 'still_current', note: '', until: '' };
            const setDraft = (patch: Partial<ResolveDraft>) => setResolve((r) => ({ ...r, [f.id]: { ...draft, ...patch } }));
            return (
              <div key={f.id} className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                <p>
                  <StatusBadge status={f.status} /> <span className="font-medium">{f.assetTitle ?? f.versionId}</span> ({f.tag}, {f.tagType})
                </p>
                <p className="text-admin-fg-muted">{f.reason}</p>
                <div className="grid gap-2 md:grid-cols-4">
                  <Label text="Outcome">
                    <select className={fieldClass} value={draft.outcome} onChange={(e) => setDraft({ outcome: e.target.value as ResolveDraft['outcome'] })}>
                      <option value="still_current">Still current</option>
                      <option value="update_required">Update required</option>
                      <option value="dismissed">Dismissed</option>
                    </select>
                  </Label>
                  {draft.outcome === 'still_current' ? (
                    <Label text="New review-until date (yyyy-MM-dd)">
                      <input className={fieldClass} value={draft.until} onChange={(e) => setDraft({ until: e.target.value })} placeholder="2027-11-13" />
                    </Label>
                  ) : null}
                  <Label text="What you checked, and against which guidance" className="md:col-span-2">
                    <input className={fieldClass} value={draft.note} onChange={(e) => setDraft({ note: e.target.value })} maxLength={1000} />
                  </Label>
                </div>
                <Button
                  size="sm"
                  disabled={busy || draft.note.trim().length < 10 || (draft.outcome === 'still_current' && !draft.until.trim())}
                  onClick={() =>
                    void act('Decision', () => aiccLibraryApi.resolveCurrencyFlag(f.id, draft.outcome, draft.note.trim(), draft.until.trim() || undefined), () => 'Decision recorded.').then(() => reloadAll())
                  }
                >
                  Record decision
                </Button>
              </div>
            );
          })}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Changed guidance list</CardTitle>
          <CardDescription>Maintained by an admin: when a guideline or drug&rsquo;s guidance changes, add it here and the next scan flags every tagged asset that uses it.</CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {alerts.error ? <Notice tone="error">{alerts.error}</Notice> : null}
          {canEdit ? (
            <div className="grid gap-2 md:grid-cols-5">
              <Label text="Guideline or drug">
                <input className={fieldClass} value={alertForm.tag} onChange={(e) => setAlertForm((f) => ({ ...f, tag: e.target.value }))} maxLength={120} />
              </Label>
              <Label text="Type">
                <select className={fieldClass} value={alertForm.tagType} onChange={(e) => setAlertForm((f) => ({ ...f, tagType: e.target.value }))}>
                  <option value="">Any</option>
                  <option value="guideline">guideline</option>
                  <option value="drug">drug</option>
                  <option value="other">other</option>
                </select>
              </Label>
              <Label text="Changed on (yyyy-MM-dd, empty = today)">
                <input className={fieldClass} value={alertForm.changedOn} onChange={(e) => setAlertForm((f) => ({ ...f, changedOn: e.target.value }))} />
              </Label>
              <Label text="Note">
                <input className={fieldClass} value={alertForm.note} onChange={(e) => setAlertForm((f) => ({ ...f, note: e.target.value }))} maxLength={500} />
              </Label>
              <div className="flex items-end">
                <Button
                  size="sm"
                  disabled={busy || alertForm.tag.trim().length < 2}
                  onClick={() =>
                    void act('Entry', () => aiccLibraryApi.addCurrencyAlert({
                      tag: alertForm.tag,
                      tagType: alertForm.tagType || undefined,
                      changedOn: alertForm.changedOn || undefined,
                      note: alertForm.note || undefined,
                    }), () => 'Added to the changed-guidance list.').then((r) => {
                      if (r) {
                        setAlertForm({ tag: '', tagType: '', changedOn: '', note: '' });
                        alerts.reload();
                      }
                    })
                  }
                >
                  Add
                </Button>
              </div>
            </div>
          ) : null}
          <ul className="space-y-1">
            {(alerts.data?.items ?? []).map((a) => (
              <li key={a.id} className="flex flex-wrap items-center gap-2">
                <Badge variant="warning">{a.tagType ?? 'any'}</Badge> <span className="font-medium">{a.tag}</span> changed {a.changedOn}
                {a.note ? <span className="text-admin-fg-muted"> ({a.note})</span> : null}
                {canEdit ? (
                  <Button variant="ghost" size="sm" disabled={busy || reason.trim().length < 3} onClick={() => void act('Retire', () => aiccLibraryApi.retireCurrencyAlert(a.id, reason.trim()), () => 'Entry retired.').then(() => alerts.reload())}>
                    Retire
                  </Button>
                ) : null}
              </li>
            ))}
            {alerts.data && alerts.data.items.length === 0 ? <li className="text-admin-fg-muted">No active entries.</li> : null}
          </ul>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Guideline and drug tags</CardTitle>
          <CardDescription>Tags belong to one exact version. Tag a version before it is approved, or any time after.</CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {tags.error ? <Notice tone="error">{tags.error}</Notice> : null}
          {canEdit ? (
            <div className="grid gap-2 md:grid-cols-3">
              <Label text="Version id">
                <input className={`${fieldClass} font-mono`} value={tagForm.versionId} onChange={(e) => setTagForm((f) => ({ ...f, versionId: e.target.value }))} />
              </Label>
              <Label text="Guideline or drug">
                <input className={fieldClass} value={tagForm.tag} onChange={(e) => setTagForm((f) => ({ ...f, tag: e.target.value }))} maxLength={120} />
              </Label>
              <Label text="Type">
                <select className={fieldClass} value={tagForm.tagType} onChange={(e) => setTagForm((f) => ({ ...f, tagType: e.target.value }))}>
                  <option value="guideline">guideline</option>
                  <option value="drug">drug</option>
                  <option value="other">other</option>
                </select>
              </Label>
              <Label text="Source guideline label">
                <input className={fieldClass} value={tagForm.sourceLabel} onChange={(e) => setTagForm((f) => ({ ...f, sourceLabel: e.target.value }))} maxLength={200} />
              </Label>
              <Label text="Review until (yyyy-MM-dd, empty = the default period)">
                <input className={fieldClass} value={tagForm.reviewedUntil} onChange={(e) => setTagForm((f) => ({ ...f, reviewedUntil: e.target.value }))} />
              </Label>
              <Label text="Note">
                <input className={fieldClass} value={tagForm.note} onChange={(e) => setTagForm((f) => ({ ...f, note: e.target.value }))} maxLength={500} />
              </Label>
              <div className="md:col-span-3">
                <Button
                  size="sm"
                  disabled={busy || !tagForm.versionId.trim() || tagForm.tag.trim().length < 2}
                  onClick={() =>
                    void act('Tag', () => aiccLibraryApi.addCurrencyTag({
                      versionId: tagForm.versionId.trim(),
                      tag: tagForm.tag,
                      tagType: tagForm.tagType,
                      sourceLabel: tagForm.sourceLabel || undefined,
                      reviewedUntil: tagForm.reviewedUntil || undefined,
                      note: tagForm.note || undefined,
                    }), () => 'Tag added.').then((r) => {
                      if (r) {
                        setTagForm((f) => ({ ...f, tag: '', sourceLabel: '', reviewedUntil: '', note: '' }));
                        tags.reload();
                      }
                    })
                  }
                >
                  Add tag
                </Button>
              </div>
            </div>
          ) : null}
          {canEdit ? (
            <Label text="Reason (needed to remove a tag or retire an entry)" className="max-w-md">
              <input className={fieldClass} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
            </Label>
          ) : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Asset</th>
                  <th className={thClass}>Tag</th>
                  <th className={thClass}>Source</th>
                  <th className={thClass}>Review until</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(tags.data?.items ?? []).map((t) => (
                  <tr key={t.id}>
                    <td className={tdClass}>
                      {t.assetTitle ?? t.assetId}
                      {t.versionNumber ? <span className="block text-xs text-admin-fg-muted">v{t.versionNumber}</span> : null}
                    </td>
                    <td className={tdClass}>
                      <Badge variant="outline">{t.tagType}</Badge> {t.tag}
                    </td>
                    <td className={tdClass}>{t.sourceLabel ?? '-'}</td>
                    <td className={tdClass}>{t.reviewedUntil}</td>
                    <td className={tdClass}>
                      {canEdit ? (
                        <Button variant="ghost" size="sm" disabled={busy || reason.trim().length < 3} onClick={() => void act('Remove', () => aiccLibraryApi.removeCurrencyTag(t.id, reason.trim()), () => 'Tag removed.').then(() => tags.reload())}>
                          Remove
                        </Button>
                      ) : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {tags.data && tags.data.items.length === 0 ? <p className="py-3 text-admin-fg-muted">No tags yet.</p> : null}
          </div>
        </CardContent>
      </Card>
    </div>
  );
}

// ── Mock assembler with exposure control ────────────────────────────────────

function AssemblerSection() {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const { busy, message, act } = useAct();
  const [form, setForm] = useState({ skill: 'speaking', profession: '', items: '8', difficulties: '', topics: '', tags: '', assetTypes: '', fillShortfall: false });
  const [plan, setPlan] = useState<LibAssemblyPlan | null>(null);
  const plans = useAccData(() => aiccLibraryApi.assemblyPlans());
  const exposure = useAccData(() => aiccLibraryApi.exposure());
  const [reason, setReason] = useState('');
  const itemCount = Number(form.items);
  const itemsInvalid = !Number.isInteger(itemCount) || itemCount < 1;

  function input(save: boolean): LibAssembleInput {
    return {
      skill: form.skill,
      profession: form.profession.trim() || undefined,
      items: itemCount,
      difficulties: splitList(form.difficulties),
      topics: splitList(form.topics),
      tags: splitList(form.tags),
      assetTypes: splitList(form.assetTypes),
      fillShortfall: form.fillShortfall,
      save,
    };
  }

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Mock assembler</CardTitle>
          <CardDescription>
            Proposes a balanced mock from PUBLISHED assets of one skill. Items used recently or often are put behind items that were not. It produces a plan for a Super Admin to approve and
            never publishes anything. Exposure is counted per asset when a plan is approved; per-candidate exposure needs candidate data and is not part of the Command Centre.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          {canEdit ? (
            <>
              <div className="grid gap-2 md:grid-cols-4">
                <Label text="Skill">
                  <select className={fieldClass} value={form.skill} onChange={(e) => setForm((f) => ({ ...f, skill: e.target.value }))}>
                    {SKILLS.map((s) => (
                      <option key={s} value={s}>
                        {s}
                      </option>
                    ))}
                  </select>
                </Label>
                <Label text="Profession (optional)">
                  <input className={fieldClass} value={form.profession} onChange={(e) => setForm((f) => ({ ...f, profession: e.target.value }))} />
                </Label>
                <Label text="Items">
                  <input className={fieldClass} inputMode="numeric" value={form.items} onChange={(e) => setForm((f) => ({ ...f, items: e.target.value }))} />
                </Label>
                <Label text="Difficulties (comma separated, empty = all)">
                  <input className={fieldClass} value={form.difficulties} onChange={(e) => setForm((f) => ({ ...f, difficulties: e.target.value }))} />
                </Label>
                <Label text="Topics (comma separated)">
                  <input className={fieldClass} value={form.topics} onChange={(e) => setForm((f) => ({ ...f, topics: e.target.value }))} />
                </Label>
                <Label text="Currency tags (comma separated)">
                  <input className={fieldClass} value={form.tags} onChange={(e) => setForm((f) => ({ ...f, tags: e.target.value }))} />
                </Label>
                <Label text="Asset types (comma separated)">
                  <input className={fieldClass} value={form.assetTypes} onChange={(e) => setForm((f) => ({ ...f, assetTypes: e.target.value }))} />
                </Label>
                <label className="flex items-end gap-2 pb-2 text-xs font-medium text-admin-fg-muted">
                  <input type="checkbox" checked={form.fillShortfall} onChange={(e) => setForm((f) => ({ ...f, fillShortfall: e.target.checked }))} />
                  Fill a shortfall from other difficulties
                </label>
              </div>
              {itemsInvalid ? <Notice tone="error">Items must be a whole number of at least 1.</Notice> : null}
              <div className="flex gap-2">
                <Button variant="outline" size="sm" disabled={busy || itemsInvalid} onClick={() => void act('Preview', () => aiccLibraryApi.assemble(input(false)), (r) => `${r.selected} of ${r.requested} items selected (preview, not saved).`).then((r) => { if (r) setPlan(r); })}>
                  Preview plan
                </Button>
                <Button size="sm" disabled={busy || itemsInvalid} onClick={() => void act('Plan', () => aiccLibraryApi.assemble(input(true)), (r) => `Plan saved as ${r.status}.`).then((r) => { if (r) { setPlan(r); plans.reload(); } })}>
                  Save plan for approval
                </Button>
              </div>
            </>
          ) : (
            <p className="text-admin-fg-muted">Assembling a mock needs the Content Editor role. You can read the plans and exposure below.</p>
          )}
          {plan ? <PlanView plan={plan} /> : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Plans</CardTitle>
          <CardDescription>Approving a plan records one use per asset (exposure). It does not publish, stage or change any content.</CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {plans.error ? <Notice tone="error">{plans.error}</Notice> : null}
          {isSuper ? (
            <Label text="Reason (for approving or rejecting)" className="max-w-md">
              <input className={fieldClass} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
            </Label>
          ) : null}
          {(plans.data?.items ?? []).map((p) => (
            <div key={p.planId ?? 'x'} className="space-y-2 rounded-admin-lg border border-admin-border p-3">
              <PlanView plan={p} />
              {isSuper && p.planId && p.status === 'proposed' ? (
                <div className="flex gap-2">
                  <Button size="sm" disabled={busy || reason.trim().length < 3} onClick={() => void act('Approval', () => aiccLibraryApi.decidePlan(p.planId as string, true, reason.trim()), () => 'Plan approved and exposure recorded.').then(() => { plans.reload(); exposure.reload(); })}>
                    Approve plan
                  </Button>
                  <Button variant="destructive" size="sm" disabled={busy || reason.trim().length < 3} onClick={() => void act('Rejection', () => aiccLibraryApi.decidePlan(p.planId as string, false, reason.trim()), () => 'Plan rejected.').then(() => plans.reload())}>
                    Reject plan
                  </Button>
                </div>
              ) : null}
            </div>
          ))}
          {plans.data && plans.data.items.length === 0 ? <p className="text-admin-fg-muted">No saved plans.</p> : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Exposure counters</CardTitle>
          <CardDescription>How often each asset has been used in an approved mock, most used first.</CardDescription>
        </CardHeader>
        <CardContent>
          {exposure.error ? <Notice tone="error">{exposure.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Asset</th>
                  <th className={thClass}>Skill</th>
                  <th className={thClass}>Uses</th>
                  <th className={thClass}>Last used</th>
                  <th className={thClass}>Source</th>
                </tr>
              </thead>
              <tbody>
                {(exposure.data?.items ?? []).map((row) => (
                  <tr key={row.assetId}>
                    <td className={tdClass}>{row.title ?? row.assetId}</td>
                    <td className={tdClass}>{row.skill ?? '-'}</td>
                    <td className={tdClass}>{row.count}</td>
                    <td className={tdClass}>{formatTime(row.lastUsedAt)}</td>
                    <td className={tdClass}>{row.lastSource ?? '-'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {exposure.data && exposure.data.items.length === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No exposure recorded yet.</p> : null}
          </div>
        </CardContent>
      </Card>
    </div>
  );
}

function PlanView({ plan }: { plan: LibAssemblyPlan }) {
  return (
    <div className="space-y-2">
      <p className="flex flex-wrap items-center gap-2">
        <StatusBadge status={plan.status} /> <span className="font-medium">{plan.skill}</span>
        {plan.profession ? <span>/ {plan.profession}</span> : null}
        <span className="text-admin-fg-muted">
          {plan.selected} of {plan.requested} items{plan.proposedBy ? `, proposed by ${plan.proposedBy}` : ''}
          {plan.decidedBy ? `, decided by ${plan.decidedBy}` : ''}
        </span>
      </p>
      {plan.decisionReason ? <p className="text-admin-fg-muted">Reason: {plan.decisionReason}</p> : null}
      {plan.warnings.map((w, index) => (
        <Notice key={`${index}|${w}`} tone="info">
          {w}
        </Notice>
      ))}
      <div className="overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>Item</th>
              <th className={thClass}>Difficulty</th>
              <th className={thClass}>Topic</th>
              <th className={thClass}>Uses</th>
              <th className={thClass}>Last used</th>
            </tr>
          </thead>
          <tbody>
            {plan.items.map((i) => (
              <tr key={i.assetId}>
                <td className={tdClass}>{i.title}</td>
                <td className={tdClass}>{i.difficulty ?? '-'}</td>
                <td className={tdClass}>{i.topic ?? '-'}</td>
                <td className={tdClass}>
                  {i.exposureCount} {i.recentlyUsed ? <Badge variant="warning">recent</Badge> : null}
                </td>
                <td className={tdClass}>{formatTime(i.lastUsedAt)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}

// ── The panel ───────────────────────────────────────────────────────────────

const SECTIONS = [
  { id: 'search', label: 'Search and version tools' },
  { id: 'coverage', label: 'Coverage map' },
  { id: 'duplicates', label: 'Duplicate guard' },
  { id: 'currency', label: 'Clinical currency' },
  { id: 'assembler', label: 'Mock assembler' },
] as const;

type SectionId = (typeof SECTIONS)[number]['id'];

/** Library extras (spec sections 10 and 13): universal search with export and fidelity proof, coverage map, originality guard, clinical currency review
 *  and the mock assembler. Everything here reads or records; nothing publishes, and nothing is generated or rewritten automatically. */
export default function LibraryPanel() {
  const [section, setSection] = useState<SectionId>('search');
  return (
    <div className="space-y-4">
      <div role="group" aria-label="Library tools" className="flex flex-wrap gap-2">
        {SECTIONS.map((s) => (
          <Button key={s.id} variant={section === s.id ? 'primary' : 'outline'} size="sm" aria-pressed={section === s.id} onClick={() => setSection(s.id)}>
            {s.label}
          </Button>
        ))}
      </div>
      {section === 'search' ? <SearchSection /> : null}
      {section === 'coverage' ? <CoverageSection /> : null}
      {section === 'duplicates' ? <DuplicatesSection /> : null}
      {section === 'currency' ? <CurrencySection /> : null}
      {section === 'assembler' ? <AssemblerSection /> : null}
    </div>
  );
}
