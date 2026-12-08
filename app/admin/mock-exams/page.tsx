'use client';

import { Suspense, useCallback, useEffect, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { ExternalLink, GraduationCap, RefreshCw } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { BillingConfirmDialog } from '@/components/admin/billing/confirm-dialog';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { errorMessage, formatLondon } from '@/components/admin/marketing/email-campaigns/shared';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Checkbox } from '@/components/admin/ui/checkbox';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { PageHeader } from '@/components/admin/ui/page-header';
import { Textarea } from '@/components/admin/ui/textarea';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  adminMockExams,
  ASSESSMENT_STATE_LABEL,
  BOOKING_STATUS_LABEL,
  KIND_LABEL,
  labelOf,
  RELEASE_MODE_LABEL,
  ROUTE_LABEL,
  SET_STATUS_LABEL,
  SITTING_STATE_LABEL,
  type MockExamAssessmentQueueItem,
  type MockExamAvailability,
  type MockExamCalendar,
  type MockExamEntitlementKind,
  type MockExamLedger,
  type MockExamMentorInput,
  type MockExamMentorList,
  type MockExamOverview,
  type MockExamProductInput,
  type MockExamProducts,
  type MockExamProductStatus,
  type MockExamScoringSelfCheck,
  type MockExamSetAction,
  type MockExamSetDetail,
  type MockExamSetList,
  type MockExamSittingRow,
} from '@/lib/api/admin-mock-exams';
import { useProfessions } from '@/lib/hooks/use-professions';

const BASE = '/admin/mock-exams';
const TUNABLES_PATH = '/admin/settings/tunables';
const fmt = formatLondon;
const sittingHref = (id: string) => `${BASE}/sittings/${encodeURIComponent(id)}`;
const assessmentHref = (id: string) => `${BASE}/assessments/${encodeURIComponent(id)}`;
const DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

// ── Small shared pieces ────────────────────────────────────────────────────

function Section({ title, description, actions, children }: { title: string; description?: ReactNode; actions?: ReactNode; children: ReactNode }) {
  return (
    <section className="space-y-3 rounded-lg border border-admin-border p-4">
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div>
          <h2 className="text-sm font-semibold text-admin-fg-default">{title}</h2>
          {description ? <p className="mt-0.5 text-xs text-admin-fg-muted">{description}</p> : null}
        </div>
        {actions ? <div className="flex flex-wrap items-center gap-2">{actions}</div> : null}
      </div>
      {children}
    </section>
  );
}

function Table({ caption, head, children, empty, colSpan }: { caption: string; head: string[]; children: ReactNode; empty?: string | null; colSpan?: number }) {
  return (
    <div className="overflow-x-auto rounded-lg border border-admin-border">
      <table className="w-full min-w-[640px] text-sm">
        <caption className="sr-only">{caption}</caption>
        <thead className="bg-admin-bg-subtle text-left text-xs text-admin-fg-muted">
          <tr>{head.map((h) => <th key={h} className="p-2 font-medium">{h}</th>)}</tr>
        </thead>
        <tbody>
          {children}
          {empty ? <tr><td className="p-3 text-admin-fg-muted" colSpan={colSpan ?? head.length}>{empty}</td></tr> : null}
        </tbody>
      </table>
    </div>
  );
}

function State({ map, value }: { map: Parameters<typeof labelOf>[0]; value: string | null | undefined }) {
  const item = labelOf(map, value);
  return <Badge variant={item.tone} size="sm">{item.label}</Badge>;
}

function Loading({ error }: { error: string | null }) {
  return error ? <InlineAlert variant="error">{error}</InlineAlert> : <p className="text-sm text-admin-fg-muted">Loading…</p>;
}

/** Run an admin call with a toast; returns the result or null on failure. */
async function run<T>(key: string, call: () => Promise<T>, success: string, failure = 'The action failed.'): Promise<T | null> {
  try {
    const result = await call();
    toast.success(success, { id: `mock-exams-${key}` });
    return result;
  } catch (err) {
    toast.error(errorMessage(err, failure), { id: `mock-exams-${key}` });
    return null;
  }
}

function ProfessionPicker({ value, onChange, disabled }: { value: string[]; onChange: (next: string[]) => void; disabled?: boolean }) {
  const { options } = useProfessions();
  const all = [...options, ...value.filter((v) => !options.some((o) => o.value === v)).map((v) => ({ value: v, label: v }))];
  return (
    <fieldset className="space-y-1">
      <legend className="text-sm font-medium text-admin-fg-default">Professions</legend>
      <div className="flex flex-wrap gap-x-4 gap-y-1">
        {all.map((o) => (
          <Checkbox
            key={o.value}
            label={o.label}
            checked={value.includes(o.value)}
            disabled={disabled}
            onCheckedChange={(checked) => onChange(checked === true ? [...value, o.value] : value.filter((v) => v !== o.value))}
          />
        ))}
      </div>
    </fieldset>
  );
}

function ReleaseMode({ mode }: { mode: string }) {
  return (
    <InlineAlert variant={mode === 'public' ? 'success' : 'info'} title={`Release mode: ${labelOf(RELEASE_MODE_LABEL, mode).label}`}>
      Changed on{' '}
      <Link href={TUNABLES_PATH} className="font-semibold underline">Admin &gt; Settings &gt; All backend tunables</Link>{' '}
      (search &quot;Mock Exams&quot;: <code>mockexams.release_mode</code> and the staff test list <code>mockexams.staff_emails</code>; system administrators only).
      Public launch needs the owner&apos;s written approval.
    </InlineAlert>
  );
}

// ── Overview ───────────────────────────────────────────────────────────────

