'use client';

import { useEffect, useId, useRef, useState } from 'react';
import Link from 'next/link';
import { useTranslations } from 'next-intl';
import { ArrowRight, Check } from 'lucide-react';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { getWritingPaperAvailability } from '@/lib/writing/paper-api';
import type { WritingPaperAvailability } from '@/lib/writing/paper-types';
import { cn } from '@/lib/utils';
import {
  resolveInitialWritingFormat,
  storeWritingFormat,
  writeUrlWritingFormat,
  type WritingFormat,
} from './paper-utils';

export interface WritingFormatPickerProps {
  /** Controlled value. Omit to let the picker keep its own state. */
  value?: WritingFormat;
  onChange?: (format: WritingFormat) => void;
  /** When given, a "Continue" button links to the returned path for the chosen format. */
  continueHref?: (format: WritingFormat) => string;
  /** Reports the availability lookup (null while loading or when it failed), so a page can react to it. */
  onAvailability?: (availability: WritingPaperAvailability | null) => void;
  className?: string;
}

const CARD_BASE =
  'flex h-full min-h-11 flex-col rounded-2xl border bg-surface p-4 transition-[border-color,background-color,box-shadow] duration-150 peer-focus-visible:ring-2 peer-focus-visible:ring-primary peer-focus-visible:ring-offset-2';

/**
 * Two large format cards on the Writing hub / library: Computer-Based (the existing flow) and
 * Paper-Based. Remembers the last choice (URL `?format=` first, then this device) but never hides
 * the other option. The Paper card is hidden, with a short note, when the server says it is off.
 */
export function WritingFormatPicker({ value, onChange, continueHref, onAvailability, className }: WritingFormatPickerProps) {
  const t = useTranslations();
  const groupName = useId();
  const [internal, setInternal] = useState<WritingFormat>('computer');
  const [availability, setAvailability] = useState<WritingPaperAvailability | null>(null);
  const [availabilityLoaded, setAvailabilityLoaded] = useState(false);
  const controlled = value !== undefined;
  const selected = controlled ? value : internal;

  // Latest callbacks without re-running the effects below.
  const onChangeRef = useRef(onChange);
  onChangeRef.current = onChange;
  const onAvailabilityRef = useRef(onAvailability);
  onAvailabilityRef.current = onAvailability;

  // Resolve the remembered format once, after mount (the server render has no URL or storage).
  useEffect(() => {
    const initial = resolveInitialWritingFormat();
    setInternal(initial);
    onChangeRef.current?.(initial);
  }, []);

  useEffect(() => {
    let cancelled = false;
    getWritingPaperAvailability()
      .then((result) => {
        if (cancelled) return;
        setAvailability(result);
      })
      .catch(() => {
        if (!cancelled) setAvailability(null);
      })
      .finally(() => {
        if (!cancelled) setAvailabilityLoaded(true);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  useEffect(() => {
    if (availabilityLoaded) onAvailabilityRef.current?.(availability);
  }, [availability, availabilityLoaded]);

  const paperEnabled = availability?.enabled === true;

  // A remembered Paper choice must not strand the learner when Paper is switched off.
  useEffect(() => {
    if (!availabilityLoaded || paperEnabled || selected !== 'paper') return;
    setInternal('computer');
    onChangeRef.current?.('computer');
  }, [availabilityLoaded, paperEnabled, selected]);

  const choose = (format: WritingFormat) => {
    storeWritingFormat(format);
    writeUrlWritingFormat(format);
    setInternal(format);
    onChange?.(format);
  };

  // The Free Practice Campaign funds a covered start first, so no credit price is described while it does. The learner's real PAID
  // balance stays visible as normal (a covered learner with nothing purchased sees no "0 remaining" line).
  const credits = availability?.freePractice ? null : availability?.creditsPerAssessment;
  const hasPaidBalance = availability != null && (availability.unlimited || availability.remainingAssessments > 0);
  const remaining = availability && (!availability.freePractice || hasPaidBalance)
    ? availability.unlimited
      ? t('writing.paperMode.picker.unlimited')
      : t('writing.paperMode.picker.remaining', { count: availability.remainingAssessments })
    : null;

  const options: { format: WritingFormat; letter: string; title: string; description: string; badge: string | null }[] = [
    {
      format: 'computer',
      letter: 'T',
      title: t('writing.paperMode.picker.computer.title'),
      description: t('writing.paperMode.picker.computer.description'),
      badge: t('writing.paperMode.picker.computer.badge'),
    },
    ...(paperEnabled
      ? [
          {
            format: 'paper' as const,
            letter: 'P',
            title: t('writing.paperMode.picker.paper.title'),
            description: t('writing.paperMode.picker.paper.description'),
            badge: null,
          },
        ]
      : []),
  ];

  return (
    <Card padding="md" className={cn('space-y-4', className)} data-testid="writing-format-picker">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-base font-bold text-navy">{t('writing.paperMode.picker.title')}</h2>
        {paperEnabled && credits != null ? (
          <Badge variant="warning" size="sm">{t('writing.paperMode.picker.credits', { count: credits })}</Badge>
        ) : null}
      </div>

      <div
        role="radiogroup"
        aria-label={t('writing.paperMode.picker.groupLabel')}
        className={cn('grid grid-cols-1 gap-3', options.length > 1 && 'sm:grid-cols-2')}
      >
        {options.map((option) => {
          const active = selected === option.format;
          return (
            <label key={option.format} className="relative block cursor-pointer">
              <input
                type="radio"
                name={groupName}
                value={option.format}
                checked={active}
                onChange={() => choose(option.format)}
                className="peer sr-only"
              />
              <span
                className={cn(
                  CARD_BASE,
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
                <span className="mt-1 flex-1 text-sm leading-snug text-muted">{option.description}</span>
                <span className="mt-3 flex flex-wrap gap-1.5">
                  {option.badge ? <Badge variant="muted" size="sm">{option.badge}</Badge> : null}
                  {active ? <Badge variant="success" size="sm">{t('writing.paperMode.picker.selected')}</Badge> : null}
                </span>
              </span>
            </label>
          );
        })}
      </div>

      {availabilityLoaded && !paperEnabled ? (
        <p className="text-sm text-muted" role="status">{t('writing.paperMode.picker.unavailable')}</p>
      ) : null}

      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-xs text-muted">
          {t('writing.paperMode.picker.sharedNotes')}
          {paperEnabled && remaining ? <span className="ms-2 font-semibold text-navy">{remaining}</span> : null}
        </p>
        {continueHref ? (
          <Button asChild>
            <Link href={continueHref(selected)}>
              {t('writing.paperMode.picker.continue')} <ArrowRight className="h-4 w-4 rtl:rotate-180" aria-hidden="true" />
            </Link>
          </Button>
        ) : null}
      </div>
    </Card>
  );
}
