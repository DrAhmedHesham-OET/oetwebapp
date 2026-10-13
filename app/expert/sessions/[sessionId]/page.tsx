'use client';

import { useEffect, useState } from 'react';
import { useParams, useRouter } from 'next/navigation';
import { ArrowLeft, CalendarClock, CircleCheck, ListChecks, MessageCircleQuestion, NotebookPen, Sparkles, Target, TriangleAlert } from 'lucide-react';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { Badge } from '@/components/ui/badge';
import { InlineAlert } from '@/components/ui/alert';
import { Card, CardContent } from '@/components/ui/card';
import { Button } from '@/components/ui/button';
import {
  ExpertRouteFreshnessBadge,
  ExpertRouteHero,
  ExpertRouteSectionHeader,
  ExpertRouteSummaryCard,
  ExpertRouteWorkspace,
} from '@/components/domain/expert-route-surface';
import { fetchLearnerProfile, fetchTutorSessionBrief, isApiError } from '@/lib/api';
import { analytics } from '@/lib/analytics';
import type { LearnerProfileExpanded, TutorSessionBrief } from '@/lib/types/expert';

type AsyncStatus = 'loading' | 'error' | 'success';

function formatSessionTime(value: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  return date.toLocaleString(undefined, { dateStyle: 'full', timeStyle: 'short' });
}