function OverviewTab() {
  const [data, setData] = useState<MockExamOverview | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    adminMockExams.overview().then(setData).catch((err) => setError(errorMessage(err, 'The overview could not be loaded.')));
  }, []);

  if (!data) return <Loading error={error} />;
  const failedEmails = data.messages.find((m) => m.status === 'failed')?.count ?? 0;
  const queuedEmails = data.messages.filter((m) => m.status === 'queued' || m.status === 'sending').reduce((n, m) => n + m.count, 0);
  const sla = data.sla.sla;
  return (
    <div className="space-y-5">
      <ReleaseMode mode={data.releaseMode} />
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <KpiTile label="Human assessments open" value={data.queue.pendingHuman} href={`${BASE}?tab=assessments`}
          hint={data.queue.oldestDueAt ? `Oldest due ${fmt(data.queue.oldestDueAt)}` : 'Queue empty'} />
        <KpiTile label="Overdue assessments" value={data.queue.overdueHuman} tone={data.queue.overdueHuman > 0 ? 'danger' : 'default'} href={`${BASE}?tab=assessments`} />
        <KpiTile label="Appointments not confirmed" value={data.bookings.awaitingCompletion} tone={data.bookings.awaitingCompletion > 0 ? 'warning' : 'default'}
          hint="Ended over 30 min ago, still open" />
        <KpiTile label="Failed emails" value={failedEmails} tone={failedEmails > 0 ? 'danger' : 'default'} hint={`${queuedEmails} queued`} />
        <KpiTile label="Zoom problems" value={data.bookings.zoomFailures} tone={data.bookings.zoomFailures > 0 ? 'danger' : 'default'}
          hint={`${data.bookings.upcoming} upcoming appointments`} />
      </div>
      <p className="text-xs text-admin-fg-muted">
        Failed emails and Zoom problems are fixed on each sitting (Sittings tab &gt; open a Mock): resend the message or set the meeting link manually.
      </p>
      <div className="grid gap-4 lg:grid-cols-2">
        <Section title="Sittings by state">
          <Table caption="Sittings by state" head={['State', 'Sittings']} empty={data.sittings.length === 0 ? 'No sittings yet.' : null}>
            {data.sittings.map((row) => (
              <tr key={row.state} className="border-t border-admin-border">
                <td className="p-2"><State map={SITTING_STATE_LABEL} value={row.state} /></td>
                <td className="p-2 tabular-nums">{row.count}</td>
              </tr>
            ))}
          </Table>
        </Section>
        <Section title="Sections being scored" description="Submitted components waiting for an automatic or human score.">
          <Table caption="Sections being scored" head={['Component : route', 'Waiting', 'Overdue']} empty={data.queue.assessing.length === 0 ? 'Nothing is waiting.' : null}>
            {data.queue.assessing.map((row) => (
              <tr key={row.key} className="border-t border-admin-border">
                <td className="p-2">{row.key}</td>
                <td className="p-2 tabular-nums">{row.count}</td>
                <td className="p-2 tabular-nums">{row.overdue > 0 ? <Badge variant="danger" size="sm">{row.overdue}</Badge> : 0}</td>
              </tr>
            ))}
          </Table>
        </Section>
      </div>
      <Section title="Content inventory" description={`Full Mocks sold and not yet sat: ${data.inventory.unsatFullMocks}. Each sitting needs an unseen published set for the candidate's profession.`}>
        <InventoryTable inventory={data.inventory} />
      </Section>
      <Section title="Service levels and Speaking policy" description="Edited on Admin > Settings > All backend tunables (Mock Exams).">
        <ul className="grid gap-1 text-sm sm:grid-cols-2">
          <li>Standard Writing: {sla.standardWritingMinutes} min</li>
          <li>Personal Writing: {sla.personalWritingHours} h</li>
          <li>Live Virtual Patient Speaking: {sla.virtualSpeakingMinutes} min</li>
          <li>Real Mentor Speaking: {sla.mentorSpeakingMinutes} min after the appointment ends</li>
          <li>Reschedules per appointment: {data.sla.rescheduleLimit} (cut-off {data.sla.rescheduleMinNoticeHours} h before)</li>
          <li>No-show handling: {data.sla.noShowPolicy} · policy {data.sla.version}</li>
        </ul>
      </Section>
      <ScoringSelfCheck />
    </div>
  );
}

/** Admin-click check of every 0-500 score/grade mapping and of every published result's single score record. */
function ScoringSelfCheck() {
  const [result, setResult] = useState<MockExamScoringSelfCheck | null>(null);
  const [busy, setBusy] = useState(false);
  return (
    <Section
      title="Scoring self-check"
      description="Checks every Listening/Reading raw score, every 0-500 score and its grade against the approved scoring, and that each published Mock shows the same figures on the dashboard, e-mail and Statement PDF. Read-only."
      actions={
        <Button size="sm" variant="outline" loading={busy} onClick={async () => {
          setBusy(true);
          const r = await run('scoring-self-check', () => adminMockExams.scoringSelfCheck(), 'Scoring self-check finished.');
          if (r) setResult(r);
          setBusy(false);
        }}>
          Run check
        </Button>
      }
    >
      {result ? (
        <ul className="space-y-1 text-sm">
          {result.checks.map((c) => (
            <li key={c.check} className="flex items-start gap-2">
              <Badge variant={c.pass ? 'success' : 'danger'} size="sm">{c.pass ? 'Pass' : 'Fail'}</Badge>
              <span><span className="font-medium">{c.check}.</span> <span className="text-admin-fg-muted">{c.detail}</span></span>
            </li>
          ))}
        </ul>
      ) : (
        <p className="text-xs text-admin-fg-muted">Not run yet.</p>
      )}
    </Section>
  );
}

function InventoryTable({ inventory }: { inventory: MockExamOverview['inventory'] }) {
  return (
    <Table caption="Inventory by profession" head={['Profession', 'Published sets (assignable)', 'Changed since approval', 'In pipeline']}
      empty={inventory.professions.length === 0 ? 'No sets imported yet.' : null}>
      {inventory.professions.map((row) => (
        <tr key={row.profession} className="border-t border-admin-border">
          <td className="p-2">{row.profession}</td>
          <td className="p-2 tabular-nums">{row.published === 0 ? <Badge variant="danger" size="sm">0</Badge> : row.published}</td>
          <td className="p-2 tabular-nums">{row.drifted > 0 ? <Badge variant="warning" size="sm">{row.drifted}</Badge> : 0}</td>
          <td className="p-2 tabular-nums">{row.inPipeline}</td>
        </tr>
      ))}
    </Table>
  );
}

// ── Sittings ───────────────────────────────────────────────────────────────

function SittingsTab() {
  const [filter, setFilter] = useState({ state: '', q: '', n: 0 });
  const [search, setSearch] = useState('');
  const [rows, setRows] = useState<MockExamSittingRow[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    setLoading(true);
    setError(null);
    adminMockExams.sittings(filter.state || undefined, filter.q || undefined)
      .then((r) => { if (live) setRows(r); })
      .catch((err) => { if (live) setError(errorMessage(err, 'The sittings could not be loaded.')); })
      .finally(() => { if (live) setLoading(false); });
    return () => { live = false; };
  }, [filter]);

  return (
    <div className="space-y-4">
      <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); setFilter((f) => ({ ...f, q: search.trim(), n: f.n + 1 })); }}>
        <NativeSelect label="State" value={filter.state} onChange={(e) => setFilter((f) => ({ ...f, state: e.target.value }))}
          options={[{ value: '', label: 'Any state' }, ...Object.entries(SITTING_STATE_LABEL).map(([value, v]) => ({ value, label: v.label }))]} />
        <Input label="Reference, sitting id, user id or exact e-mail" value={search} onChange={(e) => setSearch(e.target.value)} wrapperClassName="min-w-[18rem]" />
        <Button type="submit" size="sm" variant="ghost" startIcon={<RefreshCw className="h-3.5 w-3.5" />} loading={loading}>Search / refresh</Button>
      </form>
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      <Table caption="Sittings" head={['Mock', 'Candidate', 'Profession', 'State', 'Routes', 'Set', 'Created', 'Started', 'Completed']}
        empty={!loading && rows.length === 0 ? 'No sittings match.' : null}>
        {rows.map((row) => (
          <tr key={row.id} className="border-t border-admin-border">
            <td className="p-2"><Link href={sittingHref(row.id)} className="font-semibold hover:underline">{row.reference}</Link></td>
            <td className="p-2"><span className="block">{row.candidate ?? '-'}</span><span className="text-xs text-admin-fg-muted">{row.email ?? ''}</span></td>
            <td className="p-2">{row.profession}</td>
            <td className="p-2"><State map={SITTING_STATE_LABEL} value={row.state} /></td>
            <td className="p-2 text-xs">{ROUTE_LABEL[row.writingRoute] ?? row.writingRoute}<br />{ROUTE_LABEL[row.speakingRoute] ?? row.speakingRoute}</td>
            <td className="p-2 text-xs">{row.set}</td>
            <td className="p-2 whitespace-nowrap text-xs">{fmt(row.createdAt)}</td>
            <td className="p-2 whitespace-nowrap text-xs">{fmt(row.startedAt)}</td>
            <td className="p-2 whitespace-nowrap text-xs">{fmt(row.completedAt)}</td>
          </tr>
        ))}
      </Table>
      <p className="text-xs text-admin-fg-muted">Newest 300 shown.</p>
    </div>
  );
}

