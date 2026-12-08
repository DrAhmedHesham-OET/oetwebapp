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
  denyFreeTrialAccount,
  exportFreeTrialAccounts,
  fetchFreeTrialAccount,
  fetchFreeTrialAccounts,
  fetchFreeTrialContent,
  linkFreeTrialAccounts,
  removeFreeTrialContent,
  searchFreeTrialContent,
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
import { errorMessage, formatBoth, SKILL_LABELS } from './format';

const panelClass = 'rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5';
const PAGE_SIZE = 25;

const STATUS_OPTIONS = [
  { value: '', label: 'All statuses' },
  { value: 'pending_review', label: 'Under review' },
  { value: 'granted', label: 'Granted' },
  { value: 'denied', label: 'Denied (duplicate)' },
  { value: 'redeemed', label: 'Already redeemed' },
  { value: 'not_offered', label: 'Not offered (paid access)' },
];

const REASON_LABELS: Record<string, string> = {
  shared_network: 'Several new accounts from the same network',
  shared_device: 'A device already used by another account',
  shared_browser: 'A browser fingerprint already used by another account',
  same_mailbox: 'Same mailbox as another account',
  linked_account: 'Linked by an administrator',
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
  if (!codes) return '-';
  return codes.split(/[,|]/).map((code) => code.trim()).filter(Boolean).map((code) => REASON_LABELS[code] ?? code).join('; ');
}

function download(fileName: string, mime: string, base64: string) {
  const bytes = Uint8Array.from(atob(base64), (char) => char.charCodeAt(0));
  const url = URL.createObjectURL(new Blob([bytes], { type: mime }));
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  document.body.appendChild(link);
  link.click();
  link.remove();
  URL.revokeObjectURL(url);
}

