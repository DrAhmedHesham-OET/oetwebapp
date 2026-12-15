'use client';

import * as Popover from '@radix-ui/react-popover';
import { useCallback, forwardRef, useEffect, useMemo, useState, type ComponentPropsWithoutRef, type ReactNode } from 'react';
import {
  AlertTriangle,
  Bell,
  BellOff,
  BookOpen,
  Calendar,
  CheckCheck,
  CheckCircle2,
  ChevronRight,
  CreditCard,
  FileText,
  Inbox,
  Info,
  Megaphone,
  RefreshCw,
  Settings,
  Shield,
  Target,
  UserCog,
  WifiOff,
  X,
} from 'lucide-react';
import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { motion, useReducedMotionConfig } from 'motion/react';
import { getMotionDelay, getSurfaceTransition, getSurfaceVariants, prefersReducedMotion } from '@/lib/motion';
import { useRiseNudge } from '@/hooks/use-rise-nudge';
import { useLearnerTimeZone } from '@/hooks/use-learner-time-zone';
import { formatLocaleInTimeZone, utcToZonedParts } from '@/lib/domain/local-time';
import { useNotificationCenter, useNotificationState, useOptionalNotificationState } from '@/contexts/notification-center-context';
import { useAdminAlerts, type AdminAlertItem } from '@/hooks/use-admin-alerts';
import { Button } from '@/components/ui/button';
import { Drawer } from '@/components/ui/modal';
import { cn } from '@/lib/utils';
import { setAppBadgeCount } from '@/lib/mobile/app-badge';
import type { NotificationFeedItem, NotificationSeverity } from '@/lib/types/notifications';

/* ────────────────────────────────────────────────────────────── */
/*  Helpers                                                       */
/* ────────────────────────────────────────────────────────────── */

function relativeTime(value: string, timeZone: string): string {
  const now = Date.now();
  const date = new Date(value);
  const diffMs = now - date.getTime();
  const diffSec = Math.floor(diffMs / 1000);
  const diffMin = Math.floor(diffSec / 60);
  const diffHr = Math.floor(diffMin / 60);
  const diffDay = Math.floor(diffHr / 24);

  if (diffSec < 60) return 'Just now';
  if (diffMin < 60) return `${diffMin}m ago`;
  if (diffHr < 24) return `${diffHr}h ago`;
  if (diffDay === 1) return 'Yesterday';
  if (diffDay < 7) return `${diffDay}d ago`;
  return formatLocaleInTimeZone(date, timeZone, 'date', undefined, { month: 'short', day: 'numeric' }, '');
}

function humanizeCategory(raw: string): string {
  return raw.split('_').map((w) => w.charAt(0).toUpperCase() + w.slice(1)).join(' ');
}

/* ── Severity visuals ── */

const SEVERITY_STYLES: Record<NotificationSeverity, { bg: string; text: string; accent: string; icon: ReactNode }> = {
  info:     { bg: 'bg-info/10',       text: 'text-info',       accent: 'bg-info',    icon: <Info className="h-4 w-4" /> },
  success:  { bg: 'bg-success/10', text: 'text-success-strong', accent: 'bg-success', icon: <CheckCircle2 className="h-4 w-4" /> },
  warning:  { bg: 'bg-warning/10',     text: 'text-warning-strong',     accent: 'bg-warning',   icon: <AlertTriangle className="h-4 w-4" /> },
  critical: { bg: 'bg-danger/10',         text: 'text-danger-strong',         accent: 'bg-danger',     icon: <Shield className="h-4 w-4" /> },
};

/* ── Category icons ── */

const CATEGORY_ICONS: Record<string, ReactNode> = {
  results:     <Target className="h-4 w-4" />,
  reviews:     <FileText className="h-4 w-4" />,
  study_plan:  <BookOpen className="h-4 w-4" />,
  reminders:   <Calendar className="h-4 w-4" />,
  readiness:   <Target className="h-4 w-4" />,
  engagement:  <Megaphone className="h-4 w-4" />,
  billing:     <CreditCard className="h-4 w-4" />,
  account:     <UserCog className="h-4 w-4" />,
  freeze:      <AlertTriangle className="h-4 w-4" />,
  review_ops:  <FileText className="h-4 w-4" />,
  calibration: <Target className="h-4 w-4" />,
  schedule:    <Calendar className="h-4 w-4" />,
  operations:  <Settings className="h-4 w-4" />,
};

