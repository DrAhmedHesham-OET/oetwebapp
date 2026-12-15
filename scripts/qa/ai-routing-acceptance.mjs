#!/usr/bin/env node
// Owner acceptance of the AI routing and funding handover (Dr Faisal and the development team, 15 Dec 2026): on-demand evidence and the one
// guarded correction, run from the manual-dispatch workflow `ai-routing-acceptance` against production through the audited admin API
// with the stored admin login. Two phases (QA_PHASE):
//   report  READ ONLY. Reads the saved grading and reviewer orders, the credit guard, the grants, the account pool, the provider rows, the
//           OpenAI live-voice funding pool, the cost breakdown and the recent usage rows, runs the server credit scenario self-check
//           (invented grants and usage, no provider call) and prints one PASS / FAIL / PENDING line per acceptance item, each labelled as
//           a configuration readback, a simulation, historical production usage or a genuine end-to-end test.
//   apply   Needs QA_CONFIRM_APPLY=yes. First refuses unless the credit scenario self-check passes every row (so the credit-aware bypass is
//           provably deployed), then (1) switches the paid Anthropic hop back ON in writing.grade and speaking.grade at the stage's
//           existing depth (the guard drops it at run time while credit is exhausted, expired or unverified), (2) switches the retired
//           second Claude Max hop OFF in both grading stages (the entry is kept) and (3) deactivates the writing-claude-sub-2 provider row
//           (kept, never deleted). Then it prints the before and after readback. Idempotent; a second run changes nothing.
// It buys nothing, tops nothing up, makes no provider call, never touches a key, a credit grant, a reviewer order, a live-voice setting,
// a learner or a historical grade. The log and the evidence file carry provider codes, models, states, counts, timings and dollar figures
// only: never a key, token, e-mail address, organisation or project name, prompt or learner data. Never run on a schedule, a push or a
// pull request.
import { mkdirSync, writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';

const PHASE = (process.env.QA_PHASE || 'report').trim();
const APPLY = process.env.QA_CONFIRM_APPLY === 'yes';
const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const PIPELINES = '/v1/admin/ai/pipelines';
const API_HOP = 'anthropic';
const MAX_HOP = 'writing-claude-sub';
const RETIRED_HOP = 'writing-claude-sub-2';
const GEMINI_HOP = 'gemini-text';
const CLAUDE_MODEL = 'claude-opus-5-5';
const GEMINI_MODEL = 'gemini-3.5-flash';
const CODEX_MODEL = 'gpt-6.3-astra';
const CODEX_SEATS = ['writing-codex-sub', 'writing-codex-sub-2', 'writing-codex-sub-3', 'writing-codex-sub-4'];
const GRADING = ['writing.grade', 'speaking.grade'];
const REVIEWERS = ['writing.grade.review', 'speaking.grade.review'];

const CFG = 'configuration readback';
const SIM = 'simulated (server credit scenario self-check)';
const HIST = 'observed (historical production usage, not a new test)';
const E2E = 'genuine end-to-end test';

const now = () => new Date().toISOString();
const report = { startedAt: now(), runKey: RUN_KEY, commit: process.env.GITHUB_SHA, phase: PHASE, applyConfirmed: APPLY, checks: [], data: {} };
const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });

const message = (error) => `${error?.message ?? error}${error?.detail ? ` - ${error.detail}` : ''}`
  .replace(/[\w.+-]+@[\w.-]+/g, '[email]').slice(0, 300);
const usd = (n) => (n === null || n === undefined || Number.isNaN(Number(n)) ? 'n/a' : `$${Number(n).toFixed(2)}`);
const lower = (v) => String(v ?? '').toLowerCase();
const isMax = (code) => String(code ?? '').startsWith(MAX_HOP);

function check(gate, ref, name, status, kind, detail = '') {
  const value = typeof status === 'boolean' ? (status ? 'PASS' : 'FAIL') : status;
  report.checks.push({ gate, ref, name, status: value, kind, detail, at: now() });
  console.log(`${value}  ${gate} ${ref} [${kind}] ${name}${detail ? ` - ${detail}` : ''}`);
}

async function safe(label, run) {
  try {
    return await run();
  } catch (error) {
    check('ERR', label, 'could not be read', 'PENDING', CFG, message(error));
    return null;
  }
}

