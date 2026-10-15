'use client';

// Ultimate OET Course presentation (owner developer brief, 15 Oct 2026). One component family, three storefront
// surfaces (/subscriptions card, /catalog card, detail drawer), so the exact copy and the premium treatment can
// never drift between them. Existing white rounded card, lavender chips, green left ticks and purple Add to cart;
// subtle gold border + crown stamp only. The stamp never covers the price or the title.

import { CheckCircle2, Crown, ShoppingCart } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { cardClassName } from '@/components/ui/card';
import { cn } from '@/lib/utils';
import { formatPrice } from '@/lib/catalog-presentation';
import type { WebsitePackage } from '@/lib/catalog-website-packages';

/** Badge + disclaimer, verbatim from the brief (page 7). */
export const ULTIMATE_BADGE = 'Ultimate Premium';
export const ULTIMATE_DISCLAIMER = 'Computer-Based Exams Only';
export const ULTIMATE_TAGLINE = 'One course. Everything included.';
export const ULTIMATE_PRICE_CAPTION = 'One-time payment';
export const ULTIMATE_TERM = '12 Months Full Premium Access';

/**
 * The lines the brief wants bold on every breakpoint: the three unlimited website-assessment lines (acceptance 04),
 * plus the two finite headline lines the mockups bold (3 personal letters, 12 months).
 */
export function isUltimatePriorityLine(line: string): boolean {
  const text = line.trim().toLowerCase();
  return text.startsWith('unlimited ') || text.includes('personally assessed') || text.startsWith('12 months');
}

/** The leading "Computer-Based Exams Only." of the description is bold (acceptance 03: also at the start of the copy). */
function DescriptionWithDisclaimer({ description }: { description: string }) {
  const lead = `${ULTIMATE_DISCLAIMER}.`;
  if (description.startsWith(lead)) {
    return (
      <p className="text-sm leading-relaxed text-muted">
        <strong className="font-bold text-navy">{lead}</strong>
        {description.slice(lead.length)}
      </p>
    );
  }
  // An admin rewrote the copy without the disclaimer: the disclaimer still opens the description.
  return (
    <p className="text-sm leading-relaxed text-muted">
      <strong className="font-bold text-navy">{lead}</strong> {description}
    </p>
  );
}

export function UltimateStamp({ className }: { className?: string }) {
  return (
    <span
      className={cn(
        'inline-flex max-w-full items-center gap-1.5 rounded-full border border-gold/70 bg-gold/15 px-3 py-1 text-xs font-bold uppercase tracking-wide text-gold-fg',
        className,
      )}
    >
      <Crown className="h-4 w-4 shrink-0" aria-hidden="true" />
      <span className="truncate">{ULTIMATE_BADGE}</span>
    </span>
  );
}

export function UltimateDisclaimerChip({ className }: { className?: string }) {
  return (
    <span
      className={cn(
        'inline-flex max-w-full items-center rounded-lg bg-lavender px-2.5 py-1 text-xs font-bold text-primary-dark',
        className,
      )}
    >
      {ULTIMATE_DISCLAIMER}
    </span>
  );
}

/** Left-aligned English ticks, even inside an Arabic (RTL) interface. */
export function UltimateFeatureList({ features }: { features: readonly string[] }) {
  return (
    <ul dir="ltr" className="space-y-2 text-left text-sm text-navy">
      {features.map((feature, index) => (
        <li key={`${index}-${feature}`} className="flex items-start gap-2.5">
          <CheckCircle2 className="mt-0.5 h-5 w-5 flex-none text-success-strong" aria-hidden="true" />
          <span className={cn('min-w-0 break-words', isUltimatePriorityLine(feature) && 'font-bold')}>{feature}</span>
        </li>
      ))}
    </ul>
  );
}

/**
 * "Detail view / accordion" (brief page 7): full inclusions, digital vs human distinction, year-long access terms,
 * supported professions, service conditions and what is NOT in the offer, before checkout.
 */
