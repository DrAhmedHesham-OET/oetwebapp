'use client';

/**
 * Codex access token for one ChatGPT Business / Codex account (owner directive 2026-10-21). An admin pastes the token
 * created at chatgpt.com/admin/access-tokens; the server checks it against that account's sidecar first and saves it
 * only if it authenticated a real call. The token is write-only here: it is never shown again, only its last four
 * characters. The account keeps its stored device-code login as the fallback until the owner says to remove it, so a
 * missing, expired or refused token never stops grading.
 */

import { useState } from 'react';
import { KeyRound } from 'lucide-react';
import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { toast } from '@/components/ui/toaster';
import {
  removeCodexAccessToken,
  saveCodexAccessToken,
  verifyCodexAccessToken,
  verifyCodexAccessTokenRoute,
  type CodexAccessTokenResponse,
  type CodexAccessTokenStatus,
} from '@/lib/api/ai-pipelines';

/** The latest server-side activity in a status, so the newer of two copies can be shown. */
function stamp(s: CodexAccessTokenStatus | null | undefined): number {
  if (!s) return 0;
  return Math.max(
    Date.parse(s.lastVerifiedAt ?? '') || 0,
    Date.parse(s.lastServedAt ?? '') || 0,
    Date.parse(s.lastFallbackAt ?? '') || 0,
    Date.parse(s.addedAt ?? '') || 0,
  );
}

function errorText(err: unknown): string {
  const e = err as { userMessage?: string; message?: string };
  return e?.userMessage || e?.message || 'Something went wrong.';
}

const STATE_BADGE: Record<CodexAccessTokenStatus['state'], { variant: 'success' | 'warning' | 'danger' | 'muted'; label: (s: CodexAccessTokenStatus) => string }> = {
  none: { variant: 'muted', label: () => 'No token · stored login' },
  ok: { variant: 'success', label: () => 'Token active' },
  expiring: { variant: 'warning', label: (s) => `Token expires in ${Math.max(0, s.daysLeft ?? 0)} d` },
  expired: { variant: 'danger', label: () => 'Token expired · stored login' },
  rejected: { variant: 'danger', label: () => 'Token refused · stored login' },
  unverified: { variant: 'warning', label: () => 'Token not verified' },
};

