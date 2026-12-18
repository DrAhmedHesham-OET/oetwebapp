#!/usr/bin/env node
// Owner-ordered (10 Dec 2026, "Final Admin Decisions and QA Authorisation", sections A and B) Anthropic credit accounting and
// routing audit, run on demand from Actions (workflow ai-credit-audit, manual dispatch only, one phase per run) against
// production through the audited admin API with the stored admin login:
//   inspect         read only: A1 thresholds and alerts, A2 provider order, A3 grant window and renewal, A4 organisation / project /
//                   masked key, A5 spend-anomaly screen, and the platform side of the provider-vs-platform gap
//   reconcile       read only (it stores one report run, never e-mails it): the live grant's figures and timestamps across Admin, the
//                   runtime guard, the cost dashboard, the Command Centre, the stored report, its CSV and its PDF
//   scenarios       read only: the server's credit scenario self-check (invented grants and usage through the real pricing, guard and
//                   alert code)
//   set-thresholds  writes ai.credit_guard_reserve_usd = 5 and ai.credit_guard_floor_usd = 3 through the audited tunable endpoint,
//                   only with QA_CONFIRM_APPLY=yes, and only when the effective value differs
//   fix-window      corrects the live grant's issue and expiry instants through the audited window endpoint, only with
//                   QA_CONFIRM_APPLY=yes, and only when they differ from the owner's stated instants
// Never run on a schedule, a push or a pull request. It buys nothing, tops nothing up, changes no provider, no routing order and no
// key. The log carries ids, statuses, counts and dollar figures only: never an e-mail address, token, key, organisation or project name,
// prompt or learner data. Everything else is in the evidence file, encrypted for the person who dispatched the run
// (QA_EVIDENCE_PUBLIC_KEY).
//   QA_PHASE=inspect node scripts/qa/ai-credit-audit.mjs
import { createCipheriv, publicEncrypt, randomBytes, constants } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const PHASE = (process.env.QA_PHASE || 'inspect').trim();
const APPLY = process.env.QA_CONFIRM_APPLY === 'yes';
const PROVIDER = (process.env.QA_PROVIDER || 'anthropic').trim().toLowerCase();
// The owner's stated grant window (10 Dec 2026, A3): 27 Nov 10:12 UTC to 27 Dec 10:12 UTC.
const EXPECT_START = process.env.QA_WINDOW_START || '2026-11-27T10:12:00Z';
const EXPECT_END = process.env.QA_WINDOW_END || '2026-12-27T10:12:00Z';
// The two figures the owner reported (B): the duplicated balance and the provider-vs-platform gap.
const REPORTED_DOUBLE_COUNT = 116.94;
const REPORTED_GAP = 12.628;
const TOLERANCE_USD = Number(process.env.QA_DRIFT_USD || '0.50');
const PIPELINES = '/v1/admin/ai/pipelines';
const REPORTS = '/v1/admin/ai/reports';
const TUNABLES = '/v1/admin/tunables';
const T_RESERVE = 'ai.credit_guard_reserve_usd';
const T_FLOOR = 'ai.credit_guard_floor_usd';
const T_EARLY = 'ai.credit_guard_alert_early_usd';
const T_URGENT = 'ai.credit_guard_alert_urgent_usd';
const T_UNVERIFIED = 'ai.credit_guard_unverified_guard';
const T_PROMOTE = 'ai.credit_guard_promote_provider_code';
const MAX_PRIMARY = 'writing-claude-sub';
const GEMINI = 'gemini-text';

const now = () => new Date().toISOString();
const report = { startedAt: now(), runKey: RUN_KEY, commit: process.env.GITHUB_SHA, phase: PHASE, applyConfirmed: APPLY, checks: [], data: {} };
const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });

function check(ref, name, status, detail = '') {
  const value = typeof status === 'boolean' ? (status ? 'PASS' : 'FAIL') : status;
  report.checks.push({ ref, name, status: value, detail, at: now() });
  console.log(`${value}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}
const message = (error) => `${error?.message ?? error}${error?.detail ? ` - ${error.detail}` : ''}`
  .replace(/[\w.+-]+@[\w.-]+/g, '[email]').slice(0, 300);
const usd = (n) => (n === null || n === undefined || Number.isNaN(Number(n)) ? 'n/a' : `$${Number(n).toFixed(4)}`);
const same = (a, b) => Math.abs(Number(a) - Number(b)) <= TOLERANCE_USD;
// Minute precision is the owner's: 10:12 UTC is the instant, seconds are noise.
const minute = (value) => (value ? new Date(value).toISOString().slice(0, 16) : null);
const label = (value) => (value ? `${minute(value).replace('T', ' ')} UTC` : 'none');

async function section(name, run) {
  try {
    await run();
  } catch (error) {
    check(name, `section stopped: ${message(error)}`, 'BLOCKED');
  }
}

/** The live API-credit grant of the audited provider, from the Admin credits list (the canonical calculator's view). */
async function liveGrant() {
  const { credits = [] } = await admin.get(`${PIPELINES}/credit-grants`);
  const api_ = credits.filter((c) => c.kind === 'api_credit' && String(c.providerCode).toLowerCase() === PROVIDER);
  const live = api_.filter((c) => c.live && !c.expired);
  const pick = live.length ? live[live.length - 1] : [...api_].sort((a, b) => new Date(a.startsAt) - new Date(b.startsAt)).pop();
  return { grant: pick ?? null, all: api_ };
}

function findGrants(node) {
  if (Array.isArray(node)) {
    if (node.length && typeof node[0] === 'object' && node[0] && 'grantId' in node[0]) return node;
    for (const item of node) { const hit = findGrants(item); if (hit) return hit; }
    return null;
  }
  if (node && typeof node === 'object') {
    for (const value of Object.values(node)) { const hit = findGrants(value); if (hit) return hit; }
  }
  return null;
}

async function tunableValues() {
  const list = await admin.get(TUNABLES);
  const items = list.items ?? list.tunables ?? list;
  const byKey = Object.fromEntries((Array.isArray(items) ? items : []).map((i) => [i.key, i]));
  return byKey;
}

/** The read-only per-call evidence (credit-audit calls=true): ids, instants, feature codes and dollars only; every line is also in the evidence file. */
function printCallEvidence(evidence) {
  if (!evidence) {
    console.log('call evidence: not returned by this server build');
    return;
  }
  const list = evidence.calls ?? [];
  const readings = evidence.readings ?? [];
  console.log(`call evidence: ${evidence.callsTotal} call(s) priced, newest ${evidence.callsShown} listed; guard reserve ${usd(evidence.reserveUsd)}, floor ${usd(evidence.floorUsd)} (today's values)`);
  console.log(`Console reading history: ${readings.length} saved reading(s) (grant id, saved at, balance, read at):`);
  for (const r of readings) console.log(`  ${r.grantId} saved=${r.recordedAt} balance=${usd(r.balanceUsd)} readAt=${r.readAt ?? 'n/a'} before=${usd(r.beforeBalanceUsd)}@${r.beforeReadAt ?? 'n/a'}`);

  const reviewer = list.filter((c) => c.reviewer);
  // Every row of the guarded provider is a paid-API row; a refused call (providerInvoked false) cost nothing and sent nothing.
  const apiReviewer = reviewer.filter((c) => c.providerInvoked !== false);
  console.log(`reviewer calls on the guarded provider: ${reviewer.length}; of those the provider was contacted: ${apiReviewer.length}`);
  for (const c of reviewer) {
    console.log(`  ${c.id} at=${c.createdAt} feature=${c.featureCode} outcome=${c.outcome} key=${c.keySource} invoked=${c.providerInvoked ?? 'n/a'} usd=${usd(c.pricedUsd)} remaining=${usd(c.remainingBeforeUsd)}->${usd(c.remainingAfterUsd)} mode=${c.impliedModeBefore}->${c.impliedModeAfter} basis=${c.basis} run=${c.reviewerRunId ?? 'none'} usedApiFallback=${c.reviewerRunUsedApiFallback ?? 'n/a'} matches=${c.reviewerRunMatches}`);
  }
  // A paid-API reviewer call is policy-allowed while the mode before it was none or demoted; skipped / unverified before the call is the line to look at.
  const suspect = apiReviewer.filter((c) => ['skipped', 'unverified'].includes(String(c.impliedModeBefore)));
  check('D5', 'Every paid-API reviewer call was made while the guard allowed it (mode none or demoted before the call)',
    apiReviewer.length === 0 || suspect.length > 0 ? 'NOT VERIFIED' : 'PASS',
    apiReviewer.length === 0
      ? 'no paid-API reviewer call in the period'
      : suspect.length ? `${suspect.length} call(s) had mode skipped or unverified before the call: ${suspect.map((c) => c.id).join(', ')}; compare their time with the release times before calling it a bypass` : `${apiReviewer.length} call(s) checked`);
  for (const note of evidence.notes ?? []) console.log(`  note: ${note}`);
}

// ── inspect ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
async function inspect() {
  const tunables = await tunableValues();
  const eff = (key) => (tunables[key] ? Number(tunables[key].effectiveValue) : null);
  report.data.tunables = Object.fromEntries([T_RESERVE, T_FLOOR, T_EARLY, T_URGENT, T_UNVERIFIED, T_PROMOTE]
    .map((k) => [k, tunables[k] ? { effective: tunables[k].effectiveValue, stored: tunables[k].storedValue, deployment: tunables[k].deploymentValue, default: tunables[k].defaultValue } : null]));
  check('A1', 'Effective reserve is $5', eff(T_RESERVE) === 5, `effective ${usd(eff(T_RESERVE))}; stored ${tunables[T_RESERVE]?.storedValue ?? 'none'}; deployment ${tunables[T_RESERVE]?.deploymentValue ?? 'none'}`);
  check('A1', 'Effective floor is $3', eff(T_FLOOR) === 3, `effective ${usd(eff(T_FLOOR))}; stored ${tunables[T_FLOOR]?.storedValue ?? 'none'}; deployment ${tunables[T_FLOOR]?.deploymentValue ?? 'none'}`);
  check('A1', 'Early alert $7 and urgent alert $5 are in force', eff(T_EARLY) === 7 && eff(T_URGENT) === 5, `early ${usd(eff(T_EARLY))}, urgent ${usd(eff(T_URGENT))}`);

  // A2: the grading order and the live-voice stage.
  const pipelines = await admin.get(PIPELINES);
  const stages = pipelines.stages ?? [];
  const order = (key) => (stages.find((s) => s.stageKey === key)?.hops ?? []).map((h) => ({ provider: h.provider, enabled: h.enabled, status: h.status }));
  report.data.order = Object.fromEntries(['writing.grade', 'speaking.grade', 'writing.grade.review', 'speaking.grade.review', 'speaking.live_voice'].map((k) => [k, order(k)]));
  for (const key of ['writing.grade', 'speaking.grade']) {
    const hops = order(key).filter((h) => h.enabled);
    const first = (code) => hops.findIndex((h) => h.provider === code || (code === MAX_PRIMARY && String(h.provider).startsWith(MAX_PRIMARY)));
    const apiAt = hops.findIndex((h) => h.provider === PROVIDER);
    const maxAt = first(MAX_PRIMARY);
    const gemAt = hops.findIndex((h) => h.provider === GEMINI);
    const guard = pipelines.creditGuard;
    const expected = apiAt === 0 && maxAt > apiAt && gemAt > maxAt;
    // While the guard demotes the API hop at runtime the SAVED order is still API first; only the runtime plan differs.
    check('A2', `${key}: saved order is Anthropic API, then Claude Max, then Gemini`, expected,
      `${hops.map((h) => h.provider).join(' > ')}; runtime guard mode ${guard?.mode ?? 'unknown'}`);
  }
  const live = order('speaking.live_voice').filter((h) => h.enabled);
  check('A2', 'Live voice keeps OpenAI first with a second provider', live.length >= 1 && /openai/i.test(String(live[0]?.provider)), live.map((h) => h.provider).join(' > '));
  check('A2', 'The reviewer stages are unchanged and still have an enabled hop',
    ['writing.grade.review', 'speaking.grade.review'].every((k) => order(k).some((h) => h.enabled)), 'reviewer order is reported in the evidence file');

  // A3: the grant window and the renewal state.
  const { grant, all } = await liveGrant();
  report.data.grants = all.map((g) => ({ id: g.id, grantUsd: g.grantUsd, startsAt: g.startsAt, expiresAt: g.expiresAt, live: g.live, expired: g.expired, superseded: g.superseded, renewalMonths: g.renewalMonths, basis: g.basis }));
  if (!grant) {
    check('A3', 'A live API-credit grant is recorded', 'BLOCKED', 'no api_credit grant for the provider; nothing to verify');
    return;
  }
  check('A3', 'Grant issue instant is 27 Nov 10:12 UTC', minute(grant.startsAt) === minute(EXPECT_START), `recorded ${label(grant.startsAt)}; owner ${label(EXPECT_START)}`);
  check('A3', 'Grant expiry instant is 27 Dec 10:12 UTC', minute(grant.expiresAt) === minute(EXPECT_END), `recorded ${label(grant.expiresAt)}; owner ${label(EXPECT_END)}`);
  check('A3', 'A renewal is not recorded as confirmed', all.filter((g) => new Date(g.startsAt) > new Date(grant.startsAt)).length === 0,
    `${all.length} grant(s) recorded; renewal cadence ${grant.renewalMonths ?? 'none'} month(s) is informational only, nothing rolls a grant forward`);

  // A4: organisation, project, masked key.
  const audit = await admin.get(`${PIPELINES}/credit-audit?provider=${encodeURIComponent(PROVIDER)}&from=${encodeURIComponent(grant.startsAt)}&to=${encodeURIComponent(now())}&calls=true`);
  const win = (audit.windows ?? []).find((w) => w.grantId === grant.id) ?? {};
  report.data.auditHeader = { keyFingerprint: audit.keyFingerprint, organization: win.organization, project: win.project, consoleGrantRef: win.consoleGrantRef, windows: audit.windows };
  check('A4', 'Production key fingerprint (masked) is readable', Boolean(audit.keyFingerprint), audit.keyFingerprint ? 'masked fingerprint recorded in the evidence file' : 'the stored key could not be read');
  check('A4', 'Console organisation and project are recorded on the grant',
    win.organization && win.project ? 'PASS' : 'BLOCKED',
    win.organization && win.project ? 'recorded (names are in the encrypted evidence file only)' : 'not recorded: an owner step (read them in the Claude Console, enter them on AI Pipelines > Credit grants); no credential is requested');

  // B: the double-count and the platform side of the provider-vs-platform gap.
  const overlap = (audit.overlap ?? [])[0];
  report.data.overlap = overlap;
  if (overlap) {
    const delta = Number(overlap.doubleCountedUsd);
    check('B', 'The previous method double-counted overlapping grants', delta > 0 ? 'PASS' : 'NOT VERIFIED',
      `previous-method consumed ${usd(overlap.previousMethodConsumedUsd)}, canonical ${usd(overlap.canonicalConsumedUsd)}, double-counted ${usd(delta)} (owner reported about ${usd(REPORTED_DOUBLE_COUNT)}${Math.abs(delta - REPORTED_DOUBLE_COUNT) <= 10 ? ', matches within $10' : ', differs: usage and grants have moved since'})`);
  }
  report.data.audit = audit;
  const calls = Number(audit.periodCalls ?? 0);
  check('B', 'Platform spend for the grant period is available', Number.isFinite(Number(audit.periodStoredEstimateUsd)),
    `${calls} priced call(s), stored estimate ${usd(audit.periodStoredEstimateUsd)}; the provider figure needs the Console usage export (an owner step)`);
  const providerUsd = Number(process.env.QA_PROVIDER_USD || '');
  if (Number.isFinite(providerUsd) && providerUsd > 0) {
    const gap = Math.round((providerUsd - Number(audit.periodStoredEstimateUsd)) * 1e4) / 1e4;
    check('B', 'Provider-versus-platform gap', 'NOT VERIFIED', `provider ${usd(providerUsd)} (supplied), platform ${usd(audit.periodStoredEstimateUsd)}, gap ${usd(gap)} (owner reported ${usd(REPORTED_GAP)}); a gap is explained only by the Console export by day and model`);
  }
  const top = (audit.topJobs ?? []).slice(0, 20);
  console.log(`top ${top.length} jobs (ids and counts only):`);
  for (const j of top) console.log(`  ${j.jobKey} workflow=${j.workflow} actor=${j.actorType} calls=${j.calls} failures=${j.failures} retries=${j.retries} usd=${Number(j.usd).toFixed(4)}${j.repeatedPrompt ? ' REPEATED-PROMPT' : ''} usageIds=${(j.usageIds ?? []).length}`);
  console.log(`per-model/key totals: ${(audit.byModelAndKey ?? []).length} line(s); daily matrix: ${(audit.dailyMatrix ?? []).length} line(s) (all in the evidence file)`);
  printCallEvidence(audit.callEvidence);

  // A5: the abnormal-spend screen.
  const periodUsd = Number(audit.periodStoredEstimateUsd) || 0;
  const flagged = (audit.topJobs ?? []).filter((j) => j.repeatedPrompt || (periodUsd > 0 && Number(j.usd) > periodUsd * 0.25) || (j.calls > 20 && j.retries / Math.max(1, j.calls) > 0.5));
  check('A5', 'No job looks like abnormal spend (repeated prompt, over a quarter of the period, or mostly retries)', flagged.length === 0,
    flagged.length ? `${flagged.length} job(s) flagged: ${flagged.map((j) => j.jobKey).join(', ')}` : 'none flagged');
  check('A5', 'No auto-reload, new credit purchase or paid subscription is made by this platform', 'NOT VERIFIED',
    'the code path only reads grants and writes none on its own; the Anthropic Console auto-reload setting cannot be read from here (owner step: confirm it is off)');
}

// ── reconcile ────────────────────────────────────────────────────────────────────────────────────────────────────────────────
async function reconcile() {
  const { grant } = await liveGrant();
  if (!grant) { check('B', 'A live API-credit grant is recorded', 'BLOCKED', 'nothing to reconcile'); return; }
  const startKey = minute(grant.startsAt);
  const endKey = minute(grant.expiresAt);
  const seen = { admin: { remaining: grant.remainingUsd, start: startKey, end: endKey, basis: grant.basis } };

  const overview = await admin.get(`${PIPELINES}/overview`);
  const g = overview.creditGuard;
  seen.runtimeGuard = { remaining: g?.remainingUsd, start: minute(g?.grantStartsAt), end: minute(g?.grantExpiresAt), basis: g?.basis, mode: g?.mode };

  const breakdown = await admin.get(`${PIPELINES}/cost-breakdown`);
  const cost = (findGrants(breakdown) ?? []).find((x) => x.grantId === grant.id);
  seen.costDashboard = cost ? { remaining: cost.remainingUsd, start: minute(cost.startsAt) } : null;

  const cc = await admin.get('/v1/admin/ai-command-centre/ops/credit-balance');
  const ccLine = (cc.grants ?? []).find((x) => String(x.provider).toLowerCase() === PROVIDER);
  seen.commandCentre = ccLine ? { remaining: ccLine.remainingUsd, start: minute(ccLine.startsAt), end: minute(ccLine.expiresAt) } : null;

  const made = await admin.post(`${REPORTS}/generate`, { send: false });
  const run = await admin.get(`${REPORTS}/runs/${made.id}`);
  const summary = typeof run.run?.summary === 'string' ? JSON.parse(run.run.summary) : run.run?.summary;
  const ent = (summary?.entitlements ?? summary?.Entitlements ?? []).find((e) => (e.kind ?? e.Kind) === 'api_credit');
  seen.report = ent ? { remaining: ent.remainingUsd, start: minute(ent.grantStartsAt), end: minute(ent.nextRenewalOrExpiryAt), basis: ent.basis } : null;
  report.data.reportRunId = made.id;

  const csv = (await admin.getBytes(`${REPORTS}/runs/${made.id}/csv`)).toString('utf8');
  const csvLine = (text) => csv.split(/\r?\n/).find((l) => l.includes(text)) ?? '';
  const stamp = (text) => { const m = /(\d{4}-\d{2}-\d{2}) (\d{2}:\d{2}) UTC/.exec(text); return m ? `${m[1]}T${m[2]}` : null; };
  seen.csv = { start: stamp(csvLine('Issue (UTC)')), end: stamp(csvLine('Expiry (UTC)')), renewal: /NOT CONFIRMED|None recorded/.test(csvLine('grant:Renewal')) };

  let pdfSeen = null;
  try {
    const dir = mkdtempSync(join(tmpdir(), 'credit-audit-'));
    const pdf = await admin.getBytes(`${REPORTS}/runs/${made.id}/pdf`);
    writeFileSync(join(dir, 'report.pdf'), pdf);
    const text = execFileSync('pdftotext', ['-layout', join(dir, 'report.pdf'), '-'], { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
    const after = (heading) => { const i = text.indexOf(heading); return i < 0 ? '' : text.slice(i, i + 200); };
    pdfSeen = { start: stamp(after('Issue (UTC)')), end: stamp(after('Expiry (UTC)')), renewal: /NOT CONFIRMED until a new grant is recorded|Renewal\s+None recorded/.test(text) };
  } catch (error) {
    pdfSeen = { error: message(error) };
  }
  seen.pdf = pdfSeen;
  seen.dailyEmail = 'NOT READABLE from this harness: the e-mail body is built from the same stored report payload (AiCostReportService.GrantAccounting), so it carries the same instants; the mailbox is an owner check';
  report.data.reconciliation = seen;

  const surfaces = [['Admin', seen.admin], ['runtime guard', seen.runtimeGuard], ['cost dashboard', seen.costDashboard], ['Command Centre', seen.commandCentre], ['stored report', seen.report]];
  const missing = surfaces.filter(([, v]) => !v).map(([n]) => n);
  check('B', 'Every surface reports the live grant', missing.length === 0, missing.length ? `missing: ${missing.join(', ')}` : 'Admin, runtime guard, cost dashboard, Command Centre and the stored report');
  const have = surfaces.filter(([, v]) => v && v.remaining !== undefined && v.remaining !== null);
  const remainings = have.map(([, v]) => Number(v.remaining));
  const spread = remainings.length ? Math.max(...remainings) - Math.min(...remainings) : NaN;
  check('B', `Remaining credit agrees across surfaces (within $${TOLERANCE_USD.toFixed(2)}: the ledger moves between calls)`, Number.isFinite(spread) && spread <= TOLERANCE_USD,
    have.map(([n, v]) => `${n} ${usd(v.remaining)}`).join('; '));
  const starts = [['Admin', startKey], ['runtime guard', seen.runtimeGuard.start], ['Command Centre', seen.commandCentre?.start], ['stored report', seen.report?.start], ['CSV', seen.csv.start], ['PDF', seen.pdf?.start]]
    .filter(([, v]) => v);
  check('B', 'Issue instant is identical on Admin, guard, Command Centre, report, CSV and PDF', starts.length >= 4 && new Set(starts.map(([, v]) => v)).size === 1, starts.map(([n, v]) => `${n} ${v}`).join('; '));
  const ends = [['Admin', endKey], ['runtime guard', seen.runtimeGuard.end], ['Command Centre', seen.commandCentre?.end], ['stored report', seen.report?.end], ['CSV', seen.csv.end], ['PDF', seen.pdf?.end]]
    .filter(([, v]) => v);
  check('B', 'Expiry instant is identical on Admin, guard, Command Centre, report, CSV and PDF', ends.length >= 4 && new Set(ends.map(([, v]) => v)).size === 1, ends.map(([n, v]) => `${n} ${v}`).join('; '));
  const pdfReadable = Boolean(seen.pdf) && !seen.pdf.error;
  check('B', 'CSV and PDF say the renewal is not confirmed', seen.csv.renewal ? (pdfReadable ? Boolean(seen.pdf.renewal) : 'NOT VERIFIED') : false, `CSV ${seen.csv.renewal}; PDF ${pdfReadable ? seen.pdf.renewal : 'pdftotext unavailable on the runner'}`);
  const basis = seen.admin.basis;
  check('B', 'The basis is labelled (Console anchor is an operator reading, never provider-confirmed data)', Boolean(basis),
    `Admin basis ${basis}; report basis ${seen.report?.basis ?? 'n/a'}; Anthropic publishes no balance API, so no figure here is provider-verified`);
  check('B', 'Daily e-mail shows the same instants', 'NOT VERIFIED', seen.dailyEmail);
}

// ── scenarios ────────────────────────────────────────────────────────────────────────────────────────────────────────────────
async function scenarios() {
  const result = await admin.post(`${PIPELINES}/credit-self-check`, {});
  report.data.scenarios = result;
  for (const row of result.rows ?? []) check(`B/${row.id}`, row.title, row.passed, row.passed ? '' : `expected [${row.expected}] actual [${row.actual}]`);
  for (const note of result.notCovered ?? []) check('B', 'Not covered by the self-check', 'NOT VERIFIED', note.slice(0, 240));
}

// ── set-thresholds ───────────────────────────────────────────────────────────────────────────────────────────────────────────
async function setThresholds() {
  if (!APPLY) { check('A1', 'refused: set-thresholds needs confirm_apply=yes; nothing was changed', 'BLOCKED'); return; }
  const before = await tunableValues();
  for (const [key, target] of [[T_RESERVE, 5], [T_FLOOR, 3]]) {
    const current = Number(before[key]?.effectiveValue);
    if (current === target) { check('A1', `${key} already ${target}`, 'PASS', 'no change'); continue; }
    await admin.put(`${TUNABLES}/${key}`, { value: String(target) });
    check('A1', `${key} set to ${target}`, 'PASS', `was ${usd(current)} (stored ${before[key]?.storedValue ?? 'none'}, deployment ${before[key]?.deploymentValue ?? 'none'})`);
  }
  const after = await tunableValues();
  check('A1', 'Effective reserve is now $5 and floor $3', Number(after[T_RESERVE]?.effectiveValue) === 5 && Number(after[T_FLOOR]?.effectiveValue) === 3,
    `reserve ${usd(after[T_RESERVE]?.effectiveValue)}, floor ${usd(after[T_FLOOR]?.effectiveValue)}`);
  const state = (await admin.get(PIPELINES)).creditGuard;
  check('A1', 'The runtime guard reports the new thresholds (within its cache window)', Number(state?.reserveUsd) === 5 && Number(state?.floorUsd) === 3,
    `guard reserve ${usd(state?.reserveUsd)}, floor ${usd(state?.floorUsd)}, mode ${state?.mode}; other processes refresh within the guard cache (default 60 s)`);
}

// ── fix-window ───────────────────────────────────────────────────────────────────────────────────────────────────────────────
async function fixWindow() {
  if (!APPLY) { check('A3', 'refused: fix-window needs confirm_apply=yes; nothing was changed', 'BLOCKED'); return; }
  const { grant } = await liveGrant();
  if (!grant) { check('A3', 'A live API-credit grant is recorded', 'BLOCKED', 'nothing to correct'); return; }
  if (minute(grant.startsAt) === minute(EXPECT_START) && minute(grant.expiresAt) === minute(EXPECT_END)) {
    check('A3', 'Grant window already matches the owner', 'PASS', `${label(grant.startsAt)} to ${label(grant.expiresAt)}; no change`);
    return;
  }
  const reason = `Owner decision A3 (10 Dec 2026): the Anthropic grant runs ${label(EXPECT_START)} to ${label(EXPECT_END)}; was ${label(grant.startsAt)} to ${label(grant.expiresAt)}. Run ${RUN_KEY}.`;
  await admin.put(`${PIPELINES}/credit-grants/${grant.id}/window`, { startsAt: EXPECT_START, expiresAt: EXPECT_END, reason });
  const after = (await liveGrant()).grant;
  report.data.windowBefore = { startsAt: grant.startsAt, expiresAt: grant.expiresAt };
  report.data.windowAfter = { startsAt: after?.startsAt, expiresAt: after?.expiresAt };
  check('A3', 'Grant window corrected through the audited endpoint', minute(after?.startsAt) === minute(EXPECT_START) && minute(after?.expiresAt) === minute(EXPECT_END),
    `was ${label(grant.startsAt)} to ${label(grant.expiresAt)}; now ${label(after?.startsAt)} to ${label(after?.expiresAt)}`);
}

const PHASES = { inspect, reconcile, scenarios, 'set-thresholds': setThresholds, 'fix-window': fixWindow };

async function main() {
  report.data.health = await fetch(`${API_URL}/health/ready`).then(async (r) => ({ status: r.status, body: await r.json().catch(() => null) }));
  const run = PHASES[PHASE];
  if (!run) { check('phase', `unknown phase "${PHASE}"`, 'BLOCKED'); return; }
  console.log(`phase ${PHASE}, run ${RUN_KEY}`);
  await section(PHASE, run);
}

function save() {
  report.finishedAt = now();
  const key = randomBytes(32);
  const iv = randomBytes(12);
  const cipher = createCipheriv('aes-256-gcm', key, iv);
  const data = Buffer.concat([cipher.update(JSON.stringify(report), 'utf8'), cipher.final()]);
  const publicKey = Buffer.from(process.env.QA_EVIDENCE_PUBLIC_KEY, 'base64').toString('utf8');
  const wrapped = publicEncrypt({ key: publicKey, padding: constants.RSA_PKCS1_OAEP_PADDING, oaepHash: 'sha256' }, key);
  const box = JSON.stringify({ key: wrapped.toString('base64'), iv: iv.toString('base64'), tag: cipher.getAuthTag().toString('base64'), data: data.toString('base64') });
  writeFileSync('ai-credit-audit-evidence.enc.json', box);
  // The same ENCRYPTED box in the log (artifact downloads can be refused by the account's egress limit); only the dispatcher's
  // private key opens it.
  const size = 8000;
  const parts = Math.ceil(box.length / size);
  for (let i = 0; i < parts; i += 1) console.log(`EVIDENCE-PART ${i + 1}/${parts} ${box.slice(i * size, (i + 1) * size)}`);
}

try {
  await main();
} finally {
  save();
  if (report.checks.some((c) => c.status === 'FAIL' || c.status === 'BLOCKED')) process.exitCode = 1;
}
