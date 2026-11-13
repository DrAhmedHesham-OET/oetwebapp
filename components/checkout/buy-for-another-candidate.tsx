'use client';

import { useState } from 'react';
import { Users } from 'lucide-react';

import { Button } from '@/components/ui/button';
import type { BillingBeneficiary } from '@/lib/api/billing-core';

const EMAIL_SHAPE = /^[^@\s]+@[^@\s]+\.[^@\s]+$/;

/**
 * "This order is for another candidate" (owner brief 13 Nov 2026: a buyer may be purchasing for a friend).
 * The order is accepted and paid like any other, but nothing is added to the buyer's account: it is held and an admin
 * assigns it to the person named here. The details are saved on the priced order, so nothing here can redirect an
 * entitlement by itself.
 */
export function BuyForAnotherCandidate({
  applied,
  busy,
  onApply,
}: {
  applied: BillingBeneficiary | null;
  busy: boolean;
  onApply: (beneficiary: BillingBeneficiary | null) => void;
}) {
  const [open, setOpen] = useState(applied !== null);
  const [name, setName] = useState(applied?.name ?? '');
  const [email, setEmail] = useState(applied?.email ?? '');
  const [note, setNote] = useState(applied?.note ?? '');
  const [problem, setProblem] = useState<string | null>(null);

  const save = () => {
    const trimmedName = name.trim();
    const trimmedEmail = email.trim();
    if (trimmedName.length < 2 || !EMAIL_SHAPE.test(trimmedEmail)) {
      setProblem("Enter the candidate's full name and a valid e-mail address.");
      return;
    }
    setProblem(null);
    onApply({ name: trimmedName, email: trimmedEmail, note: note.trim() || null });
  };

  const field = 'mt-1 w-full rounded-lg border border-border bg-surface px-3 py-2 text-sm text-navy';

  return (
    <div className="rounded-2xl border border-border bg-surface p-4 shadow-sm sm:p-6" data-testid="buy-for-another-candidate">
      <label className="flex cursor-pointer items-start gap-3 text-sm font-semibold text-navy">
        <input
          type="checkbox"
          className="mt-1 h-4 w-4"
          checked={open}
          disabled={busy}
          onChange={(event) => {
            setOpen(event.target.checked);
            if (!event.target.checked && applied) onApply(null);
          }}
        />
        <span className="flex items-center gap-2">
          <Users className="h-4 w-4 text-primary" aria-hidden="true" /> This order is for another candidate
        </span>
      </label>

      {open ? (
        <div className="mt-4 space-y-3">
          <p className="text-sm text-muted">
            Buy anything you like for a friend. Nothing is added to your account: we hold the order and assign it to the
            candidate you name here, then confirm by e-mail.
          </p>
          <div className="grid gap-3 sm:grid-cols-2">
            <label className="text-xs font-medium text-navy">
              Candidate&apos;s full name
              <input className={field} value={name} maxLength={120} onChange={(event) => setName(event.target.value)} autoComplete="off" />
            </label>
            <label className="text-xs font-medium text-navy">
              Candidate&apos;s e-mail address
              <input className={field} type="email" value={email} maxLength={200} onChange={(event) => setEmail(event.target.value)} autoComplete="off" />
            </label>
          </div>
          <label className="block text-xs font-medium text-navy">
            Message for us (optional)
            <textarea className={field} rows={2} maxLength={500} value={note} onChange={(event) => setNote(event.target.value)} />
          </label>
          {problem ? <p role="alert" className="text-sm text-danger-strong">{problem}</p> : null}
          <Button type="button" size="sm" onClick={save} loading={busy}>
            {applied ? 'Update candidate details' : 'Save candidate details'}
          </Button>
          {applied ? (
            <p className="text-sm text-success-strong">
              This order will be held for {applied.name} ({applied.email}). Nothing is added to your account.
            </p>
          ) : null}
        </div>
      ) : null}
    </div>
  );
}
