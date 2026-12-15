'use client';

import { useState } from 'react';
import { ScanSearch } from 'lucide-react';
import { SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { getWritingPaperBookletAudit } from '@/lib/writing/paper-api';
import type { WritingPaperBookletAudit } from '@/lib/writing/paper-types';
import { DASH, errorText, fmtDateTime } from './format';

/**
 * Booklet-text check (owner brief 10 Nov 2026, P0-07): every graded paper letter whose assessed text or published feedback
 * holds printed answer-booklet wording. Read-only; the fix for a letter is Read again and regrade (or Correct and regrade).
 */
export function PaperBookletAuditPanel() {
  const [result, setResult] = useState<WritingPaperBookletAudit | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  const run = async () => {
    setBusy(true);
    setError(null);
    try {
      setResult(await getWritingPaperBookletAudit());
    } catch (err) {
      setError(errorText(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <SettingsSection
      id="booklet-audit"
      title="Booklet-text check"
      description="Finds graded handwritten letters whose assessed text or feedback contains printed answer-booklet wording (for example &ldquo;Please record your answer on this page&rdquo;). It only reads; fix a letter from its attempt with Read again and regrade, or Correct and regrade. No credit is used again."
      actions={
        <Button variant="primary" size="sm" startIcon={<ScanSearch className="h-4 w-4" />} onClick={() => void run()} loading={busy}>
          Run check
        </Button>
      }
    >
      <div className="space-y-3">
        {error ? <p role="alert" className="text-sm text-danger-strong">{error}</p> : null}
        {result ? (
          <>
            <p role="status" aria-live="polite" className="flex flex-wrap items-center gap-2 text-sm text-admin-fg-strong">
              <Badge variant="muted">{result.scanned} letters checked</Badge>
              <Badge variant={result.affected > 0 ? 'danger' : 'success'}>{result.affected} with booklet text</Badge>
            </p>
            {result.rows.length > 0 ? (
              <div className="overflow-x-auto">
                <table className="w-full text-sm">
                  <caption className="sr-only">Letters with booklet text</caption>
                  <thead>
                    <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                      <th scope="col" className="px-3 py-2 text-start">Attempt</th>
                      <th scope="col" className="px-3 py-2 text-start">Learner</th>
                      <th scope="col" className="px-3 py-2 text-start">Submitted</th>
                      <th scope="col" className="px-3 py-2 text-start">In the transcript</th>
                      <th scope="col" className="px-3 py-2 text-start">In the feedback</th>
                      <th scope="col" className="px-3 py-2 text-start">Regraded since 10 Nov</th>
                    </tr>
                  </thead>
                  <tbody>
                    {result.rows.map((row) => (
                      <tr key={row.attemptId} className="border-t border-admin-border align-top">
                        <td className="px-3 py-2 font-mono text-xs">{row.attemptId}</td>
                        <td className="px-3 py-2 font-mono text-xs">{row.learnerRef}</td>
                        <td className="px-3 py-2">{row.submittedAt ? fmtDateTime(row.submittedAt) : DASH}</td>
                        <td className="px-3 py-2 text-xs" dir="ltr">{row.transcriptLines.length ? row.transcriptLines.join(' | ') : DASH}</td>
                        <td className="px-3 py-2 text-xs" dir="ltr">{row.feedbackLines.length ? row.feedbackLines.join(' | ') : DASH}</td>
                        <td className="px-3 py-2">
                          <Badge variant={row.regraded ? 'success' : 'warning'} size="sm">{row.regraded ? 'Yes' : 'Not yet'}</Badge>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : null}
          </>
        ) : !error ? (
          <p className="text-sm text-admin-fg-muted">Not run in this session.</p>
        ) : null}
      </div>
    </SettingsSection>
  );
}
