'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { aiCommandCentreApi, type AccFinding, type AccReviewDetail, type AccReviewRun } from '@/lib/api/ai-command-centre';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, usd, useAccData, useCanEdit, useIsSuperAdmin } from './shared';

const SEVERITY_TONE = { critical: 'danger', high: 'danger', medium: 'warning', low: 'muted' } as const;

/** The reviewer roles a fallback model answered for, read from the run's own report. */
function fallbackRoles(run: AccReviewRun): string[] {
  if (!run.reportJson) return [];
  try {
    const served = (JSON.parse(run.reportJson) as { fallbackServed?: unknown }).fallbackServed;
    return Array.isArray(served) ? served.filter((x): x is string => typeof x === 'string') : [];
  } catch {
    return [];
  }
}

/** The review runs of one version, newest first as the server sends them, each with what it actually cost. */
export function ReviewRunList({ runs }: { runs: AccReviewRun[] }) {
  if (runs.length === 0) return <p className="text-sm text-admin-fg-muted">No checks or reviews have been run on this version.</p>;
  return (
    <ul className="space-y-1 text-sm">
      {runs.map((run) => {
        const fallback = fallbackRoles(run);
        return (
          <li key={run.id} className="flex flex-wrap items-center gap-2">
            <Badge variant="outline">{run.profile === 'validators' ? 'automatic checks' : `${run.profile} review`}</Badge>
            <span className="text-admin-fg-muted">round {run.round}</span>
            <StatusBadge status={run.status} />
            {run.result ? <StatusBadge status={run.result} kind="version" /> : null}
            {run.degraded ? <Badge variant="danger">degraded</Badge> : null}
            {run.costUsd !== null && run.costUsd !== undefined ? <Badge variant="muted">actual cost {usd(run.costUsd)}</Badge> : null}
            {fallback.length > 0 ? <Badge variant="warning">fallback model answered: {fallback.map((r) => r.replace(/_/g, ' ')).join(', ')}</Badge> : null}
            {run.batchSubmittedAt ? <Badge variant="info">Waiting for batch result (submitted {formatTime(run.batchSubmittedAt)})</Badge> : null}
            <span className="text-xs text-admin-fg-muted">{formatTime(run.startedAt)}</span>
            {run.degradedReason ? <span className="text-xs text-admin-fg-muted">{run.degradedReason}</span> : null}
          </li>
        );
      })}
    </ul>
  );
}

/** The findings of one version: rule id, severity, category, the quoted text, the message, the state and the existing decisions (uphold, resolved, dismiss).
 *  The server decides who may take which decision; this only calls it. */
