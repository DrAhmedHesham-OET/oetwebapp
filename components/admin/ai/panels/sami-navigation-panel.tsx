'use client';

import { useCallback, useEffect, useId, useMemo, useRef, useState, type ReactNode } from 'react';
import {
  Activity,
  AlertTriangle,
  CheckCircle2,
  Compass,
  Database,
  Gauge,
  Info,
  ListChecks,
  Lock,
  Pencil,
  Play,
  RefreshCw,
  RotateCcw,
  Search,
  ShieldCheck,
  XCircle,
} from 'lucide-react';

import { AdminOperationsLayout, KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Badge, type BadgeTone } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { InfoTip } from '@/components/admin/ui/info-tip';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Textarea } from '@/components/admin/ui/textarea';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { DataTable, type Column } from '@/components/ui/data-table';
import { Modal } from '@/components/ui/modal';
import { TabPanel, Tabs, type Tab } from '@/components/ui/tabs';
import { isApiError } from '@/lib/api';
import {
  calibrateSemanticIndex,
  fetchLearnedWordings,
  fetchNavigationRegistry,
  fetchNavigationReports,
  fetchNavigationStats,
  fetchNavigationUnresolved,
  fetchSemanticStatus,
  mapUnresolvedWording,
  probeQuestion,
  promoteLearnedWording,
  rebuildSemanticIndex,
  rejectLearnedWording,
  revertResourceRoute,
  runNavigationSelfCheck,
  setResourceRoute,
  startEmbeddingRepair,
  triageCompanionFeedback,
  type EmbeddingRepairResult,
  type EmbeddingStoreCounts,
  type LearnedWording,
  type LearnedWordingFilter,
  type NavigationIntent,
  type NavigationMatchTier,
  type NavigationMethodStat,
  type NavigationProbeAction,
  type NavigationProbeCandidate,
  type NavigationProbeMethod,
  type NavigationProbeResult,
  type NavigationProbeScript,
  type NavigationProbeStyle,
  type NavigationRegistry,
  type NavigationReport,
  type NavigationReportFilter,
  type NavigationResource,
  type NavigationRouteStatus,
  type NavigationSelfCheckReport,
  type NavigationStats,
  type NavigationTriageStatus,
  type NavigationUnresolvedItem,
  type SemanticCalibration,
  type SemanticCalibrationRow,
  type SemanticRebuildResult,
  type SemanticStatus,
  type SemanticThresholds,
} from '@/lib/api/companion-navigation-admin';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';

type PageStatus = 'loading' | 'success' | 'error';
type TabId = 'overview' | 'resources' | 'intents' | 'unresolved' | 'reports' | 'matching' | 'selfcheck';

const WINDOW_OPTIONS = [
  { value: '7', label: 'Last 7 days' },
  { value: '30', label: 'Last 30 days' },
  { value: '90', label: 'Last 90 days' },
];

const ROUTE_STATUS_TONE: Record<NavigationRouteStatus, BadgeTone> = {
  verified: 'success',
  missing: 'danger',
  unknown: 'warning',
  unmapped: 'warning',
  retired: 'muted',
};

const ROUTE_STATUS_LABEL: Record<NavigationRouteStatus, string> = {
  verified: 'Verified',
  missing: 'Missing in build',
  unknown: 'Not checked',
  unmapped: 'Unmapped',
  retired: 'Retired',
};

const ROUTE_STATUS_FILTER = [
  { value: 'all', label: 'All route statuses' },
  { value: 'verified', label: 'Verified' },
  { value: 'missing', label: 'Missing in build' },
  { value: 'unknown', label: 'Not checked' },
  { value: 'unmapped', label: 'Unmapped' },
  { value: 'retired', label: 'Retired' },
];

const TIER_TONE: Record<NavigationMatchTier, BadgeTone> = {
  confident: 'success',
  hint: 'warning',
  none: 'default',
};

const TRIAGE_TONE: Record<string, BadgeTone> = {
  open: 'danger',
  triaged: 'warning',
  resolved: 'success',
};

const REPORT_FILTER_OPTIONS = [
  { value: 'open', label: 'Open' },
  { value: 'triaged', label: 'Triaged' },
  { value: 'resolved', label: 'Resolved' },
  { value: 'all', label: 'All' },
];

const TRI_STATE_OPTIONS = [
  { value: 'all', label: 'All' },
  { value: 'yes', label: 'Yes' },
  { value: 'no', label: 'No' },
];

/** The stages of hybrid matching, in the order a question passes through them. */
const METHOD_ORDER = ['exact', 'embedding', 'model', 'unresolved', 'legacy'];

const METHOD_LABEL: Record<string, string> = {
  exact: 'Exact vocabulary',
  embedding: 'Embedding similarity',
  model: 'Model fallback',
  unresolved: 'Unresolved',
  legacy: 'Before hybrid matching',
};

const LEARNED_FILTER_OPTIONS = [
  { value: 'active', label: 'Active' },
  { value: 'promoted', label: 'Promoted' },
  { value: 'rejected', label: 'Rejected' },
  { value: 'all', label: 'All' },
];

const LEARNED_STATUS_TONE: Record<string, BadgeTone> = {
  active: 'info',
  promoted: 'success',
  rejected: 'muted',
};

/** The live resolver's stage, in plain language, for the "Try a question" probe. */
const PROBE_METHOD_LABEL: Record<NavigationProbeMethod, string> = {
  exact: 'Fixed vocabulary',
  cached: 'Remembered wording',
  embedding: 'Embedding similarity',
  model_fallback: 'Sami model would choose',
  rejected: 'Rejected by a learner report',
  unresolved: 'Not resolved',
};

const PROBE_METHOD_TONE: Record<NavigationProbeMethod, BadgeTone> = {
  exact: 'success',
  cached: 'success',
  embedding: 'success',
  model_fallback: 'warning',
  unresolved: 'warning',
  rejected: 'danger',
};

const PROBE_METHOD_MEANING: Record<NavigationProbeMethod, string> = {
  exact: 'The fixed vocabulary matches; no remembered wording, embedding or model needed.',
  cached: 'A remembered learner wording resolves it.',
  embedding: 'Similarity resolves it above the accept score and margin, no model.',
  model_fallback:
    'Nothing settled it, so the Sami model would pick among the candidates below. The server verifies that pick before any link is shown.',
  rejected: "A learner reported this wording's link as wrong, so it no longer resolves to that intent.",
  unresolved: 'No fixed vocabulary, remembered wording or similarity match was strong enough.',
};

const PROBE_ACTION_LABEL: Record<NavigationProbeAction, string> = {
  open: 'Open the page',
  start: 'Start the activity',
  answer: 'Answer directly from the registry',
  refuse: 'Refuse (boundary answer)',
  model_answers: 'Hand to the Sami model to answer',
  model_classifies: 'Ask the Sami model to classify it',
  report_unverified: 'Report the route as unverified, no link shown',
};

const PROBE_SCRIPT_LABEL: Record<NavigationProbeScript, string> = {
  latin: 'Latin',
  arabic: 'Arabic',
  mixed: 'Mixed',
  neutral: 'Neutral',
};

const PROBE_STYLE_LABEL: Record<NavigationProbeStyle, string> = {
  none: 'None detected',
  msa: 'Modern Standard Arabic',
  egyptian: 'Egyptian Arabic',
  franco: 'Franco-Arabic',
};

/** Plain-language reading of each matcher threshold, in the order the matcher applies them. */
const THRESHOLD_ROWS: { key: keyof SemanticThresholds; label: string; meaning: string; integer?: boolean }[] = [
  {
    key: 'acceptScore',
    label: 'Accept score',
    meaning: 'Similarity at or above which a wording is answered from the registry, no model.',
  },
  {
    key: 'acceptMargin',
    label: 'Accept margin',
    meaning: 'How far the best intent must lead the nearest rival with a different answer.',
  },
  {
    key: 'modelBandFloor',
    label: 'Model band floor',
    meaning: 'Below this the result is noise and nothing is offered to the model.',
  },
  {
    key: 'modelAcceptConfidence',
    label: 'Model accept confidence',
    meaning: "Confidence the model's pick needs before it is used. The server still verifies it.",
  },
  {
    key: 'modelCandidates',
    label: 'Model candidates',
    meaning: 'Nearest intents the model chooses between.',
    integer: true,
  },
  {
    key: 'promoteHits',
    label: 'Promote after hits',
    meaning: 'Learner turns a remembered wording must resolve, with no wrong-link report, to be promoted.',
    integer: true,
  },
  {
    key: 'promoteScore',
    label: 'Promote score',
    meaning: 'Least similarity or confidence the wording needed when first resolved to be promoted.',
  },
];

/** Same grammar the API enforces: a path inside the web app. The API stays the authority. */
function isAcceptableRoute(route: string): boolean {
  return (
    route.length > 0
    && route.length <= 280
    && /^\/(?!\/)[^\s\\]*$/.test(route)
    && !route.includes('://')
  );
}

function fmtInt(value: number): string {
  return new Intl.NumberFormat('en-GB').format(value);
}

function fmtTimestamp(value: string | null | undefined): string {
  if (!value) return '—';
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? '—' : parsed.toLocaleString();
}

function fmtShare(part: number, whole: number): string {
  return whole > 0 ? `${Math.round((part / whole) * 1000) / 10}%` : '—';
}

function capitalise(value: string): string {
  return value ? `${value.charAt(0).toUpperCase()}${value.slice(1)}` : value;
}

function errorText(err: unknown, fallback: string): string {
  if (isApiError(err)) return err.userMessage || err.message || fallback;
  return err instanceof Error && err.message ? err.message : fallback;
}

function verifiedLabel(verified: boolean | null): string {
  if (verified === true) return 'confirmed in the deployed build';
  if (verified === false) return 'mapped anyway, not in the deployed build';
  return 'not checked, no route manifest available';
}

/** The entitlement fields a resource row and a probe result have in common. */
type EntitlementFlags = Pick<
  NavigationResource,
  'requiredModuleKey' | 'requiresTutorBook' | 'requiresEligibleSubscription' | 'immersive'
> & Partial<Pick<NavigationResource, 'requiresBasicEnglish' | 'requiredFeatureFlag'>>;

function entitlementTags(resource: EntitlementFlags): string[] {
  const tags: string[] = [];
  if (resource.requiredModuleKey) tags.push(`Module: ${resource.requiredModuleKey}`);
  if (resource.requiresTutorBook) tags.push('Tutor Book');
  if (resource.requiresEligibleSubscription) tags.push('Eligible subscription');
  if (resource.requiresBasicEnglish) tags.push('Basic English');
  if (resource.requiredFeatureFlag) tags.push(`Flag: ${resource.requiredFeatureFlag}`);
  if (resource.immersive) tags.push('Immersive');
  return tags;
}

function RouteStatusBadge({ status }: { status: NavigationRouteStatus }) {
  return (
    <Badge variant={ROUTE_STATUS_TONE[status] ?? 'default'} intensity="tinted" size="sm">
      {ROUTE_STATUS_LABEL[status] ?? status}
    </Badge>
  );
}

function DetailRow({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="flex justify-between gap-3">
      <dt className="shrink-0 text-admin-fg-muted">{label}</dt>
      <dd className="min-w-0 break-words text-end text-admin-fg-strong">{children}</dd>
    </div>
  );
}

/** Secondary row facts, folded under the primary cell so tables stay at 4-6 columns. */
function RowMore({ children, label = 'Details' }: { children: ReactNode; label?: string }) {
  return (
    <details className="mt-1 text-xs text-admin-fg-muted">
      <summary className="cursor-pointer select-none hover:text-admin-fg-strong">{label}</summary>
      <div className="mt-1 space-y-0.5">{children}</div>
    </details>
  );
}

/** Plain-words state of one embedding store: verified of total, and how many await re-embedding. */
function EmbeddingStoreSummary({ counts }: { counts: EmbeddingStoreCounts }) {
  if (counts.total === 0) return <>nothing stored</>;
  return (
    <>
      {fmtInt(counts.semantic)} of {fmtInt(counts.total)} verified,{' '}
      <span className={counts.pending > 0 ? 'text-amber-700 dark:text-amber-300' : undefined}>
        {fmtInt(counts.pending)} awaiting re-embedding
      </span>
    </>
  );
}

/**
 * A short status line. `onDismiss` is omitted for a notice that mirrors a condition and goes away when the
 * condition clears; `tone` adds a leading icon for `info` and `warning`.
 */
function InlineNotice({
  message,
  onDismiss,
  action,
  tone = 'neutral',
}: {
  message: string;
  onDismiss?: () => void;
  action?: ReactNode;
  tone?: 'neutral' | 'info' | 'warning';
}) {
  return (
    <div
      role="status"
      className="flex items-start gap-3 rounded-admin border border-admin-border bg-admin-bg-surface px-3 py-2 text-xs text-admin-fg-strong"
    >
      {tone === 'warning' && (
        <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0 text-[var(--admin-warning)]" aria-hidden="true" />
      )}
      {tone === 'info' && (
        <Info className="mt-0.5 h-4 w-4 shrink-0 text-[var(--admin-info)]" aria-hidden="true" />
      )}
      <span className="min-w-0 flex-1 break-words">{message}</span>
      {(action || onDismiss) && (
        <span className="flex shrink-0 flex-wrap items-center justify-end gap-3">
          {action}
          {onDismiss && (
            <button type="button" onClick={onDismiss} className="font-medium underline">
              Dismiss
            </button>
          )}
        </span>
      )}
    </div>
  );
}

// ═════════════════════════════════════════════════════════════════════════
// Page
// ═════════════════════════════════════════════════════════════════════════

