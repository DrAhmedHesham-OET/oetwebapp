'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { LearnerSurfaceSectionHeader } from '@/components/domain/learner-surface';
import { ErrorState } from '@/components/ui/empty-error';
import { Skeleton } from '@/components/ui/skeleton';
import { useAuth } from '@/contexts/auth-context';
import { fetchPublicCatalog } from '@/lib/api';
import { useEntitlementSnapshot } from '@/lib/query/hooks';
import type { PublicCatalogPlanRow } from '@/lib/types/admin';
import {
  type PublicCatalogResponseWithPresentation,
  type CatalogPresentation,
  resolveStorefrontConfig,
  resolveCardPresentation,
  groupPlansByCategory,
  sortAddOns,
} from '@/lib/catalog-presentation';
import { CatalogPlanCard } from './catalog-plan-card';
import { CatalogPlanDetailDrawer } from './catalog-detail-drawer';
import { CatalogCompareMatrix } from './catalog-compare-matrix';
import {
  CatalogHero,
  CatalogCta,
  CatalogFilters,
  CatalogAddOnsSection,
  CatalogEntitlementSummary,
} from './catalog-sections';
import { useAddToCart } from '@/lib/cart/use-add-to-cart';
import {
  buildCustomWebsitePackages,
  resolveWebsitePackageWithOverlay,
  type WebsitePackage,
} from '@/lib/catalog-website-packages';
import { isFullCrashBundleCode } from '@/lib/api/catalog-bundles';
import { isPlanBlockedForCategory, planProfessionMatchesCategory } from '@/lib/billing/course-category';
import { useRevalidateOnResume } from '@/hooks/use-revalidate-on-resume';
import { useBundleSelection } from './bundle-selection';
import { CourseBundlesSection } from './course-bundles-section';
import { PromoHeroSlider } from './promo-hero-slider';
import { usePosterNavigation } from './poster-targets';

export interface CatalogStorefrontProps {
  variant: 'dashboard' | 'public';
}