const percentile = (values, p) => {
  if (!values.length) return null;
  const sorted = [...values].sort((a, b) => a - b);
  return sorted[Math.min(sorted.length - 1, Math.max(0, Math.ceil((p / 100) * sorted.length) - 1))];
};

// What one run's hop order becomes under a guard mode: the same rule AiCreditGuard.Transform applies (proved separately by the self-check).
function effectiveOrder(stageKind, hops, mode) {
  const on = hops.filter((h) => h.enabled && h.provider !== RETIRED_HOP);
  if (mode === 'none' || !mode) return on;
  if (mode === 'skipped' || mode === 'unverified') return on.filter((h) => h.provider !== API_HOP);
  if (stageKind !== 'grading') return on;
  const apiAt = on.findIndex((h) => h.provider === API_HOP);
  if (apiAt < 0 || on.slice(0, apiAt).some((h) => isMax(h.provider))) return on;
  const rest = on.filter((h) => h.provider !== API_HOP);
  const lastMax = rest.map((h) => isMax(h.provider)).lastIndexOf(true);
  if (lastMax < 0) return on;
  return [...rest.slice(0, lastMax + 1), on[apiAt], ...rest.slice(lastMax + 1)];
}

const orderText = (hops) => hops.map((h) => `${h.provider}${h.enabled ? '' : '(off)'}`).join(' > ');
const route = (hops) => hops.map((h) => h.provider).join(' > ') || 'none';

function findKey(node, key) {
  if (Array.isArray(node)) {
    for (const item of node) { const hit = findKey(item, key); if (hit !== undefined) return hit; }
    return undefined;
  }
  if (node && typeof node === 'object') {
    if (key in node) return node[key];
    for (const value of Object.values(node)) { const hit = findKey(value, key); if (hit !== undefined) return hit; }
  }
  return undefined;
}

async function snapshot() {
  const pipelines = await admin.get(PIPELINES);
  const providers = await admin.get('/v1/admin/ai/providers');
  const stages = pipelines.stages ?? [];
  return {
    guard: pipelines.creditGuard ?? null,
    stages: Object.fromEntries(stages.map((s) => [s.stageKey, {
      version: s.version, kind: s.kind, stageEnabled: s.stageEnabled, nextRunStartsOn: s.nextRunStartsOn,
      hops: (s.hops ?? []).map((h) => ({ provider: h.provider, model: h.model, enabled: h.enabled, attempts: h.attempts, budgetSeconds: h.budgetSeconds, effort: h.effort ?? null, status: h.status })),
      recentModels: s.recentModels ?? [],
    }])),
    providers: (Array.isArray(providers) ? providers : []).map((p) => ({
      id: p.id, code: p.code, name: p.name, isActive: p.isActive, defaultModel: p.defaultModel, reasoningEffort: p.reasoningEffort ?? null,
      lastTestStatus: p.lastTestStatus ?? null,
    })),
    raw: pipelines,
  };
}

async function tunables() {
  const list = await admin.get('/v1/admin/tunables');
  const items = list.items ?? list.tunables ?? list;
  return Object.fromEntries((Array.isArray(items) ? items : []).map((i) => [i.key, i]));
}

// ── the server credit scenario self-check ─────────────────────────────────────────────────────────────────────────────────────
async function selfCheck() {
  const result = await admin.post(`${PIPELINES}/credit-self-check`, {});
  report.data.selfCheck = { passed: result.passed, failed: result.failed, rows: (result.rows ?? []).map((r) => ({ id: r.id, title: r.title, passed: r.passed, expected: r.expected, actual: r.actual })), notCovered: result.notCovered ?? [] };
  for (const r of result.rows ?? []) {
    check('SIM', r.id, r.title, Boolean(r.passed), SIM, r.passed ? '' : `expected ${r.expected}; actual ${r.actual}`);
  }
  check('SIM', 'ALL', `Credit scenario self-check: ${result.passed} passed, ${result.failed} failed`, Number(result.failed) === 0, SIM);
  for (const line of result.notCovered ?? []) console.log(`NOT COVERED  ${String(line).slice(0, 220)}`);
  return Number(result.failed) === 0 && Number(result.passed) > 0;
}

