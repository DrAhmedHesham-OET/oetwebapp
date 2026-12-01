'use client';

import { useId, useState } from 'react';
import { AnimatePresence, motion } from 'motion/react';
import { ChevronDown, Crown, Sparkles } from 'lucide-react';
import { PackageBenefitList } from '@/components/domain/catalog/package-benefits';
import { PackageDescription } from '@/components/domain/catalog/access-text';
import { Button } from '@/components/ui/button';
import type { AdsCardLabel } from '@/lib/api/ads-funnel';
import { formatAdsPrice, type AdsCard } from '@/lib/ads-funnel/cards';
import { cardBenefits } from '@/lib/catalog-benefits';
import { cn } from '@/lib/utils';

const BADGE_TEXT: Record<Exclude<AdsCardLabel, 'recommended' | 'ultimate'>, string> = {
  best_value: 'Best value',
  recall_based: 'Recall-based practice',
  bundle: 'Bundle',
};

/**
 * One product card (owner spec v1.2 pages 6 and 16): name, price + access shown once, concise left-aligned green
 * checks with exact quantities, one "Best for" line, one "Select package" action and "View full details" on demand.
 * Recommended is a full-width purple band, Ultimate a gold crown band; every other label is a small badge.
 */
export function AdsPackageCard({
  card,
  compareSelected,
  compareDisabled,
  onToggleCompare,
  onSelect,
}: {
  card: AdsCard;
  compareSelected: boolean;
  compareDisabled: boolean;
  onToggleCompare: () => void;
  onSelect: () => void;
}) {
  const [open, setOpen] = useState(false);
  const detailsId = useId();
  const compareId = useId();
  const concise = cardBenefits(card.features, 6);
  const rest = card.features.filter((line) => !concise.includes(line));
  const hasDetails = rest.length > 0 || Boolean(card.description) || Boolean(card.formatLine);
  const isUltimate = card.label === 'ultimate';
  const isRecommended = card.label === 'recommended';
  // Compared directly (not through isUltimate/isRecommended): TS only narrows `card.label` on a direct check.
  const smallBadge = card.label && card.label !== 'ultimate' && card.label !== 'recommended' ? BADGE_TEXT[card.label] : null;
  // Plain arithmetic on the price shown, never a different offer: total / whole months of access, rounded up to the cent.
  const months = card.product.accessDays && card.product.accessDays >= 60 ? Math.round(card.product.accessDays / 30.4) : 0;
  const perMonth = months > 1 ? formatAdsPrice(Math.ceil((card.product.displayPrice / months) * 100) / 100, card.product.displayCurrency) : null;

  return (
    <article
      className={cn(
        'flex h-full min-w-0 flex-col overflow-hidden rounded-card border bg-surface text-left shadow-sm transition duration-300 hover:-translate-y-1 hover:shadow-[0_26px_50px_-24px_rgba(76,29,149,0.38)]',
        isUltimate ? 'border-gold ring-2 ring-gold/50' : isRecommended ? 'border-primary ring-2 ring-primary/30' : 'border-border',
      )}
      aria-label={card.name}
    >
      {isRecommended ? (
        <div className="flex items-center justify-center gap-1.5 bg-primary px-3 py-1.5 text-xs font-bold uppercase tracking-[0.14em] text-white dark:bg-primary-700">
          <Sparkles className="h-3.5 w-3.5" aria-hidden="true" /> Recommended
        </div>
      ) : null}
      {isUltimate ? (
        <div className="flex items-center justify-center gap-1.5 bg-gold px-3 py-1.5 text-xs font-bold uppercase tracking-[0.14em] text-navy dark:text-slate-900">
          <Crown className="h-4 w-4" aria-hidden="true" /> Ultimate
        </div>
      ) : null}

      <div className="flex flex-1 flex-col p-5">
        {smallBadge ? (
          <span className="mb-2 inline-flex w-fit rounded-full bg-lavender px-2.5 py-0.5 text-2xs font-bold uppercase tracking-wide text-primary">
            {smallBadge}
          </span>
        ) : null}
        <h3 className="text-lg font-bold leading-snug text-navy">{card.name}</h3>
        <p className="mt-2 flex flex-wrap items-baseline gap-x-2">
          <span className="text-3xl font-extrabold tracking-tight tabular-nums text-navy">{card.price}</span>
          {card.access ? <span className="rounded-full bg-success/10 px-2.5 py-0.5 text-xs font-bold text-success-strong">{card.access}</span> : null}
        </p>
        {perMonth ? <p className="mt-1 text-xs text-muted">About {perMonth} a month</p> : null}

        {concise.length > 0 ? <PackageBenefitList features={concise} className="mt-4" /> : null}

        {card.bestFor ? (
          <p className="mt-4 text-sm text-navy">
            <span className="font-bold">Best for: </span>
            {card.bestFor}
          </p>
        ) : null}

        <AnimatePresence initial={false}>
          {open ? (
            <motion.div
              id={detailsId}
              initial={{ height: 0, opacity: 0 }}
              animate={{ height: 'auto', opacity: 1 }}
              exit={{ height: 0, opacity: 0 }}
              transition={{ duration: 0.2 }}
              className="overflow-hidden"
            >
              <div className="mt-4 space-y-3 border-t border-border pt-4">
                {card.description ? <PackageDescription text={card.description} className="text-sm leading-relaxed text-muted" /> : null}
                {card.formatLine ? (
                  <p className="text-sm text-navy">
                    <span className="font-bold">Format: </span>
                    {card.formatLine}
                  </p>
                ) : null}
                {rest.length > 0 ? <PackageBenefitList features={rest} /> : null}
              </div>
            </motion.div>
          ) : null}
        </AnimatePresence>

        <div className="mt-auto space-y-3 pt-5">
          <Button fullWidth onClick={onSelect}>
            Select package
          </Button>
          <div className="flex items-center justify-between gap-3">
            {hasDetails ? (
              <button
                type="button"
                className="inline-flex items-center gap-1 text-sm font-semibold text-primary underline-offset-4 hover:underline"
                aria-expanded={open}
                aria-controls={detailsId}
                onClick={() => setOpen((value) => !value)}
              >
                {open ? 'Hide full details' : 'View full details'}
                <ChevronDown className={cn('h-4 w-4 transition-transform', open && 'rotate-180')} aria-hidden="true" />
              </button>
            ) : (
              <span />
            )}
            <label htmlFor={compareId} className={cn('inline-flex items-center gap-2 text-sm text-muted', compareDisabled && !compareSelected && 'opacity-50')}>
              <input
                id={compareId}
                type="checkbox"
                className="h-4 w-4 accent-primary"
                checked={compareSelected}
                disabled={compareDisabled && !compareSelected}
                onChange={onToggleCompare}
              />
              Compare
            </label>
          </div>
        </div>
      </div>
    </article>
  );
}
