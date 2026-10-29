'use client';

import Link from 'next/link';
import { BookOpen, FilePenLine, Headphones, Mic } from 'lucide-react';
import type { ReactNode } from 'react';
import type { MyEntitlementSnapshot } from '@/lib/api';
import type { AiPackageCreditSnapshot } from '@/lib/billing-types';
import { examFormatFromGoalMode, examFormatLabel } from '@/lib/billing/exam-format';
import { hasVisibleCreditActivity } from './credit-balance-card';

/** At or above this a "startable activities" figure means no cap (the API sends int.MaxValue for unlimited). */
const UNLIMITED_ACTIVITY_THRESHOLD = 1_000_000;

interface AllowanceTile {
  key: string;
  label: string;
  value: string;
  caption?: string;
  icon: ReactNode;
}

function Tile({ tile }: { tile: AllowanceTile }) {
  return (
    <li
      data-testid={`allowance-${tile.key}`}
      className="flex items-start gap-3 rounded-xl border border-border bg-background-light px-3 py-2.5"
    >
      <span className="mt-0.5 flex h-8 w-8 shrink-0 items-center justify-center rounded-lg bg-lavender text-primary">
        {tile.icon}
      </span>
      <span className="min-w-0">
        <span className="block text-sm font-bold tabular-nums text-navy">{tile.value}</span>
        <span className="block text-xs font-semibold text-navy">{tile.label}</span>
        {tile.caption ? <span className="block text-xs text-muted">{tile.caption}</span> : null}
      </span>
    </li>
  );
}

/** Whole Writing assessments / Speaking cards the learner can start on the website, or "Unlimited". */
function activitiesValue(unlimited: boolean | undefined, activities: number | undefined, dedicatedCredits: number): string {
  if (unlimited) return 'Unlimited';
  const count = activities ?? Math.floor(dedicatedCredits / 2);
  if (count >= UNLIMITED_ACTIVITY_THRESHOLD) return 'Unlimited';
  return String(Math.max(0, count));
}

/** Whole Listening / Reading exams on the website; `null` in the snapshot means Unlimited for the validity window. */
function examsValue(unlimited: boolean | undefined, remaining: number | null): string {
  if (unlimited || remaining === null) return 'Unlimited';
  return String(Math.max(0, remaining));
}

function isPositive(value: string): boolean {
  return value === 'Unlimited' || Number(value) > 0;
}

export interface AllowanceSummaryProps {
  entitlement: MyEntitlementSnapshot | null;
  credits: AiPackageCreditSnapshot | null;
  /** The learner's saved goal `targetExamMode`. `paper` hides the website Listening and Reading exams. */
  examMode?: string | null;
}

/**
 * The learner home's two allowances, never mixed (owner brief 28 Oct 2026):
 *  - Personal expert feedback: the fixed number of Writing letters Dr Ahmed Hesham corrects and private Speaking
 *    sessions with an expert tutor that come with the course (from the entitlement snapshot);
 *  - Website practice: the Writing assessments, Speaking cards, Listening exams and Reading exams on the website
 *    (from the credit snapshot, shown as how many can be started, "Unlimited" for an Ultimate holder).
 * Counts only: never provider or model names, never raw credits for these four.
 */
