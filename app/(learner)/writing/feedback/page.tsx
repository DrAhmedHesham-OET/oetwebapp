'use client';

import { Suspense, useState, useEffect, useMemo } from 'react';
import {
  ChevronLeft,
  MessageSquare,
  MinusCircle,
  XCircle,
  Lightbulb,
  ArrowRight,
} from 'lucide-react';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { AppShell } from '@/components/layout/app-shell';
import { LearnerSurfaceSectionHeader } from '@/components/domain';
import { MotionItem } from '@/components/ui/motion-primitives';
import { WritingIssueList, type IssueType } from '@/components/domain/writing-issue-list';
import { Card } from '@/components/ui/card';
import { Badge } from '@/components/ui/badge';
import { PageSkeleton, Skeleton } from '@/components/ui/skeleton';
import { ErrorState } from '@/components/ui/empty-error';
import { fetchWritingResult } from '@/lib/api';
import { analytics } from '@/lib/analytics';
import { cleanCandidateText, severityLabel } from '@/lib/writing/candidate-text';
import type { WritingResult, AnchoredComment } from '@/lib/mock-data';

/* --- Inline Highlight helper (needs activeComment state) --- */
function Highlight({ id, children, active, onToggle }: { id: string; children: React.ReactNode; active: boolean; onToggle: (id: string | null) => void }) {
  return (
    <button
      type="button"
      onClick={() => onToggle(active ? null : id)}
      aria-pressed={active}
      className={`cursor-pointer text-left transition-colors rounded px-1 py-0.5 ${
        active ? 'bg-info/20 border-b-2 border-info' : 'bg-warning/10 hover:bg-warning/20 border-b border-transparent'
      }`}
    >
      {children}
    </button>
  );
}

