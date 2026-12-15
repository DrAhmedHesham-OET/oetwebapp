'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import type { ColumnDef } from '@tanstack/react-table';
import { Calculator, RefreshCw, TrendingUp } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { DataTable } from '@/components/admin/ui/data-table';
import { Input } from '@/components/admin/ui/input';
import { PageHeader } from '@/components/admin/ui/page-header';
import { Badge } from '@/components/admin/ui/badge';
import { InlineAlert } from '@/components/ui/alert';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import { formatMoney } from '@/lib/money';
import {
  fetchAdminBillingContribution,
  type AdminBillingContributionResponse,
} from '@/lib/api';

/**
 * F-132 — revenue versus AI cost on one cash-basis window.
 *
 * The honesty rule shapes the whole page: payment fees, support cost and
 * refund fees have no backing table, so they render as "Not tracked" — never
 * as a number, and never as a zero — and the contribution figure is labelled
 * as an overstatement of margin by exactly those untracked costs.
 */
export default function AdminContributionPage() {
  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.BillingRead, AdminPermission.BillingWrite);

  const today = useMemo(() => new Date().toISOString().slice(0, 10), []);
  const monthAgo = useMemo(() => {
    const d = new Date();
    d.setDate(d.getDate() - 30);
    return d.toISOString().slice(0, 10);
  }, []);

  const [from, setFrom] = useState(monthAgo);
  const [to, setTo] = useState(today);
  const [data, setData] = useState<AdminBillingContributionResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setData(await fetchAdminBillingContribution({ from, to }));
    } catch (err) {
      console.error(err);
      setData(null);
      setError(err instanceof Error ? err.message : 'Failed to load the contribution view.');
    } finally {
      setLoading(false);
    }
  }, [from, to]);

  useEffect(() => {
    void load();
  }, [load]);

  if (!user) return null;
  if (!canRead) return <NoBillingPermission />;

  /** USD figures: null means "could not be computed", which never renders as 0. */
  const usd = (value: number | null, currency = 'USD') =>
    value === null ? <span className="text-admin-fg-muted">Not computable</span> : formatMoney(value, { currency });

  const untracked = (label: string, reason: string) => (
    <Card>
      <CardHeader className="pb-2">
        <CardTitle className="text-sm font-medium text-admin-fg-muted">{label}</CardTitle>
      </CardHeader>
      <CardContent>
        <Badge variant="warning" intensity="tinted" size="sm">
          Not tracked
        </Badge>
        <p className="mt-2 text-xs text-admin-fg-muted">{reason}</p>
      </CardContent>
    </Card>
  );

  const legColumns: ColumnDef<AdminBillingContributionResponse['revenueByCurrency'][number]>[] = [
    { id: 'currency', accessorKey: 'currency', header: 'Currency' },
    {
      id: 'gross',
      header: 'Gross',
      cell: ({ row }) => formatMoney(row.original.gross, { currency: row.original.currency }),
    },
    {
      id: 'refunds',
      header: 'Refunds',
      cell: ({ row }) => formatMoney(row.original.refunds, { currency: row.original.currency }),
    },
    {
      id: 'fx',
      header: 'FX to USD',
      cell: ({ row }) =>
        row.original.fxRateToUsd === null ? (
          <Badge variant="danger" intensity="tinted" size="sm">
            unresolved
          </Badge>
        ) : (
          row.original.fxRateToUsd.toFixed(6)
        ),
    },
    {
      id: 'grossUsd',
      header: 'Gross (USD)',
      cell: ({ row }) =>
        row.original.grossUsd === null ? (
          <span className="text-admin-fg-muted">Not computable</span>
        ) : (
          formatMoney(row.original.grossUsd, { currency: 'USD' })
        ),
    },
    {
      id: 'refundsUsd',
      header: 'Refunds (USD)',
      cell: ({ row }) =>
        row.original.refundsUsd === null ? (
          <span className="text-admin-fg-muted">Not computable</span>
        ) : (
          formatMoney(row.original.refundsUsd, { currency: 'USD' })
        ),
    },
    {
      id: 'counts',
      header: 'Rows',
      cell: ({ row }) => `${row.original.paymentCount} payments · ${row.original.refundCount} refunds`,
    },
  ];

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Billing"
        title="Contribution"
        description="Revenue versus AI cost on one cash-basis window. Cost legs the schema cannot compute are reported as missing, never as zero."
        icon={<Calculator aria-hidden className="h-5 w-5" />}
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Billing', href: '/admin/billing' },
          { label: 'Contribution' },
        ]}
        actions={
          <Button variant="secondary" onClick={() => void load()} startIcon={<RefreshCw className="h-4 w-4" />}>
            Refresh
          </Button>
        }
      />

      <Card>
        <CardContent className="flex flex-wrap items-end gap-3 pt-6">
          <label className="w-40">
            <span className="mb-1 block text-xs font-medium text-admin-fg-muted">From</span>
            <Input type="date" value={from} max={to} onChange={(e) => setFrom(e.target.value)} />
          </label>
          <label className="w-40">
            <span className="mb-1 block text-xs font-medium text-admin-fg-muted">To</span>
            <Input type="date" value={to} min={from} onChange={(e) => setTo(e.target.value)} />
          </label>
          <p className="text-xs text-admin-fg-muted">
            Cash basis: payments when completed, refunds when returned. Revenue converts to USD at the latest stored FX rate per currency.
          </p>
        </CardContent>
      </Card>

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      {data && data.blockers.length > 0 ? (
        <InlineAlert variant="error" title="FX rates unresolved">
          {data.blockers.join(', ')}: the USD rollup is withheld rather than guessed. Refresh rates on the FX Rates page, then reload.
        </InlineAlert>
      ) : null}

      {data ? (
        <>
          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
            <Card>
              <CardHeader className="pb-2">
                <CardTitle className="text-sm font-medium text-admin-fg-muted">Gross revenue</CardTitle>
              </CardHeader>
              <CardContent className="text-2xl font-semibold text-admin-fg-strong">{usd(data.grossRevenueUsd)}</CardContent>
            </Card>
            <Card>
              <CardHeader className="pb-2">
                <CardTitle className="text-sm font-medium text-admin-fg-muted">Refunds</CardTitle>
              </CardHeader>
              <CardContent className="text-2xl font-semibold text-admin-fg-strong">{usd(data.refundsUsd)}</CardContent>
            </Card>
            <Card>
              <CardHeader className="pb-2">
                <CardTitle className="text-sm font-medium text-admin-fg-muted">Net revenue</CardTitle>
              </CardHeader>
              <CardContent className="text-2xl font-semibold text-admin-fg-strong">{usd(data.netRevenueUsd)}</CardContent>
            </Card>
            <Card>
              <CardHeader className="pb-2">
                <CardTitle className="text-sm font-medium text-admin-fg-muted">AI cost (platform)</CardTitle>
              </CardHeader>
              <CardContent>
                <p className="text-2xl font-semibold text-admin-fg-strong">{formatMoney(data.aiCost.costUsd, { currency: 'USD', minimumFractionDigits: 4, maximumFractionDigits: 4 })}</p>
                <p className="mt-1 text-xs text-admin-fg-muted">
                  {data.aiCost.calls.toLocaleString()} platform calls · {data.aiCost.estimatedRows.toLocaleString()} on call-time estimates ·{' '}
                  {data.aiCost.byokCallsExcluded.toLocaleString()} BYOK calls excluded
                </p>
              </CardContent>
            </Card>
            <Card className="border-admin-primary">
              <CardHeader className="pb-2">
                <CardTitle className="flex items-center gap-2 text-sm font-medium text-admin-fg-muted">
                  <TrendingUp aria-hidden className="h-4 w-4" />
                  Contribution (tracked legs only)
                </CardTitle>
              </CardHeader>
              <CardContent className="text-2xl font-semibold text-admin-fg-strong">{usd(data.contributionUsd)}</CardContent>
            </Card>
          </div>

          <InlineAlert variant="warning" title="Contribution overstates margin">
            Payment fees, support cost and refund fees have no backing table, so they are excluded rather than
            estimated, so the real contribution is lower by their amount. Treat this figure as an upper bound, not
            a final margin.
          </InlineAlert>

          <div className="grid grid-cols-1 gap-4 lg:grid-cols-3">
            {untracked('Payment fees', 'Gateway and processor fees are not stored per transaction; nothing to compute from.')}
            {untracked('Support cost', 'Support cases track access grants, not handling time or cost; no cost fields exist.')}
            {untracked('Refund fees', 'Refund amounts are tracked; the fees charged on issuing them are not.')}
          </div>

          <Card>
            <CardHeader>
              <CardTitle>Revenue by currency</CardTitle>
            </CardHeader>
            <CardContent>
              <DataTable
                columns={legColumns}
                data={data.revenueByCurrency}
                loading={loading}
                emptyMessage="No completed payments or refunds in this window."
              />
            </CardContent>
          </Card>

          <p className="text-xs text-admin-fg-muted">{data.note}</p>
        </>
      ) : null}
    </AdminPageShell>
  );
}
