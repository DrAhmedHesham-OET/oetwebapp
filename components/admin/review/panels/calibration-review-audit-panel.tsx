'use client';

/**
 * Admin · Review · Calibration · Reviewer audit (owner directive 23 Oct 2026).
 *
 * The newest Speaking grades (cards and Full Mocks) with what the secondary reviewer did: the first assessor's scores, every
 * score the reviewer proposed with its reason and quotes, what was actually applied, the mode (advisory / apply) and which
 * provider and model reviewed. Read-only. It shows AI results, so it is kept apart from the blind marking pages.
 */
import { useEffect, useState } from 'react';
import { ListChecks } from 'lucide-react';
import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { InlineAlert } from '@/components/ui/alert';
import { adminListSpeakingReviewAudit, type SpeakingReviewAuditRow } from '@/lib/api/speaking-grader-calibration';

const LABEL: Record<string, string> = {
  intelligibility: 'Intelligibility',
  fluency: 'Fluency',
  appropriateness: 'Appropriateness',
  grammarExpression: 'Grammar and expression',
  relationshipBuilding: 'Relationship building',
  patientPerspective: 'Patient perspective',
  structure: 'Providing structure',
  informationGathering: 'Information gathering',
  informationGiving: 'Information giving',
};

function statusVariant(status?: string) {
  if (status === 'ran' || status === 'advisory') return 'info' as const;
  if (status === 'unchanged') return 'success' as const;
  if (status === 'unavailable' || status === 'failed') return 'danger' as const;
  return 'secondary' as const;
}

export default function CalibrationReviewAuditPanel() {
  const [rows, setRows] = useState<SpeakingReviewAuditRow[] | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    adminListSpeakingReviewAudit(50)
      .then((next) => {
        if (!cancelled) setRows(next);
      })
      .catch((err: unknown) => {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Could not load the reviewer audit.');
      });
    return () => {
      cancelled = true;
    };
  }, []);

  return (
    <AdminTableLayout
      title="Speaking reviewer audit"
      description="What the second assessor proposed on each recent grade, why, and what candidates actually got."
      eyebrow="Speaking"
      icon={<ListChecks className="h-5 w-5" />}
      banner={error ? <InlineAlert variant="error">{error}</InlineAlert> : undefined}
    >
      {!rows ? (
        error ? (
          <div className="p-8 text-center text-sm text-admin-fg-muted">The audit could not be loaded.</div>
        ) : (
          <div className="p-6"><Skeleton className="h-48 w-full rounded-admin-lg" /></div>
        )
      ) : rows.length === 0 ? (
        <div className="p-8 text-center text-sm text-admin-fg-muted">No Speaking grade yet.</div>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full text-sm">
            <thead className="bg-admin-bg-subtle text-left text-xs uppercase tracking-wide text-admin-fg-muted">
              <tr>
                <th scope="col" className="p-3">Graded</th>
                <th scope="col" className="p-3">Grader</th>
                <th scope="col" className="p-3">Reviewer</th>
                <th scope="col" className="p-3">Proposed and applied</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-admin-border align-top">
              {rows.map((row) => {
                const review = row.review;
                const proposals = review?.proposals ?? [];
                const applied = review?.changes ?? [];
                return (
                  <tr key={row.assessmentId}>
                    <td className="p-3">
                      <p className="tabular-nums">{new Date(row.generatedAt).toLocaleString()}</p>
                      <p className="text-xs text-admin-fg-muted">
                        {row.kind === 'full_mock' ? 'Full Mock' : 'Card'} · {row.scaled}/500
                      </p>
                    </td>
                    <td className="p-3">
                      <p>{row.provider}/{row.modelId}</p>
                      <p className="text-xs text-admin-fg-muted"><code>{row.graderVersion ?? 'Not recorded'}</code></p>
                    </td>
                    <td className="p-3">
                      {review ? (
                        <>
                          <div className="flex flex-wrap items-center gap-2">
                            <Badge variant={statusVariant(review.status)}>{review.status ?? 'unknown'}</Badge>
                            {review.mode ? <Badge variant="secondary">{review.mode}</Badge> : null}
                          </div>
                          <p className="mt-1 text-xs text-admin-fg-muted">
                            {review.provider ?? 'no route'}{review.model ? `/${review.model}` : ''}
                            {review.fallbackReason ? ` · ${review.fallbackReason}` : ''}
                          </p>
                          {review.templateId ? <p className="text-xs text-admin-fg-muted"><code>{review.templateId}</code></p> : null}
                        </>
                      ) : (
                        <span className="text-xs text-admin-fg-muted">Not recorded</span>
                      )}
                    </td>
                    <td className="p-3">
                      {proposals.length === 0 && applied.length === 0 ? (
                        <span className="text-xs text-admin-fg-muted">No change proposed</span>
                      ) : (
                        <ul className="space-y-2">
                          {proposals.map((p) => (
                            <li key={p.criterion}>
                              <p className="font-medium">
                                {LABEL[p.criterion] ?? p.criterion}: {p.from} → {p.proposed}
                                {applied.some((c) => c.criterion === p.criterion) ? ' (applied)' : ' (not applied)'}
                              </p>
                              {p.rationale ? <p className="text-xs text-admin-fg-muted">{p.rationale}</p> : null}
                              {p.evidenceQuotes.length > 0 ? (
                                <p className="text-xs italic text-admin-fg-muted">“{p.evidenceQuotes.join('” · “')}”</p>
                              ) : null}
                            </li>
                          ))}
                          {proposals.length === 0
                            ? applied.map((c) => (
                              <li key={c.criterion} className="text-xs">
                                {LABEL[c.criterion] ?? c.criterion}: {c.from} → {c.to} (applied; reason not recorded before 23 Oct 2026)
                              </li>
                            ))
                            : null}
                        </ul>
                      )}
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </AdminTableLayout>
  );
}
