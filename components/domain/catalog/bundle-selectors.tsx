'use client';

import Link from 'next/link';
import { cn } from '@/lib/utils';
import {
  COURSE_CATEGORY_IDS,
  courseCategoryLabel,
  type CourseCategoryId,
} from '@/lib/billing/course-category';
import type { BundleExamFormat, CatalogBundleFormat, CatalogBundleProfession } from '@/lib/types/catalog-bundles';
import type { ExamFormatSaveState } from './bundle-selection';

const chipClassName = (active: boolean) =>
  cn(
    'pressable min-h-11 rounded-control border px-3.5 text-sm font-semibold focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
    active
      ? 'border-primary/30 bg-primary/10 text-primary'
      : 'hover-primary border-border bg-surface text-muted',
  );

const FORMAT_FALLBACK: CatalogBundleFormat[] = [
  { id: 'computer', label: 'Computer-Based' },
  { id: 'paper', label: 'Paper-Based' },
];

export interface ProfessionSelectorProps {
  value: CourseCategoryId;
  onChange: (profession: CourseCategoryId) => void;
  /** Labels from the catalogue response; the built-in category labels fill in when it carries none. */
  professions?: CatalogBundleProfession[];
  /** The signed-in learner's own category: a short note appears when another category is selected. */
  ownCategory?: CourseCategoryId | null;
}

/** The five course categories (Medicine, Nursing, Pharmacy, Physiotherapy, Modified Allied Health). */
export function ProfessionSelector({ value, onChange, professions, ownCategory }: ProfessionSelectorProps) {
  const labelFor = (id: CourseCategoryId) =>
    professions?.find((profession) => profession.id === id)?.label ?? courseCategoryLabel(id);
  return (
    <div>
      <p id="bundle-profession-label" className="eyebrow text-muted">
        Your profession
      </p>
      <div role="group" aria-labelledby="bundle-profession-label" className="mt-2 flex flex-wrap gap-1.5">
        {COURSE_CATEGORY_IDS.map((id) => (
          <button
            key={id}
            type="button"
            onClick={() => onChange(id)}
            aria-pressed={id === value}
            className={chipClassName(id === value)}
          >
            {labelFor(id)}
          </button>
        ))}
      </div>
      {ownCategory && ownCategory !== value ? (
        <p className="mt-2 text-xs text-muted">
          Your profile profession is {labelFor(ownCategory)}, and checkout offers the courses for that profession. To
          buy for another one,{' '}
          <Link href="/goals" className="font-semibold text-primary underline-offset-2 hover:underline">
            update your profession first
          </Link>
          .
        </p>
      ) : null}
    </div>
  );
}

export interface ExamFormatSelectorProps {
  value: BundleExamFormat;
  onChange: (format: BundleExamFormat) => void;
  formats?: CatalogBundleFormat[];
  saveState?: ExamFormatSaveState;
  signedIn?: boolean;
  /** No format has been chosen yet: no chip is shown as selected and the helper asks for a choice. */
  unchosen?: boolean;
}

/** Paper-Based / Computer-Based: the price is the same, the practice included differs. */
export function ExamFormatSelector({ value, onChange, formats, saveState = 'idle', signedIn, unchosen = false }: ExamFormatSelectorProps) {
  const options = formats && formats.length > 0 ? formats : FORMAT_FALLBACK;
  return (
    <div>
      <p id="bundle-format-label" className="eyebrow text-muted">
        Your exam format
      </p>
      <div role="group" aria-labelledby="bundle-format-label" className="mt-2 flex flex-wrap gap-1.5">
        {options.map((option) => (
          <button
            key={option.id}
            type="button"
            onClick={() => onChange(option.id)}
            aria-pressed={!unchosen && option.id === value}
            className={chipClassName(!unchosen && option.id === value)}
          >
            {option.label}
          </button>
        ))}
      </div>
      <p className="mt-2 text-xs text-muted" aria-live="polite">
        {unchosen
          ? 'Choose your exam format. The price is the same for both; Computer-Based candidates also get the website Listening and Reading exams.'
          : saveState === 'saving'
          ? 'Saving your exam format…'
          : saveState === 'saved'
            ? 'Saved to your profile, so your access follows your exam format.'
            : saveState === 'error'
              ? 'Could not save this to your profile just now. Your choice is kept on this device.'
              : signedIn
                ? 'The price is the same for both formats. Your choice is saved to your profile.'
                : 'The price is the same for both formats. Your choice decides which practice is included.'}
      </p>
    </div>
  );
}
