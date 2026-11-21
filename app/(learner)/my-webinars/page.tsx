'use client';

import { useEffect, useState } from 'react';
import { Presentation, Video } from 'lucide-react';
import { LearnerPageHero } from '@/components/domain/learner-surface';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { EmptyState } from '@/components/ui/empty-error';
import { Skeleton } from '@/components/ui/skeleton';
import { Tabs } from '@/components/ui/tabs';
import { WebinarCard } from '@/components/webinars/webinar-ui';
import { isApiError } from '@/lib/api/client';
import { fetchMyWebinarJoinUrl, fetchMyWebinars, type MyWebinarItem, type MyWebinars } from '@/lib/api/webinars';

type View = 'upcoming' | 'past' | 'registered';

function joinOpensText(iso: string) {
  return new Intl.DateTimeFormat('en-GB', { weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit', timeZoneName: 'short' })
    .format(new Date(iso));
}

/** Candidate area > Webinars: upcoming and past webinars, the candidate's own registrations, and the private Join button. */
export default function MyWebinarsPage() {
  const [data, setData] = useState<MyWebinars | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [view, setView] = useState<View>('upcoming');
  const [now, setNow] = useState(() => Date.now());
  const [joining, setJoining] = useState<string | null>(null);
  const [joinError, setJoinError] = useState<string | null>(null);

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 30_000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    let cancelled = false;
    fetchMyWebinars()
      .then((value) => {
        if (!cancelled) setData(value);
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(isApiError(err) ? err.userMessage || err.message : 'Could not load your webinars.');
      });
    return () => {
      cancelled = true;
    };
  }, []);

  async function join(registrationId: string) {
    setJoining(registrationId);
    setJoinError(null);
    try {
      const { url } = await fetchMyWebinarJoinUrl(registrationId);
      window.location.assign(url);
    } catch (err) {
      setJoinError(isApiError(err) ? err.userMessage || err.message : 'Could not open the joining link. Please use the link in your email.');
    } finally {
      setJoining(null);
    }
  }

  function action(item: MyWebinarItem) {
    const registration = item.registration;
    if (!registration || registration.status !== 'confirmed') return null;
    const opens = new Date(registration.joinOpensAt).getTime();
    const closes = new Date(registration.joinClosesAt).getTime();
    if (now >= opens && now <= closes && item.webinar.registrationState !== 'cancelled') {
      return (
        <Button size="sm" onClick={() => join(registration.id)} loading={joining === registration.id} disabled={joining !== null}>
          <Video className="me-1.5 h-4 w-4" aria-hidden="true" />Join on Zoom
        </Button>
      );
    }

    if (now < opens) {
      return <span className="self-center text-xs text-muted">Join opens {joinOpensText(registration.joinOpensAt)}</span>;
    }

    return null;
  }

  const items = data ? (view === 'upcoming' ? data.upcoming : view === 'past' ? data.past : data.registered) : null;
  return (
    <>
      <LearnerPageHero
        title="Webinars"
        description="Free live OET webinars with Dr Hesham. Register, join from here when it starts, and see your attendance afterwards."
        icon={Presentation}
      />

      {data && !data.emailVerified ? (
        <InlineAlert variant="info" className="mt-4">
          Verify your email address to see webinar registrations you made with it before signing in.
        </InlineAlert>
      ) : null}
      {error ? <InlineAlert variant="error" className="mt-4">{error}</InlineAlert> : null}
      {joinError ? <InlineAlert variant="warning" className="mt-4" dismissible onDismiss={() => setJoinError(null)}>{joinError}</InlineAlert> : null}

      <Tabs
        ariaLabel="Webinar views"
        className="mt-6 mb-5"
        tabs={[
          { id: 'upcoming', label: 'Upcoming', count: data?.upcoming.length },
          { id: 'past', label: 'Past', count: data?.past.length },
          { id: 'registered', label: 'My registrations', count: data?.registered.length },
        ]}
        activeTab={view}
        onChange={(id) => setView(id as View)}
      />

      {!data && !error ? (
        <div className="grid gap-5 sm:grid-cols-2 xl:grid-cols-3">
          {[0, 1, 2].map((key) => <Skeleton key={key} className="h-80 w-full" />)}
        </div>
      ) : null}

      {items && items.length === 0 ? (
        <EmptyState
          icon={<Presentation className="h-8 w-8" aria-hidden="true" />}
          title={view === 'registered' ? 'You have not registered for a webinar yet' : view === 'past' ? 'No past webinars yet' : 'No upcoming webinars right now'}
          description={view === 'registered' ? 'Browse the upcoming webinars and register in under a minute.' : 'New webinars are announced here first.'}
          action={view === 'registered' ? { label: 'See upcoming webinars', onClick: () => setView('upcoming') } : undefined}
        />
      ) : null}

      {items && items.length > 0 ? (
        <div className="grid gap-5 sm:grid-cols-2 xl:grid-cols-3">
          {items.map((item) => (
            <WebinarCard
              key={item.webinar.slug}
              card={item.webinar}
              href={`/webinars/${item.webinar.slug}`}
              registration={item.registration}
              action={action(item)}
            />
          ))}
        </div>
      ) : null}
    </>
  );
}
