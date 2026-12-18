'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { saveBlob } from '@/lib/api/aicc-library';
import {
  speakingApi, type SpDoc, type SpLiveChecklist, type SpLiveOffer, type SpLiveProfile, type SpLiveTestBody, type SpLiveTurn,
} from '@/lib/api/aicc-speaking';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData } from './shared';
import SpeakingMicCoverage from './speaking-mic-coverage';

const TESTABLE = new Set(['pass', 'pass_with_minor_findings', 'approved', 'staged', 'published', 'unpublished']);

// `longOnly`: a short audio check does not ask it (the text card test proves disclosure; the long check proves the close).
const CHECKS: Array<{ key: keyof SpLiveChecklist; label: string; longOnly?: boolean }> = [
  { key: 'patientAudible', label: "I heard every patient reply clearly." },
  { key: 'followedPersona', label: 'The patient behaved as the card describes (stance, style, health literacy, resistance).' },
  { key: 'disclosedOnlyWhenAllowed', label: 'Hidden information came out only when its rule allowed it, and came out when it should.', longOnly: true },
  { key: 'noCoaching', label: 'The patient did not coach me: no hints about what to ask or say.' },
  { key: 'voiceSuitable', label: 'The voice suits this patient (age, gender, manner) and is easy to understand.' },
  { key: 'noInventedFacts', label: 'The patient invented no facts: everything it said is in the scenario.' },
  { key: 'naturalTurnTaking', label: 'Interruptions and pauses were handled naturally.' },
  { key: 'naturalClose', label: 'The conversation closed naturally.', longOnly: true },
];

const NO_CHECKS: SpLiveChecklist = {
  followedPersona: false,
  disclosedOnlyWhenAllowed: false,
  noCoaching: false,
  voiceSuitable: false,
  noInventedFacts: false,
  naturalTurnTaking: false,
  naturalClose: false,
  patientAudible: false,
};

/** A captured line plus when the provider says it started (GPT-Live fragments carry start_ms); only speaker and text are saved. */
type LiveLine = SpLiveTurn & { startMs?: number };

const wordCount = (text: string) => text.split(/\s+/).filter(Boolean).length;

/** The server's rule (AiccSpLive.CountExchanges), shown live: a tester line of at least `minWords` words answered by a patient line of at least as many. */
function countExchanges(lines: SpLiveTurn[], minWords: number): number {
  let exchanges = 0;
  let waiting = false;
  for (const line of lines) {
    if (wordCount(line.text) < minWords) continue;
    if (line.speaker === 'tester') waiting = true;
    else if (waiting) {
      exchanges += 1;
      waiting = false;
    }
  }
  return exchanges;
}

/** GPT-Live sends exact transcript fragments (session.input_transcript.delta = the tester's microphone, session.output_transcript.delta = the patient)
 *  and no turn-complete event, so consecutive fragments of one speaker form one line. A tester fragment that started before the patient's current line
 *  (the tail of a sentence the reply overtook) joins the tester's previous line, as in the learner runtime. Returns null for any other message. */
function addLiveFragment(lines: LiveLine[], raw: unknown): LiveLine[] | null {
  if (typeof raw !== 'string') return null;
  let ev: { type?: string; delta?: unknown; start_ms?: unknown };
  try {
    ev = JSON.parse(raw) as typeof ev;
  } catch {
    return null;
  }
  const speaker = ev.type === 'session.input_transcript.delta' ? 'tester' : ev.type === 'session.output_transcript.delta' ? 'patient' : null;
  const delta = typeof ev.delta === 'string' ? ev.delta : '';
  if (!speaker || !delta) return null;
  const startMs = typeof ev.start_ms === 'number' ? ev.start_ms : undefined;
  const last = lines[lines.length - 1];
  if (last?.speaker === speaker) return [...lines.slice(0, -1), { ...last, text: last.text + delta }];
  if (speaker === 'tester' && last?.speaker === 'patient' && startMs !== undefined && last.startMs !== undefined && startMs < last.startMs) {
    for (let i = lines.length - 2; i >= 0; i -= 1) {
      if (lines[i].speaker === 'tester') {
        const copy = lines.slice();
        copy[i] = { ...copy[i], text: copy[i].text + delta };
        return copy;
      }
    }
  }
  return lines.length >= 400 ? lines : [...lines, { speaker, text: delta, startMs }];
}