// ── Assessments ────────────────────────────────────────────────────────────

function AssessmentsTab() {
  const [filter, setFilter] = useState({ component: '', includePublished: false, n: 0 });
  const [items, setItems] = useState<MockExamAssessmentQueueItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    setLoading(true);
    setError(null);
    adminMockExams.assessments(filter.component || undefined, filter.includePublished)
      .then((r) => { if (live) setItems(r.items); })
      .catch((err) => { if (live) setError(errorMessage(err, 'The assessment queue could not be loaded.')); })
      .finally(() => { if (live) setLoading(false); });
    return () => { live = false; };
  }, [filter]);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end gap-3">
        <NativeSelect label="Component" value={filter.component} onChange={(e) => setFilter((f) => ({ ...f, component: e.target.value }))}
          options={[{ value: '', label: 'Writing and Speaking' }, { value: 'writing', label: 'Personal Writing' }, { value: 'speaking', label: 'Real Mentor Speaking' }]} />
        <Checkbox label="Include published" checked={filter.includePublished} onCheckedChange={(v) => setFilter((f) => ({ ...f, includePublished: v === true }))} />
        <Button type="button" size="sm" variant="ghost" startIcon={<RefreshCw className="h-3.5 w-3.5" />} loading={loading}
          onClick={() => setFilter((f) => ({ ...f, n: f.n + 1 }))}>Refresh</Button>
      </div>
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      <Table caption="Assessment queue" head={['Mock', 'Candidate', 'Component', 'State', 'Submitted', 'Due', 'Draft saved', 'Published', '']}
        empty={!loading && items.length === 0 ? 'Nothing in the queue.' : null}>
        {items.map((a) => (
          <tr key={a.id} className="border-t border-admin-border">
            <td className="p-2 font-semibold">{a.reference ?? '-'}<span className="block text-xs font-normal text-admin-fg-muted">{a.profession ?? ''}</span></td>
            <td className="p-2">{a.candidate}</td>
            <td className="p-2 text-xs">{ROUTE_LABEL[a.route] ?? `${a.component} (${a.route})`}</td>
            <td className="p-2"><State map={ASSESSMENT_STATE_LABEL} value={a.state} /></td>
            <td className="p-2 whitespace-nowrap text-xs">{fmt(a.submittedAt)}</td>
            <td className="p-2 whitespace-nowrap text-xs">
              {fmt(a.dueAt)}
              {a.state !== 'published' ? (
                <span className="block">{a.overdue ? <Badge variant="danger" size="sm">Overdue {Math.abs(a.minutesLeft)} min</Badge> : `${a.minutesLeft} min left`}</span>
              ) : null}
            </td>
            <td className="p-2 whitespace-nowrap text-xs">{fmt(a.draftSavedAt)}</td>
            <td className="p-2 whitespace-nowrap text-xs">{fmt(a.publishedAt)}</td>
            <td className="p-2"><Link href={assessmentHref(a.id)} className="font-semibold text-admin-primary hover:underline">Open</Link></td>
          </tr>
        ))}
      </Table>
    </div>
  );
}

// ── Mentors & calendar ─────────────────────────────────────────────────────

function MentorsTab() {
  const [data, setData] = useState<MockExamMentorList | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [editing, setEditing] = useState<(MockExamMentorInput & { existing: boolean }) | null>(null);
  const [saving, setSaving] = useState(false);
  const [selected, setSelected] = useState<string | null>(null);

  const load = useCallback(() => {
    adminMockExams.mentors().then((r) => { setData(r); setError(null); }).catch((err) => setError(errorMessage(err, 'The mentors could not be loaded.')));
  }, []);
  useEffect(load, [load]);

  async function save() {
    if (!editing) return;
    setSaving(true);
    const input = { expertUserId: editing.expertUserId, displayName: editing.displayName, professions: editing.professions, isActive: editing.isActive };
    const ok = await run('mentor', () => adminMockExams.saveMentor(input), 'Mentor saved.', 'The mentor could not be saved.');
    setSaving(false);
    if (ok) { setEditing(null); load(); }
  }

  if (!data) return <Loading error={error} />;
  const names = new Map(data.mentors.map((m) => [m.id, m.displayName] as const));
  return (
    <div className="space-y-5">
      <Section title="Real Speaking Mentors"
        description="A mentor is an expert (tutor) account. Weekly hours and blocked times live on the mentor's private-speaking calendar, so a mentor who also gives private sessions can never be double-booked."
        actions={<Button size="sm" onClick={() => setEditing({ expertUserId: '', displayName: '', professions: [], isActive: true, existing: false })}>Add mentor</Button>}>
        <Table caption="Mentors" head={['Mentor', 'Professions', 'Time zone', 'Status', 'Upcoming', '']} empty={data.mentors.length === 0 ? 'No mentors yet.' : null}>
          {data.mentors.map((m) => (
            <tr key={m.id} className="border-t border-admin-border">
              <td className="p-2"><span className="block font-semibold">{m.displayName}</span><span className="text-xs text-admin-fg-muted">{m.email ?? m.expertUserId}</span></td>
              <td className="p-2 text-xs">{m.professions.join(', ') || '-'}</td>
              <td className="p-2 text-xs">{m.timezone ?? '-'}</td>
              <td className="p-2">
                <Badge variant={m.isActive ? 'success' : 'default'} size="sm">{m.isActive ? 'Active' : 'Inactive'}</Badge>
                {!m.expertActive ? <Badge variant="warning" size="sm" className="ms-1">Expert account off</Badge> : null}
              </td>
              <td className="p-2 tabular-nums">{m.upcomingBookings}</td>
              <td className="p-2">
                <div className="flex gap-1">
                  <Button size="sm" variant="ghost" onClick={() => setEditing({ expertUserId: m.expertUserId, displayName: m.displayName, professions: m.professions, isActive: m.isActive, existing: true })}>Edit</Button>
                  <Button size="sm" variant={selected === m.id ? 'secondary' : 'ghost'} onClick={() => setSelected(selected === m.id ? null : m.id)}>Availability</Button>
                </div>
              </td>
            </tr>
          ))}
        </Table>
      </Section>

      {editing ? (
        <Section title={editing.existing ? `Edit ${editing.displayName}` : 'Add a mentor'}>
          <div className="grid gap-3 sm:grid-cols-2">
            <NativeSelect label="Expert (tutor) account" value={editing.expertUserId} disabled={editing.existing}
              onChange={(e) => setEditing({ ...editing, expertUserId: e.target.value })}
              options={[{ value: '', label: 'Choose an expert…' }, ...data.experts.map((x) => ({ value: x.id, label: `${x.displayName} (${x.email})` }))]} />
            <Input label="Display name (blank = the expert's name)" value={editing.displayName} maxLength={128}
              onChange={(e) => setEditing({ ...editing, displayName: e.target.value })} />
          </div>
          <ProfessionPicker value={editing.professions} onChange={(professions) => setEditing({ ...editing, professions })} />
          <Checkbox label="Active (offered to candidates for booking)" checked={editing.isActive} onCheckedChange={(v) => setEditing({ ...editing, isActive: v === true })} />
          <div className="flex gap-2">
            <Button size="sm" loading={saving} disabled={!editing.expertUserId} onClick={() => void save()}>Save mentor</Button>
            <Button size="sm" variant="ghost" onClick={() => setEditing(null)}>Cancel</Button>
          </div>
        </Section>
      ) : null}

      {selected ? <AvailabilityPanel key={selected} mentorId={selected} name={names.get(selected) ?? ''} /> : null}

      <CalendarPanel names={names} />
    </div>
  );
}

