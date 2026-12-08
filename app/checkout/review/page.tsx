'use client';

import { Suspense, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import { AlertTriangle, ArrowLeft, CreditCard, ShieldCheck, ShoppingBag, Wallet } from 'lucide-react';

import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { LazyPayPalExpandedCheckout } from '@/components/billing/lazy-paypal-expanded-checkout';
import { ContactSupportWhatsAppButton } from '@/components/billing/send-proof-whatsapp-button';
import { BuyForAnotherCandidate } from '@/components/checkout/buy-for-another-candidate';
import { PromoCodeCopyButton } from '@/components/checkout/promo-code-copy-button';
import { CHECKOUT_PROMO_CODE_KEY, CHECKOUT_PROMO_LABEL_KEY } from '@/lib/billing-copy-defaults';
import { CheckoutPayRegion } from '@/components/checkout/checkout-pay-region';
import { LazyWhopEmbeddedCheckout } from '@/components/checkout/lazy-whop-embedded-checkout';
import {
  CHECKOUT_ROUTES,
  classifyCheckoutRestriction,
  defaultRouteForRegion,
  isCouponErrorCode,
  isInvalidOrExpiredCouponCode,
  INVALID_COUPON_MESSAGE,
  methodsForRoute,
  reconcileSelectedGateway,
  routeSubtitle,
  type CheckoutRestrictionKind,
  type PayRegion,
  type PayRoute,
} from '@/lib/billing/checkout-routes';
import { isWhopPlanId } from '@/lib/billing/whop-ids';
import { useContinueShoppingHref } from '@/lib/cart/continue-shopping';
import { detectBillingRegion } from '@/lib/api/billing-region';
import { fetchCampaignCoupon } from '@/lib/api/campaign-coupon';
import { useAuth } from '@/contexts/auth-context';
import {
  ApiError,
  createBillingCheckoutSession,
  fetchAvailablePaymentGateways,
  fetchBillingContent,
  fetchBillingQuote,
  type PaymentCaptureResult,
  type PaymentMethodMode,
  type PaymentMethodOption,
} from '@/lib/api';
import type { BillingProductType, BillingQuote } from '@/lib/billing-types';
import type { BillingBeneficiary } from '@/lib/api/billing-core';
import { normalizeAuthNextPath } from '@/lib/auth/next-path';
import { trackAdsEvent, trackCheckoutStart, trackViewItemOnce } from '@/lib/marketing/tags';
import { AdsCheckoutNotice, AdsGatewayPayableLine, gatewayPayableOf, useAdsPayableOptions } from '@/components/ads-funnel/ads-checkout-notice';
import { adsBackHref, markAdsQuote, readAdsContext } from '@/lib/ads-funnel/state';
import { buildPaymentReturnHref, saveCheckoutReturnRef } from '@/lib/billing/checkout-return-ref';
import { formatMoney } from '@/lib/money';
import { openCheckoutUrl } from '@/lib/mobile/web-checkout';
import { cn } from '@/lib/utils';

function newIdempotencyKey() {
  return typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
    ? crypto.randomUUID()
    : `checkout-${Date.now()}-${Math.random().toString(36).slice(2, 10)}`;
}

function formatCountdown(totalSeconds: number) {
  const minutes = Math.floor(totalSeconds / 60);
  const seconds = totalSeconds % 60;
  return `${minutes}:${String(seconds).padStart(2, '0')}`;
}

function normalizeProductType(value: string | null): BillingProductType {
  if (value === 'addon_purchase' || value === 'review_credits' || value === 'plan_upgrade' || value === 'plan_downgrade') {
    return value;
  }
  return 'plan_purchase';
}

/**
 * Checkout blocks the backend raises when this order can never serve this buyer: a package for another
 * profession (spec 2026-07-15 §3), content not built yet, or access the buyer already owns (duplicate-purchase
 * protection). All are terminal for this order — no retry, coupon or alternative payment route resolves them —
 * so they replace the payment options with an explanation instead of one more generic, dismissable error.
 */
interface PlanBlock {
  kind: CheckoutRestrictionKind;
  code: string;
  message: string;
}

function asPlanBlock(err: unknown): PlanBlock | null {
  if (!(err instanceof ApiError)) return null;
  const kind = classifyCheckoutRestriction(err.code);
  return kind ? { kind, code: err.code, message: err.message } : null;
}

/** The learner-facing sentence for a failed quote: the server's own message, or an honest fallback. */
function quoteFailureMessage(err: unknown): string {
  if (err instanceof ApiError) return err.userMessage || err.message;
  return err instanceof Error && err.message ? err.message : 'We could not prepare this order.';
}

/** What the customer sees for a refused code they typed: "Invalid or expired coupon code." for any code that is not usable now. */
function couponFailureMessage(err: unknown): string {
  return err instanceof ApiError && isInvalidOrExpiredCouponCode(err.code) ? INVALID_COUPON_MESSAGE : quoteFailureMessage(err);
}

/** Removes a code that came in the link, so a reload or a shared URL can never offer an old code again. */
function clearCouponFromUrl() {
  if (typeof window === 'undefined') return;
  const url = new URL(window.location.href);
  if (!url.searchParams.has('couponCode')) return;
  url.searchParams.delete('couponCode');
  window.history.replaceState(window.history.state, '', url.toString());
}

export default function CheckoutReviewPage() {
  return (
    <Suspense fallback={<CheckoutReviewSkeleton />}>
      <CheckoutReviewContent />
    </Suspense>
  );
}

function CheckoutReviewContent() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const { isAuthenticated, loading: authLoading, user } = useAuth();
  const productType = normalizeProductType(searchParams?.get('productType'));
  const priceId = searchParams?.get('priceId') ?? searchParams?.get('plan') ?? searchParams?.get('addOn') ?? '';
  const parentSubscriptionId = searchParams?.get('parentSubscriptionId') ?? searchParams?.get('parent') ?? null;
  // The URL `gateway` param is the learner's preferred method (e.g. routed from the
  // billing page); it becomes the initial selection, but the picker always reconciles
  // it against the methods the backend reports as actually available.
  const initialGateway = searchParams?.get('gateway') ?? '';
  const initialCoupon = searchParams?.get('couponCode') ?? '';
  const quantity = Number(searchParams?.get('quantity') ?? '1') || 1;
  // Tutor Book "Digital edition coming soon" offer (owner brief 8 Dec 2026): only this one code is passed on; the server checks it.
  const offer = searchParams?.get('offer') === 'tutorbook-digital' ? 'tutorbook-digital' : null;
  // Ads funnel (docs/ADS-FUNNEL-2026-12-01.md): the same checkout, plus the order source, campaign attribution and
  // display currency saved by /go. Every payment route and method below stays exactly as it is.
  const isAdsFunnel = searchParams?.get('funnel') === 'ads';
  const adsQuoteContext = useMemo(() => {
    if (!isAdsFunnel) return null;
    const context = readAdsContext();
    return {
      source: 'ads_page' as const,
      attribution: context?.attribution ?? {},
      displayCurrency: context?.displayCurrency ?? null,
      country: context?.country ?? null,
    };
  }, [isAdsFunnel]);
  const [adsReturnHref, setAdsReturnHref] = useState('/go');
  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- this tab's storage exists only after mount
    if (isAdsFunnel) setAdsReturnHref(adsBackHref());
  }, [isAdsFunnel]);
  // Cart checkout: the review page carries the primary item in `priceId` and every
  // additional cart line as repeated (or comma-joined) `addOnCodes`, so the quote and
  // the checkout session both cover the whole cart in one payment.
  const addOnCodes = useMemo(() => {
    const raw = searchParams?.getAll('addOnCodes') ?? [];
    return raw.flatMap((value) => value.split(',')).map((code) => code.trim()).filter(Boolean);
  }, [searchParams]);

  const [couponCode, setCouponCode] = useState(initialCoupon);
  // The featured promo campaign's code and text (Admin > Billing > Pricing > Checkout promo). The server sends them only while
  // the box is on and the discount is live; null hides the box.
  const [promo, setPromo] = useState<{ code: string; label: string } | null>(null);
  // The candidate this order is for when the buyer is not that candidate (held for admin assignment; owner brief 13 Nov 2026).
  const [beneficiary, setBeneficiary] = useState<BillingBeneficiary | null>(null);
  const [quote, setQuote] = useState<BillingQuote | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // A failed coupon belongs next to the coupon field: it must never discard the order that was already prepared.
  const [couponError, setCouponError] = useState<string | null>(null);
  const [couponBusy, setCouponBusy] = useState(false);
  // True once the customer themselves typed a code and it applied. Every other code (the link, a campaign e-mail, an earlier visit)
  // is automatic: when it has ended it is dropped without a word and the current price is shown (owner, 2 Dec 2026).
  const manualCouponRef = useRef(false);
  const [planBlock, setPlanBlock] = useState<PlanBlock | null>(null);
  const [quoteSecondsLeft, setQuoteSecondsLeft] = useState<number | null>(null);
  const [quoteRefreshed, setQuoteRefreshed] = useState(false);
  // When PayPal Expanded checkout is selected but the embedded config is unavailable
  // (no public client id), fall back to the hosted-portal redirect button.
  const [paypalUnavailable, setPaypalUnavailable] = useState(false);
  const [embedUrl, setEmbedUrl] = useState<string | null>(null);
  const [fawaterakCheckout, setFawaterakCheckout] = useState<{
    checkoutUrl: string;
    checkoutSessionId: string;
    quoteId: string;
  } | null>(null);
  const [whopCheckout, setWhopCheckout] = useState<{
    planId: string;
    checkoutUrl: string;
    checkoutSessionId: string;
    quoteId: string;
  } | null>(null);
  // Unified payment-method picker: the gateways the admin switched on for each region
  // (already in the admin's order, first = MAIN), plus the learner's current selection.
  // Every payment category (Pay globally, Pay inside Egypt, UK bank transfer) is offered for EVERY
  // product - courses, bundles, Tutor Book and the Listening/Reading/Writing/Speaking packages. The
  // product, the gateway priority and a failed gateway lookup decide what is inside a category,
  // never whether the category exists (lib/billing/checkout-routes.ts).
  const [methodsByRegion, setMethodsByRegion] = useState<Record<PayRegion, PaymentMethodOption[]>>({
    global: [],
    egypt: [],
  });
  // Per region: true while loading, 'failed' when the lookup itself failed (so an outage is not shown as "no gateways").
  const [methodsState, setMethodsState] = useState<Record<PayRegion, 'loading' | 'ready' | 'failed'>>({
    global: 'loading',
    egypt: 'loading',
  });
  const [methodsReloadKey, setMethodsReloadKey] = useState(0);
  const [selectedGateway, setSelectedGateway] = useState<string>(initialGateway);
  const [payRoute, setPayRoute] = useState<PayRoute>('global');
  const regionTouchedRef = useRef(false);

  // Ads orders: every category and every gateway is offered, exactly like the regular checkout (owner, 2 Dec 2026, final payment
  // fixes). A route paid in another currency shows its own exact amount, locked on the order (server `/payable-options`).
  const adsPayable = useAdsPayableOptions(isAdsFunnel && quote ? quote.quoteId : null, quote?.totalAmount);
  const gatewayRateMissing = (name: string) => isAdsFunnel && gatewayPayableOf(adsPayable, name)?.rateUnavailable === true;

  // The gateways of the category the learner is on (empty for the UK transfer, which has none).
  const methods = useMemo<PaymentMethodOption[]>(
    () => methodsForRoute(payRoute, methodsByRegion),
    [methodsByRegion, payRoute],
  );
  const quoteKeyRef = useRef<string | null>(null);
  const campaignCouponTriedRef = useRef(false);
  const quoteRefreshingRef = useRef(false);

  const selectedMethod = useMemo(
    () => methods.find((method) => method.name === selectedGateway) ?? null,
    [methods, selectedGateway],
  );
  const selectedMode: PaymentMethodMode =
    selectedMethod?.mode ?? (selectedGateway === 'paypal' ? 'embedded' : selectedGateway === 'whop' ? 'embedded' : selectedGateway === 'fawaterak' ? 'iframe' : 'redirect');
  const activeGatewayRegion = CHECKOUT_ROUTES.find((route) => route.id === payRoute)?.gatewayRegion ?? null;
  const activeMethodsState = activeGatewayRegion ? methodsState[activeGatewayRegion] : 'ready';
  const usesOnSiteCheckout = selectedGateway === 'whop' || selectedGateway === 'fawaterak' || selectedMode === 'iframe';

  const nextHref = useMemo(() => {
    const query = searchParams?.toString();
    // Normalized so a crafted ?next= on this URL can never be nested again
    // (the unbounded-growth loop fixed in lib/auth/routes.ts).
    return normalizeAuthNextPath(`/checkout/review${query ? `?${query}` : ''}`) ?? '/checkout/review';
  }, [searchParams]);

  // EVERY item of the order, never only the first one (owner brief 13 Nov 2026, PAY-02).
  const orderItemsLabel = useMemo(
    () => (quote?.items ?? []).map((item) => item.name).filter(Boolean).join(' + '),
    [quote],
  );
  // "Back to catalogue" returns to the page the learner was shopping on (never into the cart: no loop).
  const shoppingHref = useContinueShoppingHref();
  // The server's plain description of the offer ("20% off", "GBP 15.00 off", "final price GBP 72.00") shown beside the applied code.
  const couponOffer = quote && typeof quote.validation?.couponOffer === 'string' ? String(quote.validation.couponOffer) : '';

  // The plan's delivery method decides whether payment alone releases access. The
  // quote DTO does not carry it yet, so this is null until the backend adds it —
  // the success screen then falls back to its neutral confirmation copy.
  const deliveryMethod =
    (quote as (BillingQuote & { deliveryMethod?: string | null }) | null)?.deliveryMethod ?? null;

  // Link to the proof-upload page (bank transfer, InstaPay, Vodafone Cash). It carries ONLY the quote id: the
  // page loads the locked order (every item, discount, total, currency) from the server, so nothing a link
  // could edit decides what is paid for or how much.
  const manualPaymentHref = useMemo(
    () => (quote?.quoteId
      ? `/billing/manual-payment?quoteId=${encodeURIComponent(quote.quoteId)}`
      : '/billing/manual-payment'),
    [quote?.quoteId],
  );

  // The Egypt panel uploads through the same proof page (it adds the method the learner is looking at).
  const egyptHref = manualPaymentHref;

  // Public, anonymous read of the admin-chosen promo box on every checkout load, so a change in the Admin Panel shows
  // here without a deploy. A failed read just leaves the box hidden: it must never affect the order or payment.
  useEffect(() => {
    let cancelled = false;
    fetchBillingContent()
      .then((content) => {
        const code = (content?.[CHECKOUT_PROMO_CODE_KEY] ?? '').trim();
        if (!cancelled) setPromo(code ? { code, label: (content?.[CHECKOUT_PROMO_LABEL_KEY] ?? '').trim() } : null);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, []);

  // `initial` is the first load for this cart (full-page skeleton, any failure leaves no quote); `coupon` is the
  // Apply button and `refresh` the automatic expiry refresh - both keep the order that is already prepared when
  // they fail, so a mistyped coupon can never turn a working checkout into "this order could not be prepared".
  const loadQuote = useCallback(async (couponOverride = couponCode, mode: 'initial' | 'coupon' | 'refresh' = 'initial'): Promise<boolean> => {
    if (!priceId) {
      setError('Choose a product before checkout.');
      setLoading(false);
      return false;
    }
    const request = (coupon: string) => fetchBillingQuote({
      productType,
      quantity,
      priceId,
      couponCode: coupon.trim() || null,
      addOnCodes,
      parentSubscriptionId,
      beneficiary,
      offer,
      ads: adsQuoteContext,
    });
    if (mode === 'initial') {
      setLoading(true);
      setError(null);
      setPlanBlock(null);
    } else if (mode === 'coupon') {
      setCouponBusy(true);
    }
    setCouponError(null);
    try {
      let result: BillingQuote;
      try {
        result = await request(couponOverride);
        if (mode === 'coupon') manualCouponRef.current = Boolean(result.couponCode);
      } catch (err) {
        const couponFailed = err instanceof ApiError && isCouponErrorCode(err.code) && couponOverride.trim().length > 0;
        if (!couponFailed) throw err;
        if (mode === 'coupon') {
          setCouponError(couponFailureMessage(err));
          return false;
        }
        // A code from the link, a campaign e-mail or an earlier visit no longer applies: it is dropped SILENTLY (no warning box, no
        // old code name or end date) and the order is priced at the current valid price. Only a code the customer typed says so,
        // inline, as "Invalid or expired coupon code." (owner, 2 Dec 2026, final payment fixes).
        const typedByCustomer = manualCouponRef.current;
        manualCouponRef.current = false;
        setCouponCode('');
        clearCouponFromUrl();
        if (typedByCustomer) setCouponError(couponFailureMessage(err));
        result = await request('');
      }
      if (adsQuoteContext) markAdsQuote(result.quoteId);
      setQuote(result);
      trackViewItemOnce(result.planCode ?? result.quoteId, result);
      setError(null);
      return true;
    } catch (err) {
      const block = asPlanBlock(err);
      if (block) {
        setQuote(null);
        setPlanBlock(block);
      } else if (mode === 'initial') {
        setQuote(null);
        setError(quoteFailureMessage(err));
      } else {
        setError(quoteFailureMessage(err));
      }
      return false;
    } finally {
      setLoading(false);
      setCouponBusy(false);
    }
  }, [addOnCodes, adsQuoteContext, beneficiary, couponCode, offer, parentSubscriptionId, priceId, productType, quantity]);

  // Reloads the quote whenever the cart's shape actually changes — not just on
  // first mount — so a cart edit or browser back/forward that changes the URL
  // params without remounting this page never leaves a stale quoteId behind
  // (the cause of "supplied add-on codes do not match the saved quote").
  // couponCode is deliberately excluded: it has its own explicit "Apply" flow.
  useEffect(() => {
    if (authLoading) return;
    if (!isAuthenticated) {
      router.replace(`/sign-in?next=${encodeURIComponent(nextHref)}`);
      return;
    }
    const key = JSON.stringify({ productType, priceId, quantity, addOnCodes, parentSubscriptionId, beneficiary });
    if (quoteKeyRef.current === key) return;
    quoteKeyRef.current = key;
    // A code carried from a campaign email (the server remembered the click) is offered when the link itself carries none.
    // It is only a suggestion: the quote below prices it on the server and explains in words if it cannot apply.
    void (async () => {
      let carriedCode: string | undefined;
      if (!initialCoupon.trim() && !campaignCouponTriedRef.current) {
        campaignCouponTriedRef.current = true;
        const carried = await fetchCampaignCoupon();
        if (carried) {
          carriedCode = carried.code;
          setCouponCode(carried.code);
        }
      }

      await loadQuote(carriedCode);
    })();
  }, [addOnCodes, authLoading, beneficiary, initialCoupon, isAuthenticated, loadQuote, nextHref, parentSubscriptionId, priceId, productType, quantity, router]);

  // Load the payment methods the backend can actually process in this environment so
  // the learner never picks an option that would fail. One list per payment region, each
  // in the admin's order. Falls back gracefully when the API predates the richer
  // `methods[]` shape (derive from the gateway-name list), and to no card option if the
  // lookup itself fails.
  useEffect(() => {
    let cancelled = false;
    const deriveMethod = (name: string): PaymentMethodOption => ({
      name,
      label: name === 'paypal' ? 'PayPal' : 'Credit or debit card',
      iconName: name === 'paypal' ? 'paypal' : 'credit-card',
      mode: name === 'paypal' ? 'embedded' : 'redirect',
    });
    // One region failing must not blank the other, and a failed lookup is reported as a failure (with a retry),
    // never silently shown as "no gateways" - that silence is how a transient error looked like a missing route.
    const loadRegion = async (region: PayRegion): Promise<PaymentMethodOption[] | null> => {
      for (let attempt = 0; attempt < 2; attempt += 1) {
        try {
          const res = await fetchAvailablePaymentGateways(region);
          const rawOptions = res.methods && res.methods.length > 0
            ? res.methods
            : (res.gateways ?? []).map(deriveMethod);
          // EasyCash is removed from customer-facing checkout (CHANGE 6)
          return rawOptions.filter(
            (opt) => !['easykash', 'easy_cash', 'easycash'].includes(opt.name.toLowerCase()),
          );
        } catch {
          if (cancelled) return null;
        }
      }
      return null;
    };
    setMethodsState({ global: 'loading', egypt: 'loading' });
    (['global', 'egypt'] as const).forEach((region) => {
      void loadRegion(region).then((options) => {
        if (cancelled) return;
        setMethodsByRegion((current) => ({ ...current, [region]: options ?? current[region] }));
        setMethodsState((current) => ({ ...current, [region]: options === null ? 'failed' : 'ready' }));
      });
    });
    return () => {
      cancelled = true;
    };
  }, [methodsReloadKey]);

  // Default selection = the route's MAIN gateway (first in the admin's order). A learner's
  // own pick (or an explicit ?gateway=) is kept only while it is still offered on this route.
  useEffect(() => {
    setSelectedGateway((current) => reconcileSelectedGateway(current, methods));
  }, [methods]);

  // Default the payment route from the learner's detected billing region so
  // Egyptian learners see the local methods first. Falls back to global.
  useEffect(() => {
    if (isAdsFunnel) return undefined;
    let cancelled = false;
    Promise.resolve()
      .then(() => detectBillingRegion())
      .then((d) => {
        if (!cancelled && !regionTouchedRef.current) setPayRoute(defaultRouteForRegion(d?.region));
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, [isAdsFunnel]);

  // An EGP ads order starts on Pay inside Egypt, any other on Pay globally. Every route stays available.
  const adsOrderCurrency = isAdsFunnel && quote ? quote.currency.toUpperCase() : null;
  useEffect(() => {
    if (!adsOrderCurrency || regionTouchedRef.current) return;
    setPayRoute(adsOrderCurrency === 'EGP' ? 'egypt' : 'global');
  }, [adsOrderCurrency]);

  // Quotes are valid for a limited window. Surface the remaining time and
  // refresh automatically at expiry so the learner never hits the backend's
  // billing_quote_expired error mid-checkout.
  useEffect(() => {
    if (!quote?.expiresAt) {
      setQuoteSecondsLeft(null);
      return;
    }
    const expiry = new Date(quote.expiresAt).getTime();
    if (Number.isNaN(expiry)) {
      setQuoteSecondsLeft(null);
      return;
    }
    const tick = () => {
      const remaining = Math.max(0, Math.ceil((expiry - Date.now()) / 1000));
      setQuoteSecondsLeft(remaining);
      if (remaining <= 0 && !quoteRefreshingRef.current && !busy) {
        quoteRefreshingRef.current = true;
        setQuoteRefreshed(true);
        // A failed refresh keeps the order on screen; retry later instead of hammering the API every second.
        void loadQuote(undefined, 'refresh').then((refreshed) => {
          if (refreshed) {
            quoteRefreshingRef.current = false;
          } else {
            window.setTimeout(() => {
              quoteRefreshingRef.current = false;
            }, 15000);
          }
        });
      }
    };
    tick();
    const timer = window.setInterval(tick, 1000);
    return () => window.clearInterval(timer);
  }, [busy, loadQuote, quote?.expiresAt]);

  const beginHostedCheckout = async (
    checkoutUrl: string,
    checkoutSessionId: string,
    quoteId: string,
  ) => {
    const opened = await openCheckoutUrl(checkoutUrl);
    if (opened === 'noop') {
      setError('Could not open the secure payment window. Please try again.');
      setBusy(false);
      return;
    }
    if (opened === 'window-open' || opened === 'capacitor-browser') {
      const params = new URLSearchParams();
      params.set('quote', quoteId);
      params.set('session', checkoutSessionId);
      router.replace(`/billing/payment-return?${params.toString()}`);
    }
  };

  const applyCheckoutResult = async (
    checkout: Awaited<ReturnType<typeof createBillingCheckoutSession>>,
    currentQuoteId: string,
  ) => {
    const quoteId = checkout.quoteId ?? currentQuoteId;
    trackCheckoutStart(quoteId, quote);
    if (isAdsFunnel) trackAdsEvent('payment_initiated', { orderId: quoteId, value: quote?.totalAmount, currency: quote?.currency, itemCategory: selectedGateway });
    if (selectedGateway === 'whop') {
      if (isWhopPlanId(checkout.clientSecret) && checkout.checkoutUrl) {
        setWhopCheckout({
          planId: checkout.clientSecret,
          checkoutUrl: checkout.checkoutUrl,
          checkoutSessionId: checkout.checkoutSessionId,
          quoteId,
        });
        setBusy(false);
        return;
      }
      await beginHostedCheckout(checkout.checkoutUrl, checkout.checkoutSessionId, quoteId);
      return;
    }
    if ((selectedGateway === 'fawaterak' || selectedMode === 'iframe') && checkout.checkoutUrl) {
      const checkoutSessionId = checkout.checkoutSessionId || quoteId;
      saveCheckoutReturnRef({
        quoteId,
        sessionId: checkoutSessionId,
        gateway: selectedGateway || 'fawaterak',
      });
      setFawaterakCheckout({
        checkoutUrl: checkout.checkoutUrl,
        checkoutSessionId,
        quoteId,
      });
      setEmbedUrl(checkout.checkoutUrl);
      setBusy(false);
      return;
    }
    await beginHostedCheckout(checkout.checkoutUrl, checkout.checkoutSessionId, quoteId);
  };

  const startCheckout = async () => {
    if (!quote || busy) return;
    setBusy(true);
    setError(null);
    try {
      let activeQuote = quote;
      let checkout;
      try {
        checkout = await createBillingCheckoutSession({
          productType,
          quantity,
          priceId,
          couponCode: couponCode.trim() || null,
          addOnCodes,
          parentSubscriptionId,
          quoteId: activeQuote.quoteId,
          gateway: selectedGateway,
          idempotencyKey: newIdempotencyKey(),
          beneficiary,
        });
      } catch (err) {
        // billing_quote_expired: the 15-minute quote window closed in the narrow race
        // between the countdown's own auto-refresh and this click. quote_mismatch: the
        // cart's params changed in the same narrow window the re-key effect above
        // otherwise closes. Recover all three the same way — fetch a fresh quote (from
        // the current params) and retry — so the learner is never shown a raw mismatch
        // error or told to manually refresh the page.
        const isRecoverableQuoteError =
          err instanceof ApiError &&
          (err.code === 'billing_quote_already_applied' ||
            err.code === 'billing_quote_expired' ||
            err.code === 'quote_mismatch');
        if (!isRecoverableQuoteError) {
          throw err;
        }
        const refreshed = await fetchBillingQuote({
          productType,
          quantity,
          priceId,
          couponCode: couponCode.trim() || null,
          addOnCodes,
          parentSubscriptionId,
          beneficiary,
          offer,
          ads: adsQuoteContext,
        });
        if (adsQuoteContext) markAdsQuote(refreshed.quoteId);
        setQuote(refreshed);
        // Never charge more than the buyer approved: if the re-quote came back higher (for example a price changed while they
        // were deciding), stop and show the new total instead of paying it automatically.
        if (refreshed.totalAmount > activeQuote.totalAmount + 0.004) {
          setQuoteRefreshed(true);
          setError(`The price has changed to ${formatMoney(refreshed.totalAmount, { currency: refreshed.currency })}. Check your order, then continue if you are happy with it.`);
          setBusy(false);
          return;
        }
        activeQuote = refreshed;
        checkout = await createBillingCheckoutSession({
          productType,
          quantity,
          priceId,
          couponCode: couponCode.trim() || null,
          addOnCodes,
          parentSubscriptionId,
          quoteId: refreshed.quoteId,
          gateway: selectedGateway,
          idempotencyKey: newIdempotencyKey(),
          beneficiary,
        });
      }
      await applyCheckoutResult(checkout, activeQuote.quoteId);
    } catch (err) {
      // The profession/content gate re-runs against the saved quote, so it can fire
      // here too — the learner's profession may have changed since the quote was built.
      const block = asPlanBlock(err);
      if (block) {
        setPlanBlock(block);
        setQuote(null);
      } else {
        setError(err instanceof Error ? err.message : 'Could not open secure checkout.');
      }
      setBusy(false);
    }
  };

  // Creates a PayPal order server-side and returns its id for the embedded SDK.
  const createPaypalOrder = useCallback(async (): Promise<string> => {
    if (!quote) throw new Error('Your order is not ready yet.');
    const checkout = await createBillingCheckoutSession({
      productType,
      quantity,
      priceId,
      couponCode: couponCode.trim() || null,
      addOnCodes,
      parentSubscriptionId,
      quoteId: quote.quoteId,
      gateway: selectedGateway || 'paypal',
      idempotencyKey: newIdempotencyKey(),
      beneficiary,
    });
    trackCheckoutStart(quote.quoteId, quote);
    if (isAdsFunnel) trackAdsEvent('payment_initiated', { orderId: quote.quoteId, value: quote.totalAmount, currency: quote.currency, itemCategory: selectedGateway || 'paypal' });
    return checkout.checkoutSessionId;
  }, [quote, productType, quantity, priceId, couponCode, addOnCodes, parentSubscriptionId, selectedGateway, beneficiary, isAdsFunnel]);

  // Deliberately ignores the server's `redirectTo` (a hardcoded
  // '/dashboard?purchase=success'): that drops the learner on the dashboard with no
  // order confirmation, no proof CTA, and — for a manual-fulfilment package — the
  // false impression that access is live. The success screen owns all three.
  const handlePaypalCaptured = useCallback(
    (result: PaymentCaptureResult) => {
      const params = new URLSearchParams();
      params.set('order', result.orderId);
      if (quote?.quoteId) params.set('quote', quote.quoteId);
      if (orderItemsLabel) params.set('course', orderItemsLabel);
      if (quote?.totalAmount != null) params.set('amount', String(quote.totalAmount));
      if (quote?.currency) params.set('currency', quote.currency);
      if (deliveryMethod) params.set('delivery', deliveryMethod);
      router.replace(`/checkout/success?${params.toString()}`);
    },
    [orderItemsLabel, deliveryMethod, quote, router],
  );

  if (authLoading || loading) return <CheckoutReviewSkeleton />;

  if (planBlock) {
    return (
      <PlanBlockedScreen
        block={planBlock}
        course={orderItemsLabel || priceId}
        professionLabel={user?.activeProfessionLabel ?? null}
        catalogHref={isAdsFunnel ? adsReturnHref : undefined}
      />
    );
  }

  return (
    <main className="page-safe-frame bg-background-light text-navy">
      <section className="border-b border-border bg-surface">
        <div className="mx-auto max-w-5xl px-4 py-8 sm:px-6">
          <Link href={isAdsFunnel ? adsReturnHref : shoppingHref} className="inline-flex items-center gap-1 text-sm font-medium text-muted hover:text-navy">
            <ArrowLeft className="h-4 w-4" /> {isAdsFunnel ? 'Back to packages' : 'Back to catalogue'}
          </Link>
          <div className="mt-5 flex flex-col gap-3 sm:flex-row sm:items-end sm:justify-between">
            <div>
              <p className="text-xs font-semibold uppercase text-primary">Secure checkout</p>
              <h1 className="mt-1 text-3xl font-semibold tracking-tight">Choose how you&apos;d like to pay</h1>
              <p className="mt-2 text-sm text-muted">Pick a payment route, then review your order summary.</p>
            </div>
            <div className="inline-flex items-center gap-2 rounded-lg border border-border bg-background-light px-3 py-2 text-sm">
              <ShieldCheck className="h-4 w-4 text-success-strong" /> Secure checkout
            </div>
          </div>
        </div>
      </section>

      <section className="mx-auto grid max-w-5xl gap-6 px-4 py-8 sm:px-6 lg:grid-cols-[minmax(0,1.7fr)_minmax(0,1fr)] lg:items-start">
        {/* LEFT · payment routes (prominent) */}
        <div className="min-w-0 space-y-4">
          {error && quote ? <InlineAlert variant="error">{error}</InlineAlert> : null}
          {quoteRefreshed && !error ? (
            <InlineAlert variant="info">Your quote was refreshed with current pricing.</InlineAlert>
          ) : null}

          <BuyForAnotherCandidate applied={beneficiary} busy={couponBusy || loading} onApply={setBeneficiary} />

          {isAdsFunnel && quote ? (
            <AdsCheckoutNotice
              quoteId={quote.quoteId}
              currency={quote.currency}
              total={quote.totalAmount}
              selectedGateway={selectedGateway}
            />
          ) : null}

          <div className="rounded-2xl border border-border bg-surface p-4 shadow-sm sm:p-6">
            <h2 className="flex items-center gap-2 text-lg font-semibold">
              <Wallet className="h-5 w-5 text-primary" /> How would you like to pay?
            </h2>
            <p className="mt-1 text-sm text-muted">
              Every option is secure — access unlocks as soon as your payment is verified and confirmed.
            </p>

            <div className="mt-5">
              {!quote ? (
                <QuoteProblem
                  message={error}
                  course={orderItemsLabel || priceId}
                  onRetry={() => void loadQuote(couponCode, 'initial')}
                  catalogHref={isAdsFunnel ? adsReturnHref : undefined}
                />
              ) : null}
              <CheckoutPayRegion
                value={payRoute}
                onChange={(route) => {
                  regionTouchedRef.current = true;
                  if (route !== payRoute) {
                    // Each route has its own gateways; drop any half-started on-page payment.
                    setEmbedUrl(null);
                    setWhopCheckout(null);
                    setFawaterakCheckout(null);
                  }
                  setPayRoute(route);
                }}
                egyptHref={egyptHref}
                manualPaymentHref={quote ? manualPaymentHref : undefined}
                disabled={!quote}
                egyptHasGateways={methodsByRegion.egypt.length > 0}
                subtitles={{
                  global: routeSubtitle(methodsByRegion.global.map((method) => methodBrand(method).title), null, CHECKOUT_ROUTES[0]!.fallbackSubtitle),
                  egypt: routeSubtitle(methodsByRegion.egypt.map((method) => methodBrand(method).title), 'InstaPay · Vodafone Cash · bank', CHECKOUT_ROUTES[1]!.fallbackSubtitle),
                }}
              >
                {!quote ? null : (
                  <>
                    {methods.length > 0 ? (
                      <fieldset>
                        <legend className="text-sm font-semibold text-navy">Card &amp; wallet</legend>
                        <div className="mt-2.5 space-y-2">
                          {methods.map((method) => {
                            const brand = methodBrand(method);
                            const active = selectedGateway === method.name;
                            const selectable = methods.length > 1;
                            // Ads orders: a route that needs a conversion with no live rate yet stays visible but disabled, never hidden.
                            const rateMissing = gatewayRateMissing(method.name);
                            return (
                              <label
                                key={method.name}
                                className={cn(
                                  'flex items-center gap-3 rounded-xl border-2 px-3.5 py-3 transition',
                                  selectable && !rateMissing ? 'cursor-pointer' : 'cursor-default',
                                  rateMissing && 'opacity-60',
                                  active ? 'border-primary bg-primary/5' : 'border-border hover:border-primary/40',
                                )}
                              >
                                {selectable ? (
                                  <input
                                    type="radio"
                                    name="paymentMethod"
                                    value={method.name}
                                    checked={active}
                                    disabled={rateMissing}
                                    onChange={() => {
                                      setSelectedGateway(method.name);
                                      setEmbedUrl(null);
                                      setWhopCheckout(null);
                                      setFawaterakCheckout(null);
                                    }}
                                    className="sr-only"
                                  />
                                ) : null}
                                <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-background-light text-primary">
                                  <MethodIcon iconName={method.iconName} name={method.name} />
                                </span>
                                <span className="min-w-0 flex-1">
                                  <span className="flex items-center gap-2">
                                    <span className="block text-sm font-bold text-navy">{brand.title}</span>
                                    {method.badge ? (
                                      <span className="rounded-full bg-primary/10 px-2 py-0.5 text-3xs font-bold uppercase tracking-wide text-primary">
                                        {method.badge}
                                      </span>
                                    ) : null}
                                  </span>
                                  <span className="block text-xs text-muted">
                                    {rateMissing ? 'Exact amount unavailable right now' : brand.subtitle}
                                  </span>
                                </span>
                                {selectable ? (
                                  <span
                                    className={cn(
                                      'flex h-5 w-5 shrink-0 items-center justify-center rounded-full border-2 transition',
                                      active ? 'border-primary' : 'border-border',
                                    )}
                                  >
                                    {active ? <span className="h-2.5 w-2.5 rounded-full bg-primary" /> : null}
                                  </span>
                                ) : null}
                              </label>
                            );
                          })}
                        </div>
                      </fieldset>
                    ) : null}

                    {isAdsFunnel && selectedGateway && selectedGateway !== 'paypal' ? (
                      <AdsGatewayPayableLine
                        className="mt-3"
                        state={adsPayable}
                        gateway={selectedGateway}
                        methodLabel={selectedMethod ? methodBrand(selectedMethod).title : selectedGateway}
                        orderTotal={quote.totalAmount}
                        orderCurrency={quote.currency}
                      />
                    ) : null}

                    {selectedGateway === 'paypal' && selectedMode === 'embedded' && !paypalUnavailable ? (
                      <div className="mt-4">
                        <LazyPayPalExpandedCheckout
                          createOrder={createPaypalOrder}
                          onCaptured={handlePaypalCaptured}
                          onError={(msg) => setError(msg)}
                          onUnavailable={() => setPaypalUnavailable(true)}
                          amountLabel={quote ? formatMoney(quote.totalAmount, { currency: quote.currency }) : ''}
                          disabled={!quote}
                        />
                        <p className="mt-3 text-xs leading-5 text-muted">
                          Pay securely without leaving this page. Your account unlocks the moment your payment is confirmed.
                        </p>
                      </div>
                    ) : selectedGateway === 'whop' && whopCheckout ? (
                      <LazyWhopEmbeddedCheckout
                        planId={whopCheckout.planId}
                        checkoutUrl={whopCheckout.checkoutUrl}
                        sessionId={whopCheckout.checkoutSessionId}
                        // No status here: Whop appends its own (succeeded/failed/canceled) after 3DS/bank steps.
                        returnUrl={`${typeof window !== 'undefined' ? window.location.origin : ''}/billing/payment-return?gateway=whop&quote=${encodeURIComponent(whopCheckout.quoteId)}&session=${encodeURIComponent(whopCheckout.checkoutSessionId)}`}
                        onComplete={() => {
                          router.replace(
                            `/billing/payment-return?status=success&gateway=whop&quote=${encodeURIComponent(whopCheckout.quoteId)}&session=${encodeURIComponent(whopCheckout.checkoutSessionId)}`,
                          );
                        }}
                        onUnavailable={() => {
                          void beginHostedCheckout(
                            whopCheckout.checkoutUrl,
                            whopCheckout.checkoutSessionId,
                            whopCheckout.quoteId,
                          );
                        }}
                      />
                    ) : embedUrl ? (
                      <div className="mt-4">
                        <iframe
                          title="Secure payment"
                          src={embedUrl}
                          className="h-[min(640px,calc(var(--app-viewport-height,100dvh)-8rem))] w-full rounded-xl border border-border bg-white"
                          allow="payment *"
                          referrerPolicy="origin"
                          onError={() => {
                            void beginHostedCheckout(
                              embedUrl,
                              fawaterakCheckout?.checkoutSessionId ?? quote.quoteId,
                              fawaterakCheckout?.quoteId ?? quote.quoteId,
                            );
                          }}
                        />
                        <p className="mt-3 text-xs leading-5 text-muted">
                          Pay on this page. Access unlocks after the payment provider confirms the charge.
                        </p>
                        <Button
                          className="mt-3"
                          variant="outline"
                          fullWidth
                          onClick={() => {
                            router.replace(buildPaymentReturnHref({
                              status: 'success',
                              gateway: selectedGateway || 'fawaterak',
                              quoteId: fawaterakCheckout?.quoteId ?? quote.quoteId,
                              sessionId: fawaterakCheckout?.checkoutSessionId ?? quote.quoteId,
                            }));
                          }}
                        >
                          I&apos;ve finished paying
                        </Button>
                      </div>
                    ) : methods.length === 0 ? (
                      activeMethodsState === 'loading' ? (
                        <p className="text-sm text-muted">Loading payment options…</p>
                      ) : activeMethodsState === 'failed' ? (
                        <InlineAlert variant="warning">
                          <span>We couldn&apos;t load the card payment options. </span>
                          <button
                            type="button"
                            className="font-semibold underline"
                            onClick={() => setMethodsReloadKey((key) => key + 1)}
                          >
                            Try again
                          </button>
                          <span> — or choose another payment route above.</span>
                        </InlineAlert>
                      ) : (
                        <InlineAlert variant="info">
                          Online card payment isn&apos;t available right now. Pay inside Egypt or by UK bank transfer using the routes above, or try again shortly.
                        </InlineAlert>
                      )
                    ) : (
                      <>
                        <Button className="mt-4" fullWidth loading={busy} disabled={!quote || gatewayRateMissing(selectedGateway)} onClick={startCheckout}>
                          <CreditCard className="h-4 w-4" /> Continue to secure payment
                        </Button>
                        <p className="mt-3 text-xs leading-5 text-muted">
                          {usesOnSiteCheckout
                            ? 'Payment stays on this page. Your account unlocks after webhook confirmation.'
                            : 'Payment opens in the hosted portal. Your account unlocks after webhook confirmation.'}
                        </p>
                      </>
                    )}
                  </>
                )}
              </CheckoutPayRegion>
            </div>
          </div>
        </div>

        {/* RIGHT · order summary (compact, sticky) */}
        <aside className="min-w-0 space-y-4 lg:sticky lg:top-8">
          <div className="rounded-2xl border border-border bg-surface p-5 shadow-sm">
            <h2 className="flex items-center gap-2 text-lg font-semibold">
              <ShoppingBag className="h-5 w-5 text-primary" /> Order summary
            </h2>

            {quote ? (
              <ul className="mt-4 space-y-3">
                {quote.items.map((item) => (
                  <li key={`${item.kind}:${item.code}`} className="flex items-start justify-between gap-3">
                    <div className="min-w-0">
                      <p className="text-sm font-semibold text-navy">{item.name}</p>
                      {item.description ? (
                        <p className="mt-0.5 line-clamp-2 text-xs text-muted">{item.description}</p>
                      ) : null}
                      <p className="mt-1 text-2xs font-medium uppercase tracking-wide text-muted">Qty {item.quantity}</p>
                    </div>
                    {item.discountAmount != null && item.discountAmount > 0 ? (
                      <div className="shrink-0 text-right">
                        <p className="text-xs text-muted line-through">{formatMoney(item.amount, { currency: item.currency })}</p>
                        <p className="text-xs font-medium text-success-strong">
                          You save {formatMoney(item.discountAmount, { currency: item.currency })}
                        </p>
                        <p className="text-sm font-bold text-navy">
                          {formatMoney(item.payableAmount ?? item.amount - item.discountAmount, { currency: item.currency })}
                        </p>
                      </div>
                    ) : (
                      <p className="shrink-0 text-sm font-bold text-navy">
                        {formatMoney(item.amount, { currency: item.currency })}
                      </p>
                    )}
                  </li>
                ))}
              </ul>
            ) : (
              <p className="mt-4 text-sm text-muted">Preparing your order…</p>
            )}

            <div className="mt-4 space-y-2 border-t border-border pt-4 text-sm">
              {quote && quote.couponCode && quote.discountAmount > 0 ? (
                <>
                  <Row label="Original" value={formatMoney(quote.subtotalAmount, { currency: quote.currency })} />
                  <Row label={`Coupon ${quote.couponCode} applied`} value={couponOffer} />
                  <p className="flex items-center justify-between gap-3 font-medium text-success-strong">
                    <span>You save</span>
                    <span>{formatMoney(quote.discountAmount, { currency: quote.currency })}</span>
                  </p>
                  <Row strong label="Pay" value={formatMoney(quote.totalAmount, { currency: quote.currency })} />
                </>
              ) : (
                <>
                  <Row label="Subtotal" value={quote ? formatMoney(quote.subtotalAmount, { currency: quote.currency }) : '—'} />
                  <Row label="Discount" value={quote ? `-${formatMoney(quote.discountAmount, { currency: quote.currency })}` : '—'} />
                  <Row strong label="Amount due" value={quote ? formatMoney(quote.totalAmount, { currency: quote.currency }) : '—'} />
                </>
              )}
            </div>

            {quote && quoteSecondsLeft !== null ? (
              <p className="mt-3 text-xs text-muted">
                {quoteSecondsLeft > 0
                  ? `Quoted price valid for ${formatCountdown(quoteSecondsLeft)} — it refreshes automatically.`
                  : 'Refreshing your quote with current pricing…'}
              </p>
            ) : null}

            <div className="mt-4 border-t border-border pt-4">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <label htmlFor="checkout-coupon-code" className="text-sm font-medium text-navy">
                  Coupon code
                </label>
                {promo ? <PromoCodeCopyButton key={promo.code} code={promo.code} label={promo.label} onFill={setCouponCode} /> : null}
              </div>
              <div className="mt-2 flex gap-2">
                <input
                  id="checkout-coupon-code"
                  type="text"
                  autoComplete="off"
                  spellCheck={false}
                  className="min-h-11 w-full min-w-0 rounded-lg border border-border bg-background-light px-3 py-2 text-base text-navy outline-none focus:border-primary focus-visible:ring-2 focus-visible:ring-primary/30 sm:text-sm"
                  value={couponCode}
                  onChange={(event) => setCouponCode(event.target.value)}
                  placeholder="Optional"
                />
                <Button
                  variant="outline"
                  disabled={busy || !priceId}
                  loading={couponBusy}
                  onClick={() => {
                    setQuoteRefreshed(false);
                    void loadQuote(couponCode, 'coupon');
                  }}
                >
                  Apply
                </Button>
              </div>
              {couponError ? (
                <p role="alert" className="mt-2 text-xs text-danger-strong">{couponError}</p>
              ) : null}
            </div>
          </div>

          {/* There is deliberately NO global "Already paid" / receipt-upload box here (owner handover 13 Nov 2026,
              PAY-UX-05). A receipt is uploaded from exactly one place: the "I've paid / I've transferred - upload
              my receipt" button inside the SELECTED manual method (UK bank transfer, InstaPay, Vodafone Cash,
              Egyptian bank transfer), which opens /billing/manual-payment with that method already chosen.
              Automatic gateways (Fawaterak, Whop, Stripe, PayPal) never show a manual-proof action. */}
          <div className="flex items-center justify-center gap-2 rounded-xl border border-border bg-surface px-3 py-2.5 text-xs text-muted">
            <ShieldCheck className="h-4 w-4 text-success-strong" /> Encrypted, secure checkout
          </div>
        </aside>
      </section>
    </main>
  );
}

/**
 * Terminal checkout block. Says which restriction applies, what it means for this learner specifically,
 * and gives them the ways out (a package that does fit, or a human on WhatsApp). A toast would not carry
 * any of that. Access the learner already owns is an understandable entitlement restriction - nothing was
 * charged, no order was created - never the generic "order could not be prepared".
 */
function PlanBlockedScreen({
  block,
  course,
  professionLabel,
  catalogHref,
}: {
  block: PlanBlock;
  course: string;
  professionLabel: string | null;
  /** Ads funnel: every "back" goes to the ads packages, never into the learner catalogue or cart. */
  catalogHref?: string;
}) {
  const registeredAs = professionLabel
    ? `Your account is registered as ${professionLabel}.`
    : 'Your account has no profession set yet.';

  let title: string;
  let explanation: string;
  let help: string;
  let browseLabel = 'Browse packages for my profession';
  let browseHref = '/catalog';
  const owned = block.kind === 'owned';

  if (block.kind === 'cart') {
    // Nothing was charged and nothing was removed: the cart is exactly as the learner left it.
    title = "These items can't be bought together";
    explanation = 'Nothing was charged and your cart has not changed. Remove one of them from your cart and check out again, or message us and we will help you pick the right combination.';
    help = 'Ask us which to keep';
    browseLabel = 'Back to my cart';
    browseHref = '/cart';
  } else if (block.kind === 'owned') {
    title = block.code === 'tutor_book_already_owned'
      ? 'You already have Tutor Book access'
      : 'You already have this on your account';
    explanation = block.code === 'tutor_book_already_owned'
      ? 'This package includes The Tutor Book, which your account already has, so we have not created a payment and nothing was charged. Choose the same course without the Tutor Book, or message us and we will help you pick the right option.'
      : 'This item is already active on your account, so we have not created a payment and nothing was charged. If you think this is wrong, message us and we will check your access.';
    help = 'Ask us about my access';
    browseLabel = 'Choose a different package';
  } else if (block.kind === 'ineligible') {
    title = 'This add-on is not available on your current enrolment';
    explanation = 'This add-on needs an active enrolment that includes it. Nothing was charged. Choose a package that fits your enrolment, or message us and we will point you to the right one.';
    help = 'Ask us about this add-on';
    browseLabel = 'Browse packages';
  } else if (block.code === 'profession_mismatch') {
    title = 'This package is for a different profession';
    explanation = `${registeredAs} Every package is built around one profession, so the videos and materials you would get here would not match your exam. Pick a package for your profession, or message us on WhatsApp if your profession is recorded incorrectly — we can change it for you.`;
    help = 'Ask us to change my profession';
  } else {
    title = 'This package has no content for your profession yet';
    explanation = `${registeredAs} We have not finished building this package's content for your profession, so we cannot sell it to you yet. Message us on WhatsApp — we will tell you when it is ready, or point you at a package that already fits.`;
    help = 'Ask us about this package';
  }

  if (catalogHref) {
    browseHref = catalogHref;
    if (block.kind === 'cart') browseLabel = 'Back to packages';
  }

  return (
    <main className="page-safe-frame bg-background-light text-navy">
      <div className="mx-auto max-w-2xl px-4 py-8 sm:px-6 sm:py-12">
        <Link href={catalogHref ?? '/catalog'} className="inline-flex items-center gap-1 text-sm font-medium text-muted hover:text-navy">
          <ArrowLeft className="h-4 w-4" /> {catalogHref ? 'Back to packages' : 'Back to catalogue'}
        </Link>

        <div
          className={cn(
            'mt-6 rounded-2xl border p-6 shadow-sm',
            owned ? 'border-info/30 bg-info/10' : 'border-warning/30 bg-warning/10',
          )}
        >
          <div className="flex items-start gap-3">
            {owned ? (
              <ShieldCheck className="mt-0.5 h-6 w-6 flex-none text-info" aria-hidden="true" />
            ) : (
              <AlertTriangle className="mt-0.5 h-6 w-6 flex-none text-warning-strong" aria-hidden="true" />
            )}
            <div>
              <h1 className="text-xl font-semibold">{title}</h1>
              {course ? <p className="mt-1 text-sm font-medium text-navy">{course}</p> : null}
              {owned ? null : <p className="mt-3 text-sm leading-6 text-navy">{block.message}</p>}
              <p className="mt-3 text-sm leading-6 text-navy">{explanation}</p>
            </div>
          </div>

          <div className="mt-6 flex flex-wrap gap-3">
            <Button asChild>
              <Link href={browseHref}>{browseLabel}</Link>
            </Button>
            <ContactSupportWhatsAppButton
              variant="outline"
              label={help}
              help={course ? { items: [{ name: course }] } : undefined}
            />
          </div>
        </div>
      </div>
    </main>
  );
}

/**
 * The order could not be priced (a genuine failure, not an entitlement restriction). The payment categories stay
 * visible below it - one failing lookup never removes a route - and the learner gets the real reason, a retry and a human.
 */
function QuoteProblem({
  message,
  course,
  onRetry,
  catalogHref,
}: {
  message: string | null;
  course: string;
  onRetry: () => void;
  catalogHref?: string;
}) {
  return (
    <div role="alert" className="mb-4 rounded-xl border border-warning/30 bg-warning/10 p-4 text-sm text-navy">
      <p className="font-semibold">We couldn&apos;t prepare this order</p>
      <p className="mt-1">{message || 'Something went wrong while pricing your order. Nothing was charged.'}</p>
      <div className="mt-3 flex flex-wrap gap-2">
        <Button size="sm" onClick={onRetry}>Try again</Button>
        <Button asChild size="sm" variant="outline">
          <Link href={catalogHref ?? '/catalog'}>{catalogHref ? 'Back to packages' : 'Back to catalogue'}</Link>
        </Button>
        <ContactSupportWhatsAppButton
          variant="outline"
          label="Ask us for help"
          help={course ? { items: [{ name: course }] } : undefined}
        />
      </div>
    </div>
  );
}

/** Brand-forward display for the method picker: the title always names the gateway
 *  (Stripe / PayPal) rather than a generic "Credit or debit card". */
function methodBrand(method: PaymentMethodOption): { title: string; subtitle: string } {
  switch (method.name) {
    case 'whop':
      return { title: 'Whop', subtitle: 'Pay on this page — cards and wallets' };
    case 'fawaterak':
      return { title: 'Fawaterak', subtitle: 'Secure card checkout in an on-page window' };
    case 'paypal':
      return { title: 'PayPal', subtitle: 'Pay with your PayPal balance or card' };
    case 'stripe':
      return { title: 'Stripe', subtitle: 'Credit or debit card — Visa, Mastercard, Amex' };
    case 'checkoutcom':
      return { title: 'Checkout.com', subtitle: 'Credit or debit card' };
    case 'paymob':
      return { title: 'Paymob', subtitle: 'Card & local wallets' };
    case 'paytabs':
      return { title: 'PayTabs', subtitle: 'Card & local payment methods' };
    default:
      return {
        title: method.label || method.name,
        subtitle: method.mode === 'embedded' ? 'Pay on this page' : 'Secure hosted checkout',
      };
  }
}

function MethodIcon({ iconName, name }: { iconName: string; name?: string }) {
  if (name === 'paypal' || iconName === 'paypal' || iconName === 'wallet') {
    return <Wallet className="h-4 w-4" />;
  }
  // "credit-card" and any unknown hint render the neutral card icon — lucide has no
  // brand marks and the title already names the gateway.
  return <CreditCard className="h-4 w-4" />;
}

function Row({ label, value, strong = false }: { label: string; value: string; strong?: boolean }) {
  return (
    <p className={`flex items-center justify-between gap-3 ${strong ? 'border-t border-border pt-3 text-base font-semibold' : ''}`}>
      <span className="text-muted">{label}</span>
      <span>{value}</span>
    </p>
  );
}

function CheckoutReviewSkeleton() {
  return (
    <main className="page-safe-frame bg-background-light p-4 sm:p-8">
      <div className="mx-auto max-w-4xl space-y-4">
        <Skeleton className="h-24 rounded-lg" />
        <Skeleton className="h-72 rounded-lg" />
      </div>
    </main>
  );
}
