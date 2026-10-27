#!/usr/bin/env node
// Closes the held Source Evidence & Reasoning rows of named questions so the ai-worker writes them again on its next pass
// (POST /v1/admin/reading/reasoning/regenerate; the worker uses the Claude Max pool, never a paid API, and the same checks apply).
//   node scripts/reading/regenerate-reading-panels.mjs           lists what would be closed
//   node scripts/reading/regenerate-reading-panels.mjs --apply   closes the rows
// Env: OET_ADMIN_EMAIL + OET_ADMIN_PASSWORD (workflow secrets), OET_API_BASE (default production), MANIFEST (file in this folder).
import { readFileSync } from 'node:fs';

const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const APPLY = process.argv.includes('--apply');
const { items } = JSON.parse(readFileSync(new URL(`./${process.env.MANIFEST || 'regenerate-2026-10-28.json'}`, import.meta.url), 'utf8'));
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const s = await fetch(`${API}/v1/auth/sign-in`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD, rememberMe: true }) });
if (!s.ok) throw new Error(`sign-in HTTP ${s.status}`);
const token = (await s.json()).accessToken;
let closed = 0;
for (const i of items) {
  console.log(`${APPLY ? 'closing' : 'would close'}: ${i.label}`);
  if (!APPLY) continue;
  let r = await fetch(`${API}/v1/admin/reading/reasoning/regenerate`, { method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: JSON.stringify({ questionId: i.questionId }) });
  if (r.status === 429) { await sleep(20000); r = await fetch(`${API}/v1/admin/reading/reasoning/regenerate`, { method: 'POST', headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: JSON.stringify({ questionId: i.questionId }) }); }
  if (r.ok) closed += (await r.json()).superseded ?? 0; else console.log(`  FAILED HTTP ${r.status}`);
  await sleep(2200);
}
console.log(APPLY ? `CLOSED ${closed} row(s) for ${items.length} question(s)` : `PLAN OK (nothing changed): ${items.length} question(s)`);
