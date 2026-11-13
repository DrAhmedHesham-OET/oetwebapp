'use client';

import Link from 'next/link';
import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  aiccPlaygroundApi,
  problemText,
  type PgApproval,
  type PgCatalogue,
  type PgEstimate,
  type PgInput,
  type PgPrivacyPreview,
  type PgReviewResult,
  type PgRunResult,
  type PgSmartRoute,
} from '@/lib/api/aicc-playground';
import { Notice, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit, useIsSuperAdmin, usd } from './shared';

type Mode = 'manual' | 'compare' | 'smart';

interface Config {
  provider: string;
  model: string;
  effort: string;
}

interface Form {
  skill: string;
  profession: string;
  agentId: string;
  includeAgentPrompt: boolean;
  outputType: 'text' | 'json';
  outputLanguage: 'en-GB' | 'ar';
  prompt: string;
  knowledgeText: string;
  constraints: string;
  declaredAnonymised: boolean;
  declaredCandidateMaterial: boolean;
}

interface CompareRun {
  config: Config;
  label: string;
  state: 'pending' | 'running' | 'done' | 'error';
  run?: PgRunResult;
  error?: string;
  reviewState: 'none' | 'running' | 'done' | 'error';
  review?: PgReviewResult;
  reviewError?: string;
}

const EMPTY_CONFIG: Config = { provider: '', model: '', effort: '' };

const PRESETS = [
  { label: 'British English rewrite', text: 'Rewrite the SOURCE MATERIAL in clear British English for OET candidates. Keep every fact and do not add new facts.' },
  { label: 'Extract the key facts', text: 'List the key clinical facts in the SOURCE MATERIAL as short bullet points. Do not add any fact that is not in it.' },
  { label: 'Summarise for a colleague', text: 'Summarise the SOURCE MATERIAL in about 120 words for a healthcare professional colleague.' },
  { label: 'Arabic instruction sample', text: 'لخّص النص المرفق في فقرة قصيرة بالإنجليزية البريطانية.' },
];

const SCORE_LABELS: Record<string, string> = {
  accuracy: 'Accuracy',
  completeness: 'Completeness',
  instructionFollowing: 'Follows instructions',
  clarity: 'Clarity',
};

const VERDICT_TONE: Record<string, 'success' | 'warning' | 'danger' | 'muted'> = {
  usable: 'success',
  needs_work: 'warning',
  unusable: 'danger',
  unknown: 'muted',
};

function newId(): string {
  return (globalThis.crypto?.randomUUID?.() ?? `${Date.now()}${Math.random().toString(16).slice(2)}`).replace(/-/g, '').slice(0, 32);
}

function buildInput(form: Form, config: Config, extra: Partial<PgInput> = {}): PgInput {
  return {
    skill: form.skill,
    profession: form.profession.trim() || undefined,
    agentId: form.agentId || undefined,
    includeAgentPrompt: form.includeAgentPrompt && form.agentId !== '',
    provider: config.provider,
    model: config.model.trim(),
    effort: config.effort || undefined,
    prompt: form.prompt,
    knowledgeText: form.knowledgeText || undefined,
    constraints: form.constraints || undefined,
    outputType: form.outputType,
    outputLanguage: form.outputLanguage,
    declaredAnonymised: form.declaredAnonymised,
    declaredCandidateMaterial: form.declaredCandidateMaterial,
    ...extra,
  };
}

function cfgKey(c: Config): string {
  return `${c.provider}|${c.model.trim().toLowerCase()}|${c.effort}`;
}

// ── provider, model and effort picker ──────────────────────────────────────

function ModelPicker({ catalogue, value, onChange, label }: { catalogue: PgCatalogue; value: Config; onChange: (c: Config) => void; label: string }) {
  const [custom, setCustom] = useState(false);
  const provider = catalogue.providers.find((p) => p.code === value.provider);
  const models = provider?.models ?? [];
  const selected = models.find((m) => m.model === value.model);
  const showCustom = custom || (value.model !== '' && !selected);
  // Only efforts the platform accepts are offered (a probe may also list values such as "minimal" or "none" that the Command Centre never sends).
  const efforts = (selected && selected.probed && selected.efforts.length > 0 ? selected.efforts : catalogue.effortValues).filter((x) => catalogue.effortValues.includes(x));

  return (
    <div className="grid gap-2 md:grid-cols-3">
      <label className="text-xs font-medium text-admin-fg-muted">
        {label} provider
        <select
          className={`${fieldClass} mt-1`}
          value={value.provider}
          onChange={(e) => {
            setCustom(false);
            onChange({ provider: e.target.value, model: '', effort: '' });
          }}
        >
          <option value="">Choose a provider</option>
          {catalogue.providers.map((p) => (
            <option key={p.code} value={p.code}>
              {p.name} ({p.code}){p.keyPresent ? '' : ' - no key stored'}
            </option>
          ))}
        </select>
      </label>
      <label className="text-xs font-medium text-admin-fg-muted">
        Model
        <select
          className={`${fieldClass} mt-1`}
          value={showCustom ? '__other' : value.model}
          disabled={!value.provider}
          onChange={(e) => {
            if (e.target.value === '__other') {
              setCustom(true);
              onChange({ ...value, model: '' });
            } else {
              setCustom(false);
              onChange({ ...value, model: e.target.value, effort: '' });
            }
          }}
        >
          <option value="">Choose a model</option>
          {models.map((m) => (
            <option key={m.model} value={m.model}>
              {m.model} {m.probed ? '(live-probed)' : '(not live-probed)'}
            </option>
          ))}
          <option value="__other">Another model id (not live-probed)</option>
        </select>
        {showCustom ? (
          <input
            className={`${fieldClass} mt-1`}
            placeholder="Model id, for example claude-sonnet-5-5"
            value={value.model}
            maxLength={128}
            onChange={(e) => onChange({ ...value, model: e.target.value })}
          />
        ) : null}
      </label>
      <label className="text-xs font-medium text-admin-fg-muted">
        Reasoning effort
        <select className={`${fieldClass} mt-1`} value={value.effort} onChange={(e) => onChange({ ...value, effort: e.target.value })}>
          <option value="">Default (none sent)</option>
          {efforts.map((x) => (
            <option key={x} value={x}>
              {x}
            </option>
          ))}
        </select>
        <span className="mt-1 block text-[11px] font-normal">
          {selected ? (
            selected.probed ? (
              <Badge variant="success">live-probed</Badge>
            ) : (
              <Badge variant="warning">not live-probed</Badge>
            )
          ) : value.model ? (
            <Badge variant="warning">not live-probed</Badge>
          ) : null}{' '}
          Effort is sent to Anthropic-family providers only.
        </span>
      </label>
    </div>
  );
}

