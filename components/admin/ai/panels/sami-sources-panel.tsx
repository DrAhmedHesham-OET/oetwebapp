'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  BookOpen,
  CalendarRange,
  History,
  Library,
  Search,
  ShieldCheck,
  X,
} from 'lucide-react';

import { KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Badge, type BadgeTone } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { DataTable, type Column } from '@/components/ui/data-table';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import {
  fetchCompanionKnowledgeAssets,
  fetchCompanionSourceHistory,
  type CompanionSourceAsset,
  type CompanionSourceHistoryResponse,
  type CompanionSourceVersion,
} from '@/lib/api/companion-knowledge-sources';

type PageStatus = 'loading' | 'success' | 'error';
type HistoryStatus = 'idle' | 'loading' | 'success' | 'error';
type SourceFilter = 'all' | 'live' | 'pending' | 'retired' | 'superseded' | 'override';

const FILTERS: { key: SourceFilter; label: string }[] = [
  { key: 'all', label: 'All' },
  { key: 'live', label: 'Live now' },
  { key: 'pending', label: 'Pending' },
  { key: 'retired', label: 'Retired' },
  { key: 'superseded', label: 'Superseded' },
  { key: 'override', label: 'Overrides' },
];

const STATE_TONES: Record<string, BadgeTone> = {
  Approved: 'success',
  PendingApproval: 'warning',
  Retired: 'default',
  Superseded: 'secondary',
  Draft: 'default',
};

const AUTHORITY_TONES: Record<string, BadgeTone> = {
  AdminOverride: 'warning',
  OfficialCurrentFact: 'info',
  DrHeshamApprovedMethod: 'primary',
  ProfessionApprovedMethod: 'primary',
  CourseMaterial: 'secondary',
  PlatformSupport: 'default',
  CandidateEvidence: 'default',
};

function matchesFilter(row: CompanionSourceAsset, filter: SourceFilter): boolean {
  switch (filter) {
    case 'live': return row.effectiveNow;
    case 'pending': return row.state === 'PendingApproval';
    case 'retired': return row.state === 'Retired';
    case 'superseded': return row.superseded;
    case 'override': return row.authority === 'AdminOverride';
    default: return true;
  }
}

function fmtDate(value: string | null): string {
  return value ? new Date(value).toLocaleString() : 'Not recorded';
}

/** Open-ended windows read as "until superseded or retired" — that is what they mean. */
function windowLabel(from: string | null, to: string | null): string {
  const start = from ? new Date(from).toLocaleDateString() : 'any time';
  const end = to ? new Date(to).toLocaleDateString() : 'open-ended';
  return `${start} → ${end}`;
}

