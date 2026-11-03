'use client';

import { useQuery } from '@tanstack/react-query';
import { useTranslations } from 'next-intl';
import { LifeBuoy } from 'lucide-react';
import { fetchCompanionHandoffs, type CompanionHandoffSummary } from '@/lib/api/companion';
import { Card } from '@/components/ui/card';
import { Skeleton } from '@/components/ui/skeleton';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { formatLocaleInTimeZone } from '@/lib/domain/local-time';

const HANDOFFS_KEY = ['companion', 'handoffs'] as const;

const ROUTE_LABEL_KEYS: Record<string, string> = {
  tutor: 'companion.handoffs.route.tutor',
  support: 'companion.handoffs.route.support',
};

/** Handoff lifecycle from CompanionHandoffService.SetStatusAsync. An unknown
 * status falls back to its raw code rather than a fabricated label. */
const STATUS_TONES: Record<string, string> = {
  open: 'bg-primary/10 text-primary',
  claimed: 'bg-warning/10 text-warning-strong',
  resolved: 'bg-success/10 text-success-strong',
};

const STATUS_LABEL_KEYS: Record<string, string> = {
  open: 'companion.handoffs.status.open',
  claimed: 'companion.handoffs.status.claimed',
  resolved: 'companion.handoffs.status.resolved',
};

function formatDate(iso: string, timeZone: string): string {
  return formatLocaleInTimeZone(iso, timeZone, 'date', undefined, { year: 'numeric', month: 'short', day: 'numeric' }, iso);
}

/** The support case's observable state. The stored status stays "open" until an
 * admin closes it, so expiry is computed at read time — never stored, never
 * guessed: past the window the case is finished either way. */
function caseState(supportCase: NonNullable<CompanionHandoffSummary['supportCase']>): 'open' | 'closed' | 'expired' {
  if (supportCase.status === 'closed' || supportCase.closedAt) return 'closed';
  if (new Date(supportCase.expiresAt).getTime() <= Date.now()) return 'expired';
  return 'open';
}

/**
 * F-107 — the learner's help requests, read-only.
 *
 * A request the learner asked the companion to send shows up here with its route
 * and lifecycle. A SUPPORT request also carries the deterministic support-case
 * ticket (companion-{handoffId}) the backend opened with it, so the learner can
 * follow the same case the support team works — the window is stated as a date,
 * never as a promised response time.
 */
export function CompanionHandoffsPanel() {
  const t = useTranslations();
  const { timeZone } = useLearnerTimeZone();
  const handoffs = useQuery({
    queryKey: HANDOFFS_KEY,
    queryFn: fetchCompanionHandoffs,
    staleTime: 60_000,
  });

  const rows = handoffs.data?.handoffs ?? [];

  return (
    <Card padding="md" data-testid="companion-handoffs-panel">
      <h2 className="text-sm font-semibold text-navy">{t('companion.handoffs.title')}</h2>
      <p className="mt-1 text-xs text-muted">{t('companion.handoffs.description')}</p>

      {handoffs.isLoading && (
        <div role="status" aria-busy="true" className="mt-3">
          <span className="sr-only">{t('companion.common.loading')}</span>
          <Skeleton aria-hidden="true" className="h-16 w-full rounded-xl" />
        </div>
      )}
      {handoffs.isError && (
        <p role="alert" className="mt-3 text-xs text-danger-strong">{t('companion.common.loadError')}</p>
      )}

      {!handoffs.isLoading && !handoffs.isError && rows.length === 0 && (
        <p className="mt-3 text-xs text-muted">{t('companion.handoffs.empty')}</p>
      )}

      {rows.length > 0 && (
        <ul className="mt-3 space-y-3" data-testid="companion-handoffs-list">
          {rows.map((handoff) => (
            <li key={handoff.id} className="rounded-xl border border-border px-3 py-2">
              <div className="flex items-start justify-between gap-2">
                <p className="min-w-0 text-xs font-semibold text-navy">{handoff.issue}</p>
                <span
                  className={`shrink-0 rounded-full px-2 py-0.5 text-[11px] font-semibold ${STATUS_TONES[handoff.status] ?? 'bg-muted/10 text-muted'}`}
                >
                  {t(STATUS_LABEL_KEYS[handoff.status] ?? 'companion.handoffs.status.unknown')}
                </span>
              </div>

              <p className="mt-1 text-[11px] text-muted">
                {t(ROUTE_LABEL_KEYS[handoff.route] ?? 'companion.handoffs.route.unknown')}
                {' · '}
                {formatDate(handoff.createdAt, timeZone)}
              </p>

              {handoff.supportCase ? (
                <p className="mt-1 flex items-start gap-1 text-[11px] text-muted">
                  <LifeBuoy className="mt-0.5 h-3 w-3 shrink-0" aria-hidden="true" />
                  {(() => {
                    const { ticketId, expiresAt } = handoff.supportCase;
                    const state = caseState(handoff.supportCase);
                    if (state === 'closed') {
                      return t('companion.handoffs.case.closed', { ticket: ticketId });
                    }
                    if (state === 'expired') {
                      return t('companion.handoffs.case.expired', { ticket: ticketId, date: formatDate(expiresAt, timeZone) });
                    }
                    return t('companion.handoffs.case.open', { ticket: ticketId, date: formatDate(expiresAt, timeZone) });
                  })()}
                </p>
              ) : null}
            </li>
          ))}
        </ul>
      )}

      <p className="mt-3 text-[11px] leading-relaxed text-muted">{t('companion.handoffs.footnote')}</p>
    </Card>
  );
}
