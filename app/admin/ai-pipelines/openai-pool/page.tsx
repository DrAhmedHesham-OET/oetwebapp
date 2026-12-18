'use client';

/**
 * OpenAI funding pool control centre. It shows the real funding ladder for OpenAI-bound Web App work:
 * API credits (the approved gift order, then earliest-expiring) -> Codex seats (token + rolling quota state) -> the configured paid fallback.
 * Amounts are recorded grant face values and the ledger is an estimate; the OpenAI billing console and the invoices remain the authority.
 */

import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { AlertTriangle, CalendarClock, KeyRound, RefreshCw, ShieldCheck, Trash2 } from 'lucide-react';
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
import { CodexAccessTokenPanel } from '@/components/domain/admin/ai-pipelines/codex-access-token-panel';
import { toast } from '@/components/ui/toaster';
import { apiClient } from '@/lib/api';
import {
  createOpenAiGrant,
  deleteOpenAiGrant,
  fetchOpenAiPool,
  fetchOpenAiPoolLedger,
  fetchOpenAiPoolLedgerCsv,
  updateOpenAiGrant,
  type OpenAiGrantInput,
  type OpenAiPoolApiAccount,
  type OpenAiPoolGrantView,
  type OpenAiPoolLedger,
  type OpenAiPoolOrderRow,
  type OpenAiPoolOverview,
} from '@/lib/api/openai-pool';

const BREADCRUMBS = [
  { label: 'Admin', href: '/admin' },
  { label: 'AI Pipelines', href: '/admin/ai-pipelines' },
  { label: 'OpenAI funding pool' },
];

const SETTING_KEYS = [
  'speaking.openai_funding_pool_enabled',
  'openai.pool.account_order',
  'openai.pool.skip_expired_grant_accounts',
  'openai.pool.reset_alert_enabled',
  'openai.pool.reset_alert_email',
  'openai.pool.reset_alert_repeat_hours',
  'openai.pool.paid_alert_enabled',
  'openai.pool.paid_alert_cooldown_hours',
  'openai.pool.grant_expiry_alert_days',
  'openai.pool.no_gift_route_alert_enabled',
  'openai.pool.gift_alert_cooldown_hours',
  'openai.pool.alert_scan_minutes',
  'ai.gemini.monthly_cap_usd',
  'ai.gemini.alert_pcts',
  'ai.pool.max_window_alert_pct',
  'ai.pool.max_window_alert_cooldown_hours',
] as const;

interface TunableItem {
  key: string;
  label: string;
  hint: string;
  kind: 'int' | 'decimal' | 'bool' | 'text' | 'csv' | 'choice';
  unit: string | null;
  min: number | null;
  max: number | null;
  effectiveValue: string;
  storedValue: string | null;
}

interface GrantDraft {
  id: string | null;
  accountId: string;
  label: string;
  kind: 'promo' | 'monthly' | 'other';
  amountUsd: string;
  startsOn: string;
  expiresOn: string;
  notes: string;
  isActive: boolean;
}

function errorText(err: unknown): string {
  const e = err as { userMessage?: string; message?: string };
  return e?.userMessage || e?.message || 'Something went wrong.';
}

