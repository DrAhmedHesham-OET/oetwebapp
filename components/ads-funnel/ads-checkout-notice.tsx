'use client';

import { useEffect, useState } from 'react';
import { Info } from 'lucide-react';
import { fetchQuotePayableOptions, type AdsPayableOptions } from '@/lib/api/ads-funnel';
import { trackAdsEventOnce } from '@/lib/marketing/tags';
import { formatMoney } from '@/lib/money';
import { cn } from '@/lib/utils';

/** How long the page waits before asking again while a route has no live exchange rate yet. */
const RATE_RETRY_MS = 10_000;

export interface AdsPayableOptionsState {
  /** loading: not asked yet; ready: the server answered; failed: the lookup failed (the server still decides at payment). */
  status: 'loading' | 'ready' | 'failed';
  options: AdsPayableOptions | null;
}

/**
 * The exact amount each payment route asks for on an ads order (server `/payable-options`): LOCKED on the order, so this page, the
 * payment instructions, the receipt and the e-mails state one figure (owner brief, 2 Dec 2026). Every route is offered; a route paid
 * in another currency carries its own amount, and a route with no live exchange rate says so and asks again until it has one.
 */
export function useAdsPayableOptions(quoteId: string | null, total: number | null | undefined): AdsPayableOptionsState {
  const [state, setState] = useState<AdsPayableOptionsState>({ status: 'loading', options: null });
  const [attempt, setAttempt] = useState(0);
  const missingRate = state.options
    ? state.options.gateways.some((gateway) => gateway.rateUnavailable) || state.options.manualMethods.some((method) => method.rateUnavailable)
    : false;

  useEffect(() => {
    if (!quoteId) return undefined;
    let cancelled = false;
    fetchQuotePayableOptions(quoteId)
      .then((options) => {
        if (!cancelled) setState({ status: 'ready', options });
      })
      .catch(() => {
        if (!cancelled) setState((current) => ({ status: 'failed', options: current.options }));
      });
    return () => {
      cancelled = true;
    };
  }, [quoteId, total, attempt]);

  useEffect(() => {
    if (!quoteId || (!missingRate && state.status !== 'failed')) return undefined;
    const timer = window.setTimeout(() => setAttempt((count) => count + 1), RATE_RETRY_MS);
    return () => window.clearTimeout(timer);
  }, [missingRate, quoteId, state.status, attempt]);

  return state;
}

/** What one online gateway asks for on this order, or null while the answer has not arrived. */
export function gatewayPayableOf(state: AdsPayableOptionsState, gateway: string) {
  return state.options?.gateways.find((candidate) => candidate.gateway.toLowerCase() === gateway.toLowerCase()) ?? null;
}

/** "Pay exactly GBP 76 by Whop. This equals EGP 5,255 at today's rate." for a gateway that is paid in another currency. */
export function AdsGatewayPayableLine({
  state,
  gateway,
  methodLabel,
  orderTotal,
  orderCurrency,
  className,
}: {
  state: AdsPayableOptionsState;
  gateway: string;
  methodLabel: string;
  orderTotal: number;
  orderCurrency: string;
  className?: string;
}) {
  const entry = gatewayPayableOf(state, gateway);
  if (!entry) return null;
  if (entry.rateUnavailable) {
    return (
      <p role="alert" className={cn('rounded-xl border border-warning/30 bg-warning/10 px-3 py-2.5 text-left text-sm leading-6 text-navy', className)}>
        <strong className="font-extrabold">Please do not pay yet.</strong> We cannot confirm the exact amount for {methodLabel} right now.
        This page checks again by itself, or you can choose another payment option.
      </p>
    );
  }
  if (!entry.payable) return null;
  const amount = `${entry.payable.currency.toUpperCase()} ${entry.payable.amount.toLocaleString('en-US', { maximumFractionDigits: 2 })}`;
  return (
    <p className={cn('rounded-xl border border-primary/30 bg-primary/5 px-3 py-2.5 text-left text-sm leading-6 text-navy', className)} aria-live="polite">
      Pay exactly <strong className="font-extrabold tabular-nums">{amount}</strong> by {methodLabel}. This equals{' '}
      {formatMoney(orderTotal, { currency: orderCurrency, locale: 'en-GB' })} at today&apos;s rate.
    </p>
  );
}

/**
 * Ads checkout only (`/checkout/review?funnel=ads`). Every payment category and method is offered; the order is priced in the
 * visitor's currency, and a route that is paid in another currency shows its own exact amount before payment. A neutral note, never a
 * claim that every option charges the same amount (owner, 2 Dec 2026, final payment fixes).
 */
export function AdsCheckoutNotice({
  quoteId,
  currency,
  total,
  selectedGateway,
}: {
  quoteId: string;
  currency: string;
  total: number;
  selectedGateway: string;
}) {
  useEffect(() => {
    if (selectedGateway) trackAdsEventOnce(`${quoteId}:${selectedGateway}`, 'add_payment_info', { orderId: quoteId, value: total, currency, itemCategory: selectedGateway });
  }, [currency, quoteId, selectedGateway, total]);

  return (
    <div className="flex gap-3 rounded-2xl border border-primary/20 bg-primary/5 p-4 text-sm text-navy">
      <Info className="mt-0.5 h-5 w-5 shrink-0 text-primary" aria-hidden="true" />
      <p>
        Your order total is <span className="font-bold tabular-nums">{formatMoney(total, { currency, locale: 'en-GB' })}</span>. Some payment
        options are paid in another currency. Where that applies, the exact amount is shown with the option before you pay, worked out at
        today&apos;s exchange rate and kept the same for this order.
      </p>
    </div>
  );
}
