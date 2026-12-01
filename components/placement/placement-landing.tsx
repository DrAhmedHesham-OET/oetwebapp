import { BookOpen, ClipboardCheck, Headphones, Loader2, Mic, PenLine } from 'lucide-react';
import type { PlacementEntryMode, PlacementModeOverview, PlacementModeStatus } from '@/lib/api/placement';
import { PRIMARY_BUTTON, SECONDARY_BUTTON } from './placement-shared';

/**
 * The placement landing page: one prominent Complete Placement Test button and four stand-alone skill tests. Every
 * card says where that test stands (not started / in progress / submitted / result available) and offers the right
 * action. All five run on the same engine, the same question bank and the same marking.
 */

interface SkillCardCopy {
  mode: Exclude<PlacementEntryMode, 'complete'>;
  title: string;
  summary: string;
  time: string;
  Icon: typeof Headphones;
}

const SKILL_CARDS: readonly SkillCardCopy[] = [
  { mode: 'listening', title: 'Listening', summary: 'Conversations, announcements and talks. Headphones recommended.', time: 'Approx. 10–15 minutes', Icon: Headphones },
  { mode: 'reading', title: 'Reading', summary: 'Notices, messages and longer texts.', time: 'Approx. 10–15 minutes', Icon: BookOpen },
  { mode: 'speaking', title: 'Speaking', summary: 'Eight recorded spoken responses. You need a microphone.', time: 'Approx. 10–15 minutes', Icon: Mic },
  { mode: 'writing', title: 'Writing', summary: 'Three short and extended written tasks.', time: 'Approx. 20–30 minutes', Icon: PenLine },
];

export const PLACEMENT_MODE_TITLES: Record<PlacementEntryMode, string> = {
  complete: 'Complete Placement Test',
  listening: 'Listening test',
  reading: 'Reading test',
  speaking: 'Speaking test',
  writing: 'Writing test',
};

function statusLabel(line: PlacementModeOverview): string {
  switch (line.status) {
    case 'in_progress':
      return line.totalParts > 0 ? `In progress - ${line.completedParts} of ${line.totalParts} parts done` : 'In progress';
    case 'submitted':
      return 'Submitted - being assessed';
    case 'result_available':
      return 'Result available';
    default:
      return 'Not started';
  }
}

function StatusBadge({ status, label }: { status: PlacementModeStatus; label: string }) {
  const tone =
    status === 'result_available'
      ? 'bg-success/10 text-success-strong'
      : status === 'not_started'
        ? 'bg-border/60 text-muted'
        : 'bg-primary/10 text-primary';
  return <span className={`inline-flex w-fit items-center rounded-full px-2.5 py-0.5 text-xs font-semibold ${tone}`}>{label}</span>;
}

function ModeActions({
  line,
  title,
  busy,
  primaryFirst,
  onStart,
  onContinue,
  onViewResult,
}: {
  line: PlacementModeOverview;
  title: string;
  busy: boolean;
  primaryFirst: boolean;
  onStart: () => void;
  onContinue: (sessionId: string) => void;
  onViewResult: (sessionId: string) => void;
}) {
  const first = primaryFirst ? PRIMARY_BUTTON : SECONDARY_BUTTON;
  if ((line.status === 'in_progress' || line.status === 'submitted') && line.sessionId) {
    const sessionId = line.sessionId;
    return (
      <div className="flex flex-col gap-2 sm:flex-row">
        <button
          type="button"
          onClick={() => onContinue(sessionId)}
          disabled={busy}
          className={first}
          aria-label={`${line.status === 'submitted' ? 'See progress of' : 'Continue'} the ${title}`}
        >
          {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : null}
          {line.status === 'submitted' ? 'See progress' : 'Continue'}
        </button>
        {line.resultSessionId ? (
          <button type="button" onClick={() => onViewResult(line.resultSessionId as string)} disabled={busy} className={SECONDARY_BUTTON}>
            View previous result
          </button>
        ) : null}
      </div>
    );
  }
  if (line.status === 'result_available' && line.sessionId) {
    const sessionId = line.sessionId;
    return (
      <div className="flex flex-col gap-2 sm:flex-row">
        <button type="button" onClick={() => onViewResult(sessionId)} disabled={busy} className={first} aria-label={`View ${title} result`}>
          View result
        </button>
        <button type="button" onClick={onStart} disabled={busy} className={SECONDARY_BUTTON} aria-label={`Take the ${title} again`}>
          Take it again
        </button>
      </div>
    );
  }
  return (
    <button type="button" onClick={onStart} disabled={busy} className={first} aria-label={`Start the ${title}`}>
      {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : null}
      Start
    </button>
  );
}

