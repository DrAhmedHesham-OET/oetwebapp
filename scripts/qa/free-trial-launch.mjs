#!/usr/bin/env node
// Owner brief 9 Dec 2026, "One-Time Free Trial: Final implementation and immediate launch instructions", release checklist.
// Manual dispatch only (phases `free-trial-*` of the report-30nov-qa workflow, stored admin login), never a trigger.
//   free-trial-inspect  READ-ONLY readiness evidence: control state, 600 / 100-100-200-200 / 6-6-4-4 configuration, every limit and
//                       cap OFF, the readiness checks (including the honest IP-key state), the weekly campaign, the catalogue
//                       by profession and skill, the 84-vs-158 reconciliation numbers, and the server self-check (writes nothing).
//   free-trial-policy   saves the Strict eligibility policy as a NEW version with a reason (the brief's step 1). It is a no-op
//                       when Strict is already the saved preset. It never switches the trial, a limit or a cap on.
//   free-trial-shortlist  READ-ONLY: proposes the free-practice catalogue (6 / 6 / 4 / 4 per profession) from the published, candidate-visible
//                       papers, Writing tasks and Speaking cards, flags titles that look premium (Tutor Book, Recalls, Mock, Premium) and
//                       writes the proposal ENCRYPTED for the dispatcher (QA_EVIDENCE_PUBLIC_KEY), because it carries content titles.
//                       It adds and approves nothing: the owner decides what is offered.
//   free-trial-catalogue  WRITES the catalogue the owner approved in chat on 10 Dec 2026 ("Use the shortlist"): adds each id of the temporary secret
//                       QA_TRIAL_CATALOGUE (skill, profession, content id) to the Free Practice Centre as active + quality-approved through the audited
//                       admin endpoint, skips items already there, then reads the catalogue back and checks it. It never switches the trial on.
//   free-trial-matrix   READ-ONLY (hand-off 11 Dec 2026, sections 02/03): one disposable learner per OET profession (12) reads its own status and Free Practice
//                       catalogue before any claim (no claim, no wallet, no spend), compared with the admin catalogue; purged afterwards. Veterinary Writing is
//                       expected to fail until its tasks exist.
//   free-trial-evidence READ-ONLY: control state, wallets granted, unique users, attempts and credits by skill, counted spend, the redacted failed-claim reasons
//                       (claim_check_*) and API readiness; no learner is created.
//   free-trial-diagnose        READ-ONLY (closeout 11 Dec 2026): what Cloudflare really answers for the saved Turnstile secret, every recorded failed claim
//                              check with the provider's own codes, the effective switches. free-trial-speaking-audit: READ-ONLY, the 3 Speaking cards of
//                              each of the 12 professions judged on tag AND candidate role. free-trial-claim-off: switches ONLY the claim challenge
//                              (security.turnstile_trial_claim) OFF after the gates pass, proves the explicit-claim invariant on disposable fixtures and puts
//                              it back on any failed core control; free-trial-claim-on: the reversal.
//   free-trial-route           PAID (owner in chat, 12 Dec 2026, "Approve AI spend"; needs confirm_paid=yes, cap QA_MAX_USD default 3): one disposable learner claims 600,
//                              starts Listening, Reading, Writing (one real letter, assessed) and a Speaking card reveal (600 to 0), then a fifth start is refused.
// Except the phases named claim-off / claim-on above, this script never turns the trial on, never changes a limit, cap or switch, and calls no AI provider.
// It prints counts, ids and statuses only: no e-mail address, token, learner name or letter text.
import { createCipheriv, publicEncrypt, randomBytes, constants } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const PHASES = new Set((process.env.QA_PHASES || '').split(',').map((s) => s.trim()).filter(Boolean));
const BASE = '/v1/admin/free-practice/trial';
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, commit: process.env.GITHUB_SHA, phases: [...PHASES], checks: [], data: {}, cleanup: [] };