export function FindingsTable({ findings, onChanged }: { findings: AccFinding[]; onChanged: () => void }) {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const [upheld, setUpheld] = useState<Set<string>>(new Set());
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const shown = findings.filter((f) => f.status !== 'duplicate');

  async function decide(f: AccFinding, decision: 'upheld' | 'dismissed' | 'resolved') {
    setBusy(true);
    setMessage(null);
    try {
      await aiCommandCentreApi.adjudicate(f.id, decision, reason.trim());
      if (decision === 'upheld') setUpheld((prev) => new Set(prev).add(f.id));
      setMessage({ tone: 'ok', text: decision === 'upheld' ? 'Recorded: the finding stands and stays open.' : `Recorded: the finding is ${decision}.` });
      onChanged();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="space-y-3 text-sm">
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      {canEdit && shown.some((f) => f.status === 'open') ? (
        <label className="block text-xs font-medium text-admin-fg-muted">
          Reason for a decision (10 characters or more; 20 to dismiss a critical or high finding)
          <input className={`${fieldClass} mt-1`} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={2000} />
        </label>
      ) : null}
      <div className="overflow-x-auto">
        <table className={tableClass}>
          <thead>
            <tr>
              <th className={thClass}>Severity</th>
              <th className={thClass}>Rule id</th>
              <th className={thClass}>Category and reviewer</th>
              <th className={thClass}>Quote and message</th>
              <th className={thClass}>State</th>
              <th className={thClass} />
            </tr>
          </thead>
          <tbody>
            {shown.map((f) => {
              const minor = f.severity === 'medium' || f.severity === 'low';
              return (
                <tr key={f.id}>
                  <td className={tdClass}>
                    <Badge variant={SEVERITY_TONE[f.severity]}>{f.severity}</Badge>
                  </td>
                  <td className={tdClass}>{f.ruleId ? <code className="text-xs">{f.ruleId}</code> : <span className="text-xs text-admin-fg-muted">no rule cited</span>}</td>
                  <td className={tdClass}>
                    {f.category.replace(/_/g, ' ')}
                    <span className="block text-xs text-admin-fg-muted">
                      {f.reviewerRole.replace(/_/g, ' ')}
                      {f.provider ? ` / ${f.provider}` : ''}
                    </span>
                  </td>
                  <td className={tdClass}>
                    <code className="text-xs">{f.locationSpan}</code>
                    {!f.quoteVerified ? (
                      <Badge variant="warning" className="ml-2">
                        check quote
                      </Badge>
                    ) : null}
                    {f.evidenceQuote ? <p className="mt-1 text-xs text-admin-fg-muted">&quot;{f.evidenceQuote}&quot;</p> : null}
                    <p className="mt-1">{f.explanation}</p>
                    {f.suggestedFix ? <p className="mt-1 text-xs">Suggested fix: {f.suggestedFix}</p> : null}
                  </td>
                  <td className={tdClass}>
                    <StatusBadge status={f.status} />
                  </td>
                  <td className={tdClass}>
                    {canEdit && f.status === 'open' ? (
                      <div className="flex flex-wrap gap-1">
                        {upheld.has(f.id) ? (
                          <Badge variant="info">upheld</Badge>
                        ) : (
                          <Button variant="outline" size="sm" disabled={busy || reason.trim().length < 10} onClick={() => void decide(f, 'upheld')}>
                            Uphold
                          </Button>
                        )}
                        <Button variant="outline" size="sm" disabled={busy || reason.trim().length < 10} onClick={() => void decide(f, 'resolved')}>
                          Resolved
                        </Button>
                        {minor || isSuper ? (
                          <Button variant="destructive" size="sm" disabled={busy || reason.trim().length < (minor ? 10 : 20)} onClick={() => void decide(f, 'dismissed')}>
                            Dismiss
                          </Button>
                        ) : null}
                      </div>
                    ) : null}
                  </td>
                </tr>
              );
            })}
          </tbody>
        </table>
        {shown.length === 0 ? <p className="py-3 text-admin-fg-muted">No findings.</p> : null}
      </div>
    </div>
  );
}

/** The review findings of one version on the screen where the version is open: the runs with their actual cost, then the findings with their rule ids and
 *  decisions. `refreshKey` changes when the screen changed the version (a review started or ended), so the list reloads. */
export default function VersionFindings({ versionId, refreshKey = '', onChanged }: { versionId: string; refreshKey?: string | number; onChanged?: () => void }) {
  const detail = useAccData<{ vid: string; d: AccReviewDetail }>(async () => ({ vid: versionId, d: await aiCommandCentreApi.reviews(versionId) }), `${versionId}|${refreshKey}`);
  const det = detail.data && detail.data.vid === versionId ? detail.data.d : null;
  const open = (det?.findings ?? []).filter((f) => f.status === 'open').length;

  return (
    <section aria-label="Review findings" className="space-y-3 rounded-admin-lg border border-admin-border p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Checks, reviews and findings of this version{det ? ` (${open} open)` : ''}</p>
        <Button size="sm" variant="ghost" onClick={() => detail.reload()}>
          Refresh
        </Button>
      </div>
      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}
      {!det && detail.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
      {det ? (
        <>
          <ReviewRunList runs={det.runs} />
          <FindingsTable
            findings={det.findings}
            onChanged={() => {
              detail.reload();
              onChanged?.();
            }}
          />
        </>
      ) : null}
    </section>
  );
}
