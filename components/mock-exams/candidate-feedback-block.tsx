'use client';

import { useEffect, useState } from 'react';
import { Download } from 'lucide-react';
import { errorText } from '@/components/mock-exams/candidate-mock-ui';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { MarkdownContent } from '@/components/ui/markdown-content';
import { fetchMockExamAssessmentFile, type MockExamFeedback } from '@/lib/api/mock-exams';
import { isNativeDownloadPlatform, saveBlobNative } from '@/lib/mobile/file-download';

export async function saveFile(blob: Blob, filename: string) {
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

/** Written feedback, criteria, voice feedback and an optional document from a published Mock assessment. */
export function FeedbackBlock({ title, feedback }: { title: string; feedback: MockExamFeedback }) {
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
