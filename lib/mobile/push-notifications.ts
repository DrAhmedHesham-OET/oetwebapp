'use client';

import { Capacitor } from '@capacitor/core';

// ── Types ───────────────────────────────────────────────────────

export interface PushNotificationToken {
  value: string;
}

export interface PushNotificationData {
  id: string;
  title?: string;
  body?: string;
  data: Record<string, string>;
}

export interface PushNotificationHandlers {
  onRegistration?: (token: PushNotificationToken) => void;
  onRegistrationError?: (error: unknown) => void;
  onNotificationReceived?: (notification: PushNotificationData) => void;
  onNotificationActionPerformed?: (notification: PushNotificationData) => void;
  /**
   * Called before the OS permission dialog is shown for the first time. Resolve true to show it now, false to skip it.
   * Lets the app ask after sign-in rather than on the very first launch, when a learner has no reason to say yes yet.
   * Not called when permission was already granted or denied.
   */
  beforePermissionPrompt?: () => Promise<boolean>;
}

// ── Lazy Module Loading ─────────────────────────────────────────

type PushModule = typeof import('@capacitor/push-notifications');
let pushModulePromise: Promise<PushModule> | null = null;

function loadPushModule(): Promise<PushModule> {
  pushModulePromise ??= import('@capacitor/push-notifications');
  return pushModulePromise;
}

// 2026-09-02: google-services.json was removed from the Android build when the
// applicationId changed to com.oetwithdrhesham.app. Without it FirebaseApp is
// never initialized, so PushNotifications.register() throws right after the user
// grants notification permission -- a hard crash on every fresh install,
// confirmed via Play Console internal testing.
// 2026-11-03: the Firebase Android app for com.oetwithdrhesham.app exists and
// android/app/google-services.json is back. This file is served to every
// installed copy, so Android registers only on a build that shipped that file
// (versionCode >= ANDROID_PUSH_MIN_BUILD); older installs keep skipping it.
// Cut the Android release with exactly this versionCode (or raise the constant
// to match the code actually released). iOS registers with APNs directly and
// needs no Firebase file.
const ANDROID_PUSH_MIN_BUILD = 17;

async function nativePushRegistrationSupported(): Promise<boolean> {
  const platform = Capacitor.getPlatform();
  if (platform === 'ios') return true;
  if (platform !== 'android') return false;
  try {
    const { App } = await import('@capacitor/app');
    const info = await App.getInfo();
    return Number(info.build) >= ANDROID_PUSH_MIN_BUILD;
  } catch {
    return false;
  }
}

// ── Permission Check ────────────────────────────────────────────

export async function checkPushPermission(): Promise<'prompt' | 'prompt-with-rationale' | 'granted' | 'denied'> {
  if (!Capacitor.isNativePlatform()) {
    return 'denied';
  }

  try {
    const { PushNotifications } = await loadPushModule();
    const result = await PushNotifications.checkPermissions();
    return result.receive;
  } catch {
    return 'denied';
  }
}

export async function requestPushPermission(): Promise<'granted' | 'denied'> {
  if (!Capacitor.isNativePlatform()) {
    return 'denied';
  }

  try {
    const { PushNotifications } = await loadPushModule();
    const result = await PushNotifications.requestPermissions();
    return result.receive === 'granted' ? 'granted' : 'denied';
  } catch {
    return 'denied';
  }
}

// ── Registration ────────────────────────────────────────────────

export async function registerPushNotifications(
  handlers: PushNotificationHandlers = {},
): Promise<() => void> {
  if (!Capacitor.isNativePlatform()) {
    return () => undefined;
  }

  const cleanup: Array<() => Promise<void> | void> = [];

  try {
    const { PushNotifications } = await loadPushModule();

    let permission = await PushNotifications.checkPermissions();
    if (permission.receive === 'prompt' || permission.receive === 'prompt-with-rationale') {
      if (handlers.beforePermissionPrompt && !(await handlers.beforePermissionPrompt())) {
        return () => undefined;
      }
      permission = await PushNotifications.requestPermissions();
    }
    if (permission.receive !== 'granted') {
      return () => undefined;
    }

    if (!(await nativePushRegistrationSupported())) {
      return () => undefined;
    }

    const registrationListener = await PushNotifications.addListener('registration', (token) => {
      handlers.onRegistration?.({ value: token.value });
    });
    cleanup.push(() => registrationListener.remove());

    const registrationErrorListener = await PushNotifications.addListener('registrationError', (error) => {
      handlers.onRegistrationError?.(error);
    });
    cleanup.push(() => registrationErrorListener.remove());

    const receivedListener = await PushNotifications.addListener(
      'pushNotificationReceived',
      (notification) => {
        handlers.onNotificationReceived?.({
          id: notification.id,
          title: notification.title,
          body: notification.body,
          data: (notification.data as Record<string, string>) ?? {},
        });
      },
    );
    cleanup.push(() => receivedListener.remove());

    const actionListener = await PushNotifications.addListener(
      'pushNotificationActionPerformed',
      (action) => {
        const notification = action.notification;
        handlers.onNotificationActionPerformed?.({
          id: notification.id,
          title: notification.title,
          body: notification.body,
          data: (notification.data as Record<string, string>) ?? {},
        });
      },
    );
    cleanup.push(() => actionListener.remove());

    await PushNotifications.register();
  } catch {
    // Push notification setup is non-critical — fail silently.
  }

  return () => {
    cleanup.forEach((teardown) => {
      try {
        void teardown();
      } catch {
        // Ignore teardown failures.
      }
    });
  };
}

// ── Badge Management ────────────────────────────────────────────

export async function getDeliveredNotifications(): Promise<PushNotificationData[]> {
  if (!Capacitor.isNativePlatform()) {
    return [];
  }

  try {
    const { PushNotifications } = await loadPushModule();
    const result = await PushNotifications.getDeliveredNotifications();
    return result.notifications.map((n) => ({
      id: n.id,
      title: n.title,
      body: n.body,
      data: (n.data as Record<string, string>) ?? {},
    }));
  } catch {
    return [];
  }
}

export async function removeAllDeliveredNotifications(): Promise<void> {
  if (!Capacitor.isNativePlatform()) {
    return;
  }

  try {
    const { PushNotifications } = await loadPushModule();
    await PushNotifications.removeAllDeliveredNotifications();
  } catch {
    // Ignore cleanup failures.
  }
}
