'use client';

/**
 * Mock Examination Centre assessment workspace, shared by the mentor console (apiBase '/v1/expert/mock-exams') and the
 * admin hub (apiBase '/v1/admin/mock-exams'). Mirrors MockExamService.Assessments.cs: criteria within their maxima, a
 * Writing scaled score entered by the assessor (0-500, steps of 10), a Speaking scaled score derived by the server,
 * written feedback of at least 20 characters and, for Writing, a voice note. Read-only once published.
 */
import { useCallback, useEffect, useRef, useState, type ChangeEvent, type ReactNode } from 'react';
import Link from 'next/link';
import { ArrowLeft, CheckCircle2, Circle, Download, Mic, Save, Send, Square, Trash2, Upload } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Badge, type BadgeProps } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { Input, Select, Textarea } from '@/components/ui/form-controls';
import { MarkdownContent } from '@/components/ui/markdown-content';
import { Modal } from '@/components/ui/modal';
import { Skeleton } from '@/components/ui/skeleton';
import { isApiError } from '@/lib/api/client';
import {
  fetchMockExamAssessment,
  fetchMockExamAssessmentFile,
  publishMockExamAssessment,
  removeMockExamAssessmentFile,
  saveMockExamAssessmentDraft,
  uploadMockExamAssessmentFile,
  type MockExamAssessmentDetail,
  type MockExamAssessmentDraft,
  type MockExamAssessmentState,
  type MockExamFileKind,
  type MockExamSpeakingCard,
} from '@/lib/api/mock-exams-expert';
import { oetGradeFromScaled } from '@/lib/scoring';

const MAX_VOICE_BYTES = 40 * 1024 * 1024;
const MAX_DOCUMENT_BYTES = 20 * 1024 * 1024;
const DOCUMENT_ACCEPT = '.pdf,.docx,application/pdf,application/vnd.openxmlformats-officedocument.wordprocessingml.document';

const STATE_LABELS: Record<MockExamAssessmentState, string> = { pending: 'Not started', draft: 'Draft', published: 'Published', cancelled: 'Cancelled' };
const STATE_VARIANTS: Record<MockExamAssessmentState, BadgeProps['variant']> = { pending: 'warning', draft: 'info', published: 'success', cancelled: 'muted' };
const ROUTE_LABELS: Record<string, string> = {
  personal: 'Personal assessment (Dr Ahmed Hesham)',
  standard: 'Standard',
  mentor: 'Real Speaking Mentor',
  virtual: 'Virtual',
};

function errorText(error: unknown, fallback: string) {
  if (isApiError(error)) return error.userMessage || fallback;
  return error instanceof Error && error.message ? error.message : fallback;
}

