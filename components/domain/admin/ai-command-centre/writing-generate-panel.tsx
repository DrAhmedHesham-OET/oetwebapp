'use client';

import { useEffect, useRef, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, withSpendConfirmation } from '@/lib/api/ai-command-centre';
import { aiccWritingApi, type WrEstimate, type WrGenerateNowResult, type WrGenerateRequest, type WrReadiness, type WrResolvedRequest } from '@/lib/api/aicc-writing';
import GenerationProgress from './generation-progress';
import { Notice, errorText, fieldClass, useAccData, usd } from './shared';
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
  /** Called when a generation was refused (nothing was created), so the studio can refresh the readiness checklist it shows at the top. */
  onRefused?: () => void;
  /** Opens the Import case notes section (the third generation mode). */
  onImport?: () => void;
}

/** W-01 (owner brief 5 Dec 2026): what one click produces. Case notes only never makes the paid model-answer call; a model answer can be added later
 *  from the saved case (Library and analysis > Create a model answer), which never regenerates the notes. */
type GenerationKind = 'writing_case_notes' | 'writing_task';

const KINDS: Array<{ id: GenerationKind | 'import'; label: string; hint: string }> = [
  { id: 'writing_case_notes', label: 'Case notes only', hint: 'Case notes, writing task and recipient. No model answer is written, so it costs less.' },
  { id: 'writing_task', label: 'Case notes + model answer', hint: 'Everything above plus a model answer, in one run.' },
  { id: 'import', label: 'Import existing case notes', hint: 'Upload or paste notes you already have; nothing is generated.' },
];

const COMPLEXITY = ['low', 'moderate', 'high'];
const DIFFICULTY = ['easy', 'standard', 'hard'];
const COUNTS = [1, 5, 10];
const SAMPLE_IDEA = 'As a GP, refer a patient with poorly controlled eczema to a dermatologist. Make it realistic and moderately challenging.';
const MIN_IDEA_CHARS = 10;

const STAGES: Record<string, string> = {
  'wr.skeleton': 'Planning the case',
  'wr.case_notes': 'Writing the case notes, task and recipient',
  'wr.model_answer': 'Writing the model answer',
  'wr.relevance': 'Independent relevance check',
  'wr.validate': 'Checking and saving the draft',
};

/** What the platform chose for the fields left on Auto, and why. A weak guess is said out loud. Before a run it is a suggestion the person can accept
 *  into the form (onUse) and then change. */
function ResolvedNote({ resolved, onUse }: { resolved: WrResolvedRequest; onUse?: () => void }) {
  const pct = Math.round(resolved.letterTypeConfidence * 100);
  return (
    <div className="space-y-1 rounded-admin-lg border border-admin-border p-3 text-sm">
      {onUse && (resolved.letterTypeAuto || resolved.professionAuto) ? <p className="font-medium">Suggested from your description (nothing has run yet):</p> : null}
      {resolved.letterTypeAuto ? (
        <p>
          Letter type chosen automatically: <strong>{resolved.letterTypeLabel}</strong> (confidence {pct}%).
        </p>
      ) : (
        <p>
          Letter type: <strong>{resolved.letterTypeLabel}</strong>.
        </p>
      )}
      {resolved.professionAuto ? (
        <p>
          Profession chosen automatically: <strong>{resolved.profession}</strong>.
        </p>
      ) : null}
      {resolved.reasons.length > 0 ? <p className="text-xs text-admin-fg-muted">Because: {resolved.reasons.join('; ')}.</p> : null}
      {resolved.letterTypeAuto && resolved.letterTypeConfidence < 0.5 ? (
        <Notice tone="info">Low confidence: your description gave no clear signal for the letter type. Open More options and choose the type yourself if this is not the one you wanted.</Notice>
      ) : null}
      {onUse && (resolved.letterTypeAuto || resolved.professionAuto) ? (
        <Button type="button" size="sm" variant="outline" className="min-h-11" onClick={onUse}>
          Put these in the form so I can change them
        </Button>
      ) : null}
    </div>
  );
}

/** One idea in, full task out (owner brief 17 Nov 2026, section 02). The owner describes the case in a sentence and presses ONE button: the platform creates the
 *  job, runs it, retries behind the scenes and follows it to a draft with case notes, writing task, recipient block and model answer. Nothing here shows a job or
 *  a bundle. Paid calls still need every switch on the readiness checklist; when one is missing the exact reason is shown with the Fix setup button. */
