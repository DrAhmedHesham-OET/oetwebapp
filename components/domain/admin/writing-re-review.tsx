'use client';

import { useCallback, useEffect, useState } from 'react';
import { RefreshCw, RotateCcw } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { Label } from '@/components/admin/ui/label';
import { Textarea } from '@/components/admin/ui/textarea';
import {
  getWritingReReview,
  queueWritingReReview,
  type WritingReReviewListing,
  type WritingReReviewRecent,
} from '@/lib/api/writing-re-review';

const ACTION_LABEL: Record<string, string> = {
  'writing.rereview.applied': 'Result replaced',
  'writing.rereview.kept_existing': 'Kept the existing result (the review would lower it)',
  'writing.rereview.refused': 'Not re-reviewed',
};

function scoreLine(row: WritingReReviewRecent) {
  if (row.refusal) return row.refusal.replace(/_/g, ' ');
  if (row.scaledBefore === null) return '';
  return `${row.scaledBefore} to ${row.scaledAfter}/500, raw ${row.rawBefore} to ${row.rawAfter}/38`;
}

/**
 * Writing hub panel: lists the finished letters that were released without a review or whose stored result still scores
 * valid wording, and queues the secondary reviewer on their stored first-stage grade. A reviewer outage leaves a result
 * as it is. Runs only on this click, never on a schedule.
 */
export function WritingReReview() {
  const [listing, setListing] = useState<WritingReReviewListing | null>(null);
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setListing(await getWritingReReview());
    } catch (e) {
      setMessage(`Could not load the list: ${(e as Error).message}`);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  const ready = (listing?.candidates ?? []).filter(
    (c) => c.blocked === null && c.jobState !== 'queued' && c.jobState !== 'processing',
  );

  async function queue() {
    setBusy(true);
    setMessage(null);
    try {
      const { queued } = await queueWritingReReview(ready.map((c) => c.submissionId), reason.trim());
      setMessage(`${queued} queued. Each review can take several minutes; refresh to follow them.`);
      await load();
    } catch (e) {
      setMessage(`Could not queue them: ${(e as Error).message}`);
    } finally {
      setBusy(false);
    }
  }

  return (
    <Card>
      <CardHeader>
        <CardTitle>Re-review finished letters</CardTitle>
        <CardDescription>
          Letters released without a review after a reviewer outage, and letters whose stored result still scores valid
          wording. The reviewer runs on the stored first-stage grade under the current rules: no new first-stage grade and no
          credit is used. A result is replaced only when the review succeeds, it is not lowered unless the admin setting
          &ldquo;Admin re-review may lower a released result&rdquo; is on, and the candidate is told when a score changes.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        <div className="space-y-1">
          <Label htmlFor="writing-re-review-reason">Reason (kept in the audit trail)</Label>
          <Textarea
            id="writing-re-review-reason"
            rows={2}
            value={reason}
            onChange={(e) => setReason(e.target.value)}
          />
        </div>
        <div className="flex flex-wrap gap-2">
          <Button
            variant="outline"
            size="sm"
            disabled={busy || ready.length === 0 || reason.trim().length === 0}
            onClick={() => void queue()}
          >
            <RotateCcw className="h-4 w-4" aria-hidden="true" />
            {busy ? 'Queuing...' : `Re-review all listed (${ready.length})`}
          </Button>
          <Button variant="outline" size="sm" disabled={busy} onClick={() => void load()}>
            <RefreshCw className="h-4 w-4" aria-hidden="true" />
            Refresh
          </Button>
        </div>
        {message ? <p className="text-admin-fg-muted">{message}</p> : null}
        {listing ? (
          listing.candidates.length === 0 ? (
            <p className="text-admin-fg-muted">No letter needs a re-review.</p>
          ) : (
            <ul className="space-y-1">
              {listing.candidates.map((c) => (
                <li key={c.submissionId} className="flex flex-wrap items-start gap-2">
                  <Badge variant={c.jobState === 'failed' ? 'danger' : c.blocked ? 'warning' : 'muted'}>
                    {c.blocked ? 'Blocked' : c.jobState}
                  </Badge>
                  <span className="min-w-0 flex-1 text-admin-fg-default">
                    {c.profession}, {new Date(c.submittedAt).toLocaleDateString()}, {c.score ?? 'no score'}/500 (raw {c.rawTotal}/38),{' '}
                    {c.inputSource === 'paper-ocr' ? 'handwritten' : 'typed'}
                    <span className="text-admin-fg-muted">
                      {' '}
                      {c.reason === 'unreviewed'
                        ? 'Released without a review.'
                        : c.reason === 'source_grounding'
                          ? `Calls a fact missing from the case notes that is in them: "${c.detail ?? ''}".`
                          : `Scores valid wording: "${c.detail ?? ''}".`}
                      {c.blocked ? ` ${c.blocked}` : ''}
                      {c.jobState === 'failed' && c.jobMessage ? ` ${c.jobMessage}` : ''}
                    </span>
                  </span>
                </li>
              ))}
            </ul>
          )
        ) : null}
        {listing && listing.recent.length > 0 ? (
          <div className="space-y-1">
            <p className="font-medium text-admin-fg-default">Recent re-reviews</p>
            <ul className="space-y-1 text-admin-fg-muted">
              {listing.recent.map((r) => (
                <li key={`${r.submissionId}-${r.at}`}>
                  {new Date(r.at).toLocaleString()}: {ACTION_LABEL[r.action] ?? r.action} {scoreLine(r)}{' '}
                  <span className="font-mono text-xs">{r.submissionId.slice(0, 8)}</span>
                </li>
              ))}
            </ul>
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}