function WritingDetailedFeedbackContent() {
  const searchParams = useSearchParams();
  const resultId = searchParams?.get('id') ?? '';
  const [result, setResult] = useState<WritingResult | null>(null);
  const [loading, setLoading] = useState(true);
  const [loadFailed, setLoadFailed] = useState(false);
  const [reloadKey, setReloadKey] = useState(0);
  const [activeComment, setActiveComment] = useState<string | null>(null);

  useEffect(() => {
    analytics.track('content_view', { content: 'feedback', resultId, subtest: 'writing' });
    if (!resultId) {
      return;
    }
    fetchWritingResult(resultId)
      .then((data) => { setResult(data); setLoadFailed(false); })
      .catch(() => setLoadFailed(true))
      .finally(() => setLoading(false));
  }, [resultId, reloadKey]);

  /* Flatten all issues from criteria for the WritingIssueList */
  const allIssues = useMemo(() => {
    if (!result) return [];
    const issues: { id: string; type: IssueType; criterion: string; text: string }[] = [];
    result.criteria.forEach((c) => {
      c.omissions.forEach((t, i) => issues.push({ id: `${c.name}-om-${i}`, type: 'omission', criterion: c.name, text: t }));
      c.unnecessaryDetails.forEach((t, i) => issues.push({ id: `${c.name}-un-${i}`, type: 'unnecessary', criterion: c.name, text: t }));
      c.revisionSuggestions.forEach((t, i) => issues.push({ id: `${c.name}-sg-${i}`, type: 'suggestion', criterion: c.name, text: t }));
    });
    return issues;
  }, [result]);

  if (!resultId) {
    return <AppShell pageTitle="Not Found"><div className="p-10 text-center text-muted">Open feedback from a completed writing result.</div></AppShell>;
  }

  if (loading) {
    return (
      <AppShell pageTitle="Detailed Feedback">
        <div className="flex min-h-[calc(100dvh-64px)] flex-col md:h-[calc(100dvh-64px)] md:flex-row">
          <div className="w-full md:w-1/2 p-6"><Skeleton className="h-full rounded-2xl" /></div>
          <div className="w-full md:w-1/2 p-6 space-y-4">{[1,2,3].map(i => <Skeleton key={i} className="h-40 rounded-2xl" />)}</div>
        </div>
      </AppShell>
    );
  }

  if (loadFailed) {
    return (
      <AppShell pageTitle="Detailed Feedback">
        <div className="p-6">
          <ErrorState
            title="Feedback could not be loaded"
            message="Check your connection and try again."
            onRetry={() => { setLoading(true); setReloadKey((k) => k + 1); }}
          />
        </div>
      </AppShell>
    );
  }

  if (!result) return <AppShell pageTitle="Not Found"><div className="p-10 text-center text-muted">Result not found.</div></AppShell>;

  /* Build a map of anchored-comment id → AnchoredComment for quick lookup */
  const commentMap = new Map<string, AnchoredComment>();
  result.criteria.forEach(c => c.anchoredComments.forEach(ac => commentMap.set(ac.id, ac)));
  const commentCount = result.criteria.reduce((sum, c) => sum + c.anchoredComments.length, 0);

  return (
    <AppShell pageTitle="Detailed Feedback" distractionFree>
      <div className="mx-auto flex h-full w-full max-w-[1440px] flex-col gap-6 px-4 py-6 sm:px-6 lg:px-8">
      {/* Toolbar: the page's one heading (a hero above it repeated the title). */}
      <header className="shrink-0 rounded-3xl border border-border bg-surface px-4 py-3 shadow-sm sm:px-6 flex flex-wrap items-center justify-between gap-3 z-10">
        <div className="flex min-w-0 items-center gap-3 sm:gap-4">
          <Link href={`/writing/result?id=${resultId}`} aria-label="Back to result" className="text-muted transition-colors hover:text-navy p-2 -m-2 touch-target"><ChevronLeft className="w-5 h-5 rtl:rotate-180" aria-hidden="true" /></Link>
          <div className="min-w-0">
            <h1 className="font-bold text-lg leading-tight text-navy">Detailed Feedback</h1>
            <div className="truncate text-xs text-muted">
              {result.taskTitle} · {result.criteria.length} criteria · {commentCount} comments
            </div>
          </div>
        </div>
      </header>

      <div className="flex min-h-0 flex-1 flex-col overflow-y-auto md:flex-row md:gap-6 md:overflow-hidden">
        {/* Left Pane: Submission Text (re-use the existing anchored-highlight inline pattern) */}
        <div className="w-full rounded-3xl border border-border bg-surface p-6 shadow-sm md:w-1/2 md:overflow-y-auto md:p-10">
          <div className="mx-auto max-w-2xl">
            <div className="flex items-center justify-between mb-8">
              <h2 className="eyebrow text-muted">Your Submission</h2>
              <span className="rounded bg-background-light px-2 py-1 text-xs font-medium text-muted">Click highlights to view comments</span>
            </div>
            {/* Render submission text with highlights for each anchored comment */}
            <div className="space-y-6 font-serif text-lg leading-relaxed text-navy/80">
              {result.criteria.flatMap(c => c.anchoredComments).length > 0 ? (
                <>
                  {result.criteria.map(criterion =>
                    criterion.anchoredComments.map(ac => (
                      <div key={ac.id} className="mb-4">
                        <Highlight id={ac.id} active={activeComment === ac.id} onToggle={setActiveComment}>
                          &quot;{ac.text}&quot;
                        </Highlight>
                        {activeComment === ac.id && (
                          <MotionItem className="mt-2 ml-4 p-3 bg-info/10 border border-info/30 rounded-lg text-sm text-info">
                            <span className="font-semibold">{criterion.name}:</span> {ac.comment}
                          </MotionItem>
                        )}
                      </div>
                    ))
                  )}
                </>
              ) : (
                <p className="italic text-muted">No anchored comments available.</p>
              )}
            </div>
          </div>
        </div>

        {/* Right Pane: Criteria Panels + Issue List */}
        <div className="w-full rounded-3xl border border-border bg-background-light p-6 shadow-sm md:w-1/2 md:overflow-y-auto md:p-8">
          <div className="mx-auto max-w-2xl space-y-6">
            <LearnerSurfaceSectionHeader
              eyebrow="Feedback breakdown"
              title="Score details and guidance"
              description="A quick summary first, then the detailed breakdown below."
            />
            {result.criteria.map((criterion, index) => (
              <MotionItem key={criterion.name} delayIndex={index}>
                <Card className="p-6 shadow-sm">
                  {/* Header with score */}
                  <div className="mb-5 flex items-start justify-between border-b border-border pb-5">
                    <div>
                      <h3 className="text-xl font-bold text-navy mb-1">{criterion.name}</h3>
                      <div className="text-sm text-muted">Criterion Score</div>
                    </div>
                    <Badge variant={criterion.score / criterion.maxScore >= 0.75 ? 'success' : criterion.score / criterion.maxScore >= 0.5 ? 'warning' : 'danger'}>
                      {criterion.score} / {criterion.maxScore}
                    </Badge>
                  </div>

                  {/* Explanation */}
                  <p className="mb-6 leading-relaxed text-navy/80">{cleanCandidateText(criterion.explanation)}</p>

                  {/* Anchored Comments */}
                  {criterion.anchoredComments.length > 0 && (
                    <div className="mb-6">
                      <h4 className="eyebrow text-muted mb-3 flex items-center gap-2">
                        <MessageSquare className="w-4 h-4" /> Anchored Comments
                      </h4>
                      <div className="space-y-3">
                        {criterion.anchoredComments.map(comment => {
                          const isActive = activeComment === comment.id;
                          const severityVariant: 'danger' | 'warning' | 'info' | 'muted' =
                            comment.severity === 'critical' ? 'danger'
                            : comment.severity === 'major' ? 'warning'
                            : comment.severity === 'minor' ? 'info'
                            : 'muted';
                          // Where a finding came from (a rule check or the AI grader) is internal: never shown.
                          return (
                            <button key={comment.id} type="button" onClick={() => setActiveComment(isActive ? null : comment.id)}
                              className={`w-full cursor-pointer rounded-2xl border p-4 text-left transition-[color,background-color,border-color,box-shadow,transform,opacity,filter] duration-200 ${isActive ? 'border-primary/20 bg-primary/5 shadow-sm' : 'border-border bg-background-light hover:border-border-hover'}`}>
                               {comment.severity ? (
                                 <div className="mb-2 flex flex-wrap items-center gap-2">
                                   <Badge variant={severityVariant} size="sm">{severityLabel(comment.severity)}</Badge>
                                 </div>
                               ) : null}
                               <div className="mb-2 border-l-2 border-border pl-3 text-sm italic text-muted">&quot;{comment.text}&quot;</div>
                               <div className="text-sm font-medium text-navy">{cleanCandidateText(comment.comment)}</div>
                               {comment.suggestedFix ? (
                                 <div className="mt-3 rounded-lg border border-success/30 bg-success/5 p-3 text-sm">
                                   <div className="eyebrow text-success-strong mb-1">Suggested fix</div>
                                   <div className="text-navy/80">{cleanCandidateText(comment.suggestedFix)}</div>
                                 </div>
                               ) : null}
                              </button>
                          );
                        })}
                      </div>
                    </div>
                  )}

                  {/* Omissions & Unnecessary Details */}
                  {(criterion.omissions.length > 0 || criterion.unnecessaryDetails.length > 0) && (
                    <div className="grid grid-cols-1 sm:grid-cols-2 gap-4 mb-6">
                      {criterion.omissions.length > 0 && (
                        <div className="rounded-2xl border border-danger/30 bg-danger/10 p-4">
                          <h4 className="eyebrow text-danger-strong mb-3 flex items-center gap-2"><MinusCircle className="w-4 h-4" /> Omissions</h4>
                          <ul className="space-y-2">{criterion.omissions.map((item, i) => (<li key={i} className="text-sm text-danger-strong flex items-start gap-2"><span className="w-1.5 h-1.5 rounded-full bg-danger mt-1.5 shrink-0" /><span className="leading-snug">{item}</span></li>))}</ul>
                        </div>
                      )}
                      {criterion.unnecessaryDetails.length > 0 && (
                        <div className="rounded-2xl border border-warning/30 bg-warning/10 p-4">
                          <h4 className="eyebrow text-warning-strong mb-3 flex items-center gap-2"><XCircle className="w-4 h-4" /> Unnecessary</h4>
                          <ul className="space-y-2">{criterion.unnecessaryDetails.map((item, i) => (<li key={i} className="text-sm text-warning-strong flex items-start gap-2"><span className="w-1.5 h-1.5 rounded-full bg-warning mt-1.5 shrink-0" /><span className="leading-snug">{item}</span></li>))}</ul>
                        </div>
                      )}
                    </div>
                  )}

                  {/* Suggested fixes */}
                  {criterion.revisionSuggestions.length > 0 && (
                    <div className="rounded-2xl border border-success/30 bg-success/10 p-4">
                      <h4 className="eyebrow text-success-strong mb-3 flex items-center gap-2"><Lightbulb className="w-4 h-4" /> Suggested fixes</h4>
                      <ul className="space-y-3">{criterion.revisionSuggestions.map((item, i) => (<li key={i} className="text-sm text-success-strong flex items-start gap-2"><ArrowRight className="w-4 h-4 text-success-strong shrink-0 mt-0.5" /><span className="leading-snug">{cleanCandidateText(item)}</span></li>))}</ul>
                    </div>
                  )}
                </Card>
              </MotionItem>
            ))}

            {/* Aggregated Issues (WritingIssueList) */}
            {allIssues.length > 0 && (
              <div className="pt-4">
                <h3 className="eyebrow mb-3 text-muted">All Issues Summary</h3>
                <WritingIssueList issues={allIssues} />
              </div>
            )}
          </div>
        </div>
      </div>
      </div>
    </AppShell>
  );
}

export default function WritingDetailedFeedback() {
  return (
    <Suspense fallback={<PageSkeleton />}>
      <WritingDetailedFeedbackContent />
    </Suspense>
  );
}
