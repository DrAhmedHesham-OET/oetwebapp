'use client';

import { useCallback, useEffect, useState } from 'react';
import { Download, History, Power, ShieldCheck } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { NativeSelect } from '@/components/admin/ui/native-select';
import { InlineAlert } from '@/components/ui/alert';
import {
  exportFreeTrialAudit,
  fetchFreeTrialAudit,
  fetchFreeTrialDeviceProtection,
  fetchFreeTrialReadiness,
  runFreeTrialSelfCheck,
  setFreeTrialControl,
  type FreePracticeSelfCheckReport,
  type FreeTrialAdminOverview,
  type FreeTrialAuditRow,
  type FreeTrialDeviceProtection,
  type FreeTrialMode,
  type FreeTrialReadiness,
} from '@/lib/api/admin-free-practice';
import { ConfirmDialog } from './campaign-dialogs';
import { downloadBase64File, errorMessage, formatBoth, isoToLocalInput, localInputToIso } from './format';

const panelClass = 'rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5';

const MODE_LABEL: Record<string, string> = { off: 'Off', weekly: 'Weekly campaigns (legacy)', one_time: 'One-time trial' };

const CHECK_VARIANT: Record<string, 'success' | 'warning' | 'danger' | 'info'> = {
  pass: 'success',
  warn: 'warning',
  block: 'danger',
  info: 'info',
};
const CHECK_LABEL: Record<string, string> = { pass: 'Ready', warn: 'Check', block: 'Blocks start', info: 'Note' };

