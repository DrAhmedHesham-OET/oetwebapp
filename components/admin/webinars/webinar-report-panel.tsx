'use client';

import { useCallback, useEffect, useState } from 'react';
import { RefreshCw, RotateCcw } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import {
  adminWebinars,
  type WebinarAuditEntry,
  type WebinarBreakdownRow,
  type WebinarFunnelStep,
  type WebinarMessage,
  type WebinarReport,
} from '@/lib/api/webinars';
import { MESSAGE_STATUS_LABEL, SYNC_LABEL, errorMessage, formatDuration, formatLondon, labelOf, percent } from './shared';

export function FunnelBars({ steps }: { steps: WebinarFunnelStep[] }) {
  const max = Math.max(1, ...steps.map((s) => s.count));
  return (
    <section aria-label="Registration to attendance funnel" className="space-y-2 rounded-lg border border-admin-border p-4">
      <h3 className="text-sm font-semibold text-admin-fg-default">Registration to attendance</h3>
      {steps.map((step) => (
        <div key={step.label} className="grid grid-cols-[minmax(0,12rem)_1fr_auto] items-center gap-3 text-sm">
          <span className="truncate text-admin-fg-muted">{step.label}</span>
          <span className="h-3 overflow-hidden rounded-full bg-admin-bg-subtle" aria-hidden="true">
            <span className="block h-full rounded-full bg-[var(--admin-primary)]" style={{ width: `${(step.count / max) * 100}%` }} />
          </span>
          <span className="tabular-nums">{step.count} <span className="text-xs text-admin-fg-muted">({percent(step.percentOfRegistrations)})</span></span>
        </div>
      ))}
    </section>
  );
}

function Breakdown({ title, rows }: { title: string; rows: WebinarBreakdownRow[] }) {
  return (
    <div className="rounded-lg border border-admin-border">
      <h3 className="border-b border-admin-border p-3 text-sm font-semibold text-admin-fg-default">{title}</h3>
      <table className="w-full text-sm">
        <thead className="text-left text-xs text-admin-fg-muted"><tr><th className="p-2">Value</th><th className="p-2">Registered</th><th className="p-2">Attended</th></tr></thead>
        <tbody>
          {rows.slice(0, 15).map((row) => (
            <tr key={row.label} className="border-t border-admin-border">
              <td className="p-2">{row.label}</td><td className="p-2 tabular-nums">{row.registrations}</td><td className="p-2 tabular-nums">{row.attended}</td>
            </tr>
          ))}
          {rows.length === 0 ? <tr><td className="p-2 text-admin-fg-muted" colSpan={3}>No data yet.</td></tr> : null}
        </tbody>
      </table>
    </div>
  );
}

