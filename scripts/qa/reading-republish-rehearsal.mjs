#!/usr/bin/env node
// Owner-ordered (10 Dec 2026, "Controlled test republish") rehearsal of Reading pending-attempt safety (package RPA-2026-12-09-v2, G2).
// Manual-dispatch workflow only (reading-republish-rehearsal), never a trigger. It changes NO real paper and touches NO real learner:
//   1. clones one published paper into a "[RRH TEST]" copy (the source is only read), gives one Part A question of the COPY a
//      two-blank key with an authored alternative, publishes the copy,
//   2. provisions disposable synthetic learners (with and without Reading credits) and starts a full-exam attempt for each with saved
//      answers in Parts A, B and C, typed-then-cleared answers included,
//   3. republishes the COPY while the open attempts wait (Unpublish -> change one answer key -> Publish),
//   4. checks the same attempts keep their saved answers (also after a fresh sign-in), are marked from the answer keys of the revision
//      they started on, survive simultaneous submits with identical counts, refuse late autosaves, and leave every credit unchanged,
//   5. (10 Dec 2026, owner decisions R3/R1) also checks FULL PINNING: the player, the question count and the post-submit review show the
//      revision the attempt started on (the changed question keeps its old wording and key), then rehearses the guarded apply and its
//      rollback on the copy (preview, refusal without the confirmation, apply with its backup, rollback to a new revision),
//   6. hides and archives the copy and purges the learners.
// Extended (12 Dec 2026 remaining-actions list, G2 matrix) with: finished attempts that must not change across the republish (G2-09,
// RPA-03), a Part B practice open across an out-of-scope change (G2-03), parallel autosave and submit (G2-06), a stale row refusing
// the whole apply and a refused rollback after a later revision (G2-10), and the hidden Sample 1 absent from a learner's list (RPA-04).
// Extended again (13 Dec 2026): exact counts and the 30/42 = 350 anchor, every stored accepted variant, two-blank answers, immediate
// results, review statuses and part scope, question-paper PDFs from the player and the review, a 5-minute mini-test left to expire,
// and a free journey on the test copy only when the source paper is a free-sample paper (the clone keeps its tags; no switch, tag or
// catalogue changes, no trial claim, no other paper attempted). Not covered: a full-exam timeout, damaged snapshots (G2-07).
// No payment is made. Output: ids, statuses, counts and scores only; never a stem, key, answer, e-mail address, password or token.
//   node scripts/qa/reading-republish-rehearsal.mjs        env: OET_ADMIN_EMAIL/PASSWORD, SOURCE_PAPER_ID
import { randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const SOURCE = (process.env.SOURCE_PAPER_ID || '').trim();
const NEW_STEM = 'RRH changed wording of this question';
const MULTI_KEY = 'rrh alpha; rrh beta';
const MULTI_ALT = 'rrh alpha and rrh beta';
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, checks: [], cleanup: [], info: {} };

// The owner's requirement list, each answered by the checks above it: FAIL on any failed check, PASS only when the run finished and
// every one of its checks passed, otherwise NOT VERIFIED.
const REQUIREMENTS = [
  ['concurrent submission and late autosave', (c) => /^(P4|G2-06[bcd])$/.test(c.ref)],
  ['scoring accuracy', (c) => /^(RPA-03|SCALE-1|P6|P9)$/.test(c.ref)],
  ['accepted alternative answers', (c) => c.ref === 'ALT-1'],
  ['multi-blank answers', (c) => c.ref.startsWith('MB-')],
  ['immediate results', (c) => c.ref === 'IMM-1'],
  ['autosave, including clearing', (c) => /^(A3|A5|CLR-1|G2-06a)$/.test(c.ref)],
  ['resume after a fresh sign-in', (c) => c.ref === 'RES-1'],
  ['review screens', (c) => c.ref.startsWith('REV-')],
  ['question-paper PDFs', (c) => c.ref.startsWith('PDF-')],
  ['paid journey', (c) => c.name.startsWith('credited:')],
  ['free journey', (c) => c.ref.startsWith('FREE-') || c.name.startsWith('free:')],
  ['mini-test timeout and expiry', (c) => c.ref.startsWith('TO-')],
];

