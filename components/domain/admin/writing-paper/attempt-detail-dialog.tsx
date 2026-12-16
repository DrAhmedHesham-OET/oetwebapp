'use client';

/* eslint-disable @next/next/no-img-element -- page images are authorised blob: URLs, which next/image cannot optimise */

import { Fragment, useCallback, useEffect, useRef, useState, type ReactNode } from 'react';
import Link from 'next/link';
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/admin/ui/alert-dialog';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Checkbox } from '@/components/admin/ui/checkbox';
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from '@/components/admin/ui/dialog';
import { Skeleton } from '@/components/admin/ui/skeleton';
import { Textarea } from '@/components/admin/ui/textarea';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission } from '@/lib/admin-permissions';
import { fetchAuthorizedObjectUrl } from '@/lib/api';
import {
  approveWritingPaperAttempt,
  closeWritingPaperAttempt,
  retryGradingWritingPaperAttempt,
  correctAndRegradeWritingPaperAttempt,
  rereadAndRegradeWritingPaperAttempt,
  correctWritingPaperAttempt,
  getWritingPaperAdminAttempt,
  holdWritingPaperAttempt,
  releaseWritingPaperAttempt,
  requeueWritingPaperAttempt,
  requestWritingPaperReupload,
  writingPaperAdminPageContentPath,
} from '@/lib/writing/paper-api';
import type {
  WritingPaperAdminAttemptDetail,
  WritingPaperAdminAttemptRow,
  WritingPaperAdminPage,
  WritingPaperAdminSpan,
  WritingPaperCallStage,
} from '@/lib/writing/paper-types';
import { DASH, errorText, fmtCount, fmtDateTime, fmtUsd } from './format';
import { PaperIntegritySections } from './integrity-sections';
import { wordReviewTaskHref } from './word-review/routes';

export type AttemptActionKey = 'approve' | 'correct' | 'regrade' | 'reread' | 'reupload' | 'hold' | 'release' | 'requeue' | 'retryGrading' | 'close';

const STAGE_ORDER: WritingPaperCallStage[] = ['ocr', 'grade', 'review', 'canon', 'advisory'];
const STAGE_LABEL: Record<WritingPaperCallStage, string> = {
  ocr: 'Handwriting reads',
  grade: 'Grade',
  review: 'Review',
  canon: 'Canon detection',
  advisory: 'Jev advisory',
};

const NO_ACTION = new Set(['abandoned', 'in_progress']);

/**
 * Client-side hint only: the server decides which transition is legal. Unknown statuses keep every
 * action that is not clearly wrong available, so a new backend status never locks an admin out.
 */
export function canRunAction(action: AttemptActionKey, row: WritingPaperAdminAttemptRow): boolean {
  const status = row.status.toLowerCase();
  if (NO_ACTION.has(status)) return false;
  switch (action) {
    case 'release':
      return row.adminHold;
    case 'hold':
      return !row.adminHold && ['checking', 'reading_handwriting', 'delayed', 'held', 'verification_needed', 'needs_confirmation'].includes(status);
    case 'approve':
    case 'correct':
      return ['held', 'unable', 'delayed', 'needs_confirmation'].includes(status);
    case 'regrade':
    case 'reread':
      return ['assessing', 'completed'].includes(status) && row.submissionId !== null;
    case 'reupload':
    case 'requeue':
      return ['held', 'unable', 'delayed', 'checking', 'reading_handwriting', 'needs_confirmation'].includes(status);
    case 'retryGrading':
      return ['assessing', 'assessment_failed'].includes(status) && row.submissionId !== null;
    case 'close':
      return [
        'assessing', 'assessment_failed', 'unable', 'delayed', 'held', 'needs_reupload', 'needs_confirmation',
        'awaiting_word_review', 'checking', 'reading_handwriting',
      ].includes(status);
  }
}

