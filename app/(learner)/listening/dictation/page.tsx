'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import Link from 'next/link';
import {
  AlertCircle,
  CheckCircle2,
  Headphones,
  Loader2,
  Pause,
  Play,
  RefreshCw,
  Sparkles,
  Trophy,
} from 'lucide-react';
import { toast } from 'sonner';
import { LearnerPageHero } from '@/components/domain/learner-surface';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { CountUp } from '@/components/ui/count-up';
import { MotionItem, MotionSection } from '@/components/ui/motion-primitives';
import { Skeleton } from '@/components/ui/skeleton';
import { StatCard } from '@/components/ui/stat-card';
import { cn } from '@/lib/utils';
import { useAuth } from '@/contexts/auth-context';
import {
  getDictationStats,
  startDictationSession,
  submitDictationAnswer,
  type DictationDrillDto,
  type DictationResult,
  type DictationStats,
} from '@/lib/listening-pathway-api';

// ─────────────────────────────────────────────────────────────────────────────
// Dictation Drill page — Phase 4 of OET_LISTENING_MODULE_PATHWAY.md §14.
//
// Flow:
//   1. Render header KPIs (Mastered / Struggling / Accuracy).
//   2. Click "Start a dictation set" → fetch 8 drills, render the first.
//   3. For each drill: audio player, text input, Submit button. After 60s a
//      "Need a hint? Keep listening" line appears (no answer leak).
//   4. After Submit: reveal canonical transcript, show a diff vs the typed
//      answer, then Next → advance to drill i+1.
//   5. After the final drill: complete screen with "X correct / Y", a "Start
//      another set" CTA, and a link back to the listening hub.
// ─────────────────────────────────────────────────────────────────────────────

const HINT_AFTER_SECONDS = 60;

interface AttemptRecord {
  drillId: string;
  result: DictationResult;
}

