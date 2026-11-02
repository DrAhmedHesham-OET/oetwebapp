'use client';

import { Suspense, useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import type { ColumnDef } from '@tanstack/react-table';
import { Plus, RefreshCw, Ticket } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { DataTable } from '@/components/admin/ui/data-table';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { PageHeader } from '@/components/admin/ui/page-header';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { CampaignReport } from '@/components/admin/marketing/discount-codes/campaign-report';
import { formatLondon, formatMoney, statusLabel, statusTone } from '@/components/admin/marketing/discount-codes/shared';
import { InlineAlert } from '@/components/ui/alert';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import { fetchDiscountCodes, type DiscountCodeList, type DiscountCodeListItem } from '@/lib/api/admin-discount-codes';

const STATUS_OPTIONS = [
  { value: '', label: 'All campaigns' },
  { value: 'active', label: 'Active' },
  { value: 'scheduled', label: 'Scheduled' },
  { value: 'paused', label: 'Paused' },
  { value: 'draft', label: 'Draft' },
  { value: 'expired', label: 'Ended' },
  { value: 'exhausted', label: 'Used up' },
  { value: 'archived', label: 'Archived' },
];

function CampaignsTab({ canWrite }: { canWrite: boolean }) {
  const [status, setStatus] = useState('');
  const [data, setData] = useState<DiscountCodeList | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setData(await fetchDiscountCodes(status ? { status } : undefined));
    } catch (err) {
      console.error(err);
      setError(err instanceof Error ? err.message : 'The discount codes could not be loaded.');
    } finally {
      setLoading(false);
    }
  }, [status]);

  useEffect(() => {
    void load();
  }, [load]);

  const columns = useMemo<ColumnDef<DiscountCodeListItem>[]>(
    () => [
      {
        id: 'code',
        header: 'Code',
        accessorFn: (row) => `${row.coupon.code} ${row.coupon.name}`,
        cell: ({ row }) => (
          <div className="min-w-0">
            <p className="font-mono text-sm font-semibold text-admin-fg-default">{row.original.coupon.code}</p>
            <p className="truncate text-xs text-admin-fg-muted">{row.original.coupon.name}</p>
            {row.original.coupon.ownerName ? <p className="truncate text-xs text-admin-fg-muted">Owner: {row.original.coupon.ownerName}</p> : null}
          </div>
        ),
      },
      {
        id: 'offer',
        header: 'Offer',
        cell: ({ row }) => <span className="text-sm">{row.original.coupon.offerSummary}</span>,
      },
      {
        id: 'products',
        header: 'Products',
        cell: ({ row }) => {
          const coupon = row.original.coupon;
          const count = coupon.applicablePlanCodes.length + coupon.applicableAddOnCodes.length;
          return <span className="text-sm">{coupon.scopeMode === 'all' ? 'All products' : `${count} selected`}</span>;
        },
      },
      {
        id: 'schedule',
        header: 'Runs (UK time)',
        cell: ({ row }) => (
          <div className="text-xs text-admin-fg-muted">
            <p>{row.original.coupon.startsAt ? formatLondon(row.original.coupon.startsAt) : 'From publishing'}</p>
            <p>{row.original.coupon.endsAt ? formatLondon(row.original.coupon.endsAt) : 'No end date'}</p>
          </div>
        ),
      },
      {
        id: 'uses',
        header: 'Uses',
        cell: ({ row }) => (
          <span className="text-sm tabular-nums">
            {row.original.appliedRedemptions}
            {row.original.coupon.usageLimitTotal != null ? ` / ${row.original.coupon.usageLimitTotal}` : ''}
            {row.original.reservedRedemptions > 0 ? <span className="block text-xs text-admin-fg-muted">{row.original.reservedRedemptions} unpaid</span> : null}
          </span>
        ),
      },
      {
        id: 'discount',
        header: 'Discount given',
        cell: ({ row }) => <span className="text-sm tabular-nums">{formatMoney(row.original.discountGiven, row.original.coupon.currency)}</span>,
      },
      {
        id: 'status',
        header: 'Status',
        cell: ({ row }) => <Badge variant={statusTone(row.original.coupon.effectiveStatus)}>{statusLabel(row.original.coupon.effectiveStatus)}</Badge>,
      },
      {
        id: 'open',
        header: '',
        cell: ({ row }) => (
          <div className="flex justify-end">
            <Button asChild size="sm" variant="outline">
              <Link href={`/admin/marketing/discount-codes/${encodeURIComponent(row.original.coupon.id)}`} aria-label={`Open ${row.original.coupon.code}`}>
                Open
              </Link>
            </Button>
          </div>
        ),
      },
    ],
    [],
  );

  const kpis = data?.kpis;

  return (
    <div className="space-y-5">
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-5">
        <KpiTile size="sm" label="Active now" value={kpis?.active ?? 0} tone="success" loading={loading && !data} hint={`${kpis?.scheduled ?? 0} scheduled, ${kpis?.paused ?? 0} paused`} />
        <KpiTile size="sm" label="Campaigns" value={kpis?.campaigns ?? 0} loading={loading && !data} hint={`${kpis?.ended ?? 0} ended`} />
        <KpiTile size="sm" label="Paid uses" value={kpis?.appliedRedemptions ?? 0} loading={loading && !data} hint={`${kpis?.reservedRedemptions ?? 0} not paid yet`} />
        <KpiTile size="sm" label="Discount given" value={formatMoney(kpis?.discountGiven ?? 0)} tone="warning" loading={loading && !data} />
        <div className="col-span-2 flex items-end gap-2 lg:col-span-1">
          <NativeSelect label="Show" value={status} onChange={(event) => setStatus(event.target.value)} options={STATUS_OPTIONS} />
          <Button variant="outline" aria-label="Refresh" onClick={() => void load()} startIcon={<RefreshCw className="h-4 w-4" />}>
            <span className="sr-only">Refresh</span>
          </Button>
        </div>
      </div>

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      <DataTable
        columns={columns}
        data={data?.items ?? []}
        loading={loading}
        emptyMessage={canWrite ? 'No discount codes yet. Use New discount code to create the first one.' : 'No discount codes match.'}
        searchPlaceholder="Search by code or campaign name..."
      />
    </div>
  );
}

