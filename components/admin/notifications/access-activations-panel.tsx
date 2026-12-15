'use client';

import { useCallback, useEffect, useState } from 'react';
import { RefreshCw } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { Toast } from '@/components/ui/alert';
import { DataTable, type Column } from '@/components/ui/data-table';
import { Select } from '@/components/ui/form-controls';
import {
  fetchAdminAccessActivations,
  resendAdminAccessActivationEmail,
  type AccessActivationLedgerRow,
  type AccessEmailDelivery,
  type AccessEmailStage,
} from '@/lib/api/access-activations';

type ToastState = { message: string; variant: 'success' | 'error' } | null;

function statusVariant(status: string): 'success' | 'warning' | 'danger' | 'default' {
  if (status === 'delivered' || status === 'sent') return 'success';
  if (status === 'failed' || status === 'bounced') return 'danger';
  if (status === 'pending' || status === 'processing' || status === 'skipped' || status === 'suppressed') return 'warning';
  return 'default';
}

/** The honest e-mail stages the owner asked to see: never "sent" merely because an e-mail event was created. */
const EMAIL_STAGE_LABEL: Record<AccessEmailStage, string> = {
  held: 'Held',
  queued: 'Queued',
  suppressed: 'Suppressed',
  failed: 'Failed',
  accepted: 'Provider accepted',
  delivered: 'Delivered',
  bounced: 'Bounced',
  skipped: 'Not sent',
  none: 'No e-mail',
};

function stageVariant(stage: AccessEmailStage): 'success' | 'warning' | 'danger' | 'default' {
  if (stage === 'delivered') return 'success';
  if (stage === 'failed' || stage === 'bounced') return 'danger';
  if (stage === 'held' || stage === 'queued' || stage === 'suppressed' || stage === 'accepted') return 'warning';
  return 'default';
}

function EmailDeliveryCell({ delivery }: { delivery: AccessEmailDelivery }) {
  return (
    <div className="space-y-1">
      <Badge variant={stageVariant(delivery.stage)}>{EMAIL_STAGE_LABEL[delivery.stage] ?? delivery.label}</Badge>
      <ul className="space-y-0.5 text-xs text-admin-fg-muted">
        {delivery.queuedAt ? <li>Queued {formatWhen(delivery.queuedAt)}</li> : null}
        {delivery.acceptedAt ? <li>Provider accepted {formatWhen(delivery.acceptedAt)}</li> : null}
        {delivery.deliveredAt ? <li>Delivered {formatWhen(delivery.deliveredAt)}</li> : null}
      </ul>
      {delivery.providerMessageId ? (
        <p className="max-w-[18rem] break-all text-xs text-admin-fg-muted">Message id {delivery.providerMessageId}</p>
      ) : null}
      {delivery.error ? <p className="max-w-[18rem] break-words text-xs text-admin-fg-muted">{delivery.error}</p> : null}
      {delivery.history.length > 1 ? (
        <details className="text-xs text-admin-fg-muted">
          <summary className="cursor-pointer">Retry history ({delivery.history.length})</summary>
          <ol className="mt-1 space-y-0.5">
            {delivery.history.map((attempt, index) => (
              <li key={`${attempt.attemptedAt}-${index}`}>
                {formatWhen(attempt.attemptedAt)} &middot; {attempt.status}
                {attempt.error ? ` - ${attempt.error}` : ''}
              </li>
            ))}
          </ol>
        </details>
      ) : null}
    </div>
  );
}

function formatWhen(value: string | null): string {
  if (!value) return 'No date';
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? 'No date' : date.toLocaleString('en-GB', { dateStyle: 'medium', timeStyle: 'short' });
}

/**
 * Notices > Access: every "your access is ready" activation with its event trigger, masked recipient, item, timestamps,
 * delivery status, retry count and error, plus a safe e-mail resend. Reads the activation ledger the interceptor writes in
 * the grant's own transaction; the e-mail send status comes from the existing notification delivery audit.
 */
