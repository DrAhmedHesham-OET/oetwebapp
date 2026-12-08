'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import { ShoppingCart } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Skeleton } from '@/components/ui/skeleton';
import { formatPrice } from '@/lib/catalog-presentation';
import {
  TUTOR_BOOK_DEFAULT_HEADLINE,
  TUTOR_BOOK_OFFER_PACKAGES_HREF,
  fetchTutorBookOffer,
  type TutorBookOfferStatus,
} from '@/lib/api/tutor-book-offer';

const TILES = [
  { title: 'Listening', text: 'Interactive computer-based exams' },
  { title: 'Reading', text: 'Interactive computer-based exams' },
  { title: 'Writing', text: 'Case notes and model answers' },
  { title: 'Speaking', text: 'Role-play practice cards' },
] as const;

/**
 * The Tutor Book "Digital edition coming soon" promotion (owner brief v1.2, 8 Dec 2026, section 04). It sells the EXISTING £45
 * Tutor Book package through the Subscriptions & Packages page (never the subscriber add-on, whose price is not shown here); a paid
 * order from it records locked digital access once per learner. Nothing digital opens from this page: the computer-based edition is
 * a preview until the owner releases it. The price is the live package price; the headline is an admin setting.
 */
export default function TutorBookPromoPage() {
  const [offer, setOffer] = useState<TutorBookOfferStatus | null>(null);
  const [loading, setLoading] = useState(true);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    let active = true;
    fetchTutorBookOffer()
      .then((status) => {
        if (active) setOffer(status);
      })
      .catch(() => {
        if (active) setFailed(true);
      })
      .finally(() => {
        if (active) setLoading(false);
      });
    return () => {
      active = false;
    };
  }, []);

  const headline = offer?.headline?.trim() || TUTOR_BOOK_DEFAULT_HEADLINE;
  const price = offer?.price != null ? formatPrice(offer.price, offer.currency ?? 'GBP') : null;

  return (
    <div className="mx-auto max-w-3xl">
      <Card padding="lg" className="space-y-6 text-center">
        <div className="space-y-3">
          <span className="inline-flex items-center rounded-full bg-primary/10 px-4 py-1 text-xs font-bold uppercase tracking-wide text-primary dark:text-violet-300">
            Digital edition coming soon
          </span>
          <h1 className="text-3xl font-bold tracking-tight text-navy sm:text-4xl">The Tutor Book</h1>
          <p className="text-base font-semibold text-navy">{headline}</p>
          <p className="text-xl font-bold text-primary dark:text-violet-300">Reimagined. Redesigned. Going Digital.</p>
          <p className="text-lg font-semibold text-navy">More Recall-Based Exams</p>
          <p className="text-sm text-muted">Designed for healthcare professionals preparing for the OET.</p>
        </div>

        <ul className="grid gap-3 sm:grid-cols-2">
          {TILES.map((tile) => (
            <li key={tile.title} className="rounded-2xl border border-border bg-background-light px-4 py-3">
              <p className="font-semibold text-primary dark:text-violet-300">{tile.title}</p>
              <p className="text-sm text-muted">{tile.text}</p>
            </li>
          ))}
        </ul>

        <div className="space-y-4 border-t border-border pt-6">
          <h2 className="text-xl font-bold text-navy">Buy Now. Unlock Digital Access at Launch.</h2>
          <p className="mx-auto max-w-xl text-sm text-navy">
            Get the current paper edition today and receive access to the upcoming computer-based edition when it launches, at no
            additional charge for digital access.
          </p>

          {loading ? (
            <div className="mx-auto max-w-sm space-y-3">
              <Skeleton className="mx-auto h-10 w-24" />
              <Skeleton className="h-11 w-full" />
            </div>
          ) : offer?.digitalReserved ? (
            <InlineAlert variant="success" live="polite" className="mx-auto max-w-xl text-start">
              Your digital access is reserved. It unlocks on your account when the computer-based edition launches.
            </InlineAlert>
          ) : offer?.ownsTutorBook ? (
            <InlineAlert variant="info" live="polite" className="mx-auto max-w-xl text-start">
              You already have the Tutor Book. Digital access for earlier Tutor Book buyers will be announced separately.
            </InlineAlert>
          ) : offer && !offer.offerOpen ? null : (
            <div className="mx-auto max-w-sm space-y-3">
              {price ? <p className="text-4xl font-bold tabular-nums text-navy">{price}</p> : null}
              <Button asChild fullWidth size="lg">
                <Link href={TUTOR_BOOK_OFFER_PACKAGES_HREF}>
                  <ShoppingCart className="h-4 w-4" aria-hidden="true" />
                  {price ? `Buy the Tutor Book - ${price}` : 'Buy the Tutor Book'}
                </Link>
              </Button>
              {failed ? (
                <p className="text-xs text-muted">The price is shown on the next page.</p>
              ) : null}
            </div>
          )}

          <p className="text-xs text-muted">Digital edition coming soon. Launch date to be announced.</p>
        </div>
      </Card>
    </div>
  );
}
