'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { SettingsSection } from '@/components/admin/layout/admin-settings-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Card, CardContent } from '@/components/admin/ui/card';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Tabs } from '@/components/ui/tabs';
import { getWritingPaperOcrMonitor } from '@/lib/writing/paper-api';
import type { OcrMonitor, WritingPaperWindow } from '@/lib/writing/paper-types';
import { DASH, errorText, fmtCount, fmtPercent, fmtUsd } from './format';

const WINDOWS: Array<{ id: WritingPaperWindow; label: string }> = [
  { id: 'today', label: 'Today' },
  { id: '7d', label: '7 days' },
  { id: '30d', label: '30 days' },
  { id: 'all', label: 'All time' },
];

function fmtMs(ms: number | null | undefined): string {
  return ms === null || ms === undefined || Number.isNaN(ms) ? DASH : `${Math.round(ms).toLocaleString()} ms`;
}

function severityVariant(severity: string): 'danger' | 'warning' | 'info' {
  return severity === 'critical' ? 'danger' : severity === 'warning' ? 'warning' : 'info';
}

function StatusBadge({ on, onLabel, offLabel }: { on: boolean; onLabel: string; offLabel: string }) {
  return (
    <Badge variant={on ? 'success' : 'danger'} intensity="tinted" size="sm">
      {on ? onLabel : offLabel}
    </Badge>
  );
}

/**
 * Admin · Writing · Paper-Based · OCR monitoring (owner directive 2026-10-17). Permanent, read-only evidence on how the
 * handwriting reads are performing and what they cost. Quality first: the second read is never removed or made
 * conditional from this page; it only reports whether the second read earns its cost.
 */
