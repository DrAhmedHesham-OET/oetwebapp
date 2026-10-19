'use client';

import { useEffect, useState } from 'react';
import { useParams, useRouter } from 'next/navigation';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import ReadingPlayer, {
  type ReadingPassageDto,
  type ReadingQuestionDto,
} from '@/components/reading/ReadingPlayer';
import { endPracticeSession, getPracticeSessionQuestions, submitAnswer } from '@/lib/reading-pathway-api';

interface StoredPracticeSession {
  questions: ReadingQuestionDto[];
  passages: ReadingPassageDto[];
  mode?: 'drill' | 'diagnostic' | 'mock' | 'review';
  focusSkill?: string;
  timeLimitSeconds?: number;
}

export default function PracticeSessionPage() {
  const params = useParams<{ sessionId: string }>();
  const router = useRouter();
  const sessionId = params?.sessionId ?? '';

  const [session, setSession] = useState<StoredPracticeSession | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [completing, setCompleting] = useState(false);

  useEffect(() => {
    if (!sessionId) {
      setError('No session ID provided.');
      return;
    }

    let cancelled = false;

    async function loadFromApi() {
      try {
        const loaded = await getPracticeSessionQuestions(sessionId);
        const hydrated: StoredPracticeSession = {
          questions: loaded.questions,
          passages: loaded.passages,
          mode: loaded.mode === 'wrong_review' ? 'review' : loaded.mode,
          focusSkill: loaded.focusSkill ?? undefined,
          timeLimitSeconds: loaded.timeLimitSeconds ?? undefined,
        };
        if (typeof sessionStorage !== 'undefined') {
          sessionStorage.setItem(`practice_session_${sessionId}`, JSON.stringify(hydrated));
        }
        if (!cancelled) setSession(hydrated);
      } catch {
        if (!cancelled) setError('Session not found. Please start a new practice session.');
      }
    }

    const key = `practice_session_${sessionId}`;
    const raw = sessionStorage.getItem(key);

    if (!raw) {
      void loadFromApi();
    } else {
      try {
        const parsed = JSON.parse(raw) as StoredPracticeSession;
        setSession(parsed);
      } catch {
        sessionStorage.removeItem(key);
        void loadFromApi();
      }
    }

    return () => {
      cancelled = true;
    };
  }, [sessionId]);

  const handleComplete = async (answers: Record<string, string>) => {
    setCompleting(true);
    try {
      await Promise.all(
        Object.entries(answers).map(([questionId, selectedOption]) =>
          submitAnswer(sessionId, { questionId, selectedOption, timeSpentSeconds: 0 }),
        ),
      );
      await endPracticeSession(sessionId);
      router.push('/reading');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not save all answers. Please try again.');
    } finally {
      setCompleting(false);
    }
  };

  if (error) {
    return (
      <>
        <div className="space-y-4">
          <InlineAlert variant="error">{error}</InlineAlert>
          <Button variant="ghost" size="sm" onClick={() => router.push('/reading')} className="text-primary">
            ← Back to Reading
          </Button>
        </div>
      </>
    );
  }

  if (!session) {
    return (
      <>
        <div className="space-y-4">
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-64 w-full" />
          <Skeleton className="h-96 w-full" />
        </div>
      </>
    );
  }

  if (completing) {
    return (
      <>
        <div className="flex h-64 flex-col items-center justify-center gap-4" role="status">
          <div className="h-8 w-8 motion-safe:animate-spin rounded-full border-4 border-primary border-t-transparent" aria-hidden />
          <p className="text-sm text-muted">Saving your answers…</p>
        </div>
      </>
    );
  }

  return (
    <>
      {/* Phones: the viewport minus header, nav, insets and the main padding, so the player never adds a second scroll. */}
      <div className="flex h-[calc(var(--app-viewport-height,100dvh)-8rem)] flex-col max-lg:h-[calc(var(--app-viewport-height,100dvh)-9.25rem-var(--bottom-nav-height)-var(--safe-area-inset-top)-var(--safe-area-inset-bottom))]">
        <ReadingPlayer
          mode={session.mode ?? 'drill'}
          questions={session.questions}
          passages={session.passages}
          sessionId={sessionId}
          onComplete={(answers) => void handleComplete(answers)}
          focusSkill={session.focusSkill}
          timeLimitSeconds={session.timeLimitSeconds}
        />
      </div>
    </>
  );
}
