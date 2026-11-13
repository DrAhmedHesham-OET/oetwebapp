'use client';

import { useSyncExternalStore } from 'react';

/**
 * "Continue shopping" target (owner handover 13 Nov 2026, CART-UX-04).
 *
 * The page the learner last added something from is remembered for the browser session, so the cart can send
 * them back to exactly that catalogue page. It is a plain path (never an absolute URL), is never the cart or
 * checkout itself (that would be the cart <-> catalogue loop this fixes), and falls back to Subscriptions &
 * Packages. Nothing here touches the cart lines.
 */
const STORAGE_KEY = 'oet-continue-shopping';
export const DEFAULT_SHOPPING_HREF = '/subscriptions';

/** Pages a learner shops on. Continue shopping from one of these simply closes the cart. */
const STOREFRONT_PATHS = ['/subscriptions', '/catalog', '/ai-packages'];
/** Never a "continue shopping" target: they are the cart / checkout side of the flow. */
const NON_SHOPPING_PREFIXES = ['/cart', '/checkout', '/sign-in', '/billing'];

export function isStorefrontPath(pathname: string | null | undefined): boolean {
  if (!pathname) return false;
  return STOREFRONT_PATHS.some((path) => pathname === path || pathname.startsWith(`${path}/`));
}

function isSafeShoppingPath(path: unknown): path is string {
  if (typeof path !== 'string' || !path.startsWith('/') || path.startsWith('//') || path.includes('\\')) return false;
  return !NON_SHOPPING_PREFIXES.some(
    (prefix) => path === prefix || path.startsWith(`${prefix}/`) || path.startsWith(`${prefix}?`),
  );
}

/** Remember the page an item was just added from (best effort: storage can be blocked). */
export function rememberShoppingPage(path: string): void {
  if (!isSafeShoppingPath(path)) return;
  try {
    window.sessionStorage.setItem(STORAGE_KEY, path);
    window.dispatchEvent(new Event('oet-continue-shopping'));
  } catch {
    // Private window / blocked storage: Continue shopping falls back to Subscriptions & Packages.
  }
}

export function readContinueShoppingHref(): string {
  try {
    const stored = window.sessionStorage.getItem(STORAGE_KEY);
    if (isSafeShoppingPath(stored)) return stored;
  } catch {
    // fall through to the default
  }
  return DEFAULT_SHOPPING_HREF;
}

function subscribe(onChange: () => void): () => void {
  window.addEventListener('oet-continue-shopping', onChange);
  window.addEventListener('storage', onChange);
  return () => {
    window.removeEventListener('oet-continue-shopping', onChange);
    window.removeEventListener('storage', onChange);
  };
}

/** The catalogue path to return to. Server render and first paint use the default, so there is no hydration mismatch. */
export function useContinueShoppingHref(): string {
  return useSyncExternalStore(subscribe, readContinueShoppingHref, () => DEFAULT_SHOPPING_HREF);
}
