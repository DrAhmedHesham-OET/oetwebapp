'use client';

import type { HubConnection } from '@microsoft/signalr';
import { Toast } from '@/components/ui/alert';
import { ensureFreshAccessToken, forceSignOutAndRedirect } from '@/lib/auth-client';
import { env } from '@/lib/env';
import {
  createPushSubscription,
  deletePushSubscription,
  fetchNotificationPreferences,
  fetchNotifications,
  fetchPushConfiguration,
  markAllNotificationsRead,
  markNotificationRead,
  updateNotificationPreferences,
} from '@/lib/notifications-api';
import type {
  NotificationFeedItem,
  NotificationPreferencePatchRequest,
  NotificationPreferencePayload,
  NotificationRealtimeEnvelope,
  PushSubscriptionPayload,
} from '@/lib/types/notifications';
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { getAppRuntimeKind } from '@/lib/runtime-signals';
import { getQueryClient } from '@/components/providers/query-provider';
import { useAuth } from './auth-context';
import { useRuntimeConfig } from '@/app/providers/RuntimeConfigProvider';

type ToastVariant = 'info' | 'success' | 'warning' | 'error';
type NotificationConnectionStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected';
type PushPermissionState = NotificationPermission | 'unsupported';

interface NotificationCenterContextValue {
  notifications: NotificationFeedItem[];
  unreadCount: number;
  totalCount: number;
  hasMore: boolean;
  isLoading: boolean;
  isRefreshing: boolean;
  error: string | null;
  connectionStatus: NotificationConnectionStatus;
  preferences: NotificationPreferencePayload | null;
  isPreferencesLoading: boolean;
  preferencesError: string | null;
  isUpdatingPreferences: boolean;
  pushSupported: boolean;
  pushPublicKeyConfigured: boolean;
  pushPermission: PushPermissionState;
  pushEnabled: boolean;
  isUpdatingPush: boolean;
  refreshFeed: (options?: { reset?: boolean; silent?: boolean }) => Promise<void>;
  loadMore: () => Promise<void>;
  markRead: (notificationId: string) => Promise<void>;
  markAllRead: () => Promise<void>;
  updatePreferences: (payload: NotificationPreferencePatchRequest) => Promise<NotificationPreferencePayload>;
  subscribeToPush: () => Promise<void>;
  unsubscribeFromPush: () => Promise<void>;
  /**
   * Loads the notification preferences and the browser-push configuration.
   * Neither is needed to show the bell, so they are fetched on first use: a
   * settings surface calls this when it mounts. Idempotent.
   */
  ensureSettingsLoaded: () => void;
}

/**
 * Split contexts so consumers can subscribe to just state OR just actions.
 * Action identities are stable (wrapped in useCallback), so components that
 * only need actions never re-render on state updates.
 */
type NotificationActionsValue = Pick<
  NotificationCenterContextValue,
  | 'refreshFeed'
  | 'loadMore'
  | 'markRead'
  | 'markAllRead'
  | 'updatePreferences'
  | 'subscribeToPush'
  | 'unsubscribeFromPush'
  | 'ensureSettingsLoaded'
>;
type NotificationStateValue = Omit<NotificationCenterContextValue, keyof NotificationActionsValue>;

const NotificationCenterContext = createContext<NotificationCenterContextValue | null>(null);
const NotificationStateContext = createContext<NotificationStateValue | null>(null);
const NotificationActionsContext = createContext<NotificationActionsValue | null>(null);

const PAGE_SIZE = 20;
const POLL_INTERVAL_MS = 30_000;
const PUSH_STORAGE_KEY = 'oet.notification.push-registration';
/** Feed event key of the per-item "your access is now active" record (backend NotificationEventKey.LearnerAccessGranted). */
const ACCESS_GRANTED_EVENT_KEY = 'LearnerAccessGranted';

/**
 * The entitlement just changed on the server. Refetch everything that derives from it (subscription, entitlement,
 * credits, Recalls, course content, the active-access list and the dashboard confirmation) so a learner who is already
 * signed in sees the real access without logging out. Best effort: a failure here must never affect the feed.
 */
function announceAccessGranted() {
  try {
    void getQueryClient().invalidateQueries();
  } catch {
    // The server state is authoritative; the next navigation refetches anyway.
  }
}

