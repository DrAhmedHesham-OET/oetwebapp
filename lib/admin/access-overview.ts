/**
 * ACC-01 (owner brief 13 Nov 2026): the full list of what a learner holds, for the admin Access > Plan panel.
 *
 * `GET /v1/admin/users/{id}/access/overview` returns one row per package, add-on, scholarship and Sami grant
 * (with state, end date and source). This file is the pure mapping on top of it: normalise, de-duplicate, flag the
 * primary package from the editing model the page already holds, sort, and split current from ended. It also builds a
 * degraded list from that editing model alone, so the panel never goes blank when the overview read fails.
 *
 * No React here; every function is a plain function of its arguments.
 */

import { apiClient } from '@/lib/api';
import type { UserAccessSubscriptionRow } from '@/lib/api/user-access-packages';
import type { UserAccess } from '@/lib/user-access';

export type AccessOverviewKind = 'package' | 'addon' | 'scholarship' | 'companion';

/** active = grants access now; pending = awaiting activation / not started; paused = frozen etc.; expired; revoked = cancelled. */
export type AccessOverviewState = 'active' | 'pending' | 'paused' | 'expired' | 'revoked';

export type AccessOverviewSource = 'purchase' | 'admin_grant' | 'other';

export interface AccessOverviewItem {
  /** Unique per card, e.g. `sub:<id>`, `item:<id>`. */
  key: string;
  kind: AccessOverviewKind;
  name: string;
  code: string;
  /** The package row (packages) or the package / hidden container an add-on hangs off. */
  subscriptionId: string | null;
  state: AccessOverviewState;
  /** Raw status text from the backend (Active, Pending, Frozen, Cancelled ...). */
  status: string;
  startsAt: string | null;
  endsAt: string | null;
  source: AccessOverviewSource;
  /** Name of the package an add-on is attached to, when it hangs off one. */
  parentName: string | null;
  quantity: number;
  fulfilmentStatus: string | null;
  note: string | null;
}

export interface UserAccessOverview {
  generatedAt: string;
  items: AccessOverviewItem[];
}

export interface AccessCard extends AccessOverviewItem {
  /** True for the learner's Primary package (taken from the access editing model, the single source of truth for it). */
  isPrimary: boolean;
}

export async function fetchUserAccessOverview(userId: string): Promise<UserAccessOverview> {
  return apiClient.get<UserAccessOverview>(`/v1/admin/users/${encodeURIComponent(userId)}/access/overview`);
}

const STATES: readonly AccessOverviewState[] = ['active', 'pending', 'paused', 'expired', 'revoked'];
const KINDS: readonly AccessOverviewKind[] = ['package', 'addon', 'scholarship', 'companion'];
const SOURCES: readonly AccessOverviewSource[] = ['purchase', 'admin_grant', 'other'];

const STATE_RANK: Record<AccessOverviewState, number> = { active: 0, paused: 1, pending: 2, expired: 3, revoked: 4 };
const KIND_RANK: Record<AccessOverviewKind, number> = { package: 0, addon: 1, scholarship: 2, companion: 3 };

function pickState(value: unknown): AccessOverviewState {
  const lowered = typeof value === 'string' ? value.toLowerCase() : '';
  return (STATES as readonly string[]).includes(lowered) ? (lowered as AccessOverviewState) : 'pending';
}

function pickKind(value: unknown): AccessOverviewKind {
  const lowered = typeof value === 'string' ? value.toLowerCase() : '';
  return (KINDS as readonly string[]).includes(lowered) ? (lowered as AccessOverviewKind) : 'package';
}

function pickSource(value: unknown): AccessOverviewSource {
  const lowered = typeof value === 'string' ? value.toLowerCase() : '';
  return (SOURCES as readonly string[]).includes(lowered) ? (lowered as AccessOverviewSource) : 'other';
}

function timeOf(value: string | null): number {
  if (!value) return Number.POSITIVE_INFINITY;
  const time = new Date(value).getTime();
  return Number.isNaN(time) ? Number.POSITIVE_INFINITY : time;
}

