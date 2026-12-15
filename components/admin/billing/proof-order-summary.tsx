'use client';

import { AlertTriangle } from 'lucide-react';

import type { BadgeProps } from '@/components/admin/ui/badge';
import { toast } from '@/components/ui/toaster';
import { cn } from '@/lib/utils';
import type { ManualPaymentDto, ManualPaymentOrderItemDto } from '@/lib/api';

/**
 * Shared building blocks of the payment-proof review screen (PAY-02 / PAY-03): the order item list, money
 * formatting, status wording and the error/clipboard helpers used by the queue, the review panel and the
 * approve / reject dialogs. Every purchased item comes from the immutable checkout order the server attaches to
 * the proof (`row.order`); a legacy proof without one shows the single submitted course and amount, labelled as such.
 */

export const PROOF_STATUS_DISPLAY: Record<string, { label: string; variant: BadgeProps['variant']; note?: string }> = {
  pending: { label: 'Pending', variant: 'warning' },
  needs_review: { label: 'Pending', variant: 'warning', note: 'needs review' },
  approved: { label: 'Verified', variant: 'success' },
  paid: { label: 'Verified', variant: 'success', note: 'gateway paid' },
  // A transient claim state written while the approve/fulfil action runs. Normally it resolves within seconds;
  // if a request crashed mid-flight the row stays here — the note and the Reopen action are the recovery path.
  processing: { label: 'Processing', variant: 'info', note: 'in progress; if stuck, use Reopen' },
  rejected: { label: 'Rejected', variant: 'danger' },
  cancelled: { label: 'Cancelled', variant: 'muted' },
};

/** Action row that stays reachable at the bottom of a scrolling dialog on a phone (static from `sm` up). */
export const PROOF_STICKY_FOOTER =
  'sticky bottom-0 -mx-6 -mb-6 border-t border-admin-border bg-[var(--admin-bg-elevated)] px-6 py-3 sm:static sm:mx-0 sm:mb-0 sm:border-0 sm:bg-transparent sm:p-0';

export function titleiseProofValue(value: string | null | undefined): string {
  return (value ?? '').replace(/_/g, ' ');
}

export function formatProofAmount(amount: number | null | undefined, currency: string | null | undefined): string {
  if (amount == null || Number.isNaN(Number(amount))) return 'Not recorded';
  return `${Number(amount).toFixed(2)} ${currency ?? ''}`.trim();
}

export function isOpenProofStatus(status: string): boolean {
  return status === 'pending' || status === 'needs_review';
}

/** The item lines to show: the locked order's lines, or one synthesised line for a proof saved without an order. */
export function proofItems(row: ManualPaymentDto): { items: ManualPaymentOrderItemDto[]; fromOrder: boolean } {
  const items = row.order?.items ?? [];
  if (items.length > 0) return { items, fromOrder: true };
  return {
    fromOrder: false,
    items: [
      {
        kind: 'item',
        code: row.courseId ?? '',
        name: row.courseName || 'Item not recorded',
        quantity: 1,
        listAmount: row.amountAmount,
        discountAmount: 0,
        payableAmount: row.amountAmount,
      },
    ],
  };
}

/** One-line queue summary: item count, first item and "and N more". */
export function proofItemSummary(row: ManualPaymentDto): { count: number; first: string; more: number } {
  const { items } = proofItems(row);
  return { count: items.length, first: items[0]?.name || 'Item not recorded', more: Math.max(0, items.length - 1) };
}

/** Plain-language meaning of the current status, for the person about to act on it. */
export function proofStatusExplanation(row: ManualPaymentDto): string {
  const reviewedAt = row.reviewedAt ? new Date(row.reviewedAt).toLocaleString() : null;
  switch (row.status) {
    case 'pending':
      return 'Pending verification: no access has been granted yet. Check the funds actually arrived before approving.';
    case 'needs_review':
      return 'Flagged for review: no access has been granted yet. Check the funds actually arrived before approving.';
    case 'processing':
      return 'An approval is being processed right now. If it stays here for more than a couple of minutes, use Reopen to return it to pending.';
    case 'approved':
    case 'paid':
      return row.kind === 'gateway_receipt'
        ? `Verified: the payment gateway confirmed this payment${reviewedAt ? `; reviewed ${reviewedAt}` : ''}.`
        : `Verified: funds confirmed and every item activated${reviewedAt ? ` on ${reviewedAt}` : ''}. Approving again does nothing.`;
    case 'rejected':
      return 'Rejected: nothing was activated. The learner sees the reason and can upload a new proof for the same order.';
    case 'cancelled':
      return 'Cancelled: this submission was withdrawn or replaced by a newer one. Nothing was activated from it.';
    default:
      return `Status: ${titleiseProofValue(row.status)}.`;
  }
}

