import Image from 'next/image';
import { ArrowRight, Bot, FileCheck2, GraduationCap, Library, MessagesSquare, Mic, Plus } from 'lucide-react';
import styles from './ads-landing.module.css';

/**
 * The persuasive middle and end of the ads page (owner-approved Design 1, 2 Dec 2026). Every count is the shared
 * catalogue copy (lib/catalog-website-packages.ts); nothing here is a promise of a score.
 */
const REASONS = [
  { icon: GraduationCap, title: 'Expert courses', body: 'Full recorded courses for every sub-test, built around how OET is actually marked.' },
  { icon: FileCheck2, title: 'Exam-style practice', body: 'Hundreds of Listening and Reading exams, Writing tasks and Speaking cards.' },
  { icon: Bot, title: 'SAMI 24/7', body: 'A study companion that answers your OET questions at any hour.' },
  { icon: MessagesSquare, title: 'Personal feedback', body: 'Writing letters assessed by Dr Ahmed Hesham, with clear corrections.' },
  { icon: Mic, title: 'Live Virtual Patient', body: 'Two-way Speaking role-plays with a patient who answers back.' },
  { icon: Library, title: 'Recall resources', body: 'Recent recalls, the 2026 TutorBook and Listening recall vocabulary.' },
] as const;

const LIBRARY = [
  { count: '160+', label: 'Listening exams', note: 'Beyond the usual Jahshan and Benchmark sets', tone: 'text-skill-listening', bar: 'bg-skill-listening' },
  { count: '100+', label: 'Reading exams', note: 'With answer keys and rationales', tone: 'text-skill-reading', bar: 'bg-skill-reading' },
  { count: '90+', label: 'Writing tasks', note: 'Every main OET letter type', tone: 'text-skill-writing', bar: 'bg-skill-writing' },
  { count: '100+', label: 'Speaking cards', note: 'Across scenarios and card types', tone: 'text-skill-speaking', bar: 'bg-skill-speaking' },
] as const;

function SectionHead({ eyebrow, title }: { eyebrow: string; title: string }) {
  return (
    <div className={styles.reveal}>
      <p className="text-2xs font-extrabold uppercase tracking-[0.16em] text-primary">{eyebrow}</p>
      <h2 className="mt-3 max-w-3xl font-display text-[1.9rem] font-semibold leading-[1.1] tracking-[-0.02em] text-navy text-balance sm:text-[2.6rem]">
        {title}
      </h2>
    </div>
  );
}

