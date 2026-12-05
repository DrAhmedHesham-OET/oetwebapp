'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useRouter } from 'next/navigation';
import { LearnerSurfaceSectionHeader } from '@/components/domain/learner-surface';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Skeleton } from '@/components/ui/skeleton';
import { useAuth } from '@/contexts/auth-context';
import { useRevalidateOnResume } from '@/hooks/use-revalidate-on-resume';
import {
  fetchCatalogBundles,
  findCatalogBundle,
  isUpgradeableBundleCode,
  normalizeBundlePlanCode,
} from '@/lib/api/catalog-bundles';
import {
  courseCategoryLabel,
  isPlanBlockedForCategory,
  planProfessionMatchesCategory,
  type CourseCategoryId,
} from '@/lib/billing/course-category';
import { useAddToCart } from '@/lib/cart/use-add-to-cart';
import { useEntitlementSnapshot } from '@/lib/query/hooks';
import type { CatalogBundle, CatalogBundleFamily, CatalogBundlesResponse } from '@/lib/types/catalog-bundles';
import { BundleCard } from './bundle-card';
import type { BundleSelection } from './bundle-selection';
import { ExamFormatSelector, ProfessionSelector } from './bundle-selectors';

const CRASH_NOTE = 'No private Speaking session is included in these Crash tiers.';

function bundlesForSelection(family: CatalogBundleFamily | undefined, profession: CourseCategoryId) {
  return (family?.bundles ?? [])
    .filter((bundle) => planProfessionMatchesCategory(bundle.profession, profession))
    // Nursing is never sold Ultimate, the GBP 140 / 165 bundles or any Full Crash tier (Final Master brief, 30 Oct 2026).
    .filter((bundle) => !isPlanBlockedForCategory(bundle.code, profession))
    .sort((left, right) => left.tier - right.tier);
}

/** The Recommended tier: the flagged bundle, else (Full family only) the middle tier. */
function heroCodeFor(family: CatalogBundleFamily | undefined, bundles: CatalogBundle[]): string | null {
  const flagged = bundles.find((bundle) => bundle.recommended);
  if (flagged) return flagged.code;
  return family?.id === 'full' && bundles.length === 3 ? bundles[1].code : null;
}

function BundleSkeletonGrid() {
  return (
    <div className="grid grid-cols-1 gap-5 md:grid-cols-2 lg:grid-cols-3" aria-hidden="true">
      {[0, 1, 2].map((index) => (
        <Skeleton key={index} className="h-96 rounded-2xl" />
      ))}
    </div>
  );
}

/**
 * "Full OET Courses" and "Full Crash Courses" (owner brief 28 Oct 2026), mounted at the top of /subscriptions and
 * /catalog. Cards come from `GET /v1/catalog/bundles` only: nothing here knows a price. The same copy and cards show
 * on every device (web, Android, iOS, desktop load this one app). Adding to the cart reuses the normal cart and
 * checkout, which re-prices on the server.
 */
