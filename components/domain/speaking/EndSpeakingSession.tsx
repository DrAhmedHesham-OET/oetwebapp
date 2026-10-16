'use client';

/**
 * Candidate-facing "End session" for a Speaking attempt that is still open (owner order 16 Oct 2026).
 *
 * One live Speaking place is allowed per learner, so an abandoned Full Mock or practice card would otherwise block
 * every new start with no way out. Ending is permanent (the attempt can never be resumed), frees the live place at
 * once, keeps every card that was already revealed charged, and never charges a card that was not revealed.
 * Used by Attempt Activity and by the "you already have a session" refusal (`SpeakingSessionConflict`).
 */
import { useState } from 'react';
import Link from 'next/link';
import { Loader2, Play, Square } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';
import { ApiError } from '@/lib/api/client';
import { endSpeakingExamSession } from '@/lib/api/speaking-exams';
import { abandonSpeakingSession } from '@/lib/api/speaking-sessions';
import { speakingResumeRoute, type BlockingSpeakingSession } from '@/lib/api/speaking-admission';

export type EndableSpeakingSession = BlockingSpeakingSession;

export function endSpeakingAttempt(target: EndableSpeakingSession) {
  return target.kind === 'exam' ? endSpeakingExamSession(target.id) : abandonSpeakingSession(target.id);
}

export interface EndSpeakingSessionButtonProps {
  target: EndableSpeakingSession;
  /** Called once the server confirms the attempt is ended. */
  onEnded: () => void;
  label?: string;
  className?: string;
}

export function EndSpeakingSessionButton({ target, onEnded, label = 'End session', className }: EndSpeakingSessionButtonProps) {
  const [open, setOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const what = target.kind === 'exam' ? 'Full Speaking Mock' : 'Speaking card';

  const confirm = async () => {
    if (busy) return;
    setBusy(true);
    setError(null);
    try {
      await endSpeakingAttempt(target);
      setOpen(false);
      onEnded();
    } catch (err) {
      setError(err instanceof ApiError ? err.userMessage : 'Could not end the session. Please try again.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <>
      <Button
        type="button"
        variant="outline"
        size="sm"
        className={className}
        onClick={() => {
          setError(null);
          setOpen(true);
        }}
      >
        <Square className="h-3.5 w-3.5" aria-hidden="true" />
        {label}
      </Button>
      <Modal open={open} onClose={() => (busy ? undefined : setOpen(false))} title={`End this ${what}?`} size="sm">
        <div className="space-y-3 text-sm text-foreground">
          <p>
            This <strong>permanently ends</strong> the attempt. You will not be able to resume it, and the session is
            closed straight away so you can start a new Speaking card or Full Mock immediately.
          </p>
          <p className="text-muted">
            A card you have already started stays used and is not refunded. A card you have not reached yet is not
            charged.
          </p>
          {error ? (
            <p className="rounded-md bg-rose-50 px-3 py-2 text-rose-700" role="alert">
              {error}
            </p>
          ) : null}
          <div className="flex flex-col-reverse gap-2 pt-1 sm:flex-row sm:justify-end">
            <Button type="button" variant="outline" onClick={() => setOpen(false)} disabled={busy}>
              Keep it
            </Button>
            <Button type="button" variant="destructive" onClick={confirm} disabled={busy}>
              {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" /> : null}
              Yes, end session
            </Button>
          </div>
        </div>
      </Modal>
    </>
  );
}

export interface SpeakingSessionConflictProps {
  /** The attempt the server named as blocking, or null when it named none (the message is then shown alone). */
  blocking: BlockingSpeakingSession | null;
  message: string;
  /** Called after the blocking attempt was ended; the page clears the refusal and the learner can start again. */
  onEnded: () => void;
}

/** The refusal of "you already have a live Speaking session": names what to do instead of a dead end. */
export function SpeakingSessionConflict({ blocking, message, onEnded }: SpeakingSessionConflictProps) {
  return (
    <div className="mt-5 space-y-3 rounded-md bg-rose-50 px-3 py-3 text-sm text-rose-700" role="alert">
      <p>{message}</p>
      {blocking ? (
        <div className="flex flex-col gap-2 sm:flex-row">
          <Button asChild variant="primary" size="sm">
            <Link href={speakingResumeRoute(blocking.kind, blocking.id)}>
              <Play className="h-3.5 w-3.5" aria-hidden="true" />
              Resume current session
            </Link>
          </Button>
          <EndSpeakingSessionButton target={blocking} onEnded={onEnded} label="End current session" />
        </div>
      ) : (
        <p>
          Open <Link href="/submissions?subtest=speaking" className="font-semibold underline">Attempt activity</Link> to
          resume or end it.
        </p>
      )}
    </div>
  );
}
