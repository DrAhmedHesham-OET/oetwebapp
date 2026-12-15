'use client';

import { useCallback, useEffect, useState } from 'react';
import { ShieldCheck, Sparkles } from 'lucide-react';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { DataTable, type Column } from '@/components/ui/data-table';
import { Modal } from '@/components/ui/modal';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { apiClient } from '@/lib/api';

interface PricingRow {
  code: string;
  name: string;
  productCategory: string | null;
  status: string;
  currency: string;
  samiIncluded: boolean;
  ruleIncrease: number;
  oldPrice: number;
  increase: number;
  newPrice: number;
  state: string;
}

interface PricingResponse {
  rows: PricingRow[];
  pendingCount: number;
}

type PageStatus = 'loading' | 'success' | 'error';

const STATE_LABELS: Record<string, { label: string; variant: 'success' | 'warning' | 'default' | 'info' }> = {
  pending: { label: 'Ready to apply', variant: 'info' },
  applied: { label: 'Applied', variant: 'success' },
  already_at_new_price: { label: 'Already at the new price', variant: 'success' },
  owner_final: { label: 'Final price, includes Sami', variant: 'success' },
  differs_from_final: { label: 'Not changed: differs from final price', variant: 'warning' },
  differs_from_list: { label: 'Not changed: differs from list price', variant: 'warning' },
  no_list_price: { label: 'Not changed: no list price', variant: 'warning' },
  not_gbp: { label: 'Not changed: not GBP', variant: 'warning' },
  no_increase: { label: 'No increase', variant: 'default' },
  archived: { label: 'Archived', variant: 'default' },
};

function money(value: number, currency: string) {
  try {
    return new Intl.NumberFormat('en-GB', { style: 'currency', currency: currency || 'GBP' }).format(value);
  } catch {
    return `${value.toFixed(2)} ${currency}`;
  }
}

/**
 * Owner decision 2 (11 Oct 2026): the Sami price increase as one audited table. Packages that include
 * Sami get +£5 (Full / core / Full Crash Course) or +£3 (Mega Special, Double Special); everything
 * else is untouched. Apply changes only rows still at their list price.
 */
export default function SamiPricingPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [status, setStatus] = useState<PageStatus>('loading');
  const [rows, setRows] = useState<PricingRow[]>([]);
  const [pending, setPending] = useState(0);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setStatus('loading');
      const data = await apiClient.get<PricingResponse>('/v1/admin/billing/sami-pricing');
      setRows(data.rows);
      setPending(data.pendingCount);
      setStatus('success');
    } catch {
      setStatus('error');
    }
  }, []);

  useEffect(() => {
    if (isAuthenticated && role === 'admin') void load();
  }, [isAuthenticated, role, load]);

  const apply = useCallback(async () => {
    try {
      setSaving(true);
      setError(null);
      const data = await apiClient.post<PricingResponse>('/v1/admin/billing/sami-pricing/apply', {});
      setRows(data.rows);
      setPending(data.pendingCount);
      setConfirmOpen(false);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'The increase could not be applied.');
    } finally {
      setSaving(false);
    }
  }, []);

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'Billing', href: '/admin/billing' },
    { label: 'Sami pricing' },
  ];

  if (!isAuthenticated || role !== 'admin') {
    return (
      <AdminTableLayout title="Sami pricing" eyebrow="Billing" breadcrumbs={breadcrumbs}>
        <EmptyState
          title="Admin access required"
          description="Sign in with an admin account."
          illustration={<ShieldCheck className="h-8 w-8" />}
        />
      </AdminTableLayout>
    );
  }

  const columns: Column<PricingRow>[] = [
    {
      key: 'name',
      header: 'Package',
      render: (row) => (
        <div className="min-w-0">
          <p className="truncate text-sm font-medium text-admin-fg-strong">{row.name}</p>
          <p className="truncate text-xs text-admin-fg-muted">{row.code}</p>
        </div>
      ),
    },
    { key: 'oldPrice', header: 'Old price', render: (row) => <span className="text-sm">{money(row.oldPrice, row.currency)}</span> },
    {
      key: 'increase',
      header: 'Increase',
      render: (row) => (
        <span className="text-sm">
          {row.increase > 0 ? `+${money(row.increase, row.currency)}` : row.ruleIncrease > 0 ? `(rule +${money(row.ruleIncrease, row.currency)})` : 'None'}
        </span>
      ),
    },
    { key: 'newPrice', header: 'New price', render: (row) => <span className="text-sm font-semibold">{money(row.newPrice, row.currency)}</span> },
    {
      key: 'samiIncluded',
      header: 'Sami included',
      render: (row) => (
        <Badge variant={row.samiIncluded ? 'success' : 'default'} intensity="tinted" size="sm">
          {row.samiIncluded ? 'Yes' : 'No'}
        </Badge>
      ),
    },
    {
      key: 'state',
      header: 'Status',
      render: (row) => {
        const meta = STATE_LABELS[row.state] ?? { label: row.state, variant: 'default' as const };
        return (
          <Badge variant={meta.variant} intensity="tinted" size="sm">
            {meta.label}
          </Badge>
        );
      },
    },
  ];

  const appliedCount = rows.filter((r) => ['applied', 'already_at_new_price', 'owner_final'].includes(r.state)).length;
  const heldCount = rows.filter((r) => ['differs_from_final', 'differs_from_list', 'no_list_price', 'not_gbp'].includes(r.state)).length;

  return (
    <AdminTableLayout
      title="Sami pricing"
      description="+£5 Full, core and Full Crash Course; +£3 Mega and Double Special. Others unchanged."
      eyebrow="Billing"
      breadcrumbs={breadcrumbs}
      banner={
        status === 'success' ? (
          <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
            <KpiTile size="sm" label="Ready to apply" value={pending} tone="info" />
            <KpiTile size="sm" label="Applied" value={appliedCount} tone="success" />
            <KpiTile size="sm" label="Not changed" value={heldCount} tone="warning" hint="Price differs or no list price" />
            <KpiTile size="sm" label="Packages" value={rows.length} />
          </div>
        ) : undefined
      }
      actions={
        <Button variant="primary" size="sm" disabled={pending === 0 || saving} onClick={() => setConfirmOpen(true)}>
          <Sparkles className="mr-1.5 h-4 w-4" aria-hidden="true" />
          {pending === 0 ? 'Nothing to apply' : `Apply increase to ${pending} package${pending === 1 ? '' : 's'}`}
        </Button>
      }
    >
      <AsyncStateWrapper status={status} onRetry={load}>
        <DataTable columns={columns} data={rows} keyExtractor={(row) => row.code} emptyMessage="No packages found" />
      </AsyncStateWrapper>

      <Modal open={confirmOpen} onClose={() => setConfirmOpen(false)} title="Apply the Sami price increase?" size="md">
        <div className="space-y-3 text-sm">
          <p>
            This raises the price of {pending} package{pending === 1 ? '' : 's'} that include Sami, exactly as shown
            in the table. Each change is a normal catalog version with an audit entry. Packages whose price already
            differs from the list price are not touched.
          </p>
          {error ? <p className="text-xs text-danger">{error}</p> : null}
          <div className="flex justify-end gap-2">
            <Button variant="outline" size="sm" onClick={() => setConfirmOpen(false)} disabled={saving}>
              Cancel
            </Button>
            <Button variant="primary" size="sm" onClick={() => void apply()} loading={saving}>
              Apply increase
            </Button>
          </div>
        </div>
      </Modal>
    </AdminTableLayout>
  );
}
