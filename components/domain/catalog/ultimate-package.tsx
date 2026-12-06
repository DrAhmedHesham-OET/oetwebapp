'use client';

// Ultimate OET Course presentation (owner developer brief, 15 Oct 2026). One component family, three storefront
// surfaces (/subscriptions card, /catalog card, detail drawer), so the exact copy and the premium treatment can
// never drift between them. Existing white rounded card, lavender chips, green left ticks and purple Add to cart;
// subtle gold border + crown stamp only. The stamp never covers the price or the title.

import { CheckCircle2, Crown, Gift, ShoppingCart } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { cardClassName } from '@/components/ui/card';
import { cn } from '@/lib/utils';
import { isPaperEligibleProfession } from '@/lib/billing/exam-format';
import { formatPrice } from '@/lib/catalog-presentation';
import type { WebsitePackage } from '@/lib/catalog-website-packages';
import { AccessText } from './access-text';

/**
 * Badge text. The former always-visible "Computer-Based Exams Only" chip is gone (28 Oct 2026): the Ultimate course
 * supports Paper-Based candidates too, and the Paper / Computer choice now lives in the course selector above the cards.
 */
export const ULTIMATE_BADGE = 'Ultimate Premium';

/**
 * The Ultimate GBP 220 course card frame (Final Master brief, 30 Oct 2026): a 3px solid #D4AF37 gold border with a soft gold
 * glow, on EVERY Ultimate card in every profession and on every surface. It is a card frame only (the approved poster art is never
 * touched), it reads on light and dark backgrounds, and the focus / deep-link highlight below it uses an offset primary ring so
 * the two never merge. Use `ULTIMATE_HIGHLIGHT_CLASS` for the highlighted state.
 */
export const ULTIMATE_FRAME_CLASS =
  'border-[3px] border-[#D4AF37] shadow-[0_0_0_1px_rgba(212,175,55,0.35),0_10px_30px_rgba(212,175,55,0.30)]';
export const ULTIMATE_HIGHLIGHT_CLASS = 'ring-4 ring-primary ring-offset-2 ring-offset-surface';
export const ULTIMATE_PRICE_CAPTION = 'One-time payment';
export const ULTIMATE_TERM = '12 Months Full Premium Access';

/**
 * Every included benefit is bold (owner copy cleanup, 17 Oct 2026) except personalised study planning and
 * priority support, which stay regular weight.
 */
export function isUltimatePriorityLine(line: string): boolean {
  return !line.toLowerCase().includes('study plan');
}

