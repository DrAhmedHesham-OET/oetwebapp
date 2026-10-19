import { useState, type ReactNode } from 'react';
import { Headphones, Loader2, Mic, Play, Volume2 } from 'lucide-react';
import type { PlacementDeliveryUnit } from '@/lib/api/placement';
import { QuestionCard, UnitTimer, useSecondsLeft } from './placement-objective-stage';
import { PRIMARY_BUTTON, SECONDARY_BUTTON } from './placement-shared';
import { useSoundCheckClip } from './placement-sound-check';

/**
 * Mini tutorial (about a minute). Practice only: nothing here is scored and
 * nothing is sent to the server. It shows an example question, how Listening
 * plays and when its timer starts, and the microphone example (the clip the
 * learner recorded in the readiness check).
 */

const EXAMPLE_ITEM: PlacementDeliveryUnit['items'][number] = {
  item_id: 'tutorial-example',
  module: 'RD',
  stem: 'Notice: "The library closes at 6 pm on weekdays and at 4 pm on Saturdays." When does the library close on a Saturday?',
  options: [
    { option_id: 'a', text: 'At 4 pm' },
    { option_id: 'b', text: 'At 6 pm' },
    { option_id: 'c', text: 'It is closed all day' },
  ],
};

const DEMO_TIMER_SECONDS = 30;

function PracticeBadge() {
  return (
    <span className="inline-block rounded-full border border-warning/40 bg-warning/10 px-2.5 py-0.5 text-xs font-semibold text-navy">
      Practice - not scored
    </span>
  );
}

function TutorialSection({ title, icon, children }: { title: string; icon: ReactNode; children: ReactNode }) {
  return (
    <section className="space-y-3 rounded-xl border border-border bg-background-light p-4" aria-label={title}>
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="flex items-center gap-2 text-sm font-semibold text-navy">
          <span className="text-primary" aria-hidden>
            {icon}
          </span>
          {title}
        </h3>
        <PracticeBadge />
      </div>
      {children}
    </section>
  );
}

export function TutorialCard({
  clipUrl,
  busy,
  error,
  onStart,
}: {
  /** The microphone clip from the readiness check, or null if it was skipped. */
  clipUrl: string | null;
  busy: boolean;
  error: string | null;
  onStart: () => void;
}) {
  const [choice, setChoice] = useState<string | null>(null);
  const [demoDeadline, setDemoDeadline] = useState<string | null>(null);
  const clip = useSoundCheckClip();
  const demoSecondsLeft = useSecondsLeft(demoDeadline);

  const playExample = () => {
    // The example timer starts when the audio starts, exactly as in Listening.
    setDemoDeadline((current) => current ?? new Date(Date.now() + DEMO_TIMER_SECONDS * 1000).toISOString());
    clip.play();
  };

  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6">
      <div className="space-y-2">
        <h2 className="text-xl font-semibold text-navy">How the test works</h2>
        <p className="text-sm leading-relaxed text-muted">
          A one-minute practice before you begin. Nothing on this screen is scored or sent to our server.
        </p>
      </div>

      <TutorialSection title="1. Answering a question" icon={<Play className="h-4 w-4" />}>
        <QuestionCard
          number={1}
          item={EXAMPLE_ITEM}
          value={choice}
          disabled={false}
          onChange={setChoice}
        />
        <p className="text-xs text-muted">
          {choice
            ? 'In the real test you choose one answer and press Next. You are not told whether an answer is right.'
            : 'Choose one answer. In the real test you then press Next.'}
        </p>
      </TutorialSection>

      <TutorialSection title="2. Listening: audio and timer" icon={<Headphones className="h-4 w-4" />}>
        <ul className="list-disc space-y-1 ps-5 text-sm text-muted">
          <li>The audio starts by itself when a listening question appears. The answers stay locked until it starts.</li>
          <li>The timer starts only when the audio starts, never before.</li>
          <li>Each recording can be replayed a limited number of times. The card shows how many plays you have left.</li>
        </ul>
        <div className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-border bg-surface p-3">
          <UnitTimer secondsLeft={demoSecondsLeft} waitingForAudio={demoDeadline === null} />
          <button
            type="button"
            onClick={playExample}
            disabled={clip.state === 'loading' || clip.state === 'playing' || clip.state === 'error'}
            className={SECONDARY_BUTTON}
          >
            {clip.state === 'loading' || clip.state === 'playing' ? (
              <Loader2 className="h-4 w-4 animate-spin" aria-hidden />
            ) : (
              <Volume2 className="h-4 w-4" aria-hidden />
            )}
            {clip.state === 'playing' ? 'Playing…' : clip.state === 'ended' ? 'Play example audio again' : 'Play example audio'}
          </button>
        </div>
        {clip.state === 'error' ? (
          <p className="text-xs text-warning-strong">
            We could not play the example audio. You can still continue.{' '}
            <button type="button" onClick={clip.retry} className="font-semibold underline">
              Try again
            </button>
          </p>
        ) : null}
      </TutorialSection>

      <TutorialSection title="3. Speaking: your microphone" icon={<Mic className="h-4 w-4" />}>
        <ul className="list-disc space-y-1 ps-5 text-sm text-muted">
          <li>You hear or read the task, get planning time, then the recording starts.</li>
          <li>Listen back to your recording. You can record each response up to two times; the recording you submit is the one that is assessed.</li>
        </ul>
        {clipUrl ? (
          <div className="space-y-1">
            <p className="text-xs text-muted">This is the clip you recorded in the device check:</p>
            {/* eslint-disable-next-line jsx-a11y/media-has-caption -- candidate playback of own recording */}
            <audio src={clipUrl} controls className="w-full" aria-label="Your microphone check recording" />
          </div>
        ) : (
          <p className="text-xs text-muted">
            You skipped the microphone clip. You will be asked to check your microphone again before Speaking.
          </p>
        )}
      </TutorialSection>

      {error ? (
        <p role="alert" className="text-sm text-danger-strong">
          {error}
        </p>
      ) : null}

      <button type="button" onClick={onStart} disabled={busy} className={PRIMARY_BUTTON}>
        {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : <Play className="h-4 w-4" aria-hidden />}
        Start the test
      </button>
    </section>
  );
}
