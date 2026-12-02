'use client';

import { Suspense, useCallback, useEffect, useMemo, useRef, useState, type ElementType } from 'react';
import Link from 'next/link';
import { useSearchParams } from 'next/navigation';
import { CheckCircle2, CreditCard, Eye, Info, Landmark, Mail, QrCode, Receipt, Send, WalletCards } from 'lucide-react';
import { LearnerPageHero, LearnerSurfaceSectionHeader } from '@/components/domain';
import { Button } from '@/components/ui/button';
import { Card } from '@/components/ui/card';
import { EmptyState } from '@/components/ui/empty-error';
import { Input, Select } from '@/components/ui/form-controls';
import { InlineAlert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Modal } from '@/components/ui/modal';
import { MotionSection } from '@/components/ui/motion-primitives';
import { Skeleton } from '@/components/ui/skeleton';
import { useAuth } from '@/contexts/auth-context';
import { ManualPaymentOrderSummary } from '@/components/billing/manual-payment-order-summary';
import { ProofShareActions } from '@/components/billing/proof-share-actions';
import { ProofUploader, type UploadedProof } from '@/components/billing/proof-uploader';
import { ContactSupportWhatsAppButton } from '@/components/billing/send-proof-whatsapp-button';
import {
  ManualPaymentPayableLine,
  ManualPaymentStatusNotice,
  ManualPaymentWarning,
  useManualPaymentInitiate,
} from '@/components/checkout/manual-payment-warning';
import {
  ApiError,
  fetchManualPaymentOrder,
  fetchPaymentMethodQrBlob,
  getOwnManualPaymentProofBlob,
  listOwnManualPayments,
  listPublicPaymentMethods,
  submitManualPayment,
  type ManualPaymentDto,
  type ManualPaymentOrderDto,
  type PaymentMethodConfigDto,
} from '@/lib/api';
import { formatMoney } from '@/lib/money';
import { trackAdsEvent } from '@/lib/marketing/tags';
import { adsThankYouHref, isAdsQuote } from '@/lib/ads-funnel/state';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';

const SUPPORT_EMAIL = 'support@oetwithdrhesham.co.uk';

/** Lucide icon names → components for the admin-configurable `iconName` field. */
const ICON_MAP: Record<string, ElementType> = {
  QrCode,
  WalletCards,
  Landmark,
  CreditCard,
  Receipt,
  Mail,
  Info,
};

function resolveIcon(name: string | null | undefined): ElementType {
  return (name && ICON_MAP[name]) || WalletCards;
}

const CATEGORY_TITLES: Record<string, string> = {
  inside_egypt: 'Payment inside Egypt',
  international: 'International and UK payment',
};

const CATEGORY_ORDER = ['inside_egypt', 'international'];

function categoryRank(category: string): number {
  const index = CATEGORY_ORDER.indexOf(category);
  return index === -1 ? CATEGORY_ORDER.length : index;
}

/** Learner-readable text for the codes the submit endpoint returns. Anything else uses the server's own message. */
const SUBMIT_ERRORS: Record<string, string> = {
  manual_payment_method_required: 'Please choose the payment method you used.',
  manual_payment_method_unavailable: 'That payment method is not available any more. Please choose another one from the list.',
  manual_payment_proof_required: 'Please upload your transfer screenshot or receipt before submitting.',
  manual_payment_proof_not_found: 'We could not find your uploaded receipt. Please upload it again.',
  manual_payment_proof_invalid_type: 'Please upload an image (JPG, PNG, GIF, WEBP) or a PDF.',
  manual_payment_proof_too_large: 'That file is too large. The limit is 10 MB — please choose a smaller screenshot.',
  manual_payment_amount_mismatch: 'The amount no longer matches your order. Go back to checkout and start the bank transfer again so the amount is filled in for you.',
  manual_payment_order_not_found: 'We could not find that order on your account. Open the package from checkout again.',
  manual_payment_order_closed: 'This order has already been paid or closed. Check Billing for its latest status.',
  manual_payment_in_review: 'Your payment is already being reviewed. We will contact you if we need anything else.',
  payment_already_received: 'We have already received your payment for this package. No further payment is needed - please do not pay again.',
  payment_receipt_already_submitted: 'We have already received your payment receipt for this package and it is being verified. No further payment is required - please do not pay again.',
};

/** Codes that mean "the money is already covered": the order is read again so the page shows its live status. */
const COVERED_CODES = new Set(['manual_payment_in_review', 'manual_payment_order_closed', 'payment_already_received', 'payment_receipt_already_submitted']);

