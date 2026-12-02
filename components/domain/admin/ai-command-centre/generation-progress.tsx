'use client';

import { useEffect, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { aiCommandCentreApi, type AccJobDetail } from '@/lib/api/ai-command-centre';
import { Notice, StatusBadge, errorText, formatTime, usd } from './shared';

const POLL_MS = 3000;
/** A job waiting on an Anthropic Message Batch can take hours: read it less often. */
const BATCH_POLL_MS = 30000;
/** A job still waiting for the ai-worker after this long, with no step started, probably has no worker to run it right now. */
const STALL_MS = 3 * 60 * 1000;
/** How many times a failed job is resumed for the owner before the exact error is shown with a manual button. */
export const MAX_AUTO_RETRIES = 2;

const WAITING = new Set(['queued', 'run_requested', 'running']);
const RESUMABLE = new Set(['failed', 'paused', 'blocked']);

// A job stopped by a switch, the provider list or the daily or monthly limit would only stop again: resuming it automatically is pointless, so the owner sees the reason.
const CONFIGURATION_STOP =
  /switched off|not in the allowed|daily limit|monthly limit|spend limit|spend cap|budget_cap_reached|is not active|no bundle|not allowed|forbidden|paid provider calls|aicc_(generation_disabled|review_disabled|writing_paid_off|provider_not_allowed|daily_cap_reached|monthly_cap_reached|agent_not_active|no_bundle|bundle_no_model|not_grounded|forbidden)/i;

function retryable(detail: AccJobDetail): boolean {
  if (!RESUMABLE.has(detail.job.status)) return false;
  return !CONFIGURATION_STOP.test(`${detail.job.errorCode ?? ''} ${detail.job.errorMessage ?? ''}`);
}

const sleep = (ms: number) => new Promise<void>((resolve) => setTimeout(resolve, ms));

const STEP_TONE: Record<string, 'success' | 'info' | 'danger' | 'muted' | 'warning'> = { succeeded: 'success', running: 'info', failed: 'danger', pending: 'muted', skipped: 'muted' };
const STEP_WORD: Record<string, string> = { succeeded: 'done', running: 'working', failed: 'failed', pending: 'waiting', skipped: 'skipped' };

function plainStage(name: string, labels: Record<string, string>): string {
  return labels[name] ?? name.replace(/^[a-z]+\./, '').replace(/_/g, ' ');
}

interface Props {
  /** The job exactly as the one-click generate call returned it. */
  initial: AccJobDetail;
  /** Step name to plain words, for example { 'wr.skeleton': 'Planning the case' }. */
  stageLabels: Record<string, string>;
  /** Shown when the job completes. */
  readyText: string;
  /** Label of the button that opens the finished draft. */
  openLabel: string;
  onOpen: (detail: AccJobDetail) => void;
  heading?: string;
}

/** Follows ONE generation job from "asked to run" to "done": live stage list, money spent so far, up to two automatic resumes of a job that failed for a
 *  reason a retry can fix, and then the exact error with a manual button. The job keeps running in the ai-worker if this page is closed; it also appears in the Jobs tab. */
export default function GenerationProgress({ initial, stageLabels, readyText, openLabel, onOpen, heading }: Props) {
  const [session, setSession] = useState<{ start: AccJobDetail; n: number }>({ start: initial, n: 0 });
  const [detail, setDetail] = useState<AccJobDetail>(initial);
  const [note, setNote] = useState<string | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [stalled, setStalled] = useState(false);

  useEffect(() => {
    let cancelled = false;
    async function follow() {
      let current = session.start;
      let retries = 0;
      let dropped = 0;
      // Restarted after every resume: a resumed job is queued again, and the worker gets its three minutes from that moment.
      let followingSince = Date.now();
      setDetail(current);
      setProblem(null);
      setStalled(false);
      while (!cancelled) {
        if (WAITING.has(current.job.status)) {
          await sleep(current.batchWaitingSince ? BATCH_POLL_MS : POLL_MS);
          if (cancelled) return;
          try {
            current = await aiCommandCentreApi.job(current.job.id);
            dropped = 0;
            setDetail(current);
            const notPickedUp = (current.job.status === 'queued' || current.job.status === 'run_requested') && current.steps.every((x) => x.status === 'pending');
            setStalled(notPickedUp && Date.now() - followingSince > STALL_MS);
          } catch (e) {
            // A dropped poll is not a failed job: keep waiting, but stop when the connection stays broken.
            dropped += 1;
            if (dropped >= 5) {
              setProblem(`${errorText(e)} The job keeps running in the background; refresh to check it.`);
              return;
            }
          }
          continue;
        }

        if (retryable(current) && retries < MAX_AUTO_RETRIES) {
          retries += 1;
          setNote(`Retrying automatically (${retries} of ${MAX_AUTO_RETRIES})...`);
          try {
            current = await aiCommandCentreApi.requestJobResume(current.job.id);
            followingSince = Date.now();
            setStalled(false);
            setDetail(current);
          } catch (e) {
            setNote(null);
            setProblem(errorText(e));
            return;
          }
          continue;
        }

        setNote(null);
        setStalled(false);
        return;
      }
    }

    void follow();
    return () => {
      cancelled = true;
    };
  }, [session]);

  async function tryAgain() {
    setBusy(true);
    setProblem(null);
    try {
      const resumed = await aiCommandCentreApi.requestJobResume(detail.job.id);
      setSession((s) => ({ start: resumed, n: s.n + 1 }));
    } catch (e) {
      setProblem(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  const status = detail.job.status;
  const waiting = WAITING.has(status);
  const stopped = RESUMABLE.has(status);

  return (
    <div className="space-y-2 rounded-admin-lg border border-admin-border p-3 text-sm">
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-medium text-admin-fg-default">{heading ?? `Job ${detail.job.id.slice(0, 8)}`}</span>
        <StatusBadge status={status} />
        <span className="text-xs text-admin-fg-muted">spent so far {usd(detail.spentUsd)}</span>
      </div>
      <ol className="space-y-1">
        {detail.steps.map((s) => (
          <li key={s.id} className="flex flex-wrap items-center gap-2">
            <Badge variant={STEP_TONE[s.status] ?? 'muted'} size="sm">
              {STEP_WORD[s.status] ?? s.status}
            </Badge>
            <span>{plainStage(s.name, stageLabels)}</span>
            {s.costUsd !== null && s.costUsd !== undefined ? <span className="text-xs text-admin-fg-muted">actual cost {usd(s.costUsd)}</span> : null}
            {s.status === 'failed' && s.errorMessage ? <span className="text-xs text-red-700 dark:text-red-300">{s.errorMessage}</span> : null}
          </li>
        ))}
      </ol>
      {waiting && detail.batchWaitingSince ? (
        <Notice tone="info">
          Waiting for batch result (submitted {formatTime(detail.batchWaitingSince)}). A batch can take up to the batch wait limit (aicc.batch.max_wait_hours, 24 hours unless changed). You can leave this page: the job keeps running
          and also appears in the Jobs tab; cancelling the job cancels the batch.
        </Notice>
      ) : waiting ? (
        <p className="text-xs text-admin-fg-muted">This takes a few minutes. You can leave this page: the job keeps running and also appears in the Jobs tab.</p>
      ) : null}
      {waiting && stalled ? (
        <Notice tone="info">Still waiting for the background worker to pick this job up. It will run when the worker is available; you can check the Jobs tab.</Notice>
      ) : null}
      {note ? <Notice tone="info">{note}</Notice> : null}
      {problem ? <Notice tone="error">{problem}</Notice> : null}
      {stopped && !note ? (
        <div className="space-y-2">
          <Notice tone="error">{detail.job.errorMessage ?? `The job is ${status}.`}</Notice>
          <Button size="sm" variant="outline" className="min-h-11" loading={busy} onClick={() => void tryAgain()}>
            Try again
          </Button>
        </div>
      ) : null}
      {status === 'completed' ? (
        <div className="space-y-2">
          <Notice tone="ok">{readyText}</Notice>
          {detail.job.resultAssetVersionId ? (
            <Button className="min-h-11" onClick={() => onOpen(detail)}>
              {openLabel}
            </Button>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}
