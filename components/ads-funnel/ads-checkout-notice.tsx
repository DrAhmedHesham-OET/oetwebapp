'use client';

import { useEffect } from 'react';
import { ShieldCheck } from 'lucide-react';
import { fetchQuotePayableOptions } from '@/lib/api/ads-funnel';
import { trackAdsEventOnce } from '@/lib/marketing/tags';
import { formatMoney } from '@/lib/money';

/**
 * Ads checkout only (`/checkout/review?funnel=ads`). The order is priced in the visitor's own currency (USD when it is not
 * supported), so this states the one amount they pay, and tells the page which online gateways charge that currency
 * as-is (from the server's `/payable-options`, where `payable: null` means "charged in the order currency"). Owner,
 * 2 Dec 2026: no mixed currencies anywhere in the ads checkout.
 */
export function AdsCheckoutNotice({
  quoteId,
  currency,
  total,
  selectedGateway,
  onChargeableGateways,
}: {
  quoteId: string;
  currency: string;
  total: number;
  selectedGateway: string;
  /** Gateway names that charge the order currency as-is; null when the lookup failed (the server still refuses any other). */
  onChargeableGateways: (names: string[] | null) => void;
}) {
  useEffect(() => {
    let cancelled = false;
    fetchQuotePayableOptions(quoteId)
      .then((result) => {
        if (!cancelled) {
          onChargeableGateways(result.gateways.filter((gateway) => gateway.chargesAsIs ?? gateway.payable === null).map((gateway) => gateway.gateway));
        }
      })
      .catch(() => {
        if (!cancelled) onChargeableGateways(null);
      });
    return () => {
      cancelled = true;
    };
  }, [quoteId, total, onChargeableGateways]);

  useEffect(() => {
    if (selectedGateway) trackAdsEventOnce(`${quoteId}:${selectedGateway}`, 'add_payment_info', { orderId: quoteId, value: total, currency, itemCategory: selectedGateway });
  }, [currency, quoteId, selectedGateway, total]);

  return (
    <div className="flex gap-3 rounded-2xl border border-success/30 bg-success/10 p-4 text-sm text-navy">
      <ShieldCheck className="mt-0.5 h-5 w-5 shrink-0 text-success-strong" aria-hidden="true" />
      <p>
        You pay <span className="font-bold">{formatMoney(total, { currency, locale: 'en-GB' })}</span>, in {currency}. Every payment option below
        charges exactly this amount.
      </p>
    </div>
  );
}
