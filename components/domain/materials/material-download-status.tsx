'use client';

import { AlertTriangle, CheckCircle2, ExternalLink, Loader2, RotateCw, Share2, X } from 'lucide-react';
import { cn } from '@/lib/utils';
import {
  MAX_IN_PAGE_ATTEMPTS,
  formatEta,
  formatTransferBytes,
  formatTransferSpeed,
  type DownloadState,
} from '@/lib/materials-download';

const ACTION =
  'pressable inline-flex min-h-11 items-center gap-1.5 rounded-lg px-3 py-1.5 text-xs font-semibold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary lg:min-h-8';

function ProgressBar({ percent, indeterminate, label }: { percent: number | null; indeterminate?: boolean; label: string }) {
  const value = percent === null ? undefined : Math.round(percent);
  return (
    <div
      role="progressbar"
      aria-label={label}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={indeterminate ? undefined : value}
      className="h-2 w-full overflow-hidden rounded-full bg-muted/20"
    >
      <div
        className={cn('h-full rounded-full bg-primary transition-[width] duration-200', indeterminate && 'w-1/3 animate-pulse')}
        style={indeterminate ? undefined : { width: `${Math.max(2, Math.min(100, percent ?? 0))}%` }}
      />
    </div>
  );
}

/**
 * The download manager's face: separate Preparing and Downloading states, real bytes / speed / time left when the app can
 * measure them, and a specific, actionable reason with Retry when something fails. Rendered under a file row or folder card.
 */
