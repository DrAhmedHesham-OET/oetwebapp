'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import type { ColumnDef } from '@tanstack/react-table';
import { ChevronLeft, ChevronRight, Download, Eye, FileText, RefreshCw, Send, Wrench } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { DataTable } from '@/components/admin/ui/data-table';
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/admin/ui/dialog';
import { Input } from '@/components/admin/ui/input';
import { Label } from '@/components/admin/ui/label';
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/admin/ui/select';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { downloadAdminBillingInvoice } from '@/lib/admin';
import {
  downloadLandingOrdersCsv,
  getLandingOrder,
  getLandingOrderAttribution,
  getLandingOrdersSummary,
  listLandingOrders,
  reconcileLandingOrders,
  resendLandingOrderRegistrationEmail,
  type LandingOrderDetailDto,
  type LandingOrderQueryParams,
  type LandingOrderRowDto,
  type LandingOrderSummaryDto,
  type LandingReconcileReportDto,
} from '@/lib/api';
import { formatProofAmount } from '@/components/admin/billing/proof-order-summary';

const ALL = '__all';

type BadgeVariant = 'success' | 'warning' | 'danger' | 'info' | 'default';

const PAYMENT_STATUS: Record<string, { label: string; variant: BadgeVariant }> = {
  paid: { label: 'Paid', variant: 'success' },
  partially_refunded: { label: 'Partly refunded', variant: 'warning' },
  refunded: { label: 'Refunded', variant: 'default' },
  disputed: { label: 'Disputed', variant: 'danger' },
  pending_verification: { label: 'Pending verification', variant: 'warning' },
  rejected: { label: 'Rejected', variant: 'danger' },
  awaiting_payment: { label: 'Awaiting payment', variant: 'default' },
  failed: { label: 'Failed', variant: 'danger' },
};

const FULFILMENT_STATUS: Record<string, { label: string; variant: BadgeVariant }> = {
  activated: { label: 'Activated', variant: 'success' },
  awaiting_registration: { label: 'Paid - awaiting registration', variant: 'warning' },
  pending_fulfilment: { label: 'Pending fulfilment', variant: 'info' },
  not_applicable: { label: 'Not applicable', variant: 'default' },
};

const EMAIL_STATUS: Record<string, string> = {
  sent: 'Sent',
  failed: 'Failed',
  queued: 'Queued',
  none: 'Not sent',
  not_applicable: 'Not applicable',
};

const ANALYTICS_STATUS: Record<string, string> = {
  sent: 'Sent',
  pending: 'Queued',
  skipped: 'Skipped',
  failed: 'Failed',
  none: 'Not queued',
};

const SOURCE_OPTIONS = [
  { value: ALL, label: 'All sources' },
  { value: 'ads_page', label: 'Ads Landing Page' },
  { value: 'website', label: 'Website' },
  { value: 'app', label: 'Mobile or desktop app' },
  { value: 'web_app', label: 'Web App' },
];

const PAYMENT_OPTIONS = [
  { value: ALL, label: 'Any payment status' },
  { value: 'received', label: 'Payment received' },
  { value: 'pending_verification', label: 'Pending verification' },
  { value: 'rejected', label: 'Rejected' },
  { value: 'awaiting_payment', label: 'Abandoned / awaiting payment' },
  { value: 'failed', label: 'Failed' },
];

const FULFILMENT_OPTIONS = [
  { value: ALL, label: 'Any fulfilment status' },
  { value: 'activated', label: 'Activated' },
  { value: 'awaiting_registration', label: 'Paid - awaiting registration' },
  { value: 'pending_fulfilment', label: 'Pending fulfilment' },
  { value: 'not_applicable', label: 'Not paid yet' },
];

const GATEWAY_OPTIONS = [
  { value: ALL, label: 'Any gateway or method' },
  { value: 'fawaterak', label: 'Fawaterak' },
  { value: 'whop', label: 'Whop' },
  { value: 'stripe', label: 'Stripe' },
  { value: 'paypal', label: 'PayPal' },
  { value: 'manual', label: 'Manual transfer' },
];

const SCOPE_OPTIONS: { value: NonNullable<LandingOrderQueryParams['scope']>; label: string }[] = [
  { value: 'activity', label: 'Orders with a payment attempt' },
  { value: 'paid', label: 'Paid orders only' },
  { value: 'all', label: 'Every order (incl. never started)' },
];

const PAGE_SIZE = 25;

function when(value: string | null | undefined): string {
  if (!value) return 'No date';
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? 'No date' : date.toLocaleString('en-GB', { dateStyle: 'medium', timeStyle: 'short' });
}

function money(amount: number | null | undefined, currency: string | null | undefined): string {
  return formatProofAmount(amount, currency);
}