function record(ref, name, status, detail = '') {
  report.checks.push({ ref, name, status, detail });
  console.log(`${status}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
  return status === 'PASS';
}
const check = (ref, name, pass, detail) => record(ref, name, pass ? 'PASS' : 'FAIL', detail);
const skip = (ref, name, reason) => record(ref, name, 'NOT VERIFIED', reason);

/** Admin call that never throws: { ok, json, err }. Retries a rate limit. */
async function adm(fn, attempt = 0) {
  try {
    return { ok: true, json: await fn() };
  } catch (e) {
    const msg = String(e?.message ?? e);
    if (/429/.test(msg) && attempt < 6) { await sleep(15_000); return adm(fn, attempt + 1); }
    return { ok: false, json: null, err: `${msg} ${e?.detail ?? ''}`.trim().slice(0, 420) };
  }
}

// `around` wraps every sign-in this session makes (the first and each renewal): a disposable learner that needs the device exemption passes a
// wrapper that adds the exemption just before the sign-in and withdraws it right after, so it is on the shared list only while it signs in.
async function learnerSession(email, password, deviceId, around = (run) => run()) {
  const base = { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web', 'X-OET-Device-Id': deviceId };
  let token = null;
  let signingIn = null;
  const signIn = () => (signingIn ??= around(async () => {
    const response = await fetch(`${API_URL}/v1/auth/sign-in`, {
      method: 'POST', headers: base, body: JSON.stringify({ email, password, rememberMe: false }),
    });
    const body = await response.json().catch(() => null);
    if (!response.ok || !body?.accessToken) throw new Error(`learner sign-in HTTP ${response.status} ${body?.code ?? ''}`.trim());
    token = body.accessToken;
  }).finally(() => { signingIn = null; }));
  await signIn();
  // A rate limit waits; an expired access token signs in again once (the run outlives it).
  async function send(method, path, payload, extra) {
    let renewed = false;
    for (let attempt = 0; ; attempt += 1) {
      const result = await fetch(`${API_URL}${path}`, {
        method, headers: { ...base, Authorization: `Bearer ${token}`, ...extra }, body: payload === undefined ? undefined : JSON.stringify(payload),
      });
      if (result.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      if (result.status === 401 && !renewed) { renewed = true; await signIn(); continue; }
      return result;
    }
  }
  async function call(method, path, payload, extra) {
    const result = await send(method, path, payload, extra);
    return { ok: result.ok, status: result.status, json: await result.json().catch(() => null) };
  }
  /** True when the document really downloads as a PDF. */
  call.pdf = async (path) => {
    const result = await send('GET', path);
    const head = Buffer.from(await result.arrayBuffer()).subarray(0, 4).toString('latin1');
    return result.status === 200 && /application\/pdf/i.test(result.headers.get('content-type') ?? '') && head === '%PDF';
  };
  return call;
}

// A cloned paper starts every question in Draft; publishing needs each one at Published (the normal review chain, no override).
const REVIEW_CHAIN = [1, 2, 3, 4, 5]; // AcademicReview, MedicalReview, LanguageReview, Pilot, Published
async function advanceToPublished(admin, paperId, questions) {
  for (const q of questions) {
    for (const toState of REVIEW_CHAIN) {
      const r = await adm(() => admin.post(`/v1/admin/papers/${paperId}/reading/questions/${q.id}/review-transition`, {
        toState, note: 'Owner-ordered Reading republish rehearsal (test copy)', isAdminOverride: false,
      }));
      if (!r.ok && !/already in|Cannot transition/i.test(r.err ?? '')) { return `question ${q.displayOrder ?? ''}: ${r.err}`; }
    }
  }
  return null;
}

const code = (r) => `HTTP ${r.status} ${r.json?.code ?? ''}`.trim();
const diffKeys = (a, b) => [...new Set([...Object.keys(a ?? {}), ...Object.keys(b ?? {})])]
  .filter((k) => JSON.stringify(a?.[k]) !== JSON.stringify(b?.[k]));
const parse = (text) => { try { return JSON.parse(text); } catch { return undefined; } };
const isLetter = (value) => typeof value === 'string' && /^[A-D]$/.test(value);
const wrongFor = (key) => (isLetter(key) ? ['A', 'B', 'C', 'D'].find((l) => l !== key) : 'zzz not an answer');

const put = (lane, attemptId, questionId, value) => lane.call('PUT', `/v1/reading-papers/attempts/${attemptId}/answers/${questionId}`,
  { userAnswerJson: JSON.stringify(value), elapsedMs: 1500 });
const submit = (lane, attemptId, idempotencyKey) => lane.call('POST', `/v1/reading-papers/attempts/${attemptId}/submit`, undefined,
  idempotencyKey && { 'Idempotency-Key': idempotencyKey });
const view = async (lane, attemptId) => (await lane.call('GET', `/v1/reading-papers/attempts/${attemptId}`)).json;
const balances = async (lane) => (await lane.call('GET', '/v1/me/ai-package-credits')).json;
const stored = (attempt, questionId) => (attempt?.answers ?? []).find((a) => a.readingQuestionId === questionId)?.userAnswerJson;
const answersOf = (attempt) => JSON.stringify((attempt?.answers ?? []).map((a) => [a.readingQuestionId, a.userAnswerJson]).sort());
const holdsSaved = (attempt, lane) => (attempt?.answers ?? []).length === lane.saved.size
  && attempt.answers.every((a) => lane.saved.get(a.readingQuestionId) === a.userAnswerJson);
/** raw/correct/incorrect/unanswered, as a submit response or a review summary states them. */
const counts = (r) => [r?.rawScore, r?.correctCount, r?.incorrectCount, r?.unansweredCount].join('/');
/** The same four numbers as the saved answers require (one mark per question). */
const wanted = (marks, total) => {
  const n = (status) => [...marks.values()].filter((v) => v === status).length;
  return [n('correct'), n('correct'), n('incorrect'), total - n('correct') - n('incorrect')].join('/');
};

/** Every stored accepted variant of a text question, each as one full answer. */
function variantsOf(q) {
  const key = parse(q.correctAnswerJson);
  const list = parse(q.acceptedSynonymsJson ?? 'null');
  if (!list || isLetter(key)) return [];
  if (typeof key === 'string') return Array.isArray(list) ? list : [];
  return Object.keys(key ?? {}).flatMap((label) => (Array.isArray(list) ? list : list[label] ?? []).map((v) => ({ ...key, [label]: v })));
}

async function pdfs(ref, name, lane, assets, parts = ['A', 'B', 'C']) {
  const got = [];
  for (const a of assets ?? []) got.push({ part: a.part, ok: await lane.call.pdf(a.downloadPath) });
  return check(ref, name, parts.every((p) => got.some((g) => g.part?.startsWith(p))) && got.every((g) => g.ok),
    got.map((g) => `${g.part}:${g.ok ? 'pdf' : 'NOT-A-PDF'}`).join(' ') || 'no documents');
}

/** A stored result as the learner reads it: status, raw score, the per-question marks and the review totals. */
async function result(lane, attemptId) {
  const attempt = await lane.call('GET', `/v1/reading-papers/attempts/${attemptId}`);
  const review = await lane.call('GET', `/v1/reading-papers/attempts/${attemptId}/review`);
  const marks = (review.json?.items ?? []).map((i) => `${i.questionId}:${i.status}`).sort();
  return { status: attempt.json?.status, raw: attempt.json?.RawScore ?? attempt.json?.rawScore ?? null, marks, summary: review.json?.summary, ok: attempt.ok && review.ok };
}
const sameResult = (a, b) => a.ok && b.ok && a.status === b.status && a.raw === b.raw && a.marks.join() === b.marks.join();

export async function main() {
  if (!SOURCE) throw new Error('SOURCE_PAPER_ID is missing');
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  let testPaper = null;
  let completed = false;
  const learners = [];
  try {
    // ── 1. the test copy ────────────────────────────────────────────────────────
    const src = await adm(() => admin.get(`/v1/admin/papers/${SOURCE}`));
    if (!check('S0', 'source paper readable', src.ok, src.err)) return;
    const professionId = src.json?.appliesToAllProfessions ? 'medicine' : String(src.json?.professionId ?? 'medicine').toLowerCase();
    report.info.professionId = professionId;

    const clone = await adm(() => admin.post(`/v1/admin/papers/${SOURCE}/reading/clone`, {
      title: `[RRH TEST ${RUN_KEY}] republish rehearsal copy`, slug: `rrh-test-${RUN_KEY}`.toLowerCase(),
    }));
    if (!check('S1', 'test copy cloned (source untouched)', clone.ok && clone.json?.paperId, clone.err)) return;
    testPaper = clone.json.paperId;
    report.info.testPaperId = testPaper;

    const readStructure = () => adm(() => admin.get(`/v1/admin/papers/${testPaper}/reading/structure`));
    let structure = await readStructure();

    // Two-blank answers: the last Part A text question of the COPY gets a two-part key with one authored alternative (never
    // the question whose key changes later, nor the one used for the cleared answer).
    const partA = (structure.json?.parts ?? []).find((p) => p.partCode === 'A');
    const multi = (partA?.questions ?? []).filter((q, i) => i % 3 !== 0 && i !== 2
      && typeof parse(q.correctAnswerJson) === 'string' && !isLetter(parse(q.correctAnswerJson))).at(-1);
    const sourceTwoPart = (partA?.questions ?? []).filter((q) => q.id !== multi?.id && /;/.test(q.correctAnswerJson ?? '')).length;
    const made = multi && await adm(() => admin.post(`/v1/admin/papers/${testPaper}/reading/questions`, {
      ...multi, readingPartId: multi.readingPartId ?? partA.id, correctAnswerJson: JSON.stringify(MULTI_KEY),
      acceptedSynonymsJson: JSON.stringify([MULTI_ALT]), acceptedVariantChangeReason: 'Owner-ordered Reading rehearsal: two-blank check on the test copy',
      evidenceSentence: multi.evidenceSentence || 'RRH rehearsal evidence sentence for the two-blank question.',
      explanationMarkdown: multi.explanationMarkdown || 'RRH rehearsal rationale.',
    }));
    check('S1a', 'one Part A question of the copy given a two-blank key with an authored alternative', made?.ok, made ? made.err : 'no Part A text question');
    structure = await readStructure();

    const allQuestions = (structure.json?.parts ?? []).flatMap((p) => p.questions ?? []);
    const advanceError = await advanceToPublished(admin, testPaper, allQuestions);
    check('S1b', 'every copied question advanced to Published through the normal review chain', !advanceError, advanceError ?? `${allQuestions.length} questions`);
    const pub1 = await adm(() => admin.post(`/v1/admin/papers/${testPaper}/publish`));
    if (!check('S2', 'test copy published', pub1.ok, pub1.err)) return;
    const vis = await adm(() => admin.post(`/v1/admin/papers/${testPaper}/candidate-visible?visible=true`));
    check('S3', 'test copy made attemptable for the disposable learners', vis.ok, vis.err);

    const exp1 = await adm(() => admin.post('/v1/admin/reading/revision-export', { paperIds: [testPaper] }));
    const rev1 = exp1.json?.questions?.[0]?.paper_revision_id ?? null;
    check('S4', 'revision 1 recorded', exp1.ok && rev1, exp1.err);
    const snap1 = exp1.json?.paper_revisions?.find((r) => r.paper_id === testPaper && r.is_current);
    check('S5', 'publish stored the answer-key snapshot of revision 1', snap1?.snapshot_present === true, `snapshot_present=${snap1?.snapshot_present}`);

    const parts = Object.fromEntries((structure.json?.parts ?? []).map((p) => [p.partCode, p]));
    const qA = parts.A?.questions ?? [];
    const qB = parts.B?.questions ?? [];
    const qC = parts.C?.questions ?? [];
    const total = qA.length + qB.length + qC.length;
    check('S6', 'copy has 20 / 6 / 16 questions', qA.length === 20 && qB.length === 6 && qC.length === 16, `${qA.length}/${qB.length}/${qC.length}`);
    // The question whose key will change: a Part A text answer the learners get RIGHT under the original key.
    const changed = qA.filter((q, i) => i % 3 === 0).find((q) => typeof parse(q.correctAnswerJson) === 'string');
    if (!check('S7', 'a Part A question exists to change the key of', Boolean(changed))) return;

    /** Puts the lane's learner on the device exemption list only while `run` (its sign-in) executes, and withdraws it at once.
     * The exemption is read only at a fresh sign-in (the token it returns keeps working), and the list is one shared setting of 2000 characters. */
    async function withDeviceExemption(lane, run) {
      const path = `/v1/admin/users/${lane.userId}/security/device-exemption`;
      lane.exempt = true;
      try {
        const added = await adm(() => admin.post(path, { exempt: true }));
        if (!added.ok) throw new Error(`device exemption not applied: ${added.err}`);
        return await run();
      } finally {
        const withdrawn = await adm(() => admin.post(path, { exempt: false }));
        if (withdrawn.ok) lane.exempt = false;
        else report.cleanup.push(`EXEMPTION NOT WITHDRAWN ${lane.userId}: ${withdrawn.err}`);
      }
    }

    /** A disposable learner, optionally with the full-practice plan, signed in. */
    async function provision(lane) {
      const password = `Qa-${randomBytes(18).toString('base64url')}`;
      console.log(`::add-mask::${password}`);
      const email = syntheticEmail(RUN_KEY, `rrh-${lane.key}`);
      const { userId } = await api.createLearner(admin, { email, name: `WQA reading-republish ${lane.key} ${RUN_KEY}`, professionId, password });
      Object.assign(lane, { userId, email, password, deviceId: deriveDeviceId(`${RUN_KEY}:rrh-${lane.key}`) });
      learners.push(lane); // the same object, so the attempt id set later is seen by the later phases
      if (!lane.noPlan) {
        const grant = await adm(() => admin.post(`/v1/admin/users/${userId}/access/packages`, {
          planCode: `full-practice-${professionId}`, makePrimary: true, grantIncludedCredits: lane.credits, overrideProfessionMismatch: false, examMode: 'computer',
          reason: 'Owner-ordered Reading republish rehearsal (disposable account)',
        }));
        check('L1', `${lane.key}: plan granted`, grant.ok, grant.err);
      }
      try {
        lane.call = await learnerSession(email, password, lane.deviceId);
      } catch (e) {
        if (!/device_verification_required/.test(String(e.message))) throw e;
        // A fresh disposable learner met the device e-mail-code step (the runner's address is flagged by IP intelligence). Exempting an
        // account from it is a security setting, so it happens ONLY when the dispatcher passed exempt_disposable_accounts=yes with the
        // owner's approval; otherwise the run stops here, cleans up and says why.
        if ((process.env.RRH_EXEMPT_DISPOSABLE ?? '').trim().toLowerCase() !== 'yes') {
          throw new Error('device_verification_required: a fresh disposable learner met the device step; re-dispatch with exempt_disposable_accounts=yes only with the owner approval');
        }
        // Exempt THIS run's own synthetic account through the audited admin action, but only around each of its sign-ins (this one, RES-1,
        // FREE-3 and any renewal after a 401). The saved list is not touched by the account purge, so the cleanup still withdraws as a safety.
        lane.around = (run) => withDeviceExemption(lane, run);
        lane.call = await learnerSession(email, password, lane.deviceId, lane.around);
        check('L1b', `${lane.key}: disposable learner signed in under a sign-in-scoped device exemption (audited admin action)`, lane.exempt === false, lane.exempt ? 'still on the exemption list' : '');
      }
    }

    // ── 2. disposable learners with an open attempt each ──────────────────────
    // Lanes with answerAll (question index -> 0 right, 1 wrong) answer every question and submit before the republish: their stored
    // results must never move. 'anchor' gets exactly 30 of 42.
    const lanes = [{ key: 'credited', credits: true }, { key: 'uncredited', credits: false },
      { key: 'allcorrect', credits: true, answerAll: () => 0 }, { key: 'allwrong', credits: true, answerAll: () => 1 },
      { key: 'anchor', credits: true, answerAll: (n) => (n < 30 ? 0 : 1) }];
    for (const lane of lanes) {
      await provision(lane);
      const { call } = lane;

      lane.creditsBefore = await balances(lane);
      const start = await call('POST', `/v1/reading-papers/papers/${testPaper}/attempts`);
      if (!check('A1', `${lane.key}: full-exam attempt started`, start.ok, start.ok ? '' : code(start))) continue;
      lane.attemptId = start.json.attemptId ?? start.json.AttemptId;
      lane.creditsAfterStart = await balances(lane);
      check('A2', `${lane.key}: start debited at most the normal Reading test credit`,
        (lane.creditsBefore?.readingTestsRemaining ?? 0) - (lane.creditsAfterStart?.readingTestsRemaining ?? 0) <= 1,
        `readingTestsRemaining ${lane.creditsBefore?.readingTestsRemaining} -> ${lane.creditsAfterStart?.readingTestsRemaining}; changed: ${diffKeys(lane.creditsBefore, lane.creditsAfterStart).join(',') || 'none'}`);

      lane.expected = new Map(); // questionId -> 'correct' | 'incorrect' | 'unanswered'
      lane.saved = new Map();
      const save = async (q, mode) => {
        const key = JSON.parse(q.correctAnswerJson);
        if (mode === 2) { lane.expected.set(q.id, 'unanswered'); return true; }
        const answer = mode === 0 ? key : wrongFor(key);
        if (!(await put(lane, lane.attemptId, q.id, answer)).ok) return false;
        lane.expected.set(q.id, mode === 0 ? 'correct' : 'incorrect');
        lane.saved.set(q.id, JSON.stringify(answer));
        return true;
      };
      let saved = true;
      for (let i = 0; i < qA.length; i += 1) saved = (await save(qA[i], lane.answerAll ? lane.answerAll(i) : i % 3)) && saved;
      check('A3', `${lane.key}: Part A answers saved`, saved);
      if (!lane.answerAll) {
        const typed = await put(lane, lane.attemptId, qA[2].id, 'zzz typed then cleared');
        const cleared = await put(lane, lane.attemptId, qA[2].id, '');
        lane.saved.set(qA[2].id, '""'); // stored empty; counts as unanswered
        check('CLR-1', `${lane.key}: a typed answer is cleared again`, typed.ok && cleared.ok, `${code(typed)} | ${code(cleared)}`);
      }
      const lock = await call('POST', `/v1/reading-papers/attempts/${lane.attemptId}/part-a/lock`);
      if (lock.ok) await call('POST', `/v1/reading-papers/attempts/${lane.attemptId}/break/resume`);
      check('A4', `${lane.key}: Part A locked, break resumed`, lock.ok, lock.ok ? '' : code(lock));
      let savedBC = true;
      const bc = lane.answerAll ? [...qB, ...qC] : [...qB.slice(0, 3), ...qC.slice(0, 3)];
      for (let j = 0; j < bc.length; j += 1) savedBC = (await save(bc[j], lane.answerAll ? lane.answerAll(qA.length + j) : 0)) && savedBC;
      check('A5', `${lane.key}: Parts B and C answers saved`, savedBC);
      lane.target = changed.id;
      const opened = await call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`);
      lane.answeredBefore = opened.json?.answeredCount ?? null;
      const stBefore = await call('GET', `/v1/reading-papers/papers/${testPaper}/structure`);
      lane.stemsBefore = new Map((stBefore.json?.parts ?? []).flatMap((p) => p.questions ?? []).map((q) => [q.id, q.stem]));
      lane.totalBefore = opened.json?.totalQuestions ?? null;
      check('A6', `${lane.key}: attempt is open with saved answers before the republish`, opened.ok && opened.json?.status === 'InProgress' && lane.answeredBefore === lane.saved.size, `answered=${lane.answeredBefore} expected=${lane.saved.size}`);
      if (lane.key === 'credited') await pdfs('PDF-1', `${lane.key}: question papers download from the player`, lane, stBefore.json?.paper?.questionPaperAssets);
    }

    // ── 2b. attempts finished before the republish, and practice attempts ──────────
    const finished = learners.filter((l) => l.attemptId && l.answerAll);
    for (const lane of finished) {
      const sent = await submit(lane, lane.attemptId);
      lane.result = await result(lane, lane.attemptId);
      const want = wanted(lane.expected, total);
      check('RPA-03', `${lane.key}: exact raw, correct, incorrect and unanswered counts`, sent.ok && counts(sent.json) === want && lane.result.raw === sent.json?.rawScore,
        `got=${counts(sent.json)} want=${want} submit=${code(sent)}`);
      check('IMM-1', `${lane.key}: the submit response carries the result at once and the review totals agree`,
        sent.ok && Boolean(sent.json?.reviewRoute) && sent.json?.answers?.length === total && counts(lane.result.summary) === counts(sent.json),
        `answers=${sent.json?.answers?.length} review=${counts(lane.result.summary)}`);
      if (lane.key === 'anchor') {
        if (sent.json?.scaledScore == null) skip('SCALE-1', '30/42 reports 350', `no scaled score: ${sent.json?.scoreConversionErrorCode ?? code(sent)}`);
        else check('SCALE-1', '30/42 reports 350', sent.json.rawScore === 30 && sent.json.scaledScore === 350, `raw=${sent.json.rawScore} scaled=${sent.json.scaledScore} grade=${sent.json.gradeLetter}`);
      }
    }

    const driller = finished.find((l) => l.key === 'allcorrect');
    const practice = async (part) => (await driller.call('POST', `/v1/reading-papers/papers/${testPaper}/practice/parts/${part}`)).json?.attemptId ?? null;
    let drillId = null;
    let mini = null;
    if (driller) {
      // A 5-minute mini-test with two saved answers, left alone until it expires (read back before the apply rehearsal).
      const started = await driller.call('POST', `/v1/reading-papers/papers/${testPaper}/practice/mini-test`, { minutes: 5 });
      const scope = started.json?.attemptId ? (await view(driller, started.json.attemptId))?.scopeQuestionIds ?? [] : [];
      const inScope = allQuestions.filter((q) => scope.includes(q.id));
      let miniSaved = inScope.length >= 2;
      for (const q of inScope.slice(0, 2)) miniSaved = (await put(driller, started.json.attemptId, q.id, parse(q.correctAnswerJson))).ok && miniSaved;
      if (check('TO-0', 'a 5-minute mini-test is open with two saved answers', miniSaved, `questions=${inScope.length} ${code(started)}`)) {
        mini = { id: started.json.attemptId, total: inScope.length, first: inScope[0].id };
      }

      // Every stored accepted variant, one Part practice per variant round.
      const withVariants = [['A', qA], ['B', qB], ['C', qC]].flatMap(([part, list]) => list.map((q) => ({ part, id: q.id, answers: variantsOf(q) })))
        .filter((x) => x.answers.length);
      const rounds = Math.max(0, ...withVariants.map((x) => x.answers.length));
      const refused = [];
      let tried = 0;
      for (let r = 0; r < rounds; r += 1) {
        for (const part of ['A', 'B', 'C']) {
          const batch = withVariants.filter((x) => x.part === part && r < x.answers.length);
          if (!batch.length) continue;
          const id = await practice(part);
          for (const x of id ? batch : []) await put(driller, id, x.id, x.answers[r]);
          const sent = id ? await submit(driller, id) : null;
          const right = new Set((sent?.json?.answers ?? []).filter((a) => a.isCorrect).map((a) => a.questionId));
          tried += batch.length;
          refused.push(...batch.filter((x) => !right.has(x.id)).map((x) => `${x.id}#${r + 1}`));
        }
      }
      check('ALT-1', 'every stored accepted variant is marked correct', tried > 0 && refused.length === 0,
        `questions=${withVariants.length} (copied from the source: ${withVariants.filter((x) => x.id !== multi?.id).length}) answers=${tried} refused=${refused.join(',') || 'none'}`);

      // Two blanks: the whole key scores, one blank or the two reversed do not. The first of these also proves the part-scoped review.
      if (multi) {
        check('MB-1', 'a two-part answer typed in full is marked correct', driller.result.marks.includes(`${multi.id}:correct`), `two-part keys copied from the source: ${sourceTwoPart}`);
        for (const [label, value] of [['only one blank filled', 'rrh alpha'], ['the two blanks reversed', 'rrh beta; rrh alpha']]) {
          const id = await practice('A');
          if (id) await put(driller, id, multi.id, value);
          const sent = id ? await submit(driller, id) : null;
          check('MB-2', `a two-part answer with ${label} is marked incorrect`, sent?.ok && counts(sent.json) === `0/0/1/${qA.length - 1}`, `got=${counts(sent?.json)}`);
          if (id && label === 'only one blank filled') {
            const review = (await driller.call('GET', `/v1/reading-papers/attempts/${id}/review`)).json;
            const items = review?.items ?? [];
            check('REV-2', 'a Part A practice review shows only Part A, with incorrect and unanswered told apart',
              review?.scope?.mode === 'A_ONLY' && items.length === qA.length && items.every((i) => i.partCode === 'A')
              && items.filter((i) => i.status === 'unanswered').length === qA.length - 1 && items.filter((i) => i.status === 'incorrect').length === 1
              && (review?.paperAssets ?? []).every((a) => a.part === 'A'), `scope=${review?.scope?.mode} items=${items.length}`);
            await pdfs('PDF-3', 'the Part A review offers the Part A question paper', driller, review?.paperAssets, ['A']);
          }
        }
      }

      const drill = await driller.call('POST', `/v1/reading-papers/papers/${testPaper}/practice/parts/B`);
      drillId = drill.json?.attemptId ?? drill.json?.AttemptId ?? null;
      let ok = Boolean(drillId);
      for (const q of drillId ? qB : []) ok = (await put(driller, drillId, q.id, JSON.parse(q.correctAnswerJson))).ok && ok;
      check('G2-03', 'a Part B practice is open with saved answers before the republish', ok, drill.ok ? '' : code(drill));
    }

    if (learners[0]?.call) {
      const home = await learners[0].call('GET', '/v1/reading-papers/home');
      check('RPA-04', 'the hidden "Reading Sample 1" paper is not on a learner\'s Reading list', home.ok && !/"title":"Reading Sample 1"/i.test(JSON.stringify(home.json)), code(home));
    }

    // ── 3. the republish of the COPY while the other two attempts are open ────────
    const open = learners.filter((l) => l.attemptId && !l.answerAll);
    const unpub = await adm(() => admin.post(`/v1/admin/papers/${testPaper}/unpublish`));
    check('R1', 'copy unpublished while attempts are open', unpub.ok, unpub.err);
    const fresh = await readStructure();
    const freshQ = (fresh.json?.parts ?? []).find((p) => p.partCode === 'A')?.questions?.find((q) => q.id === changed.id);
    // A matching question only accepts a printed option letter; any other key type takes free text.
    const oldKey = JSON.parse(changed.correctAnswerJson);
    const newKey = /^[A-D]$/.test(oldKey) ? (oldKey === 'A' ? 'B' : 'A') : 'rrh changed key';
    const upsert = await adm(() => admin.post(`/v1/admin/papers/${testPaper}/reading/questions`, {
      ...freshQ, readingPartId: freshQ?.readingPartId ?? parts.A.id, correctAnswerJson: JSON.stringify(newKey), stem: NEW_STEM,
      // The edit replaces the whole question, so the fields the publication gate requires are sent explicitly.
      evidenceSentence: freshQ?.evidenceSentence || 'RRH rehearsal evidence sentence for the changed question.',
      explanationMarkdown: freshQ?.explanationMarkdown || 'RRH rehearsal rationale.',
    }));
    check('R2', 'one Part A answer key and its wording changed on the unpublished copy', upsert.ok, upsert.err);
    // An edited question may drop back to Draft; take it through the same review chain again before the republish.
    await advanceToPublished(admin, testPaper, [{ id: changed.id, displayOrder: 'changed' }]);
    const pub2 = await adm(() => admin.post(`/v1/admin/papers/${testPaper}/publish`));
    check('R3', 'copy republished', pub2.ok, pub2.err);
    const exp2 = await adm(() => admin.post('/v1/admin/reading/revision-export', { paperIds: [testPaper] }));
    const rev2 = exp2.json?.questions?.[0]?.paper_revision_id ?? null;
    check('R4', 'a new published revision exists', Boolean(rev2) && rev2 !== rev1, `changed=${rev2 !== rev1}`);
    const oldSnap = exp2.json?.paper_revisions?.find((r) => r.paper_id === testPaper && !r.is_current && r.snapshot_present);
    check('R5', 'the retired revision keeps its answer-key snapshot', Boolean(oldSnap));

    // ── 4. what the open attempts do now ──────────────────────────────────────────
    for (const lane of open) {
      const hold = await adm(() => admin.get(`/v1/admin/reading/attempts/${lane.attemptId}/revision-hold`));
      check('H1', `${lane.key}: admin revision check sees the moved revision with a usable snapshot`, hold.ok,
        hold.ok ? Object.entries(hold.json ?? {}).filter(([, v]) => typeof v === 'boolean').map(([k, v]) => `${k}=${v}`).join(' ') : hold.err);

      lane.call = await learnerSession(lane.email, lane.password, lane.deviceId, lane.around);
      const landing = await lane.call('GET', `/v1/reading-papers/papers/${testPaper}/structure`);
      const resumed = await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`);
      check('RES-1', `${lane.key}: after a fresh sign-in the paper offers the same attempt with every saved answer`,
        landing.json?.openAttempt?.attemptId === lane.attemptId && holdsSaved(resumed.json, lane), `answered=${resumed.json?.answeredCount}`);
      check('P1', `${lane.key}: the same attempt resumes with every saved answer unchanged`, resumed.ok && holdsSaved(resumed.json, lane), `answered=${resumed.json?.answeredCount}`);
      check('P2', `${lane.key}: the attempt is still open and not held`, resumed.json?.status === 'InProgress' && resumed.json?.requiresAdminReview !== true);

      // Full pinning (owner decision R3): the player gets the revision the attempt started on, never the changed paper.
      const pinned = await lane.call('GET', `/v1/reading-papers/papers/${testPaper}/structure?attemptId=${lane.attemptId}`);
      const pinnedStems = new Map((pinned.json?.parts ?? []).flatMap((p) => p.questions ?? []).map((q) => [q.id, q.stem]));
      const sameStems = pinned.ok && lane.stemsBefore.size > 0
        && [...lane.stemsBefore].every(([id, stem]) => pinnedStems.get(id) === stem) && pinnedStems.size === lane.stemsBefore.size;
      check('PIN1', `${lane.key}: the player shows the revision the attempt started on (every question keeps its original wording)`, sameStems,
        pinned.ok ? `questions=${pinnedStems.size}` : code(pinned));
      await pdfs('PDF-2', `${lane.key}: question papers download from the resumed (pinned) player`, lane, pinned.json?.paper?.questionPaperAssets);
      const liveStructure = await lane.call('GET', `/v1/reading-papers/papers/${testPaper}/structure`);
      const liveStem = (liveStructure.json?.parts ?? []).flatMap((p) => p.questions ?? []).find((q) => q.id === changed.id)?.stem;
      check('PIN2', `${lane.key}: without the attempt id the live paper shows the new wording (so the pin is what differs)`, liveStem === NEW_STEM);
      const resumedPinned = await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`);
      check('PIN3', `${lane.key}: the attempt counts the questions of the revision it started on`,
        lane.totalBefore !== null && resumedPinned.json?.totalQuestions === lane.totalBefore, `before=${lane.totalBefore} now=${resumedPinned.json?.totalQuestions}`);

      // Parallel autosaves of one question: every request succeeds and one of the sent values is what is stored.
      const raced = qC[4];
      const sent = [JSON.parse(raced.correctAnswerJson), 'A', 'B', 'C', JSON.parse(raced.correctAnswerJson)];
      const puts = await Promise.all(sent.map((value) => put(lane, lane.attemptId, raced.id, value)));
      const value = stored(await view(lane, lane.attemptId), raced.id);
      check('G2-06a', `${lane.key}: parallel autosaves all succeed and leave one of the sent answers`,
        puts.every((r) => r.ok) && sent.some((v) => JSON.stringify(v) === value), `statuses=${puts.map((r) => r.status).join(',')}`);
      lane.expected.set(raced.id, value === JSON.stringify(sent[0]) ? 'correct' : 'incorrect');

      const more = qC[5];
      const extra = await put(lane, lane.attemptId, more.id, JSON.parse(more.correctAnswerJson));
      check('P3', `${lane.key}: autosave still works after the republish`, extra.ok, extra.ok ? '' : code(extra));
      if (extra.ok) lane.expected.set(more.id, 'correct');

      // Three submits and one autosave of a still-empty question, all at once.
      const racing = qC[6];
      const racingKey = JSON.parse(racing.correctAnswerJson);
      const [first, second, third, during] = await Promise.all([
        submit(lane, lane.attemptId), submit(lane, lane.attemptId), submit(lane, lane.attemptId), put(lane, lane.attemptId, racing.id, racingKey)]);
      const submits = [first, second, third];
      check('P4', `${lane.key}: the attempt submits`, submits.some((r) => r.ok), submits.map(code).join(' | '));
      check('G2-06b', `${lane.key}: simultaneous submits all answer 200 with identical counts`,
        submits.every((r) => r.status === 200) && new Set(submits.map((r) => counts(r.json))).size === 1,
        `${submits.map((r) => r.status).join(',')} counts=${submits.map((r) => counts(r.json)).join(' | ')}`);
      const done = await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`);
      const landed = stored(done.json, racing.id);
      // It may win the race (then it must be marked) or be refused (then nothing of it may be stored).
      check('G2-06c', `${lane.key}: an autosave racing the submit is either marked or refused without a trace`,
        during.ok ? landed === JSON.stringify(racingKey) : during.json?.code === 'attempt_not_in_progress' && landed === undefined, `autosave=${code(during)}`);
      lane.expected.set(racing.id, during.ok ? 'correct' : 'unanswered');
      const lateChange = await put(lane, lane.attemptId, raced.id, wrongFor(JSON.parse(raced.correctAnswerJson)));
      const lateNew = await put(lane, lane.attemptId, qC[7].id, 'A');
      check('G2-06d', `${lane.key}: an autosave after the submit is refused and changes nothing`,
        [lateChange, lateNew].every((r) => r.status === 400 && r.json?.code === 'attempt_not_in_progress')
        && answersOf(await view(lane, lane.attemptId)) === answersOf(done.json), `${code(lateChange)} | ${code(lateNew)}`);

      check('P5', `${lane.key}: the attempt is marked (not held)`, done.json?.status === 'Submitted' && (typeof done.json?.RawScore === 'number' || typeof done.json?.rawScore === 'number'),
        `status=${done.json?.status} held=${done.json?.requiresAdminReview}`);
      const raw1 = done.json?.RawScore ?? done.json?.rawScore ?? null;
      const want = wanted(lane.expected, total);
      check('P9', `${lane.key}: the submit states the exact raw, correct, incorrect and unanswered counts`,
        submits.some((r) => counts(r.json) === want), `want=${want}`);

      const review = await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}/review`);
      const items = review.json?.items ?? [];
      const byId = new Map(items.map((i) => [i.questionId, i.status]));
      const wrong = [...lane.expected].filter(([id, st]) => byId.get(id) !== st);
      check('P6', `${lane.key}: every answered question is marked against the keys it started on (the changed key still counts the learner's answer)`,
        review.ok && wrong.length === 0 && byId.get(lane.target) === 'correct', `mismatches=${wrong.length} changedKeyQuestion=${byId.get(lane.target)}`);
      check('REV-1', `${lane.key}: full review with every question, unanswered told apart and the same totals`,
        review.ok && review.json?.scope?.mode === 'FULL' && items.length === total && counts(review.json?.summary) === want
        && items.filter((i) => i.status === 'unanswered').length === review.json?.summary?.unansweredCount,
        `scope=${review.json?.scope?.mode} items=${items.length} totals=${counts(review.json?.summary)}`);
      await pdfs('PDF-3', `${lane.key}: question papers download from the review`, lane, review.json?.paperAssets);

      const reviewItem = items.find((i) => i.questionId === lane.target);
      check('PIN4', `${lane.key}: the post-submit review is the stored revision (old wording, old key, marked as pinned)`,
        review.ok && review.json?.revisionMoved === true && review.json?.contentPinned === true
        && reviewItem?.stem === lane.stemsBefore.get(lane.target) && reviewItem?.correctAnswer === JSON.parse(changed.correctAnswerJson),
        `moved=${review.json?.revisionMoved} pinned=${review.json?.contentPinned}`);

      // A new idempotency key, so the answer is rebuilt from the stored rows rather than replayed from the cache.
      const again = await submit(lane, lane.attemptId, `rrh-repeat-${RUN_KEY}`);
      const doneAgain = await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`);
      const raw2 = doneAgain.json?.RawScore ?? doneAgain.json?.rawScore ?? null;
      check('P7', `${lane.key}: a repeated submit is safe and gives the same result`, raw1 !== null && raw1 === raw2 && again.ok && counts(again.json) === want,
        `first=${raw1} repeat=${raw2} repeatHttp=${again.status} counts=${counts(again.json)}`);

      const moved = diffKeys(lane.creditsAfterStart, await balances(lane));
      check('P8', `${lane.key}: no credit moved between the start and the end (republish, submit, repeat submit)`, moved.length === 0, `changed fields=${moved.length}`);
    }

    if (drillId) {
      const sent = await submit(driller, drillId);
      const drilled = await result(driller, drillId);
      check('G2-03', 'the open Part B practice submits and is marked after an out-of-scope change (not held)',
        sent.ok && drilled.status === 'Submitted' && drilled.raw === qB.length, `raw=${drilled.raw} expected=${qB.length} status=${drilled.status}`);
    }
    for (const lane of finished) {
      check('G2-09', `${lane.key}: the result finished before the republish is unchanged`, sameResult(lane.result, await result(lane, lane.attemptId)));
    }

    // ── 4b. a free journey, on the test copy only: a clone keeps its source's tags, so only a free-sample source gives a free path.
    // No tag, switch or catalogue is changed, no trial is claimed and no other paper is attempted.
    if (!/(^|,)\s*free-sample\s*(,|$)/i.test(src.json?.tagsCsv ?? '')) {
      skip('FREE-1', 'free journey', 'the source paper is not a free-sample paper, so the test copy has no free path');
    } else {
      const free = { key: 'free', noPlan: true };
      await provision(free);
      const before = await balances(free);
      const start = await free.call('POST', `/v1/reading-papers/papers/${testPaper}/attempts`);
      const id = start.json?.attemptId ?? null;
      if (!id && /^free_/.test(start.json?.code ?? '')) skip('FREE-1', 'free journey', `an open free offer covers new accounts: ${code(start)}`);
      else check('FREE-1', 'free: a learner with no package starts the free-sample copy and no paid credit moves',
        Boolean(id) && diffKeys(before, await balances(free)).length === 0, code(start));
      if (id) {
        const path = `/v1/reading-papers/papers/${testPaper}/structure?attemptId=${id}`;
        const player = (await free.call('GET', path)).json;
        const [a, b, c] = ['A', 'B', 'C'].map((p) => (player?.parts ?? []).find((x) => x.partCode === p)?.questions ?? []);
        const count = a.length + b.length + c.length;
        const steps = [await put(free, id, a[0]?.id, 'A'), await put(free, id, a[1]?.id, 'A')];
        steps.push(await free.call('POST', `/v1/reading-papers/attempts/${id}/part-a/lock`));
        steps.push(await free.call('POST', `/v1/reading-papers/attempts/${id}/break/resume`));
        steps.push(await put(free, id, b[0]?.id, 'A'));
        check('FREE-2', 'free: autosave and the move from Part A to Parts B and C work', steps.every((r) => r.ok), steps.map((r) => r.status).join(','));
        free.call = await learnerSession(free.email, free.password, free.deviceId, free.around);
        const back = await view(free, id);
        check('FREE-3', 'free: resumes after a fresh sign-in with the saved answers',
          back?.status === 'InProgress' && back?.answers?.length === 3, `answered=${back?.answeredCount}`);
        await pdfs('PDF-1', 'free: question papers download from the player', free, player?.paper?.questionPaperAssets);
        const sent = await submit(free, id);
        check('FREE-4', 'free: submit answers at once, every answered and unanswered question accounted for',
          sent.ok && sent.json?.correctCount + sent.json?.incorrectCount === 3 && sent.json?.unansweredCount === count - 3, `got=${counts(sent.json)} submit=${code(sent)}`);
        const review = (await free.call('GET', `/v1/reading-papers/attempts/${id}/review`)).json;
        check('FREE-5', 'free: the review opens with the full scope and the same totals', review?.scope?.mode === 'FULL' && counts(review?.summary) === counts(sent.json),
          `scope=${review?.scope?.mode} totals=${counts(review?.summary)}`);
        await pdfs('PDF-3', 'free: question papers download from the review', free, review?.paperAssets);
      }
    }

    // ── 4c. the mini-test expires (its interval is the admin's sweep setting, 5 minutes by default) ──
    if (mini) {
      let last = null;
      for (let i = 0; i < 48; i += 1) {
        last = await view(driller, mini.id);
        if (last?.status === 'Submitted' || last?.status === 'Abandoned' || Date.parse(last?.serverNow) - Date.parse(last?.deadlineAt) > 8 * 60_000) break;
        await sleep(20_000);
      }
      const expired = Date.parse(last?.serverNow) >= Date.parse(last?.deadlineAt);
      const policy = (await adm(() => admin.get('/v1/admin/reading-policy'))).json;
      const state = `status=${last?.status} raw=${last?.rawScore} expired=${expired} sweepEnabled=${policy?.autoExpireWorkerEnabled} onExpiry=${policy?.onExpirySubmitPolicy}`;
      if (last?.status === 'Submitted') check('TO-1', 'the server closed and marked the expired mini-test by itself, with the two saved answers', expired && last.rawScore === 2, state);
      else skip('TO-1', 'server auto-expiry of the mini-test', `not marked within 8 minutes of the deadline: ${state}`);
      const late = await put(driller, mini.id, mini.first, 'zzz late');
      check('TO-2', 'a save after the deadline is refused and changes nothing', expired && !late.ok && answersOf(await view(driller, mini.id)) === answersOf(last), code(late));
      if (last?.status === 'Abandoned') skip('TO-3', 'submit after expiry', 'the expiry policy abandons the attempt');
      else {
        const sent = await submit(driller, mini.id);
        const again = await submit(driller, mini.id, `rrh-late-${RUN_KEY}`);
        const want = `2/2/0/${mini.total - 2}`;
        check('TO-3', 'a submit after expiry answers with the saved answers counted, and repeats identically', counts(sent.json) === want && counts(again.json) === want,
          `got=${counts(sent.json)} repeat=${counts(again.json)} want=${want} ${code(sent)}`);
      }
    }

    // ── 5. guarded apply and rollback, rehearsed on the synthetic copy (no open attempt is left on it) ───────────
    const exp = await adm(() => admin.post('/v1/admin/reading/revision-export', { paperIds: [testPaper], format: 'rpa_v2' }));
    const q0 = exp.json?.questions?.find((q) => q.question_id === changed.id);
    if (check('G1', 'rpa_v2 export of the copy readable', exp.ok && Boolean(q0), exp.err)) {
      const TARGET_KEY = 'rrh corrected key two';
      const fields = (key) => ({ stem: q0.stem, type: q0.type, key, variants: q0.variants ?? [], points: q0.points });
      const rows = [{
        question_id: q0.question_id, paper_id: testPaper, question_number: q0.question_number, bucket: 'approved',
        expected_revision_from_v1_not_verified: q0.revision_id, candidate_expected_paper_status: q0.paper_status,
        candidate_expected_question_status: q0.question_status, candidate_expected_candidate_visibility: q0.visibility,
        candidate_old_guard_not_authoritative: fields(q0.key), target: fields(TARGET_KEY),
      }];
      // 16 Dec 2026 (owner decision 1): the apply also carries answer options and the explanation. One multiple-choice question of the
      // copy gets one changed option text and a new explanation; the rollback must bring both back.
      const parseList = (raw) => { try { const v = JSON.parse(raw ?? '[]'); return Array.isArray(v) && v.every((x) => typeof x === 'string') ? v : null; } catch { return null; } };
      const mcq = exp.json?.questions?.find((q) => q.question_id !== changed.id && /^MultipleChoice/.test(q.type) && (parseList(q.raw_options_json)?.length ?? 0) >= 3);
      const MCQ_EXPLANATION = 'RRH rehearsal explanation.';
      const mcqOptions = mcq ? parseList(mcq.raw_options_json) : null;
      if (mcq) {
        const base = { stem: mcq.stem, type: mcq.type, key: mcq.key, variants: mcq.variants ?? [], points: mcq.points };
        rows.push({
          question_id: mcq.question_id, paper_id: testPaper, question_number: mcq.question_number, bucket: 'approved',
          expected_revision_from_v1_not_verified: mcq.revision_id, candidate_expected_paper_status: mcq.paper_status,
          candidate_expected_question_status: mcq.question_status, candidate_expected_candidate_visibility: mcq.visibility,
          candidate_old_guard_not_authoritative: { ...base, options: mcqOptions, explanation: mcq.explanation ?? '' },
          target: { ...base, options: mcqOptions.map((o, i) => (i === 0 ? `${o} RRH` : o)), explanation: MCQ_EXPLANATION },
        });
      } else {
        skip('G12', 'options and explanation change on a multiple-choice question of the copy', 'the copy has no multiple-choice question with three or more text options');
      }
      const apply = (extra) => adm(() => admin.post('/v1/admin/reading/correction-apply', { rows, package_version: 'RRH-REHEARSAL', paper_ids: [testPaper], ...extra }));
      const prev = await apply({ preview: true });
      const planHash = prev.json?.plan_hash ?? null;
      check('G2', 'apply preview: every posted question planned, nothing applied', prev.ok && prev.json?.mode === 'preview' && prev.json?.applied === false && prev.json?.questions_planned === rows.length && Boolean(planHash),
        prev.ok ? `planned=${prev.json?.questions_planned}; summary=${JSON.stringify(prev.json?.summary ?? null).slice(0, 600)}; note=${String(prev.json?.note ?? '').slice(0, 300)}` : prev.err);
      const noConfirm = await apply({ preview: false, expected_plan_hash: planHash });
      check('G3', 'apply is refused without the typed confirmation', !noConfirm.ok && /confirmation_required/.test(noConfirm.err ?? ''), noConfirm.err ?? 'was accepted');
      const badHash = await apply({ preview: false, expected_plan_hash: 'deadbeef', confirm: 'APPLY READING CORRECTIONS' });
      check('G4', 'apply is refused with a plan hash that was not previewed', !badHash.ok && /plan_hash_mismatch/.test(badHash.err ?? ''), badHash.err ?? 'was accepted');
      // One stale row beside a good one: the whole request is refused and nothing is written.
      const other = exp.json?.questions?.find((q) => q.question_id !== changed.id);
      if (other) {
        const stale = {
          ...rows[0], question_id: other.question_id, question_number: other.question_number, expected_revision_from_v1_not_verified: other.revision_id,
          candidate_old_guard_not_authoritative: { stem: other.stem, type: other.type, key: 'rrh not the stored key', variants: other.variants ?? [], points: other.points },
          target: { stem: other.stem, type: other.type, key: 'rrh other target', variants: other.variants ?? [], points: other.points },
        };
        const mixed = await apply({ preview: false, rows: [rows[0], stale], expected_plan_hash: planHash, confirm: 'APPLY READING CORRECTIONS' });
        const untouched = await adm(() => admin.post('/v1/admin/reading/revision-export', { paperIds: [testPaper], format: 'rpa_v2' }));
        check('G2-10a', 'a stale row refuses the whole apply: nothing is written',
          !mixed.ok && /reading_apply_blocked/.test(mixed.err ?? '') && untouched.json?.questions?.find((q) => q.question_id === changed.id)?.key === q0.key,
          mixed.err ?? 'was accepted');
      }
      const applied = await apply({ preview: false, expected_plan_hash: planHash, confirm: 'APPLY READING CORRECTIONS' });
      const out = applied.json?.outcomes?.[0];
      check('G5', 'apply: the corrected key is written in a new revision with a backup', applied.ok && applied.json?.applied === true && out?.status === 'applied' && Boolean(out?.backup_id) && out?.revision_after !== out?.revision_before,
        applied.ok ? `status=${out?.status} reason=${out?.reason ?? ''}` : applied.err);
      const after = await adm(() => admin.post('/v1/admin/reading/revision-export', { paperIds: [testPaper], format: 'rpa_v2' }));
      const q1 = after.json?.questions?.find((q) => q.question_id === changed.id);
      check('G6', 'the stored key is the corrected one and the revision moved', q1?.key === TARGET_KEY && q1?.revision_id === out?.revision_after, `revision=${q1?.revision_id === out?.revision_after}`);
      if (mcq) {
        const mq = q1 && after.json?.questions?.find((q) => q.question_id === mcq.question_id);
        const nowOptions = parseList(mq?.raw_options_json);
        check('G12', 'apply: the multiple-choice question has its new option text and its new explanation, and its key is unchanged',
          Boolean(nowOptions) && nowOptions.length === mcqOptions.length && nowOptions[0] === `${mcqOptions[0]} RRH` && nowOptions.slice(1).every((o, i) => o === mcqOptions[i + 1])
            && mq?.explanation === MCQ_EXPLANATION && mq?.key === mcq.key && mq?.stem === mcq.stem && mq?.points === mcq.points,
          `optionsOk=${Boolean(nowOptions)} explanationOk=${mq?.explanation === MCQ_EXPLANATION} keyKept=${mq?.key === mcq.key}`);
      }
      const again = await apply({ preview: true });
      check('G7', 'a second preview finds nothing left to change (idempotent)', again.ok && again.json?.questions_planned === 0, `planned=${again.json?.questions_planned}`);
      if (out?.backup_id) {
        const rb = (extra) => adm(() => admin.post('/v1/admin/reading/correction-rollback', { paper_id: testPaper, backup_id: out.backup_id, ...extra }));
        const rbPrev = await rb({ preview: true });
        check('G8', 'rollback preview allows the rollback', rbPrev.ok && rbPrev.json?.mode === 'preview', rbPrev.err);
        const rbNo = await rb({ preview: false, reason: 'rehearsal' });
        check('G9', 'rollback is refused without the typed confirmation', !rbNo.ok && /confirmation_required/.test(rbNo.err ?? ''), rbNo.err ?? 'was accepted');
        const rbDo = await rb({ preview: false, reason: 'rehearsal rollback', confirm: 'ROLL BACK READING CORRECTIONS' });
        check('G10', 'rollback restores the before-values in another new revision', rbDo.ok && rbDo.json?.rolled_back === true && rbDo.json?.revision_after !== out.revision_after, rbDo.err);
        const back = await adm(() => admin.post('/v1/admin/reading/revision-export', { paperIds: [testPaper], format: 'rpa_v2' }));
        const q2 = back.json?.questions?.find((q) => q.question_id === changed.id);
        check('G11', 'the stored key is back to its value before the apply', q2?.key === q0.key, `restored=${q2?.key === q0.key}`);
        if (mcq) {
          const mq2 = back.json?.questions?.find((q) => q.question_id === mcq.question_id);
          const restored = parseList(mq2?.raw_options_json);
          check('G13', 'rollback: the options and the explanation of the multiple-choice question are back to their values before the apply',
            Boolean(restored) && restored.length === mcqOptions.length && restored.every((o, i) => o === mcqOptions[i]) && (mq2?.explanation ?? '') === (mcq.explanation ?? ''),
            `optionsRestored=${Boolean(restored) && restored.every((o, i) => o === mcqOptions[i])} explanationRestored=${(mq2?.explanation ?? '') === (mcq.explanation ?? '')}`);
        }
        const late = await rb({ preview: false, reason: 'rehearsal late rollback', confirm: 'ROLL BACK READING CORRECTIONS' });
        check('G2-10b', 'the same backup is refused once a later revision exists', !late.ok && /reading_rollback_paper_republished/.test(late.err ?? ''), late.err ?? 'was accepted');
        for (const lane of finished) {
          check('G2-09', `${lane.key}: the earlier result is unchanged after apply and rollback`, sameResult(lane.result, await result(lane, lane.attemptId)));
        }
      }
    }
    completed = true;
  } finally {
    // ── 6. cleanup ────────────────────────────────────────────────────────────────
    if (testPaper) {
      const hide = await adm(() => admin.post(`/v1/admin/papers/${testPaper}/candidate-visible?visible=false`));
      report.cleanup.push(hide.ok ? 'test copy hidden from candidates' : `TEST COPY STILL VISIBLE ${testPaper}: ${hide.err}`);
      const unpub = await adm(() => admin.post(`/v1/admin/papers/${testPaper}/unpublish`));
      const del = await adm(() => admin.del(`/v1/admin/papers/${testPaper}`));
      report.cleanup.push(del.ok ? 'test copy archived' : `TEST COPY NOT ARCHIVED ${testPaper}: ${del.err ?? ''} unpublish=${unpub.ok}`);
    }
    for (const l of learners) {
      if (l.exempt) {
        const w = await adm(() => admin.post(`/v1/admin/users/${l.userId}/security/device-exemption`, { exempt: false }));
        report.cleanup.push(w.ok ? 'device exemption withdrawn' : `EXEMPTION NOT WITHDRAWN ${l.userId}: ${w.err}`);
      }
      const r = await adm(() => admin.post(`/v1/admin/users/${l.userId}/delete`, { reason: `Reading republish rehearsal ${RUN_KEY} cleanup` }));
      report.cleanup.push(r.ok ? 'disposable learner purged' : `LEARNER NOT PURGED ${l.userId}: ${r.err}`);
    }
    report.requirements = Object.fromEntries(REQUIREMENTS.map(([name, match]) => {
      const rows = report.checks.filter(match);
      if (rows.some((c) => c.status === 'FAIL')) return [name, 'FAIL'];
      return [name, completed && rows.length && rows.every((c) => c.status === 'PASS') ? 'PASS' : 'NOT VERIFIED'];
    }));
    const failed = report.checks.filter((c) => c.status === 'FAIL').length;
    const passed = report.checks.filter((c) => c.status === 'PASS').length;
    report.summary = { total: report.checks.length, passed, failed, notVerified: report.checks.length - passed - failed, completed };
    writeFileSync('reading-republish-rehearsal-results.json', JSON.stringify(report, null, 2));
    console.log(`\n${Object.entries(report.requirements).map(([name, status]) => `${status}  ${name}`).join('\n')}`);
    console.log(`\n${passed}/${report.checks.length} passed, ${failed} failed, ${report.summary.notVerified} not verified; cleanup: ${report.cleanup.join('; ')}`);
    // Anything left behind on production turns the run red too.
    if (failed || report.cleanup.some((m) => /^(TEST COPY (STILL|NOT)|LEARNER NOT|EXEMPTION NOT)/.test(m))) process.exitCode = 1;
  }
}

main().catch((e) => { console.error(String(e?.message ?? e)); process.exitCode = 1; });
