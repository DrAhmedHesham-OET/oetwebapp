'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { ShieldCheck } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  aiCommandCentreApi,
  type AccFinding,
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

const SEVERITY_TONE = { critical: 'danger', high: 'danger', medium: 'warning', low: 'muted' } as const;

/** Review Centre: the inbox of versions waiting for a decision, independent reviewer findings with their evidence, human adjudication and
 *  the engine's own on-demand self-check (spec sections 05 and 11). */
export default function ReviewPanel() {
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const readiness = useAccData(() => aiCommandCentreApi.readiness());
  const inbox = useAccData(() => aiCommandCentreApi.inbox());
  const [versionId, setVersionId] = useState<string | null>(null);
  const [showInputs, setShowInputs] = useState(false);
  const detail = useAccData<{ vid: string; d: AccReviewDetail } | null>(
    async () => (versionId ? { vid: versionId, d: await (showInputs && isSuper ? aiCommandCentreApi.reviewSnapshots(versionId) : aiCommandCentreApi.reviews(versionId)) } : null),
    `${versionId ?? 'none'}|${showInputs}`,
  );
  // The detail belongs to the version that was asked for; never show the previous version's findings under a new selection.
  const det: AccReviewDetail | null = detail.data && detail.data.vid === versionId ? detail.data.d : null;
  const [upheld, setUpheld] = useState<Set<string>>(new Set());
  const [profile, setProfile] = useState<'light' | 'standard' | 'deep'>('standard');
  const [reason, setReason] = useState('');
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
                      <StatusBadge status={i.status} />
                    </td>
                    <td className={tdClass}>
                      {i.critical} / {i.high} / {i.medium} / {i.low}
                    </td>
                    <td className={tdClass}>
                      <div className="flex flex-wrap gap-1">
                        <Button variant="outline" size="sm" onClick={() => { setVersionId(i.versionId); setShowInputs(false); setReason(''); setMessage(null); }}>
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
                                await aiCommandCentreApi.startReview(i.versionId, profile);
                                return 'Review queued. The ai-worker runs it; this list refreshes by itself.';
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
            <ul className="space-y-1">
              {det.runs.map((run) => (
                <li key={run.id} className="flex flex-wrap items-center gap-2">
                  <Badge variant="outline">{run.profile}</Badge>
                  <span className="text-admin-fg-muted">round {run.round}</span>
                  <StatusBadge status={run.status} />
                  {run.result ? <StatusBadge status={run.result} /> : null}
                  {run.degraded ? <Badge variant="danger">degraded</Badge> : null}
                  <span className="text-xs text-admin-fg-muted">{formatTime(run.startedAt)}</span>
                  {run.degradedReason ? <span className="text-xs text-admin-fg-muted">{run.degradedReason}</span> : null}
                </li>
              ))}
            </ul>

            {canEdit ? (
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
                    <th className={thClass}>Reviewer</th>
                    <th className={thClass}>Where and what</th>
                    <th className={thClass}>Status</th>
                    <th className={thClass} />
                  </tr>
                </thead>
                <tbody>
                  {det.findings
                    .filter((f: AccFinding) => f.status !== 'duplicate')
                    .map((f: AccFinding) => (
                      <tr key={f.id}>
                        <td className={tdClass}>
                          <Badge variant={SEVERITY_TONE[f.severity]}>{f.severity}</Badge>
                        </td>
                        <td className={tdClass}>
                          {f.reviewerRole.replace(/_/g, ' ')}
                          {f.provider ? <span className="block text-xs text-admin-fg-muted">{f.provider}</span> : null}
                        </td>
                        <td className={tdClass}>
                          <code className="text-xs">{f.locationSpan}</code> <span className="text-xs text-admin-fg-muted">({f.category})</span>
                          {!f.quoteVerified ? <Badge variant="warning" className="ml-2">check quote</Badge> : null}
                          <p className="mt-1">{f.explanation}</p>
                          {f.evidenceQuote ? <p className="mt-1 text-xs text-admin-fg-muted">&quot;{f.evidenceQuote}&quot;</p> : null}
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
                                <Button
                                  variant="outline"
                                  size="sm"
                                  disabled={busy || reason.trim().length < 10}
                                  onClick={() =>
                                    void act('Decision', async () => {
                                      await aiCommandCentreApi.adjudicate(f.id, 'upheld', reason.trim());
                                      setUpheld((prev) => new Set(prev).add(f.id));
                                    })
                                  }
                                >
                                  Uphold
                                </Button>
                              )}
                              <Button variant="outline" size="sm" disabled={busy || reason.trim().length < 10} onClick={() => void act('Decision', () => aiCommandCentreApi.adjudicate(f.id, 'resolved', reason.trim()))}>
                                Resolved
                              </Button>
                              {f.severity === 'medium' || f.severity === 'low' || isSuper ? (
                                <Button variant="destructive" size="sm" disabled={busy || reason.trim().length < (f.severity === 'medium' || f.severity === 'low' ? 10 : 20)} onClick={() => void act('Dismissal', () => aiCommandCentreApi.adjudicate(f.id, 'dismissed', reason.trim()))}>
                                  Dismiss
                                </Button>
                              ) : null}
                            </div>
                          ) : null}
                        </td>
                      </tr>
                    ))}
                </tbody>
              </table>
              {det.findings.length === 0 ? <p className="py-3 text-admin-fg-muted">No findings.</p> : null}
            </div>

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
