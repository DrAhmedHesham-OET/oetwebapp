'use client';

import Link from 'next/link';
import { useParams, useRouter } from 'next/navigation';
import { useCallback, useEffect, useState } from 'react';
import { ClipboardList } from 'lucide-react';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain/learner-surface';
import { CandidateEquipmentCheck } from '@/components/mock-exams/candidate-equipment-check';
import { FeedbackBlock } from '@/components/mock-exams/candidate-feedback-block';
import { CandidateMentorBooking } from '@/components/mock-exams/candidate-mentor-booking';
import {
  CandidateRoutePicker,
  COMPONENT_LABEL,
  ROUTE_LABEL,
  SECTION_STATE_LABEL,
  SITTING_STATE_LABEL,
  errorText,
} from '@/components/mock-exams/candidate-mock-ui';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { ErrorState } from '@/components/ui/empty-error';
import { Modal } from '@/components/ui/modal';
import { Skeleton } from '@/components/ui/skeleton';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import {
  cancelMockExamSitting,
  changeMockExamRoutes,
  fetchMockExamCatalogue,
  fetchMockExamPolicy,
  fetchMockExamSitting,
  launchMockExamComponent,
  startMockExamSitting,
  startMockExamVirtualSpeaking,
  type MockExamBalance,
  type MockExamPolicy,
  type MockExamSection,
  type MockExamSitting,
  type MockExamSpeakingRoute,
  type MockExamWritingRoute,
} from '@/lib/api/mock-exams';
import { readServerClockOffsetMs } from '@/lib/server-clock';

const POLLED_STATES = ['in_progress', 'awaiting_speaking', 'awaiting_results'];
const EQUIPMENT_VALID_MS = 2 * 60 * 60 * 1000;

function remaining(ms: number): string {
  const total = Math.max(0, Math.floor(ms / 1000));
  const h = Math.floor(total / 3600);
  const m = Math.floor((total % 3600) / 60);
  const s = total % 60;
  return `${h > 0 ? `${h}:` : ''}${String(m).padStart(h > 0 ? 2 : 1, '0')}:${String(s).padStart(2, '0')}`;
}

/** Progress-timeline label for one part (close-out brief 8 Dec 2026): Score ready / Pending / Booked, never a zero. */
function timelineStep(section: MockExamSection, sitting: MockExamSitting): { label: string; variant: 'success' | 'info' | 'danger' | 'muted' } {
  if (section.state === 'scored') return section.scoreReleased ? { label: 'Score ready', variant: 'success' } : { label: 'Submitted', variant: 'info' };
  if (section.state === 'assessing') return { label: 'Pending', variant: 'info' };
  if (section.state === 'forfeited' || section.state === 'not_completed') return { label: SECTION_STATE_LABEL[section.state], variant: 'danger' };
  if (section.component === 'speaking' && section.route === 'mentor' && sitting.booking?.status === 'confirmed') return { label: 'Booked', variant: 'info' };
  return { label: SECTION_STATE_LABEL[section.state], variant: section.state === 'in_progress' ? 'info' : 'muted' };
}

