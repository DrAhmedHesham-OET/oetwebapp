'use client';

import { type Dispatch, type SetStateAction, useEffect, useMemo, useRef, useState } from 'react';
import { InvoiceEvidenceDrawer, type InvoiceEvidenceTarget } from '@/components/admin/billing/invoice-evidence-drawer';
import Link from 'next/link';
import { Activity, AlertTriangle, CreditCard, DollarSign, Download, FileSearch, FileText, History as HistoryIcon, Package, Receipt, Search, Ticket, Trash2, Users } from 'lucide-react';
import { AdminRoutePanel, AdminRouteWorkspace } from '@/components/domain/admin-route-surface';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { DataTable, type Column } from '@/components/ui/data-table';
import { FilterBar, type FilterGroup } from '@/components/ui/filter-bar';
import { Pagination } from '@/components/ui/pagination';
import { InlineAlert, Toast } from '@/components/ui/alert';
import { Checkbox, Input, Select, Textarea } from '@/components/ui/form-controls';
import { Drawer, Modal } from '@/components/ui/modal';
import { AdminOperationsLayout, KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { Button } from '@/components/admin/ui/button';
import { Badge } from '@/components/admin/ui/badge';
import { KpiTile, type KpiTone } from '@/components/admin/ui/kpi-tile';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { ContentScopePanel } from '@/components/domain/ContentScopePanel';
import { BillingConfirmDialog } from '@/components/admin/billing/confirm-dialog';
import { BillingConflictBanner, isConflictError } from '@/components/admin/billing/conflict-banner';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { filterCatalogVersionSummary } from '@/components/admin/billing/version-drawer-fields';
import { invoiceStatusBadge } from '@/components/admin/billing/invoice-status';
import {
  createAdminBillingAddOn,
  createAdminBillingCoupon,
  createAdminBillingPlan,
  deleteAdminBillingAddOn,
  deleteAdminBillingPlan,
  updateAdminBillingAddOn,
  updateAdminBillingCoupon,
  updateAdminBillingPlan,
  adminCreateSubscription,
  adminChangeSubscriptionPlan,
  adminExtendSubscription,
  adminCancelSubscription,
  adminReactivateSubscription,
  adminSetSubscriptionStatus,
  adminApproveSubscriptionFreeze,
  adminRejectSubscriptionFreeze,
  adminFreezeSubscription,
  adminResumeSubscription,
} from '@/lib/api';
import { adminAdjustSubscriptionEntitlements } from '@/lib/admin-subscription-entitlements';
import { parseBillingPrice } from '@/lib/api/admin-users';
import {
  fetchProfessionCatalog,
  professionCatalogOptions,
  PROFESSION_CATALOG_FALLBACK,
  type ProfessionCatalogEntry,
} from '@/lib/api/professions';
import { listAdminPaymentGateways, type AdminPaymentGatewayDto } from '@/lib/api/billing-expansion';
import {
  getAdminBillingAddOnData,
  getAdminBillingAddOnVersionHistoryData,
  getAdminBillingCouponData,
  getAdminBillingCouponRedemptionData,
  getAdminBillingCouponVersionHistoryData,
  getAdminBillingInvoiceEvidenceData,
  downloadAdminBillingInvoice,
  getAdminBillingInvoiceData,
  getAdminBillingPaymentTransactionData,
  getAdminBillingPlanData,
  getAdminBillingPlanVersionHistoryData,
  getAdminBillingProviderLifecycleSignalsData,
  getAdminBillingSubscriptionData,
} from '@/lib/admin';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import type {
  AdminBillingAddOn,
  AdminBillingCatalogVersionHistory,
  AdminBillingCoupon,
  AdminBillingCouponRedemption,
  AdminBillingEntitlementDiagnostics,
  AdminBillingInvoice,
  AdminBillingInvoiceEvidence,
  AdminBillingPaymentTransaction,
  AdminBillingProviderLifecycleSignal,
  AdminBillingProviderLifecycleSignalsSummary,
  AdminBillingPlan,
  AdminBillingSubscription,
} from '@/lib/types/admin';
import { BulkActionBar } from '@/components/ui/bulk-action-bar';
import type { PageStatus, ToastState, CatalogHistoryTarget, CatalogVersionMetadata, BillingPlanFormState, BillingAddOnFormState, BillingCouponFormState } from './billing-page-types';
import { defaultPlanForm, defaultAddOnForm, defaultCouponForm, emptyProviderLifecycleSummary, formatCurrency, fromLocalDateTimeValue, toOptionalNumber, toNumber, loadEntitlementDiagnostics, formatSummaryValue, formatDateTime, paymentStatusVariant, paymentTypeLabel, paymentProductLabel, providerSignalStatusVariant, providerSignalVerificationVariant, providerSignalCorrelationVariant, providerSignalCategoryVariant, labelSummaryKey, jsonList, jsonLineList, safeJsonObject, normalizedCode, toPlanForm, toAddOnForm, toCouponForm, FALLBACK_GATEWAY_OPTIONS } from './billing-page-helpers';

function renderCatalogVersionMeta(item: CatalogVersionMetadata) {
  const versionCount = item.versionCount ?? 0;
  if (versionCount <= 0) return null;

  return (
    <div className="flex flex-wrap items-center gap-1.5">
      <Badge variant="info">v{item.activeVersionNumber ?? item.latestVersionNumber ?? versionCount}</Badge>
      <span className="text-xs text-muted">{versionCount} {versionCount === 1 ? 'version' : 'versions'}</span>
    </div>
  );
}


function renderLinkedLocalIds(signal: AdminBillingProviderLifecycleSignal) {
  const groups = [
    { label: 'Payments', values: signal.linkedLocalIds.paymentTransactionIds },
    { label: 'Invoices', values: signal.linkedLocalIds.invoiceIds },
    { label: 'Quotes', values: signal.linkedLocalIds.quoteIds },
    { label: 'Subscriptions', values: signal.linkedLocalIds.subscriptionIds },
    { label: 'Events', values: signal.linkedLocalIds.billingEventIds },
  ].filter((group) => group.values.length > 0);

  if (groups.length === 0) {
    return <span className="text-muted">No local evidence</span>;
  }

  return (
    <div className="max-w-[320px] space-y-1">
      {groups.map((group) => (
        <p key={group.label} className="break-words text-xs text-muted">
          <span className="font-semibold text-admin-fg-strong">{group.label}:</span> {group.values.join(', ')}
        </p>
      ))}
    </div>
  );
}



export default function BillingPage() {
  const { isAuthenticated, role } = useAdminAuth();
  const { user } = useAuth();
  const canReadBilling = hasPermission(user?.adminPermissions, AdminPermission.BillingRead, AdminPermission.BillingWrite);
  const canWriteCatalog = hasPermission(user?.adminPermissions, AdminPermission.BillingWrite, AdminPermission.BillingCatalogWrite);
  const canWriteSubscriptions = hasPermission(user?.adminPermissions, AdminPermission.BillingWrite, AdminPermission.BillingSubscriptionWrite);
  const [pageStatus, setPageStatus] = useState<PageStatus>('loading');
  const [retryNonce, setRetryNonce] = useState(0);
  const [planFilters, setPlanFilters] = useState<Record<string, string[]>>({ status: [] });
  const [addOnFilters, setAddOnFilters] = useState<Record<string, string[]>>({ status: [] });
  const [couponFilters, setCouponFilters] = useState<Record<string, string[]>>({ status: [] });
  const [subscriptionFilters, setSubscriptionFilters] = useState<Record<string, string[]>>({ status: [] });
  const [redemptionFilters, setRedemptionFilters] = useState<Record<string, string[]>>({ status: [] });
  const [invoiceFilters, setInvoiceFilters] = useState<Record<string, string[]>>({ status: [] });
  const [paymentFilters, setPaymentFilters] = useState<Record<string, string[]>>({ status: [], gateway: [], transactionType: [] });
  const [providerSignalFilters, setProviderSignalFilters] = useState<Record<string, string[]>>({ category: [], gateway: [], processingStatus: [], verificationStatus: [] });
  const [subscriptionSearch, setSubscriptionSearch] = useState('');
  const [redemptionSearch, setRedemptionSearch] = useState('');
  const [invoiceSearch, setInvoiceSearch] = useState('');
  const [paymentSearch, setPaymentSearch] = useState('');
  const [providerSignalSearch, setProviderSignalSearch] = useState('');
  const [paymentPage, setPaymentPage] = useState(1);
  const [paymentPageSize, setPaymentPageSize] = useState(50);
  const [paymentTotal, setPaymentTotal] = useState(0);
  const [providerSignalPage, setProviderSignalPage] = useState(1);
  const [providerSignalPageSize, setProviderSignalPageSize] = useState(20);
  const [providerSignalTotal, setProviderSignalTotal] = useState(0);
  const [providerSignalStatus, setProviderSignalStatus] = useState<PageStatus>('loading');
  const [providerSignalSummary, setProviderSignalSummary] = useState<AdminBillingProviderLifecycleSignalsSummary>(emptyProviderLifecycleSummary);
  const [plans, setPlans] = useState<AdminBillingPlan[]>([]);
  const [addOns, setAddOns] = useState<AdminBillingAddOn[]>([]);
  const [coupons, setCoupons] = useState<AdminBillingCoupon[]>([]);
  const [subscriptions, setSubscriptions] = useState<AdminBillingSubscription[]>([]);
  const [redemptions, setRedemptions] = useState<AdminBillingCouponRedemption[]>([]);
  const [invoices, setInvoices] = useState<AdminBillingInvoice[]>([]);
  const [paymentTransactions, setPaymentTransactions] = useState<AdminBillingPaymentTransaction[]>([]);
  const [providerSignals, setProviderSignals] = useState<AdminBillingProviderLifecycleSignal[]>([]);
  const [entitlementDiagnostics, setEntitlementDiagnostics] = useState<AdminBillingEntitlementDiagnostics | null>(null);
  const [entitlementDiagnosticsStatus, setEntitlementDiagnosticsStatus] = useState<PageStatus>('loading');
  const [isPlanModalOpen, setIsPlanModalOpen] = useState(false);
  const [isAddOnModalOpen, setIsAddOnModalOpen] = useState(false);
  const [isCouponModalOpen, setIsCouponModalOpen] = useState(false);
  const [planForm, setPlanForm] = useState<BillingPlanFormState>(defaultPlanForm);
  const [addOnForm, setAddOnForm] = useState<BillingAddOnFormState>(defaultAddOnForm);
  const [couponForm, setCouponForm] = useState<BillingCouponFormState>(defaultCouponForm);
  const [isSavingPlan, setIsSavingPlan] = useState(false);
  const [isSavingAddOn, setIsSavingAddOn] = useState(false);
  const [isSavingCoupon, setIsSavingCoupon] = useState(false);
  const [editingPlanId, setEditingPlanId] = useState<string | null>(null);
  // Code of the plan just created here; drives the "linked to Subscriptions & Packages" notice.
  const [linkedPlanCode, setLinkedPlanCode] = useState<string | null>(null);
  const [editingAddOnId, setEditingAddOnId] = useState<string | null>(null);
  const [editingCouponId, setEditingCouponId] = useState<string | null>(null);
  const [catalogHistoryTarget, setCatalogHistoryTarget] = useState<CatalogHistoryTarget | null>(null);
  const [catalogHistory, setCatalogHistory] = useState<AdminBillingCatalogVersionHistory | null>(null);
  const [catalogHistoryStatus, setCatalogHistoryStatus] = useState<PageStatus>('empty');
  const catalogHistoryRequestRef = useRef(0);
  const [invoiceEvidenceTarget, setInvoiceEvidenceTarget] = useState<InvoiceEvidenceTarget | null>(null);
  const [invoiceEvidence, setInvoiceEvidence] = useState<AdminBillingInvoiceEvidence | null>(null);
  const [invoiceEvidenceStatus, setInvoiceEvidenceStatus] = useState<PageStatus>('empty');
  const invoiceEvidenceRequestRef = useRef(0);
  const [downloadingInvoiceId, setDownloadingInvoiceId] = useState<string | null>(null);
  const [toast, setToast] = useState<ToastState>(null);
  const [professionCatalog, setProfessionCatalog] = useState<ProfessionCatalogEntry[]>(PROFESSION_CATALOG_FALLBACK);
  const [paymentGatewayCatalog, setPaymentGatewayCatalog] = useState<AdminPaymentGatewayDto[]>([]);

  // 409 conflict banner state — one banner per editor surface so we never
  // silently overwrite a concurrent admin's catalog edits.
  type ConflictTarget = { entity: 'plan' | 'add-on' | 'coupon'; detail?: string };
  const [conflict, setConflict] = useState<ConflictTarget | null>(null);

  // Confirmation dialog state for destructive catalog actions: archive plan,
  // archive add-on, expire / archive coupon. We submit the underlying save
  // call only after the admin confirms via `BillingConfirmDialog`.
  type DestructiveAction =
    | { kind: 'archive-plan'; status: 'archived' }
    | { kind: 'archive-add-on'; status: 'archived' }
    | { kind: 'expire-coupon'; status: 'archived' };
  const [pendingDestructive, setPendingDestructive] = useState<DestructiveAction | null>(null);
  const [destructiveConfirmInput, setDestructiveConfirmInput] = useState('');

  // Hard-delete state — separate from archive (status=archived). Hard-delete
  // removes the row + versions + linked ContentPackage. Backend returns 409
  // when the row still has references (active subscribers, historical
  // subscriptions/quotes/items); the dialog surfaces that as "archive instead".
  type HardDeleteTarget =
    | { kind: 'plan'; id: string; name: string; code: string; activeSubscribers: number }
    | { kind: 'add-on'; id: string; name: string; code: string };
  const [hardDeleteTarget, setHardDeleteTarget] = useState<HardDeleteTarget | null>(null);
  const [hardDeleteConfirmInput, setHardDeleteConfirmInput] = useState('');
  const [isHardDeleting, setIsHardDeleting] = useState(false);

  async function confirmHardDelete() {
    if (!hardDeleteTarget) return;
    if (hardDeleteConfirmInput.trim().toLowerCase() !== hardDeleteTarget.code.toLowerCase()) {
      setToast({ variant: 'error', message: `Type "${hardDeleteTarget.code}" to confirm.` });
      return;
    }
    setIsHardDeleting(true);
    try {
      if (hardDeleteTarget.kind === 'plan') {
        await deleteAdminBillingPlan(hardDeleteTarget.id);
        setToast({ variant: 'success', message: `Plan "${hardDeleteTarget.name}" hard-deleted.` });
      } else {
        await deleteAdminBillingAddOn(hardDeleteTarget.id);
        setToast({ variant: 'success', message: `Add-on "${hardDeleteTarget.name}" hard-deleted.` });
      }
      setHardDeleteTarget(null);
      setHardDeleteConfirmInput('');
      await reloadBilling();
    } catch (error) {
      console.error(error);
      const message = error instanceof Error ? error.message : 'Delete failed.';
      // 409 from the server means: there are live references; archive instead.
      const looksConflict = message.toLowerCase().includes('in use')
        || message.toLowerCase().includes('archive')
        || message.toLowerCase().includes('subscriber');
      setToast({
        variant: 'error',
        message: looksConflict
          ? `${message} Use the Edit dialog to set Status = Archived instead.`
          : message,
      });
    } finally {
      setIsHardDeleting(false);
    }
  }

  // Subscription lifecycle action modal — single component drives all six manual
  // admin actions (create, change-plan, extend, cancel, freeze, resume, status, entitlements).
  type SubscriptionActionKind = 'create' | 'change-plan' | 'extend' | 'cancel' | 'reactivate' | 'set-status' | 'entitlements' | 'approve-freeze' | 'reject-freeze' | 'direct-freeze' | 'resume-freeze';
  type SubscriptionActionState =
    | { kind: 'create' }
    | { kind: Exclude<SubscriptionActionKind, 'create'>; subscription: AdminBillingSubscription };
  const [subscriptionAction, setSubscriptionAction] = useState<SubscriptionActionState | null>(null);
  const [subscriptionActionForm, setSubscriptionActionForm] = useState({
    userId: '',
    planCode: '',
    grantIncludedCredits: false,
    resetRenewalDate: true,
    extendMode: 'add_months' as 'add_days' | 'add_months' | 'absolute',
    addDays: '30',
    addMonths: '1',
    newRenewalAt: '',
    cancelImmediate: false,
    status: 'active',
    // Entitlement-adjust fields. Counters use '' = "leave unchanged"; flags use a
    // tri-state ('unchanged' | 'true' | 'false') because a plain checkbox cannot
    // express "do not touch this flag".
    entWriting: '',
    entSpeaking: '',
    entAiCredits: '',
    entTutorBook: 'unchanged' as 'unchanged' | 'true' | 'false',
    entBasicEnglish: 'unchanged' as 'unchanged' | 'true' | 'false',
    reason: '',
  });
  const [isSubmittingSubscriptionAction, setIsSubmittingSubscriptionAction] = useState(false);
  const [selectedKeys, setSelectedKeys] = useState<Set<string>>(new Set());

  function openSubscriptionAction(state: SubscriptionActionState) {
    setSubscriptionActionForm({
      userId: state.kind === 'create' ? '' : state.subscription.userId,
      planCode: state.kind === 'create' ? (plans[0]?.code ?? '') : state.kind === 'change-plan' ? state.subscription.planId : '',
      grantIncludedCredits: false,
      resetRenewalDate: true,
      extendMode: 'add_months',
      addDays: '30',
      addMonths: '1',
      newRenewalAt: '',
      cancelImmediate: false,
      status: state.kind === 'set-status' ? state.subscription.status : 'active',
      entWriting: '',
      entSpeaking: '',
      entAiCredits: '',
      entTutorBook: 'unchanged',
      entBasicEnglish: 'unchanged',
      reason: '',
    });
    setSubscriptionAction(state);
  }

  function closeSubscriptionAction() {
    setSubscriptionAction(null);
    setIsSubmittingSubscriptionAction(false);
  }

  async function reloadSubscriptions() {
    try {
      const result = await getAdminBillingSubscriptionData({
        status: selectedSubscriptionStatus,
        search: subscriptionSearch || undefined,
        pageSize: 100,
      });
      setSubscriptions(result.items);
    } catch (error) {
      console.error(error);
    }
  }

  async function handleSubmitSubscriptionAction() {
    if (!subscriptionAction) return;
    setIsSubmittingSubscriptionAction(true);
    try {
      const reason = subscriptionActionForm.reason.trim()
        || (subscriptionAction.kind === 'entitlements' ? 'Admin entitlement adjustment' : undefined);
      switch (subscriptionAction.kind) {
        case 'create': {
          if (!subscriptionActionForm.userId.trim() || !subscriptionActionForm.planCode.trim()) {
            setToast({ variant: 'error', message: 'User ID and plan are required.' });
            setIsSubmittingSubscriptionAction(false);
            return;
          }
          await adminCreateSubscription({
            userId: subscriptionActionForm.userId.trim(),
            planCode: subscriptionActionForm.planCode,
            grantIncludedCredits: subscriptionActionForm.grantIncludedCredits,
            reason,
          });
          setToast({ variant: 'success', message: 'Subscription created.' });
          break;
        }
        case 'change-plan': {
          if (!subscriptionActionForm.planCode) {
            setToast({ variant: 'error', message: 'Pick a target plan.' });
            setIsSubmittingSubscriptionAction(false);
            return;
          }
          await adminChangeSubscriptionPlan(subscriptionAction.subscription.id, {
            planCode: subscriptionActionForm.planCode,
            resetRenewalDate: subscriptionActionForm.resetRenewalDate,
            grantIncludedCredits: subscriptionActionForm.grantIncludedCredits,
            reason,
          });
          setToast({ variant: 'success', message: 'Plan changed.' });
          break;
        }
        case 'extend': {
          const payload: Parameters<typeof adminExtendSubscription>[1] = { reason };
          if (subscriptionActionForm.extendMode === 'add_days') {
            const days = Number.parseInt(subscriptionActionForm.addDays, 10);
            if (!Number.isFinite(days) || days === 0) {
              setToast({ variant: 'error', message: 'Enter a non-zero day count.' });
              setIsSubmittingSubscriptionAction(false);
              return;
            }
            payload.addDays = days;
          } else if (subscriptionActionForm.extendMode === 'add_months') {
            const months = Number.parseInt(subscriptionActionForm.addMonths, 10);
            if (!Number.isFinite(months) || months === 0) {
              setToast({ variant: 'error', message: 'Enter a non-zero month count.' });
              setIsSubmittingSubscriptionAction(false);
              return;
            }
            payload.addMonths = months;
          } else {
            if (!subscriptionActionForm.newRenewalAt) {
              setToast({ variant: 'error', message: 'Pick a new renewal date.' });
              setIsSubmittingSubscriptionAction(false);
              return;
            }
            payload.newRenewalAt = new Date(subscriptionActionForm.newRenewalAt).toISOString();
          }
          await adminExtendSubscription(subscriptionAction.subscription.id, payload);
          setToast({ variant: 'success', message: 'Renewal updated.' });
          break;
        }
        case 'cancel': {
          await adminCancelSubscription(subscriptionAction.subscription.id, {
            immediate: subscriptionActionForm.cancelImmediate,
            reason,
          });
          setToast({ variant: 'success', message: 'Subscription cancelled.' });
          break;
        }
        case 'reactivate': {
          await adminReactivateSubscription(subscriptionAction.subscription.id, {
            resetRenewalDate: subscriptionActionForm.resetRenewalDate,
            reason,
          });
          setToast({ variant: 'success', message: 'Subscription reactivated.' });
          break;
        }
        case 'set-status': {
          await adminSetSubscriptionStatus(subscriptionAction.subscription.id, {
            status: subscriptionActionForm.status,
            reason,
          });
          setToast({ variant: 'success', message: 'Status updated.' });
          break;
        }
        case 'approve-freeze': {
          await adminApproveSubscriptionFreeze(subscriptionAction.subscription.id, {
            reason,
            internalNotes: reason,
          });
          setToast({ variant: 'success', message: 'Freeze approved.' });
          break;
        }
        case 'reject-freeze': {
          if (!reason) {
            setToast({ variant: 'error', message: 'A rejection reason is required.' });
            setIsSubmittingSubscriptionAction(false);
            return;
          }
          await adminRejectSubscriptionFreeze(subscriptionAction.subscription.id, {
            reason,
            internalNotes: reason,
          });
          setToast({ variant: 'success', message: 'Freeze rejected.' });
          break;
        }
        case 'direct-freeze': {
          await adminFreezeSubscription(subscriptionAction.subscription.id, {
            reason,
            internalNotes: reason,
          });
          setToast({ variant: 'success', message: 'Subscription frozen.' });
          break;
        }
        case 'resume-freeze': {
          await adminResumeSubscription(subscriptionAction.subscription.id, {
            reason,
            internalNotes: reason,
          });
          setToast({ variant: 'success', message: 'Subscription resumed.' });
          break;
        }
        case 'entitlements': {
          // Parse counter inputs: '' = leave unchanged; otherwise must be a non-negative integer.
          const parseCounter = (raw: string, label: string): number | null | undefined => {
            const trimmed = raw.trim();
            if (trimmed === '') return undefined; // leave unchanged
            const value = Number.parseInt(trimmed, 10);
            if (!Number.isFinite(value) || String(value) !== trimmed || value < 0) {
              setToast({ variant: 'error', message: `${label} must be a whole number ≥ 0.` });
              return null; // signal invalid
            }
            return value;
          };
          const writing = parseCounter(subscriptionActionForm.entWriting, 'Tutor writing reviews');
          if (writing === null) { setIsSubmittingSubscriptionAction(false); return; }
          const speaking = parseCounter(subscriptionActionForm.entSpeaking, 'Live speaking sessions');
          if (speaking === null) { setIsSubmittingSubscriptionAction(false); return; }
          const aiCredits = parseCounter(subscriptionActionForm.entAiCredits, 'Legacy AI-credit counter');
          if (aiCredits === null) { setIsSubmittingSubscriptionAction(false); return; }

          const flag = (value: 'unchanged' | 'true' | 'false'): boolean | undefined =>
            value === 'unchanged' ? undefined : value === 'true';

          await adminAdjustSubscriptionEntitlements(subscriptionAction.subscription.id, {
            writingAssessmentsRemaining: writing,
            speakingSessionsRemaining: speaking,
            aiCreditsRemaining: aiCredits,
            tutorBookUnlocked: flag(subscriptionActionForm.entTutorBook),
            basicEnglishUnlocked: flag(subscriptionActionForm.entBasicEnglish),
            reason: reason ?? 'Admin entitlement adjustment',
          });
          setToast({ variant: 'success', message: 'Entitlements updated.' });
          break;
        }
      }
      closeSubscriptionAction();
      await reloadSubscriptions();
    } catch (error) {
      console.error(error);
      const message = error instanceof Error && error.message ? error.message : 'Subscription action failed.';
      setToast({ variant: 'error', message });
      setIsSubmittingSubscriptionAction(false);
    }
  }

  const selectedPlanStatus = planFilters.status?.[0];
  const selectedAddOnStatus = addOnFilters.status?.[0];
  const selectedCouponStatus = couponFilters.status?.[0];
  const selectedSubscriptionStatus = subscriptionFilters.status?.[0];
  const selectedRedemptionStatus = redemptionFilters.status?.[0];
  const selectedInvoiceStatus = invoiceFilters.status?.[0];
  const selectedPaymentStatus = paymentFilters.status?.[0];
  const selectedPaymentGateway = paymentFilters.gateway?.[0];
  const selectedPaymentTransactionType = paymentFilters.transactionType?.[0];
  const selectedProviderSignalCategory = providerSignalFilters.category?.[0];
  const selectedProviderSignalGateway = providerSignalFilters.gateway?.[0];
  const selectedProviderSignalProcessingStatus = providerSignalFilters.processingStatus?.[0];
  const selectedProviderSignalVerificationStatus = providerSignalFilters.verificationStatus?.[0];

  useEffect(() => {
    setPaymentPage(1);
  }, [selectedPaymentStatus, selectedPaymentGateway, selectedPaymentTransactionType, paymentSearch]);

  useEffect(() => {
    setProviderSignalPage(1);
  }, [selectedProviderSignalCategory, selectedProviderSignalGateway, selectedProviderSignalProcessingStatus, selectedProviderSignalVerificationStatus, providerSignalSearch]);

  useEffect(() => {
    let cancelled = false;

    async function loadBilling() {
      setPageStatus('loading');
      try {
        const [planItems, addOnItems, couponItems, subscriptionResult, redemptionResult, invoiceResult, paymentResult] = await Promise.all([
          getAdminBillingPlanData({ status: selectedPlanStatus }),
          getAdminBillingAddOnData({ status: selectedAddOnStatus }),
          getAdminBillingCouponData({ status: selectedCouponStatus }),
          getAdminBillingSubscriptionData({ status: selectedSubscriptionStatus, search: subscriptionSearch || undefined, pageSize: 100 }),
          getAdminBillingCouponRedemptionData({ couponCode: redemptionSearch || undefined, pageSize: 100 }),
          getAdminBillingInvoiceData({
            status: selectedInvoiceStatus,
            search: invoiceSearch || undefined,
            pageSize: 100,
          }),
          getAdminBillingPaymentTransactionData({
            status: selectedPaymentStatus,
            gateway: selectedPaymentGateway,
            transactionType: selectedPaymentTransactionType,
            search: paymentSearch || undefined,
            page: paymentPage,
            pageSize: paymentPageSize,
          }),
        ]);

        if (cancelled) return;

        setPlans(planItems);
        setAddOns(addOnItems);
        setCoupons(couponItems);
        const redemptionItems = selectedRedemptionStatus ? redemptionResult.items.filter((item) => item.status === selectedRedemptionStatus) : redemptionResult.items;

        setSubscriptions(subscriptionResult.items);
        setRedemptions(redemptionItems);
        setInvoices(invoiceResult.items);
        setPaymentTransactions(paymentResult.items);
        setPaymentTotal(paymentResult.total);
        setPageStatus(
          planItems.length > 0 ||
          addOnItems.length > 0 ||
          couponItems.length > 0 ||
          subscriptionResult.items.length > 0 ||
          redemptionItems.length > 0 ||
          invoiceResult.items.length > 0 ||
          paymentResult.items.length > 0
            ? 'success'
            : 'empty',
        );
      } catch (error) {
        console.error(error);
        if (!cancelled) {
          setPageStatus('error');
          setToast({ variant: 'error', message: 'Unable to load billing operations.' });
        }
      }
    }

    const handle = window.setTimeout(loadBilling, 200);
    return () => {
      cancelled = true;
      window.clearTimeout(handle);
    };
  }, [selectedPlanStatus, selectedAddOnStatus, selectedCouponStatus, selectedSubscriptionStatus, selectedRedemptionStatus, subscriptionSearch, redemptionSearch, selectedInvoiceStatus, invoiceSearch, selectedPaymentStatus, selectedPaymentGateway, selectedPaymentTransactionType, paymentSearch, paymentPage, paymentPageSize, retryNonce]);

  useEffect(() => {
    let cancelled = false;

    async function loadProviderSignals() {
      setProviderSignalStatus('loading');
      try {
        const result = await getAdminBillingProviderLifecycleSignalsData({
          category: selectedProviderSignalCategory,
          gateway: selectedProviderSignalGateway,
          processingStatus: selectedProviderSignalProcessingStatus,
          verificationStatus: selectedProviderSignalVerificationStatus,
          search: providerSignalSearch || undefined,
          page: providerSignalPage,
          pageSize: providerSignalPageSize,
        });

        if (cancelled) return;
        setProviderSignals(result.items);
        setProviderSignalTotal(result.total);
        setProviderSignalSummary(result.summary);
        setProviderSignalStatus(result.total > 0 ? 'success' : 'empty');
      } catch (error) {
        console.error(error);
        if (!cancelled) {
          setProviderSignals([]);
          setProviderSignalTotal(0);
          setProviderSignalSummary(emptyProviderLifecycleSummary);
          setProviderSignalStatus('error');
        }
      }
    }

    const handle = window.setTimeout(loadProviderSignals, 200);
    return () => {
      cancelled = true;
      window.clearTimeout(handle);
    };
  }, [selectedProviderSignalCategory, selectedProviderSignalGateway, selectedProviderSignalProcessingStatus, selectedProviderSignalVerificationStatus, providerSignalSearch, providerSignalPage, providerSignalPageSize]);

  useEffect(() => {
    let cancelled = false;

    async function loadDiagnostics() {
      setEntitlementDiagnosticsStatus('loading');
      const diagnosticsResult = await loadEntitlementDiagnostics();
      if (cancelled) return;
      setEntitlementDiagnostics(diagnosticsResult.data);
      setEntitlementDiagnosticsStatus(diagnosticsResult.status);
    }

    void loadDiagnostics();
    return () => {
      cancelled = true;
    };
  }, []);

  // Canonical profession taxonomy for the plan allocation dropdown. fetchProfessionCatalog
  // never rejects — it resolves to the static fallback when the API is unreachable.
  useEffect(() => {
    let cancelled = false;
    void fetchProfessionCatalog().then((entries) => {
      if (!cancelled) setProfessionCatalog(entries);
    });
    return () => {
      cancelled = true;
    };
  }, []);

  // Live gateway catalog for the Payment / Provider Signal "Gateway" filters, so a
  // newly-registered PaymentGatewayNames entry shows up without a code change. Falls
  // back to FALLBACK_GATEWAY_OPTIONS below while loading or if the request fails.
  useEffect(() => {
    let cancelled = false;
    listAdminPaymentGateways()
      .then((gateways) => {
        if (!cancelled) setPaymentGatewayCatalog(gateways);
      })
      .catch(() => {
        // Leave paymentGatewayCatalog empty — the filter groups fall back to
        // FALLBACK_GATEWAY_OPTIONS whenever the fetched list is empty.
      });
    return () => {
      cancelled = true;
    };
  }, []);

  // 'all' is a billing-only pseudo-profession (plan shows under every discipline tab). An
  // unrecognised stored value is kept selectable so saving a legacy plan never silently
  // reallocates it to 'all'.
  const professionOptions = useMemo(() => {
    const options = [{ value: 'all', label: 'All disciplines' }, ...professionCatalogOptions(professionCatalog)];
    if (planForm.profession && !options.some((option) => option.value === planForm.profession)) {
      options.push({ value: planForm.profession, label: `${planForm.profession} — not in catalog` });
    }
    return options;
  }, [professionCatalog, planForm.profession]);

  const metrics = useMemo(() => {
    const totalMRR = plans
      .filter((plan) => plan.status === 'active')
      .reduce((sum, plan) => sum + (plan.price * plan.activeSubscribers), 0);

    const totalSubscribers = plans.reduce((sum, plan) => sum + plan.activeSubscribers, 0);
    const failedInvoices = invoices.filter((invoice) => invoice.status === 'failed').length;
    const activePlans = plans.filter((plan) => plan.status === 'active').length;
    const activeAddOns = addOns.filter((addOn) => addOn.status === 'active').length;
    const activeCoupons = coupons.filter((coupon) => coupon.status === 'active').length;
    const activeSubscriptions = subscriptions.filter((subscription) => subscription.status === 'active' || subscription.status === 'trial').length;

    return { totalMRR, totalSubscribers, failedInvoices, activePlans, activeAddOns, activeCoupons, activeSubscriptions };
  }, [plans, addOns, coupons, subscriptions, invoices]);

  const diagnosticsWarningChecks = useMemo(
    () => entitlementDiagnostics?.checks.filter((check) => check.count > 0) ?? [],
    [entitlementDiagnostics],
  );

  const diagnosticsSummaryItems = useMemo(() => {
    const summary = entitlementDiagnostics?.summary;
    return [
      { label: 'Invalid AI quota mappings', value: summary?.invalidAiQuotaMappings ?? 0, tone: 'danger' as const },
      { label: 'Missing plan subscriptions', value: summary?.missingPlanSubscriptions ?? 0, tone: 'danger' as const },
      { label: 'Fallback mappings', value: summary?.fallbackMappings ?? 0, tone: 'warning' as const },
      { label: 'Legacy content shape', value: summary?.legacyContentShape ?? 0, tone: 'warning' as const },
    ];
  }, [entitlementDiagnostics]);

  const providerSignalSummaryItems = useMemo(() => [
    { label: 'Total signals', value: providerSignalSummary.totalSignals, tone: 'default' as const, icon: <Activity className="h-4 w-4" aria-hidden="true" /> },
    { label: 'Failed', value: providerSignalSummary.failedSignals, tone: providerSignalSummary.failedSignals > 0 ? 'danger' as const : 'default' as const, icon: null },
    { label: 'Unverified', value: providerSignalSummary.unverifiedSignals, tone: providerSignalSummary.unverifiedSignals > 0 ? 'warning' as const : 'default' as const, icon: null },
    { label: 'Unmatched', value: providerSignalSummary.unmatchedSignals, tone: providerSignalSummary.unmatchedSignals > 0 ? 'warning' as const : 'default' as const, icon: null },
    { label: 'Refunds', value: providerSignalSummary.refundSignals, tone: providerSignalSummary.refundSignals > 0 ? 'danger' as const : 'default' as const, icon: null },
    { label: 'Disputes', value: providerSignalSummary.disputeSignals, tone: providerSignalSummary.disputeSignals > 0 ? 'danger' as const : 'default' as const, icon: null },
    { label: 'Cancellations', value: providerSignalSummary.cancellationSignals, tone: providerSignalSummary.cancellationSignals > 0 ? 'warning' as const : 'default' as const, icon: null },
  ], [providerSignalSummary]);

  const planColumns: Column<AdminBillingPlan>[] = [
    {
      key: 'name',
      header: 'Plan',
      render: (plan) => (
        <div className="space-y-1">
          <p className="font-medium text-admin-fg-strong">{plan.name}</p>
          <p className="text-xs uppercase tracking-[0.12em] text-muted">{plan.code ?? plan.id}</p>
          {renderCatalogVersionMeta(plan)}
          {plan.description ? <p className="text-sm text-muted">{plan.description}</p> : null}
        </div>
      ),
    },
    {
      key: 'price',
      header: 'Pricing',
      render: (plan) => (
        <div className="space-y-1 text-muted">
          <p>{formatCurrency(plan.price, plan.currency)} / {plan.interval}</p>
          <p className="text-xs">{plan.bundledAiCredits ?? 0} gifted Shared AI credits</p>
        </div>
      ),
    },
    {
      key: 'activeSubscribers',
      header: 'Subscribers',
      render: (plan) => <span className="text-muted">{plan.activeSubscribers.toLocaleString()}</span>,
    },
    {
      key: 'visibility',
      header: 'Visibility',
      render: (plan) => <Badge variant={plan.isVisible ? 'success' : 'muted'}>{plan.isVisible ? 'Visible' : 'Hidden'}</Badge>,
    },
    {
      key: 'status',
      header: 'Status',
      render: (plan) => (
        <Badge variant={plan.status === 'active' ? 'success' : plan.status === 'archived' ? 'danger' : 'muted'}>
          {plan.status}
        </Badge>
      ),
    },
    {
      key: 'actions',
      header: '',
      render: (plan) => (
        <div className="flex justify-end gap-2">
          <Button variant="outline" size="sm" className="gap-2" aria-label={`View version history for ${plan.name}`} onClick={() => openCatalogHistory({ kind: 'plan', id: plan.id, name: plan.name, code: plan.code ?? plan.id })}>
            <HistoryIcon className="h-4 w-4" />
            History
          </Button>
          <Button variant="outline" size="sm" onClick={() => openPlanEditor(plan)} disabled={!canWriteCatalog}>
            Edit
          </Button>
          <Button
            variant="outline"
            size="sm"
            className="gap-1 border-red-200 text-red-700 hover:bg-red-50 dark:border-red-900 dark:text-red-300"
            aria-label={`Delete plan ${plan.name}`}
            disabled={!canWriteCatalog}
            onClick={() => {
              setHardDeleteTarget({
                kind: 'plan',
                id: plan.id,
                name: plan.name,
                code: plan.code ?? plan.id,
                activeSubscribers: plan.activeSubscribers ?? 0,
              });
              setHardDeleteConfirmInput('');
            }}
          >
            <Trash2 className="h-4 w-4" />
            Delete
          </Button>
        </div>
      ),
    },
  ];

  const addOnColumns: Column<AdminBillingAddOn>[] = [
    {
      key: 'name',
      header: 'Add-on',
      render: (addOn) => (
        <div className="space-y-1">
          <p className="font-medium text-admin-fg-strong">{addOn.name}</p>
          <p className="text-xs uppercase tracking-[0.12em] text-muted">{addOn.code}</p>
          {renderCatalogVersionMeta(addOn)}
          {addOn.description ? <p className="text-sm text-muted">{addOn.description}</p> : null}
        </div>
      ),
    },
    {
      key: 'price',
      header: 'Pricing',
      render: (addOn) => (
        <div className="space-y-1 text-muted">
          <p>{formatCurrency(addOn.price, addOn.currency)} / {addOn.interval}</p>
          <p className="text-xs">{addOn.grantCredits} credits - qty step {addOn.quantityStep}</p>
        </div>
      ),
    },
    {
      key: 'scope',
      header: 'Scope',
      render: (addOn) => (
        <div className="space-y-1 text-sm text-muted">
          <p>{addOn.appliesToAllPlans ? 'All plans' : addOn.compatiblePlanCodes.join(', ') || 'Restricted'}</p>
          <p>{addOn.isRecurring ? 'Recurring' : 'One-time'}</p>
        </div>
      ),
    },
    {
      key: 'status',
      header: 'Status',
      render: (addOn) => (
        <Badge variant={addOn.status === 'active' ? 'success' : addOn.status === 'archived' ? 'danger' : 'muted'}>
          {addOn.status}
        </Badge>
      ),
    },
    {
      key: 'actions',
      header: '',
      render: (addOn) => (
        <div className="flex justify-end gap-2">
          <Button variant="outline" size="sm" className="gap-2" aria-label={`View version history for ${addOn.name}`} onClick={() => openCatalogHistory({ kind: 'add_on', id: addOn.id, name: addOn.name, code: addOn.code })}>
            <HistoryIcon className="h-4 w-4" />
            History
          </Button>
          <Button variant="outline" size="sm" onClick={() => openAddOnEditor(addOn)} disabled={!canWriteCatalog}>
            Edit
          </Button>
          <Button
            variant="outline"
            size="sm"
            className="gap-1 border-red-200 text-red-700 hover:bg-red-50 dark:border-red-900 dark:text-red-300"
            aria-label={`Delete add-on ${addOn.name}`}
            disabled={!canWriteCatalog}
            onClick={() => {
              setHardDeleteTarget({
                kind: 'add-on',
                id: addOn.id,
                name: addOn.name,
                code: addOn.code,
              });
              setHardDeleteConfirmInput('');
            }}
          >
            <Trash2 className="h-4 w-4" />
            Delete
          </Button>
        </div>
      ),
    },
  ];

  const couponColumns: Column<AdminBillingCoupon>[] = [
    {
      key: 'code',
      header: 'Coupon',
      render: (coupon) => (
        <div className="space-y-1">
          <p className="font-medium text-admin-fg-strong">{coupon.code}</p>
          <p className="text-sm text-muted">{coupon.name}</p>
          {renderCatalogVersionMeta(coupon)}
        </div>
      ),
    },
    {
      key: 'discount',
      header: 'Discount',
      render: (coupon) => (
        <div className="space-y-1 text-muted">
          <p>{coupon.discountType === 'percentage' ? `${coupon.discountValue}%` : formatCurrency(coupon.discountValue, coupon.currency)}</p>
          <p className="text-xs">Min subtotal {coupon.minimumSubtotal == null ? 'none' : formatCurrency(coupon.minimumSubtotal, coupon.currency)}</p>
        </div>
      ),
    },
    {
      key: 'usage',
      header: 'Usage',
      render: (coupon) => (
        <div className="space-y-1 text-muted">
          <p>{coupon.redemptionCount} redemptions</p>
          <p className="text-xs">{coupon.usageLimitTotal == null ? 'Unlimited' : `${coupon.usageLimitTotal} total`} - {coupon.usageLimitPerUser == null ? 'No per-user limit' : `${coupon.usageLimitPerUser} per user`}</p>
        </div>
      ),
    },
    {
      key: 'status',
      header: 'Status',
      render: (coupon) => (
        <Badge variant={coupon.status === 'active' ? 'success' : coupon.status === 'archived' ? 'danger' : 'muted'}>
          {coupon.status}
        </Badge>
      ),
    },
    {
      key: 'actions',
      header: '',
      render: (coupon) => (
        <div className="flex justify-end gap-2">
          <Button variant="outline" size="sm" className="gap-2" aria-label={`View version history for ${coupon.code}`} onClick={() => openCatalogHistory({ kind: 'coupon', id: coupon.id, name: coupon.name, code: coupon.code })}>
            <HistoryIcon className="h-4 w-4" />
            History
          </Button>
          <Button variant="outline" size="sm" onClick={() => openCouponEditor(coupon)} disabled={!canWriteCatalog}>
            Edit
          </Button>
        </div>
      ),
    },
  ];

  const subscriptionColumns: Column<AdminBillingSubscription>[] = [
    {
      key: 'user',
      header: 'User',
      render: (subscription) => (
        <div className="space-y-1">
          <p className="font-medium text-admin-fg-strong">{subscription.userName}</p>
          <p className="text-xs uppercase tracking-[0.12em] text-muted">{subscription.userId}</p>
        </div>
      ),
    },
    {
      key: 'plan',
      header: 'Plan',
      render: (subscription) => (
        <div className="space-y-1 text-muted">
          <p>{subscription.planName}</p>
          <p className="text-xs uppercase tracking-[0.12em] text-muted">{subscription.planId}</p>
        </div>
      ),
    },
    {
      key: 'price',
      header: 'Billing',
      render: (subscription) => (
        <div className="space-y-1 text-muted">
          <p>{formatCurrency(subscription.price, subscription.currency)} / {subscription.interval}</p>
          <p className="text-xs">{subscription.addOnCount} add-ons</p>
        </div>
      ),
    },
    {
      key: 'nextRenewalAt',
      header: 'Timer',
      render: (subscription) => (
        <div className="space-y-1 text-sm text-muted">
          <p>{subscription.remainingDays == null ? 'N/A' : `${subscription.remainingDays} days left`}</p>
          <p className="text-xs">{subscription.endDate ? new Date(subscription.endDate).toLocaleDateString() : subscription.nextRenewalAt ? new Date(subscription.nextRenewalAt).toLocaleDateString() : 'No end date'}</p>
        </div>
      ),
    },
    {
      key: 'freeze',
      header: 'Freeze',
      render: (subscription) => (
        <div className="space-y-1 text-sm text-muted">
          <p>{subscription.freezeAllowanceRemaining ?? subscription.maxFreezeDays ?? 365} days available</p>
          {subscription.pendingFreezeRequestDate ? <p className="text-xs">Requested {new Date(subscription.pendingFreezeRequestDate).toLocaleDateString()}</p> : null}
          {subscription.frozenSince ? <p className="text-xs">Frozen {new Date(subscription.frozenSince).toLocaleDateString()}</p> : null}
        </div>
      ),
    },
    {
      key: 'status',
      header: 'Status',
      render: (subscription) => (
        <Badge variant={subscription.status === 'active' ? 'success' : subscription.status === 'trial' ? 'info' : subscription.status === 'freeze_requested' ? 'warning' : subscription.status === 'frozen' ? 'info' : subscription.status === 'expired' || subscription.status === 'cancelled' ? 'danger' : 'muted'}>
          {subscription.status}
        </Badge>
      ),
    },
    {
      key: 'actions',
      header: '',
      render: (subscription) => (
        <div className="flex flex-wrap justify-end gap-2">
          <Button
            variant="outline"
            size="sm"
            onClick={() => openSubscriptionAction({ kind: 'change-plan', subscription })}
            disabled={!canWriteSubscriptions}
            aria-label={`Change plan for ${subscription.userName}`}
          >
            Change plan
          </Button>
          <Button
            variant="outline"
            size="sm"
            onClick={() => openSubscriptionAction({ kind: 'extend', subscription })}
            disabled={!canWriteSubscriptions}
            aria-label={`Extend renewal for ${subscription.userName}`}
          >
            Extend
          </Button>
          {subscription.status === 'freeze_requested' ? (
            <>
              <Button
                variant="outline"
                size="sm"
                onClick={() => openSubscriptionAction({ kind: 'approve-freeze', subscription })}
                disabled={!canWriteSubscriptions}
                aria-label={`Approve freeze for ${subscription.userName}`}
              >
                Approve freeze
              </Button>
              <Button
                variant="outline"
                size="sm"
                onClick={() => openSubscriptionAction({ kind: 'reject-freeze', subscription })}
                disabled={!canWriteSubscriptions}
                aria-label={`Reject freeze for ${subscription.userName}`}
              >
                Reject freeze
              </Button>
            </>
          ) : null}
          {subscription.status === 'active' || subscription.status === 'trial' ? (
            <Button
              variant="outline"
              size="sm"
              onClick={() => openSubscriptionAction({ kind: 'direct-freeze', subscription })}
              disabled={!canWriteSubscriptions}
              aria-label={`Freeze subscription for ${subscription.userName}`}
            >
              Freeze
            </Button>
          ) : null}
          {subscription.status === 'frozen' ? (
            <Button
              variant="outline"
              size="sm"
              onClick={() => openSubscriptionAction({ kind: 'resume-freeze', subscription })}
              disabled={!canWriteSubscriptions}
              aria-label={`Resume subscription for ${subscription.userName}`}
            >
              Resume
            </Button>
          ) : null}
          {subscription.status === 'cancelled' || subscription.status === 'expired' ? (
            <Button
              variant="outline"
              size="sm"
              onClick={() => openSubscriptionAction({ kind: 'reactivate', subscription })}
              disabled={!canWriteSubscriptions}
              aria-label={`Reactivate subscription for ${subscription.userName}`}
            >
              Reactivate
            </Button>
          ) : (
            <Button
              variant="outline"
              size="sm"
              onClick={() => openSubscriptionAction({ kind: 'cancel', subscription })}
              disabled={!canWriteSubscriptions}
              aria-label={`Cancel subscription for ${subscription.userName}`}
            >
              Cancel
            </Button>
          )}
          <Button
            variant="outline"
            size="sm"
            onClick={() => openSubscriptionAction({ kind: 'set-status', subscription })}
            disabled={!canWriteSubscriptions}
            aria-label={`Override status for ${subscription.userName}`}
          >
            Set status
          </Button>
          <Button
            variant="outline"
            size="sm"
            onClick={() => openSubscriptionAction({ kind: 'entitlements', subscription })}
            disabled={!canWriteSubscriptions}
            aria-label={`Adjust entitlements for ${subscription.userName}`}
          >
            Entitlements
          </Button>
        </div>
      ),
    },
  ];

  const redemptionColumns: Column<AdminBillingCouponRedemption>[] = [
    {
      key: 'couponCode',
      header: 'Coupon',
      render: (redemption) => <span className="font-medium text-admin-fg-strong">{redemption.couponCode}</span>,
    },
    {
      key: 'userId',
      header: 'User',
      render: (redemption) => <span className="text-muted">{redemption.userId}</span>,
    },
    {
      key: 'discountAmount',
      header: 'Discount',
      render: (redemption) => <span className="text-muted">{formatCurrency(redemption.discountAmount, redemption.currency)}</span>,
    },
    {
      key: 'status',
      header: 'Status',
      render: (redemption) => <Badge variant={redemption.status === 'applied' ? 'success' : redemption.status === 'rejected' ? 'danger' : 'muted'}>{redemption.status}</Badge>,
    },
    {
      key: 'redeemedAt',
      header: 'Redeemed',
      render: (redemption) => <span className="text-sm text-muted">{new Date(redemption.redeemedAt).toLocaleString()}</span>,
    },
  ];

  const invoiceColumns: Column<AdminBillingInvoice>[] = [
    {
      key: 'id',
      header: 'Invoice',
      render: (invoice) => <span className="font-mono text-xs text-muted">{invoice.id}</span>,
    },
    {
      key: 'userName',
      header: 'User',
      render: (invoice) => (
        <div className="space-y-1">
          <p className="font-medium text-admin-fg-strong">{invoice.userName}</p>
          <p className="text-sm text-muted">{invoice.plan}</p>
        </div>
      ),
    },
    {
      key: 'amount',
      header: 'Amount',
      render: (invoice) => <span className="text-muted">{formatCurrency(invoice.amount, invoice.currency)}</span>,
    },
    {
      key: 'date',
      header: 'Issued',
      render: (invoice) => <span className="text-sm text-muted">{new Date(invoice.date).toLocaleString()}</span>,
    },
    {
      key: 'status',
      header: 'Status',
      render: (invoice) => {
        const badge = invoiceStatusBadge(invoice.status, invoice.source);
        return <Badge variant={badge.variant}>{badge.label}</Badge>;
      },
    },
    {
      key: 'actions',
      header: '',
      render: (invoice) => (
        <div className="flex justify-end gap-2">
          <Button variant="outline" size="sm" className="gap-2" aria-label={`Download PDF for invoice ${invoice.id}`} disabled={downloadingInvoiceId === invoice.id} onClick={() => handleDownloadInvoice(invoice.id)}>
            <Download className="h-4 w-4" />
            {downloadingInvoiceId === invoice.id ? 'Downloading…' : 'PDF'}
          </Button>
          <Button variant="outline" size="sm" className="gap-2" aria-label={`View evidence for invoice ${invoice.id}`} onClick={() => openInvoiceEvidence(invoice)}>
            <FileSearch className="h-4 w-4" />
            Evidence
          </Button>
        </div>
      ),
    },
  ];

  const paymentColumns: Column<AdminBillingPaymentTransaction>[] = [
    {
      key: 'createdAt',
      header: 'Created',
      render: (payment) => <span className="text-sm text-muted">{formatDateTime(payment.createdAt)}</span>,
    },
    {
      key: 'learner',
      header: 'Learner',
      render: (payment) => (
        <div className="space-y-1">
          <p className="font-medium text-admin-fg-strong">{payment.learnerName}</p>
          <p className="text-xs uppercase tracking-[0.12em] text-muted">{payment.learnerUserId}</p>
        </div>
      ),
    },
    {
      key: 'gateway',
      header: 'Gateway',
      render: (payment) => (
        <div className="max-w-[220px] space-y-1">
          <Badge variant="default">{payment.gateway || 'unknown'}</Badge>
          <p className="truncate font-mono text-xs text-muted" title={payment.gatewayTransactionId}>{payment.gatewayTransactionId}</p>
        </div>
      ),
    },
    {
      key: 'type',
      header: 'Type',
      render: (payment) => (
        <div className="space-y-1 text-muted">
          <p>{paymentTypeLabel(payment.transactionType)}</p>
          <p className="text-xs">{paymentProductLabel(payment)}</p>
        </div>
      ),
    },
    {
      key: 'amount',
      header: 'Amount',
      render: (payment) => <span className="text-muted">{formatCurrency(payment.amount, payment.currency)}</span>,
    },
    {
      key: 'status',
      header: 'Status',
      render: (payment) => <Badge variant={paymentStatusVariant(payment.status)}>{payment.status || 'unknown'}</Badge>,
    },
    {
      key: 'quoteId',
      header: 'Quote',
      render: (payment) => <span className="font-mono text-xs text-muted">{payment.quoteId ?? 'N/A'}</span>,
    },
  ];

  const providerSignalColumns: Column<AdminBillingProviderLifecycleSignal>[] = [
    {
      key: 'receivedAt',
      header: 'Received',
      render: (signal) => (
        <div className="space-y-1 text-sm text-muted">
          <p>{formatDateTime(signal.receivedAt)}</p>
          <p className="text-xs">Processed {formatDateTime(signal.processedAt)}</p>
        </div>
      ),
    },
    {
      key: 'eventType',
      header: 'Provider Signal',
      render: (signal) => (
        <div className="space-y-1">
          <p className="font-medium text-admin-fg-strong">{signal.eventType}</p>
          <div className="flex flex-wrap items-center gap-1.5">
            <Badge variant={providerSignalCategoryVariant(signal.category)}>{labelSummaryKey(signal.category)}</Badge>
            <span className="text-xs text-muted">{labelSummaryKey(signal.source)}</span>
          </div>
        </div>
      ),
    },
    {
      key: 'providerIds',
      header: 'Provider IDs',
      render: (signal) => (
        <div className="max-w-[220px] space-y-1">
          <Badge variant="default">{signal.gateway || 'unknown'}</Badge>
          <p className="truncate font-mono text-xs text-muted" title={signal.maskedProviderEventId}>{signal.maskedProviderEventId}</p>
          <p className="truncate font-mono text-xs text-muted" title={signal.maskedProviderTransactionId ?? undefined}>{signal.maskedProviderTransactionId ?? 'No transaction id'}</p>
        </div>
      ),
    },
    {
      key: 'status',
      header: 'Status',
      render: (signal) => (
        <div className="space-y-1">
          <Badge variant={providerSignalStatusVariant(signal.processingStatus)}>{signal.processingStatus}</Badge>
          <div>
            <Badge variant={providerSignalVerificationVariant(signal.verificationStatus)}>{signal.verificationStatus}</Badge>
          </div>
          {signal.normalizedStatus ? <p className="text-xs text-muted">{signal.normalizedStatus}</p> : null}
        </div>
      ),
    },
    {
      key: 'correlation',
      header: 'Local Evidence',
      render: (signal) => (
        <div className="space-y-2">
          <div className="flex flex-wrap items-center gap-1.5">
            <Badge variant={providerSignalCorrelationVariant(signal.correlationStatus)}>{labelSummaryKey(signal.correlationStatus)}</Badge>
            <Badge variant="default">{labelSummaryKey(signal.confidence)} confidence</Badge>
          </div>
          {renderLinkedLocalIds(signal)}
        </div>
      ),
    },
    {
      key: 'flags',
      header: 'Flags',
      render: (signal) => (
        <div className="space-y-1 text-xs text-muted">
          <p>{signal.billingEventCount} billing events</p>
          {signal.integrityFlags.length > 0 ? (
            <div className="flex max-w-[220px] flex-wrap gap-1">
              {signal.integrityFlags.map((flag) => (
                <Badge key={`${signal.id}-${flag}`} variant="warning">{labelSummaryKey(flag)}</Badge>
              ))}
            </div>
          ) : (
            <span>No flags</span>
          )}
        </div>
      ),
    },
  ];

  const planMobileCardRender = (plan: AdminBillingPlan) => (
    <div className="space-y-3">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="truncate font-semibold text-admin-fg-strong">{plan.name}</p>
          <p className="truncate text-xs uppercase tracking-[0.12em] text-muted">{plan.code ?? plan.id}</p>
          <div className="mt-1">{renderCatalogVersionMeta(plan)}</div>
        </div>
        <Badge variant={plan.status === 'active' ? 'success' : plan.status === 'archived' ? 'danger' : 'muted'}>
          {plan.status}
        </Badge>
      </div>

      {plan.description ? <p className="text-sm text-muted">{plan.description}</p> : null}

      <div className="grid grid-cols-2 gap-3 text-sm">
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Pricing</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{formatCurrency(plan.price, plan.currency)} / {plan.interval}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Subscribers</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{plan.activeSubscribers.toLocaleString()}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Gifted Shared AI Credits</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{(plan.bundledAiCredits ?? 0).toLocaleString()}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Visibility</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{plan.isVisible ? 'Visible' : 'Hidden'}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2 sm:col-span-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Diagnostic mocks</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{(plan.diagnosticMockEntitlement ?? 'one_per_lifetime').replace(/_/g, ' ')}</p>
        </div>
      </div>

      <div className="flex flex-col justify-end gap-2 sm:flex-row">
        <Button variant="outline" size="sm" className="w-full gap-2 sm:w-auto" aria-label={`View version history for ${plan.name}`} onClick={() => openCatalogHistory({ kind: 'plan', id: plan.id, name: plan.name, code: plan.code ?? plan.id })}>
          <HistoryIcon className="h-4 w-4" />
          History
        </Button>
        <Button variant="outline" size="sm" className="w-full sm:w-auto" onClick={() => openPlanEditor(plan)}>
          Edit
        </Button>
      </div>
    </div>
  );

  const addOnMobileCardRender = (addOn: AdminBillingAddOn) => (
    <div className="space-y-3">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="truncate font-semibold text-admin-fg-strong">{addOn.name}</p>
          <p className="truncate text-xs uppercase tracking-[0.12em] text-muted">{addOn.code}</p>
          <div className="mt-1">{renderCatalogVersionMeta(addOn)}</div>
        </div>
        <Badge variant={addOn.status === 'active' ? 'success' : addOn.status === 'archived' ? 'danger' : 'muted'}>
          {addOn.status}
        </Badge>
      </div>

      {addOn.description ? <p className="text-sm text-muted">{addOn.description}</p> : null}

      <div className="grid grid-cols-2 gap-3 text-sm">
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Pricing</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{formatCurrency(addOn.price, addOn.currency)} / {addOn.interval}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Credits</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{addOn.grantCredits.toLocaleString()}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Scope</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{addOn.appliesToAllPlans ? 'All plans' : (addOn.compatiblePlanCodes.join(', ') || 'Restricted')}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Type</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{addOn.isRecurring ? 'Recurring' : 'One-time'}</p>
        </div>
      </div>

      <div className="flex flex-col justify-end gap-2 sm:flex-row">
        <Button variant="outline" size="sm" className="w-full gap-2 sm:w-auto" aria-label={`View version history for ${addOn.name}`} onClick={() => openCatalogHistory({ kind: 'add_on', id: addOn.id, name: addOn.name, code: addOn.code })}>
          <HistoryIcon className="h-4 w-4" />
          History
        </Button>
        <Button variant="outline" size="sm" className="w-full sm:w-auto" onClick={() => openAddOnEditor(addOn)}>
          Edit
        </Button>
      </div>
    </div>
  );

  const couponMobileCardRender = (coupon: AdminBillingCoupon) => (
    <div className="space-y-3">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="truncate font-semibold text-admin-fg-strong">{coupon.code}</p>
          <p className="truncate text-sm text-muted">{coupon.name}</p>
          <div className="mt-1">{renderCatalogVersionMeta(coupon)}</div>
        </div>
        <Badge variant={coupon.status === 'active' ? 'success' : coupon.status === 'archived' ? 'danger' : 'muted'}>
          {coupon.status}
        </Badge>
      </div>

      {coupon.description ? <p className="text-sm text-muted">{coupon.description}</p> : null}

      <div className="grid grid-cols-2 gap-3 text-sm">
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Discount</p>
          <p className="mt-1 font-medium text-admin-fg-strong">
            {coupon.discountType === 'percentage'
              ? `${coupon.discountValue}%`
              : formatCurrency(coupon.discountValue, coupon.currency)}
          </p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Redemptions</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{coupon.redemptionCount.toLocaleString()}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Usage limit</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{coupon.usageLimitTotal == null ? 'Unlimited' : coupon.usageLimitTotal.toLocaleString()}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Scope</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{coupon.isStackable ? 'Stackable' : 'Single use'}</p>
        </div>
      </div>

      <div className="flex flex-col justify-end gap-2 sm:flex-row">
        <Button variant="outline" size="sm" className="w-full gap-2 sm:w-auto" aria-label={`View version history for ${coupon.code}`} onClick={() => openCatalogHistory({ kind: 'coupon', id: coupon.id, name: coupon.name, code: coupon.code })}>
          <HistoryIcon className="h-4 w-4" />
          History
        </Button>
        <Button variant="outline" size="sm" className="w-full sm:w-auto" onClick={() => openCouponEditor(coupon)}>
          Edit
        </Button>
      </div>
    </div>
  );

  const subscriptionMobileCardRender = (subscription: AdminBillingSubscription) => (
    <div className="space-y-3">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="truncate font-semibold text-admin-fg-strong">{subscription.userName}</p>
          <p className="truncate text-xs uppercase tracking-[0.12em] text-muted">{subscription.userId}</p>
        </div>
        <Badge variant={subscription.status === 'active' ? 'success' : subscription.status === 'trial' ? 'info' : subscription.status === 'freeze_requested' ? 'warning' : subscription.status === 'frozen' ? 'info' : 'muted'}>
          {subscription.status}
        </Badge>
      </div>

      <div className="grid grid-cols-2 gap-3 text-sm">
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Plan</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{subscription.planName}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Billing</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{formatCurrency(subscription.price, subscription.currency)} / {subscription.interval}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Add-ons</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{subscription.addOnCount.toLocaleString()}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Timer</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{subscription.remainingDays == null ? 'N/A' : `${subscription.remainingDays} days`}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Freeze</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{subscription.freezeAllowanceRemaining ?? subscription.maxFreezeDays ?? 365} days left</p>
        </div>
      </div>
    </div>
  );

  const redemptionMobileCardRender = (redemption: AdminBillingCouponRedemption) => (
    <div className="space-y-3">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="truncate font-semibold text-admin-fg-strong">{redemption.couponCode}</p>
          <p className="truncate text-xs uppercase tracking-[0.12em] text-muted">{redemption.userId}</p>
        </div>
        <Badge variant={redemption.status === 'applied' ? 'success' : redemption.status === 'rejected' ? 'danger' : 'muted'}>
          {redemption.status}
        </Badge>
      </div>

      <div className="grid grid-cols-2 gap-3 text-sm">
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Discount</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{formatCurrency(redemption.discountAmount, redemption.currency)}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Redeemed</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{new Date(redemption.redeemedAt).toLocaleString()}</p>
        </div>
      </div>
    </div>
  );

  const invoiceMobileCardRender = (invoice: AdminBillingInvoice) => {
    const statusBadge = invoiceStatusBadge(invoice.status, invoice.source);
    return (
    <div className="space-y-3">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="truncate font-semibold text-admin-fg-strong">{invoice.userName}</p>
          <p className="truncate text-xs uppercase tracking-[0.12em] text-muted">{invoice.plan}</p>
        </div>
        <Badge variant={statusBadge.variant}>{statusBadge.label}</Badge>
      </div>

      <div className="grid grid-cols-2 gap-3 text-sm">
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Invoice</p>
          <p className="mt-1 font-mono text-xs text-admin-fg-strong">{invoice.id}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Amount</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{formatCurrency(invoice.amount, invoice.currency)}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Issued</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{new Date(invoice.date).toLocaleString()}</p>
        </div>
      </div>

      <div className="flex gap-2">
        <Button variant="outline" size="sm" className="flex-1 gap-2" aria-label={`Download PDF for invoice ${invoice.id}`} disabled={downloadingInvoiceId === invoice.id} onClick={() => handleDownloadInvoice(invoice.id)}>
          <Download className="h-4 w-4" />
          {downloadingInvoiceId === invoice.id ? 'Downloading…' : 'PDF'}
        </Button>
        <Button variant="outline" size="sm" className="flex-1 gap-2" aria-label={`View evidence for invoice ${invoice.id}`} onClick={() => openInvoiceEvidence(invoice)}>
          <FileSearch className="h-4 w-4" />
          Evidence
        </Button>
      </div>
    </div>
    );
  };

  const paymentMobileCardRender = (payment: AdminBillingPaymentTransaction) => (
    <div className="space-y-3">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="truncate font-semibold text-admin-fg-strong">{payment.learnerName}</p>
          <p className="truncate font-mono text-xs text-muted">{payment.gatewayTransactionId}</p>
        </div>
        <Badge variant={paymentStatusVariant(payment.status)}>{payment.status || 'unknown'}</Badge>
      </div>

      <div className="grid grid-cols-2 gap-3 text-sm">
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Amount</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{formatCurrency(payment.amount, payment.currency)}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Gateway</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{payment.gateway || 'unknown'}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Type</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{paymentTypeLabel(payment.transactionType)}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Created</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{formatDateTime(payment.createdAt)}</p>
        </div>
      </div>

      <div className="space-y-1 text-xs text-muted">
        <p className="break-all">{paymentProductLabel(payment)}</p>
        {payment.quoteId ? <p className="break-all font-mono">Quote {payment.quoteId}</p> : null}
      </div>
    </div>
  );

  const providerSignalMobileCardRender = (signal: AdminBillingProviderLifecycleSignal) => (
    <div className="space-y-3">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <p className="truncate font-semibold text-admin-fg-strong">{signal.eventType}</p>
          <p className="truncate font-mono text-xs text-muted">{signal.maskedProviderTransactionId ?? signal.maskedProviderEventId}</p>
        </div>
        <Badge variant={providerSignalCorrelationVariant(signal.correlationStatus)}>{labelSummaryKey(signal.correlationStatus)}</Badge>
      </div>

      <div className="grid grid-cols-2 gap-3 text-sm">
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Category</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{labelSummaryKey(signal.category)}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Gateway</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{signal.gateway || 'unknown'}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Processing</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{signal.processingStatus}</p>
        </div>
        <div className="rounded-2xl bg-admin-bg-subtle px-3 py-2">
          <p className="text-2xs uppercase tracking-[0.12em] text-muted">Received</p>
          <p className="mt-1 font-medium text-admin-fg-strong">{formatDateTime(signal.receivedAt)}</p>
        </div>
      </div>

      <div className="space-y-2 text-xs text-muted">
        <div className="flex flex-wrap gap-1.5">
          <Badge variant={providerSignalVerificationVariant(signal.verificationStatus)}>{signal.verificationStatus}</Badge>
          <Badge variant="default">{labelSummaryKey(signal.confidence)} confidence</Badge>
        </div>
        {renderLinkedLocalIds(signal)}
        {signal.integrityFlags.length > 0 ? <p className="break-words">Flags: {signal.integrityFlags.map(labelSummaryKey).join(', ')}</p> : null}
      </div>
    </div>
  );

  const planFilterGroups: FilterGroup[] = [
    {
      id: 'status',
      label: 'Plan Status',
      options: [
        { id: 'active', label: 'Active' },
        { id: 'draft', label: 'Draft' },
        { id: 'inactive', label: 'Inactive' },
        { id: 'archived', label: 'Archived' },
        { id: 'legacy', label: 'Legacy' },
      ],
    },
  ];

  const addOnFilterGroups: FilterGroup[] = [
    {
      id: 'status',
      label: 'Add-on Status',
      options: [
        { id: 'active', label: 'Active' },
        { id: 'draft', label: 'Draft' },
        { id: 'inactive', label: 'Inactive' },
        { id: 'archived', label: 'Archived' },
      ],
    },
  ];

  const couponFilterGroups: FilterGroup[] = [
    {
      id: 'status',
      label: 'Coupon Status',
      options: [
        { id: 'active', label: 'Active' },
        { id: 'draft', label: 'Draft' },
        { id: 'inactive', label: 'Inactive' },
        { id: 'archived', label: 'Archived' },
      ],
    },
  ];

  const subscriptionFilterGroups: FilterGroup[] = [
    {
      id: 'status',
      label: 'Subscription Status',
      options: [
        { id: 'active', label: 'Active' },
        { id: 'trial', label: 'Trial' },
        { id: 'pending', label: 'Pending' },
        { id: 'past_due', label: 'Past due' },
        { id: 'suspended', label: 'Suspended' },
        { id: 'cancelled', label: 'Cancelled' },
        { id: 'expired', label: 'Expired' },
      ],
    },
  ];

  const redemptionFilterGroups: FilterGroup[] = [
    {
      id: 'status',
      label: 'Redemption Status',
      options: [
        { id: 'pending', label: 'Pending' },
        { id: 'applied', label: 'Applied' },
        { id: 'rejected', label: 'Rejected' },
        { id: 'reversed', label: 'Reversed' },
      ],
    },
  ];

  const invoiceFilterGroups: FilterGroup[] = [
    {
      id: 'status',
      label: 'Invoice Status',
      options: [
        { id: 'paid', label: 'Paid' },
        { id: 'pending', label: 'Pending' },
        { id: 'failed', label: 'Failed' },
      ],
    },
  ];

  // Live gateway options, sourced from the actual payment-gateway catalog so a newly
  // registered PaymentGatewayNames entry appears here without a code change; falls back
  // to FALLBACK_GATEWAY_OPTIONS while paymentGatewayCatalog is still loading, came back
  // empty, or errored. "manual" (ManualPaymentService's own gateway tag for
  // proof-approved orders) is not a catalog row, so it's always appended in code for the
  // Payment filter only — raw provider webhook signals never originate from a manual path.
  const liveGatewayOptions = paymentGatewayCatalog.length > 0
    ? paymentGatewayCatalog.map((gateway) => ({ id: gateway.name, label: gateway.label }))
    : FALLBACK_GATEWAY_OPTIONS;

  const paymentFilterGroups: FilterGroup[] = [
    {
      id: 'status',
      label: 'Payment Status',
      options: [
        { id: 'pending', label: 'Pending' },
        { id: 'completed', label: 'Completed' },
        { id: 'failed', label: 'Failed' },
        { id: 'refunded', label: 'Refunded' },
        { id: 'disputed', label: 'Disputed' },
      ],
    },
    {
      id: 'gateway',
      label: 'Gateway',
      options: [...liveGatewayOptions, { id: 'manual', label: 'Manual (proof-approved)' }],
    },
    {
      id: 'transactionType',
      label: 'Type',
      options: [
        { id: 'subscription_payment', label: 'Subscription payment' },
        { id: 'one_time_purchase', label: 'One-time purchase' },
        { id: 'wallet_top_up', label: 'Wallet top-up' },
        { id: 'refund', label: 'Refund' },
      ],
    },
  ];

  const providerSignalFilterGroups: FilterGroup[] = [
    {
      id: 'category',
      label: 'Category',
      options: [
        { id: 'checkout', label: 'Checkout' },
        { id: 'payment', label: 'Payment' },
        { id: 'subscription', label: 'Subscription' },
        { id: 'invoice', label: 'Invoice' },
        { id: 'refund', label: 'Refund' },
        { id: 'dispute', label: 'Dispute' },
        { id: 'cancellation', label: 'Cancellation' },
        { id: 'unknown', label: 'Unknown' },
      ],
    },
    {
      id: 'gateway',
      label: 'Gateway',
      options: liveGatewayOptions,
    },
    {
      id: 'processingStatus',
      label: 'Processing',
      options: [
        { id: 'received', label: 'Received' },
        { id: 'processing', label: 'Processing' },
        { id: 'completed', label: 'Completed' },
        { id: 'failed', label: 'Failed' },
        { id: 'ignored', label: 'Ignored' },
      ],
    },
    {
      id: 'verificationStatus',
      label: 'Verification',
      options: [
        { id: 'verified', label: 'Verified' },
        { id: 'failed', label: 'Failed' },
        { id: 'legacy', label: 'Legacy' },
      ],
    },
  ];

  function handleSingleFilterChange(
    setter: Dispatch<SetStateAction<Record<string, string[]>>>,
    groupId: string,
    optionId: string,
  ) {
    setter((current) => ({
      ...current,
      [groupId]: current[groupId]?.includes(optionId) ? [] : [optionId],
    }));
  }

  async function reloadBilling() {
    setEntitlementDiagnosticsStatus('loading');
    const diagnosticsPromise = loadEntitlementDiagnostics();
    try {
      const [planItems, addOnItems, couponItems, subscriptionResult, redemptionResult, invoiceResult, paymentResult] = await Promise.all([
        getAdminBillingPlanData({ status: selectedPlanStatus }),
        getAdminBillingAddOnData({ status: selectedAddOnStatus }),
        getAdminBillingCouponData({ status: selectedCouponStatus }),
        getAdminBillingSubscriptionData({ status: selectedSubscriptionStatus, search: subscriptionSearch || undefined, pageSize: 100 }),
        getAdminBillingCouponRedemptionData({ couponCode: redemptionSearch || undefined, pageSize: 100 }),
        getAdminBillingInvoiceData({
          status: selectedInvoiceStatus,
          search: invoiceSearch || undefined,
          pageSize: 100,
        }),
        getAdminBillingPaymentTransactionData({
          status: selectedPaymentStatus,
          gateway: selectedPaymentGateway,
          transactionType: selectedPaymentTransactionType,
          search: paymentSearch || undefined,
          page: paymentPage,
          pageSize: paymentPageSize,
        }),
      ]);

      const redemptionItems = selectedRedemptionStatus ? redemptionResult.items.filter((item) => item.status === selectedRedemptionStatus) : redemptionResult.items;

      setPlans(planItems);
      setAddOns(addOnItems);
      setCoupons(couponItems);
      setSubscriptions(subscriptionResult.items);
      setRedemptions(redemptionItems);
      setInvoices(invoiceResult.items);
      setPaymentTransactions(paymentResult.items);
      setPaymentTotal(paymentResult.total);
      setPageStatus(
        planItems.length > 0 ||
        addOnItems.length > 0 ||
        couponItems.length > 0 ||
        subscriptionResult.items.length > 0 ||
        redemptionItems.length > 0 ||
        invoiceResult.items.length > 0 ||
        paymentResult.items.length > 0
          ? 'success'
          : 'empty',
      );
    } finally {
      const diagnosticsResult = await diagnosticsPromise;
      setEntitlementDiagnostics(diagnosticsResult.data);
      setEntitlementDiagnosticsStatus(diagnosticsResult.status);
    }
  }

  function openPlanEditor(plan?: AdminBillingPlan) {
    setEditingPlanId(plan?.id ?? null);
    setPlanForm(plan ? toPlanForm(plan) : defaultPlanForm);
    setIsPlanModalOpen(true);
  }

  // Edit mode only: Name/Description/"What's included" are derived from Subscriptions & Packages.
  // A new plan's code is not known yet, so its fields stay editable.
  const planCopyManaged = editingPlanId !== null && planForm.packageManaged;
  const managedPackageCode = (editingPlanId ? plans.find((plan) => plan.id === editingPlanId)?.code : undefined) ?? planForm.code;
  // Same rule for add-ons (Packages 30-47 and the AI packages are add-on rows).
  const addOnCopyManaged = editingAddOnId !== null && addOnForm.packageManaged;
  const managedAddOnCode = (editingAddOnId ? addOns.find((addOn) => addOn.id === editingAddOnId)?.code : undefined) ?? addOnForm.code;

  function openAddOnEditor(addOn?: AdminBillingAddOn) {
    setEditingAddOnId(addOn?.id ?? null);
    setAddOnForm(addOn ? toAddOnForm(addOn) : defaultAddOnForm);
    setIsAddOnModalOpen(true);
  }

  function openCouponEditor(coupon?: AdminBillingCoupon) {
    setEditingCouponId(coupon?.id ?? null);
    setCouponForm(coupon ? toCouponForm(coupon) : defaultCouponForm);
    setIsCouponModalOpen(true);
  }

  async function openCatalogHistory(target: CatalogHistoryTarget) {
    const requestId = catalogHistoryRequestRef.current + 1;
    catalogHistoryRequestRef.current = requestId;
    setCatalogHistoryTarget(target);
    setCatalogHistory(null);
    setCatalogHistoryStatus('loading');

    try {
      const history = target.kind === 'plan'
        ? await getAdminBillingPlanVersionHistoryData(target.id)
        : target.kind === 'add_on'
          ? await getAdminBillingAddOnVersionHistoryData(target.id)
          : await getAdminBillingCouponVersionHistoryData(target.id);

      if (catalogHistoryRequestRef.current !== requestId) return;

      if (history.subject.id !== target.id || history.subject.kind !== target.kind) {
        setCatalogHistoryStatus('error');
        setToast({ variant: 'error', message: 'Loaded catalog history did not match the selected item.' });
        return;
      }

      setCatalogHistory(history);
      setCatalogHistoryStatus(history.items.length > 0 ? 'success' : 'empty');
    } catch (error) {
      if (catalogHistoryRequestRef.current !== requestId) return;
      console.error(error);
      setCatalogHistoryStatus('error');
      setToast({ variant: 'error', message: 'Unable to load catalog version history.' });
    }
  }

  function closeCatalogHistory() {
    catalogHistoryRequestRef.current += 1;
    setCatalogHistoryTarget(null);
    setCatalogHistory(null);
    setCatalogHistoryStatus('empty');
  }

  async function openInvoiceEvidence(invoice: AdminBillingInvoice) {
    const requestId = invoiceEvidenceRequestRef.current + 1;
    invoiceEvidenceRequestRef.current = requestId;
    setInvoiceEvidenceTarget({ id: invoice.id, userName: invoice.userName, plan: invoice.plan });
    setInvoiceEvidence(null);
    setInvoiceEvidenceStatus('loading');

    try {
      const evidence = await getAdminBillingInvoiceEvidenceData(invoice.id);
      if (invoiceEvidenceRequestRef.current !== requestId) return;

      if (evidence.invoice.id !== invoice.id) {
        setInvoiceEvidenceStatus('error');
        setToast({ variant: 'error', message: 'Loaded invoice evidence did not match the selected invoice.' });
        return;
      }

      setInvoiceEvidence(evidence);
      setInvoiceEvidenceStatus('success');
    } catch (error) {
      if (invoiceEvidenceRequestRef.current !== requestId) return;
      console.error(error);
      setInvoiceEvidenceStatus('error');
      setToast({ variant: 'error', message: 'Unable to load invoice evidence.' });
    }
  }

  function closeInvoiceEvidence() {
    invoiceEvidenceRequestRef.current += 1;
    setInvoiceEvidenceTarget(null);
    setInvoiceEvidence(null);
    setInvoiceEvidenceStatus('empty');
  }

  async function handleDownloadInvoice(invoiceId: string) {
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
      setToast({ variant: 'success', message: 'Invoice download started.' });
    } catch {
      setToast({ variant: 'error', message: 'Unable to download that invoice.' });
    } finally {
      if (objectUrl) URL.revokeObjectURL(objectUrl);
      setDownloadingInvoiceId(null);
    }
  }

  async function handleSavePlan() {
    // Destructive intent? archive requires explicit confirmation.
    if (planForm.status === 'archived') {
      const isAlreadyArchived = editingPlanId
        ? plans.find((p) => p.id === editingPlanId)?.status === 'archived'
        : false;
      if (!isAlreadyArchived && pendingDestructive?.kind !== 'archive-plan') {
        setPendingDestructive({ kind: 'archive-plan', status: 'archived' });
        setDestructiveConfirmInput('');
        return;
      }
    }

    // A blank price is not 0: toNumber('') would publish a free plan.
    const price = parseBillingPrice(planForm.price);
    if (price === null) {
      setToast({ variant: 'error', message: 'Enter a price of 0 or more, for example 49 or 49.99.' });
      return;
    }

    setIsSavingPlan(true);
    try {
      const payload = {
        code: normalizedCode(planForm.code || planForm.name),
        name: planForm.name,
        description: planForm.description,
        price,
        currency: planForm.currency,
        interval: planForm.interval,
        durationMonths: toNumber(planForm.durationMonths, 1),
        includedCredits: toNumber(planForm.includedCredits),
        displayOrder: toNumber(planForm.displayOrder),
        isVisible: planForm.isVisible,
        isRenewable: planForm.isRenewable,
        trialDays: toNumber(planForm.trialDays),
        diagnosticMockEntitlement: planForm.diagnosticMockEntitlement,
        status: planForm.status,
        includedSubtestsJson: jsonList(planForm.includedSubtestsText),
        entitlementsJson: safeJsonObject(planForm.entitlementsJson),
        // OET 2026 catalog fields
        originalPriceGbp: planForm.originalPriceGbp.trim() === '' ? null : toNumber(planForm.originalPriceGbp),
        accessDurationDays: toNumber(planForm.accessDurationDays, 180),
        writingAddonsEnabled: planForm.writingAddonsEnabled,
        speakingAddonsEnabled: planForm.speakingAddonsEnabled,
        speakingPracticeAccessEnabled: planForm.speakingPracticeAccessEnabled,
        tutorBookDiscountEnabled: planForm.tutorBookDiscountEnabled,
        profession: planForm.profession,
        productCategory: planForm.productCategory,
        dashboardModulesJson: jsonList(planForm.dashboardModulesText),
        bundledWritingAssessments: toNumber(planForm.bundledWritingAssessments),
        bundledSpeakingSessions: toNumber(planForm.bundledSpeakingSessions),
        bundledAiCredits: toNumber(planForm.bundledAiCredits),
        bundledTutorBook: planForm.bundledTutorBook,
        bundledBasicEnglish: planForm.bundledBasicEnglish,
        isDraft: planForm.isDraft,
        extensionAllowed: planForm.extensionAllowed,
        recallUpdatesEnabled: planForm.recallUpdatesEnabled,
        comparisonFeaturesJson: jsonLineList(planForm.comparisonFeaturesText),
      };

      let createdCode: string | null = null;
      if (editingPlanId) {
        await updateAdminBillingPlan(editingPlanId, payload);
      } else {
        const created = await createAdminBillingPlan(payload);
        // The server auto-creates the package record; prefer the code it stored over the typed one.
        createdCode = (typeof created?.code === 'string' && created.code) || payload.code || null;
      }

      await reloadBilling();
      setIsPlanModalOpen(false);
      setPlanForm(defaultPlanForm);
      setEditingPlanId(null);
      setPendingDestructive(null);
      setConflict(null);
      if (!editingPlanId) setLinkedPlanCode(createdCode);
      setToast({
        variant: 'success',
        message: editingPlanId
          ? 'Billing plan updated successfully.'
          : 'Billing plan created and linked to Subscriptions & Packages.',
      });
    } catch (error) {
      console.error(error);
      if (isConflictError(error)) {
        setConflict({ entity: 'plan', detail: error instanceof Error ? error.message : undefined });
        setPendingDestructive(null);
      } else {
        setToast({ variant: 'error', message: 'Unable to save this billing plan.' });
      }
    } finally {
      setIsSavingPlan(false);
    }
  }

  async function handleSaveAddOn() {
    if (addOnForm.status === 'archived') {
      const isAlreadyArchived = editingAddOnId
        ? addOns.find((a) => a.id === editingAddOnId)?.status === 'archived'
        : false;
      if (!isAlreadyArchived && pendingDestructive?.kind !== 'archive-add-on') {
        setPendingDestructive({ kind: 'archive-add-on', status: 'archived' });
        setDestructiveConfirmInput('');
        return;
      }
    }

    // A blank price is not 0: toNumber('') would publish a free add-on.
    const price = parseBillingPrice(addOnForm.price);
    if (price === null) {
      setToast({ variant: 'error', message: 'Enter a price of 0 or more, for example 49 or 49.99.' });
      return;
    }

    setIsSavingAddOn(true);
    try {
      const payload = {
        code: normalizedCode(addOnForm.code || addOnForm.name),
        name: addOnForm.name,
        description: addOnForm.description,
        price,
        currency: addOnForm.currency,
        interval: addOnForm.interval,
        durationDays: toNumber(addOnForm.durationDays),
        grantCredits: toNumber(addOnForm.grantCredits),
        displayOrder: toNumber(addOnForm.displayOrder),
        isRecurring: addOnForm.isRecurring,
        appliesToAllPlans: addOnForm.appliesToAllPlans,
        isStackable: addOnForm.isStackable,
        quantityStep: toNumber(addOnForm.quantityStep, 1),
        maxQuantity: toOptionalNumber(addOnForm.maxQuantity),
        status: addOnForm.status,
        compatiblePlanCodesJson: jsonList(addOnForm.compatiblePlanCodesText),
        grantEntitlementsJson: safeJsonObject(addOnForm.grantEntitlementsJson),
        // OET 2026 catalog fields
        originalPriceGbp: addOnForm.originalPriceGbp.trim() === '' ? null : toNumber(addOnForm.originalPriceGbp),
        addonKind: addOnForm.addonKind,
        requiresEligibleParent: addOnForm.requiresEligibleParent,
        eligibilityFlag: addOnForm.eligibilityFlag,
        lettersGranted: toNumber(addOnForm.lettersGranted),
        sessionsGranted: toNumber(addOnForm.sessionsGranted),
      };

      if (editingAddOnId) {
        await updateAdminBillingAddOn(editingAddOnId, payload);
      } else {
        await createAdminBillingAddOn(payload);
      }

      await reloadBilling();
      setIsAddOnModalOpen(false);
      setAddOnForm(defaultAddOnForm);
      setEditingAddOnId(null);
      setPendingDestructive(null);
      setConflict(null);
      setToast({ variant: 'success', message: editingAddOnId ? 'Billing add-on updated successfully.' : 'Billing add-on created successfully.' });
    } catch (error) {
      console.error(error);
      if (isConflictError(error)) {
        setConflict({ entity: 'add-on', detail: error instanceof Error ? error.message : undefined });
        setPendingDestructive(null);
      } else {
        setToast({ variant: 'error', message: 'Unable to save this billing add-on.' });
      }
    } finally {
      setIsSavingAddOn(false);
    }
  }

  async function handleSaveCoupon() {
    if (couponForm.status === 'archived') {
      const isAlreadyArchived = editingCouponId
        ? coupons.find((c) => c.id === editingCouponId)?.status === 'archived'
        : false;
      if (!isAlreadyArchived && pendingDestructive?.kind !== 'expire-coupon') {
        setPendingDestructive({ kind: 'expire-coupon', status: 'archived' });
        setDestructiveConfirmInput('');
        return;
      }
    }

    setIsSavingCoupon(true);
    try {
      const payload = {
        code: normalizedCode(couponForm.code || couponForm.name),
        name: couponForm.name,
        description: couponForm.description,
        discountType: couponForm.discountType,
        discountValue: toNumber(couponForm.discountValue),
        currency: couponForm.currency,
        startsAt: fromLocalDateTimeValue(couponForm.startsAt),
        endsAt: fromLocalDateTimeValue(couponForm.endsAt),
        usageLimitTotal: toOptionalNumber(couponForm.usageLimitTotal),
        usageLimitPerUser: toOptionalNumber(couponForm.usageLimitPerUser),
        minimumSubtotal: toOptionalNumber(couponForm.minimumSubtotal),
        isStackable: couponForm.isStackable,
        status: couponForm.status,
        applicablePlanCodesJson: jsonList(couponForm.applicablePlanCodesText),
        applicableAddOnCodesJson: jsonList(couponForm.applicableAddOnCodesText),
        notes: couponForm.notes.trim() || null,
        couponVariant: couponForm.couponVariant,
        variantMetadataJson: couponForm.variantMetadataJson || null,
      };

      if (editingCouponId) {
        await updateAdminBillingCoupon(editingCouponId, payload);
      } else {
        await createAdminBillingCoupon(payload);
      }

      await reloadBilling();
      setIsCouponModalOpen(false);
      setCouponForm(defaultCouponForm);
      setEditingCouponId(null);
      setPendingDestructive(null);
      setConflict(null);
      setToast({ variant: 'success', message: editingCouponId ? 'Billing coupon updated successfully.' : 'Billing coupon created successfully.' });
    } catch (error) {
      console.error(error);
      if (isConflictError(error)) {
        setConflict({ entity: 'coupon', detail: error instanceof Error ? error.message : undefined });
        setPendingDestructive(null);
      } else {
        setToast({ variant: 'error', message: 'Unable to save this billing coupon.' });
      }
    } finally {
      setIsSavingCoupon(false);
    }
  }

  if (!isAuthenticated || role !== 'admin') return null;

  if (!canReadBilling) {
    return (
      <AdminRouteWorkspace role="main" aria-label="Billing operations">
        <NoBillingPermission requiredPermission={AdminPermission.BillingRead} />
      </AdminRouteWorkspace>
    );
  }

  return (
    <AdminRouteWorkspace role="main" aria-label="Billing operations">
      {toast ? <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} /> : null}

      <AdminOperationsLayout
        title="Billing Operations"
        description="Manage subscription plans, add-ons, coupons, subscriptions, and invoices with live backend data."
        breadcrumbs={[{ label: 'Admin', href: '/admin' }, { label: 'Billing Operations' }]}
        actions={
          <>
            <Button variant="outline" asChild startIcon={<CreditCard className="h-4 w-4" />}>
              <Link href="/admin/billing/pricing">Pricing hub →</Link>
            </Button>
            <Button onClick={() => openPlanEditor()} startIcon={<CreditCard className="h-4 w-4" />} disabled={!canWriteCatalog}>
              Create Plan
            </Button>
            <Button variant="outline" onClick={() => openAddOnEditor()} startIcon={<Package className="h-4 w-4" />} disabled={!canWriteCatalog}>
              Create Add-on
            </Button>
            <Button variant="outline" onClick={() => openCouponEditor()} startIcon={<Ticket className="h-4 w-4" />} disabled={!canWriteCatalog}>
              Create Coupon
            </Button>
            <Button variant="outline" asChild startIcon={<FileText className="h-4 w-4" />}>
              <Link href="/admin/audit-logs?search=billing" data-testid="billing-audit-log-link">Audit log</Link>
            </Button>
          </>
        }
        kpis={
          <KpiStrip className="lg:grid-cols-4 xl:grid-cols-7">
            <KpiTile label="Monthly Revenue" value={formatCurrency(metrics.totalMRR)} icon={<DollarSign className="h-4 w-4" />} tone="success" />
            <KpiTile label="Subscribers" value={metrics.totalSubscribers} icon={<Users className="h-4 w-4" />} tone="primary" />
            <KpiTile label="Active Subscriptions" value={metrics.activeSubscriptions} icon={<Users className="h-4 w-4" />} tone="info" />
            <KpiTile label="Active Plans" value={metrics.activePlans} icon={<CreditCard className="h-4 w-4" />} tone="default" />
            <KpiTile label="Active Add-ons" value={metrics.activeAddOns} icon={<Package className="h-4 w-4" />} tone="default" />
            <KpiTile label="Active Coupons" value={metrics.activeCoupons} icon={<Ticket className="h-4 w-4" />} tone="default" />
            <KpiTile label="Failed Invoices" value={metrics.failedInvoices} icon={<Receipt className="h-4 w-4" />} tone={(metrics.failedInvoices > 0 ? 'danger' : 'default') as KpiTone} />
          </KpiStrip>
        }
        primaryGrid={
          <div className="space-y-6">
            {conflict ? (
              <BillingConflictBanner
                entityLabel={conflict.entity}
                detail={conflict.detail}
                onReload={() => {
                  setConflict(null);
                  void reloadBilling();
                }}
                onDismiss={() => setConflict(null)}
              />
            ) : null}

            <AsyncStateWrapper
              status={pageStatus}
              onRetry={() => setRetryNonce((current) => current + 1)}
              emptyContent={
                <EmptyState
                  illustration={<Receipt />}
                  title="No billing records found"
                  description="Create a plan or wait for invoices to populate the admin billing workspace."
                  primaryAction={{ label: 'Create Plan', onClick: () => setIsPlanModalOpen(true) }}
                />
              }
            >

        <AdminRoutePanel
          title="Entitlement diagnostics"
          description="Read-only checks for billing plans, subscriptions, AI quota mapping, and legacy entitlement data."
          actions={
            entitlementDiagnostics ? (
              <Badge variant={entitlementDiagnostics.summary.totalWarnings > 0 ? 'warning' : 'success'}>
                {entitlementDiagnostics.summary.totalWarnings} warnings
              </Badge>
            ) : null
          }
        >
          <div role="status" aria-live="polite" className="space-y-4">
            {entitlementDiagnosticsStatus === 'loading' ? (
              <div className="rounded-lg border border-dashed border-border bg-admin-bg-subtle px-4 py-5 text-sm text-muted">
                Loading entitlement diagnostics...
              </div>
            ) : null}

            {entitlementDiagnosticsStatus === 'error' ? (
              <InlineAlert variant="warning" title="Diagnostics unavailable">
                Billing operations loaded, but entitlement diagnostics could not be refreshed.
              </InlineAlert>
            ) : null}

            {entitlementDiagnosticsStatus === 'success' && entitlementDiagnostics ? (
              entitlementDiagnostics.summary.totalWarnings === 0 ? (
                <InlineAlert variant="success" title="No entitlement warnings detected">
                  Billing plans, active subscriptions, and AI quota mappings are aligned with the current diagnostics checks.
                </InlineAlert>
              ) : (
                <>
                  <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
                    {diagnosticsSummaryItems.map((item) => (
                      <div
                        key={item.label}
                        className={item.tone === 'danger'
                          ? 'rounded-admin border border-[var(--admin-danger-tint-strong)] bg-[var(--admin-danger-tint)] px-4 py-3'
                          : 'rounded-admin border border-[var(--admin-warning-tint-strong)] bg-[var(--admin-warning-tint)] px-4 py-3'}
                      >
                        <p className={item.tone === 'danger' ? 'text-2xl font-bold tabular-nums text-admin-danger' : 'text-2xl font-bold tabular-nums text-[var(--admin-warning-hover)]'}>
                          {item.value}
                        </p>
                        <p className="mt-1 text-xs font-semibold text-admin-fg-strong">
                          {item.label}
                        </p>
                      </div>
                    ))}
                  </div>

                  <div className="space-y-3">
                    {diagnosticsWarningChecks.map((check) => (
                      <div key={check.key} className="rounded-lg border border-border bg-surface px-4 py-3 shadow-sm">
                        <div className="flex flex-col gap-2 sm:flex-row sm:items-center sm:justify-between">
                          <div className="flex items-center gap-2">
                            <AlertTriangle className={check.severity === 'danger' ? 'h-4 w-4 text-admin-danger' : 'h-4 w-4 text-admin-warning'} aria-hidden="true" />
                            <p className="text-sm font-semibold text-admin-fg-strong">{check.label}</p>
                          </div>
                          <Badge variant={check.severity === 'danger' ? 'danger' : 'warning'}>{check.count}</Badge>
                        </div>
                        {check.examples.length > 0 ? (
                          <div className="mt-3 space-y-2">
                            {check.examples.map((example) => (
                              <div key={`${check.key}-${example.subjectType}-${example.subjectId}`} className="rounded-md bg-admin-bg-subtle px-3 py-2">
                                <div className="flex flex-wrap items-center gap-2">
                                  <Badge variant="default">{example.subjectType}</Badge>
                                  <span className="text-sm font-semibold text-foreground">{example.subjectName || example.subjectCode}</span>
                                  <span className="text-xs text-muted">{example.subjectCode}</span>
                                </div>
                                <p className="mt-1 text-sm leading-6 text-muted">{example.message}</p>
                              </div>
                            ))}
                          </div>
                        ) : null}
                      </div>
                    ))}
                  </div>

                  {entitlementDiagnostics.generatedAt ? (
                    <p className="text-xs text-muted">Generated {new Date(entitlementDiagnostics.generatedAt).toLocaleString()}</p>
                  ) : null}
                </>
              )
            ) : null}
          </div>
        </AdminRoutePanel>

        <AdminRoutePanel
          title="Subscription Plans"
          description="Live plan data from the admin billing plan endpoint."
          actions={<Button variant="outline" size="sm" onClick={() => openPlanEditor()} disabled={!canWriteCatalog}>Create Plan</Button>}
        >
          {linkedPlanCode ? (
            <InlineAlert
              variant="success"
              title="Plan linked to Subscriptions & Packages"
              live="polite"
              dismissible
              onDismiss={() => setLinkedPlanCode(null)}
              className="mb-4"
              action={
                <Link
                  href={`/admin/billing/pricing?tab=packages&code=${encodeURIComponent(linkedPlanCode)}`}
                  className="text-sm font-semibold text-primary hover:underline"
                  data-testid="billing-plan-linked-package-link"
                >
                  Open {linkedPlanCode} in Subscriptions &amp; Packages
                </Link>
              }
            >
              A package record was created for this plan. Set its learner-facing name, description and features there.
            </InlineAlert>
          ) : null}
          <FilterBar groups={planFilterGroups} selected={planFilters} onChange={(groupId, optionId) => handleSingleFilterChange(setPlanFilters, groupId, optionId)} onClear={() => setPlanFilters({ status: [] })} />
          <DataTable columns={planColumns} data={plans} keyExtractor={(plan) => plan.id} mobileCardRender={planMobileCardRender} />
        </AdminRoutePanel>

        <AdminRoutePanel
          title="Add-ons"
          description="Manage review-credit packs and other purchasable subscription items."
          actions={<Button variant="outline" size="sm" onClick={() => openAddOnEditor()} disabled={!canWriteCatalog}>Create Add-on</Button>}
        >
          <FilterBar groups={addOnFilterGroups} selected={addOnFilters} onChange={(groupId, optionId) => handleSingleFilterChange(setAddOnFilters, groupId, optionId)} onClear={() => setAddOnFilters({ status: [] })} />
          <DataTable columns={addOnColumns} data={addOns} keyExtractor={(addOn) => addOn.id} mobileCardRender={addOnMobileCardRender} />
        </AdminRoutePanel>

        <AdminRoutePanel
          title="Coupons"
          description="Create and edit promo codes, limits, validity windows, and scope rules."
          actions={<Button variant="outline" size="sm" onClick={() => openCouponEditor()} disabled={!canWriteCatalog}>Create Coupon</Button>}
        >
          <FilterBar groups={couponFilterGroups} selected={couponFilters} onChange={(groupId, optionId) => handleSingleFilterChange(setCouponFilters, groupId, optionId)} onClear={() => setCouponFilters({ status: [] })} />
          <DataTable columns={couponColumns} data={coupons} keyExtractor={(coupon) => coupon.id} mobileCardRender={couponMobileCardRender} />
        </AdminRoutePanel>

        <AdminRoutePanel
          title="Subscriptions"
          description="Manage active learner subscriptions: change plan, extend renewal, cancel, reactivate, or override status. Every action is audited."
          actions={<Button variant="outline" size="sm" onClick={() => openSubscriptionAction({ kind: 'create' })} disabled={!canWriteSubscriptions}>Create Subscription</Button>}
        >
          <div className="max-w-md">
            <div className="relative">
              <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
              <Input placeholder="Search by user or plan" value={subscriptionSearch} onChange={(event) => setSubscriptionSearch(event.target.value)} className="pl-9" />
            </div>
          </div>
          <FilterBar groups={subscriptionFilterGroups} selected={subscriptionFilters} onChange={(groupId, optionId) => handleSingleFilterChange(setSubscriptionFilters, groupId, optionId)} onClear={() => setSubscriptionFilters({ status: [] })} />
          <DataTable columns={subscriptionColumns} data={subscriptions} keyExtractor={(subscription) => subscription.id} mobileCardRender={subscriptionMobileCardRender} selectable selectedKeys={selectedKeys} onSelectionChange={setSelectedKeys} />
          <BulkActionBar
            selectedCount={selectedKeys.size}
            onClearSelection={() => setSelectedKeys(new Set())}
            actions={[
              { key: 'cancel', label: 'Cancel selected', variant: 'danger', onClick: () => {} },
            ]}
          />
        </AdminRoutePanel>

        <AdminRoutePanel
          title="Coupon Redemptions"
          description="Track which coupons were used and how much discount was granted."
        >
          <div className="max-w-md">
            <div className="relative">
              <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
              <Input placeholder="Filter by coupon code" value={redemptionSearch} onChange={(event) => setRedemptionSearch(event.target.value)} className="pl-9" />
            </div>
          </div>
          <FilterBar groups={redemptionFilterGroups} selected={redemptionFilters} onChange={(groupId, optionId) => handleSingleFilterChange(setRedemptionFilters, groupId, optionId)} onClear={() => setRedemptionFilters({ status: [] })} />
          <DataTable columns={redemptionColumns} data={redemptions} keyExtractor={(redemption) => redemption.id} mobileCardRender={redemptionMobileCardRender} />
        </AdminRoutePanel>

        <AdminRoutePanel title="Invoices" description="Search and filter real invoice records by status and learner reference.">
          <div className="max-w-md">
            <div className="relative">
              <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
              <Input placeholder="Search by user or plan description" value={invoiceSearch} onChange={(event) => setInvoiceSearch(event.target.value)} className="pl-9" />
            </div>
          </div>
          <FilterBar groups={invoiceFilterGroups} selected={invoiceFilters} onChange={(groupId, optionId) => handleSingleFilterChange(setInvoiceFilters, groupId, optionId)} onClear={() => { setInvoiceFilters({ status: [] }); setInvoiceSearch(''); }} />
          <DataTable columns={invoiceColumns} data={invoices} keyExtractor={(invoice) => invoice.id} mobileCardRender={invoiceMobileCardRender} />
        </AdminRoutePanel>

        <AdminRoutePanel title="Payment Transactions" description="Read-only payment activity from checkout and wallet top-up attempts.">
          <div className="max-w-md">
            <div className="relative">
              <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
              <Input placeholder="Search learner, quote, product, or gateway ID" value={paymentSearch} onChange={(event) => setPaymentSearch(event.target.value)} className="pl-9" />
            </div>
          </div>
          <FilterBar
            groups={paymentFilterGroups}
            selected={paymentFilters}
            onChange={(groupId, optionId) => handleSingleFilterChange(setPaymentFilters, groupId, optionId)}
            onClear={() => { setPaymentFilters({ status: [], gateway: [], transactionType: [] }); setPaymentSearch(''); }}
          />
          <DataTable
            aria-label="Payment transactions"
            columns={paymentColumns}
            data={paymentTransactions}
            keyExtractor={(payment) => payment.id}
            mobileCardRender={paymentMobileCardRender}
            emptyMessage={paymentSearch || selectedPaymentStatus || selectedPaymentGateway || selectedPaymentTransactionType ? 'No payment transactions match the current filters.' : 'No payment transactions recorded yet.'}
          />
          <Pagination
            page={paymentPage}
            pageSize={paymentPageSize}
            total={paymentTotal}
            onPageChange={setPaymentPage}
            onPageSizeChange={setPaymentPageSize}
            pageSizeOptions={[20, 50, 100]}
            itemLabel="payment transaction"
            itemLabelPlural="payment transactions"
          />
        </AdminRoutePanel>

        <AdminRoutePanel title="Provider Lifecycle Signals" description="Read-only provider webhook lifecycle signals correlated against local billing evidence.">
          <div className="max-w-md">
            <div className="relative">
              <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
              <Input placeholder="Search event, provider ID, or normalized status" value={providerSignalSearch} onChange={(event) => setProviderSignalSearch(event.target.value)} className="pl-9" />
            </div>
          </div>
          <FilterBar
            groups={providerSignalFilterGroups}
            selected={providerSignalFilters}
            onChange={(groupId, optionId) => handleSingleFilterChange(setProviderSignalFilters, groupId, optionId)}
            onClear={() => { setProviderSignalFilters({ category: [], gateway: [], processingStatus: [], verificationStatus: [] }); setProviderSignalSearch(''); }}
          />

          {providerSignalStatus === 'loading' ? (
            <div className="rounded-lg border border-dashed border-border bg-admin-bg-subtle px-4 py-5 text-sm text-muted" role="status" aria-live="polite">
              Loading provider lifecycle signals...
            </div>
          ) : null}

          {providerSignalStatus === 'error' ? (
            <InlineAlert variant="warning" title="Provider signals unavailable">
              Billing operations loaded, but provider lifecycle signals could not be refreshed.
            </InlineAlert>
          ) : null}

          {providerSignalStatus === 'success' || providerSignalStatus === 'empty' ? (
            <>
              <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
                {providerSignalSummaryItems.map((item) => (
                  <div
                    key={item.label}
                    className={item.tone === 'danger'
                      ? 'rounded-admin border border-[var(--admin-danger-tint-strong)] bg-[var(--admin-danger-tint)] px-4 py-3'
                      : item.tone === 'warning'
                        ? 'rounded-admin border border-[var(--admin-warning-tint-strong)] bg-[var(--admin-warning-tint)] px-4 py-3'
                        : 'rounded-admin border border-admin-border bg-admin-bg-subtle px-4 py-3'}
                  >
                    <div className="flex items-center gap-2">
                      {item.icon}
                      <p className={item.tone === 'danger'
                        ? 'text-2xl font-bold tabular-nums text-admin-danger'
                        : item.tone === 'warning'
                          ? 'text-2xl font-bold tabular-nums text-[var(--admin-warning-hover)]'
                          : 'text-2xl font-bold tabular-nums text-admin-fg-strong'}
                      >
                        {item.value.toLocaleString()}
                      </p>
                    </div>
                    <p className={item.tone === 'danger' || item.tone === 'warning'
                      ? 'mt-1 text-xs font-semibold text-admin-fg-strong'
                      : 'mt-1 text-xs font-semibold text-admin-fg-muted'}
                    >
                      {item.label}
                    </p>
                  </div>
                ))}
              </div>

              <DataTable
                aria-label="Provider lifecycle signals"
                columns={providerSignalColumns}
                data={providerSignals}
                keyExtractor={(signal) => signal.id}
                mobileCardRender={providerSignalMobileCardRender}
                emptyMessage={providerSignalSearch || selectedProviderSignalCategory || selectedProviderSignalGateway || selectedProviderSignalProcessingStatus || selectedProviderSignalVerificationStatus ? 'No provider lifecycle signals match the current filters.' : 'No provider lifecycle signals recorded yet.'}
              />
              <Pagination
                page={providerSignalPage}
                pageSize={providerSignalPageSize}
                total={providerSignalTotal}
                onPageChange={setProviderSignalPage}
                onPageSizeChange={setProviderSignalPageSize}
                pageSizeOptions={[20, 50, 100]}
                itemLabel="provider signal"
                itemLabelPlural="provider signals"
              />
            </>
          ) : null}
        </AdminRoutePanel>
            </AsyncStateWrapper>
          </div>
        }
      />

      <Drawer
        open={catalogHistoryTarget !== null}
        onClose={closeCatalogHistory}
        title="Catalog Version History"
        className="sm:max-w-2xl"
      >
        {catalogHistoryTarget ? (
          <div className="space-y-5">
            <div className="border-b border-border pb-4">
              <div className="flex flex-wrap items-center gap-2">
                <Badge variant="default">{catalogHistory?.subject.kind.replace('_', ' ') ?? catalogHistoryTarget.kind.replace('_', ' ')}</Badge>
                {catalogHistory?.subject.activeVersionNumber ? <Badge variant="info">Active v{catalogHistory.subject.activeVersionNumber}</Badge> : null}
                {catalogHistory?.subject.versionCount ? <Badge variant="default">{catalogHistory.subject.versionCount} versions</Badge> : null}
              </div>
              <h2 className="mt-3 text-lg font-semibold text-admin-fg-strong">{catalogHistory?.subject.name ?? catalogHistoryTarget.name}</h2>
              <p className="mt-1 text-xs uppercase tracking-[0.12em] text-muted">{catalogHistory?.subject.code ?? catalogHistoryTarget.code}</p>
            </div>

            {catalogHistoryStatus === 'loading' ? (
              <div className="space-y-3" role="status" aria-live="polite">
                {[0, 1, 2].map((item) => (
                  <div key={item} className="h-24 animate-pulse rounded-lg bg-admin-bg-subtle" />
                ))}
              </div>
            ) : null}

            {catalogHistoryStatus === 'error' ? (
              <EmptyState
                icon={<HistoryIcon className="h-10 w-10 text-muted" />}
                title="Version history unavailable"
                description="Refresh the page or try the selected catalog item again."
              />
            ) : null}

            {catalogHistoryStatus === 'empty' ? (
              <EmptyState
                icon={<HistoryIcon className="h-10 w-10 text-muted" />}
                title="No versions found"
                description="This catalog item does not have recorded version rows yet."
              />
            ) : null}

            {catalogHistoryStatus === 'success' && catalogHistory ? (
              <div className="space-y-4">
                {catalogHistory.items.map((version) => {
                  const safeSummary = filterCatalogVersionSummary(version.summary);
                  const summaryEntries = Object.entries(safeSummary)
                    .filter(([, value]) => value !== null && value !== undefined && value !== '')
                    .slice(0, 6);

                  return (
                    <div key={version.id} className="relative border-l border-border pl-4">
                      <span className="absolute -left-1.5 top-2 h-3 w-3 rounded-full border-2 border-admin-bg-surface bg-admin-primary" aria-hidden="true" />
                      <div className="space-y-3 rounded-lg border border-border bg-surface p-4 shadow-sm">
                        <div className="flex flex-wrap items-start justify-between gap-3">
                          <div>
                            <div className="flex flex-wrap items-center gap-2">
                              <Badge variant={version.isActive ? 'success' : 'muted'}>v{version.versionNumber}</Badge>
                              {version.isLatest ? <Badge variant="info">Latest</Badge> : null}
                              <Badge variant={version.status === 'active' ? 'success' : version.status === 'archived' ? 'danger' : 'muted'}>{version.status}</Badge>
                            </div>
                            <p className="mt-2 font-medium text-admin-fg-strong">{version.name}</p>
                            <p className="text-xs uppercase tracking-[0.12em] text-muted">{version.code}</p>
                          </div>
                          <div className="text-right text-xs text-muted">
                            <p>{new Date(version.createdAt).toLocaleString()}</p>
                            <p>{version.createdByAdminName ?? version.createdByAdminId ?? 'System'}</p>
                          </div>
                        </div>

                        {version.description ? <p className="text-sm text-muted">{version.description}</p> : null}

                        {summaryEntries.length > 0 ? (
                          <dl className="grid gap-2 text-sm sm:grid-cols-2">
                            {summaryEntries.map(([key, value]) => (
                              <div key={key} className="rounded-lg bg-admin-bg-subtle px-3 py-2">
                                <dt className="text-2xs uppercase tracking-[0.12em] text-muted">{labelSummaryKey(key)}</dt>
                                <dd className="mt-1 break-words font-medium text-admin-fg-strong">{formatSummaryValue(value)}</dd>
                              </div>
                            ))}
                          </dl>
                        ) : null}
                      </div>
                    </div>
                  );
                })}
              </div>
            ) : null}
          </div>
        ) : null}
      </Drawer>

      <InvoiceEvidenceDrawer
        target={invoiceEvidenceTarget}
        evidence={invoiceEvidence}
        status={invoiceEvidenceStatus}
        downloadingInvoiceId={downloadingInvoiceId}
        onClose={closeInvoiceEvidence}
        onDownload={(invoiceId) => void handleDownloadInvoice(invoiceId)}
      />

      <Modal
        open={isPlanModalOpen}
        onClose={() => {
          setIsPlanModalOpen(false);
          setEditingPlanId(null);
          setPlanForm(defaultPlanForm);
        }}
        title={editingPlanId ? 'Edit Billing Plan' : 'Create Billing Plan'}
      >
        <div className="space-y-4 py-2">
          <div className="grid gap-4 md:grid-cols-2">
            <Input label="Code" value={planForm.code} onChange={(event) => setPlanForm((current) => ({ ...current, code: event.target.value }))} />
            <Input
              label="Name"
              value={planForm.name}
              onChange={(event) => setPlanForm((current) => ({ ...current, name: event.target.value }))}
              readOnly={planCopyManaged}
              className={planCopyManaged ? 'cursor-not-allowed text-muted' : undefined}
              hint={planCopyManaged ? 'Managed in Subscriptions & Packages.' : undefined}
            />
          </div>
          <Textarea
            label="Description"
            value={planForm.description}
            onChange={(event) => setPlanForm((current) => ({ ...current, description: event.target.value }))}
            readOnly={planCopyManaged}
            className={planCopyManaged ? 'cursor-not-allowed text-muted' : undefined}
            hint={planCopyManaged ? 'Managed in Subscriptions & Packages.' : undefined}
          />
          {planCopyManaged ? (
            <p className="text-xs leading-5 text-muted" data-testid="billing-plan-package-managed-note">
              The learner-facing name, description and &ldquo;What&rsquo;s included&rdquo; list are derived from the package record.{' '}
              <Link
                href={`/admin/billing/pricing?tab=packages&code=${encodeURIComponent(managedPackageCode)}`}
                className="font-medium text-primary hover:underline"
              >
                Edit them in Subscriptions &amp; Packages
              </Link>
              . Price, currency, interval and status stay editable here.
            </p>
          ) : null}
          <div className="grid gap-4 md:grid-cols-3">
            <Input label="Price" type="number" min={0} step="0.01" value={planForm.price} onChange={(event) => setPlanForm((current) => ({ ...current, price: event.target.value }))} />
            <Input label="Currency" value={planForm.currency} onChange={(event) => setPlanForm((current) => ({ ...current, currency: event.target.value.toUpperCase() }))} />
            <Select
              label="Interval"
              value={planForm.interval}
              onChange={(event) => setPlanForm((current) => ({ ...current, interval: event.target.value }))}
              options={[
                { value: 'month', label: 'Monthly' },
                { value: 'year', label: 'Yearly' },
              ]}
            />
          </div>
          <div className="grid gap-4 md:grid-cols-4">
            <Input label="Duration months" type="number" min={1} value={planForm.durationMonths} onChange={(event) => setPlanForm((current) => ({ ...current, durationMonths: event.target.value }))} />
            <Input label="Display order" type="number" min={0} value={planForm.displayOrder} onChange={(event) => setPlanForm((current) => ({ ...current, displayOrder: event.target.value }))} />
            <Input label="Trial days" type="number" min={0} value={planForm.trialDays} onChange={(event) => setPlanForm((current) => ({ ...current, trialDays: event.target.value }))} />
          </div>
          <div className="flex flex-wrap gap-4">
            <Checkbox label="Visible" checked={planForm.isVisible} onChange={(event) => setPlanForm((current) => ({ ...current, isVisible: event.target.checked }))} />
            <Checkbox label="Renewable" checked={planForm.isRenewable} onChange={(event) => setPlanForm((current) => ({ ...current, isRenewable: event.target.checked }))} />
          </div>
          <div className="grid gap-4 md:grid-cols-3">
            <Select
              label="Status"
              value={planForm.status}
              onChange={(event) => setPlanForm((current) => ({ ...current, status: event.target.value }))}
              options={[
                { value: 'active', label: 'Active' },
                { value: 'draft', label: 'Draft' },
                { value: 'inactive', label: 'Inactive' },
                { value: 'archived', label: 'Archived' },
                { value: 'legacy', label: 'Legacy' },
              ]}
            />
            <Select
              label="Diagnostic mock entitlement"
              value={planForm.diagnosticMockEntitlement}
              onChange={(event) => setPlanForm((current) => ({ ...current, diagnosticMockEntitlement: event.target.value }))}
              options={[
                { value: 'unlimited', label: 'Unlimited' },
                { value: 'one_per_lifetime', label: 'One per lifetime' },
                { value: 'one_per_renewal_period', label: 'One per renewal period' },
                { value: 'paid_per_use', label: 'Paid per use' },
                { value: 'disabled', label: 'Disabled' },
              ]}
            />
            <Input label="Included subtests" value={planForm.includedSubtestsText} onChange={(event) => setPlanForm((current) => ({ ...current, includedSubtestsText: event.target.value }))} hint="Comma-separated codes like writing, speaking" />
          </div>

          <ContentScopePanel
            entitlementsJson={planForm.entitlementsJson}
            onChange={(next) => setPlanForm((current) => ({ ...current, entitlementsJson: next }))}
          />

          <Textarea label="Entitlements JSON" value={planForm.entitlementsJson} onChange={(event) => setPlanForm((current) => ({ ...current, entitlementsJson: event.target.value }))} hint="Advanced. Edit the panel above for the standard content-gating fields." />

          <div className="rounded-lg border border-amber-200 bg-amber-50/40 p-4 dark:border-amber-900/40 dark:bg-amber-900/10">
            <h4 className="text-sm font-bold text-amber-900 dark:text-amber-200">OET 2026 catalog fields</h4>
            <p className="mt-0.5 text-xs text-amber-700 dark:text-amber-300/80">
              Controls the public catalogue layout, the three add-on eligibility flags, and bundled grants applied on subscription activation.
            </p>
            <div className="mt-3 grid gap-4 md:grid-cols-3">
              <Input label="Original price £ (was)" type="number" min={0} step="0.01" value={planForm.originalPriceGbp} onChange={(event) => setPlanForm((current) => ({ ...current, originalPriceGbp: event.target.value }))} hint="Strikethrough price. Blank = none." />
              <Input label="Access duration (days)" type="number" min={0} value={planForm.accessDurationDays} onChange={(event) => setPlanForm((current) => ({ ...current, accessDurationDays: event.target.value }))} hint="180 = 6 months. No package can grant more than 180 days — any higher value (including the old 9999 'permanent' sentinel) is silently capped to 180 at grant time." />
              <Select label="Profession" value={planForm.profession} onChange={(event) => setPlanForm((current) => ({ ...current, profession: event.target.value }))}
                options={professionOptions}
                hint="From the canonical signup catalog — a buyer must be registered as this profession to check out."
              />
            </div>
            <div className="mt-3 grid gap-4 md:grid-cols-2">
              <Select label="Product category" value={planForm.productCategory} onChange={(event) => setPlanForm((current) => ({ ...current, productCategory: event.target.value }))}
                options={[
                  { value: '', label: 'Select…' },
                  { value: 'full_course', label: 'Full course' },
                  { value: 'full_course_bundle', label: 'Full course bundle' },
                  { value: 'crash_course', label: 'Crash course' },
                  { value: 'crash_course_bundle', label: 'Crash course bundle' },
                  { value: 'writing_crash', label: 'Writing crash course' },
                  { value: 'writing_crash_bundle', label: 'Writing crash bundle' },
                  { value: 'speaking_crash', label: 'Speaking crash course' },
                  { value: 'speaking_session', label: 'Speaking session' },
                  { value: 'combo_double', label: 'Combo: Double Special' },
                  { value: 'combo_mega', label: 'Combo: Mega Special' },
                  { value: 'foundation', label: 'Foundation' },
                  { value: 'book', label: 'Book' },
                ]}
              />
              <Input label="Dashboard modules" value={planForm.dashboardModulesText} onChange={(event) => setPlanForm((current) => ({ ...current, dashboardModulesText: event.target.value }))} hint="Comma-separated module slugs unlocked on dashboard." />
            </div>
            <div className="mt-3">
              <Textarea
                label={`What's included (${planForm.comparisonFeaturesText.split('\n').filter((line) => line.trim()).length} bullets)`}
                value={planForm.comparisonFeaturesText}
                onChange={(event) => setPlanForm((current) => ({ ...current, comparisonFeaturesText: event.target.value }))}
                rows={6}
                readOnly={planCopyManaged}
                className={planCopyManaged ? 'cursor-not-allowed text-muted' : undefined}
                hint={planCopyManaged
                  ? 'Managed in Subscriptions & Packages.'
                  : "One bullet per line. Shown as the public product card's feature list. Persisted on the linked ContentPackage."}
              />
            </div>
            <div className="mt-4 rounded-md border border-amber-300/40 bg-admin-bg-surface/60 p-3 dark:border-amber-700/40 dark:bg-amber-950/20">
              <p className="text-xs font-semibold uppercase tracking-wider text-amber-800 dark:text-amber-300">Add-on eligibility &amp; access flags</p>
              <div className="mt-2 flex flex-wrap gap-4">
                <Checkbox label="W: Writing letter assessment add-ons" checked={planForm.writingAddonsEnabled} onChange={(event) => setPlanForm((current) => ({ ...current, writingAddonsEnabled: event.target.checked }))} />
                <Checkbox label="S: Human Tutor Speaking session add-ons" checked={planForm.speakingAddonsEnabled} onChange={(event) => setPlanForm((current) => ({ ...current, speakingAddonsEnabled: event.target.checked }))} />
                <Checkbox label="Speaking Practice Card Access" checked={planForm.speakingPracticeAccessEnabled} onChange={(event) => setPlanForm((current) => ({ ...current, speakingPracticeAccessEnabled: event.target.checked }))} />
                <Checkbox label="TB £32: Discounted Tutor Book add-on" checked={planForm.tutorBookDiscountEnabled} onChange={(event) => setPlanForm((current) => ({ ...current, tutorBookDiscountEnabled: event.target.checked }))} />
              </div>
              <p className="mt-2 text-2xs text-admin-fg-muted">
                &ldquo;Human Tutor Speaking&rdquo; (bookable live-tutor sessions) and AI Speaking Credits (self-practice + full mock exam, sold separately as AI Packages) are distinct quotas — see the AI Packages editor for the latter. Speaking Practice Card Access gates ai_self_practice for this plan; disabling it blocks self-practice regardless of any AI credit balance the learner holds. Plans without the Human Tutor Speaking flag cannot book live-tutor sessions at all (server-enforced); AI-credit ownership alone never grants access.
              </p>
            </div>
            <div className="mt-4">
              <p className="text-xs font-semibold uppercase tracking-wider text-amber-800 dark:text-amber-300">Bundled grants on activation</p>
              <div className="mt-2 grid gap-3 md:grid-cols-3">
                <Input label="Writing assessments" type="number" min={0} value={planForm.bundledWritingAssessments} onChange={(event) => setPlanForm((current) => ({ ...current, bundledWritingAssessments: event.target.value }))} />
                <Input label="Human Tutor Speaking sessions" type="number" min={0} value={planForm.bundledSpeakingSessions} onChange={(event) => setPlanForm((current) => ({ ...current, bundledSpeakingSessions: event.target.value }))} hint="Bookable live-tutor sessions, distinct from AI Speaking Credits" />
                <Input
                  label="Gifted Shared AI Credits"
                  type="number"
                  min={0}
                  value={planForm.bundledAiCredits}
                  onChange={(event) => setPlanForm((current) => ({ ...current, bundledAiCredits: event.target.value }))}
                  hint="Gifted Shared AI Credits land in the candidate's universal Shared pool when this Full Course is purchased or assigned. Full Courses use 5."
                />
              </div>
              <div className="mt-2 flex flex-wrap gap-4">
                <Checkbox label="Bundle includes Tutor Book" checked={planForm.bundledTutorBook} onChange={(event) => setPlanForm((current) => ({ ...current, bundledTutorBook: event.target.checked }))} />
                <Checkbox label="Bundle includes Basic English foundation" checked={planForm.bundledBasicEnglish} onChange={(event) => setPlanForm((current) => ({ ...current, bundledBasicEnglish: event.target.checked }))} />
              </div>
            </div>
            <div className="mt-4 flex flex-wrap gap-4">
              <Checkbox label="Draft (hidden from public catalogue)" checked={planForm.isDraft} onChange={(event) => setPlanForm((current) => ({ ...current, isDraft: event.target.checked }))} />
              <Checkbox label="Extension allowed" checked={planForm.extensionAllowed} onChange={(event) => setPlanForm((current) => ({ ...current, extensionAllowed: event.target.checked }))} />
              <Checkbox label="Recall updates enabled" checked={planForm.recallUpdatesEnabled} onChange={(event) => setPlanForm((current) => ({ ...current, recallUpdatesEnabled: event.target.checked }))} />
            </div>
          </div>

          <div className="flex justify-end gap-3 border-t border-border pt-4">
            <Button
              variant="outline"
              onClick={() => {
                setIsPlanModalOpen(false);
                setEditingPlanId(null);
                setPlanForm(defaultPlanForm);
              }}
            >
              Cancel
            </Button>
            <Button onClick={handleSavePlan} loading={isSavingPlan}>
              {editingPlanId ? 'Update Plan' : 'Save Plan'}
            </Button>
          </div>
        </div>
      </Modal>

      <Modal
        open={isAddOnModalOpen}
        onClose={() => {
          setIsAddOnModalOpen(false);
          setEditingAddOnId(null);
          setAddOnForm(defaultAddOnForm);
        }}
        title={editingAddOnId ? 'Edit Add-on' : 'Create Add-on'}
      >
        <div className="space-y-4 py-2">
          <div className="grid gap-4 md:grid-cols-2">
            <Input label="Code" value={addOnForm.code} onChange={(event) => setAddOnForm((current) => ({ ...current, code: event.target.value }))} />
            <Input
              label="Name"
              value={addOnForm.name}
              onChange={(event) => setAddOnForm((current) => ({ ...current, name: event.target.value }))}
              readOnly={addOnCopyManaged}
              className={addOnCopyManaged ? 'cursor-not-allowed text-muted' : undefined}
              hint={addOnCopyManaged ? 'Managed in Subscriptions & Packages.' : undefined}
            />
          </div>
          <Textarea
            label="Description"
            value={addOnForm.description}
            onChange={(event) => setAddOnForm((current) => ({ ...current, description: event.target.value }))}
            readOnly={addOnCopyManaged}
            className={addOnCopyManaged ? 'cursor-not-allowed text-muted' : undefined}
            hint={addOnCopyManaged ? 'Managed in Subscriptions & Packages.' : undefined}
          />
          {addOnCopyManaged ? (
            <p className="text-xs leading-5 text-muted" data-testid="billing-addon-package-managed-note">
              The learner-facing name and description are derived from the package record.{' '}
              <Link
                href={`/admin/billing/pricing?tab=packages&code=${encodeURIComponent(managedAddOnCode)}`}
                className="font-medium text-primary hover:underline"
              >
                Edit them in Subscriptions &amp; Packages
              </Link>
              . Price, currency, interval and status stay editable here.
            </p>
          ) : null}
          <div className="grid gap-4 md:grid-cols-3">
            <Input label="Price" type="number" min={0} step="0.01" value={addOnForm.price} onChange={(event) => setAddOnForm((current) => ({ ...current, price: event.target.value }))} />
            <Input label="Currency" value={addOnForm.currency} onChange={(event) => setAddOnForm((current) => ({ ...current, currency: event.target.value.toUpperCase() }))} />
            <Select
              label="Interval"
              value={addOnForm.interval}
              onChange={(event) => setAddOnForm((current) => ({ ...current, interval: event.target.value }))}
              options={[
                { value: 'one_time', label: 'One-time' },
                { value: 'month', label: 'Monthly' },
                { value: 'year', label: 'Yearly' },
              ]}
            />
          </div>
          <div className="grid gap-4 md:grid-cols-4">
            <Input label="Duration days" type="number" min={0} value={addOnForm.durationDays} onChange={(event) => setAddOnForm((current) => ({ ...current, durationDays: event.target.value }))} />
            <Input label="Grant credits" type="number" min={0} value={addOnForm.grantCredits} onChange={(event) => setAddOnForm((current) => ({ ...current, grantCredits: event.target.value }))} hint="Review credits per purchase (legacy AI-credit counter if the JSON has ai_credits). Not AI Writing/Speaking credits." />
            <Input label="Display order" type="number" min={0} value={addOnForm.displayOrder} onChange={(event) => setAddOnForm((current) => ({ ...current, displayOrder: event.target.value }))} />
            <Input label="Quantity step" type="number" min={1} value={addOnForm.quantityStep} onChange={(event) => setAddOnForm((current) => ({ ...current, quantityStep: event.target.value }))} />
          </div>
          <div className="grid gap-4 md:grid-cols-2">
            <Input label="Max quantity" type="number" min={0} value={addOnForm.maxQuantity} onChange={(event) => setAddOnForm((current) => ({ ...current, maxQuantity: event.target.value }))} />
            <Select
              label="Status"
              value={addOnForm.status}
              onChange={(event) => setAddOnForm((current) => ({ ...current, status: event.target.value }))}
              options={[
                { value: 'active', label: 'Active' },
                { value: 'draft', label: 'Draft' },
                { value: 'inactive', label: 'Inactive' },
                { value: 'archived', label: 'Archived' },
              ]}
            />
          </div>
          <div className="flex flex-wrap gap-4">
            <Checkbox label="Recurring" checked={addOnForm.isRecurring} onChange={(event) => setAddOnForm((current) => ({ ...current, isRecurring: event.target.checked }))} />
            <Checkbox label="Applies to all plans" checked={addOnForm.appliesToAllPlans} onChange={(event) => setAddOnForm((current) => ({ ...current, appliesToAllPlans: event.target.checked }))} />
            <Checkbox label="Stackable" checked={addOnForm.isStackable} onChange={(event) => setAddOnForm((current) => ({ ...current, isStackable: event.target.checked }))} />
          </div>
          <Input label="Compatible plan codes" value={addOnForm.compatiblePlanCodesText} onChange={(event) => setAddOnForm((current) => ({ ...current, compatiblePlanCodesText: event.target.value }))} hint="Comma-separated codes" />
          <Textarea label="Grant entitlements JSON" value={addOnForm.grantEntitlementsJson} onChange={(event) => setAddOnForm((current) => ({ ...current, grantEntitlementsJson: event.target.value }))} />

          <div className="rounded-lg border border-amber-200 bg-amber-50/40 p-4 dark:border-amber-900/40 dark:bg-amber-900/10">
            <h4 className="text-sm font-bold text-amber-900 dark:text-amber-200">OET 2026 catalog fields</h4>
            <p className="mt-0.5 text-xs text-amber-700 dark:text-amber-300/80">
              Controls &quot;was £X&quot; strikethrough, parent-eligibility enforcement, and per-purchase entitlement increments.
            </p>
            <div className="mt-3 grid gap-4 md:grid-cols-3">
              <Input label="Original price £ (was)" type="number" min={0} step="0.01" value={addOnForm.originalPriceGbp} onChange={(event) => setAddOnForm((current) => ({ ...current, originalPriceGbp: event.target.value }))} hint="Blank = no strikethrough." />
              <Select label="Add-on kind" value={addOnForm.addonKind} onChange={(event) => setAddOnForm((current) => ({ ...current, addonKind: event.target.value }))}
                options={[
                  { value: '', label: 'Select…' },
                  { value: 'writing_assessments', label: 'Writing assessments' },
                  { value: 'speaking_sessions', label: 'Speaking sessions' },
                  { value: 'tutor_book', label: 'Tutor Book' },
                  { value: 'other', label: 'Other' },
                ]}
              />
              <Select label="Eligibility flag (parent must have)" value={addOnForm.eligibilityFlag} onChange={(event) => setAddOnForm((current) => ({ ...current, eligibilityFlag: event.target.value }))}
                options={[
                  { value: '', label: 'None' },
                  { value: 'writing_addons', label: 'writing_addons' },
                  { value: 'speaking_addons', label: 'speaking_addons' },
                  { value: 'tutor_book_discount', label: 'tutor_book_discount' },
                ]}
              />
            </div>
            <div className="mt-3 grid gap-4 md:grid-cols-2">
              <Input label="Letters granted per purchase" type="number" min={0} value={addOnForm.lettersGranted} onChange={(event) => setAddOnForm((current) => ({ ...current, lettersGranted: event.target.value }))} hint="Adds to the learner's tutor writing review counter. Not AI Writing credits; always saved as 0 for AI packages." />
              <Input label="Sessions granted per purchase" type="number" min={0} value={addOnForm.sessionsGranted} onChange={(event) => setAddOnForm((current) => ({ ...current, sessionsGranted: event.target.value }))} hint="Adds to the learner's live speaking session counter. Not AI Speaking credits; always saved as 0 for AI packages." />
            </div>
            <div className="mt-3 flex flex-wrap gap-4">
              <Checkbox label="Requires eligible parent enrolment" checked={addOnForm.requiresEligibleParent} onChange={(event) => setAddOnForm((current) => ({ ...current, requiresEligibleParent: event.target.checked }))} />
            </div>
          </div>

          <div className="flex justify-end gap-3 border-t border-border pt-4">
            <Button
              variant="outline"
              onClick={() => {
                setIsAddOnModalOpen(false);
                setEditingAddOnId(null);
                setAddOnForm(defaultAddOnForm);
              }}
            >
              Cancel
            </Button>
            <Button onClick={handleSaveAddOn} loading={isSavingAddOn}>
              {editingAddOnId ? 'Update Add-on' : 'Save Add-on'}
            </Button>
          </div>
        </div>
      </Modal>

      <Modal
        open={isCouponModalOpen}
        onClose={() => {
          setIsCouponModalOpen(false);
          setEditingCouponId(null);
          setCouponForm(defaultCouponForm);
        }}
        title={editingCouponId ? 'Edit Coupon' : 'Create Coupon'}
      >
        <div className="space-y-4 py-2">
          <div className="grid gap-4 md:grid-cols-2">
            <Input label="Code" value={couponForm.code} onChange={(event) => setCouponForm((current) => ({ ...current, code: event.target.value }))} />
            <Input label="Name" value={couponForm.name} onChange={(event) => setCouponForm((current) => ({ ...current, name: event.target.value }))} />
          </div>
          <Textarea label="Description" value={couponForm.description} onChange={(event) => setCouponForm((current) => ({ ...current, description: event.target.value }))} />
          <div className="grid gap-4 md:grid-cols-3">
            <Select
              label="Discount type"
              value={couponForm.discountType}
              onChange={(event) => setCouponForm((current) => ({ ...current, discountType: event.target.value as 'percentage' | 'fixed' }))}
              options={[
                { value: 'percentage', label: 'Percentage' },
                { value: 'fixed', label: 'Fixed amount' },
              ]}
            />
            <Input label="Discount value" type="number" min={0} step="0.01" value={couponForm.discountValue} onChange={(event) => setCouponForm((current) => ({ ...current, discountValue: event.target.value }))} />
            <Input label="Currency" value={couponForm.currency} onChange={(event) => setCouponForm((current) => ({ ...current, currency: event.target.value.toUpperCase() }))} />
          </div>
          <div className="grid gap-4 md:grid-cols-2">
            <Select
              label="Coupon variant"
              value={couponForm.couponVariant}
              onChange={(event) => setCouponForm((current) => ({ ...current, couponVariant: event.target.value, variantMetadataJson: '' }))}
              options={[
                { value: 'percent_off', label: 'Percent off (standard)' },
                { value: 'fixed_off', label: 'Fixed amount off (standard)' },
                { value: 'first_month_only', label: 'First month only' },
                { value: 'trial_extension_days', label: 'Trial extension (days)' },
                { value: 'free_months', label: 'Free months' },
                { value: 'bogo', label: 'BOGO' },
                { value: 'bundle_discount', label: 'Bundle discount' },
              ]}
            />
            {couponForm.couponVariant === 'trial_extension_days' && (
              <Input
                label="Extension days"
                type="number"
                min={1}
                value={(() => { try { return JSON.parse(couponForm.variantMetadataJson || '{}').extensionDays ?? 7; } catch { return 7; } })()}
                onChange={(event) => setCouponForm((current) => ({ ...current, variantMetadataJson: JSON.stringify({ extensionDays: parseInt(event.target.value) || 7 }) }))}
              />
            )}
            {couponForm.couponVariant === 'free_months' && (
              <Input
                label="Free months"
                type="number"
                min={1}
                value={(() => { try { return JSON.parse(couponForm.variantMetadataJson || '{}').freeMonths ?? 1; } catch { return 1; } })()}
                onChange={(event) => setCouponForm((current) => ({ ...current, variantMetadataJson: JSON.stringify({ freeMonths: parseInt(event.target.value) || 1 }) }))}
              />
            )}
          </div>
          <div className="grid gap-4 md:grid-cols-2">
            <Input label="Starts at" type="datetime-local" value={couponForm.startsAt} onChange={(event) => setCouponForm((current) => ({ ...current, startsAt: event.target.value }))} />
            <Input label="Ends at" type="datetime-local" value={couponForm.endsAt} onChange={(event) => setCouponForm((current) => ({ ...current, endsAt: event.target.value }))} />
          </div>
          <div className="grid gap-4 md:grid-cols-3">
            <Input label="Usage limit total" type="number" min={0} value={couponForm.usageLimitTotal} onChange={(event) => setCouponForm((current) => ({ ...current, usageLimitTotal: event.target.value }))} />
            <Input label="Usage limit per user" type="number" min={0} value={couponForm.usageLimitPerUser} onChange={(event) => setCouponForm((current) => ({ ...current, usageLimitPerUser: event.target.value }))} />
            <Input label="Minimum subtotal" type="number" min={0} step="0.01" value={couponForm.minimumSubtotal} onChange={(event) => setCouponForm((current) => ({ ...current, minimumSubtotal: event.target.value }))} />
          </div>
          <div className="grid gap-4 md:grid-cols-2">
            <Select
              label="Status"
              value={couponForm.status}
              onChange={(event) => setCouponForm((current) => ({ ...current, status: event.target.value }))}
              options={[
                { value: 'active', label: 'Active' },
                { value: 'draft', label: 'Draft' },
                { value: 'inactive', label: 'Inactive' },
                { value: 'archived', label: 'Archived' },
              ]}
            />
            <Input label="Notes" value={couponForm.notes} onChange={(event) => setCouponForm((current) => ({ ...current, notes: event.target.value }))} />
          </div>
          <div className="flex flex-wrap gap-4">
            <Checkbox label="Stackable" checked={couponForm.isStackable} onChange={(event) => setCouponForm((current) => ({ ...current, isStackable: event.target.checked }))} />
          </div>
          <Input label="Applicable plan codes" value={couponForm.applicablePlanCodesText} onChange={(event) => setCouponForm((current) => ({ ...current, applicablePlanCodesText: event.target.value }))} hint="Comma-separated codes" />
          <Input label="Applicable add-on codes" value={couponForm.applicableAddOnCodesText} onChange={(event) => setCouponForm((current) => ({ ...current, applicableAddOnCodesText: event.target.value }))} hint="Comma-separated codes" />

          <div className="flex justify-end gap-3 border-t border-border pt-4">
            <Button
              variant="outline"
              onClick={() => {
                setIsCouponModalOpen(false);
                setEditingCouponId(null);
                setCouponForm(defaultCouponForm);
              }}
            >
              Cancel
            </Button>
            <Button onClick={handleSaveCoupon} loading={isSavingCoupon}>
              {editingCouponId ? 'Update Coupon' : 'Save Coupon'}
            </Button>
          </div>
        </div>
      </Modal>

      <Modal
        open={subscriptionAction !== null}
        onClose={closeSubscriptionAction}
        title={
          subscriptionAction?.kind === 'create' ? 'Create Subscription' :
          subscriptionAction?.kind === 'change-plan' ? `Change plan: ${subscriptionAction.subscription.userName}` :
          subscriptionAction?.kind === 'extend' ? `Extend renewal: ${subscriptionAction.subscription.userName}` :
          subscriptionAction?.kind === 'cancel' ? `Cancel subscription: ${subscriptionAction.subscription.userName}` :
          subscriptionAction?.kind === 'reactivate' ? `Reactivate: ${subscriptionAction.subscription.userName}` :
          subscriptionAction?.kind === 'set-status' ? `Override status: ${subscriptionAction.subscription.userName}` :
          subscriptionAction?.kind === 'entitlements' ? `Adjust entitlements: ${subscriptionAction.subscription.userName}` :
          subscriptionAction?.kind === 'approve-freeze' ? `Approve freeze: ${subscriptionAction.subscription.userName}` :
          subscriptionAction?.kind === 'reject-freeze' ? `Reject freeze: ${subscriptionAction.subscription.userName}` :
          subscriptionAction?.kind === 'direct-freeze' ? `Freeze subscription: ${subscriptionAction.subscription.userName}` :
          subscriptionAction?.kind === 'resume-freeze' ? `Resume subscription: ${subscriptionAction.subscription.userName}` :
          'Subscription action'
        }
      >
        {subscriptionAction ? (
          <div className="space-y-4 py-2">
            {subscriptionAction.kind === 'create' ? (
              <>
                <Input
                  label="Learner user ID"
                  value={subscriptionActionForm.userId}
                  onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, userId: event.target.value }))}
                  hint="Find this on the Users page."
                />
                <Select
                  label="Plan"
                  value={subscriptionActionForm.planCode}
                  onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, planCode: event.target.value }))}
                  options={plans.map((plan) => ({ value: plan.code ?? plan.id, label: `${plan.name} (${plan.code ?? plan.id})` }))}
                />
                <p className="text-sm text-admin-fg-muted">
                  Gifted Shared AI Credits on the plan are granted automatically. No extra checkbox.
                </p>
              </>
            ) : null}

            {subscriptionAction.kind === 'change-plan' ? (
              <>
                <p className="text-sm text-muted">Currently on <span className="font-medium text-admin-fg-strong">{subscriptionAction.subscription.planName}</span> ({subscriptionAction.subscription.planId}).</p>
                <Select
                  label="Target plan"
                  value={subscriptionActionForm.planCode}
                  onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, planCode: event.target.value }))}
                  options={plans.map((plan) => ({ value: plan.code ?? plan.id, label: `${plan.name} (${plan.code ?? plan.id})` }))}
                />
                <div className="flex flex-wrap gap-4">
                  <Checkbox
                    label="Reset renewal date to plan duration from now"
                    checked={subscriptionActionForm.resetRenewalDate}
                    onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, resetRenewalDate: event.target.checked }))}
                  />
                </div>
              </>
            ) : null}

            {subscriptionAction.kind === 'extend' ? (
              <>
                <p className="text-sm text-muted">Current renewal: {subscriptionAction.subscription.nextRenewalAt ? new Date(subscriptionAction.subscription.nextRenewalAt).toLocaleString() : 'N/A'}</p>
                <Select
                  label="Adjustment mode"
                  value={subscriptionActionForm.extendMode}
                  onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, extendMode: event.target.value as typeof current.extendMode }))}
                  options={[
                    { value: 'add_months', label: 'Add months' },
                    { value: 'add_days', label: 'Add days' },
                    { value: 'absolute', label: 'Set explicit date' },
                  ]}
                />
                {subscriptionActionForm.extendMode === 'add_months' ? (
                  <Input
                    label="Months to add (negative shortens)"
                    type="number"
                    value={subscriptionActionForm.addMonths}
                    onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, addMonths: event.target.value }))}
                  />
                ) : null}
                {subscriptionActionForm.extendMode === 'add_days' ? (
                  <Input
                    label="Days to add (negative shortens)"
                    type="number"
                    value={subscriptionActionForm.addDays}
                    onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, addDays: event.target.value }))}
                  />
                ) : null}
                {subscriptionActionForm.extendMode === 'absolute' ? (
                  <Input
                    label="New renewal date/time"
                    type="datetime-local"
                    value={subscriptionActionForm.newRenewalAt}
                    onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, newRenewalAt: event.target.value }))}
                  />
                ) : null}
              </>
            ) : null}

            {subscriptionAction.kind === 'cancel' ? (
              <Checkbox
                label="Cancel immediately (otherwise stays active until renewal date)"
                checked={subscriptionActionForm.cancelImmediate}
                onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, cancelImmediate: event.target.checked }))}
              />
            ) : null}

            {subscriptionAction.kind === 'reactivate' ? (
              <Checkbox
                label="Reset renewal to one plan duration from now"
                checked={subscriptionActionForm.resetRenewalDate}
                onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, resetRenewalDate: event.target.checked }))}
              />
            ) : null}

            {subscriptionAction.kind === 'approve-freeze' ? (
              <InlineAlert variant="info">
                Approval snapshots the learner&apos;s remaining days, moves the subscription to frozen, and blocks course access until resume.
              </InlineAlert>
            ) : null}

            {subscriptionAction.kind === 'reject-freeze' ? (
              <InlineAlert variant="warning">
                Rejection returns the subscription to active access and stores the reason on the freeze request.
              </InlineAlert>
            ) : null}

            {subscriptionAction.kind === 'direct-freeze' ? (
              <InlineAlert variant="warning">
                Direct freeze immediately snapshots remaining days and blocks access. Use this only after verifying the learner request.
              </InlineAlert>
            ) : null}

            {subscriptionAction.kind === 'resume-freeze' ? (
              <InlineAlert variant="info">
                Resume restores access from the preserved remaining days and counts the frozen period toward the 365-day cap.
              </InlineAlert>
            ) : null}

            {subscriptionAction.kind === 'set-status' ? (
              <Select
                label="Status"
                value={subscriptionActionForm.status}
                onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, status: event.target.value }))}
                options={[
                  { value: 'trial', label: 'trial' },
                  { value: 'pending', label: 'pending' },
                  { value: 'active', label: 'active' },
                  { value: 'past_due', label: 'past_due' },
                  { value: 'suspended', label: 'suspended' },
                  { value: 'freeze_requested', label: 'freeze_requested' },
                  { value: 'frozen', label: 'frozen' },
                  { value: 'cancelled', label: 'cancelled' },
                  { value: 'expired', label: 'expired' },
                ]}
              />
            ) : null}

            {subscriptionAction.kind === 'entitlements' ? (
              <>
                <p className="text-sm text-muted">
                  Absolute set of the legacy remaining-counters and unlock entitlements on this subscription.
                  Leave a counter blank to keep its current value; counters are clamped to 0 or more.
                </p>
                <InlineAlert variant="info">
                  These counters are not the learner&apos;s AI package credits. AI Writing / Speaking / Shared
                  credits are adjusted on the learner&apos;s profile under Access &amp; Allocation.
                </InlineAlert>
                <Input
                  label="Tutor writing reviews remaining - legacy counter (blank = unchanged)"
                  type="number"
                  min={0}
                  value={subscriptionActionForm.entWriting}
                  onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, entWriting: event.target.value }))}
                  placeholder="unchanged"
                />
                <Input
                  label="Live speaking sessions remaining - legacy counter (blank = unchanged)"
                  type="number"
                  min={0}
                  value={subscriptionActionForm.entSpeaking}
                  onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, entSpeaking: event.target.value }))}
                  placeholder="unchanged"
                />
                <Input
                  label="Legacy AI-credit counter - does not fund AI grading (blank = unchanged)"
                  type="number"
                  min={0}
                  value={subscriptionActionForm.entAiCredits}
                  onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, entAiCredits: event.target.value }))}
                  placeholder="unchanged"
                />
                <Select
                  label="Tutor book unlocked"
                  value={subscriptionActionForm.entTutorBook}
                  onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, entTutorBook: event.target.value as typeof current.entTutorBook }))}
                  options={[
                    { value: 'unchanged', label: 'Leave unchanged' },
                    { value: 'true', label: 'Unlocked' },
                    { value: 'false', label: 'Locked' },
                  ]}
                />
                <Select
                  label="Basic English unlocked"
                  value={subscriptionActionForm.entBasicEnglish}
                  onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, entBasicEnglish: event.target.value as typeof current.entBasicEnglish }))}
                  options={[
                    { value: 'unchanged', label: 'Leave unchanged' },
                    { value: 'true', label: 'Unlocked' },
                    { value: 'false', label: 'Locked' },
                  ]}
                />
              </>
            ) : null}

            <Textarea
              label={subscriptionAction.kind === 'entitlements'
                ? 'Reason (optional — recorded in audit log)'
                : 'Reason (recorded in audit log)'}
              value={subscriptionActionForm.reason}
              onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, reason: event.target.value }))}
              placeholder={subscriptionAction.kind === 'entitlements'
                ? 'Optional. Blank uses “Admin entitlement adjustment”.'
                : 'Why is this change being made?'}
            />

            <div className="flex justify-end gap-3 border-t border-border pt-4">
              <Button variant="outline" onClick={closeSubscriptionAction}>Cancel</Button>
              <Button onClick={handleSubmitSubscriptionAction} loading={isSubmittingSubscriptionAction}>
                Confirm
              </Button>
            </div>
          </div>
        ) : null}
      </Modal>

      <BillingConfirmDialog
        open={pendingDestructive !== null}
        title={
          pendingDestructive?.kind === 'archive-plan' ? 'Archive billing plan?'
          : pendingDestructive?.kind === 'archive-add-on' ? 'Archive billing add-on?'
          : pendingDestructive?.kind === 'expire-coupon' ? 'Expire / archive coupon?'
          : 'Confirm action'
        }
        description={
          pendingDestructive?.kind === 'archive-plan'
            ? 'Archiving this plan hides it from new checkouts. Existing subscribers stay on it until they change plan or cancel. Catalog version history is preserved.'
          : pendingDestructive?.kind === 'archive-add-on'
            ? 'Archiving this add-on hides it from new checkouts. Existing add-on subscribers retain access until their next renewal. Catalog version history is preserved.'
          : pendingDestructive?.kind === 'expire-coupon'
            ? 'Expiring this coupon stops future redemptions immediately. Past redemptions are kept for accounting and auditing.'
            : ''
        }
        confirmPhrase="ARCHIVE"
        confirmInput={destructiveConfirmInput}
        onConfirmInputChange={setDestructiveConfirmInput}
        confirmLabel="Yes, proceed"
        variant="danger"
        loading={isSavingPlan || isSavingAddOn || isSavingCoupon}
        onConfirm={() => {
          if (!pendingDestructive) return;
          if (pendingDestructive.kind === 'archive-plan') void handleSavePlan();
          else if (pendingDestructive.kind === 'archive-add-on') void handleSaveAddOn();
          else if (pendingDestructive.kind === 'expire-coupon') void handleSaveCoupon();
        }}
        onCancel={() => {
          setPendingDestructive(null);
          setDestructiveConfirmInput('');
        }}
      />

      <BillingConfirmDialog
        open={hardDeleteTarget !== null}
        title={
          hardDeleteTarget?.kind === 'plan' ? 'Hard-delete this plan?'
          : hardDeleteTarget?.kind === 'add-on' ? 'Hard-delete this add-on?'
          : 'Confirm delete'
        }
        description={
          hardDeleteTarget?.kind === 'plan'
            ? `Permanently removes "${hardDeleteTarget.name}" (${hardDeleteTarget.code}): the plan row, all its version history, and the linked content package. This cannot be undone.${hardDeleteTarget.activeSubscribers > 0 ? ` ⚠ ${hardDeleteTarget.activeSubscribers} active subscriber(s); the server will refuse and ask you to archive instead.` : ''}`
          : hardDeleteTarget?.kind === 'add-on'
            ? `Permanently removes "${hardDeleteTarget.name}" (${hardDeleteTarget.code}): the add-on row, all its version history, and the linked content package. This cannot be undone. If the add-on has any historical subscription items or quotes, the server will refuse and ask you to archive instead.`
            : ''
        }
        confirmPhrase={hardDeleteTarget?.code ?? ''}
        confirmInput={hardDeleteConfirmInput}
        onConfirmInputChange={setHardDeleteConfirmInput}
        confirmLabel="Permanently delete"
        variant="danger"
        loading={isHardDeleting}
        onConfirm={() => { void confirmHardDelete(); }}
        onCancel={() => {
          setHardDeleteTarget(null);
          setHardDeleteConfirmInput('');
        }}
      />
    </AdminRouteWorkspace>
  );
}
