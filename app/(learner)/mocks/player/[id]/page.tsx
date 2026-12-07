'use client';

import { useEffect, useMemo, useState, useCallback } from 'react';
import { useParams, useRouter, useSearchParams } from 'next/navigation';
import { ArrowLeft, CheckCircle2, Clock, FileText, PlayCircle, ShieldCheck } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Skeleton } from '@/components/ui/skeleton';
import { Modal } from '@/components/ui/modal';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain';
import { WebcamCheckPanel } from '@/components/webcam-check-panel';
import { ListeningStrictLayer } from '@/components/domain/mock-player/ListeningStrictLayer';
import { PartAStrictTimer } from '@/components/domain/mock-player/PartAStrictTimer';
import { analytics } from '@/lib/analytics';
import { completeMockSection, fetchMockSession, startMockSection, submitMockSession } from '@/lib/api';
import type { MockSession } from '@/lib/mock-data';
import {
  MOCK_REVIEW_RELEASE_STEPS,
  getMockModePolicy,
  getMockSectionPolicy,
  getMockSubmissionReadiness,
  isTeacherMarkedSubtest,
} from '@/lib/mocks/workflow';
import { useMockProctoring } from '@/lib/hooks/use-mock-proctoring';
import { useFullscreenGuard } from '@/hooks/use-fullscreen-guard';
import { usePasteExempt } from '@/lib/paste-exempt';

type PreflightKind = 'camera';
const preflightStorageKey = (kind: PreflightKind, sessionId: string, sectionId: string) =>
  `mock-preflight:${kind}:${sessionId}:${sectionId}`;

