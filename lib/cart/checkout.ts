import { cartItemQuantity, type CartItem } from './cart-store';

/**
 * Builds the `/checkout/review` URL for the current cart.
 *
 * The cart hands its selected items to the shared checkout review page, which
 * owns the payment-route UI (Pay globally / Egypt, Stripe / PayPal / bank
 * transfer), the live quote + countdown, and the actual checkout-session
 * creation. This keeps ONE professional checkout surface for both the cart and
 * the single-item "buy now" deep links, instead of the cart silently
 * redirecting to a hosted portal.
 *
 * Mapping onto the express checkout contract: the first plan (if any) is the
 * primary `priceId`; every other line - further course packages as well as
 * add-ons - is a repeated `addOnCodes` param (the server tells a plan code from
 * an add-on code). A code repeated N times is a quantity of N. With no plan, the
 * first add-on is the primary and its quantity is the `quantity` param. The
 * backend quote builder composes them into one multi-item quote: one payment,
 * and each course package keeps its own subscription (owner briefs 13-14 Nov 2026).
 */
export function buildCheckoutReviewHref(
  items: CartItem[],
  couponCode?: string | null,
): string {
  const params = new URLSearchParams();

  const primary = items.find((item) => item.kind === 'plan') ?? items[0];
  params.set('quantity', primary && primary.kind === 'addon' ? String(cartItemQuantity(primary)) : '1');
  if (primary) {
    params.set('productType', primary.kind === 'plan' ? 'plan_purchase' : 'addon_purchase');
    params.set('priceId', primary.code);
  }
  for (const item of items) {
    if (item === primary) continue;
    for (let unit = 0; unit < cartItemQuantity(item); unit += 1) params.append('addOnCodes', item.code);
  }

  const coupon = couponCode?.trim();
  if (coupon) params.set('couponCode', coupon);

  return `/checkout/review?${params.toString()}`;
}
