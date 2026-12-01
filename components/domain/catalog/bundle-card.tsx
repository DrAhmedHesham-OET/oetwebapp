'use client';

import Link from 'next/link';
import { ArrowUpCircle, CheckCircle2, ShoppingCart, Sparkles } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { cardClassName } from '@/components/ui/card';
import { cn } from '@/lib/utils';
import { formatPrice } from '@/lib/catalog-presentation';
import { bundleUpgradeCheckoutHref } from '@/lib/api/catalog-bundles';
import type { BundleExamFormat, BundleIncludedItem, CatalogBundle } from '@/lib/types/catalog-bundles';
import { renderEmphasis } from './emphasis';
import { isUltimatePackageCode } from '@/lib/catalog-website-packages';
import { ULTIMATE_FRAME_CLASS, ULTIMATE_HIGHLIGHT_CLASS, UltimateGiftBadge, UltimateStamp } from './ultimate-package';
import { WebsiteAddOnCta } from './website-add-on-cta';

const GIFT_SUFFIX = /\s*\(\s*(?:free\s+)?gift\s*\)\s*$/i;

// The human service and the included book/companion/gift read in bold, so what a person does for the candidate is never
// mistaken for an automated website assessment (final v4 brief, 29 Oct 2026).
const HUMAN_SERVICE_KEYS: ReadonlySet<string> = new Set(['personal_letters', 'private_session', 'tutorbook', 'basic_english', 'sami']);

/**
 * "Website Practice Included" (a website line has a count) or "Unlimited Website Practice" (a website line is unlimited), the
 * same wording on every course card; null when the bundle carries no website practice at all.
 */
export function websitePracticeBadge(bundle: CatalogBundle): string | null {
  const website = bundle.included.filter((item) => item.key.startsWith('website_'));
  if (website.length === 0) return null;
  return website.some((item) => item.value === 'unlimited') ? 'Unlimited Website Practice' : 'Website Practice Included';
}

/**
 * The next relevant offer under a course card (Final Master brief, 30 Oct 2026), one consistent wording: Full Course to "Upgrade to
 * Complete" (TutorBook included), Complete to "Upgrade to Ultimate" (unlimited website practice), Crash Essential to the 5 personal
 * Writing letters tier, Crash + Letters to "Add TutorBook". The difference is the list-price gap of the next tier and links to that
 * tier's own card; Ultimate and the top Crash tier have nothing further to offer, so nothing is shown (an already-unlimited
 * entitlement is never sold again).
 */
export function upgradeNudge(bundle: CatalogBundle): { label: string; detail: string; toCode: string; difference: number } | null {
  const next = bundle.upgrades[0];
  if (!next) return null;
  if (next.toCode.startsWith('full-tutorbook-')) {
    return { label: 'Upgrade to Complete', detail: 'TutorBook included', toCode: next.toCode, difference: next.difference };
  }
  if (next.toCode.startsWith('ultimate-')) {
    return { label: 'Upgrade to Ultimate', detail: 'unlimited eligible website practice', toCode: next.toCode, difference: next.difference };
  }
  if (next.toCode === 'crash-letters') {
    return { label: 'Upgrade to Full Crash + 5 Personal Writing Assessments', detail: '5 personal Writing letters', toCode: next.toCode, difference: next.difference };
  }
  if (next.toCode === 'crash-complete') {
    return { label: 'Add TutorBook', detail: 'Full Crash + 5 Personal Assessments + TutorBook', toCode: next.toCode, difference: next.difference };
  }
  return null;
}

/** The lines shown for the learner's exam format. Nothing is synthesised: a missing line is simply not listed. */
export function includedForFormat(bundle: CatalogBundle, format: BundleExamFormat): BundleIncludedItem[] {
  return bundle.included.filter((item) => item.formats.includes(format));
}

/** True when the bundle carries personal Writing letters (the Crash tiers with letters get the Writing website CTA). */
export function bundleHasPersonalLetters(bundle: CatalogBundle): boolean {
  return bundle.included.some(
    (item) => item.key === 'personal_letters' && typeof item.value === 'number' && item.value > 0,
  );
}

export function formatAccessMonths(months: number): string {
  // Ultimate reads "1 year access" on every surface (owner spec 1 Dec 2026, QA-18/QA-20).
  if (months === 12) return '1 year access';
  return `${months} ${months === 1 ? 'month' : 'months'} access`;
}

