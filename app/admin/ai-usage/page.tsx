'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { AlertCircle, Cpu, Gauge, Power, RefreshCw, ShieldCheck } from 'lucide-react';
import { AdminOperationsLayout, KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { DataTable, type Column } from '@/components/ui/data-table';
import { Input, Select } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { Tabs } from '@/components/ui/tabs';
import { Toast } from '@/components/ui/alert';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import {
  fetchAiAnomalies,
  fetchAiGlobalPolicy,
  fetchAiPlans,
  fetchAiUsage,
  fetchAiUsageSummary,
  fetchAiUsageTrend,
  fetchAiProviders,
  fetchAiProviderAccounts,
  resetAiProviderAccount,
  toggleAiKillSwitch,
  updateAiGlobalPolicy,
  createAiPlan,
  updateAiPlan,
  deactivateAiPlan,
  type AiGlobalPolicy,
  type AiProviderAccountRow,
  type AiQuotaPlan,
  type AiUsagePage,
  type AiUsageSummaryRow,
} from '@/lib/ai-management-api';

type PageStatus = 'loading' | 'success' | 'error';
type ToastState = { variant: 'success' | 'error'; message: string } | null;

// Local Panel helper — replaces legacy AdminRoutePanel using admin DS Card.
function Panel({ title, description, children }: { title?: React.ReactNode; description?: React.ReactNode; children: React.ReactNode }) {
  return (
    <Card className="mt-4">
      {(title || description) && (
        <CardHeader>
          {title && <CardTitle>{title}</CardTitle>}
          {description && <p className="text-sm text-admin-fg-muted">{description}</p>}
        </CardHeader>
      )}
      <CardContent className="pt-0">{children}</CardContent>
    </Card>
  );
}

const TABS = [
  { id: 'usage', label: 'Usage', icon: <Gauge className="w-4 h-4" /> },
  { id: 'budget', label: 'Budget & Kill-switch', icon: <Power className="w-4 h-4" /> },
  { id: 'plans', label: 'Quota Plans', icon: <ShieldCheck className="w-4 h-4" /> },
  { id: 'anomalies', label: 'Anomalies', icon: <AlertCircle className="w-4 h-4" /> },
];

function fmt(n: number): string {
  return n.toLocaleString();
}
function fmtUsd(n: number): string {
  return `$${n.toFixed(2)}`;
}

export default function AiUsagePage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [activeTab, setActiveTab] = useState('usage');
  const [toast, setToast] = useState<ToastState>(null);

  if (!isAuthenticated || role !== 'admin') {
    return (
      <div className="mx-auto max-w-3xl py-12">
        <EmptyState illustration={<ShieldCheck className="w-8 h-8" />} title="Admin access required" description="Sign in with an admin account to view this page." />
      </div>
    );
  }

  return (
    <>
      {toast && (
        <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />
      )}
      <AdminOperationsLayout
        title="AI/API Usage & Billing"
        description="Provider usage, spend and capacity. Candidates see Credits / Attempts / Unlimited, never raw tokens."
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'AI/API Usage & Billing' },
        ]}
        primaryGrid={
          <>
            <Tabs tabs={TABS} activeTab={activeTab} onChange={setActiveTab} />
            {activeTab === 'usage' && <UsagePanel onToast={setToast} />}
            {activeTab === 'budget' && <BudgetPanel onToast={setToast} />}
            {activeTab === 'plans' && <PlansPanel onToast={setToast} />}
            {activeTab === 'anomalies' && <AnomaliesPanel onToast={setToast} />}
          </>
        }
      />
    </>
  );
}

