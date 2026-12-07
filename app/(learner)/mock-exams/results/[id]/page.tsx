'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { useEffect, useState } from 'react';
import { Award, Download } from 'lucide-react';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain/learner-surface';
import { ROUTE_LABEL, errorText } from '@/components/mock-exams/candidate-mock-ui';
import { CandidateScoreChart } from '@/components/mock-exams/candidate-score-chart';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { ErrorState } from '@/components/ui/empty-error';
import { MarkdownContent } from '@/components/ui/markdown-content';
import { Skeleton } from '@/components/ui/skeleton';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import {
  fetchMockExamAssessmentFile,
  fetchMockExamResult,
  fetchMockExamResultPdf,
  fetchMockExamWritingReview,
  type MockExamFeedback,
  type MockExamResultDetail,
  type MockExamWritingReview,
} from '@/lib/api/mock-exams';
import { isNativeDownloadPlatform, saveBlobNative } from '@/lib/mobile/file-download';

const SKILLS = [
  ['listening', 'Listening'],
  ['reading', 'Reading'],
  ['writing', 'Writing'],
  ['speaking', 'Speaking'],
] as const;

const SPEAKING_STATUS: Record<string, string> = {
  completed: 'Completed',
  not_completed_forfeited: 'Not completed (forfeited)',
  not_completed: 'Not completed',
};

async function saveFile(blob: Blob, filename: string) {
  // The phone apps cannot follow a blob: link; they write the file and open the share sheet.
  if (isNativeDownloadPlatform()) {
    await saveBlobNative(blob, filename);
    return;
  }
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = filename;
  document.body.appendChild(link);
  link.click();
  link.remove();
  window.setTimeout(() => URL.revokeObjectURL(url), 30_000);
}

function FeedbackBlock({ title, feedback }: { title: string; feedback: MockExamFeedback }) {
  const [voiceUrl, setVoiceUrl] = useState<string | null>(null);
  const [busy, setBusy] = useState<'voice' | 'document' | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => () => {
    if (voiceUrl) URL.revokeObjectURL(voiceUrl);
  }, [voiceUrl]);

  const load = async (kind: 'voice' | 'document') => {
    setBusy(kind);
    setError(null);
    try {
      const blob = await fetchMockExamAssessmentFile(feedback.assessmentId, kind);
      if (kind === 'voice') setVoiceUrl(URL.createObjectURL(blob));
      else await saveFile(blob, `mock-feedback-${feedback.assessmentId}.${blob.type === 'application/pdf' ? 'pdf' : 'docx'}`);
    } catch (err) {
      setError(errorText(err, 'This feedback file could not be loaded. Please try again.'));
    } finally {
      setBusy(null);
    }
  };

  const criteria = Object.entries(feedback.criteria ?? {});
  return (
    <Card padding="lg" className="space-y-3">
      <h2 className="text-base font-semibold text-navy">{title}</h2>
      {feedback.written ? <MarkdownContent markdown={feedback.written} plain className="text-sm text-navy" /> : null}
      {criteria.length > 0 ? (
        <ul className="grid gap-1 text-sm text-navy sm:grid-cols-2">
          {criteria.map(([name, value]) => (
            <li key={name} className="flex justify-between gap-2">
              <span>{name}</span>
              <span className="font-semibold tabular-nums">{value}</span>
            </li>
          ))}
        </ul>
      ) : null}
      <div className="flex flex-wrap items-center gap-2">
        {feedback.hasVoice && !voiceUrl ? (
          <Button size="sm" variant="outline" loading={busy === 'voice'} disabled={busy !== null} onClick={() => void load('voice')}>
            Play voice feedback
          </Button>
        ) : null}
        {voiceUrl ? <audio controls autoPlay src={voiceUrl} className="w-full max-w-md" /> : null}
        {feedback.hasDocument ? (
          <Button size="sm" variant="outline" loading={busy === 'document'} disabled={busy !== null} onClick={() => void load('document')}>
            <Download className="me-2 h-4 w-4" aria-hidden /> Download feedback document
          </Button>
        ) : null}
      </div>
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
    </Card>
  );
}