function IncludedLine({ item }: { item: BundleIncludedItem }) {
  const gift = GIFT_SUFFIX.test(item.label);
  const label = gift ? item.label.replace(GIFT_SUFFIX, '') : item.label;
  const value = item.value === 'unlimited' ? 'Unlimited' : typeof item.value === 'number' ? String(item.value) : null;
  return (
    <li className="flex items-start gap-2.5">
      <CheckCircle2 className="mt-0.5 h-5 w-5 flex-none text-success-strong" aria-hidden="true" />
      <span className="min-w-0 break-words">
        {value ? <span className="font-bold tabular-nums">{value} </span> : null}
        <span className={cn(HUMAN_SERVICE_KEYS.has(item.key) ? 'font-bold' : !value && 'font-semibold')}>{label}</span>
        {gift ? <UltimateGiftBadge className="ms-2" /> : null}
        {item.detail ? (
          <span
            className={cn(
              'mt-0.5 block text-xs leading-relaxed text-muted',
              HUMAN_SERVICE_KEYS.has(item.key) ? 'font-semibold' : 'font-normal',
            )}
          >
            {item.detail}
          </span>
        ) : null}
      </span>
    </li>
  );
}

export interface BundleCardProps {
  bundle: CatalogBundle;
  format: BundleExamFormat;
  /** The card is the family's Recommended tier: violet gradient accent, badge, slightly larger and raised. */
  hero: boolean;
  /** The signed-in learner holds exactly this bundle. */
  owned: boolean;
  /** Briefly highlighted after a deep link from the website (/subscriptions?package=<code>). */
  highlighted?: boolean;
  /** The learner's held bundle can be upgraded to this card: show the difference instead of the full price. */
  upgradeFrom?: { name: string; difference: number } | null;
  /** The bundle's own upgrade options (shown on a held card). */
  showUpgrades: boolean;
  /** The learner holds another course and this card is not an upgrade from it: say it is a new purchase at the full price. */
  newPurchaseNote?: boolean;
  /** The catalogue could not be refreshed: prices may be stale, so the action is withheld. */
  disabled: boolean;
  onAdd: (bundle: CatalogBundle) => void;
}

