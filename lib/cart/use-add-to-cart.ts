'use client';

import { useCallback, useState } from 'react';
import { usePathname, useRouter } from 'next/navigation';

import { useAuth } from '@/contexts/auth-context';
import { toast } from '@/components/ui/toaster';
import { hasCartDrawerHost, useCartStore, type CartItem } from './cart-store';
import { rememberShoppingPage } from './continue-shopping';

const TOAST_MS = 8000;

/**
 * `addToCart` — the single entry point every storefront CTA should call
 * instead of pushing straight to `/checkout/review`. Redirects signed-out
 * visitors to sign-in (preserving the current path), otherwise adds the item
 * to the client cart and tells the learner what happened.
 *
 * Owner handover 13 Nov 2026 (CART-UX-04): adding NEVER opens the cart or goes
 * to checkout. The learner stays on the page they are shopping on, sees a small
 * confirmation with "Continue shopping" / "View cart", and the cart badge
 * updates. The cart opens only when they choose to open it, and checkout starts
 * only from "Proceed to checkout". An item is never replaced silently: a second
 * course package is explained (and swapped only if the learner says so).
 */
export function useAddToCart() {
  const router = useRouter();
  const pathname = usePathname();
  const { isAuthenticated, loading } = useAuth();
  const [pending, setPending] = useState(false);

  const addToCart = useCallback(
    (item: CartItem) => {
      if (loading) return;
      if (!isAuthenticated) {
        const next = pathname || '/';
        router.push(`/sign-in?next=${encodeURIComponent(next)}`);
        return;
      }

      // The drawer lives on pages that mount a cart button; anywhere else "View cart" opens the cart page.
      const openCart = () => {
        if (hasCartDrawerHost()) useCartStore.getState().openDrawer();
        else router.push('/cart');
      };
      const continueShopping = { label: 'Continue shopping', onClick: () => undefined };

      setPending(true);
      try {
        // Remember this page so the cart's "Continue shopping" returns here.
        rememberShoppingPage(`${pathname || '/'}${window.location.search}`);

        const store = useCartStore.getState();
        const result = store.addItem(item);

        if (result.status === 'added') {
          const count = useCartStore.getState().items.length;
          toast.success('Added to cart', {
            description: `${item.name} · ${count} ${count === 1 ? 'item' : 'items'} in your cart`,
            duration: TOAST_MS,
            action: { label: 'View cart', onClick: openCart },
            cancel: continueShopping,
          });
        } else if (result.status === 'duplicate') {
          toast.info('Already in your cart', {
            description: item.name,
            duration: TOAST_MS,
            action: { label: 'View cart', onClick: openCart },
            cancel: continueShopping,
          });
        } else {
          // One order holds one course package plus any add-ons: say so, keep the cart as it is, and let the
          // learner choose to swap instead of swapping behind their back.
          toast.warning(`${result.existing.name} is already in your cart`, {
            description: `One order holds one course package plus any add-ons, so ${item.name} was not added and nothing was removed.`,
            duration: TOAST_MS + 4000,
            action: {
              label: 'Replace package',
              onClick: () => {
                useCartStore.getState().replacePlan(item);
                toast.success(`Switched to ${item.name}`, {
                  duration: TOAST_MS,
                  action: { label: 'View cart', onClick: openCart },
                  cancel: continueShopping,
                });
              },
            },
            cancel: { label: 'View cart', onClick: openCart },
          });
        }
      } finally {
        setPending(false);
      }
    },
    [isAuthenticated, loading, pathname, router],
  );

  return { addToCart, pending };
}
