'use client';

import { useState } from 'react';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import {
  downloadListeningTranscriptsZip,
  getListeningIntegrityReport,
  getListeningRemarkPreview,
  getListeningScriptTail,
  previewListeningScriptMaterials,
  runListeningGradingSelfCheck,
  runListeningRemark,
  runListeningScriptMaterialsSync,
  runListeningScriptRepair,
  type ListeningGradingSelfCheckReport,
  type ListeningIntegrityReport,
  type ListeningRemarkPreview,
  type ListeningRemarkRunReport,
  type ListeningScriptMaterialsReport,
  type ListeningScriptRepairReport,
  type ListeningScriptTailReport,
} from '@/lib/api/listening-integrity';

type Busy = 'report' | 'selfcheck' | 'preview' | 'remark' | 'repair' | 'export' | 'tail' | 'matpreview' | 'matsync' | null;

const TAIL_VERDICT: Record<string, string> = {
  recording_ends_with_script: 'The kept reading of the recording ends where the script ends.',
  recording_continues_after_script: 'The kept reading hears more after the script ends: listen to the last seconds before adding anything.',
  script_end_not_found_in_reading: 'The last words of the script were not found in the kept reading: listen to the last seconds.',
  no_independent_reading_kept: 'No independent reading of this section is kept.',
};

const MATERIAL_ACTION: Record<string, string> = {
  up_to_date: 'already current',
  added: 'added',
  updated: 'updated',
  replaced_legacy: 'replaced the old file',
  would_added: 'will be added',
  would_updated: 'will be updated',
  would_replaced_legacy: 'will replace the old file',
  skipped_archived_by_admin: 'left archived (archived by an administrator)',
};

const BLOCKER_LABEL: Record<string, string> = {
  script_asset_missing: 'No Audio Script PDF attached',
  script_source_reports_missing: 'The script PDF itself says the script was never supplied: upload the real script',
  script_no_text: 'Script PDF has no readable text (scan or cover page)',
  script_unreadable: 'Script text is fused or damaged',
  script_whole_only: 'Script is readable but Part A / B / C were not found',
  part_a_prompts_unavailable: 'Part A note lines do not line up with the questions',
  choice_shape: 'A Part B/C question does not have exactly 3 options and 1 correct',
  printed_key_variant_missing: 'A printed alternative is missing from the structured key',
  audio_missing: 'No audio attached',
};

const OUTCOME_LABEL: Record<string, string> = {
  replaced: 'text replaced',
  no_improvement: 'no better text found',
  source_reports_missing: 'the PDF says the script was never supplied',
  skipped_source_reports_missing: 'skipped: the PDF says the script was never supplied',
  skipped_attempt_limit: 'skipped: attempt limit reached',
  skipped_not_a_pdf: 'skipped: not a PDF',
};

/**
 * Admin evidence for the Listening post-submission remediation (owner spec, 21 Oct 2026). Every button runs a
 * server-side check on an admin click; none runs on a schedule or in CI and none calls a generation model.
 */
