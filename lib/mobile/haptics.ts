'use client';

import { Capacitor } from '@capacitor/core';
import type { ImpactStyle as CapacitorImpactStyle, NotificationType as CapacitorNotificationType } from '@capacitor/haptics';

type NativeHapticsModule = typeof import('@capacitor/haptics');

export type HapticImpactStyle = 'LIGHT' | 'MEDIUM' | 'HEAVY';
export type HapticNotificationType = 'SUCCESS' | 'WARNING' | 'ERROR';

let hapticsModulePromise: Promise<NativeHapticsModule> | null = null;

function loadHapticsModule() {
  hapticsModulePromise ??= import('@capacitor/haptics');
  return hapticsModulePromise;
}

/** Device-local choice from Settings > Accessibility > Vibration. On unless the learner turned it off. */
const HAPTICS_PREF_KEY = 'oet.haptics';

export function isHapticsEnabled(): boolean {
  try {
    return window.localStorage.getItem(HAPTICS_PREF_KEY) !== 'off';
  } catch {
    return true;
  }
}

export function setHapticsEnabled(enabled: boolean) {
  try {
    window.localStorage.setItem(HAPTICS_PREF_KEY, enabled ? 'on' : 'off');
  } catch {
    // Storage unavailable: the default (on) applies.
  }
}

async function runHapticAction(action: (haptics: NativeHapticsModule['Haptics']) => Promise<void>) {
  if (!Capacitor.isNativePlatform() || !isHapticsEnabled()) {
    return;
  }

  try {
    const { Haptics } = await loadHapticsModule();
    await action(Haptics);
  } catch {
    // Native haptics are best-effort and should never block UI work.
  }
}

export function triggerImpactHaptic(style: HapticImpactStyle = 'MEDIUM') {
  return runHapticAction((haptics) => haptics.impact({ style: style as CapacitorImpactStyle }));
}

/** Outcome feedback (a pass, an unlocked achievement), distinct from a tap's impact. */
export function triggerNotificationHaptic(type: HapticNotificationType = 'SUCCESS') {
  return runHapticAction((haptics) => haptics.notification({ type: type as CapacitorNotificationType }));
}