function itemIcon(item: NotificationFeedItem): ReactNode {
  const catIcon = CATEGORY_ICONS[item.category];
  if (catIcon) return catIcon;
  return SEVERITY_STYLES[item.severity]?.icon ?? <Megaphone className="h-4 w-4" />;
}

/* ── Date grouping ── */

function dateGroupLabel(value: string, timeZone: string): string {
  // Whole days are cut in the candidate's own time zone (`YYYY-MM-DD` keys compare in order).
  const itemDay = utcToZonedParts(value, timeZone)?.date;
  const today = utcToZonedParts(new Date(), timeZone)?.date;
  if (!itemDay || !today) return 'Earlier';
  const [year, month, day] = today.split('-').map(Number);
  const yesterday = new Date(Date.UTC(year, month - 1, day - 1)).toISOString().slice(0, 10);

  if (itemDay >= today) return 'Today';
  if (itemDay >= yesterday) return 'Yesterday';
  return 'Earlier';
}

type DateGroup = { label: string; items: NotificationFeedItem[] };

function groupByDate(items: NotificationFeedItem[], timeZone: string): DateGroup[] {
  const groups: DateGroup[] = [];
  let currentLabel = '';
  for (const item of items) {
    const label = dateGroupLabel(item.createdAt, timeZone);
    if (label !== currentLabel) {
      currentLabel = label;
      groups.push({ label, items: [item] });
    } else {
      groups[groups.length - 1]!.items.push(item);
    }
  }
  return groups;
}

type CategoryFacet = { key: string; label: string; total: number; unread: number };

function buildCategoryFacets(items: NotificationFeedItem[]): CategoryFacet[] {
  const map = new Map<string, { total: number; unread: number }>();
  for (const item of items) {
    const entry = map.get(item.category) ?? { total: 0, unread: 0 };
    entry.total += 1;
    if (!item.isRead) entry.unread += 1;
    map.set(item.category, entry);
  }
  return Array.from(map.entries())
    .map(([key, value]) => ({ key, label: humanizeCategory(key), ...value }))
    .sort((left, right) => right.unread - left.unread || right.total - left.total || left.label.localeCompare(right.label));
}

/* ────────────────────────────────────────────────────────────── */
/*  Small building blocks                                         */
/* ────────────────────────────────────────────────────────────── */

function HeaderIconButton({
  label,
  onClick,
  href,
  children,
}: {
  label: string;
  onClick?: () => void;
  href?: string;
  children: ReactNode;
}) {
  const className =
    'touch-expand inline-flex h-9 w-9 items-center justify-center rounded-lg text-muted transition-colors hover:bg-background-light hover:text-navy focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary/50';
  if (href) {
    return (
      <Link href={href} onClick={onClick} aria-label={label} className={className}>
        {children}
      </Link>
    );
  }
  return (
    <button type="button" onClick={onClick} aria-label={label} className={className}>
      {children}
    </button>
  );
}

/* ────────────────────────────────────────────────────────────── */
/*  Notification Item                                             */
/* ────────────────────────────────────────────────────────────── */

/*
 * Admin fulfilment alerts reuse the generic NotificationItem renderer, mapped
 * onto the feed-item shape. They are ephemeral (never stored in the user's
 * inbox), so they are always isRead:false and never pass through markRead —
 * the count clears only when the backend queue drains.
 */
function toAdminAlertFeedItem(alert: AdminAlertItem): NotificationFeedItem {
  const eventKey = `admin-alert:${alert.alertType}`;
  return {
    id: eventKey,
    eventKey,
    category: 'operations',
    title: alert.title,
    body: alert.description,
    actionUrl: alert.actionRoute,
    severity: alert.severity,
    isRead: false,
    channels: [],
    createdAt: alert.detectedAt,
    readAt: null,
  };
}

