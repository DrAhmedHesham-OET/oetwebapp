'use client';

import { useEffect, useState } from 'react';
import { InlineAlert } from '@/components/ui/alert';

/**
 * Shows the existing warning alert while the device is offline. The browser fires online/offline itself; in the phone
 * apps lib/mobile/runtime.ts re-dispatches the same events from the native Network plugin, which is more reliable.
 * A short "back online" note follows a reconnect so the learner knows saving works again. Pages are never cached
 * (public/sw.js, incident 2026-09-27), so the text does not promise offline pages.
 */
export function OfflineBanner() {
  const [offline, setOffline] = useState(false);
  const [justReconnected, setJustReconnected] = useState(false);

  useEffect(() => {
    let reconnectTimer: number | undefined;
    let wasOffline = typeof navigator !== 'undefined' && navigator.onLine === false;
    setOffline(wasOffline);
    const goOffline = () => {
      window.clearTimeout(reconnectTimer);
      wasOffline = true;
      setJustReconnected(false);
      setOffline(true);
    };
    const goOnline = () => {
      // The native bridge also dispatches 'online' on every resume, so only a real offline -> online change shows the note.
      if (!wasOffline) return;
      wasOffline = false;
      setOffline(false);
      setJustReconnected(true);
      reconnectTimer = window.setTimeout(() => setJustReconnected(false), 4000);
    };
    window.addEventListener('offline', goOffline);
    window.addEventListener('online', goOnline);
    return () => {
      window.clearTimeout(reconnectTimer);
      window.removeEventListener('offline', goOffline);
      window.removeEventListener('online', goOnline);
    };
  }, []);

  if (offline) {
    return (
      <InlineAlert variant="warning" live="polite" className="mx-4 mb-3 lg:mx-6">
        You are offline. Some pages and saving may not work until your connection is back.
      </InlineAlert>
    );
  }
  if (justReconnected) {
    return (
      <InlineAlert variant="success" live="polite" className="mx-4 mb-3 lg:mx-6">
        You are back online.
      </InlineAlert>
    );
  }
  return null;
}