function StatusBadge({ map, value }: { map: Record<string, { label: string; variant: BadgeVariant }>; value: string }) {
  const entry = map[value] ?? { label: value, variant: 'default' as const };
  return <Badge variant={entry.variant} size="sm">{entry.label}</Badge>;
}

function errorText(err: unknown, fallback: string): string {
  const e = err as { userMessage?: string; message?: string };
  return e?.userMessage ?? e?.message ?? fallback;
}

/**
 * Admin > Billing > Orders > All orders (owner directive of 9 Dec 2026, docs/LANDING-PAGE-PAYMENTS-AND-TRACKING-2026-12-10.md): the one
 * authoritative list of every order, landing page included, findable without a learner id. Payment and fulfilment are separate columns, so a
 * paid customer who has not registered yet stays visible as "Paid - awaiting registration".
 */
export function LandingOrdersTab({ initialSearch }: { initialSearch?: string }) {
  const [source, setSource] = useState(ALL);
  const [paymentStatus, setPaymentStatus] = useState(ALL);
  const [fulfilmentStatus, setFulfilmentStatus] = useState(ALL);
  const [gateway, setGateway] = useState(ALL);
  const [campaign, setCampaign] = useState(ALL);
  const [scope, setScope] = useState<NonNullable<LandingOrderQueryParams['scope']>>('activity');
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [searchInput, setSearchInput] = useState(initialSearch ?? '');
  const [search, setSearch] = useState(initialSearch ?? '');
  const [page, setPage] = useState(1);

  const [rows, setRows] = useState<LandingOrderRowDto[]>([]);
  const [total, setTotal] = useState(0);
  const [summary, setSummary] = useState<LandingOrderSummaryDto | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [detailId, setDetailId] = useState<string | null>(null);
  const [detail, setDetail] = useState<LandingOrderDetailDto | null>(null);
  const [detailLoading, setDetailLoading] = useState(false);
  const [clickIds, setClickIds] = useState<Record<string, string> | null>(null);
  const [busy, setBusy] = useState<string | null>(null);

  const [reconcileOpen, setReconcileOpen] = useState(false);
  const [resendEmails, setResendEmails] = useState(false);
  const [report, setReport] = useState<LandingReconcileReportDto | null>(null);
  // One order when the dialog was opened from an order's detail; undefined = every paid landing-page order of the last 120 days.
  const [targetIds, setTargetIds] = useState<string[] | undefined>(undefined);
  const [reconcileError, setReconcileError] = useState<string | null>(null);

  const params = useMemo<LandingOrderQueryParams>(() => ({
    source: source === ALL ? undefined : source,
    paymentStatus: paymentStatus === ALL ? undefined : paymentStatus,
    fulfilmentStatus: fulfilmentStatus === ALL ? undefined : fulfilmentStatus,
    gateway: gateway === ALL ? undefined : gateway,
    campaign: campaign === ALL ? undefined : campaign,
    search: search.trim() || undefined,
    from: from || undefined,
    to: to || undefined,
    scope,
  }), [source, paymentStatus, fulfilmentStatus, gateway, campaign, search, from, to, scope]);

  const load = useCallback(async () => {
    setLoading(true);
    try {
      const [list, totals] = await Promise.all([
        listLandingOrders({ ...params, page, pageSize: PAGE_SIZE }),
        getLandingOrdersSummary(params),
      ]);
      setRows(list.items);
      setTotal(list.total);
      setSummary(totals);
      setError(null);
    } catch (err) {
      setError(errorText(err, 'Could not load the orders.'));
    } finally {
      setLoading(false);
    }
  }, [params, page]);

  useEffect(() => {
    void load();
  }, [load]);

  const loadDetail = useCallback(async (orderId: string) => {
    setDetailLoading(true);
    setClickIds(null);
    try {
      setDetail(await getLandingOrder(orderId));
    } catch (err) {
      toast.error(errorText(err, 'Could not load that order.'));
      setDetailId(null);
    } finally {
      setDetailLoading(false);
    }
  }, []);

  useEffect(() => {
    if (!detailId) return;
    void loadDetail(detailId);
  }, [detailId, loadDetail]);

  function changeFilter<T>(setter: (value: T) => void, value: T) {
    setter(value);
    setPage(1);
  }

  const pageCount = Math.max(1, Math.ceil(total / PAGE_SIZE));
  const firstOnPage = total === 0 ? 0 : (page - 1) * PAGE_SIZE + 1;
  const lastOnPage = Math.min(total, page * PAGE_SIZE);

  async function exportCsv() {
    setBusy('export');
    try {
      const blob = await downloadLandingOrdersCsv(params);
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = `orders-${new Date().toISOString().slice(0, 10)}.csv`;
      document.body.appendChild(link);
      link.click();
      link.remove();
      window.setTimeout(() => URL.revokeObjectURL(url), 10_000);
    } catch (err) {
      toast.error(errorText(err, 'Could not export the orders.'));
    } finally {
      setBusy(null);
    }
  }

  async function openInvoice(invoiceId: string) {
    setBusy('invoice');
    try {
      const url = await downloadAdminBillingInvoice(invoiceId);
      window.open(url, '_blank', 'noopener');
    } catch (err) {
      toast.error(errorText(err, 'Could not open the invoice.'));
    } finally {
      setBusy(null);
    }
  }

  async function resendEmail(orderId: string) {
    setBusy('resend');
    try {
      const outcome = await resendLandingOrderRegistrationEmail(orderId);
      if (outcome.status === 'sent' || outcome.status === 'activated') toast.success(outcome.message);
      else toast.error(outcome.message);
      await Promise.all([load(), loadDetail(orderId)]);
    } catch (err) {
      toast.error(errorText(err, 'Could not resend the registration e-mail.'));
    } finally {
      setBusy(null);
    }
  }

  async function showClickIds(orderId: string) {
    setBusy('clickids');
    try {
      setClickIds(await getLandingOrderAttribution(orderId));
    } catch (err) {
      toast.error(errorText(err, 'Only a system admin can view click identifiers.'));
    } finally {
      setBusy(null);
    }
  }

  async function runReconcile(apply: boolean, orderIds?: string[]) {
    setBusy(apply ? 'reconcile-apply' : 'reconcile-preview');
    setReconcileError(null);
    try {
      const result = await reconcileLandingOrders({
        apply,
        orderIds,
        source: orderIds ? undefined : 'ads_page',
        sinceDays: 120,
        resendRegistrationEmails: resendEmails,
      });
      setReport(result);
      if (apply) {
        toast.success(`${result.repaired} order${result.repaired === 1 ? '' : 's'} repaired.`);
        await load();
        if (detailId) await loadDetail(detailId);
      }
    } catch (err) {
      setReconcileError(errorText(err, 'Could not reconcile the orders.'));
    } finally {
      setBusy(null);
    }
  }

  const columns = useMemo<ColumnDef<LandingOrderRowDto>[]>(() => [
    {
      id: 'order',
      header: 'Order',
      cell: ({ row }) => (
        <div className="min-w-[180px]">
          <div className="font-mono text-xs break-all">{row.original.orderId}</div>
          <div className="text-xs text-admin-fg-muted">{when(row.original.createdAt)}</div>
          {row.original.isTest ? <Badge variant="default" size="sm">Test</Badge> : null}
        </div>
      ),
    },
    {
      id: 'customer',
      header: 'Customer',
      cell: ({ row }) => (
        <div className="min-w-[170px]">
          <div className="font-medium">{row.original.customerName}</div>
          <div className="text-xs text-admin-fg-muted break-all">{row.original.customerEmail}</div>
          <Badge variant={row.original.accountStatus === 'registered' ? 'success' : 'warning'} size="sm">
            {row.original.accountStatus === 'registered' ? 'Registered' : 'Not registered yet'}
          </Badge>
        </div>
      ),
    },
    {
      id: 'product',
      header: 'Product',
      cell: ({ row }) => (
        <div className="min-w-[200px] text-sm">
          <div>{row.original.product}</div>
          <div className="text-xs text-admin-fg-muted">
            {[row.original.profession, row.original.examFormat].filter(Boolean).join(' · ') || 'Not set'}
          </div>
        </div>
      ),
    },
    {
      id: 'amount',
      header: 'Amount',
      cell: ({ row }) => (
        <div className="min-w-[110px] tabular-nums">
          <div>{money(row.original.amount, row.original.currency)}</div>
          {row.original.payableAmount != null && row.original.payableCurrency
            && row.original.payableCurrency !== row.original.currency ? (
            <div className="text-xs text-admin-fg-muted">pays {money(row.original.payableAmount, row.original.payableCurrency)}</div>
          ) : null}
          {row.original.refundedAmount > 0 ? (
            <div className="text-xs text-admin-danger">refunded {money(row.original.refundedAmount, row.original.currency)}</div>
          ) : null}
        </div>
      ),
    },
    {
      id: 'method',
      header: 'Gateway / reference',
      cell: ({ row }) => (
        <div className="min-w-[150px] text-sm">
          <div>{row.original.method}</div>
          <div className="font-mono text-xs text-admin-fg-muted break-all">{row.original.gatewayReference ?? 'None'}</div>
        </div>
      ),
    },
    {
      id: 'payment',
      header: 'Payment',
      cell: ({ row }) => <StatusBadge map={PAYMENT_STATUS} value={row.original.paymentStatus} />,
    },
    {
      id: 'fulfilment',
      header: 'Fulfilment',
      cell: ({ row }) => (
        <div className="min-w-[150px]">
          <StatusBadge map={FULFILMENT_STATUS} value={row.original.fulfilmentStatus} />
          {row.original.note ? <div className="mt-1 text-xs text-admin-fg-muted">{row.original.note}</div> : null}
        </div>
      ),
    },
    {
      id: 'source',
      header: 'Source / campaign',
      cell: ({ row }) => (
        <div className="min-w-[150px] text-sm">
          <div>{row.original.sourceLabel}</div>
          {row.original.attributionStatus === 'missing' && row.original.paymentStatus !== 'awaiting_payment' ? (
            <Badge variant="warning" size="sm">Campaign not recorded</Badge>
          ) : row.original.attributionStatus === 'landing_only' && row.original.paymentStatus !== 'awaiting_payment' ? (
            <Badge variant="muted" size="sm">No campaign parameters</Badge>
          ) : (
            <div className="text-xs text-admin-fg-muted">
              {[row.original.utmSource, row.original.utmMedium, row.original.campaign].filter(Boolean).join(' / ') || 'None'}
            </div>
          )}
        </div>
      ),
    },
    {
      id: 'actions',
      header: '',
      cell: ({ row }) => (
        <Button variant="ghost" size="sm" startIcon={<Eye className="h-4 w-4" />} onClick={() => setDetailId(row.original.orderId)}>
          Open
        </Button>
      ),
    },
  ], []);

  const cards = summary ? summary.totals : [];

  return (
    <div className="flex flex-col gap-4 p-3 sm:p-4">
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      <div className="flex flex-wrap items-end gap-3">
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="orders-search" className="text-xs text-admin-fg-muted">Find an order</Label>
          <form
            className="flex gap-2"
            onSubmit={(event) => {
              event.preventDefault();
              changeFilter(setSearch, searchInput);
            }}
          >
            <Input
              id="orders-search"
              value={searchInput}
              onChange={(event) => setSearchInput(event.target.value)}
              placeholder="Order id, e-mail, name, gateway reference, campaign"
              wrapperClassName="w-full sm:w-[340px]"
            />
            <Button type="submit" variant="secondary">Search</Button>
          </form>
        </div>
        <FilterSelect id="orders-source" label="Source" value={source} options={SOURCE_OPTIONS} onChange={(v) => changeFilter(setSource, v)} />
        <FilterSelect id="orders-payment" label="Payment" value={paymentStatus} options={PAYMENT_OPTIONS} onChange={(v) => changeFilter(setPaymentStatus, v)} />
        <FilterSelect id="orders-fulfilment" label="Fulfilment" value={fulfilmentStatus} options={FULFILMENT_OPTIONS} onChange={(v) => changeFilter(setFulfilmentStatus, v)} />
        <FilterSelect id="orders-gateway" label="Gateway / method" value={gateway} options={GATEWAY_OPTIONS} onChange={(v) => changeFilter(setGateway, v)} />
        <FilterSelect
          id="orders-campaign"
          label="Campaign"
          value={campaign}
          options={[{ value: ALL, label: 'Any campaign' }, ...(summary?.campaigns ?? []).map((c) => ({ value: c, label: c }))]}
          onChange={(v) => changeFilter(setCampaign, v)}
        />
        <FilterSelect
          id="orders-scope"
          label="Show"
          value={scope}
          options={SCOPE_OPTIONS}
          onChange={(v) => changeFilter(setScope, v as NonNullable<LandingOrderQueryParams['scope']>)}
        />
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="orders-from" className="text-xs text-admin-fg-muted">From</Label>
          <Input id="orders-from" type="date" value={from} onChange={(event) => changeFilter(setFrom, event.target.value)} wrapperClassName="w-[160px]" />
        </div>
        <div className="flex flex-col gap-1.5">
          <Label htmlFor="orders-to" className="text-xs text-admin-fg-muted">To</Label>
          <Input id="orders-to" type="date" value={to} onChange={(event) => changeFilter(setTo, event.target.value)} wrapperClassName="w-[160px]" />
        </div>
        <div className="flex gap-2">
          <Button variant="ghost" onClick={() => void load()} startIcon={<RefreshCw className="h-4 w-4" />}>Refresh</Button>
          <Button variant="secondary" onClick={() => void exportCsv()} disabled={busy === 'export'} startIcon={<Download className="h-4 w-4" />}>
            Export CSV
          </Button>
          <Button variant="secondary" onClick={() => { setTargetIds(undefined); setReport(null); setReconcileError(null); setReconcileOpen(true); }} startIcon={<Wrench className="h-4 w-4" />}>
            Reconcile landing orders
          </Button>
        </div>
      </div>

      {summary ? (
        <div className="grid gap-3 md:grid-cols-2 xl:grid-cols-4">
          <SummaryCard label="Paid orders" value={String(summary.paidOrders)} hint={`${summary.orders} orders in this view`} />
          <SummaryCard label="Paid - awaiting registration" value={String(summary.awaitingRegistration)} hint="Payment confirmed, customer not registered yet" />
          <SummaryCard label="Pending verification" value={String(summary.pendingVerification)} hint="Receipt uploaded, funds not yet confirmed" />
          <SummaryCard label="Campaign not recorded" value={String(summary.missingAttribution)} hint={summary.duplicatePayments > 0 ? `${summary.duplicatePayments} duplicate payment(s) need a refund review` : 'Paid orders with no campaign or click id'} />
          {cards.map((c) => (
            <div key={c.currency} className="rounded-lg border border-admin-border bg-admin-bg-surface p-3 md:col-span-2 xl:col-span-4">
              <div className="mb-1 text-xs font-medium uppercase text-admin-fg-muted">{c.currency} - {c.paidOrders} paid order{c.paidOrders === 1 ? '' : 's'}</div>
              <div className="grid grid-cols-2 gap-3 text-sm md:grid-cols-5">
                <Figure label="Total sales" value={money(c.totalSales, c.currency)} />
                <Figure label="Attributed sales" value={money(c.attributedSales, c.currency)} />
                <Figure label="Not attributed" value={money(c.unattributedSales, c.currency)} />
                <Figure label="Refunds" value={money(c.refunds, c.currency)} />
                <Figure label="Net receipts" value={money(c.netReceipts, c.currency)} />
              </div>
            </div>
          ))}
          {summary.byCampaign.length > 0 ? (
            <div className="rounded-lg border border-admin-border bg-admin-bg-surface p-3 md:col-span-2 xl:col-span-4">
              <div className="mb-1 text-xs font-medium uppercase text-admin-fg-muted">Revenue by campaign (never summed across currencies)</div>
              <div className="flex flex-wrap gap-2 text-xs">
                {summary.byCampaign.slice(0, 12).map((g) => (
                  <span key={`${g.key}-${g.currency}`} className="rounded-md bg-admin-bg-subtle px-2 py-1">
                    {g.label}: {money(g.totalSales, g.currency)} ({g.paidOrders})
                  </span>
                ))}
              </div>
            </div>
          ) : null}
        </div>
      ) : null}

      <DataTable
        columns={columns}
        data={rows}
        loading={loading}
        enablePagination={false}
        emptyMessage="No orders match these filters."
        searchPlaceholder="Search this page…"
        onRowClick={(row) => setDetailId(row.orderId)}
      />

      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 text-sm text-admin-fg-muted">
        <span>{total === 0 ? 'No orders match these filters.' : `Showing ${firstOnPage}–${lastOnPage} of ${total}`}</span>
        <div className="flex items-center gap-2">
          <Button variant="outline" size="sm" disabled={page <= 1 || loading} onClick={() => setPage((p) => Math.max(1, p - 1))} startIcon={<ChevronLeft className="h-4 w-4" />}>
            Previous
          </Button>
          <span className="tabular-nums">Page {page} of {pageCount}</span>
          <Button variant="outline" size="sm" disabled={page >= pageCount || loading} onClick={() => setPage((p) => p + 1)} endIcon={<ChevronRight className="h-4 w-4" />}>
            Next
          </Button>
        </div>
      </div>

      <Dialog open={detailId !== null} onOpenChange={(open) => { if (!open) { setDetailId(null); setDetail(null); } }}>
        <DialogContent className="max-h-[90vh] max-w-3xl overflow-y-auto">
          <DialogHeader>
            <DialogTitle>Order {detailId}</DialogTitle>
            <DialogDescription>Payment, fulfilment, e-mails, alerts and attribution for this order.</DialogDescription>
          </DialogHeader>
          {detailLoading || !detail ? (
            <p className="text-sm text-admin-fg-muted">Loading…</p>
          ) : (
            <OrderDetail
              detail={detail}
              busy={busy}
              clickIds={clickIds}
              onResend={() => void resendEmail(detail.row.orderId)}
              onInvoice={(invoiceId) => void openInvoice(invoiceId)}
              onClickIds={() => void showClickIds(detail.row.orderId)}
              onReconcile={() => { setTargetIds([detail.row.orderId]); setReport(null); setReconcileError(null); setReconcileOpen(true); void runReconcile(false, [detail.row.orderId]); }}
            />
          )}
        </DialogContent>
      </Dialog>

      <Dialog open={reconcileOpen} onOpenChange={setReconcileOpen}>
        <DialogContent className="max-h-[90vh] max-w-2xl overflow-y-auto">
          <DialogHeader>
            <DialogTitle>Reconcile landing-page orders</DialogTitle>
            <DialogDescription>
              Checks every paid order and repairs what is missing: the admin receipt, the Admin Panel notification, an order whose customer registered but was never
              activated. Nobody is asked to pay again or upload a receipt, nothing is granted twice, and the original source and times are kept. Preview first.
            </DialogDescription>
          </DialogHeader>
          {reconcileError ? <InlineAlert variant="error">{reconcileError}</InlineAlert> : null}
          <label className="flex items-center gap-2 text-sm">
            <input type="checkbox" checked={resendEmails} onChange={(event) => setResendEmails(event.target.checked)} />
            Also e-mail the registration link to customers who never received it
          </label>
          {report ? <ReconcileReport report={report} /> : null}
          <DialogFooter>
            <Button variant="ghost" onClick={() => setReconcileOpen(false)}>Close</Button>
            <Button variant="secondary" disabled={busy !== null} onClick={() => void runReconcile(false, targetIds)}>
              {busy === 'reconcile-preview' ? 'Checking…' : 'Preview'}
            </Button>
            <Button
              variant="primary"
              disabled={busy !== null || !report || report.withFindings === 0}
              onClick={() => void runReconcile(true, targetIds)}
            >
              {busy === 'reconcile-apply' ? 'Repairing…' : 'Apply repairs'}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  );
}

