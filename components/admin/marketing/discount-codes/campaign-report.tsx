'use client';

import { useCallback, useEffect, useState } from 'react';
import { Download, RefreshCw } from 'lucide-react';

import { Badge, type BadgeTone } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import {
  downloadDiscountCodeReport,
  downloadDiscountCodeSummaryPdf,
  fetchDiscountCodeReport,
  type DiscountFailedAttempts,
  type DiscountReport,
  type DiscountReportBreakdown,
  type DiscountReportFilter,
  type DiscountReportRow,
} from '@/lib/api/admin-discount-codes';
import { formatMoney } from './shared';

const PAGE_SIZE = 25;

const STATUS_FILTERS = [
  { value: '', label: 'Everything' },
  { value: 'confirmed', label: 'Confirmed sales' },
  { value: 'applied', label: 'Paid' },
  { value: 'incomplete', label: 'Incomplete (not paid yet)' },
  { value: 'refunded', label: 'Refunded' },
  { value: 'released', label: 'Given back (never paid)' },
];

const ROW_LABEL: Record<DiscountReportRow['status'], { label: string; tone: BadgeTone }> = {
  applied: { label: 'Paid', tone: 'success' },
  reserved: { label: 'Not paid yet', tone: 'warning' },
  refunded: { label: 'Refunded', tone: 'danger' },
  released: { label: 'Given back', tone: 'secondary' },
};

