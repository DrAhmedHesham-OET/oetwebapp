'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { useParams, useRouter } from 'next/navigation';
import Link from 'next/link';
import { useTranslations } from 'next-intl';
import { ArrowRight, Clock, FileText } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Badge } from '@/components/ui/badge';
import { InlineAlert } from '@/components/ui/alert';
import { cardClassName } from '@/components/ui/card';
import { MotionSection } from '@/components/ui/motion-primitives';
import { LearnerPageHero } from '@/components/domain/learner-surface';
import { LearnerSkeleton } from '@/components/domain/learner-skeletons';
import { WritingReleaseCountdown } from '@/components/domain/writing/WritingReleaseCountdown';
import { PaperSubmissionCard } from '@/components/domain/writing/paper/PaperSubmissionCard';
import { getWritingSubmission, retryWritingGrade } from '@/lib/writing/api';
import { toCandidateSafeWritingErrorMessage } from '@/lib/writing/submit-keys';
import type { WritingSubmissionDto, WritingSubmissionStatus } from '@/lib/writing/types';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';

const STATUS_BADGE_VARIANT: Record<WritingSubmissionStatus, 'info' | 'warning' | 'success' | 'danger' | 'muted'> = {
  queued: 'muted',
  preflight: 'info',
  grading: 'warning',
  graded: 'success',
  failed: 'danger',
  cancelled: 'muted',
};

export default function WritingSubmissionDetailPage() {
  const t = useTranslations();
  const { formatLocale } = useLearnerTimeZone();
  const params = useParams<{ id: string }>();
  const router = useRouter();
  const submissionId = String(params?.id ?? '');
  const [submission, setSubmission] = useState<WritingSubmissionDto | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [retrying, setRetrying] = useState(false);
  const [retryError, setRetryError] = useState<string | null>(null);
  // A ref, not state: a double-click lands before the re-render that disables the button.
  const retryInFlight = useRef(false);

  useEffect(() => {
    if (!submissionId) return;
    void getWritingSubmission(submissionId)
      .then(setSubmission)
      .catch((err) => setError(toCandidateSafeWritingErrorMessage(err, t('writing.submissions.detail.error.load'))));
  }, [submissionId, t]);

  // Re-reads the submission (poll tick, or the countdown reaching zero).
  const refresh = useCallback(() => {
    if (!submissionId) return;
    void getWritingSubmission(submissionId)
      .then(setSubmission)
      .catch(() => {
        /* keep the last view; the next tick tries again */
      });
  }, [submissionId]);

  // Effective status: a finished letter stays 'grading' until the server releases it.
  const inProgress = submission?.status === 'queued' || submission?.status === 'preflight' || submission?.status === 'grading';
  useEffect(() => {
    if (!inProgress) return;
    const timer = window.setInterval(refresh, 5000);
    return () => window.clearInterval(timer);
  }, [inProgress, refresh]);

  // Re-grades the SAME submission (no new letter, no second charge), once per
  // click, then follows it on the grading page.
  const handleRetry = () => {
    if (retryInFlight.current || !submissionId) return;
    retryInFlight.current = true;
    setRetrying(true);
    setRetryError(null);
    void retryWritingGrade(submissionId)
      .then(() => router.push(`/writing/submissions/${encodeURIComponent(submissionId)}/grading`))
      .catch((err) => {
        retryInFlight.current = false;
        setRetrying(false);
        setRetryError(toCandidateSafeWritingErrorMessage(err, t('writing.myWork.error.retry')));
      });
  };

  const statusVariant = submission ? STATUS_BADGE_VARIANT[submission.status] : null;
  const statusLabel = submission ? t(`writing.submissions.detail.status.${submission.status}`) : null;

  return (
    <>
      <LearnerPageHero
        eyebrow={t('writing.submissions.detail.eyebrow')}
        icon={FileText}
        accent="writing"
        title={submission ? t('writing.submissions.detail.heroTitle', { mode: submission.mode }) : t('writing.submissions.detail.heroTitleFallback')}
        description={t('writing.submissions.detail.heroDescription')}
        highlights={submission ? [
          { icon: Clock, label: t('writing.submissions.detail.highlights.submitted'), value: formatLocale(submission.submittedAt, 'dateTime') },
          { icon: FileText, label: t('writing.submissions.detail.highlights.words'), value: `${submission.wordCount}` },
        ] : []}
      />

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}

      {!submission && !error ? <LearnerSkeleton variant="list" /> : null}

      {submission ? (
        <MotionSection delayIndex={0}>
          <section aria-labelledby="status-heading" className={cardClassName({ padding: 'lg' })}>
            <header className="flex flex-wrap items-center justify-between gap-2">
              <h2 id="status-heading" className="text-base font-bold text-navy">{t('writing.submissions.detail.statusHeading')}</h2>
              {statusVariant && statusLabel ? <Badge variant={statusVariant} size="sm">{statusLabel}</Badge> : null}
            </header>
            {inProgress ? (
              <WritingReleaseCountdown
                className="mt-3"
                releaseAt={submission.releaseAt}
                serverNow={submission.serverNow}
                releaseState={submission.releaseState}
                onHeldElapsed={refresh}
              />
            ) : null}
            {submission.autoRetrying ? (
              <p className="mt-2 text-sm font-semibold text-warning-strong">{t('writing.myWork.delayed')}</p>
            ) : null}
            {retryError ? <InlineAlert variant="error" className="mt-3">{retryError}</InlineAlert> : null}
            <div className="mt-3 flex flex-wrap gap-2">
              {submission.canRetry ? (
                <Button onClick={handleRetry} disabled={retrying}>
                  {retrying ? t('writing.myWork.actions.retrying') : t('writing.myWork.actions.retry')}
                </Button>
              ) : null}
              {submission.status === 'graded' ? (
                <Button asChild>
                  <Link href={`/writing/submissions/${encodeURIComponent(submission.id)}/results`}>
                    {t('writing.submissions.detail.openResults')} <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
                  </Link>
                </Button>
              ) : null}
              {inProgress ? (
                <Button asChild variant="outline">
                  <Link href={`/writing/submissions/${encodeURIComponent(submission.id)}/grading`}>
                    {t('writing.submissions.detail.waitForGrade')}
                  </Link>
                </Button>
              ) : null}
              {submission.status === 'graded' ? (
                <Button asChild variant="outline">
                  <Link href={`/writing/practice/session/${encodeURIComponent(submission.scenarioId)}?attempt=new`}>
                    {t('writing.submissions.results.actions.practiceAgain')}
                  </Link>
                </Button>
              ) : null}
            </div>
          </section>
        </MotionSection>
      ) : null}

      {submission ? (
        <PaperSubmissionCard submissionId={submission.id} inputSource={submission.inputSource} />
      ) : null}

      {submission ? (
        <MotionSection delayIndex={1}>
          <section aria-labelledby="letter-heading" className={cardClassName({ padding: 'lg' })}>
            <h2 id="letter-heading" className="text-base font-bold text-navy">{t('writing.submissions.detail.letterHeading')}</h2>
            {/* The submitted letter text is learner-authored English content. */}
            <pre className="mt-3 max-w-3xl whitespace-pre-wrap break-words rounded-control border border-border bg-background p-3 font-sans text-sm leading-relaxed sm:p-4" dir="ltr">
              {submission.letterContent}
            </pre>
          </section>
        </MotionSection>
      ) : null}
    </>
  );
}
