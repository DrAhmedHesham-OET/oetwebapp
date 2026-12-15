/**
 * The intended checkout model (owner incident 2026-10-25). One place decides which payment categories a
 * learner is offered, so a product kind, a gateway priority or a failed gateway can never remove one.
 *
 *   - Three independent categories, ALWAYS shown, for every product (courses, bundles, Tutor Book,
 *     Listening/Reading/Writing/Speaking packages): Pay globally, Pay inside Egypt, UK bank transfer.
 *   - The primary-gateway setting (Whop MAIN / Fawaterak MAIN) controls ONLY the order of the gateways inside a
 *     category and which one is preselected. It never decides whether a category or another gateway exists.
 *   - A category with nothing to pay with right now says so; it is not hidden.
 *
 * `scripts/deploy/verify-pipeline-contract.mjs` (checkoutRouteFailures) fails the build if this file, the
 * checkout page or the route component stops following the model.
 */

/** A region the admin manages gateways for (`GET /v1/billing/payment-gateways?region=`). */
export type PayRegion = 'global' | 'egypt';

/** A payment category on the checkout page. `uk` has no online gateways: it is a bank transfer with proof. */
export type PayRoute = 'global' | 'egypt' | 'uk';

export interface CheckoutRoute {
  id: PayRoute;
  title: string;
  /** Shown when the gateway list has not loaded or is empty. */
  fallbackSubtitle: string;
  /** The admin-managed gateway region behind the category, or null when it has none. */
  gatewayRegion: PayRegion | null;
}

/** Every category, in display order. Never filtered by product, region, priority or gateway health. */
export const CHECKOUT_ROUTES: readonly CheckoutRoute[] = [
  { id: 'global', title: 'Pay globally', fallbackSubtitle: 'Card or wallet (Whop, Fawaterak)', gatewayRegion: 'global' },
  { id: 'egypt', title: 'Pay inside Egypt', fallbackSubtitle: 'InstaPay · Vodafone Cash · bank', gatewayRegion: 'egypt' },
  { id: 'uk', title: 'UK bank transfer', fallbackSubtitle: 'HSBC · Lloyds · Barclays', gatewayRegion: null },
];

export interface GatewayMethod {
  name: string;
  badge?: string | null;
}

export type MethodsByRegion<T extends GatewayMethod = GatewayMethod> = Record<PayRegion, T[]>;

/** The online gateways behind a category, in the admin's order (first = MAIN). Empty for the UK transfer. */
export function methodsForRoute<T extends GatewayMethod>(route: PayRoute, byRegion: MethodsByRegion<T>): T[] {
  const region = CHECKOUT_ROUTES.find((candidate) => candidate.id === route)?.gatewayRegion ?? null;
  return region ? byRegion[region] : [];
}

/** Keeps the learner's own pick (or `?gateway=`) while the category still offers it, else the MAIN gateway. */
export function reconcileSelectedGateway(current: string, methods: readonly GatewayMethod[]): string {
  if (methods.length === 0) return current;
  return current && methods.some((method) => method.name === current) ? current : methods[0]!.name;
}

/** Egyptian learners start on Pay inside Egypt; everyone else on Pay globally. They can always switch. */
export function defaultRouteForRegion(detectedRegion: string | null | undefined): PayRoute {
  return detectedRegion === 'EGYPT' ? 'egypt' : 'global';
}

/** One-line summary of a category: its gateways in the admin's order, then its fixed offline options. */
export function routeSubtitle(gatewayTitles: readonly string[], offline: string | null, fallback: string): string {
  const parts = [...gatewayTitles, ...(offline ? [offline] : [])];
  return parts.length === 0 ? fallback : parts.join(' · ');
}

/**
 * Checkout blocks the backend raises for a restriction on THIS buyer, none of which a retry, a coupon or another
 * payment route can fix. They replace the payment options with an explanation instead of a generic failure.
 */
export type CheckoutRestrictionKind = 'profession' | 'owned' | 'ineligible' | 'cart';

const RESTRICTION_CODES: Record<string, CheckoutRestrictionKind> = {
  profession_mismatch: 'profession',
  content_unavailable_for_profession: 'profession',
  tutor_book_already_owned: 'owned',
  addon_already_owned: 'owned',
  no_eligible_parent: 'ineligible',
  addon_ineligible: 'ineligible',
  addon_incompatible: 'ineligible',
  // A bundle upgrade (pay only the difference) that cannot be priced inside a cart, or a cart mixing currencies.
  cart_item_requires_own_checkout: 'cart',
  cart_currency_mismatch: 'cart',
};

export function classifyCheckoutRestriction(code: string | null | undefined): CheckoutRestrictionKind | null {
  return (code && RESTRICTION_CODES[code]) || null;
}

/** Errors that belong next to the coupon field and must never discard the order that was already prepared. */
export function isCouponErrorCode(code: string | null | undefined): boolean {
  return typeof code === 'string' && code.startsWith('coupon_');
}

/** The one sentence a customer sees when a code they typed cannot be used (owner, 2 Dec 2026): no code name, date or campaign. */
export const INVALID_COUPON_MESSAGE = 'Invalid or expired coupon code.';

/** A code that does not exist or cannot start a redemption now (ended, not yet started, paused, archived or used up). */
export function isInvalidOrExpiredCouponCode(code: string | null | undefined): boolean {
  return code === 'coupon_not_found' || code === 'coupon_expired' || code === 'coupon_inactive'
    || code === 'coupon_paused' || code === 'coupon_not_started' || code === 'coupon_exhausted';
}
