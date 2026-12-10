#!/usr/bin/env node
// Owner brief 9 Dec 2026 ("Physiotherapy as an independent video library"). Manual dispatch only (phases of the
// report-30nov-qa workflow), never a trigger. Stored admin login; prints ids, statuses and counts only, never a learner
// e-mail, password or token.
//   physio-inspect          read only: the library counts, the copied collections, Batch 1 absent, the state of the extras
//   physio-publish-extras   the owner's "then publish the physio extras": tags the 3 extra videos FULL_PHYSIOTHERAPY /
//                           physiotherapy and publishes them through the normal publish gate (a refusal is reported, never
//                           forced), then publishes the "Physiotherapy Writing - Extra Materials" folder and its files
//   physio-verify           the brief's acceptance test on disposable learners (always purged): a full-physiotherapy learner
//                           sees the copied Medicine writing videos and the extras and gets 404 on Batch 1; both Medicine plans
//                           see every Medicine collection and no physio video; add then remove one Medicine video from the
//                           library with no code change
//   node scripts/qa/physio-library-check.mjs
import { randomBytes } from 'node:crypto';
import { pathToFileURL } from 'node:url';
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const PHASES = new Set((process.env.QA_PHASES || '').split(',').map((s) => s.trim()));
const SCOPE = 'FULL_PHYSIOTHERAPY';
const LIB = `/v1/admin/video-library/libraries/${SCOPE}`;
const BATCH_1 = 'vcat_f53ed89f962541e4879c360752cee430';
const WORKSHOPS = 'vcat_90e19489dadf4524bffa7b63acd5fbb1';
const EXTRAS_CATEGORY = 'vcat_4063ff51f1b44dcda5335e40f4f353fc';
const EXTRAS_FOLDER = 'Physiotherapy Writing - Extra Materials';
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, phases: [...PHASES], checks: [], data: {}, cleanup: [] };