// ── privacy gate ───────────────────────────────────────────────────────────

function PrivacyBox({
  form,
  setForm,
  canEdit,
  extraText,
  onRequested,
}: {
  form: Form;
  setForm: (f: Form) => void;
  canEdit: boolean;
  extraText?: string;
  onRequested?: () => void;
}) {
  // A check result is only shown for the exact inputs it was made for: any edit to the task, source material, constraints or declarations hides it until it is run again.
  const inputKey = JSON.stringify([form.prompt, form.knowledgeText, form.constraints, form.declaredAnonymised, form.declaredCandidateMaterial, extraText ?? '']);
  const [checked, setChecked] = useState<{ key: string; preview: PgPrivacyPreview } | null>(null);
  const preview = checked && checked.key === inputKey ? checked.preview : null;
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [desc, setDesc] = useState('');
  const [basis, setBasis] = useState('');
  const [approval, setApproval] = useState<PgApproval | null>(null);

  async function check() {
    setBusy(true);
    setMessage(null);
    const key = inputKey;
    try {
      const result = await aiccPlaygroundApi.privacyScan({
        prompt: form.prompt,
        knowledgeText: form.knowledgeText,
        constraints: form.constraints,
        extraText,
        declaredAnonymised: form.declaredAnonymised,
        declaredCandidateMaterial: form.declaredCandidateMaterial,
      });
      setChecked({ key, preview: result });
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy(false);
    }
  }

  async function requestApproval() {
    setBusy(true);
    setMessage(null);
    try {
      const created = await aiccPlaygroundApi.requestApproval({
        prompt: form.prompt,
        knowledgeText: form.knowledgeText || undefined,
        constraints: form.constraints || undefined,
        declaredCandidateMaterial: form.declaredCandidateMaterial,
        description: desc,
        consentBasis: basis,
      });
      setApproval(created);
      onRequested?.();
      setMessage({ tone: 'ok', text: 'Approval requested. A Super Admin decides it below; run again once it is approved. The approval is bound to this exact input.' });
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Privacy gate</CardTitle>
        <CardDescription>
          Candidate scripts, recordings and personal information must not be used here unless they are anonymised and, for candidate material, approved by a Super
          Admin. The scan looks for emails, phone numbers, long numbers, ID-like numbers and candidate or attempt identifiers; it cannot recognise a name, so your own
          confirmation matters. Email addresses and phone numbers also need that approval, and payment-card-like or national-ID-like numbers are never allowed. Nothing you type here is stored: a run keeps its ledger entry and a fingerprint of the input only.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <label className="flex items-start gap-2">
          <input
            type="checkbox"
            className="mt-1"
            checked={form.declaredAnonymised}
            onChange={(e) => setForm({ ...form, declaredAnonymised: e.target.checked })}
          />
          <span>This input is anonymised: it contains no candidate script, recording or personal information.</span>
        </label>
        <label className="flex items-start gap-2">
          <input
            type="checkbox"
            className="mt-1"
            checked={form.declaredCandidateMaterial}
            onChange={(e) => setForm({ ...form, declaredCandidateMaterial: e.target.checked })}
          />
          <span>This input is derived from candidate material (it then also needs a current Super Admin approval).</span>
        </label>
        <Button variant="outline" size="sm" disabled={busy || !form.prompt.trim() || !canEdit} onClick={() => void check()}>
          Check privacy
        </Button>
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {preview ? (
          <div className="space-y-2">
            <Notice tone={preview.decision.allowed ? 'ok' : 'error'}>{preview.decision.message}</Notice>
            <p className="text-xs text-admin-fg-muted">
              {preview.totalChars.toLocaleString()} of {preview.maxChars.toLocaleString()} characters. Input fingerprint {preview.inputSha256.slice(0, 16)}... Instruction
              language: {preview.instructionLanguage}.
            </p>
            {preview.scan.hits.length > 0 ? (
              <div className="overflow-x-auto">
                <table className={tableClass}>
                  <thead>
                    <tr>
                      <th className={thClass}>Found</th>
                      <th className={thClass}>Kind</th>
                      <th className={thClass}>Count</th>
                      <th className={thClass}>Masked sample</th>
                      <th className={thClass}>Near character</th>
                    </tr>
                  </thead>
                  <tbody>
                    {preview.scan.hits.map((h) => (
                      <tr key={h.kind}>
                        <td className={tdClass}>{h.kind.replace(/_/g, ' ')}</td>
                        <td className={tdClass}>
                          <Badge variant={h.group === 'candidate_identifier' ? 'danger' : 'warning'}>{h.group === 'candidate_identifier' ? 'candidate identifier' : 'personal data'}</Badge>
                        </td>
                        <td className={tdClass}>{h.count}</td>
                        <td className={tdClass}>{h.maskedSamples.join(', ')}</td>
                        <td className={tdClass}>{h.positions.join(', ')}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            ) : (
              <p className="text-xs text-admin-fg-muted">The scan found no personal-data or candidate-identifier patterns.</p>
            )}
            {preview.approval ? (
              <p className="text-xs">
                Approval {preview.approval.status}
                {preview.approval.validUntil ? `, valid until ${formatTime(preview.approval.validUntil)}` : ''}
                {preview.approval.selfApproved ? ' (self-approved by the requester)' : ''}.
              </p>
            ) : null}
            {preview.decision.needsSuperAdminApproval && canEdit ? (
              <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                <p className="text-xs font-medium text-admin-fg-default">Ask a Super Admin to approve this exact input</p>
                <label className="block text-xs font-medium text-admin-fg-muted">
                  What the material is and how it was anonymised
                  <textarea className={`${fieldClass} mt-1`} rows={2} value={desc} maxLength={2000} onChange={(e) => setDesc(e.target.value)} />
                </label>
                <label className="block text-xs font-medium text-admin-fg-muted">
                  Consent or lawful basis for using it
                  <textarea className={`${fieldClass} mt-1`} rows={2} value={basis} maxLength={2000} onChange={(e) => setBasis(e.target.value)} />
                </label>
                <Button size="sm" disabled={busy || desc.trim().length < 10 || basis.trim().length < 10} onClick={() => void requestApproval()}>
                  Request approval
                </Button>
                {approval ? <p className="text-xs text-admin-fg-muted">Request {approval.id.slice(0, 8)} is {approval.status}.</p> : null}
              </div>
            ) : null}
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}

// ── results ────────────────────────────────────────────────────────────────

function Stats({ run }: { run: PgRunResult }) {
  return (
    <p className="text-xs text-admin-fg-muted">
      {usd(run.costUsd)} estimated, {run.latencyMs.toLocaleString()} ms, input {run.inputUnits.toLocaleString()} / output {run.outputUnits.toLocaleString()} / cached{' '}
      {run.cachedUnits.toLocaleString()} units. Ledger entry {run.ledgerEntryId.slice(0, 8)}
      {run.usageRecordId ? `, usage record ${run.usageRecordId.slice(0, 8)}` : ''}. Input fingerprint {run.inputSha256.slice(0, 12)}.
    </p>
  );
}

function SaveDraftBox({
  skill,
  outputType,
  text,
  sourceIds,
  combined,
}: {
  skill: string;
  outputType: 'text' | 'json';
  text: string;
  sourceIds: string[];
  combined: boolean;
}) {
  const [title, setTitle] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  async function save() {
    setBusy(true);
    setMessage(null);
    try {
      const created = await aiccPlaygroundApi.saveDraft({ skill, title: title.trim(), outputText: text, outputType, combined, sourceLedgerEntryIds: sourceIds });
      setMessage({
        tone: 'ok',
        text: `Saved as a new DRAFT asset (${created.asset.id.slice(0, 8)}). It is unreviewed: open it in Library and publishing, then run the validators, an independent review and a human approval.`,
      });
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
      <p className="text-xs font-medium text-admin-fg-default">{combined ? 'Save the combined output as a new draft asset' : 'Save this output as a new draft asset'}</p>
      <p className="text-xs text-admin-fg-muted">
        {combined
          ? 'A combined output is a NEW asset: it needs its own validation, independent review and human approval. It never inherits the review of the outputs it came from.'
          : 'It starts as a DRAFT and must pass validators, independent review and human approval. Text that looks like personal data is refused.'}
      </p>
      <div className="flex flex-wrap items-end gap-2">
        <input className={`${fieldClass} w-auto min-w-64`} placeholder="Asset title" value={title} maxLength={256} onChange={(e) => setTitle(e.target.value)} />
        <Button size="sm" variant="outline" disabled={busy || !title.trim() || !text.trim()} onClick={() => void save()}>
          Save as draft asset
        </Button>
      </div>
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
    </div>
  );
}

function RunCard({
  run,
  canEdit,
  onUse,
}: {
  run: PgRunResult;
  canEdit: boolean;
  onUse?: (text: string) => void;
}) {
  return (
    <div className="space-y-2">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <span className="font-medium text-admin-fg-default">
          {run.provider} / {run.model}
        </span>
        <Badge variant="muted">{run.effort ? `effort ${run.effort}${run.effortSent ? '' : ' (not sent: not an Anthropic provider)'}` : 'no effort sent'}</Badge>
        <Badge variant={run.modelProbed ? 'success' : 'warning'}>{run.modelProbed ? 'live-probed' : 'not live-probed'}</Badge>
        {run.candidateDataApproved ? <Badge variant="info">candidate data approved</Badge> : null}
      </div>
      {run.parseNote ? <Notice tone="info">{run.parseNote}</Notice> : null}
      {run.agentNote ? <p className="text-xs text-admin-fg-muted">{run.agentNote}</p> : null}
      <pre dir="auto" className="max-h-96 overflow-auto whitespace-pre-wrap rounded-admin-lg border border-admin-border bg-admin-bg-surface p-3 text-sm text-admin-fg-default">
        {run.outputText}
      </pre>
      <Stats run={run} />
      <p className="text-xs text-admin-fg-muted">{run.retentionNotice}</p>
      <div className="flex flex-wrap gap-2">
        <Button variant="ghost" size="sm" onClick={() => void navigator.clipboard?.writeText(run.outputText)}>
          Copy output
        </Button>
        {onUse ? (
          <Button variant="ghost" size="sm" onClick={() => onUse(run.outputText)}>
            Use as the start of a combined draft
          </Button>
        ) : null}
      </div>
      {run.auditRecorded === false ? (
        <Notice tone="info">The audit entry for this run could not be written. The call itself is in the usage ledger (ledger entry {run.ledgerEntryId.slice(0, 8)}); tell an administrator so the audit log can be checked.</Notice>
      ) : null}
      {canEdit ? <SaveDraftBox skill={run.skill} outputType={run.outputType === 'json' ? 'json' : 'text'} text={run.outputText} sourceIds={[run.ledgerEntryId]} combined={false} /> : null}
    </div>
  );
}

function ReviewBlock({ review }: { review: PgReviewResult }) {
  return (
    <div className="space-y-2 rounded-admin-lg border border-admin-border p-3 text-sm">
      <div className="flex flex-wrap items-center gap-2">
        <span className="font-medium text-admin-fg-default">Independent review</span>
        <Badge variant={VERDICT_TONE[review.verdict] ?? 'muted'}>{review.parsed ? review.verdict.replace(/_/g, ' ') : 'not readable'}</Badge>
        <span className="text-xs text-admin-fg-muted">
          by {review.reviewerProvider} / {review.reviewerModel}
          {review.reviewerEffort ? ` (effort ${review.reviewerEffort})` : ''}, {usd(review.costUsd)}, {review.calls} call{review.calls === 1 ? '' : 's'}
        </span>
      </div>
      <p className="text-xs text-admin-fg-muted">{review.note}</p>
      {review.auditRecorded === false ? (
        <Notice tone="info">The audit entry for this review could not be written. The call itself is in the usage ledger (ledger entry {review.ledgerEntryId.slice(0, 8)}).</Notice>
      ) : null}
      {review.parsed ? (
        <>
          <p className="text-admin-fg-default">{review.summary}</p>
          {review.issues.length > 0 ? (
            <ul className="space-y-1">
              {review.issues.map((i, n) => (
                <li key={`${n}:${i.quote.slice(0, 24)}`} className="text-xs">
                  <Badge variant={i.severity === 'critical' || i.severity === 'high' ? 'danger' : i.severity === 'medium' ? 'warning' : 'muted'}>{i.severity}</Badge>{' '}
                  <span dir="auto">&quot;{i.quote}&quot;</span> {i.quoteVerified ? null : <Badge variant="warning">quote not found in the output</Badge>} {i.explanation}
                </li>
              ))}
            </ul>
          ) : (
            <p className="text-xs text-admin-fg-muted">The reviewer listed no defects.</p>
          )}
        </>
      ) : review.rawReply ? (
        <pre dir="auto" className="max-h-40 overflow-auto whitespace-pre-wrap text-xs text-admin-fg-muted">
          {review.rawReply}
        </pre>
      ) : null}
    </div>
  );
}

// ── the panel ──────────────────────────────────────────────────────────────

/** Manual, Compare and Smart mode (spec section 04, MODEL-04 to MODEL-07, AT-X1 and AT-X6). Every run is a paid, ledgered call behind the Command Centre's switches. */
export default function PlaygroundPanel() {
  const canEdit = useCanEdit();
  const isSuperAdmin = useIsSuperAdmin();
  const catalogue = useAccData(() => aiccPlaygroundApi.catalogue());
  const approvals = useAccData(() => aiccPlaygroundApi.approvals(), 'approvals');
  const [mode, setMode] = useState<Mode>('manual');
  const [form, setForm] = useState<Form>({
    skill: 'writing',
    profession: '',
    agentId: '',
    includeAgentPrompt: false,
    outputType: 'text',
    outputLanguage: 'en-GB',
    prompt: '',
    knowledgeText: '',
    constraints: '',
    declaredAnonymised: false,
    declaredCandidateMaterial: false,
  });
  const [manual, setManual] = useState<Config>(EMPTY_CONFIG);
  const [configs, setConfigs] = useState<Config[]>([EMPTY_CONFIG, EMPTY_CONFIG]);
  const [reviewer, setReviewer] = useState<Config>(EMPTY_CONFIG);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [manualRun, setManualRun] = useState<PgRunResult | null>(null);
  const [route, setRoute] = useState<PgSmartRoute | null>(null);
  const [smartRun, setSmartRun] = useState<PgRunResult | null>(null);
  const [runs, setRuns] = useState<CompareRun[]>([]);
  const [combined, setCombined] = useState('');
  const [estimate, setEstimate] = useState<PgEstimate | null>(null);
  const [estimateCount, setEstimateCount] = useState('1');
  const [decisionReason, setDecisionReason] = useState('');

  const cat = catalogue.data;

  async function guarded(fn: () => Promise<void>) {
    setBusy(true);
    setMessage(null);
    try {
      await fn();
    } catch (e) {
      setMessage({ tone: 'error', text: problemText(e) });
    } finally {
      setBusy(false);
      catalogue.reload();
    }
  }

  const patchRun = (index: number, patch: Partial<CompareRun>) => setRuns((prev) => prev.map((r, i) => (i === index ? { ...r, ...patch } : r)));

  async function runManual() {
    setManualRun(null);
    await guarded(async () => {
      setManualRun(await aiccPlaygroundApi.run(buildInput(form, manual)));
    });
  }

  async function previewRoute() {
    setRoute(null);
    setSmartRun(null);
    await guarded(async () => {
      setRoute(await aiccPlaygroundApi.smartRoute(buildInput(form, EMPTY_CONFIG)));
    });
  }

  async function runSmart() {
    setSmartRun(null);
    await guarded(async () => {
      const result = await aiccPlaygroundApi.smartRun(buildInput(form, EMPTY_CONFIG));
      setRoute(result.route);
      setSmartRun(result.run);
    });
  }

  async function runCompare() {
    if (!cat) return;
    const keys = configs.map(cfgKey);
    if (configs.some((c) => !c.provider || !c.model.trim())) {
      setMessage({ tone: 'error', text: 'Choose a provider and a model for every configuration.' });
      return;
    }
    if (new Set(keys).size !== keys.length) {
      setMessage({ tone: 'error', text: 'Two configurations are identical. Change the model or the effort so the comparison is meaningful.' });
      return;
    }

    const compareId = newId();
    setRuns(configs.map((c, i): CompareRun => ({ config: c, label: `Model ${String.fromCharCode(65 + i)}`, state: 'pending', reviewState: 'none' })));
    await guarded(async () => {
      const done: Array<{ index: number; run: PgRunResult }> = [];
      for (let i = 0; i < configs.length; i += 1) {
        patchRun(i, { state: 'running' });
        try {
          const run = await aiccPlaygroundApi.compareGenerate(buildInput(form, configs[i], { compareId, label: `Model ${String.fromCharCode(65 + i)}` }));
          patchRun(i, { state: 'done', run });
          done.push({ index: i, run });
        } catch (e) {
          patchRun(i, { state: 'error', error: problemText(e) });
        }
      }

      for (const item of done) {
        patchRun(item.index, { reviewState: 'running' });
        try {
          const review = await aiccPlaygroundApi.compareReview({
            skill: form.skill,
            profession: form.profession.trim() || undefined,
            prompt: form.prompt,
            knowledgeText: form.knowledgeText || undefined,
            constraints: form.constraints || undefined,
            outputText: item.run.outputText,
            generatorProvider: item.run.provider,
            generatorModel: item.run.model,
            reviewerProvider: reviewer.provider || undefined,
            reviewerModel: reviewer.model.trim() || undefined,
            reviewerEffort: reviewer.effort || undefined,
            declaredAnonymised: form.declaredAnonymised,
            declaredCandidateMaterial: form.declaredCandidateMaterial,
            compareId,
            generatorLedgerEntryId: item.run.ledgerEntryId,
          });
          patchRun(item.index, { reviewState: 'done', review });
        } catch (e) {
          patchRun(item.index, { reviewState: 'error', reviewError: problemText(e) });
        }
      }
    });
  }

  async function runEstimate(kind: string, provider: string, model: string, count: number) {
    setEstimate(null);
    await guarded(async () => {
      setEstimate(await aiccPlaygroundApi.estimate({ kind, count, provider: provider || undefined, model: model.trim() || undefined }));
    });
  }

  async function decide(id: string, decision: 'approved' | 'rejected') {
    await guarded(async () => {
      await aiccPlaygroundApi.decideApproval(id, decision, decisionReason);
      setDecisionReason('');
      approvals.reload();
    });
  }

  if (catalogue.loading && !cat) return <p className="text-sm text-admin-fg-muted">Loading...</p>;
  if (catalogue.error) return <Notice tone="error">{catalogue.error}</Notice>;
  if (!cat) return null;

  const skillBlocked = !cat.playableSkills.includes(form.skill);
  const completed = runs.filter((r) => r.run);
  const compareSourceIds = completed.flatMap((r) => (r.run ? [r.run.ledgerEntryId] : []));
  // Every run of one comparison used the same skill and output type; read them from the run, not from the form, which may have been changed since.
  const compareSkill = completed[0]?.run?.skill ?? form.skill;
  const compareOutputType: 'text' | 'json' = completed[0]?.run?.outputType === 'json' ? 'json' : 'text';

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Playground</CardTitle>
          <CardDescription>
            Try a task on one model (Manual), on two or more models side by side with an independent review of each output (Compare), or let rules pick the model from the task&apos;s
            size and shape (Smart). Every run is a real, paid, ledgered call: it is refused when the switches below are off, the provider is not allowed or the daily limit is reached.
            Nothing from the Playground is kept as a training or test example. Change the switches on the{' '}
            <Link className="underline" href="/admin/settings/tunables">
              Tunables page
            </Link>
            .
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-2 text-sm">
          <div className="flex flex-wrap gap-2">
            <Badge variant={cat.generationEnabled ? 'success' : 'warning'}>paid generation {cat.generationEnabled ? 'ON' : 'OFF'}</Badge>
            <Badge variant={cat.reviewEnabled ? 'success' : 'warning'}>model reviews {cat.reviewEnabled ? 'ON' : 'OFF'}</Badge>
            <Badge variant={cat.allowedProviderCodes.length > 0 ? 'info' : 'warning'}>
              providers: {cat.allowedProviderCodes.length > 0 ? cat.allowedProviderCodes.join(', ') : 'none allowed yet'}
            </Badge>
            <Badge variant={cat.writingPaidCallsAllowed ? 'info' : 'muted'}>Writing paid calls {cat.writingPaidCallsAllowed ? 'allowed' : 'off ($0 rule)'}</Badge>
            <Badge variant="muted">
              today {usd(cat.spentTodayUsd)} {cat.dailyCapUsd > 0 ? `of ${usd(cat.dailyCapUsd)}` : '(no limit)'}
            </Badge>
          </div>
          {!cat.generationEnabled ? <Notice tone="info">Paid generation is off, so a run is refused. Turn on &quot;Run paid content generation&quot; on the Tunables page when you want it.</Notice> : null}
          {cat.unregisteredProviderCodes.length > 0 ? (
            <Notice tone="info">Allowed but not registered as an active provider: {cat.unregisteredProviderCodes.join(', ')}.</Notice>
          ) : null}
          <p className="text-xs text-admin-fg-muted">{cat.notice}</p>
          {!canEdit ? <Notice tone="info">You can read the Playground but running it needs the Content Editor role.</Notice> : null}
        </CardContent>
      </Card>

      <div className="flex flex-wrap gap-2" role="tablist" aria-label="Playground mode">
        {(['manual', 'compare', 'smart'] as Mode[]).map((m) => (
          <Button key={m} size="sm" variant={mode === m ? 'primary' : 'outline'} role="tab" aria-selected={mode === m} onClick={() => setMode(m)}>
            {m === 'manual' ? 'Manual' : m === 'compare' ? 'Compare' : 'Smart'}
          </Button>
        ))}
      </div>

      <Card>
        <CardHeader>
          <CardTitle>The task</CardTitle>
          <CardDescription>
            The task may be written in English or Arabic; learning materials come back in British English unless you choose Arabic output. The source material is treated as
            data, never as instructions.
          </CardDescription>
        </CardHeader>
        <CardContent className="grid gap-3 md:grid-cols-3">
          <label className="text-xs font-medium text-admin-fg-muted">
            Skill (grounds the call in that skill&apos;s rulebook)
            <select className={`${fieldClass} mt-1`} value={form.skill} onChange={(e) => setForm({ ...form, skill: e.target.value, agentId: '', includeAgentPrompt: false })}>
              {cat.skills.map((s) => (
                <option key={s} value={s}>
                  {s}
                  {cat.playableSkills.includes(s) ? '' : ' (not built)'}
                </option>
              ))}
            </select>
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Profession (optional, for example Medicine or Nursing)
            <input className={`${fieldClass} mt-1`} value={form.profession} maxLength={32} onChange={(e) => setForm({ ...form, profession: e.target.value })} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Agent (optional; only active agents of the chosen skill)
            <select className={`${fieldClass} mt-1`} value={form.agentId} onChange={(e) => setForm({ ...form, agentId: e.target.value, includeAgentPrompt: e.target.value ? form.includeAgentPrompt : false })}>
              <option value="">No agent (Playground)</option>
              {cat.agents
                .filter((a) => a.skill === form.skill && a.activation === 'active')
                .map((a) => (
                  <option key={a.id} value={a.id}>
                    {a.displayName}
                  </option>
                ))}
            </select>
          </label>
          <label className="flex items-start gap-2 text-xs text-admin-fg-muted md:col-span-3">
            <input
              type="checkbox"
              className="mt-0.5"
              checked={form.includeAgentPrompt}
              disabled={!form.agentId}
              onChange={(e) => setForm({ ...form, includeAgentPrompt: e.target.checked })}
            />
            <span>Add the prompt of the chosen agent&apos;s draft bundle to the instructions.</span>
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Output type
            <select className={`${fieldClass} mt-1`} value={form.outputType} onChange={(e) => setForm({ ...form, outputType: e.target.value as 'text' | 'json' })}>
              <option value="text">Text</option>
              <option value="json">JSON</option>
            </select>
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Output language
            <select className={`${fieldClass} mt-1`} value={form.outputLanguage} onChange={(e) => setForm({ ...form, outputLanguage: e.target.value as 'en-GB' | 'ar' })}>
              <option value="en-GB">English (British)</option>
              <option value="ar">Arabic</option>
            </select>
          </label>
          <div className="text-xs font-medium text-admin-fg-muted">
            Task presets
            <div className="mt-1 flex flex-wrap gap-1">
              {PRESETS.map((p) => (
                <Button key={p.label} variant="ghost" size="sm" onClick={() => setForm({ ...form, prompt: p.text })}>
                  {p.label}
                </Button>
              ))}
            </div>
          </div>
          <label className="text-xs font-medium text-admin-fg-muted md:col-span-3">
            Task (English or Arabic)
            <textarea dir="auto" className={`${fieldClass} mt-1`} rows={5} value={form.prompt} onChange={(e) => setForm({ ...form, prompt: e.target.value })} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted md:col-span-3">
            Source material or knowledge (optional; treated as data)
            <textarea dir="auto" className={`${fieldClass} mt-1`} rows={5} value={form.knowledgeText} onChange={(e) => setForm({ ...form, knowledgeText: e.target.value })} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted md:col-span-3">
            Constraints (optional, one per line)
            <textarea dir="auto" className={`${fieldClass} mt-1`} rows={3} value={form.constraints} onChange={(e) => setForm({ ...form, constraints: e.target.value })} />
          </label>
          <p className="text-xs text-admin-fg-muted md:col-span-3">
            {(form.prompt.length + form.knowledgeText.length + form.constraints.length).toLocaleString()} of {cat.maxInputChars.toLocaleString()} characters.
          </p>
          {skillBlocked ? (
            <div className="md:col-span-3">
              <Notice tone="info">
                {form.skill === 'reading' ? 'Reading' : 'Listening'} generation is not built: its factory stays PLANNED until you supply and approve its rulebook and source package, so the
                Playground refuses it.
              </Notice>
            </div>
          ) : null}
          {form.skill === 'writing' && !cat.writingPaidCallsAllowed ? (
            <div className="md:col-span-3">
              <Notice tone="info">Paid provider calls for Writing content are off (the $0 Writing rule). A Writing run is refused until you allow them on the Tunables page.</Notice>
            </div>
          ) : null}
        </CardContent>
      </Card>

      <PrivacyBox form={form} setForm={setForm} canEdit={canEdit} onRequested={approvals.reload} />

      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

      {mode === 'manual' ? (
        <Card>
          <CardHeader>
            <CardTitle>Manual mode</CardTitle>
            <CardDescription>Choose the provider, model and effort yourself. The model list is what the live capability probe recorded; anything else is accepted but marked not live-probed.</CardDescription>
          </CardHeader>
          <CardContent className="space-y-3">
            <ModelPicker catalogue={cat} value={manual} onChange={setManual} label="Generator" />
            <div className="flex flex-wrap items-center gap-2">
              <Button size="sm" disabled={busy || !canEdit || !form.prompt.trim() || !manual.provider || !manual.model.trim()} onClick={() => void runManual()}>
                {busy ? 'Running...' : 'Run'}
              </Button>
              <Button
                variant="outline"
                size="sm"
                disabled={busy || !manual.provider}
                onClick={() => void runEstimate('generation', manual.provider, manual.model, 1)}
              >
                Estimate one call
              </Button>
            </div>
            {manualRun ? <RunCard run={manualRun} canEdit={canEdit} /> : null}
          </CardContent>
        </Card>
      ) : null}

      {mode === 'compare' ? (
        <Card>
          <CardHeader>
            <CardTitle>Compare mode</CardTitle>
            <CardDescription>
              The same task goes to every configuration below, one paid call each. Each output is then reviewed on its own by a separate reviewer model that is not told which model wrote it
              and never sees another output. No winner is chosen for you, and a combined output is a new asset that needs its own validation and approval.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4">
            {configs.map((c, i) => (
              <div key={i} className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                <div className="flex items-center justify-between">
                  <p className="text-xs font-medium text-admin-fg-default">Model {String.fromCharCode(65 + i)}</p>
                  {configs.length > 2 ? (
                    <Button variant="ghost" size="sm" onClick={() => setConfigs(configs.filter((_, idx) => idx !== i))}>
                      Remove
                    </Button>
                  ) : null}
                </div>
                <ModelPicker catalogue={cat} value={c} onChange={(next) => setConfigs(configs.map((x, idx) => (idx === i ? next : x)))} label={`Model ${String.fromCharCode(65 + i)}`} />
              </div>
            ))}
            <div className="flex flex-wrap gap-2">
              <Button variant="outline" size="sm" disabled={configs.length >= cat.compareMaxConfigs} onClick={() => setConfigs([...configs, EMPTY_CONFIG])}>
                Add a model ({configs.length} of {cat.compareMaxConfigs})
              </Button>
            </div>
            <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
              <p className="text-xs font-medium text-admin-fg-default">Independent reviewer</p>
              <p className="text-xs text-admin-fg-muted">
                {cat.compareReviewer
                  ? `Leave this blank to use the default reviewer from the Tunables page (${cat.compareReviewer}).`
                  : 'No default reviewer is set on the Tunables page, so you must choose one.'}{' '}
                A model can never review its own output
                {cat.reviewerMustBeOtherProvider ? ', and the reviewer must be from a different provider.' : '; a reviewer from the same provider is allowed but labelled not provider-diverse.'}
              </p>
              <ModelPicker catalogue={cat} value={reviewer} onChange={setReviewer} label="Reviewer" />
            </div>
            <div className="flex flex-wrap items-center gap-2">
              <Button size="sm" disabled={busy || !canEdit || !form.prompt.trim()} onClick={() => void runCompare()}>
                {busy ? 'Running the comparison...' : 'Run the comparison'}
              </Button>
              <Button
                variant="outline"
                size="sm"
                disabled={busy}
                onClick={() => void runEstimate('generation', '', '', configs.length)}
              >
                Estimate the generation calls
              </Button>
            </div>
            {!cat.reviewEnabled ? <Notice tone="info">Model reviews are off, so the review of each output will be refused. Turn on &quot;Run independent model reviews&quot; on the Tunables page.</Notice> : null}

            {runs.length > 0 ? (
              <div className="space-y-4">
                <div className="grid gap-3 lg:grid-cols-2 2xl:grid-cols-3">
                  {runs.map((r) => (
                    <div key={r.label} className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                      <p className="text-sm font-semibold text-admin-fg-default">
                        {r.label}: {r.config.provider} / {r.config.model}
                        {r.config.effort ? ` (${r.config.effort})` : ''}
                      </p>
                      {r.state === 'pending' || r.state === 'running' ? <p className="text-sm text-admin-fg-muted">{r.state === 'running' ? 'Generating...' : 'Waiting...'}</p> : null}
                      {r.state === 'error' ? <Notice tone="error">{r.error}</Notice> : null}
                      {r.run ? <RunCard run={r.run} canEdit={canEdit} onUse={(text) => setCombined(text)} /> : null}
                      {r.reviewState === 'running' ? <p className="text-sm text-admin-fg-muted">Reviewing independently...</p> : null}
                      {r.reviewState === 'error' ? <Notice tone="error">{r.reviewError}</Notice> : null}
                      {r.review ? <ReviewBlock review={r.review} /> : null}
                    </div>
                  ))}
                </div>

                {runs.some((r) => r.review?.parsed) ? (
                  <div className="overflow-x-auto">
                    <table className={tableClass}>
                      <thead>
                        <tr>
                          <th className={thClass}>Comparable results (1 poor to 5 excellent)</th>
                          {runs.map((r) => (
                            <th key={r.label} className={thClass}>
                              {r.label}
                            </th>
                          ))}
                        </tr>
                      </thead>
                      <tbody>
                        {Object.keys(SCORE_LABELS).map((k) => (
                          <tr key={k}>
                            <td className={tdClass}>{SCORE_LABELS[k]}</td>
                            {runs.map((r) => (
                              <td key={r.label} className={tdClass}>
                                {r.review?.parsed ? (r.review.scores[k] ?? '-') : '-'}
                              </td>
                            ))}
                          </tr>
                        ))}
                        <tr>
                          <td className={tdClass}>Verdict</td>
                          {runs.map((r) => (
                            <td key={r.label} className={tdClass}>
                              {r.review?.parsed ? r.review.verdict.replace(/_/g, ' ') : '-'}
                            </td>
                          ))}
                        </tr>
                        <tr>
                          <td className={tdClass}>Defects listed</td>
                          {runs.map((r) => (
                            <td key={r.label} className={tdClass}>
                              {r.review?.parsed ? r.review.issues.length : '-'}
                            </td>
                          ))}
                        </tr>
                        <tr>
                          <td className={tdClass}>Generation cost</td>
                          {runs.map((r) => (
                            <td key={r.label} className={tdClass}>
                              {r.run ? usd(r.run.costUsd) : '-'}
                            </td>
                          ))}
                        </tr>
                        <tr>
                          <td className={tdClass}>Runtime</td>
                          {runs.map((r) => (
                            <td key={r.label} className={tdClass}>
                              {r.run ? `${r.run.latencyMs.toLocaleString()} ms` : '-'}
                            </td>
                          ))}
                        </tr>
                      </tbody>
                    </table>
                  </div>
                ) : null}

                {completed.length > 0 && canEdit ? (
                  <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                    <p className="text-xs font-medium text-admin-fg-default">Combined output (optional)</p>
                    <p className="text-xs text-admin-fg-muted">
                      Write or paste the output you want to keep, for example taking the best parts of each. It is not reviewed yet: saving it creates a NEW draft asset.
                    </p>
                    <textarea dir="auto" className={fieldClass} rows={6} value={combined} onChange={(e) => setCombined(e.target.value)} />
                    <SaveDraftBox skill={compareSkill} outputType={compareOutputType} text={combined} sourceIds={compareSourceIds} combined />
                  </div>
                ) : null}
              </div>
            ) : null}
          </CardContent>
        </Card>
      ) : null}

      {mode === 'smart' ? (
        <Card>
          <CardHeader>
            <CardTitle>Smart mode</CardTitle>
            <CardDescription>
              Rules choose the first route from the task&apos;s size, constraints, output type and reasoning keywords, using the three profiles on the Tunables page. This is rules-based
              routing only: benchmark-driven routing is not available until representative evaluation data exists.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3 text-sm">
            <div className="flex flex-wrap gap-2">
              {cat.smartProfiles.map((p) => (
                <Badge key={p.tier} variant={p.configured ? 'info' : 'muted'}>
                  {p.tier}: {p.configured ? `${p.provider} / ${p.model}${p.effort ? ` (${p.effort})` : ''}` : 'not configured'}
                </Badge>
              ))}
            </div>
            <div className="flex flex-wrap gap-2">
              <Button variant="outline" size="sm" disabled={busy || !form.prompt.trim()} onClick={() => void previewRoute()}>
                Preview the route
              </Button>
              <Button size="sm" disabled={busy || !canEdit || !form.prompt.trim()} onClick={() => void runSmart()}>
                {busy ? 'Running...' : 'Run with the chosen route'}
              </Button>
            </div>
            {route ? (
              <div className="space-y-1 rounded-admin-lg border border-admin-border p-3">
                <p className="text-admin-fg-default">
                  Task complexity: <span className="font-semibold">{route.complexity}</span> (score {route.score}). Profile used: {route.profileUsed}.{' '}
                  {route.hasRoute ? (
                    <>
                      Route: {route.provider} / {route.model}
                      {route.effort ? ` (${route.effort})` : ''}.
                    </>
                  ) : (
                    'No route is configured.'
                  )}
                </p>
                <ul className="list-disc pl-5 text-xs text-admin-fg-muted">
                  {route.reasons.map((reason) => (
                    <li key={reason}>{reason}</li>
                  ))}
                </ul>
                <p className="text-xs text-admin-fg-muted">{route.notice}</p>
              </div>
            ) : null}
            {smartRun ? <RunCard run={smartRun} canEdit={canEdit} /> : null}
          </CardContent>
        </Card>
      ) : null}

      {estimate ? (
        <Card>
          <CardHeader>
            <CardTitle>Estimate</CardTitle>
            <CardDescription>{estimate.label}</CardDescription>
          </CardHeader>
          <CardContent className="text-sm text-admin-fg-default">
            {estimate.estimateUsd === null ? (
              <p>No estimate is possible yet.</p>
            ) : (
              <p>
                About {usd(estimate.estimateUsd)} for {estimate.calls} call{estimate.calls === 1 ? '' : 's'} (average {usd(estimate.averageCostUsd)} over {estimate.sampleSize} recent calls).
                {estimate.remainingTodayUsd !== null
                  ? ` ${usd(estimate.remainingTodayUsd)} is left of today's limit${estimate.exceedsRemaining ? ': this would pass it.' : '.'}`
                  : ' There is no daily limit set.'}
              </p>
            )}
          </CardContent>
        </Card>
      ) : null}

      <Card>
        <CardHeader>
          <CardTitle>Batch estimate</CardTitle>
          <CardDescription>A planning figure for a larger batch: the number of calls times the average cost of recent successful generation calls. It reads the ledger and calls no provider.</CardDescription>
        </CardHeader>
        <CardContent className="flex flex-wrap items-end gap-2">
          <label className="text-xs font-medium text-admin-fg-muted">
            Number of calls
            <input className={`${fieldClass} mt-1 w-32`} inputMode="numeric" value={estimateCount} onChange={(e) => setEstimateCount(e.target.value)} />
          </label>
          <Button
            variant="outline"
            size="sm"
            disabled={busy || !/^\d+$/.test(estimateCount) || Number(estimateCount) < 1}
            onClick={() => void runEstimate('generation', manual.provider, manual.model, Number(estimateCount))}
          >
            Estimate
          </Button>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Candidate-data approvals</CardTitle>
          <CardDescription>
            Approval to use anonymised candidate material is bound to one exact input, needs a Super Admin and expires. The request holds a fingerprint and the consent basis, never the text.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          {approvals.error ? <Notice tone="error">{approvals.error}</Notice> : null}
          {isSuperAdmin ? (
            <label className="block text-xs font-medium text-admin-fg-muted">
              Reason for the decision (5 to 1000 characters)
              <input className={`${fieldClass} mt-1`} value={decisionReason} maxLength={1000} onChange={(e) => setDecisionReason(e.target.value)} />
            </label>
          ) : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Requested</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass}>Found kinds</th>
                  <th className={thClass}>Basis</th>
                  <th className={thClass}>Valid until</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(approvals.data?.items ?? []).map((a) => (
                  <tr key={a.id}>
                    <td className={tdClass}>
                      {formatTime(a.requestedAt)}
                      <span className="block text-xs text-admin-fg-muted">{a.requestedByName}</span>
                    </td>
                    <td className={tdClass}>
                      <Badge variant={a.status === 'approved' && !a.expired ? 'success' : a.status === 'rejected' || a.expired ? 'danger' : 'warning'}>{a.expired ? 'expired' : a.status}</Badge>
                      {a.selfApproved ? <span className="block text-xs text-admin-fg-muted">self-approved</span> : null}
                    </td>
                    <td className={tdClass}>{a.kinds.length > 0 ? a.kinds.join(', ').replace(/_/g, ' ') : 'declared only'}</td>
                    <td className={tdClass}>
                      <span className="text-xs">{a.description}</span>
                      <span className="block text-xs text-admin-fg-muted">{a.consentBasis}</span>
                    </td>
                    <td className={tdClass}>{formatTime(a.validUntil)}</td>
                    <td className={tdClass}>
                      {isSuperAdmin && a.status === 'requested' ? (
                        <div className="flex gap-1">
                          <Button size="sm" disabled={busy || decisionReason.trim().length < 5} onClick={() => void decide(a.id, 'approved')}>
                            Approve
                          </Button>
                          <Button variant="destructive" size="sm" disabled={busy || decisionReason.trim().length < 5} onClick={() => void decide(a.id, 'rejected')}>
                            Reject
                          </Button>
                        </div>
                      ) : null}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!approvals.loading && (approvals.data?.items.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No approval requests.</p> : null}
          </div>
        </CardContent>
      </Card>
    </div>
  );
}
