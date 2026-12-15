'use client';

import { cloneElement, isValidElement } from 'react';
import Link from 'next/link';
import type { ComponentProps, ElementType, HTMLAttributes, ReactNode } from 'react';
import { ArrowRight } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { LearnerSurfaceSectionHeader } from '@/components/domain/learner-surface';
import type {
  LearnerPageHeroModel,
  LearnerPageHeroHighlight,
  LearnerSurfaceAccent,
  LearnerSurfaceAction,
} from '@/lib/learner-surface';
import { sanitizeLearnerPageHeroHighlights } from '@/lib/learner-surface';
import { cn } from '@/lib/utils';

type LearnerSurfaceSectionHeaderProps = ComponentProps<typeof LearnerSurfaceSectionHeader>;
type AdminRouteIcon = ElementType | ReactNode;

const accentClassMap: Record<LearnerSurfaceAccent, { icon: string; chip: string }> = {
  primary: { icon: 'bg-primary/20 text-primary', chip: 'bg-primary/10 text-violet-300 border-primary/20' },
  navy: { icon: 'bg-primary/20 text-primary', chip: 'bg-admin-border/80 text-admin-text-muted border-admin-border' },
  amber: { icon: 'bg-warning/15 text-warning-strong', chip: 'bg-warning/10 text-amber-300 border-warning/20' },
  blue: { icon: 'bg-info/15 text-info', chip: 'bg-info/10 text-blue-300 border-info/20' },
  indigo: { icon: 'bg-primary/15 text-primary', chip: 'bg-primary/10 text-indigo-300 border-primary/20' },
  purple: { icon: 'bg-primary/15 text-primary', chip: 'bg-primary/10 text-purple-300 border-primary/20' },
  rose: { icon: 'bg-danger/15 text-danger-strong', chip: 'bg-danger/10 text-rose-300 border-danger/20' },
  emerald: { icon: 'bg-success/15 text-success-strong', chip: 'bg-success/10 text-emerald-300 border-success/20' },
  slate: { icon: 'bg-slate-500/15 text-slate-300', chip: 'bg-slate-500/10 text-slate-300 border-slate-500/20' },
  listening: { icon: 'bg-skill-listening/15 text-skill-listening', chip: 'bg-skill-listening/10 text-skill-listening border-skill-listening/20' },
  reading: { icon: 'bg-skill-reading/15 text-skill-reading', chip: 'bg-skill-reading/10 text-skill-reading border-skill-reading/20' },
  writing: { icon: 'bg-skill-writing/15 text-skill-writing', chip: 'bg-skill-writing/10 text-skill-writing border-skill-writing/20' },
  speaking: { icon: 'bg-skill-speaking/15 text-skill-speaking', chip: 'bg-skill-speaking/10 text-skill-speaking border-skill-speaking/20' },
};

function renderAdminRouteIcon(icon: AdminRouteIcon | undefined, className: string) {
  if (!icon) return null;
  if (typeof icon === 'function' || typeof icon === 'string') {
    const Icon = icon as ElementType;
    return <Icon className={className} />;
  }
  if (isValidElement<{ className?: string }>(icon)) {
    return cloneElement(icon, { className: cn(icon.props.className, className) });
  }
  return null;
}

export function AdminRouteWorkspace({ className, children, ...props }: HTMLAttributes<HTMLDivElement>) {
  return (
    <div className={cn('flex flex-col gap-3 min-h-0', className)} {...props}>
      {children}
    </div>
  );
}

function renderAdminAction(action: LearnerSurfaceAction | undefined) {
  if (!action) return null;

  if (action.href) {
    return (
      <Link
        href={action.href}
        className={cn(
          'inline-flex min-h-10 items-center justify-center rounded-lg px-4 text-sm font-bold transition-colors focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
          action.variant === 'outline' || action.variant === 'secondary'
            ? 'border border-admin-border text-admin-text hover:bg-admin-surface-raised'
            : action.variant === 'ghost'
              ? 'text-admin-text-muted hover:bg-admin-surface-raised'
              : 'bg-admin-primary text-admin-primary-fg hover:bg-admin-primary-hover',
        )}
      >
        {action.label}
      </Link>
    );
  }

  return (
    <Button variant={action.variant === 'ghost' ? 'ghost' : action.variant === 'outline' ? 'outline' : 'primary'} onClick={action.onClick}>
      {action.label}
    </Button>
  );
}

