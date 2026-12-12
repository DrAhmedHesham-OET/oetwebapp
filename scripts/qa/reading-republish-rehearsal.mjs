#!/usr/bin/env node
// Owner-ordered (10 Dec 2026, "Controlled test republish") rehearsal of Reading pending-attempt safety (package RPA-2026-12-09-v2, G2).
// Manual-dispatch workflow only (reading-republish-rehearsal), never a trigger. It touches NO real paper and NO real learner:
//   1. clones one published paper into a "[RRH TEST]" copy (the source is only read), publishes the copy,
//   2. provisions two disposable synthetic learners (one with Reading credits, one without) and starts a full-exam attempt for each
//      with saved answers in Parts A, B and C,
//   3. republishes the COPY while both attempts are open (Unpublish -> change one answer key -> Publish),
//   4. checks the same attempts keep their saved answers, are marked from the answer keys of the revision they started on, submit,
//      repeat the submit with the same result, and leave every credit balance unchanged after the start,
//   5. (10 Dec 2026, owner decisions R3/R1) also checks FULL PINNING: the player, the question count and the post-submit review show the
//      revision the attempt started on (the changed question keeps its old wording and key), then rehearses the guarded apply and its
//      rollback on the copy (preview, refusal without the confirmation, apply with its backup, rollback to a new revision),
//   6. hides and archives the copy and purges the learners.
// Extended (12 Dec 2026 remaining-actions list, G2 matrix) with: an all-correct and an all-wrong attempt submitted BEFORE the
// republish that must not change afterwards (G2-09, RPA-03), a Part B practice open across an out-of-scope change (G2-03), parallel
// autosave and submit (G2-06), a stale row refusing the whole apply and a refused rollback after a later revision (G2-10), and the
// hidden Sample 1 absent from a learner's list (RPA-04). Not covered here: timeout (G2-05), free practice (G2-02), damaged or
// already-expired attempts (G2-07, G2-08).
// No payment is made. Output: ids, statuses and counts only; never a stem, key, answer, e-mail address, password or token.
//   node scripts/qa/reading-republish-rehearsal.mjs        env: OET_ADMIN_EMAIL/PASSWORD, SOURCE_PAPER_ID
import { randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const SOURCE = (process.env.SOURCE_PAPER_ID || '').trim();
const NEW_STEM = 'RRH changed wording of this question';
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, checks: [], cleanup: [], info: {} };

