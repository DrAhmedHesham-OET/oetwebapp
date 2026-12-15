'use client';

import { packageHighlight } from '@/lib/catalog-benefits';
import { PackageBenefitList, PackageHighlightBanner, packageHighlightCardClass } from './package-benefits';
import { AccessText, PackageDescription } from './access-text';
import { Fragment, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { useReducedMotionConfig } from 'motion/react';
import { CheckCircle2, ShoppingCart } from 'lucide-react';
import { BuyTutorBookButton } from '@/components/billing/buy-tutor-book-button';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain/learner-surface';
import { Button, buttonClassName } from '@/components/ui/button';
import { cardClassName } from '@/components/ui/card';
import { EmptyState, ErrorState } from '@/components/ui/empty-error';
import { MotionItem, MotionSection } from '@/components/ui/motion-primitives';
import { Skeleton } from '@/components/ui/skeleton';
import { CatalogEntitlementSummary } from './catalog-sections';
import { useBundleSelection } from './bundle-selection';
import { ClassicPracticeNote } from './classic-practice-note';
import { CourseBundlesSection } from './course-bundles-section';
import { UltimatePackageCard } from './ultimate-package';
import { PromoHeroSlider } from './promo-hero-slider';
import { usePosterNavigation } from './poster-targets';
import { WebsiteAddOnCtas } from './website-add-on-cta';
import { AppDownloadPromo } from '@/components/marketing/app-download-promo';
import { useAuth } from '@/contexts/auth-context';
import { fetchPublicCatalog, fetchAiPackages } from '@/lib/api';
import { useEntitlementSnapshot } from '@/lib/query/hooks';
import type { PublicCatalogResponse } from '@/lib/types/admin';
import type { AiPackagesResponse } from '@/lib/billing-types';
import { formatPrice, type PublicCatalogResponseWithPresentation } from '@/lib/catalog-presentation';
import {
  WEBSITE_PACKAGES,
  SEPARATE_AI_PACKAGES_GROUP,
  resolveWebsitePackageBySlug,
  resolveWebsitePackageByCode,
  isUltimatePackageCode,
  applyWebsitePackageOverlay,
  overlayForPackage,
  resolveWebsiteSections,
  buildCustomWebsitePackages,
  groupPackagesBySection,
  type WebsitePackage,
  type WebsiteSectionKey,
} from '@/lib/catalog-website-packages';
import { cn } from '@/lib/utils';
import { prefersReducedMotion } from '@/lib/motion';
import { PREVIOUS_OFFER_BADGE, isFullCrashBundleCode, isLegacyCrashCode } from '@/lib/api/catalog-bundles';
import { isPlanBlockedForCategory, planProfessionMatchesCategory, type CourseCategoryId } from '@/lib/billing/course-category';
import { useAddToCart } from '@/lib/cart/use-add-to-cart';
import { useRevalidateOnResume } from '@/hooks/use-revalidate-on-resume';
import { COMPARISON_PRICE_PACKAGE_CODES, StruckPrice } from './struck-price';
import { TUTOR_BOOK_OFFER_CHECKOUT_HREF, TUTOR_BOOK_OFFER_CODE, TUTOR_BOOK_PLAN_CODE } from '@/lib/api/tutor-book-offer';

// Live billing values (price is the source of truth for what the learner is charged).
interface LivePrice {
  code: string;
  price: number;
  originalPrice: number | null;
  currency: string;
  profession?: string;
}

const PROFESSION_ORDER = [
  'all',
  'medicine',
  'nursing',
  'pharmacy',
  'physiotherapy',
  'other-allied-health',
  'radiography',
  'allied_health',
];
const PROFESSION_LABEL: Record<string, string> = {
  all: 'All disciplines',
  medicine: 'Medicine',
  nursing: 'Nursing',
  pharmacy: 'Pharmacy',
  physiotherapy: 'Physiotherapy',
  'other-allied-health': 'Modified Allied Health Profession',
  'modified-allied-health': 'Modified Allied Health Profession',
  allied_health: 'Modified Allied Health Profession',
  'allied-health': 'Modified Allied Health Profession',
  'Allied Health Profession': 'Modified Allied Health Profession',
  'Modified Allied Health Profession': 'Modified Allied Health Profession',
  radiography: 'Radiography',
};

// Older Full Recorded packages whose plan row carries no (or a general) profession: still filed under their
// discipline chip by code. Plans with a profession are matched through the course-category resolver instead.
const LEGACY_PROFESSION_CODES: Partial<Record<CourseCategoryId, readonly string[]>> = {
  'other-allied-health': ['full-allied-health'],
  physiotherapy: ['full-physiotherapy'],
  pharmacy: ['full-pharmacy'],
  nursing: ['full-nursing'],
  medicine: [
    'full-condensed-medicine',
    'full-condensed-medicine-tbook',
    'full-recorded-intensive',
    'full-recorded-vip',
    'full-recorded-pass-guarantee',
    'full-condensed-medicine-crash',
    'basic-english',
  ],
};

function buildPriceMap(
  catalog: PublicCatalogResponse | null,
  ai: AiPackagesResponse | null,
): Map<string, LivePrice> {
  const map = new Map<string, LivePrice>();
  const put = (code: string, price: number, originalPrice: number | null, currency: string, profession?: string) => {
    const live = { code, price, originalPrice, currency: currency || 'GBP', profession };
    map.set(code, live);
    const canonicalCode = resolveWebsitePackageByCode(code)?.code;
    if (canonicalCode) map.set(canonicalCode, live);
  };

  for (const p of catalog?.plans ?? []) put(p.code, p.price, p.originalPrice ?? null, p.currency, p.profession);
  for (const a of catalog?.addOns ?? []) put(a.code, a.price, a.originalPrice ?? null, a.currency);
  if (ai) {
    const flat = [
      ...ai.full,
      ...ai.separate.listening,
      ...ai.separate.reading,
      ...ai.separate.writing,
      ...ai.separate.speaking,
      ...ai.mock,
    ];
    for (const x of flat) put(x.code, x.price, x.originalPrice ?? null, x.currency);
  }
  return map;
}

function SubscriptionPackageCard({
  pkg,
  live,
  owned,
  highlighted,
  domId,
  tutorBookOffer = false,
}: {
  pkg: WebsitePackage;
  live: LivePrice;
  owned: boolean;
  highlighted: boolean;
  /**
   * Arrived from the Tutor Book "Digital edition coming soon" page (owner brief 8 Dec 2026): the £45 Tutor Book card buys the
   * PACKAGE directly with the offer, so the order records the locked digital access. Never the subscriber add-on.
   */
  tutorBookOffer?: boolean;
  /** `pkg-<code>` on the first copy of a package; a package placed in two sections gets a distinct id on the other. */
  domId: string;
}) {
  const { addToCart } = useAddToCart();
  const currency = live.currency;
  const price = live.price;
  const hasDiscount = live.originalPrice != null && live.originalPrice > price;
  const previousOffer = isLegacyCrashCode(pkg.code);

  const onAddToCart = () => {
    addToCart({
      code: live.code,
      kind: pkg.productType === 'plan_purchase' ? 'plan' : 'addon',
      name: pkg.name,
      price,
      currency,
    });
  };

  // Ultimate OET Course: the brief's premium card (gold border, crown stamp, bold unlimited lines).
  if (isUltimatePackageCode(pkg.code)) {
    return (
      <UltimatePackageCard
        pkg={pkg}
        price={price}
        currency={currency}
        owned={owned}
        highlighted={highlighted}
        domId={domId}
        onAddToCart={onAddToCart}
      />
    );
  }

  const highlight = packageHighlight(pkg);
  return (
    <article
      id={domId}
      className={cn(
        cardClassName({ padding: 'none' }),
        'flex h-full scroll-mt-24 flex-col overflow-hidden transition-shadow',
        packageHighlightCardClass(highlight),
        highlighted && 'ring-2 ring-primary shadow-clinical',
      )}
    >
      <PackageHighlightBanner highlight={highlight} />

      <div className="flex h-full flex-col gap-4 p-4 sm:p-5">
        <div className="flex items-start justify-between gap-3">
          <div className="ms-auto text-end">
            <div className="text-2xl font-bold tabular-nums text-navy">{formatPrice(price, currency)}</div>
            {hasDiscount ? (
              COMPARISON_PRICE_PACKAGE_CODES.has(live.code) ? (
                <StruckPrice className="text-xs">{formatPrice(live.originalPrice as number, currency)}</StruckPrice>
              ) : (
                <div className="text-xs tabular-nums text-muted line-through">was {formatPrice(live.originalPrice as number, currency)}</div>
              )
            ) : null}
          </div>
        </div>

        <div className="min-w-0">
          <h3 className="break-words text-lg font-bold leading-snug text-navy">{pkg.name}</h3>
          {pkg.metaChips.length > 0 ? (
            <div className="mt-2 flex flex-wrap gap-1.5">
              {pkg.metaChips.map((chip, chipIndex) => (
                <span
                  key={`${chipIndex}-${chip}`}
                  className="inline-flex items-center rounded-full bg-background-light px-2.5 py-0.5 text-2xs font-semibold text-muted"
                >
                  <AccessText text={chip} isChip />
                </span>
              ))}
            </div>
          ) : null}
          {pkg.category ? (
            <p className="mt-2 text-xs text-muted">
              <span className="font-semibold text-navy">Category:</span> {pkg.category}
            </p>
          ) : null}
        </div>

        {pkg.formatLine ? (
          <p className="text-sm text-muted">
            <span className="font-semibold text-navy">Format:</span> {pkg.formatLine}
          </p>
        ) : null}

        {pkg.description ? <PackageDescription text={pkg.description} className="whitespace-pre-line text-sm leading-relaxed text-muted" /> : null}

        {/* Classic courses: what they keep, what they do not add, and the way to more website practice. */}
        <ClassicPracticeNote code={pkg.code} />

        {pkg.badges.length > 0 || previousOffer ? (
          <div className="flex flex-wrap gap-1.5">
            {previousOffer && !pkg.badges.includes(PREVIOUS_OFFER_BADGE) ? (
              <span className="inline-flex items-center rounded-full bg-warning/10 px-2.5 py-0.5 text-2xs font-semibold text-warning-strong">
                {PREVIOUS_OFFER_BADGE}
              </span>
            ) : null}
            {pkg.badges.map((badge, badgeIndex) => (
              <span
                key={`${badgeIndex}-${badge}`}
                className="inline-flex items-center rounded-full bg-primary/10 px-2.5 py-0.5 text-2xs font-semibold text-primary"
              >
                {badge}
              </span>
            ))}
          </div>
        ) : null}

        {pkg.features.length > 0 ? (
          <PackageBenefitList features={pkg.features} />
        ) : null}

        {pkg.bestFor ? (
          <p className="whitespace-pre-line rounded-xl bg-background-light px-3 py-2 text-sm text-navy">
            <span className="font-bold">Best for:</span> {pkg.bestFor}
          </p>
        ) : null}

        {/* Writing-facing and Speaking-facing products point to the website packages for more practice. */}
        <WebsiteAddOnCtas code={pkg.code} />

        <div className="mt-auto pt-1">
          {owned ? (
            <span className="inline-flex min-h-11 w-full items-center justify-center gap-2 rounded-control bg-success/10 px-4 py-2.5 text-sm font-semibold text-success-strong">
              <CheckCircle2 className="h-4 w-4" aria-hidden="true" /> Active on your account
            </span>
          ) : tutorBookOffer && pkg.code === TUTOR_BOOK_PLAN_CODE ? (
            <div className="space-y-2">
              <Link href={TUTOR_BOOK_OFFER_CHECKOUT_HREF} className={buttonClassName({ fullWidth: true, className: 'pressable' })}>
                <ShoppingCart className="h-4 w-4" aria-hidden="true" /> Buy the Tutor Book - {formatPrice(price, currency)}
              </Link>
              <p className="text-center text-xs text-muted">
                Includes access to the computer-based edition when it launches, at no additional charge for digital access.
              </p>
            </div>
          ) : pkg.section === 'tutorbook' ? (
            <BuyTutorBookButton className={buttonClassName({ fullWidth: true, className: 'pressable' })}>
              <ShoppingCart className="h-4 w-4" aria-hidden="true" /> Buy The Tutor Book
            </BuyTutorBookButton>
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

export function SubscriptionsCatalog() {
  const searchParams = useSearchParams();
  const [catalog, setCatalog] = useState<PublicCatalogResponseWithPresentation | null>(null);
  const [ai, setAi] = useState<AiPackagesResponse | null>(null);
  const { user } = useAuth();
  const userId = user?.userId ?? '';
  // Owned-plan context for the page. The shared entitlement query (cached, deduped with the
  // shell and dashboard), not a private fetch; no request at all for a signed-out visitor.
  const entitlement = useEntitlementSnapshot(userId, { enabled: Boolean(userId) }).data ?? null;
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
  // ONE profession + exam-format selection for the whole page (final v4 brief): the Full / Crash cards, the hero posters and the
  // older Classic packages below all follow it, so there is no second "All disciplines" filter to contradict it.
  const selection = useBundleSelection();
  const activeProfession: CourseCategoryId = selection.profession;
  const [focusRequest, setFocusRequest] = useState<{ code: string; nonce: number } | null>(null);
  const [highlightCode, setHighlightCode] = useState<string | null>(null);

  const requestBundleFocus = useCallback((code: string) => {
    setFocusRequest((current) => ({ code, nonce: (current?.nonce ?? 0) + 1 }));
  }, []);
  const openPoster = usePosterNavigation(selection, requestBundleFocus);

  const requestIdRef = useRef(0);
  const hasDataRef = useRef(false);

  // Used for the first load and for the silent refresh on resume: `loading` is never
  // set back to true, and a failed refresh keeps whatever was already on screen.
  const loadPackages = useCallback(async () => {
    requestIdRef.current += 1;
    const requestId = requestIdRef.current;
    try {
      const [catalogResult, aiResult] = await Promise.allSettled([fetchPublicCatalog(), fetchAiPackages()]);
      if (requestId !== requestIdRef.current) return;
      if (catalogResult.status === 'fulfilled') setCatalog(catalogResult.value);
      if (aiResult.status === 'fulfilled') setAi(aiResult.value);
      if (catalogResult.status === 'fulfilled' || aiResult.status === 'fulfilled') {
        hasDataRef.current = true;
        setError(null);
      } else if (!hasDataRef.current) {
        setError('Could not load the packages right now.');
      }
    } finally {
      if (requestId === requestIdRef.current) setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadPackages();
    return () => {
      // Drop the reply of any request still in flight once this page is gone.
      requestIdRef.current += 1;
    };
  }, [loadPackages]);

  useRevalidateOnResume(() => {
    void loadPackages();
  });

  const priceMap = useMemo(() => buildPriceMap(catalog, ai), [catalog, ai]);
  const presentation = catalog?.presentation;
  const websitePackages = presentation?.websitePackages;
  // Section headings and the quick-jump labels follow the admin's section overrides.
  const sections = useMemo(() => resolveWebsiteSections(websitePackages?.sections), [websitePackages]);
  // Plans and add-ons created in Billing > Pricing that have no static definition but were given a place
  // (a section in the package editor or a saved placement). Their overlay is already applied.
  const customPackages = useMemo(
    () => buildCustomWebsitePackages(catalog?.plans ?? [], catalog?.presentation, catalog?.addOns ?? []),
    [catalog],
  );
  const ownedPlanCode = entitlement?.planCode ?? null;
  const canonicalOwnedPlanCode = ownedPlanCode
    ? resolveWebsitePackageByCode(ownedPlanCode)?.code ?? ownedPlanCode
    : null;
  const packagesBySection = useMemo(() => {
    const customCodes = new Set(customPackages.map((pkg) => pkg.code));
    const shown: WebsitePackage[] = [];
    // Filtering runs on the static package; the overlay is applied afterwards.
    for (const pkg of [...WEBSITE_PACKAGES, ...customPackages]) {
      // The six new Full / Crash bundles are listed by the course section above, never twice.
      if (isFullCrashBundleCode(pkg.code)) continue;
      // Nursing is never sold Ultimate, the GBP 140 / 165 bundles or any Full Crash tier (Final Master brief, 30 Oct 2026).
      if (isPlanBlockedForCategory(pkg.code, activeProfession)) continue;
      // Every package and add-on is on sale to everyone, whatever they already hold (owner brief 13 Nov 2026, "Unrestricted cart").
      // A placement only decides where a package is listed: a row that is not on sale (draft, hidden) has no price here, so it never shows.
      if (!priceMap.has(pkg.code)) continue;
      shown.push(
        customCodes.has(pkg.code)
          ? pkg
          : applyWebsitePackageOverlay(pkg, overlayForPackage(websitePackages?.byCode, pkg)),
      );
    }
    // Placement is a live admin setting (Storefront > Placement): a package can sit in several sections, ordered within each.
    const grouped = groupPackagesBySection(shown, presentation);
    // Full Recorded courses follow the page's profession selector; every other
    // section is discipline-agnostic (all "All disciplines") and always shown.
    grouped.set(
      'full-recorded',
      (grouped.get('full-recorded') ?? []).filter((pkg) => {
        const prof = priceMap.get(pkg.code)?.profession;
        // Radiography, Optometry and every other allied profession resolve to Modified Allied Health.
        const matchesProfession =
          (prof ? planProfessionMatchesCategory(prof, activeProfession) : false) ||
          (LEGACY_PROFESSION_CODES[activeProfession]?.includes(pkg.code) ?? false);
        return !(prof && prof !== 'all' && !matchesProfession);
      }),
    );
    return grouped;
  }, [activeProfession, customPackages, presentation, priceMap, websitePackages]);

  // First visible section of the "Individual Skill Packages" group — the parent
  // group heading renders immediately before it.
  const firstSeparateAiSectionKey = useMemo(
    () =>
      SEPARATE_AI_PACKAGES_GROUP.sectionKeys.find(
        (key) => (packagesBySection.get(key) ?? []).length > 0,
      ) ?? null,
    [packagesBySection],
  );

  // The Tutor Book "Digital edition coming soon" page sends ?offer=tutorbook-digital with the £45 package selected.
  const tutorBookOffer = searchParams.get('offer') === TUTOR_BOOK_OFFER_CODE;

  // Deep-link: /subscriptions?package=<slug|code> from the website CTAs — scroll to
  // and briefly highlight the requested package once the catalogue has loaded. From the Tutor Book offer the
  // £45 package stays selected (no timer).
  useEffect(() => {
    if (loading) return;
    const requested = searchParams.get('package');
    if (!requested) return;
    const match = resolveWebsitePackageBySlug(requested) ?? resolveWebsitePackageByCode(requested);
    if (!match) return;
    // Highlight + scroll are a genuine sync-to-URL/DOM side effect that auto-clears on a timer.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setHighlightCode(match.code);
    const el = document.getElementById(`pkg-${match.code}`);
    if (el) el.scrollIntoView({ behavior: 'smooth', block: 'center' });
    if (searchParams.get('offer') === TUTOR_BOOK_OFFER_CODE) return;
    const timer = window.setTimeout(() => setHighlightCode(null), 3200);
    return () => window.clearTimeout(timer);
  }, [loading, searchParams]);

  const sectionTitle = (key: WebsiteSectionKey) => sections.find((section) => section.key === key)?.title ?? key;
  // Ids stay fixed (they are scroll targets); labels follow the resolved section titles.
  const catalogShortcuts = [
    { id: 'course-bundles', label: 'Full & Crash Courses' },
    { id: 'section-full-recorded', label: sectionTitle('full-recorded') },
    { id: 'section-separate', label: sectionTitle('separate') },
    { id: 'section-ai', label: sectionTitle('ai') },
    { id: 'section-separate-ai', label: SEPARATE_AI_PACKAGES_GROUP.title },
    { id: 'section-listening-recalls', label: sectionTitle('listening-recalls') },
    { id: 'section-tutorbook', label: sectionTitle('tutorbook') },
    { id: 'section-mock', label: sectionTitle('mock') },
  ];

  // Codes already drawn in an earlier section of this render (see the card ids below).
  const renderedCodes = new Set<string>();

  const handleShortcutClick = (sectionId: string) => {
    const el = document.getElementById(sectionId);
    if (el) {
      el.scrollIntoView({ behavior: reducedMotion ? 'auto' : 'smooth', block: 'start' });
    }
  };

  return (
    <>
      <LearnerPageHero
        eyebrow="OET with Dr Ahmed Hesham · 2026 portfolio"
        title="Subscriptions & Packages"
        description="Every 2026 package from the website pricing page, with current pricing: full recorded courses, focused Writing & Speaking bundles, assessment and exam prep packages, individual skill packages, mock exams and TutorBook."
        icon={ShoppingCart}
        accent="primary"
      />

      {entitlement ? <CatalogEntitlementSummary snapshot={entitlement} /> : null}

      {/* Buyer journey (final v4 brief): hero posters, then the ONE profession + exam-format selector with the Full OET
          Courses and Full Crash Courses; the Classic and other packages stay below under their own headings. */}
      <PromoHeroSlider profession={selection.profession} onSelectTarget={openPoster} />

      <CourseBundlesSection selection={selection} focusRequest={focusRequest} />

      {/* Horizontally scrollable mobile shortcut buttons (in normal page flow, non-sticky) */}
      <nav
        aria-label="Catalogue quick jump navigation"
        className={cn(cardClassName({ padding: 'none' }), 'relative w-full p-1.5 sm:p-2')}
      >
        <div className="flex w-full items-center gap-2 overflow-x-auto overscroll-x-contain px-1 py-1 [-webkit-overflow-scrolling:touch] touch-pan-x [scrollbar-width:thin]">
          <span className="shrink-0 select-none ps-1.5 eyebrow text-muted">
            Quick jump:
          </span>
          {catalogShortcuts.map((shortcut) => (
            <button
              key={shortcut.id}
              type="button"
              onClick={() => handleShortcutClick(shortcut.id)}
              className="pressable hover-primary min-h-11 shrink-0 touch-manipulation select-none rounded-control border border-border bg-background-light px-3.5 text-xs font-semibold text-navy focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
            >
              {shortcut.label}
            </button>
          ))}
          {/* Trailing spacer ensures final button is 100% visible and unclipped on narrow 320-430px screens */}
          <div className="w-3 shrink-0" aria-hidden="true" />
        </div>
      </nav>

      {error ? (
        <ErrorState message={error} onRetry={() => void loadPackages()} retryLabel="Try again" />
      ) : loading ? (
        <div className="grid grid-cols-1 gap-5 md:grid-cols-2 lg:grid-cols-3">
          {[0, 1, 2, 3, 4, 5].map((i) => (
            <Skeleton key={i} className="h-80 rounded-2xl" />
          ))}
        </div>
      ) : (
        <>
          {sections.map((section) => {
            const packages = packagesBySection.get(section.key) ?? [];
            // The Full Recorded section stays on screen even when the selected profession has no older package, so the
            // page never silently drops it.
            const keepFilteredSection = section.key === 'full-recorded';
            if (packages.length === 0 && !keepFilteredSection) return null;
            return (
              <Fragment key={section.key}>
                {section.key === firstSeparateAiSectionKey ? (
                  <div id="section-separate-ai" className="scroll-mt-16 border-t border-border pt-8">
                    <LearnerSurfaceSectionHeader
                      title={SEPARATE_AI_PACKAGES_GROUP.title}
                      description={SEPARATE_AI_PACKAGES_GROUP.description}
                    />
                  </div>
                ) : null}
                <MotionSection id={`section-${section.key}`} className="scroll-mt-16 space-y-4">
                  <LearnerSurfaceSectionHeader
                    title={section.title}
                    description={section.description}
                  />

                  {section.key === 'full-recorded' ? (
                    <p className="text-xs font-semibold text-muted">
                      Showing {PROFESSION_LABEL[activeProfession] ?? activeProfession} courses. Change your profession in the
                      selector above.
                    </p>
                  ) : null}

                  {packages.length === 0 ? (
                    <EmptyState
                      icon={<ShoppingCart className="h-8 w-8" />}
                      title={`No other ${PROFESSION_LABEL[activeProfession] ?? activeProfession} packages`}
                    />
                  ) : (
                    <div className="grid grid-cols-1 gap-5 md:grid-cols-2 lg:grid-cols-3">
                      {packages
                        // From the Tutor Book offer only the £45 package is offered: never the subscriber add-on or its price.
                        .filter((pkg) => !(tutorBookOffer && pkg.code === 'tutor-book-addon'))
                        .map((pkg, index) => {
                        // One product can be listed in two sections: the first copy keeps the deep-link id.
                        const firstCopy = !renderedCodes.has(pkg.code);
                        renderedCodes.add(pkg.code);
                        return (
                          <MotionItem key={pkg.code} delayIndex={Math.min(index, 5)}>
                            <SubscriptionPackageCard
                              pkg={pkg}
                              live={priceMap.get(pkg.code)!}
                              owned={canonicalOwnedPlanCode != null && canonicalOwnedPlanCode === pkg.code}
                              highlighted={highlightCode === pkg.code}
                              tutorBookOffer={tutorBookOffer}
                              domId={firstCopy ? `pkg-${pkg.code}` : `pkg-${pkg.code}--${section.key}`}
                            />
                          </MotionItem>
                        );
                      })}
                    </div>
                  )}
                </MotionSection>
              </Fragment>
            );
          })}

          {/* Official Candidate Apps Download Section */}
          <AppDownloadPromo variant="card" />
        </>
      )}
    </>
  );
}
