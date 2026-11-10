'use client';

import { useEffect, useState } from 'react';
import { useTranslations } from 'next-intl';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Textarea } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { correctWritingPaperTranscript } from '@/lib/writing/paper-api';
import type { WritingPaperTranscript } from '@/lib/writing/paper-types';
import { toCandidateSafeWritingErrorMessage } from '@/lib/writing/submit-keys';

export interface CorrectTranscriptDialogProps {
  open: boolean;
  attemptId: string;
  transcript: WritingPaperTranscript;
  onClose: () => void;
  /** The correction was accepted for checking; the caller reloads the transcript status. */
  onSent: (next: WritingPaperTranscript) => void;
}

/**
 * After the result (owner decision 10 Nov 2026): the candidate corrects words the transcript misread. Each change is checked
 * against the page photos; a confirmed correction is assessed again free of charge, and the old and new results are both kept.
 */
export function CorrectTranscriptDialog({ open, attemptId, transcript, onClose, onSent }: CorrectTranscriptDialogProps) {
  const t = useTranslations();
  const [text, setText] = useState(transcript.text);
  const [note, setNote] = useState('');
  const [sending, setSending] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // A reopened dialog starts from the transcript that is assessed now.
  useEffect(() => {
    if (open) {
      setText(transcript.text);
      setNote('');
      setError(null);
    }
  }, [open, transcript.text]);

  const send = async () => {
    if (sending || !text.trim() || text === transcript.text) return;
    setSending(true);
    setError(null);
    try {
      const next = await correctWritingPaperTranscript(attemptId, text, note.trim() || undefined);
      onSent(next);
      onClose();
    } catch (err) {
      setError(toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.correct.error')));
    } finally {
      setSending(false);
    }
  };

  return (
    <Modal open={open} onClose={() => { if (!sending) onClose(); }} title={t('writing.paperMode.correct.title')} size="lg">
      <form
        className="space-y-4"
        onSubmit={(event) => {
          event.preventDefault();
          void send();
        }}
      >
        <p className="text-sm text-muted">{t('writing.paperMode.correct.intro')}</p>
        <p className="text-sm font-semibold text-navy">
          {t('writing.paperMode.correct.limit', { percent: transcript.maxChangePercent ?? 10 })}
        </p>
        {/* The transcript is the candidate's own English letter. */}
        <Textarea
          id="paper-correct-transcript-text"
          label={t('writing.paperMode.correct.textLabel')}
          value={text}
          rows={16}
          dir="ltr"
          spellCheck={false}
          onChange={(event) => setText(event.target.value)}
          className="font-sans text-sm leading-relaxed"
        />
        <Textarea
          id="paper-correct-transcript-note"
          label={t('writing.paperMode.correct.noteLabel')}
          value={note}
          maxLength={600}
          onChange={(event) => setNote(event.target.value)}
        />
        {error ? <InlineAlert variant="error" live="polite">{error}</InlineAlert> : null}
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" variant="outline" onClick={onClose} disabled={sending}>{t('writing.paperMode.report.cancel')}</Button>
          <Button type="submit" loading={sending} disabled={sending || !text.trim() || text === transcript.text}>
            {t('writing.paperMode.correct.send')}
          </Button>
        </div>
      </form>
    </Modal>
  );
}
