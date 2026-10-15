'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, Download, Play, Square } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Checkbox } from '@/components/admin/ui/checkbox';
import { Input } from '@/components/admin/ui/input';
import { isApiError } from '@/lib/api';
import { SamiLiveRunAssets } from '@/components/domain/admin/ai-assistant/sami-live-run-assets';
import {
  cancelSamiLiveRun,
  fetchSamiLiveRunResults,
  fetchSamiLiveRunStatus,
  startSamiLiveRun,
  type LiveRunResult,
  type LiveRunStatus,
  type LiveRunTurn,
  type LiveRunWording,
} from '@/lib/ai-assistant/sami-live-run-api';

const POLL_MS = 5000;
const PAGE = 200;

type BadgeVariant = 'default' | 'primary' | 'secondary' | 'success' | 'warning' | 'danger' | 'info' | 'muted';

const OUTCOME: Record<string, { label: string; variant: BadgeVariant }> = {
  ok: { label: 'OK', variant: 'success' },
  provider_busy_or_unavailable: { label: 'Provider busy', variant: 'warning' },
  access_denied: { label: 'Access denied', variant: 'danger' },
  timeout: { label: 'Timeout', variant: 'danger' },
  error: { label: 'Error', variant: 'danger' },
  cancelled: { label: 'Cancelled', variant: 'muted' },
  setup_failed: { label: 'Setup failed', variant: 'warning' },
  needs_attachment: { label: 'Needs attachment', variant: 'info' },
  no_wording: { label: 'No wording', variant: 'muted' },
};

const HANDLED: Record<string, { label: string; variant: BadgeVariant }> = {
  deterministic: { label: 'Server answer', variant: 'primary' },
  assisted: { label: 'Model, verified block', variant: 'info' },
  model_hint: { label: 'Model, matcher hint only', variant: 'secondary' },
  model_unresolved: { label: 'Model, unresolved', variant: 'warning' },
  model_only: { label: 'Model only', variant: 'default' },
  none: { label: 'None', variant: 'muted' },
};

const WORDINGS: { value: LiveRunWording; label: string; hint: string }[] = [
  { value: 'en', label: 'English', hint: "The owner's canonical question" },
  { value: 'ar', label: 'Arabic', hint: 'First Arabic variant in the bank' },
  { value: 'mixed', label: 'Mixed Arabic-English', hint: 'First code-switched variant' },
];

const STATE_LABEL: Record<string, string> = {
  running: 'Running',
  completed: 'Completed',
  cancelled: 'Cancelled',
  interrupted: 'Interrupted (server restarted)',
  failed: 'Failed',
};

function errorText(err: unknown, fallback: string): string {
  if (isApiError(err)) return err.userMessage || err.message || fallback;
  return err instanceof Error && err.message ? err.message : fallback;
}

function fmtElapsed(seconds: number): string {
  const total = Math.max(0, Math.round(seconds));
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  return h > 0 ? `${h}h ${m}m ${s}s` : m > 0 ? `${m}m ${s}s` : `${s}s`;
}

function preview(text: string, max = 140): string {
  const flat = text.replace(/\s+/g, ' ').trim();
  return flat.length > max ? `${flat.slice(0, max)}…` : flat;
}

function mergeBySeq(current: LiveRunResult[], incoming: LiveRunResult[]): LiveRunResult[] {
  const bySeq = new Map<number, LiveRunResult>();
  for (const row of current) bySeq.set(row.seq, row);
  for (const row of incoming) bySeq.set(row.seq, row);
  return Array.from(bySeq.values()).sort((a, b) => a.seq - b.seq);
}

function OutcomeBadge({ value }: { value: string }) {
  const badge = OUTCOME[value] ?? { label: value, variant: 'default' as BadgeVariant };
  return (
    <Badge variant={badge.variant} intensity="tinted" size="sm">
      {badge.label}
    </Badge>
  );
}

function HandledBadge({ value }: { value: string }) {
  const badge = HANDLED[value] ?? { label: value, variant: 'default' as BadgeVariant };
  return (
    <Badge variant={badge.variant} intensity="tinted" size="sm">
      {badge.label}
    </Badge>
  );
}

