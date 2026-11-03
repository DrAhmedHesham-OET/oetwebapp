'use client';

import Link from 'next/link';
import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { ArrowRight, BookOpen, Check, ClipboardCheck, GraduationCap, Headphones, Package, Sparkles, Timer } from 'lucide-react';
import {
  fetchMyActiveAccess,
  type ActiveAccessCategory,
  type ActiveAccessItem,
  type ActiveAccessStatus,
} from '@/lib/api/access-activations';
import { queryKeys } from '@/lib/query/keys';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { formatLocaleInTimeZone } from '@/lib/domain/local-time';

/** Past this many additional rows the list collapses behind "Show all"; the featured Primary is never collapsed. */
const COLLAPSED_ROW_COUNT = 3;

const CATEGORY_ICON: Record<ActiveAccessCategory, typeof BookOpen> = {
  course: GraduationCap,
  recalls: Headphones,
  assessment: ClipboardCheck,
  book: BookOpen,
  package: Package,
};

const STATUS_CLASS: Record<ActiveAccessStatus, string> = {
  active: 'bg-success/10 text-success-strong',
  upcoming: 'bg-warning/10 text-warning-strong',
  pending: 'bg-warning/10 text-warning-strong',
  paused: 'bg-warning/10 text-warning-strong',
  past_due: 'bg-warning/10 text-warning-strong',
  expired: 'bg-danger/10 text-danger-strong',
  cancelled: 'bg-danger/10 text-danger-strong',
};

function formatEndDate(value: string | null, timeZone: string): string | null {
  if (!value) return null;
  const label = formatLocaleInTimeZone(value, timeZone, 'date', 'en-GB', { day: 'numeric', month: 'short', year: 'numeric' }, '');
  return label || null;
}

/** Remaining time of the featured Primary, from the server's own day count (never recomputed from a browser clock). */
function remainingLabel(item: ActiveAccessItem): string | null {
  if (item.remainingDays == null) return null;
  if (item.status !== 'active') {
    return item.remainingDays > 0 ? `${item.remainingDays} ${item.remainingDays === 1 ? 'day' : 'days'} preserved` : null;
  }
  if (item.remainingDays === 0) return 'Ends today';
  return `${item.remainingDays} ${item.remainingDays === 1 ? 'day' : 'days'} left`;
}

function rowCaption(item: ActiveAccessItem, timeZone: string): string | null {
  const end = formatEndDate(item.expiresAt, timeZone);
  // Assessment / credits products carry a validity window, not a course expiry; the balance itself is the ledger's.
  const dateText = end
    ? item.status !== 'active'
      ? `Ended ${end}`
      : item.category === 'assessment'
        ? `Valid through ${end}`
        : `Expires ${end}`
    : null;
  const parts = [dateText, item.creditsInLedger ? 'Credits in balance' : null].filter(Boolean);
  return parts.length > 0 ? parts.join(' · ') : null;
}

function StatusBadge({ item }: { item: ActiveAccessItem }) {
  return (
    <span className={`shrink-0 rounded-full px-2 py-0.5 text-3xs font-bold uppercase tracking-wide ${STATUS_CLASS[item.status] ?? STATUS_CLASS.pending}`}>
      {item.statusLabel}
    </span>
  );
}

