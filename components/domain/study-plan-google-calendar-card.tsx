'use client';

import { useCallback, useEffect, useState } from 'react';
import { CalendarCheck, RefreshCw, Unlink } from 'lucide-react';
import { Button, Card } from '@/components/ui';
import { InlineAlert } from '@/components/ui/alert';
import {
  disconnectCompanionCalendar,
  fetchCompanionCalendarStatus,
  startCompanionCalendarConnect,
  syncCompanionCalendar,
  type CompanionCalendarStatus,
  type CompanionCalendarSyncResult,
} from '@/lib/api/companion';

/**
 * Connect a Google Calendar so the study plan works around the learner's week (F-117).
 *
 * Owner decision G05, 14 Oct 2026 — full two-way sync, superseding the earlier busy-times-only
 * boundary. The card says plainly what that means: sessions are written to their calendar, and
 * anything they delete or move is respected rather than re-created. One click connects; nothing is
 * written until they press Sync.
 */
export function StudyPlanGoogleCalendarCard() {
  // Read from the URL after mount: useSearchParams would need a Suspense boundary on a static page.
  const [result, setResult] = useState<string | null>(null);
  const [status, setStatus] = useState<CompanionCalendarStatus | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [syncResult, setSyncResult] = useState<CompanionCalendarSyncResult | null>(null);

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
    setSyncResult(null);
    try {
      await disconnectCompanionCalendar();
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not disconnect Google Calendar.');
    } finally {
      setBusy(false);
    }
  };

  const sync = async () => {
    setBusy(true);
    setError(null);
    try {
      setSyncResult(await syncCompanionCalendar());
      await load();
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not sync your plan to Google Calendar.');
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
              ? `Connected${status.connectedEmail ? ` as ${status.connectedEmail}` : ''}. Your plan avoids your busy days and can write your study sessions into your calendar. Anything you move or delete there stays that way — we never re-create it. Disconnect at any time.`
              : 'Connect Google Calendar and your study sessions can be written straight into it, while the plan avoids the days you are already busy. One click to connect; nothing is written until you press Sync.'}
          </p>
        </div>
        <div className="flex flex-wrap items-center gap-2">
          {status?.connected && status.syncEnabled ? (
            <Button variant="primary" size="sm" onClick={() => void sync()} loading={busy}>
              <RefreshCw className="h-4 w-4" aria-hidden="true" /> Sync my plan
            </Button>
          ) : null}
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
      </div>

      {status?.connected && status.needsReconsent && (
        <InlineAlert variant="info" title="One more step to enable sync">
          This calendar was connected before study sessions could be written to it, so it only allows
          busy-time access. Reconnect once to allow your plan to appear in it — your busy-time
          settings stay as they are.
          <div className="mt-2">
            <Button variant="secondary" size="sm" onClick={() => void connect()} loading={busy}>
              Reconnect to enable sync
            </Button>
          </div>
        </InlineAlert>
      )}

      {syncResult && <InlineAlert variant="success">{syncResult.note}</InlineAlert>}

      {result === 'connected' && status?.connected && (
        <InlineAlert variant="success">
          Google Calendar connected. Your plan avoids your busy days, and you can now sync your sessions into it.
        </InlineAlert>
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
