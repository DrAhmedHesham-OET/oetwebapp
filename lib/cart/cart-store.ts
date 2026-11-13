import { create } from 'zustand';
import { persist } from 'zustand/middleware';
import { registerResettable } from '@/lib/stores/registry';

/**
 * Client-side shopping cart (Zustand + localStorage persistence).
 *
 * Each line is a DISTINCT product; quantity is fixed at 1 (no steppers — add
 * the same code twice and it is a no-op). One order holds at most one `plan`
 * line (the checkout quote has one primary price plus add-ons): a second plan
 * is NEVER swapped in silently — `addItem` reports a `plan_conflict`, leaves
 * the cart as it was, and the caller explains it (owner handover 13 Nov 2026,
 * CART-UX-04). Checkout maps these lines onto the existing
 * `/v1/billing/checkout-sessions` contract in `lib/cart/checkout.ts`.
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
  | { status: 'duplicate' }
  | { status: 'plan_conflict'; existing: CartItem };

interface CartState {
  items: CartItem[];
  drawerOpen: boolean;
  addItem: (item: CartItem) => AddItemResult;
  /** Explicit, learner-confirmed swap of the one plan line. Never called implicitly. */
  replacePlan: (item: CartItem) => void;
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
        if (item.kind === 'plan') {
          const existingPlan = items.find((existing) => existing.kind === 'plan');
          if (existingPlan) return { status: 'plan_conflict', existing: existingPlan };
        }
        set({ items: [...items, item] });
        return { status: 'added' };
      },

      replacePlan: (item) => set((state) => {
        const index = state.items.findIndex((existing) => existing.kind === 'plan');
        if (index === -1) return { items: [...state.items, item] };
        const next = state.items.slice();
        next[index] = item;
        return { items: next };
      }),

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