/**
 * Sami Navigation & Intents.
 *
 * The operator view of the canonical intent bank and resource registry behind Sami's
 * "where do I go" and "what do I get" answers: which resources exist, whether each route is in the
 * deployed web build, what learners asked that Sami could not resolve, and what they reported as a
 * wrong link. Corrections (a route, a wording) take effect immediately and need no deploy or prompt edit.
 */
export default function CompanionNavigationPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [windowDays, setWindowDays] = useState(30);
  const [tab, setTab] = useState<TabId>('overview');
  const [status, setStatus] = useState<PageStatus>('loading');
  const [error, setError] = useState<string | null>(null);
  const [registry, setRegistry] = useState<NavigationRegistry | null>(null);
  const [stats, setStats] = useState<NavigationStats | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [refreshing, setRefreshing] = useState(false);

  /** `silent` re-reads in place (after an edit) so the open tab and its filters are not thrown away. */
  const load = useCallback(async (silent = false) => {
    if (silent) {
      setRefreshing(true);
    } else {
      setStatus('loading');
      setError(null);
    }
    try {
      const [registryData, statsData] = await Promise.all([
        fetchNavigationRegistry(windowDays),
        fetchNavigationStats(windowDays),
      ]);
      setRegistry(registryData);
      setStats(statsData);
      setStatus('success');
    } catch (err) {
      if (silent) {
        setNotice('The change was saved, but the page could not refresh. Use Refresh to read it again.');
      } else {
        setError(errorText(err, 'Could not read the navigation registry.'));
        setStatus('error');
      }
    } finally {
      setRefreshing(false);
    }
  }, [windowDays]);

  useEffect(() => {
    if (isAuthenticated && role === 'admin') {
      // eslint-disable-next-line react-hooks/set-state-in-effect
      void load();
    }
  }, [isAuthenticated, role, load]);

  const handleChanged = useCallback((message: string) => {
    setNotice(message);
    void load(true);
  }, [load]);

  const tabs = useMemo<Tab[]>(() => [
    { id: 'overview', label: 'Overview' },
    { id: 'resources', label: 'Resources', count: registry?.resources.length },
    { id: 'intents', label: 'Intents', count: registry?.intents.length },
    { id: 'unresolved', label: 'Unresolved' },
    { id: 'reports', label: 'Reports' },
    { id: 'matching', label: 'Matching' },
    { id: 'selfcheck', label: 'Self-check' },
  ], [registry]);

  const breadcrumbs = [
    { label: 'Admin', href: '/admin' },
    { label: 'Learning Companion', href: '/admin/ai/sami?view=navigation' },
    { label: 'Navigation & Intents' },
  ];

  if (!isAuthenticated || role !== 'admin') {
    return (
      <AdminTableLayout title="Sami Navigation & Intents" eyebrow="Learning Companion" breadcrumbs={breadcrumbs}>
        <EmptyState
          title="Admin access required"
          description="Sign in with an admin account."
          illustration={<ShieldCheck className="h-8 w-8" />}
        />
      </AdminTableLayout>
    );
  }

  return (
    <AdminOperationsLayout
      title="Sami Navigation & Intents"
      description="Sami's intent bank and route registry. Corrections apply at once, no deploy."
      eyebrow="Learning Companion"
      breadcrumbs={breadcrumbs}
      actions={(
        <div className="flex items-end gap-2">
          <NativeSelect
            label="Window"
            value={String(windowDays)}
            onChange={(event) => setWindowDays(Number(event.target.value))}
            options={WINDOW_OPTIONS}
            wrapperClassName="w-40"
          />
          <Button
            variant="outline"
            size="md"
            loading={refreshing}
            startIcon={<RotateCcw className="h-4 w-4" />}
            onClick={() => void load(true)}
          >
            Refresh
          </Button>
        </div>
      )}
    >
      <AsyncStateWrapper
        status={status}
        onRetry={() => void load()}
        errorMessage={error ?? undefined}
      >
        {registry && (
          <div className="space-y-4">
            {notice && <InlineNotice message={notice} onDismiss={() => setNotice(null)} />}

            <Tabs
              tabs={tabs}
              activeTab={tab}
              onChange={(id) => setTab(id as TabId)}
              ariaLabel="Navigation sections"
            />

            <TabPanel id="overview" activeTab={tab}>
              <OverviewPanel registry={registry} stats={stats} windowDays={windowDays} />
            </TabPanel>
            <TabPanel id="resources" activeTab={tab}>
              <ResourcesPanel resources={registry.resources} manifestAvailable={registry.routeManifest.available} onChanged={handleChanged} />
            </TabPanel>
            <TabPanel id="intents" activeTab={tab}>
              <IntentsPanel intents={registry.intents} resources={registry.resources} />
            </TabPanel>
            <TabPanel id="unresolved" activeTab={tab}>
              <UnresolvedPanel windowDays={windowDays} intents={registry.intents} onMapped={handleChanged} />
            </TabPanel>
            <TabPanel id="reports" activeTab={tab}>
              <ReportsPanel />
            </TabPanel>
            <TabPanel id="matching" activeTab={tab}>
              <MatchingPanel onChanged={handleChanged} />
            </TabPanel>
            <TabPanel id="selfcheck" activeTab={tab}>
              <SelfCheckPanel />
            </TabPanel>
          </div>
        )}
      </AsyncStateWrapper>
    </AdminOperationsLayout>
  );
}

// ═════════════════════════════════════════════════════════════════════════
// Overview
// ═════════════════════════════════════════════════════════════════════════

type CountRow = { label: string; count: number };
type TopIntentRow = NavigationStats['topIntents'][number];

function OverviewPanel({
  registry,
  stats,
  windowDays,
}: {
  registry: NavigationRegistry;
  stats: NavigationStats | null;
  windowDays: number;
}) {
  const events = stats?.events ?? 0;
  const sourceCount = (source: string) => stats?.bySource.find((row) => row.source === source)?.count ?? 0;
  const outcomeCount = (outcome: string) => stats?.byOutcome.find((row) => row.outcome === outcome)?.count ?? 0;
  const deterministic = sourceCount('deterministic');
  const unresolved = outcomeCount('unresolved');
  const hints = outcomeCount('hint');
  const locked = outcomeCount('locked');
  const unverified = outcomeCount('unverified');

  const live = registry.resources.filter((resource) => resource.routeStatus !== 'retired');
  const verified = live.filter((resource) => resource.routeStatus === 'verified').length;
  const missing = live.filter((resource) => resource.routeStatus === 'missing').length;
  const manifest = registry.routeManifest;
  const bankComplete = registry.bank.loaded === registry.bank.expected && registry.bank.problems.length === 0;

  const intentLookup = useMemo(
    () => new Map(registry.intents.map((intent) => [intent.intentId, intent] as const)),
    [registry.intents],
  );

  const outcomeRows: CountRow[] = (stats?.byOutcome ?? []).map((row) => ({ label: capitalise(row.outcome), count: row.count }));
  const sourceRows: CountRow[] = (stats?.bySource ?? []).map((row) => ({ label: capitalise(row.source), count: row.count }));

  const countColumns = (heading: string): Column<CountRow>[] => [
    {
      key: 'label',
      header: heading,
      render: (row) => <span className="text-sm text-admin-fg-strong">{row.label}</span>,
    },
    {
      key: 'count',
      header: 'Events',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtInt(row.count)}</span>,
    },
    {
      key: 'share',
      header: 'Share',
      render: (row) => <span className="tabular-nums text-admin-fg-muted">{fmtShare(row.count, events)}</span>,
    },
  ];

  // Hybrid matching stages in the order a question passes through them; an unknown method sorts last.
  const methodRows: NavigationMethodStat[] = [...(stats?.byMethod ?? [])].sort((a, b) => {
    const rank = (method: string) => {
      const index = METHOD_ORDER.indexOf(method);
      return index === -1 ? METHOD_ORDER.length : index;
    };
    return rank(a.method) - rank(b.method);
  });

  const methodColumns: Column<NavigationMethodStat>[] = [
    {
      key: 'method',
      header: 'Method',
      render: (row) => (
        <span className="text-sm text-admin-fg-strong">{METHOD_LABEL[row.method] ?? capitalise(row.method)}</span>
      ),
    },
    {
      key: 'count',
      header: 'Events',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtInt(row.count)}</span>,
    },
    {
      key: 'share',
      header: 'Share',
      render: (row) => <span className="tabular-nums text-admin-fg-muted">{fmtShare(row.count, events)}</span>,
    },
    {
      key: 'cached',
      header: 'Remembered',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtInt(row.cached)}</span>,
    },
    {
      key: 'averageScore',
      header: 'Average score',
      render: (row) => (
        <span className="tabular-nums text-admin-fg-muted">
          {row.averageScore > 0 ? row.averageScore.toFixed(2) : '—'}
        </span>
      ),
    },
  ];

  const topIntentColumns: Column<TopIntentRow>[] = [
    {
      key: 'intent',
      header: 'Intent',
      render: (row) => {
        const intent = intentLookup.get(row.intentId);
        return (
          <div className="min-w-0">
            <p className="font-mono text-xs text-admin-fg-strong">{row.intentId}</p>
            {intent && (
              <p className="max-w-md truncate text-xs text-admin-fg-muted" title={intent.question}>{intent.question}</p>
            )}
          </div>
        );
      },
    },
    {
      key: 'count',
      header: 'Events',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtInt(row.count)}</span>,
    },
    {
      key: 'lastSeenAt',
      header: 'Last seen',
      render: (row) => <span className="text-xs text-admin-fg-muted">{fmtTimestamp(row.lastSeenAt)}</span>,
    },
  ];

  return (
    <div className="space-y-4">
      <p className="text-xs text-admin-fg-muted">
        Last {windowDays} days · read {fmtTimestamp(registry.generatedAt)}
        {(stats?.sampleCapped || registry.sampleCapped) ? ' · sample capped, counts are a floor' : ''}
      </p>

      <KpiStrip>
        <KpiTile
          label="Events"
          value={fmtInt(events)}
          icon={<Activity className="h-4 w-4" />}
        />
        <KpiTile
          label="Deterministic"
          value={fmtShare(deterministic, events)}
          icon={<Compass className="h-4 w-4" />}
          hint={`${fmtInt(deterministic)} from the registry`}
        />
        <KpiTile
          label="Unresolved"
          value={fmtInt(unresolved)}
          tone={unresolved > 0 ? 'warning' : 'default'}
          icon={<AlertTriangle className="h-4 w-4" />}
          hint={`${fmtInt(hints)} low-confidence hints`}
        />
        <KpiTile
          label="Locked"
          value={fmtInt(locked)}
          icon={<Lock className="h-4 w-4" />}
          hint="Entitlement block"
        />
        <KpiTile
          label="Unverified"
          value={fmtInt(unverified)}
          tone={unverified > 0 ? 'danger' : 'default'}
          icon={<XCircle className="h-4 w-4" />}
          hint="Route not in the build"
        />
        <KpiTile
          label="Routes verified"
          value={`${fmtInt(verified)} / ${fmtInt(live.length)}`}
          tone={missing > 0 ? 'danger' : manifest.available ? 'success' : 'warning'}
          icon={<CheckCircle2 className="h-4 w-4" />}
          hint={missing > 0 ? `${fmtInt(missing)} missing in the build` : undefined}
        />
      </KpiStrip>

      <div className="grid gap-4 lg:grid-cols-2">
        <Card>
          <CardHeader>
            <CardTitle className="text-sm">By outcome</CardTitle>
          </CardHeader>
          <CardContent className="p-0 pt-0">
            <DataTable
              columns={countColumns('Outcome')}
              data={outcomeRows}
              keyExtractor={(row) => row.label}
              emptyMessage={`No events in the last ${windowDays} days.`}
              aria-label="Navigation events by outcome"
            />
          </CardContent>
        </Card>

        <Card>
          <CardHeader>
            <CardTitle className="text-sm">By source</CardTitle>
          </CardHeader>
          <CardContent className="p-0 pt-0">
            <DataTable
              columns={countColumns('Source')}
              data={sourceRows}
              keyExtractor={(row) => row.label}
              emptyMessage={`No events in the last ${windowDays} days.`}
              aria-label="Navigation events by source"
            />
          </CardContent>
        </Card>
      </div>

      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-1 text-sm">
            Resolution stages
            <InfoTip label="About resolution stages" className="h-7 w-7">
              A question passes the fixed vocabulary, a remembered wording, embedding similarity, then the Sami model
              fallback. A model pick is verified on the server before any link is shown.
            </InfoTip>
          </CardTitle>
        </CardHeader>
        <CardContent className="p-0 pt-0">
          <DataTable
            columns={methodColumns}
            data={methodRows}
            keyExtractor={(row) => row.method}
            emptyMessage={`No resolutions in the last ${windowDays} days.`}
            aria-label="Navigation events by resolution method"
          />
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle className="text-sm">Top intents</CardTitle>
        </CardHeader>
        <CardContent className="p-0 pt-0">
          <DataTable
            columns={topIntentColumns}
            data={stats?.topIntents ?? []}
            keyExtractor={(row) => row.intentId}
            emptyMessage={`No intents resolved in the last ${windowDays} days.`}
            aria-label="Most resolved intents"
          />
        </CardContent>
      </Card>

      <div className="grid gap-4 lg:grid-cols-2">
        <Card>
          <CardHeader>
            <CardTitle className="text-sm">Intent bank</CardTitle>
          </CardHeader>
          <CardContent className="space-y-3">
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant={bankComplete ? 'success' : 'danger'} intensity="tinted" size="sm">
                {bankComplete ? 'Complete' : 'Needs attention'}
              </Badge>
              <span className="text-sm tabular-nums text-admin-fg-strong">
                {fmtInt(registry.bank.loaded)} of {fmtInt(registry.bank.expected)} intents loaded
              </span>
            </div>
            {registry.bank.problems.length > 0 ? (
              <ul className="list-disc space-y-1 ps-5 text-xs text-red-700 dark:text-red-300">
                {registry.bank.problems.map((problem) => (
                  <li key={problem} className="break-words">{problem}</li>
                ))}
              </ul>
            ) : (
              <p className="text-xs text-admin-fg-muted">No validation problems.</p>
            )}
          </CardContent>
        </Card>

        <Card>
          <CardHeader>
            <CardTitle className="text-sm">Route manifest</CardTitle>
          </CardHeader>
          <CardContent className="space-y-3">
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant={manifest.available ? 'success' : 'warning'} intensity="tinted" size="sm">
                {manifest.available ? 'Available' : 'Unavailable'}
              </Badge>
              <span className="text-sm tabular-nums text-admin-fg-strong">
                {fmtInt(manifest.routes)} routes
              </span>
            </div>
            <dl className="space-y-1 text-xs">
              <DetailRow label="Build">{manifest.buildId ?? '—'}</DetailRow>
              <DetailRow label="Fetched">{fmtTimestamp(manifest.fetchedAt)}</DetailRow>
            </dl>
            {!manifest.available && (
              <p className="text-xs text-admin-fg-muted">
                No manifest: every route reads as not checked.
              </p>
            )}
          </CardContent>
        </Card>
      </div>
    </div>
  );
}

