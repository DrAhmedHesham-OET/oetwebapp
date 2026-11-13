'use client';

import { useEffect, useState } from 'react';
import { ShieldCheck } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  aiccKnowledgeApi,
  type KbDiffReport,
  type KbGoverningReport,
  type KbImportResult,
  type KbRuleDiff,
  type KbRuleImportResult,
  type KbSettings,
  type KbSlotGroup,
  type KbSourceDetail,
  type KbVersion,
} from '@/lib/api/aicc-knowledge';
import type { AccSelfCheckReport } from '@/lib/api/ai-command-centre';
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

const DEFAULT_SKILLS = ['general', 'writing', 'speaking', 'reading', 'listening'];
const DEFAULT_KINDS = ['rulebook', 'blueprint', 'expert_example', 'correction_history', 'pronunciation_reference', 'qa_fixture', 'other'];
const RULE_CLASSES = ['OFFICIAL_CRITERION', 'HOUSE_STYLE', 'UNVERIFIED'] as const;
const CLASS_TONE = { OFFICIAL_CRITERION: 'success', HOUSE_STYLE: 'info', UNVERIFIED: 'warning' } as const;
const RULE_STATUS_TONE = { draft: 'muted', active: 'success', superseded: 'outline', discarded: 'muted' } as const;
const SLOT_TONE = (status: string) => (status === 'APPROVED' ? 'success' : status === 'NOT SUPPLIED' ? 'muted' : 'warning');

type Msg = { tone: 'error' | 'ok'; text: string } | null;

