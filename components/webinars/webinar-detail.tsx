'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import { ArrowLeft, CalendarClock, CalendarPlus, Clock, Globe2, Languages, PlayCircle, User, Users } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Skeleton } from '@/components/ui/skeleton';
import { isApiError } from '@/lib/api/client';
import { fetchPublicWebinar, webinarImageSrc, type WebinarPublicDetail } from '@/lib/api/webinars';
import { formatMinutes, PublicWebinarShell, ViewerLocalTime, WebinarMarkup, WebinarStateBadge } from './webinar-ui';
import { WebinarRegistrationForm } from './webinar-registration-form';

const JOIN_MESSAGES: Record<string, { variant: 'info' | 'warning' | 'error'; text: string }> = {
  ended: { variant: 'info', text: 'This webinar has ended, so the joining link no longer works.' },
  webinar_cancelled: { variant: 'error', text: 'This webinar has been cancelled, so the joining link no longer works.' },
  registration_cancelled: { variant: 'warning', text: 'This registration was cancelled. Register again below if registration is still open.' },
  pending: { variant: 'info', text: 'Your personal Zoom link is still being prepared. Please try the link in your email again in a few minutes.' },
  pending_approval: { variant: 'info', text: 'Your registration is pending approval. You will receive your joining link by email once it is approved.' },
  unavailable: { variant: 'warning', text: 'The joining link is not available right now. Please contact support.' },
  invalid: { variant: 'warning', text: 'That joining link is not valid. Please use the link in your latest email, or your account.' },
};

