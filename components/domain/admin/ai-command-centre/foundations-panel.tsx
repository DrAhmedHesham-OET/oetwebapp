'use client';

import { useState } from 'react';
import { ShieldCheck } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  aiccFoundationsApi,
  type FdLeakSignal,
  type FdReadiness,
  type FdReport,
  type FdRoundTripReport,
  type FdSkillReadiness,
} from '@/lib/api/aicc-knowledge';
import type { AccSelfCheckReport } from '@/lib/api/ai-command-centre';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit } from './shared';

type Msg = { tone: 'error' | 'ok'; text: string } | null;

const GATE_TONE = (status: string) =>
  status.startsWith('PASSED') ? 'success' : status === 'FAILED' ? 'danger' : status === 'NOT RUN' ? 'muted' : 'warning';

function RoundTripResult({ report }: { report: FdRoundTripReport }) {
  const failed = report.checks.filter((c) => !c.ok).length;
  return (
    <div className="space-y-2">
      <p className="flex flex-wrap items-center gap-2">
        {report.ok ? <Badge variant="success">PASSED</Badge> : <Badge variant="danger">FAILED</Badge>}
        <span>
          {formatTime(report.ranAt)}: {report.checks.length - failed} of {report.checks.length} checks passed. Part A {report.counts.partA}, Part B {report.counts.partB}, Part C {report.counts.partC},
          total {report.counts.total}. Fixture asset version {report.versionNumber}
          {report.createdAsset ? ' (created now)' : report.addedVersion ? ' (a new version was added)' : ' (already saved, content unchanged)'}.
        </span>
      </p>
      <p className="text-xs text-admin-fg-muted">{report.notice}</p>
      <ul className="space-y-1">
        {report.checks.map((c) => (
          <li key={c.name} className="flex flex-wrap items-start gap-2">
            {c.ok ? <Badge variant="success">Pass</Badge> : <Badge variant="danger">Fail</Badge>}
            <span className="min-w-0 flex-1">
              {c.name} <span className="text-admin-fg-muted">({c.detail})</span>
            </span>
          </li>
        ))}
      </ul>
    </div>
  );
}

