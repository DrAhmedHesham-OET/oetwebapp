'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import {
  aiccQaApi,
  type QaSampleItem,
  type QaSamplingRecordDetail,
  type QaSamplingSelection,
  type QaSamplingVerification,
} from '@/lib/api/aicc-qa';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit } from './shared';
import { Field, QA_SKILLS, Stat, dateInput, dayToIso } from './qa-lab-shared';

function ReasonBadge({ reason }: { reason: QaSampleItem['reason'] }) {
  return reason === 'flag' ? <Badge variant="danger">flagged</Badge> : <Badge variant="info">sampled pass</Badge>;
}

/** The human's decision on one item: nothing wrong, or a defect was found (which feeds the observed miss rate). No request is sent while typing. */
function ReviewControls({
  item,
  disabled,
  onReview,
}: {
  item: QaSampleItem;
  disabled: boolean;
  onReview: (versionId: string, outcome: 'no_issue' | 'issue_found', note: string) => Promise<void>;
}) {
  const [outcome, setOutcome] = useState<'no_issue' | 'issue_found'>('no_issue');
  const [note, setNote] = useState('');
  if (item.humanStatus === 'reviewed') {
    return (
      <span className="text-xs text-admin-fg-muted">
        {item.outcome === 'issue_found' ? <Badge variant="danger">issue found</Badge> : <Badge variant="success">no issue</Badge>} {item.note ?? ''}
      </span>
    );
  }

  return (
    <div className="flex flex-wrap items-center gap-1">
      <select aria-label={`Outcome for ${item.title}`} className="rounded-admin-lg border border-admin-border bg-admin-bg-surface px-2 py-1 text-xs" value={outcome} onChange={(e) => setOutcome(e.target.value as 'no_issue' | 'issue_found')}>
        <option value="no_issue">No issue found</option>
        <option value="issue_found">Issue found</option>
      </select>
      <input
        aria-label={`Note for ${item.title}`}
        className="w-40 rounded-admin-lg border border-admin-border bg-admin-bg-surface px-2 py-1 text-xs"
        placeholder={outcome === 'issue_found' ? 'What was found (required)' : 'Note (optional)'}
        value={note}
        maxLength={1000}
        onChange={(e) => setNote(e.target.value)}
      />
      <Button size="sm" variant="outline" disabled={disabled || (outcome === 'issue_found' && note.trim().length < 5)} onClick={() => void onReview(item.versionId, outcome, note.trim())}>
        Record
      </Button>
    </div>
  );
}

/**
 * Human sampling policy (spec F24, AT-X14): every flagged version is reviewed by a person, plus a reproducible share of the versions that passed. The server derives the
 * picks from a hash of the version id, the period and a seed, stores them with every parameter, and can re-derive and verify them. The share rises when misses are observed.
 */
