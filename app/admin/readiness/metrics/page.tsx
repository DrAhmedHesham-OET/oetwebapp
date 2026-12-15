'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { AlertTriangle, Users, Activity } from 'lucide-react';
import { fetchAdminReadinessMetrics, type AdminReadinessMetrics } from '@/lib/api';
import { InlineAlert } from '@/components/ui/alert';
import { AdminOperationsLayout, KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { KpiTile } from '@/components/admin/ui/kpi-tile';

const BREADCRUMBS = [
  { label: 'Admin', href: '/admin' },
  { label: 'Readiness', href: '/admin/readiness' },
  { label: 'Platform metrics' },
];

export default function AdminReadinessMetricsPage() {
  const [data, setData] = useState<AdminReadinessMetrics | null>(null);
  const [error, setError] = useState('');

  useEffect(() => {
    let cancelled = false;
    fetchAdminReadinessMetrics()
      .then((m) => { if (!cancelled) setData(m); })
      .catch((e) => { if (!cancelled) setError(e instanceof Error ? e.message : 'Could not load metrics.'); });
    return () => { cancelled = true; };
  }, []);

  if (!data) {
    return (
      <AdminOperationsLayout
        title="Platform readiness metrics"
        breadcrumbs={BREADCRUMBS}
        eyebrow="Readiness"
        icon={<Activity className="h-5 w-5" />}
        backHref="/admin/readiness"
      >
        {error ? (
          <InlineAlert variant="error">{error}</InlineAlert>
        ) : (
          <div className="grid grid-cols-2 sm:grid-cols-4 gap-3">
            {[1, 2, 3, 4, 5, 6, 7].map(i => <Skeleton key={i} className="h-20 rounded-admin-lg" />)}
          </div>
        )}
      </AdminOperationsLayout>
    );
  }

  const total = data.learnersWithSnapshot;

  return (
    <AdminOperationsLayout
      title="Platform readiness metrics"
      description={`Snapshot generated at ${new Date(data.generatedAt).toLocaleString()} · ${total} learners with a readiness snapshot. Each learner's sub-tests are counted against their own target.`}
      breadcrumbs={BREADCRUMBS}
      eyebrow="Readiness"
      icon={<Activity className="h-5 w-5" />}
      backHref="/admin/readiness"
      kpis={(
        <KpiStrip className="lg:grid-cols-4 xl:grid-cols-7">
          <KpiTile label="Learners" value={String(total)} icon={<Users className="h-4 w-4" />} />
          <KpiTile label="2+ sub-tests below target" value={String(data.highRisk)} tone="danger" icon={<AlertTriangle className="h-4 w-4" />} />
          <KpiTile label="1 sub-test below target" value={String(data.moderateRisk)} tone="warning" />
          <KpiTile label="All targets met" value={String(data.lowRisk)} tone="success" />
          <KpiTile label="Evidence incomplete" value={String(data.unknownRisk)} />
          <KpiTile label="Intervention" value={String(data.interventionCandidates)} tone="danger" />
          <KpiTile label="Stale snapshots" value={String(data.staleSnapshots)} tone="warning" />
        </KpiStrip>
      )}
      secondaryGrid={data.interventionCandidates > 0 ? (
        <Card surface="tinted-danger">
          <CardContent className="p-4">
            <div className="flex items-start gap-3">
              <AlertTriangle className="w-5 h-5 text-admin-danger shrink-0 mt-0.5" aria-hidden="true" />
              <div>
                <p className="text-sm font-bold text-admin-fg-strong">{data.interventionCandidates} intervention candidates</p>
                <p className="text-xs text-admin-fg-muted">Learners with two or more sub-tests below their target need tutor or content team attention.</p>
                <Link href="/admin/readiness?risk=High" className="text-xs font-bold text-[var(--admin-primary)] hover:underline mt-2 inline-block">
                  View these learners →
                </Link>
              </div>
            </div>
          </CardContent>
        </Card>
      ) : undefined}
    />
  );
}
