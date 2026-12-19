'use client';

import Link from 'next/link';
import { useEffect, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiCommandCentreApi } from '@/lib/api/ai-command-centre';
import { aiccFactoryApi, aiccListeningAudioApi, type RdApi, type RdAudience, type RdAudioEstimate, type RdAudioRun, type RdDraftPaper, type RdEditorialDraft, type RdFormat, type RdJob, type RdPart, type RdSkill, type RdVersion } from '@/lib/api/aicc-reading';
import { saveBlob } from '@/lib/api/aicc-library';
import { Notice, StatusBadge, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, useAccData, useCanEdit, useIsSuperAdmin } from './shared';

type Msg = { tone: 'error' | 'ok'; text: string } | null;

const SKILLS = {
  reading: {
    name: 'Reading',
    about: 'Supervised prototype. Parts A, B and C are drafted one at a time. Nothing here is published to learners.',
    parts: { A: 'four texts, 20 questions', B: 'six extracts, 6 questions', C: 'two texts, 16 questions' },
  },
  listening: {
    name: 'Listening',
    about:
      'Supervised drafts of scripts, questions and keys. Parts A, B and C are drafted one at a time. Nothing here is published to learners.',
    parts: { A: 'two consultations, 24 questions', B: 'six extracts, 6 questions', C: 'two presentations, 12 questions' },
  },
} as const;

const resultTone = (result: string | null) =>
  result === 'PASS' ? 'success' : result === 'FAIL' ? 'danger' : result === 'HOLD' ? 'warning' : 'muted';

