'use client';

import { useEffect, useState } from 'react';
import { Info } from 'lucide-react';
import { fetchQuotePayableOptions, type AdsMoney, type AdsPayableOptions } from '@/lib/api/ads-funnel';
import { formatAdsPrice } from '@/lib/ads-funnel/cards';
import { trackAdsEventOnce } from '@/lib/marketing/tags';
import { formatMoney } from '@/lib/money';

function differs(money: AdsMoney | null, currency: string, total: number): money is AdsMoney {
  return Boolean(money && (money.currency.toUpperCase() !== currency.toUpperCase() || Math.abs(money.amount - total) > 0.004));
}

function methodLabel(key: string): string {
  const text = key.replace(/[_-]+/g, ' ').trim();
  return text ? text.charAt(0).toUpperCase() + text.slice(1) : key;
}

/**
 * Ads checkout only (`/checkout/review?funnel=ads`): the currency the ads page showed, and the exact amount and
 * currency a method really charges whenever that differs from the order currency, before the pay button
 * (docs/ADS-FUNNEL-2026-12-01.md section 0 and contract 7.7). It changes no payment route, method or amount.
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
  const [options, setOptions] = useState<AdsPayableOptions | null>(null);

  useEffect(() => {
    let cancelled = false;
    fetchQuotePayableOptions(quoteId)
      .then((result) => {
        if (!cancelled) setOptions(result);
      })
      .catch(() => {
        if (!cancelled) setOptions(null);
      });
    return () => {
      cancelled = true;
    };
  }, [quoteId, total]);

  useEffect(() => {
    if (selectedGateway) trackAdsEventOnce(`${quoteId}:${selectedGateway}`, 'add_payment_info', { orderId: quoteId, value: total, currency, itemCategory: selectedGateway });
  }, [currency, quoteId, selectedGateway, total]);

  if (!options) return null;
  const orderPrice = formatMoney(total, { currency, locale: 'en-GB' });
  const display = differs(options.display, currency, total) ? options.display : null;
  const gatewayPayable = options.gateways.find((gateway) => gateway.gateway === selectedGateway)?.payable ?? null;
  const charged = differs(gatewayPayable, currency, total) ? gatewayPayable : null;
  const manual = options.manualMethods.filter((method) => differs(method.payable, currency, total));

  if (!display && !charged && manual.length === 0) return null;

  return (
    <div className="flex gap-3 rounded-2xl border border-info/30 bg-info/10 p-4 text-sm text-navy">
      <Info className="mt-0.5 h-5 w-5 shrink-0 text-info" aria-hidden="true" />
      <div className="min-w-0 space-y-1.5">
        {display ? (
          <p>
            Shown as <span className="font-semibold">{formatAdsPrice(display.amount, display.currency)}</span>. Your order total is{' '}
            <span className="font-semibold">{orderPrice}</span>.
          </p>
        ) : null}
        {charged ? (
          <p className="font-semibold">
            You will be charged {formatAdsPrice(charged.amount, charged.currency)} (= {orderPrice} at today&apos;s rate).
          </p>
        ) : null}
        {manual.length > 0 ? (
          <div>
            <p>Manual payment methods charge in their own currency:</p>
            <ul className="mt-1 space-y-0.5">
              {manual.map((method) => (
                <li key={method.method}>
                  {methodLabel(method.method)}: <span className="font-semibold">{formatAdsPrice(method.payable!.amount, method.payable!.currency)}</span>
                </li>
              ))}
            </ul>
          </div>
        ) : null}
      </div>
    </div>
  );
}
