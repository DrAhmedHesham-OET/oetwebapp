'use client';

import { Laptop } from 'lucide-react';
import Link from 'next/link';
import { SaveStatus } from '@/components/settings/save-status';
import { Card } from '@/components/ui/card';
import { Skeleton } from '@/components/ui/skeleton';
import { useExamFormat } from '@/hooks/use-exam-format';
import { cn } from '@/lib/utils';

/**
 * Settings > Study > Computer / Paper selection (owner handover 2 Nov 2026, section 05). Reads and writes the same preference as
 * the home allowance panel, the catalogue and the /goals form (hooks/use-exam-format), and saves the moment a choice is made.
 */
export function ExamFormatSelector() {
  const { isLearner, ready, mode, setMode, saveState, error, isSaving, paperEligible, modeOptions } = useExamFormat();

  if (!isLearner) return null;
  // Paper-Based is Medicine and Nursing only (product rule 5 Dec 2026): for every other profession it is not listed at all, never shown
  // disabled. A stored Paper value from before is shown as a note, never rewritten here.
  const storedPaperOnly = !paperEligible && mode === 'paper';

  return (
    <Card id="exam-format" className="scroll-mt-24 space-y-4">
      <div className="flex items-start gap-3">
        <span className="flex h-11 w-11 shrink-0 items-center justify-center rounded-xl bg-lavender text-primary">
          <Laptop className="h-5 w-5" aria-hidden="true" />
        </span>
        <div className="min-w-0">
          <h3 className="text-base font-semibold text-navy">{paperEligible ? 'Computer / Paper selection' : 'Exam format'}</h3>
          <p className="mt-0.5 text-sm text-muted">
            {paperEligible
              ? 'Tell us how you will sit the OET. Paper-Based hides the website Listening and Reading exams; nothing is removed, and you can switch back at any time.'
              : 'Tell us how you will sit the OET. Your courses and packages are Computer-Based.'}
          </p>
        </div>
      </div>

      {storedPaperOnly ? (
        <p className="rounded-xl bg-background-light px-3 py-2.5 text-sm text-muted">
          Your account is currently set to Paper-Based from an earlier choice. Nothing has changed on your account.
          Choose an option below to change it.
        </p>
      ) : null}

      {!ready ? (
        <Skeleton className="h-28 rounded-xl" />
      ) : (
        <fieldset disabled={isSaving} className="space-y-2">
          <legend className="sr-only">Exam format</legend>
          {modeOptions.map((option) => {
            const selected = mode === option.value;
            const inputId = `exam-format-${option.value}`;
            return (
              <label
                key={option.value}
                htmlFor={inputId}
                className={cn(
                  'flex min-h-11 cursor-pointer items-start gap-3 rounded-xl border px-4 py-3 transition-colors',
                  'focus-within:ring-2 focus-within:ring-primary focus-within:ring-offset-2',
                  selected ? 'border-primary/40 bg-primary/5' : 'border-border bg-surface hover:border-border-hover',
                )}
              >
                <input
                  id={inputId}
                  type="radio"
                  name="exam-format"
                  value={option.value}
                  checked={selected}
                  onChange={() => { void setMode(option.value); }}
                  className="mt-1 h-4 w-4 accent-primary"
                />
                <span className="min-w-0">
                  <span className="block text-sm font-semibold text-navy">{option.label}</span>
                  <span className="block text-sm text-muted">{option.description}</span>
                </span>
              </label>
            );
          })}
        </fieldset>
      )}

      <p className="text-xs text-muted">
        Changing this never changes what you have paid for, your access dates or an official OET booking.{' '}
        <Link href="/goals" className="font-semibold text-primary hover:text-primary-dark">Plan your exam date and goals</Link>
      </p>
      <SaveStatus state={saveState} error={error} savedLabel="Exam format saved" />
    </Card>
  );
}
