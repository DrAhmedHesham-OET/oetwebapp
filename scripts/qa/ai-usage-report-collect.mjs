#!/usr/bin/env node
// Read-only production collector for the owner's AI cost / reliability review (24 Oct 2026).
// Signs in as the CI admin, GETs the AI admin read endpoints and writes everything to ai-usage-report.json
// (uploaded as a private artifact, never printed: this repo's Actions logs are public while it is public).
// The only write is ONE optional model test (about $0.01) when TEST_ANTHROPIC_MODEL is set; no bulk processing,
// no report generation, no setting changes. Env: OET_ADMIN_EMAIL, OET_ADMIN_PASSWORD, OET_API_BASE (optional).
import { writeFileSync } from 'node:fs';

const base = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
let token = '';

async function signIn() {
  const r = await fetch(`${base}/v1/auth/sign-in`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web' },
    body: JSON.stringify({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD, rememberMe: false }),
    signal: AbortSignal.timeout(30000),
  });
  const body = await r.json().catch(() => ({}));
  if (!r.ok || !body.accessToken) throw new Error(`Admin sign-in failed: HTTP ${r.status}`);
  token = body.accessToken;
}

async function call(path, init) {
  try {
    const r = await fetch(`${base}${path}`, {
      ...init,
      headers: { Authorization: `Bearer ${token}`, ...(init?.body ? { 'Content-Type': 'application/json' } : {}) },
      signal: AbortSignal.timeout(90000),
    });
    const text = await r.text();
    let data = text;
    try { data = JSON.parse(text); } catch { /* keep text */ }
    return { ok: r.ok, status: r.status, data: r.ok ? data : String(text).slice(0, 400) };
  } catch (e) {
    return { ok: false, status: 0, data: String(e?.message ?? e).slice(0, 200) };
  }
}

await signIn();
const out = { collectedAt: new Date().toISOString(), base, reads: {} };
const get = async (name, path) => { out.reads[name] = { path, ...(await call(path)) }; };

await get('history', '/v1/admin/ai/reports/history?take=30');
const runs = out.reads.history.data?.runs ?? [];
// The stored daily reports for 22 and 23 Oct (and the newest run), each a full report payload.
const wanted = runs.filter((r) => /2026-10-2[1-4]|2[1-4] Oct/i.test(`${r.periodLabel} ${r.periodStart} ${r.periodEnd}`)).slice(0, 6);
for (const r of (wanted.length ? wanted : runs.slice(0, 4))) await get(`run:${r.id}`, `/v1/admin/ai/reports/runs/${r.id}`);

for (const w of ['today', '7d', '30d']) {
  await get(`overview:${w}`, `/v1/admin/ai/pipelines/overview?window=${w}`);
  await get(`cacheReport:${w}`, `/v1/admin/ai/pipelines/cache-report?window=${w}`);
  await get(`costBreakdown:${w}`, `/v1/admin/ai/pipelines/cost-breakdown?window=${w}`);
}
await get('reconciliation7d', '/v1/admin/ai/pipelines/cost-breakdown/reconciliation?window=7d');
await get('monitoring7d', '/v1/admin/ai/reports/monitoring?window=7d');
await get('accounts', '/v1/admin/ai/pipelines/accounts');
await get('pipelines', '/v1/admin/ai/pipelines');
await get('creditGrants', '/v1/admin/ai/pipelines/credit-grants');
await get('reviewerQueue', '/v1/admin/ai/reviewer-queue');
await get('circuits', '/v1/admin/ai/circuits');
await get('providers', '/v1/admin/ai/providers');
await get('embeddingUsage', '/v1/admin/ai/embeddings/usage?days=7');
await get('usageSummary', '/v1/admin/ai/usage/summary');
await get('usageTrend', '/v1/admin/ai/usage/trend');
await get('tunables', '/v1/admin/tunables');
await get('anthropicErrors', '/v1/admin/ai/usage?providerId=anthropic&pageSize=100');
await get('openaiRecent', '/v1/admin/ai/usage?providerId=openai&pageSize=500');
await get('voyageErrors', '/v1/admin/ai/usage?providerId=voyage&outcome=ProviderError&pageSize=100');
for (const f of ['writing.review', 'speaking.review', 'writing.grade', 'speaking.grade']) {
  await get(`ops:${f}`, `/v1/admin/ai/operations?featureCode=${f}&pageSize=200`);
}
await get('readingOps', '/v1/admin/ai/usage?featureCode=reading.reasoning&pageSize=200');

// Per-provider, per-day (UTC day key) aggregates by feature / model / outcome, paged read-only from the usage ledger.
out.aggregates = {};
const AGG = (process.env.AGG_PROVIDERS || 'writing-codex-sub,writing-codex-sub-2,writing-codex-sub-3,writing-codex-sub-4,anthropic').split(',');
const DAYS = (process.env.AGG_DAYS || '2026-10-21,2026-10-22,2026-10-23,2026-10-24').split(',');
for (const p of AGG) {
  for (const day of DAYS) {
    const by = {};
    const users = {};
    for (let page = 1; page <= 20; page++) {
      const r = await call(`/v1/admin/ai/usage?providerId=${p}&periodDayKey=${day}&pageSize=500&page=${page}`);
      const rows = r.ok ? (r.data?.rows ?? []) : [];
      for (const x of rows) {
        const k = `${x.featureCode}|${x.model}|${x.outcome}|${x.errorCode ?? ''}`;
        const b = (by[k] ??= { calls: 0, cost: 0, inTok: 0, outTok: 0, lat: 0, retries: 0, nullUser: 0 });
        b.calls++; b.cost += x.costEstimateUsd ?? 0; b.inTok += x.promptTokens ?? 0; b.outTok += x.completionTokens ?? 0;
        b.lat += x.latencyMs ?? 0; b.retries += x.retryCount ?? 0; if (!x.userId) b.nullUser++;
        const uk = `${x.featureCode}|${x.userId ?? 'none'}`;
        users[uk] = (users[uk] ?? 0) + 1;
      }
      if (rows.length < 500) break;
    }
    const perFeatureMaxPerUser = {};
    for (const [uk, n] of Object.entries(users)) {
      const f = uk.split('|')[0];
      const e = (perFeatureMaxPerUser[f] ??= { users: 0, maxCallsOneUser: 0 });
      e.users++; e.maxCallsOneUser = Math.max(e.maxCallsOneUser, n);
    }
    out.aggregates[`${p}|${day}`] = { by, perFeatureMaxPerUser };
  }
}

out.latest = {};
for (const p of ['openai-platform', 'voyage', 'writing-claude-sub', 'writing-claude-sub-2']) {
  const r = await call(`/v1/admin/ai/usage?providerId=${p}&pageSize=3`);
  out.latest[p] = (r.data?.rows ?? []).map((x) => ({ at: x.createdAt, feature: x.featureCode, model: x.model, outcome: x.outcome }));
}

if (process.env.TEST_ANTHROPIC_MODEL) {
  out.reads.anthropicModelTest = {
    path: 'POST /v1/admin/ai/providers/anthropic/test-model',
    ...(await call('/v1/admin/ai/providers/anthropic/test-model', {
      method: 'POST',
      body: JSON.stringify({ model: process.env.TEST_ANTHROPIC_MODEL }),
    })),
  };
}

writeFileSync('ai-usage-report.json', JSON.stringify(out));
const summary = Object.fromEntries(Object.entries(out.reads).map(([k, v]) => [k, v.ok ? v.status : `FAILED ${v.status}`]));
console.log(JSON.stringify(summary, null, 1));