/** One Full Mock sitting: choices and equipment check before the start, then the ordered parts, Speaking and the result link. */
export default function MockExamSittingPage() {
  const params = useParams<{ id: string }>();
  const id = typeof params?.id === 'string' ? params.id : '';
  const router = useRouter();
  const { format } = useLearnerTimeZone();
  const [sitting, setSitting] = useState<MockExamSitting | null>(null);
  const [offset, setOffset] = useState(0);
  const [policy, setPolicy] = useState<MockExamPolicy | null>(null);
  const [balances, setBalances] = useState<MockExamBalance[] | undefined>(undefined);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [busy, setBusy] = useState<string | null>(null);
  const [now, setNow] = useState(() => Date.now());
  const [writingRoute, setWritingRoute] = useState<MockExamWritingRoute | null>(null);
  const [speakingRoute, setSpeakingRoute] = useState<MockExamSpeakingRoute | null>(null);
  const [startOpen, setStartOpen] = useState(false);
  const [cancelOpen, setCancelOpen] = useState(false);

  const apply = useCallback((next: MockExamSitting) => {
    setSitting(next);
    setOffset(readServerClockOffsetMs(next.serverNow));
    setWritingRoute(next.writingRoute);
    setSpeakingRoute(next.speakingRoute);
  }, []);

  const refresh = useCallback(async () => {
    if (!id) return;
    try {
      apply(await fetchMockExamSitting(id));
      setLoadError(null);
    } catch (err) {
      setLoadError(errorText(err, 'This Mock could not be loaded.'));
    }
  }, [apply, id]);

  useEffect(() => {
    void refresh();
    fetchMockExamPolicy().then(setPolicy).catch(() => undefined);
    fetchMockExamCatalogue().then((c) => setBalances(c.balances)).catch(() => undefined);
  }, [refresh]);

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  const polling = sitting ? POLLED_STATES.includes(sitting.state) : false;
  useEffect(() => {
    if (!polling) return;
    const timer = window.setInterval(() => void refresh(), 20_000);
    return () => window.clearInterval(timer);
  }, [polling, refresh]);

  const run = async (key: string, action: () => Promise<void>) => {
    setBusy(key);
    setActionError(null);
    try {
      await action();
    } catch (err) {
      setActionError(errorText(err, 'That did not work. Please try again.'));
    } finally {
      setBusy(null);
    }
  };

  if (loadError && !sitting) return <ErrorState message={loadError} onRetry={() => void refresh()} />;
  if (!sitting) {
    return (
      <div className="space-y-4">
        <Skeleton className="h-32 w-full" />
        <Skeleton className="h-48 w-full" />
      </div>
    );
  }

  const serverNow = now + offset; // the 1 s tick, corrected to the server clock
  const sections = [...sitting.sections].sort((a, b) => a.order - b.order);
  const speakingSection = sections.find((s) => s.component === 'speaking');
  const equipmentFresh = sitting.equipmentCheckedAt != null && serverNow - Date.parse(sitting.equipmentCheckedAt) < EQUIPMENT_VALID_MS;
  const routesChanged = writingRoute !== sitting.writingRoute || speakingRoute !== sitting.speakingRoute;
  const active = ['selected', ...POLLED_STATES].includes(sitting.state);

  const open = (section: MockExamSection) =>
    run(`open-${section.component}`, async () => {
      if (section.component === 'listening' || section.component === 'reading') {
        router.push((await launchMockExamComponent(sitting.id, section.component)).launchRoute);
      } else if (section.component === 'writing') {
        router.push(`/mock-exams/sittings/${encodeURIComponent(sitting.id)}/writing`);
      } else {
        router.push((await startMockExamVirtualSpeaking(sitting.id)).launchRoute);
      }
    });

  const canOpen = (section: MockExamSection) => {
    if (!['ready', 'in_progress'].includes(section.state)) return false;
    if (section.component === 'speaking') return section.route === 'virtual' && sitting.state === 'awaiting_speaking';
    return sitting.state === 'in_progress';
  };

  return (
    <div className="space-y-6">
      <Link href="/mock-exams" className="text-sm font-semibold text-primary hover:underline">
        Back to Mock Exams
      </Link>
      <LearnerPageHero
        title={`Full Mock ${sitting.reference}`}
        description={`Writing: ${ROUTE_LABEL[sitting.writingRoute]} · Speaking: ${ROUTE_LABEL[sitting.speakingRoute]}`}
        icon={ClipboardList}
      />
      <div className="flex items-center gap-2">
        <Badge variant="info">{SITTING_STATE_LABEL[sitting.state]}</Badge>
        {sitting.state === 'selected' && sitting.startBy ? <span className="text-sm text-muted">Start by {format(sitting.startBy)}</span> : null}
      </div>

      {actionError ? <InlineAlert variant="error">{actionError}</InlineAlert> : null}

      {sitting.state === 'invalidated' ? <InlineAlert variant="warning">{sitting.invalidationNote}</InlineAlert> : null}
      {sitting.state === 'cancelled' ? <InlineAlert variant="info">This Mock was cancelled.</InlineAlert> : null}
      {sitting.state === 'published' || sitting.state === 'incomplete' ? (
        <Card padding="md" className="flex flex-wrap items-center justify-between gap-3">
          <p className="text-sm text-navy">
            {sitting.state === 'published' ? 'Your Mock results are ready.' : 'This Mock ended incomplete. Your summary is ready.'}
          </p>
          <Button asChild size="sm">
            <Link href={`/mock-exams/results/${encodeURIComponent(sitting.id)}`}>View your Mock result</Link>
          </Button>
        </Card>
      ) : null}

      {sitting.state === 'selected' && policy && writingRoute && speakingRoute ? (
        <>
          <section className="space-y-3">
            <LearnerSurfaceSectionHeader title="Your choices" description="You can change these until you start the timed exam." />
            <Card padding="lg" className="space-y-4">
              <CandidateRoutePicker
                policy={policy}
                balances={balances}
                writingRoute={writingRoute}
                speakingRoute={speakingRoute}
                onWritingChange={setWritingRoute}
                onSpeakingChange={setSpeakingRoute}
              />
              <p className="text-xs text-muted">
                Need an upgrade? <Link href="/mock-exams" className="font-semibold text-primary hover:underline">Add it on the Mock Exams page</Link>.
              </p>
              <div className="flex flex-wrap gap-2">
                <Button
                  disabled={!routesChanged || busy !== null}
                  loading={busy === 'routes'}
                  onClick={() => void run('routes', async () => apply(await changeMockExamRoutes(sitting.id, writingRoute, speakingRoute)))}
                >
                  Save changes
                </Button>
                <Button variant="ghost" disabled={busy !== null} onClick={() => setCancelOpen(true)}>
                  Cancel this Mock
                </Button>
              </div>
            </Card>
          </section>

          <section className="space-y-3">
            <LearnerSurfaceSectionHeader
              title="Equipment check"
              description={equipmentFresh ? `Passed at ${format(sitting.equipmentCheckedAt)}. You can run it again.` : 'Required within 2 hours before you start.'}
            />
            <Card padding="lg">
              <CandidateEquipmentCheck sittingId={sitting.id} micRequired={sitting.speakingRoute === 'virtual'} onPassed={() => void refresh()} />
            </Card>
          </section>
        </>
      ) : null}

      {sitting.speakingRoute === 'mentor' && policy && (active || sitting.booking) ? (
        <section className="space-y-3">
          <LearnerSurfaceSectionHeader title="Real Speaking Mentor appointment" />
          <Card padding="lg">
            <CandidateMentorBooking sitting={sitting} policy={policy} onChanged={apply} />
          </Card>
        </section>
      ) : null}

      {sitting.state === 'selected' ? (
        <Card padding="lg" className="space-y-3">
          <p className="text-sm text-navy">
            {equipmentFresh ? 'When you are ready, start the timed exam.' : 'Complete the equipment check before you start.'}
          </p>
          <Button disabled={!equipmentFresh || routesChanged || busy !== null} onClick={() => setStartOpen(true)}>
            Start the timed Mock
          </Button>
          {routesChanged ? <p className="text-xs text-muted">Save or undo your changed choices first.</p> : null}
        </Card>
      ) : null}

      {sitting.state === 'awaiting_speaking' && speakingSection?.route === 'virtual' && canOpen(speakingSection) ? (
        <Card padding="lg" className="space-y-3 border-primary/40">
          <p className="text-base font-semibold text-navy">Next: Speaking with the Live Virtual Patient</p>
          <p className="text-sm text-navy">
            Listening, Reading and Writing are submitted. Go straight on to Speaking (two role-plays). Your scores appear after Speaking.
          </p>
          <Button loading={busy === 'open-speaking'} disabled={busy !== null} onClick={() => void open(speakingSection)}>
            {speakingSection.state === 'in_progress' ? 'Continue Speaking' : 'Start Speaking now'}
          </Button>
        </Card>
      ) : null}

      {sitting.state !== 'selected' && sitting.state !== 'cancelled' ? (
        <section className="space-y-3">
          <LearnerSurfaceSectionHeader
            title="Your Mock parts"
            description="Each part opens in order. No score is shown during the timed exam; each score appears as soon as that part is assessed, and answers open when the whole Mock is complete. These are practice Mock scores, not official OET results."
          />
          <ol className="flex flex-wrap items-center gap-2" aria-label="Mock progress">
            {sections.map((section, index) => {
              const step = timelineStep(section, sitting);
              return (
                <li key={section.component} className="flex items-center gap-2">
                  {index > 0 ? <span aria-hidden="true" className="text-muted">→</span> : null}
                  <span className="text-sm font-semibold text-navy">{COMPONENT_LABEL[section.component]}</span>
                  <Badge variant={step.variant}>{step.label}</Badge>
                </li>
              );
            })}
          </ol>
          <ul className="space-y-2">
            {sections.map((section) => {
              const deadline = section.deadlineAt ? Date.parse(section.deadlineAt) : null;
              return (
                <li key={section.component}>
                  <Card padding="md" className="space-y-2">
                    <div className="flex flex-wrap items-center justify-between gap-3">
                      <div>
                        <p className="font-semibold text-navy">
                          {section.order}. {COMPONENT_LABEL[section.component]}
                          {section.component === 'writing' || section.component === 'speaking' ? (
                            <span className="font-normal text-muted"> · {ROUTE_LABEL[section.route] ?? section.route}</span>
                          ) : null}
                        </p>
                        {section.state === 'in_progress' && deadline ? (
                          <p className="text-sm text-navy tabular-nums">Time left: {remaining(deadline - serverNow)}</p>
                        ) : null}
                        {section.submittedAt ? <p className="text-xs text-muted">Submitted {format(section.submittedAt)}</p> : null}
                        {section.component === 'speaking' && section.route === 'mentor' && (section.state === 'locked' || section.state === 'ready') ? (
                          <p className="text-xs text-muted">
                            {sitting.booking?.status === 'confirmed'
                              ? `Booked: ${format(sitting.booking.startUtc, 'dateTimeZone')}`
                              : 'Not booked yet. Book your appointment in the Real Speaking Mentor section.'}
                          </p>
                        ) : null}
                      </div>
                      <div className="flex items-center gap-2">
                        <Badge variant={section.state === 'scored' ? 'success' : section.state === 'not_completed' || section.state === 'forfeited' ? 'danger' : 'muted'}>
                          {SECTION_STATE_LABEL[section.state]}
                        </Badge>
                        {canOpen(section) ? (
                          <Button size="sm" loading={busy === `open-${section.component}`} disabled={busy !== null} onClick={() => void open(section)}>
                            {section.state === 'in_progress' ? 'Continue' : 'Open'}
                          </Button>
                        ) : null}
                      </div>
                    </div>
                    {section.state === 'assessing' ? (
                      <p className="text-sm text-navy">
                        {section.component === 'writing' ? 'Your letter is being assessed.' : 'Your Speaking is being assessed.'}
                        {section.assessmentDueAt ? ` Expected by ${format(section.assessmentDueAt)}.` : ''}
                        {section.overdue ? (
                          <span className="block text-xs text-warning-strong">
                            This is taking longer than expected. It is being followed up; you do not need to do anything.
                          </span>
                        ) : null}
                      </p>
                    ) : null}
                    {section.notCompletedReason ? <p className="text-xs text-muted">{section.notCompletedReason}</p> : null}
                    {section.scoreReleased && section.scaledScore != null ? (
                      <p className="text-sm font-semibold text-navy tabular-nums">
                        {section.component === 'writing' ? 'Writing Assessment Score' : section.component === 'speaking' ? 'Speaking Assessment Score' : 'Score'}:{' '}
                        {section.scaledScore}/500{section.grade ? ` (${section.grade})` : ''}
                        {section.rawScore != null && section.rawMax != null ? ` · ${section.rawScore}/${section.rawMax}` : ''}
                      </p>
                    ) : null}
                    {section.feedback ? (
                      <FeedbackBlock
                        title={`${section.component === 'writing' ? 'Writing' : 'Speaking'} feedback (${ROUTE_LABEL[section.route] ?? section.route})`}
                        feedback={section.feedback}
                      />
                    ) : null}
                  </Card>
                </li>
              );
            })}
          </ul>
          {speakingSection?.route === 'virtual' && sitting.state === 'in_progress' ? (
            <p className="text-xs text-muted">Speaking opens after Listening, Reading and Writing are submitted.</p>
          ) : null}
        </section>
      ) : null}

      <Modal open={startOpen} onClose={() => setStartOpen(false)} title="Start the timed Mock?" size="md">
        <div className="space-y-4 text-sm text-navy">
          <ul className="list-disc space-y-1 ps-5">
            <li>You have one attempt only.</li>
            <li>Timers keep running once a part has started, even if you close the page.</li>
            <li>Each part is submitted automatically when its time ends.</li>
            <li>No score is shown during the timed exam. Each score appears once that part is assessed; answers open only when the whole Mock is complete.</li>
            <li>SAMI and coaching are not available during the exam.</li>
          </ul>
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="ghost" onClick={() => setStartOpen(false)} disabled={busy !== null}>Not yet</Button>
            <Button
              loading={busy === 'start'}
              disabled={busy !== null}
              onClick={() =>
                void run('start', async () => {
                  apply(await startMockExamSitting(sitting.id));
                  setStartOpen(false);
                })
              }
            >
              Start now
            </Button>
          </div>
          {actionError ? <InlineAlert variant="error">{actionError}</InlineAlert> : null}
        </div>
      </Modal>

      <Modal open={cancelOpen} onClose={() => setCancelOpen(false)} title="Cancel this Mock?" size="sm">
        <div className="space-y-4 text-sm text-navy">
          <p>This Mock has not started. If you cancel it, the Full Mock and any upgrade it reserved go back to your balance.</p>
          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="ghost" onClick={() => setCancelOpen(false)} disabled={busy !== null}>Keep it</Button>
            <Button
              variant="destructive"
              loading={busy === 'cancel'}
              disabled={busy !== null}
              onClick={() =>
                void run('cancel', async () => {
                  await cancelMockExamSitting(sitting.id);
                  router.push('/mock-exams');
                })
              }
            >
              Cancel Mock
            </Button>
          </div>
          {actionError ? <InlineAlert variant="error">{actionError}</InlineAlert> : null}
        </div>
      </Modal>
    </div>
  );
}
