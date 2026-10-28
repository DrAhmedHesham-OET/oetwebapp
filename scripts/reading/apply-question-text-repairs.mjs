#!/usr/bin/env node
// Restores damaged question text (stem and options cut, split or swallowed when the paper was imported) to the wording printed in the
// part PDF, on the owner's approval of 28 Oct 2026 (docs/READING-FINAL-COMPLETION-2026-10-28.md section 7C). The key and the accepted
// answers are never touched, so no mark can change. A published paper is immutable, so each paper goes through the platform's own
// "new content revision" path: unpublish -> upsert -> publish (never left unpublished).
//   node scripts/reading/apply-question-text-repairs.mjs           read-only plan
//   node scripts/reading/apply-question-text-repairs.mjs --apply   change production
// Env: OET_ADMIN_EMAIL + OET_ADMIN_PASSWORD (workflow secrets), OET_API_BASE (default production), MANIFEST (file in this folder).
import { readFileSync } from 'node:fs';

const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const APPLY = process.argv.includes('--apply');
const { items } = JSON.parse(readFileSync(new URL(`./${process.env.MANIFEST || 'question-text-repairs-2026-10-28.json'}`, import.meta.url), 'utf8'));
for (const i of items) if (i.payload.id !== i.questionId) throw new Error(`manifest id mismatch ${i.label}`);

let token = '';
async function signIn() {
  const r = await fetch(`${API}/v1/auth/sign-in`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD, rememberMe: true }),
  });
  if (!r.ok) throw new Error(`sign-in HTTP ${r.status}`);
  token = (await r.json()).accessToken;
}
async function api(method, path, body, retry = true) {
  const r = await fetch(`${API}${path}`, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body === undefined ? undefined : JSON.stringify(body) });
  if (r.status === 401 && retry) { await signIn(); return api(method, path, body, false); }
  const text = await r.text();
  if (!r.ok) throw new Error(`${method} ${path} -> HTTP ${r.status}: ${text.slice(0, 300)}`);
  await new Promise((res) => setTimeout(res, 400)); // stay under the write limit
  return text ? JSON.parse(text) : null;
}
const live = async (paperId) => new Map((await api('GET', `/v1/admin/papers/${paperId}/reading/structure`)).parts.flatMap((p) => p.questions).map((q) => [q.id, q]));
const stateOf = (i, q) => {
  if (!q) return 'missing';
  if (q.correctAnswerJson !== i.key) return 'key-drift';
  if (q.stem === i.oldStem && q.optionsJson === i.oldOptions) return 'todo';
  if (q.stem === i.newStem && q.optionsJson === i.newOptions) return 'done';
  return 'drift';
};

await signIn();
let failed = false;
for (const paperId of [...new Set(items.map((i) => i.paperId))]) {
  const mine = items.filter((i) => i.paperId === paperId);
  const now = await live(paperId);
  const states = mine.map((i) => stateOf(i, now.get(i.questionId)));
  const report = await api('GET', `/v1/admin/papers/${paperId}/reading/validate`);
  const errs = (report.issues ?? []).filter((x) => String(x.severity).toLowerCase() === 'error');
  if (errs.length) console.log('  validate errors:', JSON.stringify(errs).slice(0, 500));
  // a missing supporting-sentence error is the very thing this run's payload saves, so it does not block the run (the publish gate re-checks it)
  const errors = errs.filter((x) => !(mine.every((i) => i.payload.evidenceSentence) && /evidence/i.test(JSON.stringify(x)))).length;
  console.log(`${mine[0].label} paper=${paperId} questions=${mine.length} todo=${states.filter((s) => s === 'todo').length} done=${states.filter((s) => s === 'done').length} bad=${states.filter((s) => s !== 'todo' && s !== 'done').length} validateErrors=${errors}`);
  const todo = mine.filter((_, n) => states[n] === 'todo');
  if (states.some((s) => s !== 'todo' && s !== 'done') || errors > 0) { failed = true; console.log('  SKIP: text or key drifted, or the paper has validation errors; nothing changed here'); continue; }
  if (!APPLY || todo.length === 0) continue;
  try { await api('POST', `/v1/admin/papers/${paperId}/unpublish`); } catch (e) { if (!/already in Draft/.test(e.message)) throw e; } // a half-finished earlier run left it in Draft
  try {
    for (const i of todo) await api('POST', `/v1/admin/papers/${paperId}/reading/questions`, i.payload);
  } finally {
    await api('POST', `/v1/admin/papers/${paperId}/publish`); // never leave a paper unpublished
  }
  const after = await live(paperId);
  const bad = todo.filter((i) => stateOf(i, after.get(i.questionId)) !== 'done');
  console.log(`  applied ${todo.length}; verified ${todo.length - bad.length}${bad.length ? ` MISMATCH ${bad.map((i) => i.label).join(', ')}` : ''}`);
  if (bad.length) failed = true;
}
console.log(APPLY ? (failed ? 'APPLY FINISHED WITH PROBLEMS' : 'APPLY OK') : failed ? 'PLAN: problems found' : 'PLAN OK (nothing changed)');
process.exit(failed ? 1 : 0);