export function CourseBundlesSection({
  selection,
  focusRequest,
}: {
  /** The ONE profession + exam-format selection of the page (owned by the parent, so the older packages below follow it). */
  selection: BundleSelection;
  /** A hero poster was chosen: scroll to and highlight that course card. A new `nonce` repeats it for the same code. */
  focusRequest?: { code: string; nonce: number } | null;
}) {
  const router = useRouter();
  const { user, isAuthenticated, loading: authLoading } = useAuth();
  const { addToCart } = useAddToCart();
  const userId = user?.userId ?? '';
  const entitlement =
    useEntitlementSnapshot(userId, { enabled: isAuthenticated && user?.role === 'learner' }).data ?? null;

  const [data, setData] = useState<CatalogBundlesResponse | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadFailed, setLoadFailed] = useState(false);
  const [highlightCode, setHighlightCode] = useState<string | null>(null);
  // Adding a course before any exam format is known asks for the format first (never a silent default to Computer-Based).
  const [formatPrompt, setFormatPrompt] = useState(false);
  const deepLinkHandledRef = useRef(false);
  const requestIdRef = useRef(0);
  const { setProfession } = selection;

  // First load and the silent refresh on resume: `loading` never flips back to true on a refresh. A failed refresh keeps
  // the cards on screen but marks them stale (the action is withheld), so an old price is never shown as current.
  const load = useCallback(async () => {
    requestIdRef.current += 1;
    const requestId = requestIdRef.current;
    try {
      const response = await fetchCatalogBundles();
      if (requestId !== requestIdRef.current) return;
      setData(response);
      setLoadFailed(false);
    } catch {
      if (requestId !== requestIdRef.current) return;
      setLoadFailed(true);
    } finally {
      if (requestId === requestIdRef.current) setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load();
    return () => {
      // Drop the reply of any request still in flight once this section is gone.
      requestIdRef.current += 1;
    };
  }, [load]);

  useRevalidateOnResume(() => {
    void load();
  });

  // Deep link from the website: /subscriptions?package=<bundle code> (or /catalog?package=...) switches to the
  // bundle's profession, scrolls to its card and briefly highlights it. Handled once, after the cards exist.
  useEffect(() => {
    if (!data || !selection.ready || deepLinkHandledRef.current) return;
    deepLinkHandledRef.current = true;
    const requested = new URLSearchParams(window.location.search).get('package');
    const match = findCatalogBundle(data, requested);
    if (!match) return;
    // Switching profession, highlight and scroll are a genuine sync-to-URL/DOM side effect that auto-clears on a timer.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    if (match.profession !== 'all') setProfession(match.profession);
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setHighlightCode(match.code);
  }, [data, selection.ready, setProfession]);

  // A hero poster (final v4 brief) opens its course card for the selected profession and exam format.
  useEffect(() => {
    if (!focusRequest) return;
    // Highlight is a genuine sync-to-event side effect that auto-clears on a timer (same as the deep link above).
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setHighlightCode(focusRequest.code);
  }, [focusRequest]);

  useEffect(() => {
    if (!highlightCode) return;
    // A profession without that tier (a hidden plan) still lands on the section instead of doing nothing.
    const target = document.getElementById(`bundle-${highlightCode}`) ?? document.getElementById('course-bundles');
    target?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    const timer = window.setTimeout(() => setHighlightCode(null), 3200);
    return () => window.clearTimeout(timer);
  }, [highlightCode, focusRequest]);

  const retry = useCallback(() => {
    // With cards already on screen a retry stays quiet; only an empty section goes back to its skeleton.
    if (!data) setLoading(true);
    void load();
  }, [data, load]);

  const fullFamily = data?.families.find((family) => family.id === 'full');
  const crashFamily = data?.families.find((family) => family.id === 'crash');
  const fullBundles = useMemo(
    () => bundlesForSelection(fullFamily, selection.profession),
    [fullFamily, selection.profession],
  );
  const crashBundles = useMemo(
    () => bundlesForSelection(crashFamily, selection.profession),
    [crashFamily, selection.profession],
  );

  const stale = loadFailed;
  const ownedCode = normalizeBundlePlanCode(entitlement?.planCode);
  const ownedBundle = useMemo(() => findCatalogBundle(data, ownedCode), [data, ownedCode]);
  // A learner holding an upgradeable course sees, on every other card, whether it is an upgrade (pay the difference) or a new purchase.
  const holdsCourse = Boolean(entitlement?.hasEligibleSubscription) && isUpgradeableBundleCode(ownedCode);

  const handleAdd = useCallback(
    (bundle: CatalogBundle) => {
      if (authLoading || stale) return;
      if (!selection.formatKnown) {
        setFormatPrompt(true);
        document.getElementById('bundle-format-card')?.scrollIntoView({ behavior: 'smooth', block: 'center' });
        return;
      }
      if (!isAuthenticated) {
        // Keep the whole page (path and query) so the learner comes back to the same selection after signing in.
        const next = `${window.location.pathname}${window.location.search}`;
        router.push(`/sign-in?next=${encodeURIComponent(next)}`);
        return;
      }
      // A stored visitor choice is applied to an unset/unsure saved goal now, so the grant follows the right format.
      selection.applyFormatAtPurchase();
      addToCart({
        code: bundle.code,
        kind: 'plan',
        name: bundle.name,
        price: bundle.price,
        currency: bundle.currency,
      });
    },
    [addToCart, authLoading, isAuthenticated, router, selection, stale],
  );

  const renderFamily = (family: CatalogBundleFamily | undefined, bundles: CatalogBundle[], fallbackTitle: string, description: string) => {
    if (!family) return null;
    const heroCode = heroCodeFor(family, bundles);
    return (
      <div id={`bundle-family-${family.id}`} className="scroll-mt-20 space-y-4">
        <LearnerSurfaceSectionHeader title={family.title || fallbackTitle} description={description} />
        {bundles.length === 0 && selection.profession === 'nursing' ? (
          <div
            data-nursing-note="true"
            className="rounded-2xl border border-dashed border-border bg-background-light px-4 py-6 text-center text-sm text-muted"
          >
            Nursing has its own courses: the <span className="font-semibold text-navy">Classic Nursing OET Course</span> and the{' '}
            <span className="font-semibold text-navy">Nursing Premium Bundle</span> (Recommended) are listed below under Full Recorded Courses.{' '}
            <a href="#section-full-recorded" className="font-semibold text-primary underline-offset-2 hover:underline">
              See the Nursing courses
            </a>
            .
          </div>
        ) : bundles.length === 0 ? (
          <div className="rounded-2xl border border-dashed border-border bg-background-light px-4 py-8 text-center text-sm text-muted">
            These courses are being prepared for {courseCategoryLabel(selection.profession)} candidates and will appear here.
          </div>
        ) : (
          <div className="grid grid-cols-1 gap-5 md:grid-cols-2 lg:grid-cols-3">
            {bundles.map((bundle) => {
              // A held bundle upgrades along its own tiers; a held Classic course along the server's Classic pairs (for example the
              // Classic course to the Full Course + Website Practice: only that pair is priced as a difference).
              const upgrade =
                ownedBundle?.upgrades.find((option) => option.toCode === bundle.code)
                ?? (ownedBundle
                  ? null
                  : data?.classicUpgrades.find(
                      (option) => option.fromCode.toLowerCase() === ownedCode && option.toCode.toLowerCase() === bundle.code.toLowerCase(),
                    ) ?? null);
              const owned = ownedCode !== '' && ownedCode === bundle.code.toLowerCase();
              return (
                <BundleCard
                  key={bundle.code}
                  bundle={bundle}
                  format={selection.format}
                  hero={bundle.code === heroCode}
                  highlighted={highlightCode === bundle.code}
                  owned={owned}
                  upgradeFrom={upgrade ? { name: ownedBundle?.name ?? 'your Classic course', difference: upgrade.difference } : null}
                  newPurchaseNote={holdsCourse && !owned && !upgrade}
                  showUpgrades={!stale}
                  disabled={stale}
                  onAdd={handleAdd}
                />
              );
            })}
          </div>
        )}
      </div>
    );
  };

  const formatLabel =
    data?.formats.find((format) => format.id === selection.format)?.label ??
    (selection.format === 'paper' ? 'Paper-Based' : 'Computer-Based');
  const showSkeleton = loading || !selection.ready;
  const paperOffered = selection.formats.includes('paper');

  return (
    <section
      id="course-bundles"
      aria-label="Full Courses and Crash Courses"
      className="scroll-mt-20 space-y-6"
      data-catalog-version={data?.catalogVersion || undefined}
    >
      <LearnerSurfaceSectionHeader
        eyebrow="Choose your course"
        title="Full Courses and Crash Courses"
        description={
          paperOffered
            ? 'Pick your profession and your exam format. The price is the same for Paper-Based and Computer-Based exams.'
            : 'Pick your profession. These courses are Computer-Based.'
        }
      />

      <Card id="bundle-format-card" padding="md" className="scroll-mt-24">
        <div className="grid gap-5 lg:grid-cols-2">
          <ProfessionSelector
            value={selection.profession}
            onChange={selection.setProfession}
            professions={data?.professions}
            ownCategory={selection.ownCategory}
          />
          {/* The format selector is removed when Computer-Based is the only format the profession is offered (Paper-Based is Medicine
              and Nursing only): never a lone chip, never Paper-Based shown disabled. Held back until the learner's profession is known. */}
          {selection.ready && paperOffered ? (
            <ExamFormatSelector
              value={selection.format}
              onChange={selection.changeFormat}
              formats={data?.formats}
              saveState={selection.formatSaveState}
              signedIn={selection.signedIn}
              unchosen={!selection.formatKnown}
            />
          ) : null}
        </div>
      </Card>

      {formatPrompt && paperOffered && !selection.formatKnown ? (
        <InlineAlert variant="warning">
          Choose Computer-Based or Paper-Based above before adding a course, so your Listening and Reading exams are set up correctly.
        </InlineAlert>
      ) : null}

      {loadFailed ? (
        <InlineAlert
          variant="error"
          action={
            <Button type="button" variant="outline" size="sm" onClick={retry}>
              Retry
            </Button>
          }
        >
          {data
            ? 'We could not refresh the course prices, so what you see may be out of date. Adding a course to your cart is paused until they load again.'
            : 'The course prices could not be loaded right now. Please try again.'}
        </InlineAlert>
      ) : null}

      {showSkeleton ? (
        <div className="space-y-8">
          <BundleSkeletonGrid />
          <BundleSkeletonGrid />
        </div>
      ) : data ? (
        <div className="space-y-10">
          {renderFamily(
            fullFamily,
            fullBundles,
            'Full OET Courses',
            `For ${courseCategoryLabel(selection.profession)} candidates, shown for ${formatLabel} exams.`,
          )}
          {renderFamily(crashFamily, crashBundles, 'Full Crash Courses', CRASH_NOTE)}
        </div>
      ) : null}
    </section>
  );
}
