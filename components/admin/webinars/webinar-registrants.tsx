'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import type { ColumnDef } from '@tanstack/react-table';
import { Download, RefreshCw, X } from 'lucide-react';
import { BillingConfirmDialog } from '@/components/admin/billing/confirm-dialog';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { DataTable } from '@/components/admin/ui/data-table';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import {
  adminWebinars,
  type WebinarAttendanceStatus,
  type WebinarRegistrant,
  type WebinarRegistrantDetail,
  type WebinarSegment,
} from '@/lib/api/webinars';
import {
  ATTENDANCE_LABEL,
  EMAIL_LABEL,
  MESSAGE_STATUS_LABEL,
  REGISTRATION_STATUS_LABEL,
  errorMessage,
  formatDuration,
  formatLondon,
  labelOf,
} from './shared';

type Pending = { kind: 'cancel' | 'erase'; registrant: WebinarRegistrant } | null;

function Segments({ rows }: { rows: WebinarSegment[] }) {
  if (rows.length === 0) return <p className="text-xs text-admin-fg-muted">No Zoom evidence for this person.</p>;
  return (
    <div className="overflow-x-auto">
    <table className="w-full text-xs">
      <thead className="text-left text-admin-fg-muted"><tr><th className="p-1">Joined (UK)</th><th className="p-1">Left (UK)</th><th className="p-1">Time</th><th className="p-1">Matched by</th><th className="p-1">Zoom name</th></tr></thead>
      <tbody>
        {rows.map((row) => (
          <tr key={row.id} className="border-t border-admin-border">
            <td className="p-1">{formatLondon(row.joinAt)}</td><td className="p-1">{formatLondon(row.leaveAt)}</td>
            <td className="p-1">{formatDuration(row.durationSeconds)}</td><td className="p-1">{row.matchedBy.replace('_', ' ')}</td><td className="p-1">{row.displayName ?? 'No name'}</td>
          </tr>
        ))}
      </tbody>
    </table>
    </div>
  );
}