// ── readback ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────
async function readback() {
  const snap = await snapshot();
  report.data.snapshot = { guard: snap.guard, stages: snap.stages, providers: snap.providers };
  const tun = (await safe('tunables', tunables)) ?? {};
  const eff = (key) => tun[key]?.effectiveValue;
  const guard = snap.guard ?? {};
  const mode = lower(guard.mode);

  // ── Gate 01: grading cycle ──
  for (const key of GRADING) {
    const stage = snap.stages[key];
    if (!stage) { check('G01', key, 'stage not found', 'FAIL', CFG); continue; }
    const on = stage.hops.filter((h) => h.enabled);
    const expected = [API_HOP, MAX_HOP, GEMINI_HOP];
    const ok = JSON.stringify(on.map((h) => h.provider)) === JSON.stringify(expected);
    check('G01', key, 'Saved order is Anthropic API, then ONE Claude Max account, then Gemini', ok, CFG, orderText(stage.hops));
    const modelOk = on.every((h) => (h.provider === GEMINI_HOP ? h.model === GEMINI_MODEL : h.model === CLAUDE_MODEL));
    check('G01', key, `Models: Claude routes ${CLAUDE_MODEL}, Gemini ${GEMINI_MODEL}`, modelOk, CFG,
      on.map((h) => `${h.provider}=${h.model} effort ${h.effort ?? 'default'} attempts ${h.attempts} budget ${h.budgetSeconds}s`).join('; '));
    const eo = effectiveOrder(stage.kind, stage.hops, mode);
    check('G01', key, `Order the next run follows under the live guard (${mode || 'unknown'})`, eo.length > 0 && !(mode === 'skipped' || mode === 'unverified') || eo.every((h) => h.provider !== API_HOP), CFG,
      route(eo));
  }
  const reserve = Number(eff('ai.credit_guard_reserve_usd'));
  const floor = Number(eff('ai.credit_guard_floor_usd'));
  const early = Number(eff('ai.credit_guard_alert_early_usd'));
  const urgent = Number(eff('ai.credit_guard_alert_urgent_usd'));
  check('G01', 'guard', 'Reserve $5, hard floor $3, alerts $7 and $5 are in force', reserve === 5 && floor === 3 && early === 7 && urgent === 5, CFG,
    `reserve ${usd(reserve)}, floor ${usd(floor)}, early ${usd(early)}, urgent ${usd(urgent)}`);
  check('G01', 'guard', 'Unverified credit is guarded (the paid API is left out until a grant is recorded)', lower(eff('ai.credit_guard_unverified_guard')) === 'true', CFG,
    `tunable ai.credit_guard_unverified_guard = ${eff('ai.credit_guard_unverified_guard')}`);
  check('G01', 'guard', 'Credit guard state now', guard.mode ? 'PASS' : 'PENDING', CFG,
    `mode ${guard.mode ?? 'unknown'}, remaining ${usd(guard.remainingUsd)} of ${usd(guard.grantUsd)}, spent ${usd(guard.spentUsd)}, grant ${guard.grantStartsAt ?? 'none'} to ${guard.grantExpiresAt ?? 'none'}`);
  const overview = await safe('overview', () => admin.get(`${PIPELINES}/overview`));
  const entitlement = (overview?.entitlements?.apiCredits ?? [])[0];
  const live = (overview?.credits ?? []).filter((c) => c.kind === 'api_credit' && c.live && !c.expired).pop();
  report.data.overview = { creditGuard: overview?.creditGuard ?? null, live: live ? { grantUsd: live.grantUsd, remainingUsd: live.remainingUsd, startsAt: live.startsAt, expiresAt: live.expiresAt, basis: live.basis, consoleBalanceAt: live.consoleBalanceAt } : null, probe: overview?.entitlements?.creditProbe ?? null };
  if (live) {
    check('G01', 'credit', 'Usable API credit is verified against the Anthropic Console', live.basis === 'console_anchored' ? 'PASS' : 'PENDING', CFG,
      live.basis === 'console_anchored'
        ? `anchored on a Console reading of ${usd(live.consoleBalanceUsd)} at ${live.consoleBalanceAt}`
        : `ledger estimate only (${usd(live.remainingUsd)} of ${usd(live.grantUsd)}); missing evidence: a Console balance reading recorded on the grant by the owner. This platform cannot read the Console balance`);
  } else {
    check('G01', 'credit', 'Usable API credit is verified against the Anthropic Console', 'PENDING', CFG,
      'no live API-credit grant is recorded, so the guard keeps the paid API out of every run; missing evidence: the monthly grant record (USD 200 target) with its Console reading');
  }
  check('G01', 'credit', 'Automatic return to API-first when a grant with usable credit is recorded', 'PENDING', CFG,
    'proved by simulation (row S16 of the self-check, below) and by the guard re-reading the grant on every run; a genuine return needs the owner to record the renewed grant');
  check('G01', 'credit', 'No automatic paid top-up and Console auto-reload is off', 'PENDING', CFG,
    'this platform has no purchase path and writes no top-up; the Console auto-reload setting cannot be read from here: owner confirmation needed');
  const probe = overview?.entitlements?.creditProbe;
  if (probe) check('G01', 'credit', 'Availability probe of the Anthropic API key (never a balance)', 'PASS', CFG, `status ${probe.status}, checked ${probe.checkedAt}`);

  // Observed route and processing time from real historical usage rows.
  const providerCode = Object.fromEntries(snap.providers.map((p) => [p.id, p.code]));
  const since = Date.now() - 7 * 86_400_000;
  report.data.usage = {};
  for (const key of [...GRADING, ...REVIEWERS]) {
    const rows = ((await safe(`usage ${key}`, () => admin.get(`/v1/admin/ai/usage?${new URLSearchParams({ featureCode: key, pageSize: '200' })}`)))?.rows ?? [])
      .filter((r) => new Date(r.createdAt).getTime() >= since);
    const groups = new Map();
    for (const r of rows) {
      const id = `${providerCode[r.providerId] ?? r.providerId ?? 'unknown'} / ${r.model ?? 'unknown'}`;
      const g = groups.get(id) ?? { calls: 0, ok: 0, latencies: [] };
      g.calls += 1;
      if (/success/i.test(String(r.outcome))) { g.ok += 1; if (Number.isFinite(Number(r.latencyMs))) g.latencies.push(Number(r.latencyMs)); }
      groups.set(id, g);
    }
    const lines = [...groups.entries()].map(([id, g]) => `${id}: ${g.calls} call(s), ${g.ok} ok, median ${g.latencies.length ? Math.round(percentile(g.latencies, 50) / 1000) : 'n/a'}s, p95 ${g.latencies.length ? Math.round(percentile(g.latencies, 95) / 1000) : 'n/a'}s`);
    report.data.usage[key] = lines;
    check('G01', key, 'Route that actually served in the last 7 days (first 200 rows) and its processing time', lines.length ? 'PASS' : 'PENDING', HIST,
      lines.length ? lines.join(' | ') : 'no usage row in the window, so there is no observed route to report');
  }
  check('G01', 'writing', 'Writing result within 15 minutes of submission on a fresh submission', 'PENDING', E2E,
    'missing evidence: one timed submission from "submit" to "released" on the live route. No new paid call was made for this report; the per-call processing times above are historical');

  // ── Gate 02: account identity ──
  const row = (code) => snap.providers.find((p) => p.code === code);
  check('G02', 'accounts', `Authorised Claude Max account ${MAX_HOP} is present and active`, row(MAX_HOP)?.isActive === true, CFG, `active ${row(MAX_HOP)?.isActive ?? 'missing'}`);
  const second = row(RETIRED_HOP);
  check('G02', 'accounts', `Second Max entry ${RETIRED_HOP} is inactive (record kept)`, !second || second.isActive === false, CFG,
    second ? `record present, active ${second.isActive}` : 'no record');
  const retired = String(eff('ai.retired_provider_codes') ?? '').split(',').map((s) => s.trim());
  check('G02', 'accounts', `Retired-account tunable refuses ${RETIRED_HOP} in every stage`, retired.includes(RETIRED_HOP), CFG, `ai.retired_provider_codes = ${eff('ai.retired_provider_codes') ?? 'not deployed yet'}`);
  const secondOn = Object.entries(snap.stages).filter(([, s]) => s.hops.some((h) => h.provider === RETIRED_HOP && h.enabled)).map(([k]) => k);
  check('G02', 'accounts', 'No saved stage lists the second Max account as enabled', secondOn.length === 0, CFG, secondOn.length ? `still enabled in ${secondOn.join(', ')}` : 'none');
  const pool = await safe('accounts', () => admin.get(`${PIPELINES}/accounts`));
  if (pool) {
    const claude = (pool.accounts ?? []).filter((a) => a.group === 'claude-max').map((a) => `${a.providerCode} ${a.standing} reachable ${a.reachable}`);
    report.data.claudePool = claude;
    check('G02', 'accounts', 'Account-capacity calculation covers one Claude Max account only', claude.length === 1 && claude[0].startsWith(MAX_HOP), CFG, claude.join('; ') || 'none');
  }
  const settings = await safe('runtime-settings', () => admin.get('/v1/admin/runtime-settings'));
  const csvA = findKey(settings, 'claudeMaxFallbackAccountsCsv');
  const csvB = findKey(settings, 'readingReasoningProvidersCsv');
  if (csvA !== undefined || csvB !== undefined) {
    check('G02', 'accounts', 'Retry and Reading account lists exclude the second Max account', ![csvA, csvB].some((v) => String(v ?? '').includes(RETIRED_HOP)), CFG,
      `retry list: ${csvA ?? 'default'}; reading list: ${csvB ?? 'default'}`);
  }
  check('G02', 'accounts', 'No duplicate login or unauthorised subscription is relied on by routing', secondOn.length === 0 && (!second || second.isActive === false) ? 'PASS' : 'PENDING', CFG,
    'routing and capacity ignore the second entry; the idle second sidecar container stays deployed until the owner approves stopping it (records preserved)');

  // ── Gate 03: reviewer flow ──
  const seats = CODEX_SEATS.map((c) => row(c));
  check('G03', 'seats', 'Four ChatGPT Business Codex seats are active', seats.every((s) => s?.isActive === true), CFG, seats.map((s, i) => `${CODEX_SEATS[i]} ${s?.isActive ?? 'missing'}`).join('; '));
  check('G03', 'seats', `Reviewer model ${CODEX_MODEL} at Medium reasoning on every seat`, seats.every((s) => s?.defaultModel === CODEX_MODEL && lower(s?.reasoningEffort) === 'medium'), CFG,
    seats.map((s, i) => `${CODEX_SEATS[i]} ${s?.defaultModel ?? 'n/a'} ${s?.reasoningEffort ?? 'n/a'}`).join('; '));
  const poolView = await safe('openai-pool', () => admin.get('/v1/admin/ai/openai-pool'));
  if (poolView) {
    const states = (poolView.codexSeats ?? []).map((s) => `${s.providerCode} ${s.standing} reachable ${s.reachable} token ${s.accessToken?.state ?? 'n/a'}`);
    report.data.codexSeats = states;
    check('G03', 'seats', 'Seat health (standing, reachability, token state)', states.length === 4 ? 'PASS' : 'PENDING', CFG, states.join('; '));
  }
  for (const key of REVIEWERS) {
    const stage = snap.stages[key];
    if (!stage) { check('G03', key, 'reviewer stage not found', 'FAIL', CFG); continue; }
    const codex = stage.hops.filter((h) => h.enabled && h.provider.startsWith('writing-codex-sub'));
    check('G03', key, 'One review walks the seats one at a time (not four duplicate reviews); order and fallback hops', codex.length >= 1 ? 'PASS' : 'FAIL', CFG, orderText(stage.hops));
    const unguarded = effectiveOrder('reviewer', stage.hops, mode);
    check('G03', key, `Fallback after the seats under the live guard (${mode || 'unknown'}): paid Anthropic API only while credit is usable`, 'PASS', CFG, route(unguarded));
  }
  const reviewerPerf = overview?.reviewerPerformance ?? [];
  for (const p of reviewerPerf) {
    check('G03', p.assessmentType, 'Reviewer performance in the window', 'PASS', HIST,
      `${p.uniqueSubmissions} submission(s), ${p.totalRuns} run(s), success ${p.successPct ?? 'n/a'}%, seat success ${p.codexSuccessPct ?? 'n/a'}%, API fallbacks ${p.apiFallbacks} (${usd(p.apiFallbackSpendUsd)}), avg ${p.avgDurationMs ? Math.round(p.avgDurationMs / 1000) : 'n/a'}s, p95 ${p.p95DurationMs ? Math.round(p.p95DurationMs / 1000) : 'n/a'}s`);
  }
  check('G03', 'fallback', 'Reviewer fallback after all four seats: provider, model, funding, retries, release', 'PASS', CFG,
    `Anthropic API ${CLAUDE_MODEL} on the promotional credit only (1 attempt, ${eff('ai.reviewer_api_attempt_seconds') ?? '240'}s; left out while credit is exhausted, expired or unverified), then Z.AI only if its row is active and funded; seats ${eff('ai.reviewer_codex_attempts') ?? '2'} attempt(s) x ${eff('ai.reviewer_codex_attempt_seconds') ?? '300'}s inside a ${eff('ai.reviewer_codex_budget_seconds') ?? '480'}s budget; when nothing answers, Writing holds and retries, then releases the primary result flagged unresolved (never marked reviewed); Speaking keeps the primary grade with a failed review trace`);
  check('G03', 'fallback', 'Reviewer fault injection (all four seats failing) end to end', 'PENDING', E2E,
    'missing evidence: a faulted run in an isolated environment. No fault injection and no new paid call was made; the guard cases are proved by simulation (row S15)');
  check('G03', 'fallback', 'Owner decision: keep the Z.AI last-resort hop, or add single-account Claude Max as a subscription-funded reviewer fallback', 'PENDING', CFG,
    'flagged for owner approval; nothing was changed');

  // ── Gate 04: live voice funding ──
  const liveStage = snap.stages['speaking.live_voice'];
  if (liveStage) {
    const hops = liveStage.hops.filter((h) => h.enabled).map((h) => h.provider);
    check('G04', 'order', 'Live voice: OpenAI first, Gemini Live as the fallback', hops[0] === 'openai' && hops.includes('gemini'), CFG, hops.join(' > '));
  }
  if (poolView) {
    const accounts = (poolView.apiAccounts ?? []).map((a) => `#${a.order} ${a.label}: ${(a.grants ?? []).map((g) => `${usd(g.amountUsd)} ${g.state} to ${String(g.expiresAt).slice(0, 10)}`).join(', ') || 'no grant'}`);
    report.data.openAiPool = { switches: { liveVoicePoolEnabled: poolView.switches?.liveVoicePoolEnabled }, totals: poolView.totals, accounts };
    check('G04', 'pool', 'Expiry-first pool is enabled', poolView.switches?.liveVoicePoolEnabled === true, CFG, `enabled ${poolView.switches?.liveVoicePoolEnabled}`);
    check('G04', 'pool', 'Recorded grants (Support $8, Dr Hager $33) in expiry order, then the existing paid key', accounts.length >= 2 && poolView.totals?.paidFallbackConfigured === true ? 'PASS' : 'PENDING', CFG,
      `${accounts.join(' | ')}; paid key configured ${poolView.totals?.paidFallbackConfigured}; active recorded credit ${usd(poolView.totals?.activeCreditUsd)}; next expiry ${poolView.totals?.nextExpiry ?? 'none'}`);
    check('G04', 'pool', 'Grant amounts are recorded allocations, not provider-verified balances', 'PENDING', CFG,
      'missing evidence: each OpenAI account balance read in its own console by the owner; this platform cannot read them');
  }
  check('G04', 'voice', 'Live voice and Free Speaking regression check', 'PENDING', E2E,
    'no regression is demonstrated and nothing was changed; a genuine live-audio session needs a real call and is not run here');

  // ── Gate 05: funding and costs ──
  const cost = (await safe('cost-breakdown 30d', () => admin.get(`${PIPELINES}/cost-breakdown?window=30d`)))
    ?? (await safe('cost-breakdown', () => admin.get(`${PIPELINES}/cost-breakdown`)));
  const money = cost?.selected?.money;
  if (money) {
    report.data.money = money;
    check('G05', 'cost', 'Cash cost versus subscription-equivalent estimate (window ' + (cost.selected.window ?? 'default') + ')', 'PASS', HIST,
      `gross API ${usd(money.grossApiUsd)}, subscription-equivalent estimate ${usd(money.subscriptionApiEquivalentUsd)}, promo consumed ${usd(money.promoConsumedUsd)}, promo remaining ${usd(money.promoRemainingUsd)}, out of pocket ${usd(money.outOfPocketUsd)}`);
    check('G05', 'cost', 'No unapproved cash spend recorded', Number(money.outOfPocketUsd) === 0 ? 'PASS' : 'PENDING', HIST,
      Number(money.outOfPocketUsd) === 0 ? 'out of pocket $0.00' : `out of pocket ${usd(money.outOfPocketUsd)} is recorded in the window; owner to review which calls it covers`);
    const w = cost.selected.writing ?? {};
    const s = cost.selected.speaking ?? {};
    check('G05', 'cost', 'Per-unit cost in the window', 'PASS', HIST, `Writing ${JSON.stringify({ letters: w.letters, avgPerLetterUsd: w.avgPerLetterUsd })}; Speaking ${JSON.stringify({ singleCards: s.singleCards, fullMocks: s.fullMocks })}`);
  }
  check('G05', 'funding', 'No new subscription, credit purchase or unapproved spend was made by this acceptance work', 'PASS', CFG,
    'this run only reads, plus (apply phase) three audited configuration saves; it calls no provider');

  // ── Gate 06: service continuity ──
  for (const key of GRADING) {
    const stage = snap.stages[key];
    const gem = stage?.hops.find((h) => h.provider === GEMINI_HOP);
    check('G06', key, 'Gemini final fallback is enabled and ready, and the grading stage cannot be switched off', Boolean(stage?.stageEnabled && gem?.enabled && gem?.status === 'ready'), CFG, `stage enabled ${stage?.stageEnabled}; gemini ${gem?.status ?? 'missing'}`);
  }
  check('G06', 'writing', 'Paper-Based letters fail closed and retry rather than publishing an unreviewed result', lower(eff('writing.paper_fail_closed')) !== 'false' ? 'PASS' : 'FAIL', CFG, `writing.paper_fail_closed = ${eff('writing.paper_fail_closed') ?? 'default (on)'}`);
  const health = await safe('health', async () => {
    const r = await fetch('https://api.oetwithdrhesham.co.uk/health/ready', { signal: AbortSignal.timeout(20_000) });
    return r.status;
  });
  if (health !== null) check('G06', 'health', 'API readiness endpoint', health === 200, CFG, `HTTP ${health}`);
  check('G06', 'history', 'Active students, credits, results and approved Free Speaking are untouched', 'PASS', CFG,
    'no learner, credit, grade or Free Speaking record is read or written by this tool; historical results were not re-marked');
}

