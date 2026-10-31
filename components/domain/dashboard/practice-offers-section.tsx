'use client';

import Link from 'next/link';
import { useQuery } from '@tanstack/react-query';
import { ArrowRight, ShoppingCart, Sparkles } from 'lucide-react';
import { fetchPracticeOffers, type PracticeOffer } from '@/lib/api/performance';
import { queryKeys } from '@/lib/query/keys';
import { useAddToCart } from '@/lib/cart/use-add-to-cart';
import { formatMoney } from '@/lib/money';
import { StruckPrice } from '@/components/domain/catalog/struck-price';

/**
 * "Improve Your OET Practice": the three live-catalogue assessment products (Quick Check, Exam Prep Pro, OET Mastery) with
 * the CURRENT admin-managed price, plus one link to the Individual Skill Packages. It replaces the Writing-letter add-on
 * wall. The server decides what shows: a paper-based candidate, a package the learner already owns and anything made
 * redundant by an unlimited entitlement are never offered. The call to action only adds to the ordinary cart, so every
 * payment and eligibility rule of the checkout still applies. No price is written in this file.
 */
export function PracticeOffersSection({ userId, enabled }: { userId: string; enabled: boolean }) {
  const { addToCart } = useAddToCart();
  const query = useQuery({
    queryKey: queryKeys.dashboard.practiceOffers(userId),
    queryFn: fetchPracticeOffers,
    // A purchase changes ownership at once; the price is admin-managed and may change at any time.
    staleTime: 0,
    refetchOnMount: 'always',
    enabled,
  });
  const offers = query.data;

  // Nothing to say until the server has answered, and nothing to say when it says nothing is relevant. A failed load is
  // silent too: this card is a recommendation, never a reason to alarm a learner.
  if (!offers || !offers.eligible) return null;
  if (offers.products.length === 0 && !offers.showSkillPackages) return null;

  const add = (product: PracticeOffer) => addToCart({
    code: product.code,
    kind: 'addon',
    name: product.name,
    price: product.price,
    currency: product.currency,
  });

  return (
    <section
      id="boost"
      aria-labelledby="practice-offers-heading"
      data-testid="practice-offers-section"
      className="mt-4 rounded-2xl border border-border bg-surface px-4 py-4 shadow-sm sm:px-5"
    >
      <div className="flex items-center gap-2">
        <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
          <Sparkles className="h-4 w-4" aria-hidden="true" />
        </span>
        <h2 id="practice-offers-heading" className="text-sm font-bold text-navy">
          Improve Your OET Practice
        </h2>
      </div>

      {offers.products.length > 0 ? (
        <ul className="mt-3 grid grid-cols-1 gap-3 sm:grid-cols-3">
          {offers.products.map((product) => (
            <li
              key={product.code}
              data-testid={`practice-offer-${product.code}`}
              className="flex min-w-0 flex-col rounded-xl border border-border bg-background-light p-3"
            >
              <p className="break-words text-sm font-bold text-navy">{product.name}</p>
              <p className="mt-0.5 flex items-baseline gap-2 text-lg font-extrabold tabular-nums text-navy">
                {formatMoney(product.price, { currency: product.currency })}
                {product.originalPrice != null && product.originalPrice > product.price ? (
                  <StruckPrice className="text-xs font-semibold">
                    {formatMoney(product.originalPrice, { currency: product.currency })}
                  </StruckPrice>
                ) : null}
              </p>
              {product.tagline ? <p className="mt-0.5 flex-1 text-xs text-muted">{product.tagline}</p> : <span className="flex-1" />}
              <button
                type="button"
                onClick={() => add(product)}
                className="mt-3 inline-flex min-h-11 w-full items-center justify-center gap-1.5 rounded-xl bg-primary px-3 py-2 text-sm font-semibold text-white transition-colors hover:bg-primary-dark focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-1"
              >
                <ShoppingCart className="h-4 w-4" aria-hidden="true" /> Add to cart
              </button>
            </li>
          ))}
        </ul>
      ) : null}

      {offers.showSkillPackages ? (
        <Link
          href={offers.skillPackagesHref}
          className="mt-3 inline-flex min-h-11 items-center gap-1.5 rounded-xl px-1 text-sm font-bold text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          Individual Skill Packages: Listening, Reading, Writing and Speaking <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
        </Link>
      ) : null}
    </section>
  );
}
