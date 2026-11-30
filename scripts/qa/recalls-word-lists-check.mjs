#!/usr/bin/env node
// Owner brief 30 Nov 2026, "Listening Recalls Implementation Updates" (docs/LISTENING-RECALLS-WORD-LISTS-2026-12-01.md),
// run on demand from Actions with the stored test accounts (never on a trigger).
//   MODE=check            read-only: on one paid and one free test learner, every recall set x category / word list.
//                         Each number beside a filter must equal the list it opens, each word once, ×N = sum of sets.
//   MODE=preview | apply  admin sign-in: the duplicate audit with every recommended same-word pair. Apply commits it
//                         only when the number of pairs equals EXPECTED_PAIRS. Vocabulary words are printed, no e-mail.
//   MODE=increment-preview | increment-apply | increment-publish  admin sign-in: the owner's 1 Oct to 30 Nov 2026
//                         recall occurrences (scripts/qa/data). Apply adds them once (EXPECTED_PAIRS = new words),
//                         records the new words' audio and publishes them; publish finishes any left in draft.
//   node scripts/qa/recalls-word-lists-check.mjs
import { readFileSync, writeFileSync } from 'node:fs';
import { ACCOUNTS, configured, signIn, sleep } from './test-login.mjs';

const MODE = process.env.MODE || 'check';
const INCREMENT_FILE = 'scripts/qa/data/recall-increment-2026-10-01_2026-11-30.json';
const PAGE = 500;
const report = { startedAt: new Date().toISOString(), mode: MODE, checks: [], counts: {}, audit: null };

function check(who, name, pass, detail = '') {
  report.checks.push({ who, name, pass: Boolean(pass), detail });
  if (!pass) console.log(`FAIL  [${who}] ${name}${detail ? ` - ${detail}` : ''}`);
}

async function must(call, method, path, body) {
  const result = await call(method, path, body);
  if (!result.ok) throw new Error(`${method} ${path} -> HTTP ${result.status} ${result.json?.code ?? ''} ${result.json?.message ?? ''}`.trim());
  return result.json;
}

const wordKey = (term) => term.toLowerCase().replace(/[^a-z0-9]/g, '');
const countOf = (rows, name) => rows.find((r) => r.category === name)?.termCount ?? 0;

/** One filtered list, every page, with the counts that came with page 1. */
async function list(call, { set = '', category, wordList, free }) {
  const items = [];
  let total = 0;
  let facets = null;
  for (let page = 1; page === 1 || items.length < total; page += 1) {
    const q = new URLSearchParams({ examTypeCode: 'oet', page: String(page), pageSize: String(PAGE), includeFacets: 'true' });
    if (set) q.set('recallSet', set);
    if (category) q.set('category', category);
    if (wordList) q.set('wordList', wordList);
    if (free) q.set('freePreviewOnly', 'true');
    const body = await must(call, 'GET', `/v1/vocabulary/terms?${q}`);
    total = body.total;
    facets ??= body.facets;
    const rows = body.terms ?? body.items ?? [];
    items.push(...rows);
    if (!rows.length) break;
    await sleep(250);
  }
  return { items, total, facets };
}

