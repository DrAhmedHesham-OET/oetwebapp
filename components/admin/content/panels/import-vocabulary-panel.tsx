'use client';

import { useState, useRef, useEffect } from 'react';
import Link from 'next/link';
import { ArrowLeft, Upload, FileSpreadsheet, AlertTriangle, CheckCircle2, Download, FileText, Copy, FileCheck2, SearchCheck, Tag, RefreshCw, Volume2 } from 'lucide-react';
import { AdminSettingsLayout, SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { AdminRouteSummaryCard } from '@/components/domain/admin-route-surface';
import { Button } from '@/components/admin/ui/button';
import { Badge } from '@/components/admin/ui/badge';
import { InlineAlert, Toast } from '@/components/ui/alert';
import {
  previewAdminVocabularyImport,
  bulkImportAdminVocabulary,
  fetchAdminVocabularyImportBatch,
  exportAdminVocabularyImportBatchCsv,
  reconcileAdminVocabularyImportBatch,
  rollbackAdminVocabularyImportBatch,
  backfillAdminVocabularyAudio,
  cancelAdminVocabularyImportAudio,
  adminListRecallSetTags,
  type RecallSetTagDto,
} from '@/lib/api';

type PreviewRow = {
  lineNumber: number;
  valid: boolean;
  term: string | null;
  definition: string | null;
  category: string | null;
  professionId: string | null;
  americanSpelling: string | null;
  exampleSentence: string | null;
  error: string | null;
};

type PreviewResponse = {
  importBatchId: string;
  totalRows: number;
  validRows: number;
  invalidRows: number;
  duplicateRows: number;
  // Existing-in-bank words that WILL be added to the chosen recall set on
  // commit — the productive outcome of a recalls re-import.
  existingToTagRows: number;
  // Existing-in-bank words already carrying the chosen set — no change.
  alreadyInSetRows: number;
  rows: PreviewRow[];
  warnings: string[];
};

type ImportResponse = {
  importBatchId: string;
  imported: number;
  skipped: number;
  duplicates: number;
  failedRows: number;
  errors?: string[];
};

type BatchSummaryRow = {
  id: string;
  term: string | null;
  audioMediaAssetId: string | null;
  audioUrl: string | null;
};

type BatchSummary = {
  importBatchId: string;
  total: number;
  draft: number;
  active: number;
  archived: number;
  warnings: string[];
  audioGeneration?: {
    audioBatchId: string | null;
    status: string;
    providerName: string | null;
    total: number;
    generated: number;
    pending: number;
    failed: number;
    cancelled: boolean;
    queued: number;
    recallTotal: number;
    canCancel: boolean;
  };
  rows?: BatchSummaryRow[];
};

type ReconciliationFieldMismatch = {
  field: string;
  expected: string | null;
  actual: string | null;
};

type ReconciliationRow = {
  lineNumber: number | null;
  key: string;
  status: string;
  mismatches: ReconciliationFieldMismatch[];
  error: string | null;
};

type ReconciliationResponse = {
  importBatchId: string;
  manifestRows: number;
  storedRows: number;
  matchedRows: number;
  missingRows: number;
  extraRows: number;
  mismatchedRows: number;
  invalidManifestRows: number;
  clean: boolean;
  rows: ReconciliationRow[];
};

const SAMPLE_CSV = `Term,Definition,ExampleSentence,Category,Difficulty,ProfessionId,ExamTypeCode,IpaPronunciation,AmericanSpelling,ImageUrl,Collocations,RelatedTerms,SourceProvenance
hypertension,"Persistently elevated arterial blood pressure.","He has a long-standing history of hypertension.",medical,medium,medicine,oet,/ˌhaɪpəˈtɛnʃən/,"","","","","src=recalls-src-001;p=4;row=12;quote=hypertension"
dyspnoea,"Difficulty or laboured breathing; shortness of breath.","The patient presented with acute dyspnoea on exertion.",symptoms,medium,medicine,oet,/dɪspˈniːə/,dyspnea,"","dyspnoea on exertion","shortness of breath","src=recalls-src-001;p=4;row=13;quote=dyspnoea"
`;

function makeImportBatchId() {
  const date = new Date().toISOString().slice(0, 10).replaceAll('-', '');
  const suffix = Math.random().toString(36).slice(2, 8);
  return `recalls-${date}-${suffix}`;
}

export default function AdminVocabularyImportPage() {
  const [file, setFile] = useState<File | null>(null);
  const [manifestFile, setManifestFile] = useState<File | null>(null);
  const [importBatchId, setImportBatchId] = useState(makeImportBatchId);
  const [preview, setPreview] = useState<PreviewResponse | null>(null);
  const [dryRun, setDryRun] = useState<ImportResponse | null>(null);
  const [committedBatchId, setCommittedBatchId] = useState<string | null>(null);
  const [batchSummary, setBatchSummary] = useState<BatchSummary | null>(null);
  const [reconciliation, setReconciliation] = useState<ReconciliationResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [dryRunning, setDryRunning] = useState(false);
  const [importing, setImporting] = useState(false);
  const [batchActionLoading, setBatchActionLoading] = useState(false);
  const [reconciling, setReconciling] = useState(false);
  const [toast, setToast] = useState<{ variant: 'success' | 'warning' | 'error'; message: string } | null>(null);
  const [audioPolling, setAudioPolling] = useState(false);
  const audioPollingRef = useRef<ReturnType<typeof setInterval> | null>(null);
  const fileInput = useRef<HTMLInputElement | null>(null);
  const manifestInput = useRef<HTMLInputElement | null>(null);

  // Recall-set tag: required for the upload — every imported term is tagged
  // with this practice-collection label so admins can filter/maintain them.
  const [recallSetTags, setRecallSetTags] = useState<RecallSetTagDto[]>([]);
  const [recallSetCode, setRecallSetCode] = useState<string>('');
  useEffect(() => {
    let cancelled = false;
    void (async () => {
      try {
        const tags = await adminListRecallSetTags();
        if (cancelled) return;
        setRecallSetTags(tags);
        // Default to the highest-priority active tag (lowest sort order).
        if (tags.length > 0 && !recallSetCode) setRecallSetCode(tags[0].code);
      } catch {
        // Non-blocking: user can still type a code manually if list fetch fails.
      }
    })();
    return () => { cancelled = true; };
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  async function handlePreview() {
    if (!file) return;
    if (!recallSetCode) {
      setToast({ variant: 'error', message: 'Pick a practice-collection (recall set) label before previewing. It is mandatory for the bulk upload.' });
      return;
    }
    const batchId = importBatchId.trim() || makeImportBatchId();
    setImportBatchId(batchId);
    setLoading(true);
    setPreview(null);
    setDryRun(null);
    setBatchSummary(null);
    try {
      const res = await previewAdminVocabularyImport(file, batchId, recallSetCode);
      const typed = res as PreviewResponse;
      setPreview(typed);
      setImportBatchId(typed.importBatchId);
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'Preview failed.';
      setToast({ variant: 'error', message: msg });
    } finally {
      setLoading(false);
    }
  }

  async function handleReconcileBatch() {
    const batchId = committedBatchId ?? importBatchId.trim();
    if (!batchId || !manifestFile) return;
    setReconciling(true);
    setReconciliation(null);
    try {
      const res = await reconcileAdminVocabularyImportBatch(batchId, manifestFile);
      const typed = res as ReconciliationResponse;
      setReconciliation(typed);
      setCommittedBatchId(typed.importBatchId);
      setToast({
        variant: typed.clean ? 'success' : 'warning',
        message: typed.clean
          ? `Reconciliation clean for batch ${typed.importBatchId}.`
          : `Reconciliation needs review: ${typed.mismatchedRows} mismatched, ${typed.missingRows} missing, ${typed.extraRows} extra, ${typed.invalidManifestRows} invalid.`,
      });
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'Reconciliation failed.';
      setToast({ variant: 'error', message: msg });
    } finally {
      setReconciling(false);
    }
  }

  async function handleImport() {
    if (!file || !dryRun || dryRun.failedRows > 0 || dryRun.imported !== preview?.validRows) return;
    setImporting(true);
    try {
      const res = await bulkImportAdminVocabulary(file, false, importBatchId.trim(), recallSetCode);
      const r = res as ImportResponse;
      // Duplicates are the EXPECTED state of a recalls import (the same word
      // recurs across exams) — they are merged into the term frequency, not a
      // failure. Only a genuine problem (failed rows, or fewer terms imported
      // than the clean dry run promised) warrants halting before audio.
      if (r.failedRows > 0 || r.imported !== dryRun.imported) {
        setToast({
          variant: 'error',
          message: `Import needs review: imported ${r.imported}, skipped ${r.skipped}, failed ${r.failedRows}.`,
        });
        return;
      }
      const addedToSet = preview?.existingToTagRows ?? 0;
      setToast({
        variant: 'success',
        message: `Imported batch ${r.importBatchId}: ${r.imported} new word${r.imported === 1 ? '' : 's'}`
          + (r.duplicates > 0 ? ` · ${r.duplicates} duplicates merged into frequency` : '')
          + (addedToSet > 0 ? ` · ${addedToSet} existing word${addedToSet === 1 ? '' : 's'} added to the ${recallSetCode} set.` : '.'),
      });
      setCommittedBatchId(r.importBatchId);
      setFile(null);
      setPreview(null);
      setDryRun(null);
      if (fileInput.current) fileInput.current.value = '';
      await loadBatchSummary(r.importBatchId);
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'Import failed.';
      setToast({ variant: 'error', message: msg });
    } finally {
      setImporting(false);
    }
  }

  async function handleDryRun() {
    // Productive work = brand-new words OR existing words that will join the
    // chosen recall set. A recalls re-import is legitimately all-existing-words
    // (validRows === 0), so gating on validRows alone wrongly blocked it.
    const hasWork = !!preview && (preview.validRows > 0 || preview.existingToTagRows > 0);
    if (!file || !preview || !hasWork || preview.invalidRows > 0) return;
    setDryRunning(true);
    setDryRun(null);
    try {
      const res = await bulkImportAdminVocabulary(file, true, importBatchId.trim(), recallSetCode);
      const typed = res as ImportResponse;
      setDryRun(typed);
      setImportBatchId(typed.importBatchId);
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'Dry run failed.';
      setToast({ variant: 'error', message: msg });
    } finally {
      setDryRunning(false);
    }
  }

  async function loadBatchSummary(batchId = committedBatchId ?? importBatchId.trim()) {
    if (!batchId) return;
    setBatchActionLoading(true);
    try {
      const res = await fetchAdminVocabularyImportBatch(batchId);
      setBatchSummary(res as BatchSummary);
      setCommittedBatchId(batchId);
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'Batch summary failed.';
      setToast({ variant: 'error', message: msg });
    } finally {
      setBatchActionLoading(false);
    }
  }

  // ── Auto-polling for audio progress ──────────────────────────────
  function startAudioPolling() {
    if (audioPollingRef.current) return;
    setAudioPolling(true);
    audioPollingRef.current = setInterval(() => {
      const batchId = committedBatchId ?? importBatchId.trim();
      if (batchId) void loadBatchSummary(batchId);
    }, 3000);
  }

  function stopAudioPolling() {
    if (audioPollingRef.current) {
      clearInterval(audioPollingRef.current);
      audioPollingRef.current = null;
    }
    setAudioPolling(false);
  }

  // Auto-stop polling when all audio is ready
  useEffect(() => {
    if (!batchSummary || !audioPolling) return;
    const rows = batchSummary.rows ?? [];
    const total = rows.length;
    const done = rows.filter(r => !!r.audioMediaAssetId).length;
    if (total > 0 && done >= total) {
      stopAudioPolling();
      setToast({ variant: 'success', message: `All ${total} audio files generated successfully!` });
    }
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [batchSummary]);

  // Cleanup on unmount
  useEffect(() => {
    return () => { if (audioPollingRef.current) clearInterval(audioPollingRef.current); };
  }, []);

  async function handleExportBatch() {
    const batchId = committedBatchId ?? importBatchId.trim();
    if (!batchId) return;
    setBatchActionLoading(true);
    try {
      const blob = await exportAdminVocabularyImportBatchCsv(batchId);
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `vocabulary-import-${batchId}-export.csv`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'Export failed.';
      setToast({ variant: 'error', message: msg });
    } finally {
      setBatchActionLoading(false);
    }
  }

  async function handleAudioBackfill() {
    const batchId = committedBatchId ?? importBatchId.trim();
    if (!batchId) return;
    setBatchActionLoading(true);
    try {
      const res = await backfillAdminVocabularyAudio(batchId) as { enqueued?: number; skipped?: string };
      if (res?.skipped) {
        setToast({ variant: 'warning', message: `Audio backfill not available: ${res.skipped}.` });
      } else {
        setToast({ variant: 'success', message: `Queued ${res?.enqueued ?? 0} term${res?.enqueued === 1 ? '' : 's'} for ElevenLabs TTS generation.` });
        startAudioPolling();
      }
      await loadBatchSummary(batchId);
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'Audio backfill failed.';
      setToast({ variant: 'error', message: msg });
    } finally {
      setBatchActionLoading(false);
    }
  }

  async function handleCancelAudioGeneration() {
    const batchId = committedBatchId ?? importBatchId.trim();
    if (!batchId) return;
    const confirmed = window.confirm(`Cancel pending ElevenLabs audio generation for import batch ${batchId}? Already-generated audio will be kept.`);
    if (!confirmed) return;
    setBatchActionLoading(true);
    try {
      const res = await cancelAdminVocabularyImportAudio(batchId) as { cancelled?: boolean };
      if (res.cancelled) {
        stopAudioPolling();
        setToast({ variant: 'success', message: 'Pending ElevenLabs audio generation was cancelled. Generated audio was kept.' });
      } else {
        setToast({ variant: 'warning', message: 'No running audio generation batch was found to cancel.' });
      }
      await loadBatchSummary(batchId);
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'Audio generation cancellation failed.';
      setToast({ variant: 'error', message: msg });
    } finally {
      setBatchActionLoading(false);
    }
  }

  async function handleRollbackBatch() {
    const batchId = committedBatchId ?? importBatchId.trim();
    if (!batchId) return;
    const confirmed = window.confirm(`Archive all draft rows from import batch ${batchId}? Active rows will not be changed.`);
    if (!confirmed) return;
    setBatchActionLoading(true);
    try {
      const res = await rollbackAdminVocabularyImportBatch(batchId, false) as { archived: number; blocked: number };
      setToast({ variant: res.blocked > 0 ? 'error' : 'success', message: `Rollback archived ${res.archived}; blocked ${res.blocked}.` });
      await loadBatchSummary(batchId);
    } catch (e) {
      const msg = e instanceof Error ? e.message : 'Rollback failed.';
      setToast({ variant: 'error', message: msg });
    } finally {
      setBatchActionLoading(false);
    }
  }

  function downloadSample() {
    const blob = new Blob([SAMPLE_CSV], { type: 'text/csv' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = 'vocabulary-sample.csv';
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
  }

  const reconciliationIssueRows = reconciliation?.rows.filter((row) => row.status !== 'matched') ?? [];
  const reconciliationRowsToDisplay = reconciliation
    ? reconciliationIssueRows.length > 0
      ? reconciliationIssueRows
      : reconciliation.rows.slice(0, 50)
    : [];
  const omittedReconciliationRows = reconciliation ? reconciliation.rows.length - reconciliationRowsToDisplay.length : 0;

  return (
    <>
      {toast && <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />}
      <AdminSettingsLayout
        eyebrow="CMS"
        title="Import vocabulary (CSV)"
        description="Upload any CSV. Only the Term column is required. Re-importing an exported CSV works seamlessly (Id column enables upsert). Header-less CSVs (one term per line) are accepted. Column matching is case-insensitive and accepts aliases."
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Content', href: '/admin/content' },
          { label: 'Vocabulary', href: '/admin/content/vocabulary' },
          { label: 'Import CSV' },
        ]}
        actions={
          <>
            <Button variant="secondary" size="sm" asChild>
              <Link href="/admin/content/vocabulary"><ArrowLeft className="mr-1.5 h-4 w-4" />Back</Link>
            </Button>
            <Button variant="secondary" size="sm" onClick={downloadSample}>
              <Download className="mr-1.5 h-4 w-4" /> Sample CSV
            </Button>
          </>
        }
      >
        <SettingsSection title="Upload &amp; preview">
          <div className="space-y-4">
            {/* Mandatory recall-set picker — every imported term inherits this label. */}
            <div className="rounded-xl border border-primary/30 bg-primary/5 p-4">
              <label htmlFor="import-vocabulary-recall-set" className="flex items-center gap-2 text-sm font-semibold text-primary mb-2">
                <Tag className="h-4 w-4" aria-hidden="true" /> Practice-collection label (required)
              </label>
              <p className="text-xs text-muted mb-3">
                Pick the practice-collection (recall set) every term in this CSV belongs to.
                The upload is rejected if this is empty. Add or edit labels in{' '}
                <Link href="/admin/content/vocabulary/recall-set-tags" className="text-primary underline">Recall set tags</Link>.
              </p>
              <select
                id="import-vocabulary-recall-set"
                value={recallSetCode}
                onChange={(e) => setRecallSetCode(e.target.value)}
                disabled={!!preview || dryRunning || importing}
                required
                aria-required="true"
                className="w-full max-w-md rounded-lg border border-border bg-background-light px-3 py-2 text-sm text-navy focus:border-primary focus:outline-none focus:ring-2 focus:ring-primary/20 disabled:opacity-70"
              >
                <option value="" disabled>Select a practice-collection label…</option>
                {recallSetTags.map((t) => (
                  <option key={t.code} value={t.code}>{t.displayName} ({t.code})</option>
                ))}
              </select>
              {!recallSetCode ? (
                <p className="mt-2 text-xs text-danger-strong">
                  Selection required. Upload + preview + dry-run + commit are all blocked until you pick a label.
                </p>
              ) : null}
            </div>

            <div className="flex flex-wrap items-center gap-3">
              <label className="flex min-w-64 flex-col gap-1 text-xs font-medium text-admin-fg-muted">
                Import batch ID
                <input
                  value={importBatchId}
                  onChange={(e) => { setImportBatchId(e.target.value); setCommittedBatchId(null); setPreview(null); setDryRun(null); setBatchSummary(null); setReconciliation(null); }}
                  disabled={!!preview || dryRunning || importing}
                  maxLength={64}
                  className="rounded-lg border border-border bg-background-light px-3 py-2 font-mono text-xs text-navy focus:border-primary focus:outline-none focus:ring-2 focus:ring-primary/20 disabled:opacity-70"
                />
              </label>
              <label className="flex min-w-64 flex-col gap-1 text-xs font-medium text-admin-fg-muted">
                Source CSV
                <input
                  ref={fileInput}
                  type="file"
                  accept=".csv,text/csv"
                  onChange={(e) => { setFile(e.target.files?.[0] ?? null); setPreview(null); setDryRun(null); setBatchSummary(null); setReconciliation(null); }}
                  className="text-sm text-navy file:mr-3 file:rounded-lg file:border file:border-border file:bg-surface file:px-3 file:py-2 file:text-xs file:font-semibold file:text-navy hover:file:bg-background-light"
                />
              </label>
              <Button variant="secondary" size="sm" disabled={!file || loading} onClick={handlePreview}>
                <FileSpreadsheet className="mr-1.5 h-4 w-4" /> {loading ? 'Checking…' : 'Preview'}
              </Button>
              {preview && (preview.validRows > 0 || preview.existingToTagRows > 0) && preview.invalidRows === 0 && (
                <Button variant="secondary" size="sm" disabled={dryRunning} onClick={handleDryRun}>
                  {dryRunning ? 'Running…' : 'Dry run'}
                </Button>
              )}
              {preview && dryRun && dryRun.imported === preview.validRows && dryRun.failedRows === 0 && (
                <Button variant="primary" size="sm" disabled={importing} onClick={handleImport}>
                  {importing
                    ? 'Importing…'
                    : preview.existingToTagRows > 0
                      ? `Commit · ${preview.validRows} new, ${preview.existingToTagRows} added to ${recallSetCode}`
                      : `Import ${preview.validRows} row${preview.validRows === 1 ? '' : 's'}`}
                </Button>
              )}
            </div>

            <div className="flex flex-wrap items-center gap-2">
              <Button variant="outline" size="sm" disabled={batchActionLoading || !importBatchId.trim()} onClick={() => void loadBatchSummary()}>
                {batchActionLoading ? 'Checking…' : 'Batch summary'}
              </Button>
              <Button variant="secondary" size="sm" disabled={batchActionLoading || !(committedBatchId ?? importBatchId.trim())} onClick={handleExportBatch}>
                <Download className="mr-1.5 h-4 w-4" /> Export reconciliation CSV
              </Button>
              <Button variant="destructive" size="sm" disabled={batchActionLoading || !(committedBatchId ?? importBatchId.trim())} onClick={handleRollbackBatch}>
                Roll back draft batch
              </Button>
            </div>

            {batchSummary && (() => {
              const summaryRows = batchSummary.rows ?? [];
              const audioReadyCount = summaryRows.filter(r => !!r.audioMediaAssetId).length;
              const knownRowCount = summaryRows.length;
              const audioReady = knownRowCount > 0 && audioReadyCount >= knownRowCount;
              const showAudioBlock = knownRowCount > 0;
              const audioGeneration = batchSummary.audioGeneration;
              const percentage = knownRowCount > 0 ? Math.round((audioReadyCount / knownRowCount) * 100) : 0;
              const failed = audioGeneration?.failed ?? 0;
              const queued = audioGeneration?.queued ?? audioGeneration?.pending ?? 0;
              const remaining = Math.max(0, (audioGeneration?.total ?? knownRowCount) - audioReadyCount - failed);
              const canCancelAudio = !!audioGeneration?.canCancel && remaining > 0;
              const audioStatus = audioGeneration?.cancelled
                ? 'Cancelled'
                : audioReady
                  ? 'Complete'
                  : audioPolling
                    ? 'Live tracking'
                    : audioGeneration?.status === 'running'
                      ? 'Running'
                      : 'Paused';
              // Estimate: ~1.5s per term (ElevenLabs TTS + network)
              const etaSeconds = remaining * 1.5;
              const etaMin = Math.floor(etaSeconds / 60);
              const etaSec = Math.round(etaSeconds % 60);
              return (
                <div className="space-y-3">
                  <InlineAlert variant={batchSummary.active > 0 ? 'warning' : 'success'}>
                    Batch {batchSummary.importBatchId}: {batchSummary.total} total · {batchSummary.draft} draft · {batchSummary.active} active · {batchSummary.archived} archived.
                    {batchSummary.warnings.length > 0 && ` ${batchSummary.warnings.join(' ')}`}
                  </InlineAlert>
                  {showAudioBlock && (
                    <div className="rounded-xl border border-border bg-background-light/60 p-4 space-y-3">
                      {/* Header row */}
                      <div className="flex items-center justify-between">
                        <div className="flex items-center gap-2">
                          <Volume2 className="h-5 w-5 text-primary" />
                          <span className="font-semibold text-sm text-navy">ElevenLabs Audio Generation</span>
                        </div>
                        <div className="flex items-center gap-2">
                          {audioReady
                            ? <Badge variant="success"><CheckCircle2 className="mr-1 h-3 w-3" />Complete</Badge>
                            : audioGeneration?.cancelled
                              ? <Badge variant="danger">Cancelled</Badge>
                              : audioPolling
                              ? <Badge variant="warning"><RefreshCw className="mr-1 h-3 w-3 animate-spin" />Live tracking</Badge>
                              : <Badge variant="warning">{audioStatus}</Badge>
                          }
                        </div>
                      </div>

                      {/* Progress bar */}
                      <div className="space-y-1.5">
                        <div className="flex items-center justify-between text-xs text-admin-fg-muted">
                          <span>{audioReadyCount} of {knownRowCount} generated · {queued} queued/pending</span>
                          <span className="font-bold text-sm text-navy">{percentage}%</span>
                        </div>
                        <div className="h-4 w-full rounded-full bg-navy/10 overflow-hidden">
                          <div
                            className="h-full rounded-full bg-primary transition-[width,background-color] duration-500 ease-out"
                            style={{ width: `${percentage}%` }}
                          />
                        </div>
                      </div>

                      {/* Stats row */}
                      <div className="grid grid-cols-2 gap-3 text-center md:grid-cols-5">
                        <div className="rounded-lg bg-surface p-2">
                          <div className="text-lg font-bold text-navy">{knownRowCount}</div>
                          <div className="text-3xs text-admin-fg-muted uppercase tracking-wide">Total</div>
                        </div>
                        <div className="rounded-lg bg-surface p-2">
                          <div className="text-lg font-bold tabular-nums text-success-strong">{audioReadyCount}</div>
                          <div className="text-3xs text-admin-fg-muted uppercase tracking-wide">Done</div>
                        </div>
                        <div className="rounded-lg bg-surface p-2">
                          <div className="text-lg font-bold tabular-nums text-[var(--admin-warning-hover)]">{remaining}</div>
                          <div className="text-3xs text-admin-fg-muted uppercase tracking-wide">Remaining</div>
                        </div>
                        <div className="rounded-lg bg-surface p-2">
                          <div className="text-lg font-bold tabular-nums text-admin-info">{queued}</div>
                          <div className="text-3xs text-admin-fg-muted uppercase tracking-wide">Queued</div>
                        </div>
                        <div className="rounded-lg bg-surface p-2">
                          <div className="text-lg font-bold text-navy">{remaining > 0 ? `${etaMin}m ${etaSec}s` : '-'}</div>
                          <div className="text-3xs text-admin-fg-muted uppercase tracking-wide">ETA</div>
                        </div>
                      </div>

                      {/* Action buttons */}
                      <div className="flex flex-wrap items-center gap-2 pt-1">
                        {!audioReady && !audioPolling && (
                          <Button variant="outline" size="sm" onClick={startAudioPolling}>
                            <RefreshCw className="mr-1.5 h-3 w-3" /> Start live tracking
                          </Button>
                        )}
                        {audioPolling && (
                          <Button variant="outline" size="sm" onClick={stopAudioPolling}>
                            Stop tracking
                          </Button>
                        )}
                        <Button variant="outline" size="sm" disabled={batchActionLoading} onClick={() => void loadBatchSummary()}>
                          <RefreshCw className="mr-1.5 h-3 w-3" /> Refresh now
                        </Button>
                        <Button variant="destructive" size="sm" disabled={batchActionLoading || !canCancelAudio} onClick={handleCancelAudioGeneration}>
                          Cancel generation
                        </Button>
                        {!audioReady && (
                          <Button variant="secondary" size="sm" disabled={batchActionLoading} onClick={handleAudioBackfill}>
                            Backfill missing audio
                          </Button>
                        )}
                      </div>
                    </div>
                  )}
                </div>
              );
            })()}

            <div className="rounded-2xl border border-border bg-background-light/70 p-4">
              <div className="flex flex-col gap-4 lg:flex-row lg:items-end lg:justify-between">
                <label className="flex min-w-64 flex-1 flex-col gap-1 text-xs font-medium text-admin-fg-muted">
                  Approved manifest CSV
                  <input
                    ref={manifestInput}
                    type="file"
                    accept=".csv,text/csv"
                    onChange={(e) => { setManifestFile(e.target.files?.[0] ?? null); setReconciliation(null); }}
                    className="text-sm text-navy file:mr-3 file:rounded-lg file:border file:border-border file:bg-surface file:px-3 file:py-2 file:text-xs file:font-semibold file:text-navy hover:file:bg-background-light"
                  />
                </label>
                <div className="flex flex-wrap items-center gap-2">
                  <Button variant="outline" size="sm" disabled={reconciling || !manifestFile || !(committedBatchId ?? importBatchId.trim())} onClick={handleReconcileBatch}>
                    <SearchCheck className="mr-1.5 h-4 w-4" /> {reconciling ? 'Reconciling…' : 'Reconcile manifest'}
                  </Button>
                  {reconciliation && (
                    <Badge variant={reconciliation.clean ? 'success' : 'warning'}>
                      <FileCheck2 className="mr-1 h-3 w-3" /> {reconciliation.clean ? 'Clean' : 'Needs review'}
                    </Badge>
                  )}
                </div>
              </div>
            </div>

            {reconciliation && (
              <div className="space-y-3">
                <InlineAlert variant={reconciliation.clean ? 'success' : 'warning'}>
                  Reconciliation {reconciliation.clean ? 'clean' : 'needs review'} for batch {reconciliation.importBatchId}: {reconciliation.matchedRows} matched · {reconciliation.mismatchedRows} mismatched · {reconciliation.missingRows} missing · {reconciliation.extraRows} extra · {reconciliation.invalidManifestRows} invalid.
                </InlineAlert>
                <div className="grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-4">
                  <AdminRouteSummaryCard label="Manifest rows" value={reconciliation.manifestRows} icon={<FileText className="h-5 w-5" />} />
                  <AdminRouteSummaryCard label="Stored rows" value={reconciliation.storedRows} icon={<FileSpreadsheet className="h-5 w-5" />} />
                  <AdminRouteSummaryCard label="Matched" value={reconciliation.matchedRows} icon={<CheckCircle2 className="h-5 w-5" />} tone="success" />
                  <AdminRouteSummaryCard label="Needs review" value={reconciliation.mismatchedRows + reconciliation.missingRows + reconciliation.extraRows + reconciliation.invalidManifestRows} icon={<AlertTriangle className="h-5 w-5" />} tone={reconciliation.clean ? 'default' : 'warning'} />
                </div>
                {reconciliationRowsToDisplay.length > 0 && (
                  <div className="overflow-x-auto rounded-admin-lg border border-admin-border bg-admin-bg-surface">
                    <table className="w-full text-sm">
                      <thead className="bg-background-light text-left text-xs text-muted">
                        <tr>
                          <th scope="col" className="px-3 py-2">Manifest line</th>
                          <th scope="col" className="px-3 py-2">Status</th>
                          <th scope="col" className="px-3 py-2">Key</th>
                          <th scope="col" className="px-3 py-2">Mismatch</th>
                          <th scope="col" className="px-3 py-2">Error</th>
                        </tr>
                      </thead>
                      <tbody className="divide-y divide-admin-border">
                        {reconciliationRowsToDisplay.map((row, index) => {
                          const statusTone = row.status === 'matched' ? 'success' : row.status.includes('invalid') || row.status.includes('duplicate') ? 'danger' : 'warning';
                          return (
                            <tr key={`${row.key}-${row.lineNumber ?? index}`} className={row.status === 'matched' ? '' : 'bg-warning/10'}>
                              <td className="px-3 py-1.5 text-xs text-muted">{row.lineNumber ?? '-'}</td>
                              <td className="px-3 py-1.5"><Badge variant={statusTone}>{row.status}</Badge></td>
                              <td className="px-3 py-1.5 font-mono text-xs text-navy">{row.key}</td>
                              <td className="px-3 py-1.5 text-xs text-muted">
                                {row.mismatches.length > 0
                                  ? row.mismatches.map((m) => `${m.field}: expected ${m.expected ?? 'blank'} / stored ${m.actual ?? 'blank'}`).join('; ')
                                  : '-'}
                              </td>
                              <td className="px-3 py-1.5 text-xs text-danger-strong">{row.error ?? ''}</td>
                            </tr>
                          );
                        })}
                      </tbody>
                    </table>
                    {omittedReconciliationRows > 0 && (
                      <div className="p-3 text-center text-xs text-muted">
                        {reconciliationIssueRows.length > 0
                          ? `Showing all ${reconciliationIssueRows.length} issue row${reconciliationIssueRows.length === 1 ? '' : 's'}; ${omittedReconciliationRows} matched row${omittedReconciliationRows === 1 ? '' : 's'} hidden.`
                          : `Showing first ${reconciliationRowsToDisplay.length} of ${reconciliation.rows.length} matched reconciliation rows.`}
                      </div>
                    )}
                  </div>
                )}
              </div>
            )}

            {preview && (
              <div className="space-y-3">
                <div className="grid grid-cols-1 gap-3 md:grid-cols-2 xl:grid-cols-4">
                  <AdminRouteSummaryCard label="Total rows" value={preview.totalRows} icon={<FileText className="h-5 w-5" />} />
                  <AdminRouteSummaryCard label="New words" value={preview.validRows} icon={<CheckCircle2 className="h-5 w-5" />} tone={preview.validRows > 0 ? 'success' : 'default'} />
                  <AdminRouteSummaryCard label={`Added to ${recallSetCode || 'set'}`} value={preview.existingToTagRows} icon={<Tag className="h-5 w-5" />} tone={preview.existingToTagRows > 0 ? 'success' : 'default'} />
                  <AdminRouteSummaryCard label="Invalid" value={preview.invalidRows} icon={<AlertTriangle className="h-5 w-5" />} tone={preview.invalidRows > 0 ? 'danger' : 'default'} />
                </div>
                {preview.alreadyInSetRows > 0 && (
                  <p className="text-xs text-muted">
                    {preview.alreadyInSetRows} word(s) are already in the “{recallSetCode}” set and will be left unchanged.
                  </p>
                )}

                {preview.warnings.length > 0 && (
                  <InlineAlert variant={preview.invalidRows > 0 ? 'warning' : 'success'}>
                    <ul className="list-inside list-disc space-y-1 text-sm">
                      {preview.warnings.map((w, i) => (<li key={i}>{w}</li>))}
                    </ul>
                  </InlineAlert>
                )}

                {dryRun && (
                  <InlineAlert variant={dryRun.skipped > 0 || dryRun.failedRows > 0 ? 'warning' : 'success'}>
                    Dry run: {dryRun.imported} importable · {dryRun.skipped} skipped · {dryRun.duplicates} duplicate · {dryRun.failedRows} failed.
                    {(dryRun.skipped > 0 || dryRun.failedRows > 0) && ' Resolve every skipped or failed row before committing.'}
                  </InlineAlert>
                )}

                <div className="overflow-x-auto rounded-admin-lg border border-admin-border">
                  <table className="w-full text-sm">
                    <thead className="bg-background-light text-left text-xs text-muted">
                      <tr>
                        <th scope="col" className="px-3 py-2">#</th>
                        <th scope="col" className="px-3 py-2">Status</th>
                        <th scope="col" className="px-3 py-2">Term</th>
                        <th scope="col" className="px-3 py-2">Definition</th>
                        <th scope="col" className="px-3 py-2">American</th>
                        <th scope="col" className="px-3 py-2">Category</th>
                        <th scope="col" className="px-3 py-2">Error</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-admin-border">
                      {preview.rows.slice(0, 100).map(r => {
                        const err = r.error ?? '';
                        // Classify the non-valid rows. Only genuine validation
                        // failures are errors (red); existing-word rows that will
                        // join the set are a GOOD outcome (green), and in-csv/
                        // already-in-set rows are benign (neutral).
                        const kind = r.valid ? 'new'
                          : err.includes('will be added to') ? 'tag'
                          : err.startsWith('duplicate-in-csv') ? 'dupCsv'
                          : err.startsWith('already in the') ? 'inSet'
                          : 'error';
                        const rowBg = kind === 'error' ? 'bg-danger/10'
                          : kind === 'tag' ? 'bg-success/10'
                          : kind === 'dupCsv' || kind === 'inSet' ? 'bg-warning/5'
                          : '';
                        return (
                        <tr key={r.lineNumber} className={rowBg}>
                          <td className="px-3 py-1.5 text-xs text-muted">{r.lineNumber}</td>
                          <td className="px-3 py-1.5">
                            {kind === 'new'
                              ? <Badge variant="success"><CheckCircle2 className="mr-1 h-3 w-3" />New</Badge>
                              : kind === 'tag'
                                ? <Badge variant="success" title={err}><Tag className="mr-1 h-3 w-3" />Will tag</Badge>
                                : kind === 'dupCsv'
                                  ? <Badge variant="warning" title={err}><Copy className="mr-1 h-3 w-3" />In file</Badge>
                                  : kind === 'inSet'
                                    ? <Badge variant="warning" title={err}><Copy className="mr-1 h-3 w-3" />In set</Badge>
                                    : <Badge variant="danger"><AlertTriangle className="mr-1 h-3 w-3" />Error</Badge>
                            }
                          </td>
                          <td className="px-3 py-1.5 font-medium">{r.term ?? '-'}</td>
                          <td className="px-3 py-1.5 text-xs text-muted line-clamp-1 max-w-xs">{r.definition ?? '-'}</td>
                          <td className="px-3 py-1.5 text-xs">{r.americanSpelling ?? '-'}</td>
                          <td className="px-3 py-1.5 text-xs">{r.category ?? '-'}</td>
                          <td className={`px-3 py-1.5 text-xs ${kind === 'error' ? 'text-danger-strong' : kind === 'tag' ? 'text-success-strong' : 'text-muted'}`}>{err}</td>
                        </tr>
                        );
                      })}
                    </tbody>
                  </table>
                  {preview.rows.length > 100 && (
                    <div className="p-3 text-center text-xs text-muted">Showing first 100 of {preview.rows.length} rows.</div>
                  )}
                </div>
              </div>
            )}
          </div>
        </SettingsSection>
      </AdminSettingsLayout>
    </>
  );
}