export function AdminRouteHero({
  title,
  description,
  eyebrow,
  icon: Icon,
  accent = 'navy',
  highlights: rawHighlights,
  aside,
  primaryAction,
  secondaryAction,
}: LearnerPageHeroModel & {
  primaryAction?: LearnerSurfaceAction;
  secondaryAction?: LearnerSurfaceAction;
}) {
  const palette = accentClassMap[accent];
  const highlights = sanitizeLearnerPageHeroHighlights(rawHighlights);
  const hasActions = Boolean(primaryAction) || Boolean(secondaryAction);

  return (
    <section className="rounded-2xl border border-admin-border bg-admin-surface px-5 py-4 shadow-sm">
      <div className="flex flex-col gap-4 xl:flex-row xl:items-start xl:justify-between">
        <div className="min-w-0 flex-1">
          <div className="flex items-start gap-3">
            {Icon ? <div className={cn('mt-0.5 flex h-10 w-10 shrink-0 items-center justify-center rounded-lg', palette.icon)}>
              {renderAdminRouteIcon(Icon, 'h-5 w-5')}
            </div> : null}
            <div className="min-w-0">
              {eyebrow && <p className="eyebrow text-admin-text-muted">{eyebrow}</p>}
              <h1 className="mt-1 text-xl font-bold leading-tight tracking-tight text-admin-text">{title}</h1>
              <p className="mt-1.5 max-w-4xl text-sm leading-6 text-admin-text-muted">{description}</p>
            </div>
          </div>
          {highlights.length > 0 && (
            <div className="mt-4 flex flex-wrap gap-2">
              {highlights.map((item) => (
                <div key={`${item.label}-${item.value}`} className="min-w-0 rounded-2xl border border-admin-border bg-admin-surface-raised/60 px-3 py-2">
                  <div className="flex items-center gap-2 eyebrow text-admin-text-muted">
                    {renderAdminRouteIcon(item.icon, 'h-3.5 w-3.5')}
                    {item.label}
                  </div>
                  <p className="mt-1 text-sm font-bold text-admin-text">{item.value}</p>
                </div>
              ))}
            </div>
          )}
          {hasActions && (
            <div className="mt-4 flex flex-wrap gap-2">
              {renderAdminAction(primaryAction)}
              {renderAdminAction(secondaryAction)}
            </div>
          )}
        </div>
        {aside ? <div className="min-w-0 shrink-0 xl:max-w-sm">{aside}</div> : null}
      </div>
    </section>
  );
}

export function AdminRouteSectionHeader({
  action,
  actions,
  meta,
  eyebrow,
  icon: Icon,
  accent = 'navy',
  highlights,
  className,
  title,
  description,
}: LearnerSurfaceSectionHeaderProps & {
  actions?: ReactNode;
  meta?: string;
  icon?: AdminRouteIcon;
  accent?: LearnerSurfaceAccent;
  highlights?: LearnerPageHeroHighlight[];
}) {
  const hasActions = Boolean(action) || Boolean(actions);
  const palette = accentClassMap[accent];
  const safeHighlights = sanitizeLearnerPageHeroHighlights(highlights);
  return (
    <div className={cn('flex flex-col gap-4 rounded-2xl border border-admin-border bg-admin-surface px-5 py-4 shadow-sm sm:flex-row sm:items-center sm:justify-between', className)}>
      <div className="flex min-w-0 flex-1 items-start gap-3">
        {Icon ? <div className={cn('shrink-0 rounded-lg p-2', palette.icon)}>
          {renderAdminRouteIcon(Icon, 'h-5 w-5')}
        </div> : null}
        <div className="min-w-0">
          <div className="flex flex-wrap items-center gap-2">
            {eyebrow && <span className={cn('rounded-full border px-2 py-0.5 eyebrow', palette.chip)}>{eyebrow}</span>}
            {title && <h1 className="text-xl font-bold tracking-tight text-admin-text leading-none">{title}</h1>}
            {meta && <span className="rounded-full bg-admin-surface-raised px-2 py-0.5 eyebrow text-admin-text-muted">{meta}</span>}
          </div>
          {description && <p className="mt-1.5 max-w-4xl text-xs leading-snug text-admin-text-muted">{description}</p>}
          {safeHighlights.length > 0 && (
            <div className="mt-3 flex flex-wrap gap-2">
              {safeHighlights.map((item) => (
                <span key={`${item.label}-${item.value}`} className="rounded-full border border-admin-border bg-admin-surface-raised px-2 py-1 eyebrow text-admin-text-muted">
                  {item.label}: <span className="text-admin-text">{item.value}</span>
                </span>
              ))}
            </div>
          )}
        </div>
      </div>
      {hasActions && (
        <div className="flex w-full flex-wrap items-center gap-2 sm:w-auto sm:justify-end">
          {action}
          {actions}
        </div>
      )}
    </div>
  );
}

