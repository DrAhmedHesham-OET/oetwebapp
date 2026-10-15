'use client';

import { Badge } from '@/components/admin/ui/badge';
import { Card, CardContent } from '@/components/admin/ui/card';
import { Skeleton } from '@/components/admin/ui/skeleton';
import type {
  PipelineClaudeMaxSnapshot,
  PipelineCodexReviewerSnapshot,
  PipelineSubscriptionAccountView,
  ReviewerPerformance,
} from '@/lib/api/ai-pipelines';

/**
 * Main Section 2 — Subscription Usage (%) (owner directive 2026-10-15).
 *
 * Subscription activity is usage, never money: every figure here is a percentage or a counter, and the panel says
 * so. A percentage that cannot be measured is rendered as "Unknown" — never invented — and the panel states
 * whether the number came from our sidecar or from an internal estimate.
 */
export function SubscriptionUsagePanel({
  claudeMax,
  codex,
  accounts,
  reviewerPerformance,
}: {
  claudeMax: PipelineClaudeMaxSnapshot | null | undefined;
  codex: PipelineCodexReviewerSnapshot | null | undefined;
  accounts: PipelineSubscriptionAccountView[] | null | undefined;
  reviewerPerformance: ReviewerPerformance[] | null | undefined;
}) {
  if (!claudeMax && !codex) return <Skeleton className="h-40 w-full" />;

  return (
    <div className="space-y-4">
      <p className="rounded-admin-lg border border-admin-border bg-admin-bg-subtle p-3 text-2xs text-admin-fg-muted">
        Subscription calls are <strong>not charges</strong>: they show $0 incremental API cost. Any API-equivalent
        value is a hypothetical saving, not expenditure, and fixed monthly subscription fees are kept separate from
        usage-based API spend. A percentage is <strong>Unknown</strong> when the subscription publishes no measurable
        window — it is never invented.
      </p>

      <div className="grid gap-4 lg:grid-cols-2">
        {/* Claude Max subscription */}
        <Card>
          <CardContent className="space-y-3 p-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <p className="font-semibold text-admin-fg-strong">Claude Max subscription</p>
              <SourceBadge source={claudeMax?.source ?? 'unknown'} />
            </div>
            <dl className="grid gap-2 text-sm sm:grid-cols-2">
              <Metric label="Plan" value={planLabel(accounts) ?? 'Unknown'} />
              <Metric
                label="Connection health"
                value={accounts?.some((a) => a.group === 'claude-max' && a.reachable) ? 'Reachable' : 'Unknown'}
              />
              <Metric label="Writing grading requests" value={fmtCount(claudeMax?.writingTokens7d, 'tokens 7d')} />
              <Metric label="Speaking grading requests" value={fmtCount(claudeMax?.speakingTokens7d, 'tokens 7d')} />
              <Metric label="5-hour window" value={windowPct(accounts, 'claude-max', '5h')} />
              <Metric label="Weekly window" value={weeklyPct(accounts, 'claude-max') ?? pctText(claudeMax?.utilizationPct)} />
              <Metric label="Remaining" value={remainingPct(accounts, 'claude-max')} />
              <Metric label="Resets" value={claudeMax?.resetsAt ? new Date(claudeMax.resetsAt).toLocaleString() : 'Unknown'} />
              <Metric label="Quota errors" value={quotaErrors(accounts, 'claude-max')} />
              <Metric label="Account rotation" value={rotationSummary(accounts, 'claude-max')} />
              <Metric
                label="Used as API fallback"
                value="n/a — Max is a grading step, not a reviewer fallback"
              />
            </dl>
            <p className="text-2xs text-admin-fg-muted">{sourceNote(claudeMax?.source)}</p>
          </CardContent>
        </Card>

        {/* ChatGPT / Codex subscription */}
        <Card>
          <CardContent className="space-y-3 p-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <p className="font-semibold text-admin-fg-strong">ChatGPT / Codex subscription</p>
              <SourceBadge source={codex?.source ?? 'unknown'} />
            </div>
            <dl className="grid gap-2 text-sm sm:grid-cols-2">
              <Metric label="Plan" value="Codex (reviewer subscription)" />
              <Metric
                label="Connection health"
                value={accounts?.some((a) => a.group === 'codex' && a.reachable) ? 'Reachable' : 'Unknown'}
              />
              <Metric label="Reviewer requests (week)" value={(codex?.requestsThisWeek ?? 0).toLocaleString()} />
              <Metric
                label="Successful / failed"
                value={`${reviewerTotal(reviewerPerformance, 'codexSuccess').toLocaleString()} / ${reviewerTotal(reviewerPerformance, 'codexFailure').toLocaleString()}`}
              />
              <Metric
                label="Input / output tokens"
                value={`${(codex?.inputTokensThisWeek ?? 0).toLocaleString()} / ${(codex?.outputTokensThisWeek ?? 0).toLocaleString()}`}
              />
              <Metric label="Weekly window" value={weeklyPct(accounts, 'codex') ?? pctText(codex?.utilizationPct)} />
              <Metric label="Remaining" value={remainingPct(accounts, 'codex')} />
              <Metric label="Resets" value={codex?.weekStartedAt ? new Date(codex.weekStartedAt).toLocaleString() : 'Unknown'} />
              <Metric label="Quota errors / timeouts" value={quotaErrors(accounts, 'codex')} />
              <Metric label="Retries" value="See reviewer performance below" />
              <Metric
                label="Fallbacks to paid Anthropic API"
                value={`${reviewerTotal(reviewerPerformance, 'apiFallbacks').toLocaleString()} · ${fmtUsd(reviewerSpend(reviewerPerformance))}`}
              />
            </dl>
            <p className="text-2xs text-admin-fg-muted">{sourceNote(codex?.source)}</p>
          </CardContent>
        </Card>
      </div>

      <ReviewerPerformancePanel rows={reviewerPerformance} />
    </div>
  );
}

