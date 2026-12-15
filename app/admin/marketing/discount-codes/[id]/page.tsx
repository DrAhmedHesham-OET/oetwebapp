'use client';

import { Suspense, useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { useParams, useRouter } from 'next/navigation';
import { ArrowLeft, Copy, History as HistoryIcon, Pause, Play, Square, Ticket, Trash2, Send } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { PageHeader } from '@/components/admin/ui/page-header';
import { BillingConfirmDialog } from '@/components/admin/billing/confirm-dialog';
import { CatalogVersionHistoryDrawer, type CatalogHistoryTarget } from '@/components/admin/billing/catalog-version-history-drawer';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { CampaignReport } from '@/components/admin/marketing/discount-codes/campaign-report';
import { DiscountCodeForm } from '@/components/admin/marketing/discount-codes/discount-code-form';
import { formatLondon, formatMoney, statusLabel, statusTone } from '@/components/admin/marketing/discount-codes/shared';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  fetchDiscountCode,
  fetchDiscountCodeAudit,
  fetchDiscountCodeCatalogue,
  fetchDiscountCodeReport,
  runDiscountCodeAction,
  type DiscountAction,
  type DiscountCatalogue,
  type DiscountCodeAuditEvent,
  type DiscountCodeDetail,
  type DiscountReport,
} from '@/lib/api/admin-discount-codes';

interface PendingAction {
  action: DiscountAction;
  title: string;
  description: string;
  confirmLabel: string;
  danger: boolean;
}

const ACTION_COPY: Record<'publish' | 'pause' | 'resume' | 'stop' | 'delete', PendingAction> = {
  publish: {
    action: 'publish',
    title: 'Publish this code?',
    description: 'The code goes live on its schedule: straight away if it has no start or the start has passed, otherwise at the start time (UK time).',
    confirmLabel: 'Publish',
    danger: false,
  },
  pause: {
    action: 'pause',
    title: 'Pause this code?',
    description: 'New uses stop at once. Orders already priced keep their price for the 15-minute quote window, and payments that have settled are always honoured. You can resume it later.',
    confirmLabel: 'Pause',
    danger: false,
  },
  resume: {
    action: 'resume',
    title: 'Resume this code?',
    description: 'The code works again, following its current schedule and limits.',
    confirmLabel: 'Resume',
    danger: false,
  },
  stop: {
    action: 'stop',
    title: 'Stop this campaign now?',
    description: 'The campaign ends at this moment and cannot be switched back on (duplicate it to run the campaign again). Orders already priced keep their price.',
    confirmLabel: 'Stop campaign',
    danger: true,
  },
  delete: {
    action: 'delete',
    title: 'Delete this code?',
    description: 'A code nobody has used is removed. A code that has been used is archived instead, so orders and reports keep their record.',
    confirmLabel: 'Delete',
    danger: true,
  },
};

function AuditHistory({ events, loading }: { events: DiscountCodeAuditEvent[]; loading: boolean }) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>History</CardTitle>
      </CardHeader>
      <CardContent>
        {loading ? (
          <p className="text-sm text-admin-fg-muted" role="status">Loading the history...</p>
        ) : events.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">Nothing recorded yet.</p>
        ) : (
          <ol className="space-y-3">
            {events.map((event) => (
              <li key={event.id} className="border-b border-[var(--admin-border)] pb-3 last:border-0">
                <p className="text-sm">
                  <span className="font-semibold">{event.action}</span> by {event.actor}
                </p>
                <p className="text-xs text-admin-fg-muted">{event.timestampLondon} (UK time)</p>
                {event.details ? <p className="mt-1 break-words text-xs text-admin-fg-muted">{event.details}</p> : null}
              </li>
            ))}
          </ol>
        )}
      </CardContent>
    </Card>
  );
}

/**
 * One discount-code campaign: create it (route `new`) or manage it. Tabs: Details (the form), Report (redemptions, orders, totals,
 * export) and History (every change with the admin who made it). Pause, resume, stop, duplicate and delete are in the header.
 */