function RegistrantDetailPanel({ webinarId, registrationId, onClose, onChanged }: {
  webinarId: string;
  registrationId: string;
  onClose: () => void;
  onChanged: () => void;
}) {
  const [detail, setDetail] = useState<WebinarRegistrantDetail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [attendance, setAttendance] = useState<WebinarAttendanceStatus>('attended');
  const [reason, setReason] = useState('');

  const load = useCallback(() => {
    adminWebinars.registrant(webinarId, registrationId).then(setDetail).catch((err) => setError(errorMessage(err, 'The registration could not be loaded.')));
  }, [webinarId, registrationId]);

  useEffect(load, [load]);

  async function run(name: string, action: () => Promise<unknown>, success: string): Promise<boolean> {
    setBusy(name);
    try {
      await action();
      toast.success(success, { id: `webinar-registrant-${name}` });
      load();
      onChanged();
      return true;
    } catch (err) {
      toast.error(errorMessage(err, 'That did not work.'), { id: `webinar-registrant-${name}` });
      return false;
    } finally {
      setBusy(null);
    }
  }

  if (error) return <InlineAlert variant="error">{error}</InlineAlert>;
  if (!detail) return <p className="text-sm text-admin-fg-muted">Loading…</p>;
  const r = detail.registration;
  const status = labelOf(REGISTRATION_STATUS_LABEL, r.status);
  const att = labelOf(ATTENDANCE_LABEL, r.attendanceStatus);
  return (
    <section className="space-y-4 rounded-lg border border-admin-border bg-admin-bg-subtle p-4" aria-label={`Registration of ${r.firstName} ${r.lastName}`}>
      <div className="flex items-start justify-between gap-2">
        <div>
          <h3 className="text-base font-semibold text-admin-fg-default">{r.firstName} {r.lastName}</h3>
          <p className="text-sm text-admin-fg-muted">{r.email}{r.phone ? ` · ${r.phone}` : ''}</p>
        </div>
        <Button size="sm" variant="ghost" startIcon={<X className="h-3.5 w-3.5" />} onClick={onClose}>Close</Button>
      </div>
      <dl className="grid gap-2 text-sm sm:grid-cols-2 lg:grid-cols-3">
        <div><dt className="text-xs text-admin-fg-muted">Registration</dt><dd><Badge variant={status.tone} size="sm">{status.label}</Badge></dd></div>
        <div><dt className="text-xs text-admin-fg-muted">Attendance</dt><dd><Badge variant={att.tone} size="sm">{att.label}</Badge>{r.attendanceSource ? <span className="ml-1 text-xs text-admin-fg-muted">({r.attendanceSource.replace('_', ' ')})</span> : null}</dd></div>
        <div><dt className="text-xs text-admin-fg-muted">Invitation email</dt><dd>{labelOf(EMAIL_LABEL, r.emailStatus).label}{r.confirmationSentAt ? ` · ${formatLondon(r.confirmationSentAt)}` : ''}</dd></div>
        <div><dt className="text-xs text-admin-fg-muted">Registered (UK)</dt><dd>{formatLondon(r.createdAt)}</dd></div>
        <div><dt className="text-xs text-admin-fg-muted">Profession / country</dt><dd>{r.profession ?? 'Not given'} / {r.country ?? 'Not given'}</dd></div>
        <div><dt className="text-xs text-admin-fg-muted">Source</dt><dd>{r.source ?? 'Not recorded'}{r.sourceCampaign ? ` (${r.sourceCampaign})` : ''}</dd></div>
        <div><dt className="text-xs text-admin-fg-muted">Zoom registrant</dt><dd className="break-all">{r.zoomRegistrantId ?? 'None'}{r.zoomStatus ? ` (${r.zoomStatus})` : ''}</dd></div>
        <div><dt className="text-xs text-admin-fg-muted">Time in Zoom</dt><dd>{formatDuration(r.totalDurationSeconds)} · {r.joinCount} join(s)</dd></div>
        <div><dt className="text-xs text-admin-fg-muted">Consent</dt><dd>Marketing {r.marketingConsent ? 'yes' : 'no'} · privacy v{r.privacyPolicyVersion} · account {r.linkedAccount ? 'linked' : 'not linked'}</dd></div>
      </dl>
      {r.zoomError ? <InlineAlert variant="error" title="Zoom">{r.zoomError}</InlineAlert> : null}
      {r.lastEmailError ? <InlineAlert variant="warning" title="Last email problem">{r.lastEmailError}</InlineAlert> : null}
      {r.attendanceOverrideReason ? (
        <p className="text-xs text-admin-fg-muted">Manual correction by {r.attendanceOverrideBy} on {formatLondon(r.attendanceOverrideAt)}: {r.attendanceOverrideReason}</p>
      ) : null}
      {r.anonymisedAt ? <InlineAlert variant="info">Personal data erased on {formatLondon(r.anonymisedAt)}.</InlineAlert> : null}

      {!r.anonymisedAt && r.status !== 'cancelled' ? (
        <div className="flex flex-wrap gap-2">
          {r.status === 'confirmed' || r.status === 'pending_approval' ? (
            <Button size="sm" loading={busy === 'resend'} onClick={() => void run('resend', () => adminWebinars.resend(webinarId, r.id), 'Invitation queued and sent again.')}>
              Resend invitation / Zoom link
            </Button>
          ) : null}
          {r.status === 'failed' || r.status === 'provisioning' || r.status === 'pending_approval' ? (
            <Button size="sm" variant="outline" loading={busy === 'zoom'} onClick={() => void run('zoom', () => adminWebinars.retryZoom(webinarId, r.id), 'Zoom registration retried.')}>
              Retry Zoom
            </Button>
          ) : null}
        </div>
      ) : null}

      {!r.anonymisedAt ? (
        <div className="space-y-2 rounded-lg border border-admin-border bg-admin-bg-default p-3">
          <h4 className="text-sm font-semibold">Correct attendance (audited)</h4>
          <div className="grid gap-2 sm:grid-cols-[12rem_1fr_auto] sm:items-end">
            <NativeSelect label="New status" value={attendance} onChange={(e) => setAttendance(e.target.value as WebinarAttendanceStatus)}
              options={[{ value: 'attended', label: 'Attended' }, { value: 'not_attended', label: 'Not attended' }, { value: 'unverified', label: 'Unverified' }, { value: 'registered', label: 'Clear correction (use Zoom)' }]} />
            <Input label="Reason (required, kept in the audit trail)" value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
            <Button size="sm" variant="secondary" disabled={reason.trim().length < 5} loading={busy === 'attendance'}
              onClick={() => void run('attendance', () => adminWebinars.correctAttendance(webinarId, r.id, attendance, reason.trim()), 'Attendance corrected.').then((ok) => { if (ok) setReason(''); })}>
              Save correction
            </Button>
          </div>
        </div>
      ) : null}

      <div className="space-y-1">
        <h4 className="text-sm font-semibold">Zoom attendance evidence</h4>
        <Segments rows={detail.segments} />
      </div>
      <div className="space-y-1">
        <h4 className="text-sm font-semibold">Emails</h4>
        {detail.messages.length === 0 ? <p className="text-xs text-admin-fg-muted">None yet.</p> : (
          <ul className="space-y-1 text-xs">
            {detail.messages.map((m) => (
              <li key={m.id} className="flex flex-wrap gap-2">
                <span className="text-admin-fg-muted">{formatLondon(m.createdAt)}</span>
                <span className="font-semibold">{m.kind.replace('_', ' ')}</span>
                <Badge variant={labelOf(MESSAGE_STATUS_LABEL, m.status).tone} size="sm">{labelOf(MESSAGE_STATUS_LABEL, m.status).label}</Badge>
                {m.lastError ? <span className="text-admin-fg-muted">{m.lastError}</span> : null}
              </li>
            ))}
          </ul>
        )}
      </div>
    </section>
  );
}

