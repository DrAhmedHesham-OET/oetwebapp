import Image from 'next/image';
import { BookOpenCheck, Bot, FileCheck2, GraduationCap, Library, MessagesSquare } from 'lucide-react';

/**
 * Hero and credibility (owner spec v1.2 page 5): the official logo, the portrait and the approved short bio
 * (the public website's About page). Only substantiated claims: teaching since 2018 is 7+ years; no reviews.
 */
const REASONS = [
  { label: 'Expert courses', icon: GraduationCap },
  { label: 'Exam-style practice', icon: FileCheck2 },
  { label: 'SAMI 24/7', icon: Bot },
  { label: 'Personal feedback', icon: MessagesSquare },
  { label: 'Live Virtual Patient', icon: BookOpenCheck },
  { label: 'Recall resources', icon: Library },
] as const;

export function AdsHero() {
  return (
    <section className="border-b border-border bg-surface">
      <div className="mx-auto max-w-5xl px-4 pb-8 pt-5 sm:px-6 sm:pb-10">
        <Image
          src="/brand/oet-with-dr-hesham-logo.png"
          alt="OET with Dr Hesham"
          width={1200}
          height={600}
          unoptimized
          priority
          className="h-11 w-auto object-contain sm:h-12"
        />
        <div className="mt-5 grid items-center gap-6 sm:grid-cols-[minmax(0,1fr)_minmax(0,0.8fr)]">
          <div className="min-w-0">
            <h1 className="text-3xl font-bold leading-tight tracking-tight text-navy sm:text-4xl">Your OET journey starts here.</h1>
            <p className="mt-3 inline-flex items-center rounded-full bg-lavender px-3 py-1 text-sm font-semibold text-primary">
              7+ years of OET teaching experience
            </p>
            <p className="mt-3 text-base leading-relaxed text-muted">
              Dr Ahmed Hesham is a medical doctor and OET educator who has coached doctors and nurses to OET success since 2018.
            </p>
          </div>
          <div className="mx-auto w-44 overflow-hidden rounded-surface border border-border bg-background-light shadow-sm sm:w-full sm:max-w-[16rem]">
            <Image
              src="/brand/dr-hesham-portrait.webp"
              alt="Dr Ahmed Hesham"
              width={960}
              height={1200}
              unoptimized
              priority
              className="h-auto w-full object-cover"
            />
          </div>
        </div>

        <div className="mt-7">
          <h2 className="text-lg font-semibold text-navy">Why choose us?</h2>
          <ul className="mt-3 grid grid-cols-2 gap-2 sm:grid-cols-3">
            {REASONS.map(({ label, icon: Icon }) => (
              <li key={label} className="flex items-center gap-2 rounded-xl border border-border bg-background-light px-3 py-2.5 text-sm font-semibold text-navy">
                <Icon className="h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
                <span className="min-w-0">{label}</span>
              </li>
            ))}
          </ul>
        </div>
      </div>
    </section>
  );
}