export function statusVariant(status: string): 'success' | 'warning' | 'danger' | 'info' | 'muted' {
  switch (status.toLowerCase()) {
    case 'held':
    case 'verification_needed':
    case 'awaiting_word_review':
    case 'needs_confirmation':
    case 'needs_reupload':
    case 'delayed':
      return 'warning';
    case 'unable':
    case 'assessment_failed':
      return 'danger';
    case 'checking':
    case 'reading_handwriting':
    case 'assessing':
      return 'info';
    case 'ready':
    case 'completed':
      return 'success';
    default:
      return 'muted';
  }
}

/** Marks the first occurrence of each span in the text. A span that is not found is simply not marked; it is still listed below the text. */
function Highlighted({
  text,
  flags,
  crossed,
}: {
  text: string | null;
  flags: WritingPaperAdminSpan[];
  crossed: WritingPaperAdminSpan[];
}) {
  if (!text) return <p className="text-sm italic text-admin-fg-muted">No text from this read.</p>;

  const ranges: Array<{ start: number; end: number; crossed: boolean }> = [];
  const add = (spans: WritingPaperAdminSpan[], isCrossed: boolean) => {
    for (const span of spans) {
      if (!span.text) continue;
      const start = text.indexOf(span.text);
      if (start >= 0) ranges.push({ start, end: start + span.text.length, crossed: isCrossed });
    }
  };
  add(flags, false);
  add(crossed, true);
  ranges.sort((a, b) => a.start - b.start);

  const parts: ReactNode[] = [];
  let cursor = 0;
  ranges.forEach((r, i) => {
    if (r.start < cursor) return; // overlaps a range already marked
    if (r.start > cursor) parts.push(<Fragment key={`t${i}`}>{text.slice(cursor, r.start)}</Fragment>);
    parts.push(
      <mark
        key={`m${i}`}
        className={
          r.crossed
            ? 'rounded bg-[var(--admin-danger-tint)] px-0.5 text-danger-strong line-through'
            : 'rounded bg-[var(--admin-warning-tint)] px-0.5 text-admin-fg-strong underline decoration-[var(--admin-warning)] decoration-2'
        }
      >
        {text.slice(r.start, r.end)}
      </mark>,
    );
    cursor = r.end;
  });
  if (cursor < text.length) parts.push(<Fragment key="tail">{text.slice(cursor)}</Fragment>);

  return <p className="whitespace-pre-wrap break-words text-sm leading-6 text-admin-fg-default">{parts}</p>;
}

function PageImage({ attemptId, page }: { attemptId: string; page: WritingPaperAdminPage }) {
  const unavailable = page.removed || page.fileDeleted;
  const [url, setUrl] = useState<string | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    if (unavailable) return;
    let cancelled = false;
    let created: string | null = null;
    fetchAuthorizedObjectUrl(writingPaperAdminPageContentPath(attemptId, page.id))
      .then((objectUrl) => {
        if (cancelled) {
          URL.revokeObjectURL(objectUrl);
          return;
        }
        created = objectUrl;
        setUrl(objectUrl);
      })
      .catch(() => {
        if (!cancelled) setFailed(true);
      });
    return () => {
      cancelled = true;
      if (created) URL.revokeObjectURL(created);
    };
  }, [attemptId, page.id, unavailable]);

  const frame = 'flex min-h-40 items-center justify-center rounded-admin border border-admin-border bg-admin-bg-subtle p-2';
  if (unavailable) {
    return (
      <div className={frame}>
        <p className="text-center text-xs text-admin-fg-muted">
          {page.fileDeleted ? 'Original deleted after the retention period.' : 'Removed by the candidate before submitting.'}
        </p>
      </div>
    );
  }
  if (failed) return <div className={frame}><p className="text-center text-xs text-danger-strong" role="alert">The page image could not be loaded.</p></div>;
  if (!url) return <div className={frame}><Skeleton className="h-40 w-full" /></div>;
  if (page.contentType === 'application/pdf') {
    return (
      <div className={frame}>
        <a
          href={url}
          target="_blank"
          rel="noopener noreferrer"
          className="text-sm font-medium text-[var(--admin-primary)] underline underline-offset-4"
        >
          Open page {page.pageNo} (PDF) in a new tab
        </a>
      </div>
    );
  }
  return (
    <div className={frame}>
      <img
        src={url}
        alt={`Original handwritten page ${page.pageNo}`}
        className="max-h-[32rem] w-full object-contain"
        onError={() => setFailed(true)}
      />
    </div>
  );
}

