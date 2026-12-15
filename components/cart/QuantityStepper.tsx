'use client';

import { Minus, Plus } from 'lucide-react';

import { MAX_ADDON_QUANTITY, cartItemQuantity, useCartStore, type CartItem } from '@/lib/cart/cart-store';

/**
 * Quantity control for an add-on line (owner brief 13 Nov 2026: "additional quantities of the same item").
 * A course package is always one, so it shows nothing. Never removes the line: Remove does that.
 */
export function QuantityStepper({ item }: { item: CartItem }) {
  const setQuantity = useCartStore((state) => state.setQuantity);
  if (item.kind !== 'addon') return null;
  const quantity = cartItemQuantity(item);
  const button = 'inline-flex h-11 w-11 items-center justify-center rounded-lg border border-border bg-surface text-navy hover:bg-background-light disabled:opacity-40';
  return (
    <div className="mt-2 inline-flex items-center gap-2" role="group" aria-label={`Quantity of ${item.name}`}>
      <button
        type="button"
        className={button}
        aria-label="Decrease quantity"
        disabled={quantity <= 1}
        onClick={() => setQuantity(item.code, quantity - 1)}
      >
        <Minus className="h-4 w-4" aria-hidden="true" />
      </button>
      <span className="min-w-6 text-center text-sm font-semibold tabular-nums text-navy" aria-live="polite">{quantity}</span>
      <button
        type="button"
        className={button}
        aria-label="Increase quantity"
        disabled={quantity >= MAX_ADDON_QUANTITY}
        onClick={() => setQuantity(item.code, quantity + 1)}
      >
        <Plus className="h-4 w-4" aria-hidden="true" />
      </button>
    </div>
  );
}
