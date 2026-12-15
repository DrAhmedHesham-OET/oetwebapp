#!/usr/bin/env node
// Owner order (15 Dec 2026, chat: "Yes, remove API from grading order"): switch the paid Anthropic API hop OFF in the Writing and
// Speaking GRADING stages so the Claude Max pool answers first. Manual-dispatch workflow `ai-grading-api-off`, stored admin login,
// through the audited admin save (AiPipelineStore stays the only writer; a new saved version, revertible from AI Pipelines).
// Preview writes nothing; apply needs QA_CONFIRM_APPLY=yes. It never touches a Max hop, a reviewer stage, a key or a credit.
// The log carries stage keys, provider codes and versions only.
import * as api from './writing-prod-qa/api.mjs';

const APPLY = process.env.QA_CONFIRM_APPLY === 'yes';
const STAGES = ['writing.grade', 'speaking.grade'];
const API_HOP = 'anthropic';
const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
let failed = false;

const { stages = [] } = await admin.get('/v1/admin/ai/pipelines');
for (const key of STAGES) {
  const stage = stages.find((s) => s.stageKey === key);
  if (!stage) { console.log(`FAIL  ${key} stage not found`); failed = true; continue; }
  const order = stage.hops.map((h) => `${h.provider}${h.enabled ? '' : '(off)'}`).join(' > ');
  console.log(`${key} v${stage.version} before: ${order}`);
  const apiHop = stage.hops.find((h) => h.provider === API_HOP);
  if (!apiHop || !apiHop.enabled) { console.log(`PASS  ${key} API hop already off or absent`); continue; }
  const hops = stage.hops.map((h) => ({
    provider: h.provider, model: h.model, enabled: h.provider === API_HOP ? false : h.enabled,
    attempts: h.attempts, budgetSeconds: h.budgetSeconds, benchmarkRunId: null, effort: h.effort ?? null,
  }));
  if (!hops.some((h) => h.enabled && h.provider.startsWith('writing-claude-sub'))) {
    console.log(`FAIL  ${key} no enabled Claude Max hop would remain; refusing`); failed = true; continue;
  }
  if (!APPLY) { console.log(`PREVIEW  ${key} would switch ${API_HOP} off (no write)`); continue; }
  const saved = await admin.put(`/v1/admin/ai/pipelines/${key}`, {
    stageEnabled: stage.stageEnabled, hops, expectedVersion: stage.version,
    reason: 'Owner order 15 Dec 2026: remove the paid API from grading; Claude Max answers first.', confirmation: null,
  });
  console.log(`PASS  ${key} saved v${saved.version}`);
}
if (APPLY) {
  const after = (await admin.get('/v1/admin/ai/pipelines')).stages ?? [];
  for (const key of STAGES) {
    const s = after.find((x) => x.stageKey === key);
    console.log(`${key} v${s?.version} after: ${s?.hops.map((h) => `${h.provider}${h.enabled ? '' : '(off)'}`).join(' > ')} | next run starts on ${s?.nextRunStartsOn}`);
  }
}
process.exit(failed ? 1 : 0);