/** The event page body. Also used by Admin > Webinars > Preview (no working form). */
export function WebinarDetailView({ detail, joinReason }: { detail: WebinarPublicDetail; joinReason?: string | null }) {
  const { card } = detail;
  const poster = webinarImageSrc(card.posterUrl);
  const speaker = webinarImageSrc(detail.speakerPhotoUrl);
  const join = joinReason ? JOIN_MESSAGES[joinReason] : undefined;
  const opensText = card.registrationOpensAt
    ? new Intl.DateTimeFormat('en-GB', { dateStyle: 'full', timeStyle: 'short', timeZone: card.timeZoneId }).format(new Date(card.registrationOpensAt))
    : null;

  return (
    <div className="space-y-6">
      {detail.isPreview ? (
        <InlineAlert variant="warning" title="Preview">This is how the public page looks. The registration form is shown for layout only and does not submit.</InlineAlert>
      ) : null}
      {join ? <InlineAlert variant={join.variant}>{join.text}</InlineAlert> : null}

      <div className="grid gap-6 lg:grid-cols-[minmax(0,1fr)_380px] lg:items-start">
        <div className="space-y-6">
          <section className="overflow-hidden rounded-2xl border border-border bg-surface shadow-sm">
            {poster ? (
              // eslint-disable-next-line @next/next/no-img-element
              <img src={poster} alt={card.posterAltText ?? ''} className="max-h-[420px] w-full object-cover" />
            ) : null}
            <div className="space-y-4 p-5 sm:p-6">
              <div className="flex flex-wrap items-center gap-1.5">
                {card.isFeatured ? <Badge variant="violet">Featured</Badge> : null}
                <WebinarStateBadge state={card.registrationState} />
              </div>
              <div>
                <h1 className="text-2xl font-bold leading-tight text-navy sm:text-3xl">{card.title}</h1>
                {card.subtitle ? <p className="mt-2 text-base text-muted">{card.subtitle}</p> : null}
              </div>
              <dl className="grid gap-3 text-sm text-navy sm:grid-cols-2">
                <div className="flex items-start gap-2">
                  <CalendarClock className="mt-0.5 h-4 w-4 shrink-0 text-muted" aria-hidden="true" />
                  <div>
                    <dt className="sr-only">When</dt>
                    <dd className="font-semibold">{card.localStartText}</dd>
                    <dd><ViewerLocalTime iso={card.startsAt} eventZone={card.timeZoneId} /></dd>
                    {detail.conversions.map((text) => <dd key={text} className="text-xs text-muted">= {text}</dd>)}
                  </div>
                </div>
                <div className="flex items-start gap-2">
                  <Clock className="mt-0.5 h-4 w-4 shrink-0 text-muted" aria-hidden="true" />
                  <div><dt className="sr-only">Duration</dt><dd>{formatMinutes(card.durationMinutes)}</dd></div>
                </div>
                <div className="flex items-start gap-2">
                  <User className="mt-0.5 h-4 w-4 shrink-0 text-muted" aria-hidden="true" />
                  <div><dt className="sr-only">Presenter</dt><dd>{card.presenterName}{card.presenterTitle ? `, ${card.presenterTitle}` : ''}</dd></div>
                </div>
                <div className="flex items-start gap-2">
                  <Languages className="mt-0.5 h-4 w-4 shrink-0 text-muted" aria-hidden="true" />
                  <div><dt className="sr-only">Language</dt><dd>{detail.language} · Online on Zoom</dd></div>
                </div>
                {detail.audience || detail.professions.length > 0 ? (
                  <div className="flex items-start gap-2 sm:col-span-2">
                    <Users className="mt-0.5 h-4 w-4 shrink-0 text-muted" aria-hidden="true" />
                    <div>
                      <dt className="sr-only">Who it is for</dt>
                      {detail.audience ? <dd>{detail.audience}</dd> : null}
                      {detail.professions.length > 0 ? <dd className="text-muted">{detail.professions.join(' · ')}</dd> : null}
                    </div>
                  </div>
                ) : null}
              </dl>
              <div className="flex flex-wrap gap-2">
                <Button asChild variant="outline" size="sm">
                  <a href={detail.calendarUrl}><CalendarPlus className="me-1.5 h-4 w-4" aria-hidden="true" />Add to calendar</a>
                </Button>
              </div>
            </div>
          </section>

          {detail.recordingUrl || detail.resourcesMarkup ? (
            <section className="rounded-2xl border border-border bg-surface p-5 shadow-sm sm:p-6" aria-labelledby="webinar-replay">
              <h2 id="webinar-replay" className="text-lg font-bold text-navy">Replay and resources</h2>
              {detail.recordingUrl ? (
                <Button asChild className="mt-3" size="sm">
                  <a href={detail.recordingUrl} target="_blank" rel="noopener noreferrer"><PlayCircle className="me-1.5 h-4 w-4" aria-hidden="true" />Watch the recording</a>
                </Button>
              ) : null}
              <WebinarMarkup markup={detail.resourcesMarkup} className="mt-3" />
            </section>
          ) : null}

          {detail.descriptionMarkup ? (
            <section className="rounded-2xl border border-border bg-surface p-5 shadow-sm sm:p-6" aria-labelledby="webinar-about">
              <h2 id="webinar-about" className="text-lg font-bold text-navy">About this webinar</h2>
              <WebinarMarkup markup={detail.descriptionMarkup} className="mt-3" />
            </section>
          ) : null}

          {detail.agendaMarkup ? (
            <section className="rounded-2xl border border-border bg-surface p-5 shadow-sm sm:p-6" aria-labelledby="webinar-agenda">
              <h2 id="webinar-agenda" className="text-lg font-bold text-navy">Agenda</h2>
              <WebinarMarkup markup={detail.agendaMarkup} className="mt-3" />
            </section>
          ) : null}

          <section className="rounded-2xl border border-border bg-surface p-5 shadow-sm sm:p-6" aria-labelledby="webinar-speaker">
            <h2 id="webinar-speaker" className="text-lg font-bold text-navy">Your presenter</h2>
            <div className="mt-3 flex items-start gap-4">
              {speaker ? (
                // eslint-disable-next-line @next/next/no-img-element
                <img src={speaker} alt={card.presenterName} className="h-20 w-20 shrink-0 rounded-full object-cover" />
              ) : null}
              <div>
                <p className="font-semibold text-navy">{card.presenterName}</p>
                {card.presenterTitle ? <p className="text-sm text-muted">{card.presenterTitle}</p> : null}
                {detail.presenterBio ? <p className="mt-2 text-sm leading-6 text-navy">{detail.presenterBio}</p> : null}
              </div>
            </div>
          </section>
        </div>

        <aside className="rounded-2xl border border-border bg-surface p-5 shadow-sm sm:p-6 lg:sticky lg:top-24" aria-labelledby="webinar-register">
          <h2 id="webinar-register" className="text-lg font-bold text-navy">
            {card.registrationState === 'open' ? 'Register free' : 'Registration'}
          </h2>
          <div className="mt-4">
            {card.registrationState === 'open' && detail.form ? (
              detail.isPreview ? (
                <div inert className="pointer-events-none opacity-70" aria-hidden="true">
                  <WebinarRegistrationForm slug={card.slug} form={detail.form} calendarUrl={detail.calendarUrl} title={card.title} />
                </div>
              ) : (
                <WebinarRegistrationForm slug={card.slug} form={detail.form} calendarUrl={detail.calendarUrl} title={card.title} />
              )
            ) : (
              <ClosedState detail={detail} opensText={opensText} />
            )}
          </div>
          <p className="mt-4 flex items-start gap-2 text-xs text-muted">
            <Globe2 className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden="true" />
            <span>Questions? Email <a className="font-semibold text-primary underline" href={`mailto:${detail.supportEmail}`}>{detail.supportEmail}</a>.</span>
          </p>
        </aside>
      </div>
    </div>
  );
}

