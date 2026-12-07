'use client';

/**
 * Mock Examination Centre, mentor console (owner brief v1.0, 7 Dec 2026): Mock Speaking appointments, the mentor's own
 * availability and the Speaking assessments assigned to them. API: /v1/expert/mock-exams (MockExamEndpoints.MapExpert).
 */
import { useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { AlertTriangle, CalendarClock, CalendarX, CheckCircle2, ClipboardCheck, Clock, FileText, Globe2, Plus, Stethoscope, Trash2, Video } from 'lucide-react';
import { ExpertRouteHero, ExpertRouteSectionHeader } from '@/components/domain/expert-route-surface';
import { MockExamSpeakingCards } from '@/components/mock-exams/assessment-workspace';
import { InlineAlert } from '@/components/ui/alert';
import { Badge, type BadgeProps } from '@/components/ui/badge';
import { Button, buttonClassName } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Checkbox, Input, Select, Textarea } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { Skeleton } from '@/components/ui/skeleton';
import { TabPanel, Tabs } from '@/components/ui/tabs';
import { isApiError } from '@/lib/api/client';
import { OET_PROFESSIONS } from '@/lib/auth/oet-professions';
import {
  addMockExamAvailabilityOverride,
  addMockExamAvailabilityRule,
  confirmMockExamBookingCompleted,
  deleteMockExamAvailabilityOverride,
  deleteMockExamAvailabilityRule,
  fetchMockExamAssessments,
  fetchMockExamBookingMaterials,
  fetchMockExamMentorBookings,
  fetchMockExamMentorSelf,
  reportMockExamBookingProblem,
  setMockExamMentorProfessions,
  setMockExamMentorTimezone,
  type MockExamAssessmentQueueItem,
  type MockExamAvailability,
  type MockExamBookingStatus,
  type MockExamMentorBooking,
  type MockExamMentorSelf,
  type MockExamSpeakingCard,
} from '@/lib/api/mock-exams-expert';

const API_BASE = '/v1/expert/mock-exams';
const TABS = ['appointments', 'availability', 'assessments'] as const;
type TabId = (typeof TABS)[number];
const DAY_NAMES = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const MINUTE = 60_000;

const BOOKING_LABELS: Record<MockExamBookingStatus, string> = {
  confirmed: 'Confirmed',
  completed: 'Completed',
  no_show: 'No-show',
  incomplete: 'Incomplete',
  forfeited: 'Forfeited',
  cancelled_platform: 'Cancelled',
};
const BOOKING_VARIANTS: Record<MockExamBookingStatus, BadgeProps['variant']> = {
  confirmed: 'info',
  completed: 'success',
  no_show: 'danger',
  incomplete: 'warning',
  forfeited: 'danger',
  cancelled_platform: 'muted',
};
const ASSESSMENT_LABELS: Record<string, string> = { pending: 'Not started', draft: 'Draft', published: 'Published', cancelled: 'Cancelled' };
const ASSESSMENT_VARIANTS: Record<string, BadgeProps['variant']> = { pending: 'warning', draft: 'info', published: 'success', cancelled: 'muted' };

function errorText(error: unknown, fallback: string) {
  if (isApiError(error)) return error.userMessage || fallback;
  return error instanceof Error && error.message ? error.message : fallback;
}

