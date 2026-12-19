'use client';

import Link from 'next/link';
import { useCallback, useEffect, useId, useState } from 'react';
import { Copy, KeyRound, Plus, RefreshCcw, ShieldOff, Video, XCircle } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Card, CardContent } from '@/components/admin/ui/card';
import { InlineAlert } from '@/components/ui/alert';
import { Checkbox, Input } from '@/components/ui/form-controls';
import { Modal } from '@/components/ui/modal';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  createRecordingClient,
  fetchRecordingClients,
  fetchRecordingConfig,
  fetchRecordingSessions,
  revokeRecordingClient,
  revokeRecordingSession,
  startRecordingSession,
  type RecordingClientSummary,
  type RecordingConfig,
  type RecordingSessionSummary,
} from '@/lib/api/recording-sessions';
import { useCurrentUser } from '@/lib/hooks/use-current-user';
import { readErrorMessage } from '@/lib/read-error-message';

const STATUS_BADGE: Record<string, { variant: 'warning' | 'success' | 'danger' | 'default'; label: string }> = {
  pending: { variant: 'warning', label: 'Recording · Waiting to claim' },
  live: { variant: 'success', label: 'Recording · Live' },
  revoked: { variant: 'danger', label: 'Recording · Revoked' },
  expired: { variant: 'default', label: 'Recording · Expired' },
  signed_out: { variant: 'default', label: 'Recording · Signed out' },
  client_ended: { variant: 'default', label: 'Recording · Ended by client' },
  account_sessions_revoked: { variant: 'danger', label: 'Recording · Ended by account reset' },
};

function isActiveStatus(status: string) {
  return status === 'pending' || status === 'live';
}

function formatDateTime(value: string | null | undefined, fallback = '-') {
  if (!value) return fallback;
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? fallback : date.toLocaleString();
}

function formatDuration(minutes: number) {
  if (minutes < 60) return `${minutes} min`;
  const h = Math.floor(minutes / 60);
  const m = minutes % 60;
  return m === 0 ? `${h} hr` : `${h} hr ${m} min`;
}

function formatRemaining(expiresAt: string, nowMs: number) {
  const diffSec = Math.max(0, Math.floor((Date.parse(expiresAt) - nowMs) / 1000));
  if (diffSec <= 0) return 'Expired';
  const h = Math.floor(diffSec / 3600);
  const m = Math.floor((diffSec % 3600) / 60);
  const s = diffSec % 60;
  if (h > 0) return `${h}h ${m}m left`;
  if (m > 0) return `${m}m ${s}s left`;
  return `${s}s left`;
}

function formatRole(role: string) {
  return role === 'expert' ? 'tutor' : role;
}

export function useCanManageRecordingSessions() {
  const { user } = useCurrentUser();
  return hasPermission(user?.adminPermissions, AdminPermission.RecordingSessions);
}

