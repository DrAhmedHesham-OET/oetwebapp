'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { Card, CardContent } from '@/components/admin/ui/card';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Tabs } from '@/components/ui/tabs';
import { getWritingPaperAdminOverview } from '@/lib/writing/paper-api';
import type { WritingPaperOverview, WritingPaperWindow } from '@/lib/writing/paper-types';
import {
  DASH,
  errorText,
  fmtAge,
  fmtCount,
  fmtMss,
  fmtPercent,
  fmtUsd,
  percentOf,
  stageLabel,
} from './format';

const WINDOWS: Array<{ id: WritingPaperWindow; label: string }> = [
  { id: 'today', label: 'Today' },
  { id: '7d', label: '7 days' },
  { id: '30d', label: '30 days' },
  { id: 'all', label: 'All time' },
];

function CostFigure({ label, value, note }: { label: string; value: string; note?: string }) {
  return (
    <div className="min-w-0">
      <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">{label}</dt>
      <dd className="mt-1 text-lg font-semibold tabular-nums text-admin-fg-strong">{value}</dd>
      {note ? <p className="mt-0.5 text-xs text-admin-fg-muted">{note}</p> : null}
    </div>
  );
}

export function PaperOverviewPanel() {
  const [range, setRange] = useState<WritingPaperWindow>('7d');
  const [data, setData] = useState<WritingPaperOverview | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const requestRef = useRef(0);

  const load = useCallback(async (w: WritingPaperWindow) => {
    const request = ++requestRef.current;
    setLoading(true);
    setError(null);
    try {
      const result = await getWritingPaperAdminOverview(w);
      if (request === requestRef.current) setData(result);
    } catch (err) {
      if (request === requestRef.current) setError(errorText(err));
    } finally {
      if (request === requestRef.current) setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load(range);
  }, [load, range]);

  const stages = data?.stages ?? [];
  const professions = data?.professions ?? [];

  return (
    <SettingsSection
      id="overview"
      title="Overview"
      description="Counts, timings and cost for Paper-Based letters in the chosen window. OCR failures and grading failures are reported separately, so a handwriting problem is never read as a grading problem. A dash means no data, not zero."
      actions={
        <Tabs
          tabs={WINDOWS}
          activeTab={range}
          onChange={(id) => setRange(id as WritingPaperWindow)}
          ariaLabel="Overview window"
        />
      }
    >
      {error ? (
        <Card surface="tinted-danger">
          <CardContent className="p-4 text-sm text-danger-strong" role="alert">{error}</CardContent>
        </Card>
      ) : null}

      {!data && loading ? (
        <Skeleton className="h-48 w-full" />
      ) : data ? (
        <div className="space-y-6" aria-busy={loading || undefined}>
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <KpiTile size="sm" label="Uploads" value={fmtCount(data.uploads)} hint={`${fmtCount(data.started)} attempts started`} />
            <KpiTile size="sm" tone="success" label="OCR passed" value={fmtCount(data.ocrPassed)} hint="Passed the gate, or approved/corrected by an admin" />
            <KpiTile size="sm" tone="warning" label="Retakes" value={fmtCount(data.retakes)} hint="Pages flagged for retake" />
            <KpiTile size="sm" tone="warning" label="Held for review" value={fmtCount(data.heldForReview)} hint="Waiting for an admin" />
            <KpiTile size="sm" tone="danger" label="Unable" value={fmtCount(data.unable)} hint="Could not be assessed" />
            <KpiTile size="sm" tone="danger" label="Assessment failed" value={fmtCount(data.assessmentFailed ?? 0)} hint="Uploaded, then the assessment stopped: retry or close" />
            <KpiTile size="sm" label="Late uploads" value={fmtCount(data.lateUploads)} hint="After the upload window" />
            <KpiTile
              size="sm"
              label="Processing p50 / p95"
              value={`${fmtMss(data.processingP50Seconds)} / ${fmtMss(data.processingP95Seconds)}`}
              hint="m:ss, upload to result"
            />
            <KpiTile size="sm" label="Oldest in queue" value={fmtAge(data.oldestQueueAgeSeconds)} hint="Oldest unfinished attempt" />
          </div>

          {data.integrity ? (
            <section aria-labelledby="paper-integrity-heading" className="rounded-admin-lg border border-admin-border p-4">
              <h3 id="paper-integrity-heading" className="text-sm font-semibold text-admin-fg-strong">Integrity controls (booklet-text incident, 10 Nov 2026)</h3>
              <p className="mt-1 text-xs text-admin-fg-muted">
                Printed booklet text removed before grading, the photo check of each transcript, the candidate&rsquo;s own check and corrections,
                feedback held for citing text the candidate did not write, and the time from upload to a released result.
              </p>
              <div className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
                <KpiTile size="sm" label="Printed lines removed" value={fmtCount(data.integrity.excludedPrintedSpans)} hint={`${fmtCount(data.integrity.lettersWithPrintedTextRemoved)} letters`} />
                <KpiTile
                  size="sm"
                  tone={data.integrity.photoChecksUnavailable > 0 ? 'warning' : 'success'}
                  label="Photo checks"
                  value={fmtCount(data.integrity.photoChecks)}
                  hint={`${fmtCount(data.integrity.photoChecksVerified)} confirmed, ${fmtCount(data.integrity.photoChecksUnavailable)} could not run`}
                />
                <KpiTile
                  size="sm"
                  tone={data.integrity.candidateChecksWaiting > 0 ? 'warning' : undefined}
                  label="Candidate checks"
                  value={fmtCount(data.integrity.candidateChecksRequested)}
                  hint={`${fmtCount(data.integrity.candidateChecksWaiting)} waiting, ${fmtCount(data.integrity.candidateConfirmed)} graded on the candidate's check`}
                />
                <KpiTile
                  size="sm"
                  label="Transcription corrections"
                  value={fmtCount(data.integrity.selfCorrectionsSubmitted)}
                  hint={`${fmtCount(data.integrity.selfCorrectionsApplied)} confirmed and regraded, ${fmtCount(data.integrity.selfCorrectionsNotConfirmed)} not confirmed`}
                />
                <KpiTile
                  size="sm"
                  tone={data.integrity.feedbackGateBlocks > 0 ? 'warning' : undefined}
                  label="Feedback held"
                  value={fmtCount(data.integrity.feedbackGateBlocks)}
                  hint="Corrections citing non-candidate text: graded again"
                />
                <KpiTile size="sm" tone={data.integrity.heldAlerts > 0 ? 'danger' : undefined} label="Held-result alerts" value={fmtCount(data.integrity.heldAlerts)} hint="Letters with no released result after the alert time" />
                <KpiTile
                  size="sm"
                  label="Upload to result p50 / p95"
                  value={`${data.integrity.endToEndP50Minutes ?? DASH} / ${data.integrity.endToEndP95Minutes ?? DASH} min`}
                  hint="Against the ~15-minute expectation"
                />
              </div>
            </section>
          ) : null}

          <section aria-labelledby="paper-cost-heading" className="rounded-admin-lg border border-admin-border p-4">
            <h3 id="paper-cost-heading" className="text-sm font-semibold text-admin-fg-strong">Cost (USD)</h3>
            <p className="mt-1 text-xs text-admin-fg-muted">
              Internally tracked estimates from recorded AI usage, not provider invoices. OCR and grading are kept apart; the total is
              their sum and includes subscription-equivalent estimates. Cash API spend is shown on its own below.
            </p>
            <dl className="mt-3 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
              <CostFigure label="OCR cost" value={fmtUsd(data.ocrCostUsd)} note="Handwriting read 1 + read 2" />
              <CostFigure label="Grading cost" value={fmtUsd(data.gradingCostUsd)} note="Grade, review (incl. failed attempts), canon detection and Jev advisory calls" />
              <CostFigure label="Total" value={fmtUsd(data.totalCostUsd)} />
              <CostFigure
                label="Per completed letter"
                value={fmtUsd(data.costPerCompletedLetterUsd)}
                note="Total divided by completed Paper-Based letters"
              />
            </dl>
            <dl className="mt-4 grid gap-4 border-t border-admin-border pt-3 sm:grid-cols-2 lg:grid-cols-4">
              <CostFigure label="Cash API spend" value={fmtUsd(data.apiCostUsd)} note="Actually charged by the paid API" />
              <CostFigure label="Subscription-equivalent (not cash)" value={fmtUsd(data.subscriptionCostUsd)} note="API-equivalent value of calls a subscription served" />
            </dl>
          </section>

          <div className="grid gap-6 lg:grid-cols-2">
            <div>
              <h3 className="text-sm font-semibold text-admin-fg-strong">Fail rate by stage</h3>
              <div className="mt-2 overflow-x-auto">
                <table className="w-full text-sm">
                  <caption className="sr-only">Failures by processing stage</caption>
                  <thead>
                    <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                      <th scope="col" className="px-3 py-2 text-start">Stage</th>
                      <th scope="col" className="px-3 py-2 text-end">Total</th>
                      <th scope="col" className="px-3 py-2 text-end">Failed</th>
                      <th scope="col" className="px-3 py-2 text-end">Fail rate</th>
                    </tr>
                  </thead>
                  <tbody>
                    {stages.length === 0 ? (
                      <tr><td colSpan={4} className="px-3 py-3 text-admin-fg-muted">No stage data in this window.</td></tr>
                    ) : stages.map((s) => (
                      <tr key={s.stage} className="border-t border-admin-border">
                        <th scope="row" className="px-3 py-2 text-start font-medium text-admin-fg-strong">{stageLabel(s.stage)}</th>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtCount(s.total)}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtCount(s.failed)}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{s.total > 0 ? fmtPercent(percentOf(s.failed, s.total)) : DASH}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>

            <div>
              <h3 className="text-sm font-semibold text-admin-fg-strong">By profession</h3>
              <div className="mt-2 overflow-x-auto">
                <table className="w-full text-sm">
                  <caption className="sr-only">Paper-Based counts per profession</caption>
                  <thead>
                    <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                      <th scope="col" className="px-3 py-2 text-start">Profession</th>
                      <th scope="col" className="px-3 py-2 text-end">Uploads</th>
                      <th scope="col" className="px-3 py-2 text-end">Held</th>
                      <th scope="col" className="px-3 py-2 text-end">Ready</th>
                    </tr>
                  </thead>
                  <tbody>
                    {professions.length === 0 ? (
                      <tr><td colSpan={4} className="px-3 py-3 text-admin-fg-muted">No uploads in this window.</td></tr>
                    ) : professions.map((p) => (
                      <tr key={p.profession} className="border-t border-admin-border">
                        <th scope="row" className="px-3 py-2 text-start font-medium text-admin-fg-strong">{p.profession}</th>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtCount(p.uploads)}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtCount(p.held)}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtCount(p.ready)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </div>
        </div>
      ) : null}
    </SettingsSection>
  );
}