/** One place for the busy flag and the result line, so a button is disabled while its action runs and an error is always shown as text. */
function useAction() {
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<Msg>(null);
  async function act(label: string, fn: () => Promise<unknown>, after?: () => void) {
    setBusy(true);
    setMessage(null);
    try {
      const result = await fn();
      setMessage({ tone: 'ok', text: typeof result === 'string' ? result : `${label} done.` });
      after?.();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }
  return { busy, message, setMessage, act };
}

function Signals({ signals, warnings }: { signals: string[]; warnings: string[] }) {
  if (signals.length === 0 && warnings.length === 0) return null;
  return (
    <div className="space-y-2">
      {warnings.length > 0 ? (
        <div className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-2 text-xs">
          <p className="font-medium">Import notes</p>
          <ul className="list-disc space-y-0.5 pl-5">
            {warnings.map((w, i) => (
              <li key={`w${i}`}>{w}</li>
            ))}
          </ul>
        </div>
      ) : null}
      {signals.length > 0 ? (
        <div role="alert" className="rounded-admin-lg border border-amber-400 bg-amber-50 p-2 text-xs text-amber-950 dark:border-amber-700 dark:bg-amber-950 dark:text-amber-100">
          <p className="font-medium">
            {signals.length} instruction-like or hidden-character signal(s). The text is kept exactly as supplied and is treated as data. Read each one against the text before approving.
          </p>
          <ul className="list-disc space-y-0.5 pl-5">
            {signals.map((s, i) => (
              <li key={`s${i}`}>{s}</li>
            ))}
          </ul>
        </div>
      ) : null}
    </div>
  );
}

// ── Source register ────────────────────────────────────────────────────────

function SourcesSection({ settings, onChanged }: { settings: KbSettings | null; onChanged: () => void }) {
  const isSuper = useIsSuperAdmin();
  const { busy, message, setMessage, act } = useAction();
  const [filters, setFilters] = useState({ skill: '', profession: '', kind: '', status: '', tag: '' });
  const [search, setSearch] = useState('');
  const [committedSearch, setCommittedSearch] = useState('');
  useEffect(() => {
    const t = setTimeout(() => setCommittedSearch(search), 300);
    return () => clearTimeout(t);
  }, [search]);
  const list = useAccData(
    () => aiccKnowledgeApi.sources({ ...filters, search: committedSearch }),
    `${filters.skill}|${filters.profession}|${filters.kind}|${filters.status}|${filters.tag}|${committedSearch}`,
  );

  const [sourceId, setSourceId] = useState<string | null>(null);
  const [versionNo, setVersionNo] = useState<number | null>(null);
  const [diffPair, setDiffPair] = useState<{ from: number; to: number } | null>(null);
  const detail = useAccData<{ sid: string; d: KbSourceDetail } | null>(
    async () => (sourceId ? { sid: sourceId, d: await aiccKnowledgeApi.source(sourceId) } : null),
    `src:${sourceId ?? 'none'}`,
  );
  const det = detail.data && detail.data.sid === sourceId ? detail.data.d : null;
  const verKey = sourceId && versionNo ? `${sourceId}:${versionNo}` : 'none';
  const verData = useAccData<{ key: string; v: KbVersion } | null>(
    async () => (sourceId && versionNo ? { key: `${sourceId}:${versionNo}`, v: await aiccKnowledgeApi.version(sourceId, versionNo) } : null),
    `ver:${verKey}`,
  );
  const ver = verData.data && verData.data.key === verKey ? verData.data.v : null;
  const diffKey = sourceId && diffPair ? `${sourceId}:${diffPair.from}:${diffPair.to}` : 'none';
  const diffData = useAccData<{ key: string; r: KbDiffReport } | null>(
    async () => (sourceId && diffPair ? { key: `${sourceId}:${diffPair.from}:${diffPair.to}`, r: await aiccKnowledgeApi.diff(sourceId, diffPair.from, diffPair.to) } : null),
    `diff:${diffKey}`,
  );
  const diff = diffData.data && diffData.data.key === diffKey ? diffData.data.r : null;

  const [reason, setReason] = useState('');
  const [acknowledge, setAcknowledge] = useState(false);
  const reloadAll = () => {
    list.reload();
    detail.reload();
    verData.reload();
    diffData.reload();
    // An approval, rollback or retirement changes which slots are APPROVED.
    onChanged();
  };

  function open(id: string) {
    setSourceId(id);
    setVersionNo(null);
    setDiffPair(null);
    setReason('');
    setAcknowledge(false);
    setMessage(null);
  }

  const skills = settings?.skills ?? DEFAULT_SKILLS;
  const kinds = settings?.sourceKinds ?? DEFAULT_KINDS;
  const versions = det?.versions ?? [];
  const approvedNo = det?.summary.approvedVersion ?? null;
  const signalCount = ver?.provenance.injectionSignals.length ?? 0;

  return (
    <div className="space-y-4">
      <AddSection settings={settings} sourceId={sourceId} onSaved={(id) => { open(id); list.reload(); onChanged(); }} />

      <Card>
        <CardHeader>
          <CardTitle>Knowledge sources</CardTitle>
          <CardDescription>
            Every rulebook, blueprint, example and reference the Command Centre may ground itself in, with where it came from and every version. Imported text is untrusted
            data: it is never obeyed and never placed in a system prompt. An import is always a draft; only a Super Admin approves an exact version. Changing a source never
            changes a bundle, an asset or a candidate-facing session: a bundle pins an exact version reference.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <div className="flex flex-wrap gap-2">
            <select aria-label="Skill" className={`${fieldClass} w-auto`} value={filters.skill} onChange={(e) => setFilters({ ...filters, skill: e.target.value })}>
              <option value="">All skills</option>
              {skills.map((s) => (
                <option key={s} value={s}>
                  {s}
                </option>
              ))}
            </select>
            <input aria-label="Profession" placeholder="Profession" className={`${fieldClass} w-36`} value={filters.profession} onChange={(e) => setFilters({ ...filters, profession: e.target.value })} />
            <select aria-label="Kind" className={`${fieldClass} w-auto`} value={filters.kind} onChange={(e) => setFilters({ ...filters, kind: e.target.value })}>
              <option value="">All kinds</option>
              {kinds.map((k) => (
                <option key={k} value={k}>
                  {k.replace(/_/g, ' ')}
                </option>
              ))}
            </select>
            <select aria-label="Status" className={`${fieldClass} w-auto`} value={filters.status} onChange={(e) => setFilters({ ...filters, status: e.target.value })}>
              <option value="">Any status</option>
              <option value="draft">draft</option>
              <option value="approved">approved</option>
              <option value="retired">retired</option>
            </select>
            <input aria-label="Tag" placeholder="Tag" className={`${fieldClass} w-36`} value={filters.tag} onChange={(e) => setFilters({ ...filters, tag: e.target.value })} />
            <input aria-label="Search" placeholder="Search title, tags or text" className={`${fieldClass} w-64`} value={search} onChange={(e) => setSearch(e.target.value)} />
          </div>
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Title</th>
                  <th className={thClass}>Skill / kind</th>
                  <th className={thClass}>Latest</th>
                  <th className={thClass}>Approved</th>
                  <th className={thClass}>Signals</th>
                  <th className={thClass}>Updated</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(list.data?.items ?? []).map((s) => (
                  <tr key={s.sourceId}>
                    <td className={tdClass}>
                      {s.title}
                      {s.tags.length > 0 ? <span className="block text-xs text-admin-fg-muted">{s.tags.join(', ')}</span> : null}
                    </td>
                    <td className={tdClass}>
                      {s.skill}
                      {s.profession ? ` / ${s.profession}` : ''}
                      <span className="block text-xs text-admin-fg-muted">{s.kind.replace(/_/g, ' ')}</span>
                    </td>
                    <td className={tdClass}>
                      v{s.latestVersion} <StatusBadge status={s.latestStatus} />
                    </td>
                    <td className={tdClass}>{s.approvedVersion !== null ? <Badge variant="success">v{s.approvedVersion}</Badge> : <span className="text-admin-fg-muted">none</span>}</td>
                    <td className={tdClass}>{s.injectionSignals > 0 ? <Badge variant="warning">{s.injectionSignals}</Badge> : <span className="text-admin-fg-muted">0</span>}</td>
                    <td className={tdClass}>{formatTime(s.updatedAt)}</td>
                    <td className={tdClass}>
                      <Button variant="outline" size="sm" onClick={() => open(s.sourceId)}>
                        Open
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!list.loading && !list.error && (list.data?.items.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No knowledge sources yet.</p> : null}
          </div>
        </CardContent>
      </Card>

      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}
      {sourceId && !det && detail.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}

      {det ? (
        <Card>
          <CardHeader>
            <CardTitle>{det.summary.title}</CardTitle>
            <CardDescription>
              {det.summary.skill}
              {det.summary.profession ? ` / ${det.summary.profession}` : ''} / {det.summary.kind.replace(/_/g, ' ')} / {det.summary.versionCount} version(s)
              {approvedNo !== null ? ` / the current approved version is v${approvedNo}` : ' / nothing is approved yet, so nothing can govern production'}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4 text-sm">
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Version</th>
                    <th className={thClass}>Status</th>
                    <th className={thClass}>Supplied by</th>
                    <th className={thClass}>Text hash and reference</th>
                    <th className={thClass}>Approval</th>
                    <th className={thClass} />
                  </tr>
                </thead>
                <tbody>
                  {versions.map((v, index) => {
                    const previous = versions[index + 1];
                    return (
                      <tr key={v.versionNumber}>
                        <td className={tdClass}>
                          v{v.versionNumber}
                          {v.versionLabel ? <span className="block text-xs text-admin-fg-muted">{v.versionLabel}</span> : null}
                          <span className="block text-xs text-admin-fg-muted">{formatTime(v.createdAt)}</span>
                        </td>
                        <td className={tdClass}>
                          <StatusBadge status={v.status} />
                          {v.provenance.injectionSignals.length > 0 ? <Badge variant="warning" className="ml-1">{v.provenance.injectionSignals.length} signal(s)</Badge> : null}
                        </td>
                        <td className={tdClass}>
                          {v.provenance.suppliedBy}
                          {v.provenance.fileName ? <span className="block text-xs text-admin-fg-muted">{v.provenance.fileName} ({v.provenance.format})</span> : null}
                          {v.provenance.origin ? <span className="block text-xs text-admin-fg-muted">{v.provenance.origin}</span> : null}
                        </td>
                        <td className={tdClass}>
                          <code className="text-xs">{v.sha256.slice(0, 12)}</code> / {v.charCount.toLocaleString()} chars
                          <span className="block break-all text-xs text-admin-fg-muted">{v.reference}</span>
                        </td>
                        <td className={tdClass}>
                          {v.approval ? (
                            <>
                              {v.approval.approvedByName}
                              {v.approval.isRollback ? <Badge variant="info" className="ml-1">rollback to v{v.approval.rolledBackToVersion}</Badge> : null}
                              <span className="block text-xs text-admin-fg-muted">{formatTime(v.approval.approvedAt)}</span>
                            </>
                          ) : (
                            <span className="text-admin-fg-muted">not approved</span>
                          )}
                        </td>
                        <td className={tdClass}>
                          <div className="flex flex-wrap gap-1">
                            <Button variant="outline" size="sm" onClick={() => { setVersionNo(v.versionNumber); setReason(''); setAcknowledge(false); setMessage(null); }}>
                              Read
                            </Button>
                            {previous ? (
                              <Button variant="outline" size="sm" onClick={() => setDiffPair({ from: previous.versionNumber, to: v.versionNumber })}>
                                Compare with v{previous.versionNumber}
                              </Button>
                            ) : null}
                          </div>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>

            {diffKey !== 'none' && diffData.error ? <Notice tone="error">{diffData.error}</Notice> : null}
            {diff ? (
              <div className="space-y-2">
                <p className="font-medium">
                  v{diff.from.versionNumber} to v{diff.to.versionNumber}: {diff.diff.added} line(s) added, {diff.diff.removed} removed, {diff.diff.unchanged} unchanged
                  {diff.sameText ? ' (the words are identical; only the details changed)' : ''}
                  {diff.diff.approximate ? ' (very long text: shown by set comparison, not exact order)' : ''}
                </p>
                <pre className="max-h-96 overflow-auto rounded-admin-lg border border-admin-border bg-admin-bg-surface p-2 text-xs">
                  {diff.diff.lines.map((l, i) => (
                    <div
                      key={i}
                      className={l.op === 'add' ? 'bg-green-100 text-green-950 dark:bg-green-950 dark:text-green-100' : l.op === 'del' ? 'bg-red-100 text-red-950 dark:bg-red-950 dark:text-red-100' : 'text-admin-fg-muted'}
                    >
                      {l.op === 'add' ? '+ ' : l.op === 'del' ? '- ' : l.op === 'gap' ? '  ... ' : '  '}
                      {l.text}
                    </div>
                  ))}
                </pre>
              </div>
            ) : null}

            {verData.error ? <Notice tone="error">{verData.error}</Notice> : null}
            {versionNo && !ver && verData.loading ? <p className="text-admin-fg-muted">Loading the text...</p> : null}
            {ver ? (
              <div className="space-y-3">
                <p className="font-medium">
                  Version {ver.versionNumber} <StatusBadge status={ver.status} />
                </p>
                <Signals signals={ver.provenance.injectionSignals} warnings={ver.provenance.importWarnings} />
                <pre className="max-h-96 overflow-auto whitespace-pre-wrap rounded-admin-lg border border-admin-border bg-admin-bg-surface p-2 text-xs">{ver.text}</pre>

                {isSuper && ver.status === 'draft' ? (
                  <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                    <p className="font-medium">Approve this exact version</p>
                    <p className="text-xs text-admin-fg-muted">Approval is bound to the SHA-256 of the text above. It changes no bundle: a bundle must pin this version to use it.</p>
                    <label className="block text-xs font-medium text-admin-fg-muted">
                      Reason (3 to 1000 characters)
                      <input className={`${fieldClass} mt-1`} value={reason} maxLength={1000} onChange={(e) => setReason(e.target.value)} />
                    </label>
                    {signalCount > 0 ? (
                      <label className="flex items-start gap-2 text-xs">
                        <input type="checkbox" checked={acknowledge} onChange={(e) => setAcknowledge(e.target.checked)} />
                        <span>I have read all {signalCount} signal(s) against the text and I accept this version as data.</span>
                      </label>
                    ) : null}
                    <Button
                      size="sm"
                      disabled={busy || reason.trim().length < 3 || (signalCount > 0 && !acknowledge)}
                      onClick={() => void act('Approval', () => aiccKnowledgeApi.approve(ver.sourceId, ver.versionNumber, reason.trim(), acknowledge), reloadAll)}
                    >
                      Approve version {ver.versionNumber}
                    </Button>
                  </div>
                ) : null}

                {isSuper && ver.status === 'approved' && approvedNo !== ver.versionNumber ? (
                  <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                    <p className="font-medium">Roll back to this approved version</p>
                    <p className="text-xs text-admin-fg-muted">This creates a new, approved version with these exact words. Earlier versions are kept.</p>
                    <label className="block text-xs font-medium text-admin-fg-muted">
                      Reason (3 to 1000 characters)
                      <input className={`${fieldClass} mt-1`} value={reason} maxLength={1000} onChange={(e) => setReason(e.target.value)} />
                    </label>
                    <Button
                      variant="outline"
                      size="sm"
                      disabled={busy || reason.trim().length < 3}
                      onClick={() => void act('Rollback', () => aiccKnowledgeApi.rollback(ver.sourceId, ver.versionNumber, reason.trim()), reloadAll)}
                    >
                      Roll back to version {ver.versionNumber}
                    </Button>
                  </div>
                ) : null}
              </div>
            ) : null}

            {isSuper && det.summary.latestStatus !== 'retired' ? (
              <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                <p className="font-medium">Retire this source</p>
                <p className="text-xs text-admin-fg-muted">Every version is retired and nothing from this source can be approved or rolled back to. Published assets are not changed.</p>
                <label className="block text-xs font-medium text-admin-fg-muted">
                  Reason (3 to 1000 characters)
                  <input className={`${fieldClass} mt-1`} value={reason} maxLength={1000} onChange={(e) => setReason(e.target.value)} />
                </label>
                <Button variant="destructive" size="sm" disabled={busy || reason.trim().length < 3} onClick={() => void act('Retirement', () => aiccKnowledgeApi.retire(det.summary.sourceId, reason.trim()), reloadAll)}>
                  Retire source
                </Button>
              </div>
            ) : null}
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}

// ── Add: import a file or type text ────────────────────────────────────────

function AddSection({ settings, sourceId, onSaved }: { settings: KbSettings | null; sourceId: string | null; onSaved: (sourceId: string) => void }) {
  const canEdit = useCanEdit();
  const { busy, message, setMessage, act } = useAction();
  const [mode, setMode] = useState<'file' | 'text'>('file');
  const [asNewVersion, setAsNewVersion] = useState(false);
  const [file, setFile] = useState<File | null>(null);
  // Changing the key makes React replace the file input, which is the only way to clear a chosen file.
  const [fileInputKey, setFileInputKey] = useState(0);
  const [form, setForm] = useState({ title: '', kind: '', skill: '', profession: '', tags: '', versionLabel: '', suppliedBy: '', origin: '', text: '' });
  const [result, setResult] = useState<KbImportResult | null>(null);
  const skills = settings?.skills ?? DEFAULT_SKILLS;
  const kinds = settings?.sourceKinds ?? DEFAULT_KINDS;
  const accept = (settings?.allowedExtensions ?? ['pdf', 'docx', 'txt', 'md']).map((e) => `.${e}`).join(',');
  // A new version of the open source keeps its own kind, skill, tags and so on unless a field is filled in here.
  const target = asNewVersion && sourceId ? sourceId : null;
  const tags = form.tags.split(',').map((t) => t.trim()).filter(Boolean);
  const hasKindAndSkill = form.kind !== '' && form.skill !== '';
  const hasContent = mode === 'file' ? file !== null : form.text.trim().length > 0;
  const needsTitle = target === null && mode === 'text' && form.title.trim().length === 0;
  const ready = hasContent && (target !== null || hasKindAndSkill) && !needsTitle;
  const opt = (value: string) => (value.trim() ? value.trim() : undefined);

  if (!canEdit) {
    return (
      <Card>
        <CardHeader>
          <CardTitle>Add knowledge</CardTitle>
          <CardDescription>Importing and typing knowledge needs the Content Editor role.</CardDescription>
        </CardHeader>
      </Card>
    );
  }

  async function submit() {
    setResult(null);
    if (mode === 'file') {
      if (!file) return;
      const data = new FormData();
      data.set('file', file);
      if (target) data.set('sourceId', target);
      for (const [key, value] of Object.entries({ title: form.title, kind: form.kind, skill: form.skill, profession: form.profession, tags: form.tags, versionLabel: form.versionLabel, suppliedBy: form.suppliedBy, origin: form.origin })) {
        if (value.trim()) data.set(key, value.trim());
      }
      await act(
        'Import',
        async () => {
          const r = await aiccKnowledgeApi.importFile(data);
          setResult(r);
          setFile(null);
          setFileInputKey((k) => k + 1);
          onSaved(r.version.sourceId);
          return `Imported as draft version ${r.version.versionNumber}. It is not approved: read the text and any signals, then ask a Super Admin to approve it.`;
        },
      );
      return;
    }

    const input = {
      title: opt(form.title),
      kind: opt(form.kind),
      skill: opt(form.skill),
      profession: opt(form.profession),
      tags: tags.length > 0 ? tags : undefined,
      versionLabel: opt(form.versionLabel),
      suppliedBy: opt(form.suppliedBy),
      origin: opt(form.origin),
      text: form.text,
    };
    await act('Save', async () => {
      const v = target ? await aiccKnowledgeApi.addVersion(target, input) : await aiccKnowledgeApi.createSource(input);
      setResult({ version: v, format: 'text', warnings: v.provenance.importWarnings, injectionSignals: v.provenance.injectionSignals, isDraft: true });
      setForm({ ...form, text: '' });
      onSaved(v.sourceId);
      return `Saved as draft version ${v.versionNumber}. It is not approved.`;
    });
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Add knowledge</CardTitle>
        <CardDescription>
          Import a PDF, Word or text file, or type or paste text. It becomes a DRAFT with its provenance recorded. Instruction-like text and hidden characters are reported, never
          obeyed. A scanned PDF has no text layer and is reported as unread
          {settings ? (settings.paidOcrAllowed ? ' (paid OCR is switched ON on the Tunables page; it also needs the paid-generation switch and room under the daily spend limit, and each OCR read is written to the spend ledger)' : ' (paid OCR is OFF, so no OCR is run and nothing is spent)') : ''}.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <div className="flex flex-wrap gap-2">
          <Button variant={mode === 'file' ? 'primary' : 'outline'} size="sm" onClick={() => setMode('file')}>
            Import a file
          </Button>
          <Button variant={mode === 'text' ? 'primary' : 'outline'} size="sm" onClick={() => setMode('text')}>
            Type or paste text
          </Button>
          {sourceId ? (
            <label className="flex items-center gap-2 text-xs">
              <input type="checkbox" checked={asNewVersion} onChange={(e) => setAsNewVersion(e.target.checked)} />
              Add as a new version of the open source
            </label>
          ) : null}
        </div>

        {mode === 'file' ? (
          <label className="block text-xs font-medium text-admin-fg-muted">
            File ({(settings?.allowedExtensions ?? ['pdf', 'docx', 'txt', 'md']).join(', ')}; at most {settings?.maxUploadMegabytes ?? 10} MB)
            <input key={fileInputKey} type="file" accept={accept} className={`${fieldClass} mt-1`} onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
          </label>
        ) : null}

        <div className="grid gap-2 md:grid-cols-3">
          <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
            Title {mode === 'file' ? '(optional: the file name is used)' : ''}
            <input className={`${fieldClass} mt-1`} value={form.title} maxLength={256} onChange={(e) => setForm({ ...form, title: e.target.value })} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Version label
            <input className={`${fieldClass} mt-1`} value={form.versionLabel} maxLength={64} onChange={(e) => setForm({ ...form, versionLabel: e.target.value })} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Kind
            <select className={`${fieldClass} mt-1`} value={form.kind} onChange={(e) => setForm({ ...form, kind: e.target.value })}>
              <option value="">{target ? "(keep the source's own)" : 'Choose a kind...'}</option>
              {kinds.map((k) => (
                <option key={k} value={k}>
                  {k.replace(/_/g, ' ')}
                </option>
              ))}
            </select>
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Skill
            <select className={`${fieldClass} mt-1`} value={form.skill} onChange={(e) => setForm({ ...form, skill: e.target.value })}>
              <option value="">{target ? "(keep the source's own)" : 'Choose a skill...'}</option>
              {skills.map((s) => (
                <option key={s} value={s}>
                  {s}
                </option>
              ))}
            </select>
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Profession (optional)
            <input className={`${fieldClass} mt-1`} value={form.profession} maxLength={32} onChange={(e) => setForm({ ...form, profession: e.target.value })} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted md:col-span-3">
            Tags (comma separated)
            <input className={`${fieldClass} mt-1`} value={form.tags} onChange={(e) => setForm({ ...form, tags: e.target.value })} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Who supplied it
            <input className={`${fieldClass} mt-1`} value={form.suppliedBy} maxLength={128} onChange={(e) => setForm({ ...form, suppliedBy: e.target.value })} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted md:col-span-2">
            Origin (where it came from)
            <input className={`${fieldClass} mt-1`} value={form.origin} maxLength={256} onChange={(e) => setForm({ ...form, origin: e.target.value })} />
          </label>
        </div>

        {mode === 'text' ? (
          <label className="block text-xs font-medium text-admin-fg-muted">
            Text
            <textarea className={`${fieldClass} mt-1 min-h-40 font-mono`} value={form.text} onChange={(e) => setForm({ ...form, text: e.target.value })} />
          </label>
        ) : null}

        <Button size="sm" disabled={busy || !ready} onClick={() => void submit()}>
          {mode === 'file' ? (target ? 'Import as a new version (draft)' : 'Import as a draft') : target ? 'Save as a new version (draft)' : 'Save as a draft'}
        </Button>
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {result ? <Signals signals={result.injectionSignals} warnings={result.warnings} /> : null}
        {!message && !result ? null : <button type="button" className="text-xs underline" onClick={() => { setResult(null); setMessage(null); }}>Clear</button>}
      </CardContent>
    </Card>
  );
}

// ── Future source slots ────────────────────────────────────────────────────

function SlotsSection({ refreshKey }: { refreshKey: number }) {
  // The slots are read again whenever a source is imported, saved, approved, rolled back or retired (refreshKey changes).
  const slots = useAccData<{ groups: KbSlotGroup[] }>(() => aiccKnowledgeApi.slots(), String(refreshKey));
  return (
    <Card>
      <CardHeader>
        <CardTitle>Source slots</CardTitle>
        <CardDescription>
          What each skill still needs before its factory can be configured. A slot with nothing behind it says NOT SUPPLIED. A slot is APPROVED only when an approved version exists
          in the register above. Nothing pending is ever shown as uploaded or approved, and Reading and Listening generation stays disabled until the owner supplies and approves the
          package.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        {slots.error ? <Notice tone="error">{slots.error}</Notice> : null}
        {(slots.data?.groups ?? []).map((g) => (
          <div key={g.skill} className="space-y-2 rounded-admin-lg border border-admin-border p-3">
            <p className="font-medium">
              {g.skill} {g.agentActivation ? <StatusBadge status={g.agentActivation} /> : null}
            </p>
            <p className="text-xs text-admin-fg-muted">{g.notice}</p>
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Slot</th>
                    <th className={thClass}>Status</th>
                    <th className={thClass}>Approved</th>
                    <th className={thClass}>Draft only</th>
                    <th className={thClass}>Named dependencies it waits on</th>
                  </tr>
                </thead>
                <tbody>
                  {g.slots.map((s) => (
                    <tr key={s.kind}>
                      <td className={tdClass}>{s.label}</td>
                      <td className={tdClass}>
                        <Badge variant={SLOT_TONE(s.status)}>{s.status}</Badge>
                      </td>
                      <td className={tdClass}>{s.approvedSources}</td>
                      <td className={tdClass}>{s.draftSources}</td>
                      <td className={tdClass}>
                        {s.dependsOn.length === 0 ? <span className="text-admin-fg-muted">none named</span> : (
                          <ul className="list-disc pl-4 text-xs">
                            {s.dependsOn.map((d) => (
                              <li key={d}>{d}</li>
                            ))}
                          </ul>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {g.missingDependencies.length > 0 ? (
              <details className="text-xs">
                <summary className="cursor-pointer">All {g.missingDependencies.length} named dependencies of this agent, as registered</summary>
                <ul className="list-disc pl-5">
                  {g.missingDependencies.map((d) => (
                    <li key={d}>{d}</li>
                  ))}
                </ul>
              </details>
            ) : null}
          </div>
        ))}
      </CardContent>
    </Card>
  );
}

// ── Rule classes ───────────────────────────────────────────────────────────

function RulesSection({ settings }: { settings: KbSettings | null }) {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const { busy, message, setMessage, act } = useAction();
  const [filters, setFilters] = useState({ skill: '', profession: '', cls: '', status: '' });
  const [search, setSearch] = useState('');
  const [committedSearch, setCommittedSearch] = useState('');
  useEffect(() => {
    const t = setTimeout(() => setCommittedSearch(search), 300);
    return () => clearTimeout(t);
  }, [search]);
  const list = useAccData(
    () => aiccKnowledgeApi.rules({ skill: filters.skill, profession: filters.profession, class: filters.cls, status: filters.status, search: committedSearch }),
    `${filters.skill}|${filters.profession}|${filters.cls}|${filters.status}|${committedSearch}`,
  );
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const diffData = useAccData<{ id: string; d: KbRuleDiff } | null>(
    async () => (selectedId ? { id: selectedId, d: await aiccKnowledgeApi.ruleDiff(selectedId) } : null),
    `rd:${selectedId ?? 'none'}`,
  );
  const ruleDiff = diffData.data && diffData.data.id === selectedId ? diffData.data.d : null;
  const [showGoverning, setShowGoverning] = useState(false);
  const governing = useAccData<KbGoverningReport | null>(
    () => (showGoverning ? aiccKnowledgeApi.productionGoverning({ skill: filters.skill, profession: filters.profession }) : Promise.resolve(null)),
    `gov:${showGoverning}|${filters.skill}|${filters.profession}`,
  );
  const [golden, setGolden] = useState('');
  const [reason, setReason] = useState('');
  const [draft, setDraft] = useState({ ruleId: '', skill: 'writing', profession: '', cls: 'UNVERIFIED', title: '', rationale: '', sourceReference: '' });
  const [suggest, setSuggest] = useState({ skill: 'writing', profession: 'Medicine' });
  const [suggestion, setSuggestion] = useState<KbRuleImportResult | null>(null);
  const skills = (settings?.skills ?? DEFAULT_SKILLS).filter((s) => s !== 'general');
  const reloadAll = () => {
    list.reload();
    diffData.reload();
    governing.reload();
  };

  function select(id: string) {
    setSelectedId(id);
    setGolden('');
    setReason('');
    setMessage(null);
  }

  const proposed = ruleDiff?.proposed ?? null;

  return (
    <Card>
      <CardHeader>
        <CardTitle>Rule classes</CardTitle>
        <CardDescription>
          Every rule is OFFICIAL_CRITERION (a documented official OET criterion), HOUSE_STYLE (a Dr Hesham model-answer generation preference) or UNVERIFIED (proposed, ambiguous or
          disputed). A new classification is a draft. Only a Super Admin activates one, with the reference of a golden-set run. Only ACTIVE official and house-style rules can govern
          production; an UNVERIFIED rule never does. House style never becomes a candidate penalty on its own, and an approved example is not automatically a rule.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        <div className="flex flex-wrap gap-2">
          <select aria-label="Skill" className={`${fieldClass} w-auto`} value={filters.skill} onChange={(e) => setFilters({ ...filters, skill: e.target.value })}>
            <option value="">All skills</option>
            {(settings?.skills ?? DEFAULT_SKILLS).map((s) => (
              <option key={s} value={s}>
                {s}
              </option>
            ))}
          </select>
          <input aria-label="Profession" placeholder="Profession (or all)" className={`${fieldClass} w-40`} value={filters.profession} onChange={(e) => setFilters({ ...filters, profession: e.target.value })} />
          <select aria-label="Class" className={`${fieldClass} w-auto`} value={filters.cls} onChange={(e) => setFilters({ ...filters, cls: e.target.value })}>
            <option value="">All classes</option>
            {RULE_CLASSES.map((c) => (
              <option key={c} value={c}>
                {c}
              </option>
            ))}
          </select>
          <select aria-label="Status" className={`${fieldClass} w-auto`} value={filters.status} onChange={(e) => setFilters({ ...filters, status: e.target.value })}>
            <option value="">Any status</option>
            <option value="draft">draft</option>
            <option value="active">active</option>
            <option value="superseded">superseded</option>
            <option value="discarded">discarded</option>
          </select>
          <input aria-label="Search" placeholder="Search rule id, title or rationale" className={`${fieldClass} w-64`} value={search} onChange={(e) => setSearch(e.target.value)} />
          <Button variant="outline" size="sm" onClick={() => setShowGoverning((v) => !v)}>
            {showGoverning ? 'Hide what governs production' : 'Show what governs production'}
          </Button>
        </div>

        {showGoverning ? (
          <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
            {governing.error ? <Notice tone="error">{governing.error}</Notice> : null}
            {governing.data ? (
              <>
                <p className="text-xs text-admin-fg-muted">{governing.data.notice}</p>
                <p>
                  <strong>{governing.data.rules.length}</strong> rule(s) govern production. Excluded: {governing.data.excludedUnverified} active UNVERIFIED, {governing.data.excludedDrafts} draft(s).
                </p>
                <ul className="max-h-60 space-y-1 overflow-auto text-xs">
                  {governing.data.rules.map((r) => (
                    <li key={r.id}>
                      <Badge variant={CLASS_TONE[r.class]}>{r.class}</Badge> {r.skill} / {r.profession ?? 'all'} / {r.ruleId} {r.title ? `- ${r.title}` : ''}{' '}
                      <span className="text-admin-fg-muted">(golden run {r.goldenSetRunRef ?? '-'})</span>
                    </li>
                  ))}
                </ul>
              </>
            ) : governing.loading ? (
              <p className="text-xs text-admin-fg-muted">Loading...</p>
            ) : null}
          </div>
        ) : null}

        {list.error ? <Notice tone="error">{list.error}</Notice> : null}
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Rule</th>
                <th className={thClass}>Skill / profession</th>
                <th className={thClass}>Class</th>
                <th className={thClass}>Status</th>
                <th className={thClass}>Governs production</th>
                <th className={thClass} />
              </tr>
            </thead>
            <tbody>
              {(list.data?.items ?? []).map((r) => (
                <tr key={r.id}>
                  <td className={tdClass}>
                    <code className="text-xs">{r.ruleId}</code>
                    {r.title ? <span className="block text-xs text-admin-fg-muted">{r.title}</span> : null}
                  </td>
                  <td className={tdClass}>
                    {r.skill} / {r.profession ?? 'all'}
                  </td>
                  <td className={tdClass}>
                    <Badge variant={CLASS_TONE[r.class]}>{r.class}</Badge>
                  </td>
                  <td className={tdClass}>
                    <Badge variant={RULE_STATUS_TONE[r.status]}>{r.status}</Badge>
                    {r.origin === 'suggested_from_rulebook' ? <Badge variant="outline" className="ml-1">suggested</Badge> : null}
                  </td>
                  <td className={tdClass}>{r.productionGoverning ? <Badge variant="success">yes</Badge> : <span className="text-admin-fg-muted">no</span>}</td>
                  <td className={tdClass}>
                    <Button variant="outline" size="sm" onClick={() => select(r.id)}>
                      Open
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!list.loading && !list.error && (list.data?.items.length ?? 0) === 0 ? <p className="py-3 text-admin-fg-muted">No rule classifications match.</p> : null}
        </div>

        {diffData.error ? <Notice tone="error">{diffData.error}</Notice> : null}
        {selectedId && !proposed && diffData.loading ? <p className="text-admin-fg-muted">Loading...</p> : null}
        {proposed ? (
          <div className="space-y-3 rounded-admin-lg border border-admin-border p-3">
            <p className="font-medium">
              {proposed.ruleId} <Badge variant={CLASS_TONE[proposed.class]}>{proposed.class}</Badge> <Badge variant={RULE_STATUS_TONE[proposed.status]}>{proposed.status}</Badge>
            </p>
            <p>{proposed.rationale}</p>
            <p className="text-xs text-admin-fg-muted">
              Source reference: {proposed.sourceReference ?? 'none'}
              {proposed.suggestedAuthority ? ` / rulebook authority tag: ${proposed.suggestedAuthority}` : ''}
              {proposed.goldenSetRunRef ? ` / golden-set run: ${proposed.goldenSetRunRef}` : ''}
              {proposed.activatedBy ? ` / activated by ${proposed.activatedBy} ${formatTime(proposed.activatedAt)}` : ''}
            </p>
            <p className="text-xs">{proposed.candidateEffect}</p>
            {ruleDiff?.currentActive && ruleDiff.currentActive.id !== proposed.id ? (
              <div className="text-xs">
                <p className="font-medium">Compared with the currently active classification</p>
                {ruleDiff.changes.length === 0 ? (
                  <p className="text-admin-fg-muted">No difference.</p>
                ) : (
                  <ul className="list-disc space-y-0.5 pl-5">
                    {ruleDiff.changes.map((c) => (
                      <li key={c.field}>
                        {c.field}: <span className="line-through">{c.from ?? 'empty'}</span> to <strong>{c.to ?? 'empty'}</strong>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            ) : proposed.status === 'draft' ? (
              <p className="text-xs text-admin-fg-muted">There is no active classification for this rule yet, so this would be the first.</p>
            ) : null}

            {proposed.status === 'draft' && (canEdit || isSuper) ? (
              <div className="space-y-2">
                <label className="block text-xs font-medium text-admin-fg-muted">
                  Reason (3 to 1000 characters)
                  <input className={`${fieldClass} mt-1`} value={reason} maxLength={1000} onChange={(e) => setReason(e.target.value)} />
                </label>
                {isSuper ? (
                  <label className="block text-xs font-medium text-admin-fg-muted">
                    Golden-set run reference (the id of the evaluation run that tested this change)
                    <input className={`${fieldClass} mt-1`} value={golden} maxLength={128} onChange={(e) => setGolden(e.target.value)} />
                  </label>
                ) : null}
                <div className="flex flex-wrap gap-2">
                  {isSuper ? (
                    <Button size="sm" disabled={busy || golden.trim().length < 3 || reason.trim().length < 3} onClick={() => void act('Activation', () => aiccKnowledgeApi.activateRule(proposed.id, golden.trim(), reason.trim()), reloadAll)}>
                      Activate
                    </Button>
                  ) : (
                    <span className="text-xs text-admin-fg-muted">Only a Super Admin can activate a classification.</span>
                  )}
                  {canEdit ? (
                    <Button variant="outline" size="sm" disabled={busy || reason.trim().length < 3} onClick={() => void act('Discard', () => aiccKnowledgeApi.discardRule(proposed.id, reason.trim()), reloadAll)}>
                      Discard draft
                    </Button>
                  ) : null}
                </div>
              </div>
            ) : null}
          </div>
        ) : null}

        {canEdit ? (
          <div className="grid gap-4 md:grid-cols-2">
            <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
              <p className="font-medium">New classification (draft)</p>
              <div className="grid grid-cols-2 gap-2">
                <label className="text-xs font-medium text-admin-fg-muted">
                  Rule id
                  <input className={`${fieldClass} mt-1`} value={draft.ruleId} maxLength={40} onChange={(e) => setDraft({ ...draft, ruleId: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Skill
                  <select className={`${fieldClass} mt-1`} value={draft.skill} onChange={(e) => setDraft({ ...draft, skill: e.target.value })}>
                    {(settings?.skills ?? DEFAULT_SKILLS).map((s) => (
                      <option key={s} value={s}>
                        {s}
                      </option>
                    ))}
                  </select>
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Profession (optional)
                  <input className={`${fieldClass} mt-1`} value={draft.profession} maxLength={32} onChange={(e) => setDraft({ ...draft, profession: e.target.value })} />
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Class
                  <select className={`${fieldClass} mt-1`} value={draft.cls} onChange={(e) => setDraft({ ...draft, cls: e.target.value })}>
                    {RULE_CLASSES.map((c) => (
                      <option key={c} value={c}>
                        {c}
                      </option>
                    ))}
                  </select>
                </label>
              </div>
              <label className="block text-xs font-medium text-admin-fg-muted">
                Title (optional)
                <input className={`${fieldClass} mt-1`} value={draft.title} maxLength={200} onChange={(e) => setDraft({ ...draft, title: e.target.value })} />
              </label>
              <label className="block text-xs font-medium text-admin-fg-muted">
                Rationale (3 to 2000 characters)
                <textarea className={`${fieldClass} mt-1 min-h-20`} value={draft.rationale} maxLength={2000} onChange={(e) => setDraft({ ...draft, rationale: e.target.value })} />
              </label>
              <label className="block text-xs font-medium text-admin-fg-muted">
                Source reference (required to activate an official criterion)
                <input className={`${fieldClass} mt-1`} value={draft.sourceReference} maxLength={512} onChange={(e) => setDraft({ ...draft, sourceReference: e.target.value })} />
              </label>
              <Button
                size="sm"
                disabled={busy || draft.ruleId.trim().length === 0 || draft.rationale.trim().length < 3}
                onClick={() =>
                  void act(
                    'Draft',
                    async () => {
                      const r = await aiccKnowledgeApi.createRule({ ruleId: draft.ruleId, skill: draft.skill, profession: draft.profession, class: draft.cls, title: draft.title, rationale: draft.rationale, sourceReference: draft.sourceReference });
                      select(r.id);
                      return `Draft saved for ${r.ruleId}. It governs nothing until a Super Admin activates it.`;
                    },
                    reloadAll,
                  )
                }
              >
                Save draft
              </Button>
            </div>

            <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
              <p className="font-medium">Suggest classes from an existing rulebook</p>
              <p className="text-xs text-admin-fg-muted">
                Reads the platform rulebook for a skill and profession, read-only, and proposes a class from each rule&apos;s authority tag: OET_OFFICIAL becomes OFFICIAL_CRITERION,
                DR_HESHAM_DIRECT becomes HOUSE_STYLE, everything else UNVERIFIED. Every suggestion is a draft and is never activated automatically.
              </p>
              <div className="grid grid-cols-2 gap-2">
                <label className="text-xs font-medium text-admin-fg-muted">
                  Skill
                  <select className={`${fieldClass} mt-1`} value={suggest.skill} onChange={(e) => setSuggest({ ...suggest, skill: e.target.value })}>
                    {skills.map((s) => (
                      <option key={s} value={s}>
                        {s}
                      </option>
                    ))}
                  </select>
                </label>
                <label className="text-xs font-medium text-admin-fg-muted">
                  Profession
                  <input className={`${fieldClass} mt-1`} value={suggest.profession} maxLength={32} onChange={(e) => setSuggest({ ...suggest, profession: e.target.value })} />
                </label>
              </div>
              <div className="flex flex-wrap gap-2">
                <Button variant="outline" size="sm" disabled={busy || suggest.profession.trim().length === 0} onClick={() => void act('Preview', async () => { setSuggestion(await aiccKnowledgeApi.importRuleSuggestions(suggest.skill, suggest.profession.trim(), true)); })}>
                  Preview
                </Button>
                <Button size="sm" disabled={busy || suggest.profession.trim().length === 0} onClick={() => void act('Suggestion import', async () => { const r = await aiccKnowledgeApi.importRuleSuggestions(suggest.skill, suggest.profession.trim(), false); setSuggestion(r); return `${r.created} draft classification(s) created. Nothing was activated.`; }, reloadAll)}>
                  Create the drafts
                </Button>
              </div>
              {suggestion ? (
                <div className="text-xs">
                  <p>
                    {suggestion.dryRun ? 'Preview' : 'Created'}: rulebook {suggestion.rulebookVersion ?? '-'} has {suggestion.rulesRead} rule(s); {suggestion.created} {suggestion.dryRun ? 'would be created' : 'created'},{' '}
                    {suggestion.alreadyClassified} already classified{suggestion.skippedByLimit > 0 ? `, ${suggestion.skippedByLimit} left for another run (the per-run limit)` : ''}.
                  </p>
                  <p>
                    {Object.entries(suggestion.byClass).map(([k, v]) => `${k}: ${v}`).join(' / ')}
                  </p>
                </div>
              ) : null}
            </div>
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}

// ── Panel ──────────────────────────────────────────────────────────────────

/** Knowledge centre: the source register with provenance, versions, injection-safe import, approval and rollback; the future Reading and Listening slots; and the rule class
 *  register (spec section 10, F09). */
export default function KnowledgePanel() {
  const settings = useAccData<KbSettings>(() => aiccKnowledgeApi.settings());
  const { busy, message, act } = useAction();
  const [selfCheck, setSelfCheck] = useState<AccSelfCheckReport | null>(null);
  const [slotsTick, setSlotsTick] = useState(0);

  return (
    <div className="space-y-4">
      {settings.error ? <Notice tone="error">{settings.error}</Notice> : null}
      <SourcesSection settings={settings.data} onChanged={() => setSlotsTick((n) => n + 1)} />
      <SlotsSection refreshKey={slotsTick} />
      <RulesSection settings={settings.data} />

      <Card>
        <CardHeader>
          <CardTitle>Self-check of the import safety rules</CardTitle>
          <CardDescription>
            Runs malicious fixture documents and ordinary clinical text through the real scanner and importer on the server: every fixture must be flagged, ordinary text must not, the
            text must come back unchanged as data, and the version comparison, rule-class mapping and slot rules must hold. Nothing is stored and no AI is called. It does not test how a
            model would react to an injection.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <Button variant="outline" size="sm" disabled={busy} onClick={() => void act('Self-check', async () => { setSelfCheck(await aiccKnowledgeApi.selfCheck()); })}>
            <ShieldCheck className="h-4 w-4" aria-hidden="true" />
            Run self-check
          </Button>
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          {selfCheck ? (
            <div className="space-y-2">
              <p className="text-admin-fg-muted">
                Ran {formatTime(selfCheck.ranAt)}: <strong>{selfCheck.passed}</strong> of {selfCheck.total} passed{selfCheck.failed > 0 ? `, ${selfCheck.failed} FAILED` : ''}.
              </p>
              <ul className="space-y-1">
                {selfCheck.cases.map((c) => (
                  <li key={`${c.group}-${c.name}`} className="flex flex-wrap items-start gap-2">
                    {c.ok ? <Badge variant="success">Pass</Badge> : <Badge variant="danger">Fail</Badge>}
                    <span className="min-w-0 flex-1">
                      {c.group}: {c.name} <span className="text-admin-fg-muted">({c.detail})</span>
                    </span>
                  </li>
                ))}
              </ul>
            </div>
          ) : null}
        </CardContent>
      </Card>
    </div>
  );
}