/** The launch checklist: everything that must hold before the one-time trial is switched on. A "blocks start" item stops the switch. */
export function ReadinessChecklist({ readiness }: { readiness: FreeTrialReadiness | null }) {
  if (!readiness) return null;
  return (
    <div className="mt-4 rounded-admin border border-admin-border p-3">
      <div className="flex flex-wrap items-center gap-2">
        <p className="text-sm font-semibold text-admin-fg-default">Launch readiness</p>
        <Badge variant={readiness.canActivate ? 'success' : 'danger'}>{readiness.canActivate ? 'Can be switched on' : 'Cannot be switched on yet'}</Badge>
      </div>
      <ul className="mt-2 divide-y divide-admin-border">
        {readiness.checks.map((check) => (
          <li key={check.key} className="flex flex-wrap items-start gap-2 py-1.5 text-xs">
            <Badge variant={CHECK_VARIANT[check.status] ?? 'info'}>{CHECK_LABEL[check.status] ?? check.status}</Badge>
            <span className="font-medium text-admin-fg-default">{check.label}</span>
            <span className="min-w-0 flex-1 text-admin-fg-muted">{check.detail}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

/**
 * Master switch, mode, dates and allocation (owner handover of 8 Dec 2026). One audited control: OFF blocks new grants and attempts
 * everywhere while balances, history and attempts already started are kept; the mode is never weekly and one-time at once. Starting
 * the one-time trial needs launch readiness and a typed confirmation, so it can never be switched on by accident.
 */
export function FreeTrialControlCard({ overview, canWrite, onChanged }: { overview: FreeTrialAdminOverview; canWrite: boolean; onChanged: (message: string) => void }) {
  const [master, setMaster] = useState(overview.master);
  const [mode, setMode] = useState<FreeTrialMode>(overview.mode);
  const [startsAt, setStartsAt] = useState(isoToLocalInput(overview.startsAt));
  const [endsAt, setEndsAt] = useState(isoToLocalInput(overview.endsAt));
  const [allocation, setAllocation] = useState(String(overview.config.allocation));
  const [reason, setReason] = useState('');
  const [typed, setTyped] = useState('');
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [readiness, setReadiness] = useState<FreeTrialReadiness | null>(null);

  useEffect(() => {
    setMaster(overview.master);
    setMode(overview.mode);
    setStartsAt(isoToLocalInput(overview.startsAt));
    setEndsAt(isoToLocalInput(overview.endsAt));
    setAllocation(String(overview.config.allocation));
  }, [overview.master, overview.mode, overview.startsAt, overview.endsAt, overview.config.allocation]);

  const loadReadiness = useCallback(async () => {
    try {
      setReadiness(await fetchFreeTrialReadiness());
    } catch {
      setReadiness(null);
    }
  }, []);

  useEffect(() => {
    void loadReadiness();
  }, [loadReadiness, overview.policy.version, overview.config.allocation]);

  const step = overview.config.creditStep;
  const allocationValue = Number.parseInt(allocation, 10);
  const allocationOk = Number.isFinite(allocationValue) && allocationValue >= 0 && allocationValue <= 10_000 && allocationValue % step === 0;
  const startsOneTime = master && mode === 'one_time' && !(overview.master && overview.mode === 'one_time');
  const startsWeekly = master && mode === 'weekly' && !(overview.master && overview.mode === 'weekly');
  const expectedText = startsOneTime ? 'TURN ON FREE TRIAL' : startsWeekly ? 'RESUME WEEKLY' : '';
  const startIso = localInputToIso(startsAt);
  const endIso = localInputToIso(endsAt);
  const datesOk = !startIso || !endIso || new Date(endIso) > new Date(startIso);
  const blockedByReadiness = startsOneTime && readiness !== null && !readiness.canActivate;
  const changed = master !== overview.master || mode !== overview.mode || allocationValue !== overview.config.allocation
    || (startIso ?? '') !== (localInputToIso(isoToLocalInput(overview.startsAt)) ?? '')
    || (endIso ?? '') !== (localInputToIso(isoToLocalInput(overview.endsAt)) ?? '');
  const canSave = changed && allocationOk && datesOk && reason.trim().length >= 3 && !blockedByReadiness
    && (expectedText === '' || typed.trim().toUpperCase() === expectedText);

  const run = async () => {
    setBusy(true);
    setError(null);
    try {
      const result = await setFreeTrialControl({
        master,
        mode,
        startsAt: startIso ?? '',
        endsAt: endIso ?? '',
        allocation: allocationValue,
        reason: reason.trim(),
        confirmText: typed.trim(),
      });
      setConfirming(false);
      setReason('');
      setTyped('');
      onChanged(
        !result.master || result.effectiveMode === 'off'
          ? 'Free practice is saved as OFF or not yet in its window: no new grant or attempt starts. Balances and history are kept.'
          : result.effectiveMode === 'one_time'
            ? `The one-time free trial is ON (${result.allocation} credits per eligible account).${result.pausedCampaign ? ' The active weekly campaign was paused (its history is kept).' : ''}`
            : 'Weekly campaign mode is ON. The one-time trial wallets are kept but nothing new is spent from them.',
      );
      void loadReadiness();
    } catch (err) {
      setError(errorMessage(err, 'The control could not be saved.'));
      setConfirming(false);
    } finally {
      setBusy(false);
    }
  };

  const live = overview.effectiveMode;
  return (
    <section className={panelClass} aria-labelledby="free-trial-control">
      <div className="flex flex-wrap items-center gap-2">
        <Power className="h-5 w-5 text-admin-primary" aria-hidden="true" />
        <h2 id="free-trial-control" className="text-lg font-semibold text-admin-fg-default">Free practice control</h2>
        <Badge variant={live === 'one_time' ? 'success' : live === 'weekly' ? 'info' : 'muted'}>
          {live === 'one_time' ? 'One-time trial: ON' : live === 'weekly' ? 'Weekly campaigns: ON' : 'Free practice: OFF'}
        </Badge>
        {overview.master && overview.mode !== 'off' && live === 'off' ? <Badge variant="warning">Saved ON but outside its start / stop dates</Badge> : null}
      </div>
      <dl className="mt-3 grid grid-cols-1 gap-x-8 gap-y-1 text-xs text-admin-fg-muted sm:grid-cols-2">
        <div>Master switch: <span className="text-admin-fg-default">{overview.master ? 'On' : 'Off'}</span></div>
        <div>Saved mode: <span className="text-admin-fg-default">{MODE_LABEL[overview.mode] ?? overview.mode}</span></div>
        <div>Starts: <span className="text-admin-fg-default">{overview.startsAt ? formatBoth(overview.startsAt) : 'as soon as it is switched on'}</span></div>
        <div>Stops: <span className="text-admin-fg-default">{overview.endsAt ? formatBoth(overview.endsAt) : 'no stop date'}</span></div>
        <div>Welcome allocation: <span className="text-admin-fg-default">{overview.config.allocation} credits</span></div>
        <div>First switched on: <span className="text-admin-fg-default">{overview.activatedAt ? formatBoth(overview.activatedAt) : 'never'}</span></div>
        <div>
          Eligibility policy:{' '}
          <span className="text-admin-fg-default">{overview.policy.saved ? `version ${overview.policy.version} (${overview.policy.preset})` : 'none saved yet'}</span>
        </div>
        <div>
          Active weekly campaign:{' '}
          <span className="text-admin-fg-default">{overview.weeklyCampaign ? `${overview.weeklyCampaign.name} (${overview.weeklyCampaign.state})` : 'none'}</span>
        </div>
      </dl>
      <p className="mt-2 text-xs text-admin-fg-muted">
        OFF blocks every new grant and every new free attempt, on every surface. Balances, history and paid access are never touched, an
        attempt already started finishes without any extra charge, and the weekly campaigns stay stopped unless you switch them on here.
      </p>

      {canWrite ? (
        <div className="mt-4 grid gap-3 md:grid-cols-3">
          <NativeSelect
            label="Master switch"
            value={master ? 'on' : 'off'}
            onChange={(event) => setMaster(event.target.value === 'on')}
            options={[{ value: 'off', label: 'Off: nothing is granted or spent' }, { value: 'on', label: 'On: follows the mode below' }]}
          />
          <NativeSelect
            label="Mode (never both)"
            value={mode}
            onChange={(event) => setMode(event.target.value as FreeTrialMode)}
            options={[
              { value: 'one_time', label: 'One-time trial (one wallet per account)' },
              { value: 'weekly', label: 'Weekly campaigns (legacy)' },
              { value: 'off', label: 'Off' },
            ]}
          />
          <Input
            label="Welcome allocation (credits)"
            inputMode="numeric"
            value={allocation}
            onChange={(event) => setAllocation(event.target.value)}
            error={allocationOk ? undefined : `A multiple of ${step} between 0 and 10000 (0 behaves like OFF).`}
            hint={`Applies to wallets granted from now on. An existing wallet is changed only by an explicit adjustment.`}
          />
          <Input
            label="Start (optional, your local time)"
            type="datetime-local"
            value={startsAt}
            onChange={(event) => setStartsAt(event.target.value)}
            hint="Blank: as soon as it is switched on."
          />
          <Input
            label="Stop (optional, your local time)"
            type="datetime-local"
            value={endsAt}
            onChange={(event) => setEndsAt(event.target.value)}
            error={datesOk ? undefined : 'The stop time must be after the start time.'}
            hint="Blank: no stop date. After it, nothing new starts."
          />
          <Input label="Reason (required)" value={reason} onChange={(event) => setReason(event.target.value)} placeholder="Why this changes" />
          {expectedText ? (
            <Input
              label={`Type ${expectedText} to confirm`}
              value={typed}
              onChange={(event) => setTyped(event.target.value)}
              wrapperClassName="md:col-span-3"
              hint={startsOneTime
                ? 'This starts granting free credits to eligible accounts. Check the launch readiness below first.'
                : 'This resumes the legacy weekly free practice.'}
            />
          ) : null}
          <div className="md:col-span-3">
            <Button onClick={() => setConfirming(true)} disabled={busy || !canSave}>Save control</Button>
            {blockedByReadiness ? <span className="ml-3 text-xs text-[var(--admin-danger-active)]">Fix the items that block the start first.</span> : null}
          </div>
        </div>
      ) : null}
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      <ReadinessChecklist readiness={readiness} />
      <ConfirmDialog
        open={confirming}
        title="Save the free practice control?"
        body={`Master ${master ? 'ON' : 'OFF'}, mode ${MODE_LABEL[mode] ?? mode}, ${allocationValue} credits per new wallet. The change applies everywhere within seconds, never touches a paid balance or entitlement, and is audited with your reason.${startsOneTime ? ' Any active weekly campaign is paused.' : ''}`}
        actionLabel="Save"
        destructive={startsOneTime || startsWeekly}
        busy={busy}
        onCancel={() => setConfirming(false)}
        onConfirm={() => void run()}
      />
    </section>
  );
}

/** What the device protection did, and what it cannot do (the false-positive rate is a lower bound: only support corrections are counted). */
export function DeviceProtectionPanel() {
  const [data, setData] = useState<FreeTrialDeviceProtection | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let cancelled = false;
    fetchFreeTrialDeviceProtection()
      .then((next) => { if (!cancelled) setData(next); })
      .catch((err) => { if (!cancelled) setError(errorMessage(err, 'The device protection report could not be loaded.')); });
    return () => { cancelled = true; };
  }, []);

  return (
    <section className={panelClass} aria-labelledby="free-trial-devices">
      <h2 id="free-trial-devices" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
        <ShieldCheck className="h-5 w-5 text-admin-primary" aria-hidden="true" />
        Same-device protection
      </h2>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {data ? (
        <>
          <p className="mt-1 text-xs text-admin-fg-muted">
            {data.enabled
              ? 'On: a second account on a confirmed same device is denied automatically and the original account keeps its wallet. Support can correct a demonstrated false match from the account page (Approve, or Clear device match).'
              : 'Off: device matches are recorded as evidence only.'}
          </p>
          <div className="mt-3 grid grid-cols-2 gap-3 md:grid-cols-4">
            <KpiTile label="Claim devices on record" value={data.claimDevices} size="sm" />
            <KpiTile label="Denied at claim (device)" value={data.deniedAtClaim} hint={`${data.deniedAtClaimRecent} in the last 30 days`} size="sm" />
            <KpiTile label="Corrected by support" value={data.correctedBySupport} size="sm" />
            <KpiTile label="Correction rate (lower bound)" value={`${data.correctionRatePercent}%`} size="sm" />
          </div>
          <p className="mt-3 text-xs font-semibold text-admin-fg-default">Limitations</p>
          <ul className="mt-1 list-disc space-y-1 pl-5 text-xs text-admin-fg-muted">
            {data.limitations.map((line) => <li key={line}>{line}</li>)}
          </ul>
        </>
      ) : null}
    </section>
  );
}

const AUDIT_PAGE = 25;

function detailText(details: unknown): string {
  if (details === null || details === undefined) return '';
  return typeof details === 'string' ? details : JSON.stringify(details, null, 2);
}

/** Who changed what and when: control, policy, overrides, grants, adjustments, bulk actions and every trial setting, with before and after. */
export function FreeTrialAuditPanel() {
  const [search, setSearch] = useState('');
  const [action, setAction] = useState('');
  const [applied, setApplied] = useState({ search: '', action: '' });
  const [skip, setSkip] = useState(0);
  const [rows, setRows] = useState<FreeTrialAuditRow[] | null>(null);
  const [actions, setActions] = useState<string[]>([]);
  const [total, setTotal] = useState(0);
  const [error, setError] = useState<string | null>(null);
  const [exporting, setExporting] = useState(false);

  const load = useCallback(async () => {
    setError(null);
    try {
      const page = await fetchFreeTrialAudit({ ...applied, skip, take: AUDIT_PAGE });
      setRows(page.items);
      setTotal(page.total);
      setActions(page.actions);
    } catch (err) {
      setError(errorMessage(err, 'The audit trail could not be loaded.'));
    }
  }, [applied, skip]);

  useEffect(() => {
    void load();
  }, [load]);

  const runExport = async () => {
    setExporting(true);
    setError(null);
    try {
      const file = await exportFreeTrialAudit(applied);
      downloadBase64File(file.fileName, file.mime, file.contentBase64);
    } catch (err) {
      setError(errorMessage(err, 'The export could not be created.'));
    } finally {
      setExporting(false);
    }
  };

  return (
    <section className={panelClass} aria-labelledby="free-trial-audit">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="free-trial-audit" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
          <History className="h-5 w-5 text-admin-primary" aria-hidden="true" />
          Audit trail
        </h2>
        <Button variant="outline" size="sm" startIcon={<Download className="h-4 w-4" aria-hidden="true" />} onClick={() => void runExport()} disabled={exporting}>
          CSV
        </Button>
      </div>
      <p className="mt-1 text-xs text-admin-fg-muted">Every change to the trial: who, what, when, the before and after, the counts and the reason. Nothing here can be edited.</p>
      <form
        className="mt-3 grid gap-3 md:grid-cols-3"
        onSubmit={(event) => {
          event.preventDefault();
          setSkip(0);
          setApplied({ search: search.trim(), action });
        }}
      >
        <NativeSelect label="Action" value={action} onChange={(event) => setAction(event.target.value)} options={[{ value: '', label: 'Every action' }, ...actions.map((value) => ({ value, label: value }))]} />
        <Input label="Search (person, account or text)" value={search} onChange={(event) => setSearch(event.target.value)} />
        <div className="flex items-end"><Button type="submit">Search</Button></div>
      </form>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {rows ? (
        rows.length === 0 ? <p className="mt-3 text-sm text-admin-fg-muted">Nothing recorded yet.</p> : (
          <ul className="mt-3 divide-y divide-admin-border">
            {rows.map((row) => (
              <li key={row.id} className="py-2 text-xs">
                <p className="text-admin-fg-default">
                  <span className="font-semibold">{row.action}</span> · {row.actorName} · {formatBoth(row.occurredAt)}
                  {row.resourceId ? <span className="text-admin-fg-muted"> · {row.resourceId}</span> : null}
                </p>
                {row.details ? (
                  <details>
                    <summary className="cursor-pointer text-admin-fg-muted">Details</summary>
                    <pre className="mt-1 max-h-64 overflow-auto rounded-admin bg-admin-bg-subtle p-2">{detailText(row.details)}</pre>
                  </details>
                ) : null}
              </li>
            ))}
          </ul>
        )
      ) : null}
      {rows && total > 0 ? (
        <div className="mt-2 flex items-center justify-between text-xs text-admin-fg-muted">
          <span>{skip + 1}-{Math.min(skip + rows.length, total)} of {total}</span>
          <div className="flex gap-2">
            <Button size="sm" variant="outline" disabled={skip === 0} onClick={() => setSkip(Math.max(0, skip - AUDIT_PAGE))}>Previous</Button>
            <Button size="sm" variant="outline" disabled={skip + AUDIT_PAGE >= total} onClick={() => setSkip(skip + AUDIT_PAGE)}>Next</Button>
          </div>
        </div>
      ) : null}
    </section>
  );
}

/** On-demand proof before activation: golden policy and credit cases through the real rules, plus read-only audits of the live tables. */
export function FreeTrialSelfCheckPanel() {
  const [check, setCheck] = useState<FreePracticeSelfCheckReport | null>(null);
  const [checking, setChecking] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const run = async () => {
    setChecking(true);
    setError(null);
    try {
      setCheck(await runFreeTrialSelfCheck());
    } catch (err) {
      setError(errorMessage(err, 'The self-check could not be run.'));
    } finally {
      setChecking(false);
    }
  };

  return (
    <section className={panelClass} aria-labelledby="free-trial-selfcheck">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="free-trial-selfcheck" className="flex items-center gap-2 text-lg font-semibold text-admin-fg-default">
          <ShieldCheck className="h-5 w-5 text-admin-primary" aria-hidden="true" />
          Self-check
        </h2>
        <Button variant="outline" onClick={() => void run()} loading={checking}>Run self-check</Button>
      </div>
      <p className="mt-1 text-xs text-admin-fg-muted">
        Runs invented learners through the real eligibility, date, preset and credit rules (ST-01 to ST-08, CR-01, CR-02, OV-01), then audits
        the live wallets, ledger and weekly campaigns read-only (LV-01 to LV-06). It writes nothing, calls no provider and runs only when you
        click. Two accounts on one device, a VPN, a refresh during an attempt and a paid-access test stay manual checks.
      </p>
      {error ? <InlineAlert variant="error" className="mt-3">{error}</InlineAlert> : null}
      {check ? (
        <div className="mt-3 space-y-3">
          <p className="text-sm text-admin-fg-default">
            <span className="font-semibold">{check.passed} passed</span>
            {check.failed > 0 ? <span className="font-semibold text-admin-danger">, {check.failed} failed</span> : null}
            <span className="text-admin-fg-muted"> at {formatBoth(check.generatedAt)}</span>
          </p>
          <ul className="divide-y divide-admin-border/60 text-sm">
            {check.rows.map((row) => (
              <li key={row.id} className="flex flex-wrap items-start gap-x-3 gap-y-1 py-2">
                <Badge variant={row.passed ? 'success' : 'danger'}>{row.passed ? 'PASS' : 'FAIL'}</Badge>
                <span className="w-16 shrink-0 text-xs text-admin-fg-muted">{row.id}</span>
                <span className="min-w-0 flex-1">
                  <span className="block text-admin-fg-default">{row.scenario}</span>
                  <span className="block break-words text-xs text-admin-fg-muted">{row.detail}</span>
                </span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}
    </section>
  );
}