export function AllowanceSummary({ entitlement, credits, examMode }: AllowanceSummaryProps) {
  const format = examFormatFromGoalMode(examMode);
  const paper = format === 'paper';

  const letters = entitlement?.hasEligibleSubscription ? entitlement.writingAssessmentsRemaining : 0;
  const sessions = entitlement?.hasEligibleSubscription ? entitlement.speakingSessionsRemaining : 0;
  const personalTiles: AllowanceTile[] = [];
  if (letters > 0) {
    personalTiles.push({
      key: 'personal-letters',
      label: letters === 1 ? 'Personal Writing Letter Assessment left' : 'Personal Writing Letter Assessments left',
      value: String(letters),
      caption: 'Corrected by Dr Ahmed Hesham',
      icon: <FilePenLine className="h-4 w-4" aria-hidden="true" />,
    });
  }
  if (sessions > 0) {
    personalTiles.push({
      key: 'private-session',
      label: sessions === 1 ? 'Private Speaking Session left' : 'Private Speaking Sessions left',
      value: String(sessions),
      caption: 'With an expert tutor',
      icon: <Mic className="h-4 w-4" aria-hidden="true" />,
    });
  }

  const hasWebsite = credits != null && hasVisibleCreditActivity(credits);
  const websiteTiles: AllowanceTile[] = [];
  let sharedPool = false;
  if (credits && hasWebsite) {
    sharedPool = credits.flexibleCredits > 0 || (credits.sharedCredits ?? 0) > 0;
    const candidates: AllowanceTile[] = [
      {
        key: 'website-writing',
        label: 'Writing Assessments on our website',
        value: activitiesValue(credits.writingUnlimited, credits.availableWritingActivities, credits.writingOnlyCredits),
        icon: <FilePenLine className="h-4 w-4" aria-hidden="true" />,
      },
      {
        key: 'website-speaking',
        label: 'Speaking Cards on our website',
        value: activitiesValue(credits.speakingUnlimited, credits.availableSpeakingActivities, credits.speakingOnlyCredits),
        icon: <Mic className="h-4 w-4" aria-hidden="true" />,
      },
    ];
    // Paper-Based candidates do not list the website Listening / Reading exams (nothing is removed from their account).
    if (!paper) {
      candidates.push(
        {
          key: 'website-listening',
          label: 'Listening Exams on our website',
          value: examsValue(credits.listeningUnlimited, credits.listeningTestsRemaining),
          icon: <Headphones className="h-4 w-4" aria-hidden="true" />,
        },
        {
          key: 'website-reading',
          label: 'Reading Exams on our website',
          value: examsValue(credits.readingUnlimited, credits.readingTestsRemaining),
          icon: <BookOpen className="h-4 w-4" aria-hidden="true" />,
        },
      );
    }
    websiteTiles.push(...candidates.filter((tile) => isPositive(tile.value)));
  }

  if (personalTiles.length === 0 && !hasWebsite) return null;

  return (
    <section aria-label="Your allowances" className="space-y-4 rounded-2xl border border-border bg-surface p-4 shadow-sm">
      {personalTiles.length > 0 ? (
        <div data-testid="allowance-personal">
          <h2 className="text-base font-semibold text-navy">Personal expert feedback</h2>
          <p className="mt-0.5 text-xs text-muted">A fixed number that comes with your course.</p>
          <ul className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-2">
            {personalTiles.map((tile) => (
              <Tile key={tile.key} tile={tile} />
            ))}
          </ul>
        </div>
      ) : null}

      {hasWebsite ? (
        <div data-testid="allowance-website">
          <h2 className="text-base font-semibold text-navy">Website practice</h2>
          <p className="mt-0.5 text-xs text-muted">Practise on the website whenever you like.</p>
          {websiteTiles.length > 0 ? (
            <ul className="mt-3 grid grid-cols-1 gap-2 sm:grid-cols-2">
              {websiteTiles.map((tile) => (
                <Tile key={tile.key} tile={tile} />
              ))}
            </ul>
          ) : (
            <p className="mt-3 rounded-xl bg-background-light px-3 py-2.5 text-sm text-muted">
              No website practice left right now.{' '}
              <Link href="/ai-packages?tab=separate" className="font-semibold text-primary hover:text-primary-dark">
                See practice packages
              </Link>
            </p>
          )}
          {sharedPool && websiteTiles.length > 0 ? (
            <p className="mt-2 text-xs text-muted">
              Flexible and Shared credits can fund a Writing assessment or a Speaking card, but each credit is spent once.
            </p>
          ) : null}
        </div>
      ) : null}

      <p className="border-t border-border/70 pt-3 text-xs text-muted">
        {format ? (
          <>
            Exam format: <span className="font-semibold text-navy">{examFormatLabel(format)}</span>
            {' · '}
            <Link href="/goals" className="font-semibold text-primary hover:text-primary-dark">
              Switch to {examFormatLabel(paper ? 'computer' : 'paper')}
            </Link>
          </>
        ) : (
          <>
            Exam format not set{' · '}
            <Link href="/goals" className="font-semibold text-primary hover:text-primary-dark">
              Set your exam format
            </Link>
          </>
        )}
      </p>
    </section>
  );
}