/** Codes after which the uploaded file can no longer be used: the learner must upload again. */
const RESET_PROOF_CODES = new Set([
  'manual_payment_proof_required',
  'manual_payment_proof_not_found',
  'manual_payment_proof_invalid_type',
  'manual_payment_proof_too_large',
]);

function describeSubmitError(err: unknown): { code: string | null; message: string } {
  if (err instanceof ApiError) {
    return { code: err.code, message: SUBMIT_ERRORS[err.code] ?? err.userMessage ?? 'Submission failed. Nothing was sent.' };
  }
  const message = err instanceof Error && err.message ? err.message : 'Submission failed. Nothing was sent.';
  return { code: null, message };
}

function statusVariant(status: string) {
  if (status === 'approved' || status === 'paid') return 'success' as const;
  if (status === 'rejected') return 'danger' as const;
  if (status === 'needs_review') return 'warning' as const;
  return 'default' as const;
}

function statusLabel(status: string): string {
  switch (status) {
    case 'pending': return 'Pending verification';
    case 'needs_review': return 'Under review';
    case 'approved':
    case 'paid': return 'Approved';
    case 'rejected': return 'Rejected';
    case 'cancelled': return 'Replaced';
    default: return status.replaceAll('_', ' ');
  }
}

/** A stored row's order, or a single-line order rebuilt from the row when it carries no snapshot (older submissions). */
function orderFromRow(row: ManualPaymentDto): ManualPaymentOrderDto {
  if (row.order && row.order.items.length > 0) return row.order;
  return {
    orderId: row.orderId ?? row.quoteId ?? '',
    currency: row.currency,
    items: [{
      kind: 'plan',
      code: row.courseId ?? '',
      name: row.courseName || 'Course not set',
      quantity: 1,
      listAmount: row.amountAmount,
      discountAmount: 0,
      payableAmount: row.amountAmount,
    }],
    subtotalAmount: row.amountAmount,
    discountAmount: 0,
    totalAmount: row.amountAmount,
    couponCode: null,
  };
}

/** Deep-link that reopens the proof form for the same order and method, so a learner whose proof was rejected can fix it in one tap. */
function buildResubmitHref(row: ManualPaymentDto): string {
  const params = new URLSearchParams();
  // The saved checkout order is the only source of items and money. An older row with no quote id has none to reopen:
  // the learner lands on the "start from checkout" card.
  if (row.quoteId) params.set('quoteId', row.quoteId);
  if (row.method) params.set('method', row.method);
  const query = params.toString();
  return query ? `/billing/manual-payment?${query}` : '/billing/manual-payment';
}

