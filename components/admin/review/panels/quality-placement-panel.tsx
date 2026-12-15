'use client';

import { useCallback, useEffect, useState } from 'react';
import { Activity, CheckCircle2, Download, RefreshCw, XCircle } from 'lucide-react';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { PageHeader } from '@/components/admin/ui/page-header';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/form-controls';
import { InlineAlert } from '@/components/ui/alert';
import { PlacementAccommodationsCard } from '@/components/admin/placement-accommodations-card';
import {
  downloadInventoryCsv,
  InventoryDetails,
  PLACEMENT_BANDS as BANDS,
} from '@/components/admin/review/panels/quality-placement-inventory-details';
import { PlacementAudioCard } from '@/components/admin/review/panels/quality-placement-audio-card';
import { PlacementOpsCard } from '@/components/admin/review/panels/quality-placement-ops-card';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { readErrorMessage } from '@/lib/read-error-message';
import { fetchAuthorizedObjectUrl } from '@/lib/api/binary';
import {
  fetchPlacementEngineHealth,
  fetchPlacementInventory,
  fetchPlacementReviewSession,
  resolvePlacementReviewAudioUrl,
  rescorePlacementSession,
  runPlacementSelfCheck,
  type PlacementEngineHealth,
  type PlacementInventory,
  type PlacementReviewSession,
  type PlacementSelfCheckReport,
} from '@/lib/api/admin-placement';

const OBJECTIVE_MODULES = [
  { key: 'LS', label: 'Language Systems' },
  { key: 'RD', label: 'Reading' },
  { key: 'LSN', label: 'Listening' },
] as const;
const TASK_STATUS: Record<string, { label: string; variant: 'warning' | 'danger' | 'info' | 'success' | 'slate' }> = {
  not_assessed: { label: 'Could not be assessed', variant: 'warning' },
  rated: { label: 'Assessed', variant: 'info' },
};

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