export function CodexAccessTokenPanel({
  providerCode,
  status,
  onChanged,
}: {
  providerCode: string;
  status: CodexAccessTokenStatus | null | undefined;
  onChanged: () => void | Promise<void>;
}) {
  const empty: CodexAccessTokenStatus = {
    providerCode,
    hasToken: false,
    state: 'none',
    last4: null,
    expiresAt: null,
    noExpiry: false,
    daysLeft: null,
    addedAt: null,
    addedBy: null,
    lastVerifiedAt: null,
    lastVerifyStatus: null,
    lastVerifyMessage: null,
    lastFallbackAt: null,
    lastServedAt: null,
  };
  const [open, setOpen] = useState(false);
  const [token, setToken] = useState('');
  const [expiresOn, setExpiresOn] = useState('');
  const [noExpiry, setNoExpiry] = useState(false);
  const [busy, setBusy] = useState<'save' | 'verify' | 'route' | 'remove' | null>(null);
  // The server's answer to the last action. The dashboard overview is cached for up to a minute, so right after an
  // action it can still hold the old status: the newer of the two copies is shown.
  const [local, setLocal] = useState<{ status: CodexAccessTokenStatus; at: number } | null>(null);
  const fromProps = status ?? empty;
  const current = local && local.at >= stamp(fromProps) ? local.status : fromProps;
  const remember = (res: Pick<CodexAccessTokenResponse, 'status'>) => setLocal({ status: res.status, at: Date.now() });

  // Seat 4 has its own dedicated sidecar: without a pasted token it can still serve through that sidecar's own
  // stored ChatGPT device-code login, which the Codex CLI refreshes. It never falls back to another seat's login.
  const tokenOnly = providerCode.toLowerCase().endsWith('-4');
  const badge = current.state === 'none' && tokenOnly
    ? { variant: 'warning' as const, label: () => 'No access token — stored login allowed' }
    : STATE_BADGE[current.state];

  async function save() {
    if (!token.trim()) {
      toast.error('Paste the access token first.');
      return;
    }
    setBusy('save');
    try {
      const res = await saveCodexAccessToken(providerCode, {
        token,
        // The expiry date shown when the token was created; it counts to the end of that day (UTC).
        expiresAt: !noExpiry && expiresOn ? new Date(`${expiresOn}T23:59:59Z`).toISOString() : null,
        noExpiry,
      });
      remember(res);
      setToken('');
      setExpiresOn('');
      setNoExpiry(false);
      setOpen(false);
      toast.success(
        res.check?.status === 'quota'
          ? 'Token saved. It works, but this ChatGPT account is at its Codex usage limit right now.'
          : 'Token checked against the live sidecar and saved. New calls for this account use it.',
      );
      await onChanged();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  async function verify() {
    setBusy('verify');
    try {
      const res = await verifyCodexAccessToken(providerCode);
      remember(res);
      const check = res.check;
      if (check?.status === 'ok') {
        toast.success(`The token authenticated a live call${check.durationMs ? ` in ${(check.durationMs / 1000).toFixed(1)} s` : ''}.`);
      } else if (check?.status === 'quota') {
        toast.success('The token works; this ChatGPT account is at its Codex usage limit right now.');
      } else {
        toast.error(check?.message ?? 'The token could not be verified.');
      }
      await onChanged();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  async function verifyRoute() {
    setBusy('route');
    try {
      const res = await verifyCodexAccessTokenRoute(providerCode);
      remember(res);
      const check = res.check;
      if (check?.status === 'ok') {
        toast.success(`A live-route call was served by the token${check.durationMs ? ` in ${(check.durationMs / 1000).toFixed(1)} s` : ''}.`);
      } else {
        toast.error(check?.message ?? 'The live route could not be verified.');
      }
      await onChanged();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  async function remove() {
    if (!window.confirm(tokenOnly
      ? 'Remove the saved access token? The seat goes back to its own sidecar stored login (if logged in).'
      : 'Remove the saved access token? This account goes back to its stored device-code login.')) return;
    setBusy('remove');
    try {
      remember(await removeCodexAccessToken(providerCode));
      toast.success(tokenOnly
        ? 'Access token removed. This seat uses its own sidecar stored login when logged in.'
        : 'Access token removed. The stored login serves this account again.');
      await onChanged();
    } catch (err) {
      toast.error(errorText(err));
    } finally {
      setBusy(null);
    }
  }

  return (
    <div className="space-y-2 rounded-md border border-admin-border p-3">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="flex items-center gap-1.5 text-xs font-medium text-admin-fg-strong">
          <KeyRound className="h-3.5 w-3.5" aria-hidden="true" />
          Access token
        </span>
        <Badge variant={badge.variant}>{badge.label(current)}</Badge>
      </div>

      {current.hasToken && (
        <div className="space-y-0.5 text-2xs text-admin-fg-muted">
          <p>
            ····{current.last4 ?? ''} ·{' '}
            {current.noExpiry
              ? 'no expiry'
              : current.expiresAt
                ? `expires ${new Date(current.expiresAt).toLocaleDateString()}`
                : 'expiry unknown'}
          </p>
          {current.addedAt && (
            <p>
              Added {new Date(current.addedAt).toLocaleString()}
              {current.addedBy ? ` by ${current.addedBy}` : ''}
            </p>
          )}
          {current.lastVerifiedAt && (
            <p>
              Last checked {new Date(current.lastVerifiedAt).toLocaleString()}
              {current.lastVerifyMessage ? ` · ${current.lastVerifyMessage}` : ''}
            </p>
          )}
          {current.lastServedAt && (
            <p>Last live call served by the token {new Date(current.lastServedAt).toLocaleString()}</p>
          )}
          {current.lastFallbackAt && (
            <p className="text-danger-strong">
              A live call on {new Date(current.lastFallbackAt).toLocaleString()} found the token refused and used the stored
              login. Paste a new token.
            </p>
          )}
        </div>
      )}

      {!current.hasToken && (
        <p className="text-2xs text-admin-fg-muted">
          {tokenOnly
            ? 'This seat has its own dedicated sidecar. It serves through that sidecar’s stored ChatGPT device-code login (refreshed by Codex CLI), or through an access token pasted here. It never falls back to another seat’s login.'
            : 'This account uses its stored device-code login. Paste an access token to use that instead; the login stays as the fallback.'}
        </p>
      )}

      {open ? (
        <div className="space-y-2">
          <Input
            label="Access token"
            type="password"
            autoComplete="off"
            spellCheck={false}
            value={token}
            onChange={(e) => setToken(e.target.value)}
            placeholder="Paste the token from chatgpt.com/admin/access-tokens"
            hint="Shown once by ChatGPT. It is checked against this account's live sidecar, then stored encrypted, and is never shown again."
          />
          <div className="flex flex-wrap items-end gap-3">
            <Input
              label="Expires on"
              type="date"
              value={expiresOn}
              disabled={noExpiry}
              onChange={(e) => setExpiresOn(e.target.value)}
              wrapperClassName="w-44"
            />
            <label className="flex items-center gap-2 pb-2 text-xs text-admin-fg-muted">
              <input type="checkbox" checked={noExpiry} onChange={(e) => setNoExpiry(e.target.checked)} />
              No expiration
            </label>
          </div>
          <div className="flex flex-wrap gap-2">
            <Button size="sm" disabled={busy !== null} onClick={() => void save()}>
              {busy === 'save' ? 'Checking…' : 'Check and save'}
            </Button>
            <Button
              size="sm"
              variant="ghost"
              disabled={busy !== null}
              onClick={() => {
                setOpen(false);
                setToken('');
              }}
            >
              Cancel
            </Button>
          </div>
          {busy === 'save' && (
            <p className="text-2xs text-admin-fg-muted">
              Running one small live call on this account. If a grade is using the account it can take up to a minute.
            </p>
          )}
        </div>
      ) : (
        <div className="flex flex-wrap gap-2">
          <Button size="sm" variant="outline" disabled={busy !== null} onClick={() => setOpen(true)}>
            {current.hasToken ? 'Replace token' : 'Paste token'}
          </Button>
          {current.hasToken && (
            <>
              <Button size="sm" variant="outline" disabled={busy !== null} onClick={() => void verify()}>
                {busy === 'verify' ? 'Checking…' : 'Verify now'}
              </Button>
              <Button size="sm" variant="outline" disabled={busy !== null} onClick={() => void verifyRoute()}>
                {busy === 'route' ? 'Checking…' : 'Test live route'}
              </Button>
              <Button size="sm" variant="ghost" disabled={busy !== null} onClick={() => void remove()}>
                Remove
              </Button>
            </>
          )}
        </div>
      )}

      <details className="text-2xs text-admin-fg-muted">
        <summary className="cursor-pointer">How to create the token</summary>
        <ol className="mt-1 list-decimal space-y-0.5 pl-4">
          <li>Sign in to chatgpt.com as this account (each account needs its own token).</li>
          <li>
            A workspace owner enables &ldquo;Allow users to create personal access tokens&rdquo; and local Codex use for the member.
          </li>
          <li>
            Open <code>chatgpt.com/admin/access-tokens</code>, choose Create, scope <strong>Codex</strong>, and pick the longest
            window your workspace allows.
          </li>
          <li>Copy the token immediately (it is shown once), paste it above and enter the expiry date shown.</li>
        </ol>
      </details>
    </div>
  );
}
