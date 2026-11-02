'use client';

import { useCallback, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { CalendarClock, CreditCard, LifeBuoy, PackageOpen, Snowflake, Wallet } from 'lucide-react';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { InlineAlert } from '@/components/ui/alert';
import { EmptyState, ErrorState } from '@/components/ui/empty-error';
import { Modal } from '@/components/ui/modal';
import { Skeleton } from '@/components/ui/skeleton';
import { LearnerPageHero } from '@/components/domain';
import { analytics } from '@/lib/analytics';
import { fetchSubscriptionsOverview, requestFreeze, resumeFreeze } from '@/lib/api';
import { formatInTimeZone } from '@/lib/domain/local-time';
import { describeFreezeReasonCodes } from '@/lib/freeze-copy';
import type {
  OverviewAddOn,
  OverviewCreditLot,
  OverviewPackage,
  SubscriptionsOverview,
} from '@/lib/types/subscriptions-overview';

/**
 * Settings > My Subscriptions & Packages (owner handover 2 Nov 2026, sections 01 and 02).
 *
 * One place to see every purchase with its own validity clock, and to use the one-time freeze: a candidate may pause
 * their paid access once for up to 365 days and resume at any moment; every package and credit keeps exactly the time
 * it had. All dates come from the server and are shown in the candidate's saved time zone.
 */

const PROFESSION_LABELS: Record<string, string> = {
  all: 'All professions',
  medicine: 'Medicine',
  nursing: 'Nursing',
  dentistry: 'Dentistry',
  pharmacy: 'Pharmacy',
  physiotherapy: 'Physiotherapy',
  allied: 'Allied health',
};

function professionText(value: string | null | undefined): string {
  const key = String(value ?? 'all').trim().toLowerCase();
  if (PROFESSION_LABELS[key]) return PROFESSION_LABELS[key];
  return key ? key.charAt(0).toUpperCase() + key.slice(1) : 'All professions';
}

/** "360 days 4 hours" / "5 hours 20 minutes" / "less than a minute". Pure arithmetic on seconds. */
function describeSeconds(totalSeconds: number | null | undefined): string {
  if (totalSeconds == null || !Number.isFinite(totalSeconds)) return 'No end date';
  // Rounded to the nearest minute, so a clock restored to exactly 360 days reads "360 days 0 hours" a few seconds later
  // instead of "359 days 23 hours".
  const seconds = Math.max(0, Math.round(totalSeconds / 60) * 60);
  const days = Math.floor(seconds / 86400);
  const hours = Math.floor((seconds % 86400) / 3600);
  const minutes = Math.floor((seconds % 3600) / 60);
  if (days >= 1) return `${days} ${days === 1 ? 'day' : 'days'} ${hours} ${hours === 1 ? 'hour' : 'hours'}`;
  if (hours >= 1) return `${hours} ${hours === 1 ? 'hour' : 'hours'} ${minutes} ${minutes === 1 ? 'minute' : 'minutes'}`;
  if (minutes >= 1) return `${minutes} ${minutes === 1 ? 'minute' : 'minutes'}`;
  return 'less than a minute';
}

function statusBadge(status: string): { label: string; variant: 'success' | 'info' | 'muted' | 'warning' | 'danger' } {
  switch (status) {
    case 'active':
      return { label: 'Active', variant: 'success' };
    case 'frozen':
      return { label: 'Frozen', variant: 'info' };
    case 'expired':
      return { label: 'Expired', variant: 'muted' };
    case 'pending':
      return { label: 'Awaiting activation', variant: 'warning' };
    case 'cancelled':
      return { label: 'Cancelled', variant: 'danger' };
    default:
      return { label: status ? status.charAt(0).toUpperCase() + status.slice(1) : 'Unknown', variant: 'muted' };
  }
}

function money(amount: number, currency: string): string {
  try {
    return new Intl.NumberFormat('en-GB', { style: 'currency', currency: currency || 'GBP' }).format(amount);
  } catch {
    return `${currency} ${amount.toFixed(2)}`;
  }
}

function creditChips(lot: OverviewCreditLot): string[] {
  const chips: string[] = [];
  if (lot.sharedCredits > 0) chips.push(`${lot.sharedCredits} shared ${lot.sharedCredits === 1 ? 'credit' : 'credits'}`);
  if (lot.flexibleCredits > 0) chips.push(`${lot.flexibleCredits} flexible Writing/Speaking ${lot.flexibleCredits === 1 ? 'credit' : 'credits'}`);
  if (lot.writingCredits > 0) chips.push(`${lot.writingCredits} Writing ${lot.writingCredits === 1 ? 'credit' : 'credits'}`);
  if (lot.speakingCredits > 0) chips.push(`${lot.speakingCredits} Speaking ${lot.speakingCredits === 1 ? 'credit' : 'credits'}`);
  if (lot.listeningUnlimited) chips.push('Unlimited Listening');
  else if ((lot.listeningTests ?? 0) > 0) chips.push(`${lot.listeningTests} Listening ${lot.listeningTests === 1 ? 'test' : 'tests'}`);
  if (lot.readingUnlimited) chips.push('Unlimited Reading');
  else if ((lot.readingTests ?? 0) > 0) chips.push(`${lot.readingTests} Reading ${lot.readingTests === 1 ? 'test' : 'tests'}`);
  if (lot.mockExams > 0) chips.push(`${lot.mockExams} mock ${lot.mockExams === 1 ? 'exam' : 'exams'}`);
  return chips;
}

export function SubscriptionsSettingsView() {
  const [overview, setOverview] = useState<SubscriptionsOverview | null>(null);
  const [skewMs, setSkewMs] = useState(0);
  const [loading, setLoading] = useState(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [confirmOpen, setConfirmOpen] = useState(false);

  const load = useCallback(async (options?: { quiet?: boolean }) => {
    if (!options?.quiet) setLoading(true);
    try {
      const result = await fetchSubscriptionsOverview();
      const serverMs = Date.parse(result.serverNow);
      setSkewMs(Number.isNaN(serverMs) ? 0 : serverMs - Date.now());
      setOverview(result);
      setLoadError(null);
    } catch (err) {
      setLoadError(err instanceof Error ? err.message : 'Could not load your subscriptions.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    analytics.track('content_view', { page: 'settings_subscriptions' });
    void load();
  }, [load]);

  const timeZone = overview?.timeZone ?? 'UTC';
  const showDate = useCallback(
    (value: string | null | undefined) => formatInTimeZone(value, timeZone, 'dateTimeZone', 'No end date'),
    [timeZone],
  );

  const self = overview?.freeze?.selfFreeze ?? null;
  const frozen = Boolean(self?.isFrozen);
  const adminManaged = frozen && self?.isSelfService === false;
  const eligibilityMessages = describeFreezeReasonCodes(overview?.freeze?.eligibility?.reasonCodes);
  const lastFreezeEnded = !frozen && self?.actualResumeAt && self?.startedAt;

  const activeCount = useMemo(
    () => (overview?.packages ?? []).filter((item) => item.status === 'active' || item.status === 'frozen').length,
    [overview?.packages],
  );

  const freezeNow = async () => {
    setBusy(true);
    setActionError(null);
    setNotice(null);
    try {
      await requestFreeze({});
      setConfirmOpen(false);
      setNotice('Your subscriptions are frozen. Your remaining time is saved.');
      await load({ quiet: true });
    } catch (err) {
      setConfirmOpen(false);
      setActionError(err instanceof Error ? err.message : 'We could not freeze your subscriptions. Nothing was changed.');
      await load({ quiet: true });
    } finally {
      setBusy(false);
    }
  };

  const resumeNow = async () => {
    if (!self?.freezeId) return;
    setBusy(true);
    setActionError(null);
    setNotice(null);
    try {
      await resumeFreeze(self.freezeId);
      setNotice('Your subscription is active again. Your updated expiry dates are shown below.');
      await load({ quiet: true });
    } catch (err) {
      setActionError(err instanceof Error ? err.message : 'We could not resume your subscriptions. Please try again.');
      await load({ quiet: true });
    } finally {
      setBusy(false);
    }
  };

  const nowMs = Date.now() + skewMs;
  const remainingFor = (expiresAt: string | null, savedSeconds: number | null, isFrozen: boolean): string => {
    if (isFrozen) return `${describeSeconds(savedSeconds)} saved`;
    if (!expiresAt) return 'No end date';
    const end = Date.parse(expiresAt);
    if (Number.isNaN(end)) return 'No end date';
    return end <= nowMs ? 'Expired' : `${describeSeconds((end - nowMs) / 1000)} left`;
  };

  return (
    <>
      <LearnerPageHero
        eyebrow="Settings"
        icon={Wallet}
        accent="primary"
        title="My Subscriptions & Packages"
        description="Every package you have bought, with its dates and balances in one place. Your one-time freeze lives here too."
        highlights={
          overview
            ? [
                { icon: PackageOpen, label: 'Packages', value: `${activeCount} in use` },
                { icon: Snowflake, label: 'Freeze', value: frozen ? 'Frozen' : self?.used ? 'Used' : 'Available' },
                { icon: CalendarClock, label: 'Time zone', value: timeZone },
              ]
            : undefined
        }
      />

      {loadError && !overview ? (
        <ErrorState message={loadError} onRetry={() => void load()} retryLabel="Try again" />
      ) : null}
      {actionError ? <InlineAlert variant="error">{actionError}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success">{notice}</InlineAlert> : null}

      {loading && !overview ? (
        <div className="space-y-4" aria-busy="true">
          <Skeleton className="h-40 rounded-2xl" />
          <Skeleton className="h-56 rounded-2xl" />
          <Skeleton className="h-40 rounded-2xl" />
        </div>
      ) : null}

      {overview ? (
        <div className="space-y-8">
          {/* ── Freeze ── */}
          <section aria-labelledby="freeze-heading" className="space-y-3">
            <h2 id="freeze-heading" className="text-lg font-bold text-navy">Freeze or resume my subscriptions</h2>
            <Card padding="lg" className="space-y-4">
              {frozen ? (
                <>
                  <div className="flex flex-wrap items-center gap-3">
                    <Snowflake className="h-6 w-6 text-info" aria-hidden="true" />
                    <p className="text-base font-bold text-navy">Subscription Frozen</p>
                    <Badge variant="info">Paused</Badge>
                  </div>
                  <dl className="grid grid-cols-1 gap-3 text-sm sm:grid-cols-2">
                    <div>
                      <dt className="text-muted">Frozen on</dt>
                      <dd className="font-semibold tabular-nums text-navy">{showDate(self?.startedAt)}</dd>
                    </div>
                    <div>
                      <dt className="text-muted">Resumes automatically on</dt>
                      <dd className="font-semibold tabular-nums text-navy">{showDate(self?.autoResumeAt)}</dd>
                    </div>
                  </dl>
                  <div>
                    <p className="text-sm font-semibold text-navy">What is saved for you</p>
                    <ul className="mt-2 divide-y divide-border rounded-xl border border-border">
                      {(self?.preserved ?? []).filter((item) => item.state === 'paused').map((item, index) => (
                        <li key={`${item.kind}-${item.label}-${index}`} className="flex flex-col gap-1 px-4 py-3 text-sm sm:flex-row sm:items-center sm:justify-between">
                          <span className="font-medium text-navy">{item.label}</span>
                          <span className="tabular-nums text-muted">
                            {item.unlimited ? 'No end date' : `${describeSeconds(item.remainingSeconds)} will be restored`}
                          </span>
                        </li>
                      ))}
                      {(self?.preserved ?? []).filter((item) => item.state === 'paused').length === 0 ? (
                        <li className="px-4 py-3 text-sm text-muted">Everything with an end date is paused.</li>
                      ) : null}
                    </ul>
                  </div>
                  <p className="text-sm text-muted">
                    Sign-in, settings, support and your study history stay available. Paid content is paused until you resume.
                  </p>
                  {adminManaged ? (
                    <InlineAlert variant="info">
                      This freeze was set up by our team, so only they can end it. Please contact support if you want to resume.
                    </InlineAlert>
                  ) : (
                    <Button className="min-h-11" onClick={() => void resumeNow()} loading={busy} disabled={busy} fullWidth>
                      Resume My Subscriptions
                    </Button>
                  )}
                </>
              ) : (
                <>
                  {lastFreezeEnded ? (
                    <InlineAlert variant="success">
                      <span className="font-semibold">Your subscription is active again.</span>{' '}
                      You were frozen from {showDate(self?.startedAt)} to {showDate(self?.actualResumeAt)}. Your updated expiry dates are shown below.
                    </InlineAlert>
                  ) : null}
                  <p className="text-sm leading-6 text-navy">
                    You can pause your paid access once for up to 365 days. Remaining time will be preserved.
                  </p>
                  {self?.canFreeze ? (
                    <Button className="min-h-11" onClick={() => setConfirmOpen(true)} disabled={busy} fullWidth>
                      <Snowflake className="h-4 w-4" aria-hidden="true" /> Freeze my subscriptions
                    </Button>
                  ) : (
                    <div className="rounded-xl border border-border bg-background-light p-4 text-sm text-navy">
                      <p className="font-semibold">{self?.reasonMessage ?? 'Freezing is not available right now.'}</p>
                      {eligibilityMessages.length > 0 && self?.reason !== 'already_used' && self?.reason !== 'no_active_access' ? (
                        <ul className="mt-2 list-disc space-y-1 ps-5 text-muted">
                          {eligibilityMessages.map((message) => <li key={message}>{message}</li>)}
                        </ul>
                      ) : null}
                    </div>
                  )}
                </>
              )}
            </Card>
          </section>

          {/* ── Packages ── */}
          <section aria-labelledby="packages-heading" className="space-y-3">
            <h2 id="packages-heading" className="text-lg font-bold text-navy">My packages</h2>
            {overview.packages.length === 0 ? (
              <EmptyState
                icon={<PackageOpen className="h-8 w-8" />}
                title="You have not bought a package yet."
                description="When you do, it will appear here with its dates and balances."
                action={{ label: 'See packages', href: '/billing' }}
              />
            ) : (
              <div className="space-y-4">
                {overview.packages.map((item) => (
                  <PackageCard key={item.id} item={item} showDate={showDate} remainingFor={remainingFor} />
                ))}
              </div>
            )}
          </section>

          {/* ── Credits ── */}
          {overview.credits.length > 0 ? (
            <section aria-labelledby="credits-heading" className="space-y-3">
              <h2 id="credits-heading" className="text-lg font-bold text-navy">Credit balances</h2>
              <p className="text-sm text-muted">Each balance has its own end date, so they can differ from your package dates.</p>
              <div className="space-y-4">
                {overview.credits.map((lot) => (
                  <CreditBalanceCard key={lot.id} lot={lot} showDate={showDate} remainingFor={remainingFor} />
                ))}
              </div>
            </section>
          ) : null}

          {/* ── Add-ons ── */}
          {overview.addOns.length > 0 ? (
            <section aria-labelledby="addons-heading" className="space-y-3">
              <h2 id="addons-heading" className="text-lg font-bold text-navy">Add-ons</h2>
              <div className="space-y-4">
                {overview.addOns.map((addOn) => (
                  <AddOnCard key={addOn.id} addOn={addOn} showDate={showDate} remainingFor={remainingFor} />
                ))}
              </div>
            </section>
          ) : null}

          {/* ── Purchase history ── */}
          <section aria-labelledby="history-heading" className="space-y-3">
            <h2 id="history-heading" className="text-lg font-bold text-navy">Purchase history</h2>
            {overview.purchases.length === 0 ? (
              <p className="rounded-xl border border-dashed border-border bg-background-light p-4 text-sm text-muted">
                No purchases to show yet.
              </p>
            ) : (
              <Card padding="none" className="divide-y divide-border overflow-hidden">
                {overview.purchases.map((purchase) => (
                  <div key={purchase.id} className="flex flex-col gap-1 p-4 sm:flex-row sm:items-center sm:justify-between sm:p-5">
                    <div className="min-w-0">
                      <p className="break-words text-sm font-semibold text-navy">{purchase.description}</p>
                      <p className="text-xs tabular-nums text-muted">{formatInTimeZone(purchase.issuedAt, timeZone, 'date')}</p>
                    </div>
                    <p className="text-sm font-semibold tabular-nums text-navy">{money(purchase.amount, purchase.currency)}</p>
                  </div>
                ))}
              </Card>
            )}
            <div className="flex flex-col gap-3 sm:flex-row">
              <Button asChild variant="outline" className="min-h-11">
                <Link href="/billing"><CreditCard className="h-4 w-4" aria-hidden="true" /> Invoices and payment</Link>
              </Button>
              <Button asChild variant="outline" className="min-h-11">
                <Link href={overview.supportPath || '/support'}><LifeBuoy className="h-4 w-4" aria-hidden="true" /> Contact support</Link>
              </Button>
            </div>
          </section>
        </div>
      ) : null}

      <Modal open={confirmOpen} onClose={() => (busy ? undefined : setConfirmOpen(false))} title="Freeze my subscriptions?" size="md">
        <div className="space-y-5">
          <div className="flex items-start gap-3 rounded-2xl border border-info/30 bg-info/10 p-4">
            <Snowflake className="mt-0.5 h-5 w-5 shrink-0 text-info" aria-hidden="true" />
            <p className="text-sm leading-6 text-navy">
              This one-time freeze cannot be used again. Your paid access will pause until you resume or the maximum period expires.
              Your progress and remaining validity will be saved.
            </p>
          </div>
          <div className="flex flex-col-reverse gap-3 border-t border-border pt-4 sm:flex-row sm:justify-end">
            <Button variant="ghost" className="min-h-11" onClick={() => setConfirmOpen(false)} disabled={busy}>
              Cancel
            </Button>
            <Button className="min-h-11" onClick={() => void freezeNow()} loading={busy} disabled={busy}>
              <Snowflake className="h-4 w-4" aria-hidden="true" /> Freeze my subscriptions
            </Button>
          </div>
        </div>
      </Modal>
    </>
  );
}

type ShowDate = (value: string | null | undefined) => string;
type RemainingFor = (expiresAt: string | null, savedSeconds: number | null, isFrozen: boolean) => string;

function PackageCard({ item, showDate, remainingFor }: { item: OverviewPackage; showDate: ShowDate; remainingFor: RemainingFor }) {
  const badge = statusBadge(item.status);
  const isFrozen = item.status === 'frozen';
  return (
    <Card padding="lg" className="space-y-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0">
          <h3 className="break-words text-base font-bold text-navy">{item.name}</h3>
          <p className="text-sm text-muted">{professionText(item.profession)}</p>
        </div>
        <Badge variant={badge.variant}>{badge.label}</Badge>
      </div>
      <dl className="grid grid-cols-1 gap-3 text-sm sm:grid-cols-3">
        <div>
          <dt className="text-muted">Activated</dt>
          <dd className="font-semibold tabular-nums text-navy">{showDate(item.activatedAt)}</dd>
        </div>
        <div>
          <dt className="text-muted">{isFrozen ? 'Expiry' : item.status === 'expired' ? 'Expired on' : 'Expires'}</dt>
          <dd className="font-semibold tabular-nums text-navy">
            {isFrozen ? 'Set when you resume' : item.unlimited ? 'No end date' : showDate(item.expiresAt)}
          </dd>
        </div>
        <div>
          <dt className="text-muted">{isFrozen ? 'Time saved' : 'Time left'}</dt>
          <dd className="font-semibold tabular-nums text-navy">
            {item.status === 'expired'
              ? 'Expired'
              : item.unlimited && !isFrozen
                ? 'No end date'
                : remainingFor(item.expiresAt, item.remainingSeconds, isFrozen)}
          </dd>
        </div>
      </dl>
      <ul className="flex flex-wrap gap-2 text-xs" aria-label="Included in this package">
        <li><Badge variant="outline">{item.entitlements.writingAssessmentsRemaining} Writing assessments left</Badge></li>
        <li><Badge variant="outline">{item.entitlements.speakingSessionsRemaining} Speaking sessions left</Badge></li>
        {item.entitlements.tutorBook ? <li><Badge variant="outline">Tutor Book included</Badge></li> : null}
        {item.entitlements.basicEnglish ? <li><Badge variant="outline">Basic English included</Badge></li> : null}
      </ul>
    </Card>
  );
}

function CreditBalanceCard({ lot, showDate, remainingFor }: { lot: OverviewCreditLot; showDate: ShowDate; remainingFor: RemainingFor }) {
  const chips = creditChips(lot);
  return (
    <Card padding="lg" className="space-y-3">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <h3 className="min-w-0 break-words text-base font-bold text-navy">{lot.name}</h3>
        {lot.frozen ? <Badge variant="info">Frozen</Badge> : <Badge variant="success">Active</Badge>}
      </div>
      {chips.length > 0 ? (
        <ul className="flex flex-wrap gap-2" aria-label="Balance">
          {chips.map((chip) => <li key={chip}><Badge variant="outline">{chip}</Badge></li>)}
        </ul>
      ) : null}
      <dl className="grid grid-cols-1 gap-3 text-sm sm:grid-cols-2">
        <div>
          <dt className="text-muted">{lot.frozen ? 'Expiry' : 'Valid until'}</dt>
          <dd className="font-semibold tabular-nums text-navy">{lot.frozen ? 'Set when you resume' : showDate(lot.expiresAt)}</dd>
        </div>
        <div>
          <dt className="text-muted">{lot.frozen ? 'Time saved' : 'Time left'}</dt>
          <dd className="font-semibold tabular-nums text-navy">{remainingFor(lot.expiresAt, lot.remainingSeconds, lot.frozen)}</dd>
        </div>
      </dl>
    </Card>
  );
}

function AddOnCard({ addOn, showDate, remainingFor }: { addOn: OverviewAddOn; showDate: ShowDate; remainingFor: RemainingFor }) {
  return (
    <Card padding="lg" className="space-y-3">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <h3 className="min-w-0 break-words text-base font-bold text-navy">
          {addOn.name}{addOn.quantity > 1 ? ` × ${addOn.quantity}` : ''}
        </h3>
        {addOn.frozen ? <Badge variant="info">Frozen</Badge> : <Badge variant="success">Active</Badge>}
      </div>
      <dl className="grid grid-cols-1 gap-3 text-sm sm:grid-cols-2">
        <div>
          <dt className="text-muted">{addOn.frozen ? 'Expiry' : 'Ends'}</dt>
          <dd className="font-semibold tabular-nums text-navy">{addOn.frozen ? 'Set when you resume' : showDate(addOn.endsAt)}</dd>
        </div>
        <div>
          <dt className="text-muted">{addOn.frozen ? 'Time saved' : 'Time left'}</dt>
          <dd className="font-semibold tabular-nums text-navy">{remainingFor(addOn.endsAt, addOn.remainingSeconds, addOn.frozen)}</dd>
        </div>
      </dl>
    </Card>
  );
}