export function MaterialDownloadStatus({
  state,
  onRetry,
  onCancel,
  onDismiss,
  onShareAgain,
  className,
}: {
  state: DownloadState;
  onRetry: () => void;
  onCancel: () => void;
  onDismiss: () => void;
  /** Phone / tablet app: open the Save / Share sheet again for the file already on the device. */
  onShareAgain?: () => void;
  className?: string;
}) {
  if (state.phase === 'idle') return null;

  const shell = cn('mt-2.5 space-y-2 rounded-xl border border-border bg-background-light/60 px-3 py-2.5 text-xs', className);

  if (state.phase === 'queued') {
    return (
      <div className={shell} role="status" aria-live="polite">
        <p className="flex items-center gap-2 font-semibold text-navy">
          <Loader2 className="h-3.5 w-3.5 animate-spin text-primary" aria-hidden="true" />
          Starting download…
        </p>
      </div>
    );
  }

  if (state.phase === 'preparing') {
    const prepare = state.prepare;
    const percent = prepare && prepare.totalBytes > 0 ? (prepare.doneBytes / prepare.totalBytes) * 100 : null;
    return (
      <div className={shell} role="status" aria-live="polite">
        <div className="flex items-center justify-between gap-2">
          <p className="flex items-center gap-2 font-semibold text-navy">
            <Loader2 className="h-3.5 w-3.5 animate-spin text-primary" aria-hidden="true" />
            {prepare?.waiting ? 'Waiting in line to prepare your ZIP archive…' : 'Preparing ZIP archive…'}
          </p>
          <button type="button" onClick={onCancel} className={cn(ACTION, 'text-muted hover:bg-muted/10')} aria-label="Cancel download">
            <X className="h-3.5 w-3.5" aria-hidden="true" />
            Cancel
          </button>
        </div>
        <ProgressBar percent={percent} indeterminate={percent === null || prepare?.waiting} label="Preparing ZIP archive" />
        <p className="tabular-nums text-muted">
          {prepare && prepare.totalFiles > 0 ? `${prepare.doneFiles} of ${prepare.totalFiles} files added` : 'Getting the file list ready'}
          {prepare && prepare.totalBytes > 0 && !prepare.waiting
            ? ` · ${formatTransferBytes(prepare.doneBytes)} of ${formatTransferBytes(prepare.totalBytes)}`
            : ''}
        </p>
        <p className="text-muted">Your download starts automatically when the archive is ready. You can keep browsing.</p>
      </div>
    );
  }

  if (state.phase === 'downloading' || state.phase === 'interrupted') {
    const speed = formatTransferSpeed(state.bytesPerSecond);
    const eta = formatEta(state.etaSeconds);
    const total = state.totalBytes;
    return (
      <div className={shell} role="status" aria-live="polite">
        <div className="flex items-center justify-between gap-2">
          <p className={cn('flex items-center gap-2 font-semibold', state.phase === 'interrupted' ? 'text-warning-strong' : 'text-navy')}>
            <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden="true" />
            {state.phase === 'interrupted' ? 'Connection interrupted' : 'Downloading'}
            {state.percent !== null && state.phase === 'downloading' ? (
              <span className="tabular-nums text-primary">{Math.floor(state.percent)}%</span>
            ) : null}
          </p>
          <button type="button" onClick={onCancel} className={cn(ACTION, 'text-muted hover:bg-muted/10')} aria-label="Cancel download">
            <X className="h-3.5 w-3.5" aria-hidden="true" />
            Cancel
          </button>
        </div>
        <ProgressBar percent={state.percent} indeterminate={state.percent === null} label="Download progress" />
        <p className="flex flex-wrap items-center justify-between gap-x-3 gap-y-0.5 tabular-nums text-muted">
          <span>
            {formatTransferBytes(state.receivedBytes)}
            {total ? ` / ${formatTransferBytes(total)}` : ''}
          </span>
          <span>{[speed, eta].filter(Boolean).join(' · ')}</span>
        </p>
        {state.notice ? <p className="text-warning-strong">{state.notice}</p> : null}
        {state.attempt > 0 && state.phase === 'interrupted' ? (
          <p className="text-muted">Reconnecting (attempt {state.attempt} of {MAX_IN_PAGE_ATTEMPTS})…</p>
        ) : null}
      </div>
    );
  }

  if (state.phase === 'handed_off') {
    return (
      <div className={cn(shell, 'border-info/30 bg-info/10')} role="status" aria-live="polite">
        <div className="flex items-start justify-between gap-2">
          <p className="flex items-start gap-2 font-semibold text-navy">
            <CheckCircle2 className="mt-px h-3.5 w-3.5 shrink-0 text-info" aria-hidden="true" />
            Download started in your browser
          </p>
          <button type="button" onClick={onDismiss} className={cn(ACTION, 'text-muted hover:bg-muted/10')} aria-label="Dismiss">
            <X className="h-3.5 w-3.5" aria-hidden="true" />
          </button>
        </div>
        {state.notice ? <p className="text-muted">{state.notice}</p> : null}
        {state.fallbackUrl ? (
          <a
            href={state.fallbackUrl}
            rel="noopener"
            className={cn(ACTION, 'bg-info/10 text-info hover:bg-info/20')}
          >
            <ExternalLink className="h-3.5 w-3.5" aria-hidden="true" />
            Nothing happened? Tap to start it again
          </a>
        ) : null}
      </div>
    );
  }

  if (state.phase === 'completed') {
    return (
      <div className={cn(shell, 'border-success/30 bg-success/10')} role="status" aria-live="polite">
        <div className="flex items-start justify-between gap-2">
          <p className="flex items-start gap-2 font-semibold text-success-strong">
            <CheckCircle2 className="mt-px h-3.5 w-3.5 shrink-0" aria-hidden="true" />
            <span>
              Download complete
              {state.totalBytes ? <span className="ms-1 tabular-nums font-normal">({formatTransferBytes(state.totalBytes)})</span> : null}
            </span>
          </p>
          <button type="button" onClick={onDismiss} className={cn(ACTION, 'text-muted hover:bg-muted/10')} aria-label="Dismiss">
            <X className="h-3.5 w-3.5" aria-hidden="true" />
          </button>
        </div>
        {state.notice ? <p className="text-muted">{state.notice}</p> : null}
        {state.savedUri && onShareAgain ? (
          <button type="button" onClick={onShareAgain} className={cn(ACTION, 'bg-success/10 text-success-strong hover:bg-success/20')}>
            <Share2 className="h-3.5 w-3.5" aria-hidden="true" />
            Save or open again
          </button>
        ) : null}
      </div>
    );
  }

  // failed
  const failure = state.failure;
  return (
    <div className={cn(shell, 'border-danger/30 bg-danger/10')} role="alert">
      <div className="flex items-start justify-between gap-2">
        <p className="flex items-start gap-2 font-semibold text-danger-strong">
          <AlertTriangle className="mt-px h-3.5 w-3.5 shrink-0" aria-hidden="true" />
          <span>Download failed</span>
        </p>
        <button type="button" onClick={onDismiss} className={cn(ACTION, 'text-muted hover:bg-muted/10')} aria-label="Dismiss">
          <X className="h-3.5 w-3.5" aria-hidden="true" />
        </button>
      </div>
      <p className="text-navy">{failure?.message ?? 'The download could not be completed. Please try again.'}</p>
      {failure?.detail ? <p className="break-words text-[11px] text-muted">Details: {failure.detail}</p> : null}
      <div className="flex flex-wrap items-center gap-2">
        {failure?.retryable !== false ? (
          <button type="button" onClick={onRetry} className={cn(ACTION, 'bg-primary/10 text-primary-dark hover:bg-primary/20')}>
            <RotateCw className="h-3.5 w-3.5" aria-hidden="true" />
            Retry
          </button>
        ) : null}
        {state.fallbackUrl ? (
          <a href={state.fallbackUrl} rel="noopener" className={cn(ACTION, 'bg-info/10 text-info hover:bg-info/20')}>
            <ExternalLink className="h-3.5 w-3.5" aria-hidden="true" />
            Download in your browser instead
          </a>
        ) : null}
      </div>
    </div>
  );
}