/** Per-webinar report (brief section 5.1) with the manual Re-sync button. */
export function WebinarReportPanel({ webinarId, canSync, onSynced }: { webinarId: string; canSync: boolean; onSynced: () => void }) {
  const [report, setReport] = useState<WebinarReport | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [syncing, setSyncing] = useState(false);

  const load = useCallback(() => {
    adminWebinars.report(webinarId).then(setReport).catch((err) => setError(errorMessage(err, 'The report could not be loaded.')));
  }, [webinarId]);

  useEffect(load, [load]);

  async function sync() {
    setSyncing(true);
    try {
      const result = await adminWebinars.syncAttendance(webinarId);
      toast.success(result.message, { id: 'webinar-sync' });
      load();
      onSynced();
    } catch (err) {
      toast.error(errorMessage(err, 'Attendance could not be synced.'), { id: 'webinar-sync' });
    } finally {
      setSyncing(false);
    }
  }

  if (error) return <InlineAlert variant="error">{error}</InlineAlert>;
  if (!report) return <p className="text-sm text-admin-fg-muted">Loading…</p>;
  const sync_ = labelOf(SYNC_LABEL, report.attendanceSyncStatus);
  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <span className="text-admin-fg-muted">Attendance sync:</span>
        <Badge variant={sync_.tone} size="sm">{sync_.label}</Badge>
        {report.attendanceSyncedAt ? <span className="text-xs text-admin-fg-muted">last {formatLondon(report.attendanceSyncedAt)}</span> : null}
        {report.unmatchedParticipants > 0 ? <span className="text-xs text-admin-fg-muted">· {report.unmatchedParticipants} unmatched Zoom participant(s)</span> : null}
        {canSync && report.phase === 'completed' ? (
          <Button size="sm" variant="outline" startIcon={<RefreshCw className="h-3.5 w-3.5" />} loading={syncing} onClick={() => void sync()}>
            Re-sync attendance from Zoom
          </Button>
        ) : null}
      </div>
      {report.attendanceTrackingLimited ? (
        <InlineAlert variant="warning">Manual link mode: everyone used the same Zoom link, so attendance tracking is limited. People Zoom cannot match to a registration stay Unverified.</InlineAlert>
      ) : null}
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile label="Registrations" value={report.registrations} hint={`${report.cancelled} cancelled (not counted)`} />
        <KpiTile label="Confirmed in Zoom" value={report.confirmed} tone="info" />
        <KpiTile label="Attended (verified)" value={report.attended} tone="success" />
        <KpiTile label="No-show (complete report only)" value={report.noShow} />
        <KpiTile label="Unverified" value={report.unverified} tone={report.unverified > 0 ? 'warning' : 'default'} hint={`${report.awaitingAttendance} not synced yet`} />
        <KpiTile label="Show-up rate" value={percent(report.showUpRate)} hint={`of ${report.showUpDenominator} with determinable status`} />
        <KpiTile label="Time in Zoom" value={formatDuration(report.averageDurationSeconds)} hint={`average of ${report.durationKnownFor} with duration data`} />
        <KpiTile label="Email health" value={`${report.emailSent} sent`} tone={report.emailFailed > 0 ? 'danger' : 'default'}
          hint={`${report.emailFailed} failed · ${report.emailPending} pending${report.lastDeliveryAttemptAt ? ` · last ${formatLondon(report.lastDeliveryAttemptAt)}` : ''}`} />
      </div>
      {(report.publicLinkOpened ?? 0) > 0 ? (
        <InlineAlert variant="info">
          Public join link (no registration): {report.publicLinkOpened} opened the link and {report.publicLinkAttended ?? 0} are confirmed in the Zoom attendance report.
          They are not counted as registrations above. They appear in the registrant list and CSV with the source &quot;public_join&quot; and a made-up address, so there is no email or name for them.
        </InlineAlert>
      ) : null}
      <FunnelBars steps={report.funnel} />
      <div className="grid gap-4 lg:grid-cols-3">
        <Breakdown title="By profession" rows={report.byProfession} />
        <Breakdown title="By country" rows={report.byCountry} />
        <Breakdown title="By source" rows={report.bySource} />
      </div>
    </div>
  );
}