// ═════════════════════════════════════════════════════════════════════════
// Resources
// ═════════════════════════════════════════════════════════════════════════

function ResourcesPanel({
  resources,
  manifestAvailable,
  onChanged,
}: {
  resources: NavigationResource[];
  manifestAvailable: boolean;
  onChanged: (message: string) => void;
}) {
  const [query, setQuery] = useState('');
  const [statusFilter, setStatusFilter] = useState('all');
  const [editing, setEditing] = useState<NavigationResource | null>(null);
  const [reverting, setReverting] = useState<NavigationResource | null>(null);

  const rows = useMemo(() => {
    const needle = query.trim().toLowerCase();
    return resources.filter((resource) => {
      if (statusFilter !== 'all' && resource.routeStatus !== statusFilter) return false;
      if (!needle) return true;
      return `${resource.id} ${resource.title} ${resource.effectivePath} ${resource.kind}`.toLowerCase().includes(needle);
    });
  }, [resources, query, statusFilter]);

  const columns: Column<NavigationResource>[] = [
    {
      key: 'resource',
      header: 'Resource',
      render: (row) => (
        <div className="min-w-0">
          <p className="max-w-[16rem] truncate text-sm font-medium text-admin-fg-strong" title={row.title}>{row.title}</p>
          <p className="font-mono text-xs text-admin-fg-muted">{row.id}</p>
          <RowMore>
            <p>
              <span className="font-medium text-admin-fg-strong">Entitlement:</span>{' '}
              {entitlementTags(row).length === 0 ? 'Open to every learner' : entitlementTags(row).join(', ')}
            </p>
            <p>
              <span className="font-medium text-admin-fg-strong">Last verified:</span> {fmtTimestamp(row.lastVerifiedAt)}
              {row.lastVerifiedBuild && <span className="font-mono"> · {row.lastVerifiedBuild}</span>}
            </p>
            <p>{fmtInt(row.intentCount)} intents</p>
          </RowMore>
        </div>
      ),
    },
    {
      key: 'route',
      header: 'Effective route',
      render: (row) => (
        <div className="min-w-0">
          <p className="max-w-[18rem] truncate font-mono text-xs text-admin-fg-strong" title={row.effectivePath}>
            {row.effectivePath || '—'}
          </p>
          {row.routeOverride && (
            <p className="mt-0.5 text-xs text-admin-fg-muted">
              Override · default <span className="font-mono">{row.defaultPath || '—'}</span>
            </p>
          )}
          {row.supersededBy && (
            <p className="mt-0.5 text-xs text-admin-fg-muted">
              Superseded by <span className="font-mono">{row.supersededBy}</span>
            </p>
          )}
        </div>
      ),
    },
    {
      key: 'status',
      header: 'Route status',
      render: (row) => <RouteStatusBadge status={row.routeStatus} />,
    },
    {
      key: 'volume',
      header: 'Volume',
      render: (row) => (
        <p className="text-xs tabular-nums text-admin-fg-muted">
          <span className="text-admin-fg-strong">{fmtInt(row.answered)}</span> answered ·{' '}
          {fmtInt(row.locked)} locked ·{' '}
          <span className={row.unverified > 0 ? 'text-red-700 dark:text-red-300' : undefined}>
            {fmtInt(row.unverified)} unverified
          </span>
        </p>
      ),
    },
    {
      key: 'actions',
      header: 'Actions',
      render: (row) => (
        <div className="flex items-center gap-1">
          <Button
            variant="ghost"
            size="sm"
            className="h-7 px-2 text-xs"
            disabled={row.supersededBy !== null}
            onClick={() => setEditing(row)}
            aria-label={`Edit route for ${row.title}`}
          >
            <Pencil className="mr-1 h-3.5 w-3.5" aria-hidden="true" />
            Edit route
          </Button>
          {row.routeOverride && (
            <Button
              variant="ghost"
              size="sm"
              className="h-7 px-2 text-xs"
              onClick={() => setReverting(row)}
              aria-label={`Revert route override for ${row.title}`}
            >
              <RotateCcw className="mr-1 h-3.5 w-3.5" aria-hidden="true" />
              Revert
            </Button>
          )}
        </div>
      ),
    },
  ];

  const verifiedCount = resources.filter((resource) => resource.routeStatus === 'verified').length;
  const missingCount = resources.filter((resource) => resource.routeStatus === 'missing').length;
  const uncheckedCount = resources.filter((resource) => resource.routeStatus === 'unknown').length;
  const overriddenCount = resources.filter((resource) => resource.routeOverride).length;

  return (
    <div className="space-y-4">
      <KpiStrip>
        <KpiTile label="Verified" value={fmtInt(verifiedCount)} tone="success" size="sm" />
        <KpiTile label="Missing in build" value={fmtInt(missingCount)} tone={missingCount > 0 ? 'danger' : 'default'} size="sm" />
        <KpiTile label="Not checked" value={fmtInt(uncheckedCount)} tone={uncheckedCount > 0 ? 'warning' : 'default'} size="sm" />
        <KpiTile label="Overridden" value={fmtInt(overriddenCount)} tone="info" size="sm" />
      </KpiStrip>

      <div className="grid gap-3 sm:grid-cols-2">
        <Input
          label="Search"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          placeholder="Id, title or route"
          startIcon={<Search className="h-4 w-4" />}
        />
        <NativeSelect
          label="Route status"
          value={statusFilter}
          onChange={(event) => setStatusFilter(event.target.value)}
          options={ROUTE_STATUS_FILTER}
        />
      </div>

      <div className="flex flex-wrap items-center gap-1 text-xs text-admin-fg-muted">
        <span>{fmtInt(rows.length)} of {fmtInt(resources.length)} resources</span>
        <InfoTip label="About route overrides" className="h-7 w-7">
          An override replaces the registry default for every answer straight away. Revert goes back to the default.
        </InfoTip>
        {!manifestAvailable && <span>· No route manifest, routes cannot be confirmed against the build.</span>}
      </div>

      <DataTable
        columns={columns}
        data={rows}
        keyExtractor={(row) => row.id}
        emptyMessage="No resource matches those filters."
        aria-label="Sami resources and routes"
      />

      {editing && (
        <EditRouteModal
          key={editing.id}
          resource={editing}
          onClose={() => setEditing(null)}
          onSaved={(message) => {
            setEditing(null);
            onChanged(message);
          }}
        />
      )}

      {reverting && (
        <RevertRouteModal
          key={reverting.id}
          resource={reverting}
          onClose={() => setReverting(null)}
          onReverted={(message) => {
            setReverting(null);
            onChanged(message);
          }}
        />
      )}
    </div>
  );
}

function EditRouteModal({
  resource,
  onClose,
  onSaved,
}: {
  resource: NavigationResource;
  onClose: () => void;
  onSaved: (message: string) => void;
}) {
  const [route, setRoute] = useState(resource.effectivePath);
  const [note, setNote] = useState('');
  const [needsConfirm, setNeedsConfirm] = useState(false);
  const [acceptUnverified, setAcceptUnverified] = useState(false);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const trimmed = route.trim();
  const valid = isAcceptableRoute(trimmed);
  const blocked = needsConfirm && !acceptUnverified;

  const save = async () => {
    setSaving(true);
    setError(null);
    try {
      const result = await setResourceRoute(resource.id, {
        route: trimmed,
        note: note.trim() || undefined,
        acceptUnverified: needsConfirm && acceptUnverified ? true : undefined,
      });
      onSaved(`${resource.title}: route set to ${result.route} (${verifiedLabel(result.verifiedInBuild)}).`);
    } catch (err) {
      if (isApiError(err) && err.code === 'route_not_in_build') {
        setNeedsConfirm(true);
        setAcceptUnverified(false);
      }
      setError(errorText(err, 'Could not save that route.'));
      setSaving(false);
    }
  };

  return (
    <Modal open onClose={onClose} title={`Edit route: ${resource.title}`}>
      <div className="space-y-4">
        <dl className="space-y-1 text-xs">
          <DetailRow label="Resource"><span className="font-mono">{resource.id}</span></DetailRow>
          <DetailRow label="Registry default"><span className="font-mono">{resource.defaultPath || '—'}</span></DetailRow>
          <DetailRow label="Effective now"><span className="font-mono">{resource.effectivePath || '—'}</span></DetailRow>
          <DetailRow label="Route status"><RouteStatusBadge status={resource.routeStatus} /></DetailRow>
        </dl>

        <Input
          label="Route"
          value={route}
          onChange={(event) => {
            setRoute(event.target.value);
            setNeedsConfirm(false);
            setAcceptUnverified(false);
            setError(null);
          }}
          placeholder="/recalls/words"
          maxLength={280}
          hint="In-app path: leading slash, no scheme, no spaces."
          error={trimmed.length > 0 && !valid ? 'Not a valid in-app path.' : undefined}
        />

        <Input
          label="Note (optional)"
          value={note}
          onChange={(event) => setNote(event.target.value)}
          maxLength={300}
          hint="Kept in the audit log."
        />

        {error && (
          <p role="alert" className="text-xs text-red-700 dark:text-red-300">{error}</p>
        )}

        {needsConfirm && (
          <label className="flex items-start gap-2 rounded-admin border border-admin-border p-3 text-xs text-admin-fg-strong">
            <input
              type="checkbox"
              checked={acceptUnverified}
              onChange={(event) => setAcceptUnverified(event.target.checked)}
              className="mt-0.5 h-4 w-4"
            />
            <span>
              Map anyway. I have checked that this page exists; learners will be sent there even though the deployed build
              does not list it.
            </span>
          </label>
        )}

        <div className="flex justify-end gap-2">
          <Button variant="ghost" size="sm" onClick={onClose}>Cancel</Button>
          <Button
            size="sm"
            loading={saving}
            disabled={!valid || blocked}
            onClick={() => void save()}
          >
            Save route
          </Button>
        </div>
      </div>
    </Modal>
  );
}

