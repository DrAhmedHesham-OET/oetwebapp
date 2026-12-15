'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { Loader2, Play } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  fetchOpenCodeLiveCheck,
  startOpenCodeLiveCheck,
  type OpenCodeCheckRun,
  type OpenCodeModelResult,
} from '@/lib/ai-assistant/opencode-api';

const POLL_MS = 4000;

const STATUS: Record<string, { label: string; variant: 'success' | 'warning' | 'danger' | 'info' }> = {
  ok: { label: 'Offered', variant: 'success' },
  partial: { label: 'Answers, not through Sami', variant: 'warning' },
  other_protocol: { label: 'Other protocol', variant: 'info' },
  failed: { label: 'Failed', variant: 'danger' },
};

function yesNo(ok: boolean): string {
  return ok ? 'Yes' : 'No';
}

/** 0 means "not recorded" (a result rebuilt from saved rows), never a measured time. */
function ms(value: number): string | null {
  return value > 0 ? `${value.toLocaleString()} ms` : null;
}

function tools(r: OpenCodeModelResult): string {
  if (!r.chatOk) return 'Not checked';
  if (r.toolCalled) return 'Called';
  return r.toolsAccepted ? 'Accepted' : 'No';
}

/**
 * Admin > Sami Model and Provider > "OpenCode Go live check".
 *
 * Discovers every model the stored OpenCode Go key can see, then for each one measures, against the
 * live gateway: whether chat-completions answers (and otherwise which protocol the model is on), which
 * reasoning-effort values it ACCEPTS with the reasoning tokens each produced, streaming, tool
 * acceptance, image input, and one real turn through the Sami gateway. The picker then offers exactly
 * the models that worked, with exactly the efforts that were accepted.
 *
 * On-demand product evidence: it runs only when this button is pressed, never on a schedule and never
 * in CI. Free models are included on the owner's decision (they may train on submitted data).
 */