/**
 * Reviewer performance from the durable reviewer-run rows: unique submissions, success rates, exact fallback
 * reasons, paid fallback spend, average and P95 processing time and the score before/after the reviewer. Internal
 * monitoring only — the fixed 15-minute candidate release is never changed by any of these numbers.
 */
function ReviewerPerformancePanel({ rows }: { rows: ReviewerPerformance[] | null | undefined }) {
  return (
    <Card>
      <CardContent className="space-y-3 p-4">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <p className="font-semibold text-admin-fg-strong">Reviewer performance</p>
          <Badge variant="muted">Internal monitoring — the 15-minute candidate release is unchanged</Badge>
        </div>

        {!rows || rows.length === 0 ? (
          <p className="text-sm text-admin-fg-muted">
            No reviewer runs recorded in this window. Rows appear as reviews complete.
          </p>
        ) : (
          <div className="space-y-3">
            {rows.map((r) => (
              <div key={r.assessmentType} className="rounded-admin-lg border border-admin-border p-3">
                <p className="font-medium capitalize text-admin-fg-strong">{r.assessmentType} reviewer</p>
                <div className="mt-2 grid gap-2 text-sm sm:grid-cols-2 lg:grid-cols-4">
                  <Metric label="Unique submissions" value={r.uniqueSubmissions.toLocaleString()} />
                  <Metric label="Total runs" value={r.totalRuns.toLocaleString()} />
                  <Metric label="Reviewed successfully" value={`${r.succeeded.toLocaleString()} (${pctText(r.successPct)})`} />
                  <Metric label="Failed / incomplete" value={r.failed.toLocaleString()} />
                  <Metric label="Codex success" value={`${r.codexSuccess.toLocaleString()} (${pctText(r.codexSuccessPct)})`} />
                  <Metric label="Codex failure" value={`${r.codexFailure.toLocaleString()} (${pctText(r.codexFailurePct)})`} />
                  <Metric label="Paid API fallback" value={`${r.apiFallbacks.toLocaleString()} (${pctText(r.apiFallbackPct)})`} />
                  <Metric label="Paid fallback spend" value={fmtUsd(r.apiFallbackSpendUsd)} />
                  <Metric label="Avg processing time" value={msText(r.avgDurationMs)} />
                  <Metric label="P95 processing time" value={msText(r.p95DurationMs)} />
                  <Metric label="Score before reviewer" value={numText(r.avgScoreBefore)} />
                  <Metric label="Score after reviewer" value={numText(r.avgScoreAfter)} />
                  <Metric label="Average adjustment" value={numText(r.avgAdjustment)} />
                  <Metric
                    label="Significant changes"
                    value={`${r.significantChanges.toLocaleString()} (${pctText(r.significantChangePct)})`}
                  />
                </div>
                <p className="mt-2 text-2xs text-admin-fg-muted">{r.significantChangeDefinition}</p>
                {r.fallbackReasons.length > 0 && (
                  <p className="mt-1 flex flex-wrap gap-1">
                    {r.fallbackReasons.map((reason) => (
                      <Badge key={reason.reason} variant="warning">
                        {reason.reason}: {reason.count.toLocaleString()}
                      </Badge>
                    ))}
                  </p>
                )}
              </div>
            ))}
          </div>
        )}
      </CardContent>
    </Card>
  );
}