function FilterSelect({ id, label, value, options, onChange }: {
  id: string;
  label: string;
  value: string;
  options: { value: string; label: string }[];
  onChange: (value: string) => void;
}) {
  return (
    <div className="flex flex-col gap-1.5">
      <Label htmlFor={id} className="text-xs text-admin-fg-muted">{label}</Label>
      <Select value={value} onValueChange={onChange}>
        <SelectTrigger id={id} className="w-full sm:w-[210px]">
          <SelectValue placeholder={label} />
        </SelectTrigger>
        <SelectContent>
          {options.map((option) => (
            <SelectItem key={option.value} value={option.value}>{option.label}</SelectItem>
          ))}
        </SelectContent>
      </Select>
    </div>
  );
}

function SummaryCard({ label, value, hint }: { label: string; value: string; hint: string }) {
  return (
    <div className="rounded-lg border border-admin-border bg-admin-bg-surface p-3">
      <div className="text-xs text-admin-fg-muted">{label}</div>
      <div className="text-2xl font-semibold tabular-nums">{value}</div>
      <div className="text-xs text-admin-fg-muted">{hint}</div>
    </div>
  );
}

function Figure({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <div className="text-xs text-admin-fg-muted">{label}</div>
      <div className="font-medium tabular-nums">{value}</div>
    </div>
  );
}

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="min-w-0">
      <div className="text-xs text-admin-fg-muted">{label}</div>
      <div className="text-sm break-words">{children}</div>
    </div>
  );
}

