'use client';

import { Suspense, use, useCallback, useEffect, useMemo, useState } from 'react';
import { useSearchParams } from 'next/navigation';
import Link from 'next/link';
import { AlertTriangle, BookOpen, CheckCircle2, FileText, MessageSquare, MinusCircle, RefreshCw, Target, XCircle } from 'lucide-react';
import { LearnerSurfaceSectionHeader } from '@/components/domain';
import { AnswerComparisonCard } from '@/components/domain/results/answer-comparison-card';
import { ReportAnswerControl } from '@/components/domain/results/report-answer-control';
import { ResultsScorePanel } from '@/components/domain/results/results-score-panel';
import { SourceEvidenceReasoning } from '@/components/domain/results/source-evidence-reasoning';
import { formatAnswerValue } from '@/lib/results/format-answer';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { EmptyState, ErrorState } from '@/components/ui/empty-error';
import { MotionItem, MotionSection } from '@/components/ui/motion-primitives';
import { Skeleton } from '@/components/ui/skeleton';
import { Tabs } from '@/components/ui/tabs';
import { InlineAlert, Toast } from '@/components/ui/alert';
import {
  getReadingAttemptReview,
  listReadingAnswerKeyReports,
  type ReadingAttemptReviewDto,
  type ReadingPartCode,
} from '@/lib/reading-authoring-api';
import { ReadingPdfViewer } from '@/components/domain/reading-pdf-viewer';
import { completeMockSection } from '@/lib/api';
import { readErrorMessage } from '@/lib/read-error-message';

type ReviewItem = ReadingAttemptReviewDto['items'][number];

/** F-070 — display labels for the stored confidence levels. */
const CONFIDENCE_LABELS: Record<string, string> = {
  Guessed: 'Guessed',
  Unsure: 'Unsure',
  FairlySure: 'Fairly sure',
  Certain: 'Certain',
};

type StatusFilter = 'all' | 'incorrect' | 'unanswered' | 'correct';

interface PendingMockCompletion {
  mockAttemptId: string;
  mockSectionId: string;
  rawScore: number;
  rawScoreMax: number;
  scaledScore: number | null;
  grade: string;
}

export default function ReadingPaperResultsPage({ params }: { params: Promise<{ paperId: string }> }) {
  return (
    <Suspense fallback={<><Skeleton className="h-64" /></>}>
      <ReadingPaperResultsContent params={params} />
    </Suspense>
  );
}