function Metric({ label, value }: { label: string; value: string }) {
  return (
    <div>
      <dt className="text-2xs uppercase tracking-wider text-admin-fg-muted">{label}</dt>
      <dd className="tabular-nums text-admin-fg-default">{value}</dd>
    </div>
  );
}

function SourceBadge({ source }: { source: string }) {
  if (source === 'reported') return <Badge variant="success">Sidecar-reported</Badge>;
  if (source === 'estimated') return <Badge variant="info">Internally estimated</Badge>;
  return <Badge variant="muted">Unknown</Badge>;
}

function sourceNote(source: string | undefined): string {
  if (source === 'reported') return 'Percentage is our own sidecar counter — not a provider-reported figure.';
  if (source === 'estimated') return 'Percentage is estimated internally from usage rows — not a provider-reported figure.';
  return 'No measurable window was available, so the percentage is shown as Unknown rather than invented.';
}

function pctText(value: number | null | undefined): string {
  return typeof value === 'number' && Number.isFinite(value) ? `${value.toFixed(1)}%` : 'Unknown';
}

function numText(value: number | null | undefined): string {
  return typeof value === 'number' && Number.isFinite(value) ? value.toFixed(2) : 'Unknown';
}

function msText(value: number | null | undefined): string {
  if (typeof value !== 'number' || !Number.isFinite(value)) return 'Unknown';
  return value >= 1000 ? `${(value / 1000).toFixed(1)} s` : `${value} ms`;
}

function fmtCount(value: number | undefined, suffix: string): string {
  return `${(value ?? 0).toLocaleString()} ${suffix}`;
}

function fmtUsd(n: number): string {
  const abs = Math.abs(n);
  const digits = abs >= 100 ? 0 : abs >= 1 ? 2 : 4;
  return `$${n.toFixed(digits)}`;
}

function planLabel(accounts: PipelineSubscriptionAccountView[] | null | undefined): string | null {
  const name = accounts?.find((a) => a.group === 'claude-max' && a.name)?.name ?? null;
  if (!name) return null;
  if (/20x/i.test(name)) return 'Max 20x';
  if (/5x/i.test(name)) return 'Max 5x';
  return null;
}

function windowPct(
  accounts: PipelineSubscriptionAccountView[] | null | undefined,
  group: 'claude-max' | 'codex',
  label: '5h' | 'weekly',
): string {
  const values = (accounts ?? [])
    .filter((a) => a.group === group)
    .flatMap((a) => a.windows.filter((w) => w.label === label))
    .map((w) => w.usedPct)
    .filter((p): p is number => typeof p === 'number');
  if (values.length === 0) return 'Unknown';
  return `${Math.max(...values).toFixed(1)}%`;
}

function weeklyPct(
  accounts: PipelineSubscriptionAccountView[] | null | undefined,
  group: 'claude-max' | 'codex',
): string | null {
  const value = windowPct(accounts, group, 'weekly');
  return value === 'Unknown' ? null : value;
}

function remainingPct(
  accounts: PipelineSubscriptionAccountView[] | null | undefined,
  group: 'claude-max' | 'codex',
): string {
  const values = (accounts ?? [])
    .filter((a) => a.group === group)
    .flatMap((a) => a.windows)
    .map((w) => w.usedPct)
    .filter((p): p is number => typeof p === 'number');
  if (values.length === 0) return 'Unknown';
  return `${Math.max(0, 100 - Math.max(...values)).toFixed(1)}%`;
}

function quotaErrors(
  accounts: PipelineSubscriptionAccountView[] | null | undefined,
  group: 'claude-max' | 'codex',
): string {
  const rows = (accounts ?? []).filter((a) => a.group === group && a.lastQuotaErrorAt);
  if (rows.length === 0) return 'None recorded';
  return rows
    .map((a) => `${a.providerCode}: ${a.lastQuotaErrorKind ?? 'error'} at ${new Date(a.lastQuotaErrorAt!).toLocaleString()}`)
    .join(' · ');
}

function rotationSummary(
  accounts: PipelineSubscriptionAccountView[] | null | undefined,
  group: 'claude-max' | 'codex',
): string {
  const rows = (accounts ?? []).filter((a) => a.group === group);
  if (rows.length === 0) return 'Unknown';
  const serving = rows.filter((a) => a.standing === 'serving').length;
  return `${serving}/${rows.length} serving`;
}

function reviewerTotal(rows: ReviewerPerformance[] | null | undefined, key: 'codexSuccess' | 'codexFailure' | 'apiFallbacks'): number {
  return (rows ?? []).reduce((sum, r) => sum + r[key], 0);
}

function reviewerSpend(rows: ReviewerPerformance[] | null | undefined): number {
  return (rows ?? []).reduce((sum, r) => sum + r.apiFallbackSpendUsd, 0);
}
