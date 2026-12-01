'use client';

import { X } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { compareCards, type AdsCard } from '@/lib/ads-funnel/cards';

/** Two eligible cards side by side (owner spec v1.2 page 6). Built from the same card data, never a second copy. */
export function AdsCompare({
  cards,
  format,
  onClear,
  onSelect,
}: {
  cards: [AdsCard, AdsCard];
  format: string | null;
  onClear: () => void;
  onSelect: (card: AdsCard) => void;
}) {
  const rows = compareCards(cards[0], cards[1], format);
  return (
    <section aria-labelledby="ads-compare-title" className="rounded-card border border-primary/30 bg-surface p-4 shadow-sm sm:p-5">
      <div className="flex items-start justify-between gap-3">
        <h3 id="ads-compare-title" className="text-lg font-semibold text-navy">Compare packages</h3>
        <button
          type="button"
          onClick={onClear}
          className="inline-flex items-center gap-1 rounded-control px-2 py-1 text-sm font-medium text-muted hover:text-navy"
        >
          <X className="h-4 w-4" aria-hidden="true" /> Clear
        </button>
      </div>
      <div className="mt-3 overflow-x-auto">
        <table className="w-full min-w-[32rem] border-collapse text-left text-sm">
          <thead>
            <tr className="border-b border-border">
              <th scope="col" className="w-1/3 py-2 pr-3 font-semibold text-muted">Included</th>
              {cards.map((card) => (
                <th key={card.code} scope="col" className="py-2 pr-3 align-bottom font-bold text-navy">{card.name}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.label} className="border-b border-border/70">
                <th scope="row" className="py-2 pr-3 font-medium text-navy">{row.label}</th>
                <td className="py-2 pr-3 tabular-nums text-navy">{row.values[0]}</td>
                <td className="py-2 pr-3 tabular-nums text-navy">{row.values[1]}</td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <td />
              {cards.map((card) => (
                <td key={card.code} className="pt-3 pr-3">
                  <Button size="sm" onClick={() => onSelect(card)}>Select</Button>
                </td>
              ))}
            </tr>
          </tfoot>
        </table>
      </div>
      <p className="mt-2 text-xs text-muted">Open &quot;View full details&quot; on a card for every condition of that package.</p>
    </section>
  );
}
