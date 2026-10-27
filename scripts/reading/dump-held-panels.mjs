#!/usr/bin/env node
// Read-only dump for the Reading completion (owner order 2026-10-27): the questions that still have no validated Source Evidence &
// Reasoning panel (held or not yet written), with the stem, options and approved key of each, the paper's assets, and the text layer of
// each part's question-paper PDF (pdftotext, on this runner). It changes nothing and calls no model.
//   node scripts/reading/dump-held-panels.mjs <outDir>
// Env: OET_ADMIN_EMAIL + OET_ADMIN_PASSWORD (workflow secrets), OET_API_BASE (default production), ONLY_PAPERS (optional, comma-separated).
import { mkdirSync, writeFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';

const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const out = process.argv[2] || 'out';
mkdirSync(`${out}/text`, { recursive: true });
let token = '';
async function signIn() {
  const r = await fetch(`${API}/v1/auth/sign-in`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD, rememberMe: true }),
  });
  if (!r.ok) throw new Error(`sign-in HTTP ${r.status}`);
  token = (await r.json()).accessToken;
}
const sleep = (ms) => new Promise((res) => setTimeout(res, ms));
async function get(path, attempt = 0) {
  const r = await fetch(`${API}${path}`, { headers: { Authorization: `Bearer ${token}` } });
  if (r.status === 401 && attempt < 1) { await signIn(); return get(path, attempt + 1); }
  if (r.status === 429 && attempt < 8) { await sleep(15000); return get(path, attempt + 1); }
  if (!r.ok) throw new Error(`GET ${path} HTTP ${r.status}`);
  return r;
}

await signIn();
const coverage = await (await get('/v1/admin/reading/reasoning/coverage?flaggedOnly=true')).json();
writeFileSync(`${out}/coverage.json`, JSON.stringify(coverage, null, 1));
console.log(`questions=${coverage.questions} validated=${coverage.validated} held=${coverage.needsReview} pending=${coverage.pending}`);

// Every Reading paper with its status and candidate visibility, so published papers the coverage report does not cover are visible.
const all = [];
for (let page = 1; page <= 20; page++) {
  const batch = await (await get(`/v1/admin/papers?subtest=reading&page=${page}&pageSize=100`)).json();
  all.push(...batch);
  if (batch.length < 100) break;
}
writeFileSync(`${out}/papers-all.json`, JSON.stringify(all.map((p) => ({ id: p.id, title: p.title, status: p.status, candidateVisible: p.candidateVisible, slug: p.slug, updatedAt: p.updatedAt })), null, 1));
console.log(`reading papers listed=${all.length}`);

const only = (process.env.ONLY_PAPERS || '').split(',').map((s) => s.trim()).filter(Boolean);
const wantAll = process.env.ALL_STRUCTURES === 'yes';
// ALL_STRUCTURES=yes also writes the question structure (stems, options, keys) of every published Reading paper, for the
// question-text consistency scan; the PDFs are only read for papers that still have a held or missing panel.
if (wantAll) {
  for (const p of all.filter((x) => String(x.status).toLowerCase() === 'published')) {
    const structure = await (await get(`/v1/admin/papers/${p.id}/reading/structure`)).json();
    writeFileSync(`${out}/structure-${p.id}.json`, JSON.stringify(structure, null, 1));
    await sleep(300);
  }
}
const papers = coverage.byPaper.filter((p) => (p.needsReview > 0 || p.pending > 0) && (only.length === 0 || only.includes(p.paperId)));
const index = [];
for (const p of papers) {
  const paper = await (await get(`/v1/admin/papers/${p.paperId}`)).json();
  const structure = await (await get(`/v1/admin/papers/${p.paperId}/reading/structure`)).json();
  writeFileSync(`${out}/structure-${p.paperId}.json`, JSON.stringify(structure, null, 1));
  const assets = (paper.assets ?? []).map((a) => ({ id: a.id, role: a.role, part: a.part, mediaAssetId: a.mediaAssetId, isPrimary: a.isPrimary, title: a.title, file: a.media?.originalFilename, size: a.media?.sizeBytes }));
  const texts = [];
  for (const a of assets.filter((x) => String(x.role).toLowerCase().includes('question') && x.isPrimary)) {
    try {
      const pdf = Buffer.from(await (await get(`/v1/media/${a.mediaAssetId}/content`)).arrayBuffer());
      writeFileSync(`${out}/${a.mediaAssetId}.pdf`, pdf);
      const text = execFileSync('pdftotext', ['-layout', `${out}/${a.mediaAssetId}.pdf`, '-'], { maxBuffer: 64 * 1024 * 1024 }).toString('utf8');
      writeFileSync(`${out}/text/${a.mediaAssetId}.txt`, text);
      texts.push({ part: a.part, mediaAssetId: a.mediaAssetId, chars: text.replace(/\s+/g, '').length });
    } catch (e) { texts.push({ part: a.part, mediaAssetId: a.mediaAssetId, error: String(e.message).slice(0, 120) }); }
    await sleep(800);
  }
  index.push({ paperId: p.paperId, title: p.title, validated: p.validated, needsReview: p.needsReview, pending: p.pending, assets, texts });
  console.log(`${p.title}: validated=${p.validated} held=${p.needsReview} pending=${p.pending} assets=${assets.length} texts=${texts.map((t) => `${t.part}:${t.chars ?? 'ERR'}`).join(',')}`);
  await sleep(500);
}
writeFileSync(`${out}/index.json`, JSON.stringify(index, null, 1));
console.log(`DUMP OK papers=${index.length}`);