/** A published Mock Statement of Results (practice Mock only), its feedback and the comparison with earlier Mocks. */
export default function MockExamResultPage() {
  const params = useParams<{ id: string }>();
  const id = typeof params?.id === 'string' ? params.id : '';
  const { format } = useLearnerTimeZone();
  const [detail, setDetail] = useState<MockExamResultDetail | null>(null);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [pdfBusy, setPdfBusy] = useState(false);
  const [pdfError, setPdfError] = useState<string | null>(null);
  const [review, setReview] = useState<MockExamWritingReview | null>(null);
  const [reviewBusy, setReviewBusy] = useState(false);
  const [reviewError, setReviewError] = useState<string | null>(null);

  useEffect(() => {
    if (!id) return;
    fetchMockExamResult(id)
      .then(setDetail)
      .catch((err) => setLoadError(errorText(err, 'This Mock result could not be loaded.')));
  }, [id]);

  if (loadError && !detail) return <ErrorState message={loadError} onRetry={() => window.location.reload()} />;
  if (!detail) {
    return (
      <div className="space-y-4">
        <Skeleton className="h-32 w-full" />
        <Skeleton className="h-64 w-full" />
      </div>
    );
  }

  const { result, sitting, history, targets } = detail;
  const sectionOf = (component: string) => sitting.sections.find((s) => s.component === component);
  const writing = sectionOf('writing');
  const speaking = sectionOf('speaking');

  const downloadPdf = async () => {
    setPdfBusy(true);
    setPdfError(null);
    try {
      await saveFile(await fetchMockExamResultPdf(id), `mock-statement-${result.reference}.pdf`);
    } catch (err) {
      setPdfError(errorText(err, 'Your Mock statement could not be prepared. Please try again.'));
    } finally {
      setPdfBusy(false);
    }
  };

  const showReview = async () => {
    setReviewBusy(true);
    setReviewError(null);
    try {
      setReview(await fetchMockExamWritingReview(id));
    } catch (err) {
      setReviewError(errorText(err, 'The Writing review is not available.'));
    } finally {
      setReviewBusy(false);
    }
  };

  return (
    <div className="space-y-6">
      <Link href="/mock-exams" className="text-sm font-semibold text-primary hover:underline">
        Back to Mock Exams
      </Link>
      <LearnerPageHero title={result.label} description={`Reference ${result.reference}`} icon={Award} />

      <Card padding="lg" className="space-y-4">
        <dl className="grid gap-2 text-sm sm:grid-cols-3">
          <div>
            <dt className="text-muted">Profession</dt>
            <dd className="font-semibold text-navy">{result.profession ?? '-'}</dd>
          </div>
          <div>
            <dt className="text-muted">Completed</dt>
            <dd className="font-semibold text-navy">{format(result.completedAt ?? result.publishedAt, 'date')}</dd>
          </div>
          <div>
            <dt className="text-muted">Speaking</dt>
            <dd className="font-semibold text-navy">{SPEAKING_STATUS[result.speakingStatus] ?? result.speakingStatus}</dd>
          </div>
        </dl>
        <ul className="grid gap-3 sm:grid-cols-2 lg:grid-cols-4">
          {SKILLS.map(([key, label]) => (
            <li key={key} className="rounded-2xl border border-border bg-background-light px-4 py-3">
              <p className="text-sm font-semibold text-navy">
                {key === 'writing' ? 'Writing Assessment Score' : key === 'speaking' ? 'Speaking Assessment Score' : label}
              </p>
              <p className="mt-1 text-3xl font-bold text-navy tabular-nums">{result[key].scaled ?? '-'}</p>
              <p className="text-xs text-muted tabular-nums">
                {result[key].grade ? `Grade ${result[key].grade} · ` : ''}0-500
                {(key === 'listening' || key === 'reading') && result[key].raw != null
                  ? ` · ${result[key].raw}${sectionOf(key)?.rawMax ? `/${sectionOf(key)?.rawMax}` : ' correct'}`
                  : ''}
              </p>
            </li>
          ))}
        </ul>
        <CandidateScoreChart results={[result]} targets={targets} />
        <div className="space-y-1">
          <Button variant="outline" loading={pdfBusy} disabled={pdfBusy} onClick={() => void downloadPdf()}>
            <Download className="me-2 h-4 w-4" aria-hidden /> Download Mock statement (PDF)
          </Button>
          {pdfError ? <InlineAlert variant="error">{pdfError}</InlineAlert> : null}
        </div>
      </Card>

      {writing?.feedback || speaking?.feedback ? (
        <section className="space-y-3">
          <LearnerSurfaceSectionHeader title="Feedback" />
          {writing?.feedback ? <FeedbackBlock title={`Writing feedback (${ROUTE_LABEL[writing.route] ?? writing.route})`} feedback={writing.feedback} /> : null}
          {speaking?.feedback ? <FeedbackBlock title={`Speaking feedback (${ROUTE_LABEL[speaking.route] ?? speaking.route})`} feedback={speaking.feedback} /> : null}
        </section>
      ) : null}

      <section className="space-y-3">
        <LearnerSurfaceSectionHeader title="Writing review" description="Your letter, the model answer and your feedback." />
        <Card padding="lg" className="space-y-3">
          {writing?.writingSubmissionId ? (
            <Button asChild size="sm" variant="outline">
              <Link href={`/writing/submissions/${encodeURIComponent(writing.writingSubmissionId)}/results`}>Open your Writing Assessment report</Link>
            </Button>
          ) : null}
          {review ? (
            <div className="space-y-4 text-sm text-navy">
              {review.title ? <h2 className="text-base font-semibold">{review.title}</h2> : null}
              {review.caseNotes.length > 0 ? (
                <div>
                  <h3 className="font-semibold">Case notes</h3>
                  <ul className="mt-1 space-y-1">
                    {review.caseNotes.map((note, index) => (
                      <li key={index}>{note}</li>
                    ))}
                  </ul>
                </div>
              ) : null}
              {review.taskPrompt ? <MarkdownContent markdown={review.taskPrompt} /> : null}
              <div>
                <h3 className="font-semibold">Your letter</h3>
                <p className="mt-1 whitespace-pre-wrap rounded-2xl border border-border bg-background-light p-4">{review.letter || 'No letter was written.'}</p>
              </div>
              {review.modelAnswer ? (
                <div>
                  <h3 className="font-semibold">Model answer</h3>
                  <p className="mt-1 whitespace-pre-wrap rounded-2xl border border-border bg-background-light p-4">{review.modelAnswer}</p>
                </div>
              ) : null}
            </div>
          ) : (
            <Button size="sm" variant="outline" loading={reviewBusy} disabled={reviewBusy} onClick={() => void showReview()}>
              Show Writing review
            </Button>
          )}
          {reviewError ? <InlineAlert variant="info">{reviewError}</InlineAlert> : null}
        </Card>
      </section>

      {history.length > 1 ? (
        <section className="space-y-3">
          <LearnerSurfaceSectionHeader title="Compared with your other Mocks" description="Practice Mock results only, oldest first." />
          <Card padding="lg">
            <CandidateScoreChart results={history} targets={targets} />
          </Card>
        </section>
      ) : null}
    </div>
  );
}
