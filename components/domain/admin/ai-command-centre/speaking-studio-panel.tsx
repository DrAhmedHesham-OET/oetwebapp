'use client';

import { useState } from 'react';
import Link from 'next/link';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccAssetDetail } from '@/lib/api/ai-command-centre';
import { speakingApi, voiceApi, type SpAnalysis, type SpExposureReport, type SpGenerateInput, type SpReadiness } from '@/lib/api/aicc-speaking';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit, useIsSuperAdmin, usd } from './shared';
import SpeakingAnalysisView from './speaking-analysis';
import SpeakingCardTest from './speaking-card-test';
import SpeakingLiveTest from './speaking-live-test';
import SpeakingPublish from './speaking-publish';
import SpeakingScenarioEditor, { BLANK_SCENARIO } from './speaking-scenario-editor';
import { CARD_TYPES, PROFESSIONS, toLines } from './speaking-shared';
import SpeakingSimulationsView from './speaking-simulations';
import SpeakingVariants from './speaking-variants';

type Tab = 'cards' | 'edit' | 'simulations' | 'variants' | 'test' | 'publish';

const TABS: Array<{ id: Tab; label: string }> = [
  { id: 'cards', label: 'Cards and checks' },
  { id: 'edit', label: 'Edit' },
  { id: 'simulations', label: 'Simulations' },
  { id: 'variants', label: 'Persona variants' },
  { id: 'test', label: 'Test this card' },
  { id: 'publish', label: 'Publish' },
];

function ReadinessCard({ r }: { r: SpReadiness }) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>Speaking Factory readiness</CardTitle>
        <CardDescription>
          Nothing paid runs until you switch it on. Generation, simulations, persona variants and card tests need the paid-generation switch; reviews need the review switch; both need an
          allowed provider and stay inside the daily dollar limit. The live Virtual Patient is never changed from here: it keeps its own providers, prompts and voices.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-2 text-sm">
        <div className="flex flex-wrap gap-2">
          <Badge variant={r.generationEnabled ? 'success' : 'warning'}>{r.generationEnabled ? 'paid generation ON' : 'paid generation OFF'}</Badge>
          <Badge variant={r.reviewEnabled ? 'success' : 'warning'}>{r.reviewEnabled ? 'model reviews ON' : 'model reviews OFF'}</Badge>
          <Badge variant={r.allowedProviders.length > 0 ? 'info' : 'warning'}>providers: {r.allowedProviders.length > 0 ? r.allowedProviders.join(', ') : 'none allowed yet'}</Badge>
          <Badge variant="muted">
            today {usd(r.spentTodayUsd)} of {r.dailyCapUsd > 0 ? usd(r.dailyCapUsd) : 'no limit'}
          </Badge>
          <Badge variant={r.agentActivation === 'active' ? 'success' : 'warning'}>Speaking Factory {r.agentActivation.toUpperCase()}</Badge>
        </div>
        {r.agentActivation !== 'active' ? (
          <p className="text-xs text-admin-fg-muted">
            Jobs need an active agent. A Super Admin activates the Speaking Factory on the Agents tab once its dependencies are met
            {r.agentMissingDependencies.length > 0 ? `: ${r.agentMissingDependencies.join('; ')}` : ''}. Editing, validating, the deterministic checks and the Voice Studio work now.
          </p>
        ) : null}
        <p className="text-xs text-admin-fg-muted">
          One simulation round is about {r.simulationCallsPerRun} paid calls ({r.simulationTurns} turns for each of four simulated candidates, plus a judge call each). A text card test allows up to{' '}
          {r.cardTestMaxTurns} turns. Change these on the{' '}
          <Link className="underline" href={r.tunablesPage}>
            Tunables page
          </Link>
          .
        </p>
      </CardContent>
    </Card>
  );
}

