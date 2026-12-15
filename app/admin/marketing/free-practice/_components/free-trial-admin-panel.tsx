'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { BarChart3, Gift, RefreshCw, Scale, Settings2 } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { InlineAlert } from '@/components/ui/alert';
import { useAuth } from '@/contexts/auth-context';
import { apiClient } from '@/lib/api';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  applyFreeTrialReconciliation,
  fetchFreeTrialAdminAnalytics,
  fetchFreeTrialAdminOverview,
  fetchFreeTrialReconciliation,
  type FreeTrialAdminAnalytics,
  type FreeTrialAdminOverview,
  type FreeTrialLegacyReconciliation,
} from '@/lib/api/admin-free-practice';
import { ConfirmDialog } from './campaign-dialogs';
import { DeviceProtectionPanel, FreeTrialAuditPanel, FreeTrialControlCard, FreeTrialSelfCheckPanel } from './free-trial-control-panels';
import { FreeTrialCostPanel } from './free-trial-cost-panel';
import { FreeTrialBulkPanel, FreeTrialOverridesPanel, FreeTrialPolicyPanel } from './free-trial-policy-panels';
import { FreeTrialCataloguePanel, FreeTrialReviewQueuePanel } from './free-trial-review-panels';
import { errorMessage, formatBoth, SKILL_LABELS } from './format';

const STATUS_LABELS: Record<string, string> = {
  granted: 'Granted',
  pending_review: 'Under review',
  denied: 'Denied (duplicate)',
  not_offered: 'Not offered (paid access)',
  redeemed: 'Already redeemed',
};

const panelClass = 'rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5';

/**
 * Admin > Marketing > Free practice > One-time trial (owner specification of 8 Dec 2026, full admin control handover). One workspace to
 * start, stop, target, adjust and monitor the trial without a deploy: the master switch, mode, dates and allocation, the eligibility
 * policy, individual overrides, bulk audience actions, accounts with their audited actions, the curated catalogue, every trial setting,
 * analytics, the device protection report, the audit trail and the legacy reconciliation. No action here ever gives an account a second
 * allocation or touches a paid balance or entitlement.
 */
export default function FreeTrialAdminPanel() {
  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.BillingRead);
  const canWrite = hasPermission(user?.adminPermissions, AdminPermission.SystemAdmin);
  const [overview, setOverview] = useState<FreeTrialAdminOverview | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const refresh = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setOverview(await fetchFreeTrialAdminOverview());
    } catch (err) {
      setError(errorMessage(err, 'The free trial settings could not be loaded.'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (canRead) void refresh();
  }, [canRead, refresh]);

  if (!canRead) return <InlineAlert variant="info">You do not have permission to view the free practice trial.</InlineAlert>;

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="max-w-3xl text-sm text-admin-fg-muted">
          One-time free trial: one wallet of free credits per eligible account, granted once, spent across the four skills at fixed costs and
          never refilled. It replaces the weekly campaigns while it is on; their history is kept. Everything here is server-side and audited.
        </p>
        <Button variant="outline" startIcon={<RefreshCw className="h-4 w-4" aria-hidden="true" />} onClick={() => void refresh()} loading={loading}>
          Refresh
        </Button>
      </div>
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success" dismissible onDismiss={() => setNotice(null)}>{notice}</InlineAlert> : null}
      {!canWrite ? <InlineAlert variant="info">Only a system administrator can change the trial. You can view everything.</InlineAlert> : null}

      {overview ? (
        <>
          <FreeTrialControlCard overview={overview} canWrite={canWrite} onChanged={(message) => { setNotice(message); void refresh(); }} />
          <section className={panelClass} aria-labelledby="free-trial-counts">
            <h2 id="free-trial-counts" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
              <Gift className="h-5 w-5 text-admin-primary" aria-hidden="true" />
              Accounts by status
            </h2>
            <div className="mt-3 grid grid-cols-2 gap-3 md:grid-cols-5">
              {Object.entries(overview.counts).map(([status, count]) => (
                <KpiTile key={status} label={STATUS_LABELS[status] ?? status} value={count} size="sm" tone={status === 'pending_review' && count > 0 ? 'warning' : 'default'} />
              ))}
            </div>
          </section>
          <FreeTrialPolicyPanel canWrite={canWrite} onSaved={() => void refresh()} />
          <FreeTrialOverridesPanel canWrite={canWrite} />
          <FreeTrialBulkPanel canWrite={canWrite} step={overview.config.creditStep} onChanged={() => void refresh()} />
          <FreeTrialReviewQueuePanel canWrite={canWrite} step={overview.config.creditStep} onChanged={() => void refresh()} />
          <FreeTrialCataloguePanel canWrite={canWrite} />
          <SettingsPanel canWrite={canWrite} onSaved={() => void refresh()} />
          <FreeTrialCostPanel />
          <AnalyticsPanel />
          <DeviceProtectionPanel />
          <FreeTrialSelfCheckPanel />
          <FreeTrialAuditPanel />
          <ReconciliationPanel canWrite={canWrite} onApplied={(message) => { setNotice(message); void refresh(); }} />
        </>
      ) : null}
    </div>
  );
}