export default function QaSamplingSection() {
  const canEdit = useCanEdit();
  const policy = useAccData(() => aiccQaApi.samplingPolicy());
  const records = useAccData(() => aiccQaApi.samplingRecords());
  const pending = useAccData(() => aiccQaApi.samplingPending());

  const [start, setStart] = useState(dateInput(-30));
  const [end, setEnd] = useState(dateInput(0));
  const [skill, setSkill] = useState('');
  const [seed, setSeed] = useState('');
  const [applied, setApplied] = useState<{ start: string; end: string; skill: string; seed: string } | null>(null);
  const appliedKey = applied ? JSON.stringify(applied) : 'none';
  const preview = useAccData<{ key: string; sel: QaSamplingSelection } | null>(
    async () =>
      applied
        ? {
            key: appliedKey,
            sel: await aiccQaApi.samplingPreview({
              start: dayToIso(applied.start),
              end: dayToIso(applied.end, true),
              skill: applied.skill || undefined,
              seed: applied.seed || undefined,
            }),
          }
        : null,
    appliedKey,
  );
  const sel = preview.data && preview.data.key === appliedKey ? preview.data.sel : null;

  const [openId, setOpenId] = useState<string | null>(null);
  const detail = useAccData<{ id: string; d: QaSamplingRecordDetail } | null>(
    async () => (openId ? { id: openId, d: await aiccQaApi.samplingRecord(openId) } : null),
    openId ?? 'none',
  );
  const open = detail.data && detail.data.id === openId ? detail.data.d : null;
  const [verification, setVerification] = useState<QaSamplingVerification | null>(null);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);
  const [busy, setBusy] = useState(false);

  async function act(label: string, fn: () => Promise<unknown>) {
    setBusy(true);
    setMessage(null);
    try {
      const custom = await fn();
      setMessage({ tone: 'ok', text: typeof custom === 'string' ? custom : `${label} done.` });
      records.reload();
      pending.reload();
      detail.reload();
      policy.reload();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const review = (recordId: string) => (versionId: string, outcome: 'no_issue' | 'issue_found', note: string) =>
    act('Review', async () => {
      await aiccQaApi.reviewSampleItem(recordId, versionId, outcome, note || undefined);
    });

  const p = policy.data;

  return (
    <div className="space-y-4">
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

      <Card>
        <CardHeader>
          <CardTitle>Current sampling share</CardTitle>
          <CardDescription>The knobs are on the Tunables page (area: AI Command Centre QA Lab). A person reviews every flagged version; this share of passed versions is added.</CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {policy.error ? <Notice tone="error">{policy.error}</Notice> : null}
          {p ? (
            <>
              <div className="grid gap-2 sm:grid-cols-4">
                <Stat label="Share of passed versions" value={`${p.sharePercent}%`} hint={`Base ${p.basePercent}%, +${p.stepPercentPerMiss} per miss, at most ${p.maxPercent}%`} />
                <Stat label="Observed misses" value={p.observedMisses} hint={`In the last ${p.lookbackDays} days`} />
                <Stat label="Found in sampled passes" value={p.sampledPassMisses} hint="Defects a person found" />
                <Stat label="Confirmed incidents" value={p.confirmedIncidents} hint="Found after release" />
              </div>
              <details className="rounded-admin-lg border border-admin-border p-3">
                <summary className="cursor-pointer text-xs font-medium">The formula</summary>
                <p className="mt-2 text-xs text-admin-fg-muted">{p.formula}</p>
              </details>
            </>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Derive a sample for a period</CardTitle>
          <CardDescription>
            Preview first. Committing records the selection with its seed, share and candidate digest, so it can be re-derived and verified later. A period and skill can be committed once.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          <form
            className="grid gap-3 sm:grid-cols-5"
            onSubmit={(e) => {
              e.preventDefault();
              const next = { start, end, skill, seed };
              // The same inputs give the same key, which would not load again: preview again explicitly.
              if (JSON.stringify(next) === appliedKey) preview.reload();
              else setApplied(next);
            }}
          >
            <Field label="From" htmlFor="qa-sample-start">
              <input id="qa-sample-start" type="date" className={fieldClass} value={start} max={end} onChange={(e) => setStart(e.target.value)} />
            </Field>
            <Field label="To (included)" htmlFor="qa-sample-end">
              <input id="qa-sample-end" type="date" className={fieldClass} value={end} min={start} onChange={(e) => setEnd(e.target.value)} />
            </Field>
            <Field label="Skill" htmlFor="qa-sample-skill">
              <select id="qa-sample-skill" className={fieldClass} value={skill} onChange={(e) => setSkill(e.target.value)}>
                <option value="">All skills</option>
                {QA_SKILLS.map((s) => (
                  <option key={s} value={s}>
                    {s}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Seed (optional)" htmlFor="qa-sample-seed" hint="Blank = the period key.">
              <input id="qa-sample-seed" className={fieldClass} value={seed} maxLength={128} onChange={(e) => setSeed(e.target.value)} />
            </Field>
            <div className="flex items-end">
              <Button type="submit" variant="outline" disabled={preview.loading || !start || !end}>
                Preview selection
              </Button>
            </div>
          </form>

          {preview.error ? <Notice tone="error">{preview.error}</Notice> : null}
          {applied && !sel && preview.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
          {sel ? (
            <div className="space-y-3">
              <div className="grid gap-2 sm:grid-cols-4">
                <Stat label="Flagged: always reviewed" value={sel.flagged.length} hint="Open critical or high finding" />
                <Stat label="Passed versions" value={sel.candidatePasses} hint={`${sel.notSampled} not picked`} />
                <Stat label="Picked passes" value={sel.sampledPasses.length} hint={`Share ${sel.policy.sharePercent}%`} />
                <Stat label="Candidate digest" value={<code className="text-xs">{sel.candidateDigest.slice(0, 12)}</code>} hint={`Seed: ${sel.seed}`} />
              </div>
              <p className="text-xs text-admin-fg-muted">
                Period key <code>{sel.periodKey}</code>. The score of a passed version is a number from 0 to 1 derived from its id, the period key and the seed; it is picked when the
                score is below {sel.policy.sharePercent / 100}.
              </p>
              {sel.flagged.length + sel.sampledPasses.length > 0 ? (
                <div className="overflow-x-auto">
                  <table className={tableClass}>
                    <thead>
                      <tr>
                        <th className={thClass}>Asset</th>
                        <th className={thClass}>Version</th>
                        <th className={thClass}>Why</th>
                        <th className={thClass}>Score</th>
                      </tr>
                    </thead>
                    <tbody>
                      {[...sel.flagged, ...sel.sampledPasses].map((i) => (
                        <tr key={`${i.reason}:${i.versionId}`}>
                          <td className={tdClass}>
                            {i.title}
                            <span className="block text-xs text-admin-fg-muted">{i.skill}</span>
                          </td>
                          <td className={tdClass}>
                            v{i.versionNumber} <span className="text-xs text-admin-fg-muted">{i.versionId.slice(0, 8)}</span>
                          </td>
                          <td className={tdClass}>
                            <ReasonBadge reason={i.reason} />
                          </td>
                          <td className={tdClass}>{i.score === null ? '-' : i.score.toFixed(4)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              ) : (
                <p className="text-sm text-admin-fg-muted">Nothing is flagged and no version passed in this period, so there is nothing to sample.</p>
              )}
              {canEdit ? (
                <Button
                  disabled={busy || sel.flagged.length + sel.sampledPasses.length === 0}
                  onClick={() =>
                    void act('Committing the sample', async () => {
                      const created = await aiccQaApi.commitSample({
                        from: sel.from,
                        until: sel.until,
                        skill: sel.skill ?? undefined,
                        seed: applied?.seed || undefined,
                      });
                      setOpenId(created.summary.id);
                      return `Sample committed: ${created.summary.flagged} flagged and ${created.summary.sampled} sampled versions now wait for a human.`;
                    })
                  }
                >
                  Commit this sample
                </Button>
              ) : null}
            </div>
          ) : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Waiting for a human</CardTitle>
          <CardDescription>Every item still to be reviewed, across all committed samples. Flagged versions come first.</CardDescription>
        </CardHeader>
        <CardContent className="overflow-x-auto">
          {pending.error ? <Notice tone="error">{pending.error}</Notice> : null}
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Asset</th>
                <th className={thClass}>Sample</th>
                <th className={thClass}>Why</th>
                <th className={thClass}>Decision</th>
              </tr>
            </thead>
            <tbody>
              {(pending.data?.items ?? []).map((x) => (
                <tr key={`${x.recordId}:${x.item.versionId}`}>
                  <td className={tdClass}>
                    {x.item.title}
                    <span className="block text-xs text-admin-fg-muted">
                      {x.item.skill}, v{x.item.versionNumber}
                    </span>
                  </td>
                  <td className={tdClass}>
                    <code className="text-xs">{x.periodKey}</code>
                  </td>
                  <td className={tdClass}>
                    <ReasonBadge reason={x.item.reason} />
                  </td>
                  <td className={tdClass}>
                    <ReviewControls item={x.item} disabled={busy} onReview={review(x.recordId)} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!pending.loading && !pending.error && (pending.data?.items.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">Nothing is waiting for a human.</p> : null}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Committed samples</CardTitle>
          <CardDescription>Open one to see its items, or verify that its picks re-derive exactly.</CardDescription>
        </CardHeader>
        <CardContent className="overflow-x-auto">
          {records.error ? <Notice tone="error">{records.error}</Notice> : null}
          <table className={tableClass}>
            <thead>
              <tr>
                <th className={thClass}>Period</th>
                <th className={thClass}>Share</th>
                <th className={thClass}>Flagged</th>
                <th className={thClass}>Sampled</th>
                <th className={thClass}>Reviewed</th>
                <th className={thClass}>Issues found</th>
                <th className={thClass}>Status</th>
                <th className={thClass} />
              </tr>
            </thead>
            <tbody>
              {(records.data?.items ?? []).map((r) => (
                <tr key={r.id} className={openId === r.id ? 'bg-admin-bg-muted/40' : undefined}>
                  <td className={tdClass}>
                    <code className="text-xs">{r.periodKey}</code>
                    <span className="block text-xs text-admin-fg-muted">Committed {formatTime(r.createdAt)}</span>
                  </td>
                  <td className={tdClass}>{r.sharePercent}%</td>
                  <td className={tdClass}>{r.flagged}</td>
                  <td className={tdClass}>{r.sampled}</td>
                  <td className={tdClass}>
                    {r.reviewed} of {r.flagged + r.sampled}
                  </td>
                  <td className={tdClass}>{r.issuesFound}</td>
                  <td className={tdClass}>
                    <StatusBadge status={r.status} />
                  </td>
                  <td className={tdClass}>
                    <Button variant="outline" size="sm" onClick={() => { setOpenId(r.id); setVerification(null); setMessage(null); }}>
                      Open
                    </Button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {!records.loading && !records.error && (records.data?.items.length ?? 0) === 0 ? <p className="py-3 text-sm text-admin-fg-muted">No sample committed yet.</p> : null}
        </CardContent>
      </Card>

      {detail.error ? <Notice tone="error">{detail.error}</Notice> : null}
      {openId && !open && detail.loading ? <p className="text-sm text-admin-fg-muted">Loading...</p> : null}
      {open ? (
        <Card>
          <CardHeader>
            <CardTitle>{open.summary.periodKey}</CardTitle>
            <CardDescription>
              Seed <code>{open.record.seed}</code>, share {open.record.sharePercent}% (base {open.record.basePercent}%, {open.record.observedMisses} observed miss(es), at most{' '}
              {open.record.maxPercent}%), {open.record.candidatePasses} passed versions, digest <code>{open.record.candidateDigest.slice(0, 12)}</code>.
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-3">
            <div className="flex flex-wrap items-center gap-2">
              <Button
                variant="outline"
                size="sm"
                disabled={busy}
                onClick={() =>
                  void act('Verification', async () => {
                    setVerification(await aiccQaApi.verifySample(open.summary.id));
                  })
                }
              >
                Verify that the picks re-derive
              </Button>
              {verification && verification.recordId === open.summary.id ? (
                <Badge variant={verification.reproduced ? 'success' : 'danger'}>{verification.reproduced ? 'reproduced' : 'does not reproduce'}</Badge>
              ) : null}
            </div>
            {verification && verification.recordId === open.summary.id ? (
              <Notice tone={verification.reproduced ? 'ok' : 'error'}>
                {verification.note}
                {verification.differences.length > 0 ? (
                  <ul className="mt-1 list-disc pl-5">
                    {verification.differences.map((d) => (
                      <li key={d}>{d}</li>
                    ))}
                  </ul>
                ) : null}
              </Notice>
            ) : null}
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Asset</th>
                    <th className={thClass}>Why</th>
                    <th className={thClass}>Score</th>
                    <th className={thClass}>Decision</th>
                  </tr>
                </thead>
                <tbody>
                  {open.record.items.map((i) => (
                    <tr key={i.versionId}>
                      <td className={tdClass}>
                        {i.title}
                        <span className="block text-xs text-admin-fg-muted">
                          {i.skill}, v{i.versionNumber}
                        </span>
                      </td>
                      <td className={tdClass}>
                        <ReasonBadge reason={i.reason} />
                      </td>
                      <td className={tdClass}>{i.score === null ? '-' : i.score.toFixed(4)}</td>
                      <td className={tdClass}>
                        <ReviewControls item={i} disabled={busy} onReview={review(open.summary.id)} />
                        {i.reviewedAt ? <span className="block text-xs text-admin-fg-muted">{formatTime(i.reviewedAt)}</span> : null}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </CardContent>
        </Card>
      ) : null}
    </div>
  );
}
