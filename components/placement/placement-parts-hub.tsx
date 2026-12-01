import { useState } from 'react';
import { CheckCircle2, CircleDot, Loader2 } from 'lucide-react';
import type { PlacementSessionState } from '@/lib/api/placement';
import { PARTS, PRIMARY_BUTTON, SECONDARY_BUTTON, partTimeEstimate, type PartKey } from './placement-shared';

/**
 * The parts of a complete attempt, in one place. Any part that is not finished can be opened in any order, so a part
 * that fails on this device (for example Speaking with no microphone) never blocks another one. The candidate can
 * also see the results so far, or finish with the parts they have done: every other skill is then labelled as not
 * assessed and no overall level is given.
 */

type PartStatus = 'pending' | 'in_progress' | 'complete';

function statusOf(state: PlacementSessionState, key: PartKey): PartStatus {
  const raw =
    key === 'LS' ? state.ls_status
      : key === 'RD' ? state.rd_status
        : key === 'LSN' ? state.lsn_status
          : key === 'SPK' ? state.spk_status
            : state.wrt_status;
  return raw === 'complete' ? 'complete' : raw === 'in_progress' ? 'in_progress' : 'pending';
}

const STATUS_TEXT: Record<PartStatus, string> = {
  pending: 'Not started',
  in_progress: 'In progress',
  complete: 'Done',
};

export function PartsHub({
  state,
  busy,
  error,
  onOpen,
  onResultsSoFar,
  onFinish,
  onBack,
}: {
  state: PlacementSessionState;
  busy: boolean;
  error: string | null;
  onOpen: (key: PartKey) => void;
  onResultsSoFar: () => void;
  onFinish: () => void;
  /** Return to where the candidate was. Absent when there is nothing to return to. */
  onBack?: () => void;
}) {
  const [confirmingFinish, setConfirmingFinish] = useState(false);
  const allDone = PARTS.every((part) => statusOf(state, part.key) === 'complete');
  const anyDone = PARTS.some((part) => statusOf(state, part.key) === 'complete');

  return (
    <section className="space-y-5 rounded-2xl border border-border bg-surface p-5 sm:p-6" aria-labelledby="placement-hub-heading">
      <div className="space-y-2">
        <h2 id="placement-hub-heading" className="text-xl font-semibold text-navy">
          Your test parts
        </h2>
        <p className="text-sm leading-relaxed text-muted">
          Your progress is saved. Open any part that is not finished, in any order. If a part does not work on this device,
          carry on with another one and come back to it later.
        </p>
      </div>

      <ol className="space-y-3">
        {PARTS.map((part, index) => {
          const status = statusOf(state, part.key);
          return (
            <li key={part.key} className="flex flex-col gap-3 rounded-xl border border-border bg-background-light p-4 sm:flex-row sm:items-center sm:justify-between">
              <div className="flex items-start gap-3">
                {status === 'complete' ? (
                  <CheckCircle2 className="mt-0.5 h-5 w-5 shrink-0 text-success-strong" aria-hidden />
                ) : (
                  <CircleDot className="mt-0.5 h-5 w-5 shrink-0 text-muted" aria-hidden />
                )}
                <div className="space-y-0.5">
                  <p className="text-sm font-semibold text-navy">
                    Part {index + 1} - {part.name}
                  </p>
                  <p className="text-xs text-muted">
                    {part.measures}. {partTimeEstimate(part.key)}.
                  </p>
                  <p className="text-xs font-semibold text-muted">
                    <span className="sr-only">Status: </span>
                    {STATUS_TEXT[status]}
                  </p>
                </div>
              </div>
              {status === 'complete' ? null : (
                <button
                  type="button"
                  onClick={() => onOpen(part.key)}
                  disabled={busy}
                  className={SECONDARY_BUTTON}
                  aria-label={`${status === 'in_progress' ? 'Continue' : 'Start'} part ${index + 1}, ${part.name}`}
                >
                  {status === 'in_progress' ? 'Continue' : 'Start'}
                </button>
              )}
            </li>
          );
        })}
      </ol>

      {error ? (
        <p role="alert" className="text-sm text-danger-strong">
          {error}
        </p>
      ) : null}

      <div className="flex flex-col gap-3 sm:flex-row sm:flex-wrap">
        {allDone ? (
          <button type="button" onClick={onFinish} disabled={busy} className={PRIMARY_BUTTON}>
            {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : null}
            See my result
          </button>
        ) : null}
        {anyDone ? (
          <button type="button" onClick={onResultsSoFar} disabled={busy} className={SECONDARY_BUTTON}>
            See my results so far
          </button>
        ) : null}
        {onBack ? (
          <button type="button" onClick={onBack} disabled={busy} className={SECONDARY_BUTTON}>
            Back
          </button>
        ) : null}
      </div>

      {allDone ? null : (
        <div className="space-y-2 rounded-xl border border-border bg-background-light p-4">
          {confirmingFinish ? (
            <>
              <p className="text-sm leading-relaxed text-navy" role="alert">
                Finish now? The parts you have not done will be shown as not assessed, and you will not get an overall
                level. You can take any skill on its own later.
              </p>
              <div className="flex flex-col gap-2 sm:flex-row">
                <button type="button" onClick={onFinish} disabled={busy || !anyDone} className={PRIMARY_BUTTON}>
                  {busy ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden /> : null}
                  Yes, finish with what I have done
                </button>
                <button type="button" onClick={() => setConfirmingFinish(false)} disabled={busy} className={SECONDARY_BUTTON}>
                  No, keep going
                </button>
              </div>
              {anyDone ? null : <p className="text-xs text-muted">Finish one part first, so there is something to report.</p>}
            </>
          ) : (
            <button type="button" onClick={() => setConfirmingFinish(true)} disabled={busy || !anyDone} className="text-sm font-semibold text-primary underline disabled:opacity-60">
              Finish with the parts I have done
            </button>
          )}
        </div>
      )}
    </section>
  );
}
