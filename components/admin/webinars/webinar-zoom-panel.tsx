'use client';

import { useState } from 'react';
import { RefreshCw, Video } from 'lucide-react';
import { BillingConfirmDialog } from '@/components/admin/billing/confirm-dialog';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Checkbox } from '@/components/admin/ui/checkbox';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { Textarea } from '@/components/admin/ui/textarea';
import { InlineAlert } from '@/components/ui/alert';
import { toast } from '@/components/ui/toaster';
import { adminWebinars, type WebinarAdminView, type WebinarReadiness, type WebinarZoomEventType, type WebinarZoomMode, type ZoomHostAccount } from '@/lib/api/webinars';
import { errorMessage, formatLondon } from './shared';

export function WebinarZoomPanel({ webinar, readiness, canManage, onSaved }: {
  webinar: WebinarAdminView;
  readiness: WebinarReadiness | null;
  canManage: boolean;
  onSaved: (next: WebinarAdminView) => void;
}) {
  const [mode, setMode] = useState<WebinarZoomMode>(webinar.zoomMode === 'none' ? 'api' : webinar.zoomMode);
  const [eventType, setEventType] = useState<WebinarZoomEventType>(webinar.zoomEventType);
  const [eventId, setEventId] = useState(webinar.zoomEventId ?? '');
  const [occurrenceId, setOccurrenceId] = useState(webinar.zoomOccurrenceId ?? '');
  const [hostUserId, setHostUserId] = useState(webinar.zoomHostUserId ?? '');
  const [joinUrl, setJoinUrl] = useState(webinar.zoomMode === 'manual' ? webinar.zoomJoinUrl ?? '' : '');
  const [notify, setNotify] = useState(true);
  const [adminMessage, setAdminMessage] = useState('');
  const [busy, setBusy] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<null | (() => Promise<void>)>(null);
  const [account, setAccount] = useState<ZoomHostAccount | null>(null);
  const [accountError, setAccountError] = useState<string | null>(null);
  const hasRegistrants = webinar.counts.registered > 0;

  async function checkAccount() {
    setBusy('account');
    setAccountError(null);
    try {
      setAccount(await adminWebinars.zoomAccount(hostUserId.trim() || undefined));
    } catch (err) {
      setAccount(null);
      setAccountError(errorMessage(err, 'The Zoom account could not be read.'));
    } finally {
      setBusy(null);
    }
  }
  const locked = !canManage || webinar.status === 'cancelled' || webinar.status === 'archived';

  async function act(name: string, action: () => Promise<WebinarAdminView>, success: string) {
    setBusy(name);
    try {
      const next = await action();
      onSaved(next);
      toast.success(success, { id: 'webinar-zoom' });
    } catch (err) {
      toast.error(errorMessage(err, 'Zoom could not be updated.'), { id: 'webinar-zoom' });
    } finally {
      setBusy(null);
      setConfirm(null);
    }
  }

  // Changing the session behind a webinar that already has registrants needs an explicit confirmation.
  const guarded = (run: () => Promise<void>) => (hasRegistrants ? setConfirm(() => run) : void run());

  const save = () => guarded(() => act('save', () => adminWebinars.configureZoom(webinar.id, {
    mode,
    eventType,
    eventId: mode === 'api' ? eventId : undefined,
    occurrenceId: mode === 'api' ? occurrenceId || undefined : undefined,
    hostUserId: hostUserId || undefined,
    joinUrl: mode === 'manual' ? joinUrl : undefined,
    notifyRegistrants: notify,
    adminMessage: adminMessage || undefined,
  }), mode === 'api' ? 'Zoom session linked and read.' : 'Manual Zoom link saved.'));

  const create = () => guarded(() => act('create', () => adminWebinars.createZoom(webinar.id, {
    eventType,
    hostUserId: hostUserId || undefined,
    notifyRegistrants: notify,
    adminMessage: adminMessage || undefined,
  }), `Zoom ${eventType} created with automatic registration approval.`));

  const status = webinar.zoomMode === 'none'
    ? { label: 'Not linked', tone: 'warning' as const }
    : webinar.zoomMode === 'manual'
      ? { label: 'Manual link (tracking limited)', tone: 'warning' as const }
      : webinar.zoomSyncStatus === 'synced'
        ? { label: 'Linked and synced', tone: 'success' as const }
        : { label: 'Sync problem', tone: 'danger' as const };

  return (
    <div className="space-y-5">
      <div className="flex flex-wrap items-center gap-2 text-sm">
        <span className="text-admin-fg-muted">Current:</span>
        <Badge variant={status.tone} size="sm">{status.label}</Badge>
        {webinar.zoomEventId ? <span>Zoom {webinar.zoomEventType} ID <strong>{webinar.zoomEventId}</strong>{webinar.zoomOccurrenceId ? ` · occurrence ${webinar.zoomOccurrenceId}` : ''}</span> : null}
        {webinar.zoomSyncedAt ? <span className="text-xs text-admin-fg-muted">checked {formatLondon(webinar.zoomSyncedAt)}</span> : null}
        {webinar.zoomMode === 'api' ? (
          <Button size="sm" variant="ghost" startIcon={<RefreshCw className="h-3.5 w-3.5" />} loading={busy === 'sync'} disabled={locked}
            onClick={() => void act('sync', () => adminWebinars.syncZoom(webinar.id), 'Read again from Zoom.')}>
            Re-sync from Zoom
          </Button>
        ) : null}
      </div>
      {webinar.zoomSyncError ? <InlineAlert variant="error" title="Zoom said">{webinar.zoomSyncError}</InlineAlert> : null}
      {webinar.zoomMode === 'api' && webinar.zoomApprovalType === 1 ? (
        <InlineAlert variant="warning">This Zoom session approves registrants manually: invitations wait as &quot;pending&quot; until you approve each person in Zoom. Use Create in Zoom for automatic approval.</InlineAlert>
      ) : null}
      {readiness && !readiness.zoomReady ? (
        <InlineAlert variant="warning" title="Zoom API not connected">{readiness.zoomMessage} Until it is, only the manual link mode works.</InlineAlert>
      ) : null}

      <div className="space-y-3 rounded-lg border border-admin-border p-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <div>
            <p className="text-sm font-semibold text-admin-fg-default">Zoom connection</p>
            <p className="text-xs text-admin-fg-muted">Asks Zoom which account the website is connected to. Nothing is created or changed.</p>
          </div>
          <Button size="sm" variant="secondary" startIcon={<RefreshCw className="h-3.5 w-3.5" />} loading={busy === 'account'} disabled={!readiness?.zoomReady} onClick={() => void checkAccount()}>
            Check Zoom connection
          </Button>
        </div>
        {accountError ? <InlineAlert variant="error" title="Zoom said">{accountError}</InlineAlert> : null}
        {account ? (
          <div className="space-y-2 text-sm">
            <dl className="grid gap-x-6 gap-y-1 sm:grid-cols-2">
              <div><dt className="inline text-admin-fg-muted">Host: </dt><dd className="inline font-medium">{account.email ?? account.host}</dd></div>
              <div><dt className="inline text-admin-fg-muted">Name: </dt><dd className="inline">{account.displayName ?? 'Not shown by Zoom'}</dd></div>
              <div><dt className="inline text-admin-fg-muted">Licence: </dt><dd className="inline">{account.userType === 2 ? 'Licensed (paid Zoom plan)' : account.userType === 1 ? 'Basic (free)' : account.userType === null ? 'Not shown by Zoom' : 'Unassigned'}</dd></div>
              <div><dt className="inline text-admin-fg-muted">Meeting capacity: </dt><dd className="inline">{account.meetingCapacity ? `up to ${account.meetingCapacity} participants` : 'Not shown by Zoom'}</dd></div>
              <div><dt className="inline text-admin-fg-muted">Status: </dt><dd className="inline">{account.status ?? 'Not shown by Zoom'}{account.role ? ` · ${account.role}` : ''}</dd></div>
              <div><dt className="inline text-admin-fg-muted">Zoom account: </dt><dd className="inline">{account.accountIdTail ?? 'Not shown by Zoom'}</dd></div>
            </dl>
            {account.profileError ? <InlineAlert variant="warning" title="Host profile not readable">{account.profileError}</InlineAlert> : null}
            {account.settingsError ? <InlineAlert variant="warning" title="Meeting capacity not readable">{account.settingsError}</InlineAlert> : null}
            {account.userType !== null && account.userType !== 2 ? (
              <InlineAlert variant="warning">This Zoom user is not on a paid licence, so meetings are limited to Zoom&apos;s free plan. Assign a licence in Zoom.</InlineAlert>
            ) : null}
            {account.meetingCapacity && webinar.capacity && webinar.capacity > account.meetingCapacity ? (
              <InlineAlert variant="warning">This webinar allows {webinar.capacity} registrations but the Zoom host can seat {account.meetingCapacity} people at once.</InlineAlert>
            ) : null}
          </div>
        ) : null}
      </div>

      {webinar.zoomMode !== 'none' ? (
        <div className="space-y-2 rounded-lg border border-admin-border p-3">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div>
              <p className="text-sm font-semibold text-admin-fg-default">Public join link (no registration)</p>
              <p className="text-xs text-admin-fg-muted">
                Share this on WhatsApp, Facebook or Telegram. Anyone who clicks it goes straight into the Zoom meeting: no form, no passcode, no waiting room.
                It works from 12 hours before the start until the webinar ends (change that in Admin &gt; Settings &gt; All backend tunables, area Webinars).
                People who register on the website still get their own personal link by email.
              </p>
            </div>
            <Button size="sm" variant="secondary" disabled={webinar.status !== 'published'} onClick={() => {
              void navigator.clipboard.writeText(`${window.location.origin}/webinars/${webinar.slug}/join`).then(
                () => toast.success('Public join link copied.', { id: 'webinar-join-copy' }),
                () => toast.error('Could not copy. Select the link and copy it by hand.', { id: 'webinar-join-copy' }),
              );
            }}>
              Copy public join link
            </Button>
          </div>
          <p className="break-all rounded bg-admin-bg-subtle px-2 py-1 font-mono text-xs">{typeof window === 'undefined' ? '' : `${window.location.origin}/webinars/${webinar.slug}/join`}</p>
          {webinar.status !== 'published' ? <p className="text-xs text-admin-fg-muted">Publish the webinar first: the link only works for a published webinar.</p> : null}
        </div>
      ) : null}

      <fieldset className="space-y-3" disabled={locked}>
        <legend className="text-sm font-semibold text-admin-fg-default">How registrants join</legend>
        <div className="grid gap-3 sm:grid-cols-2">
          <NativeSelect label="Mode" value={mode} onChange={(e) => setMode(e.target.value as WebinarZoomMode)}
            options={[
              { value: 'api', label: 'Zoom API: personal link per registrant, verified attendance (recommended)' },
              { value: 'manual', label: 'Manual shared link (fallback: attendance tracking limited)' },
            ]} />
          <NativeSelect label="Zoom product" value={eventType} onChange={(e) => setEventType(e.target.value as WebinarZoomEventType)}
            hint="Zoom Webinar needs a Webinars licence on the host. Check your Zoom plan."
            options={[{ value: 'meeting', label: 'Zoom Meeting' }, { value: 'webinar', label: 'Zoom Webinar' }]} />
          <Input label="Zoom host (user id or email)" value={hostUserId} onChange={(e) => setHostUserId(e.target.value)} maxLength={128}
            hint={`Blank uses the platform default${readiness?.defaultZoomHost ? ` (${readiness.defaultZoomHost})` : ''}.`} />
        </div>

        {mode === 'api' ? (
          <div className="space-y-3 rounded-lg border border-admin-border p-3">
            <p className="text-sm text-admin-fg-muted">
              Create a new Zoom {eventType} from this webinar&apos;s title and schedule (registration on, automatic approval, Zoom&apos;s own emails off), or link one you already made in Zoom.
            </p>
            <Button startIcon={<Video className="h-4 w-4" />} loading={busy === 'create'} disabled={locked || !readiness?.zoomReady} onClick={create}>
              Create in Zoom
            </Button>
            <div className="grid gap-3 sm:grid-cols-[1fr_1fr_auto] sm:items-end">
              <Input label="Or link an existing Zoom ID" value={eventId} onChange={(e) => setEventId(e.target.value)} placeholder="812 3456 7890" />
              <Input label="Occurrence ID (recurring only)" value={occurrenceId} onChange={(e) => setOccurrenceId(e.target.value)} hint="Blank picks the occurrence at this webinar's start." />
              <Button variant="secondary" loading={busy === 'save'} disabled={locked || eventId.trim().length < 9} onClick={save}>Link and read</Button>
            </div>
          </div>
        ) : (
          <div className="space-y-3 rounded-lg border border-admin-border p-3">
            <InlineAlert variant="warning">
              Manual mode: every registrant gets the same Zoom link (through their own private address on our site, so the link is never shown publicly).
              Individual attendance cannot be guaranteed; people Zoom cannot match stay Unverified, never absent.
            </InlineAlert>
            <div className="grid gap-3 sm:grid-cols-[1fr_auto] sm:items-end">
              <Input label="Zoom joining link (participant link, not the host start link)" value={joinUrl} onChange={(e) => setJoinUrl(e.target.value)}
                placeholder="https://us06web.zoom.us/j/81234567890?pwd=..." maxLength={1000} />
              <Button variant="secondary" loading={busy === 'save'} disabled={locked || !joinUrl.trim()} onClick={save}>Save manual link</Button>
            </div>
          </div>
        )}

        {hasRegistrants ? (
          <div className="space-y-2 rounded-lg border border-admin-border p-3">
            <Checkbox label="Email registrants their new joining link if it changes" checked={notify} onCheckedChange={(v) => setNotify(v === true)} />
            <Textarea label="Optional note in that email" value={adminMessage} onChange={(e) => setAdminMessage(e.target.value)} maxLength={2000} rows={2} />
          </div>
        ) : null}
      </fieldset>

      <BillingConfirmDialog
        open={confirm !== null}
        title="Change the Zoom session for existing registrants?"
        description={`${webinar.counts.registered} people are registered. Their old personal links will stop being used; each gets a new personal link${notify ? ' and an email with it' : ' (no email will be sent)'}.`}
        confirmLabel="Change Zoom session"
        variant="warning"
        loading={busy !== null}
        onConfirm={() => void confirm?.()}
        onCancel={() => setConfirm(null)}
      />
    </div>
  );
}
