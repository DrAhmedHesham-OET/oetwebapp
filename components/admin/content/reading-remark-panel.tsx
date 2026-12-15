'use client';

import { useCallback, useState } from 'react';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import {
  getReadingRemarkStatus,
  runReadingRemark,
  type ReadingRemarkRunReport,
  type ReadingRemarkStatus,
} from '@/lib/reading-reasoning-admin-api';

const REASON_LABEL: Record<string, string> = {
  score_overridden_by_admin: 'An administrator set the score by hand',
  attempt_not_scored: 'The attempt has no stored raw score',
  attempt_not_submitted: 'The attempt is not submitted',
  unrelated_change_blocked: 'Re-marking would also change other marks, so nothing was changed',
  grading_failed: 'The grader refused the attempt',
};

/**
 * Historical Reading re-marking for authored accepted answers (owner decision 23 Oct 2026). Reads the live data and the
 * audit trail; the run is the same controlled re-mark the ai-worker does once after each start: each attempt changes only
 * when the sole difference is the listed answers turning correct, and every change is an audit event.
 */
export function ReadingRemarkPanel() {
  const [status, setStatus] = useState<ReadingRemarkStatus | null>(null);
  const [report, setReport] = useState<ReadingRemarkRunReport | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setBusy(true);
    setError(null);
    try {
      setStatus(await getReadingRemarkStatus());
    } catch (e) {
      setError(e instanceof Error ? e.message : 'The report could not be loaded.');
    } finally {
      setBusy(false);
    }
  }, []);

  async function run() {
    if (!confirm('Re-mark the outstanding Reading attempts now? Only answers that equal an authored accepted answer change, each as an audited event.')) return;
    setBusy(true);
    setError(null);
    try {
      const result = await runReadingRemark();
      setReport(result.report);
      setStatus(result.status);
    } catch (e) {
      setError(e instanceof Error ? e.message : 'The run failed.');
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardContent className="space-y-4 p-5">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="space-y-1">
            <h2 className="text-sm font-semibold text-admin-fg-strong">Re-marking for accepted answers</h2>
            <p className="text-sm text-admin-fg-muted">
              Past attempts that lost a mark for an answer equal to an authored accepted answer. Hand-set scores and any attempt whose other marks would change are never touched.
            </p>
          </div>
          <div className="flex flex-wrap gap-2">
            <Button size="sm" variant="outline" disabled={busy} onClick={() => void load()}>
              {busy ? 'Working…' : status ? 'Refresh' : 'Load report'}
            </Button>
            <Button size="sm" variant="primary" disabled={busy || !status || status.outstandingAttempts === 0} onClick={() => void run()}>
              Re-mark now
            </Button>
          </div>
        </div>

        {error ? (
          <p className="rounded-admin border border-[var(--admin-danger-tint-strong)] bg-[var(--admin-danger-tint)] px-3 py-2 text-sm text-danger-strong">{error}</p>
        ) : null}

        {status ? (
          <div className="space-y-3 text-sm text-admin-fg-muted">
            <div className="flex flex-wrap gap-2">
              <Badge variant="success">{status.remarkedAttempts.toLocaleString()} attempts re-marked ({status.remarkedMarks.toLocaleString()} marks)</Badge>
              <Badge variant={status.outstandingAttempts > 0 ? 'warning' : 'muted'}>
                {status.outstandingAnswers.toLocaleString()} answers outstanding in {status.outstandingAttempts.toLocaleString()} attempts
              </Badge>
              <Badge variant={status.overriddenAttempts > 0 ? 'danger' : 'muted'}>{status.overriddenAttempts.toLocaleString()} hand-set scores left alone</Badge>
              <Badge variant="muted">{status.questionsWithAlternatives.toLocaleString()} questions carry accepted answers</Badge>
            </div>

            {report ? (
              <div className="space-y-1">
                <p>
                  This run: {report.candidates} attempts looked at, {report.remarked} re-marked, {report.unchanged} unchanged, {report.skipped} skipped, {report.failed} blocked or failed.
                </p>
                {report.exceptions && report.exceptions.length > 0 ? (
                  <ul className="list-disc space-y-1 pl-5">
                    {report.exceptions.map((item) => (
                      <li key={`${item.attemptId}-${item.reason}`}>
                        <span className="font-mono text-xs text-admin-fg-strong">{item.attemptId}</span> · {REASON_LABEL[item.reason] ?? item.reason}
                        {item.detail ? ` · ${item.detail}` : ''}
                      </li>
                    ))}
                  </ul>
                ) : null}
              </div>
            ) : null}

            {status.remarked.length > 0 ? (
              <details>
                <summary className="cursor-pointer font-semibold text-admin-fg-strong">Re-marked attempts (audit trail)</summary>
                <div className="mt-3 overflow-x-auto">
                  <table className="w-full min-w-[560px] text-left">
                    <thead>
                      <tr className="border-b border-admin-border text-xs uppercase tracking-wide">
                        <th className="py-2 pr-3">Attempt</th>
                        <th className="py-2 pr-3">When</th>
                        <th className="py-2 pr-3 text-right">Answers</th>
                        <th className="py-2 pr-3 text-right">Raw</th>
                        <th className="py-2 text-right">Scaled</th>
                      </tr>
                    </thead>
                    <tbody>
                      {status.remarked.map((row) => (
                        <tr key={`${row.attemptId}-${row.at}`} className="border-b border-admin-border/60">
                          <td className="py-2 pr-3 font-mono text-xs text-admin-fg-strong">{row.attemptId}</td>
                          <td className="py-2 pr-3">{new Date(row.at).toLocaleString()}</td>
                          <td className="py-2 pr-3 text-right tabular-nums">{row.answers}</td>
                          <td className="py-2 pr-3 text-right tabular-nums">
                            {row.rawBefore ?? 'None'} → {row.rawAfter ?? 'None'}
                          </td>
                          <td className="py-2 text-right tabular-nums">
                            {row.scaledBefore ?? 'None'} → {row.scaledAfter ?? 'None'}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              </details>
            ) : null}
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