function RevertRouteModal({
  resource,
  onClose,
  onReverted,
}: {
  resource: NavigationResource;
  onClose: () => void;
  onReverted: (message: string) => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const confirm = async () => {
    setBusy(true);
    setError(null);
    try {
      const result = await revertResourceRoute(resource.id);
      onReverted(
        `${resource.title}: route override removed (${fmtInt(result.reverted)} reverted). Sami links ${resource.defaultPath || 'nothing'} again.`,
      );
    } catch (err) {
      setError(errorText(err, 'Could not revert that route.'));
      setBusy(false);
    }
  };

  return (
    <Modal open onClose={onClose} title="Revert route override">
      <div className="space-y-4">
        <p className="text-sm text-admin-fg-strong">
          Remove the override for <span className="font-semibold">{resource.title}</span>?
        </p>
        <dl className="space-y-1 text-xs">
          <DetailRow label="Override now"><span className="font-mono">{resource.routeOverride ?? '—'}</span></DetailRow>
          <DetailRow label="Goes back to"><span className="font-mono">{resource.defaultPath || '—'}</span></DetailRow>
        </dl>
        <p className="text-xs text-admin-fg-muted">
          Every answer linking this resource uses the registry default from the next turn.
        </p>
        {error && <p role="alert" className="text-xs text-red-700 dark:text-red-300">{error}</p>}
        <div className="flex justify-end gap-2">
          <Button variant="ghost" size="sm" onClick={onClose}>Cancel</Button>
          <Button variant="destructive" size="sm" loading={busy} onClick={() => void confirm()}>
            Revert to default
          </Button>
        </div>
      </div>
    </Modal>
  );
}

// ═════════════════════════════════════════════════════════════════════════
// Intents
// ═════════════════════════════════════════════════════════════════════════

function IntentsPanel({
  intents,
  resources,
}: {
  intents: NavigationIntent[];
  resources: NavigationResource[];
}) {
  const [query, setQuery] = useState('');
  const [group, setGroup] = useState('all');
  const [kind, setKind] = useState('all');
  const [p0, setP0] = useState('all');
  const [deterministic, setDeterministic] = useState('all');
  const [selected, setSelected] = useState<NavigationIntent | null>(null);

  const groupOptions = useMemo(() => [
    { value: 'all', label: 'All groups' },
    ...Array.from(new Set(intents.map((intent) => intent.group)))
      .sort()
      .map((value) => ({ value, label: `Group ${value}` })),
  ], [intents]);

  const kindOptions = useMemo(() => [
    { value: 'all', label: 'All kinds' },
    ...Array.from(new Set(intents.map((intent) => intent.kind)))
      .sort()
      .map((value) => ({ value, label: capitalise(value) })),
  ], [intents]);

  const rows = useMemo(() => {
    const needle = query.trim().toLowerCase();
    return intents
      .filter((intent) => {
        if (group !== 'all' && intent.group !== group) return false;
        if (kind !== 'all' && intent.kind !== kind) return false;
        if (p0 !== 'all' && intent.p0 !== (p0 === 'yes')) return false;
        if (deterministic !== 'all' && intent.deterministic !== (deterministic === 'yes')) return false;
        if (!needle) return true;
        return `${intent.number} ${intent.intentId} ${intent.question} ${intent.answerKey} ${intent.resourceId ?? ''}`
          .toLowerCase()
          .includes(needle);
      })
      .sort((a, b) => a.number - b.number);
  }, [intents, query, group, kind, p0, deterministic]);

  const columns: Column<NavigationIntent>[] = [
    {
      key: 'intentId',
      header: 'Intent',
      render: (row) => (
        <div className="min-w-0">
          <div className="flex items-center gap-1.5">
            <span className="tabular-nums text-xs text-admin-fg-muted">#{row.number}</span>
            <span className="font-mono text-xs text-admin-fg-strong">{row.intentId}</span>
            {row.p0 && <Badge variant="danger" intensity="tinted" size="sm">P0</Badge>}
          </div>
          <p className="font-mono text-xs text-admin-fg-muted">{row.answerKey || '—'}</p>
        </div>
      ),
    },
    {
      key: 'question',
      header: 'Question',
      render: (row) => (
        <span className="block max-w-md truncate text-sm text-admin-fg-strong" title={row.question}>{row.question}</span>
      ),
    },
    {
      key: 'kind',
      header: 'Kind',
      render: (row) => (
        <div className="flex items-center gap-1.5">
          <Badge variant="muted" intensity="tinted" size="sm">{capitalise(row.kind)}</Badge>
          {!row.deterministic && <Badge variant="warning" intensity="tinted" size="sm">Model</Badge>}
        </div>
      ),
    },
    {
      key: 'resource',
      header: 'Resource',
      render: (row) => <span className="font-mono text-xs text-admin-fg-muted">{row.resourceId ?? '—'}</span>,
    },
    {
      key: 'variants',
      header: 'Wordings',
      render: (row) => (
        <span className="tabular-nums text-admin-fg-muted">
          {fmtInt(row.variantCount)}
          {row.adminVariantCount > 0 ? ` +${fmtInt(row.adminVariantCount)}` : ''}
        </span>
      ),
    },
    {
      key: 'events',
      header: 'Events',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtInt(row.events)}</span>,
    },
  ];

  return (
    <div className="space-y-4">
      <KpiStrip>
        <KpiTile label="Intents" value={fmtInt(intents.length)} size="sm" />
        <KpiTile label="P0" value={fmtInt(intents.filter((intent) => intent.p0).length)} tone="danger" size="sm" />
        <KpiTile label="Registry-answered" value={fmtInt(intents.filter((intent) => intent.deterministic).length)} tone="success" size="sm" />
        <KpiTile label="Model-answered" value={fmtInt(intents.filter((intent) => !intent.deterministic).length)} tone="warning" size="sm" />
      </KpiStrip>

      <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
        <Input
          label="Search"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          placeholder="Number, id or question"
          startIcon={<Search className="h-4 w-4" />}
          wrapperClassName="lg:col-span-2"
        />
        <NativeSelect label="Group" value={group} onChange={(event) => setGroup(event.target.value)} options={groupOptions} />
        <NativeSelect label="Kind" value={kind} onChange={(event) => setKind(event.target.value)} options={kindOptions} />
        <NativeSelect label="P0" value={p0} onChange={(event) => setP0(event.target.value)} options={TRI_STATE_OPTIONS} />
        <NativeSelect
          label="Deterministic"
          value={deterministic}
          onChange={(event) => setDeterministic(event.target.value)}
          options={TRI_STATE_OPTIONS}
        />
      </div>

      <p className="text-xs text-admin-fg-muted">
        {fmtInt(rows.length)} of {fmtInt(intents.length)} intents · select a row for details
      </p>

      <DataTable
        columns={columns}
        data={rows}
        keyExtractor={(row) => row.intentId}
        onRowClick={(row) => setSelected(row)}
        emptyMessage="No intent matches those filters."
        aria-label="Sami intent bank"
      />

      {selected && (
        <IntentDetailModal
          intent={selected}
          resource={resources.find((resource) => resource.id === selected.resourceId) ?? null}
          onClose={() => setSelected(null)}
        />
      )}
    </div>
  );
}

function IntentDetailModal({
  intent,
  resource,
  onClose,
}: {
  intent: NavigationIntent;
  resource: NavigationResource | null;
  onClose: () => void;
}) {
  return (
    <Modal open onClose={onClose} title={`#${intent.number} · ${intent.intentId}`} size="lg">
      <div className="space-y-4 text-sm">
        <p className="text-admin-fg-strong">{intent.question}</p>

        <dl className="grid grid-cols-1 gap-x-6 gap-y-1 text-xs sm:grid-cols-2">
          <DetailRow label="Group">{intent.group}</DetailRow>
          <DetailRow label="Kind">{capitalise(intent.kind)}</DetailRow>
          <DetailRow label="P0">{intent.p0 ? 'Yes' : 'No'}</DetailRow>
          <DetailRow label="Answered by">{intent.deterministic ? 'The registry (deterministic)' : 'The model, with hints'}</DetailRow>
          <DetailRow label="Answer key"><span className="font-mono">{intent.answerKey || '—'}</span></DetailRow>
          <DetailRow label="Owner">{intent.owner || '—'}</DetailRow>
          <DetailRow label="Source of truth">{intent.sourceOfTruth || '—'}</DetailRow>
          <DetailRow label="Events">{fmtInt(intent.events)}</DetailRow>
          <DetailRow label="Last seen">{fmtTimestamp(intent.lastSeenAt)}</DetailRow>
        </dl>

        <section>
          <h3 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Resource</h3>
          {intent.resourceId ? (
            <div className="mt-1 flex flex-wrap items-center gap-2 text-xs">
              <span className="font-mono text-admin-fg-strong">{intent.resourceId}</span>
              {resource ? (
                <>
                  <span className="text-admin-fg-muted">{resource.title}</span>
                  <span className="font-mono text-admin-fg-muted">{resource.effectivePath || '—'}</span>
                  <RouteStatusBadge status={resource.routeStatus} />
                </>
              ) : (
                <span className="text-admin-fg-muted">Not in the registry</span>
              )}
            </div>
          ) : (
            <p className="mt-1 text-xs text-admin-fg-muted">This intent links no resource.</p>
          )}
        </section>

        <section>
          <h3 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Required behaviour</h3>
          <p className="mt-1 whitespace-pre-wrap text-xs text-admin-fg-strong">{intent.requiredBehaviour || '—'}</p>
        </section>

        {intent.fallback && (
          <section>
            <h3 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Fallback</h3>
            <p className="mt-1 whitespace-pre-wrap text-xs text-admin-fg-strong">{intent.fallback}</p>
          </section>
        )}

        <section>
          <h3 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">
            Wordings ({fmtInt(intent.variantCount)} built in
            {intent.adminVariantCount > 0 ? `, ${fmtInt(intent.adminVariantCount)} added by admins` : ''})
          </h3>
          {intent.variants.length === 0 ? (
            <p className="mt-1 text-xs text-admin-fg-muted">No built-in wording.</p>
          ) : (
            <ul className="mt-1 list-disc space-y-0.5 ps-5 text-xs text-admin-fg-strong">
              {intent.variants.map((variant, index) => (
                <li key={`${index}:${variant}`} className="break-words">{variant}</li>
              ))}
            </ul>
          )}
        </section>

        <section>
          <h3 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Tool hints</h3>
          {intent.toolHints.length === 0 ? (
            <p className="mt-1 text-xs text-admin-fg-muted">None.</p>
          ) : (
            <div className="mt-1 flex flex-wrap gap-1">
              {intent.toolHints.map((hint) => (
                <Badge key={hint} variant="outline" intensity="tinted" size="sm">{hint}</Badge>
              ))}
            </div>
          )}
        </section>
      </div>
    </Modal>
  );
}

// ═════════════════════════════════════════════════════════════════════════
// Unresolved
// ═════════════════════════════════════════════════════════════════════════

function UnresolvedPanel({
  windowDays,
  intents,
  onMapped,
}: {
  windowDays: number;
  intents: NavigationIntent[];
  onMapped: (message: string) => void;
}) {
  const [status, setStatus] = useState<PageStatus>('loading');
  const [error, setError] = useState<string | null>(null);
  const [items, setItems] = useState<NavigationUnresolvedItem[]>([]);
  const [mapping, setMapping] = useState<NavigationUnresolvedItem | null>(null);

  const load = useCallback(async (silent = false) => {
    if (!silent) {
      setStatus('loading');
      setError(null);
    }
    try {
      const data = await fetchNavigationUnresolved(windowDays);
      setItems(data.items);
      setStatus('success');
    } catch (err) {
      // A failed in-place refresh keeps the rows already on screen.
      if (!silent) {
        setError(errorText(err, 'Could not read the unresolved questions.'));
        setStatus('error');
      }
    }
  }, [windowDays]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void load();
  }, [load]);

  const columns: Column<NavigationUnresolvedItem>[] = [
    {
      key: 'text',
      header: 'Question',
      render: (row) => (
        <div className="min-w-0">
          <span className="block max-w-md whitespace-normal break-words text-sm text-admin-fg-strong">{row.text}</span>
          <RowMore>
            <p>
              <span className="font-medium text-admin-fg-strong">Language:</span> {row.language}
            </p>
            <p>
              <span className="font-medium text-admin-fg-strong">Nearest when asked:</span>{' '}
              {row.nearestIntentId ? (
                <span className="font-mono">{row.nearestIntentId} · score {row.nearestScore.toFixed(2)}</span>
              ) : '—'}
            </p>
          </RowMore>
        </div>
      ),
    },
    {
      key: 'count',
      header: 'Asked',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtInt(row.count)}</span>,
    },
    {
      key: 'lastSeenAt',
      header: 'Last seen',
      render: (row) => <span className="text-xs text-admin-fg-muted">{fmtTimestamp(row.lastSeenAt)}</span>,
    },
    {
      key: 'tier',
      header: 'Resolves now',
      render: (row) => (
        <div className="space-y-0.5 text-xs">
          <Badge variant={TIER_TONE[row.currentTier] ?? 'default'} intensity="tinted" size="sm">
            {capitalise(row.currentTier)}
          </Badge>
          {row.currentIntentId && (
            <p className="font-mono text-admin-fg-muted">
              {row.currentIntentId} · {row.currentScore.toFixed(2)}
            </p>
          )}
        </div>
      ),
    },
    {
      key: 'actions',
      header: 'Action',
      render: (row) => (
        <Button
          variant="outline"
          size="sm"
          className="h-7 px-2 text-xs"
          onClick={() => setMapping(row)}
          aria-label={`Map this question to an intent: ${row.text}`}
        >
          Map to intent
        </Button>
      ),
    },
  ];

  return (
    <div className="space-y-4">
      <div className="flex items-center gap-1 text-xs text-admin-fg-muted">
        <span>Last {windowDays} days, grouped by wording</span>
        <InfoTip label="About unresolved questions" className="h-7 w-7">
          Questions Sami could not resolve or resolved with low confidence. Mapping a wording adds it to an intent
          straight away. Only unresolved wording is kept here, after an identifying-detail screen.
        </InfoTip>
      </div>

      <AsyncStateWrapper
        status={status}
        onRetry={() => void load()}
        errorMessage={error ?? undefined}
      >
        <div className="space-y-4">
          <KpiStrip>
            <KpiTile label="Wordings" value={fmtInt(items.length)} size="sm" />
            <KpiTile label="Times asked" value={fmtInt(items.reduce((sum, item) => sum + item.count, 0))} size="sm" />
            <KpiTile
              label="Now resolved"
              value={fmtInt(items.filter((item) => item.currentTier === 'confident').length)}
              tone="success"
              size="sm"
            />
            <KpiTile
              label="Still unresolved"
              value={fmtInt(items.filter((item) => item.currentTier === 'none').length)}
              tone={items.some((item) => item.currentTier === 'none') ? 'warning' : 'default'}
              size="sm"
            />
          </KpiStrip>

          <DataTable
            columns={columns}
            data={items}
            keyExtractor={(row) => row.hash}
            emptyMessage={`Nothing unresolved in the last ${windowDays} days.`}
            aria-label="Unresolved Sami questions"
          />
        </div>
      </AsyncStateWrapper>

      {mapping && (
        <MapWordingModal
          key={mapping.hash}
          item={mapping}
          intents={intents}
          onClose={() => setMapping(null)}
          onMapped={(message) => {
            setMapping(null);
            onMapped(message);
            void load(true);
          }}
        />
      )}
    </div>
  );
}

