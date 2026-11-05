#!/usr/bin/env node
// Production verification of the OET Online Reading 1-6 corrections (Atlas 16-21; owner handover of 3 Nov 2026), run on demand from
// Actions with the admin and the learner QA accounts (never on a trigger, never in CI). It writes only the QA learner's own practice
// attempts. Checks, for every one of the 252 questions:
//   1. the live key equals the 3 Nov 2026 answer key, and every changed stem / option / accepted answer is live as specified;
//   2. a validated Source Evidence & Reasoning panel is served for it;
//   3. grading through the real candidate path: part practice attempts answered with the key (all correct), then three rounds of
//      known alternatives, known wrong answers and every distractor, each compared with the expected mark, the review status, the
//      correct answer shown, the totals and the panel;
//   4. the corrected question papers are the ones candidates get, the replaced ones are refused, and the downloads (collection and the
//      six answer keys) are the new files, with the old collection refused.
//   node scripts/reading/verify-online-1-6.mjs
// Env: OET_ADMIN_EMAIL/PASSWORD, OET_CI_LEARNER_EMAIL/PASSWORD, OET_API_BASE (default production), PDF_ASSETS (JSON {"paper:part": media}),
// OLD_MEDIA (comma-separated media ids that must no longer be served to candidates), KEY_MEDIA (comma-separated new download media ids),
// ROUNDS (default 4), PAPERS (optional subset).
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';

const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const here = (f) => new URL(`./${f}`, import.meta.url);
const KEYS = JSON.parse(readFileSync(here('online-1-6-answer-keys-2026-11-03.json'), 'utf8')).keys;
const FIX = JSON.parse(readFileSync(here('online-1-6-corrections-2026-11-03.json'), 'utf8')).items;
const EDITS = JSON.parse(readFileSync(here('online-1-6-pdf-edits-2026-11-03.json'), 'utf8')).parts;
const PAPER = { 1: 'f0fbc15366f545c9a98874941a081dec', 2: 'd9fc1487a7304334805651b26d87e271', 3: 'e085f7ab3f0d48ecbdcd53028018810c', 4: '5e4fc44714cc452e91c3f4428bc42194', 5: '0190f7b6a7264a4aacb97081970c76c3', 6: 'f9a5adf2ba08485aaa8844e3a7a72aa4' };
const only = (process.env.PAPERS || '').split(',').filter(Boolean);
const pdfAssets = JSON.parse(process.env.PDF_ASSETS || '{}');
const ROUNDS = Number(process.env.ROUNDS || 4);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
mkdirSync('verify-work', { recursive: true });

