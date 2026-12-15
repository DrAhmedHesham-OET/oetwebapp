'use client';

import Link from 'next/link';
import { useParams, useRouter } from 'next/navigation';
import { useCallback, useEffect, useRef, useState } from 'react';
import { WordCounter } from '@/components/domain/writing/WordCounter';
import { errorText } from '@/components/mock-exams/candidate-mock-ui';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { ErrorState } from '@/components/ui/empty-error';
import { MarkdownContent } from '@/components/ui/markdown-content';
import { Modal } from '@/components/ui/modal';
import { Skeleton } from '@/components/ui/skeleton';
import { isApiError } from '@/lib/api/client';
import {
  fetchMockExamWriting,
  saveMockExamWriting,
  startMockExamWriting,
  submitMockExamWriting,
  type MockExamWriting,
} from '@/lib/api/mock-exams';
import { readServerClockOffsetMs } from '@/lib/server-clock';
import { countLetterWords } from '@/lib/writing/letter-text';

const AUTOSAVE_MS = 10_000;
const AUTO_SUBMIT_RETRY_MS = 10_000;

function clock(ms: number): string {
  const total = Math.max(0, Math.floor(ms / 1000));
  return `${Math.floor(total / 60)}:${String(total % 60).padStart(2, '0')}`;
}

