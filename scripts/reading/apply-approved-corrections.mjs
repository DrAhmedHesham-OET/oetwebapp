#!/usr/bin/env node
// Applies the owner-approved Reading key corrections and accepted alternatives (docs/READING-ACCURACY-AUDIT-2026-10-26.md)
// through the admin API. Published Reading papers are immutable, so each paper goes through the platform's own
// "new content revision" path: unpublish -> upsert -> publish. Re-mark jobs are requested first (their original key
// snapshot must still match the live key) and executed after the edit; the variant re-mark then credits answers that
// equal a newly accepted alternative (it only ever turns incorrect into correct).
//   node scripts/reading/apply-approved-corrections.mjs           read-only plan
//   node scripts/reading/apply-approved-corrections.mjs --apply   change production
// Env: OET_ADMIN_EMAIL + OET_ADMIN_PASSWORD (workflow secrets), OET_API_BASE (default production).
import { readFileSync } from 'node:fs';

const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const APPLY = process.argv.includes('--apply');
// MANIFEST names another file in this folder (for example the Nova repairs); the default is the 26 Oct key corrections.
const { items, reasonPrefix = 'Owner-approved answer-key correction 26 Oct 2026' } = JSON.parse(readFileSync(new URL(`./${process.env.MANIFEST || 'approved-corrections-2026-10-26.json'}`, import.meta.url), 'utf8'));
for (const i of items) if (i.payload.id !== i.questionId) throw new Error(`manifest id mismatch ${i.label}`);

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
async function api(method, path, body, retry = true) {
  const r = await fetch(`${API}${path}`, {
    method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (r.status === 401 && retry) { await signIn(); return api(method, path, body, false); }
  const text = await r.text();
  if (!r.ok) throw new Error(`${method} ${path} -> HTTP ${r.status}: ${text.slice(0, 300)}`);
  await new Promise((res) => setTimeout(res, 400)); // stay under the 30/min write limit
  return text ? JSON.parse(text) : null;
}
const norm = (v) => (v === undefined || v === '' ? null : v);
const liveQuestions = async (paperId) => {
  const s = await api('GET', `/v1/admin/papers/${paperId}/reading/structure`);
  return new Map(s.parts.flatMap((p) => p.questions).map((q) => [q.id, q]));
};
const stateOf = (i, q) => {
  if (!q) return 'missing';
  const now = [norm(q.correctAnswerJson), norm(q.acceptedSynonymsJson)];
  if (now[0] === i.oldCorrect && now[1] === norm(i.oldAccepted)) return 'todo';
  if (now[0] === i.newCorrect && now[1] === norm(i.newAccepted)) return 'done';
  return 'drift';
};

await signIn();
const papers = [...new Set(items.map((i) => i.paperId))];
let failed = false;
for (const paperId of papers) {
  const mine = items.filter((i) => i.paperId === paperId);
  const live = await liveQuestions(paperId);
  const states = mine.map((i) => stateOf(i, live.get(i.questionId)));
  const report = await api('GET', `/v1/admin/papers/${paperId}/reading/validate`);
  const errors = (report.issues ?? []).filter((x) => String(x.severity).toLowerCase() === 'error').length;
  console.log(`${mine[0].label.split(' ').slice(0, 2).join(' ')} paper=${paperId} questions=${mine.length} todo=${states.filter((s) => s === 'todo').length} done=${states.filter((s) => s === 'done').length} bad=${states.filter((s) => s !== 'todo' && s !== 'done').length} validateErrors=${errors}`);
  const todo = mine.filter((_, n) => states[n] === 'todo');
  if (states.some((s) => s !== 'todo' && s !== 'done') || errors > 0) { failed = true; console.log('  SKIP: key drifted or paper has validation errors; nothing changed here'); continue; }
  if (!APPLY || todo.length === 0) continue;

  for (const i of todo) {
    for (const r of i.remark) {
      const original = JSON.stringify({ correctAnswerJson: i.oldCorrect });
      // A re-mark may carry its own key (r.newCorrect): crediting an answer given to a stem that was shown wrongly, without making that answer a key.
      const fixed = JSON.stringify({ correctAnswerJson: r.newCorrect ?? i.newCorrect, ...(!r.newCorrect && i.newAccepted ? { acceptedSynonymsJson: i.newAccepted } : {}) });
      if (i.oldCorrect === i.newCorrect) continue;
      const job = await api('POST', '/v1/admin/assessment-governance/re-mark-jobs', {
        assessment: 'reading', attemptId: r.attemptId, questionRevisionId: i.questionId,
        reason: `${reasonPrefix}: ${i.label}${r.note ? ` - ${r.note}` : ''}`, originalKeySnapshotJson: original, newKeySnapshotJson: fixed,
      });
      await api('POST', `/v1/admin/assessment-governance/re-mark-jobs/${job.id}/approve`);
    }
  }
  await api('POST', `/v1/admin/papers/${paperId}/unpublish`);
  try {
    for (const i of todo) await api('POST', `/v1/admin/papers/${paperId}/reading/questions`, i.payload);
  } finally {
    await api('POST', `/v1/admin/papers/${paperId}/publish`); // never leave a paper unpublished
  }
  const after = await liveQuestions(paperId);
  const bad = todo.filter((i) => stateOf(i, after.get(i.questionId)) !== 'done');
  console.log(`  applied ${todo.length}; verified ${todo.length - bad.length}${bad.length ? ` MISMATCH ${bad.map((i) => i.label).join(', ')}` : ''}`);
  if (bad.length) failed = true;
}
if (APPLY && !failed) {
  // Listing (not just this run's jobs) so a run interrupted after the edits can be repeated safely.
  const open = (await api('GET', '/v1/admin/assessment-governance/re-mark-jobs?assessment=reading'))
    .filter((j) => j.status === 'Approved' && j.reason.startsWith(reasonPrefix));
  for (const j of open) console.log(`re-mark job ${j.id}:`, JSON.stringify((await api('POST', `/v1/admin/assessment-governance/re-mark-jobs/${j.id}/execute`)).affectedAttemptIds));
  console.log('variant re-mark:', JSON.stringify((await api('POST', '/v1/admin/reading/remark/run')).report));
}
console.log(APPLY ? (failed ? 'APPLY FINISHED WITH PROBLEMS' : 'APPLY OK') : failed ? 'PLAN: problems found' : 'PLAN OK (nothing changed)');
process.exit(failed ? 1 : 0);
