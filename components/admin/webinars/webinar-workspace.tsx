'use client';

import { Suspense, useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { Archive, Copy, ExternalLink, Eye, EyeOff, Monitor, Presentation, Save, Send, Smartphone, Upload } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { BillingConfirmDialog } from '@/components/admin/billing/confirm-dialog';
import { MarkupTextarea } from '@/components/admin/marketing/email-campaigns/markup-textarea';
import { TUNABLES_PATH } from '@/components/admin/marketing/email-campaigns/shared';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Checkbox } from '@/components/admin/ui/checkbox';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { PageHeader } from '@/components/admin/ui/page-header';
import { Textarea } from '@/components/admin/ui/textarea';
import { TimeZonePicker } from '@/components/settings/time-zone-picker';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { WebinarDetailView } from '@/components/webinars/webinar-detail';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  adminWebinars,
  webinarImageSrc,
  type WebinarAdminView,
  type WebinarFieldMode,
  type WebinarInput,
  type WebinarPublicDetail,
  type WebinarReadiness,
  type WebinarRenderedEmail,
} from '@/lib/api/webinars';
import { PHASE_LABEL, WEBINARS_PATH, errorMessage, formatInZone, formatLondon, fromZoneInputs, labelOf, toZoneInputs } from './shared';
import { WebinarRegistrants } from './webinar-registrants';
import { WebinarAuditLog, WebinarMessageLog, WebinarReportPanel } from './webinar-report-panel';
import { WebinarZoomPanel } from './webinar-zoom-panel';

interface FormState {
  title: string;
  subtitle: string;
  slug: string;
  descriptionMarkup: string;
  agendaMarkup: string;
  presenterName: string;
  presenterTitle: string;
  presenterBio: string;
  posterAltText: string;
  audience: string;
  professions: string[];
  language: string;
  date: string;
  time: string;
  durationMinutes: string;
  timeZoneId: string;
  opensDate: string;
  opensTime: string;
  closesDate: string;
  closesTime: string;
  visibility: string;
  isFeatured: boolean;
  capacity: string;
  registrationDisabled: boolean;
  phoneField: WebinarFieldMode;
  professionField: WebinarFieldMode;
  countryField: WebinarFieldMode;
  confirmationSubject: string;
  confirmationPreheader: string;
  confirmationBodyMarkup: string;
  confirmationCtaLabel: string;
  senderDisplayName: string;
  remindersEnabled: boolean;
  reminderHoursCsv: string;
  followUpEnabled: boolean;
  followUpSubject: string;
  followUpBodyMarkup: string;
  followUpHoursAfter: string;
  recordingUrl: string;
  resourcesMarkup: string;
  replayPublished: boolean;
  postEventNotes: string;
}

function toForm(w: WebinarAdminView): FormState {
  const start = toZoneInputs(w.startsAt, w.timeZoneId);
  const opens = toZoneInputs(w.registrationOpensAt, w.timeZoneId);
  const closes = toZoneInputs(w.registrationClosesAt, w.timeZoneId);
  return {
    title: w.title, subtitle: w.subtitle ?? '', slug: w.slug, descriptionMarkup: w.descriptionMarkup, agendaMarkup: w.agendaMarkup,
    presenterName: w.presenterName, presenterTitle: w.presenterTitle ?? '', presenterBio: w.presenterBio ?? '', posterAltText: w.posterAltText ?? '',
    audience: w.audience ?? '', professions: w.professions, language: w.language,
    date: start.date, time: start.time, durationMinutes: String(w.durationMinutes), timeZoneId: w.timeZoneId,
    opensDate: opens.date, opensTime: opens.time, closesDate: closes.date, closesTime: closes.time,
    visibility: w.visibility, isFeatured: w.isFeatured, capacity: w.capacity === null ? '' : String(w.capacity), registrationDisabled: w.registrationDisabled,
    phoneField: w.phoneField, professionField: w.professionField, countryField: w.countryField,
    confirmationSubject: w.confirmationSubject, confirmationPreheader: w.confirmationPreheader ?? '', confirmationBodyMarkup: w.confirmationBodyMarkup,
    confirmationCtaLabel: w.confirmationCtaLabel, senderDisplayName: w.senderDisplayName ?? '',
    remindersEnabled: w.remindersEnabled, reminderHoursCsv: w.reminderHoursCsv, followUpEnabled: w.followUpEnabled, followUpSubject: w.followUpSubject ?? '',
    followUpBodyMarkup: w.followUpBodyMarkup, followUpHoursAfter: String(w.followUpHoursAfter),
    recordingUrl: w.recordingUrl ?? '', resourcesMarkup: w.resourcesMarkup, replayPublished: w.replayPublished, postEventNotes: w.postEventNotes ?? '',
  };
}

const nullIfBlank = (value: string) => (value.trim() ? value.trim() : null);