function TurnDetail({ title, turn }: { title: string; turn: LiveRunTurn }) {
  return (
    <div className="space-y-2 rounded-admin border border-admin-border p-3">
      <div className="flex flex-wrap items-center gap-2">
        <span className="text-xs font-semibold text-admin-fg-strong">{title}</span>
        <OutcomeBadge value={turn.outcome} />
        <HandledBadge value={turn.handledBy} />
        <span className="text-xs text-admin-fg-muted">{turn.latencyMs.toLocaleString()} ms</span>
      </div>
      <p className="text-xs text-admin-fg-muted">Asked: {turn.question}</p>
      <pre className="max-h-72 overflow-auto whitespace-pre-wrap break-words rounded-admin-sm bg-admin-bg-subtle p-3 text-xs text-admin-fg-default">
        {turn.answerText || turn.errorMessage || '(no answer text)'}
        {turn.answerTruncated ? '\n…[truncated]' : ''}
      </pre>
      <dl className="grid grid-cols-1 gap-x-4 gap-y-1 text-xs sm:grid-cols-2">
        <div>
          <dt className="inline text-admin-fg-muted">Navigation row: </dt>
          <dd className="inline">
            {turn.navSource
              ? `${turn.navSource} / ${turn.navOutcome ?? '-'}${turn.navReason ? ` (${turn.navReason})` : ''}`
              : 'none recorded'}
          </dd>
        </div>
        <div>
          <dt className="inline text-admin-fg-muted">Resolved intent: </dt>
          <dd className="inline">
            {turn.resolvedIntentId ?? '-'}
            {turn.matchMethod ? ` via ${turn.matchMethod}${turn.matchCached ? ' (remembered)' : ''}` : ''}
            {turn.score != null ? ` · score ${turn.score}` : ''}
          </dd>
        </div>
        <div>
          <dt className="inline text-admin-fg-muted">Resource / route: </dt>
          <dd className="inline">
            {turn.resourceId ?? '-'} {turn.route ? `· ${turn.route}` : ''}
          </dd>
        </div>
        <div>
          <dt className="inline text-admin-fg-muted">Joined on: </dt>
          <dd className="inline">{turn.joinedOn ?? '-'}</dd>
        </div>
        <div>
          <dt className="inline text-admin-fg-muted">Served by: </dt>
          <dd className="inline">
            {turn.servedProvider ? `${turn.servedProvider} / ${turn.servedModel ?? '?'}` : 'no model call'}
            {turn.failedAttempts > 0 ? ` · ${turn.failedAttempts} failed attempt(s)` : ''}
          </dd>
        </div>
        <div>
          <dt className="inline text-admin-fg-muted">Tokens (all calls in the turn): </dt>
          <dd className="inline">
            {turn.promptTokens.toLocaleString()} in · {turn.completionTokens.toLocaleString()} out · $
            {turn.costUsd.toFixed(4)}
          </dd>
        </div>
        <div>
          <dt className="inline text-admin-fg-muted">Intent classifier: </dt>
          <dd className="inline">
            {turn.classifierCalls > 0
              ? `${turn.classifierCalls} call(s) · ${turn.classifierTokens.toLocaleString()} tokens`
              : 'no model call'}
            {` · budget used at start ${turn.classifierBudgetUsedAtStart} of 8`}
            {turn.classifierRateLimited ? ' · probably rate limited (inferred)' : ''}
          </dd>
        </div>
        <div className="sm:col-span-2">
          <dt className="inline text-admin-fg-muted">Links in the answer: </dt>
          <dd className="inline break-all">{turn.links.length > 0 ? turn.links.join('  ·  ') : 'none'}</dd>
        </div>
        <div className="sm:col-span-2">
          <dt className="inline text-admin-fg-muted">Tools called: </dt>
          <dd className="inline">
            {turn.toolCalls.length > 0
              ? turn.toolCalls.map((t) => `${t.name}${t.isError ? ' (error)' : ''}`).join(', ')
              : 'none'}
          </dd>
        </div>
        {turn.errorCode && (
          <div className="sm:col-span-2">
            <dt className="inline text-admin-fg-muted">Error: </dt>
            <dd className="inline">
              {turn.errorCode}
              {turn.errorMessage ? ` · ${turn.errorMessage}` : ''}
              {turn.streamedChars > 0 && !turn.answerText ? ` · ${turn.streamedChars} streamed characters not stored` : ''}
            </dd>
          </div>
        )}
      </dl>
    </div>
  );
}