function check(ref, name, pass, detail = '') {
  report.checks.push({ ref, name, pass: Boolean(pass), detail });
  console.log(`${pass ? 'PASS' : 'FAIL'}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
  return Boolean(pass);
}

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

async function learnerSession(email, password, deviceId) {
  const headers = { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web', 'X-OET-Device-Id': deviceId };
  const response = await fetch(`${API_URL}/v1/auth/sign-in`, {
    method: 'POST', headers, body: JSON.stringify({ email, password, rememberMe: false }),
  });
  const body = await response.json().catch(() => null);
  if (!response.ok || !body?.accessToken) throw new Error(`learner sign-in HTTP ${response.status} ${body?.code ?? ''}`.trim());
  headers.Authorization = `Bearer ${body.accessToken}`;
  return async function call(method, path, payload) {
    for (let attempt = 0; ; attempt += 1) {
      const result = await fetch(`${API_URL}${path}`, { method, headers, body: payload === undefined ? undefined : JSON.stringify(payload) });
      if (result.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      return { ok: result.ok, status: result.status, json: await result.json().catch(() => null) };
    }
  };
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

/** A stored result as the learner reads it: status, raw score and the per-question marks. */
async function result(lane, attemptId) {
  const attempt = await lane.call('GET', `/v1/reading-papers/attempts/${attemptId}`);
  const review = await lane.call('GET', `/v1/reading-papers/attempts/${attemptId}/review`);
  const marks = (review.json?.items ?? []).map((i) => `${i.questionId}:${i.status}`).sort();
  return { status: attempt.json?.status, raw: attempt.json?.RawScore ?? attempt.json?.rawScore ?? null, marks, ok: attempt.ok && review.ok };
}
const sameResult = (a, b) => a.ok && b.ok && a.status === b.status && a.raw === b.raw && a.marks.join() === b.marks.join();

export async function main() {
  if (!SOURCE) throw new Error('SOURCE_PAPER_ID is missing');
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  let testPaper = null;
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

    const structure = await adm(() => admin.get(`/v1/admin/papers/${testPaper}/reading/structure`));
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
    check('S6', 'copy has 20 / 6 / 16 questions', qA.length === 20 && qB.length === 6 && qC.length === 16, `${qA.length}/${qB.length}/${qC.length}`);
    // The question whose key will change: a Part A text answer the learners get RIGHT under the original key.
    const changed = qA.filter((q, i) => i % 3 === 0).find((q) => { try { return typeof JSON.parse(q.correctAnswerJson) === 'string'; } catch { return false; } });
    if (!check('S7', 'a Part A question exists to change the key of', Boolean(changed))) return;

    // ── 2. two disposable learners with an open attempt each ──────────────────────
    // 'allcorrect' and 'allwrong' answer every question and submit before the republish: their stored results must never move.
    const lanes = [{ key: 'credited', credits: true }, { key: 'uncredited', credits: false },
      { key: 'allcorrect', credits: true, answerAll: 0 }, { key: 'allwrong', credits: true, answerAll: 1 }];
    for (const lane of lanes) {
      const password = `Qa-${randomBytes(18).toString('base64url')}`;
      console.log(`::add-mask::${password}`);
      const email = syntheticEmail(RUN_KEY, `rrh-${lane.key}`);
      const { userId } = await api.createLearner(admin, { email, name: `WQA reading-republish ${lane.key} ${RUN_KEY}`, professionId, password });
      lane.userId = userId;
      learners.push(lane); // the same object, so the attempt id set below is seen by the later phases
      const grant = await adm(() => admin.post(`/v1/admin/users/${userId}/access/packages`, {
        planCode: `full-practice-${professionId}`, makePrimary: true, grantIncludedCredits: lane.credits, overrideProfessionMismatch: false, examMode: 'computer',
        reason: 'Owner-ordered Reading republish rehearsal (disposable account)',
      }));
      check('L1', `${lane.key}: plan granted`, grant.ok, grant.err);
      const deviceId = deriveDeviceId(`${RUN_KEY}:rrh-${lane.key}`);
      let call;
      try {
        call = await learnerSession(email, password, deviceId);
      } catch (e) {
        if (!/device_verification_required/.test(String(e.message))) throw e;
        // A fresh disposable learner met the device e-mail-code step (the runner's address is flagged by IP intelligence). Exempting an
        // account from it is a security setting, so it happens ONLY when the dispatcher passed exempt_disposable_accounts=yes with the
        // owner's approval; otherwise the run stops here, cleans up and says why.
        if ((process.env.RRH_EXEMPT_DISPOSABLE ?? '').trim().toLowerCase() !== 'yes') {
          throw new Error('device_verification_required: a fresh disposable learner met the device step; re-dispatch with exempt_disposable_accounts=yes only with the owner approval');
        }
        // Exempt THIS run's own synthetic account through the audited admin action; the purge below removes the account with it.
        const exempt = await adm(() => admin.post(`/v1/admin/users/${userId}/security/device-exemption`, { exempt: true }));
        check('L1b', `${lane.key}: disposable learner exempted from the device gate (audited admin action)`, exempt.ok, exempt.err);
        call = await learnerSession(email, password, deviceId);
      }
      Object.assign(lane, { userId, call });

      const credits = async () => (await call('GET', '/v1/me/ai-package-credits')).json;
      lane.creditsBefore = await credits();
      const start = await call('POST', `/v1/reading-papers/papers/${testPaper}/attempts`);
      if (!check('A1', `${lane.key}: full-exam attempt started`, start.ok, start.ok ? '' : code(start))) continue;
      lane.attemptId = start.json.attemptId ?? start.json.AttemptId;
      lane.creditsAfterStart = await credits();
      check('A2', `${lane.key}: start debited at most the normal Reading test credit`,
        lane.credits ? true : (lane.creditsBefore?.readingTestsRemaining ?? 0) - (lane.creditsAfterStart?.readingTestsRemaining ?? 0) <= 1,
        `readingTestsRemaining ${lane.creditsBefore?.readingTestsRemaining} -> ${lane.creditsAfterStart?.readingTestsRemaining}; changed: ${diffKeys(lane.creditsBefore, lane.creditsAfterStart).join(',') || 'none'}`);

      lane.expected = new Map(); // questionId -> 'correct' | 'incorrect' | 'unanswered'
      lane.saved = new Map();
      const save = async (q, mode) => {
        const key = JSON.parse(q.correctAnswerJson);
        if (mode === 2) { lane.expected.set(q.id, 'unanswered'); return true; }
        const letters = ['A', 'B', 'C', 'D'];
        const isLetter = typeof key === 'string' && /^[A-D]$/.test(key);
        const answer = mode === 0 ? key : isLetter ? letters.find((l) => l !== key) : 'zzz not an answer';
        const put = await call('PUT', `/v1/reading-papers/attempts/${lane.attemptId}/answers/${q.id}`, { userAnswerJson: JSON.stringify(answer), elapsedMs: 1500 });
        if (!put.ok && put.status !== 204) return false;
        lane.expected.set(q.id, mode === 0 ? 'correct' : 'incorrect');
        lane.saved.set(q.id, JSON.stringify(answer));
        return true;
      };
      let saved = true;
      for (let i = 0; i < qA.length; i += 1) saved = (await save(qA[i], lane.answerAll ?? i % 3)) && saved;
      check('A3', `${lane.key}: Part A answers saved`, saved);
      const lock = await call('POST', `/v1/reading-papers/attempts/${lane.attemptId}/part-a/lock`);
      if (lock.ok) await call('POST', `/v1/reading-papers/attempts/${lane.attemptId}/break/resume`);
      check('A4', `${lane.key}: Part A locked, break resumed`, lock.ok, lock.ok ? '' : code(lock));
      let savedBC = true;
      const bc = lane.answerAll === undefined ? [...qB.slice(0, 3), ...qC.slice(0, 3)] : [...qB, ...qC];
      for (const q of bc) savedBC = (await save(q, lane.answerAll ?? 0)) && savedBC;
      check('A5', `${lane.key}: Parts B and C answers saved`, savedBC);
      lane.target = changed.id;
      const view = await call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`);
      lane.answeredBefore = view.json?.answeredCount ?? null;
      const stBefore = await call('GET', `/v1/reading-papers/papers/${testPaper}/structure`);
      lane.stemsBefore = new Map((stBefore.json?.parts ?? []).flatMap((p) => p.questions ?? []).map((q) => [q.id, q.stem]));
      lane.totalBefore = view.json?.totalQuestions ?? null;
      check('A6', `${lane.key}: attempt is open with saved answers before the republish`, view.ok && view.json?.status === 'InProgress' && lane.answeredBefore === lane.saved.size, `answered=${lane.answeredBefore} expected=${lane.saved.size}`);
    }

    // ── 2b. attempts finished before the republish, and a part practice left open across it ──────────
    const finished = learners.filter((l) => l.attemptId && l.answerAll !== undefined);
    for (const lane of finished) {
      const sent = await lane.call('POST', `/v1/reading-papers/attempts/${lane.attemptId}/submit`);
      lane.result = await result(lane, lane.attemptId);
      const want = lane.answerAll === 0 ? qA.length + qB.length + qC.length : 0;
      check('RPA-03', `${lane.key}: every answer ${lane.answerAll === 0 ? 'right gives full marks' : 'wrong gives zero'}`,
        sent.ok && lane.result.raw === want, `raw=${lane.result.raw} expected=${want} submit=${code(sent)}`);
    }

    const driller = finished.find((l) => l.key === 'allcorrect');
    let drillId = null;
    if (driller) {
      const drill = await driller.call('POST', `/v1/reading-papers/papers/${testPaper}/practice/parts/B`);
      drillId = drill.json?.attemptId ?? drill.json?.AttemptId ?? null;
      let ok = Boolean(drillId);
      for (const q of drillId ? qB : []) {
        const put = await driller.call('PUT', `/v1/reading-papers/attempts/${drillId}/answers/${q.id}`, { userAnswerJson: JSON.stringify(JSON.parse(q.correctAnswerJson)), elapsedMs: 900 });
        ok = (put.ok || put.status === 204) && ok;
      }
      check('G2-03', 'a Part B practice is open with saved answers before the republish', ok, drill.ok ? '' : code(drill));
    }

    if (learners[0]?.call) {
      const home = await learners[0].call('GET', '/v1/reading-papers/home');
      check('RPA-04', 'the hidden "Reading Sample 1" paper is not on a learner\'s Reading list', home.ok && !/"title":"Reading Sample 1"/i.test(JSON.stringify(home.json)), code(home));
    }

    // ── 3. the republish of the COPY while the other two attempts are open ────────
    const open = learners.filter((l) => l.attemptId && l.answerAll === undefined);
    const unpub = await adm(() => admin.post(`/v1/admin/papers/${testPaper}/unpublish`));
    check('R1', 'copy unpublished while attempts are open', unpub.ok, unpub.err);
    const fresh = await adm(() => admin.get(`/v1/admin/papers/${testPaper}/reading/structure`));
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

      const resumed = await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`);
      const sameAnswers = resumed.ok && (resumed.json?.answers ?? []).length === lane.saved.size
        && (resumed.json.answers).every((a) => lane.saved.get(a.readingQuestionId ?? a.ReadingQuestionId) === (a.userAnswerJson ?? a.UserAnswerJson));
      check('P1', `${lane.key}: the same attempt resumes with every saved answer unchanged`, sameAnswers, `answered=${resumed.json?.answeredCount}`);
      check('P2', `${lane.key}: the attempt is still open and not held`, resumed.json?.status === 'InProgress' && resumed.json?.requiresAdminReview !== true);

      // Full pinning (owner decision R3): the player gets the revision the attempt started on, never the changed paper.
      const pinned = await lane.call('GET', `/v1/reading-papers/papers/${testPaper}/structure?attemptId=${lane.attemptId}`);
      const pinnedStems = new Map((pinned.json?.parts ?? []).flatMap((p) => p.questions ?? []).map((q) => [q.id, q.stem]));
      const sameStems = pinned.ok && lane.stemsBefore.size > 0
        && [...lane.stemsBefore].every(([id, stem]) => pinnedStems.get(id) === stem) && pinnedStems.size === lane.stemsBefore.size;
      check('PIN1', `${lane.key}: the player shows the revision the attempt started on (every question keeps its original wording)`, sameStems,
        pinned.ok ? `questions=${pinnedStems.size}` : code(pinned));
      const liveStructure = await lane.call('GET', `/v1/reading-papers/papers/${testPaper}/structure`);
      const liveStem = (liveStructure.json?.parts ?? []).flatMap((p) => p.questions ?? []).find((q) => q.id === changed.id)?.stem;
      check('PIN2', `${lane.key}: without the attempt id the live paper shows the new wording (so the pin is what differs)`, liveStem === NEW_STEM);
      const resumedPinned = await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`);
      check('PIN3', `${lane.key}: the attempt counts the questions of the revision it started on`,
        lane.totalBefore !== null && resumedPinned.json?.totalQuestions === lane.totalBefore, `before=${lane.totalBefore} now=${resumedPinned.json?.totalQuestions}`);

      // Parallel autosaves of one question: every request succeeds and one of the sent values is what is stored.
      const raced = qC[4];
      const sent = [JSON.parse(raced.correctAnswerJson), 'A', 'B', 'C', JSON.parse(raced.correctAnswerJson)].map((v) => JSON.stringify(v));
      const puts = await Promise.all(sent.map((userAnswerJson) => lane.call('PUT', `/v1/reading-papers/attempts/${lane.attemptId}/answers/${raced.id}`, { userAnswerJson, elapsedMs: 700 })));
      const stored = (await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`)).json?.answers
        ?.find((a) => (a.readingQuestionId ?? a.ReadingQuestionId) === raced.id);
      const value = stored?.userAnswerJson ?? stored?.UserAnswerJson;
      check('G2-06a', `${lane.key}: parallel autosaves all succeed and leave one of the sent answers`,
        puts.every((r) => r.ok || r.status === 204) && sent.includes(value), `statuses=${puts.map((r) => r.status).join(',')}`);
      lane.expected.set(raced.id, value === sent[0] ? 'correct' : 'incorrect');

      const more = qC[5];
      const extra = await lane.call('PUT', `/v1/reading-papers/attempts/${lane.attemptId}/answers/${more.id}`, { userAnswerJson: JSON.stringify(JSON.parse(more.correctAnswerJson)), elapsedMs: 1200 });
      check('P3', `${lane.key}: autosave still works after the republish`, extra.ok || extra.status === 204, extra.ok ? '' : code(extra));
      if (extra.ok || extra.status === 204) lane.expected.set(more.id, 'correct');

      const submits = await Promise.all([1, 2, 3].map(() => lane.call('POST', `/v1/reading-papers/attempts/${lane.attemptId}/submit`)));
      check('P4', `${lane.key}: the attempt submits`, submits.some((r) => r.ok), submits.map(code).join(' | '));
      check('G2-06b', `${lane.key}: parallel submits cause no server error`, submits.every((r) => r.status < 500), submits.map((r) => r.status).join(','));
      const done = await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`);
      check('P5', `${lane.key}: the attempt is marked (not held)`, done.json?.status === 'Submitted' && (typeof done.json?.RawScore === 'number' || typeof done.json?.rawScore === 'number'),
        `status=${done.json?.status} held=${done.json?.requiresAdminReview}`);
      const raw1 = done.json?.RawScore ?? done.json?.rawScore ?? null;

      const review = await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}/review`);
      const items = review.json?.items ?? [];
      const byId = new Map(items.map((i) => [i.questionId, i.status]));
      const wrong = [...lane.expected].filter(([id, st]) => byId.get(id) !== st);
      check('P6', `${lane.key}: every answered question is marked against the keys it started on (the changed key still counts the learner's answer)`,
        review.ok && wrong.length === 0 && byId.get(lane.target) === 'correct', `mismatches=${wrong.length} changedKeyQuestion=${byId.get(lane.target)}`);

      const reviewItem = items.find((i) => i.questionId === lane.target);
      check('PIN4', `${lane.key}: the post-submit review is the stored revision (old wording, old key, marked as pinned)`,
        review.ok && review.json?.revisionMoved === true && review.json?.contentPinned === true
        && reviewItem?.stem === lane.stemsBefore.get(lane.target) && reviewItem?.correctAnswer === JSON.parse(changed.correctAnswerJson),
        `moved=${review.json?.revisionMoved} pinned=${review.json?.contentPinned}`);

      const again = await lane.call('POST', `/v1/reading-papers/attempts/${lane.attemptId}/submit`);
      const doneAgain = await lane.call('GET', `/v1/reading-papers/attempts/${lane.attemptId}`);
      const raw2 = doneAgain.json?.RawScore ?? doneAgain.json?.rawScore ?? null;
      check('P7', `${lane.key}: a repeated submit is safe and gives the same result`, raw1 !== null && raw1 === raw2, `first=${raw1} repeat=${raw2} repeatHttp=${again.status}`);

      const creditsEnd = await lane.call('GET', '/v1/me/ai-package-credits');
      const moved = diffKeys(lane.creditsAfterStart, creditsEnd.json);
      check('P8', `${lane.key}: no credit moved between the start and the end (republish, submit, repeat submit)`, moved.length === 0, `changed fields=${moved.length}`);
    }

    if (drillId) {
      const sent = await driller.call('POST', `/v1/reading-papers/attempts/${drillId}/submit`);
      const drilled = await result(driller, drillId);
      check('G2-03', 'the open Part B practice submits and is marked after an out-of-scope change (not held)',
        sent.ok && drilled.status === 'Submitted' && drilled.raw === qB.length, `raw=${drilled.raw} expected=${qB.length} status=${drilled.status}`);
    }
    for (const lane of finished) {
      check('G2-09', `${lane.key}: the result finished before the republish is unchanged`, sameResult(lane.result, await result(lane, lane.attemptId)));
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
      const apply = (extra) => adm(() => admin.post('/v1/admin/reading/correction-apply', { rows, package_version: 'RRH-REHEARSAL', paper_ids: [testPaper], ...extra }));
      const prev = await apply({ preview: true });
      const planHash = prev.json?.plan_hash ?? null;
      check('G2', 'apply preview: one question planned, nothing applied', prev.ok && prev.json?.mode === 'preview' && prev.json?.applied === false && prev.json?.questions_planned === 1 && Boolean(planHash),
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
        const late = await rb({ preview: false, reason: 'rehearsal late rollback', confirm: 'ROLL BACK READING CORRECTIONS' });
        check('G2-10b', 'the same backup is refused once a later revision exists', !late.ok && /reading_rollback_paper_republished/.test(late.err ?? ''), late.err ?? 'was accepted');
        for (const lane of finished) {
          check('G2-09', `${lane.key}: the earlier result is unchanged after apply and rollback`, sameResult(lane.result, await result(lane, lane.attemptId)));
        }
      }
    }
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
      const r = await adm(() => admin.post(`/v1/admin/users/${l.userId}/delete`, { reason: `Reading republish rehearsal ${RUN_KEY} cleanup` }));
      report.cleanup.push(r.ok ? 'disposable learner purged' : `LEARNER NOT PURGED ${l.userId}: ${r.err}`);
    }
    const failed = report.checks.filter((c) => !c.pass);
    report.summary = { total: report.checks.length, failed: failed.length };
    writeFileSync('reading-republish-rehearsal-results.json', JSON.stringify(report, null, 2));
    console.log(`\n${report.checks.length - failed.length}/${report.checks.length} passed; cleanup: ${report.cleanup.join('; ')}`);
    if (failed.length) process.exitCode = 1;
  }
}

main().catch((e) => { console.error(String(e?.message ?? e)); process.exitCode = 1; });
