'use client';

import { useEffect, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { AlertTriangle, CheckCircle2, ChevronRight } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { cn } from '@/lib/utils';
import { fetchManualPaymentOrder, initiateManualPayment, type ManualPaymentInitiateDto } from '@/lib/api';
import { formatMoney } from '@/lib/money';

/**
 * The P0 abandonment + duplicate-payment warning for every manual payment method (docs/ADS-FUNNEL-2026-12-01.md section 1;
 * owner brief "Payment emails and duplicate payment prevention", 1 Dec 2026). `full` sits ABOVE the payment details / link / QR
 * (and so above the receipt button); `short` sits directly BELOW the receipt button. Icon + words, never colour alone.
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
          <p className="text-base font-extrabold uppercase tracking-wide text-danger-strong">IMPORTANT - DO NOT PAY TWICE</p>
          <p className="mt-1 text-sm font-semibold leading-6 text-navy">
            If you have already transferred the payment, DO NOT pay again. Simply upload your payment receipt using the button below.
          </p>
          <p className="mt-1 text-sm leading-6 text-navy">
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

/** What the server knows about the money for an order and any duplicate of it (same candidate, same package). */
export type ManualPaymentState = 'open' | 'receipt_pending' | 'paid';

export interface ManualPaymentInitiateState {
  payable: PayableState;
  paymentState: ManualPaymentState;
  /** The order that already answers for the money (this one, or a duplicate of it). */
  coveringOrderId: string | null;
}

const OPEN_STATE: ManualPaymentInitiateState = { payable: null, paymentState: 'open', coveringOrderId: null };

// One initiate per (quote, method) per page load: the server is idempotent too, this only avoids repeat calls when the
// learner flips between method tabs. The memory is short, so a receipt sent meanwhile shows on the next look.
const initiateCache = new Map<string, Promise<ManualPaymentInitiateState>>();
const orderTotalCache = new Map<string, Promise<{ amount: number; currency: string } | null>>();

/**
 * Tells the server which manual method the learner is looking at for this order (it remembers the method and, once per
 * package, e-mails the payment instructions with a resume link). Debounced; a failure is silent apart from a console warning.
 * Returns the exact payable amount ONLY when the server returned one - nothing is ever converted on the client - and whether
 * the package has already been paid or has a receipt waiting (then the panel must say "do not pay again").
 */
export function useManualPaymentInitiate(quoteId: string | null | undefined, method: string | null | undefined): ManualPaymentInitiateState {
  const [state, setState] = useState<ManualPaymentInitiateState>(OPEN_STATE);
  // While the server has no live rate it is asked again every 10 s (up to 6 times), so the exact amount appears by itself.
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    if (attempt === 0) setState(OPEN_STATE);
    if (!quoteId || !method) return;
    const key = `${quoteId}|${method}`;
    let cancelled = false;
    let retryTimer: number | undefined;
    const timer = window.setTimeout(() => {
      let pending = initiateCache.get(key);
      if (!pending) {
        pending = initiateManualPayment(quoteId, method)
          .then((result): ManualPaymentInitiateState => ({
            payable: result?.payable ?? (result?.payableUnavailable ? { unavailable: true } : null),
            paymentState: result?.paymentState ?? 'open',
            coveringOrderId: result?.coveringOrderId ?? null,
          }))
          .catch((err: unknown) => {
            initiateCache.delete(key);
            console.warn('Manual payment initiate failed', err);
            return OPEN_STATE;
          });
        initiateCache.set(key, pending);
        window.setTimeout(() => initiateCache.delete(key), 30_000);
      }
      void pending.then((value) => {
        if (cancelled) return;
        setState(value);
        if (value.payable && 'unavailable' in value.payable) {
          initiateCache.delete(key);
          if (attempt < 6) retryTimer = window.setTimeout(() => setAttempt((n) => n + 1), 10_000);
        }
      });
    }, attempt === 0 ? 150 : 0);
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
      if (retryTimer !== undefined) window.clearTimeout(retryTimer);
    };
  }, [quoteId, method, attempt]);

  // A different order or method starts counting again.
  useEffect(() => setAttempt(0), [quoteId, method]);

  return state;
}

/**
 * "We already have your payment - do not pay again." Shown INSTEAD of the payment details when the package (on this order or
 * a duplicate of it) has a receipt waiting for verification or is already paid. `actions` replaces the default link.
 */
export function ManualPaymentStatusNotice({
  state,
  coveringOrderId,
  actions,
  className,
}: {
  state: Exclude<ManualPaymentState, 'open'>;
  coveringOrderId?: string | null;
  actions?: ReactNode;
  className?: string;
}) {
  const paid = state === 'paid';
  const receiptHref = !paid && coveringOrderId ? `/billing/manual-payment?quoteId=${encodeURIComponent(coveringOrderId)}` : null;
  return (
    <div role="status" aria-live="polite" className={cn('rounded-2xl border-2 border-success bg-success/10 p-4 text-left', className)}>
      <div className="flex items-start gap-3">
        <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-success text-white">
          <CheckCircle2 className="h-5 w-5" aria-hidden="true" />
        </span>
        <div className="min-w-0">
          <p className="text-base font-extrabold text-navy">
            {paid ? 'Payment received - no further payment is needed' : 'Receipt received - verification is pending'}
          </p>
          <p className="mt-1 text-sm leading-6 text-navy">
            {paid
              ? 'We have already received and verified your payment for this package.'
              : 'We have already received your payment receipt for this package and our team is verifying it. No further payment is required.'}
          </p>
          <p className="mt-1 text-sm font-bold leading-6 text-navy">Please do not pay again.</p>
          {actions ?? (
            <Button asChild size="sm" variant="outline" className="mt-3">
              <Link href={receiptHref ?? '/billing'}>{receiptHref ? 'View my receipt' : 'Go to Billing'}</Link>
            </Button>
          )}
        </div>
      </div>
    </div>
  );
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
        This page checks again by itself and the exact amount will appear here. If you have already paid, upload your receipt as normal.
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