async function signIn(email, password) {
  const r = await fetch(`${API}/v1/auth/sign-in`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password, rememberMe: true }) });
  if (!r.ok) throw new Error(`sign-in HTTP ${r.status}`);
  return (await r.json()).accessToken;
}
const client = (email, password) => {
  let token = '';
  const call = async (method, path, body, raw = false, attempt = 0) => {
    if (!token) token = await signIn(email, password);
    const r = await fetch(`${API}${path}`, { method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` }, body: body === undefined ? undefined : JSON.stringify(body) });
    if (r.status === 401 && attempt < 1) { token = ''; return call(method, path, body, raw, attempt + 1); }
    if (r.status === 429 && attempt < 10) { await sleep(15000); return call(method, path, body, raw, attempt + 1); }
    if (raw) return r;
    const text = await r.text();
    let json = null; try { json = text ? JSON.parse(text) : null; } catch { /* not json */ }
    return { ok: r.ok, status: r.status, json, text };
  };
  return call;
};
const admin = client(process.env.OET_ADMIN_EMAIL, process.env.OET_ADMIN_PASSWORD);
const learner = client(process.env.OET_CI_LEARNER_EMAIL, process.env.OET_CI_LEARNER_PASSWORD);

const results = []; let fails = 0;
const check = (ok, area, label, detail = '') => { results.push({ ok, area, label, detail }); if (!ok) { fails++; console.log(`  FAIL  ${area} | ${label}${detail ? ` - ${detail}` : ''}`); } };
// SHA-256 of every file a candidate is served, compared afterwards with the files delivered as published.
const served = [];
const hashOf = (label, media, buf) => { const sha256 = createHash('sha256').update(buf).digest('hex'); served.push({ label, media, sha256, bytes: buf.length }); console.log(`  served: ${label} | ${media} | ${sha256}`); };
// The grader's comparison: trim, collapse spaces, case-insensitive, primary key plus authored accepted answers; one letter for options.
const nrm = (s) => String(s ?? '').trim().replace(/\s+/g, ' ').toLowerCase();
const accepts = (q, answer) => {
  const key = JSON.parse(q.correctAnswerJson);
  if (/^[A-H]$/.test(key)) return String(answer).trim() === key;
  const alts = q.acceptedSynonymsJson ? JSON.parse(q.acceptedSynonymsJson) : [];
  return [key, ...alts].some((c) => nrm(c) === nrm(answer));
};
const publicNo = (part, order) => (part === 'C' ? order + 6 : order);
// Answers that must be refused (the legacy disputes of the handover and the keys it retired), by test-part-number.
const WRONG = { '1A8': ['FLACC', 'physiological'], '1A15': ['observations'], '2A11': ['healthy'], '2A12': ['complication'], '2A16': ['poor intake'],
  '3A10': ['clinical toxicology'], '3A16': ['6 hours'], '4A13': ["throughout the patient's lifetime"], '4A20': ['adjusted'], '6A17': ['NSI ELISA'], '6A9': ['headache'] };

for (const [t, paperId] of Object.entries(PAPER)) {
  if (only.length && !only.includes(paperId)) continue;
  const label = `Online Test ${t} (Atlas ${15 + Number(t)})`;
  console.log(`\n=== ${label} ${paperId}`);
  const s = await admin('GET', `/v1/admin/papers/${paperId}/reading/structure`);
  const paper = await admin('GET', `/v1/admin/papers/${paperId}`);
  check(s.ok && paper.ok, label, 'structure and paper readable');
  if (!s.ok) continue;
  const byPart = Object.fromEntries(s.json.parts.map((p) => [{ 1: 'A', 2: 'B', 3: 'C' }[p.partCode] ?? String(p.partCode)[0], [...p.questions].sort((a, b) => a.displayOrder - b.displayOrder)]));
  check(['A', 'B', 'C'].map((p) => byPart[p]?.length).join('/') === '20/6/16', label, 'questions per part 20/6/16', ['A', 'B', 'C'].map((p) => byPart[p]?.length).join('/'));
  check(String(paper.json.status) === 'Published' || paper.json.status === 4, label, 'paper is published', String(paper.json.status));
  // 1. keys and wording
  for (const part of ['A', 'B', 'C']) for (const q of byPart[part] ?? []) {
    const n = publicNo(part, q.displayOrder);
    const want = KEYS[t][part][q.displayOrder - 1];
    check(nrm(JSON.parse(q.correctAnswerJson)) === nrm(want), `${label} ${part}${n}`, 'live key = 3 Nov 2026 key', `${JSON.parse(q.correctAnswerJson)} vs ${want}`);
    const fix = FIX.find((i) => i.questionId === q.id);
    if (fix) for (const f of ['stem', 'optionsJson', 'acceptedSynonymsJson']) check((q[f] ?? null) === (fix.new[f] ?? null), `${label} ${part}${n}`, `${f} as specified`, f === 'stem' ? q.stem?.slice(0, 80) : '');
  }
  // 2. panels
  const cov = await admin('GET', `/v1/admin/reading/reasoning/coverage?paperId=${paperId}`);
  const row = cov.json?.byPaper?.[0];
  check(row && row.validated === 42, label, 'Source Evidence & Reasoning validated for all 42', row ? `validated ${row.validated}, held ${row.needsReview}, pending ${row.pending}` : `HTTP ${cov.status}`);
  // 4a. question papers
  for (const part of ['A', 'B', 'C']) {
    const prim = (paper.json.assets ?? []).filter((a) => String(a.role) === 'QuestionPaper' && a.isPrimary && a.part === part);
    check(prim.length === 1, `${label} ${part}`, 'exactly one primary question paper', String(prim.length));
    const want = pdfAssets[`${paperId}:${part}`];
    if (want) check(prim[0]?.mediaAssetId === want, `${label} ${part}`, 'corrected question paper is the primary', prim[0]?.mediaAssetId);
    const media = prim[0]?.mediaAssetId;
    if (!media) continue;
    const res = await learner('GET', `/v1/media/${media}/content`, undefined, true);
    check(res.ok, `${label} ${part}`, 'candidate can open the question paper', `HTTP ${res.status}`);
    const spec = EDITS.find((e) => e.paperId === paperId && e.part === part);
    const body = res.ok ? Buffer.from(await res.arrayBuffer()) : null;
    if (body) hashOf(`${label} ${part} question paper`, media, body);
    if (res.ok && spec) {
      // the approved wording is on the page and the replaced wording is not (text layer, or Tesseract on the page image)
      const file = `verify-work/${media}.pdf`; writeFileSync(file, body);
      const pages = Number((execFileSync('pdfinfo', [file]).toString().match(/^Pages:\s+(\d+)/m) || [])[1] || 0);
      const read = [];
      for (let p = 1; p <= pages; p++) {
        let txt = execFileSync('pdftotext', ['-f', String(p), '-l', String(p), '-layout', file, '-']).toString();
        if ((txt.match(/[A-Za-z]{3,}/g) || []).length < 60 || spec.edits.some((e) => e.ocr)) {
          execFileSync('pdftoppm', ['-f', String(p), '-l', String(p), '-r', '250', '-png', '-singlefile', file, `verify-work/${media}-p${p}`]);
          txt += '\n' + execFileSync('tesseract', [`verify-work/${media}-p${p}.png`, 'stdout', '--psm', '4']).toString();
        }
        read.push(txt);
      }
      const toks = (x) => (x.toLowerCase().replace(/[’‘]/g, "'").match(/[a-z0-9]+/g) || []);
      const all = ` ${read.map((x) => toks(x).join(' ')).join(' ')} `;
      const has = (phrase) => { const w = toks(phrase); let hit = 0; for (let k = 0; k + 2 < w.length; k++) if (all.includes(` ${w.slice(k, k + 3).join(' ')} `)) hit++; return w.length < 3 ? all.includes(` ${w.join(' ')} `) : hit / (w.length - 2); };
      for (const e of spec.edits) {
        if (e.replace) {
          const found = has(e.replace); const gone = has(e.find);
          check(found >= 0.8, `${label} ${part}`, `new wording on the paper: ${e.replace.slice(0, 60)}`, `${(found * 100).toFixed(0)}% of phrases`);
          check(gone < 0.5 || has(e.replace) >= 0.8 && toks(e.find).every((w) => toks(e.replace).includes(w)), `${label} ${part}`, `old wording gone: ${e.find.slice(0, 60)}`, `${(gone * 100).toFixed(0)}% of phrases still read`);
        } else if (e.replaceWord) {
          check(/\bns1\b/.test(all) && !/\bnsi\b/.test(all), `${label} ${part}`, 'NS1 on the table, NSI gone');
        }
      }
    }
  }
  // 3. grading through the candidate path
  // A typed question can have more alternatives and known wrong answers than ROUNDS reaches: a part keeps going until each has been submitted once.
  const poolOf = (part, q) => { const key = JSON.parse(q.correctAnswerJson); return /^[A-H]$/.test(key) ? [] : [...(q.acceptedSynonymsJson ? JSON.parse(q.acceptedSynonymsJson) : []), ...(WRONG[`${t}${part}${publicNo(part, q.displayOrder)}`] ?? []), `${key} zz`]; };
  const lastRound = (part) => (ROUNDS <= 1 ? ROUNDS : Math.max(ROUNDS, 1 + Math.max(0, ...(byPart[part] ?? []).map((q) => poolOf(part, q).length))));
  for (let round = 1; round <= Math.max(lastRound('A'), lastRound('B'), lastRound('C')); round++) {
    for (const part of ['A', 'B', 'C']) {
      if (round > lastRound(part)) continue;
      const qs = byPart[part] ?? [];
      const start = await learner('POST', `/v1/reading-papers/papers/${paperId}/practice/parts/${part}`);
      if (!start.ok) { check(false, `${label} ${part} round ${round}`, 'practice attempt started', `HTTP ${start.status} ${start.json?.code ?? ''} ${(start.json?.message ?? start.text).slice(0, 120)}`); continue; }
      const attemptId = start.json.attemptId ?? start.json.AttemptId;
      const expected = new Map(); const given = new Map();
      for (const q of qs) {
        const key = JSON.parse(q.correctAnswerJson);
        const n = publicNo(part, q.displayOrder);
        const letter = /^[A-H]$/.test(key);
        let answer = key;
        if (round > 1) {
          if (letter) {
            const opts = JSON.parse(q.optionsJson || '[]'); const letters = (opts.length ? opts.map((_, k) => 'ABCDEFGH'[k]) : ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'H'].slice(0, 4)).filter((l) => l !== key);
            answer = letters[(round - 2) % letters.length];
          } else {
            const alts = q.acceptedSynonymsJson ? JSON.parse(q.acceptedSynonymsJson) : [];
            const tests = [...alts, ...(WRONG[`${t}${part}${n}`] ?? []), `${key} zz`];
            answer = tests[(round - 2) % tests.length];
          }
        }
        expected.set(q.id, accepts(q, answer) ? 'correct' : 'incorrect'); given.set(q.id, answer);
        const put = await learner('PUT', `/v1/reading-papers/attempts/${attemptId}/answers/${q.id}`, { userAnswerJson: JSON.stringify(answer), elapsedMs: 1200 });
        if (!put.ok) check(false, `${label} ${part}${n} round ${round}`, 'answer saved', `HTTP ${put.status} ${put.json?.code ?? ''}`);
        await sleep(200);
      }
      const submit = await learner('POST', `/v1/reading-papers/attempts/${attemptId}/submit`);
      if (!submit.ok) { check(false, `${label} ${part} round ${round}`, 'submitted', `HTTP ${submit.status} ${submit.json?.code ?? ''}`); continue; }
      const review = await learner('GET', `/v1/reading-papers/attempts/${attemptId}/review`);
      if (!review.ok) { check(false, `${label} ${part} round ${round}`, 'review loaded', `HTTP ${review.status}`); continue; }
      const items = review.json.items ?? [];
      check(items.length === qs.length, `${label} ${part} round ${round}`, 'review lists every question of the part', `${items.length}/${qs.length}`);
      for (const it of items) {
        const q = qs.find((x) => x.id === it.questionId); if (!q) continue;
        const n = publicNo(part, q.displayOrder); const where = `${label} ${part}${n}`;
        check(it.status === expected.get(q.id), where, `round ${round}: "${given.get(q.id)}" marked ${expected.get(q.id)}`, `got ${it.status}`);
        if (round === 1) {
          check(nrm(it.correctAnswer) === nrm(KEYS[t][part][q.displayOrder - 1]), where, 'correct answer shown after submission', String(it.correctAnswer));
          check(it.reasoningStatus === 'ready' && !!it.reasoning?.sourceEvidence, where, 'Source Evidence & Reasoning shown');
          check(!/printed key|answer key|official key/i.test(JSON.stringify(it.reasoning ?? {})), where, 'no key-only wording in the reasoning');
          check(!/\bNSI\b|\(\s*;\s*\)/.test(JSON.stringify(it.reasoning ?? {})), where, 'no corrected typo or stray marks in the reasoning');
          if (it.stem !== undefined) check(it.stem === q.stem, where, 'review shows the corrected stem');
        }
      }
      const summary = review.json.summary ?? {};
      const wantRaw = [...expected.values()].filter((v) => v === 'correct').length;
      check(summary.rawScore === wantRaw && summary.correctCount === wantRaw && summary.maxRawScore === qs.length, `${label} ${part} round ${round}`, `total marks ${wantRaw}/${qs.length}`, `rawScore ${summary.rawScore}, correct ${summary.correctCount}, max ${summary.maxRawScore}`);
      await sleep(800);
    }
  }
}
// 4b. retired files and the downloads
for (const media of (process.env.OLD_MEDIA || '').split(',').filter(Boolean)) {
  const r = await learner('GET', `/v1/media/${media}/content`, undefined, true);
  check(!r.ok, 'downloads', `replaced file ${media} is no longer served to candidates`, `HTTP ${r.status}`);
}
for (const media of (process.env.KEY_MEDIA || '').split(',').filter(Boolean)) {
  const r = await learner('GET', `/v1/media/${media}/content`, undefined, true);
  check(r.ok, 'downloads', `new download ${media} is served to candidates`, `HTTP ${r.status}`);
  if (r.ok) hashOf('download', media, Buffer.from(await r.arrayBuffer()));
}
const fc = await admin('GET', '/v1/admin/materials/files?folderId=mfd_8f42d1438068436c98e8f740763353c0&pageSize=200');
for (const f of fc.json?.items ?? []) console.log(`  material: ${f.title} | ${f.status} | media ${f.mediaAssetId}`);
const pass = results.filter((r) => r.ok).length;
writeFileSync('verify-work/verification-results.json', JSON.stringify({ when: new Date().toISOString(), pass, fail: fails, served, results }, null, 1));
console.log(`\n${pass} checks passed, ${fails} failed`);
console.log(fails === 0 ? 'ALL PASS' : `${fails} CHECK(S) FAILED`);
process.exit(fails === 0 ? 0 : 1);
