'use client';

import { AlertTriangle, CheckCircle2, Loader2 } from 'lucide-react';
import { cn } from '@/lib/utils';

export type SettingsSaveState = 'idle' | 'saving' | 'saved' | 'error';

/**
 * One consistent, announced save result for every settings preference: "Saving...", "Saved" or the failure with a way forward.
 * `role="status"` makes screen readers announce it; nothing is ever saved silently or failed silently.
 */
export function SaveStatus({
  state,
  error,
  savedLabel = 'Saved',
  className,
}: {
  state: SettingsSaveState;
  error?: string | null;
  savedLabel?: string;
  className?: string;
}) {
  return (
    <p role="status" aria-live="polite" className={cn('flex min-h-5 items-center gap-1.5 text-sm', className)}>
      {state === 'saving' ? (
        <>
          <Loader2 className="h-4 w-4 animate-spin text-muted" aria-hidden="true" />
          <span className="text-muted">Saving...</span>
        </>
      ) : null}
      {state === 'saved' ? (
        <>
          <CheckCircle2 className="h-4 w-4 text-success-strong" aria-hidden="true" />
          <span className="font-semibold text-success-strong">{savedLabel}</span>
        </>
      ) : null}
      {state === 'error' ? (
        <>
          <AlertTriangle className="h-4 w-4 text-danger-strong" aria-hidden="true" />
          <span className="font-semibold text-danger-strong">{error || 'Could not save. Please try again.'}</span>
        </>
      ) : null}
    </p>
  );
}
