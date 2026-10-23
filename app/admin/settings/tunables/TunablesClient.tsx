'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { Search } from 'lucide-react';
import { Toast } from '@/components/ui/alert';
import { apiClient } from '@/lib/api';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import { AdminSettingsLayout } from '@/components/admin/layout/admin-settings-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { getApiErrorMessage } from '../runtime-settings-transforms';

type TunableKind = 'int' | 'decimal' | 'bool' | 'text' | 'csv' | 'choice';

interface TunableItem {
  key: string;
  area: string;
  label: string;
  hint: string;
  kind: TunableKind;
  unit: string | null;
  min: number | null;
  max: number | null;
  choices: string[] | null;
  restartRequired: boolean;
  defaultValue: string;
  deploymentValue: string | null;
  storedValue: string | null;
  effectiveValue: string;
  updatedBy: string | null;
  updatedAt: string | null;
}

interface TunablesResponse {
  items: TunableItem[];
  duplicates: string[];
}

const DESCRIPTION =
  'Every backend switch, model, limit, interval and threshold, editable without a deploy. A blank value returns to the built-in default. Changes apply within about 20 seconds.';
const BREADCRUMBS = [{ label: 'Admin', href: '/admin' }, { label: 'Settings', href: '/admin/settings' }, { label: 'All backend tunables' }];

const inputClass =
  'w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-default shadow-sm focus:border-[var(--admin-primary)] focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]';

function TunableRow({ item, onSaved, onError }: { item: TunableItem; onSaved: (next: TunableItem) => void; onError: (message: string) => void }) {
  const shown = item.storedValue ?? item.effectiveValue;
  const [draft, setDraft] = useState(shown);
  const [busy, setBusy] = useState(false);
  const dirty = draft !== shown;
  const changed = item.storedValue !== null;

  useEffect(() => setDraft(item.storedValue ?? item.effectiveValue), [item.storedValue, item.effectiveValue]);

  const send = async (value: string | null) => {
    setBusy(true);
    try {
      const next = await apiClient.put<TunableItem>(`/v1/admin/tunables/${encodeURIComponent(item.key)}`, { value });
      onSaved(next);
    } catch (err) {
      onError(getApiErrorMessage(err, `Could not save ${item.label}.`));
    } finally {
      setBusy(false);
    }
  };

  const id = `tunable-${item.key}`;
  let control;
  if (item.kind === 'bool') {
    control = (
      <input
        id={id}
        type="checkbox"
        className="h-5 w-5"
        checked={draft.toLowerCase() === 'true'}
        onChange={(event) => setDraft(event.target.checked ? 'true' : 'false')}
      />
    );
  } else if (item.kind === 'choice') {
    control = (
      <select id={id} className={inputClass} value={draft} onChange={(event) => setDraft(event.target.value)}>
        {(item.choices ?? []).map((choice) => (
          <option key={choice} value={choice}>
            {choice}
          </option>
        ))}
      </select>
    );
  } else if (item.kind === 'text' || item.kind === 'csv') {
    control = <input id={id} type="text" className={inputClass} value={draft} onChange={(event) => setDraft(event.target.value)} />;
  } else {
    control = (
      <input
        id={id}
        type="number"
        inputMode="decimal"
        step={item.kind === 'int' ? 1 : 'any'}
        min={item.min ?? undefined}
        max={item.max ?? undefined}
        className={inputClass}
        value={draft}
        onChange={(event) => setDraft(event.target.value)}
      />
    );
  }

  const range =
    item.min !== null && item.max !== null ? `${item.min} to ${item.max}${item.unit ? ` ${item.unit}` : ''}` : item.unit ?? '';

  return (
    <div className="grid grid-cols-1 gap-3 border-t border-admin-border py-4 first:border-t-0 md:grid-cols-[minmax(0,1fr)_minmax(0,18rem)_auto] md:items-start">
      <div className="min-w-0">
        <label htmlFor={id} className="text-sm font-semibold tracking-tight text-admin-fg-strong">
          {item.label}
        </label>
        {changed ? <Badge className="ml-2" variant="primary">Changed</Badge> : null}
        {item.restartRequired ? <Badge className="ml-2" variant="warning">Restart needed</Badge> : null}
        <p className="mt-1 text-xs leading-5 text-admin-fg-muted">{item.hint}</p>
        <p className="mt-1 text-xs text-admin-fg-muted">
          Default <span className="font-mono">{item.defaultValue || '(empty)'}</span>
          {item.deploymentValue !== null ? <> · deployment value <span className="font-mono">{item.deploymentValue}</span> (used until you set one)</> : null}
          {range ? ` · ${range}` : ''} · <span className="font-mono">{item.key}</span>
          {item.updatedBy ? ` · set by ${item.updatedBy}` : ''}
        </p>
      </div>
      <div className="min-w-0">{control}</div>
      <div className="flex gap-2">
        <Button variant="primary" size="sm" disabled={!dirty || busy} loading={busy} loadingText="Saving…" onClick={() => void send(draft)}>
          Save
        </Button>
        <Button variant="secondary" size="sm" disabled={!changed || busy} onClick={() => void send(null)}>
          Reset
        </Button>
      </div>
    </div>
  );
}

