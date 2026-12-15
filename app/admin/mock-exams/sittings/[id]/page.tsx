'use client';

import { useCallback, useEffect, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { useParams } from 'next/navigation';
import { Download, GraduationCap, RefreshCw } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { BillingConfirmDialog } from '@/components/admin/billing/confirm-dialog';
import { errorMessage, formatLondon } from '@/components/admin/marketing/email-campaigns/shared';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { PageHeader } from '@/components/admin/ui/page-header';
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
  MESSAGE_STATUS_LABEL,
  ROUTE_LABEL,
  SECTION_STATE_LABEL,
  SITTING_STATE_LABEL,
  type MockExamMaterials,
  type MockExamSittingDetail,
  type MockExamSlots,
} from '@/lib/api/admin-mock-exams';

const HUB = '/admin/mock-exams';
const fmt = formatLondon;
const TERMINAL = ['published', 'incomplete', 'invalidated', 'cancelled'];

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

function Table({ caption, head, children, empty }: { caption: string; head: string[]; children: ReactNode; empty?: string | null }) {
  return (
    <div className="overflow-x-auto rounded-lg border border-admin-border">
      <table className="w-full min-w-[640px] text-sm">
        <caption className="sr-only">{caption}</caption>
        <thead className="bg-admin-bg-subtle text-left text-xs text-admin-fg-muted">
          <tr>{head.map((h) => <th key={h} className="p-2 font-medium">{h}</th>)}</tr>
        </thead>
        <tbody>
          {children}
          {empty ? <tr><td className="p-3 text-admin-fg-muted" colSpan={head.length}>{empty}</td></tr> : null}
        </tbody>
      </table>
    </div>
  );
}

function State({ map, value }: { map: Parameters<typeof labelOf>[0]; value: string | null | undefined }) {
  const item = labelOf(map, value);
  return <Badge variant={item.tone} size="sm">{item.label}</Badge>;
}

function Field({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt className="text-xs text-admin-fg-muted">{label}</dt>
      <dd className="text-sm">{children}</dd>
    </div>
  );
}

function asText(value: unknown): string {
  if (value == null) return '';
  return typeof value === 'string' ? value : JSON.stringify(value, null, 2);
}

/** Admin Panel > Mock Examination Centre > one sitting: state, recovery actions and the full audit trail. */
export default function AdminMockExamSittingPage() {
  const params = useParams<{ id: string }>();
  const id = typeof params?.id === 'string' ? decodeURIComponent(params.id) : '';
  if (!id) return null;
  return <SittingDetail id={id} />;
}

