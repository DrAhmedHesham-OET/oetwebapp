'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { AlertTriangle, CheckCircle2, RotateCcw } from 'lucide-react';

import { ProofDropzone } from '@/components/billing/proof-dropzone';
import { uploadManualPaymentProof } from '@/lib/api/manual-payment-upload';
import { ApiError } from '@/lib/api/client';
import { cn } from '@/lib/utils';

export interface UploadedProof {
  proofId: string;
  fileName: string;
}

type UploadState =
  | { kind: 'idle' }
  | { kind: 'uploading'; file: File; percent: number }
  | { kind: 'done'; file: File; proofId: string }
  | { kind: 'failed'; file: File; message: string };

const UPLOAD_ERRORS: Record<string, string> = {
  manual_payment_proof_required: 'That file is empty. Please choose your transfer screenshot or receipt.',
  manual_payment_proof_too_large: 'That file is too large. The limit is 10 MB — please choose a smaller screenshot.',
  manual_payment_proof_invalid_type: 'Please upload an image (JPG, PNG, GIF, WEBP) or a PDF.',
};

function describeUploadError(err: unknown): string {
  if (err instanceof ApiError) {
    return UPLOAD_ERRORS[err.code] ?? err.userMessage ?? 'The upload did not finish. Please try again.';
  }
  return 'The upload did not finish. Please try again.';
}

/**
 * Step 2 of a manual payment: the receipt is uploaded to the platform the moment it is chosen, with a real
 * progress bar. The parent only ever receives a proof id after the upload FINISHED SUCCESSFULLY; while it is
 * uploading, failed or removed the parent gets `null`, so the submit button stays off and nothing is
 * ever marked as submitted on the back of an unfinished upload.
 */
export function ProofUploader({
  onChange,
  onBusyChange,
  disabled,
}: {
  onChange: (proof: UploadedProof | null) => void;
  onBusyChange?: (busy: boolean) => void;
  /** Lock the control (for example while the submission is being sent). */
  disabled?: boolean;
}) {
  const [state, setState] = useState<UploadState>({ kind: 'idle' });
  const controllerRef = useRef<AbortController | null>(null);
  const runRef = useRef(0);
  const onChangeRef = useRef(onChange);
  const onBusyRef = useRef(onBusyChange);
  useEffect(() => {
    onChangeRef.current = onChange;
    onBusyRef.current = onBusyChange;
  });

  useEffect(() => () => controllerRef.current?.abort(), []);

  const start = useCallback(async (file: File) => {
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;
    const run = ++runRef.current;

    onChangeRef.current(null);
    onBusyRef.current?.(true);
    setState({ kind: 'uploading', file, percent: 0 });
    try {
      const result = await uploadManualPaymentProof(file, {
        signal: controller.signal,
        onProgress: (percent) => {
          if (runRef.current !== run) return;
          setState((current) => (current.kind === 'uploading' ? { ...current, percent } : current));
        },
      });
      if (runRef.current !== run) return;
      setState({ kind: 'done', file, proofId: result.proofId });
      onChangeRef.current({ proofId: result.proofId, fileName: file.name });
    } catch (err) {
      if (runRef.current !== run) return;
      if (err instanceof DOMException && err.name === 'AbortError') return;
      setState({ kind: 'failed', file, message: describeUploadError(err) });
      onChangeRef.current(null);
    } finally {
      if (runRef.current === run) onBusyRef.current?.(false);
    }
  }, []);

  const remove = useCallback(() => {
    runRef.current += 1;
    controllerRef.current?.abort();
    controllerRef.current = null;
    setState({ kind: 'idle' });
    onChangeRef.current(null);
    onBusyRef.current?.(false);
  }, []);

  const file = state.kind === 'idle' ? null : state.file;

  return (
    <div className={cn(disabled && 'pointer-events-none opacity-60')} aria-disabled={disabled || undefined}>
      <ProofDropzone
        value={file}
        onChange={(next) => {
          if (next) void start(next);
          else remove();
        }}
      />

      <div aria-live="polite" role="status" className="mt-2 text-sm">
        {state.kind === 'uploading' ? (
          <div>
            <div className="flex items-center justify-between gap-3 text-xs font-medium text-navy">
              <span>Uploading your receipt…</span>
              <span className="tabular-nums">{state.percent}%</span>
            </div>
            <div
              className="mt-1.5 h-2 w-full overflow-hidden rounded-full bg-border"
              role="progressbar"
              aria-label="Receipt upload progress"
              aria-valuemin={0}
              aria-valuemax={100}
              aria-valuenow={state.percent}
            >
              <div className="h-full rounded-full bg-primary transition-[width] duration-200" style={{ width: `${state.percent}%` }} />
            </div>
            <p className="mt-1.5 text-xs text-muted">Keep this page open until the upload finishes.</p>
          </div>
        ) : null}

        {state.kind === 'done' ? (
          <p className="flex items-center gap-2 text-xs font-medium text-success-strong">
            <CheckCircle2 className="h-4 w-4 shrink-0" aria-hidden="true" />
            <span className="min-w-0 break-words">Receipt uploaded: {state.file.name}</span>
          </p>
        ) : null}

        {state.kind === 'failed' ? (
          <div role="alert" className="rounded-xl border border-danger/30 bg-danger/5 p-3">
            <p className="flex items-start gap-2 text-xs font-medium text-danger-strong">
              <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
              <span className="min-w-0 break-words">{state.message}</span>
            </p>
            <p className="mt-1 text-xs text-muted">Your payment has not been submitted. Retry the upload or choose another file.</p>
            <div className="mt-2 flex flex-wrap gap-2">
              <button
                type="button"
                onClick={() => void start(state.file)}
                className="inline-flex min-h-11 items-center gap-1.5 rounded-control border border-border bg-surface px-3 text-xs font-semibold text-navy hover:bg-background-light focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
              >
                <RotateCcw className="h-3.5 w-3.5" aria-hidden="true" /> Retry upload
              </button>
            </div>
          </div>
        ) : null}
      </div>
    </div>
  );
}