export function UltimateDetails({
  profession,
  priceLabel,
  className,
}: {
  profession?: string;
  /** The live, formatted price (for example "£220"): never hard-coded, so an admin price change shows here too. */
  priceLabel?: string;
  className?: string;
}) {
  return (
    <details className={cn('group rounded-xl border border-border bg-background-light px-3 py-2 text-sm text-navy', className)}>
      <summary className="min-h-11 cursor-pointer select-none py-2 font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary">
        Full details before checkout
      </summary>
      <div dir="ltr" className="space-y-4 pb-2 text-left leading-relaxed text-muted">
        <section>
          <h4 className="font-bold text-navy">Digital practice - unlimited</h4>
          <p>
            Computer-based Listening and Reading practice, Writing assessments and live virtual patient Speaking
            assessments on the website. No credits are deducted. Anti-abuse controls may protect against bots and
            account sharing.
          </p>
        </section>
        <section>
          <h4 className="font-bold text-navy">Personal support - finite, tracked separately</h4>
          <ul className="list-disc space-y-1 ps-5">
            <li>Exactly three separate Writing letters personally assessed by Dr Ahmed Hesham.</li>
            <li>One private Speaking session with an expert tutor - one booking, not unlimited human sessions.</li>
          </ul>
        </section>
        <section>
          <h4 className="font-bold text-navy">Course, TutorBook and chatbot</h4>
          <p>
            The complete A-Z OET course with every included lesson, recorded session, strategy and course resource,
            the complete 2026 TutorBook of Recalls for all four skills, personalised study plans and priority
            support. The Super Intelligent OET Chatbot gives 24/7 guidance on the website; it is not a human tutor
            and does not imply a tutor is always available.
          </p>
        </section>
        <section>
          <h4 className="font-bold text-navy">Access and professions</h4>
          <p>
            {ULTIMATE_PRICE_CAPTION}
            {priceLabel ? `: ${priceLabel}` : ''}. {ULTIMATE_TERM}, from the date of purchase.
            {profession ? ` This package serves ${profession} candidates` : ' Five professions are supported'}
            {profession
              ? ' with profession-specific course materials, role-plays and grading routes.'
              : ': Medicine, Nursing, Pharmacy, Physiotherapy and Modified Allied Health Profession, each with its own materials, role-plays and grading routes.'}
          </p>
        </section>
        <section className="rounded-lg border-s-4 border-gold bg-gold/10 px-3 py-2">
          <h4 className="font-bold text-gold-fg">Not included in this offer</h4>
          <p>
            No &quot;Until You Pass&quot; promise; no extra three-month retake extension; no unlimited human
            corrections or unlimited human speaking sessions.
          </p>
        </section>
      </div>
    </details>
  );
}

export interface UltimatePackageCardProps {
  pkg: WebsitePackage;
  price: number;
  currency: string;
  owned: boolean;
  highlighted: boolean;
  onAddToCart: () => void;
}

export function UltimatePackageCard({ pkg, price, currency, owned, highlighted, onAddToCart }: UltimatePackageCardProps) {
  const [professionChip, ...otherChips] = pkg.metaChips;
  return (
    <article
      id={`pkg-${pkg.code}`}
      data-package-code={pkg.code}
      className={cn(
        cardClassName({ padding: 'none' }),
        'flex h-full min-w-0 scroll-mt-24 flex-col overflow-hidden border-gold/70 ring-1 ring-gold/30 transition-shadow',
        highlighted && 'ring-2 ring-primary shadow-clinical',
      )}
    >
      <div className="flex h-full min-w-0 flex-col gap-4 p-4 sm:p-5">
        <div className="flex flex-wrap items-start justify-between gap-x-3 gap-y-2">
          <UltimateStamp />
          <div className="ms-auto shrink-0 text-end">
            <div className="text-3xl font-extrabold leading-none tabular-nums text-navy">{formatPrice(price, currency)}</div>
            <div className="mt-1 text-2xs font-semibold uppercase tracking-wider text-muted">{ULTIMATE_PRICE_CAPTION}</div>
          </div>
        </div>

        <div className="min-w-0">
          <h3 className="break-words text-xl font-extrabold leading-snug text-navy">{pkg.name}</h3>
          <div className="mt-2 flex flex-wrap gap-1.5">
            {professionChip ? (
              <span className="inline-flex max-w-full items-center rounded-full bg-background-light px-2.5 py-0.5 text-2xs font-semibold text-navy">
                {professionChip}
              </span>
            ) : null}
            {otherChips.map((chip, index) => (
              <span
                key={`${index}-${chip}`}
                className={cn(
                  'inline-flex max-w-full items-center rounded-full px-2.5 py-0.5 text-2xs font-semibold',
                  index === otherChips.length - 1 ? 'bg-gold/15 text-gold-fg' : 'bg-background-light text-navy',
                )}
              >
                {chip}
              </span>
            ))}
          </div>
          <div className="mt-3">
            <UltimateDisclaimerChip />
          </div>
        </div>

        {pkg.description ? <DescriptionWithDisclaimer description={pkg.description} /> : null}

        {pkg.features.length > 0 ? <UltimateFeatureList features={pkg.features} /> : null}

        {pkg.bestFor ? (
          <p className="whitespace-pre-line rounded-xl bg-background-light px-3 py-2 text-sm text-navy">
            <span className="font-bold">Best for:</span> {pkg.bestFor}
          </p>
        ) : null}

        <p className="text-center text-sm font-extrabold uppercase tracking-wide text-primary">{ULTIMATE_TAGLINE}</p>

        <UltimateDetails profession={professionChip} priceLabel={formatPrice(price, currency)} />

        <div className="mt-auto pt-1">
          {owned ? (
            <span className="inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-control bg-success/10 px-4 py-2.5 text-sm font-semibold text-success-strong">
              <CheckCircle2 className="h-4 w-4" aria-hidden="true" /> Active on your account
            </span>
          ) : (
            <Button fullWidth onClick={onAddToCart}>
              <ShoppingCart className="h-4 w-4" aria-hidden="true" /> Add to cart
            </Button>
          )}
        </div>
      </div>
    </article>
  );
}