/** The review queue: search and filter every trial account, export it, open one and act on it. */
export function FreeTrialReviewQueuePanel({ canWrite, onChanged }: { canWrite: boolean; onChanged: () => void }) {
  const [status, setStatus] = useState('pending_review');
  const [reason, setReason] = useState('');
  const [search, setSearch] = useState('');
  const [applied, setApplied] = useState({ status: 'pending_review', reason: '', search: '' });
  const [skip, setSkip] = useState(0);
  const [rows, setRows] = useState<FreeTrialAdminAccountRow[] | null>(null);
  const [total, setTotal] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [selected, setSelected] = useState<string | null>(null);
  const [exporting, setExporting] = useState(false);

  const load = useCallback(async () => {
    setError(null);
    try {
      const page = await fetchFreeTrialAccounts({ ...applied, skip, take: PAGE_SIZE });
      setRows(page.items);
      setTotal(page.total);
    } catch (err) {
      setError(errorMessage(err, 'The review queue could not be loaded.'));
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
      download(file.fileName, file.mime, file.contentBase64);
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
          Review queue and accounts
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
        Emails are masked. A shared network or device alone is never proof of a duplicate: review the evidence and linked accounts before
        you decide. Approving grants the free credits once; nothing here touches paid access.
      </p>

      <form
        className="mt-3 grid gap-3 md:grid-cols-4"
        onSubmit={(event) => {
          event.preventDefault();
          setSkip(0);
          setApplied({ status, reason: reason.trim(), search: search.trim() });
        }}
      >
        <NativeSelect label="Status" value={status} onChange={(event) => setStatus(event.target.value)} options={STATUS_OPTIONS} />
        <NativeSelect
          label="Reason"
          value={reason}
          onChange={(event) => setReason(event.target.value)}
          options={[{ value: '', label: 'Any reason' }, ...Object.entries(REASON_LABELS).map(([value, label]) => ({ value, label }))]}
        />
        <Input label="Search (name, email or account id)" value={search} onChange={(event) => setSearch(event.target.value)} />
        <div className="flex items-end">
          <Button type="submit" startIcon={<Search className="h-4 w-4" aria-hidden="true" />}>Search</Button>
        </div>
      </form>

      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}

      {rows ? (
        rows.length === 0 ? (
          <p className="mt-3 text-sm text-admin-fg-muted">No account matches.</p>
        ) : (
          <div className="mt-3 overflow-x-auto">
            <table className="w-full min-w-[48rem] text-left text-sm">
              <thead className="text-xs text-admin-fg-muted">
                <tr>
                  <th className="py-1.5 pr-3 font-medium">Learner</th>
                  <th className="py-1.5 pr-3 font-medium">Status</th>
                  <th className="py-1.5 pr-3 font-medium">Reasons</th>
                  <th className="py-1.5 pr-3 font-medium">Balance</th>
                  <th className="py-1.5 pr-3 font-medium">Created</th>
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
                    <td className="py-2 pr-3"><Badge variant={statusVariant(row.status)}>{statusLabel(row.status)}</Badge></td>
                    <td className="max-w-[18rem] py-2 pr-3 text-xs text-admin-fg-muted">{reasonText(row.reasonCodes)}</td>
                    <td className="py-2 pr-3 tabular-nums">{row.balance} / {row.allocated}{row.reserved > 0 ? ` (${row.reserved} held)` : ''}</td>
                    <td className="py-2 pr-3 text-xs text-admin-fg-muted">{formatBoth(row.createdAt)}</td>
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
  | { kind: 'link'; other: string }
  | { kind: 'unlink'; otherUserId: string; label: string }
  | { kind: 'adjust'; delta: number };

function actionCopy(action: AccountAction): { title: string; body: string; label: string; destructive: boolean } {
  switch (action.kind) {
    case 'approve':
      return {
        title: 'Approve this free trial?',
        body: 'The account gets its free credits once (never a second time, even if it was approved before). Paid access is not touched. Audited with your reason.',
        label: 'Approve',
        destructive: false,
      };
    case 'deny':
      return {
        title: 'Deny this free trial?',
        body: 'The account keeps no free credits that are still unused and cannot start new free practice. Credits already spent and every paid entitlement are unchanged. Audited with your reason.',
        label: 'Deny',
        destructive: true,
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
    default:
      return {
        title: action.delta > 0 ? `Restore ${action.delta} free credits?` : `Remove ${Math.abs(action.delta)} unused free credits?`,
        body: action.delta > 0
          ? 'A correction: restores credits that were spent (never more than were spent, so the allocation is never exceeded). Written to the ledger and audited.'
          : 'A correction: removes unused free credits (never below zero). Written to the ledger and audited. Paid credits are separate and never touched.',
        label: 'Apply correction',
        destructive: action.delta < 0,
      };
  }
}

function AccountDetail({ userId, canWrite, onClose, onChanged }: { userId: string; canWrite: boolean; onClose: () => void; onChanged: () => void }) {
  const [detail, setDetail] = useState<FreeTrialAdminAccountDetail | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [reason, setReason] = useState('');
  const [other, setOther] = useState('');
  const [delta, setDelta] = useState('');
  const [action, setAction] = useState<AccountAction | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let cancelled = false;
    fetchFreeTrialAccount(userId)
      .then((next) => { if (!cancelled) setDetail(next); })
      .catch((err) => { if (!cancelled) setError(errorMessage(err, 'The account could not be loaded.')); });
    return () => { cancelled = true; };
  }, [userId]);

  const run = async () => {
    if (!action) return;
    setBusy(true);
    setError(null);
    try {
      const why = reason.trim();
      let next: FreeTrialAdminAccountDetail;
      switch (action.kind) {
        case 'approve':
          next = await approveFreeTrialAccount(userId, why);
          break;
        case 'deny':
          next = await denyFreeTrialAccount(userId, why);
          break;
        case 'link':
          next = await linkFreeTrialAccounts(userId, action.other, why);
          setOther('');
          break;
        case 'unlink':
          next = await unlinkFreeTrialAccounts(userId, action.otherUserId, why);
          break;
        default:
          next = await adjustFreeTrialAccount(userId, action.delta, why);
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

  return (
    <div className="mt-4 rounded-admin-lg border border-admin-primary/40 bg-admin-bg-subtle p-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-base font-semibold text-admin-fg-default">
          {detail ? `${detail.account.displayName} (${detail.account.maskedEmail})` : 'Loading the account...'}
        </h3>
        <Button size="sm" variant="outline" onClick={onClose}>Close</Button>
      </div>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {detail ? (
        <div className="mt-3 space-y-4 text-sm">
          <dl className="grid grid-cols-1 gap-x-8 gap-y-1 text-xs text-admin-fg-muted sm:grid-cols-2">
            <div>Status: <Badge variant={statusVariant(detail.account.status)}>{statusLabel(detail.account.status)}</Badge></div>
            <div>Account id: <span className="break-all text-admin-fg-default">{detail.account.userId}</span></div>
            <div>Wallet: <span className="text-admin-fg-default">{detail.account.balance} left, {detail.account.reserved} held, {detail.account.spent} spent of {detail.account.allocated}</span></div>
            <div>Reasons: <span className="text-admin-fg-default">{reasonText(detail.account.reasonCodes)}</span></div>
            <div>Created: <span className="text-admin-fg-default">{formatBoth(detail.account.createdAt)}</span></div>
            <div>Granted: <span className="text-admin-fg-default">{detail.account.grantedAt ? formatBoth(detail.account.grantedAt) : '-'}</span></div>
            {detail.account.reviewedAt ? (
              <div>Reviewed: <span className="text-admin-fg-default">{formatBoth(detail.account.reviewedAt)} by {detail.account.reviewedByName ?? '-'}</span></div>
            ) : null}
            {detail.reviewNote ? <div>Review note: <span className="text-admin-fg-default">{detail.reviewNote}</span></div> : null}
          </dl>

          {detail.evidence ? (
            <details>
              <summary className="cursor-pointer text-xs font-medium text-admin-fg-default">Evidence (hashed identifiers only)</summary>
              <pre className="mt-2 max-h-64 overflow-auto rounded-admin bg-admin-bg-surface p-3 text-xs">{JSON.stringify(detail.evidence, null, 2)}</pre>
            </details>
          ) : null}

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
                <Button size="sm" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'approve' })}>Approve</Button>
                <Button size="sm" variant="destructive" disabled={!hasReason || busy} onClick={() => setAction({ kind: 'deny' })}>Deny</Button>
              </div>
              <div className="grid gap-2 md:grid-cols-[minmax(0,1fr)_auto] md:items-end">
                <Input label="Link to another account (email or account id)" value={other} onChange={(event) => setOther(event.target.value)} />
                <Button size="sm" variant="outline" disabled={!hasReason || busy || other.trim().length === 0} onClick={() => setAction({ kind: 'link', other: other.trim() })}>
                  Link
                </Button>
              </div>
              <div className="grid gap-2 md:grid-cols-[minmax(0,1fr)_auto] md:items-end">
                <Input
                  label="Correct the wallet (credits: positive restores, negative removes)"
                  inputMode="numeric"
                  value={delta}
                  onChange={(event) => setDelta(event.target.value)}
                />
                <Button
                  size="sm"
                  variant="outline"
                  disabled={!hasReason || busy || !Number.isFinite(deltaValue) || deltaValue === 0}
                  onClick={() => setAction({ kind: 'adjust', delta: deltaValue })}
                >
                  Apply correction
                </Button>
              </div>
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
                      <span className="ml-2 text-xs text-admin-fg-muted">{candidate.professionId ?? '-'}</span>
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