/** The Admin-designated Primary: its genuine details, one feature per line, left aligned. No price anywhere. */
function FeaturedPrimary({ item }: { item: ActiveAccessItem }) {
  const Icon = CATEGORY_ICON[item.category] ?? Package;
  const remaining = remainingLabel(item);
  const features = item.features ?? [];
  return (
    <div
      data-testid="active-access-primary"
      className="mt-3 rounded-2xl border border-primary/20 bg-lavender/30 p-4 sm:p-5"
    >
      <div className="flex items-start gap-3">
        <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-lavender text-primary">
          <Icon className="h-5 w-5" aria-hidden="true" />
        </span>
        <div className="min-w-0 flex-1">
          {/* The selected Primary wraps naturally and is never truncated, so its full name is always readable. */}
          <h3 className="break-words text-base font-bold leading-snug text-navy">{item.name}</h3>
          <div className="mt-2 flex flex-wrap items-center gap-2">
            <span className="shrink-0 rounded-full bg-primary px-2 py-0.5 text-3xs font-bold uppercase tracking-wide text-white">
              Primary
            </span>
            <StatusBadge item={item} />
          </div>
        </div>
      </div>

      {remaining ? (
        <p className="mt-3 flex items-center gap-1.5 text-sm font-semibold text-navy">
          <Timer className="h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
          {remaining}
        </p>
      ) : null}

      {features.length > 0 ? (
        <ul className="mt-3 flex flex-col gap-1.5" aria-label="Included in this package">
          {features.map((feature) => (
            <li key={feature} className="flex items-start gap-2 text-sm text-navy">
              <Check className="mt-0.5 h-4 w-4 shrink-0 text-primary" aria-hidden="true" />
              <span className="min-w-0 break-words">{feature}</span>
            </li>
          ))}
        </ul>
      ) : null}

      {item.includesCompanion ? (
        <Link
          href="/companion"
          className="mt-3 flex min-h-11 items-center gap-2 rounded-xl bg-lavender px-3 py-2 text-xs font-semibold text-primary ring-1 ring-primary/20 transition-colors hover:bg-lavender/80"
        >
          <Sparkles className="h-4 w-4 shrink-0" aria-hidden="true" />
          <span className="min-w-0">Includes Sami &mdash; Your Personal OET Learning Companion</span>
        </Link>
      ) : null}

      <Link
        href={item.actionPath}
        className="mt-4 inline-flex min-h-11 w-full items-center justify-center gap-1.5 rounded-xl bg-primary px-4 py-2 text-sm font-semibold text-white transition-colors hover:bg-primary-dark sm:w-auto"
      >
        {item.actionLabel} <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
      </Link>
    </div>
  );
}

/** Every other product: one compact row, no extra large card. */
function CompactRow({ item }: { item: ActiveAccessItem }) {
  const { timeZone } = useLearnerTimeZone();
  const Icon = CATEGORY_ICON[item.category] ?? Package;
  const caption = rowCaption(item, timeZone);
  return (
    <li data-testid="active-access-row" className="flex flex-col gap-2 py-3 sm:flex-row sm:items-center sm:gap-3">
      <div className="flex min-w-0 flex-1 items-start gap-3">
        <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-lavender/60 text-primary">
          <Icon className="h-4 w-4" aria-hidden="true" />
        </span>
        <div className="min-w-0 flex-1">
          {/* Long product names wrap instead of truncating, so no entitlement is ever hidden. */}
          <p className="break-words text-sm font-bold text-navy">{item.name}</p>
          <p className="mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted">
            <StatusBadge item={item} />
            {caption ? <span className="min-w-0 break-words">{caption}</span> : null}
          </p>
        </div>
      </div>
      <Link
        href={item.actionPath}
        className="touch-expand inline-flex shrink-0 items-center gap-1 self-start rounded-lg px-2 py-1.5 text-xs font-semibold text-primary transition-colors hover:bg-primary/10 sm:self-center"
      >
        {item.actionLabel} <span aria-hidden="true">&rsaquo;</span>
      </Link>
    </li>
  );
}

/**
 * "My Active Courses & Packages": ONE container that always renders (zero, one or many products). The package the Admin
 * designated Primary is featured first with its genuine details; every other product is a compact row inside the same
 * card. The list is server-authoritative (`GET /v1/me/active-access`): nothing is inferred on the client from receipts or
 * from the Primary flag, and the Primary is a role, never a filter.
 */
