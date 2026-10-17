'use client';

import { useState } from 'react';
import { useTranslations } from 'next-intl';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Input, Select, Textarea } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { reportWritingPaperTranscriptionError } from '@/lib/writing/paper-api';
import { toCandidateSafeWritingErrorMessage } from '@/lib/writing/submit-keys';

export interface ReportTranscriptionErrorDialogProps {
  open: boolean;
  attemptId: string;
  pageCount: number;
  onClose: () => void;
}

/** "The text you assessed is not what I wrote": an optional page, the wrong passage, and a note. */
export function ReportTranscriptionErrorDialog({ open, attemptId, pageCount, onClose }: ReportTranscriptionErrorDialogProps) {
  const t = useTranslations();
  const [pageNo, setPageNo] = useState('');
  const [span, setSpan] = useState('');
  const [note, setNote] = useState('');
  const [sending, setSending] = useState(false);
  const [sent, setSent] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const canSend = (span.trim() !== '' || note.trim() !== '') && !sending;

  const close = () => {
    onClose();
    // Reset after the exit animation so a reopened dialog starts clean.
    window.setTimeout(() => {
      setPageNo('');
      setSpan('');
      setNote('');
      setSent(false);
      setError(null);
    }, 300);
  };

  const send = async () => {
    if (!canSend) return;
    setSending(true);
    setError(null);
    try {
      await reportWritingPaperTranscriptionError(attemptId, {
        pageNo: pageNo ? Number(pageNo) : undefined,
        span: span.trim() || undefined,
        note: note.trim() || undefined,
      });
      setSent(true);
    } catch (err) {
      setError(toCandidateSafeWritingErrorMessage(err, t('writing.paperMode.report.error')));
    } finally {
      setSending(false);
    }
  };

  const pageOptions = [
    { value: '', label: t('writing.paperMode.report.anyPage') },
    ...Array.from({ length: pageCount }, (_, index) => ({
      value: String(index + 1),
      label: t('writing.paperMode.upload.pageLabel', { page: index + 1 }),
    })),
  ];

  return (
    // Closing mid-send would let the reply land after the reset and reopen on "Thank you".
    <Modal open={open} onClose={() => { if (!sending) close(); }} title={t('writing.paperMode.report.title')} size="md">
      {sent ? (
        <div className="space-y-4">
          <InlineAlert variant="success" live="polite">{t('writing.paperMode.report.thanks')}</InlineAlert>
          <div className="flex justify-end">
            <Button onClick={close}>{t('writing.paperMode.report.close')}</Button>
          </div>
        </div>
      ) : (
        <form
          className="space-y-4"
          onSubmit={(event) => {
            event.preventDefault();
            void send();
          }}
        >
          <p className="text-sm text-muted">{t('writing.paperMode.report.intro')}</p>
          {pageCount > 1 ? (
            <Select
              label={t('writing.paperMode.report.pageLabel')}
              value={pageNo}
              onChange={(event) => setPageNo(event.target.value)}
              options={pageOptions}
            />
          ) : null}
          <Input
            label={t('writing.paperMode.report.spanLabel')}
            hint={t('writing.paperMode.report.spanHint')}
            value={span}
            maxLength={300}
            onChange={(event) => setSpan(event.target.value)}
            dir="ltr"
          />
          <Textarea
            label={t('writing.paperMode.report.noteLabel')}
            value={note}
            maxLength={1000}
            onChange={(event) => setNote(event.target.value)}
          />
          {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
          <div className="flex flex-wrap justify-end gap-2">
            <Button type="button" variant="outline" onClick={close} disabled={sending}>{t('writing.paperMode.report.cancel')}</Button>
            <Button type="submit" loading={sending} disabled={!canSend}>{t('writing.paperMode.report.send')}</Button>
          </div>
        </form>
      )}
    </Modal>
  );
}
