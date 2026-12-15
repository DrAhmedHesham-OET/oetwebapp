'use client';

import { useCallback, useEffect, useState } from 'react';
import { Download, ListChecks, Search, ShieldCheck } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { InlineAlert } from '@/components/ui/alert';
import {
  addFreeTrialContent,
  adjustFreeTrialAccount,
  approveFreeTrialAccount,
  clearFreeTrialDeviceMatch,
  denyFreeTrialAccount,
  exportFreeTrialAccounts,
  fetchFreeTrialAccount,
  fetchFreeTrialAccounts,
  fetchFreeTrialContent,
  grantFreeTrialAccount,
  linkFreeTrialAccounts,
  removeFreeTrialContent,
  searchFreeTrialContent,
  setFreeTrialAccountOverride,
  setFreeTrialExpiry,
  unlinkFreeTrialAccounts,
  updateFreeTrialContent,
  type FreeTrialAdminAccountDetail,
  type FreeTrialAdminAccountRow,
  type FreeTrialContentCandidate,
  type FreeTrialContentList,
  type FreeTrialSkillCode,
} from '@/lib/api/admin-free-practice';
import { fetchProfessionCatalog, type ProfessionCatalogEntry } from '@/lib/api/professions';
import { ConfirmDialog } from './campaign-dialogs';
import { downloadBase64File, errorMessage, formatBoth, SKILL_LABELS } from './format';

const panelClass = 'rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5';
const PAGE_SIZE = 25;

const STATUS_OPTIONS = [
  { value: '', label: 'All statuses' },
  { value: 'granted', label: 'Granted' },
  { value: 'denied', label: 'Denied' },
  { value: 'redeemed', label: 'Already redeemed' },
  { value: 'not_offered', label: 'Not offered' },
  { value: 'pending_review', label: 'Under review (legacy)' },
];

const SOURCE_OPTIONS = [
  { value: '', label: 'Any source' },
  { value: 'auto', label: 'Learner claim (automatic)' },
  { value: 'admin', label: 'One account, by an administrator' },
  { value: 'bulk', label: 'Bulk audience action' },
];

const SOURCE_LABELS: Record<string, string> = { auto: 'Learner claim', admin: 'Administrator', bulk: 'Bulk action' };

const REASON_LABELS: Record<string, string> = {
  paid_active: 'Holds a live paid package',
  paid_past: 'Had paid access that ended',
  weekly_used: 'Used weekly free practice credits',
  weekly_never_used: 'Enrolled in weekly free practice, never used it',
  sample_user: 'Only used an old public sample',
  registration_window: 'Registered outside the date range',
  existing_accounts_off: 'Existing accounts are switched off',
  new_accounts_off: 'New accounts are switched off',
  override_deny: 'Denied by an administrator',
  override_allow: 'Allowed by an administrator',
  shared_device: 'Same device as another account',
  same_mailbox: 'Same mailbox as another account',
  linked_account: 'Linked to another account',
  // Codes written before the policy existed.
  shared_network: 'Several new accounts from the same network',
  shared_browser: 'A browser fingerprint already used by another account',
  free_practice_used: 'Used weekly free practice',
  paid_access: 'Has or had paid access',
};

function statusVariant(status: string): 'success' | 'warning' | 'danger' | 'muted' | 'info' {
  switch (status) {
    case 'granted':
      return 'success';
    case 'pending_review':
      return 'warning';
    case 'denied':
      return 'danger';
    case 'not_offered':
      return 'info';
    default:
      return 'muted';
  }
}

function statusLabel(status: string): string {
  return STATUS_OPTIONS.find((option) => option.value === status)?.label ?? status;
}

function reasonText(codes: string | null): string {
  if (!codes) return 'None';
  return codes.split(/[,|]/).map((code) => code.trim()).filter(Boolean).map((code) => REASON_LABELS[code] ?? code).join('; ');
}

/**
 * Accounts: search and filter every trial account, look up any learner (with or without a wallet) by email or account id, export the
 * list, open one and act on it. No routine review queue: a same-device match is denied automatically and support corrects a false match.
 */
