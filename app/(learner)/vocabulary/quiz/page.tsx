'use client';

import { Suspense, useEffect, useRef, useState } from 'react';
import { MotionSection } from '@/components/ui/motion-primitives';
import { HelpCircle, CheckCircle2, XCircle, ArrowLeft, RotateCcw, Volume2 } from 'lucide-react';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain';
import { Badge } from '@/components/ui/badge';
import { Card } from '@/components/ui/card';
import { PageSkeleton, Skeleton } from '@/components/ui/skeleton';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { CountUp } from '@/components/ui/count-up';
import { EmptyState } from '@/components/ui/empty-error';
import { ProgressBar } from '@/components/ui/progress';
import { fetchRecallsAudio, fetchVocabQuiz, submitVocabQuiz } from '@/lib/api';
import { analytics } from '@/lib/analytics';
import { useRecallsAudioUpgrade } from '@/components/domain/recalls/audio-upgrade-modal';
import { playTransientAudio } from '@/lib/recalls-audio';
import { cn } from '@/lib/utils';
import { typedMatchesCanonical } from '@/lib/recalls-spelling';
import type { VocabularyQuizQuestion, VocabularyQuizResult } from '@/lib/types/vocabulary';

const QUIZ_FORMATS = [
  { id: 'definition_match', label: 'Definition Match', free: true },
  { id: 'fill_blank', label: 'Fill the Blank', free: false },
  { id: 'synonym_match', label: 'Synonym Match', free: false },
  { id: 'context_usage', label: 'Context Usage', free: false },
  { id: 'audio_recognition', label: 'Audio Recognition', free: false },
] as const;

type QuizFormatId = typeof QUIZ_FORMATS[number]['id'];

