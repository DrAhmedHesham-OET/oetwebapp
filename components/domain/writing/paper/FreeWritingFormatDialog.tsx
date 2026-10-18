'use client';

import { useEffect, useId, useState } from 'react';
import { useRouter } from 'next/navigation';
import { useTranslations } from 'next-intl';
import { Check } from 'lucide-react';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';
import { getWritingPaperAvailability } from '@/lib/writing/paper-api';
import { cn } from '@/lib/utils';
import { PaperStartDialog } from './PaperStartDialog';
import { resolveInitialWritingFormat, storeWritingFormat, type WritingFormat } from './paper-utils';

export interface FreeWritingFormatDialogProps {
  open: boolean;
  /** The learner's own-profession free sample (server-chosen). */
  scenarioId: string;
  /** The server's start route for the Computer-Based format. */
  computerHref: string;
  onClose: () => void;
}

/**
 * Free Writing Mock, step 1 (owner Final Fix Pack, 17 Oct 2026): the free card opens the Computer-Based / Paper-Based choice
 * for the learner's preconfigured sample. Computer-Based goes to the existing typing workspace; Paper-Based opens the same
 * Paper start popup as a paid attempt. Neither takes a Writing credit: the server pins the free sample at start and grading.
 */
export function FreeWritingFormatDialog({ open, scenarioId, computerHref, onClose }: FreeWritingFormatDialogProps) {
  const t = useTranslations();
  const router = useRouter();
  const groupName = useId();
  const [format, setFormat] = useState<WritingFormat>('computer');
  const [paperEnabled, setPaperEnabled] = useState(false);
  const [paperOpen, setPaperOpen] = useState(false);

  useEffect(() => {
    if (!open) return;
    let cancelled = false;
    setFormat(resolveInitialWritingFormat());
    getWritingPaperAvailability()
      .then((availability) => {
        if (cancelled) return;
        const enabled = availability.enabled === true;
        setPaperEnabled(enabled);
        // A remembered Paper choice must not strand the learner when Paper is switched off.
        if (!enabled) setFormat('computer');
      })
      .catch(() => {
        if (cancelled) return;
        setPaperEnabled(false);
        setFormat('computer');
      });
    return () => {
      cancelled = true;
    };
  }, [open]);

  const options: { format: WritingFormat; letter: string; title: string; description: string }[] = [
    {
      format: 'computer',
      letter: 'T',
      title: t('writing.paperMode.picker.computer.title'),
      description: t('writing.paperMode.picker.computer.description'),
    },
    ...(paperEnabled
      ? [
          {
            format: 'paper' as const,
            letter: 'P',
            title: t('writing.paperMode.picker.paper.title'),
            description: t('writing.paperMode.picker.paper.description'),
          },
        ]
      : []),
  ];

  const handleContinue = () => {
    storeWritingFormat(format);
    if (format === 'paper') {
      setPaperOpen(true);
      return;
    }
    onClose();
    router.push(computerHref);
  };

  return (
    <>
      <Modal open={open && !paperOpen} onClose={onClose} title={t('freeSample.writing.format.title')} size="md">
        <div className="space-y-4" data-testid="free-writing-format-dialog">
          <p className="text-sm text-muted">{t('freeSample.writing.format.note')}</p>

          <div
            role="radiogroup"
            aria-label={t('writing.paperMode.picker.groupLabel')}
            className={cn('grid grid-cols-1 gap-3', options.length > 1 && 'sm:grid-cols-2')}
          >
            {options.map((option) => {
              const active = format === option.format;
              return (
                <label key={option.format} className="relative block cursor-pointer">
                  <input
                    type="radio"
                    name={groupName}
                    value={option.format}
                    checked={active}
                    onChange={() => setFormat(option.format)}
                    className="peer sr-only"
                  />
                  <span
                    className={cn(
                      'flex h-full min-h-11 flex-col rounded-2xl border bg-surface p-4 transition-[border-color,background-color,box-shadow] duration-150 peer-focus-visible:ring-2 peer-focus-visible:ring-primary peer-focus-visible:ring-offset-2',
                      active ? 'border-primary bg-primary/5 ring-1 ring-primary/30' : 'border-border hover:border-border-hover',
                    )}
                  >
                    <span className="flex items-start justify-between gap-2">
                      <span
                        className="inline-flex h-10 w-10 items-center justify-center rounded-xl bg-lavender text-base font-black text-primary-dark"
                        aria-hidden="true"
                      >
                        {option.letter}
                      </span>
                      {active ? <Check className="h-5 w-5 text-primary" aria-hidden="true" /> : null}
                    </span>
                    <span className="mt-3 text-base font-bold text-navy">{option.title}</span>
                    <span className="mt-1 text-sm leading-snug text-muted">{option.description}</span>
                  </span>
                </label>
              );
            })}
          </div>

          <p className="text-xs text-muted">{t('writing.paperMode.picker.sharedNotes')}</p>

          <div className="flex flex-wrap justify-end gap-2">
            <Button variant="outline" onClick={onClose}>
              {t('writing.paperMode.start.cancel')}
            </Button>
            <Button onClick={handleContinue} data-testid="free-writing-format-continue">
              {t('writing.paperMode.picker.continue')}
            </Button>
          </div>
        </div>
      </Modal>

      <PaperStartDialog
        open={open && paperOpen}
        scenarioId={scenarioId}
        caseTitle={t('writing.hub.freeSample.title')}
        freeSample
        // Cancel goes back to the format choice (owner answer, 18 Oct 2026), so the candidate can switch format.
        onClose={() => setPaperOpen(false)}
      />
    </>
  );
}
