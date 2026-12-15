'use client';

import { useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Checkbox } from '@/components/admin/ui/checkbox';
import { Input } from '@/components/admin/ui/input';
import {
  listSpeakingReassessmentCandidates,
  reassessSpeakingSession,
  type SpeakingReassessmentCandidate,
  type SpeakingReassessmentResult,
} from '@/lib/api/speaking-reassessment';

/**
 * Speaking hub panel: opt-in re-grade of old single-card Speaking attempts with the current grader (owner handover 19 Nov 2026).
 * The server adds a NEW assessment labelled "reassessed" for each selected session, keeps the old one, charges nothing and audits it.
 * One session at a time, so a slow grade never blocks the next one and a failure never touches the others.
 */
export function SpeakingReassessmentPanel() {
  const [candidates, setCandidates] = useState<SpeakingReassessmentCandidate[] | null>(null);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [reason, setReason] = useState('');
  const [loading, setLoading] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [running, setRunning] = useState(false);
  const [results, setResults] = useState<SpeakingReassessmentResult[]>([]);
  const [error, setError] = useState<string | null>(null);

  async function load() {
    setLoading(true);
    setError(null);
    setConfirming(false);
    try {
      setCandidates(await listSpeakingReassessmentCandidates(50));
      setSelected(new Set());
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setLoading(false);
    }
  }

  function toggle(sessionId: string, on: boolean) {
    setConfirming(false);
    setSelected((prev) => {
      const next = new Set(prev);
      if (on) next.add(sessionId);
      else next.delete(sessionId);
      return next;
    });
  }

  async function run() {
    setRunning(true);
    setConfirming(false);
    setResults([]);
    setError(null);
    const collected: SpeakingReassessmentResult[] = [];
    for (const sessionId of Array.from(selected)) {
      try {
        collected.push(await reassessSpeakingSession(sessionId, reason.trim()));
      } catch (e) {
        collected.push({ sessionId, ok: false, newAssessmentId: null, previousScore: null, newScore: null, message: (e as Error).message });
      }
      setResults([...collected]);
    }
    setRunning(false);
    await load();
  }

  const canRun = selected.size > 0 && reason.trim().length > 0 && !running;

  return (
    <Card>
      <CardHeader>
        <CardTitle>Re-grade old Speaking attempts</CardTitle>
        <CardDescription>
          Opt-in and admin-controlled. Each selected attempt is graded again with the current grader on the same transcript and the same stored
          audio judgement, and a new result is added with a clear &quot;reassessed&quot; label. The old result is kept, nothing is rewritten
          silently, the candidate is not charged, and every re-grade is audited. Attempts whose stored feedback claims one of the reported
          false findings are listed first. Full Mock and Simulation v1.1 grades are not re-graded here.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <Button variant="outline" size="sm" disabled={loading || running} onClick={() => void load()}>
          <RefreshCw className="h-4 w-4" aria-hidden="true" />
          {loading ? 'Loading...' : 'Load recent grades'}
        </Button>
        {error ? <p className="text-admin-fg-muted">Could not complete: {error}</p> : null}
        {candidates ? (
          candidates.length === 0 ? (
            <p className="text-admin-fg-muted">No single-card Speaking grades found.</p>
          ) : (
            <div className="space-y-3">
              <ul className="space-y-1">
                {candidates.map((c) => (
                  <li key={c.assessmentId} className="flex flex-wrap items-center gap-2">
                    <Checkbox
                      checked={selected.has(c.sessionId)}
                      disabled={c.current || running}
                      onCheckedChange={(value) => toggle(c.sessionId, value === true)}
                      label={`${c.sessionId} - ${new Date(c.generatedAt).toLocaleString()} - ${c.reportedScore}/500 - ${c.graderVersion}`}
                    />
                    {c.unsupportedClaims > 0 ? (
                      <Badge variant="danger">{c.unsupportedClaims} unsupported claim{c.unsupportedClaims === 1 ? '' : 's'}</Badge>
                    ) : null}
                    {c.reassessed ? <Badge variant="info">Reassessed</Badge> : null}
                    {c.current ? <Badge variant="success">Current version</Badge> : null}
                  </li>
                ))}
              </ul>
              <Input
                label="Reason (kept in the audit record)"
                value={reason}
                onChange={(e) => {
                  setReason(e.target.value);
                  setConfirming(false);
                }}
                disabled={running}
              />
              {confirming ? (
                <div className="flex flex-wrap items-center gap-2">
                  <Button size="sm" disabled={!canRun} onClick={() => void run()}>
                    {`Confirm: re-grade ${selected.size} attempt${selected.size === 1 ? '' : 's'}`}
                  </Button>
                  <Button variant="outline" size="sm" onClick={() => setConfirming(false)}>Cancel</Button>
                </div>
              ) : (
                <Button size="sm" disabled={!canRun} onClick={() => setConfirming(true)}>
                  {running ? 'Re-grading...' : `Re-grade selected (${selected.size})`}
                </Button>
              )}
            </div>
          )
        ) : null}
        {results.length > 0 ? (
          <ul className="space-y-1">
            {results.map((r) => (
              <li key={r.sessionId} className="flex flex-wrap items-start gap-2">
                {r.ok ? <Badge variant="success">Done</Badge> : <Badge variant="danger">Not done</Badge>}
                <span className="min-w-0 flex-1 text-admin-fg-default">
                  {r.sessionId}
                  <span className="text-admin-fg-muted">
                    {r.ok ? ` (${r.previousScore ?? 'not scored'} to ${r.newScore ?? 'not scored'} of 500)` : ` (${r.message ?? 'failed'})`}
                  </span>
                </span>
              </li>
            ))}
          </ul>
        ) : null}
      </CardContent>
    </Card>
  );
}
