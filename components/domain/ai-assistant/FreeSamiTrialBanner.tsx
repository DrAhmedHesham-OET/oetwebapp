'use client';

import Link from 'next/link';
import { useTranslations } from 'next-intl';
import type { FreeSamiTrialState } from '@/hooks/use-free-sami-trial';

/**
 * The Free Sami Trial strip: a quiet counter ("7 of 10 free Sami messages remaining") with the
 * "Unlock Full Sami" upgrade action, and the exhausted state once the 10 messages are used.
 * Rendered nothing for a learner who is not on the trial. The action is the server-resolved
 * Subscription & Packages route; the client never composes one.
 */
export function FreeSamiTrialBanner({ trial, upgradeUrl, exhausted }: FreeSamiTrialState) {
  const t = useTranslations();
  if (!trial) return null;

  return (
    <div
      data-testid="free-sami-trial"
      className="border-t border-border bg-background-light px-3 py-2 text-xs"
      role="status"
    >
      {exhausted ? (
        <div className="space-y-1.5">
          <p className="font-semibold text-navy">{t('companion.freeTrial.exhaustedTitle')}</p>
          <p className="whitespace-pre-line text-muted">{t('companion.freeTrial.exhaustedBody')}</p>
        </div>
      ) : (
        <div className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1">
          <span className="font-medium text-navy" data-testid="free-sami-trial-counter">
            {t('companion.freeTrial.counter', { remaining: trial.remaining, limit: trial.limit })}
          </span>
          <span className="text-muted">{t('companion.freeTrial.textOnlyNote')}</span>
        </div>
      )}
      <div className="mt-1.5">
        <p className="font-medium text-navy">{t('companion.freeTrial.unlockTitle')}</p>
        <p className="text-muted">{t('companion.freeTrial.unlockBody')}</p>
        {upgradeUrl && (
          <Link
            href={upgradeUrl}
            className="mt-1.5 inline-flex min-h-9 items-center rounded-lg bg-primary px-3 text-xs font-semibold text-white hover:bg-primary-dark focus:outline-none focus-visible:ring-2 focus-visible:ring-primary"
            data-testid="free-sami-trial-cta"
          >
            {t('companion.freeTrial.cta')}
          </Link>
        )}
      </div>
    </div>
  );
}