export function BundleCard({
  bundle,
  format,
  hero,
  highlighted,
  owned,
  upgradeFrom,
  showUpgrades,
  newPurchaseNote = false,
  disabled,
  onAdd,
}: BundleCardProps) {
  const lines = includedForFormat(bundle, format);
  const badgeLabel = bundle.badge || (bundle.recommended || hero ? 'Recommended' : null);
  const price = formatPrice(bundle.price, bundle.currency);
  const [headline] = bundle.description.split('\n');
  const practiceBadge = websitePracticeBadge(bundle);
  // Ultimate carries the permanent gold frame and crown badge in every profession (Final Master brief, 30 Oct 2026).
  const ultimate = isUltimatePackageCode(bundle.code);
  const nudge = upgradeNudge(bundle);
  return (
    <article
      id={`bundle-${bundle.code}`}
      data-bundle-code={bundle.code}
      data-hero={hero ? 'true' : undefined}
      className={cn(
        cardClassName({ padding: 'none' }),
        'flex h-full min-w-0 scroll-mt-24 flex-col overflow-hidden transition-shadow',
        hero &&
          'border-primary/40 bg-gradient-to-b from-lavender/70 via-surface to-surface shadow-clinical ring-2 ring-primary/30 lg:-translate-y-2 lg:scale-[1.02]',
        ultimate && ULTIMATE_FRAME_CLASS,
        highlighted && (ultimate ? ULTIMATE_HIGHLIGHT_CLASS : 'shadow-clinical ring-4 ring-primary'),
      )}
    >
      {hero && badgeLabel ? (
        <div className="flex items-center justify-center gap-1.5 bg-primary px-3 py-1.5 eyebrow text-white dark:bg-primary-700">
          <Sparkles className="h-3.5 w-3.5" aria-hidden="true" /> {badgeLabel}
        </div>
      ) : null}

      <div className={cn('flex h-full min-w-0 flex-col gap-4 p-4 sm:p-5', hero && 'lg:pb-6')}>
        <div className="flex flex-wrap items-start justify-between gap-x-3 gap-y-2">
          <div className="min-w-0">
            {ultimate ? <UltimateStamp className="mb-1.5" /> : null}
            {!hero && !ultimate && badgeLabel ? (
              <span className="mb-1.5 inline-flex items-center rounded-full border border-primary/20 bg-lavender px-2.5 py-0.5 text-2xs font-bold uppercase tracking-wide text-primary-dark">
                {badgeLabel}
              </span>
            ) : null}
            <h3 className={cn('break-words font-extrabold leading-snug text-navy', hero ? 'text-xl' : 'text-lg')}>
              {bundle.name}
            </h3>
            <p className="mt-1 text-xs font-semibold text-muted">{formatAccessMonths(bundle.accessMonths)}</p>
            {practiceBadge ? (
              <span
                data-practice-badge="true"
                className="mt-2 inline-flex items-center rounded-full bg-success/10 px-2.5 py-0.5 text-2xs font-bold uppercase tracking-wide text-success-strong"
              >
                {practiceBadge}
              </span>
            ) : null}
          </div>
          <div className="ms-auto shrink-0 text-end">
            <div className={cn('font-extrabold leading-none tabular-nums text-navy', hero ? 'text-4xl' : 'text-3xl')}>
              {price}
            </div>
            <div className="mt-1 text-2xs font-semibold uppercase tracking-wider text-muted">One-time payment</div>
          </div>
        </div>

        {bundle.description ? (
          <p className="whitespace-pre-line text-sm leading-relaxed text-muted">
            {/* The first line is the headline copy; any further lines keep the regular weight. The benefit phrases the
                API marks as **bold** are rendered bold. */}
            {bundle.description.includes('\n') ? (
              <>
                <span className="font-semibold text-navy">{renderEmphasis(headline)}</span>
                {renderEmphasis(bundle.description.slice(headline.length))}
              </>
            ) : (
              renderEmphasis(bundle.description)
            )}
          </p>
        ) : null}

        {lines.length > 0 ? (
          <ul dir="ltr" className="space-y-2 text-left text-sm text-navy" aria-label={`Included in ${bundle.name}`}>
            {lines.map((item, index) => (
              <IncludedLine key={`${index}-${item.key}`} item={item} />
            ))}
          </ul>
        ) : null}

        {bundle.bestFor ? (
          <p dir="ltr" className="rounded-xl bg-background-light px-3 py-2 text-left text-sm text-navy">
            <span className="font-bold">Best for:</span> {bundle.bestFor}
          </p>
        ) : null}

        {owned && showUpgrades && bundle.upgrades.length > 0 ? (
          <div className="rounded-xl border border-primary/20 bg-lavender/40 px-3 py-3">
            <p className="text-xs font-bold uppercase tracking-wide text-primary-dark">Upgrade available</p>
            <ul className="mt-2 space-y-2">
              {bundle.upgrades.map((upgrade) => (
                <li key={upgrade.toCode}>
                  <Button asChild variant="outline" size="sm" fullWidth>
                    <Link href={bundleUpgradeCheckoutHref(upgrade.toCode)}>
                      <ArrowUpCircle className="h-4 w-4" aria-hidden="true" />
                      <span className="min-w-0 break-words text-start">
                        Upgrade to {upgrade.toName} for {formatPrice(upgrade.difference, bundle.currency)}
                      </span>
                    </Link>
                  </Button>
                </li>
              ))}
            </ul>
          </div>
        ) : null}

        {!owned && !upgradeFrom && nudge ? (
          <a
            href={`#bundle-${nudge.toCode}`}
            data-upgrade-nudge={nudge.toCode}
            className="flex items-start gap-2 rounded-xl border border-primary/15 bg-lavender/40 px-3 py-2.5 text-xs text-navy focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
          >
            <ArrowUpCircle className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
            <span className="min-w-0">
              <span className="font-bold text-primary">{nudge.label}</span>: {nudge.detail}, {formatPrice(nudge.difference, bundle.currency)} more.
            </span>
          </a>
        ) : null}

        {bundle.family === 'crash' && bundleHasPersonalLetters(bundle) ? (
          <WebsiteAddOnCta kind="writing" href={bundle.addOnLinks.writing} />
        ) : null}

        <div className="mt-auto pt-1">
          {owned ? (
            <span className="inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-control bg-success/10 px-4 py-2.5 text-sm font-semibold text-success-strong">
              <CheckCircle2 className="h-4 w-4" aria-hidden="true" /> Active on your account
            </span>
          ) : upgradeFrom ? (
            disabled ? (
              <Button fullWidth disabled variant={hero ? 'primary' : 'outline'}>
                <ArrowUpCircle className="h-4 w-4" aria-hidden="true" /> Upgrade
              </Button>
            ) : (
              <>
                <Button asChild fullWidth variant={hero ? 'primary' : 'outline'}>
                  <Link href={bundleUpgradeCheckoutHref(bundle.code)}>
                    <ArrowUpCircle className="h-4 w-4" aria-hidden="true" />
                    Upgrade for {formatPrice(upgradeFrom.difference, bundle.currency)}
                  </Link>
                </Button>
                <p className="mt-2 text-center text-xs text-muted">
                  From {upgradeFrom.name}: you pay only the difference.
                </p>
              </>
            )
          ) : (
            <>
              <Button fullWidth disabled={disabled} onClick={() => onAdd(bundle)} variant={hero ? 'primary' : 'outline'}>
                <ShoppingCart className="h-4 w-4" aria-hidden="true" /> Add to cart
              </Button>
              {newPurchaseNote ? (
                <p className="mt-2 text-center text-xs text-muted">New purchase at the full price. No upgrade credit applies.</p>
              ) : null}
            </>
          )}
        </div>
      </div>
    </article>
  );
}