/** The form as the API input; a schedule that cannot be read throws a clear message. */
function toInput(form: FormState): WebinarInput {
  const startsAt = fromZoneInputs(form.date, form.time, form.timeZoneId);
  if (!startsAt) throw new Error('Enter a valid start date and time (a time skipped by a clock change does not exist).');
  const opens = form.opensDate || form.opensTime ? fromZoneInputs(form.opensDate, form.opensTime, form.timeZoneId) : null;
  const closes = form.closesDate || form.closesTime ? fromZoneInputs(form.closesDate, form.closesTime, form.timeZoneId) : null;
  if ((form.opensDate || form.opensTime) && !opens) throw new Error('Registration opening: enter both a date and a time, or leave both empty.');
  if ((form.closesDate || form.closesTime) && !closes) throw new Error('Registration closing: enter both a date and a time, or leave both empty.');
  const duration = Number.parseInt(form.durationMinutes, 10);
  const capacity = form.capacity.trim() ? Number.parseInt(form.capacity, 10) : null;
  const followUpHours = Number.parseInt(form.followUpHoursAfter, 10);
  if (!Number.isFinite(duration)) throw new Error('Enter the duration in minutes.');
  if (capacity !== null && !Number.isFinite(capacity)) throw new Error('Capacity must be a number, or empty for no limit.');
  return {
    title: form.title, subtitle: nullIfBlank(form.subtitle), slug: form.slug, descriptionMarkup: form.descriptionMarkup, agendaMarkup: form.agendaMarkup,
    presenterName: form.presenterName, presenterTitle: nullIfBlank(form.presenterTitle), presenterBio: nullIfBlank(form.presenterBio),
    posterAltText: nullIfBlank(form.posterAltText), audience: nullIfBlank(form.audience), professions: form.professions, language: form.language,
    startsAt, durationMinutes: duration, timeZoneId: form.timeZoneId, registrationOpensAt: opens, registrationClosesAt: closes,
    visibility: form.visibility, isFeatured: form.isFeatured, capacity, registrationDisabled: form.registrationDisabled,
    phoneField: form.phoneField, professionField: form.professionField, countryField: form.countryField,
    confirmationSubject: form.confirmationSubject, confirmationPreheader: nullIfBlank(form.confirmationPreheader),
    confirmationBodyMarkup: form.confirmationBodyMarkup, confirmationCtaLabel: form.confirmationCtaLabel, senderDisplayName: nullIfBlank(form.senderDisplayName),
    remindersEnabled: form.remindersEnabled, reminderHoursCsv: form.reminderHoursCsv, followUpEnabled: form.followUpEnabled,
    followUpSubject: nullIfBlank(form.followUpSubject), followUpBodyMarkup: form.followUpBodyMarkup,
    followUpHoursAfter: Number.isFinite(followUpHours) ? followUpHours : 2,
    recordingUrl: nullIfBlank(form.recordingUrl), resourcesMarkup: form.resourcesMarkup, replayPublished: form.replayPublished,
    postEventNotes: nullIfBlank(form.postEventNotes),
  };
}

const FIELD_MODES = [
  { value: 'optional', label: 'Optional' },
  { value: 'required', label: 'Required' },
  { value: 'hidden', label: 'Hidden' },
];

const EMAIL_KINDS = [
  { value: 'confirmation', label: 'Confirmation (this webinar)' },
  { value: 'pending', label: 'Pending approval' },
  { value: 'reminder', label: 'Reminder' },
  { value: 'rescheduled', label: 'Rescheduled' },
  { value: 'updated', label: 'New joining link' },
  { value: 'cancelled', label: 'Cancelled' },
  { value: 'follow_up', label: 'Thank-you / follow-up (this webinar)' },
];

type SetField = <K extends keyof FormState>(key: K, value: FormState[K]) => void;