function SittingDetail({ id }: { id: string }) {
  const { user } = useAuth();
  const canManage = hasPermission(user?.adminPermissions, AdminPermission.MockExamsManage);
  const [data, setData] = useState<MockExamSittingDetail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);

  const load = useCallback(() => {
    adminMockExams.sitting(id).then((r) => { setData(r); setError(null); }).catch((err) => setError(errorMessage(err, 'The Mock could not be loaded.')));
  }, [id]);
  useEffect(load, [load]);

  /** Run one admin action, toast the outcome and reload the sitting. */
  const act = useCallback(async <T,>(key: string, call: () => Promise<T>, success: string): Promise<T | null> => {
    setBusy(key);
    try {
      const result = await call();
      toast.success(success, { id: `mock-sitting-${key}` });
      load();
      return result;
    } catch (err) {
      toast.error(errorMessage(err, 'The action failed.'), { id: `mock-sitting-${key}` });
      return null;
    } finally {
      setBusy(null);
    }
  }, [load]);

  if (!data) {
    return (
      <AdminPageShell>
        {error ? <InlineAlert variant="error">{error}</InlineAlert> : <p className="text-sm text-admin-fg-muted">Loading…</p>}
      </AdminPageShell>
    );
  }

  const s = data.sitting;
  const terminal = TERMINAL.includes(s.state);
  const speaking = data.sections.find((x) => x.component === 'speaking');
  const writing = data.sections.find((x) => x.component === 'writing');
  const statementReady = !!data.result?.publishedAt && s.state !== 'invalidated';

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Mock Examination Centre"
        title={`Mock ${s.reference}`}
        description={`${data.candidate?.displayName ?? s.userId} · ${s.profession} · set ${s.setCode} v${s.setVersion}`}
        icon={<GraduationCap aria-hidden className="h-5 w-5" />}
        breadcrumbs={[{ label: 'Admin', href: '/admin' }, { label: 'Mock Examination Centre', href: `${HUB}?tab=sittings` }, { label: s.reference }]}
        actions={
          <>
            {canManage ? (
              <Button size="sm" variant="secondary" startIcon={<RefreshCw className="h-3.5 w-3.5" />} loading={busy === 'sync'}
                onClick={() => void act('sync', () => adminMockExams.sync(id), 'Synchronised with the Listening, Reading and Writing attempts.')}>
                Sync
              </Button>
            ) : null}
            {statementReady ? (
              <Button size="sm" variant="ghost" startIcon={<Download className="h-3.5 w-3.5" />} loading={busy === 'pdf'}
                onClick={() => void act('pdf', () => adminMockExams.downloadStatement(id, s.reference), 'Statement downloaded.')}>
                Statement PDF
              </Button>
            ) : null}
          </>
        }
      />

      <div className="space-y-5">
        {s.state === 'invalidated' ? (
          <InlineAlert variant="error" title="This Mock was invalidated">
            {fmt(s.invalidatedAt)} by {s.invalidatedBy ?? 'unknown'}: {s.invalidationReason}
          </InlineAlert>
        ) : null}

        <Section title="Summary">
          <dl className="grid gap-3 sm:grid-cols-3 lg:grid-cols-5">
            <Field label="Candidate">
              {data.candidate ? <Link href={`/admin/users/${encodeURIComponent(data.candidate.id)}`} className="text-admin-primary hover:underline">{data.candidate.displayName}</Link> : s.userId}
              <span className="block text-xs text-admin-fg-muted">{data.candidate?.email}</span>
            </Field>
            <Field label="State"><State map={SITTING_STATE_LABEL} value={s.state} /></Field>
            <Field label="Profession / country">{s.profession}{s.targetCountry ? ` · ${s.targetCountry}` : ''}</Field>
            <Field label="Writing route">{ROUTE_LABEL[s.writingRoute] ?? s.writingRoute}</Field>
            <Field label="Speaking route">{ROUTE_LABEL[s.speakingRoute] ?? s.speakingRoute}</Field>
            <Field label="Candidate time zone">{s.candidateTimezone ?? data.candidate?.timezone ?? 'Not set'}</Field>
            <Field label="Created">{fmt(s.createdAt)}</Field>
            <Field label="Start by">{fmt(s.startBy)}</Field>
            <Field label="Equipment checked">{fmt(s.equipmentCheckedAt)}</Field>
            <Field label="Started">{fmt(s.startedAt)}</Field>
            <Field label="L/R/W completed">{fmt(s.lrwCompletedAt)}</Field>
            <Field label="Speaking completed">{fmt(s.speakingCompletedAt)}</Field>
            <Field label="Completed">{fmt(s.completedAt)}</Field>
            <Field label="Closed">{fmt(s.closedAt)}</Field>
            <Field label="Replacement for">
              {s.restoredFromSittingId ? <Link href={`${HUB}/sittings/${encodeURIComponent(s.restoredFromSittingId)}`} className="text-admin-primary hover:underline">earlier sitting</Link> : 'None'}
            </Field>
          </dl>
        </Section>

        <Section title="Sections">
          <Table caption="Sections" head={['Component', 'Route', 'State', 'Started', 'Deadline', 'Submitted', 'Score', 'Assessment due', 'Note']}>
            {data.sections.map((x) => (
              <tr key={x.id} className="border-t border-admin-border">
                <td className="p-2 capitalize">{x.component}</td>
                <td className="p-2 text-xs">{x.route ? ROUTE_LABEL[x.route] ?? x.route : 'None'}</td>
                <td className="p-2"><State map={SECTION_STATE_LABEL} value={x.state} /></td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(x.startedAt)}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(x.deadlineAt)}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(x.submittedAt)}{x.submitTrigger ? <span className="block text-admin-fg-muted">{x.submitTrigger}</span> : null}</td>
                <td className="p-2 text-xs tabular-nums">
                  {x.rawScore != null ? `${x.rawScore}/${x.rawMax ?? '?'} · ` : ''}{x.scaledScore ?? 'Not scored'}{x.grade ? ` (${x.grade})` : ''}
                  {x.scoreSource ? <span className="block text-admin-fg-muted">{x.scoreSource}{x.scoringVersion ? ` · ${x.scoringVersion}` : ''}</span> : null}
                </td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(x.assessmentDueAt)}</td>
                <td className="p-2 text-xs">
                  {x.failureReason ?? ''}
                  {x.component === 'writing' ? <span className="block text-admin-fg-muted">{x.letterLength} characters saved (rev {x.responseRevision})</span> : null}
                </td>
              </tr>
            ))}
          </Table>
          {canManage && writing?.route === 'standard' && writing.state === 'assessing' ? (
            <div className="flex items-center gap-2">
              <Button size="sm" variant="secondary" loading={busy === 'retry-writing'}
                onClick={() => void act('retry-writing', () => adminMockExams.retryWriting(id), 'Writing assessment queued again.')}>
                Retry Writing assessment
              </Button>
              <span className="text-xs text-admin-fg-muted">Queues the standard Writing assessment again (same letter, no charge).</span>
            </div>
          ) : null}
        </Section>

        {speaking ? <SpeakingPanel data={data} id={id} canManage={canManage && !terminal} busy={busy} act={act} speakingState={speaking.state} /> : null}

        <Section title="Assessments">
          <Table caption="Assessments" head={['Component', 'State', 'Submitted', 'Due', 'Score', 'Draft saved', 'Published', 'Feedback', '']}
            empty={data.assessments.length === 0 ? 'No human or automatic assessment records.' : null}>
            {data.assessments.map((a) => (
              <tr key={a.id} className="border-t border-admin-border">
                <td className="p-2 text-xs">{ROUTE_LABEL[a.route] ?? `${a.component} (${a.route})`}</td>
                <td className="p-2"><State map={ASSESSMENT_STATE_LABEL} value={a.state} />{a.overdueEscalatedAt ? <Badge variant="danger" size="sm" className="ms-1">Escalated</Badge> : null}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(a.submittedAt)}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(a.dueAt)}</td>
                <td className="p-2 tabular-nums">{a.scaledScore ?? 'Not scored'}{a.grade ? ` (${a.grade})` : ''}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(a.draftSavedAt)}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(a.publishedAt)}</td>
                <td className="p-2 text-xs">{[a.hasVoice ? 'voice' : '', a.hasDocument ? 'document' : ''].filter(Boolean).join(', ') || 'None'}</td>
                <td className="p-2"><Link href={`${HUB}/assessments/${encodeURIComponent(a.id)}`} className="font-semibold text-admin-primary hover:underline">Open</Link></td>
              </tr>
            ))}
          </Table>
        </Section>

        <Section title="Result" description={data.result ? `Status ${data.result.status} · email ${data.result.emailStatus}${data.result.emailSentAt ? ` (${fmt(data.result.emailSentAt)})` : ''}` : undefined}>
          {data.result ? (
            <>
              <Table caption="Result" head={['Listening', 'Reading', 'Writing', 'Speaking', 'Completed', 'Published']}>
                <tr className="border-t border-admin-border tabular-nums">
                  <td className="p-2">{data.result.listeningRaw != null ? `${data.result.listeningRaw}/42 · ` : ''}{data.result.listeningScaled ?? 'Not scored'} {data.result.listeningGrade ?? ''}</td>
                  <td className="p-2">{data.result.readingRaw != null ? `${data.result.readingRaw}/42 · ` : ''}{data.result.readingScaled ?? 'Not scored'} {data.result.readingGrade ?? ''}</td>
                  <td className="p-2">{data.result.writingScaled ?? 'Not scored'} {data.result.writingGrade ?? ''}</td>
                  <td className="p-2">{data.result.speakingScaled ?? 'Not scored'} {data.result.speakingGrade ?? ''}{data.result.speakingStatus ? <span className="block text-xs text-admin-fg-muted">{data.result.speakingStatus}</span> : null}</td>
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(data.result.completedAt)}</td>
                  <td className="p-2 whitespace-nowrap text-xs">{fmt(data.result.publishedAt)}</td>
                </tr>
              </Table>
            </>
          ) : <p className="text-sm text-admin-fg-muted">No result yet.</p>}
        </Section>

        <Section title="Entitlement units used">
          <Table caption="Entitlement uses" head={['Entitlement', 'State', 'Reserved', 'Consumed', 'Released', 'Reason']} empty={data.entitlementUses.length === 0 ? 'None.' : null}>
            {data.entitlementUses.map((u) => (
              <tr key={u.id} className="border-t border-admin-border">
                <td className="p-2">{KIND_LABEL[u.kind] ?? u.kind}</td>
                <td className="p-2 text-xs">{u.state}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(u.reservedAt)}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(u.consumedAt)}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(u.releasedAt)}</td>
                <td className="p-2 text-xs">{u.reason ?? ''}</td>
              </tr>
            ))}
          </Table>
        </Section>

        <Section title="Messages">
          <Table caption="Messages" head={['Created', 'Kind', 'To', 'Status', 'Attempts', 'Sent', 'Last error', '']} empty={data.messages.length === 0 ? 'No messages.' : null}>
            {data.messages.map((m) => (
              <tr key={m.id} className="border-t border-admin-border">
                <td className="p-2 whitespace-nowrap text-xs">{fmt(m.createdAt)}</td>
                <td className="p-2 text-xs">{m.kind}</td>
                <td className="p-2 text-xs">{m.toEmail}</td>
                <td className="p-2"><State map={MESSAGE_STATUS_LABEL} value={m.status} /></td>
                <td className="p-2 tabular-nums">{m.attempts}</td>
                <td className="p-2 whitespace-nowrap text-xs">{fmt(m.sentAt)}</td>
                <td className="p-2 text-xs">{m.lastError ?? ''}</td>
                <td className="p-2">
                  {canManage && m.status === 'failed' ? (
                    <Button size="sm" variant="ghost" loading={busy === `resend-${m.id}`}
                      onClick={() => void act(`resend-${m.id}`, () => adminMockExams.resendMessage(m.id), 'Queued again.')}>Resend</Button>
                  ) : null}
                </td>
              </tr>
            ))}
          </Table>
        </Section>

        <Section title="Event timeline">
          <ol className="space-y-2">
            {data.events.map((e, i) => (
              <li key={`${e.occurredAt}-${i}`} className="rounded border border-admin-border p-2 text-sm">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="whitespace-nowrap text-xs text-admin-fg-muted">{fmt(e.occurredAt)}</span>
                  <Badge variant={e.severity === 'error' ? 'danger' : e.severity === 'warning' ? 'warning' : 'default'} size="sm">{e.severity}</Badge>
                  <span className="font-medium">{e.kind}</span>
                  {e.actorId ? <span className="text-xs text-admin-fg-muted">by {e.actorId}</span> : null}
                </div>
                {e.details && e.details !== '{}' ? <pre className="mt-1 overflow-x-auto whitespace-pre-wrap text-xs text-admin-fg-muted">{e.details}</pre> : null}
              </li>
            ))}
            {data.events.length === 0 ? <li className="text-sm text-admin-fg-muted">No events.</li> : null}
          </ol>
        </Section>

        {canManage && s.state !== 'invalidated' ? <InvalidatePanel id={id} reference={s.reference} onDone={load} /> : null}
      </div>
    </AdminPageShell>
  );
}

