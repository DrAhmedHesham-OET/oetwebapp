'use client';

import { useEffect, useState } from 'react';
import { Presentation } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { EmptyState } from '@/components/ui/empty-error';
import { Skeleton } from '@/components/ui/skeleton';
import { Tabs } from '@/components/ui/tabs';
import { fetchPublicWebinars, type WebinarPublicCard } from '@/lib/api/webinars';
import { PublicWebinarShell, WebinarCard } from './webinar-ui';

type View = 'upcoming' | 'past';

/** Public /webinars: Upcoming and Previous webinars (no attendee data is ever shown). */
export function WebinarsDirectory() {
  const [view, setView] = useState<View>('upcoming');
  const [cards, setCards] = useState<Record<View, WebinarPublicCard[] | null>>({ upcoming: null, past: null });
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    if (new URLSearchParams(window.location.search).get('view') === 'past') setView('past');
  }, []);

  useEffect(() => {
    if (cards[view]) return;
    let cancelled = false;
    setError(null);
    fetchPublicWebinars(view)
      .then((items) => {
        if (!cancelled) setCards((current) => ({ ...current, [view]: items }));
      })
      .catch(() => {
        if (!cancelled) setError('We could not load the webinars. Please check your connection and reload the page.');
      });
    return () => {
      cancelled = true;
    };
  }, [view, cards]);

  const items = cards[view];
  return (
    <PublicWebinarShell>
      <div className="mb-6 max-w-3xl">
        <p className="text-xs font-bold uppercase tracking-[0.14em] text-primary">Free live sessions</p>
        <h1 className="mt-1 text-3xl font-bold leading-tight text-navy sm:text-4xl">OET Webinars</h1>
        <p className="mt-2 text-base leading-7 text-muted">
          Join Dr Hesham live on Zoom for practical OET sessions. Register in under a minute and we will email your personal joining link.
        </p>
      </div>
      <Tabs
        ariaLabel="Webinar views"
        tabs={[
          { id: 'upcoming', label: 'Upcoming webinars', count: cards.upcoming?.length },
          { id: 'past', label: 'Previous webinars', count: cards.past?.length },
        ]}
        activeTab={view}
        onChange={(id) => setView(id as View)}
        className="mb-6"
      />
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {!items && !error ? (
        <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
          {[0, 1, 2].map((key) => <Skeleton key={key} className="h-80 w-full" />)}
        </div>
      ) : null}
      {items && items.length === 0 ? (
        <EmptyState
          icon={<Presentation className="h-8 w-8" aria-hidden="true" />}
          title={view === 'upcoming' ? 'No upcoming webinars right now' : 'No previous webinars yet'}
          description={view === 'upcoming' ? 'New webinars are announced here first. Please check back soon.' : 'Past webinars will be listed here.'}
          action={view === 'upcoming' ? { label: 'See previous webinars', onClick: () => setView('past') } : undefined}
        />
      ) : null}
      {items && items.length > 0 ? (
        <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
          {items.map((card) => <WebinarCard key={card.slug} card={card} href={`/webinars/${card.slug}`} />)}
        </div>
      ) : null}
    </PublicWebinarShell>
  );
}
