'use client';

import { Suspense, useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { useParams, useRouter } from 'next/navigation';
import type { ColumnDef } from '@tanstack/react-table';
import { ArrowLeft, History as HistoryIcon, Save, Ticket } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { DataTable } from '@/components/admin/ui/data-table';
import { PageHeader } from '@/components/admin/ui/page-header';
import { Input } from '@/components/admin/ui/input';
import { Textarea } from '@/components/admin/ui/textarea';
import { Label } from '@/components/admin/ui/label';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/admin/ui/select';
import { Switch } from '@/components/admin/ui/switch';
import { toast } from '@/components/ui/toaster';
import { InlineAlert } from '@/components/ui/alert';
import { BillingArchiveDialog, needsArchiveConfirmation } from '@/components/admin/billing/confirm-dialog';
import {
  CatalogVersionHistoryDrawer,
  CatalogVersionMeta,
  type CatalogHistoryTarget,
} from '@/components/admin/billing/catalog-version-history-drawer';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import { getAdminBillingCouponRedemptionData } from '@/lib/admin';
import {
  createAdminBillingCoupon,
  fetchAdminBillingCoupons,
  updateAdminBillingCoupon,
} from '@/lib/api';
import type { AdminBillingCoupon, AdminBillingCouponRedemption } from '@/lib/types/admin';
import { formatDateTime, isDateRangeInvalid } from '@/lib/domain/datetime';

// The statuses an admin may choose. The server also knows Expired and Exhausted; those are only
// shown while a coupon already holds one (see statusOptions below), so saving never changes them
// by accident. 'scheduled' is not a server status and is rejected, so it is not offered.
const STATUS_OPTIONS = [
  { value: 'active', label: 'Active' },
  { value: 'draft', label: 'Draft' },
  { value: 'inactive', label: 'Inactive' },
  { value: 'archived', label: 'Archived' },
];

const REDEMPTION_STATUS_OPTIONS = [
  { value: 'pending', label: 'Pending' },
  { value: 'applied', label: 'Applied' },
  { value: 'rejected', label: 'Rejected' },
  { value: 'reversed', label: 'Reversed' },
];

/** Blank is "unlimited" (null). Anything else must be a whole number of 1 or more, as the server requires. */
function parseUsageLimit(raw: string): { value: number | null; valid: boolean } {
  const text = raw.trim();
  if (text === '') return { value: null, valid: true };
  const parsed = Number(text);
  return Number.isInteger(parsed) && parsed >= 1 ? { value: parsed, valid: true } : { value: null, valid: false };
}

/**
 * Coupon editor. Routes to `new` create a new coupon, all other codes
 * edit an existing one. An existing coupon has two tabs: Details (the form) and Redemptions
 * (its redemption history, filtered to this coupon's code). All state stays in this component.
 */
export default function AdminCouponEditorPage() {
  const params = useParams<{ code: string }>();
  const router = useRouter();
  const code = typeof params?.code === 'string' ? decodeURIComponent(params.code) : '';
  const isNew = code === 'new';

  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.BillingRead, AdminPermission.BillingWrite);
  const canWrite = hasPermission(user?.adminPermissions, AdminPermission.BillingWrite, AdminPermission.BillingCatalogWrite);

  const [loading, setLoading] = useState(!isNew);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [existing, setExisting] = useState<AdminBillingCoupon | null>(null);
  const [archiveOpen, setArchiveOpen] = useState(false);
  const [historyTarget, setHistoryTarget] = useState<CatalogHistoryTarget | null>(null);
  const [redemptions, setRedemptions] = useState<AdminBillingCouponRedemption[]>([]);
  const [redemptionTotal, setRedemptionTotal] = useState(0);
  const [redemptionStatus, setRedemptionStatus] = useState('__all');
  const [redemptionsLoading, setRedemptionsLoading] = useState(false);
  const [redemptionsError, setRedemptionsError] = useState<string | null>(null);
  const [form, setForm] = useState({
    code: '',
    name: '',
    description: '',
    discountType: 'percentage' as 'percentage' | 'fixed',
    discountValue: '10',
    currency: 'AUD',
    startsAt: '',
    endsAt: '',
    usageLimitTotal: '',
    usageLimitPerUser: '',
    minimumSubtotal: '',
    isStackable: true,
    status: 'active',
    applicablePlanCodes: '',
    applicableAddOnCodes: '',
    notes: '',
  });

  const load = useCallback(async () => {
    if (isNew) return;
    setLoading(true);
    setError(null);
    try {
      const result = await fetchAdminBillingCoupons();
      const items = Array.isArray(result) ? result : (result as { items?: AdminBillingCoupon[] }).items ?? [];
      const found = (items as AdminBillingCoupon[]).find((c) => c.code === code) ?? null;
      if (!found) {
        setError('Coupon not found.');
        return;
      }
      setExisting(found);
      setForm({
        code: found.code,
        name: found.name,
        description: found.description ?? '',
        discountType: found.discountType,
        discountValue: String(found.discountValue),
        currency: found.currency,
        startsAt: found.startsAt ? toLocalDateValue(found.startsAt) : '',
        endsAt: found.endsAt ? toLocalDateValue(found.endsAt) : '',
        usageLimitTotal: found.usageLimitTotal != null ? String(found.usageLimitTotal) : '',
        usageLimitPerUser: found.usageLimitPerUser != null ? String(found.usageLimitPerUser) : '',
        minimumSubtotal: found.minimumSubtotal != null ? String(found.minimumSubtotal) : '',
        isStackable: found.isStackable,
        status: found.status,
        applicablePlanCodes: (found.applicablePlanCodes ?? []).join(', '),
        applicableAddOnCodes: (found.applicableAddOnCodes ?? []).join(', '),
        notes: found.notes ?? '',
      });
    } catch (err) {
      console.error(err);
      setError(err instanceof Error ? err.message : 'Failed to load coupon.');
    } finally {
      setLoading(false);
    }
  }, [code, isNew]);

  useEffect(() => {
    void load();
  }, [load]);

  // Redemptions are matched on the stored code, so the filter uses the coupon's own code verbatim.
  const existingCode = existing?.code;
  useEffect(() => {
    if (!existingCode) {
      setRedemptions([]);
      setRedemptionTotal(0);
      return undefined;
    }

    let cancelled = false;
    setRedemptionsLoading(true);
    setRedemptionsError(null);
    getAdminBillingCouponRedemptionData({ couponCode: existingCode, pageSize: 100 })
      .then((result) => {
        if (cancelled) return;
        setRedemptions(result.items);
        setRedemptionTotal(result.total);
      })
      .catch((err) => {
        if (cancelled) return;
        console.error(err);
        setRedemptionsError(err instanceof Error ? err.message : 'Failed to load redemptions.');
      })
      .finally(() => {
        if (!cancelled) setRedemptionsLoading(false);
      });

    return () => {
      cancelled = true;
    };
  }, [existingCode]);

  const statusOptions = useMemo(() => {
    if (STATUS_OPTIONS.some((option) => option.value === form.status)) return STATUS_OPTIONS;
    return [...STATUS_OPTIONS, { value: form.status, label: form.status.charAt(0).toUpperCase() + form.status.slice(1) }];
  }, [form.status]);

  const visibleRedemptions = useMemo(
    () => (redemptionStatus === '__all' ? redemptions : redemptions.filter((item) => item.status === redemptionStatus)),
    [redemptions, redemptionStatus],
  );

  const redemptionColumns: ColumnDef<AdminBillingCouponRedemption>[] = useMemo(() => [
    {
      accessorKey: 'userId',
      header: 'User',
      cell: ({ row }) => <span className="text-sm text-admin-fg-default">{row.original.userId}</span>,
    },
    {
      accessorKey: 'discountAmount',
      header: 'Discount',
      cell: ({ row }) => (
        <span className="text-sm text-admin-fg-default">
          {row.original.currency} {row.original.discountAmount.toFixed(2)}
        </span>
      ),
    },
    {
      accessorKey: 'status',
      header: 'Status',
      cell: ({ row }) => (
        <span className="text-xs uppercase tracking-wider text-admin-fg-muted">{row.original.status}</span>
      ),
    },
    {
      accessorKey: 'redeemedAt',
      header: 'Redeemed',
      cell: ({ row }) => (
        <span className="text-xs text-admin-fg-muted">{formatDateTime(row.original.redeemedAt)}</span>
      ),
    },
  ], []);

  const submit = useCallback(async (archiveConfirmed = false) => {
    const fail = (message: string) => {
      setSaveError(message);
      toast.error(message, { id: 'coupon-save-error' });
    };
    setSaveError(null);

    if (isDateRangeInvalid(form.startsAt, form.endsAt)) {
      const message = 'End date must be on or after the start date.';
      setSaveError(message);
      toast.error(message, { id: 'coupon-date-range' });
      return;
    }
    if (!existing && !form.code.trim()) {
      fail('Code is required.');
      return;
    }
    if (!form.name.trim()) {
      fail('Name is required.');
      return;
    }

    const discountValue = Number(form.discountValue);
    if (!form.discountValue.trim() || !Number.isFinite(discountValue) || discountValue <= 0) {
      fail('Discount value must be greater than zero.');
      return;
    }
    if (form.discountType === 'percentage' && discountValue > 100) {
      fail('Percentage discounts cannot exceed 100%.');
      return;
    }

    // A limit of 0 is refused here instead of being sent or silently turned into "unlimited".
    const usageTotal = parseUsageLimit(form.usageLimitTotal);
    if (!usageTotal.valid) {
      fail('Usage limit (total) must be a whole number of 1 or more, or blank for unlimited.');
      return;
    }
    const usagePerUser = parseUsageLimit(form.usageLimitPerUser);
    if (!usagePerUser.valid) {
      fail('Usage limit (per user) must be a whole number of 1 or more, or blank for unlimited.');
      return;
    }
    if (usageTotal.value !== null && usagePerUser.value !== null && usagePerUser.value > usageTotal.value) {
      fail('Usage limit (per user) cannot exceed the total usage limit.');
      return;
    }

    let minimumSubtotal: number | null = null;
    if (form.minimumSubtotal.trim()) {
      minimumSubtotal = Number(form.minimumSubtotal);
      if (!Number.isFinite(minimumSubtotal) || minimumSubtotal < 0) {
        fail('Minimum subtotal must be 0 or more, or blank for none.');
        return;
      }
    }

    // Archiving needs a typed confirmation, but only when the stored coupon is not archived already.
    if (!archiveConfirmed && needsArchiveConfirmation(form.status, existing?.status)) {
      setArchiveOpen(true);
      return;
    }

    setSaving(true);
    try {
      const payload = {
        // An update sends the stored code verbatim (the server refuses any change to it, so
        // upper-casing a lower-case stored code would be rejected). A new code is upper-cased.
        code: existing ? existing.code : form.code.trim().toUpperCase(),
        name: form.name.trim(),
        description: form.description.trim() || undefined,
        discountType: form.discountType,
        discountValue,
        currency: form.currency,
        startsAt: form.startsAt ? new Date(form.startsAt).toISOString() : null,
        endsAt: form.endsAt ? new Date(form.endsAt).toISOString() : null,
        usageLimitTotal: usageTotal.value,
        usageLimitPerUser: usagePerUser.value,
        minimumSubtotal,
        isStackable: form.isStackable,
        status: form.status,
        applicablePlanCodesJson: JSON.stringify(splitList(form.applicablePlanCodes)),
        applicableAddOnCodesJson: JSON.stringify(splitList(form.applicableAddOnCodes)),
        notes: form.notes.trim() || null,
      };
      if (existing) {
        await updateAdminBillingCoupon(existing.id, payload);
        toast.success(`Coupon "${existing.code}" updated.`, { id: `coupon-save-${existing.code}` });
        // Reload so the version badge and the form show what the server stored.
        await load();
      } else {
        const created = await createAdminBillingCoupon(payload);
        // The page looks a coupon up by its exact stored code, so redirect with the code the
        // server returned (the upper-cased one), never with what was typed.
        const storedCode = (typeof created?.code === 'string' && created.code) || payload.code;
        toast.success(`Coupon "${storedCode}" created.`, { id: `coupon-create-${storedCode}` });
        router.push(`/admin/billing/coupons/${encodeURIComponent(storedCode)}`);
      }
    } catch (err) {
      console.error(err);
      const message = err instanceof Error ? err.message : 'Save failed.';
      setSaveError(message);
      toast.error(message, { id: 'coupon-save-error' });
    } finally {
      setSaving(false);
    }
  }, [existing, form, load, router]);

  const breadcrumbs = useMemo(
    () => [
      { label: 'Admin', href: '/admin' },
      { label: 'Billing', href: '/admin/billing' },
      { label: 'Coupons', href: '/admin/billing/coupons' },
      { label: isNew ? 'New' : code },
    ],
    [code, isNew],
  );

  if (!user) return null;
  if (!canRead) return <NoBillingPermission />;

  const detailsPanel = (
      <Card>
        <CardHeader>
          <CardTitle>Coupon details</CardTitle>
          {existing ? (
            <CatalogVersionMeta
              versionCount={existing.versionCount}
              activeVersionNumber={existing.activeVersionNumber}
              latestVersionNumber={existing.latestVersionNumber}
            />
          ) : null}
        </CardHeader>
        <CardContent className="space-y-4">
          <div className="grid gap-3 sm:grid-cols-2">
            <Input
              label="Code"
              value={form.code}
              onChange={(event) => setForm((s) => ({ ...s, code: event.target.value }))}
              disabled={!isNew || !canWrite || saving}
              required
            />
            <Input
              label="Name"
              value={form.name}
              onChange={(event) => setForm((s) => ({ ...s, name: event.target.value }))}
              disabled={!canWrite || saving}
              required
            />
          </div>
          <Textarea
            label="Description"
            rows={3}
            value={form.description}
            onChange={(event) => setForm((s) => ({ ...s, description: event.target.value }))}
            disabled={!canWrite || saving}
          />
          <div className="grid gap-3 sm:grid-cols-3">
            <div className="flex flex-col gap-1.5">
              <Label htmlFor="discountType">Discount type</Label>
              <Select
                value={form.discountType}
                onValueChange={(value) =>
                  setForm((s) => ({ ...s, discountType: value as 'percentage' | 'fixed' }))
                }
                disabled={!canWrite || saving}
              >
                <SelectTrigger id="discountType">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value="percentage">Percentage</SelectItem>
                  <SelectItem value="fixed">Fixed amount</SelectItem>
                </SelectContent>
              </Select>
            </div>
            <Input
              label="Discount value"
              type="number"
              step="0.01"
              value={form.discountValue}
              onChange={(event) => setForm((s) => ({ ...s, discountValue: event.target.value }))}
              disabled={!canWrite || saving}
              required
            />
            <Input
              label="Currency"
              value={form.currency}
              onChange={(event) => setForm((s) => ({ ...s, currency: event.target.value.toUpperCase() }))}
              disabled={form.discountType !== 'fixed' || !canWrite || saving}
            />
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Input
              label="Starts at"
              type="datetime-local"
              value={form.startsAt}
              onChange={(event) => setForm((s) => ({ ...s, startsAt: event.target.value }))}
              disabled={!canWrite || saving}
            />
            <Input
              label="Ends at"
              type="datetime-local"
              value={form.endsAt}
              onChange={(event) => setForm((s) => ({ ...s, endsAt: event.target.value }))}
              disabled={!canWrite || saving}
            />
          </div>
          <div className="grid gap-3 sm:grid-cols-3">
            <Input
              label="Usage limit (total)"
              type="number"
              min={1}
              value={form.usageLimitTotal}
              onChange={(event) => setForm((s) => ({ ...s, usageLimitTotal: event.target.value }))}
              disabled={!canWrite || saving}
            />
            <Input
              label="Usage limit (per user)"
              type="number"
              min={1}
              value={form.usageLimitPerUser}
              onChange={(event) => setForm((s) => ({ ...s, usageLimitPerUser: event.target.value }))}
              disabled={!canWrite || saving}
            />
            <Input
              label="Minimum subtotal"
              type="number"
              step="0.01"
              value={form.minimumSubtotal}
              onChange={(event) => setForm((s) => ({ ...s, minimumSubtotal: event.target.value }))}
              disabled={!canWrite || saving}
            />
          </div>
          <div className="grid gap-3 sm:grid-cols-2">
            <Input
              label="Plan codes (comma separated)"
              value={form.applicablePlanCodes}
              onChange={(event) => setForm((s) => ({ ...s, applicablePlanCodes: event.target.value }))}
              disabled={!canWrite || saving}
            />
            <Input
              label="Add-on codes (comma separated)"
              value={form.applicableAddOnCodes}
              onChange={(event) => setForm((s) => ({ ...s, applicableAddOnCodes: event.target.value }))}
              disabled={!canWrite || saving}
            />
          </div>
          <div className="flex flex-wrap items-center gap-6">
            <label className="inline-flex items-center gap-2 text-sm">
              <Switch
                checked={form.isStackable}
                onCheckedChange={(checked) => setForm((s) => ({ ...s, isStackable: checked }))}
                disabled={!canWrite || saving}
              />
              Stackable with other promos
            </label>
            <div className="flex items-center gap-2">
              <Label htmlFor="status">Status</Label>
              <Select value={form.status} onValueChange={(value) => setForm((s) => ({ ...s, status: value }))} disabled={!canWrite || saving}>
                <SelectTrigger id="status" className="w-40">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {statusOptions.map((option) => (
                    <SelectItem key={option.value} value={option.value}>{option.label}</SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
          </div>
          <Textarea
            label="Internal notes"
            rows={3}
            value={form.notes}
            onChange={(event) => setForm((s) => ({ ...s, notes: event.target.value }))}
            disabled={!canWrite || saving}
          />
          {saveError ? (
            <InlineAlert variant="error" title="Save failed">
              {saveError}
            </InlineAlert>
          ) : null}
          <div className="flex justify-end">
            <Button
              onClick={() => void submit()}
              loading={saving}
              disabled={!canWrite || saving}
              startIcon={<Save className="h-4 w-4" />}
            >
              {existing ? 'Save changes' : 'Create coupon'}
            </Button>
          </div>
        </CardContent>
      </Card>
  );

  const redemptionsPanel = (
    <>
      {existing ? (
        <Card>
          <CardContent className="space-y-4 pt-4 sm:pt-5">
            {redemptionTotal > redemptions.length ? (
              <p className="text-xs text-admin-fg-muted">
                Latest {redemptions.length} of {redemptionTotal} shown.
              </p>
            ) : null}
            {redemptionsError ? <InlineAlert variant="error">{redemptionsError}</InlineAlert> : null}
            <div className="flex items-center gap-2">
              <Label htmlFor="redemption-status">Status</Label>
              <Select value={redemptionStatus} onValueChange={setRedemptionStatus}>
                <SelectTrigger id="redemption-status" className="w-44">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  <SelectItem value="__all">All statuses</SelectItem>
                  {REDEMPTION_STATUS_OPTIONS.map((option) => (
                    <SelectItem key={option.value} value={option.value}>{option.label}</SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
            <DataTable
              columns={redemptionColumns}
              data={visibleRedemptions}
              loading={redemptionsLoading}
              enableColumnVisibility={false}
              emptyMessage="No redemptions recorded for this coupon."
              searchPlaceholder="Search by user..."
            />
          </CardContent>
        </Card>
      ) : null}
    </>
  );

  const tabs: HubTab[] = [
    { id: 'details', label: 'Details', render: () => detailsPanel },
    { id: 'redemptions', label: 'Redemptions', render: () => redemptionsPanel },
  ];

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Billing"
        title={isNew ? 'New coupon' : (existing?.name ?? code)}
        icon={<Ticket aria-hidden className="h-5 w-5" />}
        breadcrumbs={breadcrumbs}
        actions={
          <div className="flex flex-wrap items-center gap-2">
            {existing ? (
              <Button
                variant="outline"
                size="sm"
                aria-label={`View version history for ${existing.code}`}
                onClick={() => setHistoryTarget({ kind: 'coupon', id: existing.id, name: existing.name, code: existing.code })}
              >
                <HistoryIcon className="mr-1.5 h-4 w-4" /> History
              </Button>
            ) : null}
            <Button asChild variant="ghost" size="sm">
              <Link href="/admin/billing/coupons">
                <ArrowLeft className="mr-1.5 h-4 w-4" /> Back to coupons
              </Link>
            </Button>
          </div>
        }
      />

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      {existing ? (
        <Suspense fallback={null}>
          <HubTabs tabs={tabs} param="tab" />
        </Suspense>
      ) : (
        detailsPanel
      )}

      {loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}

      <BillingArchiveDialog
        open={archiveOpen}
        entity="coupon"
        loading={saving}
        onConfirm={() => { setArchiveOpen(false); void submit(true); }}
        onCancel={() => setArchiveOpen(false)}
      />

      <CatalogVersionHistoryDrawer target={historyTarget} onClose={() => setHistoryTarget(null)} />
    </AdminPageShell>
  );
}

function splitList(value: string): string[] {
  return value
    .split(',')
    .map((s) => s.trim())
    .filter(Boolean);
}

function toLocalDateValue(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) return '';
  const offset = date.getTimezoneOffset();
  return new Date(date.getTime() - offset * 60_000).toISOString().slice(0, 16);
}
