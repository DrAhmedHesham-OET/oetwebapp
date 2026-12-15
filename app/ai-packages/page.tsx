'use client';

import { packageHighlight } from '@/lib/catalog-benefits';
import { PackageBenefitList, PackageHighlightBanner } from '@/components/domain/catalog/package-benefits';
import { AccessText, PackageDescription } from '@/components/domain/catalog/access-text';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import { CheckCircle2, ClipboardCheck, ClipboardList, CreditCard, FileText, Headphones, Mic2, PackageCheck, ShoppingCart } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { ErrorState } from '@/components/ui/empty-error';
import { Skeleton } from '@/components/ui/skeleton';
import { Tabs, TabPanel } from '@/components/ui/tabs';
import { useAuth } from '@/contexts/auth-context';
import { fetchAiPackages, fetchMyAiPackageCredits, fetchPublicCatalog } from '@/lib/api';
import type { AiPackage, AiPackageCreditSnapshot, AiPackagesResponse } from '@/lib/billing-types';
import { formatMoney } from '@/lib/money';
import { StruckPrice } from '@/components/domain/catalog/struck-price';
import { useAddToCart } from '@/lib/cart/use-add-to-cart';
import { useRevalidateOnResume } from '@/hooks/use-revalidate-on-resume';
import { CartNavButton } from '@/components/cart';
import { CreditBalanceCard, hasVisibleCreditActivity } from '@/components/domain/billing/credit-balance-card';
import type { CatalogPresentation } from '@/lib/catalog-presentation';
import {
  resolveWebsitePackageByCode,
  resolveWebsitePackageBySlug,
  resolveWebsitePackageWithOverlay,
  resolveWebsiteSections,
  groupPackagesBySection,
  websitePackageNumber,
  SEPARATE_AI_PACKAGES_GROUP,
  type WebsitePackage,
  type WebsiteSectionKey,
} from '@/lib/catalog-website-packages';

type PackageTab = 'full' | 'separate' | 'mock';
type SeparateKey = 'listening' | 'reading' | 'writing' | 'speaking';

// /ai-packages?tab=separate&skill=writing|speaking (from the Writing / Speaking website calls to action): the page
// shows only that skill's Starter / Standard / Pro packages and pre-selects the first one.
function parseSkill(value: string | null | undefined): SeparateKey | null {
  return value === 'listening' || value === 'reading' || value === 'writing' || value === 'speaking' ? value : null;
}

// `sectionKey` is the website section whose admin-edited title replaces `label`.
const SEPARATE_SECTIONS: Array<{
  key: SeparateKey;
  sectionKey: WebsiteSectionKey;
  label: string;
  icon: React.ReactNode;
}> = [
  { key: 'listening', sectionKey: 'listening', label: 'Listening Practice Packages', icon: <Headphones className="h-4 w-4" /> },
  { key: 'reading', sectionKey: 'reading', label: 'Reading Practice Packages', icon: <FileText className="h-4 w-4" /> },
  { key: 'writing', sectionKey: 'writing-ai', label: 'Writing Assessment Packages', icon: <ClipboardCheck className="h-4 w-4" /> },
  { key: 'speaking', sectionKey: 'speaking-ai', label: 'Speaking Assessment Packages', icon: <Mic2 className="h-4 w-4" /> },
];

// Packages outside the 30-50 range that this page also sells: the two skill Ultimate tiers (70/71) and Listening & Reading
// Pro (69). The backend only returns them once published (Active).
const SKILL_ULTIMATE_CODES = new Set(['pkg_writing_ultimate', 'pkg_speaking_ultimate', 'pkg_lr_pro']);

// Static package: decides which rows belong on this page and in what order.
function canonicalAiPackage(pkg: AiPackage): WebsitePackage | undefined {
  const websitePackage = resolveWebsitePackageByCode(pkg.code);
  return websitePackage &&
    ((websitePackage.packageNo >= 30 && websitePackage.packageNo <= 50) || SKILL_ULTIMATE_CODES.has(websitePackage.code))
    ? websitePackage
    : undefined;
}

// The same package with the admin overlay applied: the copy actually shown.
function displayAiPackage(pkg: AiPackage, presentation?: CatalogPresentation | null): WebsitePackage | undefined {
  const websitePackage = canonicalAiPackage(pkg);
  return websitePackage ? resolveWebsitePackageWithOverlay(websitePackage, presentation) : undefined;
}

