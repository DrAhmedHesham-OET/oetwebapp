'use client';

import Link from 'next/link';
import {
  CLASSIC_NO_WEBSITE_PRACTICE_LINE,
  WEBSITE_PRACTICE_CTA,
  WEBSITE_PRACTICE_HREF,
  classicCourseLabel,
  classicUpsellTarget,
  isClassicCourseCode,
} from '@/lib/catalog-classic';
import { cn } from '@/lib/utils';

/**
 * The Classic course label block (final v4 brief, 29 Oct 2026): what the course keeps ("Course + Personal Support"), what it
 * does not add ("Additional Website Practice Exams Not Included") and the upgrade path to the Website Practice packages. Renders
 * nothing for any other product.
 */
export function ClassicPracticeNote({ code, className }: { code: string; className?: string }) {
  if (!isClassicCourseCode(code)) return null;
  const upsell = classicUpsellTarget(code);
  return (
    <div data-classic-note="true" className={cn('space-y-1.5 rounded-xl border border-border bg-background-light px-3 py-2.5', className)}>
      <span className="inline-flex items-center rounded-full bg-lavender px-2.5 py-0.5 text-2xs font-bold uppercase tracking-wide text-primary-dark">
        {classicCourseLabel(code)}
      </span>
      <p className="text-xs font-semibold text-muted">{CLASSIC_NO_WEBSITE_PRACTICE_LINE}</p>
      {upsell ? (
        <a
          href={upsell.href}
          data-classic-upsell="true"
          className="block text-xs font-bold text-primary underline-offset-2 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
        >
          {upsell.label}
        </a>
      ) : null}
      <Link
        href={WEBSITE_PRACTICE_HREF}
        className="inline-block text-xs font-semibold text-primary underline-offset-2 hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
      >
        {WEBSITE_PRACTICE_CTA}
      </Link>
    </div>
  );
}
