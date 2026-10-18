'use client';

import { useState } from 'react';
import Link from 'next/link';
import { ArrowLeft, Database, RotateCcw } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { Button } from '@/components/admin/ui/button';
import {
  Card,
  CardContent,
  CardHeader,
  CardTitle,
} from '@/components/admin/ui/card';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { PageHeader } from '@/components/admin/ui/page-header';
import { InlineAlert } from '@/components/ui/alert';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { reseedOet2026Catalog, type Oet2026ReseedResponse } from '@/lib/api';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';

export default function AdminCatalogToolsPage() {
  const { user } = useAuth();
  const canWriteCatalog = hasPermission(
    user?.adminPermissions,
    AdminPermission.BillingWrite,
    AdminPermission.BillingCatalogWrite,
  );
  const [seeding, setSeeding] = useState(false);
  const [result, setResult] = useState<Oet2026ReseedResponse | null>(null);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  if (!user) return null;
  if (!canWriteCatalog) return <NoBillingPermission />;

  const handleReseed = async () => {
    setSeeding(true);
    setErrorMessage(null);
    setResult(null);
    try {
      const response = await reseedOet2026Catalog();
      setResult(response);
    } catch (err) {
      console.error(err);
      setErrorMessage(err instanceof Error ? err.message : 'Reseed failed.');
    } finally {
      setSeeding(false);
    }
  };

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Billing"
        title="Catalog seeder"
        description="Re-run the OET 2026 seeder. Existing rows refresh, nothing is deleted."
        icon={<Database aria-hidden className="h-5 w-5" />}
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Billing', href: '/admin/billing' },
          { label: 'Catalog tools' },
        ]}
        actions={
          <Button asChild variant="ghost" size="sm">
            <Link href="/admin/billing">
              <ArrowLeft className="mr-1.5 h-4 w-4" /> Back to Billing
            </Link>
          </Button>
        }
      />

      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-2">
            Re-seed catalog
            <InfoTip label="About the seeder" className="h-7 w-7">
              <ul className="list-disc space-y-1 pl-4">
                <li>
                  Reads <code className="break-all">backend/src/OetLearner.Api/Data/Seeds/oet-2026-catalog.json</code>:
                  20 plans, 7 add-ons and their packages.
                </li>
                <li>Upserts each plan and add-on by <code>Code</code>; nothing is deleted.</li>
                <li>Refreshes the active plan and add-on version snapshots.</li>
                <li>Pharmacy is created as draft and hidden.</li>
                <li>Use it after editing the manifest or if a SKU was archived by mistake.</li>
              </ul>
            </InfoTip>
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="flex flex-wrap gap-3">
            <Button onClick={handleReseed} loading={seeding} disabled={seeding} startIcon={<RotateCcw className="h-4 w-4" />}>
              {seeding ? 'Re-seeding…' : 'Re-seed now'}
            </Button>
          </div>

          {errorMessage && (
            <InlineAlert variant="error" title="Reseed failed">
              {errorMessage}
            </InlineAlert>
          )}

          {result && (
            <InlineAlert variant="success" title="Catalog seed result">
              <ul className="mt-2 grid gap-1 text-sm sm:grid-cols-2">
                <li>
                  Plans created: <strong>{result.plansCreated}</strong>
                </li>
                <li>
                  Plans updated: <strong>{result.plansUpdated}</strong>
                </li>
                <li>
                  Add-ons created: <strong>{result.addOnsCreated}</strong>
                </li>
                <li>
                  Add-ons updated: <strong>{result.addOnsUpdated}</strong>
                </li>
                <li>
                  Packages created: <strong>{result.packagesCreated}</strong>
                </li>
                <li>
                  Packages updated: <strong>{result.packagesUpdated}</strong>
                </li>
              </ul>
            </InlineAlert>
          )}
        </CardContent>
      </Card>
    </AdminPageShell>
  );
}