export function StartRecordingSessionModal({
  open,
  onClose,
  userId,
  userEmail,
  userName,
  userRole,
  onStarted,
}: {
  open: boolean;
  onClose: () => void;
  userId: string;
  userEmail: string;
  userName: string;
  userRole: string;
  onStarted: (session: RecordingSessionSummary) => void;
}) {
  const durationInputId = useId();
  const noteInputId = useId();
  const confirmId = useId();

  const [config, setConfig] = useState<RecordingConfig | null>(null);
  const [loadingConfig, setLoadingConfig] = useState(false);
  const [configError, setConfigError] = useState<string | null>(null);
  const [durationMinutes, setDurationMinutes] = useState(60);
  const [note, setNote] = useState('');
  const [confirmRealAccount, setConfirmRealAccount] = useState(false);
  const [submitting, setSubmitting] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);

  useEffect(() => {
    if (!open) return;
    let cancelled = false;
    setLoadingConfig(true);
    setConfigError(null);
    setSubmitError(null);
    setNote('');
    setConfirmRealAccount(false);

    fetchRecordingConfig(userId)
      .then((cfg) => {
        if (cancelled) return;
        setConfig(cfg);
        setDurationMinutes(cfg.defaultDurationMinutes);
      })
      .catch((error) => {
        if (cancelled) return;
        setConfig(null);
        setConfigError(readErrorMessage(error, 'Could not load recording session settings.'));
      })
      .finally(() => {
        if (!cancelled) setLoadingConfig(false);
      });

    return () => {
      cancelled = true;
    };
  }, [open, userId]);

  const isDemo = config?.targetIsDemoAccount === true;
  const presets = [15, 30, 60, 120, 240].filter(
    (minutes) => !config || (minutes >= config.minDurationMinutes && minutes <= config.maxDurationMinutes),
  );

  const durationValid =
    config !== null
    && Number.isInteger(durationMinutes)
    && durationMinutes >= config.minDurationMinutes
    && durationMinutes <= config.maxDurationMinutes;

  async function handleSubmit(event: React.FormEvent) {
    event.preventDefault();
    if (!config || !config.enabled || !durationValid) return;
    if (!isDemo && !confirmRealAccount) {
      setSubmitError('Confirm that you intend to start a recording session for this real account.');
      return;
    }

    setSubmitting(true);
    setSubmitError(null);
    try {
      const created = await startRecordingSession({
        userId,
        durationMinutes,
        note: note.trim() || null,
        confirmRealAccount: isDemo ? false : confirmRealAccount,
      });
      onStarted(created);
      onClose();
    } catch (error) {
      setSubmitError(readErrorMessage(error, 'Could not start recording session.'));
    } finally {
      setSubmitting(false);
    }
  }

  return (
    <Modal open={open} onClose={onClose} title="Start recording session" size="md">
      <form onSubmit={handleSubmit} className="space-y-4">
        <div className="rounded-lg border border-admin-border bg-admin-bg-subtle p-3 text-sm">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <p className="font-semibold text-admin-fg-strong">{userName}</p>
            <Badge variant="default">{formatRole(userRole)}</Badge>
          </div>
          <p className="mt-0.5 break-all text-xs text-admin-fg-muted">{userEmail}</p>
        </div>

        {loadingConfig ? (
          <p className="text-sm text-admin-fg-muted">Loading recording limits…</p>
        ) : configError ? (
          <InlineAlert variant="error" title="Could not load settings">
            {configError}
          </InlineAlert>
        ) : config ? (
          <>
            {!config.enabled ? (
              <InlineAlert variant="warning" title="Recording sessions are turned off">
                Enable recording sessions in Admin &gt; Settings &gt; All backend tunables before starting one.
              </InlineAlert>
            ) : null}

            {isDemo ? (
              <InlineAlert variant="info" title="Demo account">
                This account is on the admin demo allow-list. No session token will be shown in chat or logs; Muse claims it over HTTPS with its recording-client credential.
              </InlineAlert>
            ) : (
              <InlineAlert variant="warning" title="Not marked as a demo account">
                Starting a recording session gives the recorder temporary access to this real account&apos;s data and credit balance. Credits spent while filming are real and labeled Recording. Checkout, payments, password or email changes, account deletion, device management, and admin pages stay blocked.
              </InlineAlert>
            )}

            <div className="space-y-2">
              <label htmlFor={durationInputId} className="block text-sm font-medium text-admin-fg-strong">
                Duration (minutes)
              </label>
              <div className="flex flex-wrap gap-2">
                {presets.map((minutes) => (
                  <Button
                    key={minutes}
                    type="button"
                    size="sm"
                    variant={durationMinutes === minutes ? 'primary' : 'secondary'}
                    onClick={() => setDurationMinutes(minutes)}
                  >
                    {formatDuration(minutes)}
                  </Button>
                ))}
              </div>
              <Input
                id={durationInputId}
                type="number"
                min={config.minDurationMinutes}
                max={config.maxDurationMinutes}
                value={Number.isNaN(durationMinutes) ? '' : String(durationMinutes)}
                onChange={(event) => setDurationMinutes(Number.parseInt(event.target.value, 10))}
              />
              <p className="text-xs text-admin-fg-muted">
                Allowed range: {config.minDurationMinutes} to {config.maxDurationMinutes} minutes. The session expires automatically at the exact end time.
              </p>
            </div>

            <div className="space-y-1.5">
              <label htmlFor={noteInputId} className="block text-sm font-medium text-admin-fg-strong">
                Note (optional)
              </label>
              <Input
                id={noteInputId}
                type="text"
                maxLength={512}
                placeholder="For example: Reading desktop video guide"
                value={note}
                onChange={(event) => setNote(event.target.value)}
              />
            </div>

            {!isDemo ? (
              <div className="rounded-lg border border-[var(--admin-warning)]/40 bg-[var(--admin-warning-tint)] p-3">
                <Checkbox
                  id={confirmId}
                  checked={confirmRealAccount}
                  onChange={(event) => setConfirmRealAccount(event.target.checked)}
                  label="I confirm this is intentional and I am authorized to record this real account."
                />
              </div>
            ) : null}
          </>
        ) : null}

        {submitError ? (
          <InlineAlert variant="error" title="Could not start recording session">
            {submitError}
          </InlineAlert>
        ) : null}

        <div className="flex flex-wrap justify-end gap-2 pt-2">
          <Button type="button" variant="secondary" onClick={onClose} disabled={submitting}>
            Cancel
          </Button>
          <Button
            type="submit"
            variant="primary"
            loading={submitting}
            disabled={!config || !config.enabled || !durationValid || (!isDemo && !confirmRealAccount)}
            className="gap-2"
          >
            <Video className="h-4 w-4" aria-hidden="true" />
            Start recording session
          </Button>
        </div>
      </form>
    </Modal>
  );
}