interface TunableItem {
  key: string;
  label: string;
  hint: string;
  kind: 'int' | 'decimal' | 'bool' | 'text' | 'csv' | 'choice';
  min: number | null;
  max: number | null;
  choices: string[] | null;
  defaultValue: string;
  storedValue: string | null;
  effectiveValue: string;
  updatedBy: string | null;
  updatedAt: string | null;
}

/** Keys the control card owns: changing them must go through the audited control, which checks launch readiness and pauses the weekly campaign. */
const MODE_KEYS = new Set([
  'free_trial.master_enabled',
  'free_trial.mode',
  'free_trial.one_time_starts_at',
  'free_trial.one_time_ends_at',
  'free_trial.one_time_activated_at',
  'free_trial.allocation',
]);

/** Settings are shown in the owner's control-matrix order (9 Dec 2026): the first section whose test matches a key owns it. */
const SETTING_SECTIONS: Array<{ title: string; hint: string; owns: (key: string) => boolean }> = [
  {
    title: 'Switches: new grants, redemption and skills',
    hint: 'Pause new wallets, all free practice, or one skill. A pause only blocks a free start with a clear message: credits are never deducted and paid access is never touched.',
    owns: (key) => key === 'free_trial.grants_enabled' || key === 'free_trial.redemption_enabled' || key.startsWith('free_trial.skill_enabled_'),
  },
  {
    title: 'Usage limits (optional, default OFF)',
    hint: 'Daily and monthly limits on wallets granted and free starts, overall and per skill. 0 means no limit. A reached limit defers a start until the next period (Cairo midnight by default).',
    owns: (key) => key.startsWith('free_trial.usage_limits_') || key.startsWith('free_trial.limit_'),
  },
  {
    title: 'Spend caps and cost estimates (optional, default OFF)',
    hint: 'Daily and monthly USD caps, overall and per skill, with alert levels and the per-attempt cost estimates. 0 means no cap. A cap only defers a start; alerts never block anything.',
    owns: (key) => key.startsWith('free_trial.cap_') || key.startsWith('free_trial.est_cost_') || key === 'free_trial.cost_reconcile_minutes',
  },
  {
    title: 'Credits, costs and attempts',
    hint: 'Credit cost per skill, the low-balance alert, optional attempt maximums (0 = only the wallet balance limits a learner), optional wallet validity, catalogue size and attempt time limits.',
    owns: (key) => /^free_trial\.(cost_(listening|reading|writing|speaking)|low_balance_threshold|max_attempts_|validity_days|catalog_max_|active_minutes_|settle_abandoned_hours|retry_limit)/.test(key),
  },
  {
    title: 'Security and eligibility checks',
    hint: 'Verified email, disposable-mail rejection, shared network and device checks, VPN and proxy restriction (needs the IP intelligence key), and how long device links are kept.',
    owns: (key) => /^free_trial\.(require_verified_email|block_disposable_email|disposable_domains_extra|ip_window_days|device_review|vpn_restriction|device_link_retention_days|reevaluate_minutes)$/.test(key),
  },
  {
    title: 'Offer, links and housekeeping',
    hint: 'The upgrade and support links, the optional promotion, the public banner, bulk limits and how long events are kept.',
    owns: () => true,
  },
];

