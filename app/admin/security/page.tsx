'use client';

import { Suspense, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { AlertCircle, AlertTriangle, Info, ShieldAlert } from 'lucide-react';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import { GlobalRecordingSessionsPanel } from '@/components/admin/security/recording-sessions-panel';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Card, CardContent } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Badge } from '@/components/admin/ui/badge';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { DataTable, type Column } from '@/components/ui/data-table';
import { FilterBar, type FilterGroup } from '@/components/ui/filter-bar';
import { Drawer } from '@/components/ui/modal';
import { Pagination } from '@/components/ui/pagination';
import { fetchAdminAlerts } from '@/lib/api';
import { fetchAdminSecurityEvents, type AdminSecurityEventRow } from '@/lib/api/admin-security';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';

type PageStatus = 'loading' | 'success' | 'empty' | 'error';

interface AdminAlert {
  alertType: string;
  severity: 'critical' | 'warning' | 'info';
  title: string;
  description: string;
  actionRoute: string;
  detectedAt: string;
}

interface AlertSummary {
  alerts: AdminAlert[];
}

const SEVERITY_BADGE: Record<string, { variant: 'danger' | 'warning' | 'info'; label: string }> = {
  critical: { variant: 'danger', label: 'Critical' },
  warning: { variant: 'warning', label: 'Warning' },
  info: { variant: 'info', label: 'Info' },
};

const KIND_OPTIONS = [
  'auth.sign_in_succeeded', 'auth.sign_in_failed', 'auth.sign_out', 'auth.mfa_failed',
  'auth.refresh_reuse_detected', 'auth.refresh_device_mismatch', 'auth.token_rejected',
  'session.created', 'session.revoked', 'session.revoked_all',
  'device.trust_requested', 'device.trusted', 'device.trust_rejected', 'device.revoked', 'device.change_blocked_cooldown', 'device.admin_reset',
  'playback.session_started', 'playback.sessions_revoked',
  'risk.country_changed', 'risk.impossible_travel', 'risk.step_up_required', 'risk.sign_in_blocked',
  'admin.session_revoked', 'admin.device_reset', 'admin.device_limit_override', 'admin.account_suspended', 'admin.playback_blocked',
  'recording.session_started', 'recording.session_claimed', 'recording.session_revoked', 'recording.session_ended',
  'recording.session_blocked_action', 'recording.client_created', 'recording.client_revoked',
];

function maskDeviceId(value: string): string {
  return value.length <= 10 ? value : `${value.slice(0, 4)}...${value.slice(-4)}`;
}

