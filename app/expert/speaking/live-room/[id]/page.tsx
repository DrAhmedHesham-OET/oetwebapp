'use client';

/**
 * Tutor-side live room (plan C.3).
 *
 * The route param `[id]` is the LiveRoomId (NOT the speaking session
 * id). The tutor lands here from the booking screen / scheduler after
 * the learner has provisioned the room.
 *
 * Steps:
 *   1. Fetch the live room → derives `speakingSessionId` and the LiveKit URL.
 *   2. Fetch the session → derives `cardId` for the cue panel.
 *   3. Collect the tutor's own recording/video consent.
 *   4. Mint a tutor JWT.
 *   5. Render `LiveTutorRoomShell` with `<TutorCuePanel>` as sidebar child.
 *
 * No LiveKit token or media shell is issued before the tutor's consent is
 * recorded server-side.
 */
import { useCallback, useEffect, useRef, useState } from 'react';
import { useParams, useRouter } from 'next/navigation';
import { Loader2, NotebookPen, PhoneOff } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { SpeakingConsentBanner } from '@/components/domain/speaking/SpeakingConsentBanner';
import { LiveTutorRoomShell } from '@/components/domain/speaking/LiveTutorRoomShell';
import { TutorCuePanel } from '@/components/domain/speaking/TutorCuePanel';
import {
  endLiveRoom,
  getLiveRoom,
  issueLiveRoomToken,
  type LiveRoomDetail,
  type LiveRoomTokenResponse,
} from '@/lib/api/speaking-live-rooms';
import { ApiError } from '@/lib/api';

