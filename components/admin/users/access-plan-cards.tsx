'use client';

import { useCallback, useEffect, useId, useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { Bot, ChevronLeft, ChevronRight, GraduationCap, Layers, Plus, RefreshCcw } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { InlineAlert } from '@/components/ui/alert';
import { Skeleton } from '@/components/ui/skeleton';
import { cn } from '@/lib/utils';
import {
  accessDateLine,
  accessKindLabel,
  accessSignature,
  accessSourceLabel,
  accessStateLabel,
  accessStateTone,
  buildAccessCards,
  cardsFromAccess,
  fetchUserAccessOverview,
  splitAccessCards,
  type AccessCard,
  type AccessOverviewItem,
  type AccessOverviewKind,
  type UserAccessOverview,
} from '@/lib/admin/access-overview';
import type { UserAccess } from '@/lib/user-access';

/**
 * ACC-01: "All access (N)" inside the admin Access > Subscription area. One card per package, add-on, scholarship or
 * Sami grant the learner holds, each with its own state, end date and source, so an admin never has to open Advanced
 * or another tab to see what a learner really has. Phones swipe sideways with a visible "1/3" count; wider screens
 * get a grid. Expired and revoked rows are one click away (not hidden behind Advanced).
 */

const KIND_ICONS: Record<AccessOverviewKind, typeof Layers> = {
  package: Layers,
  addon: Plus,
  scholarship: GraduationCap,
  companion: Bot,
};

export interface AccessPlanCardsProps {
  userId: string;
  /** The access editing model the page already holds: supplies the Primary flag and the degraded fallback list. */
  access: UserAccess | null;
  className?: string;
  /** Shown when nothing is on record at all. */
  emptyMessage?: string;
}

export function AccessPlanCards({
  userId,
  access,
  className,
  emptyMessage = 'No packages, add-ons or grants are on record for this learner.',
}: AccessPlanCardsProps) {
  const headingId = useId();
  const scrollerRef = useRef<HTMLDivElement | null>(null);
  const [overview, setOverview] = useState<UserAccessOverview | null>(null);
  const [status, setStatus] = useState<'loading' | 'ready' | 'error'>('loading');
  const [reloadNonce, setReloadNonce] = useState(0);
  const [showEnded, setShowEnded] = useState(false);
  const [activeIndex, setActiveIndex] = useState(0);

  // Re-read whenever the saved packages / add-ons in the editing model change (grant, remove, suspend, dates ...).
  const signature = accessSignature(access);

  useEffect(() => {
    if (!userId) return;
    let cancelled = false;
    // A refresh keeps the cards that are already on screen; only the very first read shows a skeleton.
    setStatus((previous) => (previous === 'ready' ? 'ready' : 'loading'));
    fetchUserAccessOverview(userId)
      .then((result) => {
        if (cancelled) return;
        setOverview(result);
        setStatus('ready');
      })
      .catch((error) => {
        console.error('Failed to load the learner access overview', error);
        if (!cancelled) setStatus('error');
      });
    return () => {
      cancelled = true;
    };
  }, [userId, signature, reloadNonce]);

  const items = useMemo<AccessOverviewItem[]>(() => {
    if (status === 'ready' && overview) return overview.items;
    // Overview unavailable: degrade to the saved packages / add-on codes rather than showing nothing.
    return status === 'error' ? cardsFromAccess(access) : [];
  }, [status, overview, access]);

  const cards = useMemo(() => buildAccessCards(items, access), [items, access]);
  const { current, ended } = useMemo(() => splitAccessCards(cards), [cards]);
  const visible = showEnded ? [...current, ...ended] : current;
  const total = visible.length;
  const shownIndex = Math.min(activeIndex, Math.max(0, total - 1));

  const handleScroll = useCallback(() => {
    const scroller = scrollerRef.current;
    if (!scroller) return;
    const bounds = scroller.getBoundingClientRect();
    const centre = bounds.left + bounds.width / 2;
    let best = 0;
    let bestDistance = Number.POSITIVE_INFINITY;
    Array.from(scroller.children).forEach((child, index) => {
      const rect = (child as HTMLElement).getBoundingClientRect();
      const distance = Math.abs(rect.left + rect.width / 2 - centre);
      if (distance < bestDistance) {
        best = index;
        bestDistance = distance;
      }
    });
    setActiveIndex(best);
  }, []);

  const goTo = useCallback((index: number) => {
    const scroller = scrollerRef.current;
    if (!scroller || scroller.children.length === 0) return;
    const target = scroller.children[Math.max(0, Math.min(index, scroller.children.length - 1))] as HTMLElement;
    const paddingLeft = parseFloat(getComputedStyle(scroller).paddingLeft) || 0;
    const delta = target.getBoundingClientRect().left - scroller.getBoundingClientRect().left - paddingLeft;
    const reduceMotion = typeof window !== 'undefined' && window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
    scroller.scrollBy({ left: delta, behavior: reduceMotion ? 'auto' : 'smooth' });
  }, []);

  const handleKeyDown = useCallback((event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'ArrowRight') {
      event.preventDefault();
      goTo(shownIndex + 1);
    } else if (event.key === 'ArrowLeft') {
      event.preventDefault();
      goTo(shownIndex - 1);
    } else if (event.key === 'Home') {
      event.preventDefault();
      goTo(0);
    } else if (event.key === 'End') {
      event.preventDefault();
      goTo(total - 1);
    }
  }, [goTo, shownIndex, total]);

  // Toggling the ended rows changes the card count: start again from the first card.
  useEffect(() => {
    setActiveIndex(0);
    scrollerRef.current?.scrollTo({ left: 0 });
  }, [showEnded]);

  return (
    <div className={cn('min-w-0 max-w-full', className)} data-slot="access-plan-cards">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 id={headingId} className="text-sm font-semibold text-admin-fg-strong">
          All access{status === 'loading' ? '' : ` (${current.length})`}
        </h3>
        <div className="flex flex-wrap items-center gap-2">
          {ended.length > 0 ? (
            <button
              type="button"
              aria-pressed={showEnded}
              onClick={() => setShowEnded((value) => !value)}
              className="rounded-admin px-2 py-1 text-xs font-medium text-primary hover:underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
            >
              {showEnded ? 'Hide' : 'Show'} {ended.length} expired / revoked
            </button>
          ) : null}
          <button
            type="button"
            aria-label="Refresh all access"
            onClick={() => setReloadNonce((value) => value + 1)}
            className="inline-flex h-8 w-8 items-center justify-center rounded-admin border border-border/60 text-admin-fg-muted hover:text-admin-fg-strong focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
          >
            <RefreshCcw className={cn('h-3.5 w-3.5', status === 'loading' && 'animate-spin motion-reduce:animate-none')} aria-hidden="true" />
          </button>
        </div>
      </div>

      {status === 'error' ? (
        <InlineAlert
          variant="warning"
          className="mt-3"
          action={(
            <button
              type="button"
              onClick={() => setReloadNonce((value) => value + 1)}
              className="text-xs font-semibold underline"
            >
              Retry
            </button>
          )}
        >
          The detailed access list could not be loaded, so this is the basic view: add-on names, end dates and sources are missing.
        </InlineAlert>
      ) : null}

      {status === 'loading' && items.length === 0 ? (
        <Skeleton className="mt-3 h-32 w-full rounded-2xl" />
      ) : total === 0 ? (
        <p className="mt-3 text-sm text-admin-fg-muted">
          {ended.length > 0 ? 'Nothing is active right now. Expired and revoked items are listed above.' : emptyMessage}
        </p>
      ) : (
        <>
          {total > 1 ? (
            <div className="mt-2 flex items-center justify-between md:hidden">
              <span
                className="text-xs font-semibold tabular-nums text-admin-fg-default"
                aria-label={`Showing item ${shownIndex + 1} of ${total}`}
              >
                {shownIndex + 1}/{total}
              </span>
              <div className="flex items-center gap-1.5">
                <button
                  type="button"
                  aria-label="Previous access item"
                  disabled={shownIndex === 0}
                  onClick={() => goTo(shownIndex - 1)}
                  className="inline-flex h-9 w-9 items-center justify-center rounded-admin border border-border/60 text-admin-fg-default disabled:opacity-40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                >
                  <ChevronLeft className="h-4 w-4" aria-hidden="true" />
                </button>
                <button
                  type="button"
                  aria-label="Next access item"
                  disabled={shownIndex >= total - 1}
                  onClick={() => goTo(shownIndex + 1)}
                  className="inline-flex h-9 w-9 items-center justify-center rounded-admin border border-border/60 text-admin-fg-default disabled:opacity-40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                >
                  <ChevronRight className="h-4 w-4" aria-hidden="true" />
                </button>
              </div>
            </div>
          ) : null}

          <div
            ref={scrollerRef}
            role="region"
            aria-labelledby={headingId}
            aria-roledescription="carousel"
            tabIndex={0}
            onScroll={handleScroll}
            onKeyDown={handleKeyDown}
            className={cn(
              'mt-2 flex snap-x snap-mandatory gap-3 overflow-x-auto overscroll-x-contain pb-2',
              'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
              'md:grid md:snap-none md:grid-cols-2 md:overflow-visible md:pb-0 xl:grid-cols-3',
            )}
          >
            {visible.map((card, index) => (
              <AccessCardView key={card.key} card={card} position={index + 1} total={total} />
            ))}
          </div>
        </>
      )}
    </div>
  );
}

