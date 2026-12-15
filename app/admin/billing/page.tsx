'use client';

import { type Dispatch, type ReactNode, type SetStateAction, Suspense, useEffect, useMemo, useRef, useState } from 'react';
import { InvoiceEvidenceDrawer, type InvoiceEvidenceTarget } from '@/components/admin/billing/invoice-evidence-drawer';
import { HubTabs, type HubTab } from '@/components/admin/hub-tabs';
import Link from 'next/link';
import { Activity, AlertTriangle, CreditCard, DollarSign, Download, FileSearch, FileText, Receipt, Search, Users } from 'lucide-react';
import { AdminRoutePanel, AdminRouteWorkspace } from '@/components/domain/admin-route-surface';
import { AsyncStateWrapper } from '@/components/state/async-state-wrapper';
import { DataTable, type Column } from '@/components/ui/data-table';
import { FilterBar, type FilterGroup } from '@/components/ui/filter-bar';
import { Pagination } from '@/components/ui/pagination';
import { InlineAlert, Toast } from '@/components/ui/alert';
import { Checkbox, Input, Select, Textarea } from '@/components/ui/form-controls';
import { AdminExamModeSelect, AdminPlanPicker } from '@/components/admin/user-access/admin-plan-picker';
import { planNeedsExamMode, type AdminExamMode } from '@/lib/billing/admin-plan-picker';
import { Modal } from '@/components/ui/modal';
import { AdminOperationsLayout, KpiStrip } from '@/components/admin/layout/admin-operations-layout';
import { Button } from '@/components/admin/ui/button';
import { Badge } from '@/components/admin/ui/badge';
import { KpiTile, type KpiTone } from '@/components/admin/ui/kpi-tile';
import { EmptyState } from '@/components/admin/ui/empty-state';
import { NoBillingPermission } from '@/components/admin/billing/no-billing-permission';
import { invoiceStatusBadge } from '@/components/admin/billing/invoice-status';
import {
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
import { listAdminPaymentGateways, type AdminPaymentGatewayDto } from '@/lib/api/billing-expansion';
import {
  getAdminBillingCouponRedemptionData,
  getAdminBillingInvoiceEvidenceData,
  downloadAdminBillingInvoice,
  getAdminBillingInvoiceData,
  getAdminBillingPaymentTransactionData,
  getAdminBillingPlanData,
  getAdminBillingProviderLifecycleSignalsData,
  getAdminBillingSubscriptionData,
} from '@/lib/admin';
import { useAdminAuth } from '@/lib/hooks/use-admin-auth';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import type {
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
import type { PageStatus, ToastState } from './billing-page-types';
import { emptyProviderLifecycleSummary, formatCurrency, loadEntitlementDiagnostics, formatDateTime, paymentStatusVariant, paymentTypeLabel, paymentProductLabel, providerSignalStatusVariant, providerSignalVerificationVariant, providerSignalCorrelationVariant, providerSignalCategoryVariant, labelSummaryKey, FALLBACK_GATEWAY_OPTIONS } from './billing-page-helpers';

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



function BillingPageInner() {
  const { isAuthenticated, role } = useAdminAuth();
  const { user } = useAuth();
  const canReadBilling = hasPermission(user?.adminPermissions, AdminPermission.BillingRead, AdminPermission.BillingWrite);
  const canWriteSubscriptions = hasPermission(user?.adminPermissions, AdminPermission.BillingWrite, AdminPermission.BillingSubscriptionWrite);
  const [pageStatus, setPageStatus] = useState<PageStatus>('loading');
  const [retryNonce, setRetryNonce] = useState(0);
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
  const [subscriptions, setSubscriptions] = useState<AdminBillingSubscription[]>([]);
  const [redemptions, setRedemptions] = useState<AdminBillingCouponRedemption[]>([]);
  const [invoices, setInvoices] = useState<AdminBillingInvoice[]>([]);
  const [paymentTransactions, setPaymentTransactions] = useState<AdminBillingPaymentTransaction[]>([]);
  const [providerSignals, setProviderSignals] = useState<AdminBillingProviderLifecycleSignal[]>([]);
  const [entitlementDiagnostics, setEntitlementDiagnostics] = useState<AdminBillingEntitlementDiagnostics | null>(null);
  const [entitlementDiagnosticsStatus, setEntitlementDiagnosticsStatus] = useState<PageStatus>('loading');
  const [invoiceEvidenceTarget, setInvoiceEvidenceTarget] = useState<InvoiceEvidenceTarget | null>(null);
  const [invoiceEvidence, setInvoiceEvidence] = useState<AdminBillingInvoiceEvidence | null>(null);
  const [invoiceEvidenceStatus, setInvoiceEvidenceStatus] = useState<PageStatus>('empty');
  const invoiceEvidenceRequestRef = useRef(0);
  const [downloadingInvoiceId, setDownloadingInvoiceId] = useState<string | null>(null);
  const [toast, setToast] = useState<ToastState>(null);
  const [paymentGatewayCatalog, setPaymentGatewayCatalog] = useState<AdminPaymentGatewayDto[]>([]);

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
    examMode: '' as AdminExamMode | '',
    overrideProfessionMismatch: false,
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

  function openSubscriptionAction(state: SubscriptionActionState) {
    setSubscriptionActionForm({
      userId: state.kind === 'create' ? '' : state.subscription.userId,
      // Never pre-select a plan on create: the admin picks one from the ordered picker.
      planCode: state.kind === 'change-plan' ? state.subscription.planId : '',
      examMode: '',
      overrideProfessionMismatch: false,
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
          if (planNeedsExamMode(plans.find((plan) => (plan.code ?? plan.id) === subscriptionActionForm.planCode)) && !subscriptionActionForm.examMode) {
            setToast({ variant: 'error', message: 'Choose the candidate exam mode for this bundle.' });
            setIsSubmittingSubscriptionAction(false);
            return;
          }
          await adminCreateSubscription({
            userId: subscriptionActionForm.userId.trim(),
            planCode: subscriptionActionForm.planCode,
            grantIncludedCredits: subscriptionActionForm.grantIncludedCredits,
            reason,
            overrideProfessionMismatch: subscriptionActionForm.overrideProfessionMismatch,
            examMode: subscriptionActionForm.examMode || undefined,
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
        const [planItems, subscriptionResult, redemptionResult, invoiceResult, paymentResult] = await Promise.all([
          getAdminBillingPlanData(),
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
        const redemptionItems = selectedRedemptionStatus ? redemptionResult.items.filter((item) => item.status === selectedRedemptionStatus) : redemptionResult.items;

        setSubscriptions(subscriptionResult.items);
        setRedemptions(redemptionItems);
        setInvoices(invoiceResult.items);
        setPaymentTransactions(paymentResult.items);
        setPaymentTotal(paymentResult.total);
        setPageStatus(
          planItems.length > 0 ||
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
  }, [selectedSubscriptionStatus, selectedRedemptionStatus, subscriptionSearch, redemptionSearch, selectedInvoiceStatus, invoiceSearch, selectedPaymentStatus, selectedPaymentGateway, selectedPaymentTransactionType, paymentSearch, paymentPage, paymentPageSize, retryNonce]);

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

  const metrics = useMemo(() => {
    const totalMRR = plans
      .filter((plan) => plan.status === 'active')
      .reduce((sum, plan) => sum + (plan.price * plan.activeSubscribers), 0);

    const totalSubscribers = plans.reduce((sum, plan) => sum + plan.activeSubscribers, 0);
    const failedInvoices = invoices.filter((invoice) => invoice.status === 'failed').length;
    const activePlans = plans.filter((plan) => plan.status === 'active').length;
    const activeSubscriptions = subscriptions.filter((subscription) => subscription.status === 'active' || subscription.status === 'trial').length;

    return { totalMRR, totalSubscribers, failedInvoices, activePlans, activeSubscriptions };
  }, [plans, subscriptions, invoices]);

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
          <p className="text-xs">{formatCurrency(subscription.price, subscription.currency)} / {subscription.interval} · {subscription.addOnCount} add-ons</p>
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
          {payment.quoteId ? <p className="font-mono text-xs">Quote {payment.quoteId}</p> : null}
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
    // A gateway placed in several regions is listed once.
    ? [...new Map(paymentGatewayCatalog.map((gateway): [string, { id: string; label: string }] => [gateway.name, { id: gateway.name, label: gateway.label }])).values()]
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

  if (!isAuthenticated || role !== 'admin') return null;

  if (!canReadBilling) {
    return (
      <AdminRouteWorkspace role="main" aria-label="Billing operations">
        <NoBillingPermission requiredPermission={AdminPermission.BillingRead} />
      </AdminRouteWorkspace>
    );
  }

  // Billing Operations tabs: each tab shows one of the existing sections, unchanged. All state,
  // effects, polling and handlers stay in this one component (so a tab switch loses nothing); the
  // panels below are only grouped here and rendered by <HubTabs> at the end. The load/empty/error
  // wrapper sits inside each tab so the tab strip stays put while a reload runs.
  const withBillingStatus = (tabId: string, content: ReactNode) => (
    <AsyncStateWrapper
      key={tabId}
      status={pageStatus}
      onRetry={() => setRetryNonce((current) => current + 1)}
      emptyContent={
        <EmptyState
          illustration={<Receipt />}
          title="No billing records found"
          description="Create a plan in Pricing."
          primaryAction={{ label: 'Open Pricing', href: '/admin/billing/pricing' }}
        />
      }
    >
      {content}
    </AsyncStateWrapper>
  );

  // One row of up to four tiles above a tab's table, counted from rows already loaded for that tab.
  const tileRow = (tiles: { label: string; value: number; tone?: KpiTone; hint?: string }[]) => (
    <div className="mb-4 grid grid-cols-2 gap-3 sm:grid-cols-4">
      {tiles.map((tile) => <KpiTile key={tile.label} size="sm" {...tile} />)}
    </div>
  );

  const diagnosticsPanel = (
        <AdminRoutePanel
          title="Entitlement diagnostics"
          description="Read-only plan and entitlement checks."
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
                  Plans, subscriptions and AI quota mappings are aligned.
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
                        <p className={item.tone === 'danger' ? 'text-2xl font-bold tabular-nums text-[var(--admin-danger-active)]' : 'text-2xl font-bold tabular-nums text-[var(--admin-warning-active)]'}>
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
                            <AlertTriangle className={check.severity === 'danger' ? 'h-4 w-4 text-[var(--admin-danger-active)]' : 'h-4 w-4 text-[var(--admin-warning-active)]'} aria-hidden="true" />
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
  );

  const subscriptionsPanel = (
        <AdminRoutePanel
          title="Subscriptions"
          description="Every action is audited."
          actions={<Button variant="outline" size="sm" onClick={() => openSubscriptionAction({ kind: 'create' })} disabled={!canWriteSubscriptions}>Create Subscription</Button>}
        >
          {tileRow([
            { label: 'Freeze requests', value: subscriptions.filter((s) => s.status === 'freeze_requested').length, tone: 'warning', hint: 'In this list' },
            { label: 'Frozen', value: subscriptions.filter((s) => s.status === 'frozen').length, tone: 'info', hint: 'In this list' },
            { label: 'Past due', value: subscriptions.filter((s) => s.status === 'past_due').length, tone: 'warning', hint: 'In this list' },
            { label: 'Ended', value: subscriptions.filter((s) => s.status === 'cancelled' || s.status === 'expired').length, hint: 'Cancelled or expired' },
          ])}
          <div className="max-w-md">
            <div className="relative">
              <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
              <Input placeholder="Search by user or plan" value={subscriptionSearch} onChange={(event) => setSubscriptionSearch(event.target.value)} className="pl-9" />
            </div>
          </div>
          <FilterBar groups={subscriptionFilterGroups} selected={subscriptionFilters} onChange={(groupId, optionId) => handleSingleFilterChange(setSubscriptionFilters, groupId, optionId)} onClear={() => setSubscriptionFilters({ status: [] })} />
          <DataTable columns={subscriptionColumns} data={subscriptions} keyExtractor={(subscription) => subscription.id} mobileCardRender={subscriptionMobileCardRender} />
        </AdminRoutePanel>
  );

  const redemptionsPanel = (
        <AdminRoutePanel
          title="Coupon Redemptions"
        >
          {tileRow([
            { label: 'Redemptions', value: redemptions.length, hint: 'In this list' },
            { label: 'Applied', value: redemptions.filter((r) => r.status === 'applied').length, tone: 'success' },
            { label: 'Pending', value: redemptions.filter((r) => r.status === 'pending').length, tone: 'warning' },
            { label: 'Rejected', value: redemptions.filter((r) => r.status === 'rejected').length, tone: 'danger' },
          ])}
          <div className="max-w-md">
            <div className="relative">
              <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
              <Input placeholder="Filter by coupon code" value={redemptionSearch} onChange={(event) => setRedemptionSearch(event.target.value)} className="pl-9" />
            </div>
          </div>
          <FilterBar groups={redemptionFilterGroups} selected={redemptionFilters} onChange={(groupId, optionId) => handleSingleFilterChange(setRedemptionFilters, groupId, optionId)} onClear={() => setRedemptionFilters({ status: [] })} />
          <DataTable columns={redemptionColumns} data={redemptions} keyExtractor={(redemption) => redemption.id} mobileCardRender={redemptionMobileCardRender} />
        </AdminRoutePanel>
  );

  const invoicesPanel = (
        <AdminRoutePanel title="Invoices">
          {tileRow([
            { label: 'Invoices', value: invoices.length, hint: 'In this list' },
            { label: 'Paid', value: invoices.filter((i) => i.status.trim().toLowerCase() === 'paid').length, tone: 'success' },
            { label: 'Pending', value: invoices.filter((i) => !['paid', 'failed'].includes(i.status.trim().toLowerCase())).length, tone: 'warning' },
            { label: 'Failed', value: invoices.filter((i) => i.status.trim().toLowerCase() === 'failed').length, tone: 'danger' },
          ])}
          <div className="max-w-md">
            <div className="relative">
              <Search className="absolute left-3 top-1/2 h-4 w-4 -translate-y-1/2 text-admin-fg-muted" />
              <Input placeholder="Search by user or plan description" value={invoiceSearch} onChange={(event) => setInvoiceSearch(event.target.value)} className="pl-9" />
            </div>
          </div>
          <FilterBar groups={invoiceFilterGroups} selected={invoiceFilters} onChange={(groupId, optionId) => handleSingleFilterChange(setInvoiceFilters, groupId, optionId)} onClear={() => { setInvoiceFilters({ status: [] }); setInvoiceSearch(''); }} />
          <DataTable columns={invoiceColumns} data={invoices} keyExtractor={(invoice) => invoice.id} mobileCardRender={invoiceMobileCardRender} />
        </AdminRoutePanel>
  );

  const transactionsPanel = (
        <AdminRoutePanel title="Payment Transactions" description="Read-only payment activity.">
          {tileRow([
            { label: 'Transactions', value: paymentTotal, hint: 'Matching filters' },
            { label: 'Completed', value: paymentTransactions.filter((p) => p.status === 'completed').length, tone: 'success', hint: 'On this page' },
            { label: 'Pending', value: paymentTransactions.filter((p) => p.status === 'pending').length, tone: 'warning', hint: 'On this page' },
            { label: 'Failed', value: paymentTransactions.filter((p) => p.status === 'failed' || p.status === 'disputed').length, tone: 'danger', hint: 'Failed or disputed, on this page' },
          ])}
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
            emptyMessage={paymentSearch || selectedPaymentStatus || selectedPaymentGateway || selectedPaymentTransactionType ? 'No matching transactions.' : 'No transactions yet.'}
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
  );

  const signalsPanel = (
        <AdminRoutePanel title="Provider Lifecycle Signals" description="Read-only provider webhooks matched to local records.">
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
              Loading signals...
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
                        ? 'text-2xl font-bold tabular-nums text-[var(--admin-danger-active)]'
                        : item.tone === 'warning'
                          ? 'text-2xl font-bold tabular-nums text-[var(--admin-warning-active)]'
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
                emptyMessage={providerSignalSearch || selectedProviderSignalCategory || selectedProviderSignalGateway || selectedProviderSignalProcessingStatus || selectedProviderSignalVerificationStatus ? 'No matching signals.' : 'No signals yet.'}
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
  );

  // Tab ids are stable for deep links (/admin/billing?tab=invoices). Subscriptions is the default tab.
  const tabs: HubTab[] = [
    { id: 'subscriptions', label: 'Subscriptions', render: () => withBillingStatus('subscriptions', subscriptionsPanel) },
    { id: 'invoices', label: 'Invoices', render: () => withBillingStatus('invoices', invoicesPanel) },
    { id: 'transactions', label: 'Transactions', render: () => withBillingStatus('transactions', transactionsPanel) },
    { id: 'signals', label: 'Signals', render: () => withBillingStatus('signals', signalsPanel) },
    { id: 'redemptions', label: 'Redemptions', render: () => withBillingStatus('redemptions', redemptionsPanel) },
    { id: 'diagnostics', label: 'Diagnostics', render: () => withBillingStatus('diagnostics', diagnosticsPanel) },
  ];

  return (
    <AdminRouteWorkspace role="main" aria-label="Billing operations">
      {toast ? <Toast variant={toast.variant} message={toast.message} onClose={() => setToast(null)} /> : null}

      <AdminOperationsLayout
        title="Billing Operations"
        description="Subscriptions, invoices, payments and provider signals. Plans and coupons are in Pricing."
        breadcrumbs={[{ label: 'Admin', href: '/admin' }, { label: 'Billing Operations' }]}
        actions={
          <>
            <Button variant="outline" asChild startIcon={<CreditCard className="h-4 w-4" />}>
              <Link href="/admin/billing/pricing">Pricing hub →</Link>
            </Button>
            <Button variant="outline" asChild startIcon={<FileText className="h-4 w-4" />}>
              <Link href="/admin/audit-logs?search=billing" data-testid="billing-audit-log-link">Audit log</Link>
            </Button>
          </>
        }
        kpis={
          <KpiStrip className="lg:grid-cols-5">
            <KpiTile label="Monthly Revenue" value={formatCurrency(metrics.totalMRR)} icon={<DollarSign className="h-4 w-4" />} tone="success" />
            <KpiTile label="Subscribers" value={metrics.totalSubscribers} icon={<Users className="h-4 w-4" />} tone="primary" />
            <KpiTile label="Active Subscriptions" value={metrics.activeSubscriptions} icon={<Users className="h-4 w-4" />} tone="info" />
            <KpiTile label="Active Plans" value={metrics.activePlans} icon={<CreditCard className="h-4 w-4" />} tone="default" />
            <KpiTile label="Failed Invoices" value={metrics.failedInvoices} icon={<Receipt className="h-4 w-4" />} tone={(metrics.failedInvoices > 0 ? 'danger' : 'default') as KpiTone} />
          </KpiStrip>
        }
        primaryGrid={<HubTabs tabs={tabs} param="tab" />}
      />

      <InvoiceEvidenceDrawer
        target={invoiceEvidenceTarget}
        evidence={invoiceEvidence}
        status={invoiceEvidenceStatus}
        downloadingInvoiceId={downloadingInvoiceId}
        onClose={closeInvoiceEvidence}
        onDownload={(invoiceId) => void handleDownloadInvoice(invoiceId)}
      />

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
                <AdminPlanPicker
                  plans={plans}
                  value={subscriptionActionForm.planCode}
                  onChange={(planCode) => setSubscriptionActionForm((current) => ({ ...current, planCode, examMode: '' }))}
                />
                {subscriptionActionForm.planCode ? (
                  <AdminExamModeSelect
                    value={subscriptionActionForm.examMode}
                    onChange={(examMode) => setSubscriptionActionForm((current) => ({ ...current, examMode }))}
                    userId={subscriptionActionForm.userId.trim() || undefined}
                    required={planNeedsExamMode(plans.find((plan) => (plan.code ?? plan.id) === subscriptionActionForm.planCode))}
                  />
                ) : null}
                <Checkbox
                  label="Grant even if the plan’s profession does not match the learner (audited override)"
                  checked={subscriptionActionForm.overrideProfessionMismatch}
                  onChange={(event) => setSubscriptionActionForm((current) => ({ ...current, overrideProfessionMismatch: event.target.checked }))}
                />
                <p className="text-sm text-admin-fg-muted">
                  Selecting one course gives its whole bundle (videos, materials, recalls, sessions, SAMI, website practice and gifted credits). No extra checkbox. Granting the same plan twice never doubles anything.
                </p>
              </>
            ) : null}

            {subscriptionAction.kind === 'change-plan' ? (
              <>
                <p className="text-sm text-muted">Currently on <span className="font-medium text-admin-fg-strong">{subscriptionAction.subscription.planName}</span> ({subscriptionAction.subscription.planId}).</p>
                <AdminPlanPicker
                  label="Target plan"
                  plans={plans}
                  value={subscriptionActionForm.planCode}
                  onChange={(planCode) => setSubscriptionActionForm((current) => ({ ...current, planCode }))}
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
                  Sets the legacy counters and unlocks directly. Blank keeps the current value.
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
                ? 'Reason (optional, recorded in audit log)'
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

    </AdminRouteWorkspace>
  );
}

export default function BillingPage() {
  // HubTabs reads the ?tab= deep link with useSearchParams, which needs a Suspense boundary.
  return (
    <Suspense fallback={null}>
      <BillingPageInner />
    </Suspense>
  );
}
