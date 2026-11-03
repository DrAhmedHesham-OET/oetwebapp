'use client';

import { useEffect, useState, type ReactNode } from 'react';
import Link from 'next/link';
import { ClipboardList, History } from 'lucide-react';
import { LearnerPageHero } from '@/components/domain/learner-surface';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { EmptyState, ErrorState } from '@/components/ui/empty-error';
import { MotionItem } from '@/components/ui/motion-primitives';
import { Skeleton } from '@/components/ui/skeleton';
import { PRIMARY_SKILLS, SKILL_LABELS, confidenceLabel, headlineText } from '@/components/placement/placement-shared';
import {
  fetchPlacementHistory,
  type PlacementHistoryItem,
  type PlacementHistorySkill,
  type PlacementHistorySkillChange,
} from '@/lib/api/placement';
import { readErrorMessage } from '@/lib/read-error-message';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { formatLocaleInTimeZone } from '@/lib/domain/local-time';

function formatDate(value: string, timeZone: string): string {
  return formatLocaleInTimeZone(value, timeZone, 'date', undefined, { year: 'numeric', month: 'long', day: 'numeric' }, '');
}

/** "B1", "B1–B2", or null when the skill has no level in this attempt. */
function skillLevel(skill: PlacementHistorySkill | undefined): string | null {
  if (!skill || skill.status !== 'measured') return null;
  return skill.range ?? skill.band;
}

function skillChipText(key: string, skill: PlacementHistorySkill | undefined): string {
  const label = SKILL_LABELS[key] ?? key;
  const level = skillLevel(skill);
  if (level) return `${label} ${level}`;
  if (skill?.status === 'processing') return `${label}: being assessed`;
  // Same wording as the result page: queued for a person is a wait, never "not measured".
  if (skill?.reviewQueued) return `${label}: queued for human review`;
  return `${label}: Not measured`;
}

/** Skills in this attempt whose response is queued for a person, in display order. */
function skillsAwaitingReview(row: PlacementHistoryItem): PlacementHistorySkill[] {
  return PRIMARY_SKILLS.map((key) => row.skills.find((skill) => skill.skill === key)).filter(
    (skill): skill is PlacementHistorySkill => Boolean(skill?.reviewQueued),
  );
}

/** One line per skill: "Reading up from A2 to B1", "Writing unchanged", "Speaking: first measurement". */
function describeChange(change: PlacementHistorySkillChange): string {
  const label = SKILL_LABELS[change.skill] ?? change.skill;
  switch (change.change) {
    case 'up':
      return change.previousBand && change.band ? `${label} up from ${change.previousBand} to ${change.band}` : `${label} improved`;
    case 'down':
      return change.previousBand && change.band ? `${label} down from ${change.previousBand} to ${change.band}` : `${label} is lower`;
    case 'same':
      return `${label} unchanged`;
    case 'new':
      return `${label}: first measurement`;
    default:
      return `${label}: not enough evidence to compare`;
  }
}

function describeHeadlineChange(value: string | null): string | null {
  switch (value) {
    case 'up':
      return 'Overall profile: up';
    case 'down':
      return 'Overall profile: down';
    case 'same':
      return 'Overall profile: unchanged';
    case 'new':
      return 'Overall profile: first measurement';
    default:
      return null;
  }
}

function statusLine(row: PlacementHistoryItem): string {
  if (row.processing) return 'Responses are still being assessed';
  const awaiting = skillsAwaitingReview(row);
  if (awaiting.length > 0) {
    const names = awaiting.map((skill) => SKILL_LABELS[skill.skill] ?? skill.skill).join(' and ');
    return `${names} ${awaiting.length === 1 ? 'is' : 'are'} queued for human review`;
  }
  return row.status === 'completed' ? 'All four skills measured' : 'Partial profile';
}

function methodVersion(row: PlacementHistoryItem): string {
  // The attempt's real method version. Older servers did not send it; those keep
  // the wording/ruleset pair they did send rather than showing "not recorded".
  if (row.methodVersion && row.methodVersion !== 'unknown') return row.methodVersion;
  const parts = [row.wordingVersion, row.rulesetVersion].filter(
    (part, index, all): part is string => Boolean(part) && part !== 'unknown' && all.indexOf(part) === index,
  );
  return parts.length > 0 ? parts.join(' · ') : 'not recorded';
}

