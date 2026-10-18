'use client';

import { useEffect, useState } from 'react';
import { History as HistoryIcon } from 'lucide-react';
import { Badge } from '@/components/ui/badge';
import { Drawer } from '@/components/ui/modal';
import { EmptyState } from '@/components/admin/ui/empty-state';
import {
  getAdminBillingAddOnVersionHistoryData,
  getAdminBillingCouponVersionHistoryData,
  getAdminBillingPlanVersionHistoryData,
} from '@/lib/admin';
import type { AdminBillingCatalogVersionHistory } from '@/lib/types/admin';
import { filterCatalogVersionSummary } from './version-drawer-fields';

/**
 * One version-history drawer for every catalog editor (plans, add-ons, AI packages, coupons).
 * AI packages are add-on rows, so they use kind 'add_on'. Read-only: it never writes anything.
 */
export type CatalogHistoryKind = 'plan' | 'add_on' | 'coupon';
export type CatalogHistoryTarget = { kind: CatalogHistoryKind; id: string; name: string; code: string };

type HistoryStatus = 'loading' | 'success' | 'empty' | 'error';

function labelSummaryKey(key: string): string {
  return key
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/_/g, ' ')
    .replace(/^./, (char) => char.toUpperCase());
}

function formatSummaryValue(value: unknown): string {
  if (value == null || value === '') return 'N/A';
  if (typeof value === 'boolean') return value ? 'Yes' : 'No';
  if (typeof value === 'number') return value.toLocaleString();
  if (Array.isArray(value)) return value.length > 0 ? value.join(', ') : 'None';
  if (typeof value === 'object') return `${Object.keys(value).length} fields`;
  return String(value);
}

function statusVariant(status: string): 'success' | 'danger' | 'muted' {
  return status === 'active' ? 'success' : status === 'archived' ? 'danger' : 'muted';
}

/** The "v3 · 3 versions" chip shown next to a catalog row. Nothing until a version row exists. */
export function CatalogVersionMeta({
  versionCount,
  activeVersionNumber,
  latestVersionNumber,
}: {
  versionCount?: number;
  activeVersionNumber?: number | null;
  latestVersionNumber?: number | null;
}) {
  const count = versionCount ?? 0;
  if (count <= 0) return null;

  return (
    <div className="mt-1 flex flex-wrap items-center gap-1.5">
      <Badge variant="info">v{activeVersionNumber ?? latestVersionNumber ?? count}</Badge>
      <span className="text-xs text-muted">{count} {count === 1 ? 'version' : 'versions'}</span>
    </div>
  );
}

