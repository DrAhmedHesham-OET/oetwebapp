#!/usr/bin/env node
// Owner-ordered production check of the candidate Reading journey (27-28 Oct 2026), run on demand from Actions with the learner QA
// account (never in CI on a trigger). For each named paper it starts Part A only, Part B only, Part C only and a Full exam, answers a
// third of the questions with the approved key, a third wrongly and leaves a third blank, submits, reads the review and compares the
// result with what was answered: scope, question counts, Correct / Incorrect / Unanswered, the stored Source Evidence & Reasoning,
// and that a part which was not attempted is not returned. It writes only the QA learner's own attempts.
//   node scripts/reading/learner-reading-check.mjs
// Env: OET_ADMIN_EMAIL/PASSWORD (reads the approved keys), OET_CI_LEARNER_EMAIL/PASSWORD (the QA learner), PAPERS (comma-separated
// paper ids), OET_API_BASE (default production).
const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const papers = (process.env.PAPERS || '').split(',').map((s) => s.trim()).filter(Boolean);
if (papers.length === 0) throw new Error('PAPERS is empty');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function signIn(email, password) {
  const r = await fetch(`${API}/v1/auth/sign-in`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email, password, rememberMe: true }),
  });
  if (!r.ok) throw new Error(`sign-in HTTP ${r.status}: ${(await r.text()).slice(0, 160)}`);
  const body = await r.json();
  return body.accessToken;
}
const api = (token) => async (method, path, body, attempt = 0) => {
  const r = await fetch(`${API}${path}`, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body === undefined ? undefined : JSON.stringify(body) });
  if (r.status === 429 && attempt < 8) { await sleep(15000); return api(token)(method, path, body, attempt + 1); }
  const text = await r.text();
  let json = null; try { json = text ? JSON.parse(text) : null; } catch { /* not json */ }
  return { ok: r.ok, status: r.status, json, text };
};

const admin = api(await signIn(process.env.OET_ADMIN_EMAIL, process.env.OET_ADMIN_PASSWORD));
const learner = api(await signIn(process.env.OET_CI_LEARNER_EMAIL, process.env.OET_CI_LEARNER_PASSWORD));

let fails = 0;
const check = (ok, label, detail = '') => { if (!ok) fails++; console.log(`  ${ok ? 'PASS' : 'FAIL'}  ${label}${detail ? ` - ${detail}` : ''}`); };