// ═════════════════════════════════════════════════════════════════════════
function UsagePanel({ onToast }: { onToast: (t: ToastState) => void }) {
  const [status, setStatus] = useState<PageStatus>('loading');
  const [summary, setSummary] = useState<AiUsageSummaryRow[]>([]);
  const [accountSummary, setAccountSummary] = useState<AiUsageSummaryRow[]>([]);
  const [log, setLog] = useState<AiUsagePage | null>(null);
  const [trend, setTrend] = useState<{ day: string; totalTokens: number; calls: number }[]>([]);
  const [accountFilter, setAccountFilter] = useState('');

  const load = useCallback(async () => {
    setStatus('loading');
    try {
      const [sum, accSum, page, tr] = await Promise.all([
        fetchAiUsageSummary(undefined, 'feature'),
        fetchAiUsageSummary(undefined, 'account'),
        fetchAiUsage({
          page: 1,
          pageSize: 25,
          accountId: accountFilter.trim() || undefined,
        }),
        fetchAiUsageTrend(),
      ]);
      setSummary(sum.rows);
      setAccountSummary(accSum.rows);
      setLog(page);
      setTrend(tr.rows);
      setStatus('success');
    } catch (e) {
      setStatus('error');
      onToast({ variant: 'error', message: `Failed to load usage data: ${(e as Error).message}` });
    }
  }, [onToast, accountFilter]);

  useEffect(() => { queueMicrotask(() => { void load(); }); }, [load]);

  const totals = useMemo(() => {
    const tokens = summary.reduce((acc, r) => acc + r.totalTokens, 0);
    const calls = summary.reduce((acc, r) => acc + r.calls, 0);
    return { tokens, calls };
  }, [summary]);

  const summaryColumns: Column<AiUsageSummaryRow>[] = [
    { key: 'key', header: 'Feature', render: (r) => <span className="font-mono text-sm">{r.key}</span> },
    { key: 'calls', header: 'Calls', render: (r) => fmt(r.calls) },
    { key: 'tokens', header: 'Tokens', render: (r) => fmt(r.totalTokens) },
    {
      key: 'ok', header: 'Success rate', render: (r) => {
        const total = (r.successes ?? 0) + (r.failures ?? 0);
        const pct = total === 0 ? 100 : Math.round(((r.successes ?? 0) / total) * 100);
        return <Badge variant={pct >= 95 ? 'success' : pct >= 80 ? 'warning' : 'danger'}>{pct}%</Badge>;
      },
    },
    { key: 'cost', header: 'Est. cost', render: (r) => fmtUsd(r.costEstimateUsd ?? 0) },
  ];

  const logColumns: Column<AiUsagePage['rows'][number]>[] = [
    { key: 't', header: 'Time', render: (r) => new Date(r.createdAt).toLocaleString() },
    {
      key: 'f', header: 'Feature', render: (r) => (
        <div>
          <span className="font-mono text-xs">{r.featureCode}</span>
          <div className="text-3xs text-admin-fg-muted">{r.providerId ?? '-'}</div>
        </div>
      ),
    },
    {
      key: 'a',
      header: 'Account',
      render: (r) => (
        <div className="flex flex-col items-start gap-1">
          <span className="font-mono text-xs">
            {r.accountId ? r.accountId.slice(0, 8) : '-'}
            {r.failoverTrace && (
              <span className="ml-1 text-3xs text-admin-fg-muted">⤳</span>
            )}
          </span>
          <Badge variant={r.keySource === 'Byok' ? 'info' : 'muted'}>{r.keySource}</Badge>
        </div>
      ),
    },
    { key: 'tk', header: 'Tokens', render: (r) => fmt(r.totalTokens) },
    {
      key: 'o', header: 'Outcome', render: (r) => (
        <div className="flex flex-col items-start gap-1">
          <Badge variant={r.outcome === 'Success' ? 'success' : 'danger'}>{r.outcome}</Badge>
          <span className="text-3xs text-admin-fg-muted">{r.latencyMs}ms</span>
        </div>
      ),
    },
    {
      key: 'tr',
      header: 'Trace',
      render: (r) => (
        <span className="text-xs text-admin-fg-muted truncate max-w-xs block" title={[r.policyTrace, r.failoverTrace].filter(Boolean).join(' | ')}>
          {r.failoverTrace ?? r.policyTrace ?? ''}
        </span>
      ),
    },
  ];

  const accountColumns: Column<AiUsageSummaryRow>[] = [
    { key: 'a', header: 'Account', render: (r) => <span className="font-mono text-xs">{r.key.slice(0, 12)}…</span> },
    { key: 'p', header: 'Provider', render: (r) => r.providerId ?? '-' },
    { key: 'calls', header: 'Calls', render: (r) => fmt(r.calls) },
    { key: 'tokens', header: 'Tokens', render: (r) => fmt(r.totalTokens) },
    {
      key: 'fo',
      header: 'Failovers',
      render: (r) =>
        (r.failovers ?? 0) > 0 ? (
          <Badge variant="warning">{r.failovers}</Badge>
        ) : (
          <span className="text-admin-fg-muted">0</span>
        ),
    },
    {
      key: 'ok',
      header: 'Success rate',
      render: (r) => {
        const total = (r.successes ?? 0) + (r.failures ?? 0);
        const pct = total === 0 ? 100 : Math.round(((r.successes ?? 0) / total) * 100);
        return <Badge variant={pct >= 95 ? 'success' : pct >= 80 ? 'warning' : 'danger'}>{pct}%</Badge>;
      },
    },
  ];

  return (
    <AsyncStateWrapper status={status}>
      <ProviderCapacitySection onToast={onToast} />
      <KpiStrip className="mt-4">
        <KpiTile label="Total calls this month" value={fmt(totals.calls)} icon={<Gauge className="w-4 h-4" />} />
        <KpiTile label="Total tokens this month" value={fmt(totals.tokens)} icon={<Cpu className="w-4 h-4" />} />
        <KpiTile label="Trend days" value={fmt(trend.length)} icon={<RefreshCw className="w-4 h-4" />} />
      </KpiStrip>
      <Panel title="By feature">
        <DataTable data={summary} columns={summaryColumns} keyExtractor={(r) => r.key} />
      </Panel>
      <Panel title="By account">
        {accountSummary.length === 0 ? (
          <EmptyState title="No multi-account usage yet" description="Appears once a multi-account provider serves a call." />
        ) : (
          <DataTable data={accountSummary} columns={accountColumns} keyExtractor={(r) => `${r.providerId ?? ''}/${r.key}`} />
        )}
      </Panel>
      {log && (
        <Panel title={`Recent calls (${log.total} total)`}>
          <div className="flex items-end gap-2 mb-3">
            <Input
              label="Account ID"
              value={accountFilter}
              onChange={(e) => setAccountFilter(e.target.value)}
              placeholder="paste account id…"
              className="max-w-xs"
            />
            <Button variant="secondary" onClick={() => void load()}>Apply</Button>
            {accountFilter && (
              <Button variant="ghost" onClick={() => { setAccountFilter(''); }}>Clear</Button>
            )}
          </div>
          <DataTable data={log.rows} columns={logColumns} keyExtractor={(r) => r.id} />
        </Panel>
      )}
    </AsyncStateWrapper>
  );
}