function NotificationItem({
  item,
  index,
  reducedMotion,
  timeZone,
  onOpen,
}: {
  item: NotificationFeedItem;
  index: number;
  reducedMotion: boolean;
  timeZone: string;
  onOpen: (item: NotificationFeedItem) => void;
}) {
  const itemVariants = getSurfaceVariants('item', reducedMotion);
  const itemTransition = getSurfaceTransition('item', reducedMotion);
  const severity = SEVERITY_STYLES[item.severity] ?? SEVERITY_STYLES.info;

  return (
    <motion.button
      type="button"
      data-read={item.isRead ? 'true' : 'false'}
      variants={itemVariants}
      initial="hidden"
      animate="visible"
      transition={{ ...itemTransition, delay: getMotionDelay(index, reducedMotion) }}
      onClick={() => onOpen(item)}
      className={cn(
        'group relative flex w-full items-start gap-3 overflow-hidden rounded-xl px-3 py-3 text-left transition-colors duration-200',
        item.isRead
          ? 'hover:bg-background-light'
          : 'bg-primary/[0.04] hover:bg-primary/[0.07] dark:bg-primary/[0.10] dark:hover:bg-primary/[0.14]',
      )}
    >
      {/* ── Severity accent (unread only) ── */}
      {!item.isRead && <span className={cn('absolute inset-y-2 left-0 w-[3px] rounded-full', severity.accent)} />}

      {/* ── Avatar icon ── */}
      <div className={cn('mt-0.5 flex h-9 w-9 shrink-0 items-center justify-center rounded-xl', severity.bg, severity.text)}>
        {itemIcon(item)}
      </div>

      {/* ── Content ── */}
      <div className="min-w-0 flex-1">
        <div className="flex items-start justify-between gap-2">
          <p className={cn('text-sm leading-snug', item.isRead ? 'font-medium text-navy/75' : 'font-semibold text-navy')}>
            {item.title}
          </p>
          <span className="mt-0.5 shrink-0 text-2xs tabular-nums text-muted">{relativeTime(item.createdAt, timeZone)}</span>
        </div>
        <p className="mt-0.5 line-clamp-2 text-xs leading-relaxed text-muted">{item.body}</p>
        <div className="mt-1.5 flex items-center gap-2">
          <span className="inline-flex items-center gap-1 rounded-md bg-background-light px-1.5 py-0.5 text-2xs font-medium text-muted">
            {humanizeCategory(item.category)}
          </span>
          {item.actionUrl && (
            <span className="inline-flex items-center gap-0.5 text-2xs font-medium text-primary">
              View
              <ChevronRight className="h-3 w-3" aria-hidden="true" />
            </span>
          )}
        </div>
      </div>

      {/* ── Unread dot ── */}
      {!item.isRead && (
        <span className="absolute right-3 top-3 h-2 w-2 rounded-full bg-primary" />
      )}
    </motion.button>
  );
}

/* ────────────────────────────────────────────────────────────── */
/*  Panel Content                                                 */
/* ────────────────────────────────────────────────────────────── */

