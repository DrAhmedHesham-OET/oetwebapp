'use client';

import { useEffect, useRef } from 'react';
import { Bot, FileText, GraduationCap, Users } from 'lucide-react';
import styles from './ads-landing.module.css';

/**
 * Trust metrics directly below the hero (owner brief "Ads Landing Page: Trust metrics & section simplification",
 * 2 Dec 2026). Exactly these four tiles: no results count (1,750+ / 2,000+) and no other statistic may be added.
 * 25K+ is the aggregate audience across the community channels, not a count of unique people; 500+ is the
 * practice-task catalogue figure the owner confirmed for publication.
 *
 * Count-up (owner brief, 2 Dec 2026): the numbers climb from 0 to their final values in about 1.3 seconds the FIRST time the
 * section scrolls into view, then stay fixed (it never restarts when the visitor scrolls up or down). Server-rendered markup
 * already carries the final values, so a crawler, a slow connection, a visitor without JavaScript and a visitor who asked for
 * reduced motion all see the real figures; the counting is a progressive enhancement done by writing text straight into the
 * four value nodes (no re-render per frame, no layout shift: the final text reserves the width).
 */
const METRICS = [
  { icon: GraduationCap, parts: [7, '+'], label: 'Years of OET Teaching Experience' },
  { icon: Users, parts: [25, 'K+'], label: 'Community Members' },
  { icon: FileText, parts: [500, '+'], label: 'Exam Practice Tasks' },
  { icon: Bot, parts: [24, '/', 7], label: 'SAMI AI Study Assistant' },
] as const;

type Part = number | string;

const DURATION_MS = 1300;

const easeOutCubic = (t: number) => 1 - (1 - t) ** 3;

function format(parts: readonly Part[], progress: number): string {
  return parts.map((part) => (typeof part === 'number' ? String(Math.round(part * progress)) : part)).join('');
}

export function AdsTrustMetrics() {
  const listRef = useRef<HTMLUListElement>(null);
  const valueRefs = useRef<(HTMLSpanElement | null)[]>([]);

  useEffect(() => {
    const list = listRef.current;
    if (!list || typeof IntersectionObserver === 'undefined' || window.matchMedia('(prefers-reduced-motion: reduce)').matches) {
      return undefined;
    }

    const paint = (progress: number) => {
      METRICS.forEach((metric, index) => {
        const node = valueRefs.current[index];
        if (node) node.textContent = format(metric.parts, progress);
      });
    };

    let frame = 0;
    let started = false;
    paint(0);
    const observer = new IntersectionObserver(
      (entries) => {
        if (started || !entries.some((entry) => entry.isIntersecting)) return;
        started = true;
        observer.disconnect();
        const begin = performance.now();
        const step = (now: number) => {
          const t = Math.min(1, (now - begin) / DURATION_MS);
          paint(easeOutCubic(t));
          if (t < 1) frame = window.requestAnimationFrame(step);
        };
        frame = window.requestAnimationFrame(step);
      },
      { threshold: 0.25 },
    );
    observer.observe(list);

    return () => {
      observer.disconnect();
      window.cancelAnimationFrame(frame);
      paint(1);
    };
  }, []);

  return (
    <section aria-label="OET with Dr Ahmed Hesham in numbers" className="bg-surface">
      <ul
        ref={listRef}
        className={`mx-auto grid max-w-6xl grid-cols-2 gap-3 px-4 pb-12 sm:px-6 lg:grid-cols-4 lg:gap-5 lg:pb-16 ${styles.reveal}`}
      >
        {METRICS.map(({ icon: Icon, parts, label }, index) => {
          const finalText = format(parts, 1);
          return (
            <li
              key={finalText}
              className="flex flex-col items-center rounded-2xl border border-primary/20 bg-surface px-3 py-6 text-center shadow-sm sm:px-5 sm:py-8"
            >
              <span className="flex h-12 w-12 items-center justify-center rounded-xl bg-lavender text-primary">
                <Icon className="h-6 w-6" aria-hidden="true" />
              </span>
              <b className="mt-4 font-display text-4xl font-semibold leading-none tracking-[-0.02em] text-primary tabular-nums sm:text-5xl">
                <span className="sr-only">{finalText}</span>
                <span className="relative inline-block" aria-hidden="true">
                  {/* The final text is invisible but holds the width, so the counting never moves the tile. */}
                  <span className="invisible">{finalText}</span>
                  <span
                    ref={(node) => {
                      valueRefs.current[index] = node;
                    }}
                    className="absolute inset-0 text-center"
                  >
                    {finalText}
                  </span>
                </span>
              </b>
              <span className="mt-3 max-w-[12rem] text-sm font-bold leading-snug text-navy text-balance">{label}</span>
            </li>
          );
        })}
      </ul>
    </section>
  );
}