function ReadingPaperResultsContent({ params }: { params: Promise<{ paperId: string }> }) {
  const { paperId } = use(params);
  const search = useSearchParams();
  const attemptId = search?.get('attemptId') ?? '';
  const [review, setReview] = useState<ReadingAttemptReviewDto | null>(null);
  const [reportedQuestionIds, setReportedQuestionIds] = useState<Set<string>>(new Set());
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [activePart, setActivePart] = useState<ReadingPartCode | null>(null);
  const [filter, setFilter] = useState<StatusFilter>('all');
  const [papersOpen, setPapersOpen] = useState(false);
  const [errorBankToast, setErrorBankToast] = useState<string | null>(null);

  useEffect(() => {
    if (!attemptId) {
      setError('Missing Reading attempt.');
      setLoading(false);
      return;
    }

    let cancelled = false;
    (async () => {
      try {
        setLoading(true);
        setError(null);
        const data = await getReadingAttemptReview(attemptId);
        const loadedReports = await listReadingAnswerKeyReports(attemptId).catch(() => ({ items: [] }));
        if (!cancelled) {
          setReview(data);
          setActivePart(data.scope.parts[0] ?? null);
          setReportedQuestionIds(new Set((loadedReports.items ?? []).map((item) => item.questionId)));
        }
      } catch (err) {
        if (!cancelled) setError(readErrorMessage(err, 'Failed to load Reading review.'));
      } finally {
        if (!cancelled) setLoading(false);
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [attemptId]);

  useEffect(() => {
    if (!review || typeof window === 'undefined') return;
    const scrollToHash = () => {
      const targetId = window.location.hash.replace(/^#/, '');
      if (!targetId) return;

      window.requestAnimationFrame(() => {
        document.getElementById(targetId)?.scrollIntoView({ block: 'start' });
      });
    };

    scrollToHash();
    window.addEventListener('hashchange', scrollToHash);
    return () => window.removeEventListener('hashchange', scrollToHash);
  }, [review]);

  /**
   * Phase 6 closure — detect a pending mock-section-complete marker the
   * player wrote to sessionStorage on failure, and surface a retry CTA
   * here so the learner can re-fire the write without losing context.
   */
  const [pendingMockCompletion, setPendingMockCompletion] = useState<PendingMockCompletion | null>(null);
  const [mockRetryState, setMockRetryState] = useState<'idle' | 'retrying' | 'done' | 'error'>('idle');
  const [mockRetryError, setMockRetryError] = useState<string | null>(null);

  useEffect(() => {
    if (!attemptId || typeof window === 'undefined') return;
    try {
      const raw = window.sessionStorage.getItem(`oet-mock-section-complete-pending:${attemptId}`);
      if (!raw) return;
      const parsed = JSON.parse(raw) as PendingMockCompletion;
      if (parsed && typeof parsed.mockAttemptId === 'string' && typeof parsed.mockSectionId === 'string') {
        setPendingMockCompletion(parsed);
      }
    } catch { /* ignore corrupt marker */ }
  }, [attemptId]);

  const handleRetryMockCompletion = useCallback(async () => {
    if (!pendingMockCompletion || !attemptId) return;
    setMockRetryState('retrying');
    setMockRetryError(null);
    try {
      await completeMockSection(pendingMockCompletion.mockAttemptId, pendingMockCompletion.mockSectionId, {
        contentAttemptId: attemptId,
        rawScore: pendingMockCompletion.rawScore,
        rawScoreMax: pendingMockCompletion.rawScoreMax,
        scaledScore: pendingMockCompletion.scaledScore,
        grade: pendingMockCompletion.grade,
        evidence: { source: 'reading_results_retry' },
      });
      if (typeof window !== 'undefined') {
        window.sessionStorage.removeItem(`oet-mock-section-complete-pending:${attemptId}`);
      }
      setMockRetryState('done');
      setPendingMockCompletion(null);
    } catch (err) {
      setMockRetryState('error');
      setMockRetryError(err instanceof Error ? err.message : 'Retry failed.');
    }
  }, [attemptId, pendingMockCompletion]);

  const isMultiPart = (review?.scope.parts.length ?? 0) > 1;
  // Only the part being looked at feeds the filter counts and the list; a single-part review has no tabs at all.
  const partItems = useMemo(
    () => (review?.items ?? []).filter((item) => !isMultiPart || item.partCode === activePart),
    [review, isMultiPart, activePart],
  );
  const filterCounts = useMemo(() => ({
    all: partItems.length,
    incorrect: partItems.filter(isNeedsAttention).length,
    unanswered: partItems.filter((item) => item.status === 'unanswered').length,
    correct: partItems.filter((item) => item.status === 'correct').length,
  }), [partItems]);
  const visibleItems = useMemo(
    () => partItems.filter((item) => filter === 'all' || (filter === 'incorrect' ? isNeedsAttention(item) : item.status === filter)),
    [partItems, filter],
  );

  const summary = review?.summary;
  const hasApprovedConversion = review?.attempt.maxRawScore === 42
    && review?.attempt.scaledScore !== null
    && review?.attempt.scoreConversionTableVersionKey != null
    && review?.attempt.passed != null;
  const gradedItems = summary ? summary.correctCount + summary.incorrectCount + summary.unansweredCount : 0;
  const accuracyPct = summary && gradedItems > 0 ? (summary.correctCount / gradedItems) * 100 : 0;

  return (
    <>
      {/* pb-16 on phones: the floating assistant button sits just above the bottom nav, so the last card scrolls clear of it. */}
      <div className="learner-page-flow pb-16 lg:pb-0">
        {loading ? <Skeleton className="h-96" /> : null}
        {error ? <ErrorState message={error} /> : null}

        {pendingMockCompletion ? (
          <InlineAlert variant="warning">
            <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
              <p className="text-sm">
                Your Reading attempt is graded, but the mock dashboard did not
                receive the score on the first try. Click <strong>Retry mock
                completion</strong> to send it again.
              </p>
              <div className="flex flex-wrap items-center gap-2">
                <Button
                  type="button"
                  variant="primary"
                  size="sm"
                  onClick={() => void handleRetryMockCompletion()}
                  disabled={mockRetryState === 'retrying'}
                >
                  <RefreshCw className="h-4 w-4" aria-hidden />
                  {mockRetryState === 'retrying' ? 'Retrying…' : 'Retry mock completion'}
                </Button>
                <Button asChild variant="outline" size="sm">
                  <Link href={`/mocks/player/${pendingMockCompletion.mockAttemptId}`}>
                    Open mock dashboard
                  </Link>
                </Button>
              </div>
            </div>
            {mockRetryError ? (
              <p className="mt-2 text-xs text-danger-strong">{mockRetryError}</p>
            ) : null}
          </InlineAlert>
        ) : null}
        {mockRetryState === 'done' ? (
          <InlineAlert variant="success">
            Mock section marked complete. You can return to the mock dashboard.
          </InlineAlert>
        ) : null}

        {errorBankToast ? (
          <Toast message={errorBankToast} variant="success" onClose={() => setErrorBankToast(null)} />
        ) : null}

        {review && summary ? (
          <>
            {review.attempt.requiresAdminReview || summary.invalidCount > 0 ? (
              <InlineAlert variant="warning" data-testid="reading-admin-review-warning">
                One or more Reading answers were invalid for automated marking and require administrator review.
                The affected item is not treated as an ordinary incorrect answer, and no converted score is issued.
                {review.attempt.adminReviewReason ? ` Reason: ${review.attempt.adminReviewReason}.` : ''}
              </InlineAlert>
            ) : null}

            {/* 1 / Reading Performance Summary — the one place the score and the counts appear. */}
            <MotionSection delayIndex={0}>
              <ResultsScorePanel
                eyebrow={`Reading review · ${review.scope.label}`}
                icon={BookOpen}
                title={review.paper.title}
                subtitle={hasApprovedConversion
                  ? `${summary.rawScore}/${summary.maxRawScore} raw | ${review.attempt.scaledScore}/500 scaled`
                  : `${summary.rawScore}/${summary.maxRawScore} practice marks`}
                gaugeValue={accuracyPct}
                gaugeLabel="Accuracy"
                gaugeColor={hasApprovedConversion ? 'var(--color-success)' : 'var(--color-primary)'}
                grade={hasApprovedConversion ? { label: `Grade ${review.attempt.gradeLetter}`, tone: 'success' } : null}
                stats={[
                  { label: 'Correct', value: summary.correctCount, tone: 'success', icon: <CheckCircle2 /> },
                  { label: 'Incorrect', value: summary.incorrectCount, tone: 'danger', icon: <XCircle /> },
                  ...(summary.invalidCount > 0
                    ? [{ label: 'Invalid review', value: summary.invalidCount, tone: 'warning' as const, icon: <AlertTriangle /> }]
                    : []),
                  { label: 'Unanswered', value: summary.unansweredCount, tone: 'warning', icon: <MinusCircle /> },
                  {
                    label: hasApprovedConversion ? 'Scaled' : 'Raw score',
                    value: hasApprovedConversion ? `${review.attempt.scaledScore}/500` : `${summary.rawScore}/${summary.maxRawScore}`,
                    tone: 'info',
                    icon: <Target />,
                  },
                ]}
                aside={(
                  <div className="space-y-3">
                    <div className="rounded-xl border border-border bg-background-light p-4">
                      <Badge variant={hasApprovedConversion ? 'success' : 'info'}>
                        {hasApprovedConversion ? 'Owner-table conversion' : 'Raw practice marks'}
                      </Badge>
                      <p className="mt-3 text-sm leading-6 text-muted">
                        {hasApprovedConversion
                          ? `This result uses owner-approved conversion table ${review.attempt.scoreConversionTableVersionKey}.`
                          : 'Shown as raw marks: a scaled score is issued only for a complete 42-question paper with an owner-approved conversion table.'}
                      </p>
                      <p className="mt-3 border-t border-border pt-3 text-xs font-semibold leading-5 text-muted">
                        Practice Score — not an official OET result.
                      </p>
                      {review.timeUsed?.totalElapsedMs ? (
                        <p className="mt-2 text-xs leading-5 text-muted">
                          Time recorded: {formatMinutes(review.timeUsed.totalElapsedMs)}
                        </p>
                      ) : null}
                    </div>
                    <Button asChild variant="primary" size="sm">
                      <Link href="/reading">Back to Reading</Link>
                    </Button>
                  </div>
                )}
              />
            </MotionSection>

            {isMultiPart ? (
              <MotionSection delayIndex={1}>
                <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,11rem),1fr))] gap-3" data-testid="reading-part-split">
                  {review.partBreakdown.map((part) => (
                    <Card key={part.partCode} padding="sm" className="h-full">
                      <p className="eyebrow text-muted">Part {part.partCode}</p>
                      <p className="mt-1 text-2xl font-semibold tabular-nums text-navy">
                        {part.rawScore}<span className="text-base text-muted">/{part.maxRawScore}</span>
                      </p>
                      <p className="mt-1 text-xs tabular-nums text-muted">
                        {part.correctCount} correct · {part.incorrectCount} incorrect · {part.unansweredCount} unanswered
                      </p>
                    </Card>
                  ))}
                </div>
              </MotionSection>
            ) : null}

            {/* 2 / Question-by-Question Review */}
            <section id="item-review" className="space-y-4">
              <LearnerSurfaceSectionHeader
                eyebrow="Item review"
                title="Question-by-question review"
                description="Your answer beside the approved answer, with the exact wording from the paper and why it gives that answer."
              />

              {isMultiPart ? (
                <Tabs
                  ariaLabel="Reading parts"
                  activeTab={activePart ?? review.scope.parts[0]}
                  onChange={(id) => setActivePart(id as ReadingPartCode)}
                  tabs={review.scope.parts.map((code) => ({
                    id: code,
                    label: `Part ${code}`,
                    count: review.items.filter((item) => item.partCode === code).length,
                  }))}
                />
              ) : null}

              <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Filter questions">
                {([
                  ['all', 'All'],
                  ['incorrect', 'Incorrect'],
                  ['unanswered', 'Unanswered'],
                  ['correct', 'Correct'],
                ] as const).map(([value, label]) => (
                  <Button
                    key={value}
                    type="button"
                    size="sm"
                    variant={filter === value ? 'primary' : 'outline'}
                    aria-pressed={filter === value}
                    onClick={() => setFilter(value)}
                  >
                    {label} <span className="tabular-nums opacity-80">{filterCounts[value]}</span>
                  </Button>
                ))}
              </div>

              <p className="text-xs leading-5 text-muted" data-testid="reading-marking-strictness-disclosure">
                This platform grades minor spelling variations strictly to build exam-safe habits — some real OET examiners may allow minor variants at their discretion.
              </p>

              {/* F-070 — confidence vs accuracy. Rated answers only: an unrated answer is excluded rather than assumed
                  "unsure", and confident-but-wrong is the row to act on. */}
              {review.confidenceSummary && review.confidenceSummary.ratedCount > 0 ? (
                <Card data-testid="reading-confidence-summary">
                  <div className="flex flex-wrap items-center gap-2">
                    <Badge className="gap-1">Confidence vs accuracy</Badge>
                    <span className="text-xs text-muted">
                      {review.confidenceSummary.ratedCount} of {review.confidenceSummary.ratedCount + review.confidenceSummary.unratedCount} questions rated
                    </span>
                  </div>
                  <dl className="mt-3 grid grid-cols-2 gap-3 text-sm sm:grid-cols-4">
                    <div>
                      <dt className="text-xs text-muted">Confident &amp; right</dt>
                      <dd className="font-semibold tabular-nums text-navy">{review.confidenceSummary.confidentCorrect}</dd>
                    </div>
                    <div>
                      <dt className="text-xs text-muted">Confident &amp; wrong</dt>
                      <dd className="font-semibold tabular-nums text-danger-strong">{review.confidenceSummary.confidentWrong}</dd>
                    </div>
                    <div>
                      <dt className="text-xs text-muted">Unsure &amp; right</dt>
                      <dd className="font-semibold tabular-nums text-navy">{review.confidenceSummary.unsureCorrect}</dd>
                    </div>
                    <div>
                      <dt className="text-xs text-muted">Unsure &amp; wrong</dt>
                      <dd className="font-semibold tabular-nums text-navy">{review.confidenceSummary.unsureWrong}</dd>
                    </div>
                  </dl>
                  <p className="mt-3 text-xs text-muted">{review.confidenceSummary.note}</p>
                </Card>
              ) : null}

              {/* The only skill insight: groups of answered-but-wrong questions. Counts are not repeated here. */}
              {review.clusters.length > 0 ? (
                <details className="rounded-2xl border border-border bg-surface p-4" data-testid="reading-skill-insights">
                  <summary className="cursor-pointer text-sm font-semibold text-navy">Skills to practise</summary>
                  <ul className="mt-3 space-y-2 text-sm text-muted">
                    {review.clusters.map((cluster) => (
                      <li key={cluster.label}>
                        <span className="font-semibold text-navy">{humaniseSkill(cluster.label)}</span>
                        {' — '}
                        {cluster.questions.map((question) => question.label).join(', ')}
                      </li>
                    ))}
                  </ul>
                </details>
              ) : null}

              {visibleItems.length > 0 ? (
                <div className="space-y-3">
                  {visibleItems.map((item, index) => (
                    <MotionItem key={item.questionId} delayIndex={Math.min(index, 5)}>
                      <div id={`review-${item.questionId}`}>
                        <ReviewItemDetails
                          attemptId={attemptId}
                          item={item}
                          alreadyReported={reportedQuestionIds.has(item.questionId)}
                        />
                      </div>
                    </MotionItem>
                  ))}
                </div>
              ) : (
                <EmptyState
                  icon={<CheckCircle2 className="h-8 w-8 text-success-strong" aria-hidden />}
                  title={filter === 'all' ? 'No questions to show.' : 'No questions match this filter.'}
                />
              )}
            </section>

            {/* The question papers and saved highlights of the submitted parts only (read-only). */}
            {review.paperAssets.length > 0 && activePart ? (
              <details
                id="pdf-review"
                className="rounded-2xl border border-border bg-surface p-4"
                onToggle={(event) => setPapersOpen((event.currentTarget as HTMLDetailsElement).open)}
              >
                <summary className="flex cursor-pointer items-center gap-2 text-sm font-semibold text-navy">
                  <FileText className="h-4 w-4 text-muted" aria-hidden />
                  {isMultiPart ? `Part ${activePart} paper and my highlights` : 'Paper and my highlights'}
                </summary>
                {papersOpen ? (
                  <div className="mt-4">
                    <ReadingPdfViewer
                      key={activePart}
                      paperId={paperId}
                      partCode={activePart}
                      assets={review.paperAssets}
                      annotations={review.annotations}
                      readOnly
                    />
                  </div>
                ) : null}
              </details>
            ) : null}

            {review.feedback && review.feedback.length ? (
              <section id="tutor-feedback">
                <LearnerSurfaceSectionHeader
                  eyebrow="Tutor Feedback"
                  title="Notes from your reviewer"
                  description="Feedback left by an expert or admin on this attempt, scoped to the whole test, a section, a skill, or a single question."
                  className="mb-5"
                />
                <div className="space-y-3">
                  {review.feedback.map((entry, index) => (
                    <MotionItem key={entry.id} delayIndex={Math.min(index, 5)}>
                      <Card data-testid="reading-tutor-feedback">
                        <div className="flex flex-wrap items-center gap-2">
                          <Badge className="gap-1">
                            <MessageSquare className="h-3.5 w-3.5" aria-hidden />
                            {feedbackScopeLabel(entry.scope, entry.targetRef)}
                          </Badge>
                        </div>
                        <p className="mt-2 max-w-prose whitespace-pre-wrap text-sm leading-6 text-navy">{entry.feedbackText}</p>
                      </Card>
                    </MotionItem>
                  ))}
                </div>
              </section>
            ) : null}
          </>
        ) : null}
      </div>
    </>
  );
}

function ReviewItemDetails({
  attemptId,
  item,
  alreadyReported,
}: {
  attemptId: string;
  item: ReviewItem;
  alreadyReported: boolean;
}) {
  const invalid = item.status === 'invalid';
  const unanswered = item.status === 'unanswered';
  // An unanswered question is not a wrong answer: no miss diagnosis, no distractor, no "you chose" wording.
  const missReason = invalid
    ? { title: 'Invalid for automated marking', detail: 'Multiple options were persisted for this single-answer question. An administrator must review it before any converted score can be issued.' }
    : item.status === 'incorrect' && item.missReason ? missReasonLabel(item.missReason) : null;
  const distractor = item.status === 'incorrect' && item.selectedDistractorCategory
    ? distractorCategoryLabel(item.selectedDistractorCategory)
    : null;
  const timeMs = typeof item.totalElapsedMs === 'number' && item.totalElapsedMs > 0
    ? item.totalElapsedMs
    : typeof item.elapsedMs === 'number' && item.elapsedMs > 0
      ? item.elapsedMs
      : null;
  // F-070 — the learner's own rating for this question, and the one case worth flagging in place.
  const confidenceLabel = item.confidence ? CONFIDENCE_LABELS[item.confidence] ?? null : null;
  const confidentWrong = confidenceLabel !== null
    && item.status === 'incorrect'
    && (item.confidence === 'FairlySure' || item.confidence === 'Certain');

  return (
    <AnswerComparisonCard
      testId={`reading-review-item-${item.questionId}`}
      label={`Part ${item.partCode} · Question ${item.questionNumber}`}
      stem={item.stem}
      isCorrect={item.isCorrect}
      invalid={invalid}
      unanswered={unanswered}
      yourAnswer={unanswered ? 'Not answered' : describeAnswer(item.userAnswer, item)}
      correctAnswer={item.correctAnswer ? describeAnswer(item.correctAnswer, item) : null}
      pointsEarned={item.pointsEarned}
      maxPoints={item.maxPoints}
      timeMs={timeMs}
      missReason={missReason}
      missReasonTestId={item.missReason && item.status === 'incorrect' ? `reading-miss-${item.missReason}` : undefined}
      distractor={distractor}
    >
      {confidenceLabel ? (
        <p className="text-xs text-muted" data-testid="reading-confidence">
          You rated this <span className="font-semibold text-navy">{confidenceLabel}</span>
          {confidentWrong ? ' — worth a second look: you were confident but this one was wrong.' : ''}
        </p>
      ) : null}
      <SourceEvidenceReasoning reasoning={item.reasoning ?? null} questionType={item.questionType} />
      <ReportAnswerControl
        assessment="reading"
        attemptId={attemptId}
        questionId={item.questionId}
        alreadyReported={alreadyReported}
      />
    </AnswerComparisonCard>
  );
}

/** An incorrect answer, or one held for administrator review: both are listed under the "Incorrect" filter. */
function isNeedsAttention(item: ReviewItem): boolean {
  return item.status === 'incorrect' || item.status === 'invalid';
}

/** The option letters in an answer value ("B", "B, D", ["B"]) — empty for free text. */
function choiceKeys(value: unknown): string[] {
  const parts = (Array.isArray(value) ? value : [value])
    .flatMap((part) => (typeof part === 'string' ? part.split(/[,;\s]+/) : []));
  return parts
    .map((part) => part.trim())
    .filter((part) => /^[A-Za-z]$/.test(part))
    .map((part) => part.toUpperCase());
}

/** "B — option text" for a multiple-choice answer, "Text C" for matching, the plain answer otherwise. */
function describeAnswer(value: unknown, item: ReviewItem): string {
  const isChoice = item.questionType === 'MultipleChoice3'
    || item.questionType === 'MultipleChoice4'
    || item.questionType === 'MultipleChoiceFlexible'
    || item.questionType === 'MatchingTextReference';
  if (isChoice) {
    const keys = choiceKeys(value);
    if (keys.length > 0) {
      return keys
        .map((key) => {
          if (item.questionType === 'MatchingTextReference') return `Text ${key}`;
          const option = item.options.find((candidate) => candidate.key.toUpperCase() === key);
          return option?.text ? `${key} — ${option.text}` : key;
        })
        .join(', ');
    }
  }

  return formatAnswerValue(value);
}

function formatMinutes(ms: number): string {
  const minutes = Math.max(1, Math.round(ms / 60000));
  return `${minutes} min`;
}

/** "writer_attitude" or "SentenceCompletion" -> "Writer attitude". */
function humaniseSkill(raw: string): string {
  const spaced = raw.replace(/[_-]+/g, ' ').replace(/([a-z])([A-Z])/g, '$1 $2').trim().toLowerCase();
  return spaced.length > 0 ? spaced[0].toUpperCase() + spaced.slice(1) : raw;
}

function missReasonLabel(reason: string): { title: string; detail?: string } {
  switch (reason) {
    case 'number_form':
      return {
        title: 'Incorrect answer form',
        detail: 'The answer used the wrong singular, plural, or number form required by the question.',
      };
    case 'spelling':
      return {
        title: 'Spelling caused this miss',
        detail: 'Your answer matched the meaning but the spelling did not match the accepted key. Reading answers are graded on exact spelling.',
      };
    case 'incomplete':
      return { title: 'Incomplete answer', detail: 'Part of the required answer was missing.' };
    case 'distractor':
      return { title: 'Chose a distractor', detail: 'The option you selected was a deliberate trap rather than the correct answer.' };
    case 'wrong_text':
      return { title: 'Answer from the wrong text', detail: 'Your answer came from a different part or text than the question asked about.' };
    case 'wrong':
      return { title: 'Incorrect answer' };
    default:
      return { title: 'Needs review' };
  }
}

function distractorCategoryLabel(category: string): string {
  switch (category) {
    case 'Opposite':
      return 'Opposite meaning';
    case 'TooBroad':
      return 'Too broad / over-generalised';
    case 'TooSpecific':
      return 'Too specific';
    case 'WrongSpeaker':
      return 'Wrong speaker or source';
    case 'NotInText':
      return 'Not in the text';
    case 'DistortedDetail':
      return 'Distorted detail';
    case 'OutOfScope':
      return 'Out of scope / off topic';
    default:
      return category;
  }
}

function feedbackScopeLabel(scope: string, targetRef: string | null): string {
  switch (scope) {
    case 'test':
      return 'Whole test';
    case 'section':
      return targetRef ? `Section ${targetRef}` : 'Section';
    case 'skill':
      return targetRef ? `Skill: ${targetRef}` : 'Skill';
    case 'question':
      return targetRef ? `Question ${targetRef}` : 'Question';
    default:
      return scope;
  }
}
