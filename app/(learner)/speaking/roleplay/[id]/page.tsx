'use client';

/**
 * Role-play card entry (Practice Library card and the free Speaking sample).
 *
 * 23 Sep 2026 owner flow, identical for practice and free:
 *   Rules + consent (no timer) → 3-min prep with the card → 5-min speaking →
 *   Finish & submit → processing → result.
 *
 * This page shows the exam-style card and the ONE Rules + consent step. On
 * Start it creates the shared-engine session (the server decides whether it
 * is the free sample — `?free=1` is only a hint for the copy), records
 * consent, skips the warm-up and opens the prep timer.
 */
import { useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { useParams, useRouter, useSearchParams } from 'next/navigation';
import { SpeakingRoleCard } from '@/components/domain/speaking-role-card';
import { SpeakingAdmissionWait } from '@/components/domain/speaking/SpeakingAdmissionWait';
import { SpeakingRulesConsent } from '@/components/domain/speaking/SpeakingRulesConsent';
import {
  UnfinishedAttemptDialog,
  UnfinishedAttemptHandledError,
  speakingConflictAttempt,
} from '@/components/domain/attempts/unfinished-attempt';
import { useFreePracticeLimit } from '@/components/domain/InsufficientCreditsModal';
import { Skeleton } from '@/components/ui/skeleton';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { ApiError, fetchRoleCard } from '@/lib/api';
import { analytics } from '@/lib/analytics';
import { showCreditFeedback } from '@/lib/credit-feedback';
import { listFreeSamples, type FreeSampleOption } from '@/lib/api/free-samples';
import { fetchFreePracticeCoverageState } from '@/lib/api/free-practice';
import {
  blockingSpeakingSession,
  isAlreadyPastGateConflict,
  isTransientAdmissionFailure,
  isWaitingForAdmission,
  type SpeakingLiveAdmission,
} from '@/lib/api/speaking-admission';
import {
  createSpeakingSession,
  finishSpeakingWarmup,
  leaveSpeakingSessionQueue,
  recordConsent,
  startSpeakingWarmup,
  type SpeakingSessionDetail,
} from '@/lib/api/speaking-sessions';
import type { RoleCard } from '@/lib/mock-data';

const CONSENT_VERSION = 'recording.v1';

/**
 * A repeat call after a partial failure may hit an already-advanced state. The one-place-per-learner refusal is also a
 * 409 but means nothing started: it is rethrown so the learner sees why.
 */
function ignoreConflict(err: unknown): null {
  if (err instanceof ApiError && isAlreadyPastGateConflict(err.status, err.code)) return null;
  throw err;
}

export default function RoleCardPreview() {
  const params = useParams();
  const router = useRouter();
  const searchParams = useSearchParams();
  const rawId = params?.id;
  const id = Array.isArray(rawId) ? rawId[0] ?? '' : rawId ?? '';
  // The Free Practice Campaign's refusal: its own message with the packages and back-to-practice buttons.
  const { handle: handleFreeLimit, modal: freeLimitModal } = useFreePracticeLimit();
  const requestedFreeCard = searchParams?.get('free') === '1';

  const [card, setCard] = useState<RoleCard | null>(null);
  const [loading, setLoading] = useState(true);
  const [freeRow, setFreeRow] = useState<FreeSampleOption | null>(null);
  const [freeListLoaded, setFreeListLoaded] = useState(false);
  // The Free Practice Campaign covers this learner: there is no separate free card, and the static price line below is not shown while
  // it pays for the card. A stale "?free=1" link then opens the card as an ordinary practice card (the server decides what is free).
  const [coveredByCampaign, setCoveredByCampaign] = useState(false);
  const [samplesStandDown, setSamplesStandDown] = useState(false);
  const [coverageKnown, setCoverageKnown] = useState(false);
  const freeHint = requestedFreeCard && coverageKnown && !samplesStandDown;
  const freeKnown = !requestedFreeCard || (coverageKnown && (samplesStandDown || freeListLoaded));
  // Reused if a later step fails, so a retry never creates a second session.
  const sessionIdRef = useRef<string | null>(null);
  // Set while the live AI session cap is full: the card waits in the line (no timer, no credit held) and the
  // wait panel repeats finish-warmup until a place is free.
  const [waiting, setWaiting] = useState<{ sessionId: string; admission: SpeakingLiveAdmission } | null>(null);
  const [waitError, setWaitError] = useState<string | null>(null);
  // "You already have a Speaking session": names the blocking attempt so it can be resumed or ended right here.
  const [conflict, setConflict] = useState<{ message: string; blocking: ReturnType<typeof blockingSpeakingSession> } | null>(null);

  useEffect(() => {
    let active = true;
    fetchFreePracticeCoverageState()
      .then((state) => {
        if (!active) return;
        setCoveredByCampaign(state.covered);
        setSamplesStandDown(state.samplesStandDown);
      })
      .catch(() => {
        if (!active) return;
        setCoveredByCampaign(false);
        setSamplesStandDown(false);
      })
      .finally(() => {
        if (active) setCoverageKnown(true);
      });
    return () => {
      active = false;
    };
  }, []);

  // A "?free=1" link is only fetched as the free card once we know the campaign does not cover the account.
  const waitForCoverage = requestedFreeCard && !coverageKnown;
  useEffect(() => {
    if (waitForCoverage) return;
    let active = true;
    fetchRoleCard(id, { freeSample: freeHint })
      .then((next) => {
        if (active) setCard(next);
      })
      .catch(() => {
        if (active) setCard(null);
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, [id, waitForCoverage, freeHint]);

  useEffect(() => {
    if (!freeHint) return;
    let active = true;
    listFreeSamples('speaking')
      .then((rows) => {
        if (active) setFreeRow((Array.isArray(rows) ? rows : []).find((row) => row.contentId === id) ?? null);
      })
      .catch(() => {
        if (active) setFreeRow(null);
      })
      .finally(() => {
        if (active) setFreeListLoaded(true);
      });
    return () => {
      active = false;
    };
  }, [id, freeHint]);

  const isFreeCard = freeHint && freeRow !== null;
  const freeCompleted = freeRow?.state === 'completed';

  // The card is in (or never needed) the line: show the wallet copy, track the start and open the prep timer.
  const enterPrep = (sessionId: string, prep: SpeakingSessionDetail | null) => {
    showCreditFeedback(prep?.feedbackMessage);
    analytics.track('task_started', { taskId: id, subtest: 'speaking', mode: 'self' });
    router.push(`/speaking/sessions/${encodeURIComponent(sessionId)}/prep`);
  };

  // One admission retry from the wait panel: the same finish-warmup call (it doubles as the heartbeat that keeps
  // the place). The call that finds a free place holds the credit, opens prep and moves on.
  const retryAdmission = async () => {
    if (!waiting) return;
    const { sessionId } = waiting;
    try {
      const prep = await finishSpeakingWarmup(sessionId);
      const next = prep.admission;
      if (isWaitingForAdmission(next)) {
        setWaiting({ sessionId, admission: next });
        return;
      }
      setWaiting(null);
      enterPrep(sessionId, prep);
    } catch (err) {
      if (err instanceof ApiError && isAlreadyPastGateConflict(err.status, err.code)) {
        // Already past warm-up (another tab was admitted): prep is open.
        setWaiting(null);
        enterPrep(sessionId, null);
        return;
      }
      // The Free Practice Campaign's refusal also opens its own message (the inline text below stays as the fallback).
      handleFreeLimit(err);
      const blocking = err instanceof ApiError ? blockingSpeakingSession(err) : null;
      if (err instanceof ApiError && blocking) {
        setConflict({ message: err.userMessage, blocking });
      } else {
        setWaitError(err instanceof ApiError ? err.userMessage : 'Could not start the Speaking session.');
      }
      // A refusal that waiting cannot fix (credits, plan) ends the wait: the consent step is shown again.
      if (!isTransientAdmissionFailure(err instanceof ApiError ? err.status : undefined)) setWaiting(null);
    }
  };

  // "Leave the queue": give the place back at once (best effort; the heartbeat window frees it anyway), then go.
  const leaveQueue = () => {
    const sessionId = waiting?.sessionId ?? sessionIdRef.current;
    if (sessionId) void leaveSpeakingSessionQueue(sessionId).catch(() => undefined);
    router.push('/speaking');
  };

  const handleStart = async () => {
    setWaitError(null);
    setConflict(null);
    try {
      let sessionId = sessionIdRef.current;
      if (!sessionId) {
        const created = await createSpeakingSession({
          rolePlayCardId: id,
          mode: 'ai_self_practice',
          consentVersion: CONSENT_VERSION,
        });
        sessionId = created.sessionId;
        sessionIdRef.current = sessionId;
      }
      // Consent BEFORE any timer; the server also records the account-level
      // Recording + AiProcessing + Retention consents in this call.
      await recordConsent(sessionId, CONSENT_VERSION);
      // Warm-up is skipped for practice/free: finish-warmup starts prep.
      await startSpeakingWarmup(sessionId).catch(ignoreConflict);
      const prep = await finishSpeakingWarmup(sessionId).catch(ignoreConflict);
      const admission = prep?.admission;
      if (isWaitingForAdmission(admission)) {
        // The live AI session cap is full: nothing is held or timed. Wait in the line, same session.
        setWaiting({ sessionId, admission });
        return;
      }
      enterPrep(sessionId, prep);
    } catch (err) {
      // The Free Practice Campaign's refusal also opens its own message (the inline text below stays as the fallback).
      handleFreeLimit(err);
      const blocking = err instanceof ApiError ? blockingSpeakingSession(err) : null;
      if (err instanceof ApiError && blocking) {
        // One open Speaking session per learner: the shared modal shows it and
        // offers resume, submit, end (behind its confirmation) and cancel.
        setConflict({ message: err.userMessage, blocking });
        throw new UnfinishedAttemptHandledError();
      }
      throw new Error(err instanceof ApiError ? err.userMessage : err instanceof Error ? err.message : 'Could not start the Speaking session.');
    }
  };

  if (loading || !freeKnown) {
    return (
      <>
        <div className="grid grid-cols-1 gap-4 lg:grid-cols-2 lg:gap-8">
          <Skeleton className="h-[280px] rounded-xl sm:h-[340px] lg:h-96" />
          <Skeleton className="h-[280px] rounded-xl sm:h-[340px] lg:h-96" />
        </div>
      </>
    );
  }

  if (!card) {
    return (
      <>
        <InlineAlert
          variant="error"
          action={<Button asChild size="sm" variant="outline"><Link href="/speaking">Back to Speaking</Link></Button>}
        >
          This role-play card is not available.
        </InlineAlert>
      </>
    );
  }

  return (
    <>
      {freeLimitModal}
      {conflict?.blocking ? (
        <UnfinishedAttemptDialog
          attempt={speakingConflictAttempt(conflict.blocking.kind, conflict.blocking.id)}
          onClose={() => setConflict(null)}
          onSettled={() => setConflict(null)}
        />
      ) : null}
      <div className="space-y-4">
        <header>
          <p className="eyebrow text-muted">
            {isFreeCard ? 'Free Speaking Mock' : 'Practice Library'} · 3 min prep · 5 min role-play
          </p>
          <h1 className="mt-1 text-xl font-bold text-navy sm:text-2xl">{card.title}</h1>
        </header>

        <div className="grid grid-cols-1 gap-4 lg:grid-cols-2 lg:gap-8">
          <SpeakingRoleCard
            role={card.profession}
            setting={card.setting}
            patient={card.patient}
            background={card.background}
            tasks={card.tasks}
            prepTimeSeconds={card.prepTimeSeconds ?? 180}
            roleplayTimeSeconds={card.roleplayTimeSeconds ?? 300}
            disclaimer={card.disclaimer}
            sourceAttribution={card.sourceAttribution}
          />

          <div className="space-y-3">
            {freeHint && !isFreeCard ? (
              <InlineAlert variant="error">This is not the designated free Speaking card.</InlineAlert>
            ) : freeCompleted ? (
              <InlineAlert variant="info" title="Free sample completed">
                You have used both free graded attempts. Open the Practice Library to keep practising.
              </InlineAlert>
            ) : waiting ? (
              <>
                {waitError ? <InlineAlert variant="error">{waitError}</InlineAlert> : null}
                <SpeakingAdmissionWait
                  subject="practice"
                  admission={waiting.admission}
                  onAttempt={retryAdmission}
                  onLeave={leaveQueue}
                />
              </>
            ) : (
              <>
                {waitError ? <InlineAlert variant="error">{waitError}</InlineAlert> : null}
                {conflict && !conflict.blocking ? (
                  <InlineAlert variant="error">{conflict.message}</InlineAlert>
                ) : null}
                <SpeakingRulesConsent freeSample={isFreeCard} onStart={handleStart} />
                {!isFreeCard && coveredByCampaign ? null : (
                  <p className="text-center text-xs font-semibold text-muted" data-testid="speaking-card-credit-cost">
                    {isFreeCard ? 'No credit required for the free sample' : '1 card = 2 credits · charged only when graded'}
                  </p>
                )}
              </>
            )}
          </div>
        </div>
      </div>
    </>
  );
}