// ═════════════════════════════════════════════════════════════════════════
function BudgetPanel({ onToast }: { onToast: (t: ToastState) => void }) {
  const [status, setStatus] = useState<PageStatus>('loading');
  const [policy, setPolicy] = useState<AiGlobalPolicy | null>(null);
  const [saving, setSaving] = useState(false);

  const load = useCallback(async () => {
    try { setPolicy(await fetchAiGlobalPolicy()); setStatus('success'); } catch { setStatus('error'); }
  }, []);
  useEffect(() => { queueMicrotask(() => { void load(); }); }, [load]);

  const save = async () => {
    if (!policy) return;
    setSaving(true);
    try {
      const updated = await updateAiGlobalPolicy(policy);
      setPolicy(updated);
      onToast({ variant: 'success', message: 'Global policy updated.' });
    } catch (e) {
      onToast({ variant: 'error', message: `Save failed: ${(e as Error).message}` });
    } finally { setSaving(false); }
  };

  const toggleKill = async (enabled: boolean) => {
    if (!policy) return;
    try {
      const updated = await toggleAiKillSwitch(enabled, policy.killSwitchScope, policy.killSwitchReason ?? undefined);
      setPolicy(updated);
      onToast({ variant: 'success', message: enabled ? 'Kill-switch ENGAGED.' : 'Kill-switch disengaged.' });
    } catch (e) { onToast({ variant: 'error', message: `Toggle failed: ${(e as Error).message}` }); }
  };

  return (
    <AsyncStateWrapper status={status}>
      {policy && (
        <div className="space-y-6 mt-4">
          <Panel
            title="Kill-switch"
            description="The only home for the kill-switch and the per-feature kill list."
          >
            <div className="flex flex-wrap items-end gap-4">
              <Badge variant={policy.killSwitchEnabled ? 'danger' : 'success'}>
                {policy.killSwitchEnabled ? 'ENGAGED' : 'Off'}
              </Badge>
              <Select
                label="Scope"
                value={policy.killSwitchScope}
                onChange={(e) => setPolicy({ ...policy, killSwitchScope: e.target.value as AiGlobalPolicy['killSwitchScope'] })}
                options={[
                  { value: 'PlatformKeysOnly', label: 'Platform keys only (BYOK continues)' },
                  { value: 'AllCalls', label: 'All calls (hard stop)' },
                ]}
              />
              <Input
                label="Reason (shown to learners)"
                value={policy.killSwitchReason ?? ''}
                onChange={(e) => setPolicy({ ...policy, killSwitchReason: e.target.value })}
              />
              <Button variant={policy.killSwitchEnabled ? 'secondary' : 'primary'} onClick={() => toggleKill(!policy.killSwitchEnabled)}>
                {policy.killSwitchEnabled ? 'Disengage' : 'Engage'} kill-switch
              </Button>
            </div>
          </Panel>

          <Panel title="Monthly budget">
            <div className="flex flex-wrap items-center gap-2">
              <label className="flex items-center gap-2 font-semibold">
                <input type="checkbox" checked={policy.enforceSpendCaps} aria-describedby="enforce-spend-caps-help"
                  onChange={(e) => setPolicy({ ...policy, enforceSpendCaps: e.target.checked })} />
                Enforce platform spend caps
              </label>
              <Badge variant={policy.enforceSpendCaps ? 'warning' : 'muted'}>
                {policy.enforceSpendCaps ? 'Enforced' : 'Off'}
              </Badge>
            </div>
            <p id="enforce-spend-caps-help" className="text-sm text-admin-fg-muted mt-1 mb-4">
              Off (default): the budget and built-in USD caps never block a call; spend is still recorded.
              On: platform-key calls are refused once a cap is reached. Kill-switches, per-user AI disable
              and learner credits work either way.
            </p>
            <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
              <Input type="number" step="0.01" label="Monthly budget (USD)" value={policy.monthlyBudgetUsd}
                onChange={(e) => setPolicy({ ...policy, monthlyBudgetUsd: Number(e.target.value) })} />
              <Input type="number" label="Soft-warn at %" value={policy.softWarnPct}
                onChange={(e) => setPolicy({ ...policy, softWarnPct: Number(e.target.value) })} />
              <Input type="number" label="Hard-kill at %" value={policy.hardKillPct}
                onChange={(e) => setPolicy({ ...policy, hardKillPct: Number(e.target.value) })} />
            </div>
            <p className="text-sm text-admin-fg-muted mt-2">
              Current platform spend: {fmtUsd(policy.currentSpendUsd)} ({policy.monthlyBudgetUsd > 0
                ? Math.round((policy.currentSpendUsd / policy.monthlyBudgetUsd) * 100)
                : 0}%).
            </p>
          </Panel>

          <Panel title="Per-feature kill list">
            <p className="text-sm text-admin-fg-muted mb-2">
              Feature codes to disable without the global kill-switch. Calls are refused with{' '}
              <code className="font-mono">feature_disabled</code> before any usage or BYOK check.
            </p>
            <Input
              label="Disabled feature codes (CSV)"
              value={policy.disabledFeaturesCsv ?? ''}
              onChange={(e) => setPolicy({ ...policy, disabledFeaturesCsv: e.target.value })}
              placeholder="e.g. conversation.evaluation,speaking.grade"
            />
          </Panel>

          <Panel title="BYOK policy">
            <div className="space-y-2">
              <label className="flex items-center gap-2">
                <input type="checkbox" checked={policy.allowByokOnScoringFeatures}
                  onChange={(e) => setPolicy({ ...policy, allowByokOnScoringFeatures: e.target.checked })} />
                Allow BYOK on scoring-critical features. <strong>Default: off.</strong>
              </label>
              <label className="flex items-center gap-2">
                <input type="checkbox" checked={policy.allowByokOnNonScoringFeatures}
                  onChange={(e) => setPolicy({ ...policy, allowByokOnNonScoringFeatures: e.target.checked })} />
                Allow BYOK on practice / conversation / summarisation features.
              </label>
              <Input label="Default platform provider code" value={policy.defaultPlatformProviderId}
                onChange={(e) => setPolicy({ ...policy, defaultPlatformProviderId: e.target.value })} />
              <div className="grid grid-cols-1 md:grid-cols-2 gap-4 pt-2">
                <Input
                  type="number"
                  label="BYOK error cooldown (hours)"
                  value={policy.byokErrorCooldownHours}
                  onChange={(e) => setPolicy({ ...policy, byokErrorCooldownHours: Number(e.target.value) })}
                />
                <Input
                  type="number"
                  label="BYOK transient retry count (0–5)"
                  value={policy.byokTransientRetryCount}
                  onChange={(e) => setPolicy({ ...policy, byokTransientRetryCount: Number(e.target.value) })}
                />
              </div>
              <p className="text-xs text-admin-fg-muted">
                After {policy.byokErrorCooldownHours || 0}h of auth errors on a BYOK key, calls fall back to the platform key.
                Transient (5xx / timeout) failures retry up to {policy.byokTransientRetryCount || 0}×.
              </p>
            </div>
          </Panel>

          <Panel title="Anomaly detection">
            <div className="flex flex-wrap gap-4 items-end">
              <label className="flex items-center gap-2">
                <input type="checkbox" checked={policy.anomalyDetectionEnabled}
                  onChange={(e) => setPolicy({ ...policy, anomalyDetectionEnabled: e.target.checked })} />
                Enabled
              </label>
              <Input type="number" step="0.5" label="Flag users at N× median" value={policy.anomalyMultiplierX}
                onChange={(e) => setPolicy({ ...policy, anomalyMultiplierX: Number(e.target.value) })} />
            </div>
          </Panel>

          <div className="flex gap-3">
            <Button variant="primary" onClick={save} loading={saving}>Save changes</Button>
            <Button variant="ghost" onClick={() => void load()}>Reset</Button>
          </div>
        </div>
      )}
    </AsyncStateWrapper>
  );
}