export function AccessActivationsPanel() {
  const [rows, setRows] = useState<AccessActivationLedgerRow[]>([]);
  const [total, setTotal] = useState(0);
  const [status, setStatus] = useState('');
  const [emailStage, setEmailStage] = useState('');
  const [loading, setLoading] = useState(true);
  const [resendingId, setResendingId] = useState<string | null>(null);
  const [toast, setToast] = useState<ToastState>(null);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const response = await fetchAdminAccessActivations({ status: status || undefined, take: 100 });
      setRows(response.items);
      setTotal(response.total);
    } catch (error) {
      setToast({ message: error instanceof Error ? error.message : 'Unable to load access activations.', variant: 'error' });
    } finally {
      setLoading(false);
    }
  }, [status]);

  useEffect(() => {
    void load();
  }, [load]);

  const resend = useCallback(
    async (row: AccessActivationLedgerRow) => {
      setResendingId(row.id);
      try {
        await resendAdminAccessActivationEmail(row.id);
        setToast({ message: 'Email queued. The delivery status updates once the provider answers.', variant: 'success' });
        await load();
      } catch (error) {
        setToast({
          message: error instanceof Error ? error.message : 'The email could not be resent. Wait a minute between resends; the access must still be usable and the address verified.',
          variant: 'error',
        });
      } finally {
        setResendingId(null);
      }
    },
    [load],
  );

  const columns: Column<AccessActivationLedgerRow>[] = [
    { key: 'when', header: 'Recorded', render: (row) => <span className="text-xs">{formatWhen(row.recordedAt)}</span> },
    {
      key: 'item',
      header: 'Item',
      render: (row) => (
        <div className="min-w-0">
          <p className="break-words text-sm font-semibold text-admin-fg-strong">{row.item}</p>
          <p className="text-xs text-admin-fg-muted">
            {row.category || row.kind} &middot; {row.label}
          </p>
        </div>
      ),
    },
    { key: 'recipient', header: 'Recipient', render: (row) => <span className="text-xs">{row.recipientMasked}</span> },
    { key: 'trigger', header: 'Trigger', hideOnMobile: true, render: (row) => <span className="text-xs">{row.trigger.replace(/_/g, ' ')}</span> },
    {
      key: 'status',
      header: 'Activation',
      render: (row) => (
        <div className="space-y-1">
          <Badge variant={statusVariant(row.status)}>{row.status}</Badge>
          {row.statusReason ? <p className="text-xs text-admin-fg-muted">{row.statusReason.replace(/_/g, ' ')}</p> : null}
          {row.attempts > 1 ? <p className="text-xs text-admin-fg-muted">{row.attempts} attempts</p> : null}
        </div>
      ),
    },
    {
      key: 'email',
      header: 'Email',
      render: (row) =>
        row.emailDelivery && row.emailDelivery.stage !== 'none' ? (
          <EmailDeliveryCell delivery={row.emailDelivery} />
        ) : row.emailEventId ? (
          <div className="space-y-1">
            <Badge variant={statusVariant(row.emailStatus ?? 'pending')}>{row.emailStatus ?? 'queued'}</Badge>
            {/* The pipeline stores the provider's event name here too; only a failed or bounced send is an error. */}
            {row.emailError && (row.emailStatus === 'failed' || row.emailStatus === 'bounced')
              ? <p className="max-w-[18rem] break-words text-xs text-admin-fg-muted">{row.emailError}</p>
              : null}
            <p className="text-xs text-admin-fg-muted">{formatWhen(row.emailAttemptedAt)}</p>
          </div>
        ) : row.emailState === 'held_unverified' ? (
          <div className="space-y-1">
            <Badge variant="warning">held</Badge>
            <p className="max-w-[18rem] text-xs text-admin-fg-muted">
              Address not verified. A verification request was sent; this email goes out once, automatically, after verification.
            </p>
          </div>
        ) : (
          <span className="text-xs text-admin-fg-muted">{row.emailState === 'skipped' ? 'not sent' : 'none'}</span>
        ),
    },
    {
      key: 'ack',
      header: 'Seen on dashboard',
      hideOnMobile: true,
      render: (row) => <span className="text-xs">{row.acknowledgedAt ? formatWhen(row.acknowledgedAt) : 'Not yet'}</span>,
    },
    {
      key: 'actions',
      header: '',
      render: (row) =>
        row.status === 'delivered' && row.emailState !== 'held_unverified' ? (
          <Button
            type="button"
            size="sm"
            variant="secondary"
            loading={resendingId === row.id}
            onClick={() => void resend(row)}
          >
            Resend email
          </Button>
        ) : null,
    },
  ];

  return (
    <div className="space-y-4">
      {toast ? <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} /> : null}
      <Card>
        <CardHeader className="flex-col items-start gap-1">
          <CardTitle>Access activations</CardTitle>
          <CardDescription>
            One row per course, package, Recalls product or assessment that became usable. Template {rows[0]?.templateId ?? 'learner-access-granted.v2'}.
            {total > rows.length ? ` Showing the latest ${rows.length} of ${total}.` : ''}
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="flex flex-wrap items-end gap-3">
            <div className="w-48">
              <Select
                label="Activation status"
                value={status}
                onChange={(event) => setStatus(event.target.value)}
                options={[
                  { value: '', label: 'All' },
                  { value: 'pending', label: 'Pending' },
                  { value: 'delivered', label: 'Delivered' },
                  { value: 'skipped', label: 'Skipped' },
                ]}
              />
            </div>
            <div className="w-56">
              <Select
                label="Email status"
                value={emailStage}
                onChange={(event) => setEmailStage(event.target.value)}
                options={[
                  { value: '', label: 'All' },
                  ...(Object.keys(EMAIL_STAGE_LABEL) as AccessEmailStage[])
                    .filter((stage) => stage !== 'none')
                    .map((stage) => ({ value: stage, label: EMAIL_STAGE_LABEL[stage] })),
                ]}
              />
            </div>
            <Button type="button" variant="secondary" size="sm" onClick={() => void load()} loading={loading}>
              <RefreshCw className="mr-1 h-4 w-4" aria-hidden="true" />
              Refresh
            </Button>
          </div>
          {rows.length === 0 && !loading ? (
            <EmptyState title="No access activations yet" description="A row appears the moment a learner's access becomes usable." />
          ) : (
            <DataTable
              columns={columns}
              data={emailStage ? rows.filter((row) => row.emailDelivery?.stage === emailStage) : rows}
              keyExtractor={(row) => row.id}
            />
          )}
        </CardContent>
      </Card>
    </div>
  );
}
