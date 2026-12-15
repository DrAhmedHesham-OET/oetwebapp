'use client';

import Link from 'next/link';
import { useCallback, useEffect, useMemo, useRef, useState, type KeyboardEvent, type MouseEvent, type TouchEvent } from 'react';
import { useReducedMotionConfig } from 'motion/react';
import { useLowBandwidthMode } from '@/hooks/use-media-preferences';
import { ArrowRight, ChevronLeft, ChevronRight, Pause, Play } from 'lucide-react';
import { Badge } from '@/components/ui/badge';
import { cardClassName } from '@/components/ui/card';
import { prefersReducedMotion } from '@/lib/motion';
import { cn } from '@/lib/utils';
import type { CourseCategoryId } from '@/lib/billing/course-category';
import { posterFallbackHref, type PosterTarget } from './poster-targets';

// Slides auto-advance slowly enough to read the artwork, and a visible Pause button, hover/focus, swipe and the arrows all stop or
// override it (Final Master brief, 30 Oct 2026: no 3-second auto-advance while people read).
const AUTOPLAY_MS = 7000;
const SWIPE_MIN_PX = 48;
const BANNER_DIR = '/img/promotional-banners';
const LEGACY_SLIDE_COUNT = 20;

// Older approved banners that stay AFTER the ten posters. The rest are retired: 01 is replaced by poster #01; 05, 06, 08, 12 and 14 carry
// "AI" inside the artwork; 09, 10 and 20 advertise the old Full Crash GBP 65/75/85 (no longer sold); 02 and 03 print the superseded
// TutorBook exam counts; 07 prints a "Passing Score Guaranteed" seal and 13 "Free 3 letters assessment" (not part of Classic Nursing). Put replacement art at the same number and remove the number here to bring one back.
const RETIRED_ARTWORK: ReadonlySet<number> = new Set([1, 2, 3, 5, 6, 7, 8, 9, 10, 12, 13, 14, 20]);

/**
 * Poster #06 (Digital Practice & Assessment Packages) is PUBLISHED on the owner's instruction of 31 Oct 2026, in slot six. It was held on
 * 30 Oct because its artwork prints struck-out GBP 30 / 64 / 150 next to GBP 15 / 32 / 75 while the seeded price history reads 19 / 42 / 100;
 * the owner has the documented former prices and accepted that comparison. Set this to false to take the poster down again.
 */
export const SHOW_DIGITAL_PRACTICE_POSTER = true as boolean;

interface PromoSlide {
  key: string;
  /** Landscape artwork (1920x1080 for the three hero posters), or the portrait artwork itself for posters #05-#10. */
  src: string;
  /** Portrait composition for phones (1080x1350): its own artwork, not a crop of the landscape one. */
  mobileSrc?: string;
  alt: string;
  target?: PosterTarget;
  ctaLabel?: string;
  /** The short visible button text (default "View this course"). */
  ctaText?: string;
  /** Not shown while one of these course categories is selected (Nursing is never sold these products). */
  hideFor?: readonly CourseCategoryId[];
}

const NOT_FOR_NURSING: readonly CourseCategoryId[] = ['nursing'];

