'use client';

import { useEffect, useState } from 'react';
import { CreditCard, Building2, Users } from 'lucide-react';
import { fetchSponsorBilling, isApiError, type SponsorBillingData, type SponsorInvoice } from '@/lib/api';
import { Card } from '@/components/ui/card';
import { DataTable, type Column } from '@/components/ui/data-table';
import { ErrorState } from '@/components/ui/empty-error';
import { StatCard } from '@/components/ui/stat-card';

const NOT_AVAILABLE = 'Not available';

function formatPounds(value: number | null | undefined): string {
  return typeof value === 'number' ? `£${value.toFixed(2)}` : NOT_AVAILABLE;
}

const invoiceColumns: Column<SponsorInvoice>[] = [
  { key: 'date', header: 'Date', render: (invoice) => new Date(invoice.createdAt).toLocaleDateString() },
  { key: 'learner', header: 'Learner', render: (invoice) => invoice.learnerEmail },
  { key: 'product', header: 'Product', render: (invoice) => invoice.productType ?? 'Not recorded', hideOnMobile: true },
  {
    key: 'amount',
    header: 'Amount',
    className: 'tabular-nums',
    render: (invoice) => `${invoice.amount.toFixed(2)} ${invoice.currency}`,
  },
  { key: 'status', header: 'Status', render: (invoice) => invoice.status },
];

export default function SponsorBillingPage() {
  const [data, setData] = useState<SponsorBillingData | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [reloadKey, setReloadKey] = useState(0);

  useEffect(() => {
    let cancelled = false;

    async function load() {
      try {
        const result = await fetchSponsorBilling();
        if (!cancelled) {
          setData(result);
        }
      } catch (err) {
        if (!cancelled) {
          setError(isApiError(err) ? err.userMessage : 'Failed to load billing data.');
        }
      } finally {
        if (!cancelled) {
          setLoading(false);
        }
      }
    }

    void load();
    return () => { cancelled = true; };
  }, [reloadKey]);

  if (loading) {
    return (
      <div className="space-y-6">
        <h1 className="text-2xl font-bold text-navy">Billing</h1>
        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          {[1, 2, 3].map((i) => (
            <div key={i} className="h-28 animate-pulse rounded-2xl border border-border bg-surface shadow-sm" />
          ))}
        </div>
      </div>
    );
  }

  if (error) {
    return (
      <div className="space-y-6">
        <h1 className="text-2xl font-bold text-navy">Billing</h1>
        <ErrorState
          title="Billing could not be loaded"
          message={error}
          onRetry={() => {
            setError(null);
            setLoading(true);
            setReloadKey((key) => key + 1);
          }}
        />
      </div>
    );
  }

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-2xl font-bold text-navy">Billing</h1>
        {data?.organizationName && (
          <p className="mt-1 text-sm text-muted">{data.organizationName}</p>
        )}
      </div>

      <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
        <StatCard
          label="Active Sponsorships"
          value={data?.totalSponsorships ?? NOT_AVAILABLE}
          icon={<Users />}
          tone="info"
        />
        <StatCard
          label="This Month"
          value={formatPounds(data?.currentMonthSpend)}
          icon={<CreditCard />}
          tone="warning"
        />
        <StatCard
          label="Total Spend"
          value={formatPounds(data?.totalSpend)}
          icon={<Building2 />}
        />
      </div>

      <Card padding="lg">
        <h2 className="text-lg font-bold text-navy mb-4">Billing Details</h2>
        <dl className="grid gap-4 sm:grid-cols-2">
          <div>
            <dt className="text-sm font-medium text-muted">Billing Cycle</dt>
            <dd className="mt-1 text-sm text-navy capitalize">{data?.billingCycle || NOT_AVAILABLE}</dd>
          </div>
          <div>
            <dt className="text-sm font-medium text-muted">Account</dt>
            <dd className="mt-1 text-sm text-navy">{data?.sponsorName || NOT_AVAILABLE}</dd>
          </div>
        </dl>
      </Card>

      <section aria-labelledby="sponsor-invoices-heading" className="space-y-3">
        <h2 id="sponsor-invoices-heading" className="text-lg font-bold text-navy">Invoices</h2>
        {(data?.invoices?.length ?? 0) === 0 ? (
          <Card padding="lg">
            <p className="text-sm text-muted">No invoices yet. Invoices will appear here once billing is active.</p>
          </Card>
        ) : (
          <DataTable
            aria-label="Invoices"
            columns={invoiceColumns}
            data={data?.invoices ?? []}
            keyExtractor={(invoice) => invoice.id}
          />
        )}
      </section>
    </div>
  );
}