/** Date and time in the mentor's own time zone (falls back to this device's zone if the browser does not know it). */
function formatInZone(iso: string | null | undefined, timeZone: string | undefined, options: Intl.DateTimeFormatOptions = { weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) {
  if (!iso) return '';
  const date = new Date(iso);
  try {
    return date.toLocaleString('en-GB', timeZone ? { ...options, timeZone } : options);
  } catch {
    return date.toLocaleString('en-GB', options);
  }
}

function formatDay(isoDate: string) {
  return new Date(`${isoDate}T00:00:00`).toLocaleDateString('en-GB', { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric' });
}

function formatMinutes(minutes: number) {
  return minutes < 60 ? `${minutes} min` : `${Math.floor(minutes / 60)} h ${minutes % 60} min`;
}

function firstName(name: string) {
  return name.trim().split(/\s+/)[0] || 'Candidate';
}

function professionLabel(code: string) {
  return OET_PROFESSIONS.find((p) => p.id === code)?.label ?? code;
}

export default function ExpertMockExamsPage() {
  const [tab, setTab] = useState<TabId>('appointments');
  const [mentor, setMentor] = useState<MockExamMentorSelf | null>(null);
  const [notMentor, setNotMentor] = useState(false);
  const [bookings, setBookings] = useState<MockExamMentorBooking[]>([]);
  const [assessments, setAssessments] = useState<MockExamAssessmentQueueItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [now, setNow] = useState(() => Date.now());

  const [materials, setMaterials] = useState<{ booking: MockExamMentorBooking; cards: MockExamSpeakingCard[] } | null>(null);
  const [problem, setProblem] = useState<{ booking: MockExamMentorBooking; kind: 'no_show' | 'incomplete'; note: string } | null>(null);

  const [tzDraft, setTzDraft] = useState('');
  const [professionsDraft, setProfessionsDraft] = useState<string[]>([]);
  const [ruleDraft, setRuleDraft] = useState({ dayOfWeek: 1, startTime: '09:00', endTime: '17:00', effectiveFrom: '', effectiveTo: '' });
  const [overrideDraft, setOverrideDraft] = useState({ date: '', type: 'blocked' as 'blocked' | 'extra', startTime: '', endTime: '', reason: '' });

  const load = useCallback(async () => {
    const [me, list, queue] = await Promise.allSettled([
      fetchMockExamMentorSelf(),
      fetchMockExamMentorBookings(),
      fetchMockExamAssessments(API_BASE, { includePublished: true }),
    ]);
    const meMissing = me.status === 'rejected' && isApiError(me.reason) && me.reason.status === 404;
    if (me.status === 'fulfilled') {
      setMentor(me.value);
      setNotMentor(false);
      setTzDraft(me.value.availability.timezone);
      setProfessionsDraft(me.value.professions);
    } else if (meMissing) {
      setMentor(null);
      setNotMentor(true);
    }
    if (list.status === 'fulfilled') setBookings(list.value.bookings);
    if (queue.status === 'fulfilled') setAssessments(queue.value.items);
    const failed = (me.status === 'rejected' && !meMissing) || list.status === 'rejected' || queue.status === 'rejected';
    setError(failed ? 'Some of your Mock Exam data could not be loaded. Please try again.' : null);
    setLoading(false);
  }, []);

  useEffect(() => {
    void load();
    const requested = new URLSearchParams(window.location.search).get('tab');
    if (requested && (TABS as readonly string[]).includes(requested)) setTab(requested as TabId);
    const timer = setInterval(() => setNow(Date.now()), 30_000);
    return () => clearInterval(timer);
  }, [load]);

  const timeZone = mentor?.availability.timezone;

  async function run<T>(key: string, action: () => Promise<T>, onDone: (value: T) => void | Promise<void>, failure: string) {
    setBusy(key);
    setError(null);
    setNotice(null);
    try {
      await onDone(await action());
    } catch (err) {
      setError(errorText(err, failure));
    } finally {
      setBusy(null);
    }
  }

  const setAvailability = (availability: MockExamAvailability) => setMentor((current) => (current ? { ...current, availability } : current));

  function confirmCompleted(booking: MockExamMentorBooking) {
    if (!window.confirm(`Confirm that the Mock Speaking session with ${firstName(booking.candidate)} took place? The Speaking assessment then opens with a due time.`)) return;
    void run(`complete-${booking.id}`, () => confirmMockExamBookingCompleted(booking.id), async (result) => {
      await load();
      setNotice(`Session confirmed. The Speaking assessment is due by ${formatInZone(result.assessmentDueAt, timeZone)}.`);
    }, 'Could not confirm the session.');
  }

  function openMaterials(booking: MockExamMentorBooking) {
    void run(`materials-${booking.id}`, () => fetchMockExamBookingMaterials(booking.id), (result) => setMaterials({ booking, cards: result.cards }), 'The role-play material could not be opened.');
  }

  function submitProblem() {
    if (!problem) return;
    const { booking, kind, note } = problem;
    void run(`problem-${booking.id}`, () => reportMockExamBookingProblem(booking.id, kind, note.trim()), async () => {
      setProblem(null);
      await load();
      setNotice(kind === 'no_show' ? 'No-show recorded. The admin team will decide the next step.' : 'Problem recorded. The admin team will decide the next step.');
    }, 'Could not record the problem.');
  }

  if (loading) {
    return (
      <div className="space-y-4">
        <Skeleton className="h-24 rounded-xl" />
        <Skeleton className="h-48 rounded-xl" />
      </div>
    );
  }

  const openBookings = bookings.filter((b) => b.status === 'confirmed');
  const pastBookings = bookings.filter((b) => b.status !== 'confirmed').reverse();
  const pendingAssessments = assessments.filter((a) => a.state !== 'published');
  const publishedAssessments = assessments.filter((a) => a.state === 'published');

  const alerts = (
    <>
      {error ? (
        <InlineAlert variant="warning">
          {error}
          <button type="button" onClick={() => void load()} className="ml-2 text-sm underline">Try again</button>
        </InlineAlert>
      ) : null}
      {notice ? <InlineAlert variant="success" live="polite" dismissible onDismiss={() => setNotice(null)}>{notice}</InlineAlert> : null}
    </>
  );

  const assessmentList = (items: MockExamAssessmentQueueItem[], emptyText: string) =>
    items.length === 0 ? (
      <p className="py-6 text-center text-sm text-muted">{emptyText}</p>
    ) : (
      <div className="space-y-3">
        {items.map((item) => {
          const published = item.state === 'published';
          const minutes = Math.round((Date.parse(item.dueAt) - now) / MINUTE);
          const overdue = !published && (item.overdue || minutes < 0);
          return (
            <Card key={item.id} padding="none" className="p-4">
              <div className="flex flex-wrap items-center justify-between gap-3">
                <div>
                  <div className="mb-1 flex flex-wrap items-center gap-2">
                    <Badge variant={ASSESSMENT_VARIANTS[item.state] ?? 'muted'}>{ASSESSMENT_LABELS[item.state] ?? item.state}</Badge>
                    {overdue ? <Badge variant="danger">Overdue</Badge> : null}
                    <span className="text-xs capitalize text-muted">{item.component}</span>
                  </div>
                  <p className="text-sm font-semibold text-navy">
                    {item.candidate}{item.reference ? ` · ${item.reference}` : ''}{item.profession ? ` · ${professionLabel(item.profession)}` : ''}
                  </p>
                  <p className="mt-0.5 text-xs text-muted">
                    {published
                      ? `Published ${formatInZone(item.publishedAt, timeZone)}`
                      : `Due ${formatInZone(item.dueAt, timeZone)} (${minutes >= 0 ? `${formatMinutes(minutes)} left` : `${formatMinutes(-minutes)} late`})`}
                  </p>
                </div>
                <Link
                  href={`/expert/mock-exams/assessments/${encodeURIComponent(item.id)}`}
                  className={buttonClassName({ size: 'sm', variant: published ? 'outline' : 'primary' })}
                >
                  <ClipboardCheck className="h-4 w-4" aria-hidden="true" /> {published ? 'View' : 'Open'}
                </Link>
              </div>
            </Card>
          );
        })}
      </div>
    );

  if (!mentor) {
    return (
      <div className="space-y-6">
        <ExpertRouteHero title="Mock Exams" description="Mock Speaking appointments, your availability and your Speaking assessments." />
        {alerts}
        {notMentor ? (
          <div role="status" className="rounded-2xl border border-dashed border-border bg-surface p-6">
            <h2 className="text-base font-bold text-navy">You are not set up as a Mock Exam mentor</h2>
            <p className="mt-2 text-sm text-navy">Contact the admin team to be added as a Mock Speaking mentor.</p>
          </div>
        ) : null}
        {assessments.length > 0 ? (
          <div className="space-y-4">
            <ExpertRouteSectionHeader title="Assessments" icon={ClipboardCheck} />
            {assessmentList(assessments, 'No assessments.')}
          </div>
        ) : null}
      </div>
    );
  }

  const availability = mentor.availability;
  const knownProfessions = OET_PROFESSIONS.map((p) => p.id as string);
  const professionOptions = [...knownProfessions, ...professionsDraft.filter((p) => !knownProfessions.includes(p))];

  return (
    <div className="space-y-6">
      <ExpertRouteHero
        title="Mock Exams"
        description={`Welcome, ${mentor.displayName}. Times are shown in your time zone (${availability.timezone}).`}
      />
      {!mentor.isActive ? (
        <InlineAlert variant="info" live="polite">Your Mock mentor profile is inactive, so candidates cannot book new appointments with you.</InlineAlert>
      ) : null}
      {alerts}

      <Tabs
        ariaLabel="Mock Exams"
        activeTab={tab}
        onChange={(id) => setTab(id as TabId)}
        tabs={[
          { id: 'appointments', label: 'My appointments', count: openBookings.length },
          { id: 'availability', label: 'My availability' },
          { id: 'assessments', label: 'Assessments', count: pendingAssessments.length },
        ]}
      />

      {/* ── Appointments ─────────────────────────── */}
      <TabPanel id="appointments" activeTab={tab} className="space-y-6">
        <ExpertRouteSectionHeader title="Upcoming and open" icon={CalendarClock} />
        {openBookings.length === 0 ? (
          <p className="py-6 text-center text-sm text-muted">No open Mock Speaking appointments.</p>
        ) : (
          <div className="space-y-3">
            {openBookings.map((booking) => {
              const start = Date.parse(booking.startUtc);
              const end = Date.parse(booking.endUtc);
              const materialsOpen = now >= start - 30 * MINUTE;
              const canComplete = now >= start + 10 * MINUTE;
              const rowBusy = busy !== null;
              return (
                <Card key={booking.id} padding="none" className="space-y-3 p-5">
                  <div className="flex flex-wrap items-start justify-between gap-3">
                    <div>
                      <div className="mb-1 flex flex-wrap items-center gap-2">
                        <Badge variant={BOOKING_VARIANTS[booking.status]}>{BOOKING_LABELS[booking.status]}</Badge>
                        {booking.profession ? <Badge variant="default">{professionLabel(booking.profession)}</Badge> : null}
                        {now >= start - 15 * MINUTE && now <= end ? <span className="text-xs font-medium text-warning-strong">{now >= start ? 'In progress' : 'Starting soon'}</span> : null}
                      </div>
                      <p className="text-sm font-semibold text-navy">
                        {formatInZone(booking.startUtc, timeZone)} – {formatInZone(booking.endUtc, timeZone, { hour: '2-digit', minute: '2-digit' })}
                      </p>
                      <p className="mt-0.5 text-xs text-muted">{firstName(booking.candidate)}{booking.reference ? ` · ${booking.reference}` : ''}</p>
                      <p className="mt-0.5 text-xs text-muted">
                        {booking.hostUrl
                          ? 'Your Zoom host link is open.'
                          : booking.meetingReady
                            ? 'Your Zoom host link appears here 30 minutes before the start.'
                            : 'The Zoom meeting is not ready yet. The admin team will set it up.'}
                      </p>
                    </div>
                    <div className="flex flex-wrap items-center gap-2">
                      {booking.hostUrl ? (
                        <a href={booking.hostUrl} target="_blank" rel="noopener noreferrer" className={buttonClassName({ size: 'sm' })}>
                          <Video className="h-4 w-4" aria-hidden="true" /> Start Zoom as host
                        </a>
                      ) : null}
                      <Button type="button" variant="outline" size="sm" onClick={() => openMaterials(booking)} disabled={!materialsOpen || rowBusy} loading={busy === `materials-${booking.id}`}>
                        <FileText className="h-4 w-4" aria-hidden="true" /> Role-play cards
                      </Button>
                      <Button type="button" variant="outline" size="sm" onClick={() => confirmCompleted(booking)} disabled={!canComplete || rowBusy} loading={busy === `complete-${booking.id}`}>
                        <CheckCircle2 className="h-4 w-4" aria-hidden="true" /> Confirm session completed
                      </Button>
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        onClick={() => setProblem({ booking, kind: 'no_show', note: '' })}
                        disabled={now < start || rowBusy}
                        className="border-danger/30 text-danger-strong hover:bg-danger/10"
                      >
                        <AlertTriangle className="h-4 w-4" aria-hidden="true" /> Report a problem
                      </Button>
                    </div>
                  </div>
                  {!materialsOpen || !canComplete ? (
                    <p className="text-xs text-muted">
                      {!materialsOpen ? 'The role-play cards open 30 minutes before the start. ' : ''}
                      {!canComplete ? 'You can confirm completion from 10 minutes after the start.' : ''}
                    </p>
                  ) : null}
                </Card>
              );
            })}
          </div>
        )}

        <ExpertRouteSectionHeader title="Past appointments (last 14 days)" icon={Clock} />
        {pastBookings.length === 0 ? (
          <p className="py-6 text-center text-sm text-muted">No past appointments.</p>
        ) : (
          <div className="space-y-3">
            {pastBookings.map((booking) => (
              <Card key={booking.id} padding="none" className="p-5">
                <div className="flex flex-wrap items-center justify-between gap-3">
                  <div>
                    <div className="mb-1 flex flex-wrap items-center gap-2">
                      <Badge variant={BOOKING_VARIANTS[booking.status] ?? 'muted'}>{BOOKING_LABELS[booking.status] ?? booking.status}</Badge>
                      {booking.assessmentState ? (
                        <Badge variant={ASSESSMENT_VARIANTS[booking.assessmentState] ?? 'muted'}>Assessment: {ASSESSMENT_LABELS[booking.assessmentState] ?? booking.assessmentState}</Badge>
                      ) : null}
                    </div>
                    <p className="text-sm text-navy">{formatInZone(booking.startUtc, timeZone)} · {firstName(booking.candidate)}{booking.reference ? ` · ${booking.reference}` : ''}</p>
                    {booking.assessmentDueAt && booking.assessmentState !== 'published' ? (
                      <p className="mt-0.5 text-xs text-muted">Assessment due {formatInZone(booking.assessmentDueAt, timeZone)}</p>
                    ) : null}
                  </div>
                  {booking.assessmentId ? (
                    <Link href={`/expert/mock-exams/assessments/${encodeURIComponent(booking.assessmentId)}`} className={buttonClassName({ size: 'sm', variant: 'outline' })}>
                      <ClipboardCheck className="h-4 w-4" aria-hidden="true" /> Open assessment
                    </Link>
                  ) : null}
                </div>
              </Card>
            ))}
          </div>
        )}
      </TabPanel>

      {/* ── Availability ─────────────────────────── */}
      <TabPanel id="availability" activeTab={tab} className="space-y-6">
        {availability.sharedWithPrivateSpeaking ? (
          <InlineAlert variant="info" live="polite">These hours are the same calendar as your Private Speaking sessions, so a booking in either blocks the time in both.</InlineAlert>
        ) : null}

        <Card padding="none" className="space-y-3 p-5">
          <ExpertRouteSectionHeader title="Time zone" icon={Globe2} description="Your weekly hours and date changes are read in this time zone." />
          <div className="flex flex-wrap items-end gap-3">
            <div className="min-w-64 flex-1">
              <Input id="mec-timezone" label="Time zone (for example Europe/London)" value={tzDraft} onChange={(event) => setTzDraft(event.target.value)} maxLength={64} />
            </div>
            <Button type="button" variant="outline" onClick={() => setTzDraft(Intl.DateTimeFormat().resolvedOptions().timeZone)}>Use this device&apos;s time zone</Button>
            <Button
              type="button"
              loading={busy === 'timezone'}
              disabled={busy !== null || !tzDraft.trim() || tzDraft.trim() === availability.timezone}
              onClick={() => void run('timezone', () => setMockExamMentorTimezone(tzDraft.trim()), (a) => { setAvailability(a); setNotice('Time zone saved.'); }, 'Could not save the time zone.')}
            >
              Save
            </Button>
          </div>
        </Card>

        <Card padding="none" className="space-y-3 p-5">
          <ExpertRouteSectionHeader title="Professions I examine" icon={Stethoscope} description="Candidates of these professions can book you." />
          <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-3">
            {professionOptions.map((code) => (
              <Checkbox
                key={code}
                label={professionLabel(code)}
                checked={professionsDraft.includes(code)}
                onChange={() => setProfessionsDraft((current) => (current.includes(code) ? current.filter((p) => p !== code) : [...current, code]))}
              />
            ))}
          </div>
          <Button
            type="button"
            loading={busy === 'professions'}
            disabled={busy !== null}
            onClick={() => void run('professions', () => setMockExamMentorProfessions(professionsDraft), (self) => {
              setMentor(self);
              setProfessionsDraft(self.professions);
              setNotice('Professions saved.');
            }, 'Could not save your professions.')}
          >
            Save professions
          </Button>
        </Card>

        <Card padding="none" className="space-y-3 p-5">
          <ExpertRouteSectionHeader title="Weekly hours" icon={CalendarClock} description="Removing hours stops new bookings only; booked appointments stay booked." />
          {availability.rules.length === 0 ? (
            <p className="text-sm text-muted">No weekly hours yet.</p>
          ) : (
            <ul className="divide-y divide-border">
              {availability.rules.map((rule) => (
                <li key={rule.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                  <span className="text-sm text-navy">
                    <span className="font-semibold">{DAY_NAMES[rule.dayOfWeek] ?? rule.dayOfWeek}</span> {rule.startTime} – {rule.endTime}
                    {rule.effectiveFrom || rule.effectiveTo ? (
                      <span className="ml-2 text-xs text-muted">
                        {rule.effectiveFrom ? `from ${formatDay(rule.effectiveFrom)}` : ''}{rule.effectiveFrom && rule.effectiveTo ? ' ' : ''}{rule.effectiveTo ? `until ${formatDay(rule.effectiveTo)}` : ''}
                      </span>
                    ) : null}
                  </span>
                  <Button
                    type="button"
                    variant="ghost"
                    size="sm"
                    aria-label={`Remove ${DAY_NAMES[rule.dayOfWeek] ?? ''} ${rule.startTime}-${rule.endTime}`}
                    disabled={busy !== null}
                    onClick={() => void run(`rule-${rule.id}`, () => deleteMockExamAvailabilityRule(rule.id), (a) => { setAvailability(a); setNotice('Weekly hours removed.'); }, 'Could not remove the hours.')}
                  >
                    <Trash2 className="h-4 w-4" aria-hidden="true" />
                  </Button>
                </li>
              ))}
            </ul>
          )}
          <div className="grid gap-3 border-t border-border pt-3 sm:grid-cols-2 lg:grid-cols-5">
            <Select
              id="mec-rule-day"
              label="Day"
              value={String(ruleDraft.dayOfWeek)}
              onChange={(event) => setRuleDraft((r) => ({ ...r, dayOfWeek: Number(event.target.value) }))}
              options={DAY_NAMES.map((name, index) => ({ value: String(index), label: name }))}
            />
            <Input id="mec-rule-start" label="Start" type="time" value={ruleDraft.startTime} onChange={(event) => setRuleDraft((r) => ({ ...r, startTime: event.target.value }))} />
            <Input id="mec-rule-end" label="End" type="time" value={ruleDraft.endTime} onChange={(event) => setRuleDraft((r) => ({ ...r, endTime: event.target.value }))} />
            <Input id="mec-rule-from" label="From (optional)" type="date" value={ruleDraft.effectiveFrom} onChange={(event) => setRuleDraft((r) => ({ ...r, effectiveFrom: event.target.value }))} />
            <Input id="mec-rule-to" label="Until (optional)" type="date" value={ruleDraft.effectiveTo} onChange={(event) => setRuleDraft((r) => ({ ...r, effectiveTo: event.target.value }))} />
          </div>
          <Button
            type="button"
            loading={busy === 'add-rule'}
            disabled={busy !== null || !ruleDraft.startTime || !ruleDraft.endTime}
            onClick={() => void run('add-rule', () => addMockExamAvailabilityRule({
              dayOfWeek: ruleDraft.dayOfWeek,
              startTime: ruleDraft.startTime,
              endTime: ruleDraft.endTime,
              effectiveFrom: ruleDraft.effectiveFrom || null,
              effectiveTo: ruleDraft.effectiveTo || null,
            }), (a) => { setAvailability(a); setNotice('Weekly hours added.'); }, 'Could not add the hours.')}
          >
            <Plus className="h-4 w-4" aria-hidden="true" /> Add weekly hours
          </Button>
        </Card>

        <Card padding="none" className="space-y-3 p-5">
          <ExpertRouteSectionHeader title="Date changes" icon={CalendarX} description="Block a day or part of a day, or add extra hours on one date." />
          {availability.overrides.length === 0 ? (
            <p className="text-sm text-muted">No date changes.</p>
          ) : (
            <ul className="divide-y divide-border">
              {availability.overrides.map((row) => (
                <li key={row.id} className="flex flex-wrap items-center justify-between gap-2 py-2">
                  <span className="flex flex-wrap items-center gap-2 text-sm text-navy">
                    <span className="font-semibold">{formatDay(row.date)}</span>
                    <Badge variant={row.type === 'blocked' ? 'danger' : 'success'}>{row.type === 'blocked' ? 'Blocked' : 'Extra hours'}</Badge>
                    <span>{row.startTime && row.endTime ? `${row.startTime} – ${row.endTime}` : 'Whole day'}</span>
                    {row.reason ? <span className="text-xs text-muted">{row.reason}</span> : null}
                  </span>
                  <Button
                    type="button"
                    variant="ghost"
                    size="sm"
                    aria-label={`Remove the change on ${row.date}`}
                    disabled={busy !== null}
                    onClick={() => void run(`override-${row.id}`, () => deleteMockExamAvailabilityOverride(row.id), (a) => { setAvailability(a); setNotice('Date change removed.'); }, 'Could not remove the date change.')}
                  >
                    <Trash2 className="h-4 w-4" aria-hidden="true" />
                  </Button>
                </li>
              ))}
            </ul>
          )}
          <div className="grid gap-3 border-t border-border pt-3 sm:grid-cols-2 lg:grid-cols-5">
            <Input id="mec-override-date" label="Date" type="date" value={overrideDraft.date} onChange={(event) => setOverrideDraft((o) => ({ ...o, date: event.target.value }))} />
            <Select
              id="mec-override-type"
              label="Change"
              value={overrideDraft.type}
              onChange={(event) => setOverrideDraft((o) => ({ ...o, type: event.target.value === 'extra' ? 'extra' : 'blocked' }))}
              options={[{ value: 'blocked', label: 'Blocked (not available)' }, { value: 'extra', label: 'Extra hours' }]}
            />
            <Input id="mec-override-start" label={overrideDraft.type === 'blocked' ? 'Start (empty = whole day)' : 'Start'} type="time" value={overrideDraft.startTime} onChange={(event) => setOverrideDraft((o) => ({ ...o, startTime: event.target.value }))} />
            <Input id="mec-override-end" label={overrideDraft.type === 'blocked' ? 'End (empty = whole day)' : 'End'} type="time" value={overrideDraft.endTime} onChange={(event) => setOverrideDraft((o) => ({ ...o, endTime: event.target.value }))} />
            <Input id="mec-override-reason" label="Reason (optional)" value={overrideDraft.reason} maxLength={200} onChange={(event) => setOverrideDraft((o) => ({ ...o, reason: event.target.value }))} />
          </div>
          <Button
            type="button"
            loading={busy === 'add-override'}
            disabled={busy !== null || !overrideDraft.date}
            onClick={() => void run('add-override', () => addMockExamAvailabilityOverride({
              date: overrideDraft.date,
              type: overrideDraft.type,
              startTime: overrideDraft.startTime || null,
              endTime: overrideDraft.endTime || null,
              reason: overrideDraft.reason.trim() || null,
            }), (a) => {
              setAvailability(a);
              setOverrideDraft((o) => ({ ...o, date: '', startTime: '', endTime: '', reason: '' }));
              setNotice('Date change added.');
            }, 'Could not add the date change.')}
          >
            <Plus className="h-4 w-4" aria-hidden="true" /> Add date change
          </Button>
        </Card>
      </TabPanel>

      {/* ── Assessments ──────────────────────────── */}
      <TabPanel id="assessments" activeTab={tab} className="space-y-6">
        <ExpertRouteSectionHeader title="To assess" icon={ClipboardCheck} />
        {assessmentList(pendingAssessments, 'Nothing to assess right now.')}
        <ExpertRouteSectionHeader title="Recently published" icon={CheckCircle2} />
        {assessmentList(publishedAssessments, 'No published assessments yet.')}
      </TabPanel>

      <Modal open={materials !== null} onClose={() => setMaterials(null)} title="Role-play material" size="lg">
        {materials ? (
          <div className="space-y-4">
            <p className="text-sm text-muted">
              {formatInZone(materials.booking.startUtc, timeZone)} · {firstName(materials.booking.candidate)}{materials.booking.reference ? ` · ${materials.booking.reference}` : ''}
            </p>
            <MockExamSpeakingCards cards={materials.cards} />
          </div>
        ) : null}
      </Modal>

      <Modal open={problem !== null} onClose={() => setProblem(null)} dismissible={busy === null} title="Report a problem" size="sm">
        {problem ? (
          <div className="space-y-4">
            <p className="text-sm text-muted">{formatInZone(problem.booking.startUtc, timeZone)} · {firstName(problem.booking.candidate)}</p>
            <Select
              id="mec-problem-kind"
              label="What happened?"
              value={problem.kind}
              onChange={(event) => {
                const kind = event.target.value === 'incomplete' ? 'incomplete' : 'no_show';
                setProblem((current) => (current ? { ...current, kind } : current));
              }}
              options={[
                { value: 'no_show', label: 'The candidate did not attend (no-show)' },
                { value: 'incomplete', label: 'The session could not be completed' },
              ]}
            />
            <Textarea
              id="mec-problem-note"
              label="Note for the admin team (optional)"
              rows={3}
              maxLength={1000}
              value={problem.note}
              onChange={(event) => {
                const note = event.target.value;
                setProblem((current) => (current ? { ...current, note } : current));
              }}
            />
            <p className="text-xs text-muted">The session is never scored automatically. The admin team decides the next step.</p>
            <div className="flex justify-end gap-2">
              <Button type="button" variant="ghost" onClick={() => setProblem(null)} disabled={busy !== null}>Cancel</Button>
              <Button type="button" variant="destructive" onClick={submitProblem} loading={busy === `problem-${problem.booking.id}`}>Report</Button>
            </div>
          </div>
        ) : null}
      </Modal>
    </div>
  );
}
