'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { Download, FileArchive, RefreshCw } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { apiClient, fetchAuthorizedBlob } from '@/lib/api';

const BASE = '/v1/admin/marketing-analytics';

type ReportInfo = { key: string; number: string; title: string; description: string; dateBasis: string; internalOnly: boolean };
type Catalogue = { level: 'internal' | 'agency'; canExport: boolean; timezone: string; version: string; maxRangeDays: number; reports: ReportInfo[] };
type Cell = string | number | null;
type ReportResponse = {
  info: ReportInfo;
  headers: string[];
  rows: Cell[][];
  status: string;
  notes: string[];
  level: string;
  generatedAt: string;
  meta: { key: string; value: string }[];
};
type FilterOptions = {
  sources: string[]; mediums: string[]; campaigns: string[]; professions: string[]; skus: string[]; gateways: string[]; currencies: string[];
};

type Filters = {
  from: string; to: string; granularity: string;
  source: string; medium: string; campaign: string; profession: string; sku: string; provider: string; currency: string;
};

/** A date as YYYY-MM-DD on the Cairo calendar, the same calendar the reports use. */
function cairoDay(offsetDays = 0): string {
  const at = new Date(Date.now() + offsetDays * 86_400_000);
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Africa/Cairo' }).format(at);
}

function initialFilters(): Filters {
  return { from: cairoDay(-29), to: cairoDay(0), granularity: 'day', source: '', medium: '', campaign: '', profession: '', sku: '', provider: '', currency: '' };
}

function toQuery(filters: Filters, extra?: Record<string, string>): string {
  const query = new URLSearchParams();
  for (const [name, value] of Object.entries({ ...filters, ...extra })) if (value) query.set(name, value);
  return query.toString();
}

function slug(text: string): string {
  return text.replace(/[^A-Za-z0-9]+/g, '_').replace(/^_+|_+$/g, '');
}

function formatCell(value: Cell): string {
  if (value === null || value === undefined) return '';
  if (typeof value === 'number') return value.toLocaleString('en-GB', { maximumFractionDigits: 2 });
  return value;
}

const optionList = (values: string[], any: string) => [{ value: '', label: any }, ...values.map((v) => ({ value: v, label: v }))];

