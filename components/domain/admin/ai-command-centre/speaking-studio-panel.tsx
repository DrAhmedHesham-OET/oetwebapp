'use client';

import { useEffect, useRef, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi, type AccAssetDetail } from '@/lib/api/ai-command-centre';
import { speakingApi, voiceApi, type SpAnalysis, type SpExposureReport, type SpReadiness } from '@/lib/api/aicc-speaking';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit, useIsSuperAdmin, versionStatusLabel } from './shared';
import { VersionWorkflow, type ReviewProfile } from './asset-action-bar';
import SpeakingAnalysisView from './speaking-analysis';
import SetupChecklist from './setup-checklist';
import SpeakingCardTest from './speaking-card-test';
import SpeakingGenerateCard from './speaking-generate-card';
import SpeakingLiveTest from './speaking-live-test';
import SpeakingLibraryPanel from './speaking-library-panel';
import SpeakingPublish from './speaking-publish';
import SpeakingScenarioEditor, { BLANK_SCENARIO } from './speaking-scenario-editor';
import SpeakingSimulationsView from './speaking-simulations';
import SpeakingVariants from './speaking-variants';
import TeachingPdfButtons from './teaching-pdf-buttons';
import { useAccUrlState } from './url-state';

type Tab = 'cards' | 'edit' | 'simulations' | 'variants' | 'test' | 'publish';

const TABS: Array<{ id: Tab; label: string }> = [
  { id: 'cards', label: 'Cards and checks' },
  { id: 'edit', label: 'Edit' },
  { id: 'simulations', label: 'Simulations' },
  { id: 'variants', label: 'Persona variants' },
  { id: 'test', label: 'Test this card' },
  { id: 'publish', label: 'Publish' },
];

/** A Speaking review adds simulated candidates to the Standard and Deep profiles. */
const SPEAKING_PROFILES = {
  light: 'Light: two reviewers, no simulation',
  standard: 'Standard: three reviewers, two providers, four simulations',
  deep: 'Deep: five reviewers, two providers, four simulations',
} as const;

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

/** Owner reviewed - ready for audio testing (owner request, 10 Dec 2026). Free: no model runs. It unlocks Test this card for this exact version only;
 *  approval and publishing stay separate, and saving an edit makes a new version that needs the mark again. */
function OwnerReviewBox({ versionId, canEdit, state }: { versionId: string; canEdit: boolean; state: { data: { marked: boolean; canMark: boolean; reason: string | null; markedBy: string | null; markedAt: string | null } | null; reload: () => void } }) {
  const [busy, setBusy] = useState(false);
  const [confirm, setConfirm] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  const o = state.data;
  if (!o) return null;
  async function mark() {
    setBusy(true);
    setErr(null);
    try {
      await speakingApi.markOwnerReviewed(versionId);
      setConfirm(false);
      state.reload();
    } catch (e) {
      setErr(errorText(e));
    } finally {
      setBusy(false);
    }
  }
  if (o.marked) {
    return (
      <Notice tone="ok">
        Owner reviewed - ready for audio testing. Marked by {o.markedBy ?? 'an admin'} {o.markedAt ? formatTime(o.markedAt) : ''}. This only unlocks the tests below; approval and publishing are separate, and the AI review is still available.
      </Notice>
    );
  }
  if (!o.canMark) return o.reason ? <p className="text-xs text-admin-fg-muted">Owner review: {o.reason}</p> : null;
  return (
    <div className="space-y-2 rounded-md border border-admin-border p-3 text-sm">
      <p className="font-medium">Owner reviewed - ready for audio testing</p>
      <p className="text-xs text-admin-fg-muted">The free automatic checks passed. If you reviewed this exact card outside the platform you can unlock the tests below without a paid AI review. This does not approve or publish it.</p>
      {err ? <Notice tone="error">{err}</Notice> : null}
      {canEdit ? (
        <div className="flex flex-wrap items-center gap-3">
          <label className="flex items-center gap-2 text-xs">
            <input type="checkbox" checked={confirm} onChange={(e) => setConfirm(e.target.checked)} /> I reviewed this exact version
          </label>
          <Button size="sm" disabled={busy || !confirm} onClick={() => void mark()}>Owner reviewed - ready for audio testing</Button>
        </div>
      ) : null}
    </div>
  );
}

