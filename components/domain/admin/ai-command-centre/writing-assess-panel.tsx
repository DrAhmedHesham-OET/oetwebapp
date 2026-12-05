'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/admin/ui/card';
import { withSpendConfirmation } from '@/lib/api/ai-command-centre';
import { ApiError } from '@/lib/api/client';
import {
  aiccWritingApi,
  type WrAssessEstimates,
  type WrAssessFormat,
  type WrAssessRow,
  type WrAssessSource,
  type WrAssessTask,
  type WrAssessView,
  type WrReadiness,
} from '@/lib/api/aicc-writing';
import { Notice, errorText, fieldClass, formatTime, tableClass, tdClass, thClass, usd } from './shared';
import SetupChecklist from './setup-checklist';
import { DetectionSuggestion, useDetection } from './writing-assess-detect';
import AssessResults from './writing-assess-results';
import {
  DEFAULT_FORMATS,
  composeLetterText,
  composeMachineText,
  composeNotes,
  countWords,
  newDraftId,
  pageMetas,
  pagesWithoutText,
  summariseReads,
  useLetterCards,
  wasTranscribed,
} from './writing-letter-cards';
import LetterPages, { ReadNotices, type ReadOptions } from './writing-letter-pages';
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

/** "Page 2", "Pages 2 and 3", "Pages 1, 2 and 4". */
function pageList(pages: number[]): string {
  if (pages.length === 1) return `Page ${pages[0]}`;
  return `Pages ${pages.slice(0, -1).join(', ')} and ${pages[pages.length - 1]}`;
}

/** Assess a candidate letter. Upload photos (or a PDF, Word or text file) of the letter, and optionally the case notes and writing task, or paste the text,
 *  or use a platform task's stored task and case notes. The platform reads the pages, suggests the letter type, and assesses the letter: against the case
 *  notes with the same grader, rulebook and secondary review as the website, or on language, organisation and genre alone when there are no case notes.
 *  Every paid click shows its estimated cost first and its actual cost afterwards. A page that kept no text is never left out silently: the letter cannot
 *  be assessed until it is retried, typed or removed. Nothing is saved on any candidate record and no candidate credit is used. The assessment runs in the
 *  background (several minutes), so this screen checks on it every few seconds. */