function NotificationCenterContent({
  variant,
  onNavigate,
  onClose,
}: {
  variant: 'popover' | 'drawer';
  onNavigate?: () => void;
  onClose?: () => void;
}) {
  const {
    notifications,
    unreadCount,
    totalCount,
    hasMore,
    isLoading,
    isRefreshing,
    error,
    connectionStatus,
    refreshFeed,
    loadMore,
    markRead,
    markAllRead,
  } = useNotificationCenter();
  // Backend-side ops alerts (manual fulfilment queue). Rendered as a pinned
  // group above the personal feed; adds to the bell's unread pill below.
  const { alerts: adminAlerts, totalAlertCount: adminAlertCount } = useAdminAlerts();
  const reducedMotion = prefersReducedMotion(useReducedMotionConfig());
  const { timeZone } = useLearnerTimeZone();
  const [tab, setTab] = useState<'all' | 'unread'>('all');
  const [category, setCategory] = useState<string | null>(null);

  const facets = useMemo(() => buildCategoryFacets(notifications), [notifications]);

  // If the active category filter disappears (feed refreshed away), reset to All.
  useEffect(() => {
    if (category && !facets.some((facet) => facet.key === category)) {
      setCategory(null);
    }
  }, [category, facets]);

  const filtered = useMemo(() => {
    let list = notifications;
    if (tab === 'unread') list = list.filter((n) => !n.isRead);
    if (category) list = list.filter((n) => n.category === category);
    return list;
  }, [tab, category, notifications]);
  const dateGroups = useMemo(() => groupByDate(filtered, timeZone), [filtered, timeZone]);

  const handleOpen = async (item: NotificationFeedItem) => {
    if (!item.isRead) {
      try { await markRead(item.id); } catch { /* keep actionable */ }
    }
    onNavigate?.();
    if (item.actionUrl) window.location.assign(item.actionUrl);
  };

  // Admin alerts navigate straight to their action route WITHOUT markRead —
  // they are derived view models, not inbox rows, and stay visible until the
  // backend clears them (order fulfilled / proof reviewed).
  const handleOpenAdminAlert = useCallback((item: NotificationFeedItem) => {
    if (item.actionUrl) window.location.assign(item.actionUrl);
    onNavigate?.();
  }, [onNavigate]);

  const isDrawer = variant === 'drawer';
  let globalIdx = 0;

  return (
    <div
      className={cn(
        'flex flex-col',
        isDrawer ? 'h-full overflow-hidden' : 'max-h-[min(34rem,80vh)]',
      )}
    >

      {/* ━━ Header ━━ */}
      <div className="flex shrink-0 items-center justify-between gap-2 border-b border-border/70 pb-3">
        <div className="flex min-w-0 items-center gap-2.5">
          <div className="flex h-9 w-9 shrink-0 items-center justify-center rounded-xl bg-primary/10 text-primary">
            <Bell className="h-[18px] w-[18px]" />
          </div>
          <div className="min-w-0">
            <h2 className="truncate text-sm font-semibold tracking-tight text-navy">Notifications</h2>
            <p className="mt-0.5 text-2xs text-muted">
              {/* Keep the header in step with the bell pill, which counts
                  `totalAlertCount` — the pinned admin alerts are not inbox
                  rows, so they never appear in `unreadCount` or the Unread
                  tab, and `alerts` may be a capped view of the total. */}
              {unreadCount > 0 || adminAlertCount > 0
                ? [
                    unreadCount > 0 ? `${unreadCount} unread` : null,
                    adminAlertCount > 0
                      ? `${adminAlertCount} admin alert${adminAlertCount === 1 ? '' : 's'}`
                      : null,
                    `${totalCount} total`,
                  ]
                    .filter(Boolean)
                    .join(' · ')
                : 'All caught up'}
            </p>
          </div>
        </div>
        <div className="flex shrink-0 items-center gap-0.5">
          <HeaderIconButton label="Refresh" onClick={() => void refreshFeed({ reset: true })}>
            <RefreshCw className={cn('h-4 w-4', isRefreshing && 'animate-spin')} />
          </HeaderIconButton>
          <HeaderIconButton label="Notification settings" href="/settings/notifications" onClick={() => onNavigate?.()}>
            <Settings className="h-4 w-4" />
          </HeaderIconButton>
          {isDrawer && (
            <HeaderIconButton label="Close" onClick={() => onClose?.()}>
              <X className="h-[18px] w-[18px]" />
            </HeaderIconButton>
          )}
        </div>
      </div>

      {/* ━━ Tabs + Mark all read ━━ */}
      <div className="flex shrink-0 items-center justify-between px-0.5 pt-3">
        <div className="flex rounded-lg bg-background-light p-0.5">
          {(['all', 'unread'] as const).map((value) => (
            <button
              key={value}
              type="button"
              onClick={() => setTab(value)}
              aria-pressed={tab === value}
              className={cn(
                'touch-expand rounded-md px-3 py-1.5 text-xs font-semibold transition-[color,background-color,box-shadow] duration-150',
                tab === value
                  ? 'bg-surface text-navy shadow-sm'
                  : 'text-muted hover:text-navy',
              )}
            >
              {value === 'all' ? 'All' : `Unread${unreadCount > 0 ? ` (${unreadCount})` : ''}`}
            </button>
          ))}
        </div>
        <button
          type="button"
          onClick={() => void markAllRead()}
          disabled={unreadCount === 0}
          className="touch-expand inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium text-primary transition-colors hover:bg-primary/5 disabled:cursor-not-allowed disabled:text-muted/40 disabled:hover:bg-transparent"
        >
          <CheckCheck className="h-3.5 w-3.5" aria-hidden="true" />
          Mark all read
        </button>
      </div>

      {/* ━━ Category filter chips ━━ */}
      {facets.length > 1 && (
        <div className="-mx-1 mt-2 flex shrink-0 gap-1.5 overflow-x-auto px-1 pb-0.5 [scrollbar-width:none] [&::-webkit-scrollbar]:hidden">
          <button
            type="button"
            onClick={() => setCategory(null)}
            aria-pressed={category === null}
            className={cn(
              'touch-expand shrink-0 rounded-full px-3 py-1 text-xs font-medium transition-colors',
              category === null ? 'bg-primary text-white dark:bg-primary-700' : 'bg-background-light text-muted hover:text-navy',
            )}
          >
            All
          </button>
          {facets.map((facet) => (
            <button
              key={facet.key}
              type="button"
              onClick={() => setCategory(facet.key)}
              aria-pressed={category === facet.key}
              className={cn(
                'touch-expand inline-flex shrink-0 items-center gap-1.5 rounded-full px-3 py-1 text-xs font-medium transition-colors',
                category === facet.key ? 'bg-primary text-white dark:bg-primary-700' : 'bg-background-light text-muted hover:text-navy',
              )}
            >
              {facet.label}
              {facet.unread > 0 && (
                <span
                  className={cn(
                    'inline-flex h-4 min-w-4 items-center justify-center rounded-full px-1 text-3xs font-bold tabular-nums',
                    category === facet.key ? 'bg-white/25 text-white' : 'bg-primary/15 text-primary',
                  )}
                >
                  {facet.unread}
                </span>
              )}
            </button>
          ))}
        </div>
      )}

      {/* ━━ Connection warning ━━ */}
      {(connectionStatus === 'reconnecting' || connectionStatus === 'disconnected') && (
        <div className="mx-0.5 mt-2 flex shrink-0 items-center gap-2 rounded-lg bg-warning/10 px-3 py-2 text-xs text-warning-strong">
          <WifiOff className="h-3.5 w-3.5 shrink-0" />
          {connectionStatus === 'reconnecting' ? 'Reconnecting…' : 'Offline. Updates may be delayed.'}
        </div>
      )}

      {/* ━━ Error ━━ */}
      {error && (
        <div className="mx-0.5 mt-2 shrink-0 rounded-lg bg-danger/10 px-3 py-2 text-xs text-danger-strong">{error}</div>
      )}

      {/* ━━ Admin ops alerts (above the personal feed, independent of tabs/filters) ━━ */}
      {adminAlerts.length > 0 && (
        <div className="mx-0.5 mt-2 shrink-0 overflow-hidden rounded-xl border border-warning/20">
          <div className="flex items-center justify-between border-b border-inherit bg-warning/10 px-3 py-2">
            <p className="tile-label text-warning-strong">
              Admin alerts
            </p>
            <span className="inline-flex h-4 min-w-4 items-center justify-center rounded-full bg-warning-strong px-1 text-3xs font-bold tabular-nums leading-none text-white dark:bg-amber-700">
              {adminAlerts.length}
            </span>
          </div>
          <div className="space-y-0.5 px-1 py-1">
            {adminAlerts.map((alert, index) => {
              const feedItem = toAdminAlertFeedItem(alert);
              return (
                <NotificationItem
                  key={feedItem.id}
                  item={feedItem}
                  index={index}
                  reducedMotion={reducedMotion}
                  timeZone={timeZone}
                  onOpen={handleOpenAdminAlert}
                />
              );
            })}
          </div>
        </div>
      )}

      {/* ━━ Notification list ━━ */}
      <div className="mt-2 flex min-h-0 flex-1 flex-col overflow-y-auto overscroll-contain">
        {isLoading && filtered.length === 0 && (
          <div className="flex flex-1 items-center justify-center py-16" role="status">
            <div className="h-7 w-7 animate-spin rounded-full border-[2.5px] border-primary/20 border-t-primary" aria-hidden="true" />
            <span className="sr-only">Loading notifications</span>
          </div>
        )}

        {!isLoading && filtered.length === 0 && (
          <div className="flex flex-1 flex-col items-center justify-center gap-4 px-6 py-16 text-center">
            <div className={cn(
              'flex h-16 w-16 items-center justify-center rounded-2xl',
              tab === 'unread' || category ? 'bg-success/10' : 'bg-primary/5',
            )}>
              {tab === 'unread' || category
                ? <BellOff className="h-8 w-8 text-success-strong/70" />
                : <Inbox className="h-8 w-8 text-primary/30" />
              }
            </div>
            <div>
              <p className="text-sm font-semibold text-navy">
                {category
                  ? `No ${humanizeCategory(category)} notifications`
                  : tab === 'unread' ? "You're all caught up" : 'No notifications yet'}
              </p>
              {tab === 'unread' && !category ? null : (
                <p className="mx-auto mt-1 max-w-[15rem] text-xs leading-relaxed text-muted">
                  {category
                    ? 'Try a different category or clear the filter.'
                    : "When something needs your attention, it'll appear here."}
                </p>
              )}
            </div>
            {category && (
              <button
                type="button"
                onClick={() => setCategory(null)}
                className="touch-expand rounded-full bg-background-light px-4 py-1.5 text-xs font-medium text-navy transition-colors hover:bg-border/60"
              >
                Clear filter
              </button>
            )}
          </div>
        )}

        {dateGroups.map((group) => (
          <div key={group.label} className="mb-1">
            <div className="sticky top-0 z-10 bg-surface px-3 pb-1 pt-2">
              <p className="tile-label text-muted">{group.label}</p>
            </div>
            <div className="space-y-0.5 px-1">
              {group.items.map((item) => {
                const idx = globalIdx++;
                return (
                  <NotificationItem
                    key={item.id}
                    item={item}
                    index={idx}
                    reducedMotion={reducedMotion}
                    timeZone={timeZone}
                    onOpen={(n) => void handleOpen(n)}
                  />
                );
              })}
            </div>
          </div>
        ))}
      </div>

      {/* ━━ Sticky footer ━━ */}
      <div className="shrink-0 border-t border-border/70 pt-2.5">
        {hasMore ? (
          <Button
            type="button"
            variant="ghost"
            size="sm"
            onClick={() => void loadMore()}
            loading={isRefreshing}
            className="mb-1 w-full text-xs"
          >
            Load older notifications
          </Button>
        ) : filtered.length > 0 ? (
          <p className="pb-1 text-center text-2xs text-muted">No older notifications.</p>
        ) : null}
        <div className="flex items-center justify-between px-1 pb-0.5">
          <span className="inline-flex items-center gap-1.5 text-2xs text-muted">
            <span
              className={cn(
                'h-1.5 w-1.5 rounded-full',
                connectionStatus === 'connected' ? 'bg-success'
                  : connectionStatus === 'reconnecting' ? 'bg-warning'
                  : 'bg-muted/50',
              )}
            />
            {connectionStatus === 'connected' ? 'Live'
              : connectionStatus === 'reconnecting' ? 'Reconnecting'
              : connectionStatus === 'connecting' ? 'Connecting' : 'Offline'}
          </span>
          <Link
            href="/settings/notifications"
            onClick={() => onNavigate?.()}
            className="inline-flex items-center gap-1 text-2xs font-medium text-muted transition-colors hover:text-primary"
          >
            <Settings className="h-3 w-3" aria-hidden="true" />
            Settings
          </Link>
        </div>
      </div>
    </div>
  );
}