function AvailabilityPanel({ mentorId, name }: { mentorId: string; name: string }) {
  const [data, setData] = useState<MockExamAvailability | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [timezone, setTimezone] = useState('');
  const [rule, setRule] = useState({ dayOfWeek: '1', startTime: '09:00', endTime: '17:00', effectiveFrom: '', effectiveTo: '' });
  const [override, setOverride] = useState({ date: '', type: 'blocked' as 'blocked' | 'extra', startTime: '', endTime: '', reason: '' });

  useEffect(() => {
    adminMockExams.availability(mentorId)
      .then((r) => { setData(r); setTimezone(r.timezone); })
      .catch((err) => setError(errorMessage(err, 'The availability could not be loaded.')));
  }, [mentorId]);

  async function apply(key: string, call: () => Promise<MockExamAvailability>, success: string) {
    setBusy(key);
    const next = await run(key, call, success);
    setBusy(null);
    if (next) setData(next);
    return next !== null;
  }

  if (!data) return <Loading error={error} />;
  return (
    <Section title={`Availability: ${name}`}
      description={`Times are in the mentor's time zone (${data.timezone}).${data.sharedWithPrivateSpeaking ? ' This calendar is also used for private Speaking sessions.' : ''} Removing hours never cancels a booked appointment.`}>
      <div className="flex flex-wrap items-end gap-2">
        <Input label="Time zone (IANA, e.g. Europe/London)" value={timezone} onChange={(e) => setTimezone(e.target.value)} wrapperClassName="min-w-[16rem]" />
        <Button size="sm" variant="secondary" loading={busy === 'tz'} disabled={!timezone.trim() || timezone === data.timezone}
          onClick={() => void apply('tz', () => adminMockExams.setTimezone(mentorId, timezone.trim()), 'Time zone saved.')}>Save time zone</Button>
      </div>

      <h3 className="pt-2 text-xs font-semibold uppercase text-admin-fg-muted">Weekly hours</h3>
      <Table caption="Weekly hours" head={['Day', 'From', 'To', 'Effective from', 'Effective to', '']} empty={data.rules.length === 0 ? 'No weekly hours.' : null}>
        {data.rules.map((r) => (
          <tr key={r.id} className="border-t border-admin-border">
            <td className="p-2">{DAYS[r.dayOfWeek] ?? r.dayOfWeek}</td>
            <td className="p-2 tabular-nums">{r.startTime}</td>
            <td className="p-2 tabular-nums">{r.endTime}</td>
            <td className="p-2 text-xs">{r.effectiveFrom ?? '-'}</td>
            <td className="p-2 text-xs">{r.effectiveTo ?? '-'}</td>
            <td className="p-2"><Button size="sm" variant="ghost" loading={busy === `rule-${r.id}`}
              onClick={() => void apply(`rule-${r.id}`, () => adminMockExams.deleteRule(mentorId, r.id), 'Hours removed.')}>Remove</Button></td>
          </tr>
        ))}
      </Table>
      <form className="grid gap-2 sm:grid-cols-3 lg:grid-cols-6 lg:items-end" onSubmit={(e) => {
        e.preventDefault();
        void apply('rule', () => adminMockExams.addRule(mentorId, {
          dayOfWeek: Number(rule.dayOfWeek), startTime: rule.startTime, endTime: rule.endTime,
          effectiveFrom: rule.effectiveFrom || null, effectiveTo: rule.effectiveTo || null,
        }), 'Hours added.');
      }}>
        <NativeSelect label="Day" value={rule.dayOfWeek} onChange={(e) => setRule({ ...rule, dayOfWeek: e.target.value })}
          options={DAYS.map((d, i) => ({ value: String(i), label: d }))} />
        <Input type="time" label="From" value={rule.startTime} onChange={(e) => setRule({ ...rule, startTime: e.target.value })} required />
        <Input type="time" label="To" value={rule.endTime} onChange={(e) => setRule({ ...rule, endTime: e.target.value })} required />
        <Input type="date" label="Effective from (optional)" value={rule.effectiveFrom} onChange={(e) => setRule({ ...rule, effectiveFrom: e.target.value })} />
        <Input type="date" label="Effective to (optional)" value={rule.effectiveTo} onChange={(e) => setRule({ ...rule, effectiveTo: e.target.value })} />
        <Button type="submit" size="sm" variant="secondary" loading={busy === 'rule'}>Add hours</Button>
      </form>

      <h3 className="pt-2 text-xs font-semibold uppercase text-admin-fg-muted">Blocked times and extra hours</h3>
      <Table caption="Overrides" head={['Date', 'Type', 'From', 'To', 'Reason', '']} empty={data.overrides.length === 0 ? 'None.' : null}>
        {data.overrides.map((o) => (
          <tr key={o.id} className="border-t border-admin-border">
            <td className="p-2">{o.date}</td>
            <td className="p-2"><Badge variant={o.type === 'blocked' ? 'warning' : 'info'} size="sm">{o.type === 'blocked' ? 'Blocked' : 'Extra hours'}</Badge></td>
            <td className="p-2 tabular-nums">{o.startTime ?? 'All day'}</td>
            <td className="p-2 tabular-nums">{o.endTime ?? ''}</td>
            <td className="p-2 text-xs">{o.reason ?? ''}</td>
            <td className="p-2"><Button size="sm" variant="ghost" loading={busy === `ov-${o.id}`}
              onClick={() => void apply(`ov-${o.id}`, () => adminMockExams.deleteOverride(mentorId, o.id), 'Removed.')}>Remove</Button></td>
          </tr>
        ))}
      </Table>
      <form className="grid gap-2 sm:grid-cols-3 lg:grid-cols-6 lg:items-end" onSubmit={(e) => {
        e.preventDefault();
        void apply('override', () => adminMockExams.addOverride(mentorId, {
          date: override.date, type: override.type, startTime: override.startTime || null, endTime: override.endTime || null, reason: override.reason.trim() || null,
        }), 'Saved.');
      }}>
        <Input type="date" label="Date" value={override.date} onChange={(e) => setOverride({ ...override, date: e.target.value })} required />
        <NativeSelect label="Type" value={override.type} onChange={(e) => setOverride({ ...override, type: e.target.value as 'blocked' | 'extra' })}
          options={[{ value: 'blocked', label: 'Blocked' }, { value: 'extra', label: 'Extra hours' }]} />
        <Input type="time" label="From (blank = all day)" value={override.startTime} onChange={(e) => setOverride({ ...override, startTime: e.target.value })} />
        <Input type="time" label="To" value={override.endTime} onChange={(e) => setOverride({ ...override, endTime: e.target.value })} />
        <Input label="Reason (optional)" value={override.reason} maxLength={200} onChange={(e) => setOverride({ ...override, reason: e.target.value })} />
        <Button type="submit" size="sm" variant="secondary" loading={busy === 'override'} disabled={!override.date}>Add</Button>
      </form>
    </Section>
  );
}

