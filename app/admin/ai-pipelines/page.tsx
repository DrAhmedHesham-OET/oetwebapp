'use client';

/**
 * AI Pipelines: the one page that orders, switches, funds and checks the five AI stages (Writing grading,
 * Writing reviewer, Speaking grading, Speaking reviewer, Speaking live voice) — owner directive 2026-10-09.
 * Phase 1: the saved order is authoritative and versioned; every save is audited and can be rolled back.
 * Phase 2: usage & cost windows (today / 7d / 30d / all-time, per provider and per stage), cost per graded
 * unit, subscription gauges (Claude Max + ChatGPT/Codex reviewer), credit grants with computed remaining
 * balance, and a read-only summary of the provider keys — all on this same page. Keys, models and the
 * global Active switch are edited on the AI Providers page (one home), never here.
 *
 * Honesty rule: every USD figure here is INTERNALLY TRACKED (our rate-card estimate over AiUsageRecords)
 * and every subscription figure comes from our own sidecar counters. Neither Anthropic nor OpenAI exposes
 * a balance/usage API for consumer subscriptions or promo credits (verified 2026-10-09), so nothing on this
 * page may be labelled provider-verified.
 */

import { Fragment, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import Link from 'next/link';
import { AlertTriangle, ArrowDown, ArrowUp, CalendarClock, GripVertical, History, Plus, RefreshCw, RotateCcw, ShieldCheck, Trash2 } from 'lucide-react';
import { KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { AdminSettingsLayout, SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Switch } from '@/components/admin/ui/switch';
import { toast } from '@/components/ui/toaster';
import { Tabs } from '@/components/ui/tabs';
import {
  fetchAiProviders,
  testAiProvider,
  type AiProviderRow,
} from '@/lib/ai-management-api';
import { CostBreakdownPanel } from '@/components/domain/admin/ai-pipelines/cost-breakdown-panel';
import { PaperIntakePanel } from '@/components/domain/admin/ai-pipelines/paper-intake-panel';
import { InfoTip } from '@/components/domain/admin/ai-pipelines/info-tip';
import { PipelineGuide } from '@/components/domain/admin/ai-pipelines/pipeline-guide';
import { CategoryHeading } from '@/components/domain/admin/ai-pipelines/category-heading';
import { SubscriptionUsagePanel } from '@/components/domain/admin/ai-pipelines/subscription-usage-panel';
import { CodexAccessTokenPanel } from '@/components/domain/admin/ai-pipelines/codex-access-token-panel';
import { ClaudeModelProbePanel } from '@/components/domain/admin/ai-pipelines/claude-model-probe-panel';
import { CreditEntitlementsPanel } from '@/components/domain/admin/ai-pipelines/credit-entitlements-panel';
import { DailyReportPanel } from '@/components/domain/admin/ai-pipelines/daily-report-panel';
import { AiMonitoringPanel } from '@/components/domain/admin/ai-pipelines/monitoring-panel';
import {
  cancelPipelineSchedule,
  createCreditGrant,
  createPipelineSchedule,
  deleteCreditGrant,
  recordConsoleReading,
  drainSubscriptionAccount,
  fetchBenchmarkRuns,
  fetchPipelineHistory,
  fetchPipelineOverview,
  fetchPipelines,
  restorePipelineDefault,
  rollbackPipelineStage,
  runBenchmark,
  runPipelineSelfCheck,
  savePipelineStage,
  setSubscriptionPoolThreshold,
  type BenchmarkRun,
  type CreditGrantInput,
  type OverviewWindow,
  type PipelineHop,
  type PipelineHopInput,
  type PipelineOverview,
  type PipelineProvider,
  type PipelineRevision,
  type PipelineSchedule,
  type PipelineStage,
  type PipelineSubscriptionAccountView,
  type PipelinesResponse,
  type SelfCheckResponse,
} from '@/lib/api/ai-pipelines';

const BREADCRUMBS = [{ label: 'Admin', href: '/admin' }, { label: 'AI Pipelines' }];
const MAX_CODE = 'writing-claude-sub';
/** The paid Anthropic API route: the FIRST step of the permanent grading order (owner directive 2026-10-15). */
const API_CODE = 'anthropic';
const LIVE_PROVIDERS = [
  { code: 'openai', name: 'OpenAI GPT Live' },
  { code: 'gemini', name: 'Gemini Live' },
];

type DraftHop = PipelineHopInput;
interface Draft {
  /** The saved version this draft was started from; a draft is dropped when the saved version moves on. */
  baseVersion: number;
  stageEnabled: boolean;
  hops: DraftHop[];
  reason: string;
  confirmation: string;
}

function errorText(err: unknown): string {
  const e = err as { userMessage?: string; message?: string };
  return e?.userMessage || e?.message || 'Something went wrong.';
}

function toDraft(stage: PipelineStage): Draft {
  return {
    baseVersion: stage.version,
    stageEnabled: stage.stageEnabled,
    hops: stage.hops.map((h) => ({
      provider: h.provider,
      model: h.model,
      enabled: h.enabled,
      attempts: h.attempts,
      budgetSeconds: h.budgetSeconds,
      effort: h.effort,
      benchmarkRunId: null,
    })),
    reason: '',
    confirmation: '',
  };
}

function signature(stageEnabled: boolean, hops: DraftHop[]): string {
  return JSON.stringify({
    stageEnabled,
    hops: hops.map((h) => [h.provider, h.model ?? '', h.enabled, h.attempts, h.budgetSeconds, h.effort ?? '']),
  });
}

/** The reasoning efforts a grading stage can run at (owner directive 2026-10-21). */
const EFFORT_OPTIONS = [
  { value: '', label: 'Default (high)' },
  { value: 'low', label: 'Low' },
  { value: 'medium', label: 'Medium' },
  { value: 'high', label: 'High' },
  { value: 'xhigh', label: 'Extra high' },
  { value: 'max', label: 'Max' },
];

function statusBadge(status: string) {
  if (status === 'ready') return <Badge variant="success">Ready</Badge>;
  if (status === 'disabled') return <Badge variant="muted">Off</Badge>;
  return <Badge variant="warning">{status.replace(/^[^:]+:\s*/, '')}</Badge>;
}

/** Exact instant to the minute in UTC: a grant's window is a timestamp, never a date (owner decision A3, 10 Dec 2026). */
function fmtUtc(iso: string): string {
  return `${new Date(iso).toISOString().slice(0, 16).replace('T', ' ')} UTC`;
}

function fmtUsd(n: number): string {
  const abs = Math.abs(n);
  const digits = abs >= 100 ? 0 : abs >= 1 ? 2 : 4;
  return `$${n.toFixed(digits)}`;
}

function fmtTokens(n: number): string {
  if (n >= 1_000_000) return `${(n / 1_000_000).toFixed(1)}M`;
  if (n >= 1_000) return `${(n / 1_000).toFixed(1)}k`;
  return String(n);
}

const OVERVIEW_WINDOWS: Array<{ id: OverviewWindow; label: string }> = [
  { id: 'today', label: 'Today' },
  { id: '7d', label: 'Last 7 days' },
  { id: '30d', label: 'Last 30 days' },
  { id: 'all', label: 'All time' },
];

/** Mirrors AiUsageStageBuckets labels server-side; unknown keys fall back to the raw bucket id. */
const BUCKET_LABELS: Record<string, string> = {
  'writing-grade': 'Writing grading',
  'writing-review': 'Writing reviewer',
  'speaking-grade': 'Speaking grading',
  'speaking-review': 'Speaking reviewer',
  'speaking-audio': 'Speaking audio model',
  other: 'Other AI features',
};

export default function AiPipelinesPage() {
  const [data, setData] = useState<PipelinesResponse | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [drafts, setDrafts] = useState<Record<string, Draft>>({});
  const [busy, setBusy] = useState<string | null>(null);
  const [history, setHistory] = useState<Record<string, PipelineRevision[] | undefined>>({});
  const [selfCheck, setSelfCheck] = useState<SelfCheckResponse | null>(null);

  // Phase 2 state: usage/cost overview, read-only provider rows (keys are edited on AI Providers), credit grants.
  const [overview, setOverview] = useState<PipelineOverview | null>(null);
  const [overviewWindow, setOverviewWindow] = useState<OverviewWindow>('7d');
  const [overviewError, setOverviewError] = useState<string | null>(null);
  const [providerRows, setProviderRows] = useState<AiProviderRow[]>([]);
  const [rowBusy, setRowBusy] = useState<string | null>(null);
  const [grantForm, setGrantForm] = useState<{
    providerCode: string;
    amount: string;
    note: string;
    kind: 'api_credit' | 'session_credit';
    startsAt: string;
    expiresAt: string;
    renewalMonths: string;
  }>({ providerCode: '', amount: '', note: '', kind: 'api_credit', startsAt: '', expiresAt: '', renewalMonths: '' });
  // A balance read in the Claude Console, recorded against one grant (Anthropic credit audit, 10 Dec 2026).
  const [readingId, setReadingId] = useState<string | null>(null);
  const [reading, setReading] = useState({ balance: '', readAt: '', organization: '', project: '', grantRef: '' });
  const [grantBusy, setGrantBusy] = useState(false);

  // Subscription-account rotation (owner directive 2026-10-10): one container per account, the runtime
  // picks the account with the most quota left inside each engine group.
  const [accountsBusy, setAccountsBusy] = useState<string | null>(null);
  const [thresholdDraft, setThresholdDraft] = useState<string>('95');

  const loadOverview = useCallback(async (window: OverviewWindow) => {
    try {
      setOverview(await fetchPipelineOverview(window));
      setOverviewError(null);
    } catch (err) {
      setOverviewError(errorText(err));
    }
  }, []);

  const loadProviderRows = useCallback(async () => {
    try {
      setProviderRows(await fetchAiProviders());
    } catch {
      // The keys section degrades to the stage-page provider list; the rest of the page still works.
    }
  }, []);

  const load = useCallback(async () => {
    try {
      const next = await fetchPipelines();
      setData(next);
      setError(null);
      setDrafts((prev) => {
        const merged: Record<string, Draft> = {};
        for (const stage of next.stages) {
          const existing = prev[stage.stageKey];
          // Keep an unsaved draft only while it is still based on the same saved version.
          merged[stage.stageKey] = existing && existing.baseVersion === stage.version ? existing : toDraft(stage);
        }
        return merged;
      });
    } catch (err) {
      setError(errorText(err));
    }
  }, []);

  useEffect(() => {
    void load();
    void loadOverview(overviewWindow);
    void loadProviderRows();
  }, [load, loadOverview, loadProviderRows, overviewWindow]);

  const providerByCode = useMemo(() => {
    const map = new Map<string, PipelineProvider>();
    for (const p of data?.providers ?? []) map.set(p.code, p);
    return map;
  }, [data]);

  // Which stages reference each provider — powers the "used in" chips in the keys section.
  const stagesByProvider = useMemo(() => {
    const map = new Map<string, string[]>();
    for (const stage of data?.stages ?? []) {
      for (const hop of stage.hops) {
        map.set(hop.provider, [...(map.get(hop.provider) ?? []), stage.label]);
      }
    }
    return map;
  }, [data]);

  const nameOf = (stageKey: string, code: string) =>
    stageKey === 'speaking.live_voice'
      ? LIVE_PROVIDERS.find((p) => p.code === code)?.name ?? code
      : providerByCode.get(code)?.name ?? code;

  const dropDraft = (key: string) =>
    setDrafts((prev) => {
      const next = { ...prev };
      delete next[key];
      return next;
    });

  const patchDraft = (key: string, fn: (d: Draft) => Draft) =>
    setDrafts((prev) => (prev[key] ? { ...prev, [key]: fn(prev[key]) } : prev));

  const moveHop = (key: string, from: number, to: number) =>
    patchDraft(key, (d) => {
      if (to < 0 || to >= d.hops.length || from === to) return d;
      const hops = d.hops.slice();
      const [item] = hops.splice(from, 1);
      hops.splice(to, 0, item);
      return { ...d, hops };
    });

  async function save(stage: PipelineStage) {
    const draft = drafts[stage.stageKey];
    if (!draft) return;
    setBusy(stage.stageKey);
    try {
      await savePipelineStage(stage.stageKey, {
        stageEnabled: draft.stageEnabled,
        hops: draft.hops,
        expectedVersion: stage.version,
        reason: draft.reason || undefined,
        confirmation: draft.confirmation || undefined,
      });
      toast.success(`${stage.label} saved. The next run uses the new order.`);
      dropDraft(stage.stageKey);
      setHistory((prev) => ({ ...prev, [stage.stageKey]: undefined }));
      await load();
    } catch (err) {
      toast.error(errorText(err));
      // A version conflict means the draft is based on an old order: reload the saved one.
      if ((err as { code?: string })?.code === 'ai_pipeline_version_conflict') {
        dropDraft(stage.stageKey);
        await load();
      }
    } finally {
      setBusy(null);
    }
  }

  async function restoreBuiltIn(stage: PipelineStage) {
    setBusy(stage.stageKey);
    try {
      await restorePipelineDefault(stage.stageKey, stage.version, 'Restored the built-in order from the Pipeline page.');
      toast.success(`${stage.label}: built-in order restored.`);
      dropDraft(stage.stageKey);
      setHistory((prev) => ({ ...prev, [stage.stageKey]: undefined }));
      await load();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  async function showHistory(stage: PipelineStage) {
    if (history[stage.stageKey]) {
      setHistory((prev) => ({ ...prev, [stage.stageKey]: undefined }));
      return;
    }
    try {
      const rows = await fetchPipelineHistory(stage.stageKey);
      setHistory((prev) => ({ ...prev, [stage.stageKey]: rows }));
    } catch (err) {
      toast.error(errorText(err));
    }
  }

  async function rollback(stage: PipelineStage, toVersion: number) {
    setBusy(stage.stageKey);
    try {
      await rollbackPipelineStage(stage.stageKey, toVersion, stage.version);
      toast.success(`${stage.label}: restored version ${toVersion} as a new version.`);
      dropDraft(stage.stageKey);
      setHistory((prev) => ({ ...prev, [stage.stageKey]: undefined }));
      await load();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  async function check(live: boolean) {
    setBusy('self-check');
    try {
      setSelfCheck(await runPipelineSelfCheck(live));
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  // Phase 2 actions: credits + subscription accounts
  async function drainAccount(account: PipelineSubscriptionAccountView, drain: boolean) {
    const label = account.name ?? account.providerCode;
    setAccountsBusy(account.providerCode);
    try {
      await drainSubscriptionAccount(account.providerCode, drain);
      toast.success(`${label} ${drain ? 'drained' : 'restored'}. The next grading run and review follow the change.`);
      await loadOverview(overviewWindow);
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setAccountsBusy(null);
    }
  }

  async function applyThreshold() {
    const percent = Number(thresholdDraft);
    if (!Number.isFinite(percent) || percent < 50 || percent > 100) {
      toast.error('Enter a switch threshold between 50 and 100 percent.');
      return;
    }
    setAccountsBusy('threshold');
    try {
      await setSubscriptionPoolThreshold(percent);
      toast.success(`New runs prefer a healthy account below ${percent}% of a window.`);
      await loadOverview(overviewWindow);
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setAccountsBusy(null);
    }
  }

  async function addGrant() {
    const amount = Number(grantForm.amount);
    if (!grantForm.providerCode || !Number.isFinite(amount) || amount <= 0) {
      toast.error('Choose a provider and a positive USD amount.');
      return;
    }
    const renewalMonths = grantForm.renewalMonths.trim() ? Number(grantForm.renewalMonths) : undefined;
    if (renewalMonths !== undefined && (!Number.isFinite(renewalMonths) || renewalMonths <= 0)) {
      toast.error('The renewal cadence must be a positive number of months.');
      return;
    }
    setGrantBusy(true);
    try {
      const input: CreditGrantInput = {
        providerCode: grantForm.providerCode,
        grantUsd: amount,
        kind: grantForm.kind,
      };
      if (grantForm.note.trim()) input.note = grantForm.note.trim();
      if (grantForm.startsAt) input.startsAt = new Date(`${grantForm.startsAt}:00Z`).toISOString();
      if (grantForm.expiresAt) input.expiresAt = new Date(`${grantForm.expiresAt}:00Z`).toISOString();
      if (renewalMonths !== undefined) input.renewalMonths = renewalMonths;
      await createCreditGrant(input);
      toast.success('Credit grant recorded. Remaining updates as grading spend accrues.');
      setGrantForm({ providerCode: '', amount: '', note: '', kind: 'api_credit', startsAt: '', expiresAt: '', renewalMonths: '' });
      await loadOverview(overviewWindow);
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setGrantBusy(false);
    }
  }

  async function saveReading(id: string) {
    const balance = Number(reading.balance);
    if (!reading.balance.trim() || !Number.isFinite(balance) || balance < 0) {
      toast.error('Enter the balance shown in the Claude Console (zero or more, in USD).');
      return;
    }
    setGrantBusy(true);
    try {
      const saved = await recordConsoleReading(id, {
        balanceUsd: balance,
        readAt: reading.readAt ? new Date(reading.readAt).toISOString() : undefined,
        organization: reading.organization.trim() || undefined,
        project: reading.project.trim() || undefined,
        grantRef: reading.grantRef.trim() || undefined,
      });
      toast.success(
        saved.anchorUsed
          ? `Console reading recorded and in use. Remaining ${fmtUsd(saved.remainingUsd ?? 0)}${saved.guardMode ? `, credit guard ${saved.guardMode}` : ''}. The balance now counts only the usage since that reading.`
          : 'Console reading recorded, but it is not anchoring the balance yet. The balance stays a ledger estimate until it does.',
      );
      setReadingId(null);
      setReading({ balance: '', readAt: '', organization: '', project: '', grantRef: '' });
      await loadOverview(overviewWindow);
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setGrantBusy(false);
    }
  }

  async function removeGrant(id: string) {
    setGrantBusy(true);
    try {
      await deleteCreditGrant(id);
      toast.success('Credit grant removed.');
      await loadOverview(overviewWindow);
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setGrantBusy(false);
    }
  }

  // Read-only probe: one cheap connection test. Keys, models and the Active switch live on AI Providers.
  async function testRow(p: AiProviderRow) {
    setRowBusy(p.id);
    try {
      const result = await testAiProvider(p.code);
      if (result.status === 'ok') toast.success(`${p.name}: connection ok (${result.latencyMs}ms).`);
      else toast.error(`${p.name}: ${result.status}${result.errorMessage ? `: ${result.errorMessage}` : ''}`);
      await loadProviderRows();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setRowBusy(null);
    }
  }

  const layoutProps = {
    title: 'AI Pipelines',
    description: 'Order, switch, fund and check the five AI pipelines. Changes apply to the next run.',
    breadcrumbs: BREADCRUMBS,
    actions: (
      <Button variant="outline" size="sm" onClick={() => void load()} aria-label="Refresh pipelines">
        <RefreshCw className="h-4 w-4" aria-hidden="true" />
        Refresh
      </Button>
    ),
  };

  if (!data) {
    return (
      <AdminSettingsLayout {...layoutProps}>
        {error ? (
          <Card surface="tinted-danger">
            <CardContent className="p-4">
              <div role="alert" className="flex items-start gap-2 text-sm text-danger-strong">
                <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
                <span>{error}</span>
              </div>
            </CardContent>
          </Card>
        ) : (
          <>
            <Skeleton className="h-32 w-full" />
            <Skeleton className="h-64 w-full" />
          </>
        )}
      </AdminSettingsLayout>
    );
  }

  const orderBanners = data.stages.filter((s) => s.apiNotFirst || s.maxDisabled);

  // The permanent order is the paid Anthropic API FIRST, then the Claude Max pool, then Gemini (owner directive
  // 2026-10-15). The promotional-credit guard therefore ACTS on the grading stages by design: it demotes the API
  // hop behind Max and finally drops it once the monthly credit runs low, so an exhausted credit can never cause
  // unexpected paid spending. The reserve demotion is idle once a Max hop already stands ahead of the API hop, but an
  // exhausted, expired or unverified credit removes the API hop wherever it stands (acceptance of 15 Dec 2026).
  const guardProvider = overview?.creditGuard?.providerCode ?? API_CODE;
  // The server sends the enum name (e.g. "Unverified"); normalise so the copy below can compare plainly.
  const guardMode = (overview?.creditGuard?.mode ?? '').toLowerCase();
  const guardDropsApi = guardMode === 'skipped' || guardMode === 'unverified';
  const guardActsOnAGradingStage = data.stages.some((s) => {
    if (s.kind !== 'grading') return false;
    let seenMax = false;
    for (const h of s.hops) {
      if (!h.enabled) continue;
      if (h.provider === guardProvider) return guardDropsApi || !seenMax;
      if (h.provider.startsWith(MAX_CODE)) seenMax = true;
    }
    return false;
  });

  const pendingSchedules = (data.schedules ?? []).filter((c) => c.status === 'pending' || c.status === 'applying').length;
  const providersReady = data.providers.filter((p) => p.isActive && (p.hasKey || p.isSubscriptionBridge)).length;
  const windowCostUsd = overview ? overview.providers.reduce((sum, p) => sum + p.costUsd, 0) : null;
  const windowLabel = OVERVIEW_WINDOWS.find((w) => w.id === overviewWindow)?.label ?? '';

  return (
    <AdminSettingsLayout {...layoutProps}>
      <KpiStrip className="sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile
          label="Permanent order"
          value={orderBanners.length === 0 ? 'In force' : `${orderBanners.length} stage${orderBanners.length === 1 ? '' : 's'} off`}
          tone={orderBanners.length === 0 ? 'success' : 'danger'}
          hint={orderBanners.length === 0 ? 'Paid API first, Max kept' : 'See the banner below'}
        />
        <KpiTile
          label="Scheduled changes"
          value={pendingSchedules}
          tone={pendingSchedules > 0 ? 'info' : 'default'}
          href="#schedules"
          hint="Pending"
        />
        <KpiTile
          label="Providers ready"
          value={`${providersReady} of ${data.providers.length}`}
          tone={providersReady === data.providers.length ? 'success' : 'warning'}
          href="#providers"
          hint="Active, with a key"
        />
        <KpiTile
          label="Est. cost"
          value={windowCostUsd === null ? 'Not available' : fmtUsd(windowCostUsd)}
          tone="primary"
          loading={!overview && !overviewError}
          href="#usage-cost"
          hint={`${windowLabel}, internally tracked`}
        />
      </KpiStrip>

      {orderBanners.length > 0 && (
        <Card surface="tinted-danger">
          <CardContent className="space-y-1 p-4 text-sm" role="status">
            <p className="flex items-center gap-2 font-semibold text-danger-strong">
              <AlertTriangle className="h-4 w-4 shrink-0" aria-hidden="true" />
              The permanent grading order is not in force
            </p>
            {orderBanners.map((s) => {
              // A pending scheduled change that puts the paid API first again is the planned end of this state.
              const apiFirstAgain = (data.schedules ?? [])
                .filter((c) => c.stageKey === s.stageKey && c.status === 'pending' && c.hops.find((h) => h.enabled)?.provider === API_CODE)
                .sort((a, b) => new Date(a.effectiveAt).getTime() - new Date(b.effectiveAt).getTime())[0];
              return (
                <p key={s.stageKey} className="text-admin-fg-default">
                  {s.label}: {s.maxDisabled ? 'Claude Max is switched off' : 'the paid Anthropic API is not the first step'}
                  {s.lastChange ? ` (version ${s.lastChange.version} by ${s.lastChange.changedBy ?? 'unknown'}, ${new Date(s.lastChange.at).toLocaleString()})` : ''}.
                  {apiFirstAgain
                    ? ` A scheduled change puts the Anthropic API first again on ${new Date(apiFirstAgain.effectiveAt).toLocaleString()}.`
                    : ' Use “Restore built-in order” to put the Anthropic API first and Claude Max back in the chain.'}
                </p>
              );
            })}
          </CardContent>
        </Card>
      )}

      <ScheduleSection
        schedules={data.schedules ?? []}
        stages={data.stages}
        nameOf={nameOf}
        drafts={drafts}
        disableMaxConfirmation={data.disableMaxConfirmation}
        onChanged={load}
      />

      <SettingsSection
        id="guide"
        title="How to manage AI pipelines"
        description="Step-by-step guide to the pipelines, switches, priorities and cost figures."
      >
        <PipelineGuide
          stages={data.stages}
          providerNames={Object.fromEntries(data.providers.map((p) => [p.code, p.name]))}
        />
      </SettingsSection>

      {data.stages.map((stage) => {
        const draft = drafts[stage.stageKey] ?? toDraft(stage);
        const dirty = signature(draft.stageEnabled, draft.hops) !== signature(stage.stageEnabled, stage.hops);
        const live = stage.kind === 'voice';
        const usedCodes = new Set(draft.hops.map((h) => h.provider));
        const addable = live
          ? LIVE_PROVIDERS.filter((p) => !usedCodes.has(p.code)).map((p) => ({ value: p.code, label: p.name }))
          : data.providers.filter((p) => !usedCodes.has(p.code)).map((p) => ({ value: p.code, label: p.name }));
        const disablesMax =
          stage.kind === 'grading' &&
          stage.hops.some((h) => h.provider === MAX_CODE && h.enabled) &&
          !draft.hops.some((h) => h.provider === MAX_CODE && h.enabled);
        const savedHops = new Set(stage.hops.filter((h) => h.enabled).map((h) => `${h.provider}|${h.model ?? ''}`));
        const revisions = history[stage.stageKey];

        return (
          <SettingsSection
            key={stage.stageKey}
            id={stage.stageKey}
            title={stage.label}
            description={
              stage.kind === 'grading'
                ? 'Steps run in this order; if one fails, the same grade moves to the next enabled step.'
                : stage.kind === 'reviewer'
                  ? 'Second reader of a finished grade, with its own switch and order.'
                  : 'New sessions use this order; running sessions are not interrupted.'
            }
            actions={
              <div className="flex flex-wrap items-center gap-2">
                <Badge variant="muted">v{stage.version}</Badge>
                {stage.source !== 'Saved' && <Badge variant="warning">{stage.source === 'LastKnownGood' ? 'Last known good' : 'Initial default'}</Badge>}
                {dirty && <Badge variant="info">Unsaved</Badge>}
              </div>
            }
          >
            <dl className="mb-4 grid gap-3 text-sm sm:grid-cols-2">
              <div>
                <dt className="flex items-center gap-1 text-2xs font-semibold uppercase tracking-wider text-admin-fg-muted">
                  Next run starts on
                  <InfoTip label="Next run starts on">
                    The first step that is on and ready (active provider with a key). The next run starts here; if it
                    fails, the work moves down the list.
                  </InfoTip>
                </dt>
                <dd className="mt-1 font-medium text-admin-fg-strong">{stage.nextRunStartsOn ? nameOf(stage.stageKey, stage.nextRunStartsOn) : 'Nothing usable'}</dd>
              </div>
              {!live && (
                <div>
                  <dt className="flex items-center gap-1 text-2xs font-semibold uppercase tracking-wider text-admin-fg-muted">
                    Last served by
                    <InfoTip label="Last served by">
                      Provider and model of the most recent successful call, from the call record. Use it to confirm a
                      change took effect.
                    </InfoTip>
                  </dt>
                  <dd className="mt-1 text-admin-fg-default">
                    {stage.lastServed
                      ? `${nameOf(stage.stageKey, stage.lastServed.providerId ?? '')}${stage.lastServed.model ? ` (${stage.lastServed.model})` : ''}, ${new Date(stage.lastServed.createdAt).toLocaleString()}`
                      : 'No successful call recorded yet'}
                  </dd>
                </div>
              )}
            </dl>

            {!live && (
              <ModelCheck
                stage={stage}
                hops={draft.hops}
                nameOf={(code) => nameOf(stage.stageKey, code)}
                onUseApproved={(index) =>
                  patchDraft(stage.stageKey, (d) => ({
                    ...d,
                    hops: d.hops.map((h, i) => (i === index ? { ...h, model: stage.approvedClaudeModel ?? h.model } : h)),
                  }))}
              />
            )}

            {stage.kind === 'grading' && (
              <div className="mb-4 flex flex-wrap items-end gap-3">
                <NativeSelect
                  label="Grading effort"
                  value={draft.hops.find((h) => h.enabled)?.effort ?? draft.hops[0]?.effort ?? ''}
                  options={EFFORT_OPTIONS}
                  onChange={(e) =>
                    patchDraft(stage.stageKey, (d) => ({
                      ...d,
                      // ONE effort for the whole stage: every step grades at it.
                      hops: d.hops.map((h) => ({ ...h, effort: e.target.value || null })),
                    }))
                  }
                  wrapperClassName="w-48"
                />
                <InfoTip label="grading effort">
                  One effort for the whole stage: every step below grades at it, so the same candidate is never graded
                  at a different depth depending on which route served the run. The Claude API and the Claude Max
                  sidecar both run at it. &ldquo;Max&rdquo; can spend the whole answer budget and answer nothing; the
                  sidecar then retries once at the safe effort instead of failing the grade.
                </InfoTip>
              </div>
            )}

            {stage.kind === 'reviewer' && (
              <div className="mb-4 flex items-center gap-3">
                <Switch
                  checked={draft.stageEnabled}
                  onCheckedChange={(checked) => patchDraft(stage.stageKey, (d) => ({ ...d, stageEnabled: checked }))}
                  aria-label={`${stage.label} on or off`}
                />
                <span className="text-sm text-admin-fg-default">
                  {draft.stageEnabled ? 'Reviewer is on' : 'Reviewer is off: grades are published on the first grader alone'}
                </span>
                <InfoTip label="the reviewer switch">
                  Off: grades publish on the first grader alone and no review cost is spent. On: every finished grade
                  is re-read by the first working step below. Press Save order to apply.
                </InfoTip>
              </div>
            )}

            <ol className="space-y-2" aria-label={`${stage.label} order`}>
              {draft.hops.map((hop, index) => {
                const saved = stage.hops.find((h) => h.provider === hop.provider);
                const provider = providerByCode.get(hop.provider);
                const newlyEnabled = hop.enabled && !savedHops.has(`${hop.provider}|${hop.model ?? ''}`) && !live;
                return (
                  <HopRow
                    key={hop.provider}
                    index={index}
                    count={draft.hops.length}
                    onMove={(to) => moveHop(stage.stageKey, index, to)}
                  >
                    <div className="min-w-0 flex-1 space-y-2">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="font-medium text-admin-fg-strong">{index + 1}. {nameOf(stage.stageKey, hop.provider)}</span>
                        {saved ? statusBadge(saved.status) : <Badge variant="info">New</Badge>}
                        {provider?.isSubscriptionBridge && <Badge variant="muted">Subscription</Badge>}
                        {provider && !provider.hasKey && !provider.isSubscriptionBridge && <Badge variant="warning">No key</Badge>}
                      </div>
                      {!live && (
                        <div className="grid gap-2 sm:grid-cols-3">
                          <Input
                            label="Model"
                            value={hop.model ?? ''}
                            placeholder={provider?.defaultModel || 'provider default'}
                            onChange={(e) => patchDraft(stage.stageKey, (d) => ({ ...d, hops: d.hops.map((h, i) => (i === index ? { ...h, model: e.target.value || null } : h)) }))}
                          />
                          <Input
                            label="Attempts"
                            type="number"
                            min={1}
                            max={4}
                            value={hop.attempts}
                            onChange={(e) => patchDraft(stage.stageKey, (d) => ({ ...d, hops: d.hops.map((h, i) => (i === index ? { ...h, attempts: Number(e.target.value) || 1 } : h)) }))}
                          />
                          <Input
                            label="Seconds per attempt"
                            type="number"
                            min={10}
                            max={1500}
                            value={hop.budgetSeconds}
                            onChange={(e) => patchDraft(stage.stageKey, (d) => ({ ...d, hops: d.hops.map((h, i) => (i === index ? { ...h, budgetSeconds: Number(e.target.value) || 10 } : h)) }))}
                          />
                        </div>
                      )}
                      {!live && (
                        <p className="flex items-center gap-1 text-2xs text-admin-fg-muted">
                          Model, attempts and time limit
                          <InfoTip label="model, attempts and time limit">
                            Model: the exact id sent to the provider (blank = approved default). Attempts: tries before
                            the work moves to the next step (1 to 4). Seconds per attempt: the longest one try may take
                            before it counts as a failure.
                          </InfoTip>
                        </p>
                      )}
                      {newlyEnabled && (
                        <Input
                          label="Benchmark run id (required for a model that leaves Claude)"
                          value={hop.benchmarkRunId ?? ''}
                          onChange={(e) => patchDraft(stage.stageKey, (d) => ({ ...d, hops: d.hops.map((h, i) => (i === index ? { ...h, benchmarkRunId: e.target.value || null } : h)) }))}
                        />
                      )}
                    </div>
                    <div className="flex items-center gap-2">
                      <Switch
                        checked={hop.enabled}
                        onCheckedChange={(checked) => patchDraft(stage.stageKey, (d) => ({ ...d, hops: d.hops.map((h, i) => (i === index ? { ...h, enabled: checked } : h)) }))}
                        aria-label={`${nameOf(stage.stageKey, hop.provider)} on or off`}
                      />
                      <InfoTip label="the step switch">
                        Turns this provider on or off in THIS pipeline only; an off step is never called. To switch it
                        off everywhere, use Active on AI Providers. Press Save order to apply.
                      </InfoTip>
                      <Button
                        variant="ghost"
                        size="sm"
                        aria-label={`Remove ${nameOf(stage.stageKey, hop.provider)} from this stage`}
                        onClick={() => patchDraft(stage.stageKey, (d) => ({ ...d, hops: d.hops.filter((_, i) => i !== index) }))}
                      >
                        Remove
                      </Button>
                    </div>
                  </HopRow>
                );
              })}
            </ol>

            {addable.length > 0 && (
              <div className="mt-3 flex flex-wrap items-end gap-2">
                <NativeSelect
                  label="Add a step"
                  placeholder="Choose a provider"
                  value=""
                  options={addable}
                  onChange={(e) => {
                    const code = e.target.value;
                    if (!code) return;
                    const p = providerByCode.get(code);
                    patchDraft(stage.stageKey, (d) => ({
                      ...d,
                      hops: [...d.hops, { provider: code, model: null, enabled: false, attempts: live ? 1 : 1, budgetSeconds: live ? 0 : 300, effort: d.hops[0]?.effort ?? null, benchmarkRunId: null }],
                    }));
                    if (p && !p.isActive) toast.info(`${p.name} is not active yet. Activate it under Providers before enabling the step.`);
                  }}
                />
                <Plus className="mb-3 h-4 w-4 text-admin-fg-muted" aria-hidden="true" />
              </div>
            )}

            {disablesMax && (
              <div className="mt-4 rounded-admin-lg border border-admin-danger p-3">
                <p className="mb-2 text-sm text-admin-fg-default">
                  You are switching Claude Max off in this stage. Type <strong>{data.disableMaxConfirmation}</strong> to confirm.
                </p>
                <Input
                  label="Confirmation"
                  value={draft.confirmation}
                  onChange={(e) => patchDraft(stage.stageKey, (d) => ({ ...d, confirmation: e.target.value }))}
                />
              </div>
            )}

            <div className="mt-4 grid gap-3 sm:grid-cols-[1fr_auto] sm:items-end">
              <Input
                label="Reason (kept in the history)"
                value={draft.reason}
                onChange={(e) => patchDraft(stage.stageKey, (d) => ({ ...d, reason: e.target.value }))}
              />
              <div className="flex flex-wrap gap-2">
                <Button onClick={() => void save(stage)} disabled={!dirty || busy === stage.stageKey}>
                  Save order
                </Button>
                <InfoTip label="Save order">
                  Saves the order and switches as a new version. It applies to the next grade or session on every
                  server; runs in progress finish on their old order.
                </InfoTip>
                <Button
                  variant="outline"
                  disabled={!dirty}
                  onClick={() => dropDraft(stage.stageKey)}
                >
                  Discard
                </Button>
              </div>
            </div>

            <div className="mt-3 flex flex-wrap gap-2">
              <Button variant="ghost" size="sm" disabled={busy === stage.stageKey} onClick={() => void restoreBuiltIn(stage)}>
                <RotateCcw className="h-4 w-4" aria-hidden="true" />
                Restore built-in order
              </Button>
              <InfoTip label="Restore built-in order">
                Resets this stage to its built-in order and saves it as a new version. The previous order stays in
                History, so this can be undone.
              </InfoTip>
              <Button variant="ghost" size="sm" onClick={() => void showHistory(stage)}>
                <History className="h-4 w-4" aria-hidden="true" />
                {revisions ? 'Hide history' : 'History'}
              </Button>
              <InfoTip label="History and restore">
                Every saved version with who, when and why. Restore this brings an older order back as a new version;
                nothing is deleted.
              </InfoTip>
            </div>

            {revisions && (
              <ul className="mt-3 space-y-2 text-sm" aria-label={`${stage.label} history`}>
                {revisions.map((r) => (
                  <li key={r.version} className="flex flex-wrap items-center justify-between gap-2 rounded-admin-lg border border-admin-border p-2">
                    <span className="min-w-0 text-admin-fg-default">
                      <strong>v{r.version}</strong> {r.kind}, {r.changedBy ?? 'system'}, {new Date(r.at).toLocaleString()}
                      <span className="block text-admin-fg-muted">
                        {r.hops.map((h) => `${nameOf(stage.stageKey, h.provider)}${h.enabled ? '' : ' (off)'}`).join(' > ')}
                        {r.reason ? ` | ${r.reason}` : ''}
                      </span>
                    </span>
                    {r.version !== stage.version && (
                      <Button variant="outline" size="sm" disabled={busy === stage.stageKey} onClick={() => void rollback(stage, r.version)}>
                        Restore this
                      </Button>
                    )}
                  </li>
                ))}
              </ul>
            )}
          </SettingsSection>
        );
      })}

      <PaperIntakePanel />

      <CategoryHeading
        index={1}
        tone="api"
        title="API Costs (USD)"
        description="Cost of every paid API request by provider and stage. Estimates from reported tokens at list prices, not invoices; a subscription route shows $0."
      />

      <CostBreakdownPanel />

      <SettingsSection
        id="usage-cost"
        title="Usage by provider"
        description="Calls and list-price cost estimates for every AI feature. Call counts are exact; USD is an internal estimate and a subscription route shows $0."
        actions={
          <Tabs
            tabs={OVERVIEW_WINDOWS}
            activeTab={overviewWindow}
            onChange={(id) => setOverviewWindow(id as OverviewWindow)}
            ariaLabel="Usage window"
          />
        }
      >
        {overviewError ? (
          <Card surface="tinted-danger">
            <CardContent className="p-4 text-sm text-danger-strong" role="alert">{overviewError}</CardContent>
          </Card>
        ) : !overview ? (
          <Skeleton className="h-40 w-full" />
        ) : (
          <div className="space-y-4">
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead>
                  <tr className="text-start text-2xs uppercase tracking-wider text-admin-fg-muted">
                    <th className="px-3 py-2 text-start">Provider</th>
                    <th className="px-3 py-2 text-start">Calls</th>
                    <th className="px-3 py-2 text-start">Tokens</th>
                    <th className="px-3 py-2 text-start">USD (est.)</th>
                    <th className="px-3 py-2 text-start">By stage</th>
                  </tr>
                </thead>
                <tbody>
                  {overview.providers.length === 0 && (
                    <tr><td colSpan={5} className="px-3 py-3 text-admin-fg-muted">No AI calls in this window.</td></tr>
                  )}
                  {overview.providers.map((p) => (
                    <tr key={p.providerId} className="border-t border-admin-border align-top">
                      <td className="px-3 py-2 font-medium text-admin-fg-strong">
                        {providerByCode.get(p.providerId)?.name ?? p.providerId}
                        <span className="block text-2xs text-admin-fg-muted">{p.providerId}</span>
                      </td>
                      <td className="px-3 py-2">
                        {p.calls.toLocaleString()}
                        <span className="block text-2xs text-admin-fg-muted">{p.successes.toLocaleString()} ok · {p.failures.toLocaleString()} failed</span>
                      </td>
                      <td className="px-3 py-2">
                        {fmtTokens(p.promptTokens + p.completionTokens)}
                        <span className="block text-2xs text-admin-fg-muted">{fmtTokens(p.promptTokens)} in · {fmtTokens(p.completionTokens)} out</span>
                      </td>
                      <td className="px-3 py-2 tabular-nums">{fmtUsd(p.costUsd)}</td>
                      <td className="px-3 py-2">
                        <span className="flex flex-wrap gap-1">
                          {p.stages.map((s) => (
                            <Badge key={s.bucket} variant={s.bucket === 'other' ? 'muted' : 'info'}>
                              {BUCKET_LABELS[s.bucket] ?? s.bucket}: {s.calls.toLocaleString()} · {fmtUsd(s.costUsd)}
                            </Badge>
                          ))}
                          {p.stages.length === 0 && <span className="text-2xs text-admin-fg-muted">No stages</span>}
                        </span>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <p className="text-2xs text-admin-fg-muted">
              Live voice sessions:{' '}
              {overview.liveVoiceSessions.length === 0
                ? 'none'
                : overview.liveVoiceSessions.map((lv) => `${lv.provider === 'openai' ? 'OpenAI' : lv.provider === 'gemini' ? 'Gemini' : lv.provider}: ${lv.sessions.toLocaleString()}`).join(', ')}
              . Live voice audio is priced from connected minutes in Cost by stage above. All USD figures are internal
              estimates, not provider billing.
            </p>
          </div>
        )}
      </SettingsSection>

      <CategoryHeading
        index={2}
        tone="subscription"
        title="Subscription Usage (%)"
        description="How much of each subscription we use, to decide when to switch accounts or fall back to the paid API. Never a charge; an unmeasurable percentage shows Unknown."
      />

      <SubscriptionUsagePanel
        claudeMax={overview?.claudeMax}
        codex={overview?.codexReviewer}
        accounts={overview?.subscriptionAccounts}
        reviewerPerformance={overview?.reviewerPerformance}
      />

      <SettingsSection
        id="subscriptions"
        title="Subscriptions"
        description="Consumer subscriptions publish no usage API; figures come from our sidecar counters or an internal estimate."
      >
        {!overview ? (
          <Skeleton className="h-32 w-full" />
        ) : (
          <div className="grid gap-4 lg:grid-cols-2">
            <Card>
              <CardContent className="space-y-3 p-4">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <p className="font-semibold text-admin-fg-strong">Claude Max 20x (grading)</p>
                  <UsageSourceBadge source={overview.claudeMax.source} />
                </div>
                <QuotaBar
                  pct={overview.claudeMax.utilizationPct}
                  used={overview.claudeMax.weeklyTokensUsed}
                  cap={overview.claudeMax.weeklyTokenCap}
                  unitLabel="tokens this week"
                />
                <dl className="grid gap-2 text-sm sm:grid-cols-2">
                  <div>
                    <dt className="text-2xs uppercase tracking-wider text-admin-fg-muted">Resets</dt>
                    <dd>{overview.claudeMax.resetsAt ? new Date(overview.claudeMax.resetsAt).toLocaleString() : 'rolling week'}</dd>
                  </div>
                  <div>
                    <dt className="text-2xs uppercase tracking-wider text-admin-fg-muted">Last 7 days split</dt>
                    <dd>Writing {fmtTokens(overview.claudeMax.writingTokens7d)} · Speaking {fmtTokens(overview.claudeMax.speakingTokens7d)}</dd>
                  </div>
                </dl>
                <p className="text-2xs text-admin-fg-muted">
                  &ldquo;{overview.claudeMax.source === 'reported' ? 'Reported by our bridge' : overview.claudeMax.source === 'estimated' ? 'Estimated internally from usage rows' : 'Unknown: bridge unreachable'}&rdquo;.
                  The weekly cap is an operator-set safety budget, not an Anthropic number.
                </p>
              </CardContent>
            </Card>

            <Card>
              <CardContent className="space-y-3 p-4">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <p className="font-semibold text-admin-fg-strong">ChatGPT / Codex (reviewer)</p>
                  <UsageSourceBadge source={overview.codexReviewer.source} />
                </div>
                <QuotaBar
                  pct={overview.codexReviewer.utilizationPct}
                  used={overview.codexReviewer.inputTokensThisWeek + overview.codexReviewer.outputTokensThisWeek}
                  cap={null}
                  unitLabel="tokens this week"
                />
                <dl className="grid gap-2 text-sm sm:grid-cols-2">
                  <div>
                    <dt className="text-2xs uppercase tracking-wider text-admin-fg-muted">Requests this week</dt>
                    <dd>{overview.codexReviewer.requestsThisWeek.toLocaleString()}</dd>
                  </div>
                  <div>
                    <dt className="text-2xs uppercase tracking-wider text-admin-fg-muted">Week started</dt>
                    <dd>{overview.codexReviewer.weekStartedAt ? new Date(overview.codexReviewer.weekStartedAt).toLocaleString() : 'Not started'}</dd>
                  </div>
                </dl>
                <div className="space-y-2">
                  {overview.codexReviewer.queue.length === 0 ? (
                    <p className="text-2xs text-admin-fg-muted">No reviewer activity recorded yet in this process.</p>
                  ) : (
                    overview.codexReviewer.queue.map((q) => (
                      <div key={q.assessmentType} className="rounded-admin-lg border border-admin-border p-2 text-sm">
                        <p className="font-medium capitalize text-admin-fg-strong">{q.assessmentType}</p>
                        <p className="text-2xs text-admin-fg-muted">
                          in flight {q.inFlight} · reviews {q.completed} · codex ok {q.codexSuccess}/{q.codexTotal} · quota hits {q.codexQuota} · timeouts {q.codexTimeout} · API fallbacks {q.apiFallbacks}
                          {q.lastFallbackReason ? ` · last fallback: ${q.lastFallbackReason}` : ''}
                        </p>
                      </div>
                    ))
                  )}
                </div>
              </CardContent>
            </Card>
          </div>
        )}
      </SettingsSection>

      <SettingsSection
        id="accounts"
        title="Subscription accounts"
        description="Accounts rotate within their own group at the switch threshold or after a quota error. The saved order is never rewritten; Claude Max stays in every grading run. A Codex account can use a pasted access token instead of its stored login; the login stays as the fallback."
        actions={
          <div className="flex flex-wrap items-end gap-2">
            <Input
              label="Switch at"
              type="number"
              min={50}
              max={100}
              value={thresholdDraft}
              onChange={(e) => setThresholdDraft(e.target.value)}
              className="w-28"
            />
            <Button size="sm" disabled={accountsBusy !== null} onClick={() => void applyThreshold()}>
              {accountsBusy === 'threshold' ? 'Saving…' : 'Apply'}
            </Button>
          </div>
        }
      >
        {!overview ? (
          <Skeleton className="h-40 w-full" />
        ) : (
          <div className="space-y-4">
            <div className="flex flex-wrap items-center gap-2 text-2xs text-admin-fg-muted">
              <Badge variant={overview.subscriptionPool.switchPercent >= 90 ? 'danger' : 'warning'}>
                switch at {overview.subscriptionPool.switchPercent}%
              </Badge>
              <span>A quota error parks one account for {overview.subscriptionPool.cooldownFloorMinutes} minutes or until its reset.</span>
              <span>State refreshed every {overview.subscriptionPool.refreshSeconds}s.</span>
            </div>

            {overview.subscriptionAccounts.length === 0 ? (
              <Card>
                <CardContent className="p-4 text-sm text-admin-fg-muted">
                  No subscription account has reported yet.
                </CardContent>
              </Card>
            ) : (
              <div className="grid gap-4 lg:grid-cols-3">
                {overview.subscriptionAccounts.map((account) => (
                  <SubscriptionAccountCard
                    key={account.providerCode}
                    account={account}
                    busy={accountsBusy === account.providerCode}
                    onDrain={(next) => void drainAccount(account, next)}
                    onTokenChanged={() => loadOverview(overviewWindow)}
                  />
                ))}
              </div>
            )}
          </div>
        )}
      </SettingsSection>

      <SettingsSection
        id="credits"
        title="Credits & grants"
        description="Enter promotional credits or top-ups. A newer grant on the same provider replaces the older one from its own start (credit left on the older one is forfeited, never carried over), and each call is counted once. Remaining is a ledger estimate until you record the balance shown in the Claude Console on the grant. $500 is a usage-tier ceiling, not credit."
        actions={
          <div className="flex flex-wrap items-end gap-2">
            <NativeSelect
              label="Provider"
              placeholder="Choose provider"
              value={grantForm.providerCode}
              options={(providerRows.length > 0 ? providerRows.map((p) => ({ value: p.code, label: p.name })) : (data?.providers ?? []).map((p) => ({ value: p.code, label: p.name })))}
              onChange={(e) => setGrantForm((f) => ({ ...f, providerCode: e.target.value }))}
            />
            <NativeSelect
              label="Kind"
              value={grantForm.kind}
              options={[
                { value: 'api_credit', label: 'API credit (drives the paid-API guard)' },
                { value: 'session_credit', label: 'Cloud Session Credits (kept separate)' },
              ]}
              onChange={(e) => setGrantForm((f) => ({ ...f, kind: e.target.value as 'api_credit' | 'session_credit' }))}
            />
            <Input
              label="Amount (USD)"
              type="number"
              min={0}
              step="0.01"
              value={grantForm.amount}
              onChange={(e) => setGrantForm((f) => ({ ...f, amount: e.target.value }))}
            />
            <Input
              label="Starts (UTC, optional)"
              type="datetime-local"
              value={grantForm.startsAt}
              onChange={(e) => setGrantForm((f) => ({ ...f, startsAt: e.target.value }))}
            />
            <Input
              label="Expires (UTC, optional)"
              type="datetime-local"
              value={grantForm.expiresAt}
              onChange={(e) => setGrantForm((f) => ({ ...f, expiresAt: e.target.value }))}
            />
            <Input
              label="Renew every (months)"
              type="number"
              min={1}
              step="1"
              placeholder="e.g. 1"
              value={grantForm.renewalMonths}
              onChange={(e) => setGrantForm((f) => ({ ...f, renewalMonths: e.target.value }))}
            />
            <Input
              label="Note"
              value={grantForm.note}
              placeholder="e.g. Max 20x monthly API credit"
              onChange={(e) => setGrantForm((f) => ({ ...f, note: e.target.value }))}
            />
            <Button size="sm" disabled={grantBusy || !grantForm.providerCode} onClick={() => void addGrant()}>
              <Plus className="h-4 w-4" aria-hidden="true" />
              Add grant
            </Button>
          </div>
        }
      >
        {!overview ? (
          <Skeleton className="h-24 w-full" />
        ) : overview.credits.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">No credit grants yet.</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full text-sm">
              <thead>
                <tr className="text-start text-2xs uppercase tracking-wider text-admin-fg-muted">
                  <th className="px-3 py-2 text-start">Provider</th>
                  <th className="px-3 py-2 text-start">Kind</th>
                  <th className="px-3 py-2 text-start">Grant</th>
                  <th className="px-3 py-2 text-start">Remaining</th>
                  <th className="px-3 py-2 text-start">Dates</th>
                  <th className="px-3 py-2 text-start"><span className="sr-only">Actions</span></th>
                </tr>
              </thead>
              <tbody>
                {overview.credits.map((c) => {
                  const exhausted = c.live !== false && c.remainingUsd !== null && c.remainingUsd <= 0;
                  const history = c.live === false;
                  return (
                    <Fragment key={c.id}>
                    <tr className="border-t border-admin-border">
                      <td className="px-3 py-2">
                        {providerByCode.get(c.providerCode)?.name ?? c.providerCode}
                        {c.note ? <span className="block text-2xs text-admin-fg-muted">{c.note}</span> : null}
                      </td>
                      <td className="px-3 py-2">
                        <Badge variant={c.kind === 'session_credit' ? 'muted' : 'info'}>
                          {c.kind === 'session_credit' ? 'Cloud Session Credits' : 'API credit'}
                        </Badge>
                      </td>
                      <td className="px-3 py-2 tabular-nums">
                        {fmtUsd(c.grantUsd)}
                        <span className="block text-2xs text-admin-fg-muted">{fmtUsd(c.spentSinceStartUsd)} counted in this grant&apos;s window</span>
                        {c.uncoveredUsd ? (
                          <span className="block text-2xs text-danger-strong">{fmtUsd(c.uncoveredUsd)} beyond the grant (payable)</span>
                        ) : null}
                      </td>
                      <td className="px-3 py-2 tabular-nums">
                        {c.superseded ? (
                          <Badge variant="muted">Replaced by a newer grant</Badge>
                        ) : c.expired ? (
                          <Badge variant="muted">Expired</Badge>
                        ) : exhausted ? (
                          <Badge variant="warning">Exhausted</Badge>
                        ) : (
                          <span>{fmtUsd(c.remainingUsd ?? 0)}</span>
                        )}
                        {history && c.forfeitedUsd ? (
                          <span className="block text-2xs text-admin-fg-muted">{fmtUsd(c.forfeitedUsd)} forfeited, not carried over</span>
                        ) : null}
                        {!history && c.kind === 'api_credit' ? (
                          <span className="block text-2xs text-admin-fg-muted">
                            {c.basis === 'console_anchored' ? 'Console-anchored' : 'Ledger estimate, not Console-verified'}
                          </span>
                        ) : null}
                        {c.consoleAgeHours != null ? (
                          <span className="block text-2xs text-admin-fg-muted">
                            Last verified {Math.floor(c.consoleAgeHours)} h ago{' '}
                            {c.consoleStale ? <Badge variant="warning">Stale</Badge> : null}
                          </span>
                        ) : null}
                        {c.consoleBalanceUsd != null && c.consoleBalanceAt ? (
                          <span className="block text-2xs text-admin-fg-muted">
                            Console {fmtUsd(c.consoleBalanceUsd)} at {new Date(c.consoleBalanceAt).toLocaleString()}
                            {c.consoleDeltaUsd != null ? ` (ledger was ${fmtUsd(Math.abs(c.consoleDeltaUsd))} ${c.consoleDeltaUsd >= 0 ? 'higher' : 'lower'})` : ''}
                          </span>
                        ) : null}
                        {c.consoleOrganization || c.consoleProject || c.consoleGrantRef ? (
                          <span className="block text-2xs text-admin-fg-muted">
                            {[c.consoleOrganization, c.consoleProject, c.consoleGrantRef].filter(Boolean).join(' / ')}
                          </span>
                        ) : null}
                      </td>
                      <td className="px-3 py-2">
                        Since {fmtUtc(c.startsAt)}
                        <span className="block text-2xs text-admin-fg-muted">
                          {c.expiresAt
                            ? `Expires ${fmtUtc(c.expiresAt)}${c.renewalMonths ? ` · renewal (every ${c.renewalMonths} mo) not confirmed until a new grant is recorded` : ''}`
                            : c.renewalMonths
                              ? `Renewal (every ${c.renewalMonths} mo) not confirmed until a new grant is recorded`
                              : 'No expiry'}
                        </span>
                      </td>
                      <td className="px-3 py-2">
                        {c.kind === 'api_credit' && !history ? (
                          <Button variant="outline" size="sm" disabled={grantBusy} onClick={() => setReadingId(readingId === c.id ? null : c.id)}>
                            Console reading
                          </Button>
                        ) : null}
                        <Button variant="ghost" size="sm" aria-label={`Remove ${c.providerCode} grant`} disabled={grantBusy} onClick={() => void removeGrant(c.id)}>
                          <Trash2 className="h-4 w-4" aria-hidden="true" />
                        </Button>
                      </td>
                    </tr>
                    {readingId === c.id ? (
                      <tr className="border-t border-admin-border bg-admin-bg-subtle">
                        <td colSpan={6} className="px-3 py-3">
                          <div className="flex flex-wrap items-end gap-2">
                            <Input
                              label="Console balance (USD)"
                              type="number"
                              min={0}
                              step="0.01"
                              value={reading.balance}
                              onChange={(e) => setReading((r) => ({ ...r, balance: e.target.value }))}
                            />
                            <Input
                              label="Read at (blank = now)"
                              type="datetime-local"
                              value={reading.readAt}
                              onChange={(e) => setReading((r) => ({ ...r, readAt: e.target.value }))}
                            />
                            <Input
                              label="Organization"
                              value={reading.organization}
                              onChange={(e) => setReading((r) => ({ ...r, organization: e.target.value }))}
                            />
                            <Input
                              label="Project / workspace"
                              value={reading.project}
                              onChange={(e) => setReading((r) => ({ ...r, project: e.target.value }))}
                            />
                            <Input
                              label="Console grant ref"
                              value={reading.grantRef}
                              onChange={(e) => setReading((r) => ({ ...r, grantRef: e.target.value }))}
                            />
                            <Button size="sm" disabled={grantBusy} onClick={() => void saveReading(c.id)}>
                              Record reading
                            </Button>
                          </div>
                          <p className="mt-2 text-2xs text-admin-fg-muted">
                            Read the organization credit balance in the Claude Console, then enter it with the time you read it.
                            The balance then counts only the usage recorded since that reading. Nothing is purchased and no routing changes.
                          </p>
                        </td>
                      </tr>
                    ) : null}
                    </Fragment>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
        {overview?.creditGuard?.active && !guardActsOnAGradingStage ? (
          <p className="mt-3 rounded-md border border-admin-border bg-admin-bg-subtle px-3 py-2 text-sm text-admin-fg-default" role="status">
            <strong className="font-semibold">Credit guard standing down</strong>: a Claude Max hop already stands ahead
            of the {overview.creditGuard.providerCode} step in the saved order, so the API is an ordinary paid fallback
            there and the guard does not reorder it. Balance: {fmtUsd(overview.creditGuard.remainingUsd)} of{' '}
            {fmtUsd(overview.creditGuard.grantUsd)}.
          </p>
        ) : null}
        {overview?.creditGuard?.active && guardActsOnAGradingStage ? (
          <p className="mt-3 rounded-md border border-[var(--admin-warning-tint-strong)] bg-admin-warning-tint px-3 py-2 text-sm text-admin-fg" role="status">
            <strong className="font-semibold">Credit guard {guardMode}:</strong>{' '}
            {guardMode === 'unverified' && overview.creditGuard.consoleStale && overview.creditGuard.grantId ? (
              <>
                The API-credit balance was last verified {Math.floor(overview.creditGuard.consoleAgeHours ?? 0)} h ago, past the
                credit reading maximum age, so the {overview.creditGuard.providerCode} hop is left out of grading and reviewer
                runs and Claude Max, then Gemini, serve. Recording a fresh Console reading brings the API back first on the next run.
              </>
            ) : guardMode === 'unverified' ? (
              <>
                No verifiable API-credit grant is recorded, so the {overview.creditGuard.providerCode} hop is left out of
                grading and reviewer runs and Claude Max, then Gemini, serve. An unverifiable balance is never treated
                as free credit. Recording a grant with usable credit under Credits &amp; entitlements brings the API back
                first on the next run, with no other step.
              </>
            ) : (
              <>
                API credit {fmtUsd(overview.creditGuard.remainingUsd)} remaining of{' '}
                {fmtUsd(overview.creditGuard.grantUsd)} is at or below the{' '}
                {guardMode === 'skipped'
                  ? `floor (${fmtUsd(overview.creditGuard.floorUsd)})`
                  : `reserve (${fmtUsd(overview.creditGuard.reserveUsd)})`}
                {overview.creditGuard.grantExpiresAt && new Date(overview.creditGuard.grantExpiresAt) <= new Date()
                  ? ' or the grant has expired'
                  : ''}
                , so the {overview.creditGuard.providerCode} grading hop{' '}
                {guardMode === 'skipped'
                  ? 'is left out of grading and reviewer runs and'
                  : 'runs after the Claude Max subscription instead of first, and'}{' '}
                Claude Max is effectively primary. The saved order is unchanged, and a newly recorded grant restores API-first by itself.
              </>
            )}
          </p>
        ) : null}
      </SettingsSection>

      <SettingsSection
        id="entitlements"
        title="Credits & entitlements"
        description="API credits and Cloud Session Credits are reported separately and never summed. Figures are computed from your grants minus tracked spend, not provider-verified."
      >
        <CreditEntitlementsPanel
          entitlements={overview?.entitlements}
          onProbed={() => void loadOverview(overviewWindow)}
        />
      </SettingsSection>

      <SettingsSection
        id="providers"
        title="Keys & providers"
        description="Read-only summary of each provider. Add keys, change models and switch providers on AI Providers."
        actions={
          <div className="flex items-center gap-2">
            <InfoTip label="Keys and providers">
              Active is the GLOBAL switch: off means every pipeline and AI feature skips the provider. A step switch
              affects one pipeline only. Test makes one cheap call to confirm the key and model; it changes nothing.
              Subscription bridges have no API key; their auth lives in the sidecar containers.
            </InfoTip>
            <Button asChild variant="primary" size="sm">
              <Link href="/admin/ai-providers">Manage on AI Providers</Link>
            </Button>
            <Button variant="outline" size="sm" onClick={() => void loadProviderRows()} aria-label="Refresh providers">
              <RefreshCw className="h-4 w-4" aria-hidden="true" />
              Refresh
            </Button>
          </div>
        }
      >
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead>
              <tr className="text-start text-2xs uppercase tracking-wider text-admin-fg-muted">
                <th className="px-3 py-2 text-start">Provider</th>
                <th className="px-3 py-2 text-start">Key</th>
                <th className="px-3 py-2 text-start">Model</th>
                <th className="px-3 py-2 text-start">Connection</th>
                <th className="px-3 py-2 text-start">Used in</th>
                <th className="px-3 py-2 text-start"><span className="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              {providerRows.length === 0 && (
                <tr><td colSpan={6} className="px-3 py-3 text-admin-fg-muted">
                  {data.providers.length === 0 ? 'No providers registered yet.' : 'Loading full provider details…'}
                </td></tr>
              )}
              {providerRows.map((p) => {
                const isBridge = p.apiKeyHint === 'claude-max-20x' || p.apiKeyHint === 'claude-max-5x' || p.apiKeyHint === 'codex-chatgpt';
                const usedIn = stagesByProvider.get(p.code) ?? [];
                return (
                  <ProviderKeyRow
                    key={p.id}
                    provider={p}
                    isBridge={isBridge}
                    usedIn={usedIn}
                    busy={rowBusy === p.id}
                    onTest={() => void testRow(p)}
                  />
                );
              })}
            </tbody>
          </table>
        </div>
      </SettingsSection>

      <SettingsSection
        id="daily-report"
        title="Daily AI Cost & Usage Report"
        description="Daily Cairo-time report to both owner addresses, with the summary in the email and PDF and CSV attached."
      >
        <DailyReportPanel />
      </SettingsSection>

      <SettingsSection
        id="ai-monitoring"
        title="Reviewer & Sami monitoring"
        description="Read-only reviewer usage (apart from cash spend) and candidate Sami routing. Feeds the daily report and alerts."
      >
        <AiMonitoringPanel />
      </SettingsSection>

      <BenchmarkSection
        stages={data.stages}
        providers={data.providers.map((p) => ({ code: p.code, name: p.name, defaultModel: p.defaultModel }))}
      />

      <SettingsSection
        id="self-check"
        title="Pipeline self-check"
        description="On-demand evidence: the next run follows the saved order, disabled steps were never called, and what served since the last change."
        actions={
          <div className="flex flex-wrap items-center gap-2">
            <InfoTip label="Pipeline self-check">
              Run check reads the saved order and call records. Run with live probe also makes one cheap connection
              test per enabled step.
            </InfoTip>
            <Button variant="outline" size="sm" disabled={busy === 'self-check'} onClick={() => void check(false)}>
              <ShieldCheck className="h-4 w-4" aria-hidden="true" />
              Run check
            </Button>
            <Button variant="outline" size="sm" disabled={busy === 'self-check'} onClick={() => void check(true)}>
              Run with live probe
            </Button>
          </div>
        }
      >
        {selfCheck ? (
          <div className="space-y-3 text-sm">
            <p className="text-admin-fg-muted">Ran {new Date(selfCheck.ranAt).toLocaleString()}{selfCheck.live ? ' with live probe' : ''}.</p>
            {selfCheck.results.map((r) => (
              <div key={r.stageKey} className="rounded-admin-lg border border-admin-border p-3">
                <p className="font-medium text-admin-fg-strong">{r.label} <span className="text-admin-fg-muted">v{r.version}</span></p>
                <ul className="mt-2 space-y-1">
                  {r.checks.map((c) => (
                    <li key={c.name} className="flex flex-wrap items-start gap-2">
                      {c.ok ? <Badge variant="success">Pass</Badge> : <Badge variant="danger">Fail</Badge>}
                      <span className="min-w-0 flex-1 text-admin-fg-default">
                        {c.name.replace(/_/g, ' ')}
                        {c.detail ? `: ${c.detail}` : ''}
                        {c.violations?.map((v) => ` | ${v.provider}: ${v.callsAfterGrace} calls after the change window, ${v.callsInsideGrace} inside it`).join('')}
                        {c.served?.length ? ` | ${c.served.map((s) => `${s.providerId ?? 'none'} ${s.outcome} x${s.calls}`).join(', ')}` : ''}
                        {c.probes?.map((p) => ` | ${p.provider}: ${p.status} ${p.latencyMs}ms`).join('')}
                      </span>
                    </li>
                  ))}
                </ul>
              </div>
            ))}
          </div>
        ) : (
          <p className="text-sm text-admin-fg-muted">Not run yet.</p>
        )}
      </SettingsSection>
    </AdminSettingsLayout>
  );
}

const SCHEDULE_STATUS: Record<PipelineSchedule['status'], { label: string; variant: 'info' | 'warning' | 'success' | 'muted' | 'danger' }> = {
  pending: { label: 'Scheduled', variant: 'info' },
  applying: { label: 'Applying…', variant: 'warning' },
  applied: { label: 'Applied', variant: 'success' },
  cancelled: { label: 'Cancelled', variant: 'muted' },
  failed: { label: 'Failed', variant: 'danger' },
};

/** "1. Claude API → 2. Claude Max → 3. Gemini" plus the steps that are switched off. */
function OrderChips({ hops, name }: { hops: PipelineHop[]; name: (code: string) => string }) {
  const on = hops.filter((h) => h.enabled);
  const off = hops.filter((h) => !h.enabled);
  return (
    <div className="space-y-1">
      <ol className="flex flex-wrap items-center gap-1 text-sm" aria-label="Resulting order">
        {on.map((h, i) => (
          <li key={h.provider} className="flex items-center gap-1">
            {i > 0 && <span className="text-admin-fg-muted" aria-hidden="true">→</span>}
            <Badge variant={i === 0 ? 'info' : 'muted'}>{i + 1}. {name(h.provider)}</Badge>
          </li>
        ))}
      </ol>
      {off.length > 0 && (
        <p className="text-2xs text-admin-fg-muted">Off: {off.map((h) => name(h.provider)).join(', ')}</p>
      )}
    </div>
  );
}

/**
 * Scheduled routing changes (owner directive 2026-10-11): "use the promotional credit first until 24 Oct, then Claude
 * Max first from 25 Oct". A scheduled change is only a request until it falls due; then the server applies it as a normal
 * new saved version (History shows it as kind "scheduled"). Nothing here changes the live order today.
 */
function ScheduleSection({
  schedules,
  stages,
  nameOf,
  drafts,
  disableMaxConfirmation,
  onChanged,
}: {
  schedules: PipelineSchedule[];
  stages: PipelineStage[];
  nameOf: (stageKey: string, code: string) => string;
  drafts: Record<string, Draft>;
  disableMaxConfirmation: string;
  onChanged: () => Promise<void>;
}) {
  const [stageKey, setStageKey] = useState<string>(stages.find((s) => s.kind === 'grading')?.stageKey ?? stages[0]?.stageKey ?? '');
  const [when, setWhen] = useState('');
  const [title, setTitle] = useState('');
  const [reason, setReason] = useState('');
  const [confirmation, setConfirmation] = useState('');
  const [busy, setBusy] = useState<string | null>(null);

  const stage = stages.find((s) => s.stageKey === stageKey);
  const draft = stage ? drafts[stage.stageKey] ?? toDraft(stage) : null;
  const disablesMax =
    !!stage && !!draft && stage.kind === 'grading' &&
    stage.hops.some((h) => h.provider === MAX_CODE && h.enabled) &&
    !draft.hops.some((h) => h.provider === MAX_CODE && h.enabled);
  const timeZone = typeof Intl !== 'undefined' ? Intl.DateTimeFormat().resolvedOptions().timeZone : 'local time';

  const ordered = useMemo(() => {
    const pending = schedules
      .filter((s) => s.status === 'pending' || s.status === 'applying')
      .sort((a, b) => new Date(a.effectiveAt).getTime() - new Date(b.effectiveAt).getTime());
    const done = schedules
      .filter((s) => s.status !== 'pending' && s.status !== 'applying')
      .sort((a, b) => new Date(b.effectiveAt).getTime() - new Date(a.effectiveAt).getTime());
    return [...pending, ...done];
  }, [schedules]);

  async function create() {
    if (!stage || !draft) return;
    const at = new Date(when);
    if (!when || Number.isNaN(at.getTime())) {
      toast.error('Choose the date and time the change should take effect.');
      return;
    }
    setBusy('create');
    try {
      await createPipelineSchedule({
        stageKey: stage.stageKey,
        effectiveAt: at.toISOString(),
        stageEnabled: draft.stageEnabled,
        hops: draft.hops,
        title: title.trim() || undefined,
        reason: reason.trim() || undefined,
        confirmation: confirmation.trim() || undefined,
      });
      toast.success(`Scheduled: ${stage.label} changes on ${at.toLocaleString()}.`);
      setWhen('');
      setTitle('');
      setReason('');
      setConfirmation('');
      await onChanged();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  async function cancel(id: string) {
    setBusy(id);
    try {
      await cancelPipelineSchedule(id);
      toast.success('Scheduled change cancelled.');
      await onChanged();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  return (
    <SettingsSection
      id="schedules"
      title="Scheduled changes"
      description="Set a routing change once; at its time the server saves it as a normal new version (History shows “scheduled”), so any earlier order can be restored."
      actions={
        <InfoTip label="Scheduled changes">
          The order and on/off switches become the saved order at the chosen time; model, attempts and time limit stay
          as saved. Changing the order by hand does not cancel a schedule: cancel it here.
        </InfoTip>
      }
    >
      {ordered.length === 0 ? (
        <p className="text-sm text-admin-fg-muted">No scheduled changes.</p>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead>
              <tr className="text-start text-2xs uppercase tracking-wider text-admin-fg-muted">
                <th className="px-3 py-2 text-start">When</th>
                <th className="px-3 py-2 text-start">Pipeline</th>
                <th className="px-3 py-2 text-start">Status</th>
                <th className="px-3 py-2 text-start">Order after the change</th>
                <th className="px-3 py-2 text-start"><span className="sr-only">Actions</span></th>
              </tr>
            </thead>
            <tbody>
              {ordered.map((c) => {
                const label = stages.find((s) => s.stageKey === c.stageKey)?.label ?? c.stageKey;
                const meta = SCHEDULE_STATUS[c.status] ?? SCHEDULE_STATUS.pending;
                return (
                  <tr key={c.id} className="border-t border-admin-border align-top">
                    <td className="px-3 py-2">
                      <span className="flex items-center gap-1 font-medium text-admin-fg-strong">
                        <CalendarClock className="h-4 w-4 shrink-0 text-admin-fg-muted" aria-hidden="true" />
                        {new Date(c.effectiveAt).toLocaleString()}
                      </span>
                      <span className="block text-2xs text-admin-fg-muted">{new Date(c.effectiveAt).toISOString().replace('T', ' ').slice(0, 16)} UTC</span>
                    </td>
                    <td className="px-3 py-2">
                      {label}
                      {c.title ? <span className="block text-2xs text-admin-fg-muted">{c.title}</span> : null}
                    </td>
                    <td className="px-3 py-2">
                      <Badge variant={meta.variant}>{meta.label}</Badge>
                      {c.appliedVersion !== null ? <span className="block text-2xs text-admin-fg-muted">v{c.appliedVersion}</span> : null}
                      {c.outcome && c.status !== 'applied' ? <span className="block max-w-[16rem] text-2xs text-admin-fg-muted">{c.outcome}</span> : null}
                    </td>
                    <td className="px-3 py-2">
                      <OrderChips hops={c.hops} name={(code) => nameOf(c.stageKey, code)} />
                    </td>
                    <td className="px-3 py-2">
                      {c.status === 'pending' && (
                        <Button variant="ghost" size="sm" disabled={busy !== null} onClick={() => void cancel(c.id)}>
                          <Trash2 className="h-4 w-4" aria-hidden="true" />
                          Cancel
                        </Button>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      <div className="mt-4 rounded-admin-lg border border-admin-border p-3">
        <p className="mb-1 text-sm font-semibold text-admin-fg-strong">Schedule a change</p>
        <p className="mb-3 text-2xs text-admin-fg-muted">
          Arrange the order in the pipeline card below (do not press Save order), then pick the pipeline and time.
          The arrangement on screen is what is scheduled. Times are in {timeZone}.
        </p>
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4 sm:items-end">
          <NativeSelect
            label="Pipeline"
            value={stageKey}
            options={stages.map((s) => ({ value: s.stageKey, label: s.label }))}
            onChange={(e) => setStageKey(e.target.value)}
          />
          <Input label="Takes effect" type="datetime-local" value={when} onChange={(e) => setWhen(e.target.value)} />
          <Input label="Title (shown in the list)" value={title} onChange={(e) => setTitle(e.target.value)} />
          <Input label="Reason (kept in the audit trail)" value={reason} onChange={(e) => setReason(e.target.value)} />
        </div>
        {draft && (
          <div className="mt-3">
            <p className="mb-1 text-2xs uppercase tracking-wider text-admin-fg-muted">Order that will be scheduled</p>
            <OrderChips hops={draft.hops} name={(code) => nameOf(stageKey, code)} />
          </div>
        )}
        {disablesMax && (
          <div className="mt-3 rounded-admin-lg border border-admin-danger p-3">
            <p className="mb-2 text-sm text-admin-fg-default">
              This arrangement switches Claude Max off. Type <strong>{disableMaxConfirmation}</strong> to confirm.
            </p>
            <Input label="Confirmation" value={confirmation} onChange={(e) => setConfirmation(e.target.value)} />
          </div>
        )}
        <div className="mt-3">
          <Button size="sm" disabled={busy !== null || !stage || !when} onClick={() => void create()}>
            <CalendarClock className="h-4 w-4" aria-hidden="true" />
            {busy === 'create' ? 'Scheduling…' : 'Schedule this order'}
          </Button>
        </div>
      </div>
    </SettingsSection>
  );
}

/**
 * Per-stage model verification (owner directive 2026-10-10). Two independent facts are shown side by side so the
 * owner never has to trust a display name: the model the saved step will send (a blank model resolves to the
 * approved one), and the model ids the route ACTUALLY sent in the last 7 days, read from the call records.
 */
function ModelCheck({
  stage,
  hops,
  nameOf,
  onUseApproved,
}: {
  stage: PipelineStage;
  hops: DraftHop[];
  nameOf: (code: string) => string;
  onUseApproved: (hopIndex: number) => void;
}) {
  const approved = stage.approvedClaudeModel;
  if (!approved) return null;

  const claudeHops = hops
    .map((h, index) => ({ h, index }))
    .filter(({ h }) => h.provider === 'anthropic' && h.enabled);
  const recent = stage.recentModels ?? [];
  const wrongRecent = recent.filter((m) => m.provider === 'anthropic' && m.model && m.model !== approved);
  if (claudeHops.length === 0 && recent.length === 0 && !stage.effortNote) return null;

  const wrongSaved = claudeHops.filter(({ h }) => h.model && h.model.trim() !== approved);
  const ok = wrongSaved.length === 0 && wrongRecent.length === 0;

  return (
    <div className={`mb-4 rounded-admin-lg border p-3 text-sm ${ok ? 'border-[var(--admin-success-tint-strong)] bg-[var(--admin-success-tint)]' : 'border-[var(--admin-warning-tint-strong)] bg-[var(--admin-warning-tint)]'}`}>
      <p className="flex flex-wrap items-center gap-2 font-semibold text-admin-fg-strong">
        Model check
        {ok ? <Badge variant="success">Claude API uses {approved}</Badge> : <Badge variant="warning">Not the approved model</Badge>}
        <InfoTip label="model check">
          Compares the model saved for the Claude API step with the approved grading model ({approved}) and lists the
          model ids this stage really sent in the last 7 days. A blank model means the approved model.
        </InfoTip>
      </p>
      {claudeHops.map(({ h, index }) => {
        const effective = h.model && h.model.trim() ? h.model.trim() : approved;
        const matches = effective === approved;
        return (
          <p key={h.provider} className="mt-2 flex flex-wrap items-center gap-2 text-admin-fg-default">
            <span>{nameOf(h.provider)} step is set to <strong>{effective}</strong>{h.model ? '' : ' (blank → approved default)'}.</span>
            {!matches && (
              <Button variant="outline" size="sm" onClick={() => onUseApproved(index)}>
                Use {approved}
              </Button>
            )}
          </p>
        );
      })}
      {recent.length > 0 && (
        <p className="mt-2 flex flex-wrap items-center gap-1.5 text-2xs text-admin-fg-muted">
          Sent in the last 7 days:
          {recent.map((m) => (
            <Badge
              key={`${m.provider}|${m.model}`}
              variant={m.provider === 'anthropic' && m.model && m.model !== approved ? 'warning' : 'muted'}
            >
              {m.provider ? nameOf(m.provider) : 'unknown'} · {m.model ?? 'unknown'} ×{m.calls.toLocaleString()}
            </Badge>
          ))}
        </p>
      )}
      {stage.effortNote ? <p className="mt-2 text-2xs text-admin-fg-muted">{stage.effortNote}</p> : null}
    </div>
  );
}

/** Runs the route benchmark for a candidate model and lists recent runs, so a run id can be pasted into a step. */
function BenchmarkSection({
  stages,
  providers,
}: {
  stages: PipelineStage[];
  providers: Array<{ code: string; name: string; defaultModel: string }>;
}) {
  const scoringStages = stages.filter((s) => s.kind !== 'voice');
  const [featureCode, setFeatureCode] = useState<string>(scoringStages[0]?.stageKey ?? '');
  const [providerCode, setProviderCode] = useState('');
  const [model, setModel] = useState('');
  const [busy, setBusy] = useState(false);
  const [runs, setRuns] = useState<BenchmarkRun[] | null>(null);
  const [last, setLast] = useState<{ runId: string; passed: boolean; failures: string[] } | null>(null);

  const loadRuns = useCallback(async () => {
    if (!featureCode) return;
    try {
      setRuns(await fetchBenchmarkRuns(featureCode));
    } catch {
      setRuns([]);
    }
  }, [featureCode]);

  useEffect(() => {
    void loadRuns();
  }, [loadRuns]);

  async function run() {
    if (!featureCode || !providerCode || !model.trim()) {
      toast.error('Choose a stage, a provider and a model first.');
      return;
    }
    setBusy(true);
    try {
      const result = await runBenchmark({ featureCode, providerCode, model: model.trim() });
      setLast({ runId: result.runId, passed: result.passed, failures: result.failures ?? [] });
      if (result.passed) toast.success('Benchmark passed. Copy the run id into the step before saving.');
      else toast.error('Benchmark did not pass. The model cannot be enabled in this stage yet.');
      await loadRuns();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  return (
    <SettingsSection
      id="benchmarks"
      title="Benchmark a model"
      description="A model that leaves Claude in a scoring stage must pass this benchmark before it can be switched on. A run costs a few cents."
      actions={
        <InfoTip label="benchmarks">
          Pick the stage, provider and model id, then Run. A passing run gives a run id: paste it into the step&apos;s
          Benchmark run id field and Save order. A failed run is recorded and blocks the switch.
        </InfoTip>
      }
    >
      <div className="grid gap-3 sm:grid-cols-4 sm:items-end">
        <NativeSelect
          label="Stage"
          value={featureCode}
          options={scoringStages.map((s) => ({ value: s.stageKey, label: s.label }))}
          onChange={(e) => setFeatureCode(e.target.value)}
        />
        <NativeSelect
          label="Provider"
          placeholder="Choose a provider"
          value={providerCode}
          options={providers.map((p) => ({ value: p.code, label: p.name }))}
          onChange={(e) => {
            setProviderCode(e.target.value);
            const p = providers.find((x) => x.code === e.target.value);
            if (p && !model) setModel(p.defaultModel);
          }}
        />
        <Input label="Model id" value={model} onChange={(e) => setModel(e.target.value)} />
        <Button disabled={busy} onClick={() => void run()}>
          {busy ? 'Running…' : 'Run benchmark'}
        </Button>
      </div>

      {last && (
        <p className="mt-3 flex flex-wrap items-center gap-2 text-sm" role="status">
          {last.passed ? <Badge variant="success">Passed</Badge> : <Badge variant="danger">Failed</Badge>}
          <span>Run id <code className="select-all">{last.runId}</code></span>
          {last.failures.length > 0 && <span className="text-admin-fg-muted">{last.failures.join('; ')}</span>}
        </p>
      )}

      <div className="mt-4 overflow-x-auto">
        <table className="w-full text-sm">
          <thead>
            <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
              <th className="px-3 py-2 text-start">Recorded</th>
              <th className="px-3 py-2 text-start">Provider and model</th>
              <th className="px-3 py-2 text-start">Result</th>
              <th className="px-3 py-2 text-start">Run id</th>
            </tr>
          </thead>
          <tbody>
            {(runs ?? []).length === 0 && (
              <tr><td colSpan={4} className="px-3 py-3 text-admin-fg-muted">{runs === null ? 'Loading…' : 'No benchmark runs recorded for this stage.'}</td></tr>
            )}
            {(runs ?? []).slice(0, 10).map((r) => (
              <tr key={r.id} className="border-t border-admin-border">
                <td className="px-3 py-2">{new Date(r.recordedAt).toLocaleString()}</td>
                <td className="px-3 py-2">{r.providerCode} · {r.model}</td>
                <td className="px-3 py-2">{r.passed ? <Badge variant="success">Passed</Badge> : <Badge variant="danger">Failed</Badge>}</td>
                <td className="px-3 py-2"><code className="select-all text-2xs">{r.id}</code></td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </SettingsSection>
  );
}

/**
 * One step row. The grip drags with pointer events (mouse, pen and touch); the up and down buttons do the same job
 * for keyboards and screen readers.
 */
function HopRow({
  index,
  count,
  onMove,
  children,
}: {
  index: number;
  count: number;
  onMove: (to: number) => void;
  children: React.ReactNode;
}) {
  const rowRef = useRef<HTMLLIElement | null>(null);
  const dragging = useRef(false);

  function onPointerDown(e: React.PointerEvent<HTMLButtonElement>) {
    dragging.current = true;
    e.currentTarget.setPointerCapture(e.pointerId);
  }

  function onPointerMove(e: React.PointerEvent<HTMLButtonElement>) {
    if (!dragging.current || !rowRef.current) return;
    const list = rowRef.current.parentElement;
    if (!list) return;
    const rows = Array.from(list.children) as HTMLElement[];
    for (let i = 0; i < rows.length; i += 1) {
      const rect = rows[i].getBoundingClientRect();
      if (e.clientY >= rect.top && e.clientY <= rect.bottom) {
        if (i !== index) onMove(i);
        return;
      }
    }
  }

  function endDrag(e: React.PointerEvent<HTMLButtonElement>) {
    dragging.current = false;
    if (e.currentTarget.hasPointerCapture(e.pointerId)) e.currentTarget.releasePointerCapture(e.pointerId);
  }

  return (
    <li ref={rowRef} className="flex flex-col gap-3 rounded-admin-lg border border-admin-border bg-admin-bg-surface p-3 sm:flex-row sm:items-start">
      <div className="flex items-center gap-1 sm:flex-col">
        <button
          type="button"
          aria-label="Drag to reorder"
          className="flex h-9 w-9 cursor-grab touch-none items-center justify-center rounded-admin-md text-admin-fg-muted hover:bg-admin-bg-subtle active:cursor-grabbing"
          onPointerDown={onPointerDown}
          onPointerMove={onPointerMove}
          onPointerUp={endDrag}
          onPointerCancel={endDrag}
        >
          <GripVertical className="h-4 w-4" aria-hidden="true" />
        </button>
        <Button variant="ghost" size="sm" aria-label="Move up" disabled={index === 0} onClick={() => onMove(index - 1)}>
          <ArrowUp className="h-4 w-4" aria-hidden="true" />
        </Button>
        <Button variant="ghost" size="sm" aria-label="Move down" disabled={index === count - 1} onClick={() => onMove(index + 1)}>
          <ArrowDown className="h-4 w-4" aria-hidden="true" />
        </Button>
      </div>
      {children}
    </li>
  );
}

/** Source label for subscription gauges: honest about what produced the number. */
function UsageSourceBadge({ source }: { source: string }) {
  if (source === 'reported') return <Badge variant="success">Reported by our bridge</Badge>;
  if (source === 'estimated') return <Badge variant="warning">Estimated internally</Badge>;
  return <Badge variant="muted">Unknown</Badge>;
}

/**
 * One subscription account of the rotation (owner directive 2026-10-10): where it stands in its engine
 * group, its own window counters, and the drain switch. Honesty rule: every figure is the sidecar's own
 * estimate unless a percent exists for that window — consumer subscriptions publish no usage API.
 */
function SubscriptionAccountCard({
  account,
  busy,
  onDrain,
  onTokenChanged,
}: {
  account: PipelineSubscriptionAccountView;
  busy: boolean;
  onDrain: (drain: boolean) => void;
  onTokenChanged: () => void | Promise<void>;
}) {
  const standingBadge = {
    serving: <Badge variant="success">Serving</Badge>,
    parked: <Badge variant="warning">Parked: over threshold</Badge>,
    cooldown: <Badge variant="danger">Cooldown: quota error</Badge>,
    drained: <Badge variant="muted">Drained by admin</Badge>,
  }[account.standing];

  return (
    <Card>
      <CardContent className="space-y-3 p-4">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <p className="font-semibold text-admin-fg-strong">{account.name ?? account.providerCode}</p>
          {standingBadge}
        </div>
        <p className="text-2xs text-admin-fg-muted">
          {account.group === 'claude-max' ? 'Claude Max' : 'ChatGPT Business / Codex'} · <code>{account.providerCode}</code>
        </p>

        {!account.reachable && (
          <p className="text-2xs text-admin-fg-muted">Sidecar not answering: this account keeps its saved position and the usual failover cover for it.</p>
        )}

        <div className="space-y-2">
          {account.windows.map((usageWindow) => (
            <div key={usageWindow.label} className="space-y-1">
              <div className="flex items-center justify-between text-sm">
                <span className="text-admin-fg-muted">{usageWindow.label === '5h' ? 'Rolling 5 hours' : 'This week'}</span>
                {usageWindow.usedPct !== null && <span className="tabular-nums text-admin-fg-muted">{usageWindow.usedPct.toFixed(0)}%</span>}
              </div>
              <QuotaBar
                pct={usageWindow.usedPct}
                used={usageWindow.usedTokens}
                cap={usageWindow.cap}
                unitLabel="tokens"
              />
              <p className="text-2xs text-admin-fg-muted">
                {usageWindow.cap === null
                  ? 'No operator cap for this window, so no estimate is possible. Rotation reacts to real quota errors here.'
                  : `resets ${usageWindow.resetsAt ? new Date(usageWindow.resetsAt).toLocaleString() : 'at an unknown time'}`}
              </p>
            </div>
          ))}
        </div>

        {account.lastQuotaErrorAt && (
          <p className="text-2xs text-admin-fg-muted">
            Last quota error {new Date(account.lastQuotaErrorAt).toLocaleString()}
            {account.cooldownUntil ? ` · parked until ${new Date(account.cooldownUntil).toLocaleString()}` : ''}
          </p>
        )}

        {account.group === 'codex' && (
          <CodexAccessTokenPanel
            providerCode={account.providerCode}
            status={account.accessToken}
            onChanged={onTokenChanged}
          />
        )}

        {account.group === 'claude-max' && <ClaudeModelProbePanel providerCode={account.providerCode} />}

        <div className="flex items-center justify-between gap-2">
          <span className="text-xs text-admin-fg-muted">Drain this account</span>
          <Switch
            checked={account.standing === 'drained'}
            onCheckedChange={onDrain}
            disabled={busy}
            aria-label={`${account.name ?? account.providerCode} drained`}
          />
        </div>
      </CardContent>
    </Card>
  );
}

/** Weekly allowance bar: percentage when a cap exists, raw counter otherwise. */
function QuotaBar({ pct, used, cap, unitLabel }: { pct: number | null; used: number; cap: number | null; unitLabel: string }) {
  const clamped = pct !== null ? Math.min(100, Math.max(0, pct)) : null;
  return (
    <div className="space-y-1">
      <div className="flex items-center justify-between text-sm">
        <span className="text-admin-fg-default">{fmtTokens(used)} {unitLabel}{cap ? ` of ${fmtTokens(cap)}` : ''}</span>
        {clamped !== null && <span className="tabular-nums text-admin-fg-muted">{clamped.toFixed(0)}%</span>}
      </div>
      <div className="h-2 w-full overflow-hidden rounded-full bg-admin-bg-subtle" role="progressbar" aria-valuenow={clamped ?? undefined} aria-valuemin={0} aria-valuemax={100}>
        {clamped !== null && (
          <div
            className={`h-full rounded-full ${clamped >= 90 ? 'bg-admin-danger' : clamped >= 80 ? 'bg-[var(--admin-warning)]' : 'bg-[var(--admin-success)]'}`}
            style={{ width: `${clamped}%` }}
          />
        )}
      </div>
    </div>
  );
}

/**
 * One provider row of the read-only keys summary. It writes nothing: keys, models and the global Active
 * switch are edited on the AI Providers page. Test is a connection probe that changes no configuration.
 */
function ProviderKeyRow({
  provider: p,
  isBridge,
  usedIn,
  busy,
  onTest,
}: {
  provider: AiProviderRow;
  isBridge: boolean;
  usedIn: string[];
  busy: boolean;
  onTest: () => void;
}) {
  return (
    <>
      <tr className="border-t border-admin-border align-top">
        <td className="px-3 py-2 font-medium text-admin-fg-strong">
          <span className="flex flex-wrap items-center gap-2">
            {p.name}
            <Badge variant={p.isActive ? 'success' : 'muted'}>{p.isActive ? 'Active' : 'Inactive'}</Badge>
          </span>
          <span className="block text-2xs text-admin-fg-muted">{p.code} · {p.dialect}</span>
        </td>
        <td className="px-3 py-2">
          {isBridge ? (
            <Badge variant="muted">Subscription bridge</Badge>
          ) : p.apiKeyHint ? (
            <Badge variant="info">{p.apiKeyHint}</Badge>
          ) : (
            <Badge variant="warning">No key</Badge>
          )}
        </td>
        <td className="px-3 py-2">{p.defaultModel || 'Not set'}</td>
        <td className="px-3 py-2">
          {p.lastTestStatus ? (
            <span className="flex flex-col">
              <Badge variant={p.lastTestStatus === 'ok' ? 'success' : p.lastTestStatus === 'auth' ? 'danger' : p.lastTestStatus === 'rate_limited' ? 'warning' : 'muted'}>
                {p.lastTestStatus}
              </Badge>
              {p.lastTestedAt && <span className="text-2xs text-admin-fg-muted">{new Date(p.lastTestedAt).toLocaleString()}</span>}
            </span>
          ) : (
            <span className="text-2xs text-admin-fg-muted">never tested</span>
          )}
        </td>
        <td className="px-3 py-2">
          <span className="flex flex-wrap gap-1">
            {usedIn.length === 0 ? <span className="text-2xs text-admin-fg-muted">not in any stage</span>
              : usedIn.map((label) => <Badge key={label} variant="muted">{label}</Badge>)}
          </span>
        </td>
        <td className="px-3 py-2">
          <span className="flex flex-wrap justify-end gap-2">
            <Button variant="ghost" size="sm" disabled={busy} onClick={onTest}>
              <ShieldCheck className="h-4 w-4" aria-hidden="true" />
              Test
            </Button>
          </span>
        </td>
      </tr>
    </>
  );
}
