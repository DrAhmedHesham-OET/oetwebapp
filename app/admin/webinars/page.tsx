'use client';

import { Suspense, useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import type { ColumnDef } from '@tanstack/react-table';
import { Download, Plus, Presentation, RefreshCw } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { DataTable } from '@/components/admin/ui/data-table';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { PageHeader } from '@/components/admin/ui/page-header';
import {
  PHASE_LABEL,
  WEBINARS_PATH,
  errorMessage,
  formatDuration,
  labelOf,
  percent,
  SYNC_LABEL,
} from '@/components/admin/webinars/shared';
import { FunnelBars } from '@/components/admin/webinars/webinar-report-panel';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  adminWebinars,
  type WebinarListItem,
  type WebinarOverview,
  type WebinarReportFilter,
  type WebinarReportsSummary,
} from '@/lib/api/webinars';

const TABS = [
  { id: 'upcoming', label: 'Upcoming / Scheduled' },
  { id: 'live', label: 'Live' },
  { id: 'draft', label: 'Draft' },
  { id: 'completed', label: 'Past / Completed' },
  { id: 'cancelled', label: 'Cancelled' },
  { id: 'archived', label: 'Archived' },
  { id: 'all', label: 'All (not archived)' },
] as const;

function OverviewTab() {
  const [data, setData] = useState<WebinarOverview | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    adminWebinars.overview().then(setData).catch((err) => setError(errorMessage(err, 'The overview could not be loaded.')));
  }, []);

  if (error) return <InlineAlert variant="error">{error}</InlineAlert>;
  if (!data) return <p className="text-sm text-admin-fg-muted">Loading…</p>;
  const issues = data.emailFailures + data.emailUnconfirmed + data.zoomFailures + data.attendanceSyncProblems;
  return (
    <div className="space-y-5">
      {!data.readiness.zoomReady ? (
        <InlineAlert variant="warning" title="Zoom is not connected">
          {data.readiness.zoomMessage} Webinars can still use a manual Zoom link, but personal links and verified attendance need the Zoom connection
          (Admin &gt; Settings &gt; Zoom: Server-to-Server OAuth account id, client id and secret).
        </InlineAlert>
      ) : data.readiness.zoomSandbox ? (
        <InlineAlert variant="warning" title="Zoom sandbox mode">{data.readiness.zoomMessage}</InlineAlert>
      ) : null}
      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile label="Total webinars" value={data.totalWebinars} hint={`${data.drafts} draft · ${data.archived} archived`} />
        <KpiTile label="Upcoming + live" value={data.upcoming + data.live} tone="info" hint={`${data.registrationsUpcoming} registered`} />
        <KpiTile label="Attended (completed events)" value={data.attendedCompleted} tone="success" hint={`of ${data.registeredCompleted} registered`} />
        <KpiTile label="Delivery / sync issues" value={issues} tone={issues > 0 ? 'danger' : 'default'}
          hint={`${data.emailFailures} email failed · ${data.emailUnconfirmed} unconfirmed · ${data.zoomFailures} Zoom · ${data.attendanceSyncProblems} sync`} />
      </div>
      <section className="space-y-2">
        <h2 className="text-sm font-semibold text-admin-fg-default">Next events</h2>
        {data.nextEvents.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">Nothing scheduled. Use New webinar to create one.</p>
        ) : (
          <ul className="divide-y divide-admin-border rounded-lg border border-admin-border">
            {data.nextEvents.map((item) => (
              <li key={item.id} className="flex flex-wrap items-center justify-between gap-2 p-3">
                <div className="min-w-0">
                  <Link href={`${WEBINARS_PATH}/${encodeURIComponent(item.id)}`} className="font-semibold text-admin-fg-default hover:underline">{item.title}</Link>
                  <p className="text-xs text-admin-fg-muted">{item.localStartText}</p>
                </div>
                <div className="flex items-center gap-2 text-xs text-admin-fg-muted">
                  <Badge variant={labelOf(PHASE_LABEL, item.phase).tone} size="sm">{labelOf(PHASE_LABEL, item.phase).label}</Badge>
                  <span>{item.counts.registered} registered{item.capacity ? ` / ${item.capacity}` : ''}</span>
                  {item.counts.emailFailed + item.counts.zoomFailed > 0 ? (
                    <Badge variant="danger" size="sm">{item.counts.emailFailed + item.counts.zoomFailed} issues</Badge>
                  ) : null}
                </div>
              </li>
            ))}
          </ul>
        )}
      </section>
    </div>
  );
}

