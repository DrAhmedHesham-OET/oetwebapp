'use client';

import { useCallback, useEffect, useMemo, useState, useRef } from 'react';
import { useSearchParams } from 'next/navigation';
import type { ColumnDef } from '@tanstack/react-table';
import {
  AlertTriangle,
  Check,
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
  ShieldOff,
  X,
} from 'lucide-react';

import { AdminTableLayout } from '@/components/admin/layout/admin-table-layout';
import { Badge, type BadgeProps } from '@/components/admin/ui/badge';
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
import { cn } from '@/lib/utils';
import { refreshAdminAlerts } from '@/hooks/use-admin-alerts';
import {
  InvoiceEvidenceDrawer,
  type InvoiceEvidenceStatus,
  type InvoiceEvidenceTarget,
} from '@/components/admin/billing/invoice-evidence-drawer';
import { downloadAdminBillingInvoice, getAdminBillingInvoiceEvidenceData } from '@/lib/admin';
import type { AdminBillingInvoiceEvidence } from '@/lib/types/admin';
import {
  listAdminManualPayments,
  approveManualPayment,
  rejectManualPayment,
  setManualPaymentStatus,
  waiveManualPaymentProof,
  reopenManualPayment,
  getManualPaymentProofBlob,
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
  { value: 'needs_review', label: 'Pending — needs review' },
  { value: 'approved', label: 'Verified — approved' },
  { value: 'paid', label: 'Verified — paid' },
  { value: 'processing', label: 'Processing' },
  { value: 'rejected', label: 'Rejected' },
  { value: 'cancelled', label: 'Cancelled' },
];

const KIND_FILTERS = [
  { value: '__all', label: 'All kinds' },
  { value: 'learner_upload', label: 'Learner upload' },
  { value: 'gateway_receipt', label: 'Gateway receipt' },
];

const STATUS_DISPLAY: Record<string, { label: string; variant: BadgeProps['variant']; note?: string }> = {
  pending: { label: 'Pending', variant: 'warning' },
  needs_review: { label: 'Pending', variant: 'warning', note: 'needs review' },
  approved: { label: 'Verified', variant: 'success' },
  paid: { label: 'Verified', variant: 'success', note: 'gateway paid' },
  // A transient claim state written while the approve/fulfil action runs. Normally it
  // resolves within seconds; if a request crashed mid-flight the row stays here — the
  // note and the row-level Reopen action (allowed by the backend) are the recovery path.
  processing: { label: 'Processing', variant: 'info', note: 'in progress — stuck? use Reopen' },
  rejected: { label: 'Rejected', variant: 'danger' },
  cancelled: { label: 'Cancelled', variant: 'muted' },
};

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

interface ProofView {
  candidate: string;
  url: string;
  type: string;
}

type Tab = 'proofs' | 'fulfilment' | 'tutorbook';

type Decision =
  | { kind: 'approve' | 'reject'; row: ManualPaymentDto }
  | { kind: 'waive'; row: ManualPaymentDto }
  | { kind: 'fulfil'; row: PendingFulfilmentDto };