/**
 * Turns overview rows into cards: normalises unknown values, drops repeats of the same key, flags the primary
 * package from `access`, and sorts (current before ended, primary first, packages before add-ons, soonest end first).
 */
export function buildAccessCards(
  items: readonly AccessOverviewItem[],
  access: Pick<UserAccess, 'subscriptions'> | null,
): AccessCard[] {
  const primaryIds = new Set(
    (access?.subscriptions ?? []).filter((sub) => sub.isPrimary && !sub.isPending).map((sub) => sub.id),
  );

  const seen = new Set<string>();
  const cards: AccessCard[] = [];
  for (const item of items) {
    if (!item || !item.key || seen.has(item.key)) continue;
    seen.add(item.key);
    const kind = pickKind(item.kind);
    cards.push({
      ...item,
      kind,
      state: pickState(item.state),
      source: pickSource(item.source),
      name: item.name?.trim() || item.code || 'Unnamed access',
      quantity: Math.max(1, Number(item.quantity) || 1),
      isPrimary: kind === 'package' && Boolean(item.subscriptionId) && primaryIds.has(item.subscriptionId as string),
    });
  }

  return cards.sort((a, b) =>
    STATE_RANK[a.state] - STATE_RANK[b.state]
    || Number(b.isPrimary) - Number(a.isPrimary)
    || KIND_RANK[a.kind] - KIND_RANK[b.kind]
    || timeOf(a.endsAt) - timeOf(b.endsAt)
    || a.name.localeCompare(b.name));
}

/** Cards the learner can use now or soon (active, scheduled, paused) versus those that are over (expired, revoked). */
export function splitAccessCards(cards: readonly AccessCard[]): { current: AccessCard[]; ended: AccessCard[] } {
  const current: AccessCard[] = [];
  const ended: AccessCard[] = [];
  for (const card of cards) {
    (card.state === 'expired' || card.state === 'revoked' ? ended : current).push(card);
  }
  return { current, ended };
}

/** Changes whenever the editing model's set of saved packages or add-ons (or their status / dates) changes. */
export function accessSignature(access: UserAccess | null): string {
  if (!access) return 'none';
  return JSON.stringify([
    access.subscriptions
      .filter((sub) => !sub.isPending)
      .map((sub) => [sub.id, sub.status, sub.expiresAt, sub.startedAt ?? null, sub.isPrimary]),
    access.addOns.filter((addOn) => !addOn.isPending).map((addOn) => [addOn.code, addOn.subscriptionId ?? null, addOn.quantity ?? 1]),
  ]);
}

function subscriptionState(
  status: string,
  startedAt: string | null | undefined,
  expiresAt: string | null,
  now: number,
): AccessOverviewState {
  switch (status.toLowerCase()) {
    case 'cancelled':
      return 'revoked';
    case 'expired':
      return 'expired';
    case 'pending':
      return 'pending';
    case 'frozen':
    case 'paused':
    case 'suspended':
    case 'pastdue':
      return 'paused';
    default:
      break;
  }
  if (expiresAt && new Date(expiresAt).getTime() <= now) return 'expired';
  if (startedAt && new Date(startedAt).getTime() > now) return 'pending';
  return 'active';
}

/**
 * Degraded list from the editing model alone (used when the overview read fails): the saved packages, and the saved
 * add-ons by code. Add-ons carry no name, end date or source here, which is exactly why the overview exists.
 */
