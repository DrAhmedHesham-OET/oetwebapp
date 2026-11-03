#!/usr/bin/env node
// Applies the OET Online Reading 1-6 corrections (Atlas 16-21; owner academic handover of 3 Nov 2026, with the owner's rulings of
// 4 Nov 2026 on the conflicts that were flagged) through the admin API: stems, options, keys and accepted answers from
// online-1-6-corrections-2026-11-03.json, and, when PDF_ASSETS names them, the corrected question-paper PDFs as the primary
// question paper of their part. A published paper is immutable, so each paper goes through unpublish -> attach -> upsert -> publish;
// when the publish gate refuses the new revision the paper is put back exactly as it was and published again (never left in Draft).
// Re-mark jobs are requested before the key edit (their original key snapshot must still match) and executed after it. A re-mark that
// carries `credit` marks that one past answer correct (legacy credit for answers given to the original, ambiguous wording) without
// making it a key. Afterwards the variant re-mark credits past answers that equal a newly accepted alternative. E2 papers are not touched.
//   node scripts/reading/apply-online-1-6-corrections.mjs           read-only plan
//   node scripts/reading/apply-online-1-6-corrections.mjs --apply   change production
// Env: OET_ADMIN_EMAIL + OET_ADMIN_PASSWORD (workflow secrets), OET_API_BASE (default production), MANIFEST (file in this folder),
// PDF_ASSETS (optional JSON {"<paperId>:<part>": "<mediaAssetId>"}).
import { readFileSync } from 'node:fs';

const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const APPLY = process.argv.includes('--apply');
const { items, reasonPrefix } = JSON.parse(readFileSync(new URL(`./${process.env.MANIFEST || 'online-1-6-corrections-2026-11-03.json'}`, import.meta.url), 'utf8'));
const pdfAssets = JSON.parse(process.env.PDF_ASSETS || '{}');

let token = '';
async function signIn() {
  const r = await fetch(`${API}/v1/auth/sign-in`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD, rememberMe: true }),
  });
  if (!r.ok) throw new Error(`sign-in HTTP ${r.status}`);
  token = (await r.json()).accessToken;
  if (!token) throw new Error('sign-in returned no accessToken');
}
const sleep = (ms) => new Promise((res) => setTimeout(res, ms));
async function api(method, path, body, attempt = 0) {
  const r = await fetch(`${API}${path}`, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body === undefined ? undefined : JSON.stringify(body) });
  if (r.status === 401 && attempt < 1) { await signIn(); return api(method, path, body, attempt + 1); }
  if (r.status === 429 && attempt < 8) { await sleep(20000); return api(method, path, body, attempt + 1); }
  const text = await r.text();
  if (!r.ok) throw new Error(`${method} ${path} -> HTTP ${r.status}: ${text.slice(0, 400)}`);
  await sleep(400); // stay under the write limit
  return text ? JSON.parse(text) : null;
}
const norm = (v) => (v === undefined || v === '' ? null : v);
const FIELDS = ['stem', 'optionsJson', 'correctAnswerJson', 'acceptedSynonymsJson'];
const same = (q, want) => FIELDS.every((f) => norm(q[f]) === norm(want[f]));
const structure = async (paperId) => api('GET', `/v1/admin/papers/${paperId}/reading/structure`);
const questionsOf = (s) => new Map(s.parts.flatMap((p) => p.questions).map((q) => [q.id, q]));
// The admin structure response does not carry the evidence sentence, so it is compared only when present (production read-back
// of 3 Nov 2026 confirmed it is written by the upsert).
const evidenceOk = (q, i) => q.evidenceSentence === undefined || norm(q.evidenceSentence) === norm(i.new.evidenceSentence);
const stateOf = (i, q) => (!q ? 'missing' : same(q, i.new) && evidenceOk(q, i) ? 'done' : same(q, i.old) || same(q, i.new) ? 'todo' : 'drift');
const payloadOf = (q, over, reason) => ({
  id: q.id, readingPartId: q.readingPartId, readingTextId: q.readingTextId ?? null, displayOrder: q.displayOrder, points: q.points,
  questionType: q.questionType, stem: q.stem, optionsJson: q.optionsJson, correctAnswerJson: q.correctAnswerJson,
  acceptedSynonymsJson: q.acceptedSynonymsJson ?? null, caseSensitive: q.caseSensitive ?? false, explanationMarkdown: q.explanationMarkdown ?? null,
  skillTag: q.skillTag ?? null, difficulty: q.difficulty ?? null, evidenceSentence: q.evidenceSentence ?? null, paragraphIndex: q.paragraphIndex ?? null,
  distractorRationaleJson: q.distractorRationaleJson ?? null, readingSectionId: q.readingSectionId ?? null, boxExplanationsJson: q.boxExplanationsJson ?? null,
  ...over, acceptedVariantChangeReason: reason,
});

