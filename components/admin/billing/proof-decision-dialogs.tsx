'use client';

import { useEffect, useRef, useState } from 'react';
import { Check, X } from 'lucide-react';

import { Button } from '@/components/admin/ui/button';
import { Checkbox } from '@/components/admin/ui/checkbox';
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/admin/ui/dialog';
import { Textarea } from '@/components/admin/ui/textarea';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { approveManualPayment, rejectManualPayment, type ManualPaymentDto } from '@/lib/api';
import {
  PROOF_STICKY_FOOTER as STICKY_FOOTER,
  ProofOrderItems,
  describeProofActionError,
  formatProofAmount,
  proofItems,
} from './proof-order-summary';

interface ApproveDialogProps {
  row: ManualPaymentDto | null;
  onClose: () => void;
  /** Called once with the server's updated record after a successful approval. */
  onApproved: (updated: ManualPaymentDto) => void;
}

/**
 * "Approve & Activate": the admin sees every item that will be activated and the total, must tick that the funds
 * reached OET, and can add a note. The server refuses a learner-uploaded proof without the confirmation and
 * is idempotent, so a double click or a second admin can never grant the order twice.
 */
export function ProofApproveDialog({ row, onClose, onApproved }: ApproveDialogProps) {
  const [confirmed, setConfirmed] = useState(false);
  const [notes, setNotes] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // Set the instant a request starts: state updates are asynchronous, a ref blocks a fast double click.
  const inFlight = useRef(false);

  const rowId = row?.id ?? null;
  useEffect(() => {
    setConfirmed(false);
    setNotes('');
    setSubmitting(false);
    setError(null);
    inFlight.current = false;
  }, [rowId]);

  if (!row) return null;

  const needsConfirmation = row.kind !== 'gateway_receipt';
  const { items } = proofItems(row);
  const currency = row.order?.currency ?? row.currency;
  const total = row.order?.totalAmount ?? row.amountAmount;
  const canSubmit = !submitting && (!needsConfirmation || confirmed);

  async function submit() {
    if (!row || inFlight.current || !canSubmit) return;
    inFlight.current = true;
    setSubmitting(true);
    setError(null);
    try {
      const updated = await approveManualPayment(row.id, notes.trim() || undefined, needsConfirmation ? true : undefined);
      toast.success(`Approved — ${items.length === 1 ? 'the item was' : `all ${items.length} items were`} activated.`);
      // Keep the button disabled until the parent closes the dialog: no second click can re-submit.
      onApproved(updated);
    } catch (err) {
      inFlight.current = false;
      setSubmitting(false);
      setError(describeProofActionError(err, 'The payment could not be approved.'));
    }
  }

  return (
    <Dialog open onOpenChange={(open) => { if (!open && !submitting) onClose(); }}>
      <DialogContent size="lg">
        <DialogHeader>
          <DialogTitle>Approve &amp; activate</DialogTitle>
          <DialogDescription>
            Activates every item below for {row.candidateFullName || row.userId}. Approve only after you have checked
            that the money reached OET; a screenshot alone is not payment.
          </DialogDescription>
        </DialogHeader>

        <div className="space-y-4">
          <ProofOrderItems row={row} />

          <dl className="grid grid-cols-1 gap-2 rounded-lg bg-admin-bg-subtle p-3 text-sm sm:grid-cols-2">
            <div>
              <dt className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Method</dt>
              <dd className="break-words font-medium text-admin-fg-strong">{row.methodLabel || row.method.replace(/_/g, ' ')}</dd>
            </div>
            <div>
              <dt className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Receiving account</dt>
              <dd className="break-words font-medium text-admin-fg-strong">{row.receivingAccount || 'Not recorded'}</dd>
            </div>
            <div className="sm:col-span-2">
              <dt className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">Look for in that account</dt>
              <dd className="font-semibold tabular-nums text-admin-fg-strong">
                {formatProofAmount(total, currency)}
                {row.reference ? <span className="ml-2 font-normal text-admin-fg-muted">ref {row.reference}</span> : null}
              </dd>
            </div>
          </dl>

          {needsConfirmation ? (
            <Checkbox
              checked={confirmed}
              onCheckedChange={(value) => setConfirmed(value === true)}
              disabled={submitting}
              label="I have confirmed these funds have reached OET"
              description="Required. Approving activates all items once; it cannot be applied twice."
            />
          ) : (
            <p className="text-sm text-admin-fg-muted">This payment was confirmed by the payment gateway.</p>
          )}

          <Textarea
            label="Note (optional)"
            value={notes}
            onChange={(e) => setNotes(e.target.value)}
            rows={2}
            disabled={submitting}
            placeholder="e.g. HSBC credit seen 13 Nov 14:02"
          />

          <div aria-live="polite">
            {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
          </div>
        </div>

        <DialogFooter className={STICKY_FOOTER}>
          <Button variant="ghost" className="h-11 sm:h-10" onClick={onClose} disabled={submitting}>
            Cancel
          </Button>
          <Button
            className="h-11 sm:h-10"
            onClick={() => void submit()}
            disabled={!canSubmit}
            loading={submitting}
            startIcon={<Check className="h-4 w-4" />}
          >
            {submitting ? 'Activating…' : 'Approve & Activate'}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

const QUICK_REASONS = [
  'We could not find this transfer in our account. Please upload the bank confirmation.',
  'The amount on your transfer does not match your order total.',
  'The screenshot is not readable. Please upload a clear image or PDF of the receipt.',
];

interface RejectDialogProps {
  row: ManualPaymentDto | null;
  onClose: () => void;
  onRejected: (updated: ManualPaymentDto) => void;
}

/** "Reject / request a new proof": a reason is required; the learner sees it and can upload a new proof for the same order. */
export function ProofRejectDialog({ row, onClose, onRejected }: RejectDialogProps) {
  const [reason, setReason] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const inFlight = useRef(false);

  const rowId = row?.id ?? null;
  useEffect(() => {
    setReason('');
    setSubmitting(false);
    setError(null);
    inFlight.current = false;
  }, [rowId]);

  if (!row) return null;

  const trimmed = reason.trim();
  const canSubmit = !submitting && trimmed.length >= 3;

  async function submit() {
    if (!row || inFlight.current || !canSubmit) return;
    inFlight.current = true;
    setSubmitting(true);
    setError(null);
    try {
      const updated = await rejectManualPayment(row.id, trimmed);
      toast.success('Rejected — the learner can upload a new proof.');
      onRejected(updated);
    } catch (err) {
      inFlight.current = false;
      setSubmitting(false);
      setError(describeProofActionError(err, 'The payment could not be rejected.'));
    }
  }

  return (
    <Dialog open onOpenChange={(open) => { if (!open && !submitting) onClose(); }}>
      <DialogContent size="md">
        <DialogHeader>
          <DialogTitle>Reject / request a new proof</DialogTitle>
          <DialogDescription>
            Nothing is activated. The learner is shown your reason and can upload a new proof for the same order. You can
            reopen the request afterwards if this was a mis-click.
          </DialogDescription>
        </DialogHeader>

        <div className="space-y-3">
          <Textarea
            label="Reason (shown to the learner)"
            required
            value={reason}
            onChange={(e) => setReason(e.target.value)}
            rows={3}
            disabled={submitting}
            placeholder="What should the learner fix? (at least 3 characters)"
            error={reason.length > 0 && trimmed.length < 3 ? 'Enter at least 3 characters.' : undefined}
          />
          <div className="flex flex-wrap gap-2" aria-label="Quick reasons">
            {QUICK_REASONS.map((text) => (
              <button
                key={text}
                type="button"
                disabled={submitting}
                onClick={() => setReason(text)}
                className="min-h-11 rounded-full border border-admin-border bg-admin-bg-subtle px-3 py-1.5 text-left text-xs text-admin-fg-default transition-colors hover:bg-[var(--admin-state-hover)] focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)] disabled:opacity-50 sm:min-h-0"
              >
                {text}
              </button>
            ))}
          </div>
          <div aria-live="polite">
            {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
          </div>
        </div>

        <DialogFooter className={STICKY_FOOTER}>
          <Button variant="ghost" className="h-11 sm:h-10" onClick={onClose} disabled={submitting}>
            Cancel
          </Button>
          <Button
            variant="destructive"
            className="h-11 sm:h-10"
            onClick={() => void submit()}
            disabled={!canSubmit}
            loading={submitting}
            startIcon={<X className="h-4 w-4" />}
          >
            {submitting ? 'Rejecting…' : 'Reject & ask for a new proof'}
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}
