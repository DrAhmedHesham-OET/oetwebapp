'use client';

import { useState } from 'react';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';

const OBJECTIVE_COPY =
  'The attempt is closed without marking and cannot be reopened. Credits used to start it are not returned. If you only want a pause, just leave the page and come back: your answers are saved, but the timer keeps running.';

/** The learner's own way out of an unfinished attempt, with a confirmation step. */
export function AbandonAttemptButton({ onConfirm, description = OBJECTIVE_COPY }: { onConfirm: () => Promise<void>; description?: string }) {
  const [open, setOpen] = useState(false);
  const [busy, setBusy] = useState(false);

  const confirm = async () => {
    setBusy(true);
    try {
      await onConfirm();
    } finally {
      setBusy(false);
      setOpen(false);
    }
  };

  return (
    <>
      <Button variant="ghost" onClick={() => setOpen(true)} data-testid="abandon-attempt">
        Abandon
      </Button>
      <Modal open={open} onClose={() => setOpen(false)} title="Abandon this attempt?">
        <p className="text-sm leading-6 text-muted">{description}</p>
        <div className="mt-5 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button variant="ghost" onClick={() => setOpen(false)}>Keep my attempt</Button>
          <Button variant="primary" onClick={() => void confirm()} loading={busy} data-testid="abandon-attempt-confirm">
            Yes, abandon
          </Button>
        </div>
      </Modal>
    </>
  );
}
