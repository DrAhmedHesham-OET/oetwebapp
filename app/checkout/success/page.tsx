'use client';

import { Suspense } from 'react';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { Clock } from 'lucide-react';

import { Button } from '@/components/ui/button';
import { ContactSupportWhatsAppButton } from '@/components/billing/send-proof-whatsapp-button';
import { CheckoutSuccessPoller } from '@/components/checkout';

/**
 * Post-payment confirmation. Two routes land here:
 *  - hosted card checkout, which returns `session_id` and is polled until the
 *    backend confirms fulfilment;
 *  - the embedded PayPal capture on /checkout/review, which redirects here with its
 *    `order` id — the same checkout session id the capture was created against — so
 *    it is polled the same way.
 *
 * The verdict (paid, manual fulfilment, failure) always comes from the backend poll;
 * URL parameters only ever supply the lookup reference and display wording.
 * Both end with a neutral "need a hand" WhatsApp CTA (spec 2026-07-15 §7; owner brief 13 Nov 2026: a payment
 * claim is only ever generated from a submitted proof on /billing/manual-payment).
 */
export default function CheckoutSuccessPage() {
  return (
    <Suspense fallback={null}>
      <CheckoutSuccessContent />
    </Suspense>
  );
}

function CheckoutSuccessContent() {
  const searchParams = useSearchParams();
  const sessionId = searchParams?.get('session_id') ?? '';
  const course = searchParams?.get('course') ?? '';
  const amountParam = searchParams?.get('amount');
  const currency = searchParams?.get('currency') ?? '';
  const reference = searchParams?.get('order') ?? searchParams?.get('quote') ?? '';
  const pollReference = sessionId || reference;
  const amount = amountParam != null && amountParam !== '' && Number.isFinite(Number(amountParam)) ? Number(amountParam) : null;

  return (
    <div className="page-safe-frame bg-background-light text-navy">
      <div className="mx-auto max-w-3xl space-y-6 px-4 py-12">
        <header>
          <h1 className="text-3xl font-bold">Thank you</h1>
          <p className="mt-1 text-sm text-muted">
            We are confirming your purchase with the payment processor.
          </p>
        </header>

        {pollReference ? (
          <CheckoutSuccessPoller sessionId={pollReference} />
        ) : (
          <ConfirmingPurchase course={course} />
        )}

        {/* A card or gateway payment is confirmed by the payment provider itself: no screenshot is needed, and
            this is a neutral help message, never a payment claim. A bank / wallet transfer is submitted with its
            receipt on the proof page instead. */}
        <div className="rounded-2xl border border-border bg-surface p-5 shadow-sm">
          <h2 className="text-sm font-bold text-navy">Need a hand with your order?</h2>
          <p className="mt-1 text-xs leading-5 text-muted">
            Message us on WhatsApp and we&apos;ll pick it up from there.
          </p>
          <ContactSupportWhatsAppButton
            className="mt-3"
            help={{
              items: course ? [{ name: course }] : undefined,
              currency: currency || undefined,
              total: amount ?? undefined,
              orderId: reference || undefined,
            }}
          />
        </div>
      </div>
    </div>
  );
}

function ConfirmingPurchase({ course }: { course: string }) {
  return (
    <div className="space-y-6">
      <div className="rounded-2xl border border-border bg-surface p-6">
        <div className="flex items-start gap-3">
          <Clock className="mt-0.5 h-6 w-6 flex-none text-muted" aria-hidden="true" />
          <div>
            <h2 className="text-lg font-semibold text-navy">Confirming your purchase</h2>
            {course ? <p className="mt-1 text-sm font-medium text-navy">{course}</p> : null}
            <p className="mt-2 text-sm leading-6 text-navy">
              We could not match this page to a checkout on your account. Your purchase is confirmed
              once the payment processor reports it — check Billing for the latest status.
            </p>
          </div>
        </div>
      </div>
      <div className="flex flex-wrap gap-3">
        <Button asChild>
          <Link href="/billing">Check Billing</Link>
        </Button>
        <Button asChild variant="outline">
          <Link href="/dashboard">Back to dashboard</Link>
        </Button>
      </div>
    </div>
  );
}