export function RecordingSessionActiveBanner({
  sessions,
  onRevoke,
  revokingId,
}: {
  sessions: RecordingSessionSummary[];
  onRevoke: (id: string) => void;
  revokingId: string | null;
}) {
  const [nowMs, setNowMs] = useState(() => Date.now());
  const active = sessions.filter((s) => isActiveStatus(s.status));

  useEffect(() => {
    if (active.length === 0) return;
    const timer = window.setInterval(() => setNowMs(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [active.length]);

  if (active.length === 0) return null;

  return (
    <div className="space-y-2">
      {active.map((session) => (
        <div
          key={session.id}
          className="flex flex-col gap-3 rounded-xl border border-[var(--admin-warning)]/40 bg-[var(--admin-warning-tint)] p-3 text-sm sm:flex-row sm:items-center sm:justify-between"
        >
          <div className="min-w-0 space-y-1">
            <div className="flex flex-wrap items-center gap-2">
              <Badge variant={session.status === 'live' ? 'success' : 'warning'}>
                {session.status === 'live' ? 'Recording · Live' : 'Recording · Waiting to claim'}
              </Badge>
              {session.realAccountConfirmed ? (
                <Badge variant="danger">Real account confirmed</Badge>
              ) : null}
              <span className="font-mono text-xs text-admin-fg-muted">{session.id}</span>
            </div>
            <p className="text-xs text-admin-fg-strong">
              Started by {session.startedByAdminName} · {formatDuration(session.durationMinutes)} · Expires{' '}
              <span className="font-semibold tabular-nums">{formatDateTime(session.expiresAt)}</span> ({formatRemaining(session.expiresAt, nowMs)})
            </p>
          </div>
          <Button
            type="button"
            variant="destructive"
            size="sm"
            loading={revokingId === session.id}
            onClick={() => onRevoke(session.id)}
            className="shrink-0 gap-1.5"
          >
            <XCircle className="h-3.5 w-3.5" aria-hidden="true" />
            Revoke now
          </Button>
        </div>
      ))}
    </div>
  );
}

function RecordingSessionsTable({
  sessions,
  showAccount,
  canManage,
  onRevoke,
  revokingId,
  emptyMessage,
}: {
  sessions: RecordingSessionSummary[];
  showAccount: boolean;
  canManage: boolean;
  onRevoke: (id: string) => void;
  revokingId: string | null;
  emptyMessage: string;
}) {
  if (sessions.length === 0) {
    return <p className="text-sm text-admin-fg-muted">{emptyMessage}</p>;
  }

  return (
    <div
      role="region"
      aria-label="Recording sessions"
      tabIndex={0}
      className="overflow-x-auto rounded-lg border border-admin-border focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]"
    >
      <table className="w-full min-w-[48rem] text-left text-xs">
        <thead className="bg-admin-bg-subtle text-2xs uppercase tracking-wide text-admin-fg-muted">
          <tr>
            <th scope="col" className="px-3 py-2 font-medium">Label &amp; Status</th>
            {showAccount ? <th scope="col" className="px-3 py-2 font-medium">Account</th> : null}
            <th scope="col" className="px-3 py-2 font-medium">Started by</th>
            <th scope="col" className="px-3 py-2 font-medium">Started</th>
            <th scope="col" className="px-3 py-2 font-medium">Duration &amp; Expiry</th>
            <th scope="col" className="px-3 py-2 font-medium">Ended</th>
            <th scope="col" className="px-3 py-2 text-right font-medium">Credits spent</th>
            {canManage ? <th scope="col" className="px-3 py-2 text-right font-medium">Action</th> : null}
          </tr>
        </thead>
        <tbody className="divide-y divide-admin-border">
          {sessions.map((session) => {
            const badge = STATUS_BADGE[session.status] ?? { variant: 'default' as const, label: `Recording · ${session.status}` };
            const active = isActiveStatus(session.status);
            return (
              <tr key={session.id}>
                <td className="px-3 py-2.5 align-top">
                  <div className="flex flex-wrap items-center gap-1.5">
                    <Badge variant={badge.variant}>{badge.label}</Badge>
                    {session.realAccountConfirmed ? (
                      <Badge variant="danger">Real account</Badge>
                    ) : null}
                  </div>
                  <p className="mt-1 font-mono text-2xs text-admin-fg-muted" title="Session ID (non-secret)">
                    {session.id}
                  </p>
                  {session.note ? <p className="mt-0.5 text-2xs text-admin-fg-muted">{session.note}</p> : null}
                </td>
                {showAccount ? (
                  <td className="px-3 py-2.5 align-top">
                    <Link
                      href={`/admin/users/${encodeURIComponent(session.targetUserId)}`}
                      className="font-medium text-[var(--admin-primary)] hover:underline"
                    >
                      {session.targetDisplayName}
                    </Link>
                    <p className="break-all text-2xs text-admin-fg-muted">{session.targetEmail}</p>
                    <p className="text-2xs text-admin-fg-muted">{formatRole(session.targetRole)}</p>
                  </td>
                ) : null}
                <td className="px-3 py-2.5 align-top text-admin-fg-strong">
                  <p>{session.startedByAdminName}</p>
                  {session.claimedByClientName ? (
                    <p className="text-2xs text-admin-fg-muted">Client: {session.claimedByClientName}</p>
                  ) : null}
                </td>
                <td className="whitespace-nowrap px-3 py-2.5 align-top tabular-nums text-admin-fg-muted">
                  {formatDateTime(session.startedAt)}
                </td>
                <td className="whitespace-nowrap px-3 py-2.5 align-top tabular-nums">
                  <p className="font-medium text-admin-fg-strong">{formatDuration(session.durationMinutes)}</p>
                  <p className="text-2xs text-admin-fg-muted">Expires {formatDateTime(session.expiresAt)}</p>
                </td>
                <td className="whitespace-nowrap px-3 py-2.5 align-top tabular-nums text-admin-fg-muted">
                  <p>{formatDateTime(session.endedAt, active ? 'Still open' : '-')}</p>
                  {session.revokedByAdminName ? (
                    <p className="text-2xs text-admin-fg-muted">By {session.revokedByAdminName}</p>
                  ) : null}
                </td>
                <td className="whitespace-nowrap px-3 py-2.5 text-right align-top tabular-nums">
                  <span className="font-medium text-admin-fg-strong">{session.creditsSpent}</span>
                  {session.creditTransactionsCount > 0 ? (
                    <span className="block text-2xs text-admin-fg-muted">
                      {session.creditTransactionsCount} {session.creditTransactionsCount === 1 ? 'debit' : 'debits'}
                    </span>
                  ) : null}
                </td>
                {canManage ? (
                  <td className="whitespace-nowrap px-3 py-2.5 text-right align-top">
                    {active ? (
                      <Button
                        type="button"
                        variant="destructive"
                        size="sm"
                        loading={revokingId === session.id}
                        onClick={() => onRevoke(session.id)}
                      >
                        Revoke
                      </Button>
                    ) : (
                      <span className="text-2xs text-admin-fg-muted">Closed</span>
                    )}
                  </td>
                ) : null}
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

export function UserRecordingSessionsPanel({
  sessions,
  loading,
  error,
  canManage,
  revokingId,
  onRetry,
  onStartClick,
  onRevoke,
}: {
  sessions: RecordingSessionSummary[];
  loading: boolean;
  error: string | null;
  canManage: boolean;
  revokingId: string | null;
  onRetry: () => void;
  onStartClick: () => void;
  onRevoke: (id: string) => void;
}) {
  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <p className="text-xs text-admin-fg-muted">
          Recording sessions never use an approved device slot, never email a verification code, and never sign out other sessions. Every session is labeled Recording in admin logs and credit activity.
        </p>
        <div className="flex flex-wrap gap-2">
          <Button type="button" variant="outline" size="sm" onClick={onRetry} className="gap-1.5">
            <RefreshCcw className="h-3.5 w-3.5" aria-hidden="true" />
            Refresh
          </Button>
          {canManage ? (
            <Button type="button" variant="primary" size="sm" onClick={onStartClick} className="gap-1.5">
              <Video className="h-3.5 w-3.5" aria-hidden="true" />
              Start recording session
            </Button>
          ) : null}
        </div>
      </div>

      {loading ? (
        <p className="text-sm text-admin-fg-muted">Loading recording sessions…</p>
      ) : error ? (
        <InlineAlert
          variant="error"
          title="Could not load recording sessions"
          action={<Button type="button" size="sm" variant="outline" onClick={onRetry}>Retry</Button>}
        >
          {error}
        </InlineAlert>
      ) : (
        <RecordingSessionsTable
          sessions={sessions}
          showAccount={false}
          canManage={canManage}
          onRevoke={onRevoke}
          revokingId={revokingId}
          emptyMessage="No recording sessions have been started for this account yet."
        />
      )}
    </div>
  );
}

export function GlobalRecordingSessionsPanel() {
  const canManage = useCanManageRecordingSessions();
  const clientNameId = useId();
  const clientExpiryId = useId();

  const [sessions, setSessions] = useState<RecordingSessionSummary[]>([]);
  const [clients, setClients] = useState<RecordingClientSummary[]>([]);
  const [statusFilter, setStatusFilter] = useState<'all' | 'active' | 'ended'>('all');
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [revokingId, setRevokingId] = useState<string | null>(null);
  const [revokingClientId, setRevokingClientId] = useState<string | null>(null);
  const [notice, setNotice] = useState<{ variant: 'success' | 'error'; text: string } | null>(null);

  const [createOpen, setCreateOpen] = useState(false);
  const [newClientName, setNewClientName] = useState('');
  const [newClientExpiry, setNewClientExpiry] = useState('');
  const [creatingClient, setCreatingClient] = useState(false);
  const [createError, setCreateError] = useState<string | null>(null);
  const [revealedCredential, setRevealedCredential] = useState<{ name: string; prefix: string; secret: string } | null>(null);
  const [copied, setCopied] = useState(false);

  const loadAll = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [sessionRows, clientRows] = await Promise.all([
        fetchRecordingSessions({
          status: statusFilter === 'all' ? undefined : statusFilter,
          limit: 100,
        }),
        fetchRecordingClients(),
      ]);
      setSessions(sessionRows);
      setClients(clientRows);
    } catch (err) {
      setError(readErrorMessage(err, 'Unable to load recording sessions and credentials.'));
    } finally {
      setLoading(false);
    }
  }, [statusFilter]);

  useEffect(() => {
    if (!canManage) return;
    void loadAll();
  }, [canManage, loadAll]);

  async function handleRevokeSession(id: string) {
    setRevokingId(id);
    setNotice(null);
    try {
      await revokeRecordingSession(id);
      setNotice({ variant: 'success', text: 'Recording session revoked. The recorder’s next request will fail.' });
      await loadAll();
    } catch (err) {
      setNotice({ variant: 'error', text: readErrorMessage(err, 'Unable to revoke recording session.') });
    } finally {
      setRevokingId(null);
    }
  }

  async function handleCreateClient(event: React.FormEvent) {
    event.preventDefault();
    const trimmed = newClientName.trim();
    if (trimmed.length < 2) {
      setCreateError('Enter a name of at least 2 characters.');
      return;
    }

    setCreatingClient(true);
    setCreateError(null);
    try {
      const result = await createRecordingClient({
        name: trimmed,
        expiresAt: newClientExpiry ? new Date(newClientExpiry).toISOString() : null,
      });
      setCreateOpen(false);
      setNewClientName('');
      setNewClientExpiry('');
      setCopied(false);
      setRevealedCredential({
        name: result.client.name,
        prefix: result.client.prefix,
        secret: result.rawCredential,
      });
      await loadAll();
    } catch (err) {
      setCreateError(readErrorMessage(err, 'Unable to create recording client credential.'));
    } finally {
      setCreatingClient(false);
    }
  }

  async function handleRevokeClient(id: string) {
    setRevokingClientId(id);
    setNotice(null);
    try {
      await revokeRecordingClient(id);
      setNotice({ variant: 'success', text: 'Recording client credential revoked.' });
      await loadAll();
    } catch (err) {
      setNotice({ variant: 'error', text: readErrorMessage(err, 'Unable to revoke credential.') });
    } finally {
      setRevokingClientId(null);
    }
  }

  async function handleCopyCredential() {
    if (!revealedCredential) return;
    try {
      await navigator.clipboard.writeText(revealedCredential.secret);
      setCopied(true);
    } catch {
      setCopied(false);
    }
  }

  if (!canManage) {
    return (
      <Card>
        <CardContent className="pt-5">
          <InlineAlert variant="warning" title="Permission required">
            Managing recording sessions and recording-client credentials requires the Recording Sessions permission (or System Admin).
          </InlineAlert>
        </CardContent>
      </Card>
    );
  }

  return (
    <div className="space-y-5">
      {notice ? (
        <InlineAlert variant={notice.variant === 'success' ? 'success' : 'error'}>
          {notice.text}
        </InlineAlert>
      ) : null}

      <Card>
        <CardContent className="space-y-4 pt-5">
          <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <div>
              <h2 className="text-base font-semibold text-admin-fg-strong">Recording sessions</h2>
              <p className="text-xs text-admin-fg-muted">
                Every admin-started recording session across all accounts. To start a new session, open any account in{' '}
                <Link href="/admin/users" className="font-medium text-[var(--admin-primary)] underline">
                  Users
                </Link>{' '}
                and click Start recording session.
              </p>
            </div>
            <div className="flex flex-wrap items-center gap-2">
              {(['all', 'active', 'ended'] as const).map((option) => (
                <Button
                  key={option}
                  type="button"
                  size="sm"
                  variant={statusFilter === option ? 'primary' : 'secondary'}
                  onClick={() => setStatusFilter(option)}
                >
                  {option === 'all' ? 'All' : option === 'active' ? 'Live & pending' : 'Ended'}
                </Button>
              ))}
              <Button type="button" size="sm" variant="outline" onClick={() => void loadAll()} className="gap-1.5">
                <RefreshCcw className="h-3.5 w-3.5" aria-hidden="true" />
                Refresh
              </Button>
            </div>
          </div>

          {loading ? (
            <p className="text-sm text-admin-fg-muted">Loading recording sessions…</p>
          ) : error ? (
            <InlineAlert
              variant="error"
              title="Could not load recording sessions"
              action={<Button type="button" size="sm" variant="outline" onClick={() => void loadAll()}>Retry</Button>}
            >
              {error}
            </InlineAlert>
          ) : (
            <RecordingSessionsTable
              sessions={sessions}
              showAccount={true}
              canManage={true}
              onRevoke={handleRevokeSession}
              revokingId={revokingId}
              emptyMessage={
                statusFilter === 'active'
                  ? 'No active or pending recording sessions right now.'
                  : 'No recording sessions recorded yet.'
              }
            />
          )}
        </CardContent>
      </Card>

      <Card>
        <CardContent className="space-y-4 pt-5">
          <div className="flex flex-col gap-3 sm:flex-row sm:items-center sm:justify-between">
            <div>
              <h2 className="text-base font-semibold text-admin-fg-strong">Recording-client credentials</h2>
              <p className="text-xs text-admin-fg-muted">
                Create a credential once and store it in Muse&apos;s vault. Only its SHA-256 hash is saved; the raw secret is shown once and never logged.
              </p>
            </div>
            <Button type="button" variant="primary" size="sm" onClick={() => { setCreateError(null); setCreateOpen(true); }} className="shrink-0 gap-1.5">
              <Plus className="h-4 w-4" aria-hidden="true" />
              Create credential
            </Button>
          </div>

          {loading ? (
            <p className="text-sm text-admin-fg-muted">Loading credentials…</p>
          ) : clients.length === 0 ? (
            <p className="text-sm text-admin-fg-muted">No recording-client credentials yet. Create one before Muse claims its first session.</p>
          ) : (
            <div className="space-y-2">
              {clients.map((client) => (
                <div
                  key={client.id}
                  className="flex flex-col gap-3 rounded-lg border border-admin-border bg-admin-bg-subtle p-3 text-sm sm:flex-row sm:items-center sm:justify-between"
                >
                  <div className="min-w-0 space-y-0.5">
                    <div className="flex flex-wrap items-center gap-2">
                      <KeyRound className="h-4 w-4 text-admin-fg-muted" aria-hidden="true" />
                      <span className="font-medium text-admin-fg-strong">{client.name}</span>
                      <Badge variant={client.isActive ? 'success' : 'danger'}>
                        {client.isActive ? 'Active' : client.revokedAt ? 'Revoked' : 'Expired'}
                      </Badge>
                    </div>
                    <p className="font-mono text-xs text-admin-fg-muted">{client.prefix}_••••••••</p>
                    <p className="text-xs text-admin-fg-muted">
                      Created by {client.createdByAdminName} on {formatDateTime(client.createdAt)} · Last used {formatDateTime(client.lastUsedAt, 'never')}
                      {client.expiresAt ? ` · Expires ${formatDateTime(client.expiresAt)}` : ''}
                    </p>
                  </div>
                  {client.isActive ? (
                    <Button
                      type="button"
                      variant="outline"
                      size="sm"
                      loading={revokingClientId === client.id}
                      onClick={() => handleRevokeClient(client.id)}
                      className="shrink-0 gap-1.5"
                    >
                      <ShieldOff className="h-3.5 w-3.5" aria-hidden="true" />
                      Revoke
                    </Button>
                  ) : null}
                </div>
              ))}
            </div>
          )}

          <div className="rounded-lg border border-admin-border bg-admin-bg-subtle p-3 text-xs text-admin-fg-muted">
            <p className="font-semibold text-admin-fg-strong">Machine-to-machine claim flow (HTTPS)</p>
            <p className="mt-1">
              1. Optional discovery: <code className="rounded bg-admin-bg-surface px-1 py-0.5 font-mono">GET /api/backend/v1/recording-sessions/pending</code> with header{' '}
              <code className="rounded bg-admin-bg-surface px-1 py-0.5 font-mono">Authorization: Bearer &lt;credential&gt;</code>.
            </p>
            <p className="mt-1">
              2. Claim inside the recorder&apos;s browser context:{' '}
              <code className="rounded bg-admin-bg-surface px-1 py-0.5 font-mono">POST /api/backend/v1/recording-sessions/claim</code> with the same Bearer header and JSON body{' '}
              <code className="rounded bg-admin-bg-surface px-1 py-0.5 font-mono">{'{"sessionId":"<uuid>"}'}</code>. Cookies are set directly on the app origin; then open <code className="rounded bg-admin-bg-surface px-1 py-0.5 font-mono">/dashboard</code>.
            </p>
          </div>
        </CardContent>
      </Card>

      <Modal open={createOpen} onClose={() => setCreateOpen(false)} title="Create recording-client credential" size="sm">
        <form onSubmit={handleCreateClient} className="space-y-4">
          <div className="space-y-1.5">
            <label htmlFor={clientNameId} className="block text-sm font-medium text-admin-fg-strong">
              Name
            </label>
            <Input
              id={clientNameId}
              type="text"
              maxLength={128}
              placeholder="For example: Muse Screen Recorder"
              value={newClientName}
              onChange={(event) => setNewClientName(event.target.value)}
            />
          </div>
          <div className="space-y-1.5">
            <label htmlFor={clientExpiryId} className="block text-sm font-medium text-admin-fg-strong">
              Expiry date (optional)
            </label>
            <Input
              id={clientExpiryId}
              type="datetime-local"
              value={newClientExpiry}
              onChange={(event) => setNewClientExpiry(event.target.value)}
            />
          </div>
          {createError ? <InlineAlert variant="error">{createError}</InlineAlert> : null}
          <div className="flex justify-end gap-2">
            <Button type="button" variant="secondary" onClick={() => setCreateOpen(false)}>
              Cancel
            </Button>
            <Button type="submit" variant="primary" loading={creatingClient}>
              Create credential
            </Button>
          </div>
        </form>
      </Modal>

      <Modal
        open={revealedCredential !== null}
        onClose={() => { setRevealedCredential(null); setCopied(false); }}
        title="Save this credential now"
        size="md"
      >
        {revealedCredential ? (
          <div className="space-y-4">
            <InlineAlert variant="warning" title="Shown once">
              Copy this credential into Muse&apos;s secure vault now. It is stored only as a SHA-256 hash and cannot be viewed again after closing this dialog.
            </InlineAlert>
            <div className="space-y-1.5">
              <p className="text-xs font-medium text-admin-fg-strong">{revealedCredential.name}</p>
              <div className="flex items-center gap-2">
                <input
                  type="text"
                  readOnly
                  aria-label="Generated recording-client credential"
                  value={revealedCredential.secret}
                  className="w-full rounded-lg border border-admin-border bg-admin-bg-subtle px-3 py-2 font-mono text-xs text-admin-fg-strong focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-[var(--admin-primary)]"
                />
                <Button type="button" variant="secondary" size="sm" onClick={() => void handleCopyCredential()} className="shrink-0 gap-1.5">
                  <Copy className="h-3.5 w-3.5" aria-hidden="true" />
                  {copied ? 'Copied' : 'Copy'}
                </Button>
              </div>
            </div>
            <div className="flex justify-end">
              <Button type="button" variant="primary" onClick={() => { setRevealedCredential(null); setCopied(false); }}>
                I saved it
              </Button>
            </div>
          </div>
        ) : null}
      </Modal>
    </div>
  );
}
