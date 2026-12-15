'use client';

import { useState } from 'react';
import Link from 'next/link';
import { Button } from '@/components/ui/button';
import { ChevronDown, Globe2, Landmark, MapPin, ShieldCheck, Upload } from 'lucide-react';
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

interface Bank {
  id: string;
  /** Short tab label. */
  tag: string;
  /** Brand accent used for the little colour dot. */
  swatch: string;
  insideUk: Field[];
  international: Field[];
}

// Owner-supplied UK receiving account details. Which bank / scope is OFFERED is decided by the admin payment-method
// settings (see useActivePaymentMethods); a bank that is not enabled there is never shown.
const BANKS: Bank[] = [
  {
    id: 'hsbc',
    tag: 'HSBC',
    swatch: 'bg-[#db0011]',
    insideUk: [
      { label: 'Account name', value: 'Ahmed Hesham Ibrahim Abdrabu Ibrahim', mono: false },
      { label: 'Account number', value: '64686063' },
      { label: 'Sort code', value: '40-16-64' },
    ],
    international: [
      { label: 'Account name', value: 'Ahmed Hesham Ibrahim Abdrabu Ibrahim', mono: false },
      { label: 'IBAN', value: 'GB57HBUK40166464686063' },
      { label: 'SWIFT / BIC', value: 'HBUKGB4196Y' },
    ],
  },
  {
    id: 'lloyds',
    tag: 'Lloyds',
    swatch: 'bg-[#006a4d]',
    insideUk: [
      { label: 'Account name', value: 'Ahmed Ibrahim', mono: false },
      { label: 'Account number', value: '84744968' },
      { label: 'Sort code', value: '77-48-17' },
    ],
    international: [
      { label: 'Account name', value: 'Ahmed Ibrahim', mono: false },
      { label: 'IBAN', value: 'GB22LOYD77481784744968' },
      { label: 'SWIFT / BIC', value: 'LOYDGB21W78' },
    ],
  },
  {
    id: 'barclays',
    tag: 'Barclays',
    swatch: 'bg-[#00aeef]',
    insideUk: [
      { label: 'Account name', value: 'AHMED IBRAHIM', mono: false },
      { label: 'Account number', value: '10274178' },
      { label: 'Sort code', value: '20-25-44' },
    ],
    international: [
      { label: 'Account name', value: 'AHMED IBRAHIM', mono: false },
      { label: 'Account number', value: '10274178' },
      { label: 'Sort code', value: '20-25-44' },
      { label: 'IBAN', value: 'GB90BUKB20254410274178' },
      { label: 'SWIFT / BIC', value: 'BUKBGB22' },
    ],
  },
];

type Scope = 'insideUk' | 'international';

/** The admin-configured payment-method key (Admin > Billing > Payment methods) behind a bank + scope. */
function methodKeyFor(bankId: string, scope: Scope): string {
  return `${bankId}_${scope === 'insideUk' ? 'uk' : 'international'}_transfer`;
}

interface UkBankTransferProps {
  /** Pre-filled link to /billing/manual-payment where the learner uploads the transfer receipt. */
  uploadHref?: string;
  /** Start expanded - used when the UK transfer is the payment category the learner chose. */
  defaultOpen?: boolean;
}