/* ────────────────────────────────────────────────────────────── */
/*  Bell Button                                                   */
/* ────────────────────────────────────────────────────────────── */

type NotificationBellButtonProps = ComponentPropsWithoutRef<'button'> & { open?: boolean };

const NotificationBellButton = forwardRef<HTMLButtonElement, NotificationBellButtonProps>(
  function NotificationBellButton({ open, className, ...buttonProps }, ref) {
    // Only `unreadCount`/`connectionStatus` are needed here — subscribe to
    // state-only context so the bell button skips re-renders caused by action
    // reference changes.
    const { unreadCount, connectionStatus, isLoading } = useNotificationState();
    // Admin fulfilment alerts ride the EXISTING unread pill (added, not a
    // separate dot) so ops load is visible at a glance alongside inbox mail.
    const { totalAlertCount: adminAlertCount } = useAdminAlerts();
    const displayUnreadCount = unreadCount + adminAlertCount;
    const isDegraded = connectionStatus === 'reconnecting' || connectionStatus === 'disconnected';
    // A one-shot bell nudge + badge pop when new items arrive, never for the
    // first load (CSS keyframes, so reduced motion and exam stillness apply).
    const nudge = useRiseNudge(displayUnreadCount, !isLoading);
    // Same count on the phone's app icon (learner inbox only; admin alerts stay in the app).
    useEffect(() => {
      if (!isLoading) void setAppBadgeCount(unreadCount);
    }, [unreadCount, isLoading]);
    return (
      <button
        ref={ref}
        type="button"
        className={cn(
          'relative inline-flex h-11 w-11 items-center justify-center rounded-lg p-2.5 text-muted transition-colors hover:bg-primary/10 hover:text-primary focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-primary',
          className,
        )}
        aria-label={
          buttonProps['aria-label'] ??
          `Notifications${
            displayUnreadCount > 0
              ? ` (${[
                    unreadCount > 0 ? `${unreadCount} unread` : null,
                    adminAlertCount > 0
                      ? `${adminAlertCount} admin alert${adminAlertCount === 1 ? '' : 's'}`
                      : null,
                  ]
                    .filter(Boolean)
                    .join(', ')})`
              : ''
          }${isDegraded ? ', live updates paused' : ''}`
        }
        title="Notifications"
        aria-expanded={open ?? buttonProps['aria-expanded']}
        {...buttonProps}
      >
        <span key={nudge} className={cn('inline-flex', nudge > 0 && 'bell-nudge')}>
          <Bell className="h-5 w-5" aria-hidden="true" />
        </span>
        {displayUnreadCount > 0 && (
          <span
            key={`badge-${nudge}`}
            className={cn(
              'absolute -right-0.5 -top-0.5 inline-flex min-w-[16px] items-center justify-center rounded-full bg-primary px-1 py-px text-3xs font-bold leading-none text-white shadow-sm dark:bg-violet-700 lg:min-w-[18px]',
              nudge > 0 && 'pop-in',
            )}
          >
            {displayUnreadCount > 99 ? '99+' : displayUnreadCount}
          </span>
        )}
        {isDegraded && (
          <span
            className={cn(
              'absolute -bottom-0.5 -right-0.5 h-2.5 w-2.5 rounded-full border-2 border-surface',
              connectionStatus === 'reconnecting' ? 'bg-warning' : 'bg-muted/60',
            )}
            aria-hidden="true"
          />
        )}
      </button>
    );
  },
);