async function learnerChecks(who, call) {
  const registry = await must(call, 'GET', '/v1/vocabulary/recall-sets?examTypeCode=oet');
  const sets = ['', ...registry.sets.map((s) => s.code)];
  const everything = await list(call, {});
  const categories = everything.facets.categories.map((c) => c.category);
  const wordLists = everything.facets.wordLists.map((c) => c.category);
  check(who, 'both new word lists are offered', wordLists.join() === 'compound-words,hyphenated-words', wordLists.join());
  const bySet = {};
  const acrossSets = {};

  for (const set of sets) {
    const label = set || 'all';
    const whole = set ? await list(call, { set }) : everything;
    bySet[label] = { words: whole.total, categories: {}, wordLists: {} };
    check(who, `${label}: "All categories" equals the list`, whole.facets.allCategories === whole.total && whole.items.length === whole.total,
      `${whole.facets.allCategories} / ${whole.items.length} / ${whole.total}`);
    check(who, `${label}: each word appears once`, new Set(whole.items.map((t) => wordKey(t.term))).size === whole.items.length);
    check(who, `${label}: set chip equals the list`, !set || registry.sets.find((s) => s.code === set).termCount === whole.total,
      set ? `${registry.sets.find((s) => s.code === set).termCount} / ${whole.total}` : '');
    const wrongSum = whole.items.filter((t) => t.recallSetOccurrences
      && Object.values(t.recallSetOccurrences).reduce((a, b) => a + b, 0) !== t.examFrequencyCount);
    check(who, `${label}: ×N equals the sum of the set occurrences`, !wrongSum.length, wrongSum.slice(0, 5).map((t) => t.term).join(', '));
    const outside = set ? whole.items.filter((t) => !(t.recallSetCodes ?? []).includes(set)) : [];
    check(who, `${label}: only words of this set`, !outside.length, String(outside.length));

    for (const [kind, names] of [['category', categories], ['wordList', wordLists]]) {
      for (const name of names) {
        const shown = countOf(kind === 'category' ? whole.facets.categories : whole.facets.wordLists, name);
        const view = await list(call, kind === 'category' ? { set, category: name } : { set, wordList: name });
        const unique = new Set(view.items.map((t) => t.id)).size;
        check(who, `${label} / ${name}: number equals the list`, shown === view.total && unique === view.total,
          `shown ${shown}, list ${view.total}, unique ${unique}`);
        if (set) check(who, `${label} / ${name}: set chip equals the list`, (view.facets.sets[set] ?? 0) === view.total,
          `${view.facets.sets[set] ?? 0} / ${view.total}`);
        else acrossSets[name] = view.total;
        if (set) check(who, `${label} / ${name}: "All" chip equals the all-sets list`, view.facets.allSets === acrossSets[name],
          `${view.facets.allSets} / ${acrossSets[name]}`);
        bySet[label][kind === 'category' ? 'categories' : 'wordLists'][name] = view.total;
        if (kind === 'wordList') {
          const wrong = view.items.filter((t) => (name === 'hyphenated-words'
            ? !t.term.includes('-')
            : /[\s-]/.test(t.term.trim())) || !(t.wordLists ?? []).includes(name));
          check(who, `${label} / ${name}: only words that belong`, !wrong.length, wrong.slice(0, 5).map((t) => t.term).join(', '));
          const expected = whole.items.filter((t) => (name === 'hyphenated-words'
            ? t.term.includes('-')
            : (t.wordLists ?? []).includes(name))).length;
          check(who, `${label} / ${name}: no eligible word is missing`, expected === view.total, `${expected} / ${view.total}`);
        }
      }
    }
  }

  const preview = await list(call, { free: true });
  check(who, 'free preview number equals the list', everything.facets.freePreview === preview.total,
    `${everything.facets.freePreview} / ${preview.total}`);
  bySet.freePreview = preview.total;
  bySet.lockedWords = everything.items.filter((t) => t.isLocked).length;
  report.counts[who] = bySet;
  console.log(`\n[${who}] counts`, JSON.stringify(bySet, null, 1));
  console.log(`[${who}] 2026 symptom list: ${bySet['2026']?.categories?.symptom}`);
}

