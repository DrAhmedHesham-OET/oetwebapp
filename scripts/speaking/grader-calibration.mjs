#!/usr/bin/env node
/**
 * Speaking grader calibration: the driver of the harness (owner spec 4 Oct 2026; docs/speaking/grader-calibration.md).
 *
 * Starts (or resumes) a calibration run over the expert-marked performances and keeps asking the API to queue the next
 * grade until every grade has finished, then finalises the run and writes the report. Each grade is a durable operation run
 * by the API's own worker, so this script only polls: nothing is graded here and the run survives this script stopping.
 * The API yields to learners (a calibration grade never starts while a learner's grade is queued or running).
 *
 * Prints numbers and ids only: never a transcript, a learner name or audio.
 *
 * Usage:
 *   OET_ADMIN_EMAIL=... OET_ADMIN_PASSWORD=... node scripts/speaking/grader-calibration.mjs \\
 *     [--run <id>] [--repeats 2] [--no-audio] [--scope card|mock] [--pilot] [--sample <id>[,<id>]]... [--max-minutes 330] [--poll-seconds 30] [--smoke] [--no-yield]
 *     [--list [--expect "5,5,4,4,3,2,2,3,2:390"]...]   (read-only: the newest marked performances, their ids and marks, and which expectation each matches)
 *     [--compare --before <runId>[,<runId>] --after <runId>[,<runId>]]   (read-only: writes before-after-report.md from finished runs)
 *     [--reviewer-health [--reviewer-probe]]   (is the independent Codex reviewer route healthy? --reviewer-probe adds one 16-token call per Codex account)
 *     [--codex-token-check]   (one real small call per Codex account on its pasted access token alone, no stored-login fallback; statuses only)
 *     [--benchmark-route <providerCode> [--benchmark-feature speaking.grade.review] [--hop-model gpt-6.1-sol]]   (the owner's route benchmark; its run id is what a new Codex hop needs)
 *     [--set-review-hop <providerCode> [--benchmark-run <runId>]]   (put that Codex account first in the Speaking review plan; audited, reversible)
 *     [--require-codex]   (with a run: refuse to grade unless the independent Codex reviewer answers a real call)
 *
 * --sample <id> (repeatable, or comma-separated) grades ONLY those performances (a mock-sample id with --scope mock) instead of
 * every marked, usable one: the owner diagnostic. The report then carries, per grade, the 14 items of that diagnostic.
 *
 * --scope card grades each expert-marked single card with the card grader (default); --scope mock grades each expert-marked
 * Full Mock with the combined grader (speaking.score.v6-combined). --pilot marks the run an OWNER PILOT: an informational
 * comparison whose report cannot pass by design — the score stays Provisional and the approved coverage/thresholds are
 * what the later validation run (no --pilot) must meet.
 *
 * --smoke signs in and reads the calibration overview and candidate list (counts only), then stops: the authenticated proof
 * that the Admin > Speaking > Grader calibration screen's API is live. It starts no run and writes nothing.
 *
 * Env: OET_API_BASE (default https://api.oetwithdrhesham.co.uk), OET_ADMIN_EMAIL + OET_ADMIN_PASSWORD.
 * Output: stdout, \`grader-calibration-report.json\`, \`grader-calibration-report.md\` (the full per-performance comparison and,
 * per grade, the one-performance diagnostic), the same two files named \`grader-calibration-report-<run id>.*\`, and a markdown
 * summary in $GITHUB_STEP_SUMMARY when set.
 * Exit code: 0 when the run finished or is still in progress (re-run with --run <id>); 1 on an error.
 */

import { appendFileSync, writeFileSync } from 'node:fs';
import https from 'node:https';
import {
  CODES,
  attributionMarkdown,
  comparisonMarkdown,
  diagnosticMarkdown,
  repeatabilityMarkdown,
} from './grader-calibration-report.mjs';

const API_BASE = (process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk').replace(/\/+$/, '');
const BASE = `${API_BASE}/v1/admin/speaking/grader-calibration`;

function arg(name, fallback = '') {
  const i = process.argv.indexOf(`--${name}`);
  return i >= 0 && process.argv[i + 1] && !process.argv[i + 1].startsWith('--') ? process.argv[i + 1] : fallback;
}
const flag = (name) => process.argv.includes(`--${name}`);
const args = (name) =>
  process.argv.flatMap((value, i) =>
    value === `--${name}` && process.argv[i + 1] && !process.argv[i + 1].startsWith('--') ? [process.argv[i + 1]] : []);

const runIdArg = arg('run');
const splitIds = (value) => value.split(/[\s,]+/).filter(Boolean);
const sampleIds = args('sample').flatMap(splitIds);
const repeats = Number.parseInt(arg('repeats', '2'), 10) || 2;
const useAudio = !flag('no-audio');
const scope = arg('scope', 'card') === 'mock' ? 'mock' : 'card';
const pilot = flag('pilot');
// --no-yield (honoured by the API for an OWNER PILOT only, audited): start the next grade even while learner grades are active.
const nextQuery = flag('no-yield') ? '?yieldToLearners=false' : '';
const maxMinutes = Number.parseInt(arg('max-minutes', '330'), 10) || 330;
const pollSeconds = Math.max(5, Number.parseInt(arg('poll-seconds', '30'), 10) || 30);
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// ── Auth: access tokens last 15 minutes and a run lasts hours, so refresh ───
let accessToken = '';
let refreshToken = '';
let expiresAt = 0;

function applySession(json) {
  accessToken = json.accessToken;
  if (json.refreshToken) refreshToken = json.refreshToken;
  expiresAt = json.accessTokenExpiresAt ? new Date(json.accessTokenExpiresAt).getTime() : Date.now() + 15 * 60_000;
  if (!accessToken) throw new Error('Auth response carried no accessToken.');
}

async function authPost(path, body) {
  const res = await fetch(`${API_BASE}${path}`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify(body),
  });
  const text = await res.text();
  if (!res.ok) throw new Error(`POST ${path} -> HTTP ${res.status}: ${text.slice(0, 160)}`);
  return JSON.parse(text);
}