function InventoryCard({
  inventory,
  error,
  onChanged,
}: {
  inventory: PlacementInventory | null;
  error: string | null;
  /** Reload the inventory after a content pack is switched. */
  onChanged?: () => void;
}) {
  const cell = (module: string, band: string) =>
    inventory?.objective.find((row) => row.module === module && row.band === band) ?? null;
  // The server's own thin-band rule, so the colours, the KPI and the findings list agree.
  const thinBandItems = inventory?.thresholds.thinBandItems ?? null;

  return (
    <Card>
      <CardHeader className="flex flex-row flex-wrap items-center justify-between gap-3">
        <div className="flex items-center gap-2">
          <CardTitle>Item bank</CardTitle>
          <InfoTip label="About the item bank" className="h-7 w-7">
            Active / total items per CEFR band. A band under {thinBandItems ?? 'the minimum number of'} active items is
            thin: no slack for a boundary confirmation block. An empty band cannot be served at all.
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
                        const variant =
                          active === 0 ? 'danger' : thinBandItems !== null && active < thinBandItems ? 'warning' : 'slate';
                        return (
                          <td key={band} className="px-2 py-2 text-center">
                            <Badge variant={variant}>
                              {active}/{row?.total ?? 0}
                            </Badge>
                          </td>
                        );
                      })}
                      <td className="px-2 py-2 text-center font-medium text-navy">{inventory.totals[module.key] ?? 'Not recorded'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {/* Sub-skill and task-type matrices, empty / thin / duplicated / repeated / parallel-form findings,
                over-represented domains and the Listening voice gap. */}
            <InventoryDetails inventory={inventory} onChanged={onChanged} />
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
 * Placement responses: every Speaking and Writing response is assessed automatically, so there is no review queue and no
 * human score. This page shows the engine's health, the operations report, the item bank, the audio studio and the
 * engine self-check, and opens one saved response (by session id) to read it and, if needed, re-run its automated
 * assessment.
 */
export default function AdminPlacementReviewPage() {
  const { role, isAuthenticated, isLoading } = useAdminAuth();
  const isReady = isAuthenticated && role === 'admin' && !isLoading;
  const [health, setHealth] = useState<PlacementEngineHealth | null>(null);
  const [selected, setSelected] = useState<PlacementReviewSession | null>(null);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [sessionInput, setSessionInput] = useState('');
  const [inventory, setInventory] = useState<PlacementInventory | null>(null);
  const [inventoryError, setInventoryError] = useState<string | null>(null);
  // Bumped by the page Refresh button so the Operations card reloads with the rest of the page.
  const [opsReload, setOpsReload] = useState(0);

  const refresh = useCallback(async () => {
    setError(null);
    // Inventory loads independently: an older engine without the report must not take the page down with it.
    fetchPlacementInventory()
      .then((result) => {
        setInventory(result);
        setInventoryError(null);
      })
      .catch((err) => setInventoryError(readErrorMessage(err, 'Inventory is not available from the placement engine yet.')));
    setHealth(await fetchPlacementEngineHealth().catch(() => ({ ready: false }) as PlacementEngineHealth));
  }, []);

  useEffect(() => {
    if (isReady) void refresh();
  }, [isReady, refresh]);

  // Without a taskId the engine opens the first task that could not be assessed, else the first task.
  const openSession = useCallback(async (sessionId: string, taskId?: string) => {
    setNotice(null);
    setError(null);
    try {
      setSelected(await fetchPlacementReviewSession(sessionId, taskId));
    } catch (err) {
      setError(readErrorMessage(err, 'Could not load that response.'));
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
        reason: 'Re-run from the placement responses page',
      });
      // openSession clears the notice, so the notice is set after it.
      await openSession(selected.sessionId, selected.taskId);
      setNotice('Assessment re-run and recorded.');
    } catch (err) {
      setError(readErrorMessage(err, 'Could not re-run the assessment.'));
    } finally {
      setBusy(false);
    }
  }, [busy, openSession, selected]);

  // The server's thin-band rule (9 operational items unless it says otherwise): the same one the item-bank
  // colours and the thin-cell list use, so the KPI and the list always agree.
  const thinBandItems = inventory?.thresholds.thinBandItems ?? 9;
  const thinBands = inventory
    ? OBJECTIVE_MODULES.reduce(
        (sum, module) =>
          sum +
          BANDS.filter((band) => {
            const row = inventory.objective.find((entry) => entry.module === module.key && entry.band === band);
            return (row?.active ?? 0) < thinBandItems;
          }).length,
        0,
      )
    : null;

  if (!isReady) return null;

  return (
    <div className="space-y-6">
      <PageHeader
        className="mb-0 sm:mb-0"
        title="Placement responses"
        description={`Placement engine: ${health ? (health.ready ? 'ready' : 'not ready') : 'unknown'}`}
        icon={<Activity className="h-5 w-5" />}
        actions={
          <Button
            variant="outline"
            size="sm"
            onClick={() => {
              setOpsReload((current) => current + 1);
              void refresh();
            }}
            disabled={busy}
          >
            <RefreshCw className="mr-2 h-4 w-4" aria-hidden /> Refresh
          </Button>
        }
      />

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success">{notice}</InlineAlert> : null}

      <div className="grid gap-3 sm:grid-cols-3">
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
          value={thinBands ?? 'No data'}
          tone={thinBands === null ? 'default' : thinBands > 0 ? 'warning' : 'success'}
          hint={`Under ${thinBandItems} active items`}
          loading={!inventory && !inventoryError}
        />
      </div>

      {/* Loads on its own: a failed operations report never blanks the item bank. */}
      <PlacementOpsCard
        reloadSignal={opsReload}
        onOpenSession={(sessionId) => {
          setSessionInput(sessionId);
          void openSession(sessionId);
        }}
      />

      <Card>
        <CardHeader>
          <CardTitle>Open a saved response</CardTitle>
        </CardHeader>
        <CardContent className="space-y-3">
          <p className="text-xs text-muted">
            Every response is assessed automatically and there is no review queue. Use &quot;Open response&quot; in the Operations
            report above, or paste a full session id, to read the saved response and, if needed, re-run its automated assessment.
          </p>
          <form
            className="flex flex-wrap items-end gap-3"
            onSubmit={(event) => {
              event.preventDefault();
              if (sessionInput.trim()) void openSession(sessionInput.trim());
            }}
          >
            <div className="min-w-0 flex-1">
              <label htmlFor="placement-open-session" className="mb-1 block text-xs font-medium text-muted">
                Session id
              </label>
              <Input
                id="placement-open-session"
                value={sessionInput}
                onChange={(event) => setSessionInput(event.target.value)}
              />
            </div>
            <Button type="submit" variant="outline" disabled={busy || !sessionInput.trim()}>
              Open
            </Button>
          </form>
        </CardContent>
      </Card>

      <InventoryCard inventory={inventory} error={inventoryError} onChanged={() => void refresh()} />

      <PlacementAudioCard />

      <SelfCheckCard />

      {selected ? (
        <Card>
          <CardHeader>
            <CardTitle>Session {selected.sessionId}, task {selected.taskId}</CardTitle>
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

            <div className="border-t border-border pt-4">
              <Button variant="outline" onClick={() => void rescore()} disabled={busy}>
                Re-run assessment
              </Button>
            </div>
          </CardContent>
        </Card>
      ) : null}

      <PlacementAccommodationsCard />
    </div>
  );
}