// Every row this page sells, once each, in factory order. The backend buckets (full / separate / mock) are not used for
// placement: a package can sit in two sections, so the sections come from the live placement setting instead.
function canonicalAiRows(packages: AiPackagesResponse): AiPackage[] {
  const seen = new Set<string>();
  return [
    ...packages.full,
    ...packages.separate.listening,
    ...packages.separate.reading,
    ...packages.separate.writing,
    ...packages.separate.speaking,
    ...packages.mock,
  ]
    .filter((pkg) => {
      const code = canonicalAiPackage(pkg)?.code;
      if (!code || seen.has(code)) return false;
      seen.add(code);
      return true;
    })
    .sort(
      (left, right) =>
        (canonicalAiPackage(left)?.packageNo ?? Number.MAX_SAFE_INTEGER) -
        (canonicalAiPackage(right)?.packageNo ?? Number.MAX_SAFE_INTEGER),
    );
}

export default function AiPackagesPage() {
  const router = useRouter();
  const searchParams = useSearchParams();
  const { isAuthenticated, loading: authLoading } = useAuth();
  const { addToCart } = useAddToCart();
  const [activeTab, setActiveTab] = useState<PackageTab>('full');
  const [packages, setPackages] = useState<AiPackagesResponse | null>(null);
  const [credits, setCredits] = useState<AiPackageCreditSnapshot | null>(null);
  const [loading, setLoading] = useState(true);
  const [busyCode, setBusyCode] = useState<string | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [presentation, setPresentation] = useState<CatalogPresentation | null>(null);
  const submittingRef = useRef(false);
  // Read at click time so a late presentation reply never changes startCheckout's identity,
  // which would re-run the ?package= auto-checkout effect below.
  const presentationRef = useRef<CatalogPresentation | null>(null);
  // The ?package= code already added to the cart, so a refetch of the rows never adds it again.
  const autoAddedCodeRef = useRef<string | null>(null);
  const packagesRequestRef = useRef(0);
  const hasPackagesRef = useRef(false);

  useEffect(() => {
    presentationRef.current = presentation;
  }, [presentation]);

  const skill = parseSkill(searchParams?.get('skill'));

  // Deep link from the dashboard ("Individual Skill Packages") opens the right tab: /ai-packages?tab=separate.
  // A skill deep link always opens the individual skill packages.
  useEffect(() => {
    const tab = searchParams?.get('tab');
    if (parseSkill(searchParams?.get('skill'))) setActiveTab('separate');
    else if (tab === 'full' || tab === 'separate' || tab === 'mock') setActiveTab(tab);
  }, [searchParams]);

  // Admin package copy rides on the public catalogue. It never blocks the page: until it
  // arrives (or if it cannot be loaded) the static package copy is shown, and a failed refresh
  // keeps the copy already loaded.
  const loadPresentation = useCallback(async () => {
    try {
      const catalog = await fetchPublicCatalog();
      setPresentation(catalog.presentation ?? null);
    } catch {
      // Keep the static defaults or the copy already loaded.
    }
  }, []);

  useEffect(() => {
    void loadPresentation();
  }, [loadPresentation]);

  // First load and the silent refresh on resume: `loading` never flips back to true and a
  // failed refresh keeps the rows already on screen. A newer request supersedes an older one.
  const loadPackages = useCallback(async () => {
    packagesRequestRef.current += 1;
    const requestId = packagesRequestRef.current;
    try {
      const result = await fetchAiPackages();
      if (requestId !== packagesRequestRef.current) return;
      hasPackagesRef.current = true;
      setPackages(result);
      setLoadError(null);
    } catch (error) {
      if (requestId !== packagesRequestRef.current) return;
      if (!hasPackagesRef.current) {
        setLoadError(error instanceof Error ? error.message : 'Could not load packages.');
      }
    } finally {
      if (requestId === packagesRequestRef.current) setLoading(false);
    }
  }, []);

  useEffect(() => {
    void loadPackages();
    return () => {
      // Drop the reply of any request still in flight once this page is gone.
      packagesRequestRef.current += 1;
    };
  }, [loadPackages]);

  useRevalidateOnResume(() => {
    void loadPresentation();
    void loadPackages();
  });

  useEffect(() => {
    if (!isAuthenticated) {
      setCredits(null);
      return;
    }

    let cancelled = false;
    fetchMyAiPackageCredits()
      .then((result) => {
        if (!cancelled) setCredits(result);
      })
      .catch(() => {
        if (!cancelled) setCredits(null);
      });
    return () => {
      cancelled = true;
    };
  }, [isAuthenticated]);

  const allRows = useMemo(() => (packages ? canonicalAiRows(packages) : []), [packages]);

  // Sections follow the live placement setting (Admin > Pricing > Storefront > Placement): a package can be listed in more
  // than one section, in the admin's order. Only rows the backend returned (published, on sale) are ever listed.
  const visiblePackages = useMemo<AiPackagesResponse | null>(() => {
    if (!packages) return null;
    const rowByCode = new Map(allRows.map((row) => [canonicalAiPackage(row)!.code, row] as const));
    const grouped = groupPackagesBySection(allRows.map((row) => canonicalAiPackage(row)!), presentation);
    const rowsFor = (key: WebsiteSectionKey) => (grouped.get(key) ?? []).map((pkg) => rowByCode.get(pkg.code)!);
    return {
      ...packages,
      full: rowsFor('ai'),
      separate: {
        listening: rowsFor('listening'),
        reading: rowsFor('reading'),
        writing: rowsFor('writing-ai'),
        speaking: rowsFor('speaking-ai'),
      },
      mock: rowsFor('mock'),
    };
  }, [packages, allRows, presentation]);

  const visibleCount = allRows.length;

  // A skill deep link shows only that skill's Starter / Standard / Pro and pre-selects the first (Starter).
  const preselectedCode = skill ? visiblePackages?.separate[skill][0]?.code ?? null : null;
  useEffect(() => {
    if (!preselectedCode || loading) return;
    document.getElementById(`pkg-${preselectedCode}`)?.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }, [loading, preselectedCode]);

  // Tab and sub-section headings follow the admin's section title overrides.
  const sections = useMemo(() => resolveWebsiteSections(presentation?.websitePackages?.sections), [presentation]);
  const sectionTitle = (key: WebsiteSectionKey, fallback: string) =>
    sections.find((section) => section.key === key)?.title ?? fallback;
  const sectionDescription = (key: WebsiteSectionKey) =>
    sections.find((section) => section.key === key)?.description ?? '';

  const startCheckout = useCallback(async (pkg: AiPackage) => {
    if (authLoading) return;
    if (!isAuthenticated) {
      // Keep the whole selection (tab, skill) in the return address, so signing in or registering lands on the same view.
      const returnParams = new URLSearchParams(searchParams?.toString() ?? '');
      returnParams.set('package', pkg.code);
      router.push(`/sign-in?next=${encodeURIComponent(`/ai-packages?${returnParams.toString()}`)}`);
      return;
    }
    if (submittingRef.current) return;
    submittingRef.current = true;
    setBusyCode(pkg.code);
    addToCart({
      code: pkg.code,
      kind: 'addon',
      name: displayAiPackage(pkg, presentationRef.current)?.name ?? pkg.name,
      price: pkg.price,
      currency: pkg.currency,
    });
    setBusyCode(null);
    submittingRef.current = false;
  }, [authLoading, isAuthenticated, router, addToCart, searchParams]);

  useEffect(() => {
    const code = searchParams?.get('package');
    if (!code || !packages || authLoading || !isAuthenticated || submittingRef.current) return;
    if (autoAddedCodeRef.current === code) return;
    // Every sellable row, whichever section it is listed in: a placement change never breaks a package link.
    const requestedPackage = resolveWebsitePackageBySlug(code) ?? resolveWebsitePackageByCode(code);
    const selected = allRows.find(
      (pkg) => (resolveWebsitePackageByCode(pkg.code)?.code ?? pkg.code) === (requestedPackage?.code ?? code),
    );
    if (selected) {
      autoAddedCodeRef.current = code;
      void startCheckout(selected);
    }
  }, [allRows, authLoading, isAuthenticated, packages, searchParams, startCheckout]);

  // A package listed in two sections is drawn twice (one product, one cart line): the first copy keeps `pkg-<code>`,
  // the other gets a distinct id so ids stay unique.
  const renderedCodes = new Set<string>();
  const renderCard = (pkg: AiPackage, sectionKey: string) => {
    const websitePackage = displayAiPackage(pkg, presentation);
    if (!websitePackage) return null;
    const packageNo = websitePackageNumber(websitePackage);
    const preselected = pkg.code === preselectedCode;
    const highlight = packageHighlight(websitePackage);
    const firstCopy = !renderedCodes.has(pkg.code);
    renderedCodes.add(pkg.code);
    return (
    <article
      key={pkg.code}
      id={firstCopy ? `pkg-${pkg.code}` : `pkg-${pkg.code}--${sectionKey}`}
      className={`flex min-h-[320px] scroll-mt-24 flex-col rounded-lg border bg-surface p-5 shadow-sm ${preselected ? 'border-primary ring-2 ring-primary/40' : 'border-border'}`}
    >
      {highlight ? (
        <div className={`-mx-5 -mt-5 mb-4 overflow-hidden rounded-t-lg ${highlight.tone === 'unlimited' ? 'border-t-[3px] border-t-[#D4AF37]' : ''}`}>
          <PackageHighlightBanner highlight={highlight} />
        </div>
      ) : null}
      <div className="flex items-start justify-between gap-3">
        <div>
          {preselected ? (
            <p className="mb-1 inline-flex items-center gap-1 rounded-full bg-primary/10 px-2 py-0.5 text-2xs font-bold uppercase tracking-wide text-primary">
              <CheckCircle2 className="h-3 w-3" aria-hidden="true" /> Selected
            </p>
          ) : null}
          {packageNo != null ? (
            <p className="text-2xs font-bold uppercase tracking-[0.14em] text-muted">
              Package {packageNo}
            </p>
          ) : null}
          <h2 className="mt-1 text-lg font-semibold text-navy">{websitePackage.name}</h2>
        </div>
        <div className="flex flex-wrap justify-end gap-1.5">
          {websitePackage.badges.map((badge, badgeIndex) => (
            <span key={`${badgeIndex}-${badge}`} className="rounded-full bg-primary/10 px-2 py-1 text-xs font-semibold text-primary">
              {badge}
            </span>
          ))}
        </div>
      </div>
      <div className="mt-3 flex flex-wrap gap-1.5">
        {websitePackage.metaChips.map((chip, chipIndex) => (
          <span key={`${chipIndex}-${chip}`} className="rounded-full bg-background-light px-2.5 py-0.5 text-2xs font-semibold text-muted">
            <AccessText text={chip} isChip />
          </span>
        ))}
      </div>
      <p className="mt-2 text-xs text-muted">
        <span className="font-semibold text-navy">Category:</span> {websitePackage.category}
      </p>
      <PackageDescription text={websitePackage.description} className="mt-3 whitespace-pre-line text-sm leading-6 text-muted" />
      <p className="mt-3 text-sm text-muted">
        <span className="font-semibold text-navy">Format:</span> {websitePackage.formatLine}
      </p>
      <p className="mt-4 flex items-baseline gap-3 text-3xl font-semibold text-navy">
        {formatMoney(pkg.price, { currency: pkg.currency })}
        {pkg.originalPrice != null && pkg.originalPrice > pkg.price ? (
          <StruckPrice className="text-lg font-medium">{formatMoney(pkg.originalPrice, { currency: pkg.currency })}</StruckPrice>
        ) : null}
      </p>
      <PackageBenefitList features={websitePackage.features} className="mt-4 flex-1" />
      <p className="mt-4 whitespace-pre-line rounded-lg border border-border bg-background-light px-3 py-2 text-sm text-navy">
        <span className="font-bold">Best for:</span> {websitePackage.bestFor}
      </p>
      <Button className="mt-5" fullWidth loading={busyCode === pkg.code} onClick={() => startCheckout(pkg)}>
        <ShoppingCart className="h-4 w-4" />
        Add to cart
      </Button>
    </article>
    );
  };

  return (
    <main className="page-safe-frame bg-background text-navy">
      <section className="border-b border-border bg-surface">
        <div className="mx-auto flex max-w-7xl flex-col gap-6 px-4 py-8 sm:px-6 lg:px-8">
          <div className="flex flex-col gap-4 md:flex-row md:items-end md:justify-between">
            <div>
              <p className="text-sm font-semibold uppercase text-primary">OET Packages</p>
              <h1 className="mt-2 text-3xl font-semibold tracking-tight text-navy sm:text-4xl">Choose your OET package</h1>
              <p className="mt-3 max-w-3xl text-sm leading-6 text-muted">
                Assessment and exam prep packages, individual skill packages, and full mock exam packages are sold as one-time GBP purchases.
              </p>
            </div>
            <div className="flex items-center gap-3">
              <Link className="inline-flex items-center gap-2 text-sm font-semibold text-primary hover:text-primary-dark" href="/billing">
                <CreditCard className="h-4 w-4" />
                Billing dashboard
              </Link>
              <CartNavButton />
            </div>
          </div>

          {credits && hasVisibleCreditActivity(credits) ? <CreditBalanceCard snapshot={credits} /> : null}
        </div>
      </section>

      <section className="mx-auto max-w-7xl px-4 py-8 sm:px-6 lg:px-8">
        <Tabs
          tabs={[
            { id: 'full', label: sectionTitle('ai', 'Assessment & Exam Prep Packages'), icon: <PackageCheck className="h-4 w-4" /> },
            { id: 'separate', label: SEPARATE_AI_PACKAGES_GROUP.title, icon: <ClipboardCheck className="h-4 w-4" /> },
            { id: 'mock', label: sectionTitle('mock', 'Full Mock Exam Packages'), icon: <ClipboardList className="h-4 w-4" /> },
          ]}
          activeTab={activeTab}
          onChange={(tab: string) => setActiveTab(tab as PackageTab)}
        />

        {loading ? (
          <div className="mt-6 grid gap-4 lg:grid-cols-3">
            {Array.from({ length: 6 }).map((_, index) => <Skeleton key={index} className="h-80 rounded-lg" />)}
          </div>
        ) : !packages ? (
          <ErrorState
            className="mt-6"
            title="Packages could not be loaded"
            message={loadError ?? 'Could not load packages.'}
            onRetry={() => void loadPackages()}
            retryLabel="Try again"
          />
        ) : visibleCount === 0 ? (
          <InlineAlert className="mt-6" variant="info">No packages are available yet.</InlineAlert>
        ) : (
          <>
            <TabPanel id="full" activeTab={activeTab}>
              {sectionDescription('ai') ? (
                <p className="mt-6 max-w-3xl text-sm text-muted">{sectionDescription('ai')}</p>
              ) : null}
              <div className="mt-4 grid gap-4 lg:grid-cols-3">{visiblePackages?.full.map((pkg) => renderCard(pkg, 'ai'))}</div>
            </TabPanel>
            <TabPanel id="separate" activeTab={activeTab}>
              <div className="mt-6 space-y-5 sm:space-y-8">
                <div>
                  <h2 className="text-2xl font-semibold tracking-tight text-navy">
                    {SEPARATE_AI_PACKAGES_GROUP.title}
                  </h2>
                  <p className="mt-1 text-sm text-muted">{SEPARATE_AI_PACKAGES_GROUP.description}</p>
                </div>
                {skill ? (
                  <p className="text-sm text-muted">
                    Showing the {sectionTitle(
                      SEPARATE_SECTIONS.find((section) => section.key === skill)?.sectionKey ?? 'writing-ai',
                      skill,
                    )}{' '}
                    only.{' '}
                    <Link className="font-semibold text-primary hover:text-primary-dark" href="/ai-packages?tab=separate">
                      See all skill packages
                    </Link>
                  </p>
                ) : null}
                {SEPARATE_SECTIONS.filter((section) => !skill || section.key === skill).map((section) => (
                  <section key={section.key}>
                    <h2 className="flex items-center gap-2 text-xl font-semibold text-navy">{section.icon}{sectionTitle(section.sectionKey, section.label)}</h2>
                    {sectionDescription(section.sectionKey) ? (
                      <p className="mt-1 max-w-3xl text-sm text-muted">{sectionDescription(section.sectionKey)}</p>
                    ) : null}
                    <div className="mt-3 grid gap-4 lg:grid-cols-3">{visiblePackages?.separate[section.key].map((pkg) => renderCard(pkg, section.sectionKey))}</div>
                  </section>
                ))}
              </div>
            </TabPanel>
            <TabPanel id="mock" activeTab={activeTab}>
              <div className="mt-6 grid gap-4 lg:grid-cols-3">{visiblePackages?.mock.map((pkg) => renderCard(pkg, 'mock'))}</div>
            </TabPanel>
          </>
        )}
      </section>
    </main>
  );
}
