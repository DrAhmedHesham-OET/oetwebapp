#!/usr/bin/env node
// Writes reviewed "Source Evidence & Reasoning" panels (docs/READING-TUTOR-REVIEW-2026-10-26.md) through the existing admin route
// PUT /v1/admin/reading/reasoning/questions/{id}. Used where the paper's passages are page images the platform could not read as text
// (Atlas 16-18 Part B/C): the panel is written by a reviewer from the original page, so it carries the admin-reviewed mark and the
// ai-worker never replaces it. No model is called here.
//   node scripts/reading/apply-reviewed-panels.mjs           read-only plan
//   node scripts/reading/apply-reviewed-panels.mjs --apply   write the panels
// Env: OET_ADMIN_EMAIL + OET_ADMIN_PASSWORD (workflow secrets), OET_API_BASE (default production), MANIFEST (file in this folder).
// A panel is first sent with the server's own checks on. Only when the sole failure is that the quotation is not in the stored
// paper text (the passage is an image) is it sent again with the checks overridden; any other failure is reported and not written.
import { readFileSync } from 'node:fs';

const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const APPLY = process.argv.includes('--apply');
const { items } = JSON.parse(readFileSync(new URL(`./${process.env.MANIFEST || 'reviewed-panels-atlas-16-18-2026-10-27.json'}`, import.meta.url), 'utf8'));

let token = '';
async function signIn() {
  const r = await fetch(`${API}/v1/auth/sign-in`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD, rememberMe: true }),
  });
  if (!r.ok) throw new Error(`sign-in HTTP ${r.status}: ${(await r.text()).slice(0, 200)}`);
  token = (await r.json()).accessToken;
  if (!token) throw new Error('sign-in returned no accessToken');
}
const sleep = (ms) => new Promise((res) => setTimeout(res, ms));
async function call(method, path, body, attempt = 0) {
  const r = await fetch(`${API}${path}`, {
    method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (r.status === 401 && attempt < 1) { await signIn(); return call(method, path, body, attempt + 1); }
  if (r.status === 429 && attempt < 6) { await sleep(20000); return call(method, path, body, attempt + 1); }
  const text = await r.text();
  let json = null;
  try { json = text ? JSON.parse(text) : null; } catch { /* not json */ }
  return { ok: r.ok, status: r.status, json, text };
}

await signIn();
let failed = false;
const byPaper = Map.groupBy(items, (i) => i.paperId);
for (const [paperId, mine] of byPaper) {
  const structure = await call('GET', `/v1/admin/papers/${paperId}/reading/structure`);
  if (!structure.ok) { console.log(`paper ${paperId}: structure HTTP ${structure.status}`); failed = true; continue; }
  const live = new Map(structure.json.parts.flatMap((p) => p.questions).map((q) => [q.id, q]));
  const drift = mine.filter((i) => live.get(i.questionId)?.correctAnswerJson !== i.expectedKey);
  const coverage = await call('GET', `/v1/admin/reading/reasoning/coverage?paperId=${paperId}`);
  const row = coverage.json?.byPaper?.[0];
  console.log(`Atlas ${mine[0].paper} paper=${paperId} panels=${mine.length} keyDrift=${drift.length}${row ? ` now validated=${row.validated} held=${row.needsReview} pending=${row.pending}` : ''}`);
  for (const i of drift) console.log(`  DRIFT Q${i.number}: live key ${live.get(i.questionId)?.correctAnswerJson ?? 'missing'}, panel written for ${i.expectedKey}`);
  if (drift.length) { failed = true; continue; }
  if (!APPLY) continue;

  let saved = 0; let overridden = 0;
  for (const i of mine) {
    const body = { sourceReference: i.sourceReference, sourceEvidence: i.sourceEvidence, meaning: i.meaning, whyCorrect: i.whyCorrect, whyNotOthers: i.whyNotOthers, overrideChecks: false };
    let res = await call('PUT', `/v1/admin/reading/reasoning/questions/${i.questionId}`, body);
    await sleep(2200); // the write limit is per user per minute
    // Only a failure the item names may be overridden (default: the quotation, because the passage is an image); every other failure is reported.
    // STRICT=yes never overrides: a panel is stored only when it passes every check (used to replace an override once the passage text is stored).
    if (!res.ok && process.env.STRICT !== 'yes' && (i.overrideOn ?? ['quote_not_in_source']).includes(res.json?.code)) {
      res = await call('PUT', `/v1/admin/reading/reasoning/questions/${i.questionId}`, { ...body, overrideChecks: true });
      await sleep(2200);
      if (res.ok) overridden++;
    }
    if (res.ok) saved++;
    else { failed = true; console.log(`  NOT SAVED Q${i.number} (${i.part}): HTTP ${res.status} ${res.json?.code ?? ''} ${(res.json?.message ?? res.text).slice(0, 160)}`); }
  }
  console.log(`  saved ${saved}/${mine.length} (${overridden} with one named check overridden: the quotation for a page image, or the answer words for an answer the passage implies without stating)`);
}
console.log(APPLY ? (failed ? 'APPLY FINISHED WITH PROBLEMS' : 'APPLY OK') : failed ? 'PLAN: problems found' : 'PLAN OK (nothing changed)');
process.exit(failed ? 1 : 0);
