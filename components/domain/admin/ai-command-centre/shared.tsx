'use client';

import { useCallback, useEffect, useState, type ReactNode } from 'react';
import { Badge } from '@/components/admin/ui/badge';
import { hasPermission, AdminPermission } from '@/lib/admin-permissions';
import { useAuth } from '@/contexts/auth-context';

/** Loads once and again on `reload()` or when `key` changes. Errors are shown as text, never swallowed. */
export function useAccData<T>(loader: () => Promise<T>, key: string = '') {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [nonce, setNonce] = useState(0);

  useEffect(() => {
    let off = false;
    setLoading(true);
    loader()
      .then((d) => {
        if (off) return;
        setData(d);
        setError(null);
      })
      .catch((e: unknown) => {
        if (!off) setError(errorText(e));
      })
      .finally(() => {
        if (!off) setLoading(false);
      });
    return () => {
      off = true;
    };
    // The loader is rebuilt every render; `key` and `nonce` are the real triggers.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, nonce]);

  const reload = useCallback(() => setNonce((n) => n + 1), []);
  return { data, error, loading, reload };
}

export function errorText(e: unknown): string {
  if (e instanceof Error && e.message) return e.message;
  return 'Something went wrong. Try again.';
}

/** True for a Super Admin (the only role that approves, publishes, activates bundles or reads the audit log). */
export function useIsSuperAdmin(): boolean {
  const { user } = useAuth();
  return hasPermission(user?.adminPermissions, AdminPermission.SystemAdmin);
}

/** True for a Content Editor or Super Admin (may draft, create jobs and edit). */
export function useCanEdit(): boolean {
  const { user } = useAuth();
  return hasPermission(user?.adminPermissions, AdminPermission.AiccEdit);
}

const TONES: Record<string, 'success' | 'warning' | 'danger' | 'info' | 'muted' | 'default'> = {
  // activation
  active: 'success',
  planned: 'warning',
  disabled: 'muted',
  // environments
  production: 'success',
  staging: 'info',
  draft: 'muted',
  retired: 'muted',
  // jobs
  queued: 'info',
  run_requested: 'info',
  pending: 'muted',
  succeeded: 'success',
  // findings
  open: 'warning',
  resolved: 'success',
  dismissed: 'muted',
  overridden: 'warning',
  duplicate: 'muted',
  running: 'info',
  paused: 'warning',
  completed: 'success',
  failed: 'danger',
  cancelled: 'muted',
  blocked: 'danger',
  // asset versions
  generated: 'info',
  schema_validated: 'info',
  code_validated: 'info',
  in_review: 'info',
  revising: 'warning',
  re_review: 'info',
  pass: 'success',
  pass_with_minor_findings: 'success',
  needs_revision: 'warning',
  approved: 'success',
  staged: 'info',
  published: 'success',
  unpublished: 'warning',
  archived: 'muted',
};

export function StatusBadge({ status }: { status: string | null | undefined }) {
  if (!status) return <Badge variant="muted">none</Badge>;
  return <Badge variant={TONES[status] ?? 'default'}>{status.replace(/_/g, ' ')}</Badge>;
}

export function formatTime(value: string | null | undefined): string {
  if (!value) return '-';
  const d = new Date(value);
  return Number.isNaN(d.getTime()) ? '-' : d.toLocaleString();
}

export function usd(value: number | null | undefined): string {
  if (value === null || value === undefined) return '-';
  return `$${value.toFixed(value < 1 ? 4 : 2)}`;
}

export function Notice({ tone, children }: { tone: 'error' | 'ok' | 'info'; children: ReactNode }) {
  const color =
    tone === 'error'
      ? 'border-red-300 bg-red-50 text-red-900 dark:border-red-900 dark:bg-red-950 dark:text-red-100'
      : tone === 'ok'
        ? 'border-green-300 bg-green-50 text-green-900 dark:border-green-900 dark:bg-green-950 dark:text-green-100'
        : 'border-admin-border bg-admin-bg-surface text-admin-fg-default';
  return (
    <div role={tone === 'error' ? 'alert' : 'status'} className={`rounded-admin-lg border px-3 py-2 text-sm ${color}`}>
      {children}
    </div>
  );
}

export const fieldClass =
  'w-full rounded-admin-lg border border-admin-border bg-admin-bg-surface px-3 py-1.5 text-sm text-admin-fg-default focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]';

export const tableClass = 'w-full text-left text-sm';
export const thClass = 'border-b border-admin-border px-2 py-1.5 text-xs font-medium uppercase tracking-wide text-admin-fg-muted';
export const tdClass = 'border-b border-admin-border/60 px-2 py-1.5 align-top';
