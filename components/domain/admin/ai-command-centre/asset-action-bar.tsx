'use client';

import { useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { aiCommandCentreApi, withSpendConfirmation, type AccActionKey, type AccApprovalStatus } from '@/lib/api/ai-command-centre';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, usd, useAccData } from './shared';
import { useAccUrlState } from './url-state';
import VersionFindings from './version-findings';

export type ReviewProfile = 'light' | 'standard' | 'deep';
type WhereUsed = Awaited<ReturnType<typeof aiCommandCentreApi.whereUsed>>;

const PROFILES: ReviewProfile[] = ['light', 'standard', 'deep'];
const PROFILE_LABELS: Record<ReviewProfile, string> = {
  light: 'Light: two reviewers',
  standard: 'Standard: three reviewers, two providers',
  deep: 'Deep: five reviewers, two providers',
};
const ACTION_NAMES: Record<AccActionKey, string> = {
  start_review: 'Start review',
  stop_review: 'Stop review',
  retry_review: 'Retry review',
  approve: 'Approve',
  stage: 'Stage',
  publish: 'Publish',
  unpublish: 'Unpublish',
  rollback: 'Roll back to this version',
};
const CHECK_TONE = { ok: 'success', missing: 'muted', stale: 'warning', failed: 'danger', pending: 'info' } as const;

export interface AssetActionBarProps {
  versionId: string;
  /** Changes when the host changed the version (a check ran, a decision was recorded), so the status is read again. */
  refreshKey?: string | number;
  /** Called when the version's state moved: after an action here, or when a running review ended. The host reloads what it shows. */
  onChanged?: () => void;
  /** Other wording for the review profiles (Speaking reviews add simulations). */
  profileLabels?: Partial<Record<ReviewProfile, string>>;
  /** A reason on the host's side why a review with this profile cannot start (Speaking: paid simulations are off). The server still decides. */
  startBlock?: (profile: ReviewProfile) => string | null;
  /** A host whose publication needs its own choices (Speaking: the platform card and the mock-set placement) gives its own way in. The bar then shows that
   *  button with the server's publish state, and no generic targets box. */
  publishVia?: { label: string; onOpen: () => void };
  /** The hub tab this bar is on, so it does not link to itself. */
  here?: 'review' | 'library';
}

/** The owner's one-screen workflow for one exact version: its state in plain words, what blocks it, what the next paid step would cost, and every action
 *  (review, approve, stage, publish, unpublish, roll back) with the reason when it is not available. The server decides what is allowed and performs every
 *  action through the existing endpoints; this only shows its answer. Approval never publishes. Reading the status never starts a paid call. */
