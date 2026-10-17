'use client';

import { Suspense } from 'react';
import dynamic from 'next/dynamic';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { PageHeader } from '@/components/admin/ui/page-header';

const loading = () => <p className="text-sm text-muted">Loading…</p>;
const Gateways = dynamic(() => import('@/components/admin/billing/panels/gateways-panel'), { loading });
const Methods = dynamic(() => import('@/components/admin/billing/panels/methods-panel'), { loading });
const Stripe = dynamic(() => import('@/components/admin/billing/panels/stripe-panel'), { loading });
const Bank = dynamic(() => import('@/components/admin/billing/panels/bank-panel'), { loading });
const Routes = dynamic(() => import('@/components/admin/billing/panels/routes-panel'), { loading });

const TABS: HubTab[] = [
  { id: 'gateways', label: 'Gateways', render: () => <Gateways /> },
  { id: 'methods', label: 'Methods', render: () => <Methods /> },
  { id: 'stripe', label: 'Stripe', render: () => <Stripe /> },
  { id: 'bank', label: 'Bank', render: () => <Bank /> },
  { id: 'routes', label: 'Routes', render: () => <Routes /> },
];

/** Every payment setting in one page: which gateways are on, how learners pay, and where money is routed. */
export default function AdminPaymentsHubPage() {
  return (
    <AdminPageShell>
      <PageHeader
        title="Payments"
        description="Payment gateways and their credentials, learner payment methods, Stripe accounts, bank accounts and gateway routing."
      />
      <Suspense fallback={null}>
        <HubTabs tabs={TABS} />
      </Suspense>
    </AdminPageShell>
  );
}
