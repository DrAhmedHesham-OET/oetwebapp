'use client';

import { useEffect, useState } from 'react';
import Image from 'next/image';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { CheckCircle2, Clock, Loader2, ShieldCheck, XCircle } from 'lucide-react';
import { ContactSupportWhatsAppButton } from '@/components/billing/send-proof-whatsapp-button';
import { Button } from '@/components/ui/button';
import { useAuth } from '@/contexts/auth-context';
import { fetchBillingPaymentStatus } from '@/lib/api/billing-core';
import { listOwnManualPayments } from '@/lib/api/billing-expansion';
import { adsBackHref } from '@/lib/ads-funnel/state';
import { useAccountSetupPending } from '@/lib/ads-funnel/use-account-setup-pending';
import { reportVerifiedPurchase, trackAdsEventOnce } from '@/lib/marketing/tags';
import { AdsFooter } from './ads-footer';

type Phase = 'checking' | 'confirmed' | 'manual' | 'processing' | 'failed' | 'unknown';

const POLL_MS = 4000;
const POLL_WINDOW_MS = 3 * 60 * 1000;
const MANUAL_OPEN = new Set(['pending', 'needs_review', 'submitted']);
const MANUAL_DONE = new Set(['approved', 'paid']);

/**
 * After payment (owner spec v1.2 page 13): the online-confirmed state or the manual-receipt-received state, decided
 * from the server (payment status and the buyer's own manual payments), never from the address alone.
 */
export function AdsThankYou() {
  const searchParams = useSearchParams();
  const quoteId = searchParams?.get('quoteId')?.trim() || null;
  const { user, loading: authLoading, isAuthenticated } = useAuth();
  const [phase, setPhase] = useState<Phase>('checking');
  const [backHref, setBackHref] = useState('/go');

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect -- this tab's storage exists only after mount
    setBackHref(adsBackHref());
  }, []);

  useEffect(() => {
    if (authLoading) return undefined;
    if (!isAuthenticated || !quoteId) {
      setPhase('unknown');
      return undefined;
    }
    let cancelled = false;
    let timer: number | undefined;
    const started = Date.now();

    const poll = async () => {
      let manualOpen = false;
      try {
        const rows = await listOwnManualPayments();
        const row = rows.find((item) => item.quoteId === quoteId || item.orderId === quoteId);
        if (row && MANUAL_DONE.has(String(row.status))) {
          if (!cancelled) setPhase('confirmed');
          return;
        }
        manualOpen = Boolean(row && MANUAL_OPEN.has(String(row.status)));
      } catch {
        // The payment status below still decides.
      }
      try {
        const status = await fetchBillingPaymentStatus({ quoteId });
        if (cancelled) return;
        if (status.status === 'completed') {
          setPhase('confirmed');
          void reportVerifiedPurchase(quoteId);
          return;
        }
        if (manualOpen) {
          setPhase('manual');
          return;
        }
        if (status.status === 'failed' || status.status === 'cancelled' || status.status === 'expired') {
          setPhase('failed');
          return;
        }
      } catch {
        if (cancelled) return;
        if (manualOpen) {
          setPhase('manual');
          return;
        }
      }
      if (cancelled) return;
      if (Date.now() - started > POLL_WINDOW_MS) {
        setPhase('processing');
        return;
      }
      timer = window.setTimeout(() => void poll(), POLL_MS);
    };
    void poll();
    return () => {
      cancelled = true;
      if (timer) window.clearTimeout(timer);
    };
  }, [authLoading, isAuthenticated, quoteId]);

  const setupPendingState = useAccountSetupPending(isAuthenticated, user);
  const setupPending = setupPendingState !== false;
  const registeredCustomer = isAuthenticated && setupPendingState === false;

  useEffect(() => {
    if (phase === 'confirmed' && quoteId && isAuthenticated && !setupPending) {
      trackAdsEventOnce(quoteId, 'access_activated', { orderId: quoteId });
    }
  }, [isAuthenticated, phase, quoteId, setupPending]);

  return (
    <div className="flex min-h-[var(--app-viewport-height,100dvh)] flex-col bg-background-light text-navy">
      <header className="border-b border-border bg-surface">
        <div className="mx-auto max-w-3xl px-4 py-3 sm:px-6">
          <Image src="/brand/oet-with-dr-hesham-logo.png" alt="OET with Dr Hesham" width={1200} height={600} unoptimized priority className="h-10 w-auto object-contain" />
        </div>
      </header>
      <main className="mx-auto w-full max-w-xl flex-1 px-4 py-10 sm:px-6">
        <div className="rounded-surface border border-border bg-surface p-6 text-center shadow-sm sm:p-8">
          <StateBody phase={phase} registrationDone={setupPendingState === false} />

          {phase === 'failed' ? (
            <div className="mt-6 flex flex-col gap-3">
              <Button asChild fullWidth>
                <Link href={backHref}>Choose a package again</Link>
              </Button>
            </div>
          ) : (
            <div className="mt-6 flex flex-col gap-3">
              {phase === 'unknown' && !isAuthenticated ? (
                <Button asChild fullWidth>
                  <Link href="/sign-in?next=%2Fcomplete-registration">Sign in to continue</Link>
                </Button>
              ) : registeredCustomer ? (
                // An existing registered customer has nothing to set up: straight to the account (owner, 2 Dec 2026).
                <Button asChild fullWidth>
                  <Link href="/dashboard">Continue to my account</Link>
                </Button>
              ) : (
                <>
                  <Button asChild fullWidth>
                    <Link href="/complete-registration">Complete my registration</Link>
                  </Button>
                  <Link href="/dashboard" className="text-sm font-semibold text-primary underline-offset-4 hover:underline">
                    Already registered? Continue to my account.
                  </Link>
                </>
              )}
              <p className="flex items-center justify-center gap-1.5 text-xs text-muted">
                <ShieldCheck className="h-3.5 w-3.5 text-success-strong" aria-hidden="true" />{' '}
                {registeredCustomer ? 'Your order details have also been sent by email.' : 'A secure registration link has also been sent by email.'}
              </p>
            </div>
          )}
        </div>

        <div className="mt-6 rounded-card border border-border bg-surface p-5 text-center">
          <p className="text-sm font-semibold text-navy">Questions about your order?</p>
          <p className="mt-1 text-xs text-muted">This is optional. Message us on WhatsApp and we will help you straight away.</p>
          <ContactSupportWhatsAppButton className="mt-3" label="Contact us on WhatsApp" help={quoteId ? { orderId: quoteId } : undefined} />
        </div>
      </main>
      <AdsFooter />
    </div>
  );
}