export function FreeTrialReviewQueuePanel({ canWrite, step, onChanged }: { canWrite: boolean; step: number; onChanged: () => void }) {
  const [status, setStatus] = useState('');
  const [reason, setReason] = useState('');
  const [source, setSource] = useState('');
  const [search, setSearch] = useState('');
  const [applied, setApplied] = useState({ status: '', reason: '', search: '', grantSource: '' });
  const [skip, setSkip] = useState(0);
  const [rows, setRows] = useState<FreeTrialAdminAccountRow[] | null>(null);
  const [total, setTotal] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [selected, setSelected] = useState<string | null>(null);
  const [lookup, setLookup] = useState('');
  const [exporting, setExporting] = useState(false);

  const load = useCallback(async () => {
    setError(null);
    try {
      const page = await fetchFreeTrialAccounts({ ...applied, skip, take: PAGE_SIZE });
      setRows(page.items);
      setTotal(page.total);
    } catch (err) {
      setError(errorMessage(err, 'The accounts could not be loaded.'));
    }
  }, [applied, skip]);

  useEffect(() => {
    void load();
  }, [load]);

  const runExport = async (format: 'csv' | 'xlsx') => {
    setExporting(true);
    setError(null);
    try {
      const file = await exportFreeTrialAccounts({ ...applied, format });
      downloadBase64File(file.fileName, file.mime, file.contentBase64);
    } catch (err) {
      setError(errorMessage(err, 'The export could not be created.'));
    } finally {
      setExporting(false);
    }
  };

  return (
    <section className={panelClass} aria-labelledby="free-trial-review">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="free-trial-review" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
          <ShieldCheck className="h-5 w-5 text-admin-primary" aria-hidden="true" />
          Accounts
        </h2>
        <div className="flex flex-wrap gap-2">
          <Button variant="outline" size="sm" startIcon={<Download className="h-4 w-4" aria-hidden="true" />} onClick={() => void runExport('csv')} disabled={exporting}>
            CSV
          </Button>
          <Button variant="outline" size="sm" startIcon={<Download className="h-4 w-4" aria-hidden="true" />} onClick={() => void runExport('xlsx')} disabled={exporting}>
            Excel
          </Button>
        </div>
      </div>
      <p className="mt-1 text-xs text-admin-fg-muted">
        Emails are masked and device identifiers are never shown. The export follows the filters below. A shared network or a weak browser
        signal alone is never proof of a duplicate. Nothing here touches paid access, and no account ever gets a second allocation.
      </p>

      <form
        className="mt-3 grid gap-3 md:grid-cols-[minmax(0,1fr)_auto] md:items-end"
        onSubmit={(event) => {
          event.preventDefault();
          if (lookup.trim()) setSelected(lookup.trim());
        }}
      >
        <Input label="Open any learner (email or account id), with or without a wallet" value={lookup} onChange={(event) => setLookup(event.target.value)} />
        <Button type="submit" variant="outline" startIcon={<Search className="h-4 w-4" aria-hidden="true" />} disabled={!lookup.trim()}>Open</Button>
      </form>

      <form
        className="mt-3 grid gap-3 md:grid-cols-5"
        onSubmit={(event) => {
          event.preventDefault();
          setSkip(0);
          setApplied({ status, reason: reason.trim(), search: search.trim(), grantSource: source });
        }}
      >
        <NativeSelect label="Status" value={status} onChange={(event) => setStatus(event.target.value)} options={STATUS_OPTIONS} />
        <NativeSelect label="How it was granted" value={source} onChange={(event) => setSource(event.target.value)} options={SOURCE_OPTIONS} />
        <NativeSelect
          label="Reason"
          value={reason}
          onChange={(event) => setReason(event.target.value)}
          options={[{ value: '', label: 'Any reason' }, ...Object.entries(REASON_LABELS).map(([value, label]) => ({ value, label }))]}
        />
        <Input label="Search (name, email or account id)" value={search} onChange={(event) => setSearch(event.target.value)} />
        <div className="flex items-end">
          <Button type="submit" startIcon={<Search className="h-4 w-4" aria-hidden="true" />}>Filter</Button>
        </div>
      </form>

      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}

      {rows ? (
        rows.length === 0 ? (
          <p className="mt-3 text-sm text-admin-fg-muted">No account matches.</p>
        ) : (
          <div className="mt-3 overflow-x-auto">
            <table className="w-full min-w-[52rem] text-left text-sm">
              <thead className="text-xs text-admin-fg-muted">
                <tr>
                  <th className="py-1.5 pr-3 font-medium">Learner</th>
                  <th className="py-1.5 pr-3 font-medium">Status</th>
                  <th className="py-1.5 pr-3 font-medium">Reasons</th>
                  <th className="py-1.5 pr-3 font-medium">Balance</th>
                  <th className="py-1.5 pr-3 font-medium">Granted</th>
                  <th className="py-1.5 pr-3 font-medium"><span className="sr-only">Open</span></th>
                </tr>
              </thead>
              <tbody className="divide-y divide-admin-border">
                {rows.map((row) => (
                  <tr key={row.userId} className={row.userId === selected ? 'bg-admin-bg-subtle' : undefined}>
                    <td className="py-2 pr-3">
                      <p className="font-medium text-admin-fg-default">{row.displayName}</p>
                      <p className="text-xs text-admin-fg-muted">{row.maskedEmail}</p>
                    </td>
                    <td className="py-2 pr-3">
                      <Badge variant={statusVariant(row.status)}>{statusLabel(row.status)}</Badge>
                      {row.overrideAction ? <Badge variant={row.overrideAction === 'deny' ? 'danger' : 'success'}>{row.overrideAction === 'deny' ? 'Disabled' : 'Enabled'}</Badge> : null}
                    </td>
                    <td className="max-w-[18rem] py-2 pr-3 text-xs text-admin-fg-muted">{reasonText(row.reasonCodes)}</td>
                    <td className="py-2 pr-3 tabular-nums">{row.balance} / {row.allocated}{row.reserved > 0 ? ` (${row.reserved} held)` : ''}</td>
                    <td className="py-2 pr-3 text-xs text-admin-fg-muted">
                      {row.grantedAt ? formatBoth(row.grantedAt) : 'Not granted'}
                      {row.grantSource ? <span className="block">{SOURCE_LABELS[row.grantSource] ?? row.grantSource}</span> : null}
                    </td>
                    <td className="py-2 pr-3">
                      <Button size="sm" variant="outline" onClick={() => setSelected(row.userId)}>Open</Button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
            <div className="mt-2 flex items-center justify-between text-xs text-admin-fg-muted">
              <span>{skip + 1}-{Math.min(skip + rows.length, total)} of {total}</span>
              <div className="flex gap-2">
                <Button size="sm" variant="outline" disabled={skip === 0} onClick={() => setSkip(Math.max(0, skip - PAGE_SIZE))}>Previous</Button>
                <Button size="sm" variant="outline" disabled={skip + PAGE_SIZE >= total} onClick={() => setSkip(skip + PAGE_SIZE)}>Next</Button>
              </div>
            </div>
          </div>
        )
      ) : null}

      {selected ? (
        <AccountDetail
          key={selected}
          userId={selected}
          canWrite={canWrite}
          step={step}
          onClose={() => setSelected(null)}
          onChanged={() => {
            void load();
            onChanged();
          }}
        />
      ) : null}
    </section>
  );
}

type AccountAction =
  | { kind: 'approve' }
  | { kind: 'deny' }
  | { kind: 'enable' }
  | { kind: 'disable' }
  | { kind: 'clear_override' }
  | { kind: 'grant' }
  | { kind: 'clear_device' }
  | { kind: 'link'; other: string }
  | { kind: 'unlink'; otherUserId: string; label: string }
  | { kind: 'adjust'; delta: number }
  | { kind: 'expiry'; expiresAt: string | null };

function actionCopy(action: AccountAction): { title: string; body: string; label: string; destructive: boolean } {
  switch (action.kind) {
    case 'approve':
      return {
        title: 'Approve this free trial?',
        body: 'The account gets its welcome credits once (never a second time). If it was denied because of a same-device match, that match is cleared for this account from now on. Paid access is not touched. Audited with your reason.',
        label: 'Approve',
        destructive: false,
      };
    case 'deny':
      return {
        title: 'Deny this free trial?',
        body: 'The account cannot start new free practice. Credits already spent, any unused balance (kept, not spendable) and every paid entitlement are unchanged. Audited with your reason.',
        label: 'Deny',
        destructive: true,
      };
    case 'enable':
      return {
        title: 'Enable the free trial for this account and grant it now?',
        body: 'Saves an allow override and grants the welcome allocation now if the account has none yet. The verified-email, VPN, same-device and one-grant rules still apply. Audited with your reason.',
        label: 'Enable and grant',
        destructive: false,
      };
    case 'disable':
      return {
        title: 'Disable the free trial for this account?',
        body: 'Saves a deny override: nothing new starts. The balance and history are kept and paid access is untouched. You can enable it again later. Audited with your reason.',
        label: 'Disable',
        destructive: true,
      };
    case 'clear_override':
      return {
        title: "Clear this account's override?",
        body: 'Returns the account to the saved eligibility policy. A wallet is not changed. Audited with your reason.',
        label: 'Clear override',
        destructive: false,
      };
    case 'grant':
      return {
        title: 'Grant the welcome allocation now?',
        body: "Runs the same checks as the learner's own claim (saved policy, verified email, VPN, same device, one grant per account) and grants the allocation if they pass. Audited with your reason.",
        label: 'Grant now',
        destructive: false,
      };
    case 'clear_device':
      return {
        title: 'Clear the same-device match for this account?',
        body: "Support's correction of a demonstrated false match: this account is exempt from the same-device checks from now on. Nothing else changes. Audited with your reason.",
        label: 'Clear device match',
        destructive: false,
      };
    case 'link':
      return {
        title: 'Link these accounts?',
        body: `Marks this account and ${action.other} as the same person, so only one of them can hold a free trial. Nothing is granted or removed by the link itself. Audited.`,
        label: 'Link',
        destructive: false,
      };
    case 'unlink':
      return {
        title: `Unlink ${action.label}?`,
        body: 'Removes the administrator link between the two accounts. Nothing is granted or removed by it. Audited with your reason.',
        label: 'Unlink',
        destructive: false,
      };
    case 'expiry':
      return {
        title: action.expiresAt ? `Set this wallet to expire on ${action.expiresAt}?` : 'Remove the expiry of this wallet?',
        body: action.expiresAt
          ? 'After that moment nothing new can start from this wallet; the unspent balance and the history are kept, an attempt already started finishes, and paid access is untouched. Audited with your reason.'
          : 'The wallet no longer expires. The balance, history and paid access are unchanged. Audited with your reason.',
        label: action.expiresAt ? 'Set expiry' : 'Remove expiry',
        destructive: false,
      };
    default:
      return {
        title: action.delta > 0 ? `Add ${action.delta} free credits?` : `Remove ${Math.abs(action.delta)} free credits?`,
        body: action.delta > 0
          ? 'Adds credits to this wallet (the welcome allocation itself is never repeated). Written to the ledger and audited with your reason.'
          : 'Removes spendable credits (never below zero, never more than the balance). Written to the ledger and audited. Paid credits are separate and never touched.',
        label: 'Apply adjustment',
        destructive: action.delta < 0,
      };
  }
}

function AccountDetail({ userId, canWrite, step, onClose, onChanged }: { userId: string; canWrite: boolean; step: number; onClose: () => void; onChanged: () => void }) {
  const [detail, setDetail] = useState<FreeTrialAdminAccountDetail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [reason, setReason] = useState('');
  const [other, setOther] = useState('');
  const [delta, setDelta] = useState('');
  const [expiry, setExpiry] = useState('');
  const [action, setAction] = useState<AccountAction | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let cancelled = false;
    fetchFreeTrialAccount(userId)
      .then((next) => { if (!cancelled) setDetail(next); })
      .catch((err) => { if (!cancelled) setError(errorMessage(err, 'The account could not be loaded.')); });
    return () => { cancelled = true; };
  }, [userId]);

  const id = detail?.userId ?? userId;

  const run = async () => {
    if (!action) return;
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      const why = reason.trim();
      let next: FreeTrialAdminAccountDetail;
      switch (action.kind) {
        case 'approve':
          next = await approveFreeTrialAccount(id, why);
          break;
        case 'deny':
          next = await denyFreeTrialAccount(id, why);
          break;
        case 'enable': {
          const result = await setFreeTrialAccountOverride(id, 'allow', why, true);
          next = result.detail;
          setNotice(result.grant?.granted ? 'Enabled and the welcome allocation was granted.' : `Enabled. No allocation was granted now (${(result.grant?.outcome ?? 'already holds a wallet').replace(/_/g, ' ')}).`);
          break;
        }
        case 'disable':
          next = (await setFreeTrialAccountOverride(id, 'deny', why)).detail;
          break;
        case 'clear_override':
          next = (await setFreeTrialAccountOverride(id, 'clear', why)).detail;
          break;
        case 'grant': {
          const result = await grantFreeTrialAccount(id, why);
          next = result.detail;
          setNotice(result.grant.granted ? 'The welcome allocation was granted.' : `Nothing was granted: ${result.grant.outcome.replace(/_/g, ' ')}.`);
          break;
        }
        case 'clear_device':
          next = await clearFreeTrialDeviceMatch(id, why);
          break;
        case 'link':
          next = await linkFreeTrialAccounts(id, action.other, why);
          setOther('');
          break;
        case 'unlink':
          next = await unlinkFreeTrialAccounts(id, action.otherUserId, why);
          break;
        case 'expiry':
          next = await setFreeTrialExpiry(id, action.expiresAt, why);
          setExpiry('');
          break;
        default:
          next = await adjustFreeTrialAccount(id, action.delta, why);
          setDelta('');
      }
      setDetail(next);
      setReason('');
      setAction(null);
      onChanged();
    } catch (err) {
      setError(errorMessage(err, 'The action could not be applied.'));
      setAction(null);
    } finally {
      setBusy(false);
    }
  };

  const copy = action ? actionCopy(action) : null;
  const hasReason = reason.trim().length >= 3;
  const deltaValue = Number.parseInt(delta, 10);
  const deltaOk = Number.isFinite(deltaValue) && deltaValue !== 0 && deltaValue % step === 0;
  const account = detail?.account ?? null;
  const hasWallet = !!account && account.allocated > 0;
  const override = detail?.eligibility.overrideAction ?? null;
  const deviceDenied = !!account && account.status === 'denied' && (account.reasonCodes ?? '').includes('shared_device');

  return (
    <div className="mt-4 rounded-admin-lg border border-admin-primary/40 bg-admin-bg-subtle p-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-base font-semibold text-admin-fg-default">
          {detail ? `${detail.displayName} (${detail.maskedEmail})` : 'Loading the account...'}
        </h3>
        <Button size="sm" variant="outline" onClick={onClose}>Close</Button>
      </div>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success" className="mt-3" dismissible onDismiss={() => setNotice(null)}>{notice}</InlineAlert> : null}
      {detail ? (
        <div className="mt-3 space-y-4 text-sm">
          <dl className="grid grid-cols-1 gap-x-8 gap-y-1 text-xs text-admin-fg-muted sm:grid-cols-2">
            <div>
              Status:{' '}
              {account ? <Badge variant={statusVariant(account.status)}>{statusLabel(account.status)}</Badge> : <span className="text-admin-fg-default">No trial record yet</span>}
              {override ? <Badge variant={override === 'deny' ? 'danger' : 'success'}>{override === 'deny' ? 'Disabled by an administrator' : 'Enabled by an administrator'}</Badge> : null}
            </div>
            <div>Account id: <span className="break-all text-admin-fg-default">{detail.userId}</span></div>
            <div>Registered: <span className="text-admin-fg-default">{formatBoth(detail.registeredAt)}</span></div>
            <div>Email verified: <span className="text-admin-fg-default">{detail.emailVerified ? 'Yes' : 'No'}</span></div>
            {account ? (
              <>
                <div>Wallet: <span className="text-admin-fg-default">{account.balance} left, {account.reserved} held, {account.spent} spent of {account.allocated}</span></div>
                <div>Granted: <span className="text-admin-fg-default">{account.grantedAt ? `${formatBoth(account.grantedAt)} (${SOURCE_LABELS[account.grantSource ?? ''] ?? account.grantSource ?? 'source not recorded'})` : 'Not granted'}</span></div>
                {account.expiresAt ? <div>Valid until: <span className="text-admin-fg-default">{formatBoth(account.expiresAt)}</span></div> : null}
                <div>Reasons: <span className="text-admin-fg-default">{reasonText(account.reasonCodes)}</span></div>
                {account.deviceCleared ? <div>Device match: <span className="text-admin-fg-default">cleared by support</span></div> : null}
                {account.reviewedAt ? <div>Last decision: <span className="text-admin-fg-default">{formatBoth(account.reviewedAt)} by {account.reviewedByName ?? 'unknown'}</span></div> : null}
              </>
            ) : null}
            {detail.reviewNote ? <div>Note: <span className="text-admin-fg-default">{detail.reviewNote}</span></div> : null}
          </dl>

          <div className="rounded-admin border border-admin-border bg-admin-bg-surface p-3 text-xs">
            <p className="font-semibold text-admin-fg-default">
              Eligibility under policy version {detail.eligibility.policyVersion}:{' '}
              <Badge variant={detail.eligibility.eligible ? 'success' : 'warning'}>{detail.eligibility.eligible ? 'Would receive the trial' : 'Not eligible'}</Badge>
            </p>
            {detail.eligibility.reasonLabels.length > 0 ? <p className="mt-1 text-admin-fg-muted">{detail.eligibility.reasonLabels.join('; ')}.</p> : null}
            <p className="mt-1 text-admin-fg-muted">
              Live paid: {detail.eligibility.activePaid.length > 0 ? detail.eligibility.activePaid.join(', ') : 'none'} · Past paid:{' '}
              {detail.eligibility.pastPaid.length > 0 ? detail.eligibility.pastPaid.join(', ') : 'none'} · Weekly:{' '}
              {detail.eligibility.weeklyUsed ? 'used credits' : detail.eligibility.weeklyEnrolled ? 'enrolled, never used' : 'never'} · Sample: {detail.eligibility.sampleUser ? 'used' : 'no'}
            </p>
            <p className="mt-1 text-admin-fg-muted">Verified email, VPN, same-device and one-grant rules are checked in addition when it is granted or used.</p>
          </div>

          {detail.evidence ? (
            <details>
              <summary className="cursor-pointer text-xs font-medium text-admin-fg-default">Evidence (hashed identifiers only)</summary>
              <pre className="mt-2 max-h-64 overflow-auto rounded-admin bg-admin-bg-surface p-3 text-xs">{JSON.stringify(detail.evidence, null, 2)}</pre>
            </details>
          ) : null}

          <div>
            <p className="text-xs font-semibold text-admin-fg-default">Linked devices</p>
            {detail.devices.length === 0 ? (
              <p className="text-xs text-admin-fg-muted">None recorded. A device is recorded when the account claims or spends free credits.</p>
            ) : (
              <ul className="mt-1 space-y-1 text-xs text-admin-fg-muted">
                {detail.devices.map((device, index) => (
                  <li key={`${device.kind}:${index}`}>
                    <Badge variant="muted">{device.kind === 'server' ? 'browser cookie' : device.kind === 'client' ? 'app device' : 'browser fingerprint'}</Badge>{' '}
                    {device.claimDevice ? 'claim device · ' : ''}first {formatBoth(device.firstSeenAt)} · last {formatBoth(device.lastSeenAt)} · seen {device.seenCount}x ·{' '}
                    <span className={device.otherAccounts > 0 ? 'font-semibold text-admin-fg-default' : undefined}>{device.otherAccounts} other account(s)</span>
                  </li>
                ))}
              </ul>
            )}
          </div>

          <div>
            <p className="text-xs font-semibold text-admin-fg-default">Linked accounts</p>
            {detail.linked.length === 0 ? (
              <p className="text-xs text-admin-fg-muted">None.</p>
            ) : (
              <ul className="mt-1 space-y-1">
                {detail.linked.map((link) => (
                  <li key={`${link.userId}:${link.source}`} className="flex flex-wrap items-center gap-2 text-xs">
                    <span className="text-admin-fg-default">{link.displayName} ({link.maskedEmail})</span>
                    <Badge variant="muted">{link.source}</Badge>
                    {link.trialStatus ? <Badge variant={statusVariant(link.trialStatus)}>{statusLabel(link.trialStatus)}</Badge> : null}
                    {link.usedWeeklyFreePractice ? <Badge variant="info">used weekly free practice</Badge> : null}
                    {link.paidAccess ? <Badge variant="info">paid access</Badge> : null}
                    {canWrite && link.source === 'admin_link' ? (
                      <Button
                        size="sm"
                        variant="outline"
                        disabled={!hasReason || busy}
                        onClick={() => setAction({ kind: 'unlink', otherUserId: link.userId, label: link.displayName })}
                      >
                        Unlink
                      </Button>
                    ) : null}
                  </li>
                ))}
              </ul>
            )}
          </div>

          {canWrite ? (
            <div className="space-y-3 rounded-admin border border-admin-border bg-admin-bg-surface p-3">
              <Input
                label="Reason for any action (required, kept in the audit trail)"
                value={reason}
                onChange={(event) => setReason(event.target.value)}
              />
              <div className="flex flex-wrap gap-2">
                {override === 'deny' ? (
                  <Button size="sm" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'enable' })}>Enable and grant</Button>
                ) : (
                  <>
                    {!hasWallet ? <Button size="sm" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'grant' })}>Grant the welcome allocation</Button> : null}
                    {!hasWallet && override !== 'allow' ? <Button size="sm" variant="outline" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'enable' })}>Enable (allow) and grant</Button> : null}
                    <Button size="sm" variant="destructive" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'disable' })}>Disable (deny)</Button>
                  </>
                )}
                {override ? <Button size="sm" variant="outline" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'clear_override' })}>Clear override</Button> : null}
                {account && !hasWallet && override !== 'deny' ? <Button size="sm" variant="outline" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'approve' })}>Approve</Button> : null}
                {account && account.status !== 'denied' && override !== 'deny' ? <Button size="sm" variant="outline" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'deny' })}>Deny</Button> : null}
                {deviceDenied && override !== 'deny' ? <Button size="sm" variant="outline" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'approve' })}>Correct a false device match (approve)</Button> : null}
                {hasWallet && !account?.deviceCleared ? <Button size="sm" variant="outline" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'clear_device' })}>Clear device match</Button> : null}
              </div>
              <div className="grid gap-2 md:grid-cols-[minmax(0,1fr)_auto] md:items-end">
                <Input label="Link to another account (email or account id)" value={other} onChange={(event) => setOther(event.target.value)} />
                <Button size="sm" variant="outline" disabled={!hasReason || busy || other.trim().length === 0 || !account} onClick={() => setAction({ kind: 'link', other: other.trim() })}>
                  Link
                </Button>
              </div>
              {hasWallet ? (
                <div className="grid gap-2 md:grid-cols-[minmax(0,1fr)_auto] md:items-end">
                  <Input
                    label={`Adjust the wallet in steps of ${step} credits (positive adds, negative removes)`}
                    inputMode="numeric"
                    value={delta}
                    onChange={(event) => setDelta(event.target.value)}
                    error={delta.trim() && !deltaOk ? `A non-zero multiple of ${step}.` : undefined}
                  />
                  <Button size="sm" variant="outline" disabled={!hasReason || busy || !deltaOk} onClick={() => setAction({ kind: 'adjust', delta: deltaValue })}>
                    Apply adjustment
                  </Button>
                </div>
              ) : null}
              {hasWallet ? (
                <div className="grid gap-2 md:grid-cols-[minmax(0,1fr)_auto_auto] md:items-end">
                  <Input
                    label="Wallet expiry (UTC date-time, for example 2027-01-31T21:59:00Z)"
                    value={expiry}
                    onChange={(event) => setExpiry(event.target.value)}
                    error={expiry.trim() && Number.isNaN(Date.parse(expiry.trim())) ? 'Enter a valid date-time.' : undefined}
                  />
                  <Button
                    size="sm"
                    variant="outline"
                    disabled={!hasReason || busy || !expiry.trim() || Number.isNaN(Date.parse(expiry.trim()))}
                    onClick={() => setAction({ kind: 'expiry', expiresAt: new Date(Date.parse(expiry.trim())).toISOString() })}
                  >
                    Set expiry
                  </Button>
                  <Button size="sm" variant="outline" disabled={!hasReason || busy || !account?.expiresAt} onClick={() => setAction({ kind: 'expiry', expiresAt: null })}>
                    Remove expiry
                  </Button>
                </div>
              ) : null}
            </div>
          ) : null}

          <details>
            <summary className="cursor-pointer text-xs font-medium text-admin-fg-default">Ledger ({detail.ledger.length})</summary>
            <ul className="mt-2 space-y-1 text-xs text-admin-fg-muted">
              {detail.ledger.map((entry) => (
                <li key={entry.id}>
                  {formatBoth(entry.createdAt)} · <span className="text-admin-fg-default">{entry.kind}</span> {entry.units > 0 ? '+' : ''}{entry.units} → {entry.balanceAfter}
                  {entry.skill ? ` · ${SKILL_LABELS[entry.skill] ?? entry.skill}` : ''}{entry.reason ? ` · ${entry.reason}` : ''}{entry.actorName ? ` · ${entry.actorName}` : ''} · {entry.id}
                </li>
              ))}
            </ul>
          </details>
          <details>
            <summary className="cursor-pointer text-xs font-medium text-admin-fg-default">Attempts ({detail.reservations.length})</summary>
            <ul className="mt-2 space-y-1 text-xs text-admin-fg-muted">
              {detail.reservations.map((hold) => (
                <li key={hold.id}>
                  {formatBoth(hold.createdAt)} · {SKILL_LABELS[hold.skill] ?? hold.skill} ({hold.mode}) · {hold.units} credits ·{' '}
                  <span className="text-admin-fg-default">{hold.status}</span>{hold.outcomeReason ? ` · ${hold.outcomeReason}` : ''}
                </li>
              ))}
            </ul>
          </details>
          <details>
            <summary className="cursor-pointer text-xs font-medium text-admin-fg-default">History ({detail.events.length})</summary>
            <ul className="mt-2 space-y-1 text-xs text-admin-fg-muted">
              {detail.events.map((event) => (
                <li key={event.id}>{formatBoth(event.createdAt)} · <span className="text-admin-fg-default">{event.kind}</span>{event.detail ? ` · ${event.detail}` : ''}</li>
              ))}
            </ul>
          </details>
        </div>
      ) : null}
      <ConfirmDialog
        open={action !== null && copy !== null}
        title={copy?.title ?? ''}
        body={copy?.body ?? ''}
        actionLabel={copy?.label ?? ''}
        destructive={copy?.destructive}
        busy={busy}
        onCancel={() => setAction(null)}
        onConfirm={() => void run()}
      />
    </div>
  );
}

