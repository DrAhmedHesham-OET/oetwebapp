'use client';

import { useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertCircle,
  AlertTriangle,
  BookOpen,
  CheckCircle2,
  GraduationCap,
  Headphones,
  MinusCircle,
  RotateCcw,
  Tag,
  Target,
  XCircle,
} from 'lucide-react';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { cardClassName } from '@/components/ui/card';
import { EmptyState } from '@/components/ui/empty-error';
import { Skeleton } from '@/components/ui/skeleton';
import { LearnerSurfaceSectionHeader } from '@/components/domain';
import { MarkdownContent } from '@/components/ui/markdown-content';
import { AnswerComparisonCard } from '@/components/domain/results/answer-comparison-card';
import { ReportAnswerControl } from '@/components/domain/results/report-answer-control';
import { ResultsScorePanel } from '@/components/domain/results/results-score-panel';
import { ScoreBandGraph } from '@/components/domain/results/score-band-graph';
import { ScoreConversionEvidence } from '@/components/domain/results/score-conversion-evidence';
import { ListeningPartBreakdown } from '@/components/domain/results/listening-part-breakdown';
import { TimeUsedSummary } from '@/components/domain/results/time-used-summary';
import { ListeningScriptPanel } from '@/components/domain/listening/post-submit/ListeningScriptPanel';
import { analytics } from '@/lib/analytics';
import { fetchAuthorizedObjectUrl } from '@/lib/api';
import {
  getListeningResult,
  listListeningAnswerKeyReports,
  type LearnerListeningAnswerKeyReport,
  type ListeningReviewDto,
  type ListeningReviewItemDto,
} from '@/lib/listening-api';
import { hasApprovedListeningConversion } from '@/lib/listening-result-display';
import { getListeningExpertFeedback } from '@/lib/expert-listening-api';
import type { ListeningExpertBundle } from '@/lib/types/expert';
import { cn } from '@/lib/utils';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';

/**
 * The one post-submit page for a Listening attempt (owner remediation spec, 21 Oct 2026):
 * result, ONE audio replay player with section tabs, ONE inline "Show Script" control, then the detailed review.
 * Rendered by both /listening/results/[id] and /listening/review/[id], so every existing link lands on the same page.
 */

const AUDIO_SECTIONS = ['A1', 'A2', 'B', 'C1', 'C2'] as const;

type ItemState = 'correct' | 'incorrect' | 'unanswered' | 'invalid';

interface LoadState {
  id: string;
  review: ListeningReviewDto | null;
  tutorFeedback: ListeningExpertBundle['existingFeedback'] | null;
  reports: LearnerListeningAnswerKeyReport[];
  error: string | null;
}

/** Collapse an extract/question part code (A1, A2, B1..B6, C1, C2) to the audio section: Part B is one shared clip. */
function sectionForPartCode(partCode: string | null | undefined): string {
  const code = (partCode ?? '').trim().toUpperCase();
  return code.startsWith('B') ? 'B' : code;
}

function parentPartLabel(partCode: string | null | undefined): string {
  const code = (partCode ?? '').trim().toUpperCase();
  if (code.startsWith('A')) return 'Part A';
  if (code.startsWith('C')) return 'Part C';
  return 'Part B';
}

function itemState(item: ListeningReviewItemDto): ItemState {
  if (item.isInvalid) return 'invalid';
  if (item.isCorrect) return 'correct';
  if (!item.learnerAnswer || item.learnerAnswer.trim().length === 0) return 'unanswered';
  return 'incorrect';
}

/** "C — option text" for a multiple-choice key; the key alone when the text is not available. */
function optionLabel(item: ListeningReviewItemDto, key: string | null | undefined): string | null {
  if (!key) return null;
  const index = key.trim().toUpperCase().charCodeAt(0) - 65;
  const text = index >= 0 ? item.options?.[index] : undefined;
  return text ? `${key.toUpperCase()} — ${text}` : key.toUpperCase();
}

function isChoiceItem(item: ListeningReviewItemDto): boolean {
  return (item.options?.length ?? 0) > 0;
}

