'use client';

import { OET_LR_RAW_MAX } from '@/lib/scoring';
import { Suspense, use, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import Link from 'next/link';
import { useRouter, useSearchParams } from 'next/navigation';
import {
  AlertCircle,
  ArrowLeft,
  ArrowRight,
  CheckCircle2,
  Clock,
  Flag,
  Headphones,
  Loader2,
  Lock,
  Pause,
  Play,
  Save,
  Send,
  Volume2,
} from 'lucide-react';
import { cleanListeningPrompt, cleanListeningOption } from '@/lib/listening-question-clean';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { Skeleton } from '@/components/ui/skeleton';
import { Modal } from '@/components/ui/modal';
import { cn } from '@/lib/utils';
import { ApiError } from '@/lib/api';
import { useTimer } from '@/hooks/useTimer';
import { fetchAuthorizedObjectUrl, fetchAuthorizedObjectUrlResumable } from '@/lib/api';
import { readErrorMessage } from '@/lib/read-error-message';
import { ContentLockedNotice, isContentLockedError, readContentLockedMessage } from '@/components/domain/ContentLockedNotice';
import { PartANotesDocument } from '@/components/domain/listening/PartANotesDocument';
import { BCQuestionRenderer } from '@/components/domain/listening/BCQuestionRenderer';
import { ListeningAudioTransport } from '@/components/domain/listening/player/ListeningAudioTransport';
import { TechReadinessCheck } from '@/components/domain/listening/TechReadinessCheck';
import { QuestionPaperPdfViewer, type ReadingPdfAsset } from '@/components/domain/reading-pdf-viewer';
import { completeMockSection } from '@/lib/api';
import { useUnfinishedAttemptGate } from '@/components/domain/attempts/unfinished-attempt';
import { buildTechReadinessProbe } from '@/lib/listening/tech-readiness-probe';
import { getCachedAudioUrl } from '@/lib/listening/audio-prebuffer';
import { endTechnicalHold, startTechnicalHold } from '@/lib/assessment-reliability';
import { listeningV2Api } from '@/lib/listening/v2-api';
import { submitAudioCheck } from '@/lib/listening-pathway-api';
import {
  advanceListeningSection,
  createListeningPaperAnnotation,
  deleteListeningPaperAnnotation,
  getListeningPaperAnnotations,
  getListeningSession,
  recordListeningIntegrityEvent,
  saveListeningAnswer,
  startListeningAttempt,
  submitListeningAttempt,
  type ListeningAttemptDto,
  type ListeningSessionDto,
  type ListeningSessionMode,
  type ListeningSessionQuestionDto,
} from '@/lib/listening-api';
import type { ReadingPaperAnnotationDto, ReadingPaperAnnotationKind } from '@/lib/reading-authoring-api';
import {
  enableAutoSync,
  markAttemptConflict,
  markAttemptSynced,
  queueOfflineAttempt,
  syncPendingAttempts,
  type OfflineAttempt,
} from '@/lib/mobile/offline-sync';
import { reconcileOfflineAnswer, type OfflineAnswerPayload } from '@/lib/mobile/offline-answer-reconciliation';
import { showCreditFeedback } from '@/lib/credit-feedback';
import {
  buildListeningExamSubSections,
  LISTENING_EXAM_DEFAULT_TIME_LIMIT_SECONDS,
  normalizeExamPartCode,
  type ListeningExamSubSection,
} from '@/lib/listening-exam-sections';
import { workspaceBoundaryIndex, workspaceFloorIndex } from '@/lib/listening-sections';
import { resolveBlockedSeekTarget, shouldResumeAfterBlockedPause } from '@/lib/listening/audio-integrity';
import { correctedNowMs, readServerClockOffsetMs } from '@/lib/server-clock';

type SaveState = 'idle' | 'saving' | 'saved' | 'offline-saved' | 'conflict' | 'error';
type AnswerSaveResult = 'server' | 'offline';

function isNetworkInterruption(error: unknown): boolean {
  return (error instanceof ApiError && error.status === 0)
    || (typeof navigator !== 'undefined' && !navigator.onLine);
}

// Only the strict one-way exam surface lives here. The legacy
// diagnostic/mock/practice player (app/listening/player/[id]) still serves
// every other mode. Default to "exam" so a bare deep link to this route is a
// graded one-way computer attempt. "home" (OET@Home) is kept so the
// free-practice Resume link reopens that attempt instead of offering a second
// start. Legacy paper query values fail closed to the computer exam surface
// and are never sent to the API.
function normalizeExamMode(raw: string | null): ListeningSessionMode {
  return raw === 'home' ? 'home' : 'exam';
}

/**
 * Resolve the learner-facing question-paper PDF URL for a sub-section. Mirrors
 * the Reading PDF resolution (and the backend's `questionPaperUrlByPart` keys):
 * try the exact section code (e.g. "B1"), then fall back to the parent part
 * ("B"). Part B/C are PDF-backed; Part A is note-completion (no PDF).
 */
function resolveQuestionPaperUrl(
  session: ListeningSessionDto,
  sectionCode: string,
): string | null {
  const map = session.paper.questionPaperUrlByPart;
  if (!map) return null;
  const code = sectionCode.trim().toUpperCase();
  const parent = code.length > 1 ? code.slice(0, 1) : code;
  return map[code] ?? map[parent] ?? null;
}

function listeningQuestionPartLabel(
  question: Pick<ListeningSessionQuestionDto, 'partCode' | 'number'>,
  fallback: string,
): string {
  const partCode = normalizeExamPartCode(question.partCode, question.number);
  if (partCode === 'B') return 'Part B: Workplace extracts';
  if (partCode === 'C1') return 'Part C: Extract 1';
  if (partCode === 'C2') return 'Part C: Extract 2';
  return fallback;
}

/**
 * Extract the media asset id from a `/v1/media/{id}/content` URL. Used as the
 * stable annotation key for the question paper (the learner never sees the
 * ContentPaperAsset row id; the backend validates this against the paper's
 * QuestionPaper asset `MediaAssetId`).
 */
function mediaAssetIdFromUrl(url: string | null): string | null {
  if (!url) return null;
  const match = url.match(/\/v1\/media\/([^/?#]+)\/content/);
  return match ? match[1] : null;
}

function isListeningAudioCheckError(err: unknown): boolean {
  if (typeof err !== 'object' || err === null) return false;
  const e = err as { code?: unknown; message?: unknown; detail?: { code?: unknown; message?: unknown } };
  const code = typeof e.code === 'string' ? e.code : typeof e.detail?.code === 'string' ? e.detail.code : '';
  if (code === 'listening_audio_check_required' || code === 'audio-check-required') return true;
  const msg = typeof e.message === 'string' ? e.message : typeof e.detail?.message === 'string' ? e.detail.message : '';
  return msg.includes('Pass the Listening sound check');
}

export default function ListeningPaperPlayerPage({ params }: { params: Promise<{ paperId: string }> }) {
  return (
    <Suspense fallback={<><Skeleton className="h-64" /></>}>
      <ListeningPaperPlayerContent params={params} />
    </Suspense>
  );
}

function ListeningPaperPlayerContent({ params }: { params: Promise<{ paperId: string }> }) {
  const { paperId } = use(params);
  const search = useSearchParams();
  const router = useRouter();
  const resumeAttemptId = search?.get('attemptId') ?? '';
  // One modal for every subtest: what is open, how long is left, and what to do about it.
  const {
    check: checkUnfinishedAttempt,
    handleStartError: handleUnfinishedStartError,
    dialog: unfinishedAttemptDialog,
  } = useUnfinishedAttemptGate('listening');
  const mode = normalizeExamMode(search?.get('mode'));
  // Mocks V2 — when this player is launched as a section of a mock attempt the
  // launch route carries these so submission can write the score back.
  const mockAttemptId = search?.get('mockAttemptId') ?? null;
  const mockSectionId = search?.get('mockSectionId') ?? null;
  // Mock Examination Centre: the server completes the section; no score or review is shown until the whole Mock is complete.
  const examCentreSittingId = search?.get('examCentre') === '1' ? search?.get('sittingId') ?? null : null;

  const [session, setSession] = useState<ListeningSessionDto | null>(null);
  const [attempt, setAttempt] = useState<ListeningAttemptDto | null>(null);
  const [answers, setAnswers] = useState<Record<string, string>>({});
  const [loading, setLoading] = useState(true);
  const [starting, setStarting] = useState(false);
  const [techReadiness, setTechReadiness] = useState<{ audioOk: boolean; durationMs: number } | null>(null);
  const [submitting, setSubmitting] = useState(false);
  const [advancing, setAdvancing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [contentLockedMessage, setContentLockedMessage] = useState<string | null>(null);
  const [saveState, setSaveState] = useState<SaveState>('idle');
  // One-way cursor. Only ever increments (Next or timer auto-advance).
  const [currentIndex, setCurrentIndex] = useState(0);
  // Part C only. The card a jump asked to land on once the C1→C2 transition has
  // swapped the audio. It lives here because the transition remounts the
  // sub-section panel, so panel-local state could not survive the swap.
  const [pendingQuestionId, setPendingQuestionId] = useState<string | null>(null);
  const [showExamSubmitConfirm, setShowExamSubmitConfirm] = useState(false);
  // Per-paper question-paper annotations (Part B/C highlight/strikethrough).
  const [annotations, setAnnotations] = useState<ReadingPaperAnnotationDto[]>([]);

  const saveTimers = useRef<Record<string, ReturnType<typeof setTimeout>>>({});
  const dirtyQuestionIds = useRef<Set<string>>(new Set());
  const serverAnswers = useRef<Record<string, string | null>>({});
  const answerBaseValues = useRef<Record<string, string | null>>({});
  // One serialized save chain per (attempt, question): while a request is in
  // flight, newer keystrokes collapse into the single latest pending value.
  // A slow Wi-Fi link therefore never has two saves for the same answer racing.
  const saveQueuesRef = useRef<Map<string, {
    running: boolean;
    pending?: { value: string; baseValue: string | null };
    promise?: Promise<AnswerSaveResult>;
  }>>(new Map());
  const serverClockOffsetMs = useRef(0);
  // Guards the advance pipeline so a Next-click racing the timer's onExpire
  // cannot fire two advances (and two backend section-cursor writes).
  const advanceInFlight = useRef(false);

  const syncServerClock = useCallback((serverNow: string | null | undefined) => {
    serverClockOffsetMs.current = readServerClockOffsetMs(serverNow);
  }, []);
  const correctedClockNow = useCallback(
    () => correctedNowMs(serverClockOffsetMs.current),
    [],
  );

  const logIntegrityEvent = useCallback((
    eventType: Parameters<typeof recordListeningIntegrityEvent>[1],
    details?: Record<string, unknown>,
  ) => {
    if (!attempt?.attemptId) return;
    void recordListeningIntegrityEvent(
      attempt.attemptId,
      eventType,
      details ? JSON.stringify(details) : undefined,
    ).catch(() => undefined);
  }, [attempt?.attemptId]);

  useEffect(() => {
    if (!attempt?.attemptId || typeof document === 'undefined') return;
    const logVisibility = () => logIntegrityEvent(
      document.visibilityState === 'hidden' ? 'page_hidden' : 'page_visible',
    );
    const onBlur = () => logIntegrityEvent('window_blur');
    const onFocus = () => logIntegrityEvent('window_focus');
    document.addEventListener('visibilitychange', logVisibility);
    window.addEventListener('blur', onBlur);
    window.addEventListener('focus', onFocus);
    return () => {
      document.removeEventListener('visibilitychange', logVisibility);
      window.removeEventListener('blur', onBlur);
      window.removeEventListener('focus', onFocus);
    };
  }, [attempt?.attemptId, logIntegrityEvent]);

  const subSections = useMemo<ListeningExamSubSection[]>(
    () => (session ? buildListeningExamSubSections(session) : []),
    [session],
  );
  const activeSubSection = subSections[currentIndex] ?? null;
  // Part C is two sequential audio extracts but one candidate-visible
  // question workspace. Keep the audio/sub-section cursor one-way while
  // exposing the complete Q31–Q42 set for jump and answer navigation.
  const partCQuestions = useMemo<ListeningSessionQuestionDto[]>(
    () => subSections
      .filter((section) => section.partCode === 'C1' || section.partCode === 'C2')
      .flatMap((section) => section.questions)
      .sort((a, b) => a.number - b.number),
    [subSections],
  );
  const activeQuestionNavigationQuestions = activeSubSection
    && (activeSubSection.partCode === 'C1' || activeSubSection.partCode === 'C2')
    ? partCQuestions
    : undefined;
  const isLastSection = subSections.length > 0 && currentIndex >= subSections.length - 1;
  const onePlayOnly = session?.modePolicy.onePlayOnly ?? true;
  const allSectionsAudioReady = subSections.length > 0
    && subSections.every((subSection) => Boolean(subSection.audioUrl));
  const scoredAudioUrls = useMemo(() => {
    // Keep the verify set minimal — per-section URLs are the playback source.
    // Extract URLs duplicate the section map and would double the verification
    // work for the full exam (5 sections vs 1 for a single part), which made
    // full-exam sound checks timeout while part practice succeeded.
    const urls = [
      session?.paper.audioUrl ?? null,
      ...Object.values(session?.paper.audioUrlByPart ?? {}),
      ...subSections.map((section) => section.audioUrl),
    ];
    return [...new Set(urls
      .filter((url): url is string => Boolean(url?.trim()))
      .map((url) => url.trim()))];
  }, [session?.paper.audioUrl, session?.paper.audioUrlByPart, subSections]);

  useEffect(() => () => {
    Object.values(saveTimers.current).forEach(clearTimeout);
  }, []);

  // Load the learner's question-paper annotations once per paper (independent
  // of the attempt; they carry across attempts like the Reading module).
  useEffect(() => {
    if (!paperId) return;
    let cancelled = false;
    getListeningPaperAnnotations(paperId)
      .then((rows) => { if (!cancelled) setAnnotations(rows); })
      .catch(() => { if (!cancelled) setAnnotations([]); });
    return () => { cancelled = true; };
  }, [paperId]);

  const handleCreateAnnotation = useCallback(async (a: {
    contentPaperAssetId: string;
    pageNumber: number;
    kind: ReadingPaperAnnotationKind;
    geometryJson: unknown;
  }) => {
    const created = await createListeningPaperAnnotation(paperId, a);
    setAnnotations((prev) => [...prev, created]);
  }, [paperId]);

  const handleDeleteAnnotation = useCallback(async (annotationId: string) => {
    await deleteListeningPaperAnnotation(paperId, annotationId);
    setAnnotations((prev) => prev.filter((x) => x.id !== annotationId));
  }, [paperId]);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    setContentLockedMessage(null);
    setTechReadiness(null);
    try {
      const loaded = await getListeningSession(paperId, {
        mode,
        attemptId: resumeAttemptId || undefined,
      });
      setSession(loaded);
      syncServerClock(loaded.serverNow ?? loaded.attempt?.serverNow);
      // An old link to an abandoned attempt (browser Back) offers a fresh start instead of reopening it.
      if (loaded.attempt && loaded.attempt.state !== 'abandoned') {
        const loadedSections = buildListeningExamSubSections(loaded);
        const loadedCursor = Math.max(0, loaded.attempt.sectionCursor ?? 0);
        setCurrentIndex(loadedSections.length > 0
          ? Math.min(loadedCursor, loadedSections.length - 1)
          : 0);
        setAttempt(loaded.attempt);
        const restored: Record<string, string> = {};
        for (const [questionId, value] of Object.entries(loaded.attempt.answers ?? {})) {
          if (typeof value === 'string') restored[questionId] = value;
        }
        setAnswers(restored);
        serverAnswers.current = Object.fromEntries(
          Object.entries(loaded.attempt.answers ?? {}).map(([questionId, value]) => [questionId, typeof value === 'string' ? value : null]),
        );
        answerBaseValues.current = {};
        dirtyQuestionIds.current.clear();
      }
    } catch (err) {
      if (isContentLockedError(err)) {
        setContentLockedMessage(readContentLockedMessage(err));
      } else {
        setError(readErrorMessage(err, 'Failed to load Listening paper.'));
      }
    } finally {
      setLoading(false);
    }
  }, [mode, paperId, resumeAttemptId, syncServerClock]);

  useEffect(() => {
    void load();
  }, [load]);

  // Free Listening Mock (owner 2026-09-23): no audio readiness check, no
  // sound-check call and no tech-readiness probe — Start Exam begins the real
  // exam directly. The server skips those gates for the free-sample paper.
  const isFreeSample = session?.isFreeSample === true || session?.paper.isFreeSample === true;

  const start = useCallback(async () => {
    // An attempt already open on another Listening paper: show it and let the learner act on it.
    if (!(await checkUnfinishedAttempt({ excludeKey: paperId }))) return;
    const readiness = techReadiness;
    if (!isFreeSample && !readiness?.audioOk) {
      setError('Complete the audio readiness check before starting this strict Listening attempt.');
      return;
    }
    setStarting(true);
    setError(null);
    setContentLockedMessage(null);
    try {
      // Ensure the 24h pathway sound-check gate is satisfied before creating
      // the attempt. The backend fix refreshes the timestamp on every successful
      // check, so a single retry is sufficient to recover from an expired gate.
      if (!isFreeSample) {
        try {
          await submitAudioCheck({ outcome: 'clear' });
        } catch {
          // Non-fatal — startListeningAttempt will surface the authoritative error
          // if the check truly failed. Swallow so we don't mask the start error.
        }
      }
      let started: Awaited<ReturnType<typeof startListeningAttempt>>;
      try {
        started = await startListeningAttempt(paperId, mode, { mockAttemptId, mockSectionId });
      } catch (err) {
        if (!isFreeSample && isListeningAudioCheckError(err)) {
          // Gate was expired — one more sound-check refresh then retry start.
          await submitAudioCheck({ outcome: 'clear' });
          started = await startListeningAttempt(paperId, mode, { mockAttemptId, mockSectionId });
        } else {
          throw err;
        }
      }
      showCreditFeedback(started.feedbackMessage);
      syncServerClock(started.serverNow);
      if (!isFreeSample && readiness) {
        const probe = await buildTechReadinessProbe({
          audioOk: readiness.audioOk,
          durationMs: readiness.durationMs,
        });
        await listeningV2Api.recordTechReadiness(started.attemptId, probe);
      }
      setAttempt(started);
      const restored: Record<string, string> = {};
      for (const [questionId, value] of Object.entries(started.answers ?? {})) {
        if (typeof value === 'string') restored[questionId] = value;
      }
      setAnswers(restored);
      serverAnswers.current = Object.fromEntries(
        Object.entries(started.answers ?? {}).map(([questionId, value]) => [questionId, typeof value === 'string' ? value : null]),
      );
      answerBaseValues.current = {};
      setCurrentIndex(Math.max(0, started.sectionCursor ?? 0));
      dirtyQuestionIds.current.clear();
      if (mockAttemptId && mockSectionId && !resumeAttemptId) {
        const next = new URLSearchParams(search?.toString());
        next.set('attemptId', started.attemptId);
        router.replace(`/listening/paper/${encodeURIComponent(paperId)}?${next.toString()}`);
      }
    } catch (err) {
      if (isContentLockedError(err)) {
        setContentLockedMessage(readContentLockedMessage(err));
      } else if (!(await handleUnfinishedStartError(err, { excludeKey: paperId }))) {
        setError(readErrorMessage(err, 'Could not start Listening attempt.'));
      }
    } finally {
      setStarting(false);
    }
  }, [checkUnfinishedAttempt, handleUnfinishedStartError, isFreeSample, mockAttemptId, mockSectionId, mode, paperId, resumeAttemptId, router, search, syncServerClock, techReadiness]);

  const persistAnswer = useCallback((
    questionId: string,
    value: string,
    baseValue = answerBaseValues.current[questionId] ?? serverAnswers.current[questionId] ?? null,
  ): Promise<AnswerSaveResult> => {
    if (!attempt) return Promise.resolve('server');
    const queueKey = `${attempt.attemptId}:${questionId}`;
    const queues = saveQueuesRef.current;
    let entry = queues.get(queueKey);
    if (!entry) {
      entry = { running: false };
      queues.set(queueKey, entry);
    }
    entry.pending = { value, baseValue };

    const saveOne = async (targetValue: string, targetBase: string | null): Promise<AnswerSaveResult> => {
      setSaveState('saving');
      try {
        await saveListeningAnswer(attempt.attemptId, questionId, targetValue);
        dirtyQuestionIds.current.delete(questionId);
        serverAnswers.current[questionId] = targetValue;
        delete answerBaseValues.current[questionId];
        setSaveState('saved');
        return 'server';
      } catch (err) {
        if (isNetworkInterruption(err)) {
          try {
            const payload: OfflineAnswerPayload = { questionId, value: targetValue, baseValue: targetBase };
            await queueOfflineAttempt(
              'listening-answer',
              attempt.attemptId,
              payload,
              { id: `listening-answer:${encodeURIComponent(attempt.attemptId)}:${encodeURIComponent(questionId)}` },
            );
            setSaveState('offline-saved');
            return 'offline';
          } catch {
            // Encryption is mandatory for offline answer recovery. If it is not
            // available, keep the answer dirty and surface the normal failure.
          }
        }
        setSaveState('error');
        setError(readErrorMessage(err, 'Autosave failed.'));
        return 'server';
      }
    };

    const current = entry;
    if (!current.running) {
      current.running = true;
      current.promise = (async () => {
        let last: AnswerSaveResult = 'server';
        try {
          while (current.pending) {
            const next = current.pending;
            current.pending = undefined;
            last = await saveOne(next.value, next.baseValue);
          }
          return last;
        } finally {
          current.running = false;
          if (!current.pending) queues.delete(queueKey);
        }
      })();
    }
    return current.promise ?? Promise.resolve('server');
  }, [attempt]);

  // Debounced autosave, mirroring the Reading player's 400ms settle.
  const setAnswer = useCallback((question: ListeningSessionQuestionDto, value: string) => {
    if (!attempt) return;
    if (!Object.prototype.hasOwnProperty.call(answerBaseValues.current, question.id)) {
      answerBaseValues.current[question.id] = serverAnswers.current[question.id] ?? null;
    }
    setAnswers((prev) => ({ ...prev, [question.id]: value }));
    logIntegrityEvent('answer_changed', { questionId: question.id });
    dirtyQuestionIds.current.add(question.id);
    setSaveState('saving');
    if (saveTimers.current[question.id]) clearTimeout(saveTimers.current[question.id]);
    saveTimers.current[question.id] = setTimeout(() => {
      void persistAnswer(question.id, value, answerBaseValues.current[question.id]);
    }, 400);
  }, [attempt, logIntegrityEvent, persistAnswer]);

  // Flush every dirty answer for the section we are leaving (one-way: it can
  // never be edited again, so its answers must land before we advance).
  const flushPendingAnswers = useCallback(async () => {
    if (!attempt) return;
    Object.values(saveTimers.current).forEach(clearTimeout);
    saveTimers.current = {};
    const pending = Array.from(dirtyQuestionIds.current)
      .map((questionId) => [questionId, answers[questionId], answerBaseValues.current[questionId] ?? serverAnswers.current[questionId] ?? null] as const)
      .filter(([, value]) => typeof value === 'string');
    if (pending.length === 0) return;
    setSaveState('saving');
    try {
      const results = await Promise.all(pending.map(([questionId, value, baseValue]) => persistAnswer(questionId, value, baseValue)));
      if (results.every((result) => result === 'server')) setSaveState('saved');
      else setSaveState('offline-saved');
    } catch (err) {
      setSaveState('error');
      setError(readErrorMessage(err, 'Autosave failed.'));
    }
  }, [answers, attempt, persistAnswer]);

  const reconcilePendingOfflineAnswer = useCallback(async (queued: OfflineAttempt): Promise<boolean> => {
    if (!attempt || queued.subtest !== 'listening-answer' || queued.contentId !== attempt.attemptId) return false;
    const payload = queued.payload as Partial<OfflineAnswerPayload>;
    if (typeof payload.questionId !== 'string' || typeof payload.value !== 'string') return false;

    const latest = await getListeningSession(paperId, { mode, attemptId: attempt.attemptId });
    const serverValue = latest.attempt?.answers?.[payload.questionId] ?? null;
    const decision = reconcileOfflineAnswer(serverValue, {
      questionId: payload.questionId,
      value: payload.value,
      baseValue: typeof payload.baseValue === 'string' ? payload.baseValue : null,
    });

    if (decision === 'already-synced') {
      await markAttemptSynced(queued.id);
      dirtyQuestionIds.current.delete(payload.questionId);
      serverAnswers.current[payload.questionId] = payload.value;
      delete answerBaseValues.current[payload.questionId];
      setSaveState('saved');
      return true;
    }
    if (decision === 'conflict') {
      await markAttemptConflict(queued.id);
      setSaveState('conflict');
      setError('A newer Listening answer is already saved on the server. Your offline answer was not applied.');
      return true;
    }

    try {
      await saveListeningAnswer(attempt.attemptId, payload.questionId, payload.value);
      await markAttemptSynced(queued.id);
      dirtyQuestionIds.current.delete(payload.questionId);
      serverAnswers.current[payload.questionId] = payload.value;
      delete answerBaseValues.current[payload.questionId];
      setSaveState('saved');
      return true;
    } catch (err) {
      if (isNetworkInterruption(err)) return false;
      throw err;
    }
  }, [attempt, mode, paperId]);

  useEffect(() => {
    if (!attempt) return;
    void syncPendingAttempts(reconcilePendingOfflineAnswer).catch(() => undefined);
    return enableAutoSync(reconcilePendingOfflineAnswer);
  }, [attempt, reconcilePendingOfflineAnswer]);

  const submit = useCallback(async () => {
    if (!attempt || submitting) return;
    setSubmitting(true);
    setError(null);
    try {
      await flushPendingAnswers();
      const graded = await submitListeningAttempt(attempt.attemptId);
      if (examCentreSittingId) {
        router.push(`/mock-exams/sittings/${encodeURIComponent(examCentreSittingId)}`);
        return;
      }
      if (mockAttemptId && mockSectionId) {
        try {
          await completeMockSection(mockAttemptId, mockSectionId, {
            contentAttemptId: attempt.attemptId,
            rawScore: graded.rawScore,
            rawScoreMax: graded.maxRawScore,
            scaledScore: graded.scaledScore,
            grade: graded.grade,
            evidence: { source: 'listening_paper_player' },
          });
        } catch {
          // Do not lose the learner's submission on a mock-write failure; the
          // results route surfaces a retry. Keep this non-fatal.
          if (typeof window !== 'undefined') {
            try {
              window.sessionStorage.setItem(
                `oet-mock-section-complete-pending:${attempt.attemptId}`,
                JSON.stringify({
                  mockAttemptId,
                  mockSectionId,
                  rawScore: graded.rawScore,
                  rawScoreMax: graded.maxRawScore,
                  scaledScore: graded.scaledScore,
                  grade: graded.grade,
                }),
              );
            } catch { /* sessionStorage may be full or blocked */ }
          }
        }
      }
      router.push(`/listening/results/${encodeURIComponent(attempt.attemptId)}`);
    } catch (err) {
      setError(readErrorMessage(err, 'Could not submit Listening attempt.'));
      setSubmitting(false);
    }
  }, [attempt, examCentreSittingId, flushPendingAnswers, mockAttemptId, mockSectionId, router, submitting]);

  // Single forward advance — shared by the Next button and the timer's
  // onExpire. Flushes the leaving section's answers, calls the server-side
  // one-way cursor, then either moves to the next section or submits (on C2).
  const advance = useCallback(async () => {
    if (!attempt || advanceInFlight.current) return;
    advanceInFlight.current = true;
    setAdvancing(true);
    try {
      await flushPendingAnswers();
      if (isLastSection) {
        await submit();
        return;
      }
      const nextIndex = currentIndex + 1;
      try {
        const advanced = await advanceListeningSection(attempt.attemptId, nextIndex);
        logIntegrityEvent('section_transition', {
          from: activeSubSection?.partCode ?? currentIndex,
          to: subSections[advanced.sectionCursor]?.partCode ?? advanced.sectionCursor,
        });
        setCurrentIndex(advanced.sectionCursor);
      } catch (err) {
        // The server owns the one-way cursor. Never move the client forward
        // after a failed cursor write, otherwise refresh could expose a section
        // whose answers are not authoritative on the server.
        setError(readErrorMessage(err, 'Could not record section advance.'));
        return;
      }
      setSaveState('idle');
    } finally {
      advanceInFlight.current = false;
      setAdvancing(false);
    }
  }, [activeSubSection?.partCode, attempt, currentIndex, flushPendingAnswers, isLastSection, logIntegrityEvent, subSections, submit]);

  if (loading) {
    return <><Skeleton className="h-64" /></>;
  }

  if (contentLockedMessage) {
    return (
      <>
        <ContentLockedNotice message={contentLockedMessage} />
      </>
    );
  }

  if (!session) {
    return (
      <>
        <InlineAlert
          variant="error"
          action={<Button asChild size="sm" variant="outline"><Link href="/listening">Back to Listening</Link></Button>}
        >
          {error ?? 'This Listening paper is not available.'}
        </InlineAlert>
      </>
    );
  }

  const answeredCount = Object.values(answers).filter((value) => value.trim().length > 0).length;
  const totalQuestions = session.questions.length;
  const unansweredQuestions = session.questions.filter((question) => (answers[question.id] ?? '').trim().length === 0);
  const unansweredQuestionNumbers = unansweredQuestions
    .map((question) => question.number)
    .sort((a, b) => a - b);
  const unansweredQuestionList = unansweredQuestionNumbers.map((number) => `Q${number}`).join(', ');

  return (
    <>
      <main className="space-y-5">
        {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
        {examCentreSittingId ? (
          <InlineAlert variant="info">
            This Listening part belongs to your Mock Examination Centre Mock. When it is submitted you return to your Mock; no answers or scores are shown until the whole Mock is complete.
          </InlineAlert>
        ) : mockAttemptId ? (
          <InlineAlert variant="info">
            You&rsquo;re taking this section as part of a mock. Submitting marks this section complete and returns you to the mock dashboard.
          </InlineAlert>
        ) : null}
        <div className="md:hidden">
          <InlineAlert variant="warning">The Listening exam is designed for a tablet or desktop-sized screen and headphones.</InlineAlert>
        </div>

        {!attempt ? (
          <IntroCard
            title={session.paper.title}
            sectionCount={subSections.length}
            audioAvailable={session.paper.audioAvailable}
            audioUnavailableReason={session.paper.audioUnavailableReason}
            allSectionsAudioReady={allSectionsAudioReady}
            audioUrls={scoredAudioUrls}
            techReadiness={techReadiness}
            isFreeSample={isFreeSample}
            preflight={session.preflight}
            starting={starting}
            onTechReadinessReady={(result) => {
              setTechReadiness(result);
              setError(null);
            }}
            onStart={() => void start()}
          />
        ) : subSections.length === 0 ? (
          <InlineAlert variant="warning">
            This Listening paper has no playable sub-sections yet. Structured audio and questions for A1–C2 have not been authored.
          </InlineAlert>
        ) : (
          <>
            <ExamToolbar
              answeredCount={answeredCount}
              totalQuestions={totalQuestions}
              saveState={saveState}
              currentIndex={currentIndex}
              sectionCount={subSections.length}
              activeLabel={activeSubSection?.label ?? ''}
              submitting={submitting}
              onSubmit={() => setShowExamSubmitConfirm(true)}
            />

            <SectionProgress subSections={subSections} currentIndex={currentIndex} />

            {activeSubSection ? (
              <ActiveSubSectionPanel
                // Remount on every advance so the timer + audio fully reset for
                // the new sub-section (one-way: the prior section is gone).
                key={`${attempt.attemptId}:${activeSubSection.index}`}
                attemptId={attempt.attemptId}
                paperId={paperId}
                subSection={activeSubSection}
                questionNavigationQuestions={activeQuestionNavigationQuestions}
                pendingQuestionId={pendingQuestionId}
                onPendingQuestionChange={setPendingQuestionId}
                questionPaperUrl={resolveQuestionPaperUrl(session, activeSubSection.partCode)}
                annotations={annotations}
                onCreateAnnotation={handleCreateAnnotation}
                onDeleteAnnotation={handleDeleteAnnotation}
                answers={answers}
                onePlayOnly={onePlayOnly}
                isLastSection={isLastSection}
                advancing={advancing || submitting}
                nowMs={correctedClockNow}
                resumeAudioState={attempt.audioPlaybackSection === activeSubSection.partCode ? attempt.audioPlaybackState : 'not_started'}
                resumeAudioAtMs={attempt.audioPlaybackSection === activeSubSection.partCode ? attempt.audioResumeAtMs : null}
                resumeAudioQuestionIndex={attempt.audioPlaybackSection === activeSubSection.partCode ? attempt.audioQuestionIndex : null}
                onAnswerChange={setAnswer}
                onPersistAnswer={persistAnswer}
                onIntegrityEvent={logIntegrityEvent}
                onAdvance={() => void advance()}
                saveState={saveState}
                answeredCount={answeredCount}
                totalQuestions={totalQuestions}
              />
            ) : null}

            <Modal
              open={showExamSubmitConfirm}
              onClose={() => setShowExamSubmitConfirm(false)}
              title="Submit listening task?"
            >
              <div className="space-y-4">
                <p className="text-sm leading-6 text-muted">
                  Are you sure you want to submit this exam? You will not be able to continue this attempt after submission.
                </p>
                {unansweredQuestionNumbers.length > 0 ? (
                  <InlineAlert variant="warning">
                    {unansweredQuestionNumbers.length} unanswered question{unansweredQuestionNumbers.length === 1 ? '' : 's'} will score zero if you submit now: {unansweredQuestionList}.
                  </InlineAlert>
                ) : null}
              </div>
              <div className="mt-5 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
                <Button variant="ghost" onClick={() => setShowExamSubmitConfirm(false)}>Keep working</Button>
                <Button
                  variant="primary"
                  loading={submitting}
                  onClick={() => {
                    setShowExamSubmitConfirm(false);
                    void submit();
                  }}
                >
                  Submit now
                </Button>
              </div>
            </Modal>
          </>
        )}
      </main>
      {unfinishedAttemptDialog}
    </>
  );
}

function IntroCard({
  title,
  sectionCount,
  audioAvailable,
  audioUnavailableReason,
  allSectionsAudioReady,
  audioUrls,
  techReadiness,
  isFreeSample,
  preflight,
  starting,
  onTechReadinessReady,
  onStart,
}: {
  title: string;
  sectionCount: number;
  audioAvailable: boolean;
  audioUnavailableReason: string | null;
  allSectionsAudioReady: boolean;
  audioUrls: string[];
  techReadiness: { audioOk: boolean; durationMs: number } | null;
  isFreeSample: boolean;
  preflight: ListeningSessionDto['preflight'];
  starting: boolean;
  onTechReadinessReady: (result: { audioOk: boolean; durationMs: number }) => void;
  onStart: () => void;
}) {
  return (
    <section className="rounded-[20px] border border-border bg-surface px-5 py-8 text-center shadow-sm">
      <Headphones className="mx-auto h-7 w-7 text-info" aria-hidden="true" />
      <h1 className="mt-4 text-2xl font-semibold tracking-tight text-navy">{title}</h1>
      {preflight ? (
        <div className="mx-auto mt-5 max-w-2xl rounded-2xl border border-border bg-background-light p-4 text-left" data-testid="listening-preflight-summary">
          <h2 className="eyebrow text-muted">Confirm your test</h2>
          <dl className="mt-3 grid gap-2 text-sm sm:grid-cols-2">
            <div>
              <dt className="text-xs font-semibold uppercase text-muted">Candidate</dt>
              <dd className="font-semibold text-navy">{preflight.candidate.displayName}</dd>
            </div>
            <div>
              <dt className="text-xs font-semibold uppercase text-muted">Profession</dt>
              <dd className="font-semibold text-navy">{preflight.candidate.professionLabel ?? preflight.candidate.professionId ?? 'Not specified'}</dd>
            </div>
            <div>
              <dt className="text-xs font-semibold uppercase text-muted">Selected test</dt>
              <dd className="font-semibold text-navy">{preflight.selectedTest.title}</dd>
            </div>
            <div>
              <dt className="text-xs font-semibold uppercase text-muted">Eligibility</dt>
              <dd className={cn('font-semibold', preflight.eligibility.eligible ? 'text-success-strong' : 'text-danger-strong')}>
                {preflight.eligibility.eligible ? 'Checked: eligible to start' : preflight.eligibility.reason ?? 'Not eligible to start'}
              </dd>
            </div>
          </dl>
        </div>
      ) : null}
      <p className="mx-auto mt-2 max-w-2xl text-sm leading-6 text-muted">
        Each sub-section plays its own audio once and runs its own countdown. When the timer reaches zero,
        the sub-section locks automatically and the next one opens. You can never return to a previous
        sub-section. Use headphones.
      </p>
      {isFreeSample ? null : (
        <div className="mx-auto mt-5 max-w-2xl text-left">
          <TechReadinessCheck audioUrls={audioUrls} onReady={onTechReadinessReady} />
        </div>
      )}
      <p
        className="mx-auto mt-4 max-w-2xl rounded-2xl border border-border bg-background-light px-4 py-3 text-xs font-semibold leading-5 text-muted"
        role="note"
      >
        OET test content is confidential. Do not redistribute or share questions outside this practice context.
      </p>
      {!audioAvailable ? (
        <div className="mx-auto mt-4 max-w-2xl">
          <InlineAlert variant="warning">{audioUnavailableReason ?? 'Audio is not available for this Listening paper yet.'}</InlineAlert>
        </div>
      ) : null}
      {audioAvailable && !allSectionsAudioReady ? (
        <div className="mx-auto mt-4 max-w-2xl">
          <InlineAlert variant="warning">
            One or more scored Listening sections does not have a complete audio asset yet. Starting is disabled until the paper is repaired.
          </InlineAlert>
        </div>
      ) : null}
      <div className="mt-5 flex flex-col items-center gap-2">
        <Button
          variant="primary"
          onClick={onStart}
          loading={starting}
          disabled={sectionCount === 0 || !audioAvailable || !allSectionsAudioReady || (!isFreeSample && !techReadiness?.audioOk) || preflight?.eligibility.eligible === false}
        >
          <Play className="h-4 w-4" aria-hidden="true" />
          Start exam
        </Button>
        {sectionCount > 0 ? (
          <p className="text-xs font-semibold text-muted">{sectionCount} sub-section{sectionCount === 1 ? '' : 's'} · audio plays once</p>
        ) : null}
      </div>
    </section>
  );
}

function ExamToolbar({
  answeredCount,
  totalQuestions,
  saveState,
  currentIndex,
  sectionCount,
  activeLabel,
  submitting,
  onSubmit,
}: {
  answeredCount: number;
  totalQuestions: number;
  saveState: SaveState;
  currentIndex: number;
  sectionCount: number;
  activeLabel: string;
  submitting: boolean;
  onSubmit: () => void;
}) {
  return (
    <section className="rounded-[20px] border border-border bg-surface p-4 shadow-sm" aria-label="Attempt status">
      <div className="flex flex-col gap-4 lg:flex-row lg:items-center lg:justify-between">
        <div className="flex flex-wrap items-center gap-3">
          <Badge variant="info">Sub-section {currentIndex + 1} of {sectionCount}</Badge>
          <span className="text-sm font-bold text-navy">{activeLabel}</span>
          <Badge variant="warning">One-way · no going back</Badge>
          <span className="text-sm font-semibold text-muted" aria-label={`${answeredCount} of ${totalQuestions} questions answered`}>
            {answeredCount}/{totalQuestions} answered
          </span>
        </div>
        <div className="flex flex-wrap items-center gap-3">
          <SaveStatus state={saveState} />
          <Button
            variant="primary"
            onClick={onSubmit}
            loading={submitting}
            data-testid="listening-submit-exam"
          >
            <Send className="h-4 w-4" aria-hidden="true" />
            Submit
          </Button>
        </div>
      </div>
    </section>
  );
}

function SaveStatus({ state }: { state: SaveState }) {
  const label = {
    idle: 'Autosave ready',
    saving: 'Saving...',
    saved: 'Saved',
    'offline-saved': 'Saved securely offline',
    conflict: 'Server answer kept',
    error: 'Save failed',
  }[state];
  const Icon = state === 'saving' ? Loader2 : state === 'error' || state === 'conflict' ? AlertCircle : Save;
  return (
    <span
      className={cn('inline-flex items-center gap-2 text-sm font-semibold', state === 'error' || state === 'conflict' ? 'text-danger-strong' : 'text-muted')}
      role="status"
      aria-live="polite"
    >
      <Icon className={cn('h-4 w-4', state === 'saving' && 'motion-safe:animate-spin')} aria-hidden="true" />
      {label}
    </span>
  );
}

// Forward-only stepper. Past sub-sections render as locked/done, the current as
// active, future as not-yet-reached. There is intentionally no click handler —
// the cursor only moves forward via Next/auto-advance.
function SectionProgress({
  subSections,
  currentIndex,
}: {
  subSections: ListeningExamSubSection[];
  currentIndex: number;
}) {
  return (
    <ol
      className="flex gap-2 overflow-x-auto rounded-2xl border border-border bg-surface p-2 shadow-sm"
      aria-label="Listening sub-sections"
    >
      {subSections.map((section) => {
        const isDone = section.index < currentIndex;
        const isActive = section.index === currentIndex;
        return (
          <li
            key={section.partCode}
            aria-current={isActive ? 'step' : undefined}
            className={cn(
              'flex min-h-10 shrink-0 items-center gap-1.5 rounded-xl px-3 py-2 text-sm font-bold',
              isActive && 'bg-primary text-white shadow-sm dark:bg-primary-700',
              isDone && 'bg-background-light text-muted',
              !isActive && !isDone && 'bg-background-light text-muted',
            )}
          >
            {isDone ? (
              <CheckCircle2 className="h-4 w-4" aria-hidden="true" />
            ) : isActive ? (
              <Volume2 className="h-4 w-4" aria-hidden="true" />
            ) : (
              <Lock className="h-3.5 w-3.5" aria-hidden="true" />
            )}
            <span>{section.partCode}</span>
            <span className="sr-only">
              {isDone ? ' (completed and locked)' : isActive ? ' (current)' : ' (not yet reached)'}
            </span>
          </li>
        );
      })}
    </ol>
  );
}

/**
 * The blue counter in every Listening part: the global question number out of the full exam (Q1-Q42), never the
 * size of the current part. Part A shows its extract's whole notes page, so it names the range on screen.
 */
function listeningQuestionCounter(
  showNotes: boolean,
  currentNumber: number | undefined,
  sectionQuestions: ListeningSessionQuestionDto[],
): string {
  if (!showNotes && currentNumber != null) return `Question ${currentNumber} of ${OET_LR_RAW_MAX}`;
  const numbers = sectionQuestions.map((question) => question.number);
  const first = Math.min(...numbers);
  const last = Math.max(...numbers);
  return first === last ? `Question ${first} of ${OET_LR_RAW_MAX}` : `Questions ${first}–${last} of ${OET_LR_RAW_MAX}`;
}

function ActiveSubSectionPanel({
  attemptId,
  paperId,
  subSection,
  questionPaperUrl,
  annotations,
  onCreateAnnotation,
  onDeleteAnnotation,
  answers,
  onePlayOnly,
  isLastSection,
  advancing,
  nowMs,
  resumeAudioState,
  resumeAudioAtMs,
  resumeAudioQuestionIndex,
  onAnswerChange,
  onPersistAnswer,
  onIntegrityEvent,
  onAdvance,
  saveState,
  answeredCount,
  totalQuestions,
  questionNavigationQuestions,
  pendingQuestionId,
  onPendingQuestionChange,
}: {
  attemptId: string;
  paperId: string;
  subSection: ListeningExamSubSection;
  questionPaperUrl: string | null;
  annotations: ReadingPaperAnnotationDto[];
  onCreateAnnotation: (a: {
    contentPaperAssetId: string;
    pageNumber: number;
    kind: ReadingPaperAnnotationKind;
    geometryJson: unknown;
  }) => Promise<void>;
  onDeleteAnnotation: (annotationId: string) => Promise<void>;
  answers: Record<string, string>;
  onePlayOnly: boolean;
  isLastSection: boolean;
  advancing: boolean;
  nowMs: () => number;
  resumeAudioState?: 'not_started' | 'active' | 'ended';
  resumeAudioAtMs?: number | null;
  resumeAudioQuestionIndex?: number | null;
  onAnswerChange: (question: ListeningSessionQuestionDto, value: string) => void;
  onPersistAnswer: (questionId: string, value: string) => Promise<unknown>;
  onIntegrityEvent: (
    eventType: Parameters<typeof recordListeningIntegrityEvent>[1],
    details?: Record<string, unknown>,
  ) => void;
  onAdvance: () => void;
  saveState: SaveState;
  answeredCount: number;
  totalQuestions: number;
  /** Part C keeps C1/C2 audio sequential but exposes one Q31–Q42 workspace. */
  questionNavigationQuestions?: ListeningSessionQuestionDto[];
  /** Card to open on after a jump crossed an extract boundary into this sub-section. */
  pendingQuestionId?: string | null;
  onPendingQuestionChange: (questionId: string | null) => void;
}) {
  const [showConfirm, setShowConfirm] = useState(false);
  const [audioFailure, setAudioFailure] = useState(false);
  const [audioBuffering, setAudioBuffering] = useState(true);

  const questionList = questionNavigationQuestions?.length
    ? questionNavigationQuestions
    : subSection.questions;
  const isCrossExtractPartC = Boolean(
    questionNavigationQuestions?.length
      && (subSection.partCode === 'C1' || subSection.partCode === 'C2'),
  );
  // The last card owned by THIS sub-section. Part C shows one Q31–Q42 workspace
  // across two audio extracts, so the workspace extends past the audio cursor —
  // this is the card that must offer the sub-section transition, and the furthest
  // a plain "Next Question" may reach.
  const subSectionQuestionIds = useMemo(
    () => new Set(subSection.questions.map((question) => question.id)),
    [subSection.questions],
  );
  const boundaryIndex = workspaceBoundaryIndex(questionList, subSectionQuestionIds);
  // Cards before this index belong to an extract that is already locked (Q31–Q36
  // while Extract 2 is active) and can no longer be reached.
  const floorIndex = workspaceFloorIndex(questionList, subSectionQuestionIds);
  // A sub-section normally opens on its first card (Q37 for C2). A jump that
  // crossed the extract boundary overrides that so the candidate lands on the
  // card they tapped rather than at the start of the extract.
  const pendingQuestionIndex = pendingQuestionId
    ? questionList.findIndex((question) => question.id === pendingQuestionId)
    : -1;
  const entryQuestionIndex = pendingQuestionIndex >= 0
    ? pendingQuestionIndex
    : subSection.partCode === 'C2'
      ? Math.max(0, questionList.findIndex((question) => question.number >= 37))
      : 0;

  // Active question index within the candidate-visible question workspace.
  const [activeQuestionIndex, setActiveQuestionIndex] = useState(
    Math.max(floorIndex, Math.min(questionList.length - 1, resumeAudioQuestionIndex ?? entryQuestionIndex)),
  );
  // Captured once per mount so consuming the pending target (below) cannot pull
  // the candidate back to the default card.
  const entryQuestionIndexRef = useRef(entryQuestionIndex);
  const [questionAnnotations, setQuestionAnnotations] = useState<Record<string, { flagged?: boolean; struckOptions?: string[] }>>({});

  const isPartA = subSection.partCode.startsWith('A');
  const notesBody = subSection.extract?.notesBody?.trim() || '';
  const showNotes = isPartA && notesBody.length > 0;

  // Owner brief, 15 Sep 2026: a SYSTEM-initiated move — the countdown reaching
  // 00:00, or the audio playing to its end — must never prompt. It auto-saves,
  // locks the sub-section and opens the next one with no learner action. Only a
  // learner-initiated tap still confirms (`requestAdvance`).
  //
  // Owner decision 16 Dec 2026 (Option B): in Parts A and C the time left after
  // the audio is checking time, so only the countdown moves on there. Part B has
  // no checking time and still moves when its audio ends.
  //
  // Timer expiry also wins over an already-open manual confirm: closing it here
  // means a popup can never buy extra working time. One-shot via `expiredRef`,
  // so audio-end followed by timer-end cannot advance twice; the parent's
  // `advanceInFlight` guard covers a tap racing either.
  const expiredRef = useRef(false);
  const finishSubSectionAutomatically = useCallback(() => {
    if (expiredRef.current) return;
    expiredRef.current = true;
    setShowConfirm(false);
    onAdvance();
  }, [onAdvance]);

  const handleAudioFailure = useCallback(() => setAudioFailure(true), []);

  useEffect(() => {
    setAudioFailure(false);
    setActiveQuestionIndex(
      Math.max(floorIndex, Math.min(questionList.length - 1, entryQuestionIndexRef.current)),
    );
  }, [floorIndex, questionList, subSection.index, subSection.partCode]);

  // The landing target is a one-shot instruction. Consume it only once the
  // sub-section that owns the card is mounted — while still on C1 it must stay
  // armed, because that card belongs to C2. Clearing it keeps a later advance
  // (timer expiry, or the Q36 control) from re-opening a stale card.
  useEffect(() => {
    if (pendingQuestionId && subSectionQuestionIds.has(pendingQuestionId)) {
      onPendingQuestionChange(null);
    }
  }, [pendingQuestionId, subSectionQuestionIds, onPendingQuestionChange]);

  const { remaining, pause: pauseTimer, resume: resumeTimer } = useTimer(
    subSection.timeLimitSeconds > 0 ? subSection.timeLimitSeconds : LISTENING_EXAM_DEFAULT_TIME_LIMIT_SECONDS,
    'down',
    finishSubSectionAutomatically,
    // Listening-namespaced sessionStorage key so a mid-countdown refresh
    // resumes this sub-section (and never collides with the Reading timer).
    `listening-exam:${attemptId}:${subSection.index}`,
    nowMs,
  );

  useEffect(() => {
    if (audioBuffering) pauseTimer();
    else resumeTimer();
  }, [audioBuffering, pauseTimer, resumeTimer]);

  // Scoped to THIS sub-section: the modal warns about the extract being locked,
  // so questions in the other Part C extract must not be counted.
  const unansweredNumbersInSection = subSection.questions
    .filter((q) => (answers[q.id] ?? '').trim().length === 0)
    .map((q) => q.number)
    .sort((a, b) => a - b);
  const unansweredInSection = unansweredNumbersInSection.length;

  const requestAdvance = () => {
    if (advancing || audioFailure) return;
    setShowConfirm(true);
  };

  const cancelAdvance = () => {
    setShowConfirm(false);
    // Backing out must not leave a jump target armed for the next advance.
    if (pendingQuestionId) onPendingQuestionChange(null);
  };

  const currentQuestion = questionList[activeQuestionIndex] ?? questionList[0];

  return (
    <div className="space-y-6">
      <SubSectionAudio
        key={`${attemptId}:${subSection.index}`}
        attemptId={attemptId}
        subSection={subSection}
        resumeState={resumeAudioState}
        resumeAtMs={resumeAudioAtMs}
        // Part B only: its audio ending is a system-initiated move, same as the
        // countdown hitting 00:00 — advance, never prompt. Parts A and C keep
        // the countdown running so the remainder is checking time.
        onExtractComplete={subSection.partCode === 'B' ? finishSubSectionAutomatically : undefined}
        onIntegrityEvent={onIntegrityEvent}
        onBufferingChange={setAudioBuffering}
        onAudioFailure={handleAudioFailure}
        audioFailure={audioFailure}
        onePlayOnly={onePlayOnly}
        saveState={saveState}
        answeredCount={answeredCount}
        totalQuestions={totalQuestions}
        attemptSecondsRemaining={remaining}
      />

      <section className="rounded-[20px] border border-border bg-surface p-5 shadow-sm" aria-label={`Questions for ${subSection.label}`}>
        <div className="mb-4 flex flex-wrap items-center justify-between gap-3">
          <div className="flex min-w-0 items-center gap-2">
            <h2 className="text-sm font-black uppercase tracking-[0.18em] text-muted">Questions</h2>
            <span className="text-sm font-bold text-navy">{subSection.label}</span>
          </div>
          {questionList.length > 0 ? (
            <Badge variant="info" className="shrink-0 whitespace-nowrap" data-testid="listening-question-counter">
              {listeningQuestionCounter(showNotes, currentQuestion?.number, subSection.questions)}
            </Badge>
          ) : null}
        </div>

        {questionList.length === 0 ? (
          <p className="text-sm text-muted">This sub-section has no questions. Listen, then continue.</p>
        ) : showNotes ? (
          <PartANotesDocument
            partLabel={subSection.label}
            notesBody={notesBody}
            questions={subSection.questions.map((q) => ({ id: q.id, number: q.number }))}
            answers={answers}
            onAnswerChange={(id, value) => {
              if (audioFailure) return;
              const q = subSection.questions.find((item) => item.id === id);
              if (q) onAnswerChange(q, value);
            }}
            locked={audioFailure}
            highlightingEnabled={false}
          />
        ) : (
          <div className="space-y-6">
            {isCrossExtractPartC ? (
              <p className="rounded-2xl border border-border bg-background-light px-4 py-3 text-sm leading-6 text-muted">
                {subSection.partCode === 'C1'
                  ? 'Part C, Extract 1 (Q31–Q36). The extracts play in order. Moving to Extract 2 (Q37–Q42) locks Extract 1 permanently, so you cannot return to it.'
                  : 'Part C, Extract 2 (Q37–Q42). Extract 1 is locked and cannot be reopened. Moving between these questions does not restart the audio.'}
              </p>
            ) : null}
            {/* Jump-to navigation pills */}
            {questionList.length > 1 && (
              <div
                className="flex flex-wrap items-center gap-2 rounded-2xl border border-border bg-background-light p-3"
                role="tablist"
                aria-label="Question jump navigation"
              >
                <span className="eyebrow text-muted mr-1">Questions:</span>
                {questionList.map((q, idx) => {
                  const isActive = idx === activeQuestionIndex;
                  const isAnswered = Boolean((answers[q.id] ?? '').trim());
                  const isFlagged = Boolean(questionAnnotations[q.id]?.flagged);
                  const isLocked = idx < floorIndex;
                  return (
                    <button
                      key={q.id}
                      type="button"
                      role="tab"
                      aria-selected={isActive}
                      aria-disabled={isLocked || undefined}
                      disabled={isLocked}
                      aria-label={`Question ${q.number}${isLocked ? ' (locked)' : ''}${isAnswered ? ' (answered)' : ''}${isFlagged ? ' (flagged)' : ''}`}
                      onClick={() => {
                        if (currentQuestion) {
                          const currentVal = answers[currentQuestion.id] ?? '';
                          if (currentVal) void onPersistAnswer(currentQuestion.id, currentVal);
                        }
                        // A card past the boundary belongs to the next extract, so it
                        // cannot be shown without switching the audio first. Route the
                        // jump through the sub-section transition and land on it there.
                        if (idx > boundaryIndex) {
                          onPendingQuestionChange(q.id);
                          requestAdvance();
                          return;
                        }
                        setActiveQuestionIndex(idx);
                      }}
                      className={cn(
                        "relative flex h-10 w-10 items-center justify-center rounded-xl text-xs font-bold transition-all",
                        isLocked
                          ? "cursor-not-allowed border border-border bg-background-light text-muted/60"
                          : isActive
                          ? "border-2 border-primary bg-primary text-white shadow-sm dark:bg-primary-700"
                          : isAnswered
                          ? "border border-primary/40 bg-primary/10 text-primary hover:bg-primary/20"
                          : "border border-border bg-surface text-navy hover:border-border-hover",
                        isFlagged && !isActive && !isLocked && "ring-2 ring-warning",
                      )}
                    >
                      {isLocked ? <Lock className="absolute -top-1 -right-1 h-3 w-3" aria-hidden="true" /> : null}
                      {q.number}
                      {isFlagged && (
                        <span className="absolute -top-1 -right-1 flex h-3 w-3 items-center justify-center rounded-full bg-warning">
                          <span className="h-1.5 w-1.5 rounded-full bg-navy" />
                        </span>
                      )}
                    </button>
                  );
                })}
              </div>
            )}

            {/* Single active question card */}
            {currentQuestion && (
              <BCQuestionRenderer
                key={currentQuestion.id}
                questionNumber={currentQuestion.number}
                partLabel={listeningQuestionPartLabel(currentQuestion, subSection.label)}
                prompt={currentQuestion.text}
                options={currentQuestion.options}
                optionKeys={currentQuestion.optionKeys}
                value={answers[currentQuestion.id] ?? ''}
                locked={audioFailure}
                annotation={questionAnnotations[currentQuestion.id]}
                onAnnotationChange={(mutator) => {
                  setQuestionAnnotations((prev) => {
                    const existing = prev[currentQuestion.id] ?? {};
                    const updated = mutator(existing as any);
                    return { ...prev, [currentQuestion.id]: updated };
                  });
                }}
                onChange={(value) => {
                  if (!audioFailure) {
                    onAnswerChange(currentQuestion, value);
                    void onPersistAnswer(currentQuestion.id, value);
                  }
                }}
              />
            )}
          </div>
        )}

        {/* Stepper Controls */}
        <div className="mt-6 flex flex-wrap items-center justify-between gap-3 border-t border-border/60 pt-4">
          <div>
            {!showNotes && questionList.length > 1 && activeQuestionIndex > floorIndex ? (
              <Button
                variant="outline"
                onClick={() => {
                  if (currentQuestion) {
                    const currentVal = answers[currentQuestion.id] ?? '';
                    if (currentVal) void onPersistAnswer(currentQuestion.id, currentVal);
                  }
                  setActiveQuestionIndex((idx) => Math.max(floorIndex, idx - 1));
                }}
                disabled={audioFailure}
                aria-label="Previous question"
              >
                <ArrowLeft className="mr-1.5 h-4 w-4" aria-hidden="true" />
                Previous Question
              </Button>
            ) : null}
          </div>

          <div className="flex items-center gap-2">
            {!showNotes && questionList.length > 1 && activeQuestionIndex < boundaryIndex ? (
              <Button
                variant="primary"
                onClick={() => {
                  if (currentQuestion) {
                    const currentVal = answers[currentQuestion.id] ?? '';
                    if (currentVal) void onPersistAnswer(currentQuestion.id, currentVal);
                  }
                  setActiveQuestionIndex((idx) => Math.min(questionList.length - 1, idx + 1));
                }}
                disabled={audioFailure}
                aria-label="Next question"
              >
                Next Question
                <ArrowRight className="ml-1.5 h-4 w-4" aria-hidden="true" />
              </Button>
            ) : (
              isLastSection ? null : (
              <Button
                variant="primary"
                onClick={requestAdvance}
                loading={advancing}
                disabled={audioFailure}
                aria-label="Advance to next sub-section"
              >
                <ArrowRight className="mr-1.5 h-4 w-4" aria-hidden="true" />
                Next Sub-section
              </Button>
              )
            )}
          </div>
        </div>
      </section>

      <Modal
        open={showConfirm}
        onClose={cancelAdvance}
        title={isLastSection ? 'Submit Listening attempt?' : 'Move to the next sub-section?'}
      >
        <div className="space-y-4">
          <p className="text-sm leading-6 text-muted">
            {isLastSection
              ? 'This is the final sub-section. Submitting grades your attempt and you cannot return.'
              : 'You cannot return to this sub-section once you continue. Its audio and answers will be locked.'}
          </p>
          {unansweredInSection > 0 ? (
            <InlineAlert variant="warning">
              {unansweredInSection} unanswered question{unansweredInSection === 1 ? '' : 's'} in this sub-section will score zero: {unansweredNumbersInSection.map((number) => `Q${number}`).join(', ')}.
            </InlineAlert>
          ) : null}
        </div>
        <div className="mt-5 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
          <Button variant="ghost" onClick={cancelAdvance}>Keep working</Button>
          <Button
            variant="primary"
            onClick={() => {
              setShowConfirm(false);
              onAdvance();
            }}
            loading={advancing}
          >
            {isLastSection ? 'Submit now' : 'Continue'}
          </Button>
        </div>
      </Modal>
    </div>
  );
}

// Per-sub-section audio. Uploaded `/v1/media/{id}/content` URLs need the Bearer
// token, which a bare <audio src> cannot attach, so those are blob-fetched via
// fetchAuthorizedObjectUrl. Anonymous TTS `/v1/listening/audio/{sha}.wav` URLs
// load directly. Autoplay is gesture-chained (the candidate clicked
// Start/Next), and AbortError from the autoplay race is swallowed.
function SubSectionAudio({
  attemptId,
  subSection,
  cueStartMs,
  cueEndMs,
  onExtractComplete,
  resumeState = 'not_started',
  resumeAtMs,
  questionIndex,
  onIntegrityEvent,
  onBufferingChange,
  onAudioFailure,
  audioFailure,
  onePlayOnly,
  saveState,
  answeredCount,
  totalQuestions,
  attemptSecondsRemaining,
}: {
  attemptId: string;
  subSection: ListeningExamSubSection;
  cueStartMs?: number | null;
  cueEndMs?: number | null;
  onExtractComplete?: () => void;
  resumeState?: 'not_started' | 'active' | 'ended';
  resumeAtMs?: number | null;
  questionIndex?: number | null;
  onIntegrityEvent: (
    eventType: Parameters<typeof recordListeningIntegrityEvent>[1],
    details?: Record<string, unknown>,
  ) => void;
  onBufferingChange: (buffering: boolean) => void;
  onAudioFailure: () => void;
  audioFailure: boolean;
  onePlayOnly: boolean;
  saveState: SaveState;
  answeredCount: number;
  totalQuestions: number;
  attemptSecondsRemaining: number | null;
}) {
  const audioRef = useRef<HTMLAudioElement>(null);
  const [resolvedSrc, setResolvedSrc] = useState<string | null>(
    subSection.audioRequiresAuth ? null : subSection.audioUrl,
  );
  const [audioError, setAudioError] = useState<string | null>(null);
  const [isBuffering, setIsBuffering] = useState(true);
  const [hasPlayedToEnd, setHasPlayedToEnd] = useState(resumeState === 'ended');
  const [needsUserPlay, setNeedsUserPlay] = useState(false);
  const [audioRetryKey, setAudioRetryKey] = useState(0);
  const [progressSeconds, setProgressSeconds] = useState(0);
  const [durationSeconds, setDurationSeconds] = useState(0);
  const [isPlaying, setIsPlaying] = useState(false);
  const lastKnownTimeRef = useRef(0);
  const lastProgressLoggedAtRef = useRef(0);
  const allowedProgrammaticPauseRef = useRef(false);
  const programmaticSeekTargetRef = useRef<number | null>(null);
  const hasStartedRef = useRef(false);
  const autoPlayTriedRef = useRef(false);
  const audioHoldIdRef = useRef<string | null>(null);
  const audioHoldActiveRef = useRef(false);

  const playAbortPendingRef = useRef(false);
  const playAbortCountRef = useRef(0);
  const onAudioFailureRef = useRef(onAudioFailure);
  useEffect(() => {
    onAudioFailureRef.current = onAudioFailure;
  }, [onAudioFailure]);

  const setBuffering = useCallback((buffering: boolean) => {
    setIsBuffering(buffering);
    onBufferingChange(buffering);
  }, [onBufferingChange]);

  // Resolve an authenticated media URL into a local blob URL once per section.
  // Includes a retry key so the user can recover from transient network failures.
  useEffect(() => {
    if (!subSection.audioUrl) {
      setResolvedSrc(null);
      setBuffering(false);
      return;
    }
    if (!subSection.audioRequiresAuth) {
      setResolvedSrc(subSection.audioUrl);
      return;
    }
    let cancelled = false;
    let objectUrl: string | null = null;
    const releaseAudioHold = () => {
      if (!audioHoldIdRef.current) return;
      const holdId = audioHoldIdRef.current;
      audioHoldIdRef.current = null;
      audioHoldActiveRef.current = false;
      void endTechnicalHold('listening', attemptId, holdId).catch(() => undefined);
    };
    setResolvedSrc(null);
    setAudioError(null);
    setNeedsUserPlay(false);
    autoPlayTriedRef.current = false;
    playAbortPendingRef.current = false;
    playAbortCountRef.current = 0;
    setBuffering(true);
    (async () => {
      try {
        const cached = getCachedAudioUrl(subSection.audioUrl as string);
        if (cached) {
          if (!cancelled) {
            setResolvedSrc(cached);
            setBuffering(false);
          }
          return;
        }
        // Range + ETag resume with an idle timeout. A transient Wi-Fi stall is
        // recovered internally; the learner only sees a failure if every retry
        // was exhausted, and even then the section clock stays paused.
        const url = await fetchAuthorizedObjectUrlResumable(subSection.audioUrl as string);
        objectUrl = url;
        if (cancelled) {
          URL.revokeObjectURL(url);
          return;
        }
        setResolvedSrc(url);
        releaseAudioHold();
      } catch (err) {
        if (cancelled) return;
        const message = err instanceof Error ? err.message : 'Audio could not be loaded. Check your connection and retry.';
        // Keep buffering=true so the section timer stays paused, and do NOT
        // mark this as a scored audio_error/admin-review hold: a load failure
        // that later succeeds is a platform interruption, not playback cheating.
        setBuffering(true);
        setAudioError(message);
        onIntegrityEvent('audio_stalled', {
          section: subSection.partCode,
          questionIndex,
          loadFailure: true,
          recovered: false,
        });
        if (!audioHoldActiveRef.current) {
          audioHoldActiveRef.current = true;
          void startTechnicalHold('listening', attemptId, 'audio_transfer_failed', message)
            .then((state) => {
              if (cancelled) {
                audioHoldActiveRef.current = false;
                if (state.active && state.holdId) {
                  void endTechnicalHold('listening', attemptId, state.holdId).catch(() => undefined);
                }
                return;
              }
              if (state.active && state.holdId) {
                audioHoldIdRef.current = state.holdId;
              } else {
                audioHoldActiveRef.current = false;
              }
            })
            .catch(() => {
              audioHoldActiveRef.current = false;
            });
        }
      }
    })();
    return () => {
      cancelled = true;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      releaseAudioHold();
    };
  }, [attemptId, audioRetryKey, onIntegrityEvent, questionIndex, setBuffering, subSection.audioRequiresAuth, subSection.audioUrl, subSection.partCode]);

  const tryPlay = useCallback(() => {
    const el = audioRef.current;
    if (!el) return;
    setNeedsUserPlay(false);
    const result = el.play();
    if (result && typeof result.catch === 'function') {
      result.catch((err: unknown) => {
        const msg = err instanceof Error ? err.message : String(err);
        const isAbort = err instanceof DOMException && err.name === 'AbortError';
        const isNotAllowed = err instanceof DOMException && err.name === 'NotAllowedError';
        if (isAbort || msg.includes('play() request was interrupted')) {
          setBuffering(true);
          if (playAbortCountRef.current >= 2) {
            setNeedsUserPlay(true);
            setAudioError(null);
            return;
          }
          playAbortCountRef.current += 1;
          playAbortPendingRef.current = true;
          return;
        }
        if (isNotAllowed || msg.includes('gesture') || msg.includes('user') || msg.includes('NotAllowed')) {
          setBuffering(true);
          setNeedsUserPlay(true);
          setAudioError(null);
          return;
        }
        setBuffering(true);
        handleAudioPlaybackError(err, setAudioError);
      });
    }
  }, []);

  // The source can resolve after the element has mounted (authenticated media
  // is fetched into a blob URL).  Do not rely on a future `canplay` event for
  // autoplay: some browsers fire it before the blob is attached, and some
  // headless/mobile implementations do not replay it after the source swap.
  // The ref keeps this retry one-shot for the current source while still
  // allowing the explicit Start gesture to recover from an autoplay policy
  // rejection through the existing Tap to Play fallback.
  useEffect(() => {
    if (!resolvedSrc || resumeState === 'ended' || audioError) return;
    const el = audioRef.current;
    if (!el || (!el.paused && !el.ended)) return;
    if (autoPlayTriedRef.current && !playAbortPendingRef.current) return;
    autoPlayTriedRef.current = true;
    playAbortPendingRef.current = false;
    tryPlay();
  }, [audioError, resolvedSrc, resumeState, tryPlay]);

  const handleLoadedMetadata = useCallback(() => {
    const el = audioRef.current;
    if (el) {
      const dur = Number.isFinite(el.duration) ? el.duration : 0;
      if (dur > 0) setDurationSeconds(dur);
    }
    if (!el || !onePlayOnly) return;
    el.defaultPlaybackRate = 1;
    el.playbackRate = 1;
    const cueStart = cueStartMs != null && cueStartMs >= 0 ? cueStartMs / 1000 : null;
    const resumeAt = resumeState === 'active' && resumeAtMs != null && resumeAtMs >= 0
      ? resumeAtMs / 1000
      : null;
    const initialTime = resumeAt ?? cueStart;
    if (initialTime != null && Number.isFinite(initialTime)) {
      try {
        if (Math.abs(el.currentTime - initialTime) > 0.05) {
          programmaticSeekTargetRef.current = initialTime;
          el.currentTime = initialTime;
        } else {
          programmaticSeekTargetRef.current = null;
        }
        lastKnownTimeRef.current = initialTime;
        setProgressSeconds(initialTime);
      } catch {
        programmaticSeekTargetRef.current = null;
      }
    }
  }, [cueStartMs, onePlayOnly, resumeAtMs, resumeState]);

  const handleCanPlay = useCallback(() => {
    setBuffering(false);
    onIntegrityEvent('audio_buffering_end', { section: subSection.partCode, questionIndex });
    if (resumeState === 'ended') return;
    const el = audioRef.current;
    if (el && !el.paused && !el.ended) {
      autoPlayTriedRef.current = true;
      playAbortPendingRef.current = false;
      return;
    }
    if (autoPlayTriedRef.current && !playAbortPendingRef.current) return;
    playAbortPendingRef.current = false;
    autoPlayTriedRef.current = true;
    tryPlay();
  }, [onIntegrityEvent, questionIndex, resumeState, subSection.partCode, tryPlay]);

  const handleTogglePlayPause = useCallback(() => {
    const el = audioRef.current;
    if (!el) return;
    if (isPlaying) {
      if (!onePlayOnly) el.pause();
      return;
    }
    tryPlay();
  }, [isPlaying, onePlayOnly, tryPlay]);

  if (!subSection.audioUrl) {
    return (
      <div className="rounded-2xl bg-navy dark:bg-surface p-4 text-white shadow-xl shadow-navy/10 sm:p-5" data-testid="listening-black-player">
        <div className="flex items-center gap-2 text-sm font-semibold text-white/80">
          <Volume2 className="h-4 w-4" aria-hidden="true" />
          No audio is attached to this sub-section.
        </div>
      </div>
    );
  }

  return (
    <div className="space-y-3">
      <ListeningAudioTransport
        isPlaying={isPlaying}
        progressSeconds={progressSeconds}
        durationSeconds={durationSeconds}
        canScrub={false}
        canPause={false}
        isPreviewPhase={false}
        isHalted={audioFailure || Boolean(audioError)}
        audioState={isBuffering ? 'buffering' : audioError ? 'error' : 'ready'}
        saveState={saveState}
        answeredCount={answeredCount}
        totalQuestions={totalQuestions}
        attemptSecondsRemaining={attemptSecondsRemaining}
        onTogglePlayPause={handleTogglePlayPause}
        onScrub={() => {}}
      />

      {needsUserPlay && !audioError ? (
        <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-warning/30 bg-warning/10 p-3.5 text-navy">
          <div className="flex items-center gap-2 text-sm font-semibold">
            <Volume2 className="h-4 w-4 text-warning-strong shrink-0" aria-hidden="true" />
            <span>Audio is ready. Tap Play to begin playback (plays once).</span>
          </div>
          <Button
            variant="primary"
            onClick={() => tryPlay()}
            className="gap-2 bg-surface text-navy hover:bg-background-light dark:bg-surface dark:hover:bg-background-light"
          >
            <Play className="h-4 w-4" aria-hidden="true" /> Tap to Play: {subSection.title}
          </Button>
        </div>
      ) : null}

      {audioError ? (
        <div className="flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-danger/30 bg-danger/10 p-3.5 text-danger-strong">
          <p className="text-xs sm:text-sm font-semibold">{audioError}</p>
          <Button
            variant="ghost"
            onClick={() => {
              setAudioError(null);
              setNeedsUserPlay(false);
              autoPlayTriedRef.current = false;
              setAudioRetryKey((k) => k + 1);
            }}
            className="h-8 px-3 text-xs text-danger-strong hover:bg-danger/20"
          >
            Retry
          </Button>
        </div>
      ) : null}

      {isBuffering && !audioError && !needsUserPlay ? (
        <p className="text-xs font-semibold text-muted" role="status">
          Audio is buffering; the section timer is paused until playback is ready.
        </p>
      ) : null}

      {resolvedSrc ? (
        <audio
          ref={audioRef}
          src={resolvedSrc}
          autoPlay={false}
          controls={false}
          controlsList="nodownload noplaybackrate nofullscreen noremoteplayback"
          preload="auto"
          className="hidden"
          onLoadedMetadata={handleLoadedMetadata}
          onTimeUpdate={() => {
            const el = audioRef.current;
            if (!el) return;
            if (!el.seeking && Number.isFinite(el.currentTime)) setProgressSeconds(el.currentTime);
            if (el.duration && Number.isFinite(el.duration) && el.duration > 0) setDurationSeconds(el.duration);
            if (!el || el.seeking || !onePlayOnly) return;
            if (cueEndMs != null && el.currentTime * 1000 >= cueEndMs && !hasPlayedToEnd) {
              allowedProgrammaticPauseRef.current = true;
              onIntegrityEvent('audio_stopped', {
                section: subSection.partCode,
                cuePointMs: Math.round(el.currentTime * 1000),
                questionIndex,
                reason: 'programmatic',
              });
              hasStartedRef.current = false;
              setHasPlayedToEnd(true);
              setIsPlaying(false);
              setBuffering(false);
              el.pause();
              onIntegrityEvent('audio_ended', {
                section: subSection.partCode,
                cuePointMs: Math.round(el.currentTime * 1000),
                questionIndex,
              });
              onExtractComplete?.();
              return;
            }
            if (el.currentTime > lastKnownTimeRef.current) lastKnownTimeRef.current = el.currentTime;
            if (el.currentTime > 0 && Date.now() - lastProgressLoggedAtRef.current >= 1500) {
              lastProgressLoggedAtRef.current = Date.now();
              onIntegrityEvent('audio_progress', {
                section: subSection.partCode,
                cuePointMs: Math.round(el.currentTime * 1000),
                questionIndex,
              });
            }
          }}
          onEnded={() => {
            setBuffering(false);
            setIsPlaying(false);
            const playedForReal = hasStartedRef.current && (audioRef.current?.currentTime ?? 0) > 1;
            hasStartedRef.current = false;
            setHasPlayedToEnd(true);
            onIntegrityEvent('audio_ended', {
              section: subSection.partCode,
              cuePointMs: Math.round((audioRef.current?.currentTime ?? 0) * 1000),
              questionIndex,
            });
            // Only a recording that actually played may auto-advance. An empty
            // or broken source fires `ended` immediately, and advancing on that
            // would blow the candidate through every remaining sub-section —
            // the countdown stays as the backstop for that case.
            if (playedForReal) onExtractComplete?.();
          }}
          onError={() => {
            setBuffering(true);
            onIntegrityEvent('audio_error', {
              section: subSection.partCode,
              questionIndex,
              playbackValidity: 'admin_review_required',
            });
            onAudioFailure();
            setAudioError('Audio failed to load. The attempt has been flagged for administrator review; do not replay the scored audio.');
          }}
          onWaiting={() => {
            setBuffering(true);
            onIntegrityEvent('audio_buffering_start', { section: subSection.partCode, questionIndex });
          }}
          onStalled={() => {
            onIntegrityEvent('audio_stalled', { section: subSection.partCode, questionIndex });
            // A stalled download with enough audio buffered keeps playing, and no later event would
            // clear the flag: the section timer would stay paused.
            if ((audioRef.current?.readyState ?? 0) < HTMLMediaElement.HAVE_FUTURE_DATA) setBuffering(true);
          }}
          onCanPlay={handleCanPlay}
          onRateChange={() => {
            const el = audioRef.current;
            if (!onePlayOnly || !el || el.playbackRate === 1) return;
            const requestedRate = Number(el.playbackRate);
            onIntegrityEvent('audio_speed_change_blocked', {
              section: subSection.partCode,
              questionIndex,
              requestedRate: Number.isFinite(requestedRate) ? requestedRate : null,
            });
            el.defaultPlaybackRate = 1;
            el.playbackRate = 1;
          }}
          onPlay={() => {
            setBuffering(false);
            setIsPlaying(true);
            if (audioRef.current?.duration && Number.isFinite(audioRef.current.duration) && audioRef.current.duration > 0) {
              setDurationSeconds(audioRef.current.duration);
            }
            playAbortCountRef.current = 0;
            playAbortPendingRef.current = false;
            const el = audioRef.current;
            if (!el || !onePlayOnly) return;
            if (hasPlayedToEnd) {
              allowedProgrammaticPauseRef.current = true;
              el.pause();
              setIsPlaying(false);
              return;
            }
            if (!hasStartedRef.current) {
              onIntegrityEvent('audio_started', {
                section: subSection.partCode,
                cuePointMs: Math.round(el.currentTime * 1000),
                questionIndex,
              });
            }
            hasStartedRef.current = true;
          }}
          onPause={() => {
            setIsPlaying(false);
            const el = audioRef.current;
            const wasStarted = hasStartedRef.current;
            const wasProgrammatic = allowedProgrammaticPauseRef.current;
            if (wasStarted) {
              onIntegrityEvent('audio_stopped', {
                section: subSection.partCode,
                cuePointMs: Math.round((el?.currentTime ?? 0) * 1000),
                questionIndex,
                reason: wasProgrammatic ? 'programmatic' : 'pause',
              });
            }
            if (!el || !shouldResumeAfterBlockedPause({
              canPause: !onePlayOnly,
              phase: 'audio',
              hasStarted: hasStartedRef.current,
              // The browser fires `pause` just before `ended`; play() on an ended element restarts it.
              hasReachedEnd: hasPlayedToEnd || el.ended,
              allowedProgrammaticPause: allowedProgrammaticPauseRef.current,
            })) return;
            allowedProgrammaticPauseRef.current = false;
            el.play().catch((err: unknown) => handleAudioPlaybackError(err, setAudioError));
          }}
          onSeeking={() => {
            const el = audioRef.current;
            if (!el || !onePlayOnly) return;
            if (programmaticSeekTargetRef.current != null
              && Math.abs(el.currentTime - programmaticSeekTargetRef.current) < 0.25) {
              return;
            }
            const blockedTarget = resolveBlockedSeekTarget({
              canScrub: false,
              requestedTime: el.currentTime,
              lastKnownTime: hasPlayedToEnd ? (el.duration || lastKnownTimeRef.current) : lastKnownTimeRef.current,
              allowedProgrammaticTarget: null,
            });
            if (blockedTarget !== null) el.currentTime = blockedTarget;
          }}
          onSeeked={() => {
            programmaticSeekTargetRef.current = null;
            if (playAbortPendingRef.current) {
              playAbortPendingRef.current = false;
              if (playAbortCountRef.current >= 2) {
                setNeedsUserPlay(true);
                setAudioError(null);
                return;
              }
              playAbortCountRef.current += 1;
              tryPlay();
            }
          }}
        />
      ) : (
        <div className="flex items-center gap-2 text-sm text-muted">
          <Loader2 className="h-4 w-4 motion-safe:animate-spin" aria-hidden="true" />
          Loading audio…
        </div>
      )}
    </div>
  );
}

// Swallow the autoplay AbortError ("play() request was interrupted") that fires
// when the audio element is torn down mid-play on advance; surface anything else.
function handleAudioPlaybackError(error: unknown, onVisibleError: (message: string) => void) {
  const message = error instanceof Error ? error.message : String(error);
  if ((error instanceof DOMException && error.name === 'AbortError') || message.includes('play() request was interrupted')) {
    return;
  }
  onVisibleError('Audio could not start. Check your device output, then reload the page.');
}
