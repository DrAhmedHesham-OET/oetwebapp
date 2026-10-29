'use client';

import { useCallback, useEffect, useState, type KeyboardEvent, type MouseEvent } from 'react';
import { useReducedMotionConfig } from 'motion/react';
import { useLowBandwidthMode } from '@/hooks/use-media-preferences';
import { ArrowRight, ChevronLeft, ChevronRight, Zap } from 'lucide-react';
import { Badge } from '@/components/ui/badge';
import { cardClassName } from '@/components/ui/card';
import { prefersReducedMotion } from '@/lib/motion';
import { cn } from '@/lib/utils';
import type { HeroTier } from './bundle-selection';

const AUTOPLAY_MS = 3000;
const BANNER_DIR = '/img/promotional-banners';
const LEGACY_SLIDE_COUNT = 20;

// Final v4 brief: no "AI" in customer-facing poster headlines. These five older banners carry it inside the artwork, so they are
// not shown until replacement art exists (put the new file at the same number and remove the number here).
const RETIRED_ARTWORK: ReadonlySet<number> = new Set([5, 6, 8, 12, 14]);

interface PromoSlide {
  key: string;
  /** Landscape artwork (1920x1080 for the hero posters). */
  src: string;
  /** Portrait composition for phones (1080x1350): its own artwork, not a crop of the landscape one. */
  mobileSrc?: string;
  alt: string;
  /** A hero poster opens the matching course card for the selected profession and exam format. */
  tier?: HeroTier;
  ctaLabel?: string;
}

// Final v4 brief (29 Oct 2026): the three owner-approved posters always come first, in this order, on every device:
// Ultimate GBP 220, then Complete OET Bundle GBP 165 (the one Recommended), then Full OET Course GBP 140. The prices are
// printed on the artwork, so a price change needs the three files replaced everywhere (web, website, apps).
const HERO_SLIDES: PromoSlide[] = [
  {
    key: 'hero-ultimate',
    src: `${BANNER_DIR}/ultimate_wide_1920x1080.png`,
    mobileSrc: `${BANNER_DIR}/ultimate_mobile_1080x1350.png`,
    alt: 'Ultimate OET Course, £220. Unlimited website Writing and Speaking, TutorBook with 10 recall-based exams, the Basic English Course as a free gift, 5 personal letters and 1 expert Speaking session, 12 months access.',
    tier: 'ultimate',
    ctaLabel: 'View the Ultimate OET Course',
  },
  {
    key: 'hero-complete',
    src: `${BANNER_DIR}/complete_wide_1920x1080.png`,
    mobileSrc: `${BANNER_DIR}/complete_mobile_1080x1350.png`,
    alt: 'Complete OET Bundle, £165, recommended. 5 personal letters by Dr Ahmed Hesham, 1 private Speaking session with an expert tutor, 8 website Writing assessments and 8 Speaking Cards, TutorBook with 10 recall-based exams, 6 months access.',
    tier: 'complete',
    ctaLabel: 'View the Complete OET Bundle',
  },
  {
    key: 'hero-full',
    src: `${BANNER_DIR}/full_wide_1920x1080.png`,
    mobileSrc: `${BANNER_DIR}/full_mobile_1080x1350.png`,
    alt: 'Full OET Course, £140. 5 personal letters by Dr Ahmed Hesham, 1 private Speaking session with an expert tutor, 8 website Writing assessments and 8 Speaking Cards, 12 Listening and 12 Reading exams online for Computer-Based candidates, 6 months access.',
    tier: 'full',
    ctaLabel: 'View the Full OET Course',
  },
];

const SLIDES: PromoSlide[] = [
  ...HERO_SLIDES,
  ...Array.from({ length: LEGACY_SLIDE_COUNT }, (_, i) => i + 1)
    .filter((slideNo) => !RETIRED_ARTWORK.has(slideNo))
    .map((slideNo) => {
      const n = String(slideNo).padStart(2, '0');
      return { key: `promo-${n}`, src: `${BANNER_DIR}/promo-${n}.webp`, alt: `OET promotional offer ${slideNo}` };
    }),
];
const SLIDE_COUNT = SLIDES.length;

/**
 * Auto-advancing promotional banner carousel that mirrors the OET website pricing
 * page hero slider. Dependency-free: local state + interval + CSS cross-fade.
 * Pauses on hover/focus, honours reduced motion (the OS setting and the in-app
 * toggle), and is keyboard navigable. The three hero posters are real links to
 * their course card (`onSelectTier`), and phones get the portrait artwork.
 */
