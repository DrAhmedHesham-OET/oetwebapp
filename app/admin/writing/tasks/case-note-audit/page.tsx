'use client';

/**
 * Admin · Writing · Case-note audit.
 *
 * Read-only, advisory. Lists the Writing tasks whose STORED case-note rows look like a value was lost in extraction
 * (no date-of-birth line, a DOB or range-of-movement label without a value, no degree values for a physiotherapy task,
 * OCR debris, a very short or truncated extraction). It cannot see the source PDF, so a flag means "open the task and
 * compare with the PDF", never "this task is wrong". Repair in the task's case-notes editor. Backed by
 * `GET /v1/admin/writing/tasks/case-note-audit`.
 */

import { useCallback, useEffect, useState } from 'react';
import { useRouter } from 'next/navigation';

import {
  AdminSettingsLayout,
  SettingsSection,
} from '@/components/admin/layout/admin-settings-layout';
import { Button } from '@/components/admin/ui/button';
import { Badge } from '@/components/admin/ui/badge';
import { Select } from '@/components/ui/form-controls';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { getWritingAnswerLeakAudit, getWritingCaseNoteAudit, readWritingTaskScan, removeWritingLeakedNotes } from '@/lib/writing/exam-api';
import type { WritingAnswerLeakAuditDto, WritingAnswerLeakAuditRowDto, WritingCaseNoteAuditDto } from '@/lib/writing/types';

type Scope = 'published' | 'draft' | 'archived' | 'all';

const SCOPE_OPTIONS: Array<{ value: Scope; label: string }> = [
  { value: 'published', label: 'Published tasks' },
  { value: 'draft', label: 'Draft tasks' },
  { value: 'archived', label: 'Archived tasks' },
  { value: 'all', label: 'All tasks' },
];

const LEAK_VERDICT: Record<WritingAnswerLeakAuditRowDto['verdict'], { label: string; tone: 'success' | 'warning' | 'danger' | 'default' }> = {
  clean: { label: 'Clean', tone: 'success' },
  no_pdf: { label: 'Notes only', tone: 'default' },
  answer_pages_withheld: { label: 'Answer page withheld from candidates', tone: 'warning' },
  needs_review: { label: 'Needs review', tone: 'warning' },
  no_text_layer: { label: 'Scanned PDF: not read yet', tone: 'warning' },
  unread_pages: { label: 'Some pages not read yet', tone: 'warning' },
  cannot_clean: { label: 'Cannot clean: task blocked', tone: 'danger' },
  file_missing: { label: 'File missing', tone: 'danger' },
  scan_failed: { label: 'Scan failed', tone: 'danger' },
};

