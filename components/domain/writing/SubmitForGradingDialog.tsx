'use client';

import type { MouseEvent } from 'react';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';

/**
 * A real mouse click or tap has `detail >= 1`; Enter/Space on a focused button (and scripted clicks) fire `click`
 * with `detail === 0`. The owner's rule (brief of 3 Nov 2026): no keyboard action may ever finalise a letter.
 */
export function isPointerActivation(event: MouseEvent<HTMLElement>): boolean {
  return event.detail > 0;
}

/** The one manual submission confirmation for typed Writing letters. Cancel returns to the untouched draft. */
export function SubmitForGradingDialog({
  open,
  onCancel,
  onConfirm,
}: {
  open: boolean;
  onCancel: () => void;
  onConfirm: () => void;
}) {
  return (
    <Modal open={open} onClose={onCancel} title="MANUAL SUBMISSION CONFIRMATION" size="sm">
      <p className="text-sm leading-relaxed text-muted">
        Are you sure you want to submit your letter for grading? Once submitted, you will not be able to make further changes.
      </p>
      <div className="mt-5 flex flex-col gap-2 sm:flex-row sm:justify-end">
        <Button type="button" variant="outline" onClick={onCancel}>
          Cancel
        </Button>
        <Button
          type="button"
          variant="primary"
          data-testid="writing-submit-confirm"
          tabIndex={-1}
          onClick={(event) => {
            if (isPointerActivation(event)) onConfirm();
          }}
        >
          Yes, Submit for Grading
        </Button>
      </div>
    </Modal>
  );
}