export function PromoHeroSlider({
  className,
  onSelectTier,
}: {
  className?: string;
  /** Called when a hero poster is chosen; without it the poster falls back to a plain link to the course section. */
  onSelectTier?: (tier: HeroTier) => void;
}) {
  const [index, setIndex] = useState(0);
  const [paused, setPaused] = useState(false);
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
  const lowBandwidth = useLowBandwidthMode();

  const goTo = useCallback((next: number) => {
    setIndex(((next % SLIDE_COUNT) + SLIDE_COUNT) % SLIDE_COUNT);
  }, []);
  const next = useCallback(() => goTo(index + 1), [goTo, index]);
  const prev = useCallback(() => goTo(index - 1), [goTo, index]);

  // Autoplay — suspended while paused, when reduced motion is requested, or in
  // low-bandwidth mode (auto-rotation keeps fetching slide media on slow links).
  useEffect(() => {
    if (paused || reducedMotion || lowBandwidth) return;
    const timer = window.setInterval(() => {
      setIndex((current) => (current + 1) % SLIDE_COUNT);
    }, AUTOPLAY_MS);
    return () => window.clearInterval(timer);
  }, [paused, reducedMotion, lowBandwidth]);

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'ArrowRight') {
      event.preventDefault();
      next();
    } else if (event.key === 'ArrowLeft') {
      event.preventDefault();
      prev();
    }
  };

  const onTierClick = (event: MouseEvent<HTMLAnchorElement>, tier: HeroTier) => {
    if (!onSelectTier) return;
    event.preventDefault();
    onSelectTier(tier);
  };

  // Keep the initial and adjacent banners warm for a smooth transition without
  // putting every large promotional asset into the page's network queue.
  const renderedSlideIndices = Array.from(new Set([
    (index - 1 + SLIDE_COUNT) % SLIDE_COUNT,
    index,
    (index + 1) % SLIDE_COUNT,
  ]));

  return (
    <div
      role="region"
      aria-roledescription="carousel"
      aria-label="OET promotional offers"
      onMouseEnter={() => setPaused(true)}
      onMouseLeave={() => setPaused(false)}
      onFocus={() => setPaused(true)}
      onBlur={() => setPaused(false)}
      onKeyDown={onKeyDown}
      className={cn(cardClassName({ padding: 'none' }), 'p-3 sm:p-4', className)}
    >
      <div className="mb-2.5 flex items-center justify-between gap-3 px-1">
        <Badge className="gap-1.5 px-3 py-1">
          <Zap className="h-3.5 w-3.5" aria-hidden="true" /> Latest OET offers
        </Badge>
        <span className="hidden text-xs font-semibold text-muted sm:inline">
          Auto-scrolls every 3 seconds. Hover to pause.
        </span>
      </div>

      <div className="relative h-[460px] overflow-hidden rounded-xl bg-background-light sm:h-[520px] lg:h-[600px]">
        {renderedSlideIndices.map((i) => {
          const slide = SLIDES[i];
          const active = i === index;
          // Decorative full-bleed promo banners cross-fading in a fixed box — a plain <img> is the right tool
          // here (next/image fill + optimization fights the stack). The portrait file is chosen by the browser
          // from the <source> media query, so a phone never downloads the landscape poster.
          const picture = (
            <picture className="block h-full w-full">
              {slide.mobileSrc ? <source media="(max-width: 639px)" srcSet={slide.mobileSrc} /> : null}
              {/* eslint-disable-next-line @next/next/no-img-element */}
              <img
                src={slide.src}
                alt={slide.alt}
                loading={active ? 'eager' : 'lazy'}
                fetchPriority={active ? 'high' : 'low'}
                decoding="async"
                className="h-full w-full object-contain"
              />
            </picture>
          );
          return (
            <div
              key={slide.key}
              // Inactive slides are inert: not focusable, not clickable, hidden from assistive technology.
              inert={!active}
              className={cn(
                'absolute inset-0 transition-opacity duration-700 ease-in-out',
                active ? 'opacity-100' : 'pointer-events-none opacity-0',
              )}
            >
              {slide.tier ? (
                <a
                  href="#course-bundles"
                  aria-label={`${slide.ctaLabel}. ${slide.alt}`}
                  data-hero-tier={slide.tier}
                  onClick={(event) => onTierClick(event, slide.tier as HeroTier)}
                  className="relative block h-full w-full focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                >
                  {picture}
                  <span
                    aria-hidden="true"
                    className="pointer-events-none absolute bottom-3 end-3 inline-flex items-center gap-1.5 rounded-full bg-primary px-4 py-2 text-sm font-semibold text-white shadow-sm"
                  >
                    View this course <ArrowRight className="h-4 w-4 rtl:rotate-180" />
                  </span>
                </a>
              ) : (
                picture
              )}
            </div>
          );
        })}

        <button
          type="button"
          onClick={prev}
          aria-label="Previous offer"
          className="absolute start-2 top-1/2 flex h-11 w-11 -translate-y-1/2 items-center justify-center rounded-full border border-border bg-surface/90 text-navy shadow-sm backdrop-blur transition-colors hover:bg-surface focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          <ChevronLeft className="h-5 w-5 rtl:rotate-180" aria-hidden="true" />
        </button>
        <button
          type="button"
          onClick={next}
          aria-label="Next offer"
          className="absolute end-2 top-1/2 flex h-11 w-11 -translate-y-1/2 items-center justify-center rounded-full border border-border bg-surface/90 text-navy shadow-sm backdrop-blur transition-colors hover:bg-surface focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          <ChevronRight className="h-5 w-5 rtl:rotate-180" aria-hidden="true" />
        </button>
      </div>

      {/* Pointer-sized dots: touch screens page with the 44px arrows above. */}
      <div className="mt-3 hidden flex-wrap items-center justify-center gap-1.5 sm:flex">
        {SLIDES.map((slide, i) => {
          const active = i === index;
          return (
            <button
              key={slide.key}
              type="button"
              onClick={() => goTo(i)}
              aria-label={`Go to slide ${i + 1}`}
              aria-current={active ? 'true' : undefined}
              className={cn(
                'h-2 rounded-full transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
                active ? 'w-5 bg-primary' : 'w-2 bg-border hover:bg-muted',
              )}
            />
          );
        })}
      </div>
    </div>
  );
}
