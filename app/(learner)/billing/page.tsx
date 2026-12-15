'use client';

import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import Link from 'next/link';
import {
  Calendar,
  CheckCircle2,
  CreditCard,
  Download,
  FileText,
  Receipt,
  Snowflake,
  Stethoscope,
} from 'lucide-react';
import { useSearchParams } from 'next/navigation';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { InlineAlert } from '@/components/ui/alert';
import { EmptyState, ErrorState } from '@/components/ui/empty-error';
import { MotionItem, MotionSection } from '@/components/ui/motion-primitives';
import { Skeleton } from '@/components/ui/skeleton';
import { Tabs, TabPanel } from '@/components/ui/tabs';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain';
import { analytics } from '@/lib/analytics';
import {
  fetchFreezeStatus,
  downloadInvoice,
  fetchBilling,
  fetchBillingContent,
} from '@/lib/api';
import { makeBillingCopy } from '@/lib/billing-copy-defaults';
import { DEFAULT_CATALOG_STOREFRONT, professionLabel } from '@/lib/catalog-presentation';
import { formatBillingInterval, formatSubscriptionStatus } from '@/lib/domain/format';
import type { BillingData } from '@/lib/billing-types';
import type { LearnerFreezeStatus } from '@/lib/types/freeze';
import { isFreezeEffective, maskProviderId } from '@/components/domain/billing';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { formatLocaleInTimeZone } from '@/lib/domain/local-time';

// ─── Helpers ─────────────────────────────────────────────────────────

function formatOptionalDate(value: string | null | undefined, timeZone: string, fallback = 'Not scheduled') {
  if (!value) return fallback;
  const time = new Date(value).getTime();
  return Number.isNaN(time) ? fallback : formatLocaleInTimeZone(time, timeZone, 'date');
}

function getPaymentBanner(payment: string | null, gateway: string | null) {
  if (!payment) return null;
  const gatewayLabel = gateway ? gateway.charAt(0).toUpperCase() + gateway.slice(1) : 'payment';
  switch (payment) {
    case 'success':
      return { variant: 'success' as const, message: `Your ${gatewayLabel} checkout completed. Access starts when the payment provider confirms your payment.` };
    case 'cancelled':
      return { variant: 'warning' as const, message: `Your ${gatewayLabel} checkout was cancelled before payment. Nothing changed on your subscription.` };
    case 'failed':
    case 'expired':
      return { variant: 'error' as const, message: `The ${gatewayLabel} checkout ${payment} before completion.` };
    default:
      return { variant: 'info' as const, message: `Checkout status: ${payment}.` };
  }
}

/** Badge tone for a subscription or invoice status label, so a failure never reads as green. */
function statusTone(label: string) {
  const key = label.toLowerCase();
  if (key === 'active' || key === 'trial' || key === 'paid') return 'success' as const;
  if (['past due', 'failed', 'cancelled', 'expired', 'suspended'].includes(key)) return 'danger' as const;
  if (key === 'frozen' || key.startsWith('freeze')) return 'info' as const;
  if (key === 'paused' || key.startsWith('pending')) return 'warning' as const;
  return 'muted' as const;
}

/** Status pill shared by the subscription header and invoice rows; the label carries the meaning, the tone backs it up. */
function StatusPill({ label }: { label: string }) {
  return (
    <Badge variant={statusTone(label)} className="shrink-0 gap-1.5 px-2.5 py-1">
      <span className="h-1.5 w-1.5 rounded-full bg-current" aria-hidden="true" />
      {label}
    </Badge>
  );
}

/** Long marketing plan descriptions collapse to three lines on small screens. */
function PlanDescription({ text }: { text: string }) {
  const [expanded, setExpanded] = useState(false);
  const isLong = text.length > 220;
  return (
    <div className="mt-3 max-w-md">
      <p className={`text-sm leading-6 text-muted ${!expanded && isLong ? 'line-clamp-3' : ''}`}>{text}</p>
      {isLong ? (
        <button
          type="button"
          onClick={() => setExpanded((current) => !current)}
          className="mt-1 text-xs font-semibold text-primary transition-colors hover:text-primary/80"
        >
          {expanded ? 'Show less' : 'Read more'}
        </button>
      ) : null}
    </div>
  );
}