function ClosedState({ detail, opensText }: { detail: WebinarPublicDetail; opensText: string | null }) {
  const { card } = detail;
  switch (card.registrationState) {
    case 'not_open_yet':
      return <InlineAlert variant="info" live="polite">Registration opens {opensText ? `on ${opensText}` : 'soon'}. Please come back then.</InlineAlert>;
    case 'sold_out':
      return <InlineAlert variant="warning" live="polite">This webinar is fully booked. Keep an eye on our upcoming webinars.</InlineAlert>;
    case 'live':
      return (
        <InlineAlert variant="info" live="polite">
          This webinar is under way. Registered? Join with the personal link in your confirmation email, or from <Link className="font-semibold underline" href="/my-webinars">My webinars</Link>.
        </InlineAlert>
      );
    case 'completed':
      return (
        <InlineAlert variant="info" live="polite">
          This webinar has taken place.{card.hasReplay ? ' The replay and resources are on this page.' : ''} See our <Link className="font-semibold underline" href="/webinars">upcoming webinars</Link>.
        </InlineAlert>
      );
    case 'cancelled':
      return <InlineAlert variant="error" live="polite">This webinar has been cancelled. Registered attendees have been informed by email.</InlineAlert>;
    case 'closed':
      return <InlineAlert variant="info" live="polite">Registration for this webinar is closed.</InlineAlert>;
    default:
      return <InlineAlert variant="info" live="polite">Registration is not available for this webinar.</InlineAlert>;
  }
}

/** Public event page: loads the event, shows the right state and the registration form. */
export function WebinarDetailPage({ slug }: { slug: string }) {
  const [detail, setDetail] = useState<WebinarPublicDetail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [joinReason, setJoinReason] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    setJoinReason(new URLSearchParams(window.location.search).get('join'));
    fetchPublicWebinar(slug)
      .then((value) => {
        if (cancelled) return;
        setDetail(value);
        document.title = `${value.card.title} | Webinars | OET with Dr Hesham`;
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        setError(isApiError(err) && err.status === 404 ? 'not_found' : 'failed');
      });
    return () => {
      cancelled = true;
    };
  }, [slug]);

  return (
    <PublicWebinarShell>
      <Link href="/webinars" className="mb-4 inline-flex items-center gap-1.5 text-sm font-semibold text-primary hover:underline">
        <ArrowLeft className="h-4 w-4" aria-hidden="true" />All webinars
      </Link>
      {error === 'not_found' ? (
        <InlineAlert variant="warning" title="Webinar not found">This webinar is not available. It may have been removed. See all <Link className="underline" href="/webinars">webinars</Link>.</InlineAlert>
      ) : error ? (
        <InlineAlert variant="error" title="Could not load this webinar">Please check your connection and reload the page.</InlineAlert>
      ) : !detail ? (
        <div className="grid gap-6 lg:grid-cols-[minmax(0,1fr)_380px]">
          <Skeleton className="h-96 w-full" />
          <Skeleton className="h-96 w-full" />
        </div>
      ) : (
        <WebinarDetailView detail={detail} joinReason={joinReason} />
      )}
    </PublicWebinarShell>
  );
}