export function ListeningIntegrityPanel({ canWrite }: { canWrite: boolean }) {
  const [busy, setBusy] = useState<Busy>(null);
  const [error, setError] = useState<string | null>(null);
  const [report, setReport] = useState<ListeningIntegrityReport | null>(null);
  const [selfCheck, setSelfCheck] = useState<ListeningGradingSelfCheckReport | null>(null);
  const [preview, setPreview] = useState<ListeningRemarkPreview | null>(null);
  const [remark, setRemark] = useState<ListeningRemarkRunReport | null>(null);
  const [repair, setRepair] = useState<ListeningScriptRepairReport | null>(null);
  const [tail, setTail] = useState<ListeningScriptTailReport | null>(null);
  const [materials, setMaterials] = useState<ListeningScriptMaterialsReport | null>(null);

  async function run<T>(kind: Exclude<Busy, null>, action: () => Promise<T>, store: (value: T) => void) {
    setBusy(kind);
    setError(null);
    try {
      store(await action());
    } catch (e) {
      setError(e instanceof Error ? e.message : 'The request failed.');
    } finally {
      setBusy(null);
    }
  }

  function saveBlob(blob: Blob) {
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = 'E2-Listening-Transcripts.zip';
    link.click();
    URL.revokeObjectURL(url);
  }

  const blocked = report?.papers.filter((paper) => paper.verdict !== 'ok') ?? [];

  return (
    <Card>
      <CardContent className="p-5">
        <details>
          <summary className="cursor-pointer text-sm font-semibold text-admin-fg-strong">
            Post-submission integrity: scripts, answer keys and marking
          </summary>
          <div className="mt-4 space-y-5 text-sm text-admin-fg-muted">
            <p>
              Checks that every paper&apos;s script can be read after a submission, that Part A questions show their printed note
              line, and that every authored accepted answer is marked correct by the real grader. Runs on your click only.
            </p>

            <div className="flex flex-wrap gap-2">
              <Button size="sm" variant="outline" disabled={busy !== null} onClick={() => void run('report', getListeningIntegrityReport, setReport)}>
                {busy === 'report' ? 'Checking…' : 'Run integrity report'}
              </Button>
              <Button size="sm" variant="outline" disabled={busy !== null} onClick={() => void run('selfcheck', runListeningGradingSelfCheck, setSelfCheck)}>
                {busy === 'selfcheck' ? 'Marking…' : 'Run grading self-check'}
              </Button>
              <Button size="sm" variant="outline" disabled={busy !== null} onClick={() => void run('preview', getListeningRemarkPreview, setPreview)}>
                {busy === 'preview' ? 'Looking…' : 'Preview re-mark'}
              </Button>
              {canWrite ? (
                <Button
                  size="sm"
                  variant="outline"
                  disabled={busy !== null}
                  onClick={() => void run('repair', () => runListeningScriptRepair(false, 3), setRepair)}
                >
                  {busy === 'repair' ? 'Re-reading PDFs…' : 'Re-read unreadable scripts (3 at a time)'}
                </Button>
              ) : null}
              {canWrite ? (
                <Button
                  size="sm"
                  variant="outline"
                  disabled={busy !== null}
                  onClick={() => void run('export', () => downloadListeningTranscriptsZip(), saveBlob)}
                >
                  {busy === 'export' ? 'Preparing ZIP…' : 'Download E2 transcripts (ZIP)'}
                </Button>
              ) : null}
              {canWrite ? (
                <Button
                  size="sm"
                  variant="outline"
                  disabled={busy !== null}
                  onClick={() => void run('tail', () => getListeningScriptTail(15), setTail)}
                >
                  {busy === 'tail' ? 'Checking…' : 'Check where Atlas 15 recordings end'}
                </Button>
              ) : null}
              {canWrite ? (
                <Button
                  size="sm"
                  variant="outline"
                  disabled={busy !== null}
                  onClick={() => void run('matpreview', previewListeningScriptMaterials, setMaterials)}
                >
                  {busy === 'matpreview' ? 'Looking…' : 'Preview Jahshan script downloads'}
                </Button>
              ) : null}
              {canWrite ? (
                <Button
                  size="sm"
                  variant="outline"
                  disabled={busy !== null}
                  onClick={() => void run('matsync', runListeningScriptMaterialsSync, setMaterials)}
                >
                  {busy === 'matsync' ? 'Updating…' : 'Update Jahshan script downloads now'}
                </Button>
              ) : null}
              {canWrite && preview && preview.affectedAttempts > 0 ? (
                <Button
                  size="sm"
                  variant="primary"
                  disabled={busy !== null}
                  onClick={() => {
                    if (!confirm(`Re-mark ${preview.affectedAttempts} attempt(s)? Stored scores change; each change is audited with the score before and after.`)) return;
                    void run('remark', () => runListeningRemark(), (value) => {
                      setRemark(value);
                      // The attempts just re-marked no longer match; show the preview again only after a fresh look.
                      setPreview(null);
                    });
                  }}
                >
                  {busy === 'remark' ? 'Re-marking…' : `Re-mark ${preview.affectedAttempts} attempt(s)`}
                </Button>
              ) : null}
            </div>

            {canWrite ? (
              <p className="text-xs">
                Atlas 11-15 as E2 Listening Test I-V: one complete PDF and Part A/B/C PDFs each. Reads stored, verified text only; no AI is called.
              </p>
            ) : null}

            {canWrite ? (
              <p className="text-xs">
                Materials &gt; Listening &gt; Jahshan &gt; Jahshan Script follows the verified scripts of Atlas 10-15 on its own (a complete script
                and Part A/B/C scripts per exam, one shared set for every profession). The buttons above show or run that update; the old file of
                an exam is replaced, never deleted.
              </p>
            ) : null}

            {error ? <p className="rounded-admin border border-[var(--admin-danger-tint-strong)] bg-[var(--admin-danger-tint)] px-3 py-2 text-[var(--admin-danger)]">{error}</p> : null}

            {tail ? (
              <div className="space-y-2">
                <p className="text-admin-fg-strong">{tail.paper ?? `Atlas ${tail.atlas}`}</p>
                <p className="text-xs">{tail.note}</p>
                <ul className="space-y-2">
                  {tail.sections.map((section) => (
                    <li key={section.code} className="rounded-admin border border-admin-border/60 p-2">
                      <div className="flex flex-wrap items-center gap-2">
                        <Badge variant="default">{section.code}</Badge>
                        <Badge variant={section.verdict === 'recording_ends_with_script' ? 'success' : 'warning'}>
                          {TAIL_VERDICT[section.verdict] ?? section.verdict}
                        </Badge>
                      </div>
                      <p className="mt-1">Script ends: &quot;…{section.transcriptEnd}&quot;</p>
                      {section.recogniserFinalPiece ? (
                        <p>
                          Kept reading of the final ~30 seconds{section.recogniserSeconds ? ` (${section.recogniserSeconds}s read in all)` : ''}: &quot;
                          {section.recogniserFinalPiece}&quot;
                        </p>
                      ) : null}
                      {section.recogniserWordsAfter ? (
                        <p className="text-[var(--admin-warning)]">
                          Heard after the script ends ({section.recogniserWordsAfterTranscriptEnd} words): &quot;{section.recogniserWordsAfter}&quot;
                        </p>
                      ) : null}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}

            {materials ? (
              <div className="space-y-2">
                <p>
                  {materials.applied ? 'Updated' : 'Preview of'} <strong className="text-admin-fg-strong">{materials.folderPath}</strong>
                  {materials.folderId ? ` · folder ${materials.folderStatus ?? ''} · audience ${materials.folderAudience ?? ''}` : ''}
                </p>
                {materials.professionsReached.length > 0 ? (
                  <p className="text-xs">Seen by: {materials.professionsReached.join(', ')}.</p>
                ) : null}
                {materials.problems.length > 0 ? (
                  <ul className="list-disc space-y-1 pl-4 text-[var(--admin-danger)]">
                    {materials.problems.map((problem) => (
                      <li key={problem}>{problem}</li>
                    ))}
                  </ul>
                ) : null}
                <ul className="list-disc space-y-1 pl-4">
                  {materials.items.map((item) => (
                    <li key={`${item.atlas}-${item.part}`}>
                      {item.title} · {MATERIAL_ACTION[item.action] ?? item.action}
                      {item.note ? ` · ${item.note}` : ''}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}

            {report ? (
              <div className="space-y-3">
                <div className="flex flex-wrap gap-2">
                  <Badge variant="default">{report.totals.papers} papers</Badge>
                  <Badge variant="success">{report.totals.papersOk} ok</Badge>
                  <Badge variant={report.totals.papersBlocked > 0 ? 'danger' : 'muted'}>{report.totals.papersBlocked} blocked</Badge>
                  <Badge variant="success">{report.totals.scriptVerified} scripts verified</Badge>
                  <Badge variant="warning">{report.totals.scriptWholeOnly} whole-only</Badge>
                  <Badge variant="danger">{report.totals.scriptNoText} no text</Badge>
                  <Badge variant="danger">{report.totals.scriptUnreadable} unreadable</Badge>
                  <Badge variant="info">{report.totals.authoredAlternatives} authored alternatives</Badge>
                  <Badge variant={report.totals.printedKeyMismatches > 0 ? 'danger' : 'muted'}>{report.totals.printedKeyMismatches} printed-key gaps</Badge>
                </div>
                {blocked.length > 0 ? (
                  <div className="overflow-x-auto">
                    <table className="w-full min-w-[640px] text-left">
                      <thead>
                        <tr className="border-b border-admin-border text-xs uppercase tracking-wide">
                          <th className="py-2 pr-3">Paper</th>
                          <th className="py-2 pr-3">Script</th>
                          <th className="py-2">Blockers</th>
                        </tr>
                      </thead>
                      <tbody>
                        {blocked.map((paper) => (
                          <tr key={paper.paperId} className="border-b border-admin-border/60 align-top">
                            <td className="py-2 pr-3 text-admin-fg-strong">{paper.title}</td>
                            <td className="py-2 pr-3">
                              <div>{paper.scriptStatus}</div>
                              <div className="text-xs">{paper.scriptFile ?? 'no file'} · {paper.scriptCharacters.toLocaleString()} chars · {paper.scriptTextState}</div>
                            </td>
                            <td className="py-2">
                              <ul className="list-disc pl-4">
                                {paper.blockers.map((blocker) => (
                                  <li key={blocker}>{BLOCKER_LABEL[blocker] ?? blocker}</li>
                                ))}
                              </ul>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                ) : (
                  <p className="text-[var(--admin-success)]">Every paper passes: script readable and split, prompts and keys consistent.</p>
                )}
              </div>
            ) : null}

            {selfCheck ? (
              <div className="space-y-2">
                <div className="flex flex-wrap gap-2">
                  <Badge variant="default">{selfCheck.checks.toLocaleString()} checks on {selfCheck.questions.toLocaleString()} questions</Badge>
                  <Badge variant="success">{selfCheck.passed.toLocaleString()} passed</Badge>
                  <Badge variant={selfCheck.failed > 0 ? 'danger' : 'muted'}>{selfCheck.failed} failed</Badge>
                  <Badge variant="muted">profile {selfCheck.profile}</Badge>
                </div>
                <ul className="grid gap-1 sm:grid-cols-2">
                  {selfCheck.categories.map((category) => (
                    <li key={category.check} className="flex justify-between gap-3">
                      <span>{category.check.replace(/_/g, ' ')}</span>
                      <span className="tabular-nums">{category.passed}/{category.total}</span>
                    </li>
                  ))}
                </ul>
                {selfCheck.failures.length > 0 ? (
                  <ul className="list-disc space-y-1 pl-4">
                    {selfCheck.failures.slice(0, 25).map((failure, index) => (
                      <li key={`${failure.paperId}-${failure.questionNumber}-${failure.check}-${index}`}>
                        Q{failure.questionNumber} · {failure.check.replace(/_/g, ' ')} · &quot;{failure.input}&quot; expected {failure.expected}, got {failure.actual}
                      </li>
                    ))}
                  </ul>
                ) : null}
              </div>
            ) : null}

            {preview ? (
              <div className="space-y-2">
                <p>
                  <strong className="text-admin-fg-strong">{preview.affectedAnswers}</strong> answers in{' '}
                  <strong className="text-admin-fg-strong">{preview.affectedAttempts}</strong> attempts were marked wrong although they match an
                  authored accepted answer{preview.skippedAdminHold > 0 ? ` (${preview.skippedAdminHold} more are on an administrator hold and are left alone)` : ''}.
                </p>
                {preview.attempts.length > 0 ? (
                  <ul className="list-disc space-y-1 pl-4">
                    {preview.attempts.slice(0, 15).map((attempt) => (
                      <li key={attempt.attemptId}>
                        {attempt.paperTitle} · questions {attempt.questionNumbers.join(', ')}
                      </li>
                    ))}
                  </ul>
                ) : null}
              </div>
            ) : null}

            {remark ? (
              <p>
                Re-marked <strong className="text-admin-fg-strong">{remark.remarked}</strong> of {remark.candidates} attempts
                ({remark.unchanged} unchanged, {remark.skipped} skipped, {remark.failed} failed). Each change is an audit event with the score
                before and after.
                {remark.errors.length > 0 ? ` First problem: ${remark.errors[0]}` : ''}
              </p>
            ) : null}

            {repair ? (
              <div className="space-y-2">
                <p>
                  Checked {repair.papersChecked} script PDFs: {repair.alreadyUsable} already readable, {repair.attempted} re-read,{' '}
                  <strong className="text-admin-fg-strong">{repair.replaced}</strong> replaced, {repair.skipped} skipped.
                </p>
                <ul className="list-disc space-y-1 pl-4">
                  {repair.items.map((item) => (
                    <li key={item.assetId}>
                      {item.title} · {OUTCOME_LABEL[item.outcome] ?? item.outcome} · {item.stateBefore} ({item.charactersBefore.toLocaleString()} chars)
                      {item.stateAfter ? ` → ${item.stateAfter} (${(item.charactersAfter ?? 0).toLocaleString()} chars, ${item.provider ?? 'text'})` : ''} · script {item.parseStatus}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}
          </div>
        </details>
      </CardContent>
    </Card>
  );
}
