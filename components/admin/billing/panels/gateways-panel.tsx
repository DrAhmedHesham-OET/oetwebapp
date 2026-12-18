'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { ArrowDown, ArrowUp, Plus, RotateCcw, Save } from 'lucide-react';

import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { Label } from '@/components/admin/ui/label';
import { Switch } from '@/components/admin/ui/switch';
import { toast } from '@/components/ui/toaster';
import { InlineAlert } from '@/components/ui/alert';
import {
  listAdminPaymentGateways,
  runAdminCheckoutSelfCheck,
  saveAdminPaymentGatewayLayout,
  pingAdminPaymentGateway,
  updateAdminPaymentGateway,
  type AdminPaymentGatewayDto,
  type AdminPaymentGatewayLayoutItem,
  type CheckoutSelfCheckReport,
} from '@/lib/api';

type Region = 'global' | 'egypt';

const REGIONS: { id: Region; title: string; description: string }[] = [
  {
    id: 'global',
    title: 'Global payments (outside Egypt)',
    description: 'Shown under "Pay globally" at checkout.',
  },
  {
    id: 'egypt',
    title: 'Inside Egypt payments',
    description:
      'Shown under "Pay inside Egypt" at checkout, above the InstaPay / Vodafone Cash / bank-transfer details.',
  },
];

/** Gateways the candidate checkout never offers, whatever the switch says. */
const HIDDEN_AT_CHECKOUT = new Set(['easykash']);

interface CredentialDraft {
  apiKey: string;
  hashApiKey: string;
  providerKey: string;
  webhookSecret: string;
  companyId: string;
  v3ClientId: string;
  v3ClientSecret: string;
  v3ApiBaseUrl: string;
}

const EMPTY_CREDENTIALS: CredentialDraft = {
  apiKey: '',
  hashApiKey: '',
  providerKey: '',
  webhookSecret: '',
  companyId: '',
  v3ClientId: '',
  v3ClientSecret: '',
  v3ApiBaseUrl: '',
};

function serverLayout(rows: AdminPaymentGatewayDto[], region: Region): AdminPaymentGatewayLayoutItem[] {
  return rows
    .filter((row) => row.region === region)
    .sort((a, b) => a.displayOrder - b.displayOrder || a.name.localeCompare(b.name))
    .map((row) => ({ name: row.name, isEnabled: row.isEnabled }));
}

function sameLayout(a: AdminPaymentGatewayLayoutItem[], b: AdminPaymentGatewayLayoutItem[]) {
  return a.length === b.length && a.every((item, index) => item.name === b[index]?.name && item.isEnabled === b[index]?.isEnabled);
}

