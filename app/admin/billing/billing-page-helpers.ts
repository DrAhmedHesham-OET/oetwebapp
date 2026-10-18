import { getAdminBillingEntitlementDiagnosticsData } from '@/lib/admin';
import { formatDateTime as formatSharedDateTime } from '@/lib/domain/datetime';
import type { AdminBillingPaymentTransaction, AdminBillingProviderLifecycleSignalsSummary } from '@/lib/types/admin';
import type { DiagnosticsLoadResult } from './billing-page-types';

export const emptyProviderLifecycleSummary: AdminBillingProviderLifecycleSignalsSummary = {
  totalSignals: 0,
  failedSignals: 0,
  unverifiedSignals: 0,
  unmatchedSignals: 0,
  refundSignals: 0,
  disputeSignals: 0,
  cancellationSignals: 0,
};

export function formatCurrency(amount: number, currency = 'AUD') {
  return new Intl.NumberFormat('en-AU', {
    style: 'currency',
    currency,
    minimumFractionDigits: 2,
  }).format(amount);
}

export async function loadEntitlementDiagnostics(): Promise<DiagnosticsLoadResult> {
  try {
    return { data: await getAdminBillingEntitlementDiagnosticsData(), status: 'success' };
  } catch (error) {
    console.error(error);
    return { data: null, status: 'error' };
  }
}

export function formatDateTime(value: string | null | undefined): string {
  return formatSharedDateTime(value);
}

export function paymentStatusVariant(status: string): 'success' | 'danger' | 'warning' | 'default' | 'info' {
  if (status === 'completed') return 'success';
  if (status === 'failed' || status === 'disputed') return 'danger';
  if (status === 'pending') return 'warning';
  if (status === 'refunded') return 'info';
  return 'default';
}

export function paymentTypeLabel(value: string): string {
  const labels: Record<string, string> = {
    subscription_payment: 'Subscription payment',
    one_time_purchase: 'One-time purchase',
    wallet_top_up: 'Wallet top-up',
    refund: 'Refund',
  };
  return labels[value] ?? labelSummaryKey(value);
}

export function paymentProductLabel(payment: AdminBillingPaymentTransaction): string {
  const productType = payment.productType ? labelSummaryKey(payment.productType) : 'Not recorded';
  return payment.productId ? `${productType}: ${payment.productId}` : productType;
}

export function providerSignalStatusVariant(status: string): 'success' | 'danger' | 'warning' | 'default' | 'info' {
  if (status === 'completed') return 'success';
  if (status === 'failed') return 'danger';
  if (status === 'processing' || status === 'received') return 'warning';
  if (status === 'ignored') return 'default';
  return 'info';
}

export function providerSignalVerificationVariant(status: string): 'success' | 'danger' | 'warning' | 'default' | 'info' {
  if (status === 'verified') return 'success';
  if (status === 'failed') return 'danger';
  if (status === 'legacy') return 'warning';
  return 'default';
}

export function providerSignalCorrelationVariant(status: string): 'success' | 'danger' | 'warning' | 'default' | 'info' {
  if (status === 'linked') return 'success';
  if (status === 'ambiguous') return 'danger';
  if (status === 'unmatched') return 'warning';
  return 'default';
}

export function providerSignalCategoryVariant(category: string): 'success' | 'danger' | 'warning' | 'default' | 'info' {
  if (category === 'refund' || category === 'dispute') return 'danger';
  if (category === 'cancellation') return 'warning';
  if (category === 'unknown') return 'default';
  if (category === 'invoice') return 'info';
  return 'default';
}

export function labelSummaryKey(key: string): string {
  return key
    .replace(/([a-z0-9])([A-Z])/g, '$1 $2')
    .replace(/_/g, ' ')
    .replace(/^./, (char) => char.toUpperCase());
}

// Used only while the live payment-gateway catalog (listAdminPaymentGateways) is still
// loading, came back empty, or errored — the gateway filter options normally derive from
// that fetched catalog so a newly-registered PaymentGatewayNames entry shows up on its own.
export const FALLBACK_GATEWAY_OPTIONS: { id: string; label: string }[] = [
  { id: 'whop', label: 'Whop' },
  { id: 'fawaterak', label: 'Fawaterak' },
  { id: 'stripe', label: 'Stripe' },
  { id: 'paypal', label: 'PayPal' },
  { id: 'paymob', label: 'Paymob' },
  { id: 'paytabs', label: 'PayTabs' },
  { id: 'checkoutcom', label: 'Checkout.com' },
  { id: 'easykash', label: 'EasyKash' },
];