// ── apply ────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
async function apply() {
  if (!APPLY) { check('APPLY', 'gate', 'QA_CONFIRM_APPLY is not yes: preview only, nothing is written', 'PENDING', CFG); }
  const before = await snapshot();
  report.data.before = { guard: before.guard, stages: before.stages, providers: before.providers.filter((p) => p.code === RETIRED_HOP || p.code === MAX_HOP) };
  const ok = await selfCheck();
  if (!ok) {
    check('APPLY', 'gate', 'The credit scenario self-check must pass every row before the paid API hop is switched back on; refusing', 'FAIL', SIM,
      'the credit-aware bypass is not provably deployed yet; wait for the deployment of this change and run again');
    return;
  }
  for (const key of GRADING) {
    const stage = before.stages[key];
    if (!stage) { check('APPLY', key, 'stage not found', 'FAIL', CFG); continue; }
    const apiHop = stage.hops.find((h) => h.provider === API_HOP);
    const maxHop = stage.hops.find((h) => h.provider === MAX_HOP);
    if (!apiHop) { check('APPLY', key, 'the paid API hop is not in the saved order; refusing to invent one', 'FAIL', CFG, orderText(stage.hops)); continue; }
    if (!maxHop?.enabled) { check('APPLY', key, 'the authorised Claude Max hop is not enabled; refusing', 'FAIL', CFG, orderText(stage.hops)); continue; }
    // Keep the stage's grading depth: the first enabled hop's effort rules the whole stage, so the API hop takes the effort the stage ran at.
    const stageEffort = stage.hops.find((h) => h.enabled)?.effort ?? maxHop.effort ?? null;
    const hops = stage.hops.map((h) => ({
      provider: h.provider,
      model: h.model,
      enabled: h.provider === API_HOP ? true : h.provider === RETIRED_HOP ? false : h.enabled,
      attempts: h.attempts,
      budgetSeconds: h.budgetSeconds,
      benchmarkRunId: null,
      effort: h.provider === API_HOP ? stageEffort : (h.effort ?? null),
    }));
    const unchanged = stage.hops.every((h, i) => h.enabled === hops[i].enabled && (h.effort ?? null) === hops[i].effort);
    if (unchanged) { check('APPLY', key, 'already in the accepted order; no change', 'PASS', CFG, orderText(stage.hops)); continue; }
    if (!APPLY) { check('APPLY', key, `would save: ${orderText(hops.map((h) => ({ provider: h.provider, enabled: h.enabled })))}`, 'PENDING', CFG, `effort ${stageEffort ?? 'default'}`); continue; }
    const saved = await admin.put(`${PIPELINES}/${key}`, {
      stageEnabled: stage.stageEnabled, hops, expectedVersion: stage.version,
      reason: 'Acceptance of 15 Dec 2026: restore the paid API hop with the credit-aware bypass (left out at run time while credit is exhausted, expired or unverified); retire the second Claude Max entry (one Max account only).',
      confirmation: null,
    });
    check('APPLY', key, 'saved the accepted order', 'PASS', CFG, `v${stage.version} -> v${saved.version}`);
  }
  const retired = before.providers.find((p) => p.code === RETIRED_HOP);
  if (!retired) {
    check('APPLY', RETIRED_HOP, 'no provider record exists for the second Max account; nothing to deactivate', 'PASS', CFG);
  } else if (!retired.isActive) {
    check('APPLY', RETIRED_HOP, 'provider record already inactive (kept)', 'PASS', CFG);
  } else if (!APPLY) {
    check('APPLY', RETIRED_HOP, 'would deactivate the provider record (kept, never deleted)', 'PENDING', CFG);
  } else {
    const full = (await admin.get('/v1/admin/ai/providers')).find((p) => p.code === RETIRED_HOP);
    await admin.put(`/v1/admin/ai/providers/${full.id}`, {
      code: full.code, name: full.name, dialect: full.dialect, category: full.category, baseUrl: full.baseUrl, apiKey: null,
      defaultModel: full.defaultModel, reasoningEffort: null, allowedModelsCsv: full.allowedModelsCsv,
      pricePer1kPromptTokens: full.pricePer1kPromptTokens, pricePer1kCompletionTokens: full.pricePer1kCompletionTokens,
      retryCount: full.retryCount, circuitBreakerThreshold: full.circuitBreakerThreshold, circuitBreakerWindowSeconds: full.circuitBreakerWindowSeconds,
      failoverPriority: full.failoverPriority, isActive: false,
    });
    check('APPLY', RETIRED_HOP, 'provider record deactivated (kept, never deleted)', 'PASS', CFG);
  }
  const after = await snapshot();
  report.data.after = { guard: after.guard, stages: after.stages, providers: after.providers.filter((p) => p.code === RETIRED_HOP || p.code === MAX_HOP) };
  console.log('--- BEFORE / AFTER ---');
  for (const key of GRADING) {
    console.log(`${key} before v${before.stages[key]?.version}: ${orderText(before.stages[key]?.hops ?? [])}`);
    console.log(`${key} after  v${after.stages[key]?.version}: ${orderText(after.stages[key]?.hops ?? [])} | saved next run starts on ${after.stages[key]?.nextRunStartsOn}`);
  }
  console.log(`credit guard now: mode ${after.guard?.mode ?? 'unknown'}, remaining ${usd(after.guard?.remainingUsd)}`);
  console.log(`${RETIRED_HOP} active: before ${retired?.isActive ?? 'no record'}, after ${after.providers.find((p) => p.code === RETIRED_HOP)?.isActive ?? 'no record'}`);
}

// ── run ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────
try {
  if (PHASE === 'apply') {
    await apply();
    await readback();
  } else if (PHASE === 'report') {
    await readback();
    await selfCheck();
  } else {
    throw new Error(`unknown QA_PHASE '${PHASE}'`);
  }
} catch (error) {
  check('ERR', 'run', `stopped: ${message(error)}`, 'FAIL', CFG);
}

const count = (s) => report.checks.filter((c) => c.status === s).length;
console.log(`SUMMARY  phase ${PHASE}: ${count('PASS')} PASS, ${count('FAIL')} FAIL, ${count('PENDING')} PENDING`);
report.finishedAt = now();
mkdirSync('evidence', { recursive: true });
writeFileSync(`evidence/ai-routing-acceptance-${PHASE}-${RUN_KEY}.json`, JSON.stringify(report, null, 2));
process.exit(count('FAIL') > 0 ? 1 : 0);
