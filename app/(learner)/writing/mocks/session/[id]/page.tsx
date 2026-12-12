'use client';

import { Suspense, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useParams, useRouter } from 'next/navigation';
import Link from 'next/link';
import { useTranslations } from 'next-intl';
import { Award, Lock } from 'lucide-react';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { useFocusExitGuard } from '@/components/layout/focus-exit';
import { WritingEditorV2 } from '@/components/domain/writing/WritingEditorV2';
import { WritingTimerV2 } from '@/components/domain/writing/WritingTimerV2';
import { WordCounter } from '@/components/domain/writing/WordCounter';
import { SubmitBar } from '@/components/domain/writing/SubmitBar';
import { SubmitForGradingDialog } from '@/components/domain/writing/SubmitForGradingDialog';
import { WritingStimulus } from '@/components/domain/writing/WritingStimulus';
import { WritingPaneSwitch, type WritingPane } from '@/components/domain/writing/WritingPaneSwitch';
import type { Highlight } from '@/components/domain/writing/WritingStimulusViewer';
import { WritingReadingWindowOverlay } from '@/components/domain/writing/WritingReadingWindowOverlay';
import { DraftConflictNotice, DraftSaveStatus } from '@/components/domain/writing/DraftSaveStatus';
import { useWritingDraftSync, type DraftSyncBaseline } from '@/hooks/use-writing-draft-sync';
import { loadStoredSession } from '@/lib/auth-storage';
import { usePasteExempt } from '@/lib/paste-exempt';
import {
  beginWritingMockWriting,
  getWritingDraftV2,
  getWritingHighlights,
  getWritingMockSession,
  getWritingScenario,
  putWritingHighlights,
  submitWritingMock,
} from '@/lib/writing/api';
import { clearDraftShadow, draftShadowKey, readDraftShadow, reconcileDraft } from '@/lib/writing/draft-sync';
import { countLetterWords } from '@/lib/writing/letter-text';
import { parseHighlights, serializeHighlights } from '@/lib/writing/highlights';
import { useDeadlineCountdown } from '@/lib/writing/useCountdown';
import { WRITING_WINDOW_SECONDS } from '@/lib/writing/workflow';
import { recordWritingAttemptEvent } from '@/lib/writing/exam-api';
import type { WritingAttemptEventType } from '@/lib/writing/types';
import type {
  WritingMockSessionDto,
  WritingScenarioDto,
} from '@/lib/writing/types';

