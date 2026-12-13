/**
 * The refusal of "you already have a live Speaking session": one live place is allowed per learner.
 * Candidates cannot end or abandon an open attempt (owner order 13 Dec 2026): they resume it and finish it.
 */
import Link from 'next/link';
import { Play } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { speakingResumeRoute, type BlockingSpeakingSession } from '@/lib/api/speaking-admission';

export interface SpeakingSessionConflictProps {
  /** The attempt the server named as blocking, or null when it named none (the message is then shown alone). */
  blocking: BlockingSpeakingSession | null;
  message: string;
}

/** Names what to do instead of a dead end. */
export function SpeakingSessionConflict({ blocking, message }: SpeakingSessionConflictProps) {
  return (
    <div className="mt-5 space-y-3 rounded-md bg-rose-50 px-3 py-3 text-sm text-rose-700" role="alert">
      <p>{message}</p>
      {blocking ? (
        <Button asChild variant="primary" size="sm">
          <Link href={speakingResumeRoute(blocking.kind, blocking.id)}>
            <Play className="h-3.5 w-3.5" aria-hidden="true" />
            Resume current session
          </Link>
        </Button>
      ) : (
        <p>
          Open <Link href="/submissions?subtest=speaking" className="font-semibold underline">Attempt activity</Link> to
          resume it.
        </p>
      )}
    </div>
  );
}