export function cardsFromAccess(access: UserAccess | null, now: number = Date.now()): AccessOverviewItem[] {
  if (!access) return [];
  const items: AccessOverviewItem[] = [];
  const packageNames = new Map<string, string>();

  for (const sub of access.subscriptions) {
    if (sub.isPending) continue;
    packageNames.set(sub.id, sub.planName || sub.planCode);
    items.push({
      key: `sub:${sub.id}`,
      kind: 'package',
      name: sub.planName || sub.planCode,
      code: sub.planCode,
      subscriptionId: sub.id,
      state: subscriptionState(sub.status, sub.startedAt, sub.expiresAt, now),
      status: sub.status,
      startsAt: sub.startedAt ?? null,
      endsAt: sub.expiresAt,
      source: 'other',
      parentName: null,
      quantity: 1,
      fulfilmentStatus: (sub as UserAccessSubscriptionRow).fulfilmentStatus ?? null,
      note: null,
    });
  }

  access.addOns.forEach((addOn, index) => {
    if (addOn.isPending) return;
    items.push({
      key: `addon:${addOn.code}:${addOn.subscriptionId ?? ''}:${index}`,
      kind: 'addon',
      name: addOn.code,
      code: addOn.code,
      subscriptionId: addOn.subscriptionId ?? null,
      state: 'active',
      status: 'Active',
      startsAt: null,
      endsAt: null,
      source: 'other',
      parentName: addOn.subscriptionId ? packageNames.get(addOn.subscriptionId) ?? null : null,
      quantity: addOn.quantity ?? 1,
      fulfilmentStatus: null,
      note: null,
    });
  });

  return items;
}

// ── Display ──────────────────────────────────────────────────────────────

const KIND_LABELS: Record<AccessOverviewKind, string> = {
  package: 'Package',
  addon: 'Add-on',
  scholarship: 'Scholarship',
  companion: 'Sami access',
};

export function accessKindLabel(kind: AccessOverviewKind): string {
  return KIND_LABELS[kind];
}

export function accessSourceLabel(source: AccessOverviewSource): string {
  switch (source) {
    case 'purchase':
      return 'Purchased';
    case 'admin_grant':
      return 'Admin granted';
    default:
      return 'Source not recorded';
  }
}

function humanise(status: string): string {
  const spaced = status.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/[_-]+/g, ' ').trim();
  return spaced ? spaced.charAt(0).toUpperCase() + spaced.slice(1).toLowerCase() : status;
}

export function accessStateLabel(card: Pick<AccessCard, 'state' | 'status'>): string {
  switch (card.state) {
    case 'active':
      return 'Active';
    case 'pending':
      return card.status.toLowerCase() === 'pending' ? 'Pending' : 'Scheduled';
    case 'paused':
      return humanise(card.status);
    case 'expired':
      return 'Expired';
    default:
      return 'Revoked';
  }
}

export type AccessStateTone = 'success' | 'warning' | 'info' | 'default' | 'danger';

export function accessStateTone(state: AccessOverviewState): AccessStateTone {
  switch (state) {
    case 'active':
      return 'success';
    case 'pending':
      return 'warning';
    case 'paused':
      return 'info';
    case 'revoked':
      return 'danger';
    default:
      return 'default';
  }
}

/** `12 May 2027`; an unreadable value is a dash, never "Invalid Date". */
export function formatAccessDate(value: string | null | undefined): string {
  if (!value) return '-';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return '-';
  return date.toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' });
}

/** The one date line a card shows, worded by state so "Ends" is never printed for something already over. */
export function accessDateLine(
  card: Pick<AccessCard, 'state' | 'startsAt' | 'endsAt'>,
  now: number = Date.now(),
): string {
  const ends = card.endsAt ? formatAccessDate(card.endsAt) : null;
  switch (card.state) {
    case 'active':
    case 'paused':
      return ends ? `Ends ${ends}` : 'No end date';
    case 'pending': {
      const startsInFuture = card.startsAt && new Date(card.startsAt).getTime() > now;
      if (startsInFuture) {
        return ends ? `Starts ${formatAccessDate(card.startsAt)} · Ends ${ends}` : `Starts ${formatAccessDate(card.startsAt)}`;
      }
      return ends ? `Ends ${ends}` : 'Awaiting activation';
    }
    default:
      return ends ? `Ended ${ends}` : 'No end date';
  }
}