/** The timed Mock Writing part: reading time (read-only), then writing with autosave and automatic submission at the deadline. */
export default function MockExamWritingPage() {
  const params = useParams<{ id: string }>();
  const id = typeof params?.id === 'string' ? params.id : '';
  const router = useRouter();
  const sittingHref = `/mock-exams/sittings/${encodeURIComponent(id)}`;
  const [view, setView] = useState<MockExamWriting | null>(null);
  const [offset, setOffset] = useState(0);
  const [text, setText] = useState('');
  const [now, setNow] = useState(() => Date.now());
  const [loadError, setLoadError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [stale, setStale] = useState(false);
  const [saveState, setSaveState] = useState<'idle' | 'saving' | 'saved' | 'error'>('idle');
  const [timeOver, setTimeOver] = useState(false);
  const [starting, setStarting] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [confirmOpen, setConfirmOpen] = useState(false);

  const textRef = useRef('');
  const savedTextRef = useRef('');
  const revisionRef = useRef(0);
  const savingRef = useRef<Promise<void> | null>(null);
  const submittedRef = useRef(false);
  const staleRef = useRef(false);
  const lastAutoSubmitRef = useRef(0);

  const accept = useCallback((next: MockExamWriting) => {
    setView(next);
    setOffset(readServerClockOffsetMs(next.serverNow));
    revisionRef.current = next.revision;
    if (next.text != null) {
      textRef.current = next.text;
      savedTextRef.current = next.text;
      setText(next.text);
    }
  }, []);

  useEffect(() => {
    if (!id) return;
    fetchMockExamWriting(id)
      .then(accept)
      .catch((err) => setLoadError(errorText(err, 'The Writing part could not be loaded.')));
  }, [accept, id]);

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  const save = useCallback((): Promise<void> => {
    if (staleRef.current || submittedRef.current) return Promise.resolve();
    if (savingRef.current) return savingRef.current;
    const body = textRef.current;
    if (body === savedTextRef.current) return Promise.resolve();
    const pending = (async () => {
      setSaveState('saving');
      try {
        const saved = await saveMockExamWriting(id, body, revisionRef.current);
        revisionRef.current = saved.revision;
        savedTextRef.current = body;
        setOffset(readServerClockOffsetMs(saved.serverNow));
        setSaveState('saved');
      } catch (err) {
        setSaveState('error');
        if (isApiError(err) && err.code === 'mock_exam_writing_stale') {
          staleRef.current = true;
          setStale(true);
        } else if (isApiError(err) && err.code === 'mock_exam_writing_time_over') {
          setTimeOver(true);
        }
      } finally {
        savingRef.current = null;
      }
    })();
    savingRef.current = pending;
    return pending;
  }, [id]);

  const submit = useCallback(
    async (trigger: 'candidate' | 'timer_expired') => {
      if (submittedRef.current) return;
      submittedRef.current = true;
      setSubmitting(true);
      setError(null);
      try {
        if (savingRef.current) await savingRef.current;
        await submitMockExamWriting(id, textRef.current, revisionRef.current, trigger);
        router.push(sittingHref);
      } catch (err) {
        submittedRef.current = false;
        setSubmitting(false);
        setError(errorText(err, 'Your letter could not be submitted. Please try again.'));
      }
    },
    [id, router, sittingHref],
  );

  const serverNow = now + offset;
  const readingEnds = view?.readingEndsAt ? Date.parse(view.readingEndsAt) : null;
  const deadline = view?.deadlineAt ? Date.parse(view.deadlineAt) : null;
  const phase =
    view?.state === 'ready'
      ? 'ready'
      : view?.state !== 'in_progress'
        ? 'closed'
        : readingEnds != null && serverNow < readingEnds
          ? 'reading'
          : timeOver || (deadline != null && serverNow >= deadline)
            ? 'over'
            : 'writing';

  useEffect(() => {
    if (phase !== 'writing') return;
    const timer = window.setInterval(() => void save(), AUTOSAVE_MS);
    return () => window.clearInterval(timer);
  }, [phase, save]);

  // Timer trigger: submit once when the time ends (retried at most every 10 s if the network fails).
  useEffect(() => {
    if (phase !== 'over' || submittedRef.current || Date.now() - lastAutoSubmitRef.current < AUTO_SUBMIT_RETRY_MS) return;
    lastAutoSubmitRef.current = Date.now();
    void submit('timer_expired');
  }, [phase, now, submit]);

  useEffect(() => {
    const guard = (event: BeforeUnloadEvent) => {
      if (!submittedRef.current && textRef.current !== savedTextRef.current) event.preventDefault();
    };
    window.addEventListener('beforeunload', guard);
    return () => window.removeEventListener('beforeunload', guard);
  }, []);

  if (loadError && !view) return <ErrorState message={loadError} onRetry={() => window.location.reload()} />;
  if (!view) return <Skeleton className="h-96 w-full" />;

  if (phase === 'ready') {
    return (
      <Card padding="lg" className="mx-auto max-w-2xl space-y-4">
        <h1 className="text-2xl font-bold text-navy">Mock Writing</h1>
        <p className="text-sm text-navy">
          You have {Math.round(view.readingSeconds / 60)} minutes of reading time, then {Math.round(view.writingSeconds / 60)} minutes to write your
          letter. The timer starts when you press Start and keeps running. Your letter is submitted automatically when the time ends.
        </p>
        {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
        <div className="flex flex-wrap gap-2">
          <Button
            loading={starting}
            disabled={starting}
            onClick={async () => {
              setStarting(true);
              setError(null);
              try {
                accept(await startMockExamWriting(id));
              } catch (err) {
                setError(errorText(err, 'Writing could not be started. Please try again.'));
              } finally {
                setStarting(false);
              }
            }}
          >
            Start Writing
          </Button>
          <Button asChild variant="ghost">
            <Link href={sittingHref}>Back to my Mock</Link>
          </Button>
        </div>
      </Card>
    );
  }

  if (phase === 'closed') {
    return (
      <Card padding="lg" className="mx-auto max-w-2xl space-y-4">
        <h1 className="text-2xl font-bold text-navy">Mock Writing</h1>
        <p className="text-sm text-navy">
          {view.state === 'assessing'
            ? 'Your letter has been submitted. Your letter is being assessed.'
            : view.state === 'locked'
              ? 'Writing opens after you submit Reading.'
              : 'Writing is closed for this Mock.'}
        </p>
        <Button asChild>
          <Link href={sittingHref}>Back to my Mock</Link>
        </Button>
      </Card>
    );
  }

  const task = view.task;
  const reading = phase === 'reading';
  const words = countLetterWords(text);

  return (
    <div className="space-y-4">
      <div className="sticky top-0 z-10 flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-border bg-surface px-4 py-3">
        <div>
          <h1 className="text-lg font-bold text-navy">Mock Writing{task?.title ? `: ${task.title}` : ''}</h1>
          <p className="text-sm text-navy tabular-nums" role="timer" aria-live="off">
            {reading
              ? `Reading time: ${clock((readingEnds ?? serverNow) - serverNow)} left. You can write when it ends.`
              : `Writing time: ${clock((deadline ?? serverNow) - serverNow)} left`}
          </p>
        </div>
        <div className="flex items-center gap-3">
          <span className="text-xs text-muted">
            {saveState === 'saving' ? 'Saving…' : saveState === 'saved' ? 'Saved' : saveState === 'error' ? 'Not saved' : ''}
          </span>
          <Button disabled={reading || submitting || phase === 'over'} loading={submitting} onClick={() => setConfirmOpen(true)}>
            Submit letter
          </Button>
        </div>
      </div>

      {stale ? (
        <InlineAlert variant="warning" action={<Button size="sm" variant="outline" onClick={() => window.location.reload()}>Reload</Button>}>
          Your letter was saved from another window. Reload to continue with the latest copy. Autosave is paused on this page.
        </InlineAlert>
      ) : null}
      {phase === 'over' ? <InlineAlert variant="info">Time is up. Your letter is being submitted.</InlineAlert> : null}
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      <div className="grid gap-4 lg:grid-cols-2">
        <Card padding="lg" className="space-y-3 lg:max-h-[75vh] lg:overflow-y-auto">
          {task ? (
            <>
              <div className="space-y-1 text-sm text-navy">
                {task.writerRole ? <p><span className="font-semibold">You are:</span> {task.writerRole}</p> : null}
                {task.todayDate ? <p><span className="font-semibold">Today&rsquo;s date:</span> {task.todayDate}</p> : null}
                {task.recipient ? <p><span className="font-semibold">Recipient:</span> {task.recipient}</p> : null}
              </div>
              <h2 className="text-base font-semibold text-navy">Case notes</h2>
              <ul className="space-y-1 text-sm text-navy">
                {task.caseNotes.map((note, index) => (
                  <li key={index}>{note}</li>
                ))}
              </ul>
              {task.taskPrompt ? (
                <>
                  <h2 className="text-base font-semibold text-navy">Writing task</h2>
                  <MarkdownContent markdown={task.taskPrompt} className="text-sm text-navy" />
                </>
              ) : null}
            </>
          ) : (
            <p className="text-sm text-muted">The task could not be shown. Please reload the page.</p>
          )}
        </Card>

        <Card padding="none" className="flex flex-col focus-within:border-primary focus-within:ring-2 focus-within:ring-primary/20">
          <textarea
            aria-label="Your letter"
            className="min-h-[28rem] w-full flex-1 resize-none bg-transparent p-4 text-base leading-relaxed text-navy placeholder:text-muted focus:outline-none sm:text-sm"
            value={text}
            readOnly={reading || submitting || stale || phase === 'over'}
            placeholder={reading ? 'Reading time. You can start writing when it ends.' : 'Write your letter here.'}
            spellCheck={false}
            autoCorrect="off"
            autoCapitalize="off"
            autoComplete="off"
            data-gramm="false"
            data-gramm_editor="false"
            data-enable-grammarly="false"
            onChange={(event) => {
              textRef.current = event.target.value;
              setText(event.target.value);
            }}
            onBlur={() => void save()}
          />
          <div className="border-t border-border px-4 py-2">
            <WordCounter
              count={words}
              target={task?.wordGuideMin && task.wordGuideMax ? { min: task.wordGuideMin, max: task.wordGuideMax } : undefined}
            />
          </div>
        </Card>
      </div>

      <Modal open={confirmOpen} onClose={() => setConfirmOpen(false)} title="Submit your letter?" size="sm">
        <div className="space-y-4 text-sm text-navy">
          <p>You cannot change your letter after you submit it. Your Mock continues on the Mock page.</p>
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="ghost" onClick={() => setConfirmOpen(false)}>Keep writing</Button>
            <Button
              loading={submitting}
              disabled={submitting}
              onClick={() => {
                setConfirmOpen(false);
                void submit('candidate');
              }}
            >
              Submit letter
            </Button>
          </div>
        </div>
      </Modal>
    </div>
  );
}
