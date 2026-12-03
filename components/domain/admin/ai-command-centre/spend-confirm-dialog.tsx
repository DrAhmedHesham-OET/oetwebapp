'use client';

import { useState } from 'react';
import { createRoot } from 'react-dom/client';
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/admin/ui/alert-dialog';

/**
 * The "This will cost about $X. Continue?" question as an in-page dialog. It replaces the browser's own confirm box, which some browsers and every
 * automated test browser dismiss on their own: the yes was then never sent and a Writing generation above the confirmation limit could not start
 * (production QA, 3 Dec 2026). Resolves true only when the person presses Continue.
 */
export function askToSpend(message: string, estimateUsd: string | null): Promise<boolean> {
  return new Promise((resolve) => {
    const host = document.createElement('div');
    document.body.appendChild(host);
    const root = createRoot(host);
    let settled = false;
    // Continue fires its own click and then the dialog's close: only the first answer counts.
    const finish = (yes: boolean) => {
      if (settled) return;
      settled = true;
      resolve(yes);
      // Let the closing animation start before the dialog leaves the page.
      setTimeout(() => {
        root.unmount();
        host.remove();
      }, 200);
    };
    root.render(<SpendDialog message={message} estimateUsd={estimateUsd} onDone={finish} />);
  });
}

function SpendDialog({ message, estimateUsd, onDone }: { message: string; estimateUsd: string | null; onDone: (yes: boolean) => void }) {
  const [open, setOpen] = useState(true);
  const close = (yes: boolean) => {
    setOpen(false);
    onDone(yes);
  };
  return (
    <AlertDialog open={open} onOpenChange={(next) => { if (!next) close(false); }}>
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Confirm the cost</AlertDialogTitle>
          <AlertDialogDescription>{message}</AlertDialogDescription>
        </AlertDialogHeader>
        <AlertDialogFooter>
          <AlertDialogCancel onClick={() => close(false)}>Cancel</AlertDialogCancel>
          <AlertDialogAction onClick={() => close(true)}>{estimateUsd ? `Continue (about $${estimateUsd})` : 'Continue'}</AlertDialogAction>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}
