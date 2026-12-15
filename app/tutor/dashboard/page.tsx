'use client';

import Link from 'next/link';
import { useEffect, useMemo, useState } from 'react';
import { CalendarClock, CalendarPlus, LayoutDashboard, Users, Video, DollarSign } from 'lucide-react';

import { TutorRouteHero, TutorRouteSectionHeader, TutorRouteWorkspace } from '@/components/domain/tutor-route-surface';
import { buttonClassName } from '@/components/ui/button';
import { ErrorState } from '@/components/ui/empty-error';
import { Skeleton } from '@/components/ui/skeleton';
import { DashboardCards } from '@/components/tutor/DashboardCards';
import {
  fetchTutorClasses,
  fetchTutorEarnings,
  type LiveClassListItem,
  type LiveClassSessionSummary,
  type TutorEarnings,
} from '@/lib/api';

type SessionRow = { classItem: LiveClassListItem; session: LiveClassSessionSummary };

function sessions(items: LiveClassListItem[]): SessionRow[] {
  return items
    .flatMap((classItem) => classItem.sessions.map((session) => ({ classItem, session })))
    .sort((a, b) => new Date(a.session.scheduledStartAt).getTime() - new Date(b.session.scheduledStartAt).getTime());
}

function hoursUntil(target: string): number {
  const ms = new Date(target).getTime() - Date.now();
  return Math.max(0, Math.round(ms / (60 * 60 * 1000)));
}

function withinThisWeek(date: string): boolean {
  const start = new Date();
  start.setHours(0, 0, 0, 0);
  const end = new Date(start);
  end.setDate(end.getDate() + 7);
  const t = new Date(date).getTime();
  return t >= start.getTime() && t < end.getTime();
}

