'use client';

/**
 * Active 5-minute role-play for a Speaking session (practice, free sample,
 * trainee). 23 Sep 2026 owner flow: the Rules + consent step and the 3-minute
 * prep already happened, so this screen is minimal —
 *
 *   • the exam-style role card, always visible and independently scrollable;
 *   • ONE microphone / voice-activity indicator (ExamConversationPanel):
 *     live AI patient when `liveVoiceAvailable`, otherwise the recorder
 *     fallback that uploads the recording on finish;
 *   • the countdown, which starts when speaking actually begins;
 *   • ONE "Finish & submit" in a sticky bottom bar (safe-area aware; this
 *     route renders no learner bottom nav, so nothing overlaps it).
 *
 * Finish sequence (idempotent server-side): fallback upload (must succeed,
 * never discarded) → /end → /submit → /ai-assess → results.
 *
 * `live_tutor` sessions redirect to `./live-tutor`.
 */
import { useCallback, useEffect, useRef, useState } from 'react';
import { useParams, useRouter } from 'next/navigation';
import { Activity, Loader2 } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';
import { cn } from '@/lib/utils';
import { SpeakingRoleCard, roleCardPropsFrom } from '@/components/domain/speaking-role-card';
import { ExamConversationPanel } from '@/components/domain/speaking/ExamConversationPanel';
import { SpeakingRulesConsent } from '@/components/domain/speaking/SpeakingRulesConsent';
import { EndSpeakingSessionButton } from '@/components/domain/speaking/EndSpeakingSession';
import { RECORDING_UPLOAD_FAILED } from '@/hooks/useSpeakingSessionRecorder';
import {
  endSpeakingSession,
  getSpeakingSession,
  getSpeakingSessionClock,
  recordConsent,
  runAiAssessment,
  submitSpeakingSessionForMarking,
  type SpeakingSessionDetail,
  type SpeakingSessionMode,
} from '@/lib/api/speaking-sessions';
import { ApiError } from '@/lib/api';
import { trackSpeaking } from '@/lib/analytics/speaking-events';
import type { LiveVoiceProvider } from '@/lib/api/speaking-live-voice';

const CLOCK_SYNC_INTERVAL_MS = 10_000;
// A live transcript that still will not save after this many tries stops holding the learner back.
const MAX_FAILED_TRANSCRIPT_FLUSHES = 3;

function isAiMode(mode: string | SpeakingSessionMode): boolean {
  return mode === 'ai_self_practice' || mode === 'ai_exam';
}

/** What the card allows for the role-play. The server applies its own ceiling and reports the truth through /clock. */
function cardRolePlaySeconds(session: SpeakingSessionDetail): number | null {
  const seconds = session.card.rolePlayTimeSeconds;
  return typeof seconds === 'number' && seconds > 0 ? seconds : null;
}

/** The timer turns to its warning style with one minute of the role-play left (owner brief 5 Dec 2026). */
const TIME_WARNING_SECONDS = 60;

function formatMmSs(secondsLeft: number): string {
  const safe = Math.max(0, secondsLeft);
  const m = Math.floor(safe / 60);
  const s = safe % 60;
  return `${m.toString().padStart(2, '0')}:${s.toString().padStart(2, '0')}`;
}

