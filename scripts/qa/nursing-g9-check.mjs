#!/usr/bin/env node
// Owner-approved production acceptance check of "New Nursing Course - G9" (29 Nov 2026, brief section 04), run on demand
// from Actions (never on a trigger). It provisions two disposable synthetic Nursing learners (one G9, one G8 Classic),
// grants the packages through the audited admin endpoint, reads everything back AS those learners, adds one temporary G9
// materials entry (a reference to an existing file) and removes it, then purges both learners. No e-mail address,
// password, token or content title is printed.
//   node scripts/qa/nursing-g9-check.mjs
import { randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const G9_FOLDER = 'mfd_nursing_g9';
const G9_WRITING_FOLDER = 'mfd_nursing_g9_writing';
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, checks: [], cleanup: [] };

function check(ref, name, pass, detail = '') {
  report.checks.push({ ref, name, pass: Boolean(pass), detail });
  console.log(`${pass ? 'PASS' : 'FAIL'}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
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
      const result = await fetch(`${API_URL}${path}`, {
        method, headers, body: payload === undefined ? undefined : JSON.stringify(payload),
      });
      if (result.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      return { ok: result.ok, status: result.status, json: await result.json().catch(() => null) };
    }
  };
}

async function must(call, method, path, body) {
  const result = await call(method, path, body);
  if (!result.ok) throw new Error(`${method} ${path.split('?')[0]} -> HTTP ${result.status} ${result.json?.code ?? ''}`);
  return result.json;
}

function videosOf(home) {
  const byId = new Map();
  for (const list of [home.featured, home.continueWatching, home.uncategorized, ...home.categories.map((c) => c.videos)]) {
    for (const video of list ?? []) byId.set(video.id, video);
  }
  return [...byId.values()];
}
const subtest = (video) => String(video.subtestCode ?? '').toLowerCase();
const idsOf = (videos, ...subtests) => videos.filter((v) => subtests.includes(subtest(v))).map((v) => v.id).sort();
const basicEnglish = (videos) => videos.filter((v) => ['basic-english', 'general', 'general-english', 'general_english'].includes(subtest(v)));
const sameList = (a, b) => a.length === b.length && a.every((x, i) => x === b[i]);
const g9Shelves = (home) => home.categories.filter((c) => /nursing g9/i.test(c.title));

function materialsOf(tree) {
  const folders = new Map();
  const files = new Map();
  const walk = (nodes, trail) => {
    for (const node of nodes ?? []) {
      const path = [...trail, node.name];
      folders.set(node.id, path);
      for (const file of node.files ?? []) files.set(file.id, { ...file, path });
      walk(node.folders, path);
    }
  };
  walk(tree.folders, []);
  return { folders, files };
}

// A file the learner can really open: a ticket, then the first byte of the stored object.
async function opens(call, fileId) {
  const ticket = await call('POST', `/v1/materials/files/${encodeURIComponent(fileId)}/download-ticket`, {});
  if (!ticket.ok) return { ok: false, detail: `ticket HTTP ${ticket.status}` };
  const download = await fetch(`${API_URL}${ticket.json.url}`, { headers: { Range: 'bytes=0-0' } });
  await download.body?.cancel();
  return { ok: download.status === 200 || download.status === 206, detail: `ticket 200, bytes HTTP ${download.status}` };
}

async function main() {
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  const learners = [];
  let tempFileId = null;

  async function provision(key, planCode) {
    const password = `Qa-${randomBytes(18).toString('base64url')}`;
    console.log(`::add-mask::${password}`);
    const email = syntheticEmail(RUN_KEY, key);
    const { userId } = await api.createLearner(admin, { email, name: `WQA ${key} check ${RUN_KEY}`, professionId: 'nursing', password });
    const learner = { key, userId };
    learners.push(learner);
    const access = await admin.post(`/v1/admin/users/${userId}/access/packages`, {
      planCode, makePrimary: false, grantIncludedCredits: false, overrideProfessionMismatch: false,
      reason: 'Owner-approved Nursing G9 acceptance check (disposable account)',
    });
    check('grant', `admin assigns ${planCode} with no purchase`,
      access.subscriptions.some((s) => s.planCode === planCode && s.status === 'Active'), `account ${userId}`);
    learner.call = await learnerSession(email, password, deriveDeviceId(`${RUN_KEY}:${key}`));
    return learner;
  }

  try {
    const g9 = await provision('g9', 'full-nursing-g9');
    const g8 = await provision('g8', 'full-nursing');

    // ── Videos ────────────────────────────────────────────────────────────────
    const home9 = await must(g9.call, 'GET', '/v1/video-library');
    const home8 = await must(g8.call, 'GET', '/v1/video-library');
    const v9 = videosOf(home9);
    const v8 = videosOf(home8);
    const adminView = videosOf(await admin.get(`/v1/admin/users/${g9.userId}/access/videos`));
    check('V1', 'admin "Check videos" lists what the G9 learner sees',
      sameList(adminView.map((v) => v.id).sort(), v9.map((v) => v.id).sort()), `${adminView.length} videos`);
    for (const skill of ['listening', 'reading']) {
      const nine = idsOf(v9, skill);
      const eight = idsOf(v8, skill);
      check('V2', `G9 has the complete G8 ${skill} collection`, eight.length > 0 && eight.every((id) => nine.includes(id)),
        `G9 ${nine.length}, G8 ${eight.length}`);
    }
    check('V3', 'G9 has the Basic English Course videos', basicEnglish(v9).length > 0, `${basicEnglish(v9).length} videos`);
    check('V4', 'G9 inherits no G8 Writing or Speaking video', idsOf(v9, 'writing', 'speaking').length === 0,
      `${idsOf(v9, 'writing', 'speaking').length} writing/speaking videos`);
    for (const skill of ['writing', 'speaking']) {
      const shelf = g9Shelves(home9).find((c) => c.title.toLowerCase().startsWith(skill));
      check('V5', `G9 sees its own empty ${skill} folder`, shelf && shelf.showWhenEmpty && shelf.videos.length === 0);
    }
    check('V6', 'G8 keeps its Nursing Writing and Speaking videos',
      idsOf(v8, 'writing').length > 0 && idsOf(v8, 'speaking').length > 0,
      `writing ${idsOf(v8, 'writing').length}, speaking ${idsOf(v8, 'speaking').length}`);
    check('V7', 'G8 does not see the G9 folders', g9Shelves(home8).length === 0);
    for (const [label, id, expected] of [
      ['a shared Listening video', idsOf(v9, 'listening')[0], 200],
      ['a Basic English video', basicEnglish(v9)[0]?.id, 200],
      ['a G8 Nursing Writing video', idsOf(v8, 'writing')[0], 404],
    ]) {
      const result = id ? await g9.call('GET', `/v1/video-library/videos/${id}`) : { status: 'no video' };
      check('V8', `G9 opening ${label} answers ${expected}`, result.status === expected, `HTTP ${result.status}`);
    }

    // ── Materials ─────────────────────────────────────────────────────────────
    const m9 = materialsOf(await must(g9.call, 'GET', '/v1/materials'));
    const m8 = materialsOf(await must(g8.call, 'GET', '/v1/materials'));
    const g9Children = [...m9.folders.values()].filter((p) => p.length === 2 && p[0] === m9.folders.get(G9_FOLDER)?.[0]).map((p) => p[1]);
    check('M1', 'G9 sees its own materials folder with Writing and Speaking',
      m9.folders.has(G9_FOLDER) && g9Children.includes('Writing') && g9Children.includes('Speaking'));
    const missing = [...m8.files.keys()].filter((id) => !m9.files.has(id));
    check('M2', 'G9 has every course material file G8 has', m8.files.size > 0 && missing.length === 0,
      `G8 ${m8.files.size} files, G9 ${m9.files.size}, missing ${missing.length}`);
    const englishFiles = [...m9.files.values()].filter((f) => /basic english/i.test(f.path[0]));
    check('M3', 'G9 has the Basic English Course materials', englishFiles.length > 0, `${englishFiles.length} files`);
    check('M4', 'G8 does not see the G9 materials folder', !m8.folders.has(G9_FOLDER));
    const nursingFile = [...m9.files.values()].find((f) => f.path.includes('Nursing'));
    for (const [label, file] of [['a Nursing file', nursingFile], ['a Basic English file', englishFiles[0]]]) {
      const result = file ? await opens(g9.call, file.id) : { ok: false, detail: 'no file' };
      check('M5', `G9 can open ${label}`, result.ok, result.detail);
    }

    // ── Recalls ───────────────────────────────────────────────────────────────
    const progress = await g9.call('GET', '/v1/recalls/progress');
    check('R1', 'G9 has full Recalls access', progress.ok && progress.json?.enabled && progress.json?.fullAccess, `HTTP ${progress.status}`);
    const weekly = await g9.call('GET', '/v1/recalls/report/week');
    check('R2', 'G9 passes the Recalls enrolment gate', weekly.ok, `HTTP ${weekly.status}`);
    const words9 = await must(g9.call, 'GET', '/v1/vocabulary/terms?examTypeCode=oet&recallSet=2026&page=1&pageSize=5');
    const words8 = await must(g8.call, 'GET', '/v1/vocabulary/terms?examTypeCode=oet&recallSet=2026&page=1&pageSize=5');
    check('R3', 'G9 sees the same recall words as G8', words9.total > 0 && words9.total === words8.total, `G9 ${words9.total}, G8 ${words8.total}`);

    // ── A new G9 upload ───────────────────────────────────────────────────────
    const created = await admin.post('/v1/admin/materials/files', {
      folderId: G9_WRITING_FOLDER, mediaAssetId: nursingFile.mediaAssetId, subtestCode: 'writing',
      title: `WQA temporary G9 check ${RUN_KEY}`, description: null, sortOrder: null,
    });
    tempFileId = created.id;
    await admin.put(`/v1/admin/materials/files/${tempFileId}`, { status: 'Published' });
    const after9 = materialsOf(await must(g9.call, 'GET', '/v1/materials'));
    const after8 = materialsOf(await must(g8.call, 'GET', '/v1/materials'));
    check('U1', 'a new G9 upload reaches G9 with no second grant', after9.files.has(tempFileId) && (await opens(g9.call, tempFileId)).ok);
    const denied = await g8.call('POST', `/v1/materials/files/${tempFileId}/download-ticket`, {});
    check('U2', 'G8 cannot see or open the G9 upload', !after8.files.has(tempFileId) && denied.status === 404, `ticket HTTP ${denied.status}`);
    check('U3', 'G8 keeps exactly its earlier files', sameList([...after8.files.keys()].sort(), [...m8.files.keys()].sort()));

    // ── Not for sale ──────────────────────────────────────────────────────────
    const quote = await g8.call('POST', '/v1/billing/quote', { productType: 'plan_purchase', quantity: 1, priceId: 'full-nursing-g9' });
    check('S1', 'a G9 purchase quote is refused', !quote.ok, `HTTP ${quote.status} ${quote.json?.code ?? ''}`);
    for (const path of ['/v1/catalog/bundles', '/v1/catalog/pricing']) {
      const text = await (await fetch(`${API_URL}${path}`)).text();
      check('S2', `public ${path} does not list G9`, text.includes('full-nursing') && !text.includes('full-nursing-g9'));
    }
  } finally {
    if (tempFileId) {
      await admin.del(`/v1/admin/materials/files/${tempFileId}`)
        .then(() => report.cleanup.push('temporary materials entry removed'))
        .catch((e) => report.cleanup.push(`TEMP FILE NOT REMOVED ${tempFileId}: ${e.message}`));
    }
    for (const learner of learners) {
      await api.deleteLearner(admin, learner.userId, RUN_KEY)
        .then(() => report.cleanup.push(`${learner.key} account ${learner.userId} purged`))
        .catch((e) => report.cleanup.push(`PURGE FAILED ${learner.userId}: ${e.message}`));
    }
    report.cleanup.forEach((line) => console.log(line));
    writeFileSync('nursing-g9-check-results.json', `${JSON.stringify(report, null, 2)}\n`);
  }

  const failed = report.checks.filter((c) => !c.pass).length;
  console.log(`${report.checks.length - failed}/${report.checks.length} checks passed`);
  if (failed || report.cleanup.some((line) => /FAILED|NOT REMOVED/.test(line))) process.exit(1);
}

main().catch((error) => { console.error('Nursing G9 check stopped:', error.message); process.exit(1); });
