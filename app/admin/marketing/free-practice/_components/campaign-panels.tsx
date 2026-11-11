'use client';

import { useState, type FormEvent, type ReactNode } from 'react';
import { Search, ShieldCheck } from 'lucide-react';

import { Badge } from '@/components/admin/ui/badge';
import { Button } from '@/components/admin/ui/button';
import { Input } from '@/components/admin/ui/input';
import { KpiTile } from '@/components/admin/ui/kpi-tile';
import { InlineAlert } from '@/components/ui/alert';
import {
  fetchFreePracticeAccountAudit,
  fetchFreePracticeLedger,
  runFreePracticeSelfCheck,
  type FreePracticeAccountAudit,
  type FreePracticeAuditEntry,
  type FreePracticeCampaignDetail,
  type FreePracticeCommercial,
  type FreePracticeDiagnostics,
  type FreePracticeLedgerReport,
  type FreePracticeOverview,
  type FreePracticeSelfCheckReport,
  type FreePracticeWave,
} from '@/lib/api/admin-free-practice';
import { SKILL_LABELS, audienceLabel, errorMessage, formatBoth, formatLocal, formatUtc, stateLabel, stateVariant } from './format';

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

export function PolicyPanel({
  detail,
  overview,
  canWrite,
  onEdit,
  onRollback,
}: {
  detail: FreePracticeCampaignDetail;
  overview: FreePracticeOverview;
  canWrite: boolean;
  onEdit: () => void;
  onRollback: (version: number) => void;
}) {
  const current = detail.policies.find((p) => p.isCurrent);
  const rate = current?.costs ?? overview.rateCard;
  const locked = detail.campaign.state === 'ended';

  return (
    <Section
      id="free-practice-policy"
      title="Policy: credits per window and rate card"
      hint="One flexible pool shared by Listening, Reading, Writing and Speaking. Each activity costs what it costs on the website. An edit applies to new windows only and is saved as a new version."
      actions={
        canWrite && !locked ? (
          <Button variant="outline" onClick={onEdit}>
            Edit the allowance
          </Button>
        ) : null
      }
    >
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
        <KpiTile label="Free practice credits" value={current?.allowance ?? detail.campaign.allowance} hint={`per ${current?.windowHours ?? detail.campaign.windowHours}-hour window (version ${detail.campaign.currentPolicyVersion})`} />
        <KpiTile label="Listening / Reading" value={`${rate.listening} / ${rate.reading}`} hint="credits per activity (read-only)" />
        <KpiTile label="Writing letter" value={rate.writing} hint="credits (read-only)" />
        <KpiTile label="Speaking card / exam" value={`${rate.speakingCard} / ${rate.speakingExam}`} hint="credits (a two-card exam is reserved whole)" />
      </div>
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
        <table className="w-full min-w-[820px] text-left text-sm">
          <thead>
            <tr className="border-b border-admin-border text-xs uppercase tracking-wide text-admin-fg-muted">
              <th className={TH}>Version</th>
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
                  {p.isCurrent ? <Badge variant="success" className="ms-2">Current</Badge> : null}
                  {p.previousVersion !== null ? <span className="block text-xs text-admin-fg-muted">from v{p.previousVersion}</span> : null}
                </td>
                <td className="py-2 pe-3 tabular-nums">
                  {p.allowance} / {p.windowHours} h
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
                  {canWrite && !locked && !p.isCurrent ? (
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
              {entry.details ? <p className="mt-0.5 break-words font-mono text-[11px] text-admin-fg-muted">{entry.details}</p> : null}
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
            <span className={report.windowsMismatched === 0 ? 'font-semibold' : 'font-semibold text-admin-danger'}>
              {report.windowsMismatched} mismatched
            </span>
            .
          </p>
          <table className="w-full max-w-xl text-left text-sm">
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
          {report.mismatches.map((m) => (
            <p key={m.windowId} className="text-xs text-admin-danger">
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
          {audit.campaigns.length === 0 ? <p className="text-sm text-admin-fg-muted">This account has no free practice record.</p> : null}
          {audit.campaigns.map((c) => (
            <div key={c.campaignId} className="rounded-admin-lg border border-admin-border p-3 text-sm">
              <p className="font-medium text-admin-fg-default">
                {c.name} <Badge variant={stateVariant(c.state)}>{stateLabel(c.state)}</Badge>
                <span className="ms-2 text-xs text-admin-fg-muted">
                  {c.eligible ? 'in the audience' : 'not in the audience'} · {c.enrolled ? 'enrolled' : 'not enrolled'}
                </span>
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
      hint="Runs the briefs' own examples (W01-W12, AUD-01 to AUD-08, the 13:27 return, no midnight reset, the limit message) through the real rules, then audits the live tables (D01-D08). It writes nothing and runs only when you click. Scenarios that need real attempts on a live account (two devices at once, paper upload, live Speaking) stay manual."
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
            {check.failed > 0 ? <span className="font-semibold text-admin-danger">, {check.failed} failed</span> : null}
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