function OrderDetail({ detail, busy, clickIds, onResend, onInvoice, onClickIds, onReconcile }: {
  detail: LandingOrderDetailDto;
  busy: string | null;
  clickIds: Record<string, string> | null;
  onResend: () => void;
  onInvoice: (invoiceId: string) => void;
  onClickIds: () => void;
  onReconcile: () => void;
}) {
  const row = detail.row;
  const canResend = row.fulfilmentStatus === 'awaiting_registration';
  const proofsHref = `/admin/billing/orders?view=orders&tab=proofs&q=${encodeURIComponent(row.orderId)}${row.proofId ? `&paymentId=${encodeURIComponent(row.proofId)}` : ''}`;
  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap gap-2">
        <StatusBadge map={PAYMENT_STATUS} value={row.paymentStatus} />
        <StatusBadge map={FULFILMENT_STATUS} value={row.fulfilmentStatus} />
        <Badge variant={row.accountStatus === 'registered' ? 'success' : 'warning'} size="sm">
          {row.accountStatus === 'registered' ? 'Registered account' : 'Registration pending'}
        </Badge>
        {row.adminNotified ? <Badge variant="info" size="sm">Admin notified</Badge> : null}
      </div>
      {row.note ? <InlineAlert variant="info">{row.note}</InlineAlert> : null}

      <div className="grid gap-3 sm:grid-cols-2">
        <Field label="Customer">{row.customerName}</Field>
        <Field label="E-mail">{row.customerEmail}</Field>
        <Field label="Product">{row.items.length > 0 ? row.items.join('; ') : row.product}</Field>
        <Field label="Profession · exam format">{[row.profession, row.examFormat].filter(Boolean).join(' · ') || 'Not set'}</Field>
        <Field label="Order amount">{money(row.amount, row.currency)}{row.couponCode ? ` (code ${row.couponCode})` : ''}</Field>
        <Field label="Charged in">{row.payableAmount != null && row.payableCurrency ? money(row.payableAmount, row.payableCurrency) : 'Same currency'}</Field>
        <Field label="Method">{row.method}</Field>
        <Field label="Gateway reference">{row.gatewayReference ?? 'None'}{row.startedOnNote ? ` - ${row.startedOnNote}` : ''}</Field>
        <Field label="Created">{when(row.createdAt)}</Field>
        <Field label="Payment confirmed">{when(row.paidAt)}</Field>
        <Field label="Source">{row.sourceLabel}</Field>
        <Field label="Campaign">{row.campaign ?? (row.attributionStatus === 'missing' ? 'Not recorded' : row.attributionStatus === 'landing_only' ? 'Arrived without campaign parameters' : 'None')}</Field>
        <Field label="UTM source / medium">{[row.utmSource, row.utmMedium].filter(Boolean).join(' / ') || 'None'}</Field>
        <Field label="Ad click id">{row.clickIdType ? row.clickIdType.toUpperCase() : 'None'}</Field>
        <Field label="Landing page">{row.landingPath ?? 'Not recorded'}</Field>
        <Field label="Registration e-mail">{EMAIL_STATUS[row.registrationEmail] ?? row.registrationEmail}{row.registrationEmailAt ? ` (${when(row.registrationEmailAt)})` : ''}</Field>
        <Field label="Google Analytics purchase">
          {ANALYTICS_STATUS[row.analytics.ga4] ?? row.analytics.ga4}{row.analytics.ga4Note ? ` - ${row.analytics.ga4Note}` : ''}
        </Field>
        <Field label="Meta / TikTok purchase">{ANALYTICS_STATUS[row.analytics.meta] ?? row.analytics.meta} / {ANALYTICS_STATUS[row.analytics.tikTok] ?? row.analytics.tikTok}</Field>
        <Field label="Refunded">{row.refundedAmount > 0 ? money(row.refundedAmount, row.currency) : 'None'}</Field>
      </div>
      {row.duplicatePayments > 0 ? (
        <InlineAlert variant="warning">
          {row.duplicatePayments} more verified payment(s) were recorded for this order. The order is counted once; review the extra payment(s) for a refund.
        </InlineAlert>
      ) : null}
      {row.rejectionReason ? <InlineAlert variant="error">Receipt rejected: {row.rejectionReason}</InlineAlert> : null}

      <div className="flex flex-wrap gap-2">
        {canResend ? (
          <Button variant="secondary" size="sm" disabled={busy !== null} onClick={onResend} startIcon={<Send className="h-4 w-4" />}>
            {busy === 'resend' ? 'Sending…' : 'Resend registration e-mail'}
          </Button>
        ) : null}
        {row.invoiceId ? (
          <Button variant="secondary" size="sm" disabled={busy !== null} onClick={() => onInvoice(row.invoiceId!)} startIcon={<FileText className="h-4 w-4" />}>
            Invoice{row.invoiceNumber ? ` #${row.invoiceNumber}` : ''}
          </Button>
        ) : null}
        {row.proofId ? (
          <Link href={proofsHref} className="inline-flex items-center gap-1 rounded-md border border-admin-border px-3 py-1.5 text-sm hover:bg-admin-bg-subtle">
            <Eye className="h-4 w-4" /> Open receipt review
          </Link>
        ) : null}
        <Button variant="secondary" size="sm" disabled={busy !== null} onClick={onReconcile} startIcon={<Wrench className="h-4 w-4" />}>
          Check and repair this order
        </Button>
        <Button variant="ghost" size="sm" disabled={busy !== null} onClick={onClickIds}>
          Show ad click identifiers
        </Button>
      </div>

      {clickIds ? (
        <div className="rounded-lg border border-admin-border p-3">
          <div className="mb-1 text-xs font-medium uppercase text-admin-fg-muted">Stored attribution (restricted)</div>
          <dl className="grid gap-x-4 gap-y-1 text-xs sm:grid-cols-2">
            {Object.entries(clickIds).map(([key, value]) => (
              <div key={key} className="min-w-0">
                <dt className="text-admin-fg-muted">{key}</dt>
                <dd className="font-mono break-all">{value}</dd>
              </div>
            ))}
          </dl>
        </div>
      ) : null}

      <DetailList title="Payments" empty="No payment attempt.">
        {detail.transactions.map((t) => (
          <li key={t.id}>{t.gateway} · {t.status} · {money(t.amount, t.currency)} · <span className="font-mono">{t.gatewayTransactionId}</span> · {when(t.updatedAt)}</li>
        ))}
      </DetailList>
      <DetailList title="Receipts" empty="No receipt rows.">
        {detail.proofs.map((p) => (
          <li key={p.id}>{p.kind === 'gateway_receipt' ? 'System receipt' : 'Uploaded receipt'} · {p.status} · {p.method} · {when(p.submittedAt)}{p.adminNotes ? ` · ${p.adminNotes}` : ''}</li>
        ))}
      </DetailList>
      <DetailList title="Customer e-mails" empty="No registration e-mail has been recorded.">
        {detail.emails.map((e, index) => (
          <li key={`${e.code}-${index}`}>{e.code} · {e.status} · {when(e.sentAt ?? e.createdAt)}{e.failureReason ? ` · ${e.failureReason}` : ''}</li>
        ))}
      </DetailList>
      <DetailList title="Admin alerts" empty="No admin alert has been recorded.">
        {detail.alerts.map((a, index) => (
          <li key={`${a.kind}-${a.channel}-${index}`}>{a.kind} · {a.channel} · {a.status} · {when(a.createdAt)}</li>
        ))}
      </DetailList>
      <DetailList title="History" empty="No audit entries.">
        {detail.timeline.map((entry, index) => (
          <li key={`${entry.action}-${index}`}>{when(entry.at)} · {entry.action}{entry.actor ? ` · ${entry.actor}` : ''}</li>
        ))}
      </DetailList>
    </div>
  );
}