function MapWordingModal({
  item,
  intents,
  onClose,
  onMapped,
}: {
  item: NavigationUnresolvedItem;
  intents: NavigationIntent[];
  onClose: () => void;
  onMapped: (message: string) => void;
}) {
  const [text, setText] = useState(item.text);
  const [intentId, setIntentId] = useState(item.currentIntentId ?? item.nearestIntentId ?? '');
  const [search, setSearch] = useState('');
  const [note, setNote] = useState('');
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const sorted = useMemo(() => [...intents].sort((a, b) => a.number - b.number), [intents]);

  const candidates = useMemo(() => {
    const needle = search.trim().toLowerCase();
    const matched = needle
      ? sorted.filter((intent) =>
          `${intent.number} ${intent.intentId} ${intent.question} ${intent.answerKey}`.toLowerCase().includes(needle))
      : sorted;
    return matched.slice(0, 50);
  }, [sorted, search]);

  const chosen = sorted.find((intent) => intent.intentId === intentId) ?? null;
  const trimmed = text.trim();
  const textValid = trimmed.length > 0 && trimmed.length <= 300;

  const save = async () => {
    if (!chosen) return;
    setSaving(true);
    setError(null);
    try {
      const result = await mapUnresolvedWording({
        text: trimmed,
        intentId: chosen.intentId,
        note: note.trim() || undefined,
      });
      onMapped(`Wording added to #${result.number} ${result.intentId}. It resolves to that intent from the next turn.`);
    } catch (err) {
      setError(errorText(err, 'Could not add that wording.'));
      setSaving(false);
    }
  };

  return (
    <Modal open onClose={onClose} title="Map wording to an intent" size="lg">
      <div className="space-y-4">
        <Textarea
          label="Wording"
          value={text}
          onChange={(event) => setText(event.target.value)}
          rows={3}
          maxLength={300}
          hint="Remove any name, email or number first. 1 to 300 characters."
          error={text.length > 0 && !textValid ? 'Wording must be 1 to 300 characters.' : undefined}
        />

        <fieldset className="min-w-0">
          <legend className="text-xs font-medium text-admin-fg-muted">Intent</legend>
          <Input
            label="Search"
            value={search}
            onChange={(event) => setSearch(event.target.value)}
            placeholder="Number, id or question"
            startIcon={<Search className="h-4 w-4" />}
            wrapperClassName="mt-1"
          />
          <p className="mt-1 text-xs text-admin-fg-muted">
            {chosen ? `Selected: #${chosen.number} ${chosen.intentId}` : 'Pick the intent this wording means.'}
            {candidates.length === 50 ? ' First 50 matches shown.' : ''}
          </p>
          <div className="mt-2 max-h-56 space-y-1 overflow-y-auto rounded-admin border border-admin-border p-1">
            {candidates.length === 0 ? (
              <p className="px-2 py-3 text-xs text-admin-fg-muted">No intent matches that search.</p>
            ) : candidates.map((intent) => (
              <label
                key={intent.intentId}
                className={`flex cursor-pointer items-start gap-2 rounded-admin px-2 py-1.5 text-xs ${
                  intent.intentId === intentId ? 'bg-admin-bg-subtle' : 'hover:bg-admin-bg-subtle'
                }`}
              >
                <input
                  type="radio"
                  name="map-intent"
                  value={intent.intentId}
                  checked={intent.intentId === intentId}
                  onChange={() => setIntentId(intent.intentId)}
                  className="mt-0.5"
                />
                <span className="min-w-0">
                  <span className="block font-semibold text-admin-fg-strong">
                    #{intent.number} · <span className="font-mono">{intent.intentId}</span>
                  </span>
                  <span className="block break-words text-admin-fg-muted">{intent.question}</span>
                </span>
              </label>
            ))}
          </div>
        </fieldset>

        <Input
          label="Note (optional)"
          value={note}
          onChange={(event) => setNote(event.target.value)}
          maxLength={300}
          hint="Kept in the audit log."
        />

        {error && <p role="alert" className="text-xs text-red-700 dark:text-red-300">{error}</p>}

        <div className="flex justify-end gap-2">
          <Button variant="ghost" size="sm" onClick={onClose}>Cancel</Button>
          <Button
            size="sm"
            loading={saving}
            disabled={!chosen || !textValid}
            onClick={() => void save()}
          >
            Add wording
          </Button>
        </div>
      </div>
    </Modal>
  );
}

// ═════════════════════════════════════════════════════════════════════════
// Reports
// ═════════════════════════════════════════════════════════════════════════

function ReportsPanel() {
  const [filter, setFilter] = useState<NavigationReportFilter>('open');
  const [status, setStatus] = useState<PageStatus>('loading');
  const [error, setError] = useState<string | null>(null);
  const [items, setItems] = useState<NavigationReport[]>([]);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setStatus('loading');
    setError(null);
    try {
      const data = await fetchNavigationReports(filter);
      setItems(data.items);
      setStatus('success');
    } catch (err) {
      setError(errorText(err, 'Could not read the wrong-link reports.'));
      setStatus('error');
    }
  }, [filter]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void load();
  }, [load]);

  const triage = async (row: NavigationReport, next: NavigationTriageStatus) => {
    setBusyId(row.id);
    setActionError(null);
    try {
      await triageCompanionFeedback(row.id, next);
      setItems((previous) => (
        filter !== 'all' && next !== filter
          ? previous.filter((item) => item.id !== row.id)
          : previous.map((item) => (item.id === row.id ? { ...item, triageStatus: next } : item))
      ));
    } catch (err) {
      setActionError(errorText(err, 'Could not update that report.'));
    } finally {
      setBusyId(null);
    }
  };

  const columns: Column<NavigationReport>[] = [
    {
      key: 'createdAt',
      header: 'Reported',
      render: (row) => (
        <div className="min-w-0">
          <span className="text-xs text-admin-fg-muted">{fmtTimestamp(row.createdAt)}</span>
          <RowMore>
            <p>
              <span className="font-medium text-admin-fg-strong">Message:</span>{' '}
              <span className="break-all font-mono">{row.messageId}</span>
            </p>
            <p>
              <span className="font-medium text-admin-fg-strong">Outcome:</span>{' '}
              {row.outcome ? capitalise(row.outcome) : '—'}
              {row.reason && <span className="font-mono"> · {row.reason}</span>}
            </p>
          </RowMore>
        </div>
      ),
    },
    {
      key: 'intent',
      header: 'Intent',
      render: (row) => (
        <div className="min-w-0 text-xs">
          <p className="font-mono text-admin-fg-strong">{row.intentId ?? '—'}</p>
          <p className="font-mono text-admin-fg-muted"><span className="font-sans">Resource </span>{row.resourceId ?? '—'}</p>
          <p className="font-mono text-admin-fg-muted"><span className="font-sans">Route </span>{row.route ?? '—'}</p>
        </div>
      ),
    },
    {
      key: 'comment',
      header: 'Learner report',
      render: (row) => (
        <span className="block max-w-[14rem] truncate font-mono text-xs text-admin-fg-muted" title={row.comment ?? undefined}>
          {row.comment ?? '—'}
        </span>
      ),
    },
    {
      key: 'triageStatus',
      header: 'Status',
      render: (row) => (
        <Badge variant={TRIAGE_TONE[row.triageStatus] ?? 'default'} intensity="tinted" size="sm">
          {capitalise(row.triageStatus)}
        </Badge>
      ),
    },
    {
      key: 'actions',
      header: 'Triage',
      render: (row) => {
        const busy = busyId === row.id;
        return (
          <div className="flex items-center gap-1">
            {row.triageStatus === 'open' && (
              <Button variant="ghost" size="sm" className="h-7 px-2 text-xs" disabled={busy} onClick={() => void triage(row, 'triaged')}>
                Mark triaged
              </Button>
            )}
            {row.triageStatus !== 'resolved' && (
              <Button variant="ghost" size="sm" className="h-7 px-2 text-xs" disabled={busy} onClick={() => void triage(row, 'resolved')}>
                Resolve
              </Button>
            )}
            {row.triageStatus !== 'open' && (
              <Button variant="ghost" size="sm" className="h-7 px-2 text-xs" disabled={busy} onClick={() => void triage(row, 'open')}>
                Reopen
              </Button>
            )}
          </div>
        );
      },
    },
  ];

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-end justify-between gap-3">
        <NativeSelect
          label="Status"
          value={filter}
          onChange={(event) => setFilter(event.target.value as NavigationReportFilter)}
          options={REPORT_FILTER_OPTIONS}
          wrapperClassName="w-48"
        />
        <InfoTip label="About wrong-link reports">
          Learners press Report wrong link under a Sami answer. Each report shows the intent, resource and route Sami
          used, so a wrong mapping can be fixed on the Resources or Intents tab.
        </InfoTip>
      </div>

      {status === 'success' && (
        <KpiStrip>
          <KpiTile
            label="Open"
            value={fmtInt(items.filter((item) => item.triageStatus === 'open').length)}
            tone={items.some((item) => item.triageStatus === 'open') ? 'danger' : 'default'}
            hint="In this view"
            size="sm"
          />
          <KpiTile
            label="Triaged"
            value={fmtInt(items.filter((item) => item.triageStatus === 'triaged').length)}
            tone="warning"
            hint="In this view"
            size="sm"
          />
          <KpiTile
            label="Resolved"
            value={fmtInt(items.filter((item) => item.triageStatus === 'resolved').length)}
            tone="success"
            hint="In this view"
            size="sm"
          />
        </KpiStrip>
      )}

      {actionError && <p role="alert" className="text-xs text-red-700 dark:text-red-300">{actionError}</p>}

      <AsyncStateWrapper
        status={status}
        onRetry={() => void load()}
        errorMessage={error ?? undefined}
      >
        <DataTable
          columns={columns}
          data={items}
          keyExtractor={(row) => row.id}
          emptyMessage={filter === 'all' ? 'No wrong-link report has been filed.' : `No ${filter} wrong-link report.`}
          aria-label="Wrong-link reports"
        />
      </AsyncStateWrapper>
    </div>
  );
}

// ═════════════════════════════════════════════════════════════════════════
// Matching
// ═════════════════════════════════════════════════════════════════════════

type ThresholdRow = (typeof THRESHOLD_ROWS)[number];

function fmtThreshold(value: number | undefined, integer?: boolean): string {
  if (typeof value !== 'number' || Number.isNaN(value)) return '—';
  return integer ? fmtInt(value) : value.toFixed(2);
}

function rebuildNotice(result: SemanticRebuildResult): string {
  if (!result.started) {
    return 'The server did not start a build. One may already be running, or nothing is missing.';
  }
  return `${result.full ? 'Rebuild' : 'Build'} started in the background; refresh in a minute. ${fmtInt(result.missingBefore)} wordings were missing before it began.`;
}

function repairNotice(result: EmbeddingRepairResult): string {
  if (!result.started) {
    return 'The server did not start a re-embedding pass. One may already be running.';
  }
  return 'Re-embedding started in the background; refresh in a minute. Counts update as it finishes.';
}

function clipText(value: string, max = 80): string {
  return value.length > max ? `${value.slice(0, max)}…` : value;
}

function learnedIntentLabel(item: LearnedWording): string {
  return typeof item.intentNumber === 'number' ? `#${item.intentNumber} ${item.intentId}` : item.intentId;
}

function fmtYesNo(value: boolean | null | undefined): string {
  return typeof value === 'boolean' ? (value ? 'Yes' : 'No') : '—';
}

/** What a screen reader hears when a check lands: the deciding stage and the intent, if any. */
function probeAnnouncement(result: NavigationProbeResult): string {
  const stage = PROBE_METHOD_LABEL[result.method] ?? result.method;
  const matched = result.intent_id
    ? `matched intent ${typeof result.intentNumber === 'number' ? `${result.intentNumber}, ` : ''}${result.intent_id}`
    : 'no intent matched';
  return `Result: ${stage}, ${matched}.`;
}

type ProbeStageRow = {
  id: string;
  stage: string;
  outcome: ReactNode;
  score: string;
  margin: string;
  detail: string;
};

/**
 * Runs one learner wording through the live resolver (`POST /probe`) and shows where it lands: the stage
 * that settled it, the intent, the resource and route, and what Sami would do. Independent of the index
 * status below it, so it still works when that status cannot be read.
 */
function TryQuestionCard() {
  const [text, setText] = useState('');
  const [checking, setChecking] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [result, setResult] = useState<NavigationProbeResult | null>(null);
  const errorId = useId();

  const trimmed = text.trim();

  const check = async () => {
    if (checking || trimmed.length === 0) return;
    setChecking(true);
    setError(null);
    try {
      setResult(await probeQuestion(trimmed));
    } catch (err) {
      // A previous result beside a failed check would read as the answer to the new wording.
      setResult(null);
      setError(
        isApiError(err) && err.code === 'text_invalid'
          ? 'Enter a wording of 1 to 300 characters.'
          : errorText(err, 'Could not check that wording.'),
      );
    } finally {
      setChecking(false);
    }
  };

  return (
    <Card>
      <CardHeader>
        <CardTitle className="text-sm">Try a question</CardTitle>
      </CardHeader>
      <CardContent className="space-y-4">
        <form
          className="flex flex-col gap-3 sm:flex-row sm:items-end"
          onSubmit={(event) => {
            event.preventDefault();
            void check();
          }}
        >
          <Input
            label="A learner's wording"
            value={text}
            onChange={(event) => setText(event.target.value)}
            maxLength={300}
            dir="auto"
            autoComplete="off"
            aria-describedby={error ? errorId : undefined}
            aria-invalid={error ? true : undefined}
            wrapperClassName="sm:flex-1"
          />
          <Button
            type="submit"
            size="md"
            loading={checking}
            loadingText="Checking…"
            disabled={trimmed.length === 0}
            startIcon={<Search className="h-4 w-4" />}
            className="w-full sm:w-auto"
          >
            Check
          </Button>
        </form>

        {error && (
          <p id={errorId} role="alert" className="break-words text-xs text-red-700 dark:text-red-300">{error}</p>
        )}

        <p aria-live="polite" className="sr-only">
          {checking ? 'Checking the wording.' : result ? probeAnnouncement(result) : ''}
        </p>

        {result && <ProbeResultView result={result} busy={checking} />}
      </CardContent>
    </Card>
  );
}

