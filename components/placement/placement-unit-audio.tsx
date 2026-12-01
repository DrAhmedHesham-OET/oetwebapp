import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { Headphones, Loader2, Play, RotateCcw } from 'lucide-react';
import { fetchAuthorizedObjectUrl } from '@/lib/api/binary';
import { resolvePlacementAudioUrl, type PlacementTechnicalReason } from '@/lib/api/placement';
import { PRIMARY_BUTTON, SECONDARY_BUTTON } from './placement-shared';
import { getListeningAudio } from './placement-preflight';

/** How long a play may take to become audible before the candidate is offered a retry. No play is spent meanwhile. */
const PLAYBACK_STALL_MS = 12_000;
/** The recording is fetched up to this many times (with a short wait between tries) before the unit counts as failed. */
const AUDIO_FETCH_ATTEMPTS = 3;
/** The whole load (every try, the download and the browser's own decoding) must be ready within this time. */
const AUDIO_LOAD_GUARD_MS = 75_000;

/**
 * loading   - the recording is being fetched
 * ready     - loaded; a play was already used before a reload, so the candidate presses Play (it never replays by itself)
 * starting  - a play was requested and is waiting to become audible
 * blocked   - the browser refused to start the audio by itself: one button starts it
 * playing   - audible
 * ended     - finished
 * stalled   - a play never became audible: Try again (nothing was used)
 */
type Phase = 'loading' | 'ready' | 'starting' | 'blocked' | 'playing' | 'ended' | 'stalled';

