'use client';

import Image from 'next/image';
import Link from 'next/link';
import { CalendarClock, Clock, Presentation, User } from 'lucide-react';
import { useEffect, useState, type ReactNode } from 'react';
import { useAuth } from '@/contexts/auth-context';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { MarkdownContent } from '@/components/ui/markdown-content';
import {
  webinarImageSrc,
  type MyWebinarRegistration,
  type WebinarPublicCard,
  type WebinarRegistrationState,
} from '@/lib/api/webinars';

type BadgeVariant = 'default' | 'success' | 'warning' | 'danger' | 'info' | 'muted';

const STATE_LABELS: Record<WebinarRegistrationState, { label: string; variant: BadgeVariant }> = {
  open: { label: 'Registration open', variant: 'success' },
  not_open_yet: { label: 'Registration opens soon', variant: 'info' },
  closed: { label: 'Registration closed', variant: 'muted' },
  sold_out: { label: 'Fully booked', variant: 'warning' },
  live: { label: 'Live now', variant: 'danger' },
  completed: { label: 'Completed', variant: 'muted' },
  cancelled: { label: 'Cancelled', variant: 'danger' },
  unavailable: { label: 'Not available', variant: 'muted' },
};

export function WebinarStateBadge({ state }: { state: WebinarRegistrationState }) {
  const config = STATE_LABELS[state] ?? STATE_LABELS.unavailable;
  return <Badge variant={config.variant}>{config.label}</Badge>;
}

const REGISTRATION_LABELS: Record<string, { label: string; variant: BadgeVariant }> = {
  confirmed: { label: 'Registered', variant: 'success' },
  pending_approval: { label: 'Pending approval', variant: 'warning' },
  provisioning: { label: 'Invitation being prepared', variant: 'info' },
  failed: { label: 'Registration problem', variant: 'danger' },
  cancelled: { label: 'Registration cancelled', variant: 'muted' },
};

const ATTENDANCE_LABELS: Record<string, { label: string; variant: BadgeVariant }> = {
  attended: { label: 'Attended', variant: 'success' },
  not_attended: { label: 'Not attended', variant: 'muted' },
  unverified: { label: 'Attendance unverified', variant: 'warning' },
};

export function MyRegistrationBadges({ registration }: { registration: MyWebinarRegistration }) {
  const status = REGISTRATION_LABELS[registration.status] ?? { label: registration.status, variant: 'default' as const };
  const attendance = registration.attendanceStatus ? ATTENDANCE_LABELS[registration.attendanceStatus] : null;
  return (
    <span className="inline-flex flex-wrap gap-1.5">
      <Badge variant={status.variant}>{status.label}</Badge>
      {attendance ? <Badge variant={attendance.variant}>{attendance.label}</Badge> : null}
    </span>
  );
}

/** The start in the viewer's own time zone (browser), next to the event's explicit time zone. */
export function ViewerLocalTime({ iso, eventZone }: { iso: string; eventZone: string }) {
  // Computed after mount: the server cannot know the viewer's zone, and rendering it there would not match the browser.
  const [text, setText] = useState<string | null>(null);
  useEffect(() => {
    try {
      const viewerZone = Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
      if (viewerZone === eventZone) {
        setText(null);
        return;
      }

      setText(new Intl.DateTimeFormat('en-GB', {
        weekday: 'short',
        day: 'numeric',
        month: 'short',
        hour: '2-digit',
        minute: '2-digit',
        timeZone: viewerZone,
        timeZoneName: 'short',
      }).format(new Date(iso)));
    } catch {
      setText(null);
    }
  }, [iso, eventZone]);

  if (!text) return null;
  return <span className="text-xs text-muted">Your time: {text}</span>;
}

export function WebinarMarkup({ markup, className }: { markup: string | null | undefined; className?: string }) {
  if (!markup || !markup.trim()) return null;
  return <MarkdownContent markdown={markup} className={className} />;
}

export function formatMinutes(minutes: number): string {
  if (minutes < 60) return `${minutes} minutes`;
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  const hourText = hours === 1 ? '1 hour' : `${hours} hours`;
  return rest === 0 ? hourText : `${hourText} ${rest} min`;
}