const SKILLS: FreeTrialSkillCode[] = ['listening', 'reading', 'writing', 'speaking'];

/** The curated Free Practice Centre catalogue per profession: add, approve, order, switch off and remove items. */
export function FreeTrialCataloguePanel({ canWrite }: { canWrite: boolean }) {
  const [professions, setProfessions] = useState<ProfessionCatalogEntry[]>([]);
  const [profession, setProfession] = useState('all');
  const [skill, setSkill] = useState<FreeTrialSkillCode>('listening');
  const [list, setList] = useState<FreeTrialContentList | null>(null);
  const [query, setQuery] = useState('');
  const [candidates, setCandidates] = useState<FreeTrialContentCandidate[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    void fetchProfessionCatalog().then(setProfessions).catch(() => setProfessions([]));
  }, []);

  const load = useCallback(async () => {
    setError(null);
    try {
      setList(await fetchFreeTrialContent(skill, profession === 'all' ? undefined : profession));
    } catch (err) {
      setError(errorMessage(err, 'The catalogue could not be loaded.'));
    }
  }, [skill, profession]);

  useEffect(() => {
    void load();
    setCandidates(null);
  }, [load]);

  const act = async (work: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await work();
      await load();
    } catch (err) {
      setError(errorMessage(err, 'The change could not be saved.'));
    } finally {
      setBusy(false);
    }
  };

  const find = async () => {
    setError(null);
    try {
      setCandidates(await searchFreeTrialContent(skill, profession, query.trim()));
    } catch (err) {
      setError(errorMessage(err, 'The search failed.'));
    }
  };

  const items = list?.items.filter((item) => item.skill === skill) ?? [];
  const liveCount = items.filter((item) => item.active && item.qualityApproved && item.professionId === profession).length;
  const limit = list?.limits[skill] ?? 0;
  const perProfession = skill === 'writing' || skill === 'speaking';

  return (
    <section className={panelClass} aria-labelledby="free-trial-catalogue">
      <h2 id="free-trial-catalogue" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
        <ListChecks className="h-5 w-5 text-admin-primary" aria-hidden="true" />
        Free Practice Centre catalogue
      </h2>
      <p className="mt-1 text-xs text-admin-fg-muted">
        What learners can start on free credits. Only active, quality-approved and published items appear. Writing and Speaking items
        must match the learner&apos;s profession; Listening and Reading may be offered to all professions. Premium banks, Tutor Book,
        Recalls and paid mock exams are never offered here.
      </p>
      <div className="mt-3 grid gap-3 md:grid-cols-3">
        <NativeSelect
          label="Profession"
          value={profession}
          onChange={(event) => setProfession(event.target.value)}
          options={[{ value: 'all', label: 'All professions' }, ...professions.map((p) => ({ value: p.id, label: p.label }))]}
        />
        <NativeSelect
          label="Skill"
          value={skill}
          onChange={(event) => setSkill(event.target.value as FreeTrialSkillCode)}
          options={SKILLS.map((value) => ({ value, label: SKILL_LABELS[value] ?? value }))}
        />
        <div className="flex items-end text-xs text-admin-fg-muted">
          {liveCount} of {limit} live for {profession === 'all' ? 'all professions' : profession}
          {list ? ` · ${list.costs[skill]} credits each` : ''}
        </div>
      </div>
      {perProfession && profession === 'all' ? (
        <InlineAlert variant="warning" className="mt-3">Choose a profession: Writing and Speaking items must match the learner&apos;s profession.</InlineAlert>
      ) : null}
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}

      <ul className="mt-3 divide-y divide-admin-border">
        {items.length === 0 ? <li className="py-2 text-sm text-admin-fg-muted">No item yet.</li> : null}
        {items.map((item) => (
          <li key={item.id} className="flex flex-wrap items-center gap-2 py-2 text-sm">
            <span className="min-w-0 flex-1">
              <span className="font-medium text-admin-fg-default">{item.title}</span>
              <span className="ml-2 text-xs text-admin-fg-muted">{item.professionId === 'all' ? 'all professions' : item.professionId} · {item.contentId}</span>
            </span>
            <Badge variant={item.active ? 'success' : 'muted'}>{item.active ? 'Active' : 'Off'}</Badge>
            <Badge variant={item.qualityApproved ? 'success' : 'warning'}>{item.qualityApproved ? `Approved${item.approvedByName ? ` by ${item.approvedByName}` : ''}` : 'Not approved'}</Badge>
            {!item.published ? <Badge variant="danger">Not published</Badge> : null}
            {canWrite ? (
              <>
                <Input
                  aria-label={`Order of ${item.title}`}
                  type="number"
                  defaultValue={item.sortOrder}
                  wrapperClassName="w-20"
                  onBlur={(event) => {
                    const value = Number.parseInt(event.target.value, 10);
                    if (Number.isFinite(value) && value !== item.sortOrder) void act(() => updateFreeTrialContent(item.id, { sortOrder: value }));
                  }}
                />
                <Button size="sm" variant="outline" disabled={busy} onClick={() => void act(() => updateFreeTrialContent(item.id, { qualityApproved: !item.qualityApproved }))}>
                  {item.qualityApproved ? 'Withdraw approval' : 'Approve quality'}
                </Button>
                <Button size="sm" variant="outline" disabled={busy} onClick={() => void act(() => updateFreeTrialContent(item.id, { active: !item.active }))}>
                  {item.active ? 'Switch off' : 'Switch on'}
                </Button>
                <Button size="sm" variant="destructive" disabled={busy} onClick={() => void act(() => removeFreeTrialContent(item.id))}>Remove</Button>
              </>
            ) : null}
          </li>
        ))}
      </ul>

      {canWrite && !(perProfession && profession === 'all') ? (
        <div className="mt-4 rounded-admin border border-admin-border p-3">
          <form
            className="grid gap-2 md:grid-cols-[minmax(0,1fr)_auto] md:items-end"
            onSubmit={(event) => {
              event.preventDefault();
              void find();
            }}
          >
            <Input label={`Find published ${SKILL_LABELS[skill] ?? skill} content to add`} value={query} onChange={(event) => setQuery(event.target.value)} />
            <Button type="submit" size="sm" startIcon={<Search className="h-4 w-4" aria-hidden="true" />}>Search</Button>
          </form>
          {candidates ? (
            candidates.length === 0 ? (
              <p className="mt-2 text-xs text-admin-fg-muted">Nothing published matches.</p>
            ) : (
              <ul className="mt-2 divide-y divide-admin-border">
                {candidates.map((candidate) => (
                  <li key={candidate.contentId} className="flex flex-wrap items-center gap-2 py-1.5 text-sm">
                    <span className="min-w-0 flex-1 text-admin-fg-default">
                      {candidate.title}
                      <span className="ml-2 text-xs text-admin-fg-muted">{candidate.professionId ?? 'No profession'}</span>
                    </span>
                    <Button
                      size="sm"
                      variant="outline"
                      disabled={busy}
                      onClick={() => void act(() => addFreeTrialContent({ skill, professionId: profession, contentId: candidate.contentId, approve: false }))}
                    >
                      Add
                    </Button>
                    <Button
                      size="sm"
                      disabled={busy}
                      onClick={() => void act(() => addFreeTrialContent({ skill, professionId: profession, contentId: candidate.contentId, approve: true }))}
                    >
                      Add and approve
                    </Button>
                  </li>
                ))}
              </ul>
            )
          ) : null}
        </div>
      ) : null}
    </section>
  );
}
