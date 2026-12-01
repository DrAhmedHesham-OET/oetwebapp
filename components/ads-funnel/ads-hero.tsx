import Image from 'next/image';
import { ArrowRight, BarChart3, ClipboardCheck, FileText, Mic, Stethoscope, UserRound } from 'lucide-react';
import styles from './ads-landing.module.css';

/**
 * Hero (owner-approved Design 1 "Consultation", 2 Dec 2026): the official logo, the portrait and the approved short bio,
 * with Live Virtual Patient Speaking and the assessments as the two lead selling points and one "View Packages &
 * Prices" action. Only substantiated claims: teaching since 2018 is 7+ years; 1,750+ is the public results archive.
 * Writing copy never says "AI" (owner directive 2026-10-17), so the assessments are named by what the learner gets.
 */
const HIGHLIGHTS = [
  {
    icon: Mic,
    title: 'Live Virtual Patient Speaking',
    body: 'Real two-way role-plays with a patient who answers back, then detailed OET Speaking feedback.',
  },
  {
    icon: ClipboardCheck,
    title: 'Writing & Speaking Assessments',
    body: 'Each Writing letter is assessed against the OET criteria, with detailed feedback in about 15 minutes.',
  },
] as const;

const SUB_TESTS = [
  { label: 'Listening', value: 390, tone: 'bg-skill-listening' },
  { label: 'Reading', value: 380, tone: 'bg-skill-reading' },
  { label: 'Writing', value: 360, tone: 'bg-skill-writing' },
  { label: 'Speaking', value: 400, tone: 'bg-skill-speaking' },
] as const;