// The ten approved posters, always first and always in this order on every surface (website homepage, website Pricing, web app and the
// apps that load it): the exact artwork files, never re-drawn. The three simple hero posters keep their own art; the gold frame and
// crown live on the course CARD, not in the poster.
const POSTER_SLIDES: PromoSlide[] = [
  {
    key: 'poster-01',
    src: `${BANNER_DIR}/poster-01-path-to-oet-success.png`,
    alt: 'Your Path to OET Success. Learn. Practice. Succeed. Speaking, Writing, Reading and Listening with expert guidance, proven strategies and real results from Dr Ahmed Hesham.',
    target: { kind: 'selector' },
    ctaLabel: 'Choose your course',
    ctaText: 'Choose your course',
  },
  {
    key: 'hero-ultimate',
    src: `${BANNER_DIR}/final-ultimate-wide-1920x1080.png`,
    mobileSrc: `${BANNER_DIR}/final-ultimate-mobile-1080x1350.png`,
    alt: 'Ultimate OET Course, £220. Unlimited website Writing and Speaking, TutorBook with 10 recall-based exams, the Basic English Course as a free gift, 5 personal letters and 1 expert Speaking session, 12 months access.',
    target: { kind: 'tier', tier: 'ultimate' },
    ctaLabel: 'View the Ultimate OET Course',
    hideFor: NOT_FOR_NURSING,
  },
  {
    key: 'hero-complete',
    src: `${BANNER_DIR}/final-complete-wide-1920x1080.png`,
    mobileSrc: `${BANNER_DIR}/final-complete-mobile-1080x1350.png`,
    alt: 'Complete OET Bundle, £165, recommended. 5 personal letters by Dr Ahmed Hesham, 1 private Speaking session with an expert tutor, 8 website Writing assessments and 8 Speaking Cards, TutorBook with 10 recall-based exams, 6 months course access.',
    target: { kind: 'tier', tier: 'complete' },
    ctaLabel: 'View the Complete OET Bundle',
    hideFor: NOT_FOR_NURSING,
  },
  {
    key: 'hero-full',
    src: `${BANNER_DIR}/final-full-wide-1920x1080.png`,
    mobileSrc: `${BANNER_DIR}/final-full-mobile-1080x1350.png`,
    alt: 'Full OET Course, £140. 5 personal letters by Dr Ahmed Hesham, 1 private Speaking session with an expert tutor, 8 website Writing assessments and 8 Speaking Cards, 12 Listening and 12 Reading exams online for Computer-Based candidates, 6 months access.',
    target: { kind: 'tier', tier: 'full' },
    ctaLabel: 'View the Full OET Course',
    hideFor: NOT_FOR_NURSING,
  },
  {
    key: 'poster-05',
    src: `${BANNER_DIR}/poster-05-ask-sami.jpg`,
    alt: 'Ask Sami, your smart OET study assistant. Answers your questions, guides you through Listening, Reading, Writing and Speaking resources and helps you plan your study. Chat with Sami today and study smarter.',
    target: { kind: 'link', href: '/companion' },
    ctaLabel: 'Chat with Sami',
    ctaText: 'Chat with Sami',
  },
  {
    key: 'poster-06',
    src: `${BANNER_DIR}/poster-06-digital-practice.png`,
    alt: 'Digital Practice and Assessment Packages: Quick Check, Exam Prep Pro and OET Mastery. Practise, get feedback and improve.',
    target: { kind: 'link', href: '/ai-packages?tab=full' },
    ctaLabel: 'Explore Digital Practice packages',
    ctaText: 'Explore packages',
  },
  {
    key: 'poster-07',
    src: `${BANNER_DIR}/poster-07-website-writing-assessments.png`,
    alt: 'Website Writing Assessments. Submit your OET letter, receive detailed feedback and track your progress. Separate personal corrections by Dr Ahmed Hesham are available as an additional service.',
    target: { kind: 'link', href: '/ai-packages?tab=separate&skill=writing' },
    ctaLabel: 'Explore Writing packages',
    ctaText: 'Explore packages',
  },
  {
    key: 'poster-08',
    src: `${BANNER_DIR}/poster-08-live-virtual-patient-speaking.png`,
    alt: 'Live Virtual Patient Speaking Practice. Realistic scenarios for real success, with interactive role-plays and detailed performance feedback. Speaking packages available.',
    target: { kind: 'link', href: '/ai-packages?tab=separate&skill=speaking' },
    ctaLabel: 'Explore Speaking packages',
    ctaText: 'Explore packages',
  },
  {
    key: 'poster-09',
    src: `${BANNER_DIR}/poster-09-medicine-classic-full-course.png`,
    alt: 'Medicine Classic Full Course. Full recorded course, materials and video lessons covering Listening, Reading, Writing and Speaking, with the SAMI learning companion and 6 months access.',
    target: { kind: 'classic-medicine' },
    ctaLabel: 'View the Medicine Classic Full Course',
    hideFor: NOT_FOR_NURSING,
  },
  {
    key: 'poster-10',
    src: `${BANNER_DIR}/poster-10-full-crash-tutorbook.png`,
    alt: 'Full Crash Course plus TutorBook. A focused crash preparation route with website practice and the 2026 TutorBook of recalls, with 5 personal Writing assessments, 4 website Speaking cards, the SAMI learning companion and 6 months access.',
    target: { kind: 'crash-complete' },
    ctaLabel: 'View the Full Crash Course + TutorBook',
    hideFor: NOT_FOR_NURSING,
  },
];

// The kept legacy banners are images of text, so each alt states the offer printed on it.
const LEGACY_ALT: Readonly<Record<number, string>> = {
  4: 'The Tutor Book, First Edition 2026, Pharmacy Edition by Dr Ahmed Hesham, for OET Pharmacy candidates.',
  11: 'Basic English Course, preparation for OET by Dr Ahmed Hesham: a fully recorded preparatory English course with essential grammar, medical vocabulary, sentence formation, conversation and listening foundations, a course booklet and a full study plan.',
  15: 'Recorded Speaking Crash Course by Dr Ahmed Hesham: the Speaking subtest and role-play structure, all major card types, a recall-based focus on the most repeated cards, and handling difficult patients.',
  16: 'Private Speaking Assessment Session by Dr Ahmed Hesham: a live one-to-one Speaking session covering several cards, with detailed performance feedback.',
  17: 'Mega Special Package with Dr Ahmed Hesham: full recorded Writing sessions, the full recorded Speaking course, 1 private Speaking session and 5 Writing letter assessments.',
  18: 'Writing Crash Course by Dr Ahmed Hesham, with an assessment add-on: the full recorded Writing explanation, every main letter type, grammar and conciseness, and the latest OET Writing assessment criteria.',
  19: 'Double Special Package by Dr Ahmed Hesham: recorded Writing and Speaking courses covering every main letter type, the latest Writing criteria, all major Speaking card types and recall-based card practice.',
};