export default function AdminPaymentProofsPage() {
  const searchParams = useSearchParams();
  // The Admin Home alert links here with ?tab=fulfilment: open that tab on the first paint, not after an effect.
  const [tab, setTab] = useState<Tab>(() => {
    const initial = searchParams.get('tab');
    return initial === 'fulfilment' || initial === 'tutorbook' ? initial : 'proofs';
  });
  const [tutorBookOwed, setTutorBookOwed] = useState(0);
  const [highlightId, setHighlightId] = useState<string | null>(null);

  // Deep link: /admin/billing/orders?view=orders&tab=fulfilment&subscriptionId=... or ?tab=proofs&paymentId=...
  useEffect(() => {
    const qpTab = searchParams.get('tab');
    if (qpTab === 'fulfilment' || qpTab === 'proofs' || qpTab === 'tutorbook') setTab(qpTab);
    const subId = searchParams.get('subscriptionId') ?? searchParams.get('paymentId') ?? searchParams.get('id');
    if (subId) setHighlightId(subId);
  }, [searchParams]);

  const [statusFilter, setStatusFilter] = useState('pending');
  const [kindFilter, setKindFilter] = useState('__all');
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
  const [proofLoadingId, setProofLoadingId] = useState<string | null>(null);
  const [proofView, setProofView] = useState<ProofView | null>(null);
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
  }, [statusFilter, kindFilter, page]);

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

  // Revoke the object URL when the proof dialog unmounts.
  useEffect(() => {
    return () => {
      if (proofView) URL.revokeObjectURL(proofView.url);
    };
  }, [proofView]);

  function changeStatusFilter(value: string) {
    setStatusFilter(value);
    setPage(1);
  }

  function changeKindFilter(value: string) {
    setKindFilter(value);
    setPage(1);
  }

  async function handleSetStatus(row: ManualPaymentDto, status: 'pending' | 'needs_review') {
    try {
      await setManualPaymentStatus(row.id, status);
      toast.success(status === 'needs_review' ? 'Flagged as needs review.' : 'Moved back to pending.');
      await loadProofs();
      refreshAdminAlerts();
    } catch (err: any) {
      toast.error(err?.userMessage ?? err?.message ?? 'Action failed.');
    }
  }

  async function handleReopen(row: ManualPaymentDto) {
    try {
      await reopenManualPayment(row.id);
      toast.success('Reopened — the proof is pending again.');
      await loadProofs();
      refreshAdminAlerts();
    } catch (err: any) {
      toast.error(err?.userMessage ?? err?.message ?? 'Action failed.');
    }
  }

  async function performDecision(active: Decision, submittedNotes: string) {
    switch (active.kind) {
      case 'approve':
        await approveManualPayment(active.row.id, submittedNotes || undefined);
        toast.success('Approved.');
        await Promise.all([loadProofs(), loadFulfilment()]);
        break;
      case 'reject':
        await rejectManualPayment(active.row.id, submittedNotes || 'Rejected.');
        toast.success('Rejected.');
        await Promise.all([loadProofs(), loadFulfilment()]);
        break;
      case 'waive':
        await waiveManualPaymentProof(active.row.id, submittedNotes.trim());
        toast.success('Proof requirement waived.');
        await Promise.all([loadProofs(), loadFulfilment()]);
        break;
      case 'fulfil': {
        const result = await markSubscriptionFulfilled(active.row.subscriptionId, submittedNotes || undefined);
        toast.success(
          result.webAccessReleased
            ? 'Marked fulfilled — configured platform access released.'
            : 'Marked delivered — no platform access released.',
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
      toast.error(err?.userMessage ?? err?.message ?? 'Action failed.');
    } finally {
      setSubmitting(false);
    }
  }

  async function handleViewProof(row: ManualPaymentDto) {
    setProofLoadingId(row.id);
    try {
      const blob = await getManualPaymentProofBlob(row.id);
      const url = URL.createObjectURL(blob);
      setProofView({ candidate: row.candidateFullName || row.userId, url, type: blob.type });
    } catch (err: any) {
      toast.error(err?.userMessage ?? err?.message ?? 'Could not load proof.');
    } finally {
      setProofLoadingId(null);
    }
  }

  function closeProof() {
    setProofView((current) => {
      if (current) URL.revokeObjectURL(current.url);
      return null;
    });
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
          onClick={() => void handleViewProof(row)}
          disabled={proofLoadingId === row.id}
          startIcon={<Eye className="h-4 w-4" />}
        >
          {proofLoadingId === row.id ? 'Loading…' : 'View'}
        </Button>
      );
    }
    if (row.proofWaivedAt) {
      return <span className="text-xs text-admin-fg-muted">Waived — no file</span>;
    }
    return (
      <span className="inline-flex items-center gap-1 text-xs text-admin-fg-muted">
        <FileX2 className="h-3.5 w-3.5" /> None
      </span>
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
      id: 'candidate',
      header: 'Candidate',
      cell: ({ row }) => (
        <div>
          <p className="font-medium text-admin-fg-strong">{row.original.candidateFullName || '-'}</p>
          <p className="text-xs text-admin-fg-muted">{row.original.candidateEmail || '-'}</p>
          <p className="text-xs text-admin-fg-muted">{row.original.candidateWhatsApp || '-'}</p>
        </div>
      ),
    },
    {
      id: 'course',
      header: 'Course',
      cell: ({ row }) => (
        <div>
          <p className="font-medium text-admin-fg-strong">{row.original.courseName || '-'}</p>
          <p className="text-xs text-admin-fg-muted">{titleise(row.original.paymentCategory || '-')}</p>
        </div>
      ),
    },
    {
      id: 'profession',
      header: 'Profession',
      cell: ({ row }) =>
        row.original.professionId ? (
          <span className="text-sm">{titleise(row.original.professionId)}</span>
        ) : (
          <span className="text-xs text-admin-fg-muted">-</span>
        ),
    },
    {
      id: 'amount',
      header: 'Amount',
      cell: ({ row }) => `${row.original.amountAmount.toFixed(2)} ${row.original.currency}`,
    },
    {
      id: 'method',
      header: 'Method',
      cell: ({ row }) => titleise(row.original.method),
    },
    {
      id: 'gateway',
      header: 'Gateway',
      cell: ({ row }) =>
        row.original.gateway ? (
          <span className="text-sm">{titleise(row.original.gateway)}</span>
        ) : (
          <span className="text-xs text-admin-fg-muted">-</span>
        ),
    },
    {
      id: 'reference',
      header: 'Reference',
      cell: ({ row }) => row.original.reference || '-',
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
          <span className="text-xs text-admin-fg-muted">-</span>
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
        return (
          <div>
            <Badge variant={display.variant}>{display.label}</Badge>
            {display.note ? <p className="mt-1 text-xs text-admin-fg-muted">{display.note}</p> : null}
          </div>
        );
      },
    },
    {
      id: 'actions',
      header: '',
      enableSorting: false,
      enableHiding: false,
      cell: ({ row }) => {
        const r = row.original;
        const evidenceActions = r.accessGrantedSubscriptionId ? (
          <>
            <Button
              variant="ghost"
              size="sm"
              onClick={() => void handleSeeEvidence(r.accessGrantedSubscriptionId!, r.candidateFullName || r.userId, r.courseName)}
              aria-label="See evidence"
              title="See invoice evidence"
            >
              <FileText className="h-4 w-4 text-admin-fg-muted" />
            </Button>
            <Button
              variant="ghost"
              size="sm"
              disabled={downloadingInvoiceId !== null}
              onClick={() => void handleDownloadInvoicePdf(r.accessGrantedSubscriptionId!)}
              aria-label="Download invoice PDF"
              title="Download invoice PDF"
            >
              <Download className="h-4 w-4 text-admin-fg-muted" />
            </Button>
          </>
        ) : null;

        if (r.status === 'rejected') {
          return (
            <div className="flex items-center gap-1">
              {evidenceActions}
              <Button
                variant="ghost"
                size="sm"
                onClick={() => void handleReopen(r)}
                startIcon={<RotateCcw className="h-4 w-4" />}
                title="Reopen — move back to pending"
              >
                Reopen
              </Button>
            </div>
          );
        }
        // "processing" is a transient claim written while an approve/fulfil action runs.
        // If a request crashed mid-flight the row stays here with no other path out, so
        // offer the same Reopen the backend allows (processing → pending).
        if (r.status === 'processing') {
          return (
            <div className="flex items-center gap-1">
              {evidenceActions}
              <Button
                variant="ghost"
                size="sm"
                onClick={() => void handleReopen(r)}
                startIcon={<RotateCcw className="h-4 w-4" />}
                title="Stuck in processing? Reopen — move back to pending"
              >
                Reopen
              </Button>
            </div>
          );
        }
        if (!isOpen(r.status)) {
          return evidenceActions ? <div className="flex items-center gap-1">{evidenceActions}</div> : null;
        }
        return (
          <div className="flex items-center gap-1">
            {evidenceActions}
            <Button
              variant="ghost"
              size="sm"
              onClick={() => {
                setDecision({ kind: 'approve', row: r });
                setNotes('');
              }}
              aria-label="Approve"
              title="Approve & activate access"
            >
              <Check className="h-4 w-4 text-[var(--admin-success)]" />
            </Button>
            <Button
              variant="ghost"
              size="sm"
              onClick={() => {
                setDecision({ kind: 'reject', row: r });
                setNotes('');
              }}
              aria-label="Reject"
              title="Reject"
            >
              <X className="h-4 w-4 text-[var(--admin-danger)]" />
            </Button>
            {r.status === 'pending' ? (
              <Button
                variant="ghost"
                size="sm"
                onClick={() => void handleSetStatus(r, 'needs_review')}
                aria-label="Needs review"
                title="Flag as needs review"
              >
                <AlertTriangle className="h-4 w-4 text-[var(--admin-warning)]" />
              </Button>
            ) : (
              <Button
                variant="ghost"
                size="sm"
                onClick={() => void handleSetStatus(r, 'pending')}
                aria-label="Mark pending"
                title="Move back to pending"
              >
                <Clock className="h-4 w-4 text-admin-fg-muted" />
              </Button>
            )}
            {r.kind === 'learner_upload' && !r.hasProof && !r.proofWaivedAt ? (
              <Button
                variant="ghost"
                size="sm"
                onClick={() => {
                  setDecision({ kind: 'waive', row: r });
                  setNotes('');
                }}
                aria-label="Waive proof"
                title="Waive the upload requirement"
              >
                <ShieldOff className="h-4 w-4 text-admin-fg-muted" />
              </Button>
            ) : null}
          </div>
        );
      },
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
            <p className="font-medium text-admin-fg-strong">{row.original.displayName || '-'}</p>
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
          <p className="text-admin-fg-muted">{row.original.paymentMethod ?? row.original.gateway ?? '—'}</p>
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
      case 'approve':
        return {
          title: 'Approve payment',
          description: 'This will grant access to the learner. Confirm the proof and amount match before approving.',
          placeholder: 'Optional notes',
          confirm: 'Approve',
          variant: 'primary' as const,
        };
      case 'reject':
        return {
          title: 'Reject payment',
          description: 'This will close the request. The learner is notified with your reason. You can reopen it afterwards if this was a mis-click.',
          placeholder: 'Reason for rejection (required)',
          confirm: 'Reject',
          variant: 'destructive' as const,
        };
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
    { value: 'proofs', label: 'Payment proofs' },
    { value: 'fulfilment', label: 'Pending fulfilment', count: fulfilment.length },
    { value: 'tutorbook', label: 'TutorBook deliveries', count: tutorBookOwed },
  ];

  return (
    <AdminTableLayout
      title="Pending Payment Approvals & Proofs"
      description="Review and act on pending candidate payments. Verify candidate, package, amount, method, and proof/gateway transaction record to approve or reject access."
      breadcrumbs={[
        { label: 'Admin', href: '/admin' },
        { label: 'Billing', href: '/admin/billing' },
        { label: 'Pending Payment Approvals' },
      ]}
      actions={
        <Button
          variant="ghost"
          onClick={() => void Promise.all([loadProofs(), loadFulfilment()])}
          startIcon={<RefreshCw className="h-4 w-4" />}
        >
          Refresh
        </Button>
      }
      banner={
        <div className="flex flex-col gap-3">
          {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
          <div
            role="tablist"
            aria-label="Payment proof views"
            className="flex w-fit gap-1 rounded-lg border border-admin-border bg-admin-bg-subtle p-1"
          >
            {tabs.map((t) => (
              <button
                key={t.value}
                type="button"
                role="tab"
                aria-selected={tab === t.value}
                onClick={() => setTab(t.value)}
                className={cn(
                  'inline-flex items-center gap-2 rounded-md px-3 py-1.5 text-sm font-medium transition-colors',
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
            <div className="flex flex-col gap-3 sm:flex-row sm:items-end sm:gap-4">
              <div className="flex flex-col gap-1.5">
                <Label htmlFor="payment-status" className="text-xs text-admin-fg-muted">
                  Status
                </Label>
                <Select value={statusFilter} onValueChange={changeStatusFilter}>
                  <SelectTrigger id="payment-status" className="w-[220px]">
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
                  <SelectTrigger id="payment-kind" className="w-[200px]">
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
            </div>
          ) : null}
        </div>
      }
      footer={
        tab === 'proofs' ? (
          <div className="flex items-center justify-between gap-4 text-sm text-admin-fg-muted">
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

      <Dialog open={proofView !== null} onOpenChange={(open) => !open && closeProof()}>
        <DialogContent className="max-w-2xl">
          <DialogHeader>
            <DialogTitle>Payment proof</DialogTitle>
            <DialogDescription>{proofView?.candidate}</DialogDescription>
          </DialogHeader>
          {proofView ? (
            proofView.type === 'application/pdf' ? (
              <div className="space-y-2">
                <iframe title="Payment proof" src={proofView.url} className="h-[60vh] w-full rounded-md border border-admin-border" />
                <a href={proofView.url} target="_blank" rel="noreferrer" className="text-sm font-medium text-admin-primary hover:underline">
                  Open in new tab
                </a>
              </div>
            ) : proofView.type.startsWith('image/') ? (
              // eslint-disable-next-line @next/next/no-img-element
              <img src={proofView.url} alt="Payment proof" className="max-h-[60vh] w-full rounded-md border border-admin-border object-contain" />
            ) : (
              <a href={proofView.url} download className="text-sm font-medium text-admin-primary hover:underline">
                Download proof file
              </a>
            )
          ) : null}
          <DialogFooter className="flex items-center justify-between sm:justify-between">
            {proofView?.url ? (
              <Button asChild variant="outline" size="sm">
                <a href={proofView.url} download={`payment-proof-${proofView.candidate || 'file'}`} target="_blank" rel="noreferrer">
                  Download proof
                </a>
              </Button>
            ) : <div />}
            <Button variant="ghost" size="sm" onClick={closeProof}>
              Close
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>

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
                ['Email', fulfilmentDetails.email || '-'],
                ['Product', fulfilmentDetails.planName],
                ['Order ID', fulfilmentDetails.orderId || '-'],
                ['Payment status', titleise(fulfilmentDetails.paymentStatus)],
                ['Fulfilment status', titleise(fulfilmentDetails.fulfilmentStatus)],
                [
                  'Amount',
                  fulfilmentDetails.amount != null
                    ? `${fulfilmentDetails.currency || ''} ${fulfilmentDetails.amount.toFixed(2)}`.trim()
                    : '-',
                ],
                ['Provider', fulfilmentDetails.gateway || fulfilmentDetails.paymentMethod || '-'],
                ['Transaction reference', fulfilmentDetails.transactionId || '-'],
                ['Paid at', fulfilmentDetails.paidAt ? new Date(fulfilmentDetails.paidAt).toLocaleString() : '-'],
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
