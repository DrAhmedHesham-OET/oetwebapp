'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import type { ColumnDef } from '@tanstack/react-table';
import { CheckCircle2, RefreshCw } from 'lucide-react';

import { KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { DataTable } from '@/components/admin/ui/data-table';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Label } from '@/components/admin/ui/label';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/admin/ui/select';
import { InlineAlert } from '@/components/ui/alert';
import { listDunningCampaigns, type DunningCampaignDto } from '@/lib/api';

const STATUS_OPTIONS = [
  { value: '__all', label: 'All' },
  { value: 'active', label: 'Active' },
  { value: 'paused', label: 'Paused' },
  { value: 'recovered', label: 'Recovered' },
  { value: 'cancelled', label: 'Cancelled' },
];

function statusVariant(status: string) {
  if (status === 'recovered') return 'success' as const;
  if (status === 'cancelled') return 'danger' as const;
  if (status === 'paused') return 'warning' as const;
  return 'info' as const;
}

export default function AdminDunningPage() {
  const [status, setStatus] = useState('active');
  const [rows, setRows] = useState<DunningCampaignDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const filter = status === '__all' ? undefined : status;
      setRows(await listDunningCampaigns(filter));
      setError(null);
    } catch (err: any) {
      setError(err?.userMessage ?? err?.message ?? 'Failed to load.');
    } finally {
      setLoading(false);
    }
  }, [status]);

  useEffect(() => { void load(); }, [load]);

  const counts = useMemo(() => {
    const by = (s: string) => rows.filter((r) => r.status === s).length;
    return { active: by('active'), paused: by('paused'), recovered: by('recovered'), cancelled: by('cancelled') };
  }, [rows]);

  const columns: ColumnDef<DunningCampaignDto>[] = [
    {
      id: 'started',
      header: 'Started',
      cell: ({ row }) => new Date(row.original.startedAt).toLocaleString(),
    },
    {
      id: 'user',
      accessorKey: 'userId',
      header: 'User',
      cell: ({ row }) => (
        <div>
          <div>{row.original.userId}</div>
          <div className="text-xs text-admin-fg-muted">Sub {row.original.subscriptionId.slice(0, 12)}…</div>
        </div>
      ),
    },
    {
      id: 'attempts',
      header: 'Attempts',
      cell: ({ row }) => (
        <div>
          <div>{row.original.attemptCount.toString()}</div>
          <div className="text-xs text-admin-fg-muted">
            {row.original.stepsCompletedCsv.split(',').filter(Boolean).length} steps done
          </div>
        </div>
      ),
    },
    {
      id: 'next',
      header: 'Next attempt',
      cell: ({ row }) => new Date(row.original.nextAttemptAt).toLocaleString(),
    },
    {
      id: 'failure',
      header: 'Last failure',
      cell: ({ row }) => row.original.lastFailureCode ?? row.original.lastFailureReason ?? 'Not recorded',
    },
    {
      id: 'status',
      header: 'Status',
      cell: ({ row }) => (
        <Badge variant={statusVariant(row.original.status)}>{row.original.status}</Badge>
      ),
    },
  ];

  return (
    <AdminTableLayout
      title="Dunning campaigns"
      description="Failed-renewal recovery on a day 0 to 21 retry schedule."
      breadcrumbs={[
        { label: 'Admin', href: '/admin' },
        { label: 'Billing', href: '/admin/billing' },
        { label: 'Dunning' },
      ]}
      actions={
        <Button variant="ghost" onClick={() => void load()} startIcon={<RefreshCw className="h-4 w-4" />}>
          Refresh
        </Button>
      }
      banner={
        <div className="space-y-4">
          <KpiStrip>
            <KpiTile label="Active" value={counts.active} hint="in this view" tone="info" loading={loading} />
            <KpiTile label="Paused" value={counts.paused} hint="in this view" tone={counts.paused > 0 ? 'warning' : 'default'} loading={loading} />
            <KpiTile label="Recovered" value={counts.recovered} hint="in this view" tone="success" loading={loading} />
            <KpiTile label="Cancelled" value={counts.cancelled} hint="in this view" tone={counts.cancelled > 0 ? 'danger' : 'default'} loading={loading} />
          </KpiStrip>
          <div className="flex flex-col gap-3 sm:flex-row sm:items-end sm:gap-4">
            {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
            <div className="flex items-end gap-2">
              <div className="flex flex-col gap-1.5">
                <Label htmlFor="dunning-status" className="text-xs text-admin-fg-muted">
                  Status
                </Label>
                <Select value={status} onValueChange={setStatus}>
                  <SelectTrigger id="dunning-status" className="w-full sm:w-[180px]">
                    <SelectValue placeholder="Status" />
                  </SelectTrigger>
                  <SelectContent>
                    {STATUS_OPTIONS.map((opt) => (
                      <SelectItem key={opt.value} value={opt.value}>
                        {opt.label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
            </div>
          </div>
        </div>
      }
    >
      {!loading && rows.length === 0 ? (
        <div className="px-6 py-12">
          <EmptyState
            illustration={<CheckCircle2 />}
            title="No campaigns in this view"
          />
        </div>
      ) : (
        <DataTable
          columns={columns}
          data={rows}
          loading={loading}
          emptyMessage="No campaigns match this filter."
          searchPlaceholder="Search campaigns…"
        />
      )}
    </AdminTableLayout>
  );
}