export default function AssetActionBar({ versionId, refreshKey = '', onChanged, profileLabels, startBlock, publishVia, here }: AssetActionBarProps) {
  const url = useAccUrlState();
  const [profile, setProfile] = useState<ReviewProfile>('standard');
  const [batch, setBatch] = useState(false);
  // "Run as batch" is offered only while the admin switch aicc.batch.enabled is on.
  const batchInfo = useAccData(() => aiCommandCentreApi.batchStatus(), 'batch-status');
  const batchOffered = batchInfo.data?.enabled === true;
  const asBatch = batch && batchOffered;
  const batchHours = batchInfo.data?.maxWaitHours ?? 24;
  const batchPrice = !batchInfo.data || batchInfo.data.discountPercent === 50 ? 'about half price' : `about ${batchInfo.data.discountPercent}% off`;
  const status = useAccData<{ vid: string; profile: ReviewProfile; batch: boolean; s: AccApprovalStatus }>(
    async () => ({ vid: versionId, profile, batch: asBatch, s: await aiCommandCentreApi.approvalStatus(versionId, profile, asBatch) }),
    `${versionId}|${profile}|${asBatch}|${refreshKey}`,
  );
  // The status belongs to the version that was asked for; never show another version's state or buttons.
  const st = status.data && status.data.vid === versionId ? status.data.s : null;
  const estimateIsCurrent = status.data?.profile === profile && status.data?.batch === asBatch;

  const action = (key: AccActionKey) => st?.actions.find((a) => a.key === key) ?? null;
  const allowed = (key: AccActionKey) => action(key)?.allowed === true;
  const needsWhereUsed = allowed('unpublish') || allowed('rollback');
  const used = useAccData<WhereUsed | null>(
    () => (st && needsWhereUsed ? aiCommandCentreApi.whereUsed(st.assetId) : Promise.resolve(null)),
    `wu:${st?.assetId ?? 'none'}|${needsWhereUsed}|${refreshKey}`,
  );

  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);
  const [overrideReason, setOverrideReason] = useState('');
  const [targets, setTargets] = useState('');
  const [reason, setReason] = useState('');
  const [confirmUsed, setConfirmUsed] = useState(false);

  // A queued or running review finishes in the background worker: keep reading the status until it ends.
  const reviewActive = st ? st.status === 'in_review' || st.status === 're_review' || st.latestReview?.status === 'queued' || st.latestReview?.status === 'running' : false;
  // While a review runs and batches are on: when the batch it waits for was submitted (null when it is not waiting on one).
  const batchWait = useAccData<string | null>(
    async () => {
      if (!(reviewActive && batchOffered)) return null;
      const detail = await aiCommandCentreApi.reviews(versionId);
      return detail.runs.find((r) => r.batchSubmittedAt)?.batchSubmittedAt ?? null;
    },
    `bw:${versionId}|${reviewActive}|${batchOffered}`,
  );
  const reloadStatus = status.reload;
  const reloadBatchWait = batchWait.reload;
  useEffect(() => {
    if (!reviewActive) return;
    const t = setInterval(() => {
      reloadStatus();
      reloadBatchWait();
    }, 10000);
    return () => clearInterval(t);
  }, [reviewActive, reloadStatus, reloadBatchWait]);

  // Tell the host once whenever the version's state moved (an action here, or a review that ended in the worker).
  const stamp = st ? `${st.status}|${st.latestReview?.status ?? ''}|${st.approvalsRecorded}` : null;
  const seen = useRef<{ vid: string; stamp: string } | null>(null);
  useEffect(() => {
    if (!stamp) return;
    const previous = seen.current;
    seen.current = { vid: versionId, stamp };
    if (previous && previous.vid === versionId && previous.stamp !== stamp) onChanged?.();
    // `onChanged` is rebuilt by the host on every render; the stamp is the real trigger.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [stamp, versionId]);

  async function run(fn: () => Promise<string | null>) {
    setBusy(true);
    setMessage(null);
    try {
      const text = await fn();
      setMessage(text ? { tone: 'ok', text } : { tone: 'info', text: 'Nothing was started and nothing was charged.' });
      setConfirmUsed(false);
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
      status.reload();
      used.reload();
    }
  }

  if (!st) {
    return (
      <section aria-label="Version workflow" className="space-y-2 rounded-admin-lg border border-admin-border p-3 text-sm">
        {status.error ? <Notice tone="error">{status.error}</Notice> : <p className="text-admin-fg-muted">Reading the state of this version...</p>}
      </section>
    );
  }

  const estimate = estimateIsCurrent ? st.reviewEstimate : null;
  const hostBlock = startBlock?.(profile) ?? null;
  const startAction = action('start_review');
  const startReason = startAction?.allowed ? hostBlock : (startAction?.reason ?? null);
  const canStart = startAction?.allowed === true && !hostBlock;
  const withFallbackUsd = estimate ? (estimate.withFallbackUsd ?? estimate.totalUsd + estimate.fallbackExtraUsd) : null;
  const resumedRoles = estimate?.resumedRoles ?? 0;

  const parsedTargets = targets
    .split(',')
    .map((t) => t.trim())
    .filter(Boolean)
    .map((t) => {
      const i = t.indexOf(':');
      return i > 0 ? { kind: t.slice(0, i).trim(), ref: t.slice(i + 1).trim() } : { kind: 'library', ref: t };
    });

  const overrideShort = st.approveNeedsOverride && overrideReason.trim().length < st.overrideReasonMin;
  const reasonShort = reason.trim().length < 3;
  // A reason the button is off that the server does not know about: something still to be typed or ticked on this screen.
  const local: Partial<Record<AccActionKey, string | null>> = {
    start_review: hostBlock,
    approve: overrideShort ? `Write an override reason of at least ${st.overrideReasonMin} characters below.` : null,
    publish: !publishVia && parsedTargets.length === 0 ? 'Type at least one publication target below.' : null,
    unpublish: reasonShort ? 'Type a reason below (unpublishing needs one).' : !used.data ? 'The where-used list is still loading.' : null,
    rollback: reasonShort ? 'Type a reason below (a rollback needs one).' : !used.data ? 'The where-used list is still loading.' : null,
  };
  const off = (key: AccActionKey): string | null => {
    const a = action(key);
    if (!a) return 'The server did not report this action.';
    return a.allowed ? (local[key] ?? null) : (a.reason ?? 'Not available for this version now.');
  };
  // Stop review is an exceptional action: it is listed only while a review can be stopped.
  const listed: AccActionKey[] = ['start_review', 'approve', 'stage', 'publish', 'unpublish', 'rollback'];
  const unavailable = listed.map((key) => ({ key, why: key === 'start_review' ? startReason : off(key) })).filter((x) => x.why);

  const startReview = (allowFallback: boolean) =>
    run(async () => {
      const started = await withSpendConfirmation((confirmSpend) =>
        aiCommandCentreApi.startReview(versionId, profile, undefined, { confirmSpend, allowFallback, batch: asBatch }),
      );
      if (!started) return null;
      const queued = allowFallback
        ? 'Review queued, with the fallback models approved for this one run. It runs in the background; the findings appear below when it ends.'
        : 'Review queued. It runs in the background; this screen follows it and the findings appear below when it ends.';
      return asBatch ? `${queued} Its anthropic reviewer calls go as a batch, so the result can take up to ${batchHours} h.` : queued;
    });

  return (
    <section aria-label="Version workflow" className="space-y-3 rounded-admin-lg border border-admin-border p-3 text-sm">
      {/* State strip: what this exact version is, in the server's words. */}
      <div className="flex flex-wrap items-center gap-2">
        <span className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Version {st.versionNumber}</span>
        <StatusBadge status={st.status} kind="version" />
        <span>{st.meaning}</span>
        {!st.isNewestVersion ? <Badge variant="warning">not the newest version</Badge> : null}
        {!st.hashVerified ? <Badge variant="danger">content does not match its hash</Badge> : null}
      </div>
      <p className="text-xs text-admin-fg-muted">
        Order of work: 1. Open or preview. 2. Review findings. 3. Edit or request a revision (saved as a new version). 4. Verify or re-verify (automatic checks, then the independent review).
        5. Approve. 6. Download. 7. Publish. Approving never publishes: staging and publishing are separate steps.
      </p>

      {st.blockers.length > 0 ? (
        <div>
          <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">What blocks a clean approval</p>
          <ul className="list-disc space-y-0.5 pl-5">
            {st.blockers.map((b, i) => (
              <li key={`${i}-${b.message}`}>
                {b.message} {b.neverOverridable ? <Badge variant="danger">can never be overridden</Badge> : null}
              </li>
            ))}
          </ul>
        </div>
      ) : null}

      <ul className="flex flex-wrap gap-x-4 gap-y-1 text-xs">
        {st.checks.map((c) => (
          <li key={c.key} className="flex items-center gap-1">
            <Badge variant={CHECK_TONE[c.state] ?? 'muted'}>{c.state}</Badge>
            <span>{c.message}</span>
          </li>
        ))}
      </ul>

      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      {status.error ? <Notice tone="error">{status.error}</Notice> : null}

      {/* Review: the only paid step here. The estimate comes from the server and is shown before the button is pressed. */}
      <div className="space-y-1 rounded-admin-lg border border-admin-border/60 p-2">
        <div className="flex flex-wrap items-center gap-2">
          <select aria-label="Review profile" className={`${fieldClass} w-auto`} value={profile} onChange={(e) => setProfile(e.target.value as ReviewProfile)}>
            {PROFILES.map((p) => (
              <option key={p} value={p}>
                {profileLabels?.[p] ?? PROFILE_LABELS[p]}
              </option>
            ))}
          </select>
          <Button size="sm" variant="primary" disabled={busy || !canStart} title={startReason ?? undefined} onClick={() => void startReview(false)}>
            Start review
          </Button>
          {batchOffered ? (
            <label className="flex items-center gap-1 text-xs font-medium text-admin-fg-muted">
              <input type="checkbox" checked={batch} disabled={busy} onChange={(e) => setBatch(e.target.checked)} />
              Run as batch ({batchPrice}, up to {batchHours} h)
            </label>
          ) : null}
          {st.latestReview?.fallbackWithheld ? (
            <Button size="sm" variant="outline" disabled={busy || !canStart} title={startReason ?? undefined} onClick={() => void startReview(true)}>
              Run with fallback model{withFallbackUsd !== null ? ` (about ${usd(withFallbackUsd)})` : ''}
            </Button>
          ) : null}
          {allowed('retry_review') ? (
            <Button
              size="sm"
              variant="outline"
              disabled={busy}
              title="The last review stopped for a technical reason. Retry resumes it; reviewers that already answered are not paid again."
              onClick={() =>
                void run(async () => {
                  await aiCommandCentreApi.retryFailedReview(versionId);
                  return 'The review is ready to run again. Press Start review: it resumes the same review, and reviewers that already answered are not paid again.';
                })
              }
            >
              Retry review
            </Button>
          ) : null}
          {allowed('stop_review') ? (
            <Button
              size="sm"
              variant="outline"
              disabled={busy}
              title="Use this when the review shows 'in review' but nothing is happening."
              onClick={() => {
                if (!window.confirm('Stop this review? The version goes back to "automatic checks passed" so a review can be started again. Nothing the stopped review might still produce is saved.')) return;
                void run(async () => {
                  await aiCommandCentreApi.stopReview(versionId, 'Stopped from the version workflow');
                  return 'The review was stopped. Press Start review to run it again.';
                });
              }}
            >
              Stop review
            </Button>
          ) : null}
          {reviewActive ? <Badge variant="info">review in progress - this screen refreshes by itself</Badge> : null}
        </div>
        {reviewActive && batchWait.data ? (
          <Notice tone="info">
            Waiting for batch result (submitted {formatTime(batchWait.data)}). A batch is answered within {batchHours} h; Stop review cancels it.
          </Notice>
        ) : null}
        {asBatch ? (
          <p className="text-xs text-admin-fg-muted">
            Only reviewers on the anthropic API row run as a batch; the others run at once at the normal price. The result can take up to {batchHours} h.
          </p>
        ) : null}
        <p className="text-xs text-admin-fg-muted">
          {estimate
            ? `Estimated extra cost of this review: about ${usd(estimate.totalUsd)} for ${estimate.reviewers} reviewer call(s). ${estimate.basis}`
            : estimateIsCurrent
              ? (st.reviewEstimateNote ?? 'No estimate is available for this review.')
              : 'Working out the estimate...'}
        </p>
        {st.latestReview?.fallbackWithheld ? (
          <p className="text-xs text-admin-fg-muted">
            The last review stopped because a reviewer&apos;s first-choice model failed and its fallback model needs your approval. Starting the review again resumes
            that run: the reviewers that already answered{resumedRoles > 0 ? ` (${resumedRoles})` : ''} are kept and not paid again, and only the remaining reviewers run.
            {' '}With the fallback model approved, the withheld reviewers go straight to their fallback model.
            {withFallbackUsd !== null ? ` The remaining reviewers cost at most about ${usd(withFallbackUsd)} that way.` : ''}
          </p>
        ) : null}
      </div>

      {/* Decisions: Super Admin only on the server. A button that is off says why. */}
      <div className="flex flex-wrap items-center gap-2">
        <Button
          size="sm"
          variant="primary"
          disabled={busy || off('approve') !== null}
          title={off('approve') ?? undefined}
          onClick={() =>
            void run(async () => {
              const r = await aiCommandCentreApi.approve(versionId, st.approveNeedsOverride ? overrideReason.trim() : undefined);
              setOverrideReason('');
              return `Approval ${r.approvalsRecorded} of ${r.approvalsRequired} recorded${r.isOverride ? ' (labelled as an override)' : ''}${
                r.version.status === 'approved' ? '. The version is approved. It is not published: stage it, then publish it.' : '.'
              }`;
            })
          }
        >
          {st.approveNeedsOverride ? 'Approve with override' : 'Approve'}
        </Button>
        <Button
          size="sm"
          variant="outline"
          disabled={busy || off('stage') !== null}
          title={off('stage') ?? undefined}
          onClick={() =>
            void run(async () => {
              await aiCommandCentreApi.stage(versionId);
              return 'Staged. It is not live until it is published.';
            })
          }
        >
          Stage
        </Button>
        {publishVia ? (
          <Button size="sm" variant="outline" onClick={publishVia.onOpen}>
            {publishVia.label}
          </Button>
        ) : (
          <Button
            size="sm"
            variant="outline"
            disabled={busy || off('publish') !== null}
            title={off('publish') ?? undefined}
            onClick={() =>
              void run(async () => {
                await aiCommandCentreApi.publish(versionId, parsedTargets);
                return `Published to ${parsedTargets.length} place(s).`;
              })
            }
          >
            Publish
          </Button>
        )}
        <Button
          size="sm"
          variant="destructive"
          disabled={busy || off('unpublish') !== null}
          title={off('unpublish') ?? undefined}
          onClick={() =>
            void run(async () => {
              await aiCommandCentreApi.unpublish(versionId, confirmUsed, reason.trim());
              return 'Unpublished. The version is withdrawn everywhere it was live.';
            })
          }
        >
          Unpublish
        </Button>
        <Button
          size="sm"
          variant="outline"
          disabled={busy || off('rollback') !== null}
          title={off('rollback') ?? undefined}
          onClick={() =>
            void run(async () => {
              await aiCommandCentreApi.rollbackAsset(st.assetId, versionId, confirmUsed, reason.trim());
              return 'Rolled back: this version is live again.';
            })
          }
        >
          Roll back to this version
        </Button>
      </div>

      {unavailable.length > 0 ? (
        <ul className="space-y-0.5 text-xs text-admin-fg-muted">
          {unavailable.map((x) => (
            <li key={x.key}>
              <span className="font-medium text-admin-fg-default">{publishVia && x.key === 'publish' ? 'Publish' : ACTION_NAMES[x.key]}</span> is not available now: {x.why}
            </li>
          ))}
        </ul>
      ) : null}

      {st.approveNeedsOverride ? (
        <label className="block text-xs font-medium text-admin-fg-muted">
          Override reason (this version is not a clean pass; at least {st.overrideReasonMin} characters; it is recorded with your name and the approval is labelled an override)
          <textarea className={`${fieldClass} mt-1 h-16`} value={overrideReason} onChange={(e) => setOverrideReason(e.target.value)} maxLength={2000} />
        </label>
      ) : null}

      {!publishVia && allowed('publish') ? (
        <label className="block text-xs font-medium text-admin-fg-muted">
          Publication targets (comma separated, for example mock_bank:writing-1, library:letters)
          <input className={`${fieldClass} mt-1`} value={targets} onChange={(e) => setTargets(e.target.value)} />
        </label>
      ) : null}

      {needsWhereUsed ? (
        <div className="space-y-2">
          <label className="block text-xs font-medium text-admin-fg-muted">
            Reason (unpublish and rollback need one)
            <input className={`${fieldClass} mt-1`} value={reason} onChange={(e) => setReason(e.target.value)} maxLength={500} />
          </label>
          <div>
            <p className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Where this asset is used now</p>
            {used.error ? <Notice tone="error">{used.error}</Notice> : null}
            {used.loading && !used.data ? <p className="text-admin-fg-muted">Loading...</p> : null}
            {used.data && used.data.items.length === 0 ? <p className="text-admin-fg-muted">Not live anywhere.</p> : null}
            {used.data && used.data.items.length > 0 ? (
              <ul className="list-disc pl-5">
                {used.data.items.map((w) => (
                  <li key={w.publicationId}>
                    v{w.versionNumber}: {w.targetKind} / {w.targetRef}
                  </li>
                ))}
              </ul>
            ) : null}
          </div>
          <label className="flex items-center gap-2 text-xs font-medium text-admin-fg-muted">
            <input type="checkbox" checked={confirmUsed} onChange={(e) => setConfirmUsed(e.target.checked)} />
            I have read the where-used list above
          </label>
        </div>
      ) : null}

      {/* The recorded human approval of this exact version. */}
      <div>
        <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">
          Recorded approval ({st.approvalsRecorded} of {st.approvalsRequired} required)
        </p>
        {st.approvals.length === 0 ? (
          <p className="text-xs text-admin-fg-muted">Nobody has approved this version.</p>
        ) : (
          <ul className="space-y-0.5 text-xs">
            {st.approvals.map((a) => (
              <li key={`${a.ordinal}-${a.approver}-${a.at}`} className="flex flex-wrap items-center gap-2">
                <Badge variant={a.decision === 'approved' ? 'success' : 'danger'}>{a.decision}</Badge>
                <span>
                  {a.approverName} on {formatTime(a.at)}, version {st.versionNumber}, hash <code>{a.contentHash.slice(0, 10)}</code>
                </span>
                {a.overrideReason ? <span className="text-admin-fg-muted">Override reason: {a.overrideReason}</span> : null}
              </li>
            ))}
          </ul>
        )}
      </div>

      <div className="flex flex-wrap gap-3 text-xs">
        {here !== 'review' ? (
          <Link className="underline" href={url.tabHref('review', { asset: st.assetId, version: st.versionId })}>
            Open in Review centre
          </Link>
        ) : null}
        {here !== 'library' ? (
          <Link className="underline" href={url.tabHref('library', { asset: st.assetId, version: st.versionId })}>
            Open in Library and publishing
          </Link>
        ) : null}
      </div>
    </section>
  );
}

/** The action bar and, under it, the findings of the same version, kept in step: a decision on a finding refreshes the state, and a review that ends
 *  refreshes the findings. One mount gives a detail screen the whole review-and-approve workflow. */
export function VersionWorkflow({ refreshKey = '', onChanged, ...bar }: AssetActionBarProps) {
  const [stateTick, setStateTick] = useState(0);
  const [findingsTick, setFindingsTick] = useState(0);
  return (
    <div className="space-y-3">
      <AssetActionBar
        {...bar}
        refreshKey={`${refreshKey}|${stateTick}`}
        onChanged={() => {
          setFindingsTick((t) => t + 1);
          onChanged?.();
        }}
      />
      <VersionFindings versionId={bar.versionId} refreshKey={`${refreshKey}|${findingsTick}`} onChanged={() => setStateTick((t) => t + 1)} />
    </div>
  );
}