// ═════════════════════════════════════════════════════════════════════════
function PlansPanel({ onToast }: { onToast: (t: ToastState) => void }) {
  const [status, setStatus] = useState<PageStatus>('loading');
  const [plans, setPlans] = useState<AiQuotaPlan[]>([]);
  const [editing, setEditing] = useState<AiQuotaPlan | null>(null);
  const [creating, setCreating] = useState(false);

  const load = useCallback(async () => {
    try { setPlans(await fetchAiPlans()); setStatus('success'); } catch { setStatus('error'); }
  }, []);
  useEffect(() => { queueMicrotask(() => { void load(); }); }, [load]);

  const save = async (plan: AiQuotaPlan) => {
    try {
      if (creating) await createAiPlan(plan);
      else await updateAiPlan(plan.id, plan);
      onToast({ variant: 'success', message: creating ? 'Plan created.' : 'Plan updated.' });
      setEditing(null); setCreating(false); await load();
    } catch (e) { onToast({ variant: 'error', message: `Save failed: ${(e as Error).message}` }); }
  };

  const deactivate = async (id: string) => {
    try { await deactivateAiPlan(id); onToast({ variant: 'success', message: 'Plan deactivated.' }); await load(); }
    catch (e) { onToast({ variant: 'error', message: `Failed: ${(e as Error).message}` }); }
  };

  const columns: Column<AiQuotaPlan>[] = [
    { key: 'code', header: 'Code', render: (p) => <span className="font-mono">{p.code}</span> },
    { key: 'name', header: 'Name', render: (p) => p.name },
    { key: 'a', header: 'Active', render: (p) => <Badge variant={p.isActive ? 'success' : 'muted'}>{p.isActive ? 'Yes' : 'No'}</Badge> },
    {
      key: 'acts', header: 'Actions', render: (p) => (
        <div className="flex gap-2">
          <Button variant="ghost" size="sm" onClick={() => { setEditing(p); setCreating(false); }}>Edit</Button>
          {p.isActive && <Button variant="ghost" size="sm" onClick={() => void deactivate(p.id)}>Deactivate</Button>}
        </div>
      ),
    },
  ];

  return (
    <AsyncStateWrapper status={status}>
      <div className="flex justify-end mt-4">
        <Button variant="primary" onClick={() => {
          setCreating(true);
          setEditing({
            id: '', code: '', name: '', description: '',
            period: 'Monthly', monthlyTokenCap: 0, dailyTokenCap: 0, maxConcurrentRequests: 0,
            rolloverPolicy: 'Expire', rolloverCapPct: 20,
            overagePolicy: 'Deny', overageRatePer1kTokens: null,
            autoUpgradeTargetPlanCode: null, degradeModel: null,
            allowedFeaturesCsv: '', allowedModelsCsv: '',
            isActive: true, displayOrder: 0,
            createdAt: '', updatedAt: '',
          });
        }}>+ New plan</Button>
      </div>
      <KpiStrip className="mt-4">
        <KpiTile label="Active plans" value={fmt(plans.filter((p) => p.isActive).length)} tone="success" size="sm" />
        <KpiTile label="Inactive plans" value={fmt(plans.filter((p) => !p.isActive).length)} size="sm" />
      </KpiStrip>
      <Panel title="Quota plans">
        <DataTable data={plans} columns={columns} keyExtractor={(p) => p.id || p.code} />
      </Panel>
      {editing && (
        <Modal open={true} onClose={() => { setEditing(null); setCreating(false); }} title={creating ? 'New plan' : `Edit ${editing.code}`}>
          <PlanEditor value={editing} onChange={setEditing} />
          <div className="flex gap-3 mt-4">
            <Button variant="primary" onClick={() => void save(editing)}>Save</Button>
            <Button variant="ghost" onClick={() => { setEditing(null); setCreating(false); }}>Cancel</Button>
          </div>
        </Modal>
      )}
    </AsyncStateWrapper>
  );
}

