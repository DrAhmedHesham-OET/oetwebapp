'use client';

import { Capacitor } from '@capacitor/core';

type BadgeModule = typeof import('@capawesome/capacitor-badge');
let badgeModulePromise: Promise<BadgeModule> | null = null;
let lastCount = -1;

/**
 * Mirrors the unread notification count onto the phone's app icon. Best effort: launchers without badge support,
 * an app build that predates the plugin, or a missing permission all leave the icon unchanged.
 */
export async function setAppBadgeCount(count: number): Promise<void> {
  if (!Capacitor.isNativePlatform()) return;
  const next = Math.max(0, Math.floor(count));
  if (next === lastCount) return;
  try {
    badgeModulePromise ??= import('@capawesome/capacitor-badge');
    const { Badge } = await badgeModulePromise;
    if (!(await Badge.isSupported()).isSupported) return;
    // Badge permission rides on notification permission, which the app asks for after sign-in; never prompt here.
    if ((await Badge.checkPermissions()).display !== 'granted') return;
    if (next === 0) await Badge.clear();
    else await Badge.set({ count: next });
    lastCount = next;
  } catch {
    // Plugin missing in an older app build, or unsupported launcher.
  }
}
