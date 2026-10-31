import type { ReactNode } from 'react';

/**
 * Owner QA brief (31 Oct 2026): the comparison price of Quick Check, Exam Prep Pro and OET Mastery is drawn with ONE thin
 * diagonal slash, never an X and never a horizontal strike. Only these three packages show one.
 */
export const COMPARISON_PRICE_PACKAGE_CODES: ReadonlySet<string> = new Set([
  'pkg_quick_check',
  'pkg_exam_prep_pro',
  'pkg_oet_mastery',
]);

export function StruckPrice({ children, className = '' }: { children: ReactNode; className?: string }) {
  return (
    <span className={`relative inline-block whitespace-nowrap tabular-nums text-muted ${className}`}>
      <span className="sr-only">Was </span>
      {children}
      <span
        aria-hidden="true"
        className="pointer-events-none absolute -inset-x-0.5 top-1/2 h-px -rotate-12 bg-current"
      />
    </span>
  );
}
