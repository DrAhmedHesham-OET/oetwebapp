'use client';

import { Suspense, use, useCallback, useEffect, useState } from 'react';
import { useSearchParams } from 'next/navigation';
import Link from 'next/link';
import { AlertTriangle, BookOpen, CheckCircle2, MessageSquare, MinusCircle, RefreshCw, Target, XCircle } from 'lucide-react';
import { LearnerSurfaceSectionHeader } from '@/components/domain';
import { MarkdownContent } from '@/components/ui/markdown-content';
import { AnswerComparisonCard } from '@/components/domain/results/answer-comparison-card';
import { ReportAnswerControl } from '@/components/domain/results/report-answer-control';
import { GroundedReadingPassageQna } from '@/components/domain/results/grounded-reading-passage-qna';
import { ResultsScorePanel } from '@/components/domain/results/results-score-panel';
import { ScoreBandGraph } from '@/components/domain/results/score-band-graph';
import { ScoreConversionEvidence } from '@/components/domain/results/score-conversion-evidence';
import { TimeUsedSummary } from '@/components/domain/results/time-used-summary';
import { formatAnswerValue } from '@/lib/results/format-answer';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { CountUp } from '@/components/ui/count-up';
import { EmptyState, ErrorState } from '@/components/ui/empty-error';
import { MotionItem, MotionSection } from '@/components/ui/motion-primitives';
import { Skeleton } from '@/components/ui/skeleton';
import { InlineAlert, Toast } from '@/components/ui/alert';
import {
  getReadingAttemptAiExplanation,
  getReadingAttemptReview,
  getReadingPaperAnnotations,
  getReadingStructureLearner,
  listReadingAnswerKeyReports,
  type ReadingGroundedAiExplanationDto,
  type ReadingAttemptReviewDto,
  type ReadingLearnerStructureDto,
  type ReadingPaperAnnotationDto,
} from '@/lib/reading-authoring-api';
import { ReadingPdfViewer } from '@/components/domain/reading-pdf-viewer';
import { completeMockSection } from '@/lib/api';
import { readErrorMessage } from '@/lib/read-error-message';

/**
 * The backend post-submit review payload returns a few fields that are not
 * yet in the shared {@link ReadingAttemptReviewDto} (policy-gated answer keys,
 * timing, distractor + miss diagnostics, and tutor feedback). We extend the
 * shape locally and only ever render a field when the API actually supplies
 * it — never fabricated. Answer keys / explanations are gated server-side.
 */
type ReviewItem = ReadingAttemptReviewDto['items'][number] & {
  passageId?: string | null;
  correctAnswer?: string | null;
  explanationMarkdown?: string | null;
  selectedDistractorCategory?: string | null;
  missReason?: string | null;
  evidenceSentence?: string | null;
  elapsedMs?: number | null;
  totalElapsedMs?: number | null;
  boxExplanations?: Record<string, string> | null;
};

type PartBreakdownEntry = ReadingAttemptReviewDto['partBreakdown'][number] & {
  accuracyPercent?: number | null;
};

/** F-070 — display labels for the stored confidence levels. */
const CONFIDENCE_LABELS: Record<string, string> = {
  Guessed: 'Guessed',
  Unsure: 'Unsure',
  FairlySure: 'Fairly sure',
  Certain: 'Certain',
};

interface TutorFeedbackEntry {
  id: string;
  scope: string;
  targetRef: string | null;
  feedbackText: string;
  createdAt: string;
  updatedAt: string;
}