export default function TutorSessionBriefPage() {
  const params = useParams();
  const router = useRouter();
  const rawSessionId = params?.sessionId;
  const sessionId = Array.isArray(rawSessionId) ? rawSessionId[0] ?? '' : rawSessionId ?? '';

  const [brief, setBrief] = useState<TutorSessionBrief | null>(null);
  const [learner, setLearner] = useState<LearnerProfileExpanded | null>(null);
  const [pageStatus, setPageStatus] = useState<AsyncStatus>('loading');
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [reloadToken, setReloadToken] = useState(0);

  useEffect(() => {
    if (!sessionId) return;
    let cancelled = false;
    (async () => {
      try {
        setPageStatus('loading');
        setErrorMessage(null);
        const data = await fetchTutorSessionBrief(sessionId);
        if (cancelled) return;
        setBrief(data);
        setPageStatus('success');
        analytics.track('expert_tutor_session_brief_viewed', { sessionId });
        // The brief itself is learner-name-free by design; the profile adds the
        // name for the hero only and never gates the brief rendering.
        fetchLearnerProfile(data.learner.userId)
          .then((profile) => {
            if (!cancelled) setLearner(profile);
          })
          .catch(() => {
            /* name is decorative — the brief is the substance */
          });
      } catch (error) {
        if (!cancelled) {
          setErrorMessage(isApiError(error) ? error.userMessage : 'Unable to load the session brief right now.');
          setPageStatus('error');
        }
      }
    })();
    return () => {
      cancelled = true;
    };
  }, [sessionId, reloadToken]);

  return (
    <ExpertRouteWorkspace role="main" aria-label="Session brief">
      <div className="space-y-4">
        <Button variant="ghost" className="w-fit pl-0 text-muted" onClick={() => router.push('/expert/sessions')} aria-label="Back to sessions">
          <ArrowLeft className="mr-2 h-4 w-4" /> Sessions
        </Button>

        <AsyncStateWrapper status={pageStatus} onRetry={() => setReloadToken((current) => current + 1)} errorMessage={errorMessage ?? undefined}>
          {brief ? (
            <div className="space-y-6">
              <ExpertRouteHero
                eyebrow="Pre-Session Brief"
                icon={Sparkles}
                accent="primary"
                title={learner?.name ?? `Learner ${brief.learner.userId.slice(0, 8)}`}
                description={`${formatSessionTime(brief.scheduledAt)} · ${brief.durationMinutes} min${brief.subtestFocus ? ` · ${brief.subtestFocus.replace(/_/g, ' ')} focus` : ''}. Everything below is read-only evidence assembled for this session.`}
                highlights={[
                  { icon: Target, label: 'Weak sub-tests', value: String(brief.weakSubtests.length) },
                  { icon: MessageCircleQuestion, label: 'Open questions', value: String(brief.openHandoffs) },
                  {
                    icon: CircleCheck,
                    label: 'Plan adherence',
                    value: brief.adherence?.completionPercent != null ? `${Math.round(brief.adherence.completionPercent)}%` : '—',
                  },
                ]}
                aside={(
                  <div className="space-y-3">
                    <ExpertRouteFreshnessBadge value={brief.generatedAt} />
                    <div className="flex flex-wrap gap-2">
                      {brief.subtestFocus ? <Badge variant="info" className="px-3 py-1 text-sm capitalize">{brief.subtestFocus.replace(/_/g, ' ')}</Badge> : null}
                      <Badge variant="default">Session {brief.sessionId.slice(0, 8)}</Badge>
                    </div>
                  </div>
                )}
              />

              <InlineAlert variant="info" title="Read-only session context">
                This brief is assembled from the learner&apos;s companion evidence for the assigned session. Use it to prepare; record outcomes through the review queue and the post-session note.
              </InlineAlert>

              <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
                <ExpertRouteSummaryCard
                  label="Open Handoffs"
                  value={brief.openHandoffs}
                  hint={brief.openHandoffs === 0 ? 'No open handoffs for this learner.' : 'Open questions or escalations waiting on an answer.'}
                  accent="amber"
                  icon={MessageCircleQuestion}
                />
                <ExpertRouteSummaryCard
                  label="Plan Adherence"
                  value={brief.adherence?.completionPercent != null ? `${Math.round(brief.adherence.completionPercent)}%` : '—'}
                  hint={
                    brief.adherence
                      ? `${brief.adherence.itemsCompleted} of ${brief.adherence.itemsDue} plan items completed in the last ${brief.adherence.windowDays} days.`
                      : 'No active plan window to measure.'
                  }
                  accent="emerald"
                  icon={CircleCheck}
                />
                <ExpertRouteSummaryCard
                  label="Weak Sub-tests"
                  value={brief.weakSubtests.length}
                  hint={brief.weakSubtests.length > 0 ? brief.weakSubtests.map((s) => s.replace(/_/g, ' ')).join(', ') : 'No weak sub-tests flagged.'}
                  accent="navy"
                  icon={Target}
                />
              </div>

              <section className="space-y-4">
                <ExpertRouteSectionHeader
                  eyebrow="Session Focus"
                  title="Recommended focus"
                  description="What the companion evidence suggests spending the session on."
                />
                {brief.recommendedFocus.length === 0 ? (
                  <Card className="border-border shadow-sm">
                    <CardContent className="p-4">
                      <p className="text-sm italic text-muted">No focus recommendation yet — the evidence projection has not flagged a priority for this learner.</p>
                    </CardContent>
                  </Card>
                ) : (
                  <Card className="border-border shadow-sm">
                    <CardContent className="space-y-3 p-4">
                      {brief.recommendedFocus.map((focus, index) => (
                        <div key={`${focus}-${index}`} className="flex items-start gap-3">
                          <span className="mt-0.5 flex h-6 w-6 shrink-0 items-center justify-center rounded-full bg-primary/10 text-xs font-bold text-primary">{index + 1}</span>
                          <p className="text-sm text-navy">{focus}</p>
                        </div>
                      ))}
                    </CardContent>
                  </Card>
                )}
              </section>

              <section className="space-y-4">
                <ExpertRouteSectionHeader
                  eyebrow="Evidence"
                  title="Top weaknesses"
                  description="Weakest patterns first, with the evidence count behind each one."
                />
                <Card className="overflow-hidden border-border shadow-sm">
                  <CardContent className="p-0">
                    <table className="w-full text-sm" aria-label="Top weaknesses">
                      <thead className="border-b border-border bg-background-light">
                        <tr>
                          <th scope="col" className="p-3 text-left font-semibold text-muted">Sub-test</th>
                          <th scope="col" className="p-3 text-left font-semibold text-muted">Category</th>
                          <th scope="col" className="p-3 text-left font-semibold text-muted">Pattern</th>
                          <th scope="col" className="p-3 text-right font-semibold text-muted">Mastery</th>
                          <th scope="col" className="p-3 text-right font-semibold text-muted">Evidence</th>
                        </tr>
                      </thead>
                      <tbody>
                        {brief.topWeaknesses.map((weakness, index) => (
                          <tr key={`${weakness.subtest}-${weakness.category}-${index}`} className="border-b border-border last:border-0">
                            <td className="p-3 font-medium capitalize text-navy">{weakness.subtest.replace(/_/g, ' ')}</td>
                            <td className="p-3 capitalize">{weakness.category.replace(/_/g, ' ')}</td>
                            <td className="p-3">{weakness.pattern}</td>
                            <td className="p-3 text-right tabular-nums">{Number.isFinite(weakness.masteryScore) ? weakness.masteryScore.toFixed(2) : '—'}</td>
                            <td className="p-3 text-right tabular-nums">{weakness.evidenceCount}</td>
                          </tr>
                        ))}
                        {brief.topWeaknesses.length === 0 ? (
                          <tr>
                            <td colSpan={5} className="p-4 text-center italic text-muted">No weakness evidence recorded yet.</td>
                          </tr>
                        ) : null}
                      </tbody>
                    </table>
                  </CardContent>
                </Card>
              </section>

              <div className="grid grid-cols-1 gap-6 md:grid-cols-2">
                <section className="space-y-4">
                  <ExpertRouteSectionHeader
                    eyebrow="Practice Evidence"
                    title="Recent scores"
                    description="The latest recorded outcomes feeding the projection."
                  />
                  <Card className="overflow-hidden border-border shadow-sm">
                    <CardContent className="p-0">
                      <table className="w-full text-sm" aria-label="Recent scores">
                        <thead className="border-b border-border bg-background-light">
                          <tr>
                            <th scope="col" className="p-3 text-left font-semibold text-muted">Sub-test</th>
                            <th scope="col" className="p-3 text-left font-semibold text-muted">Kind</th>
                            <th scope="col" className="p-3 text-left font-semibold text-muted">Content</th>
                            <th scope="col" className="p-3 text-right font-semibold text-muted">Recorded</th>
                          </tr>
                        </thead>
                        <tbody>
                          {brief.recentScores.map((score, index) => (
                            <tr key={`${score.subtest}-${score.recordedAt}-${index}`} className="border-b border-border last:border-0">
                              <td className="p-3 font-medium capitalize text-navy">{score.subtest.replace(/_/g, ' ')}</td>
                              <td className="p-3 capitalize">{score.kind.replace(/_/g, ' ')}</td>
                              <td className="p-3">{score.content}</td>
                              <td className="p-3 text-right text-xs text-muted">{new Date(score.recordedAt).toLocaleDateString()}</td>
                            </tr>
                          ))}
                          {brief.recentScores.length === 0 ? (
                            <tr>
                              <td colSpan={4} className="p-4 text-center italic text-muted">No recent scores recorded.</td>
                            </tr>
                          ) : null}
                        </tbody>
                      </table>
                    </CardContent>
                  </Card>
                </section>

                <section className="space-y-4">
                  <ExpertRouteSectionHeader
                    eyebrow="Learner Voice"
                    title="Learner notes & open questions"
                    description="What the learner asked for, and what remains unanswered."
                  />
                  <Card className="border-border shadow-sm">
                    <CardContent className="space-y-4 p-4">
                      <div className="flex items-center gap-2 font-bold text-navy">
                        <NotebookPen className="h-4 w-4" /> Session notes from the learner
                      </div>
                      <p className="text-sm text-navy">{brief.learnerNotes ?? 'No notes were submitted for this session.'}</p>
                      <div className="flex items-center gap-2 border-t border-border pt-4 font-bold text-navy">
                        <MessageCircleQuestion className="h-4 w-4" /> Open questions
                      </div>
                      {brief.openQuestions.length === 0 ? (
                        <p className="text-sm italic text-muted">No open questions for this learner.</p>
                      ) : (
                        <ul className="space-y-3">
                          {brief.openQuestions.map((question) => (
                            <li key={question.handoffId} className="rounded-xl border border-border p-3">
                              <div className="flex flex-wrap items-center justify-between gap-2">
                                <span className="text-xs font-semibold capitalize text-muted">{question.status.replace(/_/g, ' ')}{question.route ? ` · ${question.route}` : ''}</span>
                                <span className="text-xs text-muted">{new Date(question.openedAt).toLocaleDateString()}</span>
                              </div>
                              <p className="mt-1 text-sm text-navy">{question.issueSnippet}</p>
                            </li>
                          ))}
                        </ul>
                      )}
                    </CardContent>
                  </Card>
                </section>
              </div>

              <section className="space-y-4">
                <ExpertRouteSectionHeader
                  eyebrow="Study Plan"
                  title="Active plan"
                  description="The current plan version the learner is working from."
                />
                {brief.activePlan ? (
                  <Card className="border-border shadow-sm">
                    <CardContent className="grid grid-cols-1 gap-4 p-4 md:grid-cols-3">
                      <div>
                        <p className="text-xs font-semibold uppercase tracking-wide text-muted">Version</p>
                        <p className="mt-1 font-medium text-navy">v{brief.activePlan.version}</p>
                      </div>
                      <div>
                        <p className="text-xs font-semibold uppercase tracking-wide text-muted">Weak-skill focus</p>
                        <p className="mt-1 text-navy">{brief.activePlan.weakSkillFocus ?? 'Not set'}</p>
                      </div>
                      <div>
                        <p className="text-xs font-semibold uppercase tracking-wide text-muted">Plan length</p>
                        <p className="mt-1 text-navy">{brief.activePlan.totalWeeks} weeks</p>
                      </div>
                    </CardContent>
                  </Card>
                ) : (
                  <Card className="border-border shadow-sm">
                    <CardContent className="flex items-center gap-2 p-4 text-sm italic text-muted">
                      <TriangleAlert className="h-4 w-4" aria-hidden="true" />
                      No active study plan is on file for this learner.
                    </CardContent>
                  </Card>
                )}
              </section>

              <section className="space-y-4">
                <ExpertRouteSectionHeader
                  eyebrow="Session Details"
                  title="Logistics"
                  description="Scheduling context for the session."
                />
                <Card className="border-border shadow-sm">
                  <CardContent className="grid grid-cols-1 gap-4 p-4 md:grid-cols-4">
                    <div>
                      <p className="text-xs font-semibold uppercase tracking-wide text-muted">Scheduled</p>
                      <p className="mt-1 flex items-center gap-1 text-navy"><CalendarClock className="h-4 w-4 text-muted" aria-hidden="true" />{formatSessionTime(brief.scheduledAt)}</p>
                    </div>
                    <div>
                      <p className="text-xs font-semibold uppercase tracking-wide text-muted">Duration</p>
                      <p className="mt-1 text-navy">{brief.durationMinutes} minutes</p>
                    </div>
                    <div>
                      <p className="text-xs font-semibold uppercase tracking-wide text-muted">Profession</p>
                      <p className="mt-1 text-navy">{brief.learner.professionId ? brief.learner.professionId.replace(/_/g, ' ') : 'Not set'}</p>
                    </div>
                    <div>
                      <p className="text-xs font-semibold uppercase tracking-wide text-muted">Exam date</p>
                      <p className="mt-1 text-navy">{brief.learner.examDate ? new Date(brief.learner.examDate).toLocaleDateString() : 'Not set'}</p>
                    </div>
                  </CardContent>
                </Card>
                <div className="flex justify-end">
                  <Button variant="outline" size="sm" onClick={() => router.push(`/expert/learners/${encodeURIComponent(brief.learner.userId)}`)}>
                    <ListChecks className="mr-2 h-4 w-4" aria-hidden="true" /> Open full learner profile
                  </Button>
                </div>
              </section>
            </div>
          ) : null}
        </AsyncStateWrapper>
      </div>
    </ExpertRouteWorkspace>
  );
}