async function signIn() {
  const email = process.env.OET_ADMIN_EMAIL || '';
  const password = process.env.OET_ADMIN_PASSWORD || '';
  if (!email || !password) throw new Error('OET_ADMIN_EMAIL and OET_ADMIN_PASSWORD are required.');
  applySession(await authPost('/v1/auth/sign-in', { email, password, rememberMe: true }));
}

const api = (method, path, body) => request(method, `${BASE}${path}`, body);

// A server error or a dropped connection (a deploy swapping slots) is retried with a growing pause before the driver gives up:
// on 19 Oct 2026 one HTTP 500 during a deploy ended a pilot driver.
async function request(method, url, body) {
  for (let attempt = 1; ; attempt += 1) {
    if (Date.now() > expiresAt - 60_000) {
      if (refreshToken) applySession(await authPost('/v1/auth/refresh', { refreshToken }));
      else await signIn();
    }
    let res;
    let text;
    try {
      res = await fetch(url, {
        method,
        headers: { Accept: 'application/json', 'Content-Type': 'application/json', Authorization: `Bearer ${accessToken}` },
        body: body === undefined ? undefined : JSON.stringify(body),
      });
      text = await res.text();
    } catch (error) {
      if (attempt >= 8) throw error;
      console.log(`${new Date().toISOString()} network error (${error?.message ?? error}); retry ${attempt}/8`);
      await sleep(attempt * 15_000);
      continue;
    }
    if (res.status >= 500 && attempt < 8) {
      console.log(`${new Date().toISOString()} HTTP ${res.status} from the API; retry ${attempt}/8`);
      await sleep(attempt * 15_000);
      continue;
    }
    let json;
    try {
      json = text ? JSON.parse(text) : null;
    } catch {
      json = { raw: text.slice(0, 200) };
    }
    return { status: res.status, json };
  }
}

const line = (progress) =>
  `graded ${progress.done}/${progress.total} (pending ${progress.pending}, running ${progress.queued}, failed ${progress.failed})`;

// ── Run ─────────────────────────────────────────────────────────────────────
await signIn();

if (flag('smoke')) {
  const overview = await api('GET', '/');
  const candidates = await api('GET', '/candidates?take=100');
  const mocks = await api('GET', '/mocks');
  const mockCandidates = await api('GET', '/mock-candidates?take=100');
  if (overview.status !== 200) throw new Error(`overview -> HTTP ${overview.status} ${JSON.stringify(overview.json).slice(0, 200)}`);
  if (candidates.status !== 200) throw new Error(`candidates -> HTTP ${candidates.status} ${JSON.stringify(candidates.json).slice(0, 200)}`);
  if (mocks.status !== 200) throw new Error(`mocks -> HTTP ${mocks.status} ${JSON.stringify(mocks.json).slice(0, 200)}`);
  if (mockCandidates.status !== 200) throw new Error(`mock-candidates -> HTTP ${mockCandidates.status} ${JSON.stringify(mockCandidates.json).slice(0, 200)}`);
  const c = overview.json.coverage;
  const m = mocks.json.coverage;
  const smoke = [
    'SMOKE OK: the grader calibration API answers for an admin',
    `candidates (finished AI cards under the calibration consent): ${candidates.json.length}, with audio: ${candidates.json.filter((x) => x.hasAudio).length}`,
    `promoted samples: ${c.total} (labelled ${c.labelled}, pending ${c.pending}, excluded ${c.excluded})`,
    `mock candidates (completed two-card AI exams): ${mockCandidates.json.length}, with audio: ${mockCandidates.json.filter((x) => x.hasAudio).length}`,
    `promoted Full Mocks: ${m.total} (labelled ${m.labelled}, pending ${m.pending}, excluded ${m.excluded})`,
    `coverage (what the approved VALIDATION run needs; a pilot needs none of it): ${c.requiredLabelled} marked, ${c.requiredPerGrade} per grade, ${c.requiredNearPassLine} at 320-380 with ${c.requiredEachSideOfPassLine} each side of 350, ${(c.requiredAudioShare * 100).toFixed(0)}% with audio`,
    ...(c.unmet.length ? ['still missing:', ...c.unmet.map((u) => `  - ${u}`)] : ['coverage is complete']),
  ];
  console.log(smoke.join('\n'));
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### Speaking grader calibration: smoke\n\n\`\`\`\n${smoke.join('\n')}\n\`\`\`\n`);
  process.exit(0);
}

const loadText0 = (load) =>
  `learner AI operations active now: ${load.blockingNow}; all queued/leased/retrying: ${load.operations.map((o) =>
    `${o.feature}/${o.state}/${o.resourceType ?? '?'} x${o.count} (updated ${o.newestUpdatedMinutesAgo ?? '?'}-${o.oldestUpdatedMinutesAgo} min ago; null leases ${o.nullLeases ?? '?'}; lease expires in ${o.leaseExpiresInMinutesMin ?? '-'}..${o.leaseExpiresInMinutesMax ?? '-'} min)`).join(', ') || 'none'}`;

// ── --probe: ask the API once whether the running run can start its next grade, and print what it yielded to ──
if (flag('probe')) {
  const runs = await api('GET', '/runs');
  const running = (runs.json ?? []).find((r) => r.status === 'running');
  if (!running) {
    console.log('no run is running');
    process.exit(0);
  }
  const next = await api('POST', `/runs/${encodeURIComponent(running.id)}/next${nextQuery}`);
  const probe = `${running.id}: ${next.json?.state ?? `HTTP ${next.status}`} ${next.json?.progress ? line(next.json.progress) : ''}${next.json?.learnerLoad ? ` | ${loadText0(next.json.learnerLoad)}` : ''}`;
  console.log(probe);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### Speaking grader calibration: probe\n\n\`\`\`\n${probe}\n\`\`\`\n`);
  process.exit(0);
}

