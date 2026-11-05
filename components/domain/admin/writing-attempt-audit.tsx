'use client';

import { useState } from 'react';
import { ClipboardCheck } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { apiClient } from '@/lib/api';

interface UnfinishedLetter {
  submissionId: string;
  userId: string;
  email: string | null;
  submittedAt: string;
  timeSpentSeconds: number;
  wordCount: number;
  status: string;
}

interface UnusedCharge {
  userId: string;
  email: string | null;
  referenceId: string;
  chargedAt: string;
  credits: number;
  reopenedGradedTask: boolean;
  restored: boolean;
}

interface AttemptAudit {
  unfinishedLetters: UnfinishedLetter[];
  unusedCharges: UnusedCharge[];
}

const day = (value: string) => new Date(value).toISOString().slice(0, 10);

/**
 * Writing hub panel (owner brief 3 Nov 2026, section 03): letters finalised early with no sign-off, and start charges with no letter
 * behind them. Read on a click; the only write is restoring one charge, on its own click.
 */
export function WritingAttemptAudit() {
  const [audit, setAudit] = useState<AttemptAudit | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  async function run() {
    setBusy('load');
    setError(null);
    try {
      setAudit(await apiClient.get<AttemptAudit>('/v1/admin/writing/attempt-audit'));
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(null);
    }
  }

  async function restore(charge: UnusedCharge) {
    if (!window.confirm(`Restore ${charge.credits} credits to ${charge.email ?? charge.userId}?`)) return;
    setBusy(charge.referenceId);
    setError(null);
    try {
      await apiClient.post('/v1/admin/writing/attempt-audit/restore-credit', { userId: charge.userId, referenceId: charge.referenceId });
      await run();
    } catch (e) {
      setError((e as Error).message);
      setBusy(null);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Attempt and credit audit</CardTitle>
        <CardDescription>
          Letters finalised before the 40 minutes ended with no sign-off, and Writing start charges with no letter written. Last 180
          days. Restoring a charge returns the credits and removes the empty draft; every restore is in the audit log.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        <Button variant="outline" size="sm" disabled={busy !== null} onClick={() => void run()}>
          <ClipboardCheck className="h-4 w-4" aria-hidden="true" />
          {busy === 'load' ? 'Reading...' : 'Run audit'}
        </Button>
        {error ? <p className="text-admin-fg-muted">The audit failed: {error}</p> : null}
        {audit ? (
          <>
            <section className="space-y-2">
              <h4 className="font-semibold">Charges with no letter ({audit.unusedCharges.length})</h4>
              <ul className="space-y-2">
                {audit.unusedCharges.map((charge) => (
                  <li key={charge.referenceId} className="flex flex-wrap items-center gap-2">
                    <span className="min-w-0 break-all">{charge.email ?? charge.userId}</span>
                    <span className="text-admin-fg-muted">{day(charge.chargedAt)}, {charge.credits} credits</span>
                    {charge.reopenedGradedTask ? <Badge variant="warning">Reopened a graded task</Badge> : null}
                    {charge.restored ? (
                      <Badge variant="success">Restored</Badge>
                    ) : (
                      <Button variant="outline" size="sm" disabled={busy !== null} onClick={() => void restore(charge)}>
                        Restore credits
                      </Button>
                    )}
                  </li>
                ))}
              </ul>
            </section>
            <section className="space-y-2">
              <h4 className="font-semibold">Early letters with no sign-off ({audit.unfinishedLetters.length})</h4>
              <ul className="space-y-1">
                {audit.unfinishedLetters.map((letter) => (
                  <li key={letter.submissionId} className="break-all">
                    {letter.email ?? letter.userId}: {day(letter.submittedAt)}, {Math.round(letter.timeSpentSeconds / 60)} min, {letter.wordCount} words, {letter.status}
                  </li>
                ))}
              </ul>
            </section>
          </>
        ) : null}
      </CardContent>
    </Card>
  );
}
