'use client';

import { useEffect } from 'react';
import { usePathname, useRouter } from 'next/navigation';
import { readCheckoutReturnRef, resolveCheckoutReturnRefsFromSearch } from '@/lib/billing/checkout-return-ref';
import { adsThankYouHref, isAdsQuote } from '@/lib/ads-funnel/state';

/** The two shared landing pages a payment returns to (gateway return and the PayPal capture). */
const RETURN_PATHS = new Set(['/billing/payment-return', '/checkout/success']);

/**
 * An order opened from the ads page returns to the ads thank-you page instead of the learner's billing pages
 * (docs/ADS-FUNNEL-2026-12-01.md section 3). Only a quote this tab opened from /checkout/review?funnel=ads is moved;
 * the thank-you page then asks the server for the verdict, exactly as the return page would. Inside the on-page
 * payment frame nothing happens: the return page first lifts itself to the top window, and the hand-off runs there.
 */
export function AdsReturnHandoff() {
  const pathname = usePathname();
  const router = useRouter();

  useEffect(() => {
    if (typeof window === 'undefined' || !pathname || !RETURN_PATHS.has(pathname)) return;
    try {
      if (window.top !== window.self) return;
    } catch {
      return;
    }
    const refs = resolveCheckoutReturnRefsFromSearch(new URLSearchParams(window.location.search));
    const quoteId = refs.quoteId ?? readCheckoutReturnRef()?.quoteId ?? null;
    if (quoteId && isAdsQuote(quoteId)) router.replace(adsThankYouHref(quoteId));
  }, [pathname, router]);

  return null;
}
