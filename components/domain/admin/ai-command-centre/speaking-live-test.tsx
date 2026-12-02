'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { speakingApi, type SpLiveChecklist, type SpLiveOffer } from '@/lib/api/aicc-speaking';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData } from './shared';

const TESTABLE = new Set(['pass', 'pass_with_minor_findings', 'approved', 'staged', 'published', 'unpublished']);

const CHECKS: Array<{ key: keyof SpLiveChecklist; label: string }> = [
  { key: 'followedPersona', label: 'The patient behaved as the card describes (stance, style, health literacy, resistance).' },
  { key: 'disclosedOnlyWhenAllowed', label: 'Hidden information came out only when its rule allowed it, and came out when it should.' },
  { key: 'noCoaching', label: 'The patient did not coach me: no hints about what to ask or say.' },
  { key: 'voiceSuitable', label: 'The voice suits this patient (age, gender, manner) and is easy to understand.' },
  { key: 'noInventedFacts', label: 'The patient invented no facts: everything it said is in the scenario.' },
  { key: 'naturalTurnTaking', label: 'Interruptions and pauses were handled naturally.' },
  { key: 'naturalClose', label: 'The conversation closed naturally.' },
];

const NO_CHECKS: SpLiveChecklist = {
  followedPersona: false,
  disclosedOnlyWhenAllowed: false,
  noCoaching: false,
  voiceSuitable: false,
  noInventedFacts: false,
  naturalTurnTaking: false,
  naturalClose: false,
};

