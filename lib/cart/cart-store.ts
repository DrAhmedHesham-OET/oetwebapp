import { create } from 'zustand';
import { persist } from 'zustand/middleware';
import { registerResettable } from '@/lib/stores/registry';

/**
 * Client-side shopping cart (Zustand + localStorage persistence).
 *
 * Each line is a DISTINCT product; quantity is fixed at 1 (no steppers — add
 * the same code twice and it is a no-op). A cart holds ANY number of independent
 * course packages (`plan`) and add-ons (owner brief 14 Nov 2026): nothing is ever
 * swapped or dropped when another is added, and every line stays until the learner
 * removes it. Whether two packages genuinely overlap is decided by the server when
 * the quote is made (`cart_plans_incompatible`), which explains it. Checkout maps
 * these lines onto the existing `/v1/billing/checkout-sessions` contract in
 * `lib/cart/checkout.ts`.
 */
export interface CartItem {
  code: string;
  kind: 'plan' | 'addon';
  name: string;
  price: number;
  currency: string;
}

export type AddItemResult =
  | { status: 'added' }
  | { status: 'duplicate' };

interface CartState {
  items: CartItem[];
  drawerOpen: boolean;
  addItem: (item: CartItem) => AddItemResult;
  removeItem: (code: string) => void;
  clear: () => void;
  openDrawer: () => void;
  closeDrawer: () => void;
  reset: () => void;
}

export const useCartStore = create<CartState>()(
  persist(
    (set, get) => ({
      items: [],
      drawerOpen: false,

      addItem: (item) => {
        const { items } = get();
        if (items.some((existing) => existing.code === item.code)) {
          return { status: 'duplicate' };
        }
        set({ items: [...items, item] });
        return { status: 'added' };
      },

      removeItem: (code) => set((state) => ({
        items: state.items.filter((existing) => existing.code !== code),
      })),

      clear: () => set({ items: [] }),
      openDrawer: () => set({ drawerOpen: true }),
      closeDrawer: () => set({ drawerOpen: false }),
      reset: () => set({ items: [], drawerOpen: false }),
    }),
    {
      name: 'oet-cart-store',
      partialize: (state) => ({ items: state.items }),
    },
  ),
);

// Purge in-memory state AND the persisted localStorage entry on logout, so
// the next user on a shared device never sees the previous user's cart.
registerResettable(() => {
  useCartStore.getState().reset();
  useCartStore.persist.clearStorage();
});

// The cart drawer only exists on pages that mount a `CartNavButton`. A page without one must send "View cart"
// to the /cart page instead of flipping a flag nothing renders (a stale open flag was what reopened the drawer
// on the next catalogue page). Tracked as a module-level count: it never needs to re-render anything.
let drawerHosts = 0;

export function registerCartDrawerHost(): () => void {
  drawerHosts += 1;
  return () => {
    drawerHosts = Math.max(0, drawerHosts - 1);
  };
}

export function hasCartDrawerHost(): boolean {
  return drawerHosts > 0;
}

export function useCartItems(): CartItem[] {
  return useCartStore((state) => state.items);
}

export function useCartCount(): number {
  return useCartStore((state) => state.items.length);
}

export function useCartSubtotal(): number {
  return useCartStore((state) => state.items.reduce((sum, item) => sum + item.price, 0));
}