function formatDateTime(iso: string | null | undefined) {
  if (!iso) return '';
  return new Date(iso).toLocaleString('en-GB', { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' });
}

function formatSeconds(total: number) {
  const s = Math.max(0, Math.round(total));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`;
}

function formatMinutes(minutes: number) {
  return minutes < 60 ? `${minutes} min` : `${Math.floor(minutes / 60)} h ${minutes % 60} min`;
}

function audioExtension(type: string) {
  return type.includes('mp4') ? 'm4a' : type.includes('ogg') ? 'ogg' : 'webm';
}

/** Length of an uploaded audio file, when the browser can read it; the server stores it for the candidate's player. */
function audioDuration(file: Blob): Promise<number | undefined> {
  return new Promise((resolve) => {
    const url = URL.createObjectURL(file);
    const audio = new Audio();
    let settled = false;
    const done = (value?: number) => {
      if (settled) return;
      settled = true;
      URL.revokeObjectURL(url);
      resolve(value);
    };
    audio.onloadedmetadata = () => done(Number.isFinite(audio.duration) ? audio.duration : undefined);
    audio.onerror = () => done(undefined);
    setTimeout(() => done(undefined), 5000);
    audio.src = url;
  });
}

function Fact({ label, value }: { label: string; value: ReactNode }) {
  if (value === null || value === undefined || value === '') return null;
  return (
    <div>
      <dt className="text-xs font-semibold text-muted">{label}</dt>
      <dd className="mt-0.5 whitespace-pre-wrap text-navy">{value}</dd>
    </div>
  );
}

/** The two Speaking role-play cards, including the role-player card when the API sends it. */
export function MockExamSpeakingCards({ cards }: { cards: MockExamSpeakingCard[] }) {
  if (cards.length === 0) return <p className="text-sm text-muted">No role-play cards are attached to this Mock.</p>;
  return (
    <div className="space-y-4">
      {cards.map((card) => (
        <Card key={card.number} padding="none" className="space-y-3 p-5">
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant="info">Card {card.number}</Badge>
            <h3 className="text-sm font-bold text-navy">{card.title}</h3>
          </div>
          <dl className="grid gap-3 text-sm sm:grid-cols-2">
            <Fact label="Setting" value={card.setting} />
            <Fact label="Candidate" value={card.candidateRole} />
            <Fact label="Role-player" value={card.interlocutorRole} />
            <Fact label="Patient" value={[card.patientName, card.patientAge].filter(Boolean).join(', ')} />
            <Fact label="Timing" value={`${Math.round(card.prepSeconds / 60)} min preparation, ${Math.round(card.rolePlaySeconds / 60)} min role-play`} />
          </dl>
          {card.background ? <p className="whitespace-pre-wrap text-sm text-navy">{card.background}</p> : null}
          {card.tasks.length > 0 ? (
            <ul className="list-disc space-y-1 pl-5 text-sm text-navy">
              {card.tasks.map((task, index) => <li key={index} className="whitespace-pre-wrap">{task}</li>)}
            </ul>
          ) : null}
          {card.rolePlayer ? (
            <div className="space-y-2 rounded-xl border border-warning/30 bg-warning/5 p-4">
              <p className="text-xs font-bold uppercase tracking-wide text-warning-strong">Role-player card (not shown to the candidate)</p>
              {card.rolePlayer.background ? <p className="whitespace-pre-wrap text-sm text-navy">{card.rolePlayer.background}</p> : null}
              {card.rolePlayer.tasks.length > 0 ? (
                <ul className="list-disc space-y-1 pl-5 text-sm text-navy">
                  {card.rolePlayer.tasks.map((task, index) => <li key={index} className="whitespace-pre-wrap">{task}</li>)}
                </ul>
              ) : null}
              {card.rolePlayer.opening ? (
                <p className="text-sm text-navy"><span className="font-semibold">Opening line: </span>{card.rolePlayer.opening}</p>
              ) : null}
            </div>
          ) : null}
        </Card>
      ))}
    </div>
  );
}

export function MockExamAssessmentWorkspace({ apiBase, assessmentId, backHref }: { apiBase: string; assessmentId: string; backHref: string }) {
  const [detail, setDetail] = useState<MockExamAssessmentDetail | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState<null | 'save' | 'publish' | MockExamFileKind>(null);
  const [confirmPublish, setConfirmPublish] = useState(false);
  const [criteria, setCriteria] = useState<Record<string, number | null>>({});
  const [scaled, setScaled] = useState('');
  const [feedback, setFeedback] = useState('');
  const [now, setNow] = useState(() => Date.now());

  // Voice note: the saved file (played through an object URL) and an in-browser recording not yet uploaded.
  const [voiceUrl, setVoiceUrl] = useState<string | null>(null);
  const [voiceVersion, setVoiceVersion] = useState(0);
  const [recording, setRecording] = useState(false);
  const [elapsed, setElapsed] = useState(0);
  const [recorded, setRecorded] = useState<{ blob: Blob; url: string; seconds: number } | null>(null);
  const recorderRef = useRef<MediaRecorder | null>(null);
  const streamRef = useRef<MediaStream | null>(null);
  const chunksRef = useRef<Blob[]>([]);
  const startedRef = useRef(0);
  const voiceInputRef = useRef<HTMLInputElement>(null);
  const documentInputRef = useRef<HTMLInputElement>(null);

  // resetForm: false keeps unsaved criteria/score/feedback when only a file changed.
  const applyDetail = useCallback((next: MockExamAssessmentDetail, resetForm: boolean) => {
    setDetail(next);
    if (!resetForm) return;
    setCriteria(Object.fromEntries(next.criteriaDefinitions.map((c) => [c.key, next.criteria[c.key] ?? null])));
    setScaled(!next.scaledIsDerived && next.scaledScore != null ? String(next.scaledScore) : '');
    setFeedback(next.writtenFeedback ?? '');
  }, []);

  const load = useCallback(async () => {
    setLoadError(null);
    try {
      applyDetail(await fetchMockExamAssessment(apiBase, assessmentId), true);
    } catch (err) {
      setLoadError(errorText(err, 'Could not load this assessment.'));
    }
  }, [apiBase, assessmentId, applyDetail]);

  useEffect(() => {
    void load();
  }, [load]);

  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 30_000);
    return () => clearInterval(timer);
  }, []);

  const hasVoice = detail?.hasVoice ?? false;
  useEffect(() => {
    if (!hasVoice) {
      setVoiceUrl(null);
      return;
    }
    let cancelled = false;
    let url: string | null = null;
    fetchMockExamAssessmentFile(apiBase, assessmentId, 'voice')
      .then((blob) => {
        if (cancelled) return;
        url = URL.createObjectURL(blob);
        setVoiceUrl(url);
      })
      .catch(() => {
        if (!cancelled) setVoiceUrl(null);
      });
    return () => {
      cancelled = true;
      if (url) URL.revokeObjectURL(url);
    };
  }, [apiBase, assessmentId, hasVoice, voiceVersion]);

  // Revoke the preview URL of a replaced or discarded recording.
  useEffect(() => () => {
    if (recorded) URL.revokeObjectURL(recorded.url);
  }, [recorded]);

  useEffect(() => {
    if (!recording) return;
    const timer = setInterval(() => setElapsed((Date.now() - startedRef.current) / 1000), 500);
    return () => clearInterval(timer);
  }, [recording]);

  // Never leave the microphone on after leaving the page.
  useEffect(() => () => {
    const recorder = recorderRef.current;
    if (recorder && recorder.state === 'recording') recorder.stop();
    streamRef.current?.getTracks().forEach((track) => track.stop());
  }, []);

  if (!detail) {
    return loadError ? (
      <div className="space-y-4">
        <Link href={backHref} className="inline-flex items-center gap-1 text-sm font-semibold text-primary hover:underline">
          <ArrowLeft className="h-4 w-4" aria-hidden="true" /> Back
        </Link>
        <InlineAlert variant="error">
          {loadError}
          <button type="button" onClick={() => void load()} className="ml-2 text-sm underline">Try again</button>
        </InlineAlert>
      </div>
    ) : (
      <div className="space-y-4">
        <Skeleton className="h-28 rounded-xl" />
        <Skeleton className="h-96 rounded-xl" />
      </div>
    );
  }

  const isWriting = detail.component === 'writing';
  const readOnly = detail.state === 'published' || detail.state === 'cancelled';
  const scaledValue = scaled.trim() === '' ? null : Number(scaled);
  const scaledInvalid = scaledValue !== null && !(Number.isInteger(scaledValue) && scaledValue >= 0 && scaledValue <= 500 && scaledValue % 10 === 0);
  const rawTotal = detail.criteriaDefinitions.reduce((sum, c) => sum + (criteria[c.key] ?? 0), 0);
  const rawMax = detail.criteriaDefinitions.reduce((sum, c) => sum + c.max, 0);
  const dueMs = Date.parse(detail.dueAt);
  const minutesToDue = Math.round((dueMs - now) / 60_000);
  const overdue = !readOnly && (detail.overdue || now > dueMs);

  const checks = [
    { ok: detail.criteriaDefinitions.every((c) => criteria[c.key] != null), label: 'Every criterion is scored' },
    ...(isWriting ? [{ ok: scaledValue !== null && !scaledInvalid, label: 'Scaled score entered (0-500, in steps of 10)' }] : []),
    { ok: feedback.trim().length >= 20, label: 'Written feedback of at least 20 characters' },
    ...(detail.voiceRequired ? [{ ok: detail.hasVoice, label: 'Voice feedback uploaded' }] : []),
  ];
  const canPublish = checks.every((c) => c.ok);

  function draftPayload(): MockExamAssessmentDraft {
    const clean: Record<string, number> = {};
    for (const [key, value] of Object.entries(criteria)) if (value != null) clean[key] = value;
    return { criteria: clean, scaledScore: isWriting ? scaledValue : null, writtenFeedback: feedback };
  }

  async function saveDraft() {
    setBusy('save');
    setError(null);
    setNotice(null);
    try {
      applyDetail(await saveMockExamAssessmentDraft(apiBase, assessmentId, draftPayload()), true);
      setNotice('Draft saved.');
    } catch (err) {
      setError(errorText(err, 'Could not save the draft.'));
    } finally {
      setBusy(null);
    }
  }

  async function publish() {
    setBusy('publish');
    setError(null);
    setNotice(null);
    try {
      // The server publishes the stored draft, so the form is saved first.
      applyDetail(await saveMockExamAssessmentDraft(apiBase, assessmentId, draftPayload()), false);
      applyDetail(await publishMockExamAssessment(apiBase, assessmentId), true);
      setNotice('Assessment published.');
    } catch (err) {
      setError(errorText(err, 'Could not publish the assessment.'));
    } finally {
      setConfirmPublish(false);
      setBusy(null);
    }
  }

  async function upload(kind: MockExamFileKind, file: Blob, fileName: string, seconds?: number) {
    setBusy(kind);
    setError(null);
    setNotice(null);
    try {
      applyDetail(await uploadMockExamAssessmentFile(apiBase, assessmentId, kind, file, fileName, seconds), false);
      if (kind === 'voice') {
        setRecorded(null);
        setVoiceVersion((v) => v + 1);
      }
      setNotice(kind === 'voice' ? 'Voice feedback uploaded.' : 'Feedback document uploaded.');
    } catch (err) {
      setError(errorText(err, 'The upload failed. Please try again.'));
    } finally {
      setBusy(null);
    }
  }

  async function removeFile(kind: MockExamFileKind) {
    if (!window.confirm(kind === 'voice' ? 'Remove the voice feedback?' : 'Remove the feedback document?')) return;
    setBusy(kind);
    setError(null);
    setNotice(null);
    try {
      applyDetail(await removeMockExamAssessmentFile(apiBase, assessmentId, kind), false);
    } catch (err) {
      setError(errorText(err, 'Could not remove the file.'));
    } finally {
      setBusy(null);
    }
  }

  async function onVoiceFile(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;
    if (file.size > MAX_VOICE_BYTES) {
      setError('The recording must be smaller than 40 MB.');
      return;
    }
    await upload('voice', file, file.name, await audioDuration(file));
  }

  async function onDocumentFile(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;
    if (file.size > MAX_DOCUMENT_BYTES) {
      setError('The document must be smaller than 20 MB.');
      return;
    }
    await upload('document', file, file.name);
  }

  async function downloadDocument() {
    if (!detail) return;
    try {
      const blob = await fetchMockExamAssessmentFile(apiBase, assessmentId, 'document');
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = url;
      anchor.download = `feedback-${detail.reference}.${blob.type.includes('pdf') ? 'pdf' : 'docx'}`;
      anchor.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch (err) {
      setError(errorText(err, 'Could not download the document.'));
    }
  }

  async function startRecording() {
    setError(null);
    if (typeof MediaRecorder === 'undefined' || !navigator.mediaDevices?.getUserMedia) {
      setError('This browser cannot record audio. Upload an audio file instead.');
      return;
    }
    try {
      const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
      const mimeType = ['audio/webm', 'audio/mp4', 'audio/ogg'].find((type) => MediaRecorder.isTypeSupported(type));
      const recorder = new MediaRecorder(stream, mimeType ? { mimeType } : undefined);
      chunksRef.current = [];
      recorder.ondataavailable = (event) => {
        if (event.data.size > 0) chunksRef.current.push(event.data);
      };
      recorder.onstop = () => {
        stream.getTracks().forEach((track) => track.stop());
        const blob = new Blob(chunksRef.current, { type: recorder.mimeType || mimeType || 'audio/webm' });
        // MediaRecorder files often carry no duration header, so the clock is the length.
        const seconds = Math.max(1, Math.round((Date.now() - startedRef.current) / 1000));
        setRecorded({ blob, url: URL.createObjectURL(blob), seconds });
        setRecording(false);
      };
      streamRef.current = stream;
      recorderRef.current = recorder;
      startedRef.current = Date.now();
      setElapsed(0);
      recorder.start(1000);
      setRecording(true);
    } catch {
      setError('The microphone could not be opened. Allow microphone access, or upload an audio file instead.');
    }
  }

  function stopRecording() {
    const recorder = recorderRef.current;
    if (recorder && recorder.state === 'recording') recorder.stop();
  }

  const writing = detail.writing;
  const speaking = detail.speaking;
  const locked = busy !== null || recording;

  return (
    <div className="space-y-6">
      <Link href={backHref} className="inline-flex items-center gap-1 text-sm font-semibold text-primary hover:underline">
        <ArrowLeft className="h-4 w-4" aria-hidden="true" /> Back to the queue
      </Link>

      <Card padding="none" className="p-5">
        <div className="flex flex-wrap items-start justify-between gap-4">
          <div>
            <p className="text-xs font-bold uppercase tracking-wide text-muted">Mock Examination Centre · {detail.reference}</p>
            <h1 className="mt-1 text-xl font-bold text-navy">{isWriting ? 'Writing' : 'Speaking'} assessment</h1>
            <p className="mt-1 text-sm text-muted">
              {[detail.candidate ?? 'Candidate', detail.profession, detail.targetCountry, ROUTE_LABELS[detail.route] ?? detail.route].filter(Boolean).join(' · ')}
            </p>
          </div>
          <div className="flex flex-wrap items-center gap-2">
            <Badge variant={STATE_VARIANTS[detail.state] ?? 'muted'}>{STATE_LABELS[detail.state] ?? detail.state}</Badge>
            {overdue ? <Badge variant="danger">Overdue</Badge> : null}
          </div>
        </div>
        <dl className="mt-4 grid gap-3 text-sm sm:grid-cols-3">
          <Fact label="Submitted" value={formatDateTime(detail.submittedAt)} />
          <Fact
            label="Due"
            value={readOnly ? formatDateTime(detail.dueAt) : `${formatDateTime(detail.dueAt)} (${minutesToDue >= 0 ? `${formatMinutes(minutesToDue)} left` : `${formatMinutes(-minutesToDue)} late`})`}
          />
          <Fact label={detail.publishedAt ? 'Published' : 'Draft saved'} value={formatDateTime(detail.publishedAt ?? detail.draftSavedAt)} />
        </dl>
      </Card>

      <div className="grid gap-6 lg:grid-cols-2">
        {/* ── Material ─────────────────────────────── */}
        <div className="space-y-4">
          {isWriting && writing ? (
            <>
              <Card padding="none" className="space-y-3 p-5">
                <h2 className="text-base font-bold text-navy">Task</h2>
                <dl className="grid gap-3 text-sm sm:grid-cols-2">
                  <Fact label="Title" value={writing.title} />
                  <Fact label="Letter type" value={writing.letterType} />
                  <Fact label="Writer" value={writing.writerRole} />
                  <Fact label="Today's date" value={writing.todayDate} />
                  <Fact label="Recipient" value={writing.recipient} />
                </dl>
                {writing.taskPrompt ? <MarkdownContent markdown={writing.taskPrompt} className="text-sm" /> : null}
              </Card>
              <Card padding="none" className="space-y-3 p-5">
                <h2 className="text-base font-bold text-navy">Case notes</h2>
                {writing.caseNotes.length === 0 ? (
                  <p className="text-sm text-muted">No case notes are stored for this task.</p>
                ) : (
                  <ul className="list-disc space-y-1 pl-5 text-sm text-navy">
                    {writing.caseNotes.map((line, index) => <li key={index} className="whitespace-pre-wrap">{line}</li>)}
                  </ul>
                )}
              </Card>
              <Card padding="none" className="space-y-3 p-5">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <h2 className="text-base font-bold text-navy">Candidate letter</h2>
                  <span className="text-xs text-muted">
                    {writing.wordCount} words
                    {writing.wordGuideMin && writing.wordGuideMax ? ` (guide ${writing.wordGuideMin}-${writing.wordGuideMax})` : ''}
                    {writing.submitTrigger ? ` · ${writing.submitTrigger.replace(/_/g, ' ')}` : ''}
                  </span>
                </div>
                <div className="whitespace-pre-wrap rounded-xl border border-border bg-background-light p-4 text-sm leading-6 text-navy">
                  {writing.letter || 'No text was submitted.'}
                </div>
              </Card>
              {writing.modelAnswer ? (
                <Card padding="none" className="p-5">
                  <details>
                    <summary className="cursor-pointer text-base font-bold text-navy">Model answer</summary>
                    <div className="mt-3 whitespace-pre-wrap text-sm leading-6 text-navy">{writing.modelAnswer}</div>
                  </details>
                </Card>
              ) : null}
            </>
          ) : null}
          {isWriting && !writing ? <InlineAlert variant="warning">The Writing task for this Mock could not be loaded.</InlineAlert> : null}

          {!isWriting && speaking ? (
            <>
              <Card padding="none" className="p-5">
                <h2 className="text-base font-bold text-navy">Session</h2>
                <dl className="mt-3 grid gap-3 text-sm sm:grid-cols-2">
                  <Fact label="Appointment" value={formatDateTime(speaking.bookingStartUtc)} />
                  <Fact label="Completion confirmed" value={formatDateTime(speaking.completionConfirmedAt)} />
                  <Fact label="Candidate time zone" value={detail.candidateTimezone} />
                </dl>
              </Card>
              <MockExamSpeakingCards cards={speaking.cards} />
            </>
          ) : null}
        </div>

        {/* ── Assessment form ─────────────────────── */}
        <div className="space-y-4">
          <Card padding="none" className="space-y-4 p-5">
            <div className="flex items-center justify-between gap-2">
              <h2 className="text-base font-bold text-navy">Criteria</h2>
              <span className="text-xs text-muted">Total {rawTotal} / {rawMax}</span>
            </div>
            <div className="grid gap-3 sm:grid-cols-2">
              {detail.criteriaDefinitions.map((def) => (
                <Select
                  key={def.key}
                  id={`mec-criterion-${def.key}`}
                  label={`${def.label} (0-${def.max})`}
                  placeholder="Not scored"
                  value={criteria[def.key] == null ? '' : String(criteria[def.key])}
                  onChange={(event) => {
                    const value = event.target.value;
                    setCriteria((current) => ({ ...current, [def.key]: value === '' ? null : Number(value) }));
                  }}
                  disabled={readOnly}
                  options={Array.from({ length: def.max + 1 }, (_, score) => ({ value: String(score), label: String(score) }))}
                />
              ))}
            </div>
            {isWriting ? (
              <Input
                id="mec-scaled-score"
                label="Scaled score (0-500, in steps of 10)"
                type="number"
                inputMode="numeric"
                min={0}
                max={500}
                step={10}
                value={scaled}
                onChange={(event) => setScaled(event.target.value)}
                disabled={readOnly}
                error={scaledInvalid ? 'Enter a whole number from 0 to 500 in steps of 10.' : undefined}
                hint={scaledValue !== null && !scaledInvalid ? `Grade ${oetGradeFromScaled(scaledValue)}` : 'You enter the scaled score for Writing.'}
              />
            ) : (
              <div className="rounded-xl border border-border bg-background-light p-4 text-sm">
                <p className="font-semibold text-navy">Scaled score (calculated)</p>
                <p className="mt-1 text-muted">
                  {detail.scaledScore != null
                    ? `${detail.scaledScore} / 500${detail.grade ? ` · Grade ${detail.grade}` : ''}`
                    : 'Calculated from the criteria once every criterion is scored and the draft is saved.'}
                </p>
              </div>
            )}
          </Card>

          <Card padding="none" className="p-5">
            <Textarea
              id="mec-written-feedback"
              label="Written feedback for the candidate"
              rows={8}
              maxLength={20000}
              value={feedback}
              onChange={(event) => setFeedback(event.target.value)}
              disabled={readOnly}
              hint={`${feedback.trim().length} characters (at least 20)`}
            />
          </Card>

          <Card padding="none" className="space-y-3 p-5">
            <div className="flex items-center justify-between gap-2">
              <h2 className="text-base font-bold text-navy">Voice feedback</h2>
              <Badge variant={detail.voiceRequired ? 'warning' : 'muted'}>{detail.voiceRequired ? 'Required' : 'Optional'}</Badge>
            </div>
            {detail.hasVoice ? (
              <div className="space-y-2">
                {voiceUrl ? <audio controls src={voiceUrl} className="w-full" /> : <p className="text-xs text-muted">Loading the recording…</p>}
                {detail.voiceDurationSeconds ? <p className="text-xs text-muted">Length {formatSeconds(detail.voiceDurationSeconds)}</p> : null}
                {!readOnly ? (
                  <Button type="button" variant="outline" size="sm" onClick={() => void removeFile('voice')} disabled={locked}>
                    <Trash2 className="h-4 w-4" aria-hidden="true" /> Remove
                  </Button>
                ) : null}
              </div>
            ) : (
              <p className="text-sm text-muted">No voice feedback yet.</p>
            )}
            {!readOnly ? (
              <div className="space-y-3 border-t border-border pt-3">
                {recording ? (
                  <div className="flex flex-wrap items-center gap-3">
                    <span className="inline-flex items-center gap-2 text-sm font-semibold text-danger-strong" role="status">
                      <span className="h-2.5 w-2.5 animate-pulse rounded-full bg-danger" aria-hidden="true" /> Recording {formatSeconds(elapsed)}
                    </span>
                    <Button type="button" variant="destructive" size="sm" onClick={stopRecording}>
                      <Square className="h-4 w-4" aria-hidden="true" /> Stop
                    </Button>
                  </div>
                ) : recorded ? (
                  <div className="space-y-2">
                    <audio controls src={recorded.url} className="w-full" />
                    <div className="flex flex-wrap gap-2">
                      <Button
                        type="button"
                        size="sm"
                        loading={busy === 'voice'}
                        disabled={busy !== null}
                        onClick={() => void upload('voice', recorded.blob, `voice-feedback.${audioExtension(recorded.blob.type)}`, recorded.seconds)}
                      >
                        <Upload className="h-4 w-4" aria-hidden="true" /> {detail.hasVoice ? 'Replace with this recording' : 'Upload this recording'}
                      </Button>
                      <Button type="button" variant="outline" size="sm" onClick={() => setRecorded(null)} disabled={busy !== null}>
                        Discard
                      </Button>
                    </div>
                  </div>
                ) : (
                  <div className="flex flex-wrap gap-2">
                    <Button type="button" size="sm" onClick={() => void startRecording()} disabled={locked}>
                      <Mic className="h-4 w-4" aria-hidden="true" /> Record
                    </Button>
                    <Button type="button" variant="outline" size="sm" loading={busy === 'voice'} disabled={locked} onClick={() => voiceInputRef.current?.click()}>
                      <Upload className="h-4 w-4" aria-hidden="true" /> Upload an audio file
                    </Button>
                    <input ref={voiceInputRef} type="file" accept="audio/*" hidden onChange={(event) => void onVoiceFile(event)} />
                  </div>
                )}
              </div>
            ) : null}
          </Card>

          <Card padding="none" className="space-y-3 p-5">
            <div className="flex items-center justify-between gap-2">
              <h2 className="text-base font-bold text-navy">Feedback document</h2>
              <Badge variant="muted">Optional</Badge>
            </div>
            {detail.hasDocument ? (
              <div className="flex flex-wrap gap-2">
                <Button type="button" variant="outline" size="sm" onClick={() => void downloadDocument()}>
                  <Download className="h-4 w-4" aria-hidden="true" /> Download
                </Button>
                {!readOnly ? (
                  <Button type="button" variant="outline" size="sm" onClick={() => void removeFile('document')} disabled={locked}>
                    <Trash2 className="h-4 w-4" aria-hidden="true" /> Remove
                  </Button>
                ) : null}
              </div>
            ) : (
              <p className="text-sm text-muted">No document attached.</p>
            )}
            {!readOnly ? (
              <>
                <Button type="button" variant="outline" size="sm" loading={busy === 'document'} disabled={locked} onClick={() => documentInputRef.current?.click()}>
                  <Upload className="h-4 w-4" aria-hidden="true" /> {detail.hasDocument ? 'Replace document' : 'Upload PDF or Word document'}
                </Button>
                <input ref={documentInputRef} type="file" accept={DOCUMENT_ACCEPT} hidden onChange={(event) => void onDocumentFile(event)} />
              </>
            ) : null}
          </Card>

          {error ? (
            <InlineAlert variant="error" dismissible onDismiss={() => setError(null)}>{error}</InlineAlert>
          ) : null}
          {notice ? (
            <InlineAlert variant="success" live="polite" dismissible onDismiss={() => setNotice(null)}>{notice}</InlineAlert>
          ) : null}

          {readOnly ? (
            <InlineAlert variant={detail.state === 'published' ? 'success' : 'info'} live="polite">
              {detail.state === 'published'
                ? `Published ${formatDateTime(detail.publishedAt)}. This assessment can no longer be changed.`
                : 'This assessment was cancelled.'}
            </InlineAlert>
          ) : (
            <Card padding="none" className="space-y-3 p-5">
              <h2 className="text-base font-bold text-navy">Before you publish</h2>
              <ul className="space-y-1.5 text-sm">
                {checks.map((check) => (
                  <li key={check.label} className={`flex items-center gap-2 ${check.ok ? 'text-success-strong' : 'text-muted'}`}>
                    {check.ok ? <CheckCircle2 className="h-4 w-4" aria-hidden="true" /> : <Circle className="h-4 w-4" aria-hidden="true" />}
                    {check.label}
                  </li>
                ))}
              </ul>
              <div className="flex flex-wrap gap-2">
                <Button type="button" variant="outline" onClick={() => void saveDraft()} loading={busy === 'save'} disabled={locked || scaledInvalid}>
                  <Save className="h-4 w-4" aria-hidden="true" /> Save draft
                </Button>
                <Button type="button" onClick={() => setConfirmPublish(true)} disabled={locked || !canPublish}>
                  <Send className="h-4 w-4" aria-hidden="true" /> Publish
                </Button>
              </div>
              {recorded ? <p className="text-xs text-warning-strong">Your new recording is not uploaded yet.</p> : null}
            </Card>
          )}
        </div>
      </div>

      <Modal open={confirmPublish} onClose={() => setConfirmPublish(false)} dismissible={busy !== 'publish'} title="Publish this assessment?" size="sm">
        <p className="text-sm text-navy">
          The draft is saved and published. The {isWriting ? 'Writing' : 'Speaking'} score then counts towards the candidate&apos;s Mock result,
          and it cannot be changed afterwards.
        </p>
        <p className="mt-2 text-sm text-muted">
          Criteria total {rawTotal} / {rawMax}
          {isWriting && scaledValue !== null && !scaledInvalid ? ` · Scaled ${scaledValue} (Grade ${oetGradeFromScaled(scaledValue)})` : ''}
        </p>
        <div className="mt-5 flex justify-end gap-2">
          <Button type="button" variant="ghost" onClick={() => setConfirmPublish(false)} disabled={busy === 'publish'}>Cancel</Button>
          <Button type="button" onClick={() => void publish()} loading={busy === 'publish'}>Publish</Button>
        </div>
      </Modal>
    </div>
  );
}