function yourAnswerText(item: ListeningReviewItemDto): string {
  if (!item.learnerAnswer || item.learnerAnswer.trim().length === 0) return 'No answer recorded';
  if (isChoiceItem(item)) return optionLabel(item, item.learnerOptionKey) ?? item.learnerAnswer;
  return item.learnerAnswer;
}

function correctAnswerText(item: ListeningReviewItemDto): string | null {
  if (!item.correctAnswer && !item.correctOptionKey) return null;
  if (isChoiceItem(item)) return optionLabel(item, item.correctOptionKey) ?? item.correctAnswer;
  return item.correctAnswer;
}

/** Why a typed answer missed, for an answered-but-wrong item only. */
function missReasonChip(item: ListeningReviewItemDto): { label: string; hint: string } | null {
  if (item.isCorrect || item.isInvalid) return null;
  const reason = (item.missReason ?? item.errorType ?? '').toString().toLowerCase();
  if (!reason) return null;
  switch (reason) {
    case 'spellingerror':
    case 'spelling':
      return { label: 'Spelling', hint: 'Close, but the spelling is not the key or an approved alternative.' };
    case 'wrongnumber':
    case 'wrong_number':
    case 'numbers_and_frequencies':
    case 'grammar_number':
      return { label: 'Number or quantity', hint: 'The number or quantity does not match the key.' };
    case 'extrainfo':
    case 'extra_info':
      return { label: 'Extra words', hint: 'Write only the words the gap needs.' };
    case 'wrongsection':
    case 'wrong_section':
      return { label: 'Right answer, wrong gap', hint: 'This is the answer to a different question.' };
    case 'paraphrase':
      return { label: 'Different wording', hint: 'Typed answers need the heard words or an approved alternative.' };
    case 'distractor_confusion':
      return { label: 'Distractor', hint: 'The option you chose was a distractor.' };
    case 'empty':
      return null;
    default:
      return { label: reason.replace(/_/g, ' '), hint: 'Check the script and the correct answer.' };
  }
}

/**
 * Resolve a bearer-protected media URL to a blob URL an <audio> element can play. All state is written from the
 * promise callbacks, never synchronously from the effect: `loading` is derived (no result for this URL yet).
 */
function useAuthorizedAudioSrc(rawUrl: string | null, retryKey: number) {
  const key = rawUrl ? `${rawUrl}#${retryKey}` : null;
  const [result, setResult] = useState<{ key: string; src: string | null; error: string | null } | null>(null);
  const absolute = rawUrl ? /^https?:\/\//i.test(rawUrl) : false;

  useEffect(() => {
    if (!rawUrl || absolute) return undefined;
    const effectKey = `${rawUrl}#${retryKey}`;
    let cancelled = false;
    let objectUrl: string | null = null;
    fetchAuthorizedObjectUrl(rawUrl)
      .then((blobUrl) => {
        if (cancelled) {
          URL.revokeObjectURL(blobUrl);
          return;
        }
        objectUrl = blobUrl;
        setResult({ key: effectKey, src: blobUrl, error: null });
      })
      .catch((err) => {
        if (cancelled) return;
        setResult({ key: effectKey, src: null, error: err instanceof Error ? err.message : 'Audio could not be loaded.' });
      });
    return () => {
      cancelled = true;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      // The blob URL is revoked, so the cached result for this key must not be reused when the learner returns to
      // this section before the next download lands.
      setResult((previous) => (previous?.key === effectKey ? null : previous));
    };
  }, [rawUrl, absolute, retryKey]);

  if (!rawUrl) return { src: null as string | null, loading: false, error: null as string | null };
  if (absolute) return { src: rawUrl, loading: false, error: null as string | null };
  const current = result && result.key === key ? result : null;
  return { src: current?.src ?? null, loading: current === null, error: current?.error ?? null };
}