/** One action at a time, with its outcome shown as text. */
function useAction() {
  const [busy, setBusy] = useState<string | null>(null);
  const [message, setMessage] = useState<Msg>(null);
  async function act(key: string, done: string, work: () => Promise<unknown>) {
    setBusy(key);
    setMessage(null);
    try {
      await work();
      if (done) setMessage({ tone: 'ok', text: done });
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }
  return { busy, message, act };
}

function BlueprintEditor({ api, job, onAccepted }: { api: RdApi; job: RdJob; onAccepted: () => void }) {
  const [text, setText] = useState(job.blueprintJson ?? '');
  const { busy, message, act } = useAction();
  return (
    <div className="space-y-2">
      <label className="block text-xs font-medium text-admin-fg-muted" htmlFor={`rd-bp-${job.id}`}>
        Blueprint ({job.blueprintStatus}). Read it, correct it if needed, then accept it to write the paper.
      </label>
      <textarea id={`rd-bp-${job.id}`} className={`${fieldClass} font-mono`} rows={12} value={text} onChange={(e) => setText(e.target.value)} />
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
      <Button
        size="sm"
        loading={busy === 'accept'}
        onClick={() =>
          void act('accept', 'Writing started. Its steps appear below.', async () => {
            await api.accept(job.id, text);
            onAccepted();
          })
        }
      >
        Accept and write Part {job.part}
      </Button>
    </div>
  );
}

const HUMAN_STAGES = [
  ['06', 'Difficulty and ambiguity review (named rater)'],
  ['07', 'Originality and clinical safeguards'],
  ['09', 'Final acceptance (Super Admin)'],
] as const;

function SignOffs({ api, version, onSaved }: { api: RdApi; version: RdVersion; onSaved: () => void }) {
  const [stage, setStage] = useState('06');
  const [decision, setDecision] = useState('pass');
  const needsEvidence = stage === '06' && decision === 'pass';
  const [name, setName] = useState('');
  const [note, setNote] = useState('');
  const { busy, message, act } = useAction();
  const canEdit = useCanEdit();

  return (
    <div className="space-y-2">
      <p className="font-medium">Review sign-offs</p>
      <p className="text-admin-fg-muted">Record stages 06, 07 and 09 in order. Repeat later reviews if an earlier decision changes.</p>
      <ul className="space-y-1">
        {HUMAN_STAGES.map(([id, label]) => {
          const last = version.signoffs.filter((s) => s.stage === id).at(-1);
          return (
            <li key={id} className="flex flex-wrap items-center gap-2">
              <Badge variant={resultTone(last ? (last.decision === 'pass' ? 'PASS' : 'HOLD') : 'NOT RUN')}>
                {last ? (last.decision === 'pass' ? 'PASS' : 'RETURNED') : 'NOT RUN'}
              </Badge>
              <span>
                {id}. {label}
                {last ? <span className="text-admin-fg-muted"> {last.name}, {formatTime(last.at)}. {last.note}</span> : null}
              </span>
            </li>
          );
        })}
      </ul>
      {canEdit ? (
        <div className="grid gap-2 sm:grid-cols-2">
          <select aria-label="Stage" className={fieldClass} value={stage} onChange={(e) => setStage(e.target.value)}>
            {HUMAN_STAGES.map(([id, label]) => (
              <option key={id} value={id}>
                {id}. {label}
              </option>
            ))}
          </select>
          <select aria-label="Decision" className={fieldClass} value={decision} onChange={(e) => setDecision(e.target.value)}>
            <option value="pass">Pass</option>
            <option value="return">Return for changes</option>
          </select>
          <input aria-label="Reviewer name" placeholder="Reviewer name" className={fieldClass} value={name} maxLength={100} onChange={(e) => setName(e.target.value)} />
          <input
            aria-label={needsEvidence ? 'Independent difficulty evidence reference' : 'Review note'}
            placeholder={needsEvidence ? 'Difficulty evidence reference' : 'Note (optional)'}
            required={needsEvidence}
            className={fieldClass}
            value={note}
            maxLength={2000}
            onChange={(e) => setNote(e.target.value)}
          />
          <Button
            variant="outline"
            size="sm"
            loading={busy === 'signoff'}
            disabled={!name.trim() || (needsEvidence && !note.trim())}
            onClick={() =>
              void act('signoff', 'Sign-off recorded.', async () => {
                await api.signOff(version.versionId, { stage, decision, name, note });
                setNote('');
                onSaved();
              })
            }
          >
            Record sign-off
          </Button>
        </div>
      ) : null}
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
    </div>
  );
}

function DifficultyReview({ api, paperId, alerts }: { api: RdApi; paperId: string; alerts: string[] }) {
  const [patternEvidence, setPatternEvidence] = useState('');
  const [review, setReview] = useState({ partA: false, partB: false, partC: false, whole: false, evidence: '' });
  const { busy, message, act } = useAction();
  const pass = review.partA && review.partB && review.partC && review.whole;
  return (
    <fieldset className="space-y-2 pt-3" disabled={Boolean(busy)}>
      <legend className="font-medium">Record a new difficulty review</legend>
      <p>Tick each result within the agreed range. An unticked result puts this paper on hold. Saving replaces the previous decision.</p>
      <div className="flex flex-wrap gap-3">
        {(['partA', 'partB', 'partC', 'whole'] as const).map((key) => (
          <label key={key} className="flex items-center gap-2">
            <input type="checkbox" checked={review[key]} onChange={(event) => setReview({ ...review, [key]: event.target.checked })} />
            {key === 'whole' ? 'Whole paper' : 'Part ' + key.slice(-1)}
          </label>
        ))}
      </div>
      <label className="block">
        Reference to the independent review and learner results
        <input className={fieldClass} value={review.evidence} onChange={(event) => setReview({ ...review, evidence: event.target.value })} required />
      </label>
      {alerts.length > 0 && (
        <label className="block">
          Reference to the editor’s decision on the answer patterns
          <input className={fieldClass} value={patternEvidence} onChange={(event) => setPatternEvidence(event.target.value)} required={pass} />
        </label>
      )}
      <Button size="sm" disabled={!review.evidence.trim() || (pass && alerts.length > 0 && !patternEvidence.trim())} loading={busy === 'difficulty'}
        onClick={() => void act('difficulty', pass ? 'Difficulty review passed.' : 'Paper placed on hold.', async () => {
          await api.recordDifficulty(paperId, { ...review, patternAlerts: alerts, patternEvidence });
        })}>
        {pass ? 'Record difficulty pass' : 'Record difficulty hold'}
      </Button>
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
    </fieldset>
  );
}

/** One Part A, B and C version become a platform paper that stays a draft and hidden from learners. */
function DraftPaperCard({ api, jobs, drafts }: { api: RdApi; jobs: RdJob[]; drafts: RdEditorialDraft[] }) {
  const isSuper = useIsSuperAdmin();
  const [chosen, setChosen] = useState<Record<RdPart, string>>({ A: '', B: '', C: '' });
  const [paper, setPaper] = useState<RdDraftPaper | null>(null);
  const { busy, message, act } = useAction();

  return (
    <Card>
      <CardHeader>
        <CardTitle>Load into the platform</CardTitle>
        <CardDescription>
          Makes one paper from a Part A, B and C draft so you can review it in the paper editor. It stays a draft, hidden from learners, and cannot be published
          until every part has its three sign-offs and all four difficulty checks pass.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-2 text-sm">
        {(['A', 'B', 'C'] as const).map((p) => (
          <label key={p} className="block text-xs font-medium text-admin-fg-muted">
            Part {p}
            <select className={fieldClass} disabled={busy === 'load'} value={chosen[p]} onChange={(e) => { setPaper(null); setChosen({ ...chosen, [p]: e.target.value }); }}>
              <option value="">Choose a draft</option>
              {drafts.filter((d) => d.part === p).map((d) => (
                <option key={d.versionId} value={d.versionId}>{d.title} ({formatTime(d.createdAt)}, HOLD)</option>
              ))}
              {jobs
                .filter((j) => j.part === p && j.resultAssetVersionId)
                .map((j) => (
                  <option key={j.id} value={j.resultAssetVersionId ?? ''}>
                    {j.topic} ({formatTime(j.createdAt)}, {j.verdict ?? 'NOT RUN'})
                  </option>
                ))}
            </select>
          </label>
        ))}
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        <Button
          size="sm"
          disabled={!chosen.A || !chosen.B || !chosen.C}
          loading={busy === 'load'}
          onClick={() =>
            void act('load', '', async () => {
              setPaper(await api.draftPaper({ versionA: chosen.A, versionB: chosen.B, versionC: chosen.C }));
            })
          }
        >
          Create hidden draft
        </Button>
        {paper ? (
          <div className="space-y-1">
            <p>
              {paper.created ? 'Created' : 'Already loaded'}: {paper.title}.{' '}
              <Link className="underline" href={`/admin/content/papers/${paper.paperId}`}>
                Open the paper
              </Link>
            </p>
            {paper.issues.length ? <p className="text-admin-fg-muted">The publish check still reports: {paper.issues.join('; ')}</p> : null}
            {paper.patternAlerts?.length ? (
              <ul className="list-disc pl-5" aria-label="Answer patterns for editorial review">
                {paper.patternAlerts.map((alert) => <li key={alert}>{alert}</li>)}
              </ul>
            ) : null}
            {isSuper ? <DifficultyReview key={JSON.stringify([paper.paperId, paper.patternAlerts])} api={api} paperId={paper.paperId} alerts={paper.patternAlerts ?? []} /> : null}
          </div>
        ) : null}
      </CardContent>
    </Card>
  );
}

/** One Part A, B and C listening draft becomes one programme. Estimating is free; producing calls ElevenLabs and costs money. */
function ListeningAudioCard({ jobs }: { jobs: RdJob[] }) {
  const [chosen, setChosen] = useState<Record<RdPart, string>>({ A: '', B: '', C: '' });
  const [sheet, setSheet] = useState<{ name: string; text: string } | null>(null);
  const [estimate, setEstimate] = useState<RdAudioEstimate | null>(null);
  const [sampleApproval, setSampleApproval] = useState('');
  const runs = useAccData<{ items: RdAudioRun[] }>(() => aiccListeningAudioApi.runs());
  const { busy, message, act } = useAction();
  const input =
    sheet && chosen.A && chosen.B && chosen.C ? { versionA: chosen.A, versionB: chosen.B, versionC: chosen.C, planJson: sheet.text } : null;

  const inFlight = (runs.data?.items ?? []).some((r) => r.status === 'run_requested' || r.status === 'running');
  const reload = runs.reload;
  useEffect(() => {
    if (!inFlight) return;
    const timer = setInterval(reload, 5000);
    return () => clearInterval(timer);
  }, [inFlight, reload]);

  return (
    <Card>
      <CardHeader>
        <CardTitle>Programme audio</CardTitle>
        <CardDescription>
          Choose the three drafts and the cast and programme sheet (a JSON file with the voice ids, narrator lines and pauses). Estimating is free. Producing
          needs the switch on the Tunables page and costs money. The four approved programmes are never touched, and nothing here reaches learners.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-2 text-sm">
        {(['A', 'B', 'C'] as const).map((p) => (
          <label key={p} className="block text-xs font-medium text-admin-fg-muted">
            Part {p}
            <select
              className={fieldClass}
              value={chosen[p]}
              onChange={(e) => {
                setChosen({ ...chosen, [p]: e.target.value });
                setSampleApproval('');
                setEstimate(null);
              }}
            >
              <option value="">Choose a draft</option>
              {jobs
                .filter((j) => j.part === p && j.resultAssetVersionId)
                .map((j) => (
                  <option key={j.id} value={j.resultAssetVersionId ?? ''}>
                    {j.topic} ({formatTime(j.createdAt)}, {j.verdict ?? 'NOT RUN'})
                  </option>
                ))}
            </select>
          </label>
        ))}
        <label className="block text-xs font-medium text-admin-fg-muted">
          Cast and programme sheet (JSON)
          <input
            type="file"
            accept=".json"
            className="block"
            onChange={(e) => {
              const file = e.target.files?.[0];
              setSampleApproval('');
              setSheet(null);
              setEstimate(null);
              if (!file) return setSheet(null);
              void file.text().then((text) => setSheet({ name: file.name, text }));
            }}
          />
        </label>
        <label className="block text-xs font-medium text-admin-fg-muted">
          Approval reference for all five voice samples (full recording only)
          <input className={fieldClass} value={sampleApproval} onChange={(event) => setSampleApproval(event.target.value)} />
        </label>
        <p>Retakes count toward the character limits. Check available credits and verification costs before starting.</p>
        {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
        <div className="flex flex-wrap gap-2">
          <Button
            variant="outline"
            size="sm"
            disabled={!input}
            loading={busy === 'estimate'}
            onClick={() =>
              void act('estimate', '', async () => {
                if (input) setEstimate(await aiccListeningAudioApi.estimate(input));
              })
            }
          >
            Estimate (free)
          </Button>
          <Button
            size="sm"
            disabled={!input || !estimate || estimate.issues.length > 0}
            loading={busy === 'produce'}
            onClick={() => {
              if (!input || !estimate) return;
              if (!window.confirm(`This sends ${estimate.characters} characters to ElevenLabs, about USD ${estimate.estimatedUsd.toFixed(2)}. Produce the audio?`)) return;
              void act('produce', 'Production started. Its run appears below.', async () => {
                await aiccListeningAudioApi.produce({ ...input, sampleApproval: sampleApproval.trim(), confirmPaid: true });
                reload();
              });
            }}
          >
            Produce audio (paid)
          </Button>
        </div>
        {estimate ? (
          <p>
            {estimate.segments} spoken turns, {estimate.characters} characters, about USD {estimate.estimatedUsd.toFixed(2)}.
            {estimate.issues.length ? ` Fix first: ${estimate.issues.join(' ')}` : ''}
          </p>
        ) : null}
        {runs.error ? <Notice tone="error">{runs.error}</Notice> : null}
        {(runs.data?.items ?? []).map((run) => (
          <div key={run.jobId} className="space-y-1 border-t border-admin-border pt-2">
            <p className="flex flex-wrap items-center gap-2">
              <Badge variant={resultTone(run.verdict)}>{run.verdict ?? 'NOT RUN'}</Badge>
              <span>
                {run.status}, {formatTime(run.createdAt)}
              </span>
            </p>
            {run.error ? <Notice tone="error">{run.error}</Notice> : null}
            <p className="flex flex-wrap gap-2">
              {run.files.map((name) => (
                <Button
                  key={name}
                  variant="outline"
                  size="sm"
                  loading={busy === run.jobId + name}
                  onClick={() => void act(run.jobId + name, '', async () => saveBlob(await aiccListeningAudioApi.file(run.jobId, name), name))}
                >
                  {name}
                </Button>
              ))}
            </p>
          </div>
        ))}
      </CardContent>
    </Card>
  );
}

function RecoveryEditor({ jobId, onSaved }: { jobId: string; onSaved: (id: string) => void }) {
  const [edits, setEdits] = useState('');
  const { busy, message, act } = useAction();
  const [texts, setTexts] = useState<{ title: string; body: string }[]>([]);
  const api = aiccFactoryApi.reading;
  return (
    <div className="space-y-2">
      <Button variant="outline" size="sm" loading={busy === 'read'} onClick={() => void act('read', '', async () => {
        setTexts((await api.passages(jobId)).passages);
      })}>View saved passages</Button>
      {texts.map((text, i) => <details key={i}><summary>{text.title}</summary><p className="whitespace-pre-wrap">{text.body}</p></details>)}
      {texts.length > 0 && (
        <>
          <label className="block">Replacement questions 7–22 (JSON array in correction format)
            <textarea className={`${fieldClass} mt-1 h-40 font-mono`} value={edits} onChange={(e) => setEdits(e.target.value)} />
          </label>
          <p>Saving keeps the original texts, prevents a paid restart of this job and leaves the draft on hold for review.</p>
          <Button disabled={!edits.trim() || !!busy} onClick={() => void act('save', 'Draft saved without a provider call.', async () => {
            const questions: unknown = JSON.parse(edits);
            if (!Array.isArray(questions)) throw new Error('Enter a JSON array of questions.');
            onSaved((await api.saveEdit({ failedJobId: jobId, edits: questions })).versionId);
            setEdits('');
          })}>Save recovered draft</Button>
        </>
      )}
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
    </div>
  );
}

function ResultCard({ skill, versionId, reloadJobs, onSaved, editorial }: { skill: RdSkill; versionId: string; reloadJobs: () => void; onSaved: (id: string) => void; editorial: boolean }) {
  const canEdit = useCanEdit();
  const [corrections, setCorrections] = useState('');
  const api = aiccFactoryApi[skill];
  const version = useAccData<RdVersion>(() => api.version(versionId), versionId);
  const { busy, message, act } = useAction();
  const data = version.data?.versionId === versionId ? version.data : null;

  let items: Array<{ number: number; part?: string; type: string; revised?: { stem?: string; key?: string; options?: Record<string, string> }; gs?: { status?: string; check?: string; solves?: Array<{ answer?: string; agrees?: boolean }> } }> = [];
  try {
    items = data ? (JSON.parse(data.contentJson).items ?? []) : [];
  } catch {
    items = [];
  }

  const download = (audience: RdAudience, format: RdFormat) =>
    void act(`${audience}-${format}`, '', async () => {
      const blob = await api.exportFile(versionId, audience, format);
      saveBlob(blob, `${skill}-part-${(items[0]?.part ?? 'A').toLowerCase()}-${audience === 'tutor' ? 'tutor-pack' : 'question-paper'}.${format}`);
    });

  return (
    <Card>
      <CardHeader>
        <CardTitle>Result</CardTitle>
        <CardDescription>
          Resolve automatic checks on HOLD before recording a pass. Reviewers assess the remaining rules in the matrix. Drafts stay hidden from learners.
        </CardDescription>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {version.error ? <Notice tone="error">{version.error}</Notice> : null}
        {!data ? (
          <p className="text-admin-fg-muted">Loading...</p>
        ) : (
          <>
            <p className="flex flex-wrap items-center gap-2">
              <Badge variant={resultTone(data.verdict)}>{data.verdict ?? 'NOT RUN'}</Badge>
              <StatusBadge status={data.status} kind="version" />
              <span className="text-admin-fg-muted">Version {data.versionNumber}</span>
            </p>
            <div className="flex flex-wrap gap-2">
              {(['candidate', 'tutor'] as const).flatMap((audience) =>
                (['pdf', 'json'] as const).map((format) => (
                  <Button key={`${audience}-${format}`} variant="outline" size="sm" loading={busy === `${audience}-${format}`} onClick={() => download(audience, format)}>
                    {audience === 'candidate' ? 'Question paper' : 'Tutor pack'} ({format.toUpperCase()})
                  </Button>
                )),
              )}
            </div>
            {canEdit && items.length > 0 ? (
              <details>
                <summary className="cursor-pointer">Correct Part {items[0]?.part}</summary>
                <label className="block">
                  Changed questions (JSON array)
                  <textarea className={`${fieldClass} mt-1 h-40 font-mono`} value={corrections} onChange={(event) => setCorrections(event.target.value)} />
                </label>
                <p>Include number, revised, evidence, rationale, distractors and the updated evidence_record for each edit. In positions, give the source text_ref, location and quote. Explain the attraction and failure of each wrong answer.</p>
                {skill === 'reading' ? (
                  <Button variant="outline" disabled={!!busy || !corrections.trim()} onClick={() => void act('save', 'Saved for review.', async () => {
                    const edits: unknown = JSON.parse(corrections);
                    if (!Array.isArray(edits)) throw new Error('Enter a JSON array of changed questions.');
                    onSaved((await api.saveEdit({ versionId, edits })).versionId);
                  })}>Save draft without paid checks</Button>
                ) : null}
                <p>Rechecking runs two paid checks. The original stays unchanged.</p>
                <Button disabled={!!busy || (!editorial && !corrections.trim())} onClick={() => void act('correct', 'Recheck requested. Follow its progress in Jobs.', async () => {
                  const edits: unknown = JSON.parse(corrections.trim() || '[]');
                  if (!Array.isArray(edits)) throw new Error('Enter a JSON array of changed questions.');
                  await api.correct(versionId, edits);
                  setCorrections('');
                  reloadJobs();
                })}>Recheck corrected draft</Button>
              </details>
            ) : null}
            {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Q</th>
                    <th className={thClass}>Question</th>
                    <th className={thClass}>Key</th>
                    <th className={thClass}>No-key solver</th>
                    <th className={thClass}>Status</th>
                  </tr>
                </thead>
                <tbody>
                  {items.map((i) => (
                    <tr key={i.number}>
                      <td className={tdClass}>{i.number}</td>
                      <td className={tdClass}>
                        {i.revised?.stem}
                        {Object.entries(i.revised?.options ?? {}).map(([letter, option]) => (
                          <span key={letter} className="block text-admin-fg-muted">
                            {letter}. {option}
                          </span>
                        ))}
                      </td>
                      <td className={tdClass}>{i.revised?.key}</td>
                      <td className={tdClass}>
                        {i.gs?.solves?.[0] ? `${i.gs.solves[0].answer} (${i.gs.solves[0].agrees ? 'agrees' : 'does not agree'})` : 'no answer'}
                      </td>
                      <td className={tdClass}>{i.gs?.check ?? i.gs?.status}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <ul className="space-y-1">
              {data.checks.map((c) => (
                <li key={c.key} className="flex flex-wrap items-start gap-2">
                  <Badge variant={resultTone(c.result)}>{c.result}</Badge>
                  <span className="min-w-0 flex-1">
                    {c.key.replace(/_/g, ' ')} <span className="text-admin-fg-muted">{c.detail}</span>
                  </span>
                </li>
              ))}
            </ul>

            <SignOffs api={api} version={data} onSaved={version.reload} />

            <details>
              <summary className="cursor-pointer">Rule coverage matrix ({data.matrix.length} rules)</summary>
              <div className="overflow-x-auto">
                <table className={tableClass}>
                  <thead>
                    <tr>
                      {['Rule', 'Version', 'Part', 'Stage', 'Severity', 'Method', 'Result', 'Note'].map((h) => (
                        <th key={h} className={thClass}>
                          {h}
                        </th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {data.matrix.map((r) => (
                      <tr key={r.id}>
                        <td className={tdClass}>{r.id}</td>
                        <td className={tdClass}>{r.version}</td>
                        <td className={tdClass}>{r.part}</td>
                        <td className={tdClass}>{r.stage}</td>
                        <td className={tdClass}>{r.severity}</td>
                        <td className={tdClass}>{r.method}</td>
                        <td className={tdClass}>
                          <Badge variant={resultTone(r.result)}>{r.result}</Badge>
                        </td>
                        <td className={tdClass}>{r.note}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </details>
          </>
        )}
      </CardContent>
    </Card>
  );
}

export default function ReadingPanel({ skill = 'reading' }: { skill?: RdSkill }) {
  const api = aiccFactoryApi[skill];
  const about = SKILLS[skill];
  const canEdit = useCanEdit();
  const isSuper = useIsSuperAdmin();
  const readiness = useAccData(() => api.readiness());
  const source = useAccData(() => api.source());
  const jobs = useAccData(() => api.jobs());
  const { busy, message, act } = useAction();
  const [part, setPart] = useState<RdPart>('A');
  const [topic, setTopic] = useState('');
  const [paperId, setPaperId] = useState('');
  const [notes, setNotes] = useState('');
  const [files, setFiles] = useState<File[]>([]);
  const [openVersion, setOpenVersion] = useState<string | null>(null);

  const list = jobs.data?.items ?? [];
  const drafts = jobs.data?.drafts ?? [];
  const onSaved = (id: string) => { setOpenVersion(id); jobs.reload(); };
  const inFlight = list.some((j) => j.status === 'run_requested' || j.status === 'running');
  const reloadJobs = jobs.reload;
  useEffect(() => {
    if (!inFlight) return;
    const timer = setInterval(reloadJobs, 4000);
    return () => clearInterval(timer);
  }, [inFlight, reloadJobs]);

  return (
    <div className="space-y-4">
      {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

      <Card>
        <CardHeader>
          <CardTitle>{about.name} Factory</CardTitle>
          <CardDescription>{about.about}</CardDescription>
        </CardHeader>
        <CardContent className="space-y-1 text-sm">
          {readiness.error ? <Notice tone="error">{readiness.error}</Notice> : null}
          {readiness.data?.items.map((i) => (
            <p key={i.key} className="flex flex-wrap items-start gap-2">
              <Badge variant={i.ok ? 'success' : 'warning'}>{i.ok ? 'Ready' : 'Needed'}</Badge>
              <span className="min-w-0 flex-1">{i.message}</span>
            </p>
          ))}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>Source pack</CardTitle>
          <CardDescription>
            Rulebook, rules, rubric, examples, schemas and stage prompts, kept in private storage. Uploading a file with the same name replaces it. Never upload
            holdout or passphrase files.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {source.error ? <Notice tone="error">{source.error}</Notice> : null}
          {source.data?.missing.length ? <Notice tone="info">Still missing: {source.data.missing.join(', ')}</Notice> : null}
          {isSuper ? (
            <div className="flex flex-wrap items-center gap-2">
              <input aria-label="Source pack files" type="file" multiple accept=".md,.json,.csv" onChange={(e) => setFiles(Array.from(e.target.files ?? []))} />
              <Button
                size="sm"
                disabled={files.length === 0}
                loading={busy === 'upload'}
                onClick={() =>
                  void act('upload', 'Uploaded.', async () => {
                    await api.upload(files);
                    source.reload();
                    readiness.reload();
                  })
                }
              >
                Upload
              </Button>
            </div>
          ) : (
            <p className="text-admin-fg-muted">Only a Super Admin can upload source files.</p>
          )}
          {source.data?.files.length ? (
            <details>
              <summary className="cursor-pointer">{source.data.files.length} files stored</summary>
              <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>File</th>
                    <th className={thClass}>Size</th>
                    <th className={thClass}>SHA-256</th>
                    <th className={thClass}>Uploaded</th>
                  </tr>
                </thead>
                <tbody>
                  {source.data.files.map((f) => (
                    <tr key={f.name}>
                      <td className={tdClass}>{f.name}</td>
                      <td className={tdClass}>{f.sizeBytes.toLocaleString()} B</td>
                      <td className={`${tdClass} font-mono`} title={f.sha256}>
                        {f.sha256.slice(0, 16)}
                      </td>
                      <td className={tdClass}>{formatTime(f.updatedAt)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
              </div>
            </details>
          ) : null}
        </CardContent>
      </Card>

      {canEdit ? (
        <Card>
          <CardHeader>
            <CardTitle>Commission a part</CardTitle>
            <CardDescription>The writer model first proposes a blueprint. Nothing is written until you accept it.</CardDescription>
          </CardHeader>
          <CardContent className="space-y-2 text-sm">
            <label className="block text-xs font-medium text-admin-fg-muted" htmlFor="rd-part">
              Part
            </label>
            <select id="rd-part" className={fieldClass} value={part} onChange={(e) => setPart(e.target.value as RdPart)}>
              {(['A', 'B', 'C'] as const).map((p) => (
                <option key={p} value={p}>
                  Part {p}: {about.parts[p]}
                </option>
              ))}
            </select>
            <label className="block text-xs font-medium text-admin-fg-muted" htmlFor="rd-topic">
              Topic
            </label>
            <input id="rd-topic" className={fieldClass} value={topic} maxLength={200} onChange={(e) => setTopic(e.target.value)} />
            <label className="block text-xs font-medium text-admin-fg-muted" htmlFor="rd-paper">
              Paper id (optional)
            </label>
            <input id="rd-paper" className={fieldClass} value={paperId} maxLength={40} onChange={(e) => setPaperId(e.target.value)} />
            <label className="block text-xs font-medium text-admin-fg-muted" htmlFor="rd-notes">
              Notes for the planner (optional)
            </label>
            <textarea id="rd-notes" className={fieldClass} rows={3} value={notes} maxLength={4000} onChange={(e) => setNotes(e.target.value)} />
            <Button
              size="sm"
              disabled={!topic.trim() || !readiness.data?.ready}
              loading={busy === 'plan'}
              onClick={() =>
                void act('plan', 'Planning started.', async () => {
                  await api.plan({ part, topic: topic.trim(), paperId: paperId.trim() || undefined, notes: notes.trim() || undefined });
                  jobs.reload();
                })
              }
            >
              Plan Part {part}
            </Button>
          </CardContent>
        </Card>
      ) : null}

      <Card>
        <CardHeader>
          <CardTitle>Jobs</CardTitle>
          <CardDescription>Each model call is recorded in the usage ledger and counts toward the daily dollar limit.</CardDescription>
        </CardHeader>
        <CardContent className="space-y-3 text-sm">
          {jobs.error ? <Notice tone="error">{jobs.error}</Notice> : null}
          {list.length === 0 && !jobs.loading ? <p className="text-admin-fg-muted">No {about.name} jobs yet.</p> : null}
          {list.map((job) => (
            <div key={job.id} className="space-y-2 rounded-admin-lg border border-admin-border p-3">
              <p className="flex flex-wrap items-center gap-2">
                <span className="font-medium">
                  Part {job.part} {job.kind.endsWith('_plan') ? 'blueprint' : 'draft'}: {job.topic}
                </span>
                <StatusBadge status={job.status} />
                {job.verdict ? <Badge variant={resultTone(job.verdict)}>{job.verdict}</Badge> : null}
                <span className="text-admin-fg-muted">{formatTime(job.createdAt)}</span>
              </p>
              <p className="flex flex-wrap gap-2">
                {job.steps.map((s) => (
                  <span key={s.name} className="flex items-center gap-1">
                    {s.name} <StatusBadge status={s.status} />
                  </span>
                ))}
              </p>
              {job.errorMessage ? <Notice tone="error">{job.errorMessage}</Notice> : null}
              {canEdit && skill === 'reading' && job.part === 'C' && job.status === 'failed' && job.steps.some((s) => s.name === 'rd.items' && s.status === 'failed')
                ? <RecoveryEditor jobId={job.id} onSaved={onSaved} /> : null}
              {canEdit && ['failed', 'paused', 'blocked'].includes(job.status) ? (
                <Button
                  variant="outline"
                  size="sm"
                  loading={busy === `resume-${job.id}`}
                  onClick={() =>
                    void act(`resume-${job.id}`, 'Resumed.', async () => {
                      await aiCommandCentreApi.requestJobResume(job.id);
                      jobs.reload();
                    })
                  }
                >
                  Resume
                </Button>
              ) : null}
              {canEdit && job.status === 'completed' && job.blueprintStatus === 'proposed' ? <BlueprintEditor api={api} job={job} onAccepted={jobs.reload} /> : null}
              {job.resultAssetVersionId ? (
                <Button variant="outline" size="sm" onClick={() => setOpenVersion(job.resultAssetVersionId)}>
                  Open result
                </Button>
              ) : null}
            </div>
          ))}
        </CardContent>
      </Card>

      {drafts.length > 0 ? <Card>
        <CardHeader><CardTitle>Editorial drafts awaiting independent checks</CardTitle></CardHeader>
        <CardContent className="space-y-2">
          {drafts.map((d) => <div key={d.versionId}>
            <Button size="sm" variant="outline" onClick={() => setOpenVersion(d.versionId)}>Open Part {d.part}</Button>{' '}
            {d.title} · {formatTime(d.createdAt)}
          </div>)}
        </CardContent>
      </Card> : null}
      {isSuper ? <DraftPaperCard api={api} jobs={list} drafts={drafts} /> : null}
      {isSuper && skill === 'listening' ? <ListeningAudioCard jobs={list} /> : null}

      {openVersion ? <ResultCard key={openVersion} skill={skill} versionId={openVersion} reloadJobs={jobs.reload} onSaved={onSaved} editorial={drafts.some((d) => d.versionId === openVersion)} /> : null}
    </div>
  );
}
