#!/usr/bin/env node
// Owner-ordered production QA of the three 30 Nov 2026 reports (Writing marking, Study Plan and blank papers, checkout
// journey). Manual dispatch only. It works on disposable synthetic learners and purges them; the only existing account it
// reads is the QA letter's own stored test login, if it is one of them. It never re-reviews or changes a real candidate,
// with two exceptions: phase `rereview` is the owner-approved A3 re-review (1 Dec 2026) of the one QA letter the
// Re-review panel lists, and phases `notes-preview` / `notes-apply` are the owner-approved case-note corrections
// (1 Dec 2026, "fix everything"): they add source lines that 76 published tasks' stored notes lack, from the edit list in
// the temporary secret QA_NOTE_EDITS (the lines are exam content and never go in the repository or the log), and phase
// `rereview-named` queues the owner-approved re-review ("Yes, queue them", 1 Dec 2026) of the 38 letters that carry a false
// "not in the notes" correction, by id (QA_REREVIEW_IDS).
// No e-mail address, password or token is printed. The full evidence is encrypted for the person who dispatched the run
// (QA_EVIDENCE_PUBLIC_KEY); the log carries PASS/FAIL lines only.
//   QA_PHASES=inspect,writing,plan,blank,checkout node scripts/qa/report-30nov-check.mjs
import { createCipheriv, createHash, publicEncrypt, randomBytes, constants } from 'node:crypto';
import { gunzipSync } from 'node:zlib';
import { readFileSync, writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL, APP_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';
import { ACCOUNTS, configured, signIn } from './test-login.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const PHASES = new Set((process.env.QA_PHASES || 'inspect,writing,plan,blank,checkout').split(',').map((s) => s.trim()));
// Owner order 6 Dec 2026: phase `skill-ultimate` runs only the Writing / Speaking Ultimate publication check
// (scripts/qa/skill-ultimate-check.mjs) so it can use this already-registered manual workflow.
if (PHASES.has('skill-ultimate')) {
  const skillUltimate = await import('./skill-ultimate-check.mjs');
  try { await skillUltimate.main(); } catch (error) { console.error(`ABORTED: ${error.message}`); process.exitCode = 1; }
  process.exit(process.exitCode ?? 0);
}
// Owner order 7 Dec 2026: phase `mock-exams` switches the Mock Examination Centre to staff_only and checks it with
// disposable harness learners (scripts/qa/mock-exam-centre-check.mjs).
if (PHASES.has('mock-exams')) {
  const mockExams = await import('./mock-exam-centre-check.mjs');
  try { await mockExams.main(); } catch (error) { console.error(`ABORTED: ${error.message}`); process.exitCode = 1; }
  process.exit(process.exitCode ?? 0);
}
// Owner order 8 Dec 2026: phase `mock-exam-full` creates hidden test copies, a test set and runs one complete sitting
// with a disposable learner and mentor (scripts/qa/mock-exam-full-run.mjs).
if (PHASES.has('mock-exam-full')) {
  const fullRun = await import('./mock-exam-full-run.mjs');
  try { await fullRun.main(); } catch (error) { console.error(`ABORTED: ${error.message}`); process.exitCode = 1; }
  process.exit(process.exitCode ?? 0);
}
const QA_LETTER = '949ce6a7-dfb6-42a2-9852-3ade6a9d3de4';
const ADAM_TASK = '9c380c72-5037-46e5-8b48-3b6ff95ca928';
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const now = () => new Date().toISOString();
const report = { startedAt: now(), runKey: RUN_KEY, commit: process.env.GITHUB_SHA, phases: [...PHASES], checks: [], data: {}, cleanup: [] };

const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
const learners = [];

function check(ref, name, status, detail = '') {
  const value = typeof status === 'boolean' ? (status ? 'PASS' : 'FAIL') : status;
  report.checks.push({ ref, name, status: value, detail, at: now() });
  console.log(`${value}  ${ref} ${name}`);
}
const message = (error) => String(error?.message ?? error).replace(/[\w.+-]+@[\w.-]+/g, '[email]').slice(0, 400);

async function section(name, run) {
  try {
    await run();
  } catch (error) {
    check(name, `section stopped: ${message(error)}`, 'BLOCKED');
  }
}

async function learnerSession(email, password, deviceId) {
  const headers = { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web', 'X-OET-Device-Id': deviceId };
  const response = await fetch(`${API_URL}/v1/auth/sign-in`, {
    method: 'POST', headers, body: JSON.stringify({ email, password, rememberMe: false }),
  });
  const body = await response.json().catch(() => null);
  if (!response.ok || !body?.accessToken) throw new Error(`learner sign-in HTTP ${response.status} ${body?.code ?? ''}`);
  headers.Authorization = `Bearer ${body.accessToken}`;
  async function call(method, path, payload, extraHeaders) {
    for (let attempt = 0; ; attempt += 1) {
      const result = await fetch(`${API_URL}${path}`, {
        method, headers: { ...headers, ...extraHeaders },
        body: payload === undefined ? undefined : JSON.stringify(payload), signal: AbortSignal.timeout(90_000),
      });
      if (result.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      const text = await result.text();
      let json = null;
      try { json = text ? JSON.parse(text) : null; } catch { json = { nonJson: text.slice(0, 200) }; }
      return { ok: result.ok, status: result.status, json };
    }
  }
  call.headers = headers;
  return call;
}

async function provision(key, professionId) {
  const password = `Qa-${randomBytes(18).toString('base64url')}`;
  console.log(`::add-mask::${password}`);
  const email = syntheticEmail(RUN_KEY, key);
  const { userId } = await api.createLearner(admin, { email, name: `WQA ${key} report check ${RUN_KEY}`, professionId, password });
  const learner = { key, userId, professionId };
  learners.push(learner);
  learner.call = await learnerSession(email, password, deriveDeviceId(`${RUN_KEY}:${key}`));
  return learner;
}

const adminTry = async (path) => {
  try { return await admin.get(path); } catch (error) { return { error: message(error) }; }
};
const slim = (r) => ({ status: r.status, json: r.json });

// ───────────────────────── inspect: read only ─────────────────────────
async function inspect() {
  const selfCheck = await admin.post('/v1/admin/writing/validator-self-check', {});
  report.data.selfCheck = selfCheck;
  const qa = (selfCheck.cases ?? []).filter((r) => String(r.name).startsWith('QA 30 Nov'));
  check('W1', `Validator self-check on the live server: ${selfCheck.passed}/${selfCheck.total}, QA 30 Nov rows ${qa.length}`,
    qa.length > 0 && qa.every((r) => r.ok));

  report.data.adamTask = await adminTry(`/v1/admin/writing/tasks/${ADAM_TASK}`);
  report.data.adamModelAnswer = await adminTry(`/v1/admin/writing/tasks/${ADAM_TASK}/model-answer`);
  const stored = JSON.stringify(report.data.adamTask);
  check('W2', 'Stored Adam White task text contains "20 Leonard St, Lakeside"', /20 Leonard St(reet)?,? ?Lakeside/i.test(stored));

  report.data.qaLetterReport = await adminTry(`/v1/admin/writing/assessment-v11/reports/${QA_LETTER}`);
  report.data.reReview = await adminTry('/v1/admin/writing/re-review');
  const listed = (report.data.reReview.candidates ?? []);
  check('W3', `Re-review panel: ${listed.length} letters listed; QA letter listed: ${listed.some((c) => c.submissionId === QA_LETTER)}`, 'INFO');

  report.data.qaOwner = null;
  for (const name of Object.keys(ACCOUNTS).filter((n) => n !== 'ADMIN' && configured(n))) {
    try {
      const call = await signIn(name);
      const view = await call('GET', `/v1/writing/submissions/${QA_LETTER}/assessment-v11`);
      if (view.ok) {
        report.data.qaOwner = name;
        report.data.qaCandidateView = view.json;
        break;
      }
    } catch (error) {
      report.data[`signIn_${name}`] = message(error);
    }
  }
  check('W4', `QA letter candidate view reachable with a stored test login: ${report.data.qaOwner ?? 'none'}`, 'INFO');
}

// ───────────────────────── writing: fresh gradings ─────────────────────────
const bodyOf = (text) => text.split(/\n\s*\n/);
function addSlips(text) {
  const applied = [];
  let out = text;
  const article = / a (?=[bcdfghjklmnpqrstvw][a-z])/;
  if (article.test(out.slice(150))) {
    out = out.slice(0, 150) + out.slice(150).replace(article, ' an ');
    applied.push('"a" changed to "an" before a consonant');
  }
  for (const [pattern, replacement, label] of [
    [/\bhas been\b/, 'have been', '"has been" to "have been"'],
    [/\bhe was\b/i, 'he were', '"he was" to "he were"'],
    [/\bshe was\b/i, 'she were', '"she was" to "she were"'],
    [/\bhis\b/, 'he’s', '"his" to "he’s"'],
  ]) {
    if (applied.length >= 2) break;
    if (pattern.test(out)) { out = out.replace(pattern, replacement); applied.push(label); }
  }
  return { text: out, applied };
}
function omitNonKey(text) {
  const paragraphs = bodyOf(text);
  const social = /(lives|smok|alcohol|drink|married|widow|works|retired|hobb|exercise|diet)/i;
  for (let i = 0; i < paragraphs.length; i += 1) {
    const sentences = paragraphs[i].match(/[^.!?]+[.!?]+(\s|$)/g);
    if (!sentences || sentences.length < 2) continue;
    const index = sentences.findIndex((s) => social.test(s));
    if (index < 0) continue;
    const [removed] = sentences.splice(index, 1);
    paragraphs[i] = sentences.join('').trim();
    return { text: paragraphs.join('\n\n'), applied: [`removed background sentence: ${removed.trim()}`] };
  }
  return { text, applied: [] };
}

async function modelAnswerTask(profession) {
  const list = await admin.get(`/v1/admin/writing/tasks?profession=${profession}&status=published&pageSize=40`);
  for (const task of list.items ?? []) {
    const answer = await adminTry(`/v1/admin/writing/tasks/${task.id}/model-answer`);
    if (answer?.isCandidateVisible && answer.modelAnswerText) return { id: task.id, title: task.title, text: answer.modelAnswerText };
  }
  return null;
}

async function writing() {
  const cases = [];
  const old = await admin.get(`/v1/admin/writing/assessment-v11/reports/${QA_LETTER}`);
  cases.push({ key: 'adam', profession: 'nursing', scenarioId: ADAM_TASK, title: 'Nursing - Adam White (same QA letter)', text: old.originalLetterSnapshot, applied: ['unchanged QA letter'], expect: 'old 340/500, C 3/7, L 5/7' });

  // "adam-mark" marks the QA letter alone, on a disposable learner; the QA submission itself is not touched.
  const adamOnly = PHASES.has('adam-mark');
  const plan = adamOnly ? [] : [
    ['med', ['medicine'], 'slips', 'two minor slips'],
    ['pharm', ['pharmacy'], 'omit', 'one non-key omission'],
    ['physio', ['physiotherapy'], 'both', 'two slips and one non-key omission'],
    ['other', ['dentistry', 'occupational-therapy', 'radiography', 'optometry', 'podiatry', 'dietetics'], 'none', 'control: approved answer unchanged'],
  ];
  for (const [key, professions, variant, expect] of plan) {
    let task = null;
    let profession = null;
    for (const candidate of professions) {
      task = await modelAnswerTask(candidate);
      if (task) { profession = candidate; break; }
    }
    if (!task) { check('W5', `no released model answer found for ${professions.join('/')}`, 'BLOCKED'); continue; }
    let text = task.text;
    const applied = [];
    if (variant === 'omit' || variant === 'both') { const r = omitNonKey(text); text = r.text; applied.push(...r.applied); }
    if (variant === 'slips' || variant === 'both') { const r = addSlips(text); text = r.text; applied.push(...r.applied); }
    cases.push({ key, profession, scenarioId: task.id, title: task.title, text, applied, expect });
  }
  const weak = JSON.parse(readFileSync(new URL('./writing-prod-qa/realistic-letters.json', import.meta.url), 'utf8')).letters
    .find((l) => l.profession === 'nursing');
  if (!adamOnly) cases.push({ key: 'weak', profession: 'nursing', scenarioId: weak.scenarioId, title: `weak control letter ${weak.id}`, text: weak.text, applied: ['many planted defects'], expect: 'control: must stay low' });

  const expiresAt = new Date(Date.now() + 2 * 86_400_000).toISOString();
  for (const item of cases) {
    try {
      const learner = await provision(`w-${item.key}`, item.profession);
      await api.setWritingCredits(admin, learner.userId, 2, expiresAt);
      item.learner = learner;
      item.creditsBefore = slim(await learner.call('GET', '/v1/me/ai-package-credits?pageSize=50'));
      const created = await learner.call('POST', '/v1/writing/submissions', {
        scenarioId: item.scenarioId, mode: 'practice', letterContent: item.text,
        wordCount: item.text.split(/\s+/).filter(Boolean).length, timeSpentSeconds: 1500, inputSource: 'typed',
        submitTrigger: 'manual_confirmed', idempotencyKey: `qa-${RUN_KEY}-${item.key}`,
      });
      item.created = slim(created);
      item.submissionId = created.json?.id ?? null;
      check('W6', `submitted ${item.key} (${item.profession}) HTTP ${created.status}`, created.ok);
    } catch (error) {
      check('W6', `submit ${item.key}: ${message(error)}`, 'BLOCKED');
    }
  }

  const deadline = Date.now() + 50 * 60_000;
  const open = new Set(cases.filter((c) => c.submissionId));
  while (open.size > 0 && Date.now() < deadline) {
    await sleep(90_000);
    for (const item of [...open]) {
      try {
        const submission = await item.learner.call('GET', `/v1/writing/submissions/${item.submissionId}`);
        const view = await item.learner.call('GET', `/v1/writing/submissions/${item.submissionId}/assessment-v11`);
        item.submission = slim(submission);
        item.view = slim(view);
        const status = String(submission.json?.status ?? '').toLowerCase();
        const released = view.ok && JSON.stringify(view.json).includes('"criteria"') && /graded|completed|released/.test(status);
        if (released || /failed/.test(status)) {
          item.finishedAt = now();
          item.finalStatus = status;
          open.delete(item);
          check('W7', `${item.key} finished with status ${status}`, released);
        }
      } catch (error) {
        item.pollError = message(error);
      }
    }
  }
  for (const item of open) check('W7', `${item.key} not released within 50 minutes`, false);
  for (const item of cases) {
    if (!item.submissionId) continue;
    item.adminReport = await adminTry(`/v1/admin/writing/assessment-v11/reports/${item.submissionId}`);
    item.creditsAfter = slim(await item.learner.call('GET', '/v1/me/ai-package-credits?pageSize=50'));
  }
  report.data.writing = cases.map(({ learner, ...rest }) => rest);
  report.data.reReviewAfter = await adminTry('/v1/admin/writing/re-review');
}

// ───────────────────────── study plan ─────────────────────────
const isoDate = (days) => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10);

async function waitForPlan(learner, previousVersion, label) {
  let last = null;
  for (let i = 0; i < 30; i += 1) {
    await sleep(8_000);
    last = (await learner.call('GET', '/v1/study-plan')).json;
    if (last?.items?.length > 0 && String(last.state).toLowerCase() === 'completed' && last.version !== previousVersion) return last;
  }
  check('S0', `${label}: plan did not finish within 4 minutes (state ${last?.state}, tasks ${last?.items?.length})`, 'INFO');
  return last;
}

async function openTask(learner, item) {
  const route = String(item.route ?? '');
  const path = route.split('?')[0];
  let target = null;
  let match;
  if ((match = path.match(/^\/reading\/paper\/([^/]+)$/))) target = `/v1/reading-papers/papers/${match[1]}/structure`;
  else if ((match = path.match(/^\/listening\/(?:paper|player)\/([^/]+)$/))) target = `/v1/listening-papers/papers/${match[1]}/session`;
  else if ((match = path.match(/^\/speaking\/roleplay\/([^/]+)$/))) target = `/v1/speaking/role-play-cards/${match[1]}`;
  else if (path.startsWith('/writing')) target = '/v1/writing/scenarios';
  const web = await fetch(`${APP_URL}${route}`, { redirect: 'manual' }).then((r) => r.status).catch(() => 0);
  const opened = target ? await learner.call('GET', target) : null;
  return {
    subtest: item.subtest, itemType: item.itemType, slotKind: item.slotKind, weekIndex: item.weekIndex, title: item.title,
    dueDate: item.dueDate, route, web, apiPath: target, apiStatus: opened?.status ?? null, apiCode: opened?.json?.code ?? opened?.json?.errorCode ?? null,
  };
}

function summarise(plan, examDate) {
  const items = plan?.items ?? [];
  const count = (key) => items.reduce((acc, i) => ({ ...acc, [i[key] ?? 'none']: (acc[i[key] ?? 'none'] ?? 0) + 1 }), {});
  const dates = items.map((i) => String(i.dueDate)).sort();
  return { examDate, version: plan?.version, state: plan?.state, tasks: items.length, bySubtest: count('subtest'), byType: count('itemType'), bySlot: count('slotKind'), weeks: Math.max(0, ...items.map((i) => Number(i.weekIndex ?? 0))), firstDue: dates[0], lastDue: dates.at(-1) };
}

async function studyPlan() {
  const learner = await provision('plan', 'nursing');
  const data = (report.data.plan = { userId: learner.userId });
  data.initial = slim(await learner.call('GET', '/v1/study-plan'));
  data.goalsBefore = slim(await learner.call('GET', '/v1/learner/goals'));

  const near = isoDate(56);
  const saved = await learner.call('PATCH', '/v1/learner/goals', { targetExamDate: near, studyHoursPerWeek: 10, targetReadingScore: 350, targetListeningScore: 350, targetWritingScore: 350, targetSpeakingScore: 350 });
  data.saveNear = slim(saved);
  const planNear = await waitForPlan(learner, data.initial.json?.version, 'exam in 8 weeks');
  data.near = summarise(planNear, near);
  check('S1', `saving Goals built a plan by itself (exam in 8 weeks): ${data.near.tasks} tasks`, saved.ok && data.near.tasks > 0);

  data.opened = [];
  for (const item of planNear?.items ?? []) data.opened.push(await openTask(learner, item));
  const bad = data.opened.filter((o) => o.apiStatus !== null && o.apiStatus >= 400);
  const gone = data.opened.filter((o) => o.web === 404);
  check('S3', `${data.opened.length} tasks opened: ${bad.length} answered an error from the content API, ${gone.length} web 404`, data.opened.length > 0 && bad.length === 0 && gone.length === 0);

  // Personalised changes, then a rebuild with an exam date far beyond 16 weeks.
  const open = (planNear?.items ?? []).filter((i) => /not/i.test(String(i.status)));
  const personalised = {};
  if (open.length >= 3) {
    const moved = open[0];
    const newDate = isoDate(9);
    personalised.reschedule = { itemId: moved.itemId, title: moved.title, to: newDate, result: slim(await learner.call('POST', `/v1/study-plan/items/${moved.itemId}/reschedule`, { dueDate: newDate })) };
    for (const item of open.slice(1)) {
      const options = await learner.call('POST', `/v1/study-plan/items/${item.itemId}/swap`, {});
      const pick = options.json?.candidates?.[0];
      if (!pick) continue;
      personalised.swap = { from: item.title, to: pick.title, result: slim(await learner.call('POST', `/v1/study-plan/items/${item.itemId}/swap`, { replacementContentId: pick.contentId })) };
      break;
    }
    const done = open.at(-1);
    personalised.complete = { itemId: done.itemId, title: done.title, result: slim(await learner.call('POST', `/v1/study-plan/items/${done.itemId}/complete`, {})) };
  }
  data.personalised = personalised;
  data.beforeRebuild = (await learner.call('GET', '/v1/study-plan')).json;

  const far = isoDate(300);
  const savedFar = await learner.call('PATCH', '/v1/learner/goals', { targetExamDate: far });
  const planFar = await waitForPlan(learner, data.beforeRebuild?.version, 'exam in 43 weeks');
  data.far = summarise(planFar, far);
  data.afterRebuild = planFar;
  check('S2', `exam in 43 weeks built a plan: ${data.far.tasks} tasks over ${data.far.weeks} week index, last due ${data.far.lastDue}`, savedFar.ok && data.far.tasks > 0);
  const after = planFar?.items ?? [];
  data.kept = {
    rescheduled: after.some((i) => i.itemId === personalised.reschedule?.itemId),
    swappedIn: after.some((i) => i.itemId === personalised.swap?.result?.json?.itemId),
    completed: after.some((i) => i.itemId === personalised.complete?.itemId),
  };
  check('S4', `rebuild keeps moved task: ${data.kept.rescheduled}; swapped task: ${data.kept.swappedIn}; completed task: ${data.kept.completed}`, 'INFO');

  // Repair on open: the account's profession changes without a goals change, so its Speaking cards can no longer open.
  const beforeRepair = (await learner.call('GET', '/v1/study-plan')).json;
  data.beforeRepair = beforeRepair;
  const changed = await admin.put(`/v1/admin/users/${learner.userId}/profile`, { professionId: 'medicine' }).then(() => 'ok').catch(message);
  data.professionChange = changed;
  const afterRepair = (await learner.call('GET', '/v1/study-plan')).json;
  data.afterRepair = afterRepair;
  const byId = new Map((afterRepair?.items ?? []).map((i) => [i.itemId, i]));
  data.repairDiff = (beforeRepair?.items ?? [])
    .map((i) => ({ id: i.itemId, subtest: i.subtest, status: i.status, before: i.route, after: byId.get(i.itemId)?.route }))
    .filter((d) => d.before !== d.after);
  data.repairOpened = [];
  for (const item of (afterRepair?.items ?? []).filter((i) => data.repairDiff.some((d) => d.id === i.itemId))) data.repairOpened.push(await openTask(learner, item));
  check('S5', `open plan after the content became unopenable: ${data.repairDiff.length} tasks repaired in place, ${data.repairOpened.filter((o) => o.apiStatus >= 400).length} still broken`,
    data.repairDiff.length > 0 && data.repairOpened.every((o) => !(o.apiStatus >= 400)));

  data.coverage = slim(await learner.call('GET', '/v1/free-practice/coverage'));
  const reading = (afterRepair?.items ?? []).find((i) => /^\/reading\/paper\//.test(i.route ?? ''));
  const listening = (afterRepair?.items ?? []).find((i) => /^\/listening\/(paper|player)\//.test(i.route ?? ''));
  report.data.planPapers = { reading: reading?.route.split('/')[3]?.split('?')[0], listening: listening?.route.split('/')[3]?.split('?')[0] };
}

// ───────────────────────── blank papers ─────────────────────────
function firstQuestions(node, out = []) {
  if (Array.isArray(node)) node.forEach((n) => firstQuestions(n, out));
  else if (node && typeof node === 'object') {
    if (Array.isArray(node.questions)) node.questions.forEach((q) => q.id && out.push(q.id));
    Object.values(node).forEach((v) => firstQuestions(v, out));
  }
  return out;
}

async function blankPapers() {
  const learner = await provision('blank', 'nursing');
  const data = (report.data.blank = { userId: learner.userId });
  const snapshot = async () => ({
    credits: slim(await learner.call('GET', '/v1/me/ai-package-credits?pageSize=50')),
    adminCredits: await api.creditSnapshot(admin, learner.userId).catch(message),
    coverage: slim(await learner.call('GET', '/v1/free-practice/coverage')),
    performance: slim(await learner.call('GET', '/v1/me/performance')),
    attempts: slim(await learner.call('GET', '/v1/me/attempts?limit=20')),
    progress: slim(await learner.call('GET', '/v1/progress')),
    planSummary: slim(await learner.call('GET', '/v1/study-plan/summary')),
  });
  await admin.post(`/v1/admin/ai-package-credits/${learner.userId}/adjust`, {
    sharedCreditsDelta: 0, flexibleCreditsDelta: 0, writingOnlyCreditsDelta: 0, speakingOnlyCreditsDelta: 0,
    listeningTestsDelta: 0, readingTestsDelta: 0, mockExamsDelta: 0, sharedCreditsSet: 0, flexibleCreditsSet: 0,
    writingOnlyCreditsSet: 0, speakingOnlyCreditsSet: 0, listeningTestsSet: 3, readingTestsSet: 3, mockExamsSet: 0,
    expiresAt: new Date(Date.now() + 2 * 86_400_000).toISOString(), reason: 'Owner-ordered QA of the 30 Nov reports: disposable learner',
  });
  data.before = await snapshot();

  const home = await learner.call('GET', '/v1/reading-papers/home');
  data.readingHome = { status: home.status, keys: Object.keys(home.json ?? {}) };
  const readingIds = [report.data.planPapers?.reading, ...(home.json?.papers ?? []).map((p) => p.id ?? p.paperId)].filter(Boolean);
  const listeningIds = [report.data.planPapers?.listening].filter(Boolean);

  async function attempt(kind, paperId, answerOne) {
    const base = kind === 'reading' ? '/v1/reading-papers' : '/v1/listening-papers';
    const structure = await learner.call('GET', `${base}/papers/${paperId}/${kind === 'reading' ? 'structure' : 'session'}`);
    const started = await learner.call('POST', `${base}/papers/${paperId}/attempts`, kind === 'reading' ? undefined : { mode: 'exam' });
    const attemptId = started.json?.attemptId ?? started.json?.id;
    const result = { kind, paperId, answerOne, started: slim(started) };
    if (!attemptId) return result;
    if (answerOne) {
      const [question] = firstQuestions(structure.json);
      result.answer = slim(await learner.call('PUT', `${base}/attempts/${attemptId}/answers/${question}`, kind === 'reading' ? { userAnswerJson: '"A"' } : { userAnswer: 'A' }));
    }
    result.submitted = slim(await learner.call('POST', `${base}/attempts/${attemptId}/submit`, kind === 'reading' ? undefined : {}, { 'Idempotency-Key': `qa-${RUN_KEY}-${attemptId}` }));
    return result;
  }

  data.blankReading = await attempt('reading', readingIds[0], false);
  if (listeningIds[0]) data.blankListening = await attempt('listening', listeningIds[0], false);
  await sleep(20_000);
  data.afterBlank = await snapshot();
  check('B1', `blank Reading submitted (HTTP ${data.blankReading.submitted?.status}) and Listening (HTTP ${data.blankListening?.submitted?.status})`,
    Boolean(data.blankReading.submitted?.json) && data.blankReading.submitted.status < 300);
  if (readingIds[1] ?? readingIds[0]) data.oneAnswer = await attempt('reading', readingIds[1] ?? readingIds[0], true);
  await sleep(20_000);
  data.afterOneAnswer = await snapshot();
}

// ───────────────────────── registration and checkout (no payment is made) ─────────────────────────
async function checkout() {
  const data = (report.data.checkout = {});
  const password = `Qa-${randomBytes(18).toString('base64url')}`;
  console.log(`::add-mask::${password}`);
  const email = syntheticEmail(RUN_KEY, 'register');
  data.signupCatalog = await fetch(`${API_URL}/v1/auth/catalog/signup`).then(async (r) => ({ status: r.status, professions: (await r.json().catch(() => ({}))).professions?.length ?? null }));
  const response = await fetch(`${API_URL}/v1/auth/register`, {
    method: 'POST', headers: { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web' },
    body: JSON.stringify({ email, password, role: 'learner', displayName: 'WQA Register', firstName: 'WQA', lastName: 'Register', mobileNumber: '+447000000000', examTypeId: 'oet', professionId: 'nursing', countryTarget: 'United Kingdom', targetExamDate: isoDate(90), agreeToTerms: true, agreeToPrivacy: true, marketingOptIn: false }),
  });
  const body = await response.json().catch(() => null);
  const newId = body?.currentUser?.userId ?? body?.userId ?? null;
  data.register = { status: response.status, code: body?.code ?? null, signedIn: Boolean(body?.accessToken), emailVerified: body?.currentUser?.isEmailVerified ?? null, errors: body?.fieldErrors ?? null, keys: Object.keys(body ?? {}) };
  if (newId) learners.push({ key: 'register', userId: newId });
  check('C1', `public registration endpoint HTTP ${response.status}`, response.ok);

  const learner = await provision('buy', 'nursing');
  data.userId = learner.userId;
  data.plans = slim(await learner.call('GET', '/v1/billing/plans'));
  data.catalog = await fetch(`${API_URL}/v1/catalog/products`).then((r) => r.status);
  data.gateways = {};
  for (const region of ['global', 'egypt']) data.gateways[region] = slim(await learner.call('GET', `/v1/billing/payment-gateways?region=${region}`));
  data.manualMethods = slim(await learner.call('GET', '/v1/billing/payment-methods'));
  data.accessBefore = slim(await learner.call('GET', '/v1/billing/summary'));
  const plans = Array.isArray(data.plans.json) ? data.plans.json : (data.plans.json?.items ?? data.plans.json?.plans ?? []);
  const priced = plans.map((p) => ({ code: p.code ?? p.id, price: Number(p.price?.amount ?? p.price ?? 0), name: p.name ?? p.label })).filter((p) => p.price > 0).sort((a, b) => a.price - b.price);
  const plan = priced.find((p) => /quick/i.test(String(p.code))) ?? priced[0];
  data.chosenPlan = plan ?? null;
  if (!plan) { check('C2', 'no priced plan returned for a Nursing learner', false); return; }
  const quote = await learner.call('GET', `/v1/billing/quote?productType=plan_purchase&quantity=1&priceId=${encodeURIComponent(plan.code)}`);
  data.quote = slim(quote);
  check('C2', `quote for ${plan.code}: HTTP ${quote.status}`, quote.ok);
  data.sessions = [];
  for (const region of ['global', 'egypt']) {
    const names = (data.gateways[region].json?.methods ?? []).map((m) => m.name).concat(data.gateways[region].json?.methods ? [] : data.gateways[region].json?.gateways ?? []);
    for (const gateway of names) {
      const session = await learner.call('POST', '/v1/billing/checkout-sessions', { productType: 'plan_purchase', quantity: 1, priceId: plan.code, gateway, quoteId: quote.json?.quoteId ?? null, idempotencyKey: `qa-${RUN_KEY}-${region}-${gateway}` });
      let host = null;
      try { host = new URL(session.json?.checkoutUrl).host; } catch { /* no URL */ }
      data.sessions.push({ region, gateway, status: session.status, host, clientSecret: Boolean(session.json?.clientSecret), code: session.json?.code ?? session.json?.errorCode ?? null, message: session.json?.message ?? null });
      check('C3', `checkout session ${region}/${gateway}: HTTP ${session.status} ${host ?? ''}`, session.ok);
    }
  }
  data.accessAfterSessions = slim(await learner.call('GET', '/v1/billing/summary'));
  const granted = await admin.post(`/v1/admin/users/${learner.userId}/access/packages`, {
    planCode: plan.code, makePrimary: true, grantIncludedCredits: true, overrideProfessionMismatch: false,
    reason: 'Owner-ordered QA of the 30 Nov reports (disposable account, no payment)',
  }).then((r) => ({ ok: true, subscriptions: r.subscriptions })).catch((error) => ({ ok: false, error: message(error) }));
  data.granted = granted;
  data.accessAfterGrant = slim(await learner.call('GET', '/v1/billing/summary'));
  data.creditsAfterGrant = slim(await learner.call('GET', '/v1/me/ai-package-credits?pageSize=20'));
  check('C4', 'admin activation gives the subscription (payment webhook NOT exercised)', granted.ok && granted.subscriptions?.some((s) => s.status === 'Active'));
}

// ───────────────────────── follow-up: what the first run could not prove ─────────────────────────
async function followup() {
  const data = (report.data.followup = {});

  // 1. Public registration, sent as the web app sends it (with a device id).
  const password = `Qa-${randomBytes(18).toString('base64url')}`;
  console.log(`::add-mask::${password}`);
  const response = await fetch(`${API_URL}/v1/auth/register`, {
    method: 'POST', headers: { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web', 'X-OET-Device-Id': deriveDeviceId(`${RUN_KEY}:register`) },
    body: JSON.stringify({ email: syntheticEmail(RUN_KEY, 'register'), password, role: 'learner', displayName: 'WQA Register', firstName: 'WQA', lastName: 'Register', mobileNumber: '+447000000000', examTypeId: 'oet', professionId: 'nursing', countryTarget: 'United Kingdom', targetExamDate: isoDate(90), agreeToTerms: true, agreeToPrivacy: true, marketingOptIn: false }),
  });
  const body = await response.json().catch(() => null);
  const newId = body?.currentUser?.userId ?? null;
  data.register = { status: response.status, code: body?.code ?? null, message: body?.message ?? null, userId: newId, emailVerified: body?.currentUser?.isEmailVerified ?? null, requiresEmailVerification: body?.currentUser?.requiresEmailVerification ?? null, signedIn: Boolean(body?.accessToken) };
  if (newId) learners.push({ key: 'register', userId: newId });
  check('C1b', `public registration HTTP ${response.status}`, response.ok);

  // 2. Blank Listening and Reading on an account with no credits and no package, and what they consume.
  const blank = await provision('fu-blank', 'nursing');
  const audit = () => adminTry(`/v1/admin/free-practice/accounts?query=${encodeURIComponent(blank.userId)}`);
  data.auditBefore = await audit();
  data.audioCheck = slim(await blank.call('POST', '/v1/listening-pathway/audio-check', { outcome: 'clear', volumeLevel: 70 }));
  const run = async (base, paperId, startBody) => {
    const started = await blank.call('POST', `${base}/papers/${paperId}/attempts`, startBody);
    const attemptId = started.json?.attemptId ?? started.json?.id;
    const result = { paperId, started: { status: started.status, code: started.json?.code ?? null, attemptId } };
    if (attemptId) result.submitted = slim(await blank.call('POST', `${base}/attempts/${attemptId}/submit`, startBody ? {} : undefined, { 'Idempotency-Key': `qa-${RUN_KEY}-${attemptId}` }));
    return result;
  };
  data.listening = await run('/v1/listening-papers', '99503558bc7446e28c44d7dea7fff983', { mode: 'exam' });
  data.reading = await run('/v1/reading-papers', '54b16f92f74e437b8da0005d87811f84', undefined);
  await sleep(20_000);
  data.auditAfter = await audit();
  data.performance = slim(await blank.call('GET', '/v1/me/performance'));
  data.attempts = slim(await blank.call('GET', '/v1/me/attempts?limit=10'));
  data.credits = slim(await blank.call('GET', '/v1/me/ai-package-credits?pageSize=20'));
  const listened = data.performance.json?.subtests?.find((x) => x.subtest === 'listening');
  check('B2', `blank Listening: submitted HTTP ${data.listening.submitted?.status}; counted results ${listened?.completed}`,
    data.listening.submitted?.status < 300 && listened?.completed === 0);

  // 3. Review and Speaking role-play tasks: a learner with wrong answers, and a Medicine learner.
  data.plans = {};
  for (const [key, profession] of [['fu-review', 'nursing'], ['fu-med', 'medicine']]) {
    const learner = await provision(key, profession);
    if (key === 'fu-review') {
      const paper = 'f9a5adf2ba08485aaa8844e3a7a72aa4';
      const structure = await learner.call('GET', `/v1/reading-papers/papers/${paper}/structure`);
      const started = await learner.call('POST', `/v1/reading-papers/papers/${paper}/attempts`);
      for (const question of firstQuestions(structure.json).slice(0, 6)) {
        await learner.call('PUT', `/v1/reading-papers/attempts/${started.json?.attemptId}/answers/${question}`, { userAnswerJson: '"zz"' });
      }
      await learner.call('POST', `/v1/reading-papers/attempts/${started.json?.attemptId}/submit`, undefined, { 'Idempotency-Key': `qa-${RUN_KEY}-review` });
      await sleep(20_000);
    }
    const initial = (await learner.call('GET', '/v1/study-plan')).json;
    await learner.call('PATCH', '/v1/learner/goals', { targetExamDate: isoDate(42), studyHoursPerWeek: 12, weakSubtests: ['speaking', 'reading'] });
    const plan = await waitForPlan(learner, initial?.version, key);
    const items = plan?.items ?? [];
    const kinds = {};
    for (const i of items) kinds[`${i.subtest}|${i.itemType}|${i.slotKind}`] = (kinds[`${i.subtest}|${i.itemType}|${i.slotKind}`] ?? 0) + 1;
    const picked = items.filter((i) => /review/i.test(`${i.itemType} ${i.slotKind}`) || /roleplay|review|recalls/.test(String(i.route)));
    const opened = [];
    for (const item of picked.slice(0, 25)) opened.push(await openTask(learner, item));
    data.plans[key] = { profession, tasks: items.length, kinds, opened };
    check('S6', `${key}: ${items.length} tasks, ${picked.length} review or role-play tasks, ${opened.filter((o) => o.apiStatus >= 400).length} content errors`, 'INFO');

    if (key !== 'fu-med') continue;
    // 4. Repair on open: tasks of this disposable learner are pointed at pages that cannot open.
    const targets = [
      [items.find((i) => String(i.route).startsWith('/reading/paper/')), '/reading/paper/qa-missing-paper'],
      [items.find((i) => String(i.route).startsWith('/listening/paper/')), '/listening/paper/qa-missing-paper'],
      [items.find((i) => i.subtest === 'speaking'), '/speaking/expert-request'],
    ].filter(([item]) => item);
    for (const [item, contentRoute] of targets) await admin.post(`/v1/admin/study-plan/${learner.userId}/items/${item.itemId}/override`, { contentRoute });
    const repaired = (await learner.call('GET', '/v1/study-plan')).json;
    const byId = new Map((repaired?.items ?? []).map((i) => [i.itemId, i]));
    data.repair = [];
    for (const [item, broken] of targets) {
      const after = byId.get(item.itemId);
      const open = after ? await openTask(learner, after) : null;
      data.repair.push({ itemId: item.itemId, before: item.route, broken, after: after?.route, title: after?.title, apiStatus: open?.apiStatus ?? null, web: open?.web ?? null });
    }
    data.repairTaskCount = { before: items.length, after: repaired?.items?.length };
    const fixed = data.repair.filter((r) => r.after && r.after !== r.broken && !(r.apiStatus >= 400));
    check('S5b', `repair on open: ${fixed.length}/${data.repair.length} broken links replaced`, data.repair.length > 0 && fixed.length === data.repair.length);
  }
}

// Repair on open only. The saved link is read back before the learner opens the plan.
async function repairOnly() {
  const data = (report.data.repairOnly = {});
  const learner = await provision('repair', 'medicine');
  const initial = (await learner.call('GET', '/v1/study-plan')).json;
  await learner.call('PATCH', '/v1/learner/goals', { targetExamDate: isoDate(42), studyHoursPerWeek: 12, weakSubtests: ['speaking', 'reading'] });
  const items = (await waitForPlan(learner, initial?.version, 'repair'))?.items ?? [];
  const targets = [
    [items.find((i) => String(i.route).startsWith('/reading/paper/')), '/reading/paper/qa-missing-paper'],
    [items.find((i) => String(i.route).startsWith('/listening/paper/')), '/listening/paper/qa-missing-paper'],
    [items.find((i) => String(i.route).startsWith('/speaking/roleplay/')), '/speaking/roleplay/qa-missing-card'],
    [items.find((i) => String(i.route) === '/pronunciation'), '/speaking/expert-request'],
  ].filter(([item]) => item);
  data.override = [];
  for (const [item, contentRoute] of targets) {
    const outcome = await admin.post(`/v1/admin/study-plan/${learner.userId}/items/${item.itemId}/override`, { contentRoute }).then(() => 'ok').catch(message);
    data.override.push({ itemId: item.itemId, outcome });
  }
  const repaired = (await learner.call('GET', '/v1/study-plan')).json;
  data.adminView = await adminTry(`/v1/admin/study-plan/${learner.userId}`);
  const byId = new Map((repaired?.items ?? []).map((i) => [i.itemId, i]));
  data.repair = [];
  for (const [item, broken] of targets) {
    const after = byId.get(item.itemId);
    const open = after ? await openTask(learner, after) : null;
    data.repair.push({ itemId: item.itemId, before: item.route, broken, after: after?.route, titleBefore: item.title, title: after?.title, status: after?.status, apiStatus: open?.apiStatus ?? null, web: open?.web ?? null });
  }
  data.taskCount = { before: items.length, after: repaired?.items?.length };
  data.untouchedChanged = items.filter((i) => !targets.some(([t]) => t.itemId === i.itemId) && byId.get(i.itemId)?.route !== i.route).length;
  const fixed = data.repair.filter((r) => r.after && r.after !== r.broken && !(r.apiStatus >= 400));
  check('S5b', `repair on open: ${fixed.length}/${data.repair.length} broken links replaced, ${data.untouchedChanged} other tasks changed`, data.repair.length > 0 && fixed.length === data.repair.length);
}

// ───────────────────────── 1 Dec fixes: task override, swap offers, SAMI and blank papers ─────────────────────────
// One text turn over the assistant hub's long-polling transport, then the stored conversation.
async function askSami(learner, question) {
  const negotiated = await learner.call('POST', '/v1/ai-assistant/hub/negotiate?negotiateVersion=1');
  const url = `${API_URL}/v1/ai-assistant/hub?id=${encodeURIComponent(negotiated.json?.connectionToken ?? '')}`;
  const headers = { ...learner.call.headers, 'Content-Type': 'text/plain;charset=UTF-8' };
  const frames = [];
  const poll = async () => {
    const response = await fetch(url, { headers, signal: AbortSignal.timeout(120_000) });
    if (response.status !== 200) throw new Error(`assistant hub poll HTTP ${response.status}`);
    for (const part of (await response.text()).split('\x1e')) if (part) frames.push(JSON.parse(part));
  };
  const send = async (payload) => {
    const response = await fetch(url, { method: 'POST', headers, body: `${JSON.stringify(payload)}\x1e` });
    if (!response.ok) throw new Error(`assistant hub send HTTP ${response.status}`);
  };
  const until = async (done) => {
    const deadline = Date.now() + 240_000;
    let found;
    while (!(found = frames.find(done))) {
      if (Date.now() > deadline) throw new Error('assistant turn timed out');
      await poll();
    }
    return found;
  };
  await poll();
  await send({ protocol: 'json', version: 1 });
  await send({ type: 1, invocationId: '1', target: 'CreateThread', arguments: ['QA check'] });
  const threadId = (await until((f) => f.type === 3 && f.invocationId === '1')).result?.id;
  await send({ type: 1, target: 'StartTurn', arguments: [threadId, question, null, null, null, null] });
  await until((f) => f.target === 'MessageComplete' || f.target === 'TurnError');
  await fetch(url, { method: 'DELETE', headers }).catch(() => {});
  const messages = (await learner.call('GET', `/v1/ai-assistant/threads/${threadId}/messages`)).json;
  return { threadId, events: frames.filter((f) => f.target && f.target !== 'MessageDelta').map((f) => ({ target: f.target, arguments: f.arguments })), messages };
}

async function fixes() {
  const data = (report.data.fixes = {});
  const learner = await provision('fixes', 'medicine');
  const initial = (await learner.call('GET', '/v1/study-plan')).json;
  await learner.call('PATCH', '/v1/learner/goals', { targetExamDate: isoDate(42), studyHoursPerWeek: 12, weakSubtests: ['speaking', 'reading'] });
  const items = (await waitForPlan(learner, initial?.version, 'fixes'))?.items ?? [];
  const pathOf = (route) => String(route ?? '').split('?')[0];
  const paperItem = (subtest) => items.find((i) => pathOf(i.route).startsWith(`/${subtest}/paper/`));

  // Swap offers must not repeat anything the plan already holds.
  const planned = new Set(items.map((i) => pathOf(i.route)).filter((r) => /\/(paper|roleplay)\//.test(r)));
  data.swaps = [];
  for (const item of items.filter((i) => planned.has(pathOf(i.route))).slice(0, 10)) {
    const offers = (await learner.call('POST', `/v1/study-plan/items/${item.itemId}/swap`, {})).json?.candidates;
    data.swaps.push({ itemId: item.itemId, route: item.route, offers });
  }
  const offered = data.swaps.flatMap((s) => s.offers ?? []);
  const repeated = offered.filter((o) => planned.has(pathOf(o.route)));
  check('F3', `swap: ${data.swaps.length} tasks asked, ${offered.length} offers, ${repeated.length} already in the plan`,
    data.swaps.length > 0 && data.swaps.every((s) => Array.isArray(s.offers)) && repeated.length === 0);

  // The admin override answers success and writes its audit entry.
  const targets = [[paperItem('reading'), '/reading/paper/qa-missing-paper'], [paperItem('listening'), '/listening/paper/qa-missing-paper']].filter(([item]) => item);
  data.override = [];
  for (const [item, contentRoute] of targets) {
    const outcome = await admin.post(`/v1/admin/study-plan/${learner.userId}/items/${item.itemId}/override`, { contentRoute }).then(() => 'ok').catch(message);
    data.override.push({ itemId: item.itemId, outcome });
  }
  data.audit = await adminTry('/v1/admin/audit-logs?action=study_plan.admin_override_item&pageSize=10');
  const audited = data.override.filter((o) => JSON.stringify(data.audit).includes(o.itemId));
  check('F2', `task override: ${data.override.filter((o) => o.outcome === 'ok').length}/${targets.length} answered success, ${audited.length} in the audit log`,
    targets.length > 0 && data.override.every((o) => o.outcome === 'ok') && audited.length === targets.length);

  // SAMI reads a blank paper as submitted blank, never as a 0 score.
  data.audioCheck = slim(await learner.call('POST', '/v1/listening-pathway/audio-check', { outcome: 'clear', volumeLevel: 70 }));
  data.blank = [];
  for (const [base, item, startBody] of [['/v1/reading-papers', paperItem('reading'), undefined], ['/v1/listening-papers', paperItem('listening'), { mode: 'exam' }]]) {
    const paperId = pathOf(item?.route).split('/')[3];
    const started = await learner.call('POST', `${base}/papers/${paperId}/attempts`, startBody);
    const attemptId = started.json?.attemptId ?? started.json?.id;
    const submitted = attemptId ? await learner.call('POST', `${base}/attempts/${attemptId}/submit`, startBody ? {} : undefined, { 'Idempotency-Key': `qa-${RUN_KEY}-${attemptId}` }) : null;
    data.blank.push({ base, paperId, started: started.status, submitted: submitted?.status ?? null });
  }
  check('F0', `blank Reading and Listening submitted: HTTP ${data.blank.map((b) => b.submitted).join(', ')}`, data.blank.every((b) => b.submitted < 300 && b.submitted !== null));
  await sleep(20_000);
  data.sami = await askSami(learner, 'Look at my recent attempts. What score did I get on my latest Reading paper, and on my latest Listening paper?');
  const stored = JSON.stringify(data.sami);
  const usedTool = stored.includes('get_user_recent_attempts');
  check('F1', `SAMI used the recent-attempts tool: ${usedTool}; saw the blank wording: ${/nothing answered/i.test(stored)}`,
    usedTool && /nothing answered/i.test(stored));
}

// ───────────────────────── owner approval A1 (1 Dec 2026): the Adam White notes ─────────────────────────
// Adds the source lines (scripts/materials/adam_white_vector_pdf.py) that the stored notes lack. "adam-preview" writes
// nothing. "adam-apply" saves once, and refuses unless the stored notes are exactly the ones the QA letter was marked on.
const FATHER_STORED = 'His father had colon cancer in 1997, treated with resection and anastomosis, with no problems since.';
function adamCorrected(lines) {
  const out = lines.map((l) => ({ text: l.text, relevance: l.relevance }));
  const insert = (anchor, offset, texts) => {
    const at = out.findIndex((l) => l.text.startsWith(anchor));
    if (at < 0) throw new Error(`anchor line not found: ${anchor}`);
    out.splice(at + offset, 0, ...texts.map((text) => ({ text, relevance: 'maybe' })));
  };
  const father = out.find((l) => l.text === FATHER_STORED);
  if (!father) throw new Error('family history line not found');
  father.text = 'His father had colon cancer in 1997, with a recent resection and anastomosis, and no problems since.';
  insert('Mr Adam White, DOB', 0, ['You are a practice nurse for a general practitioner and you are preparing a patient for a day colonoscopy procedure in hospital next week. Your practice is seeing the patient for the first time.']);
  insert('Mr Adam White, DOB', 1, ['Address: 20 Leonard St, Lakeside.']);
  insert('He is to be reviewed by the doctor and nurse', 0, ['The doctor recommended discussions with the nurse about pre-procedure assessment and management.']);
  insert('His observations were', 0, [
    'Nurse discussion: the pre-procedure assessment and management were explained to him.',
    'Nurse discussion: a letter is to be sent to the day surgery nurse at the clinic where the procedure will take place.',
  ]);
  return out;
}

async function adamNotes(apply) {
  const data = (report.data.adamNotes = { apply });
  const base = `/v1/admin/writing/tasks/${ADAM_TASK}`;
  const read = async () => (await admin.get(`/v1/admin/writing/scenarios/${ADAM_TASK}`)).caseNotesStructured;
  const asRows = (lines) => lines.map((l, i) => ({ ordinal: i + 1, sentenceText: l.text, relevance: l.relevance, notes: null }));
  const letter = await admin.get(`/v1/admin/writing/assessment-v11/reports/${QA_LETTER}`);
  data.before = await read();
  data.modelAnswerBefore = await adminTry(`${base}/model-answer`);
  data.editorialBefore = await adminTry(`${base}/model-answer/editorial`);
  data.leakAudit = await adminTry('/v1/admin/writing/tasks/answer-leak-audit?status=published')
    .then((r) => r.error ?? r.rows?.find((x) => JSON.stringify(x).includes(ADAM_TASK)) ?? 'task not listed');
  data.proposed = adamCorrected(data.before);
  const validate = (lines) => admin.post(`${base}/model-answer/validate`, { letterText: data.modelAnswerBefore.modelAnswerText, includeSemantic: false, caseNotes: asRows(lines) })
    .catch((error) => ({ error: message(error) }));
  data.gateCurrent = await validate(data.before);
  data.gateProposed = await validate(data.proposed);
  const known = new Set((data.gateCurrent.deterministicFindings ?? []).map((f) => `${f.ruleId}|${f.quote}`));
  data.newFindings = (data.gateProposed.deterministicFindings ?? []).filter((f) => !known.has(`${f.ruleId}|${f.quote}`));
  const untouched = data.before.map((l) => l.text.trim()).join('\n') === letter.caseNotesSnapshot
    && data.before.every((l, i) => l.index === i + 1);
  check('A1a', `stored notes ${data.before.length} lines, same as the QA snapshot: ${untouched}; proposed ${data.proposed.length}; new model-answer findings: ${data.newFindings.length}`,
    untouched && !data.gateProposed.error && data.newFindings.length === 0);
  if (!apply) return;
  if (!untouched || data.gateProposed.error || data.newFindings.length) throw new Error('not saved: the preconditions failed');
  await admin.put(`${base}/case-notes`, { sentences: data.proposed.map((l, i) => ({ ordinal: i + 1, text: l.text, relevance: l.relevance, notes: null })) });
  data.after = await read();
  data.modelAnswerAfter = await adminTry(`${base}/model-answer`);
  data.editorialAfter = await adminTry(`${base}/model-answer/editorial`);
  data.reReview = await adminTry('/v1/admin/writing/re-review');
  check('A1b', `saved: ${data.after.length} lines, exactly as proposed`,
    JSON.stringify(data.after.map((l) => l.text)) === JSON.stringify(data.proposed.map((l) => l.text)));
  check('A1c', `model answer still visible to candidates: ${data.modelAnswerAfter.isCandidateVisible} (before ${data.modelAnswerBefore.isCandidateVisible}); sign-off ${data.editorialBefore.state ?? '?'} -> ${data.editorialAfter.state ?? '?'}`,
    data.modelAnswerAfter.isCandidateVisible === data.modelAnswerBefore.isCandidateVisible);
  const listed = data.reReview.candidates ?? [];
  check('A1d', `Re-review panel: ${listed.length} letters listed; QA letter listed: ${listed.some((c) => c.submissionId === QA_LETTER)}`, 'INFO');
}

// ───────────────── rereview: owner-approved A3 (1 Dec 2026), the QA letter only ─────────────────
async function reReviewQaLetter() {
  const base = '/v1/admin/writing/re-review';
  const reportPath = `/v1/admin/writing/assessment-v11/reports/${QA_LETTER}`;
  const data = (report.data.rereview = {});
  data.mayLower = (await admin.get('/v1/admin/tunables')).items.find((t) => t.key === 'writing.re_review_may_lower')?.effectiveValue;
  data.listing = await admin.get(base);
  data.before = await admin.get(reportPath);
  const row = data.listing.candidates.find((c) => c.submissionId === QA_LETTER);
  const ready = String(data.mayLower).toLowerCase() === 'false' && row?.reason === 'source_grounding' && !row.blocked && row.jobState === 'idle';
  check('A3a', `ready: ${ready} (may lower ${data.mayLower}, listed ${row?.reason ?? 'no'}, job ${row?.jobState ?? '-'})`, ready);
  if (!ready) return;
  const since = Date.now() - 5 * 60_000;
  data.queued = await admin.post(base, { submissionIds: [QA_LETTER], reason: 'Owner-approved re-review (A3, 1 Dec 2026): the address is in the corrected case notes.' });
  check('A3b', `letters queued: ${data.queued.queued}`, data.queued.queued === 1);
  if (data.queued.queued !== 1) return;
  const deadline = Date.now() + 60 * 60_000;
  while (Date.now() < deadline) {
    await sleep(60_000);
    const listing = await adminTry(base);
    data.job = (listing.candidates ?? []).find((c) => c.submissionId === QA_LETTER) ?? data.job;
    data.outcome = (listing.recent ?? []).find((r) => r.submissionId === QA_LETTER && Date.parse(r.at) >= since) ?? null;
    if (data.outcome || data.job?.jobState === 'failed') break;
  }
  data.after = await admin.get(reportPath);
  data.listingAfter = await adminTry(base);
  const o = data.outcome;
  check('A3c', `outcome ${o?.action ?? data.job?.jobState ?? 'none'}: raw ${o?.rawBefore} -> ${o?.rawAfter}, /500 ${o?.scaledBefore} -> ${o?.scaledAfter}`, o?.action === 'writing.rereview.applied');
  const claims = (r) => (r.errors ?? []).filter((e) => /address/i.test(e.whyItMatters ?? '') && /\b(?:no|not|invent\w*|unverified)\b/i.test(e.whyItMatters ?? '')).length;
  check('A3d', `address-absence corrections: ${claims(data.before)} before, ${claims(data.after)} after`, claims(data.before) > 0 && claims(data.after) === 0);
}

// ───────────── owner approval 1 Dec 2026: case-note corrections from the temporary secret QA_NOTE_EDITS ─────────────
// QA_NOTE_EDITS = base64(gzip({ tasks: [{ id, code, count, hash, keepNotes, ops }] })). "notes-preview" changes nothing. A task is
// saved only when its stored lines are exactly the ones the edit was reviewed on (count and hash) and the dry run of its Model
// Answer against the new notes shows no new finding. Nothing but codes and counts reaches the log.
const sha256 = (text) => createHash('sha256').update(text).digest('hex');
async function withRetry(run) {
  for (let attempt = 0; ; attempt += 1) {
    try { return await run(); } catch (error) {
      if (attempt >= 6 || !/\b429\b/.test(message(error))) throw error;
      await sleep(20_000);
    }
  }
}
function applyOps(lines, ops, keepNotes) {
  const out = [];
  const insertsAfter = (n) => ops.filter((o) => o.op === 'insert' && o.after === n).forEach((o) => out.push({ text: o.text, relevance: 'maybe', notes: null }));
  insertsAfter(0);
  for (const [i, l] of lines.entries()) {
    const n = i + 1;
    const replacement = ops.find((o) => o.op === 'replace' && o.line === n);
    out.push({ text: replacement ? replacement.text : l.text, relevance: l.relevance, notes: keepNotes[n] ?? null });
    insertsAfter(n);
  }
  return out;
}
async function notesFix(apply) {
  if (!process.env.QA_NOTE_EDITS) throw new Error('QA_NOTE_EDITS is not available to this job');
  const { tasks } = JSON.parse(gunzipSync(Buffer.from(process.env.QA_NOTE_EDITS, 'base64')).toString('utf8'));
  const results = (report.data.notes = { apply, results: [] }).results;
  const asRows = (lines) => lines.map((l, i) => ({ ordinal: i + 1, sentenceText: l.text, relevance: l.relevance, notes: l.notes ?? null }));
  for (const task of tasks) {
    const row = { code: task.code, status: 'error' };
    results.push(row);
    try {
      const base = `/v1/admin/writing/tasks/${task.id}`;
      const current = (await withRetry(() => admin.get(`/v1/admin/writing/scenarios/${task.id}`))).caseNotesStructured ?? [];
      if (current.length !== task.count || sha256(current.map((l) => l.text).join('\n')) !== task.hash) { row.status = 'skipped_notes_changed'; continue; }
      const proposed = applyOps(current, task.ops, task.keepNotes);
      row.lines = [current.length, proposed.length];

      const answer = await adminTry(`${base}/model-answer`);
      row.answerVisibleBefore = answer?.isCandidateVisible ?? null;
      if (answer?.modelAnswerText) {
        const gate = (lines) => withRetry(() => admin.post(`${base}/model-answer/validate`, { letterText: answer.modelAnswerText, includeSemantic: false, caseNotes: asRows(lines) }));
        const before = await gate(current.map((l) => ({ text: l.text, relevance: l.relevance, notes: task.keepNotes[l.index] ?? null })));
        const after = await gate(proposed);
        const known = new Set((before.deterministicFindings ?? []).map((f) => `${f.ruleId}|${f.quote}`));
        const fresh = (after.deterministicFindings ?? []).filter((f) => !known.has(`${f.ruleId}|${f.quote}`));
        row.newFindings = fresh.map((f) => f.ruleId);
        if (fresh.length) { row.status = 'held_model_answer_finding'; continue; }
      }
      if (!apply) { row.status = 'ready'; continue; }

      await withRetry(() => admin.put(`${base}/case-notes`, { sentences: proposed.map((l, i) => ({ ordinal: i + 1, text: l.text, relevance: l.relevance, notes: l.notes })) }));
      const saved = (await withRetry(() => admin.get(`/v1/admin/writing/scenarios/${task.id}`))).caseNotesStructured ?? [];
      const same = saved.length === proposed.length && saved.every((l, i) => l.text === proposed[i].text && l.relevance === proposed[i].relevance);
      const answerAfter = await adminTry(`${base}/model-answer`);
      row.answerVisibleAfter = answerAfter?.isCandidateVisible ?? null;
      row.status = !same ? 'saved_but_differs' : row.answerVisibleBefore !== row.answerVisibleAfter ? 'saved_answer_visibility_changed' : 'saved';
    } catch (error) {
      row.status = `error: ${message(error)}`;
    } finally {
      check(`notes:${task.code}`, row.status.startsWith('error') ? 'error' : row.status, /^(ready|saved)$/.test(row.status) ? 'PASS' : 'INFO');
    }
    await sleep(1500);
  }
  const count = (status) => results.filter((r) => r.status === status).length;
  check('notes', `${apply ? 'saved' : 'ready'} ${count(apply ? 'saved' : 'ready')} of ${tasks.length}; notes changed ${count('skipped_notes_changed')}; held by the Model Answer check ${count('held_model_answer_finding')}; errors ${results.filter((r) => r.status.startsWith('error')).length}`, 'INFO');
}

// ───────────── owner approval 1 Dec 2026 ("Yes, queue them"): queue the re-review of named letters ─────────────
// QA_REREVIEW_IDS = comma list of submission ids. Queues only; the worker runs them one at a time (a re-review takes minutes),
// and the outcomes are read back later. It refuses unless the admin "re-review may lower" setting is off, skips a letter that
// already has a re-review outcome from the last 12 hours, and a blocked letter (not graded, no stored grade, a tutor review) is
// refused by the service itself. Ids only in the log; no letter text.
async function reReviewNamed() {
  const ids = [...new Set((process.env.QA_REREVIEW_IDS || '').split(',').map((s) => s.trim()).filter(Boolean))];
  const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
  const data = (report.data.rereviewNamed = { requested: ids.length });
  check('R0', `letters named: ${ids.length}`, ids.length > 0 && ids.length <= 60 && ids.every((i) => uuid.test(i)));
  if (!ids.length || ids.length > 60 || !ids.every((i) => uuid.test(i))) return;
  const base = '/v1/admin/writing/re-review';
  data.mayLower = (await admin.get('/v1/admin/tunables')).items.find((t) => t.key === 'writing.re_review_may_lower')?.effectiveValue;
  check('R1', `re-review may lower: ${data.mayLower}`, String(data.mayLower).toLowerCase() === 'false');
  if (String(data.mayLower).toLowerCase() !== 'false') return;
  const listing = await admin.get(base);
  const recent = new Set((listing.recent ?? [])
    .filter((r) => (r.action === 'writing.rereview.applied' || r.action === 'writing.rereview.kept_existing') && Date.now() - Date.parse(r.at) < 12 * 3_600_000)
    .map((r) => r.submissionId));
  const todo = ids.filter((id) => !recent.has(id));
  data.skippedAlreadyDone = ids.length - todo.length;
  const queued = await admin.post(base, { submissionIds: todo, reason: 'Owner-approved re-review (1 Dec 2026): a correction calls a fact missing from the case notes or the task, and the facts are now in the corrected notes or the task sheet writer line.' });
  data.queued = queued.queued;
  check('R2', `queued ${queued.queued} of ${todo.length} (already done: ${data.skippedAlreadyDone})`, 'INFO');
}

async function main() {
  report.data.health = await fetch(`${API_URL}/health/ready`).then(async (r) => ({ status: r.status, body: await r.json() }));
  if (PHASES.has('inspect')) await section('inspect', inspect);
  if (PHASES.has('followup')) await section('followup', followup);
  if (PHASES.has('repair')) await section('repair', repairOnly);
  if (PHASES.has('fixes')) await section('fixes', fixes);
  if (PHASES.has('rereview')) await section('rereview', reReviewQaLetter);
  if (PHASES.has('rereview-named')) await section('rereview-named', reReviewNamed);
  if (PHASES.has('notes-preview') || PHASES.has('notes-apply')) await section('notes-fix', () => notesFix(PHASES.has('notes-apply')));
  if (PHASES.has('adam-preview') || PHASES.has('adam-apply')) await section('adam-notes', () => adamNotes(PHASES.has('adam-apply')));
  // The letter is marked only after the notes are saved.
  if (PHASES.has('adam-mark')) {
    if (report.checks.some((c) => c.status !== 'PASS' && c.status !== 'INFO')) check('adam-mark', 'not marked: an earlier check failed', 'BLOCKED');
    else await section('adam-mark', writing);
  }
  const journey = (async () => {
    if (PHASES.has('plan')) await section('plan', studyPlan);
    if (PHASES.has('blank')) await section('blank', blankPapers);
    if (PHASES.has('checkout')) await section('checkout', checkout);
  })();
  await Promise.all([journey, PHASES.has('writing') ? section('writing', writing) : Promise.resolve()]);
}

function save() {
  report.finishedAt = now();
  const key = randomBytes(32);
  const iv = randomBytes(12);
  const cipher = createCipheriv('aes-256-gcm', key, iv);
  const data = Buffer.concat([cipher.update(JSON.stringify(report), 'utf8'), cipher.final()]);
  const publicKey = Buffer.from(process.env.QA_EVIDENCE_PUBLIC_KEY, 'base64').toString('utf8');
  const wrapped = publicEncrypt({ key: publicKey, padding: constants.RSA_PKCS1_OAEP_PADDING, oaepHash: 'sha256' }, key);
  writeFileSync('report-30nov-evidence.enc.json', JSON.stringify({ key: wrapped.toString('base64'), iv: iv.toString('base64'), tag: cipher.getAuthTag().toString('base64'), data: data.toString('base64') }));
}

try {
  await main();
} finally {
  for (const learner of learners) {
    try {
      await api.deleteLearner(admin, learner.userId, RUN_KEY);
      report.cleanup.push({ key: learner.key, userId: learner.userId, removed: true });
    } catch (error) {
      report.cleanup.push({ key: learner.key, userId: learner.userId, removed: false, error: message(error) });
      console.log(`FAIL  cleanup ${learner.key}`);
    }
  }
  console.log(`removed ${report.cleanup.filter((c) => c.removed).length}/${learners.length} disposable accounts`);
  save();
}