export function UnitAudio({
  audioUrl,
  maxPlays,
  initialPlays = 0,
  onPlaybackStart,
  onPlay,
  onFailure,
}: {
  audioUrl: string;
  maxPlays: number;
  /** Plays already recorded server-side for this unit (a reload must not reset the allowance). */
  initialPlays?: number;
  /** Fires once, the first time the audio is actually audible. */
  onPlaybackStart: () => void;
  /** Fires each time a play becomes audible, with the number of plays used so far (never before it is audible). */
  onPlay: (plays: number) => void;
  onFailure: (reason: PlacementTechnicalReason) => void;
}) {
  const apiPath = useMemo(() => resolvePlacementAudioUrl(audioUrl), [audioUrl]);
  const [objectUrl, setObjectUrl] = useState<string | null>(null);
  const [phase, setPhase] = useState<Phase>('loading');
  const [plays, setPlays] = useState(initialPlays);
  const [progress, setProgress] = useState(0);
  const playsRef = useRef(initialPlays);
  const startedRef = useRef(false);
  const failedRef = useRef(false);
  // A play was requested and has not become audible yet. It is counted when it does, never before.
  const pendingPlayRef = useRef(false);
  const readyTimeoutRef = useRef<number | null>(null);
  const stallTimeoutRef = useRef<number | null>(null);
  // Parent callbacks change identity every render; keep the latest in refs so
  // the media listeners below are attached once per clip.
  const callbacksRef = useRef({ onPlaybackStart, onPlay, onFailure });
  useEffect(() => {
    callbacksRef.current = { onPlaybackStart, onPlay, onFailure };
  });

  const clearStall = useCallback(() => {
    if (stallTimeoutRef.current !== null) {
      window.clearTimeout(stallTimeoutRef.current);
      stallTimeoutRef.current = null;
    }
  }, []);

  const fail = useCallback(
    (reason: PlacementTechnicalReason) => {
      if (failedRef.current) return;
      failedRef.current = true;
      if (readyTimeoutRef.current !== null) window.clearTimeout(readyTimeoutRef.current);
      clearStall();
      callbacksRef.current.onFailure(reason);
    },
    [clearStall],
  );

  const tryPlay = useCallback(() => {
    if (playsRef.current >= maxPlays) return;
    const element = getListeningAudio();
    pendingPlayRef.current = true;
    setPhase('starting');
    clearStall();
    stallTimeoutRef.current = window.setTimeout(() => {
      stallTimeoutRef.current = null;
      if (pendingPlayRef.current) setPhase('stalled');
    }, PLAYBACK_STALL_MS);
    element.play().catch((err: unknown) => {
      clearStall();
      if (err instanceof DOMException && err.name === 'NotAllowedError') setPhase('blocked');
      else if (!(err instanceof DOMException && err.name === 'AbortError')) fail('audio_decode_error');
    });
  }, [clearStall, fail, maxPlays]);

  // Fetch the clip as an authorised blob: the endpoint is Bearer-gated and
  // lives behind the API base, which a bare <audio src> cannot satisfy.
  useEffect(() => {
    if (!apiPath) {
      const handle = window.setTimeout(() => fail('audio_unavailable'), 0);
      return () => window.clearTimeout(handle);
    }
    let cancelled = false;
    let created: string | null = null;
    let retryTimer: number | null = null;
    let attempt = 0;
    // A slow connection gets a few tries before the unit is treated as a technical failure: one dropped or timed-out
    // request must not replace the unit. The overall guard covers every try.
    readyTimeoutRef.current = window.setTimeout(() => fail('media_timeout'), AUDIO_LOAD_GUARD_MS);
    const load = () => {
      fetchAuthorizedObjectUrl(apiPath)
        .then((url) => {
          if (cancelled) {
            URL.revokeObjectURL(url);
            return;
          }
          created = url;
          setObjectUrl(url);
        })
        .catch(() => {
          if (cancelled) return;
          attempt += 1;
          if (attempt < AUDIO_FETCH_ATTEMPTS) {
            retryTimer = window.setTimeout(load, 1_500 * attempt);
          } else {
            fail('audio_unavailable');
          }
        });
    };
    load();
    return () => {
      cancelled = true;
      if (retryTimer !== null) window.clearTimeout(retryTimer);
      if (readyTimeoutRef.current !== null) window.clearTimeout(readyTimeoutRef.current);
      if (created) URL.revokeObjectURL(created);
    };
  }, [apiPath, fail]);

  // Drive the shared (pre-unlocked) element for this clip.
  useEffect(() => {
    if (!objectUrl) return;
    const element = getListeningAudio();
    const onLoaded = () => {
      if (readyTimeoutRef.current !== null) window.clearTimeout(readyTimeoutRef.current);
      if (!Number.isFinite(element.duration) || element.duration <= 0) {
        fail('audio_zero_duration');
        return;
      }
      // The allowance was already spent before a reload: show the questions and the honest
      // "no plays left" line instead of silently playing the clip a third time.
      if (playsRef.current >= maxPlays) {
        setPhase('ended');
        return;
      }
      // A first visit starts by itself. A unit whose audio already began once (a reload, another device) never
      // replays on its own: the candidate presses Play, so a refresh can never spend a play.
      if (playsRef.current > 0) {
        setPhase('ready');
        return;
      }
      tryPlay();
    };
    // `playing` is the moment sound is really audible. A play is counted here, so a play that never becomes
    // audible costs the candidate nothing, and a buffering pause that resumes is not counted twice.
    const onPlaying = () => {
      clearStall();
      setPhase('playing');
      if (!startedRef.current) {
        startedRef.current = true;
        callbacksRef.current.onPlaybackStart();
      }
      if (pendingPlayRef.current) {
        pendingPlayRef.current = false;
        playsRef.current += 1;
        setPlays(playsRef.current);
        callbacksRef.current.onPlay(playsRef.current);
      }
    };
    const onTime = () => {
      if (element.duration > 0) setProgress(Math.min(1, element.currentTime / element.duration));
    };
    const onEnded = () => {
      setProgress(1);
      setPhase('ended');
    };
    const onError = () => fail('audio_decode_error');

    element.addEventListener('loadedmetadata', onLoaded);
    element.addEventListener('playing', onPlaying);
    element.addEventListener('timeupdate', onTime);
    element.addEventListener('ended', onEnded);
    element.addEventListener('error', onError);
    element.preload = 'auto';
    element.src = objectUrl;
    element.load();

    return () => {
      element.removeEventListener('loadedmetadata', onLoaded);
      element.removeEventListener('playing', onPlaying);
      element.removeEventListener('timeupdate', onTime);
      element.removeEventListener('ended', onEnded);
      element.removeEventListener('error', onError);
      element.pause();
      clearStall();
    };
  }, [clearStall, fail, maxPlays, objectUrl, tryPlay]);

  const replaysLeft = Math.max(0, maxPlays - plays);

  return (
    <section className="space-y-3 rounded-2xl border border-border bg-surface p-5 sm:p-6" aria-label="Listening audio">
      <div className="flex items-center gap-2 text-sm font-semibold text-navy">
        <Headphones className="h-4 w-4 text-primary" aria-hidden />
        <span role="status">
          {phase === 'loading' ? 'Loading audio…' : null}
          {phase === 'ready' ? 'Press Play when you are ready' : null}
          {phase === 'starting' ? 'Starting the audio…' : null}
          {phase === 'blocked' ? 'Press Start to hear the audio' : null}
          {phase === 'playing' ? 'Playing — listen carefully' : null}
          {phase === 'ended' ? 'Audio finished' : null}
          {phase === 'stalled' ? 'The audio did not start' : null}
        </span>
      </div>

      <div
        className="h-2 w-full overflow-hidden rounded-full bg-border"
        role="progressbar"
        aria-label="Audio progress"
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={Math.round(progress * 100)}
      >
        <div className="h-full rounded-full bg-primary transition-[width]" style={{ width: `${Math.round(progress * 100)}%` }} />
      </div>

      {/* Fixed-height slot: the spinner, the Start / Play button and the replay row
          all live here, so the questions below never jump when the phase changes. */}
      <div className="flex min-h-[4.75rem] flex-col justify-center sm:min-h-12">
        {phase === 'loading' || phase === 'starting' ? <Loader2 className="h-5 w-5 animate-spin text-muted" aria-hidden /> : null}

        {phase === 'blocked' || phase === 'ready' ? (
          <button type="button" onClick={tryPlay} className={`${PRIMARY_BUTTON} min-h-12 sm:w-full`}>
            <Play className="h-5 w-5" aria-hidden /> {phase === 'ready' ? `Play audio (${replaysLeft} left)` : 'Start audio'}
          </button>
        ) : null}

        {phase === 'stalled' ? (
          <div className="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
            <button type="button" onClick={tryPlay} className={SECONDARY_BUTTON}>
              <RotateCcw className="h-4 w-4" aria-hidden /> Try the audio again
            </button>
            <p className="text-xs text-muted">No play was used, and your answers are kept.</p>
          </div>
        ) : null}

        {phase === 'ended' && replaysLeft > 0 ? (
          <div className="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
            <button
              type="button"
              onClick={() => {
                const element = getListeningAudio();
                element.currentTime = 0;
                setProgress(0);
                tryPlay();
              }}
              className={SECONDARY_BUTTON}
            >
              <RotateCcw className="h-4 w-4" aria-hidden /> Play again ({replaysLeft} left)
            </button>
            <p className="text-xs text-muted">A replay never lowers your result.</p>
          </div>
        ) : null}

        {phase === 'ended' && replaysLeft === 0 ? (
          <p className="text-xs text-muted">No plays left for this recording. Answer from what you heard.</p>
        ) : null}
      </div>

      <p className="text-xs text-muted">
        Plays left: <span className="font-mono tabular-nums">{replaysLeft}</span> of {maxPlays}
      </p>
    </section>
  );
}
