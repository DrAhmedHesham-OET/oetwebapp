'use client';

import { useEffect, useState } from 'react';
import { ArrowRight, Gift } from 'lucide-react';
import { fetchFreeTrialPublicOffer, type FreeTrialPublicOffer } from '@/lib/api/free-trial';

/**
 * The one-time Free Practice Trial on the ads landing page (owner specification of 8 Dec 2026): shown only while the trial is live
 * and the administrator's public banner switch is on. It never replaces the packages; it is one more way in.
 */
export function AdsFreeTrialBanner() {
  const [offer, setOffer] = useState<FreeTrialPublicOffer | null>(null);

  useEffect(() => {
    let cancelled = false;
    fetchFreeTrialPublicOffer()
      .then((next) => { if (!cancelled) setOffer(next); })
      .catch(() => { /* The banner is optional; the page works without it. */ });
    return () => { cancelled = true; };
  }, []);

  if (!offer?.live) return null;

  return (
    <section aria-labelledby="ads-free-trial-title" className="border-b border-primary/20 bg-gradient-to-r from-lavender via-surface to-lavender">
      <div className="mx-auto flex max-w-6xl flex-wrap items-center justify-between gap-4 px-4 py-5 sm:px-6">
        <div className="flex min-w-0 items-start gap-3">
          <Gift className="mt-0.5 h-7 w-7 shrink-0 text-primary" aria-hidden="true" />
          <div className="min-w-0">
            <h2 id="ads-free-trial-title" className="text-lg font-extrabold text-navy sm:text-xl">{offer.headline}</h2>
            <p className="mt-1 text-sm text-muted">{offer.text}</p>
            <p className="mt-1 text-xs font-semibold text-navy">
              {offer.costs.map((cost) => `${cost.label} ${cost.cost} credits`).join(' · ')}
            </p>
          </div>
        </div>
        <a
          href={offer.signUpUrl}
          className="inline-flex min-h-11 items-center gap-2 rounded-xl bg-primary px-5 text-sm font-extrabold text-white transition hover:bg-primary-dark active:scale-[0.97] dark:bg-primary-700"
        >
          Start free <ArrowRight className="h-4 w-4" aria-hidden="true" />
        </a>
      </div>
    </section>
  );
}
