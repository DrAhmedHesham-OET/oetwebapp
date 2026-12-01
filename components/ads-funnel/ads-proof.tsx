import Image from 'next/image';
import { ArrowUpRight } from 'lucide-react';
import styles from './ads-landing.module.css';

/**
 * Genuine results near the top of the page (owner, 2 Dec 2026). Six screenshots copied from the public success-stories
 * archive on oetwithdrhesham.co.uk (chosen with no passport, birth date or candidate number visible), and the archive's
 * own per-year counts. No Trustpilot block: the business has no Trustpilot profile yet, and no review is ever invented.
 * shortcut: counts are the archive's totals on 2 Dec 2026; update them here when the archive grows.
 */
const ARCHIVE_URL = 'https://oetwithdrhesham.co.uk/success-stories.html';
const YEARS = [
  ['2021', 8],
  ['2022', 123],
  ['2023', 292],
  ['2024', 882],
  ['2025', 264],
  ['2026', 181],
] as const;
// Each crop keeps the score chart in view (the chart sits at a different height in each chat screenshot).
const SHOTS = [
  { n: 1, focus: 'center 62%' },
  { n: 2, focus: 'center 100%' },
  { n: 3, focus: 'center 0%' },
  { n: 4, focus: 'center 70%' },
  { n: 5, focus: 'center 78%' },
  { n: 6, focus: 'center 0%' },
] as const;

export function AdsProof() {
  const max = Math.max(...YEARS.map(([, value]) => value));
  return (
    <section id="results" className="scroll-mt-20 border-y border-border bg-background-light">
      <div className="mx-auto grid max-w-6xl gap-8 px-4 py-12 sm:px-6 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)] lg:items-center lg:gap-12 lg:py-16">
        <div className={`min-w-0 ${styles.reveal}`}>
          <p className="text-2xs font-extrabold uppercase tracking-[0.16em] text-primary">Real results, not promises</p>
          <p className="mt-3 font-display text-6xl font-semibold leading-none tracking-[-0.03em] text-primary tabular-nums sm:text-7xl">1,750+</p>
          <h2 className="mt-3 font-display text-2xl font-semibold leading-tight text-navy text-balance sm:text-3xl">
            official OET result screenshots, sent to us by our students.
          </h2>
          <p className="mt-3 text-sm leading-relaxed text-muted sm:text-base">
            Every one sits unedited in our public results archive. Most arrive on WhatsApp within hours of results day.
          </p>
          <ul className="mt-5 grid grid-cols-6 items-end gap-1.5" aria-label="Result screenshots per year">
            {YEARS.map(([year, value]) => (
              <li key={year} className="flex flex-col items-center gap-1">
                <span className="text-2xs font-extrabold tabular-nums text-navy">{value}</span>
                <span
                  className="w-full max-w-[2.75rem] rounded-t-md bg-gradient-to-b from-primary to-primary/60"
                  style={{ height: `${Math.max(4, (value / max) * 72)}px` }}
                />
                <span className="text-2xs font-semibold text-muted">{year}</span>
              </li>
            ))}
          </ul>
          <a
            href={ARCHIVE_URL}
            target="_blank"
            rel="noopener noreferrer"
            className="mt-5 inline-flex items-center gap-1.5 text-sm font-extrabold text-primary underline-offset-4 hover:underline"
          >
            Open the full results archive <ArrowUpRight className="h-4 w-4" aria-hidden="true" />
          </a>
        </div>

        <ul
          className={`-mx-4 flex min-w-0 snap-x snap-mandatory gap-3 overflow-x-auto px-4 pb-2 sm:mx-0 sm:px-0 lg:grid lg:grid-cols-3 lg:overflow-visible ${styles.strip}`}
          aria-label="Student result screenshots"
        >
          {SHOTS.map(({ n, focus }) => (
            <li key={n} className="w-[62%] shrink-0 snap-center sm:w-[40%] lg:w-auto">
              <a
                href={ARCHIVE_URL}
                target="_blank"
                rel="noopener noreferrer"
                className={`block overflow-hidden rounded-2xl border border-border bg-surface ${styles.lift}`}
              >
                <Image
                  src={`/ads/results/result-${n}.webp`}
                  alt="OET result screenshot shared by a student"
                  width={560}
                  height={1000}
                  unoptimized
                  loading="lazy"
                  className="aspect-[4/5] w-full object-cover"
                  style={{ objectPosition: focus }}
                />
              </a>
            </li>
          ))}
        </ul>
      </div>
    </section>
  );
}
