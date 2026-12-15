'use client';

import Link from 'next/link';
import { ArrowLeft, CreditCard, ShieldCheck } from 'lucide-react';

import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';

/**
 * Payment-methods landing. We never store card details on our side: each
 * payment is made at checkout with the provider the learner chooses, so this
 * page explains that and links to the billing page.
 */
export default function AccountPaymentMethodsPage() {
  return (
    <div className="mx-auto max-w-3xl space-y-6 px-4 py-10">
      <header>
        <Link
          href="/account/billing"
          className="inline-flex items-center gap-1 text-xs text-muted hover:text-navy"
        >
          <ArrowLeft className="h-3.5 w-3.5" aria-hidden="true" /> Billing overview
        </Link>
        <h1 className="mt-2 text-3xl font-bold text-navy">Payment methods</h1>
        <p className="mt-1 text-sm text-muted">
          You choose how to pay at checkout each time, so there is no saved card to manage here.
        </p>
      </header>

      <Card padding="lg">
        <div className="flex items-start gap-3">
          <span className="inline-flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-primary/10 text-primary">
            <CreditCard className="h-5 w-5" aria-hidden="true" />
          </span>
          <div>
            <h2 className="text-lg font-semibold text-navy">Manage your payments</h2>
            <p className="mt-1 text-sm text-muted">
              Your billing page shows your subscription and invoices, and is where you upload a bank
              transfer proof.
            </p>
            <Button asChild className="mt-4">
              <Link href="/billing">Open billing</Link>
            </Button>
          </div>
        </div>
      </Card>

      <Card padding="lg" className="text-sm text-muted shadow-none">
        <div className="flex items-start gap-2">
          <ShieldCheck className="mt-0.5 h-4 w-4 flex-none text-success-strong" aria-hidden="true" />
          <p>
            We never see your full card number or CVV. For receipts and past charges, see your{' '}
            <Link href="/account/billing/invoices" className="text-primary hover:underline">
              invoice history
            </Link>
            .
          </p>
        </div>
      </Card>
    </div>
  );
}