function SettingsPanel({ canWrite, onSaved }: { canWrite: boolean; onSaved: () => void }) {
  const [items, setItems] = useState<TunableItem[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      const data = await apiClient.get<{ items: TunableItem[] }>('/v1/admin/tunables');
      setItems(data.items.filter((item) => item.key.startsWith('free_trial.') && !MODE_KEYS.has(item.key)));
    } catch (err) {
      setError(errorMessage(err, 'The trial settings could not be loaded.'));
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  return (
    <section className={panelClass} aria-labelledby="free-trial-settings">
      <h2 id="free-trial-settings" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
        <Settings2 className="h-5 w-5 text-admin-primary" aria-hidden="true" />
        Trial settings
      </h2>
      <p className="mt-1 text-xs text-admin-fg-muted">
        Every trial setting, grouped. Each value is checked against its range, applies within about 20 seconds and is audited, and
        &quot;Reset&quot; returns it to the built-in default. The switch, mode, dates and allocation are on the control card above. A changed
        cost applies to new attempts only; a changed allocation applies to future grants only.
      </p>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {items ? (
        <div className="mt-3 space-y-6">
          {SETTING_SECTIONS.map((section, index) => {
            const rows = items.filter((item) => SETTING_SECTIONS.findIndex((candidate) => candidate.owns(item.key)) === index);
            if (rows.length === 0) return null;
            return (
              <div key={section.title}>
                <h3 className="text-sm font-semibold text-admin-fg-default">{section.title}</h3>
                <p className="text-xs text-admin-fg-muted">{section.hint}</p>
                <ul className="mt-1 divide-y divide-admin-border">
                  {rows.map((item) => (
                    <SettingRow
                      key={item.key}
                      item={item}
                      canWrite={canWrite}
                      onSaved={(next) => {
                        setItems((current) => current?.map((row) => (row.key === next.key ? next : row)) ?? null);
                        onSaved();
                      }}
                    />
                  ))}
                </ul>
              </div>
            );
          })}
        </div>
      ) : null}
    </section>
  );
}

function SettingRow({ item, canWrite, onSaved }: { item: TunableItem; canWrite: boolean; onSaved: (next: TunableItem) => void }) {
  const shown = item.storedValue ?? item.effectiveValue;
  const [draft, setDraft] = useState(shown);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => setDraft(item.storedValue ?? item.effectiveValue), [item.storedValue, item.effectiveValue]);

  const send = async (value: string | null) => {
    setBusy(true);
    setError(null);
    try {
      onSaved(await apiClient.put<TunableItem>(`/v1/admin/tunables/${encodeURIComponent(item.key)}`, { value }));
    } catch (err) {
      setError(errorMessage(err, 'Not saved.'));
    } finally {
      setBusy(false);
    }
  };

  const range = item.min !== null || item.max !== null ? ` Range ${item.min ?? 'no limit'} to ${item.max ?? 'no limit'}.` : '';
  return (
    <li className="grid gap-2 py-3 md:grid-cols-[minmax(0,1fr)_minmax(0,18rem)_auto] md:items-start">
      <div className="min-w-0">
        <p className="text-sm font-medium text-admin-fg-default">{item.label}</p>
        <p className="text-xs text-admin-fg-muted">{item.hint} Default {item.defaultValue || '(blank)'}.{range}</p>
        {item.updatedBy ? <p className="text-xs text-admin-fg-muted">Last changed by {item.updatedBy}{item.updatedAt ? `, ${formatBoth(item.updatedAt)}` : ''}.</p> : null}
        {error ? <p className="text-xs text-[var(--admin-danger-active)]" role="alert">{error}</p> : null}
      </div>
      {item.kind === 'bool' || item.kind === 'choice' ? (
        <NativeSelect
          aria-label={item.label}
          value={draft}
          disabled={!canWrite || busy}
          onChange={(event) => setDraft(event.target.value)}
          options={(item.kind === 'bool' ? ['true', 'false'] : item.choices ?? []).map((value) => ({ value, label: value === 'true' ? 'On' : value === 'false' ? 'Off' : value }))}
        />
      ) : (
        <Input aria-label={item.label} value={draft} disabled={!canWrite || busy} onChange={(event) => setDraft(event.target.value)} />
      )}
      {canWrite ? (
        <div className="flex gap-2">
          <Button size="sm" onClick={() => void send(draft.trim())} disabled={busy || draft === shown}>Save</Button>
          <Button size="sm" variant="outline" onClick={() => void send(null)} disabled={busy || item.storedValue === null}>Reset</Button>
        </div>
      ) : null}
    </li>
  );
}

