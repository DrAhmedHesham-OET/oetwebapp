import type { AdminBillingEntitlementDiagnostics } from '@/lib/types/admin';

export type PageStatus = 'loading' | 'success' | 'empty' | 'error';
export type ToastState = { variant: 'success' | 'error'; message: string } | null;
export type DiagnosticsLoadResult = { data: AdminBillingEntitlementDiagnostics | null; status: 'success' | 'error' };
