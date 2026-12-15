'use client';

import { useCallback, useEffect, useMemo, useState, useRef } from 'react';
import { useSearchParams } from 'next/navigation';
import type { ColumnDef } from '@tanstack/react-table';
import {
  AlertTriangle,
  ChevronLeft,
  ChevronRight,
  Clock,
  Download,
  Eye,
  FileText,
  FileX2,
  PackageCheck,
  RefreshCw,
  RotateCcw,
  Send,
  ShieldOff,
  X,
} from 'lucide-react';

import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { DataTable } from '@/components/admin/ui/data-table';
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from '@/components/admin/ui/dialog';
import { Input } from '@/components/admin/ui/input';
import { Label } from '@/components/admin/ui/label';
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from '@/components/admin/ui/select';
import { Textarea } from '@/components/admin/ui/textarea';
import { toast } from '@/components/ui/toaster';
import { InlineAlert } from '@/components/ui/alert';
import { TutorBookDeliveryTab } from './tutorbook-delivery-tab';
import { LandingOrdersTab } from './landing-orders-tab';
import { cn } from '@/lib/utils';
import { refreshAdminAlerts } from '@/hooks/use-admin-alerts';
import {
  InvoiceEvidenceDrawer,
  type InvoiceEvidenceStatus,
  type InvoiceEvidenceTarget,
} from '@/components/admin/billing/invoice-evidence-drawer';
import { ProofApproveDialog, ProofRejectDialog } from '@/components/admin/billing/proof-decision-dialogs';
import {
  PROOF_STATUS_DISPLAY,
  describeProofActionError,
  formatProofAmount,
  proofItemSummary,
} from '@/components/admin/billing/proof-order-summary';
import { ProofQueueCards } from '@/components/admin/billing/proof-queue-cards';
import { ProofReviewPanel } from '@/components/admin/billing/proof-review-panel';
import {
  activationDisplay,
  payableSummary,
  paymentSourceLabel,
  registrationLabel,
} from '@/components/admin/billing/payment-alerts-panel';
import { useActivePaymentMethods } from '@/components/billing/use-active-payment-methods';
import { downloadAdminBillingInvoice, getAdminBillingInvoiceEvidenceData } from '@/lib/admin';
import type { AdminBillingInvoiceEvidence } from '@/lib/types/admin';
import {
  listAdminManualPayments,
  setManualPaymentStatus,
  waiveManualPaymentProof,
  reopenManualPayment,
  sendTestAdminPaymentAlert,
  listPendingFulfilment,
  markSubscriptionFulfilled,
  ensureAdminBillingInvoiceForSubscription,
  type ManualPaymentDto,
  type PendingFulfilmentDto,
} from '@/lib/api';

const PAGE_SIZE = 50;

/**
 * The stored statuses are unchanged (no data migration); the owner-facing vocabulary is
 * Pending / Verified / Rejected. Every option therefore SHOWS the spec word and SENDS the
 * internal value. "Pending" covers two internal states, so it is offered as two options
 * rather than silently hiding whichever one the admin didn't pick.
 */
const STATUS_FILTERS = [
  { value: '__all', label: 'All' },
  { value: 'pending', label: 'Pending' },
  { value: 'needs_review', label: 'Pending: needs review' },
  { value: 'approved', label: 'Verified: approved' },
  { value: 'paid', label: 'Verified: paid' },
  { value: 'processing', label: 'Processing' },
  { value: 'rejected', label: 'Rejected' },
  { value: 'cancelled', label: 'Cancelled' },
];

const KIND_FILTERS = [
  { value: '__all', label: 'All kinds' },
  { value: 'learner_upload', label: 'Learner upload' },
  { value: 'gateway_receipt', label: 'Gateway receipt' },
];

/** Where the order started (ads funnel, 1 Dec 2026). Orders older than that have no source and match only "All". */
const SOURCE_FILTERS = [
  { value: '__all', label: 'All sources' },
  { value: 'ads_page', label: 'Ads page' },
  { value: 'website', label: 'Website' },
  { value: 'app', label: 'App' },
];

const STATUS_DISPLAY = PROOF_STATUS_DISPLAY;

const DELIVERY_LABELS: Record<string, string> = {
  automatic_web: 'Automatic (web)',
  manual_web: 'Manual release (web)',
  whatsapp: 'WhatsApp access',
  telegram: 'WhatsApp access',
  manual_material: 'Manual material',
};

function isOpen(status: string) {
  return status === 'pending' || status === 'needs_review';
}

function titleise(value: string) {
  return value.replace(/_/g, ' ');
}

type Tab = 'orders' | 'proofs' | 'fulfilment' | 'tutorbook';

/**
 * Approve and Reject have their own confirmation dialogs (components/admin/billing/proof-decision-dialogs.tsx): they
 * show every item, require the funds confirmation / the learner-facing reason and are idempotent. What stays here
 * is the waiver and the hand-over of a paid package.
 */
type Decision =
  | { kind: 'waive'; row: ManualPaymentDto }
  | { kind: 'fulfil'; row: PendingFulfilmentDto };

/**
 * The server's answer to an action carries the fields of the row but not always the order enrichment, so a
 * fresh record never wipes the items, method label, receiving account or message already on screen.
 */
function mergeProofRow(previous: ManualPaymentDto, next: ManualPaymentDto): ManualPaymentDto {
  return {
    ...previous,
    ...next,
    proofId: next.proofId ?? previous.proofId,
    orderId: next.orderId ?? previous.orderId,
    order: next.order ?? previous.order,
    methodLabel: next.methodLabel ?? previous.methodLabel,
    receivingAccount: next.receivingAccount ?? previous.receivingAccount,
    shareMessage: next.shareMessage ?? previous.shareMessage,
    whatsAppUrl: next.whatsAppUrl ?? previous.whatsAppUrl,
  };
}

/**
 * The tab a deep link asks for. A link that names an order (?q=<order id>) with no receipt or subscription id opens the all-orders ledger, even
 * when it says tab=proofs: that is the form the online-payment alerts and notifications used before 10 Dec 2026, and the Payment proofs tab
 * (pending uploads only by default) could not show a paid order, which is how the 9 Dec 2026 landing-page payment looked missing.
 */
