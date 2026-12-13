'use client';

import { useCallback, useMemo, useState } from 'react';
import { useRouter } from 'next/navigation';
import { Clock, PlayCircle, Send, Square } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { Modal } from '@/components/ui/modal';
import {
  abandonReadingAttempt,
  getReadingHome,
  submitReadingAttempt,
} from '@/lib/reading-authoring-api';
import {
  abandonListeningAttempt,
  getListeningHome,
  getListeningSession,
  submitListeningAttempt,
} from '@/lib/listening-api';
import {
  abandonWritingPaperAttempt,
  listActiveWritingPaperAttempts,
  submitWritingPaperAttempt,
} from '@/lib/writing/paper-api';
import { getWritingScenario } from '@/lib/writing/api';
import { fetchSpeakingHome } from '@/lib/api/learner-home';
import { abandonSpeakingSession, submitSpeakingSessionForMarking } from '@/lib/api/speaking-sessions';
import { readErrorMessage } from '@/lib/read-error-message';

/**
 * One modal for every subtest's unfinished attempt.
 *
 * A learner may only hold one exam attempt per subtest. Before the app refuses a
 * second attempt (or silently resumes one), it shows what is actually open — the
 * paper, the time left — and lets the learner resume it, submit it, end it, or
 * stay where they are. Each subtest keeps its own submit/end rules and calls:
 * this module only reads the existing attempt state and reuses the existing
 * submit and abandon endpoints.
 */

export type UnfinishedSkill = 'reading' | 'listening' | 'writing' | 'speaking';

const OPEN_THING: Record<UnfinishedSkill, string> = {
  reading: 'Open paper',
  listening: 'Open paper',
  writing: 'Open case',
  speaking: 'Open session',
};

const SKILL_LABEL: Record<UnfinishedSkill, string> = {
  reading: 'Reading',
  listening: 'Listening',
  writing: 'Writing',
  speaking: 'Speaking',
};

export interface UnfinishedAttemptState {
  skill: UnfinishedSkill;
  attemptId: string;
  /** The paper or exam name that is open. */
  examName: string;
  /** Where "Resume Attempt" goes: the attempt's own surface. */
  resumeHref: string;
  /** Seconds left on the attempt's own clock, when the attempt has one. */
  remainingSeconds: number | null;
  answered: number | null;
  totalQuestions: number | null;
  /** False when this subtest's rules do not allow submitting from here. */
  canSubmit: boolean;
  /** Why Submit is unavailable, when it is. */
  submitHint: string | null;
  /** What ending does to the credits already spent, in this subtest's words. */
  endNote: string;
  /** Where to go after a successful submit; falls back to resumeHref. */
  afterSubmitHref: string | null;
}

export interface UnfinishedAttemptLookup {
  /** A key (paper id, scenario id) to ignore: the attempt the learner is already on. */
  excludeKey?: string | null;
}

function secondsFromIso(iso: string | null | undefined): number | null {
  if (!iso) return null;
  const at = Date.parse(iso);
  if (Number.isNaN(at)) return null;
  return Math.max(0, Math.round((at - Date.now()) / 1000));
}

async function findReadingAttempt(excludeKey?: string | null): Promise<UnfinishedAttemptState | null> {
  const home = await getReadingHome();
  const open = (home.activeAttempts ?? []).find(
    (attempt) => attempt.canResume && (!excludeKey || attempt.paperId !== excludeKey),
  );
  if (!open) return null;
  return {
    skill: 'reading',
    attemptId: open.attemptId,
    examName: open.paperTitle,
    resumeHref: open.route,
    remainingSeconds: secondsFromIso(open.deadlineAt),
    answered: open.answeredCount,
    totalQuestions: open.totalQuestions,
    canSubmit: true,
    submitHint: null,
    endNote: 'Nothing is marked. The credit you already used to start this attempt stays used.',
    afterSubmitHref: `/reading/results/${encodeURIComponent(open.attemptId)}`,
  };
}

async function findListeningAttempt(excludeKey?: string | null): Promise<UnfinishedAttemptState | null> {
  const home = await getListeningHome();
  const open = (home.activeAttempts ?? []).find(
    (attempt) => !excludeKey || attempt.paperId !== excludeKey,
  );
  if (!open) return null;
  // The home payload carries no deadline; the attempt's own session does.
  const expiresAt = await getListeningSession(open.paperId, {
    mode: open.mode,
    attemptId: open.attemptId,
  })
    .then((session) => session.attempt?.expiresAt ?? null)
    .catch(() => null);
  return {
    skill: 'listening',
    attemptId: open.attemptId,
    examName: open.paperTitle,
    resumeHref: open.route,
    remainingSeconds: secondsFromIso(expiresAt),
    answered: open.answeredCount,
    totalQuestions: null,
    canSubmit: true,
    submitHint: null,
    endNote: 'Nothing is marked. The credit you already used to start this attempt stays used.',
    afterSubmitHref: `/listening/results/${encodeURIComponent(open.attemptId)}`,
  };
}