export function UkBankTransfer({ uploadHref, defaultOpen = false }: UkBankTransferProps) {
  const [open, setOpen] = useState(defaultOpen);
  const [bankId, setBankId] = useState<string>(BANKS[0]!.id);
  const [scope, setScope] = useState<Scope>('insideUk');
  const { status, keys, reload } = useActivePaymentMethods();

  // Only a bank the admin has ENABLED is offered (owner brief 13 Nov 2026, PAY-03D). The account details below
  // are the owner-supplied static ones; whether a bank / scope can be chosen is decided by the admin settings.
  const enabled = (id: string, s: Scope) => keys.has(methodKeyFor(id, s));
  const availableBanks = status === 'ready'
    ? BANKS.filter((b) => enabled(b.id, 'insideUk') || enabled(b.id, 'international'))
    : [];

  // If what the learner picked is not enabled, show the first enabled combination instead.
  const bank = availableBanks.find((b) => b.id === bankId) ?? availableBanks[0] ?? null;
  const effectiveScope: Scope = bank
    ? enabled(bank.id, scope) ? scope : enabled(bank.id, 'insideUk') ? 'insideUk' : 'international'
    : scope;
  const fields = bank ? (effectiveScope === 'insideUk' ? bank.insideUk : bank.international) : [];
  const selectedKey = bank ? methodKeyFor(bank.id, effectiveScope) : null;
  const proofHref = uploadHref ? withMethodParam(uploadHref, selectedKey) : undefined;
  // Only once the bank details are actually on screen: remember the method server-side (resume e-mail once per order)
  // and show the exact payable amount when the server returns one.
  const quoteId = quoteIdFromHref(uploadHref);
  const { payable, paymentState, coveringOrderId } = useManualPaymentInitiate(quoteId, open && status === 'ready' ? selectedKey : null);
  const orderTotal = useManualPaymentOrderTotal(payable ? quoteId : null);

  const subtitle = status === 'ready' && availableBanks.length > 0
    ? `${availableBanks.map((b) => b.tag).join(' · ')}: from inside the UK or abroad`
    : 'UK bank transfer from inside the UK or abroad';

  return (
    <div className="overflow-hidden rounded-2xl border border-border bg-background-light/50">
      <button
        type="button"
        onClick={() => setOpen((o) => !o)}
        aria-expanded={open}
        className="flex w-full items-center gap-3 px-4 py-3.5 text-left transition hover:bg-background-light"
      >
        <span className="flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-primary/10 text-primary">
          <Landmark className="h-5 w-5" />
        </span>
        <span className="min-w-0 flex-1">
          <span className="block text-sm font-bold text-navy">Pay by UK bank transfer</span>
          <span className="block text-xs text-muted">{subtitle}</span>
        </span>
        <ChevronDown className={cn('h-5 w-5 shrink-0 text-muted transition-transform', open && 'rotate-180')} />
      </button>

      {open ? (
        <div className="border-t border-border px-3 pb-4 pt-3.5 sm:px-4">
          {status === 'loading' ? (
            <p className="text-sm text-muted" role="status">Loading the bank details…</p>
          ) : null}

          {status === 'failed' ? (
            <div role="alert" className="rounded-xl border border-warning/30 bg-warning/10 p-3 text-sm text-navy">
              <p>We couldn&apos;t load the bank details just now.</p>
              <div className="mt-2 flex flex-wrap gap-2">
                <Button type="button" size="sm" variant="outline" onClick={reload}>Try again</Button>
              </div>
              <p className="mt-2 text-xs text-muted">
                If you have already transferred, you can still upload your receipt and choose the bank on the next page.
              </p>
              {uploadHref ? (
                <Button asChild fullWidth className="mt-3 font-bold">
                  <Link href={uploadHref}>
                    <Upload className="h-4 w-4" aria-hidden="true" />
                    I&apos;ve already paid - Upload my receipt
                  </Link>
                </Button>
              ) : null}
              {uploadHref ? <ManualPaymentWarning variant="short" /> : null}
            </div>
          ) : null}

          {status === 'ready' && !bank ? (
            <p className="rounded-xl border border-border bg-surface p-3 text-sm text-muted" role="status">
              UK bank transfer is not available right now. Please choose another payment route.
            </p>
          ) : null}

          {/* The package already has a receipt waiting or is paid (this order or a duplicate of it): no bank details again. */}
          {status === 'ready' && bank && paymentState !== 'open' ? (
            <ManualPaymentStatusNotice state={paymentState} coveringOrderId={coveringOrderId} />
          ) : null}

          {status === 'ready' && bank && paymentState === 'open' ? (
            <>
              <ManualPaymentWarning className="mb-3" />
              <ManualPaymentPayableLine
                className="mb-3"
                payable={payable}
                methodLabel={`${bank.tag} bank transfer`}
                orderTotal={orderTotal}
              />

              {/* Bank selector — only enabled banks */}
              <div className="flex gap-1 rounded-xl border border-border bg-surface p-1 sm:gap-1.5" role="group" aria-label="Receiving bank">
                {availableBanks.map((b) => {
                  const active = b.id === bank.id;
                  return (
                    <button
                      key={b.id}
                      type="button"
                      onClick={() => setBankId(b.id)}
                      aria-pressed={active}
                      className={cn(
                        'flex min-h-11 min-w-0 flex-1 items-center justify-center gap-1.5 rounded-lg px-1.5 py-2 text-xs font-bold transition sm:px-2',
                        active ? 'bg-primary text-white shadow-sm dark:bg-primary-700' : 'text-muted hover:text-navy',
                      )}
                    >
                      <span className={cn('h-2 w-2 shrink-0 rounded-full', active ? 'bg-white/90' : b.swatch)} />
                      <span className="truncate">{b.tag}</span>
                    </button>
                  );
                })}
              </div>

              {/* Inside-UK vs International — only enabled scopes of this bank */}
              <div
                className="mt-3 grid gap-1.5 rounded-xl border border-border bg-surface p-1"
                style={{ gridTemplateColumns: `repeat(${(enabled(bank.id, 'insideUk') ? 1 : 0) + (enabled(bank.id, 'international') ? 1 : 0)}, minmax(0, 1fr))` }}
                role="group"
                aria-label="Account type"
              >
                {enabled(bank.id, 'insideUk') ? (
                  <ScopeButton
                    active={effectiveScope === 'insideUk'}
                    onClick={() => setScope('insideUk')}
                    icon={<MapPin className="h-3.5 w-3.5" />}
                    label="Inside the UK"
                  />
                ) : null}
                {enabled(bank.id, 'international') ? (
                  <ScopeButton
                    active={effectiveScope === 'international'}
                    onClick={() => setScope('international')}
                    icon={<Globe2 className="h-3.5 w-3.5" />}
                    label="International"
                  />
                ) : null}
              </div>

              <div className="mt-3 space-y-2">
                {fields.map((f) => (
                  <CopyField key={`${bank.id}-${effectiveScope}-${f.label}`} label={f.label} value={f.value} mono={f.mono ?? true} />
                ))}
              </div>

              <p className="mt-3 flex items-start gap-2 rounded-xl bg-primary/5 px-3 py-2.5 text-xs leading-5 text-navy/80">
                <ShieldCheck className="mt-0.5 h-4 w-4 shrink-0 text-primary" />
                <span>
                  Use your <strong className="font-semibold text-navy">full name + course</strong> as the transfer reference.
                </span>
              </p>

              {proofHref ? (
                <Button asChild fullWidth className="mt-3 font-bold">
                  <Link href={proofHref}>
                    <Upload className="h-4 w-4" aria-hidden="true" />
                    I&apos;ve already paid - Upload my receipt
                  </Link>
                </Button>
              ) : null}
              {proofHref ? <ManualPaymentWarning variant="short" /> : null}
            </>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}

function ScopeButton({
  active,
  onClick,
  icon,
  label,
}: {
  active: boolean;
  onClick: () => void;
  icon: React.ReactNode;
  label: string;
}) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-pressed={active}
      className={cn(
        'flex min-h-11 min-w-0 items-center justify-center gap-1.5 rounded-lg px-1.5 py-2 text-xs font-bold transition sm:px-2',
        active ? 'bg-primary text-white shadow-sm dark:bg-primary-700' : 'text-muted hover:text-navy',
      )}
    >
      <span className="shrink-0">{icon}</span>
      <span className="truncate">{label}</span>
    </button>
  );
}