function ReadColumn({
  title,
  text,
  flags,
  crossed,
}: {
  title: string;
  text: string | null;
  flags: WritingPaperAdminSpan[];
  crossed: WritingPaperAdminSpan[];
}) {
  return (
    <div className="min-w-0">
      <h5 className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">{title}</h5>
      <div className="mt-1 max-h-60 overflow-y-auto rounded-admin border border-admin-border bg-admin-bg-surface p-2">
        <Highlighted text={text} flags={flags} crossed={crossed} />
      </div>
    </div>
  );
}

function Fact({ label, value }: { label: string; value: ReactNode }) {
  return (
    <div className="min-w-0">
      <dt className="text-2xs font-semibold uppercase tracking-wide text-admin-fg-muted">{label}</dt>
      <dd className="mt-0.5 break-words text-sm text-admin-fg-strong">{value ?? DASH}</dd>
    </div>
  );
}

/** Actions that cannot be recalled ask first, in the admin's own dialog (never the browser's native prompt). */
const CONFIRMATIONS: Partial<Record<AttemptActionKey, { title: string; body: string; confirm: string }>> = {
  approve: {
    title: 'Approve the transcript as read?',
    body: 'It goes to billed grading and cannot be recalled.',
    confirm: 'Approve as read',
  },
  regrade: {
    title: 'Correct this transcript and regrade?',
    body: 'A new billed grading run assesses this text and replaces the candidate\'s current score and report. They are not charged again. The previous text and result stay in the audit trail.',
    confirm: 'Correct and regrade',
  },
  reread: {
    title: 'Read the pages again and regrade?',
    body: 'The pages are read again with the current second read within a minute or two, then a new billed grading run replaces the candidate\'s current score and report. Nobody checks the transcript. They are not charged again, the current result stays until the new read is done, and the previous text and result stay in the audit trail.',
    confirm: 'Read again and regrade',
  },
  reupload: {
    title: 'Ask the candidate to re-upload?',
    body: 'They are notified and the attempt waits for new pages.',
    confirm: 'Request re-upload',
  },
  retryGrading: {
    title: 'Retry the assessment of this letter?',
    body: 'The same letter, pages and transcript are assessed again. Nothing is uploaded again and no credit is added. It runs only when the letter is already paid for (a held credit, unlimited or free access) or the learner\'s own balance covers it; otherwise it is refused and nothing is charged.',
    confirm: 'Retry assessment',
  },
  close: {
    title: 'Close this attempt?',
    body: 'The attempt ends and the learner is told it could not be completed. A credit reserved for it goes back to the learner and a free-practice unit is returned; nothing is granted or charged. Pages and history are kept. A letter that is still running or already has a result cannot be closed, and this cannot be undone.',
    confirm: 'Close attempt',
  },
};