async function findWritingAttempt(excludeKey?: string | null): Promise<UnfinishedAttemptState | null> {
  const result = await listActiveWritingPaperAttempts();
  const open = (result.items ?? []).find(
    (attempt) => attempt.state !== 'abandoned'
      && attempt.state !== 'expired'
      && (!excludeKey || attempt.scenarioId !== excludeKey),
  );
  if (!open) return null;
  const title = await getWritingScenario(open.scenarioId)
    .then((scenario) => scenario.title ?? null)
    .catch(() => null);
  // The paper clock: reading and writing both count; once writing ends the
  // upload window is what is left.
  const remaining = open.phase === 'reading'
    ? open.readingSecondsRemaining + open.writingSecondsRemaining
    : open.phase === 'writing'
      ? open.writingSecondsRemaining
      : open.uploadSecondsRemaining;
  // A paper letter is submitted after writing time ends, from the attempt page.
  const canSubmit = open.phase === 'upload' || open.phase === 'late_upload';
  return {
    skill: 'writing',
    attemptId: open.id,
    examName: title ?? 'Your Writing case',
    resumeHref: `/writing/paper/attempt/${encodeURIComponent(open.id)}`,
    remainingSeconds: Number.isFinite(remaining) ? Math.max(0, remaining) : null,
    answered: null,
    totalQuestions: null,
    canSubmit,
    submitHint: canSubmit ? null : 'Your letter can be submitted once the writing time has ended.',
    endNote: 'Nothing is marked. No assessment credit is used.',
    afterSubmitHref: `/writing/paper/attempt/${encodeURIComponent(open.id)}`,
  };
}

async function findSpeakingAttempt(): Promise<UnfinishedAttemptState | null> {
  const home = await fetchSpeakingHome();
  const open = (home.pastAttempts ?? []).find((attempt) => {
    const state = (attempt.state ?? '').toLowerCase();
    return state === 'in_progress' || state === 'in-progress' || state === 'draft';
  });
  if (!open) return null;
  return {
    skill: 'speaking',
    attemptId: open.attemptId,
    examName: 'Speaking role play',
    resumeHref: open.route,
    remainingSeconds: null,
    answered: null,
    totalQuestions: null,
    canSubmit: true,
    submitHint: null,
    endNote: 'Nothing is marked, and no credits are spent unless you submit for review.',
    afterSubmitHref: `/speaking/sessions/${encodeURIComponent(open.attemptId)}`,
  };
}

/**
 * Raised when the modal has already been shown for a refused start, so callers
 * do not also paint the old inline error. Surfaced to the learner only by the modal.
 */
export class UnfinishedAttemptHandledError extends Error {
  constructor() {
    super('The unfinished attempt is shown in the dialog.');
    this.name = 'UnfinishedAttemptHandledError';
  }
}

/** The Speaking refusal names its blocking session (exam or practice card) directly. */
export function speakingConflictAttempt(
  kind: 'exam' | 'practice',
  sessionId: string,
): UnfinishedAttemptState {
  return {
    skill: 'speaking',
    attemptId: sessionId,
    examName: kind === 'exam' ? 'Speaking exam' : 'Speaking role play',
    resumeHref: kind === 'exam'
      ? `/speaking/exam/${encodeURIComponent(sessionId)}`
      : `/speaking/sessions/${encodeURIComponent(sessionId)}`,
    remainingSeconds: null,
    answered: null,
    totalQuestions: null,
    canSubmit: true,
    submitHint: null,
    endNote: 'Nothing is marked, and no credits are spent unless you submit for review.',
    afterSubmitHref: `/speaking/sessions/${encodeURIComponent(sessionId)}`,
  };
}

export async function findUnfinishedAttempt(
  skill: UnfinishedSkill,
  options: UnfinishedAttemptLookup = {},
): Promise<UnfinishedAttemptState | null> {
  switch (skill) {
    case 'reading':
      return findReadingAttempt(options.excludeKey);
    case 'listening':
      return findListeningAttempt(options.excludeKey);
    case 'writing':
      return findWritingAttempt(options.excludeKey);
    case 'speaking':
      return findSpeakingAttempt();
    default:
      return null;
  }
}

