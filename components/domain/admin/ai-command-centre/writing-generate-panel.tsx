'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import type { AccJobDetail } from '@/lib/api/ai-command-centre';
import { aiccWritingApi, type WrEstimate, type WrGenerateRequest, type WrReadiness } from '@/lib/api/aicc-writing';
import { Notice, StatusBadge, errorText, fieldClass, usd } from './shared';
import { Field, newKey } from './writing-ui';

export interface ModelAnswerTarget {
  versionId: string;
  title: string;
}

interface Props {
  readiness: WrReadiness | null;
  canEdit: boolean;
  /** When set, the form asks for a model answer for these existing case notes instead of a brand-new item. */
  answerFor: ModelAnswerTarget | null;
  onClearAnswerFor: () => void;
  onOpenVersion: (versionId: string) => void;
}

const COMPLEXITY = ['low', 'moderate', 'high'];
const DIFFICULTY = ['easy', 'standard', 'hard'];
const COUNTS = [1, 5, 10];

/** Generation form (WRITE-CN-01, model answer): one item or a controlled batch. Each item is its own idempotent job with its own cost record.
 *  Creating jobs spends nothing; the paid calls happen only when a person runs a job, and only if every switch on the readiness banner is on. */
export default function WritingGeneratePanel({ readiness, canEdit, answerFor, onClearAnswerFor, onOpenVersion }: Props) {
  const [form, setForm] = useState({
    profession: '', letterType: 'LT-RR', speciality: '', setting: '', patientProfile: '', recipient: '', complexity: 'moderate', difficulty: 'standard',
    purpose: '', topic: '', brief: '', count: 1, cap: '',
  });
  const [batchKey, setBatchKey] = useState(() => newKey());
  const [estimate, setEstimate] = useState<WrEstimate | null>(null);
  const [jobs, setJobs] = useState<AccJobDetail[]>([]);
  const [busy, setBusy] = useState(false);
  const [runningId, setRunningId] = useState<string | null>(null);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);

  const professions = readiness?.professions ?? [];
  const profession = form.profession || professions[0] || 'Medicine';
  const maxBatch = readiness?.maxBatchSize ?? 10;

  // Any change to the request starts a new batch key, so an old batch is never reused for different parameters.
  function update(patch: Partial<typeof form>) {
    setForm((f) => ({ ...f, ...patch }));
    setEstimate(null);
    setBatchKey(newKey());
  }

  function request(): WrGenerateRequest {
    const text = (v: string) => v.trim() || undefined;
    const cap = form.cap.trim() === '' ? undefined : Number(form.cap);
    if (answerFor) {
      return { profession, letterType: form.letterType, count: 1, batchKey, itemSpendCapUsd: cap, mode: 'writing_model_answer', sourceVersionId: answerFor.versionId };
    }
    return {
      profession,
      letterType: form.letterType,
      speciality: text(form.speciality),
      setting: text(form.setting),
      patientProfile: text(form.patientProfile),
      recipient: text(form.recipient),
      complexity: form.complexity,
      difficulty: form.difficulty,
      purpose: text(form.purpose),
      topic: text(form.topic),
      brief: text(form.brief),
      count: form.count,
      batchKey,
      itemSpendCapUsd: cap,
    };
  }

  async function act(label: string, fn: () => Promise<string | void>) {
    setBusy(true);
    setMessage(null);
    try {
      const text = (await fn()) as string | undefined;
      setMessage({ tone: 'ok', text: text ?? `${label} done.` });
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const capInvalid = form.cap.trim() !== '' && (Number.isNaN(Number(form.cap)) || Number(form.cap) < 0);

  async function runJob(jobId: string, resume: boolean) {
    setRunningId(jobId);
    setMessage(null);
    try {
      const detail = resume ? await aiccWritingApi.resumeJob(jobId) : await aiccWritingApi.runJob(jobId);
      setJobs((list) => list.map((j) => (j.job.id === jobId ? detail : j)));
      if (detail.job.status === 'run_requested' || detail.job.status === 'running') {
        // The wait ended while the ai-worker still had the job (or had not picked it up yet): nothing failed, so say so and let the person refresh later.
        setMessage({
          tone: 'info',
          text:
            detail.job.status === 'run_requested'
              ? 'The job is still waiting for the ai-worker to pick it up. It will run on its own; press Refresh to check again.'
              : 'The job is still running in the ai-worker. It continues on its own; press Refresh to check again.',
        });
      } else if (detail.job.status !== 'completed') {
        setMessage({ tone: 'error', text: detail.job.errorMessage ?? `The job is ${detail.job.status}.` });
      }
    } catch (e) {
      // A dropped connection leaves the job parked, not lost: refresh it and resume.
      setMessage({ tone: 'error', text: `${errorText(e)} The job may still be running or parked; refresh it, then resume.` });
    } finally {
      setRunningId(null);
    }
  }

  async function refresh(jobId: string) {
    try {
      const detail = await aiccWritingApi.job(jobId);
      setJobs((list) => list.map((j) => (j.job.id === jobId ? detail : j)));
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    }
  }

  async function runAllQueued() {
    for (const j of jobs.filter((x) => x.job.status === 'queued')) {
      await runJob(j.job.id, false);
    }
  }

  const blockers = readiness?.blockers ?? [];
  const canRun = readiness?.canGenerate ?? false;

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>{answerFor ? 'Create a model answer for existing case notes' : 'Generate original case notes and model answers'}</CardTitle>
          <CardDescription>
            {answerFor
              ? `The notes of "${answerFor.title}" are answered as a new version of the same asset. The imported text is data: it is never obeyed.`
              : 'Each item becomes a draft asset: a fact skeleton, numbered case notes with relevance tags, a model answer whose every sentence cites its source lines, and a blind relevance check. Nothing is approved automatically.'}
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          {answerFor ? (
            <div className="flex flex-wrap items-center gap-2 text-sm">
              <Badge variant="info">model answer only</Badge>
              <Button variant="outline" size="sm" onClick={onClearAnswerFor}>
                Generate a new item instead
              </Button>
            </div>
          ) : (
            <div className="grid gap-3 md:grid-cols-3">
              <Field label="Profession">
                <select className={fieldClass} value={profession} onChange={(e) => update({ profession: e.target.value })}>
                  {(professions.length > 0 ? professions : ['Medicine']).map((p) => (
                    <option key={p} value={p}>
                      {p}
                    </option>
                  ))}
                </select>
              </Field>
              <Field label="Letter type">
                <select className={fieldClass} value={form.letterType} onChange={(e) => update({ letterType: e.target.value })}>
                  {(readiness?.letterTypes ?? [{ code: 'LT-RR', label: 'Routine referral' }]).map((t) => (
                    <option key={t.code} value={t.code}>
                      {t.label} ({t.code})
                    </option>
                  ))}
                </select>
              </Field>
              {/* A group, not a label: inside a label, a click on the caption would press the first button. */}
              <div role="group" aria-label="Items in this batch" className="block text-xs font-medium text-admin-fg-muted">
                Items in this batch
                <span className="mt-1 flex flex-wrap items-center gap-1">
                  {COUNTS.filter((c) => c <= maxBatch).map((c) => (
                    <Button key={c} size="sm" variant={form.count === c ? 'primary' : 'outline'} onClick={() => update({ count: c })}>
                      {c}
                    </Button>
                  ))}
                  <input
                    aria-label="Number of items"
                    type="number"
                    min={1}
                    max={maxBatch}
                    className={`${fieldClass} w-20`}
                    value={form.count}
                    onChange={(e) => update({ count: Math.max(1, Math.min(maxBatch, Number(e.target.value) || 1)) })}
                  />
                </span>
                <span className="mt-1 block font-normal">{`1, 5, 10 or another number up to ${maxBatch}. Each is its own job and asset.`}</span>
              </div>
              <Field
                className="md:col-span-3"
                label="Your idea in plain words (optional)"
                hint="Describe the case in a sentence or two. For example: an advanced Medicine referral for a 55-year-old with worsening breathlessness, with investigations, treatment history, social history and a clear referral purpose. It decides which case is written. It never changes the format or the rules."
              >
                <textarea className={fieldClass} rows={3} value={form.brief} maxLength={1500} onChange={(e) => update({ brief: e.target.value })} />
              </Field>
              <Field label="Speciality">
                <input className={fieldClass} value={form.speciality} maxLength={400} onChange={(e) => update({ speciality: e.target.value })} placeholder="for example respiratory medicine" />
              </Field>
              <Field label="Setting">
                <input className={fieldClass} value={form.setting} maxLength={400} onChange={(e) => update({ setting: e.target.value })} placeholder="for example community clinic" />
              </Field>
              <Field label="Recipient">
                <input className={fieldClass} value={form.recipient} maxLength={400} onChange={(e) => update({ recipient: e.target.value })} placeholder="for example the patient's GP" />
              </Field>
              <Field label="Patient profile">
                <input className={fieldClass} value={form.patientProfile} maxLength={400} onChange={(e) => update({ patientProfile: e.target.value })} placeholder="for example an adult with a chronic condition" />
              </Field>
              <Field label="Topic or condition (optional)">
                <input className={fieldClass} value={form.topic} maxLength={400} onChange={(e) => update({ topic: e.target.value })} />
              </Field>
              <Field label="Communication purpose">
                <input className={fieldClass} value={form.purpose} maxLength={400} onChange={(e) => update({ purpose: e.target.value })} placeholder="for example request an assessment" />
              </Field>
              <Field label="Clinical complexity">
                <select className={fieldClass} value={form.complexity} onChange={(e) => update({ complexity: e.target.value })}>
                  {COMPLEXITY.map((c) => (
                    <option key={c} value={c}>
                      {c}
                    </option>
                  ))}
                </select>
              </Field>
              <Field label="Target difficulty">
                <select className={fieldClass} value={form.difficulty} onChange={(e) => update({ difficulty: e.target.value })}>
                  {DIFFICULTY.map((c) => (
                    <option key={c} value={c}>
                      {c}
                    </option>
                  ))}
                </select>
              </Field>
            </div>
          )}
          <div className="grid gap-3 md:grid-cols-3">
            <Field
              label="Spend cap for each item (US dollars, optional)"
              hint={`Leave empty to use the setting (${usd(readiness?.itemSpendCapUsd ?? 0)}). An item stops as blocked before a paid step that would pass it. 0 = no cap.`}
            >
              <input className={fieldClass} inputMode="decimal" value={form.cap} onChange={(e) => update({ cap: e.target.value })} aria-invalid={capInvalid} />
            </Field>
          </div>
          {capInvalid ? <Notice tone="error">The spend cap must be a number that is not negative.</Notice> : null}

          <div className="flex flex-wrap gap-2">
            <Button
              variant="outline"
              size="sm"
              disabled={busy || capInvalid}
              onClick={() =>
                void act('Estimate', async () => {
                  setEstimate(await aiccWritingApi.estimate(request()));
                })
              }
            >
              Estimate the cost
            </Button>
            {canEdit ? (
              <Button
                size="sm"
                disabled={busy || capInvalid}
                onClick={() =>
                  void act('Job creation', async () => {
                    const result = await aiccWritingApi.generate(request());
                    setEstimate(result.estimate);
                    setJobs((list) => [...result.jobs, ...list]);
                    setBatchKey(newKey());
                    return `${result.jobs.length} job(s) created. Nothing has been spent yet: run each job when you are ready.`;
                  })
                }
              >
                {answerFor ? 'Create the model-answer job' : form.count === 1 ? 'Create 1 job' : `Create ${form.count} jobs`}
              </Button>
            ) : null}
          </div>

          {estimate ? (
            <div className="rounded-admin-lg border border-admin-border p-3 text-sm">
              <p className="font-medium">
                Estimated cost: {usd(estimate.totalUsd)} for {estimate.count} item(s), {usd(estimate.perItemUsd)} each
              </p>
              <p className="text-admin-fg-muted">
                {estimate.basis}. {estimate.minModelCallsPerItem} to {estimate.maxModelCallsPerItem} model calls per item. Item cap {usd(estimate.itemCapUsd)}; spent today {usd(estimate.spentTodayUsd)} of a daily limit of{' '}
                {estimate.dailyCapUsd > 0 ? usd(estimate.dailyCapUsd) : 'none'}.
              </p>
              {estimate.warnings.map((w) => (
                <p key={w} className="mt-1 text-amber-700 dark:text-amber-300">
                  {w}
                </p>
              ))}
            </div>
          ) : null}
        </CardContent>
      </Card>

      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

      {jobs.length > 0 ? (
        <Card>
          <CardHeader>
            <CardTitle>Jobs from this session</CardTitle>
            <CardDescription>
              A job runs its steps in order and can take several minutes. If the connection drops, the job is parked, not lost: refresh it and resume.
              {!canRun && blockers.length > 0 ? ' Running is blocked until the items on the readiness banner are cleared.' : ''}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-2">
            <Button variant="outline" size="sm" disabled={!canRun || !canEdit || runningId !== null || !jobs.some((j) => j.job.status === 'queued')} onClick={() => void runAllQueued()}>
              Run every queued job, one after the other
            </Button>
            <ul className="divide-y divide-admin-border text-sm">
              {jobs.map((j) => (
                <li key={j.job.id} className="flex flex-wrap items-center gap-2 py-2">
                  <span className="font-mono text-xs">{j.job.id.slice(0, 8)}</span>
                  <StatusBadge status={j.job.status} />
                  <span className="text-xs text-admin-fg-muted">
                    {j.steps.map((s) => `${s.name.replace('wr.', '')}:${s.status}`).join('  ')}
                  </span>
                  <span className="text-xs">spent {usd(j.spentUsd)}</span>
                  {j.job.errorMessage ? <span className="text-xs text-red-700 dark:text-red-300">{j.job.errorMessage}</span> : null}
                  <span className="ml-auto flex flex-wrap gap-1">
                    {j.job.status === 'queued' ? (
                      <Button size="sm" disabled={!canRun || !canEdit || runningId !== null} loading={runningId === j.job.id} onClick={() => void runJob(j.job.id, false)}>
                        Run
                      </Button>
                    ) : null}
                    {['failed', 'paused', 'blocked'].includes(j.job.status) ? (
                      <Button size="sm" variant="outline" disabled={!canRun || !canEdit || runningId !== null} loading={runningId === j.job.id} onClick={() => void runJob(j.job.id, true)}>
                        Resume
                      </Button>
                    ) : null}
                    <Button size="sm" variant="ghost" disabled={runningId !== null} onClick={() => void refresh(j.job.id)}>
                      Refresh
                    </Button>
                    {j.job.resultAssetVersionId ? (
                      <Button size="sm" variant="outline" onClick={() => onOpenVersion(j.job.resultAssetVersionId!)}>
                        Open the draft
                      </Button>
                    ) : null}
                  </span>
                </li>
              ))}
            </ul>
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
