'use client';

import { useEffect, useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccJobDetail } from '@/lib/api/ai-command-centre';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit, usd } from './shared';

/** Resumable jobs pinned to the exact bundle they started with: steps, attempts, errors and recorded spend (ARCH-03, AT-G7, AT-X7). */
export default function JobsPanel() {
  const canEdit = useCanEdit();
  const [status, setStatus] = useState('');
  const list = useAccData(() => aiCommandCentreApi.jobs({ status: status || undefined, take: 100 }), status);
  const agents = useAccData(() => aiCommandCentreApi.agents());
  const [jobId, setJobId] = useState<string | null>(null);
  const detail = useAccData<AccJobDetail | null>(() => (jobId ? aiCommandCentreApi.job(jobId) : Promise.resolve(null)), jobId ?? 'none');
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [form, setForm] = useState({ agentId: '', kind: 'self_test', steps: 'noop', spendCapUsd: '' });

  // A requested job runs in the ai-worker (model calls take minutes): refresh while one is waiting for it or running.
  const inFlight = (s?: string) => s === 'run_requested' || s === 'running';
  const watching = inFlight(detail.data?.job.status) || (list.data?.items ?? []).some((j) => inFlight(j.status));
  const reloadList = list.reload;
  const reloadDetail = detail.reload;
  useEffect(() => {
    if (!watching) return;
    const t = setInterval(() => {
      reloadList();
      reloadDetail();
    }, 5000);
    return () => clearInterval(t);
  }, [watching, reloadList, reloadDetail]);

  async function act(label: string, fn: () => Promise<unknown>) {
    setBusy(true);
    setMessage(null);
    try {
      await fn();
      setMessage({ tone: 'ok', text: label === 'Run' || label === 'Resume' ? `${label} requested. The ai-worker runs it; this page refreshes by itself.` : `${label} done.` });
      list.reload();
      detail.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const activeAgents = (agents.data?.items ?? []).filter((a) => a.activation === 'active');

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Jobs</CardTitle>
          <CardDescription>
            A failed job resumes from the failed step; steps that already succeeded are never repeated, so no duplicate asset or ledger entry is created.
            A job stops as blocked when its recorded cost reaches its spend cap.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <select aria-label="Status" className={`${fieldClass} w-auto`} value={status} onChange={(e) => setStatus(e.target.value)}>
            <option value="">All statuses</option>
            {['queued', 'run_requested', 'running', 'paused', 'completed', 'failed', 'cancelled', 'blocked'].map((s) => (
              <option key={s} value={s}>
                {s}
              </option>
            ))}
          </select>
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Kind</th>
                  <th className={thClass}>Agent</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass}>Created</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(list.data?.items ?? []).map((j) => (
                  <tr key={j.id}>
                    <td className={tdClass}>{j.kind}</td>
                    <td className={tdClass}>{j.agentId}</td>
                    <td className={tdClass}>
                      <StatusBadge status={j.status} />
                    </td>
                    <td className={tdClass}>{formatTime(j.createdAt)}</td>
                    <td className={tdClass}>
                      <Button variant="outline" size="sm" onClick={() => { setJobId(j.id); setMessage(null); }}>
                        Open
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!list.loading && (list.data?.items.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No jobs.</p> : null}
          </div>
        </CardContent>
      </Card>

      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}

      {detail.data && detail.data.job.id === jobId ? (
        <Card>
          <CardHeader>
            <CardTitle>
              {detail.data.job.kind} <StatusBadge status={detail.data.job.status} />
            </CardTitle>
            <CardDescription>
              Bundle {detail.data.job.bundleId.slice(0, 8)} / spent {usd(detail.data.spentUsd)}
              {detail.data.job.spendCapUsd > 0 ? ` of a ${usd(detail.data.job.spendCapUsd)} cap` : ' (no cap)'}
              {detail.data.job.errorMessage ? ` / ${detail.data.job.errorMessage}` : ''}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3 text-sm">
            <ol className="space-y-1">
              {detail.data.steps.map((s) => (
                <li key={s.id} className="flex flex-wrap items-center gap-2">
                  <span className="w-6 text-admin-fg-muted">{s.ordinal}.</span>
                  <span className="font-medium text-admin-fg-default">{s.name}</span>
                  <StatusBadge status={s.status} />
                  <span className="text-xs text-admin-fg-muted">
                    attempt {s.attemptCount} of {s.maxAttempts}
                    {s.errorMessage ? ` - ${s.errorMessage}` : ''}
                  </span>
                </li>
              ))}
            </ol>
            {canEdit ? (
              <div className="flex flex-wrap gap-2">
                <Button size="sm" disabled={busy || detail.data.job.status !== 'queued'} onClick={() => void act('Run', () => aiCommandCentreApi.requestJobRun(detail.data!.job.id))}>
                  Run
                </Button>
                <Button
                  variant="outline"
                  size="sm"
                  disabled={busy || !['failed', 'paused', 'blocked'].includes(detail.data.job.status)}
                  onClick={() => void act('Resume', () => aiCommandCentreApi.requestJobResume(detail.data!.job.id))}
                >
                  Resume from failed step
                </Button>
                <Button
                  variant="destructive"
                  size="sm"
                  disabled={busy || ['completed', 'cancelled'].includes(detail.data.job.status)}
                  onClick={() => void act('Cancel', () => aiCommandCentreApi.cancelJob(detail.data!.job.id))}
                >
                  Cancel
                </Button>
              </div>
            ) : null}
          </CardContent>
        </Card>
      ) : null}

      {canEdit ? (
        <Card>
          <CardHeader>
            <CardTitle>New job</CardTitle>
            <CardDescription>
              Only an ACTIVE agent can run jobs, and the job pins that agent&apos;s staging bundle (or its draft bundle when nothing is staged). The built-in step
              &quot;noop&quot; does nothing and lets you prove the wiring without any provider call. A step with no registered handler fails honestly.
            </CardDescription>
          </CardHeader>
          <CardContent className="grid gap-3 md:grid-cols-2">
            <label className="text-xs font-medium text-admin-fg-muted">
              Agent
              <select className={`${fieldClass} mt-1`} value={form.agentId} onChange={(e) => setForm((f) => ({ ...f, agentId: e.target.value }))}>
                <option value="">Choose an active agent</option>
                {activeAgents.map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.displayName}
                  </option>
                ))}
              </select>
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Kind
              <input className={`${fieldClass} mt-1`} value={form.kind} onChange={(e) => setForm((f) => ({ ...f, kind: e.target.value }))} maxLength={48} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Steps (comma separated, in order)
              <input className={`${fieldClass} mt-1`} value={form.steps} onChange={(e) => setForm((f) => ({ ...f, steps: e.target.value }))} />
            </label>
            <label className="text-xs font-medium text-admin-fg-muted">
              Spend cap in USD (blank = the default cap on the tunables page; 0 = none)
              <input className={`${fieldClass} mt-1`} inputMode="decimal" value={form.spendCapUsd} onChange={(e) => setForm((f) => ({ ...f, spendCapUsd: e.target.value }))} />
            </label>
            <div className="md:col-span-2">
              <Button
                size="sm"
                disabled={busy || !form.agentId || !form.kind.trim()}
                onClick={() =>
                  void act('Job creation', async () => {
                    const raw = form.spendCapUsd.trim();
                    const cap = raw === '' ? undefined : Number(raw);
                    if (cap !== undefined && (!Number.isFinite(cap) || cap < 0)) throw new Error('The spend cap must be a number, 0 or more.');
                    const created = await aiCommandCentreApi.createJob({
                      agentId: form.agentId,
                      kind: form.kind.trim(),
                      idempotencyKey: `${form.kind.trim()}:${globalThis.crypto?.randomUUID?.() ?? `${Date.now()}-${Math.random().toString(36).slice(2)}`}`,
                      steps: form.steps.split(',').map((s) => s.trim()).filter(Boolean),
                      spendCapUsd: cap,
                    });
                    setJobId(created.job.id);
                  })
                }
              >
                Create job
              </Button>
            </div>
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
