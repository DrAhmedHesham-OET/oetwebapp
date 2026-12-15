'use client';

import { useState } from 'react';
import Link from 'next/link';
import { Button } from '@/components/ui/button';
import { ArrowRight, Banknote, ExternalLink, Landmark, QrCode, Smartphone } from 'lucide-react';
import { cn } from '@/lib/utils';
import { useActivePaymentMethods, withMethodParam } from '@/components/billing/use-active-payment-methods';
import { CopyField } from './copy-field';
import {
  ManualPaymentPayableLine,
  ManualPaymentStatusNotice,
  ManualPaymentWarning,
  quoteIdFromHref,
  useManualPaymentInitiate,
  useManualPaymentOrderTotal,
} from './manual-payment-warning';

type Field = { label: string; value: string; mono?: boolean };

interface EgyptMethod {
  id: string;
  /** The admin-configured payment-method key (Admin > Billing > Payment methods) this panel presents. */
  methodKey: string;
  tab: string;
  icon: React.ReactNode;
  title: string;
  badge?: string;
  fields: Field[];
  instructions: string;
  link?: { label: string; href: string };
  qrSrc?: string;
}

// Mirrors the seeded `inside_egypt` methods on /billing/manual-payment. Shown here
// with the real handles/numbers so learners can copy them without leaving checkout;
// proof upload still happens on the manual-payment page.
const METHODS: EgyptMethod[] = [
  {
    id: 'instapay',
    methodKey: 'instapay_qr_link',
    tab: 'InstaPay',
    icon: <QrCode className="h-4 w-4" />,
    title: 'InstaPay (QR or link)',
    fields: [{ label: 'InstaPay address', value: 'drahmedhesham_work@instapay' }],
    instructions:
      'Open InstaPay or your banking app, scan the QR or use the link, pay the exact amount, then upload your receipt.',
    link: { label: 'Open InstaPay link', href: 'https://ipn.eg/S/drahmedhesham_work/instapay/2wqbVW' },
    qrSrc: '/payment/instapay-qr.jpg',
  },
  {
    id: 'vodafone',
    methodKey: 'vodafone_cash_fawry',
    tab: 'Vodafone',
    icon: <Smartphone className="h-4 w-4" />,
    title: 'Vodafone Cash / Fawry',
    fields: [
      { label: 'Wallet number', value: '+201062365271' },
      { label: 'Account name', value: 'Ahmed Hesham Ibrahim Abdrabu', mono: false },
    ],
    instructions:
      'Send the exact amount to the number above via Vodafone Cash or Fawry, then upload the confirmation screenshot.',
  },
  {
    id: 'qnb',
    methodKey: 'qnb_egypt',
    tab: 'Bank',
    icon: <Landmark className="h-4 w-4" />,
    title: 'QNB Egypt bank transfer',
    badge: 'Inside Egypt only',
    fields: [
      { label: 'Account name', value: 'AHMED HISHAM IBRAHIM ABDRABO IBRAHIM', mono: false },
      { label: 'QNB account number', value: '1002506251368' },
    ],
    instructions: 'Transfer the exact amount to the QNB account above, then upload your proof of payment.',
  },
];

/** How each method reads in "Pay exactly ... by {method}". */
const PAY_LABELS: Record<string, string> = { instapay: 'InstaPay', vodafone: 'Vodafone Cash', qnb: 'QNB bank transfer' };