type Act = <T>(key: string, call: () => Promise<T>, success: string) => Promise<T | null>;

function SpeakingPanel({ data, id, canManage, busy, act, speakingState }: {
  data: MockExamSittingDetail; id: string; canManage: boolean; busy: string | null; act: Act; speakingState: string;
}) {
  const current = data.view.booking;
  const currentRow = current ? data.bookings.find((b) => b.id === current.id) : undefined;
  const confirmed = current?.status === 'confirmed';
  const [problem, setProblem] = useState({ kind: 'no_show' as 'no_show' | 'incomplete', note: '' });
  const [meeting, setMeeting] = useState({ joinUrl: '', hostUrl: '' });
  const [materials, setMaterials] = useState<MockExamMaterials | null>(null);
  const [slots, setSlots] = useState<MockExamSlots | null>(null);
  const [slotKey, setSlotKey] = useState('');
  const [reason, setReason] = useState('');
  const [confirm, setConfirm] = useState<'rebook' | 'close' | null>(null);

  const chosen = slots?.slots.find((x) => `${x.mentorId}|${x.startUtc}` === slotKey) ?? null;
  const mentorRoute = data.sitting.speakingRoute === 'mentor';
  // Mirrors the server's Close rule: not once Speaking is scored, not completed, forfeited or being assessed.
  const resolved = ['scored', 'not_completed', 'forfeited', 'assessing'].includes(speakingState);

  return (
    <Section title="Speaking"
      description={mentorRoute ? 'Real Speaking Mentor appointment. Times in UK time; the candidate sees their own time zone.' : 'Live Virtual Patient: no appointment.'}>
      {current ? (
        <dl className="grid gap-3 sm:grid-cols-3 lg:grid-cols-6">
          <Field label="Appointment"><State map={BOOKING_STATUS_LABEL} value={current.status} /></Field>
          <Field label="Start">{fmt(current.startUtc)}</Field>
          <Field label="End">{fmt(current.endUtc)}</Field>
          <Field label="Mentor">{current.mentor ?? 'Not assigned'}</Field>
          <Field label="Reschedules">{current.rescheduleCount} of {current.rescheduleLimit}</Field>
          <Field label="Meeting">
            {current.meetingReady ? <Badge variant="success" size="sm">Ready</Badge> : <Badge variant="warning" size="sm">Not ready</Badge>}
            {currentRow ? <span className="block text-xs text-admin-fg-muted">{currentRow.zoomStatus}{currentRow.zoomError ? `: ${currentRow.zoomError}` : ''}</span> : null}
            {current.joinUrl ? <a href={current.joinUrl} target="_blank" rel="noreferrer" className="block text-xs text-admin-primary hover:underline">Candidate join link</a> : null}
          </Field>
        </dl>
      ) : mentorRoute ? <p className="text-sm text-admin-fg-muted">No appointment booked yet.</p> : null}

      {data.bookings.length > 0 ? (
        <Table caption="Appointment history" head={['Created', 'Start', 'Status', 'Zoom', 'Reschedules', 'Policy', 'Completion confirmed', 'Forfeited']}>
          {data.bookings.map((b) => (
            <tr key={b.id} className="border-t border-admin-border">
              <td className="p-2 whitespace-nowrap text-xs">{fmt(b.createdAt)}</td>
              <td className="p-2 whitespace-nowrap text-xs">{fmt(b.startUtc)}</td>
              <td className="p-2"><State map={BOOKING_STATUS_LABEL} value={b.status} /></td>
              <td className="p-2 text-xs">{b.zoomStatus}{b.zoomError ? <span className="block text-admin-fg-muted">{b.zoomError}</span> : null}</td>
              <td className="p-2 tabular-nums">{b.rescheduleCount}</td>
              <td className="p-2 text-xs">{b.policyVersion} · {fmt(b.policyAcceptedAt)}</td>
              <td className="p-2 whitespace-nowrap text-xs">{fmt(b.completionConfirmedAt)}{b.completionConfirmedBy ? ` by ${b.completionConfirmedBy}` : ''}</td>
              <td className="p-2 whitespace-nowrap text-xs">{fmt(b.forfeitedAt)}</td>
            </tr>
          ))}
        </Table>
      ) : null}

      {canManage && current && confirmed ? (
        <div className="flex flex-wrap gap-2">
          <Button size="sm" variant="ghost" loading={busy === 'materials'}
            onClick={() => void act('materials', async () => { setMaterials(await adminMockExams.materials(current.id)); }, 'Role-player material loaded.')}>
            Role-player material
          </Button>
        </div>
      ) : null}
      {materials ? <MaterialsView materials={materials} /> : null}

      {canManage && current && confirmed ? (
        <div className="grid gap-4 lg:grid-cols-2">
          <div className="space-y-2 rounded border border-admin-border p-3">
            <h3 className="text-xs font-semibold uppercase text-admin-fg-muted">Appointment outcome</h3>
            <Button size="sm" loading={busy === 'complete'}
              onClick={() => void act('complete', () => adminMockExams.completeBooking(current.id), 'Session marked as completed; the mentor assessment is now due.')}>
              Mark session completed
            </Button>
            <p className="text-xs text-admin-fg-muted">Allowed from 10 minutes after the start, once Listening, Reading and Writing are done.</p>
            <div className="flex flex-wrap items-end gap-2">
              <NativeSelect label="Problem" value={problem.kind} onChange={(e) => setProblem({ ...problem, kind: e.target.value as 'no_show' | 'incomplete' })}
                options={[{ value: 'no_show', label: 'Candidate no-show' }, { value: 'incomplete', label: 'Session incomplete' }]} wrapperClassName="w-48" />
              <Input label="Note" value={problem.note} maxLength={500} onChange={(e) => setProblem({ ...problem, note: e.target.value })} wrapperClassName="min-w-[14rem] flex-1" />
              <Button size="sm" variant="destructive" loading={busy === 'problem'}
                onClick={() => void act('problem', () => adminMockExams.reportProblem(current.id, problem.kind, problem.note.trim()), 'Problem recorded under the no-show policy.')}>
                Record problem
              </Button>
            </div>
          </div>
          <div className="space-y-2 rounded border border-admin-border p-3">
            <h3 className="text-xs font-semibold uppercase text-admin-fg-muted">Meeting link</h3>
            <Input label="Candidate join link (https)" value={meeting.joinUrl} onChange={(e) => setMeeting({ ...meeting, joinUrl: e.target.value })} />
            <Input label="Host link (https)" value={meeting.hostUrl} onChange={(e) => setMeeting({ ...meeting, hostUrl: e.target.value })} />
            <div className="flex flex-wrap gap-2">
              <Button size="sm" variant="secondary" loading={busy === 'meeting'} disabled={!meeting.joinUrl.trim() || !meeting.hostUrl.trim()}
                onClick={() => void act('meeting', () => adminMockExams.setMeeting(current.id, { joinUrl: meeting.joinUrl.trim(), hostUrl: meeting.hostUrl.trim(), retryAutomatic: false }), 'Meeting link saved.')}>
                Set link manually
              </Button>
              <Button size="sm" variant="ghost" loading={busy === 'zoom-retry'}
                onClick={() => void act('zoom-retry', () => adminMockExams.setMeeting(current.id, { retryAutomatic: true }), 'Automatic Zoom creation will retry.')}>
                Retry automatic Zoom
              </Button>
            </div>
          </div>
        </div>
      ) : null}

      {canManage && mentorRoute && data.bookings.length > 0 ? (
        <div className="space-y-2 rounded border border-admin-border p-3">
          <h3 className="text-xs font-semibold uppercase text-admin-fg-muted">Rebook (platform responsible)</h3>
          <p className="text-xs text-admin-fg-muted">Moves the appointment to a new slot without counting a reschedule, without a policy acceptance and without a charge. The candidate is told by email.</p>
          <div className="flex flex-wrap items-end gap-2">
            <Button size="sm" variant="ghost" loading={busy === 'slots'}
              onClick={() => void act('slots', async () => { setSlots(await adminMockExams.slots(id)); setSlotKey(''); }, 'Free slots loaded.')}>
              Find free slots
            </Button>
            {slots ? (
              <NativeSelect label={`Free slot (${slots.slots.length}, ${slots.sessionMinutes} min)`} value={slotKey} onChange={(e) => setSlotKey(e.target.value)} wrapperClassName="min-w-[20rem]"
                options={[{ value: '', label: slots.slots.length ? 'Choose a slot…' : 'No free slots' },
                  ...slots.slots.map((x) => ({ value: `${x.mentorId}|${x.startUtc}`, label: `${fmt(x.startUtc)} · ${x.mentor}` }))]} />
            ) : null}
            {slots ? <Button size="sm" disabled={!chosen} loading={busy === 'rebook'} onClick={() => setConfirm('rebook')}>Rebook…</Button> : null}
          </div>
        </div>
      ) : null}

      {canManage ? (
        <div className="space-y-2 rounded border border-admin-border p-3">
          <h3 className="text-xs font-semibold uppercase text-admin-fg-muted">Speaking section</h3>
          <Input label="Reason (required, kept in the audit trail)" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
          <div className="flex flex-wrap gap-2">
            {speakingState === 'not_completed' ? (
              <Button size="sm" variant="secondary" disabled={!reason.trim()} loading={busy === 'reopen'}
                onClick={() => void act('reopen', () => adminMockExams.reopenSpeaking(id, reason.trim()), 'Speaking reopened.').then((r) => { if (r) setReason(''); })}>
                Reopen Speaking
              </Button>
            ) : null}
            {!resolved ? (
              <Button size="sm" variant="destructive" disabled={!reason.trim()} loading={busy === 'close'} onClick={() => setConfirm('close')}>Close Speaking…</Button>
            ) : null}
          </div>
          <p className="text-xs text-admin-fg-muted">
            Reopen is for a Speaking section marked not completed. Close ends Speaking as not completed so the Mock can finish with an incomplete summary
            {mentorRoute ? '; on the Real Speaking Mentor route the mentor unit is forfeited' : ''}.
          </p>
        </div>
      ) : null}

      <BillingConfirmDialog
        open={confirm === 'rebook'}
        title="Rebook this appointment?"
        description={chosen ? `New time ${fmt(chosen.startUtc)} with ${chosen.mentor}. The current appointment is cancelled as platform-responsible: no reschedule is counted and the candidate is emailed.` : ''}
        confirmLabel="Rebook"
        variant="warning"
        loading={busy === 'rebook'}
        onConfirm={() => {
          setConfirm(null);
          if (chosen) void act('rebook', () => adminMockExams.rebook(id, chosen.mentorId, chosen.startUtc), 'Appointment rebooked.').then((r) => { if (r !== null) { setSlots(null); setSlotKey(''); } });
        }}
        onCancel={() => setConfirm(null)}
      />
      <BillingConfirmDialog
        open={confirm === 'close'}
        title="Close Speaking as not completed?"
        description={`Speaking for this Mock ends without a score${mentorRoute ? ' and the Real Speaking Mentor unit is forfeited' : ''}. Reason: ${reason.trim()}`}
        confirmLabel="Close Speaking"
        variant="danger"
        loading={busy === 'close'}
        onConfirm={() => {
          setConfirm(null);
          void act('close', () => adminMockExams.closeSpeaking(id, reason.trim()), 'Speaking closed.').then((r) => { if (r) setReason(''); });
        }}
        onCancel={() => setConfirm(null)}
      />
    </Section>
  );
}

