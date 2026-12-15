'use client';

/**
 * Speaking module rebuild (2026-06-11 spec).
 *
 * Results page for the two-card Speaking exam. v1.1 AI-mode exams show the
 * calibrated practice report; live-tutor exams remain pending until a tutor
 * submits. Legacy sessions retain their existing result fallback.
 *
 * 1 Oct 2026: each card's wording follows what it handed in (a live-conversation
 * transcript or a recording, see lib/speaking/input-kind.ts), the band shows its
 * label rather than the raw code, and an exam that expired or was cancelled says
 * so instead of polling forever.
 */
import { useCallback, useEffect, useRef, useState } from 'react';
import { useParams } from 'next/navigation';
import Link from 'next/link';
import { Loader2, Mic } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { ResultsScorePanel } from '@/components/domain/results/results-score-panel';
import { CriterionScoreRow } from '@/components/domain/results/criterion-score-row';
import { cn } from '@/lib/utils';
import {
  getSpeakingExamResults,
  retrySpeakingExamCombinedAssessment,
  type SpeakingExamResults,
} from '@/lib/api/speaking-exams';
import { ApiError } from '@/lib/api';
import { CRITERION_LABEL, readinessBandLabel } from '@/lib/api/speaking-assessments';
import {
  getSpeakingSessionResults,
  getSpeakingSessionTranscript,
  runAiAssessment,
  type SpeakingSessionResultsStatus,
  type SpeakingTranscriptPayload,
} from '@/lib/api/speaking-sessions';
import {
  getSpeakingSimulationV11Assessment,
  getSpeakingSimulationV11CombinedAssessment,
  runSpeakingSimulationV11CombinedAssessment,
  type SpeakingSimulationV11AssessmentResponse,
} from '@/lib/api/speaking-simulation-v11';
import { SpeakingSimulationV11ReportView } from '@/components/domain/speaking/SpeakingSimulationV11ReportView';
import { DualAssessmentColumn } from '@/components/domain/speaking/DualAssessmentColumn';
import {
  commonInputKind,
  gradeFailedSavedCopy,
  gradingSlowSavedCopy,
  speakingInputKind,
} from '@/lib/speaking/input-kind';
import { CountUp } from '@/components/ui/count-up';
import { oetReportedGradeFromScaled } from '@/lib/scoring';
import {
  isProvisionalScore,
  PROVISIONAL_SCORE_BODY,
  PROVISIONAL_SCORE_TITLE,
} from '@/lib/speaking/score-label';

const POLL_INTERVAL_MS = 4_000;
/** ~10 minutes of polling, then "Check again" (the result persists server-side). */
const MAX_POLLS = 150;

const bandLabel = (code: string) => readinessBandLabel(code);

/** The criterion's name as a candidate knows it, never a camel-case code. */
const criterionName = (code: string) =>
  (CRITERION_LABEL as Record<string, string>)[code]
  ?? code.replace(/([A-Z])/g, ' $1').replace(/^./, (m) => m.toUpperCase()).trim();

/** Same tones as the per-attempt result page: green from the pass line up, amber just under it, red below. */
const bandTone = (code: string): 'success' | 'warning' | 'danger' =>
  code === 'strong' || code === 'exam_ready' ? 'success' : code === 'borderline' ? 'warning' : 'danger';

function ExamResultsLinks() {
  return (
    <div className="mt-6 flex flex-wrap justify-center gap-3">
      <Button asChild variant="outline">
        <Link href="/speaking">Back to Speaking</Link>
      </Button>
      <Button asChild variant="outline">
        <Link href="/submissions">View history</Link>
      </Button>
    </div>
  );
}