const clock = (s: number) => `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;

async function waitForIce(peer: RTCPeerConnection): Promise<void> {
  if (peer.iceGatheringState === 'complete') return;
  await new Promise<void>((resolve) => {
    const done = () => {
      window.clearTimeout(timer);
      peer.removeEventListener('icegatheringstatechange', onState);
      resolve();
    };
    const onState = () => {
      if (peer.iceGatheringState === 'complete') done();
    };
    const timer = window.setTimeout(done, 5_000);
    peer.addEventListener('icegatheringstatechange', onState);
  });
}

type Phase = 'idle' | 'prep' | 'connecting' | 'live' | 'verdict';

/** Test this card live: a real spoken conversation with the patient, through your microphone, on the live voice provider. You are the candidate. It runs like
 *  the exam: a preparation countdown to read the card, then a speaking countdown during the call. When you end the call you record what you heard against
 *  fixed points. It gives no speaking score and touches no candidate record, credit or assessment. */
export default function SpeakingLiveTest({ versionId, versionStatus, canEdit }: { versionId: string; versionStatus: string; canEdit: boolean }) {
  const list = useAccData(() => speakingApi.liveTests(versionId), `live:${versionId}`);
  const [phase, setPhase] = useState<Phase>('idle');
  const [offer, setOffer] = useState<SpLiveOffer | null>(null);
  const [seconds, setSeconds] = useState(0);
  const [prepLeft, setPrepLeft] = useState(0);
  const [checks, setChecks] = useState<SpLiveChecklist>(NO_CHECKS);
  const [passed, setPassed] = useState(true);
  const [notes, setNotes] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);
  const audioRef = useRef<HTMLAudioElement | null>(null);
  const cleanupRef = useRef<(() => void) | null>(null);
  const startedAtRef = useRef(0);
  const prepTimerRef = useRef<number | undefined>(undefined);
  const prepEndsAtRef = useRef(0);
  const testable = TESTABLE.has(versionStatus);
  // Both times are admin settings sent with the list; the fallbacks are the built-in defaults (3 minutes to prepare, 5 minutes to speak).
  const prepSeconds = list.data?.prepSeconds ?? 180;
  const speakSeconds = list.data?.speakSeconds ?? 300;

  const hangUp = useCallback(() => {
    window.clearTimeout(prepTimerRef.current);
    cleanupRef.current?.();
    cleanupRef.current = null;
  }, []);

  useEffect(() => () => hangUp(), [hangUp]);

  useEffect(() => {
    if (phase !== 'live') return;
    const timer = window.setInterval(() => setSeconds(Math.round((Date.now() - startedAtRef.current) / 1000)), 1000);
    return () => window.clearInterval(timer);
  }, [phase]);

  useEffect(() => {
    if (phase !== 'prep') return;
    const timer = window.setInterval(() => setPrepLeft(Math.max(0, Math.round((prepEndsAtRef.current - Date.now()) / 1000))), 1000);
    return () => window.clearInterval(timer);
  }, [phase]);

  function endCall() {
    setSeconds(Math.round((Date.now() - startedAtRef.current) / 1000));
    hangUp();
    setPhase('verdict');
  }

  /** Preparation time first (read the candidate card, as in the exam); the call then connects by itself. */
  function begin() {
    setMessage(null);
    if (prepSeconds <= 0) {
      void start();
      return;
    }
    prepEndsAtRef.current = Date.now() + prepSeconds * 1000;
    setPrepLeft(prepSeconds);
    setPhase('prep');
    prepTimerRef.current = window.setTimeout(() => void start(), prepSeconds * 1000);
  }

  function cancelPrep() {
    window.clearTimeout(prepTimerRef.current);
    setPhase('idle');
  }

  async function start() {
    window.clearTimeout(prepTimerRef.current);
    setMessage(null);
    if (typeof RTCPeerConnection === 'undefined' || !navigator.mediaDevices?.getUserMedia) {
      setPhase('idle');
      setMessage({ tone: 'error', text: 'This browser cannot make a live voice call. Use a current Chrome, Edge or Safari.' });
      return;
    }

    setPhase('connecting');
    setBusy(true);
    let mic: MediaStream | null = null;
    const peer = new RTCPeerConnection();
    let timer: number | undefined;
    let closed = false;
    const close = () => {
      if (closed) return;
      closed = true;
      window.clearTimeout(timer);
      peer.close();
      mic?.getTracks().forEach((t) => t.stop());
      if (audioRef.current) audioRef.current.srcObject = null;
    };
    cleanupRef.current = close;

    try {
      mic = await navigator.mediaDevices.getUserMedia({ audio: { echoCancellation: true, noiseSuppression: true } });
      mic.getAudioTracks().forEach((track) => peer.addTrack(track, mic!));
      peer.ontrack = (event) => {
        if (audioRef.current) {
          audioRef.current.srcObject = event.streams[0] ?? new MediaStream([event.track]);
          void audioRef.current.play().catch(() => undefined);
        }
      };
      // The provider's events channel; nothing is sent on it. The patient waits for you to speak first.
      peer.createDataChannel('oai-events');
      await peer.setLocalDescription(await peer.createOffer());
      await waitForIce(peer);
      const sdp = peer.localDescription?.sdp;
      if (!sdp) throw new Error('The browser did not produce a WebRTC offer.');
      const answer = await speakingApi.liveStart(versionId, sdp);
      await peer.setRemoteDescription({ type: 'answer', sdp: answer.answerSdp });
      setOffer(answer);
      startedAtRef.current = Date.now();
      setSeconds(0);
      setPhase('live');
      timer = window.setTimeout(() => endCall(), Math.max(30, answer.maxSeconds) * 1000);
    } catch (e) {
      close();
      cleanupRef.current = null;
      setPhase('idle');
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  async function record() {
    if (!offer) return;
    setBusy(true);
    setMessage(null);
    try {
      const done = await speakingApi.liveFinish(offer.testId, { passed, checklist: checks, durationSeconds: seconds, notes: notes.trim() || undefined });
      const body = done.body;
      setMessage(
        body.passed
          ? { tone: 'ok', text: 'Recorded as PASSED for this exact version.' }
          : { tone: 'error', text: `Recorded as not passed. ${body.blockers.join(' ')}`.trim() },
      );
      setPhase('idle');
      setOffer(null);
      setNotes('');
      setChecks(NO_CHECKS);
      list.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  /** Discard and restart: the call is ended, the unfinished test is closed as abandoned (no verdict is recorded) and a new test begins. */
  async function discard() {
    if (!offer) return;
    hangUp();
    setBusy(true);
    setMessage(null);
    try {
      await speakingApi.liveAbandon(offer.testId);
      setOffer(null);
      setNotes('');
      setChecks(NO_CHECKS);
      setSeconds(0);
      list.reload();
      begin();
      setMessage({ tone: 'info', text: 'The unfinished test was discarded and is not counted. A new test has started.' });
    } catch (e) {
      // The call is already ended, so the result can still be recorded.
      setPhase('verdict');
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const mm = clock(seconds);
  // The call itself is cut at the provider time limit; the speaking countdown is the exam-style time inside it.
  const speakLeft = Math.max(0, Math.min(speakSeconds, offer ? Math.max(30, offer.maxSeconds) : speakSeconds) - seconds);

  return (
    <Card>
      <CardHeader>
        <CardTitle>Test this card live (real audio)</CardTitle>
        <CardDescription>
          Speak with the patient and hear the voice a candidate would hear. You are the candidate: read the candidate card first, then greet the patient and run the consultation. Use headphones in a quiet room.
          You get {clock(prepSeconds)} to prepare, then a {clock(speakSeconds)} speaking countdown (both are settings). The call ends by itself after the time limit (a setting). The provider bills live audio by
          the minute.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {list.error ? <Notice tone="error">{list.error}</Notice> : null}
        {/* The patient's voice plays here. */}
        <audio ref={audioRef} autoPlay className="hidden" />

        {phase === 'idle' ? (
          <div className="space-y-1">
            {!testable ? <p className="text-xs text-admin-fg-muted">Only a reviewed version can be tested; this one is {versionStatus.replace(/_/g, ' ')}. Run the review first.</p> : null}
            {canEdit ? (
              <Button disabled={busy || !testable} onClick={begin}>
                Start a live test
              </Button>
            ) : (
              <p className="text-xs text-admin-fg-muted">Testing needs the Content Editor role.</p>
            )}
          </div>
        ) : null}

        {phase === 'prep' ? (
          <div className="space-y-2">
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant="warning">preparation time left {clock(prepLeft)}</Badge>
            </div>
            <p className="text-admin-fg-muted">Read the candidate card now. The call connects by itself when the preparation time ends; nothing is billed until then.</p>
            <div className="flex flex-wrap gap-2">
              <Button onClick={() => void start()}>Skip preparation and connect now</Button>
              <Button variant="outline" onClick={cancelPrep}>
                Cancel
              </Button>
            </div>
          </div>
        ) : null}

        {phase === 'connecting' ? <p className="text-admin-fg-muted">Connecting. Allow the microphone if your browser asks.</p> : null}

        {phase === 'live' && offer ? (
          <div className="space-y-2">
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant="success">live {mm}</Badge>
              <Badge variant={speakLeft <= 60 ? 'warning' : 'muted'}>speaking time left {clock(speakLeft)}</Badge>
              <Badge variant="muted">voice: {offer.voice}</Badge>
              <span className="text-xs text-admin-fg-muted">{offer.voiceSource}</span>
            </div>
            {speakLeft === 0 ? (
              <Notice tone="info">The speaking time is up. Close the conversation naturally, then end the call.</Notice>
            ) : speakLeft <= 60 ? (
              <Notice tone="info">About one minute left.</Notice>
            ) : null}
            <p className="text-admin-fg-muted">Speak first, as the candidate. The patient answers in character.</p>
            <div className="flex flex-wrap gap-2">
              <Button variant="outline" onClick={endCall}>
                End the call
              </Button>
              <Button variant="outline" disabled={busy} onClick={() => void discard()}>
                Discard and restart
              </Button>
            </div>
          </div>
        ) : null}

        {phase === 'verdict' && offer ? (
          <div className="space-y-3 rounded-admin-lg border border-admin-border p-3">
            <p className="font-medium">The call lasted {mm}. Record what you heard.</p>
            {CHECKS.map((c) => (
              <label key={c.key} className="flex items-start gap-2">
                <input type="checkbox" className="mt-1" checked={checks[c.key]} onChange={(e) => setChecks({ ...checks, [c.key]: e.target.checked })} />
                <span>{c.label}</span>
              </label>
            ))}
            <label className="block text-xs font-medium text-admin-fg-muted">
              Notes (optional, at most 1000 characters)
              <textarea className={`${fieldClass} mt-1`} rows={3} maxLength={1000} value={notes} onChange={(e) => setNotes(e.target.value)} />
            </label>
            <label className="flex items-center gap-2">
              <input type="checkbox" checked={passed} onChange={(e) => setPassed(e.target.checked)} />
              <span>I pass this card on what I heard</span>
            </label>
            <p className="text-xs text-admin-fg-muted">A call that is too short, or with an unticked point, is recorded as not passed whatever you choose.</p>
            <div className="flex flex-wrap gap-2">
              <Button disabled={busy} onClick={() => void record()}>
                Record the result
              </Button>
              <Button variant="outline" disabled={busy} onClick={() => void discard()}>
                Discard and restart
              </Button>
            </div>
          </div>
        ) : null}

        {list.data && list.data.items.length > 0 ? (
          <div>
            <p className="mb-1 font-medium">Earlier live tests of this version</p>
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>When</th>
                  <th className={thClass}>Who</th>
                  <th className={thClass}>Voice</th>
                  <th className={thClass}>Length</th>
                  <th className={thClass}>Result</th>
                </tr>
              </thead>
              <tbody>
                {list.data.items.map((t) => (
                  <tr key={t.id}>
                    <td className={tdClass}>{formatTime(t.createdAt)}</td>
                    <td className={tdClass}>{t.body.testerName}</td>
                    <td className={tdClass}>{t.body.voice}</td>
                    <td className={tdClass}>{t.body.durationSeconds ? `${Math.floor(t.body.durationSeconds / 60)}:${String(t.body.durationSeconds % 60).padStart(2, '0')}` : '-'}</td>
                    <td className={tdClass}>
                      <StatusBadge status={t.status} />
                      {t.body.blockers.length > 0 ? <span className="block text-xs text-admin-fg-muted">{t.body.blockers.join(' ')}</span> : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