function ProbeResultView({ result, busy }: { result: NavigationProbeResult; busy: boolean }) {
  const { method, resource, stages } = result;
  const candidates = result.candidates ?? [];
  const tags = resource ? entitlementTags(resource) : [];
  const fixed = stages.fixedVocabulary;
  const remembered = stages.remembered;
  const embedding = stages.embedding;

  // The three stages in the order a question passes through them.
  const stageRows: ProbeStageRow[] = [
    {
      id: 'fixed',
      stage: 'Fixed vocabulary',
      outcome: (
        <div className="space-y-0.5 text-xs">
          <Badge variant={TIER_TONE[fixed.tier] ?? 'default'} intensity="tinted" size="sm">
            {capitalise(fixed.tier)}
          </Badge>
          {fixed.intentId && <p className="font-mono text-admin-fg-muted">{fixed.intentId}</p>}
        </div>
      ),
      score: fmtThreshold(fixed.score),
      margin: fmtThreshold(fixed.margin),
      detail: 'Always runs first',
    },
    {
      id: 'remembered',
      stage: 'Remembered wording',
      outcome: remembered ? (
        <div className="space-y-0.5 text-xs">
          <p className="font-mono text-admin-fg-strong">{remembered.intentId}</p>
          <p className="text-admin-fg-muted">{capitalise(remembered.status)} · by {remembered.method}</p>
        </div>
      ) : (
        <span className="text-xs text-admin-fg-muted">None remembered</span>
      ),
      score: remembered ? fmtThreshold(remembered.score) : '—',
      margin: '—',
      detail: remembered
        ? `${fmtInt(remembered.hits)} ${remembered.hits === 1 ? 'hit' : 'hits'}`
        : 'No learner wording is stored for this text',
    },
    {
      id: 'embedding',
      stage: 'Embedding similarity',
      outcome: (
        <Badge variant={embedding.available ? 'success' : 'warning'} intensity="tinted" size="sm">
          {embedding.available ? 'Available' : 'Unavailable'}
        </Badge>
      ),
      score: embedding.available ? fmtThreshold(embedding.score) : '—',
      margin: embedding.available ? fmtThreshold(embedding.margin) : '—',
      detail: embedding.reason ?? (embedding.available ? 'Scored this wording' : 'Did not run'),
    },
  ];

  const stageColumns: Column<ProbeStageRow>[] = [
    {
      key: 'stage',
      header: 'Stage',
      render: (row) => <span className="text-sm font-medium text-admin-fg-strong">{row.stage}</span>,
    },
    { key: 'outcome', header: 'Result', render: (row) => row.outcome },
    {
      key: 'score',
      header: 'Score',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{row.score}</span>,
    },
    {
      key: 'margin',
      header: 'Margin',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{row.margin}</span>,
    },
    {
      key: 'detail',
      header: 'Detail',
      render: (row) => (
        <span className="block max-w-xs whitespace-normal break-words text-xs text-admin-fg-muted">{row.detail}</span>
      ),
    },
  ];

  const candidateColumns: Column<NavigationProbeCandidate>[] = [
    {
      key: 'intent',
      header: 'Intent',
      render: (row) => (
        <div className="min-w-0 text-xs">
          <p className="font-semibold text-admin-fg-strong">
            #{row.intentNumber} · <span className="font-mono">{row.intentId}</span>
          </p>
          <p className="max-w-xs truncate text-admin-fg-muted" title={row.question}>{row.question}</p>
        </div>
      ),
    },
    {
      key: 'score',
      header: 'Score',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtThreshold(row.score)}</span>,
    },
    {
      key: 'wording',
      header: 'Nearest wording',
      render: (row) => (
        <span dir="auto" className="block max-w-xs whitespace-normal break-words text-xs text-admin-fg-strong">
          {row.wording}
        </span>
      ),
    },
    {
      key: 'deterministic',
      header: 'No model needed',
      render: (row) => (
        <Badge variant={row.deterministic ? 'muted' : 'warning'} intensity="tinted" size="sm">
          {fmtYesNo(row.deterministic)}
        </Badge>
      ),
    },
  ];

  // The spec's response object. `entitled` stays null: it depends on a learner, which an admin probe has none of.
  const responseObject = {
    intent_id: result.intent_id,
    resource_id: result.resource_id,
    entitled: result.entitled ?? null,
    route: result.route,
    action: result.action,
    answer_key: result.answer_key,
    verified_at: result.verified_at,
  };

  const sectionHeading = 'text-xs font-semibold uppercase tracking-wide text-admin-fg-muted';

  return (
    <section
      aria-label="Result of the check"
      aria-busy={busy || undefined}
      className={`space-y-4 border-t border-admin-border pt-4 ${busy ? 'opacity-60' : ''}`}
    >
      <div className="space-y-2">
        <div className="flex flex-wrap items-center gap-2">
          <Badge variant={PROBE_METHOD_TONE[method] ?? 'default'} intensity="tinted" size="md">
            {PROBE_METHOD_LABEL[method] ?? method}
          </Badge>
          <span className="text-xs text-admin-fg-muted">Registry verified {result.verified_at}</span>
        </div>
        <p className="text-xs text-admin-fg-muted">{PROBE_METHOD_MEANING[method] ?? ''}</p>
        <p className="break-words text-sm text-admin-fg-strong">
          <span className="text-admin-fg-muted">Wording: </span>
          <bdi>{result.text}</bdi>
        </p>
      </div>

      <div className="grid gap-4 lg:grid-cols-3">
        <div className="min-w-0">
          <h3 className={sectionHeading}>Matched intent</h3>
          {result.intent_id ? (
            <dl className="mt-2 space-y-1 text-xs">
              <DetailRow label="Intent">
                {typeof result.intentNumber === 'number' ? `#${result.intentNumber} · ` : ''}
                <span className="font-mono">{result.intent_id}</span>
              </DetailRow>
              <DetailRow label="Question">{result.question ?? '—'}</DetailRow>
              <DetailRow label="Kind">{result.kind ? capitalise(result.kind) : '—'}</DetailRow>
              <DetailRow label="No model needed">{fmtYesNo(result.deterministic)}</DetailRow>
              <DetailRow label="Answer key"><span className="font-mono">{result.answer_key || '—'}</span></DetailRow>
            </dl>
          ) : (
            <p className="mt-2 text-xs text-admin-fg-muted">No intent settled this wording.</p>
          )}
        </div>

        <div className="min-w-0">
          <h3 className={sectionHeading}>Resource</h3>
          {resource ? (
            <dl className="mt-2 space-y-1 text-xs">
              <DetailRow label="Title">{resource.title}</DetailRow>
              <DetailRow label="Id"><span className="font-mono">{resource.id}</span></DetailRow>
              <DetailRow label="Effective route">
                <span className="font-mono">{resource.effectivePath || '—'}</span>
              </DetailRow>
              {resource.routeOverride && (
                <DetailRow label="Registry default">
                  <span className="font-mono">{resource.defaultPath || '—'}</span>
                </DetailRow>
              )}
              <DetailRow label="Route status"><RouteStatusBadge status={resource.routeStatus} /></DetailRow>
              <DetailRow label="Requires">
                {tags.length === 0 ? (
                  'Open to every learner'
                ) : (
                  <span className="flex flex-wrap justify-end gap-1">
                    {tags.map((tag) => (
                      <Badge key={tag} variant="outline" intensity="tinted" size="sm">{tag}</Badge>
                    ))}
                  </span>
                )}
              </DetailRow>
            </dl>
          ) : (
            <p className="mt-2 text-xs text-admin-fg-muted">
              {result.resource_id
                ? `Resource ${result.resource_id} is not in the registry.`
                : 'This wording links no resource.'}
            </p>
          )}
        </div>

        <div className="min-w-0">
          <h3 className={sectionHeading}>Decision</h3>
          <dl className="mt-2 space-y-1 text-xs">
            <DetailRow label="Action">
              {PROBE_ACTION_LABEL[result.action] ?? result.action}
              <span className="block font-mono text-admin-fg-muted">{result.action}</span>
            </DetailRow>
            <DetailRow label="Score"><span className="tabular-nums">{fmtThreshold(result.score)}</span></DetailRow>
            <DetailRow label="Margin"><span className="tabular-nums">{fmtThreshold(result.margin)}</span></DetailRow>
            <DetailRow label="Script">{PROBE_SCRIPT_LABEL[result.script] ?? result.script}</DetailRow>
            <DetailRow label="Wording style">{PROBE_STYLE_LABEL[result.style] ?? result.style}</DetailRow>
          </dl>
        </div>
      </div>

      <div className="space-y-2">
        <h3 className={sectionHeading}>Matching stages</h3>
        <DataTable
          columns={stageColumns}
          data={stageRows}
          keyExtractor={(row) => row.id}
          aria-label="Matching stages for this wording"
        />
      </div>

      {candidates.length > 0 && (
        <div className="space-y-2">
          <h3 className={sectionHeading}>
            {method === 'model_fallback' ? 'Candidates (the Sami model would choose)' : 'Candidates'}
          </h3>
          <DataTable
            columns={candidateColumns}
            data={candidates}
            keyExtractor={(row, index) => `${row.intentId}:${index}`}
            aria-label="Candidate intents for this wording"
          />
        </div>
      )}

      <details className="rounded-admin border border-admin-border bg-admin-bg-surface">
        <summary className="cursor-pointer px-4 py-3 text-sm font-semibold text-admin-fg-strong">
          Response object
        </summary>
        <div className="space-y-2 border-t border-admin-border px-4 py-3">
          <pre
            tabIndex={0}
            role="region"
            aria-label="Response object as JSON"
            className="overflow-x-auto rounded-admin bg-admin-bg-subtle p-3 font-mono text-xs text-admin-fg-strong"
          >
            {JSON.stringify(responseObject, null, 2)}
          </pre>
          {result.entitledNote && (
            <p className="break-words text-xs text-admin-fg-muted">
              <span className="font-mono">entitled</span>: {result.entitledNote}
            </p>
          )}
        </div>
      </details>
    </section>
  );
}

type MatchSubId = 'match-try' | 'match-index' | 'match-learned';

const MATCH_TABS: Tab[] = [
  { id: 'match-try', label: 'Try a question' },
  { id: 'match-index', label: 'Index' },
  { id: 'match-learned', label: 'Learned wordings' },
];

/**
 * Hybrid matching: the "Try a question" probe, the multilingual embedding index behind the "embedding
 * similarity" stage (status, maintenance, read-only thresholds, calibration), and the wordings the matcher
 * remembered from learner questions. The three sections stay mounted and are hidden, not unmounted, so a probe
 * result, the index status and the learned-wording filter survive a switch between them. Sub-tab ids differ
 * from the outer tab ids because `Tabs` derives element ids from them.
 */
function MatchingPanel({ onChanged }: { onChanged: (message: string) => void }) {
  const [sub, setSub] = useState<MatchSubId>('match-try');

  return (
    <div className="space-y-4">
      <Tabs
        tabs={MATCH_TABS}
        activeTab={sub}
        onChange={(id) => setSub(id as MatchSubId)}
        ariaLabel="Matching sections"
      />

      <div role="tabpanel" id="tabpanel-match-try" aria-labelledby="tab-match-try" hidden={sub !== 'match-try'}>
        <TryQuestionCard />
      </div>

      <div role="tabpanel" id="tabpanel-match-index" aria-labelledby="tab-match-index" hidden={sub !== 'match-index'}>
        <MatchingIndexPanel />
      </div>

      <div role="tabpanel" id="tabpanel-match-learned" aria-labelledby="tab-match-learned" hidden={sub !== 'match-learned'}>
        <LearnedWordingsSection onChanged={onChanged} />
      </div>
    </div>
  );
}