// No rollover, overage, token-cap or allowed-feature controls here (owner ruling 2026-10-18, no AI quotas):
// usage is counted only, and an existing plan's stored values are sent back unchanged on save.
function PlanEditor({ value, onChange }: { value: AiQuotaPlan; onChange: (p: AiQuotaPlan) => void }) {
  return (
    <div className="grid grid-cols-1 sm:grid-cols-2 gap-4">
      <Input label="Code" value={value.code} onChange={(e) => onChange({ ...value, code: e.target.value })} />
      <Input label="Name" value={value.name} onChange={(e) => onChange({ ...value, name: e.target.value })} />
      <Select label="Period" value={value.period}
        onChange={(e) => onChange({ ...value, period: e.target.value as AiQuotaPlan['period'] })}
        options={[
          { value: 'Monthly', label: 'Monthly' },
          { value: 'Daily', label: 'Daily' },
          { value: 'Weekly', label: 'Weekly' },
          { value: 'Rolling30d', label: 'Rolling 30 days' },
          { value: 'NeverExpire', label: 'Never expire' },
        ]} />
      <label className="col-span-2 flex items-center gap-2">
        <input type="checkbox" checked={value.isActive} onChange={(e) => onChange({ ...value, isActive: e.target.checked })} />
        Active
      </label>
    </div>
  );
}