export default function MarketingAnalyticsView() {
  const [catalogue, setCatalogue] = useState<Catalogue | null>(null);
  const [options, setOptions] = useState<FilterOptions | null>(null);
  const [draft, setDraft] = useState<Filters>(initialFilters);
  const [applied, setApplied] = useState<Filters>(initialFilters);
  const [activeKey, setActiveKey] = useState('overview');
  const [report, setReport] = useState<ReportResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  // An owner at the internal level can preview, and export, exactly what the advertising agency receives.
  const [asAgency, setAsAgency] = useState(false);
  const levelExtra: Record<string, string> = asAgency ? { level: 'agency' } : {};

  useEffect(() => {
    apiClient.get<Catalogue>(`${BASE}/catalogue`).then(setCatalogue).catch((err: any) => setError(err?.userMessage ?? err?.message ?? 'Could not load the report list.'));
    apiClient.get<FilterOptions>(`${BASE}/filters`).then(setOptions).catch(() => setOptions(null));
  }, []);

  const loadReport = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setReport(await apiClient.get<ReportResponse>(`${BASE}/reports/${activeKey}?${toQuery(applied, asAgency ? { level: 'agency' } : undefined)}`));
    } catch (err: any) {
      setReport(null);
      setError(err?.userMessage ?? err?.message ?? 'Could not load this report.');
    } finally {
      setLoading(false);
    }
  }, [activeKey, applied, asAgency]);

  useEffect(() => { void loadReport(); }, [loadReport]);

  async function download(path: string, fileName: string) {
    setBusy(path);
    try {
      const blob = await fetchAuthorizedBlob(path);
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = fileName;
      document.body.appendChild(link);
      link.click();
      link.remove();
      URL.revokeObjectURL(url);
    } catch (err: any) {
      toast.error(err?.message ?? 'The download failed.');
    } finally {
      setBusy(null);
    }
  }

  const info = report?.info ?? catalogue?.reports.find((r) => r.key === activeKey) ?? null;
  const exportName = useMemo(
    () => (ext: string) => `OET_${info?.number ?? 'report'}_${slug(info?.title ?? 'report')}_${applied.from}_${applied.to}.${ext}`,
    [info, applied.from, applied.to],
  );
  const canExport = catalogue?.canExport ?? false;
  const levelLabel = catalogue?.level === 'internal' && !asAgency ? 'Internal level: order-level records included' : 'Agency level: aggregated figures only';

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-admin-fg-muted">
          {levelLabel}. Dates are Cairo days. GBP and EGP are never added together.
        </p>
        {canExport ? (
          <Button
            variant="secondary"
            disabled={busy !== null}
            startIcon={<FileArchive className="h-4 w-4" />}
            onClick={() => download(`${BASE}/export-all?${toQuery(applied, levelExtra)}`, `OET_Marketing_${asAgency ? 'agency' : (catalogue?.level ?? 'agency')}_pack_${applied.from}_${applied.to}.zip`)}
          >
            {busy?.includes('/export-all') ? 'Preparing…' : asAgency ? 'Export agency pack (ZIP)' : 'Export all reports (ZIP)'}
          </Button>
        ) : null}
      </div>

      <Card>
        <CardContent className="space-y-4 pt-6">
          <div className="grid grid-cols-1 gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <Input label="From" type="date" value={draft.from} onChange={(e) => setDraft({ ...draft, from: e.target.value })} />
            <Input label="To" type="date" value={draft.to} onChange={(e) => setDraft({ ...draft, to: e.target.value })} />
            <NativeSelect
              label="Group trends by"
              value={draft.granularity}
              onChange={(e) => setDraft({ ...draft, granularity: e.target.value })}
              options={[{ value: 'day', label: 'Day' }, { value: 'week', label: 'Week' }, { value: 'month', label: 'Month' }]}
            />
            <NativeSelect label="Source" value={draft.source} onChange={(e) => setDraft({ ...draft, source: e.target.value })} options={optionList(['(unknown)', ...(options?.sources ?? [])], 'All sources')} />
            <NativeSelect label="Medium" value={draft.medium} onChange={(e) => setDraft({ ...draft, medium: e.target.value })} options={optionList(['(unknown)', ...(options?.mediums ?? [])], 'All mediums')} />
            <NativeSelect label="Campaign" value={draft.campaign} onChange={(e) => setDraft({ ...draft, campaign: e.target.value })} options={optionList(['(unknown)', ...(options?.campaigns ?? [])], 'All campaigns')} />
            <NativeSelect label="Profession" value={draft.profession} onChange={(e) => setDraft({ ...draft, profession: e.target.value })} options={optionList(options?.professions ?? [], 'All professions')} />
            <NativeSelect label="Course / package code" value={draft.sku} onChange={(e) => setDraft({ ...draft, sku: e.target.value })} options={optionList(options?.skus ?? [], 'All courses')} />
            <NativeSelect label="Payment provider" value={draft.provider} onChange={(e) => setDraft({ ...draft, provider: e.target.value })} options={optionList(options?.gateways ?? [], 'All providers')} />
            {catalogue?.level === 'internal' ? (
              <NativeSelect
                label="View and export as"
                value={asAgency ? 'agency' : 'internal'}
                onChange={(e) => { setAsAgency(e.target.value === 'agency'); if (e.target.value === 'agency' && activeKey === 'orders_ledger') setActiveKey('overview'); }}
                options={[{ value: 'internal', label: 'Internal (order-level records)' }, { value: 'agency', label: 'Agency pack (aggregated only)' }]}
              />
            ) : null}
            <NativeSelect label="Currency" value={draft.currency} onChange={(e) => setDraft({ ...draft, currency: e.target.value })} options={optionList(options?.currencies ?? [], 'All currencies')} />
          </div>
          <div className="flex flex-wrap gap-2">
            <Button startIcon={<RefreshCw className="h-4 w-4" />} onClick={() => setApplied(draft)}>Apply filters</Button>
            <Button variant="ghost" onClick={() => { const fresh = initialFilters(); setDraft(fresh); setApplied(fresh); }}>Reset</Button>
          </div>
        </CardContent>
      </Card>

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      <div className="grid grid-cols-1 gap-4 lg:grid-cols-[16rem_1fr]">
        <nav aria-label="Reports" className="space-y-1">
          {(catalogue?.reports ?? []).filter((r) => !(asAgency && r.internalOnly)).map((r) => (
            <button
              key={r.key}
              type="button"
              onClick={() => setActiveKey(r.key)}
              aria-current={r.key === activeKey ? 'page' : undefined}
              className={`w-full rounded-lg px-3 py-2 text-left text-sm transition-colors ${r.key === activeKey ? 'bg-[var(--admin-primary-tint)] font-medium text-[var(--admin-primary)]' : 'text-admin-fg-default hover:bg-admin-bg-subtle'}`}
            >
              <span className="mr-2 tabular-nums text-admin-fg-muted">{r.number}</span>{r.title}
            </button>
          ))}
        </nav>

        <Card>
          <CardContent className="space-y-4 pt-6">
            {info ? (
              <div className="flex flex-wrap items-start justify-between gap-3">
                <div className="max-w-2xl space-y-1">
                  <h2 className="text-lg font-semibold">{info.number} {info.title}</h2>
                  <p className="text-sm text-admin-fg-muted">{info.description}</p>
                  <p className="text-xs text-admin-fg-muted">Date basis: {info.dateBasis}</p>
                </div>
                {canExport ? (
                  <div className="flex flex-wrap gap-2">
                    {(['csv', 'xlsx', 'pdf'] as const).map((format) => {
                      const path = `${BASE}/export/${info.key}?${toQuery(applied, { format, ...levelExtra })}`;
                      return (
                        <Button
                          key={format}
                          variant="secondary"
                          size="sm"
                          disabled={busy !== null}
                          startIcon={<Download className="h-4 w-4" />}
                          onClick={() => download(path, exportName(format))}
                        >
                          {busy === path ? 'Preparing…' : format === 'xlsx' ? 'Excel' : format.toUpperCase()}
                        </Button>
                      );
                    })}
                  </div>
                ) : null}
              </div>
            ) : null}

            {loading ? <p className="text-sm text-admin-fg-muted">Loading…</p> : null}

            {report && !loading ? (
              <>
                {report.status ? <InlineAlert variant="warning">{report.status}</InlineAlert> : null}
                {report.notes.map((note) => <p key={note} className="text-xs text-admin-fg-muted">{note}</p>)}
                <div className="overflow-x-auto rounded-lg border border-[var(--admin-border)]">
                  <table className="min-w-full text-sm">
                    <thead className="bg-admin-bg-subtle text-left text-xs uppercase tracking-wide text-admin-fg-muted">
                      <tr>{report.headers.map((h) => <th key={h} className="whitespace-nowrap px-3 py-2 font-medium">{h.replace(/_/g, ' ')}</th>)}</tr>
                    </thead>
                    <tbody>
                      {report.rows.map((row, i) => (
                        <tr key={i} className="border-t border-[var(--admin-border)]">
                          {row.map((cell, j) => {
                            const text = formatCell(cell);
                            const missing = typeof cell === 'string' && cell.startsWith('N/A');
                            return (
                              <td key={j} className={`px-3 py-2 align-top ${typeof cell === 'number' ? 'text-right tabular-nums' : ''} ${missing ? 'text-admin-fg-muted' : ''}`}>{text}</td>
                            );
                          })}
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
                <p className="text-xs text-admin-fg-muted">
                  Generated {new Date(report.generatedAt).toLocaleString('en-GB', { timeZone: 'Africa/Cairo' })} (Cairo). {report.meta.find((m) => m.key === 'freshness')?.value}
                </p>
              </>
            ) : null}
          </CardContent>
        </Card>
      </div>
    </div>
  );
}
