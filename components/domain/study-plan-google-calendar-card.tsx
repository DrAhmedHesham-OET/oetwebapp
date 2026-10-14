'use client';

import { useCallback, useEffect, useState } from 'react';
import { CalendarCheck, Unlink } from 'lucide-react';
import { Button, Card } from '@/components/ui';
import { InlineAlert } from '@/components/ui/alert';
import {
  disconnectCompanionCalendar,
  fetchCompanionCalendarStatus,
  startCompanionCalendarConnect,
  type CompanionCalendarStatus,
} from '@/lib/api/companion';

/**
 * Connect a Google Calendar so the study plan avoids the learner's busy days (F-117, owner
 * decision G05). Busy times only: the card says so, and Google is only ever asked for free/busy
 * access, so event titles and details never reach the platform.
 */
export function StudyPlanGoogleCalendarCard() {
  // Read from the URL after mount: useSearchParams would need a Suspense boundary on a static page.
  const [result, setResult] = useState<string | null>(null);
  const [status, setStatus] = useState<CompanionCalendarStatus | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      setStatus(await fetchCompanionCalendarStatus());
    } catch {
      setStatus(null);
    }
  }, []);

  useEffect(() => {
    queueMicrotask(() => {
      setResult(new URLSearchParams(window.location.search).get('googleCalendar'));
      void load();
    });
  }, [load]);

  const connect = async () => {
    setBusy(true);
    setError(null);
    try {
      const { authorizationUrl } = await startCompanionCalendarConnect();
      window.location.assign(authorizationUrl);
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not start the Google Calendar connection.');
      setBusy(false);
    }
  };

  const disconnect = async () => {
    setBusy(true);
    setError(null);
    try {
      await disconnectCompanionCalendar();
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not disconnect Google Calendar.');
    } finally {
      setBusy(false);
    }
  };

  // Not configured on this environment: say nothing rather than offer a button that cannot work.
  if (status && !status.configured && !status.connected) return null;

  return (
    <Card padding="sm" className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="min-w-0">
          <div className="flex items-center gap-2 text-sm font-semibold text-navy">
            <CalendarCheck className="h-4 w-4" aria-hidden="true" />
            Google Calendar
          </div>
          <p className="mt-1 max-w-prose text-xs leading-relaxed text-muted">
            {status?.connected
              ? `Connected${status.connectedEmail ? ` as ${status.connectedEmail}` : ''}. Your plan avoids days your calendar shows as busy. We only read when you are busy, never event titles or details, and you can disconnect at any time.`
              : 'Let your study plan work around your real week. We only read when you are busy (never event titles or details) and you can disconnect at any time.'}
          </p>
        </div>
        {status?.connected ? (
          <Button variant="outline" size="sm" onClick={() => void disconnect()} loading={busy}>
            <Unlink className="h-4 w-4" aria-hidden="true" /> Disconnect
          </Button>
        ) : (
          <Button variant="primary" size="sm" onClick={() => void connect()} loading={busy}>
            Connect Google Calendar
          </Button>
        )}
      </div>

      {result === 'connected' && status?.connected && (
        <InlineAlert variant="success">Google Calendar connected. Your plan now avoids busy days.</InlineAlert>
      )}
      {result === 'error' && !status?.connected && (
        <InlineAlert variant="error">
          Google Calendar was not connected. You can try again; nothing was saved.
        </InlineAlert>
      )}
      {status?.connected && status.lastError && (
        <InlineAlert variant="warning">
          We could not read your calendar the last time ({status.lastError}). Your plan uses your declared
          availability until it works again.
        </InlineAlert>
      )}
      {error && <InlineAlert variant="error">{error}</InlineAlert>}
    </Card>
  );
}