interface StoredPushRegistration {
  endpoint: string;
  subscriptionId: string;
}

function normalizeError(error: unknown, fallback: string): string {
  if (error instanceof Error && error.message.trim()) {
    return error.message;
  }

  return fallback;
}

/**
 * Page Visibility, not the runtime bridge's `data-app-active` (which is also
 * false for a visible-but-unfocused window): a tab the learner can still see
 * keeps its fallback poll.
 */
function isDocumentHidden(): boolean {
  return typeof document !== 'undefined' && document.visibilityState === 'hidden';
}

function mergeFeedItems(existingItems: NotificationFeedItem[], incomingItems: NotificationFeedItem[]) {
  const itemMap = new Map<string, NotificationFeedItem>();
  for (const item of existingItems) {
    itemMap.set(item.id, item);
  }
  for (const item of incomingItems) {
    itemMap.set(item.id, item);
  }

  return Array.from(itemMap.values()).sort(
    (left, right) => Date.parse(right.createdAt) - Date.parse(left.createdAt),
  );
}

function clonePreferences(preferences: NotificationPreferencePayload): NotificationPreferencePayload {
  return {
    ...preferences,
    eventPreferences: Object.fromEntries(
      Object.entries(preferences.eventPreferences).map(([eventKey, eventPreference]) => [
        eventKey,
        { ...eventPreference },
      ]),
    ),
    legacyLearnerSettings: { ...preferences.legacyLearnerSettings },
  };
}

function getPushPermission(): PushPermissionState {
  if (typeof window === 'undefined' || typeof Notification === 'undefined') {
    return 'unsupported';
  }

  return Notification.permission;
}

function severityToToastVariant(severity: NotificationFeedItem['severity']): ToastVariant {
  switch (severity) {
    case 'success':
      return 'success';
    case 'warning':
      return 'warning';
    case 'critical':
      return 'error';
    default:
      return 'info';
  }
}

function readStoredPushRegistration(): StoredPushRegistration | null {
  if (typeof window === 'undefined') {
    return null;
  }

  const rawValue = window.localStorage.getItem(PUSH_STORAGE_KEY);
  if (!rawValue) {
    return null;
  }

  try {
    const parsedValue = JSON.parse(rawValue) as StoredPushRegistration;
    if (!parsedValue.endpoint || !parsedValue.subscriptionId) {
      return null;
    }
    return parsedValue;
  } catch {
    return null;
  }
}

function writeStoredPushRegistration(value: StoredPushRegistration | null) {
  if (typeof window === 'undefined') {
    return;
  }

  if (!value) {
    window.localStorage.removeItem(PUSH_STORAGE_KEY);
    return;
  }

  window.localStorage.setItem(PUSH_STORAGE_KEY, JSON.stringify(value));
}

function base64UrlToArrayBuffer(value: string): ArrayBuffer {
  const paddedValue = `${value}${'='.repeat((4 - (value.length % 4 || 4)) % 4)}`
    .replace(/-/g, '+')
    .replace(/_/g, '/');
  const rawData = window.atob(paddedValue);
  const bytes = Uint8Array.from(rawData, (character) => character.charCodeAt(0));
  return bytes.buffer.slice(0);
}

async function ensureNotificationWorkerRegistered(): Promise<ServiceWorkerRegistration | null> {
  if (typeof window === 'undefined' || !('serviceWorker' in navigator)) {
    return null;
  }

  // Web push subscriptions belong to the website only: native shells use
  // Capacitor push, and a worker registered inside the native WebView would
  // compete with /sw.js for the '/' scope across updates.
  if (getAppRuntimeKind() !== 'web') {
    return null;
  }

  try {
    return await navigator.serviceWorker.register('/notification-worker.js', { scope: '/' });
  } catch {
    return null;
  }
}

function toPushPayload(subscription: PushSubscription): PushSubscriptionPayload | null {
  const rawKey = subscription.getKey('p256dh');
  const authKey = subscription.getKey('auth');
  if (!rawKey || !authKey) {
    return null;
  }

  const toBase64 = (arrayBuffer: ArrayBuffer) => {
    const bytes = new Uint8Array(arrayBuffer);
    let binary = '';
    bytes.forEach((byte) => {
      binary += String.fromCharCode(byte);
    });
    return window.btoa(binary);
  };

  return {
    endpoint: subscription.endpoint,
    p256dh: toBase64(rawKey),
    auth: toBase64(authKey),
    expiresAt: subscription.expirationTime ? new Date(subscription.expirationTime).toISOString() : null,
    userAgent: navigator.userAgent,
  };
}