// ── --benchmark-route <providerCode>: the owner's route benchmark (POST /v1/admin/ai/benchmark-runs/run). A Codex account needs one passing run
// recorded for its provider code + model + feature before the pipeline will accept it as a hop of a scoring stage. Long call, no retries.
if (flag('benchmark-route')) {
  const provider = arg('benchmark-route');
  const feature = arg('benchmark-feature', 'speaking.grade.review');
  const model = arg('hop-model', 'gpt-6.1-sol');
  if (Date.now() > expiresAt - 60_000) {
    if (refreshToken) applySession(await authPost('/v1/auth/refresh', { refreshToken }));
    else await signIn();
  }
  const payload = JSON.stringify({ featureCode: feature, providerCode: provider, model });
  const url = new URL(`${API_BASE}/v1/admin/ai/benchmark-runs/run`);
  const started = Date.now();
  const result = await new Promise((resolve) => {
    const req = https.request(url, { method: 'POST', timeout: 40 * 60_000, headers: { Accept: 'application/json', 'Content-Type': 'application/json', 'Content-Length': Buffer.byteLength(payload), Authorization: `Bearer ${accessToken}` } }, (res) => {
      let text = '';
      res.on('data', (chunk) => { text += chunk; });
      res.on('end', () => { let json = null; try { json = JSON.parse(text); } catch { json = { raw: text.slice(0, 300) }; } resolve({ status: res.statusCode, json }); });
    });
    req.on('timeout', () => { req.destroy(new Error('client timeout')); });
    req.on('error', (error) => resolve({ status: 0, json: { error: String(error?.message ?? error) } }));
    req.end(payload);
  });
  const seconds = Math.round((Date.now() - started) / 1000);
  const text = `benchmark ${feature} ${provider}/${model}: HTTP ${result.status} after ${seconds} s; runId=${result.json?.runId} passed=${result.json?.passed} failures=${JSON.stringify(result.json?.failures)} metrics=${JSON.stringify(result.json?.metrics)} incumbent=${JSON.stringify(result.json?.incumbent)}${result.status === 200 ? '' : ` body=${JSON.stringify(result.json).slice(0, 400)}`}`;
  console.log(text);
  if (result.status !== 200) {
    // The request may have been cut by a proxy while the server finished: list the newest recorded runs for this feature.
    const runs = await request('GET', `${API_BASE}/v1/admin/ai/benchmark-runs`);
    const rows = (Array.isArray(runs.json) ? runs.json : runs.json?.rows ?? runs.json?.runs ?? []).filter((r) => String(r.providerCode) === provider).slice(0, 3);
    console.log(`newest recorded runs for ${provider} (HTTP ${runs.status}): ${JSON.stringify(rows.map((r) => ({ id: r.id, feature: r.featureCode, model: r.model, passed: r.passed, recordedAt: r.recordedAt }))).slice(0, 700)}`);
  }
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, ['### Route benchmark', '', '```', text, '```', ''].join('\n'));
  process.exit(result.status === 200 ? 0 : 1);
}

// ── --set-review-hop <providerCode>: make one Codex account the FIRST hop of the speaking.grade.review plan (the audited admin
// pipeline save). Everything else in the saved plan is kept as it is, including the API fallback hop. Reversible from the
// pipeline page's history (rollback). Run only on the owner's say-so.
if (flag('set-review-hop')) {
  const code = arg('set-review-hop');
  if (!code) throw new Error('--set-review-hop needs a provider code, for example writing-codex-sub-3.');
  const model = arg('hop-model', 'gpt-6.1-sol');
  const adminAi = `${API_BASE}/v1/admin/ai/pipelines`;
  const show = (hops) => hops.map((h) => `${h.provider}/${h.model}${h.enabled ? '' : ' (off)'}`).join(' > ');
  const read = async () => {
    const plan = await request('GET', adminAi);
    const found = (plan.json?.stages ?? []).find((x) => x.stageKey === 'speaking.grade.review');
    if (!found) throw new Error(`the speaking.grade.review stage was not found (HTTP ${plan.status})`);
    return found;
  };
  const stage = await read();
  console.log(`before: version ${stage.version}, enabled ${stage.stageEnabled}: ${show(stage.hops)}`);
  if (stage.hops[0]?.provider === code && stage.hops[0].enabled) {
    console.log('already the first, enabled hop; nothing changed');
    process.exit(0);
  }
  const template = stage.hops.find((h) => String(h.provider).includes('codex')) ?? { attempts: 2, budgetSeconds: 240 };
  const keep = (h) => ({ provider: h.provider, model: h.model, enabled: h.enabled, attempts: h.attempts, budgetSeconds: h.budgetSeconds, benchmarkRunId: null });
  const hops = [
    { provider: code, model, enabled: true, attempts: template.attempts ?? 2, budgetSeconds: template.budgetSeconds ?? 240, benchmarkRunId: arg('benchmark-run') || null },
    ...stage.hops.filter((h) => h.provider !== code).map(keep),
  ];
  const saved = await request('PUT', `${adminAi}/speaking.grade.review`, {
    stageEnabled: stage.stageEnabled,
    hops,
    expectedVersion: stage.version,
    reason: arg('reason', `Owner order 20 Oct 2026: ${code} is the only Codex login that works, so it is the first Speaking review hop; the other hops and the API fallback are unchanged.`),
    confirmation: null,
  });
  console.log(`save: HTTP ${saved.status} ${JSON.stringify(saved.json).slice(0, 500)}`);
  if (saved.status !== 200) process.exit(1);
  const after = await read();
  console.log(`after: version ${after.version}, enabled ${after.stageEnabled}: ${show(after.hops)}; hop statuses: ${after.hops.map((h) => `${h.provider}=${h.status}`).join(', ')}`);
  process.exit(0);
}

