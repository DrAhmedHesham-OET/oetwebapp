#!/usr/bin/env node
// Owner-ordered production QA of the three 30 Nov 2026 reports (Writing marking, Study Plan and blank papers, checkout
// journey). Manual dispatch only. It works on disposable synthetic learners and purges them; the only existing account it
// reads is the QA letter's own stored test login, if it is one of them. It never re-reviews or changes a real candidate.
// No e-mail address, password or token is printed. The full evidence is encrypted for the person who dispatched the run
// (QA_EVIDENCE_PUBLIC_KEY); the log carries PASS/FAIL lines only.
//   QA_PHASES=inspect,writing,plan,blank,checkout node scripts/qa/report-30nov-check.mjs
import { createCipheriv, publicEncrypt, randomBytes, constants } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL, APP_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';
import { ACCOUNTS, configured, signIn } from './test-login.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const PHASES = new Set((process.env.QA_PHASES || 'inspect,writing,plan,blank,checkout').split(',').map((s) => s.trim()));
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
  return async function call(method, path, payload, extraHeaders) {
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
  };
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

  const plan = [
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
  cases.push({ key: 'weak', profession: 'nursing', scenarioId: weak.scenarioId, title: `weak control letter ${weak.id}`, text: weak.text, applied: ['many planted defects'], expect: 'control: must stay low' });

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

async function main() {
  report.data.health = await fetch(`${API_URL}/health/ready`).then(async (r) => ({ status: r.status, body: await r.json() }));
  if (PHASES.has('inspect')) await section('inspect', inspect);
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
