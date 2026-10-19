'use client';

import { useCallback, useEffect, useState } from 'react';
import { Activity, CheckCircle2, Download, RefreshCw, XCircle } from 'lucide-react';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { PageHeader } from '@/components/admin/ui/page-header';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input, Textarea } from '@/components/ui/form-controls';
import { InlineAlert } from '@/components/ui/alert';
import { PlacementAccommodationsCard } from '@/components/admin/placement-accommodations-card';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { readErrorMessage } from '@/lib/read-error-message';
import { fetchAuthorizedObjectUrl } from '@/lib/api/binary';
import {
  fetchPlacementEngineHealth,
  fetchPlacementInventory,
  fetchPlacementReviewQueue,
  fetchPlacementReviewSession,
  humanScorePlacementSession,
  resolvePlacementReviewAudioUrl,
  rescorePlacementSession,
  runPlacementSelfCheck,
  type PlacementEngineHealth,
  type PlacementInventory,
  type PlacementReviewEntry,
  type PlacementReviewSession,
  type PlacementSelfCheckReport,
} from '@/lib/api/admin-placement';

const BANDS = ['Pre-A1', 'A1', 'A2', 'B1', 'B2', 'C1', 'C2'] as const;
const OBJECTIVE_MODULES = [
  { key: 'LS', label: 'Language Systems' },
  { key: 'RD', label: 'Reading' },
  { key: 'LSN', label: 'Listening' },
] as const;
/** Below this, a band cannot supply one 5-item confirmation block. */
const CONFIRMATION_BLOCK = 5;
/**
 * The named traits the engine scores (evidence_rules.rs). A human score must
 * fill every one: any other key is ignored and the trait evaluates as 0. The
 * engine now sends the exact list with each review session; these only serve an
 * older engine that does not.
 */
const SPEAKING_TRAITS = ['intelligibility', 'fluency', 'grammar', 'vocabulary', 'communication'] as const;
const WRITING_TRAITS = ['task_fulfilment', 'organisation', 'grammar', 'vocabulary', 'mechanics_register'] as const;
const DEFAULT_TRAIT_SCORE = '3';
const READING_SUBSKILLS = ['detail', 'gist', 'inference', 'cohesion', 'synthesis', 'stance'] as const;
const LISTENING_SUBSKILLS = ['detail', 'gist', 'inference', 'attitude', 'discourse'] as const;

/** The trait keys a human score for this task must carry. */
function traitsFor(session: PlacementReviewSession): readonly string[] {
  if (session.traits.length > 0) return session.traits;
  const isWriting = session.module ? session.module === 'WRT' : session.taskId.startsWith('WRT-');
  return isWriting ? WRITING_TRAITS : SPEAKING_TRAITS;
}

function traitLabel(trait: string): string {
  return trait.charAt(0).toUpperCase() + trait.slice(1).replace(/_/g, ' ');
}

const TASK_STATUS: Record<string, { label: string; variant: 'warning' | 'danger' | 'info' | 'success' | 'slate' }> = {
  pending_review: { label: 'Pending review', variant: 'warning' },
  unusable: { label: 'Unusable', variant: 'danger' },
  rated: { label: 'Auto rated', variant: 'info' },
  human_scored: { label: 'Human scored', variant: 'success' },
};

