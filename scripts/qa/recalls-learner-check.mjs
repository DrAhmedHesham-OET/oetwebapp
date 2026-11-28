#!/usr/bin/env node
// Owner-ordered production check of Listening Recalls "Resume Learning" (28 Nov 2026), run on demand from Actions with the
// stored test accounts (never on a trigger). It runs the candidate-account checks of the owner report, part 3, through the
// public API on one paid and one free test learner. It writes only those two accounts' recall progress (and one
// favourite, restored) and clears that progress when it ends. With APPLY_SET_ORDER=yes it first puts the recall sets in
// the owner's order (2026, 2023-2025, Old) through the audited admin endpoint. No word text or e-mail is printed.
//   node scripts/qa/recalls-learner-check.mjs
import { writeFileSync } from 'node:fs';
import { ACCOUNTS, configured, signIn, sleep } from './test-login.mjs';

const ORDER = ['2026', '2023-2025', 'old'];
const report = { startedAt: new Date().toISOString(), setOrder: null, accounts: [], checks: [] };

function check(account, ref, name, pass, detail = '') {
  report.checks.push({ account, ref, name, pass: Boolean(pass), detail });
  console.log(`${pass ? 'PASS' : 'FAIL'}  [${account}] ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}

async function must(call, method, path, body) {
  const result = await call(method, path, body);
  if (!result.ok) throw new Error(`${method} ${path} -> HTTP ${result.status} ${result.json?.code ?? ''}`);
  return result.json;
}

async function applySetOrder() {
  const admin = await signIn('ADMIN');
  const list = async () => {
    const rows = await must(admin, 'GET', '/v1/admin/recall-set-tags');
    return (Array.isArray(rows) ? rows : (rows.items ?? rows.tags ?? []))
      .map((r) => ({ code: r.code, sortOrder: r.sortOrder, isActive: r.isActive }));
  };
  const before = await list();
  for (const [index, code] of ORDER.entries()) {
    await must(admin, 'PUT', `/v1/admin/recall-set-tags/${encodeURIComponent(code)}`, { sortOrder: 100 + index });
  }
  report.setOrder = { before, after: await list() };
  console.log('set order before', JSON.stringify(report.setOrder.before));
  console.log('set order after ', JSON.stringify(report.setOrder.after));
}

const progressOf = async (call) => must(call, 'GET', '/v1/recalls/progress');
const setOf = (overview, code) => overview.sets.find((s) => s.setCode === code);
const brief = (s) => s && `${s.studied}/${s.total} ${s.state} last=${s.lastStudied?.termId ?? '-'} next=${s.next?.termId ?? '-'}`;

async function terms(call, query) {
  const page = await must(call, 'GET', `/v1/vocabulary/terms?examTypeCode=oet&${query}`);
  return { total: page.total, items: page.terms ?? page.items ?? [] };
}

// A study "device" as the progress API sees it: its own id and save counter, sent over whichever session is current.
function device(session, label) {
  const deviceId = `qa-${label}-${Date.now().toString(36)}`;
  let seq = 0;
  return (termId, setCode, kind, ageMs = 0) =>
    must(session(), 'POST', '/v1/recalls/progress/events', { termId, setCode, kind, ageMs, deviceId, seq: ++seq });
}

async function resetAll(call, codes) {
  for (const code of codes) await must(call, 'POST', `/v1/recalls/progress/${code}/reset`);
}

async function paidChecks(name, call) {
  const c = (ref, label, pass, detail) => check(`paid:${name}`, ref, label, pass, detail);
  const first = await progressOf(call);
  const codes = first.sets.map((s) => s.setCode);
  c('1', 'progress is available with full access', first.enabled && first.fullAccess);
  c('order', 'sets are listed 2026, 2023-2025, Old', codes.join() === ORDER.join(), codes.join(', '));

  await resetAll(call, ORDER);
  const resetAt = Date.now();
  const w26 = (await terms(call, 'recallSet=2026&page=1&pageSize=50')).items.map((t) => t.id);
  const w25 = (await terms(call, 'recallSet=2023-2025&page=1&pageSize=50')).items.map((t) => t.id);
  let session = call;
  const a = device(() => session, 'A');

  for (const id of w26.slice(0, 3)) await a(id, '2026', 'audio');
  for (const id of [w25[4], w25[5]]) await a(id, '2023-2025', 'marked');
  let o = await progressOf(call);
  c('2', '2026 keeps its own count and place', setOf(o, '2026').studied === 3 && setOf(o, '2026').lastStudied?.termId === w26[2], brief(setOf(o, '2026')));
  c('2', '2023-2025 keeps its own count and place', setOf(o, '2023-2025').studied === 2 && setOf(o, '2023-2025').lastStudied?.termId === w25[5], brief(setOf(o, '2023-2025')));
  c('2', 'Old is untouched', setOf(o, 'old').studied === 0, brief(setOf(o, 'old')));

  await a(w26[2], '2026', 'audio');
  await a(w26[2], '2026', 'audio');
  o = await progressOf(call);
  c('4', 'replaying a word does not change the count', setOf(o, '2026').studied === 3, brief(setOf(o, '2026')));
  for (const page of [1, 2, 3]) await terms(call, `recallSet=2026&page=${page}&pageSize=10`);
  const browsed = await progressOf(call);
  c('4', 'browsing pages does not change counts or places', JSON.stringify(browsed.sets.map(brief)) === JSON.stringify(o.sets.map(brief)));

  await a(w26[9], '2026', 'marked');
  let r = await must(call, 'GET', '/v1/recalls/progress/2026/resume?pageSize=10');
  c('3', 'resume opens the next word on the following page', r.target?.termId === w26[10] && r.page === 2, `target=${r.target?.termId} page=${r.page}`);

  const beforeTest = setOf(await progressOf(call), '2026');
  await a(w26[30], '2026', 'spelling_test');
  let s = setOf(await progressOf(call), '2026');
  c('D2', 'mini spelling test word counts as studied', s.studied === beforeTest.studied + 1, brief(s));
  c('D2', 'mini spelling test does not move the saved place', s.lastStudied?.termId === w26[9] && s.next?.termId === w26[10], brief(s));
  const beforeAll = await progressOf(call);
  // A word not studied yet in either set, so the total must grow by exactly one.
  await a(w25.slice(10).find((id) => !w26.slice(0, 31).includes(id)), null, 'spelling_test');
  o = await progressOf(call);
  const places = (x) => x.sets.map((set) => `${set.setCode}:${set.lastStudied?.termId ?? '-'}:${set.lastStudiedAt ?? '-'}`).join();
  const total = (x) => x.sets.reduce((sum, set) => sum + set.studied, 0);
  c('D2', 'spelling test from "All" moves no set\'s place', places(o) === places(beforeAll) && total(o) === total(beforeAll) + 1);

  const base = setOf(o, '2026').studied;
  await a(w26[20], '2026', 'bookmark');
  s = setOf(await progressOf(call), '2026');
  c('7', '"Stop here" moves the place', s.lastStudied?.termId === w26[20] && s.bookmarkTermId === w26[20] && s.studied === base + 1, brief(s));
  await a(w26[20], '2026', 'bookmark_undo');
  s = setOf(await progressOf(call), '2026');
  c('7', 'Undo returns the previous place and count', s.lastStudied?.termId === w26[9] && !s.bookmarkTermId && s.studied === base, brief(s));

  session = await signIn(name);
  const earlier = await call('GET', '/v1/recalls/progress');
  console.log(`earlier session after the second sign-in: HTTP ${earlier.status}`);
  report.earlierSessionStatus = earlier.status;
  s = setOf(await progressOf(session), '2026');
  r = await must(session, 'GET', '/v1/recalls/progress/2026/resume?pageSize=10');
  c('3', 'a second sign-in sees the same place and resumes there', s.lastStudied?.termId === w26[9] && r.target?.termId === w26[10] && r.page === 2, brief(s));

  // Offline queue: an action from 15 s ago on another device arrives after a newer one.
  await sleep(Math.max(0, 40_000 - (Date.now() - resetAt)));
  await a(w26[9], '2026', 'marked');
  const b = device(() => session, 'B');
  const count = setOf(await progressOf(session), '2026').studied;
  await b(w26[15], '2026', 'audio', 15_000);
  s = setOf(await progressOf(session), '2026');
  c('6', 'a late offline save counts the word once', s.studied === count + 1, brief(s));
  c('6', 'a late offline save does not move a newer place back', s.lastStudied?.termId === w26[9], brief(s));
  await b(w26[15], '2026', 'audio', 15_000);
  s = setOf(await progressOf(session), '2026');
  c('6', 'sending the same save again counts nothing more', s.studied === count + 1, brief(s));
  await b(w26[25], '2026', 'audio');
  s = setOf(await progressOf(session), '2026');
  c('3', 'a newer save from the second device becomes the saved place', s.lastStudied?.termId === w26[25] && s.next?.termId === w26[26], brief(s));

  const starred = async () => (await must(session, 'GET', '/v1/recalls/library?bucket=starred')).items.some((i) => i.termId === w26[1]);
  const wasStarred = await starred();
  await must(session, 'POST', '/v1/recalls/star', { kind: 'term', id: w26[1], starred: true });
  const other = brief(setOf(await progressOf(session), '2023-2025'));
  await must(session, 'POST', '/v1/recalls/progress/2026/reset');
  o = await progressOf(session);
  s = setOf(o, '2026');
  c('5', 'reset clears the selected set', s.studied === 0 && !s.lastStudied && s.state === 'start', brief(s));
  c('5', 'reset leaves the other set unchanged', brief(setOf(o, '2023-2025')) === other, other);
  c('8', 'favourites survive a reset', await starred());
  const late = await b(w26[3], '2026', 'audio', 60_000);
  c('6', 'a save queued before the reset is ignored', late.recorded === false && late.reason === 'before_reset', late.reason ?? '');
  if (!wasStarred) await must(session, 'POST', '/v1/recalls/star', { kind: 'term', id: w26[1], starred: false });

  const audio = await session('GET', `/v1/recalls/audio/${w26[0]}?speed=normal`);
  c('8', 'paid account can play pronunciation audio', audio.status === 200, `HTTP ${audio.status}`);
  await definitionChecks(c, session);
  await resetAll(session, ORDER);
}

// Owner refinement 29 Nov 2026: filler definitions are never sent to candidates.
const FILLER = /^(a general oet vocabulary item|a symptom or patient-reported|a medical condition or diagnosis relevant|a clinical test, procedure|a descriptive word or phrase|a food, drink, supplement|an occupation or professional role|a medicine or therapeutic agent|a body part or anatomical|a sport, exercise, or daily|a functional ability or sensory|an occupation or work-related term|means or is closely related to|\(pending)/i;

async function definitionChecks(c, call) {
  const words = new Map();
  for (const code of ORDER) {
    for (let page = 1; ; page++) {
      const { items } = await terms(call, `recallSet=${code}&page=${page}&pageSize=500`);
      for (const term of items) words.set(term.id, term.definition ?? '');
      if (items.length < 500) break;
    }
  }
  const all = [...words.values()];
  const filler = all.filter((d) => FILLER.test(d.trim())).length;
  const shown = all.filter((d) => d.trim()).length;
  c('def', 'no filler definition is sent to candidates', filler === 0, `${all.length} words, ${shown} with a definition, ${filler} filler`);
  const quiz = await must(call, 'GET', '/v1/vocabulary/quiz?count=10&format=definition_match');
  const questions = quiz.questions ?? [];
  c('def', 'the definition quiz offers no filler answer', questions.every((q) => !(q.options ?? []).some((o) => FILLER.test(o))), `${questions.length} questions`);
}

async function freeChecks(name, call) {
  const c = (ref, label, pass, detail) => check(`free:${name}`, ref, label, pass, detail);
  let o = await progressOf(call);
  c('8', 'progress is available without full access', o.enabled && !o.fullAccess);
  await resetAll(call, o.sets.map((s) => s.setCode));
  o = await progressOf(call);
  for (const set of o.sets) {
    const preview = await terms(call, `recallSet=${set.setCode}&freePreviewOnly=true&page=1&pageSize=500`);
    c('8', `${set.setCode}: only free preview words are counted`, set.total === preview.total, `${set.total} of ${preview.total} preview words`);
  }
  const target = o.sets.find((s) => s.total > 0);
  if (!target) return c('8', 'a set with free preview words exists', false);
  const code = target.setCode;
  const preview = (await terms(call, `recallSet=${code}&freePreviewOnly=true&page=1&pageSize=500`)).items.map((t) => t.id);
  const page = (await terms(call, `recallSet=${code}&page=1&pageSize=500`)).items;
  const locked = page.find((t) => t.isLocked);
  c('8', 'locked words are hidden (no spelling, no definition)', locked && !locked.definition && !/[a-z]/i.test(locked.term));
  const a = device(() => call, 'F');
  const refused = await a(locked.id, code, 'audio');
  c('8', 'a locked word cannot be recorded', refused.recorded === false && refused.reason === 'locked', refused.reason ?? '');
  const blocked = await call('GET', `/v1/recalls/audio/${locked.id}?speed=normal`);
  c('8', 'a locked word\'s audio is refused', blocked.status === 402, `HTTP ${blocked.status}`);
  await a(preview[0], code, 'marked');
  const s = setOf(await progressOf(call), code);
  c('8', 'a free preview word is recorded', s.studied === 1 && s.lastStudied?.termId === preview[0], brief(s));
  const r = await must(call, 'GET', `/v1/recalls/progress/${code}/resume?pageSize=10`);
  c('8', 'resume only offers an accessible word', preview.includes(r.target?.termId), `target=${r.target?.termId}`);
  await resetAll(call, o.sets.map((x) => x.setCode));
}

async function main() {
  if (process.env.APPLY_SET_ORDER === 'yes') await applySetOrder();

  let paid = null;
  let free = null;
  for (const name of Object.keys(ACCOUNTS).filter((n) => n !== 'ADMIN' && configured(n))) {
    try {
      const call = await signIn(name);
      const overview = await progressOf(call);
      const entitlement = (await call('GET', '/v1/me/entitlement-snapshot')).json;
      const account = {
        name,
        fullAccess: overview.fullAccess,
        tier: entitlement?.tier ?? null,
        planCode: entitlement?.planCode ?? null,
      };
      report.accounts.push(account);
      console.log('account', JSON.stringify(account));
      if (overview.fullAccess) paid ??= { name, call };
      else free ??= { name, call };
    } catch (error) {
      report.accounts.push({ name, error: error.message });
      console.log(`account ${name}: ${error.message}`);
    }
  }

  for (const [kind, account, run] of [['paid', paid, paidChecks], ['free', free, freeChecks]]) {
    if (!account) {
      check(kind, 'account', `a ${kind} test account is available`, false);
      continue;
    }
    try {
      await run(account.name, account.call);
    } catch (error) {
      check(`${kind}:${account.name}`, 'run', 'checks completed', false, error.message);
    }
  }
}

try {
  await main();
} catch (error) {
  check('run', 'run', 'script completed', false, error.message);
} finally {
  report.finishedAt = new Date().toISOString();
  writeFileSync('recalls-check-results.json', JSON.stringify(report, null, 2));
  const failed = report.checks.filter((x) => !x.pass).length;
  console.log(`\n${report.checks.length - failed} passed, ${failed} failed`);
  process.exitCode = failed ? 1 : 0;
}
