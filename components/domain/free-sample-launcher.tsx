'use client';

import { useCallback, useEffect, useState } from 'react';
import Link from 'next/link';
import { useTranslations } from 'next-intl';
import type { LucideIcon } from 'lucide-react';
import { FreeSampleCard } from '@/components/domain/free-sample-card';
import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { FreeWritingFormatDialog } from '@/components/domain/writing/paper/FreeWritingFormatDialog';
import { analytics } from '@/lib/analytics';
import { listFreeSamples, type FreeSampleOption, type FreeSampleSubtest } from '@/lib/api/free-samples';

// The Free Writing / Free Speaking entry (Free Mocks proposal, 2026-09).
// Shows the FREE SAMPLE card for the learner's OWN profession — the server
// (FreeSampleService) only ever offers one, so there is no cross-profession
// picker here (22 Sep 2026 handoff, item 2: "no cross-profession free-sample
// picker" — CRITICAL SECURITY). Renders nothing while loading, when the
// feature is off, or when the learner's profession has no live sample yet.
//
// Owner Final Fix Pack (17 Oct 2026): an unused Free Writing sample opens the Computer-Based / Paper-Based choice (never a
// straight jump into one format); a used sample is an intentional "Free sample completed" state with a working "View
// previous result" link (or a plain explanation when there is no result to open); and a failed lookup shows a retry and
// support message instead of silently hiding the card. Nothing here ever sends a "free" flag or takes a credit: the
// server pins the sample at start and at grading.
//
// Import by direct path, not the '@/components/domain' barrel (hub tests mock it).

export interface FreeSampleLauncherProps {
  subtest: FreeSampleSubtest;
  icon: LucideIcon;
  testId: string;
  title: string;
  description: string;
  badgeLabel?: string;
  className?: string;
}

// Exact owner copy lives in messages/{en,ar}/free-samples.json. Writing keeps its second free result, but it
// is a fresh attempt on the same task (the server routes retry_available to the normal start route); a
// completed Speaking attempt has NO free retry (owner spec 4 Oct 2026): repeating the card is a new paid
// attempt, and only a failed grade can be re-run for free (the grading_failed state).
const ALLOWANCE_KEY: Record<FreeSampleSubtest, string> = {
  speaking: 'freeSample.speaking.allowance',
  writing: 'freeSample.writing.allowance',
};
const WRITING_ANOTHER_ATTEMPT_KEY = 'freeSample.writing.anotherAttempt';
const GRADING_FAILED_KEY: Record<FreeSampleSubtest, string> = {
  speaking: 'freeSample.speaking.gradingFailed',
  writing: 'freeSample.writing.gradingFailed',
};