// ── --review-api-off: switch off every non-Codex step of the speaking.grade.review plan (owner decision 23 Oct 2026: when no
// independent Codex reviewer answers, the grade is recorded "independent review unavailable" instead of a paid Claude review).
// Same audited admin endpoint as --set-review-hop; reversible from the AI Pipelines page or its history.
if (flag('review-api-off')) {
  const adminAi = `${API_BASE}/v1/admin/ai/pipelines`;
  const plan = await request('GET', adminAi);
  const stage = (plan.json?.stages ?? []).find((x) => x.stageKey === 'speaking.grade.review');
  if (!stage) throw new Error(`the speaking.grade.review stage was not found (HTTP ${plan.status})`);
  const show = (hops) => hops.map((h) => `${h.provider}/${h.model}${h.enabled ? '' : ' (off)'}`).join(' > ');
  console.log(`before: version ${stage.version}: ${show(stage.hops)}`);
  const isCodex = (h) => String(h.provider).includes('codex');
  if (stage.hops.every((h) => isCodex(h) || !h.enabled)) {
    console.log('no enabled non-Codex step; nothing changed');
    process.exit(0);
  }
  const hops = stage.hops.map((h) => ({
    provider: h.provider, model: h.model, enabled: isCodex(h) ? h.enabled : false, attempts: h.attempts, budgetSeconds: h.budgetSeconds, benchmarkRunId: null,
  }));
  const saved = await request('PUT', `${adminAi}/speaking.grade.review`, {
    stageEnabled: stage.stageEnabled,
    hops,
    expectedVersion: stage.version,
    reason: arg('reason', 'Owner decision 23 Oct 2026: no paid Claude API review when no independent Codex reviewer answers; the grade is recorded as independent review unavailable.'),
    confirmation: null,
  });
  console.log(`save: HTTP ${saved.status} ${JSON.stringify(saved.json).slice(0, 500)}`);
  if (saved.status !== 200) process.exit(1);
  const after = (await request('GET', adminAi)).json?.stages?.find((x) => x.stageKey === 'speaking.grade.review');
  console.log(`after: version ${after?.version}: ${show(after?.hops ?? [])}`);
  process.exit(0);
}

// ── --reviewer-health: is the independent Speaking reviewer route (Codex, GPT-6.1 Sol) working? Numbers and statuses only. ──
if (flag('reviewer-health')) {
  const ai = (path) => request('GET', `${API_BASE}/v1/admin/ai${path}`);
  const cut = (value, n = 700) => (value === undefined ? 'n/a' : JSON.stringify(value).slice(0, n));
  const out = [`reviewer health at ${new Date().toISOString()}`];

  const circuits = await ai('/circuits');
  const circuitRows = (circuits.json?.rows ?? []).filter((r) => String(r.key ?? '').includes('codex'));
  out.push(`circuits (HTTP ${circuits.status}): ${circuitRows.length
    ? circuitRows.map((r) => `${r.kind}/${r.key} state=${r.state} failures=${r.failureCount} lastFailureCode=${r.lastFailureCode} openedAt=${r.openedAt} openUntil=${r.openUntil} probeInFlight=${r.probeInFlight}`).join('; ')
    : 'no Codex circuit row (closed)'}`);

  const plan = await ai('/pipelines');
  out.push(`credit guard (decides whether the paid API grading step runs first): ${cut(plan.json?.creditGuard, 900)}`);
  const gradeStage = (plan.json?.stages ?? []).find((x) => x.stageKey === 'speaking.grade');
  out.push(`speaking.grade: next run starts on ${gradeStage?.nextRunStartsOn ?? 'n/a'}; last served ${cut(gradeStage?.lastServed, 300)}; models sent in 7 days ${cut(gradeStage?.recentModels, 600)}`);
  out.push(`anthropic provider row: ${cut((plan.json?.providers ?? []).find((x) => x.code === 'anthropic'), 600)}`);
  const stage = (plan.json?.stages ?? []).find((x) => x.stageKey === 'speaking.grade.review');
  out.push(`speaking.grade.review plan (HTTP ${plan.status}): ${cut(stage
    ? { enabled: stage.enabled ?? stage.stageEnabled, hops: (stage.hops ?? []).map((h) => ({ provider: h.providerCode ?? h.provider, model: h.model, status: h.status, enabled: h.enabled })) }
    : undefined)}`);
  const providers = (plan.json?.providers ?? []).filter((x) => String(x.code ?? '').includes('codex'));
  out.push(`codex providers: ${cut(providers.map((x) => ({ code: x.code, isActive: x.isActive, hasKey: x.hasKey, lastTestStatus: x.lastTestStatus, lastTestAt: x.lastTestAt })))}`);

  const overview = await ai('/pipelines/overview?window=7d');
  out.push(`accounts (HTTP ${overview.status}): ${cut((overview.json?.subscriptionAccounts ?? []).filter((x) => String(x.providerCode ?? '').includes('codex')).map((x) => ({ account: x.providerCode, standing: x.standing, reachable: x.reachable, lastQuotaErrorKind: x.lastQuotaErrorKind, lastQuotaErrorAt: x.lastQuotaErrorAt, cooldownUntil: x.cooldownUntil })), 1500)}`);
  const performance = overview.json?.reviewerPerformance;
  out.push(`reviewer performance, 7 days: ${cut(Array.isArray(performance) ? performance.filter((x) => JSON.stringify(x).toLowerCase().includes('speaking')) : performance, 1200)}`);

  const usage = await ai('/usage?featureCode=speaking.grade.review&providerId=writing-codex-sub&pageSize=200');
  const usageRows = usage.json?.rows ?? [];
  const tally = {};
  for (const r of usageRows) {
    const key = `${r.outcome}/${r.errorCode ?? '-'}`;
    tally[key] = (tally[key] ?? 0) + 1;
  }
  // Why a Speaking grade left the paid API step: its failed calls, newest first (codes and short messages only).
  const apiGrade = await ai('/usage?featureCode=speaking.grade&providerId=anthropic&pageSize=100');
  const apiFailed = (apiGrade.json?.rows ?? []).filter((r) => r.outcome !== 'Success');
  out.push(`paid API Speaking grade failures (HTTP ${apiGrade.status}, ${apiFailed.length} of ${(apiGrade.json?.rows ?? []).length} newest): ${cut(apiFailed.slice(0, 12).map((r) => ({ at: r.createdAt, outcome: r.outcome, errorCode: r.errorCode, errorMessage: String(r.errorMessage ?? '').slice(0, 160), latencyMs: r.latencyMs, learner: Boolean(r.userId) })), 3000)}`);
  out.push(`Codex review usage rows (HTTP ${usage.status}, ${usageRows.length} newest): ${cut(tally)}; newest: ${cut(usageRows.slice(0, 3).map((r) => ({ at: r.createdAt, outcome: r.outcome, errorCode: r.errorCode, errorMessage: String(r.errorMessage ?? '').slice(0, 120), latencyMs: r.latencyMs })), 900)}`);

  const queue = await ai('/reviewer-queue');
  out.push(`reviewer queue counters, this API process only (HTTP ${queue.status}): ${cut(queue.json, 900)}`);

  if (flag('reviewer-probe')) {
    // One 16-token call per active Codex account: which of the three logins is alive. Each is its own login.
    for (const provider of providers.filter((x) => x.isActive)) {
      const t = await request('POST', `${API_BASE}/v1/admin/ai/providers/${encodeURIComponent(provider.code)}/test-model`, { model: 'gpt-6.1-sol' });
      out.push(`PROBE ${provider.code}: gpt-6.1-sol through its sidecar (HTTP ${t.status}) status=${t.json?.status} latencyMs=${t.json?.latencyMs} ${String(t.json?.errorMessage ?? '').split('\n')[0].slice(0, 160)}`);
    }
  }

  console.log(out.join('\n'));
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### Speaking reviewer route health\n\n\`\`\`\n${out.join('\n')}\n\`\`\`\n`);
  process.exit(0);
}