export function PaperOcrMonitorPanel() {
  const [range, setRange] = useState<WritingPaperWindow>('7d');
  const [data, setData] = useState<OcrMonitor | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const requestRef = useRef(0);

  const load = useCallback(async (w: WritingPaperWindow) => {
    const request = ++requestRef.current;
    setLoading(true);
    setError(null);
    try {
      const result = await getWritingPaperOcrMonitor(w);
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

  const second = data?.secondRead;

  return (
    <SettingsSection
      id="ocr-monitor"
      title="OCR monitoring"
      description="How the handwriting reads are performing: providers, success and failure, retries, fallbacks, latency, cost and whether the second read earns its cost. Read-only. A dash means no data, not zero. These figures also appear in the daily 23:59 Cairo AI Cost & Usage Report."
      actions={
        <Tabs
          tabs={WINDOWS}
          activeTab={range}
          onChange={(id) => setRange(id as WritingPaperWindow)}
          ariaLabel="OCR monitoring window"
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
          {data.alerts.length > 0 ? (
            <div className="space-y-2" role="alert">
              {data.alerts.map((a) => (
                <Card key={a.code} surface={a.severity === 'critical' ? 'tinted-danger' : 'tinted-warning'}>
                  <CardContent className="flex flex-wrap items-center gap-2 p-3 text-sm">
                    <Badge variant={severityVariant(a.severity)} intensity="tinted" size="sm">{a.severity}</Badge>
                    <span className="font-semibold text-admin-fg-strong">{a.title}</span>
                    <span className="text-admin-fg-muted">{a.detail}</span>
                  </CardContent>
                </Card>
              ))}
            </div>
          ) : null}

          <section aria-labelledby="ocr-status-heading" className="rounded-admin-lg border border-admin-border p-4">
            <h3 id="ocr-status-heading" className="text-sm font-semibold text-admin-fg-strong">Status</h3>
            <dl className="mt-3 grid gap-3 sm:grid-cols-2 lg:grid-cols-3 text-sm">
              <div>
                <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Paper-Based Writing</dt>
                <dd className="mt-1"><StatusBadge on={data.status.paperEnabled} onLabel="ON" offLabel="OFF" /></dd>
              </div>
              <div>
                <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Read 1 (primary OCR)</dt>
                <dd className="mt-1 font-mono text-xs text-admin-fg-strong">{data.status.primaryProvider}</dd>
              </div>
              <div>
                <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Read 2 (second read)</dt>
                <dd className="mt-1 flex flex-wrap items-center gap-2">
                  <span className="font-mono text-xs text-admin-fg-strong">{data.status.secondReadProvider}</span>
                  <StatusBadge on={data.status.secondReadEnabled && data.status.secondReadConfigured} onLabel="ON" offLabel={data.status.secondReadEnabled ? 'NOT CONFIGURED' : 'OFF'} />
                </dd>
              </div>
              <div>
                <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Read 2 stands in if Read 1 fails</dt>
                <dd className="mt-1"><StatusBadge on={data.status.fallbackEnabled} onLabel="ON" offLabel="OFF" /></dd>
              </div>
            </dl>
            <p className="mt-3 text-xs text-admin-fg-muted">
              Switches, providers and timeouts are edited in Settings above. The confidence-gate self-check is at the bottom of this page.
            </p>
          </section>

          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
            <KpiTile size="sm" label="Paper-Based submissions" value={fmtCount(data.submissions)} hint="Uploads completed in this window" />
            <KpiTile size="sm" label="OCR reads" value={fmtCount(data.reads)} hint="Read 1 + Read 2 provider calls" />
            <KpiTile size="sm" tone="success" label="OCR success rate" value={fmtPercent(data.successPct)} hint={`${fmtCount(data.successes)} succeeded`} />
            <KpiTile size="sm" tone={data.failures > 0 ? 'danger' : 'default'} label="OCR failure rate" value={fmtPercent(data.failurePct)} hint={`${fmtCount(data.failures)} failed`} />
            <KpiTile size="sm" tone="success" label="Confidence-gate pass rate" value={fmtPercent(data.gatePassPct)} hint={`${fmtCount(data.gatePassed)} of ${fmtCount(data.gateProcessed)} checked`} />
            <KpiTile size="sm" tone="warning" label="Retakes requested" value={fmtCount(data.retakes)} hint="Pages flagged for retake" />
            <KpiTile size="sm" tone="warning" label="Held for verification" value={fmtCount(data.held)} hint="Held at some point for a human" />
            <KpiTile size="sm" tone="danger" label="Unreadable" value={fmtCount(data.unreadable)} hint="Could not be assessed" />
            <KpiTile size="sm" label="Provider retries" value={fmtCount(data.retries)} hint="Re-attempts inside a read" />
            <KpiTile size="sm" label="Provider fallbacks" value={fmtCount(data.fallbacks)} hint="Read 2 stood in for a failed Read 1" />
            <KpiTile size="sm" label="Latency avg / P95" value={`${fmtMs(data.avgLatencyMs)} / ${fmtMs(data.p95LatencyMs)}`} hint="Successful reads" />
            <KpiTile size="sm" label="OCR cost" value={fmtUsd(data.costUsd)} hint={`${fmtUsd(data.costPerSubmissionUsd)} per submission · ${fmtUsd(data.costPerReadUsd)} per read`} />
          </div>

          <div className="grid gap-6 lg:grid-cols-2">
            <div className="lg:col-span-2">
              <h3 className="text-sm font-semibold text-admin-fg-strong">By provider</h3>
              <div className="mt-2 overflow-x-auto">
                <table className="w-full text-sm">
                  <caption className="sr-only">OCR reads, failures, latency and cost by provider</caption>
                  <thead>
                    <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                      <th scope="col" className="px-3 py-2 text-start">Read</th>
                      <th scope="col" className="px-3 py-2 text-start">Provider / model</th>
                      <th scope="col" className="px-3 py-2 text-end">Reads</th>
                      <th scope="col" className="px-3 py-2 text-end">Failed</th>
                      <th scope="col" className="px-3 py-2 text-end">Retries</th>
                      <th scope="col" className="px-3 py-2 text-end">Avg</th>
                      <th scope="col" className="px-3 py-2 text-end">P95</th>
                      <th scope="col" className="px-3 py-2 text-end">Cost</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.providers.length === 0 ? (
                      <tr><td colSpan={8} className="px-3 py-3 text-admin-fg-muted">No OCR reads in this window.</td></tr>
                    ) : data.providers.map((p) => (
                      <tr key={`${p.role}:${p.providerId}:${p.model ?? ''}`} className="border-t border-admin-border">
                        <th scope="row" className="px-3 py-2 text-start font-medium text-admin-fg-strong">{p.role}</th>
                        <td className="px-3 py-2 font-mono text-xs">{p.providerId}{p.model ? ` / ${p.model}` : ''}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtCount(p.reads)}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtCount(p.failures)}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtCount(p.retries)}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtMs(p.avgLatencyMs)}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtMs(p.p95LatencyMs)}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtUsd(p.costUsd)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>

            <div className="lg:col-span-2">
              <h3 className="text-sm font-semibold text-admin-fg-strong">Failures by provider and error code</h3>
              <div className="mt-2 overflow-x-auto">
                <table className="w-full text-sm">
                  <caption className="sr-only">OCR failures by provider and error code</caption>
                  <thead>
                    <tr className="text-2xs uppercase tracking-wider text-admin-fg-muted">
                      <th scope="col" className="px-3 py-2 text-start">Read</th>
                      <th scope="col" className="px-3 py-2 text-start">Provider</th>
                      <th scope="col" className="px-3 py-2 text-start">Error code</th>
                      <th scope="col" className="px-3 py-2 text-end">Count</th>
                    </tr>
                  </thead>
                  <tbody>
                    {data.errors.length === 0 ? (
                      <tr><td colSpan={4} className="px-3 py-3 text-admin-fg-muted">No OCR failures in this window.</td></tr>
                    ) : data.errors.map((e) => (
                      <tr key={`${e.role}:${e.providerId}:${e.errorCode}`} className="border-t border-admin-border">
                        <th scope="row" className="px-3 py-2 text-start font-medium text-admin-fg-strong">{e.role}</th>
                        <td className="px-3 py-2 font-mono text-xs">{e.providerId}</td>
                        <td className="px-3 py-2 font-mono text-xs">{e.errorCode}</td>
                        <td className="px-3 py-2 text-end tabular-nums">{fmtCount(e.count)}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          </div>

          {second ? (
            <section aria-labelledby="ocr-second-heading" className="rounded-admin-lg border border-admin-border p-4">
              <h3 id="ocr-second-heading" className="text-sm font-semibold text-admin-fg-strong">Second read: is it earning its cost?</h3>
              <p className="mt-1 text-xs text-admin-fg-muted">
                Quality first: the second read stays on for every submission. This only shows whether it could safely become conditional
                later; nothing changes from this evidence alone. Computed by re-running the unchanged confidence gate over the stored reads
                of the newest attempts{second.sampled ? ' (sampled: the window has more attempts than the sample cap)' : ''}.
              </p>
              <dl className="mt-3 grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
                <Figure label="Attempts compared" value={fmtCount(second.attemptsCompared)} note="Both reads present on every page" />
                <Figure label="Read 1 and Read 2 agree" value={fmtPercent(second.agreementPct)} note={`${fmtCount(second.agreed)} agreed`} />
                <Figure label="Read 2 materially disagreed" value={fmtCount(second.disagreed)} note="The gate held these for a human" />
                <Figure label="Admin-corrected transcripts" value={fmtCount(second.adminCorrected)} note="Transcript rewritten by an admin" />
                <Figure label="Read 1 alone would have been held" value={fmtCount(second.readOneAloneWouldHold)} note="The second read was required to pass" />
                <Figure label="Read 1 alone would have passed" value={fmtPercent(second.readOneAlonePassPct)} note={`${fmtCount(second.readOneAloneWouldPass)} attempts: second read added no safety`} />
                <Figure label="Incremental cost of the second read" value={fmtUsd(second.secondReadCostUsd)} note="Read 2 provider calls" />
                <Figure label="Second-read cost per submission" value={fmtUsd(second.secondReadCostPerSubmissionUsd)} />
              </dl>
            </section>
          ) : null}
        </div>
      ) : null}
    </SettingsSection>
  );
}

function Figure({ label, value, note }: { label: string; value: string; note?: string }) {
  return (
    <div className="min-w-0">
      <dt className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">{label}</dt>
      <dd className="mt-1 text-lg font-semibold tabular-nums text-admin-fg-strong">{value}</dd>
      {note ? <p className="mt-0.5 text-xs text-admin-fg-muted">{note}</p> : null}
    </div>
  );
}