const ACTIONS: Array<{
  key: AttemptActionKey;
  label: string;
  variant: 'primary' | 'outline' | 'destructive';
  reasonRequired: boolean;
  done: string;
}> = [
  { key: 'approve', label: 'Approve as read', variant: 'primary', reasonRequired: false, done: 'Approved as read. The transcript goes to grading.' },
  { key: 'reupload', label: 'Request re-upload', variant: 'outline', reasonRequired: true, done: 'Re-upload requested. The candidate is asked for new photos.' },
  { key: 'hold', label: 'Hold', variant: 'outline', reasonRequired: true, done: 'Attempt held.' },
  { key: 'release', label: 'Release', variant: 'outline', reasonRequired: false, done: 'Hold released.' },
  { key: 'requeue', label: 'Requeue', variant: 'outline', reasonRequired: false, done: 'Requeued for processing.' },
  { key: 'retryGrading', label: 'Retry assessment', variant: 'outline', reasonRequired: false, done: 'The assessment was started again for the same letter.' },
  { key: 'close', label: 'Close attempt', variant: 'destructive', reasonRequired: true, done: 'Attempt closed. The learner has been told.' },
];

export function AttemptDetailDialog({
  attemptId,
  onClose,
  onChanged,
}: {
  attemptId: string;
  onClose: () => void;
  onChanged: () => void;
}) {
  const [detail, setDetail] = useState<WritingPaperAdminAttemptDetail | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [transcript, setTranscript] = useState('');
  const [reason, setReason] = useState('');
  const [keepRead, setKeepRead] = useState(false);
  const [busy, setBusy] = useState<AttemptActionKey | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [message, setMessage] = useState('');
  const [pendingConfirm, setPendingConfirm] = useState<{ key: AttemptActionKey; done: string } | null>(null);
  const { user } = useAuth();
  // The word review is Super Admin only (the API answers 403 to anyone else), so only they get the link.
  const canWordReview = user?.adminPermissions?.includes(AdminPermission.SystemAdmin) ?? false;
  const alive = useRef(true);

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  const apply = useCallback((d: WritingPaperAdminAttemptDetail) => {
    setDetail(d);
    setTranscript(d.transcriptText ?? '');
  }, []);

  const load = useCallback(async () => {
    setLoadError(null);
    try {
      const d = await getWritingPaperAdminAttempt(attemptId);
      if (alive.current) apply(d);
    } catch (err) {
      if (alive.current) setLoadError(errorText(err));
    }
  }, [attemptId, apply]);

  useEffect(() => {
    void load();
  }, [load]);

  const run = async (key: AttemptActionKey, done: string, confirmed = false) => {
    if (!detail) return;
    if (!confirmed && CONFIRMATIONS[key]) {
      setPendingConfirm({ key, done });
      return;
    }
    const trimmed = reason.trim();
    setBusy(key);
    setActionError(null);
    setMessage('');
    try {
      const calls: Record<AttemptActionKey, () => Promise<WritingPaperAdminAttemptDetail>> = {
        approve: () => approveWritingPaperAttempt(attemptId, trimmed || undefined),
        correct: () => correctWritingPaperAttempt(attemptId, transcript, trimmed),
        regrade: () => correctAndRegradeWritingPaperAttempt(attemptId, transcript, trimmed),
        reread: () => rereadAndRegradeWritingPaperAttempt(attemptId, trimmed),
        reupload: () => requestWritingPaperReupload(attemptId, trimmed || undefined),
        hold: () => holdWritingPaperAttempt(attemptId, trimmed || undefined),
        release: () => releaseWritingPaperAttempt(attemptId, trimmed || undefined),
        requeue: () => requeueWritingPaperAttempt(attemptId, trimmed || undefined, keepRead),
        retryGrading: () => retryGradingWritingPaperAttempt(attemptId, trimmed || undefined),
        close: () => closeWritingPaperAttempt(attemptId, trimmed),
      };
      const result = await calls[key]();
      onChanged();
      if (!alive.current) return;
      apply(result);
      setReason('');
      if (key === 'requeue') setKeepRead(false);
      setMessage(done);
    } catch (err) {
      if (alive.current) setActionError(errorText(err));
    } finally {
      if (alive.current) setBusy(null);
    }
  };

  const row = detail?.attempt;
  const aiCalls = detail
    ? [...(detail.ocrCallRows ?? []), ...detail.gradingCalls].sort((a, b) => a.at.localeCompare(b.at))
    : [];
  const stageTotals: Partial<Record<WritingPaperCallStage, { n: number; cost: number }>> = {};
  for (const c of aiCalls) {
    const t = (stageTotals[c.stage] ??= { n: 0, cost: 0 });
    t.n += 1;
    t.cost += c.costUsd;
  }
  const reasonMissing = reason.trim().length === 0;
  const transcriptChanged = detail ? transcript !== (detail.transcriptText ?? '') : false;

  const confirmCopy = pendingConfirm ? CONFIRMATIONS[pendingConfirm.key] : undefined;

  return (
    <Dialog open onOpenChange={(open) => { if (!open) onClose(); }}>
      <DialogContent size="xl">
        <DialogHeader>
          <DialogTitle>Paper-Based attempt review</DialogTitle>
          <DialogDescription>
            {row ? `${row.profession} - attempt ${row.id}` : `Attempt ${attemptId}`}
          </DialogDescription>
        </DialogHeader>

        {loadError ? (
          <div role="alert" className="space-y-2 text-sm text-danger-strong">
            <p>{loadError}</p>
            <Button variant="outline" size="sm" onClick={() => void load()}>Try again</Button>
          </div>
        ) : !detail || !row ? (
          <Skeleton className="h-64 w-full" />
        ) : (
          <div className="space-y-6">
            <dl className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
              <Fact label="Status" value={<Badge variant={statusVariant(row.status)}>{row.status}</Badge>} />
              {canWordReview && row.status.toLowerCase() === 'awaiting_word_review' ? (
                <Fact
                  label="Word review"
                  value={
                    <Link href={wordReviewTaskHref(row.id)} className="font-medium text-[var(--admin-primary)] underline underline-offset-4">
                      Open word review
                    </Link>
                  }
                />
              ) : null}
              <Fact
                label="Verification"
                value={row.verificationState === 'approved' && !detail.adminConfirmed ? 'approved automatically (nobody checked it)' : row.verificationState}
              />
              <Fact label="Admin hold" value={row.adminHold ? <Badge variant="warning">Held by admin</Badge> : 'No'} />
              <Fact label="Late upload" value={row.submittedLate ? <Badge variant="warning">Late</Badge> : 'No'} />
              <Fact label="User id" value={row.userId} />
              <Fact label="Scenario" value={row.scenarioId} />
              <Fact label="Pages" value={fmtCount(row.pageCount)} />
              <Fact label="Submission" value={row.submissionId ?? 'Not created yet'} />
              <Fact label="Created" value={fmtDateTime(row.createdAt)} />
              <Fact label="Upload completed" value={fmtDateTime(row.uploadCompletedAt)} />
              <Fact label="Processing completed" value={fmtDateTime(row.processingCompletedAt)} />
              <Fact label="Process attempts" value={fmtCount(row.processAttempts)} />
              <Fact label="Last error code" value={row.lastErrorCode ?? DASH} />
              <Fact label="OCR calls" value={fmtCount(detail.ocrCalls)} />
              <Fact label="OCR cost" value={fmtUsd(detail.ocrCostUsd)} />
              <Fact label="OCR version" value={detail.ocrVersion ?? DASH} />
              {row.statusReason ? <Fact label="Status reason" value={row.statusReason} /> : null}
              {detail.creditHolds && detail.creditHolds.length > 0 ? (
                <Fact
                  label="Assessment credit"
                  value={detail.creditHolds
                    .map((h) => `${h.kind}: ${h.state}, ${h.units === 0 ? 'no units (unlimited or free)' : `${h.units} unit${h.units === 1 ? '' : 's'}`}`)
                    .join(' | ')}
                />
              ) : (
                <Fact label="Assessment credit" value="No hold recorded" />
              )}
              {detail.submission ? (
                <>
                  <Fact label="Letter status" value={detail.submission.status} />
                  <Fact label="Grade runs / re-queues" value={`${fmtCount(detail.submission.gradeEpoch)} / ${fmtCount(detail.submission.autoRetryCount)}`} />
                  <Fact label="Grading-side calls" value={fmtCount(detail.gradingCalls.length)} />
                  <Fact label="Grading-side cost" value={fmtUsd(detail.gradingCostUsd)} />
                  <Fact label="All AI calls" value={fmtCount(aiCalls.length)} />
                  <Fact label="Cash API spend" value={fmtUsd(detail.cashCostUsd)} />
                  <Fact label="Subscription-equivalent (not cash)" value={fmtUsd(detail.subscriptionEquivalentUsd)} />
                  <Fact label="Total estimate (cash + equivalent)" value={fmtUsd(detail.totalCostUsd)} />
                </>
              ) : null}
            </dl>

            {aiCalls.length > 0 ? (
              <section aria-label="AI calls for this letter" className="overflow-x-auto rounded-admin-lg border border-admin-border p-3">
                <h4 className="text-sm font-semibold text-admin-fg-strong">Every AI call for this letter</h4>
                <p className="mt-1 text-xs text-admin-fg-muted">
                  {STAGE_ORDER.flatMap((s) => {
                    const t = stageTotals[s];
                    return t ? [`${STAGE_LABEL[s]} ${t.n} · ${fmtUsd(t.cost)}`] : [];
                  }).join('   |   ')}
                </p>
                <table className="mt-2 w-full text-left text-xs">
                  <thead className="text-admin-fg-muted">
                    <tr>
                      <th className="pr-3 font-medium">Time</th>
                      <th className="pr-3 font-medium">Stage</th>
                      <th className="pr-3 font-medium">Feature</th>
                      <th className="pr-3 font-medium">Provider / model</th>
                      <th className="pr-3 font-medium">Outcome</th>
                      <th className="pr-3 font-medium">Tokens in / out</th>
                      <th className="pr-3 font-medium">Seconds</th>
                      <th className="pr-3 font-medium">Cost</th>
                      <th className="font-medium">Tied by</th>
                    </tr>
                  </thead>
                  <tbody>
                    {aiCalls.map((c, i) => (
                      <tr key={`g${i}`} className="border-t border-admin-border">
                        <td className="py-1 pr-3">{fmtDateTime(c.at)}</td>
                        <td className="py-1 pr-3">{STAGE_LABEL[c.stage] ?? c.stage}</td>
                        <td className="py-1 pr-3">{c.featureCode}{c.promptTemplateId ? ` (${c.promptTemplateId})` : ''}</td>
                        <td className="py-1 pr-3">{c.provider ?? DASH} / {c.model ?? DASH}</td>
                        <td className="py-1 pr-3">{c.outcome}{c.errorCode ? ` (${c.errorCode})` : ''}{c.attemptNumber ? ` #${c.attemptNumber}` : ''}</td>
                        <td className="py-1 pr-3">{fmtCount(c.promptTokens)} / {fmtCount(c.completionTokens)}</td>
                        <td className="py-1 pr-3">{(c.latencyMs / 1000).toFixed(1)}</td>
                        <td className="py-1 pr-3">{c.isSubscription ? `${fmtUsd(c.costUsd)} est. (subscription)` : fmtUsd(c.cashUsd)}</td>
                        <td className="py-1">{c.link === 'exact' ? 'Operation' : 'Learner + time'}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                <p className="mt-2 text-xs text-admin-fg-muted">
                  &ldquo;Operation&rdquo; rows are tied to this letter through their AI operation. &ldquo;Learner + time&rdquo; rows have no operation link
                  (canon detection, some Jev calls, failed reviewer attempts, handwriting reads), so they are matched by learner inside the letter&rsquo;s processing
                  window. Failed attempts record $0. Costs are internal estimates, not invoices.
                </p>
              </section>
            ) : null}

            <PaperIntegritySections detail={detail} />

            {detail.flags.length + detail.crossedOut.length > 0 ? (
              <section aria-label="Flagged and crossed-out spans" className="rounded-admin-lg border border-admin-border p-3">
                <h4 className="text-sm font-semibold text-admin-fg-strong">Why this was flagged</h4>
                <ul className="mt-2 space-y-1 text-sm">
                  {detail.flags.map((f, i) => (
                    <li key={`f${i}`}>
                      <Badge variant="warning" size="sm">Flag</Badge>{' '}
                      <span className="text-admin-fg-muted">page {f.page}, {f.kind}:</span>{' '}
                      <span className="font-medium text-admin-fg-strong">&ldquo;{f.text}&rdquo;</span>{' '}
                      <span className="text-admin-fg-muted">{f.reason}</span>
                    </li>
                  ))}
                  {detail.crossedOut.map((f, i) => (
                    <li key={`c${i}`}>
                      <Badge variant="danger" size="sm">Crossed out</Badge>{' '}
                      <span className="text-admin-fg-muted">page {f.page}:</span>{' '}
                      <span className="font-medium text-admin-fg-strong line-through">{f.text}</span>{' '}
                      <span className="text-admin-fg-muted">{f.reason}</span>
                    </li>
                  ))}
                </ul>
              </section>
            ) : null}

            <section aria-label="Pages and reads" className="space-y-4">
              <h4 className="text-sm font-semibold text-admin-fg-strong">Pages beside both reads</h4>
              {detail.pages.length === 0 ? (
                <p className="text-sm text-admin-fg-muted">No pages.</p>
              ) : detail.pages.map((p) => {
                const flags = detail.flags.filter((s) => s.page === p.pageNo);
                const crossed = detail.crossedOut.filter((s) => s.page === p.pageNo);
                return (
                  <article key={p.id} className="rounded-admin-lg border border-admin-border p-3">
                    <div className="flex flex-wrap items-center gap-2">
                      <h5 className="text-sm font-semibold text-admin-fg-strong">Page {p.pageNo}</h5>
                      <Badge variant="muted" size="sm">{p.source}</Badge>
                      <Badge variant={p.quality === 'ok' ? 'success' : 'warning'} size="sm">quality: {p.quality}</Badge>
                      <Badge variant="info" size="sm">OCR: {p.ocrState}</Badge>
                      {p.removed ? <Badge variant="muted" size="sm">Removed</Badge> : null}
                    </div>
                    {p.qualityMessage ? <p className="mt-1 text-xs text-admin-fg-muted">{p.qualityMessage}</p> : null}
                    {p.ocrError ? <p className="mt-1 text-xs text-danger-strong">OCR error: {p.ocrError}</p> : null}
                    <div className="mt-3 grid gap-3 lg:grid-cols-2">
                      <PageImage key={p.id} attemptId={attemptId} page={p} />
                      <div className="space-y-3">
                        <ReadColumn title="Read 1" text={p.ocrPrimaryText} flags={flags} crossed={crossed} />
                        <ReadColumn
                          title={p.secondReadComplete === false ? `Read 2 (stopped early: ${p.secondReadFinishReason ?? 'unknown'})` : 'Read 2'}
                          text={p.ocrSecondaryText}
                          flags={flags}
                          crossed={crossed}
                        />
                      </div>
                    </div>
                  </article>
                );
              })}
              <p className="text-xs text-admin-fg-muted">
                <mark className="rounded bg-[var(--admin-warning-tint)] px-0.5">Highlighted</mark> text is a flagged span;{' '}
                <mark className="rounded bg-[var(--admin-danger-tint)] px-0.5 text-danger-strong line-through">struck through</mark> text is
                crossed out on the paper. Only the first occurrence of each span is marked; all are listed above.
              </p>
            </section>

            <section aria-label="Transcript and actions" className="space-y-3">
              <Textarea
                label="Transcript sent to grading"
                hint="Prefilled with the current transcript. Edit it only to fix a reading error; the before and after are audited."
                rows={10}
                value={transcript}
                onChange={(e) => setTranscript(e.target.value)}
                disabled={busy !== null}
              />
              <Textarea
                label="Reason"
                hint="Required for Correct transcript, Correct and regrade, Read again and regrade, Request re-upload, Hold and Close attempt. Optional for the rest. It is written to the audit trail."
                rows={2}
                value={reason}
                onChange={(e) => setReason(e.target.value)}
                disabled={busy !== null}
              />
              <div className="flex flex-wrap gap-2">
                <Button
                  variant="primary"
                  size="sm"
                  disabled={!canRunAction('correct', row) || !transcriptChanged || reasonMissing || transcript.trim() === '' || busy !== null}
                  loading={busy === 'correct'}
                  onClick={() => void run('correct', 'Transcript corrected. The corrected text goes to grading.')}
                >
                  Correct transcript
                </Button>
                <Button
                  variant="primary"
                  size="sm"
                  disabled={!canRunAction('regrade', row) || reasonMissing || transcript.trim() === '' || busy !== null}
                  loading={busy === 'regrade'}
                  onClick={() => void run('regrade', 'Transcript corrected. The letter is back in the grading queue and its result will be replaced.')}
                >
                  Correct and regrade
                </Button>
                <Button
                  variant="outline"
                  size="sm"
                  disabled={!canRunAction('reread', row) || reasonMissing || busy !== null}
                  loading={busy === 'reread'}
                  onClick={() => void run('reread', 'Requested. The pages will be read again and the result replaced when that is done.')}
                >
                  Read again and regrade
                </Button>
                {ACTIONS.map((a) => (
                  <Button
                    key={a.key}
                    variant={a.variant}
                    size="sm"
                    disabled={!canRunAction(a.key, row) || (a.reasonRequired && reasonMissing) || busy !== null}
                    loading={busy === a.key}
                    onClick={() => void run(a.key, a.done)}
                  >
                    {a.label}
                  </Button>
                ))}
              </div>
              <Checkbox
                checked={keepRead}
                onCheckedChange={(value) => setKeepRead(value === true)}
                disabled={!canRunAction('requeue', row) || busy !== null}
                label="Keep pages that were already read (saves a re-read)"
                description="Applies to Requeue only. A page with a stored handwriting read is not read again; the other pages are. Leave unchecked to read every page again."
              />
              <p className="text-xs text-admin-fg-muted">
                Actions that do not apply to the current status are disabled; the server makes the final decision.
                Correct and regrade works on a letter that has already gone to assessment, with the text changed or left as read, and records that you checked it. Read again and regrade reads the pages again with no person involved. Nothing waits for either.
              </p>
              <div aria-live="polite" role="status" className="text-sm text-success-strong empty:hidden">{message}</div>
              {actionError ? <p role="alert" className="text-sm text-danger-strong">{actionError}</p> : null}
            </section>
          </div>
        )}

        <AlertDialog open={pendingConfirm !== null} onOpenChange={(open) => { if (!open) setPendingConfirm(null); }}>
          <AlertDialogContent>
            <AlertDialogHeader>
              <AlertDialogTitle>{confirmCopy?.title}</AlertDialogTitle>
              <AlertDialogDescription>{confirmCopy?.body}</AlertDialogDescription>
            </AlertDialogHeader>
            <AlertDialogFooter>
              <AlertDialogCancel>Cancel</AlertDialogCancel>
              <AlertDialogAction
                onClick={() => {
                  const next = pendingConfirm;
                  setPendingConfirm(null);
                  if (next) void run(next.key, next.done, true);
                }}
              >
                {confirmCopy?.confirm}
              </AlertDialogAction>
            </AlertDialogFooter>
          </AlertDialogContent>
        </AlertDialog>
      </DialogContent>
    </Dialog>
  );
}