function CalendarPanel({ names }: { names: Map<string, string> }) {
  const { options } = useProfessions();
  const [filter, setFilter] = useState({ profession: '', days: '14', n: 0 });
  const [data, setData] = useState<MockExamCalendar | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let live = true;
    adminMockExams.calendar(filter.profession || undefined, Number(filter.days) || 14)
      .then((r) => { if (live) { setData(r); setError(null); } })
      .catch((err) => { if (live) setError(errorMessage(err, 'The calendar could not be loaded.')); });
    return () => { live = false; };
  }, [filter]);

  return (
    <Section title="Combined calendar" description="Booked appointments of every mentor, and the free slots candidates of the chosen profession can book. Times in UK time.">
      <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); setFilter((f) => ({ ...f, n: f.n + 1 })); }}>
        <NativeSelect label="Free slots for profession" value={filter.profession} onChange={(e) => setFilter((f) => ({ ...f, profession: e.target.value }))}
          options={[{ value: '', label: 'Bookings only' }, ...options]} />
        <Input type="number" label="Days ahead (1-60)" min={1} max={60} value={filter.days} onChange={(e) => setFilter((f) => ({ ...f, days: e.target.value }))} wrapperClassName="w-36" />
        <Button type="submit" size="sm" variant="ghost" startIcon={<RefreshCw className="h-3.5 w-3.5" />}>Refresh</Button>
      </form>
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {data ? (
        <>
          <Table caption="Booked appointments" head={['Start', 'End', 'Mentor', 'Status', 'Zoom', 'Mock']} empty={data.bookings.length === 0 ? 'No appointments in this window.' : null}>
            {data.bookings.map((b) => (
              <tr key={b.id} className="border-t border-admin-border">
                <td className="p-2 whitespace-nowrap text-xs">{fmt(b.startUtc)}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(b.endUtc)}</td>
                <td className="p-2">{names.get(b.mentorId) ?? b.mentorId}</td>
                <td className="p-2"><State map={BOOKING_STATUS_LABEL} value={b.status} /></td>
                <td className="p-2 text-xs">{b.zoomStatus}</td>
                <td className="p-2"><Link href={sittingHref(b.sittingId)} className="text-admin-primary hover:underline">Open</Link></td>
              </tr>
            ))}
          </Table>
          {data.slots ? (
            <Table caption="Free slots" head={['Start', 'End', 'Mentor']} empty={data.slots.length === 0 ? 'No free slots for this profession.' : null}>
              {data.slots.slice(0, 300).map((s) => (
                <tr key={`${s.mentorId}-${s.startUtc}`} className="border-t border-admin-border">
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(s.startUtc)}</td>
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(s.endUtc)}</td>
                  <td className="p-2">{s.mentor}</td>
                </tr>
              ))}
            </Table>
          ) : null}
        </>
      ) : null}
    </Section>
  );
}

// ── Content sets ───────────────────────────────────────────────────────────

const MANIFEST_TEMPLATE = `{
  "code": "MX-SET-01",
  "title": "Mock Exam Set 1",
  "professions": ["medicine"],
  "listeningPaperId": "",
  "readingPaperId": "",
  "forms": [
    { "profession": "medicine", "writingScenarioId": "00000000-0000-0000-0000-000000000000", "speakingMockSetId": "" }
  ],
  "scoringMappingVersion": "",
  "calibrationReference": null,
  "rubrics": { "writing": "", "speaking": "" },
  "notes": null
}`;

const SET_ACTIONS: Record<MockExamSetAction, { label: string; title: string; description: string; danger?: boolean }> = {
  submit_review: { label: 'Submit for review', title: 'Submit this set for review?', description: 'The server validates it first; a set with errors cannot go to Review. The manifest can no longer be edited while it is in Review.' },
  return_draft: { label: 'Return to draft', title: 'Return this set to Draft?', description: 'It leaves Review and can be edited again.' },
  approve: { label: 'Approve', title: 'Approve this set?', description: 'A different admin from the one who imported it must approve (four-eyes review). Approval records the content fingerprint: a later change to a paper, task or Speaking set blocks publication.' },
  publish: { label: 'Publish', title: 'Publish this set?', description: 'Candidates of its professions can be assigned it from now on. Older published versions of the same code are retired at once.', danger: true },
  retire: { label: 'Retire', title: 'Retire this set?', description: 'No new sitting is assigned this set. Sittings already running keep it. This cannot be undone: import a new version to bring the content back.', danger: true },
};

const ACTIONS_BY_STATUS: Record<string, MockExamSetAction[]> = {
  draft: ['submit_review'],
  review: ['return_draft', 'approve'],
  approved: ['publish', 'retire'],
  published: ['retire'],
};

function ContentTab() {
  const [data, setData] = useState<MockExamSetList | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [selected, setSelected] = useState<string | null>(null);
  const [importText, setImportText] = useState('');
  const [importing, setImporting] = useState(false);
  const [importError, setImportError] = useState<string | null>(null);

  const load = useCallback(() => {
    adminMockExams.sets().then((r) => { setData(r); setError(null); }).catch((err) => setError(errorMessage(err, 'The sets could not be loaded.')));
  }, []);
  useEffect(load, [load]);

  async function importSet() {
    setImportError(null);
    let manifest: unknown;
    try {
      manifest = JSON.parse(importText);
    } catch (err) {
      setImportError(`Not valid JSON: ${(err as Error).message}`);
      return;
    }
    setImporting(true);
    const created = await run('import', () => adminMockExams.importSet(manifest), 'Set imported as a Draft.', 'The set could not be imported.');
    setImporting(false);
    if (created) { setImportText(''); setSelected(created.summary.id); load(); }
  }

  if (!data) return <Loading error={error} />;
  return (
    <div className="space-y-5">
      <Section title="Exclusive Mock sets" description="Draft → Review → Approved → Published → Retired. Each version is immutable once it leaves Draft; edit by importing a new version.">
        <Table caption="Mock sets" head={['Set', 'Title', 'Status', 'Professions', 'Validation', 'Sittings', 'Created', 'Published', '']}
          empty={data.sets.length === 0 ? 'No sets yet. Import one below.' : null}>
          {data.sets.map(({ summary: s, sittings }) => (
            <tr key={s.id} className={`border-t border-admin-border ${selected === s.id ? 'bg-admin-bg-subtle' : ''}`}>
              <td className="p-2 font-semibold">{s.code} v{s.version}</td>
              <td className="p-2">{s.title}</td>
              <td className="p-2"><State map={SET_STATUS_LABEL} value={s.status} /></td>
              <td className="p-2 text-xs">{s.professions.join(', ')}</td>
              <td className="p-2"><ValidationBadge validation={s.validation} /></td>
              <td className="p-2 tabular-nums">{sittings}</td>
              <td className="p-2 whitespace-nowrap text-xs">{fmt(s.createdAt)}</td>
              <td className="p-2 whitespace-nowrap text-xs">{fmt(s.publishedAt)}</td>
              <td className="p-2"><Button size="sm" variant={selected === s.id ? 'secondary' : 'ghost'} onClick={() => setSelected(selected === s.id ? null : s.id)}>Open</Button></td>
            </tr>
          ))}
        </Table>
      </Section>

      {selected ? <SetPanel key={selected} id={selected} onChanged={load} /> : null}

      <Section title="Inventory by profession" description={`Full Mocks sold and not yet sat: ${data.inventory.unsatFullMocks}.`}>
        <InventoryTable inventory={data.inventory} />
      </Section>

      <Section title="Import a set" description="Paste the set manifest (JSON). Listening and Reading are content paper ids (kept hidden from Practice); each profession's form names its Writing task (scenario id) and its two-card Speaking mock set. The set is created as a Draft and validated.">
        <Textarea label="Manifest JSON" rows={14} value={importText} placeholder={MANIFEST_TEMPLATE} onChange={(e) => setImportText(e.target.value)}
          className="font-mono text-xs" error={importError ?? undefined} />
        <div className="flex gap-2">
          <Button size="sm" loading={importing} disabled={!importText.trim()} onClick={() => void importSet()}>Import as draft</Button>
          <Button size="sm" variant="ghost" onClick={() => setImportText(MANIFEST_TEMPLATE)}>Insert template</Button>
        </div>
      </Section>
    </div>
  );
}