export default function WritingAssessPanel({ readiness, canEdit }: Props) {
  const [estimates, setEstimates] = useState<WrAssessEstimates | null>(null);
  // The assess list (Tunables: Professions a letter may be assessed for) is wider than the generation list; an older server sends none.
  const professions = estimates?.professions?.length ? estimates.professions : (readiness?.professions ?? []);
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
  /** What the readers returned, without any page typed here: the report's "OCR words N -> confirmed M" compares the assessed letter with this. */
  const [machineText, setMachineText] = useState<string | null>(null);
  const [sourceMeta, setSourceMeta] = useState<{ files: string[]; pages: number }>({ files: [], pages: 0 });
  const [letterReadAt, setLetterReadAt] = useState<number | null>(null);
  const [notesSnapshot, setNotesSnapshot] = useState<{ task: string; notes: string } | null>(null);
  const [notesReadAt, setNotesReadAt] = useState<number | null>(null);
  /** "I have checked the transcript against the pages": required when a reader that can misread produced any of the text. */
  const [checked, setChecked] = useState(false);
  /** Ties this draft's page reads to its assessment in the cost ledger. */
  const [draftId, setDraftId] = useState(newDraftId);
  /** A platform Writing task whose stored task and case notes are used in place of pasted ones. */
  const [task, setTask] = useState<WrAssessTask | null>(null);
  const [taskQuery, setTaskQuery] = useState('');
  const [taskHits, setTaskHits] = useState<WrAssessTask[] | null>(null);
  const [view, setView] = useState<WrAssessView | null>(null);
  const [recent, setRecent] = useState<WrAssessRow[]>([]);
  const [busy, setBusy] = useState<string | null>(null);
  const [message, setMessage] = useState<Message>(null);

  const letter = useLetterCards('letter', limits, draftId);
  const notes = useLetterCards('notes', limits, draftId);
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

  const reloadEstimates = useCallback(async () => {
    try {
      setEstimates(await aiccWritingApi.assessEstimates());
    } catch {
      // Without the estimates no figure is shown; the server still applies its own spend checks and asks before a costly run.
    }
  }, []);

  useEffect(() => {
    void reloadRecent();
    void reloadEstimates();
  }, [reloadRecent, reloadEstimates]);

  // The pages being gone means the text no longer came from them: a later pasted letter must not carry the old OCR text as its source.
  const letterPageCount = letter.cards.length;
  const notesPageCount = notes.cards.length;
  useEffect(() => {
    if (letterPageCount > 0) return;
    setOcrSnapshot(null);
    setMachineText(null);
    setSourceMeta({ files: [], pages: 0 });
    setLetterReadAt(null);
    setChecked(false);
  }, [letterPageCount]);
  useEffect(() => {
    if (notesPageCount > 0) return;
    setNotesSnapshot(null);
    setNotesReadAt(null);
  }, [notesPageCount]);
  // No pages left is the start of a new draft: its page reads must not be counted with an earlier letter's.
  useEffect(() => {
    if (letterPageCount === 0 && notesPageCount === 0) setDraftId(newDraftId());
  }, [letterPageCount, notesPageCount]);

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
          if (v.status !== 'queued' && v.status !== 'running') {
            void reloadRecent();
            // A finished run is new history for the next estimate.
            void reloadEstimates();
          }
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
  }, [activeId, reloadRecent, reloadEstimates]);

  // A "no text could be read" or "queued" notice describes the pages that were just read or sent; once the pages are removed or replaced it is stale.
  useEffect(() => {
    setMessage((m) => (m && (m.text.startsWith('No text could be read') || m.text.startsWith('Queued.')) ? null : m));
  }, [letter.changes, notes.changes]);

  function reportProblems(problems: string[]) {
    if (problems.length > 0) setMessage({ tone: 'error', text: problems.join(' ') });
  }

  async function readLetter(opts: ReadOptions = {}) {
    setMessage(null);
    if (letterText.trim() && letterText !== ocrSnapshot && !window.confirm('Reading replaces the text in the Letter text box, including anything you typed or corrected. Continue?')) return;
    const readAt = letter.changeCount();
    const cards = await letter.read(opts);
    const text = composeLetterText(cards);
    if (!text) {
      setMessage({ tone: 'error', text: 'No text could be read from the pages. Each page above says why: retry it, try the second reader when it is offered, or type the page.' });
      return;
    }

    const summary = summariseReads(cards);
    const missing = pagesWithoutText(cards);
    setLetterText(text);
    setOcrSnapshot(text);
    setMachineText(composeMachineText(cards));
    setSourceMeta({ files: summary.files, pages: summary.pages });
    setLetterReadAt(readAt);
    setChecked(false);
    setMessage(
      missing.length > 0
        ? {
            tone: 'error',
            text: `${pageList(missing)} of the letter ${missing.length === 1 ? 'has' : 'have'} no text, so the text below is incomplete and cannot be assessed yet. Each page above says why: retry it, try the second reader when it is offered, type the page, or remove it.`,
          }
        : {
            tone: 'ok',
            text: `The letter text was built from the pages: ${countWords(text)} words. Check it against the pages (the eye button shows a page beside its text) and correct any misread word before you assess it.`,
          },
    );
  }

  async function readNotes(opts: ReadOptions = {}) {
    setMessage(null);
    const edited = (taskText.trim() || caseNotes.trim()) && (!notesSnapshot || taskText !== notesSnapshot.task || caseNotes !== notesSnapshot.notes);
    if (edited && !window.confirm('Reading replaces the writing task and case notes in the boxes below, including anything you typed or corrected. Continue?')) return;
    const readAt = notes.changeCount();
    const cards = await notes.read(opts);
    const composed = composeNotes(cards);
    if (!composed.notes && !composed.taskText) {
      setMessage({ tone: 'error', text: 'No text could be read from the case notes. Each page above says why: retry it, try the second reader when it is offered, or type the page.' });
      return;
    }

    const nextTask = composed.taskText || taskText;
    const nextNotes = composed.notes || caseNotes;
    const missing = pagesWithoutText(cards);
    setTaskText(nextTask);
    setCaseNotes(nextNotes);
    setNotesSnapshot({ task: nextTask, notes: nextNotes });
    setNotesReadAt(readAt);
    const lines = composed.notes ? composed.notes.split('\n').length : 0;
    setMessage(
      missing.length > 0
        ? {
            tone: 'error',
            text: `${pageList(missing)} of the case notes ${missing.length === 1 ? 'has' : 'have'} no text, so the case notes below are incomplete: a letter assessed against them would be marked for facts that are on the missing page. Retry the page, type it, or remove it.`,
          }
        : {
            tone: 'ok',
            text: `Case notes read: ${composed.taskText ? 'the writing task and ' : ''}${lines} note line${lines === 1 ? '' : 's'} were put in the boxes below. Check both against the original before you assess.`,
          },
    );
  }

  async function findTasks() {
    const query = taskQuery.trim();
    if (!query) return;
    setBusy('tasks');
    setMessage(null);
    try {
      setTaskHits((await aiccWritingApi.assessTaskSearch(query)).items);
    } catch (e) {
      setMessage({ tone: 'error', text: errorText(e) });
    } finally {
      setBusy(null);
    }
  }

  // The text came from the pages only while those pages are still on screen: pasted or typed text never carries an old OCR text or old page records.
  const fromPages = letter.cards.length > 0 && ocrSnapshot !== null;
  const transcribed = fromPages && wasTranscribed(letter.cards);

  async function start() {
    setBusy('start');
    setMessage(null);
    try {
      // The OCR text is what the readers returned only: a page typed here counts as a correction, like any word changed in the box.
      const ocrText = machineText ?? ocrSnapshot;
      const edited = fromPages && letterText !== ocrText;
      const source: WrAssessSource | null = fromPages ? { files: sourceMeta.files, pages: sourceMeta.pages, ocrText, ocrEdited: edited } : null;
      const row = await withSpendConfirmation((confirmSpend) =>
        aiccWritingApi.assessStart({
          profession,
          letterType,
          // A linked platform task supplies the task and the case notes on the server, so nothing typed here is sent for them.
          taskText: task ? '' : taskText,
          caseNotes: task ? '' : caseNotes,
          letterText,
          todayDate: todayDate || null,
          label: label || null,
          source,
          transcribed,
          transcriptConfirmed: transcribed && checked,
          pageReads: fromPages ? pageMetas(letter.cards, letterText, edited) : null,
          draftId,
          linkedTaskId: task?.id ?? null,
          linkedTaskTitle: task?.title ?? null,
          linkedTaskCode: task?.code ?? null,
          confirmSpend,
        }),
      );
      if (!row) {
        setMessage({ tone: 'info', text: 'Nothing was started and nothing was charged.' });
        return;
      }

      // The page reads so far belong to this run (its cost line and page records). Assessing the same pages again starts a new draft, so their cost is
      // never shown on two runs; pages read from now on are counted with the next run.
      setDraftId(newDraftId());
      letter.settleCosts();
      notes.settleCosts();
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
  const full = task !== null || hasNotes;
  const letterWords = countWords(letterText);
  const reading = letter.reading || notes.reading || letter.preparing || notes.preparing;
  const letterStale = letterReadAt !== null && letter.changes !== letterReadAt;
  const notesStale = notesReadAt !== null && notes.changes !== notesReadAt;
  const readEstimateUsd = estimates?.readPage.usd ?? null;
  const assessEstimate = estimates ? (full ? estimates.full : estimates.letterOnly) : null;
  const minWords = estimates?.minWords ?? 0;

  // Everything that stops the assessment, in plain words. A page without text is named: it is never left out of an assessment silently.
  const letterMissing = pagesWithoutText(letter.cards);
  const notesMissing = task ? [] : pagesWithoutText(notes.cards);
  const blockers: string[] = [];
  if (letterMissing.length > 0) {
    blockers.push(`${pageList(letterMissing)} of the letter ${letterMissing.length === 1 ? 'has' : 'have'} no text. Retry the page, type it, or remove it: a page is never left out of an assessment silently.`);
  } else if (letterStale) {
    blockers.push('The letter pages were changed after the text was built. Press "Read the letter" to rebuild it (pages that have text are not read again), or remove the pages if you typed the letter yourself.');
  }
  if (notesMissing.length > 0) {
    blockers.push(`${pageList(notesMissing)} of the case notes ${notesMissing.length === 1 ? 'has' : 'have'} no text. Retry the page, type it, or remove it.`);
  }
  if (letterWords > 0 && letterWords < minWords) {
    blockers.push(`The letter has ${letterWords} word${letterWords === 1 ? '' : 's'}. Letters under ${minWords} words are not assessed (a setting): check the page reads or type the letter.`);
  }
  if (transcribed && !checked) blockers.push('Tick "I have checked the transcript against the pages" above.');
  const ready = canEdit && letterText.trim().length > 0 && !reading && blockers.length === 0;

  return (
    <div className="space-y-4">
      <SetupChecklist factory="assess" />

      <Card>
        <CardHeader>
          <CardTitle>Assess a candidate letter</CardTitle>
          <CardDescription>
            Upload the handwritten or typed letter (several photos at once are fine), with the case notes and writing task if you have them, or paste the text. Nothing is saved on any candidate record and no
            candidate credit is used. Each assessment is a real grading call: its estimated cost is shown before you start it and its actual cost afterwards.
          </CardDescription>
        </CardHeader>
        <CardContent className="space-y-4">
          {message ? <Notice tone={message.tone}>{message.text}</Notice> : null}

          <LetterPages
            heading="Candidate letter"
            hint="Photos (JPG, PNG, HEIC, WEBP), a PDF, a Word file or a text file. Printed answer-booklet text is removed before anything is assessed; a typed letter is kept as typed text."
            uploadLabel="Upload Candidate Letter"
            readLabel="Read the letter"
            state={letter}
            formats={limits.formats}
            disabled={!canEdit}
            stale={letterStale}
            readEstimateUsd={readEstimateUsd}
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
          {transcribed ? (
            <label className="flex items-start gap-2 text-sm text-admin-fg-default">
              <input type="checkbox" className="mt-0.5 h-4 w-4" checked={checked} onChange={(e) => setChecked(e.target.checked)} disabled={!canEdit} />
              <span>
                I have checked the transcript against the pages.
                <span className="block text-xs text-admin-fg-muted">
                  Required: this text was read from a page, and a misread word would be marked as the candidate&apos;s mistake. A word still marked [?] is reported as &quot;verify against the handwriting&quot;.
                </span>
              </span>
            </label>
          ) : null}

          <section aria-label="Use a platform task" className="space-y-2 rounded-admin-lg border border-admin-border p-3">
            <div>
              <h3 className="text-sm font-semibold text-admin-fg-default">Use a platform task (optional)</h3>
              <p className="text-xs text-admin-fg-muted">
                Assess the letter against a Writing task that is already on the platform: its stored writing task and case notes are loaded on the server. The task&apos;s Model Answer is never loaded or shown
                to the grader.
              </p>
            </div>
            {task ? (
              <>
                <Notice tone="info">
                  <strong>{task.title || 'Untitled task'}</strong>
                  {task.code ? ` (${task.code})` : ''} - {task.profession}, {task.letterType}, {task.status}. A full assessment will use this task&apos;s stored writing task and case notes, and its profession and
                  letter type. Anything typed or uploaded for the case notes is not used.
                </Notice>
                <Button size="sm" variant="outline" disabled={busy !== null} onClick={() => setTask(null)}>
                  Stop using this task
                </Button>
              </>
            ) : (
              <>
                <div className="flex flex-col gap-2 sm:flex-row sm:items-center">
                  <input
                    className={fieldClass}
                    value={taskQuery}
                    maxLength={120}
                    aria-label="Task id, task code or part of the title"
                    placeholder="Task id, task code or part of the title"
                    onChange={(e) => setTaskQuery(e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter') void findTasks();
                    }}
                  />
                  <Button size="sm" variant="outline" disabled={!canEdit || !taskQuery.trim() || busy !== null} loading={busy === 'tasks'} onClick={() => void findTasks()}>
                    Find the task
                  </Button>
                </div>
                {taskHits === null ? null : taskHits.length === 0 ? (
                  <p className="text-xs text-admin-fg-muted">No Writing task matches. Try the task code or fewer words of the title.</p>
                ) : (
                  <ul className="space-y-1 text-sm">
                    {taskHits.map((t) => (
                      <li key={t.id} className="flex flex-wrap items-center gap-2 rounded-admin-lg border border-admin-border/60 px-2 py-1">
                        <span className="min-w-0 flex-1">
                          <span className="font-medium text-admin-fg-default">{t.title || 'Untitled task'}</span>
                          <span className="block text-xs text-admin-fg-muted">
                            {t.code ? `${t.code} - ` : ''}
                            {t.profession}, {t.letterType}, {t.status}
                          </span>
                        </span>
                        <Button
                          size="sm"
                          variant="ghost"
                          disabled={busy !== null}
                          onClick={() => {
                            setTask(t);
                            setTaskHits(null);
                          }}
                        >
                          Use this task
                        </Button>
                      </li>
                    ))}
                    {taskHits.length >= 10 ? <li className="text-xs text-admin-fg-muted">Only the first 10 matches are listed. Type more of the title or the task code.</li> : null}
                  </ul>
                )}
              </>
            )}
          </section>

          {task ? null : (
            <>
              <LetterPages
                heading="Case notes and writing task (optional)"
                hint="Upload the case-notes page(s) (photo, PDF, Word or text) or type them below. Without case notes the letter is assessed on language, organisation and genre only."
                uploadLabel="Upload Case Notes / Writing Task (optional)"
                readLabel="Read the case notes"
                state={notes}
                formats={limits.formats}
                disabled={!canEdit}
                stale={notesStale}
                readEstimateUsd={readEstimateUsd}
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
            </>
          )}

          <div className="grid gap-3 md:grid-cols-4">
            <Field label="Profession" hint={task ? 'Taken from the platform task.' : undefined}>
              <select className={fieldClass} value={profession} disabled={task !== null} onChange={(e) => setProfession(e.target.value)}>
                <option value="auto">Auto-detect</option>
                {professions.map((p) => (
                  <option key={p} value={p}>
                    {p}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Letter type" hint={task ? 'Taken from the platform task.' : undefined}>
              <select className={fieldClass} value={letterType} disabled={task !== null} onChange={(e) => setLetterType(e.target.value)}>
                <option value="auto">Auto-detect (recommended)</option>
                {letterTypes.map((t) => (
                  <option key={t.code} value={t.code}>
                    {t.label}
                  </option>
                ))}
              </select>
            </Field>
            <Field label="Today's date in the task (optional)" hint={task ? 'The date stored with the platform task is used when it has one.' : 'For example 12 May 2026.'}>
              <input className={fieldClass} value={todayDate} onChange={(e) => setTodayDate(e.target.value)} />
            </Field>
            <Field label="Name for this test (optional)" hint="Only to find it again.">
              <input className={fieldClass} value={label} onChange={(e) => setLabel(e.target.value)} maxLength={120} />
            </Field>
          </div>
          {task ? null : (
            <DetectionSuggestion
              detection={detect.detection}
              loading={detect.loading}
              error={detect.error}
              letterType={letterType}
              profession={profession}
              onUseLetterType={setLetterType}
              onUseProfession={setProfession}
            />
          )}

          {full ? (
            <Notice tone="info">
              <strong>Full assessment:</strong> the same Writing grader, rulebook and secondary review as the website, against {task ? 'the stored case notes of the platform task' : 'these case notes'}.
              {task || hasTask ? '' : ' The writing task is empty: a full assessment needs it, so add the task above or the assessment will be refused.'}
            </Notice>
          ) : (
            <Notice tone="info">
              <strong>Letter-only assessment:</strong> the letter is judged on language, organisation and genre, and on any purpose it shows. Content and the match to the task need the case notes, so they are
              marked not assessed, and no overall /500 score is given.
            </Notice>
          )}

          <div className="space-y-2">
            <div className="flex flex-col gap-2 sm:flex-row sm:items-center">
              <Button className="h-auto min-h-11 w-full whitespace-normal py-2 sm:w-auto" disabled={!ready || busy !== null || Boolean(activeId)} loading={busy === 'start'} onClick={() => void start()}>
                {full ? 'Assess this letter' : 'Assess this letter (letter only)'}
                {assessEstimate ? ` - about ${usd(assessEstimate.usd)}` : ''}
              </Button>
              {!canEdit ? <span className="text-sm text-admin-fg-muted">Assessing needs the Content Editor role.</span> : null}
            </div>
            {assessEstimate && estimates ? (
              <p className="text-xs text-admin-fg-muted">
                Estimated cost of this {full ? 'full' : 'letter-only'} assessment: about {usd(assessEstimate.usd)} ({assessEstimate.basis}).
                {assessEstimate.usd > estimates.confirmAboveUsd ? ' You will be asked to confirm before it starts.' : ''} The actual cost is shown with the result and printed in the report.
              </p>
            ) : (
              <p className="text-xs text-admin-fg-muted">The cost estimate could not be loaded. An assessment is a paid model call; its actual cost is shown with the result.</p>
            )}
            {canEdit && blockers.length > 0 && (letterText.trim().length > 0 || letter.cards.length > 0) ? (
              <ul className="list-disc space-y-0.5 pl-5 text-sm text-red-700 dark:text-red-300" aria-label="Why the letter cannot be assessed yet">
                {blockers.map((b) => (
                  <li key={b}>{b}</li>
                ))}
              </ul>
            ) : null}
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
