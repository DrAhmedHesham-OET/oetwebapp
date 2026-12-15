'use client';

import { useCallback, useEffect, useState, type FormEvent, type ReactNode } from 'react';
import { Ban, GraduationCap, Search, ShieldCheck } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { InlineAlert } from '@/components/ui/alert';
import {
  addFreePracticeExclusion,
  fetchFreePracticeAccountAudit,
  fetchFreePracticeLedger,
  fetchFreePracticePaidTraining,
  runFreePracticeSelfCheck,
  type FreePracticeAccountAudit,
  type FreePracticeAuditEntry,
  type FreePracticeCampaignDetail,
  type FreePracticeCohort,
  type FreePracticeCommercial,
  type FreePracticeDiagnostics,
  type FreePracticeExclusion,
  type FreePracticeLedgerReport,
  type FreePracticeOverview,
  type FreePracticePaidPackage,
  type FreePracticePaidTrainingReport,
  type FreePracticePolicyView,
  type FreePracticeSelfCheckReport,
  type FreePracticeWave,
} from '@/lib/api/admin-free-practice';
import {
  SKILL_LABELS,
  audienceLabel,
  cohortLabel,
  errorMessage,
  formatBoth,
  formatLocal,
  formatUtc,
  periodLabel,
  stateLabel,
  stateVariant,
} from './format';

const SECTION = 'rounded-admin-lg border border-admin-border bg-admin-bg-surface p-5';
const H2 = 'text-base font-semibold text-admin-fg-default';
const TH = 'py-2 pe-3 font-medium';

function Section({ id, title, hint, children, actions }: { id: string; title: string; hint?: string; children: ReactNode; actions?: ReactNode }) {
  return (
    <section className={SECTION} aria-labelledby={id}>
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 id={id} className={H2}>
            {title}
          </h2>
          {hint ? <p className="mt-1 max-w-3xl text-xs text-admin-fg-muted">{hint}</p> : null}
        </div>
        {actions}
      </div>
      <div className="mt-3">{children}</div>
    </section>
  );
}

// ── Policy: allowance, window, read-only rate card, versions ─────────────────

/** The version new windows of one cohort start under (the newest live policy written for that cohort), or null when it has none. */
function currentFor(policies: FreePracticePolicyView[], cohort: FreePracticeCohort): FreePracticePolicyView | null {
  return policies.find((p) => p.cohort === cohort && p.isCurrent && !p.retired) ?? null;
}

