'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import type { AccAssetDetail } from '@/lib/api/ai-command-centre';
import { aiccWritingApi, type WrImportExtraction, type WrReadiness } from '@/lib/api/aicc-writing';
import { Notice, errorText, fieldClass, tableClass, tdClass, thClass } from './shared';
import { Field } from './writing-ui';

interface Props {
  readiness: WrReadiness | null;
  canEdit: boolean;
  onOpenVersion: (versionId: string) => void;
  onModelAnswer: (target: { versionId: string; title: string }) => void;
}

interface EditableLine {
  key: number;
  text: string;
  relevance: string;
  flags: string[];
}

const RELEVANCE = ['unlabelled', 'essential', 'supporting', 'background', 'irrelevant'];

/** Import wizard (AT-W6): upload a PDF, Word or text file, or paste text; see the numbered lines the importer found; fix them; then confirm. The text
 *  is untrusted data. Instruction-like wording is reported and flagged line by line and is never obeyed. For text read from a photographed answer booklet,
 *  printed booklet instructions are labelled and removed so they can never be counted or assessed as a candidate's writing. */
export default function WritingImportPanel({ readiness, canEdit, onOpenVersion, onModelAnswer }: Props) {
  const [mode, setMode] = useState<'file' | 'text'>('file');
  const [file, setFile] = useState<File | null>(null);
  const [text, setText] = useState('');
  const [paperScan, setPaperScan] = useState(false);
  const [extraction, setExtraction] = useState<WrImportExtraction | null>(null);
  const [lines, setLines] = useState<EditableLine[]>([]);
  const [form, setForm] = useState({
    profession: '', letterType: 'LT-RR', setting: '', title: '', recipientName: '', recipientRole: '', knowsPatient: 'unknown', address: '',
    taskInstruction: '', writerRole: '', todayDate: '', purpose: '',
  });
  const [confirmed, setConfirmed] = useState(false);
  const [created, setCreated] = useState<AccAssetDetail | null>(null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  const professions = readiness?.professions ?? [];
  // No default: the profession picks the rulebook, so the administrator chooses it (never the first of the list, never Medicine; QA 5 Dec 2026).
  const profession = form.profession;

  async function extract() {
    setBusy(true);
    setMessage(null);
    setCreated(null);
    try {
      const e = mode === 'file' && file ? await aiccWritingApi.importFile(file, paperScan) : await aiccWritingApi.importText(text, paperScan);
      setExtraction(e);
      setLines(e.lines.map((l) => ({ key: l.n, text: l.text, relevance: l.relevance, flags: l.flags })));
      setConfirmed(false);
      setMessage({ tone: 'ok', text: `${e.lines.length} line(s) found. Check them below before you confirm.` });
    } catch (err) {
      setMessage({ tone: 'error', text: errorText(err) });
    } finally {
      setBusy(false);
    }
  }

  async function confirm() {
    if (!extraction) return;
    setBusy(true);
    setMessage(null);
    try {
      const address = form.address.split('\n').map((l) => l.trim()).filter(Boolean);
      const detail = await aiccWritingApi.confirmImport(extraction.id, {
        profession,
        letterType: form.letterType,
        setting: form.setting.trim() || undefined,
        title: form.title.trim() || undefined,
        recipientName: form.recipientName.trim() || undefined,
        recipientRole: form.recipientRole.trim() || undefined,
        knowsPatient: form.knowsPatient === 'unknown' ? undefined : form.knowsPatient === 'yes',
        recipientAddress: address.length > 0 ? address : undefined,
        taskInstruction: form.taskInstruction.trim(),
        writerRole: form.writerRole.trim() || undefined,
        todayDate: form.todayDate.trim() || undefined,
        purpose: form.purpose.trim() || undefined,
        lines: lines.filter((l) => l.text.trim()).map((l) => ({ text: l.text, relevance: l.relevance })),
        confirmed: true,
      });
      setCreated(detail);
      setExtraction(null);
      setLines([]);
      setMessage({ tone: 'ok', text: 'The case notes were saved as a draft Writing asset with no model answer yet.' });
    } catch (err) {
      setMessage({ tone: 'error', text: errorText(err) });
    } finally {
      setBusy(false);
    }
  }

  const flagged = lines.filter((l) => l.flags.length > 0).length;
  const keptLines = lines.filter((l) => l.text.trim()).length;
  const canExtract = canEdit && !busy && (mode === 'file' ? file !== null : text.trim().length > 0);
  const canConfirm = canEdit && !busy && confirmed && keptLines > 0 && form.taskInstruction.trim().length > 0 && profession.length > 0;
  const importerMissing = readiness !== null && !readiness.importerAvailable;

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Import existing case notes</CardTitle>
          <CardDescription>
            The text is read as data: nothing written inside it is ever obeyed, and it never reaches a model as an instruction. You confirm the lines before anything is created, and the
            asset then goes through the same validators, independent review and human approval as any other.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {importerMissing ? (
            <Notice tone="info">The PDF and Word importer is not available in this deployment yet. You can still paste the case-note text.</Notice>
          ) : null}
          <div className="flex flex-wrap gap-2" role="group" aria-label="Import source">
            <Button size="sm" variant={mode === 'file' ? 'primary' : 'outline'} aria-pressed={mode === 'file'} onClick={() => setMode('file')}>
              Upload a file
            </Button>
            <Button size="sm" variant={mode === 'text' ? 'primary' : 'outline'} aria-pressed={mode === 'text'} onClick={() => setMode('text')}>
              Paste text
            </Button>
          </div>
          {mode === 'file' ? (
            <Field label="PDF, Word or text file" hint="The size limit is a setting on the Tunables page.">
              <input type="file" accept=".pdf,.docx,.txt,.md,application/pdf,text/plain" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
            </Field>
          ) : (
            <Field label="Case-note text">
              <textarea className={`${fieldClass} h-40`} value={text} onChange={(e) => setText(e.target.value)} />
            </Field>
          )}
          <label className="flex items-center gap-2 text-xs font-medium text-admin-fg-muted">
            <input type="checkbox" checked={paperScan} onChange={(e) => setPaperScan(e.target.checked)} />
            This text was read from a photographed or scanned answer booklet (remove the printed booklet instructions, header and page numbers)
          </label>
          <Button size="sm" disabled={!canExtract} loading={busy && !extraction} onClick={() => void extract()}>
            Extract the lines
          </Button>
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        </CardContent>
      </Card>

      {created ? (
        <Card>
          <CardHeader>
            <CardTitle>Created: {created.asset.title}</CardTitle>
            <CardDescription>Version 1 is a draft with no model answer. Create one for these notes, or open the draft.</CardDescription>
          </CardHeader>
          <CardContent className="flex flex-wrap gap-2">
            {created.asset.currentVersionId ? (
              <>
                <Button size="sm" variant="outline" onClick={() => onOpenVersion(created.asset.currentVersionId!)}>
                  Open the draft
                </Button>
                <Button size="sm" onClick={() => onModelAnswer({ versionId: created.asset.currentVersionId!, title: created.asset.title })}>
                  Create a model answer for these notes
                </Button>
              </>
            ) : null}
          </CardContent>
        </Card>
      ) : null}

      {extraction ? (
        <Card>
          <CardHeader>
            <CardTitle>Confirm the extraction</CardTitle>
            <CardDescription>
              {extraction.fileName} ({extraction.format}, {extraction.textLength.toLocaleString()} characters). Edit, delete or label lines; the numbering is rebuilt when you confirm.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3 text-sm">
            {extraction.injectionSignals.length > 0 ? (
              <Notice tone="error">
                Instruction-like wording was found ({extraction.injectionSignals.join(', ')}). It is kept as data and will not be obeyed; {flagged} line(s) are flagged below. Delete any line that is
                not a case note.
              </Notice>
            ) : null}
            {extraction.warnings.map((w) => (
              <Notice key={w} tone="info">
                {w}
              </Notice>
            ))}
            {extraction.removedBookletLines.length > 0 ? (
              <div>
                <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Printed booklet text removed ({extraction.removedBookletLines.length})</p>
                <ul className="list-disc pl-5 text-xs text-admin-fg-muted">
                  {extraction.removedBookletLines.map((r, i) => (
                    <li key={`${i}-${r.line}`}>
                      <span className="font-mono">{r.line}</span> ({r.family}): {r.reason}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}

            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>#</th>
                    <th className={thClass}>Line</th>
                    <th className={thClass}>Relevance</th>
                    <th className={thClass} />
                  </tr>
                </thead>
                <tbody>
                  {lines.map((l, i) => (
                    <tr key={l.key} className={l.flags.length > 0 ? 'bg-[var(--admin-danger-tint)]' : undefined}>
                      <td className={`${tdClass} w-10 font-mono text-xs`}>{i + 1}</td>
                      <td className={tdClass}>
                        <input
                          aria-label={`Line ${i + 1}`}
                          className={fieldClass}
                          value={l.text}
                          maxLength={600}
                          onChange={(e) => setLines((all) => all.map((x) => (x.key === l.key ? { ...x, text: e.target.value } : x)))}
                        />
                        {l.flags.length > 0 ? (
                          <span className="mt-1 flex flex-wrap gap-1">
                            {l.flags.map((f) => (
                              <Badge key={f} variant="danger" size="sm">
                                {f}
                              </Badge>
                            ))}
                          </span>
                        ) : null}
                      </td>
                      <td className={`${tdClass} w-40`}>
                        <select
                          aria-label={`Relevance of line ${i + 1}`}
                          className={fieldClass}
                          value={l.relevance}
                          onChange={(e) => setLines((all) => all.map((x) => (x.key === l.key ? { ...x, relevance: e.target.value } : x)))}
                        >
                          {RELEVANCE.map((r) => (
                            <option key={r} value={r}>
                              {r}
                            </option>
                          ))}
                        </select>
                      </td>
                      <td className={`${tdClass} w-20`}>
                        <Button size="sm" variant="ghost" onClick={() => setLines((all) => all.filter((x) => x.key !== l.key))}>
                          Delete
                        </Button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <Button
              size="sm"
              variant="outline"
              onClick={() => setLines((all) => [...all, { key: Math.max(0, ...all.map((x) => x.key)) + 1, text: '', relevance: 'unlabelled', flags: [] }])}
            >
              Add a line
            </Button>

            <div className="grid gap-3 md:grid-cols-3">
              <Field
                label="Profession (required)"
                hint={professions.length === 0 ? 'No profession is enabled for the Writing Factory. Add them on the Tunables page (aicc.wr.professions).' : undefined}
              >
                <select className={fieldClass} value={profession} onChange={(e) => setForm((f) => ({ ...f, profession: e.target.value }))}>
                  <option value="">Choose the profession</option>
                  {professions.map((p) => (
                    <option key={p} value={p}>
                      {p}
                    </option>
                  ))}
                </select>
              </Field>
              <Field label="Letter type">
                <select className={fieldClass} value={form.letterType} onChange={(e) => setForm((f) => ({ ...f, letterType: e.target.value }))}>
                  {(readiness?.letterTypes ?? [{ code: 'LT-RR', label: 'Routine referral' }]).map((t) => (
                    <option key={t.code} value={t.code}>
                      {t.label} ({t.code})
                    </option>
                  ))}
                </select>
              </Field>
              <Field label="Setting">
                <input className={fieldClass} value={form.setting} maxLength={256} onChange={(e) => setForm((f) => ({ ...f, setting: e.target.value }))} />
              </Field>
              <Field label="Title (optional)">
                <input className={fieldClass} value={form.title} maxLength={250} onChange={(e) => setForm((f) => ({ ...f, title: e.target.value }))} />
              </Field>
              <Field label="Recipient name">
                <input className={fieldClass} value={form.recipientName} maxLength={200} onChange={(e) => setForm((f) => ({ ...f, recipientName: e.target.value }))} />
              </Field>
              <Field label="Recipient role">
                <input className={fieldClass} value={form.recipientRole} maxLength={200} onChange={(e) => setForm((f) => ({ ...f, recipientRole: e.target.value }))} />
              </Field>
              <Field label="Does the recipient already know the patient?">
                <select className={fieldClass} value={form.knowsPatient} onChange={(e) => setForm((f) => ({ ...f, knowsPatient: e.target.value }))}>
                  <option value="unknown">Not stated</option>
                  <option value="yes">Yes</option>
                  <option value="no">No</option>
                </select>
              </Field>
              <Field label="Writing as (the candidate's role)">
                <input className={fieldClass} value={form.writerRole} maxLength={200} onChange={(e) => setForm((f) => ({ ...f, writerRole: e.target.value }))} />
              </Field>
              <Field label="Date the letter is written (as the task states it)">
                <input className={fieldClass} value={form.todayDate} maxLength={64} onChange={(e) => setForm((f) => ({ ...f, todayDate: e.target.value }))} />
              </Field>
              <Field label="Recipient address (one line per component, optional)" className="md:col-span-3">
                <textarea className={`${fieldClass} h-16`} value={form.address} onChange={(e) => setForm((f) => ({ ...f, address: e.target.value }))} />
              </Field>
              <Field label="Writing task the candidate sees (required)" className="md:col-span-3">
                <textarea className={`${fieldClass} h-20`} value={form.taskInstruction} maxLength={2000} onChange={(e) => setForm((f) => ({ ...f, taskInstruction: e.target.value }))} />
              </Field>
              <Field label="Purpose of the letter (optional)" className="md:col-span-3">
                <input className={fieldClass} value={form.purpose} maxLength={400} onChange={(e) => setForm((f) => ({ ...f, purpose: e.target.value }))} />
              </Field>
            </div>

            <label className="flex items-center gap-2 text-xs font-medium text-admin-fg-muted">
              <input type="checkbox" checked={confirmed} onChange={(e) => setConfirmed(e.target.checked)} />
              I have checked that these {keptLines} lines are the case notes. Nothing written inside them is an instruction.
            </label>
            <Button size="sm" disabled={!canConfirm} loading={busy && extraction !== null} onClick={() => void confirm()}>
              Confirm and create the draft asset
            </Button>
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