function MatchingIndexPanel() {
  const [status, setStatus] = useState<PageStatus>('loading');
  const [error, setError] = useState<string | null>(null);
  const [semantic, setSemantic] = useState<SemanticStatus | null>(null);
  const [refreshing, setRefreshing] = useState(false);
  const [busy, setBusy] = useState<'build' | 'calibrate' | 'repair' | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [confirmRebuild, setConfirmRebuild] = useState(false);
  const [calibration, setCalibration] = useState<SemanticCalibration | null>(null);
  const otherStoresHeadingId = useId();

  const load = useCallback(async (silent = false) => {
    if (silent) {
      setRefreshing(true);
    } else {
      setStatus('loading');
      setError(null);
    }
    try {
      setSemantic(await fetchSemanticStatus());
      setStatus('success');
    } catch (err) {
      // A failed in-place refresh keeps the status already on screen.
      if (silent) {
        setActionError(errorText(err, 'Could not refresh the index status.'));
      } else {
        setError(errorText(err, 'Could not read the matching status.'));
        setStatus('error');
      }
    } finally {
      setRefreshing(false);
    }
  }, []);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void load();
  }, [load]);

  const buildMissing = async () => {
    setBusy('build');
    setActionError(null);
    setNotice(null);
    try {
      setNotice(rebuildNotice(await rebuildSemanticIndex(false)));
    } catch (err) {
      setActionError(errorText(err, 'Could not start the build.'));
    } finally {
      setBusy(null);
    }
  };

  const reembedNow = async () => {
    setBusy('repair');
    setActionError(null);
    setNotice(null);
    try {
      setNotice(repairNotice(await startEmbeddingRepair()));
    } catch (err) {
      setActionError(
        isApiError(err) && err.code === 'no_semantic_provider'
          ? 'No embedding provider is configured, so there is nothing to re-embed with. Configure one, then try again.'
          : errorText(err, 'Could not start re-embedding.'),
      );
    } finally {
      setBusy(null);
    }
  };

  const calibrate = async () => {
    setBusy('calibrate');
    setActionError(null);
    try {
      setCalibration(await calibrateSemanticIndex());
    } catch (err) {
      setActionError(errorText(err, 'Could not calibrate the index.'));
    } finally {
      setBusy(null);
    }
  };

  // These come from newer API builds; an older API simply omits them and the rows and notices stay hidden.
  const vectors = semantic?.knowledgeVectors ?? null;
  const embeddingCalls = semantic?.embeddingCalls30d ?? null;
  const embeddingRefused = Boolean(semantic?.providerConfigured && embeddingCalls && embeddingCalls.success === 0);
  const otherStores = semantic?.otherEmbeddingStores ?? null;
  const otherStoresPending = otherStores
    ? [otherStores.codebase, otherStores.writingScenarios, otherStores.recordings].some((store) => store.pending > 0)
    : false;

  const thresholdColumns: Column<ThresholdRow>[] = [
    {
      key: 'label',
      header: 'Setting',
      render: (row) => <span className="text-sm font-medium text-admin-fg-strong">{row.label}</span>,
    },
    {
      key: 'value',
      header: 'Value',
      render: (row) => (
        <span className="tabular-nums text-admin-fg-strong">
          {fmtThreshold(semantic?.thresholds?.[row.key], row.integer)}
        </span>
      ),
    },
    {
      key: 'meaning',
      header: 'What it does',
      render: (row) => (
        <span className="block max-w-xl whitespace-normal text-xs text-admin-fg-muted">{row.meaning}</span>
      ),
    },
  ];

  return (
    <div className="space-y-4">
      {notice && (
        <InlineNotice
          message={notice}
          onDismiss={() => setNotice(null)}
          action={(
            <Button
              variant="outline"
              size="sm"
              loading={refreshing}
              startIcon={<RotateCcw className="h-4 w-4" />}
              onClick={() => void load(true)}
            >
              Refresh
            </Button>
          )}
        />
      )}

      <AsyncStateWrapper
        status={status}
        onRetry={() => void load()}
        errorMessage={error ?? undefined}
      >
        {semantic && (
          <div className="space-y-4">
            <KpiStrip>
              <KpiTile label="Wordings indexed" value={fmtInt(semantic.wordings)} size="sm" />
              <KpiTile label="Intents indexed" value={fmtInt(semantic.intents)} size="sm" />
              <KpiTile
                label="Missing"
                value={fmtInt(semantic.missing)}
                tone={semantic.missing > 0 ? 'warning' : 'success'}
                size="sm"
              />
              {embeddingCalls && (
                <KpiTile
                  label="Embed calls, 30 days"
                  value={fmtInt(embeddingCalls.success)}
                  tone={embeddingCalls.failed > 0 ? 'warning' : 'default'}
                  hint={`${fmtInt(embeddingCalls.failed)} failed`}
                  size="sm"
                />
              )}
            </KpiStrip>

            <div className="grid gap-4 lg:grid-cols-2">
              <Card>
                <CardHeader>
                  <CardTitle className="text-sm">Embedding index</CardTitle>
                </CardHeader>
                <CardContent className="space-y-3">
                  <div className="flex flex-wrap items-center gap-2">
                    <Badge variant={semantic.ready ? 'success' : 'warning'} intensity="tinted" size="sm">
                      {semantic.ready ? 'Ready' : 'Not ready'}
                    </Badge>
                    <Badge variant={semantic.providerConfigured ? 'success' : 'warning'} intensity="tinted" size="sm">
                      {semantic.providerConfigured ? 'Provider configured' : 'No provider configured'}
                    </Badge>
                  </div>

                  {!semantic.providerConfigured && (
                    <div
                      role="alert"
                      className="flex items-start gap-2 rounded-admin border border-admin-border bg-admin-bg-subtle px-3 py-2 text-xs text-admin-fg-strong"
                    >
                      <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0 text-amber-700 dark:text-amber-300" aria-hidden="true" />
                      <p>
                        No embedding provider: the similarity stage is inactive. Fixed vocabulary and the Sami model
                        fallback still run.
                      </p>
                    </div>
                  )}

                  {embeddingRefused && (
                    <InlineNotice
                      tone="warning"
                      message="No embedding call has succeeded in 30 days: the embedding path is probably being refused (Sami query bank doc, section 3A)."
                    />
                  )}

                  {vectors && vectors.unverified > 0 && (
                    <InlineNotice
                      tone="info"
                      message={`${fmtInt(vectors.unverified)} of ${fmtInt(vectors.chunks)} knowledge chunks await re-embedding; repair runs every 10 minutes.`}
                    />
                  )}

                  <dl className="space-y-1 text-xs">
                    <DetailRow label="Embedding model">
                      <span className="font-mono">{semantic.modelId ?? '—'}</span>
                    </DetailRow>
                    <DetailRow label="Loaded">{fmtTimestamp(semantic.loadedAt)}</DetailRow>
                    {vectors && (
                      <DetailRow label="Knowledge index vectors">
                        {fmtInt(vectors.semantic)} of {fmtInt(vectors.chunks)} semantic
                        <span className="block text-admin-fg-muted">
                          <span className={vectors.unverified > 0 ? 'text-amber-700 dark:text-amber-300' : undefined}>
                            {fmtInt(vectors.unverified)} unverified
                          </span>
                          {' · '}
                          {fmtInt(vectors.withoutVector)} without vector
                        </span>
                        {vectors.label && <span className="block text-admin-fg-muted">{vectors.label}</span>}
                      </DetailRow>
                    )}
                  </dl>

                  {otherStores && (
                    <section
                      aria-labelledby={otherStoresHeadingId}
                      className="space-y-2 border-t border-admin-border pt-3"
                    >
                      <div>
                        <h3 id={otherStoresHeadingId} className="text-xs font-semibold text-admin-fg-strong">
                          Other embedding stores
                        </h3>
                        {otherStores.label && <p className="text-xs text-admin-fg-muted">{otherStores.label}</p>}
                      </div>
                      <dl className="space-y-1 text-xs">
                        <DetailRow label="Admin assistant codebase index">
                          <EmbeddingStoreSummary counts={otherStores.codebase} />
                        </DetailRow>
                        <DetailRow label="Writing scenario exemplars">
                          <EmbeddingStoreSummary counts={otherStores.writingScenarios} />
                        </DetailRow>
                        <DetailRow label="Live-class recording chunks">
                          <EmbeddingStoreSummary counts={otherStores.recordings} />
                        </DetailRow>
                      </dl>
                      {otherStoresPending && semantic.providerConfigured && (
                        <InlineNotice
                          tone="info"
                          message="Re-embedding runs every 10 minutes; Re-embed now starts a pass at once."
                        />
                      )}
                    </section>
                  )}

                  {semantic.lastError ? (
                    <p className="break-words text-xs text-red-700 dark:text-red-300">
                      Last error: {semantic.lastError}
                    </p>
                  ) : (
                    <p className="text-xs text-admin-fg-muted">No error recorded.</p>
                  )}
                </CardContent>
              </Card>

              <Card>
                <CardHeader>
                  <CardTitle className="flex items-center gap-1 text-sm">
                    Maintain
                    <InfoTip label="About index maintenance" className="h-7 w-7">
                      Builds run in the background on the server. Build missing embeds only wordings with no vector
                      yet; Rebuild all re-embeds every one. Re-embed now runs the background pass at once: knowledge
                      chunks, codebase index, Writing scenario exemplars and recording chunks. Calibrate scores the
                      index against past learner wordings.
                    </InfoTip>
                  </CardTitle>
                </CardHeader>
                <CardContent className="space-y-3">
                  <div className="flex flex-wrap gap-2">
                    <Button
                      size="md"
                      loading={busy === 'build'}
                      disabled={busy !== null || !semantic.providerConfigured}
                      startIcon={<Database className="h-4 w-4" />}
                      onClick={() => void buildMissing()}
                    >
                      Build missing
                    </Button>
                    <Button
                      size="md"
                      variant="outline"
                      disabled={busy !== null || !semantic.providerConfigured}
                      startIcon={<RefreshCw className="h-4 w-4" />}
                      onClick={() => setConfirmRebuild(true)}
                    >
                      Rebuild all
                    </Button>
                    <Button
                      size="md"
                      variant="outline"
                      loading={busy === 'repair'}
                      loadingText="Starting…"
                      disabled={busy !== null || !semantic.providerConfigured}
                      startIcon={<Play className="h-4 w-4" />}
                      onClick={() => void reembedNow()}
                    >
                      Re-embed now
                    </Button>
                    <Button
                      size="md"
                      variant="outline"
                      loading={busy === 'calibrate'}
                      loadingText="Calibrating…"
                      disabled={busy !== null}
                      startIcon={<Gauge className="h-4 w-4" />}
                      onClick={() => void calibrate()}
                    >
                      Calibrate
                    </Button>
                    <Button
                      size="md"
                      variant="ghost"
                      loading={refreshing}
                      startIcon={<RotateCcw className="h-4 w-4" />}
                      onClick={() => void load(true)}
                    >
                      Refresh
                    </Button>
                  </div>
                  {!semantic.providerConfigured && (
                    <p className="text-xs text-admin-fg-muted">
                      Build buttons are off until an embedding provider is configured.
                    </p>
                  )}
                  {actionError && (
                    <p role="alert" className="break-words text-xs text-red-700 dark:text-red-300">{actionError}</p>
                  )}
                </CardContent>
              </Card>
            </div>

            <Card>
              <CardHeader>
                <CardTitle className="flex items-center gap-1 text-sm">
                  Thresholds
                  <InfoTip label="About matching thresholds" className="h-7 w-7">
                    Read-only: the API fixes these values. Calibrate shows what each accept score would have done on
                    past learner wordings.
                  </InfoTip>
                </CardTitle>
              </CardHeader>
              <CardContent className="p-0 pt-0">
                <DataTable
                  columns={thresholdColumns}
                  data={THRESHOLD_ROWS}
                  keyExtractor={(row) => row.key}
                  emptyMessage="No threshold was reported."
                  aria-label="Matching thresholds"
                />
              </CardContent>
            </Card>

            {calibration && <CalibrationCard calibration={calibration} />}
          </div>
        )}
      </AsyncStateWrapper>

      {confirmRebuild && semantic && (
        <RebuildAllModal
          wordings={semantic.wordings}
          onClose={() => setConfirmRebuild(false)}
          onStarted={(result) => {
            setConfirmRebuild(false);
            setActionError(null);
            setNotice(rebuildNotice(result));
          }}
        />
      )}
    </div>
  );
}

function CalibrationCard({ calibration }: { calibration: SemanticCalibration }) {
  const sameThreshold = (a: number, b: number) => Math.abs(a - b) < 0.005;
  const recommended = calibration.recommendedThreshold;
  // The table steps in 0.05; the live accept score (0.72) rarely lands on a row, so the
  // row marked "at current setting" is the highest threshold not above it.
  const currentThreshold = calibration.rows
    .map((row) => row.threshold)
    .filter((threshold) => threshold <= calibration.acceptScore + 0.0001)
    .reduce<number | null>((best, threshold) => (best === null || threshold > best ? threshold : best), null);

  const columns: Column<SemanticCalibrationRow>[] = [
    {
      key: 'threshold',
      header: 'Threshold',
      render: (row) => {
        const current = currentThreshold !== null && sameThreshold(row.threshold, currentThreshold);
        const suggested = recommended !== null && sameThreshold(row.threshold, recommended);
        return (
          <div className="flex flex-wrap items-center gap-1.5">
            <span className={`tabular-nums text-admin-fg-strong ${current ? 'font-semibold' : ''}`}>
              {row.threshold.toFixed(2)}
            </span>
            {current && <Badge variant="primary" intensity="tinted" size="sm">At current setting</Badge>}
            {suggested && <Badge variant="success" intensity="tinted" size="sm">Recommended</Badge>}
          </div>
        );
      },
    },
    {
      key: 'accepted',
      header: 'Accepted',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtInt(row.accepted)}</span>,
    },
    {
      key: 'coverage',
      header: 'Coverage',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtShare(row.coverage, 1)}</span>,
    },
    {
      key: 'precision',
      header: 'Precision',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtShare(row.precision, 1)}</span>,
    },
  ];

  return (
    <Card>
      <CardHeader>
        <CardTitle className="flex items-center gap-1 text-sm">
          Calibration
          <InfoTip label="About calibration" className="h-7 w-7">
            Precision: share of accepted wordings that resolved to the right intent. Coverage: share of all scored
            wordings the score accepts without asking the model.
          </InfoTip>
        </CardTitle>
      </CardHeader>
      <CardContent className="space-y-2 p-0 pt-0">
        <p className="px-4 text-xs text-admin-fg-strong sm:px-5">
          {fmtInt(calibration.samples)} past wordings, accept margin {calibration.margin.toFixed(2)}. Accepting at{' '}
          {calibration.acceptScore.toFixed(2)}.{' '}
          {recommended !== null
            ? `Recommended: ${recommended.toFixed(2)}.`
            : 'Not enough high-precision wordings to recommend a score yet.'}
        </p>
        <DataTable
          columns={columns}
          data={calibration.rows}
          keyExtractor={(row) => String(row.threshold)}
          emptyMessage="No calibration row was returned."
          aria-label="Calibration by accept score"
        />
      </CardContent>
    </Card>
  );
}