/** The existing per-subtest submit call. Returns the attempt's next surface. */
async function submitAttempt(attempt: UnfinishedAttemptState): Promise<void> {
  switch (attempt.skill) {
    case 'reading':
      await submitReadingAttempt(attempt.attemptId);
      return;
    case 'listening':
      await submitListeningAttempt(attempt.attemptId);
      return;
    case 'writing':
      await submitWritingPaperAttempt(attempt.attemptId);
      return;
    case 'speaking':
      await submitSpeakingSessionForMarking(attempt.attemptId);
      return;
    default:
      return;
  }
}

/** The existing per-subtest end call. */
async function endAttempt(attempt: UnfinishedAttemptState): Promise<void> {
  switch (attempt.skill) {
    case 'reading':
      await abandonReadingAttempt(attempt.attemptId);
      return;
    case 'listening':
      await abandonListeningAttempt(attempt.attemptId);
      return;
    case 'writing':
      await abandonWritingPaperAttempt(attempt.attemptId);
      return;
    case 'speaking':
      await abandonSpeakingSession(attempt.attemptId);
      return;
    default:
      return;
  }
}

export function formatAttemptClock(totalSeconds: number): string {
  const safe = Math.max(0, Math.floor(totalSeconds));
  const hours = Math.floor(safe / 3600);
  const minutes = Math.floor((safe % 3600) / 60);
  const seconds = safe % 60;
  const pad = (value: number) => String(value).padStart(2, '0');
  return hours > 0 ? `${hours}:${pad(minutes)}:${pad(seconds)}` : `${pad(minutes)}:${pad(seconds)}`;
}

interface UnfinishedAttemptDialogProps {
  attempt: UnfinishedAttemptState | null;
  onClose: () => void;
  onSettled: () => void;
}

/**
 * The modal itself: what is open, how long is left, and the four actions.
 * Ending asks for confirmation first and states the credit consequence.
 */