export function NotificationCenterProvider({ children }: { children: ReactNode }) {
  const { isAuthenticated, loading } = useAuth();
  const runtimeConfig = useRuntimeConfig();
  // Prefer the DB-driven public VAPID key (runtime-config) and fall back to the
  // build-time NEXT_PUBLIC_* value so first paint / offline never breaks.
  const fallbackWebPushPublicKey = runtimeConfig.webPush.vapidPublicKey ?? env.webPushPublicKey;
  const [notifications, setNotifications] = useState<NotificationFeedItem[]>([]);
  const [unreadCount, setUnreadCount] = useState(0);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [isLoading, setIsLoading] = useState(true);
  const [isRefreshing, setIsRefreshing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  // Start as 'connecting', not 'disconnected': the bell/popover treat
  // 'disconnected' as a degraded state, and pinning the placeholder there made
  // every fresh mount look like an outage before the hub attempt even ran.
  const [connectionStatus, setConnectionStatus] = useState<NotificationConnectionStatus>('connecting');
  const [preferences, setPreferences] = useState<NotificationPreferencePayload | null>(null);
  const [isPreferencesLoading, setIsPreferencesLoading] = useState(true);
  const [preferencesError, setPreferencesError] = useState<string | null>(null);
  const [isUpdatingPreferences, setIsUpdatingPreferences] = useState(false);
  const [pushPermission, setPushPermission] = useState<PushPermissionState>(getPushPermission());
  const [pushEnabled, setPushEnabled] = useState(false);
  const [webPushPublicKey, setWebPushPublicKey] = useState(fallbackWebPushPublicKey);
  const [isUpdatingPush, setIsUpdatingPush] = useState(false);
  const [toastState, setToastState] = useState<{ message: string; variant: ToastVariant } | null>(null);
  const hubConnectionRef = useRef<HubConnection | null>(null);
  // Access-granted feed ids already seen in this session (null until the first feed load), so a live event or a
  // fallback poll announces each activation exactly once and the first load never announces history.
  const seenAccessGrantIdsRef = useRef<Set<string> | null>(null);
  // Preferences and the push configuration are only needed by the settings
  // surfaces, so they load on first use (ensureSettingsLoaded) instead of on
  // every page load. A learner who already granted browser push keeps the
  // push-configuration fetch at mount: their registration sync depends on it.
  const [settingsRequested, setSettingsRequested] = useState(false);
  const settingsRequestedRef = useRef(false);

  const pushSupported =
    typeof window !== 'undefined'
    && 'serviceWorker' in navigator
    && 'PushManager' in window
    && pushPermission !== 'unsupported';
  const pushPublicKeyConfigured = Boolean(webPushPublicKey);
  const pushConfigurationWanted = settingsRequested || pushPermission === 'granted';

  const ensureSettingsLoaded = useCallback(() => {
    if (settingsRequestedRef.current) {
      return;
    }

    settingsRequestedRef.current = true;
    // Flip loading together with the request so a settings surface never
    // renders an empty "no preferences" state between mount and first fetch.
    setIsPreferencesLoading(true);
    setSettingsRequested(true);
  }, []);

  useEffect(() => {
    if (!isAuthenticated) {
      // Unauthenticated: use the public runtime-config VAPID key (DB-driven)
      // with the NEXT_PUBLIC_* build-time value as the final fallback.
      setWebPushPublicKey(fallbackWebPushPublicKey);
      return;
    }

    if (!pushConfigurationWanted) {
      return;
    }

    let active = true;
    fetchPushConfiguration()
      .then((config) => {
        if (active) {
          setWebPushPublicKey(config.enabled ? config.publicKey : '');
        }
      })
      .catch((error) => {
        console.warn('Unable to load runtime browser push configuration.', error);
        if (active) {
          setWebPushPublicKey(fallbackWebPushPublicKey);
        }
      });

    return () => {
      active = false;
    };
  }, [isAuthenticated, fallbackWebPushPublicKey, pushConfigurationWanted]);

  const noteAccessGrants = useCallback((items: NotificationFeedItem[], isInitialLoad: boolean) => {
    const alreadyTracking = seenAccessGrantIdsRef.current !== null;
    const seen = seenAccessGrantIdsRef.current ?? new Set<string>();
    let sawNewActivation = false;
    for (const item of items) {
      if (item.eventKey !== ACCESS_GRANTED_EVENT_KEY || seen.has(item.id)) {
        continue;
      }
      seen.add(item.id);
      sawNewActivation = true;
    }
    seenAccessGrantIdsRef.current = seen;
    if (sawNewActivation && alreadyTracking && !isInitialLoad) {
      announceAccessGranted();
    }
  }, []);

  const refreshFeed = useCallback(async (options?: { reset?: boolean; silent?: boolean }) => {
    if (!isAuthenticated) {
      return;
    }

    if (!options?.silent) {
      setIsRefreshing(true);
      if (options?.reset) {
        setIsLoading(true);
      }
    }

    try {
      const response = await fetchNotifications({ page: 1, pageSize: PAGE_SIZE });
      noteAccessGrants(response.items, Boolean(options?.reset));
      setNotifications((current) => (options?.reset ? response.items : mergeFeedItems(current, response.items)));
      setUnreadCount(response.unreadCount);
      setTotalCount(response.totalCount);
      setPage(response.page);
      setError(null);
    } catch (refreshError) {
      if (!options?.silent) {
        setError(normalizeError(refreshError, 'Unable to load notifications.'));
      }
    } finally {
      if (!options?.silent) {
        setIsLoading(false);
        setIsRefreshing(false);
      }
    }
  }, [isAuthenticated, noteAccessGrants]);

  const loadMore = useCallback(async () => {
    if (!isAuthenticated || notifications.length >= totalCount || isRefreshing) {
      return;
    }

    setIsRefreshing(true);
    try {
      const nextPage = page + 1;
      const response = await fetchNotifications({ page: nextPage, pageSize: PAGE_SIZE });
      setNotifications((current) => mergeFeedItems(current, response.items));
      setUnreadCount(response.unreadCount);
      setTotalCount(response.totalCount);
      setPage(nextPage);
    } catch (loadMoreError) {
      setError(normalizeError(loadMoreError, 'Unable to load more notifications.'));
    } finally {
      setIsRefreshing(false);
    }
  }, [isAuthenticated, isRefreshing, notifications.length, page, totalCount]);

  const loadPreferences = useCallback(async () => {
    if (!isAuthenticated) {
      return;
    }

    setIsPreferencesLoading(true);
    try {
      const response = await fetchNotificationPreferences();
      setPreferences(response);
      setPreferencesError(null);
    } catch (loadError) {
      setPreferencesError(normalizeError(loadError, 'Unable to load notification preferences.'));
    } finally {
      setIsPreferencesLoading(false);
    }
  }, [isAuthenticated]);

  const syncPushRegistration = useCallback(async () => {
    if (!isAuthenticated || !pushSupported || !pushPublicKeyConfigured || getPushPermission() !== 'granted') {
      setPushEnabled(false);
      return;
    }

    const registration = await ensureNotificationWorkerRegistered();
    const subscription = await registration?.pushManager.getSubscription();
    if (!subscription) {
      setPushEnabled(false);
      writeStoredPushRegistration(null);
      return;
    }

    const payload = toPushPayload(subscription);
    if (!payload) {
      setPushEnabled(false);
      return;
    }

    const response = await createPushSubscription(payload);
    writeStoredPushRegistration({
      endpoint: payload.endpoint,
      subscriptionId: response.subscriptionId,
    });
    setPushEnabled(true);
  }, [isAuthenticated, pushPublicKeyConfigured, pushSupported]);

  const subscribeToPush = useCallback(async () => {
    if (!pushSupported) {
      throw new Error('Browser push is not supported in this browser.');
    }
    if (!pushPublicKeyConfigured) {
      throw new Error('Browser push is not configured for this environment yet.');
    }

    setIsUpdatingPush(true);
    try {
      const permission = await Notification.requestPermission();
      setPushPermission(permission);
      if (permission !== 'granted') {
        setPushEnabled(false);
        return;
      }

      const registration = await ensureNotificationWorkerRegistered();
      if (!registration) {
        throw new Error('Unable to register the browser notification worker.');
      }

      const existingSubscription = await registration.pushManager.getSubscription();
      const subscription = existingSubscription
        ?? await registration.pushManager.subscribe({
          userVisibleOnly: true,
          applicationServerKey: base64UrlToArrayBuffer(webPushPublicKey),
        });

      const payload = toPushPayload(subscription);
      if (!payload) {
        throw new Error('The browser returned an invalid push subscription.');
      }

      const response = await createPushSubscription(payload);
      writeStoredPushRegistration({
        endpoint: payload.endpoint,
        subscriptionId: response.subscriptionId,
      });
      setPushEnabled(true);
      setToastState({ message: 'Browser push has been enabled.', variant: 'success' });
    } catch (subscriptionError) {
      setToastState({
        message: normalizeError(subscriptionError, 'Unable to enable browser push.'),
        variant: 'error',
      });
      throw subscriptionError;
    } finally {
      setIsUpdatingPush(false);
    }
  }, [pushPublicKeyConfigured, pushSupported, webPushPublicKey]);

  const unsubscribeFromPush = useCallback(async () => {
    if (!pushSupported) {
      return;
    }

    setIsUpdatingPush(true);
    try {
      const registration = await ensureNotificationWorkerRegistered();
      const subscription = await registration?.pushManager.getSubscription();
      const storedRegistration = readStoredPushRegistration();

      if (storedRegistration?.subscriptionId) {
        await deletePushSubscription(storedRegistration.subscriptionId);
      }

      await subscription?.unsubscribe();
      writeStoredPushRegistration(null);
      setPushEnabled(false);
      setToastState({ message: 'Browser push has been disabled.', variant: 'info' });
    } catch (unsubscribeError) {
      setToastState({
        message: normalizeError(unsubscribeError, 'Unable to disable browser push.'),
        variant: 'error',
      });
      throw unsubscribeError;
    } finally {
      setIsUpdatingPush(false);
    }
  }, [pushSupported]);

  const markRead = useCallback(async (notificationId: string) => {
    await markNotificationRead(notificationId);
    setNotifications((current) => current.map((item) => (
      item.id === notificationId
        ? { ...item, isRead: true, readAt: item.readAt ?? new Date().toISOString() }
        : item
    )));
    setUnreadCount((current) => Math.max(0, current - 1));
  }, []);

  const markAllRead = useCallback(async () => {
    await markAllNotificationsRead();
    const now = new Date().toISOString();
    setNotifications((current) => current.map((item) => ({ ...item, isRead: true, readAt: item.readAt ?? now })));
    setUnreadCount(0);
  }, []);

  const handleRealtimeEnvelope = useCallback((envelope: NotificationRealtimeEnvelope) => {
    if (envelope.notification.eventKey === ACCESS_GRANTED_EVENT_KEY) {
      const seen = seenAccessGrantIdsRef.current ?? new Set<string>();
      if (!seen.has(envelope.notification.id)) {
        seen.add(envelope.notification.id);
        seenAccessGrantIdsRef.current = seen;
        announceAccessGranted();
      }
    }

    let isNewItem = false;
    setNotifications((current) => {
      isNewItem = !current.some((item) => item.id === envelope.notification.id);
      return mergeFeedItems(current, [envelope.notification]);
    });
    setUnreadCount(envelope.unreadCount);
    setTotalCount((current) => (isNewItem ? current + 1 : current));

    if (typeof document !== 'undefined' && document.visibilityState === 'visible' && isNewItem) {
      setToastState({
        message: envelope.notification.title,
        variant: severityToToastVariant(envelope.notification.severity),
      });
    }
  }, []);

  const updatePreferencesHandler = useCallback(async (payload: NotificationPreferencePatchRequest) => {
    setIsUpdatingPreferences(true);
    try {
      const response = await updateNotificationPreferences(payload);
      setPreferences(response);
      setPreferencesError(null);
      return response;
    } catch (updateError) {
      setPreferencesError(normalizeError(updateError, 'Unable to update notification preferences.'));
      throw updateError;
    } finally {
      setIsUpdatingPreferences(false);
    }
  }, []);

  useEffect(() => {
    if (loading) {
      return;
    }

    if (!isAuthenticated) {
      setNotifications([]);
      setUnreadCount(0);
      setTotalCount(0);
      setPage(1);
      setIsLoading(false);
      setError(null);
      setPreferences(null);
      setIsPreferencesLoading(false);
      setPreferencesError(null);
      setConnectionStatus('disconnected');
      setPushPermission(getPushPermission());
      setPushEnabled(false);
      writeStoredPushRegistration(null);
      // The next account starts lazy again (see ensureSettingsLoaded).
      settingsRequestedRef.current = false;
      setSettingsRequested(false);
      seenAccessGrantIdsRef.current = null;
      return;
    }

    void refreshFeed({ reset: true });
  }, [isAuthenticated, loading, refreshFeed]);

  useEffect(() => {
    if (loading || !isAuthenticated || !settingsRequested) {
      return;
    }

    void loadPreferences();
  }, [isAuthenticated, loadPreferences, loading, settingsRequested]);

  useEffect(() => {
    if (!isAuthenticated) {
      return;
    }

    if (typeof navigator !== 'undefined' && navigator.webdriver) {
      setConnectionStatus('disconnected');
      return;
    }

    let disposed = false;
    let retryTimer: ReturnType<typeof setTimeout> | null = null;
    let retryDelayMs = 1_000;
    const MAX_RETRY_DELAY_MS = 30_000;

    // withAutomaticReconnect only covers a drop AFTER a successful connection, and
    // its own backoff table is finite ([0, 2s, 5s, 10s]) — once exhausted (or if the
    // very first connection.start() fails, e.g. the app opens mid blue/green-deploy
    // swap), SignalR calls onclose and permanently stops trying. Without the retry
    // loop below, the client would silently stay on 30s polling for the rest of the
    // tab's life. clearRetry/scheduleRetry give onclose a way back in.
    const clearRetry = () => {
      if (retryTimer !== null) {
        clearTimeout(retryTimer);
        retryTimer = null;
      }
    };

    const scheduleRetry = () => {
      clearRetry();
      retryTimer = setTimeout(() => {
        retryDelayMs = Math.min(retryDelayMs * 2, MAX_RETRY_DELAY_MS);
        void connectHub();
      }, retryDelayMs);
    };

    // True while a connection exists that is up or is still coming up. The
    // focus and visibilitychange handlers (and the retry timer) used to
    // treat "not Connected" as "dead", so a tab regaining focus while the
    // first hub was still Connecting or Reconnecting opened a SECOND hub and
    // overwrote hubConnectionRef, leaking the first one.
    const hubIsLiveOrStarting = () => {
      const state = hubConnectionRef.current ? String(hubConnectionRef.current.state) : '';
      return state === 'Connected' || state === 'Connecting' || state === 'Reconnecting';
    };
    // Covers the window before hubConnectionRef is set (the dynamic import).
    let connectInFlight = false;

    // FE-022: lazy-load @microsoft/signalr so it stays out of the shared client
    // bundle on every authenticated page (this provider mounts app-wide via the
    // app shell). It is only needed once a notification hub connection is opened.
    const connectHub = async () => {
      if (disposed) return;
      if (connectInFlight || hubIsLiveOrStarting()) return;
      connectInFlight = true;
      clearRetry();

      try {
        const { HubConnectionBuilder, HttpTransportType, LogLevel } = await import('@microsoft/signalr');
        if (disposed) return;

        // `/api/backend` is a Next route handler that can proxy HTTP but not a
        // SignalR WebSocket upgrade — fall back to long polling on that topology.
        const transport = env.apiBaseUrl.startsWith('/')
          ? HttpTransportType.LongPolling
          : HttpTransportType.WebSockets;

        const connection = new HubConnectionBuilder()
          .withUrl(`${env.apiBaseUrl}/v1/notifications/hub`, {
            accessTokenFactory: async () => (await ensureFreshAccessToken()) ?? '',
            transport,
          })
          .configureLogging(LogLevel.None)
          .withAutomaticReconnect([0, 2_000, 5_000, 10_000])
          .build();

        hubConnectionRef.current = connection;
        setConnectionStatus('connecting');
        connection.on('notification', (envelope: NotificationRealtimeEnvelope) => {
          handleRealtimeEnvelope(envelope);
        });
        // Security spec §3.1: another sign-in (or an admin/self revoke) killed
        // THIS session. Broadcast a DOM event first so anything mounted right
        // now (e.g. the video player) can react immediately — pause, show a
        // "signed in elsewhere" overlay — before the hard navigation below
        // unmounts everything anyway.
        connection.on('session_revoked', (payload?: { reason?: string; message?: string }) => {
          window.dispatchEvent(new CustomEvent('oet:session-revoked', { detail: payload }));
          const reason: Parameters<typeof forceSignOutAndRedirect>[0] =
            payload?.reason === 'device_replaced'
              ? 'device_replaced'
              : payload?.reason === 'device_limit_replaced'
                ? 'device_limit_replaced'
                : payload?.reason === 'device_limit_reduced'
                  ? 'device_limit_reduced'
                  : payload?.reason === 'admin_device_revoke'
                    ? 'session_revoked'
                    : 'signed_out_elsewhere';
          forceSignOutAndRedirect(reason);
        });
        connection.onreconnecting(() => {
          setConnectionStatus('reconnecting');
        });
        connection.onreconnected(() => {
          retryDelayMs = 1_000;
          setConnectionStatus('connected');
          void refreshFeed({ silent: true });
        });
        connection.onclose(() => {
          if (disposed) return;
          // A newer connection already replaced this one: its own lifecycle
          // owns the status and the retry timer.
          if (hubConnectionRef.current !== connection) return;
          setConnectionStatus('disconnected');
          // SignalR has given up (auto-reconnect exhausted or was never established).
          // Keep trying in the background so a tab left open across a deploy — or any
          // other transient outage — recovers real-time delivery on its own instead of
          // requiring a manual page reload.
          scheduleRetry();
        });

        try {
          await connection.start();
          if (!disposed) {
            retryDelayMs = 1_000;
            setConnectionStatus('connected');
          }
        } catch {
          if (!disposed) {
            setConnectionStatus('disconnected');
            scheduleRetry();
          }
        }
      } finally {
        connectInFlight = false;
      }
    };

    // A user returning to a backgrounded/inactive tab is the single most likely
    // moment the connection has silently died (device sleep, network change) —
    // retry immediately instead of waiting out the backoff timer. A hub that is
    // up, still connecting or already reconnecting is left alone.
    const handleVisibilityOrFocus = () => {
      if (disposed) return;
      if (isDocumentHidden()) return;
      if (hubIsLiveOrStarting()) return;
      void connectHub();
    };

    void connectHub();
    window.addEventListener('focus', handleVisibilityOrFocus);
    document.addEventListener('visibilitychange', handleVisibilityOrFocus);

    return () => {
      disposed = true;
      clearRetry();
      window.removeEventListener('focus', handleVisibilityOrFocus);
      document.removeEventListener('visibilitychange', handleVisibilityOrFocus);
      const connection = hubConnectionRef.current;
      hubConnectionRef.current = null;
      void connection?.stop();
    };
  }, [handleRealtimeEnvelope, isAuthenticated, refreshFeed]);

  useEffect(() => {
    if (!isAuthenticated || connectionStatus === 'connected') {
      return;
    }

    // Fallback poll while the hub is down. A hidden tab cannot show anything,
    // so its ticks are skipped; the tab catches up the moment it is visible.
    const interval = window.setInterval(() => {
      if (isDocumentHidden()) {
        return;
      }
      void refreshFeed({ silent: true });
    }, POLL_INTERVAL_MS);
    const catchUpWhenVisible = () => {
      if (!isDocumentHidden()) {
        void refreshFeed({ silent: true });
      }
    };
    document.addEventListener('visibilitychange', catchUpWhenVisible);

    return () => {
      window.clearInterval(interval);
      document.removeEventListener('visibilitychange', catchUpWhenVisible);
    };
  }, [connectionStatus, isAuthenticated, refreshFeed]);

  useEffect(() => {
    setPushPermission(getPushPermission());
    void syncPushRegistration().catch(() => {
      setPushEnabled(false);
    });
  }, [syncPushRegistration]);

  const contextValue = useMemo<NotificationCenterContextValue>(() => ({
    notifications,
    unreadCount,
    totalCount,
    hasMore: notifications.length < totalCount,
    isLoading,
    isRefreshing,
    error,
    connectionStatus,
    preferences,
    isPreferencesLoading,
    preferencesError,
    isUpdatingPreferences,
    pushSupported,
    pushPublicKeyConfigured,
    pushPermission,
    pushEnabled,
    isUpdatingPush,
    refreshFeed,
    loadMore,
    markRead,
    markAllRead,
    updatePreferences: updatePreferencesHandler,
    subscribeToPush,
    unsubscribeFromPush,
    ensureSettingsLoaded,
  }), [
    connectionStatus,
    ensureSettingsLoaded,
    error,
    isLoading,
    isPreferencesLoading,
    isRefreshing,
    isUpdatingPreferences,
    isUpdatingPush,
    loadMore,
    markAllRead,
    markRead,
    notifications,
    preferences,
    preferencesError,
    pushEnabled,
    pushPermission,
    pushPublicKeyConfigured,
    pushSupported,
    refreshFeed,
    subscribeToPush,
    totalCount,
    unreadCount,
    updatePreferencesHandler,
    unsubscribeFromPush,
  ]);

  // State-only value: excludes actions, so consumers that only read state
  // (e.g. the bell badge) don't re-render when action refs are reconstructed.
  const stateValue = useMemo<NotificationStateValue>(() => ({
    notifications,
    unreadCount,
    totalCount,
    hasMore: notifications.length < totalCount,
    isLoading,
    isRefreshing,
    error,
    connectionStatus,
    preferences,
    isPreferencesLoading,
    preferencesError,
    isUpdatingPreferences,
    pushSupported,
    pushPublicKeyConfigured,
    pushPermission,
    pushEnabled,
    isUpdatingPush,
  }), [
    connectionStatus,
    error,
    isLoading,
    isPreferencesLoading,
    isRefreshing,
    isUpdatingPreferences,
    isUpdatingPush,
    notifications,
    preferences,
    preferencesError,
    pushEnabled,
    pushPermission,
    pushPublicKeyConfigured,
    pushSupported,
    totalCount,
    unreadCount,
  ]);

  // Actions-only value: all fields are useCallback-stable, so this memo
  // effectively never changes identity during a session — components that
  // only fire actions will never re-render.
  const actionsValue = useMemo<NotificationActionsValue>(() => ({
    refreshFeed,
    loadMore,
    markRead,
    markAllRead,
    updatePreferences: updatePreferencesHandler,
    subscribeToPush,
    unsubscribeFromPush,
    ensureSettingsLoaded,
  }), [
    refreshFeed,
    loadMore,
    markRead,
    markAllRead,
    updatePreferencesHandler,
    subscribeToPush,
    unsubscribeFromPush,
    ensureSettingsLoaded,
  ]);

  return (
    <NotificationCenterContext.Provider value={contextValue}>
      <NotificationStateContext.Provider value={stateValue}>
        <NotificationActionsContext.Provider value={actionsValue}>
          {children}
          {toastState ? (
            <Toast
              variant={toastState.variant}
              message={toastState.message}
              onClose={() => setToastState(null)}
            />
          ) : null}
        </NotificationActionsContext.Provider>
      </NotificationStateContext.Provider>
    </NotificationCenterContext.Provider>
  );
}

export function useNotificationCenter() {
  const context = useContext(NotificationCenterContext);
  if (!context) {
    throw new Error('useNotificationCenter must be used within NotificationCenterProvider');
  }

  return context;
}

/**
 * Subscribe to notification state only (no actions). Prefer this in components
 * that do not call any mutation — the bell badge, small state chips, etc.
 */
export function useNotificationState() {
  const context = useOptionalNotificationState();
  if (!context) {
    throw new Error('useNotificationState must be used within NotificationCenterProvider');
  }
  return context;
}

/** Null when AuthenticatedNotificationCenter skipped the workspace provider (guests / auth routes). */
export function useOptionalNotificationState() {
  return useContext(NotificationStateContext);
}

export function cloneNotificationPreferences(preferences: NotificationPreferencePayload | null) {
  return preferences ? clonePreferences(preferences) : null;
}
