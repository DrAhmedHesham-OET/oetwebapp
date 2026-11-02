'use client';

import { useMemo, useState } from 'react';
import { Search } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import type { DiscountCatalogue } from '@/lib/api/admin-discount-codes';
import { formatMoney } from './shared';

interface PickerItem {
  kind: 'plan' | 'addon';
  code: string;
  name: string;
  price: number | null;
  currency: string;
  detail: string;
  group: string;
}

function titleCase(text: string): string {
  const cleaned = text.replace(/[-_]+/g, ' ').trim();
  return cleaned ? cleaned.charAt(0).toUpperCase() + cleaned.slice(1) : '';
}

/**
 * The live catalogue as a searchable, grouped checklist (profession variants are separate plan codes, so each is its own row).
 * Selected codes that are no longer in the catalogue stay visible under "Other selected codes" so they can be removed.
 */
export function ProductPicker({
  catalogue,
  planCodes,
  addOnCodes,
  onChange,
  disabled,
}: {
  catalogue: DiscountCatalogue | null;
  planCodes: string[];
  addOnCodes: string[];
  onChange: (planCodes: string[], addOnCodes: string[]) => void;
  disabled?: boolean;
}) {
  const [query, setQuery] = useState('');

  const items = useMemo<PickerItem[]>(() => {
    if (!catalogue) return [];
    const plans: PickerItem[] = catalogue.plans.map((plan): PickerItem => ({
      kind: 'plan',
      code: plan.code,
      name: plan.name,
      price: plan.price,
      currency: plan.currency,
      detail: [plan.profession && plan.profession !== 'all' ? titleCase(plan.profession) : '', plan.status !== 'active' ? plan.status : '']
        .filter(Boolean)
        .join(' | '),
      group: `Courses and packages: ${titleCase(plan.productCategory) || 'General'}`,
    }));
    const addOns: PickerItem[] = catalogue.addOns.map((addOn): PickerItem => ({
      kind: 'addon',
      code: addOn.code,
      name: addOn.name,
      price: addOn.price,
      currency: addOn.currency,
      detail: addOn.status !== 'active' ? addOn.status : '',
      group: `Add-ons: ${titleCase(addOn.aiPackageGroup) || titleCase(addOn.addonKind) || 'General'}`,
    }));
    return [...plans, ...addOns];
  }, [catalogue]);

  const known = useMemo(() => new Set(items.map((item) => `${item.kind}:${item.code.toLowerCase()}`)), [items]);
  const orphans = useMemo<PickerItem[]>(() => {
    const result: PickerItem[] = [];
    for (const code of planCodes) {
      if (!known.has(`plan:${code.toLowerCase()}`)) {
        result.push({ kind: 'plan', code, name: code, price: null, currency: 'GBP', detail: 'not in the live catalogue', group: 'Other selected codes' });
      }
    }
    for (const code of addOnCodes) {
      if (!known.has(`addon:${code.toLowerCase()}`)) {
        result.push({ kind: 'addon', code, name: code, price: null, currency: 'GBP', detail: 'not in the live catalogue', group: 'Other selected codes' });
      }
    }
    return result;
  }, [addOnCodes, known, planCodes]);

  const needle = query.trim().toLowerCase();
  const groups = useMemo(() => {
    const matching = [...items, ...orphans].filter(
      (item) => !needle || item.name.toLowerCase().includes(needle) || item.code.toLowerCase().includes(needle) || item.detail.toLowerCase().includes(needle),
    );
    const byGroup = new Map<string, PickerItem[]>();
    for (const item of matching) {
      const list = byGroup.get(item.group) ?? [];
      list.push(item);
      byGroup.set(item.group, list);
    }
    return [...byGroup.entries()];
  }, [items, needle, orphans]);

  const planSet = useMemo(() => new Set(planCodes.map((code) => code.toLowerCase())), [planCodes]);
  const addOnSet = useMemo(() => new Set(addOnCodes.map((code) => code.toLowerCase())), [addOnCodes]);
  const isSelected = (item: PickerItem) => (item.kind === 'plan' ? planSet : addOnSet).has(item.code.toLowerCase());

  const apply = (toggle: PickerItem[], select: boolean) => {
    const nextPlans = new Map<string, string>(planCodes.map((code): [string, string] => [code.toLowerCase(), code]));
    const nextAddOns = new Map<string, string>(addOnCodes.map((code): [string, string] => [code.toLowerCase(), code]));
    for (const item of toggle) {
      const target = item.kind === 'plan' ? nextPlans : nextAddOns;
      if (select) target.set(item.code.toLowerCase(), item.code);
      else target.delete(item.code.toLowerCase());
    }
    onChange([...nextPlans.values()], [...nextAddOns.values()]);
  };

  const selectedCount = planCodes.length + addOnCodes.length;

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-sm text-admin-fg-muted" aria-live="polite">
          <span className="font-semibold text-admin-fg-default">{selectedCount}</span> selected
          {catalogue ? '' : ' (loading the catalogue...)'}
        </p>
        {selectedCount > 0 ? (
          <button
            type="button"
            className="min-h-11 text-sm font-medium text-admin-primary underline-offset-2 hover:underline disabled:opacity-50"
            onClick={() => onChange([], [])}
            disabled={disabled}
          >
            Clear selection
          </button>
        ) : null}
      </div>

      <div className="relative">
        <Search aria-hidden className="pointer-events-none absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
        <input
          type="search"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          placeholder="Search by product name, code or profession"
          aria-label="Search products"
          className="block h-11 w-full rounded-[var(--admin-radius-lg)] border border-[var(--admin-border)] bg-[var(--admin-bg-surface)] pl-9 pr-3 text-sm text-[var(--admin-fg-default)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]"
        />
      </div>

      <div className="max-h-[28rem] space-y-2 overflow-y-auto rounded-[var(--admin-radius-lg)] border border-[var(--admin-border)] p-2" role="group" aria-label="Eligible products">
        {groups.length === 0 ? (
          <p className="p-3 text-sm text-admin-fg-muted">{catalogue ? 'No product matches your search.' : 'Loading the catalogue...'}</p>
        ) : (
          groups.map(([group, groupItems]) => {
            const allSelected = groupItems.every(isSelected);
            return (
              <details key={group} open={Boolean(needle) || groupItems.some(isSelected)} className="rounded-md border border-[var(--admin-border)]">
                <summary className="flex min-h-11 cursor-pointer items-center justify-between gap-2 px-3 text-sm font-semibold text-admin-fg-default">
                  <span>{group}</span>
                  <span className="text-xs font-normal text-admin-fg-muted">
                    {groupItems.filter(isSelected).length} of {groupItems.length}
                  </span>
                </summary>
                <div className="border-t border-[var(--admin-border)]">
                  <label className="flex min-h-11 cursor-pointer items-center gap-3 bg-admin-bg-subtle px-3 text-sm">
                    <input
                      type="checkbox"
                      className="h-4 w-4"
                      checked={allSelected}
                      disabled={disabled}
                      onChange={(event) => apply(groupItems, event.target.checked)}
                    />
                    <span className="font-medium">{allSelected ? 'Deselect' : 'Select'} everything shown in this group</span>
                  </label>
                  <ul>
                    {groupItems.map((item) => (
                      <li key={`${item.kind}:${item.code}`}>
                        <label className="flex min-h-11 cursor-pointer items-center gap-3 px-3 py-1.5 text-sm hover:bg-admin-bg-subtle">
                          <input
                            type="checkbox"
                            className="h-4 w-4 shrink-0"
                            checked={isSelected(item)}
                            disabled={disabled}
                            onChange={(event) => apply([item], event.target.checked)}
                          />
                          <span className="min-w-0 flex-1">
                            <span className="block truncate font-medium text-admin-fg-default">{item.name}</span>
                            <span className="block truncate font-mono text-xs text-admin-fg-muted">{item.code}</span>
                          </span>
                          {item.detail ? <Badge variant="outline" size="sm">{item.detail}</Badge> : null}
                          {item.price != null ? (
                            <span className="shrink-0 text-xs tabular-nums text-admin-fg-muted">{formatMoney(item.price, item.currency)}</span>
                          ) : null}
                        </label>
                      </li>
                    ))}
                  </ul>
                </div>
              </details>
            );
          })
        )}
      </div>
    </div>
  );
}
