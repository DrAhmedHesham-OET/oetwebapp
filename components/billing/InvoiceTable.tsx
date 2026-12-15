'use client';

import { Download, ExternalLink, FileText } from 'lucide-react';

import { Skeleton } from '@/components/ui/skeleton';
import type { SubscriptionInvoice } from '@/lib/api';
import { formatMoney } from '@/lib/money';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';

/**
 * Renders the learner-side paginated invoice table used on
 * `/account/billing/invoices`. Stripe-hosted PDF + receipt URLs surface
 * as inline "Download" / "View" links.
 */

export interface InvoiceTableProps {
  invoices: SubscriptionInvoice[];
  loading?: boolean;
  emptyMessage?: string;
}

export function InvoiceTable({ invoices, loading, emptyMessage }: InvoiceTableProps) {
  const { formatLocale } = useLearnerTimeZone();
  if (loading) {
    return (
      <div className="space-y-2 rounded-2xl border border-border bg-surface p-4 shadow-sm" aria-label="Loading invoices">
        {[0, 1, 2, 3].map((i) => (
          <Skeleton key={i} className="h-10 w-full rounded-lg" />
        ))}
      </div>
    );
  }
  if (invoices.length === 0) {
    return (
      <div className="rounded-2xl border border-dashed border-border bg-background-light p-10 text-center">
        <FileText className="mx-auto h-8 w-8 text-muted" aria-hidden="true" />
        <p className="mt-3 text-sm text-muted">
          {emptyMessage ?? 'You have no invoices on record yet.'}
        </p>
      </div>
    );
  }

  return (
    <div className="overflow-x-auto rounded-2xl border border-border bg-surface shadow-sm">
      <table className="min-w-full divide-y divide-border text-sm">
        <thead className="bg-background-light text-left text-xs font-medium uppercase tracking-wider text-muted">
          <tr>
            <th scope="col" className="px-4 py-3">Date</th>
            <th scope="col" className="px-4 py-3">Number</th>
            <th scope="col" className="px-4 py-3">Description</th>
            <th scope="col" className="px-4 py-3">Status</th>
            <th scope="col" className="px-4 py-3 text-right">Amount</th>
            <th scope="col" className="px-4 py-3 text-right">Actions</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-border">
          {invoices.map((invoice) => (
            <tr key={invoice.invoiceId} className="hover:bg-background-light/50">
              <td className="whitespace-nowrap px-4 py-3 text-muted">
                {invoice.date ? formatLocale(invoice.date, 'date') : 'No date'}
              </td>
              <td className="px-4 py-3 font-medium text-navy">{invoice.number ?? invoice.invoiceId}</td>
              <td className="px-4 py-3 text-muted">{invoice.description ?? 'None'}</td>
              <td className="px-4 py-3">
                <StatusPill status={invoice.status} />
              </td>
              <td className="whitespace-nowrap px-4 py-3 text-right font-medium text-navy">
                {formatMoney(invoice.amount, { currency: invoice.currency })}
              </td>
              <td className="px-4 py-3 text-right text-xs">
                <div className="inline-flex items-center justify-end gap-2">
                  {invoice.pdfUrl ? (
                    <a
                      href={invoice.pdfUrl}
                      target="_blank"
                      rel="noreferrer"
                      className="inline-flex items-center gap-1 text-primary hover:underline"
                    >
                      <Download className="h-3.5 w-3.5" aria-hidden="true" /> PDF
                    </a>
                  ) : null}
                  {invoice.hostedInvoiceUrl ? (
                    <a
                      href={invoice.hostedInvoiceUrl}
                      target="_blank"
                      rel="noreferrer"
                      className="inline-flex items-center gap-1 text-primary hover:underline"
                    >
                      <ExternalLink className="h-3.5 w-3.5" aria-hidden="true" /> View
                    </a>
                  ) : null}
                </div>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function StatusPill({ status }: { status: string }) {
  const normalized = status.toLowerCase();
  const tone =
    normalized === 'paid'
      ? 'bg-success/10 text-success-strong'
      : normalized === 'pending' || normalized === 'open'
        ? 'bg-warning/10 text-warning-strong'
        : normalized === 'failed' || normalized === 'void' || normalized === 'uncollectible'
          ? 'bg-danger/10 text-danger-strong'
          : 'bg-background-light text-muted';
  return (
    <span
      className={`inline-flex items-center rounded-full px-2 py-0.5 text-2xs font-semibold uppercase tracking-wider ${tone}`}
    >
      {status || 'unknown'}
    </span>
  );
}