export function CatalogStorefront({ variant }: CatalogStorefrontProps) {
  const { addToCart } = useAddToCart();
  const [data, setData] = useState<PublicCatalogResponseWithPresentation | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const { user } = useAuth();
  const userId = user?.userId ?? '';
  // The dashboard variant shows the owned plan. It reads the shared entitlement query
  // (cached, deduped with the shell and dashboard) instead of fetching a private copy.
  const entitlement = useEntitlementSnapshot(userId, {
    enabled: variant === 'dashboard' && Boolean(userId),
  }).data ?? null;
  const [selectedPlan, setSelectedPlan] = useState<PublicCatalogPlanRow | null>(null);
  // ONE profession + exam-format selection for the page (final v4 brief): the Full / Crash cards, the hero posters and the
  // package list below all follow it, so there is no second "All disciplines" filter.
  const selection = useBundleSelection();
  const activeProfession = selection.profession;
  const [focusRequest, setFocusRequest] = useState<{ code: string; nonce: number } | null>(null);
  const requestBundleFocus = useCallback((code: string) => {
    setFocusRequest((current) => ({ code, nonce: (current?.nonce ?? 0) + 1 }));
  }, []);
  const openPoster = usePosterNavigation(selection, requestBundleFocus);
  const [query, setQuery] = useState('');

  const requestIdRef = useRef(0);
  const hasDataRef = useRef(false);

  // First load and the silent refresh on resume: `loading` never flips back to true and a
  // failed refresh keeps the catalogue already on screen.
  const loadCatalog = useCallback(async () => {
    requestIdRef.current += 1;
    const requestId = requestIdRef.current;
    try {
      const response = await fetchPublicCatalog();
      if (requestId !== requestIdRef.current) return;
      hasDataRef.current = true;
      setData(response);
      setError(null);
    } catch (err) {
      if (requestId !== requestIdRef.current) return;
      if (!hasDataRef.current) setError(err instanceof Error ? err.message : 'Could not load the catalogue.');
    } finally {
      if (requestId === requestIdRef.current) setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadCatalog();
    return () => {
      // Drop the reply of any request still in flight once this page is gone.
      requestIdRef.current += 1;
    };
  }, [loadCatalog]);

  useRevalidateOnResume(() => {
    void loadCatalog();
  });

  const presentation: CatalogPresentation | null = data?.presentation ?? null;
  const config = useMemo(() => resolveStorefrontConfig(presentation), [presentation]);
  // The six new Full / Crash bundle plans are listed by the course section above; they are not repeated here.
  const plans = useMemo(() => (data?.plans ?? []).filter((plan) => !isFullCrashBundleCode(plan.code)), [data]);
  const addOns = useMemo(() => sortAddOns(data?.addOns ?? []), [data]);

  // Package copy with the admin overlay applied, keyed by the live plan code. Plans created in
  // Pricing (no static definition) are included once their overlay carries a section; any other
  // plan is absent, so its card keeps using the plan row itself.
  const websitePackageByPlanCode = useMemo(() => {
    const map = new Map<string, WebsitePackage>();
    for (const plan of plans) {
      const merged = resolveWebsitePackageWithOverlay(plan.code, presentation);
      if (merged) map.set(plan.code, merged);
    }
    for (const custom of buildCustomWebsitePackages(plans, presentation)) map.set(custom.code, custom);
    return map;
  }, [plans, presentation]);

  const filteredPlans = useMemo(() => {
    const needle = query.trim().toLowerCase();
    return plans.filter((plan) => {
      // A plan allocated to 'all' disciplines shows for every profession (the storefront's "apply for all
      // professions" semantics, mirroring subscriptions-catalog). Radiography, Optometry ... resolve to Modified
      // Allied Health (docs/FULL-CRASH-BUNDLES-2026-10-29.md section 3).
      const professionMatch =
        (!plan.profession?.trim() || planProfessionMatchesCategory(plan.profession, activeProfession))
        // Nursing is never sold Ultimate, the GBP 140 / 165 bundles or any Full Crash tier (Final Master brief, 30 Oct 2026).
        && !isPlanBlockedForCategory(plan.code, activeProfession);
      const merged = websitePackageByPlanCode.get(plan.code);
      const queryMatch =
        needle.length === 0 ||
        plan.name.toLowerCase().includes(needle) ||
        (plan.description ?? '').toLowerCase().includes(needle) ||
        (merged?.name ?? '').toLowerCase().includes(needle) ||
        (merged?.description ?? '').toLowerCase().includes(needle);
      return professionMatch && queryMatch;
    });
  }, [plans, activeProfession, query, websitePackageByPlanCode]);

  const groups = useMemo(
    () => groupPlansByCategory(filteredPlans, config, presentation),
    [filteredPlans, config, presentation],
  );

  const ownedPlanCode = entitlement?.planCode ?? null;
  // Keep an open drawer on the freshest plan row (price) after a silent refresh.
  const drawerPlan = selectedPlan ? plans.find((plan) => plan.code === selectedPlan.code) ?? selectedPlan : null;

  return (
    <div className="space-y-8">
      {loading ? (
        <Skeleton className="h-40 rounded-2xl" />
      ) : (
        <CatalogHero config={config} />
      )}
      {!loading && variant === 'dashboard' && entitlement ? <CatalogEntitlementSummary snapshot={entitlement} /> : null}

      {/* Hero posters, then Full OET Courses and Full Crash Courses. The section loads and fails on its own, so a
          problem with the older package list below never hides it (and the other way round). */}
      <PromoHeroSlider profession={selection.profession} onSelectTarget={openPoster} />
      <CourseBundlesSection selection={selection} focusRequest={focusRequest} />

      {loading ? (
        <div className="grid gap-5 md:grid-cols-2 lg:grid-cols-3">
          {[0, 1, 2, 3, 4, 5].map((index) => (
            <Skeleton key={index} className="h-72 rounded-2xl" />
          ))}
        </div>
      ) : error ? (
        <ErrorState message={error} onRetry={() => void loadCatalog()} retryLabel="Try again" />
      ) : (
        <>
          <LearnerSurfaceSectionHeader
            title="More packages"
            description="Other courses, add-ons and individual skill packages."
          />
          {config.sections.showFilters ? (
            <CatalogFilters query={query} onQueryChange={setQuery} />
          ) : null}
          {config.sections.showCompareMatrix ? (
            <CatalogCompareMatrix plans={filteredPlans} config={config} presentation={presentation} />
          ) : null}

          {groups.length === 0 ? (
            <div className="rounded-2xl border border-border bg-surface p-6 text-center sm:p-10">
              <p className="text-sm text-muted">No packages match your filters right now.</p>
            </div>
          ) : (
            groups.map((group) => (
              <section key={group.key} className="space-y-4">
                <LearnerSurfaceSectionHeader title={group.label} description={group.description} />
                <div className="grid gap-5 md:grid-cols-2 lg:grid-cols-3">
                  {group.plans.map((plan) => (
                    <CatalogPlanCard
                      key={plan.code}
                      plan={plan}
                      presentation={resolveCardPresentation(plan.code, presentation)}
                      config={config}
                      owned={ownedPlanCode != null && ownedPlanCode === plan.code}
                      websitePackage={websitePackageByPlanCode.get(plan.code)}
                      onSelect={setSelectedPlan}
                    />
                  ))}
                </div>
              </section>
            ))
          )}

          {config.sections.showAddOns ? <CatalogAddOnsSection addOns={addOns} presentation={presentation} /> : null}
          {config.sections.showCta ? <CatalogCta config={config} /> : null}

          <CatalogPlanDetailDrawer
            plan={drawerPlan}
            presentation={presentation}
            config={config}
            owned={ownedPlanCode != null && drawerPlan != null && ownedPlanCode === drawerPlan.code}
            variant={variant}
            websitePackage={drawerPlan ? websitePackageByPlanCode.get(drawerPlan.code) : undefined}
            onClose={() => setSelectedPlan(null)}
            onAddToCart={(plan) => {
              const websitePackage = websitePackageByPlanCode.get(plan.code);
              addToCart({
                code: plan.code,
                kind: 'plan',
                name: websitePackage?.name ?? plan.name,
                price: plan.price,
                currency: plan.currency,
              });
              setSelectedPlan(null);
            }}
          />
        </>
      )}
    </div>
  );
}
