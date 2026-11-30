import { cn } from '@/lib/utils';
import { formatLocaleInTimeZone } from '@/lib/domain/local-time';
import { Sparkles } from 'lucide-react';
import { type HTMLAttributes } from 'react';

/* ─── Generic Badge ─── */
export interface BadgeProps extends HTMLAttributes<HTMLSpanElement> {
  variant?: 'default' | 'success' | 'warning' | 'danger' | 'info' | 'muted' | 'outline' | 'violet' | 'sky' | 'rose' | 'emerald' | 'slate' | 'indigo';
  size?: 'sm' | 'md';
}

const badgeVariants: Record<string, string> = {
  default: 'bg-primary/10 text-primary border border-primary/20',
  // Status tints on DESIGN.md §2 tokens: they flip with the theme and keep AA text.
  success: 'bg-success/10 text-success-strong border border-success/20',
  warning: 'bg-warning/10 text-warning-strong border border-warning/20',
  danger: 'bg-danger/10 text-danger-strong border border-danger/20',
  info: 'bg-info/10 text-info border border-info/20',
  muted: 'bg-surface text-muted border border-border',
  outline: 'bg-transparent text-navy border border-border',
  violet: 'bg-lavender text-primary-dark border border-primary/20',
  // Hue aliases kept for callers; they resolve to the matching semantic tint.
  sky: 'bg-info/10 text-info border border-info/20',
  rose: 'bg-danger/10 text-danger-strong border border-danger/20',
  emerald: 'bg-success/10 text-success-strong border border-success/20',
  slate: 'bg-background-light text-muted border border-border',
  indigo: 'bg-lavender text-primary-dark border border-primary/20',
};

export function Badge({ variant = 'default', size = 'sm', className, children, ...props }: BadgeProps) {
  return (
    <span
      className={cn(
        'inline-flex items-center font-bold rounded-full',
        badgeVariants[variant],
        size === 'sm' ? 'px-2 py-0.5 text-xs' : 'px-3 py-1 text-sm',
        className,
      )}
      {...props}
    >
      {children}
    </span>
  );
}

/* ─── Status Badge ─── */
export type StatusType = 'not_started' | 'in_progress' | 'completed' | 'failed' | 'queued' | 'processing' | 'pending_review' | 'reviewed';

const statusConfig: Record<StatusType, { label: string; variant: BadgeProps['variant'] }> = {
  not_started: { label: 'Not Started', variant: 'muted' },
  in_progress: { label: 'In Progress', variant: 'info' },
  completed: { label: 'Completed', variant: 'success' },
  failed: { label: 'Failed', variant: 'danger' },
  queued: { label: 'Queued', variant: 'muted' },
  processing: { label: 'Processing', variant: 'warning' },
  pending_review: { label: 'Pending Review', variant: 'info' },
  reviewed: { label: 'Reviewed', variant: 'success' },
};

export function StatusBadge({ status, className }: { status: StatusType; className?: string }) {
  const { label, variant } = statusConfig[status];
  return <Badge variant={variant} className={className}>{label}</Badge>;
}

/* ─── Score Range Badge ─── */
export function ScoreRangeBadge({ low, high, label, className }: { low: number; high: number; label?: string; className?: string }) {
  return (
    <span className={cn('inline-flex items-center gap-1.5 px-3 py-1 rounded-full bg-primary/10 text-primary font-bold text-sm', className)}>
      {label && <span className="text-xs font-bold text-primary/70">{label}</span>}
      {low}–{high}
    </span>
  );
}

/* ─── Confidence Badge ─── */
export type ConfidenceLevel = 'high' | 'medium' | 'low';

const confidenceConfig: Record<ConfidenceLevel, { label: string; variant: BadgeProps['variant'] }> = {
  high: { label: 'High Confidence', variant: 'success' },
  medium: { label: 'Medium Confidence', variant: 'warning' },
  low: { label: 'Low Confidence', variant: 'danger' },
};

export function ConfidenceBadge({ level, className }: { level: ConfidenceLevel; className?: string }) {
  const { label, variant } = confidenceConfig[level];
  return <Badge variant={variant} className={className}>{label}</Badge>;
}

/* ─── Criterion Chip ─── */
export function CriterionChip({ label, active, onClick, className }: { label: string; active?: boolean; onClick?: () => void; className?: string }) {
  return (
    <button
      type="button"
      onClick={onClick}
      className={cn(
        'px-3.5 py-2.5 rounded-full text-xs font-bold border transition-[color,background-color,border-color,box-shadow,transform] duration-200 active:scale-95 shadow-sm',
        active
          ? 'bg-primary text-white dark:bg-violet-700 border-primary ring-2 ring-primary/20 ring-offset-1'
          : 'bg-surface text-navy border-border hover:border-primary/50 hover:bg-background-light hover:text-primary dark:text-white dark:border-border dark:hover:bg-background-light dark:hover:border-primary/50',
        className,
      )}
    >
      {label}
    </button>
  );
}

/**
 * Category chip — uses a stable colour per functional category for visual
 * differentiation at a glance. Subtle pastel backgrounds with darker text.
 */
