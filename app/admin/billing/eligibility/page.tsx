'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { ArrowLeft, Download, ShieldCheck } from 'lucide-react';

import { KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Label } from '@/components/admin/ui/label';
import { PageHeader } from '@/components/admin/ui/page-header';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/admin/ui/select';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Switch } from '@/components/admin/ui/switch';
import { InlineAlert } from '@/components/ui/alert';
import { AddonEligibilityCheckPanel } from '@/components/admin/billing/addon-eligibility-check-panel';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { fetchEligibilityMatrix } from '@/lib/api';
import { exportToCsv } from '@/lib/csv-export';
import type { EligibilityMatrixResponse, EligibilityMatrixRow } from '@/lib/types/admin';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';

type LoadState = 'loading' | 'success' | 'error';
type ProfessionFilter = 'all' | 'medicine' | 'nursing' | 'pharmacy';
type CategoryFilter = 'all' | string;

export default function AdminEligibilityMatrixPage() {
  const { user } = useAuth();
  const canReadBilling = hasPermission(
    user?.adminPermissions,
    AdminPermission.BillingRead,
    AdminPermission.BillingWrite,
  );

  const [data, setData] = useState<EligibilityMatrixResponse | null>(null);
  const [status, setStatus] = useState<LoadState>('loading');
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  const [professionFilter, setProfessionFilter] = useState<ProfessionFilter>('all');
  const [categoryFilter, setCategoryFilter] = useState<CategoryFilter>('all');
  const [showDraft, setShowDraft] = useState(true);
  const [showHidden, setShowHidden] = useState(false);

  const load = useCallback(async () => {
    if (!canReadBilling) return;
    setStatus('loading');
    setErrorMessage(null);
    try {
      const response = await fetchEligibilityMatrix();
      setData(response);
      setStatus('success');
    } catch (err) {
      console.error('Failed to load eligibility matrix', err);
      setErrorMessage(err instanceof Error ? err.message : 'Failed to load eligibility matrix.');
      setStatus('error');
    }
  }, [canReadBilling]);

  useEffect(() => {
    void load();
  }, [load]);

  const filteredRows = useMemo<EligibilityMatrixRow[]>(() => {
    if (!data?.plans) return [];
    return data.plans.filter((row) => {
      if (!showDraft && row.isDraft) return false;
      if (!showHidden && !row.isVisible) return false;
      if (professionFilter !== 'all' && row.profession !== professionFilter && row.profession !== 'all') return false;
      if (categoryFilter !== 'all' && row.productCategory !== categoryFilter) return false;
      return true;
    });
  }, [data, professionFilter, categoryFilter, showDraft, showHidden]);

  const categories = useMemo<string[]>(() => {
    if (!data?.plans) return [];
    const set = new Set<string>();
    data.plans.forEach((row) => set.add(row.productCategory));
    return Array.from(set).sort();
  }, [data]);

  const counts = useMemo(() => {
    const plans = data?.plans ?? [];
    return {
      total: plans.length,
      live: plans.filter((row) => !row.isDraft && row.isVisible).length,
      draft: plans.filter((row) => row.isDraft).length,
      hidden: plans.filter((row) => !row.isVisible).length,
    };
  }, [data]);

  const handleExportCsv = () => {
    if (!data?.plans) return;
    exportToCsv(
      filteredRows.map((row) => ({
        code: row.code,
        name: row.name,
        profession: row.profession,
        category: row.productCategory,
        is_draft: row.isDraft ? 'true' : 'false',
        is_visible: row.isVisible ? 'true' : 'false',
        writing_addons: row.writingAddonsEnabled ? 'true' : 'false',
        speaking_addons: row.speakingAddonsEnabled ? 'true' : 'false',
        tutor_book_discount: row.tutorBookDiscountEnabled ? 'true' : 'false',
        eligible_addons: row.eligibleAddOnCodes.join('|'),
      })),
      `oet-2026-eligibility-matrix-${new Date().toISOString().slice(0, 10)}.csv`,
    );
  };

  if (!user) return null;
  if (!canReadBilling) return <NoBillingPermission />;

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Billing"
        title="Add-on eligibility"
        description="Plan flags for Writing (W), Speaking (S) and Tutor Book (TB) add-ons."
        icon={<ShieldCheck aria-hidden className="h-5 w-5" />}
        breadcrumbs={[
          { label: 'Admin', href: '/admin' },
          { label: 'Billing', href: '/admin/billing' },
          { label: 'Eligibility' },
        ]}
        actions={
          <div className="flex flex-wrap items-center gap-2">
            <Button asChild variant="ghost" size="sm">
              <Link href="/admin/billing">
                <ArrowLeft className="mr-1.5 h-4 w-4" /> Back to Billing
              </Link>
            </Button>
            <Button onClick={handleExportCsv} size="sm" disabled={status !== 'success'} startIcon={<Download className="h-4 w-4" />}>
              Export CSV
            </Button>
          </div>
        }
      />

      {status === 'success' ? (
        <KpiStrip>
          <KpiTile label="Plans" value={counts.total} tone="info" />
          <KpiTile label="Live" value={counts.live} tone="success" />
          <KpiTile label="Drafts" value={counts.draft} tone={counts.draft > 0 ? 'warning' : 'default'} />
          <KpiTile label="Hidden" value={counts.hidden} />
        </KpiStrip>
      ) : null}

      <AddonEligibilityCheckPanel />

      <Card>
        <CardContent className="pt-6">
          <div className="grid grid-cols-1 gap-4 md:grid-cols-4">
            <div className="flex flex-col gap-1.5">
              <Label htmlFor="profession-filter" className="text-xs uppercase tracking-wide text-admin-fg-muted">
                Profession
              </Label>
              <Select
                value={professionFilter}
                onValueChange={(v) => setProfessionFilter(v as ProfessionFilter)}
              >
                <SelectTrigger id="profession-filter">
                  <SelectValue placeholder="All professions" />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value="all">All professions</SelectItem>
                  <SelectItem value="medicine">Medicine</SelectItem>
                  <SelectItem value="nursing">Nursing</SelectItem>
                  <SelectItem value="pharmacy">Pharmacy</SelectItem>
                </SelectContent>
              </Select>
            </div>

            <div className="flex flex-col gap-1.5">
              <Label htmlFor="category-filter" className="text-xs uppercase tracking-wide text-admin-fg-muted">
                Category
              </Label>
              <Select value={categoryFilter} onValueChange={setCategoryFilter}>
                <SelectTrigger id="category-filter">
                  <SelectValue placeholder="All categories" />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value="all">All categories</SelectItem>
                  {categories.map((c) => (
                    <SelectItem key={c} value={c}>
                      {c}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>

            <div className="flex items-center gap-2">
              <Switch id="show-draft" checked={showDraft} onCheckedChange={setShowDraft} />
              <Label htmlFor="show-draft">Show drafts</Label>
            </div>

            <div className="flex items-center gap-2">
              <Switch id="show-hidden" checked={showHidden} onCheckedChange={setShowHidden} />
              <Label htmlFor="show-hidden">Show hidden</Label>
            </div>
          </div>
        </CardContent>
      </Card>

      {status === 'loading' ? (
        <div className="space-y-2">
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
          <Skeleton className="h-10 w-full" />
        </div>
      ) : status === 'error' ? (
        <InlineAlert variant="error" title="Could not load matrix">{errorMessage}</InlineAlert>
      ) : (
        <Card className="overflow-hidden">
          <div className="overflow-x-auto">
            <table className="min-w-full divide-y divide-admin-border text-sm">
              <thead className="bg-admin-bg-subtle text-left text-xs font-medium uppercase tracking-wide text-admin-fg-muted">
                <tr>
                  <th scope="col" className="px-4 py-3">Plan</th>
                  <th scope="col" className="px-4 py-3">Profession</th>
                  <th scope="col" className="px-4 py-3">Category</th>
                  <th scope="col" className="px-4 py-3">Flags</th>
                  <th scope="col" className="px-4 py-3">Eligible add-ons</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-admin-border">
                {filteredRows.length === 0 ? (
                  <tr>
                    <td colSpan={5} className="px-4 py-8 text-center text-admin-fg-muted">
                      No plans match these filters.
                    </td>
                  </tr>
                ) : (
                  filteredRows.map((row) => (
                    <tr key={row.code} className="hover:bg-admin-bg-subtle/60">
                      <td className="px-4 py-3">
                        <div className="font-medium text-admin-fg-strong">{row.name}</div>
                        <div className="text-xs text-admin-fg-muted">
                          <code>{row.code}</code>
                          {row.isDraft && (
                            <Badge variant="warning" className="ml-2">
                              draft
                            </Badge>
                          )}
                          {!row.isVisible && (
                            <Badge variant="default" className="ml-2">
                              hidden
                            </Badge>
                          )}
                        </div>
                      </td>
                      <td className="px-4 py-3 capitalize text-admin-fg-default">{row.profession}</td>
                      <td className="px-4 py-3 text-admin-fg-default">{row.productCategory}</td>
                      <td className="px-4 py-3">
                        <div className="flex items-center gap-3">
                          <FlagDot short="W" label="Writing add-ons" enabled={row.writingAddonsEnabled} />
                          <FlagDot short="S" label="Speaking add-ons" enabled={row.speakingAddonsEnabled} />
                          <FlagDot short="TB add-on" label="Subscriber Tutor Book add-on" enabled={row.tutorBookDiscountEnabled} />
                        </div>
                      </td>
                      <td className="px-4 py-3">
                        {row.eligibleAddOnCodes.length === 0 ? (
                          <span className="text-xs text-admin-fg-muted">None</span>
                        ) : (
                          <div className="flex flex-wrap gap-1">
                            {row.eligibleAddOnCodes.map((code) => (
                              <Badge key={code} variant="info" size="sm">
                                {code}
                              </Badge>
                            ))}
                          </div>
                        )}
                      </td>
                    </tr>
                  ))
                )}
              </tbody>
            </table>
          </div>
          <div className="border-t border-admin-border bg-admin-bg-subtle px-4 py-2 text-xs text-admin-fg-muted">
            {filteredRows.length} of {data?.plans.length ?? 0} plans • Gold dot = on, grey = off
          </div>
        </Card>
      )}
    </AdminPageShell>
  );
}

function FlagDot({ short, label, enabled }: { short: string; label: string; enabled: boolean }) {
  return (
    <span className="inline-flex items-center gap-1.5 text-xs text-admin-fg-muted" title={label}>
      {short}
      <span
        role="img"
        aria-label={`${label} ${enabled ? 'enabled' : 'disabled'}`}
        className={`inline-block h-3 w-3 rounded-full ${
          enabled
            ? 'bg-[var(--admin-warning)] ring-2 ring-[var(--admin-warning-tint)]'
            : 'bg-admin-bg-subtle'
        }`}
      />
    </span>
  );
}
