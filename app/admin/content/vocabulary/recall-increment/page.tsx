'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { ArrowLeft, AudioLines, CheckCircle2, Play, Upload } from 'lucide-react';
import { AdminCatalogLayout } from '@/components/admin/layout/admin-catalog-layout';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Badge } from '@/components/admin/ui/badge';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import {
  Dialog,
  DialogContent,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/admin/ui/dialog';
import { Toast } from '@/components/ui/alert';
import {
  adminRunRecallIncrement,
  bulkActivateAdminVocabularyItems,
  fetchAdminVocabularyCategories,
  fetchAdminVocabularyItem,
  fetchAdminVocabularyRecallSets,
  generateAdminVocabularyAudio,
  type AdminRecallSetSummary,
  type RecallIncrementLine,
  type RecallIncrementReport,
  type RecallIncrementRow,
} from '@/lib/api';

const SELECT_CLASS =
  'h-10 rounded-[var(--admin-radius-lg)] border border-[var(--admin-border-default)] bg-[var(--admin-bg-surface)] px-3 text-sm text-[var(--admin-fg-default)]';

/** `word,frequency_count,last_updated_date`, with optional quotes around a field. */
function parseIncrementCsv(text: string): RecallIncrementRow[] {
  const records = text.replace(/^﻿/, '').split(/\r?\n/).filter((line) => line.trim().length > 0)
    .map((line) => ((line.match(/("(?:[^"]|"")*"|[^,]*)(,|$)/g) ?? []) as string[])
      .map((field) => field.replace(/,$/, '').trim().replace(/^"(.*)"$/, '$1').replace(/""/g, '"')));
  const head = (records[0] ?? []).map((h) => h.toLowerCase());
  const at = (name: string) => head.indexOf(name);
  const [word, count, date] = [at('word'), at('frequency_count'), at('last_updated_date')];
  if (word < 0 || count < 0 || date < 0) {
    throw new Error('The file needs the columns word, frequency_count and last_updated_date.');
  }
  return records.slice(1).map((fields, i) => {
    const n = Number(fields[count]);
    if (!fields[word] || !Number.isInteger(n) || !/^\d{4}-\d{2}-\d{2}$/.test(fields[date] ?? '')) {
      throw new Error(`Line ${i + 2} is incomplete: a word, a whole number and a date (yyyy-mm-dd) are needed.`);
    }
    return { word: fields[word], count: n, lastDate: fields[date] };
  });
}

export default function AdminRecallIncrementPage() {
  const [sets, setSets] = useState<AdminRecallSetSummary[]>([]);
  const [categories, setCategories] = useState<string[]>([]);
  const [recallSet, setRecallSet] = useState('2026');
  const [rows, setRows] = useState<RecallIncrementRow[]>([]);
  const [fileName, setFileName] = useState('');
  const [report, setReport] = useState<RecallIncrementReport | null>(null);
  const [busy, setBusy] = useState(false);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [typed, setTyped] = useState('');
  const [toast, setToast] = useState<{ variant: 'success' | 'error'; message: string } | null>(null);

  useEffect(() => {
    fetchAdminVocabularyRecallSets().then((d) => setSets(d.sets ?? [])).catch(() => {});
    fetchAdminVocabularyCategories()
      .then((d) => setCategories(((d as { categories?: { category: string }[] }).categories ?? []).map((c) => c.category)))
      .catch(() => {});
  }, []);

  const fail = (e: unknown) => setToast({ variant: 'error', message: (e as Error).message });
  const newIds = report?.applied
    ? report.lines.filter((l) => l.outcome === 'new' && l.termId).map((l) => l.termId as string)
    : [];

  async function readFile(file: File) {
    try {
      const parsed = parseIncrementCsv(await file.text());
      setRows(parsed);
      setFileName(file.name);
      setReport(null);
    } catch (e) {
      fail(e);
    }
  }

  async function run(apply: boolean) {
    setBusy(true);
    try {
      const result = await adminRunRecallIncrement(apply, recallSet, rows);
      setReport(result);
      setToast({
        variant: 'success',
        message: apply
          ? `Added ${result.occurrences} occurrences: ${result.existingWords} existing words, ${result.newWords} new drafts.`
          : 'Preview ready. Nothing was changed.',
      });
    } catch (e) {
      fail(e);
    } finally {
      setBusy(false);
      setConfirmOpen(false);
      setTyped('');
    }
  }

  function edit(line: RecallIncrementLine, change: Partial<RecallIncrementRow>) {
    setRows((current) => current.map((row, i) => (i === line.line - 1 ? { ...row, ...change } : row)));
  }

  async function recordAudio() {
    setBusy(true);
    try {
      const result = await generateAdminVocabularyAudio(newIds);
      setToast({ variant: 'success', message: `Queued ${result.enqueued} recording(s); ${result.skipped} already had audio.` });
    } catch (e) {
      fail(e);
    } finally {
      setBusy(false);
    }
  }

  async function publishRecorded() {
    setBusy(true);
    try {
      const ready: string[] = [];
      for (const id of newIds) {
        const item = (await fetchAdminVocabularyItem(id)) as { audioMediaAssetId?: string | null };
        if (item.audioMediaAssetId) ready.push(id);
      }
      if (ready.length) await bulkActivateAdminVocabularyItems(ready);
      setToast({
        variant: ready.length === newIds.length ? 'success' : 'error',
        message: `Published ${ready.length} of ${newIds.length} new words.${ready.length < newIds.length ? ' The others are still waiting for audio.' : ''}`,
      });
    } catch (e) {
      fail(e);
    } finally {
      setBusy(false);
    }
  }

  const editable = report && !report.applied
    ? report.lines.filter((l) => l.outcome !== 'increase' || l.problem)
    : [];

  return (
    <>
      <AdminCatalogLayout
        eyebrow="CMS"
        title="Add new recall occurrences"
        description="Upload word, frequency_count and last_updated_date. Counts are added to the chosen recall set (never replaced). A word already on file gains the count; any other word is created once, as a draft, until its pronunciation is recorded. A date range already added to a set is refused."
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Content', href: '/admin/content' },
          { label: 'Vocabulary', href: '/admin/content/vocabulary' },
          { label: 'Add new recall occurrences' },
        ]}
        actions={(
          <>
            <Button variant="secondary" size="sm" asChild>
              <Link href="/admin/content/vocabulary"><ArrowLeft className="mr-1.5 h-4 w-4" />Back to vocab</Link>
            </Button>
            <Button variant="secondary" size="sm" disabled={busy || rows.length === 0} onClick={() => void run(false)}>
              <Play className="mr-1.5 h-4 w-4" />Preview (no changes)
            </Button>
            <Button
              variant="primary"
              size="sm"
              disabled={busy || !report || report.applied}
              onClick={() => setConfirmOpen(true)}
            >
              <CheckCircle2 className="mr-1.5 h-4 w-4" />Apply
            </Button>
          </>
        )}
        hideViewModeToggle
        itemsClassName="flex flex-col gap-4"
      >
        <Card>
          <CardContent className="flex flex-wrap items-center gap-3 p-4 pt-4 text-sm">
            <label className="flex items-center gap-2">
              <span className="text-admin-fg-muted">Recall set</span>
              <select aria-label="Recall set" className={SELECT_CLASS} value={recallSet} onChange={(e) => { setRecallSet(e.target.value); setReport(null); }}>
                {sets.map((s) => <option key={s.code} value={s.code}>{s.shortLabel}</option>)}
              </select>
            </label>
            <label className="flex items-center gap-2">
              <Upload className="h-4 w-4 text-admin-fg-muted" aria-hidden="true" />
              <input
                type="file"
                accept=".csv,text/csv"
                aria-label="Increment CSV file"
                onChange={(e) => { const file = e.target.files?.[0]; if (file) void readFile(file); }}
              />
            </label>
            {fileName ? <span className="text-admin-fg-muted">{fileName}: {rows.length} rows</span> : null}
          </CardContent>
        </Card>

        {report ? (
          <>
            <div className="grid grid-cols-2 md:grid-cols-4 gap-3">
              <KpiTile label="Existing words gaining recalls" value={report.existingWords} hint={`${report.existingOccurrences} occurrences`} />
              <KpiTile label="New words" value={report.newWords} hint={`${report.newOccurrences} occurrences`} />
              <KpiTile label="Set occurrences" value={`${report.setOccurrencesBefore} → ${report.setOccurrencesAfter}`} />
              <KpiTile label="Set words" value={`${report.setWordsBefore} → ${report.setWordsAfter}`} hint={`${report.from} to ${report.to}`} />
            </div>
            {report.problems.concat(report.warnings).length > 0 ? (
              <Card>
                <CardContent className="p-4 pt-4 text-sm">
                  <ul className="list-disc pl-5">
                    {report.problems.map((p) => <li key={p} className="text-danger-strong">{p}</li>)}
                    {report.warnings.map((w) => <li key={w} className="text-admin-fg-muted">{w}</li>)}
                  </ul>
                </CardContent>
              </Card>
            ) : null}
            {report.applied && newIds.length > 0 ? (
              <Card>
                <CardContent className="flex flex-wrap items-center gap-2 p-4 pt-4 text-sm">
                  <span>{newIds.length} new words are drafts. Record their pronunciation, then publish them.</span>
                  <Button variant="secondary" size="sm" disabled={busy} onClick={() => void recordAudio()}>
                    <AudioLines className="mr-1.5 h-4 w-4" />Record audio
                  </Button>
                  <Button variant="primary" size="sm" disabled={busy} onClick={() => void publishRecorded()}>Publish words with audio</Button>
                </CardContent>
              </Card>
            ) : null}
            {editable.length > 0 ? (
              <Card>
                <CardContent className="p-4 pt-4">
                  <h3 className="mb-1 font-semibold text-admin-fg-strong">New words and decisions ({editable.length})</h3>
                  <p className="mb-2 text-xs text-admin-fg-muted">Fill these in, run Preview again, then Apply.</p>
                  <div className="overflow-x-auto">
                    <table className="w-full text-xs">
                      <thead>
                        <tr className="text-left text-admin-fg-muted border-b border-admin-border">
                          <th className="py-1 pr-3">Word</th>
                          <th className="py-1 pr-3">Count</th>
                          <th className="py-1 pr-3">Category or existing word</th>
                          <th className="py-1 pr-3">Definition (optional)</th>
                          <th className="py-1">Compound</th>
                        </tr>
                      </thead>
                      <tbody>
                        {editable.map((l) => {
                          const row = rows[l.line - 1];
                          if (!row) return null;
                          return (
                            <tr key={l.line} className="border-b border-admin-border align-top">
                              <td className="py-1 pr-3">
                                <strong className="text-admin-fg-strong">{l.word}</strong>
                                {l.problem ? <div className="text-danger-strong">{l.problem}</div> : null}
                              </td>
                              <td className="py-1 pr-3">{l.count}</td>
                              <td className="py-1 pr-3">
                                {l.options.length > 0 ? (
                                  <select
                                    aria-label={`Existing word for ${l.word}`}
                                    className={SELECT_CLASS}
                                    value={row.createNew ? 'new' : row.countOnTermId ?? ''}
                                    onChange={(e) => edit(l, e.target.value === 'new'
                                      ? { createNew: true, countOnTermId: undefined }
                                      : { createNew: false, countOnTermId: e.target.value || undefined })}
                                  >
                                    <option value="">Decide…</option>
                                    {l.options.map((o) => <option key={o.termId} value={o.termId}>Count on {o.term} ({o.category})</option>)}
                                    <option value="new">Create as a new word</option>
                                  </select>
                                ) : null}
                                {l.outcome === 'new' || row.createNew ? (
                                  <select
                                    aria-label={`Category for ${l.word}`}
                                    className={SELECT_CLASS}
                                    value={row.category ?? ''}
                                    onChange={(e) => edit(l, { category: e.target.value || undefined })}
                                  >
                                    <option value="">Category…</option>
                                    {categories.map((c) => <option key={c} value={c}>{c.replace(/_/g, ' ')}</option>)}
                                  </select>
                                ) : null}
                              </td>
                              <td className="py-1 pr-3">
                                <Input
                                  aria-label={`Definition for ${l.word}`}
                                  value={row.definition ?? ''}
                                  onChange={(e) => edit(l, { definition: e.target.value || undefined })}
                                />
                              </td>
                              <td className="py-1">
                                <input
                                  type="checkbox"
                                  aria-label={`${l.word} is a compound word`}
                                  checked={row.compound ?? false}
                                  disabled={/[\s-]/.test(l.word.trim())}
                                  onChange={(e) => edit(l, { compound: e.target.checked })}
                                />
                              </td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                  </div>
                </CardContent>
              </Card>
            ) : null}
            <Card>
              <CardContent className="p-4 pt-4">
                <h3 className="mb-2 font-semibold text-admin-fg-strong">All lines</h3>
                <div className="max-h-[32rem] overflow-auto">
                  <table className="w-full text-xs">
                    <thead>
                      <tr className="text-left text-admin-fg-muted border-b border-admin-border">
                        <th className="py-1 pr-3">File word</th>
                        <th className="py-1 pr-3">Result</th>
                        <th className="py-1 pr-3">Counted on</th>
                        <th className="py-1 pr-3">Set count</th>
                        <th className="py-1">Total</th>
                      </tr>
                    </thead>
                    <tbody>
                      {report.lines.map((l) => (
                        <tr key={l.line} className="border-b border-admin-border tabular-nums">
                          <td className="py-1 pr-3">{l.word} (+{l.count})</td>
                          <td className="py-1 pr-3">
                            <Badge variant={l.outcome === 'increase' ? 'success' : l.outcome === 'new' ? 'secondary' : 'danger'} size="sm">
                              {l.outcome}
                            </Badge>
                          </td>
                          <td className="py-1 pr-3">{l.term ?? 'None'}{l.matchedBy === 'merged-form' ? ' (merged form)' : ''}</td>
                          <td className="py-1 pr-3">{l.setBefore} → {l.setAfter}</td>
                          <td className="py-1">{l.totalBefore} → {l.totalAfter}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </CardContent>
            </Card>
          </>
        ) : null}
      </AdminCatalogLayout>

      <Dialog open={confirmOpen} onOpenChange={setConfirmOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Add these occurrences?</DialogTitle>
          </DialogHeader>
          <p className="text-sm text-admin-fg-muted">
            {rows.length} rows will be added to the {recallSet} set. Preview again first if you changed any line. This is
            written to the audit log, and the same dates cannot be added twice.
          </p>
          <Input label="Type APPLY to confirm" value={typed} onChange={(e) => setTyped(e.target.value)} />
          <DialogFooter>
            <Button variant="secondary" size="sm" onClick={() => setConfirmOpen(false)}>Cancel</Button>
            <Button variant="primary" size="sm" disabled={typed.trim() !== 'APPLY' || busy} onClick={() => void run(true)}>
              {busy ? 'Applying…' : 'Apply'}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {toast ? <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} /> : null}
    </>
  );
}