function csvCell(value: string | number): string {
  const text = String(value);
  return /[",\n]/.test(text) ? `"${text.replace(/"/g, '""')}"` : text;
}

function downloadInventoryCsv(inventory: PlacementInventory) {
  const rows: Array<Array<string | number>> = [['section', 'module_or_route', 'band_or_task_type', 'total', 'active', 'inactive']];
  for (const cell of inventory.objective) rows.push(['objective', cell.module, cell.band, cell.total, cell.active, cell.inactive]);
  for (const task of inventory.speaking) rows.push(['speaking', task.route, task.taskType, task.total, task.active, task.total - task.active]);
  for (const task of inventory.writing) rows.push(['writing', task.route, task.taskType, task.total, task.active, task.total - task.active]);
  const blob = new Blob([rows.map((row) => row.map(csvCell).join(',')).join('\n')], { type: 'text/csv;charset=utf-8' });
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = `placement-inventory-${new Date().toISOString().slice(0, 10)}.csv`;
  link.click();
  URL.revokeObjectURL(url);
}

/** Candidate recording, fetched with the admin's bearer token. */
function ReviewAudio({ sessionId, taskId }: { sessionId: string; taskId: string }) {
  const [url, setUrl] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    let cancelled = false;
    let created: string | null = null;
    fetchAuthorizedObjectUrl(resolvePlacementReviewAudioUrl(sessionId, taskId))
      .then((objectUrl) => {
        if (cancelled) {
          URL.revokeObjectURL(objectUrl);
          return;
        }
        created = objectUrl;
        setUrl(objectUrl);
      })
      .catch(() => {
        if (!cancelled) setFailed(true);
      });
    return () => {
      cancelled = true;
      if (created) URL.revokeObjectURL(created);
    };
  }, [sessionId, taskId]);

  if (failed) return <p className="text-sm text-danger-strong">The recording could not be loaded.</p>;
  if (!url) return <p className="text-sm text-muted">Loading recording…</p>;
  // eslint-disable-next-line jsx-a11y/media-has-caption -- candidate recording playback for review
  return <audio controls preload="metadata" src={url} className="w-full" />;
}

function InventoryCard({ inventory, error }: { inventory: PlacementInventory | null; error: string | null }) {
  const cell = (module: string, band: string) =>
    inventory?.objective.find((row) => row.module === module && row.band === band) ?? null;

  return (
    <Card>
      <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <CardTitle>Item bank</CardTitle>
          <InfoTip label="About the item bank" className="h-7 w-7">
            Active / total items per CEFR band. Below {CONFIRMATION_BLOCK} active items a band cannot supply one
            confirmation block; empty bands cannot be served at all.
          </InfoTip>
        </div>
        {inventory ? (
          <Button variant="outline" size="sm" onClick={() => downloadInventoryCsv(inventory)}>
            <Download className="mr-2 h-4 w-4" aria-hidden /> Download CSV
          </Button>
        ) : null}
      </CardHeader>
      <CardContent className="space-y-4">
        {error ? (
          <InlineAlert variant="warning">{error}</InlineAlert>
        ) : !inventory ? (
          <p className="text-sm text-muted">Loading…</p>
        ) : (
          <>
            <p className="text-xs text-muted">
              Generated {inventory.generatedAt ? new Date(inventory.generatedAt).toLocaleString() : 'now'} · ruleset{' '}
              {inventory.rulesetVersion}
            </p>
            <div className="overflow-x-auto">
              <table className="w-full min-w-[640px] border-collapse text-sm">
                <caption className="sr-only">Active and total objective items by module and CEFR band</caption>
                <thead>
                  <tr className="border-b border-border text-left text-xs text-muted">
                    <th scope="col" className="py-2 pr-3 font-medium">Module</th>
                    {BANDS.map((band) => (
                      <th key={band} scope="col" className="px-2 py-2 text-center font-medium">{band}</th>
                    ))}
                    <th scope="col" className="px-2 py-2 text-center font-medium">Total</th>
                  </tr>
                </thead>
                <tbody>
                  {OBJECTIVE_MODULES.map((module) => (
                    <tr key={module.key} className="border-b border-border last:border-0">
                      <th scope="row" className="py-2 pr-3 text-left font-medium text-navy">{module.label}</th>
                      {BANDS.map((band) => {
                        const row = cell(module.key, band);
                        const active = row?.active ?? 0;
                        const variant = active === 0 ? 'danger' : active < CONFIRMATION_BLOCK ? 'warning' : 'slate';
                        return (
                          <td key={band} className="px-2 py-2 text-center">
                            <Badge variant={variant}>
                              {active}/{row?.total ?? 0}
                            </Badge>
                          </td>
                        );
                      })}
                      <td className="px-2 py-2 text-center font-medium text-navy">{inventory.totals[module.key] ?? '—'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {(['RD', 'LSN'] as const).map((moduleKey) => {
              const subskills = moduleKey === 'RD' ? READING_SUBSKILLS : LISTENING_SUBSKILLS;
              const byBand = inventory.subskillMatrix[moduleKey];
              if (!byBand) return null;
              return (
                <div key={moduleKey} className="overflow-x-auto">
                  <p className="mb-1 text-xs font-medium text-muted">
                    {moduleKey === 'RD' ? 'Reading' : 'Listening'} items by sub-skill and band (operational)
                  </p>
                  <table className="w-full min-w-[640px] border-collapse text-sm">
                    <thead>
                      <tr className="border-b border-border text-left text-xs text-muted">
                        <th scope="col" className="py-1.5 pr-3 font-medium">Sub-skill</th>
                        {BANDS.map((band) => (
                          <th key={band} scope="col" className="px-2 py-1.5 text-center font-medium">{band}</th>
                        ))}
                      </tr>
                    </thead>
                    <tbody>
                      {subskills.map((subskill) => (
                        <tr key={subskill} className="border-b border-border last:border-0">
                          <th scope="row" className="py-1.5 pr-3 text-left font-medium capitalize text-navy">{subskill}</th>
                          {BANDS.map((band) => {
                            const count = byBand[band]?.[subskill] ?? 0;
                            return (
                              <td key={band} className="px-2 py-1.5 text-center">
                                <Badge variant={count === 0 ? 'danger' : count < 2 ? 'warning' : 'slate'}>{count}</Badge>
                              </td>
                            );
                          })}
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              );
            })}
            {inventory.thinCells.length > 0 ? (
              <div>
                <p className="mb-1 text-xs font-medium text-muted">
                  Thin cells to expand with quality-controlled parallel forms ({inventory.thinCells.length})
                </p>
                <ul className="max-h-48 space-y-1 overflow-y-auto text-xs text-muted">
                  {inventory.thinCells.map((thin, index) => (
                    <li key={`${thin.module}-${thin.band}-${thin.subskill ?? 'all'}-${index}`}>
                      <span className="font-medium text-navy">
                        {thin.module} {thin.band}
                        {thin.subskill ? ` · ${thin.subskill}` : ''}
                      </span>{' '}
                      — {thin.count} · {thin.reason}
                    </li>
                  ))}
                </ul>
              </div>
            ) : null}
            <div className="grid gap-4 lg:grid-cols-2">
              {([
                ['Speaking prompts', inventory.speaking, 'SPK'],
                ['Writing tasks', inventory.writing, 'WRT'],
              ] as const).map(([title, rows, totalKey]) => (
                <div key={title}>
                  <p className="mb-1 text-xs font-medium text-muted">
                    {title} · total {inventory.totals[totalKey] ?? rows.reduce((sum, row) => sum + row.total, 0)}
                  </p>
                  <table className="w-full border-collapse text-sm">
                    <thead>
                      <tr className="border-b border-border text-left text-xs text-muted">
                        <th scope="col" className="py-1.5 pr-3 font-medium">Route</th>
                        <th scope="col" className="py-1.5 pr-3 font-medium">Task type</th>
                        <th scope="col" className="py-1.5 text-right font-medium">Active / total</th>
                      </tr>
                    </thead>
                    <tbody>
                      {rows.map((row) => (
                        <tr key={`${row.route}-${row.taskType}`} className="border-b border-border last:border-0">
                          <td className="py-1.5 pr-3 text-navy">{row.route}</td>
                          <td className="py-1.5 pr-3 text-muted">{row.taskType}</td>
                          <td className="py-1.5 text-right">
                            <Badge variant={row.active === 0 ? 'danger' : 'slate'}>
                              {row.active}/{row.total}
                            </Badge>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              ))}
            </div>
          </>
        )}
      </CardContent>
    </Card>
  );
}

/**
 * On-demand self-check of the native placement engine. It runs on the server
 * only when this button is pressed (never on a schedule, never in CI): golden
 * routing, scoring, claims-policy and audio cases, plus item-bank and audio
 * integrity. It writes nothing and calls no AI provider.
 */
function SelfCheckCard() {
  const [report, setReport] = useState<PlacementSelfCheckReport | null>(null);
  const [running, setRunning] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const run = useCallback(async () => {
    setRunning(true);
    setError(null);
    try {
      setReport(await runPlacementSelfCheck());
    } catch (err) {
      setError(readErrorMessage(err, 'The self-check could not run.'));
    } finally {
      setRunning(false);
    }
  }, []);

  return (
    <Card>
      <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <CardTitle>Engine self-check</CardTitle>
          <InfoTip label="About the engine self-check" className="h-7 w-7">
            Runs golden cases through the placement engine on the server: adaptive routing, confirmation rules, scoring,
            the claims policy, headline rules and the audio probe, plus item-bank and audio integrity. Nothing is written
            and no AI provider is called.
          </InfoTip>
        </div>
        <Button variant="outline" size="sm" onClick={() => void run()} disabled={running}>
          {running ? 'Running…' : 'Run self-check'}
        </Button>
      </CardHeader>
      <CardContent className="space-y-3">
        {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
        {report ? (
          <>
            <InlineAlert variant={report.ok ? 'success' : 'error'}>
              {report.ok
                ? `All ${report.passed} checks passed.`
                : `${report.failed} of ${report.passed + report.failed} checks failed.`}{' '}
              Engine {report.engineVersion || 'unknown'} · ruleset {report.rulesetVersion}
            </InlineAlert>
            <ul className="divide-y divide-border">
              {report.checks.map((check) => (
                <li key={check.name} className="flex items-start gap-2 py-2 text-sm">
                  {check.passed ? (
                    <CheckCircle2 className="mt-0.5 h-4 w-4 shrink-0 text-success-strong" aria-label="Passed" />
                  ) : (
                    <XCircle className="mt-0.5 h-4 w-4 shrink-0 text-danger-strong" aria-label="Failed" />
                  )}
                  <div className="min-w-0">
                    <p className="font-medium text-navy">{check.name}</p>
                    <p className="break-words text-xs text-muted">{check.detail}</p>
                  </div>
                </li>
              ))}
            </ul>
          </>
        ) : (
          <p className="text-sm text-muted">Not run yet in this session.</p>
        )}
      </CardContent>
    </Card>
  );
}

/**
 * Placement review console: the placement engine's pending-review queue. The
 * engine runs inside the OET API, so reviewers act here and never log into
 * anything else. Rescore re-runs the automated rating from the stored
 * recording or text; human score records an expert judgement that supersedes
 * it (append-only).
 */
export default function AdminPlacementReviewPage() {
  const { role, isAuthenticated, isLoading } = useAdminAuth();
  const isReady = isAuthenticated && role === 'admin' && !isLoading;
  const [queue, setQueue] = useState<PlacementReviewEntry[] | null>(null);
  const [health, setHealth] = useState<PlacementEngineHealth | null>(null);
  const [selected, setSelected] = useState<PlacementReviewSession | null>(null);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [rationale, setRationale] = useState('');
  // One 0-5 score per rubric trait, keyed by trait; an untouched trait reads as the default.
  const [scores, setScores] = useState<Record<string, string>>({});
  const [inventory, setInventory] = useState<PlacementInventory | null>(null);
  const [inventoryError, setInventoryError] = useState<string | null>(null);

  const refresh = useCallback(async () => {
    setError(null);
    // Inventory loads independently: an older engine without the report
    // must not take the review queue down with it.
    fetchPlacementInventory()
      .then((result) => {
        setInventory(result);
        setInventoryError(null);
      })
      .catch((err) => setInventoryError(readErrorMessage(err, 'Inventory is not available from the placement engine yet.')));
    try {
      const [entries, engineHealth] = await Promise.all([
        fetchPlacementReviewQueue(),
        fetchPlacementEngineHealth().catch(() => ({ ready: false }) as PlacementEngineHealth),
      ]);
      setQueue(entries);
      setHealth(engineHealth);
    } catch (err) {
      setError(readErrorMessage(err, 'Could not load the review queue.'));
    }
  }, []);

  useEffect(() => {
    if (isReady) void refresh();
  }, [isReady, refresh]);

  // Without a taskId the engine opens the first task needing human attention.
  const openSession = useCallback(async (sessionId: string, taskId?: string) => {
    setNotice(null);
    setError(null);
    try {
      setSelected(await fetchPlacementReviewSession(sessionId, taskId));
      setRationale('');
      setScores({});
    } catch (err) {
      setError(readErrorMessage(err, 'Could not load the review session.'));
    }
  }, []);

  const rescore = useCallback(async () => {
    if (!selected || busy) return;
    setBusy(true);
    setNotice(null);
    setError(null);
    try {
      await rescorePlacementSession(selected.sessionId, {
        taskId: selected.taskId,
        reason: 'Rescored from the placement review console',
      });
      setNotice('Rescore requested.');
      await openSession(selected.sessionId, selected.taskId);
    } catch (err) {
      setError(readErrorMessage(err, 'Could not rescore the session.'));
    } finally {
      setBusy(false);
    }
  }, [busy, openSession, selected]);

  const humanScore = useCallback(async () => {
    if (!selected || busy) return;
    // Not derived from selected.atLower: a pending_review rating has empty maps.
    const values: Record<string, number> = {};
    for (const trait of traitsFor(selected)) {
      const raw = (scores[trait] ?? DEFAULT_TRAIT_SCORE).trim();
      if (!/^[0-5]$/.test(raw)) {
        setError(`${traitLabel(trait)} needs a whole-number rubric score from 0 to 5.`);
        return;
      }
      values[trait] = Number(raw);
    }
    if (rationale.trim().length < 10) {
      setError('A rationale of at least 10 characters is required for a human score.');
      return;
    }
    setBusy(true);
    setNotice(null);
    setError(null);
    try {
      // Lower and upper are the same judgement: a human scores one value per trait.
      await humanScorePlacementSession(selected.sessionId, selected.taskId, { ...values }, { ...values }, rationale.trim());
      setNotice('Human score recorded (append-only) — the session result recomputes on next view.');
      await openSession(selected.sessionId, selected.taskId);
    } catch (err) {
      setError(readErrorMessage(err, 'Could not record the human score.'));
    } finally {
      setBusy(false);
    }
  }, [busy, openSession, rationale, scores, selected]);

  const traits = selected ? traitsFor(selected) : [];

  // Same rule the inventory matrix colours by: a band under one confirmation block of active items.
  const thinBands = inventory
    ? OBJECTIVE_MODULES.reduce(
        (sum, module) =>
          sum +
          BANDS.filter((band) => {
            const row = inventory.objective.find((entry) => entry.module === module.key && entry.band === band);
            return (row?.active ?? 0) < CONFIRMATION_BLOCK;
          }).length,
        0,
      )
    : null;

  if (!isReady) return null;

  return (
    <div className="space-y-6">
      <PageHeader
        className="mb-0 sm:mb-0"
        title="Placement review"
        description={`Placement engine: ${health ? (health.ready ? 'ready' : 'not ready') : 'unknown'}`}
        icon={<Activity className="h-5 w-5" />}
        actions={
          <Button variant="outline" size="sm" onClick={() => void refresh()} disabled={busy}>
            <RefreshCw className="mr-2 h-4 w-4" aria-hidden /> Refresh
          </Button>
        }
      />

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success">{notice}</InlineAlert> : null}

      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile
          size="sm"
          label="Pending reviews"
          value={queue?.length ?? '-'}
          tone={queue ? (queue.length > 0 ? 'warning' : 'success') : 'default'}
          loading={!queue && !error}
        />
        <KpiTile
          size="sm"
          label="Engine"
          value={health ? (health.ready ? 'Ready' : 'Not ready') : 'Unknown'}
          tone={health ? (health.ready ? 'success' : 'danger') : 'default'}
        />
        <KpiTile
          size="sm"
          label="Automated rating"
          value={
            health?.rating
              ? health.rating.speaking && health.rating.writing
                ? 'On'
                : health.rating.speaking || health.rating.writing
                  ? 'Partial'
                  : 'Off'
              : 'Unknown'
          }
          tone={health?.rating ? (health.rating.speaking && health.rating.writing ? 'success' : 'warning') : 'default'}
          hint={
            health?.rating
              ? `Speaking ${health.rating.speaking ? 'on' : 'off'} · Writing ${health.rating.writing ? 'on' : 'off'}`
              : undefined
          }
        />
        <KpiTile
          size="sm"
          label="Thin bands"
          value={thinBands ?? '-'}
          tone={thinBands === null ? 'default' : thinBands > 0 ? 'warning' : 'success'}
          hint={`Under ${CONFIRMATION_BLOCK} active items`}
          loading={!inventory && !inventoryError}
        />
      </div>

      <Card>
        <CardHeader>
          <CardTitle>Pending reviews</CardTitle>
        </CardHeader>
        <CardContent>
          {!queue ? (
            <p className="text-sm text-muted">Loading…</p>
          ) : queue.length === 0 ? (
            <EmptyState title="Queue empty" />
          ) : (
            <ul className="divide-y divide-border">
              {queue.map((entry, index) => (
                <li key={`${entry.sessionId}-${entry.flagType}-${index}`} className="flex flex-wrap items-center justify-between gap-3 py-3">
                  <div className="min-w-0">
                    <p className="truncate text-sm font-medium text-navy">{entry.details}</p>
                    <p className="mt-0.5 text-xs text-muted">
                      {entry.sessionId} · {entry.module} · {new Date(entry.timestamp).toLocaleString()}
                    </p>
                  </div>
                  <div className="flex items-center gap-2">
                    <Badge variant="slate">{entry.flagType}</Badge>
                    <Button size="sm" variant="outline" onClick={() => void openSession(entry.sessionId, entry.taskId ?? undefined)}>
                      Review
                    </Button>
                  </div>
                </li>
              ))}
            </ul>
          )}
        </CardContent>
      </Card>

      <InventoryCard inventory={inventory} error={inventoryError} />

      <SelfCheckCard />

      {selected ? (
        <Card>
          <CardHeader>
            <CardTitle>Session {selected.sessionId} — task {selected.taskId}</CardTitle>
          </CardHeader>
          <CardContent className="space-y-4">
            {selected.taskType || selected.ratingId || selected.rater ? (
              <p className="text-xs text-muted">
                {[
                  selected.taskType,
                  selected.ratingId ? `rating ${selected.ratingId}` : '',
                  selected.rater ? `rater ${selected.rater}` : '',
                ]
                  .filter(Boolean)
                  .join(' · ')}
              </p>
            ) : null}
            {selected.tasks.length > 1 ? (
              <div role="group" aria-label="Tasks in this session" className="space-y-2">
                <p className="text-xs font-medium text-muted">Tasks in this session</p>
                <div className="flex flex-wrap gap-2">
                  {selected.tasks.map((task) => {
                    const current = task.taskId === selected.taskId;
                    const status = TASK_STATUS[task.status] ?? { label: task.status || 'Unknown', variant: 'slate' as const };
                    return (
                      <Button
                        key={task.taskId}
                        size="sm"
                        variant={current ? 'primary' : 'outline'}
                        aria-current={current ? 'true' : undefined}
                        disabled={busy}
                        onClick={() => {
                          if (!current) void openSession(selected.sessionId, task.taskId);
                        }}
                      >
                        <span className="mr-2">{task.taskId}</span>
                        <Badge variant={status.variant}>{status.label}</Badge>
                        {task.module === 'SPK' && !task.hasRecording ? (
                          <span className="ml-2 text-danger-strong">no recording</span>
                        ) : null}
                      </Button>
                    );
                  })}
                </div>
              </div>
            ) : null}
            {selected.taskPrompt ? <p className="text-sm text-navy">{selected.taskPrompt}</p> : null}
            {selected.candidateAudioUrl ? (
              <ReviewAudio key={`${selected.sessionId}:${selected.taskId}`} sessionId={selected.sessionId} taskId={selected.taskId} />
            ) : (
              <p className="text-sm text-muted">No recording stored for this task.</p>
            )}
            {selected.candidateDraft ? (
              <div className="max-h-56 overflow-y-auto rounded-xl border border-border bg-background-light p-3 text-sm text-navy">
                {selected.candidateDraft}
              </div>
            ) : null}
            {selected.aiRationale ? (
              <p className="text-xs text-muted">Rater note: {selected.aiRationale}</p>
            ) : null}
            {selected.flags.length > 0 ? (
              <div className="flex flex-wrap gap-2">
                {selected.flags.map((flag) => (
                  <Badge key={flag} variant="slate">{flag}</Badge>
                ))}
              </div>
            ) : null}

            <div className="space-y-3 border-t border-border pt-4">
              <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 lg:grid-cols-5">
                {traits.map((trait) => (
                  <div key={trait}>
                    <label htmlFor={`placement-score-${trait}`} className="mb-1 block text-xs font-medium text-muted">
                      {traitLabel(trait)} (0–5)
                    </label>
                    <Input
                      id={`placement-score-${trait}`}
                      value={scores[trait] ?? DEFAULT_TRAIT_SCORE}
                      onChange={(event) => setScores((current) => ({ ...current, [trait]: event.target.value }))}
                      inputMode="numeric"
                    />
                  </div>
                ))}
              </div>
              <div className="flex flex-wrap items-end gap-3">
                <div className="min-w-0 flex-1">
                  <label htmlFor="placement-human-rationale" className="mb-1 block text-xs font-medium text-muted">
                    Human score rationale (append-only)
                  </label>
                  <Textarea
                    id="placement-human-rationale"
                    rows={2}
                    value={rationale}
                    onChange={(event) => setRationale(event.target.value)}
                    placeholder="Why this differs from the automated rating…"
                  />
                </div>
                <div className="flex gap-2">
                  <Button variant="outline" onClick={() => void rescore()} disabled={busy}>
                    Re-run rating
                  </Button>
                  <Button onClick={() => void humanScore()} disabled={busy}>
                    Record human score
                  </Button>
                </div>
              </div>
            </div>
          </CardContent>
        </Card>
      ) : null}

      <PlacementAccommodationsCard />
    </div>
  );
}