function RebuildAllModal({
  wordings,
  onClose,
  onStarted,
}: {
  wordings: number;
  onClose: () => void;
  onStarted: (result: SemanticRebuildResult) => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const confirm = async () => {
    setBusy(true);
    setError(null);
    try {
      onStarted(await rebuildSemanticIndex(true));
    } catch (err) {
      setError(errorText(err, 'Could not start the rebuild.'));
      setBusy(false);
    }
  };

  return (
    <Modal open onClose={onClose} title="Rebuild the whole index">
      <div className="space-y-4">
        <p className="text-sm text-admin-fg-strong">
          Re-embed all <span className="font-semibold tabular-nums">{fmtInt(wordings)}</span> wordings?
        </p>
        <p className="text-xs text-admin-fg-muted">
          Every wording goes to the embedding provider again: it takes a while, uses provider calls and runs in the
          background. Use it after the embedding model changes; Build missing is enough for new wordings.
        </p>
        {error && <p role="alert" className="break-words text-xs text-red-700 dark:text-red-300">{error}</p>}
        <div className="flex justify-end gap-2">
          <Button variant="ghost" size="sm" onClick={onClose}>Cancel</Button>
          <Button size="sm" loading={busy} onClick={() => void confirm()}>
            Rebuild all
          </Button>
        </div>
      </div>
    </Modal>
  );
}

function LearnedWordingsSection({ onChanged }: { onChanged: (message: string) => void }) {
  const [filter, setFilter] = useState<LearnedWordingFilter>('active');
  const [status, setStatus] = useState<PageStatus>('loading');
  const [error, setError] = useState<string | null>(null);
  const [items, setItems] = useState<LearnedWording[]>([]);
  const [refreshing, setRefreshing] = useState(false);
  const [busyId, setBusyId] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [rejecting, setRejecting] = useState<LearnedWording | null>(null);

  // Only the latest request may write its result: switching the filter quickly must not let an
  // older, slower response overwrite the rows of the newer one.
  const requestRef = useRef(0);

  const load = useCallback(async (silent = false) => {
    const request = ++requestRef.current;
    if (silent) {
      setRefreshing(true);
    } else {
      setStatus('loading');
      setError(null);
    }
    try {
      const data = await fetchLearnedWordings(filter);
      if (request !== requestRef.current) return;
      setItems(data.items);
      setStatus('success');
    } catch (err) {
      if (request !== requestRef.current) return;
      // A failed in-place refresh keeps the rows already on screen.
      if (silent) {
        setActionError(errorText(err, 'Could not refresh the list. The rows shown are the last ones read.'));
      } else {
        setError(errorText(err, 'Could not read the learned wordings.'));
        setStatus('error');
      }
    } finally {
      if (request === requestRef.current) setRefreshing(false);
    }
  }, [filter]);

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    void load();
  }, [load]);

  const promote = async (row: LearnedWording) => {
    setBusyId(row.id);
    setActionError(null);
    try {
      await promoteLearnedWording(row.id);
      onChanged(`Promoted "${clipText(row.text)}" to the registry under ${learnedIntentLabel(row)}.`);
      void load(true);
    } catch (err) {
      setActionError(errorText(err, 'Could not promote that wording.'));
    } finally {
      setBusyId(null);
    }
  };

  const columns: Column<LearnedWording>[] = [
    {
      key: 'text',
      header: 'Wording',
      render: (row) => (
        <div className="min-w-0">
          <span className="block max-w-md whitespace-normal break-words text-sm text-admin-fg-strong">{row.text}</span>
          <RowMore>
            <p>
              <span className="font-medium text-admin-fg-strong">Method:</span> {capitalise(row.method)}
            </p>
            <p>
              <span className="font-medium text-admin-fg-strong">Score:</span>{' '}
              <span className="tabular-nums">{row.score.toFixed(2)}</span>
            </p>
          </RowMore>
        </div>
      ),
    },
    {
      key: 'intent',
      header: 'Mapped intent',
      render: (row) => (
        <div className="min-w-0 text-xs">
          <p className="font-semibold text-admin-fg-strong">
            {typeof row.intentNumber === 'number' ? `#${row.intentNumber} · ` : ''}
            <span className="font-mono">{row.intentId}</span>
          </p>
          {row.question && (
            <p className="max-w-xs truncate text-admin-fg-muted" title={row.question}>{row.question}</p>
          )}
        </div>
      ),
    },
    {
      key: 'hits',
      header: 'Hits',
      render: (row) => <span className="tabular-nums text-admin-fg-strong">{fmtInt(row.hits)}</span>,
    },
    {
      key: 'status',
      header: 'Status',
      render: (row) => (
        <Badge variant={LEARNED_STATUS_TONE[row.status] ?? 'default'} intensity="tinted" size="sm">
          {capitalise(row.status)}
        </Badge>
      ),
    },
    {
      key: 'lastUsedAt',
      header: 'Last used',
      render: (row) => <span className="text-xs text-admin-fg-muted">{fmtTimestamp(row.lastUsedAt)}</span>,
    },
    {
      key: 'actions',
      header: 'Actions',
      render: (row) => {
        const busy = busyId === row.id;
        return (
          <div className="flex items-center gap-1">
            <Button
              variant="ghost"
              size="sm"
              className="h-7 px-2 text-xs"
              disabled={busy || row.status === 'promoted'}
              onClick={() => void promote(row)}
              aria-label={`Promote wording to the registry: ${row.text}`}
            >
              Promote
            </Button>
            <Button
              variant="ghost"
              size="sm"
              className="h-7 px-2 text-xs"
              disabled={busy || row.status === 'rejected'}
              onClick={() => setRejecting(row)}
              aria-label={`Reject wording: ${row.text}`}
            >
              Reject
            </Button>
          </div>
        );
      },
    },
  ];

  return (
    <Card>
      <CardHeader>
        <CardTitle className="text-sm">Learned wordings</CardTitle>
      </CardHeader>
      <CardContent className="space-y-4">
        <div className="flex flex-wrap items-end justify-between gap-3">
          <div className="flex items-end gap-2">
            <NativeSelect
              label="Status"
              value={filter}
              onChange={(event) => setFilter(event.target.value as LearnedWordingFilter)}
              options={LEARNED_FILTER_OPTIONS}
              wrapperClassName="w-48"
            />
            <Button
              variant="outline"
              size="md"
              loading={refreshing}
              startIcon={<RotateCcw className="h-4 w-4" />}
              onClick={() => void load(true)}
            >
              Refresh
            </Button>
          </div>
          <InfoTip label="About learned wordings">
            Active wordings are remembered answers: the next learner who asks the same thing is answered without
            running the matcher again. A wording that keeps resolving with no wrong-link report is promoted to the
            registry automatically. Promote one by hand once checked, or reject one that points to the wrong place.
          </InfoTip>
        </div>

        {actionError && (
          <p role="alert" className="break-words text-xs text-red-700 dark:text-red-300">{actionError}</p>
        )}

        <AsyncStateWrapper
          status={status}
          onRetry={() => void load()}
          errorMessage={error ?? undefined}
        >
          <div className="space-y-4">
            <KpiStrip>
              <KpiTile
                label="Active"
                value={fmtInt(items.filter((item) => item.status === 'active').length)}
                tone="info"
                hint="In this view"
                size="sm"
              />
              <KpiTile
                label="Promoted"
                value={fmtInt(items.filter((item) => item.status === 'promoted').length)}
                tone="success"
                hint="In this view"
                size="sm"
              />
              <KpiTile
                label="Rejected"
                value={fmtInt(items.filter((item) => item.status === 'rejected').length)}
                hint="In this view"
                size="sm"
              />
            </KpiStrip>

            <DataTable
              columns={columns}
              data={items}
              keyExtractor={(row) => row.id}
              emptyMessage={filter === 'all' ? 'No wording has been learned yet.' : `No ${filter} learned wording.`}
              aria-label="Learned wordings"
            />
          </div>
        </AsyncStateWrapper>
      </CardContent>

      {rejecting && (
        <RejectWordingModal
          key={rejecting.id}
          item={rejecting}
          onClose={() => setRejecting(null)}
          onRejected={(message) => {
            setRejecting(null);
            onChanged(message);
            void load(true);
          }}
        />
      )}
    </Card>
  );
}

function RejectWordingModal({
  item,
  onClose,
  onRejected,
}: {
  item: LearnedWording;
  onClose: () => void;
  onRejected: (message: string) => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const confirm = async () => {
    setBusy(true);
    setError(null);
    try {
      await rejectLearnedWording(item.id);
      onRejected(`Rejected "${clipText(item.text)}". Sami no longer resolves it to ${learnedIntentLabel(item)}.`);
    } catch (err) {
      setError(errorText(err, 'Could not reject that wording.'));
      setBusy(false);
    }
  };

  return (
    <Modal open onClose={onClose} title="Reject remembered wording">
      <div className="space-y-4">
        <p className="text-sm text-admin-fg-strong">Reject this wording?</p>
        <dl className="space-y-1 text-xs">
          <DetailRow label="Wording">{item.text}</DetailRow>
          <DetailRow label="Mapped to"><span className="font-mono">{learnedIntentLabel(item)}</span></DetailRow>
          <DetailRow label="Resolved">
            {fmtInt(item.hits)} {item.hits === 1 ? 'time' : 'times'} by {item.method}, score {item.score.toFixed(2)}
          </DetailRow>
        </dl>
        <p className="text-xs text-admin-fg-muted">
          Sami stops resolving this wording to that intent. It stays on file under Rejected.
        </p>
        {error && <p role="alert" className="break-words text-xs text-red-700 dark:text-red-300">{error}</p>}
        <div className="flex justify-end gap-2">
          <Button variant="ghost" size="sm" onClick={onClose}>Cancel</Button>
          <Button variant="destructive" size="sm" loading={busy} onClick={() => void confirm()}>
            Reject wording
          </Button>
        </div>
      </div>
    </Modal>
  );
}

// ═════════════════════════════════════════════════════════════════════════
// Self-check
// ═════════════════════════════════════════════════════════════════════════

function SelfCheckPanel() {
  const [running, setRunning] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [report, setReport] = useState<NavigationSelfCheckReport | null>(null);

  const run = async () => {
    setRunning(true);
    setError(null);
    try {
      setReport(await runNavigationSelfCheck());
    } catch (err) {
      setError(errorText(err, 'The self-check could not run.'));
    } finally {
      setRunning(false);
    }
  };

  return (
    <div className="space-y-4">
      <Card>
        <CardContent className="space-y-3 pt-4 sm:pt-5">
          <div className="flex flex-wrap items-center gap-2">
            <Button
              size="md"
              loading={running}
              loadingText="Running…"
              startIcon={<Play className="h-4 w-4" />}
              onClick={() => void run()}
            >
              Run regression pack
            </Button>
            <InfoTip label="About the self-check">
              On demand, admin-only, runs on the server, never in CI. Replays the golden question pack through the live
              matcher and checks every route against the deployed build. Calls no AI provider. A run records when and
              against which build each route was confirmed.
            </InfoTip>
          </div>
          {error && <p role="alert" className="text-xs text-red-700 dark:text-red-300">{error}</p>}
        </CardContent>
      </Card>

      {report && (
        <>
          <div className="flex flex-wrap items-center gap-3">
            <Badge variant={report.passed ? 'success' : 'danger'} intensity="tinted" size="md">
              {report.passed ? 'Passed' : 'Failed'}
            </Badge>
            <span className="text-sm tabular-nums text-admin-fg-strong">
              {fmtInt(report.checks)} checks · {fmtInt(report.failed)} failed · {fmtInt(report.verifiedResources)} routes confirmed
            </span>
            <span className="text-xs text-admin-fg-muted">Ran {fmtTimestamp(report.ranAt)}</span>
          </div>

          <div className="space-y-3">
            {report.sections.map((section) => (
              <details
                key={section.name}
                open={section.failed > 0}
                className="rounded-admin border border-admin-border bg-admin-bg-surface"
              >
                <summary className="flex cursor-pointer flex-wrap items-center justify-between gap-2 px-4 py-3 text-sm font-semibold text-admin-fg-strong">
                  <span className="flex items-center gap-2">
                    <ListChecks className="h-4 w-4 text-admin-fg-muted" aria-hidden="true" />
                    {section.name}
                  </span>
                  <Badge variant={section.failed > 0 ? 'danger' : 'success'} intensity="tinted" size="sm">
                    {section.failed > 0
                      ? `${fmtInt(section.failed)} failed of ${fmtInt(section.checks.length)}`
                      : `${fmtInt(section.checks.length)} passed`}
                  </Badge>
                </summary>
                <ul className="divide-y divide-admin-border border-t border-admin-border">
                  {section.checks.map((check) => (
                    <li key={check.id} className="flex items-start gap-2 px-4 py-2 text-xs">
                      {check.ok ? (
                        <CheckCircle2 className="mt-0.5 h-3.5 w-3.5 shrink-0 text-emerald-700 dark:text-emerald-300" aria-label="Passed" />
                      ) : (
                        <XCircle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-red-700 dark:text-red-300" aria-label="Failed" />
                      )}
                      <div className="min-w-0">
                        <p className={check.ok ? 'text-admin-fg-strong' : 'font-medium text-red-700 dark:text-red-300'}>
                          {check.label}
                        </p>
                        {check.detail && (
                          <p className="mt-0.5 whitespace-pre-wrap break-words text-admin-fg-muted">{check.detail}</p>
                        )}
                      </div>
                    </li>
                  ))}
                </ul>
              </details>
            ))}
          </div>
        </>
      )}
    </div>
  );
}