function Section({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  return (
    <section className="space-y-3 rounded-lg border border-admin-border p-4">
      <div>
        <h3 className="text-sm font-semibold text-admin-fg-default">{title}</h3>
        {description ? <p className="text-xs text-admin-fg-muted">{description}</p> : null}
      </div>
      {children}
    </section>
  );
}

function ContentTab({ form, set, webinar, readiness, disabled, onImage }: {
  form: FormState;
  set: SetField;
  webinar: WebinarAdminView;
  readiness: WebinarReadiness | null;
  disabled: boolean;
  onImage: (kind: 'poster' | 'speaker', file: File | null) => void;
}) {
  const professions = readiness?.professions ?? [];
  return (
    <fieldset className="space-y-4" disabled={disabled}>
      <Section title="Content">
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label="Title" required value={form.title} onChange={(e) => set('title', e.target.value)} maxLength={200} />
          <Input label="Subtitle" value={form.subtitle} onChange={(e) => set('subtitle', e.target.value)} maxLength={300} />
          <Input label="Web address" value={form.slug} onChange={(e) => set('slug', e.target.value.toLowerCase())} maxLength={120}
            hint={webinar.status === 'draft' && webinar.counts.registered === 0 ? `Public page: /webinars/${form.slug}` : 'Locked after publishing (shared links would break).'}
            disabled={webinar.status !== 'draft' || webinar.counts.registered > 0} />
          <Input label="Event language" value={form.language} onChange={(e) => set('language', e.target.value)} maxLength={64} />
        </div>
        <MarkupTextarea label="Full description" value={form.descriptionMarkup} onChange={(v) => set('descriptionMarkup', v)} maxLength={20000} disabled={disabled} />
        <MarkupTextarea label="Agenda" value={form.agendaMarkup} onChange={(v) => set('agendaMarkup', v)} maxLength={10000} disabled={disabled} />
        <Input label="Who it is for (target audience)" value={form.audience} onChange={(e) => set('audience', e.target.value)} maxLength={500} />
        <div>
          <p className="mb-1 text-sm font-medium text-admin-fg-default">Professions (none ticked = all)</p>
          <div className="flex flex-wrap gap-3">
            {professions.map((profession) => (
              <Checkbox key={profession} label={profession} checked={form.professions.includes(profession)}
                onCheckedChange={(v) => set('professions', v === true ? [...form.professions, profession] : form.professions.filter((p) => p !== profession))} />
            ))}
          </div>
        </div>
      </Section>
      <Section title="Presenter">
        <div className="grid gap-3 sm:grid-cols-2">
          <Input label="Presenter" required value={form.presenterName} onChange={(e) => set('presenterName', e.target.value)} maxLength={200} />
          <Input label="Presenter title" value={form.presenterTitle} onChange={(e) => set('presenterTitle', e.target.value)} maxLength={200} />
        </div>
        <Textarea label="Short bio" value={form.presenterBio} onChange={(e) => set('presenterBio', e.target.value)} maxLength={1000} rows={3} />
      </Section>
      <Section title="Images" description="JPG, PNG or WEBP. They are uploaded at once (no Save needed).">
        <div className="grid gap-4 sm:grid-cols-2">
          {(['poster', 'speaker'] as const).map((kind) => {
            const src = webinarImageSrc(kind === 'poster' ? webinar.posterUrl : webinar.speakerPhotoUrl);
            return (
              <div key={kind} className="space-y-2">
                <p className="text-sm font-medium">{kind === 'poster' ? 'Poster / thumbnail' : 'Speaker photo'}</p>
                {src ? (
                  // eslint-disable-next-line @next/next/no-img-element
                  <img src={src} alt="" className={kind === 'poster' ? 'max-h-40 rounded-md border border-admin-border' : 'h-24 w-24 rounded-full object-cover'} />
                ) : <p className="text-xs text-admin-fg-muted">None.</p>}
                <div className="flex flex-wrap gap-2">
                  <label className="inline-flex cursor-pointer items-center gap-1.5 rounded-md border border-admin-border px-3 py-1.5 text-sm">
                    <Upload className="h-3.5 w-3.5" aria-hidden="true" /> Upload
                    <input type="file" accept="image/jpeg,image/png,image/webp" className="sr-only" disabled={disabled}
                      onChange={(e) => { onImage(kind, e.target.files?.[0] ?? null); e.target.value = ''; }} />
                  </label>
                  {src ? <Button size="sm" variant="ghost" onClick={() => onImage(kind, null)} disabled={disabled}>Remove</Button> : null}
                </div>
              </div>
            );
          })}
        </div>
        <Input label="Poster description (for screen readers)" value={form.posterAltText} onChange={(e) => set('posterAltText', e.target.value)} maxLength={300} />
      </Section>
    </fieldset>
  );
}

function ScheduleTab({ form, set, webinar, disabled }: { form: FormState; set: SetField; webinar: WebinarAdminView; disabled: boolean }) {
  const scheduleLocked = webinar.status !== 'draft';
  const preview = useMemo(() => {
    const iso = fromZoneInputs(form.date, form.time, form.timeZoneId);
    if (!iso) return null;
    const zones = Array.from(new Set([form.timeZoneId, 'Europe/London', 'Africa/Cairo', 'Asia/Riyadh', 'UTC']));
    return zones.map((zone) => `${formatInZone(iso, zone)} (${zone})`);
  }, [form.date, form.time, form.timeZoneId]);

  return (
    <fieldset className="space-y-4" disabled={disabled}>
      <Section title="Schedule" description={scheduleLocked ? 'This webinar is not a draft: use Reschedule below so Zoom and registrants are updated.' : 'Times are entered in the event time zone and stored in UTC.'}>
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <Input type="date" label="Date" value={form.date} onChange={(e) => set('date', e.target.value)} disabled={scheduleLocked || disabled} />
          <Input type="time" label="Exact start time" value={form.time} onChange={(e) => set('time', e.target.value)} disabled={scheduleLocked || disabled} />
          <Input type="number" label="Duration (minutes)" min={10} max={600} value={form.durationMinutes} onChange={(e) => set('durationMinutes', e.target.value)} disabled={scheduleLocked || disabled} />
          <div className={scheduleLocked ? 'pointer-events-none opacity-60' : undefined}>
            <TimeZonePicker label="Event time zone" value={form.timeZoneId} onChange={(zone) => set('timeZoneId', zone)} disabled={scheduleLocked || disabled} />
          </div>
        </div>
        {preview ? (
          <div className="rounded-md bg-admin-bg-subtle p-3 text-xs">
            <p className="mb-1 font-semibold">Time zone preview</p>
            <ul className="space-y-0.5">{preview.map((line) => <li key={line}>{line}</li>)}</ul>
          </div>
        ) : <p className="text-xs text-danger-strong">This date and time do not exist in the chosen time zone (clock change) or are incomplete.</p>}
      </Section>
      <Section title="Registration" description="Times use the event time zone. Leave empty to open now and close at the scheduled end.">
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <Input type="date" label="Opens (date)" value={form.opensDate} onChange={(e) => set('opensDate', e.target.value)} />
          <Input type="time" label="Opens (time)" value={form.opensTime} onChange={(e) => set('opensTime', e.target.value)} />
          <Input type="date" label="Closes (date)" value={form.closesDate} onChange={(e) => set('closesDate', e.target.value)} />
          <Input type="time" label="Closes (time)" value={form.closesTime} onChange={(e) => set('closesTime', e.target.value)} />
          <Input type="number" label="Capacity (empty = no limit)" min={1} value={form.capacity} onChange={(e) => set('capacity', e.target.value)} />
          <NativeSelect label="Visibility" value={form.visibility} onChange={(e) => set('visibility', e.target.value)}
            options={[{ value: 'public', label: 'Public (listed on /webinars)' }, { value: 'unlisted', label: 'Unlisted (link only)' }]} />
        </div>
        <div className="flex flex-wrap gap-4">
          <Checkbox label="Featured" checked={form.isFeatured} onCheckedChange={(v) => set('isFeatured', v === true)} />
          <Checkbox label="Registration switched off" checked={form.registrationDisabled} onCheckedChange={(v) => set('registrationDisabled', v === true)} />
        </div>
      </Section>
      <Section title="Registration form fields" description="Name and email are always required. Marketing consent is always a separate, unticked, optional box.">
        <div className="grid gap-3 sm:grid-cols-3">
          <NativeSelect label="WhatsApp / mobile" value={form.phoneField} onChange={(e) => set('phoneField', e.target.value as WebinarFieldMode)} options={FIELD_MODES} />
          <NativeSelect label="Profession" value={form.professionField} onChange={(e) => set('professionField', e.target.value as WebinarFieldMode)} options={FIELD_MODES} />
          <NativeSelect label="Country" value={form.countryField} onChange={(e) => set('countryField', e.target.value as WebinarFieldMode)} options={FIELD_MODES} />
        </div>
      </Section>
    </fieldset>
  );
}

function RescheduleAndCancel({ webinar, disabled, onSaved }: { webinar: WebinarAdminView; disabled: boolean; onSaved: (w: WebinarAdminView) => void }) {
  const start = toZoneInputs(webinar.startsAt, webinar.timeZoneId);
  const [date, setDate] = useState(start.date);
  const [time, setTime] = useState(start.time);
  const [zone, setZone] = useState(webinar.timeZoneId);
  const [duration, setDuration] = useState(String(webinar.durationMinutes));
  const [notify, setNotify] = useState(true);
  const [message, setMessage] = useState('');
  const [reason, setReason] = useState('');
  const [notifyCancel, setNotifyCancel] = useState(true);
  const [cancelMessage, setCancelMessage] = useState('');
  const [confirm, setConfirm] = useState<'reschedule' | 'cancel' | null>(null);
  const [cancelPhrase, setCancelPhrase] = useState('');
  const [busy, setBusy] = useState(false);
  const newStart = fromZoneInputs(date, time, zone);

  async function run() {
    setBusy(true);
    try {
      const next = confirm === 'reschedule'
        ? await adminWebinars.reschedule(webinar.id, { startsAt: newStart!, durationMinutes: Number.parseInt(duration, 10), timeZoneId: zone, notifyRegistrants: notify, adminMessage: message || undefined })
        : await adminWebinars.cancel(webinar.id, { reason: reason || undefined, notifyRegistrants: notifyCancel, adminMessage: cancelMessage || undefined });
      onSaved(next);
      toast.success(confirm === 'reschedule' ? 'Rescheduled.' : 'Webinar cancelled.', { id: 'webinar-lifecycle' });
    } catch (err) {
      toast.error(errorMessage(err, 'That did not work.'), { id: 'webinar-lifecycle' });
    } finally {
      setBusy(false);
      setConfirm(null);
    }
  }

  if (webinar.status === 'cancelled' || webinar.status === 'archived' || webinar.phase === 'completed') return null;
  return (
    <fieldset className="space-y-4" disabled={disabled}>
      <Section title="Reschedule" description="Moves the Zoom session too (if linked through the API). The joining links stay the same.">
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <Input type="date" label="New date" value={date} onChange={(e) => setDate(e.target.value)} />
          <Input type="time" label="New start time" value={time} onChange={(e) => setTime(e.target.value)} />
          <Input type="number" label="Duration (minutes)" value={duration} onChange={(e) => setDuration(e.target.value)} />
          <TimeZonePicker label="Time zone" value={zone} onChange={setZone} disabled={disabled} />
        </div>
        <p className="text-xs text-admin-fg-muted">{newStart ? `New start: ${formatInZone(newStart, zone)}` : 'Enter a valid date and time.'}</p>
        <Checkbox label={`Email the ${webinar.counts.confirmed} confirmed registrants the new time`} checked={notify} onCheckedChange={(v) => setNotify(v === true)} />
        <Textarea label="Optional note in that email" value={message} onChange={(e) => setMessage(e.target.value)} maxLength={2000} rows={2} />
        <Button variant="secondary" disabled={!newStart || disabled} onClick={() => setConfirm('reschedule')}>Reschedule…</Button>
      </Section>
      <Section title="Cancel this webinar" description="The public page shows it as cancelled, the Join buttons stop working and pending reminders are not sent.">
        <Input label="Reason (internal)" value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
        <Checkbox label={`Email the ${webinar.counts.registered} registrants a cancellation notice`} checked={notifyCancel} onCheckedChange={(v) => setNotifyCancel(v === true)} />
        <Textarea label="Optional note in that email" value={cancelMessage} onChange={(e) => setCancelMessage(e.target.value)} maxLength={2000} rows={2} />
        <Button variant="destructive" disabled={disabled} onClick={() => { setCancelPhrase(''); setConfirm('cancel'); }}>Cancel webinar…</Button>
      </Section>
      <BillingConfirmDialog
        open={confirm !== null}
        title={confirm === 'reschedule' ? 'Reschedule this webinar?' : 'Cancel this webinar?'}
        description={confirm === 'reschedule'
          ? `New start: ${newStart ? formatInZone(newStart, zone) : 'Not set'} (was ${webinar.localStartText}). ${notify ? `${webinar.counts.confirmed} confirmed registrants will be emailed.` : 'Nobody will be emailed.'}`
          : `This cannot be undone. ${notifyCancel ? `${webinar.counts.registered} registrants will be emailed a cancellation notice.` : 'Nobody will be emailed.'}`}
        confirmLabel={confirm === 'reschedule' ? 'Reschedule' : 'Cancel webinar'}
        variant={confirm === 'cancel' ? 'danger' : 'warning'}
        confirmPhrase={confirm === 'cancel' ? 'CANCEL' : undefined}
        confirmInput={cancelPhrase}
        onConfirmInputChange={setCancelPhrase}
        loading={busy}
        onConfirm={() => void run()}
        onCancel={() => setConfirm(null)}
      />
    </fieldset>
  );
}

function EmailTab({ form, set, webinar, readiness, disabled, buildInput }: {
  form: FormState;
  set: SetField;
  webinar: WebinarAdminView;
  readiness: WebinarReadiness | null;
  disabled: boolean;
  buildInput: () => WebinarInput | null;
}) {
  const { user } = useAuth();
  const [kind, setKind] = useState('confirmation');
  const [device, setDevice] = useState<'desktop' | 'mobile'>('desktop');
  const [preview, setPreview] = useState<WebinarRenderedEmail | null>(null);
  const [previewError, setPreviewError] = useState<string | null>(null);
  const [testTo, setTestTo] = useState(user?.email ?? '');
  const [sending, setSending] = useState(false);

  const refresh = useCallback(async () => {
    setPreviewError(null);
    try {
      setPreview(await adminWebinars.previewEmail(webinar.id, kind, buildInput() ?? undefined));
    } catch (err) {
      setPreviewError(errorMessage(err, 'The preview could not be built.'));
    }
  }, [webinar.id, kind, buildInput]);

  useEffect(() => {
    void refresh();
    // Refresh when the email kind changes; edits refresh with the button.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [kind]);

  async function sendTest() {
    setSending(true);
    try {
      await adminWebinars.testEmail(webinar.id, kind, testTo || undefined);
      toast.success(`Test sent to ${testTo || 'you'}.`, { id: 'webinar-test' });
    } catch (err) {
      toast.error(errorMessage(err, 'The test email failed.'), { id: 'webinar-test' });
    } finally {
      setSending(false);
    }
  }

  const missingJoin = !/\{\{\s*join_url\s*\}\}/.test(form.confirmationBodyMarkup);
  return (
    <div className="grid gap-5 xl:grid-cols-2">
      <fieldset className="space-y-4" disabled={disabled}>
        <Section title="Confirmation email (this webinar)" description="Sent the moment a registration is confirmed in Zoom. It always includes the Join on Zoom button with the person's own link.">
          <Input label="Subject" required value={form.confirmationSubject} onChange={(e) => set('confirmationSubject', e.target.value)} maxLength={300} />
          <Input label="Preview text (preheader)" value={form.confirmationPreheader} onChange={(e) => set('confirmationPreheader', e.target.value)} maxLength={300} />
          <MarkupTextarea label="Message" value={form.confirmationBodyMarkup} onChange={(v) => set('confirmationBodyMarkup', v)} maxLength={20000} disabled={disabled} />
          {missingJoin ? <InlineAlert variant="error">The message must contain {'{{join_url}}'}: publishing is blocked without the joining link.</InlineAlert> : null}
          <div className="grid gap-3 sm:grid-cols-2">
            <Input label="Button label" required value={form.confirmationCtaLabel} onChange={(e) => set('confirmationCtaLabel', e.target.value)} maxLength={80} />
            <Input label="Sender display name (optional)" value={form.senderDisplayName} onChange={(e) => set('senderDisplayName', e.target.value)} maxLength={128}
              hint="The verified sending address never changes; only the name shown." />
          </div>
          <p className="text-xs text-admin-fg-muted">Variables: {(readiness?.templateVariables ?? []).map((v) => `{{${v}}}`).join(' ')}</p>
        </Section>
        <Section title="Reminders" description="Sent to confirmed registrants before the start. The wording is shared by all webinars (Admin > Settings > All backend tunables > Webinars).">
          <Checkbox label="Send reminders" checked={form.remindersEnabled} onCheckedChange={(v) => set('remindersEnabled', v === true)} />
          <Input label="Hours before the start (comma separated)" value={form.reminderHoursCsv} onChange={(e) => set('reminderHoursCsv', e.target.value)} placeholder="24,1" maxLength={64} />
        </Section>
        <Section title="After the webinar" description="Optional thank-you with the replay link ({{recording_url}}) when the replay is published.">
          <Checkbox label="Send a follow-up email" checked={form.followUpEnabled} onCheckedChange={(v) => set('followUpEnabled', v === true)} />
          <div className="grid gap-3 sm:grid-cols-[1fr_12rem]">
            <Input label="Subject" value={form.followUpSubject} onChange={(e) => set('followUpSubject', e.target.value)} maxLength={300} />
            <Input type="number" label="Hours after the end" min={0} max={720} value={form.followUpHoursAfter} onChange={(e) => set('followUpHoursAfter', e.target.value)} />
          </div>
          <MarkupTextarea label="Message" value={form.followUpBodyMarkup} onChange={(v) => set('followUpBodyMarkup', v)} maxLength={20000} disabled={disabled} />
        </Section>
        <p className="text-xs text-admin-fg-muted">
          Reschedule, cancellation, new-link, pending and reminder wording: <Link className="underline" href={TUNABLES_PATH}>Admin &gt; Settings &gt; All backend tunables</Link> (area Webinars).
          Webinar emails are service emails: the marketing campaign switch never stops them, and registering never counts as marketing consent.
        </p>
      </fieldset>
      <div className="space-y-3">
        <div className="flex flex-wrap items-end gap-2">
          <NativeSelect label="Preview" value={kind} onChange={(e) => setKind(e.target.value)} options={EMAIL_KINDS} />
          <Button size="sm" variant={device === 'desktop' ? 'primary' : 'secondary'} startIcon={<Monitor className="h-3.5 w-3.5" />} aria-pressed={device === 'desktop'} onClick={() => setDevice('desktop')}>Desktop</Button>
          <Button size="sm" variant={device === 'mobile' ? 'primary' : 'secondary'} startIcon={<Smartphone className="h-3.5 w-3.5" />} aria-pressed={device === 'mobile'} onClick={() => setDevice('mobile')}>Mobile</Button>
          <Button size="sm" variant="ghost" onClick={() => void refresh()}>Refresh preview</Button>
        </div>
        {previewError ? <InlineAlert variant="error">{previewError}</InlineAlert> : null}
        {preview ? (
          <div className="space-y-2">
            <p className="text-sm"><span className="text-admin-fg-muted">Subject:</span> <strong>{preview.subject}</strong></p>
            <div className="flex justify-center rounded-lg border border-admin-border bg-admin-bg-subtle p-2">
              <iframe title="Email preview" srcDoc={preview.html} sandbox="" className="h-[640px] rounded bg-white" style={{ width: device === 'mobile' ? 375 : '100%' }} />
            </div>
          </div>
        ) : null}
        <Section title="Send a test" description="Uses sample registrant details and is marked TEST. Save first: a test of the saved confirmation version is recommended before publishing.">
          <div className="flex flex-wrap items-end gap-2">
            <Input label="Send to" type="email" value={testTo} onChange={(e) => setTestTo(e.target.value)} wrapperClassName="min-w-[16rem]" />
            <Button startIcon={<Send className="h-3.5 w-3.5" />} loading={sending} onClick={() => void sendTest()} disabled={disabled}>Send test</Button>
          </div>
          <p className="text-xs text-admin-fg-muted">
            {webinar.testEmailIsCurrent
              ? `Current version tested ${formatLondon(webinar.lastTestEmailAt)} to ${webinar.lastTestEmailTo}.`
              : 'The current confirmation version has not been tested yet (save, then send a test).'}
          </p>
        </Section>
      </div>
    </div>
  );
}

function PostEventTab({ form, set, disabled }: { form: FormState; set: SetField; disabled: boolean }) {
  return (
    <fieldset className="space-y-4" disabled={disabled}>
      <Section title="Replay and resources" description="Shown on the public page only when Replay published is ticked and the webinar has ended. Attendee data is never shown publicly.">
        <Input label="Recording link (https)" value={form.recordingUrl} onChange={(e) => set('recordingUrl', e.target.value)} maxLength={1000} />
        <MarkupTextarea label="Resources (links, notes for attendees)" value={form.resourcesMarkup} onChange={(v) => set('resourcesMarkup', v)} maxLength={10000} disabled={disabled} />
        <Checkbox label="Replay published (visible on the public page)" checked={form.replayPublished} onCheckedChange={(v) => set('replayPublished', v === true)} />
      </Section>
      <Section title="Internal notes" description="Admin only.">
        <Textarea label="Notes" value={form.postEventNotes} onChange={(e) => set('postEventNotes', e.target.value)} maxLength={20000} rows={5} />
      </Section>
    </fieldset>
  );
}

function PreviewTab({ webinarId }: { webinarId: string }) {
  const [detail, setDetail] = useState<WebinarPublicDetail | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    adminWebinars.preview(webinarId).then(setDetail).catch((err) => setError(errorMessage(err, 'The preview could not be loaded.')));
  }, [webinarId]);
  if (error) return <InlineAlert variant="error">{error}</InlineAlert>;
  if (!detail) return <p className="text-sm text-admin-fg-muted">Loading…</p>;
  return <WebinarDetailView detail={detail} />;
}

/** Admin > Webinars > one webinar: every owner-controlled setting, the lifecycle, Zoom, emails, registrants and attendance. */
export function WebinarWorkspace({ id }: { id: string }) {
  const router = useRouter();
  const { user } = useAuth();
  const canManage = hasPermission(user?.adminPermissions, AdminPermission.WebinarsManage);
  const canPeople = hasPermission(user?.adminPermissions, AdminPermission.WebinarsRegistrants);
  const [webinar, setWebinar] = useState<WebinarAdminView | null>(null);
  const [form, setForm] = useState<FormState | null>(null);
  const [baseline, setBaseline] = useState('');
  const [readiness, setReadiness] = useState<WebinarReadiness | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<'unpublish' | 'archive' | null>(null);

  const apply = useCallback((next: WebinarAdminView) => {
    const nextForm = toForm(next);
    setWebinar(next);
    setForm(nextForm);
    setBaseline(JSON.stringify(nextForm));
  }, []);

  const reload = useCallback(() => {
    adminWebinars.get(id).then(apply).catch((err) => setError(errorMessage(err, 'The webinar could not be loaded.')));
  }, [id, apply]);

  useEffect(() => {
    reload();
    adminWebinars.readiness().then(setReadiness).catch(() => setReadiness(null));
  }, [reload]);

  const dirty = form !== null && JSON.stringify(form) !== baseline;
  const set = useCallback<SetField>((key, value) => setForm((current) => (current ? { ...current, [key]: value } : current)), []);
  const buildInput = useCallback((): WebinarInput | null => {
    if (!form) return null;
    try {
      return toInput(form);
    } catch {
      return null;
    }
  }, [form]);

  async function save(): Promise<boolean> {
    if (!form || !webinar) return false;
    let input: WebinarInput;
    try {
      input = toInput(form);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Check the form.', { id: 'webinar-save' });
      return false;
    }

    setBusy('save');
    try {
      apply(await adminWebinars.update(webinar.id, input));
      toast.success('Saved.', { id: 'webinar-save' });
      return true;
    } catch (err) {
      toast.error(errorMessage(err, 'The webinar could not be saved.'), { id: 'webinar-save' });
      return false;
    } finally {
      setBusy(null);
    }
  }

  async function lifecycle(name: string, action: () => Promise<WebinarAdminView>, success: string) {
    if (dirty && !(await save())) {
      setConfirm(null);
      return;
    }

    setBusy(name);
    try {
      apply(await action());
      toast.success(success, { id: 'webinar-lifecycle' });
    } catch (err) {
      toast.error(errorMessage(err, 'That did not work.'), { id: 'webinar-lifecycle' });
    } finally {
      setBusy(null);
      setConfirm(null);
    }
  }

  async function duplicate() {
    if (!webinar) return;
    setBusy('duplicate');
    try {
      const copy = await adminWebinars.duplicate(webinar.id);
      toast.success('Duplicated as a new draft.', { id: 'webinar-lifecycle' });
      router.push(`${WEBINARS_PATH}/${encodeURIComponent(copy.id)}`);
    } catch (err) {
      toast.error(errorMessage(err, 'The webinar could not be duplicated.'), { id: 'webinar-lifecycle' });
    } finally {
      setBusy(null);
    }
  }

  async function onImage(kind: 'poster' | 'speaker', file: File | null) {
    if (!webinar) return;
    setBusy('image');
    try {
      const next = file ? await adminWebinars.uploadImage(webinar.id, kind, file) : await adminWebinars.removeImage(webinar.id, kind);
      // Keep unsaved edits: only the server state (with the new image) is refreshed.
      setWebinar(next);
      toast.success(file ? 'Image uploaded.' : 'Image removed.', { id: 'webinar-image' });
    } catch (err) {
      toast.error(errorMessage(err, 'The image could not be saved.'), { id: 'webinar-image' });
    } finally {
      setBusy(null);
    }
  }

  if (!user) return null;
  if (!canManage && !canPeople) {
    return <AdminPageShell><InlineAlert variant="error">You need the webinars:manage or webinars:registrants permission.</InlineAlert></AdminPageShell>;
  }

  if (error) return <AdminPageShell><InlineAlert variant="error">{error}</InlineAlert></AdminPageShell>;
  if (!webinar || !form) return <AdminPageShell><p className="text-sm text-admin-fg-muted">Loading…</p></AdminPageShell>;

  const phase = labelOf(PHASE_LABEL, webinar.phase);
  const blocking = webinar.issues.filter((i) => i.blocking);
  const warnings = webinar.issues.filter((i) => !i.blocking);
  const readOnly = !canManage || webinar.status === 'archived';

  const tabs: HubTab[] = [
    { id: 'content', label: 'Content', render: () => <ContentTab form={form} set={set} webinar={webinar} readiness={readiness} disabled={readOnly} onImage={(k, f) => void onImage(k, f)} /> },
    {
      id: 'schedule',
      label: 'Schedule & registration',
      render: () => (
        <div className="space-y-4">
          <ScheduleTab form={form} set={set} webinar={webinar} disabled={readOnly} />
          {webinar.status !== 'draft' ? <RescheduleAndCancel webinar={webinar} disabled={readOnly} onSaved={apply} /> : null}
        </div>
      ),
    },
    { id: 'zoom', label: 'Zoom', render: () => <WebinarZoomPanel webinar={webinar} readiness={readiness} canManage={canManage} onSaved={apply} /> },
    { id: 'email', label: 'Emails', render: () => <EmailTab form={form} set={set} webinar={webinar} readiness={readiness} disabled={readOnly} buildInput={buildInput} /> },
    { id: 'post', label: 'Replay & notes', render: () => <PostEventTab form={form} set={set} disabled={readOnly} /> },
    {
      id: 'registrants',
      label: `Registrants (${webinar.counts.registered})`,
      permissions: [AdminPermission.WebinarsRegistrants],
      render: () => <WebinarRegistrants webinarId={webinar.id} slug={webinar.slug} canAct={canPeople} onChanged={reload} />,
    },
    { id: 'report', label: 'Report', render: () => <WebinarReportPanel webinarId={webinar.id} canSync={canPeople} onSynced={reload} /> },
    { id: 'messages', label: 'Send log', permissions: [AdminPermission.WebinarsRegistrants], render: () => <WebinarMessageLog webinarId={webinar.id} canRetry={canPeople} /> },
    { id: 'preview', label: 'Preview', render: () => <PreviewTab webinarId={webinar.id} /> },
    { id: 'audit', label: 'Audit', render: () => <WebinarAuditLog webinarId={webinar.id} /> },
  ];

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Webinars"
        title={webinar.title}
        description={`${webinar.localStartText} · ${webinar.durationMinutes} min · ${webinar.counts.registered} registered${webinar.capacity ? ` of ${webinar.capacity}` : ''}`}
        icon={<Presentation aria-hidden className="h-5 w-5" />}
        breadcrumbs={[{ label: 'Admin', href: '/admin' }, { label: 'Webinars', href: WEBINARS_PATH }, { label: webinar.title }]}
        actions={
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant={phase.tone}>{phase.label}</Badge>
            {canManage && !readOnly ? (
              <Button startIcon={<Save className="h-4 w-4" />} loading={busy === 'save'} disabled={!dirty || busy !== null} onClick={() => void save()}>
                {dirty ? 'Save changes' : 'Saved'}
              </Button>
            ) : null}
            {canManage && webinar.status === 'draft' ? (
              <Button variant="secondary" startIcon={<Eye className="h-4 w-4" />} loading={busy === 'publish'} disabled={busy !== null || blocking.length > 0}
                onClick={() => void lifecycle('publish', () => adminWebinars.publish(webinar.id), 'Published. The webinar is now on /webinars.')}>
                Publish
              </Button>
            ) : null}
            {canManage && webinar.status === 'published' && webinar.phase !== 'completed' ? (
              <Button variant="outline" startIcon={<EyeOff className="h-4 w-4" />} disabled={busy !== null} onClick={() => setConfirm('unpublish')}>Unpublish</Button>
            ) : null}
            {canManage ? (
              <Button variant="outline" startIcon={<Copy className="h-4 w-4" />} loading={busy === 'duplicate'} disabled={busy !== null} onClick={() => void duplicate()}>Duplicate</Button>
            ) : null}
            {canManage && webinar.status !== 'archived' && webinar.phase !== 'upcoming' && webinar.phase !== 'live' ? (
              <Button variant="ghost" startIcon={<Archive className="h-4 w-4" />} disabled={busy !== null} onClick={() => setConfirm('archive')}>Archive</Button>
            ) : null}
            {canManage && webinar.status === 'archived' ? (
              <Button variant="ghost" loading={busy === 'restore'} onClick={() => void lifecycle('restore', () => adminWebinars.restore(webinar.id), 'Restored.')}>Restore</Button>
            ) : null}
            {webinar.status === 'published' || webinar.status === 'cancelled' ? (
              <Button asChild variant="ghost">
                <a href={`/webinars/${webinar.slug}`} target="_blank" rel="noopener noreferrer"><ExternalLink className="h-4 w-4" aria-hidden="true" /> Public page</a>
              </Button>
            ) : null}
          </div>
        }
      />

      {dirty ? <InlineAlert variant="warning" className="mb-3">You have unsaved changes.</InlineAlert> : null}
      {webinar.status === 'cancelled' ? (
        <InlineAlert variant="error" className="mb-3">Cancelled {formatLondon(webinar.cancelledAt)}{webinar.cancellationReason ? `: ${webinar.cancellationReason}` : ''}.</InlineAlert>
      ) : null}
      {blocking.length > 0 ? (
        <InlineAlert variant="error" className="mb-2" title={webinar.status === 'draft' ? 'Before you can publish' : 'Needs attention'}>
          <ul className="list-disc ps-5">{blocking.map((i) => <li key={`${i.code}-${i.message}`}>{i.message}</li>)}</ul>
        </InlineAlert>
      ) : null}
      {warnings.length > 0 ? (
        <InlineAlert variant="warning" className="mb-4" title="Check">
          <ul className="list-disc ps-5">{warnings.map((i) => <li key={`${i.code}-${i.message}`}>{i.message}</li>)}</ul>
        </InlineAlert>
      ) : null}

      <Suspense fallback={null}>
        <HubTabs tabs={tabs} />
      </Suspense>

      <BillingConfirmDialog
        open={confirm !== null}
        title={confirm === 'unpublish' ? 'Unpublish this webinar?' : 'Archive this webinar?'}
        description={confirm === 'unpublish'
          ? `The public page and registration close at once, and the ${webinar.counts.registered} registered people cannot join from their links until you publish again. Nobody is emailed.`
          : 'It leaves every list and the public directory. Registrations and reports are kept. You can restore it later.'}
        confirmLabel={confirm === 'unpublish' ? 'Unpublish' : 'Archive'}
        variant="warning"
        loading={busy !== null}
        onConfirm={() => void (confirm === 'unpublish'
          ? lifecycle('unpublish', () => adminWebinars.unpublish(webinar.id), 'Unpublished.')
          : lifecycle('archive', () => adminWebinars.archive(webinar.id), 'Archived.'))}
        onCancel={() => setConfirm(null)}
      />
    </AdminPageShell>
  );
}