export default function CompanionSourcesPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [status, setStatus] = useState<PageStatus>('loading');
  const [rows, setRows] = useState<CompanionSourceAsset[]>([]);
  const [notIngested, setNotIngested] = useState<{ asset: string; reason: string }[]>([]);
  const [filter, setFilter] = useState<SourceFilter>('all');
  const [query, setQuery] = useState('');

  // ── F-028 override history drill-down ───────────────────────────────────
  const [historyKey, setHistoryKey] = useState<string | null>(null);
  const [history, setHistory] = useState<CompanionSourceHistoryResponse | null>(null);
  const [historyStatus, setHistoryStatus] = useState<HistoryStatus>('idle');
  const [historyError, setHistoryError] = useState<string | null>(null);

  const loadAssets = useCallback(async () => {
    try {
      setStatus('loading');
      const data = await fetchCompanionKnowledgeAssets();
      setRows(data.ingested);
      setNotIngested(data.notIngested);
      setStatus('success');
    } catch {
      setStatus('error');
    }
  }, []);

  useEffect(() => {
    if (isAuthenticated && role === 'admin') {
      // eslint-disable-next-line react-hooks/set-state-in-effect
      loadAssets();
    }
  }, [isAuthenticated, role, loadAssets]);

  const openHistory = useCallback(async (sourceKey: string) => {
    setHistoryKey(sourceKey);
    setHistory(null);
    setHistoryError(null);
    setHistoryStatus('loading');
    try {
      setHistory(await fetchCompanionSourceHistory(sourceKey));
      setHistoryStatus('success');
    } catch (err) {
      setHistoryStatus('error');
      setHistoryError(err instanceof Error ? err.message : 'Could not read that history.');
    }
  }, []);

  const closeHistory = useCallback(() => {
    setHistoryKey(null);
    setHistory(null);
    setHistoryStatus('idle');
    setHistoryError(null);
  }, []);

  const visible = useMemo(() => {
    const q = query.trim().toLowerCase();
    return rows.filter(
      (row) =>
        matchesFilter(row, filter) &&
        (q === '' ||
          row.sourceKey.toLowerCase().includes(q) ||
          row.title.toLowerCase().includes(q)),
    );
  }, [rows, filter, query]);

  const counts = useMemo(
    () => ({
      total: rows.length,
      live: rows.filter((r) => r.effectiveNow).length,
      pending: rows.filter((r) => r.state === 'PendingApproval').length,
      overrides: rows.filter((r) => r.authority === 'AdminOverride').length,
    }),
    [rows],
  );

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'Learning Companion', href: '/admin/ai/sami?view=sources' },
    { label: 'Knowledge Sources' },
  ];

  const columns: Column<CompanionSourceAsset>[] = [
    {
      key: 'title',
      header: 'Source',
      render: (row) => (
        <div className="min-w-0">
          <p className="truncate text-sm font-medium text-admin-fg-strong">{row.title}</p>
          <p className="truncate font-mono text-xs text-admin-fg-muted">{row.sourceKey} · {row.version}</p>
        </div>
      ),
    },
    {
      key: 'authority',
      header: 'Authority',
      render: (row) => (
        <Badge
          variant={AUTHORITY_TONES[row.authority] ?? 'default'}
          intensity="tinted"
          size="sm"
        >
          {row.authority}
        </Badge>
      ),
    },
    {
      key: 'state',
      header: 'State',
      render: (row) => (
        <div className="flex flex-wrap items-center gap-1">
          <Badge variant={STATE_TONES[row.state] ?? 'default'} intensity="tinted" size="sm">
            {row.state}
          </Badge>
          {row.effectiveNow ? (
            <Badge variant="success" intensity="tinted" size="sm">
              live
            </Badge>
          ) : null}
        </div>
      ),
    },
    {
      key: 'effectiveWindow',
      header: 'Effective window',
      hideOnMobile: true,
      render: (row) => (
        <div className="text-xs text-admin-fg-muted">
          <p>{windowLabel(row.effectiveFrom, row.effectiveTo)}</p>
          <p>
            Approved: {row.approvedAt ? fmtDate(row.approvedAt) : 'not recorded'}
            {row.approvedByUserId ? ` · ${row.approvedByUserId}` : ''}
          </p>
        </div>
      ),
    },
    {
      key: 'actions',
      header: 'History',
      render: (row) => (
        <Button
          variant="ghost"
          size="sm"
          className="h-7 px-2 text-xs"
          onClick={() => void openHistory(row.sourceKey)}
        >
          <History className="mr-1 h-3.5 w-3.5" aria-hidden="true" />
          View
        </Button>
      ),
    },
  ];

  const versionColumns: Column<CompanionSourceVersion>[] = [
    {
      key: 'version',
      header: 'Version',
      render: (row) => (
        <div className="min-w-0">
          <p className="font-mono text-sm font-medium text-admin-fg-strong">{row.version}</p>
          <p className="text-xs text-admin-fg-muted">created {fmtDate(row.createdAt)}</p>
        </div>
      ),
    },
    {
      key: 'state',
      header: 'State',
      render: (row) => (
        <div className="flex flex-wrap items-center gap-1">
          <Badge variant={STATE_TONES[row.state] ?? 'default'} intensity="tinted" size="sm">
            {row.state}
          </Badge>
          {row.effectiveNow ? (
            <Badge variant="success" intensity="tinted" size="sm">
              live
            </Badge>
          ) : null}
        </div>
      ),
    },
    {
      key: 'effectiveWindow',
      header: 'Effective window',
      render: (row) => (
        <span className="text-xs text-admin-fg-muted">
          {windowLabel(row.effectiveFrom, row.effectiveTo)}
        </span>
      ),
    },
    {
      key: 'approvalReason',
      header: 'Approval / retirement reason',
      render: (row) => (
        <div className="min-w-0 max-w-md text-xs">
          {row.approvalReason ? (
            <p className="text-admin-fg-strong">
              <span className="text-admin-fg-muted">Approved:</span> {row.approvalReason}
              {row.approvedAt ? ` (${fmtDate(row.approvedAt)}${row.approvedByUserId ? ` · ${row.approvedByUserId}` : ''})` : ''}
            </p>
          ) : null}
          {row.retirementReason ? (
            <p className="text-admin-fg-strong">
              <span className="text-admin-fg-muted">Retired:</span> {row.retirementReason}
            </p>
          ) : null}
          {!row.approvalReason && !row.retirementReason ? (
            <p className="text-admin-fg-muted">No reason recorded on the row.</p>
          ) : null}
          {row.verifiedByUserId ? (
            <p className="text-admin-fg-muted">Verified by {row.verifiedByUserId} · {fmtDate(row.verifiedAt)}</p>
          ) : null}
        </div>
      ),
    },
    {
      key: 'supersededBy',
      header: 'Superseded by',
      hideOnMobile: true,
      render: (row) =>
        row.supersededBy ? (
          <span className="font-mono text-xs text-admin-fg-muted">{row.supersededBy}</span>
        ) : (
          <span className="text-xs text-admin-fg-muted">None</span>
        ),
    },
    {
      key: 'updated',
      header: 'Last change',
      hideOnMobile: true,
      render: (row) => <span className="text-xs text-admin-fg-muted">{fmtDate(row.updatedAt)}</span>,
    },
  ];

  if (!isAuthenticated || role !== 'admin') {
    return (
      <AdminTableLayout title="Companion Knowledge Sources" eyebrow="Learning Companion" breadcrumbs={breadcrumbs}>
        <EmptyState
          title="Admin access required"
          description="Sign in as an admin."
          illustration={<ShieldCheck className="h-8 w-8" />}
        />
      </AdminTableLayout>
    );
  }

  return (
    <AdminTableLayout
      title="Companion Knowledge Sources"
      description="Ingested knowledge sources, their effective windows and override history."
      eyebrow="Learning Companion"
      breadcrumbs={breadcrumbs}
      banner={
        <div className="space-y-4">
          <KpiStrip>
            <KpiTile label="Sources" value={counts.total} icon={<Library className="h-4 w-4" />} loading={status === 'loading'} />
            <KpiTile label="Live now" value={counts.live} tone="success" loading={status === 'loading'} />
            <KpiTile
              label="Pending"
              value={counts.pending}
              tone={counts.pending > 0 ? 'warning' : 'default'}
              loading={status === 'loading'}
            />
            <KpiTile label="Overrides" value={counts.overrides} tone="info" loading={status === 'loading'} />
          </KpiStrip>
          <div className="rounded-admin border border-admin-border bg-admin-bg-surface p-4">
            <div className="flex flex-col gap-2 sm:flex-row sm:items-center">
              <div className="flex flex-wrap items-center gap-1" role="group" aria-label="Filter sources">
                {FILTERS.map((f) => (
                  <Button
                    key={f.key}
                    variant={filter === f.key ? 'primary' : 'outline'}
                    size="sm"
                    className="h-7 px-2.5 text-xs"
                    aria-pressed={filter === f.key}
                    onClick={() => setFilter(f.key)}
                  >
                    {f.label}
                  </Button>
                ))}
                <InfoTip label="Which sources answer learners">
                  Only approved, non-superseded sources inside their effective window answer a learner.
                </InfoTip>
              </div>
              <label className="sm:ml-auto sm:w-64">
                <span className="sr-only">Search sources</span>
                <span className="relative block">
                  <Search className="pointer-events-none absolute left-2.5 top-1/2 h-3.5 w-3.5 -translate-y-1/2 text-admin-fg-muted" aria-hidden="true" />
                  <input
                    type="text"
                    value={query}
                    onChange={(e) => setQuery(e.target.value)}
                    placeholder="Filter by key or title"
                    className="w-full rounded-admin border border-admin-border bg-admin-bg-surface py-1.5 pl-8 pr-3 text-sm text-admin-fg-strong"
                  />
                </span>
              </label>
            </div>
          </div>
        </div>
      }
    >
      <AsyncStateWrapper status={status} onRetry={loadAssets}>
        <DataTable
          columns={columns}
          data={visible}
          keyExtractor={(row) => `${row.sourceKey}@${row.version}`}
          emptyMessage={
            rows.length === 0
              ? 'No knowledge sources are registered yet. Run the corpus reindex first.'
              : 'No source matches this filter.'
          }
          aria-label="Companion knowledge sources"
        />
      </AsyncStateWrapper>

      {/* ── F-028 — effective-dated override audit view ────────────────────
          The row on a source remembers only the LAST act. Reading it alone
          would show one reason and imply it was the only one, so this view
          joins the version rows (current projection, with effective windows)
          to the audit events (the complete who/what/when trail). */}
      {historyKey ? (
        <div className="mt-6 rounded-admin border border-admin-border bg-admin-bg-surface p-4">
          <div className="flex flex-wrap items-start justify-between gap-2">
            <h2 className="text-sm font-bold text-admin-fg-strong">
              <CalendarRange className="mr-2 inline-block h-4 w-4 text-admin-fg-muted" />
              Override history: <span className="font-mono">{historyKey}</span>
            </h2>
            <Button variant="ghost" size="sm" className="h-7 px-2 text-xs" onClick={closeHistory}>
              <X className="mr-1 h-3.5 w-3.5" aria-hidden="true" />
              Close
            </Button>
          </div>

          {historyStatus === 'loading' ? (
            <p className="mt-3 text-sm text-admin-fg-muted">Reading the audit trail…</p>
          ) : null}

          {historyStatus === 'error' ? (
            <p className="mt-3 text-sm text-danger-strong" role="alert">
              {historyError}
            </p>
          ) : null}

          {history && historyStatus === 'success' ? (
            <>
              <p className="mt-2 text-xs text-admin-fg-muted">{history.note}</p>

              <h3 className="mt-4 text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">
                Versions (oldest first)
              </h3>
              <div className="mt-2">
                <DataTable
                  columns={versionColumns}
                  data={history.versions}
                  keyExtractor={(row) => row.id}
                  emptyMessage="No version rows for this source."
                  aria-label="Source version timeline"
                />
              </div>

              <h3 className="mt-6 text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">
                Governance acts (newest first)
              </h3>
              {history.events.length === 0 ? (
                <p className="mt-2 text-sm text-admin-fg-muted">
                  No governance acts yet.
                </p>
              ) : (
                <ul className="mt-2 divide-y divide-admin-border">
                  {history.events.map((event) => (
                    <li key={`${event.occurredAt}-${event.action}-${event.actorId}`} className="py-2">
                      <div className="flex flex-wrap items-center gap-2">
                        <Badge
                          variant={event.action.includes('Retire') ? 'warning' : 'success'}
                          intensity="tinted"
                          size="sm"
                        >
                          {event.action.replace('CompanionKnowledge', '')}
                        </Badge>
                        <span className="text-xs text-admin-fg-muted">{fmtDate(event.occurredAt)}</span>
                        <span className="text-xs text-admin-fg-strong">
                          {event.actorName} <span className="text-admin-fg-muted">({event.actorId})</span>
                        </span>
                      </div>
                      {event.details ? (
                        <p className="mt-1 font-mono text-xs text-admin-fg-muted">{event.details}</p>
                      ) : null}
                    </li>
                  ))}
                </ul>
              )}
            </>
          ) : null}
        </div>
      ) : null}

      {/* Deliberate exclusions — part of the asset register, and the more useful
          half: the register can only be checked against the Manifest if the
          absent material is listed with its reason. */}
      {notIngested.length > 0 ? (
        <details className="mt-6 rounded-admin border border-admin-border bg-admin-bg-surface p-4">
          <summary className="cursor-pointer text-sm font-bold text-admin-fg-strong">
            <BookOpen className="mr-2 inline-block h-4 w-4 text-admin-fg-muted" />
            Not ingested ({notIngested.length})
          </summary>
          <dl className="mt-3 space-y-2">
            {notIngested.map((entry) => (
              <div key={entry.asset}>
                <dt className="text-xs font-semibold text-admin-fg-strong">{entry.asset}</dt>
                <dd className="text-xs text-admin-fg-muted">{entry.reason}</dd>
              </div>
            ))}
          </dl>
        </details>
      ) : null}
    </AdminTableLayout>
  );
}
