#!/usr/bin/env node
// Owner-approved one-off (29 Nov 2026, "Yes, clear them"): removes the personal Videos and Materials selection that
// hides G9 content on ONE G9 candidate, through the audited admin endpoint (the candidate gets the usual access-update
// e-mail). It finds the candidate itself and changes nothing unless exactly one G9 candidate has such a selection.
// Modules, Recall sets, dates and packages are not touched. No id, name or e-mail is printed.
//   node scripts/qa/nursing-g9-clear-selection.mjs
import * as api from './writing-prod-qa/api.mjs';

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });

// The error text of a failed call would carry the candidate's id in its path: report the status only.
async function patiently(call) {
  for (let attempt = 0; ; attempt += 1) {
    try {
      return await call();
    } catch (error) {
      if (error.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      throw new Error(`admin API HTTP ${error.status ?? '?'} (${error.code ?? 'request_failed'})`);
    }
  }
}

const selected = (access) => access.videoIds.length + access.materialFolderIds.length > 0;
const packagesOf = (access) => JSON.stringify(access.subscriptions.map((s) => [s.id, s.planCode, s.status, s.expiresAt]).sort());
const switchesOf = (access) => JSON.stringify([access.moduleOverrides, [...access.recallSetCodes].sort(), access.accessExpiresAt]);

async function main() {
  const userIds = new Set();
  for (let page = 1; ; page += 1) {
    const list = await patiently(() => admin.get(`/v1/admin/billing/subscriptions?status=active&search=full-nursing-g9&page=${page}&pageSize=50`));
    for (const item of list.items) if (item.planId === 'full-nursing-g9') userIds.add(item.userId);
    if (!list.items.length || page * list.pageSize >= list.total) break;
  }

  const affected = [];
  for (const userId of userIds) {
    const access = await patiently(() => admin.get(`/v1/admin/users/${userId}/access`));
    if (selected(access)) affected.push({ userId, access });
  }
  console.log(`G9 candidates: ${userIds.size}; with a personal Videos or Materials selection: ${affected.length}`);
  if (affected.length !== 1) throw new Error('expected exactly one affected candidate: nothing was changed');

  const [{ userId, access: before }] = affected;
  console.log(`before: ${before.videoIds.length} selected videos, ${before.materialFolderIds.length} selected folders`);
  await patiently(() => admin.put(`/v1/admin/users/${userId}/access/scope`, {
    modules: null, materialFolderIds: [], recallSetCodes: null, accessExpiresAt: null, clearAccessExpiry: false, videoIds: [],
  }));

  const after = await patiently(() => admin.get(`/v1/admin/users/${userId}/access`));
  const home = await patiently(() => admin.get(`/v1/admin/users/${userId}/access/videos`));
  const videos = new Map();
  for (const list of [home.featured, home.continueWatching, home.uncategorized, ...home.categories.map((c) => c.videos)]) {
    for (const video of list ?? []) videos.set(video.id, String(video.subtestCode ?? '').toLowerCase());
  }
  const count = (...skills) => [...videos.values()].filter((s) => skills.includes(s)).length;
  const folders = home.categories.filter((c) => /nursing g9/i.test(c.title)).length;
  console.log(`after: ${after.videoIds.length} selected videos, ${after.materialFolderIds.length} selected folders`);
  console.log(`Videos page now: ${videos.size} videos (listening ${count('listening')}, reading ${count('reading')}, `
    + `basic english ${count('basic-english')}, writing/speaking ${count('writing', 'speaking')}), G9 folders ${folders}`);

  const ok = !selected(after) && packagesOf(after) === packagesOf(before) && switchesOf(after) === switchesOf(before);
  console.log(ok ? 'PASS  selection cleared; packages, modules, Recall sets and dates unchanged' : 'FAIL  unexpected state after the change');
  if (!ok) process.exit(1);
}

main().catch((error) => { console.error('Nursing G9 clear-selection stopped:', error.message); process.exit(1); });
