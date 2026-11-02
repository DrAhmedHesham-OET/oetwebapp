'use client';

import { useEffect, useState } from 'react';
import { useRouter } from 'next/navigation';
import { AlertCircle, ArrowRight, Check, Loader2, ShoppingBag } from 'lucide-react';
import { quoteAddonEligibility } from '@/lib/api';
import type { AddonQuoteResponse, AddonEligibleParent } from '@/lib/types/admin';
import { Button } from '@/components/ui/button';
import { Modal } from '@/components/ui/modal';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';

type Status = 'idle' | 'loading' | 'eligible' | 'ineligible' | 'error';

export interface AddonPurchaseModalProps {
  open: boolean;
  addOnCode: string | null;
  addOnLabel?: string | null;
  addOnPriceGbp?: number | null;
  onClose: () => void;
  /** Optional override for the checkout entry point. Defaults to the quote-backed order review. */
  checkoutPath?: string;
}

/**
 * Add-on purchase modal — calls `/v1/billing/quote/addon` to resolve eligibility,
 * then either redirects to the cheapest upsell plan (ineligible), pushes straight
 * to checkout (single eligible parent), or asks the buyer to pick a parent
 * (multiple eligible parents).
 */
export function AddonPurchaseModal({
  open,
  addOnCode,
  addOnLabel,
  addOnPriceGbp,
  onClose,
  checkoutPath = '/checkout/review',
}: AddonPurchaseModalProps) {
  const isTutorBook = addOnCode === 'tutor-book-addon';
  const router = useRouter();
  const [status, setStatus] = useState<Status>('idle');
  const [quote, setQuote] = useState<AddonQuoteResponse | null>(null);
  const [selectedParent, setSelectedParent] = useState<string | null>(null);
  const [errorMessage, setErrorMessage] = useState<string | null>(null);

  useEffect(() => {
    if (!open || !addOnCode) return;
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setStatus('loading');
    setQuote(null);
    setSelectedParent(null);
    setErrorMessage(null);
    void (async () => {
      try {
        const response = await quoteAddonEligibility(addOnCode);
        setQuote(response);
        if (!response.eligible) {
          setStatus('ineligible');
        } else {
          // One qualifying enrolment is enough. With several, the longest-lived one (listed first) is preselected so the
          // buyer is never blocked from continuing; they can still pick another.
          setSelectedParent(response.eligibleParents[0]?.subscriptionId ?? null);
          setStatus('eligible');
        }
      } catch (err) {
        const message = err instanceof Error ? err.message : 'Unable to verify eligibility.';
        setErrorMessage(message);
        setStatus('error');
      }
    })();
  }, [open, addOnCode]);

  return (
    <Modal
      open={open}
      onClose={onClose}
      title={addOnLabel ?? addOnCode ?? 'Add-on purchase'}
      size="md"
    >
      <div>
        {typeof addOnPriceGbp === 'number' && (
          <p className="text-2xl font-bold text-navy">£{addOnPriceGbp.toFixed(0)}</p>
        )}

        <div className="mt-5 min-h-[160px]">
          {status === 'loading' && (
            <div className="flex items-center gap-3 text-sm text-muted">
              <Loader2 className="h-4 w-4 animate-spin" /> Checking eligibility…
            </div>
          )}

          {status === 'error' && (
            <div className="rounded-lg border border-danger/30 bg-danger/10 p-4 text-sm text-danger-strong">
              {errorMessage ?? 'Unable to verify eligibility.'}
            </div>
          )}

          {status === 'ineligible' && quote && isTutorBook && quote.reason === 'addon_already_owned' && (
            <div className="space-y-4">
              <div className="flex items-start gap-3 rounded-lg border border-success/30 bg-success/10 p-4 text-sm text-success-strong">
                <Check className="mt-0.5 h-4 w-4 flex-none" />
                <p className="font-medium text-navy">You already have The Tutor Book.</p>
              </div>
              <Button asChild variant="secondary" fullWidth className="font-bold">
                <a href="/learner/tutor-book">Open The Tutor Book</a>
              </Button>
            </div>
          )}

          {status === 'ineligible' && quote && isTutorBook && quote.reason !== 'addon_already_owned' && (
            <div className="space-y-4">
              <div className="rounded-lg border border-border bg-background-light p-4 text-sm text-navy">
                You&apos;ll pay the standard price (shown at checkout). The discounted add-on price applies
                automatically once you&apos;re enrolled on an eligible course.
              </div>
              <Button
                type="button"
                variant="secondary"
                fullWidth
                className="font-bold"
                onClick={() => {
                  const query = new URLSearchParams({
                    productType: 'plan_purchase',
                    priceId: 'tutor-book',
                    quantity: '1',
                  });
                  router.push(`${checkoutPath}?${query.toString()}`);
                  onClose();
                }}
              >
                <ShoppingBag className="h-4 w-4" aria-hidden="true" /> Continue to checkout
              </Button>
            </div>
          )}

          {status === 'ineligible' && quote && !isTutorBook && (
            <div className="space-y-4">
              <div className="flex items-start gap-3 rounded-lg border border-warning/30 bg-warning/10 p-4 text-sm text-warning-strong">
                <AlertCircle className="mt-0.5 h-4 w-4 flex-none" />
                <div>
                  <p className="font-medium text-navy">
                    {quote.reason === 'addon_already_owned'
                      ? 'You already have this on your account.'
                      : 'This add-on needs a qualifying course.'}
                  </p>
                  <p className="mt-1 text-xs text-muted">
                    {quote.reason === 'addon_already_owned'
                      ? 'It is already active, so nothing needs to be bought. Nothing was charged.'
                      : quote.addonKind === 'speaking_sessions'
                        ? 'Private Speaking sessions can be added to an Ultimate, Full, Full Crash, Double Special or Mega Special course. They are not available with a Writing Crash course.'
                        : 'It can be added on top of an Ultimate, Full, Full Crash, Double Special, Mega Special or Writing Crash course. Your current enrolment does not include one that is active.'}
                  </p>
                </div>
              </div>
              {quote.redirectSku && (
                <button
                  type="button"
                  onClick={() => {
                    router.push(`/marketplace/packages/${encodeURIComponent(quote.redirectSku!)}`);
                    onClose();
                  }}
                  className="inline-flex w-full items-center justify-center gap-2 rounded-lg bg-gold px-4 py-2.5 text-sm font-bold text-oet-navy transition-colors hover:bg-gold-dark"
                >
                  View the eligible course <ArrowRight className="h-4 w-4" />
                </button>
              )}
            </div>
          )}

          {status === 'eligible' && quote && (
            <div className="space-y-4">
              {quote.eligibleParents.length > 1 ? (
                <>
                  <p className="text-sm text-muted">
                    Which enrolment should this add-on apply to?
                  </p>
                  <ul className="space-y-2">
                    {quote.eligibleParents.map((parent) => (
                      <ParentRow
                        key={parent.subscriptionId}
                        parent={parent}
                        selected={selectedParent === parent.subscriptionId}
                        onSelect={() => setSelectedParent(parent.subscriptionId)}
                      />
                    ))}
                  </ul>
                </>
              ) : quote.eligibleParents.length === 1 ? (
                <div className="rounded-lg border border-success/30 bg-success/10 p-4 text-sm">
                  <div className="flex items-center gap-2 font-medium text-success-strong">
                    <Check className="h-4 w-4" /> {isTutorBook ? 'Eligible through:' : 'Will apply to:'}
                  </div>
                  <div className="mt-1 text-sm text-navy">
                    {quote.eligibleParents[0].planName}
                  </div>
                </div>
              ) : (
                <p className="text-sm text-muted">No parent selector available.</p>
              )}

              {isTutorBook && (
                <div className="rounded-lg border border-gold/40 bg-gold/10 p-3 text-xs text-navy">
                  Pay normally online, then contact us on WhatsApp to receive your personalised Tutor Book.
                  This purchase does not unlock Tutor Book, Recalls, courses, or subtests on the platform.
                </div>
              )}

              <Button
                type="button"
                variant="secondary"
                fullWidth
                className="font-bold"
                disabled={!selectedParent}
                onClick={() => {
                  const query = new URLSearchParams({
                    productType: 'addon_purchase',
                    priceId: addOnCode ?? '',
                    parentSubscriptionId: selectedParent ?? '',
                    quantity: '1',
                  });
                  router.push(`${checkoutPath}?${query.toString()}`);
                  onClose();
                }}
              >
                <ShoppingBag className="h-4 w-4" aria-hidden="true" /> Continue to checkout
              </Button>
            </div>
          )}
        </div>
      </div>
    </Modal>
  );
}

function ParentRow({
  parent,
  selected,
  onSelect,
}: {
  parent: AddonEligibleParent;
  selected: boolean;
  onSelect: () => void;
}) {
  // Access dates are shown in the candidate's own time zone.
  const { format: formatInZone } = useLearnerTimeZone();
  return (
    <li>
      <button
        type="button"
        onClick={onSelect}
        className={`flex w-full items-center justify-between gap-3 rounded-lg border px-3 py-2.5 text-left text-sm transition-colors ${
          selected
            ? 'border-gold bg-gold/10 text-navy'
            : 'border-border bg-surface text-navy hover:border-border-hover'
        }`}
      >
        <div>
          <div className="font-medium">{parent.planName}</div>
          {parent.expiresAt && (
            <div className="text-xs text-muted">
              Access until {formatInZone(parent.expiresAt, 'date')}
            </div>
          )}
        </div>
        {selected && <Check className="h-4 w-4 flex-none text-gold-fg" />}
      </button>
    </li>
  );
}
