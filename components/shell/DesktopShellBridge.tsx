'use client';

import { useEffect, useRef } from 'react';
import { usePathname } from 'next/navigation';
import { useTheme } from 'next-themes';
import { useAuth } from '@/contexts/auth-context';
import { apiClient } from '@/lib/api';
import { analytics } from '@/lib/analytics';

type NudgeItem = { id: string; title: string; body: string };
type NudgeResponse = {
  enabled: boolean;
  pollMinutes: number;
  unreadCount?: number;
  unread?: NudgeItem[];
  streakReminder?: { key: string; title: string; body: string } | null;
};

const SEEN_KEY = 'oet.desktop.nudges.seen';

function readSeen(): string[] {
  try {
    const raw = window.localStorage.getItem(SEEN_KEY);
    const parsed = raw ? JSON.parse(raw) : [];
    return Array.isArray(parsed) ? parsed.filter((v) => typeof v === 'string') : [];
  } catch {
    return [];
  }
}

function writeSeen(keys: string[]) {
  try {
    window.localStorage.setItem(SEEN_KEY, JSON.stringify(keys.slice(-200)));
  } catch {
    /* storage full or blocked: worst case a reminder repeats */
  }
}

/**
 * Desktop app glue (shell 0.8.0+, plan 14 Dec 2026): tells the shell the current page (tray "Continue where I left
 * off") and theme (title bar), records one startup-time event, and turns the server's reminders into native
 * notifications while the window is in the background. No-op on older shells and outside the desktop app.
 */
export function DesktopShellBridge() {
  const shell = typeof window !== 'undefined' ? window.desktopBridge?.shell : undefined;
  const pathname = usePathname();
  const { resolvedTheme } = useTheme();
  const { isAuthenticated, role } = useAuth();
  const firstPollRef = useRef(true);

  useEffect(() => {
    if (shell && pathname) void shell.update({ route: pathname }).catch(() => undefined);
  }, [shell, pathname]);

  useEffect(() => {
    if (shell && (resolvedTheme === 'dark' || resolvedTheme === 'light')) {
      void shell.update({ theme: resolvedTheme }).catch(() => undefined);
    }
  }, [shell, resolvedTheme]);

  useEffect(() => {
    if (!shell) return;
    return shell.onStartup((startup) => analytics.track('desktop_startup', { ...startup }));
  }, [shell]);

  useEffect(() => {
    if (!shell || !isAuthenticated || role !== 'learner') return;
    let timer: ReturnType<typeof setTimeout> | undefined;
    let cancelled = false;

    const poll = async () => {
      let pollMinutes = 15;
      try {
        const res = await apiClient.get<NudgeResponse>('/v1/me/desktop/nudges');
        pollMinutes = res.pollMinutes || pollMinutes;
        if (res.enabled) {
          void shell.update({ unread: res.unreadCount ?? 0 }).catch(() => undefined);
          const seen = readSeen();
          const background = document.hidden || !document.hasFocus();
          const fresh = (res.unread ?? []).filter((n) => !seen.includes(`n:${n.id}`));
          // The first poll after launch only learns what is already unread (it is in the app's bell); later polls
          // announce what arrived since, and only while the learner is not looking at the app.
          if (!firstPollRef.current && background) {
            for (const n of fresh.slice(0, 3)) await shell.update({ notify: { title: n.title, body: n.body } });
          }
          if (firstPollRef.current || background) fresh.forEach((n) => seen.push(`n:${n.id}`));
          const streak = res.streakReminder;
          if (streak && background && !seen.includes(streak.key)) {
            await shell.update({ notify: { title: streak.title, body: streak.body } });
            seen.push(streak.key);
          }
          writeSeen(seen);
        } else {
          void shell.update({ unread: 0 }).catch(() => undefined);
        }
      } catch {
        /* offline or signed out: try again next round */
      } finally {
        firstPollRef.current = false;
        if (!cancelled) timer = setTimeout(poll, Math.max(5, pollMinutes) * 60_000);
      }
    };

    void poll();
    return () => {
      cancelled = true;
      if (timer) clearTimeout(timer);
    };
  }, [shell, isAuthenticated, role]);

  return null;
}