// ── --codex-token-check: one real small call per Codex account on its pasted access token ALONE (owner order 2026-10-21). ──
// The same admin check the dashboard's "Verify now" runs: the API asks that account's sidecar for one tiny `codex exec`
// ("Reply with the single word OK") using only the saved token, with no fallback to the stored login. Statuses only: the API never
// returns the token, so it cannot be printed here. Exit 1 when any saved token fails.
if (flag('codex-token-check')) {
  const accountsNow = async () => {
    const o = await request('GET', `${API_BASE}/v1/admin/ai/pipelines/overview?window=today`);
    if (o.status !== 200) throw new Error(`overview -> HTTP ${o.status}`);
    return (o.json?.subscriptionAccounts ?? []).filter((a) => a.group === 'codex');
  };
  const show = (a) => {
    const t = a.accessToken;
    return t?.hasToken
      ? `state=${t.state} last4=${t.last4} expires=${t.noExpiry ? 'never' : (t.expiresAt ?? '?')} daysLeft=${t.daysLeft ?? '-'} lastVerifyStatus=${t.lastVerifyStatus ?? '-'} lastVerifiedAt=${t.lastVerifiedAt ?? '-'} lastServedAt=${t.lastServedAt ?? '-'} lastFallbackAt=${t.lastFallbackAt ?? '-'}`
      : 'no token saved';
  };
  const out = [`codex access-token check at ${new Date().toISOString()}`];
  const before = await accountsNow();
  for (const a of before) out.push(`BEFORE ${a.providerCode}: ${show(a)}`);

  let passed = 0;
  let failed = 0;
  let routePassed = 0;
  let routeFailed = 0;
  for (const a of before.filter((x) => x.accessToken?.hasToken)) {
    const r = await request('POST', `${API_BASE}/v1/admin/ai/pipelines/accounts/${encodeURIComponent(a.providerCode)}/access-token/verify`, {});
    const c = r.json?.check;
    if (r.status === 200 && c?.accepted) {
      passed += 1;
      // The status in the response is read straight from the database (the overview below can be a minute old).
      out.push(`VERIFY ${a.providerCode}: OK (HTTP 200) check=${c.status} credential=${c.credential} model=${c.model} durationMs=${c.durationMs} responseLastVerifiedAt=${r.json?.status?.lastVerifiedAt ?? '-'}${c.message ? ` note=${String(c.message).slice(0, 160)}` : ''}`);
    } else {
      failed += 1;
      out.push(`VERIFY ${a.providerCode}: FAILED (HTTP ${r.status}) check=${c?.status ?? '-'} ${String(c?.message ?? JSON.stringify(r.json) ?? '').split('\n')[0].slice(0, 240)}`);
    }

    // The same tiny call through the dispatch path a live grade uses (the API attaches the saved token itself).
    const rt = await request('POST', `${API_BASE}/v1/admin/ai/pipelines/accounts/${encodeURIComponent(a.providerCode)}/access-token/verify-route`, {});
    const rc = rt.json?.check;
    if (rt.status === 200 && rc?.accepted) {
      routePassed += 1;
      out.push(`ROUTE ${a.providerCode}: OK (HTTP 200) check=${rc.status} credential=${rc.credential} model=${rc.model} durationMs=${rc.durationMs} responseLastServedAt=${rt.json?.status?.lastServedAt ?? '-'}`);
    } else {
      routeFailed += 1;
      out.push(`ROUTE ${a.providerCode}: FAILED (HTTP ${rt.status}) check=${rc?.status ?? '-'} ${String(rc?.message ?? JSON.stringify(rt.json) ?? '').split('\n')[0].slice(0, 240)}`);
    }
  }

  for (const a of await accountsNow()) out.push(`AFTER ${a.providerCode}: ${show(a)}`);
  const missing = before.filter((x) => !x.accessToken?.hasToken).map((x) => x.providerCode);
  out.push(`RESULT: ${passed} token(s) authenticated a live call (${failed} failed); ${routePassed} live-route call(s) served by the token (${routeFailed} failed)${missing.length ? `; no token saved for ${missing.join(', ')}` : ''}.`);
  console.log(out.join('\n'));
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### Codex access-token check\n\n\`\`\`\n${out.join('\n')}\n\`\`\`\n`);
  process.exit(failed > 0 || routeFailed > 0 || passed === 0 ? 1 : 0);
}