export default function SpeakingSessionRecordingPage() {
  const params = useParams<{ id: string }>();
  const sessionId = params?.id ?? '';
  const router = useRouter();

  const [session, setSession] = useState<SpeakingSessionDetail | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [requestedVoiceProvider, setRequestedVoiceProvider] = useState<LiveVoiceProvider | undefined>();
  const [consentAccepted, setConsentAccepted] = useState(true);
  const [speakingStarted, setSpeakingStarted] = useState(false);
  // From the card, then the server clock; null until either is known (no timer is shown for a guess).
  const [secondsLeft, setSecondsLeft] = useState<number | null>(null);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [ending, setEnding] = useState(false);
  const [endError, setEndError] = useState<string | null>(null);

  const endedRef = useRef(false);
  const failedFlushesRef = useRef(0);
  // Device time at which the server force-ends the role-play (the /clock hardStopAt, corrected for clock skew).
  const hardStopRef = useRef<number | null>(null);
  const speakingStartedAtRef = useRef<number | null>(null);
  const trackedTimeWarningRef = useRef(false);
  const voiceStopRef = useRef<(() => Promise<boolean>) | null>(null);
  const handleVoiceStopReady = useCallback((stop: (() => Promise<boolean>) | null) => {
    voiceStopRef.current = stop;
  }, []);
  const handleSpeakingStarted = useCallback(() => {
    speakingStartedAtRef.current = Date.now();
    setSpeakingStarted(true);
  }, []);

  // QA only: this REQUESTS a provider pin. The server honours it for a flagged QA account and ignores it for everyone else.
  useEffect(() => {
    const value = new URLSearchParams(window.location.search).get('voiceProvider');
    if (value === 'openai' || value === 'gemini') setRequestedVoiceProvider(value);
  }, []);

  // ── Load session ─────────────────────────────────────────────────────────
  useEffect(() => {
    if (!sessionId) return;
    let cancelled = false;
    setLoading(true);
    getSpeakingSession(sessionId)
      .then((s) => {
        if (cancelled) return;
        // A resume link lands here whatever stage the attempt reached: send it to the screen for that stage.
        const base = `/speaking/sessions/${encodeURIComponent(sessionId)}`;
        const elsewhere = s.mode === 'live_tutor' ? null
          // A practice card goes back through Rules and consent, which reopens this same session.
          : s.state === 'warmup' ? (s.mode === 'ai_self_practice' && !s.mockSetId
              ? `/speaking/roleplay/${encodeURIComponent(s.card.cardId)}`
              : `${base}/warmup`)
          : s.state === 'prep' ? `${base}/prep`
          : s.state === 'cancelled' || s.state === 'expired' ? '/speaking'
          : s.state === 'finished' && s.submittedAt ? `${base}/results`
          : null;
        if (elsewhere) {
          router.replace(elsewhere);
          return;
        }
        setSession(s);
        setSecondsLeft(cardRolePlaySeconds(s));
        // Sessions created before the consent-first flow (or by the trainee
        // route) still get the one Rules + consent step, never a timed modal.
        setConsentAccepted(s.consentAccepted !== false);
        if (s.mode === 'live_tutor') {
          router.replace(`/speaking/sessions/${sessionId}/live-tutor`);
        }
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        setLoadError(
          err instanceof ApiError
            ? err.userMessage
            : err instanceof Error
              ? err.message
              : 'Could not load session.',
        );
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
    // Load once per session id: a re-run would flip `loading` and unmount the
    // recorder mid-take, discarding the kept audio.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sessionId]);

  // Server-authoritative clock: re-sync while speaking.
  useEffect(() => {
    if (!session || !isAiMode(session.mode) || !speakingStarted) return;

    let cancelled = false;
    const syncClock = async () => {
      try {
        const clock = await getSpeakingSessionClock(session.sessionId);
        if (cancelled) return;
        const hardStop = clock.hardStopAt ? Date.parse(clock.hardStopAt) : NaN;
        const serverNow = Date.parse(clock.serverNow);
        // Compared in server time, so a wrong device clock cannot move the deadline.
        if (Number.isFinite(hardStop) && Number.isFinite(serverNow)) hardStopRef.current = Date.now() + (hardStop - serverNow);
        if (clock.expired || clock.stage === 'finished' || clock.stage === 'cancelled') {
          setSecondsLeft(0);
          return;
        }
        if (clock.stage === 'active' && typeof clock.secondsRemaining === 'number') {
          setSecondsLeft(clock.secondsRemaining);
        }
      } catch {
        // Keep the last known countdown if the authoritative clock blips.
      }
    };

    void syncClock();
    const interval = window.setInterval(() => void syncClock(), CLOCK_SYNC_INTERVAL_MS);
    return () => {
      cancelled = true;
      window.clearInterval(interval);
    };
  }, [session, speakingStarted]);

  const handleFinalize = useCallback(async (reason: 'manual' | 'timer' = 'manual') => {
    if (!session || endedRef.current) return;
    endedRef.current = true;
    setConfirmOpen(false);
    setEnding(true);
    setEndError(null);
    try {
      // Recorder fallback: the upload MUST land before /end. On failure the
      // blob stays in memory and pressing the button again retries it.
      const saved = await voiceStopRef.current?.() ?? true;
      if (!saved) {
        failedFlushesRef.current += 1;
        // A live transcript that will not save must not keep the learner from their result after a few
        // tries. A recording is never dropped: its upload is retried until it lands.
        if (!session.liveVoiceAvailable || failedFlushesRef.current < MAX_FAILED_TRANSCRIPT_FLUSHES) {
          throw new Error(session.liveVoiceAvailable
            ? 'The live voice transcript could not be saved. Please try again.'
            : RECORDING_UPLOAD_FAILED);
        }
      }
      try {
        await endSpeakingSession(session.sessionId);
      } catch (endFailure) {
        // The server hard stop (or an earlier finish) already ended the role-play: carry on to submit and assess.
        const alreadyEnded = endFailure instanceof ApiError
          && endFailure.status === 409
          && endFailure.code === 'speaking_session_invalid_state';
        if (!alreadyEnded) throw endFailure;
      }
      // Both are idempotent server-side; the results page shows processing
      // and offers "Try grading again", so a blip here never strands the learner.
      await submitSpeakingSessionForMarking(session.sessionId).catch(() => undefined);
      if (isAiMode(session.mode)) await runAiAssessment(session.sessionId).catch(() => undefined);
      const startedAt = speakingStartedAtRef.current;
      trackSpeaking('roleplay_ended', {
        sessionId: session.sessionId,
        durationSeconds: startedAt ? Math.max(0, Math.floor((Date.now() - startedAt) / 1000)) : 0,
        reason,
      });
      router.push(`/speaking/sessions/${session.sessionId}/results`);
    } catch (err) {
      setEndError(
        err instanceof ApiError
          ? err.userMessage
          : err instanceof Error
            ? err.message
            : 'Could not submit the role-play. Please try again.',
      );
      endedRef.current = false;
      setEnding(false);
    }
  }, [router, session]);

  // Local countdown — only once speaking has actually begun.
  useEffect(() => {
    if (!session || !speakingStarted || secondsLeft === null || !isAiMode(session.mode) || endedRef.current || endError) return;
    // The wall-clock hard stop backs up the countdown: a throttled background tab ticks late.
    if (secondsLeft <= 0 || (hardStopRef.current !== null && Date.now() >= hardStopRef.current)) {
      void handleFinalize('timer');
      return;
    }
    const timer = window.setTimeout(() => {
      const next = Math.max(0, secondsLeft - 1);
      setSecondsLeft(next);
      if (next <= TIME_WARNING_SECONDS && !trackedTimeWarningRef.current) {
        trackedTimeWarningRef.current = true;
        trackSpeaking('roleplay_time_nearly_up', { sessionId: session.sessionId, secondsLeft: next });
      }
    }, 1000);
    return () => window.clearTimeout(timer);
  }, [endError, handleFinalize, secondsLeft, session, speakingStarted]);

  if (loading || (!session && !loadError)) {
    return (
      <div className="flex min-h-[60vh] items-center justify-center">
        <span className="inline-flex items-center gap-2 text-sm text-muted">
          <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> Preparing your role-play…
        </span>
      </div>
    );
  }

  if (loadError || !session) {
    return (
      <div className="mx-auto max-w-xl rounded-2xl border border-danger/30 bg-danger/10 p-6 text-sm text-danger-strong">
        <h2 className="text-base font-semibold">Could not load this session</h2>
        <p className="mt-1">{loadError ?? 'Session not available.'}</p>
        <Button type="button" variant="outline" className="mt-4" onClick={() => router.push('/speaking')}>
          Back to speaking
        </Button>
      </div>
    );
  }

  if (session.mode === 'live_tutor') {
    return (
      <div className="flex min-h-[40vh] items-center justify-center text-sm text-muted">
        <Loader2 className="mr-2 h-4 w-4 animate-spin" aria-hidden /> Switching to live tutor room…
      </div>
    );
  }

  if (!consentAccepted) {
    return (
      <div className="mx-auto w-full max-w-2xl p-4 sm:p-6">
        <SpeakingRulesConsent
          freeSample={session.isFreeSample}
          startLabel="Continue"
          onStart={async () => {
            await recordConsent(session.sessionId, session.consentVersion || 'recording.v1');
            setConsentAccepted(true);
          }}
        />
      </div>
    );
  }

  const isWarning = speakingStarted && secondsLeft !== null && secondsLeft > 0 && secondsLeft <= TIME_WARNING_SECONDS;
  const retryUpload = endError === RECORDING_UPLOAD_FAILED;

  return (
    <div className="flex min-h-[100dvh] flex-col bg-background-light">
      {/* Self-chromed page: it owns the status-bar inset (edge-to-edge on Android 15+ / iOS notch). */}
      <header className="sticky top-0 z-10 flex items-center justify-between gap-3 border-b border-border bg-surface pb-3 pt-[calc(0.75rem+var(--safe-area-inset-top))] ps-[max(1rem,var(--safe-area-inset-left))] pe-[max(1rem,var(--safe-area-inset-right))]">
        <div className="min-w-0">
          <p className="eyebrow text-muted">Speaking · Role-play</p>
          <h1 className="truncate text-base font-bold text-foreground sm:text-lg">{session.card.scenarioTitle}</h1>
        </div>
        {secondsLeft !== null ? (
          <div
            role="timer"
            aria-live={isWarning ? 'polite' : 'off'}
            className={cn(
              'inline-flex shrink-0 items-center gap-2 rounded-full px-3 py-1.5 font-mono text-base tabular-nums',
              isWarning ? 'bg-danger/10 text-danger-strong' : 'bg-background-light text-foreground',
            )}
          >
            <Activity className="h-4 w-4" aria-hidden />
            {formatMmSs(secondsLeft)}
          </div>
        ) : null}
      </header>

      <main className="mx-auto flex w-full max-w-3xl flex-1 flex-col gap-4 p-4 ps-[max(1rem,var(--safe-area-inset-left))] pe-[max(1rem,var(--safe-area-inset-right))]">
        <SpeakingRoleCard
          {...roleCardPropsFrom(session.card)}
          className="max-h-[50dvh] overflow-y-auto overscroll-contain"
        />
        <ExamConversationPanel
          sessionId={session.sessionId}
          liveVoiceAvailable={session.liveVoiceAvailable}
          requestedProvider={requestedVoiceProvider}
          onVoiceStopReady={handleVoiceStopReady}
          onSpeakingStarted={handleSpeakingStarted}
        />
      </main>

      <div
        className="sticky bottom-0 z-10 border-t border-border bg-surface pt-3 pb-[calc(0.75rem+var(--safe-area-inset-bottom))] ps-[max(1rem,var(--safe-area-inset-left))] pe-[max(1rem,var(--safe-area-inset-right))]"
        data-testid="speaking-action-bar"
      >
        <div className="mx-auto w-full max-w-3xl space-y-2">
          {endError ? (
            <p role="alert" className="rounded-md border border-danger/30 bg-danger/10 px-3 py-2 text-sm text-danger-strong">
              {endError}
            </p>
          ) : null}
          <Button
            type="button"
            fullWidth
            size="lg"
            disabled={ending}
            onClick={() => (retryUpload ? void handleFinalize('manual') : setConfirmOpen(true))}
            data-testid="speaking-finish-submit"
          >
            {ending ? <Loader2 className="mr-2 h-4 w-4 animate-spin" aria-hidden /> : null}
            {ending ? 'Submitting…' : retryUpload ? 'Retry upload' : 'Finish & submit'}
          </Button>
          {session.mode === 'ai_self_practice' && !session.mockSetId && !ending ? (
            <EndSpeakingSessionButton
              target={{ kind: 'practice', id: session.sessionId }}
              onEnded={() => { endedRef.current = true; router.push('/speaking'); }}
              label="Abandon attempt"
              className="w-full"
            />
          ) : null}
        </div>
      </div>

      <Modal open={confirmOpen} onClose={() => setConfirmOpen(false)} title="Finish and submit?" size="sm">
        <p className="text-sm text-foreground">
          Your role-play ends now and is sent for assessment. You can&apos;t continue speaking afterwards.
        </p>
        <div className="mt-4 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button type="button" variant="ghost" onClick={() => setConfirmOpen(false)}>
            Keep speaking
          </Button>
          <Button type="button" onClick={() => void handleFinalize('manual')} disabled={ending}>
            Submit now
          </Button>
        </div>
      </Modal>
    </div>
  );
}