type ReadingReviewData = Omit<ReadingAttemptReviewDto, 'items' | 'partBreakdown'> & {
  items: ReviewItem[];
  partBreakdown: PartBreakdownEntry[];
  feedback?: TutorFeedbackEntry[];
};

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
  const [review, setReview] = useState<ReadingReviewData | null>(null);
  const [structure, setStructure] = useState<ReadingLearnerStructureDto | null>(null);
  const [pdfAnnotations, setPdfAnnotations] = useState<ReadingPaperAnnotationDto[]>([]);
  const [reportedQuestionIds, setReportedQuestionIds] = useState<Set<string>>(new Set());
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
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
        const [loadedStructure, loadedAnnotations, loadedReports] = await Promise.all([
          getReadingStructureLearner(paperId).catch(() => null),
          getReadingPaperAnnotations(paperId).catch(() => [] as ReadingPaperAnnotationDto[]),
          listReadingAnswerKeyReports(attemptId).catch(() => ({ items: [] })),
        ]);
        if (!cancelled) {
          setReview(data as ReadingReviewData);
          setStructure(loadedStructure);
          setPdfAnnotations(loadedAnnotations);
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

  useEffect(() => {
    if (!review) return;
    // TODO: wire up when API returns errorBankCleared count on review items
    // const cleared = review.items.filter(i => i.errorBankCleared).length;
    // if (cleared > 0) setErrorBankToast(`✓ ${cleared} error bank ${cleared === 1 ? 'entry' : 'entries'} resolved`);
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

  const raw = review?.attempt.rawScore ?? 0;
  const scaled = review?.attempt.scaledScore ?? null;
  const hasApprovedConversion = review?.attempt.maxRawScore === 42
    && scaled !== null
    && review?.attempt.scoreConversionTableVersionKey != null
    && review?.attempt.passed != null;

  const partTotals = (review?.partBreakdown ?? []).reduce(
    (acc, part) => ({
      correct: acc.correct + part.correctCount,
      incorrect: acc.incorrect + part.incorrectCount,
      invalid: acc.invalid + (part.invalidCount ?? 0),
      unanswered: acc.unanswered + part.unansweredCount,
    }),
    { correct: 0, incorrect: 0, invalid: 0, unanswered: 0 },
  );
  const gradedItems = partTotals.correct + partTotals.incorrect + partTotals.unanswered;
  const accuracyPct = gradedItems > 0 ? (partTotals.correct / gradedItems) * 100 : 0;
  const nextAction = {
        label: 'Back to Reading',
        href: '/reading',
        title: hasApprovedConversion ? 'Review your Reading result' : 'Keep sharpening this cluster',
        desc: hasApprovedConversion
          ? 'Review missed clusters, then start another structured Reading paper.'
          : 'Repeat the same skill, then return to a full Reading paper.',
      };

  return (
    <>
      <div className="learner-page-flow">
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

        {review ? (
          <>
            {review.attempt.requiresAdminReview || partTotals.invalid > 0 ? (
              <InlineAlert variant="warning" data-testid="reading-admin-review-warning">
                One or more Reading answers were invalid for automated marking and require administrator review.
                The affected item is not treated as an ordinary incorrect answer, and no converted score is issued.
                {review.attempt.adminReviewReason ? ` Reason: ${review.attempt.adminReviewReason}.` : ''}
              </InlineAlert>
            ) : null}
            <MotionSection delayIndex={0}>
              <ResultsScorePanel
                eyebrow="Reading review"
                icon={BookOpen}
                title={review.paper.title}
                subtitle={!hasApprovedConversion
                  ? `${raw}/${review.attempt.maxRawScore} practice marks`
                  : `${raw}/${review.attempt.maxRawScore} raw | ${scaled}/500 scaled`}
                gaugeValue={accuracyPct}
                gaugeLabel="Accuracy"
                gaugeColor={hasApprovedConversion ? 'var(--color-success)' : 'var(--color-primary)'}
                grade={hasApprovedConversion ? { label: `Grade ${review.attempt.gradeLetter}`, tone: 'success' } : null}
                stats={[
                  { label: 'Correct', value: partTotals.correct, tone: 'success', icon: <CheckCircle2 /> },
                  { label: 'Incorrect', value: partTotals.incorrect, tone: 'danger', icon: <XCircle /> },
                  ...(partTotals.invalid > 0
                    ? [{ label: 'Invalid review', value: partTotals.invalid, tone: 'warning' as const, icon: <AlertTriangle /> }]
                    : []),
                  { label: 'Unanswered', value: partTotals.unanswered, tone: 'warning', icon: <MinusCircle /> },
                  {
                    label: hasApprovedConversion ? 'Scaled' : 'Raw score',
                    value: hasApprovedConversion ? `${scaled}/500` : `${raw}/${review.attempt.maxRawScore}`,
                    tone: 'info',
                    icon: <Target />,
                  },
                ]}
                aside={(
                  // One headline per page: the conversion note that used to sit in a
                  // second hero above this panel now lives beside the score.
                  <div className="space-y-3">
                    <div className="rounded-xl border border-border bg-background-light p-4">
                      <Badge variant={hasApprovedConversion ? 'success' : 'info'}>
                        {hasApprovedConversion ? 'Owner-table conversion' : 'Scaled score unavailable'}
                      </Badge>
                      <p className="mt-3 text-sm leading-6 text-muted">
                        {hasApprovedConversion
                          ? `This result uses owner-approved conversion table ${review.attempt.scoreConversionTableVersionKey}.`
                          : 'This result reports raw practice marks because an owner-approved conversion table is not configured.'}
                      </p>
                      <p className="mt-3 border-t border-border pt-3 text-xs font-semibold leading-5 text-muted">
                        Practice Score — not an official OET result.
                      </p>
                    </div>
                    <div className="rounded-xl border border-border bg-background-light p-4">
                      <p className="text-sm font-semibold text-navy">{nextAction.title}</p>
                      <p className="mt-1 text-xs leading-5 text-muted">{nextAction.desc}</p>
                      <Button asChild variant="primary" size="sm" className="mt-3">
                        <Link href={nextAction.href}>{nextAction.label}</Link>
                      </Button>
                    </div>
                  </div>
                )}
                chartSlot={(
                  <ScoreBandGraph
                    rawScore={raw}
                    maxRawScore={review.attempt.maxRawScore}
                    scaledScore={hasApprovedConversion ? scaled : null}
                    passed={hasApprovedConversion ? review.attempt.passed : null}
                    grade={hasApprovedConversion ? review.attempt.gradeLetter : null}
                    tableVersion={hasApprovedConversion ? review.attempt.scoreConversionTableVersionKey : null}
                  />
                )}
              />
            </MotionSection>

            <MotionSection delayIndex={1}>
              <ScoreConversionEvidence
                assessment="Reading"
                rawScore={raw}
                maxRawScore={review.attempt.maxRawScore}
                scaledScore={hasApprovedConversion ? scaled : null}
                passed={hasApprovedConversion ? review.attempt.passed : null}
                grade={hasApprovedConversion ? review.attempt.gradeLetter : null}
                tableVersion={hasApprovedConversion ? review.attempt.scoreConversionTableVersionKey : null}
                errorCode={review.attempt.scoreConversionErrorCode}
              />
            </MotionSection>

            <MotionSection delayIndex={2}>
              <TimeUsedSummary
                totalMilliseconds={review.timeUsed?.totalElapsedMs ?? null}
                sections={(review.timeUsed?.byPart ?? []).map((part) => ({
                  label: `Part ${part.partCode}`,
                  milliseconds: part.totalElapsedMs,
                }))}
                description="Time is reported from server-persisted attempt and answer telemetry. Unavailable telemetry is shown as not recorded."
              />
            </MotionSection>

            <Card padding="sm" data-testid="reading-marking-strictness-disclosure">
              <p className="text-sm leading-6 text-muted">
                This platform grades minor spelling variations strictly to build exam-safe habits — some real OET examiners may allow minor variants at their discretion.
              </p>
            </Card>

            {structure?.paper.questionPaperAssets?.length ? (
              <section id="pdf-review">
                <LearnerSurfaceSectionHeader
                  eyebrow="Original PDFs"
                  title="Your saved highlights"
                  description="The uploaded PDFs are shown read-only here. Highlights are your paper-level annotations and carry across attempts."
                  className="mb-5"
                />
                <div className="grid grid-cols-1 gap-4 xl:grid-cols-3">
                  {(['A', 'B', 'C'] as const).map((partCode) => (
                    <ReadingPdfViewer
                      key={partCode}
                      paperId={paperId}
                      partCode={partCode}
                      assets={structure.paper.questionPaperAssets ?? []}
                      annotations={pdfAnnotations}
                      readOnly
                    />
                  ))}
                </div>
              </section>
            ) : null}

            <section id="part-breakdown">
              <LearnerSurfaceSectionHeader
                eyebrow="Part Breakdown"
                title="Score by Reading section"
                description="Use the A/B/C split to decide whether speed, workplace extracts, or long-text inference needs the next practice block."
                className="mb-5"
              />
              <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
                {review.partBreakdown.map((part, index) => (
                  <MotionItem key={part.partCode} delayIndex={Math.min(index, 5)} className="h-full">
                    <Card className="h-full">
                      <p className="eyebrow text-muted">Part {part.partCode}</p>
                      <div className="mt-2 flex flex-wrap items-baseline gap-x-2 gap-y-1">
                        <p className="text-2xl font-semibold text-navy">
                          <CountUp value={part.rawScore} suffix={`/${part.maxRawScore}`} />
                        </p>
                        {typeof part.accuracyPercent === 'number' ? (
                          <span
                            className="text-sm font-bold tabular-nums text-primary"
                            data-testid={`reading-part-accuracy-${part.partCode}`}
                          >
                            {formatPercent(part.accuracyPercent)} correct
                          </span>
                        ) : null}
                      </div>
                      <p className="mt-1 text-sm tabular-nums text-muted">
                        {part.correctCount} correct | {part.incorrectCount} wrong | {(part.invalidCount ?? 0) > 0 ? `${part.invalidCount} invalid review | ` : ''}{part.unansweredCount} unanswered
                      </p>
                    </Card>
                  </MotionItem>
                ))}
              </div>
            </section>

            <section id="skill-breakdown">
              <LearnerSurfaceSectionHeader
                eyebrow="Skill Breakdown"
                title="Skill-level pattern"
                description="Grouped by authored skill tag where available, otherwise by question type."
                className="mb-5"
              />
              <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
                {review.skillBreakdown.map((skill, index) => (
                  <MotionItem key={skill.label} delayIndex={Math.min(index, 5)} className="h-full">
                    <Card className="h-full">
                      <div className="flex items-start justify-between gap-3">
                        <p className="eyebrow min-w-0 text-muted">{skill.label}</p>
                        <Badge variant="muted" className="shrink-0 tabular-nums">{skill.totalCount} item(s)</Badge>
                      </div>
                      <p className="mt-2 text-sm tabular-nums text-muted">
                        {skill.correctCount} correct | {skill.incorrectCount} wrong | {(skill.invalidCount ?? 0) > 0 ? `${skill.invalidCount} invalid review | ` : ''}{skill.unansweredCount} unanswered
                      </p>
                    </Card>
                  </MotionItem>
                ))}
              </div>
            </section>

            <section id="item-review">
              <LearnerSurfaceSectionHeader
                eyebrow="Error Clusters"
                title="Where marks were lost"
                description="Clusters are grouped by authored skill tag first, then by question type."
                className="mb-5"
              />
              {review.clusters.length ? (
                <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
                  {review.clusters.map((cluster, index) => (
                    <MotionItem key={cluster.label} delayIndex={Math.min(index, 5)} className="h-full">
                      <Card className="h-full">
                        <p className="eyebrow text-muted">{cluster.label}</p>
                        <p className="mt-2 text-2xl font-semibold text-navy">
                          <CountUp value={cluster.incorrectCount} suffix=" missed" />
                        </p>
                        <p className="mt-1 text-sm tabular-nums text-muted">Questions {cluster.questions.map((question) => question.label).join(', ')}</p>
                      </Card>
                    </MotionItem>
                  ))}
                </div>
              ) : (
                <EmptyState
                  icon={<CheckCircle2 className="h-8 w-8 text-success-strong" aria-hidden />}
                  title="No incorrect clusters on this attempt."
                />
              )}
            </section>

            <section>
              <LearnerSurfaceSectionHeader
                eyebrow="Item Review"
                title="Question-by-question review"
                description="Each question shows your answer beside the correct answer, colour-coded green for correct and red for incorrect, with explanations and miss diagnostics."
                className="mb-5"
              />
              {/* F-070 — confidence vs accuracy. Rated answers only: an unrated
                  answer is excluded rather than assumed "unsure", and
                  confident-but-wrong is the row to act on. */}
              {review.confidenceSummary && review.confidenceSummary.ratedCount > 0 ? (
                <Card className="mb-5" data-testid="reading-confidence-summary">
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
                  {review.confidenceSummary.byLevel.some((row) => row.answered > 0) ? (
                    <ul className="mt-3 space-y-1 text-xs text-muted">
                      {review.confidenceSummary.byLevel
                        .filter((row) => row.answered > 0)
                        .map((row) => (
                          <li key={row.level}>
                            {CONFIDENCE_LABELS[row.level] ?? row.level}: {row.correct}/{row.answered} correct
                          </li>
                        ))}
                    </ul>
                  ) : null}
                  <p className="mt-3 text-xs text-muted">{review.confidenceSummary.note}</p>
                </Card>
              ) : null}
              <div className="space-y-3">
                {review.items.map((item, index) => (
                  <MotionItem key={item.questionId} delayIndex={Math.min(index, 5)}>
                    <ReviewItemDetails
                      attemptId={attemptId}
                      item={item}
                      alreadyReported={reportedQuestionIds.has(item.questionId)}
                    />
                  </MotionItem>
                ))}
              </div>
            </section>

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
  const invalid = item.isInvalid === true;
  const missReason = invalid
    ? { title: 'Invalid for automated marking', detail: 'Multiple options were persisted for this single-answer question. An administrator must review it before any converted score can be issued.' }
    : !item.isCorrect && item.missReason ? missReasonLabel(item.missReason) : null;
  const distractor = !invalid && !item.isCorrect && item.selectedDistractorCategory
    ? distractorCategoryLabel(item.selectedDistractorCategory)
    : null;
  const unanswered = !invalid && (
    item.userAnswer === null ||
    item.userAnswer === undefined ||
    item.userAnswer === '' ||
    (Array.isArray(item.userAnswer) && item.userAnswer.length === 0));
  const timeMs = typeof item.totalElapsedMs === 'number' && item.totalElapsedMs > 0
    ? item.totalElapsedMs
    : typeof item.elapsedMs === 'number' && item.elapsedMs > 0
      ? item.elapsedMs
      : null;
  // F-070 — the learner's own rating for this question, and the one case
  // worth flagging in place: they were confident and the answer was wrong.
  const confidenceLabel = item.confidence ? CONFIDENCE_LABELS[item.confidence] ?? null : null;
  const confidentWrong = confidenceLabel !== null
    && !invalid
    && !item.isCorrect
    && (item.confidence === 'FairlySure' || item.confidence === 'Certain');

  return (
    <AnswerComparisonCard
      testId={`reading-review-item-${item.questionId}`}
      label={`Part ${item.partCode} · Question ${item.displayOrder}`}
      stem={item.stem}
      isCorrect={item.isCorrect}
      invalid={invalid}
      unanswered={!invalid && !item.isCorrect && unanswered}
      yourAnswer={formatAnswerValue(item.userAnswer)}
      correctAnswer={item.correctAnswer ?? null}
      pointsEarned={item.pointsEarned}
      maxPoints={item.maxPoints}
      timeMs={timeMs}
      missReason={missReason}
      missReasonTestId={item.missReason ? `reading-miss-${item.missReason}` : undefined}
      distractor={distractor}
      explanation={item.explanationMarkdown ? (
        <div data-testid="reading-explanation">
          <MarkdownContent markdown={item.explanationMarkdown} className="text-sm leading-6 text-navy" />
        </div>
      ) : null}
    >
      {confidenceLabel ? (
        <p className="text-xs text-muted" data-testid="reading-confidence">
          You rated this <span className="font-semibold text-navy">{confidenceLabel}</span>
          {confidentWrong ? ' — worth a second look: you were confident but this one was wrong.' : ''}
        </p>
      ) : null}
      {item.boxExplanations && Object.keys(item.boxExplanations).length > 0 ? (
        <div className="space-y-2">
          {Object.entries(item.boxExplanations).map(([key, text]) => (
            <div
              key={key}
              className="rounded-xl border border-border bg-background-light p-3"
              data-testid={`reading-box-explanation-${key}`}
            >
              <p className="eyebrow text-muted">Explanation ({key})</p>
              <p className="mt-1 text-sm leading-6 text-navy">{text}</p>
            </div>
          ))}
        </div>
      ) : null}
      {item.evidenceSentence ? (
        <div className="rounded-xl border border-skill-reading/20 bg-skill-reading/10 p-3" data-testid="reading-source-evidence">
          <p className="eyebrow text-skill-reading">Source evidence</p>
          <p className="mt-1 text-sm leading-6 text-navy">{item.evidenceSentence}</p>
        </div>
      ) : null}
      <GroundedReadingExplanation attemptId={attemptId} item={item} unanswered={unanswered || invalid} />
      {item.passageId ? <GroundedReadingPassageQna attemptId={attemptId} passageId={item.passageId} /> : null}
      <ReportAnswerControl
        assessment="reading"
        attemptId={attemptId}
        questionId={item.questionId}
        alreadyReported={alreadyReported}
      />
    </AnswerComparisonCard>
  );
}

function GroundedReadingExplanation({
  attemptId,
  item,
  unanswered,
}: {
  attemptId: string;
  item: ReviewItem;
  unanswered: boolean;
}) {
  const [result, setResult] = useState<ReadingGroundedAiExplanationDto | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const loadExplanation = async () => {
    setLoading(true);
    setError(null);
    try {
      setResult(await getReadingAttemptAiExplanation(attemptId, item.questionId));
    } catch (err) {
      setError(readErrorMessage(err, 'A grounded explanation is not available for this question yet.'));
    } finally {
      setLoading(false);
    }
  };

  if (unanswered) return null;

  return (
    <div className="mt-4 rounded-xl border border-primary/20 bg-primary/5 p-4" data-testid="reading-grounded-ai">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div>
          <p className="eyebrow text-primary">Grounded AI explanation</p>
          <p className="mt-1 text-xs text-muted">Advisory only; it cannot change your marks.</p>
        </div>
        {!result ? (
          <Button type="button" size="sm" variant="outline" onClick={() => void loadExplanation()} disabled={loading}>
            {loading ? 'Preparing…' : 'Explain this answer'}
          </Button>
        ) : null}
      </div>
      {error ? <p className="mt-3 text-sm font-semibold text-danger-strong" role="alert">{error}</p> : null}
      {result ? (
        <div className="mt-4 max-w-prose space-y-3 text-sm leading-6 text-navy">
          <p><strong>Why the correct answer fits:</strong> {result.explanation.whyCorrect}</p>
          <p><strong>Why your answer was a trap:</strong> {result.explanation.whyWrong}</p>
          <p><strong>Trap:</strong> {result.explanation.trapName}</p>
          <p><strong>Next time:</strong> {result.explanation.avoidTip}</p>
        </div>
      ) : null}
    </div>
  );
}

function formatPercent(value: number): string {
  return Number.isInteger(value) ? `${value}%` : `${value.toFixed(1)}%`;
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
    case 'blank':
      return { title: 'Left blank', detail: 'No answer was recorded for this question.' };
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
