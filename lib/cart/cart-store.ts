import { create } from 'zustand';
import { persist } from 'zustand/middleware';
import { registerResettable } from '@/lib/stores/registry';

/**
 * Client-side shopping cart (Zustand + localStorage persistence).
 *
 * Each line is a DISTINCT product. A cart holds ANY number of independent course
 * packages (`plan`, always one each) and add-ons (a quantity of 1 to 99 each)
 * (owner briefs 13-14 Nov 2026, "Unrestricted cart"): nothing is ever swapped,
 * blocked or dropped because another item is in the cart, and every line stays
 * until the learner removes it. Adding an add-on that is already there is "one
 * more". Checkout maps these lines onto the existing `/v1/billing/checkout-sessions`
 * contract in `lib/cart/checkout.ts` (a code repeated N times is a quantity of N).
 */
export interface CartItem {
  code: string;
  kind: 'plan' | 'addon';
  name: string;
  price: number;
  currency: string;
  /** Add-ons only: how many of this item the buyer wants (default 1). A course package is always one. */
  quantity?: number;
}

export const MAX_ADDON_QUANTITY = 99;

/** The number of units of a line (a course package is always 1). */
export function cartItemQuantity(item: CartItem): number {
  return item.kind === 'addon' ? Math.min(MAX_ADDON_QUANTITY, Math.max(1, Math.floor(item.quantity ?? 1))) : 1;
}

/** The line's price for its quantity. */
export function cartItemTotal(item: CartItem): number {
  return item.price * cartItemQuantity(item);
}

export type AddItemResult =
  | { status: 'added' }
  | { status: 'duplicate' }
  | { status: 'quantity_increased'; quantity: number };

interface CartState {
  items: CartItem[];
  drawerOpen: boolean;
  addItem: (item: CartItem) => AddItemResult;
  /** Sets an add-on's quantity (1 to 99). Never removes the line: use removeItem for that. */
  setQuantity: (code: string, quantity: number) => void;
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
        const existing = items.find((line) => line.code === item.code);
        if (existing) {
          // Adding the same add-on again is "one more", never a refusal; a course package is always exactly one.
          if (existing.kind !== 'addon') return { status: 'duplicate' };
          const quantity = Math.min(MAX_ADDON_QUANTITY, cartItemQuantity(existing) + cartItemQuantity(item));
          set({ items: items.map((line) => (line.code === item.code ? { ...line, quantity } : line)) });
          return { status: 'quantity_increased', quantity };
        }
        set({ items: [...items, item] });
        return { status: 'added' };
      },

      setQuantity: (code, quantity) => set((state) => ({
        items: state.items.map((line) => (
          line.code === code && line.kind === 'addon'
            ? { ...line, quantity: Math.min(MAX_ADDON_QUANTITY, Math.max(1, Math.floor(quantity) || 1)) }
            : line
        )),
      })),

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
  return useCartStore((state) => state.items.reduce((sum, item) => sum + cartItemQuantity(item), 0));
}

export function useCartSubtotal(): number {
  return useCartStore((state) => state.items.reduce((sum, item) => sum + cartItemTotal(item), 0));
}