export function PlacementLanding({
  overview,
  standaloneEnabled,
  busyMode,
  error,
  onStart,
  onContinue,
  onViewResult,
}: {
  overview: PlacementModeOverview[];
  /** False when an admin has switched the stand-alone tests off: only the complete test is offered. */
  standaloneEnabled: boolean;
  /** The test whose start or resume is in flight, so its button shows it. */
  busyMode: PlacementEntryMode | null;
  error: string | null;
  onStart: (mode: PlacementEntryMode) => void;
  onContinue: (mode: PlacementEntryMode, sessionId: string) => void;
  onViewResult: (sessionId: string) => void;
}) {
  const lineFor = (mode: PlacementEntryMode): PlacementModeOverview =>
    overview.find((entry) => entry.mode === mode) ?? {
      mode,
      status: 'not_started',
      sessionId: null,
      resultSessionId: null,
      completedParts: 0,
      totalParts: 0,
    };
  const complete = lineFor('complete');

  return (
    <div className="space-y-6">
      <section className="space-y-4 rounded-2xl border border-border bg-surface p-5 sm:p-6" aria-labelledby="placement-complete-heading">
        <div className="flex items-start gap-3">
          <ClipboardCheck className="mt-0.5 h-6 w-6 shrink-0 text-primary" aria-hidden />
          <div className="space-y-1">
            <h1 id="placement-complete-heading" className="text-xl font-semibold text-navy">
              {PLACEMENT_MODE_TITLES.complete}
            </h1>
            <p className="text-sm leading-relaxed text-muted">
              All four skills - Listening, Reading, Speaking and Writing - plus a short grammar and vocabulary check.
              Approx. 60–85 minutes. You can pause between parts and come back, and you can move to another part if one
              does not work on your device.
            </p>
          </div>
        </div>
        <StatusBadge status={complete.status} label={statusLabel(complete)} />
        <ModeActions
          line={complete}
          title={PLACEMENT_MODE_TITLES.complete}
          busy={busyMode === 'complete'}
          primaryFirst
          onStart={() => onStart('complete')}
          onContinue={(sessionId) => onContinue('complete', sessionId)}
          onViewResult={onViewResult}
        />
      </section>

      {standaloneEnabled ? (
        <section className="space-y-3" aria-labelledby="placement-skills-heading">
          <div className="space-y-1">
            <h2 id="placement-skills-heading" className="text-lg font-semibold text-navy">
              Or test one skill on its own
            </h2>
            <p className="text-sm text-muted">
              A single-skill test shows that skill only. It never gives an overall level, so the other skills are labelled
              as not assessed.
            </p>
          </div>
          <div className="grid gap-4 sm:grid-cols-2">
            {SKILL_CARDS.map((card) => {
              const line = lineFor(card.mode);
              const title = PLACEMENT_MODE_TITLES[card.mode];
              return (
                <article key={card.mode} className="flex flex-col gap-3 rounded-2xl border border-border bg-surface p-5">
                  <div className="flex items-start gap-3">
                    <card.Icon className="mt-0.5 h-5 w-5 shrink-0 text-primary" aria-hidden />
                    <div className="space-y-1">
                      <h3 className="text-base font-semibold text-navy">{card.title}</h3>
                      <p className="text-sm leading-relaxed text-muted">{card.summary}</p>
                      <p className="text-xs text-muted">{card.time}</p>
                    </div>
                  </div>
                  <StatusBadge status={line.status} label={statusLabel(line)} />
                  <ModeActions
                    line={line}
                    title={title}
                    busy={busyMode === card.mode}
                    primaryFirst={false}
                    onStart={() => onStart(card.mode)}
                    onContinue={(sessionId) => onContinue(card.mode, sessionId)}
                    onViewResult={onViewResult}
                  />
                </article>
              );
            })}
          </div>
        </section>
      ) : null}

      {error ? (
        <p role="alert" className="text-sm text-danger-strong">
          {error}
        </p>
      ) : null}

      <p className="text-xs leading-relaxed text-muted">
        This is a free English diagnostic. It is not an official OET examination, and it does not give a certified CEFR
        result.
      </p>
    </div>
  );
}