// ── --status: progress of the newest runs (counts and ids only; starts nothing) ──
if (flag('status')) {
  const runs = await api('GET', '/runs');
  if (runs.status !== 200) throw new Error(`runs -> HTTP ${runs.status}`);
  const lines = [`now ${new Date().toISOString()}; newest runs first`];
  for (const r of (runs.json ?? []).slice(0, Number.parseInt(arg('status-limit', '8'), 10) || 8)) {
    lines.push(`${r.id} ${r.status} scope=${r.scope} pilot=${r.pilot} repeats=${r.repeats} audio=${r.useAudio} created=${r.createdAt} finalized=${r.finalizedAt ?? '-'} ${line(r.progress)} grader=${r.graderVersion || '-'}`);
  }
  console.log(lines.join('\n'));
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### Speaking grader calibration: status\n\n\`\`\`\n${lines.join('\n')}\n\`\`\`\n`);
  process.exit(0);
}

// ── --list: the newest marked performances (ids, marks, overall; no transcript, no title, no learner) ──
if (flag('list')) {
  const expects = args('expect').map((text, i) => {
    const [marks, overall] = text.split(':');
    return { name: `expect#${i + 1}`, marks: marks.split(',').map((n) => Number.parseInt(n, 10)), overall: Number.parseInt(overall, 10) };
  });
  const overview = await api('GET', '/');
  const mocks = await api('GET', '/mocks');
  if (overview.status !== 200) throw new Error(`overview -> HTTP ${overview.status}`);
  if (mocks.status !== 200) throw new Error(`mocks -> HTTP ${mocks.status}`);
  const rows = [
    ...(overview.json.samples ?? []).map((s) => ({ kind: 'card', path: `/samples/${encodeURIComponent(s.id)}`, ...s })),
    ...(mocks.json.samples ?? []).map((s) => ({ kind: 'mock', path: `/mock-samples/${encodeURIComponent(s.id)}`, ...s })),
  ]
    .filter((s) => s.status === 'labelled')
    .sort((x, y) => String(y.labelledAt).localeCompare(String(x.labelledAt)))
    .slice(0, Number.parseInt(arg('list-limit', '40'), 10) || 40);
  const listing = [`marked performances, newest first (${rows.length} shown); criterion order: ${CODES.join('/')}`];
  for (const row of rows) {
    const detail = await api('GET', row.path);
    const label = detail.json?.label ?? null;
    const marks = label ? CODES.map((c) => label.scores?.[c]) : [];
    const hits = label
      ? expects.filter((e) => e.overall === label.overallScaled && CODES.every((c, i) => e.marks[i] === label.scores?.[c])).map((e) => e.name)
      : [];
    listing.push(`${row.kind} ${row.id} labelled ${row.labelledAt} audio=${row.hasAudio} usable=${row.usable !== false} marks=${marks.join('/') || 'n/a'} overall=${label?.overallScaled ?? 'n/a'}${hits.length ? ` MATCHES ${hits.join(',')}` : ''}`);
  }
  for (const e of expects) {
    const found = listing.filter((l) => l.includes(`MATCHES ${e.name}`) || l.includes(`,${e.name}`));
    listing.push(`${e.name} (${e.marks.join('/')}:${e.overall}) matched ${found.length} performance(s)`);
  }
  console.log(listing.join('\n'));
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### Speaking grader calibration: marked performances\n\n\`\`\`\n${listing.join('\n')}\n\`\`\`\n`);
  process.exit(0);
}

// ── --compare: before vs after, from finished runs (no new run, nothing graded) ──
if (flag('compare')) {
  const fetchRuns = async (ids) => {
    const views = [];
    for (const id of ids) {
      const res = await api('GET', `/runs/${encodeURIComponent(id)}`);
      if (res.status !== 200) throw new Error(`run ${id} -> HTTP ${res.status}`);
      if (res.json.status !== 'complete') throw new Error(`run ${id} is ${res.json.status}: finish it before comparing`);
      views.push(res.json);
    }
    return views;
  };
  const beforeIds = splitIds(arg('before'));
  const afterIds = splitIds(arg('after'));
  if (beforeIds.length === 0 || afterIds.length === 0) throw new Error('--compare needs --before <runId>[,<runId>] and --after <runId>[,<runId>].');
  const comparison = comparisonMarkdown(await fetchRuns(beforeIds), await fetchRuns(afterIds));
  writeFileSync('before-after-report.md', comparison);
  console.log(comparison);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${comparison}\n`);
  process.exit(0);
}

// --require-codex: refuse to grade unless the independent reviewer (the first Codex hop of the review plan) answers a real call.
// A blind calibration whose second assessor is the primary model again proves nothing about the review step.
if (flag('require-codex')) {
  const plan = await request('GET', `${API_BASE}/v1/admin/ai/pipelines`);
  const stage = (plan.json?.stages ?? []).find((x) => x.stageKey === 'speaking.grade.review');
  const hop = (stage?.hops ?? []).find((h) => String(h.providerCode ?? h.provider ?? '').includes('codex') && (h.enabled ?? true));
  if (!hop) {
    console.error('require-codex: the speaking.grade.review plan has no enabled Codex hop, so there is no independent reviewer.');
    process.exit(1);
  }
  const code = hop.providerCode ?? hop.provider;
  const t = await request('POST', `${API_BASE}/v1/admin/ai/providers/${encodeURIComponent(code)}/test-model`, { model: hop.model || 'gpt-6.1-sol' });
  if (t.json?.status !== 'ok') {
    console.error(`require-codex: ${code} did not answer a real call (status=${t.json?.status}; ${String(t.json?.errorMessage ?? '').split('\n')[0].slice(0, 160)}). Re-login the Codex sidecar, then run again. Nothing was graded.`);
    process.exit(1);
  }
  console.log(`require-codex: ${code} answered a real call (${t.json.latencyMs} ms); the independent reviewer is available.`);
}

// The saved Speaking grading and review plans this run grades under (version, routes, effort), so a report names the
// configuration its grades came from, not only the prompt and model each grade records.
{
  const plan = await request('GET', `${API_BASE}/v1/admin/ai/pipelines`);
  const lines = (plan.json?.stages ?? [])
    .filter((x) => x.stageKey === 'speaking.grade' || x.stageKey === 'speaking.grade.review')
    .map((x) => `${x.stageKey} plan v${x.version} (${x.source}${x.lastChange ? `, last change v${x.lastChange.version} ${x.lastChange.kind} ${x.lastChange.at}` : ''}): `
      + (x.hops ?? []).map((h) => `${h.provider}/${h.model ?? '-'} ${h.status}`).join(' > ')
      + (x.effortNote ? ` | ${x.effortNote}` : ''));
  const text = lines.length ? lines.join('\n') : `pipeline plans unavailable (HTTP ${plan.status})`;
  console.log(text);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### Speaking pipeline configuration at run start\n\n\`\`\`\n${text}\n\`\`\`\n`);
}

