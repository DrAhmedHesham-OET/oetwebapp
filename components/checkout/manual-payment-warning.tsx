'use client';

import { useEffect, useState } from 'react';
import { AlertTriangle, ChevronRight } from 'lucide-react';
import { cn } from '@/lib/utils';
import { fetchManualPaymentOrder, initiateManualPayment, type ManualPaymentInitiateDto } from '@/lib/api';
import { formatMoney } from '@/lib/money';

/**
 * The P0 abandonment warning for every manual payment method (docs/ADS-FUNNEL-2026-12-01.md section 1).
 * `full` sits ABOVE the payment details / link / QR (and so above the receipt button); `short` sits directly
 * BELOW the receipt button. Icon + words, never colour alone.
 */
export function ManualPaymentWarning({ variant = 'full', className }: { variant?: 'full' | 'short'; className?: string }) {
  if (variant === 'short') {
    return (
      <p className={cn('mt-2 flex items-start gap-2 text-left text-sm font-semibold leading-6 text-danger-strong', className)}>
        <AlertTriangle className="mt-1 h-4 w-4 shrink-0" aria-hidden="true" />
        <span>Do not skip this step. Your enrolment is not complete until your payment is verified.</span>
      </p>
    );
  }

  return (
    <div
      role="alert"
      className={cn('rounded-2xl border-2 border-danger bg-danger/10 p-4 text-left', className)}
    >
      <div className="flex items-start gap-3">
        <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-danger text-white">
          <AlertTriangle className="h-5 w-5" aria-hidden="true" />
        </span>
        <div className="min-w-0">
          <p className="text-base font-extrabold uppercase tracking-wide text-danger-strong">IMPORTANT - ACTION REQUIRED</p>
          <p className="mt-1 text-sm font-semibold leading-6 text-navy">
            After paying, you MUST return to this page and upload your payment receipt.
          </p>
        </div>
      </div>
      <ol className="mt-3 flex flex-wrap items-center gap-x-1 gap-y-2 text-sm font-bold text-danger-strong" aria-label="Steps">
        {['Pay', 'Return', 'Upload'].map((step, index) => (
          <li key={step} className="flex items-center gap-1">
            {index > 0 ? <ChevronRight className="h-4 w-4 shrink-0" aria-hidden="true" /> : null}
            <span className="rounded-lg bg-surface px-2.5 py-1 ring-1 ring-danger/40">
              {index + 1}. {step}
            </span>
          </li>
        ))}
      </ol>
    </div>
  );
}

/** Reads the `quoteId` query value of a checkout-built proof-page link (the checkout panels only receive the link). */
export function quoteIdFromHref(href: string | null | undefined): string | null {
  if (!href) return null;
  try {
    return new URL(href, 'https://placeholder.invalid').searchParams.get('quoteId');
  } catch {
    return null;
  }
}

type Payable = NonNullable<ManualPaymentInitiateDto['payable']>;

/** What the server said about the amount: an exact figure, "no live rate yet" (do not pay yet), or nothing to show. */
export type PayableState = Payable | { unavailable: true } | null;

// One initiate per (quote, method) per page load: the server is idempotent too, this only avoids repeat calls when the
// learner flips between method tabs.
const initiateCache = new Map<string, Promise<PayableState>>();
const orderTotalCache = new Map<string, Promise<{ amount: number; currency: string } | null>>();

/**
 * Tells the server which manual method the learner is looking at for this order (it remembers the method and, once per
 * order, e-mails the payment instructions with a resume link). Debounced; a failure is silent apart from a console warning.
 * Returns the exact payable amount ONLY when the server returned one - nothing is ever converted on the client.
 */
export function useManualPaymentInitiate(quoteId: string | null | undefined, method: string | null | undefined): PayableState {
  const [payable, setPayable] = useState<PayableState>(null);

  useEffect(() => {
    setPayable(null);
    if (!quoteId || !method) return;
    const key = `${quoteId}|${method}`;
    let cancelled = false;
    const timer = window.setTimeout(() => {
      let pending = initiateCache.get(key);
      if (!pending) {
        pending = initiateManualPayment(quoteId, method)
          .then((result): PayableState => result?.payable ?? (result?.payableUnavailable ? { unavailable: true } : null))
          .catch((err: unknown) => {
            initiateCache.delete(key);
            console.warn('Manual payment initiate failed', err);
            return null;
          });
        initiateCache.set(key, pending);
      }
      void pending.then((value) => {
        if (!cancelled) setPayable(value);
      });
    }, 500);
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [quoteId, method]);

  return payable;
}

/** The locked order total for a quote (for the "This equals ..." line), or null when it cannot be read. */
export function useManualPaymentOrderTotal(quoteId: string | null | undefined): { amount: number; currency: string } | null {
  const [total, setTotal] = useState<{ amount: number; currency: string } | null>(null);

  useEffect(() => {
    setTotal(null);
    if (!quoteId) return;
    let cancelled = false;
    let pending = orderTotalCache.get(quoteId);
    if (!pending) {
      pending = fetchManualPaymentOrder(quoteId)
        .then((order) => ({ amount: order.totalAmount, currency: order.currency }))
        .catch(() => {
          orderTotalCache.delete(quoteId);
          return null;
        });
      orderTotalCache.set(quoteId, pending);
    }
    void pending.then((value) => {
      if (!cancelled) setTotal(value);
    });
    return () => {
      cancelled = true;
    };
  }, [quoteId]);

  return total;
}

/** "EGP 10,465" - currency code first, grouped digits, no forced decimals. */
function formatPayable(amount: number, currency: string): string {
  const value = Number.isFinite(amount) ? amount : 0;
  return `${currency.toUpperCase()} ${value.toLocaleString('en-US', { maximumFractionDigits: 2 })}`;
}

/** "Pay exactly EGP 10,465 by InstaPay. This equals GBP 55.00 at today's rate." Renders nothing without a server payable. */
export function ManualPaymentPayableLine({
  payable,
  methodLabel,
  orderTotal,
  className,
}: {
  payable: PayableState;
  methodLabel: string;
  orderTotal?: { amount: number; currency: string } | null;
  className?: string;
}) {
  if (!payable) return null;
  if ('unavailable' in payable) {
    // No live exchange rate: never let the customer pay a guessed amount.
    return (
      <p
        role="alert"
        className={cn('rounded-xl border border-warning/30 bg-warning/10 px-3 py-2.5 text-left text-sm leading-6 text-navy', className)}
      >
        <strong className="font-extrabold">Please do not pay yet.</strong> We cannot confirm the exact amount for {methodLabel} right now.
        Reload this page in a few minutes to see it. If you have already paid, upload your receipt as normal.
      </p>
    );
  }
  const equals = orderTotal && orderTotal.currency.toUpperCase() !== payable.currency.toUpperCase()
    ? ` This equals ${formatMoney(orderTotal.amount, { currency: orderTotal.currency, locale: 'en-GB' })} at today's rate.`
    : '';
  return (
    <p
      className={cn('rounded-xl border border-primary/30 bg-primary/5 px-3 py-2.5 text-left text-sm leading-6 text-navy', className)}
      aria-live="polite"
    >
      Pay exactly <strong className="font-extrabold tabular-nums">{formatPayable(payable.amount, payable.currency)}</strong> by {methodLabel}.
      {equals}
    </p>
  );
}