export default function AdminPaymentGatewaysPage() {
  const [rows, setRows] = useState<AdminPaymentGatewayDto[]>([]);
  const [layoutDrafts, setLayoutDrafts] = useState<Partial<Record<Region, AdminPaymentGatewayLayoutItem[]>>>({});
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState<string | null>(null);
  const [credentialDrafts, setCredentialDrafts] = useState<Record<string, CredentialDraft>>({});
  const [selfCheck, setSelfCheck] = useState<CheckoutSelfCheckReport | null>(null);
  const [selfCheckBusy, setSelfCheckBusy] = useState(false);

  async function runSelfCheck() {
    setSelfCheckBusy(true);
    try {
      setSelfCheck(await runAdminCheckoutSelfCheck());
      setError(null);
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Could not run the checkout self-check.');
    } finally {
      setSelfCheckBusy(false);
    }
  }

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const next = await listAdminPaymentGateways();
      setRows(next);
      setCredentialDrafts(Object.fromEntries(next.map((row) => [row.name, {
        ...EMPTY_CREDENTIALS,
        providerKey: row.providerKey ?? '',
        companyId: row.companyId ?? '',
        v3ClientId: row.v3ClientId ?? '',
        v3ApiBaseUrl: row.v3ApiBaseUrl ?? '',
      }])));
      setError(null);
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Failed to load payment gateways.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  // One entry per gateway: credentials, labels and "configured" are per gateway, shared by its regions.
  const gatewayByName = useMemo(() => {
    const map = new Map<string, AdminPaymentGatewayDto>();
    for (const row of rows) if (!map.has(row.name)) map.set(row.name, row);
    return map;
  }, [rows]);
  const allNames = useMemo(() => [...gatewayByName.keys()], [gatewayByName]);

  async function saveRegion(region: Region) {
    const draft = layoutDrafts[region];
    if (!draft) return;
    setSaving(region);
    try {
      const saved = await saveAdminPaymentGatewayLayout(region, draft);
      setRows(saved);
      setLayoutDrafts((current) => {
        const next = { ...current };
        delete next[region];
        return next;
      });
      setError(null);
      toast.success(`${region === 'global' ? 'Global' : 'Inside Egypt'} payment order saved. Candidates see it now.`);
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Could not save the payment layout.');
    } finally {
      setSaving(null);
    }
  }

  async function pingGateway(row: AdminPaymentGatewayDto) {
    setSaving(row.name);
    try {
      const result = await pingAdminPaymentGateway(row.name);
      const where = result.environment ? ` (${result.environment}${result.apiVersion ? `, API ${result.apiVersion}` : ''})` : '';
      if (result.ok) toast.success(`${row.label} ping OK${where}: ${result.reason}.`);
      else toast.error(`${row.label} ping failed${where}: ${result.reason} (HTTP ${result.status}).`);
    } catch (err: unknown) {
      toast.error(err instanceof Error ? err.message : 'Ping failed.');
    } finally {
      setSaving(null);
    }
  }

  async function saveSecrets(row: AdminPaymentGatewayDto) {
    const draft = credentialDrafts[row.name];
    if (!draft) return;
    setSaving(row.name);
    try {
      await updateAdminPaymentGateway(row.name, {
        apiKey: draft.apiKey.trim() || undefined,
        hashApiKey: draft.hashApiKey.trim() || undefined,
        providerKey: draft.providerKey,
        webhookSecret: draft.webhookSecret.trim() || undefined,
        companyId: draft.companyId,
        ...(row.name === 'fawaterak'
          ? {
              v3ClientId: draft.v3ClientId,
              v3ClientSecret: draft.v3ClientSecret.trim() || undefined,
              v3ApiBaseUrl: draft.v3ApiBaseUrl,
            }
          : {}),
      });
      // Refresh status only: unsaved ordering drafts stay as they are.
      setRows(await listAdminPaymentGateways());
      setCredentialDrafts((current) => ({
        ...current,
        [row.name]: { ...draft, apiKey: '', hashApiKey: '', webhookSecret: '', v3ClientSecret: '' },
      }));
      toast.success(`${row.label} credentials saved.`);
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Could not save credentials.');
    } finally {
      setSaving(null);
    }
  }

  const credentialGateways = ['whop', 'fawaterak']
    .map((name) => gatewayByName.get(name))
    .filter((row): row is AdminPaymentGatewayDto => Boolean(row));

  return (
    <AdminTableLayout
      title="Payment Gateways"
      description="Choose which gateways candidates see at checkout, their order, and the MAIN gateway, separately for Global and Inside Egypt. Changes apply to candidates as soon as you save; no deploy needed."
    >
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {loading ? <p className="text-sm text-muted">Loading gateways…</p> : null}

      <div className="space-y-6">
        {REGIONS.map((region) => (
          <RegionSection
            key={region.id}
            regionId={region.id}
            title={region.title}
            description={region.description}
            serverItems={serverLayout(rows, region.id)}
            items={layoutDrafts[region.id] ?? serverLayout(rows, region.id)}
            gatewayByName={gatewayByName}
            allNames={allNames}
            busy={saving === region.id}
            onChange={(items) => setLayoutDrafts((current) => ({ ...current, [region.id]: items }))}
            onDiscard={() => setLayoutDrafts((current) => {
              const next = { ...current };
              delete next[region.id];
              return next;
            })}
            onSave={() => void saveRegion(region.id)}
          />
        ))}

        {credentialGateways.length > 0 ? (
          <section className="rounded-2xl border border-border bg-surface p-5 shadow-sm">
            <h2 className="text-lg font-semibold">Gateway credentials</h2>
            <p className="mt-1 text-sm text-muted">
              Keys are stored encrypted and shared by every region a gateway appears in. Saving keys never changes the order
              or the ON/OFF switches above.
            </p>
            <div className="mt-4 space-y-6">
              {credentialGateways.map((row) => {
                const draft = credentialDrafts[row.name] ?? EMPTY_CREDENTIALS;
                const busy = saving === row.name;
                const update = (patch: Partial<CredentialDraft>) =>
                  setCredentialDrafts((current) => ({ ...current, [row.name]: { ...draft, ...patch } }));
                return (
                  <div key={row.name} className="rounded-xl border border-border p-4">
                    <div className="flex flex-wrap items-center gap-2">
                      <h3 className="font-semibold">{row.label}</h3>
                      <Badge variant={row.isConfigured ? 'success' : 'warning'}>
                        {row.isConfigured ? 'Connected: keys saved' : 'Needs keys'}
                      </Badge>
                    </div>
                    <p className="mt-1 font-mono text-xs text-muted">/v1/payment/webhooks/{row.name}</p>
                    <div className="mt-3 grid gap-3 sm:grid-cols-2">
                      {row.name === 'whop' ? (
                        <>
                          <div>
                            <Label htmlFor={`${row.name}-api`}>Company API key</Label>
                            <Input
                              id={`${row.name}-api`}
                              type="password"
                              autoComplete="off"
                              placeholder={row.apiKeyMasked || 'Paste live key'}
                              value={draft.apiKey}
                              onChange={(event) => update({ apiKey: event.target.value })}
                            />
                          </div>
                          <div>
                            <Label htmlFor={`${row.name}-company`}>Company id</Label>
                            <Input
                              id={`${row.name}-company`}
                              value={draft.companyId}
                              onChange={(event) => update({ companyId: event.target.value })}
                            />
                          </div>
                          <div className="sm:col-span-2">
                            <Label htmlFor={`${row.name}-webhook`}>Webhook signing secret (required)</Label>
                            <Input
                              id={`${row.name}-webhook`}
                              type="password"
                              autoComplete="off"
                              placeholder={row.webhookSecretMasked || 'Paste signing secret'}
                              value={draft.webhookSecret}
                              onChange={(event) => update({ webhookSecret: event.target.value })}
                            />
                          </div>
                        </>
                      ) : (
                        <>
                          <div>
                            <Label htmlFor={`${row.name}-hash`}>HASH API key</Label>
                            <Input
                              id={`${row.name}-hash`}
                              type="password"
                              autoComplete="off"
                              placeholder={row.hashKeyMasked || 'Paste HASH key'}
                              value={draft.hashApiKey}
                              onChange={(event) => update({ hashApiKey: event.target.value })}
                            />
                          </div>
                          <div>
                            <Label htmlFor={`${row.name}-provider`}>Provider key</Label>
                            <Input
                              id={`${row.name}-provider`}
                              value={draft.providerKey}
                              onChange={(event) => update({ providerKey: event.target.value })}
                            />
                          </div>
                          <div>
                            <Label htmlFor={`${row.name}-v3-client`}>API v3 client id</Label>
                            <Input
                              id={`${row.name}-v3-client`}
                              autoComplete="off"
                              value={draft.v3ClientId}
                              onChange={(event) => update({ v3ClientId: event.target.value })}
                            />
                          </div>
                          <div>
                            <Label htmlFor={`${row.name}-v3-secret`}>API v3 client secret</Label>
                            <Input
                              id={`${row.name}-v3-secret`}
                              type="password"
                              autoComplete="off"
                              placeholder={row.v3SecretMasked || 'Paste client secret'}
                              value={draft.v3ClientSecret}
                              onChange={(event) => update({ v3ClientSecret: event.target.value })}
                            />
                          </div>
                          <div className="sm:col-span-2">
                            <Label htmlFor={`${row.name}-v3-base`}>API v3 base URL</Label>
                            <Input
                              id={`${row.name}-v3-base`}
                              placeholder="https://app.fawaterak.com (live) or https://staging.fawaterk.com (sandbox)"
                              value={draft.v3ApiBaseUrl}
                              onChange={(event) => update({ v3ApiBaseUrl: event.target.value })}
                            />
                            <p className="mt-1 text-xs text-muted">New payments use API v3 only when Admin &gt; Settings &gt; All backend tunables &gt; &quot;Fawaterk API version for new payments&quot; is set to v3.</p>
                          </div>
                        </>
                      )}
                      <div className="sm:col-span-2">
                        <Button type="button" onClick={() => void saveSecrets(row)} disabled={busy} startIcon={<Save className="h-4 w-4" />}>
                          Save credentials
                        </Button>
                        {row.name === 'fawaterak' ? (
                          <Button type="button" variant="secondary" className="ml-2" onClick={() => void pingGateway(row)} disabled={busy}>
                            Ping (read only)
                          </Button>
                        ) : null}
                      </div>
                    </div>
                  </div>
                );
              })}
            </div>
            <p className="mt-4 text-sm text-muted">
              Other gateways (Stripe, PayPal, Paymob, PayTabs, Checkout.com) take their keys from Runtime Settings; switch them
              on above only once their keys are in.
            </p>
          </section>
        ) : null}

        <section className="rounded-2xl border border-border bg-surface p-5 shadow-sm">
          <h2 className="text-lg font-semibold">Checkout self-check</h2>
          <p className="mt-1 text-sm text-muted">
            Changing the order or MAIN gateway only changes the order and the preselected gateway. Pay globally, Pay inside Egypt
            and UK bank transfer always show for every product. This check proves that on the live server, and reads which gateways
            and offline methods are live right now. It runs only when you click, charges nothing and changes nothing.
          </p>
          <div className="mt-3">
            <Button type="button" onClick={() => void runSelfCheck()} disabled={selfCheckBusy}>
              {selfCheckBusy ? 'Running…' : 'Run checkout self-check'}
            </Button>
          </div>
          {selfCheck ? (
            <div className="mt-4 space-y-2" aria-live="polite">
              <p className="text-sm font-semibold">
                {selfCheck.passed ? 'All checks passed' : `${selfCheck.failures} check(s) failed`}
                {selfCheck.warnings > 0 ? ` · ${selfCheck.warnings} warning(s)` : ''}
              </p>
              <ul className="space-y-2">
                {selfCheck.checks.map((check) => (
                  <li key={check.id} className="rounded-xl border border-border p-3">
                    <div className="flex flex-wrap items-center gap-2">
                      <Badge variant={check.status === 'pass' ? 'success' : check.status === 'warn' ? 'warning' : 'danger'}>
                        {check.status === 'pass' ? 'Pass' : check.status === 'warn' ? 'Warning' : 'Fail'}
                      </Badge>
                      <span className="text-sm font-medium">{check.title}</span>
                    </div>
                    <p className="mt-1 text-xs text-muted">{check.detail}</p>
                  </li>
                ))}
              </ul>
            </div>
          ) : null}
        </section>
      </div>
    </AdminTableLayout>
  );
}