async function audit() {
  const admin = await signIn('ADMIN');
  const run = (apply, mergePairs) =>
    must(admin, 'POST', `/v1/admin/recalls/canonical-audit/${apply ? 'apply' : 'preview'}`, { mergePairs });
  const found = await run(false, []);
  const line = (c) => {
    const categories = c.keepCategory === c.otherCategory ? c.keepCategory : c.keepCategory + ' / ' + c.otherCategory;
    const shared = c.sharedSets.join(', ') || 'no shared set';
    return `${c.keepTerm} ×${c.keepFrequency} <- ${c.otherTerm} ×${c.otherFrequency} [${categories}] ${shared}`;
  };
  const recommended = found.candidates.filter((c) => c.recommended);
  console.log(`recommended pairs: ${recommended.length}`);
  recommended.forEach((c) => console.log(`  ${line(c)}`));
  console.log(`other pairs, not merged: ${found.candidates.length - recommended.length}`);
  found.candidates.filter((c) => !c.recommended).forEach((c) => console.log(`  ${line(c)}`));

  const pairs = recommended.map((c) => ({ firstId: c.keepId, secondId: c.otherId }));
  const preview = await run(false, pairs);
  report.audit = { candidates: found.candidates, preview };
  const show = (title, r) => {
    console.log(`\n${title}`, JSON.stringify(r.summary));
    console.table(r.sets);
    console.log('verification', JSON.stringify({ ...r.verification, approvedForms: undefined }));
  };
  show('preview', preview);
  check('admin', 'preview verification passes', preview.verification.passed, preview.verification.failures.join('; '));
  if (MODE !== 'apply') return;

  const expected = Number(process.env.EXPECTED_PAIRS);
  if (pairs.length !== expected) throw new Error(`apply refused: ${pairs.length} recommended pairs, EXPECTED_PAIRS=${process.env.EXPECTED_PAIRS}`);
  if (!preview.verification.passed) throw new Error('apply refused: the preview did not pass its verification');
  const applied = await run(true, pairs);
  show('applied', applied);
  check('admin', 'apply verification passes', applied.verification.passed, applied.verification.failures.join('; '));
  const again = await run(false, []);
  show('second run (must change nothing)', again);
  check('admin', 'a second run finds nothing left to merge',
    again.summary.rowsMergedAway === 0 && again.verification.recommendedVariantsRemaining === 0,
    `${again.summary.rowsMergedAway} / ${again.verification.recommendedVariantsRemaining}`);
  report.audit.applied = applied;
  report.audit.secondRun = again;
}

/** Record audio for the drafts, wait for it, publish those that have it. */
async function publish(admin, ids) {
  if (!ids.length) return;
  const queued = await must(admin, 'POST', '/v1/admin/vocabulary/items/audio/generate', { itemIds: ids, forceRegenerate: false });
  console.log(`audio: queued ${queued.enqueued}, already recorded ${queued.skipped}`);
  let waiting = [...ids];
  let published = 0;
  // Each round publishes what is recorded so far: the admin token is short-lived, so nothing waits for the last word.
  for (let round = 0; round < 24 && waiting.length; round += 1) {
    await sleep(15_000);
    const still = [];
    const recorded = [];
    for (const id of waiting) {
      const item = await must(admin, 'GET', `/v1/admin/vocabulary/items/${id}`);
      if (item.audioMediaAssetId) recorded.push(id);
      else still.push(id);
      await sleep(150);
    }
    if (recorded.length) {
      const activated = await must(admin, 'POST', '/v1/admin/vocabulary/items/bulk-activate', { itemIds: recorded });
      published += activated.activated + activated.skipped;
      check('admin', `publish round ${round + 1}`, !activated.failed, (activated.errors ?? []).join('; '));
    }
    waiting = still;
    console.log(`audio: ${published}/${ids.length} recorded and published`);
  }
  check('admin', 'every new word has audio and is published', !waiting.length, `${waiting.length} still without audio`);
  report.increment.published = published;
  report.increment.withoutAudio = waiting;
}