function EventsTab() {
  const [tab, setTab] = useState<string>('upcoming');
  const [search, setSearch] = useState('');
  const [items, setItems] = useState<WebinarListItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setItems(await adminWebinars.list(tab, search.trim() || undefined));
    } catch (err) {
      setError(errorMessage(err, 'The webinars could not be loaded.'));
    } finally {
      setLoading(false);
    }
  }, [tab, search]);

  useEffect(() => {
    void load();
    // Search is applied on Enter / Refresh, not per keystroke.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [tab]);

  const columns = useMemo<ColumnDef<WebinarListItem>[]>(() => [
    {
      id: 'title',
      header: 'Webinar',
      accessorFn: (row) => `${row.title} ${row.slug}`,
      cell: ({ row }) => (
        <div className="min-w-0 max-w-[24rem]">
          <Link href={`${WEBINARS_PATH}/${encodeURIComponent(row.original.id)}`} className="font-semibold text-admin-fg-default hover:underline">
            {row.original.title}
          </Link>
          <p className="truncate text-xs text-admin-fg-muted">/webinars/{row.original.slug}{row.original.visibility === 'unlisted' ? ' · unlisted' : ''}{row.original.isFeatured ? ' · featured' : ''}</p>
        </div>
      ),
    },
    {
      id: 'when',
      header: 'Starts (event time zone)',
      accessorFn: (row) => row.startsAt,
      cell: ({ row }) => <span className="whitespace-nowrap text-xs">{row.original.localStartText}</span>,
    },
    {
      id: 'phase',
      header: 'Status',
      accessorFn: (row) => row.phase,
      cell: ({ row }) => <Badge variant={labelOf(PHASE_LABEL, row.original.phase).tone} size="sm">{labelOf(PHASE_LABEL, row.original.phase).label}</Badge>,
    },
    {
      id: 'registered',
      header: 'Registered',
      accessorFn: (row) => row.counts.registered,
      cell: ({ row }) => <span className="tabular-nums text-sm">{row.original.counts.registered}{row.original.capacity ? ` / ${row.original.capacity}` : ''}</span>,
    },
    {
      id: 'attendance',
      header: 'Attended / no-show / unverified',
      accessorFn: (row) => row.counts.attended,
      cell: ({ row }) => (
        <span className="tabular-nums text-sm">{row.original.counts.attended} / {row.original.counts.notAttended} / {row.original.counts.unverified}</span>
      ),
    },
    {
      id: 'issues',
      header: 'Issues',
      accessorFn: (row) => row.counts.emailFailed + row.counts.zoomFailed,
      cell: ({ row }) => {
        const issues = row.original.counts.emailFailed + row.original.counts.zoomFailed;
        return issues > 0 ? <Badge variant="danger" size="sm">{issues}</Badge> : <span className="text-xs text-admin-fg-muted">None</span>;
      },
    },
    {
      id: 'zoom',
      header: 'Zoom',
      accessorFn: (row) => row.zoomMode,
      cell: ({ row }) => (
        <span className="text-xs text-admin-fg-muted">
          {row.original.zoomMode === 'api' ? 'API (personal links)' : row.original.zoomMode === 'manual' ? 'Manual link' : 'Not linked'}
          {row.original.phase === 'completed' ? ` · ${labelOf(SYNC_LABEL, row.original.attendanceSyncStatus).label}` : ''}
        </span>
      ),
    },
  ], []);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center gap-2" role="group" aria-label="Filter by status">
        {TABS.map((item) => (
          <Button key={item.id} type="button" size="sm" variant={tab === item.id ? 'primary' : 'secondary'} aria-pressed={tab === item.id} onClick={() => setTab(item.id)}>
            {item.label}
          </Button>
        ))}
      </div>
      <form className="flex flex-wrap items-end gap-2" onSubmit={(e) => { e.preventDefault(); void load(); }}>
        <Input label="Search title, address or presenter" value={search} onChange={(e) => setSearch(e.target.value)} wrapperClassName="min-w-[16rem]" />
        <Button type="submit" size="sm" variant="ghost" startIcon={<RefreshCw className="h-3.5 w-3.5" />} loading={loading} loadingText="Loading...">Search / refresh</Button>
      </form>
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      <DataTable columns={columns} data={items} loading={loading} emptyMessage="No webinars in this view." searchPlaceholder="Filter this list..." />
    </div>
  );
}