function ManualPaymentContent() {
  const searchParams = useSearchParams();
  const { user } = useAuth();
  const { formatLocale } = useLearnerTimeZone();

  // Order context comes from the checkout deep-link: the server prices the order from the quote id, and
  // there is no amount/course fallback from the link.
  const quoteId = searchParams.get('quoteId');
  // The method the checkout panel was showing. It is only a SUGGESTION (a one-tap button): the learner must choose
  // the method they really paid with, so a transfer is never filed against a bank they did not use.
  const methodParam = searchParams.get('method');
  // The locked checkout order is the only source of items and money, so a proof needs a quote id.
  const hasOrderContext = Boolean(quoteId);

  const registeredEmail = user?.email ?? '';
  const fullName = user?.displayName?.trim() || registeredEmail;

  // ── Order ───────────────────────────────────────────────────────
  const [order, setOrder] = useState<ManualPaymentOrderDto | null>(null);
  const [orderState, setOrderState] = useState<'idle' | 'loading' | 'ready' | 'failed'>(quoteId ? 'loading' : 'idle');
  const [orderError, setOrderError] = useState<string | null>(null);
  const [orderReloadKey, setOrderReloadKey] = useState(0);

  useEffect(() => {
    if (!quoteId) return;
    let cancelled = false;
    setOrderState('loading');
    setOrderError(null);
    fetchManualPaymentOrder(quoteId)
      .then((value) => {
        if (cancelled) return;
        setOrder(value);
        setOrderState('ready');
      })
      .catch((err: unknown) => {
        if (cancelled) return;
        setOrder(null);
        setOrderState('failed');
        setOrderError(
          err instanceof ApiError && err.status === 404
            ? 'We could not find this order on your account. Open the package from checkout again.'
            : (err instanceof ApiError ? err.userMessage : null) ?? 'We could not load your order. Please try again.',
        );
      });
    return () => {
      cancelled = true;
    };
  }, [quoteId, orderReloadKey]);

  const effectiveOrder = order;

  // ── Payment methods (admin-configured, active only; nothing is invented when the list cannot load) ──
  const [paymentMethods, setPaymentMethods] = useState<PaymentMethodConfigDto[] | null>(null);
  const [methodsError, setMethodsError] = useState<string | null>(null);
  const [methodsReloadKey, setMethodsReloadKey] = useState(0);
  const [methodKey, setMethodKey] = useState('');

  useEffect(() => {
    let cancelled = false;
    setMethodsError(null);
    listPublicPaymentMethods()
      .then((rows) => {
        if (cancelled) return;
        const active = (Array.isArray(rows) ? rows : []).filter((method) => method.isActive !== false);
        active.sort((a, b) => categoryRank(a.category) - categoryRank(b.category) || a.displayOrder - b.displayOrder);
        setPaymentMethods(active);
      })
      .catch(() => {
        if (cancelled) return;
        setPaymentMethods(null);
        setMethodsError('We could not load the payment methods. Please try again.');
      });
    return () => {
      cancelled = true;
    };
  }, [methodsReloadKey]);

  // Ads orders are paid in their own currency only (owner, 2 Dec 2026): Egypt's methods for EGP orders, the UK transfer for
  // GBP orders. The server refuses any other method before a receipt can be uploaded.
  const shownMethods = useMemo(() => {
    if (!paymentMethods || !effectiveOrder || !isAdsQuote(quoteId)) return paymentMethods;
    const orderCurrency = effectiveOrder.currency.toUpperCase();
    return paymentMethods.filter((method) => (method.category === 'inside_egypt' ? 'EGP' : 'GBP') === orderCurrency);
  }, [effectiveOrder, paymentMethods, quoteId]);

  // The checkout panel the learner was looking at may name a method: offer it as a one-tap suggestion, only when it is
  // an enabled one. Nothing is selected until the learner chooses.
  const suggestedMethod = useMemo(
    () => (methodParam ? shownMethods?.find((method) => method.key === methodParam) ?? null : null),
    [shownMethods, methodParam],
  );

  const selectedMethod = useMemo(
    () => shownMethods?.find((method) => method.key === methodKey) ?? null,
    [shownMethods, methodKey],
  );

  // QR image of the selected method (admin-uploaded; the endpoint needs auth so it becomes an object URL).
  const [qrUrl, setQrUrl] = useState<string | null>(null);
  const uploadedQrKey = selectedMethod?.showQr && selectedMethod.hasQrImage ? selectedMethod.key : null;
  useEffect(() => {
    setQrUrl(null);
    if (!uploadedQrKey) return;
    let cancelled = false;
    let created: string | null = null;
    fetchPaymentMethodQrBlob(uploadedQrKey)
      .then((blob) => {
        if (cancelled) return;
        created = URL.createObjectURL(blob);
        setQrUrl(created);
      })
      .catch(() => {
        /* the method details stay readable without the image */
      });
    return () => {
      cancelled = true;
      if (created) URL.revokeObjectURL(created);
    };
  }, [uploadedQrKey]);

  // The method on screen (chosen, else the one the checkout link named): tell the server, and show the exact payable
  // amount when that method takes another currency. Nothing is converted here; only a server-returned amount is shown.
  const initiateMethod = selectedMethod ?? suggestedMethod;
  const { payable } = useManualPaymentInitiate(quoteId, initiateMethod?.key ?? null);

  const qrSrc = selectedMethod?.showQr
    ? selectedMethod.hasQrImage ? qrUrl : selectedMethod.key === 'instapay_qr_link' ? '/payment/instapay-qr.jpg' : null
    : null;

  // ── Proof, optional details, submission ─────────────────────────
  const [proof, setProof] = useState<UploadedProof | null>(null);
  const [uploadBusy, setUploadBusy] = useState(false);
  const [uploaderKey, setUploaderKey] = useState(0);
  const [reference, setReference] = useState('');
  const [candidateWhatsApp, setCandidateWhatsApp] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const submitLockRef = useRef(false);
  const [error, setError] = useState<string | null>(null);
  const [submitted, setSubmitted] = useState<ManualPaymentDto | null>(null);
  const confirmationRef = useRef<HTMLDivElement>(null);

  // An old e-mail link (or a refreshed checkout) must show the live state of the money, never a form to pay or upload again
  // (owner brief 1 Dec 2026). A receipt waiting on THIS order may still be replaced by a better file, on request.
  const [showReplaceForm, setShowReplaceForm] = useState(false);
  const paymentState = effectiveOrder?.paymentState ?? 'open';
  const showStatusNotice = !submitted && !showReplaceForm && paymentState !== 'open';
  const receiptWaitsOnThisOrder = paymentState === 'receipt_pending'
    && !!effectiveOrder && effectiveOrder.coveringOrderId === effectiveOrder.orderId;

  const [history, setHistory] = useState<ManualPaymentDto[] | null>(null);
  const [historyError, setHistoryError] = useState<string | null>(null);

  const loadHistory = useCallback(async () => {
    try {
      setHistory(await listOwnManualPayments());
      setHistoryError(null);
    } catch (err: unknown) {
      setHistoryError((err instanceof ApiError ? err.userMessage : null) ?? 'Failed to load payment history.');
    }
  }, []);

  useEffect(() => {
    void loadHistory();
  }, [loadHistory]);

  useEffect(() => {
    if (submitted) confirmationRef.current?.focus();
  }, [submitted]);

  const missing: string[] = [];
  if (!selectedMethod) missing.push('choose how you paid');
  if (uploadBusy) missing.push('wait for the upload to finish');
  else if (!proof) missing.push('upload your transfer screenshot or receipt');
  if (!effectiveOrder) missing.push('wait for your order to load');
  if (!registeredEmail) missing.push('wait for your account details to load');
  const canSubmit = missing.length === 0 && !submitting;

  async function handleSubmit() {
    if (submitLockRef.current) return;
    setError(null);
    if (!registeredEmail) {
      setError('We could not read your account email. Please refresh and try again.');
      return;
    }
    if (!selectedMethod) {
      setError(SUBMIT_ERRORS.manual_payment_method_required!);
      return;
    }
    if (!proof) {
      setError(SUBMIT_ERRORS.manual_payment_proof_required!);
      return;
    }
    if (!effectiveOrder) {
      setError('We could not read your order. Please open the package from checkout again.');
      return;
    }

    submitLockRef.current = true;
    setSubmitting(true);
    try {
      const row = await submitManualPayment({
        quoteId: quoteId ?? null,
        amountAmount: effectiveOrder.totalAmount,
        currency: effectiveOrder.currency,
        method: selectedMethod.key,
        reference: reference.trim() || undefined,
        candidateFullName: fullName,
        candidateEmail: registeredEmail,
        candidateWhatsApp: candidateWhatsApp.trim() || undefined,
        courseName: effectiveOrder.items.map((item) => item.name).join(' + '),
        courseId: null,
        // Follows the chosen method, never a hardcoded region: the admin dashboard filters on it.
        paymentCategory: selectedMethod.category,
        proofId: proof.proofId,
      });
      // Only a returned submission counts. Nothing above this line can mark the order submitted.
      setSubmitted(row);
      // Evidence submitted, never a Purchase (ads funnel spec page 15): no name, email or file in the event.
      trackAdsEvent('receipt_uploaded', { orderId: quoteId ?? undefined });
      void loadHistory();
    } catch (err: unknown) {
      const described = describeSubmitError(err);
      setError(described.message);
      if (described.code && RESET_PROOF_CODES.has(described.code)) {
        setProof(null);
        setUploaderKey((key) => key + 1);
      }
      if (described.code && COVERED_CODES.has(described.code)) {
        void loadHistory();
        // Read the order again: its live status replaces the form ("receipt received / do not pay again").
        setOrderReloadKey((key) => key + 1);
      }
    } finally {
      submitLockRef.current = false;
      setSubmitting(false);
    }
  }

  // ── Receipt viewer ──────────────────────────────────────────────
  const [receipt, setReceipt] = useState<{ id: string; state: 'loading' | 'ready' | 'failed'; url?: string; type?: string } | null>(null);
  const receiptUrlRef = useRef<string | null>(null);
  // Counts viewer requests: a receipt still downloading when the learner closes the viewer must not reopen it.
  const receiptRunRef = useRef(0);

  const closeReceipt = useCallback(() => {
    receiptRunRef.current += 1;
    if (receiptUrlRef.current) {
      URL.revokeObjectURL(receiptUrlRef.current);
      receiptUrlRef.current = null;
    }
    setReceipt(null);
  }, []);

  useEffect(() => () => {
    receiptRunRef.current += 1;
    if (receiptUrlRef.current) URL.revokeObjectURL(receiptUrlRef.current);
  }, []);

  async function openReceipt(id: string) {
    const run = ++receiptRunRef.current;
    if (receiptUrlRef.current) {
      URL.revokeObjectURL(receiptUrlRef.current);
      receiptUrlRef.current = null;
    }
    setReceipt({ id, state: 'loading' });
    try {
      const blob = await getOwnManualPaymentProofBlob(id);
      if (receiptRunRef.current !== run) return;
      const url = URL.createObjectURL(blob);
      receiptUrlRef.current = url;
      setReceipt({ id, state: 'ready', url, type: blob.type });
    } catch {
      if (receiptRunRef.current !== run) return;
      setReceipt({ id, state: 'failed' });
    }
  }

  const methodOptions = (shownMethods ?? []).map((method) => ({
    value: method.key,
    label: method.label,
    group: CATEGORY_TITLES[method.category] ?? 'Other payment methods',
  }));

  return (
    <>
      <LearnerPageHero
        icon={Receipt}
        eyebrow="OET with Dr. Ahmed Hesham"
        title="Submit your payment proof"
        description="Pay by bank transfer, InstaPay or Vodafone Cash, then upload your transfer screenshot. We check that the funds arrived before anything is activated."
      />

      {hasOrderContext ? (
        <MotionSection className="grid grid-cols-1 items-start gap-4 lg:grid-cols-[minmax(0,1.1fr)_minmax(0,0.9fr)]">
          {/* Order: first on a phone so the learner sees what they are paying for. */}
          <Card className="lg:order-2">
            <h2 className="text-base font-semibold text-navy">Your order</h2>
            {orderState === 'loading' ? (
              <div className="mt-3 space-y-2" aria-busy="true">
                <Skeleton className="h-5 w-3/4" />
                <Skeleton className="h-5 w-1/2" />
                <Skeleton className="h-8 w-full" />
              </div>
            ) : null}
            {orderState === 'failed' ? (
              <InlineAlert
                variant="error"
                className="mt-3"
                action={(
                  <Button size="sm" variant="outline" onClick={() => setOrderReloadKey((key) => key + 1)}>
                    Try again
                  </Button>
                )}
              >
                {orderError}
              </InlineAlert>
            ) : null}
            {effectiveOrder ? <ManualPaymentOrderSummary order={effectiveOrder} className="mt-3" /> : null}
          </Card>

          {submitted ? (
            <Card className="lg:order-1">
              <div ref={confirmationRef} tabIndex={-1} className="outline-none" role="status" aria-live="polite">
                <div className="flex items-start gap-3">
                  <CheckCircle2 className="mt-0.5 h-6 w-6 shrink-0 text-success-strong" aria-hidden="true" />
                  <div className="min-w-0">
                    <h2 className="text-base font-semibold text-navy">Receipt received - payment verification is pending</h2>
                    <Badge variant="default" className="mt-1">Pending verification</Badge>
                  </div>
                </div>
                <p className="mt-3 text-sm text-navy">
                  We verify that the funds reached us before anything is activated. When a team member confirms
                  your transfer, every item in this order is activated together.
                </p>
                <p className="mt-2 text-sm font-semibold text-navy">
                  No further payment is required. Please do not pay again.
                </p>
                <ManualPaymentOrderSummary order={orderFromRow(submitted)} className="mt-4" />
                <dl className="mt-3 space-y-1 text-sm">
                  <div className="flex flex-wrap gap-x-2">
                    <dt className="text-muted">Payment method:</dt>
                    <dd className="min-w-0 break-words font-medium text-navy">{submitted.methodLabel ?? selectedMethod?.label ?? submitted.method}</dd>
                  </div>
                  {submitted.receivingAccount ? (
                    <div className="flex flex-wrap gap-x-2">
                      <dt className="text-muted">Receiving account:</dt>
                      <dd className="min-w-0 break-words text-navy">{submitted.receivingAccount}</dd>
                    </div>
                  ) : null}
                  {submitted.reference ? (
                    <div className="flex flex-wrap gap-x-2">
                      <dt className="text-muted">Your reference:</dt>
                      <dd className="min-w-0 break-words text-navy">{submitted.reference}</dd>
                    </div>
                  ) : null}
                </dl>
              </div>

              {submitted.shareMessage || submitted.whatsAppUrl ? (
                <div className="mt-4 border-t border-border pt-4">
                  <p className="text-sm text-muted">
                    Optional: also send our team this message on WhatsApp. Your receipt is already saved on the
                    platform, so there is nothing to attach.
                  </p>
                  <ProofShareActions className="mt-3" shareMessage={submitted.shareMessage} whatsAppUrl={submitted.whatsAppUrl} />
                </div>
              ) : null}

              <div className="mt-4 flex flex-col gap-2 sm:flex-row">
                {isAdsQuote(quoteId) ? (
                  <Button asChild>
                    <Link href={adsThankYouHref(quoteId)}>Continue - complete my registration</Link>
                  </Button>
                ) : null}
                <Button asChild variant="outline">
                  <Link href="/billing">Go to Billing</Link>
                </Button>
              </div>
            </Card>
          ) : showStatusNotice && (paymentState === 'receipt_pending' || paymentState === 'paid') ? (
            <div className="lg:order-1">
              <ManualPaymentStatusNotice
                state={paymentState}
                coveringOrderId={effectiveOrder?.coveringOrderId}
                actions={receiptWaitsOnThisOrder || paymentState === 'paid' ? (
                  <div className="mt-3 flex flex-col gap-2 sm:flex-row">
                    <Button asChild size="sm" variant="outline">
                      <Link href="/billing">Go to Billing</Link>
                    </Button>
                    {receiptWaitsOnThisOrder ? (
                      <Button size="sm" variant="ghost" onClick={() => setShowReplaceForm(true)}>
                        Upload a different receipt
                      </Button>
                    ) : null}
                  </div>
                ) : undefined}
              />
            </div>
          ) : (
            <Card className="lg:order-1">
              <h2 className="text-base font-semibold text-navy">Submit payment proof</h2>
              <p className="mt-1 text-sm text-muted">
                All items in your order are activated together after our team verifies your payment.
              </p>
              <ManualPaymentWarning className="mt-4" />
              {error ? <InlineAlert variant="error" className="mt-4">{error}</InlineAlert> : null}

              <div className="mt-4 grid grid-cols-1 gap-5">
                <Input label="Your registered email" type="email" value={registeredEmail} readOnly />

                {/* Step 1 — method */}
                <section aria-labelledby="proof-step-method" className="space-y-3">
                  <h3 id="proof-step-method" className="text-sm font-semibold text-navy">1. How did you pay?</h3>
                  {methodsError ? (
                    <InlineAlert
                      variant="error"
                      action={(
                        <Button size="sm" variant="outline" onClick={() => setMethodsReloadKey((key) => key + 1)}>
                          Try again
                        </Button>
                      )}
                    >
                      {methodsError}
                    </InlineAlert>
                  ) : shownMethods === null ? (
                    <Skeleton className="h-11 w-full rounded-control" />
                  ) : shownMethods.length === 0 ? (
                    <InlineAlert variant="warning">
                      No payment methods are available for manual transfer right now. Please contact{' '}
                      <a href={`mailto:${SUPPORT_EMAIL}`} className="font-medium underline">{SUPPORT_EMAIL}</a>.
                    </InlineAlert>
                  ) : (
                    <Select
                      label="Payment method"
                      value={methodKey}
                      onChange={(event) => setMethodKey(event.target.value)}
                      options={methodOptions}
                      placeholder="Choose the method you paid with"
                      hint="Pick the bank, wallet or app you sent the money to."
                    />
                  )}
                  {suggestedMethod && methodKey !== suggestedMethod.key ? (
                    <p className="text-xs text-muted">
                      You were looking at {suggestedMethod.label}.{' '}
                      <button
                        type="button"
                        onClick={() => setMethodKey(suggestedMethod.key)}
                        className="min-h-11 font-semibold text-primary underline focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
                      >
                        Paid with this one
                      </button>
                    </p>
                  ) : null}
                  {initiateMethod ? (
                    <ManualPaymentPayableLine
                      payable={payable}
                      methodLabel={initiateMethod.label}
                      orderTotal={effectiveOrder ? { amount: effectiveOrder.totalAmount, currency: effectiveOrder.currency } : null}
                    />
                  ) : null}
                  {selectedMethod ? <MethodDetails method={selectedMethod} qrSrc={qrSrc} /> : null}
                </section>

                {/* Step 2 — receipt upload */}
                <section aria-labelledby="proof-step-upload" className="space-y-2">
                  <h3 id="proof-step-upload" className="text-sm font-semibold text-navy">2. Upload your payment receipt</h3>
                  <p className="text-xs text-muted">A screenshot, JPG, PNG or PDF (up to 10 MB).</p>
                  <ProofUploader
                    key={uploaderKey}
                    onChange={setProof}
                    onBusyChange={setUploadBusy}
                    disabled={submitting}
                  />
                </section>

                {/* Step 3 — optional details */}
                <section aria-labelledby="proof-step-details" className="space-y-3">
                  <h3 id="proof-step-details" className="text-sm font-semibold text-navy">3. Optional details</h3>
                  <Input
                    label="Transfer reference or sender details (optional)"
                    value={reference}
                    onChange={(event) => setReference(event.target.value)}
                    maxLength={128}
                    placeholder="The reference / ID from your transfer, or the sender name"
                  />
                  <Input
                    label="Your WhatsApp number (optional)"
                    type="tel"
                    value={candidateWhatsApp}
                    onChange={(event) => setCandidateWhatsApp(event.target.value)}
                    placeholder="+20 10 1234 5678"
                    hint="Include the country code if you would like our team to reach you about this payment."
                  />
                </section>
              </div>

              {/* Step 4 — submit */}
              <div className="mt-5">
                <Button
                  fullWidth
                  size="lg"
                  onClick={() => void handleSubmit()}
                  disabled={!canSubmit}
                  loading={submitting}
                  aria-describedby="proof-submit-help"
                >
                  <Send className="h-4 w-4" aria-hidden="true" />
                  {submitting ? 'Submitting…' : 'I have submitted my payment'}
                </Button>
                <p id="proof-submit-help" className="mt-2 text-xs text-muted" aria-live="polite">
                  {missing.length > 0
                    ? `To continue: ${missing.join(', ')}.`
                    : 'Your payment stays Pending verification until our team confirms the funds. Nothing is activated from a screenshot alone.'}
                </p>
                <ManualPaymentWarning variant="short" />
              </div>

              <p className="mt-4 flex flex-wrap items-center gap-x-2 gap-y-1 text-xs text-muted">
                <Mail className="h-3.5 w-3.5" aria-hidden="true" />
                Need help? Contact{' '}
                <a href={`mailto:${SUPPORT_EMAIL}`} className="font-medium text-primary hover:underline">
                  {SUPPORT_EMAIL}
                </a>
              </p>
            </Card>
          )}
        </MotionSection>
      ) : (
        <MotionSection>
          <Card padding="lg" className="text-center">
            <h2 className="text-base font-semibold text-navy">Pick a package first</h2>
            <p className="mt-2 text-sm text-muted">
              Choose a plan from Subscriptions &amp; Packages, then pick a bank transfer, InstaPay or Vodafone Cash
              at checkout to submit your proof here. That way every item and the exact total are filled in for you.
            </p>
            <Button asChild className="mt-4">
              <Link href="/subscriptions">Browse Subscriptions &amp; Packages</Link>
            </Button>
            <div className="mt-3 flex justify-center">
              <ContactSupportWhatsAppButton label="Message us on WhatsApp" />
            </div>
          </Card>
        </MotionSection>
      )}

      <MotionSection delayIndex={1} className="space-y-4">
        <LearnerSurfaceSectionHeader title="Your submissions" />
        {historyError ? <InlineAlert variant="error">{historyError}</InlineAlert> : null}
        {history === null ? (
          historyError ? null : <Skeleton className="h-24 w-full rounded-2xl" />
        ) : history.length === 0 ? (
          <EmptyState icon={<Receipt className="h-8 w-8" />} title="No submissions yet." />
        ) : (
          <Card padding="none" className="overflow-hidden">
            <ul className="divide-y divide-border">
              {history.map((row) => (
                <SubmissionRow
                  key={row.id}
                  row={row}
                  formatTime={(value) => formatLocale(value, 'dateTime')}
                  onViewReceipt={() => void openReceipt(row.id)}
                />
              ))}
            </ul>
          </Card>
        )}
      </MotionSection>

      <Modal open={receipt !== null} onClose={closeReceipt} title="Your uploaded receipt" size="lg">
        {receipt?.state === 'loading' ? <Skeleton className="h-64 w-full rounded-xl" /> : null}
        {receipt?.state === 'failed' ? (
          <InlineAlert variant="error">We could not open this receipt. Please try again.</InlineAlert>
        ) : null}
        {receipt?.state === 'ready' && receipt.url ? (
          receipt.type === 'application/pdf' ? (
            <iframe title="Uploaded receipt" src={receipt.url} className="h-[70vh] w-full rounded-xl border border-border bg-white" />
          ) : (
            // eslint-disable-next-line @next/next/no-img-element
            <img src={receipt.url} alt="Your uploaded payment receipt" className="mx-auto max-h-[70vh] w-auto max-w-full rounded-xl border border-border object-contain" />
          )
        ) : null}
      </Modal>
    </>
  );
}