type BillingTabId = 'overview' | 'invoices';

const BILLING_TABS: Array<{ id: BillingTabId; label: string; icon: React.ReactNode }> = [
  { id: 'overview', label: 'Overview', icon: <CreditCard className="h-4 w-4" aria-hidden="true" /> },
  { id: 'invoices', label: 'Invoices', icon: <Receipt className="h-4 w-4" aria-hidden="true" /> },
];

const TAB_COPY_KEYS: Record<BillingTabId, string> = {
  overview: 'billing.tab.overview',
  invoices: 'billing.tab.invoices',
};

// ─── Component ───────────────────────────────────────────────────────

export default function BillingPage() {
  const searchParams = useSearchParams();
  const { timeZone, formatLocale } = useLearnerTimeZone();
  const paymentStatus = searchParams?.get('payment') ?? null;
  const paymentGateway = searchParams?.get('gateway') ?? null;
  const initialTab = (searchParams?.get('tab') as BillingTabId | null) ?? 'overview';

  const [activeTab, setActiveTab] = useState<BillingTabId>(
    BILLING_TABS.some((t) => t.id === initialTab) ? initialTab : 'overview',
  );

  const [data, setData] = useState<BillingData | null>(null);
  const [loading, setLoading] = useState(true);
  const [busyKey, setBusyKey] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);

  // Admin-editable page copy: DB overrides merged over in-code defaults. Optional —
  // fails silently to defaults so nothing ever renders blank.
  const [billingCopy, setBillingCopy] = useState<Record<string, string> | null>(null);
  const copy = useMemo(() => makeBillingCopy(billingCopy), [billingCopy]);
  const billingTabs = useMemo(
    () => BILLING_TABS.map((tab) => ({ ...tab, label: copy(TAB_COPY_KEYS[tab.id]) })),
    [copy],
  );

  const [freezeState, setFreezeState] = useState<LearnerFreezeStatus | null>(null);
  const [freezeLoadFailed, setFreezeLoadFailed] = useState(false);

  // Double-submit guard for the invoice download handler.
  const submittingRef = useRef(false);

  const paymentBanner = useMemo(
    () => getPaymentBanner(paymentStatus, paymentGateway),
    [paymentGateway, paymentStatus],
  );
  const isFrozen = isFreezeEffective(freezeState);
  const isPastDue = data?.status?.toLowerCase() === 'pastdue' || data?.status?.toLowerCase() === 'past_due';

  const loadBilling = useCallback(() => {
    setLoading(true);
    setError(null);
    Promise.allSettled([fetchBilling(), fetchFreezeStatus()])
      .then(([billingResult, freezeResult]) => {
        if (billingResult.status === 'rejected') {
          throw billingResult.reason;
        }
        setData(billingResult.value);

        if (freezeResult.status === 'fulfilled') {
          setFreezeState(freezeResult.value as LearnerFreezeStatus);
          setFreezeLoadFailed(false);
        } else {
          setFreezeState(null);
          setFreezeLoadFailed(true);
        }
      })
      .catch((err) => setError(err instanceof Error ? err.message : 'Could not load billing data.'))
      .finally(() => setLoading(false));
  }, []);

  useEffect(() => {
    analytics.track('content_view', { page: 'subscriptions' });
    loadBilling();
  }, [loadBilling]);

  useEffect(() => {
    let cancelled = false;
    fetchBillingContent()
      .then((map) => {
        if (!cancelled) setBillingCopy(map);
      })
      .catch(() => {
        /* copy is optional; fall back to in-code defaults */
      });
    return () => {
      cancelled = true;
    };
  }, []);

  const handleDownloadInvoice = async (invoiceId: string) => {
    if (submittingRef.current) return;
    submittingRef.current = true;
    setBusyKey(`invoice:${invoiceId}`);
    setError(null);
    setSuccess(null);
    try {
      const objectUrl = await downloadInvoice(invoiceId);
      const anchor = document.createElement('a');
      anchor.href = objectUrl;
      anchor.download = `${invoiceId}.pdf`;
      anchor.click();
      URL.revokeObjectURL(objectUrl);
      setSuccess('Invoice download started.');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Could not download that invoice.');
    } finally {
      setBusyKey(null);
      submittingRef.current = false;
    }
  };

  if (loading) {
    return (
      <>
        <Skeleton className="h-44 rounded-2xl" />
        <Skeleton className="h-12 rounded-2xl" />
        <div className="grid grid-cols-1 gap-6 lg:grid-cols-2">
          <Skeleton className="h-64 rounded-2xl" />
          <Skeleton className="h-64 rounded-2xl" />
        </div>
      </>
    );
  }

  const heroProps = {
    eyebrow: copy('billing.hero.eyebrow'),
    icon: CreditCard,
    accent: 'navy' as const,
    title: copy('billing.hero.title'),
    description: copy('billing.hero.description'),
  };

  if (!data) {
    return (
      <>
        <LearnerPageHero {...heroProps} />
        <ErrorState
          message={error ?? 'Subscription data could not be loaded.'}
          onRetry={loadBilling}
          retryLabel="Try again"
        />
      </>
    );
  }

  const invoices = data.invoices ?? [];
  const invoiceDownloadsAvailable = data.entitlements?.invoiceDownloadsAvailable ?? false;
  const recentInvoices = invoices.slice(0, 3);


  return (
    <>
      <LearnerPageHero
        {...heroProps}
        highlights={[
          { icon: CheckCircle2, label: 'Status', value: formatSubscriptionStatus(data.status) },
          { icon: Calendar, label: 'Subscription ends', value: formatOptionalDate(data.nextRenewal, timeZone) },
        ]}
      />

      {/* Status banners — only render when relevant */}
      {(paymentBanner || isPastDue || freezeLoadFailed || error || success) && (
        <div className="space-y-2" role="status" aria-live="polite">
          {paymentBanner ? <InlineAlert variant={paymentBanner.variant}>{paymentBanner.message}</InlineAlert> : null}
          {isPastDue ? (
            <InlineAlert variant="error">
              Your last payment failed. To restore full access, pay again from{' '}
              <Link href="/subscriptions" className="underline font-medium">Subscriptions &amp; Packages</Link>
              {' '}or upload a bank transfer proof below.
            </InlineAlert>
          ) : null}
          {freezeLoadFailed ? (
            <InlineAlert variant="error">
              Freeze status could not be verified. Refresh the page to see the latest state of your subscription.
            </InlineAlert>
          ) : null}
          {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
          {success ? <InlineAlert variant="success">{success}</InlineAlert> : null}
        </div>
      )}

      {/* Offline payers (bank transfer / wallet) upload their receipt for admin approval. */}
      <MotionSection>
        <Card padding="sm" className="flex flex-col gap-3 text-sm sm:flex-row sm:items-center sm:justify-between">
          <p className="text-muted">
            <span className="font-medium text-navy">Paid by bank transfer or wallet?</span>{' '}
            Upload your payment proof. Access is granted after admin approval (within 12 hours).
          </p>
          <Button asChild size="sm" className="shrink-0">
            <Link href="/billing/manual-payment">Upload payment proof</Link>
          </Button>
        </Card>
      </MotionSection>

      {/* Section navigation */}
      <Tabs
        tabs={billingTabs}
        activeTab={activeTab}
        onChange={(id) => setActiveTab(id as BillingTabId)}
      />

      {/* ── OVERVIEW ────────────────────────────────────────────── */}
      <TabPanel id="overview" activeTab={activeTab} className="space-y-6 sm:space-y-8">
        <div className="grid grid-cols-1 gap-6 lg:grid-cols-[1.4fr_1fr] lg:items-stretch">
          {/* Current subscription */}
          <MotionItem delayIndex={0}>
            <Card padding="lg" className="flex h-full flex-col">
              <div className="flex items-start justify-between gap-3">
                <div className="min-w-0">
                  <p className="eyebrow text-muted">{copy('billing.overview.currentSubscription')}</p>
                  <h2 className="mt-2 text-xl font-bold leading-snug tracking-tight text-navy sm:text-2xl">{data.currentPlan}</h2>
                  <p className="mt-1 text-sm font-semibold tabular-nums text-primary">
                    {data.price} <span className="font-medium text-muted">/ {formatBillingInterval(data.interval)}</span>
                  </p>
                </div>
                <StatusPill label={formatSubscriptionStatus(data.status)} />
              </div>
              {data.planDescription ? <PlanDescription text={data.planDescription} /> : null}

              <dl className="mt-6 grid grid-cols-2 gap-3 sm:grid-cols-3">
                <div className="rounded-xl border border-border bg-background-light p-3.5">
                  <dt className="flex items-center gap-1.5 tile-label text-muted">
                    <Calendar className="h-3.5 w-3.5" aria-hidden="true" />
                    Ends
                  </dt>
                  <dd className="mt-1.5 text-sm font-semibold tabular-nums text-navy">
                    {formatOptionalDate(data.nextRenewal, timeZone)}
                  </dd>
                </div>
                <div className="rounded-xl border border-border bg-background-light p-3.5">
                  <dt className="flex items-center gap-1.5 tile-label text-muted">
                    <Stethoscope className="h-3.5 w-3.5" aria-hidden="true" />
                    Profession
                  </dt>
                  <dd className="mt-1.5 text-sm font-semibold text-navy">
                    {professionLabel(DEFAULT_CATALOG_STOREFRONT, data.profession)}
                  </dd>
                </div>
                <div className="col-span-2 rounded-xl border border-border bg-background-light p-3.5 sm:col-span-1">
                  <dt className="flex items-center gap-1.5 tile-label text-muted">
                    <FileText className="h-3.5 w-3.5" aria-hidden="true" />
                    {copy('billing.overview.invoiceAccess')}
                  </dt>
                  <dd className="mt-1.5 text-sm font-semibold text-navy">
                    {invoiceDownloadsAvailable ? copy('billing.overview.invoiceAccessAvailable') : copy('billing.overview.invoiceAccessUnavailable')}
                  </dd>
                </div>
              </dl>

              <div className="mt-auto flex flex-wrap gap-2 pt-6">
                <Button variant="outline" onClick={() => setActiveTab('invoices')}>
                  <Receipt className="h-4 w-4" aria-hidden="true" /> {copy('billing.overview.viewInvoices')}
                </Button>
              </div>
            </Card>
          </MotionItem>

          {/* Subscription freeze: one place only (Settings > My Subscriptions & Packages) */}
          <MotionItem delayIndex={1}>
            <Card padding="lg" className="flex h-full flex-col">
              <div className="flex items-start justify-between gap-3">
                <div>
                  <p className="eyebrow text-muted">Subscription</p>
                  <h2 className="mt-2 text-lg font-bold tracking-tight text-navy">Pause or resume your access</h2>
                </div>
                <div className={`rounded-xl p-2.5 ${isFrozen ? 'bg-info/10 text-info' : 'bg-success/10 text-success-strong'}`}>
                  {isFrozen ? <Snowflake className="h-5 w-5" aria-hidden="true" /> : <CheckCircle2 className="h-5 w-5" aria-hidden="true" />}
                </div>
              </div>

              <p className="mt-4 flex-1 text-sm leading-6 text-muted">
                {isFrozen
                  ? 'Your subscriptions are frozen and your remaining time is saved. You can resume them whenever you like.'
                  : 'You can pause your paid access once for up to 365 days. Remaining time will be preserved. Freezing and resuming now live in one place, together with every package, credit balance and expiry date.'}
              </p>

              <div className="mt-auto pt-4">
                <Button asChild variant="outline" fullWidth>
                  <Link href="/settings/subscriptions">
                    <Snowflake className="h-4 w-4" aria-hidden="true" /> My Subscriptions &amp; Packages
                  </Link>
                </Button>
              </div>
            </Card>
          </MotionItem>
        </div>

        {/* Recent invoices */}
        <MotionSection delayIndex={2} className="space-y-4">
          <LearnerSurfaceSectionHeader
            eyebrow={copy('billing.overview.activity')}
            title={copy('billing.overview.recentInvoices')}
            action={(
              <Button variant="ghost" size="sm" className="self-start text-primary sm:self-auto" onClick={() => setActiveTab('invoices')}>
                {copy('billing.overview.viewAll')}
              </Button>
            )}
          />
          {recentInvoices.length === 0 ? (
            <EmptyState
              icon={<Receipt className="h-8 w-8" />}
              title={copy('billing.overview.noInvoices')}
            />
          ) : (
            <Card padding="none" className="overflow-hidden">
              <ul className="divide-y divide-border">
                {recentInvoices.map((invoice) => (
                  <li key={invoice.id} className="flex items-center justify-between gap-3 px-4 py-3 sm:px-5">
                    <div className="flex min-w-0 items-center gap-3">
                      <div className="rounded-lg bg-background-light p-2 text-muted">
                        <FileText className="h-4 w-4" aria-hidden="true" />
                      </div>
                      <div className="min-w-0">
                        <p className="text-sm font-semibold tabular-nums text-navy">
                          {formatLocale(invoice.date, 'date')}
                        </p>
                        <p className="text-2xs tabular-nums text-muted">
                          {invoice.amount} · <span title="Invoice reference (masked)">{maskProviderId(invoice.id)}</span>
                        </p>
                      </div>
                    </div>
                    <StatusPill label={invoice.status} />
                  </li>
                ))}
              </ul>
            </Card>
          )}
        </MotionSection>
      </TabPanel>

      {/* ── INVOICES ──────────────────────────────────────────── */}
      <TabPanel id="invoices" activeTab={activeTab} className="space-y-4">
        <LearnerSurfaceSectionHeader
          eyebrow={copy('billing.invoices.eyebrow')}
          title={copy('billing.invoices.title')}
          description={copy('billing.invoices.description')}
        />
        {invoices.length === 0 ? (
          <EmptyState
            icon={<Receipt className="h-8 w-8" />}
            title={copy('billing.invoices.empty')}
          />
        ) : (
          <Card padding="none" className="overflow-hidden">
            <ul className="divide-y divide-border">
              {invoices.map((invoice) => (
                <li
                  key={invoice.id}
                  className="flex flex-col gap-3 p-4 sm:flex-row sm:items-center sm:justify-between sm:p-5"
                >
                  <div className="flex min-w-0 items-center gap-4">
                    <div className="rounded-xl bg-background-light p-3 text-muted">
                      <FileText className="h-5 w-5" aria-hidden="true" />
                    </div>
                    <div className="min-w-0">
                      <p className="text-sm font-semibold tabular-nums text-navy">
                        {formatLocale(invoice.date, 'date')}
                      </p>
                      <p className="text-sm tabular-nums text-muted">
                        {invoice.amount} · <span title="Invoice reference (masked)">{maskProviderId(invoice.id)}</span>
                      </p>
                    </div>
                  </div>
                  <div className="flex flex-wrap items-center justify-between gap-3 sm:justify-end">
                    <StatusPill label={invoice.status} />
                    <Button
                      variant="outline"
                      loading={busyKey === `invoice:${invoice.id}`}
                      disabled={!invoiceDownloadsAvailable}
                      aria-busy={busyKey === `invoice:${invoice.id}`}
                      aria-disabled={!invoiceDownloadsAvailable || undefined}
                      title={!invoiceDownloadsAvailable ? 'Invoice downloads are unavailable on your current plan.' : undefined}
                      onClick={() => handleDownloadInvoice(invoice.id)}
                    >
                      <Download className="h-4 w-4" aria-hidden="true" />
                      {copy('billing.invoices.download')}
                    </Button>
                  </div>
                </li>
              ))}
            </ul>
          </Card>
        )}
        {!invoiceDownloadsAvailable ? (
          <p className="text-xs text-muted">
            {copy('billing.invoices.unavailableNote')}
          </p>
        ) : null}
      </TabPanel>

    </>
  );
}
