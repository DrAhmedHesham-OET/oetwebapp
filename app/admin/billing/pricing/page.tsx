'use client';

import { Suspense, useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import dynamic from 'next/dynamic';
import { FileText } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { Button } from '@/components/admin/ui/button';
import { PageHeader } from '@/components/admin/ui/page-header';
import { InlineAlert } from '@/components/ui/alert';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { WalletTiersEditor } from '@/components/admin/billing/wallet-tiers-editor';
import { AiPackageEditor } from '@/components/admin/billing/ai-package-editor';
import { BillingCopyEditor } from '@/components/admin/billing/billing-copy-editor';
import { CheckoutPromoEditor } from '@/components/admin/billing/checkout-promo-editor';
import { PlanCatalogEditor } from '@/components/admin/billing/plan-catalog-editor';
import { AddOnCatalogEditor } from '@/components/admin/billing/addon-catalog-editor';
import {
  fetchAdminWalletTiers,
  replaceAdminWalletTiers,
  type AdminWalletTierInput,
  type AdminWalletTiersResponse,
} from '@/lib/api';
import { analytics } from '@/lib/analytics';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';

// The two large editors and the coupon list load only when their tab opens.
const loading = () => <p className="text-sm text-muted">Loading…</p>;
const SubscriptionsPackagesEditor = dynamic(
  () => import('@/components/admin/billing/subscriptions-packages-editor').then((m) => m.SubscriptionsPackagesEditor),
  { loading },
);
const StorefrontEditor = dynamic(
  () => import('@/components/admin/billing/storefront-editor').then((m) => m.StorefrontEditor),
  { loading },
);
const CouponsPanel = dynamic(() => import('@/components/admin/billing/panels/coupons-panel'), { loading });

function WalletTab({ canWrite }: { canWrite: boolean }) {
  const [data, setData] = useState<AdminWalletTiersResponse | null>(null);
  const [status, setStatus] = useState<'loading' | 'success' | 'error'>('loading');
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    void (async () => {
      try {
        const response = await fetchAdminWalletTiers();
        if (cancelled) return;
        setData(response);
        setStatus('success');
      } catch (err) {
        if (cancelled) return;
        setError(err instanceof Error ? err.message : 'Failed to load wallet top-up tiers.');
        setStatus('error');
      }
    })();
    return () => { cancelled = true; };
  }, []);

  const handleSave = useCallback(async (tiers: AdminWalletTierInput[]) => {
    const updated = await replaceAdminWalletTiers(tiers);
    setData(updated);
  }, []);

  if (status === 'loading') return <p className="text-sm text-muted">Loading wallet tiers…</p>;
  if (status === 'error') return <InlineAlert variant="error" title="Couldn’t load wallet tiers">{error ?? 'An unexpected error occurred.'}</InlineAlert>;
  if (!data) return null;

  return (
    <WalletTiersEditor
      key={`${data.source}:${data.tiers.length}`}
      initialTiers={data.tiers}
      defaultCurrency={data.currency || 'AUD'}
      source={data.source}
      onSave={handleSave}
      canWrite={canWrite}
    />
  );
}

function PricingHubInner() {
  const { user } = useAuth();
  const canReadBilling = hasPermission(user?.adminPermissions, AdminPermission.BillingRead, AdminPermission.BillingWrite);
  const canWriteCatalog = hasPermission(user?.adminPermissions, AdminPermission.BillingWrite, AdminPermission.BillingCatalogWrite);

  useEffect(() => { analytics.track('content_view', { page: 'admin-billing-pricing' }); }, []);

  // The one catalog: each package is edited once, here. `tab` ids are stable for old deep links
  // (?tab=wallet from the retired wallet-tiers page, ?tab=packages&code=… from the editors).
  const tabs = useMemo<HubTab[]>(
    () => [
      { id: 'plans', label: 'Plans', render: () => <PlanCatalogEditor canWrite={canWriteCatalog} /> },
      { id: 'addons', label: 'Add-ons', render: () => <AddOnCatalogEditor canWrite={canWriteCatalog} /> },
      { id: 'ai', label: 'AI packages', render: () => <AiPackageEditor canWrite={canWriteCatalog} /> },
      { id: 'packages', label: 'Packages', render: () => <SubscriptionsPackagesEditor canWrite={canWriteCatalog} /> },
      { id: 'storefront', label: 'Storefront', render: () => <StorefrontEditor canWrite={canWriteCatalog} /> },
      { id: 'wallet', label: 'Wallet', render: () => <WalletTab canWrite={canWriteCatalog} /> },
      { id: 'coupons', label: 'Coupons', render: () => <CouponsPanel /> },
      { id: 'promo', label: 'Checkout promo', render: () => <CheckoutPromoEditor canWrite={canWriteCatalog} /> },
      { id: 'copy', label: 'Copy', render: () => <BillingCopyEditor canWrite={canWriteCatalog} /> },
    ],
    [canWriteCatalog],
  );

  if (!canReadBilling) {
    return (
      <AdminPageShell>
        <NoBillingPermission requiredPermission={AdminPermission.BillingRead} />
      </AdminPageShell>
    );
  }

  return (
    <AdminPageShell>
      <PageHeader
        title="Pricing"
        description="Plans, add-ons, packages, storefront, wallet tiers, coupons, the checkout promo box and copy."
        actions={
          <Button asChild variant="ghost">
            <Link href="/admin/audit-logs?search=billing">
              <FileText className="mr-2 h-4 w-4" /> Audit log
            </Link>
          </Button>
        }
      />
      <HubTabs tabs={tabs} param="tab" />
    </AdminPageShell>
  );
}

export default function AdminPricingHubPage() {
  return (
    <Suspense fallback={<AdminPageShell><p className="text-sm text-muted">Loading…</p></AdminPageShell>}>
      <PricingHubInner />
    </Suspense>
  );
}