function ValidationBadge({ validation }: { validation: MockExamSetList['sets'][number]['summary']['validation'] }) {
  if (!validation?.checkedAt) return <span className="text-xs text-admin-fg-muted">Not checked</span>;
  const errors = validation.errors ?? 0;
  const warnings = validation.warnings ?? 0;
  if (errors > 0) return <Badge variant="danger" size="sm">{errors} error{errors === 1 ? '' : 's'}</Badge>;
  if (warnings > 0) return <Badge variant="warning" size="sm">{warnings} warning{warnings === 1 ? '' : 's'}</Badge>;
  return <Badge variant="success" size="sm">Valid</Badge>;
}

function SetPanel({ id, onChanged }: { id: string; onChanged: () => void }) {
  const [data, setData] = useState<MockExamSetDetail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [text, setText] = useState('');
  const [textError, setTextError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<MockExamSetAction | null>(null);

  const show = (next: MockExamSetDetail) => { setData(next); setText(JSON.stringify(next.manifest, null, 2)); };
  useEffect(() => {
    adminMockExams.set(id)
      .then((next) => { setData(next); setText(JSON.stringify(next.manifest, null, 2)); })
      .catch((err) => setError(errorMessage(err, 'The set could not be loaded.')));
  }, [id]);

  async function apply(key: string, call: () => Promise<MockExamSetDetail>, success: string) {
    setBusy(key);
    const next = await run(key, call, success);
    setBusy(null);
    if (next) { show(next); onChanged(); }
  }

  function saveDraft() {
    setTextError(null);
    let manifest: unknown;
    try {
      manifest = JSON.parse(text);
    } catch (err) {
      setTextError(`Not valid JSON: ${(err as Error).message}`);
      return;
    }
    void apply('save', () => adminMockExams.updateSet(id, manifest), 'Draft saved and validated.');
  }

  if (!data) return <Loading error={error} />;
  const s = data.summary;
  const isDraft = s.status === 'draft';
  const issues = s.validation?.issues ?? [];
  return (
    <Section title={`${s.code} v${s.version}: ${s.title}`}
      description={`Created by ${s.createdBy} on ${fmt(s.createdAt)}${s.approvedBy ? ` · approved by ${s.approvedBy} on ${fmt(s.approvedAt)}` : ''} · scoring ${s.scoringMappingVersion || '-'} · calibration ${s.calibrationReference ?? 'not recorded'}`}
      actions={
        <>
          <State map={SET_STATUS_LABEL} value={s.status} />
          <Button size="sm" variant="secondary" loading={busy === 'validate'} onClick={() => void apply('validate', () => adminMockExams.validateSet(id), 'Validated.')}>Validate</Button>
          {(ACTIONS_BY_STATUS[s.status] ?? []).map((action) => (
            <Button key={action} size="sm" variant={SET_ACTIONS[action].danger ? 'destructive' : 'primary'} loading={busy === action} onClick={() => setConfirm(action)}>
              {SET_ACTIONS[action].label}
            </Button>
          ))}
        </>
      }>
      {s.validation?.checkedAt ? (
        <div className="space-y-1">
          <p className="text-xs text-admin-fg-muted">Last validated {fmt(s.validation.checkedAt)}: {s.validation.errors ?? 0} errors, {s.validation.warnings ?? 0} warnings.</p>
          {issues.length > 0 ? (
            <ul className="space-y-1 text-sm">
              {issues.map((i) => (
                <li key={`${i.code}-${i.message}`} className="flex gap-2">
                  <Badge variant={i.severity === 'error' ? 'danger' : 'warning'} size="sm">{i.severity}</Badge>
                  <span><code className="text-xs">{i.code}</code> {i.message}</span>
                </li>
              ))}
            </ul>
          ) : null}
        </div>
      ) : <p className="text-xs text-admin-fg-muted">Not validated yet.</p>}
      <Textarea label={isDraft ? 'Manifest (editable while Draft; the code cannot change)' : 'Manifest (read-only)'} rows={16} value={text}
        readOnly={!isDraft} onChange={(e) => setText(e.target.value)} className="font-mono text-xs" error={textError ?? undefined} />
      {isDraft ? <Button size="sm" variant="secondary" loading={busy === 'save'} onClick={saveDraft}>Save draft</Button> : null}
      <p className="text-xs text-admin-fg-muted">Content hash {data.contentHash}{data.mockBundleId ? ` · Mocks bundle ${data.mockBundleId}` : ''}</p>
      <BillingConfirmDialog
        open={confirm !== null}
        title={confirm ? SET_ACTIONS[confirm].title : ''}
        description={confirm ? SET_ACTIONS[confirm].description : ''}
        confirmLabel={confirm ? SET_ACTIONS[confirm].label : 'Confirm'}
        variant={confirm && SET_ACTIONS[confirm].danger ? 'danger' : 'warning'}
        loading={busy !== null}
        onConfirm={() => {
          const action = confirm;
          setConfirm(null);
          if (action) void apply(action, () => adminMockExams.transitionSet(id, action), `${SET_ACTIONS[action].label}: done.`);
        }}
        onCancel={() => setConfirm(null)}
      />
    </Section>
  );
}

// ── Products & release ─────────────────────────────────────────────────────

interface ProductForm {
  id: string | null;
  code: string; name: string; description: string; price: string; currency: string; originalPriceGbp: string;
  fullMocks: string; writingPersonal: string; speakingMentor: string; validityDays: string;
  professions: string[]; status: MockExamProductStatus; displayOrder: string; maxQuantity: string;
}

const EMPTY_PRODUCT: ProductForm = {
  id: null, code: '', name: '', description: '', price: '0', currency: 'GBP', originalPriceGbp: '',
  fullMocks: '1', writingPersonal: '0', speakingMentor: '0', validityDays: '', professions: [], status: 'draft', displayOrder: '0', maxQuantity: '',
};

function ProductsTab() {
  const [data, setData] = useState<MockExamProducts | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [form, setForm] = useState<ProductForm | null>(null);
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    adminMockExams.products().then(setData).catch((err) => setError(errorMessage(err, 'The products could not be loaded.')));
  }, []);

  const num = (value: string, fallback = 0) => (value.trim() === '' || Number.isNaN(Number(value)) ? fallback : Number(value));

  async function save() {
    if (!form) return;
    const input: MockExamProductInput = {
      code: form.code.trim(), name: form.name.trim(), description: form.description.trim(),
      price: num(form.price), currency: form.currency.trim() || 'GBP',
      fullMocks: num(form.fullMocks), writingPersonal: num(form.writingPersonal), speakingMentor: num(form.speakingMentor),
      validityDays: num(form.validityDays), professions: form.professions, status: form.status, displayOrder: num(form.displayOrder),
      maxQuantity: form.maxQuantity.trim() ? num(form.maxQuantity) : null,
      originalPriceGbp: form.originalPriceGbp.trim() ? num(form.originalPriceGbp) : null,
    };
    setSaving(true);
    const next = await run('product', () => (form.id ? adminMockExams.updateProduct(form.id, input) : adminMockExams.createProduct(input)),
      'Product saved.', 'The product could not be saved.');
    setSaving(false);
    if (next) { setData(next); setForm(null); }
  }

  if (!data) return <Loading error={error} />;
  const set = (patch: Partial<ProductForm>) => setForm((f) => (f ? { ...f, ...patch } : f));
  return (
    <div className="space-y-5">
      <ReleaseMode mode={data.releaseMode} />
      <Section title="Mock Exam products" description="Sold through the normal checkout as one-time add-ons. Prices await the owner's approval: an active product needs a price above 0, and the server refuses to activate one without it."
        actions={<Button size="sm" onClick={() => setForm({ ...EMPTY_PRODUCT })}>New product</Button>}>
        <Table caption="Products" head={['Product', 'Price', 'Full Mocks', 'Personal Writing', 'Real Mentor Speaking', 'Validity', 'Professions', 'Status', 'Order', 'Orders', '']}
          empty={data.products.length === 0 ? 'No products yet.' : null}>
          {data.products.map((p) => (
            <tr key={p.id} className="border-t border-admin-border">
              <td className="p-2"><span className="block font-semibold">{p.name}</span><span className="text-xs text-admin-fg-muted">{p.code}</span></td>
              <td className="p-2 whitespace-nowrap tabular-nums">{p.price > 0 ? `${p.currency} ${p.price}` : <Badge variant="warning" size="sm">No price</Badge>}
                {p.originalPriceGbp ? <span className="block text-xs text-admin-fg-muted line-through">GBP {p.originalPriceGbp}</span> : null}</td>
              <td className="p-2 tabular-nums">{p.fullMocks}</td>
              <td className="p-2 tabular-nums">{p.writingPersonal}</td>
              <td className="p-2 tabular-nums">{p.speakingMentor}</td>
              <td className="p-2 whitespace-nowrap">{p.validityDays} days</td>
              <td className="p-2 text-xs">{p.professions.length ? p.professions.join(', ') : 'All'}</td>
              <td className="p-2"><Badge variant={p.status.toLowerCase() === 'active' ? 'success' : 'default'} size="sm">{p.status}</Badge></td>
              <td className="p-2 tabular-nums">{p.displayOrder}</td>
              <td className="p-2 tabular-nums">{p.orders}</td>
              <td className="p-2"><Button size="sm" variant="ghost" onClick={() => setForm({
                id: p.id, code: p.code, name: p.name, description: p.description ?? '', price: String(p.price), currency: p.currency,
                originalPriceGbp: p.originalPriceGbp == null ? '' : String(p.originalPriceGbp), fullMocks: String(p.fullMocks),
                writingPersonal: String(p.writingPersonal), speakingMentor: String(p.speakingMentor), validityDays: String(p.validityDays),
                professions: p.professions, status: p.status.toLowerCase() as MockExamProductStatus, displayOrder: String(p.displayOrder),
                maxQuantity: p.maxQuantity == null ? '' : String(p.maxQuantity),
              })}>Edit</Button></td>
            </tr>
          ))}
        </Table>
      </Section>

      {form ? (
        <Section title={form.id ? `Edit ${form.name || form.code}` : 'New product'}>
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Input label="Code (3-64: letters, digits, _ or -)" value={form.code} onChange={(e) => set({ code: e.target.value })} required />
            <Input label="Name" value={form.name} onChange={(e) => set({ name: e.target.value })} required wrapperClassName="lg:col-span-2" />
            <NativeSelect label="Status" value={form.status} onChange={(e) => set({ status: e.target.value as MockExamProductStatus })}
              options={[{ value: 'draft', label: 'Draft' }, { value: 'active', label: 'Active (needs a price)' }, { value: 'inactive', label: 'Inactive' }, { value: 'archived', label: 'Archived' }]} />
            <Input type="number" step="0.01" min={0} label="Price (awaiting owner approval)" value={form.price} onChange={(e) => set({ price: e.target.value })} />
            <Input label="Currency" value={form.currency} maxLength={3} onChange={(e) => set({ currency: e.target.value.toUpperCase() })} />
            <Input type="number" step="0.01" min={0} label="Original price GBP (optional, struck through)" value={form.originalPriceGbp} onChange={(e) => set({ originalPriceGbp: e.target.value })} />
            <Input type="number" min={1} max={1095} label="Validity days (blank = default)" value={form.validityDays} onChange={(e) => set({ validityDays: e.target.value })} />
            <Input type="number" min={0} max={50} label="Full Mocks" value={form.fullMocks} onChange={(e) => set({ fullMocks: e.target.value })} />
            <Input type="number" min={0} max={50} label="Personal Writing upgrades" value={form.writingPersonal} onChange={(e) => set({ writingPersonal: e.target.value })} />
            <Input type="number" min={0} max={50} label="Real Speaking Mentor upgrades" value={form.speakingMentor} onChange={(e) => set({ speakingMentor: e.target.value })} />
            <Input type="number" label="Display order" value={form.displayOrder} onChange={(e) => set({ displayOrder: e.target.value })} />
            <Input type="number" min={1} label="Max quantity per order (blank = 5)" value={form.maxQuantity} onChange={(e) => set({ maxQuantity: e.target.value })} />
          </div>
          <Textarea label="Description" rows={3} value={form.description} onChange={(e) => set({ description: e.target.value })} />
          <ProfessionPicker value={form.professions} onChange={(professions) => set({ professions })} />
          <p className="text-xs text-admin-fg-muted">No profession ticked = every profession. A product must include at least one Full Mock or upgrade.</p>
          <div className="flex gap-2">
            <Button size="sm" loading={saving} disabled={!form.code.trim() || !form.name.trim()} onClick={() => void save()}>Save product</Button>
            <Button size="sm" variant="ghost" onClick={() => setForm(null)}>Cancel</Button>
          </div>
        </Section>
      ) : null}
    </div>
  );
}