export default function WritingCaseNoteAuditPage() {
  const router = useRouter();
  useAdminAuth(); // enforces admin access + redirect

  const [scope, setScope] = useState<Scope>('published');
  const [report, setReport] = useState<WritingCaseNoteAuditDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setReport(await getWritingCaseNoteAudit(scope));
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Failed to load the case-note audit');
    } finally {
      setLoading(false);
    }
  }, [scope]);

  useEffect(() => {
    void load();
  }, [load]);

  // Answer-key exposure scan (P0): reads every task's case-note PDF, so it runs only on a click.
  const [leak, setLeak] = useState<WritingAnswerLeakAuditDto | null>(null);
  const [leakLoading, setLeakLoading] = useState(false);
  const [leakError, setLeakError] = useState<string | null>(null);
  const [showAll, setShowAll] = useState(false);
  const [repairing, setRepairing] = useState<string | null>(null);

  const runLeakScan = useCallback(async () => {
    setLeakLoading(true);
    setLeakError(null);
    try {
      setLeak(await getWritingAnswerLeakAudit(scope));
    } catch (err) {
      setLeakError(err instanceof Error ? err.message : 'Failed to run the answer-key scan');
    } finally {
      setLeakLoading(false);
    }
  }, [scope]);

  const removeLeaked = useCallback(async (row: WritingAnswerLeakAuditRowDto) => {
    setRepairing(row.scenarioId);
    setLeakError(null);
    try {
      await removeWritingLeakedNotes(row.scenarioId);
      setLeak(await getWritingAnswerLeakAudit(scope));
    } catch (err) {
      setLeakError(err instanceof Error ? err.message : 'Failed to remove the leaked notes');
    } finally {
      setRepairing(null);
    }
  }, [scope]);

  const readScan = useCallback(async (row: WritingAnswerLeakAuditRowDto) => {
    setRepairing(row.scenarioId);
    setLeakError(null);
    try {
      const result = await readWritingTaskScan(row.scenarioId);
      if (result.error) setLeakError(`${row.internalCode ?? row.title}: ${result.error}`);
      setLeak(await getWritingAnswerLeakAudit(scope));
    } catch (err) {
      setLeakError(err instanceof Error ? err.message : 'Failed to read the scanned PDF');
    } finally {
      setRepairing(null);
    }
  }, [scope]);

  const leakRows = (leak?.rows ?? []).filter(
    (row) => showAll || (row.verdict !== 'clean' && row.verdict !== 'no_pdf') || row.leakedNoteLines > 0,
  );

  return (
    <AdminSettingsLayout
      title="Case-note audit"
      description="Tasks whose stored case notes look like a value (date of birth, range of movement ...) was lost in extraction."
      eyebrow="Writing"
      breadcrumbs={[
        { label: 'Admin', href: '/admin' },
        { label: 'Writing', href: '/admin/writing' },
        { label: 'Tasks', href: '/admin/writing/tasks' },
        { label: 'Case-note audit' },
      ]}
      actions={(
        <Button variant="secondary" size="sm" onClick={() => void load()} disabled={loading}>
          Refresh
        </Button>
      )}
    >
      <SettingsSection
        title="Scope"
        description="Advisory only: a flag means compare the task with its source PDF. Repair a lost value in the task's case-notes editor, not by re-running the PDF extraction in bulk."
      >
        <div className="max-w-xs">
          <Select
            label="Tasks to check"
            value={scope}
            onChange={(e) => setScope(e.target.value as Scope)}
            options={SCOPE_OPTIONS}
          />
        </div>
      </SettingsSection>

      <SettingsSection
        title="Flagged tasks"
        description={
          report
            ? `${report.flagged} of ${report.scanned} ${report.scope} task${report.scanned === 1 ? '' : 's'} flagged.`
            : 'Checking the stored case notes...'
        }
      >
        {error ? (
          <p role="alert" className="text-sm text-[var(--admin-danger)]">{error}</p>
        ) : loading && !report ? (
          <p className="text-sm text-admin-fg-muted">Loading...</p>
        ) : report && report.rows.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">No task in this scope looks like it lost a value.</p>
        ) : report ? (
          <div className="overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead>
                <tr className="border-b border-[var(--admin-border)] text-xs uppercase tracking-wide text-admin-fg-muted">
                  <th scope="col" className="py-2 pr-4 font-medium">Task</th>
                  <th scope="col" className="py-2 pr-4 font-medium">Profession</th>
                  <th scope="col" className="py-2 pr-4 font-medium">Rows</th>
                  <th scope="col" className="py-2 pr-4 font-medium">What looks lost</th>
                  <th scope="col" className="py-2 font-medium"><span className="sr-only">Open</span></th>
                </tr>
              </thead>
              <tbody>
                {report.rows.map((row) => (
                  <tr key={row.scenarioId} className="border-b border-[var(--admin-border)] align-top">
                    <td className="py-2 pr-4">
                      <div className="font-medium text-admin-fg-strong">{row.title || 'Untitled task'}</div>
                      <div className="mt-0.5 flex flex-wrap items-center gap-x-2 text-xs text-admin-fg-muted">
                        {row.internalCode && <span className="font-mono">{row.internalCode}</span>}
                        <Badge variant={row.status === 'published' ? 'success' : 'default'} size="sm" className="capitalize">
                          {row.status}
                        </Badge>
                      </div>
                    </td>
                    <td className="py-2 pr-4 capitalize">{row.profession.replace(/_/g, ' ')}</td>
                    <td className="py-2 pr-4 tabular-nums">{row.caseNoteRowCount}</td>
                    <td className="py-2 pr-4">
                      <ul className="space-y-1">
                        {row.messages.map((message, index) => (
                          <li key={`${row.scenarioId}-${row.warnings[index] ?? index}`} className="text-xs">
                            <span className="font-mono text-admin-fg-muted">{row.warnings[index]}</span>
                            <span className="ml-2">{message}</span>
                          </li>
                        ))}
                      </ul>
                    </td>
                    <td className="py-2 text-right">
                      <Button
                        variant="secondary"
                        size="sm"
                        onClick={() => router.push(`/admin/writing/tasks/${row.scenarioId}/edit`)}
                      >
                        Open
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
      </SettingsSection>

      <SettingsSection
        title="Answer-key exposure scan"
        description="Checks every task's case-note PDF for a model answer, sample letter or marking page, and the stored case notes for a pasted letter. A flagged answer page is already withheld from every candidate download; this report is the inventory (asset, size, file fingerprint, pages). The scan runs on a click only and calls no AI provider. Scanned pages are read once in the background by OCR (paid per page) and the scan uses that stored text; Read scan again asks for a new reading of one PDF."
      >
        <div className="mb-3 flex flex-wrap items-center gap-3">
          <Button variant="secondary" size="sm" onClick={() => void runLeakScan()} disabled={leakLoading}>
            {leakLoading ? 'Scanning PDFs...' : leak ? 'Run the scan again' : 'Run the scan'}
          </Button>
          {leak ? (
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={showAll} onChange={(e) => setShowAll(e.target.checked)} />
              Show clean tasks too
            </label>
          ) : null}
        </div>
        {leakError ? <p role="alert" className="text-sm text-[var(--admin-danger)]">{leakError}</p> : null}
        {leak ? (
          <>
            <p className="mb-3 text-sm text-admin-fg-muted" data-testid="answer-leak-summary">
              {`${leak.scanned} ${leak.scope} task${leak.scanned === 1 ? '' : 's'} scanned (${leak.detectorVersion}): ${leak.clean} clean, ${leak.withheld} with an answer page withheld, ${leak.needsReview} to review, ${leak.unscannable} with pages not read yet, ${leak.failed} failed, ${leak.leakedNoteTasks} with a letter pasted into the stored notes.`}
            </p>
            {leakRows.length === 0 ? (
              <p className="text-sm text-admin-fg-muted">Nothing to act on in this scope.</p>
            ) : (
              <div className="overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead>
                    <tr className="border-b border-[var(--admin-border)] text-xs uppercase tracking-wide text-admin-fg-muted">
                      <th scope="col" className="py-2 pr-4 font-medium">Task</th>
                      <th scope="col" className="py-2 pr-4 font-medium">Profession</th>
                      <th scope="col" className="py-2 pr-4 font-medium">PDF</th>
                      <th scope="col" className="py-2 pr-4 font-medium">Result</th>
                      <th scope="col" className="py-2 font-medium"><span className="sr-only">Actions</span></th>
                    </tr>
                  </thead>
                  <tbody>
                    {leakRows.map((row) => {
                      const verdict = LEAK_VERDICT[row.verdict];
                      return (
                        <tr key={row.scenarioId} className="border-b border-[var(--admin-border)] align-top">
                          <td className="py-2 pr-4">
                            <div className="font-medium text-admin-fg-strong">{row.title || 'Untitled task'}</div>
                            <div className="mt-0.5 flex flex-wrap items-center gap-x-2 text-xs text-admin-fg-muted">
                              {row.internalCode && <span className="font-mono">{row.internalCode}</span>}
                              <span className="font-mono">{row.scenarioId}</span>
                            </div>
                          </td>
                          <td className="py-2 pr-4 capitalize">{row.profession.replace(/_/g, ' ')}</td>
                          <td className="py-2 pr-4 text-xs">
                            {row.stimulusAssetId ? (
                              <>
                                <div className="font-mono">{row.stimulusAssetId}</div>
                                <div className="text-admin-fg-muted">
                                  {`${row.pageCount} page${row.pageCount === 1 ? '' : 's'}${row.stimulusSizeBytes ? `, ${Math.round(row.stimulusSizeBytes / 1024)} KB` : ''}${row.pdfFingerprint ? `, v ${row.pdfFingerprint}` : ''}`}
                                </div>
                              </>
                            ) : (
                              <span className="text-admin-fg-muted">No PDF</span>
                            )}
                          </td>
                          <td className="py-2 pr-4">
                            <Badge variant={verdict.tone} size="sm">{verdict.label}</Badge>
                            {row.pages.filter((page) => page.kind === 'withheld' || page.kind === 'review').map((page) => (
                              <p key={page.page} className="mt-1 text-xs">
                                <span className="font-semibold">{`Page ${page.page} (${page.kind}):`}</span>{' '}
                                <span className="font-mono text-admin-fg-muted">{page.reasons.join(', ')}</span>
                                {page.preview ? <span className="block text-admin-fg-muted">{page.preview}</span> : null}
                              </p>
                            ))}
                            {row.leakedNoteLines > 0 ? (
                              <p className="mt-1 text-xs text-[var(--admin-danger)]">
                                {`${row.leakedNoteLines} stored case-note line${row.leakedNoteLines === 1 ? '' : 's'} read as a pasted letter (already hidden from candidates and the grader).`}
                              </p>
                            ) : null}
                            {row.error ? <p className="mt-1 font-mono text-xs text-admin-fg-muted">{row.error}</p> : null}
                            {row.ocrPages.length > 0 ? (
                              <p className="mt-1 text-xs text-admin-fg-muted">{`Read by OCR: page ${row.ocrPages.join(', ')}`}</p>
                            ) : null}
                            {row.unreadPages.length > 0 ? (
                              <p className="mt-1 text-xs text-admin-fg-muted">{`Not read yet: page ${row.unreadPages.join(', ')}`}</p>
                            ) : null}
                            {row.ocrError ? <p className="mt-1 font-mono text-xs text-[var(--admin-danger)]">{row.ocrError}</p> : null}
                          </td>
                          <td className="py-2 text-right">
                            <div className="flex flex-col items-end gap-1">
                              {row.leakedNoteLines > 0 ? (
                                <Button
                                  variant="secondary"
                                  size="sm"
                                  disabled={repairing === row.scenarioId}
                                  onClick={() => void removeLeaked(row)}
                                >
                                  Remove leaked lines
                                </Button>
                              ) : null}
                              {row.unreadPages.length > 0 || row.ocrPages.length > 0 || row.ocrStatus === 'failed' ? (
                                <Button
                                  variant="secondary"
                                  size="sm"
                                  disabled={repairing === row.scenarioId}
                                  onClick={() => void readScan(row)}
                                >
                                  Read scan again
                                </Button>
                              ) : null}
                              <Button
                                variant="secondary"
                                size="sm"
                                onClick={() => router.push(`/admin/writing/tasks/${row.scenarioId}/edit`)}
                              >
                                Open
                              </Button>
                            </div>
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </table>
              </div>
            )}
          </>
        ) : null}
      </SettingsSection>
    </AdminSettingsLayout>
  );
}
