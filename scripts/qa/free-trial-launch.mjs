#!/usr/bin/env node
// Owner brief 9 Dec 2026, "One-Time Free Trial: Final implementation and immediate launch instructions", release checklist.
// Manual dispatch only (phases `free-trial-*` of the report-30nov-qa workflow, stored admin login), never a trigger.
//   free-trial-inspect  READ-ONLY readiness evidence: control state, 600 / 100-100-200-200 / 6-6-4-4 configuration, every limit and
//                       cap OFF, the readiness checks (including the honest IP-key state), the weekly campaign, the catalogue
//                       by profession and skill, the 84-vs-158 reconciliation numbers, and the server self-check (writes nothing).
//   free-trial-policy   saves the Strict eligibility policy as a NEW version with a reason (the brief's step 1). It is a no-op
//                       when Strict is already the saved preset. It never switches the trial, a limit or a cap on.
// This script never turns the trial on, never changes a limit, cap or switch, never creates a learner and calls no AI provider.
// It prints counts, ids and statuses only: no e-mail address, token, learner name or letter text.
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const PHASES = new Set((process.env.QA_PHASES || '').split(',').map((s) => s.trim()).filter(Boolean));
const BASE = '/v1/admin/free-practice/trial';
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, commit: process.env.GITHUB_SHA, phases: [...PHASES], checks: [], data: {} };