export default function SpeakingExamResultsPage() {
  const params = useParams<{ id: string }>();
  const examId = params?.id ?? '';
  const [results, setResults] = useState<SpeakingExamResults | null>(null);
  const [v11Cards, setV11Cards] = useState<Record<string, SpeakingSimulationV11AssessmentResponse>>({});
  const [v11Transcripts, setV11Transcripts] = useState<Record<string, SpeakingTranscriptPayload | null>>({});
  const [v11Combined, setV11Combined] = useState<SpeakingSimulationV11AssessmentResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [cardStatus, setCardStatus] = useState<Record<string, SpeakingSessionResultsStatus | null>>({});
  const [pollCount, setPollCount] = useState(0);
  const [retryingSessionId, setRetryingSessionId] = useState<string | null>(null);
  const [retryError, setRetryError] = useState<{ sessionId: string; message: string } | null>(null);
  const requestedCardAssessmentsRef = useRef(new Set<string>());
  const requestedCombinedRef = useRef(false);
  const [retryingCombined, setRetryingCombined] = useState(false);
  const [combinedRetryError, setCombinedRetryError] = useState<string | null>(null);

  const refresh = useCallback(async (poll = false) => {
    if (!examId) return;
    try {
      const r = await getSpeakingExamResults(examId);
      setResults(r);
      const isAiExam = r.mode === 'ai';
      const canAssessV11 = isAiExam && r.state === 'completed';
      const cardDetails = await Promise.all(
        r.cards.map(async (card) => {
          if (!card.sessionId) return null;
          const gradingStatus = await getSpeakingSessionResults(card.sessionId).catch(() => null);
          // v1.1 report endpoints exist only for v1.1-scored cards.
          const usesV11 = gradingStatus?.usesV11 === true;
          if (canAssessV11 && gradingStatus?.assessmentState === 'processing'
            && !requestedCardAssessmentsRef.current.has(card.sessionId)) {
            // Make sure grading is running (idempotent; the worker normally
            // already has it). Not awaited: grading takes minutes, and the
            // server keeps going after the browser stops waiting.
            requestedCardAssessmentsRef.current.add(card.sessionId);
            void runAiAssessment(card.sessionId).catch(() => undefined);
          }
          // A poll of a card still being graded asks only the lean status above: it has no report yet, and its
          // transcript only shows inside one. The full set is loaded once the status moves on.
          if (poll && gradingStatus?.assessmentState === 'processing') {
            return { sessionId: card.sessionId, assessment: null, transcript: undefined, gradingStatus, usesV11 };
          }
          const [assessment, transcriptResponse] = await Promise.all([
            usesV11 ? getSpeakingSimulationV11Assessment(card.sessionId).catch(() => null) : null,
            getSpeakingSessionTranscript(card.sessionId).catch(() => null),
          ]);
          return {
            sessionId: card.sessionId,
            assessment,
            transcript: transcriptResponse?.transcript ?? null,
            gradingStatus,
            usesV11,
          };
        }),
      );
      const nextCards: Record<string, SpeakingSimulationV11AssessmentResponse> = {};
      const nextTranscripts: Record<string, SpeakingTranscriptPayload | null> = {};
      const nextStatus: Record<string, SpeakingSessionResultsStatus | null> = {};
      for (const item of cardDetails) {
        if (!item) continue;
        if (item.assessment) nextCards[item.sessionId] = item.assessment;
        if (item.transcript !== undefined) nextTranscripts[item.sessionId] = item.transcript;
        nextStatus[item.sessionId] = item.gradingStatus;
      }
      setCardStatus(nextStatus);
      setV11Cards(nextCards);
      setV11Transcripts((current) => ({ ...current, ...nextTranscripts }));

      const anyV11 = cardDetails.some((item) => item?.usesV11);
      let combined = anyV11 ? await getSpeakingSimulationV11CombinedAssessment(examId).catch(() => null) : null;
      const completeCards = Object.values(nextCards).filter((item) => item.status === 'Complete');
      if (!combined && canAssessV11 && completeCards.length === 2 && !requestedCombinedRef.current) {
        const assessedCombined = await runSpeakingSimulationV11CombinedAssessment(examId).catch((err: unknown) => {
          // 409 = this report is retired; asking again on every poll would only answer 409 again.
          if (err instanceof ApiError && err.status === 409) requestedCombinedRef.current = true;
          return null;
        });
        if (assessedCombined) {
          requestedCombinedRef.current = true;
          combined = assessedCombined;
        }
      }
      setV11Combined(combined);
      setError(null);
    } catch (err) {
      setError(err instanceof ApiError ? err.userMessage : 'Could not load results.');
    } finally {
      setLoading(false);
    }
  }, [examId]);

  useEffect(() => {
    void refresh();
  }, [refresh]);

  const done = Boolean(v11Combined) || results?.overallStatus === 'scored';
  // An exam that expired or was cancelled never gets a score, so there is nothing to wait for.
  const notCompleted = results?.state === 'expired' || results?.state === 'cancelled';
  const pollCapped = pollCount >= MAX_POLLS;

  // Poll until the combined result is in, then stop; capped so a stuck grade
  // becomes "Check again" rather than an endless spinner.
  useEffect(() => {
    if (done || notCompleted || pollCapped) return;
    const timer = window.setTimeout(() => {
      setPollCount((count) => count + 1);
      void refresh(true);
    }, POLL_INTERVAL_MS);
    return () => window.clearTimeout(timer);
  }, [done, notCompleted, pollCapped, pollCount, refresh]);

  const retryCard = async (sessionId: string) => {
    setRetryingSessionId(sessionId);
    setRetryError(null);
    try {
      await runAiAssessment(sessionId);
    } catch (err) {
      // The browser giving up waiting (code request_timeout) is not a failure: grading keeps running on
      // the server and the next poll shows it. Any other error is shown.
      if (!(err instanceof ApiError && err.code === 'request_timeout')) {
        setRetryError({
          sessionId,
          message: err instanceof ApiError ? err.userMessage : 'Could not restart grading. Please try again.',
        });
        setRetryingSessionId(null);
        return;
      }
    }
    // Keep what the card handed in, or its wording flips to the neutral variant until the next poll.
    setCardStatus((current) => ({
      ...current,
      [sessionId]: { inputKind: current[sessionId]?.inputKind, assessmentState: 'processing', retryable: false, failureReason: null },
    }));
    setPollCount(0);
    setRetryingSessionId(null);
  };

  // The whole-test judgement failed: put it back in the queue (no charge) and watch for it again.
  const retryCombined = async () => {
    setRetryingCombined(true);
    setCombinedRetryError(null);
    try {
      await retrySpeakingExamCombinedAssessment(examId);
      setPollCount(0);
      void refresh();
    } catch (err) {
      setCombinedRetryError(err instanceof ApiError ? err.userMessage : 'Could not restart grading. Please try again.');
    } finally {
      setRetryingCombined(false);
    }
  };

  // What a card handed in decides its wording; a tutor room is always recorded.
  const kindOf = (sessionId: string) => speakingInputKind(results?.mode === 'live_tutor', cardStatus[sessionId]?.inputKind);

  const failedCards = (results?.cards ?? []).filter((card) => {
    const status = card.sessionId ? cardStatus[card.sessionId] : null;
    return status?.assessmentState === 'failed';
  });
  const gradingNotices = failedCards.length > 0 || (pollCapped && !done) ? (
    <div className="mb-4 space-y-2" data-testid="speaking-exam-grading-notices">
      {failedCards.map((card) => {
        const status = cardStatus[card.sessionId];
        return (
          <div key={card.sessionId} className="rounded-xl border border-danger/30 bg-danger/10 p-4 text-sm text-navy" role="alert">
            <p className="font-semibold">Card {card.cardNumber === 1 ? 'A' : 'B'}: grading could not be completed</p>
            <p className="mt-1">{status?.failureReason ?? gradeFailedSavedCopy(kindOf(card.sessionId))}</p>
            {status?.retryable ? (
              <Button className="mt-3" size="sm" onClick={() => void retryCard(card.sessionId)} disabled={retryingSessionId === card.sessionId}>
                {retryingSessionId === card.sessionId ? <Loader2 className="mr-1.5 h-3.5 w-3.5 animate-spin" aria-hidden /> : null}
                Try grading again
              </Button>
            ) : null}
            {retryError && retryError.sessionId === card.sessionId ? (
              <p className="mt-2 font-medium text-danger-strong">{retryError.message}</p>
            ) : null}
          </div>
        );
      })}
      {pollCapped && !done ? (
        <div className="rounded-xl border border-border bg-surface p-4 text-sm text-muted">
          <p>{gradingSlowSavedCopy((results?.cards ?? []).map((card) => kindOf(card.sessionId)))}</p>
          <Button className="mt-3" size="sm" variant="outline" onClick={() => { setPollCount(0); void refresh(); }}>
            Check again
          </Button>
        </div>
      ) : null}
    </div>
  ) : null;

  if (loading) {
    return (
      <div className="flex min-h-[60vh] items-center justify-center">
        <Loader2 className="h-6 w-6 animate-spin text-muted" />
      </div>
    );
  }

  if (error && !results) {
    return (
      <div className="mx-auto max-w-lg py-6 text-center">
        <p className="text-sm text-danger-strong">{error}</p>
        <Button className="mt-4" variant="outline" onClick={() => void refresh()}>
          Retry
        </Button>
      </div>
    );
  }

  if (!results) return null;

  if (notCompleted) {
    return (
      <div className="mx-auto max-w-2xl">
        <h1 className="text-xl font-semibold text-foreground">Speaking exam results</h1>
        <InlineAlert
          variant="info"
          live="polite"
          title="This exam was not completed."
          className="mt-4"
          action={(
            <Button asChild size="sm">
              <Link href="/speaking/exam">Start a new exam</Link>
            </Button>
          )}
        >
          There is no combined result for it. You can start a new exam whenever you are ready.
        </InlineAlert>
        <ExamResultsLinks />
      </div>
    );
  }

  const firstCardSessionId = results.cards.find((card) => card.sessionId)?.sessionId ?? examId;
  if (v11Combined) {
    return (
      <div className="mx-auto max-w-5xl">
        <SpeakingSimulationV11ReportView
          sessionId={firstCardSessionId}
          response={v11Combined}
          transcriptsBySessionId={v11Transcripts}
          title="Full Speaking mock report"
          inputKind={commonInputKind(results.cards.filter((card) => card.sessionId).map((card) => kindOf(card.sessionId)))}
        />
        <ExamResultsLinks />
      </div>
    );
  }

  const firstV11Entry = results.cards
    .map((card) => card.sessionId ? [card.sessionId, v11Cards[card.sessionId]] as const : null)
    .find((entry): entry is readonly [string, SpeakingSimulationV11AssessmentResponse] => Boolean(entry?.[1]));
  if (firstV11Entry) {
    const [firstV11SessionId, firstV11Card] = firstV11Entry;
    return (
      <div className="mx-auto max-w-5xl">
        {gradingNotices}
        <SpeakingSimulationV11ReportView
          sessionId={firstV11SessionId}
          response={firstV11Card}
          transcript={v11Transcripts[firstV11SessionId]}
          title="Speaking card report"
          inputKind={kindOf(firstV11SessionId)}
        />
        <ExamResultsLinks />
      </div>
    );
  }

  const pending = results.overallStatus !== 'scored';
  const awaitingTutor = results.overallStatus === 'awaiting_tutor';
  // Owner spec 4 Oct 2026: a Full Mock is judged as ONE performance. While that judgement is running (or has failed)
  // the role-plays' own numbers are not shown, so a card number is never mistaken for the result.
  const combinedState = results.combinedState ?? null;
  const combinedPending = combinedState === 'pending';
  const combinedFailed = combinedState === 'failed';
  const showCardScores = !combinedPending && !combinedFailed;
  const band = results.readinessBand || null;
  const bandColour = band ? bandTone(band) : 'success';
  // The badge is the OET letter for the reported score (never B+), not the readiness band.
  const gradeLetter = typeof results.combinedScaledScore === 'number'
    ? results.grade ?? oetReportedGradeFromScaled(results.combinedScaledScore)
    : null;

  return (
    <div className="mx-auto max-w-2xl">
      {/* One h1 per page: once scored, the score panel's title is the heading. */}
      {pending ? <h1 className="text-xl font-semibold text-foreground">Speaking exam results</h1> : null}
      <div className="mt-4">{gradingNotices}</div>

      {combinedFailed ? (
        <div
          className="mt-4 rounded-xl border border-danger/30 bg-danger/10 p-4 text-sm text-navy"
          role="alert"
          data-testid="speaking-exam-combined-failed"
        >
          <p className="font-semibold">We couldn&apos;t finish assessing your whole test</p>
          <p className="mt-1">Both role-plays are saved and graded. You won&apos;t be charged again.</p>
          <Button className="mt-3" size="sm" onClick={() => void retryCombined()} disabled={retryingCombined}>
            {retryingCombined ? <Loader2 className="mr-1.5 h-3.5 w-3.5 animate-spin" aria-hidden /> : null}
            Try again
          </Button>
          {combinedRetryError ? <p className="mt-2 font-medium text-danger-strong">{combinedRetryError}</p> : null}
        </div>
      ) : null}

      {pending && combinedFailed ? null : pending ? (
        <div className="mt-4 rounded-xl border border-border bg-surface p-5">
          <div className="flex items-center gap-2 text-sm text-muted">
            <Loader2 className="h-4 w-4 animate-spin" />
            {awaitingTutor
              ? 'Your tutor is marking this exam. Your result will appear here once marking is complete.'
              : combinedPending
                ? 'Both role-plays are graded. We are now assessing them together as one test… this can take a few minutes. This page refreshes automatically.'
                : 'Scoring your exam… this can take a few minutes. This page refreshes automatically.'}
          </div>
        </div>
      ) : (
        <div className="mt-4">
          <ResultsScorePanel
            eyebrow="Speaking exam"
            icon={Mic}
            title="Combined result"
            subtitle={band ? `Readiness band: ${bandLabel(band)}` : undefined}
            gaugeValue={typeof results.combinedScaledScore === 'number' ? (results.combinedScaledScore / 500) * 100 : 0}
            gaugeCenter={
              typeof results.combinedScaledScore === 'number'
                ? <CountUp value={results.combinedScaledScore} className="text-2xl font-black text-navy dark:text-white" />
                : <span className="text-sm font-semibold text-muted">Not scored</span>
            }
            gaugeLabel="/ 500"
            gaugeColor={`var(--color-${bandColour})`}
            grade={gradeLetter ? { label: `Grade ${gradeLetter}`, tone: bandColour } : null}
            stats={results.cards.map((card) => ({
              label: `Card ${card.cardNumber === 1 ? 'A' : 'B'}`,
              value: card.assessment && showCardScores ? `${card.assessment.estimatedScaledScore}/500` : 'Not available',
              tone: 'info' as const,
            }))}
          />
          <div
            className="mt-4 rounded-xl border border-warning/30 bg-warning/10 p-4 text-sm text-navy"
            role="note"
            aria-label="Speaking assessment advisory"
          >
            <p className="text-xs leading-relaxed text-muted">
              Use it to see how ready you are. Official OET results can only be obtained from an OET test session.
            </p>
            {isProvisionalScore(results.scoreLabel) ? (
              <p className="mt-2 text-xs leading-relaxed text-navy" data-testid="speaking-score-provisional">
                <span className="font-semibold text-warning-strong">{PROVISIONAL_SCORE_TITLE}.</span>{' '}
                {PROVISIONAL_SCORE_BODY}
              </p>
            ) : null}
          </div>
          {results.combinedAssessment ? (
            <div className="mt-4" data-testid="speaking-exam-combined-assessment">
              <DualAssessmentColumn
                kind="ai"
                title="Your whole test"
                assessment={results.combinedAssessment}
                showScore={false}
                showReadinessBand={false}
              />
            </div>
          ) : null}
        </div>
      )}

      <div className="mt-6 space-y-4">
        {results.cards.map((card) => (
          <section key={card.cardNumber} className="rounded-xl border border-border bg-surface p-5">
            <div className="flex items-center justify-between">
              <h2 className="text-sm font-semibold text-foreground">
                Card {card.cardNumber === 1 ? 'A' : 'B'}
              </h2>
              <span
                className={cn(
                  'rounded-full px-2.5 py-0.5 text-xs font-medium',
                  card.status === 'scored'
                    ? 'bg-success/10 text-success-strong'
                    : 'bg-warning/10 text-warning-strong',
                )}
              >
                {card.status === 'scored'
                  ? 'Scored'
                  : card.status === 'awaiting_tutor'
                    ? 'Awaiting tutor'
                    : 'Processing'}
              </span>
            </div>

            {card.assessment && showCardScores ? (
              <div className="mt-3 space-y-3">
                <div className="flex items-baseline gap-2">
                  <span className="text-2xl font-bold tabular-nums text-foreground">
                    {card.assessment.estimatedScaledScore}
                  </span>
                  <span className="text-sm text-muted">/ 500</span>
                  <span className="ml-auto eyebrow text-muted">
                    Band: {bandLabel(card.assessment.readinessBand)}
                  </span>
                </div>
                {card.assessment.overallSummary ? (
                  <p className="text-sm leading-relaxed text-muted">
                    {card.assessment.overallSummary}
                  </p>
                ) : null}
                <div className="grid grid-cols-1 gap-2 sm:grid-cols-2">
                  {Object.entries(card.assessment.criterionScores).map(([code, c]) => (
                    <CriterionScoreRow
                      key={code}
                      label={criterionName(code)}
                      score={c.score}
                      max={c.maxScore}
                    />
                  ))}
                </div>
              </div>
            ) : (
              <p className="mt-3 text-sm text-muted">
                {card.status === 'scored' && !showCardScores
                  ? 'Graded. Its numbers appear here once your whole test has been assessed.'
                  : 'Not yet available.'}
              </p>
            )}

            {card.sessionId ? (
              <div className="mt-4">
                <Button asChild variant="outline" size="sm">
                  <Link href={`/speaking/sessions/${encodeURIComponent(card.sessionId)}/results`}>View details and transcript</Link>
                </Button>
              </div>
            ) : null}
          </section>
        ))}
      </div>

      <ExamResultsLinks />
    </div>
  );
}