export default function ManualPaymentPage() {
  return (
    <Suspense fallback={null}>
      <ManualPaymentRoot />
    </Suspense>
  );
}

/**
 * "Fix and resubmit" on another row of the history is a link to this same page with another order in the query. Next keeps the
 * page mounted across that navigation, so the form is keyed on the order it is for: a different order restarts it and can never
 * inherit the previous order's price, chosen method, uploaded receipt or "submitted" confirmation.
 */
function ManualPaymentRoot() {
  const searchParams = useSearchParams();
  const orderIdentity = ['quoteId', 'method']
    .map((name) => searchParams.get(name) ?? '')
    .join('|');
  return <ManualPaymentContent key={orderIdentity} />;
}

/** The receiving account the learner paid (or will pay) into, exactly as configured by the admin. */
function MethodDetails({ method, qrSrc }: { method: PaymentMethodConfigDto; qrSrc: string | null }) {
  const Icon = resolveIcon(method.iconName);
  return (
    <div className="rounded-2xl border border-border bg-background-light p-4" aria-live="polite">
      <div className="flex items-start gap-3">
        <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-lavender text-primary">
          <Icon className="h-5 w-5" aria-hidden="true" />
        </span>
        <div className="min-w-0 flex-1">
          <div className="flex flex-wrap items-center gap-2">
            <p className="font-semibold text-navy">{method.label}</p>
            {method.note ? <Badge variant="warning">{method.note}</Badge> : null}
          </div>
          <p className="mt-1 break-words text-sm text-navy">{method.detail}</p>
          {method.meta ? <p className="break-words text-xs text-muted">{method.meta}</p> : null}
          {method.instructions ? <p className="mt-2 break-words text-xs text-muted">{method.instructions}</p> : null}
          {method.referenceRule ? (
            <p className="mt-1 break-words text-xs font-medium text-navy">
              Payment reference: your full name + course name.
            </p>
          ) : null}
        </div>
      </div>
      {qrSrc ? (
        <div className="mt-3 flex justify-center">
          {/* eslint-disable-next-line @next/next/no-img-element */}
          <img src={qrSrc} alt={`${method.label} QR`} className="h-44 w-44 rounded-lg border border-border bg-white object-contain p-2" />
        </div>
      ) : null}
    </div>
  );
}

