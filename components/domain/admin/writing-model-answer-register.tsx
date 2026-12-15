'use client';

import { useCallback, useMemo, useState } from 'react';
import { ClipboardCheck, Download } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Label } from '@/components/admin/ui/label';
import { Textarea } from '@/components/admin/ui/textarea';
import {
  getWritingModelAnswerRegister,
  signWritingModelAnswers,
  type WritingModelAnswerRegister as Register,
  type WritingModelAnswerRegisterRow as Row,
} from '@/lib/api/writing-model-answer-register';

const STATE_LABEL: Record<string, string> = {
  owner_signed: 'Signed by the owner',
  independently_reviewed: 'Reviewed, owner sign-off pending',
  reviewed_exception_open: 'Reviewed, question open with the owner',
  needs_source_review: 'Needs source review',
  needs_clinical_review: 'Needs clinical review',
  awaiting_review: 'No sign-off yet',
  stale: 'Sign-off out of date',
  rejected: 'Rejected',
};

const CSV_COLUMNS: [string, (row: Row) => string | number | boolean | null][] = [
  ['Task code', (r) => r.code],
  ['Task id', (r) => r.scenarioId],
  ['Title', (r) => r.title],
  ['Profession', (r) => r.profession],
  ['Catalogue type', (r) => r.letterType],
  ['State', (r) => STATE_LABEL[r.state] ?? r.state],
  ['Recipient', (r) => r.recipientRelationship],
  ['Recipient evidence', (r) => r.recipientEvidence],
  ['Function', (r) => r.functionalType],
  ['Function evidence', (r) => r.functionEvidence],
  ['Source read from', (r) => r.sourceEvidence],
  ['Source comparison', (r) => r.sourceComparison],
  ['Defects', (r) => r.defectsJson],
  ['Fix', (r) => r.fixSummary],
  ['Reviewer A', (r) => r.reviewerA],
  ['Reviewer B', (r) => r.reviewerB],
  ['Semantic review', (r) => r.semanticReview],
  ['Exception', (r) => r.exceptionRef],
  ['Open flags', (r) => r.openFlags],
  ['Answer hash', (r) => r.answerSha256],
  ['Served hash', (r) => r.servedSha256],
  ['Source PDF hash', (r) => r.sourcePdfSha256],
  ['Answer-sheet PDF also shown', (r) => r.hasAnswerSheetPdf],
  ['Signed off by', (r) => r.ownerSignedByUserId],
  ['Signed off at', (r) => r.ownerSignedAt],
];

