'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { BarChart3, Gift, RefreshCw, Scale, Settings2, ToggleRight } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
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
  setFreeTrialMode,
  type FreeTrialAdminAnalytics,
  type FreeTrialAdminOverview,
  type FreeTrialLegacyReconciliation,
  type FreeTrialMode,
} from '@/lib/api/admin-free-practice';
import { ConfirmDialog } from './campaign-dialogs';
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
 * Admin > Marketing > Free practice > One-time trial (owner specification of 8 Dec 2026). The mode switch (weekly campaigns or the
 * one-time 600-credit trial, never both), every trial setting, the review queue with its audited actions, the curated catalogue per
 * profession, analytics and the legacy reconciliation. No action here ever gives an account a second allocation or touches a paid
 * balance or entitlement.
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
          never refilled. It replaces the weekly campaigns while it is on; their history is kept.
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
          <ModeCard overview={overview} canWrite={canWrite} onChanged={(message) => { setNotice(message); void refresh(); }} />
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
          <FreeTrialReviewQueuePanel canWrite={canWrite} onChanged={() => void refresh()} />
          <FreeTrialCataloguePanel canWrite={canWrite} />
          <SettingsPanel canWrite={canWrite} onSaved={() => void refresh()} />
          <AnalyticsPanel />
          <ReconciliationPanel canWrite={canWrite} onApplied={(message) => { setNotice(message); void refresh(); }} />
        </>
      ) : null}
    </div>
  );
}

function ModeCard({ overview, canWrite, onChanged }: { overview: FreeTrialAdminOverview; canWrite: boolean; onChanged: (message: string) => void }) {
  const [target, setTarget] = useState<FreeTrialMode>(overview.mode === 'one_time' ? 'weekly' : 'one_time');
  const [startsAt, setStartsAt] = useState('');
  const [reason, setReason] = useState('');
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => setTarget(overview.mode === 'one_time' ? 'weekly' : 'one_time'), [overview.mode]);

  const run = async () => {
    setBusy(true);
    setError(null);
    try {
      const iso = startsAt ? new Date(startsAt).toISOString() : null;
      const result = await setFreeTrialMode(target, target === 'one_time' ? iso : null, reason.trim());
      setConfirming(false);
      setReason('');
      onChanged(result.mode === 'one_time'
        ? `One-time trial mode is ${iso ? `scheduled from ${formatBoth(iso)}` : 'on'}.${result.pausedCampaign ? ' The active weekly campaign was paused (its history is kept).' : ''}`
        : 'Weekly campaign mode is on again. The one-time trial wallets are kept but nothing new is spent from them.');
    } catch (err) {
      setError(errorMessage(err, 'The mode could not be changed.'));
      setConfirming(false);
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className={panelClass} aria-labelledby="free-trial-mode">
      <div className="flex flex-wrap items-center gap-2">
        <ToggleRight className="h-5 w-5 text-admin-primary" aria-hidden="true" />
        <h2 id="free-trial-mode" className="text-lg font-semibold text-admin-fg-default">Free practice mode</h2>
        <Badge variant={overview.live ? 'success' : 'muted'}>
          {overview.mode === 'one_time' ? (overview.live ? 'One-time trial: live' : 'One-time trial: scheduled') : 'Weekly campaigns'}
        </Badge>
      </div>
      <dl className="mt-3 grid grid-cols-1 gap-x-8 gap-y-1 text-xs text-admin-fg-muted sm:grid-cols-2">
        <div>Mode: <span className="text-admin-fg-default">{overview.mode === 'one_time' ? 'One-time trial' : 'Weekly campaigns'}</span></div>
        <div>One-time start: <span className="text-admin-fg-default">{overview.startsAt ? formatBoth(overview.startsAt) : 'immediately when switched on'}</span></div>
        <div>Free credits per account: <span className="text-admin-fg-default">{overview.config.allocation}</span></div>
        <div>
          Costs:{' '}
          <span className="text-admin-fg-default">
            {Object.entries(overview.config.costs).map(([skill, cost]) => `${SKILL_LABELS[skill] ?? skill} ${cost}`).join(' · ')}
          </span>
        </div>
        <div>
          Active weekly campaign:{' '}
          <span className="text-admin-fg-default">{overview.weeklyCampaign ? `${overview.weeklyCampaign.name} (${overview.weeklyCampaign.state})` : 'none'}</span>
        </div>
      </dl>

      {canWrite ? (
        <div className="mt-4 grid gap-3 md:grid-cols-3">
          <NativeSelect
            label="Switch to"
            value={target}
            onChange={(event) => setTarget(event.target.value as FreeTrialMode)}
            options={[
              { value: 'one_time', label: 'One-time trial (600 credits)' },
              { value: 'weekly', label: 'Weekly campaigns' },
            ]}
          />
          {target === 'one_time' ? (
            <Input
              label="Start (optional, your local time)"
              type="datetime-local"
              value={startsAt}
              onChange={(event) => setStartsAt(event.target.value)}
              hint="Blank starts it at once."
            />
          ) : <div />}
          <Input label="Reason (required)" value={reason} onChange={(event) => setReason(event.target.value)} placeholder="Why the mode changes" />
          <div className="md:col-span-3">
            <Button onClick={() => setConfirming(true)} disabled={busy || reason.trim().length < 3 || (target === overview.mode && !startsAt)}>
              Switch mode
            </Button>
          </div>
        </div>
      ) : null}
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      <ConfirmDialog
        open={confirming}
        title={target === 'one_time' ? 'Switch to the one-time free trial?' : 'Switch back to weekly campaigns?'}
        body={target === 'one_time'
          ? 'Weekly grants stop and the active weekly campaign is paused (its history is kept). Each eligible account gets its free credits once. Paid credits and entitlements are never touched. The change is audited with your reason.'
          : 'The one-time trial stops granting and spending. Wallets and their history are kept. You can then activate a weekly campaign again. The change is audited with your reason.'}
        actionLabel="Switch mode"
        busy={busy}
        onCancel={() => setConfirming(false)}
        onConfirm={() => void run()}
      />
    </section>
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

/** Keys the mode card owns: changing them must go through the audited mode switch, which also pauses the weekly campaign. */
const MODE_KEYS = new Set(['free_trial.mode', 'free_trial.one_time_starts_at']);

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
        Free credits, costs, the low-balance alert, the catalogue size, attempt time limits, protection checks, the offer and the links.
        Each value is checked against its range, applies within about 20 seconds and is audited. A changed allocation applies to wallets
        granted from then on; a wallet already granted is never topped up or reduced by it.
      </p>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {items ? (
        <ul className="mt-3 divide-y divide-admin-border">
          {items.map((item) => (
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

  const range = item.min !== null || item.max !== null ? ` Range ${item.min ?? '-'} to ${item.max ?? '-'}.` : '';
  return (
    <li className="grid gap-2 py-3 md:grid-cols-[minmax(0,1fr)_minmax(0,18rem)_auto] md:items-start">
      <div className="min-w-0">
        <p className="text-sm font-medium text-admin-fg-default">{item.label}</p>
        <p className="text-xs text-admin-fg-muted">{item.hint} Default {item.defaultValue || '(blank)'}.{range}</p>
        {item.updatedBy ? <p className="text-xs text-admin-fg-muted">Last changed by {item.updatedBy}{item.updatedAt ? `, ${formatBoth(item.updatedAt)}` : ''}.</p> : null}
        {error ? <p className="text-xs text-red-700 dark:text-red-300" role="alert">{error}</p> : null}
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