function HistoryRow({ row }: { row: PlacementHistoryItem }) {
  const { timeZone } = useLearnerTimeZone();
  const headline = headlineText(row.headlineKind, row.headlineBand, row.headlineRange);
  const change = row.changeSincePrevious;
  const awaiting = skillsAwaitingReview(row);
  // Up/down is shown only when the server says the two attempts can be compared.
  // A server that predates the flag sends nothing, which keeps today's behaviour.
  const notComparable = change !== null && change.comparable === false;
  const changeLines = change && !notComparable
    ? [describeHeadlineChange(change.headlineChange), ...change.skills.map(describeChange)].filter((line): line is string => Boolean(line))
    : [];
  const previousDate = change ? formatDate(change.previousCreatedAt, timeZone) : '';
  const resultHref = `/placement-test/results/${encodeURIComponent(row.id)}`;

  return (
    <Card className="space-y-3">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0 space-y-1">
          <p className="text-sm font-semibold text-navy">Attempt of {formatDate(row.createdAt, timeZone)}</p>
          <p className="text-xs text-muted">
            {statusLine(row)}
            {' · '}Method version {methodVersion(row)}
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-1.5">
          {row.processing ? <Badge variant="warning">Being assessed</Badge> : null}
          {!row.processing && awaiting.length > 0 ? <Badge variant="warning">Awaiting human review</Badge> : null}
          {row.confidence ? <Badge variant="muted">Confidence: {confidenceLabel(row.confidence)}</Badge> : null}
          {row.targetGoal ? <Badge variant="outline">Goal: {row.targetGoal}</Badge> : null}
        </div>
      </div>

      {headline ? <p className="text-sm font-semibold text-navy">{headline}</p> : null}

      <ul className="flex flex-wrap gap-1.5" aria-label="Skill levels">
        {PRIMARY_SKILLS.map((key) => (
          <li key={key}>
            <Badge variant="outline">{skillChipText(key, row.skills.find((skill) => skill.skill === key))}</Badge>
          </li>
        ))}
      </ul>

      {notComparable ? (
        <div className="space-y-1">
          <p className="text-xs font-semibold text-navy">
            Change since your previous attempt{previousDate ? ` (${previousDate})` : ''}
          </p>
          <p className="text-xs text-muted">
            {change?.comparableNote ?? 'Not compared: these two attempts cannot be compared directly.'}
          </p>
        </div>
      ) : null}

      {changeLines.length > 0 ? (
        <div className="space-y-1">
          <p className="text-xs font-semibold text-navy">
            Change since your previous attempt{previousDate ? ` (${previousDate})` : ''}
          </p>
          <ul className="list-disc space-y-0.5 ps-5 text-xs text-muted">
            {changeLines.map((line) => (
              <li key={line}>{line}</li>
            ))}
          </ul>
          {/* A partly comparable pair (Reading and Listening compared, Speaking and Writing not)
              carries a note saying why those skills show "not enough evidence to compare". */}
          {change?.comparableNote ? <p className="text-xs text-muted">{change.comparableNote}</p> : null}
        </div>
      ) : null}

      {row.retestAdvice ? <p className="text-xs text-muted">{row.retestAdvice}</p> : null}

      <div className="flex flex-wrap gap-2">
        <Button asChild size="sm">
          <Link href={resultHref}>View result</Link>
        </Button>
        <Button asChild size="sm" variant="outline">
          <Link href="/placement-test">Retake</Link>
        </Button>
      </div>
    </Card>
  );
}

/**
 * Past placement attempts for the signed-in learner. Rows are the OET-owned
 * `PlacementResults` history — they survive engine-side retention and link
 * to the standalone result view. Each attempt shows its method version, the
 * four skill levels, and how it changed since the attempt before it.
 */
export default function PlacementHistoryPage() {
  const [rows, setRows] = useState<PlacementHistoryItem[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  // Bumped by the error state's Retry button to load the history again.
  const [loadRun, setLoadRun] = useState(0);

  useEffect(() => {
    let cancelled = false;
    fetchPlacementHistory()
      .then((history) => {
        if (!cancelled) setRows(history);
      })
      .catch((err) => {
        if (!cancelled) setError(readErrorMessage(err, 'Could not load your placement history.'));
      });
    return () => {
      cancelled = true;
    };
  }, [loadRun]);

  let body: ReactNode;
  if (error) {
    body = (
      <ErrorState
        title="Placement history unavailable"
        message={error}
        retryLabel="Try again"
        onRetry={() => {
          setError(null);
          setRows(null);
          setLoadRun((count) => count + 1);
        }}
      />
    );
  } else if (!rows) {
    body = (
      <div className="space-y-3" role="status" aria-busy="true" aria-label="Loading your placement history">
        {[0, 1, 2].map((i) => <Skeleton key={i} className="h-20 rounded-2xl" />)}
      </div>
    );
  } else if (rows.length === 0) {
    body = (
      <EmptyState
        icon={<ClipboardList className="h-7 w-7" aria-hidden="true" />}
        title="No placement attempts yet"
        description="Start the free placement test and your results will be saved here."
        action={{ label: 'Start placement test', href: '/placement-test' }}
      />
    );
  } else {
    body = (
      <div className="space-y-3">
        <ul className="space-y-3">
          {rows.map((row, i) => (
            <li key={row.id}>
              <MotionItem delayIndex={Math.min(i, 5)}>
                <HistoryRow row={row} />
              </MotionItem>
            </li>
          ))}
        </ul>
        <p className="text-xs text-muted">
          Retest after focused study. A retake gives you a fresh attempt, and your history keeps every attempt.
        </p>
      </div>
    );
  }

  return (
    <>
      <LearnerPageHero
        eyebrow="Placement test"
        title="Your placement history"
        description="Every placement attempt you have taken. Open any attempt to see its full skill profile."
        icon={History}
      />
      {body}
    </>
  );
}
