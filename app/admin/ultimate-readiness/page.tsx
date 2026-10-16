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

          {report && report.alliedDisciplines.length > 0 ? (
            <Card className="mt-4">
              <CardHeader>
                <CardTitle>Modified Allied Health: inventory by actual profession</CardTitle>
                <CardDescription>
                  The umbrella has no generic bank. Each profession is read under its own key; only what is absent for that profession is missing.
                </CardDescription>
              </CardHeader>
              <CardContent className="overflow-x-auto">
                <table className="w-full min-w-[56rem] text-left text-sm">
                  <thead className="text-admin-fg-muted">
                    <tr>
                      <th className="py-2 pr-3">Profession</th>
                      <th className="py-2 pr-3">Writing tasks (ready / published)</th>
                      <th className="py-2 pr-3">Writing grading and rule source</th>
                      <th className="py-2 pr-3">Speaking cards</th>
                      <th className="py-2 pr-3">Materials</th>
                      <th className="py-2 pr-3">Status</th>
                      <th className="py-2">Missing</th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.alliedDisciplines.map((r) => (
                      <tr key={r.id} className="border-t border-admin-border align-top">
                        <td className="py-2 pr-3 font-medium text-admin-fg-strong">
                          {r.label}
                          <span className="block text-xs font-normal text-admin-fg-muted">{r.accountsRegistered} account(s)</span>
                        </td>
                        <td className="py-2 pr-3">{r.writingReady} / {r.writingPublished}</td>
                        <td className="py-2 pr-3">
                          {r.writingPacks} approved pack(s)
                          <span className="block text-xs text-admin-fg-muted">Writing: {r.writingRuleSource}</span>
                          <span className="block text-xs text-admin-fg-muted">Speaking: {r.speakingRuleSource}</span>
                          <span className="block text-xs text-admin-fg-muted">{r.storedKeys}</span>
                        </td>
                        <td className="py-2 pr-3">{r.speakingCards}</td>
                        <td className="py-2 pr-3">{r.materialFolders} folder(s), {r.materialFiles} file(s)</td>
                        <td className="py-2 pr-3"><StatusBadge status={r.status} /></td>
                        <td className="py-2 text-admin-fg-muted">{r.missing.length > 0 ? r.missing.join("; ") : "Nothing"}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </CardContent>
            </Card>
          ) : null}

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
