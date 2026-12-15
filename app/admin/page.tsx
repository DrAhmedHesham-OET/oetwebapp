'use client';

/**
 * Admin Home: what needs attention right now, then four compact visual cards.
 * Every tile links to where it is fixed; every block shows only for roles that
 * can open its destination. Data is the single /v1/admin/dashboard payload.
 */

import { useCallback, useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import {
  AlertTriangle,
  ArrowRight,
  BellRing,
  CreditCard,
  Inbox,
  Receipt,
  RefreshCw,
  Timer,
  XCircle,
} from 'lucide-react';

import { useAuth } from '@/contexts/auth-context';
import { useAdminAlerts } from '@/hooks/use-admin-alerts';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { getAdminDashboardData } from '@/lib/admin';
import type { AdminDashboardData } from '@/lib/types/admin';

import { AdminOperationsLayout } from '@/components/admin/layout/admin-operations-layout';
import { Button } from '@/components/admin/ui/button';
import { Card, CardAction, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { TableSkeleton } from '@/components/admin/ui/skeleton';
import { RingStat, SegmentBar, Sparkline } from '@/components/admin/ui/viz';
import { HandwritingWordReviewCard } from '@/components/domain/admin/writing-paper/word-review/handwriting-word-review-card';
import { MaterialsShortFoldersAlert } from '@/components/domain/materials/admin/materials-short-folders-alert';

type FetchStatus = 'loading' | 'success' | 'error';

export default function AdminDashboardPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const { user } = useAuth();
  const [status, setStatus] = useState<FetchStatus>('loading');
  const [data, setData] = useState<AdminDashboardData | null>(null);
  const [error, setError] = useState<Error | null>(null);
  // Bumped by Refresh so the Handwriting word review card (which reads its own summary) refetches too.
  const [refreshNonce, setRefreshNonce] = useState(0);
  const requestIdRef = useRef(0);

  const loadDashboard = useCallback(async () => {
    const requestId = requestIdRef.current + 1;
    requestIdRef.current = requestId;
    setStatus('loading');
    setError(null);
    try {
      const nextData = await getAdminDashboardData();
      if (requestId !== requestIdRef.current) return;
      setData(nextData);
      setStatus('success');
    } catch (err: unknown) {
      if (requestId !== requestIdRef.current) return;
      setError(err instanceof Error ? err : new Error('Failed to load dashboard'));
      setStatus('error');
    }
  }, []);

  useEffect(() => {
    void loadDashboard();
    return () => {
      requestIdRef.current += 1;
    };
  }, [loadDashboard]);

  // Server-side enforcement lives upstream; this only avoids a wrong-role flash.
  if (!isAuthenticated || role !== 'admin') return null;

  // The word review is the owner's decision (the API answers 403 to anyone else): show it only for the explicit
  // system_admin permission rather than through hasPermission(), which treats system_admin as a pass for every check.
  const isSuperAdmin = user?.adminPermissions?.includes(AdminPermission.SystemAdmin) ?? false;

  return (
    <AdminOperationsLayout
      title="Home"
      actions={
        <Button
          size="sm"
          variant="outline"
          startIcon={<RefreshCw className="h-4 w-4" />}
          onClick={() => {
            setRefreshNonce((nonce) => nonce + 1);
            void loadDashboard();
          }}
          aria-label="Refresh dashboard data"
        >
          Refresh
        </Button>
      }
    >
      <div className="space-y-6">
        {isSuperAdmin ? <HandwritingWordReviewCard refreshKey={refreshNonce} /> : null}
        {status === 'error' && !data ? (
          <EmptyState
            variant="error"
            size="lg"
            illustration={<AlertTriangle aria-hidden="true" />}
            title="Couldn't load Home"
            description={error?.message ?? 'The dashboard service did not respond.'}
            primaryAction={{ label: 'Retry', onClick: () => void loadDashboard() }}
          />
        ) : !data ? (
          <DashboardSkeleton />
        ) : (
          <DashboardContent data={data} permissions={user?.adminPermissions} />
        )}
      </div>
    </AdminOperationsLayout>
  );
}

function DashboardSkeleton() {
  return (
    <div className="space-y-6" aria-busy="true" aria-label="Loading Home">
      <div className="grid grid-cols-2 gap-3 sm:grid-cols-3 xl:grid-cols-6">
        {Array.from({ length: 6 }).map((_, i) => (
          <KpiTile key={i} label="" value="" loading />
        ))}
      </div>
      <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-4">
        {Array.from({ length: 4 }).map((_, i) => (
          <TableSkeleton key={i} rows={3} columns={2} showHeader={false} />
        ))}
      </div>
    </div>
  );
}

function CardLink({ href, label }: { href: string; label: string }) {
  return (
    <CardAction>
      <Button asChild variant="ghost" size="sm" endIcon={<ArrowRight className="h-3.5 w-3.5" />} aria-label={label}>
        <Link href={href}>Open</Link>
      </Button>
    </CardAction>
  );
}

/** A seven-day sparkline with its total, shown under a card's main visual. */
function TrendLine({ label, values, tone }: { label: string; values: number[]; tone: 'primary' | 'success' | 'info' }) {
  if (values.length === 0) return null;
  const total = values.reduce((sum, value) => sum + value, 0);
  return (
    <div className="mt-4 border-t border-admin-border pt-3">
      <div className="flex items-baseline justify-between text-xs text-admin-fg-muted">
        <span>{label} · 7 days</span>
        <span className="font-semibold tabular-nums text-admin-fg-strong">{total.toLocaleString()}</span>
      </div>
      <Sparkline values={values} label={`${label}, last 7 days`} tone={tone} className="mt-1" />
    </div>
  );
}

const FULFILMENT_ROUTE = '/admin/billing/orders?view=orders&tab=fulfilment';
const PROOFS_ROUTE = '/admin/billing/orders?view=orders&tab=proofs';

/**
 * The prominent, actionable alert for paid orders waiting on the admin: shown on Home whenever the live count
 * is above zero, with a one-click link to the exact Orders > Fulfilment tab. The count is the server's own
 * (PendingFulfilmentQueue, the same rows the queue lists); payment proofs still awaiting review are a separate,
 * quieter line, never added to it. Clears as soon as the queue empties (the store re-reads right after each action).
 */
function PendingFulfilmentAlert({
  fulfilmentCount,
  fulfilmentRoute,
  proofCount,
  proofRoute,
}: {
  fulfilmentCount: number;
  fulfilmentRoute: string | null;
  proofCount: number;
  proofRoute: string | null;
}) {
  if (fulfilmentCount <= 0 && proofCount <= 0) return null;
  return (
    <section aria-label="Billing action required" className="space-y-2">
      {fulfilmentCount > 0 ? (
        <div
          role="status"
          aria-live="polite"
          className="flex flex-col gap-3 rounded-xl border border-[var(--admin-warning)] bg-[var(--admin-warning-tint)] p-4 sm:flex-row sm:items-center sm:justify-between"
        >
          <div className="flex items-start gap-3">
            <BellRing className="mt-0.5 h-5 w-5 shrink-0 text-[var(--admin-warning)]" aria-hidden="true" />
            <div>
              <p className="text-2xs font-semibold uppercase tracking-wide text-admin-fg-strong">
                Action required · Billing
              </p>
              <p className="text-base font-semibold text-admin-fg-strong">
                {fulfilmentCount === 1
                  ? '1 paid order awaiting fulfilment'
                  : `${fulfilmentCount.toLocaleString()} paid orders awaiting fulfilment`}
              </p>
              <p className="mt-0.5 text-sm text-admin-fg-muted">
                Payment received. {fulfilmentCount === 1 ? 'This order needs' : 'These orders need'} admin confirmation
                before the candidate&apos;s access is activated.
              </p>
            </div>
          </div>
          <Button asChild variant="primary" size="sm" endIcon={<ArrowRight className="h-3.5 w-3.5" />}>
            <Link href={fulfilmentRoute ?? FULFILMENT_ROUTE}>Review Pending Orders</Link>
          </Button>
        </div>
      ) : null}
      {proofCount > 0 ? (
        <p className="text-sm text-admin-fg-muted">
          {proofCount === 1 ? '1 payment proof is' : `${proofCount.toLocaleString()} payment proofs are`} waiting for
          review.{' '}
          <Link href={proofRoute ?? PROOFS_ROUTE} className="font-medium text-[var(--admin-primary)] underline underline-offset-2">
            Review payment proofs
          </Link>
        </p>
      ) : null}
    </section>
  );
}

function DashboardContent({
  data: d,
  permissions,
}: {
  data: AdminDashboardData;
  permissions: string[] | null | undefined;
}) {
  const { status: alertStatus, fulfilmentCount, fulfilmentRoute, proofCount, proofRoute } = useAdminAlerts();
  const can = (...required: string[]) => hasPermission(permissions, ...required);
  const showReview = can(AdminPermission.ReviewOps);
  const showBilling = can(AdminPermission.BillingRead);
  const showContent = can(AdminPermission.ContentRead);
  const showQuality = can(AdminPermission.QualityAnalytics);

  // Nothing here is a trend: these are point-in-time counts, so no "vs last period".
  const attention: React.ReactNode[] = [];
  if (showReview) {
    attention.push(
      <KpiTile
        key="overdue"
        label="Overdue"
        value={d.reviewOps.overdue.toLocaleString()}
        tone={d.reviewOps.overdue > 0 ? 'danger' : 'success'}
        icon={<Timer className="h-4 w-4" />}
        href="/admin/review-ops"
      />,
      <KpiTile
        key="backlog"
        label="Backlog"
        value={d.reviewOps.backlog.toLocaleString()}
        tone={d.reviewOps.backlog > 0 ? 'warning' : 'success'}
        icon={<Inbox className="h-4 w-4" />}
        href="/admin/review-ops"
      />,
      <KpiTile
        key="failedReviews"
        label="Failed reviews"
        value={d.reviewOps.failedReviews.toLocaleString()}
        tone={d.reviewOps.failedReviews > 0 ? 'danger' : 'success'}
        icon={<XCircle className="h-4 w-4" />}
        href="/admin/review-ops"
      />,
      // The count is all-time background-job failures, not a recent window.
      <KpiTile
        key="failedJobs"
        label="Failed jobs"
        value={d.reviewOps.failedJobs.toLocaleString()}
        hint="All time"
        tone={d.reviewOps.failedJobs > 0 ? 'warning' : 'success'}
        icon={<AlertTriangle className="h-4 w-4" />}
        href="/admin/system/health?view=alerts"
      />,
    );
  }
  if (showBilling) {
    attention.push(
      <KpiTile
        key="orders"
        label="Orders to fulfil"
        value={alertStatus === 'ready' ? fulfilmentCount.toLocaleString() : alertStatus === 'error' ? 'Unavailable' : 'Loading'}
        tone={alertStatus !== 'ready' ? 'default' : fulfilmentCount > 0 ? 'warning' : 'success'}
        icon={<Receipt className="h-4 w-4" />}
        href={fulfilmentRoute ?? FULFILMENT_ROUTE}
      />,
      <KpiTile
        key="failedInvoices"
        label="Failed invoices"
        value={d.billingRisk.failedInvoices.toLocaleString()}
        tone={d.billingRisk.failedInvoices > 0 ? 'danger' : 'success'}
        icon={<CreditCard className="h-4 w-4" />}
        href="/admin/billing"
      />,
    );
  }

  const hasAnything = attention.length > 0 || showContent || showQuality;
  const confidenceTone = d.quality.agreementRate >= 80 ? 'success' : d.quality.agreementRate >= 65 ? 'warning' : 'danger';

  if (!hasAnything) {
    return (
      <EmptyState
        title="Nothing to show here"
        description="Open a section from the menu."
      />
    );
  }

  return (
    <div className="space-y-6">
      {showContent ? <MaterialsShortFoldersAlert /> : null}

      {showBilling ? (
        <PendingFulfilmentAlert
          fulfilmentCount={fulfilmentCount}
          fulfilmentRoute={fulfilmentRoute}
          proofCount={proofCount}
          proofRoute={proofRoute}
        />
      ) : null}

      {attention.length > 0 ? (
        <section aria-label="Needs attention" className="grid grid-cols-2 gap-3 sm:grid-cols-3 xl:grid-cols-6">
          {attention}
        </section>
      ) : null}

      <div className="grid grid-cols-1 gap-4 md:grid-cols-2 xl:grid-cols-4">
        {showReview ? (
          <Card>
            <CardHeader>
              <CardTitle>Review</CardTitle>
              <CardLink href="/admin/review-ops" label="Open review queue" />
            </CardHeader>
            <CardContent>
              <SegmentBar
                emptyLabel="Queue is empty"
                segments={[
                  { label: 'Overdue', value: d.reviewOps.overdue, tone: 'danger' },
                  { label: 'Backlog', value: d.reviewOps.backlog, tone: 'warning' },
                  { label: 'In progress', value: d.reviewOps.inProgress, tone: 'info' },
                  { label: 'Failed', value: d.reviewOps.failedReviews, tone: 'default' },
                ]}
              />
              <TrendLine label="New reviews" values={d.trends.reviews} tone="primary" />
            </CardContent>
          </Card>
        ) : null}

        {showContent ? (
          <Card>
            <CardHeader>
              <CardTitle>Content</CardTitle>
              <CardLink href="/admin/content" label="Open content" />
            </CardHeader>
            <CardContent>
              <SegmentBar
                emptyLabel="No content yet"
                segments={[
                  { label: 'Published', value: d.contentHealth.published, tone: 'success' },
                  { label: 'Drafts', value: d.contentHealth.drafts, tone: 'info' },
                  { label: 'Stale drafts', value: d.contentHealth.staleDrafts, tone: 'warning' },
                  { label: 'Archived', value: d.contentHealth.archived, tone: 'default' },
                ]}
              />
            </CardContent>
          </Card>
        ) : null}

        {showBilling ? (
          <Card>
            <CardHeader>
              <CardTitle>Subscribers</CardTitle>
              <CardLink href="/admin/billing" label="Open billing" />
            </CardHeader>
            <CardContent>
              <p className="text-3xl font-bold tabular-nums tracking-tight text-admin-fg-strong">
                {d.billingRisk.activeSubscribers.toLocaleString()}
              </p>
              <p className="mt-1 text-xs text-admin-fg-muted">Active</p>
              <SegmentBar
                className="mt-4"
                emptyLabel="No open invoices"
                segments={[
                  { label: 'Failed invoices', value: d.billingRisk.failedInvoices, tone: 'danger' },
                  { label: 'Pending invoices', value: d.billingRisk.pendingInvoices, tone: 'warning' },
                  ...(d.billingRisk.legacyPlans > 0
                    ? [{ label: 'Legacy plans', value: d.billingRisk.legacyPlans, tone: 'default' as const }]
                    : []),
                ]}
              />
              <TrendLine label="New subscriptions" values={d.trends.subscriptions} tone="success" />
            </CardContent>
          </Card>
        ) : null}

        {showQuality ? (
          <Card>
            <CardHeader>
              <CardTitle>AI quality</CardTitle>
              <CardLink href="/admin/review/quality" label="Open quality analytics" />
            </CardHeader>
            <CardContent>
              <div className="flex items-center gap-4">
                <RingStat percent={d.quality.agreementRate} tone={confidenceTone} label="High-confidence evaluations" />
                <dl className="space-y-1.5 text-xs">
                  <div>
                    <dt className="text-admin-fg-muted">High confidence · 30 days</dt>
                  </div>
                  <div className="flex items-baseline gap-1.5">
                    <dd className="text-base font-semibold tabular-nums text-admin-fg-strong">
                      {d.quality.evaluationCount.toLocaleString()}
                    </dd>
                    <dt className="text-admin-fg-muted">evaluations</dt>
                  </div>
                  <div className="flex items-baseline gap-1.5">
                    <dd className="text-base font-semibold tabular-nums text-admin-fg-strong">{d.quality.avgReviewHours}h</dd>
                    <dt className="text-admin-fg-muted">avg review</dt>
                  </div>
                </dl>
              </div>
              <TrendLine label="Evaluations" values={d.trends.evaluations} tone="info" />
            </CardContent>
          </Card>
        ) : null}
      </div>
    </div>
  );
}
