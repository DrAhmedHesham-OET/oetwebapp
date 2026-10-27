#!/usr/bin/env node
// Reads the page images of Reading question-paper PDFs that the platform could not read as text (passages, tables and figures that are
// images inside otherwise typed PDFs) and stores that text as a supplement after the text the platform already holds, through the admin
// route PUT /v1/admin/reading/reasoning/papers/{paperId}/source/{part}. The quotation checks of Source Evidence & Reasoning then run
// against the complete text instead of being overridden. Free: Tesseract runs on the GitHub Actions runner; no model and no paid OCR.
// The recovered text is never committed (it is exam content); only the list of papers and parts is.
//   node scripts/reading/apply-source-supplements.mjs           read-only plan (downloads, reads, reports; stores nothing)
//   node scripts/reading/apply-source-supplements.mjs --apply   stores the supplements
// Env: OET_ADMIN_EMAIL + OET_ADMIN_PASSWORD (workflow secrets), OET_API_BASE (default production), MANIFEST (file in this folder).
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { execFileSync } from 'node:child_process';

const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const APPLY = process.argv.includes('--apply');
const MISTRAL = process.argv.includes('--mistral'); // the platform OCR reads the pages too; with --apply its reading is what is stored
const VERIFY = process.argv.includes('--verify'); // read-only: a second reading of every page that would be stored, with the differences listed
const { items } = JSON.parse(readFileSync(new URL(`./${process.env.MANIFEST || 'source-supplements-2026-10-27.json'}`, import.meta.url), 'utf8'));
const work = 'supplement-work';
mkdirSync(work, { recursive: true });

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
async function call(method, path, body, raw = false, attempt = 0) {
  const r = await fetch(`${API}${path}`, {
    method, headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (r.status === 401 && attempt < 1) { await signIn(); return call(method, path, body, raw, attempt + 1); }
  if (r.status === 429 && attempt < 8) { await sleep(20000); return call(method, path, body, raw, attempt + 1); }
  if (raw) return r;
  const text = await r.text();
  let json = null;
  try { json = text ? JSON.parse(text) : null; } catch { /* not json */ }
  return { ok: r.ok, status: r.status, json, text };
}
const sh = (cmd, args) => execFileSync(cmd, args, { maxBuffer: 256 * 1024 * 1024 }).toString('utf8');
const words = (s) => (s.match(/[A-Za-z0-9]+/g) || []).length;

await signIn();
let failed = false;
for (const it of items) {
  const paper = await call('GET', `/v1/admin/papers/${it.paperId}`);
  if (!paper.ok) { console.log(`${it.paperId} ${it.part}: paper HTTP ${paper.status}`); failed = true; continue; }
  const asset = (paper.json.assets ?? []).find((a) => String(a.role).toLowerCase().includes('question') && a.isPrimary && a.part === it.part);
  if (!asset) { console.log(`${paper.json.title} ${it.part}: no primary question-paper asset`); failed = true; continue; }
  const res = await call('GET', `/v1/media/${asset.mediaAssetId}/content`, undefined, true);
  if (!res.ok) { console.log(`${paper.json.title} ${it.part}: download HTTP ${res.status}`); failed = true; continue; }
  const pdf = `${work}/${asset.mediaAssetId}.pdf`;
  writeFileSync(pdf, Buffer.from(await res.arrayBuffer()));
  const pages = Number((sh('pdfinfo', [pdf]).match(/^Pages:\s+(\d+)/m) || [])[1] || 0);

  const blocks = []; const used = [];
  for (let p = 1; p <= pages; p++) {
    const layer = sh('pdftotext', ['-f', String(p), '-l', String(p), '-layout', pdf, '-']);
    // Images on the page that are large enough to carry a passage, a table or a figure.
    const imgs = sh('pdfimages', ['-list', '-f', String(p), '-l', String(p), pdf]).split('\n').slice(2)
      .filter((l) => { const c = l.trim().split(/\s+/); return c.length > 5 && Number(c[3]) >= 150 && Number(c[4]) >= 100; }).length;
    if (!it.forceAll && imgs === 0 && words(layer) >= 300) continue;
    const base = `${work}/${asset.mediaAssetId}-p${p}`;
    sh('pdftoppm', ['-f', String(p), '-l', String(p), '-r', '200', '-png', '-singlefile', pdf, base]);
    const ocr = sh('tesseract', [`${base}.png`, 'stdout', '--psm', '4']).trim();
    // The page is added when reading its image gives clearly more words than its text layer (every page when the item says forceAll:
    // a part whose held questions still lack their passage after the first read, where a figure was too faint for Tesseract to select it).
    if (it.forceAll || words(ocr) > words(layer) + 25) {
      blocks.push(`[page ${p}]\n${ocr}`); used.push(p);
      if (VERIFY) {
        // A second, independent reading of the same page (higher resolution, single-block layout): any number or longer word the
        // two readings do not share is listed, so it can be compared with the page image before anything is quoted from it.
        sh('pdftoppm', ['-f', String(p), '-l', String(p), '-r', '300', '-png', '-singlefile', pdf, `${base}-hi`]);
        const second = sh('tesseract', [`${base}-hi.png`, 'stdout', '--psm', '6']);
        const bag = (s, re) => { const m = new Map(); for (const t of s.match(re) || []) m.set(t, (m.get(t) || 0) + 1); return m; };
        const diff = (a, b) => [...a].filter(([t, n]) => (b.get(t) || 0) < n).map(([t]) => t);
        const numRe = /\d+(?:[.,]\d+)?/g; const wordRe = /[A-Za-z]{5,}/g;
        const nA = bag(ocr, numRe); const nB = bag(second, numRe); const wA = bag(ocr, wordRe); const wB = bag(second, wordRe);
        const numOnly1 = diff(nA, nB); const numOnly2 = diff(nB, nA);
        const wordsOnly1 = diff(wA, wB); const wordsOnly2 = diff(wB, wA);
        console.log(`  VERIFY page ${p}: numbers only in reading 1 [${numOnly1.join(' ')}] only in reading 2 [${numOnly2.join(' ')}]; words only in 1 [${wordsOnly1.slice(0, 12).join(' ')}] only in 2 [${wordsOnly2.slice(0, 12).join(' ')}]`);
      }
    }
  }
  let text = blocks.join('\n\n');
  let method = `Tesseract OCR of page images (pages ${used.join(',')}), 27 Oct 2026`;
  if (MISTRAL && used.length > 0) {
    // The platform's own OCR (Mistral mistral-ocr-latest, one usage record per call) reads the same pages. Its reading is stored
    // when it covers what Tesseract read; a page where it does not (a figure it treats as a picture) keeps the Tesseract reading and
    // is listed as SUSPECT, and any number the two readings do not share is listed, so it can be compared with the page image.
    const ocr = await call('POST', `/v1/admin/reading/reasoning/papers/${it.paperId}/source/${it.part}/ocr`, { pages: used });
    if (!ocr.ok) { failed = true; console.log(`  MISTRAL FAILED: HTTP ${ocr.status} ${ocr.json?.code ?? ''} ${(ocr.json?.message ?? ocr.text).slice(0, 200)}`); continue; }
    const bag = (s) => { const m = new Map(); for (const t of s.toLowerCase().match(/[a-z]{3,}|\d+(?:[.,]\d+)?/g) || []) m.set(t, (m.get(t) || 0) + 1); return m; };
    const numbers = (s) => { const m = new Map(); for (const t of s.match(/\d+(?:[.,]\d+)?/g) || []) m.set(t, (m.get(t) || 0) + 1); return m; };
    const lack = (a, b) => [...a].filter(([t, n]) => (b.get(t) || 0) < n).map(([t]) => t);
    const chosen = []; const fromMistral = []; const fromTesseract = []; const figureText = [];
    for (const p of used) {
      const tess = blocks.find((b) => b.startsWith(`[page ${p}]\n`)).slice(`[page ${p}]\n`.length);
      const mist = (ocr.json.pages.find((x) => x.page === p)?.text ?? '').replace(/!\[[^\]]*\]\([^)]*\)/g, '').trim();
      writeFileSync(`${work}/${it.paperId}-${it.part}.p${p}.tesseract.txt`, tess);
      writeFileSync(`${work}/${it.paperId}-${it.part}.p${p}.mistral.txt`, mist);
      const tb = bag(tess); const mb = bag(mist);
      const total = [...tb.values()].reduce((a, b) => a + b, 0);
      const have = [...tb].reduce((a, [t, n]) => a + Math.min(n, mb.get(t) || 0), 0);
      const coverage = total ? have / total : 0;
      const onlyT = lack(numbers(tess), numbers(mist)); const onlyM = lack(numbers(mist), numbers(tess));
      // The platform OCR reading is stored. Where it left out lettered text that Tesseract read (a flow chart or boxed figure it treats
      // as a picture), the Tesseract reading of that page follows it under its own heading, so the words are not lost. Where
      // Tesseract read mostly noise (a chart's axis numbers, a rotated table) it is not added.
      const wordsOf = (s) => { const m = new Map(); for (const t of s.toLowerCase().match(/[a-z]{4,}/g) || []) m.set(t, (m.get(t) || 0) + 1); return m; };
      const tw = wordsOf(tess); const mw = wordsOf(mist);
      const tTotal = [...tw.values()].reduce((a, b) => a + b, 0);
      const tHave = [...tw].reduce((a, [t, n]) => a + Math.min(n, mw.get(t) || 0), 0);
      const wordCoverage = tTotal ? tHave / tTotal : 1;
      const addFigureText = words(mist) > 0 && tTotal >= 40 && wordCoverage < 0.9;
      const useMistral = words(mist) > 0;
      console.log(`  page ${p}: mistral=${words(mist)} tesseract=${words(tess)} coverage=${coverage.toFixed(2)} wordCoverage=${wordCoverage.toFixed(2)} chosen=${useMistral ? 'mistral' : 'TESSERACT (Mistral read nothing)'}${addFigureText ? ' + Tesseract figure text' : ''} numbers only in Tesseract [${onlyT.join(' ')}] only in Mistral [${onlyM.join(' ')}]`);
      chosen.push(`[page ${p}]\n${useMistral ? mist : tess}${addFigureText ? `\n\n[page ${p} figure text read by Tesseract]\n${tess}` : ''}`);
      (useMistral ? fromMistral : fromTesseract).push(p);
      if (addFigureText) figureText.push(p);
    }
    text = chosen.join('\n\n');
    method = `Mistral OCR (mistral-ocr-latest) of page images, pages ${fromMistral.join(',') || 'none'}${fromTesseract.length ? `; Tesseract only, where Mistral read nothing, pages ${fromTesseract.join(',')}` : ''}${figureText.length ? `; figure text also read by Tesseract, pages ${figureText.join(',')}` : ''}; 28 Oct 2026`;
  }
  // Text the reviewer transcribed from a page image that neither reading could read (a faint flow chart): added under its own heading.
  for (const x of it.extra ?? []) {
    text += (text ? '\n\n' : '') + `[page ${x.page} transcribed by the reviewer from the page image: ${x.label}]\n${x.text}`;
    method += `; page ${x.page} transcribed by the reviewer`;
  }
  writeFileSync(`${work}/${it.paperId}-${it.part}.supplement.txt`, text); // kept as a one-day run artifact for review, never committed
  console.log(`${paper.json.title} | Part ${it.part} | pages=${pages} read=${used.join(',') || 'none'} words=${words(text)}`);
  if (words(text) < 20) { console.log('  nothing to add'); continue; }
  if (!APPLY) continue;
  const put = await call('PUT', `/v1/admin/reading/reasoning/papers/${it.paperId}/source/${it.part}`, {
    text, method,
  });
  if (!put.ok) { failed = true; console.log(`  NOT STORED: HTTP ${put.status} ${put.json?.code ?? ''} ${(put.json?.message ?? put.text).slice(0, 160)}`); }
  else console.log(`  stored: ${put.json.charactersBefore} -> ${put.json.charactersAfter} characters`);
  await sleep(2200); // the write limit is per user per minute
}
console.log(APPLY ? (failed ? 'APPLY FINISHED WITH PROBLEMS' : 'APPLY OK') : failed ? 'PLAN: problems found' : 'PLAN OK (nothing stored)');
process.exit(failed ? 1 : 0);