export function PolicyPanel({
  detail,
  overview,
  canWrite,
  onEdit,
  onRollback,
  onRemoveCohort,
}: {
  detail: FreePracticeCampaignDetail;
  overview: FreePracticeOverview;
  canWrite: boolean;
  onEdit: (cohort: FreePracticeCohort) => void;
  onRollback: (version: number) => void;
  onRemoveCohort: (cohort: 'NEW' | 'EXISTING') => void;
}) {
  const fallback = detail.policies.find((p) => p.cohort === 'BOTH' && p.isCurrent) ?? null;
  const rate = fallback?.costs ?? overview.rateCard;
  const locked = detail.campaign.state === 'ended';
  const defaultPeriod = periodLabel(fallback?.period ?? detail.campaign.period, fallback?.windowHours ?? detail.campaign.windowHours);
  const cohortRows = detail.cohorts.cohorts;

  return (
    <Section
      id="free-practice-policy"
      title="Policy: credits per window and rate card"
      hint="One flexible pool shared by Listening, Reading, Writing and Speaking. Each activity costs what it costs on the website. An edit applies to new windows only and is saved as a new version."
      actions={
        canWrite && !locked ? (
          <Button variant="outline" onClick={() => onEdit('BOTH')}>
            Edit the default allowance
          </Button>
        ) : null
      }
    >
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile
          label="Default free practice credits"
          value={fallback?.allowance ?? detail.campaign.allowance}
          hint={`per ${defaultPeriod}, rolling from each learner's first use (version ${detail.campaign.currentPolicyVersion})`}
        />
        <KpiTile label="Listening / Reading" value={`${rate.listening} / ${rate.reading}`} hint="credits per activity (read-only)" />
        <KpiTile label="Writing letter" value={rate.writing} hint="credits (read-only)" />
        <KpiTile label="Speaking card / exam" value={`${rate.speakingCard} / ${rate.speakingExam}`} hint="credits (a two-card exam is reserved whole)" />
      </div>

      <h3 className="mt-5 text-sm font-semibold text-admin-fg-default">Allowance by cohort</h3>
      <p className="mt-1 max-w-3xl text-xs text-admin-fg-muted">{detail.cohorts.rule}</p>
      <p className="mt-1 max-w-3xl text-xs text-admin-fg-muted">
        Different cohorts can have different allowances running at the same time (for example 6 per week for new registrations and 3 per
        month for existing learners). A cohort without a policy of its own uses the campaign default. Each learner counts in one cohort
        only, and their window starts at their own first use.
      </p>
      <ul className="mt-3 grid grid-cols-1 gap-3 lg:grid-cols-2">
        {cohortRows.map((cohort) => {
          const own = currentFor(detail.policies, cohort);
          return (
            <li key={cohort} className="rounded-admin-lg border border-admin-border p-3 text-sm">
              <p className="flex flex-wrap items-center gap-2">
                <span className="font-medium text-admin-fg-default">{cohortLabel(cohort)}</span>
                <Badge variant={own ? 'info' : 'muted'}>{own ? 'Own allowance' : 'Uses the default'}</Badge>
              </p>
              <p className="mt-1 tabular-nums text-admin-fg-default">
                {own ? own.allowance : (fallback?.allowance ?? detail.campaign.allowance)} credits / {own ? periodLabel(own.period, own.windowHours) : defaultPeriod}
              </p>
              {canWrite && !locked ? (
                <div className="mt-2 flex flex-wrap gap-3 text-xs">
                  <button type="button" className="text-admin-primary underline" onClick={() => onEdit(cohort)}>
                    {own ? 'Edit' : 'Set a separate allowance'}
                  </button>
                  {own ? (
                    <button type="button" className="text-[var(--admin-danger-active)] underline" onClick={() => onRemoveCohort(cohort)}>
                      Remove (use the default)
                    </button>
                  ) : null}
                </div>
              ) : null}
            </li>
          );
        })}
      </ul>

      <p className="mt-3 text-xs text-admin-fg-muted">
        Rules: the whole cost must fit (a Letter or Card is never split with a paid wallet; the last unit stays for a one-unit
        activity). Costs follow the website billing prices and are not configured here. Candidates never see any of these numbers.
      </p>
      <p className="mt-2 text-xs text-admin-fg-muted">
        Free Mock Samples: while a campaign covers an account there is no separate free sample, free-sample paper or free-tier window.
        Those items are ordinary practice items that spend their normal credits from this same pool, so nothing is free beside the
        allowance. If the campaign is paused, ended or does not cover an account, that account&apos;s own sample rules apply again. The
        rule can be switched off for an emergency under Settings, All backend tunables (&quot;Free Mock Samples count inside the
        campaign pool&quot;).
      </p>

      <h3 className="mt-5 text-sm font-semibold text-admin-fg-default">Policy versions (immutable)</h3>
      <div className="mt-2 overflow-x-auto">
        <table className="w-full min-w-[900px] text-left text-sm">
          <thead>
            <tr className="border-b border-admin-border text-xs uppercase tracking-wide text-admin-fg-muted">
              <th className={TH}>Version</th>
              <th className={TH}>Applies to</th>
              <th className={TH}>Credits / window</th>
              <th className={TH}>Costs L / R / W / S card / S exam</th>
              <th className={TH}>Effective from</th>
              <th className={TH}>By</th>
              <th className={TH}>Open windows</th>
              <th className="py-2 font-medium">Note</th>
            </tr>
          </thead>
          <tbody>
            {detail.policies.map((p) => (
              <tr key={p.version} className="border-b border-admin-border/60 align-top">
                <td className="py-2 pe-3">
                  <span className="font-medium text-admin-fg-default">v{p.version}</span>
                  {p.isCurrent && !p.retired ? <Badge variant="success" className="ms-2">Current</Badge> : null}
                  {p.retired ? <Badge variant="muted" className="ms-2">Removed</Badge> : null}
                  {p.previousVersion !== null ? <span className="block text-xs text-admin-fg-muted">from v{p.previousVersion}</span> : null}
                </td>
                <td className="py-2 pe-3 text-xs">{cohortLabel(p.cohort)}</td>
                <td className="py-2 pe-3 tabular-nums">
                  {p.allowance} / {periodLabel(p.period, p.windowHours)}
                </td>
                <td className="py-2 pe-3 tabular-nums">
                  {p.costs.listening} / {p.costs.reading} / {p.costs.writing} / {p.costs.speakingCard} / {p.costs.speakingExam}
                </td>
                <td className="py-2 pe-3">{formatBoth(p.effectiveFrom)}</td>
                <td className="py-2 pe-3 text-xs">
                  {p.createdByName}
                  <span className="block text-admin-fg-muted">{p.source}</span>
                </td>
                <td className="py-2 pe-3 tabular-nums">{p.openWindows}</td>
                <td className="py-2 text-xs text-admin-fg-muted">
                  {p.reason ?? '-'}
                  {canWrite && !locked && !(p.isCurrent && !p.retired) ? (
                    <button type="button" className="mt-1 block text-admin-primary underline" onClick={() => onRollback(p.version)}>
                      Roll back to this version
                    </button>
                  ) : null}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </Section>
  );
}

// ── Blocked learners (per-account exclusion) ─────────────────────────────────

export function ExclusionsPanel({
  detail,
  canWrite,
  onChanged,
  onRemove,
}: {
  detail: FreePracticeCampaignDetail;
  canWrite: boolean;
  onChanged: (next: FreePracticeCampaignDetail, message: string) => void;
  onRemove: (exclusion: FreePracticeExclusion) => void;
}) {
  const [identifier, setIdentifier] = useState('');
  const [note, setNote] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const locked = detail.campaign.state === 'ended';

  const add = async (event: FormEvent) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const next = await addFreePracticeExclusion(detail.campaign.id, identifier.trim(), note.trim() || null);
      setIdentifier('');
      setNote('');
      onChanged(next, 'The learner is blocked from this campaign. They can still sign in and use everything they have paid for.');
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The learner could not be blocked.'));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Section
      id="free-practice-exclusions"
      title="Blocked learners"
      hint="A blocked learner gets no free practice from THIS campaign, from the moment you add them. They can still sign in and use normal and paid features, their past usage is kept, and nothing is sent to them. Remove the block and they can use the campaign again at once."
    >
      {canWrite && !locked ? (
        <form className="flex flex-wrap items-end gap-3" onSubmit={(event) => void add(event)}>
          <Input
            label="Learner email or account id"
            value={identifier}
            onChange={(event) => setIdentifier(event.target.value)}
            wrapperClassName="min-w-[16rem] flex-1"
          />
          <Input
            label="Note (optional)"
            value={note}
            onChange={(event) => setNote(event.target.value)}
            maxLength={400}
            wrapperClassName="min-w-[16rem] flex-1"
          />
          <Button type="submit" variant="outline" startIcon={<Ban className="h-4 w-4" aria-hidden="true" />} loading={busy} disabled={identifier.trim().length < 3}>
            Block from free practice
          </Button>
        </form>
      ) : null}
      {error ? <div className="mt-3"><InlineAlert variant="error">{error}</InlineAlert></div> : null}

      {detail.exclusions.length === 0 ? (
        <p className="mt-3 text-sm text-admin-fg-muted">No learner is blocked from this campaign.</p>
      ) : (
        <div className="mt-3 overflow-x-auto">
          <table className="w-full min-w-[640px] text-left text-sm">
            <thead>
              <tr className="border-b border-admin-border text-xs uppercase tracking-wide text-admin-fg-muted">
                <th className={TH}>Learner</th>
                <th className={TH}>Note</th>
                <th className={TH}>Blocked</th>
                <th className="py-2 font-medium">&nbsp;</th>
              </tr>
            </thead>
            <tbody>
              {detail.exclusions.map((row) => (
                <tr key={row.userId} className="border-b border-admin-border/60 align-top">
                  <td className="py-2 pe-3">
                    <span className="block break-all font-medium text-admin-fg-default">{row.email ?? row.userId}</span>
                    {row.email ? <span className="block break-all text-xs text-admin-fg-muted">{row.userId}</span> : null}
                  </td>
                  <td className="py-2 pe-3 text-xs text-admin-fg-muted">{row.note ?? '-'}</td>
                  <td className="py-2 pe-3 text-xs">
                    {formatBoth(row.addedAt)}
                    <span className="block text-admin-fg-muted">by {row.addedByName}</span>
                  </td>
                  <td className="py-2 text-xs">
                    {canWrite ? (
                      <button type="button" className="text-admin-primary underline" onClick={() => onRemove(row)}>
                        Remove block
                      </button>
                    ) : null}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Section>
  );
}

// ── Paid training (learners who already hold a paid package are not covered) ──

const PAID_PAGE = 25;

function PackageRows({ packages }: { packages: FreePracticePaidPackage[] }) {
  return (
    <div className="mt-2 overflow-x-auto">
      <table className="w-full min-w-[720px] text-left text-sm">
        <thead>
          <tr className="border-b border-admin-border text-xs uppercase tracking-wide text-admin-fg-muted">
            <th className={TH}>Package</th>
            <th className={TH}>Type</th>
            <th className={TH}>Holding one now</th>
            <th className="py-2 font-medium">Why</th>
          </tr>
        </thead>
        <tbody>
          {packages.map((p) => (
            <tr key={`${p.kind}:${p.code}`} className="border-b border-admin-border/60 align-top">
              <td className="py-2 pe-3">
                <span className="block font-medium text-admin-fg-default">{p.name}</span>
                <span className="block break-all text-xs text-admin-fg-muted">
                  {p.code}
                  {p.visible ? '' : ` · ${p.status.toLowerCase()}`}
                </span>
              </td>
              <td className="py-2 pe-3 text-xs">
                {p.kind === 'course' ? 'Course' : 'Add-on'}
                {p.category ? <span className="block text-admin-fg-muted">{p.category}</span> : null}
              </td>
              <td className="py-2 pe-3 tabular-nums">{p.activeHolders ?? '-'}</td>
              <td className="py-2 text-xs text-admin-fg-muted">
                {p.why}
                {p.confirmWithOwner ? <Badge variant="warning" className="ms-2">Confirm</Badge> : null}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

export function PaidTrainingPanel() {
  const [report, setReport] = useState<FreePracticePaidTrainingReport | null>(null);
  const [search, setSearch] = useState('');
  const [appliedSearch, setAppliedSearch] = useState('');
  const [skip, setSkip] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async (term: string, offset: number) => {
    setLoading(true);
    setError(null);
    try {
      setReport(await fetchFreePracticePaidTraining(term, offset, PAID_PAGE));
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The paid-training list could not be loaded.'));
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void load(appliedSearch, skip);
  }, [load, appliedSearch, skip]);

  const counted = report?.packages.filter((p) => p.counts) ?? [];
  const notCounted = report?.packages.filter((p) => !p.counts) ?? [];
  const toConfirm = report?.packages.filter((p) => p.confirmWithOwner).length ?? 0;
  const total = report?.totalLearners ?? 0;
  const from = total === 0 ? 0 : skip + 1;
  const to = Math.min(skip + PAID_PAGE, total);

  return (
    <Section
      id="free-practice-paid-training"
      title="Paid training"
      hint={report?.rule ?? 'A learner who already holds a paid package is not covered by free practice.'}
      actions={<GraduationCap className="h-5 w-5 text-admin-fg-muted" aria-hidden="true" />}
    >
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {report ? (
        <div className="space-y-5">
          <div className="grid gap-3 sm:grid-cols-3">
            <KpiTile label="Learners kept out by paid training" value={String(report.totalLearners)} />
            <KpiTile label="Packages that count" value={String(counted.length)} />
            <KpiTile label="Packages to confirm with the owner" value={String(toConfirm)} />
          </div>

          <div>
            <h3 className="text-sm font-semibold text-admin-fg-default">Who is kept out, and why</h3>
            <form
              className="mt-2 flex flex-wrap items-end gap-3"
              onSubmit={(event) => {
                event.preventDefault();
                setSkip(0);
                setAppliedSearch(search.trim());
              }}
            >
              <Input label="Search by email or account id" value={search} onChange={(event) => setSearch(event.target.value)} wrapperClassName="max-w-md" />
              <Button type="submit" variant="outline" startIcon={<Search className="h-4 w-4" aria-hidden="true" />} loading={loading}>
                Search
              </Button>
            </form>
            {report.learners.length === 0 ? (
              <p className="mt-3 text-sm text-admin-fg-muted">
                {appliedSearch ? 'No excluded learner matches that search.' : 'No learner currently holds a paid package.'}
              </p>
            ) : (
              <div className="mt-3 overflow-x-auto">
                <table className="w-full min-w-[680px] text-left text-sm">
                  <thead>
                    <tr className="border-b border-admin-border text-xs uppercase tracking-wide text-admin-fg-muted">
                      <th className={TH}>Learner</th>
                      <th className={TH}>Why</th>
                      <th className="py-2 font-medium">Free practice returns</th>
                    </tr>
                  </thead>
                  <tbody>
                    {report.learners.map((row) => (
                      <tr key={row.userId} className="border-b border-admin-border/60 align-top">
                        <td className="py-2 pe-3">
                          <span className="block break-all font-medium text-admin-fg-default">{row.email ?? row.userId}</span>
                          {row.email ? <span className="block break-all text-xs text-admin-fg-muted">{row.userId}</span> : null}
                        </td>
                        <td className="py-2 pe-3 text-xs">
                          {row.reasons.map((reason) => (
                            <span key={reason} className="block">
                              {reason}
                            </span>
                          ))}
                        </td>
                        <td className="py-2 text-xs">
                          {row.eligibleFrom ? `from the next window after ${formatBoth(row.eligibleFrom)}` : 'no end date yet'}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                <div className="mt-2 flex items-center justify-between text-xs text-admin-fg-muted">
                  <span>
                    {from}-{to} of {total}
                  </span>
                  <span className="space-x-3">
                    <button type="button" className="text-admin-primary underline disabled:opacity-40" disabled={skip === 0 || loading} onClick={() => setSkip(Math.max(0, skip - PAID_PAGE))}>
                      Previous
                    </button>
                    <button type="button" className="text-admin-primary underline disabled:opacity-40" disabled={to >= total || loading} onClick={() => setSkip(skip + PAID_PAGE)}>
                      Next
                    </button>
                  </span>
                </div>
              </div>
            )}
          </div>

          <div>
            <h3 className="text-sm font-semibold text-admin-fg-default">Packages that count as paid training ({counted.length})</h3>
            <PackageRows packages={counted} />
          </div>
          <details>
            <summary className="cursor-pointer text-sm font-semibold text-admin-fg-default">Packages that do not count ({notCounted.length})</summary>
            <PackageRows packages={notCounted} />
          </details>
        </div>
      ) : loading ? (
        <p className="text-sm text-admin-fg-muted">Loading...</p>
      ) : null}
    </Section>
  );
}

// ── Diagnostics ───────────────────────────────────────────────────────────────

export function DiagnosticsPanel({ diag }: { diag: FreePracticeDiagnostics }) {
  const units = (source: string) => diag.byFunding.find((f) => f.source === source);
  return (
    <Section
      id="free-practice-diagnostics"
      title="Campaign diagnostics"
      hint="What the campaign charged: units are the weighted credits (Listening and Reading 1, Letter and Card 2), not attempt rows."
    >
      {diag.alertTriggered ? (
        <InlineAlert variant="warning">
          Writing and Speaking free credits in the last 24 hours reached {diag.writingSpeakingUnitsLast24h} (alert threshold{' '}
          {diag.alertThresholdUnits}). This only warns: it never changes anyone&apos;s credits.
        </InlineAlert>
      ) : null}
      <div className="mt-2 grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile label="Unique users" value={diag.uniqueUsers} hint="used free practice" />
        <KpiTile label="Enrolments" value={diag.totalEnrolments} hint="accounts in this campaign" />
        <KpiTile label="Open windows" value={diag.openWindows} hint="accounts mid-window" />
        <KpiTile label="Active cooldowns" value={diag.activeCooldowns} hint="waiting for free practice to return" />
        <KpiTile label="Earliest return" value={formatLocal(diag.earliestCooldownEnd)} hint={formatUtc(diag.earliestCooldownEnd)} />
        <KpiTile label="Latest return" value={formatLocal(diag.latestCooldownEnd)} hint={formatUtc(diag.latestCooldownEnd)} />
        <KpiTile label="Attempts given back" value={diag.reversedAttempts} hint="start failed before it was usable" />
        <KpiTile label="Credits given back" value={diag.releasedUnits} hint="exactly what each was charged" />
      </div>

      <p className="mt-4 text-xs text-admin-fg-muted">
        Every attempt by what paid for it: promo {units('PROMO')?.attempts ?? 0} ({units('PROMO')?.units ?? 0} credits) · paid{' '}
        {units('PAID')?.attempts ?? 0} · permanent free {units('PERMANENT_FREE')?.attempts ?? 0}.
      </p>
      <ul className="mt-3 grid grid-cols-2 gap-3 sm:grid-cols-4">
        {(['listening', 'reading', 'writing', 'speaking'] as const).map((skill) => {
          const row = diag.bySkill.find((s) => s.skill === skill);
          return (
            <li key={skill} className="rounded-admin-lg border border-admin-border p-3">
              <p className="text-xs text-admin-fg-muted">{SKILL_LABELS[skill]}</p>
              <p className="text-xl font-semibold tabular-nums text-admin-fg-default">{row?.units ?? 0}</p>
              <p className="text-xs text-admin-fg-muted">credits in {row?.attempts ?? 0} attempts</p>
            </li>
          );
        })}
      </ul>

      {diag.byDay.length > 0 ? (
        <div className="mt-4 overflow-x-auto">
          <table className="w-full min-w-[560px] text-left text-sm">
            <thead>
              <tr className="border-b border-admin-border text-xs uppercase tracking-wide text-admin-fg-muted">
                <th className={TH}>Day (UTC)</th>
                <th className={TH}>Listening</th>
                <th className={TH}>Reading</th>
                <th className={TH}>Writing</th>
                <th className={TH}>Speaking</th>
                <th className="py-2 font-medium">Attempts</th>
              </tr>
            </thead>
            <tbody>
              {[...diag.byDay].reverse().map((day) => (
                <tr key={day.day} className="border-b border-admin-border/60 tabular-nums">
                  <td className="py-2 pe-3">{day.day}</td>
                  <td className="py-2 pe-3">{day.listening}</td>
                  <td className="py-2 pe-3">{day.reading}</td>
                  <td className="py-2 pe-3">{day.writing}</td>
                  <td className="py-2 pe-3">{day.speaking}</td>
                  <td className="py-2">{day.attempts}</td>
                </tr>
              ))}
            </tbody>
          </table>
          <p className="mt-1 text-xs text-admin-fg-muted">Credits charged per day and skill, last 31 days.</p>
        </div>
      ) : null}
    </Section>
  );
}

// ── Commercial ────────────────────────────────────────────────────────────────

export function CommercialPanel({ commercial }: { commercial: FreePracticeCommercial }) {
  return (
    <Section
      id="free-practice-commercial"
      title="Commercial diagnostics"
      hint="Aggregated for owner review. Impressions and clicks are the limit state and its package button; checkouts and purchases are counted for accounts that saw it, after they first saw it. AI cost is an estimate for accounts that used the campaign."
    >
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile label="Limit state shown" value={commercial.impressions} hint={`${commercial.impressionUsers} users, ${commercial.repeatUsers} on 2+ days`} />
        <KpiTile label="Package button clicks" value={commercial.clicks} hint={`${commercial.clickUsers} users`} />
        <KpiTile label="Checkout after limit" value={commercial.checkoutStarts} hint="users who started a payment" />
        <KpiTile label="Purchases after limit" value={commercial.purchasers} hint="users with a completed payment" />
        <KpiTile
          label="Revenue after limit"
          value={commercial.revenue.length === 0 ? '-' : commercial.revenue.map((r) => `${r.currency} ${r.amount.toFixed(2)}`).join(', ')}
          hint="completed payments"
        />
        <KpiTile label="AI cost estimate" value={`USD ${commercial.aiCostUsd.toFixed(2)}`} hint="all features, accounts that used the campaign" />
        <KpiTile label="Of which Writing + Speaking" value={`USD ${commercial.aiCostWritingSpeakingUsd.toFixed(2)}`} hint="the AI-marked skills" />
      </div>
    </Section>
  );
}

// ── Waves ─────────────────────────────────────────────────────────────────────

export function WavesPanel({ waves }: { waves: FreePracticeWave[] }) {
  return (
    <Section
      id="free-practice-waves"
      title="Activations (waves)"
      hint="Append-only proof of every activation: when, by whom, which audience and how many accounts it enrolled. A pause or resume never adds a wave and never changes the cohort."
    >
      {waves.length === 0 ? (
        <p className="text-sm text-admin-fg-muted">This campaign has not been activated yet.</p>
      ) : (
        <div className="overflow-x-auto">
          <table className="w-full min-w-[860px] text-left text-sm">
            <thead>
              <tr className="border-b border-admin-border text-xs uppercase tracking-wide text-admin-fg-muted">
                <th className={TH}>Wave</th>
                <th className={TH}>Audience</th>
                <th className={TH}>Activated</th>
                <th className={TH}>Closed</th>
                <th className={TH}>By</th>
                <th className={TH}>Cohort enrolled</th>
                <th className={TH}>Attempts</th>
                <th className="py-2 font-medium">Users</th>
              </tr>
            </thead>
            <tbody>
              {[...waves].reverse().map((wave) => (
                <tr key={wave.id} className="border-b border-admin-border/60 align-top">
                  <td className="py-2 pe-3">
                    <span className="font-medium text-admin-fg-default">Wave {wave.sequence}</span>
                    <span className="block break-all text-xs text-admin-fg-muted">{wave.id}</span>
                  </td>
                  <td className="py-2 pe-3">{audienceLabel(wave.audienceMode)}</td>
                  <td className="py-2 pe-3">{formatBoth(wave.activatedAt)}</td>
                  <td className="py-2 pe-3">{wave.deactivatedAt ? formatBoth(wave.deactivatedAt) : 'Still open'}</td>
                  <td className="py-2 pe-3 break-all text-xs">
                    {wave.activatedBy}
                    {wave.deactivatedBy ? <span className="block text-admin-fg-muted">closed: {wave.deactivatedBy}</span> : null}
                  </td>
                  <td className="py-2 pe-3 tabular-nums">{wave.cohortEnrolled}</td>
                  <td className="py-2 pe-3 tabular-nums">{wave.promoAttempts}</td>
                  <td className="py-2 tabular-nums">{wave.uniqueUsers}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Section>
  );
}

// ── Audit trail ───────────────────────────────────────────────────────────────

export function AuditPanel({ audit }: { audit: FreePracticeAuditEntry[] }) {
  return (
    <Section id="free-practice-audit" title="Audit trail" hint="Every change, with who made it and what it was before and after. Immutable.">
      {audit.length === 0 ? (
        <p className="text-sm text-admin-fg-muted">Nothing recorded yet.</p>
      ) : (
        <ul className="divide-y divide-admin-border/60 text-sm">
          {audit.map((entry, index) => (
            <li key={`${entry.at}-${index}`} className="py-2">
              <p className="text-admin-fg-default">
                <span className="font-medium">{entry.action.replace(/^FreePractice/, '')}</span>
                <span className="text-admin-fg-muted"> · {entry.actor} · {formatBoth(entry.at)}</span>
              </p>
              {entry.details ? <p className="mt-0.5 break-words font-mono text-2xs text-admin-fg-muted">{entry.details}</p> : null}
            </li>
          ))}
        </ul>
      )}
    </Section>
  );
}

// ── Ledger reconciliation ─────────────────────────────────────────────────────

export function LedgerPanel({ campaignId }: { campaignId: string }) {
  const [report, setReport] = useState<FreePracticeLedgerReport | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const run = async () => {
    setLoading(true);
    setError(null);
    try {
      setReport(await fetchFreePracticeLedger(campaignId));
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The ledger could not be reconciled.'));
    } finally {
      setLoading(false);
    }
  };

  return (
    <Section
      id="free-practice-ledger"
      title="Ledger and window reconciliation"
      hint="The credits the campaign charged per skill and policy version, and whether every open window holds exactly the credits of its ledger rows."
      actions={
        <Button variant="outline" onClick={() => void run()} loading={loading}>
          Reconcile
        </Button>
      }
    >
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {report ? (
        <div className="space-y-3">
          <p className="text-sm text-admin-fg-default">
            {report.windowsChecked} open window(s) checked,{' '}
            <span className={report.windowsMismatched === 0 ? 'font-semibold' : 'font-semibold text-[var(--admin-danger-active)]'}>
              {report.windowsMismatched} mismatched
            </span>
            .
          </p>
          <div className="max-w-xl overflow-x-auto">
          <table className="w-full text-left text-sm">
            <thead>
              <tr className="border-b border-admin-border text-xs uppercase tracking-wide text-admin-fg-muted">
                <th className={TH}>Skill</th>
                <th className={TH}>Policy</th>
                <th className={TH}>Attempts</th>
                <th className="py-2 font-medium">Credits charged</th>
              </tr>
            </thead>
            <tbody>
              {report.rows.map((row) => (
                <tr key={`${row.skill}-${row.policyVersion}`} className="border-b border-admin-border/60 tabular-nums">
                  <td className="py-2 pe-3">{SKILL_LABELS[row.skill] ?? row.skill}</td>
                  <td className="py-2 pe-3">v{row.policyVersion}</td>
                  <td className="py-2 pe-3">{row.attempts}</td>
                  <td className="py-2">{row.units}</td>
                </tr>
              ))}
            </tbody>
          </table>
          </div>
          {report.mismatches.map((m) => (
            <p key={m.windowId} className="text-xs text-[var(--admin-danger-active)]">
              Window {m.windowId}: holds {m.windowUnits}, ledger {m.ledgerUnits} (policy v{m.policyVersion}).
            </p>
          ))}
        </div>
      ) : null}
    </Section>
  );
}

// ── Per-account support audit ─────────────────────────────────────────────────

export function AccountAuditPanel() {
  const [query, setQuery] = useState('');
  const [audit, setAudit] = useState<FreePracticeAccountAudit | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const search = async (event: FormEvent) => {
    event.preventDefault();
    setLoading(true);
    setError(null);
    setAudit(null);
    try {
      setAudit(await fetchFreePracticeAccountAudit(query));
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The account could not be found.'));
    } finally {
      setLoading(false);
    }
  };

  return (
    <Section
      id="free-practice-account"
      title="Account support audit"
      hint="Read-only: one learner's windows and ledger (attempt time, activity, cost, outcome, next eligible time). Candidates never see this."
    >
      <form className="flex flex-wrap items-end gap-3" onSubmit={(event) => void search(event)}>
        <Input
          label="Account id or email"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          wrapperClassName="max-w-md"
        />
        <Button type="submit" variant="outline" startIcon={<Search className="h-4 w-4" aria-hidden="true" />} loading={loading} disabled={query.trim().length < 3}>
          Look up
        </Button>
      </form>
      {error ? <div className="mt-3"><InlineAlert variant="error">{error}</InlineAlert></div> : null}
      {audit ? (
        <div className="mt-4 space-y-4">
          <p className="text-sm text-admin-fg-default">
            {audit.email ?? audit.userId} · registered {formatBoth(audit.createdAt)}
            {audit.isLearner ? '' : ' · not a learner account (never eligible)'}
          </p>
          {audit.paidTraining.length > 0 ? (
            <p className="text-sm text-admin-fg-default">
              Paid training: {audit.paidTraining.join('; ')}. Not covered by free practice unless a window opened earlier is still running; paid access is never affected.
            </p>
          ) : null}
          {audit.campaigns.length === 0 ? <p className="text-sm text-admin-fg-muted">This account has no free practice record.</p> : null}
          {audit.campaigns.map((c) => (
            <div key={c.campaignId} className="rounded-admin-lg border border-admin-border p-3 text-sm">
              <p className="font-medium text-admin-fg-default">
                {c.name} <Badge variant={stateVariant(c.state)}>{stateLabel(c.state)}</Badge>
                <span className="ms-2 text-xs text-admin-fg-muted">
                  {c.eligible ? 'in the audience' : 'not in the audience'} · {c.enrolled ? 'enrolled' : 'not enrolled'}
                  {c.cohort ? ` · ${cohortLabel(c.cohort).toLowerCase()}` : ''}
                  {c.windowPeriod ? ` · ${periodLabel(c.windowPeriod)} window` : ''}
                </span>
                {c.excluded ? <Badge variant="danger" className="ms-2">Blocked from free practice</Badge> : null}
                {c.paidTrainingExcluded ? <Badge variant="warning" className="ms-2">Holds paid training: not covered</Badge> : null}
              </p>
              {c.windowStartedAt ? (
                <p className="mt-1 text-xs text-admin-fg-muted">
                  Window opened {formatBoth(c.windowStartedAt)} (policy v{c.windowPolicyVersion}): {c.windowUsedUnits} of {c.windowAllowance} credits used,{' '}
                  {c.windowRemaining} left.{' '}
                  {c.nextEligibleAt ? `Free practice returns ${formatBoth(c.nextEligibleAt)}.` : 'Free practice is available now.'}
                </p>
              ) : null}
              {c.ledger.length > 0 ? (
                <div className="mt-2 overflow-x-auto">
                  <table className="w-full min-w-[640px] text-left text-xs">
                    <thead>
                      <tr className="border-b border-admin-border uppercase tracking-wide text-admin-fg-muted">
                        <th className={TH}>When</th>
                        <th className={TH}>Activity</th>
                        <th className={TH}>Funding</th>
                        <th className={TH}>Credits</th>
                        <th className="py-2 font-medium">Outcome</th>
                      </tr>
                    </thead>
                    <tbody>
                      {c.ledger.map((row) => (
                        <tr key={row.attemptKey} className="border-b border-admin-border/60">
                          <td className="py-1.5 pe-3">{formatBoth(row.at)}</td>
                          <td className="py-1.5 pe-3">
                            {SKILL_LABELS[row.skill] ?? row.skill} · {row.mode}
                          </td>
                          <td className="py-1.5 pe-3">{row.funding === 'PERMANENT_FREE' ? 'permanent free' : row.funding.toLowerCase()}</td>
                          <td className="py-1.5 pe-3 tabular-nums">{row.units}</td>
                          <td className="py-1.5">
                            {row.outcome}
                            {row.reason ? ` (${row.reason})` : ''} · v{row.policyVersion}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              ) : null}
            </div>
          ))}
        </div>
      ) : null}
    </Section>
  );
}

// ── Self-check ────────────────────────────────────────────────────────────────

export function SelfCheckPanel() {
  const [check, setCheck] = useState<FreePracticeSelfCheckReport | null>(null);
  const [checking, setChecking] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const run = async () => {
    setChecking(true);
    setError(null);
    try {
      setCheck(await runFreePracticeSelfCheck());
    } catch (err) {
      console.error(err);
      setError(errorMessage(err, 'The self-check could not be run.'));
    } finally {
      setChecking(false);
    }
  };

  return (
    <Section
      id="free-practice-check"
      title="Self-check"
      hint="Runs the briefs' own examples (W01-W12, AUD-01 to AUD-08, the 13:27 return, no midnight reset, the limit message, and the 5 Dec 2026 rows P01-P04 day / week / month windows and local time, C01-C02 cohorts, X01 blocked learners, and the 7 Dec 2026 rows P05-P07 six usable credits, no drift on a refusal, and a stored return time corrected to first use) through the real rules, then audits the live tables (D01-D11). It writes nothing and runs only when you click. Scenarios that need real attempts on a live account (two devices at once, paper upload, live Speaking) stay manual."
      actions={
        <Button variant="outline" startIcon={<ShieldCheck className="h-4 w-4" aria-hidden="true" />} onClick={() => void run()} loading={checking}>
          Run self-check
        </Button>
      }
    >
      {error ? <InlineAlert variant="error">{error}</InlineAlert> : null}
      {check ? (
        <div className="space-y-3">
          <p className="text-sm text-admin-fg-default">
            <span className="font-semibold">{check.passed} passed</span>
            {check.failed > 0 ? <span className="font-semibold text-[var(--admin-danger-active)]">, {check.failed} failed</span> : null}
            <span className="text-admin-fg-muted"> at {formatUtc(check.generatedAt)}</span>
          </p>
          <ul className="divide-y divide-admin-border/60 text-sm">
            {check.rows.map((row) => (
              <li key={row.id} className="flex flex-wrap items-start gap-x-3 gap-y-1 py-2">
                <Badge variant={row.passed ? 'success' : 'danger'}>{row.passed ? 'PASS' : 'FAIL'}</Badge>
                <span className="w-14 shrink-0 text-xs text-admin-fg-muted">{row.id}</span>
                <span className="min-w-0 flex-1">
                  <span className="block text-admin-fg-default">{row.scenario}</span>
                  <span className="block break-words text-xs text-admin-fg-muted">{row.detail}</span>
                </span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}
    </Section>
  );
}