export function OpenCodeLiveCheck({ onFinished }: { onFinished?: () => void }) {
  const [run, setRun] = useState<OpenCodeCheckRun | null>(null);
  const [starting, setStarting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const alive = useRef(true);
  const finishedRun = useRef<string | null>(null);

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
      if (timer.current) clearTimeout(timer.current);
    };
  }, []);

  const poll = useCallback(async () => {
    try {
      const latest = await fetchOpenCodeLiveCheck();
      if (!alive.current) return;
      setRun(latest);
      if (latest?.status === 'running') {
        timer.current = setTimeout(() => void poll(), POLL_MS);
      } else if (latest && finishedRun.current !== latest.id) {
        finishedRun.current = latest.id;
        onFinished?.();
      }
    } catch {
      if (alive.current) setError('Could not read the live check status.');
    }
  }, [onFinished]);

  useEffect(() => {
    void poll();
  }, [poll]);

  const start = async (models?: string[]) => {
    setStarting(true);
    setError(null);
    try {
      const started = await startOpenCodeLiveCheck(models);
      if (!alive.current) return;
      setRun(started);
      if (timer.current) clearTimeout(timer.current);
      timer.current = setTimeout(() => void poll(), POLL_MS);
    } catch {
      if (alive.current) setError('Could not start the live check.');
    } finally {
      if (alive.current) setStarting(false);
    }
  };

  const running = run?.status === 'running';
  const rows = run?.results ?? [];

  return (
    <Card>
      <CardHeader>
        <CardTitle>OpenCode Go live check</CardTitle>
        <CardDescription>
          Tests every model on your OpenCode Go key against the live gateway: whether it answers, which reasoning
          efforts it accepts, streaming, tools, images, and one real Sami turn. The model picker then offers exactly
          what worked. A full run makes a few hundred tiny requests and takes several minutes. The one-model
          button tests a single model on its own and leaves every other result as it is.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 p-4">
        <div className="flex flex-wrap items-center gap-3">
          <Button variant="primary" size="sm" onClick={() => void start()} disabled={starting || running}>
            {running || starting ? <Loader2 className="h-4 w-4 animate-spin" /> : <Play className="h-4 w-4" />}
            {running ? 'Running…' : 'Run live check'}
          </Button>
          <Button
            variant="secondary"
            size="sm"
            onClick={() => void start(['muse-spark-1.3'])}
            disabled={starting || running}
          >
            Check Muse Spark 1.3 only
          </Button>
          <Button
            variant="secondary"
            size="sm"
            onClick={() => void start(['muse-spark-1.3-contributor'])}
            disabled={starting || running}
          >
            Check Muse Spark 1.3 Contributor only
          </Button>
          {run && (
            <span className="text-xs text-admin-fg-muted">
              {running
                ? `${run.done} of ${run.total || '?'} models checked`
                : run.status === 'completed'
                  ? `Finished: ${rows.filter((r) => r.status === 'ok').length} of ${rows.length} models offered`
                  : `Stopped: ${run.error ?? 'unknown reason'}`}
              {run.source ? ` (model list: ${run.source})` : ''}
            </span>
          )}
          {error && <span className="text-xs text-danger-strong">{error}</span>}
        </div>
        <p className="text-xs text-admin-fg-muted">
          The Standard Muse Spark 1.3 is not on this key&apos;s Go listing; the Contributor tier
          (muse-spark-1.3-contributor) may train on submitted data and is capped at xhigh reasoning effort.
        </p>

        {rows.length > 0 && (
          <div className="overflow-x-auto rounded-admin border border-admin-border">
            <table className="w-full min-w-[960px] text-left text-xs">
              <thead className="bg-admin-bg-subtle text-admin-fg-muted">
                <tr>
                  <th className="px-3 py-2 font-medium">Model</th>
                  <th className="px-3 py-2 font-medium">Result</th>
                  <th className="px-3 py-2 font-medium">Protocol</th>
                  <th className="px-3 py-2 font-medium">Chat</th>
                  <th className="px-3 py-2 font-medium">Stream</th>
                  <th className="px-3 py-2 font-medium">Tools</th>
                  <th className="px-3 py-2 font-medium">Image</th>
                  <th className="px-3 py-2 font-medium">Reasoning efforts accepted (tokens)</th>
                  <th className="px-3 py-2 font-medium">Through Sami</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => {
                  const badge = STATUS[r.status] ?? STATUS.failed;
                  const accepted = r.efforts.filter((e) => e.accepted);
                  return (
                    <tr key={r.model} className="border-t border-admin-border align-top">
                      <td className="px-3 py-2">
                        <div className="font-medium text-admin-fg-strong">{r.label}</div>
                        <div className="text-3xs text-admin-fg-muted">
                          {r.model}
                          {r.free ? ' · free (may train on data)' : ''}
                        </div>
                      </td>
                      <td className="px-3 py-2">
                        <Badge variant={badge.variant} intensity="tinted" size="sm">{badge.label}</Badge>
                        {r.note && <div className="mt-1 max-w-[16rem] text-3xs text-admin-fg-muted">{r.note}</div>}
                      </td>
                      <td className="px-3 py-2">{r.protocol}</td>
                      <td className="px-3 py-2">{r.chatOk ? (ms(r.chatLatencyMs) ?? 'Yes') : 'No'}</td>
                      <td className="px-3 py-2">{r.chatOk ? yesNo(r.streamingOk) : 'Not checked'}</td>
                      <td className="px-3 py-2">{tools(r)}</td>
                      <td className="px-3 py-2">{r.chatOk ? yesNo(r.visionOk) : 'Not checked'}</td>
                      <td className="px-3 py-2">
                        {!r.chatOk
                          ? 'Not checked'
                          : accepted.length === 0
                            ? 'None accepted'
                            : accepted
                                .map((e) => `${e.effort}${e.reasoningTokens != null ? ` (${e.reasoningTokens})` : e.completionTokens != null ? ` (${e.completionTokens})` : ''}`)
                                .join(' · ')}
                      </td>
                      <td className="px-3 py-2">
                        {r.chatOk
                          ? r.endToEndOk
                            ? ['Yes', ms(r.endToEndLatencyMs)].filter(Boolean).join(' · ')
                            : `No${r.endToEndError ? `: ${r.endToEndError}` : ''}`
                          : 'Not checked'}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </CardContent>
    </Card>
  );
}