function DetailList({ title, empty, children }: { title: string; empty: string; children: React.ReactNode[] }) {
  return (
    <div>
      <div className="mb-1 text-xs font-medium uppercase text-admin-fg-muted">{title}</div>
      {children.length === 0 ? <p className="text-sm text-admin-fg-muted">{empty}</p> : <ul className="list-disc space-y-1 pl-5 text-sm">{children}</ul>}
    </div>
  );
}

const FINDING_TEXT: Record<string, string> = {
  missing_admin_receipt: 'No admin receipt row (invisible in Payment proofs)',
  missing_admin_notification: 'No Admin Panel notification',
  registered_but_not_activated: 'Customer registered but the order was never activated',
  registration_email_not_delivered: 'Registration e-mail never delivered',
  amount_differs_from_order: 'Paid amount differs from the order total',
  ga4_purchase_failed: 'Google Analytics purchase failed to send',
  order_not_found: 'Order not found',
};

const ACTION_TEXT: Record<string, string> = {
  admin_receipt_created: 'Admin receipt created',
  admin_notification_created: 'Admin Panel notification created',
  order_activated: 'Order activated',
  registration_email_resent: 'Registration e-mail sent',
};

function describe(map: Record<string, string>, key: string): string {
  if (key.startsWith('duplicate_payments:')) return `${key.split(':')[1]} duplicate payment(s) - review for refund`;
  return map[key] ?? key.replace(/_/g, ' ');
}

