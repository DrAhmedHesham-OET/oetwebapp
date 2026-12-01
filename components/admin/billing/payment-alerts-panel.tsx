'use client';

import { useCallback, useEffect, useState } from 'react';
import { RefreshCw, Send } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { toast } from '@/components/ui/toaster';
import {
  listAdminPaymentAlerts,
  resendAdminPaymentAlert,
  type AdminPaymentAlertDto,
  type ManualPaymentDto,
} from '@/lib/api';
import { formatProofAmount, titleiseProofValue } from './proof-order-summary';

// ── Ads-funnel fields on a payment row (docs/ADS-FUNNEL-2026-12-01.md). Every field is optional: an API build without
// them simply shows nothing. ──

const SOURCE_LABELS: Record<string, string> = { ads_page: 'Ads page', website: 'Website', app: 'App' };
const ACTIVATION_LABELS: Record<string, { label: string; variant: 'success' | 'warning' | 'info' }> = {
  active: { label: 'Active', variant: 'success' },
  held_for_setup: { label: 'Held for setup', variant: 'warning' },
  pending_verification: { label: 'Pending verification', variant: 'info' },
};

export function paymentSourceLabel(source: string | null | undefined): string | null {
  if (!source) return null;
  return SOURCE_LABELS[source] ?? titleiseProofValue(source);
}

export function activationDisplay(status: string | null | undefined) {
  if (!status) return null;
  return ACTIVATION_LABELS[status] ?? { label: titleiseProofValue(status), variant: 'info' as const };
}

export function registrationLabel(status: string | null | undefined): string | null {
  if (!status) return null;
  if (status === 'complete') return 'Complete';
  if (status === 'pending') return 'Pending';
  return titleiseProofValue(status);
}

/** "EGP 10,465.00 (rate 61.5)" when the method took another currency; null otherwise. */
export function payableSummary(row: ManualPaymentDto): string | null {
  if (row.payableAmount == null || !row.payableCurrency) return null;
  const amount = formatProofAmount(row.payableAmount, row.payableCurrency);
  return row.fxRate ? `${amount} (rate ${row.fxRate})` : amount;
}

const ALERT_STATUS_VARIANT: Record<string, 'success' | 'warning' | 'danger' | 'info' | 'muted'> = {
  sent: 'success',
  pending: 'warning',
  sending: 'info',
  retrying: 'warning',
  failed: 'danger',
  skipped: 'muted',
};

/**
 * The admin payment alerts (support@ email, WhatsApp when configured) written for one order, with their delivery
 * state and a Resend per row. Read-only apart from Resend, which the server audits.
 */
export function PaymentAlertsPanel({ quoteId }: { quoteId: string | null }) {
  const [rows, setRows] = useState<AdminPaymentAlertDto[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);

  const load = useCallback(async () => {
    if (!quoteId) return;
    setError(null);
    try {
      const result = await listAdminPaymentAlerts(quoteId);
      setRows(Array.isArray(result) ? result : []);
    } catch (err: unknown) {
      setRows([]);
      const message = (err as { userMessage?: string; message?: string } | null)?.userMessage
        ?? (err as { message?: string } | null)?.message;
      setError(message || 'Could not load the notifications for this order.');
    }
  }, [quoteId]);

  useEffect(() => {
    setRows(null);
    void load();
  }, [load]);

  async function resend(alert: AdminPaymentAlertDto) {
    if (busyId) return;
    setBusyId(alert.id);
    try {
      await resendAdminPaymentAlert(alert.id);
      toast.success(`${titleiseProofValue(alert.channel)} notification queued again.`);
      await load();
    } catch (err: unknown) {
      const message = (err as { userMessage?: string } | null)?.userMessage;
      toast.error(message || 'Could not resend this notification.');
    } finally {
      setBusyId(null);
    }
  }

  if (!quoteId) {
    return <p className="text-sm text-admin-fg-muted">This payment has no order id, so no notifications are linked to it.</p>;
  }

  return (
    <div className="space-y-2">
      <div className="flex items-center justify-between gap-2">
        <p className="text-xs text-admin-fg-muted">Email goes to support@oetwithdrhesham.co.uk only; WhatsApp when configured.</p>
        <Button variant="ghost" size="sm" onClick={() => void load()} startIcon={<RefreshCw className="h-4 w-4" />}>
          Refresh
        </Button>
      </div>
      {error ? <p className="text-sm text-[var(--admin-danger)]" role="alert">{error}</p> : null}
      {rows === null ? (
        <p className="text-sm text-admin-fg-muted" role="status">Loading notifications…</p>
      ) : rows.length === 0 ? (
        <p className="text-sm text-admin-fg-muted">No notifications recorded for this order yet.</p>
      ) : (
        <ul className="divide-y divide-admin-border rounded-lg border border-admin-border">
          {rows.map((alert) => (
            <li key={alert.id} className="flex flex-col gap-2 px-3 py-2.5 text-sm sm:flex-row sm:items-start sm:justify-between">
              <div className="min-w-0 space-y-0.5">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="font-medium text-admin-fg-strong">{titleiseProofValue(alert.eventKind)}</span>
                  <Badge variant="outline" size="sm">{titleiseProofValue(alert.channel)}</Badge>
                  <Badge variant={ALERT_STATUS_VARIANT[alert.status] ?? 'muted'} size="sm">{titleiseProofValue(alert.status)}</Badge>
                </div>
                <p className="break-all text-xs text-admin-fg-muted">To {alert.recipient}</p>
                <p className="text-xs tabular-nums text-admin-fg-muted">
                  {alert.attempts} {alert.attempts === 1 ? 'attempt' : 'attempts'}
                  {' · '}
                  {alert.sentAt ? `sent ${new Date(alert.sentAt).toLocaleString()}` : 'not sent yet'}
                </p>
                {alert.lastError ? (
                  <p className="break-words text-xs text-[var(--admin-danger)]">Last error: {alert.lastError}</p>
                ) : null}
              </div>
              <Button
                variant="secondary"
                size="sm"
                className="h-11 shrink-0 sm:h-8"
                disabled={busyId !== null}
                onClick={() => void resend(alert)}
                startIcon={<Send className="h-4 w-4" />}
              >
                {busyId === alert.id ? 'Sending…' : 'Resend'}
              </Button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
