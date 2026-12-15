'use client';

import { ArrowRight, CheckCircle2 } from 'lucide-react';
import { cardBenefits, packageHighlight } from '@/lib/catalog-benefits';
import { PackageBenefitList, PackageHighlightBanner, packageHighlightCardClass } from './package-benefits';
import { AccessText, PackageDescription } from './access-text';
import { Card } from '@/components/ui';
import { cn } from '@/lib/utils';
import type { PublicCatalogPlanRow } from '@/lib/types/admin';
import {
  type CatalogCardPresentation,
  type CatalogStorefrontConfig,
  resolveCatalogIcon,
  defaultIconForCategory,
  normalizeAccent,
  planFeatureBullets,
  addOnEnabledFlags,
  professionLabel,
  formatAccessDuration,
  formatPrice,
} from '@/lib/catalog-presentation';
import { isUltimatePackageCode, resolveWebsitePackageByCode, type WebsitePackage } from '@/lib/catalog-website-packages';
import { PREVIOUS_OFFER_BADGE, isLegacyCrashCode } from '@/lib/api/catalog-bundles';
import { ClassicPracticeNote } from './classic-practice-note';
import { ULTIMATE_FRAME_CLASS, UltimateFeatureList, UltimateStamp } from './ultimate-package';
import { WebsiteAddOnCtas } from './website-add-on-cta';

export const CATALOG_ACCENT_TILE: Record<string, string> = {
  primary: 'bg-primary/10 text-primary',
  navy: 'bg-navy/10 text-navy',
  amber: 'bg-warning/10 text-warning-strong',
  blue: 'bg-info/10 text-info',
  indigo: 'bg-lavender text-primary-dark',
  purple: 'bg-lavender text-primary-dark',
  rose: 'bg-danger/10 text-danger-strong',
  emerald: 'bg-success/10 text-success-strong',
  slate: 'bg-background-light text-navy',
};

export interface CatalogPlanCardProps {
  plan: PublicCatalogPlanRow;
  presentation: CatalogCardPresentation;
  config: CatalogStorefrontConfig;
  owned?: boolean;
  /** Package copy with the admin overlay applied; falls back to the static package. */
  websitePackage?: WebsitePackage;
  onSelect: (plan: PublicCatalogPlanRow) => void;
}

