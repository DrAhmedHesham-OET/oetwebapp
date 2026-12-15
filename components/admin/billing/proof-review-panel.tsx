'use client';

import { useEffect, useState, type ReactNode } from 'react';
import {
  AlertTriangle,
  Check,
  Clipboard,
  Download,
  ExternalLink,
  FileX2,
  Loader2,
  MessageSquareText,
  RefreshCw,
  RotateCcw,
  ShieldOff,
  X,
} from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/admin/ui/dialog';
import { getManualPaymentProofBlob, type ManualPaymentDto } from '@/lib/api';
import {
  PROOF_STATUS_DISPLAY,
  PROOF_STICKY_FOOTER,
  ProofOrderItems,
  copyProofText,
  describeProofActionError,
  isOpenProofStatus,
  proofItems,
  proofStatusExplanation,
  titleiseProofValue,
} from './proof-order-summary';
import {
  PaymentAlertsPanel,
  activationDisplay,
  payableSummary,
  paymentSourceLabel,
  registrationLabel,
} from './payment-alerts-panel';

interface ProofReviewPanelProps {
  row: ManualPaymentDto | null;
  onClose: () => void;
  onApprove: (row: ManualPaymentDto) => void;
  onReject: (row: ManualPaymentDto) => void;
  onWaive: (row: ManualPaymentDto) => void;
  onSetStatus: (row: ManualPaymentDto, status: 'pending' | 'needs_review') => Promise<void>;
  onReopen: (row: ManualPaymentDto) => Promise<void>;
}

type PreviewState =
  | { status: 'idle' }
  | { status: 'loading' }
  | { status: 'ready'; url: string; type: string }
  | { status: 'error'; message: string };

/**
 * The payment review screen: everything the admin needs to decide (proof file, method + receiving account, every
 * item, amount, reference, ids, timestamps, status) in one place, with the decision buttons pinned to the bottom
 * so they stay reachable on a phone. Approve / reject open their own confirmation dialogs.
 */
