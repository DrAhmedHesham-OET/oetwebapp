'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { Coins, Wallet, AlertOctagon } from 'lucide-react';

import { analytics } from '@/lib/analytics';
import { apiClient } from '@/lib/api';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';

import { AdminOperationsLayout } from '@/components/admin/layout/admin-operations-layout';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Badge } from '@/components/admin/ui/badge';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { Button } from '@/components/admin/ui/button';

interface CreditPolicy {
  policy: {
    expiryDays: number;
    expiryEnabled: boolean;
    rolloverEnabled: boolean;
    rolloverPercentage: number;
    refundOnFailedReview: boolean;
    refundOnCancelledReview: boolean;
    proRataOnDowngrade: boolean;
    minimumCreditPurchase: number;
    maximumCreditBalance: number;
  };
  systemStats: {
    totalCreditsInCirculation: number;
    walletsWithCredits: number;
    last30DaysTransactions: { type: string; count: number; totalAmount: number }[];
  };
  notes: string[];
}

const apiRequest = apiClient.request;

export default function CreditLifecyclePage() {
  useAdminAuth();
  const [data, setData] = useState<CreditPolicy | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    analytics.track('admin_credit_lifecycle_viewed');
    apiRequest<CreditPolicy>('/v1/admin/credit-lifecycle')
      .then(setData)
      .catch((e) =>
        setError(e instanceof Error ? e.message : 'Failed to load credit lifecycle data'),
      )
      .finally(() => setLoading(false));
  }, []);

  return (
    <AdminOperationsLayout
      title="Credit lifecycle policy"
      description="Credit expiry and refund rules, and credits in circulation."
      breadcrumbs={[
        { label: 'Admin', href: '/admin' },
        { label: 'Credit lifecycle' },
      ]}
    >
      {loading ? (
        <div className="space-y-4">
          {Array.from({ length: 3 }).map((_, i) => (
            <Skeleton key={i} className="h-32 rounded-admin" />
          ))}
        </div>
      ) : error ? (
        <Card>
          <CardContent>
            <EmptyState
              variant="error"
              size="lg"
              illustration={<AlertOctagon aria-hidden="true" />}
              title="Unable to load credit policy"
              description={error}
            />
          </CardContent>
        </Card>
      ) : data ? (
        <>
          <Card>
            <CardHeader>
              <CardTitle>Current policy</CardTitle>
            </CardHeader>
            <CardContent>
              <div className="grid grid-cols-2 gap-4 md:grid-cols-3">
                <PolicyStat
                  label="Credit expiry"
                  value={data.policy.expiryEnabled ? `${data.policy.expiryDays}d` : 'Never'}
                />
                <PolicyStat
                  label="Rollover"
                  value={data.policy.rolloverEnabled ? `${data.policy.rolloverPercentage}%` : 'No'}
                />
                <PolicyBadgeStat
                  label="Refund on failed"
                  yes={data.policy.refundOnFailedReview}
                />
                <PolicyBadgeStat
                  label="Refund on cancel"
                  yes={data.policy.refundOnCancelledReview}
                />
                <PolicyBadgeStat
                  label="Pro-rata downgrade"
                  yes={data.policy.proRataOnDowngrade}
                />
                <PolicyStat
                  label="Max balance"
                  value={String(data.policy.maximumCreditBalance)}
                />
              </div>
            </CardContent>
          </Card>

          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <KpiTile
              label="Total credits in system"
              value={data.systemStats.totalCreditsInCirculation.toLocaleString()}
              tone="primary"
              icon={<Coins className="h-4 w-4" />}
            />
            <KpiTile
              label="Wallets with credits"
              value={data.systemStats.walletsWithCredits.toLocaleString()}
              tone="info"
              icon={<Wallet className="h-4 w-4" />}
            />
          </div>

          {data.systemStats.last30DaysTransactions.length > 0 && (
            <Card>
              <CardHeader>
                <CardTitle>Last 30 days by type</CardTitle>
              </CardHeader>
              <CardContent>
                <ul className="divide-y divide-admin-border">
                  {data.systemStats.last30DaysTransactions.map((t) => (
                    <li
                      key={t.type}
                      className="flex items-center justify-between py-2.5 first:pt-0 last:pb-0 text-sm"
                    >
                      <span className="capitalize text-admin-fg-default">
                        {t.type.replace(/_/g, ' ')}
                      </span>
                      <span className="text-admin-fg-muted tabular-nums">
                        {t.count} txns · {t.totalAmount} credits
                      </span>
                    </li>
                  ))}
                </ul>
              </CardContent>
            </Card>
          )}

          <Card>
            <CardHeader>
              <CardTitle>Policy notes</CardTitle>
            </CardHeader>
            <CardContent>
              <ul className="space-y-1.5">
                {data.notes.map((n, i) => (
                  <li key={i} className="text-sm text-admin-fg-muted">
                    • {n}
                  </li>
                ))}
              </ul>
            </CardContent>
          </Card>

          <BlankPaperAuditCard />
        </>
      ) : (
        <Card>
          <CardContent>
            <EmptyState size="md" title="No credit policy data" />
          </CardContent>
        </Card>
      )}
    </AdminOperationsLayout>
  );
}

function PolicyStat({ label, value }: { label: string; value: string }) {
  return (
    <div className="text-center">
      <p className="text-2xl font-bold tabular-nums tracking-tight text-admin-fg-strong">{value}</p>
      <p className="mt-1 text-xs font-semibold uppercase tracking-wider text-admin-fg-muted">
        {label}
      </p>
    </div>
  );
}

