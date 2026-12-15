'use client';

import { useCallback, useEffect, useState } from 'react';
import type { ColumnDef } from '@tanstack/react-table';
import { BookCheck, BookX } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { DataTable } from '@/components/admin/ui/data-table';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import {
  listTutorBookDeliveries,
  setTutorBookDelivered,
  type TutorBookDeliveryDto,
  type TutorBookDeliveryFilter,
} from '@/lib/api';

const FILTERS: { value: TutorBookDeliveryFilter; label: string }[] = [
  { value: 'owed', label: 'Owed' },
  { value: 'delivered', label: 'Delivered' },
  { value: 'all', label: 'All' },
];

/**
 * TutorBook delivery ledger (Final Master brief, 30 Oct 2026): every subscription that holds a TutorBook is "owed" until the owner marks
 * the book delivered. It records who and when only; in-app TutorBook access never waits on it.
 */
export function TutorBookDeliveryTab({ onCountChange }: { onCountChange?: (owed: number) => void }) {
  const [filter, setFilter] = useState<TutorBookDeliveryFilter>('owed');
  const [rows, setRows] = useState<TutorBookDeliveryDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const data = await listTutorBookDeliveries(filter);
      setRows(data);
      setError(null);
      if (filter === 'owed') onCountChange?.(data.length);
    } catch (err) {
      const e = err as { userMessage?: string; message?: string };
      setError(e?.userMessage ?? e?.message ?? 'Could not load the TutorBook deliveries.');
    } finally {
      setLoading(false);
    }
  }, [filter, onCountChange]);

  useEffect(() => {
    void load();
  }, [load]);

  const toggle = async (row: TutorBookDeliveryDto) => {
    setBusyId(row.subscriptionId);
    try {
      await setTutorBookDelivered(row.subscriptionId, row.owed);
      toast.success(row.owed ? 'Marked as delivered.' : 'Put back to owed.');
      await load();
    } catch (err) {
      const e = err as { userMessage?: string; message?: string };
      toast.error(e?.userMessage ?? e?.message ?? 'Action failed.');
    } finally {
      setBusyId(null);
    }
  };

  const columns: ColumnDef<TutorBookDeliveryDto>[] = [
    {
      id: 'learner',
      header: 'Learner',
      cell: ({ row }) => (
        <div>
          <p className="font-medium text-admin-fg-strong">{row.original.displayName || 'No name'}</p>
          <p className="text-xs text-admin-fg-muted">{row.original.email || row.original.userId}</p>
        </div>
      ),
    },
    {
      id: 'package',
      header: 'Package',
      cell: ({ row }) => (
        <div>
          <p className="text-admin-fg-default">{row.original.planName}</p>
          <p className="text-xs text-admin-fg-muted">{row.original.planCode}</p>
        </div>
      ),
    },
    {
      id: 'bought',
      header: 'Started',
      cell: ({ row }) => new Date(row.original.startedAt).toLocaleDateString(),
    },
    {
      id: 'state',
      header: 'TutorBook',
      cell: ({ row }) =>
        row.original.owed ? (
          <Badge variant="warning" size="sm">
            Owed
          </Badge>
        ) : (
          <div>
            <Badge variant="success" size="sm">
              Delivered
            </Badge>
            <p className="mt-1 text-xs text-admin-fg-muted">
              {row.original.deliveredAt ? new Date(row.original.deliveredAt).toLocaleString() : ''}
              {row.original.deliveredBy ? ` by ${row.original.deliveredBy}` : ''}
            </p>
          </div>
        ),
    },
    {
      id: 'actions',
      header: '',
      cell: ({ row }) => (
        <Button
          variant={row.original.owed ? 'outline' : 'ghost'}
          size="sm"
          disabled={busyId === row.original.subscriptionId}
          onClick={() => void toggle(row.original)}
          startIcon={row.original.owed ? <BookCheck className="h-4 w-4" /> : <BookX className="h-4 w-4" />}
        >
          {row.original.owed ? 'Mark delivered' : 'Mark owed'}
        </Button>
      ),
    },
  ];

  return (
    <div className="flex flex-col gap-3">
      <p className="text-sm text-admin-fg-muted">
        Every subscription that includes the TutorBook is listed here until you mark the book delivered. This records the hand-over only;
        in-app TutorBook access is already active and never waits on it.
      </p>
      <div role="group" aria-label="TutorBook delivery filter" className="flex w-fit gap-1 rounded-lg border border-admin-border bg-admin-bg-subtle p-1">
        {FILTERS.map((f) => (
          <button
            key={f.value}
            type="button"
            aria-pressed={filter === f.value}
            onClick={() => setFilter(f.value)}
            className={
              filter === f.value
                ? 'rounded-md bg-admin-bg-surface px-3 py-1.5 text-sm font-medium text-admin-fg-strong shadow-sm'
                : 'rounded-md px-3 py-1.5 text-sm font-medium text-admin-fg-muted hover:text-admin-fg-default'
            }
          >
            {f.label}
          </button>
        ))}
      </div>
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      <DataTable
        columns={columns}
        data={rows}
        loading={loading}
        emptyMessage={filter === 'owed' ? 'No TutorBook is waiting for delivery.' : 'Nothing to show for this filter.'}
        searchPlaceholder="Search learners…"
      />
    </div>
  );
}