interface RegionSectionProps {
  regionId: Region;
  title: string;
  description: string;
  /** What is saved on the server right now. */
  serverItems: AdminPaymentGatewayLayoutItem[];
  /** What is on screen (the server layout, or the unsaved draft). */
  items: AdminPaymentGatewayLayoutItem[];
  gatewayByName: Map<string, AdminPaymentGatewayDto>;
  allNames: string[];
  busy: boolean;
  onChange: (items: AdminPaymentGatewayLayoutItem[]) => void;
  onDiscard: () => void;
  onSave: () => void;
}

function RegionSection({
  regionId,
  title,
  description,
  serverItems,
  items,
  gatewayByName,
  allNames,
  busy,
  onChange,
  onDiscard,
  onSave,
}: RegionSectionProps) {
  const dirty = !sameLayout(items, serverItems);
  const isLive = (item: AdminPaymentGatewayLayoutItem) =>
    item.isEnabled && Boolean(gatewayByName.get(item.name)?.isConfigured) && !HIDDEN_AT_CHECKOUT.has(item.name);
  const live = items.filter(isLive);
  const mainName = live[0]?.name ?? null;
  const addable = allNames.filter((name) => !items.some((item) => item.name === name));
  const labelOf = (name: string) => gatewayByName.get(name)?.label ?? name;

  function move(index: number, delta: number) {
    const target = index + delta;
    const a = items[index];
    const b = items[target];
    if (!a || !b) return;
    const next = [...items];
    next[index] = b;
    next[target] = a;
    onChange(next);
  }

  function makeMain(index: number) {
    const next = [...items];
    const [moved] = next.splice(index, 1);
    if (!moved) return;
    onChange([{ ...moved, isEnabled: true }, ...next]);
  }

  function setEnabled(index: number, isEnabled: boolean) {
    onChange(items.map((item, i) => (i === index ? { ...item, isEnabled } : item)));
  }

  return (
    <section className="rounded-2xl border border-border bg-surface p-5 shadow-sm">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 className="text-lg font-semibold">{title}</h2>
          <p className="mt-1 text-sm text-muted">{description}</p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {dirty ? <Badge variant="warning">Unsaved changes</Badge> : <Badge variant="success">Saved</Badge>}
          <Button type="button" variant="ghost" size="sm" onClick={onDiscard} disabled={!dirty || busy} startIcon={<RotateCcw className="h-4 w-4" />}>
            Discard
          </Button>
          <Button type="button" size="sm" onClick={onSave} disabled={!dirty} loading={busy} startIcon={<Save className="h-4 w-4" />}>
            Save changes
          </Button>
        </div>
      </div>

      <p className="mt-3 text-sm">
        {live.length > 0 ? (
          <>
            Candidates see:{' '}
            {live.map((item, index) => (
              <span key={item.name}>
                {index > 0 ? ' → ' : ''}
                <strong>{labelOf(item.name)}</strong>
                {index === 0 ? ' (MAIN, preselected)' : ''}
              </span>
            ))}
          </>
        ) : (
          <span className="text-[var(--admin-warning)]">
            No gateway is live in this region, so candidates will see no card or wallet option here.
          </span>
        )}
      </p>

      <ol className="mt-4 space-y-2">
        {items.map((item, index) => {
          const gateway = gatewayByName.get(item.name);
          const isMain = item.name === mainName;
          const configured = Boolean(gateway?.isConfigured);
          const hidden = HIDDEN_AT_CHECKOUT.has(item.name);
          return (
            <li
              key={item.name}
              className="flex flex-wrap items-center gap-3 rounded-xl border border-border bg-background-light/40 p-3"
            >
              <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded-full bg-surface text-sm font-semibold">
                {index + 1}
              </span>
              <div className="min-w-0 flex-1">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="font-semibold">{labelOf(item.name)}</span>
                  {isMain ? <Badge variant="primary" intensity="solid">MAIN</Badge> : null}
                  <Badge variant={item.isEnabled ? 'success' : 'default'}>{item.isEnabled ? 'On' : 'Off'}</Badge>
                  <Badge variant={configured ? 'success' : 'warning'}>
                    {configured ? 'Connected' : 'Needs keys'}
                  </Badge>
                  {hidden ? <Badge variant="default">Not offered at checkout</Badge> : null}
                </div>
                {item.isEnabled && !configured ? (
                  <p className="mt-1 text-xs text-muted">
                    Switched on, but candidates will not see it until its keys are saved.
                  </p>
                ) : null}
              </div>
              <div className="flex items-center gap-1">
                <Button
                  type="button"
                  variant="ghost"
                  size="sm"
                  aria-label={`Move ${labelOf(item.name)} up`}
                  disabled={index === 0 || busy}
                  onClick={() => move(index, -1)}
                >
                  <ArrowUp className="h-4 w-4" />
                </Button>
                <Button
                  type="button"
                  variant="ghost"
                  size="sm"
                  aria-label={`Move ${labelOf(item.name)} down`}
                  disabled={index === items.length - 1 || busy}
                  onClick={() => move(index, 1)}
                >
                  <ArrowDown className="h-4 w-4" />
                </Button>
                <Button
                  type="button"
                  variant="secondary"
                  size="sm"
                  disabled={isMain || !configured || hidden || busy}
                  title={configured ? 'Move to the top and switch on' : 'Save this gateway\'s keys first'}
                  onClick={() => makeMain(index)}
                >
                  Make MAIN
                </Button>
              </div>
              <div className="flex items-center gap-2">
                <Label htmlFor={`gw-${regionId}-${item.name}`} className="text-sm">Enabled</Label>
                <Switch
                  id={`gw-${regionId}-${item.name}`}
                  checked={item.isEnabled}
                  disabled={busy}
                  onCheckedChange={(checked) => setEnabled(index, checked)}
                />
              </div>
            </li>
          );
        })}
      </ol>

      {addable.length > 0 ? (
        <div className="mt-4 flex flex-wrap items-center gap-2">
          <Plus className="h-4 w-4 text-muted" aria-hidden="true" />
          <Label htmlFor={`add-${regionId}`} className="text-sm">Add a gateway to this region</Label>
          <select
            id={`add-${regionId}`}
            className="rounded-lg border border-border bg-surface px-3 py-2 text-sm"
            value=""
            disabled={busy}
            onChange={(event) => {
              if (event.target.value) onChange([...items, { name: event.target.value, isEnabled: false }]);
            }}
          >
            <option value="">Choose…</option>
            {addable.map((name) => (
              <option key={name} value={name}>{labelOf(name)}</option>
            ))}
          </select>
          <span className="text-xs text-muted">It starts switched off; switch it on, then save.</span>
        </div>
      ) : null}
    </section>
  );
}