const categoryVariantMap: Record<string, BadgeProps['variant']> = {
  condition: 'rose',
  anatomy: 'sky',
  procedure: 'violet',
  investigation: 'info',
  professional_communication: 'indigo',
  equipment: 'slate',
  medication: 'emerald',
  clinical_communication: 'indigo',
  pharmacology: 'emerald',
  conditions: 'rose',
  symptoms: 'warning',
  symptom: 'warning',
  procedures: 'violet',
  diagnostics: 'info',
  patient_communication: 'violet',
  counselling: 'sky',
  documentation: 'slate',
  medical: 'rose',
  intervention: 'danger',
  general: 'muted',
};

export function CategoryBadge({ category, size }: { category: string; size?: 'sm' | 'md' }) {
  const key = (category || '').toLowerCase().replace(/\s+/g, '_').trim();
  const label = (category || '').replace(/[_-]/g, ' ');
  const variant = categoryVariantMap[key] ?? 'indigo';
  return <Badge variant={variant} size={size}>{label}</Badge>;
}

/**
 * Recall repeat tag — "Nx" where N is how many times a term has appeared across
 * recall exams (its ExamFrequencyCount). A recurring word is shown once and
 * counted, rather than appearing again and again — and its audio is reused
 * rather than regenerated. Tiered styling escalates the visual weight with the
 * count so high-frequency words stand out at a glance:
 *  - 2x  → calm sky pill
 *  - 3x  → elevated violet pill with a ring
 *  - 4x+ → top-tier amber→rose gradient with a sparkle and ring/shadow
 *
 * Renders nothing for counts below 2 (a word seen once is not "repeated").
 */
export function RecallTierBadge({
  count,
  className,
  occurrences,
  setCode,
  setLabels,
  lastUpdatedAt,
  timeZone,
}: {
  count: number;
  className?: string;
  /**
   * Optional per-set occurrence breakdown behind `count`, e.g.
   * `{ old: 2, '2023-2025': 3, '2026': 12 }`. When provided, the tooltip
   * shows where the word recurred.
   */
  occurrences?: Record<string, number> | null;
  /**
   * The recall set being browsed: the badge then shows this set's occurrences
   * only (needs `occurrences`). Without it the number is the total.
   */
  setCode?: string | null;
  /** Optional set-code → human label map for the tooltip (falls back to code). */
  setLabels?: Record<string, string>;
  /**
   * When this word's frequency was last incremented (its `updatedAt`).
   * Surfaced in the tooltip so a recently-repeated word can be told apart
   * from one that hasn't recurred in a while, without a separate UI.
   */
  lastUpdatedAt?: string | null;
  /** IANA zone the "last repeated" date is shown in (the candidate's zone); the device zone when omitted. */
  timeZone?: string;
}) {
  const inSet = setCode && occurrences ? setCode : null;
  const shown = inSet ? (occurrences?.[inSet] ?? 0) : count;
  if (!shown || shown < 2) return null;

  const tier = shown >= 4 ? 'top' : shown === 3 ? 'mid' : 'base';
  const tierClasses: Record<typeof tier, string> = {
    base: 'bg-sky-100 text-sky-700 dark:bg-sky-900/30 dark:text-sky-300',
    mid: 'bg-violet-100 text-violet-700 ring-1 ring-violet-300/60 dark:bg-violet-900/30 dark:text-violet-300 dark:ring-violet-700/50',
    top: 'bg-gradient-to-r from-amber-200 to-rose-200 text-rose-800 ring-1 ring-rose-300/70 shadow-sm dark:from-amber-900/40 dark:to-rose-900/40 dark:text-rose-200 dark:ring-rose-700/50',
  };

  const breakdown = occurrences
    ? Object.entries(occurrences)
        .filter(([, n]) => n > 0)
        .sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))
        .map(([code, n]) => `${setLabels?.[code] ?? code} ×${n}`)
        .join(' · ')
    : '';
  const lastRepeated = lastUpdatedAt
    ? (() => {
        const d = new Date(lastUpdatedAt);
        return Number.isNaN(d.getTime())
          ? ''
          : ` — last repeated ${formatLocaleInTimeZone(d, timeZone, 'date', undefined, { day: 'numeric', month: 'short', year: 'numeric' })}`;
      })()
    : '';
  const where = inSet ? `in ${setLabels?.[inSet] ?? inSet} (${count} across all recall exams)` : 'across recall exams';
  const title = breakdown
    ? `Appeared ${shown} times ${where} — ${breakdown}${lastRepeated}`
    : `Appeared ${shown} times ${where}${lastRepeated}`;

  return (
    <span
      title={title}
      className={cn(
        'inline-flex items-center gap-0.5 rounded-full px-2 py-0.5 text-xs font-bold',
        tierClasses[tier],
        className,
      )}
    >
      {tier === 'top' && <Sparkles size={12} className="text-rose-500 dark:text-rose-300" aria-hidden="true" />}
      ×{shown}
    </span>
  );
}

/**
 * Source / provenance chip — subtle emerald tint for platform-authored content,
 * muted slate for external/unknown provenance.
 */
export function SourceBadge({ label, size }: { label: string; size?: 'sm' | 'md' }) {
  const isPlatform = label.toLowerCase().includes('platform');
  return <Badge variant={isPlatform ? 'emerald' : 'slate'} size={size}>{label}</Badge>;
}