const SLIDES: PromoSlide[] = [
  ...POSTER_SLIDES.filter((slide) => slide.key !== 'poster-06' || SHOW_DIGITAL_PRACTICE_POSTER),
  ...Array.from({ length: LEGACY_SLIDE_COUNT }, (_, i) => i + 1)
    .filter((slideNo) => !RETIRED_ARTWORK.has(slideNo))
    .map((slideNo) => {
      const n = String(slideNo).padStart(2, '0');
      return { key: `promo-${n}`, src: `${BANNER_DIR}/promo-${n}.webp`, alt: LEGACY_ALT[slideNo] ?? `OET promotional offer ${slideNo}` };
    }),
];

/**
 * Promotional banner carousel that mirrors the OET website pricing page hero slider. Dependency-free: local state + interval + CSS
 * cross-fade. It auto-advances slowly (7 s) and stops on hover, focus, the visible Pause button, a swipe or arrow press, reduced
 * motion (OS setting and in-app toggle) and low-bandwidth mode; it is keyboard navigable. The ten approved posters are real links
 * to their related course card or package page (`onSelectTarget` for in-page cards, a plain link otherwise); phones get the
 * portrait artwork for the three hero posters and `object-contain` scaling for the rest, so every word stays readable.
 */
export function PromoHeroSlider({
  className,
  profession,
  onSelectTarget,
}: {
  className?: string;
  /** The selected course category: posters for products that category is never sold are left out (Nursing). */
  profession?: CourseCategoryId;
  /** Called for an in-page poster target; without it such a poster falls back to its anchor. */
  onSelectTarget?: (target: PosterTarget) => void;
}) {
  const slides = useMemo(
    () => SLIDES.filter((slide) => !(profession && slide.hideFor?.includes(profession))),
    [profession],
  );
  const slideCount = slides.length;
  const [rawIndex, setIndex] = useState(0);
  const [hovered, setHovered] = useState(false);
  const [userPaused, setUserPaused] = useState(false);
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
  const lowBandwidth = useLowBandwidthMode();
  const touchStartX = useRef<number | null>(null);

  // The visible list changes with the profession, so the position is always read modulo the current length.
  const index = slideCount > 0 ? ((rawIndex % slideCount) + slideCount) % slideCount : 0;

  const goTo = useCallback(
    (next: number) => {
      setIndex(((next % slideCount) + slideCount) % slideCount);
    },
    [slideCount],
  );
  const next = useCallback(() => goTo(index + 1), [goTo, index]);
  const prev = useCallback(() => goTo(index - 1), [goTo, index]);

  const autoplayOff = hovered || userPaused || reducedMotion || lowBandwidth;

  // Autoplay: suspended while hovered/focused, paused by the user, when reduced motion is requested, or in low-bandwidth mode
  // (auto-rotation keeps fetching slide media on slow links).
  useEffect(() => {
    if (autoplayOff || slideCount < 2) return;
    const timer = window.setInterval(() => {
      setIndex((current) => (current + 1) % slideCount);
    }, AUTOPLAY_MS);
    return () => window.clearInterval(timer);
  }, [autoplayOff, slideCount]);

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'ArrowRight') {
      event.preventDefault();
      next();
    } else if (event.key === 'ArrowLeft') {
      event.preventDefault();
      prev();
    }
  };

  const onTouchStart = (event: TouchEvent<HTMLDivElement>) => {
    touchStartX.current = event.touches[0]?.clientX ?? null;
  };
  const onTouchEnd = (event: TouchEvent<HTMLDivElement>) => {
    const start = touchStartX.current;
    touchStartX.current = null;
    const end = event.changedTouches[0]?.clientX;
    if (start === null || end === undefined) return;
    const delta = end - start;
    if (Math.abs(delta) < SWIPE_MIN_PX) return;
    // A swipe is the reader choosing: stop auto-advance until they press Play.
    setUserPaused(true);
    if (delta < 0) next();
    else prev();
  };

  const onTargetClick = (event: MouseEvent<HTMLAnchorElement>, target: PosterTarget) => {
    if (!onSelectTarget) return;
    event.preventDefault();
    onSelectTarget(target);
  };

  if (slideCount === 0) return null;

  // Keep the initial and adjacent banners warm for a smooth transition without
  // putting every large promotional asset into the page's network queue.
  const renderedSlideIndices = Array.from(new Set([
    (index - 1 + slideCount) % slideCount,
    index,
    (index + 1) % slideCount,
  ]));

  return (
    <div
      role="region"
      aria-roledescription="carousel"
      aria-label="OET promotional offers"
      onMouseEnter={() => setHovered(true)}
      onMouseLeave={() => setHovered(false)}
      onFocus={() => setHovered(true)}
      onBlur={() => setHovered(false)}
      onKeyDown={onKeyDown}
      className={cn(cardClassName({ padding: 'none' }), 'p-3 sm:p-4', className)}
    >
      <div className="mb-2.5 flex items-center justify-between gap-3 px-1">
        <Badge className="gap-1.5 px-3 py-1">
          Latest OET offers
        </Badge>
        <div className="flex items-center gap-2">
          <span className="hidden text-xs font-semibold text-muted sm:inline">
            {autoplayOff ? 'Paused. Use the arrows or dots to browse.' : 'Auto-scrolls every 7 seconds. Pause, hover or swipe to browse.'}
          </span>
          <button
            type="button"
            onClick={() => setUserPaused((paused) => !paused)}
            aria-pressed={userPaused}
            aria-label={userPaused ? 'Play automatic scrolling' : 'Pause automatic scrolling'}
            className="inline-flex h-11 w-11 items-center justify-center rounded-full border border-border bg-surface text-navy transition-colors hover:bg-background-light focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
          >
            {userPaused ? <Play className="h-4 w-4" aria-hidden="true" /> : <Pause className="h-4 w-4" aria-hidden="true" />}
          </button>
        </div>
      </div>

      <div
        onTouchStart={onTouchStart}
        onTouchEnd={onTouchEnd}
        className="relative h-[460px] touch-pan-y overflow-hidden rounded-xl bg-background-light sm:h-[520px] lg:h-[600px]"
      >
        {renderedSlideIndices.map((i) => {
          const slide = slides[i];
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
          const cta = slide.target ? (
            <span
              aria-hidden="true"
              className="pointer-events-none absolute bottom-3 end-3 inline-flex items-center gap-1.5 rounded-full bg-primary px-4 py-2 text-sm font-semibold text-white shadow-sm dark:bg-primary-700"
            >
              {slide.ctaText ?? 'View this course'} <ArrowRight className="h-4 w-4 rtl:rotate-180" />
            </span>
          ) : null;
          const linkClass = 'relative block h-full w-full focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary';
          const label = slide.ctaLabel ? `${slide.ctaLabel}. ${slide.alt}` : undefined;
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
              {slide.target?.kind === 'link' ? (
                <Link href={slide.target.href} aria-label={label} data-poster={slide.key} className={linkClass}>
                  {picture}
                  {cta}
                </Link>
              ) : slide.target ? (
                <a
                  href={posterFallbackHref(slide.target)}
                  aria-label={label}
                  data-poster={slide.key}
                  data-hero-tier={slide.target.kind === 'tier' ? slide.target.tier : undefined}
                  onClick={(event) => onTargetClick(event, slide.target as PosterTarget)}
                  className={linkClass}
                >
                  {picture}
                  {cta}
                </a>
              ) : (
                picture
              )}
            </div>
          );
        })}

        <button
          type="button"
          onClick={() => {
            setUserPaused(true);
            prev();
          }}
          aria-label="Previous offer"
          className="absolute start-2 top-1/2 flex h-11 w-11 -translate-y-1/2 items-center justify-center rounded-full border border-border bg-surface/90 text-navy shadow-sm backdrop-blur transition-colors hover:bg-surface focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          <ChevronLeft className="h-5 w-5 rtl:rotate-180" aria-hidden="true" />
        </button>
        <button
          type="button"
          onClick={() => {
            setUserPaused(true);
            next();
          }}
          aria-label="Next offer"
          className="absolute end-2 top-1/2 flex h-11 w-11 -translate-y-1/2 items-center justify-center rounded-full border border-border bg-surface/90 text-navy shadow-sm backdrop-blur transition-colors hover:bg-surface focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          <ChevronRight className="h-5 w-5 rtl:rotate-180" aria-hidden="true" />
        </button>
      </div>

      {/* Pointer-sized dots: touch screens page with the 44px arrows above. */}
      <div className="mt-3 hidden flex-wrap items-center justify-center gap-1.5 sm:flex">
        {slides.map((slide, i) => {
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
