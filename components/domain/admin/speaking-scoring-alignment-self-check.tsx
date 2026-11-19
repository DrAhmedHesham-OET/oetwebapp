'use client';

import { useState } from 'react';
import { ShieldCheck } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  runSpeakingScoringAlignmentSelfCheck,
  type SpeakingAlignmentReport,
} from '@/lib/api/speaking-scoring-alignment-self-check';

/**
 * Speaking hub panel: runs the scoring-alignment golden cases (T01-T16) on the server against the REAL scenario rules, the
 * auditor on each profession's ACTIVE rulebook, the feedback guard, the grading prompt and the reviewer instructions.
 * On-demand product evidence, never CI. It cannot prove what a model scores: the before/after grades stay a human check.
 */
export function SpeakingScoringAlignmentSelfCheck() {
  const [report, setReport] = useState<SpeakingAlignmentReport | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function run() {
    setBusy(true);
    setError(null);
    try {
      setReport(await runSpeakingScoringAlignmentSelfCheck());
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Scoring alignment self-check (T01-T16)</CardTitle>
        <CardDescription>
          Runs the golden cases of the Speaking scoring-alignment handover on the server: a completed examination, a known or
          returning patient, routine versus sensitive results, recognised empathy, no emotional cue, immunisation, either order of
          concerns and recap, and time running out. It checks the scenario rules, the auditor on every profession&apos;s active
          rulebook (a published version where there is one), the feedback guard, the grading prompt and the reviewer instructions.
          Nothing is stored and no AI is called. It does not prove what the model scores: compare before and after grades by hand.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <Button variant="outline" size="sm" disabled={busy} onClick={() => void run()}>
          <ShieldCheck className="h-4 w-4" aria-hidden="true" />
          {busy ? 'Running...' : 'Run self-check'}
        </Button>
        {error ? <p className="text-admin-fg-muted">Self-check failed to run: {error}</p> : null}
        {report ? (
          <div className="space-y-3">
            <p className="text-admin-fg-muted">
              Ran {new Date(report.ranAt).toLocaleString()} on prompt {report.promptTemplate}, reviewer {report.reviewerTemplate}:{' '}
              <strong>{report.passed}</strong> of {report.total} passed
              {report.failed > 0 ? `, ${report.failed} FAILED` : ''}.
            </p>
            <div className="space-y-1">
              <p className="font-semibold text-admin-fg-default">Rulebook the grader is reading, per profession</p>
              <ul className="space-y-1">
                {report.rulebooks.map((book) => (
                  <li key={book.profession} className="flex flex-wrap items-start gap-2">
                    {book.missingWording.length === 0 ? <Badge variant="success">Current</Badge> : <Badge variant="danger">Older wording</Badge>}
                    <span className="min-w-0 flex-1 text-admin-fg-default">
                      {book.profession} (version {book.version}
                      {book.publishedAt ? `, published ${book.publishedAt}` : ''})
                      {book.missingWording.length > 0 ? (
                        <span className="text-admin-fg-muted"> - {book.missingWording.join('; ')}. Re-publish it in Admin &gt; Rulebooks.</span>
                      ) : null}
                    </span>
                  </li>
                ))}
              </ul>
            </div>
            <ul className="space-y-1">
              {report.cases.map((c, index) => (
                <li key={`${c.id}-${index}`} className="flex flex-wrap items-start gap-2">
                  {c.ok ? <Badge variant="success">Pass</Badge> : <Badge variant="danger">Fail</Badge>}
                  <span className="min-w-0 flex-1 text-admin-fg-default">
                    {c.id} {c.group}: {c.name}
                    <span className="text-admin-fg-muted"> ({c.detail})</span>
                  </span>
                </li>
              ))}
            </ul>
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