function check(ref, name, pass, detail = '') {
  report.checks.push({ ref, name, pass: Boolean(pass), detail });
  console.log(`${pass ? 'PASS' : 'FAIL'}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}

async function videosIn(admin, categoryId) {
  const out = [];
  for (let page = 1; page <= 20; page += 1) {
    const rows = await admin.get(`/v1/admin/video-library/videos?categoryId=${encodeURIComponent(categoryId)}&pageSize=200&page=${page}`);
    if (!Array.isArray(rows) || rows.length === 0) break;
    out.push(...rows);
    if (rows.length < 200) break;
  }
  return out;
}

async function libraryVideoIds(admin, filter) {
  const ids = [];
  for (let page = 1; page <= 50; page += 1) {
    const data = await admin.get(`${LIB}/videos?filter=${filter}&pageSize=200&page=${page}`);
    ids.push(...(data?.items ?? []).map((v) => v.id));
    if (!data?.items?.length || ids.length >= data.total) break;
  }
  return ids;
}

/** Breadth-first search of the materials tree (through the library browse endpoint) for a folder by name. */
async function findFolder(admin, name) {
  const queue = [null];
  const seen = new Set();
  while (queue.length) {
    const parent = queue.shift();
    const view = await admin.get(`${LIB}/materials${parent ? `?folderId=${encodeURIComponent(parent)}` : ''}`);
    for (const folder of view?.folders ?? []) {
      if (folder.name.trim().toLowerCase() === name.toLowerCase()) return folder;
      if (!seen.has(folder.id)) { seen.add(folder.id); queue.push(folder.id); }
    }
  }
  return null;
}

/** A folder and everything beneath it: { folders: [{id,status}], files: [{id,status}] } (library browse endpoint, ids and statuses only). */
async function folderTree(admin, rootId, rootStatus) {
  const folders = [{ id: rootId, status: rootStatus }];
  const files = [];
  const queue = [rootId];
  while (queue.length) {
    const id = queue.shift();
    const view = await admin.get(`${LIB}/materials?folderId=${encodeURIComponent(id)}`);
    files.push(...view.files.map((f) => ({ id: f.id, status: f.status })));
    for (const child of view.folders) {
      folders.push({ id: child.id, status: child.status });
      queue.push(child.id);
    }
  }
  return { folders, files };
}

// ── physio-inspect ───────────────────────────────────────────────────────────────────────────────────────────────
async function inspect(admin) {
  const summary = await admin.get(LIB);
  report.data.counts = summary.counts;
  console.log(`library counts: ${JSON.stringify(summary.counts)}`);
  const collections = await admin.get(`${LIB}/collections`);
  const inLibrary = collections.filter((c) => c.inLibrary);
  report.data.collections = inLibrary.map((c) => ({ id: c.id, title: c.title, videos: c.videos, published: c.publishedVideos }));
  for (const c of inLibrary) console.log(`  in library: ${c.id} "${c.title}" ${c.videos} videos (${c.publishedVideos} published)`);
  // A collection row with no copied video (for example a crash collection whose videos carry another scope) is informational.
  const carrying = inLibrary.filter((c) => c.memberVideos > 0);
  check('I1', 'four Medicine writing collections carry the copied videos', carrying.length === 4, `${carrying.length} of ${inLibrary.length} rows`);
  for (const c of inLibrary.filter((x) => x.memberVideos === 0)) console.log(`  informational row (no copied video): ${c.id} (${c.nativeVideos} native, ${c.videos} videos)`);
  check('I2', 'Workshops is in the library', inLibrary.some((c) => c.id === WORKSHOPS));
  check('I3', 'Batch 1 Sessions is NOT in the library', !inLibrary.some((c) => c.id === BATCH_1));
  const members = await libraryVideoIds(admin, 'member');
  check('I4', '29 Medicine writing videos are in the library', members.length === 29, `${members.length}`);
  const batch1 = await videosIn(admin, BATCH_1);
  check('I5', 'no Batch 1 video is in the library', batch1.every((v) => !members.includes(v.videoId)), `${batch1.length} in Batch 1`);

  const extras = await videosIn(admin, EXTRAS_CATEGORY);
  report.data.extraVideos = [];
  for (const v of extras) {
    const d = await admin.get(`/v1/admin/video-library/videos/${v.videoId}`);
    const row = { id: v.videoId, status: d.status, encode: d.encodeStatus, subtest: d.subtestCode, scope: d.visibilityScope, targets: d.targetProfessionIds };
    report.data.extraVideos.push(row);
    console.log(`  extra video ${JSON.stringify(row)}`);
  }
  check('I6', 'the extras category holds three videos', extras.length === 3, `${extras.length}`);
  // Every physiotherapy / extra-named materials folder, with its direct counts (names and counts only, never file titles).
  const queue = [null];
  const seenFolders = new Set();
  while (queue.length) {
    const parent = queue.shift();
    const view = await admin.get(`${LIB}/materials${parent ? `?folderId=${encodeURIComponent(parent)}` : ''}`);
    for (const f of view?.folders ?? []) {
      if (seenFolders.has(f.id)) continue;
      seenFolders.add(f.id);
      queue.push(f.id);
      if (/physio|extra/i.test(f.name)) {
        console.log(`  folder ${f.id} "${f.name}" ${f.status} native=${f.native} childFolders=${f.childFolders} files=${f.files} parent=${parent ?? 'root'}`);
      }
    }
  }
  const draftFiles = await admin.get('/v1/admin/materials/files?status=Draft&pageSize=100');
  const draftList = Array.isArray(draftFiles) ? draftFiles : (draftFiles?.items ?? []);
  const byFolder = new Map();
  for (const f of draftList) byFolder.set(f.folderId ?? 'none', (byFolder.get(f.folderId ?? 'none') ?? 0) + 1);
  console.log(`  draft material files by folder: ${JSON.stringify([...byFolder.entries()])}`);
  const folder = await findFolder(admin, EXTRAS_FOLDER);
  if (folder) {
    const tree = await folderTree(admin, folder.id, folder.status);
    report.data.extraFolder = { id: folder.id, status: folder.status, native: folder.native, folders: tree.folders, files: tree.files };
    const draftFiles = tree.files.filter((f) => f.status !== 'Published').length;
    console.log(`  extra materials tree ${JSON.stringify({ id: folder.id, status: folder.status, native: folder.native, folders: tree.folders.length, files: tree.files.length, notPublished: draftFiles })}`);
    check('I7', 'the extra-materials folder (with its sub-folders) holds eight files', tree.files.length === 8, `${tree.files.length}`);
    check('I8', 'the extra-materials folder resolves to the physiotherapy profession', folder.native === true);
  } else {
    check('I7', 'the extra-materials folder exists', false);
  }
}

// ── physio-publish-extras ────────────────────────────────────────────────────────────────────────────────────────
async function publishExtras(admin) {
  const extras = await videosIn(admin, EXTRAS_CATEGORY);
  for (const v of extras) {
    const detail = await admin.get(`/v1/admin/video-library/videos/${v.videoId}`);
    if (detail.status === 'Published' && detail.visibilityScope === SCOPE) {
      check('E1', `video ${v.videoId} is already published in the library`, true);
      continue;
    }
    if (detail.subtestCode !== 'writing' && detail.subtestCode !== 'speaking') {
      check('E1', `video ${v.videoId} has a Writing or Speaking subtest`, false, String(detail.subtestCode));
      continue;
    }
    if (detail.visibilityScope !== SCOPE || !(detail.targetProfessionIds ?? []).includes('physiotherapy')) {
      await admin.patch(`/v1/admin/video-library/videos/${v.videoId}`, { visibilityScope: SCOPE, targetProfessionIds: ['physiotherapy'] });
    }
    const gate = await admin.get(`/v1/admin/video-library/videos/${v.videoId}/publish-gate`);
    if (!gate?.canPublish) {
      check('E1', `video ${v.videoId} passes the publish gate`, false, (gate?.errors ?? []).join(' | ').slice(0, 300));
      continue;
    }
    const result = await admin.post(`/v1/admin/video-library/videos/${v.videoId}/publish`, {}).catch((e) => ({ published: false, errors: [e.message] }));
    check('E1', `video ${v.videoId} published`, result?.published === true, (result?.errors ?? []).join(' | ').slice(0, 300));
  }

  const folder = await findFolder(admin, EXTRAS_FOLDER);
  if (!folder) { check('E2', 'the extra-materials folder exists', false); return; }
  if (!folder.native) { check('E2', 'the extra-materials folder is a Physiotherapy folder (not guessed)', false); return; }
  const tree = await folderTree(admin, folder.id, folder.status);
  for (const f of tree.folders) {
    if (f.status !== 'Published') await admin.put(`/v1/admin/materials/folders/${f.id}`, { status: 'Published' });
  }
  for (const file of tree.files) {
    if (file.status !== 'Published') await admin.put(`/v1/admin/materials/files/${file.id}`, { status: 'Published' });
  }
  const after = await folderTree(admin, folder.id, 'Published');
  const allPublished = after.files.length > 0 && after.files.every((f) => f.status === 'Published') && after.folders.slice(1).every((f) => f.status === 'Published');
  check('E2', 'extra-materials folder, its sub-folders and files are published', allPublished, `${after.files.length} files in ${after.folders.length} folders`);
}

// ── physio-remove-fasttrack ──────────────────────────────────────────────────────────────────────────────────────
/** Owner request (10 Dec 2026): remove the informational Fast-Track crash collection row (0 copied videos) from the library. */
async function removeFastTrack(admin) {
  const collections = await admin.get(`${LIB}/collections`);
  const rows = collections.filter((c) => c.inLibrary && /fast-?track/i.test(c.title) && c.memberVideos === 0);
  check('R1', 'exactly one empty Fast-Track collection row is in the library', rows.length === 1, `${rows.length}`);
  if (rows.length !== 1) return;
  const res = await admin.del(`${LIB}/items?kind=collection&itemId=${encodeURIComponent(rows[0].id)}&includeContents=false`);
  report.data.removed = { id: rows[0].id, result: res };
  const after = await admin.get(`${LIB}/collections`);
  check('R2', 'the row is gone and the 29 copied videos are untouched', !after.some((c) => c.id === rows[0].id && c.inLibrary) && after.reduce((n, c) => n + (c.inLibrary ? c.memberVideos : 0), 0) === 29);
}

// ── physio-verify ────────────────────────────────────────────────────────────────────────────────────────────────
async function learnerSession(email, password, deviceId) {
  const headers = { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web', 'X-OET-Device-Id': deviceId };
  const response = await fetch(`${API_URL}/v1/auth/sign-in`, { method: 'POST', headers, body: JSON.stringify({ email, password, rememberMe: false }) });
  const body = await response.json().catch(() => null);
  if (!response.ok || !body?.accessToken) throw new Error(`learner sign-in HTTP ${response.status} ${body?.code ?? ''}`.trim());
  headers.Authorization = `Bearer ${body.accessToken}`;
  return async function call(method, path) {
    for (let attempt = 0; ; attempt += 1) {
      const result = await fetch(`${API_URL}${path}`, { method, headers });
      if (result.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      return { ok: result.ok, status: result.status, json: await result.json().catch(() => null) };
    }
  };
}

function homeIds(home) {
  const ids = new Set();
  const add = (list) => (list ?? []).forEach((v) => ids.add(v.id));
  add(home?.featured); add(home?.continueWatching); add(home?.uncategorized);
  (home?.categories ?? []).forEach((c) => add(c.videos));
  return ids;
}

async function verify(admin) {
  const userIds = [];
  try {
    const collections = await admin.get(`${LIB}/collections`);
    // The Medicine writing library the brief counts: the four copied collections plus Batch 1 Sessions (a crash collection whose
    // videos carry another scope is not part of the 39).
    const medicineWriting = collections.filter((c) => (c.inLibrary && c.memberVideos > 0 || c.id === BATCH_1) && c.status === 'Published');
    const medicineVideoIds = new Set();
    for (const c of medicineWriting) for (const v of await videosIn(admin, c.id)) if (v.status === 'Published') medicineVideoIds.add(v.videoId);
    const members = new Set(await libraryVideoIds(admin, 'member'));
    const native = new Set(await libraryVideoIds(admin, 'native'));
    const batch1 = (await videosIn(admin, BATCH_1)).filter((v) => v.status === 'Published').map((v) => v.videoId);
    check('V0', 'the brief\'s numbers: 39 Medicine writing videos, 10 in Batch 1, 29 copied',
      medicineVideoIds.size === 39 && batch1.length === 10 && members.size === 29,
      `medicine ${medicineVideoIds.size}, batch1 ${batch1.length}, copied ${members.size}`);

    const make = async (plan, profession, label) => {
      const password = `Qa-${randomBytes(18).toString('base64url')}`;
      console.log(`::add-mask::${password}`);
      const email = syntheticEmail(RUN_KEY, label);
      const { userId } = await api.createLearner(admin, { email, name: `WQA physio library ${label} ${RUN_KEY}`, professionId: profession, password });
      userIds.push(userId);
      await admin.post(`/v1/admin/users/${userId}/access/packages`, {
        planCode: plan, makePrimary: true, grantIncludedCredits: false, overrideProfessionMismatch: false, examMode: 'computer',
        reason: 'Owner Physiotherapy library acceptance check (disposable account)',
      });
      const call = await learnerSession(email, password, deriveDeviceId(`${RUN_KEY}:${label}`));
      return { userId, call, home: async () => homeIds(await admin.get(`/v1/admin/users/${userId}/access/videos`)) };
    };

    const physio = await make('full-physiotherapy', 'physiotherapy', 'physio');
    const med1 = await make('full-practice-medicine', 'medicine', 'med1');
    const med2 = await make('ultimate-medicine', 'medicine', 'med2');

    const physioHome = await physio.home();
    const copiedSeen = [...members].filter((id) => physioHome.has(id)).length;
    check('P1', 'full-physiotherapy sees all 29 copied Medicine writing videos', copiedSeen === members.size, `${copiedSeen}/${members.size}`);
    check('P2', 'full-physiotherapy sees none of Batch 1', batch1.every((id) => !physioHome.has(id)));
    const nativeSeen = [...native].filter((id) => physioHome.has(id)).length;
    const nativePublished = (await admin.get(LIB)).counts.nativeVideosPublished;
    check('P3', 'full-physiotherapy sees every published physiotherapy-native video', nativeSeen === nativePublished, `${nativeSeen}/${nativePublished}`);
    if (batch1.length) {
      const direct = await physio.call('GET', `/v1/video-library/videos/${batch1[0]}`);
      check('P4', 'a Batch 1 direct URL answers 404 for full-physiotherapy', direct.status === 404, `HTTP ${direct.status}`);
    }
    const mixed = [...physioHome].filter((id) => medicineVideoIds.has(id) && !members.has(id));
    check('P5', 'no uncopied Medicine video reaches full-physiotherapy', mixed.length === 0, `${mixed.length} leaked`);

    for (const [label, m] of [['full-practice-medicine', med1], ['ultimate-medicine', med2]]) {
      const home = await m.home();
      const seen = [...medicineVideoIds].filter((id) => home.has(id)).length;
      check('M1', `${label} sees all 39 Medicine writing videos, workshops included`, seen === medicineVideoIds.size, `${seen}/${medicineVideoIds.size}`);
      const leaked = [...native].filter((id) => home.has(id));
      check('M2', `${label} sees no physiotherapy-native video`, leaked.length === 0, `${leaked.length} leaked`);
    }

    // Add then remove one Medicine video (a Batch 1 video, so the toggle is visible) with no code change.
    if (batch1.length) {
      const target = batch1[0];
      try {
        await admin.post(`${LIB}/items`, { kind: 'video', itemId: target });
        check('T1', 'an added Medicine video appears for full-physiotherapy', (await physio.home()).has(target));
        check('T2', 'the same video is still there for Medicine', (await med1.home()).has(target));
      } finally {
        await admin.del(`${LIB}/items?kind=video&itemId=${encodeURIComponent(target)}`).catch((e) => report.cleanup.push(`VIDEO NOT REMOVED ${target}: ${e.message}`));
      }
      check('T3', 'removing it takes it away from full-physiotherapy again', !(await physio.home()).has(target));
      const direct = await physio.call('GET', `/v1/video-library/videos/${target}`);
      check('T4', 'its direct URL answers 404 for full-physiotherapy again', direct.status === 404, `HTTP ${direct.status}`);
      check('T5', 'Medicine still sees it', (await med2.home()).has(target));
    }
  } finally {
    for (const id of userIds) {
      await admin.post(`/v1/admin/users/${id}/delete`, { reason: `Physiotherapy library check ${RUN_KEY} cleanup` })
        .then(() => report.cleanup.push('disposable learner purged'))
        .catch((e) => report.cleanup.push(`LEARNER NOT PURGED ${id}: ${e.message}`));
    }
  }
}

export async function main() {
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  try {
    if (PHASES.has('physio-inspect')) await inspect(admin);
    if (PHASES.has('physio-publish-extras')) await publishExtras(admin);
    if (PHASES.has('physio-verify')) await verify(admin);
    if (PHASES.has('physio-remove-fasttrack')) await removeFastTrack(admin);
  } finally {
    const failed = report.checks.filter((c) => !c.pass);
    report.summary = { total: report.checks.length, failed: failed.length };
    writeFileSync('physio-library-check-results.json', JSON.stringify(report, null, 2));
    console.log(`\n${report.checks.length - failed.length}/${report.checks.length} passed; cleanup: ${report.cleanup.join('; ') || 'none'}`);
    if (failed.length || report.cleanup.some((c) => /NOT /.test(c))) process.exitCode = 1;
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main().catch((error) => {
    console.error(`ABORTED: ${error.message}`);
    process.exitCode = 1;
  });
}