await signIn();
let failed = false;

// --legacy-credits: a governed re-mark grades the WHOLE attempt with the live keys plus its one override, so when one attempt had a
// key-fix re-mark after its legacy-credit re-mark, the later job graded the earlier question with the live key again. Once every new
// key is live, one legacy-credit job per such answer (live keys + that credit) leaves each attempt exactly as intended. Idempotent.
if (process.argv.includes('--legacy-credits')) {
  const prefix = `${reasonPrefix} (legacy credit)`;
  for (const i of items) for (const r of i.remark.filter((x) => x.credit)) {
    const q = questionsOf(await structure(i.paperId)).get(i.questionId);
    if (!q || !same(q, i.new)) { failed = true; console.log(`  SKIP ${i.label}: the corrected question is not live`); continue; }
    if (!APPLY) { console.log(`  would credit "${r.credit}" for ${i.label} attempt ${r.attemptId.slice(0, 8)}`); continue; }
    const job = await api('POST', '/v1/admin/assessment-governance/re-mark-jobs', {
      assessment: 'reading', attemptId: r.attemptId, questionRevisionId: i.questionId, reason: `${prefix}: ${i.label} - ${r.note}`,
      originalKeySnapshotJson: JSON.stringify({ correctAnswerJson: q.correctAnswerJson }), newKeySnapshotJson: JSON.stringify({ correctAnswerJson: JSON.stringify(r.credit) }),
    });
    await api('POST', `/v1/admin/assessment-governance/re-mark-jobs/${job.id}/approve`);
    console.log(`re-mark job ${job.id}: ${i.label} attempt ${r.attemptId.slice(0, 8)} credit ${r.credit} ->`, JSON.stringify((await api('POST', `/v1/admin/assessment-governance/re-mark-jobs/${job.id}/execute`)).affectedAttemptIds));
  }
  console.log(failed ? 'LEGACY CREDITS: problems' : APPLY ? 'LEGACY CREDITS OK' : 'LEGACY CREDITS PLAN OK');
  process.exit(failed ? 1 : 0);
}
const papers = [...new Set([...items.map((i) => i.paperId), ...Object.keys(pdfAssets).map((k) => k.split(':')[0])])];
for (const paperId of papers) {
  const mine = items.filter((i) => i.paperId === paperId);
  const s = await structure(paperId);
  const live = questionsOf(s);
  const states = mine.map((i) => stateOf(i, live.get(i.questionId)));
  const paper = await api('GET', `/v1/admin/papers/${paperId}`);
  const primary = (part) => (paper.assets ?? []).find((a) => String(a.role) === 'QuestionPaper' && a.isPrimary && a.part === part);
  const pdfs = Object.entries(pdfAssets).filter(([k]) => k.startsWith(`${paperId}:`)).map(([k, media]) => ({ part: k.split(':')[1], media, now: primary(k.split(':')[1]) }));
  const pdfTodo = pdfs.filter((p) => p.now?.mediaAssetId !== p.media);
  const report = await api('GET', `/v1/admin/papers/${paperId}/reading/validate`);
  const errors = (report.issues ?? []).filter((x) => String(x.severity).toLowerCase() === 'error');
  console.log(`${paper.title} paper=${paperId} questions=${mine.length} todo=${states.filter((x) => x === 'todo').length} done=${states.filter((x) => x === 'done').length} bad=${states.filter((x) => x !== 'todo' && x !== 'done').length} pdfs=${pdfs.length} pdfTodo=${pdfTodo.length} validateErrors=${errors.length}`);
  mine.forEach((i, n) => { if (states[n] !== 'todo' && states[n] !== 'done') console.log(`  DRIFT ${i.label}: ${states[n]}`); });
  for (const p of pdfs) if (!p.now) console.log(`  NO PRIMARY QUESTION PAPER for part ${p.part}`);
  if (errors.length) console.log('  validate errors:', JSON.stringify(errors).slice(0, 600));
  const todo = mine.filter((_, n) => states[n] === 'todo');
  if (states.some((x) => x !== 'todo' && x !== 'done') || errors.length || pdfs.some((p) => !p.now)) { failed = true; console.log('  SKIP: drift, a missing question paper or validation errors; nothing changed here'); continue; }
  if (!APPLY || (todo.length === 0 && pdfTodo.length === 0)) continue;

  for (const i of todo) {
    for (const r of i.remark) {
      const fixed = r.credit ? { correctAnswerJson: JSON.stringify(r.credit) } : { correctAnswerJson: i.new.correctAnswerJson, ...(i.new.acceptedSynonymsJson ? { acceptedSynonymsJson: i.new.acceptedSynonymsJson } : {}) };
      const job = await api('POST', '/v1/admin/assessment-governance/re-mark-jobs', {
        assessment: 'reading', attemptId: r.attemptId, questionRevisionId: i.questionId,
        reason: `${reasonPrefix}: ${i.label} - ${r.note}`, originalKeySnapshotJson: JSON.stringify({ correctAnswerJson: i.old.correctAnswerJson }), newKeySnapshotJson: JSON.stringify(fixed),
      });
      await api('POST', `/v1/admin/assessment-governance/re-mark-jobs/${job.id}/approve`);
      console.log(`  re-mark requested ${i.label} attempt ${r.attemptId.slice(0, 8)}${r.credit ? ` (credit ${r.credit})` : ''}`);
    }
  }
  const originals = todo.map((i) => payloadOf(live.get(i.questionId), {}, `${reasonPrefix}: restored after a refused publish`));
  await api('POST', `/v1/admin/papers/${paperId}/unpublish`);
  const attached = [];
  try {
    for (const p of pdfTodo) {
      const row = await api('POST', `/v1/admin/papers/${paperId}/assets`, { role: 'QuestionPaper', mediaAssetId: p.media, part: p.part, title: p.now.title, displayOrder: p.now.displayOrder, makePrimary: true });
      attached.push({ ...p, row });
      console.log(`  Part ${p.part}: corrected question paper ${p.media} attached as primary (was ${p.now.mediaAssetId})`);
    }
    for (const i of todo) {
      await api('POST', `/v1/admin/papers/${paperId}/reading/questions`, payloadOf(live.get(i.questionId), i.new, `${reasonPrefix}: ${i.label}`));
    }
    await api('POST', `/v1/admin/papers/${paperId}/publish`);
  } catch (e) {
    failed = true;
    console.log(`  REFUSED: ${e.message.slice(0, 600)}`);
    // The questions go back to their previous wording. A corrected question paper already attached stays primary: attaching the old
    // file again would create a new asset row without the stored page text, and a rerun of this script finds it already in place.
    console.log(`  restoring the previous question wording${attached.length ? `; the corrected question papers (${attached.map((a) => a.part).join(',')}) stay attached` : ''}`);
    for (const o of originals) await api('POST', `/v1/admin/papers/${paperId}/reading/questions`, o);
    await api('POST', `/v1/admin/papers/${paperId}/publish`);
    console.log('  published again');
    continue;
  }
  const after = questionsOf(await structure(paperId));
  const bad = todo.filter((i) => stateOf(i, after.get(i.questionId)) !== 'done');
  const afterPaper = await api('GET', `/v1/admin/papers/${paperId}`);
  const badPdf = pdfTodo.filter((p) => !(afterPaper.assets ?? []).some((a) => String(a.role) === 'QuestionPaper' && a.isPrimary && a.part === p.part && a.mediaAssetId === p.media));
  console.log(`  applied ${todo.length} questions and ${pdfTodo.length} question papers; verified ${todo.length - bad.length} + ${pdfTodo.length - badPdf.length}${bad.length || badPdf.length ? ` MISMATCH ${[...bad.map((i) => i.label), ...badPdf.map((p) => `PDF ${p.part}`)].join(', ')}` : ''}; status ${afterPaper.status}`);
  if (bad.length || badPdf.length) failed = true;
}
if (APPLY && !failed) {
  // Listing (not just this run's jobs) so a run interrupted after the edits can be repeated safely.
  const open = (await api('GET', '/v1/admin/assessment-governance/re-mark-jobs?assessment=reading'))
    .filter((j) => j.status === 'Approved' && j.reason.startsWith(reasonPrefix));
  for (const j of open) console.log(`re-mark job ${j.id}: ${j.reason.slice(reasonPrefix.length + 2, reasonPrefix.length + 120)} ->`, JSON.stringify((await api('POST', `/v1/admin/assessment-governance/re-mark-jobs/${j.id}/execute`)).affectedAttemptIds));
  console.log('variant re-mark:', JSON.stringify((await api('POST', '/v1/admin/reading/remark/run')).report));
}
console.log(APPLY ? (failed ? 'APPLY FINISHED WITH PROBLEMS' : 'APPLY OK') : failed ? 'PLAN: problems found' : 'PLAN OK (nothing changed)');
process.exit(failed ? 1 : 0);
