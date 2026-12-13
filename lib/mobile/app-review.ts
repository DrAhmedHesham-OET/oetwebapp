'use client';

import { Capacitor } from '@capacitor/core';

/**
 * Native "rate this app" prompt (Play / App Store in-app review) after a positive moment. The stores decide whether the
 * dialog actually appears and cap how often; on top of that we only ask after a few celebrations and at most once per
 * 90 days on this device, so a learner is never nagged.
 */
const STORE_KEY = 'oet.appReview';
const MIN_POSITIVE_MOMENTS = 3;
const MIN_DAYS_BETWEEN_ASKS = 90;

interface ReviewState {
  moments: number;
  lastAskedAt: number;
}

function read(): ReviewState {
  try {
    const parsed = JSON.parse(window.localStorage.getItem(STORE_KEY) ?? 'null') as Partial<ReviewState> | null;
    return { moments: Number(parsed?.moments) || 0, lastAskedAt: Number(parsed?.lastAskedAt) || 0 };
  } catch {
    return { moments: 0, lastAskedAt: 0 };
  }
}

function write(state: ReviewState) {
  try {
    window.localStorage.setItem(STORE_KEY, JSON.stringify(state));
  } catch {
    // Storage unavailable: no prompt is fine.
  }
}

export async function recordPositiveMomentForReview(): Promise<void> {
  if (!Capacitor.isNativePlatform()) return;
  const state = read();
  state.moments += 1;
  const dueByCount = state.moments >= MIN_POSITIVE_MOMENTS;
  const dueByTime = Date.now() - state.lastAskedAt > MIN_DAYS_BETWEEN_ASKS * 24 * 60 * 60 * 1000;
  if (!dueByCount || !dueByTime) {
    write(state);
    return;
  }
  write({ moments: 0, lastAskedAt: Date.now() });
  try {
    const { InAppReview } = await import('@capacitor-community/in-app-review');
    // Let the celebration finish first.
    window.setTimeout(() => { void InAppReview.requestReview().catch(() => undefined); }, 1500);
  } catch {
    // Plugin missing in an older app build.
  }
}
