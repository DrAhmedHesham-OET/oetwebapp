'use client';

import { useState } from 'react';
import { Download, Search, ShieldCheck } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Label } from '@/components/admin/ui/label';
import { InlineAlert } from '@/components/ui/alert';
import {
  diagnoseAddonEligibility,
  runAddonEligibilitySelfCheck,
  type AddonEligibilityDiagnosis,
  type AddonEligibilityReport,
} from '@/lib/api';
import { exportToCsv } from '@/lib/csv-export';

const ADDON_CODES = [
  'addon-3-letters',
  'addon-5-letters',
  'addon-7-letters',
  'addon-10-letters',
  'addon-speaking-1session',
  'addon-speaking-2sessions',
  'tutor-book-addon',
];

function statusVariant(status: string): 'success' | 'danger' | 'default' {
  if (status === 'PASS') return 'success';
  if (status === 'FAIL') return 'danger';
  return 'default';
}

/**
 * On-demand add-on eligibility proof for the release report (owner handover 2 Nov 2026): the PASS/FAIL matrix of every live
 * product against the approved rule, and a per-learner diagnosis of why an add-on was refused. Runs only on a click.
 */
export function AddonEligibilityCheckPanel() {
  const [report, setReport] = useState<AddonEligibilityReport | null>(null);
  const [running, setRunning] = useState(false);
  const [runError, setRunError] = useState<string | null>(null);

  const [userId, setUserId] = useState('');
  const [addOnCode, setAddOnCode] = useState(ADDON_CODES[0]);
  const [diagnosis, setDiagnosis] = useState<AddonEligibilityDiagnosis | null>(null);
  const [diagnosing, setDiagnosing] = useState(false);
  const [diagnoseError, setDiagnoseError] = useState<string | null>(null);

  const run = async () => {
    setRunning(true);
    setRunError(null);
    try {
      setReport(await runAddonEligibilitySelfCheck());
    } catch (err) {
      setRunError(err instanceof Error ? err.message : 'The eligibility check could not run.');
    } finally {
      setRunning(false);
    }
  };

  const diagnose = async () => {
    if (!userId.trim()) return;
    setDiagnosing(true);
    setDiagnoseError(null);
    try {
      setDiagnosis(await diagnoseAddonEligibility(userId.trim(), addOnCode));
    } catch (err) {
      setDiagnosis(null);
      setDiagnoseError(err instanceof Error ? err.message : 'The diagnosis could not run.');
    } finally {
      setDiagnosing(false);
    }
  };

  const exportReport = () => {
    if (!report) return;
    exportToCsv(
      report.rows.map((row) => ({
        section: row.section,
        subject: row.subject,
        expected: row.expected,
        actual: row.actual,
        status: row.status,
        detail: row.detail ?? '',
      })),
      `addon-eligibility-check-${report.generatedAt.slice(0, 10)}.csv`,
    );
  };

  return (
    <Card>
      <CardContent className="space-y-6 pt-6">
        <div className="flex flex-wrap items-start justify-between gap-3">
          <div className="max-w-2xl">
            <h2 className="flex items-center gap-2 text-base font-semibold text-admin-fg-strong">
              <ShieldCheck aria-hidden className="h-4 w-4" /> Approved-rule check
            </h2>
            <p className="mt-1 text-sm text-admin-fg-muted">
              Checks every live product against the approved add-on rule (Writing 3/5/7/10, private Speaking 1/2 and the subscriber Tutor
              Book). Runs on the server when you click; it changes nothing.
            </p>
          </div>
          <div className="flex gap-2">
            <Button size="sm" onClick={run} disabled={running}>
              {running ? 'Checking…' : 'Run check'}
            </Button>
            <Button size="sm" variant="ghost" onClick={exportReport} disabled={!report} startIcon={<Download className="h-4 w-4" />}>
              Export CSV
            </Button>
          </div>
        </div>

        {runError ? <InlineAlert variant="error" title="Check failed">{runError}</InlineAlert> : null}

        {report ? (
          <div className="space-y-3">
            <div className="flex flex-wrap gap-2 text-sm">
              <Badge variant={report.failed === 0 ? 'success' : 'danger'}>
                {report.failed === 0 ? 'All checks passed' : `${report.failed} failed`}
              </Badge>
              <Badge variant="default">{report.passed} passed</Badge>
              {report.notInCatalogue > 0 ? <Badge variant="default">{report.notInCatalogue} not in this catalogue</Badge> : null}
              <span className="text-xs text-admin-fg-muted">Run {new Date(report.generatedAt).toLocaleString()}</span>
            </div>
            <div className="overflow-x-auto rounded-md border border-admin-border">
              <table className="min-w-full divide-y divide-admin-border text-sm">
                <thead className="bg-admin-bg-subtle text-left text-xs font-medium uppercase tracking-wide text-admin-fg-muted">
                  <tr>
                    <th scope="col" className="px-3 py-2">Area</th>
                    <th scope="col" className="px-3 py-2">Product</th>
                    <th scope="col" className="px-3 py-2">Expected</th>
                    <th scope="col" className="px-3 py-2">Actual</th>
                    <th scope="col" className="px-3 py-2">Result</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-admin-border">
                  {report.rows.map((row, index) => (
                    <tr key={`${row.section}-${row.subject}-${index}`}>
                      <td className="px-3 py-2 text-admin-fg-muted">{row.section}</td>
                      <td className="px-3 py-2 font-medium text-admin-fg-strong">{row.subject}</td>
                      <td className="px-3 py-2 text-admin-fg-default">{row.expected}</td>
                      <td className="px-3 py-2 text-admin-fg-default">{row.actual}</td>
                      <td className="px-3 py-2">
                        <Badge variant={statusVariant(row.status)}>{row.status === 'NOT_IN_CATALOGUE' ? 'NOT LISTED' : row.status}</Badge>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        ) : null}

        <div className="space-y-3 border-t border-admin-border pt-6">
          <div>
            <h3 className="text-sm font-semibold text-admin-fg-strong">Why was a learner refused an add-on?</h3>
            <p className="mt-1 text-sm text-admin-fg-muted">
              Enter the learner&apos;s user id (from Admin &gt; Users). It lists their subscriptions, whether each counts as a
              qualifying enrolment right now, and why not.
            </p>
          </div>
          <div className="flex flex-wrap items-end gap-3">
            <div className="flex min-w-[16rem] flex-1 flex-col gap-1.5">
              <Label htmlFor="diagnose-user" className="text-xs uppercase tracking-wide text-admin-fg-muted">User id</Label>
              <input
                id="diagnose-user"
                value={userId}
                onChange={(event) => setUserId(event.target.value)}
                className="h-9 rounded-md border border-admin-border bg-admin-bg-default px-3 text-sm"
                autoComplete="off"
              />
            </div>
            <div className="flex flex-col gap-1.5">
              <Label htmlFor="diagnose-addon" className="text-xs uppercase tracking-wide text-admin-fg-muted">Add-on</Label>
              <select
                id="diagnose-addon"
                value={addOnCode}
                onChange={(event) => setAddOnCode(event.target.value)}
                className="h-9 rounded-md border border-admin-border bg-admin-bg-default px-3 text-sm"
              >
                {ADDON_CODES.map((code) => (
                  <option key={code} value={code}>{code}</option>
                ))}
              </select>
            </div>
            <Button size="sm" onClick={diagnose} disabled={diagnosing || !userId.trim()} startIcon={<Search className="h-4 w-4" />}>
              {diagnosing ? 'Looking…' : 'Diagnose'}
            </Button>
          </div>

          {diagnoseError ? <InlineAlert variant="error" title="Diagnosis failed">{diagnoseError}</InlineAlert> : null}

          {diagnosis ? (
            <div className="space-y-2">
              <p className="text-sm">
                <strong>{diagnosis.addOnCode}</strong>:{' '}
                {diagnosis.eligible ? (
                  <Badge variant="success">eligible</Badge>
                ) : (
                  <Badge variant="danger">{diagnosis.reason ?? 'not eligible'}</Badge>
                )}
              </p>
              {diagnosis.subscriptions.length === 0 ? (
                <p className="text-sm text-admin-fg-muted">This learner has no subscriptions.</p>
              ) : (
                <div className="overflow-x-auto rounded-md border border-admin-border">
                  <table className="min-w-full divide-y divide-admin-border text-sm">
                    <thead className="bg-admin-bg-subtle text-left text-xs font-medium uppercase tracking-wide text-admin-fg-muted">
                      <tr>
                        <th scope="col" className="px-3 py-2">Subscription</th>
                        <th scope="col" className="px-3 py-2">Plan</th>
                        <th scope="col" className="px-3 py-2">Status</th>
                        <th scope="col" className="px-3 py-2">Counts now</th>
                        <th scope="col" className="px-3 py-2">Unlocks</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y divide-admin-border">
                      {diagnosis.subscriptions.map((row) => (
                        <tr key={row.subscriptionId}>
                          <td className="px-3 py-2"><code>{row.subscriptionId}</code></td>
                          <td className="px-3 py-2">
                            {row.planCode ?? <span className="text-admin-fg-muted">no matching plan ({row.planId})</span>}
                            {row.family ? <div className="text-xs text-admin-fg-muted">family: {row.family}</div> : null}
                          </td>
                          <td className="px-3 py-2">{row.status}</td>
                          <td className="px-3 py-2">
                            {row.countsAsEnrolment ? <Badge variant="success">yes</Badge> : <Badge variant="default">no</Badge>}
                            {row.excludedBecause ? <div className="text-xs text-admin-fg-muted">{row.excludedBecause}</div> : null}
                          </td>
                          <td className="px-3 py-2 text-xs">
                            W {row.unlocksWriting ? 'yes' : 'no'} · S {row.unlocksSpeaking ? 'yes' : 'no'} · TB {row.unlocksTutorBook ? 'yes' : 'no'}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            </div>
          ) : null}
        </div>
      </CardContent>
    </Card>
  );
}