function Workbench({
  assetId,
  readiness,
  scrollKey,
  onOpenAsset,
}: {
  assetId: string;
  readiness: SpReadiness | null;
  /** Changes each time Open is pressed, so the scenario is brought into view even when it was already open. */
  scrollKey: number;
  onOpenAsset: (assetId: string) => void;
}) {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const detail = useAccData<AccAssetDetail | null>(() => aiCommandCentreApi.asset(assetId), assetId);
  // The open version lives in the address (`?version=`), so a refresh or a link opens the same one.
  const url = useAccUrlState();
  const urlVersion = url.get('version');
  const setPickedVersion = (id: string) => url.set({ version: id });
  const [tab, setTab] = useState<Tab>('cards');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  const asset = detail.data && detail.data.asset.id === assetId ? detail.data.asset : null;
  const versions = asset ? (detail.data?.versions ?? []) : [];
  const isScenario = !asset || asset.assetType === 'speaking_scenario';
  // The version in the address, else the scenario's current version, else its newest one.
  const ver = !isScenario ? null : (versions.find((v) => v.id === urlVersion) ?? versions.find((v) => v.id === asset?.currentVersionId) ?? versions[0] ?? null);
  const current = ver?.id ?? null;
  // A version that was just saved is in the address before the reloaded list has it: that is not "missing".
  const versionMissing = Boolean(asset && urlVersion && !detail.loading && !versions.some((v) => v.id === urlVersion));

  const topRef = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    topRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }, [assetId, scrollKey]);
  const analysis = useAccData<{ id: string; a: SpAnalysis } | null>(async () => (current ? { id: current, a: await speakingApi.analysis(current) } : null), `an:${current ?? 'none'}`);
  const content = useAccData(async () => (current ? { id: current, c: await aiCommandCentreApi.version(current) } : null), `ct:${current ?? 'none'}`);
  const ownerReview = useAccData(async () => (current ? await speakingApi.ownerReview(current) : null), `or:${current ?? 'none'}:${ver?.status ?? ''}`);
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
    <div ref={topRef} className="space-y-3">
      {detail.error ? <Notice tone="error">This scenario could not be opened: {detail.error}</Notice> : null}
      {!asset && detail.loading ? <p className="text-sm text-admin-fg-muted">Opening the scenario...</p> : null}
      {asset && !isScenario ? (
        <Notice tone="info">
          This is not a Speaking scenario (it is a {asset.skill} {asset.assetType.replace(/_/g, ' ')}), so it cannot be shown here. Open it on the Library and publishing tab.
        </Notice>
      ) : null}
      {asset && isScenario && versions.length === 0 ? <Notice tone="info">This scenario has no saved version yet, so there is nothing to open.</Notice> : null}
      {versionMissing && ver ? <Notice tone="info">The version in the address was not found on this scenario. Version {ver.versionNumber} is shown instead.</Notice> : null}
      {asset && isScenario ? (
        <Card>
          <CardHeader>
            <CardTitle>{asset.title}</CardTitle>
            <CardDescription>
              {asset.profession ?? 'no profession'} / {asset.topic ?? 'no topic'} / {asset.difficulty ?? 'no difficulty'}
              {asset.requiresSecondApproval ? ' / needs two different Super Admin approvals' : ''}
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
                      v{v.versionNumber} ({versionStatusLabel(v.status)}) {formatTime(v.createdAt)}
                    </option>
                  ))}
                </select>
              </label>
              {ver ? <StatusBadge status={ver.status} kind="version" /> : null}
              {ver && canEdit && ver.status === 'draft' ? (
                <Button
                  size="sm"
                  disabled={busy}
                  onClick={() =>
                    void act(async () => {
                      const o = await aiCommandCentreApi.validate(ver.id);
                      return `Automatic checks finished: the version is now "${versionStatusLabel(o.status)}" (${o.issues} issue(s)).`;
                    })
                  }
                >
                  Run the automatic checks
                </Button>
              ) : null}
            </div>
            {ver ? (
              <VersionWorkflow
                key={ver.id}
                versionId={ver.id}
                refreshKey={ver.status}
                profileLabels={SPEAKING_PROFILES}
                startBlock={(profile: ReviewProfile) =>
                  profile !== 'light' && readiness?.generationEnabled === false
                    ? 'A Standard or Deep review includes the simulations, which are paid generation calls: switch paid generation on first, or use the Light profile.'
                    : null
                }
                publishVia={{ label: 'Open the Publish section', onOpen: () => setTab('publish') }}
                onChanged={() => {
                  detail.reload();
                  analysis.reload();
                  content.reload();
                }}
              />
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
                <CardDescription>Both cards are rendered from this one version. Findings from the independent reviewers are listed in the version workflow above.</CardDescription>
              </CardHeader>
              <CardContent className="space-y-4">
                {analysis.error ? <Notice tone="error">{analysis.error}</Notice> : null}
                {shownAnalysis ? <SpeakingAnalysisView analysis={shownAnalysis} /> : analysis.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
                <TeachingPdfButtons key={`pdf-${current}`} skill="speaking" versionId={current} status={ver.status} />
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
              <OwnerReviewBox versionId={current} canEdit={canEdit} state={ownerReview} />
              <SpeakingCardTest versionId={current} versionStatus={ver.status} ownerReviewed={ownerReview.data?.marked === true} maxTurns={readiness?.cardTestMaxTurns ?? 20} canEdit={canEdit} />
              <SpeakingLiveTest versionId={current} versionStatus={ver.status} ownerReviewed={ownerReview.data?.marked === true} canEdit={canEdit} />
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
  // The server returns Speaking scenarios only, so other Speaking assets can never crowd them out of the list.
  const list = useAccData(() => aiCommandCentreApi.assets({ skill: 'speaking', assetType: 'speaking_scenario', status: status || undefined, take: 100 }), status);
  // The open scenario lives in the address (`?asset=`), so a refresh or a link from another tab opens the same one.
  const url = useAccUrlState();
  const assetId = url.get('asset');
  const [openTick, setOpenTick] = useState(0);
  const setAssetId = (id: string) => {
    url.set({ asset: id, version: null });
    setOpenTick((t) => t + 1);
  };
  const [mode, setMode] = useState<'none' | 'new' | 'generate'>('none');
  // Bumped when a generation is refused, so the checklist at the top reads the fresh state.
  const [checklistKey, setChecklistKey] = useState(0);
  // The generate card is mounted the first time it is opened and then kept (hidden), so the typed description and a running generation survive opening a scenario.
  const [generateOpened, setGenerateOpened] = useState(false);

  const scenarios = list.data?.items ?? [];
  const r = readiness.data ?? null;

  return (
    <div className="space-y-4">
      {readiness.error ? <Notice tone="error">{readiness.error}</Notice> : null}
      <SetupChecklist key={checklistKey} factory="speaking" onChanged={() => readiness.reload()} />
      {r ? (
        <p className="text-xs text-admin-fg-muted">
          One simulation round is about {r.simulationCallsPerRun} paid calls ({r.simulationTurns} turns for each of four simulated candidates, plus a judge call each). A text card test allows up to{' '}
          {r.cardTestMaxTurns} turns. The live Virtual Patient is never changed from here: it keeps its own providers, prompts and voices.
        </p>
      ) : null}

      <SpeakingLibraryPanel />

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
                <Button
                  size="sm"
                  variant={mode === 'generate' ? 'primary' : 'outline'}
                  onClick={() => {
                    if (mode !== 'generate') setGenerateOpened(true);
                    setMode(mode === 'generate' ? 'none' : 'generate');
                  }}
                >
                  Generate cards from an idea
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
                    <td className={tdClass}>{a.profession ?? 'Not set'}</td>
                    <td className={tdClass}>{a.difficulty ?? 'Not set'}</td>
                    <td className={tdClass}>
                      {a.currentVersionNumber != null ? `v${a.currentVersionNumber}` : 'No version'} <StatusBadge status={a.currentStatus} kind="version" />
                    </td>
                    <td className={tdClass}>{a.publishedVersionId ? <Badge variant="success">published</Badge> : <span className="text-admin-fg-muted">Not published</span>}</td>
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

      {generateOpened && canEdit ? (
        <div hidden={mode !== 'generate'}>
          <SpeakingGenerateCard
            readiness={r}
            onOpenAsset={(id) => {
              setAssetId(id);
              setMode('none');
            }}
            onDone={() => list.reload()}
            onRefused={() => setChecklistKey((k) => k + 1)}
          />
        </div>
      ) : null}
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

      {assetId && mode === 'none' ? <Workbench key={assetId} assetId={assetId} readiness={r} scrollKey={openTick} onOpenAsset={(id) => { setAssetId(id); list.reload(); }} /> : null}

      <ExposureCard />
    </div>
  );
}