function VocabQuizContent() {
  const searchParams = useSearchParams();
  const initialFormat = (searchParams?.get('format') as QuizFormatId) ?? 'definition_match';

  const [format, setFormat] = useState<QuizFormatId>(initialFormat);
  const [questions, setQuestions] = useState<VocabularyQuizQuestion[]>([]);
  const [answers, setAnswers] = useState<Record<string, { selectedIndex?: number; userAnswer?: string; correct: boolean }>>({});
  const [current, setCurrent] = useState(0);
  const [selectedOption, setSelectedOption] = useState<number | null>(null);
  const [textAnswer, setTextAnswer] = useState('');
  const [loading, setLoading] = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [result, setResult] = useState<VocabularyQuizResult | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [premiumBlock, setPremiumBlock] = useState<string | null>(null);
  const [revealed, setRevealed] = useState(false);
  const { guardAudio, modal: audioUpgradeModal } = useRecallsAudioUpgrade();

  const startedAtRef = useRef<number>(0);

  useEffect(() => {
    analytics.track('vocab_quiz_viewed', { format });
    void loadQuiz(format);
  }, [format]);

  async function loadQuiz(fmt: QuizFormatId) {
    setLoading(true);
    setError(null);
    setPremiumBlock(null);
    setResult(null);
    setAnswers({});
    setCurrent(0);
    setSelectedOption(null);
    setTextAnswer('');
    setRevealed(false);
    try {
      const data = await fetchVocabQuiz(10, fmt);
      const loadedQuestions = Array.isArray(data)
        ? data
        : ((data as { questions?: VocabularyQuizQuestion[] }).questions ?? []);
      setQuestions(loadedQuestions as VocabularyQuizQuestion[]);
      startedAtRef.current = performance.now();
      analytics.track('vocab_quiz_started', { format: fmt, count: loadedQuestions.length });
    } catch (e) {
      const err = e as { code?: string; errorCode?: string; status?: number; message?: string };
      if (err?.code === 'VOCAB_PREMIUM_REQUIRED' || err?.errorCode === 'VOCAB_PREMIUM_REQUIRED' || err?.status === 402) {
        setPremiumBlock(`"${fmt.replace(/_/g, ' ')}" is a premium quiz format. Upgrade to unlock all 5 formats.`);
      } else {
        setError('Could not load quiz.');
      }
    } finally {
      setLoading(false);
    }
  }

  const q = questions[current];

  function handleSelect(idx: number) {
    if (!q || revealed) return;
    setSelectedOption(idx);
    setRevealed(true);
    const correct = idx === q.correctIndex;
    setAnswers(prev => ({
      ...prev,
      [q.termId]: { selectedIndex: idx, userAnswer: q.options?.[idx], correct },
    }));
  }

  function handleTextSubmit() {
    if (!q || revealed || !textAnswer.trim()) return;
    setRevealed(true);
    // Fill-the-Blank / Audio Recognition type the word itself, so it is the exact UK spelling (any hyphen glyph, any case):
    // no fuzzy match, which would accept the American spelling of colour, anaemia, oedema...
    const correct = typedMatchesCanonical(q.correctAnswer, textAnswer);
    setAnswers(prev => ({
      ...prev,
      [q.termId]: { userAnswer: textAnswer.trim(), correct },
    }));
  }

  function nextQuestion() {
    setRevealed(false);
    setSelectedOption(null);
    setTextAnswer('');
    if (current + 1 >= questions.length) {
      void handleSubmit();
    } else {
      setCurrent(c => c + 1);
    }
  }

  async function handleSubmit() {
    setSubmitting(true);
    try {
      const durationSeconds = Math.max(1, Math.round((performance.now() - startedAtRef.current) / 1000));
      const answerList = Object.entries(answers).map(([termId, a]) => ({
        termId,
        correct: a.correct,
        userAnswer: a.userAnswer ?? (typeof a.selectedIndex === 'number' ? String(a.selectedIndex) : ''),
      }));
      const payload = { answers: answerList, durationSeconds, format };
      const res = await submitVocabQuiz(payload);
      const typed = res as VocabularyQuizResult;
      setResult(typed);
      analytics.track('vocab_quiz_submitted', {
        format,
        score: typed.score,
        termsQuizzed: typed.termsQuizzed,
        durationSeconds: typed.durationSeconds,
      });
    } catch {
      setError('Failed to submit quiz.');
    } finally {
      setSubmitting(false);
    }
  }

  async function playAudio(termId: string) {
    try {
      const response = await guardAudio(() => fetchRecallsAudio(termId, 'normal'), { termId });
      if (response) {
        playTransientAudio(response.url);
      }
    } catch {
      setError('Pronunciation audio is not ready yet.');
    }
  }

  // Keyboard shortcuts for MCQ formats: 1-4 select, Enter = next when revealed.
  useEffect(() => {
    function onKey(ev: KeyboardEvent) {
      if (!q) return;
      if (revealed && ev.key === 'Enter') { nextQuestion(); return; }
      if (!revealed && q.options && q.options.length > 0) {
        const n = parseInt(ev.key, 10);
        if (n >= 1 && n <= q.options.length) handleSelect(n - 1);
      }
    }
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [q, revealed]);

  const isTextFormat = format === 'fill_blank' || format === 'audio_recognition';
  const isMcqFormat = !isTextFormat;

  return (
    <>
      <LearnerPageHero
        title="Vocabulary Quiz"
        description="Test your medical vocabulary knowledge"
        icon={HelpCircle}
        aside={(
          <Button variant="ghost" size="sm" asChild>
            <Link href="/vocabulary">
              <ArrowLeft className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
              Back to vocabulary
            </Link>
          </Button>
        )}
      />

      {/* Format picker */}
      <Card>
        <div className="mb-2 eyebrow text-muted">Quiz format</div>
        <div className="flex flex-wrap gap-2">
          {QUIZ_FORMATS.map(fmt => (
            <button
              key={fmt.id}
              type="button"
              aria-pressed={format === fmt.id}
              onClick={() => setFormat(fmt.id)}
              className={cn(
                'inline-flex min-h-11 items-center rounded-full border px-3 py-1.5 text-xs font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary lg:min-h-9',
                format === fmt.id
                  ? 'border-primary/30 bg-primary/10 text-primary'
                  : 'border-border bg-background-light text-navy hover:border-primary/30 hover:text-primary',
              )}
            >
              {fmt.label}
              {!fmt.free && <span className="ms-1 opacity-75">• Premium</span>}
            </button>
          ))}
        </div>
      </Card>

      {error && <InlineAlert variant="warning">{error}</InlineAlert>}
      {audioUpgradeModal}
      {premiumBlock && (
        <InlineAlert variant="info">
          {premiumBlock}{' '}
          <Link href="/billing" className="font-semibold text-primary hover:underline">
            Upgrade now →
          </Link>
        </InlineAlert>
      )}

      {/* One question at a time: the quiz keeps a reading-width column. */}
      {loading ? (
        <div className="mx-auto w-full max-w-xl space-y-3">
          <Skeleton className="h-48 rounded-2xl" />
          {Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-12 rounded-xl" />)}
        </div>
      ) : result ? (
        <MotionSection className="mx-auto w-full max-w-xl">
          <Card padding="lg" className="text-center">
            <div className="mb-2 text-6xl font-bold tabular-nums text-navy">
              <CountUp value={result.correctCount} suffix={`/${result.termsQuizzed}`} />
            </div>
            <div className="mb-4 text-xl tabular-nums text-muted">
              <CountUp value={Math.round(result.score)} suffix="%" /> correct
            </div>
            <div className="mb-2 text-xs tabular-nums text-muted">
              {result.durationSeconds}s · {result.format.replace(/_/g, ' ')}
            </div>
            {result.xpAwarded > 0 && (
              <Badge variant="warning" size="md" className="mb-4 tabular-nums">
                +{result.xpAwarded} XP earned
              </Badge>
            )}
            {result.newlyMasteredTermIds?.length > 0 && (
              <InlineAlert variant="success" live="polite" className="mb-6 text-start">
                You mastered {result.newlyMasteredTermIds.length} new term{result.newlyMasteredTermIds.length > 1 ? 's' : ''}.
              </InlineAlert>
            )}
            <div className="flex flex-wrap justify-center gap-3">
              <Button variant="outline" asChild>
                <Link href="/vocabulary">Back to Vocabulary</Link>
              </Button>
              <Button variant="outline" asChild>
                <Link href="/vocabulary/quiz/history">See history</Link>
              </Button>
              <Button onClick={() => loadQuiz(format)}>
                <RotateCcw className="w-4 h-4" aria-hidden="true" /> New Quiz
              </Button>
            </div>
          </Card>
        </MotionSection>
      ) : q ? (
        <MotionSection className="mx-auto w-full max-w-xl space-y-4">
          <LearnerSurfaceSectionHeader
            eyebrow="Quiz Progress"
            title={q.format.replace(/_/g, ' ')}
            description={
              q.format === 'fill_blank' ? 'Type the correct medical term.' :
              q.format === 'audio_recognition' ? 'Listen to the audio and type what you hear.' :
              q.format === 'context_usage' ? 'Select the sentence that uses the term correctly.' :
              q.format === 'synonym_match' ? 'Select the best synonym for the term.' :
              'Choose the best meaning for the medical term.'
            }
          />
          <div className="space-y-2">
            <div className="text-sm tabular-nums text-muted">Question {current + 1} of {questions.length}</div>
            <ProgressBar value={current + 1} max={questions.length} ariaLabel={`Question ${current + 1} of ${questions.length}`} />
          </div>

          <Card padding="lg">
            <div className="mb-2 eyebrow text-muted">
              {q.format === 'context_usage' ? 'Context Usage' : q.format === 'synonym_match' ? 'Synonym' : q.format === 'fill_blank' ? 'Fill the blank' : q.format === 'audio_recognition' ? 'Audio' : 'What does this word mean?'}
            </div>
            <div className="text-2xl font-bold text-navy" role="heading" aria-level={2}>
              {q.prompt}
            </div>
            {q.format === 'audio_recognition' && (
              <button
                type="button"
                onClick={() => void playAudio(q.termId)}
                className="pressable mt-4 inline-flex min-h-11 items-center gap-2 rounded-full border border-primary bg-primary/5 px-4 py-2 text-sm font-medium text-primary transition-colors hover:bg-primary/10 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                aria-label="Play audio again"
              >
                <Volume2 className="h-4 w-4" aria-hidden="true" /> Play audio
              </button>
            )}
          </Card>

          {isMcqFormat && q.options && q.options.length > 0 && (
            <div className="space-y-2">
              {q.options.map((option, idx) => {
                let cls = 'border border-border bg-surface text-navy hover:border-primary/30 hover:bg-background-light';
                if (revealed) {
                  if (idx === q.correctIndex) cls = 'border border-success/30 bg-success/10 text-success-strong';
                  else if (idx === selectedOption) cls = 'border border-danger/30 bg-danger/10 text-danger-strong';
                  else cls = 'border border-border bg-background-light text-muted opacity-70';
                }
                return (
                  <button
                    key={idx}
                    type="button"
                    onClick={() => handleSelect(idx)}
                    disabled={revealed}
                    className={`pressable flex min-h-12 w-full items-center gap-3 rounded-2xl px-4 py-3.5 text-start transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary ${cls}`}
                  >
                    <span className="flex h-6 w-6 flex-shrink-0 items-center justify-center rounded-full border border-current text-xs font-bold tabular-nums" aria-hidden="true">
                      {idx + 1}
                    </span>
                    <span className="text-sm">{option}</span>
                    {revealed && idx === q.correctIndex && <CheckCircle2 className="ms-auto h-4 w-4 shrink-0 text-success-strong" role="img" aria-label="Correct" />}
                    {revealed && idx === selectedOption && idx !== q.correctIndex && <XCircle className="ms-auto h-4 w-4 shrink-0 text-danger-strong" role="img" aria-label="Incorrect" />}
                  </button>
                );
              })}
            </div>
          )}

          {isTextFormat && (
            <div className="space-y-3">
              <label htmlFor="vocab-quiz-answer" className="block text-sm font-semibold tracking-tight text-navy">Your answer</label>
              <input
                id="vocab-quiz-answer"
                type="text"
                value={textAnswer}
                onChange={e => setTextAnswer(e.target.value)}
                onKeyDown={e => { if (e.key === 'Enter' && !revealed) handleTextSubmit(); }}
                disabled={revealed}
                placeholder="Type your answer…"
                className="min-h-11 w-full rounded-2xl border border-border bg-surface px-4 py-3 text-base text-navy focus:outline-none focus:ring-2 focus:ring-primary/30 disabled:opacity-60"
                autoFocus
              />
              {!revealed && (
                <Button onClick={handleTextSubmit} disabled={!textAnswer.trim()}>
                  Submit answer
                </Button>
              )}
              {revealed && (
                <InlineAlert variant={answers[q.termId]?.correct ? 'success' : 'error'} live="polite">
                  {answers[q.termId]?.correct ? 'Correct!' : (<>
                    Not quite. The correct answer is <strong>{q.correctAnswer}</strong>.
                  </>)}
                </InlineAlert>
              )}
            </div>
          )}

          {revealed && (
            <MotionSection className="flex justify-end">
              <Button onClick={nextQuestion} disabled={submitting} autoFocus>
                {current + 1 >= questions.length ? 'Finish Quiz' : 'Next Question →'}
              </Button>
            </MotionSection>
          )}
        </MotionSection>
      ) : !premiumBlock ? (
        <EmptyState
          icon={<HelpCircle className="h-7 w-7" aria-hidden="true" />}
          title="No quiz questions available for this format"
          description="Try another format or add more words to your vocabulary list first."
        />
      ) : null}
    </>
  );
}

export default function VocabQuizPage() {
  return (
    <Suspense fallback={<PageSkeleton />}>
      <VocabQuizContent />
    </Suspense>
  );
}