export default function TutorDashboardPage() {
  const [classes, setClasses] = useState<LiveClassListItem[]>([]);
  const [earnings, setEarnings] = useState<TutorEarnings | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [reloadKey, setReloadKey] = useState(0);
  const [now, setNow] = useState(() => Date.now());

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 60_000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    let cancelled = false;
    // No setState in this body (react-hooks/set-state-in-effect): `loading` starts true and
    // `retry` resets it in the click handler before bumping `reloadKey`.
    Promise.all([
      fetchTutorClasses().catch((err: unknown) => {
        throw err instanceof Error ? err : new Error('Could not load classes.');
      }),
      // A failed earnings request leaves `earnings` null, so the card says "Not available", never $0.
      fetchTutorEarnings().catch(() => null),
    ])
      .then(([list, e]) => {
        if (cancelled) return;
        setClasses(list);
        setEarnings(e);
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Could not load tutor dashboard.');
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, [reloadKey]);

  const retry = () => {
    setError(null);
    setLoading(true);
    setReloadKey((key) => key + 1);
  };

  const allSessions = useMemo(() => sessions(classes), [classes]);
  const nextSession = useMemo(
    () => allSessions.find(({ session }) => new Date(session.scheduledStartAt).getTime() > now && session.status !== 'Cancelled'),
    [allSessions, now],
  );
  const upcomingSessions = useMemo(
    () => allSessions.filter(({ session }) => {
      const startsAt = new Date(session.scheduledStartAt).getTime();
      return startsAt > now && startsAt < now + 7 * 24 * 60 * 60 * 1000;
    }),
    [allSessions, now],
  );

  const weekScheduled = allSessions.filter(({ session }) => withinThisWeek(session.scheduledStartAt) && session.status !== 'Cancelled').length;
  const weekEnrollments = allSessions
    .filter(({ session }) => withinThisWeek(session.scheduledStartAt))
    .reduce((total, { session }) => total + session.enrolledCount, 0);

  const totalNet = typeof earnings?.netUsd === 'number' ? earnings.netUsd : null;

  return (
    <TutorRouteWorkspace>
      <TutorRouteHero
        title="Tutor Dashboard"
        description="Your upcoming classes, this week’s schedule, and quick links into the rest of the tutor console."
        icon={LayoutDashboard}
      />

      {error ? (
        <ErrorState title="Dashboard could not be loaded" message={error} onRetry={retry} />
      ) : loading ? (
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <Skeleton className="h-28 rounded-2xl" />
          <Skeleton className="h-28 rounded-2xl" />
          <Skeleton className="h-28 rounded-2xl" />
          <Skeleton className="h-28 rounded-2xl" />
        </div>
      ) : (
        <DashboardCards
          nextSessionTitle={nextSession?.classItem.title ?? null}
          nextSessionStartsAt={nextSession?.session.scheduledStartAt ?? null}
          hoursToNext={nextSession ? hoursUntil(nextSession.session.scheduledStartAt) : null}
          weekClasses={weekScheduled}
          weekEnrollments={weekEnrollments}
          netUsd={totalNet}
        />
      )}

      <section className="space-y-4">
        <TutorRouteSectionHeader
          title="Quick actions"
          description="Schedule a new class, manage existing sessions, update availability, or review earnings."
        />
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <Link
            href="/tutor/classes/new"
            className={buttonClassName({ variant: 'primary' }) + ' justify-start gap-3'}
          >
            <CalendarPlus className="h-4 w-4" />
            Schedule class
          </Link>
          <Link
            href="/tutor/classes"
            className={buttonClassName({ variant: 'secondary' }) + ' justify-start gap-3'}
          >
            <Video className="h-4 w-4" />
            Manage classes
          </Link>
          <Link
            href="/tutor/availability"
            className={buttonClassName({ variant: 'outline' }) + ' justify-start gap-3'}
          >
            <CalendarClock className="h-4 w-4" />
            Set availability
          </Link>
          <Link
            href="/tutor/earnings"
            className={buttonClassName({ variant: 'outline' }) + ' justify-start gap-3'}
          >
            <DollarSign className="h-4 w-4" />
            View earnings
          </Link>
        </div>
      </section>

      {error ? null : (
      <section className="space-y-4">
        <TutorRouteSectionHeader
          eyebrow="This week"
          title="Upcoming sessions"
          description="Sessions scheduled in the next 7 days. Select a session to manage its class."
          icon={Video}
        />
        {loading ? (
          <div className="space-y-3">
            <Skeleton className="h-24 rounded-2xl" />
            <Skeleton className="h-24 rounded-2xl" />
          </div>
        ) : upcomingSessions.length === 0 ? (
          <div className="rounded-2xl border border-dashed border-border bg-surface p-10 text-center">
            <Video className="mx-auto mb-3 h-8 w-8 text-muted" aria-hidden="true" />
            <p className="text-sm font-medium text-navy">
              {allSessions.length === 0 ? 'No classes scheduled yet.' : 'No sessions in the next 7 days.'}
            </p>
            <p className="mt-1 text-sm text-muted">
              {allSessions.length === 0 ? 'Create your first live class to start teaching.' : 'Schedule a class to add a session this week.'}
            </p>
            <Link
              href="/tutor/classes/new"
              className={buttonClassName({ variant: 'primary', size: 'sm' }) + ' mt-4 inline-flex'}
            >
              <CalendarPlus className="h-4 w-4" aria-hidden="true" /> Schedule class
            </Link>
          </div>
        ) : (
          <div className="space-y-3">
            {upcomingSessions
              .slice(0, 5)
              .map(({ classItem, session }) => (
                <Link
                  key={`${classItem.id}-${session.id}`}
                  href={`/tutor/classes/${classItem.id}`}
                  className="block rounded-2xl border border-border bg-surface p-4 shadow-sm transition-colors hover:border-border-hover"
                >
                  <div className="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
                    <div className="min-w-0">
                      <p className="truncate text-sm font-semibold text-navy">{classItem.title}</p>
                      <p className="mt-0.5 text-xs text-muted">
                        {new Intl.DateTimeFormat('en-AU', {
                          weekday: 'short',
                          day: 'numeric',
                          month: 'short',
                          hour: '2-digit',
                          minute: '2-digit',
                        }).format(new Date(session.scheduledStartAt))}
                      </p>
                    </div>
                    <span className="flex items-center gap-1.5 text-xs text-muted">
                      <Users className="h-4 w-4" />
                      {session.enrolledCount}/{session.capacity}
                    </span>
                  </div>
                </Link>
              ))}
          </div>
        )}
      </section>
      )}
    </TutorRouteWorkspace>
  );
}