export function ProofReviewPanel({ row, onClose, onApprove, onReject, onWaive, onSetStatus, onReopen }: ProofReviewPanelProps) {
  const [acting, setActing] = useState(false);
  const rowId = row?.id ?? null;

  useEffect(() => {
    setActing(false);
  }, [rowId]);

  if (!row) return null;

  const display = PROOF_STATUS_DISPLAY[row.status] ?? { label: row.status, variant: 'default' as const, note: undefined };
  const open = isOpenProofStatus(row.status);
  const canReopen = row.status === 'rejected' || row.status === 'processing';
  const isUpload = row.kind === 'learner_upload';
  const missingProof = isUpload && !row.hasProof && !row.proofWaivedAt;
  const proofId = row.proofId ?? row.id;
  const orderId = row.orderId ?? row.order?.orderId ?? row.quoteId ?? null;
  const itemCount = proofItems(row).items.length;
  const sourceLabel = paymentSourceLabel(row.source);
  const payable = payableSummary(row);
  const activation = activationDisplay(row.activationStatus);
  const registration = registrationLabel(row.registrationStatus);

  async function run(action: () => Promise<void>) {
    if (acting) return;
    setActing(true);
    try {
      await action();
    } finally {
      setActing(false);
    }
  }

  return (
    <Dialog open onOpenChange={(next) => { if (!next) onClose(); }}>
      <DialogContent size="xl">
        <DialogHeader className="pr-8">
          <DialogTitle>Payment review</DialogTitle>
          <DialogDescription className="flex flex-wrap items-center gap-2">
            <span className="break-words">{row.candidateFullName || row.userId}</span>
            <Badge variant={display.variant}>{display.label}</Badge>
            {display.note ? <span className="text-xs">{display.note}</span> : null}
          </DialogDescription>
        </DialogHeader>

        <p
          role="status"
          aria-live="polite"
          className="rounded-lg bg-admin-bg-subtle px-3 py-2.5 text-sm text-admin-fg-default"
        >
          {proofStatusExplanation(row)}
        </p>

        <div className="grid grid-cols-1 gap-5 lg:grid-cols-2">
          <div className="space-y-5">
            <Section title="Proof of payment">
              <ProofPreview row={row} />
            </Section>
            <Section title="Learner">
              <dl className="grid grid-cols-1 gap-3 text-sm sm:grid-cols-2">
                <Field label="Name" value={row.candidateFullName || 'No name'} />
                <Field
                  label="Registered email"
                  value={row.candidateEmail ? <a className="break-all text-admin-primary hover:underline" href={`mailto:${row.candidateEmail}`}>{row.candidateEmail}</a> : 'No email'}
                />
                <Field
                  label="WhatsApp"
                  value={
                    row.candidateWhatsApp
                      ? <a className="break-all text-admin-primary hover:underline" href={`https://wa.me/${row.candidateWhatsApp.replace(/\D/g, '')}`} target="_blank" rel="noopener noreferrer">{row.candidateWhatsApp}</a>
                      : 'No WhatsApp'
                  }
                />
                <Field label="User ID" value={<span className="break-all font-mono text-xs">{row.userId}</span>} />
                {row.professionId ? <Field label="Profession" value={titleiseProofValue(row.professionId)} /> : null}
              </dl>
            </Section>
          </div>

          <div className="space-y-5">
            <Section title={`Order: ${itemCount} ${itemCount === 1 ? 'item' : 'items'}`}>
              <ProofOrderItems row={row} />
              {row.shareMessage ? (
                <div className="mt-3 space-y-2">
                  <Button
                    variant="secondary"
                    size="sm"
                    className="h-11 w-full sm:h-8 sm:w-auto"
                    startIcon={<MessageSquareText className="h-4 w-4" />}
                    onClick={() => void copyProofText(row.shareMessage!, 'Order message')}
                  >
                    Copy order message
                  </Button>
                  <details className="rounded-lg border border-admin-border bg-admin-bg-subtle text-sm">
                    <summary className="min-h-11 cursor-pointer select-none px-3 py-2.5 text-admin-fg-default sm:min-h-0">
                      Preview the order message
                    </summary>
                    <pre className="max-h-64 overflow-auto whitespace-pre-wrap break-words px-3 pb-3 font-sans text-xs text-admin-fg-default">
                      {row.shareMessage}
                    </pre>
                  </details>
                </div>
              ) : null}
            </Section>

            <Section title="Payment details">
              <dl className="grid grid-cols-1 gap-3 text-sm sm:grid-cols-2">
                <Field label="Payment method" value={row.methodLabel || titleiseProofValue(row.method)} />
                <Field
                  label="Receiving account"
                  value={row.receivingAccount || <span className="text-admin-fg-muted">Not recorded</span>}
                />
                <Field label="Transfer reference" value={row.reference || <span className="text-admin-fg-muted">None supplied</span>} />
                <Field label="Submitted" value={new Date(row.submittedAt).toLocaleString()} />
                <Field label="Region" value={titleiseProofValue(row.paymentCategory) || 'Not recorded'} />
                {row.gateway ? <Field label="Gateway" value={titleiseProofValue(row.gateway)} /> : null}
                <Field label="Order ID" value={orderId ? <CopyValue text={orderId} label="Order ID" /> : 'None'} />
                <Field label="Proof ID" value={<CopyValue text={proofId} label="Proof ID" />} />
                {payable ? <Field label="Customer paid (method currency)" value={payable} /> : null}
                {sourceLabel ? (
                  <Field label="Source" value={row.campaign ? `${sourceLabel} - ${row.campaign}` : sourceLabel} />
                ) : null}
                {registration ? <Field label="Registration" value={registration} /> : null}
                {activation ? <Field label="Activation" value={<Badge variant={activation.variant}>{activation.label}</Badge>} /> : null}
              </dl>
            </Section>

            <Section title="Notifications">
              <PaymentAlertsPanel quoteId={row.quoteId ?? row.order?.orderId ?? null} />
            </Section>

            {row.reviewedAt || row.adminNotes || row.proofWaivedAt || row.fulfilmentStatus ? (
              <Section title="Review history">
                <dl className="grid grid-cols-1 gap-3 text-sm sm:grid-cols-2">
                  {row.reviewedAt ? <Field label="Reviewed" value={new Date(row.reviewedAt).toLocaleString()} /> : null}
                  {row.fulfilmentStatus ? <Field label="Fulfilment" value={titleiseProofValue(row.fulfilmentStatus)} /> : null}
                  {row.adminNotes ? <Field label="Admin notes" value={<span className="break-words">{row.adminNotes}</span>} wide /> : null}
                  {row.proofWaivedAt ? (
                    <Field
                      label="Proof requirement waived"
                      value={<span className="break-words">{new Date(row.proofWaivedAt).toLocaleString()}: {row.proofWaiverReason || 'no reason recorded'}</span>}
                      wide
                    />
                  ) : null}
                </dl>
              </Section>
            ) : null}
          </div>
        </div>

        <DialogFooter className={PROOF_STICKY_FOOTER}>
          <div className="grid w-full grid-cols-2 gap-2 sm:flex sm:flex-wrap sm:justify-end">
            {missingProof && open ? (
              <p className="col-span-2 flex items-start gap-2 text-xs text-admin-fg-muted sm:basis-full sm:justify-end sm:text-right">
                <AlertTriangle className="mt-0.5 h-3.5 w-3.5 shrink-0 text-[var(--admin-warning)]" aria-hidden="true" />
                <span>
                  No proof file is attached, so approval is off. Reject to ask for a receipt, or waive the proof once you have
                  seen the funds arrive.
                </span>
              </p>
            ) : null}
            {open ? (
              <>
                <Button
                  className="col-span-2 h-11 sm:order-first sm:h-10"
                  startIcon={<Check className="h-4 w-4" />}
                  disabled={acting || missingProof}
                  onClick={() => onApprove(row)}
                >
                  Approve &amp; Activate
                </Button>
                <Button
                  variant="destructive"
                  className="h-11 sm:h-10"
                  startIcon={<X className="h-4 w-4" />}
                  disabled={acting}
                  onClick={() => onReject(row)}
                >
                  Reject / new proof
                </Button>
                {row.status === 'pending' ? (
                  <Button
                    variant="secondary"
                    className="h-11 sm:h-10"
                    startIcon={<AlertTriangle className="h-4 w-4" />}
                    disabled={acting}
                    onClick={() => void run(() => onSetStatus(row, 'needs_review'))}
                  >
                    Needs review
                  </Button>
                ) : (
                  <Button
                    variant="secondary"
                    className="h-11 sm:h-10"
                    startIcon={<RefreshCw className="h-4 w-4" />}
                    disabled={acting}
                    onClick={() => void run(() => onSetStatus(row, 'pending'))}
                  >
                    Mark pending
                  </Button>
                )}
                {isUpload && !row.hasProof && !row.proofWaivedAt ? (
                  <Button
                    variant="ghost"
                    className="col-span-2 h-11 sm:col-span-1 sm:h-10"
                    startIcon={<ShieldOff className="h-4 w-4" />}
                    disabled={acting}
                    onClick={() => onWaive(row)}
                  >
                    Waive proof
                  </Button>
                ) : null}
              </>
            ) : null}
            {canReopen ? (
              <Button
                variant="secondary"
                className="col-span-2 h-11 sm:h-10"
                startIcon={<RotateCcw className="h-4 w-4" />}
                disabled={acting}
                onClick={() => void run(() => onReopen(row))}
              >
                Reopen (back to pending)
              </Button>
            ) : null}
            {/* Kept on phones too: the dialog's own X scrolls away with the content, so the sticky footer must always offer a way out. */}
            <Button variant="ghost" className="col-span-2 h-11 sm:col-span-1 sm:h-10" onClick={onClose}>
              Close
            </Button>
          </div>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section>
      <h3 className="mb-2 text-xs font-semibold uppercase tracking-wide text-admin-fg-muted">{title}</h3>
      {children}
    </section>
  );
}