/**
 * Admin > Sami > "Live response run".
 *
 * Asks the production candidate chatbot the owner's 200 canonical questions, one fresh conversation each,
 * as a TEST learner, and stores what it actually answered so a report can score every answer against its
 * expected behaviour. This is NOT the navigation Self-check: it drives the real candidate path and calls
 * the paid AI provider whenever a question reaches the model and can write to the test learner's account
 * (preference, availability, plan, scores, reminders, handoffs), so it starts only on this explicit click
 * with the test learner's id typed twice, runs one conversation at a time, and is never scheduled and never
 * run in CI.
 */
export function SamiLiveRun() {
  const [userId, setUserId] = useState('');
  const [confirmUserId, setConfirmUserId] = useState('');
  const [wordings, setWordings] = useState<Record<LiveRunWording, boolean>>({ en: true, ar: false, mixed: false });
  const [onlyIntents, setOnlyIntents] = useState('');
  const [confirmed, setConfirmed] = useState(false);
  const [status, setStatus] = useState<LiveRunStatus | null>(null);
  const [lastRunId, setLastRunId] = useState<string | null>(null);
  const [results, setResults] = useState<LiveRunResult[]>([]);
  const [selectedSeq, setSelectedSeq] = useState<number | null>(null);
  const [starting, setStarting] = useState(false);
  const [cancelling, setCancelling] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [pollError, setPollError] = useState<string | null>(null);

  const alive = useRef(false);
  // Last state the server reported: a transient poll error must not stop polling a run that is running.
  const runningRef = useRef(false);
  // True once a status poll has worked: until then a failed poll is retried, with a growing delay.
  const everPolled = useRef(false);
  const failures = useRef(0);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  // Generation of the poll chain: only the newest chain may reschedule, so overlapping chains (a start,
  // a cancel, the dev-mode double effect) cannot multiply or double-advance the results cursor.
  const chain = useRef(0);
  // Results pulls run one at a time.
  const syncing = useRef<Promise<void>>(Promise.resolve());
  // The run whose rows the page is showing now: a queued pull for any other run does nothing.
  const targetRun = useRef<string | null>(null);
  const loaded = useRef<{ runId: string | null; count: number }>({ runId: null, count: 0 });

  const pullResults = useCallback(async (runId: string) => {
    if (targetRun.current !== runId) return;
    if (loaded.current.runId !== runId) {
      loaded.current = { runId, count: 0 };
      setResults([]);
      setSelectedSeq(null);
    }
    // Pull pages until caught up; rows are written in question order, so `count` is a stable cursor.
    for (;;) {
      const from = loaded.current.count;
      const page = await fetchSamiLiveRunResults(runId, from, PAGE);
      if (!alive.current || targetRun.current !== runId || loaded.current.runId !== runId) return;
      // The cursor moved while this request was in flight: read again from where it is now.
      if (loaded.current.count !== from) continue;
      if (page.items.length === 0) break;
      loaded.current = { runId, count: from + page.items.length };
      setResults((previous) => mergeBySeq(previous, page.items));
      if (page.items.length < PAGE) break;
    }
  }, []);

  const syncResults = useCallback(
    (runId: string): Promise<void> => {
      const next = syncing.current.then(() => pullResults(runId));
      // A failed pull must not wedge the queue: the next call starts from a settled promise.
      syncing.current = next.catch(() => undefined);
      return next;
    },
    [pullResults],
  );

  const poll = useCallback(async () => {
    const mine = ++chain.current;
    if (timer.current) {
      clearTimeout(timer.current);
      timer.current = null;
    }
    const current = () => alive.current && chain.current === mine;
    const schedule = (ms: number) => {
      if (!current()) return;
      if (timer.current) clearTimeout(timer.current);
      timer.current = setTimeout(() => void poll(), ms);
    };

    try {
      const latest = await fetchSamiLiveRunStatus();
      if (!current()) return;
      everPolled.current = true;
      failures.current = 0;
      runningRef.current = latest.run?.state === 'running';
      setPollError(null);
      setStatus(latest.run);
      setLastRunId(latest.lastRunId);
      const runId = latest.run?.runId ?? latest.lastRunId;
      targetRun.current = runId;
      if (runId) await syncResults(runId);
      if (current() && latest.run?.state === 'running') schedule(POLL_MS);
    } catch (err) {
      if (!current()) return;
      failures.current += 1;
      setPollError(errorText(err, 'Could not read the run status.'));
      // Keep trying while a run is going, and until the first poll has worked at all; back off a little.
      if (runningRef.current || !everPolled.current) {
        schedule(Math.min(POLL_MS * (failures.current + 1), 30_000));
      }
    }
  }, [syncResults]);

  useEffect(() => {
    alive.current = true;
    void poll();
    return () => {
      alive.current = false;
      chain.current += 1;
      if (timer.current) {
        clearTimeout(timer.current);
        timer.current = null;
      }
    };
  }, [poll]);

  const chosenWordings = useMemo(
    () => WORDINGS.filter((w) => wordings[w.value]).map((w) => w.value),
    [wordings],
  );
  const intentIds = useMemo(
    () => onlyIntents.split(/[\s,]+/).map((s) => s.trim()).filter((s) => s.length > 0),
    [onlyIntents],
  );

  const running = status?.state === 'running';
  const idsMatch = userId.trim().length > 0 && userId.trim() === confirmUserId.trim();
  const canStart = !running && !starting && idsMatch && chosenWordings.length > 0 && confirmed;

  const start = async () => {
    setStarting(true);
    setError(null);
    try {
      const run = await startSamiLiveRun({
        userId: userId.trim(),
        confirmUserId: confirmUserId.trim(),
        wordings: chosenWordings,
        intentIds: intentIds.length > 0 ? intentIds : undefined,
        confirm: true,
      });
      if (!alive.current) return;
      targetRun.current = run.runId;
      loaded.current = { runId: run.runId, count: 0 };
      setResults([]);
      setSelectedSeq(null);
      runningRef.current = run.state === 'running';
      setStatus(run);
      setConfirmed(false);
      setConfirmUserId('');
      void poll();
    } catch (err) {
      if (alive.current) {
        setError(errorText(err, 'Could not start the run.'));
        // A replayed POST can find the run it already started: make that run visible.
        if (isApiError(err) && err.code === 'run_in_progress') void poll();
      }
    } finally {
      if (alive.current) setStarting(false);
    }
  };

  const cancel = async () => {
    if (!status) return;
    setCancelling(true);
    setError(null);
    try {
      await cancelSamiLiveRun(status.runId);
      void poll();
    } catch (err) {
      if (alive.current) setError(errorText(err, 'Could not cancel the run.'));
    } finally {
      if (alive.current) setCancelling(false);
    }
  };

  const download = () => {
    const runId = status?.runId ?? lastRunId ?? 'run';
    const payload = { exportedAt: new Date().toISOString(), run: status, results };
    const blob = new Blob([JSON.stringify(payload, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = `sami-live-run-${runId.slice(0, 8)}.json`;
    document.body.appendChild(link);
    link.click();
    link.remove();
    URL.revokeObjectURL(url);
  };

  const selected = results.find((r) => r.seq === selectedSeq) ?? null;
  const shownRunId = status?.runId ?? lastRunId;

  return (
    <div className="space-y-4">
      <SamiLiveRunAssets />

      <Card>
        <CardHeader className="flex-col items-start gap-1">
          <CardTitle>Sami live response run</CardTitle>
          <CardDescription>
            Asks the production candidate chatbot the 200 canonical questions, one fresh conversation each, as a test
            learner, and stores what it actually answered so each answer can be scored against its expected behaviour.
            Most location, access and boundary answers are built by the server without a model; a reworded question can
            still use one small classifier call, and every question that reaches the model calls the paid provider.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-4 p-4 pt-0 sm:p-5 sm:pt-0">
          <div className="space-y-2 rounded-admin border border-[var(--admin-danger)] bg-admin-bg-subtle p-3 text-xs text-admin-fg-default">
            <p className="flex items-start gap-2 font-semibold text-admin-fg-strong">
              <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0 text-[var(--admin-danger)]" aria-hidden="true" />
              Never use a real candidate&apos;s account. Use a dedicated test candidate only.
            </p>
            <p>
              Sami has write tools, so this run is not read-only. Besides real conversations, usage records and
              navigation rows (threads are titled &quot;SAMI live run&quot; so they can be found and archived), a
              question can durably change the test learner&apos;s language preference, availability, study plan and
              saved scores, set a reminder (a real notification), open a tutor or support handoff (a real request to
              staff), report an answer (also a support handoff) and, through the upgrade tool, add checkout-return
              records. Planning and memory questions run last, and the account&apos;s preference and availability are
              recorded before and after the run (with the handoff and checkout-record counts) so they can be
              restored by hand.
            </p>
            <p>
              Use a candidate whose package includes Sami, and do not use that account elsewhere while a run is in
              progress: tokens are attributed by learner and time window. The platform kill switch, the per-user AI
              disable and the companion gate are honoured, never bypassed. Questions that need a file, a voice note or
              the page the learner is on are not asked (recorded as needs attachment).
            </p>
            <p>
              The matcher&apos;s model classifier allows 8 calls per learner per 10 minutes. After that budget is spent,
              reworded questions are no longer classified and may be answered differently from production; those rows
              are flagged.
            </p>
          </div>

          <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
            <Input
              label="Test learner id"
              hint="LearnerUser id, for example learner_0a1b2c... Must be an active candidate, never staff."
              value={userId}
              onChange={(e) => setUserId(e.target.value)}
              disabled={running}
              autoComplete="off"
              spellCheck={false}
            />
            <Input
              label="Re-type the test learner id to confirm"
              hint="Must match exactly. This is the account the run will write to."
              value={confirmUserId}
              onChange={(e) => setConfirmUserId(e.target.value)}
              disabled={running}
              autoComplete="off"
              spellCheck={false}
              error={confirmUserId.length > 0 && !idsMatch ? 'The two ids do not match.' : undefined}
            />
            <Input
              label="Only these intent ids (optional)"
              hint="Comma separated intent ids (NAV_SAMI_LOCATION, ...), or packs SCN_STUDY_PLAN, SCN_LINK_GUARD, SCN_ATTACH, SCN_SURFACE, SCN_ADMIN_FACTS. RESET_A0 or RESET_A1 first puts the test learner on a clean baseline. Empty runs all 200."
              value={onlyIntents}
              onChange={(e) => setOnlyIntents(e.target.value)}
              disabled={running}
              autoComplete="off"
              spellCheck={false}
            />
          </div>

          <fieldset className="space-y-2" disabled={running}>
            <legend className="text-xs font-medium text-admin-fg-strong">Wordings to ask</legend>
            <div className="flex flex-wrap gap-x-6 gap-y-2">
              {WORDINGS.map((w) => (
                <Checkbox
                  key={w.value}
                  label={w.label}
                  description={w.hint}
                  checked={wordings[w.value]}
                  onCheckedChange={(checked) => setWordings((prev) => ({ ...prev, [w.value]: checked === true }))}
                />
              ))}
            </div>
          </fieldset>

          <Checkbox
            label="I understand this calls the paid AI provider on production, writes real conversations and can change the test learner's account."
            checked={confirmed}
            onCheckedChange={(checked) => setConfirmed(checked === true)}
            disabled={running}
          />

          <div className="flex flex-wrap items-center gap-3">
            <Button
              variant="primary"
              size="md"
              loading={starting}
              loadingText="Starting..."
              startIcon={<Play className="h-4 w-4" />}
              disabled={!canStart}
              onClick={() => void start()}
            >
              Start live run
            </Button>
            {running && (
              <Button
                variant="destructive"
                size="md"
                loading={cancelling}
                loadingText="Cancelling..."
                startIcon={<Square className="h-4 w-4" />}
                onClick={() => void cancel()}
              >
                Cancel run
              </Button>
            )}
            <Button
              variant="secondary"
              size="md"
              startIcon={<Download className="h-4 w-4" />}
              disabled={results.length === 0}
              onClick={download}
            >
              Download JSON
            </Button>
          </div>
          {error && (
            <p role="alert" className="break-words text-xs text-[var(--admin-danger)]">
              {error}
            </p>
          )}
          {pollError && (
            <p role="status" className="break-words text-xs text-[var(--admin-warning)]">
              {pollError}
              {running ? ' The run is still going; this page keeps trying.' : ''}
            </p>
          )}
        </CardContent>
      </Card>

      {status && (
        <Card>
          <CardHeader className="flex-wrap gap-2">
            <CardTitle>
              {STATE_LABEL[status.state] ?? status.state}
              <span className="ml-2 text-xs font-normal text-admin-fg-muted">run {status.runId.slice(0, 8)}</span>
            </CardTitle>
            <span className="text-xs text-admin-fg-muted">
              {status.done} of {status.total} questions · {status.turnsExecuted} of {status.plannedTurns} turns ·{' '}
              {fmtElapsed(status.elapsedSeconds)}
            </span>
          </CardHeader>
          <CardContent className="space-y-3 p-4 pt-0 sm:p-5 sm:pt-0">
            <progress
              className="h-2 w-full overflow-hidden rounded-full"
              value={status.done}
              max={Math.max(1, status.total)}
              aria-label="Run progress"
            />
            <div className="flex flex-wrap gap-2">
              {Object.entries(status.outcomes).map(([key, count]) => (
                <span key={key} className="inline-flex items-center gap-1 text-xs">
                  <OutcomeBadge value={key} />
                  <span className="tabular-nums">{count}</span>
                </span>
              ))}
              {Object.entries(status.handledBy).map(([key, count]) => (
                <span key={`h-${key}`} className="inline-flex items-center gap-1 text-xs">
                  <HandledBadge value={key} />
                  <span className="tabular-nums">{count}</span>
                </span>
              ))}
            </div>
            <p className="text-xs text-admin-fg-muted">
              Test learner {status.userId}
              {status.planName ? ` · package ${status.planName}` : status.planCode ? ` · package ${status.planCode}` : ''}
              {' · '}
              {status.promptTokens.toLocaleString()} tokens in, {status.completionTokens.toLocaleString()} out · $
              {status.costUsd.toFixed(4)} estimated
              {status.currentIntentId && running ? ` · now asking ${status.currentIntentId} (${status.currentWording})` : ''}
            </p>
            {status.classifierCalls > 0 && (
              <p className="text-xs text-admin-fg-muted">
                The matcher&apos;s intent classifier made {status.classifierCalls} model call(s) (counted separately
                from the answering call).
              </p>
            )}
            {status.classifierRateLimited > 0 && (
              <p role="status" className="text-xs text-[var(--admin-warning)]">
                {status.classifierRateLimited} turn(s) met an exhausted classifier budget (8 per learner per 10 minutes)
                and ended unmatched. They may differ from production behaviour; this is inferred, not recorded.
              </p>
            )}
            {status.persistFailures > 0 && (
              <p role="alert" className="text-xs text-[var(--admin-danger)]">
                {status.persistFailures} result row(s) could not be stored; they are missing from the results below.
              </p>
            )}
            {status.error && (
              <p role="alert" className="text-xs text-[var(--admin-danger)]">
                {status.error}
              </p>
            )}
          </CardContent>
        </Card>
      )}

      {results.length > 0 && (
        <Card>
          <CardHeader className="flex-wrap gap-2">
            <CardTitle>Results</CardTitle>
            <span className="text-xs text-admin-fg-muted">
              {results.length} rows{shownRunId ? ` · run ${shownRunId.slice(0, 8)}` : ''}
              {!status && lastRunId ? ' (last stored run)' : ''}
            </span>
          </CardHeader>
          <CardContent className="space-y-4 p-4 pt-0 sm:p-5 sm:pt-0">
            <div className="overflow-x-auto rounded-admin border border-admin-border">
              <table className="w-full min-w-[1100px] text-left text-xs">
                <thead className="bg-admin-bg-subtle text-admin-fg-muted">
                  <tr>
                    <th className="px-3 py-2 font-medium">#</th>
                    <th className="px-3 py-2 font-medium">Intent</th>
                    <th className="px-3 py-2 font-medium">Wording</th>
                    <th className="px-3 py-2 font-medium">Question</th>
                    <th className="px-3 py-2 font-medium">Handled by</th>
                    <th className="px-3 py-2 font-medium">Outcome</th>
                    <th className="px-3 py-2 font-medium">Latency</th>
                    <th className="px-3 py-2 font-medium">Answer</th>
                  </tr>
                </thead>
                <tbody>
                  {results.map((r) => (
                    <tr
                      key={r.seq}
                      className={`border-t border-admin-border align-top ${
                        r.seq === selectedSeq ? 'bg-[var(--admin-primary-tint)]' : ''
                      }`}
                    >
                      <td className="px-3 py-2 tabular-nums">{r.seq}</td>
                      <td className="px-3 py-2">
                        <button
                          type="button"
                          className="text-left font-medium text-admin-fg-strong underline-offset-2 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]"
                          aria-pressed={r.seq === selectedSeq}
                          onClick={() => setSelectedSeq(r.seq === selectedSeq ? null : r.seq)}
                        >
                          {r.intentId}
                        </button>
                        <div className="text-3xs text-admin-fg-muted">
                          {String(r.intentNumber).padStart(3, '0')} · {r.group}
                          {r.p0 ? ' · P0' : ''}
                        </div>
                      </td>
                      <td className="px-3 py-2">{r.wording}</td>
                      <td className="max-w-[18rem] px-3 py-2" dir="auto">
                        {preview(r.question, 110)}
                      </td>
                      <td className="px-3 py-2">
                        {r.turn ? <HandledBadge value={r.turn.handledBy} /> : '-'}
                        {r.turn?.classifierRateLimited && (
                          <div className="mt-1">
                            <Badge variant="warning" intensity="tinted" size="sm">
                              Classifier budget spent
                            </Badge>
                          </div>
                        )}
                      </td>
                      <td className="px-3 py-2">
                        <OutcomeBadge value={r.outcome} />
                      </td>
                      <td className="px-3 py-2 tabular-nums">
                        {r.turn ? `${r.turn.latencyMs.toLocaleString()} ms` : '-'}
                      </td>
                      <td className="max-w-[26rem] px-3 py-2 text-admin-fg-default" dir="auto">
                        {r.turn ? preview(r.turn.answerText || r.turn.errorMessage || '', 160) : r.note ?? ''}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            {selected && (
              <div className="space-y-3">
                <div className="space-y-1">
                  <h4 className="text-sm font-semibold text-admin-fg-strong">
                    {selected.intentId} · {selected.wording}
                  </h4>
                  <p className="text-xs text-admin-fg-muted">
                    Expected: {selected.expectedBehaviour}
                    {selected.expectedResourceId ? ` (resource ${selected.expectedResourceId})` : ''}
                  </p>
                  {selected.note && <p className="text-xs text-admin-fg-muted">{selected.note}</p>}
                </div>
                {selected.setupTurn && <TurnDetail title="Setup turn" turn={selected.setupTurn} />}
                {selected.turn && <TurnDetail title="Question under test" turn={selected.turn} />}
              </div>
            )}
          </CardContent>
        </Card>
      )}
    </div>
  );
}
