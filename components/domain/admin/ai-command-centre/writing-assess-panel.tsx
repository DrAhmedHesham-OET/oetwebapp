'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { ApiError } from '@/lib/api/client';
import { aiccWritingApi, type WrAssessFormat, type WrAssessRow, type WrAssessSource, type WrAssessView, type WrReadiness } from '@/lib/api/aicc-writing';
import { Notice, errorText, fieldClass, formatTime, tableClass, tdClass, thClass } from './shared';
import SetupChecklist from './setup-checklist';
import { DetectionSuggestion, useDetection } from './writing-assess-detect';
import AssessResults from './writing-assess-results';
import { DEFAULT_FORMATS, composeLetterText, composeNotes, countWords, summariseReads, useLetterCards } from './writing-letter-cards';
import LetterPages, { ReadNotices } from './writing-letter-pages';
import { Field, saveBlob } from './writing-ui';

interface Props {
  readiness: WrReadiness | null;
  canEdit: boolean;
}

const POLL_MS = 5000;
const MAX_POLL_FAILURES = 5;
const STATUS_TONE: Record<string, 'success' | 'warning' | 'danger' | 'info' | 'muted'> = { completed: 'success', running: 'info', queued: 'warning', failed: 'danger' };
const WORD_CEILING = 400;

type Message = { tone: 'error' | 'ok' | 'info'; text: string } | null;

/** Assess a candidate letter. Upload photos (or a PDF, Word or text file) of the letter, and optionally the case notes and writing task, or paste the text.
 *  The platform reads the pages, suggests the letter type, and assesses the letter: against the case notes with the same grader, rulebook and secondary
 *  review as the website, or on language, organisation and genre alone when there are no case notes. Nothing is saved on any candidate record and no
 *  candidate credit is used. The assessment runs in the background (several minutes), so this screen checks on it every few seconds. */
