'use client';

import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import Image from 'next/image';
import { useSearchParams } from 'next/navigation';
import { ArrowRight, CalendarClock, Globe2 } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { isApiError } from '@/lib/api/client';
import { fetchAdsLanding, type AdsAttribution, type AdsExamFormat, type AdsLanding, type AdsList, type AdsSection } from '@/lib/api/ads-funnel';
import { fetchPublicCatalog } from '@/lib/api/catalog';
import { fetchCatalogBundles, findCatalogBundle } from '@/lib/api/catalog-bundles';
import { buildAdsCard, formatAdsPrice, type AdsCard } from '@/lib/ads-funnel/cards';
import {
  ADS_SELECTION_PARAMS,
  browserLocaleHints,
  captureAdsAttribution,
  saveAdsContext,
} from '@/lib/ads-funnel/state';
import type { CatalogPresentation } from '@/lib/catalog-presentation';
import { trackAdsEvent, trackAdsEventOnce } from '@/lib/marketing/tags';
import type { CatalogBundlesResponse } from '@/lib/types/catalog-bundles';
import { cn } from '@/lib/utils';
import { AdsCheckoutPanel, type AdsCheckoutSelection } from './ads-checkout-panel';
import { AdsCompare } from './ads-compare';
import { AdsFooter } from './ads-footer';
import { AdsFreeTrialBanner } from './ads-free-trial-banner';
import { AdsHero } from './ads-hero';
import styles from './ads-landing.module.css';
import { AdsPackageCard } from './ads-package-card';
import { AdsProof } from './ads-proof';
import { AdsTrustMetrics } from './ads-trust-metrics';
import { AdsFaq, AdsFinalCta, AdsHowItWorks, AdsTeacher, AdsWhy } from './ads-story';

// Matches AdsLandingService.MaxItemsPerList (seven since 5 Dec 2026: Individual Skills plus the Listening & Reading Pro bundle).
const MAX_CARDS = 7;
/** The ISO "unknown country" code: the server then shows US dollars. */
const OTHER_COUNTRY = 'ZZ';

type Selection = { profession: string | null; format: string | null; category: string | null; sub: string | null; product: string | null };

function readSelection(params: { get(key: string): string | null } | null): Selection {
  const get = (key: string) => {
    const value = params?.get(key)?.trim();
    return value ? value.slice(0, 64) : null;
  };
  return { profession: get('profession'), format: get('format'), category: get('category'), sub: get('sub'), product: get('product') };
}

/** The current address with the selections replaced; every other parameter (utm_*, click ids) is kept. */
function selectionQuery(selection: Selection): string {
  const params = new URLSearchParams(typeof window === 'undefined' ? '' : window.location.search);
  for (const key of ADS_SELECTION_PARAMS) {
    const value = selection[key];
    if (value) params.set(key, value);
    else params.delete(key);
  }
  return params.toString();
}

function findList(lists: AdsList[], section: AdsSection, sub: string | null, profession: string, format: string): AdsList | null {
  const subId = section.subTabs.length > 0 ? sub : null;
  const candidates = lists.filter(
    (list) => list.sectionId === section.id && (list.subTabId ?? null) === subId && list.professionId === profession,
  );
  return candidates.find((list) => list.format === format) ?? candidates.find((list) => list.format === 'all') ?? null;
}

