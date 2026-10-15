'use client';

import { useState } from 'react';
import { ClipboardCheck, ShieldCheck } from 'lucide-react';
import { AdminOperationsLayout } from '@/components/admin/layout/admin-operations-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import {
  fetchUltimateReadiness,
  type UltimateReadinessReport,
  type UltimateReadinessStatus,
} from '@/lib/api/ultimate-readiness';

function StatusBadge({ status }: { status: UltimateReadinessStatus }) {
  if (status === 'PASS') return <Badge variant="success">PASS</Badge>;
  if (status === 'WARN') return <Badge variant="warning">WARN</Badge>;
  return <Badge variant="danger">FAIL</Badge>;
}

/**
 * Ultimate OET Course readiness: one PASS / WARN / FAIL list per profession, read live from production content and
 * configuration. On-demand and read-only (no write, no AI call, never CI); it reports what is missing and never
 * invents or copies content.
 */
export default function UltimateReadinessPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const [report, setReport] = useState<UltimateReadinessReport | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function run() {
    setBusy(true);
    setError(null);
    try {
      setReport(await fetchUltimateReadiness());
    } catch (e) {
      setError(e instanceof Error ? e.message : 'The readiness check could not run.');
    } finally {
      setBusy(false);
    }
  }

  if (!isAuthenticated || role !== 'admin') {
    return (
      <div className="mx-auto max-w-3xl py-12">
        <EmptyState illustration={<ShieldCheck className="w-8 h-8" />} title="Admin access required" description="Sign in with an admin account to view this page." />
      </div>
    );
  }

  return (
    <AdminOperationsLayout
      title="Ultimate OET Course readiness"
      description="Live PASS / WARN / FAIL per profession: plan, Full Course content, video scope, papers, Writing and Speaking banks, rulebooks and TutorBook. Read-only."
      breadcrumbs={[{ label: 'Admin', href: '/admin' }, { label: 'Ultimate readiness' }]}
      primaryGrid={
        <>
          <Card>
            <CardHeader>
              <CardTitle>Run the check</CardTitle>
              <CardDescription>
                Reads production data the way the candidate pages do. Nothing is written and no AI provider is called.
              </CardDescription>
            </CardHeader>
            <CardContent className="space-y-3 text-sm">
              <Button variant="outline" size="sm" disabled={busy} onClick={() => void run()}>
                <ClipboardCheck className="h-4 w-4" aria-hidden="true" />
                {busy ? 'Checking...' : 'Run readiness check'}
              </Button>
              {error ? <p role="alert" className="text-admin-danger">{error}</p> : null}
              {report ? (
                <p className="text-admin-fg-muted">
                  Generated {new Date(report.generatedAt).toLocaleString()}. Overall: <StatusBadge status={report.overall} />
                </p>
              ) : null}
            </CardContent>
          </Card>

          {report?.professions.map((p) => (
            <Card key={p.planCode} className="mt-4">
              <CardHeader>
                <CardTitle className="flex items-center gap-2">
                  {p.label} <span className="text-xs font-normal text-admin-fg-muted">{p.planCode}</span>
                  <StatusBadge status={p.overall} />
                </CardTitle>
              </CardHeader>
              <CardContent>
                <ul className="space-y-2 text-sm">
                  {p.checks.map((c) => (
                    <li key={c.id} className="flex flex-wrap items-start gap-2">
                      <StatusBadge status={c.status} />
                      <span className="min-w-0 flex-1 text-admin-fg-default">
                        {c.label}
                        <span className="block text-admin-fg-muted">{c.detail}</span>
                      </span>
                    </li>
                  ))}
                </ul>
              </CardContent>
            </Card>
          ))}
        </>
      }
    />
  );
}