export function CatalogPlanCard({
  plan,
  presentation,
  config,
  owned,
  websitePackage: mergedWebsitePackage,
  onSelect,
}: CatalogPlanCardProps) {
  const websitePackage = mergedWebsitePackage ?? resolveWebsitePackageByCode(plan.code);
  const Icon = resolveCatalogIcon(presentation.iconKey) ?? defaultIconForCategory(plan.productCategory);
  const accent = normalizeAccent(presentation.accent, config.accent);
  const tile = CATALOG_ACCENT_TILE[accent] ?? CATALOG_ACCENT_TILE.primary;
  // A custom plan (packageNo <= 0) with no overlay copy yet has empty lists/description: treat those
  // as "no overlay" so the derived bullets, chips and tagline still show.
  const isCustom = websitePackage != null && websitePackage.packageNo <= 0;
  const packageFeatures = websitePackage && !(isCustom && websitePackage.features.length === 0) ? websitePackage.features : undefined;
  const metaChips = websitePackage && !(isCustom && websitePackage.metaChips.length === 0) ? websitePackage.metaChips : undefined;
  const packageDescription = websitePackage && !(isCustom && !websitePackage.description) ? websitePackage.description : undefined;
  // Ultimate OET Course shows every line (the three unlimited lines are the headline), never the 3-bullet teaser.
  const ultimate = isUltimatePackageCode(plan.code);
  const allBullets = packageFeatures ?? planFeatureBullets(plan, presentation);
  const bullets = ultimate ? allBullets : cardBenefits(allBullets);
  const flags = addOnEnabledFlags(plan);
  const tagline = packageDescription ?? presentation.tagline ?? plan.description ?? '';
  const hasDiscount = plan.originalPrice != null && plan.originalPrice > plan.price;
  // The package copy decides; a custom product falls back to its admin Featured switch and label.
  const highlight = !ultimate && websitePackage
    ? packageHighlight(websitePackage)
    : !ultimate && presentation.featured === true
      ? ({ label: presentation.badgeLabel || 'Most popular', tone: 'strong' } as const)
      : null;

  return (
    <Card
      id={`pkg-${plan.code}`}
      hoverable
      padding="none"
      className={cn(
        'flex h-full scroll-mt-24 flex-col overflow-hidden',
        packageHighlightCardClass(highlight),
        ultimate && ULTIMATE_FRAME_CLASS,
      )}
    >
      <PackageHighlightBanner highlight={highlight} />
      <div className="flex h-full min-w-0 flex-col gap-4 p-5">
        <div className="flex items-start justify-between gap-3">
          {ultimate ? (
            <UltimateStamp />
          ) : (
            <div className={cn('flex h-11 w-11 shrink-0 items-center justify-center rounded-2xl', tile)}>
              <Icon className="h-5 w-5" />
            </div>
          )}
          <div className="text-right">
            <div className="text-2xl font-bold text-navy">{formatPrice(plan.price, plan.currency)}</div>
            {hasDiscount ? (
              <div className="text-xs text-muted line-through">was {formatPrice(plan.originalPrice as number, plan.currency)}</div>
            ) : null}
          </div>
        </div>
        <div>
          {isLegacyCrashCode(plan.code) ? (
            <span className="mb-1.5 inline-flex items-center rounded-full bg-warning/10 px-2.5 py-0.5 text-2xs font-semibold text-warning-strong">
              {PREVIOUS_OFFER_BADGE}
            </span>
          ) : null}
          <h3 className="text-lg font-bold leading-snug text-navy">{websitePackage?.name ?? plan.name}</h3>
          <div className="mt-1.5 flex flex-wrap items-center gap-2 eyebrow text-muted">
            {metaChips ? (
              metaChips.map((chip, chipIndex) => <span key={`${chipIndex}-${chip}`}><AccessText text={chip} isChip /></span>)
            ) : (
              <>
                <span>{professionLabel(config, plan.profession)}</span>
                <span aria-hidden="true">·</span>
                <span><AccessText text={formatAccessDuration(plan.accessDurationDays, plan.code)} isChip /></span>
              </>
            )}
          </div>
          {websitePackage && !(isCustom && !websitePackage.category) ? (
            <p className="mt-2 text-xs text-muted">
              <span className="font-semibold text-navy">Category:</span> {websitePackage.category}
            </p>
          ) : null}
          {tagline ? (
            <PackageDescription
              text={tagline}
              className={cn('mt-3 whitespace-pre-line text-sm leading-relaxed text-muted', !ultimate && 'line-clamp-4')}
            />
          ) : null}
        </div>
        {ultimate && bullets.length > 0 ? (
          <UltimateFeatureList features={bullets} />
        ) : bullets.length > 0 ? (
          <PackageBenefitList features={bullets} />
        ) : null}
        {/* Classic courses: what they keep, what they do not add, and the way to more website practice. */}
        <ClassicPracticeNote code={plan.code} />
        {flags.length > 0 ? (
          <div className="flex flex-wrap gap-1.5">
            {flags.map((flag) => (
              <span key={flag.key} className="inline-flex items-center rounded-full bg-primary/10 px-2.5 py-0.5 text-2xs font-semibold text-primary">
                {flag.label}
              </span>
            ))}
          </div>
        ) : null}
        <WebsiteAddOnCtas code={plan.code} />
        <div className="mt-auto pt-1">
          {owned ? (
            <span className="inline-flex w-full items-center justify-center gap-2 rounded-lg bg-success/10 px-4 py-2.5 text-sm font-semibold text-success-strong">
              <CheckCircle2 className="h-4 w-4" /> Active on your account
            </span>
          ) : (
            <button
              type="button"
              onClick={() => onSelect(plan)}
              className="inline-flex w-full items-center justify-center gap-2 rounded-lg bg-primary px-4 py-2.5 text-sm font-semibold text-white dark:bg-primary-700 transition-[background-color,transform] duration-200 hover:bg-primary/90 active:scale-[0.98] motion-reduce:active:scale-100 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary focus-visible:ring-offset-2"
            >
              View details <ArrowRight className="h-4 w-4" />
            </button>
          )}
        </div>
      </div>
    </Card>
  );
}