/** The ads landing page (owner spec v1.2 pages 4-10): hero, three-stage selection, up to six cards, compare, fast checkout. */
export function AdsLandingPage() {
  const searchParams = useSearchParams();
  const [selection, setSelection] = useState<Selection>(() => readSelection(searchParams));
  const [countryChoice, setCountryChoice] = useState<string | null>(null);
  const [landing, setLanding] = useState<AdsLanding | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [presentation, setPresentation] = useState<CatalogPresentation | null>(null);
  const [bundles, setBundles] = useState<CatalogBundlesResponse | null>(null);
  const [attribution, setAttribution] = useState<AdsAttribution>({});
  const [compare, setCompare] = useState<string[]>([]);
  const [checkout, setCheckout] = useState<AdsCheckoutSelection | null>(null);
  const [reloadKey, setReloadKey] = useState(0);
  const [disabled, setDisabled] = useState(false);
  const highlightedRef = useRef(false);
  const heroRef = useRef<HTMLDivElement>(null);
  const packagesRef = useRef<HTMLElement>(null);
  const [heroVisible, setHeroVisible] = useState(true);
  const [packagesVisible, setPackagesVisible] = useState(false);

  // The sticky "View Packages & Prices" bar shows once the hero is passed, and steps aside while the packages are on screen.
  useEffect(() => {
    const watch = (element: Element | null, set: (visible: boolean) => void) => {
      if (!element) return null;
      const observer = new IntersectionObserver(([entry]) => set(Boolean(entry?.isIntersecting)));
      observer.observe(element);
      return observer;
    };
    const hero = watch(heroRef.current, setHeroVisible);
    const packages = watch(packagesRef.current, setPackagesVisible);
    return () => {
      hero?.disconnect();
      packages?.disconnect();
    };
  }, [disabled]);

  const scrollToSection = useCallback((id: string) => {
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    document.getElementById(id)?.scrollIntoView({ behavior: reduce ? 'auto' : 'smooth', block: 'start' });
  }, []);

  useEffect(() => {
    // Campaign and click identifiers stay in page state; they go to the server with the code request only.
    // eslint-disable-next-line react-hooks/set-state-in-effect -- the URL and referrer exist only after mount
    setAttribution(captureAdsAttribution(new URLSearchParams(window.location.search)));
  }, []);

  useEffect(() => {
    let cancelled = false;
    const { tz, lang } = browserLocaleHints();
    setLoading(true);
    setError(null);
    fetchAdsLanding({ country: countryChoice, tz, lang })
      .then((data) => {
        if (cancelled) return;
        setLanding(data);
        trackAdsEventOnce('landing', 'landing_page_view', { currency: data.currency.code });
      })
      .catch((err) => {
        if (cancelled) return;
        // The admin switched the page off: a friendly dead end, never an error screen.
        if (isApiError(err) && err.code === 'ads_page_disabled') setDisabled(true);
        else setError('We could not load the packages right now. Please try again.');
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [countryChoice, reloadKey]);

  // The shared catalogue copy (admin overlay) and the bundle quantities. Failures leave the static copy in place.
  useEffect(() => {
    let cancelled = false;
    fetchPublicCatalog()
      .then((catalog) => {
        if (!cancelled) setPresentation(catalog.presentation ?? null);
      })
      .catch(() => {});
    fetchCatalogBundles()
      .then((data) => {
        if (!cancelled) setBundles(data);
      })
      .catch(() => {});
    return () => {
      cancelled = true;
    };
  }, []);

  const update = useCallback((patch: Partial<Selection>) => {
    setSelection((current) => {
      const next = { ...current, ...patch };
      const query = selectionQuery(next);
      try {
        window.history.replaceState(window.history.state, '', `${window.location.pathname}${query ? `?${query}` : ''}`);
      } catch {
        // History blocked: the selection still works on this page.
      }
      return next;
    });
    setCompare([]);
  }, []);

  const visibleSections = useMemo(() => (landing?.sections ?? []).filter((section) => section.visible), [landing]);
  const activeProfession = landing?.professions.find((p) => p.id === selection.profession) ?? null;
  const professionValid = activeProfession !== null;
  // Paper-Based is Medicine and Nursing only (product rule 5 Dec 2026). For any other profession the format step is not shown, Computer-Based
  // is the format, and a Paper-Based link, a stale selection or a cached reply is coerced to it here, before a card or a checkout is built.
  const paperOffered = Boolean(activeProfession?.formats.includes('paper'));
  const format: string | null = activeProfession && !paperOffered ? 'computer' : selection.format;
  const formatOptions = (landing?.formats ?? []).filter((option) => !activeProfession || activeProfession.formats.includes(option.id as AdsExamFormat));
  const formatValid = Boolean(format && formatOptions.some((option) => option.id === format));
  const activeSection = visibleSections.find((section) => section.id === selection.category) ?? visibleSections[0] ?? null;
  const visibleSubTabs = activeSection?.subTabs ?? [];
  const activeSub = visibleSubTabs.find((tab) => tab.id === selection.sub)?.id ?? visibleSubTabs[0]?.id ?? null;
  const mocksSoon = activeSection?.id === 'mocks' && (activeSection.comingSoon || !landing?.mocks.enabled);
  // Once the Mock Exam Centre is released, its packages are bought in the Centre's own catalogue.
  const mocksOpen = activeSection?.id === 'mocks' && !mocksSoon;

  const cards = useMemo<AdsCard[]>(() => {
    if (!landing || !activeSection || !professionValid || !formatValid || mocksSoon || mocksOpen) return [];
    const list = findList(landing.lists, activeSection, activeSub, selection.profession!, format!);
    if (!list) return [];
    const result: AdsCard[] = [];
    for (const item of list.items) {
      const product = landing.products[item.code];
      if (!product) continue;
      if (product.formats.length > 0 && !product.formats.includes(format!)) continue;
      if (product.professions.length > 0 && !product.professions.includes('all') && !product.professions.includes(selection.profession!)) continue;
      result.push(buildAdsCard(item, product, presentation, findCatalogBundle(bundles, product.code), format));
      if (result.length >= MAX_CARDS) break;
    }
    return result;
  }, [activeSection, activeSub, bundles, format, formatValid, landing, mocksOpen, mocksSoon, presentation, professionValid, selection.profession]);

  useEffect(() => {
    const category = activeSection ? `${activeSection.id}${activeSub ? `/${activeSub}` : ''}` : null;
    for (const card of cards) {
      trackAdsEventOnce(`${category}:${card.code}`, 'view_item', {
        itemId: card.code,
        itemCategory: category,
        value: card.product.displayPrice,
        currency: card.product.displayCurrency,
      });
    }
  }, [activeSection, activeSub, cards]);

  // A deep-linked product is highlighted and scrolled to once; it stays an ordinary, editable choice.
  useEffect(() => {
    if (highlightedRef.current || !selection.product || cards.length === 0) return;
    const target = document.getElementById(`ads-card-${selection.product}`);
    if (!target) return;
    highlightedRef.current = true;
    target.scrollIntoView({ behavior: 'smooth', block: 'center' });
  }, [cards, selection.product]);

  const compareCards = compare
    .map((code) => cards.find((card) => card.code === code))
    .filter((card): card is AdsCard => Boolean(card));

  const startCheckout = (card: AdsCard) => {
    const category = activeSection ? `${activeSection.id}${activeSub ? `/${activeSub}` : ''}` : null;
    trackAdsEvent('select_item', { itemId: card.code, itemCategory: category, value: card.product.displayPrice, currency: card.product.displayCurrency });
    update({ product: card.code, format });
    setCheckout({
      card,
      professionId: selection.profession,
      examFormat: format,
      country: landing?.currency.country ?? null,
      displayCurrency: landing?.currency.code ?? null,
      attribution,
    });
  };

  const saveForCheckout = (chosen: AdsCheckoutSelection) => {
    const query = selectionQuery({ ...selection, format: chosen.examFormat, product: chosen.card.code });
    saveAdsContext({
      attribution: chosen.attribution,
      professionId: chosen.professionId,
      examFormat: chosen.examFormat,
      productCode: chosen.card.code,
      productKind: chosen.card.kind,
      country: chosen.country,
      displayCurrency: chosen.displayCurrency,
      backHref: `/go${query ? `?${query}` : ''}`,
    });
  };

  const currency = landing?.currency ?? null;
  // "From" uses the cheapest package actually on sale on this page, in the visitor's own currency.
  const fromPrice = useMemo(() => {
    const priced = Object.values(landing?.products ?? {}).filter((product) => product.displayPrice > 0);
    if (priced.length === 0) return null;
    const cheapest = priced.reduce((low, product) => (product.displayPrice < low.displayPrice ? product : low));
    return formatAdsPrice(cheapest.displayPrice, cheapest.displayCurrency);
  }, [landing]);
  const showSticky = !heroVisible && !packagesVisible && !checkout;
  const localCurrencies = [...new Set((currency?.supportedCountries ?? []).map((country) => country.currency).filter((code) => code !== 'USD'))].join(', ');
  // Paper-Based is Medicine and Nursing only (product rule 5 Dec 2026): a profession that is not offered it is never told about it here.
  const formatFaq: readonly [string, string] = professionValid && !paperOffered
    ? ['Which exam format are the packages for?', 'The courses and packages for your profession are Computer-Based, and every package shown matches it.']
    : ['Computer-based or paper-based?', 'Medicine and Nursing candidates choose the format they are sitting, and we only show packages and practice that match it. Every other profession studies Computer-Based.'];
  const faq = [
    [
      'Which package is right for me?',
      'If your exam is more than two months away, a Full Course gives you time to learn and practise every sub-test. If it is close, a Crash Course is built for speed. If you only need Writing or Speaking, choose an Individual Skills package.',
    ],
    [
      'How quickly do I get access?',
      'Card, Apple Pay and Google Pay payments are confirmed straight away. Once you have finished your account, your access opens as soon as we verify your order. Bank transfers are verified once we confirm the funds.',
    ],
    [
      'Which currency will I pay in?',
      `You see and pay every price in ${currency?.code ?? 'your local currency'}: the same amount on this page, at checkout and on your receipt.${
        localCurrencies ? ` We show local prices in ${localCurrencies} for those countries, and US dollars everywhere else.` : ''
      }`,
    ],
    formatFaq,
    ['How long can I use it?', 'Most packages give 6 months of access. The Ultimate course gives a full year, and TutorBook updates stay with you even after access ends.'],
    ['Do I need an account first?', 'No. Enter your name and email, confirm a 6-digit code, pay, then finish your account. It takes a few minutes.'],
  ] as const;
  const countryName = currency?.country
    ? currency.supportedCountries.find((country) => country.code === currency.country)?.name ?? currency.country
    : null;

  if (disabled) {
    return (
      <div className="flex min-h-[var(--app-viewport-height,100dvh)] flex-col bg-background-light text-navy">
        <main className="mx-auto flex w-full max-w-xl flex-1 flex-col items-center justify-center px-4 py-16 text-center">
          <h1 className="text-2xl font-bold">This offer page is not available</h1>
          <p className="mt-2 text-sm text-muted">Please visit our website to see every course and package.</p>
          <Button asChild className="mt-6">
            <a href="https://oetwithdrhesham.co.uk">Go to oetwithdrhesham.co.uk</a>
          </Button>
        </main>
        <AdsFooter />
      </div>
    );
  }

  return (
    <div className="min-h-[var(--app-viewport-height,100dvh)] bg-background-light text-navy">
      <header className="sticky top-0 z-40 border-b border-border bg-surface/90 backdrop-blur-md">
        <div className="mx-auto flex max-w-6xl items-center justify-between gap-3 px-4 py-2.5 sm:px-6">
          <Image
            src="/brand/oet-with-dr-hesham-logo.png"
            alt="OET with Dr Hesham"
            width={1200}
            height={600}
            unoptimized
            priority
            className="h-10 w-auto object-contain"
          />
          <button
            type="button"
            onClick={() => scrollToSection('packages')}
            className="hidden min-h-11 items-center gap-2 rounded-xl bg-primary px-4 text-sm font-extrabold text-white transition hover:bg-primary-dark active:scale-[0.97] sm:inline-flex dark:bg-primary-700"
          >
            View Packages &amp; Prices <ArrowRight className="h-4 w-4" aria-hidden="true" />
          </button>
        </div>
      </header>

      <main>
        <div ref={heroRef}>
          <AdsHero onViewPackages={() => scrollToSection('packages')} onViewResults={() => scrollToSection('results')} />
        </div>
        <AdsFreeTrialBanner />
        <AdsTrustMetrics />
        <AdsProof />
        <AdsWhy />

        <section
          id="packages"
          ref={packagesRef}
          className="scroll-mt-16 border-y border-border bg-gradient-to-b from-lavender/40 to-background-light"
          aria-labelledby="ads-find-package"
        >
          <div className="mx-auto max-w-6xl px-4 py-14 sm:px-6 lg:py-20">
          <p className="text-2xs font-extrabold uppercase tracking-[0.16em] text-primary">Find your OET package</p>
          <h2 id="ads-find-package" className="mt-3 font-display text-[1.9rem] font-semibold leading-[1.1] tracking-[-0.02em] text-navy text-balance sm:text-[2.6rem]">
            {professionValid && !paperOffered ? 'Two quick choices. Only packages that fit you.' : 'Three quick choices. Only packages that fit you.'}
          </h2>

          {currency ? (
            <div className="mt-3 flex flex-wrap items-center gap-2 text-sm text-muted">
              <Globe2 className="h-4 w-4 text-primary" aria-hidden="true" />
              {currency.mode === 'usd' ? (
                <span>Prices in US dollars (USD)</span>
              ) : (
                <>
                  <span>
                    {countryName ? `${countryName}: prices in ${currency.code}` : `Prices in ${currency.code === 'USD' ? 'US dollars (USD)' : currency.code}`}
                  </span>
                  {currency.supportedCountries.length > 0 ? (
                    <label className="inline-flex items-center gap-1.5">
                      <span className="sr-only">Change country</span>
                      <select
                        className="min-h-9 rounded-control border border-border bg-surface px-2 py-1 text-sm font-semibold text-primary"
                        value={currency.country ?? OTHER_COUNTRY}
                        onChange={(event) => setCountryChoice(event.target.value)}
                        aria-label="Change country"
                      >
                        {currency.supportedCountries.map((country) => (
                          <option key={country.code} value={country.code}>
                            {country.name} ({country.currency})
                          </option>
                        ))}
                        <option value={OTHER_COUNTRY}>Other country (USD)</option>
                      </select>
                    </label>
                  ) : null}
                </>
              )}
            </div>
          ) : null}

          {error ? (
            <div className="mt-4">
              <InlineAlert variant="error">
                <span>{error} </span>
                <button type="button" className="font-semibold underline" onClick={() => setReloadKey((key) => key + 1)}>
                  Try again
                </button>
              </InlineAlert>
            </div>
          ) : null}

          {loading && !landing ? (
            <div className="mt-6 space-y-3">
              <Skeleton className="h-24 w-full rounded-card" />
              <Skeleton className="h-16 w-full rounded-card" />
              <Skeleton className="h-64 w-full rounded-card" />
            </div>
          ) : null}

          {landing ? (
            <div className="mt-6 space-y-7">
              <Step number={1} title="Profession">
                <ChoiceGroup
                  name="profession"
                  options={landing.professions}
                  value={professionValid ? selection.profession : null}
                  onChange={(id) => {
                    const next = landing.professions.find((p) => p.id === id);
                    // Switching to a profession that is not offered Paper-Based clears a Paper choice and selects Computer-Based, so the
                    // Computer catalogue shows at once; switching from one to Medicine or Nursing asks for the format again.
                    const nextFormat = next && !next.formats.includes('paper') ? 'computer' : activeProfession && !paperOffered ? null : selection.format;
                    update({ profession: id, format: nextFormat, product: null });
                    trackAdsEvent('profession_selected', { itemCategory: id });
                  }}
                />
              </Step>

              {/* The format step exists only where there is a real choice (Medicine and Nursing): never a lone chip, never Paper-Based disabled. */}
              {professionValid && paperOffered ? (
                <Step number={2} title="Exam format">
                  <ChoiceGroup
                    name="format"
                    options={formatOptions}
                    value={formatValid ? format : null}
                    onChange={(id) => {
                      update({ format: id, product: null });
                      trackAdsEvent('exam_format_selected', { itemCategory: id });
                    }}
                  />
                </Step>
              ) : null}

              <Step number={professionValid && paperOffered ? 3 : 2} title="What would you like to study?">
                <div role="tablist" aria-label="Categories" className="grid grid-cols-2 gap-2 sm:grid-cols-4">
                  {visibleSections.map((section) => {
                    const soon = section.id === 'mocks' && (section.comingSoon || !landing.mocks.enabled);
                    const active = activeSection?.id === section.id;
                    return (
                      <button
                        key={section.id}
                        type="button"
                        role="tab"
                        aria-selected={active}
                        onClick={() => update({ category: section.id, sub: null, product: null })}
                        className={cn(
                          'min-h-11 rounded-control border px-3 py-2 text-sm font-semibold transition',
                          active ? 'border-primary bg-primary/10 text-primary' : 'border-border bg-surface text-navy hover:border-primary/40',
                          soon && !active && 'text-muted',
                        )}
                      >
                        {soon ? `${section.label} - Soon` : section.label}
                      </button>
                    );
                  })}
                </div>

                {visibleSubTabs.length > 0 && !mocksSoon ? (
                  <div role="tablist" aria-label={`${activeSection?.label ?? ''} types`} className="mt-3 inline-flex rounded-control border border-border bg-surface p-1">
                    {visibleSubTabs.map((tab) => (
                      <button
                        key={tab.id}
                        type="button"
                        role="tab"
                        aria-selected={activeSub === tab.id}
                        onClick={() => update({ sub: tab.id, product: null })}
                        className={cn(
                          'min-h-9 rounded-[8px] px-3 py-1.5 text-sm font-semibold transition',
                          activeSub === tab.id ? 'bg-primary text-white dark:bg-primary-700' : 'text-navy hover:text-primary',
                        )}
                      >
                        {tab.label}
                      </button>
                    ))}
                  </div>
                ) : null}
              </Step>

              {mocksSoon ? (
                <div className="rounded-card border border-border bg-surface p-5">
                  <p className="flex items-center gap-2 text-base font-semibold text-navy">
                    <CalendarClock className="h-5 w-5 text-primary" aria-hidden="true" /> Mock Exams are coming soon
                  </p>
                  <p className="mt-1 text-sm text-muted">Full computer-based OET Mock Exams with all four sub-tests. Planned packages:</p>
                  <ul className="mt-3 flex flex-wrap gap-2">
                    {(landing.mocks.planned.length > 0 ? landing.mocks.planned : ['1 Full OET Mock', '3 Full OET Mocks', '5 Full OET Mocks']).map((name) => (
                      <li key={name} className="rounded-full border border-border bg-background-light px-3 py-1 text-sm font-medium text-muted">{name}</li>
                    ))}
                  </ul>
                </div>
              ) : mocksOpen ? (
                <div className="rounded-card border border-border bg-surface p-5">
                  <p className="text-base font-semibold text-navy">OET Mock Examination Centre</p>
                  <p className="mt-1 text-sm text-muted">
                    Full computer-based Mock Exams: Listening, Reading, Writing and Speaking in one sitting, with a Mock Statement of Results.
                  </p>
                  {landing.mocks.url ? (
                    <a
                      href={landing.mocks.url}
                      className="mt-4 inline-flex items-center gap-2 rounded-full bg-primary px-5 py-2.5 text-sm font-semibold text-white"
                    >
                      See Mock Exam packages <ArrowRight className="h-4 w-4" aria-hidden="true" />
                    </a>
                  ) : null}
                </div>
              ) : !professionValid || !formatValid ? (
                <p className="rounded-card border border-dashed border-border bg-surface p-5 text-sm text-muted">
                  {professionValid ? 'Choose your exam format to see the packages that fit you.' : 'Choose your profession to see the packages that fit you.'}
                </p>
              ) : cards.length === 0 ? (
                <p className="rounded-card border border-dashed border-border bg-surface p-5 text-sm text-muted">
                  {paperOffered
                    ? 'There is no package in this category for your profession and exam format. Please choose another category.'
                    : 'There is no package in this category for your profession. Please choose another category.'}
                </p>
              ) : (
                <div className="space-y-5">
                  {compareCards.length === 2 ? (
                    <AdsCompare
                      cards={[compareCards[0]!, compareCards[1]!]}
                      format={format}
                      onClear={() => setCompare([])}
                      onSelect={startCheckout}
                    />
                  ) : compare.length === 1 ? (
                    <p className="text-sm text-muted">Select one more package to compare.</p>
                  ) : null}
                  <ul className={cn('grid grid-cols-1 gap-4 md:grid-cols-2', cards.length % 2 === 0 && cards.length < 6 ? '' : 'lg:grid-cols-3')}>
                    {cards.map((card) => (
                      <li
                        key={card.code}
                        id={`ads-card-${card.code}`}
                        className={cn('min-w-0 rounded-card', selection.product === card.code && 'ring-2 ring-primary ring-offset-2 ring-offset-background-light')}
                      >
                        <AdsPackageCard
                          card={card}
                          compareSelected={compare.includes(card.code)}
                          compareDisabled={compare.length >= 2}
                          onToggleCompare={() =>
                            setCompare((current) =>
                              current.includes(card.code)
                                ? current.filter((code) => code !== card.code)
                                : current.length >= 2 ? current : [...current, card.code],
                            )
                          }
                          onSelect={() => startCheckout(card)}
                        />
                      </li>
                    ))}
                  </ul>
                </div>
              )}
            </div>
          ) : null}

          {!landing && !loading && error ? (
            <div className="mt-6">
              <Button variant="outline" onClick={() => setReloadKey((key) => key + 1)}>Reload packages</Button>
            </div>
          ) : null}
          </div>
        </section>

        <AdsHowItWorks
          paymentNote={`Pay securely in ${currency?.code ?? 'your currency'}, finish your account, and your access opens as soon as we verify your order.`}
        />
        <AdsTeacher />
        <AdsFaq items={faq} />
        <AdsFinalCta onViewPackages={() => scrollToSection('packages')} />
      </main>

      <AdsFooter />

      {/* Always one tap from the prices, above all on phones (owner, 2 Dec 2026). */}
      <div
        className={cn(
          'fixed inset-x-0 bottom-0 z-40 border-t border-border bg-surface/95 px-4 pb-[calc(0.625rem+env(safe-area-inset-bottom,0px))] pt-2.5 backdrop-blur-md sm:hidden',
          styles.sticky,
          showSticky && styles.stickyShown,
        )}
        aria-hidden={!showSticky}
      >
        <div className="flex items-center gap-3">
          <p className="min-w-0 flex-1 text-sm leading-tight">
            <b className="block font-extrabold text-navy">OET packages</b>
            {fromPrice ? <span className="text-muted">From {fromPrice}</span> : null}
          </p>
          <button
            type="button"
            tabIndex={showSticky ? 0 : -1}
            onClick={() => scrollToSection('packages')}
            className="inline-flex min-h-12 items-center gap-2 rounded-xl bg-primary px-5 text-sm font-extrabold text-white active:scale-[0.97] dark:bg-primary-700"
          >
            View Packages &amp; Prices <ArrowRight className="h-4 w-4" aria-hidden="true" />
          </button>
        </div>
      </div>

      <AdsCheckoutPanel selection={checkout} onClose={() => setCheckout(null)} onBeforeCheckout={saveForCheckout} />
    </div>
  );
}

function Step({ number, title, children }: { number: number; title: string; children: ReactNode }) {
  return (
    <fieldset className="min-w-0">
      <legend className="mb-3 flex items-center gap-2 text-base font-semibold text-navy">
        <span className="flex h-7 w-7 items-center justify-center rounded-full bg-primary text-sm font-bold text-white dark:bg-primary-700">{number}</span>
        {title}
      </legend>
      {children}
    </fieldset>
  );
}

function ChoiceGroup({
  name,
  options,
  value,
  onChange,
}: {
  name: string;
  options: { id: string; label: string }[];
  value: string | null;
  onChange: (id: string) => void;
}) {
  return (
    <div className="flex flex-wrap gap-2">
      {options.map((option) => {
        const checked = value === option.id;
        return (
          <label
            key={option.id}
            className={cn(
              'inline-flex min-h-11 cursor-pointer items-center rounded-control border px-4 py-2 text-sm font-semibold transition focus-within:ring-2 focus-within:ring-primary/40',
              checked ? 'border-primary bg-primary/10 text-primary' : 'border-border bg-surface text-navy hover:border-primary/40',
            )}
          >
            <input
              type="radio"
              name={name}
              value={option.id}
              checked={checked}
              onChange={() => onChange(option.id)}
              className="sr-only"
            />
            {option.label}
          </label>
        );
      })}
    </div>
  );
}