function check(ref, name, status, detail = '') {
  const value = typeof status === 'boolean' ? (status ? 'PASS' : 'FAIL') : status;
  report.checks.push({ ref, name, status: value, detail });
  console.log(`${value}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}
const safe = (error) => String(error?.message ?? error).replace(/[\w.+-]+@[\w.-]+/g, '[email]').slice(0, 300);
const SKILLS = ['listening', 'reading', 'writing', 'speaking'];

async function inspect(admin) {
  const overview = await admin.get(BASE);
  report.data.overview = {
    master: overview.master, mode: overview.mode, effectiveMode: overview.effectiveMode, live: overview.live,
    policy: overview.policy, counts: overview.counts, weeklyCampaign: overview.weeklyCampaign,
  };
  // Live since 10 Dec 2026 (owner launch): the state is reported, it is no longer expected to be OFF.
  check('R1', 'the trial control state', 'INFO',
    `master ${overview.master}, mode ${overview.mode}, effective ${overview.effectiveMode}`);
  check('R2', 'allocation is 600 credits', overview.config.allocation === 600, String(overview.config.allocation));
  const costs = overview.config.costs;
  check('R3', 'costs are Listening 100, Reading 100, Writing 200, Speaking 200',
    costs.listening === 100 && costs.reading === 100 && costs.writing === 200 && costs.speaking === 200, JSON.stringify(costs));
  const max = overview.config.catalogMax;
  check('R4', 'catalogue size per profession is 3 for each skill (owner confirmation 10 Dec 2026)',
    max.listening === 3 && max.reading === 3 && max.writing === 3 && max.speaking === 3, JSON.stringify(max));
  check('R5', 'verified email, disposable-mail block, device review and VPN restriction are switched on',
    overview.config.requireVerifiedEmail && overview.config.blockDisposableEmail && overview.config.deviceReview && overview.config.vpnRestriction,
    JSON.stringify({ email: overview.config.requireVerifiedEmail, disposable: overview.config.blockDisposableEmail, device: overview.config.deviceReview, vpn: overview.config.vpnRestriction }));
  check('R6', 'upgrade destination is /subscriptions', String(overview.config.upgradeUrl ?? '').includes('/subscriptions'), String(overview.config.upgradeUrl));
  const weekly = overview.weeklyCampaign;
  check('R7', 'no weekly campaign is active (they stay paused while the trial is the offer)', !weekly || weekly.state !== 'active',
    weekly ? `${weekly.name}: ${weekly.state}` : 'none');

  const costsView = await admin.get(`${BASE}/costs`);
  report.data.costs = { switches: costsView.switches, periods: costsView.periods.map((p) => ({ scope: p.scope, usageLimitsEnabled: p.usageLimitsEnabled, capEnabled: p.capEnabled, capUsd: p.capUsd })), timeZone: costsView.timeZone };
  console.log(`INFO  SPEND counted trial cost by period: ${JSON.stringify(costsView.periods.map((p) => ({ scope: p.scope, countedUsd: p.countedUsd, bySkill: (p.skills ?? p.bySkill ?? []).map?.((k) => ({ skill: k.skill, counted: k.countedUsd, estimated: k.estimatedUsd, actual: k.actualUsd })) })))}`);
  const everyOff = costsView.periods.every((p) => !p.usageLimitsEnabled && !p.capEnabled);
  check('C1', 'daily and monthly usage limits and spend caps are all OFF', everyOff, costsView.periods.map((p) => `${p.scope}: limits ${p.usageLimitsEnabled ? 'ON' : 'off'}, cap ${p.capEnabled ? 'ON' : 'off'}`).join('; '));
  const sw = costsView.switches;
  check('C2', 'new grants, redemption and all four skills are on', sw.grants && sw.redemption && SKILLS.every((s) => sw.skills[s]), JSON.stringify(sw));
  check('C3', 'limit time zone is Africa/Cairo', costsView.timeZone === 'Africa/Cairo', costsView.timeZone);
  const est = costsView.estimates;
  check('C4', 'cost estimates are about $0.01 Listening, $0.01 Reading, $0.69 Writing, $0.42 Speaking',
    est.listening === 0.01 && est.reading === 0.01 && est.writing === 0.69 && est.speaking === 0.42, JSON.stringify(est));

  const readiness = await admin.get(`${BASE}/readiness`);
  report.data.readiness = readiness.checks.map((c) => ({ key: c.key, status: c.status }));
  for (const c of readiness.checks) check(`RD-${c.key}`, c.label, c.status === 'pass' ? 'PASS' : c.status === 'block' ? 'FAIL' : c.status.toUpperCase(), c.detail);
  check('RD', `launch readiness: ${readiness.canActivate ? 'the control would accept the switch-on' : 'the control would refuse the switch-on'}`, readiness.canActivate ? 'PASS' : 'INFO');

  const policy = await admin.get(`${BASE}/policy`);
  report.data.policy = { saved: policy.saved, version: policy.version, preset: policy.preset, history: policy.history.map((h) => ({ version: h.version, preset: h.preset })) };
  check('P1', 'a policy is saved and it is the Strict preset', policy.saved === true && policy.preset === 'strict', `saved ${policy.saved}, version ${policy.version}, preset ${policy.preset}`);

  const content = await admin.get(`${BASE}/content`);
  const usable = (content.items ?? []).filter((i) => i.active && i.qualityApproved && i.published);
  const bySkill = Object.fromEntries(SKILLS.map((s) => [s, usable.filter((i) => i.skill === s).length]));
  const professions = [...new Set(usable.map((i) => i.professionId))].sort();
  const matrix = {};
  for (const prof of professions) matrix[prof] = Object.fromEntries(SKILLS.map((s) => [s, usable.filter((i) => i.professionId === prof && i.skill === s).length]));
  report.data.catalogue = { totalItems: (content.items ?? []).length, usable: usable.length, bySkill, matrix };
  check('K1', 'approved, active and published free-practice items exist in all four skills', SKILLS.every((s) => bySkill[s] > 0), JSON.stringify(bySkill));
  console.log(`INFO  K2 usable items per profession (listening/reading/writing/speaking): ${professions.map((p) => `${p}=${SKILLS.map((s) => matrix[p][s]).join('/')}`).join(' ') || 'none'}`);

  const reconciliation = await admin.get(`${BASE}/reconciliation`);
  report.data.reconciliation = reconciliation;
  console.log(`INFO  W1 weekly reconciliation: enrolled ${reconciliation.enrolledAccounts}, used ${reconciliation.usedFreePractice}, never used ${reconciliation.unusedEnrolments} `
    + `(no paid access ${reconciliation.unusedEnrolmentsQualifying}, with paid access ${reconciliation.unusedEnrolmentsWithPaidAccess}), open weekly windows ${reconciliation.openWeeklyWindows}`);

  const self = await admin.post(`${BASE}/self-check`);
  report.data.selfCheck = { passed: self.passed, failed: self.failed };
  for (const row of self.rows.filter((r) => !r.passed)) check(`SC-${row.id}`, row.scenario, 'FAIL', row.detail);
  check('SC', `server self-check: ${self.passed} passed, ${self.failed} failed`, self.failed === 0);

  const device = await admin.get(`${BASE}/device-protection`);
  report.data.deviceProtection = { keys: Object.keys(device ?? {}) };
  console.log('INFO  D1 device-protection report read');
}

async function savePolicy(admin) {
  const state = await admin.get(`${BASE}/policy`);
  if (state.saved && state.preset === 'strict') {
    check('S1', `the Strict policy is already the saved version (${state.version}); nothing changed`, true);
    return;
  }
  const strict = (state.presets ?? []).find((p) => p.key === 'strict');
  if (!strict) { check('S1', 'the Strict preset is available', false); return; }
  const preview = await admin.post(`${BASE}/policy/preview`, { policy: strict.policy });
  report.data.strictPreview = preview.counts;
  console.log(`INFO  S0 Strict preview: eligible ${preview.counts.eligible} (existing ${preview.counts.eligibleExisting}, new ${preview.counts.eligibleNew}), excluded ${preview.counts.excluded}, `
    + `live paid ${preview.counts.livePaid}, past paid ${preview.counts.pastPaidOnly}, weekly used ${preview.counts.weeklyUsed}`);
  const reason = `Owner brief 9 Dec 2026: keep the Strict policy for launch (exclude current and former paid holders, prior weekly-credit users and confirmed duplicates). Saved by the harness run ${RUN_KEY}; the trial stays off.`;
  const saved = await admin.put(`${BASE}/policy`, { policy: strict.policy, preset: 'strict', reason, confirm: true });
  const after = await admin.get(`${BASE}/policy`);
  report.data.savedPolicy = { version: after.version, preset: after.preset };
  check('S1', 'the Strict policy is saved as a new numbered version with a reason', after.saved === true && after.preset === 'strict' && after.version > state.version,
    `version ${state.version} -> ${after.version} (${saved?.version ?? after.version})`);
  const overview = await admin.get(BASE);
  check('S2', 'saving the policy left the trial OFF', overview.live === false && overview.master === false);
}

const PREMIUM = /tutors*book|recall|mock|premium|ultimate|crash|samples*answer|models*answer/i;
const LIMITS = { listening: 6, reading: 6, writing: 4, speaking: 4 };
const naturalOrder = (a, b) => String(a.title).localeCompare(String(b.title), 'en', { numeric: true, sensitivity: 'base' });

async function listPapers(admin, subtest) {
  const rows = [];
  for (let page = 1; page <= 20; page += 1) {
    const batch = await admin.get(`/v1/admin/papers?subtest=${subtest}&status=Published&page=${page}&pageSize=100`);
    const items = Array.isArray(batch) ? batch : [];
    rows.push(...items);
    if (items.length < 100) break;
  }
  return rows;
}

async function shortlist(admin) {
  const professionsPayload = await (await fetch(`${API_URL}/v1/professions/catalog`)).json().catch(() => ({}));
  const professions = (professionsPayload?.professions ?? []).filter((p) => p && p.status !== 'archived' && p.isActive !== false).map((p) => ({ id: p.id, label: p.label ?? p.name ?? p.id }));
  const proposal = { generatedAt: new Date().toISOString(), limits: LIMITS, professions: professions.map((p) => p.id), listening: null, reading: null, writing: {}, speaking: {} };

  for (const skill of ['listening', 'reading']) {
    const papers = (await listPapers(admin, skill)).filter((p) => p.candidateVisible === true);
    const clean = papers.filter((p) => !PREMIUM.test(`${p.title} ${p.tagsCsv ?? ''}`)).sort(naturalOrder);
    const forAll = clean.filter((p) => p.appliesToAllProfessions === true || p.professionId == null);
    proposal[skill] = {
      published: papers.length,
      premiumLooking: papers.length - clean.length,
      appliesToAll: forAll.length,
      proposed: forAll.slice(0, LIMITS[skill]).map((p) => ({ id: p.id, title: p.title, professionId: 'all', difficulty: p.difficulty ?? null })),
      alternates: forAll.slice(LIMITS[skill], LIMITS[skill] + 6).map((p) => ({ id: p.id, title: p.title })),
      professionSpecific: Object.fromEntries(professions.map((p) => [p.id, clean.filter((x) => x.appliesToAllProfessions !== true && x.professionId === p.id).length])),
    };
    check(`H-${skill}`, `${skill}: ${papers.length} published candidate-visible papers; ${forAll.length} apply to every profession and look non-premium`, forAll.length >= LIMITS[skill], `premium-looking ${papers.length - clean.length}`);
  }

  for (const skill of ['writing', 'speaking']) {
    for (const p of professions) {
      const found = await admin.get(`${BASE}/content/search?skill=${skill}&professionId=${encodeURIComponent(p.id)}&q=`);
      const rows = (Array.isArray(found) ? found : []).filter((r) => !PREMIUM.test(r.title)).sort(naturalOrder);
      proposal[skill][p.id] = { seen: rows.length, proposed: rows.slice(0, LIMITS[skill]).map((r) => ({ id: r.contentId, title: r.title })), alternates: rows.slice(LIMITS[skill], LIMITS[skill] + 4).map((r) => ({ id: r.contentId, title: r.title })) };
      console.log(`INFO  H-${skill}-${p.id} ${rows.length} published (first 40 seen), ${Math.min(rows.length, LIMITS[skill])} proposed`);
    }
  }

  const key = randomBytes(32);
  const iv = randomBytes(12);
  const cipher = createCipheriv('aes-256-gcm', key, iv);
  const data = Buffer.concat([cipher.update(JSON.stringify(proposal), 'utf8'), cipher.final()]);
  const publicKey = Buffer.from(process.env.QA_EVIDENCE_PUBLIC_KEY ?? '', 'base64').toString('utf8');
  const wrapped = publicEncrypt({ key: publicKey, padding: constants.RSA_PKCS1_OAEP_PADDING, oaepHash: 'sha256' }, key);
  writeFileSync('report-30nov-evidence.enc.json', JSON.stringify({ key: wrapped.toString('base64'), iv: iv.toString('base64'), tag: cipher.getAuthTag().toString('base64'), data: data.toString('base64') }));
  check('H-ENC', 'the proposal was encrypted for the dispatcher (no titles in this log)', true);
}

async function populateCatalogue(admin) {
  const wanted = JSON.parse(process.env.QA_TRIAL_CATALOGUE || '[]');
  check('CT0', 'the temporary catalogue list is present', Array.isArray(wanted) && wanted.length > 0, `${wanted.length} items`);
  if (!wanted.length) return;
  const before = await admin.get(BASE);
  check('CT1', 'the trial is OFF before the catalogue is written', before.live === false && before.master === false);

  let added = 0; let existing = 0; const failed = [];
  for (const w of wanted) {
    try {
      await admin.post(`${BASE}/content`, { skill: w.skill, professionId: w.professionId, contentId: w.contentId, approve: true });
      added += 1;
    } catch (error) {
      if (error?.status === 409 && /exists/i.test(String(error?.code ?? error?.message ?? ''))) existing += 1;
      else failed.push(`${w.skill}/${w.professionId}/${String(w.contentId).slice(0, 8)}: ${safe(error)}`);
    }
  }
  check('CT2', 'every listed item was added or was already in the catalogue', failed.length === 0, `added ${added}, already there ${existing}, failed ${failed.length}${failed.length ? ` (${failed.slice(0, 5).join('; ')})` : ''}`);

  const listed = await admin.get(`${BASE}/content`);
  const items = listed.items ?? [];
  const usable = items.filter((i) => i.active && i.qualityApproved && i.published);
  const bySkill = Object.fromEntries(SKILLS.map((s) => [s, usable.filter((i) => i.skill === s).length]));
  report.data.catalogue = { total: items.length, usable: usable.length, bySkill };
  const wantedKeys = new Set(wanted.map((w) => `${w.skill}|${w.professionId}|${w.contentId}`));
  const missing = [...wantedKeys].filter((k) => !usable.some((i) => `${i.skill}|${i.professionId}|${i.contentId}` === k));
  check('CT3', 'every listed item is now active, approved and published in the catalogue', missing.length === 0, `usable ${usable.length} of ${items.length}; missing ${missing.length}; by skill ${JSON.stringify(bySkill)}`);
  const perGroup = {};
  for (const i of usable) { const k = `${i.skill}/${i.professionId}`; perGroup[k] = (perGroup[k] ?? 0) + 1; }
  const overCap = Object.entries(perGroup).filter(([k, n]) => n > (listed.limits?.[k.split('/')[0]] ?? 99));
  check('CT4', 'no skill and profession holds more than its limit', overCap.length === 0, overCap.map(([k, n]) => `${k}=${n}`).join(', '));
  console.log(`INFO  CT5 groups: ${Object.entries(perGroup).map(([k, n]) => `${k}=${n}`).join(' ')}`);
  const after = await admin.get(BASE);
  check('CT6', 'writing the catalogue left the trial OFF', after.live === false && after.master === false);
  const readiness = await admin.get(`${BASE}/readiness`);
  for (const c of readiness.checks.filter((x) => String(x.key).startsWith('content_'))) check(`RD-${c.key}`, c.label, c.status === 'pass' ? 'PASS' : c.status === 'block' ? 'FAIL' : c.status.toUpperCase(), c.detail);
}

// Owner brief 10 Dec 2026 (3 / 3 / 3 / 3). READ-ONLY report of what the catalogue holds per skill and profession plus the first published papers of
// the library (by the order the admin search returns them), so the first three Listening tests and first three Atlas Reading tests can be chosen
// from real library order. Prints ids, sort orders and paper titles only.
async function catalogueReport(admin) {
  const listed = await admin.get(`${BASE}/content`);
  const items = listed.items ?? [];
  console.log(`INFO  CR1 catalogue limits ${JSON.stringify(listed.limits)}; ${items.length} rows`);
  for (const skill of ['listening', 'reading']) {
    const rows = items.filter((i) => i.skill === skill).sort((a, b) => a.sortOrder - b.sortOrder);
    console.log(`INFO  CR2 ${skill} catalogue rows (sort, active, approved, published, id, title): ` + rows.map((r) => `[${r.sortOrder}|${r.active ? 'A' : 'x'}${r.qualityApproved ? 'Q' : '-'}${r.published ? 'P' : '-'}|${String(r.id).slice(0, 10)}|${r.title}]`).join(' '));
    const found = await admin.get(`${BASE}/content/search?skill=${skill}&professionId=all`);
    const list = (found.items ?? found ?? []).slice?.(0, 14) ?? [];
    console.log(`INFO  CR3 ${skill} library (first 14 returned): ` + list.map((p) => `[${String(p.contentId ?? p.id).slice(0, 10)}|${p.title}|${p.alreadyAdded ? 'in' : 'out'}]`).join(' '));
  }
  for (const skill of ['writing', 'speaking']) {
    const rows = items.filter((i) => i.skill === skill && i.active && i.qualityApproved);
    const by = {};
    for (const r of rows) (by[r.professionId] ??= []).push(`${r.sortOrder}:${String(r.id).slice(0, 8)}`);
    console.log(`INFO  CR4 ${skill} per profession: ` + Object.entries(by).map(([p, v]) => `${p}=${v.length}(${v.join(',')})`).join(' '));
  }
  const professions = await admin.get('/v1/professions').catch(() => null);
  if (professions) console.log('INFO  CR5 professions: ' + JSON.stringify((professions.items ?? professions).map?.((p) => p.id ?? p.code) ?? professions).slice(0, 600));
}

// Owner brief 10 Dec 2026, section 3 (3 / 3 / 3 / 3): the first three Listening tests, the first three Atlas Reading tests, and three Writing and three
// Speaking items per OET profession. Applies through the audited admin content endpoints; deactivates (never deletes) the rows it leaves out so
// history stays; never switches the trial on. Reads the library order from the admin search, keeps the chosen rows in sort order 1, 2, 3.
async function catalogue3333(admin) {
  const before = await admin.get(BASE);
  check('C3-0', 'the trial is OFF before the catalogue is trimmed', before.live === false && before.master === false);
  let listed = await admin.get(`${BASE}/content`);
  let items = listed.items ?? [];
  const patch = (id, body) => admin.patch(`${BASE}/content/${encodeURIComponent(id)}`, body);
  const failed = [];

  // Listening: Atlas "Listening Sample Test 1, 2, 3".
  const keepL = (i) => /Listening Sample Test (1|2|3)$/i.test(i.title);
  // Reading: "Atlas Practice Series 1 / 02 / 03" (add Atlas 03 from the library if it is not in the catalogue yet).
  const atlasNo = (t) => { const m = /Atlas Practice Series 0?(\d+)\b/i.exec(t); return m ? Number(m[1]) : null; };
  const readingKept = items.filter((i) => i.skill === 'reading' && [1, 2, 3].includes(atlasNo(i.title)));
  const have = new Set(readingKept.map((i) => atlasNo(i.title)));
  for (const n of [1, 2, 3].filter((x) => !have.has(x))) {
    const found = await admin.get(`${BASE}/content/search?skill=reading&professionId=all&q=${encodeURIComponent(`Atlas Practice Series ${String(n).padStart(2, '0')}`)}`);
    const hit = (found.items ?? found ?? []).find((p) => atlasNo(p.title) === n);
    if (!hit) { failed.push(`atlas ${n} not found in the library`); continue; }
    try { await admin.post(`${BASE}/content`, { skill: 'reading', professionId: 'all', contentId: hit.contentId, approve: true }); }
    catch (error) { failed.push(`add atlas ${n}: ${safe(error)}`); }
  }
  listed = await admin.get(`${BASE}/content`); items = listed.items ?? [];

  const plan = []; // [row, active, sortOrder]
  for (const skill of ['listening', 'reading']) {
    const rows = items.filter((i) => i.skill === skill);
    const kept = rows.filter((i) => (skill === 'listening' ? keepL(i) : [1, 2, 3].includes(atlasNo(i.title))))
      .sort((a, b) => (skill === 'reading' ? atlasNo(a.title) - atlasNo(b.title) : a.title.localeCompare(b.title, 'en', { numeric: true })));
    kept.forEach((r, k) => plan.push([r, true, k + 1]));
    rows.filter((r) => !kept.includes(r)).forEach((r) => plan.push([r, false, r.sortOrder]));
  }
  for (const skill of ['writing', 'speaking']) {
    const byProfession = {};
    for (const r of items.filter((i) => i.skill === skill)) (byProfession[r.professionId] ??= []).push(r);
    for (const rows of Object.values(byProfession)) {
      rows.sort((a, b) => a.sortOrder - b.sortOrder);
      const act = rows.filter((r) => r.active && r.qualityApproved);
      act.forEach((r, k) => plan.push([r, k < 3, k < 3 ? k + 1 : r.sortOrder]));
    }
  }
  let changed = 0;
  for (const [row, active, sortOrder] of plan) {
    if (row.active === active && row.sortOrder === sortOrder && (active ? row.qualityApproved : true)) continue;
    try { await patch(row.id, { active, sortOrder, ...(active ? { qualityApproved: true } : {}) }); changed += 1; }
    catch (error) { failed.push(`${row.skill}/${row.professionId}/${String(row.id).slice(0, 10)}: ${safe(error)}`); }
  }
  check('C3-1', 'every change was applied', failed.length === 0, `changed ${changed} row(s); failed ${failed.length}${failed.length ? ` (${failed.slice(0, 6).join('; ')})` : ''}`);

  listed = await admin.get(`${BASE}/content`); items = listed.items ?? [];
  const usable = items.filter((i) => i.active && i.qualityApproved && i.published);
  const perGroup = {};
  for (const i of usable) { const k = `${i.skill}/${i.professionId}`; perGroup[k] = (perGroup[k] ?? 0) + 1; }
  check('C3-2', 'Listening has exactly 3 and Reading exactly 3 usable items (profession "all")', perGroup['listening/all'] === 3 && perGroup['reading/all'] === 3, `listening ${perGroup['listening/all']}, reading ${perGroup['reading/all']}`);
  const over = Object.entries(perGroup).filter(([, n]) => n > 3);
  check('C3-3', 'no skill and profession holds more than 3', over.length === 0, over.map(([k, n]) => `${k}=${n}`).join(', '));
  const profs = ['medicine', 'nursing', 'dentistry', 'pharmacy', 'physiotherapy', 'veterinary', 'dietetics', 'occupational-therapy', 'optometry', 'podiatry', 'radiography', 'speech-pathology'];
  for (const skill of ['writing', 'speaking']) {
    const gaps = profs.filter((p) => (perGroup[`${skill}/${p}`] ?? 0) < 3);
    check(`C3-${skill}`, `${skill}: every one of the 12 OET professions has 3 usable items`, gaps.length === 0, gaps.length ? `gaps: ${gaps.map((g) => `${g}=${perGroup[`${skill}/${g}`] ?? 0}`).join(', ')}` : '12 of 12');
  }
  console.log('INFO  C3-4 chosen Listening/Reading: ' + usable.filter((i) => ['listening', 'reading'].includes(i.skill)).sort((a, b) => a.skill.localeCompare(b.skill) || a.sortOrder - b.sortOrder).map((i) => `[${i.skill} ${i.sortOrder} ${String(i.contentId).slice(0, 10)} ${i.title}]`).join(' '));
  const after = await admin.get(BASE);
  check('C3-5', 'trimming the catalogue left the trial OFF', after.live === false && after.master === false);
}

export async function main() {
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  try {
    if (PHASES.has('free-trial-inspect')) await inspect(admin);
    if (PHASES.has('free-trial-policy')) await savePolicy(admin);
    if (PHASES.has('free-trial-shortlist')) await shortlist(admin);
    if (PHASES.has('free-trial-catalogue')) await populateCatalogue(admin);
    if (PHASES.has('free-trial-catalogue-report')) await catalogueReport(admin);
    if (PHASES.has('free-trial-catalogue-3333')) await catalogue3333(admin);
    // Owner brief 10 Dec 2026 (final launch confirmation): security acceptance, QA window, matrix, activation, emergency pause.
    const wantsAcceptance = ['security', 'window', 'accept', 'activate', 'pause', 'matrix', 'evidence', 'diagnose', 'speaking-audit', 'claim-off', 'claim-on', 'route', 'profession-sync', 'resume'].some((p) => PHASES.has(`free-trial-${p}`));
    if (wantsAcceptance) {
      const { createAcceptance } = await import('./free-trial-acceptance.mjs');
      const acceptance = createAcceptance({ report, check });
      try {
        if (PHASES.has('free-trial-security')) await acceptance.security();
        if (PHASES.has('free-trial-window')) await acceptance.windowOpen();
        if (PHASES.has('free-trial-accept')) await acceptance.accept();
        if (PHASES.has('free-trial-activate')) await acceptance.activate();
        if (PHASES.has('free-trial-pause')) await acceptance.pause();
        if (PHASES.has('free-trial-matrix')) await acceptance.matrix();
        if (PHASES.has('free-trial-evidence')) await acceptance.evidence();
        // Closeout 11 Dec 2026: read-only root-cause diagnosis, the 12-profession Speaking audit, the reversible claim-only mode and its rollback.
        if (PHASES.has('free-trial-diagnose')) await acceptance.diagnose();
        if (PHASES.has('free-trial-speaking-audit')) await acceptance.speakingAudit();
        if (PHASES.has('free-trial-claim-off')) await acceptance.claimOff();
        if (PHASES.has('free-trial-claim-on')) await acceptance.claimOn();
        // 12 Dec 2026, owner "Approve AI spend": one learner walks claim, Listening, Reading, Writing (one real letter) and the Speaking reveal; needs confirm_paid=yes.
        if (PHASES.has('free-trial-route')) await acceptance.route();
        // Owner brief 11 Dec 2026 (profession sync): the profession save and the catalogue read straight after it, on disposable learners.
        if (PHASES.has('free-trial-profession-sync')) await acceptance.professionSync();
        // Owner's remaining-actions list, 12 Dec 2026 (item A): resume and leave each skill on disposable learners; no AI call.
        if (PHASES.has('free-trial-resume')) await acceptance.resume();
      } finally {
        await acceptance.purge();
        // The cleanup record in the log (ids and codes only): which disposable learners were purged and every device exemption withdrawn.
        for (const line of report.cleanup) console.log(`CLEANUP ${line}`);
      }
    }
  } catch (error) {
    check('ABORT', 'the run could not finish', false, safe(error));
  } finally {
    const failed = report.checks.filter((c) => c.status === 'FAIL');
    report.summary = { total: report.checks.length, failed: failed.length };
    writeFileSync('free-trial-launch-results.json', JSON.stringify(report, null, 2));
    console.log(`\n${report.checks.length} checks, ${failed.length} failed`);
    if (failed.length) process.exitCode = 1;
  }
}