// ── Candidates & grants ────────────────────────────────────────────────────

function CandidatesTab() {
  const [lookup, setLookup] = useState('');
  const [ledger, setLedger] = useState<MockExamLedger | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [grant, setGrant] = useState({ userIdOrEmail: '', kind: 'full_mock' as MockExamEntitlementKind, quantity: '1', validityDays: '', reason: '' });
  const [confirm, setConfirm] = useState(false);
  const [granting, setGranting] = useState(false);

  async function find(q: string) {
    if (!q.trim()) return;
    setLoading(true);
    setError(null);
    try {
      const result = await adminMockExams.ledger(q.trim());
      setLedger(result);
      setGrant((g) => ({ ...g, userIdOrEmail: result.user.email || result.user.id }));
    } catch (err) {
      setLedger(null);
      setError(errorMessage(err, 'No learner found.'));
    } finally {
      setLoading(false);
    }
  }

  async function doGrant() {
    setGranting(true);
    const done = await run('grant', () => adminMockExams.grant({
      userIdOrEmail: grant.userIdOrEmail.trim(), kind: grant.kind, quantity: Number(grant.quantity) || 1,
      validityDays: grant.validityDays.trim() ? Number(grant.validityDays) : null, reason: grant.reason.trim(),
    }), 'Granted.', 'The grant failed.');
    setGranting(false);
    setConfirm(false);
    if (done) {
      setGrant((g) => ({ ...g, reason: '' }));
      await find(grant.userIdOrEmail);
    }
  }

  const reasonOk = grant.reason.trim().length >= 5;
  return (
    <div className="space-y-5">
      <Section title="Candidate ledger" description="Every Mock Exam unit a learner holds: purchased, granted and restored lots, and which sitting used each unit.">
        <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); void find(lookup); }}>
          <Input label="User id or e-mail" value={lookup} onChange={(e) => setLookup(e.target.value)} wrapperClassName="min-w-[18rem]" />
          <Button type="submit" size="sm" loading={loading} disabled={!lookup.trim()}>Look up</Button>
        </form>
        {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
        {ledger ? (
          <div className="space-y-3">
            <p className="text-sm">
              <span className="font-semibold">{ledger.user.displayName}</span> · {ledger.user.email} · <span className="text-xs text-admin-fg-muted">{ledger.user.id}</span>
              {ledger.user.activeProfessionId ? ` · ${ledger.user.activeProfessionId}` : ''} · computer-based acknowledged: {ledger.acknowledgedAt ? fmt(ledger.acknowledgedAt) : 'no'}
            </p>
            <Table caption="Balances" head={['Entitlement', 'Granted', 'In use', 'Available', 'Next expiry']}>
              {ledger.balances.map((b) => (
                <tr key={b.kind} className="border-t border-admin-border">
                  <td className="p-2">{KIND_LABEL[b.kind] ?? b.kind}</td>
                  <td className="p-2 tabular-nums">{b.granted}</td>
                  <td className="p-2 tabular-nums">{b.inUse}</td>
                  <td className="p-2 tabular-nums font-semibold">{b.available}</td>
                  <td className="p-2 text-xs">{fmt(b.nextExpiry)}</td>
                </tr>
              ))}
            </Table>
            <Table caption="Lots" head={['Created', 'Entitlement', 'Qty', 'Source', 'Product / note', 'Valid from', 'Expires', 'Reversed']}
              empty={ledger.lots.length === 0 ? 'No lots.' : null}>
              {ledger.lots.map((l) => (
                <tr key={l.id} className="border-t border-admin-border">
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(l.createdAt)}</td>
                  <td className="p-2">{KIND_LABEL[l.kind] ?? l.kind}</td>
                  <td className="p-2 tabular-nums">{l.quantity}</td>
                  <td className="p-2 text-xs">{l.source}{l.restoredForSittingId ? <Link className="block text-admin-primary hover:underline" href={sittingHref(l.restoredForSittingId)}>restored for a sitting</Link> : null}</td>
                  <td className="p-2 text-xs">{l.productName ?? l.productCode ?? ''}{l.unitPricePaid != null ? ` (${l.currency ?? ''} ${l.unitPricePaid})` : ''}{l.note ? <span className="block text-admin-fg-muted">{l.note}</span> : null}</td>
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(l.validFrom)}</td>
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(l.expiresAt)}</td>
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(l.reversedAt)}</td>
                </tr>
              ))}
            </Table>
            <Table caption="Uses" head={['Reserved', 'Entitlement', 'State', 'Consumed', 'Released', 'Reason', 'Sitting']} empty={ledger.uses.length === 0 ? 'No units used yet.' : null}>
              {ledger.uses.map((u) => (
                <tr key={u.id} className="border-t border-admin-border">
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(u.reservedAt)}</td>
                  <td className="p-2">{KIND_LABEL[u.kind] ?? u.kind}</td>
                  <td className="p-2 text-xs">{u.state}</td>
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(u.consumedAt)}</td>
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(u.releasedAt)}</td>
                  <td className="p-2 text-xs">{u.reason ?? ''}</td>
                  <td className="p-2"><Link className="text-admin-primary hover:underline" href={sittingHref(u.sittingId)}>Open</Link></td>
                </tr>
              ))}
            </Table>
          </div>
        ) : null}
      </Section>

      <Section title="Grant entitlements" description="Compensation or staff testing: an audited lot with no payment. Between 1 and 10 units; a reason is required.">
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          <Input label="User id or e-mail" value={grant.userIdOrEmail} onChange={(e) => setGrant({ ...grant, userIdOrEmail: e.target.value })} required />
          <NativeSelect label="Entitlement" value={grant.kind} onChange={(e) => setGrant({ ...grant, kind: e.target.value as MockExamEntitlementKind })}
            options={Object.entries(KIND_LABEL).map(([value, label]) => ({ value, label }))} />
          <Input type="number" min={1} max={10} label="Quantity (1-10)" value={grant.quantity} onChange={(e) => setGrant({ ...grant, quantity: e.target.value })} />
          <Input type="number" min={1} max={1095} label="Validity days (blank = default)" value={grant.validityDays} onChange={(e) => setGrant({ ...grant, validityDays: e.target.value })} />
        </div>
        <Input label="Reason (required, at least 5 characters; stored in the audit trail)" value={grant.reason} maxLength={500} onChange={(e) => setGrant({ ...grant, reason: e.target.value })} required />
        <Button size="sm" disabled={!grant.userIdOrEmail.trim() || !reasonOk} onClick={() => setConfirm(true)}>Grant…</Button>
      </Section>

      <BillingConfirmDialog
        open={confirm}
        title="Grant Mock Exam entitlements?"
        description={`${grant.userIdOrEmail.trim()} receives ${Number(grant.quantity) || 1} × ${KIND_LABEL[grant.kind]} at no charge${grant.validityDays.trim() ? `, valid ${grant.validityDays} days` : ''}. Reason: ${grant.reason.trim()}`}
        confirmLabel="Grant"
        variant="warning"
        loading={granting}
        onConfirm={() => void doGrant()}
        onCancel={() => setConfirm(false)}
      />
    </div>
  );
}