/**
 * Admin Panel > Marketing > Discount Codes. Every campaign is created, scheduled, paused and reported here, with no developer
 * needed. Pricing, eligibility, schedule and limits are enforced by the server at checkout on every payment route.
 */
export default function DiscountCodesPage() {
  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.BillingRead, AdminPermission.BillingWrite);
  const canWrite = hasPermission(user?.adminPermissions, AdminPermission.BillingWrite, AdminPermission.BillingCatalogWrite);

  if (!user) return null;
  if (!canRead) return <NoBillingPermission />;

  const tabs: HubTab[] = [
    { id: 'campaigns', label: 'Campaigns', render: () => <CampaignsTab canWrite={canWrite} /> },
    { id: 'report', label: 'Report (all campaigns)', render: () => <CampaignReport /> },
  ];

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Marketing"
        title="Discount codes"
        description="Create a code, choose the products, set the UK start and end time, publish, pause or stop it, and see exactly what it earned."
        icon={<Ticket aria-hidden className="h-5 w-5" />}
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Marketing', href: '/admin/marketing-analytics' },
          { label: 'Discount codes' },
        ]}
        actions={
          <Button asChild disabled={!canWrite} startIcon={<Plus className="h-4 w-4" />}>
            <Link href="/admin/marketing/discount-codes/new">New discount code</Link>
          </Button>
        }
      />
      <Suspense fallback={null}>
        <HubTabs tabs={tabs} />
      </Suspense>
    </AdminPageShell>
  );
}