export function WebinarCard({ card, href, registration, action }: {
  card: WebinarPublicCard;
  href: string;
  registration?: MyWebinarRegistration | null;
  action?: ReactNode;
}) {
  const poster = webinarImageSrc(card.posterUrl);
  const cta = card.registrationState === 'open' ? 'Register' : 'Details';
  return (
    <article className="flex h-full flex-col overflow-hidden rounded-2xl border border-border bg-surface shadow-sm">
      {poster ? (
        // Posters are admin-uploaded through the same-origin API proxy; next/image would need the API host configured.
        // eslint-disable-next-line @next/next/no-img-element
        <img src={poster} alt={card.posterAltText ?? ''} className="aspect-[16/9] w-full object-cover" loading="lazy" />
      ) : (
        <div className="flex aspect-[16/9] w-full items-center justify-center bg-lavender/40" aria-hidden="true">
          <Presentation className="h-10 w-10 text-primary" />
        </div>
      )}
      <div className="flex flex-1 flex-col gap-3 p-4 sm:p-5">
        <div className="flex flex-wrap items-center gap-1.5">
          {card.isFeatured ? <Badge variant="violet">Featured</Badge> : null}
          <WebinarStateBadge state={card.registrationState} />
          {registration ? <MyRegistrationBadges registration={registration} /> : null}
        </div>
        <div>
          <h3 className="text-lg font-bold leading-snug text-navy">
            <Link href={href} className="hover:underline focus-visible:underline">{card.title}</Link>
          </h3>
          {card.subtitle ? <p className="mt-1 text-sm text-muted">{card.subtitle}</p> : null}
        </div>
        <ul className="space-y-1.5 text-sm text-navy">
          <li className="flex items-start gap-2">
            <User className="mt-0.5 h-4 w-4 shrink-0 text-muted" aria-hidden="true" />
            <span>{card.presenterName}{card.presenterTitle ? `, ${card.presenterTitle}` : ''}</span>
          </li>
          <li className="flex items-start gap-2">
            <CalendarClock className="mt-0.5 h-4 w-4 shrink-0 text-muted" aria-hidden="true" />
            <span className="flex flex-col">
              <span>{card.localStartText}</span>
              <ViewerLocalTime iso={card.startsAt} eventZone={card.timeZoneId} />
            </span>
          </li>
          <li className="flex items-start gap-2">
            <Clock className="mt-0.5 h-4 w-4 shrink-0 text-muted" aria-hidden="true" />
            <span>{formatMinutes(card.durationMinutes)}</span>
          </li>
        </ul>
        {card.summary ? <p className="text-sm leading-6 text-muted">{card.summary}</p> : null}
        <div className="mt-auto flex flex-wrap gap-2 pt-1">
          {action}
          <Button asChild variant={card.registrationState === 'open' && !registration ? 'primary' : 'outline'} size="sm">
            <Link href={href}>{registration ? 'Details' : card.hasReplay ? 'Replay & resources' : cta}</Link>
          </Button>
        </div>
      </div>
    </article>
  );
}

/** Header and frame of the public webinar pages (works signed in or out, desktop and mobile). */
export function PublicWebinarShell({ children }: { children: ReactNode }) {
  const { isAuthenticated } = useAuth();
  return (
    <div className="min-h-[var(--app-viewport-height,100dvh)] bg-background-light text-navy">
      <header className="safe-area-inset-top sticky top-0 z-10 border-b border-border bg-surface/90 backdrop-blur">
        <div className="mx-auto flex max-w-[1200px] items-center justify-between gap-2 ps-[max(1rem,var(--safe-area-inset-left))] pe-[max(1rem,var(--safe-area-inset-right))] py-2 sm:gap-3 sm:px-6 sm:py-3">
          <a href="https://oetwithdrhesham.co.uk/" className="flex shrink-0 items-center" aria-label="OET with Dr. Ahmed Hesham website">
            <Image
              src="/brand/oet-with-dr-hesham-logo.png"
              alt="OET with Dr. Ahmed Hesham"
              width={1200}
              height={600}
              unoptimized
              priority
              className="h-10 w-auto object-contain sm:h-12"
            />
          </a>
          <nav aria-label="Webinars" className="flex items-center gap-1.5 sm:gap-2">
            <Button asChild variant="ghost" size="sm" className="whitespace-nowrap text-sm font-semibold">
              <Link href="/webinars">Webinars</Link>
            </Button>
            {isAuthenticated ? (
              <Button asChild size="sm" className="whitespace-nowrap text-sm font-semibold">
                <Link href="/my-webinars">My webinars</Link>
              </Button>
            ) : (
              <Button asChild size="sm" className="whitespace-nowrap text-sm font-semibold">
                <Link href="/sign-in?next=%2Fmy-webinars">Log in</Link>
              </Button>
            )}
          </nav>
        </div>
      </header>
      <main className="mx-auto max-w-[1200px] ps-[max(1rem,var(--safe-area-inset-left))] pe-[max(1rem,var(--safe-area-inset-right))] pb-[calc(2rem+var(--safe-area-inset-bottom))] pt-6 sm:px-6 lg:pb-12 lg:pt-10">
        {children}
      </main>
      <footer className="border-t border-border bg-surface">
        <div className="mx-auto flex max-w-[1200px] flex-wrap items-center justify-between gap-3 px-4 py-6 text-sm text-muted sm:px-6">
          <span>OET with Dr. Ahmed Hesham</span>
          <span className="flex flex-wrap gap-4">
            <a className="hover:underline" href="https://oetwithdrhesham.co.uk/">Main website</a>
            <Link className="hover:underline" href="/privacy">Privacy</Link>
            <Link className="hover:underline" href="/terms">Terms</Link>
          </span>
        </div>
      </footer>
    </div>
  );
}
