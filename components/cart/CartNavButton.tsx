'use client';

import { useEffect } from 'react';
import { usePathname } from 'next/navigation';

import { CartIcon } from './CartIcon';
import { CartDrawer } from './CartDrawer';
import { registerCartDrawerHost, useCartStore } from '@/lib/cart/cart-store';

/**
 * Header-mount cart affordance: the badge icon (as a button) plus its
 * drawer, both bound to the client cart store. Drop this into any page's
 * nav actions to get add-to-cart chrome with zero prop wiring.
 *
 * The drawer opens only when the learner opens it. It is closed on every
 * route change (and on mount), so a drawer left open on one page can never
 * reappear on the next one — the Subscriptions & Packages <-> cart loop
 * reported on 13 Nov 2026 (CART-UX-04), including mobile back navigation.
 */
export function CartNavButton() {
  const pathname = usePathname();
  const drawerOpen = useCartStore((state) => state.drawerOpen);
  const openDrawer = useCartStore((state) => state.openDrawer);
  const closeDrawer = useCartStore((state) => state.closeDrawer);

  // Tells the add-to-cart toast that "View cart" can open the drawer on this page.
  useEffect(() => registerCartDrawerHost(), []);

  useEffect(() => {
    closeDrawer();
  }, [pathname, closeDrawer]);

  return (
    <>
      <CartIcon asButton onClick={openDrawer} />
      <CartDrawer open={drawerOpen} onClose={closeDrawer} />
    </>
  );
}
