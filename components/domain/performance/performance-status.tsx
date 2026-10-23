import type { PerformanceStatus } from '@/lib/api/performance';

const STYLE: Record<PerformanceStatus, string> = {
  target_met: 'bg-success/10 text-success-strong',
  below_target: 'bg-warning/10 text-warning-strong',
  no_target: 'bg-lavender text-primary',
  insufficient_evidence: 'bg-background-light text-muted ring-1 ring-border/70',
};

// The compact dashboard wording (Target met / Below / N/A). Everywhere else uses the full server label.
const COMPACT_LABEL: Record<PerformanceStatus, string> = {
  target_met: 'Target met',
  below_target: 'Below',
  no_target: 'Set a goal',
  insufficient_evidence: 'N/A',
};

const FULL_LABEL: Record<PerformanceStatus, string> = {
  target_met: 'Target met',
  below_target: 'Below target',
  no_target: 'Set a target',
  insufficient_evidence: 'Insufficient evidence',
};

/**
 * One evidence status against the learner's own target. Deliberately never red and never a number: a missing or
 * low-confidence result reads "Insufficient evidence", not an alarming forecast.
 */
export function PerformanceStatusBadge({
  status,
  compact = false,
  className = '',
}: {
  status: PerformanceStatus;
  compact?: boolean;
  className?: string;
}) {
  const label = compact ? COMPACT_LABEL[status] : FULL_LABEL[status];
  return (
    <span
      title={FULL_LABEL[status]}
      className={`inline-flex items-center whitespace-nowrap rounded-full px-2.5 py-0.5 text-2xs font-bold ${STYLE[status]} ${className}`}
    >
      {label}
      {compact && status === 'insufficient_evidence' ? <span className="sr-only"> (insufficient evidence)</span> : null}
    </span>
  );
}

/** "12 Oct 2026" for a result date. Empty string for an unparseable value, never "Invalid Date". */
export function formatResultDate(value: string | null | undefined): string {
  if (!value) return '';
  const date = new Date(value);
  return Number.isNaN(date.getTime())
    ? ''
    : date.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}
