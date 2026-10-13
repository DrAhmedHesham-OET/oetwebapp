'use client';

import { useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { CalendarClock, ClipboardList, ListChecks, Sparkles, TriangleAlert } from 'lucide-react';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { EmptyState } from '@/components/ui/empty-error';
import {
  ExpertRouteFreshnessBadge,
  ExpertRouteHero,
  ExpertRouteSectionHeader,
  ExpertRouteWorkspace,
} from '@/components/domain/expert-route-surface';
import { LearnerSurfaceCard } from '@/components/domain/learner-surface';
import { fetchTutorCompanionSessions, isApiError } from '@/lib/api';
import { analytics } from '@/lib/analytics';
import type { LearnerSurfaceAccent } from '@/lib/learner-surface';
import type { TutorCompanionSessionItem, TutorCompanionSessionsResponse } from '@/lib/types/expert';

type AsyncStatus = 'loading' | 'error' | 'success' | 'empty';

type StateFilter = {
  id: string;
  label: string;
  hint: string;
  /** Empty means the endpoint's default (live states, soonest-first). */
  state?: string;
};

const STATE_FILTERS: StateFilter[] = [
  { id: 'live', label: 'Live & upcoming', hint: 'booked, confirmed, in progress — soonest first', state: '' },
  { id: 'completed', label: 'Completed', hint: 'finished sessions — most recent first', state: 'completed' },
  { id: 'cancelled', label: 'Cancelled / no-show', hint: 'cancelled or missed sessions', state: 'cancelled,no_show' },
];

const STATE_ACCENTS: Record<string, LearnerSurfaceAccent> = {
  booked: 'blue',
  confirmed: 'primary',
  in_progress: 'emerald',
  completed: 'navy',
  cancelled: 'slate',
  no_show: 'amber',
};

function stateLabel(state: string): string {
  return state.replace(/_/g, ' ');
}

function formatSessionTime(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  return date.toLocaleString(undefined, { dateStyle: 'medium', timeStyle: 'short' });
}

export default function TutorSessionsIndexPage() {
  const [filter, setFilter] = useState<StateFilter>(STATE_FILTERS[0]);
  const [data, setData] = useState<TutorCompanionSessionsResponse | null>(null);
  const [status, setStatus] = useState<AsyncStatus>('loading');
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [reloadToken, setReloadToken] = useState(0);

  useEffect(() => {
    let cancelled = false;
    (async () => {
      try {
        setStatus('loading');
        setErrorMessage(null);
        const response = await fetchTutorCompanionSessions({
          state: filter.state || undefined,
          take: 100,
        });
        if (cancelled) return;
        setData(response);
        setStatus(response.items.length === 0 ? 'empty' : 'success');
        analytics.track('expert_tutor_sessions_viewed', {
          filter: filter.id,
          scope: response.scope,
          count: response.items.length,
        });
      } catch (error) {
        if (!cancelled) {
          setErrorMessage(isApiError(error) ? error.userMessage : 'Unable to load tutor sessions right now.');
          setStatus('error');
        }
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [filter, reloadToken]);

  const liveCount = useMemo(
    () => data?.items.filter((item) => item.state === 'booked' || item.state === 'confirmed' || item.state === 'in_progress').length ?? 0,
    [data],
  );
  const notesReadyCount = useMemo(
    () => data?.items.filter((item) => item.hasLearnerNotes).length ?? 0,
    [data],
  );

  return (
    <ExpertRouteWorkspace role="main" aria-label="Tutor sessions">
      <AsyncStateWrapper
        status={status === 'empty' ? 'success' : status}
        onRetry={() => setReloadToken((current) => current + 1)}
        errorMessage={errorMessage ?? undefined}
        emptyContent={
          <EmptyState
            icon={<CalendarClock className="h-12 w-12 text-muted" />}
            title={`No ${filter.label.toLowerCase()} sessions`}
            description="If you expected sessions here, try another state filter. Admins see every session; tutors see the sessions assigned to them."
          />
        }
      >
        <div className="space-y-6">
          <ExpertRouteHero
            eyebrow="Companion Tutor Worklist"
            icon={Sparkles}
            accent="primary"
            title="Sessions"
            description="Open a session to read the pre-session brief: weak sub-tests, recommended focus, recent scores, plan adherence, and open handoffs. All evidence is read-only."
            highlights={[
              { icon: ListChecks, label: 'Sessions in view', value: String(data?.items.length ?? 0) },
              { icon: CalendarClock, label: 'Live states', value: String(liveCount) },
              { icon: ClipboardList, label: 'Learner notes ready', value: String(notesReadyCount) },
            ]}
            aside={data ? <ExpertRouteFreshnessBadge value={data.generatedAt} /> : undefined}
          />

          <section className="space-y-4">
            <ExpertRouteSectionHeader
              eyebrow="Session Filters"
              title="Choose the session state"
              description="Live states come soonest-first; history reads most-recent-first."
            />
            <Card>
              <CardContent className="space-y-4 p-5">
                <div className="flex flex-wrap gap-2" role="group" aria-label="Filter sessions by state">
                  {STATE_FILTERS.map((option) => (
                    <Button
                      key={option.id}
                      variant={option.id === filter.id ? 'primary' : 'outline'}
                      size="sm"
                      aria-pressed={option.id === filter.id}
                      onClick={() => setFilter(option)}
                    >
                      {option.label}
                    </Button>
                  ))}
                </div>
                <div className="flex flex-wrap items-center justify-between gap-3 text-xs text-muted">
                  <span>{filter.hint}</span>
                  <span>
                    {data
                      ? `Scope: ${data.scope === 'all' ? 'all sessions (admin)' : 'assigned to you'} · ${data.items.length} session${data.items.length === 1 ? '' : 's'}${data.truncated ? ' (more exist — narrow the state filter)' : ''}`
                      : 'Loading session scope.'}
                  </span>
                </div>
                {data?.truncated ? (
                  <p className="flex items-center gap-2 text-xs text-amber-600">
                    <TriangleAlert className="h-4 w-4" aria-hidden="true" />
                    Showing the first 100 sessions for this filter. Use a state filter to see the rest.
                  </p>
                ) : null}
              </CardContent>
            </Card>
          </section>

          <section className="space-y-4">
            <ExpertRouteSectionHeader
              eyebrow="Session List"
              title="Open a session brief"
              description="Each card links to the pre-session brief built from the shared companion evidence projection."
            />

            <div className="grid grid-cols-1 gap-4 xl:grid-cols-2">
              {data?.items.map((item) => (
                <SessionCard key={item.sessionId} item={item} />
              ))}
            </div>
          </section>
        </div>
      </AsyncStateWrapper>
    </ExpertRouteWorkspace>
  );
}

function SessionCard({ item }: { item: TutorCompanionSessionItem }) {
  const accent = STATE_ACCENTS[item.state] ?? 'primary';
  return (
    <LearnerSurfaceCard
      card={{
        kind: 'navigation',
        sourceType: 'frontend_navigation',
        eyebrow: stateLabel(item.state),
        title: item.learnerName ?? `Learner ${item.learnerUserId.slice(0, 8)}`,
        description: `${item.subtestFocus ? `${item.subtestFocus.replace(/_/g, ' ')} focus · ` : ''}${item.durationMinutes} min · ${formatSessionTime(item.scheduledAt)}`,
        accent,
        metaItems: [
          { label: item.professionId ? item.professionId.replace(/_/g, ' ') : 'Profession not set' },
          { label: item.examDate ? `Exam ${new Date(item.examDate).toLocaleDateString()}` : 'Exam date not set' },
          { label: item.hasLearnerNotes ? 'Learner notes ready' : 'No learner notes yet' },
          { label: item.hasTutorNote ? 'Tutor note saved' : 'No tutor note yet' },
          ...(item.expertName ? [{ label: `Tutor ${item.expertName}` }] : []),
        ],
        statusLabel: item.durationMinutes > 0 ? `${item.durationMinutes} min` : undefined,
        primaryAction: {
          label: 'Open Brief',
          href: `/expert/sessions/${encodeURIComponent(item.sessionId)}`,
        },
        secondaryAction: {
          label: 'Learner Profile',
          href: `/expert/learners/${encodeURIComponent(item.learnerUserId)}`,
        },
      }}
    />
  );
}