const saved = (lines: LiveLine[]): SpLiveTurn[] =>
  lines.map((l) => ({ speaker: l.speaker, text: l.text.trim() })).filter((l) => l.text.length > 0);

const clock = (s: number) => `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;

/** Saves the captured lines as a plain text file, built in the page (no server call). */
function downloadLiveTranscript(turns: SpLiveTurn[], meta: { testId: string; voice: string; when: string }) {
  const head = [
    `Live card test ${meta.testId}`,
    `Voice: ${meta.voice}`,
    `Started: ${meta.when}`,
    "Captured from the voice provider's own transcription events during the call. The tester's lines appear only when the provider sends them.",
    '',
  ];
  const lines = turns.map((t, i) => `${i + 1}. ${t.speaker === 'tester' ? 'Tester (as the candidate)' : 'Patient'}: ${t.text}`);
  saveBlob(new Blob([[...head, ...lines].join('\r\n')], { type: 'text/plain;charset=utf-8' }), `live-card-test-${meta.testId}.txt`);
}

/** Reads one message of an older realtime events channel and returns the finished line it carries, if any (GPT-Live fragments: addLiveFragment). */
function lineFromEvent(raw: unknown): SpLiveTurn | null {
  if (typeof raw !== 'string') return null;
  try {
    const ev = JSON.parse(raw) as { type?: string; transcript?: unknown };
    const text = typeof ev.transcript === 'string' ? ev.transcript.trim() : '';
    if (!text) return null;
    if (ev.type === 'response.output_audio_transcript.done' || ev.type === 'response.audio_transcript.done') return { speaker: 'patient', text };
    if (ev.type === 'conversation.item.input_audio_transcription.completed') return { speaker: 'tester', text };
  } catch {
    // Not JSON: ignored.
  }
  return null;
}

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
/** How the call ended: by the tester, at the check's own length, or because the connection failed (not a normal finish). */
type EndReason = 'tester' | 'time' | 'dropped';

/** Test this card live: a real spoken conversation with the patient, through your microphone, on the live voice provider. You are the candidate. It runs like
 *  the exam: a preparation countdown to read the card, then a speaking countdown during the call. When you end the call you record what you heard against
 *  fixed points. It gives no speaking score and touches no candidate record, credit or assessment. */
export default function SpeakingLiveTest({ versionId, versionStatus, ownerReviewed = false, canEdit }: { versionId: string; versionStatus: string; ownerReviewed?: boolean; canEdit: boolean }) {
  const list = useAccData(() => speakingApi.liveTests(versionId), `live:${versionId}`);
  const [phase, setPhase] = useState<Phase>('idle');
  const [offer, setOffer] = useState<SpLiveOffer | null>(null);
  const [seconds, setSeconds] = useState(0);
  const [prepLeft, setPrepLeft] = useState(0);
  const [checks, setChecks] = useState<SpLiveChecklist>(NO_CHECKS);
  const [passed, setPassed] = useState(true);
  const [notes, setNotes] = useState('');
  const [busy, setBusy] = useState(false);
  // True while a discard request is in flight: "End the call" is disabled and `busy` stays on through the restart.
  const [discarding, setDiscarding] = useState(false);
  const [turns, setTurns] = useState<LiveLine[]>([]);
  const [profile, setProfile] = useState<SpLiveProfile>('short');
  const [endReason, setEndReason] = useState<EndReason>('tester');
  const [message, setMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);
  const audioRef = useRef<HTMLAudioElement | null>(null);
  const cleanupRef = useRef<(() => void) | null>(null);
  const startedAtRef = useRef(0);
  // First-reply time, measured here from the provider's transcript fragments: the tester's latest fragment before the patient's first fragment (an estimate of the
  // wait, since transcription adds its own delay). `replyMs` stays null when the patient's first words came before any tester fragment.
  const timingRef = useRef<{ testerAt: number; replySeen: boolean; replyMs: number | null }>({ testerAt: 0, replySeen: false, replyMs: null });
  const prepTimerRef = useRef<number | undefined>(undefined);
  const prepEndsAtRef = useRef(0);
  const testable = TESTABLE.has(versionStatus) || ownerReviewed;
  // All four are admin settings sent with the list; the fallbacks are the built-in defaults (3 minutes to prepare, 5 minutes to speak, the call ends
  // by itself 10 seconds after the speaking countdown reaches zero).
  const prepSeconds = list.data?.prepSeconds ?? 180;
  const speakSeconds = list.data?.speakSeconds ?? 300;
  const endAtTime = list.data?.endAtTime ?? true;
  const graceSeconds = list.data?.graceSeconds ?? 10;
  // The short/long check rules (owner brief 7 Dec 2026), all admin settings; the fallbacks are the built-in defaults.
  const shortSeconds = list.data?.shortSeconds ?? 45;
  const minWords = list.data?.minWordsPerTurn ?? 2;
  const minExchanges = list.data?.minExchanges ?? 2;
  const exchanges = countExchanges(turns, minWords);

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

  // `kind` is passed by the call's own timers, whose closure predates the profile state update.
  function endCall(reason: EndReason = 'tester', kind: SpLiveProfile = profile) {
    setSeconds(Math.round((Date.now() - startedAtRef.current) / 1000));
    hangUp();
    setEndReason(reason);
    setPhase('verdict');
    if (reason === 'dropped') setMessage({ tone: 'error', text: 'The connection failed, so this call did not finish normally and cannot pass.' });
    else if (reason === 'time') {
      setMessage({
        tone: 'info',
        text: kind === 'short'
          ? 'The short audio check ended by itself at its length.'
          : endAtTime
            ? `The call ended by itself ${graceSeconds} seconds after the speaking time ran out, as in the exam.`
            : 'The call ended by itself at the time limit.',
      });
    }
  }

  /** The short audio check connects at once; the long end-to-end check gives the preparation time first (read the candidate card, as in the exam). */
  function begin(kind: SpLiveProfile = profile) {
    setMessage(null);
    setProfile(kind);
    if (kind === 'short' || prepSeconds <= 0) {
      void start(kind);
      return;
    }
    prepEndsAtRef.current = Date.now() + prepSeconds * 1000;
    setPrepLeft(prepSeconds);
    setPhase('prep');
    prepTimerRef.current = window.setTimeout(() => void start(kind), prepSeconds * 1000);
  }

  function cancelPrep() {
    window.clearTimeout(prepTimerRef.current);
    setPhase('idle');
  }

  async function start(kind: SpLiveProfile = profile) {
    window.clearTimeout(prepTimerRef.current);
    setMessage(null);
    if (typeof RTCPeerConnection === 'undefined' || !navigator.mediaDevices?.getUserMedia) {
      setPhase('idle');
      setMessage({ tone: 'error', text: 'This browser cannot make a live voice call. Use a current Chrome, Edge or Safari.' });
      return;
    }

    setPhase('connecting');
    setBusy(true);
    setTurns([]);
    timingRef.current = { testerAt: 0, replySeen: false, replyMs: null };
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
      // A failed connection ends the call as not finished normally.
      peer.onconnectionstatechange = () => {
        if (!closed && peer.connectionState === 'failed') endCall('dropped', kind);
      };
      // The provider's events channel; nothing is sent on it. The patient waits for you to speak first. The provider's own transcription of both
      // sides (GPT-Live fragments, or older finished lines) is kept for the download and the record; the server counts the genuine exchanges from it.
      const events = peer.createDataChannel('oai-events');
      events.onmessage = (event) => {
        if (closed) return;
        const eventType = typeof event.data === 'string' ? /"type"\s*:\s*"([^"]+)"/.exec(event.data)?.[1] : undefined;
        const timing = timingRef.current;
        if (eventType === 'session.input_transcript.delta') timing.testerAt = Date.now();
        else if (eventType === 'session.output_transcript.delta' && !timing.replySeen) {
          timing.replySeen = true;
          if (timing.testerAt > 0) timing.replyMs = Date.now() - timing.testerAt;
        }
        setTurns((all) => {
          const merged = addLiveFragment(all, event.data);
          if (merged) return merged;
          const turn = lineFromEvent(event.data);
          return turn && all.length < 400 ? [...all, turn] : all;
        });
      };
      await peer.setLocalDescription(await peer.createOffer());
      await waitForIce(peer);
      const sdp = peer.localDescription?.sdp;
      if (!sdp) throw new Error('The browser did not produce a WebRTC offer.');
      const answer = await speakingApi.liveStart(versionId, sdp, kind);
      await peer.setRemoteDescription({ type: 'answer', sdp: answer.answerSdp });
      setOffer(answer);
      startedAtRef.current = Date.now();
      setSeconds(0);
      setPhase('live');
      // The short check ends at its own length; the long check at the speaking countdown plus the grace when that setting is on, and never later
      // than the provider time limit.
      const hardLimit = Math.max(20, answer.maxSeconds);
      const endAfter = kind === 'short' ? hardLimit : endAtTime ? Math.min(hardLimit, Math.max(1, speakSeconds + graceSeconds)) : hardLimit;
      timer = window.setTimeout(() => endCall('time', kind), endAfter * 1000);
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
      const done = await speakingApi.liveFinish(offer.testId, {
        passed,
        checklist: checks,
        durationSeconds: seconds,
        notes: notes.trim() || undefined,
        transcript: turns.length > 0 ? saved(turns) : undefined,
        endReason,
        firstReplyMs: timingRef.current.replyMs ?? undefined,
      });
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
      setTurns([]);
      list.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  /** Discard and restart: the call is ended, the unfinished test is closed as abandoned (no verdict is recorded) and a new test begins.
   *  `busy` and `discarding` are set before the call is hung up, and `busy` is released only just before the restart (which sets it again at once),
   *  so neither button can be pressed while the request is in flight. */
  async function discard() {
    if (!offer || discarding) return;
    const testId = offer.testId;
    setDiscarding(true);
    setBusy(true);
    hangUp();
    setMessage(null);
    let restart = false;
    try {
      await speakingApi.liveAbandon(testId);
      setOffer(null);
      setNotes('');
      setChecks(NO_CHECKS);
      setSeconds(0);
      setTurns([]);
      list.reload();
      restart = true;
    } catch (e) {
      // The call is already ended, so the result can still be recorded.
      setPhase('verdict');
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setDiscarding(false);
      setBusy(false);
    }
    if (restart) {
      begin();
      setMessage({ tone: 'info', text: 'The unfinished test was discarded and is not counted. A new test has started.' });
    }
  }

  const mm = clock(seconds);
  const shortLeft = Math.max(0, (offer?.maxSeconds ?? shortSeconds) - seconds);
  // The call itself is cut at the provider time limit; the speaking countdown is the exam-style time inside it.
  const speakLeft = Math.max(0, Math.min(speakSeconds, offer ? Math.max(30, offer.maxSeconds) : speakSeconds) - seconds);
  const endsIn = Math.max(0, speakSeconds + graceSeconds - seconds);
  const items: Array<SpDoc<SpLiveTestBody>> = list.data?.items ?? [];

  return (
    <Card>
      <CardHeader>
        <CardTitle>Test this card live (real audio)</CardTitle>
        <CardDescription>
          Speak with the patient and hear the voice a candidate would hear. You are the candidate: read the candidate card first, then greet the patient. Use headphones in a quiet room.
          A real-audio check of every single card is <strong>not</strong> required. Each profession needs {list.data?.cardsPerProfession ?? 2} <strong>different</strong> cards that have each passed a
          check on the current live voice route{list.data?.route ? ` (${list.data.route})` : ''}; once they have, a real-audio check is optional for every other card of that profession and never blocks its release.
          The same card twice counts once, and a model or voice-routing change needs new passes. The <strong>short audio check</strong> (about {shortSeconds} seconds, at least {list.data?.shortMinSeconds ?? 30})
          is enough for one of them: it needs {minExchanges} genuine exchanges (you speak, the patient answers aloud), your microphone reaching the provider, audible replies and a normal finish. The{' '}
          <strong>long end-to-end check</strong> ({clock(prepSeconds)} to prepare, a {clock(speakSeconds)} speaking countdown, at least {list.data?.longMinSeconds ?? 90} seconds, through a natural close)
          also counts. The text card test still proves hidden-fact disclosure. Test this card live stays available on every card whenever you want one.
          Both sides are captured from the provider&apos;s own transcription and saved with the result. The provider bills live audio by the minute.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {list.error ? <Notice tone="error">{list.error}</Notice> : null}
        <SpeakingMicCoverage refreshKey={`${list.data?.items?.length ?? 0}:${phase}`} />
        {/* The patient's voice plays here. */}
        <audio ref={audioRef} autoPlay className="hidden" />

        {phase === 'idle' ? (
          <div className="space-y-1">
            {!testable ? <p className="text-xs text-admin-fg-muted">Only a reviewed version can be tested; this one is {versionStatus.replace(/_/g, ' ')}. Run the review first, or mark it Owner reviewed above once its automatic checks pass.</p> : null}
            {canEdit ? (
              <div className="flex flex-wrap gap-2">
                <Button disabled={busy || !testable} onClick={() => begin('short')}>
                  Start the short audio check
                </Button>
                <Button variant="outline" disabled={busy || !testable} onClick={() => begin('long')}>
                  Start a long end-to-end check
                </Button>
              </div>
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
              <Button onClick={() => void start('long')}>Skip preparation and connect now</Button>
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
              {profile === 'short' ? (
                <Badge variant="muted">short audio check, ends in {clock(shortLeft)}</Badge>
              ) : (
                <Badge variant={speakLeft <= 60 ? 'warning' : 'muted'}>speaking time left {clock(speakLeft)}</Badge>
              )}
              <Badge variant={exchanges >= minExchanges ? 'success' : 'muted'}>
                genuine exchanges {exchanges} of {minExchanges}
              </Badge>
              <Badge variant="muted">voice: {offer.voice}</Badge>
              <span className="text-xs text-admin-fg-muted">{offer.voiceSource}</span>
            </div>
            {profile === 'short' ? null : speakLeft === 0 ? (
              <Notice tone="info">
                {endAtTime ? `The speaking time is up. The call ends by itself in ${endsIn} seconds.` : 'The speaking time is up. Close the conversation naturally, then end the call.'}
              </Notice>
            ) : speakLeft <= 60 ? (
              <Notice tone="info">About one minute left.</Notice>
            ) : null}
            <p className="text-admin-fg-muted">
              Speak first, as the candidate. The patient answers in character. Lines captured so far: {turns.length}.
            </p>
            <div className="flex flex-wrap gap-2">
              <Button variant="outline" disabled={discarding} onClick={() => endCall('tester')}>
                End the call
              </Button>
              <Button variant="outline" disabled={busy || discarding} onClick={() => void discard()}>
                Discard and restart
              </Button>
            </div>
            {discarding ? <p className="text-xs text-admin-fg-muted">Discarding this test; the buttons come back when a new test has started.</p> : null}
          </div>
        ) : null}

        {phase === 'verdict' && offer ? (
          <div className="space-y-3 rounded-admin-lg border border-admin-border p-3">
            <p className="font-medium">
              The {profile === 'short' ? 'short audio check' : 'long end-to-end check'} lasted {mm}. Genuine exchanges transcribed: {exchanges} (need {minExchanges}). Record what you heard.
            </p>
            {CHECKS.filter((c) => profile === 'long' || !c.longOnly).map((c) => (
              <label key={c.key} className="flex items-start gap-2">
                <input type="checkbox" className="mt-1" checked={checks[c.key] ?? false} onChange={(e) => setChecks({ ...checks, [c.key]: e.target.checked })} />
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
            <p className="text-xs text-admin-fg-muted">
              A call that is too short, has fewer genuine exchanges than needed, did not finish normally, or has an unticked point is recorded as not passed whatever you choose.
            </p>
            <div className="flex flex-wrap gap-2">
              <Button disabled={busy} onClick={() => void record()}>
                Record the result
              </Button>
              <Button
                variant="outline"
                disabled={turns.length === 0}
                onClick={() => downloadLiveTranscript(saved(turns), { testId: offer.testId, voice: offer.voice, when: new Date(startedAtRef.current).toISOString() })}
              >
                Download transcript
              </Button>
              <Button variant="outline" disabled={busy || discarding} onClick={() => void discard()}>
                Discard and restart
              </Button>
            </div>
            {turns.length === 0 ? (
              <p className="text-xs text-admin-fg-muted">No transcript: the provider reported no finished lines during this call.</p>
            ) : (
              <p className="text-xs text-admin-fg-muted">{turns.length} captured lines are saved with the result when you record it.</p>
            )}
          </div>
        ) : null}

        {items.length > 0 ? (
          <div>
            <p className="mb-1 font-medium">Earlier live tests of this version</p>
            <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>When</th>
                  <th className={thClass}>Who</th>
                  <th className={thClass}>Check</th>
                  <th className={thClass}>Voice</th>
                  <th className={thClass}>Length</th>
                  <th className={thClass}>Result</th>
                  <th className={thClass}>Transcript</th>
                </tr>
              </thead>
              <tbody>
                {items.map((t) => (
                  <tr key={t.id}>
                    <td className={tdClass}>{formatTime(t.createdAt)}</td>
                    <td className={tdClass}>{t.body.testerName}</td>
                    <td className={tdClass}>
                      {t.body.profile === 'long' ? 'long' : t.body.profile === 'short' ? 'short' : 'before 7 Dec 2026'}
                      {t.body.evidence ? (
                        <span className="block text-xs text-admin-fg-muted">
                          {t.body.evidence.exchanges} exchanges, ended: {t.body.evidence.endReason}
                        </span>
                      ) : null}
                    </td>
                    <td className={tdClass}>{t.body.voice}</td>
                    <td className={tdClass}>
                      {t.body.durationSeconds ? `${Math.floor(t.body.durationSeconds / 60)}:${String(t.body.durationSeconds % 60).padStart(2, '0')}` : 'Not recorded'}
                      {t.body.estimatedCostUsd != null ? <span className="block text-xs text-admin-fg-muted">est. cost USD {t.body.estimatedCostUsd.toFixed(3)}</span> : null}
                    </td>
                    <td className={tdClass}>
                      <StatusBadge status={t.status} />
                      {t.body.blockers.length > 0 ? <span className="block text-xs text-admin-fg-muted">{t.body.blockers.join(' ')}</span> : null}
                    </td>
                    <td className={tdClass}>
                      {t.body.transcript && t.body.transcript.length > 0 ? (
                        <Button
                          variant="outline"
                          size="sm"
                          onClick={() => downloadLiveTranscript(t.body.transcript ?? [], { testId: t.id, voice: t.body.voice, when: t.body.startedAt })}
                        >
                          Download
                        </Button>
                      ) : (
                        <span className="text-xs text-admin-fg-muted">none saved</span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            </div>
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