// ═════════════════════════════════════════════════════════════════════════
function AnomaliesPanel({ onToast }: { onToast: (t: ToastState) => void }) {
  const [status, setStatus] = useState<PageStatus>('loading');
  const [data, setData] = useState<Awaited<ReturnType<typeof fetchAiAnomalies>> | null>(null);

  const load = useCallback(async () => {
    try { setData(await fetchAiAnomalies()); setStatus('success'); }
    catch (e) { setStatus('error'); onToast({ variant: 'error', message: `${(e as Error).message}` }); }
  }, [onToast]);
  useEffect(() => { queueMicrotask(() => { void load(); }); }, [load]);

  return (
    <AsyncStateWrapper status={status}>
      {data && !data.enabled && (
        <EmptyState illustration={<AlertCircle className="w-8 h-8" />} title="Anomaly detection is disabled" description="Enable it on the Budget tab." />
      )}
      {data && data.enabled && (
        <Panel title={`Flagged users (≥ ${data.multiplier}× trailing 7-day median)`}>
          {data.rows.length === 0
            ? <EmptyState illustration={<ShieldCheck className="w-6 h-6" />} title="No anomalies detected" description="Nothing in the last 24h crossed the threshold." />
            : (
              <DataTable
                data={data.rows}
                keyExtractor={(r) => r.userId}
                columns={[
                  { key: 'u', header: 'User', render: (r) => <span className="font-mono">{r.userId}</span> },
                  { key: 't', header: 'Tokens today', render: (r) => fmt(r.tokensToday) },
                  { key: 'm', header: '7d median', render: (r) => fmt(Math.round(r.median7d)) },
                ]}
              />
            )}
        </Panel>
      )}
    </AsyncStateWrapper>
  );
}