export function EgyptPaymentMethods({ egyptHref, disabled }: { egyptHref: string; disabled?: boolean }) {
  const [activeId, setActiveId] = useState<string>(METHODS[0]!.id);
  const { status, keys, reload } = useActivePaymentMethods();

  // Only a method the admin has ENABLED is offered; the handles / numbers below are the owner-supplied ones.
  const available = status === 'ready' ? METHODS.filter((m) => keys.has(m.methodKey)) : [];
  const active = available.find((m) => m.id === activeId) ?? available[0] ?? null;
  const proofHref = withMethodParam(egyptHref, active?.methodKey);
  // Tell the server which method the learner is looking at (remembers it, e-mails the resume link once per order) and
  // show the exact payable amount when the method takes another currency. Only when the panel shows a real method.
  const quoteId = quoteIdFromHref(egyptHref);
  const { payable, paymentState, coveringOrderId } = useManualPaymentInitiate(quoteId, status === 'ready' ? active?.methodKey : null);
  const orderTotal = useManualPaymentOrderTotal(payable ? quoteId : null);

  if (status === 'loading') {
    return <p className="text-sm text-muted" role="status">Loading the payment details…</p>;
  }

  if (status === 'failed') {
    return (
      <div role="alert" className="rounded-xl border border-warning/30 bg-warning/10 p-3 text-sm text-navy">
        <p>We couldn&apos;t load the local payment methods just now.</p>
        <div className="mt-2 flex flex-wrap gap-2">
          <Button type="button" size="sm" variant="outline" onClick={reload}>Try again</Button>
        </div>
        <p className="mt-2 text-xs text-muted">
          If you have already paid, you can still upload your receipt and choose the method on the next page.
        </p>
        <Button asChild fullWidth className="mt-3 text-sm font-semibold">
          <Link
            href={disabled ? '#' : egyptHref}
            aria-disabled={disabled}
            tabIndex={disabled ? -1 : undefined}
            onClick={(e) => {
              if (disabled) e.preventDefault();
            }}
            className={cn(disabled && 'pointer-events-none opacity-50')}
          >
            I&apos;ve already paid - Upload my receipt <ArrowRight className="h-4 w-4" aria-hidden="true" />
          </Link>
        </Button>
        <ManualPaymentWarning variant="short" />
      </div>
    );
  }

  if (!active) {
    return (
      <p className="rounded-xl border border-border bg-surface p-3 text-sm text-muted" role="status">
        Local payment methods inside Egypt are not available right now. Please choose another payment route.
      </p>
    );
  }

  // The package already has a receipt waiting or is paid (this order or a duplicate of it): never show payment details again.
  if (paymentState !== 'open') {
    return <ManualPaymentStatusNotice state={paymentState} coveringOrderId={coveringOrderId} />;
  }

  return (
    <div>
      {/* Method tabs — only the enabled methods, every option in view without a long scroll */}
      <div
        className="grid gap-1.5 rounded-xl border border-border bg-surface p-1"
        style={{ gridTemplateColumns: `repeat(${available.length}, minmax(0, 1fr))` }}
        role="group"
        aria-label="Payment method"
      >
        {available.map((m) => {
          const isActive = m.id === active.id;
          return (
            <button
              key={m.id}
              type="button"
              onClick={() => setActiveId(m.id)}
              aria-pressed={isActive}
              className={cn(
                'flex min-h-11 items-center justify-center gap-1.5 rounded-lg px-2 py-2 text-xs font-bold transition',
                isActive ? 'bg-primary text-white shadow-sm dark:bg-primary-700' : 'text-muted hover:text-navy',
              )}
            >
              {m.icon}
              {m.tab}
            </button>
          );
        })}
      </div>

      <ManualPaymentWarning className="mt-3" />
      <ManualPaymentPayableLine className="mt-3" payable={payable} methodLabel={PAY_LABELS[active.id] ?? active.tab} orderTotal={orderTotal} />

      <div className="mt-3 rounded-2xl border border-border bg-background-light/50 p-4">
        <div className="flex flex-wrap items-center gap-2">
          <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-lg bg-primary/10 text-primary">
            {active.icon}
          </span>
          <p className="text-sm font-bold text-navy">{active.title}</p>
          {active.badge ? (
            <span className="rounded-full bg-amber-100 px-2 py-0.5 text-2xs font-semibold text-amber-700">
              {active.badge}
            </span>
          ) : null}
        </div>

        <div className="mt-3 space-y-2">
          {active.fields.map((f) => (
            <CopyField key={`${active.id}-${f.label}`} label={f.label} value={f.value} mono={f.mono ?? true} />
          ))}
        </div>

        {active.qrSrc ? (
          <div className="mt-3 flex justify-center">
            {/* eslint-disable-next-line @next/next/no-img-element */}
            <img
              src={active.qrSrc}
              alt={`${active.title} QR code`}
              className="h-40 w-40 rounded-xl border border-border bg-white object-contain p-2"
            />
          </div>
        ) : null}

        {active.link ? (
          <Button asChild variant="outline" fullWidth className="mt-3 border-primary/30 bg-primary/5 font-semibold text-primary hover:bg-primary/10">
            <a href={active.link.href} target="_blank" rel="noopener noreferrer">
              <ExternalLink className="h-4 w-4" aria-hidden="true" /> {active.link.label}
            </a>
          </Button>
        ) : null}

        <p className="mt-3 flex items-start gap-2 text-xs leading-5 text-muted">
          <Banknote className="mt-0.5 h-4 w-4 shrink-0 text-primary" />
          {active.instructions}
        </p>
      </div>

      <Button asChild fullWidth size="lg" className="mt-4 text-sm font-semibold">
        <Link
          href={disabled ? '#' : proofHref}
          aria-disabled={disabled}
          tabIndex={disabled ? -1 : undefined}
          onClick={(e) => {
            if (disabled) e.preventDefault();
          }}
          className={cn(disabled && 'pointer-events-none opacity-50')}
        >
          I&apos;ve already paid - Upload my receipt <ArrowRight className="h-4 w-4" aria-hidden="true" />
        </Link>
      </Button>
      <ManualPaymentWarning variant="short" />
    </div>
  );
}