let runId = runIdArg;
if (!runId) {
  const created = await api('POST', '/runs', { repeats, useAudio, scope, pilot, ...(sampleIds.length ? { sampleIds } : {}) });
  if (created.status === 200) {
    runId = created.json.id;
    console.log(`started run ${runId}: scope=${created.json.scope} pilot=${created.json.pilot} repeats=${created.json.repeats} audio=${created.json.useAudio} ${line(created.json.progress)}`);
  } else if (created.status === 409 && sampleIds.length === 0) {
    const runs = await api('GET', '/runs');
    const running = (runs.json ?? []).find((r) => r.status === 'running');
    if (!running) throw new Error(`could not start a run (HTTP 409) and none is running: ${JSON.stringify(created.json).slice(0, 200)}`);
    runId = running.id;
    console.log(`resuming the running run ${runId}: ${line(running.progress)}`);
  } else {
    throw new Error(`could not start a run: HTTP ${created.status} ${JSON.stringify(created.json).slice(0, 200)}`);
  }
} else {
  console.log(`resuming run ${runId}`);
}

const deadline = Date.now() + maxMinutes * 60_000;
let lastLine = '';
let finished = false;
while (Date.now() < deadline) {
  const next = await api('POST', `/runs/${encodeURIComponent(runId)}/next${nextQuery}`);
  if (next.status !== 200) throw new Error(`next -> HTTP ${next.status} ${JSON.stringify(next.json).slice(0, 200)}`);
  const state = next.json.state;
  // A yield says what it yielded to (counts only), so a pilot that waits can be explained instead of guessed at.
  const load = state === 'yield' ? next.json.learnerLoad : null;
  const loadText = load
    ? ` | ${loadText0(load)}`
    : '';
  const text = `${state}: ${line(next.json.progress)}${loadText}`;
  if (text !== lastLine) {
    console.log(`${new Date().toISOString()} ${text}`);
    lastLine = text;
  }

  if (state === 'done' || state === 'complete') {
    finished = true;
    break;
  }

  // yield: a learner's grade is waiting, so look again soon; otherwise a grade takes a few minutes.
  await sleep((state === 'yield' ? Math.min(pollSeconds, 20) : pollSeconds) * 1000);
}

if (!finished) {
  console.log(`still in progress after ${maxMinutes} minutes: re-run with --run ${runId} (the grades keep running on the server)`);
  process.exit(0);
}

const finalised = await api('POST', `/runs/${encodeURIComponent(runId)}/finalize`);
if (finalised.status !== 200) throw new Error(`finalize -> HTTP ${finalised.status} ${JSON.stringify(finalised.json).slice(0, 200)}`);
const view = await api('GET', `/runs/${encodeURIComponent(runId)}`);
const report = view.json?.report;
// One copy named for the run (a second run must not overwrite the first's files) and the stable name the workflow uploads.
writeFileSync('grader-calibration-report.json', JSON.stringify(view.json, null, 2));
writeFileSync(`grader-calibration-report-${runId}.json`, JSON.stringify(view.json, null, 2));

if (!report) {
  console.log('the run finished but produced no report (no grade completed)');
  process.exit(0);
}

