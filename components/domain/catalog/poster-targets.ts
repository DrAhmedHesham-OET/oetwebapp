'use client';

/**
 * Where each hero poster lands (Final Master brief, 30 Oct 2026, POSTER_ORDER_AND_CLICK_TARGETS): the whole poster image is the
 * clickable surface and opens the related ACTIVE course card or package page for the selected profession, never just a generic
 * Pricing page. `usePosterNavigation` runs the in-page targets (a course card on this page); a `link` target is a plain URL.
 */
import { useCallback } from 'react';
import { heroBundleCode, type BundleSelection, type HeroTier } from './bundle-selection';

export type PosterTarget =
  /** Ultimate / Complete OET Bundle / Full OET Course card of the selected profession. */
  | { kind: 'tier'; tier: HeroTier }
  /** The Full Crash + TutorBook card (non-Nursing). */
  | { kind: 'crash-complete' }
  /** The Medicine Classic Full Course card. */
  | { kind: 'classic-medicine' }
  /** The profession + exam-format selector that opens the course list. */
  | { kind: 'selector' }
  /** An ordinary page (SAMI, Website Writing / Speaking packages, Digital Practice). */
  | { kind: 'link'; href: string };

/** The anchor a poster falls back to before JavaScript runs (or when no handler is given). */
export function posterFallbackHref(target: PosterTarget): string {
  switch (target.kind) {
    case 'link':
      return target.href;
    case 'classic-medicine':
      return '#pkg-full-condensed-medicine';
    case 'crash-complete':
      return '#bundle-crash-complete';
    default:
      return '#course-bundles';
  }
}

const REVEAL_RETRY_MS = 80;
const REVEAL_MAX_TRIES = 30;
const REVEAL_FLASH_MS = 3200;
const FLASH_CLASSES = ['ring-4', 'ring-primary', 'ring-offset-2', 'ring-offset-surface'];

/** Scrolls to and briefly highlights a card that may only appear after the next render (a profession switch). */
export function revealCard(id: string, tries = REVEAL_MAX_TRIES): void {
  const element = document.getElementById(id);
  if (!element) {
    if (tries > 0) window.setTimeout(() => revealCard(id, tries - 1), REVEAL_RETRY_MS);
    return;
  }
  element.scrollIntoView({ behavior: 'smooth', block: 'center' });
  element.classList.add(...FLASH_CLASSES);
  window.setTimeout(() => element.classList.remove(...FLASH_CLASSES), REVEAL_FLASH_MS);
}

/**
 * Runs a poster click on a catalogue page. `requestFocus(code)` is the page's own "scroll to and highlight this bundle card"
 * (the Full / Crash section owns those cards). The Crash poster is a non-Nursing product, so on Nursing it switches the selector to
 * Medicine first (Nursing is never sold a Full Crash tier); the Medicine Classic poster does the same for any other profession.
 */
export function usePosterNavigation(selection: BundleSelection, requestFocus: (code: string) => void) {
  const { profession, setProfession } = selection;
  return useCallback(
    (target: PosterTarget) => {
      switch (target.kind) {
        case 'tier':
          requestFocus(heroBundleCode(target.tier, profession));
          break;
        case 'crash-complete':
          if (profession === 'nursing') setProfession('medicine');
          requestFocus('crash-complete');
          break;
        case 'classic-medicine':
          if (profession !== 'medicine') setProfession('medicine');
          revealCard('pkg-full-condensed-medicine');
          break;
        case 'selector':
          document.getElementById('course-bundles')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
          break;
        case 'link':
          window.location.assign(target.href);
          break;
      }
    },
    [profession, requestFocus, setProfession],
  );
}