async function increment() {
  const admin = await signIn('ADMIN');
  const data = JSON.parse(readFileSync(INCREMENT_FILE, 'utf8'));
  report.increment = {};

  if (MODE === 'increment-publish') {
    const wanted = new Set(data.rows.filter((r) => r.category).map((r) => wordKey(r.word)));
    const list = await must(admin, 'GET', `/v1/admin/vocabulary/items?status=draft&recallSet=${data.recallSet}&page=1&pageSize=500`);
    return publish(admin, list.items.filter((t) => wanted.has(wordKey(t.term))).map((t) => t.id));
  }

  const run = (apply) =>
    must(admin, 'POST', `/v1/admin/recalls/increment/${apply ? 'apply' : 'preview'}`, { recallSet: data.recallSet, rows: data.rows });
  const show = (title, r) => {
    console.log(`\n${title}`, JSON.stringify({ ...r, lines: undefined }));
    for (const l of r.lines) {
      const how = l.outcome === 'increase'
        ? `-> ${l.term} (${l.matchedBy}) set ${l.setBefore} -> ${l.setAfter}, total ${l.totalBefore} -> ${l.totalAfter}`
        : `${l.outcome} [${l.category ?? ''}] ${l.problem ?? ''} ${l.options.map((o) => o.term).join(' | ')}`;
      console.log(`  ${l.word} +${l.count} ${how}`);
    }
  };
  const preview = await run(false);
  show('preview', preview);
  report.increment.preview = preview;
  const occurrences = data.rows.reduce((sum, r) => sum + r.count, 0);
  check('admin', 'preview is clean', !preview.problems.length && !preview.undecided, preview.problems.join(' '));
  check('admin', 'preview covers every row and occurrence', preview.rows === data.rows.length
    && preview.existingOccurrences + preview.newOccurrences === occurrences
    && preview.setOccurrencesAfter - preview.setOccurrencesBefore === occurrences,
    `${preview.rows} rows, ${preview.existingOccurrences} + ${preview.newOccurrences}`);
  if (MODE !== 'increment-apply') return;

  if (preview.newWords !== Number(process.env.EXPECTED_PAIRS)) {
    throw new Error(`apply refused: ${preview.newWords} new words, EXPECTED_PAIRS=${process.env.EXPECTED_PAIRS}`);
  }
  const applied = await run(true);
  show('applied', applied);
  report.increment.applied = applied;
  check('admin', 'the set gained exactly the file\'s occurrences',
    applied.setOccurrencesAfter - applied.setOccurrencesBefore === occurrences,
    `${applied.setOccurrencesBefore} -> ${applied.setOccurrencesAfter}`);
  const again = await admin('POST', '/v1/admin/recalls/increment/apply', { recallSet: data.recallSet, rows: data.rows });
  check('admin', 'the same file cannot be counted twice', again.status === 409, `HTTP ${again.status} ${again.json?.code ?? ''}`);
  return publish(admin, applied.lines.filter((l) => l.outcome === 'new').map((l) => l.termId));
}

async function main() {
  if (MODE.startsWith('increment-')) return increment();
  if (MODE !== 'check') return audit();
  let paid = null;
  let free = null;
  for (const name of Object.keys(ACCOUNTS).filter((n) => n !== 'ADMIN' && configured(n))) {
    try {
      const call = await signIn(name);
      const overview = await must(call, 'GET', '/v1/recalls/progress');
      if (overview.fullAccess) paid ??= { name, call };
      else free ??= { name, call };
    } catch (error) {
      console.log(`account ${name}: ${error.message}`);
    }
  }
  for (const [kind, account] of [['paid', paid], ['free', free]]) {
    if (!account) {
      check(kind, `a ${kind} test account is available`, false);
      continue;
    }
    await learnerChecks(`${kind}:${account.name}`, account.call);
  }
}

try {
  await main();
} catch (error) {
  check('run', 'script completed', false, error.message);
} finally {
  report.finishedAt = new Date().toISOString();
  writeFileSync('recalls-word-lists-results.json', JSON.stringify(report, null, 2));
  const failed = report.checks.filter((x) => !x.pass).length;
  console.log(`\n${report.checks.length - failed} passed, ${failed} failed`);
  process.exitCode = failed ? 1 : 0;
}
