'use client';

import { useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { ShieldCheck } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  aiCommandCentreApi,
  withSpendConfirmation,
  type AccInboxItem,
  type AccReviewDetail,
  type AccSelfCheckReport,
} from '@/lib/api/ai-command-centre';
import {
  Notice,
  StatusBadge,
  errorText,
  fieldClass,
  formatTime,
  tableClass,
  tdClass,
  thClass,
  useAccData,
  useCanEdit,
  useIsSuperAdmin,
} from './shared';
import AssetActionBar from './asset-action-bar';
import { useAccUrlState } from './url-state';
import { FindingsTable, ReviewRunList } from './version-findings';

/** Review Centre: the inbox of versions waiting for a decision, independent reviewer findings with their evidence, human adjudication and
 *  the engine's own on-demand self-check (spec sections 05 and 11). */
export default function ReviewPanel() {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const readiness = useAccData(() => aiCommandCentreApi.readiness());
  const inbox = useAccData(() => aiCommandCentreApi.inbox());
  // The open version lives in the address (`?version=`), so a refresh or a link from another tab opens the same one.
  const url = useAccUrlState();
  const versionId = url.get('version');
  const [showInputs, setShowInputs] = useState(false);
  const [stateTick, setStateTick] = useState(0);
  const detail = useAccData<{ vid: string; d: AccReviewDetail } | null>(
    async () => (versionId ? { vid: versionId, d: await (showInputs && isSuper ? aiCommandCentreApi.reviewSnapshots(versionId) : aiCommandCentreApi.reviews(versionId)) } : null),
    `${versionId ?? 'none'}|${showInputs}`,
  );
  // The detail belongs to the version that was asked for; never show the previous version's findings under a new selection.
  const det: AccReviewDetail | null = detail.data && detail.data.vid === versionId ? detail.data.d : null;
  const [profile, setProfile] = useState<'light' | 'standard' | 'deep'>('standard');
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);
  const [selfCheck, setSelfCheck] = useState<AccSelfCheckReport | null>(null);

  async function act(label: string, fn: () => Promise<unknown>, opts: { reload?: boolean } = {}) {
    setBusy(true);
    setMessage(null);
    try {
      const custom = await fn();
      setMessage({ tone: 'ok', text: typeof custom === 'string' ? custom : `${label} done.` });
      if (opts.reload !== false) {
        inbox.reload();
        detail.reload();
      }
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const openFindings = (det?.findings ?? []).filter((f) => f.status === 'open');
  const r = readiness.data;

  // A queued or running review finishes in the ai-worker; refresh the list while one is in progress.
  const anyRunning = (inbox.data?.items ?? []).some((i) => i.status === 'in_review');
  const reloadInbox = inbox.reload;
  const reloadDetail = detail.reload;
  useEffect(() => {
    if (!anyRunning) return;
    const t = setInterval(() => {
      reloadInbox();
      reloadDetail();
    }, 15000);
    return () => clearInterval(t);
  }, [anyRunning, reloadInbox, reloadDetail]);

  const detailRef = useRef<HTMLDivElement | null>(null);
  useEffect(() => {
    if (versionId) detailRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }, [versionId]);

  return (
    <div className="space-y-4">
      {readiness.error ? <Notice tone="error">{readiness.error}</Notice> : null}
      {r ? (
        <Card>
          <CardHeader>
            <CardTitle>Model reviews</CardTitle>
            <CardDescription>
              Validators and human approval always work. Paid model reviewers run only when switched on. Standard and Deep reviews need at least two different providers, or
              the review is degraded and can never be a PASS. Change these on the{' '}
              <Link className="underline" href={r.tunablesPage}>
                Tunables page
              </Link>
              .
            </CardDescription>
          </CardHeader>
          <CardContent className="flex flex-wrap gap-2 text-sm">
            <Badge variant={r.reviewEnabled ? 'success' : 'warning'}>{r.reviewEnabled ? 'model reviews ON' : 'model reviews OFF'}</Badge>
            <Badge variant={r.allowedProviders.length > 0 ? 'info' : 'warning'}>
              providers: {r.allowedProviders.length > 0 ? r.allowedProviders.join(', ') : 'none allowed yet'}
            </Badge>
            <Badge variant={r.writingPaidCallsAllowed ? 'info' : 'muted'}>Writing paid calls {r.writingPaidCallsAllowed ? 'allowed' : 'off ($0 rule)'}</Badge>
            <Badge variant="muted">{r.maxCorrectionLoops} correction loops</Badge>
          </CardContent>
        </Card>
      ) : null}

      <Card>
        <CardHeader>
          <CardTitle>Review inbox</CardTitle>
          <CardDescription>Versions that need a validator run, a review, a revision or a decision. Open counts are unresolved findings.</CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          {inbox.error ? <Notice tone="error">{inbox.error}</Notice> : null}
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          <div className="flex flex-wrap items-center gap-2 text-xs text-admin-fg-muted">
            <label htmlFor="acc-profile">Review profile</label>
            <select id="acc-profile" className={`${fieldClass} w-auto`} value={profile} onChange={(e) => setProfile(e.target.value as 'light' | 'standard' | 'deep')}>
              <option value="light">Light: two reviewers</option>
              <option value="standard">Standard: three reviewers, two providers</option>
              <option value="deep">Deep: five reviewers, two providers</option>
            </select>
          </div>
          <div className="overflow-x-auto">
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Asset</th>
                  <th className={thClass}>Version</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass}>Open C / H / M / L</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {(inbox.data?.items ?? []).map((i: AccInboxItem) => (
                  <tr key={i.versionId}>
                    <td className={tdClass}>
                      {i.title}
                      <span className="block text-xs text-admin-fg-muted">{i.skill}</span>
                    </td>
                    <td className={tdClass}>v{i.versionNumber}</td>
                    <td className={tdClass}>
                      <StatusBadge status={i.status} kind="version" />
                    </td>
                    <td className={tdClass}>
                      {i.critical} / {i.high} / {i.medium} / {i.low}
                    </td>
                    <td className={tdClass}>
                      <div className="flex flex-wrap gap-1">
                        <Button variant="outline" size="sm" onClick={() => { url.set({ version: i.versionId, asset: i.assetId }); setShowInputs(false); setMessage(null); }}>
                          Open
                        </Button>
                        {canEdit && i.status === 'draft' ? (
                          <Button size="sm" disabled={busy} onClick={() => void act('Validation', async () => {
                              const o = await aiCommandCentreApi.validate(i.versionId);
                              return `Validated: the version is now ${o.status.replace(/_/g, ' ')} (${o.issues} issue(s)).`;
                            })}>
                            Validate
                          </Button>
                        ) : null}
                        {canEdit && i.status === 'in_review' ? (
                          <Button
                            size="sm"
                            variant="outline"
                            disabled={busy}
                            title="Use this when a review shows 'in review' but nothing is happening (for example after a release restarted the worker)."
                            onClick={() => {
                              if (!window.confirm('Stop this review? The version goes back to "code validated" so you can start a review again. Nothing the stopped review might still produce is saved.')) return;
                              void act('Stopping the review', async () => {
                                await aiCommandCentreApi.stopReview(i.versionId, 'Stopped from the Review inbox');
                                return 'The review was stopped. The version is code validated again: press Start review to run it again.';
                              });
                            }}
                          >
                            Stop review
                          </Button>
                        ) : null}
                        {i.status === 'code_validated' ? (
                          <Button
                            size="sm"
                            disabled={busy || r?.reviewEnabled === false}
                            onClick={() =>
                              void act('Review request', async () => {
                                const started = await withSpendConfirmation((confirmSpend) => aiCommandCentreApi.startReview(i.versionId, profile, undefined, { confirmSpend }));
                                return started ? 'Review queued. It runs in the background; this list refreshes by itself.' : 'Nothing was started and nothing was charged.';
                              })
                            }
                          >
                            Start review
                          </Button>
                        ) : null}
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!inbox.loading && !inbox.error && (inbox.data?.items.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">Nothing is waiting.</p> : null}
          </div>
        </CardContent>
      </Card>

      <div ref={detailRef} className="space-y-4">
        {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}
        {versionId && !det && detail.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
        {det && versionId ? (
          <Card>
            <CardHeader>
              <CardTitle>Reviews of this version</CardTitle>
              <CardDescription>
                {openFindings.length} unresolved finding(s). A finding whose quotation could not be found at its anchor is marked &quot;check quote&quot;: it is kept, never trusted blindly
                and never dropped.
              </CardDescription>
            </CardHeader>
            <CardContent className="space-y-4 text-sm">
              <AssetActionBar
                versionId={versionId}
                here="review"
                refreshKey={stateTick}
                onChanged={() => {
                  inbox.reload();
                  detail.reload();
                }}
              />
              <ReviewRunList runs={det.runs} />
              <FindingsTable
                findings={det.findings}
                onChanged={() => {
                  inbox.reload();
                  detail.reload();
                  setStateTick((t) => t + 1);
                }}
              />

              {isSuper ? (
                <div className="space-y-2">
                  <Button variant="outline" size="sm" onClick={() => setShowInputs((v) => !v)}>
                    {showInputs ? 'Hide reviewer inputs and outputs' : 'Show what each reviewer saw and answered (audit)'}
                  </Button>
                  {showInputs && det.snapshots
                    ? det.snapshots.map((s) => (
                        <details key={s.id} className="rounded-admin-lg border border-admin-border p-2">
                          <summary className="cursor-pointer text-xs">
                            {s.role} / {s.provider} / {s.model} / {s.status} / {s.latencyMs} ms / input {s.inputHash.slice(0, 10)}
                          </summary>
                          <p className="mt-2 text-xs font-medium">Visible input</p>
                          <pre className="max-h-64 overflow-auto whitespace-pre-wrap text-xs">{s.inputText}</pre>
                          <p className="mt-2 text-xs font-medium">Output</p>
                          <pre className="max-h-64 overflow-auto whitespace-pre-wrap text-xs">{s.outputText ?? s.errorMessage ?? ''}</pre>
                        </details>
                      ))
                    : null}
                </div>
              ) : null}
            </CardContent>
          </Card>
        ) : null}
      </div>

      <Card>
        <CardHeader>
          <CardTitle>Self-check of the review rules</CardTitle>
          <CardDescription>
            Runs the state machine, approval gates, quotation checks, reviewer-answer parsing, finding merge, review verdicts and the correction-loop cap, reviewer isolation, the
            audit hash chain and the validators through the real functions on the server. Nothing is stored and no AI is called.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          <Button
            variant="outline"
            size="sm"
            disabled={busy}
            onClick={() => void act('Self-check', async () => { setSelfCheck(await aiCommandCentreApi.selfCheck()); }, { reload: false })}
          >
            <ShieldCheck className="h-4 w-4" aria-hidden="true" />
            Run self-check
          </Button>
          {selfCheck ? (
            <div className="space-y-2">
              <p className="text-admin-fg-muted">
                Ran {formatTime(selfCheck.ranAt)}: <strong>{selfCheck.passed}</strong> of {selfCheck.total} passed{selfCheck.failed > 0 ? `, ${selfCheck.failed} FAILED` : ''}.
              </p>
              <ul className="space-y-1">
                {selfCheck.cases.map((c) => (
                  <li key={`${c.group}-${c.name}`} className="flex flex-wrap items-start gap-2">
                    {c.ok ? <Badge variant="success">Pass</Badge> : <Badge variant="danger">Fail</Badge>}
                    <span className="min-w-0 flex-1">
                      {c.group}: {c.name} <span className="text-admin-fg-muted">({c.detail})</span>
                    </span>
                  </li>
                ))}
              </ul>
            </div>
          ) : null}
        </CardContent>
      </Card>
    </div>
  );
}