export default function DictationDrillPage() {
  const { isAuthenticated, loading: authLoading } = useAuth();

  const [stats, setStats] = useState<DictationStats | null>(null);
  const [statsLoading, setStatsLoading] = useState(true);
  const [drills, setDrills] = useState<DictationDrillDto[]>([]);
  const [currentIndex, setCurrentIndex] = useState(0);
  const [phase, setPhase] = useState<'idle' | 'starting' | 'attempting' | 'reviewing' | 'complete'>('idle');
  const [answer, setAnswer] = useState('');
  const [currentResult, setCurrentResult] = useState<DictationResult | null>(null);
  const [history, setHistory] = useState<AttemptRecord[]>([]);
  const [submitting, setSubmitting] = useState(false);
  const [secondsOnDrill, setSecondsOnDrill] = useState(0);
  const [audioPlaying, setAudioPlaying] = useState(false);

  const audioRef = useRef<HTMLAudioElement | null>(null);
  const inputRef = useRef<HTMLInputElement | null>(null);
  const tickRef = useRef<ReturnType<typeof setInterval> | null>(null);

  // Load stats on mount.
  useEffect(() => {
    if (authLoading) return;
    if (!isAuthenticated) {
      setStatsLoading(false);
      return;
    }
    let cancelled = false;
    (async () => {
      try {
        setStatsLoading(true);
        const s = await getDictationStats();
        if (!cancelled) setStats(s);
      } catch {
        // Stats are non-blocking — show "—" placeholders rather than block UI.
      } finally {
        if (!cancelled) setStatsLoading(false);
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [authLoading, isAuthenticated]);

  // Tick a seconds counter while the learner is composing an answer so we can
  // surface the "need a hint?" affordance after 60s.
  useEffect(() => {
    if (phase !== 'attempting') {
      if (tickRef.current) {
        clearInterval(tickRef.current);
        tickRef.current = null;
      }
      return;
    }
    setSecondsOnDrill(0);
    tickRef.current = setInterval(() => {
      setSecondsOnDrill((prev) => prev + 1);
    }, 1000);
    return () => {
      if (tickRef.current) {
        clearInterval(tickRef.current);
        tickRef.current = null;
      }
    };
  }, [phase, currentIndex]);

  // Focus the input each time the learner moves onto a new attempt.
  useEffect(() => {
    if (phase === 'attempting') {
      const t = window.setTimeout(() => inputRef.current?.focus(), 80);
      return () => window.clearTimeout(t);
    }
  }, [phase, currentIndex]);

  const currentDrill = drills[currentIndex] ?? null;

  const handleStart = useCallback(async () => {
    setPhase('starting');
    try {
      const next = await startDictationSession(8);
      if (next.length === 0) {
        toast.info('No drills available yet. Try again once content is published.');
        setPhase('idle');
        return;
      }
      setDrills(next);
      setCurrentIndex(0);
      setHistory([]);
      setAnswer('');
      setCurrentResult(null);
      setPhase('attempting');
    } catch (error) {
      console.error('Failed to start dictation set', error);
      toast.error('Could not load a dictation set. Please try again.');
      setPhase('idle');
    }
  }, []);

  const playAudio = useCallback(() => {
    const audio = audioRef.current;
    if (!audio) return;
    if (audio.paused) {
      void audio.play().catch(() => {
        toast.error('Could not play the audio clip.');
      });
    } else {
      audio.pause();
    }
  }, []);

  const handleSubmit = useCallback(async () => {
    if (!currentDrill || submitting) return;
    setSubmitting(true);
    try {
      const result = await submitDictationAnswer(currentDrill.id, answer);
      setCurrentResult(result);
      setHistory((prev) => [...prev, { drillId: currentDrill.id, result }]);
      setPhase('reviewing');
    } catch (error) {
      console.error('Failed to submit dictation answer', error);
      toast.error('Could not submit your answer. Please retry.');
    } finally {
      setSubmitting(false);
    }
  }, [answer, currentDrill, submitting]);

  const handleNext = useCallback(() => {
    const nextIndex = currentIndex + 1;
    if (nextIndex >= drills.length) {
      setPhase('complete');
      // Refresh aggregate stats in the background — non-blocking.
      void getDictationStats()
        .then((s) => setStats(s))
        .catch(() => undefined);
      return;
    }
    setCurrentIndex(nextIndex);
    setAnswer('');
    setCurrentResult(null);
    setPhase('attempting');
  }, [currentIndex, drills.length]);

  const handleRestart = useCallback(() => {
    setDrills([]);
    setCurrentIndex(0);
    setHistory([]);
    setAnswer('');
    setCurrentResult(null);
    setPhase('idle');
  }, []);

  const totalAnsweredCorrectly = useMemo(
    () => history.filter((h) => h.result.isCorrect).length,
    [history],
  );

  // ────────── Render ──────────

  return (
    <>
      <LearnerPageHero
        eyebrow="Phase 4 · Listening pathway"
        icon={Headphones}
        accent="listening"
        title="Dictation Drills"
        description="Train your ear and your spelling at the same time. Dictation uses the same strict marking contract as Listening: only the canonical answer or an explicitly authorised variant receives credit."
      />

      <StatsStrip stats={stats} loading={statsLoading} />

      {phase === 'idle' && (
        <IdlePanel onStart={handleStart} hasHistory={(stats?.totalAttempted ?? 0) > 0} />
      )}

      {phase === 'starting' && <StartingPanel />}

      {/* The drill itself (audio, answer box, review) is the exercise: left exactly as it was. */}
      {(phase === 'attempting' || phase === 'reviewing') && currentDrill && (
        <DrillPanel
          drill={currentDrill}
          index={currentIndex}
          total={drills.length}
          phase={phase}
          answer={answer}
          onAnswerChange={setAnswer}
          onSubmit={handleSubmit}
          onNext={handleNext}
          audioRef={audioRef}
          inputRef={inputRef}
          audioPlaying={audioPlaying}
          onAudioPlay={playAudio}
          onAudioStateChange={setAudioPlaying}
          secondsOnDrill={secondsOnDrill}
          submitting={submitting}
          result={currentResult}
        />
      )}

      {phase === 'complete' && (
        <CompletePanel
          correct={totalAnsweredCorrectly}
          total={drills.length}
          onAgain={handleStart}
          onRestart={handleRestart}
        />
      )}
    </>
  );
}

// ─────────────────────────────────────────────────────────────────────────────
// Sub-components
// ─────────────────────────────────────────────────────────────────────────────

/** DESIGN.md §7: the stat strip sizes to its container. */
const STAT_GRID = 'grid grid-cols-[repeat(auto-fit,minmax(min(100%,8.5rem),1fr))] gap-3';

function StatsStrip({ stats, loading }: { stats: DictationStats | null; loading: boolean }) {
  // Counts, not statuses: one neutral tile style with an icon each (the old
  // per-tile status and violet/blue tints only decorated).
  const count = (value: number | undefined) => (value == null ? '-' : <CountUp value={value} />);
  const cards = [
    { label: 'Mastered', value: count(stats?.mastered), icon: Trophy },
    { label: 'Struggling', value: count(stats?.struggling), icon: AlertCircle },
    {
      label: 'Accuracy',
      value: stats ? <CountUp value={Math.round(stats.accuracyPercentage)} suffix="%" /> : '-',
      icon: CheckCircle2,
    },
    { label: 'Total attempts', value: count(stats?.totalAttempted), icon: Sparkles },
  ];

  if (loading) {
    return (
      <div className={STAT_GRID}>
        {[0, 1, 2, 3].map((i) => (
          <Skeleton key={i} className="h-24 rounded-xl" />
        ))}
      </div>
    );
  }

  return (
    <div className={STAT_GRID}>
      {cards.map(({ label, value, icon: Icon }, index) => (
        <MotionItem key={label} delayIndex={index}>
          <StatCard label={label} value={value} icon={<Icon />} />
        </MotionItem>
      ))}
    </div>
  );
}

function IdlePanel({ onStart, hasHistory }: { onStart: () => void; hasHistory: boolean }) {
  return (
    <MotionSection>
      <Card padding="lg" className="py-10 text-center">
        <Headphones className="mx-auto h-12 w-12 text-skill-listening" aria-hidden />
        <h2 className="mt-4 text-xl font-bold text-navy">
          {hasHistory ? 'Ready for another set?' : 'Start your first dictation set'}
        </h2>
        <p className="mx-auto mt-2 max-w-md text-sm text-muted">
          We&apos;ll play 8 short healthcare clips. Type what you hear: single terms,
          short phrases, full sentences. Mix of due reviews and fresh drills.
        </p>
        <Button onClick={onStart} size="lg" className="mt-6">
          <Play className="h-4 w-4" aria-hidden />
          Start a dictation set
        </Button>
        <p className="mt-3 text-xs text-muted">
          Takes about 8&ndash;10 minutes.
        </p>
      </Card>
    </MotionSection>
  );
}

function StartingPanel() {
  return (
    <Card className="flex h-48 items-center justify-center" role="status">
      <div className="flex items-center gap-3 text-sm text-muted">
        <Loader2 className="h-5 w-5 animate-spin" aria-hidden />
        Loading your dictation set…
      </div>
    </Card>
  );
}

interface DrillPanelProps {
  drill: DictationDrillDto;
  index: number;
  total: number;
  phase: 'attempting' | 'reviewing';
  answer: string;
  onAnswerChange: (value: string) => void;
  onSubmit: () => void;
  onNext: () => void;
  audioRef: React.MutableRefObject<HTMLAudioElement | null>;
  inputRef: React.MutableRefObject<HTMLInputElement | null>;
  audioPlaying: boolean;
  onAudioPlay: () => void;
  onAudioStateChange: (playing: boolean) => void;
  secondsOnDrill: number;
  submitting: boolean;
  result: DictationResult | null;
}

function DrillPanel({
  drill,
  index,
  total,
  phase,
  answer,
  onAnswerChange,
  onSubmit,
  onNext,
  audioRef,
  inputRef,
  audioPlaying,
  onAudioPlay,
  onAudioStateChange,
  secondsOnDrill,
  submitting,
  result,
}: DrillPanelProps) {
  return (
    <section className="space-y-6 rounded-2xl border border-border bg-surface px-8 py-8">
      <div className="flex items-center justify-between">
        <span className="eyebrow text-muted">
          Drill {index + 1} of {total} · {humaniseDrillType(drill.drillType)} · {drill.accent}
        </span>
        <div className="h-1.5 w-32 overflow-hidden rounded-full bg-border">
          <div
            className="h-full bg-primary"
            style={{ width: `${((index + (phase === 'reviewing' ? 1 : 0)) / total) * 100}%` }}
          />
        </div>
      </div>

      {/* Audio player */}
      <div className="flex flex-col items-center gap-4 rounded-xl border border-primary-100 bg-primary-50 px-6 py-8 dark:border-primary-900/50 dark:bg-primary-950/30">
        {drill.audioAssetUrl ? (
          <>
            <button
              type="button"
              onClick={onAudioPlay}
              className="flex h-16 w-16 items-center justify-center rounded-full bg-primary text-white shadow-md transition-colors hover:bg-primary-dark dark:bg-primary-700 dark:hover:bg-primary-600 active:scale-95"
              aria-label={audioPlaying ? 'Pause clip' : 'Play clip'}
            >
              {audioPlaying ? <Pause className="h-7 w-7" aria-hidden /> : <Play className="h-7 w-7 ml-0.5" aria-hidden />}
            </button>
            <p className="text-xs text-muted">
              {drill.durationSeconds}s clip · Tap to {audioPlaying ? 'pause' : 'replay'} as
              needed
            </p>
            <audio
              ref={audioRef}
              src={drill.audioAssetUrl}
              onPlay={() => onAudioStateChange(true)}
              onPause={() => onAudioStateChange(false)}
              onEnded={() => onAudioStateChange(false)}
              preload="metadata"
            />
          </>
        ) : (
          <p className="text-sm italic text-muted">
            Audio asset missing for this drill. Please report it.
          </p>
        )}
      </div>

      {/* Answer input */}
      <div className="space-y-2">
        <label htmlFor="dictation-input" className="text-sm font-semibold text-navy">
          Type what you hear
        </label>
        <input
          ref={inputRef}
          id="dictation-input"
          type="text"
          value={answer}
          onChange={(e) => onAnswerChange(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && phase === 'attempting' && !submitting) {
              e.preventDefault();
              onSubmit();
            }
          }}
          disabled={phase === 'reviewing'}
          placeholder="Listen, then type your answer…"
          className="w-full rounded-xl border border-border bg-background-light px-4 py-3 text-base text-navy placeholder:text-muted focus:border-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/30 disabled:opacity-70"
        />
        {phase === 'attempting' && secondsOnDrill >= HINT_AFTER_SECONDS && (
          <p className="text-xs text-warning-strong">
            Stuck? Replay the clip a few times. Listening twice through often helps more than thinking harder.
          </p>
        )}
      </div>

      {/* Review block */}
      {phase === 'reviewing' && result && <ReviewBlock result={result} />}

      {/* Action bar */}
      <div className="flex items-center justify-end gap-3">
        {phase === 'attempting' ? (
          <Button
            onClick={onSubmit}
            disabled={answer.trim().length === 0}
            loading={submitting}
          >
            {submitting ? 'Checking…' : 'Submit'}
          </Button>
        ) : (
          <Button onClick={onNext}>
            {index + 1 === total ? 'Finish set' : 'Next drill'}
          </Button>
        )}
      </div>
    </section>
  );
}

function ReviewBlock({ result }: { result: DictationResult }) {
  if (result.isCorrect) {
    return (
      <div className="rounded-xl border border-success/20 bg-success/10 px-5 py-4">
        <div className="flex items-start gap-3">
          <CheckCircle2 className="mt-0.5 h-5 w-5 flex-shrink-0 text-success-strong" />
          <div className="space-y-1">
            <p className="text-sm font-semibold text-success-strong">
              Correct!
            </p>
            <p className="text-sm text-success-strong">
              {result.correctAnswer}
            </p>
          </div>
        </div>
      </div>
    );
  }

  if (result.offByOneTypo) {
    return (
      <div className="rounded-xl border border-warning/20 bg-warning/10 px-5 py-4">
        <div className="flex items-start gap-3">
          <AlertCircle className="mt-0.5 h-5 w-5 flex-shrink-0 text-warning-strong" />
          <div className="space-y-1">
            <p className="text-sm font-semibold text-warning-strong">
              Incorrect. Expected &ldquo;{result.correctAnswer}&rdquo;
            </p>
            <p className="text-sm text-warning-strong">
              This answer receives zero credit. The one-letter difference is shown only as a
              study hint, and we&apos;ll resurface it soon so you can nail the spelling.
            </p>
            <SpellingDiffLine canonical={result.correctAnswer} typed={result.learnerAnswer} />
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="rounded-xl border border-danger/20 bg-danger/10 px-5 py-4">
      <div className="flex items-start gap-3">
        <AlertCircle className="mt-0.5 h-5 w-5 flex-shrink-0 text-danger-strong" />
        <div className="space-y-1">
          <p className="text-sm font-semibold text-danger-strong">
            Correct answer:
          </p>
          <p className="text-sm text-danger-strong">
            {result.correctAnswer}
          </p>
          {result.learnerAnswer && (
            <p className="text-xs italic text-danger-strong/80">
              You typed: {result.learnerAnswer}
            </p>
          )}
        </div>
      </div>
    </div>
  );
}

/**
 * Minimal letter-by-letter visual diff. Equal characters render in neutral
 * tone; differing characters in red on the typed side. Pure-presentation —
 * the canonical "correct" copy lives above in the parent block.
 */
function SpellingDiffLine({ canonical, typed }: { canonical: string; typed: string }) {
  const cells = useMemo(() => buildDiffCells(canonical, typed), [canonical, typed]);
  return (
    <p className="font-mono text-xs">
      <span className="text-muted">Yours: </span>
      {cells.map((cell, i) => (
        <span
          key={i}
          className={
            cell.kind === 'equal'
              ? 'text-navy'
              : 'text-danger-strong underline decoration-danger'
          }
        >
          {cell.char === ' ' ? ' ' : cell.char}
        </span>
      ))}
    </p>
  );
}

interface DiffCell {
  kind: 'equal' | 'different';
  char: string;
}

function buildDiffCells(canonical: string, typed: string): DiffCell[] {
  const max = Math.max(canonical.length, typed.length);
  const cells: DiffCell[] = [];
  for (let i = 0; i < max; i++) {
    const c = canonical[i];
    const t = typed[i];
    if (t === undefined) break;
    cells.push({
      char: t,
      kind: c !== undefined && c.toLowerCase() === t.toLowerCase() ? 'equal' : 'different',
    });
  }
  return cells;
}

function CompletePanel({
  correct,
  total,
  onAgain,
  onRestart,
}: {
  correct: number;
  total: number;
  onAgain: () => void;
  onRestart: () => void;
}) {
  const score = total > 0 ? Math.round((correct / total) * 100) : 0;
  // The tint keeps its meaning: how well this set went.
  const tone =
    score >= 80
      ? 'bg-success/10 border-success/20'
      : score >= 50
      ? 'bg-warning/10 border-warning/20'
      : 'bg-danger/10 border-danger/20';

  return (
    <MotionSection>
      <Card padding="lg" className={cn('space-y-6 py-10 text-center', tone)}>
        <Trophy className="mx-auto h-12 w-12 text-primary" aria-hidden />
        <div>
          <h2 className="text-2xl font-bold text-navy">
            Set complete
          </h2>
          <p className="mt-2 text-3xl font-bold text-navy">
            <CountUp value={correct} suffix={` correct / ${total}`} />
          </p>
          <p className="mt-1 text-sm tabular-nums text-muted">
            {score}% accuracy on this set
          </p>
        </div>
        <div className="flex flex-wrap justify-center gap-3">
          <Button onClick={onAgain}>
            <RefreshCw className="h-4 w-4" aria-hidden />
            Continue practicing
          </Button>
          <Button variant="outline" onClick={onRestart} className="bg-surface">
            Back to start
          </Button>
          <Button asChild variant="outline" className="bg-surface">
            <Link href="/listening">Listening hub</Link>
          </Button>
        </div>
      </Card>
    </MotionSection>
  );
}

function humaniseDrillType(type: string): string {
  switch (type) {
    case 'single_term':
      return 'Single term';
    case 'short_phrase':
      return 'Short phrase';
    case 'full_sentence':
      return 'Full sentence';
    case 'mini_consultation':
      return 'Mini consultation';
    default:
      return type.replace(/_/g, ' ');
  }
}