export default function MockPlayerPage() {
  const params = useParams<{ id: string }>();
  const searchParams = useSearchParams();
  const router = useRouter();
  const sessionId = params?.id;
  const selectedSectionId = searchParams?.get('section') ?? null;

  const [session, setSession] = useState<MockSession | null>(null);
  const [loading, setLoading] = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [launchingSectionId, setLaunchingSectionId] = useState<string | null>(null);
  const [completingSectionId, setCompletingSectionId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);

  useEffect(() => {
    if (!sessionId) return;
    analytics.track('content_view', { page: 'mock-player', sessionId });
    fetchMockSession(sessionId)
      .then((value) => {
        // A Mock Examination Centre attempt has no practice player: the API points it at its sitting page.
        if (value.resumeRoute?.startsWith('/mock-exams/')) {
          router.replace(value.resumeRoute);
          return;
        }
        setSession(value);
      })
      .catch((err) => setError(err instanceof Error ? err.message : 'Could not load this mock session.'))
      .finally(() => setLoading(false));
  }, [router, sessionId]);

  const selectedSection = useMemo(
    () => session?.sectionStates.find((section) => section.id === selectedSectionId) ?? session?.sectionStates[0] ?? null,
    [selectedSectionId, session],
  );
  const modePolicy = session ? getMockModePolicy(session.config.mode) : null;
  const selectedSectionPolicy = session && selectedSection ? getMockSectionPolicy(selectedSection.subtest, session.config.mode) : null;
  const submissionReadiness = session ? getMockSubmissionReadiness(session) : null;
  const pasteExempt = usePasteExempt();
  const proctoring = useMockProctoring({
    attemptId: session?.sessionId ?? null,
    sectionAttemptId: selectedSection?.sectionAttemptId ?? selectedSection?.id ?? null,
    enabled: Boolean(session && (session.config.mode === 'exam' || session.config.strictness === 'exam' || session.config.strictness === 'final_readiness')),
    blockPaste: Boolean(session && session.config.strictness !== 'learning') && !pasteExempt,
  });

  // Pre-flight webcam gate per section, keyed by sessionId + sectionId. Strict
  // exam sections require a webcam proctoring check — a hard block that keeps
  // the launch button disabled until the gate emits a passing event. State is
  // mirrored to sessionStorage so a remount inside the same browser tab does
  // not force the learner to redo the check.
  const [cameraCheckPassed, setCameraCheckPassed] = useState<Record<string, boolean>>({});

  useEffect(() => {
    if (!session || typeof window === 'undefined') return;
    try {
      const nextCamera: Record<string, boolean> = {};
      let hasCamera = false;
      for (const section of session.sectionStates) {
        if (window.sessionStorage.getItem(preflightStorageKey('camera', session.sessionId, section.id)) === '1') {
          nextCamera[section.id] = true;
          hasCamera = true;
        }
      }
      // Only seed state when sessionStorage actually has a prior pass — avoids
      // an unnecessary re-render after fetch resolves, which would otherwise
      // race with user-event pointer sequences in tests and the player UI.
      if (hasCamera) setCameraCheckPassed((prev) => ({ ...prev, ...nextCamera }));
    } catch {
      // sessionStorage may be unavailable in private mode; gates simply require redo.
    }
  }, [session]);

  const recordPreflightPass = useCallback(
    (kind: PreflightKind, sectionId: string) => {
      if (!session || typeof window === 'undefined') return;
      try {
        window.sessionStorage.setItem(preflightStorageKey(kind, session.sessionId, sectionId), '1');
      } catch {
        // ignore quota/private-mode errors
      }
    },
    [session],
  );

  const isStrictExamLaunch = Boolean(session && (session.config.mode === 'exam' || session.config.strictness === 'exam' || session.config.strictness === 'final_readiness'));
  const handleCameraCheckComplete = useCallback(() => {
    if (!selectedSection || !isStrictExamLaunch) return;
    setCameraCheckPassed((prev) => ({ ...prev, [selectedSection.id]: true }));
    recordPreflightPass('camera', selectedSection.id);
    proctoring.report('cam_check_passed', {
      metadata: { sectionId: selectedSection.id, subtest: selectedSection.subtest },
    });
  }, [selectedSection, isStrictExamLaunch, recordPreflightPass, proctoring]);

  const handleCameraCheckFail = useCallback(
    (reason: 'denied' | 'unavailable' | 'browser_unsupported') => {
      if (!selectedSection || !isStrictExamLaunch) return;
      proctoring.report('cam_check_failed', {
        severity: 'warning',
        metadata: { sectionId: selectedSection.id, subtest: selectedSection.subtest, reason },
      });
    },
    [selectedSection, isStrictExamLaunch, proctoring],
  );

  const requiresCameraGate = Boolean(selectedSection && isStrictExamLaunch);
  const cameraGateSatisfied = !requiresCameraGate || Boolean(selectedSection && cameraCheckPassed[selectedSection.id]);
  const canLaunchSelectedSection = Boolean(selectedSection) && cameraGateSatisfied;

  const requestFullscreenIfStrict = async () => {
    if (!isStrictExamLaunch || typeof document === 'undefined') return true;
    if (document.fullscreenElement) return true;
    const target = document.documentElement as HTMLElement & { requestFullscreen?: () => Promise<void> };
    if (!target.requestFullscreen) {
      proctoring.report('fullscreen_exit', {
        severity: 'warning',
        metadata: { reason: 'browser_unsupported', sectionId: selectedSection?.id },
      });
      return true;
    }
    try {
      await target.requestFullscreen();
      return true;
    } catch {
      setError('Fullscreen could not be started. Enable fullscreen to continue with this strict mock section.');
      return false;
    }
  };

  const isReadingPartA = selectedSection?.subtest === 'reading' && (selectedSection.partGroup === 'a' || /part\s*a/i.test(selectedSection.title));

  const handleSubmit = async () => {
    if (!session) return;
    const readiness = getMockSubmissionReadiness(session);
    if (!readiness.canSubmit) {
      setError(readiness.message);
      return;
    }
    setSubmitting(true);
    setError(null);
    setSuccess(null);
    try {
      await submitMockSession(session.sessionId);
      setSuccess('Mock submitted. The report is being generated.');
      const refreshed = await fetchMockSession(session.sessionId);
      setSession(refreshed);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not submit this mock yet.');
    } finally {
      setSubmitting(false);
    }
  };

  const refreshSession = async () => {
    if (!session) return null;
    const refreshed = await fetchMockSession(session.sessionId);
    setSession(refreshed);
    return refreshed;
  };

  const handleLaunchSection = async () => {
    if (!session || !selectedSection) return;
    if (requiresCameraGate && !cameraCheckPassed[selectedSection.id]) {
      setError('Complete the webcam check before launching this strict mock section.');
      return;
    }
    if (!(await requestFullscreenIfStrict())) {
      return;
    }
    setLaunchingSectionId(selectedSection.id);
    setError(null);
    try {
      const started = await startMockSection(session.sessionId, selectedSection.id, {
        // Tell the server the client-side proctoring preflight actually ran —
        // strict sections started without this are flagged on the integrity summary.
        preflight: cameraCheckPassed[selectedSection.id] ? 'passed' : 'not_required',
      });
      await refreshSession();
      router.push(started.launchRoute);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not start this section.');
    } finally {
      setLaunchingSectionId(null);
    }
  };

  const handleCompleteSection = async () => {
    if (!session || !selectedSection) return;
    setCompletingSectionId(selectedSection.id);
    setError(null);
    setSuccess(null);
    try {
      await completeMockSection(session.sessionId, selectedSection.id, {
        evidence: { source: 'mock_player_confirmation', completedAt: new Date().toISOString() },
      });
      await refreshSession();
      setSuccess(`${selectedSection.title} recorded as completed.`);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not complete this section.');
    } finally {
      setCompletingSectionId(null);
    }
  };

  const handleReportAudioIssue = async () => {
    proctoring.report('audio_issue_reported', {
      severity: 'warning',
      metadata: { sectionId: selectedSection?.id, subtest: selectedSection?.subtest, source: 'mock_player_button' },
    });
    await proctoring.flush();
    setSuccess('Audio issue recorded for tutor/admin review. You can continue; proctoring signals never block submission automatically.');
  };

  return (
    <>
      <div className="space-y-5 sm:space-y-8">
        <Button variant="ghost" className="gap-2" onClick={() => router.push('/mocks')}>
          <ArrowLeft className="h-4 w-4" />
          Back to mock center
        </Button>

        {loading ? (
          <div className="space-y-4">
            {[1, 2, 3].map((item) => <Skeleton key={item} className="h-40 rounded-surface" />)}
          </div>
        ) : null}

        {!loading && error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
        {!loading && success ? <InlineAlert variant="success">{success}</InlineAlert> : null}

        {!loading && session ? (
          <>
            <LearnerPageHero
              eyebrow="Mock Flow"
              icon={FileText}
              accent="navy"
              title={session.config.title}
              description="Your mock setup (exam mode, timer, and review selection) stays in effect throughout."
              highlights={[
                { icon: FileText, label: 'Profession', value: session.config.profession },
                { icon: Clock, label: 'Mode', value: session.config.mode === 'exam' ? 'Exam simulation' : 'Practice simulation' },
                { icon: CheckCircle2, label: 'Delivery', value: session.config.deliveryMode?.replace(/_/g, ' ') ?? 'computer' },
              ]}
            />

            {session.reviewReservation ? (
              <section className="rounded-2xl border border-warning/30 bg-warning/10 p-4 text-sm text-warning-strong">
                <p className="eyebrow">Review reservation</p>
                <p className="mt-1">
                  {session.reviewReservation.pendingCredits} pending / {session.reviewReservation.consumedCredits} consumed / state {session.reviewReservation.state.replace(/_/g, ' ')}
                </p>
              </section>
            ) : null}

            <section className="grid gap-6 lg:grid-cols-[1.1fr_0.9fr]">
              <div className="rounded-2xl border border-border bg-surface p-6 shadow-sm">
                <LearnerSurfaceSectionHeader
                  eyebrow="Section States"
                  title="Every mock section now has a real launch path"
                  description="See the section order, whether tutor review is attached, and where each section starts."
                  className="mb-4"
                />

                <div className="space-y-3">
                  {session.sectionStates.map((section) => (
                    <button
                      key={section.id}
                      onClick={() => router.push(`/mocks/player/${session.sessionId}?section=${section.id}`)}
                      className={`flex w-full items-center justify-between rounded-2xl border p-4 text-left transition-colors ${
                        selectedSection?.id === section.id
                          ? 'border-primary bg-primary/5'
                          : 'border-border bg-surface hover:border-border-hover'
                      }`}
                    >
                      <div>
                        <p className="text-sm font-bold text-navy">{section.title}</p>
                        <p className="mt-1 text-xs text-muted">
                          State: {section.state.replace(/_/g, ' ')} / {section.timeLimitMinutes ?? 'Timed'} min / Review {section.reviewSelected ? 'attached' : 'not attached'}
                        </p>
                      </div>
                      <span className="rounded-full bg-background-light px-3 py-1 eyebrow text-muted">
                        {section.subtest ?? section.id}
                      </span>
                    </button>
                  ))}
                </div>
              </div>

              <div className="rounded-2xl border border-border bg-surface p-6 shadow-sm">
                <LearnerSurfaceSectionHeader
                  eyebrow="Current Launch"
                  title={selectedSection?.title ?? 'Select a section'}
                  description="Track your mock progress before launching each section."
                  className="mb-4"
                />

                {selectedSection ? (
                  <div className="space-y-4">
                    <div className="rounded-2xl border border-border bg-background-light p-4 text-sm text-muted">
                      <p>Strict timer: {session.config.strictTimer ? 'Enabled' : 'Flexible'}</p>
                      <p className="mt-1">Strictness: {session.config.strictness?.replace(/_/g, ' ') ?? session.config.mode}</p>
                      <p className="mt-1">Delivery: {session.config.deliveryMode?.replace(/_/g, ' ') ?? 'computer'}</p>
                      <p className="mt-1">Review attached: {selectedSection.reviewSelected ? 'Yes' : 'No'}</p>
                      <p className="mt-1">Content: {selectedSection.contentPaperTitle ?? selectedSection.contentPaperId ?? 'Published section'}</p>
                      <p className="mt-1 break-all">Launch path: <span className="font-mono text-2xs">{selectedSection.launchRoute}</span></p>
                    </div>

                    {selectedSectionPolicy ? (
                      <div className="rounded-2xl border border-border bg-background-light p-4">
                        <div className="flex flex-wrap items-center gap-2">
                          <Badge variant="info" size="sm">{selectedSectionPolicy.label}</Badge>
                          <Badge variant={session.config.mode === 'exam' ? 'warning' : 'success'} size="sm">
                            {session.config.mode === 'exam' ? 'Strict mock' : 'Practice mock'}
                          </Badge>
                          {isTeacherMarkedSubtest(selectedSection.subtest) ? (
                            <Badge variant={selectedSection.reviewSelected ? 'success' : 'warning'} size="sm">
                              {selectedSection.reviewSelected ? 'Teacher review queued' : 'Teacher review recommended'}
                            </Badge>
                          ) : null}
                        </div>
                        <p className="mt-3 text-sm font-bold text-navy">{selectedSectionPolicy.timing}</p>
                        <p className="mt-1 text-sm leading-6 text-muted">{selectedSectionPolicy.examRule}</p>
                        <p className="mt-1 text-sm leading-6 text-muted">{selectedSectionPolicy.reviewRule}</p>
                        {session.config.mode === 'exam' && modePolicy ? (() => {
                          const lockRules: string[] = [];
                          if (!modePolicy.listeningReplayAllowed) lockRules.push('Audio plays once, no replay');
                          if (!modePolicy.pauseAllowed) lockRules.push('Timer cannot be paused');
                          if (!modePolicy.hintsAllowed) lockRules.push('No hints during attempt');
                          if (!modePolicy.transcriptDuringAttemptAllowed) lockRules.push('Transcript hidden until submission');
                          if (!modePolicy.writingAssistantAllowed) lockRules.push('No grammar assistant in writing');
                          if (!modePolicy.speakingCoachingAllowed) lockRules.push('No coaching during speaking');
                          if (lockRules.length === 0) return null;
                          return (
                            <div className="mt-3 rounded-2xl border border-warning/30 bg-warning/5 p-3">
                              <div className="flex items-center gap-2">
                                <ShieldCheck className="h-4 w-4 text-warning-strong" />
                                <p className="eyebrow text-warning-strong">Active locks:</p>
                              </div>
                              <ul className="mt-2 list-disc space-y-1 pl-5 text-xs leading-5 text-muted">
                                {lockRules.map((rule) => (
                                  <li key={rule}>{rule}</li>
                                ))}
                              </ul>
                            </div>
                          );
                        })() : null}
                      </div>
                    ) : null}

                    {submissionReadiness ? (
                      <InlineAlert variant={submissionReadiness.canSubmit ? 'success' : 'warning'}>
                        {submissionReadiness.completedCount}/{submissionReadiness.totalCount} sections recorded. {submissionReadiness.message}
                      </InlineAlert>
                    ) : null}

                    {requiresCameraGate && selectedSection ? (
                      cameraCheckPassed[selectedSection.id] ? (
                        <InlineAlert variant="success">
                          Webcam check complete for this strict mock section.
                        </InlineAlert>
                      ) : (
                        <WebcamCheckPanel
                          storageKey={preflightStorageKey('camera', session.sessionId, selectedSection.id)}
                          onPassed={handleCameraCheckComplete}
                          onFailed={handleCameraCheckFail}
                          required
                        />
                      )
                    ) : null}

                    {selectedSection.subtest === 'listening' && session.config.mode === 'exam' && modePolicy ? (
                      <ListeningStrictLayer
                        onePlay={!modePolicy.listeningReplayAllowed || selectedSection.noReplay}
                        transcriptHidden={!modePolicy.transcriptDuringAttemptAllowed}
                        pauseAllowed={modePolicy.pauseAllowed}
                        onReportIssue={handleReportAudioIssue}
                      />
                    ) : null}

                    {isReadingPartA && session.config.mode === 'exam' ? (
                      <PartAStrictTimer
                        durationSeconds={selectedSection.readingWindowSeconds ?? 15 * 60}
                        startedAt={selectedSection.startedAt}
                        locked={selectedSection.state === 'completed' || selectedSection.state === 'locked'}
                        onExpire={() => {
                          proctoring.report('network_drop', {
                            severity: 'info',
                            metadata: { source: 'reading_part_a_timer_expired', sectionId: selectedSection.id },
                          });
                        }}
                      />
                    ) : null}

                    <Button
                      fullWidth
                      onClick={handleLaunchSection}
                      loading={launchingSectionId === selectedSection.id}
                      disabled={!canLaunchSelectedSection}
                      title={!cameraGateSatisfied ? 'Complete the webcam check first' : undefined}
                    >
                      <PlayCircle className="h-4 w-4" />
                      Launch section workspace
                    </Button>

                    {selectedSection.subtest === 'listening' ? (
                      <Button variant="secondary" fullWidth onClick={handleReportAudioIssue}>
                        Report audio issue
                      </Button>
                    ) : null}

                    {selectedSection.state !== 'completed' ? (
                      <Button variant="secondary" fullWidth onClick={handleCompleteSection} loading={completingSectionId === selectedSection.id}>
                        <CheckCircle2 className="h-4 w-4" />
                        Record section completion
                      </Button>
                    ) : null}

                    <Button
                      variant="outline"
                      fullWidth
                      onClick={handleSubmit}
                      loading={submitting}
                      disabled={!getMockSubmissionReadiness(session).canSubmit}
                      title={getMockSubmissionReadiness(session).canSubmit ? undefined : getMockSubmissionReadiness(session).message}
                    >
                      Submit mock for report generation
                    </Button>
                    {!getMockSubmissionReadiness(session).canSubmit ? (
                      <p className="text-xs text-muted">{getMockSubmissionReadiness(session).message}</p>
                    ) : null}

                    {session.reportRoute ? (
                      <Button variant="ghost" fullWidth onClick={() => router.push(session.reportRoute!)}>
                        View mock report
                      </Button>
                    ) : (
                      <p className="text-sm text-muted">A report link appears here after submission completes.</p>
                    )}
                  </div>
                ) : (
                  <div className="rounded-2xl border border-border bg-background-light p-4 text-sm text-muted">
                    Select a section to continue.
                  </div>
                )}
              </div>
            </section>

            <section className="rounded-2xl border border-border bg-surface p-6 shadow-sm">
              <LearnerSurfaceSectionHeader
                eyebrow="Why this matters"
                title="The mock setup is now honored end to end"
                description="Your exam mode, timer, and review selection stay visible throughout the mock."
                className="mb-4"
              />
              <div className="grid gap-4 md:grid-cols-3">
                <div className="rounded-2xl border border-border bg-background-light p-4">
                  <p className="eyebrow text-muted">Mode</p>
                  <p className="mt-2 text-sm font-bold text-navy">{session.config.mode === 'exam' ? 'Exam simulation' : 'Practice mode'}</p>
                </div>
                <div className="rounded-2xl border border-border bg-background-light p-4">
                  <p className="eyebrow text-muted">Timer</p>
                  <p className="mt-2 text-sm font-bold text-navy">{session.config.strictTimer ? 'Strict timer active' : 'Flexible timing'}</p>
                </div>
                <div className="rounded-2xl border border-border bg-background-light p-4">
                  <p className="eyebrow text-muted">Review selection</p>
                  <p className="mt-2 text-sm font-bold text-navy">{session.config.reviewSelection.replace(/_/g, ' ')}</p>
                </div>
              </div>
            </section>

            <section className="rounded-2xl border border-border bg-surface p-6 shadow-sm">
              <LearnerSurfaceSectionHeader
                eyebrow="Attempt → Review → Remediation"
                title="Final reports are released in the right order"
                description="Auto-scored sections can appear quickly, while Writing and Speaking wait for teacher review when selected."
                className="mb-4"
              />
              <div className="grid gap-4 lg:grid-cols-[0.85fr_1.15fr]">
                <div className="rounded-2xl border border-border bg-background-light p-4">
                  <div className="flex items-start gap-3">
                    <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-2xl bg-primary/10 text-primary">
                      <ShieldCheck className="h-5 w-5" />
                    </div>
                    <div>
                      <p className="text-sm font-black text-navy">{modePolicy?.label ?? 'Mock workflow policy'}</p>
                      <p className="mt-1 text-sm leading-6 text-muted">{modePolicy?.description}</p>
                    </div>
                  </div>
                </div>
                <ol className="grid gap-3 sm:grid-cols-2">
                  {MOCK_REVIEW_RELEASE_STEPS.map((step, index) => (
                    <li key={step} className="rounded-2xl border border-border bg-background-light p-4">
                      <span className="tile-label text-primary">Step {index + 1}</span>
                      <p className="mt-1 text-sm leading-6 text-navy">{step}</p>
                    </li>
                  ))}
                </ol>
              </div>
            </section>
          </>
        ) : null}
      </div>
    </>
  );
}