/* ────────────────────────────────────────────────────────────── */
/*  Notification Center (export)                                  */
/* ────────────────────────────────────────────────────────────── */

export function NotificationCenter({ triggerClassName }: { triggerClassName?: string } = {}) {
  const notificationState = useOptionalNotificationState();
  const [desktopOpen, setDesktopOpen] = useState(false);
  const [mobileOpen, setMobileOpen] = useState(false);
  // Close both surfaces on route change (the header persists across navigations).
  const pathname = usePathname();
  const [openedAt, setOpenedAt] = useState(pathname);
  if (openedAt !== pathname) { setOpenedAt(pathname); setDesktopOpen(false); setMobileOpen(false); }

  if (!notificationState) return null;

  return (
    <>
      {/* Desktop popover */}
      <div className="hidden md:block">
        <Popover.Root open={desktopOpen} onOpenChange={setDesktopOpen}>
          <Popover.Trigger asChild>
             <NotificationBellButton open={desktopOpen} className={triggerClassName} />
          </Popover.Trigger>
          <Popover.Portal>
            <Popover.Content
              align="end"
              sideOffset={12}
              className="z-[100] w-[24rem] max-w-[calc(100vw-2rem)] origin-[var(--radix-popover-content-transform-origin)] rounded-2xl border border-border bg-surface p-4 shadow-lg data-[state=open]:animate-in data-[state=open]:fade-in-0 data-[state=open]:zoom-in-[0.97] data-[state=open]:slide-in-from-top-3 data-[state=closed]:animate-out data-[state=closed]:fade-out-0 data-[state=closed]:zoom-out-[0.97] duration-200"
            >
              <NotificationCenterContent variant="popover" onNavigate={() => setDesktopOpen(false)} />
            </Popover.Content>
          </Popover.Portal>
        </Popover.Root>
      </div>

      {/* Mobile drawer — the content renders its own rich header (with a close
          button), so the Drawer chrome intentionally omits its `title` to avoid
          a duplicate "Notifications" bar. */}
      <div className="md:hidden">
        <NotificationBellButton onClick={() => setMobileOpen(true)} open={mobileOpen} className={triggerClassName} />
        <Drawer
          open={mobileOpen}
          onClose={() => setMobileOpen(false)}
          ariaLabel="Notifications"
          className="max-w-full sm:max-w-md"
        >
          <NotificationCenterContent
            variant="drawer"
            onNavigate={() => setMobileOpen(false)}
            onClose={() => setMobileOpen(false)}
          />
        </Drawer>
      </div>
    </>
  );
}