/** First line of the description is the headline, the rest is the supporting line. */
function UltimateDescription({ description }: { description: string }) {
  const [headline, ...rest] = description.split('\n');
  const body = rest.join(' ').trim();
  return (
    <div className="space-y-1">
      <p className="text-base font-extrabold leading-snug text-primary">{headline}</p>
      {body ? <p className="text-sm leading-relaxed text-muted">{body}</p> : null}
    </div>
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

/** Small subtle-gold badge beside a gift feature's bold title (owner order 21 Oct 2026). */
export function UltimateGiftBadge({ className }: { className?: string }) {
  return (
    <span
      className={cn(
        'inline-flex items-center gap-1 rounded-full border border-gold/60 bg-gold/10 px-2 py-0.5 align-middle text-2xs font-bold uppercase tracking-wide text-gold-fg',
        className,
      )}
    >
      <Gift className="h-3 w-3 shrink-0" aria-hidden="true" />
      Free gift
    </span>
  );
}

/** "Title — FREE GIFT" (or "— GIFT") marks a gift feature: the title stays bold, the suffix becomes the badge. */
const GIFT_TITLE_SUFFIX = /\s*[—–-]\s*(?:FREE\s+)?GIFT\s*$/i;

export function splitGiftTitle(title: string): { text: string; gift: boolean } {
  const match = GIFT_TITLE_SUFFIX.exec(title);
  return match ? { text: title.slice(0, match.index).trimEnd(), gift: true } : { text: title, gift: false };
}

/** Left-aligned English ticks, even inside an Arabic (RTL) interface. */
export function UltimateFeatureList({ features }: { features: readonly string[] }) {
  return (
    <ul dir="ltr" className="space-y-2 text-left text-sm text-navy">
      {features.map((feature, index) => {
        const [rawTitle, ...rest] = feature.split('\n');
        const sub = rest.join(' ').trim();
        const { text: title, gift } = splitGiftTitle(rawTitle);
        return (
          <li key={`${index}-${feature}`} className="flex items-start gap-2.5">
            <CheckCircle2 className="mt-0.5 h-5 w-5 flex-none text-success-strong" aria-hidden="true" />
            <span className="min-w-0 break-words">
              <span className={cn(isUltimatePriorityLine(title) && 'font-bold')}>{title}</span>
              {gift ? <UltimateGiftBadge className="ms-2" /> : null}
              {sub ? <span className="mt-0.5 block text-xs font-normal leading-relaxed text-muted">{sub}</span> : null}
            </span>
          </li>
        );
      })}
    </ul>
  );
}

/**
 * "Detail view / accordion": what is included, tutor support, access terms and supported professions, before
 * checkout. Positive copy only; usage policies live in the Terms & Conditions.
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
          <h4 className="font-bold text-navy">Unlimited practice on the website</h4>
          <p>
            {/* Paper-Based is Medicine and Nursing only (product rule 5 Dec 2026): another profession's card never mentions it. */}
            {!profession || isPaperEligibleProfession(profession)
              ? 'Writing assessments and live virtual patient Speaking assessments on the website, plus Listening and Reading practice for Computer-Based candidates (Paper-Based candidates get the paper-oriented Listening and Reading resources). No credits are deducted.'
              : 'Writing assessments and live virtual patient Speaking assessments on the website, plus Listening and Reading practice. No credits are deducted.'}
          </p>
        </section>
        <section>
          <h4 className="font-bold text-navy">Exclusive Personalised Tutor Support</h4>
          <ul className="list-disc space-y-1 ps-5">
            <li>5 Writing letters personally assessed by Dr Ahmed Hesham.</li>
            <li>1 Private Speaking Session with an Expert Tutor.</li>
          </ul>
        </section>
        <section>
          <h4 className="font-bold text-navy">Course, TutorBook and chatbot</h4>
          <p>
            The complete A–Z OET course with every lesson, session and resource, the complete 2026 OET TutorBook of
            Recalls, personalised study planning and priority support. Your Super Intelligent OET Chatbot gives
            24/7 personalised guidance on the website.
          </p>
          <p className="mt-2">
            The Full Basic English Course is included as a free gift for every candidate, with all its video lessons
            and learning materials. It opens automatically when you buy, with no extra payment or request, and stays
            available for the full 12 months.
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
  /** Overrides `pkg-<code>` for a second copy of the package placed in another section (ids must stay unique). */
  domId?: string;
  onAddToCart: () => void;
}

export function UltimatePackageCard({ pkg, price, currency, owned, highlighted, domId, onAddToCart }: UltimatePackageCardProps) {
  const [professionChip, ...otherChips] = pkg.metaChips;
  return (
    <article
      id={domId ?? `pkg-${pkg.code}`}
      data-package-code={pkg.code}
      className={cn(
        cardClassName({ padding: 'none' }),
        'flex h-full min-w-0 scroll-mt-24 flex-col overflow-hidden transition-shadow',
        ULTIMATE_FRAME_CLASS,
        highlighted && ULTIMATE_HIGHLIGHT_CLASS,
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
                <AccessText text={chip} isChip />
              </span>
            ))}
          </div>
        </div>

        {pkg.description ? <UltimateDescription description={pkg.description} /> : null}

        {pkg.features.length > 0 ? <UltimateFeatureList features={pkg.features} /> : null}

        {pkg.bestFor ? (
          <p className="whitespace-pre-line rounded-xl bg-background-light px-3 py-2 text-sm text-navy">
            <span className="font-bold">Best for:</span> {pkg.bestFor}
          </p>
        ) : null}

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