export function AdsWhy() {
  return (
    <section className="mx-auto max-w-6xl px-4 py-14 sm:px-6 lg:py-20">
      <SectionHead eyebrow="Why candidates choose us" title="Everything OET tests, taught by a doctor who knows the clinic." />
      <ul className="mt-8 grid gap-3.5 sm:grid-cols-2 lg:grid-cols-3">
        {REASONS.map(({ icon: Icon, title, body }) => (
          <li key={title} className={`rounded-2xl border border-border bg-surface p-5 ${styles.lift} ${styles.reveal}`}>
            <span className="flex h-11 w-11 items-center justify-center rounded-xl bg-lavender text-primary">
              <Icon className="h-5 w-5" aria-hidden="true" />
            </span>
            <h3 className="mt-3 text-base font-extrabold text-navy">{title}</h3>
            <p className="mt-1 text-sm leading-relaxed text-muted">{body}</p>
          </li>
        ))}
      </ul>
      <ul className={`mt-4 grid grid-cols-2 gap-3.5 lg:grid-cols-4 ${styles.reveal}`} aria-label="Practice library">
        {LIBRARY.map((item) => (
          <li key={item.label} className="relative overflow-hidden rounded-2xl border border-border bg-surface p-5">
            <span aria-hidden="true" className={`absolute inset-y-0 left-0 w-1 ${item.bar}`} />
            <b className={`block text-3xl font-extrabold tracking-tight tabular-nums ${item.tone}`}>{item.count}</b>
            <span className="text-sm font-bold text-navy">{item.label}</span>
            <span className="mt-0.5 block text-xs text-muted">{item.note}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}

export function AdsHowItWorks({ paymentNote }: { paymentNote: string }) {
  const steps = [
    { title: 'Choose your package', body: 'Pick your profession and, where it applies, your exam format. Only the packages that fit you are shown.' },
    { title: 'Confirm your email', body: 'Enter your name and email. We send a 6-digit code; no password is needed to pay.' },
    { title: 'Pay and start', body: paymentNote },
  ];
  return (
    <section className="mx-auto max-w-6xl px-4 py-14 sm:px-6 lg:py-20">
      <SectionHead eyebrow="How it works" title="From this page to your first lesson in minutes." />
      <ol className="mt-8 grid gap-3.5 md:grid-cols-3">
        {steps.map((step, index) => (
          <li key={step.title} className={`rounded-2xl border border-border bg-surface p-6 ${styles.reveal}`}>
            <span className="font-display text-4xl font-semibold leading-none text-primary">{index + 1}</span>
            <h3 className="mt-3 text-base font-extrabold text-navy">{step.title}</h3>
            <p className="mt-1 text-sm leading-relaxed text-muted">{step.body}</p>
          </li>
        ))}
      </ol>
    </section>
  );
}

export function AdsTeacher() {
  return (
    <section className="mx-auto grid max-w-6xl items-center gap-8 px-4 pb-14 sm:px-6 md:grid-cols-[minmax(0,0.8fr)_minmax(0,1.2fr)] lg:gap-14 lg:pb-20">
      <div className={`mx-auto aspect-[4/5] w-full max-w-[22rem] overflow-hidden rounded-[28px] border border-border bg-lavender ${styles.reveal}`}>
        <Image
          src="/brand/dr-hesham-portrait.webp"
          alt="Dr Ahmed Hesham"
          width={960}
          height={1200}
          unoptimized
          loading="lazy"
          className="h-full w-full object-cover object-top"
        />
      </div>
      <div className={styles.reveal}>
        <p className="text-2xs font-extrabold uppercase tracking-[0.16em] text-primary">Meet your teacher</p>
        <h2 className="mt-3 font-display text-[2.2rem] font-semibold leading-tight text-navy sm:text-[2.8rem]">Dr Ahmed Hesham</h2>
        <p className="mt-4 font-display text-xl italic leading-snug text-navy sm:text-2xl">
          A medical doctor and OET educator who has coached doctors and nurses to OET success since 2018.
        </p>
        <ul className="mt-6 flex flex-wrap gap-2.5 text-sm font-bold text-navy">
          <li className="rounded-xl border border-border bg-surface px-3.5 py-2"><span className="text-primary">7+</span> years teaching OET</li>
          <li className="rounded-xl border border-border bg-surface px-3.5 py-2">Writing letters assessed <span className="text-primary">personally</span></li>
          <li className="rounded-xl border border-border bg-surface px-3.5 py-2"><span className="text-primary">5</span> professions covered</li>
        </ul>
      </div>
    </section>
  );
}

export function AdsFaq({ items }: { items: ReadonlyArray<readonly [string, string]> }) {
  return (
    <section className="mx-auto max-w-6xl px-4 pb-14 sm:px-6 lg:pb-20">
      <SectionHead eyebrow="Questions" title="Before you choose" />
      <div className="mt-8 grid max-w-3xl gap-2.5">
        {items.map(([question, answer]) => (
          <details key={question} className="group rounded-2xl border border-border bg-surface open:border-primary/40">
            <summary className="flex cursor-pointer list-none items-center justify-between gap-4 p-5 font-extrabold text-navy [&::-webkit-details-marker]:hidden">
              {question}
              <span className="flex h-7 w-7 shrink-0 items-center justify-center rounded-full bg-lavender text-primary transition-transform duration-300 group-open:rotate-45">
                <Plus className="h-4 w-4" aria-hidden="true" />
              </span>
            </summary>
            <p className="px-5 pb-5 text-sm leading-relaxed text-muted sm:text-base">{answer}</p>
          </details>
        ))}
      </div>
    </section>
  );
}

export function AdsFinalCta({ onViewPackages }: { onViewPackages: () => void }) {
  return (
    <section className="mx-auto max-w-6xl px-4 pb-16 sm:px-6">
      <div className={`relative grid items-center gap-6 overflow-hidden rounded-[30px] bg-primary p-8 text-white sm:p-12 md:grid-cols-[minmax(0,1fr)_auto] dark:bg-primary-700 ${styles.reveal}`}>
        <span
          aria-hidden="true"
          className="pointer-events-none absolute -right-32 -top-52 h-[30rem] w-[30rem] rounded-full bg-[radial-gradient(closest-side,rgba(255,255,255,0.22),transparent)]"
        />
        <div className="relative">
          <h2 className="font-display text-3xl font-semibold leading-tight sm:text-4xl">Your OET journey starts here.</h2>
          <p className="mt-2 text-white/85">Choose your package now. Enrolment takes just a few minutes.</p>
        </div>
        <button
          type="button"
          onClick={onViewPackages}
          className={`relative inline-flex min-h-[52px] items-center justify-center gap-2 rounded-2xl bg-white px-6 font-extrabold text-primary-800 transition hover:bg-lavender active:scale-[0.97] ${styles.shine}`}
        >
          View Packages &amp; Prices <ArrowRight className="h-5 w-5" aria-hidden="true" />
        </button>
      </div>
    </section>
  );
}