const pct = (rate) => `${(rate.share * 100).toFixed(0)}% [${(rate.low * 100).toFixed(0)}-${(rate.high * 100).toFixed(0)}]`;
const isPilot = report.verdict.mode === 'pilot';
const kind = view.json.scope === 'mock' ? 'Full Mock (combined grader)' : 'single cards';
const out = [];
out.push(`RUN ${runId} grader=${view.json.graderVersion} scope=${view.json.scope} pilot=${view.json.pilot} performances=${report.performances} grades=${report.observations} repeats=${report.repeats}`);
if (isPilot) {
  out.push('VERDICT: PILOT — cannot pass by design. An informational comparison on a small real sample: not statistical validation, and the Speaking score stays Provisional.');
} else {
  out.push(`VERDICT: ${report.verdict.passed ? 'PASS' : 'FAIL'}`);
}
for (const failure of report.verdict.failures) out.push(`  - ${failure}`);
for (const note of report.verdict.advisory ?? []) out.push(`  · ${note}`);
out.push('criterion            n   mean-err  bias   exact           within-1');
for (const c of report.criteria) {
  out.push(`${c.code.padEnd(20)} ${String(c.n).padStart(3)} ${String(c.mae).padStart(8)} ${String(c.bias).padStart(6)}   ${pct(c.exact).padEnd(15)} ${pct(c.adjacent)}`);
}
if (report.intelligibilityFromAudio) out.push(`intelligibility from audio: n=${report.intelligibilityFromAudio.n} mean-err=${report.intelligibilityFromAudio.mae} bias=${report.intelligibilityFromAudio.bias}`);
if (report.intelligibilityFromTranscript) out.push(`intelligibility from transcript: n=${report.intelligibilityFromTranscript.n} mean-err=${report.intelligibilityFromTranscript.mae} bias=${report.intelligibilityFromTranscript.bias}`);
out.push(`raw total: mean-err=${report.rawTotal.mae} bias=${report.rawTotal.bias}`);
const m = report.mapping;
out.push(`score today (v0 map): mean-err=${m.v0EndToEnd.mae} bias=${m.v0EndToEnd.bias} within40=${pct(m.v0EndToEnd.within40)}`);
out.push(`score with a fitted map (leave-one-out): mean-err=${m.leaveOneOut.mae} bias=${m.leaveOneOut.bias} within40=${pct(m.leaveOneOut.within40)}`);
out.push(`v0 map on the expert's own criteria: mean-err=${m.v0OnExpert.mae} bias=${m.v0OnExpert.bias}`);
out.push(`grade: exact=${pct(report.grade.exact)} within-1=${pct(report.grade.adjacent)}; pass/fail agreement=${pct(report.passFail.agreement)} false-pass=${pct(report.passFail.falsePass)} false-fail=${pct(report.passFail.falseFail)}`);
if (report.repeatability) {
  const r = report.repeatability;
  out.push(`repeatability: criterion-repeat=${pct(r.criterionRepeat)} score-within-20=${pct(r.scaledWithin20)} grade-stable=${pct(r.gradeStable)} pass-stable=${pct(r.passStable)}`);
}
out.push(`fitted map raw 0..39: ${m.fitted.join(',')}`);
if (report.graderVersions) {
  out.push('grades per exact grader version + model (the label is earned per exact version):');
  for (const [version, count] of Object.entries(report.graderVersions)) out.push(`  ${count} x ${version}`);
}
console.log(out.join('\n'));

// The full per-performance comparison (ids and numbers only): the expert's nine marks and overall beside every grade.
// A Pass? column shows the pass/fail (350) agreement of each grade — often the first thing an owner pilot reads.
const codes = report.criteria.map((c) => c.code);
const md = [];
md.push(`# Speaking grader calibration: run ${runId}`, '');
md.push(`Scope: ${kind}. Grader: ${view.json.graderVersion}. Performances ${report.performances}, grades ${report.observations}, repeats ${report.repeats}.`);
if (isPilot) {
  md.push('**OWNER PILOT — informational comparison; not statistical validation; the Speaking score stays Provisional. This run cannot pass by design.**', '');
} else {
  md.push(`Verdict: **${report.verdict.passed ? 'PASS' : 'FAIL'}**.`, '');
}
if (report.verdict.failures.length) md.push(...report.verdict.failures.map((f) => `- ${f}`), '');
if (report.verdict.advisory?.length) md.push(...report.verdict.advisory.map((a) => `· ${a}`), '');
md.push('## Expert vs grader, per performance', '');
md.push(`| Performance | Audio | Expert (${codes.map((c) => c.slice(0, 4)).join('/')}) | Expert raw | Expert /500 | Grade | Repeat | Grader criteria | Grader raw | Grader /500 (leave-one-out) | Grade | Error | Intelligibility from | Pass? |`);
md.push('| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |');
const passOf = (scaled) => (scaled >= 350 ? 'pass' : 'fail');
for (const p of report.detail ?? []) {
  const expert = codes.map((c) => p.expertScores[c]).join('/');
  if (!p.grades.length) {
    md.push(`| ${p.sampleId} | ${p.hasAudio ? 'yes' : 'no'} | ${expert} | ${p.expertRaw} | ${p.expertOverall} | ${p.expertGrade} | not graded | | | | | | | |`);
  }
  for (const g of p.grades) {
    const agree = passOf(g.scaledLeaveOneOut) === passOf(p.expertOverall) ? 'same' : 'DIFFERENT';
    md.push(`| ${p.sampleId} | ${p.hasAudio ? 'yes' : 'no'} | ${expert} | ${p.expertRaw} | ${p.expertOverall} | ${p.expertGrade} | ${g.repeat} | ${codes.map((c) => g.scores[c]).join('/')} | ${g.raw} | ${g.scaledLeaveOneOut} | ${g.grade} | ${g.scaledError > 0 ? '+' : ''}${g.scaledError} | ${g.intelligibilitySource} | ${agree} (${passOf(p.expertOverall)} vs ${passOf(g.scaledLeaveOneOut)}) |`);
  }
}
md.push('', '## Grade confusion (rows: expert grade A,B,C+,C,D,E; columns: grader grade)', '', '```');
for (const row of report.grade.confusion) md.push(row.join('\t'));
md.push('```', '');

// Where the gap to the expert comes from (layer by layer), the owner's 14 diagnostic items per grade, and repeatability.
md.push(attributionMarkdown(view.json), diagnosticMarkdown(view.json), repeatabilityMarkdown(view.json));
md.push('## Summary', '', '```', ...out, '```');
writeFileSync('grader-calibration-report.md', md.join('\n'));
writeFileSync(`grader-calibration-report-${runId}.md`, md.join('\n'));

if (process.env.GITHUB_STEP_SUMMARY) {
  appendFileSync(process.env.GITHUB_STEP_SUMMARY, `### Speaking grader calibration: ${isPilot ? 'PILOT (cannot pass by design)' : report.verdict.passed ? 'PASS' : 'FAIL'}\n\n\`\`\`\n${out.join('\n')}\n\`\`\`\n`);
}
