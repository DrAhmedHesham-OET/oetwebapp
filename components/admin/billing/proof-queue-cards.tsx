'use client';

import type { ReactNode } from 'react';
import { Eye } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import type { ManualPaymentDto } from '@/lib/api';
import {
  PROOF_STATUS_DISPLAY,
  formatProofAmount,
  proofItemSummary,
  titleiseProofValue,
} from './proof-order-summary';

interface ProofQueueCardsProps {
  rows: ManualPaymentDto[];
  loading: boolean;
  emptyMessage: string;
  onReview: (row: ManualPaymentDto) => void;
  /** The same row actions as the desktop table, rendered with labels and 44px targets. */
  renderActions: (row: ManualPaymentDto) => ReactNode;
}

/**
 * The payment queue as a card list for phones (below `md`): one card per submission showing the learner, the item
 * count with the first item and "and N more", the total, the method and the status, with Review as the main action.
 */
export function ProofQueueCards({ rows, loading, emptyMessage, onReview, renderActions }: ProofQueueCardsProps) {
  if (loading) {
    return (
      <div className="space-y-3" role="status" aria-live="polite" aria-label="Loading payments">
        {[0, 1, 2].map((i) => (
          <div key={i} className="h-36 animate-pulse rounded-xl border border-admin-border bg-admin-bg-subtle motion-reduce:animate-none" />
        ))}
      </div>
    );
  }

  if (rows.length === 0) {
    return (
      <p className="rounded-xl border border-admin-border bg-admin-bg-surface px-4 py-10 text-center text-sm text-admin-fg-muted">
        {emptyMessage}
      </p>
    );
  }

  return (
    <ul className="space-y-3" aria-label="Payment submissions">
      {rows.map((row) => {
        const summary = proofItemSummary(row);
        const display = PROOF_STATUS_DISPLAY[row.status] ?? { label: row.status, variant: 'default' as const, note: undefined };
        const total = row.order?.totalAmount ?? row.amountAmount;
        const currency = row.order?.currency ?? row.currency;
        return (
          <li key={row.id} className="rounded-xl border border-admin-border bg-admin-bg-surface p-4 shadow-admin-sm">
            <div className="flex items-start justify-between gap-3">
              <div className="min-w-0">
                <p className="break-words font-semibold text-admin-fg-strong">{row.candidateFullName || row.userId}</p>
                <p className="break-all text-xs text-admin-fg-muted">{row.candidateEmail || 'No email'}</p>
              </div>
              <div className="shrink-0 text-right">
                <Badge variant={display.variant}>{display.label}</Badge>
                {display.note ? <p className="mt-1 text-2xs text-admin-fg-muted">{display.note}</p> : null}
              </div>
            </div>

            <div className="mt-3 text-sm">
              <p className="break-words font-medium text-admin-fg-strong">
                {summary.first}
                {summary.more > 0 ? <span className="font-normal text-admin-fg-muted"> and {summary.more} more</span> : null}
              </p>
              <p className="text-xs text-admin-fg-muted">
                {summary.count} {summary.count === 1 ? 'item' : 'items'} ·{' '}
                {row.kind === 'gateway_receipt' ? 'Gateway receipt' : 'Learner upload'}
              </p>
            </div>

            <dl className="mt-3 grid grid-cols-2 gap-x-3 gap-y-2 text-xs">
              <div>
                <dt className="text-admin-fg-muted">Total</dt>
                <dd className="font-semibold tabular-nums text-admin-fg-strong">{formatProofAmount(total, currency)}</dd>
              </div>
              <div>
                <dt className="text-admin-fg-muted">Submitted</dt>
                <dd className="text-admin-fg-default">{new Date(row.submittedAt).toLocaleString()}</dd>
              </div>
              <div className="col-span-2">
                <dt className="text-admin-fg-muted">Method</dt>
                <dd className="break-words text-admin-fg-default">
                  {row.methodLabel || titleiseProofValue(row.method)}
                  {row.receivingAccount ? <span className="text-admin-fg-muted"> · {row.receivingAccount}</span> : null}
                </dd>
              </div>
              {row.reference ? (
                <div className="col-span-2">
                  <dt className="text-admin-fg-muted">Reference</dt>
                  <dd className="break-all text-admin-fg-default">{row.reference}</dd>
                </div>
              ) : null}
            </dl>

            <div className="mt-4 flex flex-wrap items-center gap-2">
              <Button className="h-11 flex-1 basis-full" startIcon={<Eye className="h-4 w-4" />} onClick={() => onReview(row)}>
                Review payment
              </Button>
              {renderActions(row)}
            </div>
          </li>
        );
      })}
    </ul>
  );
}