function AdminSecurityPageInner() {
  const { isAuthenticated, role } = useAdminAuth();
  const [pageStatus, setPageStatus] = useState<PageStatus>('loading');
  const [retryNonce, setRetryNonce] = useState(0);
  const [rows, setRows] = useState<AdminSecurityEventRow[]>([]);
  const [page, setPage] = useState(1);
  const [pageSize, setPageSize] = useState(20);
  const [total, setTotal] = useState(0);
  const [filters, setFilters] = useState<Record<string, string[]>>({ kind: [], severity: [] });
  const [accountId, setAccountId] = useState('');
  const [selected, setSelected] = useState<AdminSecurityEventRow | null>(null);
  const [alertSummary, setAlertSummary] = useState<AlertSummary | null>(null);

  const selectedKind = filters.kind?.[0];
  const selectedSeverity = filters.severity?.[0];

  useEffect(() => {
    fetchAdminAlerts()
      .then((result) => setAlertSummary(result as AlertSummary))
      .catch(() => setAlertSummary(null));
  }, []);

  useEffect(() => {
    let cancelled = false;

    async function load() {
      setPageStatus('loading');
      try {
        const result = await fetchAdminSecurityEvents({
          accountId: accountId || undefined,
          kind: selectedKind,
          severity: selectedSeverity,
          page,
          pageSize,
        });
        if (cancelled) return;
        setRows(result.items);
        setTotal(result.totalCount);
        setPage(result.page);
        setPageSize(result.pageSize);
        setPageStatus(result.totalCount > 0 ? 'success' : 'empty');
      } catch (error) {
        console.error(error);
        if (!cancelled) setPageStatus('error');
      }
    }

    const handle = window.setTimeout(load, 200);
    return () => {
      cancelled = true;
      window.clearTimeout(handle);
    };
  }, [accountId, selectedKind, selectedSeverity, page, pageSize, retryNonce]);

  const securityAlerts = useMemo(
    () => (alertSummary?.alerts ?? []).filter((alert) => alert.actionRoute === '/admin/security'),
    [alertSummary],
  );
  const criticalCount = securityAlerts.filter((a) => a.severity === 'critical').length;
  const warningCount = securityAlerts.filter((a) => a.severity === 'warning').length;

  const filterGroups: FilterGroup[] = useMemo(() => [
    {
      id: 'kind',
      label: 'Event Kind',
      options: KIND_OPTIONS.map((kind) => ({ id: kind, label: kind })),
    },
    {
      id: 'severity',
      label: 'Severity',
      options: [
        { id: 'critical', label: 'Critical' },
        { id: 'warning', label: 'Warning' },
        { id: 'info', label: 'Info' },
      ],
    },
  ], []);

  const columns: Column<AdminSecurityEventRow>[] = useMemo(() => [
    {
      key: 'occurredAt',
      header: 'Occurred',
      render: (row) => <span className="text-sm text-admin-fg-muted">{new Date(row.occurredAt).toLocaleString()}</span>,
    },
    {
      key: 'kind',
      header: 'Kind',
      render: (row) => <span className="font-mono text-xs text-admin-fg-strong">{row.kind}</span>,
    },
    {
      key: 'severity',
      header: 'Severity',
      render: (row) => {
        const sev = SEVERITY_BADGE[row.severity] ?? SEVERITY_BADGE.info;
        return <Badge variant={sev.variant}>{sev.label}</Badge>;
      },
    },
    {
      key: 'account',
      header: 'Account',
      render: (row) => <span className="font-mono text-xs text-admin-fg-muted">{row.authAccountId ?? 'None'}</span>,
    },
    {
      key: 'context',
      header: 'Context',
      render: (row) => (
        <span className="text-sm text-admin-fg-muted">
          {row.ipAddress ?? 'unknown IP'}{row.countryCode ? ` - ${row.countryCode}` : ''}{row.platform ? ` - ${row.platform}` : ''}
        </span>
      ),
    },
  ], []);

  const mobileCardRender = (row: AdminSecurityEventRow) => {
    const sev = SEVERITY_BADGE[row.severity] ?? SEVERITY_BADGE.info;
    return (
      <div className="space-y-3">
        <div className="flex items-start justify-between gap-3">
          <p className="truncate font-mono text-xs font-semibold text-admin-fg-strong">{row.kind}</p>
          <Badge variant={sev.variant}>{sev.label}</Badge>
        </div>
        <p className="text-xs text-admin-fg-muted">{new Date(row.occurredAt).toLocaleString()}</p>
        <p className="font-mono text-xs text-admin-fg-muted">{row.authAccountId ?? 'no account'}</p>
      </div>
    );
  };

  if (!isAuthenticated || role !== 'admin') return null;

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'Security' },
  ];

  const alertsBlock = securityAlerts.length > 0 ? (
    <div className="space-y-2">
      {securityAlerts.map((alert, i) => {
        const sev = SEVERITY_BADGE[alert.severity];
        return (
          <div
            key={`${alert.alertType}-${i}`}
            className="flex items-start gap-3 rounded-admin-lg border border-admin-border bg-admin-bg-surface p-4"
          >
            <ShieldAlert className="mt-0.5 h-5 w-5 shrink-0 text-[var(--admin-warning)]" />
            <div className="min-w-0 flex-1">
              <div className="mb-1 flex flex-wrap items-center gap-2">
                <p className="text-sm font-medium text-admin-fg-strong">{alert.title}</p>
                <Badge variant={sev.variant}>{sev.label}</Badge>
              </div>
              <p className="text-xs text-admin-fg-muted">{alert.description}</p>
            </div>
          </div>
        );
      })}
    </div>
  ) : null;

  // Events tab: filters, table and pager. All state stays in this one component, so a tab switch
  // keeps the filters and page. The detail drawer sits outside the tabs.
  const eventsPanel = (
    <Card key="events">
      <CardContent className="space-y-4 pt-4 sm:pt-5">
        <div className="max-w-md">
          <input
            type="text"
            placeholder="Account ID"
            aria-label="Filter by auth account id"
            value={accountId}
            onChange={(event) => { setPage(1); setAccountId(event.target.value); }}
            className="w-full rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-sm text-admin-fg-strong placeholder:text-admin-fg-muted focus:outline-none focus:ring-2 focus:ring-[var(--admin-primary)]"
          />
        </div>

        <FilterBar
          groups={filterGroups}
          selected={filters}
          onChange={(groupId, optionId) => {
            setPage(1);
            setFilters((current) => ({
              ...current,
              [groupId]: current[groupId]?.includes(optionId) ? [] : [optionId],
            }));
          }}
          onClear={() => { setPage(1); setFilters({ kind: [], severity: [] }); setAccountId(''); }}
        />

        <AsyncStateWrapper
          status={pageStatus}
          onRetry={() => setRetryNonce((current) => current + 1)}
          emptyContent={
            <EmptyState
              illustration={<ShieldAlert />}
              title="No security events found"
              description="Try different filters."
            />
          }
        >
          <Pagination
            page={page}
            pageSize={pageSize}
            total={total}
            onPageChange={setPage}
            onPageSizeChange={setPageSize}
            pageSizeOptions={[10, 20, 50, 100]}
            itemLabel="event"
            itemLabelPlural="events"
          />
          <DataTable
            aria-label="Security events"
            columns={columns}
            data={rows}
            keyExtractor={(row) => row.id}
            onRowClick={setSelected}
            mobileCardRender={mobileCardRender}
          />
        </AsyncStateWrapper>
      </CardContent>
    </Card>
  );

  // Device policy tab: the enforced anti-sharing rules (reference only, no state).
  const policyPanel = (
    <section
      key="policy"
      aria-labelledby="anti-sharing-policy-heading"
      className="rounded-admin-lg border border-admin-border border-l-4 border-l-[var(--admin-primary)] bg-admin-bg-subtle p-4 sm:p-5"
    >
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <p className="text-2xs font-semibold uppercase tracking-[0.14em] text-admin-fg-muted">Account-sharing control</p>
          <h2 id="anti-sharing-policy-heading" className="mt-1 text-base font-semibold text-admin-fg-strong">Anti-sharing rules</h2>
        </div>
        <Badge variant="success">Enforced</Badge>
      </div>
      <ul className="mt-4 grid gap-2 text-sm text-admin-fg-muted md:grid-cols-2">
        <li>Two approved client identities per learner by default. A fresh identity needs email OTP approval; with fewer than two, a free slot is approved with no replacement choice.</li>
        <li>With both slots full, the third identity gets <code className="rounded bg-admin-bg-subtle px-1 py-0.5 font-mono text-xs">replacement_required</code> with masked device choices, active/max counts and a protected challenge token.</li>
        <li>The learner picks which of the two identities to replace; only that device and its sessions are revoked.</li>
        <li>The signed-out client is told that a newer device was approved.</li>
        <li>Admins can set a per-learner limit of 1 to 5 identities (<code className="rounded bg-admin-bg-subtle px-1 py-0.5 font-mono text-xs">null</code> = default <code className="rounded bg-admin-bg-subtle px-1 py-0.5 font-mono text-xs">2</code>).</li>
        <li>Approvals, rejections, revocations, automatic sign-outs and overrides appear in Security Events and Audit Logs.</li>
        <li>One identity contract (<code className="rounded bg-admin-bg-subtle px-1 py-0.5 font-mono text-xs">X-OET-Device-Id</code>) for browser, Android, iOS, Windows and macOS. IP, country, tabs and user-agent never create identity.</li>
      </ul>
      <div className="mt-4 rounded-admin border border-[var(--admin-primary)]/30 bg-[var(--admin-primary)]/5 p-3 text-sm">
        <p className="font-semibold text-admin-fg-strong">Exact rule</p>
        <p className="mt-1 text-admin-fg-muted">
          A browser profile is one identity (its tabs and windows count once). Each official app installation is one identity, kept in secure OS storage. A browser and an app on the same computer or phone count separately, because the server cannot prove they share hardware. Reinstalling an app or clearing browser storage creates a new identity and may need approval. The single-active-session rule still applies: after approval only the new session remains, and raising the identity limit does not turn that rule off, so simultaneous use stays blocked.
        </p>
      </div>
      <div className="mt-4 rounded-admin border border-admin-border bg-admin-bg-surface p-3">
        <p className="text-sm font-semibold text-admin-fg-strong">Admin/Support trigger chart</p>
        <div className="mt-2 overflow-x-auto">
          <table className="w-full text-left text-xs text-admin-fg-muted" aria-label="Device policy trigger chart">
            <thead>
              <tr className="border-b border-admin-border text-2xs uppercase tracking-wide">
                <th className="py-2 pr-3">Trigger</th>
                <th className="py-2">Value</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-admin-border">
              <tr><td className="py-2 pr-3 font-medium text-admin-fg-strong">Identity key</td><td className="py-2">Persisted <code className="rounded bg-admin-bg-subtle px-1 py-0.5 font-mono text-2xs">X-OET-Device-Id</code> (web: <code className="font-mono text-2xs">localStorage</code> + <code className="font-mono text-2xs">oet_device_binding</code> cookie; native/desktop: secure storage).</td></tr>
              <tr><td className="py-2 pr-3 font-medium text-admin-fg-strong">Threshold</td><td className="py-2">Default <code className="font-mono text-2xs">2</code>; Admin override <code className="font-mono text-2xs">1-5</code> (<code className="font-mono text-2xs">null</code> = <code className="font-mono text-2xs">2</code>).</td></tr>
              <tr><td className="py-2 pr-3 font-medium text-admin-fg-strong">Window</td><td className="py-2">Runtime <code className="font-mono text-2xs">DeviceChangeWindowDays</code>, default <code className="font-mono text-2xs">7</code>.</td></tr>
              <tr><td className="py-2 pr-3 font-medium text-admin-fg-strong">Limit</td><td className="py-2">Runtime <code className="font-mono text-2xs">DeviceChangeMaxPerWindow</code>, default <code className="font-mono text-2xs">3</code>.</td></tr>
              <tr><td className="py-2 pr-3 font-medium text-admin-fg-strong">Counted</td><td className="py-2">OTP-approved replacements only; bootstrap is not counted.</td></tr>
              <tr><td className="py-2 pr-3 font-medium text-admin-fg-strong">Not counted</td><td className="py-2">Same browser/app identity after IP/location change or web storage recovery through the continuity cookie.</td></tr>
              <tr><td className="py-2 pr-3 font-medium text-admin-fg-strong">Reset</td><td className="py-2">Admin device reset clears identities and live sessions; learner recovery is password plus email OTP.</td></tr>
              <tr><td className="py-2 pr-3 font-medium text-admin-fg-strong">Cooldown evidence</td><td className="py-2"><code className="font-mono text-2xs">cooldownUntil</code>, exact <code className="font-mono text-2xs">secondsRemaining</code>, configured <code className="font-mono text-2xs">window</code>/<code className="font-mono text-2xs">limit</code>, live <code className="font-mono text-2xs">countdown</code>. Learners keep OTP recovery; privileged get <code className="font-mono text-2xs">device_change_cooldown</code>.</td></tr>
            </tbody>
          </table>
        </div>
      </div>
      <p className="mt-3 text-xs text-admin-fg-muted">
        Related actions: <Link className="font-medium text-[var(--admin-primary)] underline" href="/admin/audit-logs?search=Device">Audit Logs</Link>.
      </p>
    </section>
  );

  // Tab ids are stable for deep links (/admin/security?tab=policy).
  const tabs: HubTab[] = [
    { id: 'events', label: 'Events', render: () => eventsPanel },
    { id: 'policy', label: 'Device policy', render: () => policyPanel },
    { id: 'recording', label: 'Recording sessions', render: () => <GlobalRecordingSessionsPanel /> },
  ];

  return (
    <AdminTableLayout
      title="Security"
      description="Security events, risk alerts and the device-sharing policy."
      breadcrumbs={breadcrumbs}
      cardClassName="border-transparent bg-transparent shadow-none"
      banner={
        <div className="grid grid-cols-1 gap-3 sm:gap-4 md:grid-cols-3">
          <KpiTile label="Critical Alerts" value={criticalCount} tone="danger" icon={<AlertCircle className="h-5 w-5" />} />
          <KpiTile label="Warning Alerts" value={warningCount} tone="warning" icon={<AlertTriangle className="h-5 w-5" />} />
          <KpiTile label="Matching events" value={total} tone="info" icon={<Info className="h-5 w-5" />} />
        </div>
      }
    >
      <div className="space-y-5">
        {alertsBlock}
        <HubTabs tabs={tabs} param="tab" />
      </div>

      <Drawer open={Boolean(selected)} onClose={() => setSelected(null)} title="Security Event Detail">
        {selected ? (
          <div className="space-y-4 text-sm">
            <div>
              <p className="text-xs font-semibold uppercase tracking-[0.12em] text-admin-fg-muted">Occurred</p>
              <p className="text-admin-fg-strong">{new Date(selected.occurredAt).toLocaleString()}</p>
            </div>
            <div>
              <p className="text-xs font-semibold uppercase tracking-[0.12em] text-admin-fg-muted">Kind</p>
              <p className="font-mono text-admin-fg-strong">{selected.kind}</p>
            </div>
            <div>
              <p className="text-xs font-semibold uppercase tracking-[0.12em] text-admin-fg-muted">Account</p>
              <p className="font-mono text-xs text-admin-fg-muted">{selected.authAccountId ?? 'unresolved'}</p>
            </div>
            <div>
              <p className="text-xs font-semibold uppercase tracking-[0.12em] text-admin-fg-muted">Context</p>
              <p className="text-admin-fg-strong">
                {selected.ipAddress ?? 'unknown IP'}{selected.countryCode ? ` - ${selected.countryCode}` : ''}
              </p>
              <p className="text-xs text-admin-fg-muted">{selected.userAgent ?? 'no user agent'}</p>
              {selected.platform ? <p className="text-xs text-admin-fg-muted">Platform: {selected.platform}</p> : null}
              {selected.sessionFamilyId ? <p className="font-mono text-xs text-admin-fg-muted">Family: {selected.sessionFamilyId}</p> : null}
              {selected.deviceId ? <p className="font-mono text-xs text-admin-fg-muted">Device: {maskDeviceId(selected.deviceId)}</p> : null}
            </div>
            <div>
              <p className="text-xs font-semibold uppercase tracking-[0.12em] text-admin-fg-muted">Details</p>
              <p className="whitespace-pre-wrap rounded-admin border border-admin-border bg-admin-bg-subtle p-4 font-mono text-xs text-admin-fg-strong">
                {selected.detailsJson || 'No additional details recorded.'}
              </p>
            </div>
          </div>
        ) : null}
      </Drawer>
    </AdminTableLayout>
  );
}

export default function AdminSecurityPage() {
  // HubTabs reads the ?tab= deep link with useSearchParams, which needs a Suspense boundary.
  return (
    <Suspense fallback={null}>
      <AdminSecurityPageInner />
    </Suspense>
  );
}