export function WebinarRegistrants({ webinarId, slug, canAct, onChanged }: { webinarId: string; slug: string; canAct: boolean; onChanged: () => void }) {
  const [rows, setRows] = useState<WebinarRegistrant[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [filter, setFilter] = useState({ q: '', registrationStatus: '', attendanceStatus: '', emailStatus: '' });
  // The search text is applied on Enter / Refresh, not on every keystroke.
  const [search, setSearch] = useState('');
  const [selected, setSelected] = useState<string | null>(null);
  const [pending, setPending] = useState<Pending>(null);
  const [pendingReason, setPendingReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [unmatched, setUnmatched] = useState<WebinarSegment[] | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setRows(await adminWebinars.registrants(webinarId, {
        q: filter.q || undefined,
        registrationStatus: filter.registrationStatus || undefined,
        attendanceStatus: filter.attendanceStatus || undefined,
        emailStatus: filter.emailStatus || undefined,
      }));
    } catch (err) {
      setError(errorMessage(err, 'The registrants could not be loaded.'));
    } finally {
      setLoading(false);
    }
  }, [webinarId, filter]);

  useEffect(() => {
    void load();
  }, [load]);

  const changed = () => {
    void load();
    onChanged();
  };

  async function confirmPending() {
    if (!pending) return;
    setBusy(true);
    try {
      if (pending.kind === 'cancel') await adminWebinars.cancelRegistration(webinarId, pending.registrant.id, 'Cancelled by an admin');
      else await adminWebinars.erase(webinarId, pending.registrant.id, 'Erased by an admin');
      toast.success(pending.kind === 'cancel' ? 'Registration cancelled.' : 'Personal data erased.', { id: 'webinar-registrant-pending' });
      setPending(null);
      setPendingReason('');
      changed();
    } catch (err) {
      toast.error(errorMessage(err, 'That did not work.'), { id: 'webinar-registrant-pending' });
    } finally {
      setBusy(false);
    }
  }

  const columns = useMemo<ColumnDef<WebinarRegistrant>[]>(() => [
    {
      id: 'name',
      header: 'Name',
      accessorFn: (row) => `${row.firstName} ${row.lastName} ${row.email}`,
      cell: ({ row }) => (
        <button type="button" className="text-left" onClick={() => setSelected(row.original.id)}>
          <span className="block font-semibold text-admin-fg-default hover:underline">{row.original.firstName} {row.original.lastName}</span>
          <span className="block text-xs text-admin-fg-muted">{row.original.email}</span>
        </button>
      ),
    },
    { id: 'phone', header: 'Phone', accessorFn: (row) => row.phone ?? '', cell: ({ row }) => <span className="text-xs">{row.original.phone ?? 'Not given'}</span> },
    { id: 'profession', header: 'Profession', accessorFn: (row) => row.profession ?? '', cell: ({ row }) => <span className="text-xs">{row.original.profession ?? 'Not given'}</span> },
    { id: 'country', header: 'Country', accessorFn: (row) => row.country ?? '', cell: ({ row }) => <span className="text-xs">{row.original.country ?? 'Not given'}</span> },
    { id: 'created', header: 'Signed up (UK)', accessorFn: (row) => row.createdAt, cell: ({ row }) => <span className="whitespace-nowrap text-xs">{formatLondon(row.original.createdAt)}</span> },
    {
      id: 'status', header: 'Registration / Zoom', accessorFn: (row) => row.status,
      cell: ({ row }) => {
        const s = labelOf(REGISTRATION_STATUS_LABEL, row.original.status);
        return <span className="flex flex-col gap-0.5"><Badge variant={s.tone} size="sm">{s.label}</Badge><span className="max-w-[10rem] truncate text-2xs text-admin-fg-muted">{row.original.zoomRegistrantId ?? ''}</span></span>;
      },
    },
    {
      id: 'email', header: 'Email', accessorFn: (row) => row.emailStatus,
      cell: ({ row }) => { const e = labelOf(EMAIL_LABEL, row.original.emailStatus); return <Badge variant={e.tone} size="sm">{e.label}</Badge>; },
    },
    {
      id: 'attendance', header: 'Attendance', accessorFn: (row) => row.attendanceStatus,
      cell: ({ row }) => {
        const a = labelOf(ATTENDANCE_LABEL, row.original.attendanceStatus);
        return <span className="flex flex-col gap-0.5"><Badge variant={a.tone} size="sm">{a.label}</Badge>{row.original.attendanceSource === 'manual_correction' ? <span className="text-2xs text-admin-fg-muted">manual</span> : null}</span>;
      },
    },
    { id: 'duration', header: 'Time in Zoom', accessorFn: (row) => row.totalDurationSeconds ?? -1, cell: ({ row }) => <span className="text-xs tabular-nums">{formatDuration(row.original.totalDurationSeconds)}</span> },
    { id: 'source', header: 'Source', accessorFn: (row) => row.source ?? '', cell: ({ row }) => <span className="text-xs">{row.original.source ?? 'Not recorded'}</span> },
    {
      id: 'actions', header: '', enableSorting: false,
      cell: ({ row }) => canAct && !row.original.anonymisedAt ? (
        <div className="flex justify-end gap-1">
          {row.original.status !== 'cancelled' ? (
            <Button size="sm" variant="ghost" onClick={() => { setPendingReason(''); setPending({ kind: 'cancel', registrant: row.original }); }}>Cancel</Button>
          ) : null}
          <Button size="sm" variant="ghost" onClick={() => { setPendingReason(''); setPending({ kind: 'erase', registrant: row.original }); }}>Erase</Button>
        </div>
      ) : null,
    },
  ], [canAct]);

  return (
    <div className="space-y-4">
      <form className="grid gap-2 sm:grid-cols-2 lg:grid-cols-5 lg:items-end" onSubmit={(e) => { e.preventDefault(); if (search !== filter.q) setFilter((f) => ({ ...f, q: search })); else void load(); }}>
        <Input label="Search name, email or phone" value={search} onChange={(e) => setSearch(e.target.value)} />
        <NativeSelect label="Registration" value={filter.registrationStatus} onChange={(e) => setFilter((f) => ({ ...f, registrationStatus: e.target.value }))}
          options={[{ value: '', label: 'Any' }, ...Object.entries(REGISTRATION_STATUS_LABEL).map(([value, item]) => ({ value, label: item.label }))]} />
        <NativeSelect label="Attendance" value={filter.attendanceStatus} onChange={(e) => setFilter((f) => ({ ...f, attendanceStatus: e.target.value }))}
          options={[{ value: '', label: 'Any' }, ...Object.entries(ATTENDANCE_LABEL).map(([value, item]) => ({ value, label: item.label }))]} />
        <NativeSelect label="Email" value={filter.emailStatus} onChange={(e) => setFilter((f) => ({ ...f, emailStatus: e.target.value }))}
          options={[{ value: '', label: 'Any' }, ...Object.entries(EMAIL_LABEL).map(([value, item]) => ({ value, label: item.label }))]} />
        <div className="flex gap-2">
          <Button type="submit" size="sm" variant="ghost" startIcon={<RefreshCw className="h-3.5 w-3.5" />} loading={loading}>Refresh</Button>
          <Button type="button" size="sm" variant="outline" startIcon={<Download className="h-3.5 w-3.5" />}
            onClick={() => void adminWebinars.exportCsv({ webinarId }, `${slug}-registrants.csv`).catch((err) => toast.error(errorMessage(err, 'The export failed.'), { id: 'webinar-export' }))}>
            CSV
          </Button>
        </div>
      </form>
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      <p className="text-xs text-admin-fg-muted">
        {rows.length} shown · {rows.filter((r) => r.status !== 'cancelled').length} active · {rows.filter((r) => r.attendanceStatus === 'attended').length} attended ·{' '}
        {rows.filter((r) => r.attendanceStatus === 'unverified').length} unverified · {rows.filter((r) => r.emailStatus === 'failed').length} email failed
      </p>
      {selected ? <RegistrantDetailPanel key={selected} webinarId={webinarId} registrationId={selected} onClose={() => setSelected(null)} onChanged={changed} /> : null}
      <DataTable columns={columns} data={rows} loading={loading} emptyMessage="No registrants match." searchPlaceholder="Filter this list..." />

      <div className="space-y-2">
        <Button size="sm" variant="ghost" onClick={() => adminWebinars.unmatched(webinarId).then(setUnmatched).catch((err) => toast.error(errorMessage(err, 'Could not load.'), { id: 'webinar-unmatched' }))}>
          Show Zoom participants that matched no registration
        </Button>
        {unmatched ? (
          unmatched.length === 0 ? <p className="text-xs text-admin-fg-muted">None in the last report.</p> : (
            <div className="overflow-x-auto">
            <table className="w-full text-xs">
              <thead className="text-left text-admin-fg-muted"><tr><th className="p-1">Zoom name</th><th className="p-1">Email</th><th className="p-1">Joined (UK)</th><th className="p-1">Time</th><th className="p-1">Note</th></tr></thead>
              <tbody>
                {unmatched.map((row) => (
                  <tr key={row.id} className="border-t border-admin-border">
                    <td className="p-1">{row.displayName ?? 'No name'}</td><td className="p-1">{row.email ?? '(hidden by Zoom)'}</td>
                    <td className="p-1">{formatLondon(row.joinAt)}</td><td className="p-1">{formatDuration(row.durationSeconds)}</td><td className="p-1">{row.matchedBy === 'staff' ? 'host / staff' : 'unmatched'}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            </div>
          )
        ) : null}
        <p className="text-xs text-admin-fg-muted">A display name alone is never used to mark someone as attended. If you can identify a person, use Correct attendance with a reason.</p>
      </div>

      <BillingConfirmDialog
        open={pending !== null}
        title={pending?.kind === 'cancel' ? 'Cancel this registration?' : 'Erase this registrant’s personal data?'}
        description={pending?.kind === 'cancel'
          ? `${pending.registrant.firstName} ${pending.registrant.lastName} will no longer be registered and their personal Zoom link is cancelled in Zoom. No email is sent.`
          : 'Name, email, phone and Zoom details are removed for good (counts stay in reports). This cannot be undone.'}
        confirmLabel={pending?.kind === 'cancel' ? 'Cancel registration' : 'Erase personal data'}
        variant="danger"
        loading={busy}
        confirmPhrase={pending?.kind === 'erase' ? 'ERASE' : undefined}
        confirmInput={pendingReason}
        onConfirmInputChange={setPendingReason}
        onConfirm={() => void confirmPending()}
        onCancel={() => setPending(null)}
      />
    </div>
  );
}
