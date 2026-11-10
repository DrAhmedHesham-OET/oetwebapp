'use client';

import { useCallback, useEffect, useState } from 'react';
import { Gift, Power, RefreshCw, ShieldCheck } from 'lucide-react';

import { AdminPageShell } from '@/components/admin/layout/admin-page-shell';
import { Badge } from '@/components/admin/ui/badge';
import { Button, buttonVariants } from '@/components/admin/ui/button';
import {
  AlertDialog,
  AlertDialogAction,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from '@/components/admin/ui/alert-dialog';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { PageHeader } from '@/components/admin/ui/page-header';
import { InlineAlert } from '@/components/ui/alert';
import { useAuth } from '@/contexts/auth-context';
import { AdminPermission, hasPermission } from '@/lib/admin-permissions';
import {
  fetchFreePracticeStatus,
  runFreePracticeSelfCheck,
  switchFreePractice,
  type FreePracticeAdminStatus,
  type FreePracticeAudienceMode,
  type FreePracticeSelfCheckReport,
} from '@/lib/api/admin-free-practice';

const SKILL_LABELS: Record<string, string> = {
  listening: 'Listening',
  reading: 'Reading',
  writing: 'Writing',
  speaking: 'Speaking',
};

const utcFormat = new Intl.DateTimeFormat('en-GB', { dateStyle: 'medium', timeStyle: 'medium', timeZone: 'UTC' });

/** Every time on this screen is UTC: that is the clock the campaign runs on. */
function formatUtc(value: string | null | undefined): string {
  if (!value) return '-';
  const parsed = new Date(value);
  return Number.isNaN(parsed.getTime()) ? '-' : `${utcFormat.format(parsed)} UTC`;
}

function audienceLabel(mode: FreePracticeAudienceMode | null): string {
  if (mode === 'FIRST_ALL') return 'All accounts (first activation)';
  if (mode === 'LATER_NEW_ONLY') return 'New accounts only';
  return '-';
}

/** The wave-specific wording the owner's brief requires before the switch moves. */
function confirmation(status: FreePracticeAdminStatus, turningOn: boolean): { title: string; body: string; action: string } {
  if (!turningOn) {
    return {
      title: 'Switch the free practice campaign OFF?',
      body:
        'Promotional practice stops immediately for everyone. Attempts that have already started carry on, and paid subscriptions and credits are not cancelled. The next ON will cover NEW accounts only.',
      action: 'Switch OFF',
    };
  }
  if (status.nextOnAudience === 'FIRST_ALL') {
    return {
      title: 'Switch the free practice campaign ON for the first time?',
      body:
        'This opens Wave 1. Every account that is registered right now, and everyone who registers while it stays ON, will qualify for free eligible practice. This is the only ON that covers existing accounts. The existing accounts are enrolled once, in one transaction, and the enrolment is recorded in the audit log.',
      action: 'Switch ON (all accounts)',
    };
  }
  return {
    title: 'Switch the free practice campaign ON again?',
    body:
      'This opens a new wave for NEW registrations only: accounts created after this moment. Accounts that qualified in an earlier wave, accounts registered while the campaign was OFF, and anyone who already had free practice will NOT regain it, whatever they have left unused.',
    action: 'Switch ON (new accounts only)',
  };
}

export default function AdminFreePracticeCampaignPage() {
  const { user } = useAuth();
  const canRead = hasPermission(user?.adminPermissions, AdminPermission.BillingRead);
  const canSwitch = hasPermission(user?.adminPermissions, AdminPermission.SystemAdmin);

  const [status, setStatus] = useState<FreePracticeAdminStatus | null>(null);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const [confirming, setConfirming] = useState<'on' | 'off' | null>(null);
  const [busy, setBusy] = useState(false);
  const [check, setCheck] = useState<FreePracticeSelfCheckReport | null>(null);
  const [checking, setChecking] = useState(false);

  const runCheck = async () => {
    setChecking(true);
    setError(null);
    try {
      setCheck(await runFreePracticeSelfCheck());
    } catch (err) {
      console.error(err);
      setError(err instanceof Error ? err.message : 'The self-check could not be run.');
    } finally {
      setChecking(false);
    }
  };

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      setStatus(await fetchFreePracticeStatus());
    } catch (err) {
      console.error(err);
      setError(err instanceof Error ? err.message : 'The campaign status could not be loaded.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    if (canRead) void load();
  }, [canRead, load]);

  const applySwitch = async (turningOn: boolean) => {
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      const next = await switchFreePractice(turningOn);
      setStatus(next);
      setNotice(
        turningOn
          ? `The campaign is ON (wave ${next.currentSequence ?? '-'}, ${audienceLabel(next.currentAudienceMode).toLowerCase()}).`
          : 'The campaign is OFF. Promotional practice has stopped for new attempts.',
      );
      setConfirming(null);
    } catch (err) {
      console.error(err);
      setError(err instanceof Error ? err.message : 'The campaign could not be switched.');
    } finally {
      setBusy(false);
    }
  };

  if (!canRead) {
    return (
      <AdminPageShell>
        <PageHeader title="Free practice campaign" description="You do not have permission to view this page." />
      </AdminPageShell>
    );
  }

  const confirmCopy = status && confirming ? confirmation(status, confirming === 'on') : null;

  return (
    <AdminPageShell>
      <PageHeader
        title="Free practice campaign"
        description="Black Friday 2026. One shared allowance of free eligible practice across Listening, Reading, Writing and Speaking, taken before any paid balance. Candidates never see a number."
        actions={
          <Button variant="outline" startIcon={<RefreshCw className="h-4 w-4" aria-hidden="true" />} onClick={() => void load()} loading={loading}>
            Refresh
          </Button>
        }
      />

      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {notice ? <InlineAlert variant="success">{notice}</InlineAlert> : null}

      {status ? (
        <>
          <section className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5" aria-labelledby="free-practice-switch">
            <div className="flex flex-wrap items-start justify-between gap-4">
              <div className="space-y-2">
                <div className="flex items-center gap-2">
                  <Gift className="h-5 w-5 text-admin-primary" aria-hidden="true" />
                  <h2 id="free-practice-switch" className="text-lg font-semibold text-admin-fg-default">
                    Campaign status
                  </h2>
                  <Badge variant={status.enabled ? 'success' : 'muted'}>{status.enabled ? 'ON' : 'OFF'}</Badge>
                </div>
                <p className="max-w-2xl text-sm text-admin-fg-muted">
                  {status.enabled
                    ? `Wave ${status.currentSequence ?? '-'} is active since ${formatUtc(status.currentActivatedAt)}. Audience: ${audienceLabel(status.currentAudienceMode)}.`
                    : status.firstActivatedAt
                      ? `The campaign is OFF. The next ON opens a new wave for NEW accounts only; no earlier account is ever re-granted.`
                      : 'The campaign has never been switched ON. The first ON covers every registered account and everyone who registers while it is ON.'}
                </p>
                <p className="text-xs text-admin-fg-muted">
                  Allowance {status.allowance} combined attempts per {status.windowHours}-hour window, counted from the first free attempt (never from midnight). The allowance is a backend setting
                  (Admin &gt; Settings &gt; All backend tunables, &quot;Free practice campaign&quot;); it is not changed here.
                </p>
              </div>
              {canSwitch ? (
                <Button
                  variant={status.enabled ? 'destructive' : 'primary'}
                  startIcon={<Power className="h-4 w-4" aria-hidden="true" />}
                  onClick={() => setConfirming(status.enabled ? 'off' : 'on')}
                  disabled={busy}
                >
                  {status.enabled ? 'Switch OFF' : 'Switch ON'}
                </Button>
              ) : (
                <p className="text-xs text-admin-fg-muted">Only a system administrator can switch the campaign.</p>
              )}
            </div>
          </section>

          <section className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4" aria-label="Campaign diagnostics">
            <KpiTile label="Current wave ID" value={status.currentWaveId ?? '-'} hint={status.enabled ? `Wave ${status.currentSequence ?? '-'}` : 'No wave is active'} />
            <KpiTile label="Switched ON at" value={formatUtc(status.currentActivatedAt)} hint="UTC" />
            <KpiTile label="Unique promo users" value={status.uniquePromoUsers} hint="Current or latest wave" />
            <KpiTile label="Total enrolments" value={status.totalEnrolments} hint="Accounts ever enrolled, all waves" />
            <KpiTile label="Active cooldowns" value={status.activeCooldowns} hint="Accounts waiting for free practice to return" />
            <KpiTile label="Earliest return" value={formatUtc(status.earliestCooldownEnd)} hint="UTC" />
            <KpiTile label="Latest return" value={formatUtc(status.latestCooldownEnd)} hint="UTC" />
            <KpiTile label="Attempts given back" value={status.reversedAttempts} hint="Start failed before it was usable" />
          </section>

          <section className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5" aria-labelledby="free-practice-skills">
            <h2 id="free-practice-skills" className="text-base font-semibold text-admin-fg-default">
              Promotional attempts by skill
            </h2>
            <p className="mt-1 text-xs text-admin-fg-muted">Current wave (or the latest one while OFF). Counts the attempts the campaign paid for.</p>
            <p className="mt-2 text-xs text-admin-fg-muted">
              Every attempt of the wave by what paid for it:{' '}
              {(['PROMO', 'PAID', 'PERMANENT_FREE'] as const)
                .map((source) => `${source === 'PERMANENT_FREE' ? 'permanent free' : source.toLowerCase()} ${status.attemptsByFunding.find((entry) => entry.source === source)?.attempts ?? 0}`)
                .join(' · ')}
              .
            </p>
            <ul className="mt-3 grid grid-cols-2 gap-3 sm:grid-cols-4">
              {(['listening', 'reading', 'writing', 'speaking'] as const).map((skill) => (
                <li key={skill} className="rounded-admin-lg border border-admin-border p-3">
                  <p className="text-xs text-admin-fg-muted">{SKILL_LABELS[skill]}</p>
                  <p className="text-xl font-semibold tabular-nums text-admin-fg-default">
                    {status.attemptsBySkill.find((entry) => entry.skill === skill)?.attempts ?? 0}
                  </p>
                </li>
              ))}
            </ul>
          </section>

          <section className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5" aria-labelledby="free-practice-history">
            <h2 id="free-practice-history" className="text-base font-semibold text-admin-fg-default">
              Switch history
            </h2>
            <p className="mt-1 text-xs text-admin-fg-muted">
              Append-only proof of every activation: when it was switched, by whom, which audience it covered and how many accounts it enrolled.
            </p>
            {status.history.length === 0 ? (
              <p className="mt-3 text-sm text-admin-fg-muted">The campaign has not been switched ON yet.</p>
            ) : (
              <div className="mt-3 overflow-x-auto">
                <table className="w-full min-w-[860px] text-left text-sm">
                  <thead>
                    <tr className="border-b border-admin-border text-xs uppercase tracking-wide text-admin-fg-muted">
                      <th className="py-2 pe-3 font-medium">Wave</th>
                      <th className="py-2 pe-3 font-medium">Audience</th>
                      <th className="py-2 pe-3 font-medium">Switched ON (UTC)</th>
                      <th className="py-2 pe-3 font-medium">Switched OFF (UTC)</th>
                      <th className="py-2 pe-3 font-medium">By</th>
                      <th className="py-2 pe-3 font-medium">Cohort enrolled</th>
                      <th className="py-2 pe-3 font-medium">Attempts</th>
                      <th className="py-2 font-medium">Users</th>
                    </tr>
                  </thead>
                  <tbody>
                    {[...status.history].reverse().map((wave) => (
                      <tr key={wave.id} className="border-b border-admin-border/60 align-top">
                        <td className="py-2 pe-3">
                          <span className="font-medium text-admin-fg-default">Wave {wave.sequence}</span>
                          <span className="block break-all text-xs text-admin-fg-muted">{wave.id}</span>
                        </td>
                        <td className="py-2 pe-3">{audienceLabel(wave.audienceMode)}</td>
                        <td className="py-2 pe-3">{formatUtc(wave.activatedAt)}</td>
                        <td className="py-2 pe-3">{wave.deactivatedAt ? formatUtc(wave.deactivatedAt) : 'Still ON'}</td>
                        <td className="py-2 pe-3 break-all text-xs">
                          {wave.activatedBy}
                          {wave.deactivatedBy ? <span className="block text-admin-fg-muted">OFF: {wave.deactivatedBy}</span> : null}
                        </td>
                        <td className="py-2 pe-3 tabular-nums">{wave.audienceMode === 'FIRST_ALL' ? wave.cohortEnrolled : '-'}</td>
                        <td className="py-2 pe-3 tabular-nums">{wave.promoAttempts}</td>
                        <td className="py-2 tabular-nums">{wave.uniqueUsers}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            )}
          </section>

          <section className="rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5" aria-labelledby="free-practice-check">
            <div className="flex flex-wrap items-start justify-between gap-3">
              <div>
                <h2 id="free-practice-check" className="text-base font-semibold text-admin-fg-default">
                  Self-check
                </h2>
                <p className="mt-1 max-w-2xl text-xs text-admin-fg-muted">
                  Runs the brief&apos;s own examples (the 13:27 return, no midnight reset, the 24-hour refresh, the wave audiences, the
                  limit message) through the real rules, then audits the live tables. It writes nothing and runs only when you click.
                  The scenarios that need real attempts on a live account (paper upload, live Speaking, two devices at once) stay manual.
                </p>
              </div>
              <Button
                variant="outline"
                startIcon={<ShieldCheck className="h-4 w-4" aria-hidden="true" />}
                onClick={() => void runCheck()}
                loading={checking}
              >
                Run self-check
              </Button>
            </div>
            {check ? (
              <div className="mt-4 space-y-3">
                <p className="text-sm text-admin-fg-default">
                  <span className="font-semibold">{check.passed} passed</span>
                  {check.failed > 0 ? <span className="font-semibold text-admin-danger">, {check.failed} failed</span> : null}
                  <span className="text-admin-fg-muted"> at {formatUtc(check.generatedAt)}</span>
                </p>
                <ul className="divide-y divide-admin-border/60 text-sm">
                  {check.rows.map((row) => (
                    <li key={row.id} className="flex flex-wrap items-start gap-x-3 gap-y-1 py-2">
                      <Badge variant={row.passed ? 'success' : 'danger'}>{row.passed ? 'PASS' : 'FAIL'}</Badge>
                      <span className="w-10 shrink-0 text-xs text-admin-fg-muted">{row.id}</span>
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

          <p className="text-xs text-admin-fg-muted">Server time {formatUtc(status.serverNowUtc)}.</p>
        </>
      ) : loading ? (
        <p className="text-sm text-admin-fg-muted">Loading the campaign status...</p>
      ) : null}

      <AlertDialog open={confirming !== null} onOpenChange={(open) => !open && !busy && setConfirming(null)}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>{confirmCopy?.title}</AlertDialogTitle>
            <AlertDialogDescription>{confirmCopy?.body}</AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel disabled={busy}>Cancel</AlertDialogCancel>
            <AlertDialogAction
              className={buttonVariants({ variant: confirming === 'off' ? 'destructive' : 'primary' })}
              disabled={busy}
              onClick={(event) => {
                event.preventDefault();
                void applySwitch(confirming === 'on');
              }}
            >
              {confirmCopy?.action}
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </AdminPageShell>
  );
}
