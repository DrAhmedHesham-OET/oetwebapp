'use client';

import { useState } from 'react';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, withSpendConfirmation, type AccJobDetail } from '@/lib/api/ai-command-centre';
import { speakingApi, type SpGenerateInput, type SpGenerateNowResult, type SpReadiness, type SpResolvedRequest } from '@/lib/api/aicc-speaking';
import GenerationProgress from './generation-progress';
import { Notice, errorText, fieldClass, useAccData, usd } from './shared';
import { CARD_TYPES, PROFESSIONS, toLines } from './speaking-shared';
import { Field, newKey } from './writing-ui';

interface Props {
  readiness: SpReadiness | null;
  /** Opens the new scenario in the studio's workbench. */
  onOpenAsset: (assetId: string) => void;
  /** Called after a scenario was opened, so the list can reload. */
  onDone: () => void;
  /** Called when a generation was refused (nothing was created), so the studio can refresh the readiness checklist it shows at the top. */
  onRefused?: () => void;
}

const SAMPLE_IDEA = 'Medicine, outpatient clinic. An anxious patient with shortness of breath is reluctant to undergo investigations.';
const MIN_IDEA_CHARS = 10;
const OTHER = '__other__';
const STAGES: Record<string, string> = { 'sp.scenario': 'Writing the candidate card, role-player card, internal persona, facts and response rules' };

/** What the platform chose for the fields left on Auto, and why. */
function ResolvedNote({ resolved }: { resolved: SpResolvedRequest }) {
  return (
    <div className="space-y-1 rounded-admin-lg border border-admin-border p-3 text-sm">
      <p>
        Profession: <strong>{resolved.profession}</strong>. Card type: <strong>{resolved.cardTypeLabel}</strong>
        {resolved.cardTypeAuto ? ' (chosen automatically)' : ''}.
        {resolved.setting ? (
          <>
            {' '}
            Setting: <strong>{resolved.setting}</strong>
            {resolved.settingAuto ? ' (chosen automatically)' : ''}.
          </>
        ) : null}
      </p>
      {resolved.reasons.length > 0 ? <p className="text-xs text-admin-fg-muted">Because: {resolved.reasons.join('; ')}.</p> : null}
    </div>
  );
}

/** Patient idea to exam-style cards (owner brief 17 Nov 2026, section 03). One short description and ONE button: the platform creates the job, runs it, retries
 *  behind the scenes and follows it to a draft scenario with the Candidate Card, the Interlocutor Card, the patient persona, the facts that may be disclosed and the
 *  conditional response rules. Everything else is optional and collapsed. The draft still has to pass validation, independent review, a card test and approval. */