function MaterialsView({ materials }: { materials: MockExamMaterials }) {
  return (
    <div className="grid gap-3 lg:grid-cols-2">
      {materials.cards.map((c) => (
        <div key={c.number} className="space-y-1 rounded border border-admin-border p-3 text-sm">
          <p className="font-semibold">Card {c.number}{c.title ? `: ${c.title}` : ''}</p>
          <p className="text-xs text-admin-fg-muted">
            {[c.setting, c.candidateRole && `Candidate: ${c.candidateRole}`, c.interlocutorRole && `Role-player: ${c.interlocutorRole}`,
              c.patientName && `Patient: ${c.patientName}${c.patientAge != null ? ` (${c.patientAge})` : ''}`].filter(Boolean).join(' · ')}
          </p>
          {c.rolePlayer ? (
            <>
              {c.rolePlayer.background ? <p className="whitespace-pre-wrap">{c.rolePlayer.background}</p> : null}
              {c.rolePlayer.tasks ? <pre className="whitespace-pre-wrap text-xs">{asText(c.rolePlayer.tasks)}</pre> : null}
              {c.rolePlayer.opening ? <p className="text-xs"><span className="font-medium">Opening:</span> {c.rolePlayer.opening}</p> : null}
            </>
          ) : <p className="text-xs text-admin-fg-muted">No role-player card stored.</p>}
          <details className="text-xs">
            <summary className="cursor-pointer text-admin-fg-muted">Candidate card</summary>
            {c.background ? <p className="mt-1 whitespace-pre-wrap">{c.background}</p> : null}
            {c.tasks ? <pre className="mt-1 whitespace-pre-wrap">{asText(c.tasks)}</pre> : null}
          </details>
        </div>
      ))}
    </div>
  );
}