function GenerateCard({ r, onDone }: { r: SpReadiness | null; onDone: () => void }) {
  const [form, setForm] = useState({
    profession: 'Medicine',
    cardType: 'first_visit',
    topic: '',
    setting: '',
    difficulty: 'core',
    clinicalCore: '',
    objectives: '',
    persona: '',
    challenge: '',
    title: '',
    count: '1',
    spendCapUsd: '',
    secondApproval: false,
  });
  const [busy, setBusy] = useState(false);
  const [outcome, setOutcome] = useState<Array<{ id: string; status: string; error: string | null }>>([]);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const max = r?.batchMaxScenarios ?? 10;

  function set<K extends keyof typeof form>(key: K, value: (typeof form)[K]) {
    setForm((cur) => ({ ...cur, [key]: value }));
  }

  async function submit() {
    setBusy(true);
    setMessage(null);
    setOutcome([]);
    try {
      const input: SpGenerateInput = {
        profession: form.profession,
        cardType: form.cardType,
        topic: form.topic || undefined,
        setting: form.setting || undefined,
        difficulty: form.difficulty,
        clinicalCore: form.clinicalCore || undefined,
        objectives: toLines(form.objectives),
        persona: form.persona || undefined,
        challenge: form.challenge || undefined,
        title: form.title || undefined,
        count: Math.max(1, Math.min(max, Number.parseInt(form.count, 10) || 1)),
        spendCapUsd: form.spendCapUsd ? Number(form.spendCapUsd) : undefined,
        requiresSecondApproval: form.secondApproval,
      };
      const queued = await speakingApi.generate(input);
      // One scenario per job, run one after the other: a failed one can be resumed from the Jobs tab and never blocks the rest.
      const results: Array<{ id: string; status: string; error: string | null }> = [];
      for (const job of queued.items) {
        try {
          const done = await aiCommandCentreApi.runJob(job.id);
          results.push({ id: job.id, status: done.job.status, error: done.job.errorMessage });
        } catch (e) {
          results.push({ id: job.id, status: 'failed', error: errorText(e) });
        }

        setOutcome([...results]);
      }

      const ok = results.filter((x) => x.status === 'completed').length;
      setMessage({ tone: ok === results.length ? 'ok' : 'error', text: `${ok} of ${results.length} scenario(s) were generated as draft assets.` });
      onDone();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Generate scenarios</CardTitle>
        <CardDescription>
          Each scenario is its own job with its own spend cap. Parameters are treated as data. The result is a draft that must pass validation, independent review, simulation, a card test and
          your approval before it can be published.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        <div className="grid gap-2 md:grid-cols-4">
          <label className="text-xs font-medium text-admin-fg-muted">
            Profession
            <select className={`${fieldClass} mt-1`} value={form.profession} onChange={(e) => set('profession', e.target.value)}>
              {PROFESSIONS.map((p) => (
                <option key={p} value={p}>
                  {p}
                </option>
              ))}
            </select>
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Card type
            <input className={`${fieldClass} mt-1`} list="sp-gen-card-types" value={form.cardType} onChange={(e) => set('cardType', e.target.value)} />
            <datalist id="sp-gen-card-types">
              {CARD_TYPES.map((c) => (
                <option key={c} value={c} />
              ))}
            </datalist>
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Difficulty
            <select className={`${fieldClass} mt-1`} value={form.difficulty} onChange={(e) => set('difficulty', e.target.value)}>
              {['core', 'extension', 'exam'].map((d) => (
                <option key={d} value={d}>
                  {d}
                </option>
              ))}
            </select>
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            How many (1 to {max})
            <input className={`${fieldClass} mt-1`} type="number" min={1} max={max} value={form.count} onChange={(e) => set('count', e.target.value)} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Topic
            <input className={`${fieldClass} mt-1`} value={form.topic} maxLength={256} onChange={(e) => set('topic', e.target.value)} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Setting
            <input className={`${fieldClass} mt-1`} value={form.setting} maxLength={256} onChange={(e) => set('setting', e.target.value)} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Title (only when making one)
            <input className={`${fieldClass} mt-1`} value={form.title} maxLength={256} onChange={(e) => set('title', e.target.value)} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Spend cap per scenario (USD, 0 = the default)
            <input className={`${fieldClass} mt-1`} inputMode="decimal" value={form.spendCapUsd} onChange={(e) => set('spendCapUsd', e.target.value)} />
          </label>
        </div>
        <div className="grid gap-2 md:grid-cols-2">
          <label className="text-xs font-medium text-admin-fg-muted">
            Clinical core (the clinical picture)
            <textarea className={`${fieldClass} mt-1`} rows={3} maxLength={6000} value={form.clinicalCore} onChange={(e) => set('clinicalCore', e.target.value)} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Objectives (one per line)
            <textarea className={`${fieldClass} mt-1`} rows={3} value={form.objectives} onChange={(e) => set('objectives', e.target.value)} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Patient or relative persona
            <textarea className={`${fieldClass} mt-1`} rows={2} maxLength={1000} value={form.persona} onChange={(e) => set('persona', e.target.value)} />
          </label>
          <label className="text-xs font-medium text-admin-fg-muted">
            Communication challenge
            <textarea className={`${fieldClass} mt-1`} rows={2} maxLength={1000} value={form.challenge} onChange={(e) => set('challenge', e.target.value)} />
          </label>
        </div>
        <label className="flex items-center gap-2 text-xs text-admin-fg-muted">
          <input type="checkbox" checked={form.secondApproval} onChange={(e) => set('secondApproval', e.target.checked)} />
          Needs two different Super Admin approvals
        </label>
        <Button disabled={busy || form.cardType.trim().length === 0} onClick={() => void submit()}>
          {busy ? 'Generating...' : 'Queue and run'}
        </Button>
        {outcome.length > 0 ? (
          <ul className="space-y-1 text-xs">
            {outcome.map((o) => (
              <li key={o.id}>
                <code>{o.id.slice(0, 8)}</code> <StatusBadge status={o.status} /> {o.error ?? ''}
              </li>
            ))}
          </ul>
        ) : null}
      </CardContent>
    </Card>
  );
}

function VoiceAssign({ versionId, status, canEdit, onAssigned }: { versionId: string; status: string; canEdit: boolean; onAssigned: (versionId: string) => void }) {
  const presets = useAccData(() => voiceApi.presets(), 'presets');
  const check = useAccData(() => speakingApi.voiceCheck(versionId), versionId);
  const [pick, setPick] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const active = (presets.data?.items ?? []).filter((d) => d.status === 'active');
  const c = check.data;

  async function assign() {
    setBusy(true);
    setMessage(null);
    try {
      const version = await speakingApi.assignVoice(versionId, pick);
      setMessage({ tone: 'ok', text: `Saved as version ${version.versionNumber} with the voice preset. It is a new draft: validate and review it again.` });
      onAssigned(version.id);
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-2 rounded-admin-lg border border-admin-border p-3 text-sm">
      <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Voice preset</p>
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      {c ? (
        <p className="text-xs text-admin-fg-muted">
          {c.hasPreset ? `Assigned: ${c.presetName ?? c.presetId}. ` : 'No preset is assigned. '}
          {c.reason} The live patient voice is chosen by the live runtime from the patient&apos;s gender and age ({c.liveGender}, {c.liveAgeBand}: OpenAI {c.liveOpenAi}, Gemini {c.liveGemini}); nothing
          is changed live. {c.explanation}
        </p>
      ) : null}
      {canEdit ? (
        <div className="flex flex-wrap items-end gap-2">
          <select aria-label="Voice preset" className={`${fieldClass} w-auto`} value={pick} onChange={(e) => setPick(e.target.value)}>
            <option value="">Choose a preset</option>
            {active.map((d) => (
              <option key={d.id} value={d.id}>
                {d.body.name} ({d.body.gender}, {d.body.ageFrom} to {d.body.ageTo}
                {d.body.elevenLabsVoiceId ? ', ElevenLabs voice' : ', live voices'})
              </option>
            ))}
          </select>
          <Button size="sm" variant="outline" disabled={busy || !pick || status === 'published'} onClick={() => void assign()}>
            Assign as a new version
          </Button>
        </div>
      ) : null}
      {active.length === 0 && !presets.loading ? <p className="text-xs text-admin-fg-muted">Create a preset on the Voice Studio tab first.</p> : null}
    </div>
  );
}

function Workbench({ assetId, readiness, onOpenAsset }: { assetId: string; readiness: SpReadiness | null; onOpenAsset: (assetId: string) => void }) {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const detail = useAccData<AccAssetDetail | null>(() => aiCommandCentreApi.asset(assetId), assetId);
  const [pickedVersion, setPickedVersion] = useState<string | null>(null);
  const [tab, setTab] = useState<Tab>('cards');
  const [profile, setProfile] = useState<'light' | 'standard' | 'deep'>('standard');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  const versions = detail.data?.versions ?? [];
  const current = pickedVersion ?? detail.data?.asset.currentVersionId ?? versions[0]?.id ?? null;
  const ver = versions.find((v) => v.id === current) ?? null;
  const analysis = useAccData<{ id: string; a: SpAnalysis } | null>(async () => (current ? { id: current, a: await speakingApi.analysis(current) } : null), `an:${current ?? 'none'}`);
  const content = useAccData(async () => (current ? { id: current, c: await aiCommandCentreApi.version(current) } : null), `ct:${current ?? 'none'}`);
  const shownAnalysis = analysis.data && analysis.data.id === current ? analysis.data.a : null;
  const shownContent = content.data && content.data.id === current ? content.data.c : null;

  async function act(fn: () => Promise<string>) {
    setBusy(true);
    setMessage(null);
    try {
      setMessage({ tone: 'ok', text: await fn() });
      detail.reload();
      analysis.reload();
      content.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-3">
      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}
      {detail.data ? (
        <Card>
          <CardHeader>
            <CardTitle>{detail.data.asset.title}</CardTitle>
            <CardDescription>
              {detail.data.asset.profession ?? 'no profession'} / {detail.data.asset.topic ?? 'no topic'} / {detail.data.asset.difficulty ?? 'no difficulty'}
              {detail.data.asset.requiresSecondApproval ? ' / needs two different Super Admin approvals' : ''}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3 text-sm">
            {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
            <div className="flex flex-wrap items-center gap-2">
              <label className="text-xs font-medium text-admin-fg-muted">
                Version{' '}
                <select
                  className={`${fieldClass} w-auto`}
                  value={current ?? ''}
                  onChange={(e) => setPickedVersion(e.target.value)}
                  aria-label="Version"
                >
                  {versions.map((v) => (
                    <option key={v.id} value={v.id}>
                      v{v.versionNumber} ({v.status.replace(/_/g, ' ')}) {formatTime(v.createdAt)}
                    </option>
                  ))}
                </select>
              </label>
              {ver ? <StatusBadge status={ver.status} /> : null}
              {ver && canEdit && ver.status === 'draft' ? (
                <Button
                  size="sm"
                  disabled={busy}
                  onClick={() =>
                    void act(async () => {
                      const o = await aiCommandCentreApi.validate(ver.id);
                      return `Validated: the version is now ${o.status.replace(/_/g, ' ')} (${o.issues} issue(s)).`;
                    })
                  }
                >
                  Validate
                </Button>
              ) : null}
              {ver && ver.status === 'code_validated' ? (
                <>
                  <select aria-label="Review profile" className={`${fieldClass} w-auto`} value={profile} onChange={(e) => setProfile(e.target.value as 'light' | 'standard' | 'deep')}>
                    <option value="light">Light: two reviewers, no simulation</option>
                    <option value="standard">Standard: three reviewers, two providers, four simulations</option>
                    <option value="deep">Deep: five reviewers, two providers, four simulations</option>
                  </select>
                  <Button
                    size="sm"
                    disabled={busy || readiness?.reviewEnabled === false || (profile !== 'light' && readiness?.generationEnabled === false)}
                    onClick={() =>
                      void act(async () => {
                        await aiCommandCentreApi.startReview(ver.id, profile);
                        return 'Review queued. The ai-worker runs it; open the Review Centre tab to follow it.';
                      })
                    }
                  >
                    Start review
                  </Button>
                </>
              ) : null}
            </div>
            {ver && ver.status === 'code_validated' && profile !== 'light' && readiness?.generationEnabled === false ? (
              <p className="text-xs text-admin-fg-muted">A Standard or Deep review includes the simulations, which are paid generation calls: switch paid generation on first, or use the Light profile.</p>
            ) : null}
            <div role="tablist" aria-label="Scenario sections" className="flex flex-wrap gap-1 border-b border-admin-border pb-2">
              {TABS.map((t) => (
                <Button key={t.id} role="tab" aria-selected={tab === t.id} size="sm" variant={tab === t.id ? 'primary' : 'outline'} onClick={() => setTab(t.id)}>
                  {t.label}
                </Button>
              ))}
            </div>
          </CardContent>
        </Card>
      ) : null}

      {current && ver ? (
        <>
          {tab === 'cards' ? (
            <Card>
              <CardHeader>
                <CardTitle>Paired cards, coverage and checks</CardTitle>
                <CardDescription>Both cards are rendered from this one version. Findings from the independent reviewers appear in the Review Centre tab.</CardDescription>
              </CardHeader>
              <CardContent className="space-y-4">
                {analysis.error ? <Notice tone="error">{analysis.error}</Notice> : null}
                {shownAnalysis ? <SpeakingAnalysisView analysis={shownAnalysis} /> : analysis.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
                <VoiceAssign key={current} versionId={current} status={ver.status} canEdit={canEdit} onAssigned={(v) => { setPickedVersion(v); detail.reload(); }} />
              </CardContent>
            </Card>
          ) : null}

          {tab === 'edit' ? (
            content.error ? (
              <Notice tone="error">{content.error}</Notice>
            ) : shownContent ? (
              <SpeakingScenarioEditor
                key={current}
                assetId={assetId}
                initialJson={shownContent.contentJson}
                canEdit={canEdit}
                onSaved={(_a, v) => {
                  if (v) setPickedVersion(v);
                  detail.reload();
                  setTab('cards');
                }}
              />
            ) : (
              <p className="text-sm text-admin-fg-muted">Loading...</p>
            )
          ) : null}

          {tab === 'simulations' ? <SpeakingSimulationsView versionId={current} versions={versions.map((v) => ({ id: v.id, versionNumber: v.versionNumber }))} canEdit={canEdit} /> : null}
          {tab === 'variants' ? <SpeakingVariants versionId={current} canEdit={canEdit} onOpen={onOpenAsset} /> : null}
          {tab === 'test' ? (
            <div className="space-y-4">
              <SpeakingCardTest versionId={current} versionStatus={ver.status} maxTurns={readiness?.cardTestMaxTurns ?? 20} canEdit={canEdit} />
              <SpeakingLiveTest versionId={current} versionStatus={ver.status} canEdit={canEdit} />
            </div>
          ) : null}
          {tab === 'publish' ? <SpeakingPublish assetId={assetId} versionId={current} versionStatus={ver.status} isSuper={isSuper} onChanged={() => detail.reload()} /> : null}
        </>
      ) : null}
    </div>
  );
}

function ExposureCard() {
  const [report, setReport] = useState<SpExposureReport | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function run() {
    setBusy(true);
    setError(null);
    try {
      setReport(await speakingApi.exposureCheck());
    } catch (e) {
      setError(errorText(e));
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Candidate exposure check (AT-S8 evidence)</CardTitle>
        <CardDescription>
          A static check of the compiled learner role-play projection and the live-session contracts: no hidden fact, interlocutor script or persona field may appear on any of them. It writes
          nothing and calls no provider. It does not replace inspecting real network traffic on a live session.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <Button variant="outline" disabled={busy} onClick={() => void run()}>
          Run the exposure check
        </Button>
        {error ? <Notice tone="error">{error}</Notice> : null}
        {report ? (
          <>
            <Badge variant={report.allPass ? 'success' : 'danger'}>{report.allPass ? 'PASS' : 'FAIL'}</Badge>
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Surface</th>
                    <th className={thClass}>Type</th>
                    <th className={thClass}>Result</th>
                    <th className={thClass}>Detail</th>
                  </tr>
                </thead>
                <tbody>
                  {report.rows.map((row, i) => (
                    <tr key={`${row.surface}-${row.typeName}-${i}`}>
                      <td className={tdClass}>{row.surface}</td>
                      <td className={tdClass}>{row.typeName}</td>
                      <td className={tdClass}>
                        <Badge variant={row.pass ? 'success' : 'danger'}>{row.pass ? 'pass' : 'fail'}</Badge>
                      </td>
                      <td className={tdClass}>
                        {row.note}
                        {row.properties.length > 0 ? <span className="block text-xs text-admin-fg-muted">{row.properties.join(', ')}</span> : null}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <ul className="list-disc space-y-1 pl-5 text-xs text-admin-fg-muted">
              {report.pending.map((p, i) => (
                <li key={i}>PENDING: {p}</li>
              ))}
            </ul>
          </>
        ) : null}
      </CardContent>
    </Card>
  );
}

/** Speaking Factory: structured, versioned scenarios that produce both cards and the live patient's script from one record, with deterministic checks,
 *  independent review, four simulated candidates, a text card test, persona variants and publication to the existing Speaking card bank (spec section 07). */
export default function SpeakingStudioPanel() {
  const canEdit = useCanEdit();
  const readiness = useAccData(() => speakingApi.readiness());
  const [status, setStatus] = useState('');
  const list = useAccData(() => aiCommandCentreApi.assets({ skill: 'speaking', status: status || undefined, take: 100 }), status);
  const [assetId, setAssetId] = useState<string | null>(null);
  const [mode, setMode] = useState<'none' | 'new' | 'generate'>('none');

  const scenarios = (list.data?.items ?? []).filter((a) => a.assetType === 'speaking_scenario');
  const r = readiness.data ?? null;

  return (
    <div className="space-y-4">
      {readiness.error ? <Notice tone="error">{readiness.error}</Notice> : null}
      {r ? <ReadinessCard r={r} /> : null}

      <Card>
        <CardHeader>
          <CardTitle>Speaking scenarios</CardTitle>
          <CardDescription>
            Each scenario is one versioned record. Open one to see its paired cards, run checks, simulate, test, vary the persona and publish. Voice presets, the ElevenLabs library and licence
            records are on the Voice Studio tab.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <div className="flex flex-wrap items-center gap-2">
            <input aria-label="Status" placeholder="Status, e.g. in_review" className={`${fieldClass} w-48`} value={status} onChange={(e) => setStatus(e.target.value.trim())} />
            {canEdit ? (
              <>
                <Button size="sm" variant={mode === 'new' ? 'primary' : 'outline'} onClick={() => setMode(mode === 'new' ? 'none' : 'new')}>
                  New scenario
                </Button>
                <Button size="sm" variant={mode === 'generate' ? 'primary' : 'outline'} onClick={() => setMode(mode === 'generate' ? 'none' : 'generate')}>
                  Generate scenarios
                </Button>
              </>
            ) : null}
          </div>
          {list.error ? <Notice tone="error">{list.error}</Notice> : null}
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Title</th>
                  <th className={thClass}>Profession</th>
                  <th className={thClass}>Difficulty</th>
                  <th className={thClass}>Current</th>
                  <th className={thClass}>Live</th>
                  <th className={thClass}>Updated</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {scenarios.map((a) => (
                  <tr key={a.id}>
                    <td className={tdClass}>{a.title}</td>
                    <td className={tdClass}>{a.profession ?? '-'}</td>
                    <td className={tdClass}>{a.difficulty ?? '-'}</td>
                    <td className={tdClass}>
                      v{a.currentVersionNumber ?? '-'} <StatusBadge status={a.currentStatus} />
                    </td>
                    <td className={tdClass}>{a.publishedVersionId ? <Badge variant="success">published</Badge> : <span className="text-admin-fg-muted">-</span>}</td>
                    <td className={tdClass}>{formatTime(a.updatedAt)}</td>
                    <td className={tdClass}>
                      <Button variant="outline" size="sm" onClick={() => { setAssetId(a.id); setMode('none'); }}>
                        Open
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!list.loading && scenarios.length === 0 ? <p className="py-3 text-admin-fg-muted">No Speaking scenario yet. Create one or generate some.</p> : null}
          </div>
        </CardContent>
      </Card>

      {mode === 'generate' && canEdit ? <GenerateCard r={r} onDone={() => list.reload()} /> : null}
      {mode === 'new' && canEdit ? (
        <SpeakingScenarioEditor
          key="new"
          initialJson={JSON.stringify(BLANK_SCENARIO, null, 2)}
          canEdit={canEdit}
          onSaved={(id) => {
            setAssetId(id);
            setMode('none');
            list.reload();
          }}
        />
      ) : null}

      {assetId && mode === 'none' ? <Workbench key={assetId} assetId={assetId} readiness={r} onOpenAsset={(id) => { setAssetId(id); list.reload(); }} /> : null}

      <ExposureCard />
    </div>
  );
}