export default function SpeakingGenerateCard({ readiness, onOpenAsset, onDone, onRefused }: Props) {
  const serverProfessions = readiness?.professions ?? [];
  const professions = serverProfessions.length > 0 ? serverProfessions : PROFESSIONS;
  const serverCardTypes = readiness?.cardTypes ?? [];
  const cardTypes = serverCardTypes.length > 0 ? serverCardTypes : CARD_TYPES.map((code) => ({ code, label: code.replace(/_/g, ' ') }));
  const settings = readiness?.settingOptions ?? [];
  const max = readiness?.batchMaxScenarios ?? 10;

  const [form, setForm] = useState({
    idea: '', profession: '', cardType: 'auto', setting: 'auto', settingOther: '',
    difficulty: 'core', persona: '', challenge: '', objectives: '', clinicalCore: '', title: '', count: '1', spendCapUsd: '', secondApproval: false,
    batch: false,
  });
  // Batch processing is offered only while the Command Centre has it switched on; a failed check simply hides the option.
  const batchStatus = useAccData(() => aiCommandCentreApi.batchStatus(), 'batch-status');
  const batchOn = batchStatus.data?.enabled === true;
  // Any change to the form starts a new batch key; the same key always names the same jobs, so a repeated click or a retry never queues a second paid generation.
  const [batchKey, setBatchKey] = useState(() => newKey());
  const [showAdvanced, setShowAdvanced] = useState(false);
  const [busy, setBusy] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);
  const [result, setResult] = useState<SpGenerateNowResult | null>(null);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);

  function set<K extends keyof typeof form>(key: K, value: (typeof form)[K]) {
    setForm((cur) => ({ ...cur, [key]: value }));
    setBatchKey(newKey());
  }

  const ideaOk = form.idea.trim().length >= MIN_IDEA_CHARS;
  const cap = form.spendCapUsd.trim() === '' ? undefined : Number(form.spendCapUsd);
  const capInvalid = cap !== undefined && (Number.isNaN(cap) || cap < 0);
  const count = Math.max(1, Math.min(max, Number.parseInt(form.count, 10) || 1));
  // The server's own estimate of one scenario, shown before the button is pressed. The server checks it again and asks before a large spend.
  const perScenario = readiness?.estimatedCostPerScenarioUsd;

  async function generate() {
    setBusy(true);
    setMessage(null);
    setRefusal(null);
    setResult(null);
    try {
      const settingValue = form.setting === 'auto' ? undefined : form.setting === OTHER ? form.settingOther.trim() || undefined : form.setting;
      const input: SpGenerateInput = {
        profession: form.profession || undefined,
        cardType: form.cardType,
        idea: form.idea.trim(),
        setting: settingValue,
        difficulty: form.difficulty,
        clinicalCore: form.clinicalCore.trim() || undefined,
        objectives: toLines(form.objectives),
        persona: form.persona.trim() || undefined,
        challenge: form.challenge.trim() || undefined,
        title: form.title.trim() || undefined,
        count,
        spendCapUsd: cap,
        requiresSecondApproval: form.secondApproval,
        batchKey,
        batch: batchOn && form.batch ? true : undefined,
      };
      // Above the confirmation limit the server creates nothing and asks first; a yes sends the same request again with the answer.
      const started = await withSpendConfirmation((confirmSpend) => speakingApi.generateNow({ ...input, confirmSpend }));
      if (!started) {
        setMessage({ tone: 'info', text: 'Nothing was started and nothing was charged.' });
        return;
      }
      setResult(started);
      setBatchKey(newKey());
    } catch (e) {
      // A refusal means nothing was created: the reason below and the readiness checklist at the top say exactly what to switch on.
      setRefusal(errorText(e));
      onRefused?.();
    } finally {
      setBusy(false);
    }
  }

  async function openFinished(detail: AccJobDetail) {
    const versionId = detail.job.resultAssetVersionId;
    if (!versionId) return;
    setMessage(null);
    try {
      const stored = await aiCommandCentreApi.version(versionId);
      onOpenAsset(stored.version.assetId);
      onDone();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    }
  }

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Generate Candidate and Role-player cards</CardTitle>
          <CardDescription>
            Describe the patient problem in a sentence or two. You get a paired Candidate Card and Role-player Card, the internal AI persona, the facts that may be disclosed and the conditional
            response rules, as a draft. Nothing is approved or published automatically, and no candidate credit is used.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          <Field label="Describe the patient problem" hint="For example the profession, where it takes place and what makes the patient difficult. One or two sentences are enough.">
            <textarea className={fieldClass} rows={3} required maxLength={1000} value={form.idea} placeholder={SAMPLE_IDEA} onChange={(e) => set('idea', e.target.value)} />
          </Field>
          <Button type="button" size="sm" variant="ghost" className="min-h-11" onClick={() => set('idea', SAMPLE_IDEA)}>
            Use this example
          </Button>
          <div className="grid gap-3 md:grid-cols-3">
            <Field label="Profession">
              <select className={fieldClass} value={form.profession} onChange={(e) => set('profession', e.target.value)}>
                <option value="">Auto (from your description, otherwise {professions[0]})</option>
                {professions.map((p) => (
                  <option key={p} value={p}>
                    {p}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Card type" hint="Auto picks the type that fits your description.">
              <select className={fieldClass} value={form.cardType} onChange={(e) => set('cardType', e.target.value)}>
                <option value="auto">Auto (suggested from your description)</option>
                {cardTypes.map((c) => (
                  <option key={c.code} value={c.code}>
                    {c.label}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Setting - where the role-play takes place" hint="For example a GP practice, an emergency department or a hospital ward. Optional.">
              <select className={fieldClass} value={form.setting} onChange={(e) => set('setting', e.target.value)}>
                <option value="auto">Auto</option>
                {settings.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
                <option value={OTHER}>Other...</option>
              </select>
            </Field>
          </div>
          {form.setting === OTHER ? (
            <Field label="Other setting" className="block max-w-md">
              <input className={fieldClass} maxLength={256} value={form.settingOther} onChange={(e) => set('settingOther', e.target.value)} />
            </Field>
          ) : null}

          <Button type="button" size="sm" variant="outline" className="min-h-11" aria-expanded={showAdvanced} onClick={() => setShowAdvanced((v) => !v)}>
            {showAdvanced ? 'Hide advanced options' : 'Advanced options'}
          </Button>
          {showAdvanced ? (
            <div className="space-y-3 rounded-admin-lg border border-admin-border p-3">
              <div className="grid gap-3 md:grid-cols-4">
                <Field label="Difficulty">
                  <select className={fieldClass} value={form.difficulty} onChange={(e) => set('difficulty', e.target.value)}>
                    {['core', 'extension', 'exam'].map((d) => (
                      <option key={d} value={d}>
                        {d}
                      </option>
                    ))}
                  </select>
                </Field>
                <Field label={`How many (1 to ${max})`}>
                  <input className={fieldClass} type="number" min={1} max={max} value={form.count} onChange={(e) => set('count', e.target.value)} />
                </Field>
                <Field label="Title (only when making one)">
                  <input className={fieldClass} maxLength={256} value={form.title} onChange={(e) => set('title', e.target.value)} />
                </Field>
                <Field label="Spend cap per scenario (USD, empty = the default)">
                  <input className={fieldClass} inputMode="decimal" value={form.spendCapUsd} aria-invalid={capInvalid} onChange={(e) => set('spendCapUsd', e.target.value)} />
                </Field>
              </div>
              <div className="grid gap-3 md:grid-cols-2">
                <Field label="Patient or relative persona">
                  <textarea className={fieldClass} rows={2} maxLength={1000} value={form.persona} onChange={(e) => set('persona', e.target.value)} />
                </Field>
                <Field label="Communication challenge">
                  <textarea className={fieldClass} rows={2} maxLength={1000} value={form.challenge} onChange={(e) => set('challenge', e.target.value)} />
                </Field>
                <Field label="Objectives (one per line)">
                  <textarea className={fieldClass} rows={3} value={form.objectives} onChange={(e) => set('objectives', e.target.value)} />
                </Field>
                <Field label="Clinical core (the clinical picture)">
                  <textarea className={fieldClass} rows={3} maxLength={6000} value={form.clinicalCore} onChange={(e) => set('clinicalCore', e.target.value)} />
                </Field>
              </div>
              <label className="flex items-center gap-2 text-xs text-admin-fg-muted">
                <input type="checkbox" checked={form.secondApproval} onChange={(e) => set('secondApproval', e.target.checked)} />
                Needs two different Super Admin approvals
              </label>
            </div>
          ) : null}
          {capInvalid ? <Notice tone="error">The spend cap must be a number that is not negative. It is set under Advanced options.</Notice> : null}
          {batchOn ? (
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={form.batch} onChange={(e) => set('batch', e.target.checked)} />
              Run as batch (about half price, up to {batchStatus.data?.maxWaitHours ?? 24} h; the estimate shows the normal price, the cost ledger records the batch price charged)
            </label>
          ) : null}

          <div className="flex flex-wrap items-center gap-2">
            <Button className="min-h-11" disabled={busy || !ideaOk || capInvalid} loading={busy} onClick={() => void generate()}>
              Generate Candidate and Role-player cards
            </Button>
            {!ideaOk ? <span className="text-xs text-admin-fg-muted">Describe the patient problem first (at least {MIN_IDEA_CHARS} characters).</span> : null}
          </div>
          {perScenario !== undefined ? (
            <p className="text-xs text-admin-fg-muted">
              Estimated cost: about {usd(perScenario * count)}
              {count > 1 ? ` (${count} scenarios at about ${usd(perScenario)} each)` : ''}. {readiness?.estimateBasis ?? ''} An estimate, not a quote: the actual cost of each step is shown
              when it finishes.
            </p>
          ) : null}
        </CardContent>
      </Card>

      {refusal ? (
        <Notice tone="error">
          {refusal} See the Readiness checklist at the top of this tab for what to switch on.
        </Notice>
      ) : null}

      {result ? (
        <Card>
          <CardHeader>
            <CardTitle>{result.items.length === 1 ? 'Your cards are being written' : `${result.items.length} scenarios are being written`}</CardTitle>
            <CardDescription>
              Next: review, assign a live voice, run the spoken test, approve, then publish to mocks and the Live Virtual Patient from the Publish tab.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3">
            <ResolvedNote resolved={result.resolved} />
            {result.items.map((j, i) => (
              <GenerationProgress
                key={j.job.id}
                initial={j}
                stageLabels={STAGES}
                heading={result.items.length === 1 ? 'Progress' : `Scenario ${i + 1} of ${result.items.length}`}
                readyText="Candidate card, role-player card, internal persona, facts that may be disclosed and conditional response rules are ready."
                openLabel="Open the scenario"
                onOpen={(d) => void openFinished(d)}
              />
            ))}
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