export function UnfinishedAttemptDialog({ attempt, onClose, onSettled }: UnfinishedAttemptDialogProps) {
  const router = useRouter();
  const [busy, setBusy] = useState<'submit' | 'end' | null>(null);
  const [confirmingEnd, setConfirmingEnd] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const label = attempt ? SKILL_LABEL[attempt.skill] : '';

  const remainingLabel = useMemo(() => {
    if (!attempt) return null;
    if (attempt.remainingSeconds == null) return null;
    return formatAttemptClock(attempt.remainingSeconds);
  }, [attempt]);

  const resume = useCallback(() => {
    if (!attempt) return;
    onClose();
    router.push(attempt.resumeHref);
  }, [attempt, onClose, router]);

  const submit = useCallback(async () => {
    if (!attempt || !attempt.canSubmit || busy) return;
    setBusy('submit');
    setError(null);
    try {
      await submitAttempt(attempt);
      onClose();
      onSettled();
      router.push(attempt.afterSubmitHref ?? attempt.resumeHref);
    } catch (err) {
      setError(readErrorMessage(err, `Could not submit your ${label} attempt.`));
      setBusy(null);
    }
  }, [attempt, busy, label, onClose, onSettled, router]);

  const end = useCallback(async () => {
    if (!attempt || busy) return;
    setBusy('end');
    setError(null);
    try {
      await endAttempt(attempt);
      onClose();
      onSettled();
      router.refresh();
    } catch (err) {
      setError(readErrorMessage(err, `Could not end your ${label} attempt.`));
      setBusy(null);
      setConfirmingEnd(false);
    }
  }, [attempt, busy, label, onClose, onSettled, router]);

  if (!attempt) return null;

  return (
    <Modal
      open
      onClose={() => {
        if (!busy) onClose();
      }}
      title={`You have an unfinished ${label} attempt`}
      size="md"
      data-testid="unfinished-attempt-dialog"
    >
      <div className="space-y-4" data-testid={`unfinished-attempt-${attempt.skill}`}>
        <div className="rounded-2xl border border-border bg-background-light px-4 py-3">
          <p className="eyebrow text-muted">{OPEN_THING[attempt.skill]}</p>
          <p className="mt-0.5 text-base font-bold text-navy" dir="ltr">{attempt.examName}</p>
          <div className="mt-2 flex flex-wrap items-center gap-x-4 gap-y-1 text-xs font-semibold text-muted">
            {remainingLabel ? (
              <span className="inline-flex items-center gap-1.5" data-testid="unfinished-attempt-remaining">
                <Clock className="h-3.5 w-3.5" aria-hidden="true" />
                {remainingLabel} left
              </span>
            ) : (
              <span className="inline-flex items-center gap-1.5">
                <Clock className="h-3.5 w-3.5" aria-hidden="true" />
                No timer running on this attempt
              </span>
            )}
            {attempt.answered != null ? (
              <span data-testid="unfinished-attempt-progress">
                {attempt.answered}
                {attempt.totalQuestions ? ` of ${attempt.totalQuestions}` : ''} answered
              </span>
            ) : null}
          </div>
        </div>

        <p className="text-sm leading-6 text-muted">
          Only one {label} attempt can be open at a time. Resume it, or close it, before starting another.
        </p>

        {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

        {confirmingEnd ? (
          <div className="space-y-3 rounded-2xl border border-danger/30 bg-danger/5 px-4 py-3" data-testid="unfinished-attempt-end-confirm">
            <p className="text-sm font-semibold text-navy">End this attempt?</p>
            <p className="text-sm leading-6 text-muted">{attempt.endNote}</p>
            <div className="flex flex-col gap-2 sm:flex-row sm:justify-end">
              <Button variant="outline" onClick={() => setConfirmingEnd(false)} disabled={busy === 'end'}>
                Keep my attempt
              </Button>
              <Button
                variant="destructive"
                onClick={() => void end()}
                loading={busy === 'end'}
                data-testid="unfinished-attempt-end-confirm-button"
              >
                End attempt
              </Button>
            </div>
          </div>
        ) : (
          <div className="flex flex-col gap-2">
            <Button variant="primary" onClick={resume} disabled={busy !== null} data-testid="unfinished-attempt-resume">
              <PlayCircle className="h-4 w-4" aria-hidden="true" />
              Resume Attempt
            </Button>
            <div>
              <Button
                variant="secondary"
                fullWidth
                onClick={() => void submit()}
                loading={busy === 'submit'}
                disabled={!attempt.canSubmit || busy !== null}
                data-testid="unfinished-attempt-submit"
              >
                <Send className="h-4 w-4" aria-hidden="true" />
                Submit Attempt
              </Button>
              {attempt.submitHint ? (
                <p className="mt-1 text-xs font-semibold text-muted">{attempt.submitHint}</p>
              ) : null}
            </div>
            <Button
              variant="outline"
              onClick={() => setConfirmingEnd(true)}
              disabled={busy !== null}
              data-testid="unfinished-attempt-end"
            >
              <Square className="h-4 w-4" aria-hidden="true" />
              End Attempt
            </Button>
            <Button variant="ghost" onClick={onClose} disabled={busy !== null} data-testid="unfinished-attempt-cancel">
              Cancel
            </Button>
          </div>
        )}
      </div>
    </Modal>
  );
}

/**
 * Surface-level gate. Call `check()` before starting a new attempt: it returns
 * false (and opens the modal) when an attempt is already open. `handleStartError`
 * does the same when the server refuses the start, so the learner never sees the
 * old inline error. Render `dialog` on the page.
 */
export function useUnfinishedAttemptGate(skill: UnfinishedSkill) {
  const [attempt, setAttempt] = useState<UnfinishedAttemptState | null>(null);
  const [checking, setChecking] = useState(false);

  const check = useCallback(async (options: UnfinishedAttemptLookup = {}): Promise<boolean> => {
    if (checking) return false;
    setChecking(true);
    try {
      const open = await findUnfinishedAttempt(skill, options);
      if (open) {
        setAttempt(open);
        return false;
      }
      return true;
    } catch {
      // Never block a start on a failed lookup: the server still enforces its own rule.
      return true;
    } finally {
      setChecking(false);
    }
  }, [checking, skill]);

  const handleStartError = useCallback(async (err: unknown, options: UnfinishedAttemptLookup = {}): Promise<boolean> => {
    const message = readErrorMessage(err, '');
    const looksLikeOpenAttempt = /in progress|already have|another .*attempt|resume it/i.test(message);
    if (!looksLikeOpenAttempt) return false;
    const open = await findUnfinishedAttempt(skill, options).catch(() => null);
    if (!open) return false;
    setAttempt(open);
    return true;
  }, [skill]);

  const close = useCallback(() => setAttempt(null), []);
  const settled = useCallback(() => setAttempt(null), []);

  const dialog = (
    <UnfinishedAttemptDialog attempt={attempt} onClose={close} onSettled={settled} />
  );

  return { check, handleStartError, dialog, open: attempt != null };
}