function money(value: number): string {
  return `$${Number(value ?? 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
}

function when(iso: string | null | undefined): string {
  return iso ? new Date(iso).toLocaleString() : 'No timestamp';
}

function toLocalInput(iso: string): string {
  const d = new Date(iso);
  const local = new Date(d.getTime() - d.getTimezoneOffset() * 60_000);
  return local.toISOString().slice(0, 16);
}

function freshDraft(accountId: string): GrantDraft {
  const start = new Date();
  const end = new Date(start.getTime() + 7 * 24 * 60 * 60 * 1000);
  return {
    id: null,
    accountId,
    label: '',
    kind: 'promo',
    amountUsd: '',
    startsOn: toLocalInput(start.toISOString()),
    expiresOn: toLocalInput(end.toISOString()),
    notes: '',
    isActive: true,
  };
}

const GRANT_BADGE: Record<string, { label: string; variant: 'success' | 'warning' | 'muted' | 'danger' | 'info' }> = {
  active: { label: 'Active', variant: 'success' },
  upcoming: { label: 'Upcoming', variant: 'info' },
  expired: { label: 'Expired', variant: 'muted' },
  disabled: { label: 'Disabled', variant: 'muted' },
};

const STANDING_BADGE: Record<string, { label: string; variant: 'success' | 'warning' | 'muted' | 'danger' }> = {
  serving: { label: 'Serving', variant: 'success' },
  parked: { label: 'Parked: high estimate', variant: 'warning' },
  cooldown: { label: 'Quota cooldown', variant: 'danger' },
  drained: { label: 'Drained by admin', variant: 'muted' },
  unknown: { label: 'Unknown', variant: 'muted' },
};

function orderBadge(row: OpenAiPoolOrderRow): { label: string; variant: 'success' | 'warning' | 'muted' | 'danger' | 'info' } {
  if (row.accountId === null) return { label: 'Paid key, always last', variant: 'info' };
  if (row.skipped) return { label: 'Skipped: grants expired', variant: 'muted' };
  if (row.parkedUntil) return { label: 'Parked', variant: 'danger' };
  if (row.capReached) return { label: 'At request cap', variant: 'warning' };
  return row.tried ? { label: 'Tried', variant: 'success' } : { label: 'Not tried', variant: 'muted' };
}

function usd(value: number): string {
  return `$${Number(value ?? 0).toFixed(4)}`;
}

function isoDay(date: Date): string {
  return date.toISOString().slice(0, 10);
}

function saveBlob(blob: Blob, fileName: string) {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.click();
  URL.revokeObjectURL(url);
}

function SettingRow({ item, onSaved, onError }: { item: TunableItem; onSaved: (next: TunableItem) => void; onError: (m: string) => void }) {
  const shown = item.storedValue ?? item.effectiveValue;
  const [draft, setDraft] = useState(shown);
  const [busy, setBusy] = useState(false);
  useEffect(() => setDraft(item.storedValue ?? item.effectiveValue), [item.storedValue, item.effectiveValue]);
  const dirty = draft !== shown;

  async function save(reset = false) {
    setBusy(true);
    try {
      const next = await apiClient.put<TunableItem>(`/v1/admin/tunables/${encodeURIComponent(item.key)}`, { value: reset ? null : draft });
      onSaved(next);
    } catch (err) {
      onError(errorText(err));
    } finally {
      setBusy(false);
    }
  }

  const id = `pool-setting-${item.key}`;
  return (
    <div className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-3">
      <div className="flex flex-col gap-2 sm:flex-row sm:items-start sm:justify-between">
        <div className="min-w-0 space-y-1">
          <label htmlFor={id} className="block text-sm font-semibold text-admin-fg-strong">{item.label}</label>
          <p className="text-2xs leading-relaxed text-admin-fg-muted">{item.hint}</p>
          <p className="font-mono text-2xs text-admin-fg-muted">{item.key}</p>
        </div>
        <div className="flex shrink-0 flex-wrap items-center gap-2">
          {item.kind === 'bool' ? (
            <label className="flex items-center gap-2 text-xs text-admin-fg-muted">
              <Switch id={id} checked={draft.toLowerCase() === 'true'} onCheckedChange={(checked) => setDraft(checked ? 'true' : 'false')} aria-label={item.label} />
              {draft.toLowerCase() === 'true' ? 'On' : 'Off'}
            </label>
          ) : (
            <Input
              id={id}
              size="sm"
              type={item.kind === 'int' || item.kind === 'decimal' ? 'number' : 'text'}
              value={draft}
              min={item.min ?? undefined}
              max={item.max ?? undefined}
              onChange={(e) => setDraft(e.target.value)}
              wrapperClassName="w-64"
            />
          )}
          <Button size="sm" variant="primary" disabled={!dirty || busy} onClick={() => void save(false)}>{busy ? 'Saving…' : 'Save'}</Button>
          {item.storedValue !== null && (
            <Button size="sm" variant="ghost" disabled={busy} onClick={() => void save(true)}>Default</Button>
          )}
        </div>
      </div>
    </div>
  );
}

export default function OpenAiPoolPage() {
  const [data, setData] = useState<OpenAiPoolOverview | null>(null);
  const [tunables, setTunables] = useState<TunableItem[] | null>(null);
  const [tunablesError, setTunablesError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [draft, setDraft] = useState<GrantDraft | null>(null);
  const [saving, setSaving] = useState(false);
  const [deleTING, setDeleting] = useState<string | null>(null);
  const [ledger, setLedger] = useState<OpenAiPoolLedger | null>(null);
  const [ledgerError, setLedgerError] = useState<string | null>(null);
  const [ledgerBusy, setLedgerBusy] = useState(false);
  const [ledgerFrom, setLedgerFrom] = useState(() => isoDay(new Date(Date.now() - 29 * 24 * 60 * 60 * 1000)));
  const [ledgerTo, setLedgerTo] = useState(() => isoDay(new Date()));

  const load = useCallback(async () => {
    setError(null);
    try {
      const next = await fetchOpenAiPool();
      setData(next);
      setDraft((current) => current ?? (next.apiAccounts[0] ? freshDraft(next.apiAccounts[0].id) : null));
    } catch (err) {
      setError(errorText(err));
    } finally {
      setLoading(false);
    }
  }, []);

  const loadTunables = useCallback(async () => {
    try {
      const res = await apiClient.get<{ items: TunableItem[] }>('/v1/admin/tunables');
      setTunables(res.items.filter((item) => (SETTING_KEYS as readonly string[]).includes(item.key)));
      setTunablesError(null);
    } catch (err) {
      setTunablesError(errorText(err));
    }
  }, []);

  useEffect(() => { void load(); void loadTunables(); }, [load, loadTunables]);

  async function saveGrant() {
    if (!draft) return;
    const amount = Number(draft.amountUsd);
    if (!draft.accountId) { toast.error('Add or choose an OpenAI API funding account first.'); return; }
    if (!draft.label.trim()) { toast.error('Enter a label for the grant.'); return; }
    if (!Number.isFinite(amount) || amount <= 0) { toast.error('Enter an amount above zero.'); return; }
    if (!draft.startsOn || !draft.expiresOn) { toast.error('Enter the start and expiry times.'); return; }
    const input: OpenAiGrantInput = {
      accountId: draft.accountId,
      label: draft.label.trim(),
      kind: draft.kind,
      amountUsd: amount,
      startsAt: new Date(draft.startsOn).toISOString(),
      expiresAt: new Date(draft.expiresOn).toISOString(),
      notes: draft.notes.trim() || null,
      isActive: draft.isActive,
    };
    setSaving(true);
    try {
      const next = draft.id ? await updateOpenAiGrant(draft.id, input) : await createOpenAiGrant(input);
      setData(next);
      setDraft(freshDraft(draft.accountId));
      toast.success(draft.id ? 'Grant updated. Funding order refreshed.' : 'Grant added. Funding order refreshed.');
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setSaving(false);
    }
  }

  async function loadLedger() {
    setLedgerBusy(true);
    setLedgerError(null);
    try {
      setLedger(await fetchOpenAiPoolLedger(ledgerFrom, ledgerTo));
    } catch (err) {
      setLedgerError(errorText(err));
    } finally {
      setLedgerBusy(false);
    }
  }

  async function downloadLedgerCsv() {
    setLedgerBusy(true);
    try {
      saveBlob(await fetchOpenAiPoolLedgerCsv(ledgerFrom, ledgerTo), `openai-pool-ledger-${ledgerFrom}-${ledgerTo}.csv`);
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setLedgerBusy(false);
    }
  }

  function downloadLedgerJson() {
    if (!ledger) return;
    saveBlob(new Blob([JSON.stringify(ledger, null, 2)], { type: 'application/json' }), `openai-pool-ledger-${ledger.from}-${ledger.to}.json`);
  }

  async function removeGrant(grant: OpenAiPoolGrantView) {
    if (!window.confirm(`Delete the grant "${grant.label}" (${money(grant.amountUsd)})? This does not move any OpenAI credit.`)) return;
    setDeleting(grant.id);
    try {
      await deleteOpenAiGrant(grant.id);
      toast.success('Grant removed.');
      await load();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setDeleting(null);
    }
  }

  function editGrant(grant: OpenAiPoolGrantView) {
    setDraft({
      id: grant.id,
      accountId: grant.accountId,
      label: grant.label,
      kind: (grant.kind === 'monthly' || grant.kind === 'other' ? grant.kind : 'promo'),
      amountUsd: String(grant.amountUsd),
      startsOn: toLocalInput(grant.startsAt),
      expiresOn: toLocalInput(grant.expiresAt),
      notes: grant.notes ?? '',
      isActive: grant.isActive,
    });
  }

  const accountOptions = useMemo(
    () => (data?.apiAccounts ?? []).map((a) => ({ value: a.id, label: `${a.label} (…${a.apiKeyHint || '????'})${a.isActive ? '' : ' (inactive)'}` })),
    [data],
  );

  const layoutProps = {
    title: 'OpenAI funding pool',
    description: 'One funding ladder for OpenAI API credits and Codex seats: gift credit in the approved order first (expired or parked accounts are skipped), then Codex seats, then the configured paid fallback.',
    breadcrumbs: BREADCRUMBS,
    actions: (
      <Button variant="outline" size="sm" onClick={() => { setLoading(true); void load(); }} aria-label="Refresh OpenAI pool">
        <RefreshCw className="h-4 w-4" aria-hidden="true" /> Refresh
      </Button>
    ),
  };

  if (!data) {
    return (
      <AdminSettingsLayout {...layoutProps}>
        {error ? (
          <Card surface="tinted-danger"><CardContent className="p-4"><div role="alert" className="flex items-start gap-2 text-sm text-admin-danger"><AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" /><span>{error}</span></div></CardContent></Card>
        ) : <><Skeleton className="h-32 w-full" /><Skeleton className="h-64 w-full" /></>}
      </AdminSettingsLayout>
    );
  }

  const expiredCount = data.grants.filter((g) => g.state === 'expired').length;

  return (
    <AdminSettingsLayout {...layoutProps}>
      <KpiStrip className="sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile label="Active API credit" value={money(data.totals.activeCreditUsd)} hint={expiredCount > 0 ? `${expiredCount} recorded grant${expiredCount === 1 ? '' : 's'} expired` : 'Recorded face value'} tone="info" />
        <KpiTile label="Next credit expiry" value={data.totals.nextExpiry ? new Date(data.totals.nextExpiry).toLocaleDateString() : 'None'} hint={data.totals.nextExpiry ? new Date(data.totals.nextExpiry).toLocaleTimeString() : 'No active grant'} tone={data.totals.nextExpiry ? 'warning' : 'default'} />
        <KpiTile label="Codex seats serving" value={`${data.totals.codexSeatsServing} of ${data.totals.codexSeatCount}`} hint="Active and not parked" tone={data.totals.codexSeatsServing > 0 ? 'success' : 'warning'} />
        <KpiTile label="Paid fallback" value={data.totals.paidFallbackConfigured ? 'Configured' : 'Missing'} hint="Alerts only, never blocked" tone={data.totals.paidFallbackConfigured ? 'default' : 'danger'} />
      </KpiStrip>

      {data.warnings.map((warning) => (
        <Card key={warning.code} surface="tinted-warning">
          <CardContent className="flex items-start gap-2 p-4 text-sm">
            <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
            <span>{warning.message}</span>
          </CardContent>
        </Card>
      ))}

      {!data.switches.resetAlertEnabled && (
        <Card surface="tinted-warning">
          <CardContent className="flex items-start gap-2 p-4 text-sm">
            <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
            <span>The all-seats-exhausted e-mail alert is OFF.</span>
          </CardContent>
        </Card>
      )}

      <SettingsSection
        id="order"
        title="Funding order in use"
        description="Gift credit first, in the approved order, then the configured paid key. An account that is expired, parked or at its request cap is not tried. The paid key is never a pool account and always serves last."
      >
        {data.orderMismatch ? (
          <Card surface="tinted-warning">
            <CardContent className="space-y-1 p-4 text-sm">
              <p className="flex items-center gap-2 font-semibold"><AlertTriangle className="h-4 w-4 shrink-0" aria-hidden="true" />Live voice is not following the approved order</p>
              <ul className="list-disc space-y-0.5 pl-6 text-2xs">
                {data.orderMismatchReasons.map((reason) => <li key={reason}>{reason}</li>)}
              </ul>
            </CardContent>
          </Card>
        ) : (
          <p className="text-2xs leading-relaxed text-admin-fg-muted">
            {data.approvedOrder.length > 0
              ? 'Live voice follows the approved order.'
              : 'No approved order is saved, so the built-in rule applies: earliest-expiring active grant first, then saved priority. Set “Approved gift account order” below to pin the order.'}
          </p>
        )}
        <div className="space-y-1 text-sm text-admin-fg-default">
          <p><span className="font-semibold text-admin-fg-strong">Approved order:</span> {data.approvedOrder.length > 0 ? data.approvedOrder.join(' → ') : 'not set'}</p>
          <p><span className="font-semibold text-admin-fg-strong">Tried now:</span> {data.effectiveOrder.join(' → ')}</p>
          <p className="text-2xs text-admin-fg-muted">
            Skipping accounts whose grants have all expired is {data.skipExpiredGrantAccounts ? 'ON' : 'OFF'}. An account with no recorded grant stays eligible.
          </p>
        </div>
        <ol className="space-y-2">
          {data.orderDisclosure.map((row) => {
            const badge = orderBadge(row);
            return (
              <li key={`${row.rank}-${row.label}`} className="flex flex-col gap-1 rounded-admin-lg border border-admin-border bg-admin-bg-surface p-3 sm:flex-row sm:items-start sm:justify-between">
                <div className="flex min-w-0 items-start gap-2">
                  <span className="flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-admin-bg-subtle text-xs font-bold text-admin-fg-strong">{row.rank}</span>
                  <div className="min-w-0">
                    <p className="text-sm font-semibold text-admin-fg-strong">{row.label}</p>
                    <p className="text-2xs leading-relaxed text-admin-fg-muted">{row.reason}</p>
                  </div>
                </div>
                <div className="flex shrink-0 flex-wrap gap-1.5">
                  {row.listed && <Badge variant="info">In approved order</Badge>}
                  <Badge variant={badge.variant}>{badge.label}</Badge>
                </div>
              </li>
            );
          })}
        </ol>
      </SettingsSection>

      <SettingsSection
        id="ladder"
        title="Funding ladder"
        description="OpenAI API credits cannot be moved between accounts or used for Codex, and Codex seats cannot pay OpenAI API calls. The pool chooses an eligible source for each new call; it never rewrites the saved AI pipeline order."
      >
        <ol className="grid gap-3 md:grid-cols-3">
          <li className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-4">
            <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">1 · API credits</p>
            <p className="mt-1 text-sm text-admin-fg-default">The approved gift account order first, then the other funding accounts by earliest-expiring active grant. Accounts whose grants have all expired are skipped. Applies to live voice now; the configured paid key is always last.</p>
          </li>
          <li className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-4">
            <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">2 · Codex seats</p>
            <p className="mt-1 text-sm text-admin-fg-default">Only Codex-compatible text work. Healthy seats are spread across calls; a real quota refusal parks one seat until its reset. Estimated high usage never skips free capacity.</p>
          </li>
          <li className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-4">
            <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">3 · Paid fallback</p>
            <p className="mt-1 text-sm text-admin-fg-default">Serves only when the earlier eligible sources are unavailable. Alerts are sent once per cooldown; no dollar ceiling blocks usage.</p>
          </li>
        </ol>
        <p className="text-2xs leading-relaxed text-admin-fg-muted">
          Recorded amounts are grant face values, not a live OpenAI balance. OpenAI can refuse a funded account at any time; that refusal moves the next call on and parks the account. Check the OpenAI billing console for the authoritative balance.
        </p>
      </SettingsSection>

      <SettingsSection
        id="api-credits"
        title="API credit accounts and grants"
        description="Add the API key as an account under Admin → AI Providers → “OpenAI funding sources (live voice key pool)”. Then record its credit grant here so expiry order is automatic."
        actions={<Link href="/admin/ai-providers" className="text-xs font-semibold text-admin-primary hover:underline">Open AI Providers →</Link>}
      >
        {data.apiAccounts.length === 0 ? (
          <Card surface="tinted-warning">
            <CardContent className="p-4 text-sm">
              No OpenAI funding account exists yet. Open <Link href="/admin/ai-providers" className="font-semibold underline">AI Providers</Link>, find <strong>OpenAI funding sources (live voice key pool)</strong>, and add the credit-owning API key. Never paste a key into chat.
            </CardContent>
          </Card>
        ) : (
          <div className="space-y-3">
            {data.apiAccounts.map((account) => (
              <ApiAccountCard key={account.id} account={account} onEdit={editGrant} onDelete={(g) => void removeGrant(g)} deleting={deleTING} />
            ))}
          </div>
        )}

        {draft && data.apiAccounts.length > 0 && (
          <div className="mt-4 rounded-admin-lg border border-admin-border bg-admin-bg-subtle p-4">
            <div className="mb-3 flex items-center justify-between gap-2">
              <div>
                <p className="text-sm font-semibold text-admin-fg-strong">{draft.id ? 'Edit credit grant' : 'Record a credit grant'}</p>
                <p className="text-2xs text-admin-fg-muted">Use the grant amount and exact expiry shown in the OpenAI billing console. One grant per real credit allocation; do not count the same workspace credit once per seat.</p>
              </div>
              {draft.id && <Button variant="ghost" size="sm" onClick={() => setDraft(freshDraft(draft.accountId))}>Cancel edit</Button>}
            </div>
            <div className="grid gap-3 md:grid-cols-2">
              <NativeSelect label="Funding account" value={draft.accountId} options={accountOptions} onChange={(e) => setDraft({ ...draft, accountId: e.target.value })} />
              <Input label="Grant label" value={draft.label} onChange={(e) => setDraft({ ...draft, label: e.target.value })} placeholder="e.g. Support $8 free trial" maxLength={60} />
              <NativeSelect label="Kind" value={draft.kind} options={[{ value: 'promo', label: 'Promotional / free trial' }, { value: 'monthly', label: 'Monthly / recurring credit' }, { value: 'other', label: 'Other API credit' }]} onChange={(e) => setDraft({ ...draft, kind: e.target.value as GrantDraft['kind'] })} />
              <Input label="Amount (USD)" type="number" min="0.01" step="0.01" value={draft.amountUsd} onChange={(e) => setDraft({ ...draft, amountUsd: e.target.value })} placeholder="8.00" />
              <Input label="Starts at (your local time)" type="datetime-local" value={draft.startsOn} onChange={(e) => setDraft({ ...draft, startsOn: e.target.value })} />
              <Input label="Expires at (your local time)" type="datetime-local" value={draft.expiresOn} onChange={(e) => setDraft({ ...draft, expiresOn: e.target.value })} />
              <Input label="Notes (optional)" value={draft.notes} onChange={(e) => setDraft({ ...draft, notes: e.target.value })} placeholder="Billing owner, promo reference" maxLength={80} />
              <div className="flex items-end">
                <label className="flex items-center gap-2 pb-2 text-sm text-admin-fg-default">
                  <Switch checked={draft.isActive} onCheckedChange={(checked) => setDraft({ ...draft, isActive: checked })} aria-label="Grant active" />
                  Grant is active
                </label>
              </div>
            </div>
            <div className="mt-3 flex flex-wrap items-center gap-2">
              <Button variant="primary" disabled={saving} onClick={() => void saveGrant()}>{saving ? 'Saving…' : draft.id ? 'Save grant' : 'Add grant'}</Button>
              <p className="text-2xs text-admin-fg-muted">The pool sorts active grants by earliest expiry automatically after every save.</p>
            </div>
          </div>
        )}
      </SettingsSection>

      <SettingsSection
        id="codex-seats"
        title="Codex seats"
        description="Each seat is one ChatGPT Business Codex identity. Seats spread concurrent Codex-compatible calls, park individually on a real five-hour or weekly limit and return after reset. Tokens are write-only. A manual quota reset is never consumed automatically."
        actions={<Link href="/admin/ai-pipelines" className="text-xs font-semibold text-admin-primary hover:underline">Open AI Pipelines →</Link>}
      >
        <div className="grid gap-3 lg:grid-cols-2">
          {data.codexSeats.map((seat) => {
            const sb = STANDING_BADGE[seat.standing] ?? STANDING_BADGE.unknown;
            return (
              <Card key={seat.providerCode}>
                <CardContent className="space-y-3 p-4">
                  <div className="flex flex-wrap items-start justify-between gap-2">
                    <div>
                      <p className="font-semibold text-admin-fg-strong">{seat.name}</p>
                      <p className="font-mono text-2xs text-admin-fg-muted">{seat.providerCode}</p>
                    </div>
                    <div className="flex flex-wrap gap-1.5">
                      <Badge variant={seat.isActive ? 'success' : 'muted'}>{seat.isActive ? 'Provider active' : 'Provider inactive'}</Badge>
                      <Badge variant={sb.variant}>{sb.label}</Badge>
                    </div>
                  </div>
                  {seat.windows.length > 0 ? (
                    <div className="grid gap-2 sm:grid-cols-2">
                      {seat.windows.map((w) => (
                        <div key={w.label} className="rounded-admin-md border border-admin-border bg-admin-bg-subtle p-2">
                          <div className="flex items-center justify-between text-xs">
                            <span className="font-semibold text-admin-fg-default">{w.label === '5h' ? 'Rolling 5 hours' : 'Weekly'}</span>
                            <span className="tabular-nums text-admin-fg-muted">{w.usedPct === null ? 'unknown' : `${Math.round(w.usedPct * 100)}% used`}</span>
                          </div>
                          <p className="mt-1 text-2xs text-admin-fg-muted">Resets: {when(w.resetsAt)}</p>
                        </div>
                      ))}
                    </div>
                  ) : <p className="text-2xs text-admin-fg-muted">No quota window reported (sidecar unreachable or no cap). Rotation still reacts to real quota refusals.</p>}
                  {seat.cooldownUntil && <p className="text-2xs text-admin-fg-muted">Parked until {when(seat.cooldownUntil)}{seat.lastQuotaErrorKind ? ` · ${seat.lastQuotaErrorKind}` : ''}</p>}
                  {!seat.isActive && <p className="text-2xs text-admin-fg-muted">This seat is seeded inactive. Enable its provider row and keep it as an enabled hop in AI Pipelines after its token verifies.</p>}
                  <CodexAccessTokenPanel providerCode={seat.providerCode} status={seat.accessToken} onChanged={() => load()} />
                </CardContent>
              </Card>
            );
          })}
        </div>
        <p className="mt-3 text-2xs leading-relaxed text-admin-fg-muted">
          Access tokens are created at chatgpt.com/admin/access-tokens. They expire: replace an expiring token before it lapses and verify it; no stored-login fallback from another seat is configured for the dedicated fourth sidecar. Quota-alert e-mails go only to <strong>{data.alertsSingleRecipient ?? 'the configured recipient'}</strong>. Last all-seats-exhausted alert: {when(data.lastCodexAlertAt)}.
        </p>
      </SettingsSection>

      <SettingsSection
        id="ledger"
        title="Usage ledger (estimates, not invoices)"
        description="Read only. Per day and funding label: live voice sessions, provider-billed minutes and the estimated cost at the live voice rate, plus other OpenAI usage records. Nothing here is an invoice, a card charge or a balance."
      >
        <div className="flex flex-wrap items-end gap-2">
          <Input label="From (UTC date)" type="date" value={ledgerFrom} onChange={(e) => setLedgerFrom(e.target.value)} wrapperClassName="w-44" />
          <Input label="To (UTC date)" type="date" value={ledgerTo} onChange={(e) => setLedgerTo(e.target.value)} wrapperClassName="w-44" />
          <Button variant="primary" size="sm" disabled={ledgerBusy || !ledgerFrom || !ledgerTo} onClick={() => void loadLedger()}>{ledgerBusy ? 'Loading…' : 'Load ledger'}</Button>
          <Button variant="outline" size="sm" disabled={ledgerBusy || !ledgerFrom || !ledgerTo} onClick={() => void downloadLedgerCsv()}>Download CSV</Button>
          <Button variant="outline" size="sm" disabled={!ledger} onClick={downloadLedgerJson}>Download JSON</Button>
        </div>
        {ledgerError && (
          <Card surface="tinted-danger"><CardContent className="p-4"><div role="alert" className="flex items-start gap-2 text-sm text-admin-danger"><AlertTriangle className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" /><span>{ledgerError}</span></div></CardContent></Card>
        )}
        {ledger && (
          <div className="space-y-4">
            <p className="text-2xs leading-relaxed text-admin-fg-muted">{ledger.range}. {ledger.statement}</p>
            <LedgerTable
              title={ledger.liveVoice.title}
              head={['Day', 'Provider', 'Funding label', 'Basis', 'Sessions', 'Provider-billed min', 'Estimated min', 'Estimated USD']}
              empty={ledger.liveVoice.rows.length === 0}
            >
              {ledger.liveVoice.rows.map((row) => (
                <tr key={`${row.day}-${row.provider}-${row.fundingLabel}-${row.fundingBasis}`} className="border-t border-admin-border">
                  <td className="px-3 py-1.5">{row.day}</td>
                  <td className="px-3 py-1.5">{row.provider}</td>
                  <td className="px-3 py-1.5">{row.fundingLabel}</td>
                  <td className="px-3 py-1.5">{row.fundingBasis.replace(/_/g, ' ')}</td>
                  <td className="px-3 py-1.5">{row.sessions}</td>
                  <td className="px-3 py-1.5">{row.providerBilledMinutes}</td>
                  <td className="px-3 py-1.5">{row.estimatedMinutes}</td>
                  <td className="px-3 py-1.5">{usd(row.estimatedUsd)}</td>
                </tr>
              ))}
            </LedgerTable>
            <p className="text-2xs leading-relaxed text-admin-fg-muted">
              Rates used: {ledger.liveVoice.rates.map((r) => `${r.provider} ${usd(r.perMinuteUsd)} per minute (${r.source})`).join('; ')}.
              Minutes the provider billed (reported by the browser) count once per session; other minutes are connected time. Token prices are not applied.
              {ledger.liveVoice.truncated && ' The row limit was reached, so older sessions in this range are missing.'}
            </p>
            <LedgerTable
              title={ledger.aiUsage.title}
              head={['Day', 'Provider', 'Key source', 'Account', 'Calls', 'Successful', 'Estimated USD', 'Basis']}
              empty={ledger.aiUsage.rows.length === 0}
            >
              {ledger.aiUsage.rows.map((row) => (
                <tr key={`${row.day}-${row.providerId}-${row.keySource}-${row.accountId ?? 'none'}`} className="border-t border-admin-border">
                  <td className="px-3 py-1.5">{row.day}</td>
                  <td className="px-3 py-1.5">{row.providerId}</td>
                  <td className="px-3 py-1.5">{row.keySource}</td>
                  <td className="px-3 py-1.5">{row.accountLabel}</td>
                  <td className="px-3 py-1.5">{row.calls}</td>
                  <td className="px-3 py-1.5">{row.successes}</td>
                  <td className="px-3 py-1.5">{usd(row.estimatedUsd)}</td>
                  <td className="px-3 py-1.5">{row.basis}</td>
                </tr>
              ))}
            </LedgerTable>
            <LedgerTable
              title={ledger.recordedGrants.title}
              head={['Grant', 'Account', 'Kind', 'State', 'Face value', 'Starts', 'Expires']}
              empty={ledger.recordedGrants.rows.length === 0}
            >
              {ledger.recordedGrants.rows.map((grant) => (
                <tr key={grant.id} className="border-t border-admin-border">
                  <td className="px-3 py-1.5">{grant.label}</td>
                  <td className="px-3 py-1.5">{data.apiAccounts.find((a) => a.id === grant.accountId)?.label ?? grant.accountId}</td>
                  <td className="px-3 py-1.5">{grant.kind}</td>
                  <td className="px-3 py-1.5">{grant.state}</td>
                  <td className="px-3 py-1.5">{money(grant.faceValueUsd)}</td>
                  <td className="px-3 py-1.5">{when(grant.startsAt)}</td>
                  <td className="px-3 py-1.5">{when(grant.expiresAt)}</td>
                </tr>
              ))}
            </LedgerTable>
            <Card>
              <CardContent className="space-y-1 p-4 text-sm">
                <p className="font-semibold text-admin-fg-strong">{ledger.notRecorded.title}</p>
                <p className="text-2xs text-admin-fg-muted">
                  Live voice sessions with no funding account on record: {ledger.notRecorded.liveVoiceSessionsFundingNotRecorded}. Other usage calls with no account: {ledger.notRecorded.aiUsageCallsWithoutAccount}.
                </p>
                <ul className="list-disc space-y-0.5 pl-5 text-2xs text-admin-fg-muted">
                  {ledger.notRecorded.notes.map((note) => <li key={note}>{note}</li>)}
                </ul>
              </CardContent>
            </Card>
            <Card>
              <CardContent className="space-y-1 p-4 text-sm">
                <p className="font-semibold text-admin-fg-strong">
                  Gemini this month ({ledger.geminiMonth.month}): {money(ledger.geminiMonth.totalUsd)} estimated
                  {ledger.geminiMonth.capUsd > 0 ? ` of the ${money(ledger.geminiMonth.capUsd)} cap you entered (${ledger.geminiMonth.percentOfCap ?? 0}%)` : ' (no cap entered)'}
                </p>
                <p className="text-2xs text-admin-fg-muted">
                  Text {money(ledger.geminiMonth.textUsd)} plus Live {money(ledger.geminiMonth.liveUsd)}. Gemini text and Gemini Live use one key and share one cap. {ledger.geminiMonth.basis}
                </p>
              </CardContent>
            </Card>
          </div>
        )}
      </SettingsSection>

      <SettingsSection
        id="settings"
        title="Pool switches and alerts"
        description="Every control here is a backend tunable and applies within about 20 seconds. Quota alerts go to one recipient only. No CC, BCC, admin broadcast or fallback. Changes are audited."
      >
        {tunablesError ? (
          <Card surface="tinted-warning"><CardContent className="p-4 text-sm">Could not load tunables: {tunablesError}. <Link href="/admin/settings/tunables" className="font-semibold underline">Open All backend tunables</Link>.</CardContent></Card>
        ) : !tunables ? (
          <Skeleton className="h-40 w-full" />
        ) : (
          <div className="space-y-3">
            {tunables.map((item) => (
              <SettingRow key={item.key} item={item} onSaved={(next) => { setTunables((rows) => rows?.map((r) => (r.key === next.key ? next : r)) ?? null); void load(); }} onError={(m) => toast.error(m)} />
            ))}
            <p className="text-2xs text-admin-fg-muted">Changing the alert recipient is a deliberate Super Admin action and is audited. It never fans out automatically to another address.</p>
            <Card>
              <CardContent className="space-y-1 p-4 text-2xs leading-relaxed text-admin-fg-muted">
                <p className="text-sm font-semibold text-admin-fg-strong">Gemini and Claude Max spend alerts</p>
                <p>
                  Gemini text and Gemini Live use one key, so they share one monthly cap. The cap above is a copy you type from Google AI Studio; the platform cannot read the real one. Alert thresholds: {data.spendAlerts.geminiAlertPcts.length > 0 ? `${data.spendAlerts.geminiAlertPcts.join(', ')}% of ` : 'none set, of '}{data.spendAlerts.geminiMonthlyCapUsd > 0 ? money(data.spendAlerts.geminiMonthlyCapUsd) : 'no cap entered (alerts off)'}. Each alert says it is an estimate, and the AI Studio figure prevails.
                </p>
                <p>
                  Claude Max window alert: {data.spendAlerts.maxWindowAlertPct > 0 ? `at ${data.spendAlerts.maxWindowAlertPct}% of the 5-hour or weekly window` : 'off'}. These are alerts only. Neither Gemini nor Max is ever gated, demoted or removed from a plan by this page.
                </p>
              </CardContent>
            </Card>
          </div>
        )}
      </SettingsSection>
    </AdminSettingsLayout>
  );
}

function LedgerTable({ title, head, empty, children }: { title: string; head: string[]; empty: boolean; children: ReactNode }) {
  return (
    <div className="space-y-1">
      <p className="text-sm font-semibold text-admin-fg-strong">{title}</p>
      {empty ? (
        <p className="text-2xs text-admin-fg-muted">Nothing recorded in this range.</p>
      ) : (
        <div className="overflow-x-auto rounded-admin-md border border-admin-border">
          <table className="w-full text-left text-2xs tabular-nums">
            <thead className="bg-admin-bg-subtle text-admin-fg-muted">
              <tr>{head.map((label) => <th key={label} scope="col" className="px-3 py-1.5 font-semibold">{label}</th>)}</tr>
            </thead>
            <tbody>{children}</tbody>
          </table>
        </div>
      )}
    </div>
  );
}

function ApiAccountCard({
  account,
  onEdit,
  onDelete,
  deleting,
}: {
  account: OpenAiPoolApiAccount;
  onEdit: (grant: OpenAiPoolGrantView) => void;
  onDelete: (grant: OpenAiPoolGrantView) => void;
  deleting: string | null;
}) {
  return (
    <Card>
      <CardContent className="space-y-3 p-4">
        <div className="flex flex-wrap items-start justify-between gap-2">
          <div className="flex items-center gap-2">
            <span className="flex h-7 w-7 items-center justify-center rounded-full bg-admin-bg-subtle text-xs font-bold text-admin-fg-strong">{account.order}</span>
            <div>
              <p className="font-semibold text-admin-fg-strong">{account.label}</p>
              <p className="text-2xs text-admin-fg-muted"><KeyRound className="mr-1 inline h-3 w-3" aria-hidden="true" />API key …{account.apiKeyHint || '????'} · saved priority {account.priority}</p>
            </div>
          </div>
          <div className="flex flex-wrap gap-1.5">
            <Badge variant={account.isActive ? 'success' : 'muted'}>{account.isActive ? 'Account active' : 'Account disabled'}</Badge>
            {account.skippedByRule && <Badge variant="muted">Skipped: grants expired</Badge>}
            {account.parkedUntil && <Badge variant="danger">Parked until {when(account.parkedUntil)}</Badge>}
          </div>
        </div>
        {(account.parkedUntil || account.lastRefusalReason || account.lastCheckedAt) && (
          <div className="space-y-0.5 text-2xs text-admin-fg-muted">
            {account.parkedUntil && <p>Parked until: {when(account.parkedUntil)}. After that time the pool tries this account again.</p>}
            {account.lastRefusalReason && <p>Last refusal reason: {account.lastRefusalReason}</p>}
            {account.lastCheckedAt && <p>Last admin check of this key: {when(account.lastCheckedAt)}.</p>}
            <p>The pool keeps no refusal text of its own, so the reason is worked out from the account state and the last admin check.</p>
          </div>
        )}
        {account.grants.length === 0 ? (
          <p className="text-2xs text-admin-fg-muted">No credit grant recorded. This account stays in priority order behind credited accounts and before the configured paid key. Record a grant to move it by earliest expiry.</p>
        ) : (
          <ul className="space-y-2">
            {account.grants.map((grant) => {
              const badge = GRANT_BADGE[grant.state] ?? GRANT_BADGE.disabled;
              return (
                <li key={grant.id} className="flex flex-col gap-2 rounded-admin-md border border-admin-border bg-admin-bg-subtle p-3 sm:flex-row sm:items-center sm:justify-between">
                  <div className="min-w-0">
                    <div className="flex flex-wrap items-center gap-2">
                      <span className="text-sm font-semibold text-admin-fg-strong">{money(grant.amountUsd)} · {grant.label}</span>
                      <Badge variant={badge.variant}>{badge.label}</Badge>
                      <span className="text-2xs uppercase tracking-wide text-admin-fg-muted">{grant.kind}</span>
                    </div>
                    <p className="mt-1 flex items-center gap-1 text-2xs text-admin-fg-muted"><CalendarClock className="h-3 w-3" aria-hidden="true" />{when(grant.startsAt)} → {when(grant.expiresAt)}</p>
                    {grant.notes && <p className="mt-1 text-2xs text-admin-fg-muted">{grant.notes}</p>}
                  </div>
                  <div className="flex shrink-0 gap-1.5">
                    <Button size="sm" variant="outline" onClick={() => onEdit(grant)}>Edit</Button>
                    <Button size="sm" variant="ghost" disabled={deleting === grant.id} onClick={() => onDelete(grant)} aria-label={`Delete ${grant.label}`}><Trash2 className="h-3.5 w-3.5" aria-hidden="true" /></Button>
                  </div>
                </li>
              );
            })}
          </ul>
        )}
      </CardContent>
    </Card>
  );
}
