'use client';

import Link from 'next/link';
import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { BookOpen, ClipboardCheck, GraduationCap, Headphones, Package } from 'lucide-react';
import { fetchMyActiveAccess, type ActiveAccessCategory, type ActiveAccessItem } from '@/lib/api/access-activations';
import { queryKeys } from '@/lib/query/keys';

/** Past this many rows the list collapses behind "View all" so the dashboard stays compact. */
const COLLAPSED_ROW_COUNT = 3;

const CATEGORY_ICON: Record<ActiveAccessCategory, typeof BookOpen> = {
  course: GraduationCap,
  recalls: Headphones,
  assessment: ClipboardCheck,
  book: BookOpen,
  package: Package,
};

function formatEndDate(value: string | null): string | null {
  if (!value) return null;
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return null;
  return date.toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' });
}

function rowCaption(item: ActiveAccessItem): string | null {
  const end = formatEndDate(item.expiresAt);
  // Assessment / credits products carry a validity window, not a course expiry; their balance is in the credits card.
  const dateText = end ? (item.category === 'assessment' ? `Valid through ${end}` : `Expires ${end}`) : null;
  const parts = [dateText, item.creditsInLedger ? 'Credits are shown in your balance' : null].filter(Boolean);
  return parts.length > 0 ? parts.join(' · ') : null;
}

function AccessRow({ item }: { item: ActiveAccessItem }) {
  const Icon = CATEGORY_ICON[item.category] ?? Package;
  const caption = rowCaption(item);
  return (
    <li className="flex flex-col gap-2 py-3 sm:flex-row sm:items-center sm:gap-3">
      <div className="flex min-w-0 flex-1 items-start gap-3">
        <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-lavender/60 text-primary">
          <Icon className="h-4 w-4" aria-hidden="true" />
        </span>
        <div className="min-w-0 flex-1">
          <p className="flex flex-wrap items-center gap-x-2 gap-y-1 text-sm font-bold text-navy">
            {/* Long product names wrap instead of truncating, so no entitlement is ever hidden. */}
            <span className="min-w-0 break-words">{item.name}</span>
            {item.isPrimary ? (
              <span className="shrink-0 rounded-full bg-lavender px-2 py-0.5 text-3xs font-bold uppercase tracking-wide text-primary">
                Primary
              </span>
            ) : null}
          </p>
          <p className="mt-0.5 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted">
            <span className="rounded-full bg-success/10 px-2 py-0.5 text-3xs font-bold uppercase tracking-wide text-success-strong">
              Active
            </span>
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
 * "My Active Courses & Packages": every course, package, Recalls product and assessment entitlement the learner can
 * use right now, read from the server-authoritative ownership list. Primary is a highlight, never a filter, so a
 * second purchase never replaces the first. Sits directly under the existing subscription strip; it changes neither the
 * hero, the navigation nor the layout around it.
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
  // An empty or failed list renders nothing: the section must never get in the way of the rest of the dashboard.
  if (items.length === 0) return null;

  const collapsible = items.length > COLLAPSED_ROW_COUNT + 1;
  const visible = collapsible && !expanded ? items.slice(0, COLLAPSED_ROW_COUNT) : items;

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
        <span className="shrink-0 rounded-full bg-lavender px-2.5 py-1 text-3xs font-bold uppercase tracking-wide text-primary">
          {items.length} active
        </span>
      </div>

      <ul className="mt-2 divide-y divide-border/70">
        {visible.map((item) => (
          <AccessRow key={`${item.kind}-${item.id}`} item={item} />
        ))}
      </ul>

      {collapsible ? (
        <button
          type="button"
          onClick={() => setExpanded((value) => !value)}
          aria-expanded={expanded}
          className="touch-expand mt-1 rounded-lg px-2 py-1.5 text-xs font-semibold text-primary transition-colors hover:bg-primary/10"
        >
          {expanded ? 'Show fewer' : `View all (${items.length})`}
        </button>
      ) : null}
    </section>
  );
}