function InvalidatePanel({ id, reference, onDone }: { id: string; reference: string; onDone: () => void }) {
  const [reason, setReason] = useState('');
  const [open, setOpen] = useState(false);
  const [phrase, setPhrase] = useState('');
  const [loading, setLoading] = useState(false);

  async function invalidate() {
    setLoading(true);
    try {
      const result = await adminMockExams.invalidate(id, reason.trim());
      const restored = result.restored.reduce((n, r) => n + r.quantity, 0);
      toast.success(`Mock ${reference} invalidated. ${restored} replacement unit${restored === 1 ? '' : 's'} restored.`, { id: 'mock-sitting-invalidate' });
      setOpen(false);
      setReason('');
      onDone();
    } catch (err) {
      toast.error(errorMessage(err, 'The Mock could not be invalidated.'), { id: 'mock-sitting-invalidate' });
    } finally {
      setLoading(false);
      setPhrase('');
    }
  }

  return (
    <section className="space-y-3 rounded-lg border border-admin-danger/40 p-4">
      <h2 className="text-sm font-semibold text-admin-danger">Invalidate this Mock (technical failure)</h2>
      <p className="text-xs text-admin-fg-muted">
        Cancels the Speaking appointment and open assessments, stops queued emails and hides the result. If the Mock had started, one replacement unit of each entitlement it used is restored (upgrades included); if it never started, its reservations are released. Earlier Mocks are untouched.
      </p>
      <Input label="Reason (at least 5 characters; kept in the audit trail)" value={reason} maxLength={500} onChange={(e) => setReason(e.target.value)} />
      <Button size="sm" variant="destructive" disabled={reason.trim().length < 5} onClick={() => setOpen(true)}>Invalidate…</Button>
      <BillingConfirmDialog
        open={open}
        title={`Invalidate Mock ${reference}?`}
        description={`This cannot be undone. Reason: ${reason.trim()}`}
        confirmPhrase="INVALIDATE"
        confirmInput={phrase}
        onConfirmInputChange={setPhrase}
        confirmLabel="Invalidate"
        variant="danger"
        loading={loading}
        onConfirm={() => void invalidate()}
        onCancel={() => { setOpen(false); setPhrase(''); }}
      />
    </section>
  );
}