function check(ref, name, status, detail = '') {
  const value = typeof status === 'boolean' ? (status ? 'PASS' : 'FAIL') : status;
  report.checks.push({ ref, name, status: value, detail });
  console.log(`${value}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}
const safe = (error) => String(error?.message ?? error).replace(/[\w.+-]+@[\w.-]+/g, '[email]').slice(0, 300);
const SKILLS = ['listening', 'reading', 'writing', 'speaking'];

async function inspect(admin) {
  const overview = await admin.get(BASE);
  report.data.overview = {
    master: overview.master, mode: overview.mode, effectiveMode: overview.effectiveMode, live: overview.live,
    policy: overview.policy, counts: overview.counts, weeklyCampaign: overview.weeklyCampaign,
  };
  check('R1', 'the trial is not live yet (master OFF)', overview.live === false && overview.master === false,
    `master ${overview.master}, mode ${overview.mode}, effective ${overview.effectiveMode}`);
  check('R2', 'allocation is 600 credits', overview.config.allocation === 600, String(overview.config.allocation));
  const costs = overview.config.costs;
  check('R3', 'costs are Listening 100, Reading 100, Writing 200, Speaking 200',
    costs.listening === 100 && costs.reading === 100 && costs.writing === 200 && costs.speaking === 200, JSON.stringify(costs));
  const max = overview.config.catalogMax;
  check('R4', 'catalogue limits are Listening 6, Reading 6, Writing 4, Speaking 4',
    max.listening === 6 && max.reading === 6 && max.writing === 4 && max.speaking === 4, JSON.stringify(max));
  check('R5', 'verified email, disposable-mail block, device review and VPN restriction are switched on',
    overview.config.requireVerifiedEmail && overview.config.blockDisposableEmail && overview.config.deviceReview && overview.config.vpnRestriction,
    JSON.stringify({ email: overview.config.requireVerifiedEmail, disposable: overview.config.blockDisposableEmail, device: overview.config.deviceReview, vpn: overview.config.vpnRestriction }));
  check('R6', 'upgrade destination is /subscriptions', String(overview.config.upgradeUrl ?? '').includes('/subscriptions'), String(overview.config.upgradeUrl));
  const weekly = overview.weeklyCampaign;
  check('R7', 'no weekly campaign is active (they stay paused while the trial is the offer)', !weekly || weekly.state !== 'active',
    weekly ? `${weekly.name}: ${weekly.state}` : 'none');

  const costsView = await admin.get(`${BASE}/costs`);
  report.data.costs = { switches: costsView.switches, periods: costsView.periods.map((p) => ({ scope: p.scope, usageLimitsEnabled: p.usageLimitsEnabled, capEnabled: p.capEnabled, capUsd: p.capUsd })), timeZone: costsView.timeZone };
  const everyOff = costsView.periods.every((p) => !p.usageLimitsEnabled && !p.capEnabled);
  check('C1', 'daily and monthly usage limits and spend caps are all OFF', everyOff, costsView.periods.map((p) => `${p.scope}: limits ${p.usageLimitsEnabled ? 'ON' : 'off'}, cap ${p.capEnabled ? 'ON' : 'off'}`).join('; '));
  const sw = costsView.switches;
  check('C2', 'new grants, redemption and all four skills are on', sw.grants && sw.redemption && SKILLS.every((s) => sw.skills[s]), JSON.stringify(sw));
  check('C3', 'limit time zone is Africa/Cairo', costsView.timeZone === 'Africa/Cairo', costsView.timeZone);
  const est = costsView.estimates;
  check('C4', 'cost estimates are about $0.01 Listening, $0.01 Reading, $0.69 Writing, $0.42 Speaking',
    est.listening === 0.01 && est.reading === 0.01 && est.writing === 0.69 && est.speaking === 0.42, JSON.stringify(est));

  const readiness = await admin.get(`${BASE}/readiness`);
  report.data.readiness = readiness.checks.map((c) => ({ key: c.key, status: c.status }));
  for (const c of readiness.checks) check(`RD-${c.key}`, c.label, c.status === 'pass' ? 'PASS' : c.status === 'block' ? 'FAIL' : c.status.toUpperCase(), c.detail);
  check('RD', `launch readiness: ${readiness.canActivate ? 'the control would accept the switch-on' : 'the control would refuse the switch-on'}`, readiness.canActivate ? 'PASS' : 'INFO');

  const policy = await admin.get(`${BASE}/policy`);
  report.data.policy = { saved: policy.saved, version: policy.version, preset: policy.preset, history: policy.history.map((h) => ({ version: h.version, preset: h.preset })) };
  check('P1', 'a policy is saved and it is the Strict preset', policy.saved === true && policy.preset === 'strict', `saved ${policy.saved}, version ${policy.version}, preset ${policy.preset}`);

  const content = await admin.get(`${BASE}/content`);
  const usable = (content.items ?? []).filter((i) => i.active && i.qualityApproved && i.published);
  const bySkill = Object.fromEntries(SKILLS.map((s) => [s, usable.filter((i) => i.skill === s).length]));
  const professions = [...new Set(usable.map((i) => i.professionId))].sort();
  const matrix = {};
  for (const prof of professions) matrix[prof] = Object.fromEntries(SKILLS.map((s) => [s, usable.filter((i) => i.professionId === prof && i.skill === s).length]));
  report.data.catalogue = { totalItems: (content.items ?? []).length, usable: usable.length, bySkill, matrix };
  check('K1', 'approved, active and published free-practice items exist in all four skills', SKILLS.every((s) => bySkill[s] > 0), JSON.stringify(bySkill));
  console.log(`INFO  K2 usable items per profession (listening/reading/writing/speaking): ${professions.map((p) => `${p}=${SKILLS.map((s) => matrix[p][s]).join('/')}`).join(' ') || 'none'}`);

  const reconciliation = await admin.get(`${BASE}/reconciliation`);
  report.data.reconciliation = reconciliation;
  console.log(`INFO  W1 weekly reconciliation: enrolled ${reconciliation.enrolledAccounts}, used ${reconciliation.usedFreePractice}, never used ${reconciliation.unusedEnrolments} `
    + `(no paid access ${reconciliation.unusedEnrolmentsQualifying}, with paid access ${reconciliation.unusedEnrolmentsWithPaidAccess}), open weekly windows ${reconciliation.openWeeklyWindows}`);

  const self = await admin.post(`${BASE}/self-check`);
  report.data.selfCheck = { passed: self.passed, failed: self.failed };
  for (const row of self.rows.filter((r) => !r.passed)) check(`SC-${row.id}`, row.scenario, 'FAIL', row.detail);
  check('SC', `server self-check: ${self.passed} passed, ${self.failed} failed`, self.failed === 0);

  const device = await admin.get(`${BASE}/device-protection`);
  report.data.deviceProtection = { keys: Object.keys(device ?? {}) };
  console.log('INFO  D1 device-protection report read');
}

async function savePolicy(admin) {
  const state = await admin.get(`${BASE}/policy`);
  if (state.saved && state.preset === 'strict') {
    check('S1', `the Strict policy is already the saved version (${state.version}); nothing changed`, true);
    return;
  }
  const strict = (state.presets ?? []).find((p) => p.key === 'strict');
  if (!strict) { check('S1', 'the Strict preset is available', false); return; }
  const preview = await admin.post(`${BASE}/policy/preview`, { policy: strict.policy });
  report.data.strictPreview = preview.counts;
  console.log(`INFO  S0 Strict preview: eligible ${preview.counts.eligible} (existing ${preview.counts.eligibleExisting}, new ${preview.counts.eligibleNew}), excluded ${preview.counts.excluded}, `
    + `live paid ${preview.counts.livePaid}, past paid ${preview.counts.pastPaidOnly}, weekly used ${preview.counts.weeklyUsed}`);
  const reason = `Owner brief 9 Dec 2026: keep the Strict policy for launch (exclude current and former paid holders, prior weekly-credit users and confirmed duplicates). Saved by the harness run ${RUN_KEY}; the trial stays off.`;
  const saved = await admin.put(`${BASE}/policy`, { policy: strict.policy, preset: 'strict', reason, confirm: true });
  const after = await admin.get(`${BASE}/policy`);
  report.data.savedPolicy = { version: after.version, preset: after.preset };
  check('S1', 'the Strict policy is saved as a new numbered version with a reason', after.saved === true && after.preset === 'strict' && after.version > state.version,
    `version ${state.version} -> ${after.version} (${saved?.version ?? after.version})`);
  const overview = await admin.get(BASE);
  check('S2', 'saving the policy left the trial OFF', overview.live === false && overview.master === false);
}

export async function main() {
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  try {
    if (PHASES.has('free-trial-inspect')) await inspect(admin);
    if (PHASES.has('free-trial-policy')) await savePolicy(admin);
  } catch (error) {
    check('ABORT', 'the run could not finish', false, safe(error));
  } finally {
    const failed = report.checks.filter((c) => c.status === 'FAIL');
    report.summary = { total: report.checks.length, failed: failed.length };
    writeFileSync('free-trial-launch-results.json', JSON.stringify(report, null, 2));
    console.log(`\n${report.checks.length} checks, ${failed.length} failed`);
    if (failed.length) process.exitCode = 1;
  }
}
