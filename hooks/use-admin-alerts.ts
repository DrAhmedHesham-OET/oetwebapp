'use client';

import { useCallback, useSyncExternalStore } from 'react';
import { useAuth } from '@/contexts/auth-context';
import { fetchAdminAlerts } from '@/lib/api';

export interface AdminAlertItem {
  alertType: string;
  severity: 'critical' | 'warning' | 'info';
  title: string;
  description: string;
  actionRoute: string;
  detectedAt: string;
}

export interface AdminAlertsState {
  status: 'idle' | 'loading' | 'ready' | 'error';
  alerts: AdminAlertItem[];
  /** Sum of the counts embedded in alert descriptions (orders + proofs). */
  totalAlertCount: number;
  /** Paid orders waiting for the admin step (the Orders > Fulfilment queue). Proofs are NOT included. */
  fulfilmentCount: number;
  /** Where the fulfilment alert sends the admin (the server's own action route). */
  fulfilmentRoute: string | null;
  /** Payment proofs waiting for review (a separate queue from fulfilment). */
  proofCount: number;
  proofRoute: string | null;
}

export const ADMIN_FULFILMENT_ALERT_TYPES = ['pending_fulfilment', 'pending_payment_proofs'] as const;

const POLL_INTERVAL_MS = 30_000;

/** Whole-number counts are embedded in the alert descriptions ("3 paid order(s)…"). */
export function parseCountFromDescription(description: string): number {
  const match = typeof description === 'string' ? description.match(/\d+/) : null;
  if (!match) return 0;
  const parsed = Number.parseInt(match[0], 10);
  return Number.isFinite(parsed) ? parsed : 0;
}

/**
 * Defensive parse of the GET /v1/admin/alerts envelope. The shape mirrors
 * app/admin/alerts/page.tsx — any contract drift means we surface zero alerts
 * rather than crashing the shell, exactly like FulfilmentAlertBanner's silent
 * catch in app/admin/page.tsx.
 */
export function normalizeAdminAlerts(payload: unknown): AdminAlertItem[] {
  if (!payload || typeof payload !== 'object') return [];
  const envelope = payload as { alerts?: unknown };
  if (!Array.isArray(envelope.alerts)) return [];
  return envelope.alerts.flatMap((entry) => {
    if (!isAdminAlertItem(entry)) return [];
    return [{
      alertType: entry.alertType,
      severity: entry.severity,
      title: typeof entry.title === 'string' ? entry.title : entry.alertType,
      description: typeof entry.description === 'string' ? entry.description : '',
      actionRoute: entry.actionRoute,
      detectedAt: typeof entry.detectedAt === 'string' ? entry.detectedAt : new Date(0).toISOString(),
    }];
  });
}

function isAdminAlertItem(value: unknown): value is AdminAlertItem {
  if (!value || typeof value !== 'object') return false;
  const candidate = value as Partial<AdminAlertItem>;
  if (typeof candidate.alertType !== 'string' || typeof candidate.actionRoute !== 'string') return false;
  return (
    candidate.severity === 'critical'
    || candidate.severity === 'warning'
    || candidate.severity === 'info'
  );
}

/* ──────────────────────────────────────────────────────────────────────
 * Ref-counted singleton store.
 *
 * The Billing Ops badge (app/admin/layout.tsx) and the bell integration
 * (components/layout/notification-center.tsx) both consume the same 30s
 * poll, so wherever this hook is mounted there is exactly ONE shared
 * interval and ONE underlying request per tick — regardless of how many
 * components subscribe. State identity is REPLACED on every update (never
 * mutated) so useSyncExternalStore change detection stays trivial.
 * ──────────────────────────────────────────────────────────────────── */

const NO_COUNTS = { totalAlertCount: 0, fulfilmentCount: 0, fulfilmentRoute: null, proofCount: 0, proofRoute: null } as const;

const IDLE_STATE: AdminAlertsState = { status: 'idle', alerts: [], ...NO_COUNTS };

let state: AdminAlertsState = IDLE_STATE;
const listeners = new Set<() => void>();
let subscriberCount = 0;
let pollTimer: ReturnType<typeof setInterval> | null = null;
let inflight = false;

function emit() {
  for (const listener of listeners) listener();
}

async function refresh(): Promise<void> {
  if (inflight) return;
  inflight = true;
  if (state.status === 'idle') {
    state = { ...state, status: 'loading' };
    emit();
  }
  try {
    const payload = await fetchAdminAlerts();
    const relevant = normalizeAdminAlerts(payload).filter((alert) =>
      (ADMIN_FULFILMENT_ALERT_TYPES as readonly string[]).includes(alert.alertType),
    );
    const totalAlertCount = relevant.reduce(
      (sum, alert) => sum + parseCountFromDescription(alert.description),
      0,
    );
    const fulfilment = relevant.find((alert) => alert.alertType === 'pending_fulfilment');
    const proofs = relevant.find((alert) => alert.alertType === 'pending_payment_proofs');
    state = {
      status: 'ready',
      alerts: relevant,
      totalAlertCount,
      fulfilmentCount: fulfilment ? parseCountFromDescription(fulfilment.description) : 0,
      fulfilmentRoute: fulfilment?.actionRoute ?? null,
      proofCount: proofs ? parseCountFromDescription(proofs.description) : 0,
      proofRoute: proofs?.actionRoute ?? null,
    };
  } catch {
    // Silent degradation — the endpoint is admin-only (learners get 403) and
    // must NEVER break rendering. Matches FulfilmentAlertBanner's catch {}.
    state = { status: 'error', alerts: [], ...NO_COUNTS };
  } finally {
    inflight = false;
    emit();
  }
}

/**
 * Re-reads the alerts now (not at the next 30 s tick). Called after an admin fulfils, approves, rejects or
 * waives an order so the Home alert, the Billing badge and the bell clear at once instead of looking stale.
 */
export function refreshAdminAlerts(): void {
  void refresh();
}

function start() {
  subscriberCount += 1;
  if (pollTimer !== null) return;
  void refresh();
  pollTimer = setInterval(() => void refresh(), POLL_INTERVAL_MS);
}

function stop() {
  subscriberCount = Math.max(0, subscriberCount - 1);
  if (subscriberCount > 0 || pollTimer === null) return;
  clearInterval(pollTimer);
  pollTimer = null;
}

/**
 * Live admin fulfilment alerts (paid orders awaiting manual fulfilment +
 * payment proofs awaiting review), sourced from GET /v1/admin/alerts.
 *
 * Hard role guard: non-admins never subscribe, so the endpoint is never
 * fetched for them (it would 403 anyway). While unsubscribed everyone reads
 * the canonical IDLE_STATE sentinel, keeping referential equality stable.
 */
export function useAdminAlerts(): AdminAlertsState {
  const { user } = useAuth();
  const isAdmin = user?.role === 'admin';

  const subscribe = useCallback((onStoreChange: () => void) => {
    if (!isAdmin) return () => {};
    listeners.add(onStoreChange);
    start();
    return () => {
      listeners.delete(onStoreChange);
      stop();
    };
  }, [isAdmin]);

  return useSyncExternalStore(
    subscribe,
    isAdmin ? getSnapshot : getIdleSnapshot,
    getIdleSnapshot,
  );
}

function getSnapshot(): AdminAlertsState {
  return state;
}

function getIdleSnapshot(): AdminAlertsState {
  return IDLE_STATE;
}