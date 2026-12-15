'use client';

import { useState } from 'react';
import { ShieldCheck } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  runWritingPriorityQueueSelfCheck,
  type WritingPriorityQueueSelfCheckReport,
} from '@/lib/api/writing-priority-queue-self-check';

/**
 * Writing AI page panel: runs the Package 32 / OET Mastery priority-lane cases on the server against the REAL ordering,
 * release-window and reviewer-gate code and shows pass/fail per case. On-demand product evidence, never CI.
 */
export function WritingPriorityQueueSelfCheck() {
  const [report, setReport] = useState<WritingPriorityQueueSelfCheckReport | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function run() {
    setBusy(true);
    setError(null);
    try {
      setReport(await runWritingPriorityQueueSelfCheck());
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card className="mt-4">
      <CardHeader>
        <CardTitle>Priority lane self-check: Package 32 / OET Mastery</CardTitle>
        <CardDescription>
          Runs the queue-order, aging, re-queue, 15-minute release hold and reviewer-gate cases through the live code on the
          server. Nothing is stored, no AI is called and the production queue and reviewer gate are never touched.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <Button variant="outline" size="sm" disabled={busy} onClick={() => void run()}>
          <ShieldCheck className="h-4 w-4" aria-hidden="true" />
          {busy ? 'Running...' : 'Run self-check'}
        </Button>
        {error ? <p role="alert" className="text-danger-strong">Self-check failed to run: {error}</p> : null}
        {report ? (
          <div className="space-y-2">
            <p className="text-admin-fg-muted">
              Ran {new Date(report.ranAt).toLocaleString()}: <strong>{report.passed}</strong> of {report.total} passed
              {report.failed > 0 ? `, ${report.failed} FAILED` : ''}.
            </p>
            <ul className="space-y-1">
              {report.cases.map((c) => (
                <li key={c.id} className="flex flex-wrap items-start gap-2">
                  {c.passed ? <Badge variant="success">Pass</Badge> : <Badge variant="danger">Fail</Badge>}
                  <span className="min-w-0 flex-1 text-admin-fg-default">
                    {c.id}: {c.name}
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
