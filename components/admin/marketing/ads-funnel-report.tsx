'use client';

import { useCallback, useEffect, useState } from 'react';
import { RefreshCw } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { InlineAlert } from '@/components/ui/alert';
import { fetchAdsFunnelReport, type AdsFunnelGroup, type AdsFunnelGroupBy, type AdsFunnelReport } from '@/lib/api/ads-funnel-report';

type Filters = { from: string; to: string; groupBy: AdsFunnelGroupBy };

/** A date as YYYY-MM-DD on the Cairo calendar, the same calendar the report uses. */
function cairoDay(offsetDays = 0): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Africa/Cairo' }).format(new Date(Date.now() + offsetDays * 86_400_000));
}

function initialFilters(): Filters {
  return { from: cairoDay(-29), to: cairoDay(0), groupBy: 'campaign' };
}

const number = (value: number) => value.toLocaleString('en-GB', { maximumFractionDigits: 2 });

function FunnelTable({ group }: { group: AdsFunnelGroup }) {
  return (
    <div className="overflow-x-auto rounded-lg border border-[var(--admin-border)]">
      <table className="min-w-full text-sm">
        <thead className="bg-admin-bg-subtle text-left text-xs uppercase tracking-wide text-admin-fg-muted">
          <tr>
            <th className="px-3 py-2 font-medium">Stage</th>
            <th className="px-3 py-2 text-right font-medium">Count</th>
            <th className="px-3 py-2 text-right font-medium">% of previous</th>
          </tr>
        </thead>
        <tbody>
          {group.stages.map((stage) => (
            <tr key={stage.key} className="border-t border-[var(--admin-border)]">
              <td className="px-3 py-2 align-top">
                <div className={stage.key === 'purchase' ? 'font-medium' : undefined}>{stage.label}</div>
                {stage.note ? <div className="text-xs text-admin-fg-muted">{stage.note}</div> : null}
              </td>
              <td className="px-3 py-2 text-right align-top tabular-nums">{number(stage.count)}</td>
              <td className="px-3 py-2 text-right align-top tabular-nums text-admin-fg-muted">
                {stage.rateOfPrevious === null ? '-' : `${number(stage.rateOfPrevious)}%`}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function GroupDetails({ group }: { group: AdsFunnelGroup }) {
  return (
    <div className="grid grid-cols-1 gap-3 text-sm sm:grid-cols-2">
      <div className="rounded-lg border border-[var(--admin-border)] p-3">
        <p className="text-xs uppercase tracking-wide text-admin-fg-muted">Manual receipts (not purchases)</p>
        <p className="mt-1 tabular-nums">
          {number(group.receipts.uploaded)} uploaded, {number(group.receipts.approved)} approved, {number(group.receipts.rejected)} rejected,{' '}
          {number(group.receipts.pending)} waiting
        </p>
        <p className="mt-1 text-xs text-admin-fg-muted">Paid, held until account setup: {number(group.heldForSetup)}</p>
      </div>
      <div className="rounded-lg border border-[var(--admin-border)] p-3">
        <p className="text-xs uppercase tracking-wide text-admin-fg-muted">Revenue by currency</p>
        {group.revenue.length === 0 ? (
          <p className="mt-1 text-admin-fg-muted">No verified purchases.</p>
        ) : (
          <ul className="mt-1 space-y-0.5">
            {group.revenue.map((r) => (
              <li key={r.currency} className="tabular-nums">
                {r.currency} {number(r.amount)} <span className="text-admin-fg-muted">({number(r.orders)} orders)</span>
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
  );
}

/** Admin > Marketing analytics > Ads funnel: aggregated ads-page funnel from server truth, for agency and marketing users. */
export default function AdsFunnelReportView() {
  const [draft, setDraft] = useState<Filters>(initialFilters);
  const [applied, setApplied] = useState<Filters>(initialFilters);
  const [report, setReport] = useState<AdsFunnelReport | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setReport(await fetchAdsFunnelReport(applied));
    } catch (err: any) {
      setReport(null);
      setError(err?.userMessage ?? err?.message ?? 'Could not load the ads funnel.');
    } finally {
      setLoading(false);
    }
  }, [applied]);

  useEffect(() => { void load(); }, [load]);

  return (
    <div className="space-y-4">
      <Card>
        <CardContent className="space-y-4 pt-6">
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-3">
            <Input label="From" type="date" value={draft.from} onChange={(e) => setDraft({ ...draft, from: e.target.value })} />
            <Input label="To" type="date" value={draft.to} onChange={(e) => setDraft({ ...draft, to: e.target.value })} />
            <NativeSelect
              label="Group by"
              value={draft.groupBy}
              onChange={(e) => setDraft({ ...draft, groupBy: e.target.value as AdsFunnelGroupBy })}
              options={[
                { value: 'campaign', label: 'Campaign (utm_campaign)' },
                { value: 'source', label: 'Source (utm_source)' },
                { value: 'none', label: 'No grouping' },
              ]}
            />
          </div>
          <div className="flex flex-wrap gap-2">
            <Button startIcon={<RefreshCw className="h-4 w-4" />} onClick={() => setApplied(draft)}>Apply</Button>
            <Button variant="ghost" onClick={() => { const fresh = initialFilters(); setDraft(fresh); setApplied(fresh); }}>Reset</Button>
          </div>
        </CardContent>
      </Card>

      <InlineAlert variant="info">
        A receipt upload is not a purchase. Purchases count only verified paid orders: a confirmed online payment or a receipt an admin approved, once per order.
      </InlineAlert>

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {loading ? <p className="text-sm text-admin-fg-muted">Loading…</p> : null}

      {report && !loading ? (
        <>
          <Card>
            <CardContent className="space-y-4 pt-6">
              <div className="space-y-1">
                <h2 className="text-lg font-semibold">All ads page orders</h2>
                <p className="text-sm text-admin-fg-muted">{report.from} to {report.to}, Cairo days. Aggregated figures only.</p>
              </div>
              <FunnelTable group={report.totals} />
              <GroupDetails group={report.totals} />
            </CardContent>
          </Card>

          {report.groupBy !== 'none'
            ? report.groups.map((group) => (
                <Card key={group.key}>
                  <CardContent className="space-y-4 pt-6">
                    <h3 className="text-base font-semibold">
                      {report.groupBy === 'source' ? 'Source' : 'Campaign'}: {group.key}
                    </h3>
                    <FunnelTable group={group} />
                    <GroupDetails group={group} />
                  </CardContent>
                </Card>
              ))
            : null}

          <div className="space-y-1">
            <p className="text-xs text-admin-fg-muted">{report.browserEventsNote}</p>
            {report.notes.map((note) => <p key={note} className="text-xs text-admin-fg-muted">{note}</p>)}
            {report.mergedGroups > 0 ? (
              <p className="text-xs text-admin-fg-muted">{report.mergedGroups} small groups were merged into &quot;(other)&quot; (fewer than {report.minGroup}).</p>
            ) : null}
            <p className="text-xs text-admin-fg-muted">
              Generated {new Date(report.generatedAt).toLocaleString('en-GB', { timeZone: 'Africa/Cairo' })} (Cairo).
            </p>
          </div>
        </>
      ) : null}
    </div>
  );
}