function tabFromParams(params: { get(name: string): string | null }): Tab | null {
  const requested = params.get('tab');
  const hasRecordId = Boolean(params.get('paymentId') ?? params.get('subscriptionId') ?? params.get('id'));
  if (params.get('q') && !hasRecordId && (requested === null || requested === 'proofs' || requested === 'orders')) return 'orders';
  if (requested === 'fulfilment' || requested === 'tutorbook' || requested === 'orders' || requested === 'proofs') return requested;
  return null;
}

export default function AdminPaymentProofsPage() {
  const searchParams = useSearchParams();
  // The Admin Home alert links here with ?tab=fulfilment: open that tab on the first paint, not after an effect.
  const [tab, setTab] = useState<Tab>(() => tabFromParams(searchParams) ?? 'proofs');
  const [tutorBookOwed, setTutorBookOwed] = useState(0);
  const [highlightId, setHighlightId] = useState<string | null>(null);

  // Deep link: /admin/billing/orders?view=orders&tab=fulfilment&subscriptionId=... or ?tab=proofs&paymentId=...
  useEffect(() => {
    const qpTab = tabFromParams(searchParams);
    if (qpTab) setTab(qpTab);
    const subId = searchParams.get('subscriptionId') ?? searchParams.get('paymentId') ?? searchParams.get('id');
    if (subId) setHighlightId(subId);
  }, [searchParams]);

  const [statusFilter, setStatusFilter] = useState('pending');
  const [kindFilter, setKindFilter] = useState('__all');
  const [sourceFilter, setSourceFilter] = useState('__all');
  const [methodFilter, setMethodFilter] = useState('__all');
  const [fromFilter, setFromFilter] = useState('');
  const [toFilter, setToFilter] = useState('');
  const [productInput, setProductInput] = useState('');
  const [productFilter, setProductFilter] = useState('');
  const [sendingTestAlert, setSendingTestAlert] = useState(false);
  const { methods: paymentMethods } = useActivePaymentMethods();
  const [page, setPage] = useState(1);
  const [rows, setRows] = useState<ManualPaymentDto[]>([]);
  const [total, setTotal] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const [fulfilment, setFulfilment] = useState<PendingFulfilmentDto[]>([]);
  const [fulfilmentLoading, setFulfilmentLoading] = useState(true);

  const [decision, setDecision] = useState<Decision | null>(null);
  const [notes, setNotes] = useState('');
  const [submitting, setSubmitting] = useState(false);
  // The review screen, plus the approve / reject confirmations that can be opened from it or straight from a row.
  const [reviewRow, setReviewRow] = useState<ManualPaymentDto | null>(null);
  const [approveRow, setApproveRow] = useState<ManualPaymentDto | null>(null);
  const [rejectRow, setRejectRow] = useState<ManualPaymentDto | null>(null);
  const autoOpenedRef = useRef(false);
  const [fulfilmentDetails, setFulfilmentDetails] = useState<PendingFulfilmentDto | null>(null);

  // Invoice Evidence / PDF quick actions — same source Billing Ops' Invoices tab
  // uses, opened inline here so the admin never has to leave this queue.
  const [invoiceEvidenceTarget, setInvoiceEvidenceTarget] = useState<InvoiceEvidenceTarget | null>(null);
  const [invoiceEvidence, setInvoiceEvidence] = useState<AdminBillingInvoiceEvidence | null>(null);
  const [invoiceEvidenceStatus, setInvoiceEvidenceStatus] = useState<InvoiceEvidenceStatus>('empty');
  const [downloadingInvoiceId, setDownloadingInvoiceId] = useState<string | null>(null);
  const invoiceEvidenceRequestRef = useRef(0);

  const loadProofs = useCallback(async () => {
    setLoading(true);
    try {
      const response = await listAdminManualPayments({
        status: statusFilter === '__all' ? undefined : statusFilter,
        kind: kindFilter === '__all' ? undefined : kindFilter,
        source: sourceFilter === '__all' ? undefined : sourceFilter,
        method: methodFilter === '__all' ? undefined : methodFilter,
        from: fromFilter || undefined,
        to: toFilter || undefined,
        product: productFilter || undefined,
        page,
        pageSize: PAGE_SIZE,
      });
      setRows(response.items);
      setTotal(response.total);
      setError(null);
    } catch (err: any) {
      setError(err?.userMessage ?? err?.message ?? 'Failed to load.');
    } finally {
      setLoading(false);
    }
  }, [statusFilter, kindFilter, sourceFilter, methodFilter, fromFilter, toFilter, productFilter, page]);

  const loadFulfilment = useCallback(async () => {
    setFulfilmentLoading(true);
    try {
      setFulfilment(await listPendingFulfilment());
    } catch (err: any) {
      setError(err?.userMessage ?? err?.message ?? 'Failed to load the fulfilment queue.');
    } finally {
      setFulfilmentLoading(false);
    }
  }, []);

  useEffect(() => { void loadProofs(); }, [loadProofs]);
  useEffect(() => { void loadFulfilment(); }, [loadFulfilment]);

  // Deep link from an alert: /admin/billing/orders?tab=proofs&paymentId=... opens that payment's review screen once.
  useEffect(() => {
    if (tab !== 'proofs' || !highlightId || autoOpenedRef.current) return;
    const match = rows.find((row) => row.id === highlightId);
    if (match) {
      autoOpenedRef.current = true;
      setReviewRow(match);
    }
  }, [tab, highlightId, rows]);

  function changeStatusFilter(value: string) {
    setStatusFilter(value);
    setPage(1);
  }

  function changeKindFilter(value: string) {
    setKindFilter(value);
    setPage(1);
  }

  /** Any of the ads-funnel filters: always back to page 1 so a narrower result never opens on an empty page. */
  function changeFilter(setter: (value: string) => void, value: string) {
    setter(value);
    setPage(1);
  }

  // The product text is sent once the admin pauses typing, not on every key.
  useEffect(() => {
    const timer = window.setTimeout(() => {
      const next = productInput.trim();
      if (next !== productFilter) {
        setProductFilter(next);
        setPage(1);
      }
    }, 400);
    return () => window.clearTimeout(timer);
  }, [productInput, productFilter]);

  async function handleSendTestAlert() {
    if (sendingTestAlert) return;
    setSendingTestAlert(true);
    try {
      await sendTestAdminPaymentAlert();
      toast.success('Test alert queued: email to support@ and WhatsApp when configured.');
    } catch (err: any) {
      toast.error(err?.userMessage ?? err?.message ?? 'Could not send the test alert.');
    } finally {
      setSendingTestAlert(false);
    }
  }

  /** Keeps the open review screen in step with the server's latest record for that payment. */
  function syncReviewRow(updated: ManualPaymentDto) {
    setReviewRow((current) => (current && current.id === updated.id ? mergeProofRow(current, updated) : current));
  }

  async function handleSetStatus(row: ManualPaymentDto, status: 'pending' | 'needs_review') {
    try {
      const updated = await setManualPaymentStatus(row.id, status);
      syncReviewRow(updated);
      toast.success(status === 'needs_review' ? 'Flagged as needs review.' : 'Moved back to pending.');
      await loadProofs();
      refreshAdminAlerts();
    } catch (err: any) {
      toast.error(describeProofActionError(err, 'Action failed.'));
    }
  }

  async function handleReopen(row: ManualPaymentDto) {
    try {
      const updated = await reopenManualPayment(row.id);
      syncReviewRow(updated);
      toast.success('Reopened. The proof is pending again.');
      await loadProofs();
      refreshAdminAlerts();
    } catch (err: any) {
      toast.error(describeProofActionError(err, 'Action failed.'));
    }
  }

  /** Approve / reject finished on the server: close the dialog, show the new state and refresh every queue and count. */
  async function handleDecisionApplied(updated: ManualPaymentDto) {
    setApproveRow(null);
    setRejectRow(null);
    syncReviewRow(updated);
    refreshAdminAlerts();
    await Promise.all([loadProofs(), loadFulfilment()]);
  }

  async function performDecision(active: Decision, submittedNotes: string) {
    switch (active.kind) {
      case 'waive': {
        const updated = await waiveManualPaymentProof(active.row.id, submittedNotes.trim());
        syncReviewRow(updated);
        toast.success('Proof requirement waived.');
        await Promise.all([loadProofs(), loadFulfilment()]);
        break;
      }
      case 'fulfil': {
        const result = await markSubscriptionFulfilled(active.row.subscriptionId, submittedNotes || undefined);
        toast.success(
          result.webAccessReleased
            ? 'Marked fulfilled. Configured platform access released.'
            : 'Marked delivered. No platform access released.',
        );
        await Promise.all([loadProofs(), loadFulfilment()]);
        break;
      }
    }
  }

  async function handleConfirmDecision() {
    if (!decision) return;
    if (decision.kind === 'waive' && !notes.trim()) {
      toast.error('A reason is required to waive the proof requirement.');
      return;
    }
    const active = decision;
    const submittedNotes = notes;
    setSubmitting(true);
    try {
      await performDecision(active, submittedNotes);
      // The Home alert, the Billing badge and the bell read the same server count: refresh them now so they
      // clear (or drop by one) immediately instead of waiting for the next 30 s poll.
      refreshAdminAlerts();
      setDecision(null);
      setNotes('');
    } catch (err: any) {
      toast.error(describeProofActionError(err, 'Action failed.'));
    } finally {
      setSubmitting(false);
    }
  }

  /** Resolve the invoice for this exact order (creating it if it doesn't exist yet —
   * a manually-fulfilled order has no invoice until this is called or the learner
   * reads their own billing history). Returns `null` (and toasts) if there is none
   * to show, e.g. a free order. */
  async function resolveInvoiceId(subscriptionId: string): Promise<string | null> {
    try {
      const { invoiceId } = await ensureAdminBillingInvoiceForSubscription(subscriptionId);
      if (!invoiceId) {
        toast.error('No invoice is available for this order.');
      }
      return invoiceId;
    } catch (err: any) {
      toast.error(err?.userMessage ?? err?.message ?? 'Unable to resolve the invoice for this order.');
      return null;
    }
  }

  async function handleSeeEvidence(subscriptionId: string, userName: string, plan: string) {
    const invoiceId = await resolveInvoiceId(subscriptionId);
    if (!invoiceId) return;

    const requestId = invoiceEvidenceRequestRef.current + 1;
    invoiceEvidenceRequestRef.current = requestId;
    setInvoiceEvidenceTarget({ id: invoiceId, userName, plan });
    setInvoiceEvidence(null);
    setInvoiceEvidenceStatus('loading');
    try {
      const evidence = await getAdminBillingInvoiceEvidenceData(invoiceId);
      if (invoiceEvidenceRequestRef.current !== requestId) return;
      setInvoiceEvidence(evidence);
      setInvoiceEvidenceStatus('success');
    } catch (err: any) {
      if (invoiceEvidenceRequestRef.current !== requestId) return;
      setInvoiceEvidenceStatus('error');
      toast.error(err?.userMessage ?? err?.message ?? 'Unable to load invoice evidence.');
    }
  }

  function closeInvoiceEvidence() {
    invoiceEvidenceRequestRef.current += 1;
    setInvoiceEvidenceTarget(null);
    setInvoiceEvidence(null);
    setInvoiceEvidenceStatus('empty');
  }

  async function handleDownloadInvoiceById(invoiceId: string) {
    if (downloadingInvoiceId) return;
    setDownloadingInvoiceId(invoiceId);
    let objectUrl: string | null = null;
    try {
      objectUrl = await downloadAdminBillingInvoice(invoiceId);
      const anchor = document.createElement('a');
      anchor.href = objectUrl;
      anchor.download = `${invoiceId}.pdf`;
      document.body.appendChild(anchor);
      anchor.click();
      anchor.remove();
      toast.success('Invoice download started.');
    } catch {
      toast.error('Unable to download that invoice.');
    } finally {
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      setDownloadingInvoiceId(null);
    }
  }

  /** Row-level "Download Invoice PDF" quick action — resolves/creates the invoice
   * for this exact order first (it may not exist yet for a just-fulfilled order),
   * then downloads it via {@link handleDownloadInvoiceById}. */
  async function handleDownloadInvoicePdf(subscriptionId: string) {
    if (downloadingInvoiceId) return;
    const invoiceId = await resolveInvoiceId(subscriptionId);
    if (!invoiceId) return;
    await handleDownloadInvoiceById(invoiceId);
  }

  /**
   * A gateway receipt has no file by design — its evidence is the gateway reference, so
   * render that instead of a View button that would open an empty viewer.
   */
  function renderProofCell(row: ManualPaymentDto) {
    if (row.kind === 'gateway_receipt') {
      return (
        <div className="text-xs">
          <p className="font-medium text-admin-fg-default">System receipt</p>
          <p className="text-admin-fg-muted">{row.reference || 'no reference'}</p>
        </div>
      );
    }
    if (row.hasProof) {
      return (
        <Button
          variant="ghost"
          size="sm"
          onClick={() => setReviewRow(row)}
          startIcon={<Eye className="h-4 w-4" />}
          title="Open the payment review with the proof file"
        >
          View
        </Button>
      );
    }
    if (row.proofWaivedAt) {
      return <span className="text-xs text-admin-fg-muted">Waived (no file)</span>;
    }
    return (
      <span className="inline-flex items-center gap-1 text-xs text-admin-fg-muted">
        <FileX2 className="h-3.5 w-3.5" /> None
      </span>
    );
  }

  /**
   * The row actions for one payment: compact icons in the desktop table (`mobile = false`) or labelled 44px buttons on a
   * phone card (`mobile = true`; the card has its own Review button). Approve lives on the review screen, so the proof,
   * every item and the amount are in front of the admin before anything is activated; Reject opens its reason dialog.
   */
  function renderRowActions(r: ManualPaymentDto, mobile: boolean) {
    const touch = mobile ? 'h-11 min-w-0 flex-1 basis-[calc(50%-0.25rem)]' : undefined;
    const evidenceActions = r.accessGrantedSubscriptionId ? (
      <>
        <Button
          variant={mobile ? 'secondary' : 'ghost'}
          size="sm"
          className={touch}
          onClick={() => void handleSeeEvidence(r.accessGrantedSubscriptionId!, r.candidateFullName || r.userId, r.courseName)}
          aria-label="See evidence"
          title="See invoice evidence"
          startIcon={mobile ? <FileText className="h-4 w-4" /> : undefined}
        >
          {mobile ? 'Invoice evidence' : <FileText className="h-4 w-4 text-admin-fg-muted" />}
        </Button>
        <Button
          variant={mobile ? 'secondary' : 'ghost'}
          size="sm"
          className={touch}
          disabled={downloadingInvoiceId !== null}
          onClick={() => void handleDownloadInvoicePdf(r.accessGrantedSubscriptionId!)}
          aria-label="Download invoice PDF"
          title="Download invoice PDF"
          startIcon={mobile ? <Download className="h-4 w-4" /> : undefined}
        >
          {mobile ? 'Invoice PDF' : <Download className="h-4 w-4 text-admin-fg-muted" />}
        </Button>
      </>
    ) : null;
    const container = mobile ? 'contents' : 'flex items-center gap-1';
    const reviewButton = mobile ? null : (
      <Button
        variant="secondary"
        size="sm"
        onClick={() => setReviewRow(r)}
        startIcon={<Eye className="h-4 w-4" />}
        title="Review the proof, items and amount"
      >
        Review
      </Button>
    );

    // "processing" is a transient claim written while an approve/fulfil action runs. If a request crashed
    // mid-flight the row stays here with no other path out, so offer the same Reopen the backend allows
    // (processing -> pending); a mis-clicked Reject is recovered the same way (rejected -> pending).
    if (r.status === 'rejected' || r.status === 'processing') {
      return (
        <div className={container}>
          {reviewButton}
          {evidenceActions}
          <Button
            variant={mobile ? 'secondary' : 'ghost'}
            size="sm"
            className={touch}
            onClick={() => void handleReopen(r)}
            startIcon={<RotateCcw className="h-4 w-4" />}
            title={r.status === 'processing' ? 'Stuck in processing? Reopen to move back to pending' : 'Reopen to move back to pending'}
          >
            Reopen
          </Button>
        </div>
      );
    }
    // Approved / paid / cancelled: nothing destructive is offered, only the audit trail and the invoice.
    if (!isOpen(r.status)) {
      return reviewButton || evidenceActions ? (
        <div className={container}>
          {reviewButton}
          {evidenceActions}
        </div>
      ) : null;
    }
    return (
      <div className={container}>
        {reviewButton}
        {evidenceActions}
        <Button
          variant={mobile ? 'destructive' : 'ghost'}
          size="sm"
          className={touch}
          onClick={() => setRejectRow(r)}
          aria-label="Reject"
          title="Reject / request a new proof"
          startIcon={mobile ? <X className="h-4 w-4" /> : undefined}
        >
          {mobile ? 'Reject' : <X className="h-4 w-4 text-[var(--admin-danger)]" />}
        </Button>
        {r.status === 'pending' ? (
          <Button
            variant={mobile ? 'secondary' : 'ghost'}
            size="sm"
            className={touch}
            onClick={() => void handleSetStatus(r, 'needs_review')}
            aria-label="Needs review"
            title="Flag as needs review"
            startIcon={mobile ? <AlertTriangle className="h-4 w-4" /> : undefined}
          >
            {mobile ? 'Needs review' : <AlertTriangle className="h-4 w-4 text-[var(--admin-warning)]" />}
          </Button>
        ) : (
          <Button
            variant={mobile ? 'secondary' : 'ghost'}
            size="sm"
            className={touch}
            onClick={() => void handleSetStatus(r, 'pending')}
            aria-label="Mark pending"
            title="Move back to pending"
            startIcon={mobile ? <Clock className="h-4 w-4" /> : undefined}
          >
            {mobile ? 'Mark pending' : <Clock className="h-4 w-4 text-admin-fg-muted" />}
          </Button>
        )}
        {r.kind === 'learner_upload' && !r.hasProof && !r.proofWaivedAt ? (
          <Button
            variant={mobile ? 'secondary' : 'ghost'}
            size="sm"
            className={touch}
            onClick={() => {
              setDecision({ kind: 'waive', row: r });
              setNotes('');
            }}
            aria-label="Waive proof"
            title="Waive the upload requirement"
            startIcon={mobile ? <ShieldOff className="h-4 w-4" /> : undefined}
          >
            {mobile ? 'Waive proof' : <ShieldOff className="h-4 w-4 text-admin-fg-muted" />}
          </Button>
        ) : null}
      </div>
    );
  }

  const proofColumns: ColumnDef<ManualPaymentDto>[] = [
    {
      id: 'submitted',
      header: 'Submitted',
      cell: ({ row }) => new Date(row.original.submittedAt).toLocaleString(),
    },
    {
      id: 'kind',
      header: 'Kind',
      cell: ({ row }) =>
        row.original.kind === 'gateway_receipt' ? (
          <Badge variant="info">Gateway receipt</Badge>
        ) : (
          <Badge variant="outline">Learner upload</Badge>
        ),
    },
    { id: 'user', accessorKey: 'userId', header: 'User' },
    {
      id: 'source',
      header: 'Source',
      cell: ({ row }) => {
        const label = paymentSourceLabel(row.original.source);
        return label ? (
          <div className="max-w-[12rem]">
            <p className="text-sm">{label}</p>
            {row.original.campaign ? <p className="break-words text-xs text-admin-fg-muted">{row.original.campaign}</p> : null}
          </div>
        ) : (
          <span className="text-xs text-admin-fg-muted">Not recorded</span>
        );
      },
    },
    {
      id: 'candidate',
      header: 'Candidate',
      cell: ({ row }) => (
        <div>
          <p className="font-medium text-admin-fg-strong">{row.original.candidateFullName || 'No name'}</p>
          <p className="text-xs text-admin-fg-muted">{row.original.candidateEmail || 'No email'}</p>
          <p className="text-xs text-admin-fg-muted">{row.original.candidateWhatsApp || 'No WhatsApp'}</p>
        </div>
      ),
    },
    {
      // Every purchased item is visible at a glance: the count, the first item and "and N more". The full list
      // (names, quantities, amounts, discount) is on the review screen.
      id: 'items',
      header: 'Items',
      cell: ({ row }) => {
        const summary = proofItemSummary(row.original);
        return (
          <div className="min-w-[12rem] max-w-[18rem]">
            <p className="break-words font-medium text-admin-fg-strong">
              {summary.first}
              {summary.more > 0 ? <span className="font-normal text-admin-fg-muted"> and {summary.more} more</span> : null}
            </p>
            <p className="text-xs text-admin-fg-muted">
              {summary.count} {summary.count === 1 ? 'item' : 'items'} · {titleise(row.original.paymentCategory || 'No region')}
            </p>
          </div>
        );
      },
    },
    {
      id: 'profession',
      header: 'Profession',
      cell: ({ row }) =>
        row.original.professionId ? (
          <span className="text-sm">{titleise(row.original.professionId)}</span>
        ) : (
          <span className="text-xs text-admin-fg-muted">Not set</span>
        ),
    },
    {
      id: 'amount',
      header: 'Amount',
      cell: ({ row }) => {
        const payable = payableSummary(row.original);
        return (
          <div className="tabular-nums">
            <span>
              {formatProofAmount(row.original.order?.totalAmount ?? row.original.amountAmount, row.original.order?.currency ?? row.original.currency)}
            </span>
            {payable ? <p className="text-xs text-admin-fg-muted">Paid as {payable}</p> : null}
          </div>
        );
      },
    },
    {
      id: 'method',
      header: 'Method',
      cell: ({ row }) => (
        <div className="max-w-[14rem]">
          <p className="break-words">{row.original.methodLabel || titleise(row.original.method)}</p>
          {row.original.receivingAccount ? (
            <p className="break-words text-xs text-admin-fg-muted">{row.original.receivingAccount}</p>
          ) : null}
        </div>
      ),
    },
    {
      id: 'gateway',
      header: 'Gateway',
      cell: ({ row }) =>
        row.original.gateway ? (
          <span className="text-sm">{titleise(row.original.gateway)}</span>
        ) : (
          <span className="text-xs text-admin-fg-muted">None</span>
        ),
    },
    {
      id: 'reference',
      header: 'Reference',
      cell: ({ row }) => row.original.reference || 'None',
    },
    {
      id: 'order',
      header: 'Order ID',
      cell: ({ row }) => {
        const orderId = row.original.orderId ?? row.original.quoteId ?? null;
        return orderId ? (
          <span className="block max-w-[10rem] truncate font-mono text-xs" title={orderId}>{orderId}</span>
        ) : (
          <span className="text-xs text-admin-fg-muted">None</span>
        );
      },
    },
    {
      id: 'proof',
      header: 'Proof',
      cell: ({ row }) => renderProofCell(row.original),
    },
    {
      id: 'waived',
      header: 'Waived',
      cell: ({ row }) =>
        row.original.proofWaivedAt ? (
          <div>
            <Badge variant="warning" startIcon={<ShieldOff className="h-3 w-3" />}>
              Waived
            </Badge>
            <p className="mt-1 max-w-[16rem] text-xs text-admin-fg-muted">
              {row.original.proofWaiverReason || 'No reason recorded.'}
            </p>
          </div>
        ) : (
          <span className="text-xs text-admin-fg-muted">No</span>
        ),
    },
    {
      id: 'status',
      header: 'Status',
      cell: ({ row }) => {
        const display = STATUS_DISPLAY[row.original.status] ?? {
          label: row.original.status,
          variant: 'default' as const,
          note: undefined,
        };
        const activation = activationDisplay(row.original.activationStatus);
        const registration = registrationLabel(row.original.registrationStatus);
        const alertsSent = row.original.alertsSent;
        return (
          <div className="space-y-1">
            <Badge variant={display.variant}>{display.label}</Badge>
            {display.note ? <p className="text-xs text-admin-fg-muted">{display.note}</p> : null}
            {activation ? <Badge variant={activation.variant} size="sm">{activation.label}</Badge> : null}
            {registration ? <p className="text-xs text-admin-fg-muted">Registration: {registration}</p> : null}
            {typeof alertsSent === 'number' ? (
              <p className="text-xs tabular-nums text-admin-fg-muted">{alertsSent} {alertsSent === 1 ? 'alert' : 'alerts'} sent</p>
            ) : null}
          </div>
        );
      },
    },
    {
      id: 'actions',
      header: '',
      enableSorting: false,
      enableHiding: false,
      cell: ({ row }) => renderRowActions(row.original, false),
    },
  ];

  const fulfilmentColumns: ColumnDef<PendingFulfilmentDto>[] = [
    {
      id: 'waiting',
      header: 'Waiting since',
      cell: ({ row }) => new Date(row.original.changedAt).toLocaleString(),
    },
    {
      id: 'learner',
      header: 'Learner',
      cell: ({ row }) => {
        const hl = highlightId && (row.original.subscriptionId === highlightId || row.original.userId === highlightId);
        return (
          <div className={hl ? 'rounded bg-[var(--admin-warning-tint)] px-2 py-1 ring-1 ring-[var(--admin-warning)]' : undefined}>
            <p className="font-medium text-admin-fg-strong">{row.original.displayName || 'No name'}</p>
            <p className="text-xs text-admin-fg-muted">{row.original.email || row.original.userId}</p>
          </div>
        );
      },
    },
    {
      id: 'plan',
      header: 'Plan',
      cell: ({ row }) => (
        <div>
          <p className="font-medium text-admin-fg-strong">{row.original.planName}</p>
          <p className="text-xs text-admin-fg-muted">{row.original.planCode}</p>
        </div>
      ),
    },
    {
      id: 'payment',
      header: 'Payment',
      cell: ({ row }) => (
        <div className="space-y-0.5 text-xs">
          <p className="font-medium text-admin-fg-strong">
            {row.original.amount?.toLocaleString?.() ?? row.original.amount} {row.original.currency}
          </p>
          <p className="text-admin-fg-muted">{row.original.paymentMethod ?? row.original.gateway ?? 'Not recorded'}</p>
          {row.original.transactionId ? (
            <p className="truncate font-mono text-2xs text-admin-fg-muted" title={row.original.transactionId}>
              {row.original.transactionId}
            </p>
          ) : null}
          {row.original.paidAt ? (
            <p className="text-2xs text-admin-fg-muted">{new Date(row.original.paidAt).toLocaleString()}</p>
          ) : null}
        </div>
      ),
    },
    {
      id: 'delivery',
      header: 'Delivery',
      cell: ({ row }) => (
        <Badge variant="secondary">
          {DELIVERY_LABELS[row.original.deliveryMethod] ?? titleise(row.original.deliveryMethod)}
        </Badge>
      ),
    },
    {
      id: 'handover',
      header: 'Hand-over',
      cell: ({ row }) => (
        <div className="max-w-[20rem] space-y-1">
          {row.original.telegramInviteUrl ? (
            <a
              href={row.original.telegramInviteUrl}
              target="_blank"
              rel="noreferrer"
              className="block truncate text-sm font-medium text-admin-primary hover:underline"
            >
              {row.original.telegramInviteUrl}
            </a>
          ) : null}
          {row.original.deliveryInstructions ? (
            <p className="text-xs text-admin-fg-muted">{row.original.deliveryInstructions}</p>
          ) : null}
          {!row.original.telegramInviteUrl && !row.original.deliveryInstructions ? (
            <span className="text-xs text-admin-fg-muted">No invite or instructions on this plan.</span>
          ) : null}
        </div>
      ),
    },
    {
      id: 'proof',
      header: 'Proof',
      cell: ({ row }) =>
        row.original.proof ? (
          renderProofCell(row.original.proof)
        ) : (
          <span className="text-xs text-admin-fg-muted">No proof row</span>
        ),
    },
    {
      id: 'status',
      header: 'Status',
      cell: ({ row }) => (
        <div>
          <Badge variant="warning">Pending fulfilment</Badge>
          <p className="mt-1 text-xs text-admin-fg-muted">Subscription {row.original.status}</p>
        </div>
      ),
    },
    {
      id: 'actions',
      header: '',
      enableSorting: false,
      enableHiding: false,
      cell: ({ row }) => (
        <div className="flex items-center justify-end gap-1">
          <Button
            variant="ghost"
            size="sm"
            onClick={() =>
              void handleSeeEvidence(row.original.subscriptionId, row.original.displayName || row.original.userId, row.original.planName)
            }
            aria-label="See evidence"
            title="See invoice evidence"
          >
            <FileText className="h-4 w-4 text-admin-fg-muted" />
          </Button>
          <Button
            variant="ghost"
            size="sm"
            disabled={downloadingInvoiceId !== null}
            onClick={() => void handleDownloadInvoicePdf(row.original.subscriptionId)}
            aria-label="Download invoice PDF"
            title="Download invoice PDF"
          >
            <Download className="h-4 w-4 text-admin-fg-muted" />
          </Button>
          <Button
            variant="ghost"
            size="sm"
            onClick={() => setFulfilmentDetails(row.original)}
            startIcon={<Eye className="h-4 w-4" />}
          >
            Details
          </Button>
          <Button
            variant="secondary"
            size="sm"
            onClick={() => {
              setDecision({ kind: 'fulfil', row: row.original });
              setNotes('');
            }}
            startIcon={<PackageCheck className="h-4 w-4" />}
          >
            {row.original.externalOnly ? 'Mark delivered' : 'Fulfil & activate'}
          </Button>
        </div>
      ),
    },
  ];

  const pageCount = Math.max(1, Math.ceil(total / PAGE_SIZE));
  const firstOnPage = total === 0 ? 0 : (page - 1) * PAGE_SIZE + 1;
  const lastOnPage = Math.min(page * PAGE_SIZE, total);

  const dialogCopy = useMemo(() => {
    switch (decision?.kind) {
      case 'waive':
        return {
          title: 'Waive the proof requirement',
          description: 'Use this only when you have confirmed the payment out-of-band. The waiver, your name, and the reason are recorded against the order.',
          placeholder: 'Why is the upload being waived? (required)',
          confirm: 'Waive proof',
          variant: 'primary' as const,
        };
      case 'fulfil':
        {
          const externalOnly = decision.row.externalOnly;
          return {
            title: externalOnly ? 'Mark externally delivered' : 'Mark fulfilled',
            description: externalOnly
              ? 'Confirm that the material was sent outside the platform. This records delivery; products configured with no platform access remain locked.'
              : 'This releases configured platform access and reveals the delivery details to the learner. Hand the package over first, then mark it here.',
            placeholder: externalOnly ? 'Optional notes (e.g. sent by WhatsApp at 12:04)' : 'Optional notes (e.g. invite sent 12:04)',
            confirm: externalOnly ? 'Mark delivered' : 'Mark fulfilled',
            variant: 'primary' as const,
          };
        }
      default:
        return null;
    }
  }, [decision]);

  const tabs: { value: Tab; label: string; count?: number }[] = [
    // The one authoritative list of every order, landing page included (docs/LANDING-PAGE-PAYMENTS-AND-TRACKING-2026-12-10.md).
    { value: 'orders', label: 'All orders' },
    { value: 'proofs', label: 'Payment proofs' },
    { value: 'fulfilment', label: 'Pending fulfilment', count: fulfilment.length },
    { value: 'tutorbook', label: 'TutorBook deliveries', count: tutorBookOwed },
  ];

  return (
    <AdminTableLayout
      title="Pending Payment Approvals & Proofs"
      description="Review pending candidate payments. Open a payment to see the proof, every purchased item, the total, the payment method and receiving account, then approve only once the funds have actually arrived."
      breadcrumbs={[
        { label: 'Admin', href: '/admin' },
        { label: 'Billing', href: '/admin/billing' },
        { label: 'Pending Payment Approvals' },
      ]}
      actions={
        <div className="flex flex-wrap items-center gap-2">
          <Button
            variant="secondary"
            onClick={() => void handleSendTestAlert()}
            disabled={sendingTestAlert}
            startIcon={<Send className="h-4 w-4" />}
            title="Send a test payment alert to support@ (and WhatsApp when configured)"
          >
            {sendingTestAlert ? 'Sending…' : 'Send test alert'}
          </Button>
          <Button
            variant="ghost"
            onClick={() => void Promise.all([loadProofs(), loadFulfilment()])}
            startIcon={<RefreshCw className="h-4 w-4" />}
          >
            Refresh
          </Button>
        </div>
      }
      banner={
        <div className="flex flex-col gap-3">
          {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
          <div
            role="tablist"
            aria-label="Payment proof views"
            className="flex w-fit max-w-full gap-1 overflow-x-auto rounded-lg border border-admin-border bg-admin-bg-subtle p-1"
          >
            {tabs.map((t) => (
              <button
                key={t.value}
                type="button"
                role="tab"
                aria-selected={tab === t.value}
                onClick={() => setTab(t.value)}
                className={cn(
                  'inline-flex min-h-11 shrink-0 items-center gap-2 whitespace-nowrap rounded-md px-3 py-1.5 text-sm font-medium transition-colors md:min-h-0',
                  tab === t.value
                    ? 'bg-admin-bg-surface text-admin-fg-strong shadow-sm'
                    : 'text-admin-fg-muted hover:text-admin-fg-default',
                )}
              >
                {t.label}
                {t.count ? (
                  <Badge variant="warning" size="sm">
                    {t.count}
                  </Badge>
                ) : null}
              </button>
            ))}
          </div>

          {tab === 'proofs' ? (
            <div className="flex flex-col gap-3 sm:flex-row sm:flex-wrap sm:items-end sm:gap-4">
              <div className="flex flex-col gap-1.5">
                <Label htmlFor="payment-status" className="text-xs text-admin-fg-muted">
                  Status
                </Label>
                <Select value={statusFilter} onValueChange={changeStatusFilter}>
                  <SelectTrigger id="payment-status" className="w-full sm:w-[220px]">
                    <SelectValue placeholder="Status" />
                  </SelectTrigger>
                  <SelectContent>
                    {STATUS_FILTERS.map((opt) => (
                      <SelectItem key={opt.value} value={opt.value}>
                        {opt.label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
              <div className="flex flex-col gap-1.5">
                <Label htmlFor="payment-kind" className="text-xs text-admin-fg-muted">
                  Kind
                </Label>
                <Select value={kindFilter} onValueChange={changeKindFilter}>
                  <SelectTrigger id="payment-kind" className="w-full sm:w-[200px]">
                    <SelectValue placeholder="Kind" />
                  </SelectTrigger>
                  <SelectContent>
                    {KIND_FILTERS.map((opt) => (
                      <SelectItem key={opt.value} value={opt.value}>
                        {opt.label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
              <div className="flex flex-col gap-1.5">
                <Label htmlFor="payment-source" className="text-xs text-admin-fg-muted">
                  Source
                </Label>
                <Select value={sourceFilter} onValueChange={(value) => changeFilter(setSourceFilter, value)}>
                  <SelectTrigger id="payment-source" className="w-full sm:w-[160px]">
                    <SelectValue placeholder="Source" />
                  </SelectTrigger>
                  <SelectContent>
                    {SOURCE_FILTERS.map((opt) => (
                      <SelectItem key={opt.value} value={opt.value}>
                        {opt.label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
              <div className="flex flex-col gap-1.5">
                <Label htmlFor="payment-method" className="text-xs text-admin-fg-muted">
                  Method
                </Label>
                <Select value={methodFilter} onValueChange={(value) => changeFilter(setMethodFilter, value)}>
                  <SelectTrigger id="payment-method" className="w-full sm:w-[220px]">
                    <SelectValue placeholder="Method" />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value="__all">All methods</SelectItem>
                    {paymentMethods.map((method) => (
                      <SelectItem key={method.key} value={method.key}>
                        {method.label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              </div>
              <Input
                type="date"
                label="From"
                value={fromFilter}
                max={toFilter || undefined}
                onChange={(e) => changeFilter(setFromFilter, e.target.value)}
                wrapperClassName="w-full sm:w-[160px]"
              />
              <Input
                type="date"
                label="To"
                value={toFilter}
                min={fromFilter || undefined}
                onChange={(e) => changeFilter(setToFilter, e.target.value)}
                wrapperClassName="w-full sm:w-[160px]"
              />
              <Input
                type="search"
                label="Product"
                value={productInput}
                placeholder="Name or code"
                onChange={(e) => setProductInput(e.target.value)}
                wrapperClassName="w-full sm:w-[200px]"
              />
            </div>
          ) : null}
        </div>
      }
      footer={
        tab === 'proofs' ? (
          <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 text-sm text-admin-fg-muted">
            <span>
              {total === 0 ? 'No proofs match this filter.' : `Showing ${firstOnPage}–${lastOnPage} of ${total}`}
            </span>
            <div className="flex items-center gap-2">
              <Button
                variant="outline"
                size="sm"
                disabled={page <= 1 || loading}
                onClick={() => setPage((p) => Math.max(1, p - 1))}
                startIcon={<ChevronLeft className="h-4 w-4" />}
              >
                Previous
              </Button>
              <span className="tabular-nums">
                Page {page} of {pageCount}
              </span>
              <Button
                variant="outline"
                size="sm"
                disabled={page >= pageCount || loading}
                onClick={() => setPage((p) => p + 1)}
                endIcon={<ChevronRight className="h-4 w-4" />}
              >
                Next
              </Button>
            </div>
          </div>
        ) : null
      }
    >
      {tab === 'proofs' ? (
        <>
          <div className="hidden md:block">
            <DataTable
              columns={proofColumns}
              data={rows}
              loading={loading}
              // The server owns paging — a second client-side pager over the current
              // page would silently hide the rest of the result set.
              enablePagination={false}
              emptyMessage="No payment proofs match this filter."
              searchPlaceholder="Search this page…"
            />
          </div>
          {/* Phones: a card list (the wide table needs a horizontal scroll), same rows, same actions. */}
          <div className="p-3 md:hidden">
            <ProofQueueCards
              rows={rows}
              loading={loading}
              emptyMessage="No payment proofs match this filter."
              onReview={setReviewRow}
              renderActions={(row) => renderRowActions(row, true)}
            />
          </div>
        </>
      ) : tab === 'orders' ? (
        <LandingOrdersTab initialSearch={searchParams.get('q') ?? undefined} />
      ) : tab === 'tutorbook' ? (
        <TutorBookDeliveryTab onCountChange={setTutorBookOwed} />
      ) : (
        <DataTable
          columns={fulfilmentColumns}
          data={fulfilment}
          loading={fulfilmentLoading}
          emptyMessage="Nothing is waiting for hand-over."
          searchPlaceholder="Search the queue…"
        />
      )}

      <Dialog
        open={decision !== null}
        onOpenChange={(open) => {
          if (!open) {
            setDecision(null);
            setNotes('');
          }
        }}
      >
        <DialogContent>
          <DialogHeader>
            <DialogTitle>{dialogCopy?.title}</DialogTitle>
            <DialogDescription>{dialogCopy?.description}</DialogDescription>
          </DialogHeader>
          <Textarea
            value={notes}
            onChange={(e) => setNotes(e.target.value)}
            placeholder={dialogCopy?.placeholder}
            rows={3}
          />
          <DialogFooter>
            <Button
              variant="ghost"
              onClick={() => {
                setDecision(null);
                setNotes('');
              }}
            >
              Cancel
            </Button>
            <Button
              variant={dialogCopy?.variant ?? 'primary'}
              onClick={handleConfirmDecision}
              disabled={submitting}
            >
              {submitting ? 'Working…' : dialogCopy?.confirm}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      {/* The payment review screen: proof, method + receiving account, every item, amount, ids and the decision buttons. */}
      <ProofReviewPanel
        row={reviewRow}
        onClose={() => setReviewRow(null)}
        onApprove={setApproveRow}
        onReject={setRejectRow}
        onWaive={(row) => {
          setDecision({ kind: 'waive', row });
          setNotes('');
        }}
        onSetStatus={handleSetStatus}
        onReopen={handleReopen}
      />
      <ProofApproveDialog row={approveRow} onClose={() => setApproveRow(null)} onApproved={(updated) => void handleDecisionApplied(updated)} />
      <ProofRejectDialog row={rejectRow} onClose={() => setRejectRow(null)} onRejected={(updated) => void handleDecisionApplied(updated)} />

      <Dialog open={fulfilmentDetails !== null} onOpenChange={(open) => !open && setFulfilmentDetails(null)}>
        <DialogContent className="max-w-xl">
          <DialogHeader>
            <DialogTitle>Verified payment details</DialogTitle>
            <DialogDescription>
              Inspect the authoritative paid order before releasing its entitlement.
            </DialogDescription>
          </DialogHeader>
          {fulfilmentDetails ? (
            <dl className="grid grid-cols-1 gap-x-6 gap-y-4 text-sm sm:grid-cols-2">
              {[
                ['Candidate', fulfilmentDetails.displayName || fulfilmentDetails.userId],
                ['Email', fulfilmentDetails.email || 'No email'],
                ['Product', fulfilmentDetails.planName],
                ['Order ID', fulfilmentDetails.orderId || 'None'],
                ['Payment status', titleise(fulfilmentDetails.paymentStatus)],
                ['Fulfilment status', titleise(fulfilmentDetails.fulfilmentStatus)],
                [
                  'Amount',
                  fulfilmentDetails.amount != null
                    ? `${fulfilmentDetails.currency || ''} ${fulfilmentDetails.amount.toFixed(2)}`.trim()
                    : 'Not recorded',
                ],
                ['Provider', fulfilmentDetails.gateway || fulfilmentDetails.paymentMethod || 'Not recorded'],
                ['Transaction reference', fulfilmentDetails.transactionId || 'None'],
                ['Paid at', fulfilmentDetails.paidAt ? new Date(fulfilmentDetails.paidAt).toLocaleString() : 'Not recorded'],
                ['Delivery', DELIVERY_LABELS[fulfilmentDetails.deliveryMethod] ?? titleise(fulfilmentDetails.deliveryMethod)],
                ['Subscription', fulfilmentDetails.subscriptionId],
              ].map(([label, value]) => (
                <div key={label}>
                  <dt className="text-xs font-medium uppercase tracking-wide text-admin-fg-muted">{label}</dt>
                  <dd className="mt-1 break-words font-medium text-admin-fg-strong">{value}</dd>
                </div>
              ))}
            </dl>
          ) : null}
          <DialogFooter>
            <Button variant="ghost" onClick={() => setFulfilmentDetails(null)}>Close</Button>
            <Button
              onClick={() => {
                if (!fulfilmentDetails) return;
                setDecision({ kind: 'fulfil', row: fulfilmentDetails });
                setFulfilmentDetails(null);
              }}
              startIcon={<PackageCheck className="h-4 w-4" />}
            >
              {fulfilmentDetails?.externalOnly ? 'Mark delivered' : 'Fulfil & activate'}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

      <InvoiceEvidenceDrawer
        target={invoiceEvidenceTarget}
        evidence={invoiceEvidence}
        status={invoiceEvidenceStatus}
        downloadingInvoiceId={downloadingInvoiceId}
        onClose={closeInvoiceEvidence}
        onDownload={(invoiceId) => void handleDownloadInvoiceById(invoiceId)}
      />
    </AdminTableLayout>
  );
}
