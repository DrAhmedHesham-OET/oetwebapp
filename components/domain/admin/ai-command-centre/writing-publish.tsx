'use client';

import { useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import { aiccWritingApi } from '@/lib/api/aicc-writing';
import { Notice, StatusBadge, errorText, fieldClass, tableClass, tdClass, thClass, useAccData } from './shared';

// The two answers a sign-off needs from a person. "unclear" is not offered: an unclear reader cannot be approved.
const RECIPIENTS: Array<[string, string]> = [
  ['known_treating_doctor', 'A doctor who already knows the patient'],
  ['new_doctor', 'A doctor who does not know the patient'],
  ['care_home_or_known_non_gp', 'A care home or another reader who knows the patient (not a GP)'],
  ['other', 'Someone else'],
];

const FUNCTIONS: Array<[string, string]> = [
  ['referral', 'Routine referral'],
  ['urgent_referral', 'Urgent referral'],
  ['transfer', 'Transfer of care'],
  ['discharge_present', 'Discharge: the patient is being discharged'],
  ['discharge_completed', 'Discharge: the patient has already been discharged'],
  ['update', 'Update to a doctor already treating the patient'],
  ['other', 'Another kind of letter'],
];

const spaced = (s: string) => s.replace(/_/g, ' ');

/** Turns one approved Writing Factory version into a learner Writing Task without a developer: the task, its instructions, the structured case notes, the approved
 *  model answer, the profession, the letter type and both practice modes are carried across through the website's own services, the website's editorial sign-off is
 *  recorded from the Factory's own evidence on an explicit confirmation, and the publish action is the Command Centre's own (Super Admin, audited, reversible).
 *  Approve, stage, unpublish and rollback stay in the version workflow at the top of the same screen. Packages and the exam-format rule are not touched. */
export default function WritingPublish({
  assetId,
  versionId,
  versionStatus,
  isSuper,
  onChanged,
}: {
  assetId: string;
  versionId: string;
  versionStatus: string;
  isSuper: boolean;
  onChanged: () => void;
}) {
  const plan = useAccData(() => aiccWritingApi.publishPlan(versionId), versionId);
  const used = useAccData(() => aiCommandCentreApi.whereUsed(assetId), `used:${assetId}`);
  const release = useAccData(() => aiccWritingApi.releasePreview([{ assetId, versionId }]), `wr-release-one:${versionId}`);
  const releaseItem = release.data?.items.find((i) => i.assetId === assetId && i.versionId === versionId) ?? null;
  const [relConfirm, setRelConfirm] = useState(false);
  const [relBusy, setRelBusy] = useState(false);
  const [relMessage, setRelMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);
  const [relationship, setRelationship] = useState('');
  const [fn, setFn] = useState('');
  const [dispositions, setDispositions] = useState<Record<string, string>>({});
  const [note, setNote] = useState('');
  const [signConfirm, setSignConfirm] = useState(false);
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok'; text: string } | null>(null);

  const p = plan.data && plan.data.versionId === versionId ? plan.data : null;
  const so = p?.signOff ?? null;
  const relationshipValue = relationship || so?.suggestedRelationship || '';
  const functionValue = fn || so?.suggestedFunction || '';
  const flagsMissing = (so?.flags ?? []).filter((f) => !(dispositions[f.key] ?? '').trim());
  const canSign = Boolean(so?.canRecord) && isSuper && signConfirm && Boolean(relationshipValue) && Boolean(functionValue) && flagsMissing.length === 0;
  const signOffDone = Boolean(so && (!so.required || so.allowsPublishing));
  const gatesOk = Boolean(p && p.scenarioId && p.publishBlockers.length === 0);
  const isLive = versionStatus === 'published' && p?.taskStatus === 'published';
  const approvedOrLater = ['approved', 'staged', 'published'].includes(versionStatus);

  async function act(fn2: () => Promise<string>) {
    setBusy(true);
    setMessage(null);
    try {
      const text = await fn2();
      setMessage({ tone: 'ok', text });
      plan.reload();
      used.reload();
      onChanged();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(false);
    }
  }

  const prepare = () =>
    act(async () => {
      await aiccWritingApi.prepareTask(versionId);
      return 'The draft learner task was created from this approved version: task, instructions, case notes and Model Answer. No learner can see it until you publish.';
    });

  const recordSignOff = () =>
    act(async () => {
      await aiccWritingApi.recordSignOff(versionId, {
        recipientRelationship: relationshipValue,
        functionalType: functionValue,
        flagDispositions: dispositions,
        note: note.trim() || undefined,
        confirmed: signConfirm,
      });
      setSignConfirm(false);
      return 'The website sign-off was recorded for this exact Model Answer and these case notes. It is audited.';
    });

  const publish = () =>
    act(async () => {
      if (!p?.scenarioId) throw new Error('Create the learner task first.');
      await aiCommandCentreApi.publish(versionId, [{ kind: 'website_task', ref: p.scenarioId }]);
      setConfirm(false);
      return 'Published. The task is now in the Writing practice library. A learner who has started it keeps the version they started.';
    });

  const publishRelease = async () => {
    if (!relConfirm) return;
    setRelBusy(true);
    setRelMessage(null);
    try {
      const r = await aiccWritingApi.releasePublish([{ assetId, versionId }], true);
      const row = r.results[0];
      setRelMessage({ tone: row?.ok ? 'ok' : 'error', text: row ? `${row.message}${row.scenarioId ? ` Task ${row.scenarioId}.` : ''}` : r.message ?? 'Done.' });
      setRelConfirm(false);
      release.reload();
      plan.reload();
      used.reload();
      onChanged();
    } catch (e) {
      setRelMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setRelBusy(false);
    }
  };

  const liveHere = (used.data?.items ?? []).filter((x) => x.assetVersionId === versionId);

  // What carried across, one row each: [label, text, ok].
  const carried: Array<[string, string, boolean]> = p
    ? [
        ['Profession', p.profession || 'not set', Boolean(p.profession)],
        ['Letter type', `${p.letterTypeLabel} (${p.letterType})`, Boolean(p.letterType)],
        [
          'Structured case notes',
          p.scenarioId
            ? `${p.factoryNoteLines} lines in the Factory, ${p.taskNoteLines} on the learner task`
            : `${p.factoryNoteLines} lines in the Factory (carried across when the task is created)`,
          !p.scenarioId || p.factoryNoteLines === p.taskNoteLines,
        ],
        ['Task instructions', p.instructionCarried ? 'carried across word for word' : 'missing', p.instructionCarried],
        [
          'Approved Model Answer',
          p.scenarioId
            ? `${p.modelAnswerStatus ?? 'none'}${p.modelAnswerWords ? `, ${p.modelAnswerWords} words` : ''}, ${p.modelAnswerVisible ? 'visible to learners' : 'hidden until you publish'}`
            : 'imported through the website rules when the task is created',
          !p.scenarioId || p.modelAnswerStatus === 'Ready',
        ],
        [
          'Practice modes',
          p.scenarioId ? `Computer practice: ${p.computerPractice ? 'yes' : 'no'}. Paper practice: ${p.paperPractice ? 'yes' : 'no'}.` : 'Computer practice and Paper practice (set when the task is created)',
          !p.scenarioId || (p.computerPractice && p.paperPractice),
        ],
      ]
    : [];

  return (
    <Card>
      <CardHeader>
        <CardTitle>Publish as a learner Writing Task</CardTitle>
        <CardDescription>
          Workflow: approve this version, create the learner task, record the website sign-off, stage, publish. Nothing is visible to a learner until the last step. The same task is
          listed in Computer practice and in Paper practice for learners whose access includes that mode. This does not make Paper a purchasable package for any profession.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-4 text-sm">
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        {plan.error ? <Notice tone="error">{plan.error}</Notice> : null}

        {/* The normal Admin release path (owner handoff, 19 Dec 2026): preview the exact version, profession, catalogue letter type and
            Computer/Paper availability, then edit or publish. Material clinical/factual findings block; wording suggestions are shown separately
            and never force an override. One task is approved, created and published under its own profession and letter type. */}
        <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
          <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Release this exact version to Writing Practice (one step)</p>
          {relMessage ? <Notice tone={relMessage.tone}>{relMessage.text}</Notice> : null}
          {release.error ? <Notice tone="error">{release.error}</Notice> : null}
          {!releaseItem && release.loading ? <p className="text-xs text-admin-fg-muted">Reading the exact version from the release list...</p> : null}
          {releaseItem ? (
            <>
              <p className="text-sm">
                <span className="font-medium">{releaseItem.title}</span> - v{releaseItem.versionNumber} ({releaseItem.versionId.slice(0, 12)}), {releaseItem.profession || 'no profession'} /{' '}
                {releaseItem.letterTypeLabel} ({releaseItem.letterType}){' '}
                <Badge variant={releaseItem.stage === 'eligible' ? 'success' : releaseItem.stage === 'published' ? 'info' : 'warning'}>{releaseItem.stage}</Badge>
              </p>
              <p className="text-xs text-admin-fg-muted">
                Computer practice: {releaseItem.computerAvailable ? 'yes' : 'no'}. Paper practice: {releaseItem.paperAvailable ? 'yes' : 'no'} ({releaseItem.paperEligibleProfession ? 'Paper-eligible profession' : 'Computer-only profession'}).
                Stimulus PDF: {releaseItem.stimulusPdfPages || '?'} A4 page(s), task printed once, no Model Answer, {releaseItem.stimulusPdfReady ? 'ready' : 'layout held'};{' '}
                {releaseItem.stimulusPdfAttached ? 'already attached' : 'created at publication'}. {releaseItem.modesNote}
              </p>
              {releaseItem.materialBlockers.length > 0 ? (
                <div className="space-y-1 text-xs">
                  <p className="font-medium text-admin-fg-default">Material clinical/factual blockers ({releaseItem.materialBlockers.length})</p>
                  <ul className="list-disc space-y-1 pl-4">
                    {releaseItem.materialBlockers.map((f, i) => (
                      <li key={`${f.anchor}-${i}`}>
                        <Badge variant="danger">{f.severity}</Badge> {f.category}{f.anchor ? ` at ${f.anchor}` : ''}: {f.explanation}
                      </li>
                    ))}
                  </ul>
                </div>
              ) : null}
              {releaseItem.wordingSuggestions.length > 0 ? (
                <details className="text-xs">
                  <summary className="cursor-pointer text-admin-fg-muted">Wording suggestions shown separately ({releaseItem.wordingSuggestions.length}) - not blockers</summary>
                  <ul className="mt-1 list-disc space-y-1 pl-4">
                    {releaseItem.wordingSuggestions.map((f, i) => (
                      <li key={`${f.anchor}-${i}`}>
                        <Badge variant={f.severity === 'low' ? 'muted' : 'warning'}>{f.severity}</Badge> {f.category}: {f.explanation}
                      </li>
                    ))}
                  </ul>
                </details>
              ) : null}
              {releaseItem.blockers.length > 0 ? (
                <ul className="space-y-1 text-xs">
                  {releaseItem.blockers.map((b, i) => (
                    <li key={`${b.code}-${i}`}>
                      <span className="font-medium">{b.message}</span>
                      <span className="block text-admin-fg-muted">Next: {b.nextAction}</span>
                    </li>
                  ))}
                </ul>
              ) : null}
              {releaseItem.stage === 'published' ? (
                <Notice tone="ok">Already published for this exact version. Publishing again is a safe no-op and creates no duplicate task, credit or grade.</Notice>
              ) : releaseItem.stage === 'eligible' ? (
                isSuper ? (
                  <div className="space-y-2">
                    <label className="flex items-start gap-2 text-xs">
                      <input type="checkbox" checked={relConfirm} onChange={(e) => setRelConfirm(e.target.checked)} className="mt-0.5" />
                      <span>
                        I confirm this exact version ({releaseItem.contentHash.slice(0, 12)}), profession ({releaseItem.profession}), letter type ({releaseItem.letterType}) and
                        Computer/Paper availability above. Approve and publish it to Writing Practice; where the website requires it, record its editorial sign-off from the
                        Factory evidence as {releaseItem.suggestedRelationship || 'the suggested reader'} / {releaseItem.suggestedFunction || 'the suggested function'}; never an override.
                      </span>
                    </label>
                    <Button size="sm" disabled={relBusy || !relConfirm} onClick={() => void publishRelease()}>
                      {relBusy ? 'Publishing...' : 'Publish this task to Writing Practice'}
                    </Button>
                  </div>
                ) : (
                  <p className="text-xs text-admin-fg-muted">Only a Super Admin can approve and publish.</p>
                )
              ) : (
                <p className="text-xs text-admin-fg-muted">This version remains a draft until its blocker is cleared; the release path never bypasses a material finding and never needs a deployment per task.</p>
              )}
            </>
          ) : null}
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <span className="text-xs text-admin-fg-muted">Version</span> <StatusBadge status={versionStatus} kind="version" />
          {p ? (
            <>
              {p.scenarioId ? <Badge variant="info">learner task {p.internalCode} ({p.taskStatus ?? 'unknown'})</Badge> : <Badge variant="muted">no learner task yet</Badge>}
              {so ? (
                <Badge variant={!so.required || so.allowsPublishing ? 'success' : 'warning'}>
                  {!so.required ? 'sign-off not required' : so.allowsPublishing ? 'website sign-off recorded' : `website sign-off: ${spaced(so.state)}`}
                </Badge>
              ) : null}
              {p.scenarioId ? <Badge variant={gatesOk ? 'success' : 'danger'}>{gatesOk ? 'website gates pass' : 'website gates not met'}</Badge> : null}
            </>
          ) : null}
        </div>

        {p && p.prepareProblems.length > 0 ? <Notice tone="error">This version cannot become a learner task yet: {p.prepareProblems.join(' ')}</Notice> : null}

        {p ? (
          <div className="space-y-1">
            <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">What carries across to the learner task</p>
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <tbody>
                  {carried.map(([label, text, ok]) => (
                    <tr key={label}>
                      <th className={`${thClass} w-48`} scope="row">
                        {label}
                      </th>
                      <td className={tdClass}>{text}</td>
                      <td className={tdClass}>
                        <Badge variant={ok ? 'success' : 'warning'}>{ok ? 'ok' : 'check'}</Badge>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <p className="text-xs text-admin-fg-muted">{p.note}</p>
          </div>
        ) : null}

        {p && p.publishBlockers.length > 0 ? (
          <Notice tone="error">
            <span className="font-medium">The website will refuse to publish until these are fixed:</span>
            <ul className="mt-1 list-disc space-y-0.5 pl-5">
              {p.publishBlockers.map((b) => (
                <li key={b}>{b}</li>
              ))}
            </ul>
          </Notice>
        ) : null}
        {p && p.warnings.length > 0 ? (
          <Notice tone="info">
            <ul className="list-disc space-y-0.5 pl-5">
              {p.warnings.map((b) => (
                <li key={b}>{b}</li>
              ))}
            </ul>
          </Notice>
        ) : null}

        <ol className="space-y-4">
          <li className="space-y-1">
            <p className="font-medium text-admin-fg-default">1. Create the learner task (Super Admin)</p>
            <p className="text-xs text-admin-fg-muted">
              Creates a draft Writing task from this exact approved version through the website&apos;s own services: the task and its instructions, the structured case notes with their
              relevance labels, and the Model Answer checked by the website&apos;s rules. It calls no model and costs nothing. If the website rules hold the letter, nothing is created and
              the reason is shown.
            </p>
            {p && p.scenarioId ? (
              <Badge variant="success">created</Badge>
            ) : isSuper ? (
              <Button size="sm" disabled={busy || !approvedOrLater || !p || p.prepareProblems.length > 0} onClick={() => void prepare()}>
                Create the learner task
              </Button>
            ) : (
              <p className="text-xs text-admin-fg-muted">Only a Super Admin can create the learner task.</p>
            )}
            {!approvedOrLater ? <p className="text-xs text-admin-fg-muted">The version must be approved first, in the version workflow at the top of this screen.</p> : null}
          </li>

          <li className="space-y-2">
            <p className="font-medium text-admin-fg-default">2. Record the website sign-off (Super Admin)</p>
            {!so ? (
              <p className="text-xs text-admin-fg-muted">Create the learner task first.</p>
            ) : !so.required ? (
              <p className="text-xs text-admin-fg-muted">The website does not require an editorial sign-off at the moment (its setting is off). Nothing to record.</p>
            ) : so.allowsPublishing ? (
              <p className="text-xs">
                <Badge variant="success">recorded</Badge> State: {spaced(so.state)}. A change to the Model Answer or the case notes makes it out of date and asks for a new one.
              </p>
            ) : (
              <>
                <p className="text-xs text-admin-fg-muted">
                  The website publishes a Model Answer only with a recorded, independently reviewed sign-off of its exact text and source. This records it from the evidence this version
                  already has. Reviewer A: {so.approver ? `${so.approver} (Factory approval)` : 'none recorded'}. Reviewer B: {so.reviewer ?? 'none: run the independent review on this version first'}.
                  Reviewer B is the Factory&apos;s independent model review, not a person.
                </p>
                {so.refusal ? <Notice tone="info">{so.refusal}</Notice> : null}
                {so.canRecord && isSuper ? (
                  <div className="space-y-2 rounded-admin-lg border border-admin-border p-3">
                    <p className="text-xs text-admin-fg-muted">
                      The website reads the reader as: {spaced(so.readerRelationship)}. {so.readerEvidence}
                    </p>
                    <div className="grid gap-2 sm:grid-cols-2">
                      <label className="space-y-1 text-xs font-medium text-admin-fg-muted">
                        Who reads the letter
                        <select className={fieldClass} value={relationshipValue} onChange={(e) => setRelationship(e.target.value)}>
                          <option value="">Choose</option>
                          {RECIPIENTS.map(([value, label]) => (
                            <option key={value} value={value}>
                              {label}
                            </option>
                          ))}
                        </select>
                      </label>
                      <label className="space-y-1 text-xs font-medium text-admin-fg-muted">
                        What the letter does
                        <select className={fieldClass} value={functionValue} onChange={(e) => setFn(e.target.value)}>
                          <option value="">Choose</option>
                          {FUNCTIONS.map(([value, label]) => (
                            <option key={value} value={value}>
                              {label}
                            </option>
                          ))}
                        </select>
                      </label>
                    </div>
                    {so.flags.length > 0 ? (
                      <div className="space-y-2">
                        <p className="text-xs font-medium text-admin-fg-muted">The website raised {so.flags.length} editorial flag(s). Each needs one written sentence from you.</p>
                        {so.flags.map((f) => (
                          <label key={f.key} className="block space-y-1 text-xs">
                            <span className="font-medium text-admin-fg-default">{f.message}</span>
                            {f.quote ? <span className="block text-admin-fg-muted">&quot;{f.quote}&quot;</span> : null}
                            <textarea
                              className={fieldClass}
                              rows={2}
                              aria-label={`Your decision on flag ${f.key}`}
                              value={dispositions[f.key] ?? ''}
                              onChange={(e) => setDispositions({ ...dispositions, [f.key]: e.target.value })}
                            />
                          </label>
                        ))}
                      </div>
                    ) : null}
                    <label className="block space-y-1 text-xs font-medium text-admin-fg-muted">
                      Note (optional)
                      <textarea className={fieldClass} rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
                    </label>
                    <label className="flex items-start gap-2 text-xs">
                      <input type="checkbox" checked={signConfirm} onChange={(e) => setSignConfirm(e.target.checked)} className="mt-0.5" />
                      <span>
                        I have read the task, the case notes and the Model Answer. Record the website sign-off under my name, with the two reviewers shown above. It is audited and covers
                        only this exact text and these case notes.
                      </span>
                    </label>
                    <Button size="sm" disabled={busy || !canSign} onClick={() => void recordSignOff()}>
                      Record the sign-off
                    </Button>
                  </div>
                ) : !isSuper ? (
                  <p className="text-xs text-admin-fg-muted">Only a Super Admin can record the sign-off.</p>
                ) : null}
              </>
            )}
          </li>

          <li className="space-y-1">
            <p className="font-medium text-admin-fg-default">3. Approve and stage this version</p>
            <p className="text-xs text-admin-fg-muted">Use the version workflow at the top of this screen: approve, then stage. The publish step needs a staged version.</p>
            <p className="text-xs">
              Now: <StatusBadge status={versionStatus} kind="version" />
            </p>
          </li>

          <li className="space-y-2">
            <p className="font-medium text-admin-fg-default">4. Publish (Super Admin)</p>
            {isLive ? <Badge variant="success">live for learners</Badge> : null}
            <label className="flex items-start gap-2 text-xs">
              <input type="checkbox" checked={confirm} onChange={(e) => setConfirm(e.target.checked)} className="mt-0.5" />
              <span>
                I confirm that this goes live for learners as a Writing task: the website approves the Model Answer and publishes the task in one step, and refuses the whole
                action if any website gate fails. It is audited and can be undone by unpublishing or rolling back.
              </span>
            </label>
            {isSuper ? (
              <Button disabled={busy || !confirm || versionStatus !== 'staged' || !gatesOk || !signOffDone || isLive} onClick={() => void publish()}>
                Publish
              </Button>
            ) : (
              <p className="text-xs text-admin-fg-muted">Only a Super Admin can publish.</p>
            )}
          </li>
        </ol>

        <div className="space-y-1">
          <p className="text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">Where this version is used now</p>
          {liveHere.length === 0 ? (
            <p className="text-xs text-admin-fg-muted">
              Nowhere. Unpublish and rollback are in the version workflow at the top of this screen, each one audited and confirmed against the where-used list.
            </p>
          ) : (
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Target</th>
                    <th className={thClass}>Reference</th>
                    <th className={thClass}>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {liveHere.map((x) => (
                    <tr key={x.publicationId}>
                      <td className={tdClass}>{x.targetKind}</td>
                      <td className={tdClass}>
                        <code className="text-xs">{x.targetRef}</code>
                      </td>
                      <td className={tdClass}>
                        <StatusBadge status={x.status} />
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      </CardContent>
    </Card>
  );
}