export function ListeningPostSubmitReview({ attemptId }: { attemptId: string | undefined }) {
  const [load, setLoad] = useState<LoadState | null>(null);
  const [audioChoice, setAudioChoice] = useState<string | null>(null);
  const [audioRetry, setAudioRetry] = useState(0);
  const [mediaError, setMediaError] = useState<string | null>(null);
  const [scriptOpen, setScriptOpen] = useState(false);
  const [scriptTab, setScriptTab] = useState<string | null>(null);
  const [filter, setFilter] = useState<'review' | 'all'>('review');
  const audioRef = useRef<HTMLAudioElement>(null);
  const pendingSeekRef = useRef<{ startMs: number; endMs: number | null } | null>(null);
  const evidenceTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  useEffect(() => {
    if (!attemptId) return undefined;
    let cancelled = false;
    analytics.track('content_view', { page: 'listening-review', attemptId });

    void (async () => {
      // The submit-to-navigate hand-off can race the review endpoint under load: a few short retries cover it.
      const delaysMs = [0, 300, 700, 1500, 3000, 5000];
      let lastError: unknown = null;
      for (const delay of delaysMs) {
        if (cancelled) return;
        if (delay > 0) await new Promise((resolve) => setTimeout(resolve, delay));
        if (cancelled) return;
        try {
          const [review, feedback, reports] = await Promise.all([
            getListeningResult(attemptId),
            getListeningExpertFeedback(attemptId).catch(() => null),
            listListeningAnswerKeyReports(attemptId).catch(() => ({ items: [] as LearnerListeningAnswerKeyReport[] })),
          ]);
          if (cancelled) return;
          setLoad({ id: attemptId, review, tutorFeedback: feedback ?? null, reports: reports.items ?? [], error: null });
          analytics.track('evaluation_viewed', { subtest: 'listening', attemptId });
          return;
        } catch (err) {
          lastError = err;
        }
      }
      if (!cancelled) {
        setLoad({
          id: attemptId,
          review: null,
          tutorFeedback: null,
          reports: [],
          error: lastError instanceof Error ? lastError.message : 'Could not load the Listening review.',
        });
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [attemptId]);

  useEffect(() => () => {
    if (evidenceTimerRef.current) clearTimeout(evidenceTimerRef.current);
  }, []);

  const current = load && load.id === attemptId ? load : null;
  const review = current?.review ?? null;
  const loading = Boolean(attemptId) && current === null;
  const error = current?.error ?? null;

  const audioByPart = review?.paper.audioUrlByPart ?? {};
  const audioSections: string[] = AUDIO_SECTIONS.filter((section) => Boolean(audioByPart[section]));
  const legacyAudioUrl = review?.paper.audioUrl ?? null;
  const activeSection = audioChoice && audioSections.includes(audioChoice) ? audioChoice : (audioSections[0] ?? null);
  const activeAudioUrl = activeSection ? (audioByPart[activeSection] ?? null) : legacyAudioUrl;
  const audio = useAuthorizedAudioSrc(activeAudioUrl, audioRetry);

  // Where each section starts inside its own file: authored evidence times are offsets into the combined audio.
  const sectionStartMs = useMemo(() => {
    const map: Record<string, number> = {};
    for (const extract of review?.paper.extracts ?? []) {
      if (extract.audioStartMs == null) continue;
      const section = sectionForPartCode(extract.partCode);
      map[section] = map[section] == null ? extract.audioStartMs : Math.min(map[section], extract.audioStartMs);
    }
    return map;
  }, [review]);

  const reportStatusByQuestion = useMemo(() => {
    const map = new Map<string, string>();
    for (const report of current?.reports ?? []) map.set(report.questionId, report.status);
    return map;
  }, [current]);

  const access = review?.scriptAccess ?? null;
  const scriptAvailable = Boolean(
    access
      && (access.state === 'available' || access.state === 'partial')
      && (access.sections.length > 0 || (access.source === 'pdf' && access.pdfUrl)),
  );

  const seekAndPlay = (element: HTMLAudioElement, startMs: number, endMs: number | null) => {
    if (evidenceTimerRef.current) clearTimeout(evidenceTimerRef.current);
    evidenceTimerRef.current = null;
    element.currentTime = Math.max(0, startMs / 1000);
    // play() rejects when the browser blocks autoplay or the evidence timer pauses it first; neither is an error here.
    element.play().catch(() => undefined);
    if (endMs != null && endMs > startMs) {
      evidenceTimerRef.current = setTimeout(() => element.pause(), endMs - startMs);
    }
  };

  const selectSection = (section: string) => {
    pendingSeekRef.current = null;
    if (evidenceTimerRef.current) clearTimeout(evidenceTimerRef.current);
    evidenceTimerRef.current = null;
    setMediaError(null);
    setAudioChoice(section);
  };

  const replayFromStart = () => {
    const element = audioRef.current;
    if (!element) return;
    pendingSeekRef.current = null;
    seekAndPlay(element, 0, null);
  };

  const scrollToId = (id: string) => {
    window.requestAnimationFrame(() => {
      document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    });
  };

  const replaySection = (partCode: string | null | undefined) => {
    const section = sectionForPartCode(partCode);
    if (audioSections.includes(section)) selectSection(section);
    scrollToId('listening-audio-replay');
  };

  const playEvidence = (startMs: number | null | undefined, endMs: number | null | undefined, partCode: string | null | undefined) => {
    if (startMs == null) return;
    const section = sectionForPartCode(partCode);
    const base = sectionStartMs[section] ?? 0;
    const relStart = Math.max(0, startMs - base);
    const relEnd = endMs != null ? Math.max(relStart, endMs - base) : null;
    const element = audioRef.current;
    if (activeSection !== section && audioSections.includes(section)) {
      // Load that section's file first, then seek once it has loaded.
      pendingSeekRef.current = { startMs: relStart, endMs: relEnd };
      setMediaError(null);
      setAudioChoice(section);
      scrollToId('listening-audio-replay');
      return;
    }
    if (element) {
      seekAndPlay(element, relStart, relEnd);
    } else {
      // The player is still loading its file: seek as soon as it has loaded.
      pendingSeekRef.current = { startMs: relStart, endMs: relEnd };
    }
    scrollToId('listening-audio-replay');
  };

  const scriptCodeFor = (partCode: string | null | undefined): string | null => {
    if (!access) return null;
    const section = sectionForPartCode(partCode);
    const parent = section.startsWith('A') ? 'A' : section.startsWith('C') ? 'C' : 'B';
    const codes = access.sections.map((entry) => entry.code);
    if (codes.includes(section)) return section;
    if (codes.includes(parent)) return parent;
    return null;
  };

  const openScriptFor = (partCode: string | null | undefined) => {
    const code = scriptCodeFor(partCode);
    if (code) setScriptTab(code);
    setScriptOpen(true);
    scrollToId('show-script');
  };

  if (loading) {
    return (
      <div className="learner-page-flow">
        <Skeleton className="h-64 rounded-2xl" />
        <Skeleton className="h-32 rounded-2xl" />
        <Skeleton className="h-48 rounded-2xl" />
      </div>
    );
  }

  if (!review || error) {
    return (
      <EmptyState
        icon={<AlertCircle className="h-8 w-8 text-danger-strong" aria-hidden />}
        title="Result not found"
        description={error ?? 'Complete a Listening task before opening results.'}
        action={{ label: 'Back to Listening', href: '/listening' }}
      />
    );
  }

  const items = review.itemReview;
  const hasApprovedConversion = hasApprovedListeningConversion(review);
  const isFullOetPaper = review.maxRawScore === 42;
  const invalidCount = review.invalidCount ?? items.filter((item) => item.isInvalid === true).length;
  const requiresAdminReview = review.requiresAdminReview === true || invalidCount > 0;
  const percentCorrect = review.maxRawScore > 0 ? Math.round((review.rawScore / review.maxRawScore) * 100) : 0;
  const toReview = items.filter((item) => itemState(item) !== 'correct');
  const effectiveFilter = filter === 'review' && toReview.length === 0 ? 'all' : filter;
  const visibleItems = effectiveFilter === 'review' ? toReview : items;
  const hasAudio = audioSections.length > 0 || Boolean(legacyAudioUrl);
  const showTimeUsed = (review.timeUsed?.totalMilliseconds ?? null) != null || (review.timeUsed?.sections ?? []).length > 0;

  return (
    // pb-16 on phones: the floating assistant button sits just above the bottom nav, so the last card scrolls clear of it.
    <div className="learner-page-flow pb-16 lg:pb-0">
      {requiresAdminReview ? (
        <InlineAlert variant="warning" live="polite" title="This attempt needs administrator review.">
          An invalid response is not treated as an ordinary wrong answer and does not receive an automated converted score.
          {review.adminReviewReason ? ` Reason: ${review.adminReviewReason.replace(/_/g, ' ')}.` : ''}
        </InlineAlert>
      ) : null}

      <ResultsScorePanel
        eyebrow="Listening result"
        icon={Headphones}
        title={review.paper.title}
        subtitle={isFullOetPaper
          ? (hasApprovedConversion && review.scoreDisplay ? review.scoreDisplay : `${review.rawScore}/${review.maxRawScore} raw`)
          : `${review.rawScore}/${review.maxRawScore} correct · practice paper`}
        gaugeValue={percentCorrect}
        gaugeLabel="Accuracy"
        gaugeColor={hasApprovedConversion ? (review.passed ? 'var(--color-success)' : 'var(--color-danger)') : 'var(--color-primary)'}
        grade={hasApprovedConversion ? { label: `Grade ${review.grade}`, tone: review.passed ? 'success' : 'danger' } : null}
        stats={[
          { label: 'Correct', value: review.correctCount, tone: 'success', icon: <CheckCircle2 /> },
          { label: 'Incorrect', value: review.incorrectCount, tone: 'danger', icon: <XCircle /> },
          { label: 'Unanswered', value: review.unansweredCount, tone: 'warning', icon: <MinusCircle /> },
          ...(invalidCount > 0 ? [{ label: 'Invalid', value: invalidCount, tone: 'warning' as const, icon: <AlertTriangle /> }] : []),
          {
            label: hasApprovedConversion ? 'Scaled' : 'Raw',
            value: hasApprovedConversion ? `${review.scaledScore}/500` : `${review.rawScore}/${review.maxRawScore}`,
            tone: 'info',
            icon: <Target />,
          },
        ]}
        chartSlot={(
          <ScoreBandGraph
            rawScore={review.rawScore}
            maxRawScore={review.maxRawScore}
            scaledScore={hasApprovedConversion ? review.scaledScore : null}
            passed={hasApprovedConversion ? review.passed : null}
            grade={hasApprovedConversion ? review.grade : null}
            tableVersion={hasApprovedConversion ? review.scoreConversionTableVersionKey : null}
          />
        )}
      />
      <ScoreConversionEvidence
        assessment="Listening"
        rawScore={review.rawScore}
        maxRawScore={review.maxRawScore}
        scaledScore={hasApprovedConversion ? review.scaledScore : null}
        passed={hasApprovedConversion ? review.passed : null}
        grade={hasApprovedConversion ? review.grade : null}
        tableVersion={hasApprovedConversion ? review.scoreConversionTableVersionKey : null}
        errorCode={review.scoreConversionErrorCode}
      />
      <ListeningPartBreakdown items={items} />

      {/* ── Audio replay: one player, one set of section tabs ─────────────── */}
      <section id="listening-audio-replay" aria-label="Audio replay" className={cn(cardClassName({ padding: 'lg' }), 'scroll-mt-24')}>
        <LearnerSurfaceSectionHeader eyebrow="Audio replay" title="Replay what you heard" className="mb-4" />
        {hasAudio ? (
          <>
            {audioSections.length > 1 ? (
              <div role="tablist" aria-label="Audio sections" className="mb-4 flex flex-wrap gap-2">
                {audioSections.map((section) => (
                  <button
                    key={section}
                    type="button"
                    role="tab"
                    aria-selected={section === activeSection}
                    onClick={() => selectSection(section)}
                    className={cn(
                      'min-h-11 rounded-control px-3 py-2 text-sm font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2',
                      section === activeSection
                        ? 'bg-primary text-white dark:bg-primary-700'
                        : 'hover-primary bg-background-light text-navy',
                    )}
                  >
                    {section}
                  </button>
                ))}
              </div>
            ) : null}

            {audio.error || mediaError ? (
              <InlineAlert variant="error" className="mb-3">
                {mediaError ?? audio.error}{' '}
                <button
                  type="button"
                  onClick={() => {
                    setMediaError(null);
                    setAudioRetry((value) => value + 1);
                  }}
                  className="ms-2 rounded-control font-semibold underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                >
                  Retry
                </button>
              </InlineAlert>
            ) : null}

            {audio.loading ? (
              <div className="flex items-center gap-3 rounded-xl border border-border bg-background-light px-4 py-4 text-sm text-muted">
                <span className="h-4 w-4 animate-spin rounded-full border-2 border-primary border-t-transparent motion-reduce:animate-none" aria-hidden />
                Loading audio…
              </div>
            ) : (
              <>
                <audio
                  ref={audioRef}
                  key={audio.src ?? activeAudioUrl ?? 'no-audio'}
                  src={audio.src ?? undefined}
                  controls
                  preload="metadata"
                  className="w-full"
                  onLoadedMetadata={() => {
                    setMediaError(null);
                    const element = audioRef.current;
                    const pending = pendingSeekRef.current;
                    if (element && pending) {
                      pendingSeekRef.current = null;
                      seekAndPlay(element, pending.startMs, pending.endMs);
                    }
                  }}
                  onError={() => setMediaError('Audio failed to load. Please retry.')}
                />
                <div className="mt-3">
                  <Button type="button" variant="outline" size="sm" onClick={replayFromStart} disabled={!audio.src}>
                    <RotateCcw className="h-4 w-4" aria-hidden />
                    Replay from start
                  </Button>
                </div>
              </>
            )}
          </>
        ) : (
          <p className="text-sm leading-6 text-muted">Audio is not available for this attempt.</p>
        )}
      </section>

      {/* ── Script: one control, expands inline ───────────────────────────── */}
      <section id="show-script" className={cn(cardClassName({ padding: 'lg' }), 'scroll-mt-24')}>
        <div className="flex flex-wrap items-center justify-between gap-3">
          <div className="min-w-0">
            <p className="eyebrow text-muted">Script</p>
            <p className="mt-1 text-sm leading-6 text-muted">
              {scriptAvailable
                ? 'Read the script of what you submitted. Parts you did not submit stay hidden.'
                : (access?.message ?? 'The script for this section is not available yet.')}
            </p>
          </div>
          <Button
            type="button"
            onClick={() => setScriptOpen((open) => !open)}
            disabled={!scriptAvailable}
            aria-expanded={scriptOpen && scriptAvailable}
            aria-controls="listening-script-panel"
          >
            <BookOpen className="h-4 w-4" aria-hidden />
            {scriptOpen && scriptAvailable ? 'Hide Script' : 'Show Script'}
          </Button>
        </div>
        {scriptOpen && scriptAvailable && access ? (
          <div className="mt-5 border-t border-border pt-5">
            <ListeningScriptPanel
              access={access}
              attemptId={review.attemptId}
              activeCode={scriptTab}
              onActiveCodeChange={setScriptTab}
            />
          </div>
        ) : null}
      </section>

      {showTimeUsed ? (
        <TimeUsedSummary
          totalMilliseconds={review.timeUsed?.totalMilliseconds ?? null}
          sections={(review.timeUsed?.sections ?? []).map((section) => ({
            label: section.sectionCode,
            milliseconds: section.elapsedMilliseconds,
          }))}
        />
      ) : null}

      <InlineAlert variant="warning" live="polite" title="Practice Score — not an official OET result.">
        This platform marks typed answers strictly (the key and its approved alternatives) to build exam-safe habits;
        a real examiner may allow more.
      </InlineAlert>

      {/* ── Detailed question review ──────────────────────────────────────── */}
      <section aria-label="Detailed question review" className="space-y-3">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <LearnerSurfaceSectionHeader eyebrow="Detailed review" title="Question by question" className="mb-0" />
          <div role="group" aria-label="Filter questions" className="flex gap-2">
            {([
              ['review', `To review (${toReview.length})`],
              ['all', `All (${items.length})`],
            ] as const).map(([value, label]) => (
              <button
                key={value}
                type="button"
                aria-pressed={effectiveFilter === value}
                onClick={() => setFilter(value)}
                className={cn(
                  'min-h-11 rounded-control px-3 py-2 text-sm font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2',
                  effectiveFilter === value
                    ? 'bg-primary text-white dark:bg-primary-700'
                    : 'hover-primary bg-background-light text-navy',
                )}
              >
                {label}
              </button>
            ))}
          </div>
        </div>

        {toReview.length === 0 ? (
          <InlineAlert variant="success">Every question was answered correctly.</InlineAlert>
        ) : null}

        {visibleItems.map((item) => {
          const state = itemState(item);
          const chip = state === 'incorrect' ? missReasonChip(item) : null;
          const sectionCode = sectionForPartCode(item.sectionCode ?? item.partCode);
          const canReplay = audioSections.includes(sectionCode);
          const canReadScript = scriptAvailable && scriptCodeFor(item.sectionCode ?? item.partCode) !== null;
          const hasEvidence = item.transcriptEvidenceStartMs != null && audioSections.includes(sectionCode);
          const optionNotes = (item.optionAnalysis ?? []).filter((option) => option.whyMarkdown);
          return (
            <AnswerComparisonCard
              key={item.questionId}
              testId={`listening-review-item-${item.questionId}`}
              label={`${parentPartLabel(item.partCode)} · Question ${item.number}`}
              stem={item.prompt || null}
              isCorrect={item.isCorrect}
              invalid={state === 'invalid'}
              unanswered={state === 'unanswered'}
              yourAnswer={yourAnswerText(item)}
              correctAnswer={state === 'invalid' ? null : correctAnswerText(item)}
              alsoAccepted={item.acceptedAlternatives ?? null}
              missReason={chip ? { title: `Missed: ${chip.label}`, detail: chip.hint } : null}
              explanation={item.explanation ? <p>{item.explanation}</p> : null}
              defaultOpen={effectiveFilter === 'review' ? true : state !== 'correct'}
            >
              {state === 'invalid' ? (
                <p className="rounded-xl border border-warning/30 bg-warning/10 p-3 text-sm leading-6 text-warning-strong">
                  This multiple-choice response was invalid for automatic marking and is held for administrator review.
                </p>
              ) : null}
              {state === 'incorrect' && item.distractorExplanation ? (
                <p className="rounded-xl border border-warning/30 bg-warning/10 p-3 text-sm leading-6 text-warning-strong">
                  {item.distractorExplanation}
                </p>
              ) : null}
              {state !== 'correct' && optionNotes.length > 0 ? (
                <ul className="space-y-2 text-sm leading-6 text-navy">
                  {optionNotes.map((option) => (
                    <li key={option.optionLabel} className="rounded-xl border border-border bg-background-light p-3">
                      <span className="font-bold">{option.optionLabel}. {option.optionText}</span>
                      {option.whyMarkdown ? <MarkdownContent markdown={option.whyMarkdown} className="mt-1 text-xs leading-5" /> : null}
                    </li>
                  ))}
                </ul>
              ) : null}
              {canReplay || canReadScript || hasEvidence ? (
                <div className="flex flex-wrap items-center gap-2">
                  {canReplay ? (
                    <Button type="button" variant="outline" size="xs" onClick={() => replaySection(item.sectionCode ?? item.partCode)}>
                      <Headphones className="h-3.5 w-3.5" aria-hidden /> Replay section
                    </Button>
                  ) : null}
                  {hasEvidence ? (
                    <Button
                      type="button"
                      variant="outline"
                      size="xs"
                      onClick={() => playEvidence(item.transcriptEvidenceStartMs, item.transcriptEvidenceEndMs, item.sectionCode ?? item.partCode)}
                    >
                      <Headphones className="h-3.5 w-3.5" aria-hidden /> Play evidence
                    </Button>
                  ) : null}
                  {canReadScript ? (
                    <Button type="button" variant="outline" size="xs" onClick={() => openScriptFor(item.sectionCode ?? item.partCode)}>
                      <BookOpen className="h-3.5 w-3.5" aria-hidden /> Read script
                    </Button>
                  ) : null}
                </div>
              ) : null}
              {state !== 'invalid' ? (
                <ReportAnswerControl
                  assessment="listening"
                  attemptId={review.attemptId}
                  questionId={item.questionId}
                  alreadyReported={reportStatusByQuestion.has(item.questionId)}
                  reportStatus={reportStatusByQuestion.get(item.questionId) ?? null}
                />
              ) : null}
            </AnswerComparisonCard>
          );
        })}
      </section>

      {current?.tutorFeedback ? <TutorFeedbackCard feedback={current.tutorFeedback} /> : null}
    </div>
  );
}

function TutorFeedbackCard({ feedback }: { feedback: NonNullable<ListeningExpertBundle['existingFeedback']> }) {
  const { formatLocale } = useLearnerTimeZone();
  let perQuestion: Array<{ questionNumber: number; comment: string }> = [];
  if (feedback.perQuestionFeedbackJson) {
    try {
      const parsed = JSON.parse(feedback.perQuestionFeedbackJson) as typeof perQuestion;
      if (Array.isArray(parsed)) perQuestion = parsed;
    } catch {
      perQuestion = [];
    }
  }
  let areas: string[] = [];
  if (feedback.recommendedAreasJson) {
    try {
      const parsed = JSON.parse(feedback.recommendedAreasJson) as string[];
      if (Array.isArray(parsed)) areas = parsed;
    } catch {
      areas = [];
    }
  }

  return (
    <section className={cn(cardClassName({ padding: 'lg' }), 'border-primary/20 bg-primary/5')}>
      <div className="mb-4 flex items-center gap-3">
        <GraduationCap className="h-6 w-6 shrink-0 text-primary" aria-hidden />
        <div>
          <h2 className="text-lg font-bold text-navy">Tutor Feedback</h2>
          <p className="text-xs text-muted">
            Submitted {formatLocale(feedback.submittedAt, 'date', undefined, { year: 'numeric', month: 'long', day: 'numeric' })}
          </p>
        </div>
      </div>

      <MarkdownContent markdown={feedback.overallFeedbackMarkdown} className="max-w-prose text-sm leading-relaxed text-navy" />

      {perQuestion.length > 0 ? (
        <div className="mt-4">
          <h3 className="mb-3 eyebrow text-muted">Per-Question Comments</h3>
          <ul className="divide-y divide-primary/10">
            {perQuestion.map(({ questionNumber, comment }) => (
              <li key={questionNumber} className="flex gap-3 py-2.5 text-sm first:pt-0 last:pb-0">
                <span className="shrink-0 font-bold tabular-nums text-primary">Q{questionNumber}</span>
                <span className="text-navy">{comment}</span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}

      {areas.length > 0 ? (
        <div className="mt-4">
          <h3 className="mb-2 eyebrow text-muted">Recommended Practice Areas</h3>
          <div className="flex flex-wrap gap-2">
            {areas.map((area) => (
              <Badge key={area} size="md" className="gap-1 font-medium capitalize">
                <Tag className="h-3 w-3" aria-hidden />
                {area.replace(/_/g, ' ')}
              </Badge>
            ))}
          </div>
        </div>
      ) : null}

      {feedback.rawScoreOverride != null ? (
        <div className="mt-4 rounded-xl border border-warning/30 bg-warning/10 px-4 py-3 text-sm text-warning-strong">
          <span className="font-semibold">Score adjusted by tutor: </span>
          {feedback.rawScoreOverride}
          {feedback.scoreOverrideReason ? `: ${feedback.scoreOverrideReason}` : ''}
        </div>
      ) : null}
    </section>
  );
}
