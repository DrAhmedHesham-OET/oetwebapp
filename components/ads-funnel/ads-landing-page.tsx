'use client';

import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { useSearchParams } from 'next/navigation';
import { CalendarClock, Globe2 } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { isApiError } from '@/lib/api/client';
import { fetchAdsLanding, type AdsAttribution, type AdsLanding, type AdsList, type AdsSection } from '@/lib/api/ads-funnel';
import { fetchPublicCatalog } from '@/lib/api/catalog';
import { fetchCatalogBundles, findCatalogBundle } from '@/lib/api/catalog-bundles';
import { buildAdsCard, type AdsCard } from '@/lib/ads-funnel/cards';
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
import { AdsHero } from './ads-hero';
import { AdsPackageCard } from './ads-package-card';

const MAX_CARDS = 6;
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
  const professionValid = Boolean(selection.profession && landing?.professions.some((p) => p.id === selection.profession));
  const formatValid = Boolean(selection.format && landing?.formats.some((f) => f.id === selection.format));
  const activeSection = visibleSections.find((section) => section.id === selection.category) ?? visibleSections[0] ?? null;
  const visibleSubTabs = activeSection?.subTabs ?? [];
  const activeSub = visibleSubTabs.find((tab) => tab.id === selection.sub)?.id ?? visibleSubTabs[0]?.id ?? null;
  const mocksSoon = activeSection?.id === 'mocks' && (activeSection.comingSoon || !landing?.mocks.enabled);

  const cards = useMemo<AdsCard[]>(() => {
    if (!landing || !activeSection || !professionValid || !formatValid || mocksSoon) return [];
    const list = findList(landing.lists, activeSection, activeSub, selection.profession!, selection.format!);
    if (!list) return [];
    const result: AdsCard[] = [];
    for (const item of list.items) {
      const product = landing.products[item.code];
      if (!product) continue;
      if (product.formats.length > 0 && !product.formats.includes(selection.format!)) continue;
      if (product.professions.length > 0 && !product.professions.includes('all') && !product.professions.includes(selection.profession!)) continue;
      result.push(buildAdsCard(item, product, presentation, findCatalogBundle(bundles, product.code), selection.format));
      if (result.length >= MAX_CARDS) break;
    }
    return result;
  }, [activeSection, activeSub, bundles, formatValid, landing, mocksSoon, presentation, professionValid, selection.format, selection.profession]);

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
    update({ product: card.code });
    setCheckout({
      card,
      professionId: selection.profession,
      examFormat: selection.format,
      country: landing?.currency.country ?? null,
      displayCurrency: landing?.currency.code ?? null,
      attribution,
    });
  };

  const saveForCheckout = (chosen: AdsCheckoutSelection) => {
    const query = selectionQuery({ ...selection, product: chosen.card.code });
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
      <main>
        <AdsHero />

        <section className="mx-auto max-w-5xl px-4 py-8 sm:px-6" aria-labelledby="ads-find-package">
          <h2 id="ads-find-package" className="text-2xl font-bold tracking-tight text-navy">Find your OET package</h2>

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
                    update({ profession: id, product: null });
                    trackAdsEvent('profession_selected', { itemCategory: id });
                  }}
                />
              </Step>

              <Step number={2} title="Exam format">
                <ChoiceGroup
                  name="format"
                  options={landing.formats}
                  value={formatValid ? selection.format : null}
                  onChange={(id) => {
                    update({ format: id, product: null });
                    trackAdsEvent('exam_format_selected', { itemCategory: id });
                  }}
                />
              </Step>

              <Step number={3} title="What would you like to study?">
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
                  <p className="mt-1 text-sm text-muted">Planned packages (6 months access when they launch):</p>
                  <ul className="mt-3 flex flex-wrap gap-2">
                    {(landing.mocks.planned.length > 0 ? landing.mocks.planned : ['1 OET Mock', '3 OET Mocks', '5 OET Mocks']).map((name) => (
                      <li key={name} className="rounded-full border border-border bg-background-light px-3 py-1 text-sm font-medium text-muted">{name}</li>
                    ))}
                  </ul>
                </div>
              ) : !professionValid || !formatValid ? (
                <p className="rounded-card border border-dashed border-border bg-surface p-5 text-sm text-muted">
                  Choose your profession and exam format to see the packages that fit you.
                </p>
              ) : cards.length === 0 ? (
                <p className="rounded-card border border-dashed border-border bg-surface p-5 text-sm text-muted">
                  There is no package in this category for your profession and exam format. Please choose another category.
                </p>
              ) : (
                <div className="space-y-5">
                  {compareCards.length === 2 ? (
                    <AdsCompare
                      cards={[compareCards[0]!, compareCards[1]!]}
                      format={selection.format}
                      onClear={() => setCompare([])}
                      onSelect={startCheckout}
                    />
                  ) : compare.length === 1 ? (
                    <p className="text-sm text-muted">Select one more package to compare.</p>
                  ) : null}
                  <ul className="grid grid-cols-1 gap-4 md:grid-cols-2 lg:grid-cols-3">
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
        </section>
      </main>

      <AdsFooter />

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
