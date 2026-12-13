'use client';

import { Suspense, useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { AlertCircle, ArrowRight, CheckCircle2, Clock, Loader2, RefreshCw } from 'lucide-react';

import { InlineAlert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { fetchBillingPaymentStatus } from '@/lib/api';
import { getQueryClient } from '@/components/providers/query-provider';
import { useAuth } from '@/contexts/auth-context';
import {
  buildPaymentReturnHref,
  readCheckoutReturnRef,
  resolveCheckoutReturnRefsFromSearch,
  type CheckoutReturnRef,
} from '@/lib/billing/checkout-return-ref';
import type { BillingPaymentStatus } from '@/lib/billing-types';
import { formatMoney } from '@/lib/money';
import { reportVerifiedPurchase } from '@/lib/marketing/tags';
import {
  clearStashedCheckoutContinuation,
  readStashedCheckoutContinuation,
  resolveCheckoutContinuation,
  type CheckoutContinuationResolution,
} from '@/lib/companion/checkout-continuation';
import { queryKeys } from '@/lib/query/keys';

type Phase = 'polling' | 'completed' | 'failed' | 'expired' | 'cancelled' | 'timeout';

export default function BillingPaymentReturnPage() {
  return (
    <Suspense fallback={<PaymentReturnShell phase="polling" />}>
      <BillingPaymentReturnContent />
    </Suspense>
  );
}

// Hosted-portal webhooks normally land within seconds, but slow gateways can
// take a minute or more. Poll generously so a learner is not told "still
// processing" while their payment is actually fine.
const POLL_WINDOW_MS = 120_000;
const POLL_FAST_INTERVAL_MS = 1000;
const POLL_SLOW_INTERVAL_MS = 2500;
const POLL_BACKOFF_AFTER_MS = 15_000;

function BillingPaymentReturnContent() {
  const searchParams = useSearchParams();
  const { user } = useAuth();
  const urlRefs = resolveCheckoutReturnRefsFromSearch(searchParams);
  const [storedRefs, setStoredRefs] = useState<CheckoutReturnRef | null | undefined>(undefined);
  const quoteId = urlRefs.quoteId ?? storedRefs?.quoteId ?? null;
  const sessionId = urlRefs.sessionId ?? storedRefs?.sessionId ?? null;
  // Signed return token: a payer with no learner session on this browser still reads this one order's status.
  const returnToken = urlRefs.token ?? storedRefs?.token ?? null;
  const initialStatus = searchParams?.get('status') ?? null;
  // Whop Elements appends US spellings (succeeded/canceled) to the return URL.
  const cancelledHint = initialStatus === 'cancelled' || initialStatus === 'canceled';
  const storageReady = storedRefs !== undefined || Boolean(urlRefs.quoteId || urlRefs.sessionId || urlRefs.token);
  const missingReference = storageReady && !quoteId && !sessionId && !returnToken;
  const [phase, setPhase] = useState<Phase>('polling');
  const [status, setStatus] = useState<BillingPaymentStatus | null>(null);
  const [pollAttempt, setPollAttempt] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [companionResume, setCompanionResume] = useState<CheckoutContinuationResolution | null>(null);

  useEffect(() => {
    setStoredRefs(readCheckoutReturnRef());
  }, []);

  useEffect(() => {
    if (typeof window === 'undefined' || !storageReady) return;
    if (!quoteId && !sessionId && !returnToken) return;
    try {
      if (window.top && window.top !== window.self) {
        window.top.location.replace(buildPaymentReturnHref({
          status: initialStatus,
          gateway: searchParams?.get('gateway') ?? storedRefs?.gateway ?? 'fawaterak',
          quoteId,
          sessionId,
          token: returnToken,
        }));
      }
    } catch {
      // Cross-origin parent — keep polling in this frame.
    }
  }, [initialStatus, quoteId, returnToken, searchParams, sessionId, storageReady, storedRefs?.gateway]);

  useEffect(() => {
    if (!missingReference) return;
    setPhase('failed');
    setError('Missing checkout reference. Please open Billing to confirm your purchase status.');
  }, [missingReference]);

  useEffect(() => {
    // The backend owns the verdict; a `?status=cancelled` hint may only reword
    // the polling state, never decide it. Always poll when a reference exists.
    if (!storageReady || missingReference) {
      return;
    }

    let cancelled = false;
    const started = Date.now();
    setPhase('polling');
    const poll = async () => {
      try {
        const result = await fetchBillingPaymentStatus({ quoteId, sessionId, token: returnToken });
        if (cancelled) return;
        setError(null);
        setStatus(result);
        if (result.status === 'completed') {
          setPhase('completed');
          if (quoteId) void reportVerifiedPurchase(quoteId);
          // Re-fetch every authoritative balance/entitlement surface so the
          // learner never sees stale state after a confirmed payment.
          getQueryClient().invalidateQueries({
            queryKey: queryKeys.dashboard.aiPackageCredits(user?.userId ?? 'current'),
          });
          getQueryClient().invalidateQueries({
            queryKey: queryKeys.dashboard.entitlement(user?.userId ?? 'current'),
          });
          getQueryClient().invalidateQueries({
            queryKey: queryKeys.dashboard.subscription(user?.userId ?? 'current'),
          });
          // P08 client wiring — resolve the Sami checkout-return continuation
          // (best-effort): the server polls authoritative fulfilment and either
          // restores the conversation or reports a still-pending approval.
          const stashed = readStashedCheckoutContinuation();
          if (stashed) {
            resolveCheckoutContinuation(stashed.ref)
              .then((resolution) => setCompanionResume(resolution))
              .catch(() => setCompanionResume(null))
              .finally(() => clearStashedCheckoutContinuation());
          }
          return;
        }
        if (result.status === 'cancelled' || result.status === 'failed') {
          setPhase(result.status === 'failed' ? 'failed' : 'cancelled');
          return;
        }
        if (result.status === 'expired') {
          setPhase('expired');
          return;
        }
      } catch (err) {
        if (!cancelled) setError(err instanceof Error ? err.message : 'Could not confirm payment yet.');
      }

      if (cancelled) return;
      if (Date.now() - started > POLL_WINDOW_MS) {
        setPhase('timeout');
        return;
      }
      const interval = Date.now() - started > POLL_BACKOFF_AFTER_MS ? POLL_SLOW_INTERVAL_MS : POLL_FAST_INTERVAL_MS;
      window.setTimeout(() => void poll(), interval);
    };

    void poll();
    return () => {
      cancelled = true;
    };
  }, [missingReference, pollAttempt, quoteId, returnToken, sessionId, storageReady, user?.userId]);

  return (
    <PaymentReturnShell
      phase={phase}
      status={status}
      error={error}
      cancelledHint={cancelledHint}
      successHint={initialStatus === 'success' || initialStatus === 'succeeded'}
      onCheckAgain={() => setPollAttempt((attempt) => attempt + 1)}
    
              companionResume={companionResume}
            />
  );
}

function PaymentReturnShell({ phase, status, error, onCheckAgain, cancelledHint, successHint, companionResume }: { phase: Phase; status?: BillingPaymentStatus | null; error?: string | null; onCheckAgain?: () => void; cancelledHint?: boolean; successHint?: boolean; companionResume?: CheckoutContinuationResolution | null }) {
  const destination = useMemo(() => {
    if (status?.productType === 'addon_purchase' && status.addOnCodes.some((code) => code.startsWith('pkg_'))) return '/ai-packages';
    if (status?.productType === 'addon_purchase') return '/billing';
    return '/dashboard?purchase=success';
  }, [status]);
  const retryHref = useMemo(() => {
    if (!status) return '/catalog';
    const params = new URLSearchParams();
    params.set('productType', status.productType || (status.targetPlanId ? 'plan_purchase' : 'addon_purchase'));
    if (status.targetPlanId) {
      params.set('priceId', status.targetPlanId);
    } else if (status.addOnCodes[0]) {
      params.set('priceId', status.addOnCodes[0]);
    }
    params.set('quantity', String(status.items[0]?.quantity ?? 1));
    return `/checkout/review?${params.toString()}`;
  }, [status]);

  const title = {
    polling: 'Confirming your payment',
    completed: 'Payment confirmed',
    failed: 'Payment could not be confirmed',
    expired: 'Your checkout session has expired',
    cancelled: 'Checkout cancelled',
    timeout: 'Still processing',
  }[phase];

  return (
    <main className="min-h-[var(--app-viewport-height,100dvh)] bg-background-light pb-[var(--safe-area-inset-bottom)] pt-[var(--safe-area-inset-top)] text-navy">
      <section className="mx-auto max-w-3xl px-4 py-14">
        <div className="rounded-lg border border-border bg-surface p-6 shadow-sm">
          <div className="flex items-start gap-3">
            <StatusIcon phase={phase} />
            <div>
              <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
              <p className="mt-2 text-sm leading-6 text-muted">{messageFor(phase, status, cancelledHint, successHint)}</p>
            </div>
          </div>

          {error ? <InlineAlert className="mt-5" variant="error">{error}</InlineAlert> : null}
          {phase === 'expired' ? (
            <InlineAlert className="mt-5" variant="info">
              If you already paid, do not worry — a successful payment is honoured even after this
              checkout window has closed. Check your email or Billing centre, or start a new checkout below.
            </InlineAlert>
          ) : null}

          {status ? (
            <div className="mt-6 rounded-lg border border-border bg-background-light p-4">
              <h2 className="text-sm font-semibold uppercase text-muted">Order summary</h2>
              <ul className="mt-3 space-y-2 text-sm">
                {status.items.map((item) => (
                  <li key={`${item.kind}:${item.code}`} className="flex items-start justify-between gap-3">
                    <span>{item.name}</span>
                    <span className="font-medium">{formatMoney(item.amount, { currency: item.currency })}</span>
                  </li>
                ))}
              </ul>
              <p className="mt-3 flex items-center justify-between border-t border-border pt-3 font-semibold">
                <span>Total</span>
                <span>{formatMoney(status.totalAmount, { currency: status.currency })}</span>
              </p>
            </div>
          ) : null}

          {phase === 'completed' && companionResume != null ? (
            <div
              role="status"
              className="mt-6 rounded-2xl border border-border bg-surface p-4"
            >
              <p className="text-sm font-medium">
                {companionResume.restored
                  ? 'Your Sami conversation is ready to continue'
                  : 'Your Sami conversation is waiting on one thing'}
              </p>
              <p className="mt-1 text-xs leading-5 text-muted">
                {companionResume.restored
                  ? 'Open the companion and pick up exactly where you left off — nothing needs re-explaining.'
                  : companionResume.access.reason === 'manually_disabled' || companionResume.pendingApproval
                    ? 'Your purchase was recorded, but access is not active yet (for example while a manual approval completes). The conversation stays open and will continue once access is granted.'
                    : 'Access is not active for this conversation yet. The conversation stays open.'}
              </p>
              <div className="mt-3 flex flex-wrap gap-2">
                <Button asChild size="sm">
                  <Link href={`/companion${companionResume.threadId ? `?thread=${encodeURIComponent(companionResume.threadId)}` : ''}`}>
                    Continue with Sami <ArrowRight className="h-4 w-4" />
                  </Link>
                </Button>
              </div>
            </div>
          ) : null}

          <div className="mt-6 flex flex-wrap gap-3">
            {phase === 'completed' ? (
              status?.verificationRequired ? (
                status?.verificationWhatsAppUrl || status?.whatsAppUrl ? (
                  <Button asChild>
                    <a href={status.verificationWhatsAppUrl ?? status.whatsAppUrl ?? '#'} target="_blank" rel="noreferrer">
                      Send receipt on WhatsApp <ArrowRight className="h-4 w-4" />
                    </a>
                  </Button>
                ) : null
              ) : status?.manualDeliveryRequired && status.whatsAppUrl ? (
                <Button asChild>
                  <a href={status.whatsAppUrl} target="_blank" rel="noreferrer">
                    Contact us on WhatsApp <ArrowRight className="h-4 w-4" />
                  </a>
                </Button>
              ) : (
                <Button asChild>
                  <Link href={destination}>Continue <ArrowRight className="h-4 w-4" /></Link>
                </Button>
              )
            ) : null}
            {phase === 'polling' ? (
              <Button disabled>
                <Loader2 className="h-4 w-4 animate-spin" /> Waiting for confirmation
              </Button>
            ) : null}
            {phase === 'timeout' && onCheckAgain ? (
              <Button onClick={onCheckAgain}>
                <RefreshCw className="h-4 w-4" /> Check again
              </Button>
            ) : null}
            {phase === 'expired' ? (
              <Button asChild>
                <Link href={retryHref}>Start New Checkout</Link>
              </Button>
            ) : null}
            {phase === 'failed' || phase === 'cancelled' ? (
              <Button asChild>
                <Link href={retryHref}>Try again</Link>
              </Button>
            ) : null}
            <Button asChild variant="outline">
              <Link href="/billing">Billing center</Link>
            </Button>
          </div>
        </div>
      </section>
    </main>
  );
}

function StatusIcon({ phase }: { phase: Phase }) {
  if (phase === 'completed') return <CheckCircle2 className="mt-1 h-7 w-7 flex-none text-success-strong" />;
  if (phase === 'polling') return <Loader2 className="mt-1 h-7 w-7 flex-none animate-spin text-primary" />;
  if (phase === 'timeout') return <Clock className="mt-1 h-7 w-7 flex-none text-warning-strong" />;
  return <AlertCircle className="mt-1 h-7 w-7 flex-none text-danger-strong" />;
}

function messageFor(phase: Phase, status?: BillingPaymentStatus | null, cancelledHint?: boolean, successHint?: boolean) {
  if (phase === 'completed' && status?.verificationRequired) {
    return status.verificationMessage
      ?? 'Payment received — your order is Pending Verification. An admin will approve it shortly; you can also send your receipt on WhatsApp.';
  }
  if (phase === 'completed' && status?.manualDeliveryRequired) {
    return 'Your payment has been received. Any website access in your package (such as Listening Recalls) is active now; the TutorBook itself is prepared and sent to you separately. Message us on WhatsApp if you have not heard from us.';
  }
  if (phase === 'completed') return 'Your payment has been received and your account has been updated.';
  if (phase === 'cancelled') return status?.failureReason ?? 'No charge was made. You can safely retry when ready.';
  // Exact required copy: even though the 15-minute checkout window closed, a payment
  // the gateway already confirmed is still honoured — this only means no confirmed
  // payment is on record for this checkout.
  if (phase === 'expired') return 'Your checkout session has expired. Please start a new checkout.';
  if (phase === 'failed') return status?.failureReason ?? 'The payment portal did not complete this order.';
  if (phase === 'timeout') return 'Your payment may still be processing — your purchase activates automatically once it is confirmed. Use "Check again", or look at Billing or your email in a few minutes. You will not be charged twice for this order.';
  // Polling: the gateway already told us payment went through (redirect/onComplete
  // carried status=success) — say so plainly rather than a generic "confirming" line,
  // and never say "failed" while this verification is still in flight.
  if (successHint) return 'Payment received. We are confirming your purchase.';
  if (cancelledHint) return 'You cancelled this checkout. We are confirming the final status with the provider.';
  return 'We are confirming your payment with the provider. This usually takes a few seconds.';
}