function StateBody({ phase, registrationDone }: { phase: Phase; registrationDone: boolean }) {
  if (phase === 'checking') {
    return (
      <div role="status" aria-live="polite">
        <Loader2 className="mx-auto h-10 w-10 animate-spin text-primary" aria-hidden="true" />
        <h1 className="mt-4 text-2xl font-bold">Checking your order</h1>
        <p className="mt-2 text-sm text-muted">We are confirming your order. This usually takes a few seconds.</p>
      </div>
    );
  }
  if (phase === 'confirmed') {
    return (
      <div role="status" aria-live="polite">
        <CheckCircle2 className="mx-auto h-12 w-12 text-success-strong" aria-hidden="true" />
        <h1 className="mt-4 text-2xl font-bold">Thank you!</h1>
        <p className="mt-2 text-base font-semibold">Your payment is confirmed.</p>
        <p className="mt-1 text-sm text-muted">Your selected package and next steps have been emailed to you.</p>
      </div>
    );
  }
  if (phase === 'manual') {
    return (
      <div role="status" aria-live="polite">
        <Clock className="mx-auto h-12 w-12 text-warning-strong" aria-hidden="true" />
        <h1 className="mt-4 text-2xl font-bold">Thank you!</h1>
        <p className="mt-2 text-base font-semibold">Your payment receipt has been received.</p>
        <p className="mt-1 text-sm font-semibold text-warning-strong">Pending verification by our team.</p>
        <p className="mt-1 text-sm text-muted">
          You do not need to send us anything or upload your receipt again. Your access starts as soon as we verify the transfer
          {registrationDone ? '.' : ' and your registration is complete. You can complete your registration now.'}
        </p>
      </div>
    );
  }
  if (phase === 'failed') {
    return (
      <div role="status" aria-live="polite">
        <XCircle className="mx-auto h-12 w-12 text-danger-strong" aria-hidden="true" />
        <h1 className="mt-4 text-2xl font-bold">Your payment was not completed</h1>
        <p className="mt-2 text-sm text-muted">Nothing was charged for this attempt. You can choose your package again and pay with any method.</p>
      </div>
    );
  }
  if (phase === 'processing') {
    return (
      <div role="status" aria-live="polite">
        <Clock className="mx-auto h-12 w-12 text-primary" aria-hidden="true" />
        <h1 className="mt-4 text-2xl font-bold">Thank you!</h1>
        <p className="mt-2 text-sm text-muted">
          Your payment provider has not confirmed the payment yet. We will email you as soon as it does. You can complete your account now.
        </p>
      </div>
    );
  }
  return (
    <div>
      <CheckCircle2 className="mx-auto h-12 w-12 text-success-strong" aria-hidden="true" />
      <h1 className="mt-4 text-2xl font-bold">Thank you!</h1>
      <p className="mt-2 text-sm text-muted">Your order details and next steps have been sent to your email address.</p>
    </div>
  );
}
