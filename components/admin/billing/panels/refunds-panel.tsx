'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import type { ColumnDef } from '@tanstack/react-table';
import { RefreshCw, RotateCcw } from 'lucide-react';

import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { DataTable } from '@/components/admin/ui/data-table';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/admin/ui/select';
import { Label } from '@/components/admin/ui/label';
import { InlineAlert } from '@/components/ui/alert';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  fetchAdminRefunds,
  type AdminRefundRequest,
} from '@/lib/api';
import { formatMoney } from '@/lib/money';

/** Read-only list of the refunds the platform has recorded (`GET /v1/admin/refunds`). */
export default function AdminRefundsPage() {
  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.BillingRead, AdminPermission.BillingWrite);

  const [status, setStatus] = useState<string>('__all');
  const [refunds, setRefunds] = useState<AdminRefundRequest[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const filter = status === '__all' ? undefined : { status };
      const result = await fetchAdminRefunds(filter);
      setRefunds(result.items);
    } catch (err) {
      console.error(err);
      setError(err instanceof Error ? err.message : 'Failed to load refunds.');
    } finally {
      setLoading(false);
    }
  }, [status]);

  useEffect(() => {
    void load();
  }, [load]);

  const columns: ColumnDef<AdminRefundRequest>[] = useMemo(() => [
    {
      id: 'requested',
      header: 'Requested',
      cell: ({ row }) => (
        <div>
          <p className="text-sm text-admin-fg-default">{new Date(row.original.createdAt).toLocaleString()}</p>
          <p className="font-mono text-3xs text-admin-fg-muted">{row.original.id}</p>
        </div>
      ),
    },
    {
      id: 'user',
      header: 'Gateway and learner',
      cell: ({ row }) => (
        <div>
          <p className="text-sm text-admin-fg-default">{row.original.gateway}</p>
          <p className="font-mono text-3xs text-admin-fg-muted">{row.original.learnerUserId}</p>
        </div>
      ),
    },
    {
      id: 'payment',
      header: 'Payment',
      cell: ({ row }) => (
        <span className="font-mono text-xs text-admin-fg-muted">{row.original.paymentTransactionId}</span>
      ),
    },
    {
      id: 'amount',
      header: 'Amount',
      cell: ({ row }) => (
        <span className="font-semibold text-admin-fg-default">
          {formatMoney(row.original.amount, { currency: row.original.currency })}
        </span>
      ),
    },
    {
      id: 'reason',
      header: 'Reason',
      cell: ({ row }) => (
        <p className="line-clamp-2 max-w-sm text-sm text-admin-fg-muted">{row.original.reason}</p>
      ),
    },
    {
      id: 'status',
      header: 'Status',
      cell: ({ row }) => (
        <span className="text-xs uppercase tracking-wider text-admin-fg-muted">{row.original.status}</span>
      ),
    },
  ], []);

  if (!user) return null;
  if (!canRead) return <NoBillingPermission />;

  return (
    <AdminTableLayout
      title="Refunds"
      description="Refunds the platform has recorded. This screen cannot issue one."
      icon={<RotateCcw aria-hidden className="h-5 w-5" />}
      breadcrumbs={[
        { label: 'Admin', href: '/admin' },
        { label: 'Billing', href: '/admin/billing' },
        { label: 'Refunds' },
      ]}
      actions={
        <Button variant="secondary" onClick={() => void load()} startIcon={<RefreshCw className="h-4 w-4" />}>
          Refresh
        </Button>
      }
      banner={
        <Card>
          <CardContent className="space-y-3 pt-6">
            {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
            <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
              <div className="flex flex-col gap-1.5">
                <Label htmlFor="status">Status</Label>
                <Select value={status} onValueChange={setStatus}>
                  <SelectTrigger id="status">
                    <SelectValue />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value="__all">All</SelectItem>
                    <SelectItem value="pending">Pending</SelectItem>
                    <SelectItem value="succeeded">Succeeded</SelectItem>
                    <SelectItem value="failed">Failed</SelectItem>
                  </SelectContent>
                </Select>
              </div>
            </div>
          </CardContent>
        </Card>
      }
    >
      <DataTable
        columns={columns}
        data={refunds}
        loading={loading}
        emptyMessage="No refunds match the current filter."
        searchPlaceholder="Search refunds"
      />
    </AdminTableLayout>
  );
}