function Field({ label, value, wide = false }: { label: string; value: ReactNode; wide?: boolean }) {
  return (
    <div className={wide ? 'sm:col-span-2' : undefined}>
      <dt className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">{label}</dt>
      <dd className="mt-0.5 break-words font-medium text-admin-fg-strong">{value}</dd>
    </div>
  );
}

function CopyValue({ text, label }: { text: string; label: string }) {
  return (
    <span className="flex items-center gap-1">
      <span className="min-w-0 break-all font-mono text-xs">{text}</span>
      <Button
        variant="ghost"
        size="sm"
        className="h-11 w-11 shrink-0 min-w-0 p-0 sm:h-8 sm:w-8"
        aria-label={`Copy ${label}`}
        title={`Copy ${label}`}
        onClick={() => void copyProofText(text, label)}
      >
        <Clipboard className="h-4 w-4" aria-hidden="true" />
      </Button>
    </span>
  );
}

/** Fetches the private proof file, shows it inline (image / PDF) and revokes the object URL when it goes away. */
function ProofPreview({ row }: { row: ManualPaymentDto }) {
  const [state, setState] = useState<PreviewState>({ status: 'idle' });
  const [attempt, setAttempt] = useState(0);
  const proofId = row.proofId ?? row.id;
  const hasFile = row.kind !== 'gateway_receipt' && row.hasProof;

  useEffect(() => {
    if (!hasFile) {
      setState({ status: 'idle' });
      return;
    }
    let cancelled = false;
    let objectUrl: string | null = null;
    setState({ status: 'loading' });
    getManualPaymentProofBlob(row.id)
      .then((blob) => {
        if (cancelled) return;
        objectUrl = URL.createObjectURL(blob);
        setState({ status: 'ready', url: objectUrl, type: blob.type });
      })
      .catch((err) => {
        if (!cancelled) setState({ status: 'error', message: describeProofActionError(err, 'Could not load the proof file.') });
      });
    return () => {
      cancelled = true;
      if (objectUrl) URL.revokeObjectURL(objectUrl);
    };
  }, [row.id, hasFile, attempt]);

  if (row.kind === 'gateway_receipt') {
    return (
      <div className="rounded-lg border border-admin-border bg-admin-bg-subtle p-4 text-sm">
        <p className="font-medium text-admin-fg-strong">System receipt (no file)</p>
        <p className="mt-1 text-admin-fg-muted">
          The payment gateway confirmed this payment. Its evidence is the gateway reference:{' '}
          <span className="break-all font-mono text-xs">{row.reference || 'no reference'}</span>
        </p>
      </div>
    );
  }

  if (!row.hasProof) {
    return (
      <div className="flex items-start gap-3 rounded-lg border border-dashed border-admin-border bg-admin-bg-subtle p-4 text-sm text-admin-fg-muted">
        <FileX2 className="mt-0.5 h-5 w-5 shrink-0" aria-hidden="true" />
        <p>
          {row.proofWaivedAt
            ? 'The upload requirement was waived by an admin, so there is no file for this payment.'
            : 'No proof file is attached to this record.'}
        </p>
      </div>
    );
  }

  if (state.status === 'loading' || state.status === 'idle') {
    return (
      <div role="status" aria-live="polite" className="flex h-48 items-center justify-center gap-2 rounded-lg border border-admin-border bg-admin-bg-subtle text-sm text-admin-fg-muted">
        <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" /> Loading proof…
      </div>
    );
  }

  if (state.status === 'error') {
    return (
      <div role="alert" className="space-y-3 rounded-lg border border-[var(--admin-danger)] bg-[var(--admin-danger-tint)] p-4 text-sm text-admin-fg-strong">
        <p>{state.message}</p>
        <Button variant="secondary" size="sm" className="h-11 sm:h-8" startIcon={<RefreshCw className="h-4 w-4" />} onClick={() => setAttempt((n) => n + 1)}>
          Try again
        </Button>
      </div>
    );
  }

  const isPdf = state.type === 'application/pdf';
  const isImage = state.type.startsWith('image/');
  return (
    <div className="space-y-2">
      {isPdf ? (
        <iframe title="Payment proof (PDF)" src={state.url} className="h-[50vh] min-h-[20rem] w-full rounded-lg border border-admin-border bg-white" />
      ) : isImage ? (
        // eslint-disable-next-line @next/next/no-img-element
        <img src={state.url} alt="Payment proof screenshot" className="max-h-[50vh] w-full rounded-lg border border-admin-border bg-white object-contain" />
      ) : (
        <p className="rounded-lg border border-admin-border bg-admin-bg-subtle p-4 text-sm text-admin-fg-muted">
          This file type cannot be previewed. Download it to inspect it.
        </p>
      )}
      <div className="flex flex-wrap gap-2">
        <Button asChild variant="outline" size="sm" className="h-11 sm:h-8">
          <a href={state.url} download={`payment-proof-${proofId}`}>
            <Download className="h-4 w-4" aria-hidden="true" /> Download
          </a>
        </Button>
        <Button asChild variant="ghost" size="sm" className="h-11 sm:h-8">
          <a href={state.url} target="_blank" rel="noopener noreferrer">
            <ExternalLink className="h-4 w-4" aria-hidden="true" /> Open in new tab
          </a>
        </Button>
      </div>
    </div>
  );
}
