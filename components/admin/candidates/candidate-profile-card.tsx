'use client';

import { useEffect, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { fetchCandidateDetail, type CandidateDetail } from '@/lib/api/admin-candidates';
import { isApiError } from '@/lib/api/client';

/**
 * The candidate's whole picture on the user page: contact, exam, membership, credits, activity and consent, read from the same join as
 * the database. The grant, extend and freeze controls stay in the tabs below, so nothing is rebuilt here. Non-learners have no row, so it hides.
 */
export function CandidateProfileCard({ userId }: { userId: string }) {
  const [detail, setDetail] = useState<CandidateDetail | null>(null);
  const [failed, setFailed] = useState(false);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    let cancelled = false;
    fetchCandidateDetail(userId)
      .then((value) => {
        if (!cancelled) setDetail(value);
      })
      .catch((error) => {
        if (cancelled) return;
        setDetail(null);
        // 404 means this account is not a learner, so the card stays hidden. Anything else is a real failure.
        setFailed(!(isApiError(error) && error.status === 404));
      });
    return () => {
      cancelled = true;
    };
  }, [userId, attempt]);

  if (failed) {
    return (
      <InlineAlert
        variant="error"
        title="Candidate summary could not be loaded"
        action={
          <Button
            variant="outline"
            size="sm"
            onClick={() => {
              setFailed(false);
              setAttempt((n) => n + 1);
            }}
          >
            Retry
          </Button>
        }
      >
        The rest of this page is unaffected.
      </InlineAlert>
    );
  }

  if (!detail) return null;

  return (
    <details className="rounded-md border border-admin-border p-3">
      <summary className="cursor-pointer text-sm font-semibold text-admin-fg-strong">
        Candidate summary
        {detail.flags.map((flag) => (
          <Badge key={flag} variant="warning" className="ml-2">{flag}</Badge>
        ))}
      </summary>
      <div className="mt-3 grid gap-4 md:grid-cols-2 xl:grid-cols-3">
        {detail.groups.map((group) => (
          <div key={group.group}>
            <h4 className="mb-1 text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">{group.group}</h4>
            <dl className="space-y-1 text-sm">
              {group.fields.map((field) => (
                <div key={field.label} className="flex justify-between gap-3">
                  <dt className="text-admin-fg-muted">{field.label}</dt>
                  <dd className="break-all text-right text-admin-fg-strong">{field.value}</dd>
                </div>
              ))}
            </dl>
          </div>
        ))}
      </div>
    </details>
  );
}