function ReconcileReport({ report }: { report: LandingReconcileReportDto }) {
  return (
    <div className="flex flex-col gap-2">
      <p className="text-sm">
        {report.applied ? 'Applied' : 'Preview'}: {report.checked} order(s) checked, {report.withFindings} with something to repair, {report.repaired} repaired.
      </p>
      <ul className="max-h-72 space-y-2 overflow-y-auto text-sm">
        {report.items.filter((item) => item.findings.length > 0 || item.actions.length > 0 || item.errors.length > 0).map((item) => (
          <li key={item.orderId} className="rounded-md border border-admin-border p-2">
            <div className="font-mono text-xs break-all">{item.orderId}</div>
            <div className="text-xs text-admin-fg-muted">{item.paymentStatus} · {item.fulfilmentStatus}</div>
            {item.findings.map((f) => <div key={f}>Found: {describe(FINDING_TEXT, f)}</div>)}
            {item.actions.map((a) => <div key={a} className="text-admin-success">Done: {describe(ACTION_TEXT, a)}</div>)}
            {item.errors.map((e) => <div key={e} className="text-admin-danger">Could not complete: {e.replace(/_/g, ' ')}</div>)}
          </li>
        ))}
      </ul>
      {report.items.every((item) => item.findings.length === 0 && item.actions.length === 0 && item.errors.length === 0) ? (
        <p className="text-sm text-admin-fg-muted">Everything checked is complete.</p>
      ) : null}
    </div>
  );
}