export default function WritingAssessPanel({ readiness, canEdit }: Props) {
  const professions = readiness?.professions ?? [];
  const letterTypes = readiness?.letterTypes ?? [];
  const limits = {
    maxPages: readiness?.letterMaxPages ?? 40,
    maxBytes: (readiness?.letterMaxFileMb ?? 25) * 1024 * 1024,
    formats: readiness?.letterFormats?.length ? readiness.letterFormats : DEFAULT_FORMATS,
  };

  const [profession, setProfession] = useState('auto');
  const [letterType, setLetterType] = useState('auto');
  const [label, setLabel] = useState('');
  const [todayDate, setTodayDate] = useState('');
  const [taskText, setTaskText] = useState('');
  const [caseNotes, setCaseNotes] = useState('');
  const [letterText, setLetterText] = useState('');
  /** The letter text exactly as it was read from the pages; null when the letter was typed or pasted. */
  const [ocrSnapshot, setOcrSnapshot] = useState<string | null>(null);
  const [sourceMeta, setSourceMeta] = useState<{ files: string[]; pages: number }>({ files: [], pages: 0 });
  const [letterReadAt, setLetterReadAt] = useState<number | null>(null);
  const [notesSnapshot, setNotesSnapshot] = useState<{ task: string; notes: string } | null>(null);
  const [notesReadAt, setNotesReadAt] = useState<number | null>(null);
  const [view, setView] = useState<WrAssessView | null>(null);
  const [recent, setRecent] = useState<WrAssessRow[]>([]);
  const [busy, setBusy] = useState<string | null>(null);
  const [message, setMessage] = useState<Message>(null);

  const letter = useLetterCards('letter', limits);
  const notes = useLetterCards('notes', limits);
  const detect = useDetection(taskText, caseNotes, letterText);
  const letterSummary = useMemo(() => summariseReads(letter.cards), [letter.cards]);
  const notesSummary = useMemo(() => summariseReads(notes.cards), [notes.cards]);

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

  // The pages being gone means the text no longer came from them: a later pasted letter must not carry the old OCR text as its source.
  const letterPageCount = letter.cards.length;
  const notesPageCount = notes.cards.length;
  useEffect(() => {
    if (letterPageCount > 0) return;
    setOcrSnapshot(null);
    setSourceMeta({ files: [], pages: 0 });
    setLetterReadAt(null);
  }, [letterPageCount]);
  useEffect(() => {
    if (notesPageCount > 0) return;
    setNotesSnapshot(null);
    setNotesReadAt(null);
  }, [notesPageCount]);

  const activeId = view && (view.status === 'queued' || view.status === 'running') ? view.id : null;
  useEffect(() => {
    if (!activeId) return;
    // `off` makes a late answer for one test unable to overwrite another that was opened since.
    let off = false;
    let failures = 0;
    const timer = setInterval(() => {
      aiccWritingApi
        .assessGet(activeId)
        .then((v) => {
          if (off) return;
          failures = 0;
          setView(v);
          if (v.status !== 'queued' && v.status !== 'running') void reloadRecent();
        })
        .catch((e: unknown) => {
          if (off) return;
          if (e instanceof ApiError && e.status === 404) {
            // Deleted or expired while it was open: stop polling instead of asking for ever.
            setView(null);
            setMessage({ tone: 'error', text: 'That letter test no longer exists. It may have been deleted or have expired.' });
            void reloadRecent();
            return;
          }

          failures += 1;
          if (failures >= MAX_POLL_FAILURES) {
            setView(null);
            setMessage({ tone: 'error', text: `Lost contact with the server (${errorText(e)}). Open the test again from the recent list to carry on watching it.` });
          }
        });
    }, POLL_MS);
    return () => {
      off = true;
      clearInterval(timer);
    };
  }, [activeId, reloadRecent]);

  // A "no text could be read" or "queued" notice describes the pages that were just read or sent; once the pages are removed or replaced it is stale.
  useEffect(() => {
    setMessage((m) => (m && (m.text.startsWith('No text could be read') || m.text.startsWith('Queued.')) ? null : m));
  }, [letter.changes, notes.changes]);

  function reportProblems(problems: string[]) {
    if (problems.length > 0) setMessage({ tone: 'error', text: problems.join(' ') });
  }

  async function readLetter(opts: { ids?: string[]; force?: boolean } = {}) {
    setMessage(null);
    if (letterText.trim() && letterText !== ocrSnapshot && !window.confirm('Reading replaces the text in the Letter text box, including anything you typed or corrected. Continue?')) return;
    const readAt = letter.changes;
    const cards = await letter.read(opts);
    const text = composeLetterText(cards);
    if (!text) {
      setMessage({ tone: 'error', text: 'No text could be read from the pages. Check the photos are sharp and the right way up, then press Retry on a page.' });
      return;
    }

    const summary = summariseReads(cards);
    setLetterText(text);
    setOcrSnapshot(text);
    setSourceMeta({ files: summary.files, pages: summary.pages });
    setLetterReadAt(readAt);
    setMessage({ tone: 'ok', text: `${summary.pages} page${summary.pages === 1 ? '' : 's'} read. Check the text against the photos and correct any misread word before you assess it.` });
  }

  async function readNotes(opts: { ids?: string[]; force?: boolean } = {}) {
    setMessage(null);
    const edited = (taskText.trim() || caseNotes.trim()) && (!notesSnapshot || taskText !== notesSnapshot.task || caseNotes !== notesSnapshot.notes);
    if (edited && !window.confirm('Reading replaces the writing task and case notes in the boxes below, including anything you typed or corrected. Continue?')) return;
    const readAt = notes.changes;
    const cards = await notes.read(opts);
    const composed = composeNotes(cards);
    if (!composed.notes && !composed.taskText) {
      setMessage({ tone: 'error', text: 'No text could be read from the case notes. Check the pages, then press Retry on a page.' });
      return;
    }

    const nextTask = composed.taskText || taskText;
    const nextNotes = composed.notes || caseNotes;
    setTaskText(nextTask);
    setCaseNotes(nextNotes);
    setNotesSnapshot({ task: nextTask, notes: nextNotes });
    setNotesReadAt(readAt);
    const lines = composed.notes ? composed.notes.split('\n').length : 0;
    setMessage({
      tone: 'ok',
      text: `Case notes read: ${composed.taskText ? 'the writing task and ' : ''}${lines} note line${lines === 1 ? '' : 's'} were put in the boxes below. Check both against the original before you assess.`,
    });
  }

  async function start() {
    setBusy('start');
    setMessage(null);
    try {
      // The source is sent only while the pages it was read from are still on screen: pasted or typed text never carries an old OCR text.
      const source: WrAssessSource | null =
        letter.cards.length > 0 && ocrSnapshot !== null ? { files: sourceMeta.files, pages: sourceMeta.pages, ocrText: ocrSnapshot, ocrEdited: letterText !== ocrSnapshot } : null;
      const row = await aiccWritingApi.assessStart({
        profession,
        letterType,
        taskText,
        caseNotes,
        letterText,
        todayDate: todayDate || null,
        label: label || null,
        source,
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
    if (!view || !window.confirm('Delete this letter test, including the letter and its result?')) return;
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

  const hasNotes = caseNotes.trim().length > 0;
  const hasTask = taskText.trim().length > 0;
  const letterWords = countWords(letterText);
  const reading = letter.reading || notes.reading || letter.preparing || notes.preparing;
  const ready = canEdit && letterText.trim().length > 0 && !reading;
  const letterStale = letterReadAt !== null && letter.changes !== letterReadAt;
  const notesStale = notesReadAt !== null && notes.changes !== notesReadAt;

  return (
    <div className="space-y-4">
      <SetupChecklist factory="assess" />

      <Card>
        <CardHeader>
          <CardTitle>Assess a candidate letter</CardTitle>
          <CardDescription>
            Upload the handwritten or typed letter (several photos at once are fine), with the case notes and writing task if you have them, or paste the text. Nothing is saved on any candidate record and no
            candidate credit is used. Each assessment is a real grading call and appears in the AI usage records under your own account.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-4">
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

          <LetterPages
            heading="Candidate letter"
            hint="Photos (JPG, PNG, HEIC, WEBP), a PDF, a Word file or a text file. Printed answer-booklet text is removed before anything is assessed."
            uploadLabel="Upload Candidate Letter"
            readLabel="Read the letter"
            state={letter}
            formats={limits.formats}
            disabled={!canEdit}
            stale={letterStale}
            onProblems={reportProblems}
            onRead={(opts) => void readLetter(opts)}
          />
          <ReadNotices summary={letterSummary} />
          <Field label="Letter text - check it against the photos and correct any misread word" hint={`You can also type or paste a letter here. The OET ceiling is ${WORD_CEILING} words.`}>
            <textarea className={fieldClass} rows={12} value={letterText} onChange={(e) => setLetterText(e.target.value)} />
          </Field>
          <p className={letterWords > WORD_CEILING ? 'text-xs text-red-700 dark:text-red-300' : 'text-xs text-admin-fg-muted'}>
            {letterWords} word{letterWords === 1 ? '' : 's'}
            {letterWords > WORD_CEILING ? `: over the ${WORD_CEILING}-word ceiling, so the assessment will be refused. Shorten the text or remove text that is not the letter.` : ''}
          </p>

          <LetterPages
            heading="Case notes and writing task (optional)"
            hint="Upload the case-notes page(s) (photo, PDF, Word or text) or type them below. Without case notes the letter is assessed on language, organisation and genre only."
            uploadLabel="Upload Case Notes / Writing Task (optional)"
            readLabel="Read the case notes"
            state={notes}
            formats={limits.formats}
            disabled={!canEdit}
            stale={notesStale}
            onProblems={reportProblems}
            onRead={(opts) => void readNotes(opts)}
          />
          <ReadNotices summary={notesSummary} />
          <div className="grid gap-3 md:grid-cols-2">
            <Field label="Writing task" hint="The task text the candidate was given (the recipient, the purpose of the letter). Needed for a full assessment.">
              <textarea className={fieldClass} rows={5} value={taskText} onChange={(e) => setTaskText(e.target.value)} />
            </Field>
            <Field label="Case notes" hint="One fact per line. Leave empty for a letter-only assessment.">
              <textarea className={fieldClass} rows={5} value={caseNotes} onChange={(e) => setCaseNotes(e.target.value)} />
            </Field>
          </div>

          <div className="grid gap-3 md:grid-cols-4">
            <Field label="Profession">
              <select className={fieldClass} value={profession} onChange={(e) => setProfession(e.target.value)}>
                <option value="auto">Auto-detect</option>
                {professions.map((p) => (
                  <option key={p} value={p}>
                    {p}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Letter type">
              <select className={fieldClass} value={letterType} onChange={(e) => setLetterType(e.target.value)}>
                <option value="auto">Auto-detect (recommended)</option>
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
          <DetectionSuggestion
            detection={detect.detection}
            loading={detect.loading}
            error={detect.error}
            letterType={letterType}
            profession={profession}
            onUseLetterType={setLetterType}
            onUseProfession={setProfession}
          />

          {hasNotes ? (
            <Notice tone="info">
              <strong>Full assessment:</strong> the same Writing grader, rulebook and secondary review as the website, against these case notes.
              {hasTask ? '' : ' The writing task is empty: a full assessment needs it, so add the task above or the assessment will be refused.'}
            </Notice>
          ) : (
            <Notice tone="info">
              <strong>Letter-only assessment:</strong> the letter is judged on language, organisation and genre, and on any purpose it shows. Content and the match to the task need the case notes, so they are
              marked not assessed, and no overall /500 score is given.
            </Notice>
          )}

          <div className="flex flex-col gap-2 sm:flex-row sm:items-center">
            <Button className="h-auto min-h-11 w-full whitespace-normal py-2 sm:w-auto" disabled={!ready || busy !== null || Boolean(activeId)} loading={busy === 'start'} onClick={() => void start()}>
              {hasNotes ? 'Assess this letter' : 'Assess this letter (letter only)'}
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
              <Badge variant="outline">{view.mode === 'letter_only' ? 'letter only' : 'full assessment'}</Badge>
            </CardTitle>
            <CardDescription>
              {view.input.profession} - {view.input.letterType} - started {formatTime(view.createdAt)}
            </CardDescription>
          </CardHeader>
          <CardContent className="space-y-4 text-sm">
            {activeId ? <Notice tone="info">The assessment is {view.status}. This page updates by itself.</Notice> : null}
            {view.status === 'failed' ? <Notice tone="error">{view.error ?? 'The assessment failed. Run it again.'}</Notice> : null}
            <AssessResults view={view} busy={busy} canEdit={canEdit} onDownload={(f) => void download(f)} onDelete={() => void remove()} />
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
            <div className="overflow-x-auto">
              <table className={tableClass}>
                <thead>
                  <tr>
                    <th className={thClass}>Started</th>
                    <th className={thClass}>Test</th>
                    <th className={thClass}>Type</th>
                    <th className={thClass}>Status</th>
                    <th className={thClass}>Score</th>
                    <th className={thClass} />
                  </tr>
                </thead>
                <tbody>
                  {recent.map((row) => (
                    <tr key={row.id}>
                      <td className={tdClass}>{formatTime(row.createdAt)}</td>
                      <td className={tdClass}>{row.label || `${row.profession} ${row.letterType}`}</td>
                      <td className={tdClass}>{row.mode === 'letter_only' ? 'Letter only' : 'Full'}</td>
                      <td className={tdClass}>
                        <Badge variant={STATUS_TONE[row.status] ?? 'muted'} size="sm">
                          {row.status}
                        </Badge>
                      </td>
                      <td className={tdClass}>{row.score !== null ? `${row.score} (${row.grade})` : row.mode === 'letter_only' && row.status === 'completed' ? 'letter only' : '-'}</td>
                      <td className={tdClass}>
                        <Button size="sm" variant="ghost" disabled={busy !== null} onClick={() => void open(row.id)}>
                          Open
                        </Button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </CardContent>
      </Card>
    </div>
  );
}