// ---------------------------------------------------------------------------
// Provider capacity & refill monitoring (Master Catalogue S7 / A33).
// Platform-level ONLY: shows provider/API request capacity vs used vs
// remaining per account so admins know when to top up or renew the provider
// subscription. Candidate credit balances are a different ledger and are
// never shown here.
// ---------------------------------------------------------------------------
type CapacityRow = AiProviderAccountRow & { providerName: string };

function ProviderCapacitySection({ onToast }: { onToast: (t: ToastState) => void }) {
  const [rows, setRows] = useState<CapacityRow[]>([]);
  const [status, setStatus] = useState<PageStatus>('loading');

  const load = useCallback(async () => {
    setStatus('loading');
    try {
      const providers = await fetchAiProviders();
      const accountLists = await Promise.all(
        providers.map(async (provider) => {
          try {
            const accounts = await fetchAiProviderAccounts(provider.id);
            return accounts.map((account) => ({ ...account, providerName: provider.name }));
          } catch {
            return [];
          }
        }),
      );
      setRows(accountLists.flat());
      setStatus('success');
    } catch (e) {
      setStatus('error');
      onToast({ variant: 'error', message: `Failed to load provider capacity: ${(e as Error).message}` });
    }
  }, [onToast]);

  useEffect(() => { queueMicrotask(() => { void load(); }); }, [load]);

  const resetCounter = async (row: CapacityRow) => {
    try {
      await resetAiProviderAccount(row.providerId, row.id);
      onToast({ variant: 'success', message: `${row.label} counter reset (manual refill).` });
      await load();
    } catch (e) {
      onToast({ variant: 'error', message: `Reset failed: ${(e as Error).message}` });
    }
  };

  const columns: Column<CapacityRow>[] = [
    {
      key: 'label', header: 'Account', render: (r) => (
        <div>
          <span className="font-medium">{r.label}</span>
          <div className="text-3xs text-admin-fg-muted">{r.providerName} · {r.periodMonthKey}</div>
        </div>
      ),
    },
    { key: 'used', header: 'Used this period', render: (r) => fmt(r.requestsUsedThisMonth) },
    {
      key: 'cap',
      header: 'Capacity',
      render: (r) => (r.monthlyRequestCap === null ? <span className="text-admin-fg-muted">No cap</span> : fmt(r.monthlyRequestCap)),
    },
    {
      key: 'remaining',
      header: 'Remaining',
      render: (r) =>
        r.monthlyRequestCap === null ? (
          <span className="text-admin-fg-muted">--</span>
        ) : (
          <span className={r.monthlyRequestCap - r.requestsUsedThisMonth <= r.monthlyRequestCap * 0.1 ? 'font-semibold text-danger-strong' : ''}>
            {fmt(Math.max(0, r.monthlyRequestCap - r.requestsUsedThisMonth))}
          </span>
        ),
    },
    {
      key: 'state',
      header: 'State',
      render: (r) =>
        r.exhaustedUntil && new Date(r.exhaustedUntil) > new Date() ? (
          <Badge variant="danger">Exhausted</Badge>
        ) : (
          <Badge variant={r.isActive ? 'success' : 'muted'}>{r.isActive ? 'Active' : 'Inactive'}</Badge>
        ),
    },
    {
      key: 'actions',
      header: '',
      render: (r) => (
        <Button size="sm" variant="outline" onClick={() => void resetCounter(r)}>
          <RefreshCw className="mr-1 h-3.5 w-3.5" /> Reset counter
        </Button>
      ),
    },
  ];

  const isExhausted = (r: CapacityRow) => !!r.exhaustedUntil && new Date(r.exhaustedUntil) > new Date();
  const exhaustedCount = rows.filter(isExhausted).length;
  const lowCount = rows.filter((r) => r.monthlyRequestCap !== null && !isExhausted(r)
    && r.monthlyRequestCap - r.requestsUsedThisMonth <= r.monthlyRequestCap * 0.1).length;

  return (
    <AsyncStateWrapper status={status}>
      {rows.length > 0 && (
        <KpiStrip className="mt-4">
          <KpiTile label="Accounts" value={fmt(rows.length)} size="sm" />
          <KpiTile label="Active" value={fmt(rows.filter((r) => r.isActive && !isExhausted(r)).length)} tone="success" size="sm" />
          <KpiTile label="Exhausted" value={fmt(exhaustedCount)} tone={exhaustedCount > 0 ? 'danger' : 'success'} size="sm" />
          <KpiTile label="Low capacity" value={fmt(lowCount)} tone={lowCount > 0 ? 'warning' : 'success'} size="sm" hint="10% or less left" />
        </KpiStrip>
      )}
      <Panel
        title="Provider capacity & refill"
        description="Requests used per provider account this period. Reset the counter after topping up or renewing."
      >
        {rows.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">No provider accounts configured.</p>
        ) : (
          <DataTable data={rows} columns={columns} keyExtractor={(r) => `${r.providerId}:${r.id}`} />
        )}
      </Panel>
    </AsyncStateWrapper>
  );
}