function AccessCardView({ card, position, total }: { card: AccessCard; position: number; total: number }) {
  const Icon = KIND_ICONS[card.kind];
  const over = card.state === 'expired' || card.state === 'revoked';
  return (
    <article
      aria-roledescription="slide"
      aria-label={`${position} of ${total}: ${card.name}`}
      className={cn(
        'flex w-[85%] shrink-0 snap-start flex-col gap-2 rounded-2xl border bg-admin-bg-subtle p-4 sm:w-[55%]',
        'md:w-auto md:shrink',
        card.isPrimary ? 'border-primary/50' : 'border-border/60',
        over && 'opacity-80',
      )}
    >
      <div className="flex items-start gap-3">
        <span className="flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
          <Icon className="h-4 w-4" aria-hidden="true" />
        </span>
        <div className="min-w-0 flex-1">
          <p className="text-2xs font-semibold uppercase tracking-[0.12em] text-muted">
            {accessKindLabel(card.kind)}
            {card.quantity > 1 ? ` x ${card.quantity}` : ''}
          </p>
          <p className="mt-0.5 break-words text-sm font-semibold text-admin-fg-strong">{card.name}</p>
          {card.parentName ? <p className="mt-0.5 break-words text-xs text-muted">On {card.parentName}</p> : null}
        </div>
        <Badge variant={accessStateTone(card.state)} size="sm">{accessStateLabel(card)}</Badge>
      </div>

      <div className="flex flex-wrap items-center gap-1.5">
        {card.isPrimary ? <Badge variant="primary" size="sm">Primary</Badge> : null}
        <Badge
          variant={card.source === 'admin_grant' ? 'secondary' : card.source === 'purchase' ? 'info' : 'outline'}
          size="sm"
        >
          {accessSourceLabel(card.source)}
        </Badge>
        {card.fulfilmentStatus === 'pending_manual' ? <Badge variant="warning" size="sm">Awaiting fulfilment</Badge> : null}
      </div>

      <p className="mt-auto text-xs tabular-nums text-admin-fg-default">{accessDateLine(card)}</p>
      {card.note ? <p className="break-words text-xs text-muted">{card.note}</p> : null}
    </article>
  );
}