for (const paperId of papers) {
  const s = await admin('GET', `/v1/admin/papers/${paperId}/reading/structure`);
  if (!s.ok) { fails++; console.log(`paper ${paperId}: structure HTTP ${s.status}`); continue; }
  const byPart = Object.fromEntries(s.json.parts.map((p) => [p.partCode, p.questions]));
  const title = (await admin('GET', `/v1/admin/papers/${paperId}`)).json?.title ?? paperId;
  console.log(`\n=== ${title} (${paperId}) ===`);

  for (const scenario of (process.env.SCENARIOS || 'A,B,C,FULL').split(',').map((x) => x.trim()).filter(Boolean)) {
    const parts = scenario === 'FULL' ? ['A', 'B', 'C'] : [scenario];
    const questions = parts.flatMap((p) => byPart[p] ?? []);
    console.log(`- ${scenario === 'FULL' ? 'Full exam' : `Part ${scenario} only`} (${questions.length} questions)`);
    const start = scenario === 'FULL'
      ? await learner('POST', `/v1/reading-papers/papers/${paperId}/attempts`)
      : await learner('POST', `/v1/reading-papers/papers/${paperId}/practice/parts/${scenario}`);
    if (!start.ok) { check(false, 'attempt started', `HTTP ${start.status} ${start.json?.code ?? ''} ${(start.json?.message ?? start.text).slice(0, 140)}`); continue; }
    const attemptId = start.json.attemptId ?? start.json.AttemptId;
    const expected = new Map();
    let n = 0;
    let locked = scenario !== 'FULL';
    for (const q of questions) {
      if (!locked && !(byPart.A ?? []).includes(q)) {
        // A full exam opens Parts B and C only after Part A is locked (and the break resumed).
        const lock = await learner('POST', `/v1/reading-papers/attempts/${attemptId}/part-a/lock`);
        if (lock.ok) await learner('POST', `/v1/reading-papers/attempts/${attemptId}/break/resume`);
        else console.log(`  part A lock HTTP ${lock.status} ${lock.json?.code ?? ''}`);
        locked = true;
      }
      const key = JSON.parse(q.correctAnswerJson);
      const mode = n % 3; n++;
      if (mode === 2) { expected.set(q.id, 'unanswered'); continue; }
      const letters = ['A', 'B', 'C', 'D'];
      const isLetter = typeof key === 'string' && /^[A-D]$/.test(key);
      const answer = mode === 0 ? key : isLetter ? letters.find((l) => l !== key) : 'zzz not an answer';
      const put = await learner('PUT', `/v1/reading-papers/attempts/${attemptId}/answers/${q.id}`, { userAnswerJson: JSON.stringify(answer), elapsedMs: 1500 });
      if (!put.ok && put.status !== 204) { check(false, `answer saved (${q.id.slice(0, 6)})`, `HTTP ${put.status} ${put.json?.code ?? ''}`); }
      expected.set(q.id, mode === 0 ? 'correct' : 'incorrect');
      await sleep(250);
    }
    const submit = await learner('POST', `/v1/reading-papers/attempts/${attemptId}/submit`);
    if (!submit.ok) { check(false, 'submitted', `HTTP ${submit.status} ${submit.json?.code ?? ''} ${(submit.json?.message ?? submit.text).slice(0, 140)}`); continue; }
    const review = await learner('GET', `/v1/reading-papers/attempts/${attemptId}/review`);
    if (!review.ok) { check(false, 'review loaded', `HTTP ${review.status}`); continue; }
    const r = review.json;
    const items = r.items ?? [];
    const want = (st) => [...expected.values()].filter((v) => v === st).length;
    const got = (st) => items.filter((i) => i.status === st).length;
    check(r.scope?.mode === (scenario === 'FULL' ? 'FULL' : `${scenario}_ONLY`), 'scope', r.scope?.mode);
    check(items.length === questions.length, 'question count', `${items.length} of ${questions.length}`);
    check(items.every((i) => parts.includes(i.partCode)), 'no question from a part that was not attempted');
    check((r.paperAssets ?? []).every((a) => parts.includes(a.part)), 'question papers returned only for the attempted parts', (r.paperAssets ?? []).map((a) => a.part).join(','));
    check(got('correct') === want('correct'), 'Correct', `${got('correct')} (expected ${want('correct')})`);
    check(got('incorrect') === want('incorrect'), 'Incorrect', `${got('incorrect')} (expected ${want('incorrect')})`);
    check(got('unanswered') === want('unanswered'), 'Unanswered (never shown as incorrect)', `${got('unanswered')} (expected ${want('unanswered')})`);
    const wrongStatus = items.filter((i) => expected.get(i.questionId) !== i.status);
    check(wrongStatus.length === 0, 'every question has the status it should', wrongStatus.slice(0, 4).map((i) => `Q${i.questionNumber}:${i.status}`).join(' '));
    check(items.every((i) => i.correctAnswer !== undefined && i.correctAnswer !== null), 'approved answer shown beside the learner answer');
    const ready = items.filter((i) => i.reasoningStatus === 'ready' && i.reasoning);
    const pending = items.filter((i) => i.reasoningStatus !== 'ready').map((i) => `Q${i.questionNumber}`);
    check(ready.length === items.length, 'Source Evidence & Reasoning present for every question', pending.length ? `missing ${pending.join(' ')}` : '');
    check(items.every((i) => !JSON.stringify(i.reasoning ?? {}).match(/Printed key|Official printed key/i)), 'no key-only placeholder text reaches the candidate');
    await sleep(1500);
  }
}
console.log(`\n${fails === 0 ? 'ALL PASS' : `${fails} CHECK(S) FAILED`}`);
process.exit(fails === 0 ? 0 : 1);
