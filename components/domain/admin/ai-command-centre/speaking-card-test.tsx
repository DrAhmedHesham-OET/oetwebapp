'use client';

import { useRef, useState, type FormEvent } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { playBase64Audio, speakingApi, type SpCardTestBody, type SpDoc } from '@/lib/api/aicc-speaking';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, usd } from './shared';
import { LiveTestPending, TraceTable, Transcript } from './speaking-shared';

const TESTABLE = new Set(['pass', 'pass_with_minor_findings', 'approved', 'staged', 'published', 'unpublished']);

/** Test this card (AT-S4). A TEXT test: you play the candidate against the patient the scenario describes, with the hidden-fact trace updating after each line.
 *  A passing test of the exact version is required to publish. The real-audio live test is not built (see the notice). */
export default function SpeakingCardTest({
  versionId,
  versionStatus,
  maxTurns,
  canEdit,
}: {
  versionId: string;
  versionStatus: string;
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

  const items: Array<SpDoc<SpCardTestBody>> = list.data?.items ?? [];
  const inProgress = live && live.body.versionId === versionId && live.status === 'in_progress' ? live : items.find((d) => d.status === 'in_progress') ?? null;
  const viewing = viewId ? items.find((d) => d.id === viewId) ?? null : null;
  const turnsUsed = inProgress ? inProgress.body.turns.filter((t) => t.speaker === 'candidate').length : 0;
  const testable = TESTABLE.has(versionStatus);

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
      setMessage({
        tone: doc.status === 'passed' ? 'ok' : 'error',
        text: doc.status === 'passed' ? 'The card test passed. This exact version can now be published (voice licence permitting).' : `The card test is recorded as failed. ${doc.body.blockers.join(' ')}`,
      });
      list.reload();
    });
  };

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
          paid call on the Speaking Factory bundle&apos;s model, and a premature disclosure, coaching, a missed trigger or too short a conversation cannot be passed.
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
              <p className="text-xs text-admin-fg-muted">Only a reviewed version can be tested; this one is {versionStatus.replace(/_/g, ' ')}. Run the review first.</p>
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
              <Button disabled={busy} onClick={finish}>
                Finish the test
              </Button>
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
                    {d.body.blockers.length === 0 ? <span className="text-admin-fg-muted">-</span> : d.body.blockers.map((b, k) => <span key={k} className="block text-xs">{b}</span>)}
                  </td>
                  <td className={tdClass}>
                    <Button variant="outline" size="sm" onClick={() => setViewId(d.id === viewId ? null : d.id)}>
                      {d.id === viewId ? 'Hide' : 'Open'}
                    </Button>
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
            </div>
            {viewing.body.notes ? <p className="text-xs text-admin-fg-muted">Notes: {viewing.body.notes}</p> : null}
            <Transcript turns={viewing.body.turns} />
            <TraceTable rows={viewing.body.trace} facts={viewing.body.facts} coachingTurns={viewing.body.coachingTurns} />
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