export function FreeSampleLauncher({
  subtest,
  icon,
  testId,
  title,
  description,
  badgeLabel,
  className = 'mb-4',
}: FreeSampleLauncherProps) {
  const t = useTranslations();
  const [option, setOption] = useState<FreeSampleOption | null>(null);
  const [loaded, setLoaded] = useState(false);
  const [failed, setFailed] = useState(false);
  const [reloadKey, setReloadKey] = useState(0);
  const [chooserOpen, setChooserOpen] = useState(false);

  useEffect(() => {
    let cancelled = false;
    listFreeSamples(subtest)
      .then((rows) => {
        if (cancelled) return;
        // The server offers at most one row: the caller's own profession.
        setOption(Array.isArray(rows) && rows.length > 0 ? rows[0] : null);
        setFailed(false);
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        setOption(null);
        // 401 / 403 / 404 mean "no free sample for this account" (an admin or tutor previewing the page, a signed-out
        // session): hide the card. Anything else (network, 5xx) is a real failure: never a silent dead end, so say so
        // and let the learner retry or reach support.
        const status = (err as { status?: number } | null)?.status;
        setFailed(!(status === 401 || status === 403 || status === 404));
      })
      .finally(() => {
        if (!cancelled) setLoaded(true);
      });
    return () => {
      cancelled = true;
    };
  }, [subtest, reloadKey]);

  const retry = useCallback(() => {
    setLoaded(false);
    setFailed(false);
    setReloadKey((key) => key + 1);
  }, []);

  if (!loaded) return null;

  if (failed) {
    return (
      <InlineAlert
        variant="warning"
        live="polite"
        className={className}
        data-testid={`${testId}-error`}
        action={
          <div className="flex flex-wrap gap-2">
            <Button size="sm" variant="outline" onClick={retry}>{t('freeSample.retry')}</Button>
            <Button asChild size="sm" variant="outline">
              <Link href="/support">{t('freeSample.contactSupport')}</Link>
            </Button>
          </div>
        }
      >
        {t('freeSample.loadError')}
      </InlineAlert>
    );
  }

  if (!option) return null;

  const track = () => analytics.track('free_sample_click', { module: subtest, professionId: option.professionId, state: option.state });
  const note = (text: string, tone: 'muted' | 'cta' = 'muted') => (
    <span
      className={`mt-1 block text-xs font-semibold ${tone === 'cta' ? 'text-violet-700 dark:text-violet-200' : 'text-muted'}`}
      data-testid={`${testId}-status`}
    >
      {text}
    </span>
  );

  // A used sample: link to the previous result when there is one; otherwise explain, never a dead interactive card.
  const spent = (): { href: string | null; footer: ReturnType<typeof note> } =>
    option.lastResultRoute
      ? { href: option.lastResultRoute, footer: note(`${t('freeSample.completed')} · ${t('freeSample.viewPreviousResult')}`, 'cta') }
      : { href: null, footer: note(t('freeSample.completedExplained')) };

  let href: string | null = null;
  // Writing, unused or one result left: open the format choice instead of linking straight into one format.
  let chooser = false;
  let footer: ReturnType<typeof note>;
  switch (option.state) {
    case 'available':
      if (subtest === 'writing' && option.route && option.contentId) chooser = true;
      else href = option.route;
      footer = note(t(ALLOWANCE_KEY[subtest]));
      break;
    case 'retry_available':
      // Speaking has no free retry: show the sample as spent rather than advertise one that does not exist.
      if (subtest === 'speaking') {
        ({ href, footer } = spent());
        break;
      }
      // The second free Writing result is a fresh attempt on the same task: the same format choice.
      if (option.route && option.contentId) chooser = true;
      else href = option.route;
      footer = note(t(WRITING_ANOTHER_ATTEMPT_KEY), 'cta');
      break;
    case 'in_progress':
      // Writing: the server routes the letter being graded to its grading page,
      // while lastResultRoute is the PREVIOUS result. Speaking keeps its result page.
      href = subtest === 'writing'
        ? option.route ?? option.lastResultRoute
        : option.lastResultRoute ?? option.route;
      footer = note(t('freeSample.inProgress'));
      break;
    case 'grading_failed':
      // Retry grading of the SAME saved attempt (server route). Never the start
      // route: a fresh start could spend a second free use.
      href = option.route;
      footer = note(t(GRADING_FAILED_KEY[subtest]), 'cta');
      break;
    case 'unavailable':
      footer = note(t('freeSample.unavailable'));
      break;
    default:
      // completed (and any unknown state): spent.
      ({ href, footer } = spent());
  }

  return (
    <>
      <FreeSampleCard
        testId={testId}
        icon={icon}
        title={title}
        description={description}
        badgeLabel={badgeLabel}
        href={href ?? undefined}
        onClick={chooser ? () => { track(); setChooserOpen(true); } : href ? track : undefined}
        disabled={!href && !chooser}
        footer={footer}
        className={className}
      />
      {chooser && option.route && option.contentId ? (
        <FreeWritingFormatDialog
          open={chooserOpen}
          scenarioId={option.contentId}
          computerHref={option.route}
          onClose={() => setChooserOpen(false)}
        />
      ) : null}
    </>
  );
}
