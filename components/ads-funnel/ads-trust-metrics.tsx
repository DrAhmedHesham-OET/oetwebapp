import { Bot, FileText, GraduationCap, Users } from 'lucide-react';
import styles from './ads-landing.module.css';

/**
 * Trust metrics directly below the hero (owner brief "Ads Landing Page: Trust metrics & section simplification",
 * 2 Dec 2026). Exactly these four tiles: no results count (1,750+ / 2,000+) and no other statistic may be added.
 * 25K+ is the aggregate audience across the community channels, not a count of unique people; 500+ is the
 * practice-task catalogue figure the owner confirmed for publication.
 */
const METRICS = [
  { icon: GraduationCap, value: '7+', label: 'Years of OET Teaching Experience' },
  { icon: Users, value: '25K+', label: 'Community Members' },
  { icon: FileText, value: '500+', label: 'Exam Practice Tasks' },
  { icon: Bot, value: '24/7', label: 'SAMI AI Study Assistant' },
] as const;

export function AdsTrustMetrics() {
  return (
    <section aria-label="OET with Dr Ahmed Hesham in numbers" className="bg-surface">
      <ul className={`mx-auto grid max-w-6xl grid-cols-2 gap-3 px-4 pb-12 sm:px-6 lg:grid-cols-4 lg:gap-5 lg:pb-16 ${styles.reveal}`}>
        {METRICS.map(({ icon: Icon, value, label }) => (
          <li
            key={value}
            className="flex flex-col items-center rounded-2xl border border-primary/20 bg-surface px-3 py-6 text-center shadow-sm sm:px-5 sm:py-8"
          >
            <span className="flex h-12 w-12 items-center justify-center rounded-xl bg-lavender text-primary">
              <Icon className="h-6 w-6" aria-hidden="true" />
            </span>
            <b className="mt-4 font-display text-4xl font-semibold leading-none tracking-[-0.02em] text-primary tabular-nums sm:text-5xl">
              {value}
            </b>
            <span className="mt-3 max-w-[12rem] text-sm font-bold leading-snug text-navy text-balance">{label}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}
