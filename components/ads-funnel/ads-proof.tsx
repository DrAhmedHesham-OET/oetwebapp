import Image from 'next/image';
import { ArrowUpRight } from 'lucide-react';
import styles from './ads-landing.module.css';

/**
 * Genuine results near the top of the page (owner, 2 Dec 2026). Six screenshots copied from the public success-stories
 * archive on oetwithdrhesham.co.uk (chosen with no passport, birth date or candidate number visible), and the archive's
. No Trustpilot block: the business has no Trustpilot profile yet, and no review is ever invented.
 * No results count and no per-year graph (owner brief, 2 Dec 2026): never add them back.
 */
const ARCHIVE_URL = 'https://oetwithdrhesham.co.uk/success-stories.html';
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
  return (
    <section id="results" className="scroll-mt-20 border-y border-border bg-background-light">
      <div className="mx-auto grid max-w-6xl gap-8 px-4 py-12 sm:px-6 lg:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)] lg:items-center lg:gap-12 lg:py-16">
        <div className={`min-w-0 ${styles.reveal}`}>
          <p className="text-2xs font-extrabold uppercase tracking-[0.16em] text-primary">Student results</p>
          <h2 className="mt-3 font-display text-2xl font-semibold leading-tight text-navy text-balance sm:text-3xl">
            Official OET result screenshots shared by our students.
          </h2>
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
                  alt={`OET result screenshot ${n} of ${SHOTS.length}, shared by a student`}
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
