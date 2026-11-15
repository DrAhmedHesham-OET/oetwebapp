'use client';

import { useCallback, useEffect, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { aiccWritingApi, type WrAssessFormat, type WrAssessRow, type WrAssessView, type WrReadiness } from '@/lib/api/aicc-writing';
import { Notice, errorText, fieldClass, formatTime, tableClass, tdClass, thClass } from './shared';
import { Field, saveBlob } from './writing-ui';

interface Props {
  readiness: WrReadiness | null;
  canEdit: boolean;
}

const POLL_MS = 5000;
const STATUS_TONE: Record<string, 'success' | 'warning' | 'danger' | 'info' | 'muted'> = { completed: 'success', running: 'info', queued: 'warning', failed: 'danger' };
const SEVERITY_TONE = (s: string) => (['critical', 'major', 'high'].includes(s) ? 'danger' : ['moderate', 'medium'].includes(s) ? 'warning' : 'muted') as 'danger' | 'warning' | 'muted';

/** Assess a candidate letter. The platform's own Writing grader, rulebook, rule engine and secondary reviewer assess a letter you paste or upload, against the case
 *  notes you give. Nothing is saved on any candidate record and no candidate credit is used. The assessment runs in the background (several minutes), so this
 *  screen checks on it every few seconds. */
export default function WritingAssessPanel({ readiness, canEdit }: Props) {
  const professions = readiness?.professions ?? [];
  const letterTypes = readiness?.letterTypes ?? [];
  const [profession, setProfession] = useState('');
  const [letterType, setLetterType] = useState('');
  const [label, setLabel] = useState('');
  const [todayDate, setTodayDate] = useState('');
  const [taskText, setTaskText] = useState('');
  const [caseNotes, setCaseNotes] = useState('');
  const [letterText, setLetterText] = useState('');
  const [paperScan, setPaperScan] = useState(false);
  const [file, setFile] = useState<File | null>(null);
  const [view, setView] = useState<WrAssessView | null>(null);
  const [recent, setRecent] = useState<WrAssessRow[]>([]);
  const [busy, setBusy] = useState<string | null>(null);
  const [message, setMessage] = useState<{ tone: 'error' | 'ok' | 'info'; text: string } | null>(null);

  const reloadRecent = useCallback(async () => {
    try {
      setRecent((await aiccWritingApi.assessList()).items);
    } catch {
      // The list is a convenience: the open assessment still shows.
    }
  }, []);

  useEffect(() => {
    void reloadRecent();
  }, [reloadRecent]);

  const activeId = view && (view.status === 'queued' || view.status === 'running') ? view.id : null;
  useEffect(() => {
    if (!activeId) return;
    const timer = setInterval(() => {
      aiccWritingApi
        .assessGet(activeId)
        .then((v) => {
          setView(v);
          if (v.status !== 'queued' && v.status !== 'running') void reloadRecent();
        })
        .catch(() => undefined);
    }, POLL_MS);
    return () => clearInterval(timer);
  }, [activeId, reloadRecent]);

  async function readFile() {
    if (!file) return;
    setBusy('file');
    setMessage(null);
    try {
      const e = await aiccWritingApi.importFile(file, paperScan);
      setLetterText(e.lines.map((l) => l.text).join('\n'));
      const parts = [`${e.lines.length} line(s) read from ${e.fileName}.`];
      if (e.removedBookletLines.length > 0) parts.push(`${e.removedBookletLines.length} printed booklet line(s) were recognised and removed, so they are not assessed as the candidate's writing.`);
      if (e.injectionSignals.length > 0) parts.push('Some wording looks like an instruction. It is treated as the candidate\'s text, never obeyed.');
      parts.push('Check the text below before you assess it.');
      setMessage({ tone: 'ok', text: parts.join(' ') });
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }

  async function start() {
    setBusy('start');
    setMessage(null);
    try {
      const row = await aiccWritingApi.assessStart({
        profession: profession || professions[0] || '',
        letterType: letterType || letterTypes[0]?.code || '',
        taskText,
        caseNotes,
        letterText,
        todayDate: todayDate || null,
        label: label || null,
      });
      setView(await aiccWritingApi.assessGet(row.id));
      setMessage({ tone: 'info', text: 'Queued. The assessment takes a few minutes. You can leave this page and open it again from the recent list.' });
      void reloadRecent();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }

  async function open(id: string) {
    setBusy('open');
    setMessage(null);
    try {
      setView(await aiccWritingApi.assessGet(id));
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }

  async function download(format: WrAssessFormat) {
    if (!view) return;
    setBusy(format);
    try {
      saveBlob(await aiccWritingApi.assessReport(view.id, format), `writing-assessment-${view.id.slice(0, 8)}.${format}`);
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }

  async function remove() {
    if (!view || !window.confirm('Delete this letter test, including the pasted letter and its result?')) return;
    setBusy('delete');
    try {
      await aiccWritingApi.assessDelete(view.id);
      setView(null);
      void reloadRecent();
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }

  const ready = canEdit && taskText.trim() && caseNotes.trim() && letterText.trim();
  const r = view?.result ?? null;

  return (
    <div className="space-y-4">
      <Card>
        <CardHeader>
          <CardTitle>Assess a candidate letter</CardTitle>
          <CardDescription>
            Uses the same Writing grader, rulebook, rule engine and secondary reviewer as the website. Nothing is saved on any candidate record and no candidate credit is used.
            Each assessment is a real grading call and appears in the AI usage records under your own account.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-3">
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}
          <div className="grid gap-3 md:grid-cols-4">
            <Field label="Profession">
              <select className={fieldClass} value={profession || professions[0] || ''} onChange={(e) => setProfession(e.target.value)}>
                {professions.map((p) => (
                  <option key={p}>{p}</option>
                ))}
              </select>
            </Field>
            <Field label="Letter type">
              <select className={fieldClass} value={letterType || letterTypes[0]?.code || ''} onChange={(e) => setLetterType(e.target.value)}>
                {letterTypes.map((t) => (
                  <option key={t.code} value={t.code}>
                    {t.label}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Today's date in the task (optional)" hint="For example 12 May 2026.">
              <input className={fieldClass} value={todayDate} onChange={(e) => setTodayDate(e.target.value)} />
            </Field>
            <Field label="Name for this test (optional)" hint="Only to find it again.">
              <input className={fieldClass} value={label} onChange={(e) => setLabel(e.target.value)} maxLength={120} />
            </Field>
          </div>
          <Field label="Writing task" hint="The task text the candidate was given (the recipient, the purpose of the letter).">
            <textarea className={fieldClass} rows={3} value={taskText} onChange={(e) => setTaskText(e.target.value)} />
          </Field>
          <Field label="Case notes" hint="One fact per line. The assessment is made against these notes only.">
            <textarea className={fieldClass} rows={8} value={caseNotes} onChange={(e) => setCaseNotes(e.target.value)} />
          </Field>
          <Field label="Candidate letter" hint="Paste the letter, or read it from a file below. The OET ceiling is 400 words.">
            <textarea className={fieldClass} rows={12} value={letterText} onChange={(e) => setLetterText(e.target.value)} />
          </Field>
          <div className="flex flex-wrap items-end gap-3 rounded-admin-lg border border-admin-border p-3">
            <Field label="Or read the letter from a file (PDF, Word, text or a photo)">
              <input type="file" accept=".pdf,.doc,.docx,.txt,.png,.jpg,.jpeg,.heic" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
            </Field>
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={paperScan} onChange={(e) => setPaperScan(e.target.checked)} />
              This is a scan or photo of a handwritten answer booklet
            </label>
            <Button size="sm" variant="outline" disabled={!file || !canEdit || busy !== null} loading={busy === 'file'} onClick={() => void readFile()}>
              Read the file
            </Button>
          </div>
          <p className="text-xs text-admin-fg-muted">
            For a handwritten booklet, printed booklet instructions are recognised and removed before anything is assessed. Always read the text it found before you assess it.
          </p>
          <div className="flex items-center gap-3">
            <Button disabled={!ready || busy !== null || Boolean(activeId)} loading={busy === 'start'} onClick={() => void start()}>
              Assess this letter
            </Button>
            {!canEdit ? <span className="text-sm text-admin-fg-muted">Assessing needs the Content Editor role.</span> : null}
          </div>
        </CardContent>
      </Card>

      {view ? (
        <Card>
          <CardHeader>
            <CardTitle className="flex flex-wrap items-center gap-2">
              {view.label || 'Letter test'} <Badge variant={STATUS_TONE[view.status] ?? 'muted'}>{view.status}</Badge>
            </CardTitle>
            <CardDescription>
              {view.input.profession} - {view.input.letterType} - started {formatTime(view.createdAt)}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4 text-sm">
            {activeId ? <Notice tone="info">The assessment is {view.status}. This page updates by itself.</Notice> : null}
            {view.status === 'failed' ? <Notice tone="error">{view.error ?? 'The assessment failed. Run it again.'}</Notice> : null}
            {r ? (
              <>
                <div className="flex flex-wrap items-center gap-3">
                  <span className="text-3xl font-semibold">{r.estimatedScaledScore}</span>
                  <span className="text-admin-fg-muted">/ 500 Writing Assessment Score</span>
                  <Badge variant={r.meetsPassAnchor ? 'success' : 'warning'}>grade {r.gradeLetter}</Badge>
                  <span className="text-admin-fg-muted">
                    raw {r.rawTotal} / {r.rawMax}
                  </span>
                  <Badge variant={r.reviewStatus === 'reviewed' ? 'success' : 'warning'}>review: {r.reviewStatus.replace('_', ' ')}</Badge>
                </div>
                <p className="text-admin-fg-muted">{r.reviewNote}</p>
                <div className="flex flex-wrap gap-2">
                  {(['pdf', 'docx', 'json'] as WrAssessFormat[]).map((f) => (
                    <Button key={f} size="sm" variant="outline" disabled={busy !== null} loading={busy === f} onClick={() => void download(f)}>
                      Download {f === 'docx' ? 'Word' : f.toUpperCase()}
                    </Button>
                  ))}
                  <Button size="sm" variant="ghost" disabled={!canEdit || busy !== null} onClick={() => void remove()}>
                    Delete this test
                  </Button>
                </div>

                <table className={tableClass}>
                  <thead>
                    <tr>
                      <th className={thClass}>Criterion</th>
                      <th className={thClass}>Score</th>
                      <th className={thClass}>What to know</th>
                    </tr>
                  </thead>
                  <tbody>
                    {r.criteria.map((c) => (
                      <tr key={c.code}>
                        <td className={tdClass}>{c.label}</td>
                        <td className={tdClass}>
                          {c.score} / {c.maxScore}
                        </td>
                        <td className={tdClass}>
                          {c.score >= c.maxScore ? c.strength : c.limitation}
                          {c.score < c.maxScore && c.improvement ? <span className="block text-admin-fg-muted">To improve: {c.improvement}</span> : null}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>

                {r.priorities.length > 0 ? (
                  <div>
                    <p className="mb-1 font-medium">Areas for improvement</p>
                    <ul className="list-disc space-y-1 pl-5">
                      {r.priorities.map((p) => (
                        <li key={p}>{p}</li>
                      ))}
                    </ul>
                  </div>
                ) : null}

                <div>
                  <p className="mb-1 font-medium">Mistakes and suggested corrections ({r.findings.filter((f) => !f.isGroupedDuplicate).length})</p>
                  <table className={tableClass}>
                    <thead>
                      <tr>
                        <th className={thClass}>Written</th>
                        <th className={thClass}>Suggested</th>
                        <th className={thClass}>Why</th>
                      </tr>
                    </thead>
                    <tbody>
                      {r.findings
                        .filter((f) => !f.isGroupedDuplicate)
                        .map((f, i) => (
                          <tr key={`${f.ruleSource}-${i}`}>
                            <td className={tdClass}>
                              <Badge variant={SEVERITY_TONE(f.severity)} size="sm">
                                {f.severity}
                              </Badge>{' '}
                              {f.quote ?? '-'}
                              <span className="block text-xs text-admin-fg-muted">
                                {f.category} - {f.criterion.replace(/_/g, ' ')}
                              </span>
                            </td>
                            <td className={tdClass}>{f.correction ?? '-'}</td>
                            <td className={tdClass}>{f.message}</td>
                          </tr>
                        ))}
                    </tbody>
                  </table>
                </div>

                <div>
                  <p className="mb-1 font-medium">Case-note coverage</p>
                  <ul className="space-y-1">
                    {r.facts.map((f, i) => (
                      <li key={`${f.sourceReference}-${i}`}>
                        <Badge variant={f.candidateStatus === 'missing' ? 'warning' : 'muted'} size="sm">
                          {f.candidateStatus}
                        </Badge>{' '}
                        {f.factText} <span className="text-admin-fg-muted">({f.sourceReference})</span>
                      </li>
                    ))}
                  </ul>
                </div>

                <p>
                  <span className="font-medium">Words:</span> {r.words.totalWords} in total, {r.words.bodyWords} in the body (guide {r.words.guideMin} to {r.words.guideMax}:{' '}
                  {r.words.bodyWithinGuide ? 'within' : 'outside'}). <span className="text-admin-fg-muted">{r.words.convention}</span>
                </p>
                <div className="rounded-admin-lg border border-admin-border p-3 text-xs text-admin-fg-muted">
                  <p>Grading model: {r.versions.gradingModel}</p>
                  <p>
                    Secondary review: {r.reviewStatus}
                    {r.versions.reviewModel ? ` (${r.versions.reviewProvider} / ${r.versions.reviewModel}, reviewer ${r.versions.reviewerVersion})` : ''}
                  </p>
                  <p>
                    Rulebook {r.versions.rulebookVersion} ({r.versions.rulebookRulesApplied} rules applied) - rule pack {r.versions.rulePackVersion}
                    {r.versions.canonVersion ? ` - canon ${r.versions.canonVersion}` : ''}
                  </p>
                  {r.notes.map((n) => (
                    <p key={n}>{n}</p>
                  ))}
                </div>
              </>
            ) : null}
          </CardContent>
        </Card>
      ) : null}

      <Card>
        <CardHeader>
          <CardTitle>Recent letter tests</CardTitle>
          <CardDescription>Kept for a limited time (a setting), then deleted automatically.</CardDescription>
        </CardHeader>
        <CardContent>
          {recent.length === 0 ? (
            <p className="text-sm text-admin-fg-muted">No letter tests yet.</p>
          ) : (
            <table className={tableClass}>
              <thead>
                <tr>
                  <th className={thClass}>Started</th>
                  <th className={thClass}>Test</th>
                  <th className={thClass}>Status</th>
                  <th className={thClass}>Score</th>
                  <th className={thClass} />
                </tr>
              </thead>
              <tbody>
                {recent.map((row) => (
                  <tr key={row.id}>
                    <td className={tdClass}>{formatTime(row.createdAt)}</td>
                    <td className={tdClass}>
                      {row.label || `${row.profession} ${row.letterType}`}
                    </td>
                    <td className={tdClass}>
                      <Badge variant={STATUS_TONE[row.status] ?? 'muted'} size="sm">
                        {row.status}
                      </Badge>
                    </td>
                    <td className={tdClass}>{row.score !== null ? `${row.score} (${row.grade})` : '-'}</td>
                    <td className={tdClass}>
                      <Button size="sm" variant="ghost" disabled={busy !== null} onClick={() => void open(row.id)}>
                        Open
                      </Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
        </CardContent>
      </Card>
    </div>
  );
}