function BreakdownTable({ title, rows }: { title: string; rows: DiscountReportBreakdown[] }) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>{title}</CardTitle>
      </CardHeader>
      <CardContent>
        {rows.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">No confirmed sales yet.</p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[22rem] text-sm">
              <thead>
                <tr className="text-left text-xs uppercase tracking-wide text-admin-fg-muted">
                  <th scope="col" className="py-1.5 pr-3 font-semibold">Name</th>
                  <th scope="col" className="py-1.5 pr-3 text-right font-semibold">Orders</th>
                  <th scope="col" className="py-1.5 pr-3 text-right font-semibold">Original</th>
                  <th scope="col" className="py-1.5 pr-3 text-right font-semibold">Discount</th>
                  <th scope="col" className="py-1.5 text-right font-semibold">Net</th>
                </tr>
              </thead>
              <tbody>
                {rows.map((row) => (
                  <tr key={`${row.currency}:${row.label}`} className="border-t border-[var(--admin-border)] tabular-nums">
                    <td className="py-1.5 pr-3">{row.label}</td>
                    <td className="py-1.5 pr-3 text-right">{row.orders}</td>
                    <td className="py-1.5 pr-3 text-right">{formatMoney(row.gross, row.currency)}</td>
                    <td className="py-1.5 pr-3 text-right">{formatMoney(row.discount, row.currency)}</td>
                    <td className="py-1.5 text-right">{formatMoney(row.net, row.currency)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </CardContent>
    </Card>
  );
}

/** Refused code entries counted by reason. They are not redemptions; typed codes that match no campaign are only counted. */
function FailedAttemptsCard({ failed, single }: { failed: DiscountFailedAttempts; single: boolean }) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>Failed code attempts ({failed.total})</CardTitle>
      </CardHeader>
      <CardContent className="space-y-3">
        {!failed.recording ? (
          <InlineAlert variant="warning">
            Recording of refused code entries is switched off (Admin &gt; Settings &gt; All backend tunables), so new refused attempts are not counted.
          </InlineAlert>
        ) : null}
        {failed.byReason.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">
            {single ? 'No refused entries of this code in these dates.' : 'No refused entries of any campaign code in these dates.'}
          </p>
        ) : (
          <table className="w-full max-w-md text-sm">
            <thead>
              <tr className="text-left text-xs uppercase tracking-wide text-admin-fg-muted">
                <th scope="col" className="py-1.5 pr-3 font-semibold">Reason</th>
                <th scope="col" className="py-1.5 text-right font-semibold">Attempts</th>
              </tr>
            </thead>
            <tbody>
              {failed.byReason.map((item) => (
                <tr key={item.reason} className="border-t border-[var(--admin-border)] tabular-nums">
                  <td className="py-1.5 pr-3">{item.label}</td>
                  <td className="py-1.5 text-right">{item.count}</td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        <p className="text-xs text-admin-fg-muted">
          Unknown codes (typed codes that match no campaign, in the same dates): <span className="font-medium tabular-nums">{failed.unknownCodes}</span>
        </p>
        {failed.truncated ? (
          <p className="text-xs text-admin-fg-muted">Only the newest entries were counted by reason (the export limit).</p>
        ) : null}
        <p className="text-xs text-admin-fg-muted">{failed.note}</p>
      </CardContent>
    </Card>
  );
}

/**
 * Searchable, downloadable evidence for one campaign (couponId set) or all of them. Refunded, incomplete (priced but not paid)
 * and given-back uses are listed but never counted as confirmed sales; the totals say exactly what they count.
 */
export function CampaignReport({ couponId }: { couponId?: string }) {
  const [draft, setDraft] = useState<DiscountReportFilter>({});
  const [applied, setApplied] = useState<DiscountReportFilter>({});
  const [page, setPage] = useState(1);
  const [report, setReport] = useState<DiscountReport | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [exporting, setExporting] = useState<'csv' | 'xlsx' | 'pdf' | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setReport(await fetchDiscountCodeReport({ ...applied, couponId }, page, PAGE_SIZE));
    } catch (err) {
      console.error(err);
      setError(err instanceof Error ? err.message : 'The report could not be loaded.');
    } finally {
      setLoading(false);
    }
  }, [applied, couponId, page]);

  useEffect(() => {
    void load();
  }, [load]);

  const exportFile = async (format: 'csv' | 'xlsx' | 'pdf') => {
    setExporting(format);
    try {
      if (format === 'pdf') await downloadDiscountCodeSummaryPdf({ ...applied, couponId });
      else await downloadDiscountCodeReport({ ...applied, couponId }, format);
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'The export could not be created.', { id: 'discount-export-error' });
    } finally {
      setExporting(null);
    }
  };

  const set = (key: keyof DiscountReportFilter, value: string) => setDraft((current) => ({ ...current, [key]: value }));
  const totalPages = report ? Math.max(1, Math.ceil(report.total / PAGE_SIZE)) : 1;

  return (
    <div className="space-y-5">
      <Card>
        <CardContent className="space-y-3 pt-4 sm:pt-5">
          <form
            className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4"
            onSubmit={(event) => {
              event.preventDefault();
              setPage(1);
              setApplied({ ...draft });
            }}
          >
            <Input label="From (UK date)" type="date" value={draft.dateFrom ?? ''} onChange={(event) => set('dateFrom', event.target.value)} />
            <Input label="To (UK date)" type="date" value={draft.dateTo ?? ''} onChange={(event) => set('dateTo', event.target.value)} />
            <NativeSelect label="Show" value={draft.status ?? ''} onChange={(event) => set('status', event.target.value)} options={STATUS_FILTERS} />
            <Input label="Search" placeholder="Code, buyer, email, order" value={draft.search ?? ''} onChange={(event) => set('search', event.target.value)} />
            <Input label="Product" placeholder="Name or code" value={draft.product ?? ''} onChange={(event) => set('product', event.target.value)} />
            <Input label="Profession" placeholder="For example medicine" value={draft.profession ?? ''} onChange={(event) => set('profession', event.target.value)} />
            <Input label="Payment method" placeholder="For example whop" value={draft.paymentMethod ?? ''} onChange={(event) => set('paymentMethod', event.target.value)} />
            <div className="flex items-end gap-2">
              <Button type="submit">Apply filters</Button>
              <Button
                type="button"
                variant="ghost"
                onClick={() => {
                  setDraft({});
                  setApplied({});
                  setPage(1);
                }}
              >
                Reset
              </Button>
            </div>
          </form>
          <div className="flex flex-wrap items-center gap-2 border-t border-[var(--admin-border)] pt-3">
            <Button variant="outline" size="sm" onClick={() => void load()} startIcon={<RefreshCw className="h-4 w-4" />}>
              Refresh
            </Button>
            <Button variant="outline" size="sm" loading={exporting === 'csv'} onClick={() => void exportFile('csv')} startIcon={<Download className="h-4 w-4" />}>
              Download CSV
            </Button>
            <Button variant="outline" size="sm" loading={exporting === 'xlsx'} onClick={() => void exportFile('xlsx')} startIcon={<Download className="h-4 w-4" />}>
              Download Excel
            </Button>
            {couponId ? (
              <Button variant="outline" size="sm" loading={exporting === 'pdf'} onClick={() => void exportFile('pdf')} startIcon={<Download className="h-4 w-4" />}>
                PDF summary
              </Button>
            ) : null}
            <p className="text-xs text-admin-fg-muted">Downloads use the filters above (as last applied). Dates are UK calendar days.</p>
          </div>
        </CardContent>
      </Card>

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      {report ? (
        <>
          {report.summary.totals.length === 0 ? (
            <InlineAlert variant="info">No redemptions match these filters yet.</InlineAlert>
          ) : (
            report.summary.totals.map((totals) => (
              <section key={totals.currency} aria-label={`Totals in ${totals.currency}`} className="space-y-2">
                {report.summary.totals.length > 1 ? <h3 className="text-sm font-semibold">{totals.currency}</h3> : null}
                <div className="grid grid-cols-2 gap-3 lg:grid-cols-5">
                  <KpiTile size="sm" label="Confirmed orders" value={totals.confirmedOrders} hint={`${totals.redemptions} redemptions in total`} />
                  <KpiTile size="sm" label="Original sales" value={formatMoney(totals.grossOriginalSales, totals.currency)} hint="Before the code" />
                  <KpiTile size="sm" label="Discount given" value={formatMoney(totals.totalDiscountGiven, totals.currency)} tone="warning" />
                  <KpiTile size="sm" label="Net sales" value={formatMoney(totals.netSales, totals.currency)} tone="success" hint="Amount collected" />
                  <KpiTile
                    size="sm"
                    label="Not counted as sales"
                    value={totals.incompleteOrders + totals.refundedOrders + totals.releasedUses}
                    hint={`${totals.incompleteOrders} unpaid, ${totals.refundedOrders} refunded, ${totals.releasedUses} given back`}
                  />
                </div>
              </section>
            ))
          )}
          <p className="text-xs text-admin-fg-muted">{report.summary.definition}</p>
          {report.failedAttempts ? <FailedAttemptsCard failed={report.failedAttempts} single={Boolean(couponId)} /> : null}
          {report.truncated ? (
            <InlineAlert variant="warning">
              This report shows the newest {report.maxRows} redemptions only. Narrow the dates to see older ones (the limit is set in Admin &gt; Settings &gt; All backend tunables).
            </InlineAlert>
          ) : null}

          <Card>
            <CardHeader>
              <CardTitle>Redemptions ({report.total})</CardTitle>
            </CardHeader>
            <CardContent>
              <div className="overflow-x-auto">
                <table className="w-full min-w-[60rem] text-sm">
                  <thead>
                    <tr className="text-left text-xs uppercase tracking-wide text-admin-fg-muted">
                      <th scope="col" className="py-1.5 pr-3 font-semibold">Date (UK)</th>
                      {couponId ? null : <th scope="col" className="py-1.5 pr-3 font-semibold">Code</th>}
                      <th scope="col" className="py-1.5 pr-3 font-semibold">Buyer</th>
                      <th scope="col" className="py-1.5 pr-3 font-semibold">Products</th>
                      <th scope="col" className="py-1.5 pr-3 font-semibold">Payment</th>
                      <th scope="col" className="py-1.5 pr-3 text-right font-semibold">Original</th>
                      <th scope="col" className="py-1.5 pr-3 text-right font-semibold">Discount</th>
                      <th scope="col" className="py-1.5 pr-3 text-right font-semibold">Paid</th>
                      <th scope="col" className="py-1.5 font-semibold">Status</th>
                    </tr>
                  </thead>
                  <tbody className={loading ? 'opacity-60' : undefined}>
                    {report.items.length === 0 ? (
                      <tr>
                        <td colSpan={couponId ? 8 : 9} className="py-6 text-center text-admin-fg-muted">No redemptions to show.</td>
                      </tr>
                    ) : (
                      report.items.map((row) => (
                        <tr key={row.redemptionId} className="border-t border-[var(--admin-border)] align-top">
                          <td className="whitespace-nowrap py-2 pr-3 text-xs">{row.redeemedAtLondon}</td>
                          {couponId ? null : <td className="py-2 pr-3 font-mono text-xs">{row.couponCode}</td>}
                          <td className="py-2 pr-3">
                            <span className="block font-medium">{row.buyerName}</span>
                            <span className="block text-xs text-admin-fg-muted">{row.buyerEmail}</span>
                            <span className="block text-xs text-admin-fg-muted">{row.profession}</span>
                          </td>
                          <td className="py-2 pr-3">
                            {row.products.length === 0 ? '-' : row.products.map((line) => line.name).join(', ')}
                          </td>
                          <td className="py-2 pr-3 text-xs">
                            <span className="block">{row.paymentMethod}</span>
                            <span className="block text-admin-fg-muted">{row.paymentStatus}</span>
                            <span className="block font-mono text-admin-fg-muted" title={row.quoteId}>{row.quoteId.slice(0, 14)}</span>
                          </td>
                          <td className="py-2 pr-3 text-right tabular-nums">{formatMoney(row.originalAmount, row.currency)}</td>
                          <td className="py-2 pr-3 text-right tabular-nums">{formatMoney(row.discountAmount, row.currency)}</td>
                          <td className="py-2 pr-3 text-right tabular-nums">{formatMoney(row.collectedAmount, row.currency)}</td>
                          <td className="py-2">
                            <Badge variant={ROW_LABEL[row.status].tone} size="sm">{ROW_LABEL[row.status].label}</Badge>
                            {row.confirmedSale ? <span className="mt-1 block text-xs text-admin-fg-muted">Confirmed sale</span> : null}
                          </td>
                        </tr>
                      ))
                    )}
                  </tbody>
                </table>
              </div>
              <div className="mt-3 flex items-center justify-between gap-2">
                <Button variant="outline" size="sm" disabled={page <= 1 || loading} onClick={() => setPage((current) => Math.max(1, current - 1))}>
                  Previous
                </Button>
                <span className="text-xs text-admin-fg-muted">Page {page} of {totalPages}</span>
                <Button variant="outline" size="sm" disabled={page >= totalPages || loading} onClick={() => setPage((current) => current + 1)}>
                  Next
                </Button>
              </div>
            </CardContent>
          </Card>

          <div className="grid gap-4 lg:grid-cols-3">
            <BreakdownTable
              title="By product"
              rows={report.summary.byProduct.map((item) => ({
                label: item.name || item.code,
                currency: item.currency,
                orders: item.orders,
                gross: item.gross,
                discount: item.discount,
                net: item.net,
              }))}
            />
            <BreakdownTable title="By profession" rows={report.summary.byProfession} />
            <BreakdownTable title="By payment method" rows={report.summary.byPaymentMethod} />
          </div>
        </>
      ) : loading ? (
        <p className="text-sm text-admin-fg-muted" role="status">Loading the report...</p>
      ) : null}
    </div>
  );
}
