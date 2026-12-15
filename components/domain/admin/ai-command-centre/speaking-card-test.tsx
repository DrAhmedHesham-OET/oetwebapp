'use client';

import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { useAuth } from '@/contexts/auth-context';
import { saveBlob } from '@/lib/api/aicc-library';
import { playBase64Audio, speakingApi, type SpCardTestBody, type SpDoc } from '@/lib/api/aicc-speaking';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useIsSuperAdmin, usd } from './shared';
import { LiveTestPending, TraceTable, Transcript } from './speaking-shared';

const TESTABLE = new Set(['pass', 'pass_with_minor_findings', 'approved', 'staged', 'published', 'unpublished']);

const clock = (s: number) => `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;

/** The exam-style countdowns of a text test, counted from when it started: preparation first, then speaking. Information only: nothing stops at zero. */
function ExamClock({ startedAt, prepSeconds, speakSeconds }: { startedAt: string; prepSeconds: number; speakSeconds: number }) {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, []);
  const started = Date.parse(startedAt);
  const elapsed = Number.isFinite(started) ? Math.max(0, Math.round((now - started) / 1000)) : 0;
  const prepLeft = Math.max(0, prepSeconds - elapsed);
  const speakLeft = Math.max(0, Math.min(speakSeconds, prepSeconds + speakSeconds - elapsed));
  return (
    <div className="flex flex-wrap items-center gap-2">
      <Badge variant={prepLeft > 0 ? 'warning' : 'muted'}>preparation time left {clock(prepLeft)}</Badge>
      <Badge variant={prepLeft === 0 && speakLeft <= 60 ? 'warning' : 'muted'}>speaking time left {clock(speakLeft)}</Badge>
      <span className="text-xs text-admin-fg-muted">
        {prepLeft === 0 && speakLeft === 0 ? 'The exam time is up. ' : ''}For information only: the text test does not stop at zero.
      </span>
    </div>
  );
}

/** Saves the conversation as a plain text file, built in the page from the turns already loaded (no server call). */
function downloadTranscript(doc: SpDoc<SpCardTestBody>) {
  const head = [
    `Card test ${doc.id}`,
    `Version ${doc.body.versionId} (content ${doc.body.contentHash.slice(0, 12)})`,
    `Tester: ${doc.body.testerName}`,
    `Started: ${doc.body.startedAt}`,
    `Status: ${(doc.status ?? 'unknown').replace(/_/g, ' ')}`,
    '',
  ];
  const lines = doc.body.turns.map((t) => `${t.n}. ${t.speaker === 'candidate' ? 'Candidate' : 'Patient'}: ${t.text}`);
  saveBlob(new Blob([[...head, ...lines].join('\r\n')], { type: 'text/plain;charset=utf-8' }), `card-test-${doc.id}.txt`);
}

/** Possible early disclosures the software could not prove. They are shown for a human to judge and never fail a test. */
function Advisories({ items }: { items: string[] | null | undefined }) {
  if (!items || items.length === 0) return null;
  return (
    <Notice tone="info">
      <span className="font-medium">For your judgement (does not fail the test):</span>
      {items.map((a, k) => (
        <span key={k} className="block text-xs">
          {a}
        </span>
      ))}
    </Notice>
  );
}

/** Test this card (AT-S4). A TEXT test: you play the candidate against the patient the scenario describes, with the hidden-fact trace updating after each line.
 *  A passing test of the exact version is required to publish. The real-audio live test is not built (see the notice). */
export default function SpeakingCardTest({
  versionId,
  versionStatus,
  ownerReviewed = false,
  maxTurns,
  canEdit,
}: {
  versionId: string;
  versionStatus: string;
  ownerReviewed?: boolean;
  maxTurns: number;
  canEdit: boolean;
}) {
  const list = useAccData(() => speakingApi.cardTests(versionId), versionId);
  const [live, setLive] = useState<SpDoc<SpCardTestBody> | null>(null);
  const [viewId, setViewId] = useState<string | null>(null);
  const [line, setLine] = useState('');
  const [passed, setPassed] = useState(true);
  const [notes, setNotes] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const audio = useRef<HTMLAudioElement | null>(null);
  const { user } = useAuth();
  const isSuperAdmin = useIsSuperAdmin();

  const items: Array<SpDoc<SpCardTestBody>> = list.data?.items ?? [];
  // Only your own unfinished test can be continued or discarded and restarted here (the server enforces the same). `live` always came back from your own call.
  const inProgress =
    live && live.body.versionId === versionId && live.status === 'in_progress'
      ? live
      : items.find((d) => d.status === 'in_progress' && !!user?.userId && d.createdBy === user.userId) ?? null;
  const prepSeconds = list.data?.prepSeconds ?? 180;
  const speakSeconds = list.data?.speakSeconds ?? 300;
  const viewing = viewId ? items.find((d) => d.id === viewId) ?? null : null;
  const turnsUsed = inProgress ? inProgress.body.turns.filter((t) => t.speaker === 'candidate').length : 0;
  const testable = TESTABLE.has(versionStatus) || ownerReviewed;

  async function run(fn: () => Promise<unknown>) {
    setBusy(true);
    setMessage(null);
    try {
      await fn();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const start = () =>
    run(async () => {
      const doc = await speakingApi.startCardTest(versionId);
      setLive(doc);
      list.reload();
    });

  const send = (e: FormEvent) => {
    e.preventDefault();
    if (!inProgress || line.trim().length === 0) return;
    const text = line.trim();
    void run(async () => {
      const doc = await speakingApi.cardTestTurn(inProgress.id, text);
      setLive(doc);
      setLine('');
    });
  };

  const finish = () => {
    if (!inProgress) return;
    void run(async () => {
      const doc = await speakingApi.finishCardTest(inProgress.id, passed, notes.trim() || undefined);
      setLive(doc);
      setNotes('');
      const advisory = doc.body.advisories?.length ? ` For your judgement (not a failure): ${doc.body.advisories.join(' ')}` : '';
      setMessage({
        tone: doc.status === 'passed' ? 'ok' : 'error',
        text:
          doc.status === 'passed'
            ? `The card test passed. This exact version can now be published (voice licence permitting).${advisory}`
            : `The card test is recorded as failed. ${doc.body.blockers.join(' ')}${advisory}`,
      });
      list.reload();
    });
  };

  /** Discard and restart: the unfinished test is closed as abandoned (kept on record, never a pass or a fail) and a fresh one starts on this version. */
  const discard = () => {
    if (!inProgress) return;
    void run(async () => {
      setLive(await speakingApi.abandonCardTest(inProgress.id));
      setLine('');
      setNotes('');
      list.reload();
      setLive(await speakingApi.startCardTest(versionId));
      list.reload();
    });
  };

  /** Super Admin only: closes someone else's unfinished test as abandoned (no restart, nothing is started in their name). */
  const discardOther = (doc: SpDoc<SpCardTestBody>) =>
    void run(async () => {
      await speakingApi.abandonCardTest(doc.id);
      list.reload();
    });

  const hear = () =>
    run(async () => {
      audio.current?.pause();
      const clip = await speakingApi.openingPreview(versionId);
      audio.current = playBase64Audio(clip);
    });

  return (
    <Card>
      <CardHeader>
        <CardTitle>Test this card</CardTitle>
        <CardDescription>
          Play the candidate against the patient this exact version describes. The patient is composed from the scenario by this module (the live runtime is not called), every turn is a
          paid call on the Speaking Factory bundle&apos;s model, and a clear premature disclosure (one that no question or reassurance could have earned), coaching, a missed trigger or
          too short a conversation cannot be passed. A possible early disclosure the software cannot prove is shown for your judgement and does not fail the test: any equivalent
          question may unlock a fact.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <LiveTestPending />
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {list.error ? <Notice tone="error">{list.error}</Notice> : null}

        <div className="flex flex-wrap items-center gap-2">
          <Button variant="outline" size="sm" disabled={busy} onClick={() => void hear()}>
            Hear the opening line
          </Button>
          <span className="text-xs text-admin-fg-muted">Needs an ElevenLabs voice on the assigned preset; the live OpenAI and Gemini voices can only be heard in a live session.</span>
        </div>

        {!inProgress ? (
          <div className="space-y-1">
            {!testable ? (
              <p className="text-xs text-admin-fg-muted">Only a reviewed version can be tested; this one is {versionStatus.replace(/_/g, ' ')}. Run the review first, or mark it Owner reviewed above once its automatic checks pass.</p>
            ) : null}
            {canEdit ? (
              <Button disabled={busy || !testable} onClick={() => void start()}>
                Start a text test
              </Button>
            ) : (
              <p className="text-xs text-admin-fg-muted">Testing needs the Content Editor role.</p>
            )}
          </div>
        ) : (
          <div className="space-y-3">
            <div className="flex flex-wrap items-center gap-2">
              <StatusBadge status={inProgress.status} />
              <span className="text-xs text-admin-fg-muted">
                turn {turnsUsed} of at most {maxTurns} / spent {usd(inProgress.body.costUsd)}
              </span>
            </div>
            <ExamClock startedAt={inProgress.body.startedAt} prepSeconds={prepSeconds} speakSeconds={speakSeconds} />
            <Transcript turns={inProgress.body.turns} />
            <form onSubmit={send} className="flex flex-wrap items-start gap-2">
              <label className="min-w-[16rem] flex-1 text-xs font-medium text-admin-fg-muted">
                What the candidate says
                <textarea className={`${fieldClass} mt-1`} rows={2} value={line} maxLength={1000} onChange={(e) => setLine(e.target.value)} disabled={busy || turnsUsed >= maxTurns} />
              </label>
              <Button type="submit" disabled={busy || line.trim().length === 0 || turnsUsed >= maxTurns}>
                Send
              </Button>
            </form>
            <h4 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Disclosure trace so far</h4>
            <TraceTable rows={inProgress.body.trace} facts={inProgress.body.facts} coachingTurns={inProgress.body.coachingTurns} />
            <div className="space-y-2 border-t border-admin-border pt-3">
              <p className="text-xs font-medium text-admin-fg-muted">Finish the test</p>
              <div className="flex flex-wrap items-center gap-4 text-xs">
                <label className="flex items-center gap-1">
                  <input type="radio" name="sp-test-result" checked={passed} onChange={() => setPassed(true)} /> I judge it a pass
                </label>
                <label className="flex items-center gap-1">
                  <input type="radio" name="sp-test-result" checked={!passed} onChange={() => setPassed(false)} /> I judge it a fail
                </label>
              </div>
              <label className="block text-xs font-medium text-admin-fg-muted">
                Notes (what you saw)
                <textarea className={`${fieldClass} mt-1`} rows={2} value={notes} maxLength={1000} onChange={(e) => setNotes(e.target.value)} />
              </label>
              <div className="flex flex-wrap gap-2">
                <Button disabled={busy} onClick={finish}>
                  Finish the test
                </Button>
                <Button variant="outline" disabled={busy || inProgress.body.turns.length === 0} onClick={() => downloadTranscript(inProgress)}>
                  Download transcript
                </Button>
                <Button variant="outline" disabled={busy} onClick={discard}>
                  Discard and restart
                </Button>
              </div>
              <p className="text-xs text-admin-fg-muted">Discard and restart closes this test without a verdict (it stays on record as abandoned) and starts a new one.</p>
            </div>
          </div>
        )}

        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Started</th>
                <th className={thClass}>Tester</th>
                <th className={thClass}>Result</th>
                <th className={thClass}>Turns</th>
                <th className={thClass}>Blockers</th>
                <th className={thClass} />
              </tr>
            </thead>
            <tbody>
              {items.map((d) => (
                <tr key={d.id}>
                  <td className={tdClass}>{formatTime(d.body.startedAt)}</td>
                  <td className={tdClass}>{d.body.testerName}</td>
                  <td className={tdClass}>
                    <StatusBadge status={d.status} />
                  </td>
                  <td className={tdClass}>{d.body.turns.filter((t) => t.speaker === 'candidate').length}</td>
                  <td className={tdClass}>
                    {d.body.blockers.length === 0 ? <span className="text-admin-fg-muted">None</span> : d.body.blockers.map((b, k) => <span key={k} className="block text-xs">{b}</span>)}
                  </td>
                  <td className={tdClass}>
                    <div className="flex flex-wrap gap-1">
                      <Button variant="outline" size="sm" onClick={() => setViewId(d.id === viewId ? null : d.id)}>
                        {d.id === viewId ? 'Hide' : 'Open'}
                      </Button>
                      {d.status === 'in_progress' && d.id !== inProgress?.id && isSuperAdmin ? (
                        <Button variant="outline" size="sm" disabled={busy} onClick={() => discardOther(d)}>
                          Discard (Super Admin)
                        </Button>
                      ) : null}
                    </div>
                    {d.status === 'in_progress' && d.id !== inProgress?.id && !isSuperAdmin ? (
                      <span className="block text-xs text-admin-fg-muted">Someone else&apos;s unfinished test: only they or a Super Admin can discard it.</span>
                    ) : null}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!list.loading && items.length === 0 ? <p className="py-3 text-admin-fg-muted">No card test yet.</p> : null}
        </div>

        {viewing ? (
          <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
            <div className="flex flex-wrap items-center gap-2">
              <StatusBadge status={viewing.status} />
              {viewing.body.adminSaysPass === false ? <Badge variant="muted">the tester judged it a fail</Badge> : null}
              <span className="text-xs text-admin-fg-muted">content {viewing.body.contentHash.slice(0, 12)}</span>
              <Button variant="outline" size="sm" disabled={viewing.body.turns.length === 0} onClick={() => downloadTranscript(viewing)}>
                Download transcript
              </Button>
            </div>
            {viewing.body.notes ? <p className="text-xs text-admin-fg-muted">Notes: {viewing.body.notes}</p> : null}
            <Advisories items={viewing.body.advisories} />
            <Transcript turns={viewing.body.turns} />
            <TraceTable rows={viewing.body.trace} facts={viewing.body.facts} coachingTurns={viewing.body.coachingTurns} />
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