export function AdminRouteFreshnessBadge({ value }: { value?: string | null }) {
  return (
    <span className="text-xs text-admin-text-muted">
      {value ? `Updated ${new Date(value).toLocaleString()}` : 'Freshness unavailable'}
    </span>
  );
}

export function AdminRouteSummaryCard({
  label, value, hint, accent, icon, tone = 'default', statusLabel, primaryAction, secondaryAction, className,
}: {
  label: string;
  value: string | number;
  hint?: string;
  accent?: LearnerSurfaceAccent;
  icon?: AdminRouteIcon;
  tone?: 'default' | 'success' | 'warning' | 'danger';
  statusLabel?: string;
  primaryAction?: LearnerSurfaceAction;
  secondaryAction?: LearnerSurfaceAction;
  className?: string;
}) {
  const bg: Record<string, string> = {
    default: 'bg-admin-surface border-admin-border',
    success: 'bg-success/10 border-success/20',
    warning: 'bg-warning/10 border-warning/20',
    danger: 'bg-danger/10 border-danger/20',
  };
  const valMap: Record<string, string> = {
    default: 'text-admin-text', success: 'text-success-strong', warning: 'text-warning-strong', danger: 'text-danger-strong',
  };
  const icoMap: Record<string, string> = {
    default: 'text-admin-text-muted', success: 'text-success-strong', warning: 'text-warning-strong', danger: 'text-danger-strong',
  };

  return (
    <div data-slot="summary-card" className={cn('flex items-center gap-3 rounded-2xl border px-4 py-3 flex-1 min-w-0 shadow-sm', bg[tone], className)}>
      {renderAdminRouteIcon(icon, cn('h-5 w-5 shrink-0', icoMap[tone]))}
      <div className="min-w-0 flex-1">
        <p className="eyebrow text-admin-text-muted truncate leading-none mb-1">{label}</p>
        <p className={cn('text-xl font-bold leading-none tabular-nums tracking-tight', valMap[tone])}>{value}</p>
        {hint && <p className="mt-1 text-xs text-admin-text-muted leading-none">{hint}</p>}
      </div>
    </div>
  );
}

export function AdminRoutePanel({
  title,
  description,
  actions,
  children,
  className,
  contentClassName,
}: {
  title?: string;
  description?: string;
  actions?: ReactNode;
  children: ReactNode;
  className?: string;
  contentClassName?: string;
}) {
  return (
    <div className={cn('rounded-2xl border border-admin-border bg-admin-surface shadow-sm overflow-hidden flex flex-col', className)}>
      {(title || description || actions) && (
        <div className="flex flex-col gap-4 sm:flex-row sm:items-center sm:justify-between px-4 py-2.5 border-b border-admin-border/60 bg-admin-surface-raised/40 shrink-0">
          <div className="flex flex-col">
            {title && <h2 className="eyebrow text-admin-text-muted leading-none">{title}</h2>}
            {description && <p className="mt-1 text-xs text-admin-text-muted">{description}</p>}
          </div>
          {actions && <div className="flex flex-wrap items-center gap-2">{actions}</div>}
        </div>
      )}
      <div className={cn('flex-1 min-h-0 p-4 text-admin-text', contentClassName)}>{children}</div>
    </div>
  );
}

export function AdminRouteRedirectNotice({
  title,
  description,
  className,
}: {
  title: string;
  description: string;
  className?: string;
}) {
  return (
    <AdminRouteWorkspace className={cn('p-6', className)}>
      <AdminRoutePanel>
        <div className="flex items-center gap-3">
          <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-2xl bg-primary/15 text-primary">
            <ArrowRight className="h-5 w-5" aria-hidden="true" />
          </div>
          <div className="min-w-0">
            <p className="text-sm font-bold text-admin-text">{title}</p>
            <p className="mt-1 text-xs text-admin-text-muted">{description}</p>
          </div>
        </div>
      </AdminRoutePanel>
    </AdminRouteWorkspace>
  );
}