/** A server error as one clear sentence; unknown failures fall back to the server's own message. */
export function describeProofActionError(err: unknown, fallback: string): string {
  const e = err as { code?: string; userMessage?: string; message?: string } | null;
  switch (e?.code) {
    case 'manual_payment_funds_confirmation_required':
      return 'Tick the box to confirm the funds reached OET before approving.';
    case 'manual_payment_reject_reason_required':
      return 'Give the learner a reason. They will see it and can upload a new proof.';
    default:
      return e?.userMessage ?? e?.message ?? fallback;
  }
}

export async function copyProofText(text: string, label: string): Promise<void> {
  try {
    if (typeof navigator !== 'undefined' && navigator.clipboard?.writeText) {
      await navigator.clipboard.writeText(text);
    } else {
      const area = document.createElement('textarea');
      area.value = text;
      area.setAttribute('readonly', '');
      area.style.position = 'fixed';
      area.style.opacity = '0';
      document.body.appendChild(area);
      area.select();
      const ok = document.execCommand('copy');
      area.remove();
      if (!ok) throw new Error('copy failed');
    }
    toast.success(`${label} copied.`);
  } catch {
    toast.error(`Could not copy ${label.toLowerCase()}. Select the text and copy it by hand.`);
  }
}

/** Every purchased item with quantity and amount, then subtotal, discount (+ code) and the total the learner must have paid. */
export function ProofOrderItems({ row, className }: { row: ManualPaymentDto; className?: string }) {
  const { items, fromOrder } = proofItems(row);
  const order = row.order ?? null;
  const currency = order?.currency ?? row.currency;
  const total = order?.totalAmount ?? row.amountAmount;
  const discount = order?.discountAmount ?? 0;
  const mismatch =
    order !== null
    && (Math.abs(order.totalAmount - row.amountAmount) >= 0.005
      || (order.currency || '').toUpperCase() !== (row.currency || '').toUpperCase());

  return (
    <div className={cn('space-y-3', className)}>
      <ul className="divide-y divide-admin-border rounded-lg border border-admin-border" aria-label="Purchased items">
        {items.map((item, index) => (
          <li key={`${item.kind}:${item.code}:${index}`} className="flex items-start justify-between gap-3 px-3 py-2.5 text-sm">
            <div className="min-w-0">
              <p className="break-words font-medium text-admin-fg-strong">
                <span className="mr-1.5 tabular-nums text-admin-fg-muted">{index + 1}.</span>
                {item.name}
              </p>
              <p className="text-xs text-admin-fg-muted">
                {item.kind === 'plan' ? 'Course / package' : item.kind === 'addon' ? 'Add-on' : 'Item'}
                {' · '}Qty {item.quantity}
              </p>
            </div>
            <div className="shrink-0 text-right tabular-nums">
              {item.discountAmount > 0 ? (
                <>
                  <p className="text-xs text-admin-fg-muted line-through">{formatProofAmount(item.listAmount, currency)}</p>
                  <p className="text-xs text-[var(--admin-success)]">Discount −{formatProofAmount(item.discountAmount, currency)}</p>
                  <p className="font-semibold text-admin-fg-strong">{formatProofAmount(item.payableAmount, currency)}</p>
                </>
              ) : (
                <p className="font-semibold text-admin-fg-strong">{formatProofAmount(item.listAmount, currency)}</p>
              )}
            </div>
          </li>
        ))}
      </ul>

      <dl className="space-y-1 text-sm">
        {fromOrder && order ? (
          <div className="flex items-center justify-between gap-3">
            <dt className="text-admin-fg-muted">Subtotal</dt>
            <dd className="tabular-nums text-admin-fg-default">{formatProofAmount(order.subtotalAmount, currency)}</dd>
          </div>
        ) : null}
        {discount > 0 ? (
          <div className="flex items-center justify-between gap-3">
            <dt className="text-admin-fg-muted">Discount{order?.couponCode ? ` (${order.couponCode})` : ''}</dt>
            <dd className="tabular-nums text-[var(--admin-success)]">−{formatProofAmount(discount, currency)}</dd>
          </div>
        ) : null}
        <div className="flex items-center justify-between gap-3 border-t border-admin-border pt-2 text-base font-semibold">
          <dt className="text-admin-fg-strong">Total order amount</dt>
          <dd className="tabular-nums text-admin-fg-strong">{formatProofAmount(total, currency)}</dd>
        </div>
      </dl>

      {!fromOrder ? (
        <p className="text-xs text-admin-fg-muted">
          No saved checkout order is attached to this record, so only the submitted course and amount are shown.
        </p>
      ) : null}
      {mismatch ? (
        <p role="alert" className="flex items-start gap-2 rounded-lg bg-[var(--admin-warning-tint)] px-3 py-2 text-xs text-admin-fg-strong">
          <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-[var(--admin-warning)]" aria-hidden="true" />
          <span>
            The amount on the submission ({formatProofAmount(row.amountAmount, row.currency)}) differs from the order total
            ({formatProofAmount(order?.totalAmount, order?.currency)}). Check the transfer before approving.
          </span>
        </p>
      ) : null}
    </div>
  );
}
