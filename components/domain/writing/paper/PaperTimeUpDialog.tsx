'use client';

import { useTranslations } from 'next-intl';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';

export interface PaperTimeUpDialogProps {
  open: boolean;
  /** The only way out: the learner confirms and moves on to the upload stage. */
  onContinue: () => void;
}

/**
 * Blocking notice when Writing time ends. It has no close button and ignores Escape and a click
 * outside (`dismissible={false}`): the learner must read it and press Continue.
 */
export function PaperTimeUpDialog({ open, onContinue }: PaperTimeUpDialogProps) {
  const t = useTranslations();
  return (
    <Modal open={open} onClose={onContinue} dismissible={false} title={t('writing.paperMode.timeUp.title')} size="sm">
      <div className="space-y-4">
        <p className="text-sm leading-6 text-navy">
          {t('writing.paperMode.timeUp.body')}
        </p>
        <div className="flex justify-end">
          <Button onClick={onContinue}>{t('writing.paperMode.timeUp.continue')}</Button>
        </div>
      </div>
    </Modal>
  );
}