// ── Hub ────────────────────────────────────────────────────────────────────

/** Admin Panel > Mock Examination Centre: operations, assessments, mentors, content, products and grants. */
export default function AdminMockExamsPage() {
  const { user } = useAuth();
  if (!user) return null;
  const canManage = hasPermission(user.adminPermissions, AdminPermission.MockExamsManage);
  const canAssess = hasPermission(user.adminPermissions, AdminPermission.MockExamsAssess);
  if (!canManage && !canAssess) {
    return (
      <AdminPageShell>
        <EmptyState variant="error" size="md" title="The Mock Examination Centre needs a Mock Exam permission"
          description="Ask a system administrator for mock_exams:manage (operations) or mock_exams:assess (assessments), or the Mock Exam Manager / Assessor role." />
      </AdminPageShell>
    );
  }

  const manage = [AdminPermission.MockExamsManage];
  const tabs: HubTab[] = [
    { id: 'overview', label: 'Overview', permissions: manage, render: () => <OverviewTab /> },
    { id: 'sittings', label: 'Sittings', permissions: manage, render: () => <SittingsTab /> },
    { id: 'assessments', label: 'Assessments', permissions: [AdminPermission.MockExamsAssess], render: () => <AssessmentsTab /> },
    { id: 'mentors', label: 'Mentors & calendar', permissions: manage, render: () => <MentorsTab /> },
    { id: 'content', label: 'Content sets', permissions: manage, render: () => <ContentTab /> },
    { id: 'products', label: 'Products & release', permissions: manage, render: () => <ProductsTab /> },
    { id: 'candidates', label: 'Candidates & grants', permissions: manage, render: () => <CandidatesTab /> },
  ];

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Mock Exams"
        title="Mock Examination Centre"
        description="Full computer-based Mock sittings: queues and SLAs, sittings and recovery, human assessments, mentors and their calendar, exclusive content sets, products and grants."
        icon={<GraduationCap aria-hidden className="h-5 w-5" />}
        breadcrumbs={[{ label: 'Admin', href: '/admin' }, { label: 'Mock Examination Centre' }]}
        actions={
          <Link href={TUNABLES_PATH} className="inline-flex items-center gap-1 text-sm text-admin-primary hover:underline">
            Release mode and policy settings <ExternalLink aria-hidden className="h-3.5 w-3.5" />
          </Link>
        }
      />
      <Suspense fallback={null}>
        <HubTabs tabs={tabs} param="tab" />
      </Suspense>
    </AdminPageShell>
  );
}