function csvCell(value: string | number | boolean | null) {
  const text = value === null ? '' : String(value);
  return /[",\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
}

function downloadCsv(rows: Row[]) {
  const lines = [CSV_COLUMNS.map(([name]) => name).join(',')];
  for (const row of rows) lines.push(CSV_COLUMNS.map(([, read]) => csvCell(read(row))).join(','));
  const url = URL.createObjectURL(new Blob([lines.join('\n')], { type: 'text/csv;charset=utf-8' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = 'writing-model-answer-register.csv';
  link.click();
  URL.revokeObjectURL(url);
}

/**
 * Writing hub panel: one row per published Model Answer. A Ready flag or a validator pass is not evidence of editorial correctness, so
 * this shows the separately recorded, source-grounded sign-off, whether it still covers the live text, and the owner's own sign-off.
 */
export function WritingModelAnswerRegister() {
  const [register, setRegister] = useState<Register | null>(null);
  const [filter, setFilter] = useState('');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const load = useCallback(async () => {
    setBusy(true);
    setMessage(null);
    try {
      setRegister(await getWritingModelAnswerRegister());
    } catch (e) {
      setMessage(`Could not load the register: ${(e as Error).message}`);
    } finally {
      setBusy(false);
    }
  }, []);

  const rows = useMemo(
    () => (register?.rows ?? []).filter((row) => filter === '' || row.state === filter),
    [register, filter],
  );
  const signable = useMemo(
    () => (register?.rows ?? []).filter((row) => row.state === 'independently_reviewed'),
    [register],
  );

  async function signAll() {
    if (!window.confirm(`Sign off ${signable.length} reviewed Model Answers as yourself? A person is taking clinical responsibility for these letters.`)) return;
    setBusy(true);
    setMessage(null);
    try {
      const { signed } = await signWritingModelAnswers(signable.map((row) => row.scenarioId), note);
      setMessage(`Signed ${signed} of ${signable.length}.`);
      setRegister(await getWritingModelAnswerRegister());
    } catch (e) {
      setMessage(`Could not sign: ${(e as Error).message}`);
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Model Answer register</CardTitle>
        <CardDescription>
          One row per published Model Answer, with its source comparison, recipient, function, reviewers and hashes. A sign-off counts only
          while it matches the live text, case notes and source PDF. Publishing a new or corrected answer needs a current sign-off.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <div className="flex flex-wrap items-center gap-2">
          <Button variant="outline" size="sm" disabled={busy} onClick={() => void load()}>
            <ClipboardCheck className="h-4 w-4" aria-hidden="true" />
            {busy ? 'Loading...' : register ? 'Reload' : 'Load the register'}
          </Button>
          {register ? (
            <Button variant="outline" size="sm" onClick={() => downloadCsv(register.rows)}>
              <Download className="h-4 w-4" aria-hidden="true" />
              Export CSV ({register.total})
            </Button>
          ) : null}
        </div>
        {message ? <p className="text-admin-fg-muted">{message}</p> : null}
        {register ? (
          <>
            <p className="text-admin-fg-muted">
              Validator {register.validatorVersion}, house style {register.houseStyleVersion}, editorial check {register.editorialVersion}.
            </p>
            <div className="flex flex-wrap gap-2" role="group" aria-label="Filter by state">
              <Button variant={filter === '' ? 'primary' : 'outline'} size="sm" onClick={() => setFilter('')}>
                All ({register.total})
              </Button>
              {Object.entries(register.byState).map(([state, count]) => (
                <Button key={state} variant={filter === state ? 'primary' : 'outline'} size="sm" onClick={() => setFilter(state)}>
                  {STATE_LABEL[state] ?? state} ({count})
                </Button>
              ))}
            </div>
            <div className="overflow-x-auto">
              <table className="w-full text-left text-xs">
                <thead className="text-admin-fg-muted">
                  <tr>
                    <th className="py-1 pr-3 font-medium">Task</th>
                    <th className="py-1 pr-3 font-medium">Recipient</th>
                    <th className="py-1 pr-3 font-medium">Function</th>
                    <th className="py-1 pr-3 font-medium">State</th>
                    <th className="py-1 pr-3 font-medium">Open flags</th>
                    <th className="py-1 pr-3 font-medium">Served</th>
                  </tr>
                </thead>
                <tbody>
                  {rows.map((row) => (
                    <tr key={row.scenarioId} className="border-t border-admin-border">
                      <td className="py-1 pr-3 text-admin-fg-default">
                        {row.code ? `${row.code} ` : ''}
                        {row.title}
                      </td>
                      <td className="py-1 pr-3">{(row.recipientRelationship ?? row.readerRelationship).replace(/_/g, ' ')}</td>
                      <td className="py-1 pr-3">{(row.functionalType ?? 'Not set').replace(/_/g, ' ')}</td>
                      <td className="py-1 pr-3">
                        <Badge variant={row.state === 'owner_signed' ? 'success' : row.state === 'independently_reviewed' ? 'info' : 'warning'}>
                          {STATE_LABEL[row.state] ?? row.state}
                        </Badge>
                      </td>
                      <td className="py-1 pr-3">{row.openFlags}</td>
                      <td className="py-1 pr-3">{row.servedSha256 ? row.servedSha256.slice(0, 12) : 'not served'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <div className="space-y-2 border-t border-admin-border pt-3">
              <Label htmlFor="model-answer-signoff-note">Your sign-off note</Label>
              <Textarea id="model-answer-signoff-note" rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
              <Button variant="outline" size="sm" disabled={busy || signable.length === 0} onClick={() => void signAll()}>
                Sign off the {signable.length} reviewed answers as myself
              </Button>
            </div>
          </>
        ) : null}
      </CardContent>
    </Card>
  );
}