export default function WritingGeneratePanel({ readiness, canEdit, answerFor, onClearAnswerFor, onOpenVersion, onRefused, onImport }: Props) {
  const [kind, setKind] = useState<GenerationKind>('writing_task');
  const [form, setForm] = useState({
    brief: '', profession: '', letterType: 'auto', speciality: '', setting: '', patientProfile: '', recipient: '', complexity: 'moderate', difficulty: 'standard',
    purpose: '', topic: '', count: 1, cap: '', batch: false,
  });
  // The batch option is offered only while batching is switched on (Admin > Settings: the Command Centre batch switch).
  const batchStatus = useAccData(() => aiCommandCentreApi.batchStatus());
  const batchOn = batchStatus.data?.enabled === true;
  const [showMore, setShowMore] = useState(false);
  const [batchKey, setBatchKey] = useState(() => newKey());
  const [estimate, setEstimate] = useState<WrEstimate | null>(null);
  const [result, setResult] = useState<WrGenerateNowResult | null>(null);
  const [busy, setBusy] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);

  const professions = readiness?.professions ?? [];
  const maxBatch = readiness?.maxBatchSize ?? 10;

  // A job is named wr:{batchKey}:{index}, so a key from an earlier request would return the old job whatever this request says. Switching between a new item
  // and a model answer for existing notes (or to other notes) is a different request: rotate the key and drop the old estimate. Not on the first mount.
  const answerForId = answerFor?.versionId ?? null;
  const lastAnswerForId = useRef(answerForId);
  useEffect(() => {
    if (lastAnswerForId.current === answerForId) return;
    lastAnswerForId.current = answerForId;
    setBatchKey(newKey());
    setEstimate(null);
  }, [answerForId]);

  // Any change to the request starts a new batch key, so an old batch is never reused for different parameters.
  function update(patch: Partial<typeof form>) {
    setForm((f) => ({ ...f, ...patch }));
    setEstimate(null);
    setBatchKey(newKey());
  }

  function chooseKind(next: GenerationKind) {
    if (next === kind) return;
    setKind(next);
    setEstimate(null);
    setBatchKey(newKey());
  }

  const cap = form.cap.trim() === '' ? undefined : Number(form.cap);
  const capInvalid = cap !== undefined && (Number.isNaN(cap) || cap < 0);
  const ideaOk = form.brief.trim().length >= MIN_IDEA_CHARS;

  function request(): WrGenerateRequest {
    const text = (v: string) => v.trim() || undefined;
    const batch = batchOn && form.batch ? true : undefined;
    if (answerFor) {
      return { count: 1, batchKey, itemSpendCapUsd: cap, mode: 'writing_model_answer', sourceVersionId: answerFor.versionId, batch };
    }
    return {
      mode: kind,
      profession: text(form.profession),
      letterType: form.letterType || 'auto',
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
      batch,
    };
  }

  async function estimateCost() {
    setBusy(true);
    setMessage(null);
    try {
      setEstimate(await aiccWritingApi.estimate(request()));
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  async function generate() {
    setBusy(true);
    setMessage(null);
    setRefusal(null);
    setResult(null);
    try {
      // Above the confirmation limit the server creates nothing and asks first ("This will cost about $X. Continue?"); a yes sends the same request again
      // with the answer. The request type lives in a file this screen does not own, so the answer is added to a copy.
      const asked = request();
      const started = await withSpendConfirmation((confirmSpend) => {
        const body = { ...asked, confirmSpend };
        return aiccWritingApi.generateNow(body);
      });
      if (!started) {
        setMessage({ tone: 'info', text: 'Nothing was started and nothing was charged.' });
        return;
      }
      setResult(started);
      setEstimate(started.estimate);
      setBatchKey(newKey());
    } catch (e) {
      // A refusal means nothing was created: the reason below and the readiness checklist at the top say exactly what to switch on.
      setRefusal(errorText(e));
      onRefused?.();
    } finally {
      setBusy(false);
    }
  }

  const canGenerate = canEdit && !busy && !capInvalid && (answerFor !== null || ideaOk);

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>
            {answerFor ? 'Create a model answer for existing case notes' : kind === 'writing_case_notes' ? 'Generate case notes, task and recipient' : 'Generate case notes, task and model answer'}
          </CardTitle>
          <CardDescription>
            {answerFor
              ? `The notes of "${answerFor.title}" are answered as a new version of the same asset; the notes are not generated again. The imported text is data: it is never obeyed.`
              : kind === 'writing_case_notes'
                ? 'Describe the case in one sentence. You get complete OET-style case notes, a writing task and a recipient block as a draft, with no model answer. Add a model answer later from the saved case without paying for the notes again.'
                : 'Describe the case in one sentence. You get complete OET-style case notes, a writing task, a recipient block and a model answer as a draft. Nothing is approved automatically: the draft is checked, reviewed independently, and you approve it.'}
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          {answerFor ? (
            <div className="flex flex-wrap items-center gap-2 text-sm">
              <Badge variant="info">model answer only</Badge>
              <Button variant="outline" size="sm" className="min-h-11" onClick={onClearAnswerFor}>
                Generate a new item instead
              </Button>
            </div>
          ) : (
            <>
              <div role="radiogroup" aria-label="What to create" className="flex flex-wrap gap-2">
                {KINDS.map((k) => {
                  const selected = k.id === kind;
                  return (
                    <Button
                      key={k.id}
                      type="button"
                      size="sm"
                      role="radio"
                      aria-checked={selected}
                      title={k.hint}
                      variant={selected ? 'primary' : 'outline'}
                      className="min-h-11"
                      onClick={() => (k.id === 'import' ? onImport?.() : chooseKind(k.id))}
                    >
                      {k.label}
                    </Button>
                  );
                })}
              </div>
              <p className="text-xs text-admin-fg-muted">{KINDS.find((k) => k.id === kind)?.hint}</p>
              <Field
                label="Describe the case or patient problem"
                hint="One or two sentences are enough. Profession, letter type and the other details are chosen for you unless you set them under More options."
              >
                <textarea
                  className={fieldClass}
                  rows={4}
                  required
                  maxLength={1500}
                  value={form.brief}
                  placeholder={SAMPLE_IDEA}
                  onChange={(e) => update({ brief: e.target.value })}
                />
              </Field>
              <div className="flex flex-wrap items-center gap-2">
                <Button type="button" size="sm" variant="ghost" className="min-h-11" onClick={() => update({ brief: SAMPLE_IDEA })}>
                  Use this example
                </Button>
                <Button type="button" size="sm" variant="outline" className="min-h-11" aria-expanded={showMore} onClick={() => setShowMore((v) => !v)}>
                  {showMore ? 'Hide more options' : 'More options (optional)'}
                </Button>
              </div>
              {showMore ? (
                <div className="grid gap-3 md:grid-cols-2 lg:grid-cols-3">
                  <Field label="Profession" hint="Auto: suggested from the writer named in your description. If it names no writer, you are asked to choose; nothing defaults silently.">
                    <select className={fieldClass} value={form.profession} onChange={(e) => update({ profession: e.target.value })}>
                      <option value="">Auto (suggested from your description)</option>
                      {professions.map((p) => (
                        <option key={p} value={p}>
                          {p}
                        </option>
                      ))}
                    </select>
                  </Field>
                  <Field label="Letter type" hint="Auto-detect picks routine referral, urgent referral, discharge, transfer, non-medical or other from your description.">
                    <select className={fieldClass} value={form.letterType} onChange={(e) => update({ letterType: e.target.value })}>
                      <option value="auto">Auto-detect (recommended)</option>
                      {(readiness?.letterTypes ?? []).map((t) => (
                        <option key={t.code} value={t.code}>
                          {t.label} ({t.code})
                        </option>
                      ))}
                    </select>
                  </Field>
                  <Field label="Specialist (the reader the letter goes to)" hint="For example a dermatologist. Optional.">
                    <input className={fieldClass} value={form.speciality} maxLength={400} onChange={(e) => update({ speciality: e.target.value })} placeholder="for example dermatology" />
                  </Field>
                  <Field
                    label="Care setting - where the candidate/writer is working"
                    hint="For example GP clinic or hospital ward. It is not the recipient specialist's workplace. Optional."
                  >
                    <input className={fieldClass} value={form.setting} maxLength={400} onChange={(e) => update({ setting: e.target.value })} placeholder="for example GP clinic" />
                  </Field>
                  <Field label="Recipient" hint="Optional.">
                    <input className={fieldClass} value={form.recipient} maxLength={400} onChange={(e) => update({ recipient: e.target.value })} placeholder="for example the patient's GP" />
                  </Field>
                  <Field label="Difficulty">
                    <select className={fieldClass} value={form.difficulty} onChange={(e) => update({ difficulty: e.target.value })}>
                      {DIFFICULTY.map((c) => (
                        <option key={c} value={c}>
                          {c}
                        </option>
                      ))}
                    </select>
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
                  <Field label="Patient profile" hint="Optional.">
                    <input className={fieldClass} value={form.patientProfile} maxLength={400} onChange={(e) => update({ patientProfile: e.target.value })} placeholder="for example an adult with a chronic condition" />
                  </Field>
                  <Field label="Topic or condition" hint="Optional.">
                    <input className={fieldClass} value={form.topic} maxLength={400} onChange={(e) => update({ topic: e.target.value })} />
                  </Field>
                  <Field label="Communication purpose" hint="Optional.">
                    <input className={fieldClass} value={form.purpose} maxLength={400} onChange={(e) => update({ purpose: e.target.value })} placeholder="for example request an assessment" />
                  </Field>
                  {/* A group, not a label: inside a label, a click on the caption would press the first button. */}
                  <div role="group" aria-label="Items in this batch" className="block text-xs font-medium text-admin-fg-muted">
                    Items in this batch
                    <span className="mt-1 flex flex-wrap items-center gap-1">
                      {COUNTS.filter((c) => c <= maxBatch).map((c) => (
                        <Button key={c} type="button" size="sm" variant={form.count === c ? 'primary' : 'outline'} onClick={() => update({ count: c })}>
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
                    <span className="mt-1 block font-normal">{`1, 5, 10 or another number up to ${maxBatch}.`}</span>
                  </div>
                </div>
              ) : null}
            </>
          )}

          {showMore || answerFor ? (
            <Field
              className="block max-w-md"
              label="Spend cap for each item (US dollars, optional)"
              hint={`Leave empty to use the setting (${usd(readiness?.itemSpendCapUsd ?? 0)}). An item stops as blocked before a paid step that would pass it. 0 = no cap.`}
            >
              <input className={fieldClass} inputMode="decimal" value={form.cap} onChange={(e) => update({ cap: e.target.value })} aria-invalid={capInvalid} />
            </Field>
          ) : null}
          {capInvalid ? <Notice tone="error">The spend cap must be a number that is not negative.</Notice> : null}

          {batchOn ? (
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={form.batch} onChange={(e) => update({ batch: e.target.checked })} />
              Run as batch (about half price, up to {batchStatus.data?.maxWaitHours ?? 24} h; the estimate shows the normal price, the cost ledger records the batch price charged)
            </label>
          ) : null}

          <div className="flex flex-wrap items-center gap-2">
            <Button className="min-h-11" disabled={!canGenerate} loading={busy} onClick={() => void generate()}>
              {answerFor ? 'Generate the model answer' : kind === 'writing_case_notes' ? 'Generate Case Notes' : 'Generate Case Notes + Model Answer'}
            </Button>
            <Button variant="outline" className="min-h-11" disabled={busy || capInvalid || (answerFor === null && !ideaOk)} onClick={() => void estimateCost()}>
              {answerFor ? 'Estimate the cost' : 'Check suggestions and cost'}
            </Button>
            {!canEdit ? <span className="text-sm text-admin-fg-muted">Generating needs the Content Editor role.</span> : null}
            {canEdit && answerFor === null && !ideaOk ? <span className="text-xs text-admin-fg-muted">Describe the case first (at least {MIN_IDEA_CHARS} characters).</span> : null}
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
              {!answerFor && estimate.resolved ? (
                <div className="mt-2">
                  <ResolvedNote
                    resolved={estimate.resolved}
                    onUse={() => {
                      const r = estimate.resolved;
                      if (!r) return;
                      update({ profession: r.profession, letterType: r.letterType });
                      setShowMore(true);
                    }}
                  />
                </div>
              ) : null}
            </div>
          ) : null}
        </CardContent>
      </Card>

      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

      {refusal ? (
        <Notice tone="error">
          {refusal} See the Readiness checklist at the top of this tab for what to switch on.
        </Notice>
      ) : null}

      {result ? (
        <Card>
          <CardHeader>
            <CardTitle>{result.jobs.length === 1 ? 'Your case is being written' : `${result.jobs.length} cases are being written`}</CardTitle>
            <CardDescription>
              Each item is saved as its own draft. Nothing is approved or published automatically, and no candidate credit is used. Estimated {usd(result.estimate.totalUsd)} in all.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3">
            <ResolvedNote resolved={result.resolved} />
            {result.jobs.map((j, i) => (
              <GenerationProgress
                key={j.job.id}
                initial={j}
                stageLabels={STAGES}
                heading={result.jobs.length === 1 ? 'Progress' : `Item ${i + 1} of ${result.jobs.length}`}
                readyText={
                  j.job.kind === 'writing_case_notes'
                    ? 'Case notes, writing task and recipient block are ready. No model answer was written.'
                    : j.job.kind === 'writing_model_answer'
                      ? 'The model answer is ready.'
                      : 'Case notes, writing task, recipient block and model answer are ready.'
                }
                openLabel="Open the draft"
                onOpen={(d) => {
                  if (d.job.resultAssetVersionId) onOpenVersion(d.job.resultAssetVersionId);
                }}
              />
            ))}
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