export function ActiveAccessSection({ userId, enabled }: { userId: string; enabled: boolean }) {
  const [expanded, setExpanded] = useState(false);
  const query = useQuery({
    queryKey: queryKeys.dashboard.activeAccess(userId),
    queryFn: fetchMyActiveAccess,
    staleTime: 60_000,
    enabled,
  });

  const items = query.data?.items ?? [];
  const featured = items.find((item) => item.isPrimary) ?? items[0] ?? null;
  const others = featured ? items.filter((item) => item !== featured) : [];
  const collapsible = others.length > COLLAPSED_ROW_COUNT + 1;
  const visibleOthers = collapsible && !expanded ? others.slice(0, COLLAPSED_ROW_COUNT) : others;
  const activeCount = query.data?.count ?? 0;

  return (
    <section
      aria-labelledby="active-access-heading"
      data-testid="active-access-section"
      className="mt-4 rounded-2xl border border-border bg-surface px-4 py-4 shadow-sm sm:px-5"
    >
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0">
          <h2 id="active-access-heading" className="text-sm font-bold text-navy">
            My Active Courses &amp; Packages
          </h2>
          <p className="mt-0.5 text-xs text-muted">Every currently usable purchase and access grant</p>
        </div>
        {query.data ? (
          <span className="shrink-0 rounded-full bg-lavender px-2.5 py-1 text-3xs font-bold uppercase tracking-wide text-primary">
            {activeCount} active
          </span>
        ) : null}
      </div>

      {query.isPending ? (
        // Reserve the footprint so the loaded card cannot shift the page below it.
        <div className="mt-3 min-h-[148px] animate-pulse rounded-2xl bg-background-light" aria-hidden="true" />
      ) : query.isError ? (
        <div className="mt-3 flex flex-wrap items-center gap-3 rounded-xl bg-background-light px-3 py-3 text-sm text-muted">
          <span className="min-w-0 flex-1">
            Your courses and packages could not be loaded right now. Your access is not affected.
          </span>
          <button
            type="button"
            onClick={() => void query.refetch()}
            className="touch-expand shrink-0 rounded-lg px-3 py-1.5 text-xs font-semibold text-primary transition-colors hover:bg-primary/10"
          >
            Try again
          </button>
        </div>
      ) : featured ? (
        <>
          <FeaturedPrimary item={featured} />
          {others.length > 0 ? (
            <ul className="mt-2 divide-y divide-border/70">
              {visibleOthers.map((item) => (
                <CompactRow key={`${item.kind}-${item.id}`} item={item} />
              ))}
            </ul>
          ) : null}
          {collapsible ? (
            <button
              type="button"
              onClick={() => setExpanded((value) => !value)}
              aria-expanded={expanded}
              className="touch-expand mt-1 rounded-lg px-2 py-1.5 text-xs font-semibold text-primary transition-colors hover:bg-primary/10"
            >
              {expanded ? 'Show fewer' : `Show all (${others.length})`}
            </button>
          ) : null}
        </>
      ) : (
        <div className="mt-3 flex flex-col items-start gap-2 rounded-xl bg-background-light px-3 py-4">
          <p className="text-sm font-semibold text-navy">No active courses or packages yet</p>
          <p className="text-xs text-muted">Anything you buy or are given access to appears here as soon as it is active.</p>
          <Link
            href="/catalog"
            className="touch-expand -mx-2 inline-flex items-center gap-1 rounded-lg px-2 py-1.5 text-xs font-semibold text-primary transition-colors hover:bg-primary/10"
          >
            See all catalog <ArrowRight className="h-3.5 w-3.5 rtl:rotate-180" aria-hidden="true" />
          </Link>
        </div>
      )}

      {featured ? (
        <Link
          href="/catalog"
          className="touch-expand -mx-2 mt-2 inline-flex items-center gap-1 rounded-lg px-2 py-1.5 text-xs font-semibold text-primary transition-colors hover:bg-primary/10"
        >
          See all catalog <ArrowRight className="h-3.5 w-3.5 rtl:rotate-180" aria-hidden="true" />
        </Link>
      ) : null}
    </section>
  );
}