function AnalyticsPanel() {
  const [days, setDays] = useState(30);
  const [data, setData] = useState<FreeTrialAdminAnalytics | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    setError(null);
    fetchFreeTrialAdminAnalytics(days)
      .then((next) => { if (!cancelled) setData(next); })
      .catch((err) => { if (!cancelled) setError(errorMessage(err, 'The analytics could not be loaded.')); });
    return () => { cancelled = true; };
  }, [days]);

  const tiles = useMemo(() => data ? [
    { label: 'Trials granted', value: data.trialsGranted, hint: `${data.trialsGrantedRecent} in the last ${data.days} days` },
    { label: 'Trials used', value: data.trialsUsed, hint: `${data.trialsExhausted} fully used` },
    { label: 'Credits spent', value: data.creditsSpent, hint: `of ${data.creditsAllocated} granted; ${data.creditsReserved} held` },
    { label: 'Blocked attempts', value: data.blockedAttempts, hint: `${data.blockedAttemptsRecent} recent` },
    { label: 'VPN / proxy events', value: data.vpnEvents, hint: `${data.vpnEventsRecent} recent` },
    { label: 'Under review', value: data.pendingReviews },
    { label: 'Upgrade clicks', value: data.upgradeClicks, hint: `${data.upgradeClicksRecent} recent` },
    { label: 'Paid after the trial', value: data.paidConversions, hint: `${data.paidConversionRate}% of granted trials` },
  ] : [], [data]);

  return (
    <section className={panelClass} aria-labelledby="free-trial-analytics">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="free-trial-analytics" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
          <BarChart3 className="h-5 w-5 text-admin-primary" aria-hidden="true" />
          Analytics
        </h2>
        <NativeSelect
          aria-label="Period"
          value={String(days)}
          onChange={(event) => setDays(Number(event.target.value))}
          options={[7, 30, 90, 365].map((value) => ({ value: String(value), label: `Last ${value} days` }))}
        />
      </div>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {data ? (
        <>
          <div className="mt-3 grid grid-cols-2 gap-3 md:grid-cols-4">
            {tiles.map((tile) => <KpiTile key={tile.label} label={tile.label} value={tile.value} hint={tile.hint} size="sm" />)}
          </div>
          <div className="mt-4 overflow-x-auto">
            <table className="w-full min-w-[32rem] text-left text-sm">
              <thead className="text-xs text-admin-fg-muted">
                <tr>
                  <th className="py-1.5 pr-3 font-medium">Skill</th>
                  <th className="py-1.5 pr-3 font-medium">Attempts</th>
                  <th className="py-1.5 pr-3 font-medium">Learners</th>
                  <th className="py-1.5 pr-3 font-medium">Credits spent</th>
                  <th className="py-1.5 pr-3 font-medium">Credits held</th>
                  <th className="py-1.5 pr-3 font-medium">Credits refunded</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-admin-border">
                {data.bySkill.map((row) => (
                  <tr key={row.skill}>
                    <td className="py-1.5 pr-3 text-admin-fg-default">{SKILL_LABELS[row.skill] ?? row.skill}</td>
                    <td className="py-1.5 pr-3 tabular-nums">{row.attempts}</td>
                    <td className="py-1.5 pr-3 tabular-nums">{row.uniqueUsers}</td>
                    <td className="py-1.5 pr-3 tabular-nums">{row.settledCredits}</td>
                    <td className="py-1.5 pr-3 tabular-nums">{row.reservedCredits}</td>
                    <td className="py-1.5 pr-3 tabular-nums">{row.refundedCredits}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          <p className="mt-2 text-xs text-admin-fg-muted">Generated {formatBoth(data.generatedAt)}.</p>
        </>
      ) : null}
    </section>
  );
}

function ReconciliationPanel({ canWrite, onApplied }: { canWrite: boolean; onApplied: (message: string) => void }) {
  const [data, setData] = useState<FreeTrialLegacyReconciliation | null>(null);
  const [reason, setReason] = useState('');
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setData(await fetchFreeTrialReconciliation());
    } catch (err) {
      setError(errorMessage(err, 'The reconciliation could not be loaded.'));
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const apply = async () => {
    setBusy(true);
    setError(null);
    try {
      const result = await applyFreeTrialReconciliation(reason.trim());
      setConfirming(false);
      setReason('');
      onApplied(result.pausedCampaign
        ? 'Reconciled: the active weekly campaign is paused and a snapshot was written to the audit trail. No paid credit was touched.'
        : 'Reconciled: a snapshot was written to the audit trail. No weekly campaign was active and no paid credit was touched.');
      void load();
    } catch (err) {
      setError(errorMessage(err, 'The reconciliation could not be applied.'));
      setConfirming(false);
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className={panelClass} aria-labelledby="free-trial-reconciliation">
      <h2 id="free-trial-reconciliation" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
        <Scale className="h-5 w-5 text-admin-primary" aria-hidden="true" />
        Weekly free practice: reconciliation
      </h2>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {data ? (
        <>
          <div className="mt-3 grid grid-cols-2 gap-3 md:grid-cols-3">
            <KpiTile label="Enrolled in a weekly campaign" value={data.enrolledAccounts} size="sm" />
            <KpiTile label="Used weekly free practice (redeemed)" value={data.usedFreePractice} size="sm" />
            <KpiTile label="Never used it" value={data.unusedEnrolments} size="sm" />
            <KpiTile label="Never used it, no paid access (can get the trial)" value={data.unusedEnrolmentsQualifying} size="sm" />
            <KpiTile label="Never used it, has paid access" value={data.unusedEnrolmentsWithPaidAccess} size="sm" />
            <KpiTile label="Weekly windows still open" value={data.openWeeklyWindows} size="sm" />
          </div>
          <p className="mt-3 text-xs text-admin-fg-muted">{data.rule}</p>
          {canWrite ? (
            <div className="mt-3 flex flex-wrap items-end gap-3">
              <Input label="Reason (required)" value={reason} onChange={(event) => setReason(event.target.value)} wrapperClassName="min-w-[18rem]" />
              <Button onClick={() => setConfirming(true)} disabled={busy || reason.trim().length < 3}>Apply reconciliation</Button>
            </div>
          ) : null}
        </>
      ) : null}
      <ConfirmDialog
        open={confirming}
        title="Apply the reconciliation?"
        body="The active weekly campaign (if any) is paused so its open windows grant nothing more, and these numbers are written to the audit trail. No weekly record, paid balance or paid credit is changed or deleted."
        actionLabel="Apply"
        busy={busy}
        onCancel={() => setConfirming(false)}
        onConfirm={() => void apply()}
      />
    </section>
  );
}