export default function DiscountCodePage() {
  const params = useParams<{ id: string }>();
  const router = useRouter();
  const id = typeof params?.id === 'string' ? decodeURIComponent(params.id) : '';
  const isNew = id === 'new';

  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.BillingRead, AdminPermission.BillingWrite);
  const canWrite = hasPermission(user?.adminPermissions, AdminPermission.BillingWrite, AdminPermission.BillingCatalogWrite);

  const [detail, setDetail] = useState<DiscountCodeDetail | null>(null);
  const [catalogue, setCatalogue] = useState<DiscountCatalogue | null>(null);
  const [kpis, setKpis] = useState<DiscountReport | null>(null);
  const [audit, setAudit] = useState<DiscountCodeAuditEvent[]>([]);
  const [auditLoading, setAuditLoading] = useState(false);
  const [loading, setLoading] = useState(!isNew);
  const [error, setError] = useState<string | null>(null);
  const [formKey, setFormKey] = useState(0);
  const [pending, setPending] = useState<PendingAction | null>(null);
  const [acting, setActing] = useState(false);
  const [historyTarget, setHistoryTarget] = useState<CatalogHistoryTarget | null>(null);

  const load = useCallback(async () => {
    if (isNew) return;
    setLoading(true);
    setError(null);
    try {
      const loaded = await fetchDiscountCode(id);
      setDetail(loaded);
      setFormKey((key) => key + 1);
      const summary = await fetchDiscountCodeReport({ couponId: loaded.coupon.id }, 1, 1).catch(() => null);
      setKpis(summary);
      setAuditLoading(true);
      fetchDiscountCodeAudit(loaded.coupon.id)
        .then((result) => setAudit(result.items))
        .catch(() => setAudit([]))
        .finally(() => setAuditLoading(false));
    } catch (err) {
      console.error(err);
      setError(err instanceof Error ? err.message : 'This discount code could not be loaded.');
    } finally {
      setLoading(false);
    }
  }, [id, isNew]);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    let cancelled = false;
    fetchDiscountCodeCatalogue()
      .then((result) => {
        if (!cancelled) setCatalogue(result);
      })
      .catch((err) => {
        console.error(err);
        if (!cancelled) setError((current) => current ?? 'The product list could not be loaded. Reload the page to pick products.');
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const coupon = detail?.coupon ?? null;

  const runAction = async (action: PendingAction) => {
    if (!coupon) return;
    setActing(true);
    try {
      const result = await runDiscountCodeAction(coupon.id, action.action);
      if (action.action === 'delete') {
        const archived = 'archived' in result && result.archived;
        toast.success(archived ? `Code ${coupon.code} was used, so it has been archived.` : `Code ${coupon.code} deleted.`, { id: `discount-action-${coupon.id}` });
        router.push('/admin/marketing/discount-codes');
        return;
      }
      toast.success(`${action.confirmLabel}: done for ${coupon.code}.`, { id: `discount-action-${coupon.id}` });
      setPending(null);
      await load();
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'The action could not be completed.', { id: 'discount-action-error' });
    } finally {
      setActing(false);
    }
  };

  const duplicate = async () => {
    if (!coupon) return;
    setActing(true);
    try {
      const result = await runDiscountCodeAction(coupon.id, 'duplicate');
      const copy = result as { id: string; code: string };
      toast.success(`Copied as draft ${copy.code}. Set its dates, check it, then publish.`, { id: `discount-action-${coupon.id}` });
      router.push(`/admin/marketing/discount-codes/${encodeURIComponent(copy.id)}`);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'The campaign could not be duplicated.', { id: 'discount-action-error' });
    } finally {
      setActing(false);
    }
  };

  if (!user) return null;
  if (!canRead) return <NoBillingPermission />;

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'Marketing', href: '/admin/marketing-analytics' },
    { label: 'Discount codes', href: '/admin/marketing/discount-codes' },
    { label: isNew ? 'New' : coupon?.code ?? id },
  ];

  const status = coupon?.effectiveStatus ?? 'draft';
  const storedLive = coupon ? ['active', 'scheduled'].includes(coupon.status) : false;
  const storedPaused = coupon ? ['paused', 'inactive'].includes(coupon.status) : false;
  const totals = kpis?.summary.totals[0];
  const failed = kpis?.failedAttempts;
  const failedHint = failed
    ? failed.byReason.length > 0
      ? failed.byReason.slice(0, 3).map((item) => `${item.count} ${item.label.toLowerCase()}`).join(', ')
      : 'none recorded'
    : undefined;

  const headerActions = (
    <div className="flex flex-wrap items-center gap-2">
      {coupon ? (
        <Button
          variant="outline"
          size="sm"
          onClick={() => setHistoryTarget({ kind: 'coupon', id: coupon.id, name: coupon.name, code: coupon.code })}
          startIcon={<HistoryIcon className="h-4 w-4" />}
        >
          Versions
        </Button>
      ) : null}
      {coupon && canWrite ? (
        <>
          {coupon.status === 'draft' ? (
            <Button size="sm" onClick={() => setPending(ACTION_COPY.publish)} startIcon={<Send className="h-4 w-4" />}>Publish</Button>
          ) : null}
          {storedLive ? (
            <Button size="sm" variant="outline" onClick={() => setPending(ACTION_COPY.pause)} startIcon={<Pause className="h-4 w-4" />}>Pause</Button>
          ) : null}
          {storedPaused ? (
            <Button size="sm" onClick={() => setPending(ACTION_COPY.resume)} startIcon={<Play className="h-4 w-4" />}>Resume</Button>
          ) : null}
          {storedLive || storedPaused ? (
            <Button size="sm" variant="destructive" onClick={() => setPending(ACTION_COPY.stop)} startIcon={<Square className="h-4 w-4" />}>Stop</Button>
          ) : null}
          <Button size="sm" variant="outline" loading={acting} onClick={() => void duplicate()} startIcon={<Copy className="h-4 w-4" />}>Duplicate</Button>
          <Button size="sm" variant="ghost" onClick={() => setPending(ACTION_COPY.delete)} startIcon={<Trash2 className="h-4 w-4" />}>Delete</Button>
        </>
      ) : null}
      <Button asChild variant="ghost" size="sm">
        <Link href="/admin/marketing/discount-codes">
          <ArrowLeft className="mr-1.5 h-4 w-4" /> All codes
        </Link>
      </Button>
    </div>
  );

  const tabs: HubTab[] = coupon
    ? [
        {
          id: 'details',
          label: 'Details',
          render: () => (
            <DiscountCodeForm
              key={formKey}
              existing={coupon}
              catalogue={catalogue}
              canWrite={canWrite}
              onSaved={() => void load()}
            />
          ),
        },
        { id: 'report', label: 'Report', render: () => <CampaignReport couponId={coupon.id} /> },
        { id: 'history', label: 'History', render: () => <AuditHistory events={audit} loading={auditLoading} /> },
      ]
    : [];

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Marketing"
        title={isNew ? 'New discount code' : coupon ? `${coupon.code}: ${coupon.name}` : 'Discount code'}
        icon={<Ticket aria-hidden className="h-5 w-5" />}
        breadcrumbs={breadcrumbs}
        actions={headerActions}
      />

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {loading ? <p className="text-sm text-admin-fg-muted" role="status">Loading...</p> : null}

      {coupon ? (
        <>
          <div className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sm">
            <Badge variant={statusTone(status)}>{statusLabel(status)}</Badge>
            <span className="text-admin-fg-muted">{coupon.offerSummary}</span>
            <span className="text-admin-fg-muted">
              {coupon.scopeMode === 'all' ? 'All products' : `${coupon.applicablePlanCodes.length + coupon.applicableAddOnCodes.length} selected products`}
            </span>
            <span className="text-admin-fg-muted">
              Runs {coupon.startsAt ? formatLondon(coupon.startsAt) : 'from publishing'} to {coupon.endsAt ? formatLondon(coupon.endsAt) : 'no end date'} (UK time)
            </span>
          </div>
          {detail?.createdByName || detail?.lastEditedByName ? (
            <p className="text-xs text-admin-fg-muted">
              Created by {detail?.createdByName ?? 'unknown'}
              {detail?.lastEditedAt ? `; last edited ${formatLondon(detail.lastEditedAt)} by ${detail.lastEditedByName ?? 'unknown'}` : ''}
              {coupon.ownerName ? `; owner ${coupon.ownerName}` : ''}
            </p>
          ) : null}
          <div className="grid grid-cols-2 gap-3 lg:grid-cols-5">
            <KpiTile size="sm" label="Uses so far" value={coupon.redemptionCount} hint={coupon.usageLimitTotal != null ? `of ${coupon.usageLimitTotal} allowed (paid and reserved)` : 'paid and reserved; no total limit'} />
            <KpiTile size="sm" label="Confirmed orders" value={totals?.confirmedOrders ?? 0} />
            <KpiTile size="sm" label="Discount given" value={formatMoney(totals?.totalDiscountGiven ?? 0, totals?.currency ?? 'GBP')} tone="warning" />
            <KpiTile size="sm" label="Net sales" value={formatMoney(totals?.netSales ?? 0, totals?.currency ?? 'GBP')} tone="success" />
            <KpiTile size="sm" label="Refused attempts" value={failed ? failed.total : 'Not available'} hint={failedHint} />
          </div>
          <Suspense fallback={null}>
            <HubTabs tabs={tabs} param="tab" />
          </Suspense>
        </>
      ) : isNew ? (
        <DiscountCodeForm
          existing={null}
          catalogue={catalogue}
          canWrite={canWrite}
          onSaved={(saved) => router.push(`/admin/marketing/discount-codes/${encodeURIComponent(saved.id)}`)}
        />
      ) : null}

      <BillingConfirmDialog
        open={pending !== null}
        title={pending?.title ?? ''}
        description={pending?.description ?? ''}
        confirmLabel={pending?.confirmLabel ?? 'Confirm'}
        variant={pending?.danger ? 'danger' : 'warning'}
        loading={acting}
        onConfirm={() => {
          if (pending) void runAction(pending);
        }}
        onCancel={() => setPending(null)}
      />

      <CatalogVersionHistoryDrawer target={historyTarget} onClose={() => setHistoryTarget(null)} />
    </AdminPageShell>
  );
}