function PolicyBadgeStat({ label, yes }: { label: string; yes: boolean }) {
  return (
    <div className="text-center">
      <Badge variant={yes ? 'success' : 'default'} size="md">
        {yes ? 'Yes' : 'No'}
      </Badge>
      <p className="mt-1.5 text-xs font-semibold uppercase tracking-wider text-admin-fg-muted">
        {label}
      </p>
    </div>
  );
}

interface BlankPaperAuditSubtest {
  subtest: string;
  blankAttempts: number;
  learners: number;
  learnerPaperPairs: number;
  pairsWithPaidPaperCredit: number;
  paidCreditLaterUsedForRealAttempt: number;
  paidCreditUsedOnlyOnBlank: number;
  blankAttemptsFundedByFreePracticeUnit: number | null;
}

interface BlankPaperAudit {
  generatedAt: string;
  blankPapersCountTowardLimits: boolean;
  subtests: BlankPaperAuditSubtest[];
  creditOnlyOnBlank: {
    subtest: string;
    userId: string;
    paperId: string;
    paperTitle: string;
    blankAttempts: number;
    lastBlankAt: string | null;
  }[];
  creditOnlyOnBlankTotal: number;
  notes: string[];
}

/**
 * Management review 8 Dec 2026 (Study Plan decision 5): a read-only audit of paper credits behind blank Reading and
 * Listening papers. Runs on a click because it reads every blank attempt. It changes nothing and refunds nothing.
 */
function BlankPaperAuditCard() {
  const [audit, setAudit] = useState<BlankPaperAudit | null>(null);
  const [running, setRunning] = useState(false);
  const [auditError, setAuditError] = useState<string | null>(null);

  const run = async () => {
    setRunning(true);
    setAuditError(null);
    try {
      setAudit(await apiRequest<BlankPaperAudit>('/v1/admin/credit-lifecycle/blank-papers'));
    } catch (e) {
      setAuditError(e instanceof Error ? e.message : 'Failed to run the blank paper audit');
    } finally {
      setRunning(false);
    }
  };

  return (
    <Card>
      <CardHeader>
        <CardTitle>Blank papers and paper credits</CardTitle>
      </CardHeader>
      <CardContent className="space-y-4">
        <p className="text-sm text-admin-fg-muted">
          Read-only. Shows how many blank Reading and Listening papers used a paid paper credit, and which learners have
          used that credit only on a blank paper. Nothing is refunded: the paper can be retaken at no new charge.
        </p>
        <Button onClick={run} disabled={running} loading={running}>
          {running ? 'Running…' : audit ? 'Run again' : 'Run audit'}
        </Button>
        {auditError && <p className="text-sm text-admin-danger" role="alert">{auditError}</p>}
        {audit && (
          <div className="space-y-4" data-testid="blank-paper-audit">
            <p className="text-xs text-admin-fg-muted">
              Generated {new Date(audit.generatedAt).toLocaleString()} · blank papers count toward limits:{' '}
              {audit.blankPapersCountTowardLimits ? 'yes' : 'no'}
            </p>
            <div className="overflow-x-auto">
              <table className="w-full text-sm">
                <thead>
                  <tr className="text-left text-xs uppercase tracking-wider text-admin-fg-muted">
                    <th className="py-2 pr-4">Sub-test</th>
                    <th className="py-2 pr-4 text-right">Blank papers</th>
                    <th className="py-2 pr-4 text-right">Learners</th>
                    <th className="py-2 pr-4 text-right">Paid credit on paper</th>
                    <th className="py-2 pr-4 text-right">Later real attempt</th>
                    <th className="py-2 pr-4 text-right">Credit used only on blank</th>
                    <th className="py-2 text-right">Free practice unit</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-admin-border tabular-nums">
                  {audit.subtests.map((s) => (
                    <tr key={s.subtest}>
                      <td className="py-2 pr-4 capitalize">{s.subtest}</td>
                      <td className="py-2 pr-4 text-right">{s.blankAttempts}</td>
                      <td className="py-2 pr-4 text-right">{s.learners}</td>
                      <td className="py-2 pr-4 text-right">{s.pairsWithPaidPaperCredit}</td>
                      <td className="py-2 pr-4 text-right">{s.paidCreditLaterUsedForRealAttempt}</td>
                      <td className="py-2 pr-4 text-right">{s.paidCreditUsedOnlyOnBlank}</td>
                      <td className="py-2 text-right">{s.blankAttemptsFundedByFreePracticeUnit ?? 'n/a'}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {audit.creditOnlyOnBlank.length > 0 && (
              <div>
                <p className="mb-2 text-sm font-semibold text-admin-fg-default">
                  Credit used only on a blank paper ({audit.creditOnlyOnBlankTotal}
                  {audit.creditOnlyOnBlankTotal > audit.creditOnlyOnBlank.length
                    ? `, newest ${audit.creditOnlyOnBlank.length} shown`
                    : ''}
                  )
                </p>
                <ul className="max-h-80 divide-y divide-admin-border overflow-y-auto text-sm">
                  {audit.creditOnlyOnBlank.map((row) => (
                    <li key={`${row.subtest}:${row.userId}:${row.paperId}`} className="flex flex-wrap justify-between gap-2 py-1.5">
                      <span className="min-w-0">
                        <span className="capitalize">{row.subtest}</span> · {row.paperTitle}
                      </span>
                      <span className="text-admin-fg-muted">
                        <Link className="underline" href={`/admin/users/${encodeURIComponent(row.userId)}`} prefetch={false}>{row.userId}</Link>
                        {' · '}
                        {row.blankAttempts} blank
                      </span>
                    </li>
                  ))}
                </ul>
              </div>
            )}
            <ul className="space-y-1.5">
              {audit.notes.map((n, i) => (
                <li key={i} className="text-sm text-admin-fg-muted">• {n}</li>
              ))}
            </ul>
          </div>
        )}
      </CardContent>
    </Card>
  );
}