function SkillCard({ s, canEdit, onRan }: { s: FdSkillReadiness; canEdit: boolean; onRan: () => void }) {
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<Msg>(null);
  const [fresh, setFresh] = useState<FdRoundTripReport | null>(null);
  // Show this session's run when there is one, otherwise the last stored run.
  const shown = fresh ?? s.lastRoundTrip;
  const label = s.skill === 'reading' ? 'Reading' : 'Listening';

  async function run() {
    setBusy(true);
    setMessage(null);
    try {
      const r = await aiccFoundationsApi.roundTrip(s.skill);
      setFresh(r);
      setMessage({ tone: r.ok ? 'ok' : 'error', text: r.ok ? 'The round trip passed. Nothing was generated or published.' : 'The round trip FAILED: see the checks below.' });
      onRan();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>{label} foundations</CardTitle>
        <CardDescription>
          Schema {s.schemaVersion}: {s.structure}. {s.platformStructureAgrees ? 'It agrees with the platform’s published structure.' : 'WARNING: it does NOT agree with the platform’s published structure.'}
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        {s.agent ? (
          <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
            <p className="flex flex-wrap items-center gap-2 font-medium">
              {s.agent.displayName} <StatusBadge status={s.agent.activation} />
              <Badge variant="muted">{s.agent.runtimeBinding.replace(/_/g, ' ')}</Badge>
              <Badge variant={s.agent.generationEnabled ? 'warning' : 'muted'}>generation {s.agent.generationEnabled ? 'ON' : 'disabled'}</Badge>
              {s.agent.activation !== 'active' && <Badge variant="muted">publication disabled until activation</Badge>}
            </p>
            <p className="text-xs text-admin-fg-muted">
              {s.agent.activation === 'active'
                ? 'This factory agent is registered as ACTIVE (the owner’s decision). This screen still never generates or publishes anything. The dependencies still recorded as missing:'
                : 'NOT BUILT. Generation, voice casting and publication stay disabled until the owner supplies and approves these. Each is a named dependency, not a thing that exists yet:'}
            </p>
            <ul className="list-disc space-y-0.5 pl-5 text-xs">
              {s.agent.missingDependencies.map((d) => (
                <li key={d}>{d}</li>
              ))}
            </ul>
          </div>
        ) : (
          <Notice tone="info">The {label} agent is not registered yet.</Notice>
        )}

        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Gate</th>
                <th className={thClass}>Status</th>
                <th className={thClass}>What it needs</th>
              </tr>
            </thead>
            <tbody>
              {s.gates.map((g) => (
                <tr key={g.id}>
                  <td className={tdClass}>
                    {g.id}
                    <span className="block text-xs text-admin-fg-muted">{g.name}</span>
                  </td>
                  <td className={tdClass}>
                    <Badge variant={GATE_TONE(g.status)}>{g.status}</Badge>
                  </td>
                  <td className={tdClass}>{g.note}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
          <p className="font-medium">Neutral schema fixture round trip</p>
          <p className="text-xs text-admin-fg-muted">
            Builds a generic fixture labelled &quot;NEUTRAL SCHEMA FIXTURE - not exam content&quot;, saves it as one asset of type neutral_fixture, loads it back, validates it, proves the
            validators catch deliberately broken copies, and checks that generation and publication stay disabled. It generates and publishes nothing and calls no provider.
          </p>
          {s.fixture ? (
            <p className="text-xs text-admin-fg-muted">
              Fixture asset {s.fixture.assetId.slice(0, 8)}, version {s.fixture.versionNumber} <StatusBadge status={s.fixture.status} />, content hash {s.fixture.contentHash.slice(0, 12)}. It can never be published.
            </p>
          ) : null}
          {canEdit ? (
            <Button size="sm" disabled={busy} onClick={() => void run()}>
              Run the {label} round trip
            </Button>
          ) : (
            <p className="text-xs text-admin-fg-muted">Running the round trip needs the Content Editor role.</p>
          )}
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          {shown ? <RoundTripResult report={shown} /> : <p className="text-xs text-admin-fg-muted">Not run yet.</p>}
        </div>

        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Validator</th>
                <th className={thClass}>Scope</th>
                <th className={thClass}>Status</th>
              </tr>
            </thead>
            <tbody>
              {s.validators.map((v) => (
                <tr key={v.name}>
                  <td className={tdClass}>{v.name}</td>
                  <td className={tdClass}>{v.scope}</td>
                  <td className={tdClass}>
                    <Badge variant={v.active ? 'success' : 'warning'}>{v.status}</Badge>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div className="overflow-x-auto">
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Review role</th>
                <th className={thClass}>Built</th>
                <th className={thClass}>Status</th>
              </tr>
            </thead>
            <tbody>
              {s.roles.map((r) => (
                <tr key={r.role}>
                  <td className={tdClass}>{r.label}</td>
                  <td className={tdClass}>{r.built ? <Badge variant="info">built</Badge> : <Badge variant="muted">not built</Badge>}</td>
                  <td className={tdClass}>{r.status}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </CardContent>
    </Card>
  );
}

/** Reading and Listening foundations: readiness, the neutral-fixture round trips (AT-R0, AT-L0), the generic structure checks and the deterministic leakage signals
 *  (spec sections 08 and 09). Generation is NOT BUILT and every content-specific rule and expert-content test is PENDING SOURCE. */
export default function FoundationsPanel() {
  const canEdit = useCanEdit();
  const readiness = useAccData<FdReadiness>(() => aiccFoundationsApi.readiness());
  const [versionId, setVersionId] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<Msg>(null);
  const [structure, setStructure] = useState<{ versionId: string; skill: string; report: FdReport } | null>(null);
  const [leak, setLeak] = useState<{ versionId: string; skill: string; choiceItems: number; signals: FdLeakSignal[]; notice: string } | null>(null);
  const [selfCheck, setSelfCheck] = useState<AccSelfCheckReport | null>(null);
  const [schemas, setSchemas] = useState<Awaited<ReturnType<typeof aiccFoundationsApi.schemas>> | null>(null);
  const wanted = versionId.trim();

  async function act(label: string, fn: () => Promise<unknown>) {
    setBusy(true);
    setMessage(null);
    try {
      await fn();
    } catch (e) {
      setMessage({ tone: 'error', text: `${label} failed: ${errorText(e)}` });
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-4">
      {readiness.error ? <Notice tone="error">{readiness.error}</Notice> : null}
      {readiness.data ? (
        <Notice tone="info">
          {readiness.data.notice} Statuses marked PENDING SOURCE are not passed, not approved and not scheduled: they wait for material only the owner can supply.
        </Notice>
      ) : null}
      {(readiness.data?.skills ?? []).map((s) => (
        <SkillCard key={s.skill} s={s} canEdit={canEdit} onRan={() => readiness.reload()} />
      ))}

      <Card>
        <CardHeader>
          <CardTitle>Check a stored version</CardTitle>
          <CardDescription>
            Paste the id of a Reading or Listening asset version (from the Content library) to run the generic structure checks, or the deterministic question-only leakage signals, on it.
            Structure checks apply to the neutral schema only. A leakage signal is a place to look: it never proves anything and never blocks anything.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <div className="flex flex-wrap gap-2">
            <input aria-label="Version id" placeholder="Version id" className={`${fieldClass} w-96`} value={versionId} onChange={(e) => setVersionId(e.target.value)} />
            <Button
              variant="outline"
              size="sm"
              disabled={busy || wanted.length === 0}
              onClick={() => void act('Structure check', async () => { const r = await aiccFoundationsApi.structureCheck(wanted); setStructure({ versionId: wanted, skill: r.skill, report: r.report }); })}
            >
              Structure check
            </Button>
            <Button
              variant="outline"
              size="sm"
              disabled={busy || wanted.length === 0}
              onClick={() => void act('Leakage check', async () => { const r = await aiccFoundationsApi.leakCheck(wanted); setLeak({ versionId: wanted, skill: r.skill, choiceItems: r.choiceItems, signals: r.signals, notice: r.notice }); })}
            >
              Leakage signals
            </Button>
          </div>
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

          {structure && structure.versionId === wanted ? (
            <div className="space-y-2">
              <p className="flex flex-wrap items-center gap-2">
                {structure.report.ok ? <Badge variant="success">no errors</Badge> : <Badge variant="danger">{structure.report.errors} error(s)</Badge>}
                <span>
                  {structure.skill}: {structure.report.warnings} warning(s). Part A {structure.report.counts.partA}, Part B {structure.report.counts.partB}, Part C {structure.report.counts.partC}, total{' '}
                  {structure.report.counts.total}.
                </span>
              </p>
              {structure.report.issues.length > 0 ? (
                <div className="max-h-80 overflow-auto">
                  <table className={tableClass}>
                    <thead>
                      <tr>
                        <th className={thClass}>Severity</th>
                        <th className={thClass}>Code</th>
                        <th className={thClass}>Where</th>
                        <th className={thClass}>What</th>
                      </tr>
                    </thead>
                    <tbody>
                      {structure.report.issues.map((i, n) => (
                        <tr key={`${i.code}-${i.path}-${n}`}>
                          <td className={tdClass}>
                            <Badge variant={i.severity === 'error' ? 'danger' : 'warning'}>{i.severity}</Badge>
                          </td>
                          <td className={tdClass}>
                            <code className="text-xs">{i.code}</code>
                          </td>
                          <td className={tdClass}>
                            <code className="text-xs">{i.path}</code>
                          </td>
                          <td className={tdClass}>{i.message}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              ) : null}
            </div>
          ) : null}

          {leak && leak.versionId === wanted ? (
            <div className="space-y-2">
              <p>
                {leak.skill}: {leak.choiceItems} multiple-choice item(s) checked, {leak.signals.length} signal(s).
              </p>
              <p className="text-xs text-admin-fg-muted">{leak.notice}</p>
              <ul className="max-h-60 list-disc space-y-0.5 overflow-auto pl-5 text-xs">
                {leak.signals.map((s, n) => (
                  <li key={`${s.itemId}-${s.code}-${n}`}>
                    <code>{s.itemId}</code> {s.code}: {s.detail}
                  </li>
                ))}
              </ul>
            </div>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Neutral schemas</CardTitle>
          <CardDescription>
            The versioned exam shapes as JSON Schema documents, for importers and exporters. Shape only: no blueprint, difficulty or style rule is encoded, because none has been supplied
            or approved.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <Button variant="outline" size="sm" disabled={busy} onClick={() => void act('Schemas', async () => setSchemas(await aiccFoundationsApi.schemas()))}>
            Show the schemas
          </Button>
          {schemas ? (
            <div className="space-y-2">
              <p className="text-xs text-admin-fg-muted">{schemas.note}</p>
              {[schemas.reading, schemas.listening].map((x) => (
                <details key={x.version} className="rounded-admin-lg border border-admin-border p-2">
                  <summary className="cursor-pointer text-xs">
                    {x.version}: {x.structure}
                  </summary>
                  <pre className="mt-2 max-h-96 overflow-auto whitespace-pre-wrap text-xs">{JSON.stringify(x.schema, null, 2)}</pre>
                </details>
              ))}
            </div>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Self-check of the foundations</CardTitle>
          <CardDescription>
            Runs the neutral fixtures and deliberately broken copies through the real generic validators, the leakage heuristics, the solver prompts (to prove a solver never receives the key)
            and the solver comparison with invented answers. Nothing is stored and no AI is called. It proves the generic machinery only: no expert-content test is run or claimed.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <Button variant="outline" size="sm" disabled={busy} onClick={() => void act('Self-check', async () => setSelfCheck(await aiccFoundationsApi.selfCheck()))}>
            <ShieldCheck className="h-4 w-4" aria-hidden="true" />
            Run self-check
          </Button>
          {selfCheck ? (
            <div className="space-y-2">
              <p className="text-admin-fg-muted">
                Ran {formatTime(selfCheck.ranAt)}: <strong>{selfCheck.passed}</strong> of {selfCheck.total} passed{selfCheck.failed > 0 ? `, ${selfCheck.failed} FAILED` : ''}.
              </p>
              <ul className="space-y-1">
                {selfCheck.cases.map((c) => (
                  <li key={`${c.group}-${c.name}`} className="flex flex-wrap items-start gap-2">
                    {c.ok ? <Badge variant="success">Pass</Badge> : <Badge variant="danger">Fail</Badge>}
                    <span className="min-w-0 flex-1">
                      {c.group}: {c.name} <span className="text-admin-fg-muted">({c.detail})</span>
                    </span>
                  </li>
                ))}
              </ul>
            </div>
          ) : null}
        </CardContent>
      </Card>
    </div>
  );
}