export function AdsHero({ onViewPackages, onViewResults }: { onViewPackages: () => void; onViewResults: () => void }) {
  const words = ['Prepare', 'for', 'OET', 'with', 'the', 'doctor', 'who', 'has', 'taught', 'it'];
  return (
    <section className="relative overflow-hidden bg-surface">
      <div
        aria-hidden="true"
        className="pointer-events-none absolute -right-40 -top-40 h-[42rem] w-[42rem] rounded-full bg-[radial-gradient(closest-side,rgba(124,58,237,0.16),transparent_72%)]"
      />
      <div className="relative mx-auto grid max-w-6xl items-center gap-10 px-4 pb-12 pt-8 sm:px-6 lg:grid-cols-[minmax(0,1.08fr)_minmax(0,0.92fr)] lg:gap-14 lg:pb-20 lg:pt-14">
        <div className="min-w-0">
          <p className={`text-2xs font-extrabold uppercase tracking-[0.16em] text-primary ${styles.rise}`}>Your OET journey starts here</p>
          <h1 className="mt-3 font-display text-[2.35rem] font-semibold leading-[1.03] tracking-[-0.028em] text-navy text-balance sm:text-5xl lg:text-[3.6rem]">
            {words.map((word, index) => (
              <span key={index} className={`inline-block ${styles.rise}`} style={{ ['--d' as string]: `${80 + index * 60}ms` }}>
                {word}&nbsp;
              </span>
            ))}
            <em className={`inline-block font-medium text-primary ${styles.rise}`} style={{ ['--d' as string]: `${80 + words.length * 60}ms` }}>
              since 2018.
            </em>
          </h1>
          <p className={`mt-4 max-w-[60ch] text-base leading-relaxed text-muted sm:text-lg ${styles.rise}`} style={{ ['--d' as string]: '550ms' }}>
            Dr Ahmed Hesham is a medical doctor and OET educator who has coached doctors and nurses to OET success since 2018.
            Recorded courses, exam-style practice and SAMI, your study companion, available 24/7.
          </p>

          <ul className={`mt-6 grid gap-3 sm:grid-cols-2 ${styles.rise}`} style={{ ['--d' as string]: '650ms' }}>
            {HIGHLIGHTS.map(({ icon: Icon, title, body }) => (
              <li key={title} className={`flex gap-3 rounded-2xl border border-primary/25 bg-lavender/60 p-4 ${styles.lift}`}>
                <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-primary text-white dark:bg-primary-700">
                  <Icon className="h-5 w-5" aria-hidden="true" />
                </span>
                <span className="min-w-0">
                  <span className="block text-sm font-extrabold text-navy">{title}</span>
                  <span className="mt-0.5 block text-sm leading-snug text-muted">{body}</span>
                </span>
              </li>
            ))}
          </ul>

          <div className={`mt-7 flex flex-wrap gap-3 ${styles.rise}`} style={{ ['--d' as string]: '750ms' }}>
            <button
              type="button"
              onClick={onViewPackages}
              className={`inline-flex min-h-[52px] items-center justify-center gap-2 rounded-2xl bg-primary px-6 text-base font-extrabold text-white shadow-[0_12px_26px_-12px_rgba(109,40,217,0.8)] transition hover:bg-primary-dark active:scale-[0.97] dark:bg-primary-700 ${styles.shine}`}
            >
              View Packages &amp; Prices <ArrowRight className="h-5 w-5" aria-hidden="true" />
            </button>
            <button
              type="button"
              onClick={onViewResults}
              className="inline-flex min-h-[52px] items-center justify-center rounded-2xl border border-border bg-surface px-6 text-base font-bold text-navy transition hover:border-primary/40 active:scale-[0.97]"
            >
              See student results
            </button>
          </div>

          <ul className={`mt-8 flex flex-wrap gap-x-6 gap-y-3 border-t border-dashed border-border pt-6 ${styles.rise}`} style={{ ['--d' as string]: '850ms' }}>
            {[
              { icon: BarChart3, big: '1,750+', small: 'result screenshots sent by students since 2021' },
              { icon: UserRound, big: '7+', small: 'years teaching OET' },
              { icon: Stethoscope, big: '5', small: 'professions, one platform' },
            ].map(({ icon: Icon, big, small }) => (
              <li key={big} className="flex items-center gap-2.5">
                <span className="flex h-9 w-9 items-center justify-center rounded-xl bg-lavender text-primary">
                  <Icon className="h-4 w-4" aria-hidden="true" />
                </span>
                <span className="max-w-[13rem] text-sm leading-tight text-muted">
                  <b className="text-lg font-extrabold tabular-nums text-navy">{big}</b> {small}
                </span>
              </li>
            ))}
          </ul>
        </div>

        <div className="relative mx-auto aspect-[4/5] w-full max-w-[26rem]" aria-label="Dr Ahmed Hesham">
          <div className={`absolute inset-y-0 left-[10%] right-[6%] overflow-hidden border border-border bg-gradient-to-b from-lavender to-surface ${styles.arch}`}>
            <Image
              src="/brand/dr-hesham-portrait.webp"
              alt="Dr Ahmed Hesham"
              width={960}
              height={1200}
              unoptimized
              priority
              className="absolute inset-x-0 bottom-0 h-[96%] w-full object-cover object-top"
            />
          </div>
          <div
            className={`absolute right-0 top-[14%] flex items-center gap-2 rounded-2xl border border-border bg-surface px-3 py-2 text-xs font-bold text-navy shadow-lg ${styles.float}`}
            style={{ ['--d' as string]: '1000ms' }}
          >
            <span className={`h-2 w-2 rounded-full bg-success ${styles.live}`} /> SAMI · online now
          </div>
          <div
            className={`absolute -right-1 top-[44%] hidden items-center gap-2 rounded-2xl border border-border bg-surface px-3 py-2 text-xs font-bold text-navy shadow-lg sm:flex ${styles.float}`}
            style={{ ['--d' as string]: '1200ms' }}
          >
            <FileText className="h-4 w-4 text-skill-writing" aria-hidden="true" /> Writing feedback in 15 min
          </div>
          <div
            className={`absolute bottom-[7%] left-0 w-[72%] max-w-[16rem] rounded-2xl border border-border bg-surface p-4 shadow-xl ${styles.float}`}
            style={{ ['--d' as string]: '750ms' }}
            aria-label="Illustration of an OET Grade B target"
          >
            <div className="flex items-baseline justify-between gap-2">
              <b className="text-xs font-extrabold uppercase tracking-wider text-navy">Target result</b>
              <span className="text-2xs font-bold text-muted">0 – 500</span>
            </div>
            <div className="relative mt-3 grid gap-2">
              <span
                aria-hidden="true"
                className="absolute -bottom-1 -top-1 border-l-[1.5px] border-dashed border-primary"
                style={{ left: 'calc(70px + (100% - 112px) * 0.7)' }}
              />
              {SUB_TESTS.map((row, index) => (
                <div key={row.label} className="grid grid-cols-[62px_1fr_34px] items-center gap-2 text-[0.72rem] font-bold text-navy">
                  <span>{row.label}</span>
                  <span className="relative h-2 overflow-hidden rounded-full bg-background-light">
                    <i
                      className={`absolute inset-y-0 left-0 rounded-full ${row.tone} ${styles.bar}`}
                      style={{ width: `${(row.value / 500) * 100}%`, ['--d' as string]: `${1000 + index * 120}ms` }}
                    />
                  </span>
                  <em className="text-right not-italic tabular-nums">{row.value}</em>
                </div>
              ))}
            </div>
            <p className="mt-3 text-[0.66rem] font-extrabold text-primary">Grade B · 350</p>
            <p className="mt-0.5 text-[0.66rem] leading-snug text-muted">Illustration of a Grade B target. Check your regulator&apos;s exact grades.</p>
          </div>
        </div>
      </div>
    </section>
  );
}