export function TunablesClient() {
  const { user } = useAuth();
  const isSystemAdmin = hasPermission(user?.adminPermissions ?? null, AdminPermission.SystemAdmin);
  const [data, setData] = useState<TunablesResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [query, setQuery] = useState('');
  const [toast, setToast] = useState<{ variant: 'success' | 'error'; message: string } | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      setData(await apiClient.get<TunablesResponse>('/v1/admin/tunables'));
    } catch (err) {
      setToast({ variant: 'error', message: getApiErrorMessage(err, 'Could not load the tunables.') });
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (isSystemAdmin) void load();
  }, [isSystemAdmin, load]);

  const groups = useMemo(() => {
    const needle = query.trim().toLowerCase();
    const map = new Map<string, TunableItem[]>();
    for (const item of data?.items ?? []) {
      if (needle && !`${item.area} ${item.label} ${item.key} ${item.hint}`.toLowerCase().includes(needle)) continue;
      map.set(item.area, [...(map.get(item.area) ?? []), item]);
    }
    return [...map.entries()];
  }, [data, query]);

  const replace = (next: TunableItem) => {
    setData((current) => (current ? { ...current, items: current.items.map((i) => (i.key === next.key ? next : i)) } : current));
    setToast({ variant: 'success', message: `${next.label} saved.` });
  };

  if (!isSystemAdmin) {
    return (
      <AdminSettingsLayout title="All backend tunables" description={DESCRIPTION} breadcrumbs={BREADCRUMBS}>
        <Card surface="tinted-warning">
          <CardContent className="p-8 pt-8">
            <EmptyState variant="error" size="md" title="System administrator access required" description="Backend tunables need the system_admin permission." />
          </CardContent>
        </Card>
      </AdminSettingsLayout>
    );
  }

  return (
    <AdminSettingsLayout title="All backend tunables" description={DESCRIPTION} breadcrumbs={BREADCRUMBS}>
      <div className="mb-4 flex items-center gap-2">
        <Search className="h-4 w-4 text-admin-fg-muted" aria-hidden="true" />
        <input
          type="search"
          className={inputClass}
          placeholder="Search by name, area or key"
          aria-label="Search tunables"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
        />
      </div>

      {data && data.duplicates.length > 0 ? (
        <p className="mb-4 text-sm text-admin-fg-muted">Duplicate keys ignored: {data.duplicates.join(', ')}</p>
      ) : null}

      {loading ? (
        <div className="space-y-3" aria-busy="true">
          <Skeleton className="h-24 w-full" />
          <Skeleton className="h-24 w-full" />
        </div>
      ) : groups.length === 0 ? (
        <Card>
          <CardContent className="p-8 pt-8">
            <EmptyState
              variant="default"
              size="md"
              title={query ? 'No tunable matches your search' : 'No tunables declared yet'}
              description="Other backend settings live in Runtime Settings, AI Pipelines, AI Providers and the policy pages."
            />
          </CardContent>
        </Card>
      ) : (
        <div className="space-y-4">
          {groups.map(([area, items]) => (
            <Card key={area}>
              <CardContent className="p-5 pt-5">
                <h2 className="text-base font-semibold text-admin-fg-strong">
                  {area} <span className="text-sm font-normal text-admin-fg-muted">({items.length})</span>
                </h2>
                <div className="mt-2">
                  {items.map((item) => (
                    <TunableRow key={item.key} item={item} onSaved={replace} onError={(message) => setToast({ variant: 'error', message })} />
                  ))}
                </div>
              </CardContent>
            </Card>
          ))}
        </div>
      )}

      {toast && <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} />}
    </AdminSettingsLayout>
  );
}

export default TunablesClient;