function ReportsTab({ canExport }: { canExport: boolean }) {
  const [filter, setFilter] = useState<WebinarReportFilter>({});
  const [data, setData] = useState<WebinarReportsSummary | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [exporting, setExporting] = useState(false);

  const load = useCallback(async (value: WebinarReportFilter) => {
    setLoading(true);
    setError(null);
    try {
      setData(await adminWebinars.reports(value));
    } catch (err) {
      setError(errorMessage(err, 'The report could not be loaded.'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load({});
  }, [load]);

  const set = (key: keyof WebinarReportFilter, value: string) => setFilter((current) => ({ ...current, [key]: value || undefined }));
  const dayStart = (value?: string) => (value ? `${value}T00:00:00Z` : undefined);
  const dayEnd = (value?: string) => (value ? `${value}T23:59:59Z` : undefined);
  const effective: WebinarReportFilter = { ...filter, from: dayStart(filter.from), to: dayEnd(filter.to) };

  async function exportCsv() {
    setExporting(true);
    try {
      await adminWebinars.exportCsv(effective, `webinar-registrants-${new Date().toISOString().slice(0, 10)}.csv`);
    } catch (err) {
      toast.error(errorMessage(err, 'The export failed.'), { id: 'webinar-export' });
    } finally {
      setExporting(false);
    }
  }

  return (
    <div className="space-y-5">
      <form className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4" onSubmit={(e) => { e.preventDefault(); void load(effective); }}>
        <Input type="date" label="Webinars from (UTC date)" value={filter.from ?? ''} onChange={(e) => set('from', e.target.value)} />
        <Input type="date" label="Webinars to (UTC date)" value={filter.to ?? ''} onChange={(e) => set('to', e.target.value)} />
        <NativeSelect label="Event status" value={filter.eventStatus ?? ''} onChange={(e) => set('eventStatus', e.target.value)}
          options={[{ value: '', label: 'Any' }, ...['upcoming', 'live', 'completed', 'cancelled', 'archived'].map((v) => ({ value: v, label: labelOf(PHASE_LABEL, v).label }))]} />
        <NativeSelect label="Attendance" value={filter.attendanceStatus ?? ''} onChange={(e) => set('attendanceStatus', e.target.value)}
          options={[{ value: '', label: 'Any' }, { value: 'attended', label: 'Attended' }, { value: 'not_attended', label: 'Not attended' }, { value: 'unverified', label: 'Unverified' }, { value: 'registered', label: 'Not synced yet' }]} />
        <NativeSelect label="Registration status" value={filter.registrationStatus ?? ''} onChange={(e) => set('registrationStatus', e.target.value)}
          options={[{ value: '', label: 'Any' }, { value: 'confirmed', label: 'Confirmed' }, { value: 'pending_approval', label: 'Pending approval' }, { value: 'provisioning', label: 'Creating Zoom link' }, { value: 'failed', label: 'Zoom failed' }, { value: 'cancelled', label: 'Cancelled' }]} />
        <Input label="Country (exact)" value={filter.country ?? ''} onChange={(e) => set('country', e.target.value)} />
        <Input label="Profession (exact)" value={filter.profession ?? ''} onChange={(e) => set('profession', e.target.value)} />
        <div className="flex items-end gap-2">
          <Button type="submit" size="sm" loading={loading}>Apply</Button>
          {canExport ? (
            <Button type="button" size="sm" variant="outline" startIcon={<Download className="h-3.5 w-3.5" />} loading={exporting} onClick={() => void exportCsv()}>
              Download CSV
            </Button>
          ) : null}
        </div>
      </form>
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {data ? (
        <>
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
            <KpiTile label="Registrations" value={data.registrations} />
            <KpiTile label="Confirmed" value={data.confirmed} tone="info" />
            <KpiTile label="Attended (verified)" value={data.attended} tone="success" />
            <KpiTile label="No-show (confirmed)" value={data.noShow} />
            <KpiTile label="Unverified" value={data.unverified} tone={data.unverified > 0 ? 'warning' : 'default'} hint={`Show-up rate ${percent(data.showUpRate)} of determinable`} />
          </div>
          <FunnelBars steps={data.funnel} />
          <div className="overflow-x-auto rounded-lg border border-admin-border">
            <table className="w-full min-w-[760px] text-sm">
              <caption className="sr-only">Event comparison</caption>
              <thead className="bg-admin-bg-subtle text-left text-xs text-admin-fg-muted">
                <tr>
                  <th className="p-2">Webinar</th><th className="p-2">Registered</th><th className="p-2">Confirmed</th><th className="p-2">Attended</th>
                  <th className="p-2">No-show</th><th className="p-2">Unverified</th><th className="p-2">Show-up rate</th><th className="p-2">Avg time in Zoom</th><th className="p-2">Email failed</th>
                </tr>
              </thead>
              <tbody>
                {data.events.map((report) => (
                  <tr key={report.webinarId} className="border-t border-admin-border">
                    <td className="p-2"><Link className="font-semibold hover:underline" href={`${WEBINARS_PATH}/${encodeURIComponent(report.webinarId)}?view=report`}>{report.title}</Link>
                      {report.attendanceTrackingLimited ? <span className="block text-xs text-admin-fg-muted">Manual link: tracking limited</span> : null}</td>
                    <td className="p-2 tabular-nums">{report.registrations}</td>
                    <td className="p-2 tabular-nums">{report.confirmed}</td>
                    <td className="p-2 tabular-nums">{report.attended}</td>
                    <td className="p-2 tabular-nums">{report.noShow}</td>
                    <td className="p-2 tabular-nums">{report.unverified}</td>
                    <td className="p-2 tabular-nums">{percent(report.showUpRate)}</td>
                    <td className="p-2 tabular-nums">{formatDuration(report.averageDurationSeconds)}</td>
                    <td className="p-2 tabular-nums">{report.emailFailed}</td>
                  </tr>
                ))}
                {data.events.length === 0 ? <tr><td className="p-3 text-admin-fg-muted" colSpan={9}>No webinars match these filters.</td></tr> : null}
              </tbody>
            </table>
          </div>
          <p className="text-xs text-admin-fg-muted">
            Counts are unique registrants. Show-up rate = verified attendees ÷ confirmed registrants whose attendance is determinable (attended + confirmed no-show);
            Unverified registrants are shown separately and never counted as absent.
          </p>
        </>
      ) : null}
    </div>
  );
}

/** Admin Panel > Webinars: overview, every event by status, and cross-event reporting. */
export default function AdminWebinarsPage() {
  const { user } = useAuth();
  const router = useRouter();
  const [creating, setCreating] = useState(false);
  const canManage = hasPermission(user?.adminPermissions, AdminPermission.WebinarsManage);
  const canPeople = hasPermission(user?.adminPermissions, AdminPermission.WebinarsRegistrants);

  if (!user) return null;
  if (!canManage && !canPeople) {
    return (
      <AdminPageShell>
        <EmptyState variant="error" size="md" title="Webinars need a webinar permission"
          description="Ask a system administrator to give your account webinars:manage (events) and/or webinars:registrants (registrant data), or the Webinar Manager role." />
      </AdminPageShell>
    );
  }

  async function create() {
    setCreating(true);
    try {
      const created = await adminWebinars.create('New webinar');
      router.push(`${WEBINARS_PATH}/${encodeURIComponent(created.id)}`);
    } catch (err) {
      toast.error(errorMessage(err, 'The webinar could not be created.'), { id: 'webinar-create' });
      setCreating(false);
    }
  }

  const tabs: HubTab[] = [
    { id: 'overview', label: 'Overview', render: () => <OverviewTab /> },
    { id: 'events', label: 'Webinars', render: () => <EventsTab /> },
    { id: 'reports', label: 'Reports', render: () => <ReportsTab canExport={canPeople} /> },
  ];

  return (
    <AdminPageShell>
      <PageHeader
        eyebrow="Events"
        title="Webinars"
        description="Create and publish webinars, connect Zoom, control the invitation email, see who registered and who actually attended, and export the roster."
        icon={<Presentation aria-hidden className="h-5 w-5" />}
        breadcrumbs={[{ label: 'Admin', href: '/admin' }, { label: 'Webinars' }]}
        actions={canManage ? (
          <Button startIcon={<Plus className="h-4 w-4" />} loading={creating} onClick={() => void create()}>New webinar</Button>
        ) : undefined}
      />
      <Suspense fallback={null}>
        <HubTabs tabs={tabs} />
      </Suspense>
    </AdminPageShell>
  );
}