function SubmissionRow({
  row,
  formatTime,
  onViewReceipt,
}: {
  row: ManualPaymentDto;
  formatTime: (value: string) => string;
  onViewReceipt: () => void;
}) {
  const order = orderFromRow(row);
  const open = row.status === 'pending' || row.status === 'needs_review';
  const total = formatMoney(order.totalAmount, { currency: order.currency });

  return (
    <li className="p-4 text-sm sm:px-5">
      <div className="flex flex-col gap-2 sm:flex-row sm:items-start sm:justify-between">
        <div className="min-w-0">
          <p className="break-words font-semibold tabular-nums text-navy">
            {row.methodLabel ?? row.method.replaceAll('_', ' ')} · {total}
          </p>
          <p className="text-xs tabular-nums text-muted">{formatTime(row.submittedAt)}</p>
          {row.reference ? <p className="break-words text-xs text-muted">Ref: {row.reference}</p> : null}
        </div>
        <Badge variant={statusVariant(row.status)} className="self-start">{statusLabel(row.status)}</Badge>
      </div>

      <ManualPaymentOrderSummary order={order} compact className="mt-3 rounded-xl bg-background-light p-3" />

      {open ? (
        <p className="mt-2 text-xs text-muted">
          Pending verification — we are checking that your transfer arrived. Nothing is activated until then.
        </p>
      ) : null}

      {row.hasProof || (open && (row.shareMessage || row.whatsAppUrl)) ? (
        <div className="mt-3 flex flex-col gap-2 sm:flex-row sm:flex-wrap sm:items-center">
          {row.hasProof ? (
            <button
              type="button"
              onClick={onViewReceipt}
              className="inline-flex min-h-11 items-center justify-center gap-2 rounded-xl border border-border bg-surface px-5 py-2.5 text-sm font-semibold text-navy transition hover:bg-background-light focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary"
            >
              <Eye className="h-4 w-4" aria-hidden="true" /> View receipt
            </button>
          ) : null}
          {open ? <ProofShareActions shareMessage={row.shareMessage} whatsAppUrl={row.whatsAppUrl} /> : null}
        </div>
      ) : null}

      {row.status === 'rejected' ? (
        <div className="mt-3 space-y-2">
          <InlineAlert variant="error">
            <span className="font-medium">Payment proof not accepted.</span>{' '}
            {row.adminNotes?.trim()
              ? `Reason: ${row.adminNotes.trim()}`
              : 'Please check your payment details and upload a clearer proof.'}
          </InlineAlert>
          <Button asChild variant="outline" size="sm">
            <Link href={buildResubmitHref(row)}>Fix and resubmit proof</Link>
          </Button>
        </div>
      ) : null}
    </li>
  );
}