function WritingMockSessionInner() {
  const t = useTranslations();
  const params = useParams<{ id: string }>();
  const router = useRouter();
  const sessionId = String(params?.id ?? '');
  // The five allowlisted accounts have no release hold, so they are never promised 15 minutes.
  const releaseExempt = usePasteExempt();

  // Strict 45-minute timing is ALWAYS enforced on the mock: 5 min forced reading
  // (pad locked) → 40 min writing → hard auto-submit. The legacy `?practice=1`
  // relaxed bypass has been removed so a mock can never skip the reading window.
  const strict = true;

  const [session, setSession] = useState<WritingMockSessionDto | null>(null);
  const [scenario, setScenario] = useState<WritingScenarioDto | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [phase, setPhase] = useState<'reading' | 'writing' | 'completed'>('reading');
  // Deadline-anchored countdowns (wall-clock epoch ms). Survive tab-backgrounding
  // and refresh — the hook re-derives whole seconds from these on every tick and
  // on tab refocus. Null until the session loads.
  const [readingDeadlineMs, setReadingDeadlineMs] = useState<number | null>(null);
  const [writingDeadlineMs, setWritingDeadlineMs] = useState<number | null>(null);
  const [content, setContent] = useState('');
  const [wordCount, setWordCount] = useState(0);
  const [submitting, setSubmitting] = useState(false);
  // Yellow highlights, lifted here so they persist from the reading window into
  // the writing view (both render the same Case Notes PDF).
  const [pdfHighlights, setPdfHighlights] = useState<Record<number, Highlight[]>>({});
  // Post-submit lock: instead of navigating away we freeze the letter and show
  // a submitted read-only state (with the release notice) and a results link.
  const [locked, setLocked] = useState(false);
  const [frozenLetter, setFrozenLetter] = useState('');
  const startedAtRef = useRef<number>(Date.now());
  const lastAutosaveContent = useRef('');
  const [userId] = useState(() => loadStoredSession()?.currentUser?.userId ?? 'anonymous');
  // The letter is restored before the editor mounts (it reads its text once).
  const [baseline, setBaseline] = useState<DraftSyncBaseline | null>(null);
  const [editorText, setEditorText] = useState('');
  const [editorKey, setEditorKey] = useState(0);
  const [previousText, setPreviousText] = useState<string | null>(null);
  const [draftLoadFailed, setDraftLoadFailed] = useState(false);
  const [draftAttempt, setDraftAttempt] = useState(0);
  // Phones show one panel at a time (case notes OR the letter). Reading starts on the notes and the writing
  // window opens on the letter; the learner can flip at any time. Adjusted during render, not in an effect.
  const [pane, setPane] = useState<WritingPane>('notes');
  const [panePhase, setPanePhase] = useState(phase);
  if (panePhase !== phase) {
    setPanePhase(phase);
    if (phase === 'writing') setPane('letter');
  }
  const sync = useWritingDraftSync({ scenarioId: session?.scenarioId ?? '', mode: 'mock', userId, baseline });
  const { update: updateDraft, discard: discardDraft } = sync;
  // Last highlights JSON persisted to the server (avoids redundant autosaves).
  const lastSavedHighlightsRef = useRef<string>(serializeHighlights({}));
  // Throttle `response_typed` to at most one event per 10s window (spec §17.7).
  const lastTypedEventAt = useRef(0);
  // Guard so the reading→writing transition calls `beginWritingMockWriting` at
  // most once: the reading countdown's onZero AND the overlay's onAutoClose both
  // fire on the same tick at reading 0:00.
  const beganWritingRef = useRef(false);
  const [confirmSubmitOpen, setConfirmSubmitOpen] = useState(false);
  // Only a timer that really reached zero on this page may auto-submit, and each try runs once.
  const timerExpiredRef = useRef(false);
  const [autoTry, setAutoTry] = useState(0);
  const autoTriedRef = useRef(-1);

  // ----- Attempt-event emission (computer mode; fire-and-forget) -----
  const contentRef = useRef(content);
  contentRef.current = content;

  const emitEvent = useCallback(
    (eventType: WritingAttemptEventType, payload?: Record<string, unknown>) => {
      recordWritingAttemptEvent({
        eventType,
        timestamp: new Date().toISOString(),
        mode: 'computer',
        sessionId: sessionId || null,
        scenarioId: scenario?.id ?? null,
        payload,
      }).catch(() => {});
    },
    [sessionId, scenario?.id],
  );

  useEffect(() => {
    if (!sessionId) return;
    let cancelled = false;
    void getWritingMockSession(sessionId)
      .then(async (s) => {
        if (cancelled) return;
        setSession(s);
        if (s.status === 'reading') {
          setPhase('reading');
          setReadingDeadlineMs(Date.now() + s.readingSecondsRemaining * 1000);
        } else if (s.status === 'writing') {
          setPhase('writing');
          // A session resumed in the writing phase has already begun on the
          // server — don't let the transition fire begin-writing again.
          beganWritingRef.current = true;
          // The server's remaining seconds, so a wrong clock on this device cannot end the attempt early.
          setWritingDeadlineMs(Date.now() + s.writingSecondsRemaining * 1000);
          startedAtRef.current = s.readingPhaseEndedAt ? new Date(s.readingPhaseEndedAt).getTime() : Date.now();
        }
        else setPhase('completed');
        if (s.scenarioId) {
          const sc = await getWritingScenario(s.scenarioId).catch(() => null);
          if (sc) setScenario(sc);
          // Saved Case Notes highlights persist per (user, scenario) across attempts.
          const hl = await getWritingHighlights(s.scenarioId).catch(() => null);
          if (hl?.highlightsJson && !cancelled) {
            const parsed = parseHighlights(hl.highlightsJson);
            setPdfHighlights(parsed);
            lastSavedHighlightsRef.current = serializeHighlights(parsed);
          }
        }
        if (s.status === 'submitted' && s.id) {
          router.replace(`/writing/mocks/session/${encodeURIComponent(s.id)}/results`);
        }
      })
      .catch((err) => {
        if (cancelled) return;
        setError(err instanceof Error ? err.message : t('writing.mocks.session.error.load'));
      });
    return () => {
      cancelled = true;
    };
  }, [sessionId, router, t]);

  // The focus header's Back/Dashboard confirm for the whole writing phase —
  // leaving a strict mock mid-letter abandons the attempt.
  useFocusExitGuard({
    live: phase === 'writing',
    description: 'This is a timed mock letter. Your draft is saved and the clock keeps running, but the attempt only counts when you submit it.',
  });

  // Confirm on browser close/back while in writing phase (strict mode).
  useEffect(() => {
    if (phase !== 'writing') return;
    const handler = (e: BeforeUnloadEvent) => {
      e.preventDefault();
      e.returnValue = '';
    };
    window.addEventListener('beforeunload', handler);
    return () => window.removeEventListener('beforeunload', handler);
  }, [phase]);

  // Restore this session's draft (server + this device). A draft saved before
  // the session started belongs to an earlier mock of the same task and is
  // never restored into a fresh strict mock. A failed load is a Retry state.
  const loadedSessionId = session?.id;
  const sessionScenarioId = session?.scenarioId;
  const sessionStartedAt = session?.startedAt;
  useEffect(() => {
    if (!loadedSessionId || !sessionScenarioId) return;
    let cancelled = false;
    const started = Date.parse(sessionStartedAt ?? '');
    const isThisSession = (savedAt: number) => !Number.isFinite(started) || savedAt >= started;
    void getWritingDraftV2(sessionScenarioId, 'mock')
      .then((draft) => {
        if (cancelled) return;
        const shadowKey = draftShadowKey(userId, sessionScenarioId, 'mock');
        const active =
          draft && draft.status !== 'submitted' && isThisSession(Date.parse(draft.lastSavedAt)) ? draft : null;
        let shadow = readDraftShadow(shadowKey);
        if (shadow && (draft?.status === 'submitted' || !isThisSession(shadow.savedAt))) {
          clearDraftShadow(shadowKey);
          shadow = null;
        }
        const restored = reconcileDraft(active, shadow);
        const words = restored.wordCount || countLetterWords(restored.text);
        setEditorText(restored.text);
        setContent(restored.text);
        setWordCount(words);
        setBaseline({
          text: restored.text,
          wordCount: words,
          // A fresh session has nothing to save until the learner types.
          serverText: active ? restored.serverText : restored.source === 'device' ? null : '',
          version: active ? restored.version : (draft?.version ?? 0),
          conflict: restored.conflict,
        });
      })
      .catch(() => {
        if (!cancelled) setDraftLoadFailed(true);
      });
    return () => {
      cancelled = true;
    };
  }, [loadedSessionId, sessionScenarioId, sessionStartedAt, userId, draftAttempt]);

  // `auto_saved` invigilation telemetry every 5 s while the letter changes
  // (the draft itself is saved by the sync engine).
  useEffect(() => {
    if (phase !== 'writing') return;
    const timer = window.setInterval(() => {
      if (contentRef.current === lastAutosaveContent.current) return;
      lastAutosaveContent.current = contentRef.current;
      emitEvent('auto_saved', { wordCount: countLetterWords(contentRef.current) });
    }, 5000);
    return () => window.clearInterval(timer);
  }, [phase, emitEvent]);

  // Highlight autosave (reading + writing) — persists Case Notes marks per
  // (user, scenario) so they survive refresh and pre-load on future attempts.
  useEffect(() => {
    const scenarioId = scenario?.id;
    if (!scenarioId || phase === 'completed' || locked) return;
    const json = serializeHighlights(pdfHighlights);
    if (json === lastSavedHighlightsRef.current) return;
    const timer = window.setTimeout(() => {
      lastSavedHighlightsRef.current = json;
      void putWritingHighlights(scenarioId, json).catch(() => {
        /* best-effort */
      });
    }, 800);
    return () => window.clearTimeout(timer);
  }, [pdfHighlights, scenario?.id, phase, locked]);

  // attempt_started + reading_started once on mount (computer mode).
  useEffect(() => {
    emitEvent('attempt_started', { variant: strict ? 'mock' : 'practice' });
    emitEvent('reading_started');
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  // focus_lost on window blur (integrity signal).
  useEffect(() => {
    const onBlur = () => emitEvent('focus_lost');
    window.addEventListener('blur', onBlur);
    return () => window.removeEventListener('blur', onBlur);
  }, [emitEvent]);

  // reading_ended + writing_started on the reading→writing transition.
  const prevPhaseRef = useRef(phase);
  useEffect(() => {
    if (prevPhaseRef.current === 'reading' && phase === 'writing') {
      emitEvent('reading_ended');
      emitEvent('writing_started');
    }
    prevPhaseRef.current = phase;
  }, [phase, emitEvent]);

  const handlePasteBlocked = useCallback(
    (rejectedLength: number) => {
      emitEvent('paste', { blocked: true, rejectedLength });
    },
    [emitEvent],
  );

  // Editor change handler. Updates content + word count and emits a throttled
  // `response_typed` (first keystroke per 10s window) only while writing.
  const handleEditorChange = useCallback(
    (text: string, words: number) => {
      setContent(text);
      setWordCount(words);
      updateDraft(text, words);
      if (phase !== 'writing') return;
      const now = Date.now();
      if (now - lastTypedEventAt.current >= 10_000) {
        lastTypedEventAt.current = now;
        emitEvent('response_typed', { wordCount: words });
      }
    },
    [phase, emitEvent, updateDraft],
  );

  const replaceEditorText = (text: string) => {
    setEditorText(text);
    setEditorKey((key) => key + 1);
    setContent(text);
    setWordCount(countLetterWords(text));
  };

  // Offline submit is blocked: a locally queued submit would not reach the server.
  const canSubmit = phase === 'writing' && !submitting && sync.online;
  const helperText = useMemo(() => {
    if (phase !== 'writing') return t('writing.mocks.session.helper.notStarted');
    if (!sync.online) return t('writing.practice.session.draft.offlineSubmit');
    return t('writing.mocks.session.helper.ready');
  }, [phase, t, sync.online]);

  // Shared submit path. `auto` = true when fired by the writing-timer expiry.
  const finalizeSubmit = useCallback(
    async (auto: boolean) => {
      if (submitting || locked) return;
      setSubmitting(true);
      setError(null);
      emitEvent(auto ? 'timer_expired' : 'submit_clicked', { wordCount, auto });
      try {
        const elapsed = Math.round((Date.now() - startedAtRef.current) / 1000);
        const letter = contentRef.current;
        await submitWritingMock(sessionId, {
          letterContent: letter,
          wordCount,
          timeSpentSeconds: elapsed,
          submitTrigger: auto ? 'timer_expired' : 'manual_confirmed',
        });
        discardDraft();
        // Do NOT navigate: freeze the letter and lock the UI (spec §10/§15).
        setFrozenLetter(letter);
        setLocked(true);
        setPhase('completed');
        emitEvent('attempt_locked');
      } catch (err) {
        const { code, status } = (err ?? {}) as { code?: string; status?: number };
        if (auto && code === 'writing_timer_not_expired') {
          // The server still holds time on this attempt: back to writing with its clock.
          const fresh = await getWritingMockSession(sessionId).catch(() => null);
          timerExpiredRef.current = false;
          setWritingDeadlineMs(Date.now() + Math.max(60, fresh?.writingSecondsRemaining ?? 60) * 1000);
          setPhase('writing');
          return;
        }
        setError(err instanceof Error ? err.message : t('writing.mocks.session.error.submit'));
        // A lost connection must not lose the letter: try again, spaced out, never in a tight loop.
        if (auto && (status === undefined || status === 0 || status === 408 || status === 429 || status >= 500)) {
          window.setTimeout(() => setAutoTry((n) => n + 1), 15_000);
        }
      } finally {
        setSubmitting(false);
      }
    },
    [submitting, locked, sessionId, wordCount, emitEvent, t, discardDraft],
  );

  const confirmSubmit = () => {
    setConfirmSubmitOpen(false);
    if (!canSubmit) return;
    void finalizeSubmit(false);
  };

  // Auto-submit + lock when the writing timer expires (phase → completed).
  // Preserves the strict auto-submit-on-timer guarantee while showing the
  // locked read-only state instead of an immediate redirect.
  useEffect(() => {
    // Waits for the restored letter: a clock already at zero on reopening must not send an empty one.
    if (phase !== 'completed' || locked || submitting || !baseline || !timerExpiredRef.current) return;
    if (autoTriedRef.current === autoTry) return;
    autoTriedRef.current = autoTry;
    void finalizeSubmit(true);
  }, [phase, locked, submitting, baseline, autoTry, finalizeSubmit]);

  const handlePhaseChange = useCallback(async (next: 'reading' | 'writing' | 'completed') => {
    if (next === 'writing') {
      // Idempotent: the timer's onPhaseChange AND the overlay's onAutoClose both
      // fire on the same tick at reading 0:00. Only the first proceeds.
      if (beganWritingRef.current) return;
      beganWritingRef.current = true;
      // Provisional deadline BEFORE flipping phase so the writing countdown never
      // momentarily reads 0:00 during the begin-writing round-trip; corrected
      // from the server response below.
      setWritingDeadlineMs(Date.now() + WRITING_WINDOW_SECONDS * 1000);
      setPhase('writing');
      try {
        const updated = await beginWritingMockWriting(sessionId);
        setSession(updated);
        // Anchor the writing countdown to the server's reading-phase end so it
        // stays accurate across refresh/backgrounding.
        setWritingDeadlineMs(Date.now() + updated.writingSecondsRemaining * 1000);
        startedAtRef.current = updated.readingPhaseEndedAt ? new Date(updated.readingPhaseEndedAt).getTime() : Date.now();
      } catch (err) {
        setError(err instanceof Error ? err.message : t('writing.mocks.session.error.startWriting'));
      }
    } else if (next === 'completed') {
      // Writing timer expired — the completed-phase effect auto-submits + locks.
      timerExpiredRef.current = true;
      setPhase('completed');
    }
  }, [sessionId, t]);

  // Deadline-anchored seconds. Both hooks run unconditionally (rules of hooks);
  // each gated to its active phase so only the live one counts. The null-guarded
  // onZero fires only for a REAL elapsed deadline — never on the 0 a null deadline
  // yields before load or during the begin-writing round-trip — so transitions
  // cannot fire spuriously. WritingTimerV2 is display/beep only.
  const readingSeconds = useDeadlineCountdown(
    phase === 'reading' ? readingDeadlineMs : null,
    { onZero: () => void handlePhaseChange('writing') },
  );
  const writingSeconds = useDeadlineCountdown(
    phase === 'writing' ? writingDeadlineMs : null,
    { onZero: () => void handlePhaseChange('completed') },
  );

  return (
    <>
      <div className="space-y-4 pb-32" aria-busy={!session}>
        <header
          // Sticky controls (owner brief 11 Dec 2026): the countdown, word count
          // and save state stay in view while the letter and case notes scroll,
          // matching the paper desk. `top-0` pins it to the learner main
          // scrollport, which begins below the shell header.
          className="sticky top-0 z-20 flex flex-wrap items-center justify-between gap-3 rounded-2xl border border-border bg-surface/95 p-3 shadow-sm backdrop-blur sm:p-4"
          aria-label={t('writing.mocks.session.controlsLabel')}
          data-testid="writing-mock-session-header"
        >
          <div className="flex items-center gap-3">
            <Award className="h-5 w-5 text-amber-600" aria-hidden="true" />
            <div>
              <p className="eyebrow text-muted">{t('writing.mocks.session.eyebrow')}</p>
              {/* Scenario title is OET-authored English content. */}
              <h1 className="text-base font-bold text-navy" dir="ltr">{scenario?.title ?? t('writing.mocks.session.scenarioLoading')}</h1>
              <div className="mt-1 flex flex-wrap items-center gap-1">
                <Badge variant={strict ? 'warning' : 'info'} size="sm">
                  {strict ? 'Strict mock' : 'Practice mode'}
                </Badge>
                {scenario ? (
                  <>
                    <Badge variant="muted" size="sm">{scenario.letterType}</Badge>
                    <Badge variant="info" size="sm" className="capitalize">{scenario.profession}</Badge>
                  </>
                ) : null}
                {strict ? (
                  // Exam-fidelity disclosure (spec §20): make the strict
                  // constraints explicit so learners know what is withheld.
                  <span className="text-2xs font-medium text-muted">
                    No spellcheck · no hints · no model answer
                  </span>
                ) : (
                  <span className="text-2xs font-medium text-muted">
                    Spellcheck on · not exam-timed pressure
                  </span>
                )}
              </div>
            </div>
          </div>
          <div className="flex items-center gap-4">
            {baseline && !locked ? <DraftSaveStatus state={sync.state} /> : null}
            <WordCounter count={wordCount} target={{ min: 180, max: 220 }} ariaLabelPrefix="Letter length" />
            <WritingTimerV2
              phase={phase}
              readingSecondsRemaining={readingSeconds}
              writingSecondsRemaining={writingSeconds}
              strict
            />
          </div>
        </header>

        {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

        <DraftConflictNotice
          conflict={sync.conflict !== null}
          previousText={previousText}
          onKeepThis={sync.keepLocal}
          onUseOther={() => {
            setPreviousText(contentRef.current);
            replaceEditorText(sync.takeServer());
          }}
          onRestorePrevious={() => {
            if (previousText === null) return;
            replaceEditorText(previousText);
            updateDraft(previousText, countLetterWords(previousText));
            setPreviousText(null);
          }}
          onDismissPrevious={() => setPreviousText(null)}
        />

        <WritingPaneSwitch
          // Once the letter is locked the result actions live in the letter panel, so it always shows.
          value={locked ? 'letter' : pane}
          onChange={setPane}
          notesLabel={t('writing.mocks.session.caseNotesLabel')}
          letterLabel={t('writing.mocks.session.editorLabel')}
        />

        <div className="grid gap-4 lg:grid-cols-2">
          <section
            id="writing-pane-notes"
            role="tabpanel"
            aria-label={t('writing.mocks.session.caseNotesLabel')}
            className={`min-h-[60dvh] overflow-hidden rounded-2xl border border-border bg-surface lg:h-[calc(100dvh-15rem)] lg:min-h-[28rem]${pane === 'notes' && !locked ? '' : ' max-lg:hidden'}`}
            // Case notes are OET-authored English content (spec §32) — force LTR.
            dir="ltr"
          >
            <WritingStimulus
              scenario={scenario}
              locked={phase === 'reading'}
              title={scenario?.title ?? undefined}
              highlights={pdfHighlights}
              onHighlightsChange={setPdfHighlights}
            />
          </section>

          <section
            id="writing-pane-letter"
            role="tabpanel"
            aria-label={t('writing.mocks.session.editorLabel')}
            className={`flex flex-col gap-3 rounded-2xl border border-border bg-surface p-4 lg:h-[calc(100dvh-15rem)] lg:min-h-[28rem] lg:overflow-hidden${pane === 'letter' || locked ? '' : ' max-lg:hidden'}`}
          >
            {locked ? (
              <div className="flex min-h-[60vh] flex-col lg:min-h-0 lg:flex-1">
                <div
                  role="status"
                  aria-live="polite"
                  className="mb-3 flex items-start gap-2 rounded-xl border border-success/40 bg-success/10 px-4 py-3"
                >
                  <Lock className="mt-0.5 h-4 w-4 shrink-0 text-success-strong" aria-hidden="true" />
                  <div>
                    <p className="text-sm font-bold text-navy">{t('writing.paper.answerLockedSubmitted')}</p>
                    <p className="mt-0.5 text-xs text-muted">{releaseExempt ? t('writing.release.finalising') : t('writing.release.notice')}</p>
                    <p className="mt-0.5 text-xs text-muted">
                      Your letter is locked and can no longer be edited.
                    </p>
                  </div>
                </div>
                {/* Frozen, read-only letter. */}
                <div
                  className="flex-1 overflow-y-auto whitespace-pre-wrap rounded-xl border border-border bg-background-light p-4 text-sm leading-7 text-navy"
                  dir="ltr"
                  aria-label="Submitted letter (read-only)"
                >
                  {frozenLetter.trim() ? frozenLetter : 'No letter was written.'}
                </div>
                <Button asChild variant="primary" size="md" className="mt-3 self-start">
                  <Link href={`/writing/mocks/session/${encodeURIComponent(sessionId)}/results`}>
                    Go to results
                  </Link>
                </Button>
              </div>
            ) : draftLoadFailed && !baseline ? (
              <InlineAlert
                variant="error"
                action={
                  <Button
                    size="sm"
                    onClick={() => {
                      setDraftLoadFailed(false);
                      setDraftAttempt((n) => n + 1);
                    }}
                  >
                    {t('writing.practice.session.loadError.retry')}
                  </Button>
                }
              >
                {t('writing.mocks.session.error.load')}
              </InlineAlert>
            ) : !baseline ? (
              <p className="p-4 text-sm text-muted">{t('writing.mocks.session.scenarioLoading')}</p>
            ) : (
              <WritingEditorV2
                key={editorKey}
                mode="mock"
                initialContent={editorText}
                onBlur={() => sync.flush()}
                disabled={phase !== 'writing'}
                blockPaste={strict}
                // Strict mock forces spell-check off; the relaxed practice
                // variant (?practice=1) keeps it on (spec §20.2).
                spellCheck={!strict}
                onPasteBlocked={handlePasteBlocked}
                onChange={handleEditorChange}
                placeholder={phase === 'reading' ? t('writing.mocks.session.editorPlaceholder.reading') : t('writing.mocks.session.editorPlaceholder.writing')}
                inputId="mock-editor"
              />
            )}
          </section>
        </div>

        {!locked ? (
          <SubmitBar
            canSubmit={canSubmit}
            submitLabel={t('writing.mocks.session.submit')}
            onSubmit={() => setConfirmSubmitOpen(true)}
            loading={submitting}
            helperText={helperText}
            pointerOnly
          />
        ) : null}

        <SubmitForGradingDialog
          open={confirmSubmitOpen && phase === 'writing'}
          onCancel={() => setConfirmSubmitOpen(false)}
          onConfirm={confirmSubmit}
        />

        {/* Forced full-screen reading window. Renders only during the reading
            phase; auto-closes into the writing view at 0:00. Never skippable —
            the 5-minute reading window is mandatory on every mock. */}
        <WritingReadingWindowOverlay
          open={phase === 'reading' && !!session}
          scenario={scenario}
          secondsRemaining={readingSeconds}
          totalSeconds={scenario?.readingTimeSeconds ?? 300}
          allowSkip={false}
          onAutoClose={() => void handlePhaseChange('writing')}
          title={scenario?.title ?? undefined}
          highlights={pdfHighlights}
          onHighlightsChange={setPdfHighlights}
        />
      </div>
    </>
  );
}

export default function WritingMockSessionPage() {
  // useSearchParams requires a Suspense boundary in the App Router.
  return (
    <Suspense fallback={null}>
      <WritingMockSessionInner />
    </Suspense>
  );
}
