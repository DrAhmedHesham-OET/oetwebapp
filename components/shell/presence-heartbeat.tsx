'use client';

import { useEffect } from 'react';
import { useAuth } from '@/contexts/auth-context';
import { apiRequest } from '@/lib/api/client';

const SESSION_KEY = 'oet.presence-session';
const PRACTICE_PATH = /\/(player|exam|attempt|session|paper)\b|^\/(mocks|listening\/player|reading\/player|writing\/player|speaking\/session)/;

function tabSessionId(): string {
  try {
    const existing = window.sessionStorage.getItem(SESSION_KEY);
    if (existing) return existing;
    const created = crypto.randomUUID();
    window.sessionStorage.setItem(SESSION_KEY, created);
    return created;
  } catch {
    return 'tab';
  }
}

/**
 * Online Now for Admin (owner brief 6 Nov 2026): a signed-in learner's tab reports in while it is visible, on open and on return.
 * It stops by itself when the tab is hidden or closed, so the count relies on the server's expiry and never on a close event.
 */
export function PresenceHeartbeat() {
  const { isAuthenticated, role } = useAuth();

  useEffect(() => {
    if (!isAuthenticated || role !== 'learner') return;

    let timer: ReturnType<typeof setTimeout> | null = null;
    let stopped = false;
    let everyMs = 50_000;
    let interacted = true;
    const noteInteraction = () => {
      interacted = true;
    };

    const send = async () => {
      if (stopped || document.visibilityState !== 'visible') return;
      const body = {
        sessionId: tabSessionId(),
        interacted,
        practising: PRACTICE_PATH.test(window.location.pathname),
      };
      interacted = false;
      try {
        const result = await apiRequest<{ enabled: boolean; nextSeconds: number }>(
          '/v1/me/presence',
          { method: 'POST', body: JSON.stringify(body) },
          { maxRetries: 0 },
        );
        if (result?.nextSeconds > 0) everyMs = result.nextSeconds * 1000;
      } catch {
        // A missed signal only means this tab drops out of the count until the next one.
      }
    };

    const schedule = () => {
      if (timer) clearTimeout(timer);
      timer = setTimeout(async () => {
        await send();
        if (!stopped) schedule();
      }, everyMs);
    };

    const onVisibility = () => {
      if (document.visibilityState === 'visible') {
        void send();
        schedule();
      } else if (timer) {
        clearTimeout(timer);
        timer = null;
      }
    };

    void send();
    schedule();
    document.addEventListener('visibilitychange', onVisibility);
    window.addEventListener('pointerdown', noteInteraction, { passive: true });
    window.addEventListener('keydown', noteInteraction);
    return () => {
      stopped = true;
      if (timer) clearTimeout(timer);
      document.removeEventListener('visibilitychange', onVisibility);
      window.removeEventListener('pointerdown', noteInteraction);
      window.removeEventListener('keydown', noteInteraction);
    };
  }, [isAuthenticated, role]);

  return null;
}