/** Every webinar email: confirmations, resends, reschedule/cancel notices, reminders, follow-ups, tests and alerts. */
export function WebinarMessageLog({ webinarId, canRetry }: { webinarId: string; canRetry: boolean }) {
  const [status, setStatus] = useState('');
  const [rows, setRows] = useState<WebinarMessage[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);

  const load = useCallback(() => {
    adminWebinars.messages(webinarId, status || undefined).then(setRows).catch((err) => setError(errorMessage(err, 'The send log could not be loaded.')));
  }, [webinarId, status]);

  useEffect(load, [load]);

  async function retry(message: WebinarMessage) {
    setBusy(message.id);
    try {
      const result = await adminWebinars.retryMessage(webinarId, message.id);
      toast.success(`Sent again: ${labelOf(MESSAGE_STATUS_LABEL, result.status).label}`, { id: 'webinar-retry' });
      load();
    } catch (err) {
      toast.error(errorMessage(err, 'The email could not be sent again.'), { id: 'webinar-retry' });
    } finally {
      setBusy(null);
    }
  }

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-end gap-2">
        <NativeSelect label="Status" value={status} onChange={(e) => setStatus(e.target.value)}
          options={[{ value: '', label: 'All' }, ...Object.entries(MESSAGE_STATUS_LABEL).map(([value, item]) => ({ value, label: item.label }))]} />
        <Button size="sm" variant="ghost" startIcon={<RefreshCw className="h-3.5 w-3.5" />} onClick={load}>Refresh</Button>
      </div>
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      <div className="overflow-x-auto rounded-lg border border-admin-border">
        <table className="w-full min-w-[820px] text-sm">
          <thead className="bg-admin-bg-subtle text-left text-xs text-admin-fg-muted">
            <tr><th className="p-2">Created (UK)</th><th className="p-2">Kind</th><th className="p-2">To</th><th className="p-2">Status</th><th className="p-2">Attempts</th><th className="p-2">Detail</th><th className="p-2" /></tr>
          </thead>
          <tbody>
            {(rows ?? []).map((row) => {
              const label = labelOf(MESSAGE_STATUS_LABEL, row.status);
              return (
                <tr key={row.id} className="border-t border-admin-border align-top">
                  <td className="whitespace-nowrap p-2 text-xs">{formatLondon(row.createdAt)}</td>
                  <td className="p-2">{row.kind.replace('_', ' ')}</td>
                  <td className="p-2 text-xs">{row.toEmail}</td>
                  <td className="p-2"><Badge variant={label.tone} size="sm">{label.label}</Badge>{row.sentAt ? <span className="block text-xs text-admin-fg-muted">{formatLondon(row.sentAt)}</span> : null}</td>
                  <td className="p-2 tabular-nums">{row.attempts}</td>
                  <td className="max-w-[24rem] p-2 text-xs text-admin-fg-muted">{row.subject ? <span className="block text-admin-fg-default">{row.subject}</span> : null}{row.lastError}{row.nextAttemptAt ? ` Next try ${formatLondon(row.nextAttemptAt)}.` : ''} <span className="block">By {row.requestedBy}</span></td>
                  <td className="p-2">
                    {canRetry && (row.status === 'failed' || row.status === 'unconfirmed') && row.kind !== 'test' ? (
                      <Button size="sm" variant="outline" startIcon={<RotateCcw className="h-3.5 w-3.5" />} loading={busy === row.id} onClick={() => void retry(row)}>Send again</Button>
                    ) : null}
                  </td>
                </tr>
              );
            })}
            {rows && rows.length === 0 ? <tr><td className="p-3 text-admin-fg-muted" colSpan={7}>No emails yet.</td></tr> : null}
          </tbody>
        </table>
      </div>
      <p className="text-xs text-admin-fg-muted">
        &quot;Unconfirmed&quot; means the provider did not answer in time: the email may still have arrived, so it is never re-sent automatically. Check with the registrant before sending again.
      </p>
    </div>
  );
}

export function WebinarAuditLog({ webinarId }: { webinarId: string }) {
  const [rows, setRows] = useState<WebinarAuditEntry[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  useEffect(() => {
    adminWebinars.audit(webinarId).then(setRows).catch((err) => setError(errorMessage(err, 'The audit trail could not be loaded.')));
  }, [webinarId]);
  if (error) return <InlineAlert variant="error">{error}</InlineAlert>;
  return (
    <div className="overflow-x-auto rounded-lg border border-admin-border">
      <table className="w-full min-w-[720px] text-sm">
        <thead className="bg-admin-bg-subtle text-left text-xs text-admin-fg-muted"><tr><th className="p-2">When (UK)</th><th className="p-2">Who</th><th className="p-2">What</th><th className="p-2">Details</th></tr></thead>
        <tbody>
          {(rows ?? []).map((row) => (
            <tr key={row.id} className="border-t border-admin-border align-top">
              <td className="whitespace-nowrap p-2 text-xs">{formatLondon(row.occurredAt)}</td>
              <td className="p-2 text-xs">{row.actorName}</td>
              <td className="p-2 text-xs font-semibold">{row.action.replace('webinar.', '').replace(/_/g, ' ')}</td>
              <td className="max-w-[32rem] break-words p-2 font-mono text-[11px] text-admin-fg-muted">{row.details}</td>
            </tr>
          ))}
          {rows && rows.length === 0 ? <tr><td className="p-3 text-admin-fg-muted" colSpan={4}>No changes recorded yet.</td></tr> : null}
        </tbody>
      </table>
    </div>
  );
}