export default function ExpertSpeakingLiveRoomPage() {
  const params = useParams<{ id: string }>();
  const liveRoomId = params?.id ?? '';
  const router = useRouter();

  const [room, setRoom] = useState<LiveRoomDetail | null>(null);
  const [tokenInfo, setTokenInfo] = useState<LiveRoomTokenResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [consentAccepted, setConsentAccepted] = useState(false);
  const [privateNotes, setPrivateNotes] = useState('');
  const [ending, setEnding] = useState(false);
  const endedRef = useRef(false);

  // "Kept on your device only" — notes live in localStorage keyed by room id
  // so they survive refresh/navigation without ever touching the server.
  const notesStorageKey = liveRoomId ? `expert-live-room-notes-${liveRoomId}` : null;
  const notesLoadedRef = useRef(false);
  const notesRef = useRef('');

  useEffect(() => {
    if (!notesStorageKey) return;
    try {
      const saved = window.localStorage.getItem(notesStorageKey);
      if (saved !== null) {
        setPrivateNotes(saved);
        notesRef.current = saved;
      }
    } catch {
      // localStorage unavailable (private mode) — notes stay in memory only.
    }
    notesLoadedRef.current = true;
  }, [notesStorageKey]);

  // Debounced save on change; the unmount cleanup below flushes the latest value.
  useEffect(() => {
    notesRef.current = privateNotes;
    if (!notesStorageKey || !notesLoadedRef.current) return;
    const timer = setTimeout(() => {
      try {
        window.localStorage.setItem(notesStorageKey, privateNotes);
      } catch {
        // Ignore quota/unavailable errors — best-effort local persistence.
      }
    }, 400);
    return () => clearTimeout(timer);
  }, [notesStorageKey, privateNotes]);

  useEffect(() => {
    if (!notesStorageKey) return;
    return () => {
      try {
        window.localStorage.setItem(notesStorageKey, notesRef.current);
      } catch {
        // Ignore — see above.
      }
    };
  }, [notesStorageKey]);

  useEffect(() => {
    if (!liveRoomId) return;
    let cancelled = false;
    setLoading(true);
    setError(null);

    (async () => {
      try {
        const r = await getLiveRoom(liveRoomId);
        if (cancelled) return;
        setRoom(r);

        if (!consentAccepted) {
          setTokenInfo(null);
          return;
        }

        const token = await issueLiveRoomToken(r.liveRoomId, 'tutor');
        if (cancelled) return;
        setTokenInfo(token);
      } catch (err) {
        if (cancelled) return;
        const msg =
          err instanceof ApiError
            ? err.userMessage
            : err instanceof Error
              ? err.message
              : 'Could not load the live room.';
        setError(msg);
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [consentAccepted, liveRoomId]);

  const handleEndSession = useCallback(async () => {
    if (!room || endedRef.current) return;
    endedRef.current = true;
    setEnding(true);
    try {
      // End the LiveKit room first so participants disconnect, then
      // let the expert-authorized backend path finish the backing session.
      await endLiveRoom(room.liveRoomId).catch(() => undefined);
    } finally {
      router.push('/expert/queue');
    }
  }, [room, router]);

  if (loading) {
    return (
      <div className="flex min-h-[60vh] items-center justify-center">
        <span className="inline-flex items-center gap-2 text-sm text-muted">
          <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Preparing the tutor room…
        </span>
      </div>
    );
  }

  if (error || !room || (consentAccepted && !tokenInfo)) {
    return (
      <div className="mx-auto max-w-xl rounded-2xl border border-danger/30 bg-danger/10 p-6 text-sm text-navy">
        <h2 className="text-base font-semibold text-navy">Could not open this tutor room</h2>
        <p className="mt-1">{error ?? 'Live room not available.'}</p>
        <Button
          type="button"
          variant="outline"
          className="mt-4"
          onClick={() => router.push('/expert/queue')}
        >
          Back to queue
        </Button>
      </div>
    );
  }

  const { card } = room;

  return (
    <div className="mx-auto max-w-7xl space-y-4 p-4 sm:p-6">
      <header className="flex flex-wrap items-baseline justify-between gap-2">
        <div>
          <p className="text-xs font-medium uppercase tracking-wider text-muted">
            Expert · Live tutor room
          </p>
          <h1 className="text-2xl font-bold text-foreground">{card.scenarioTitle ?? 'Speaking role-play'}</h1>
          <p className="text-sm text-muted">
            {card.setting ?? 'Clinical setting'} · Candidate: {card.candidateRole ?? 'Candidate'}
          </p>
        </div>
        <Button
          type="button"
          variant="destructive"
          size="md"
          onClick={() => void handleEndSession()}
          disabled={ending}
          data-testid="expert-live-room-end"
        >
          {ending ? (
            <>
              <Loader2 className="mr-2 h-4 w-4 animate-spin" aria-hidden /> Ending…
            </>
          ) : (
            <>
              <PhoneOff className="mr-2 h-4 w-4" aria-hidden /> End session
            </>
          )}
        </Button>
      </header>

      {!consentAccepted ? (
        <SpeakingConsentBanner
          sessionMode="live_tutor"
          onAccepted={() => setConsentAccepted(true)}
        />
      ) : null}

      {consentAccepted && tokenInfo ? (
        <LiveTutorRoomShell
          liveRoomId={room.liveRoomId}
          livekitWssUrl={room.livekitWssUrl}
          token={tokenInfo.token}
          onEnd={() => void handleEndSession()}
        >
          <TutorCuePanel
            cardId={card.cardId}
            liveRoomId={room.liveRoomId}
            rolePlayDurationSeconds={card.rolePlayTimeSeconds || 5 * 60}
          />
        </LiveTutorRoomShell>
      ) : (
        <div className="flex min-h-[480px] items-center justify-center rounded-2xl border border-border bg-surface text-sm text-muted">
          Waiting for tutor consent before joining the LiveKit room...
        </div>
      )}

      <section className="rounded-2xl border border-border bg-surface p-4 shadow-sm">
        <div className="mb-2 flex items-center gap-2">
          <NotebookPen className="h-4 w-4 text-muted" aria-hidden />
          <h2 className="text-sm font-semibold text-foreground">Private notes (tutor only)</h2>
        </div>
        <textarea
          value={privateNotes}
          onChange={(e) => setPrivateNotes(e.target.value)}
          placeholder="Observations, coaching points, follow-up cues. Kept on your device only."
          className="h-32 w-full resize-y rounded-md border border-border bg-surface px-3 py-2 text-sm text-foreground focus:border-primary focus:outline-none focus:ring-2 focus:ring-primary/30"
          aria-label="Tutor private notes"
        />
        <p className="mt-1 text-xs text-muted">
          Notes are saved on this device only (per room) and restored when you return.
          Use the review screen after the session for formal feedback that the learner will see.
        </p>
      </section>
    </div>
  );
}