export function CatalogVersionHistoryDrawer({
  target,
  onClose,
}: {
  target: CatalogHistoryTarget | null;
  onClose: () => void;
}) {
  const [history, setHistory] = useState<AdminBillingCatalogVersionHistory | null>(null);
  const [status, setStatus] = useState<HistoryStatus>('empty');

  // Each open starts a fresh request; a late answer for a previous target is dropped (cancelled flag).
  useEffect(() => {
    if (!target) {
      setHistory(null);
      setStatus('empty');
      return undefined;
    }

    let cancelled = false;
    setHistory(null);
    setStatus('loading');

    void (async () => {
      try {
        const loaded = target.kind === 'plan'
          ? await getAdminBillingPlanVersionHistoryData(target.id)
          : target.kind === 'add_on'
            ? await getAdminBillingAddOnVersionHistoryData(target.id)
            : await getAdminBillingCouponVersionHistoryData(target.id);
        if (cancelled) return;

        if (loaded.subject.id !== target.id || loaded.subject.kind !== target.kind) {
          setStatus('error');
          return;
        }

        setHistory(loaded);
        setStatus(loaded.items.length > 0 ? 'success' : 'empty');
      } catch (error) {
        if (cancelled) return;
        console.error(error);
        setStatus('error');
      }
    })();

    return () => {
      cancelled = true;
    };
  }, [target]);

  return (
    <Drawer open={target !== null} onClose={onClose} title="Catalog Version History" className="sm:max-w-2xl">
      {target ? (
        <div className="space-y-5">
          <div className="border-b border-border pb-4">
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant="default">{(history?.subject.kind ?? target.kind).replace('_', ' ')}</Badge>
              {history?.subject.activeVersionNumber ? <Badge variant="info">Active v{history.subject.activeVersionNumber}</Badge> : null}
              {history?.subject.versionCount ? <Badge variant="default">{history.subject.versionCount} versions</Badge> : null}
            </div>
            <h2 className="mt-3 text-lg font-semibold text-admin-fg-strong">{history?.subject.name ?? target.name}</h2>
            <p className="mt-1 text-xs uppercase tracking-[0.12em] text-muted">{history?.subject.code ?? target.code}</p>
          </div>

          {status === 'loading' ? (
            <div className="space-y-3" role="status" aria-live="polite">
              {[0, 1, 2].map((item) => (
                <div key={item} className="h-24 animate-pulse rounded-lg bg-admin-bg-subtle" />
              ))}
            </div>
          ) : null}

          {status === 'error' ? (
            <EmptyState
              icon={<HistoryIcon className="h-10 w-10 text-muted" />}
              title="Version history unavailable"
              description="Refresh the page or try the selected catalog item again."
            />
          ) : null}

          {status === 'empty' ? (
            <EmptyState
              icon={<HistoryIcon className="h-10 w-10 text-muted" />}
              title="No versions found"
              description="This catalog item does not have recorded version rows yet."
            />
          ) : null}

          {status === 'success' && history ? (
            <div className="space-y-4">
              {history.items.map((version) => {
                const safeSummary = filterCatalogVersionSummary(version.summary);
                const summaryEntries = Object.entries(safeSummary)
                  .filter(([, value]) => value !== null && value !== undefined && value !== '')
                  .slice(0, 6);

                return (
                  <div key={version.id} className="relative border-l border-border pl-4">
                    <span className="absolute -left-1.5 top-2 h-3 w-3 rounded-full border-2 border-admin-bg-surface bg-admin-primary" aria-hidden="true" />
                    <div className="space-y-3 rounded-lg border border-border bg-surface p-4 shadow-sm">
                      <div className="flex flex-wrap items-start justify-between gap-3">
                        <div>
                          <div className="flex flex-wrap items-center gap-2">
                            <Badge variant={version.isActive ? 'success' : 'muted'}>v{version.versionNumber}</Badge>
                            {version.isLatest ? <Badge variant="info">Latest</Badge> : null}
                            <Badge variant={statusVariant(version.status)}>{version.status}</Badge>
                          </div>
                          <p className="mt-2 font-medium text-admin-fg-strong">{version.name}</p>
                          <p className="text-xs uppercase tracking-[0.12em] text-muted">{version.code}</p>
                        </div>
                        <div className="text-right text-xs text-muted">
                          <p>{new Date(version.createdAt).toLocaleString()}</p>
                          <p>{version.createdByAdminName ?? version.createdByAdminId ?? 'System'}</p>
                        </div>
                      </div>

                      {version.description ? <p className="text-sm text-muted">{version.description}</p> : null}

                      {summaryEntries.length > 0 ? (
                        <dl className="grid gap-2 text-sm sm:grid-cols-2">
                          {summaryEntries.map(([key, value]) => (
                            <div key={key} className="rounded-lg bg-admin-bg-subtle px-3 py-2">
                              <dt className="text-2xs uppercase tracking-[0.12em] text-muted">{labelSummaryKey(key)}</dt>
                              <dd className="mt-1 break-words font-medium text-admin-fg-strong">{formatSummaryValue(value)}</dd>
                            </div>
                          ))}
                        </dl>
                      ) : null}
                    </div>
                  </div>
                );
              })}
            </div>
          ) : null}
        </div>
      ) : null}
    </Drawer>
  );
}
