#!/usr/bin/env node
// Owner-ordered (7 Dec 2026) AI Command Centre acceptance checklist, run on demand from Actions (workflow aicc-acceptance-7dec,
// manual dispatch only, one phase per run) against production through the audited admin API with the stored admin login:
//   inventory      free, read-only: the two Pharmacy letters, the Veterinary pack, the AICC self-check, the Speaking live-test rules
//   fix-inhaler    free: the Writing studio's own direct edit (a new draft version with two Model Answer sentences changed, no
//                  model call), then the free code validation
//   review         paid: the standard independent review of QA_VERSION_ID; never approves, signs off, stages or publishes
//   assess-full    paid: a full letter assessment of one published Medicine routine referral's own Model Answer
//   handwriting    paid: pages in a synthetic handwriting-style FONT (not real handwriting) read, detected and assessed
//   paper-learner  paid: one Paper-Based attempt on ONE disposable synthetic learner, always purged
//   vet-status     free: the Veterinary assessment pack, what blocks it and what its approval needs
//   vet-approve    the normal pack approval, only with QA_CONFIRM_VET_APPROVE=yes
//   approve-pharmacy  the normal Super Admin approval of the two reviewed Pharmacy letters (owner in chat, 10 Dec 2026: "approve both
//                  pharmacy letters"), only with QA_CONFIRM_VET_APPROVE=yes; never stages or publishes
//   publish-pharmacy  the publish card steps for the two approved Pharmacy letters (owner, 10 Dec 2026: "Yes, publish both"): draft task,
//                  website sign-off, stage, publish; only with QA_CONFIRM_VET_APPROVE=yes
//   packs-release  creates and approves the owner-approved (9 Dec 2026) Veterinary and Radiography transfer packs, only with QA_CONFIRM_VET_APPROVE=yes
//   radiography-grade  one paid full assessment of an invented Radiography transfer letter
//   repeatability  paid: the Veterinary letter graded 3x and a non-key omission graded 3x (budget QA_MAX_USD, default 3)
//   rereview-reconcile  read only: the 38 re-reviewed letters (QA_REREVIEW_IDS) joined to their terminal outcome and stored criteria
//   vet-grade      paid: a full assessment of a synthetic Veterinary routine-referral letter
//   export-check   free: the candidate case-notes PDF (item 2): the layout gate on every Writing version, a clean export of a draft
//                  must be refused, and REVIEW copies (marked as drafts) measured for pages, last-page fill and the task box
//   bulk           paid (owner feature request 8 Dec 2026, up to USD 5, Gemini authorised in chat): bulk upload and batch review end to
//                  end on copies of existing factory items, with a broken file, an invalid profession and a duplicate; follows the
//                  batch until every review settles, retries the failed import, checks approve/publish refuse unready items, and
//                  archives the test copies (never approves or publishes)
//   bulk-convert   paid (same approval, at most USD 2): step two, two existing items written out as plain-text documents plus an unreadable file are
//                  uploaded, converted by the factory model, checked word for word against the document, and archived
//   bulk-retry     paid (same approval, at most USD 1.50): makes two Writing copies fail for a technical reason at $0 (the Writing paid-call
//                  switch is off for about a minute while the worker idles), retries them, waits for the reviews and archives the copies
//   final-checks   read only (owner acceptance brief, 15 Dec 2026): Speaking scoring-alignment self-check, who served each AI feature, Paper overview, clean PDF export
//   mic-evidence   read only (final engineer handoff, 10 Dec 2026, S1/S2): per profession the cards with a saved real-audio PASS and whether the two-card rule is met on the current route
//   live-voice-telemetry  read only (S3): learner live-voice sessions: provider route, the provider's own echo of its model and voice, endpoint host, fallback legs, billed seconds (QA_VERSION_ID = one session id)
//   pharmacy-stimulus  (W2) the learner Stimulus PDF of the two published Pharmacy tasks: read only, or with QA_CONFIRM_VET_APPROVE=yes attaches the case-notes sheet of each task's own approved version
//   paper-compare  (closeout 11 Dec 2026, W1) read only: the two Paper attempts of the persistent QA learner (QA_VERSION_ID = two attempt ids, else the 460 / 430 pair of run 48741085006) compared on the exact graded text, task and case-note snapshots, rule pack and model versions, criterion scores, the review's own before/after and every finding
//   pharmacy-learner  (W2) read only: both Pharmacy tasks and their Stimulus PDFs as the persistent Paper QA learner sees them
//   vet-writing-status  (W3) read only: Veterinary Course Materials folders and audiences, Command Centre Writing assets, practice tasks and assessment packs
//   w1-repeat       (W1) paid, owner-approved in chat 11 Dec 2026 (about USD 3): the same stored letter text graded twice with and twice without one extra blank line, interleaved, through the letter test. Text comes from the temporary secret QA_W1_INPUT, deleted after the run
//   bd-check        paid, owner chose Switch on and test in chat 12 Dec 2026 (about USD 2): turns on the repeat grade and the reviewer evidence rule through the audited tunable endpoint, grades the stored W1 letter text twice through the letter test, counts the grading calls and the review, and puts both switches back to their saved values unless every check is clean. Text comes from the temporary secret QA_W1_INPUT, deleted after the run
//   handoff-inventory  read only: the Veterinary and Pharmacy closeout handoff of 11 Dec 2026 (materials, plans, catalogue, Speaking cards, tasks)
//   vet-import, vet-answer (paid), vet-review (paid), vet-edit, vet-publish  the five Veterinary letters of the 11 Dec 2026 handoff (temporary secrets QA_VET_INPUT and QA_VET_EDITS)
//   pharmacy-paper (paid)  the five fictional Pharmacy handwriting fixtures through the real learner Paper route (encrypted release asset, secret QA_PKG_KEY)
//   vet-materials (confirm_vet_approve), materials-access  the Veterinary Course Materials folder and PDF, then who can see and download it (disposable learners)
//   speaking-cards  every published Speaking card checked for role and role-player consistency; confirm_vet_approve=yes also corrects the flagged Nursing free-practice cards
//   vet-accept (paid)  the five Veterinary tasks from a disposable Veterinary learner: visible, no answer before submission, assessed, answer after, three in Free Practice
//   vet-diagnose    read only: why recent Veterinary generation calls failed (ledger and usage records)
//   factory-max     show | max[:effort] | restore:<bundle>:<lists>: the Writing Factory on the Claude Max subscription (owner, 12 Dec 2026), and back
//   sizing          paid, owner in chat 12 Dec 2026 (about USD 6 of grading, cap QA_MAX_USD): three different letters graded QA_REPEATS times each with the production switches as they stand, reporting score spread and band changes. The Medicine letter comes from the temporary secret QA_W1_INPUT, deleted after the run
//   writing-cost-report  (W4) read only: USD per successfully reviewed Writing task by route from the Command Centre ledger (QA_DAYS, default 45), billed vs subscription-equivalent vs estimate, retries and possible duplicate charges
//   paper-qa-account  (W1) creates or reuses the ONE persistent Paper-enabled QA learner (secrets PAPER_QA_LEARNER_*): Medicine, 4 Writing credits, the per-account device exemption only with QA_CONFIRM_DEVICE_EXEMPTION=yes, then a learner sign-in and a Paper availability read; never purged
//   access-matrix, listening-sitting  (final QA checklist 16 Dec 2026, items 01 and 02; owner 17 Dec 2026 "Approve QA accounts") disposable learners only, all
//                  purged: video and material access per library (entitled, expired, unrelated package, direct links), and the two strict Listening papers to a score
//   library-admin  (final QA checklist 16 Dec 2026, item 02) free: temporary hidden videos only (removed at the end, counts restored), admin copy/share/replace
//                  actions across one, several, all 12 and the 9 independent libraries, Default/Only/Leave out previews, signed-out refusals, web playback policy
//   checklist-checks  (final QA checklist 16 Dec 2026, items 03 to 08) read only: AICC self-check (Speaking failed-card gate and OW-012 medicine-date rows),
//                  Writing validator self-check, Free Practice and Free Trial self-checks, campaign/trial state unchanged, Speaking live coverage
//   gp-tasks       read only: published Medicine and Nursing tasks that look like a letter to a GP, full task export and Model Answer in the evidence
//   gp-handover    paid (owner in chat 18 Dec 2026): matched letters from the temporary secret QA_GP_INPUT through the letter test, only while the
//                  credit guard keeps the paid API out of the plan (subscription first); stops if the paid API serves a grade or QA_MAX_USD is passed
//   library-inventory  read only (owner handoff, 19 Dec 2026): the Speaking Library release list reconciled by stable id and version (mock cards
//                  excluded), the Writing release list, saved live-route audio coverage and mock sets; ids, counts, statuses and costs only in the log
//   speaking-library-release  preview only unless confirm_vet_approve=yes; then releases eligible Library cards (single, mixed batch, repeat),
//                  retests the two Dentistry v9 cards, checks a disposable learner sees the right profession/category and only the Candidate Card,
//                  no mock placement, no hidden persona leak, audit and withdraw/rollback; free, no model call, never an override
//   writing-release-demo  preview only unless confirm_vet_approve=yes; then releases eligible Writing Factory tasks (single clean, allied-profession
//                  example, mixed batch with a defective answer held, repeat no duplicate), checks learner Computer/Paper visibility, the candidate
//                  stimulus PDF (task once, at most 2 A4 pages, no Model Answer), no Model Answer before submission, no override, audit and rollback
// Paid phases refuse unless QA_CONFIRM_PAID=yes. The log carries ids, statuses, scores, counts and costs only: never letter, Model
// Answer, case-note, transcript or finding text, an e-mail address, password, token or a real learner's data. Everything else is in
// the evidence file, encrypted for the person who dispatched the run (QA_EVIDENCE_PUBLIC_KEY). The inhaler sentences to change come
// from the temporary secret QA_INHALER_EDITS (JSON [{ "old": ..., "next": ... }]), deleted after the run, never from the repository.
//   QA_PHASE=inventory node scripts/qa/aicc-acceptance-7dec.mjs
import { gunzipSync } from 'node:zlib';
import { createCipheriv, createDecipheriv, createHash, publicEncrypt, randomBytes, constants } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { basename, join } from 'node:path';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL, ENDPOINTS } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const PHASE = (process.env.QA_PHASE || 'inventory').trim();
const PAID = process.env.QA_CONFIRM_PAID === 'yes';
const VET_APPROVE = process.env.QA_CONFIRM_VET_APPROVE === 'yes';
const VERSION_ID = (process.env.QA_VERSION_ID || '').trim();
const FONT_DIR = process.env.QA_HANDWRITING_FONT_DIR || '';
const AICC = '/v1/admin/ai-command-centre';
const PACKS = '/v1/admin/writing/assessment-v11/packs';
const ANKLE_V2 = 'f0484ee3b7df432a8515e210c04c18cf';
const INHALER_ASSET = 'c4f2449abeb94ac9a938b0df4f35bcd2';
const INHALER_V2 = 'e06bf45914b84b90bb297eb54c3cced8';
const SPEAKING_TITLE = 'Discharge Home with a Lower-Leg Dressing';
const AUDIO_GROUP = 'Speaking audio checks (7 Dec 2026)';
const SYNTHETIC = 'synthetic handwriting-style font, not real handwriting';
const PAID_PHASES = new Set(['review', 'assess-full', 'handwriting', 'paper-learner', 'vet-grade', 'radiography-grade', 'repeatability', 'coverage-sweep', 'bulk', 'bulk-convert', 'bulk-retry', 'w1-repeat', 'gp-handover', 'bd-check', 'sizing', 'vet-answer', 'vet-review', 'pharmacy-paper', 'vet-accept', 'prof-generate', 'prof-review', 'prof-card-test', 'prof-fix']);
function inhalerChanges() {
  let edits = null;
  try { edits = JSON.parse(process.env.QA_INHALER_EDITS || 'null'); } catch { edits = null; }
  const ok = Array.isArray(edits) && edits.length > 0
    && edits.every((e) => typeof e?.old === 'string' && e.old.trim() && typeof e?.next === 'string' && e.next.trim() && e.old.trim() !== e.next.trim());
  if (!ok) throw new Error('fix-inhaler needs the temporary secret QA_INHALER_EDITS: a JSON array of { "old": sentence, "next": sentence }');
  return edits.map((e) => ({ old: e.old.trim(), next: e.next.trim() }));
}
const ROUTINE_REFERRAL = /^(lt[-_]?rr|routine[_ -]?referral|referral|routine)$/i;
// A pack of these letter types covers only itself; any other approved Veterinary pack covers every other letter type.
const OWN_PACK_TYPES = new Set(['transfer', 'referral_to_gp']);

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const now = () => new Date().toISOString();
const iso = (ms) => new Date(ms).toISOString();
const report = { startedAt: now(), runKey: RUN_KEY, commit: process.env.GITHUB_SHA, phase: PHASE, paidConfirmed: PAID, checks: [], data: {}, cleanup: [] };

// The multipart uploads below reuse this client's one session (a second admin sign-in would revoke it), so its bearer is kept.
let adminBearer = null;
const admin = api.createAdminClient({
  email: process.env.OET_ADMIN_EMAIL,
  password: process.env.OET_ADMIN_PASSWORD,
  fetchImpl: (url, init) => {
    if (init?.headers?.Authorization) adminBearer = init.headers.Authorization;
    return fetch(url, init);
  },
});
const learners = [];
const temporaryVideos = [];

function check(ref, name, status, detail = '') {
  const value = typeof status === 'boolean' ? (status ? 'PASS' : 'FAIL') : status;
  report.checks.push({ ref, name, status: value, detail, at: now() });
  console.log(`${value}  ${ref} ${name}`);
}
const say = (line) => console.log(line);
const message = (error) => `${error?.message ?? error}${error?.detail ? ` - ${error.detail}` : ''}`
  .replace(/[\w.+-]+@[\w.-]+/g, '[email]').slice(0, 400);
const norm = (text) => String(text ?? '').replace(/\s+/g, ' ').trim();
const words = (text) => (norm(text) ? norm(text).split(' ').length : 0);
const clip = (text, n = 160) => (norm(text).length > n ? `${norm(text).slice(0, n - 3)}...` : norm(text));
const usd = (n) => (n === null || n === undefined || Number.isNaN(Number(n)) ? 'n/a' : `$${Number(n).toFixed(4)}`);
const sameId = (a, b) => String(a ?? '').replace(/-/g, '').toLowerCase() === String(b ?? '').replace(/-/g, '').toLowerCase();
const slim = (r) => ({ status: r.status, json: r.json });

async function section(name, run) {
  try {
    await run();
  } catch (error) {
    check(name, `section stopped: ${message(error)}`, 'BLOCKED');
  }
}

async function learnerSession(email, password, deviceId) {
  const headers = { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web', 'X-OET-Device-Id': deviceId };
  // The access token is short-lived (a Paper attempt outlasts it), so a 401 signs the learner in again once and retries.
  async function signIn() {
    const { Authorization, ...plain } = headers;
    const response = await fetch(`${API_URL}/v1/auth/sign-in`, {
      method: 'POST', headers: plain, body: JSON.stringify({ email, password, rememberMe: false }),
    });
    const body = await response.json().catch(() => null);
    if (!response.ok || !body?.accessToken) throw new Error(`learner sign-in HTTP ${response.status} ${body?.code ?? ''}`);
    headers.Authorization = `Bearer ${body.accessToken}`;
  }
  await signIn();
  async function call(method, path, payload, extraHeaders) {
    let renewed = false;
    for (let attempt = 0; ; attempt += 1) {
      const result = await fetch(`${API_URL}${path}`, {
        method, headers: { ...headers, ...extraHeaders },
        body: payload === undefined ? undefined : JSON.stringify(payload), signal: AbortSignal.timeout(125_000), // above the edge limit: the server answers first
      });
      if (result.status === 401 && !renewed) { renewed = true; await (call.renew ?? signIn)(); continue; }
      if (result.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      const text = await result.text();
      let json = null;
      try { json = text ? JSON.parse(text) : null; } catch { json = { nonJson: text.slice(0, 200) }; }
      return { ok: result.ok, status: result.status, json };
    }
  }
  call.headers = headers;
  call.signIn = signIn;
  return call;
}

async function provision(key, professionId) {
  const password = `Qa-${randomBytes(18).toString('base64url')}`;
  console.log(`::add-mask::${password}`);
  const email = syntheticEmail(RUN_KEY, key);
  const { userId } = await api.createLearner(admin, { email, name: `WQA ${key} AICC acceptance ${RUN_KEY}`, professionId, password });
  const learner = { key, userId, professionId };
  learners.push(learner);
  learner.call = await learnerSession(email, password, deriveDeviceId(`${RUN_KEY}:${key}`));
  return learner;
}

const adminTry = async (path) => {
  try { return await admin.get(path); } catch (error) { return { error: message(error) }; }
};

/** A multipart POST on the admin client's own session (the letter test's page read). */
async function adminForm(path, form, timeoutMs = 300_000) {
  for (let attempt = 0; ; attempt += 1) {
    if (!adminBearer) await admin.get(`${AICC}/review-readiness`);
    const res = await fetch(`${API_URL}${path}`, {
      method: 'POST', headers: { 'X-OET-Client-Platform': 'web', Authorization: adminBearer }, body: form, signal: AbortSignal.timeout(timeoutMs),
    });
    if (res.status === 401 && attempt === 0) {
      await admin.get(`${AICC}/review-readiness`); // the client signs in again on its own 401; the new bearer is captured
      continue;
    }
    const json = await res.json().catch(() => null);
    if (!res.ok) throw new api.ApiError('POST', path, res.status, json?.code ?? json?.errorCode ?? 'request_failed', json?.message ?? null);
    return json;
  }
}

/** A multipart POST as the learner (a Paper page upload); the browser sets the multipart Content-Type itself. */
async function learnerForm(learner, path, form) {
  let renewed = false;
  for (let attempt = 0; ; attempt += 1) {
    const headers = { ...learner.call.headers };
    delete headers['Content-Type'];
    const res = await fetch(`${API_URL}${path}`, { method: 'POST', headers, body: form, signal: AbortSignal.timeout(120_000) });
    if (res.status === 401 && !renewed) { renewed = true; await learner.call.signIn(); continue; }
    if (res.status === 429 && attempt < 8) { await sleep(15_000); continue; }
    const text = await res.text();
    let json = null;
    try { json = text ? JSON.parse(text) : null; } catch { json = { nonJson: text.slice(0, 200) }; }
    return { ok: res.ok, status: res.status, json };
  }
}

/** The server asks "This will cost about $X. Continue?" above the admin limit; confirm_paid=yes is that answer, as the UI's retry is. */
async function withSpend(ref, run) {
  try {
    return await run(false);
  } catch (error) {
    if (error?.code !== 'aicc_confirm_spend') throw error;
    check(ref, `the server asked to confirm the cost (${clip(error.detail ?? 'no estimate given', 240)}); confirmed by confirm_paid=yes`, 'INFO');
    return run(true);
  }
}

async function ledgerCalls(fromIso, toIso, keep) {
  const rows = [];
  for (let skip = 0; skip < 2000; skip += 200) {
    const page = await admin.get(`${AICC}/ledger/calls?from=${encodeURIComponent(fromIso)}&to=${encodeURIComponent(toIso)}&skip=${skip}&take=200`);
    const items = page?.items ?? [];
    rows.push(...items.filter(keep));
    if (items.length < 200) break;
  }
  return rows.map((r) => ({
    id: r.id, createdAt: r.createdAt, kind: r.kind, operation: r.operation, reviewerRole: r.reviewerRole, provider: r.provider, model: r.model,
    requestedModel: r.requestedModel, reviewRunId: r.reviewRunId, assetVersionId: r.assetVersionId, correlationId: r.correlationId,
    estimatedCostUsd: r.estimatedCostUsd, actualChargeUsd: r.actualChargeUsd, funding: r.funding, outcome: r.outcome,
    fallbackServed: r.fallbackServed, ocrPages: r.ocrPages, errorCode: r.errorCode,
  })).reverse();
}
const callCost = (r) => Number(r.actualChargeUsd ?? r.estimatedCostUsd ?? 0);
function printLedger(rows) {
  for (const r of rows) {
    const charged = r.actualChargeUsd === null || r.actualChargeUsd === undefined ? ' (estimate)' : '';
    say(`    ${r.kind}/${r.operation} ${r.reviewerRole ?? ''} ${r.provider} ${r.model ?? '-'} ${r.outcome}${r.errorCode ? ` (${r.errorCode})` : ''} funding ${r.funding} cost ${usd(callCost(r))}${charged}${r.fallbackServed ? ' fallback' : ''}`);
  }
  say(`    ledger total ${usd(rows.reduce((sum, r) => sum + callCost(r), 0))} over ${rows.length} call(s)`);
}

/** AI usage rows of one user in a time window (the newest 500), reduced to the fields the report prints. */
async function usageRows(userId, fromMs, toMs) {
  const page = await admin.get(`/v1/admin/ai/usage?userId=${encodeURIComponent(userId)}&pageSize=500`);
  return (page?.rows ?? [])
    .filter((r) => { const at = Date.parse(r.createdAt); return at >= fromMs && at <= toMs; })
    .map((r) => ({ createdAt: r.createdAt, featureCode: r.featureCode, providerId: r.providerId, model: r.model, costEstimateUsd: r.costEstimateUsd, outcome: r.outcome, errorCode: r.errorCode, latencyMs: r.latencyMs }))
    .reverse();
}
function printUsage(rows) {
  for (const r of rows) say(`    ${String(r.createdAt).slice(11, 19)} ${r.latencyMs ?? '-'}ms ${r.featureCode} ${r.providerId ?? '-'} ${r.model ?? '-'} ${r.outcome}${r.errorCode ? ` (${r.errorCode})` : ''} ${usd(r.costEstimateUsd)}`);
  say(`    ${rows.length} AI usage row(s), ${usd(rows.reduce((sum, r) => sum + Number(r.costEstimateUsd ?? 0), 0))}`);
}

/** Severity, category and who raised it; the explanation and the quote stay in the evidence file (they quote the letter). */
function printFindings(findings, prefix) {
  for (const f of findings) {
    const who = [f.reviewerRole, f.provider, f.model].filter(Boolean).join(' ');
    say(`${prefix} ${f.id ?? ''} ${f.severity} ${f.category} [${who}] ${f.status ?? ''}${f.evidencePath ? ` at ${f.evidencePath}` : ''}`);
  }
}

/** Word-by-word difference (counts, punctuation ignored) between the text the harness rendered and the text read back. */
function tokenDiff(expected, actual) {
  const bag = (text) => {
    const counts = new Map();
    for (const w of norm(text).toLowerCase().replace(/[^\p{L}\p{N}\s]/gu, ' ').split(/\s+/).filter(Boolean)) counts.set(w, (counts.get(w) ?? 0) + 1);
    return counts;
  };
  const a = bag(expected);
  const b = bag(actual);
  const missing = [];
  const extra = [];
  for (const [w, n] of a) for (let i = b.get(w) ?? 0; i < n; i += 1) missing.push(w);
  for (const [w, n] of b) for (let i = a.get(w) ?? 0; i < n; i += 1) extra.push(w);
  return { missing, extra };
}

// ───────────────────────── tasks and synthetic pages ─────────────────────────
/** A published routine-referral task whose candidate-visible Model Answer the letter test can assess, confirmed in the letter test's own task list. */
async function pickTask(professions, { paper = false, count = 1 } = {}) {
  const estimates = await admin.get(`${AICC}/writing/assess/estimates`);
  const minWords = Number(estimates?.minWords ?? 1);
  const seen = new Set();
  const picked = [];
  for (const profession of professions) {
    const list = await admin.get(`/v1/admin/writing/tasks?profession=${profession}&status=published&pageSize=200`);
    for (const task of list?.items ?? []) {
      seen.add(`${profession}:${task.letterType}`);
      if (!ROUTINE_REFERRAL.test(String(task.letterType ?? '').trim())) continue;
      if (paper && String(task.simulationModes ?? '').toLowerCase() === 'computer') continue;
      const answer = await adminTry(`/v1/admin/writing/tasks/${task.id}/model-answer`);
      const text = String(answer?.modelAnswerText ?? '').replace(/\r\n?/g, '\n').trim();
      const n = words(text);
      if (!answer?.isCandidateVisible || n < minWords || n > 400) continue;
      const found = await adminTry(`${AICC}/writing/assess/tasks?query=${encodeURIComponent(task.id)}`);
      const listed = (found?.items ?? []).find((t) => sameId(t.id, task.id));
      if (!listed) continue;
      picked.push({
        id: task.id, code: listed.code ?? task.internalCode ?? null, title: task.title, profession: task.profession, professionId: profession, letterType: task.letterType,
        simulationModes: task.simulationModes ?? null, text, words: n, estimates,
      });
      if (picked.length === count) return count === 1 ? picked[0] : picked;
    }
  }
  throw new Error(`no published ${professions.join(' or ')} routine-referral task has a candidate-visible Model Answer of ${minWords}-400 words that the letter test lists (letter types seen: ${[...seen].join(', ') || 'none'})`);
}
const taskMeta = ({ text, estimates, ...meta }) => meta;

function fontFile() {
  const found = ['Caveat.ttf', 'Kalam-Regular.ttf'].map((name) => join(FONT_DIR, name)).find((file) => FONT_DIR && existsSync(file));
  if (!found) throw new Error('no handwriting-style font was downloaded (QA_HANDWRITING_FONT_DIR is empty or holds neither font)');
  return found;
}

/** One A4 page (1240 x 1754 px) of blue handwriting-style text. It is a FONT, not real handwriting. */
function renderPage(text, file, font) {
  // ImageMagick reads % as an escape and a leading @ as a file to read, so both are neutralised (caption:@file is also blocked by policy).
  const caption = String(text).replace(/%/g, '%%').replace(/^@/, ' @');
  // A fixed pen size (an auto-fitted caption of a short page grows past ImageMagick's size limit), padded to the A4 area.
  // ImageMagick's own messages repeat the caption, i.e. the letter, so they are never printed: only the exit status is.
  try {
    execFileSync('convert', ['-background', 'white', '-fill', '#1b2a6b', '-font', font, '-pointsize', '30', '-size', '1080x', `caption:${caption}`,
      '-gravity', 'north', '-extent', '1080x1574', '-bordercolor', 'white', '-border', '80x90', '-quality', '88', file],
    { stdio: ['ignore', 'ignore', 'pipe'] });
  } catch (error) {
    throw new Error(`ImageMagick could not draw the synthetic page (exit ${error?.status ?? '?'}; its message is withheld because it repeats the letter)`);
  }
  return readFileSync(file);
}

/** The letter cut at the line nearest its middle (a sentence when it has no lines), so the 2-page set reads as one letter over two pages. */
function splitInTwo(text) {
  const lines = text.split('\n');
  if (lines.length >= 4) {
    let at = 1;
    let best = Infinity;
    let total = 0;
    for (let i = 0; i < lines.length - 1; i += 1) {
      total += lines[i].length + 1;
      const gap = Math.abs(total - text.length / 2);
      if (gap < best) { best = gap; at = i + 1; }
    }
    return [lines.slice(0, at).join('\n').trim(), lines.slice(at).join('\n').trim()];
  }
  const middle = Math.floor(text.length / 2);
  const stop = text.indexOf('. ', middle);
  const at = stop > 0 ? stop + 1 : Math.max(1, text.lastIndexOf(' ', middle));
  return [text.slice(0, at).trim(), text.slice(at).trim()];
}

// ───────────────────────── letter test (Assess candidate letter) ─────────────────────────
const ASSESS_BASE = {
  profession: 'auto', letterType: 'auto', taskText: '', caseNotes: '', letterText: '', todayDate: null, label: null, source: null,
  transcribed: false, transcriptConfirmed: false, pageReads: null, draftId: null, linkedTaskId: null, linkedTaskTitle: null, linkedTaskCode: null,
};

function printAssessment(view) {
  const r = view.result;
  if (r) {
    say(`  score ${r.estimatedScaledScore}/500, grade ${r.gradeLetter}, raw ${r.rawTotal}/${r.rawMax}, pass anchor ${r.meetsPassAnchor}; second review ${r.reviewStatus} (note of ${words(r.reviewNote)} words in the evidence)`);
    for (const c of r.criteria ?? []) say(`    ${c.code} ${c.label}: ${c.score}/${c.maxScore}`);
    if (r.primary) {
      const changed = r.primary.rawTotal !== r.rawTotal || r.primary.estimatedScaledScore !== r.estimatedScaledScore;
      say(`  repair by the second review: ${changed ? 'yes' : 'no'} (primary ${r.primary.estimatedScaledScore}/500 raw ${r.primary.rawTotal}, final ${r.estimatedScaledScore}/500 raw ${r.rawTotal})`);
    }
    const v = r.versions ?? {};
    say(`  grader ${v.gradingProvider ?? '?'} ${v.gradingModel ?? '?'}; second review ${v.reviewProvider ?? 'none'} ${v.reviewModel ?? ''}; rule pack ${v.rulePackVersion ?? '?'}, rulebook ${v.rulebookVersion ?? '?'}`);
    say(`  findings (${(r.findings ?? []).length}):`);
    for (const f of r.findings ?? []) say(`    ${f.severity} ${f.criterion}/${f.category}`);
  }
  if (view.letterOnly) say('  letter-only result: no OET score (Content not assessed)');
  say('  Route used (step, provider, model, funding, outcome):');
  for (const s of view.route ?? []) say(`    ${s.step} #${s.order} ${s.provider} ${s.model ?? '-'} funding ${s.funding} outcome ${s.outcome}`);
  if (!(view.route ?? []).length) say('    (this run has no route table)');
  const c = view.cost ?? {};
  say(`  cost: estimate ${usd(c.estimateUsd)}, actual ${c.actualUsd === null || c.actualUsd === undefined ? 'not tied to the run' : usd(c.actualUsd)} (${c.actualBasis ?? '-'}), page reads ${usd(c.pageReadsUsd)}`);
}

/** Starts one letter test exactly as the Assess page does, follows it to the end and prints the result, the route and the cost. */
async function assess(ref, body) {
  const started = Date.now();
  const row = await withSpend(ref, (confirmSpend) => admin.post(`${AICC}/writing/assess`, { ...ASSESS_BASE, ...body, confirmSpend }));
  check(ref, `assessment ${row.id} queued (${row.mode}, ${row.profession}, ${row.letterType})`, 'INFO');
  let view = row;
  const deadline = Date.now() + 30 * 60_000;
  while (Date.now() < deadline && view.status !== 'completed' && view.status !== 'failed') {
    await sleep(20_000);
    try { view = await admin.get(`${AICC}/writing/assess/${row.id}`); } catch (error) { say(`    poll: ${message(error)}`); }
  }
  if (view.status === 'completed') {
    const full = await adminTry(`${AICC}/writing/assess/${row.id}/report?format=json`);
    if (full?.id) view = full;
  }
  check(ref, `assessment ${row.id} ${view.status}${view.error ? `: ${clip(view.error, 300)}` : ''}`, view.status === 'completed');
  printAssessment(view);
  const finished = Date.now();
  const ids = new Set(view.cost?.ledgerEntryIds ?? []);
  const correlation = body.draftId || row.id;
  const ledger = await ledgerCalls(iso(started - 60_000), iso(finished + 60_000),
    (r) => ids.has(r.id) || (r.correlationId === correlation && r.operation !== 'page_read'));
  say('  ledger (this assessment):');
  printLedger(ledger);
  // The run's AI usage rows are written under the admin who started it, so the window may also hold that admin's other calls.
  const until = Date.parse(view.updatedAt ?? '') + 60_000 || finished + 60_000;
  const usage = view.createdBy ? await usageRows(view.createdBy, started - 60_000, until) : [];
  say('  AI usage rows in the run window (per stage: feature, provider, model, outcome, cost):');
  printUsage(usage);
  const { createdBy, ...stored } = view;
  return { id: row.id, view: stored, ledger, usage };
}

// ───────────────────────── inventory (free, read-only) ─────────────────────────
const scrubPlan = (plan) => {
  if (!plan || plan.error) return plan;
  const { signOff, ...rest } = plan;
  return { ...rest, signOff: signOff ? { state: signOff.state, allowsPublishing: signOff.allowsPublishing, refusal: signOff.refusal } : null };
};

async function versionState(label, id) {
  const detail = await admin.get(`${AICC}/versions/${id}`);
  const version = detail.version ?? {};
  const reviews = await admin.get(`${AICC}/versions/${id}/reviews`);
  const runs = reviews.runs ?? [];
  const open = (reviews.findings ?? []).filter((f) => f.status === 'open');
  const plan = await adminTry(`${AICC}/writing/versions/${id}/publish-plan`);
  report.data.versions[label] = { version, hashVerified: detail.hashVerified, runs, findings: reviews.findings ?? [], plan: scrubPlan(plan) };
  check('I1', `${label} ${id}: v${version.versionNumber} ${version.status}; ${runs.length} review run(s); ${open.length} open finding(s)`, 'INFO');
  for (const r of runs) {
    say(`    run ${r.id} ${r.profile} round ${r.round}: ${r.status}, result ${r.result ?? '-'}${r.degraded ? `, degraded (${r.degradedReason ?? 'no reason'})` : ''}, cost ${usd(r.costUsd)}`);
  }
  printFindings(open, '    open');
  if (plan?.error) { say(`    publish plan unavailable: ${plan.error}`); return; }
  say(`    publish plan: version ${plan.versionStatus}, task ${plan.taskStatus ?? 'not prepared'}, Model Answer ${plan.modelAnswerStatus ?? '-'}, sign-off ${plan.signOff?.state ?? 'none'}`);
  for (const b of plan.publishBlockers ?? []) say(`      blocker: ${b}`);
  for (const w of plan.warnings ?? []) say(`      warning: ${w}`);
  for (const p of plan.prepareProblems ?? []) say(`      prepare problem: ${p}`);
}

async function inhalerVersions() {
  const asset = await admin.get(`${AICC}/assets/${INHALER_ASSET}`);
  const versions = (asset.versions ?? []).map((v) => ({ id: v.id, versionNumber: v.versionNumber, status: v.status, parentVersionId: v.parentVersionId, createdAt: v.createdAt }));
  report.data.inhalerVersions = versions;
  check('I1', `inhaler asset ${INHALER_ASSET}: ${versions.length} version(s), current ${asset.asset?.currentVersionId ?? '-'}`, 'INFO');
  for (const v of versions) say(`    v${v.versionNumber} ${v.id} ${v.status}`);
}

async function selfCheck() {
  const result = await admin.post(`${AICC}/self-check`, {});
  const cases = result.cases ?? [];
  const audio = cases.filter((c) => c.group === AUDIO_GROUP);
  const failing = cases.filter((c) => !c.ok && c.group !== AUDIO_GROUP);
  report.data.selfCheck = { ranAt: result.ranAt, total: result.total, passed: result.passed, failed: result.failed, audio, failing };
  check('I3', `AICC self-check ${result.passed}/${result.total} passed; "${AUDIO_GROUP}" ${audio.filter((c) => c.ok).length}/${audio.length}`,
    audio.length > 0 && audio.every((c) => c.ok) && failing.length === 0);
  for (const c of audio) say(`    ${c.ok ? 'ok  ' : 'FAIL'} ${c.name}${c.detail ? ` - ${clip(c.detail, 300)}` : ''}`);
  for (const c of failing) say(`    FAIL [${c.group}] ${c.name}${c.detail ? ` - ${clip(c.detail, 300)}` : ''}`);
}

async function speakingLiveTests() {
  let matches = [];
  for (const search of ['lower-leg dressing', 'discharge home']) {
    const list = await admin.get(`${AICC}/assets?skill=speaking&search=${encodeURIComponent(search)}&take=200`);
    for (const a of (Array.isArray(list) ? list : list?.items ?? []).filter((x) => /lower-leg dressing/i.test(`${x.title} ${x.topic ?? ''}`))) {
      if (!matches.some((m) => m.id === a.id)) matches.push(a);
    }
  }
  if (!matches.length) { check('I4', `no Speaking asset titled "${SPEAKING_TITLE}" was found`, 'BLOCKED'); return; }
  // Test copies made by the bulk harness are archived; the real card is the newest non-archived Nursing one.
  const current = matches.filter((a) => !a.isArchived && !/^BULK TEST/i.test(String(a.title ?? '')));
  const asset = current.find((a) => /nurs/i.test(String(a.profession ?? ''))) ?? current[0] ?? matches[0];
  const detail = await admin.get(`${AICC}/assets/${asset.id}`);
  const latest = (detail.versions ?? []).reduce((best, v) => (!best || v.versionNumber > best.versionNumber ? v : best), null);
  if (!latest) { check('I4', `${asset.title}: the asset has no versions`, 'BLOCKED'); return; }
  const live = await admin.get(`${AICC}/speaking/versions/${latest.id}/live-tests`);
  // Never the tester, the transcript or the notes: only the outcome of each test.
  const items = (live.items ?? []).map((t) => {
    const body = typeof t.body === 'string' ? JSON.parse(t.body || '{}') : (t.body ?? {});
    const evidence = Object.fromEntries(Object.entries(body.evidence ?? {}).filter(([, v]) => v === null || typeof v !== 'object'));
    return {
      id: t.id, kind: t.kind, status: t.status, createdAt: t.createdAt, profile: body.profile ?? null, durationSeconds: body.durationSeconds ?? null,
      passed: body.passed ?? null, blockers: (body.blockers ?? []).map((b) => (typeof b === 'string' ? b : JSON.stringify(b))), evidence,
      model: body.model ?? null, voice: body.voice ?? null,
    };
  });
  const keys = ['shortSeconds', 'shortMinSeconds', 'longMinSeconds', 'minExchanges', 'minWordsPerTurn', 'audioRequired', 'cardsPerProfession', 'route'];
  const rules = Object.fromEntries(keys.map((k) => [k, live[k] ?? null]));
  report.data.speaking = { asset: { id: asset.id, title: asset.title, profession: asset.profession }, version: { id: latest.id, number: latest.versionNumber, status: latest.status }, rules, items };
  check('I4', `${asset.title} (${asset.profession ?? '?'}) latest v${latest.versionNumber} ${latest.id} ${latest.status}: ${items.length} live test(s)`, 'INFO');
  say(`    rules: ${keys.map((k) => `${k}=${typeof rules[k] === 'object' && rules[k] !== null ? JSON.stringify(rules[k]) : rules[k]}`).join(', ')}`);
  for (const t of items) {
    say(`    test ${t.id}: profile ${t.profile ?? '-'}, ${t.status ?? '-'}, ${t.durationSeconds ?? '?'} s, passed ${t.passed}, exchanges ${t.evidence.exchanges ?? '?'}, end ${t.evidence.endReason ?? '-'}; blockers: ${t.blockers.length ? t.blockers.join('; ') : 'none'}`);
  }
}

async function inventory() {
  report.data.versions = {};
  await section('I1 ankle', () => versionState('ankle-swelling letter v2', ANKLE_V2));
  await section('I1 inhaler', () => versionState('inhaler letter v2', INHALER_V2));
  await section('I1 inhaler versions', inhalerVersions);
  await section('I2 veterinary', vetStatus);
  await section('I3 self-check', selfCheck);
  await section('I3 validator self-check', validatorSelfCheck);
  await section('I4 speaking', speakingLiveTests);
}

/** Admin > Writing "Validator self-check" (writes nothing, calls no provider): totals, every failing row and the medication-list rows. */
async function validatorSelfCheck() {
  const result = await admin.post('/v1/admin/writing/validator-self-check', {});
  const cases = result.cases ?? [];
  const failing = cases.filter((c) => !c.ok);
  const medication = cases.filter((c) => c.group === 'Medication list');
  report.data.validatorSelfCheck = { ranAt: result.ranAt, validatorVersion: result.validatorVersion, total: result.total, passed: result.passed, failed: result.failed, failing, medication };
  check('I3', `Writing validator self-check ${result.passed}/${result.total} passed (validator ${result.validatorVersion}); "Medication list" ${medication.filter((c) => c.ok).length}/${medication.length}`,
    failing.length === 0 && medication.length > 0);
  for (const c of [...medication, ...failing.filter((c) => c.group !== 'Medication list')]) say(`    ${c.ok ? 'ok  ' : 'FAIL'} [${c.group}] ${c.name}`);
}

// ───────────────────────── fix-inhaler (free: the studio's own direct edit) ─────────────────────────
async function validateAndReport(versionId, status) {
  let outcome = null;
  if (status === 'draft') {
    outcome = await admin.post(`${AICC}/versions/${versionId}/validate`, {});
    say(`  code validation: ${outcome.status}, ${outcome.issues} issue(s)`);
  }
  const detail = await admin.get(`${AICC}/versions/${versionId}`);
  const reviews = await admin.get(`${AICC}/versions/${versionId}/reviews`);
  const open = (reviews.findings ?? []).filter((f) => f.status === 'open');
  report.data.validation = { versionId, outcome, status: detail.version?.status, open };
  (report.data.validations ??= {})[versionId] = report.data.validation;
  check('F3', `${versionId}: status ${detail.version?.status}; ${open.length} open finding(s)`, detail.version?.status === 'code_validated');
  printFindings(open, '    open');
}

async function fixInhaler() {
  const asset = await admin.get(`${AICC}/assets/${INHALER_ASSET}`);
  const newest = [...(asset.versions ?? [])].sort((a, b) => b.versionNumber - a.versionNumber)[0];
  if (!newest) throw new Error('the inhaler asset has no versions');
  const stored = await admin.get(`${AICC}/versions/${newest.id}`);
  const content = JSON.parse(stored.contentJson);
  const sentences = content?.modelAnswer?.sentences ?? [];
  const carries = (text) => sentences.some((s) => norm(s.text).includes(norm(text)));
  const INHALER_CHANGES = inhalerChanges();
  report.data.fixInhaler = { newest: { id: newest.id, number: newest.versionNumber, status: newest.status }, changes: [] };
  if (newest.id !== INHALER_V2) {
    if (!INHALER_CHANGES.every((c) => carries(c.next))) {
      check('F0', `the newest inhaler version is v${newest.versionNumber} ${newest.id} (${newest.status}), not v2 ${INHALER_V2}, and it does not carry both corrections: nothing was changed`, 'BLOCKED');
      return;
    }
    check('F0', `v${newest.versionNumber} ${newest.id} already carries both corrections: no new version was made`, 'INFO');
    await validateAndReport(newest.id, newest.status);
    return;
  }
  for (const [index, change] of INHALER_CHANGES.entries()) {
    const hits = sentences.filter((s) => norm(s.text).includes(norm(change.old)));
    if (hits.length !== 1) {
      report.data.fixInhaler.sentences = sentences.map((s) => ({ id: s.id, text: s.text }));
      check('F1', `edit ${index + 1}: expected one Model Answer sentence holding its "old" text, found ${hits.length}: nothing was changed (the sentences are in the evidence)`, 'BLOCKED');
      return;
    }
    const before = hits[0].text;
    hits[0].text = norm(before).replace(norm(change.old), () => norm(change.next));
    report.data.fixInhaler.changes.push({ id: hits[0].id, before, after: hits[0].text });
  }
  for (const c of report.data.fixInhaler.changes) say(`  sentence ${c.id}: ${words(c.before)} words before, ${words(c.after)} after (text in the evidence)`);
  // Exactly what the studio's "Edit directly" save sends (writing-parts-editor): the stored content with only these sentences
  // changed, as a new draft version. No model is called; the version is never approved here.
  const added = await admin.post(`${AICC}/assets/${INHALER_ASSET}/versions`, { contentJson: JSON.stringify(content) });
  report.data.fixInhaler.newVersion = added;
  check('F2', `new draft v${added.versionNumber} ${added.id} saved through the studio's direct edit (parent ${added.parentVersionId ?? '-'}); no model was called`, 'INFO');
  await validateAndReport(added.id, added.status);
}

// ───────────────────────── review (paid) ─────────────────────────
async function review() {
  if (!VERSION_ID) { check('R0', 'review needs version_id (the AICC version to review)', 'BLOCKED'); return; }
  const readiness = await admin.get(`${AICC}/review-readiness`);
  report.data.review = { readiness };
  say(`  review switch ${readiness.reviewEnabled}, Writing paid calls ${readiness.writingPaidCallsAllowed}, allowed providers: ${(readiness.allowedProviders ?? []).join(', ') || 'none'}`);
  const detail = await admin.get(`${AICC}/versions/${VERSION_ID}`);
  let status = detail.version?.status;
  say(`  version ${VERSION_ID}: v${detail.version?.versionNumber} ${status}`);
  if (status === 'draft') {
    const outcome = await admin.post(`${AICC}/versions/${VERSION_ID}/validate`, {});
    status = outcome.status;
    say(`  free code validation first: ${outcome.status}, ${outcome.issues} issue(s)`);
    if (status !== 'code_validated') {
      check('R1', `the version is ${status} after code validation; a review needs code_validated (nothing was spent)`, 'BLOCKED');
      printFindings((outcome.findings ?? []).filter((f) => f.status === 'open'), '    open');
      return;
    }
  }
  const approval = await adminTry(`${AICC}/versions/${VERSION_ID}/approval-status?profile=standard&batch=false`);
  const estimate = approval?.reviewEstimate;
  report.data.review.estimate = estimate ?? approval;
  if (estimate) {
    say(`  standard review estimate ${usd(estimate.totalUsd)} for ${estimate.reviewers} reviewer(s); fallback models would add ${usd(estimate.fallbackExtraUsd)} (${estimate.basis})`);
    for (const r of estimate.roles ?? []) say(`    ${r.role}: ${r.provider} ${r.model} about ${usd(r.perCallUsd)} per call (${r.sampleSize} sample(s))`);
  }
  const standardRuns = async () => ((await admin.get(`${AICC}/versions/${VERSION_ID}/reviews`)).runs ?? [])
    .filter((r) => r.profile === 'standard')
    .sort((a, b) => Date.parse(b.startedAt) - Date.parse(a.startedAt));
  let run = null;
  try {
    // The Writing studio's "Start review": the standard profile, no fallback models, no batch.
    run = await withSpend('R2', (confirmSpend) => admin.post(`${AICC}/versions/${VERSION_ID}/review`, { profile: 'standard', confirmSpend, allowFallback: false, batch: false }));
    check('R2', `standard review ${run.id} started (${run.status}); reviewers: ${(run.requiredRoles ?? []).join(', ')}`, 'INFO');
  } catch (error) {
    const runs = await standardRuns();
    if (error?.code === 'aicc_review_unchanged') run = runs.find((r) => r.status === 'completed') ?? null;
    else if (error?.code === 'aicc_review_state' && status === 'in_review') run = runs.find((r) => r.status === 'queued' || r.status === 'running') ?? null;
    if (!run) throw error;
    check('R2', `${error.code}: following review ${run.id} (${run.status}) instead; nothing new was spent`, 'INFO');
  }
  const deadline = Date.now() + 25 * 60_000;
  let view = { runs: [], findings: [] };
  for (;;) {
    view = await admin.get(`${AICC}/versions/${VERSION_ID}/reviews`);
    const runId = run.id;
    run = (view.runs ?? []).find((r) => r.id === runId) ?? run;
    if ((run.status !== 'queued' && run.status !== 'running') || Date.now() > deadline) break;
    await sleep(20_000);
  }
  const findings = (view.findings ?? []).filter((f) => f.reviewRunId === run.id);
  report.data.review.run = run;
  report.data.review.findings = findings;
  const degraded = run.degraded ? `degraded (${run.degradedReason ?? 'no reason'})` : 'not degraded';
  check('R3', `review ${run.id}: ${run.status}, result ${run.result ?? '-'}, ${degraded}${run.fallbackWithheld ? ', fallback models withheld (not approved by this harness)' : ''}, ${findings.length} finding(s), cost ${usd(run.costUsd)}`,
    run.status === 'completed' ? 'INFO' : 'FAIL');
  printFindings(findings, '   ');
  const ledger = await ledgerCalls(iso(Date.parse(run.startedAt) - 60_000), iso(Date.now() + 60_000), (r) => r.reviewRunId === run.id);
  report.data.review.ledger = ledger;
  say('  ledger (this review):');
  printLedger(ledger);
}

// ───────────────────────── assess-full (paid) ─────────────────────────
async function assessFull() {
  const task = await pickTask(['medicine']);
  report.data.assessFull = { task: taskMeta(task), estimates: task.estimates };
  check('A0', `task ${task.code ?? task.id} "${task.title}" (${task.profession}, ${task.letterType}): its own Model Answer (${task.words} words) is the letter; estimate ${usd(task.estimates?.full?.usd)}`, 'INFO');
  report.data.assessFull.run = await assess('A1', {
    letterText: task.text, label: `QA 7 Dec assess-full ${RUN_KEY}`, linkedTaskId: task.id, linkedTaskTitle: task.title, linkedTaskCode: task.code,
  });
}

// ───────────────────────── handwriting (paid; a font, not real handwriting) ─────────────────────────
async function handwritingSet(task, name, pages, font, dir) {
  const out = { set: name, label: SYNTHETIC, pages: [] };
  report.data.handwriting.sets.push(out);
  const draftId = `d${RUN_KEY}${name}${randomBytes(4).toString('hex')}`.replace(/[^A-Za-z0-9_-]/g, '').slice(0, 64);
  const started = Date.now();
  const reads = [];
  for (let i = 0; i < pages.length; i += 1) {
    const fileName = `synthetic-${name}-page-${i + 1}.jpg`;
    const supplied = pages[i]?.bytes ? pages[i] : null;
    const bytes = supplied ? supplied.bytes : renderPage(pages[i], join(dir, fileName), font);
    const form = new FormData();
    form.append('file', new Blob([bytes], { type: 'image/jpeg' }), fileName);
    form.append('kind', 'letter');
    form.append('paperScan', 'true');
    form.append('draftId', draftId);
    const read = await adminForm(`${AICC}/writing/assess/read-page`, form);
    reads.push({ fileName, read });
    const page = read.pages?.[0] ?? {};
    out.pages.push({
      page: i + 1, bytes: bytes.length, source: page.source ?? null, kind: page.kind ?? null, legibility: page.legibility ?? null, reason: page.reason ?? read.reason ?? null,
      words: page.words ?? read.words ?? 0, uncertain: (page.uncertain ?? []).length, removedBookletLines: (read.removedBookletLines ?? []).length,
      fallbackRan: page.fallbackRan ?? false, estimatedCostUsd: page.estimatedCostUsd ?? read.estimatedCostUsd ?? null, text: read.text ?? '',
    });
    say(`  [${SYNTHETIC}] ${name} page ${i + 1}: source ${page.source ?? '-'}, kind ${page.kind ?? '-'}, legibility ${page.legibility ?? '-'}, reason ${page.reason ?? read.reason ?? '-'}, ${page.words ?? read.words ?? 0} words, ${(page.uncertain ?? []).length} unread span(s), ${(read.removedBookletLines ?? []).length} line(s) removed as printed, estimate ${usd(page.estimatedCostUsd ?? read.estimatedCostUsd)}`);
  }
  const readLedger = await ledgerCalls(iso(started - 60_000), iso(Date.now() + 60_000), (r) => r.correlationId === draftId && r.operation === 'page_read');
  out.readLedger = readLedger;
  say(`  reader (ledger, ${name}):`);
  printLedger(readLedger);

  const readText = reads.map(({ read }) => String(read.text ?? '').trim()).filter(Boolean).join('\n\n');
  const detected = await admin.post(`${AICC}/writing/assess/detect`, { taskText: '', caseNotes: '', letterText: readText });
  out.detect = detected;
  const p = detected?.profession ?? {};
  const t = detected?.letterType ?? {};
  say(`  detect (no profession, no task): profession ${p.value ?? 'none'} (${p.level ?? '?'}, confidence ${p.confidence ?? '?'}); letter type ${t.code ?? '?'} ${t.label ?? ''} (${t.level ?? '?'}, confidence ${t.confidence ?? '?'})`);

  const diff = tokenDiff(task.text, readText);
  const corrected = diff.missing.length + diff.extra.length > 0;
  out.transcript = { corrected, missing: diff.missing, extra: diff.extra };
  say(corrected
    ? `  correction needed: ${diff.missing.length} source word(s) missing, ${diff.extra.length} extra (the words are in the evidence)`
    : '  correction needed: no (the pages were read word for word)');
  if (!readText) { check(`H2 ${name}`, 'nothing was read from the pages, so nothing was assessed', 'FAIL'); return; }
  // The harness is the administrator who checks the transcript: it compares it with the text it rendered and corrects it to that text.
  const letterText = corrected ? task.text : readText;
  const pageReads = reads.map(({ fileName, read }, i) => {
    const page = read.pages?.[0] ?? {};
    return {
      page: i + 1, fileName, sha256: page.sha256 ?? read.sha256 ?? null, bytes: page.bytes ?? read.bytes ?? 0, source: page.source ?? null,
      reason: page.reason ?? read.reason ?? null, words: page.words ?? read.words ?? 0, uncertainCount: (page.uncertain ?? []).length,
      costUsd: Number(page.estimatedCostUsd ?? read.estimatedCostUsd ?? 0), edited: corrected,
    };
  });
  out.assessment = await assess(`H3 ${name}`, {
    letterText, label: `QA 7 Dec handwriting ${name} (${SYNTHETIC}) ${RUN_KEY}`,
    source: { files: reads.map((r) => r.fileName), pages: pages.length, ocrText: readText, ocrEdited: corrected },
    transcribed: true, transcriptConfirmed: true, pageReads, draftId,
    linkedTaskId: task.id, linkedTaskTitle: task.title, linkedTaskCode: task.code,
  });
}

async function handwriting() {
  const font = fontFile();
  const task = await pickTask(['nursing', 'medicine']);
  const dir = mkdtempSync(join(tmpdir(), 'aicc-hw-'));
  report.data.handwriting = { label: SYNTHETIC, font: basename(font), task: taskMeta(task), estimates: task.estimates, sets: [] };
  check('H0', `task ${task.code ?? task.id} (${task.profession}, ${task.letterType}): its Model Answer (${task.words} words) in a ${SYNTHETIC} (${basename(font)}); page read about ${usd(task.estimates?.readPage?.usd)}, full assessment about ${usd(task.estimates?.full?.usd)}`, 'INFO');
  for (const [name, pages] of [['1-page', [task.text]], ['2-page', splitInTwo(task.text)]]) {
    await section(`handwriting ${name}`, () => handwritingSet(task, name, pages, font, dir));
  }
}

// ───────────────────────── paper-learner (paid; one disposable synthetic learner) ─────────────────────────
async function paperAttempt(learner, task, name, pages, font, dir) {
  const out = { set: name, label: SYNTHETIC, pages: pages.length };
  report.data.paper.sets.push(out);
  const startedMs = Date.now();
  const start = await learner.call('POST', '/v1/writing/paper/attempts', { scenarioId: task.id });
  out.start = slim(start);
  if (!start.ok) {
    check('P2', `${name}: the Paper attempt was refused, HTTP ${start.status} ${start.json?.code ?? ''}: ${start.json?.message ?? ''}`, 'BLOCKED');
    return false;
  }
  let attempt = start.json;
  const id = attempt.id;
  check('P2', `${name}: attempt ${id} started (${attempt.state}, phase ${attempt.phase}, reading time left ${attempt.readingSecondsRemaining} s)`, 'INFO');
  const reread = async () => {
    const r = await learner.call('GET', `/v1/writing/paper/attempts/${id}`);
    if (!r.ok) throw new Error(`attempt read HTTP ${r.status} ${r.json?.code ?? ''}`);
    return r.json;
  };
  // The reading time cannot be skipped: the harness waits it out like a candidate (bounded, so the purge always runs inside the job).
  const readingDeadline = Date.now() + 15 * 60_000;
  while (attempt.phase === 'reading' && Date.now() < readingDeadline) {
    await sleep(Math.min(Number(attempt.readingSecondsRemaining ?? 30) + 3, 60) * 1000);
    attempt = await reread();
  }
  if (attempt.phase === 'reading') { check('P3', `${name}: still in reading time after 15 minutes`, 'BLOCKED'); return false; }
  if (attempt.phase === 'writing') {
    const done = await learner.call('POST', `/v1/writing/paper/attempts/${id}/finish-writing`);
    if (!done.ok) { check('P3', `${name}: finish-writing refused, HTTP ${done.status} ${done.json?.code ?? ''}`, 'BLOCKED'); return false; }
    attempt = done.json ?? attempt;
  }
  for (let i = 0; i < pages.length; i += 1) {
    const fileName = `synthetic-paper-${name}-page-${i + 1}.jpg`;
    const supplied = pages[i]?.bytes ? pages[i] : null;
    const bytes = supplied ? supplied.bytes : renderPage(pages[i], join(dir, fileName), font);
    const form = new FormData();
    form.append('file', new Blob([bytes], { type: 'image/jpeg' }), fileName);
    form.append('width', String(supplied?.width ?? 1240));
    form.append('height', String(supplied?.height ?? 1754));
    const up = await learnerForm(learner, `/v1/writing/paper/attempts/${id}/pages`, form);
    if (!up.ok || up.json?.quality === 'retake') {
      check('P3', `${name}: page ${i + 1} ${up.ok ? `asks for a retake (${up.json?.qualityMessage ?? ''})` : `upload refused, HTTP ${up.status} ${up.json?.code ?? ''}`}`, 'BLOCKED');
      return false;
    }
    say(`  ${name}: page ${i + 1} uploaded (${bytes.length} bytes, quality ${up.json?.quality})`);
  }
  const submitted = await learner.call('POST', `/v1/writing/paper/attempts/${id}/submit`);
  if (!submitted.ok) {
    check('P4', `${name}: submit refused, HTTP ${submitted.status} ${submitted.json?.code ?? ''}: ${submitted.json?.message ?? ''}`, 'BLOCKED');
    return false;
  }
  attempt = submitted.json ?? attempt;
  const submittedMs = Date.now();
  check('P4', `${name}: submitted (${attempt.state}) at ${iso(submittedMs).slice(11, 19)}`, 'INFO');

  // The result is released on the learner's own submission (status graded, releaseState released, the assessment answers),
  // never by the attempt state: a completed letter keeps the attempt state "assessing" by design. The window is 15
  // minutes from the upload (owner decision DEC-022); the harness polls up to 35 minutes.
  const deadline = Date.now() + 35 * 60_000;
  let lastSig = '';
  let released = false;
  let viewShown = false;
  let submissionStatus = '';
  let detectedMs = 0;
  let submissionId = attempt.submissionId ?? null;
  const trace = (out.trace = []);
  while (Date.now() < deadline) {
    await sleep(20_000);
    try { attempt = await reread(); } catch (error) { say(`    poll: ${message(error)}`); continue; }
    const internal = (await adminTry(`/v1/admin/writing/paper/attempts/${id}`))?.attempt?.status ?? '-';
    out.uploadCompletedAt ??= attempt.uploadCompletedAt ?? null;
    submissionId = attempt.submissionId ?? submissionId;
    let releaseState = '';
    let view = false;
    if (submissionId) {
      const submission = await learner.call('GET', `/v1/writing/submissions/${submissionId}`);
      const assessment = await learner.call('GET', `/v1/writing/submissions/${submissionId}/assessment-v11`);
      const s = submission.json ?? {};
      submissionStatus = String(s.status ?? '').toLowerCase();
      releaseState = String(s.releaseState ?? '');
      out.submittedAt = s.submittedAt ?? out.submittedAt;
      out.releaseAt = s.releaseAt ?? out.releaseAt;
      out.releaseState = releaseState || out.releaseState;
      view = assessment.ok === true && JSON.stringify(assessment.json ?? null).includes('"criteria"');
      released = view && /graded|completed|released/.test(submissionStatus);
    }
    const sig = `${attempt.state}/${internal}/${submissionStatus || '-'}/${releaseState || '-'}/${view ? 'assessment' : 'no-assessment'}`;
    if (sig !== lastSig) {
      lastSig = sig;
      trace.push(`${iso(Date.now()).slice(11, 19)} ${sig}`);
      say(`  ${name}: ${sig} ${clip(attempt.message ?? '', 120)}`);
    }
    if (internal === 'awaiting_word_review') {
      check('P5', `${name}: the letter waits for the owner's word review (an Admin Home task and one alert e-mail were raised for this synthetic letter)`, 'BLOCKED');
      break;
    }
    if (['unable_to_assess', 'needs_reupload', 'abandoned', 'expired'].includes(attempt.state)) break;
    if (released || /failed/.test(submissionStatus)) { detectedMs = Date.now(); viewShown = view; out.submissionStatus = submissionStatus; break; }
  }
  out.state = attempt.state;
  out.released = released;
  if (released) out.assessmentVisible = viewShown;
  const uploadMs = Date.parse(out.uploadCompletedAt ?? '');
  const releaseAtMs = Date.parse(out.releaseAt ?? '');
  const windowSeconds = Number.isFinite(uploadMs) && Number.isFinite(releaseAtMs) ? Math.round((releaseAtMs - uploadMs) / 1000) : null;
  out.releaseWindowSeconds = windowSeconds;
  const within15 = windowSeconds !== null && windowSeconds <= 15 * 60;
  if (released && Number.isFinite(releaseAtMs)) out.releasedAfterReleaseAtSeconds = Math.round((detectedMs - releaseAtMs) / 1000);
  check('P6', `${name}: ${released ? `result released, seen by the learner ${iso(detectedMs).slice(11, 19)}: upload ${String(out.uploadCompletedAt ?? '-').slice(11, 19)} -> releaseAt ${String(out.releaseAt ?? '-').slice(11, 19)} (${windowSeconds ?? '?'} s after upload, ${within15 ? 'inside' : 'outside'} the 15-minute window; ${Math.round((detectedMs - submittedMs) / 1000)} s after submit; learner assessment visible ${viewShown})` : `not released (${attempt.state}) after ${Math.round((Date.now() - submittedMs) / 1000)} s from submit (${Math.round((Date.now() - startedMs) / 60_000)} min from start)`}`, released && within15);

  // The admin record is read and stored FIRST: a learner re-sign-in after the long wait (the runner network is asked for a
  // device code) must never lose the diagnosis of a letter that did not release.
  const detail = await adminTry(`/v1/admin/writing/paper/attempts/${id}`);
  const calls = [...(detail?.ocrCallRows ?? []), ...(detail?.gradingCalls ?? [])];
  out.admin = detail?.error ? detail : {
    status: detail?.attempt?.status, verificationState: detail?.attempt?.verificationState, statusReason: detail?.attempt?.statusReason,
    lastErrorCode: detail?.attempt?.lastErrorCode, submission: detail?.submission ?? null, excluded: detail?.excluded ?? [],
    ocrCostUsd: detail?.ocrCostUsd, gradingCostUsd: detail?.gradingCostUsd, totalCostUsd: detail?.totalCostUsd, cashCostUsd: detail?.cashCostUsd,
    calls: calls.map((c) => ({ at: c.at, stage: c.stage, featureCode: c.featureCode, provider: c.provider, model: c.model, outcome: c.outcome, errorCode: c.errorCode, costUsd: c.costUsd, cashUsd: c.cashUsd })),
  };
  const transcript = await learner.call('GET', `/v1/writing/paper/attempts/${id}/transcript`).catch((error) => ({ ok: false, status: 0, error: message(error) }));
  const ocrText = detail?.transcriptText ?? transcript.json?.text ?? '';
  const diff = tokenDiff(task.text, ocrText);
  out.ocrText = ocrText;
  out.diff = diff;
  out.transcript = transcript.ok ? { source: transcript.json?.source, verified: transcript.json?.verified, excludedPrintedLines: transcript.json?.excludedPrintedLines } : { status: transcript.status };
  if (ocrText) {
    const detected = await admin.post(`${AICC}/writing/assess/detect`, { taskText: '', caseNotes: '', letterText: ocrText }).catch((error) => ({ error: message(error) }));
    out.detect = detected;
    const dp = detected?.profession ?? {};
    const dt = detected?.letterType ?? {};
    say(`  detect on the transcript alone (no profession, no task): profession ${dp.value ?? 'none'} (${dp.level ?? '?'}, confidence ${dp.confidence ?? '?'}); letter type ${dt.code ?? '?'} ${dt.label ?? ''} (${dt.level ?? '?'}, confidence ${dt.confidence ?? '?'})${detected?.error ? `; ${detected.error}` : ''}`);
  }
  say(`  [${SYNTHETIC}] OCR text (${words(ocrText)} words; ${diff.missing.length} source word(s) missing, ${diff.extra.length} extra; ${(detail?.excluded ?? []).length} span(s) left out as not the candidate's writing):`);
  say('  providers and models (Paper reads and grading):');
  for (const c of calls) say(`    ${c.stage ?? 'call'} ${c.featureCode} ${c.provider ?? '-'} ${c.model ?? '-'} ${c.outcome}${c.errorCode ? ` (${c.errorCode})` : ''} cost ${usd(c.costUsd)} cash ${usd(c.cashUsd)}`);
  say(`  Paper cost: OCR ${usd(detail?.ocrCostUsd)}, grading ${usd(detail?.gradingCostUsd)}, total ${usd(detail?.totalCostUsd)} (cash ${usd(detail?.cashCostUsd)})`);
  if (submissionId) {
    const r = await adminTry(`/v1/admin/writing/assessment-v11/reports/${submissionId}`);
    out.report = r?.error ? r : {
      status: r?.status, estimatedPracticeScore: r?.estimatedPracticeScore, scoreLabel: r?.scoreLabel, gradeBand: r?.gradeBand,
      rulePackVersion: r?.rulePackVersion, modelVersion: r?.modelVersion, corrections: (r?.errors ?? []).length,
      criteria: (r?.criteria ?? []).map((c) => ({ code: c.criterionCode, score: c.score, max: c.maximumScore })),
    };
    if (r?.error) say(`  report: ${r.error}`);
    else say(`  score ${r.estimatedPracticeScore ?? '-'} (${r.scoreLabel ?? '-'}, band ${r.gradeBand ?? '-'}), report ${r.status}; ${out.report.criteria.map((c) => `${c.code} ${c.score}/${c.max}`).join(', ')}`);
  }
  const usage = await usageRows(learner.userId, startedMs - 60_000, Date.now() + 60_000);
  out.usage = usage;
  say('  AI usage rows of the synthetic learner (feature, provider, model, outcome, cost):');
  printUsage(usage);
  return released;
}

async function paperLearner() {
  const font = fontFile();
  // QA_PAPER_ACCOUNT=yes: the persistent Paper QA learner (phase paper-qa-account) instead of a disposable one; Medicine only, its own 4 credits, never purged.
  const persistent = process.env.QA_PAPER_ACCOUNT === 'yes';
  const task = await pickTask(persistent ? ['medicine'] : ['medicine', 'nursing'], { paper: true });
  const dir = mkdtempSync(join(tmpdir(), 'aicc-paper-'));
  report.data.paper = { label: SYNTHETIC, font: basename(font), task: taskMeta(task), sets: [] };
  check('P0', `task ${task.code ?? task.id} (${task.profession}, ${task.letterType}, modes ${task.simulationModes ?? '?'}): its Model Answer (${task.words} words) in a ${SYNTHETIC}`, 'INFO');
  let learner;
  if (persistent) {
    const email = (process.env.PAPER_QA_LEARNER_EMAIL || '').trim();
    const list = await admin.get(`/v1/admin/users?status=all&pageSize=50&page=1&search=${encodeURIComponent(email)}`);
    const me = (list?.items ?? []).filter((u) => String(u.email ?? '').trim().toLowerCase() === email.toLowerCase());
    if (me.length !== 1) { check('P1', 'the Paper QA learner was not found exactly once: run paper-qa-account first', 'BLOCKED'); return; }
    learner = { key: 'paper-qa-account', userId: me[0].id, professionId: task.professionId, call: await learnerSession(email, process.env.PAPER_QA_LEARNER_PASSWORD || '', (process.env.PAPER_QA_LEARNER_DEVICE_ID || '').trim()) };
  } else {
    learner = await qaLearner('paper', task.professionId);
    await api.setWritingCredits(admin, learner.userId, 4, iso(Date.now() + 2 * 86_400_000));
  }
  const availability = await learner.call('GET', '/v1/writing/paper/availability');
  const a = availability.json ?? {};
  report.data.paper.availability = slim(availability);
  say(`  Paper availability for the synthetic ${task.profession} learner: enabled ${a.enabled}, ${a.creditsPerAssessment} credit(s) per letter, ${a.unlimited ? 'unlimited' : `${a.remainingAssessments} letter(s) fundable`}, free practice ${a.freePractice}, reading ${a.readingSeconds} s`);
  if (!availability.ok || a.enabled !== true) {
    check('P1', `Paper practice is closed to this learner (${a.disabledReason ?? `HTTP ${availability.status}`}). Missing: a Paper access rule that opens it for this user, its plan or the ${task.profession} profession, or the global Paper switch. Nothing was started and nothing was paid.`, 'BLOCKED');
    return;
  }
  if (!a.unlimited && Number(a.remainingAssessments ?? 0) < 1 && a.freePractice !== true) {
    check('P1', 'the learner still cannot fund one Paper letter after 4 Writing credits were set: Paper takes another credit pool or a package. Nothing was started.', 'BLOCKED');
    return;
  }
  const wanted = new Set((process.env.QA_PAPER_SETS || '1-page,2-page').split(',').map((x) => x.trim()).filter(Boolean));
  if (wanted.has('five')) {
    // The 15-minute target under load (owner "Yes, re-test", 16 Dec 2026): five letters on five tasks, submitted together.
    const tasks = await pickTask(['medicine'], { paper: true, count: 5 });
    if (!persistent) await api.setWritingCredits(admin, learner.userId, 20, iso(Date.now() + 2 * 86_400_000));
    await Promise.all(tasks.map((t, i) => section(`paper five-${i + 1}`, () => paperAttempt(learner, t, `five-${i + 1}`, [t.text], font, dir))));
    return;
  }
  for (const [name, pages] of [['1-page', [task.text]], ['2-page', splitInTwo(task.text)]].filter(([name]) => wanted.has(name))) {
    const released = await paperAttempt(learner, task, name, pages, font, dir);
    if (!released) {
      if (name === '1-page') check('P9', 'the 2-page set was not run because the 1-page set did not finish', 'INFO');
      break;
    }
  }
}

// ───────────────────────── Veterinary ─────────────────────────
async function vetPacks() {
  const packs = await admin.get(`${PACKS}?profession=veterinary`);
  return Array.isArray(packs) ? packs : [];
}
const jsonObject = (text) => {
  try { const value = JSON.parse(text ?? ''); return value !== null && typeof value === 'object' && !Array.isArray(value); } catch { return false; }
};
const isLive = (p) => p.status === 'Approved' && p.candidateFacing === true;

async function vetStatus() {
  const packs = await vetPacks();
  // The approval evidence and the approver stay out of the log and the evidence file: only whether the evidence is a JSON object.
  const rows = packs.map((p) => ({
    id: p.id, letterType: p.letterType, versionKey: p.versionKey, status: p.status, candidateFacing: p.candidateFacing,
    rulesJsonObject: jsonObject(p.rulesJson), evidenceJsonObject: jsonObject(p.approvalEvidenceJson), approvedAt: p.approvedAt, createdAt: p.createdAt,
  }));
  report.data.vetPacks = rows;
  const live = rows.filter(isLive);
  check('V1', `Veterinary assessment packs: ${rows.length}; approved and candidate-facing: ${live.length}`, 'INFO');
  for (const p of rows) {
    let next = 'ready: phase vet-approve with confirm_vet_approve=yes approves it';
    if (isLive(p)) next = 'live';
    else if (!p.rulesJsonObject) next = 'blocked: pack_rules_invalid_json (its rules are not a JSON object)';
    else if (!p.evidenceJsonObject) next = 'blocked: pack_owner_approval_evidence_required (no owner approval evidence is stored on it, and no endpoint adds evidence to an existing pack)';
    say(`    pack ${p.id}: letter type ${p.letterType}, version ${p.versionKey}, ${p.status}, candidate-facing ${p.candidateFacing} -> ${next}`);
  }
  const ownLive = live.filter((p) => OWN_PACK_TYPES.has(p.letterType)).map((p) => p.letterType);
  if (live.length) say(`    coverage: every Veterinary letter type except transfer and referral_to_gp, which need their own approved pack (own packs live: ${ownLive.join(', ') || 'none'})`);
  else say('    coverage: none. A full Veterinary assessment is refused with profession_pack_not_approved (letter_type_pack_not_approved for transfer and referral_to_gp).');
  say('    approval requires: a pack whose rules and owner approval evidence are both stored as JSON objects, approved by an admin with content-publish rights (POST /v1/admin/writing/assessment-v11/packs/{id}/approve), which makes it Approved and candidate-facing and writes an audit event. A pack without evidence needs a new pack version created with approvalEvidenceJson (POST /packs), then that approval.');
}

async function vetApprove() {
  if (!VET_APPROVE) { check('VA', 'refused: vet-approve needs confirm_vet_approve=yes; nothing was approved', 'BLOCKED'); return; }
  const packs = await vetPacks();
  const waiting = packs.filter((p) => !isLive(p));
  const target = VERSION_ID ? packs.find((p) => sameId(p.id, VERSION_ID)) : (waiting.length === 1 ? waiting[0] : null);
  if (!target) {
    const named = waiting.map((p) => `${p.id} ${p.letterType} ${p.versionKey}`).join('; ') || 'none';
    check('VA', VERSION_ID ? `no Veterinary pack has id ${VERSION_ID}` : `${waiting.length} Veterinary pack(s) wait for approval; name one in version_id (${named})`, 'BLOCKED');
    return;
  }
  try {
    // The normal approval call (the governance endpoint the admin UI uses); it refuses a pack without rules or owner evidence.
    const approved = await admin.post(`${PACKS}/${target.id}/approve`, {});
    check('VA', `pack ${target.id} (${target.letterType}, ${target.versionKey}): ${approved?.status}, candidate-facing ${approved?.candidateFacing}`,
      approved?.status === 'Approved' && approved?.candidateFacing === true);
  } catch (error) {
    check('VA', `pack ${target.id} approval refused: ${error?.code ?? 'error'} (HTTP ${error?.status ?? '?'}) ${error?.detail ?? message(error)}`, 'FAIL');
  }
  await vetStatus();
}

// ───────────────────────── approve-pharmacy (owner in chat, 10 Dec 2026: "approve both pharmacy letters") ─────────────────────────
// Exactly the two versions the independent review passed on 9 Dec 2026. Each must still be its asset's newest version and a review PASS;
// the normal approval endpoint then refuses anything that is not clean (no override reason is ever sent). Never stages or publishes.
const PHARMACY_APPROVE = [
  ['inhaler', 'd92745497c7e494f964d0d5ca76f205d'],
  ['ankle', 'cfba9c44160b4575a9d1dd68766148fd'],
];

async function approvePharmacy() {
  if (!VET_APPROVE) { check('AP', 'refused: approve-pharmacy needs confirm_vet_approve=yes; nothing was approved', 'BLOCKED'); return; }
  report.data.approvePharmacy = {};
  for (const [label, versionId] of PHARMACY_APPROVE) {
    await section(`AP ${label}`, async () => {
      const detail = await admin.get(`${AICC}/versions/${versionId}`);
      const version = detail.version ?? {};
      const asset = await admin.get(`${AICC}/assets/${version.assetId}`);
      const newest = [...(asset.versions ?? [])].sort((a, b) => b.versionNumber - a.versionNumber)[0];
      if (!sameId(newest?.id, versionId)) { check('AP1', `${label}: ${versionId} is no longer the newest version (v${newest?.versionNumber} ${newest?.id}); nothing was approved`, 'BLOCKED'); return; }
      if (!detail.hashVerified) { check('AP1', `${label}: content hash not verified; nothing was approved`, 'BLOCKED'); return; }
      if (!['pass', 'pass_with_minor_findings'].includes(version.status)) {
        check('AP1', `${label} v${version.versionNumber}: status ${version.status}, not a review PASS; nothing was approved`, version.status === 'approved' ? 'INFO' : 'BLOCKED');
        return;
      }
      try {
        const outcome = await admin.post(`${AICC}/versions/${versionId}/approve`, {});
        report.data.approvePharmacy[label] = outcome;
        check('AP2', `${label} v${version.versionNumber} ${versionId}: ${outcome?.version?.status}, approvals ${outcome?.approvalsRecorded}/${outcome?.approvalsRequired}, override ${outcome?.isOverride}`,
          outcome?.isOverride === false && (outcome?.version?.status === 'approved' || outcome?.approvalsRecorded < outcome?.approvalsRequired));
      } catch (error) {
        check('AP2', `${label} approval refused: ${error?.code ?? 'error'} (HTTP ${error?.status ?? '?'}) ${error?.detail ?? message(error)}`, 'FAIL');
      }
      report.data.versions ??= {};
      await versionState(`pharmacy ${label}`, versionId);
    });
  }
}

// ───────────────────────── publish-pharmacy (owner in chat, 10 Dec 2026: "Yes, publish both") ─────────────────────────
// The Writing Factory publish card's own steps for the two approved Pharmacy letters: create the draft learner task, record the website
// editorial sign-off from the Factory evidence (approval + independent review), stage, then publish to the website task. Every website
// gate still decides. The reader relationship and function are the plan's own suggestions unless QA_PUBLISH_CHOICES (temporary secret,
// JSON { label: { relationship, function, flags: { flagKey: disposition } } }) names them; with an unanswered editorial flag or no
// suggestion the phase stops after the draft task and prints the flag codes (their text is in the encrypted evidence only).
async function publishPharmacy() {
  if (!VET_APPROVE) { check('PB', 'refused: publish-pharmacy needs confirm_vet_approve=yes; nothing was created or published', 'BLOCKED'); return; }
  let choices = {};
  try { choices = JSON.parse(process.env.QA_PUBLISH_CHOICES || '{}') ?? {}; } catch { choices = {}; }
  report.data.publishPharmacy = {};
  for (const [label, versionId] of PHARMACY_APPROVE) {
    await section(`PB ${label}`, async () => {
      await publishLetter(label, versionId, (report.data.publishPharmacy[label] = {}), choices[label] ?? {},
        'Owner instruction in chat, 10 Dec 2026: "Yes, publish both" (after "approve both pharmacy letters").');
    });
  }
}

async function publishLetter(label, versionId, entry, mine, signOffNote) {
  const WR = `${AICC}/writing/versions/${versionId}`;
  let plan = await admin.get(`${WR}/publish-plan`);
  entry.planBefore = plan;
  if (plan.versionStatus === 'published') { check('PB4', `${label}: version already published`, 'INFO'); return; }
  if (plan.versionStatus !== 'approved' && plan.versionStatus !== 'staged' && plan.versionStatus !== 'published') {
    check('PB1', `${label}: version is ${plan.versionStatus}, not approved; nothing was done`, 'BLOCKED'); return;
  }
  if (!plan.scenarioId) {
    plan = await admin.post(`${WR}/prepare-task`, {});
    entry.prepared = plan;
    check('PB1', `${label}: draft learner task ${plan.scenarioId} (${plan.internalCode}) created; Model Answer ${plan.modelAnswerStatus}, ${plan.modelAnswerWords} words, ${plan.taskNoteLines}/${plan.factoryNoteLines} note lines`, Boolean(plan.scenarioId));
  } else {
    check('PB1', `${label}: learner task ${plan.scenarioId} already exists (${plan.taskStatus})`, 'INFO');
  }
  const so = plan.signOff;
  say(`    sign-off: state ${so?.state}, allows ${so?.allowsPublishing}, reader ${so?.readerRelationship}, suggested ${so?.suggestedRelationship || '-'} / ${so?.suggestedFunction || '-'}, flags ${(so?.flags ?? []).map((f) => `${f.key}:${f.code}`).join(', ') || 'none'}`);
  for (const b of plan.publishBlockers ?? []) say(`    blocker: ${b.length > 160 ? `${b.slice(0, 160)}...` : b}`);
  // With the sign-off switch off (so.required false) a version the Factory evidence cannot sign off is published without one, never with an invented one.
  if (so && !so.allowsPublishing && so.required === false && !so.canRecord) {
    check('PB2', `${label}: published without a website sign-off: ${so.refusal}`, 'INFO');
  } else if (so && !so.allowsPublishing) {
    const relationship = mine.relationship || so.suggestedRelationship;
    const fn = mine.function || so.suggestedFunction;
    const flags = so.flags ?? [];
    const dispositions = mine.flags ?? {};
    const unanswered = flags.filter((f) => !String(dispositions[f.key] ?? '').trim());
    if (!relationship || !fn || unanswered.length) {
      check('PB2', `${label}: stopped before the sign-off: ${!relationship ? 'no reader relationship; ' : ''}${!fn ? 'no function; ' : ''}${unanswered.length} editorial flag(s) need a written disposition (${unanswered.map((f) => f.code).join(', ') || '-'})`, 'BLOCKED');
      return;
    }
    if (!so.canRecord) { check('PB2', `${label}: the sign-off cannot be recorded: ${so.refusal}`, 'BLOCKED'); return; }
    plan = await admin.post(`${WR}/record-signoff`, {
      recipientRelationship: relationship, functionalType: fn, flagDispositions: dispositions, confirmed: true,
      note: signOffNote,
    });
    entry.signedOff = plan;
    check('PB2', `${label}: website sign-off recorded (${relationship} / ${fn}); state ${plan.signOff?.state}`, plan.signOff?.allowsPublishing === true);
  }
  if ((plan.publishBlockers ?? []).length) { check('PB3', `${label}: ${plan.publishBlockers.length} publish blocker(s) remain; not staged`, 'BLOCKED'); return; }
  const detail = await admin.get(`${AICC}/versions/${versionId}`);
  if (detail.version?.status === 'approved') {
    const staged = await admin.post(`${AICC}/versions/${versionId}/stage`, {});
    check('PB3', `${label}: staged (${staged?.status})`, staged?.status === 'staged');
  }
  const published = await admin.post(`${AICC}/versions/${versionId}/publish`, { targets: [{ kind: 'website_task', ref: plan.scenarioId }] });
  entry.published = published;
  const after = await admin.get(`${WR}/publish-plan`);
  entry.planAfter = after;
  check('PB4', `${label}: ${published?.status}; task ${after.scenarioId} ${after.taskStatus}, Model Answer ${after.modelAnswerStatus}, candidate-visible ${after.modelAnswerVisible}`,
    published?.status === 'published' && after.taskStatus === 'published' && after.modelAnswerVisible === true);
}

// ───────────────────────── Veterinary closeout (owner handoff 11 Dec 2026) ─────────────────────────
// Five Veterinary case-note sets come from the temporary secret QA_VET_INPUT [{ id, title, letterType, setting, recipientName, ..., lines[] }], deleted after
// the run (never in the repository). vet-import (free) creates the Writing Factory assets; vet-answer (paid) writes each Model Answer from the case notes
// alone; vet-review (paid) runs the standard independent review; vet-edit (free) saves reviewed wording fixes from QA_VET_EDITS as new draft versions;
// vet-publish (confirm_vet_approve=yes) approves only a clean review PASS (never an override) and runs the publish card's own steps. version_id, when
// given, is a comma-separated filter of case ids (for example VET-02,VET-04). Titles, texts and finding messages stay in the encrypted evidence.
const jsonEnv = (name, fallback) => { try { return JSON.parse(process.env[name] || '') ?? fallback; } catch { return fallback; } };
function vetCases() {
  const only = String(VERSION_ID ?? '').split(',').map((x) => x.trim()).filter(Boolean);
  const cases = jsonEnv('QA_VET_INPUT', []).filter((c) => !only.length || only.includes(c.id));
  if (!cases.length) check('VC0', 'needs the temporary secret QA_VET_INPUT; nothing was done', 'BLOCKED');
  return cases;
}
const vetAssetsByTitle = async () => new Map(((await admin.get(`${AICC}/assets?skill=writing&take=500`))?.items ?? []).filter((a) => !a.isArchived).map((a) => [a.title, a]));
async function newestVersion(assetId) {
  const asset = await admin.get(`${AICC}/assets/${assetId}`);
  return [...(asset.versions ?? [])].sort((a, b) => b.versionNumber - a.versionNumber)[0];
}
async function versionContent(versionId) {
  const detail = await admin.get(`${AICC}/versions/${versionId}`);
  return { detail, content: JSON.parse(detail.contentJson ?? '{}') };
}
const answerSentences = (content) => content?.modelAnswer?.sentences ?? [];
const answerText = (content) => answerSentences(content).map((s) => s.text).join(' ');
async function eachVetCase(ref, run) {
  const cases = vetCases();
  if (!cases.length) return;
  const assets = await vetAssetsByTitle();
  for (const c of cases) {
    await section(`${ref} ${c.id}`, async () => {
      const asset = assets.get(c.title);
      if (!asset && ref !== 'VI') { check(`${ref}1`, `${c.id}: not imported yet`, 'BLOCKED'); return; }
      await run(c, asset);
    });
  }
}

async function vetImport() {
  report.data.vetImport = {};
  await eachVetCase('VI', async (c, existing) => {
    if (existing) { check('VI1', `${c.id}: already imported as asset ${existing.id}`, 'INFO'); return; }
    const extraction = await admin.post(`${AICC}/writing/import/text`, { text: c.lines.join('\n'), paperScan: false });
    const detail = await admin.post(`${AICC}/writing/import/${extraction.id}/confirm`, {
      profession: 'Veterinary', letterType: c.letterType, setting: c.setting, title: c.title, recipientName: c.recipientName, recipientRole: c.recipientRole,
      knowsPatient: c.knowsPatient, recipientAddress: c.recipientAddress, taskInstruction: c.taskInstruction, writerRole: c.writerRole, todayDate: c.todayDate,
      purpose: c.purpose, lines: c.lines.map((text) => ({ text })), confirmed: true,
    });
    const version = await newestVersion(detail.asset.id);
    report.data.vetImport[c.id] = { assetId: detail.asset.id, versionId: version.id, sourceHash: extraction.textHash ?? null };
    check('VI1', `${c.id}: imported as asset ${detail.asset.id}, version ${version.id} (${version.status}), ${c.lines.length} case-note line(s)`, true);
  });
}

/** Open findings of a version (code checks and reviews): codes in the log, the full text in the evidence. */
async function openFindings(id, versionId) {
  const view = await adminTry(`${AICC}/versions/${versionId}/reviews`);
  const open = (view?.findings ?? []).filter((f) => f.status === 'open');
  (report.data.vetFindings ??= {})[id] = { versionId, findings: open };
  printFindings(open, `    ${id}`);
  return open;
}

async function vetAnswer() {
  report.data.vetAnswer = {};
  const started = [];
  // A job a deploy interrupted is cancelled first, so it can never resume later and write a second answer.
  for (const jobId of jsonEnv('QA_VET_EDITS', {}).cancelJobs ?? []) {
    const result = await admin.post(`${AICC}/jobs/${jobId}/cancel`, {}).catch((error) => ({ error: message(error) }));
    check('VG0', `job ${jobId}: ${result.error ?? result.job?.status}`, result.error ? 'INFO' : 'PASS');
  }
  await eachVetCase('VG', async (c, asset) => {
    // version_id=VET-02+VET-04 limits the run to those cases (to prove one call before paying for all).
    if (VERSION_ID && !VERSION_ID.split('+').includes(c.id)) return;
    const newest = await newestVersion(asset.id);
    const { content } = await versionContent(newest.id);
    if (answerText(content)) {
      check('VG1', `${c.id}: version ${newest.id} (${newest.status}) already has a Model Answer`, 'INFO');
      (report.data.vetAnswer[c.id] = { versionId: newest.id, content, versionStatus: newest.status });
      await openFindings(c.id, newest.id);
      return;
    }
    const result = await withSpend('VG1', (confirmSpend) => admin.post(`${AICC}/writing/generate-now`,
      { profession: 'Veterinary', letterType: c.letterType, count: 1, mode: 'writing_model_answer', sourceVersionId: newest.id, confirmSpend }));
    const job = result.jobs?.[0]?.job;
    check('VG1', `${c.id}: answer-only job ${job?.id} (${job?.status}) from source ${newest.id}; estimate ${usd(result.estimate?.totalUsd)}`, 'INFO');
    if (job?.id) started.push({ id: c.id, jobId: job.id });
  });
  const open = new Set(started);
  const deadline = Date.now() + 150 * 60_000; // a 25-minute call limit, up to three attempts a case
  while (open.size && Date.now() < deadline) {
    await sleep(20_000);
    for (const s of [...open]) {
      const detail = await adminTry(`${AICC}/jobs/${s.jobId}`);
      if (!['completed', 'failed', 'cancelled', 'blocked', 'paused'].includes(detail?.job?.status)) continue;
      open.delete(s);
      const versionId = detail.job.resultAssetVersionId;
      const out = (report.data.vetAnswer[s.id] = { jobId: s.jobId, status: detail.job.status, versionId, spentUsd: detail.spentUsd, job: detail });
      let answer = '';
      if (versionId) {
        const view = await versionContent(versionId);
        out.content = view.content;
        out.versionStatus = view.detail.version?.status;
        answer = answerText(view.content);
      }
      if (versionId) await openFindings(s.id, versionId);
      check('VG2', `${s.id}: job ${s.jobId} ${detail.job.status}; version ${versionId ?? '-'} ${out.versionStatus ?? ''}; ${words(answer)} words; cost ${usd(detail.spentUsd)}`, detail.job.status === 'completed' && Boolean(answer));
    }
  }
  for (const s of open) check('VG2', `${s.id}: job ${s.jobId} was still running after 150 minutes`, 'BLOCKED');
}

async function vetReview() {
  report.data.vetReview = {};
  const started = [];
  await eachVetCase('VR', async (c, asset) => {
    const newest = await newestVersion(asset.id);
    let status = newest.status;
    const { content } = await versionContent(newest.id);
    if (!answerText(content)) { check('VR1', `${c.id}: the newest version has no Model Answer`, 'BLOCKED'); return; }
    if (status === 'draft') {
      const outcome = await admin.post(`${AICC}/versions/${newest.id}/validate`, {});
      status = outcome.status;
      check('VR1', `${c.id}: code validation of ${newest.id}: ${status}, ${outcome.issues} issue(s)`, status === 'code_validated' ? 'INFO' : 'BLOCKED');
      report.data.vetReview[c.id] = { validation: outcome };
    }
    const existing = ((await admin.get(`${AICC}/versions/${newest.id}/reviews`)).runs ?? []).filter((r) => r.profile === 'standard' && r.status === 'completed');
    if (existing.length) { check('VR2', `${c.id}: version ${newest.id} (${status}) is already reviewed: ${existing[0].result}`, 'INFO'); started.push({ id: c.id, versionId: newest.id, runId: existing[0].id }); return; }
    if (status !== 'code_validated') { check('VR2', `${c.id}: version ${newest.id} is ${status}; no review was started`, 'BLOCKED'); return; }
    const bundleId = (await factoryPointer()).pointer?.bundleId;
    const run = await withSpend('VR2', (confirmSpend) => admin.post(`${AICC}/versions/${newest.id}/review`, { profile: 'standard', bundleId, confirmSpend, allowFallback: false, batch: false }));
    check('VR2', `${c.id}: standard review ${run.id} started on ${newest.id}; reviewers: ${(run.requiredRoles ?? []).join(', ')}`, 'INFO');
    started.push({ id: c.id, versionId: newest.id, runId: run.id });
  });
  const open = new Set(started);
  const deadline = Date.now() + 150 * 60_000;
  while (open.size && Date.now() < deadline) {
    for (const s of [...open]) {
      const view = await adminTry(`${AICC}/versions/${s.versionId}/reviews`);
      const run = (view?.runs ?? []).find((r) => r.id === s.runId);
      if (!run || run.status === 'queued' || run.status === 'running') continue;
      open.delete(s);
      const findings = (view.findings ?? []).filter((f) => f.reviewRunId === run.id);
      const version = (await admin.get(`${AICC}/versions/${s.versionId}`)).version;
      report.data.vetReview[s.id] = { ...report.data.vetReview[s.id], versionId: s.versionId, run, findings };
      check('VR3', `${s.id}: review ${run.id} ${run.status}, result ${run.result ?? '-'}${run.degraded ? ' DEGRADED' : ''}; version now ${version?.status}; ${findings.length} finding(s); cost ${usd(run.costUsd)}`,
        ['pass', 'pass_with_minor_findings'].includes(version?.status) ? 'PASS' : 'BLOCKED');
      printFindings(findings, `    ${s.id}`);
    }
    if (open.size) await sleep(20_000);
  }
  for (const s of open) check('VR3', `${s.id}: review ${s.runId} was still running after 150 minutes`, 'BLOCKED');
}

async function vetEdit() {
  report.data.vetEdit = {};
  const edits = jsonEnv('QA_VET_EDITS', {});
  await eachVetCase('VE', async (c, asset) => {
    const list = edits[c.id];
    if (!list?.length) return;
    const newest = await newestVersion(asset.id);
    const { content } = await versionContent(newest.id);
    // { show } reads the newest letter into the encrypted evidence and saves nothing.
    if (list.every((e) => e.show)) {
      const view = await adminTry(`${AICC}/versions/${newest.id}/reviews`);
      report.data.vetEdit[c.id] = { versionId: newest.id, content, runs: view.runs ?? [], findings: view.findings ?? [] };
      // Ids, states and times only: who made each version and who started each review.
      const who = (x) => (String(x ?? '').startsWith('auth_') ? String(x).slice(0, 17) : x ? 'other' : '-');
      for (const v of [...((await admin.get(`${AICC}/assets/${asset.id}`)).versions ?? [])].sort((a, b) => a.versionNumber - b.versionNumber).slice(-8)) {
        const runs = (await admin.get(`${AICC}/versions/${v.id}/reviews`)).runs ?? [];
        say(`    ${c.id} v${v.versionNumber} ${v.id.slice(0, 8)} ${v.status} by ${who(v.author)} ${String(v.createdAt).slice(11, 19)} from ${String(v.parentVersionId ?? '-').slice(0, 8)}; reviews: ${runs.map((r) => `${r.id.slice(0, 8)} ${r.status}/${r.result ?? '-'} r${r.round} by ${who(r.startedBy)} ${String(r.startedAt).slice(11, 19)}`).join(' | ') || 'none'}`);
      }
      check('VE1', `${c.id}: ${newest.id} read; nothing saved`, 'INFO'); return;
    }
    const sentences = answerSentences(content);
    for (const [i, e] of list.entries()) {
      // { old, next } replaces text inside the one sentence that holds it; { remove: old } drops that sentence; { after: old, text } adds one beside it.
      // { note } records why in the version's private record and leaves the letter alone: a fresh version the checks can run on again.
      // { sentences } replaces the whole body; each entry carries its paragraph, role, text and case-note line numbers.
      if (e.sentences) { sentences.splice(0, sentences.length, ...e.sentences.map((x, n) => ({ id: `S${n + 1}`, ...x }))); continue; }
      if (e.note) { const g = (content._generation ??= {}); g.notes = [...(g.notes ?? []), e.note]; continue; }
      const needle = e.old ?? e.remove ?? e.after;
      const at = sentences.map((s, n) => [s, n]).filter(([s]) => s.text.includes(needle));
      if (at.length !== 1) { check('VE1', `${c.id}: edit ${i + 1} matches ${at.length} sentences; nothing was saved`, 'BLOCKED'); return; }
      const [sentence, n] = at[0];
      if (e.remove !== undefined) sentences.splice(n, 1);
      else if (e.after !== undefined) sentences.splice(n + 1, 0, { ...sentence, id: `${sentence.id}b${i}`, text: e.text });
      else sentence.text = sentence.text.replace(e.old, () => e.next);
    }
    const added = await admin.post(`${AICC}/assets/${asset.id}/versions`, { contentJson: JSON.stringify(content) });
    const outcome = await admin.post(`${AICC}/versions/${added.id}/validate`, {});
    report.data.vetEdit[c.id] = { parent: newest.id, versionId: added.id, content, validation: outcome };
    check('VE1', `${c.id}: v${added.versionNumber} ${added.id} saved (${list.length} edit(s), ${words(answerText(content))} words); code validation ${outcome.status}, ${outcome.issues} issue(s)`, outcome.status === 'code_validated');
  });
}

async function vetPublish() {
  if (!VET_APPROVE) { check('VP', 'refused: vet-publish needs confirm_vet_approve=yes; nothing was approved or published', 'BLOCKED'); return; }
  const choices = jsonEnv('QA_PUBLISH_CHOICES', {});
  report.data.vetPublish = {};
  await eachVetCase('VP', async (c, asset) => {
    const newest = await newestVersion(asset.id);
    let status = (await admin.get(`${AICC}/versions/${newest.id}`)).version?.status;
    if (['pass', 'pass_with_minor_findings'].includes(status)) {
      const outcome = await admin.post(`${AICC}/versions/${newest.id}/approve`, {});
      check('VP1', `${c.id}: ${newest.id} approval ${outcome?.version?.status}, ${outcome?.approvalsRecorded}/${outcome?.approvalsRequired}, override ${outcome?.isOverride}`, outcome?.isOverride === false);
      status = outcome?.version?.status;
    }
    if (!['approved', 'staged', 'published'].includes(status)) { check('VP1', `${c.id}: ${newest.id} is ${status}, not a clean review PASS; nothing was published`, 'BLOCKED'); return; }
    await publishLetter(c.id, newest.id, (report.data.vetPublish[c.id] = {}), choices[c.id] ?? {},
      'Owner handoff of 11 Dec 2026: "Dr Ahmed authorises the necessary generation, independent review, assessment, correction and publication costs for these five cases." Sign-off from the Factory approval and independent review; flag dispositions written by the harness run.');
  });
}

// ───────────────────────── speaking-cards (owner handoff 11 Dec 2026) ─────────────────────────
// Read only unless confirm_vet_approve=yes: every published Speaking card of all twelve professions is checked for its candidate role, a role-player
// label that contradicts the hidden card (a parent or carer labelled Patient), a missing task list or hidden card, and doctor framing on a non-Medicine
// card. With confirm_vet_approve=yes the two doctor-framed Nursing free-practice cards are swapped for published Nursing cards with no doctor framing
// (reversible catalogue change) and the one parent card labelled Patient gets the label Parent.
const CARD_ROLE = {
  medicine: /doctor|physician|\bgp\b|general practitioner|medical|registrar|resident|surgeon/i, nursing: /nurs|midwi/i, dentistry: /dent/i, pharmacy: /pharmac/i,
  physiotherapy: /physio/i, veterinary: /vet/i, dietetics: /diet|nutrition/i, 'occupational-therapy': /occupational/i, optometry: /optom/i,
  podiatry: /podiat/i, radiography: /radiograph|sonograph/i, 'speech-pathology': /speech/i,
};
const NURSING_SWAP = [['rpc-fd92', 'rpc-2ac6']];
const PARENT_LABEL = ['rpc-25a027978e87', 'rpc-18905e6677b2', 'rpc-18cea6b865f9', 'rpc-50ac1ceee974', 'rpc-afdc041e655d', 'rpc-d494ba5ea336'];
const PHARMACIST_ROLE = ['rpc-f5253f59145c', 'rpc-cb0e7a580052'];

async function speakingCards() {
  const out = (report.data.cards = { professions: {}, flagged: [], full: {} });
  const byPrefix = {};
  for (const [profession, role] of Object.entries(CARD_ROLE)) {
    const list = listOf(await admin.get(`/v1/admin/speaking/role-play-cards?professionId=${profession}&status=published`));
    const flagged = [];
    for (const summary of list) {
      const c = await admin.get(`/v1/admin/speaking/role-play-cards/${summary.cardId}`);
      if (profession === 'nursing') byPrefix[String(c.cardId).slice(0, 8)] = c;
      const script = c.interlocutorScript;
      const issues = [];
      if (!role.test(String(c.candidateRole ?? ''))) issues.push(`candidate role "${clip(c.candidateRole, 40)}"`);
      if (!(c.tasks ?? []).some((t) => norm(t))) issues.push('no candidate tasks');
      if (!script) issues.push('no hidden role-player card');
      else if (/patient/i.test(String(c.interlocutorRole ?? '')) && /^you are (the |a )?(parent|mother|father|son|daughter|carer)\b/i.test(norm(script.patientBackground))) issues.push('role-player labelled Patient but the hidden card is a parent or carer');
      if (profession !== 'medicine' && /^(a|your) (general practitioner|gp|doctor) (has )?(asked|referred)/i.test(norm(c.background))) issues.push('opens with a doctor instruction');
      if (issues.length) out.full[c.cardId] = c;
      if (issues.length) flagged.push({ id: c.cardId, role: c.candidateRole, other: c.interlocutorRole, setting: c.setting, issues });
    }
    out.professions[profession] = { published: list.length, flagged: flagged.length };
    out.flagged.push(...flagged.map((f) => ({ profession, ...f })));
    check(`SC-${profession}`, `${profession}: ${list.length} published card(s), ${flagged.length} flagged`, flagged.length ? 'INFO' : 'PASS');
    for (const f of flagged) say(`    ${f.id}: ${f.issues.join('; ')}`);
  }

  const items = listOf(await admin.get('/v1/admin/free-practice/trial/content')).filter((i) => i.skill === 'speaking' && i.professionId === 'nursing');
  out.nursingCatalogueBefore = items;
  for (const i of items) out.full[i.contentId] ??= await admin.get(`/v1/admin/speaking/role-play-cards/${i.contentId}`);
  say(`  nursing free cards: ${items.map((i) => String(i.contentId).slice(0, 8)).join(', ')}`);
  if (!VET_APPROVE) return;
  for (const [from, to] of NURSING_SWAP) {
    const old = items.find((i) => String(i.contentId).startsWith(from));
    const next = byPrefix[to];
    if (!old) { check(`SW-${from}`, `${from} is not in the Nursing free cards; nothing changed for it`, 'INFO'); continue; }
    if (!next) { check(`SW-${from}`, `${to} is not a published Nursing card; nothing changed`, 'BLOCKED'); continue; }
    // The catalogue holds at most three approved items per profession and skill: the old one leaves first and comes back if the new one is refused.
    await admin.del(`/v1/admin/free-practice/trial/content/${old.id}`);
    try {
      await admin.post('/v1/admin/free-practice/trial/content', { skill: 'speaking', professionId: 'nursing', contentId: next.cardId, approve: true });
    } catch (error) {
      await admin.post('/v1/admin/free-practice/trial/content', { skill: 'speaking', professionId: 'nursing', contentId: old.contentId, approve: true });
      throw error;
    }
    check(`SW-${from}`, `Nursing free card ${from} replaced by ${to} (${next.candidateRole} / ${next.interlocutorRole}, ${next.setting})`, 'PASS');
  }
  out.labelFixes = [];
  const fixes = [
    ...PARENT_LABEL.map((prefix) => ({ prefix, field: 'interlocutorRole', value: 'Parent', ok: (c) => /patient/i.test(String(c.interlocutorRole)) && /^you are the (parent|mother|father)\b/i.test(norm(c.interlocutorScript?.patientBackground)) })),
    ...PHARMACIST_ROLE.map((prefix) => ({ prefix, field: 'candidateRole', value: 'Pharmacist', ok: (c) => /^client$/i.test(norm(c.candidateRole)) && /^you are speaking to\b/i.test(norm(c.background)) })),
  ];
  for (const fix of fixes) {
    const id = Object.keys(out.full).find((k) => k.startsWith(fix.prefix));
    const card = id ? out.full[id] : null;
    if (!card || !fix.ok(card)) { check(`SW-${fix.prefix}`, `${fix.prefix}: not in the state the fix was checked against; nothing changed`, 'INFO'); continue; }
    const updated = await admin.patch(`/v1/admin/speaking/role-play-cards/${id}`, { [fix.field]: fix.value });
    out.labelFixes.push({ id, field: fix.field, before: card[fix.field], after: updated?.[fix.field], status: updated?.status });
    check(`SW-${fix.prefix}`, `${fix.prefix}: ${fix.field} ${card[fix.field]} -> ${updated?.[fix.field]}; status ${updated?.status}`, updated?.[fix.field] === fix.value && String(updated?.status).toLowerCase() === 'published');
  }
  out.nursingCatalogueAfter = listOf(await admin.get('/v1/admin/free-practice/trial/content')).filter((i) => i.skill === 'speaking' && i.professionId === 'nursing');
  check('SW-end', `nursing free cards now: ${out.nursingCatalogueAfter.map((i) => String(i.contentId).slice(0, 8)).join(', ')}`, out.nursingCatalogueAfter.length === items.length);
}

// ───────────────────────── vet-accept (owner handoff 11 Dec 2026; paid) ─────────────────────────
// One disposable Veterinary learner: the five published tasks are listed and open in Writing Practice, no Model Answer text reaches the learner before
// submission (task view and exported Stimulus PDF), the five supplied sample responses (QA_VET_INPUT) are assessed through the normal route, the answer is
// shown afterwards, and three tasks are added to the Free Practice catalogue (confirm_vet_approve=yes).
const flatText = (text) => String(text ?? '').replace(/[’‘]/g, "'").replace(/\s+/g, ' ').toLowerCase();
const answerLines = (answer) => String(answer ?? '').split(/(?<=[.!?])\s+/).map(flatText).filter((s) => s.length > 40);
// A Model Answer sentence counts only from a word boundary: "our clinic lacks…" must not match the notes' "your clinic lacks…".
const holdsLine = (text, line) => new RegExp(`(?<![\\p{L}\\p{N}])${line.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}`, 'u').test(text);

async function vetAccept() {
  const cases = vetCases();
  if (!cases.length) return;
  const out = (report.data.vetAccept = { cases: {} });
  const published = listOf(await admin.get('/v1/admin/writing/tasks?profession=veterinary&status=published&pageSize=200'));
  const items = [];
  for (const c of cases) {
    const task = published.find((t) => t.title === c.title);
    if (!task) { check(`AV1-${c.id}`, `${c.id}: no published task`, 'BLOCKED'); continue; }
    const model = await admin.get(`/v1/admin/writing/tasks/${task.id}/model-answer`);
    items.push({ c, task, answer: model?.modelAnswerText ?? model?.text ?? model?.answer?.modelAnswerText ?? '' });
  }
  if (!items.length) return;
  const learner = await qaLearner('vetlearner', 'veterinary');
  await api.setWritingCredits(admin, learner.userId, 20, iso(Date.now() + 2 * 86_400_000));
  const list = await learner.call('GET', '/v1/writing/scenarios?pageSize=100');
  const listed = JSON.stringify(list.json ?? {});
  check('AV2', `the Veterinary learner's Writing Practice list (HTTP ${list.status}) holds ${items.filter((i) => listed.includes(i.task.id)).length}/${items.length} of the five tasks`, list.ok && items.every((i) => listed.includes(i.task.id)));

  for (const item of items) {
    const { c, task } = item;
    const entry = (out.cases[c.id] = { taskId: task.id });
    await section(`AV ${c.id}`, async () => {
      const view = await learner.call('GET', `/v1/writing/scenarios/${task.id}`);
      const full = await admin.get(`/v1/admin/writing/tasks/${task.id}`);
      const res = await fetch(`${API_URL}/v1/media/${full.stimulusPdfMediaAssetId}/content`, { headers: { ...learner.call.headers }, signal: AbortSignal.timeout(120_000) });
      const bytes = Buffer.from(await res.arrayBuffer());
      const file = join(mkdtempSync(join(tmpdir(), 'aicc-vet-')), 'stimulus.pdf');
      writeFileSync(file, bytes);
      const pdfText = flatText(execFileSync('pdftotext', ['-enc', 'UTF-8', file, '-'], { encoding: 'utf8' }));
      const lines = answerLines(item.answer);
      const inView = lines.filter((l) => holdsLine(flatText(JSON.stringify(view.json ?? {})), l)).length;
      const inPdf = lines.filter((l) => holdsLine(pdfText, l)).length;
      const notes = c.lines.filter((l) => l.length > 40);
      const carried = notes.filter((l) => pdfText.includes(flatText(l))).length;
      entry.stimulus = { status: res.status, bytes: bytes.length, mediaAssetId: full.stimulusPdfMediaAssetId, sha256: createHash('sha256').update(bytes).digest('hex'), noteLinesCarried: `${carried}/${notes.length}` };
      entry.answerSentences = lines.length;
      check(`AV3-${c.id}`, `${c.id}: task opens HTTP ${view.status}; Stimulus PDF HTTP ${res.status} ${bytes.length} bytes carrying ${carried}/${notes.length} long note lines; Model Answer sentences before submission: ${inView} in the task view, ${inPdf} in the PDF (of ${lines.length})`,
        view.ok && res.status === 200 && lines.length > 0 && inView === 0 && inPdf === 0);
      const created = await learner.call('POST', '/v1/writing/submissions', {
        scenarioId: task.id, mode: 'practice', letterContent: c.sample, wordCount: c.sample.split(/\s+/).filter(Boolean).length, timeSpentSeconds: 2100,
        inputSource: 'typed', submitTrigger: 'manual_confirmed', idempotencyKey: `vet-${RUN_KEY}-${c.id}`,
      });
      item.submissionId = created.json?.id ?? null;
      item.startedMs = Date.now();
      entry.submittedAt = iso(item.startedMs);
      entry.submissionId = item.submissionId;
      check(`AV4-${c.id}`, `${c.id}: sample response submitted, HTTP ${created.status} ${created.json?.code ?? ''}`, created.ok && Boolean(item.submissionId));
    });
  }

  const open = new Set(items.filter((i) => i.submissionId));
  const deadline = Date.now() + 40 * 60_000;
  while (open.size && Date.now() < deadline) {
    await sleep(20_000);
    for (const item of [...open]) {
      const submission = await learner.call('GET', `/v1/writing/submissions/${item.submissionId}`);
      const view = await learner.call('GET', `/v1/writing/submissions/${item.submissionId}/assessment-v11`);
      const status = String(submission.json?.status ?? '').toLowerCase();
      const released = view.ok && JSON.stringify(view.json).includes('"criteria"') && /graded|completed|released/.test(status);
      if (!released && !/failed/.test(status)) continue;
      open.delete(item);
      const entry = out.cases[item.c.id];
      entry.seconds = Math.round((Date.now() - item.startedMs) / 1000);
      entry.minutes = Math.round(entry.seconds / 60);
      entry.status = status;
      entry.view = view.json;
      entry.report = await adminTry(`/v1/admin/writing/assessment-v11/reports/${item.submissionId}`);
      const r = entry.report ?? {};
      const criteria = (r.criteria ?? []).map((x) => `${x.criterionCode} ${x.score}/${x.maximumScore}`);
      const shown = flatText(JSON.stringify(view.json ?? {}));
      const answerShown = answerLines(item.answer).some((l) => holdsLine(shown, l));
      entry.answerShownAfter = answerShown;
      check(`AV5-${item.c.id}`, `${item.c.id}: ${status} after ${entry.minutes} min (${entry.seconds}s from ${entry.submittedAt.slice(11, 19)}); score ${r.estimatedPracticeScore ?? '-'}/500 (${r.gradeBand ?? '-'}); ${criteria.length} criteria: ${criteria.join(', ')}; review ${r.reviewStatus ?? r.status ?? '-'}; Model Answer shown after submission: ${answerShown}`,
        released && criteria.length === 6 && answerShown);
    }
  }
  for (const item of open) check(`AV5-${item.c.id}`, `${item.c.id}: not released within 40 minutes`, 'BLOCKED');
  out.credits = await api.creditSnapshot(admin, learner.userId);
  const usage = await usageRows(learner.userId, Date.now() - 2 * 3_600_000, Date.now() + 60_000);
  out.usage = usage;
  say('  AI usage rows of the synthetic learner:');
  printUsage(usage);
  const left = (await learner.call('GET', '/v1/writing/paper/availability')).json?.remainingAssessments;
  check('AV6', `credit movement: 20 Writing credits set, ${left ?? '?'} letter(s) still fundable after ${items.filter((i) => i.submissionId).length} submissions (snapshot in the evidence)`, 'INFO');

  if (!VET_APPROVE) return;
  const catalogue = listOf(await admin.get('/v1/admin/free-practice/trial/content')).filter((i) => i.skill === 'writing' && i.professionId === 'veterinary');
  for (const item of items.slice(0, 3)) {
    if (catalogue.some((i) => i.contentId === item.task.id)) continue;
    await admin.post('/v1/admin/free-practice/trial/content', { skill: 'writing', professionId: 'veterinary', contentId: item.task.id, approve: true });
  }
  const after = listOf(await admin.get('/v1/admin/free-practice/trial/content')).filter((i) => i.skill === 'writing' && i.professionId === 'veterinary' && i.active && i.qualityApproved && i.published);
  out.catalogue = after;
  check('AV7', `Free Practice catalogue, Veterinary Writing: ${after.length} usable item(s): ${items.slice(0, 3).map((i) => i.c.id).join(', ')}`, after.length === 3);
}

// vet-diagnose (read only): why the recent generation calls failed, from the cost ledger and the AI usage records; error messages stay in the evidence.
async function vetDiagnose() {
  // version_id=cancel:<job id>+<job id> stops my own queued or running Factory jobs first (they spend the Max quota grading uses).
  for (const jobId of VERSION_ID.startsWith('cancel:') ? VERSION_ID.slice(7).split('+').filter(Boolean) : []) {
    const result = await admin.post(`${AICC}/jobs/${jobId}/cancel`, {}).catch((error) => ({ error: message(error) }));
    check('VD0', `job ${jobId}: ${result.error ?? result.job?.status}`, result.error ? 'INFO' : 'PASS');
  }
  // Where each Claude Max account stands: usage against its own windows, and when a spent one resets.
  await adminTry('/v1/admin/ai/pipelines/overview'); // the account list is filled only when the overview refreshes it
  const pool = await adminTry('/v1/admin/ai/pipelines/accounts');
  if (pool?.error) say(`    accounts: ${pool.error}`);
  const claude = (pool?.accounts ?? []).filter((a) => /claude/i.test(a.providerCode));
  report.data.maxAccounts = claude;
  // Is there quota right now? One tiny real call per account: the usage windows above are the platform's own estimates, not Claude's.
  for (const code of ['writing-claude-sub', 'writing-claude-sub-2']) {
    const probe = await admin.post(`/v1/admin/ai/pipelines/accounts/${code}/probe-model`, { model: 'claude-opus-5-5', effort: 'xhigh' }).catch((error) => ({ message: message(error) }));
    say(`    probe ${code}: ${probe.accepted ? 'ANSWERED' : 'REFUSED'} ${probe.status ?? ''} ${probe.durationMs ?? '-'} ms | ${String(probe.message ?? '').slice(0, 300)}`);
  }
  for (const a of claude) {
    const windows = (a.windows ?? []).map((w) => `${w.label} ${w.usedPct ?? '?'}% resets ${w.resetsAt ?? '-'}`).join('; ');
    say(`    account ${a.providerCode} ${a.standing} | ${windows} | last quota error ${a.lastQuotaErrorAt ?? '-'} ${a.lastQuotaErrorKind ?? ''} cooldown until ${a.cooldownUntil ?? '-'}`);
  }
  const end = Date.now();
  const start = end - 5 * 3_600_000;
  const calls = [];
  for (let skip = 0; skip < 2000; skip += 200) {
    const page = await admin.get(`${AICC}/ledger/calls?from=${encodeURIComponent(iso(start))}&to=${encodeURIComponent(iso(end))}&skip=${skip}&take=200`);
    calls.push(...(page?.items ?? []));
    if ((page?.items ?? []).length < 200) break;
  }
  const generation = calls.filter((c) => c.kind === 'generation').reverse();
  report.data.diagnose = { calls: generation, jobs: [] };
  for (const j of ((await admin.get(`${AICC}/jobs?take=12`))?.items ?? []).filter((x) => x.kind === 'writing_model_answer').reverse()) {
    const detail = await adminTry(`${AICC}/jobs/${j.id}`);
    report.data.diagnose.jobs.push(detail);
    const step = (detail?.steps ?? []).find((x) => x.status !== 'succeeded' && x.status !== 'pending');
    say(`    job ${j.id.slice(0, 8)} ${j.status} created ${j.createdAt} ${j.errorCode ?? ''} | step ${step ? `${step.name ?? step.stepKey} ${step.status} attempt ${step.attemptCount ?? step.attempts}` : '-'}`);
  }
  for (const c of generation) {
    say(`    ${c.createdAt} job ${String(c.jobId).slice(0, 8)} ${c.provider}/${c.model} ${c.outcome} ${c.errorCode ?? ''} | ${c.failureReason ?? ''} | ${c.inputTokens} in ${c.outputTokens} out ${c.latencyMs} ms ${c.stopReason ?? ''}`);
  }
  const page = await admin.get('/v1/admin/ai/usage?pageSize=500');
  const usage = (page?.rows ?? []).filter((r) => Date.parse(r.createdAt) >= start && /aicc/i.test(`${r.featureCode} ${r.promptTemplateId}`));
  report.data.diagnose.usage = usage;
  const failed = usage.filter((r) => !/success|ok/i.test(String(r.outcome)));
  for (const r of failed.slice(0, 12)) say(`    usage ${r.createdAt} ${r.featureCode} ${r.providerId ?? '-'}/${r.model ?? '-'} ${r.outcome} ${r.errorCode ?? ''} ${r.latencyMs} ms`);
  check('VD1', `${generation.length} model-answer call(s) in the last 5 hours, ${generation.filter((c) => c.outcome !== 'ok').length} not ok; ${usage.length} Command Centre usage row(s), ${failed.length} not successful`, 'INFO');
}

// ───────────────────────── factory-max (owner in chat, 12 Dec 2026: "use claude max subscription") ─────────────────────────
// The paid Anthropic API has no credit, so the Writing Factory runs on the Claude Max subscription for the five Veterinary cases. version_id:
// show (default, read only) | max[:effort] (a copy of the live Factory bundle with writing-claude-sub in place of anthropic, at the named thinking
// effort, and the two Command Centre provider lists extended) | restore:<original bundle id>:<list keys joined by +> (the live bundle set back to the
// original content and the provider removed from the lists it was added to). Add @speaking_factory to the version_id for the Speaking Factory
// (owner, 15 Dec 2026: both factories run on Claude Max while the paid API has no credit). Creating a bundle moves the draft pointer to it, so only a staging
// pointer needs a promote.
const MAX_PROVIDER = 'writing-claude-sub'; // slot 1 is the primary account everywhere (owner, 13 Dec 2026); slot 2 is secondary only
const isMax = (p) => String(p ?? '').startsWith('writing-claude-sub');
const PROVIDER_LISTS = ['aicc.review.allowed_providers', 'aicc.billing.authorised_providers'];
let FACTORY = 'writing_generator';
const EFFORT_LEVELS = ['low', 'medium', 'high', 'xhigh', 'max'];
// A deeper effort answers more slowly than the 240 s built-in call limit allows; the Claude sidecar keeps its own 300 s limit.
const CALL_TIMEOUT_KEY = 'aicc.review.call_timeout_seconds';
const csvList = (v) => String(v ?? '').split(',').map((x) => x.trim()).filter(Boolean);
function onMax(node, effort) {
  if (Array.isArray(node)) return node.map((n) => onMax(n, effort));
  if (!node || typeof node !== 'object') return node;
  const out = Object.fromEntries(Object.entries(node).map(([k, v]) => [k, onMax(v, effort)]));
  if (out.provider === 'anthropic' || isMax(out.provider)) {
    out.provider = MAX_PROVIDER;
    if (effort) out.effort = effort;
  }
  return out;
}
async function factoryPointer() {
  const detail = await admin.get(`${AICC}/agents/${FACTORY}`);
  const pointers = detail.agent?.pointers ?? [];
  return { detail, pointer: pointers.find((p) => p.environment === 'staging') ?? pointers.find((p) => p.environment === 'draft') };
}
const factoryBundle = (id) => admin.get(`${AICC}/agents/${FACTORY}/bundles/${id}`);
/** Saves a bundle (which becomes the draft one) and, when the Factory follows staging, promotes it there. */
async function useBundle(source, label, config, policy, notes, environment) {
  const made = await admin.post(`${AICC}/agents/${FACTORY}/bundles`, {
    label, modelConfigJson: JSON.stringify(config), promptText: source.promptText, rulebookVersion: source.summary.rulebookVersion,
    reviewPolicyJson: JSON.stringify(policy), outputSchemaJson: source.outputSchemaJson, knowledgeSourcesJson: source.knowledgeSourcesJson, releaseNotes: notes,
  });
  const id = made.summary?.id ?? made.id;
  if (environment === 'staging') await admin.post(`${AICC}/agents/${FACTORY}/promote`, { bundleId: id, environment, reason: notes });
  return id;
}

async function factoryMax() {
  const [spec, factory] = (VERSION_ID || 'show').split('@');
  if (factory) FACTORY = factory;
  const [mode, ...args] = (spec || 'show').split(':');
  const out = (report.data.factoryMax = { mode, factory: FACTORY });
  const { pointer } = await factoryPointer();
  if (!pointer) { check('FM', `${FACTORY} has no staging or draft bundle`, 'BLOCKED'); return; }
  const bundle = await factoryBundle(pointer.bundleId);
  const config = JSON.parse(bundle.modelConfigJson || '{}');
  const policy = JSON.parse(bundle.reviewPolicyJson || '{}');
  const rows = await tunableRows([...PROVIDER_LISTS, CALL_TIMEOUT_KEY]);
  out.before = { callTimeoutStored: rows[CALL_TIMEOUT_KEY]?.storedValue ?? '', environment: pointer.environment, bundleId: pointer.bundleId, bundleNumber: pointer.bundleNumber, label: pointer.bundleLabel, config, policy, lists: Object.fromEntries(PROVIDER_LISTS.map((k) => [k, rows[k]?.effectiveValue ?? ''])) };
  say(`  live ${FACTORY} bundle: ${pointer.environment} -> number ${pointer.bundleNumber} (${pointer.bundleId}); generator ${config.provider}/${config.model}, effort ${config.effort ?? 'not set'}`);
  say(`  reviewers: ${Object.entries(policy.reviewers ?? {}).map(([r, c]) => `${r}=${c.provider}${c.effort ? '@' + c.effort : ''}`).join(', ')}`);
  for (const k of PROVIDER_LISTS) say(`  ${k}: ${rows[k]?.effectiveValue || '(empty)'}`);
  say(`  ${CALL_TIMEOUT_KEY}: effective ${rows[CALL_TIMEOUT_KEY]?.effectiveValue}, saved value ${rows[CALL_TIMEOUT_KEY]?.storedValue || '(none)'}`);
  if (mode === 'show') { check('FM', 'read only; nothing was changed', 'INFO'); return; }
  if (!VET_APPROVE) { check('FM', 'refused: needs confirm_vet_approve=yes', 'BLOCKED'); return; }

  if (mode === 'max') {
    const effort = args[0] ?? '';
    if (effort && !EFFORT_LEVELS.includes(effort)) { check('FM', `unknown effort ${effort}`, 'BLOCKED'); return; }
    let id = pointer.bundleId;
    // One tiny real call proves the account is signed in and takes this model and effort (the admin model probe).
    // The sidecar answers one request at a time, so a probe can wait behind a running grade: try for about ten minutes.
    let probe;
    for (let attempt = 0; attempt < 5 && probe?.accepted !== true; attempt += 1) {
      if (attempt) await sleep(30_000);
      probe = await admin.post(`/v1/admin/ai/pipelines/accounts/${MAX_PROVIDER}/probe-model`, { model: config.model, effort: effort || null }).catch((error) => ({ error: message(error) }));
    }
    out.probe = probe;
    check('FM0', `${MAX_PROVIDER} probe at ${effort || 'default'} effort: ${probe.error ?? `${probe.status} served ${probe.servedModel ?? '-'} in ${probe.durationMs ?? '?'} ms ${probe.accepted ? '' : probe.message ?? ''}`}`, probe.accepted === true);
    if (probe.accepted !== true) return;
    if (config.provider !== MAX_PROVIDER || (effort && config.effort !== effort)) {
      id = await useBundle(bundle, `Claude Max${effort ? ' ' + effort : ''} (owner, 15 Dec 2026)`, // the extra key keeps this from colliding with an earlier Max bundle: only a new bundle can move the draft pointer
        { ...onMax(config, effort), standingSince: '15 Dec 2026' }, onMax(policy, effort),
        'Copy of the live bundle on the Claude Max subscription instead of the paid API (owner in chat, 15 Dec 2026: switch both factories to Claude Max).', pointer.environment);
    }
    const added = [];
    for (const key of PROVIDER_LISTS) {
      const list = csvList(rows[key]?.effectiveValue);
      if (list.includes(MAX_PROVIDER)) continue;
      await setTunable(key, [...list, MAX_PROVIDER].join(','));
      added.push(key);
    }
    if (Number(rows[CALL_TIMEOUT_KEY]?.effectiveValue) < 1500) await setTunable(CALL_TIMEOUT_KEY, '1500');
    // Owner, 13 Dec 2026: the second account is never the primary. Spreading would give it first turns, so it stays off.
    await setTunable('ai.pool.spread_concurrent', 'false');
    const spread = (await tunableRows(['ai.pool.spread_concurrent']))['ai.pool.spread_concurrent']?.effectiveValue;
    check('FM3', `spread simultaneous work across accounts is now ${spread}`, String(spread).toLowerCase() === 'false');
    const after = await factoryPointer();
    const live = JSON.parse((await factoryBundle(after.pointer.bundleId)).modelConfigJson || '{}');
    out.after = { bundleId: after.pointer.bundleId, bundleNumber: after.pointer.bundleNumber, config: live, added };
    check('FM1', `live bundle is number ${after.pointer.bundleNumber} (${after.pointer.bundleId}): ${live.provider}/${live.model}, effort ${live.effort ?? 'not set'}; provider added now to: ${added.join(', ') || 'neither list (already there)'}`,
      after.pointer.bundleId === id && live.provider === MAX_PROVIDER && (!effort || live.effort === effort));
    await sleep(45_000);
    return;
  }

  // Owner's popup answer, 15 Dec 2026 ("Use ChatGPT"): the Gemini project is at its monthly spend cap, so the ChatGPT Business accounts take
  // Gemini's reviewer roles for these reviews. "gemini:<bundleId>" puts the previous reviewers back.
  if (mode === 'chatgpt' || mode === 'gemini') {
    const swap = (c) => (c?.provider === 'gemini-text' ? { ...c, provider: 'writing-codex-sub-2', model: 'gpt-6.1-sol', fallback: { provider: 'writing-codex-sub-3', model: 'gpt-6.1-sol' } }
      : c?.fallback?.provider === 'gemini-text' ? { ...c, fallback: { provider: 'writing-codex-sub-2', model: 'gpt-6.1-sol' } } : c);
    const source = mode === 'gemini' ? await factoryBundle(args[0]) : bundle;
    const nextPolicy = JSON.parse(source.reviewPolicyJson || '{}');
    if (mode === 'chatgpt') nextPolicy.reviewers = Object.fromEntries(Object.entries(nextPolicy.reviewers ?? {}).map(([role, c]) => [role, swap(c)]));
    const id = await useBundle(source, mode === 'chatgpt' ? 'ChatGPT as third reviewer (Gemini at its monthly cap, 15 Dec 2026)' : 'Restored: Gemini as third reviewer (15 Dec 2026)',
      { ...JSON.parse(source.modelConfigJson || '{}'), reviewerSwap: `${mode} 15 Dec 2026` }, nextPolicy, "Owner's answer, 15 Dec 2026: use ChatGPT while the Gemini project is at its monthly spending cap.", pointer.environment);
    const after = await factoryPointer();
    const live = JSON.parse((await factoryBundle(after.pointer.bundleId)).reviewPolicyJson || '{}').reviewers ?? {};
    out.after = { bundleId: after.pointer.bundleId, previousBundleId: pointer.bundleId, reviewers: live };
    check('FM4', `previous bundle ${pointer.bundleId}; live bundle ${after.pointer.bundleId}: ${Object.entries(live).map(([r, c]) => `${r}=${c.provider}`).join(', ')}`, after.pointer.bundleId === id);
    return;
  }

  if (mode === 'restore') {
    const [originalId, lists, timeoutStored] = args;
    await setTunable(CALL_TIMEOUT_KEY, timeoutStored ?? '');
    if (isMax(config.provider)) {
      const original = await factoryBundle(originalId);
      const restored = { ...JSON.parse(original.modelConfigJson || '{}'), restoredAfterMaxRun: '12 Dec 2026' };
      await useBundle(original, `Restored: same as bundle ${original.summary.number}`, restored, JSON.parse(original.reviewPolicyJson || '{}'),
        'Same content as the bundle that was live before the temporary Claude Max run (owner handoff of 11 Dec 2026).', pointer.environment);
    }
    const remove = csvList(String(lists ?? '').replace(/\+/g, ','));
    for (const key of PROVIDER_LISTS.filter((k) => remove.includes(k))) {
      await setTunable(key, csvList(rows[key]?.effectiveValue).filter((p) => !isMax(p)).join(','));
    }
    const after = await factoryPointer();
    const live = JSON.parse((await factoryBundle(after.pointer.bundleId)).modelConfigJson || '{}');
    const now2 = await tunableRows(PROVIDER_LISTS);
    out.after = { bundleId: after.pointer.bundleId, bundleNumber: after.pointer.bundleNumber, config: live, lists: Object.fromEntries(PROVIDER_LISTS.map((k) => [k, now2[k]?.effectiveValue ?? ''])) };
    check('FM2', `live bundle is number ${after.pointer.bundleNumber} on ${live.provider}/${live.model}; ${PROVIDER_LISTS.map((k) => `${k}=${now2[k]?.effectiveValue || '(empty)'}`).join('; ')}`, live.provider === 'anthropic');
  }
}

// ───────────────────────── Allied Course Materials (owner handoff 11 Dec 2026) ─────────────────────────
// vet-materials (confirm_vet_approve=yes) creates the missing Writing and Speaking profession folders, publishes the Veterinary Writing folder and the
// supplied 10-page case-and-answer PDF (from the encrypted package). Folders with no content stay Draft. materials-access (free) proves with disposable
// learners who can see and download what, then purges them.
const ALLIED = ['dentistry', 'dietetics', 'occupational-therapy', 'optometry', 'podiatry', 'radiography', 'speech-pathology', 'veterinary'];
const DISCIPLINE = { dentistry: 'Dentistry', dietetics: 'Dietetics', 'occupational-therapy': 'Occupational Therapy', optometry: 'Optometry', podiatry: 'Podiatry', radiography: 'Radiography', 'speech-pathology': 'Speech Pathology', veterinary: 'Veterinary Science' };
const VET_PDF_TITLE = 'Veterinary Writing: 5 Cases and Model Answers';
const VET_PDF_NAME = 'Veterinary_Writing_5_Cases_and_Model_Answers.pdf';
async function flatFolders() {
  const flat = [];
  const walk = (nodes, path) => {
    for (const n of Array.isArray(nodes) ? nodes : []) {
      const here = [...path, n.name];
      flat.push({ id: n.id, parentId: n.parentFolderId, depth: here.length, path: here.join(' / '), subtest: n.subtestCode, scope: n.scopeKind, profession: n.professionId, mode: n.audienceMode, status: n.status, files: n.files ?? [] });
      walk(n.folders, here);
    }
  };
  walk(await admin.get('/v1/admin/materials/folders'), []);
  return flat;
}

async function uploadPdf(bytes) {
  const start = await admin.post('/v1/admin/uploads', { originalFilename: VET_PDF_NAME, declaredMimeType: 'application/pdf', declaredSizeBytes: bytes.length, intendedRole: 'Supplementary' });
  const part = await fetch(`${API_URL}/v1/admin/uploads/${start.uploadId}/parts/1`, {
    method: 'PUT', headers: { 'X-OET-Client-Platform': 'web', Authorization: adminBearer, 'Content-Type': 'application/octet-stream' }, body: bytes, signal: AbortSignal.timeout(120_000),
  });
  if (!part.ok) throw new Error(`upload part HTTP ${part.status}`);
  return admin.post(`/v1/admin/uploads/${start.uploadId}/complete`, {});
}

async function vetMaterials() {
  if (!VET_APPROVE) { check('VM', 'refused: vet-materials needs confirm_vet_approve=yes; nothing was created or published', 'BLOCKED'); return; }
  const out = (report.data.vetMaterials = { folders: [] });
  let flat = await flatFolders();
  for (const subtest of ['writing', 'speaking']) {
    const root = flat.find((f) => f.depth === 1 && f.path.toLowerCase() === subtest);
    if (!root) { check('VM1', `no top-level ${subtest} folder was found; nothing was created for it`, 'BLOCKED'); continue; }
    for (const [i, id] of ALLIED.entries()) {
      const existing = flat.find((f) => f.parentId === root.id && f.scope === 'profession' && f.profession === id);
      if (existing) { out.folders.push({ subtest, id, folderId: existing.id, status: existing.status }); continue; }
      const made = await admin.post('/v1/admin/materials/folders', { parentFolderId: root.id, name: DISCIPLINE[id], subtestCode: subtest, scopeKind: 'profession', professionId: id, sortOrder: 20 + i });
      out.folders.push({ subtest, id, folderId: made.id, status: made.status, created: true });
      check('VM1', `${root.path} / ${DISCIPLINE[id]}: created as ${made.status} (profession ${id}, audience ${made.audienceMode})`, made.professionId === id);
    }
  }
  flat = await flatFolders();
  const target = out.folders.find((f) => f.subtest === 'writing' && f.id === 'veterinary');
  const folder = flat.find((f) => f.id === target?.folderId);
  if (!folder) { check('VM2', 'the Veterinary Writing folder was not found', 'BLOCKED'); return; }
  const bytes = Buffer.from(fixturePackage().vetMaterialsPdf, 'base64');
  const hash = createHash('sha256').update(bytes).digest('hex');
  let file = folder.files.find((f) => f.title === VET_PDF_TITLE);
  if (!file) {
    const asset = await uploadPdf(bytes);
    check('VM2', `uploaded ${bytes.length} bytes as media asset ${asset.mediaAssetId}; server SHA-256 matches the supplied file: ${String(asset.sha256).toLowerCase() === hash}`, String(asset.sha256).toLowerCase() === hash);
    file = await admin.post('/v1/admin/materials/files', { folderId: folder.id, mediaAssetId: asset.mediaAssetId, subtestCode: 'writing', title: VET_PDF_TITLE, description: 'Five Veterinary Writing case notes with sample responses.' });
  }
  const publishedFolder = await admin.put(`/v1/admin/materials/folders/${folder.id}`, { status: 'Published' });
  const publishedFile = await admin.put(`/v1/admin/materials/files/${file.id}`, { status: 'Published' });
  out.vetWriting = { folderId: folder.id, fileId: file.id, sha256: hash, publishedAt: now() };
  check('VM3', `Veterinary Writing folder ${folder.id} is ${publishedFolder.status}; file ${file.id} is ${publishedFile.status}`, publishedFolder.status === 'Published' && publishedFile.status === 'Published');
}

/** A disposable learner that signs in the ordinary way; only when a device e-mail code blocks that does this one synthetic account get the audited exemption. */
async function qaLearner(key, professionId) {
  const password = `Qa-${randomBytes(18).toString('base64url')}`;
  console.log(`::add-mask::${password}`);
  const email = syntheticEmail(RUN_KEY, key);
  const { userId } = await patient(() => api.createLearner(admin, { email, name: `WQA ${key} handoff ${RUN_KEY}`, professionId, password }));
  const learner = { key, userId, professionId };
  learners.push(learner);
  const deviceId = deriveDeviceId(`${RUN_KEY}:${key}`);
  const signIn = () => patient(() => learnerSession(email, password, deviceId));
  try {
    learner.call = await signIn();
  } catch (error) {
    if (!/device_verification/i.test(String(error?.message))) throw error;
    learner.call = await exempted(learner, signIn);
    say(`    ${key}: ordinary sign-in asked for a device e-mail code; audited exemption for this synthetic account only, withdrawn again after sign-in`);
  }
  // The access token is short-lived: a run that outlasts it (a Paper letter's 15-minute result wait) renews the sign-in here.
  // On this runner the fresh sign-in asks for a device code again, so the renewal uses the same per-account audited exemption.
  learner.call.renew = async () => {
    try { await patient(() => learner.call.signIn()); }
    catch (error) {
      if (!/device_verification/i.test(String(error?.message))) throw error;
      await exempted(learner, () => patient(() => learner.call.signIn()));
    }
  };
  return learner;
}

/** Runs one sign-in under the audited per-account device exemption, withdrawn straight away even when the sign-in is refused:
 *  only a new sign-in reads it, and the shared list holds only 2,000 characters. */
async function exempted(learner, signIn) {
  const path = `/v1/admin/users/${learner.userId}/security/device-exemption`;
  await patient(() => admin.post(path, { exempt: true }));
  learner.exempt = true;
  try {
    return await signIn();
  } finally {
    await patient(() => admin.post(path, { exempt: false }));
    learner.exempt = false;
  }
}

/** Rate limits are expected when one run makes some forty accounts: wait and try the same call again. */
async function patient(run) {
  for (let attempt = 0; ; attempt += 1) {
    try { return await run(); } catch (error) {
      if (attempt >= 8 || !/HTTP 429/.test(String(error?.message))) throw error;
      await sleep(15_000);
    }
  }
}

// ───────────────────────── final QA checklist of 16 Dec 2026, items 01 and 02 (owner in chat, 17 Dec 2026: "Approve QA accounts") ─────────────────────────
// Disposable learners only, all purged at the end. The one setting touched is the audited device exemption of a throwaway account, withdrawn straight
// after its sign-in (owner, same day: "Yes, those only"). No content, price, provider call or spend; no real learner is read or changed.
const grantPlan = (learner, planCode, dates = {}) => patient(() => admin.post(`/v1/admin/users/${learner.userId}/access/packages`, {
  planCode, ...dates, makePrimary: true, grantIncludedCredits: false, overrideProfessionMismatch: false, examMode: 'computer',
  reason: 'Final QA checklist of 16 Dec 2026 (disposable account)',
}));

// access-matrix: one row per library, then who sees and can open what: entitled, expired, and a package that carries no videos.
const UNRELATED_PLAN = 'listening-recalls';
const ACCESS_ROWS = [
  ['med', 'medicine', 'full-practice-medicine', 'FULL_MEDICINE'],
  ['nur-g8', 'nursing', 'full-nursing', 'FULL_NURSING'],
  ['nur-g9', 'nursing', 'full-nursing-g9', 'FULL_NURSING_G9'],
  ['pha', 'pharmacy', 'full-pharmacy', 'FULL_PHARMACY'],
  ['phy', 'physiotherapy', 'full-physiotherapy', 'FULL_PHYSIOTHERAPY'],
  ...ALLIED.map((id) => [id.slice(0, 3), id, 'full-allied-health', `FULL_${id.toUpperCase().replace(/-/g, '_')}`]),
];
// The nine independent libraries, and the three core professions whose scope can also hold shared items. G9 has no membership rows.
const MEMBER_SCOPES = ACCESS_ROWS.map((r) => r[3]).filter((s) => s !== 'FULL_NURSING_G9');
const PLATFORMS = ['desktop', 'capacitor-android', 'capacitor-ios'];

async function libraryRows(scope, filter) {
  const rows = [];
  for (let page = 1; page <= 50; page += 1) {
    const data = await patient(() => admin.get(`/v1/admin/video-library/libraries/${scope}/videos?pageSize=200&page=${page}${filter ? `&filter=${filter}` : ''}`));
    rows.push(...(data?.items ?? []));
    if (!data?.items?.length || rows.length >= data.total) break;
  }
  return rows;
}

/** What the admin side holds: every video, the published ids of each library (native or shared in), and the profession folders. */
async function accessCatalogue() {
  const videos = new Map((await libraryRows('FULL_MEDICINE')).map((v) => [v.id, v]));
  const published = [...videos.values()].filter((v) => v.status === 'Published');
  const own = {};
  for (const [, , , scope] of ACCESS_ROWS) {
    const members = new Set(MEMBER_SCOPES.includes(scope) ? (await libraryRows(scope, 'member')).map((v) => v.id) : []);
    own[scope] = new Set(published.filter((v) => v.visibilityScope === scope || members.has(v.id)).map((v) => v.id));
  }
  const folders = (await flatFolders()).filter((f) => f.scope === 'profession');
  return { videos, published, own, folders };
}

/** The learner's video home as id -> access tier. */
async function homeVideos(learner, platform) {
  const res = await learner.call('GET', '/v1/video-library', undefined, platform ? { 'X-OET-Client-Platform': platform } : undefined);
  const items = [res.json?.featured, res.json?.continueWatching, res.json?.uncategorized, ...(res.json?.categories ?? []).map((c) => c.videos)].flatMap((l) => l ?? []);
  return { status: res.status, ids: new Map(items.map((v) => [v.id, v.accessTier ?? null])) };
}

/** The direct links of one video: the page and the playback request (visibility is checked first, so 404 means invisible). */
async function directVideo(learner, id) {
  if (!id) return null;
  const detail = await learner.call('GET', `/v1/video-library/videos/${id}`);
  const playback = await learner.call('POST', `/v1/video-library/videos/${id}/playback-session`, {});
  return { id, detail: detail.status, playback: playback.status, playbackCode: playback.json?.code ?? null };
}

const shown = (d) => (d ? `page ${d.detail} / playback ${d.playback}` : 'none to try');

/** Profession folders a learner sees, plus the direct download ticket of one own file and one foreign file. */
async function materialLinks(learner, profession, folders) {
  const tree = await learner.call('GET', '/v1/materials');
  const seen = new Set();
  const listed = new Set();
  const walk = (nodes) => { for (const n of nodes ?? []) { seen.add(n.id); for (const f of n.files ?? []) listed.add(f.id); walk(n.folders); } };
  walk(tree.json?.folders);
  const mine = folders.filter((f) => f.profession === profession);
  const others = folders.filter((f) => f.profession !== profession);
  const publishedFile = (list) => list.filter((f) => f.status === 'Published').flatMap((f) => f.files).find((x) => x.status === 'Published');
  const ticket = async (file) => (file ? (await learner.call('POST', `/v1/materials/files/${file.id}/download-ticket`, {})).status : null);
  const ownFile = publishedFile(mine.filter((f) => seen.has(f.id))) ?? publishedFile(mine);
  const foreignFile = publishedFile(others);
  return {
    tree: tree.status,
    ownFolders: mine.filter((f) => seen.has(f.id)).length,
    foreignFolders: others.filter((f) => seen.has(f.id)).map((f) => f.profession),
    ownFile: ownFile ? { id: ownFile.id, listed: listed.has(ownFile.id), ticket: await ticket(ownFile) } : null,
    foreignFile: foreignFile ? { id: foreignFile.id, listed: listed.has(foreignFile.id), ticket: await ticket(foreignFile) } : null,
  };
}

/** Sorts what a learner sees: their own library, shared, another library, another profession, or a course video open to them. */
function sortVideos(catalogue, scope, profession, ids) {
  const counts = { own: 0, shared: 0, course: 0, otherLibrary: [], otherProfession: [], unknown: 0 };
  for (const id of ids) {
    const v = catalogue.videos.get(id);
    if (!v) counts.unknown += 1;
    else if (catalogue.own[scope].has(id)) counts.own += 1;
    else if (v.visibilityScope === 'SHARED') counts.shared += 1;
    else if (ACCESS_ROWS.some((r) => r[3] === v.visibilityScope)) counts.otherLibrary.push(id);
    else if (v.professions?.length && !v.professions.includes(profession)) counts.otherProfession.push(id);
    else counts.course += 1;
  }
  return counts;
}

/** A published video native to another library that was never shared into this one. */
const foreignTargets = (catalogue, scope) => ['FULL_MEDICINE', 'FULL_PHYSIOTHERAPY', 'FULL_DENTISTRY', 'FULL_NURSING']
  .filter((s) => s !== scope)
  .map((s) => catalogue.published.find((v) => v.visibilityScope === s && !catalogue.own[scope].has(v.id))?.id)
  .filter(Boolean).slice(0, 2);

async function accessMatrix() {
  const out = (report.data.accessMatrix = []);
  const catalogue = await accessCatalogue();
  say(`    ${catalogue.published.length} published library videos; own-library totals: ${ACCESS_ROWS.map(([k, , , s]) => `${k}=${catalogue.own[s].size}`).join(' ')}`);
  const only = VERSION_ID ? VERSION_ID.split(',').map((x) => x.trim()) : null;
  for (const [key, profession, plan, scope] of ACCESS_ROWS.filter((r) => !only || only.includes(r[0]))) {
    const own = catalogue.own[scope];
    const foreign = foreignTargets(catalogue, scope);
    const row = { key, profession, plan, scope, ownPublished: own.size };
    out.push(row);

    await section(`AM-${key}-entitled`, async () => {
      const learner = await qaLearner(`e-${key}`, profession);
      await grantPlan(learner, plan);
      const home = await homeVideos(learner);
      const sorted = sortVideos(catalogue, scope, profession, home.ids.keys());
      const missing = [...own].filter((id) => !home.ids.has(id));
      const platforms = [];
      for (const platform of PLATFORMS) {
        const other = await homeVideos(learner, platform);
        platforms.push({ platform, status: other.status, same: other.ids.size === home.ids.size && [...other.ids.keys()].every((id) => home.ids.has(id)) });
      }
      const ownDirect = await directVideo(learner, [...own].find((id) => home.ids.has(id)));
      const foreignDirect = [];
      for (const id of foreign) foreignDirect.push(await directVideo(learner, id));
      const materials = await materialLinks(learner, profession, catalogue.folders);
      row.entitled = { userId: learner.userId, list: home.status, seen: home.ids.size, ...sorted, missing, platforms, ownDirect, foreignDirect, materials };
      const ok = home.status === 200 && missing.length === 0 && !sorted.otherLibrary.length && !sorted.otherProfession.length
        && platforms.every((p) => p.same) && (!ownDirect || ownDirect.detail === 200)
        && foreignDirect.every((d) => d.detail === 404 && d.playback === 404)
        && !materials.foreignFolders.length && (!materials.foreignFile || materials.foreignFile.ticket >= 400)
        && (!materials.ownFile?.listed || materials.ownFile.ticket === 200);
      check(`AM-${key}-entitled`, `${profession} on ${plan}: sees ${home.ids.size} video(s) = ${sorted.own} of ${own.size} own-library, ${sorted.shared} shared, ${sorted.course} course, ${sorted.otherLibrary.length} from another library, ${sorted.otherProfession.length} from another profession; ${missing.length} own missing; same list on ${platforms.filter((p) => p.same).length}/3 other platforms; own link ${shown(ownDirect)}; foreign links ${foreignDirect.map(shown).join(', ') || 'none to try'}; ${materials.ownFolders} own / ${materials.foreignFolders.length} foreign profession folder(s); own file ticket ${materials.ownFile?.ticket ?? 'n/a'}, foreign file ticket ${materials.foreignFile?.ticket ?? 'n/a'}`, ok);
    });

    await section(`AM-${key}-expired`, async () => {
      const learner = await qaLearner(`x-${key}`, profession);
      await grantPlan(learner, plan, { startsAt: iso(Date.now() - 40 * 86_400_000), expiresAt: iso(Date.now() - 86_400_000) });
      // The session opened before the package ended must not play anything either; then a fresh sign-in.
      const probe = async (run) => { try { return await run(); } catch (error) { return { refused: message(error) }; } };
      const home = await probe(() => homeVideos(learner));
      const ownDirect = await probe(() => directVideo(learner, [...own][0]));
      const materials = await probe(() => materialLinks(learner, profession, catalogue.folders));
      let signIn = 'accepted';
      try {
        await patient(() => learner.call.signIn());
      } catch (error) {
        signIn = message(error);
        if (/device_verification/.test(signIn)) {
          try { await exempted(learner, () => patient(() => learner.call.signIn())); signIn = 'accepted'; } catch (again) { signIn = message(again); }
        }
      }
      const seenOwn = home.ids ? [...home.ids.keys()].filter((id) => own.has(id) && home.ids.get(id) !== 'free').length : 0;
      row.expired = { userId: learner.userId, signIn, list: home.status ?? home.refused, seenOwn, ownDirect, materials };
      const blocked = (d) => !d || d.refused || d.playback >= 400 && d.detail >= 400;
      const ok = Boolean(/subscription_expired/.test(signIn) && seenOwn === 0 && blocked(ownDirect)
        && (materials.refused || !materials.ownFile || materials.ownFile.ticket >= 400));
      check(`AM-${key}-expired`, `${profession}, package ended yesterday: sign-in ${/subscription_expired/.test(signIn) ? 'refused (subscription_expired)' : signIn}; on an open session ${seenOwn} paid own video(s) listed, own link ${ownDirect?.refused ? 'refused' : shown(ownDirect)}, own file ticket ${materials.refused ? 'refused' : materials.ownFile?.ticket ?? 'n/a'}`, ok);
    });

    await section(`AM-${key}-unrelated`, async () => {
      const learner = await qaLearner(`u-${key}`, profession);
      await grantPlan(learner, UNRELATED_PLAN);
      const home = await homeVideos(learner);
      const paidOwn = [...home.ids].filter(([id, tier]) => own.has(id) && tier !== 'free').length;
      const ownDirect = await directVideo(learner, [...own].find((id) => !home.ids.has(id)));
      const materials = await materialLinks(learner, profession, catalogue.folders);
      row.unrelated = { userId: learner.userId, seen: home.ids.size, paidOwn, ownDirect, materials };
      const ok = paidOwn === 0 && (!ownDirect || (ownDirect.detail === 404 && ownDirect.playback === 404))
        && (!materials.ownFile || materials.ownFile.ticket >= 400) && !materials.foreignFolders.length;
      check(`AM-${key}-unrelated`, `${profession} on ${UNRELATED_PLAN} only: ${home.ids.size} video(s) listed, ${paidOwn} paid own-library; own link ${shown(ownDirect)}; own file ticket ${materials.ownFile?.ticket ?? 'n/a'}; ${materials.foreignFolders.length} foreign profession folder(s)`, ok);
    });
  }
}

// listening-sitting: the two strict papers of item 01, one disposable learner each, sat through the learner API to the final score.
const SITTING_PAPERS = ['99503558bc7446e28c44d7dea7fff983', '77114cbc020347858619a88928ed0e32'];
const EXAM_SECTIONS = ['A1', 'A2', 'B', 'C1', 'C2'];
const examSection = (q) => {
  const code = String(q.partCode ?? '').toUpperCase();
  return code === 'B' || /^B[1-6]$/.test(code) ? 'B' : code;
};

async function audioRangeProbe(learner, url, range) {
  const target = /^https?:\/\//i.test(url) ? url : `${API_URL}${url.startsWith('/') ? '' : '/'}${url}`;
  const res = await fetch(target, { method: 'GET', headers: { ...learner.call.headers, Range: range }, signal: AbortSignal.timeout(60_000) });
  const bytes = (await res.arrayBuffer()).byteLength;
  return { status: res.status, bytes, contentRange: res.headers.get('content-range'), acceptRanges: res.headers.get('accept-ranges'), etag: Boolean(res.headers.get('etag')), contentType: res.headers.get('content-type') };
}

async function listeningSitting() {
  const out = (report.data.listeningSittings = []);
  // version_id "expiry" retests the expiry rule alone, without the two sittings.
  const expiryOnly = VERSION_ID === 'expiry';
  const ids = VERSION_ID && !expiryOnly ? VERSION_ID.split(',').map((x) => x.trim()).filter(Boolean) : SITTING_PAPERS;
  // Started first so its clock runs while the two sittings are walked.
  let expiry = null;
  await section('LSX-start', async () => { expiry = await startExpiry(ids[0]); });
  for (const [i, paperId] of expiryOnly ? [] : ids.entries()) await section(`LS${i + 1}`, () => sitPaper(`LS${i + 1}`, paperId, out));
  if (!expiryOnly && out.length >= 2) {
    const codes = ['A1', 'A2', 'C1', 'C2'];
    const lengths = codes.map((code) => [Number(out[0].audioSeconds?.[code]), Number(out[1].audioSeconds?.[code])]);
    const differ = lengths.filter(([a, b]) => a !== b).length;
    const checkingDiffer = codes.filter((code) => out[0].checking?.find((c) => c.code === code)?.checkingSeconds !== out[1].checking?.find((c) => c.code === code)?.checkingSeconds).length;
    check('LS-different-audio', `the two strict papers have different recordings (${codes.map((code, i) => `${code}:${lengths[i][0]}s vs ${lengths[i][1]}s`).join(', ')}) and different checking times (${checkingDiffer}/4 sections)`, differ >= 2 && checkingDiffer >= 2);
  }
  if (expiry) await section('LSX-expiry', () => finishExpiry(expiry));
}

async function grantListeningPack(learner) {
  await grantPlan(learner, 'full-practice-medicine');
  await patient(() => admin.post(ENDPOINTS.adminCreditsAdjust(learner.userId), {
    sharedCreditsDelta: 0, flexibleCreditsDelta: 0, writingOnlyCreditsDelta: 0, speakingOnlyCreditsDelta: 0,
    listeningTestsDelta: 0, readingTestsDelta: 0, mockExamsDelta: 0,
    sharedCreditsSet: 0, flexibleCreditsSet: 0, writingOnlyCreditsSet: 0, speakingOnlyCreditsSet: 0,
    listeningTestsSet: 4, readingTestsSet: null, mockExamsSet: 0,
    expiresAt: iso(Date.now() + 2 * 86_400_000), reason: 'Final QA checklist of 16 Dec 2026 (disposable account)',
  }));
}

/** The value to send for a question, right or deliberately wrong, from the admin answer key. */
function answerFor(answerKey, q, right) {
  const item = answerKey.get(q.number);
  const keys = q.optionKeys ?? [];
  if (!keys.length) return right ? String(item?.correctAnswer ?? '') : 'zzz';
  const stored = String(item?.correctAnswer ?? '').trim();
  const correct = keys.find((k) => k.toLowerCase() === stored.toLowerCase())
    ?? keys[(item?.options ?? []).findIndex((o) => String(o).trim() === stored)] ?? stored;
  return right ? correct : keys.find((k) => k !== correct);
}

async function answerKeyOf(paperId) {
  const structure = await admin.get(`/v1/admin/papers/${paperId}/listening/structure`);
  return new Map((structure.questions ?? []).map((q) => [q.number, q]));
}

/** Expiry on the shortest fixed clock (Part B practice, 12 minutes): the same server rule that closes a strict attempt. */
async function startExpiry(paperId) {
  const answerKey = await answerKeyOf(paperId);
  const learner = await qaLearner('lis-expiry', 'medicine');
  await grantListeningPack(learner);
  const started = await learner.call('POST', `/v1/listening-papers/papers/${paperId}/practice/parts/B`, {});
  if (!started.ok) throw new Error(`the practice attempt did not start: HTTP ${started.status} ${started.json?.code ?? ''}`);
  const { attemptId } = started.json;
  // The part-practice start reply carries no times; the attempt itself does.
  const state = await learner.call('GET', `/v1/listening-papers/attempts/${attemptId}`);
  const { startedAt, expiresAt, serverNow } = state.json ?? {};
  if (!expiresAt) throw new Error(`the practice attempt shows no deadline: HTTP ${state.status}`);
  const view = await learner.call('GET', `/v1/listening-papers/papers/${paperId}/session?mode=practice&attemptId=${attemptId}`);
  const questions = (view.json?.questions ?? []).filter((q) => examSection(q) === 'B').sort((a, b) => a.number - b.number);
  const attempt = `/v1/listening-papers/attempts/${attemptId}`;
  const save = (q) => learner.call('PUT', `${attempt}/answers/${encodeURIComponent(q.id)}`, { userAnswer: answerFor(answerKey, q, true) });
  let inTime = 0;
  for (const q of questions.slice(0, 2)) if ((await save(q)).ok) inTime += q.points ?? 1;
  return { learner, answerKey, attemptId, attempt, startedAt, expiresAt, skew: serverNow ? Date.parse(serverNow) - Date.now() : 0, late: questions[2], save, inTime };
}

async function finishExpiry(e) {
  const wait = Date.parse(e.expiresAt) + 20_000 - (Date.now() + e.skew);
  say(`    waiting ${Math.max(0, Math.round(wait / 1000))} s for the practice attempt to expire`);
  if (wait > 0) await sleep(wait);
  // The first sign-in is old by now; a new one may be asked for a device code again.
  try {
    await patient(() => e.learner.call.signIn());
  } catch (error) {
    if (!/device_verification/.test(message(error))) throw error;
    await exempted(e.learner, () => patient(() => e.learner.call.signIn()));
  }
  const late = await e.save(e.late);
  const submit = await e.learner.call('POST', `${e.attempt}/submit`, { answers: { [e.late.id]: answerFor(e.answerKey, e.late, true) } }, { 'Idempotency-Key': `listening-submit:${e.attemptId}` });
  const review = await e.learner.call('GET', `${e.attempt}/review`);
  const code = late.ok ? `accepted (HTTP ${late.status})` : late.json?.code ?? `HTTP ${late.status}`;
  report.data.listeningExpiry = { attemptId: e.attemptId, startedAt: e.startedAt, expiresAt: e.expiresAt, lateSave: code, submit: submit.status, raw: submit.json?.rawScore, review: review.json?.rawScore, savedInTime: e.inTime };
  const refusedLate = code === 'listening_attempt_deadline_passed' || code === 'listening_attempt_locked';
  check('LSX-expiry', `Part B practice attempt ${e.attemptId}, open ${e.startedAt} to ${e.expiresAt}: a save after the deadline: ${code}; submit afterwards HTTP ${submit.status}, score ${submit.json?.rawScore} from ${e.inTime} saved in time (the late answer sent with it ignored), review ${review.json?.rawScore}`,
    refusedLate && submit.ok && e.inTime > 0 && submit.json?.rawScore === e.inTime && review.json?.rawScore === e.inTime);
}

async function sitPaper(ref, paperId, out) {
  const row = { ref, paperId, stamps: [], refusals: {} };
  out.push(row);
  const paper = await adminTry(`/v1/admin/papers/${paperId}`);
  row.audioSeconds = Object.fromEntries((paper.assets ?? []).filter((a) => a.media?.durationSeconds).map((a) => [a.part || 'all', a.media.durationSeconds]));
  const answerKey = await answerKeyOf(paperId);

  const learner = await qaLearner(`lis-${ref}`.toLowerCase(), 'medicine');
  await grantListeningPack(learner);

  const base = `/v1/listening-papers/papers/${paperId}`;
  const before = await learner.call('GET', `${base}/session?mode=exam`);
  const questions = before.json?.questions ?? [];
  const extracts = before.json?.paper?.extracts ?? [];
  const sections = EXAM_SECTIONS.map((code) => {
    const extract = extracts.find((e) => examSection(e) === code);
    return { code, seconds: extract?.timeLimitSeconds > 0 ? extract.timeLimitSeconds : 90, questions: questions.filter((q) => examSection(q) === code).sort((a, b) => a.number - b.number) };
  });
  row.sections = sections.map((s) => ({ code: s.code, seconds: s.seconds, questions: s.questions.length }));
  row.extracts = extracts.map((e) => ({ partCode: e.partCode, timeLimitSeconds: e.timeLimitSeconds ?? null, audioStartMs: e.audioStartMs ?? null, audioEndMs: e.audioEndMs ?? null }));
  row.modePolicy = before.json?.modePolicy ?? null;
  check(`${ref}-paper`, `paper ${paperId}: ${questions.length} questions; audio ${Object.entries(row.audioSeconds).map(([p, s]) => `${p}=${s}s`).join(' ') || 'not reported'}; section clocks ${sections.map((s) => `${s.code}=${s.seconds}s`).join(' ')}; one play ${row.modePolicy?.onePlayOnly}, pause ${row.modePolicy?.canPause}, scrub ${row.modePolicy?.canScrub}, separate final review ${row.modePolicy?.finalReviewAllPartsSeconds ?? 'none'}`,
    before.status === 200 && sections.every((s) => s.questions.length) && row.modePolicy?.canPause === false && row.modePolicy?.canScrub === false);

  const unchecked = await learner.call('POST', `${base}/attempts`, { mode: 'exam' });
  row.refusals.noSoundCheck = unchecked.json?.code ?? unchecked.status;
  const sound = await learner.call('POST', '/v1/listening-pathway/audio-check', { outcome: 'clear' });
  const started = await learner.call('POST', `${base}/attempts`, { mode: 'exam' });
  if (!started.ok) throw new Error(`the attempt did not start: HTTP ${started.status} ${started.json?.code ?? ''} (sound check HTTP ${sound.status})`);
  const attemptId = started.json.attemptId;
  const attempt = `/v1/listening-papers/attempts/${attemptId}`;
  const clocks = sections.reduce((sum, s) => sum + s.seconds, 0);
  const allowed = Math.round((Date.parse(started.json.expiresAt) - Date.parse(started.json.startedAt)) / 1000);
  Object.assign(row, { attemptId, startedAt: started.json.startedAt, expiresAt: started.json.expiresAt, clockTotalSeconds: clocks, deadlineSeconds: allowed });
  check(`${ref}-start`, `without a sound check: ${row.refusals.noSoundCheck}; after it the attempt ${attemptId} started at ${row.startedAt}`, row.refusals.noSoundCheck === 'listening_audio_check_required');
  check(`${ref}-deadline`, `the server closes the attempt ${allowed} s after the start; the five section clocks add up to ${clocks} s (${allowed - clocks >= 0 ? `${allowed - clocks} s spare` : `${clocks - allowed} s SHORT`})`, allowed >= clocks);

  // Checking time (Option B): the section clock counts from when the audio starts, so clock minus that recording's length is the time left to check.
  const expectedSectionClock = { A1: 480, A2: 480, C1: 600, C2: 600 };
  const recordingOf = (code) => {
    const fromAsset = Number(row.audioSeconds[code]);
    if (Number.isFinite(fromAsset) && fromAsset > 0) return fromAsset;
    const ex = extracts.find((e) => examSection(e) === code);
    return ex?.audioStartMs != null && ex?.audioEndMs != null && ex.audioEndMs > ex.audioStartMs ? Math.ceil((ex.audioEndMs - ex.audioStartMs) / 1000) : null;
  };
  row.checking = ['A1', 'A2', 'C1', 'C2'].map((code) => {
    const sec = sections.find((s) => s.code === code);
    const rec = recordingOf(code);
    return { code, clockSeconds: sec?.seconds ?? null, recordingSeconds: rec, checkingSeconds: sec && rec ? sec.seconds - rec : null };
  });
  check(`${ref}-checking`, `checking time = section clock minus recording: ${row.checking.map((c) => `${c.code} ${c.clockSeconds}-${c.recordingSeconds}=${c.checkingSeconds}s`).join('; ')} (Part B keeps one forward-only window, no checking time)`,
    row.checking.every((c) => c.clockSeconds === expectedSectionClock[c.code] && c.recordingSeconds > 0 && c.checkingSeconds > 0 && c.checkingSeconds === c.clockSeconds - c.recordingSeconds));

  // Buffering / dropped connection: a ranged resume of the protected audio (same bytes after an interruption).
  const a1Extract = extracts.find((e) => examSection(e) === 'A1');
  const audioUrl = a1Extract?.audioUrl || before.json?.paper?.audioUrlByPart?.A1 || before.json?.paper?.audioUrl;
  if (audioUrl) {
    const first = await audioRangeProbe(learner, audioUrl, 'bytes=0-1023');
    const next = await audioRangeProbe(learner, audioUrl, 'bytes=1024-2047');
    row.audioRange = { first, next };
    check(`${ref}-range`, `audio range resume: bytes 0-1023 -> HTTP ${first.status}, ${first.bytes} bytes, Content-Range ${first.contentRange ?? '-'}, ETag ${first.etag}; continuation 1024-2047 -> HTTP ${next.status}, ${next.bytes} bytes, Content-Range ${next.contentRange ?? '-'}`,
      first.status === 206 && first.bytes === 1024 && Boolean(first.contentRange?.startsWith('bytes 0-1023/')) && first.etag
      && next.status === 206 && next.bytes === 1024 && Boolean(next.contentRange?.startsWith('bytes 1024-2047/')));
  } else {
    check(`${ref}-range`, 'no Listening audio URL was returned for the range resume check', 'BLOCKED');
  }

  const answer = (q, right) => answerFor(answerKey, q, right);
  const save = (q, value) => learner.call('PUT', `${attempt}/answers/${encodeURIComponent(q.id)}`, { userAnswer: value });
  const advance = (cursor) => learner.call('POST', `${attempt}/advance-section`, { sectionCursor: cursor });
  const refused = (res) => (res.ok ? `accepted (HTTP ${res.status})` : res.json?.code ?? `HTTP ${res.status}`);

  let expected = 0;
  for (const [index, sec] of sections.entries()) {
    const view = await learner.call('GET', `${base}/session?mode=exam&attemptId=${attemptId}`);
    row.stamps.push({ section: sec.code, at: view.json?.serverNow, cursor: view.json?.attempt?.sectionCursor ?? null });
    let saved = 0;
    // The first question of every section is answered wrongly, so the final score also proves marking, not just storage.
    for (const [n, q] of sec.questions.entries()) {
      const res = await save(q, answer(q, n > 0));
      if (res.ok) { saved += 1; if (n > 0) expected += q.points ?? 1; }
    }
    row.stamps.at(-1).saved = `${saved}/${sec.questions.length}`;
    if (index === 0) {
      row.refusals.futureSection = refused(await save(sections[2].questions[0], 'zzz'));
      row.refusals.skip = refused(await advance(2));
    }
    if (index === 1) {
      row.refusals.leftSection = refused(await save(sections[0].questions[1], 'zzz'));
      row.refusals.back = refused(await advance(0));
      // Two saves to the same question at once must both succeed (the old unique-key race returned HTTP 500); the final value wins.
      const raceQ = sec.questions[1];
      const [raceA, raceB] = await Promise.all([save(raceQ, answer(raceQ, false)), save(raceQ, answer(raceQ, true))]);
      const raceRestore = await save(raceQ, answer(raceQ, true));
      row.race = { first: raceA.status, second: raceB.status, restore: raceRestore.status };
      check(`${ref}-race`, `two saves to the same question at once: HTTP ${raceA.status} and ${raceB.status}; final save HTTP ${raceRestore.status}`, raceA.ok && raceB.ok && raceRestore.ok && raceA.status < 500 && raceB.status < 500);
      // Refresh, then "start" again: the same attempt, on the same section, with the saved answers.
      const reloaded = await learner.call('GET', `${base}/session?mode=exam&attemptId=${attemptId}`);
      const resumed = await learner.call('POST', `${base}/attempts`, { mode: 'exam' });
      row.resume = { sameAttempt: resumed.json?.attemptId === attemptId && reloaded.json?.attempt?.attemptId === attemptId, cursor: reloaded.json?.attempt?.sectionCursor, answers: Object.values(reloaded.json?.attempt?.answers ?? {}).filter(Boolean).length };
    }
    if (index < sections.length - 1) {
      const moved = await advance(index + 1);
      if (!moved.ok) throw new Error(`could not move past ${sec.code}: ${refused(moved)}`);
    }
  }
  check(`${ref}-sections`, `sections ${row.stamps.map((s) => `${s.section} at ${s.at} (${s.saved} saved)`).join('; ')}`, row.stamps.every((s) => s.saved.split('/')[0] === s.saved.split('/')[1]));
  check(`${ref}-locks`, `a later section: ${row.refusals.futureSection}; skipping ahead: ${row.refusals.skip}; a finished section: ${row.refusals.leftSection}; going back: ${row.refusals.back}`,
    row.refusals.futureSection === 'listening_section_not_active' && row.refusals.skip === 'listening_section_sequence_invalid'
    && row.refusals.leftSection === 'listening_section_locked' && row.refusals.back === 'listening_section_one_way');
  check(`${ref}-resume`, `after a reload: same attempt ${row.resume.sameAttempt}, section index ${row.resume.cursor}, ${row.resume.answers} saved answers returned`, row.resume.sameAttempt && row.resume.cursor === 1 && row.resume.answers === sections[0].questions.length + sections[1].questions.length);

  // Buffering / dropped connection: a confirmed technical hold pauses the server deadline; ending it keeps only the time actually lost.
  const stateBeforeHold = await learner.call('GET', `${attempt}`);
  const deadlineBeforeHold = stateBeforeHold.json?.expiresAt ?? started.json.expiresAt;
  const holdStart = await learner.call('POST', `/v1/assessment-reliability/listening/attempts/${attemptId}/hold/start`, { reason: 'qa_buffering_check', evidence: 'final QA checklist item 01: buffering or dropped connection' });
  const holdStartState = holdStart.json;
  await sleep(2100);
  const holdEnd = await learner.call('POST', `/v1/assessment-reliability/listening/attempts/${attemptId}/hold/end`, { holdId: holdStartState?.holdId });
  const holdEndState = holdEnd.json;
  const shiftedMs = Date.parse(holdStartState?.deadlineAt) - Date.parse(deadlineBeforeHold);
  const netMs = Date.parse(holdEndState?.deadlineAt) - Date.parse(deadlineBeforeHold);
  row.hold = { startStatus: holdStart.status, activeAfterStart: holdStartState?.active, plannedSeconds: holdStartState?.plannedExtensionSeconds, shiftedSeconds: Math.round(shiftedMs / 1000), endStatus: holdEnd.status, activeAfterEnd: holdEndState?.active, pausedSeconds: holdEndState?.pausedSeconds, netExtensionSeconds: Math.round(netMs / 1000) };
  check(`${ref}-hold`, `technical hold on buffering: start HTTP ${holdStart.status}, active ${holdStartState?.active}, deadline moved ${Math.round(shiftedMs / 1000)} s (planned ${holdStartState?.plannedExtensionSeconds} s); after 2 s end HTTP ${holdEnd.status}, active ${holdEndState?.active}, paused ${holdEndState?.pausedSeconds} s, net extension ${Math.round(netMs / 1000)} s`,
    holdStart.ok && holdStartState?.active === true && Number(holdStartState?.plannedExtensionSeconds) >= 30
    && Math.abs(shiftedMs - Number(holdStartState?.plannedExtensionSeconds) * 1000) <= 1500
    && holdEnd.ok && holdEndState?.active === false && Number(holdEndState?.pausedSeconds) >= 1 && Number(holdEndState?.pausedSeconds) <= 5
    && Math.abs(netMs - Number(holdEndState?.pausedSeconds) * 1000) <= 1500);

  // Submit once, trying to change a right answer of a finished section on the way; then press submit again.
  const submit = () => learner.call('POST', `${attempt}/submit`, { answers: { [sections[0].questions[1].id]: 'zzz' } }, { 'Idempotency-Key': `listening-submit:${attemptId}` });
  const first = await submit();
  const second = await submit();
  const late = await save(sections[4].questions[1], 'zzz');
  const review = await learner.call('GET', `${attempt}/review`);
  row.result = { first: first.status, second: second.status, raw: first.json?.rawScore, max: first.json?.maxRawScore, scaled: first.json?.scaledScore ?? null, grade: first.json?.grade ?? null, again: second.json?.rawScore, review: review.json?.rawScore, expected, afterSubmit: refused(late), at: first.json?.submittedAt ?? null };
  check(`${ref}-submit`, `submit HTTP ${first.status}, second submit HTTP ${second.status} (score ${row.result.again}); score ${row.result.raw}/${row.result.max} against ${expected} expected, review ${row.result.review}, scaled ${row.result.scaled ?? 'not published'}; saving afterwards: ${row.result.afterSubmit}`,
    first.ok && second.ok && row.result.raw === expected && row.result.again === expected && row.result.review === expected && !late.ok);
}


// ───────────────────────── library-admin (final QA checklist 16 Dec 2026, item 02; temporary hidden videos only, removed at the end) ─────────────────────────
const ALL_LIBRARY_SCOPES = ['FULL_MEDICINE', 'FULL_NURSING', 'FULL_PHARMACY', 'FULL_PHYSIOTHERAPY', 'FULL_DENTISTRY', 'FULL_DIETETICS', 'FULL_OCCUPATIONAL_THERAPY', 'FULL_OPTOMETRY', 'FULL_PODIATRY', 'FULL_RADIOGRAPHY', 'FULL_SPEECH_PATHOLOGY', 'FULL_VETERINARY'];
const INDEPENDENT_LIBRARY_SCOPES = ALL_LIBRARY_SCOPES.filter((s) => !['FULL_MEDICINE', 'FULL_NURSING', 'FULL_PHARMACY'].includes(s));

const adminErr = async (run) => {
  try { await run(); return { ok: true }; } catch (error) { return { ok: false, status: error?.status ?? null, code: error?.code ?? null, message: message(error) }; }
};
const tempVideoStamp = () => `QA TEMP ${RUN_KEY}`;
async function scopeSnapshots() {
  const list = await admin.get('/v1/admin/video-library/libraries');
  return Object.fromEntries(list.map((l) => [l.scope, l.counts]));
}
const sameJson = (a, b) => JSON.stringify(a) === JSON.stringify(b);
async function uploadTempVideo(title) {
  const data = await patient(() => admin.post('/v1/admin/video-library/videos', { title }));
  temporaryVideos.push({ id: data.videoId, title, removed: false });
  await patient(() => admin.patch(`/v1/admin/video-library/videos/${data.videoId}`, {
    visibilityScope: 'FULL_MEDICINE', subtestCode: 'writing', targetProfessionIds: ['medicine'], language: 'en', accessTier: 'premium',
    description: 'Temporary hidden QA item, removed at the end of this run.',
  }));
  return data.videoId;
}
async function removeTempVideo(id) {
  await adminErr(() => admin.post('/v1/admin/video-library/libraries/multi/items/remove', { allProfessions: true, kind: 'video', itemId: id }));
  const removed = await adminErr(() => admin.post(`/v1/admin/video-library/videos/${id}/force-delete`, { force: true, reason: 'Final QA checklist temporary hidden item cleanup' }));
  return removed.ok;
}
async function cleanupTemporaryVideos() {
  for (const video of temporaryVideos.filter((x) => !x.removed)) {
    try {
      const ok = await removeTempVideo(video.id);
      video.removed = ok;
      report.cleanup.push({ key: `video:${video.id}`, removed: ok });
    } catch (error) {
      report.cleanup.push({ key: `video:${video.id}`, removed: false, error: message(error) });
    }
  }
  if (temporaryVideos.length) console.log(`removed ${temporaryVideos.filter((x) => x.removed).length}/${temporaryVideos.length} temporary videos`);
}

/** Temp video memberships in one library (ids only). */
async function stampMembers(scope, stamp) {
  const data = await patient(() => admin.get(`/v1/admin/video-library/libraries/${scope}/videos?filter=member&q=${encodeURIComponent(stamp)}&pageSize=200&page=1`));
  return (data.items ?? []).map((v) => v.id).sort();
}
const changedScopes = (result) => (result?.libraries ?? []).filter((l) => l.result?.changed).map((l) => l.scope);
const multiPath = (action) => `/v1/admin/video-library/libraries/multi/${action}`;

async function libraryAdminChecks() {
  const out = (report.data.libraryAdmin = {});
  const stamp = tempVideoStamp();
  // B1: exactly 12 libraries offered, and the independent set is exactly the 9 non-core ones.
  const libraries = await admin.get('/v1/admin/video-library/libraries');
  out.libraries = libraries.map((l) => ({ scope: l.scope, label: l.label, professionId: l.professionId }));
  const offered = libraries.map((l) => l.scope).sort();
  check('LA1', `${libraries.length} libraries: ${libraries.map((l) => l.scope).join(', ')}`, libraries.length === 12 && sameJson(offered, [...ALL_LIBRARY_SCOPES].sort()));

  // A disposable learner whose video list must not move while draft items are shared (and is used for the web playback policy).
  const learner = await qaLearner('lib-admin', 'medicine');
  await grantPlan(learner, 'full-practice-medicine');
  const homeBefore = await homeVideos(learner);
  const homeIdsBefore = [...homeBefore.ids.keys()].sort();
  const countsInitial = await scopeSnapshots();
  const publishedId = [...homeBefore.ids.keys()][0] ?? null;
  out.publishedIdPresent = Boolean(publishedId);

  // Temporary hidden (Draft) videos; never published.
  const v1 = await uploadTempVideo(`${stamp} A`);
  const v2 = await uploadTempVideo(`${stamp} B`);
  out.tempVideos = [v1, v2];
  // Baseline after the two draft videos exist: Medicine's "native videos not published" count includes them until cleanup.
  const countsBefore = await scopeSnapshots();

  // B3 one library: add, add again (idempotent, no duplicate), remove, remove again.
  await section('LA-single', async () => {
    const add1 = await patient(() => admin.post(multiPath('items'), { scopes: ['FULL_DENTISTRY'], kind: 'video', itemId: v1 }));
    const addAgain = await patient(() => admin.post(multiPath('items'), { scopes: ['FULL_DENTISTRY'], kind: 'video', itemId: v1 }));
    const mid = await stampMembers('FULL_DENTISTRY', stamp);
    const rem = await patient(() => admin.post(multiPath('items/remove'), { scopes: ['FULL_DENTISTRY'], kind: 'video', itemId: v1 }));
    const remAgain = await patient(() => admin.post(multiPath('items/remove'), { scopes: ['FULL_DENTISTRY'], kind: 'video', itemId: v1 }));
    check('LA2', `one library (Dentistry): add changed ${changedScopes(add1).join(',') || 'none'}; add again changed ${changedScopes(addAgain).length}; member listed ${mid.includes(v1)}; remove changed ${changedScopes(rem).join(',') || 'none'}; remove again changed ${changedScopes(remAgain).length}`,
      changedScopes(add1).join() === 'FULL_DENTISTRY' && changedScopes(addAgain).length === 0 && mid.filter((x) => x === v1).length === 1 && changedScopes(rem).join() === 'FULL_DENTISTRY' && changedScopes(remAgain).length === 0);
  });

  // B3 several libraries.
  await section('LA-several', async () => {
    const add = await patient(() => admin.post(multiPath('items'), { scopes: ['FULL_OPTOMETRY', 'FULL_PODIATRY'], kind: 'video', itemId: v1 }));
    const after = await scopeSnapshots();
    const deltas = Object.fromEntries(['FULL_OPTOMETRY', 'FULL_PODIATRY'].map((s) => [s, after[s].videos - countsBefore[s].videos]));
    const remOne = await patient(() => admin.post(multiPath('items/remove'), { scopes: ['FULL_OPTOMETRY'], kind: 'video', itemId: v1 }));
    const membersAfter = { FULL_OPTOMETRY: (await stampMembers('FULL_OPTOMETRY', stamp)).includes(v1), FULL_PODIATRY: (await stampMembers('FULL_PODIATRY', stamp)).includes(v1) };
    await patient(() => admin.post(multiPath('items/remove'), { scopes: ['FULL_PODIATRY'], kind: 'video', itemId: v1 }));
    const restored = await scopeSnapshots();
    check('LA3', `several libraries (Optometry, Podiatry): added to ${changedScopes(add).sort().join(',')}, count deltas ${JSON.stringify(deltas)}; removed from Optometry only (changed ${changedScopes(remOne).join(',') || 'none'}), members after ${JSON.stringify(membersAfter)}; counts restored ${sameJson(restored, countsBefore)}`,
      changedScopes(add).sort().join() === 'FULL_OPTOMETRY,FULL_PODIATRY' && deltas.FULL_OPTOMETRY === 1 && deltas.FULL_PODIATRY === 1 && changedScopes(remOne).join() === 'FULL_OPTOMETRY' && membersAfter.FULL_OPTOMETRY === false && membersAfter.FULL_PODIATRY === true && sameJson(restored, countsBefore));
  });

  // B3 all professions (12 libraries): add -> 11 changed + Medicine native unchanged; add again -> 0; draft hidden from the learner;
  // replace V1 with V2 across all -> only the 11 holding V1 change; remove V2 from all -> counts restored.
  await section('LA-all-professions', async () => {
    const add = await patient(() => admin.post(multiPath('items'), { allProfessions: true, kind: 'video', itemId: v1 }));
    const addedScopes = (add.libraries ?? []).map((l) => l.scope).sort();
    const changed = changedScopes(add).sort();
    const expectedChanged = ALL_LIBRARY_SCOPES.filter((s) => s !== 'FULL_MEDICINE').sort();
    const afterAdd = await scopeSnapshots();
    const countOk = ALL_LIBRARY_SCOPES.every((s) => afterAdd[s].videos - countsBefore[s].videos === (s === 'FULL_MEDICINE' ? 0 : 1));
    const hiddenHome = await homeVideos(learner);
    const hiddenDirect = await directVideo(learner, v1);
    const hidden = hiddenHome.ids.size === homeIdsBefore.length && homeIdsBefore.every((id) => hiddenHome.ids.has(id)) && hiddenDirect.detail === 404 && hiddenDirect.playback === 404;
    const addAgain = await patient(() => admin.post(multiPath('items'), { allProfessions: true, kind: 'video', itemId: v1 }));
    check('LA4', `All professions: ${addedScopes.length} libraries (${addedScopes.join(',')}); changed ${changed.length}/12 (Medicine native unchanged); counts each +1 except Medicine ${countOk}; draft hidden from learner: list ${hiddenHome.ids.size} vs ${homeIdsBefore.length}, direct ${hiddenDirect.detail}/${hiddenDirect.playback}; add again changed ${changedScopes(addAgain).length}`,
      addedScopes.length === 12 && sameJson(addedScopes, [...ALL_LIBRARY_SCOPES].sort()) && sameJson(changed, expectedChanged) && countOk && hidden && changedScopes(addAgain).length === 0);

    const replace = await patient(() => admin.post(multiPath('items/replace'), { allProfessions: true, kind: 'video', removeItemId: v1, addItemId: v2 }));
    const replaced = changedScopes(replace).sort();
    const afterReplace = await scopeSnapshots();
    const replacedOk = ALL_LIBRARY_SCOPES.every((s) => afterReplace[s].videos - countsBefore[s].videos === (s === 'FULL_MEDICINE' ? 0 : 1));
    const memberCheck = {};
    for (const s of ALL_LIBRARY_SCOPES) {
      const members = await stampMembers(s, stamp);
      memberCheck[s] = members.includes(v2) && !members.includes(v1);
    }
    check('LA5', `Replace V1 with V2 across All professions: changed ${replaced.length}/12 (only holders of V1); counts unchanged from add ${replacedOk}; Medicine not a member: ${memberCheck.FULL_MEDICINE === false}; 11 libraries hold V2 only: ${Object.entries(memberCheck).filter(([s, ok]) => s !== 'FULL_MEDICINE' && ok).length}/11`,
      sameJson(replaced, expectedChanged) && replacedOk && memberCheck.FULL_MEDICINE === false && ALL_LIBRARY_SCOPES.filter((s) => s !== 'FULL_MEDICINE').every((s) => memberCheck[s]));

    const remove = await patient(() => admin.post(multiPath('items/remove'), { allProfessions: true, kind: 'video', itemId: v2 }));
    const afterRemove = await scopeSnapshots();
    check('LA6', `Remove V2 from All professions: changed ${changedScopes(remove).length}/12; all counts restored ${sameJson(afterRemove, countsBefore)}`, sameJson(changedScopes(remove).sort(), expectedChanged) && sameJson(afterRemove, countsBefore));

    // No duplicate uploads: the two temp titles still map to exactly two video rows, and the library lists carry the same ids.
    const global = await admin.get(`/v1/admin/video-library/videos?q=${encodeURIComponent(stamp)}&pageSize=50`);
    const ids = (Array.isArray(global) ? global : global.items ?? []).map((v) => v.videoId).sort();
    check('LA7', `no duplicate uploads: the admin video list holds ${ids.length} row(s) for the temporary titles (same ids: ${sameJson(ids, [v1, v2].sort())})`, ids.length === 2 && sameJson(ids, [v1, v2].sort()));
  });

  // B3 all independent libraries: exactly the nine independent scopes, not Medicine, Nursing or Pharmacy.
  await section('LA-independent', async () => {
    const add = await patient(() => admin.post(multiPath('items'), { allIndependentLibraries: true, kind: 'video', itemId: v2 }));
    const scopes = (add.libraries ?? []).map((l) => l.scope).sort();
    const changed = changedScopes(add).sort();
    const afterAdd = await scopeSnapshots();
    const countCheck = { indep: INDEPENDENT_LIBRARY_SCOPES.filter((s) => afterAdd[s].videos - countsBefore[s].videos === 1).length, core: ['FULL_MEDICINE', 'FULL_NURSING', 'FULL_PHARMACY'].filter((s) => afterAdd[s].videos === countsBefore[s].videos).length };
    const coreMembers = [];
    for (const s of ['FULL_MEDICINE', 'FULL_NURSING', 'FULL_PHARMACY']) if ((await stampMembers(s, stamp)).includes(v2)) coreMembers.push(s);
    const addAgain = await patient(() => admin.post(multiPath('items'), { allIndependentLibraries: true, kind: 'video', itemId: v2 }));
    const remove = await patient(() => admin.post(multiPath('items/remove'), { allIndependentLibraries: true, kind: 'video', itemId: v2 }));
    const restored = await scopeSnapshots();
    check('LA8', `All independent libraries: ${scopes.length} libraries (${scopes.join(',')}); equals the nine independent: ${sameJson(scopes, [...INDEPENDENT_LIBRARY_SCOPES].sort())}; changed ${changed.length}; nine +1 ${countCheck.indep}/9, core unchanged ${countCheck.core}/3, core members ${coreMembers.join(',') || 'none'}; add again changed ${changedScopes(addAgain).length}; remove changed ${changedScopes(remove).length}; restored ${sameJson(restored, countsBefore)}`,
      sameJson(scopes, [...INDEPENDENT_LIBRARY_SCOPES].sort()) && changed.length === 9 && countCheck.indep === 9 && countCheck.core === 3 && coreMembers.length === 0 && changedScopes(addAgain).length === 0 && changedScopes(remove).length === 9 && sameJson(restored, countsBefore));
  });

  // B3 replace changes only libraries that hold the item being taken out.
  await section('LA-replace-holders', async () => {
    await patient(() => admin.post(multiPath('items'), { scopes: ['FULL_DENTISTRY'], kind: 'video', itemId: v1 }));
    const replace = await patient(() => admin.post(multiPath('items/replace'), { scopes: ['FULL_DENTISTRY', 'FULL_OPTOMETRY'], kind: 'video', removeItemId: v1, addItemId: v2 }));
    const lines = Object.fromEntries((replace.libraries ?? []).map((l) => [l.scope, l.result?.changed]));
    const dent = await stampMembers('FULL_DENTISTRY', stamp);
    const opto = await stampMembers('FULL_OPTOMETRY', stamp);
    await patient(() => admin.post(multiPath('items/remove'), { scopes: ['FULL_DENTISTRY'], kind: 'video', itemId: v2 }));
    check('LA9', `Replace only where the old item is held: Dentistry changed ${lines.FULL_DENTISTRY}, Optometry changed ${lines.FULL_OPTOMETRY}; Dentistry now V2 only ${dent.includes(v2) && !dent.includes(v1)}; Optometry untouched ${!opto.includes(v2) && !opto.includes(v1)}`,
      lines.FULL_DENTISTRY === true && lines.FULL_OPTOMETRY === false && dent.includes(v2) && !dent.includes(v1) && !opto.includes(v2) && !opto.includes(v1));
  });

  // B3 locked items are refused: a native independent-library video, a Nursing G9 video and a copy from a locked source.
  await section('LA-locks', async () => {
    const dentNative = (await libraryRows('FULL_DENTISTRY', 'native'))[0];
    const g9 = (await libraryRows('FULL_NURSING')).find((v) => v.visibilityScope === 'FULL_NURSING_G9');
    const dentAdd = dentNative ? await adminErr(() => admin.post('/v1/admin/video-library/libraries/FULL_PHARMACY/items', { kind: 'video', itemId: dentNative.id })) : null;
    const g9Add = g9 ? await adminErr(() => admin.post('/v1/admin/video-library/libraries/FULL_PHARMACY/items', { kind: 'video', itemId: g9.id })) : null;
    const g9Copy = await adminErr(() => admin.post('/v1/admin/video-library/libraries/FULL_PHARMACY/copy', { sourceScope: 'FULL_NURSING_G9', dryRun: true }));
    const dentCopy = await adminErr(() => admin.post('/v1/admin/video-library/libraries/FULL_PHARMACY/copy', { sourceScope: 'FULL_DENTISTRY', dryRun: true }));
    const dentOk = dentNative ? dentAdd?.code === 'library_item_locked' : true;
    const g9Ok = g9 ? g9Add?.code === 'library_item_locked' : true;
    const ok = dentOk && g9Ok && g9Copy.code === 'invalid_source_scope' && dentCopy.code === 'invalid_source_scope';
    check('LA10', `locked sharing refused: independent native video ${dentNative ? dentAdd.code ?? `HTTP ${dentAdd.status}` : 'none found (skipped)'}; Nursing G9 video ${g9 ? g9Add.code ?? `HTTP ${g9Add.status}` : 'none found (skipped)'}; copy from G9 ${g9Copy.code ?? `HTTP ${g9Copy.status}`}; copy from an independent library ${dentCopy.code ?? `HTTP ${dentCopy.status}`}`, ok);
  });

  // B3 copy from a library: Default / Only / Leave out previews (dry run, nothing written) and an idempotent apply that adds nothing.
  await section('LA-copy-modes', async () => {
    let chosen = null;
    for (const [target, source] of [['FULL_PHARMACY', 'FULL_MEDICINE'], ['FULL_NURSING', 'FULL_MEDICINE'], ['FULL_MEDICINE', 'FULL_PHARMACY'], ['FULL_MEDICINE', 'FULL_NURSING']]) {
      const preview = await patient(() => admin.post(`/v1/admin/video-library/libraries/${target}/copy`, { sourceScope: source, dryRun: true }));
      const addable = (preview.collections ?? []).filter((c) => c.action === 'add' && c.videos > 0);
      if (addable.length) { chosen = { target, source, preview, pick: addable[0], addable: addable.length }; break; }
    }
    if (!chosen) { check('LA11', 'no target library had a source collection to preview copying', 'BLOCKED'); return; }
    const base = `/v1/admin/video-library/libraries/${chosen.target}/copy`;
    const only = await patient(() => admin.post(base, { sourceScope: chosen.source, collectionIds: [chosen.pick.id], dryRun: true }));
    const exclude = await patient(() => admin.post(base, { sourceScope: chosen.source, excludeCollectionIds: [chosen.pick.id], dryRun: true }));
    out.copyPreview = {
      target: chosen.target, source: chosen.source, addableCollections: chosen.addable,
      defaultAdded: chosen.preview.videosAdded, defaultCollections: chosen.preview.collectionsAdded,
      onlyVideos: only.videosAdded, onlyCollections: only.collectionsAdded,
      excludedVideos: exclude.videosExcluded, excludedVideosAdded: exclude.videosAdded, excludedCollections: exclude.collectionsAdded,
    };
    const defaultOk = chosen.preview.dryRun === true && chosen.preview.collectionsAdded >= 1 && chosen.preview.videosAdded >= chosen.pick.videos;
    const onlyOk = only.dryRun === true && (only.collections ?? []).length === 1 && only.collections[0].id === chosen.pick.id && only.videosAdded === chosen.pick.videos && only.collectionsAdded === 1;
    const excludeOk = exclude.dryRun === true && !(exclude.collections ?? []).some((c) => c.id === chosen.pick.id)
      && (exclude.excludedCollectionTitles ?? []).includes(chosen.pick.title) && exclude.videosExcluded >= chosen.pick.videos
      && exclude.videosAdded === chosen.preview.videosAdded - chosen.pick.videos && exclude.collectionsAdded === chosen.preview.collectionsAdded - 1;
    check('LA11-default', `${chosen.target} from ${chosen.source} (Default): ${chosen.preview.collectionsAdded} collection(s) and ${chosen.preview.videosAdded} video(s) to add (${chosen.addable} addable collection(s); pick "${chosen.pick.title}" ${chosen.pick.videos} video(s))`, defaultOk);
    check('LA11-only', `Only "${chosen.pick.title}": ${only.collections?.length ?? 0} collection line(s), ${only.videosAdded} video(s) and ${only.collectionsAdded} collection to add`, onlyOk);
    check('LA11-leave-out', `Leave out "${chosen.pick.title}": ${exclude.collections?.length ?? 0} collection line(s), ${exclude.videosExcluded} video(s) left out, ${exclude.videosAdded} to add; title named ${(exclude.excludedCollectionTitles ?? []).includes(chosen.pick.title)}`, excludeOk);

    // Applying a copy to a library that already holds every matching collection/video must add nothing and change nothing.
    let noop = null;
    for (const target of INDEPENDENT_LIBRARY_SCOPES) {
      const pre = await patient(() => admin.post(`/v1/admin/video-library/libraries/${target}/copy`, { sourceScope: 'FULL_MEDICINE', subtest: 'writing', dryRun: true }));
      if (pre.videosAdded === 0 && pre.collectionsAdded === 0) {
        const applied = await patient(() => admin.post(`/v1/admin/video-library/libraries/${target}/copy`, { sourceScope: 'FULL_MEDICINE', subtest: 'writing', dryRun: false }));
        noop = { target, applied: { dryRun: applied.dryRun, videosAdded: applied.videosAdded, collectionsAdded: applied.collectionsAdded, videosAlreadyIn: applied.videosAlreadyIn } };
        break;
      }
    }
    if (noop) check('LA11-apply-noop', `idempotent apply (${noop.target} already held every Medicine Writing video): dryRun ${noop.applied.dryRun}, added ${noop.applied.videosAdded} video(s) and ${noop.applied.collectionsAdded} collection(s), ${noop.applied.videosAlreadyIn} already in`, noop.applied.dryRun === false && noop.applied.videosAdded === 0 && noop.applied.collectionsAdded === 0);
    else check('LA11-apply-noop', 'no independent library already held every Medicine Writing collection; no write copy was applied', 'INFO');
    const countsNow = await scopeSnapshots();
    check('LA11-readonly', 'copy previews and the no-op apply changed no library counts or learner access', sameJson(countsNow, countsBefore) && (await homeVideos(learner)).ids.size === homeIdsBefore.length);
  });

  // B5 web playback policy (playback is native-app only) and B4 signed-out refusals.
  await section('LA-policy', async () => {
    const challenge = await learner.call('POST', '/v1/video-library/attestation/challenge', {});
    const web = publishedId ? await learner.call('POST', `/v1/video-library/videos/${publishedId}/playback-session`, { nonce: challenge.json?.nonce, platform: 'web', keyId: 'browser-session', signature: '' }) : null;
    const challenge2 = await learner.call('POST', '/v1/video-library/attestation/challenge', {});
    const native = publishedId ? await learner.call('POST', `/v1/video-library/videos/${publishedId}/playback-session`, { nonce: challenge2.json?.nonce, platform: 'desktop', keyId: 'qa-unconfigured', signature: '00' }) : null;
    check('LA12', `playback policy: web request ${web ? `HTTP ${web.status} ${web.json?.code ?? ''}` : 'no published video'}; unattested desktop request ${native ? `HTTP ${native.status} ${native.json?.code ?? ''}` : 'no published video'}`,
      Boolean(publishedId) && challenge.ok && web?.status === 403 && web?.json?.code === 'native_client_required' && native?.status === 403 && ['attestation_unavailable', 'attestation_invalid'].includes(native?.json?.code));

    const calls = [
      ['GET', '/v1/video-library'],
      ['GET', `/v1/video-library/videos/${publishedId ?? 'none'}`],
      ['POST', `/v1/video-library/videos/${publishedId ?? 'none'}/playback-session`, {}],
      ['POST', '/v1/video-library/attestation/challenge', {}],
      ['POST', `/v1/video-library/videos/${publishedId ?? 'none'}/progress`, { positionSeconds: 1 }],
      ['GET', '/v1/subscriptions/me'],
      ['GET', '/v1/cart'],
      ['POST', '/v1/cart/items', {}],
      ['POST', '/v1/checkout/sessions', {}],
      ['POST', '/v1/subscriptions/me/portal-session', {}],
      ['GET', '/v1/admin/video-library/libraries'],
    ];
    const rows = [];
    for (const [method, path, body] of calls) {
      const res = await fetch(`${API_URL}${path}`, {
        method, headers: { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web' },
        ...(body === undefined ? {} : { body: JSON.stringify(body) }), signal: AbortSignal.timeout(30_000),
      });
      rows.push({ method, path: path.replace(publishedId ?? 'none', ':id'), status: res.status });
    }
    out.signedOut = rows;
    check('LA13', `signed-out calls refused: ${rows.map((r) => `${r.method} ${r.path} ${r.status}`).join('; ')}`, rows.every((r) => [401, 403].includes(r.status)));
  });

  // Cleanup and proof: temp videos gone, every library count identical, learner list unchanged.
  const removed = [];
  for (const id of [v1, v2]) {
    const ok = await removeTempVideo(id);
    const rec = temporaryVideos.find((x) => x.id === id);
    if (rec) rec.removed = ok;
    report.cleanup.push({ key: `video:${id}`, removed: ok });
    removed.push(ok);
  }
  const gone = [];
  for (const id of [v1, v2]) gone.push((await adminErr(() => admin.get(`/v1/admin/video-library/videos/${id}`))).status === 404);
  const leftover = await admin.get(`/v1/admin/video-library/videos?q=${encodeURIComponent(stamp)}&pageSize=50`);
  const leftoverCount = (Array.isArray(leftover) ? leftover : leftover.items ?? []).length;
  const countsAfter = await scopeSnapshots();
  const homeAfter = await homeVideos(learner);
  check('LA14', `cleanup: temporary videos removed ${removed.filter(Boolean).length}/2, 404 ${gone.filter(Boolean).length}/2, query finds ${leftoverCount} row(s); library counts identical to before the run ${sameJson(countsAfter, countsInitial)}; learner sees ${homeAfter.ids.size} videos (before ${homeIdsBefore.length})`,
    removed.every(Boolean) && gone.every(Boolean) && leftoverCount === 0 && sameJson(countsAfter, countsInitial) && homeAfter.ids.size === homeIdsBefore.length && homeIdsBefore.every((id) => homeAfter.ids.has(id)));
}

// ───────────────────────── checklist-checks (final QA checklist 16 Dec 2026, items 03 to 08; read only, no model call, no write) ─────────────────────────
async function checklistChecks() {
  const out = (report.data.checklistChecks = {});
  const campaignState = (overview) => (overview?.campaigns ?? []).map((c) => ({ id: c.id, name: c.name, state: c.state, enabled: c.enabled ?? null }));
  const trialState = (overview) => ({ master: overview?.master, mode: overview?.mode, effectiveMode: overview?.effectiveMode });
  const fpBefore = await admin.get('/v1/admin/free-practice/');
  const trialBefore = await admin.get('/v1/admin/free-practice/trial');
  out.campaigns = campaignState(fpBefore);
  out.trial = { ...trialState(trialBefore), live: trialBefore?.live ?? null, counts: trialBefore?.counts ?? null };
  check('CC-state', `Free Practice campaigns: ${out.campaigns.map((c) => `${c.id}:${c.state}${c.enabled ? '(enabled)' : ''}`).join(', ') || 'none'}; Free Trial master ${out.trial.master}, mode ${out.trial.mode}, effective ${out.trial.effectiveMode}, live ${out.trial.live}`, 'INFO');

  // AICC self-check: the Speaking failed-card gate rows and the OW-012 medicine-date guard rows.
  const aicc = await admin.post(`${AICC}/self-check`, {});
  const cases = aicc?.cases ?? [];
  const speakingRows = cases.filter((c) => /latest finished check failed|failed a later check/i.test(c.name ?? ''));
  const owRows = cases.filter((c) => /Writing Factory OW-012/i.test(c.group ?? ''));
  out.aicc = { total: aicc?.total ?? null, passed: aicc?.passed ?? null, failed: aicc?.failed ?? null, speakingRows: speakingRows.map((c) => ({ name: c.name, ok: c.ok })), owRows: owRows.map((c) => ({ name: c.name, ok: c.ok })) };
  check('CC-aicc', `AICC self-check ${aicc?.passed}/${aicc?.total} passed, ${aicc?.failed} failed; Speaking failed-card rows ${speakingRows.filter((c) => c.ok).length}/${speakingRows.length}; OW-012 medicine-date rows ${owRows.filter((c) => c.ok).length}/${owRows.length}`,
    aicc?.failed === 0 && aicc?.total > 0 && speakingRows.length >= 2 && speakingRows.every((c) => c.ok) && owRows.length >= 5 && owRows.every((c) => c.ok));
  for (const c of [...speakingRows, ...owRows]) say(`    ${c.ok ? 'PASS' : 'FAIL'} ${c.group}: ${c.name} - ${clip(c.detail, 160)}`);
  const aiccFailed = cases.filter((c) => !c.ok);
  for (const c of aiccFailed.slice(0, 12)) say(`    FAIL ${c.group}: ${c.name} - ${clip(c.detail, 160)}`);

  const validator = await admin.post('/v1/admin/writing/validator-self-check', {});
  const validatorFailing = (validator?.cases ?? []).filter((c) => !c.ok).map((c) => ({ group: c.group, name: c.name, detail: c.detail }));
  out.validator = { total: validator?.total ?? null, passed: validator?.passed ?? null, failed: validator?.failed ?? null, version: validator?.validatorVersion ?? null, failing: validatorFailing };
  check('CC-validator', `Writing validator self-check ${validator?.passed}/${validator?.total} passed (validator ${validator?.validatorVersion})`, (validator?.failed ?? 0) === 0 && validator?.total > 0);
  for (const row of validatorFailing) say(`    FAIL [${row.group}] ${row.name}`);

  const fp = await admin.post('/v1/admin/free-practice/self-check', {});
  const fpRows = fp?.rows ?? [];
  const fpFail = fpRows.filter((r) => !r.passed);
  out.freePractice = { passed: fp?.passed ?? null, failed: fp?.failed ?? null, rows: fpRows.length };
  check('CC-free-practice', `Free Practice self-check ${fp?.passed}/${(fp?.passed ?? 0) + (fp?.failed ?? 0)} passed, ${fp?.failed} failed${fpFail.length ? ` (${fpFail.map((r) => `${r.id}: ${clip(r.scenario, 80)}`).join('; ')})` : ''}`, fp?.failed === 0 && fp?.passed > 0);

  const trial = await admin.post('/v1/admin/free-practice/trial/self-check', {});
  const trialRows = trial?.rows ?? [];
  const trialFail = trialRows.filter((r) => !r.passed);
  out.freeTrial = { passed: trial?.passed ?? null, failed: trial?.failed ?? null, rows: trialRows.length };
  check('CC-free-trial', `Free Trial self-check ${trial?.passed}/${(trial?.passed ?? 0) + (trial?.failed ?? 0)} passed, ${trial?.failed} failed${trialFail.length ? ` (${trialFail.map((r) => `${r.id}: ${clip(r.scenario, 80)}`).join('; ')})` : ''}`, trial?.failed === 0 && trial?.passed > 0);
  for (const r of trialRows.filter((x) => ['INFO-01', 'INFO-02', 'INFO-03'].includes(x.id))) say(`    ${r.id}: ${clip(r.detail, 220)}`);
  for (const r of fpRows.filter((x) => !x.passed).slice(0, 8)) say(`    FAIL ${r.id}: ${clip(r.scenario, 100)} - ${clip(r.detail, 140)}`);

  const fpAfter = await admin.get('/v1/admin/free-practice/');
  const trialAfter = await admin.get('/v1/admin/free-practice/trial');
  out.unchanged = sameJson(out.campaigns, campaignState(fpAfter)) && sameJson({ master: out.trial.master, mode: out.trial.mode, effectiveMode: out.trial.effectiveMode }, trialState(trialAfter));
  check('CC-unchanged', 'campaign and trial switches unchanged by these read-only checks (nothing switched on for everyone)', out.unchanged);

  const coverage = await adminTry(`${AICC}/speaking/live-coverage`);
  out.liveCoverage = coverage?.error ? { error: clip(coverage.error, 160) } : { keys: Object.keys(coverage ?? {}).slice(0, 12) };
  check('CC-speaking-coverage', `Speaking live coverage (read only): ${coverage?.error ? `unavailable (${clip(coverage.error, 100)})` : Object.keys(coverage ?? {}).join(', ')}`, coverage && !coverage.error ? 'INFO' : 'BLOCKED');
}

async function materialsAccess() {
  const out = (report.data.materialsAccess = { rows: [] });
  const exempt = String((await admin.get('/v1/admin/runtime-settings')).security?.deviceVerificationExemptEmails ?? '');
  check('MA-exempt', `device-exemption list before this run: ${exempt.split(',').filter(Boolean).length} account(s), ${exempt.length} of 2000 characters`, 'INFO');
  const flat = await flatFolders();
  const professionFolders = flat.filter((f) => f.scope === 'profession' && ['writing', 'speaking'].includes(f.subtest));
  const vetWriting = professionFolders.find((f) => f.subtest === 'writing' && f.profession === 'veterinary');
  const vetFile = vetWriting?.files.find((f) => f.title === VET_PDF_TITLE);
  if (!vetFile) { check('MA0', 'the Veterinary material file does not exist yet: run vet-materials first', 'BLOCKED'); return; }
  const expired = { startsAt: iso(Date.now() - 40 * 86_400_000), expiresAt: iso(Date.now() - 86_400_000) };
  const cases = [
    ...ALLIED.map((id) => ({ key: `paid-${id}`, profession: id, plan: 'full-allied-health' })),
    { key: 'paid-medicine', profession: 'medicine', plan: 'full-practice-medicine' },
    ...['nursing', 'pharmacy', 'physiotherapy'].map((id) => ({ key: `paid-${id}`, profession: id, plan: `full-${id}` })),
    { key: 'free-veterinary', profession: 'veterinary', plan: null },
    { key: 'expired-veterinary', profession: 'veterinary', plan: 'full-allied-health', dates: expired },
  ];
  const only = VERSION_ID ? VERSION_ID.split(',').map((x) => x.trim()) : null;
  for (const c of cases.filter((x) => !only || only.includes(x.key))) {
    await section(`MA ${c.key}`, async () => {
      const learner = await qaLearner(`mat-${c.key}`, c.profession);
      if (c.plan) {
        await admin.post(`/v1/admin/users/${learner.userId}/access/packages`, { planCode: c.plan, ...(c.dates ?? {}), makePrimary: true, grantIncludedCredits: false, overrideProfessionMismatch: false, examMode: 'computer', reason: 'Owner handoff 11 Dec 2026: materials access check (disposable account)' });
      }
      let tree;
      try {
        tree = await learner.call('GET', '/v1/materials');
      } catch (error) {
        if (!c.dates || !/subscription_expired/.test(message(error))) throw error;
        out.rows.push({ key: c.key, profession: c.profession, plan: c.plan, expired: true, signIn: 'subscription_expired' });
        check(`MA-${c.key}`, `${c.key}: the learner whose package has expired is refused at sign-in (subscription_expired), so no materials can be listed or downloaded`, 'PASS');
        return;
      }
      const ids = new Set();
      const fileIds = new Set();
      const walk = (nodes) => { for (const n of nodes ?? []) { ids.add(n.id); for (const f of n.files ?? []) fileIds.add(f.id); walk(n.folders); } };
      walk(tree.json?.folders);
      const seen = professionFolders.filter((f) => ids.has(f.id));
      const foreign = seen.filter((f) => f.profession !== c.profession);
      const eligible = Boolean(c.plan) && !c.dates;
      const ticket = await learner.call('POST', `/v1/materials/files/${vetFile.id}/download-ticket`, {});
      let downloaded = null;
      if (ticket.ok) {
        const res = await fetch(`${API_URL}/v1/materials/downloads/${ticket.json.ticket}`, { signal: AbortSignal.timeout(120_000) });
        const bytes = Buffer.from(await res.arrayBuffer());
        downloaded = { status: res.status, bytes: bytes.length, sha256: createHash('sha256').update(bytes).digest('hex') };
      }
      const mayHave = eligible && c.profession === 'veterinary';
      const row = { key: c.key, profession: c.profession, plan: c.plan, expired: Boolean(c.dates), tree: tree.status, folders: seen.map((f) => `${f.subtest}:${f.profession}:${f.files.filter((x) => x.status === 'Published').length}`), foreign: foreign.length, vetFileListed: fileIds.has(vetFile.id), ticket: ticket.status, downloaded };
      out.rows.push(row);
      const ok = tree.ok && foreign.length === 0 && (eligible || seen.length === 0) && row.vetFileListed === mayHave && ticket.ok === mayHave
        && (!mayHave || downloaded?.sha256 === report.data.vetMaterials?.vetWriting?.sha256 || downloaded?.status === 200);
      check(`MA-${c.key}`, `${c.key}: sees ${row.folders.join(', ') || 'no profession Writing/Speaking folder'}; ${foreign.length} other-profession folder(s); Veterinary PDF listed ${row.vetFileListed}, ticket HTTP ${ticket.status}${downloaded ? `, download HTTP ${downloaded.status} ${downloaded.bytes} bytes sha256 ${downloaded.sha256.slice(0, 12)}` : ''}`, ok);
    });
  }
}

// ───────────────────────── pharmacy-paper (owner handoff 11 Dec 2026; paid) ─────────────────────────
// Five fictional Pharmacy cases with synthetic handwriting, through the real learner Paper route. The case notes and page images arrive as an encrypted
// release asset (QA_PKG_FILE, key QA_PKG_KEY), deleted after the run; the reference transcripts and expected errors never leave the dispatcher's machine.
// The tasks are DRAFTS that only this run's disposable learner may start (tunable writing.qa_draft_task_user_ids, cleared again at the end).
const QA_DRAFT_KEY = 'writing.qa_draft_task_user_ids';
function fixturePackage() {
  const box = readFileSync(process.env.QA_PKG_FILE);
  const d = createDecipheriv('aes-256-gcm', Buffer.from(process.env.QA_PKG_KEY, 'base64'), box.subarray(0, 12));
  d.setAuthTag(box.subarray(12, 28));
  return JSON.parse(Buffer.concat([d.update(box.subarray(28)), d.final()]).toString('utf8'));
}
async function draftTask(c) {
  const list = listOf(await admin.get('/v1/admin/writing/tasks?profession=pharmacy&status=draft&pageSize=200'));
  let task = list.find((t) => t.title === c.title);
  if (!task) {
    task = await admin.post('/v1/admin/writing/tasks', {
      title: c.title, profession: 'pharmacy', letterType: c.letterType, writerRole: c.writerRole, todayDate: c.todayDate, taskPromptMarkdown: c.taskPrompt,
      recipientRawText: c.recipient, readingTimeSeconds: 60, writingTimeSeconds: 2400, simulationModes: 'both', wordGuideMin: 180, wordGuideMax: 200,
      sourceProvenance: 'Fictional engineering QA case (owner handoff 11 Dec 2026). Test data only: never publish.',
    });
  }
  await admin.put(`/v1/admin/writing/tasks/${task.id}/case-notes`, { sentences: c.lines.map((text, i) => ({ ordinal: i + 1, text, relevance: 'relevant' })) });
  return { id: task.id, title: c.title, letterType: c.letterType, profession: 'pharmacy', text: '' };
}

async function pharmacyPaper() {
  const { cases } = fixturePackage();
  report.data.paper = { label: SYNTHETIC, sets: [] };
  const out = (report.data.pharmacyPaper = { tasks: {}, downloads: {} });
  const learner = await qaLearner('phpaper', 'pharmacy');
  const { userId } = learner;
  check('PP1', `disposable Pharmacy learner signed in; device exemption needed: ${Boolean(learner.exempt)}`, 'INFO');
  try {
    await api.setWritingCredits(admin, userId, 20, iso(Date.now() + 2 * 86_400_000));

    // The two published Pharmacy tasks and their Stimulus PDFs as an eligible Pharmacy learner sees them.
    for (const [label, versionId] of PHARMACY_APPROVE) {
      await section(`PP ${label}`, async () => {
        const taskId = (await admin.get(`${AICC}/writing/versions/${versionId}/publish-plan`)).scenarioId;
        const pdf = (await admin.get(`/v1/admin/writing/tasks/${taskId}`)).stimulusPdfMediaAssetId;
        const view = await learner.call('GET', `/v1/writing/scenarios/${taskId}`);
        const res = await fetch(`${API_URL}/v1/media/${pdf}/content`, { headers: { ...learner.call.headers }, signal: AbortSignal.timeout(120_000) });
        const bytes = Buffer.from(await res.arrayBuffer());
        const before = /"modelAnswerText"\s*:\s*"[^"]/.test(JSON.stringify(view.json ?? {}));
        out.downloads[label] = { taskId, viewStatus: view.status, downloadStatus: res.status, bytes: bytes.length, answerBeforeSubmit: before };
        check(`PP2-${label}`, `${label}: task view HTTP ${view.status}, Stimulus PDF HTTP ${res.status} ${bytes.length} bytes, Model Answer before submission: ${before}`,
          view.ok && res.status === 200 && bytes.subarray(0, 4).toString('latin1') === '%PDF' && !before);
      });
    }

    const tasks = [];
    for (const c of cases) {
      const task = await draftTask(c);
      tasks.push({ c, task });
      out.tasks[c.id] = { taskId: task.id };
      check(`PP3-${c.id}`, `${c.id}: draft task ${task.id} (${c.letterType}), ${c.lines.length} case-note line(s), not published`, 'INFO');
    }
    await setTunable(QA_DRAFT_KEY, userId);
    await sleep(45_000); // both processes read a new tunable within 20 s
    const availability = await learner.call('GET', '/v1/writing/paper/availability');
    out.availabilityBefore = availability.json;
    check('PP4', `Paper availability: enabled ${availability.json?.enabled}, ${availability.json?.remainingAssessments} letter(s) fundable, ${availability.json?.creditsPerAssessment} credit(s) each, free practice ${availability.json?.freePractice}`, availability.json?.enabled === true);
    out.creditsBefore = await api.creditSnapshot(admin, userId);

    await Promise.all(tasks.map(async ({ c, task }) => {
      const started = Date.now();
      await section(`PP ${c.id}`, async () => {
        const dir = mkdtempSync(join(tmpdir(), 'aicc-ph-'));
        const pages = c.pages.map((p) => ({ bytes: Buffer.from(p.b64, 'base64'), width: p.width, height: p.height }));
        await paperAttempt(learner, task, c.id, pages, null, dir);
        out.tasks[c.id].elapsedSeconds = Math.round((Date.now() - started) / 1000);
      });
    }));
    out.creditsAfter = await api.creditSnapshot(admin, userId);
    out.availabilityAfter = (await learner.call('GET', '/v1/writing/paper/availability')).json;
    say(`  letters fundable: ${out.availabilityBefore?.remainingAssessments} before, ${out.availabilityAfter?.remainingAssessments} after ${cases.length} submissions`);
  } finally {
    await setTunable(QA_DRAFT_KEY, '').then(() => check('PP8', 'the QA draft-task account list is empty again', 'PASS'))
      .catch((error) => check('PP8', `the QA draft-task account list could NOT be cleared: ${message(error)}`, 'FAIL'));
  }
}

// ───────────────────────── packs-release (owner approval in chat, 9 Dec 2026) ─────────────────────────
// The 8 Dec 2026 final acceptance audit found Veterinary (no pack at all) and Radiography transfer (no own pack) blocked.
// The owner approved exactly these packs in chat on 9 Dec 2026 ("i am approving them --- ok"). Each is created as a
// draft through the normal governance endpoint with that approval stored as its evidence, then approved by the normal
// approval call. RulesJson is the same small manifest the 20260907090000 migration uses, naming the released registry.
const PACK_RELEASE_VERSION = 'final-audit-v1.6-2026-12-09';
const PACK_RELEASE = [
  ['veterinary', 'routine_referral'], ['veterinary', 'urgent_referral'], ['veterinary', 'discharge'],
  ['veterinary', 'non_medical_referral'], ['veterinary', 'other'], ['radiography', 'transfer'],
  // Owner popup answer "Approve all missing" (10 Dec 2026): the transfer packs still missing and referral_to_gp for the 12 professions.
  ['dentistry', 'transfer'], ['pharmacy', 'transfer'], ['veterinary', 'transfer'],
  ...['medicine', 'nursing', 'pharmacy', 'physiotherapy', 'dentistry', 'radiography', 'dietetics', 'occupational-therapy', 'optometry', 'speech-pathology', 'podiatry', 'veterinary']
    .map((p) => [p, 'referral_to_gp']),
];
const PACK_RELEASE_BATCH2 = new Set(['dentistry transfer', 'pharmacy transfer', 'veterinary transfer',
  ...['medicine', 'nursing', 'pharmacy', 'physiotherapy', 'dentistry', 'radiography', 'dietetics', 'occupational-therapy', 'optometry', 'speech-pathology', 'podiatry', 'veterinary'].map((p) => `${p} referral_to_gp`)]);
const REGISTRY = { release: 'v1.6-final-audit', sha256: '1653ad92ec9867294fb27b01da751ca43fe19c77a2b1935fdad5bf566f4f9e32', pack: '2.7.0-final-audit' };

async function packsRelease() {
  if (!VET_APPROVE) { check('PR', 'refused: packs-release needs confirm_vet_approve=yes; nothing was created or approved', 'BLOCKED'); return; }
  const results = [];
  for (const [profession, letterType] of PACK_RELEASE) {
    const label = `${profession} ${letterType}`;
    const existing = (await admin.get(`${PACKS}?profession=${profession}`) ?? [])
      .filter((p) => p.letterType === letterType);
    if (existing.some(isLive)) { check('PR', `${label}: already approved and candidate-facing; nothing changed`, 'INFO'); results.push({ profession, letterType, state: 'already_live' }); continue; }
    let pack = existing.find((p) => p.versionKey === PACK_RELEASE_VERSION);
    try {
      if (!pack) {
        pack = await admin.post(PACKS, {
          profession, letterType, versionKey: PACK_RELEASE_VERSION,
          rulesJson: JSON.stringify({
            registryVersion: REGISTRY.release, registrySha256: REGISTRY.sha256, rulebookVersion: REGISTRY.pack,
            source: 'OET_AI_Rules_Master.jsonl', rulebook: `rulebooks/writing/${profession}/rulebook.v1.json`, profession, packLetterType: letterType,
          }),
          approvalEvidenceJson: JSON.stringify({
            approvedBy: 'Dr Ahmed Hesham', channel: 'owner chat with the coding agent',
            ...(PACK_RELEASE_BATCH2.has(label)
              ? { approvalDate: '2026-12-10', ownerWords: 'Approve all missing (answer to the pack-approval question, 10 Dec 2026)',
                  basis: 'Owner approval in chat, 10 Dec 2026, of every Writing pack still missing after the 9 Dec 2026 close-out: Transfer for Dentistry, Pharmacy and Veterinary and referral_to_gp for the 12 professions.' }
              : { approvalDate: '2026-12-09', ownerWords: 'i am approving them --- ok',
                  basis: 'Owner approval in chat, 9 Dec 2026, of the Veterinary routine referral, urgent referral, discharge, non-medical referral and other packs and the Radiography transfer pack, after the 8 Dec 2026 Writing and Speaking Factory final acceptance audit found them blocked (profession_pack_not_approved / letter_type_pack_not_approved).' }),
            evidence: `Canonical registry ${REGISTRY.release} (sha256 ${REGISTRY.sha256}); rulebooks/writing/${profession}/rulebook.v1.json version ${REGISTRY.pack}.`,
            recordedBy: 'scripts/qa/aicc-acceptance-7dec.mjs phase packs-release',
          }),
        });
      }
      const approved = await admin.post(`${PACKS}/${pack.id}/approve`, {});
      const ok = approved?.status === 'Approved' && approved?.candidateFacing === true;
      check('PR', `${label}: pack ${approved?.id} ${approved?.versionKey} ${approved?.status}, candidate-facing ${approved?.candidateFacing}`, ok);
      results.push({ profession, letterType, id: approved?.id, state: ok ? 'approved' : 'not_approved' });
    } catch (error) {
      check('PR', `${label}: refused ${error?.code ?? 'error'} (HTTP ${error?.status ?? '?'}) ${error?.detail ?? message(error)}`, 'FAIL');
      results.push({ profession, letterType, state: 'refused', code: error?.code ?? null });
    }
  }
  report.data.packsRelease = results;
  // Coverage matrix after the release: every profession x letter type and whether an approved pack (own or fallback) covers it.
  const all = await admin.get(PACKS) ?? [];
  const live = all.filter(isLive);
  const types = ['routine_referral', 'urgent_referral', 'discharge', 'transfer', 'non_medical_referral', 'referral_to_gp', 'other'];
  const professions = [...new Set(live.map((p) => p.profession))].sort();
  const matrix = professions.map((profession) => {
    const own = new Set(live.filter((p) => p.profession === profession).map((p) => p.letterType));
    const row = { profession };
    for (const t of types) row[t] = own.has(t) ? 'own' : OWN_PACK_TYPES.has(t) ? 'BLOCKED' : (own.has('other') || own.has('routine_referral')) ? 'fallback' : 'BLOCKED';
    return row;
  });
  report.data.packCoverage = matrix;
  say(`  coverage (${live.length} approved packs): own = its own pack, fallback = the other/routine_referral pack, BLOCKED = refused`);
  for (const row of matrix) say(`    ${row.profession}: ${types.map((t) => `${t}=${row[t]}`).join(', ')}`);
}

// Invented case notes, task and letter (7 Dec 2026): no real animal, owner or clinician.
const VET_TASK = "Using the information in the case notes, write a letter of referral to Dr Alan Pierce, Veterinary Orthopaedic Surgeon, Northfield Referral Hospital, 22 Park Road, Northfield, requesting assessment and management of Bella's left hind limb lameness. In your answer: expand the relevant notes into complete sentences; do not use note form; use letter format. The body of the letter should be approximately 180-200 words.";
const VET_NOTES = [
  'Patient: Bella, 7-year-old female spayed Labrador Retriever, 34 kg',
  'Owner: Mrs Karen Hollis',
  'Date: 3 December 2026',
  'Presenting complaint: intermittent left hind limb lameness for 6 weeks, worse after exercise',
  'Examination: positive drawer sign left stifle, mild effusion, pain on full extension',
  'Radiographs (1 Dec 2026): left stifle joint effusion, early osteophytes, no fracture',
  'Treatment: meloxicam 1.5 mg once daily with food for 14 days; exercise restricted to short lead walks',
  'Progress: partial improvement; lameness persists at a trot',
  'Background: hypothyroidism, levothyroxine 0.6 mg twice daily; weight gain 3 kg over past year',
  'Plan: refer to orthopaedic surgeon - suspected cranial cruciate ligament rupture, assess surgical options',
].join('\n');
const VET_LETTER = [
  'Dr Alan Pierce',
  'Veterinary Orthopaedic Surgeon',
  'Northfield Referral Hospital',
  '22 Park Road',
  'Northfield',
  '',
  '3 December 2026',
  '',
  'Dear Dr Pierce,',
  '',
  'Re: Bella, 7-year-old female spayed Labrador Retriever',
  '',
  'I am writing to refer Bella, owned by Mrs Karen Hollis, for assessment and management of a suspected cranial cruciate ligament rupture of the left stifle.',
  '',
  'Bella has had intermittent left hind limb lameness for six weeks, which is worse after exercise. On examination, there was a positive drawer sign in the left stifle, with mild effusion and pain on full extension. Radiographs taken on 1 December 2026 showed a left stifle joint effusion and early osteophytes, with no fracture.',
  '',
  'Meloxicam, 1.5 mg once daily with food, was commenced for 14 days, and exercise was restricted to short lead walks. Although there has been partial improvement, the lameness persists at a trot.',
  '',
  'Regarding her background, Bella has hypothyroidism, for which she takes levothyroxine, 0.6 mg twice daily. She has gained 3 kg over the past year and now weighs 34 kg.',
  '',
  'I would be grateful if you could advise on the most appropriate surgical options for Bella.',
  '',
  'Should there be any queries, kindly do not hesitate to contact me.',
  '',
  'Yours sincerely,',
  '',
  'Veterinary Surgeon',
].join('\n');

async function vetGrade() {
  const estimates = await admin.get(`${AICC}/writing/assess/estimates`);
  const profession = (estimates?.professions ?? []).find((p) => /veterinary/i.test(String(p))) ?? 'Veterinary';
  report.data.vetGrade = { profession, estimates };
  say(`  synthetic Veterinary routine referral: ${VET_NOTES.split('\n').length} invented case-note lines, letter ${words(VET_LETTER)} words; profession ${profession}, letter type LT-RR; estimate ${usd(estimates?.full?.usd)}`);
  try {
    report.data.vetGrade.run = await assess('G1', {
      profession, letterType: 'LT-RR', taskText: VET_TASK, caseNotes: VET_NOTES, letterText: VET_LETTER, label: `QA 7 Dec vet-grade ${RUN_KEY}`,
    });
  } catch (error) {
    report.data.vetGrade.refusal = { code: error?.code ?? null, status: error?.status ?? null, detail: error?.detail ?? message(error) };
    check('G1', `refused: ${error?.code ?? 'error'} (HTTP ${error?.status ?? '?'}): ${error?.detail ?? message(error)}`, 'BLOCKED');
  }
}

// ───────────────────────── rereview-reconcile (free, read-only; final acceptance audit 8 Dec 2026) ─────────────────────────
// Joins each of the 38 letters the owner had re-reviewed (1 Dec 2026) to its terminal audit outcome and to the stored
// six-criterion result with the rule-pack, model and calibration versions frozen on it. Ids come from the temporary secret
// QA_REREVIEW_IDS. It queues nothing and changes no grade. Ids, actions and integers only; no letter or finding text.
async function rereviewReconcile() {
  const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;
  const ids = [...new Set((process.env.QA_REREVIEW_IDS || '').split(',').map((s) => s.trim().toLowerCase()).filter((s) => uuid.test(s)))];
  check('RR0', `letters named: ${ids.length}`, ids.length > 0 ? 'INFO' : 'BLOCKED');
  const rows = [];
  for (const id of ids) {
    const audit = await admin.get(`/v1/admin/audit-logs?search=${id}&pageSize=100`).catch(() => null);
    const events = (audit?.items ?? []).filter((e) => String(e.action).startsWith('writing.rereview.') && String(e.resource).toLowerCase() === id);
    const terminal = events.filter((e) => /\.(applied|kept_existing|refused)$/.test(e.action)).sort((a, b) => Date.parse(b.timestamp) - Date.parse(a.timestamp));
    const last = terminal[0];
    let summary = null;
    try { summary = JSON.parse(last?.details ?? '{}').summary ?? null; } catch { /* unreadable details: action and time still count */ }
    const r = await adminTry(`/v1/admin/writing/assessment-v11/reports/${id}`);
    const report = r && !r.error ? r : null;
    const row = {
      id, outcome: last ? last.action.replace('writing.rereview.', '') : 'no_terminal_outcome', at: last?.timestamp ?? null,
      terminalEvents: terminal.length, otherEvents: events.length - terminal.length,
      rawBefore: summary?.rawBefore ?? null, rawAfter: summary?.rawAfter ?? null, scaledBefore: summary?.scaledBefore ?? null, scaledAfter: summary?.scaledAfter ?? null,
      criteria: !report ? null
        : report.purposeScore != null ? [report.purposeScore, report.contentScore, report.concisenessClarityScore, report.genreStyleScore, report.organisationLayoutScore, report.languageScore]
        : (report.criteria ?? []).length ? report.criteria.map((c) => `${c.criterionCode}:${c.score}/${c.maximumScore}`) : null,
      score: report?.estimatedPracticeScore ?? null, status: report?.status ?? null,
      rulePack: report?.rulePackVersion ?? null, model: report?.modelVersion ?? null, calibration: report?.calibrationSetVersion ?? null,
    };
    rows.push(row);
    say(`    ${id}: ${row.outcome} ${row.at ?? ''} raw ${row.rawBefore ?? '-'}->${row.rawAfter ?? '-'} scaled ${row.scaledBefore ?? '-'}->${row.scaledAfter ?? '-'}; stored [${row.criteria?.join(',') ?? 'no report'}] = ${row.score ?? '-'} (${row.status ?? '-'}); versions ${row.rulePack ?? '-'} | ${row.model ?? '-'} | ${row.calibration ?? '-'}`);
  }
  report.data.rereviewReconcile = rows;
  const by = (o) => rows.filter((r) => r.outcome === o).length;
  const lowered = rows.filter((r) => r.scaledAfter != null && r.scaledBefore != null && r.scaledAfter < r.scaledBefore).length;
  check('RR1', `applied ${by('applied')}, kept existing ${by('kept_existing')}, refused ${by('refused')}, no terminal outcome ${by('no_terminal_outcome')}; lowered ${lowered}; with a stored six-criterion result ${rows.filter((r) => r.criteria).length}`,
    by('no_terminal_outcome') === 0 && lowered === 0 ? 'PASS' : 'INFO');
}

// Invented Radiography transfer (9 Dec 2026): no real patient or clinician. Run after packs-release approves the transfer pack.
const RADIO_TASK = "Using the information in the case notes, write a letter to Ms Helen Ward, Superintendent Radiographer, Radiology Department, Eastbrook General Hospital, 14 Mill Lane, Eastbrook, transferring Mr Peter Lang's ongoing imaging care. In your answer: expand the relevant notes into complete sentences; do not use note form; use letter format. The body of the letter should be approximately 180-200 words.";
const RADIO_NOTES = [
  'Patient: Mr Peter Lang, DOB 12 March 1961',
  'Date: 9 December 2026',
  'Setting: Radiology Department, Westfield Hospital; patient moving to Eastbrook area on 15 December 2026',
  'History: right lower lobe lung nodule, 9 mm, found on chest radiograph 2 September 2026',
  'CT chest (16 September 2026): solid nodule 9 mm right lower lobe, no lymphadenopathy',
  'CT chest (2 December 2026): nodule unchanged at 9 mm',
  'Plan from respiratory team: repeat CT chest in 3 months (March 2027) per surveillance protocol',
  'Contrast: previous mild urticaria after iodinated contrast (16 September 2026), treated with oral antihistamine; non-contrast CT preferred',
  'Renal function: eGFR 58 mL/min/1.73 m2 (1 December 2026)',
  'Other: claustrophobia, managed with verbal reassurance; images on PACS, transfer by image exchange portal',
].join('\n');
const RADIO_LETTER = [
  'Ms Helen Ward', 'Superintendent Radiographer', 'Radiology Department', 'Eastbrook General Hospital', '14 Mill Lane', 'Eastbrook', '',
  '9 December 2026', '', 'Dear Ms Ward,', '', 'Re: Mr Peter Lang, DOB 12 March 1961', '',
  'I am writing to transfer the ongoing imaging care of Mr Lang, who is moving to the Eastbrook area on 15 December 2026, so that his lung nodule surveillance can continue at your department.',
  '',
  'Mr Lang has a solid 9 mm nodule in the right lower lobe, which was first identified on a chest radiograph on 2 September 2026. A CT scan of the chest on 16 September 2026 confirmed the nodule, with no lymphadenopathy. A repeat CT scan on 2 December 2026 showed that the nodule was unchanged in size.',
  '',
  'Of note, Mr Lang developed mild urticaria after iodinated contrast on 16 September 2026, which was treated with an oral antihistamine. Therefore, a non-contrast CT scan is preferred. His eGFR was 58 mL/min/1.73 m² on 1 December 2026. In addition, he has claustrophobia, which has been managed with verbal reassurance.',
  '',
  'I would be grateful if you could arrange a repeat CT scan of the chest in March 2027, as planned by the respiratory team. His previous images will be sent through the image exchange portal.',
  '',
  'Should there be any queries, kindly do not hesitate to contact me.', '', 'Yours sincerely,', '', 'Radiographer',
].join('\n');

async function radiographyGrade() {
  const estimates = await admin.get(`${AICC}/writing/assess/estimates`);
  const profession = (estimates?.professions ?? []).find((p) => /radiograph/i.test(String(p))) ?? 'Radiography';
  report.data.radiographyGrade = { profession };
  say(`  synthetic Radiography transfer: ${RADIO_NOTES.split('\n').length} invented case-note lines, letter ${words(RADIO_LETTER)} words; profession ${profession}, letter type LT-TR; estimate ${usd(estimates?.full?.usd)}`);
  try {
    report.data.radiographyGrade.run = await assess('G2', {
      profession, letterType: 'LT-TR', taskText: RADIO_TASK, caseNotes: RADIO_NOTES, letterText: RADIO_LETTER, label: `QA 9 Dec radiography-transfer ${RUN_KEY}`,
    });
  } catch (error) {
    report.data.radiographyGrade.refusal = { code: error?.code ?? null, status: error?.status ?? null, detail: error?.detail ?? message(error) };
    check('G2', `refused: ${error?.code ?? 'error'} (HTTP ${error?.status ?? '?'}): ${error?.detail ?? message(error)}`, 'BLOCKED');
  }
}

// ───────────────────────── repeatability (paid; final acceptance audit 8 Dec 2026) ─────────────────────────
// The same invented Veterinary letter graded QA_REPEATS times (default 3), and the same letter with ONE non-key detail removed
// (the 3 kg weight gain over the past year) graded as often, to show (a) how far repeated grades of one letter move and
// (b) that a non-key omission does not move Content more than run-to-run noise. Needs the Veterinary pack (packs-release).
// Refuses when the summed estimate passes QA_MAX_USD (default 3); stops starting runs once actual spend passes it.
const VET_LETTER_OMITTED = VET_LETTER.replace('She has gained 3 kg over the past year and now weighs 34 kg.', 'She now weighs 34 kg.');

async function repeatability() {
  const n = Math.min(Math.max(Number(process.env.QA_REPEATS || 3), 1), 5);
  const budget = Number(process.env.QA_MAX_USD || 3);
  const estimates = await admin.get(`${AICC}/writing/assess/estimates`);
  const each = Number(estimates?.full?.usd ?? 0);
  const profession = (estimates?.professions ?? []).find((p) => /veterinary/i.test(String(p))) ?? 'Veterinary';
  check('RP0', `${n} x original + ${n} x omission; estimate ${usd(each)} each, ${usd(each * 2 * n)} in all; budget ${usd(budget)}; omission changes the letter: ${VET_LETTER_OMITTED !== VET_LETTER}`,
    VET_LETTER_OMITTED !== VET_LETTER && each * 2 * n <= budget ? 'INFO' : 'BLOCKED');
  if (VET_LETTER_OMITTED === VET_LETTER || each * 2 * n > budget) return;
  const runs = [];
  let spent = 0;
  for (let i = 0; i < n; i += 1) {
    if (spent > budget) { check('RP0', `stopped after ${runs.length} runs: actual spend ${usd(spent)} passed the budget`, 'INFO'); break; }
    // One original and one omission at the same time, so both meet the same provider state.
    const pair = await Promise.allSettled([['original', VET_LETTER], ['omission', VET_LETTER_OMITTED]].map(([variant, letterText], k) =>
      assess(`RP${i + 1}${k ? 'b' : 'a'}`, { profession, letterType: 'LT-RR', taskText: VET_TASK, caseNotes: VET_NOTES, letterText, label: `QA 9 Dec repeatability ${variant} ${i + 1} ${RUN_KEY}` })
        .then((run) => ({ variant, run }))));
    for (const p of pair) {
      if (p.status !== 'fulfilled') { check('RP', `run refused: ${p.reason?.code ?? message(p.reason)}`, 'FAIL'); continue; }
      const r = p.value.run.view?.result;
      spent += Number(p.value.run.view?.cost?.actualUsd ?? each);
      runs.push({ variant: p.value.variant, id: p.value.run.id, score: r?.estimatedScaledScore ?? null, raw: r?.rawTotal ?? null,
        criteria: (r?.criteria ?? []).map((c) => `${c.code}:${c.score}`), cost: p.value.run.view?.cost?.actualUsd ?? null });
    }
  }
  report.data.repeatability = { runs, spentUsd: spent };
  say('  repeatability summary (variant: scaled, raw, criteria):');
  for (const r of runs) say(`    ${r.variant} ${r.id}: ${r.score}/500 raw ${r.raw} [${r.criteria.join(' ')}] cost ${usd(r.cost)}`);
  const spread = (v) => { const s = runs.filter((r) => r.variant === v && r.score != null).map((r) => r.score); return s.length ? Math.max(...s) - Math.min(...s) : null; };
  const content = (v) => runs.filter((r) => r.variant === v).map((r) => Number((r.criteria.find((c) => /^(c|content)$/i.test(c.split(':')[0])) ?? ':NaN').split(':')[1]));
  check('RP9', `scaled spread: original ${spread('original')}, omission ${spread('omission')}; Content original [${content('original').join(',')}] omission [${content('omission').join(',')}]; spent ${usd(spent)}`, 'INFO');
}

// Repeatability sizing (owner in chat, 12 Dec 2026: "Run the repeatability sizing check"). Three different letters (Veterinary and Radiography, written for the harness, and the
// stored W1 Medicine letter from QA_W1_INPUT) are each graded QA_REPEATS times (default 3) through the letter test with the production switches as they stand (the repeat grade is on),
// one round at a time so the letters meet the same provider state. It reports the scores of each letter, their spread, how many scores fall in each OET band, and how many grading calls ran
// (a repeat grade shows as an extra call). Stops starting rounds when actual spend plus one round passes QA_MAX_USD. Writes no submission, grade, credit or learner row.
async function sizing() {
  let input = null;
  try { input = JSON.parse(process.env.QA_W1_INPUT || 'null'); } catch { input = null; }
  const n = Math.min(Math.max(Number(process.env.QA_REPEATS || 3), 1), 5);
  const budget = Number(process.env.QA_MAX_USD || 9);
  const estimates = await admin.get(AICC + '/writing/assess/estimates');
  const each = Number(estimates?.full?.usd ?? 0);
  const profs = estimates?.professions ?? [];
  const find = (re, fallback) => profs.find((p) => re.test(String(p))) ?? fallback;
  const letters = [
    { name: 'veterinary', profession: find(/veterinary/i, 'Veterinary'), letterType: 'LT-RR', taskText: VET_TASK, caseNotes: VET_NOTES, letterText: VET_LETTER },
    { name: 'radiography', profession: find(/radiograph/i, 'Radiography'), letterType: 'LT-RR', taskText: RADIO_TASK, caseNotes: RADIO_NOTES, letterText: RADIO_LETTER },
  ];
  if (input && input.taskText && input.caseNotes && input.withBlank) letters.push({ name: 'medicine-w1', profession: 'medicine', letterType: 'LT-RR', taskText: input.taskText, caseNotes: input.caseNotes, letterText: input.withBlank });
  const round = each * letters.length;
  check('SZ0', letters.length + ' letters x ' + n + ' grades; estimate ' + usd(each) + ' each, ' + usd(round * n) + ' in all before any repeat grade; budget ' + usd(budget), each > 0 && round <= budget ? 'INFO' : 'BLOCKED');
  if (!(each > 0 && round <= budget)) return;
  const runs = [];
  let spent = 0;
  for (let i = 0; i < n; i += 1) {
    if (spent + round > budget) { check('SZ0', 'stopped after ' + i + ' round(s): spend ' + usd(spent) + ' plus one more round would pass the budget ' + usd(budget), 'INFO'); break; }
    const out = await Promise.allSettled(letters.map((l) => assess('SZ' + (i + 1) + l.name.slice(0, 3), { profession: l.profession, letterType: l.letterType, taskText: l.taskText, caseNotes: l.caseNotes, letterText: l.letterText, label: 'QA sizing ' + l.name + ' ' + (i + 1) + ' ' + RUN_KEY }).then((run) => ({ l, run }))));
    for (const p of out) {
      if (p.status !== 'fulfilled') { check('SZ', 'run refused: ' + (p.reason?.code ?? message(p.reason)), 'FAIL'); continue; }
      const { l, run } = p.value;
      const r = run.view?.result;
      const usage = run.usage ?? [];
      const cost = usage.reduce((sum, u) => sum + Number(u.costEstimateUsd ?? 0), 0);
      spent += cost;
      runs.push({ letter: l.name, round: i + 1, id: run.id, status: run.view?.status, final: r?.estimatedScaledScore ?? null, first: r?.primary?.estimatedScaledScore ?? null, raw: r?.rawTotal ?? null,
        criteria: (r?.criteria ?? []).map((c) => c.code + ':' + c.score), gradingCalls: usage.filter((u) => /grad/i.test(String(u.featureCode)) && !/review/i.test(String(u.featureCode))).length, cost });
    }
  }
  report.data.sizing = { runs, spentUsd: spent };
  const band = (x) => (x >= 450 ? 'A' : x >= 350 ? 'B' : x >= 300 ? 'C+' : x >= 200 ? 'C' : x >= 100 ? 'D' : 'E');
  say('  sizing summary (letter round: first grade, final, raw, grading calls, criteria):');
  for (const r of runs) say('    ' + r.letter + ' ' + r.round + ': first ' + r.first + ', final ' + r.final + ', raw ' + r.raw + ', ' + r.gradingCalls + ' grading call(s), [' + r.criteria.join(' ') + '] ' + usd(r.cost));
  let moved = 0;
  for (const l of letters) {
    const mine = runs.filter((r) => r.letter === l.name && r.final != null);
    const finals = mine.map((r) => r.final);
    const firsts = mine.filter((r) => r.first != null).map((r) => r.first);
    const spread = (a) => (a.length ? Math.max(...a) - Math.min(...a) : null);
    const bands = [...new Set(finals.map(band))];
    if (bands.length > 1) moved += 1;
    check('SZ-' + l.name, l.name + ': ' + finals.length + ' graded; final scores [' + finals.join(',') + '] spread ' + spread(finals) + '; first grades [' + firsts.join(',') + '] spread ' + spread(firsts) + '; bands seen ' + bands.join('/') + '; repeat grades used in ' + mine.filter((r) => r.gradingCalls >= 2).length + ' of ' + mine.length, 'INFO');
  }
  check('SZ9', moved + ' of ' + letters.length + ' letter(s) landed in more than one OET band across ' + n + ' grades; spent ' + usd(spent) + ' (budget ' + usd(budget) + ')', 'INFO');
}

// ───────────────────────── export-check (free; item 2: the candidate case-notes sheet) ─────────────────────────
/** A GET on the admin client's own session returning the raw bytes of an export, or the refusal's status and code. */
async function adminBytes(path, timeoutMs = 180_000) {
  for (let attempt = 0; ; attempt += 1) {
    if (!adminBearer) await admin.get(`${AICC}/review-readiness`);
    const res = await fetch(`${API_URL}${path}`, {
      headers: { 'X-OET-Client-Platform': 'web', Authorization: adminBearer }, signal: AbortSignal.timeout(timeoutMs),
    });
    if (res.status === 401 && attempt === 0) { await admin.get(`${AICC}/review-readiness`); continue; }
    if (!res.ok) {
      const json = await res.json().catch(() => null);
      return { ok: false, status: res.status, code: json?.code ?? json?.errorCode ?? 'request_failed' };
    }
    return { ok: true, status: res.status, bytes: Buffer.from(await res.arrayBuffer()) };
  }
}

const flat = (s) => String(s ?? '').replace(/\s+/g, ' ').trim().toLowerCase();
const occurrences = (hay, needle) => {
  if (!needle) return 0;
  let n = 0;
  for (let i = hay.indexOf(needle); i >= 0; i = hay.indexOf(needle, i + needle.length)) n += 1;
  return n;
};

/** The PDF's text per page (pdftotext, reading order), flattened and lower-cased; never printed. */
function pdfPages(file) {
  const raw = execFileSync('pdftotext', ['-enc', 'UTF-8', file, '-'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] });
  const pages = raw.split('\f');
  if (pages.length && !pages.at(-1).trim()) pages.pop();
  return pages.map(flat);
}

/** How full the last page's body is, in percent of the height between the body's top (the "Writing practice task" heading's line on
 * page 1; every page shares the header) and the footer, read from pdftotext's word boxes. The 60 pt diagonal DRAFT mark is left out. */
function lastPageFill(file) {
  const html = execFileSync('pdftotext', ['-bbox', file, '-'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] });
  const pages = html.split('<page ').slice(1).map((p) => ({
    words: [...p.matchAll(/<word xMin="([\d.]+)" yMin="([\d.]+)" xMax="([\d.]+)" yMax="([\d.]+)">([^<]*)<\/word>/g)]
      .map((m) => ({ yMin: Number(m[2]), yMax: Number(m[4]), text: m[5] })),
  }));
  if (pages.length === 0) return null;
  const seq = (words, a, b, c) => words.findIndex((w, i) => w.text === a && words[i + 1]?.text === b && (words[i + 2]?.text ?? '').startsWith(c));
  const first = pages[0].words;
  const last = pages.at(-1).words;
  const head = seq(first, 'Writing', 'practice', 'task');
  const foot = seq(last, 'Original', 'practice', 'material');
  if (head < 0 || foot < 0) return null;
  const top = first[head].yMin;
  const footerTop = last[foot].yMin - 5; // the footer's rule and padding sit just above its text
  const body = last.filter((w) => w.yMax - w.yMin <= 20 && w.yMin >= top - 1 && w.yMax < footerTop);
  if (body.length === 0) return 0;
  return Math.round(Math.min(1, Math.max(0, (Math.max(...body.map((w) => w.yMax)) - top) / (footerTop - top))) * 100);
}

// The task box (AiccWrTaskSheet): its heading and each standard line printed once, on the box's page. Short needles, so a stored
// instruction that words a line its own way still counts; a line printed by both the instruction and the sheet counts twice.
const TASK_LINES = [
  ['heading', 'writing task'],
  ['answer heading', 'in your answer'],
  ['complete sentences', 'into complete sentences'],
  ['note form', 'note form'],
  ['irrelevant', 'irrelevant information'],
  ['letter format', 'letter format'],
  ['length', 'the body of the letter should be'],
];
// The sheet's opening line ("Read the case notes below, then complete the writing task that follows.") is not the task box.
const INTRO = 'complete the writing task that follows';

async function exportCheckVersion(label, versionId, expectFit = true) {
  const stored = await admin.get(`${AICC}/versions/${versionId}`);
  const content = JSON.parse(stored.contentJson ?? '{}');
  const status = stored.version?.status ?? stored.status ?? '?';
  const out = { label, versionId, status };
  report.data.exportCheck.versions.push(out);
  // A clean candidate file exists only for an approved version: the export of a draft without reviewCopy must be refused.
  const clean = await adminBytes(`${AICC}/writing/versions/${versionId}/pdf?kind=case-notes`);
  out.cleanExport = clean.ok ? { ok: true, bytes: clean.bytes.length } : { ok: false, status: clean.status, code: clean.code };
  check('E1', `${label} ${versionId} (${status}): clean case-notes export ${clean.ok ? `RETURNED a file (${clean.bytes.length} bytes)` : `refused, HTTP ${clean.status} ${clean.code}`}`,
    clean.ok ? 'FAIL' : 'PASS');

  const copy = await adminBytes(`${AICC}/writing/versions/${versionId}/pdf?kind=case-notes&reviewCopy=true`);
  if (!copy.ok) { check('E2', `${label}: review copy refused, HTTP ${copy.status} ${copy.code}`, 'FAIL'); return; }
  const dir = mkdtempSync(join(tmpdir(), 'aicc-export-'));
  const file = join(dir, `${versionId}.pdf`);
  writeFileSync(file, copy.bytes);
  const pages = pdfPages(file).map((p) => p.replaceAll(INTRO, ' '));
  const all = pages.join(' ');
  const fill = lastPageFill(file);
  out.reviewCopy = { bytes: copy.bytes.length, pages: pages.length, lastPageFillPercent: fill };

  // Draft marks: the banner on every page, the diagonal mark and the footer line.
  const bannerPages = pages.filter((p) => p.includes('draft for review. not approved.')).length;
  const footerPages = pages.filter((p) => p.includes('draft for review, not approved.')).length;
  out.reviewCopy.draftMarks = { bannerPages, footerPages, diagonal: occurrences(all, 'draft - not approved') };

  // The task box: every standard line once, all on one page; the instruction's opening words once, on that page.
  const lines = TASK_LINES.map(([name, text]) => ({ name, count: occurrences(all, text), pages: pages.flatMap((p, i) => (p.includes(text) ? [i + 1] : [])) }));
  const instruction = flat(content?.task?.instruction).split(' ').slice(0, 8).join(' ');
  if (instruction) lines.push({ name: 'instruction opening', count: occurrences(all, instruction), pages: pages.flatMap((p, i) => (p.includes(instruction) ? [i + 1] : [])) });
  out.reviewCopy.taskBox = lines;
  const taskPages = new Set(lines.flatMap((l) => l.pages));
  const onceEach = lines.every((l) => l.count === 1);

  say(`  ${label} review copy: ${copy.bytes.length} bytes, ${pages.length} A4 page(s), last page about ${fill ?? '?'}% full; draft banner on ${bannerPages}/${pages.length} page(s), draft footer on ${footerPages}/${pages.length}, diagonal mark ${out.reviewCopy.draftMarks.diagonal}`);
  for (const l of lines) say(`    ${l.name}: ${l.count} time(s), page(s) ${l.pages.join(',') || '-'}`);
  check('E2', `${label} review copy: ${pages.length} page(s)${expectFit ? ' (at most 2 needed)' : ' (flagged by the layout gate, so not expected to fit)'}`,
    expectFit ? (pages.length <= 2 ? 'PASS' : 'FAIL') : 'INFO');
  check('E3', `${label} task and instructions: ${onceEach ? 'each standard line once' : 'a line missing or repeated'}, ${taskPages.size === 1 ? `together on page ${[...taskPages][0]}` : `spread over pages ${[...taskPages].join(',')}`}`,
    onceEach && taskPages.size === 1 ? 'PASS' : 'FAIL');
  check('E4', `${label} review copy marked as a draft on every page`, bannerPages === pages.length && footerPages === pages.length ? 'PASS' : 'FAIL');
}

async function exportCheck() {
  report.data.exportCheck = { versions: [], plans: [] };
  // Server's own measure of the CLEAN candidate copy (the layout publish gate) on every Command Centre Writing version.
  const list = await admin.get(`${AICC}/assets?skill=writing&assetType=writing_task&take=200`);
  const assets = list?.items ?? [];
  let measured = 0;
  const flagged = [];
  for (const a of assets) {
    const detail = await adminTry(`${AICC}/assets/${a.id}`);
    for (const v of detail?.versions ?? []) {
      const plan = await adminTry(`${AICC}/writing/versions/${v.id}/publish-plan`);
      if (plan?.error) { report.data.exportCheck.plans.push({ id: v.id, error: plan.error }); continue; }
      measured += 1;
      const layout = (plan.publishBlockers ?? []).filter((b) => /case-notes sheet/i.test(b));
      report.data.exportCheck.plans.push({ id: v.id, status: v.status, layout });
      if (layout.length) flagged.push({ id: v.id, status: v.status, problem: layout[0] });
    }
  }
  check('E0', `layout gate on the clean candidate copy: ${measured} Command Centre Writing version(s) measured, ${flagged.length} flagged as not publication-ready`, 'INFO');
  for (const f of flagged) say(`    flagged ${f.id} (${f.status}): ${f.problem}`);
  const inhaler = await admin.get(`${AICC}/assets/${INHALER_ASSET}`);
  const inhalerNewest = [...(inhaler.versions ?? [])].sort((x, y) => y.versionNumber - x.versionNumber)[0];
  await exportCheckVersion('ankle-swelling v2', ANKLE_V2);
  if (inhalerNewest) await exportCheckVersion(`inhaler v${inhalerNewest.versionNumber}`, inhalerNewest.id);
  const one = flagged[0];
  if (one) await exportCheckVersion('a flagged version', one.id, false);
}

// ───────────────────────── run ─────────────────────────
// ── bulk: bulk upload and batch review, end to end (owner feature request 8 Dec 2026; owner approved up to USD 5 and Gemini in chat) ──
const BULK = `${AICC}/bulk`;
const BULK_BUDGET_USD = 5;
const BULK_STATES_WITH_ASSET = new Set(['validated', 'requires_corrections', 'queued', 'reviewing', 'passed', 'ready_for_testing', 'imported']);
const bulkStages = (batch) => Object.entries(batch.stages ?? {}).map(([k, v]) => `${k} ${v}`).join(', ');

async function authoriseGemini() {
  const all = await admin.get('/v1/admin/tunables');
  const row = (all.items ?? []).find((t) => t.key === 'aicc.billing.authorised_providers');
  let raw = row?.effectiveValue ?? '';
  try { if (String(raw).startsWith('"') || String(raw).startsWith('[')) raw = JSON.parse(raw); } catch { /* plain csv */ }
  const list = (Array.isArray(raw) ? raw : String(raw).split(',')).map((s) => String(s).trim()).filter(Boolean);
  say(`  authorised without verified credit (before): ${list.join(', ') || 'none'}`);
  if (list.includes('gemini-text')) { check('B0', 'gemini-text already authorised for Command Centre calls', 'INFO'); return; }
  const next = [...list, 'gemini-text'].join(',');
  await admin.put(`/v1/admin/tunables/${encodeURIComponent('aicc.billing.authorised_providers')}`, { value: next });
  report.cleanup.push({ kind: 'tunable', key: 'aicc.billing.authorised_providers', before: list.join(','), after: next, note: 'owner approved Gemini in chat, 8 Dec 2026; left on' });
  check('B0', `gemini-text added to "Providers authorised without verified API credit" (audited tunable; owner approval in chat 8 Dec 2026): ${next}`, 'INFO');
}

async function bulkSources(skill, assetType, n) {
  const good = ['code_validated', 'pass', 'pass_with_minor_findings', 'approved', 'staged', 'published'];
  const list = (await admin.get(`${AICC}/assets?skill=${skill}&assetType=${assetType}&take=100`)).items ?? [];
  const picked = [];
  for (const a of list.filter((x) => good.includes(x.currentStatus) && !/bulk test/i.test(x.title ?? ''))) {
    if (picked.length >= n) break;
    const v = await admin.get(`${AICC}/versions/${a.currentVersionId}`);
    if (v?.contentJson) picked.push({ assetId: a.id, versionId: a.currentVersionId, status: a.currentStatus, profession: a.profession, content: JSON.parse(v.contentJson) });
  }
  return picked;
}

async function bulkUpload(path, files, fields = {}) {
  const form = new FormData();
  for (const [k, v] of Object.entries(fields)) form.append(k, v);
  for (const f of files) form.append('files', new Blob([f.text], { type: f.type ?? 'application/json' }), f.name);
  return adminForm(path, form);
}

function printBatch(batch, label) {
  say(`  ${label}: ${batch.total} item(s); ${bulkStages(batch)}; done ${batch.done}/${batch.total}; estimate ${usd(batch.estimateUsd)}, spent ${usd(batch.spentUsd)}`);
  for (const i of batch.items) {
    say(`    ${i.id} ${i.fileName}#${i.index} [${i.profession ?? '-'} / ${i.category ?? '-'}] ${i.stage}${i.retryable ? ' (retryable)' : ''}`
      + ` asset ${i.assetId ?? '-'} v${i.versionNumber ?? '-'} ${i.versionStatus ?? ''} est ${usd(i.estimateUsd)} spent ${usd(i.spentUsd)} open ${i.openFindings}`);
  }
}

async function bulk() {
  const started = Date.now();
  const tag = `BULK TEST ${RUN_KEY.slice(-6)}`;
  const limits = await admin.get(`${BULK}/limits`);
  report.data.bulk = { limits, batches: {} };
  say(`  limits: ${limits.maxItems} items per batch, ${limits.maxFileMb} MB per file, ${limits.parallelReviews} review(s) at a time`);
  await authoriseGemini();

  // Test items are copies of existing factory items (no new content is invented); each is marked so it is a new item, never a duplicate of its source.
  const sp = await bulkSources('speaking', 'speaking_scenario', 2);
  const wr = await bulkSources('writing', 'writing_task', 2);
  if (sp.length < 2 || wr.length < 2) { check('B1', `not enough source items (speaking ${sp.length}, writing ${wr.length})`, 'BLOCKED'); return; }
  const spItems = sp.map((s, n) => ({ ...s.content, title: `${tag} ${n + 1} - ${s.content.title ?? 'card'}` }));
  const wrItems = wr.map((s, n) => ({ ...s.content, _bulkTest: `${tag}-${n + 1}` }));
  const spFiles = [
    { name: 'sp-a.json', text: JSON.stringify(spItems[0], null, 2) },
    { name: 'sp-b.json', text: JSON.stringify([spItems[1], spItems[0]]) }, // an array; its second entry repeats sp-a: a duplicate
    { name: 'sp-bad.json', text: '{"profession": "medicine", "cardType": ' }, // intentionally broken JSON
  ];
  const wrFiles = [
    { name: 'wr-a.json', text: JSON.stringify({ title: `${tag} W1`, content: wrItems[0] }) }, // the wrapper form
    { name: 'wr-b.json', text: JSON.stringify(wrItems[1]) },
    { name: 'wr-bad.json', text: JSON.stringify({ ...wrItems[1], profession: 'astronaut', _bulkTest: `${tag}-bad` }) }, // intentionally invalid profession
  ];
  say(`  sources: speaking ${sp.map((s) => `${s.assetId}(${s.status})`).join(', ')}; writing ${wr.map((s) => `${s.assetId}(${s.status})`).join(', ')}`);

  const t0 = Date.now();
  let spBatch = await bulkUpload(`${BULK}/`, spFiles, { skill: 'speaking', title: `${tag} speaking` });
  let wrBatch = await bulkUpload(`${BULK}/`, wrFiles, { skill: 'writing', title: `${tag} writing` });
  say(`  both uploads took ${((Date.now() - t0) / 1000).toFixed(1)} s`);
  report.data.bulk.batches = { speaking: spBatch.id, writing: wrBatch.id };
  printBatch(spBatch, 'speaking batch after upload');
  printBatch(wrBatch, 'writing batch after upload');

  const stageOf = (batch, file, index = 1) => batch.items.find((i) => i.fileName === file && i.index === index)?.stage;
  check('B1', 'bulk upload: one file per item, an array file, the wrapper form and profession / category kept per item',
    spBatch.total === 4 && wrBatch.total === 3 && spBatch.items.concat(wrBatch.items).filter((i) => i.assetId).every((i) => i.profession && i.category),
    `speaking ${spBatch.total}, writing ${wrBatch.total}`);
  check('B2', 'error isolation: the broken JSON and the unknown profession failed alone; every other item was created and checked',
    stageOf(spBatch, 'sp-bad.json') === 'failed' && stageOf(wrBatch, 'wr-bad.json') === 'failed'
      && ['sp-a.json', 'sp-b.json'].every((f) => BULK_STATES_WITH_ASSET.has(stageOf(spBatch, f)))
      && ['wr-a.json', 'wr-b.json'].every((f) => BULK_STATES_WITH_ASSET.has(stageOf(wrBatch, f))),
    `sp-bad ${stageOf(spBatch, 'sp-bad.json')}, wr-bad ${stageOf(wrBatch, 'wr-bad.json')}`);
  check('B3', 'duplicate prevention at upload: the repeated card was not created twice', stageOf(spBatch, 'sp-b.json', 2) === 'duplicate', stageOf(spBatch, 'sp-b.json', 2));

  // Review: estimate, budget, one confirmation per batch, queue.
  const profiles = { [spBatch.id]: 'light', [wrBatch.id]: 'standard' };
  const est = {};
  for (const b of [spBatch, wrBatch]) {
    est[b.id] = await admin.post(`${BULK}/${b.id}/review`, { profile: profiles[b.id], estimateOnly: true });
    say(`  estimate ${b.skill} (${profiles[b.id]}): ${est[b.id].results.filter((r) => r.ok).length} ready, total ${usd(est[b.id].totalEstimateUsd)}`);
    for (const r of est[b.id].results.filter((x) => !x.ok)) say(`    not reviewable: ${r.itemId} - ${clip(r.message, 120)}`);
  }
  // Recorded costs have run at about twice the estimate (7 Dec 2026), so the budget check doubles it.
  const projected = 2 * Object.values(est).reduce((s, e) => s + Number(e.totalEstimateUsd ?? 0), 0);
  if (projected > BULK_BUDGET_USD) { check('B4', `projected cost ${usd(projected)} is above the owner's USD ${BULK_BUDGET_USD}; nothing was queued`, 'BLOCKED'); return; }
  for (const b of [spBatch, wrBatch]) {
    const r = await admin.post(`${BULK}/${b.id}/review`, { profile: profiles[b.id], confirmSpend: true });
    say(`  queued ${b.skill}: ${r.succeeded}, skipped ${r.skipped}`);
    for (const x of r.results.filter((y) => !y.ok)) say(`    skipped ${x.itemId}: ${clip(x.message, 140)}`);
    check('B4', `review all (${b.skill}): every ready item queued after one batch confirmation`, r.succeeded === est[b.id].results.filter((x) => x.ok).length && r.succeeded > 0, `${r.succeeded} queued`);
    const again = await admin.post(`${BULK}/${b.id}/review`, { profile: profiles[b.id], confirmSpend: true });
    check('B5', `duplicate processing (${b.skill}): asking again queues nothing and pays nothing`, again.succeeded === 0, again.results.map((x) => clip(x.message, 60)).join(' | '));
  }

  // Retry of a failed import: a corrected file with the SAME name replaces the failed item.
  const fixed = await bulkUpload(`${BULK}/${wrBatch.id}/files`, [{ name: 'wr-bad.json', text: JSON.stringify({ ...wrItems[1], _bulkTest: `${tag}-fixed` }) }]);
  check('B6', 'retry of a failed import: the corrected file replaced the failed item and was created and checked',
    BULK_STATES_WITH_ASSET.has(stageOf(fixed, 'wr-bad.json')) && fixed.items.filter((i) => i.fileName === 'wr-bad.json').length === 1, stageOf(fixed, 'wr-bad.json'));
  const retryNot = await admin.post(`${BULK}/${wrBatch.id}/retry`, { itemIds: [fixed.items.find((i) => i.fileName === 'wr-a.json').id], profile: 'standard', confirmSpend: true });
  check('B7', 'retry refuses an item whose review did not fail for a technical reason', retryNot.succeeded === 0 && retryNot.results.every((r) => !r.ok), clip(retryNot.results[0]?.message, 120));

  // Approval and publication stay gated: unready items are refused one by one, the others are not affected.
  const unready = fixed.items.filter((i) => ['failed', 'validated', 'queued', 'reviewing'].includes(i.stage)).map((i) => i.id);
  const ap = await admin.post(`${BULK}/${wrBatch.id}/approve`, { itemIds: unready });
  const pb = await admin.post(`${BULK}/${wrBatch.id}/publish`, { itemIds: unready });
  check('B8', 'approve / publish selected refuse items that have not passed review, item by item', ap.succeeded === 0 && pb.succeeded === 0 && ap.results.length === unready.length,
    `${unready.length} unready item(s) refused`);

  // Progress tracking: follow the batches until every queued review settled (the page does the same every 10 s).
  const seen = new Set();
  let maxReviewing = 0;
  const deadline = Date.now() + 40 * 60_000;
  for (;;) {
    spBatch = await admin.get(`${BULK}/${spBatch.id}`);
    wrBatch = await admin.get(`${BULK}/${wrBatch.id}`);
    const line = `speaking: ${bulkStages(spBatch)} | writing: ${bulkStages(wrBatch)}`;
    maxReviewing = Math.max(maxReviewing, (spBatch.stages.reviewing ?? 0) + (wrBatch.stages.reviewing ?? 0));
    if (!seen.has(line)) { seen.add(line); say(`  ${iso(Date.now())} ${line}`); }
    const busy = [...spBatch.items, ...wrBatch.items].some((i) => ['queued', 'reviewing', 'importing'].includes(i.stage));
    if (!busy || Date.now() > deadline) break;
    await sleep(20_000);
  }
  printBatch(spBatch, 'speaking batch, final');
  printBatch(wrBatch, 'writing batch, final');
  check('B9', 'progress tracking: the stored batch moved from queued through reviewing to a settled state', seen.size >= 2, `${seen.size} distinct states seen`);
  check('B10', `controlled concurrency: at most ${limits.parallelReviews} review(s) ran at once`, maxReviewing <= limits.parallelReviews, `max reviewing at once: ${maxReviewing}`);
  const settled = [...spBatch.items, ...wrBatch.items].every((i) => !['queued', 'reviewing'].includes(i.stage));
  check('B11', 'every queued review settled within 40 minutes', settled, settled ? 'all settled' : 'some still running');
  for (const i of [...spBatch.items, ...wrBatch.items].filter((x) => x.versionId && ['passed', 'requires_corrections', 'ready_for_testing', 'failed'].includes(x.stage))) {
    const detail = await adminTry(`${AICC}/versions/${i.versionId}/reviews`);
    const runs = (detail.runs ?? []).filter((r) => r.profile !== 'validators');
    const f = detail.findings ?? [];
    const sev = ['critical', 'high', 'medium', 'low'].map((s) => `${s} ${f.filter((x) => x.severity === s && x.status === 'open').length}`).join(', ');
    say(`    report ${i.id}: ${runs.map((r) => `${r.profile} ${r.status} ${r.result ?? ''}${r.degraded ? ' degraded' : ''}`).join('; ')}; open findings ${sev}`);
  }
  if ([...spBatch.items, ...wrBatch.items].some((i) => i.stage === 'failed' && i.retryable)) {
    const retry = await withSpend('B12', (confirm) => admin.post(`${BULK}/${wrBatch.id}/retry`, { profile: 'standard', confirmSpend: confirm }));
    check('B12', 'a review that failed for a technical reason was retried (fresh copy, checked, queued)', retry.succeeded > 0, `${retry.succeeded} re-queued`);
  } else {
    check('B12', 'no review failed for a technical reason in this run, so the technical retry path was not exercised live (the self-check covers its rule)', 'INFO');
  }
  const ledger = await ledgerCalls(iso(started - 60_000), iso(Date.now() + 60_000), () => true);
  const ids = new Set([...spBatch.items, ...wrBatch.items].map((i) => i.versionId).filter(Boolean));
  const mine = ledger.filter((r) => ids.has(r.assetVersionId));
  const batchSpent = Number(spBatch.spentUsd) + Number(wrBatch.spentUsd);
  check('B13', `cost: estimate ${usd(Number(spBatch.estimateUsd) + Number(wrBatch.estimateUsd))}, recorded ${usd(batchSpent)} (owner limit USD ${BULK_BUDGET_USD})`, batchSpent <= BULK_BUDGET_USD,
    `ledger rows in the window: ${mine.length}`);
  report.data.bulk.final = { speaking: spBatch, writing: wrBatch };

  // Clean up: the test copies are archived (never approved or published); the batches stay visible as a record.
  for (const i of [...spBatch.items, ...wrBatch.items].filter((x) => x.versionId && !['queued', 'reviewing'].includes(x.stage))) {
    try {
      await admin.post(`${AICC}/versions/${i.versionId}/transition`, { to: 'archived', reason: `${tag}: test copy archived after the bulk end-to-end check` });
      report.cleanup.push({ kind: 'archived', assetId: i.assetId, versionId: i.versionId });
    } catch (error) {
      report.cleanup.push({ kind: 'archive_failed', versionId: i.versionId, error: message(error) });
    }
  }
  say(`  archived ${report.cleanup.filter((c) => c.kind === 'archived').length} test cop(ies); batches kept: ${spBatch.id}, ${wrBatch.id}`);
}

// ── bulk-convert: step two, a Word / PDF / text file becomes a factory item (owner's choice "Both", 8 Dec 2026; inside the same USD 5 approval) ──
const CONVERT_BUDGET_USD = 2;

function writingDocText(c) {
  const lines = ['WRITING TASK', c.task?.instruction ?? '', '', 'CASE NOTES', ...(c.caseNotes ?? []).map((n) => n.text)];
  const m = c.modelAnswer;
  if (m?.sentences?.length) {
    lines.push('', 'MODEL ANSWER', ...(m.recipientBlock ?? []), m.date ?? '', m.salutation ?? '', m.reLine ?? '');
    let para = null;
    let buf = [];
    for (const x of m.sentences) {
      if (x.paragraph !== para && buf.length) { lines.push(buf.join(' ')); buf = []; }
      para = x.paragraph;
      buf.push(x.text);
    }
    if (buf.length) lines.push(buf.join(' '));
    lines.push(m.closing ?? '', m.signOff ?? '');
  }
  return lines.join('\n');
}

function speakingDocText(c) {
  const cc = c.candidateCard ?? {};
  const ic = c.interlocutorCard ?? {};
  return ['CANDIDATE CARD', `Setting: ${cc.setting ?? c.setting ?? ''}`, `Candidate: ${cc.candidateRole ?? ''}`, `Patient: ${cc.patient ?? ''}`, '', cc.background ?? '', '', 'TASKS',
    ...(cc.tasks ?? []).map((t) => `- ${t.text}`), '', 'ROLE-PLAYER CARD', ic.background ?? '', '', ...(ic.prompts ?? []).map((x) => `- ${x.text}`)].join('\n');
}

async function bulkConvert() {
  const started = Date.now();
  const tag = `BULK CONVERT ${RUN_KEY.slice(-6)}`;
  await authoriseGemini();
  const sp = await bulkSources('speaking', 'speaking_scenario', 1);
  const wr = (await bulkSources('writing', 'writing_task', 8)).filter((x) => x.content?.modelAnswer?.sentences?.length && x.content?.caseNotes?.length).slice(0, 1);
  if (!sp.length || !wr.length) { check('C1', `not enough source items (speaking ${sp.length}, writing ${wr.length})`, 'BLOCKED'); return; }
  say(`  sources: speaking ${sp[0].assetId}, writing ${wr[0].assetId} (their text is written out as plain-text documents; no new content)`);
  const spDoc = { name: 'card.txt', type: 'text/plain', text: speakingDocText(sp[0].content) };
  const wrDoc = { name: 'task.txt', type: 'text/plain', text: writingDocText(wr[0].content) };
  const bad = { name: 'empty.txt', type: 'text/plain', text: 'nothing here' }; // intentionally invalid: no readable task
  let spB = await bulkUpload(`${BULK}/`, [spDoc], { skill: 'speaking', title: `${tag} speaking`, profession: sp[0].profession ?? '' });
  let wrB = await bulkUpload(`${BULK}/`, [wrDoc, bad], { skill: 'writing', title: `${tag} writing`, profession: wr[0].profession ?? '' });
  printBatch(spB, 'speaking batch after upload');
  printBatch(wrB, 'writing batch after upload');
  const st = (b, f) => b.items.find((i) => i.fileName === f)?.stage;
  check('C1', 'documents are read at upload and wait for conversion; an unreadable file fails alone',
    st(spB, 'card.txt') === 'to_convert' && st(wrB, 'task.txt') === 'to_convert' && st(wrB, 'empty.txt') === 'failed',
    `card ${st(spB, 'card.txt')}, task ${st(wrB, 'task.txt')}, empty ${st(wrB, 'empty.txt')}`);
  if (st(spB, 'card.txt') !== 'to_convert' && st(wrB, 'task.txt') !== 'to_convert') return;

  let projected = 0;
  for (const b of [spB, wrB]) projected += Number((await admin.post(`${BULK}/${b.id}/convert`, { estimateOnly: true })).totalEstimateUsd ?? 0);
  if (2 * projected > CONVERT_BUDGET_USD) { check('C2', `projected ${usd(2 * projected)} is above USD ${CONVERT_BUDGET_USD}; nothing converted`, 'BLOCKED'); return; }
  for (const b of [spB, wrB]) {
    try {
      const r = await admin.post(`${BULK}/${b.id}/convert`, { confirmSpend: true });
      check('C2', `convert (${b.skill}): started after one confirmation`, r.succeeded === 1, `${r.succeeded} started, ${r.skipped} skipped`);
      const again = await admin.post(`${BULK}/${b.id}/convert`, { confirmSpend: true });
      check('C3', `convert (${b.skill}): asking again starts nothing and pays nothing`, again.succeeded === 0, clip(again.message ?? '', 100));
    } catch (error) {
      check('C2', `convert (${b.skill}) refused: ${clip(message(error), 300)}`, 'BLOCKED');
    }
  }

  const deadline = Date.now() + 20 * 60_000;
  const seen = new Set();
  for (;;) {
    spB = await admin.get(`${BULK}/${spB.id}`);
    wrB = await admin.get(`${BULK}/${wrB.id}`);
    const line = `speaking: ${bulkStages(spB)} | writing: ${bulkStages(wrB)}`;
    if (!seen.has(line)) { seen.add(line); say(`  ${iso(Date.now())} ${line}`); }
    if (![...spB.items, ...wrB.items].some((i) => ['converting', 'importing'].includes(i.stage)) || Date.now() > deadline) break;
    await sleep(15_000);
  }
  printBatch(spB, 'speaking batch, final');
  printBatch(wrB, 'writing batch, final');
  const spItem = spB.items.find((i) => i.fileName === 'card.txt');
  const wrItem = wrB.items.find((i) => i.fileName === 'task.txt');
  check('C4', 'each document became one factory item and was checked by the free automatic checks',
    [spItem, wrItem].every((i) => i?.assetId && ['validated', 'requires_corrections'].includes(i.stage)), `${spItem?.stage} / ${wrItem?.stage}; ${spItem?.detail ?? ''}`);
  if (wrItem?.versionId) {
    const c = JSON.parse((await admin.get(`${AICC}/versions/${wrItem.versionId}`)).contentJson);
    const missing = c._import?.linesNotInDocument ?? [];
    const src = wr[0].content;
    say(`  writing conversion: case-note lines ${c.caseNotes?.length ?? 0} (source ${src.caseNotes.length}), model-answer sentences ${c.modelAnswer?.sentences?.length ?? 0} (source ${src.modelAnswer.sentences.length}), letter type ${c.letterType} (source ${src.letterType}), profession ${c.profession}, lines not word for word in the document ${missing.length}`);
    check('C5', 'writing conversion copied the case notes word for word (every line found in the document) and kept the letter type',
      missing.length === 0 && (c.caseNotes?.length ?? 0) > 0 && c.letterType === src.letterType, `${missing.length} line(s) differ`);
  }
  if (spItem?.versionId) {
    const c = JSON.parse((await admin.get(`${AICC}/versions/${spItem.versionId}`)).contentJson);
    const srcTasks = sp[0].content.candidateCard?.tasks?.length ?? 0;
    say(`  speaking conversion: candidate tasks ${c.candidateCard?.tasks?.length ?? 0} (source ${srcTasks}), prompts ${c.interlocutorCard?.prompts?.length ?? 0}, hidden facts ${c.hiddenFacts?.length ?? 0}, card type ${c.cardType}, review notes ${c.clinicalReviewNotes?.length ?? 0}`);
    check('C6', 'speaking conversion kept every candidate task', (c.candidateCard?.tasks?.length ?? 0) === srcTasks, `${c.candidateCard?.tasks?.length ?? 0} of ${srcTasks}`);
  }
  const spent = Number(spB.spentUsd) + Number(wrB.spentUsd);
  check('C7', `conversion cost recorded ${usd(spent)} (limit USD ${CONVERT_BUDGET_USD})`, spent <= CONVERT_BUDGET_USD, `${((Date.now() - started) / 60_000).toFixed(1)} min`);
  for (const i of [spItem, wrItem].filter((x) => x?.versionId)) {
    try {
      await admin.post(`${AICC}/versions/${i.versionId}/transition`, { to: 'archived', reason: `${tag}: converted test copy archived after the check` });
      report.cleanup.push({ kind: 'archived', assetId: i.assetId, versionId: i.versionId });
    } catch (error) {
      report.cleanup.push({ kind: 'archive_failed', versionId: i.versionId, error: message(error) });
    }
  }
}

// ── bulk-retry: Retry of a review that stopped for a technical reason (owner request 8 Dec 2026: "retry functionality").
// A real technical failure is made at $0 and without a provider call: the worker's idle wait is lengthened so it does not pick the runs at
// once, two Writing copies are queued, and the Writing paid-call switch is turned off before the worker picks them, so each run fails with
// "switch turned off". Both settings are restored straight away (and again in finally). Retry must then release each item once and the
// reviews must finish with a real review result. Nothing is approved or published; the copies are archived.
async function tunableRows(keys) {
  const all = (await admin.get('/v1/admin/tunables')).items ?? [];
  return Object.fromEntries(keys.map((k) => [k, all.find((t) => t.key === k)]));
}
const setTunable = (key, value) => admin.put(`/v1/admin/tunables/${encodeURIComponent(key)}`, { value: value ?? '' });

async function bulkRetry() {
  const started = Date.now();
  const tag = `BULK TEST ${RUN_KEY.slice(-6)}`;
  const POLL = 'aicc.review.poll_seconds';
  const WPAID = 'aicc.writing.paid_calls_allowed';
  const rows = await tunableRows([POLL, WPAID]);
  if (String(rows[WPAID]?.effectiveValue) !== 'true') { check('R0', 'the Writing paid-call switch is off, so there is nothing to retry against', 'BLOCKED'); return; }
  const busy = ((await admin.get(`${AICC}/review-inbox`)).items ?? []).filter((i) => i.status === 'in_review');
  if (busy.length) { check('R0', `${busy.length} other review(s) are queued or running; the switch is not touched while they run`, 'BLOCKED'); return; }
  const restore = { [POLL]: rows[POLL]?.storedValue ?? '', [WPAID]: rows[WPAID]?.storedValue ?? '' };
  const restoreAll = async () => { for (const [k, v] of Object.entries(restore)) await setTunable(k, v).catch(() => {}); };

  const wr = await bulkSources('writing', 'writing_task', 2);
  if (wr.length < 2) { check('R0', `not enough Writing source items (${wr.length})`, 'BLOCKED'); return; }
  const files = wr.map((w, n) => ({ name: `wr-retry-${n + 1}.json`, text: JSON.stringify({ ...w.content, _bulkTest: `${tag}-retry-${n + 1}` }) }));
  let batch = await bulkUpload(`${BULK}/`, files, { skill: 'writing', title: `${tag} writing retry` });
  printBatch(batch, 'writing batch after upload');
  const ids = batch.items.filter((i) => i.stage === 'validated').map((i) => i.id);
  if (ids.length !== 2) { check('R0', `expected 2 validated copies, got ${ids.length}`, 'BLOCKED'); return; }

  let failed = [];
  try {
    await setTunable(POLL, '300');
    say('  idle wait set to 300 s; waiting 45 s for the worker to take it');
    await sleep(45_000);
    const q = await admin.post(`${BULK}/${batch.id}/review`, { itemIds: ids, profile: 'standard', confirmSpend: true });
    say(`  queued ${q.succeeded}, skipped ${q.skipped}`);
    await setTunable(WPAID, 'false');
    say('  Writing paid-call switch off; waiting 30 s, then the idle wait goes back');
    await sleep(30_000);
    await setTunable(POLL, restore[POLL]);
    const deadline = Date.now() + 8 * 60_000;
    for (;;) {
      batch = await admin.get(`${BULK}/${batch.id}`);
      failed = batch.items.filter((i) => ids.includes(i.id) && i.stage === 'failed' && i.retryable);
      if (failed.length === 2 || batch.items.some((i) => ids.includes(i.id) && ['passed', 'requires_corrections'].includes(i.stage)) || Date.now() > deadline) break;
      await sleep(15_000);
    }
  } finally {
    await restoreAll();
  }
  printBatch(batch, 'writing batch after the forced failure');
  check('R1', `a technical failure is shown as Failed with Retry offered (${failed.length} of 2), at no cost`,
    failed.length === 2 && failed.every((i) => Number(i.spentUsd ?? 0) === 0), failed.map((i) => clip(i.detail ?? '', 80)).join(' | '));
  if (failed.length !== 2) return;

  say('  switches restored; waiting 30 s for every process to read them');
  await sleep(30_000);
  const retry = await admin.post(`${BULK}/${batch.id}/retry`, { profile: 'standard', confirmSpend: true });
  for (const r of (retry.results ?? []).filter((x) => !x.ok)) say(`    not retried ${r.itemId}: ${clip(r.message, 160)}`);
  check('R2', 'retry: each failed item was released (same version, no copy) and queued once', retry.succeeded === 2,
    `${retry.succeeded} re-queued of 2, estimate ${usd(retry.totalEstimateUsd)}`);
  const again = await admin.post(`${BULK}/${batch.id}/retry`, { profile: 'standard', confirmSpend: true });
  check('R3', 'asking to retry again while the reviews run queues nothing and pays nothing', (again.succeeded ?? 0) === 0, `${again.succeeded ?? 0} re-queued`);
  const seen = new Set();
  const deadline = Date.now() + 40 * 60_000;
  for (;;) {
    batch = await admin.get(`${BULK}/${batch.id}`);
    const line = bulkStages(batch);
    if (!seen.has(line)) { seen.add(line); say(`  ${iso(Date.now())} ${line}`); }
    if (!batch.items.some((i) => ['queued', 'reviewing'].includes(i.stage)) || Date.now() > deadline) break;
    await sleep(20_000);
  }
  printBatch(batch, 'writing batch after retry');
  const retried = batch.items.filter((i) => ids.includes(i.id));
  check('R4', 'the retried reviews finished with a review result (passed or requires corrections), on the same version',
    retried.every((i) => ['passed', 'requires_corrections'].includes(i.stage) && failed.some((f) => f.id === i.id && f.versionId === i.versionId)),
    retried.map((i) => `${i.id} ${i.stage} v${i.versionNumber} (retries ${i.retries ?? '?'})`).join(', '));
  for (const i of retried.filter((x) => x.versionId)) {
    const detail = await adminTry(`${AICC}/versions/${i.versionId}/reviews`);
    const runs = (detail.runs ?? []).filter((r) => r.profile !== 'validators');
    const f = detail.findings ?? [];
    say(`    report ${i.id}: ${runs.map((r) => `${r.profile} ${r.status} ${r.result ?? ''}${r.degraded ? ' degraded' : ''}`).join('; ')}; open findings `
      + ['critical', 'high', 'medium', 'low'].map((sev) => `${sev} ${f.filter((x) => x.severity === sev && x.status === 'open').length}`).join(', '));
  }
  const spent = retried.reduce((sum, i) => sum + Number(i.spentUsd ?? 0), 0);
  check('R5', `cost of the retried reviews: ${usd(spent)} (at most USD 1.50 of the owner's USD 5)`, spent <= 1.5, `${((Date.now() - started) / 60_000).toFixed(1)} min`);
  for (const i of batch.items.filter((x) => x.versionId && !['queued', 'reviewing', 'archived'].includes(x.stage))) {
    try {
      await admin.post(`${AICC}/versions/${i.versionId}/transition`, { to: 'archived', reason: `${tag}: test copy archived after the bulk retry check` });
      report.cleanup.push({ kind: 'archived', assetId: i.assetId, versionId: i.versionId });
    } catch (error) {
      report.cleanup.push({ kind: 'archive_failed', versionId: i.versionId, error: message(error) });
    }
  }
}

// ───────────────────────── audit-inventory (free, read-only; final acceptance audit of 8 Dec 2026) ─────────────────────────
/** Every version of an asset with its full content, review runs and findings, into the ENCRYPTED evidence only (the content is letter text). */
async function assetDossier(assetId) {
  const asset = await admin.get(`${AICC}/assets/${assetId}`);
  const versions = [];
  for (const v of [...(asset.versions ?? [])].sort((a, b) => a.versionNumber - b.versionNumber)) {
    const detail = await adminTry(`${AICC}/versions/${v.id}`);
    const reviews = await adminTry(`${AICC}/versions/${v.id}/reviews`);
    versions.push({ id: v.id, versionNumber: v.versionNumber, status: v.status, parentVersionId: v.parentVersionId, createdAt: v.createdAt,
      contentJson: detail?.contentJson ?? null, runs: reviews?.runs ?? [], findings: reviews?.findings ?? [] });
    const open = (reviews?.findings ?? []).filter((f) => f.status === 'open');
    const runs = (reviews?.runs ?? []).map((r) => `${r.profile}:${r.status}/${r.result ?? '-'}`).join(', ') || 'no review';
    say(`    v${v.versionNumber} ${v.id} ${v.status}; reviews ${runs}; open ${open.length}`);
    printFindings(open, '      open');
  }
  return { asset: asset.asset ?? null, versions };
}

/** fix-pharmacy (free; owner "Yes, correct both", 9 Dec 2026): the studio's own direct edit of each letter named in the temporary secret
 * QA_VERSION_EDITS ({ assetId: { base: versionId, sentences: [{ id, paragraphRole, paragraph, sourceRefs, text }] } }): the stored content with
 * only its Model Answer sentences replaced, saved as a new draft version, then the free code validation. No model is called, nothing is approved. */
async function fixPharmacy() {
  let edits = null;
  try { edits = JSON.parse(process.env.QA_VERSION_EDITS || 'null'); } catch { edits = null; }
  if (!edits || typeof edits !== 'object' || !Object.keys(edits).length) throw new Error('fix-pharmacy needs the temporary secret QA_VERSION_EDITS');
  report.data.fixPharmacy = {};
  for (const [assetId, edit] of Object.entries(edits)) {
    await section(`FP ${assetId}`, async () => {
      const ok = Array.isArray(edit?.sentences) && edit.sentences.length > 0
        && edit.sentences.every((s) => typeof s?.id === 'string' && typeof s?.text === 'string' && s.text.trim() && Array.isArray(s.sourceRefs));
      if (!ok || typeof edit.base !== 'string') { check('FP0', `${assetId}: the edit is malformed; nothing was changed`, 'BLOCKED'); return; }
      const asset = await admin.get(`${AICC}/assets/${assetId}`);
      const newest = [...(asset.versions ?? [])].sort((a, b) => b.versionNumber - a.versionNumber)[0];
      const stored = await admin.get(`${AICC}/versions/${newest.id}`);
      const content = JSON.parse(stored.contentJson);
      const target = edit.sentences.map((s) => norm(s.text)).join(' ');
      const current = (content?.modelAnswer?.sentences ?? []).map((s) => norm(s.text)).join(' ');
      const entry = { newest: { id: newest.id, number: newest.versionNumber, status: newest.status }, before: content.modelAnswer?.sentences ?? [] };
      report.data.fixPharmacy[assetId] = entry;
      if (!sameId(newest.id, edit.base)) {
        if (current === target) {
          check('FP1', `${assetId}: v${newest.versionNumber} ${newest.id} already carries the correction; no new version was made`, 'INFO');
          await validateAndReport(newest.id, newest.status);
        } else {
          check('FP1', `${assetId}: the newest version is v${newest.versionNumber} ${newest.id}, not the reviewed base ${edit.base}; nothing was changed`, 'BLOCKED');
        }
        return;
      }
      const byId = new Map((content.modelAnswer?.sentences ?? []).map((s) => [s.id, s]));
      content.modelAnswer.sentences = edit.sentences.map((s) => ({ ...(byId.get(s.id) ?? {}), id: s.id, paragraphRole: s.paragraphRole, paragraph: s.paragraph, sourceRefs: s.sourceRefs, text: s.text.trim() }));
      entry.after = content.modelAnswer.sentences;
      say(`  ${assetId}: ${words(current)} body words before, ${words(target)} after (plain count; text in the evidence)`);
      const added = await admin.post(`${AICC}/assets/${assetId}/versions`, { contentJson: JSON.stringify(content) });
      entry.newVersion = added;
      check('FP2', `${assetId}: new draft v${added.versionNumber} ${added.id} saved through the studio's direct edit (parent ${added.parentVersionId ?? '-'}); no model was called`, 'INFO');
      await validateAndReport(added.id, added.status);
    });
  }
}

async function auditInventory() {
  report.data.audit = { dossiers: {}, packs: [] };
  await section('AI1 writing assets', async () => {
    const list = await admin.get(`${AICC}/assets?skill=writing&take=200`);
    const items = Array.isArray(list) ? list : list?.items ?? [];
    report.data.audit.writingAssets = items;
    check('AI1', `${items.length} Command Centre Writing asset(s)`, 'INFO');
    const ankle = await admin.get(`${AICC}/versions/${ANKLE_V2}`);
    const ankleAsset = ankle?.version?.assetId ?? ankle?.assetId;
    const vet = items.filter((a) => /veterin/i.test(`${a.profession ?? ''}`));
    const radio = items.filter((a) => /radiograph/i.test(`${a.profession ?? ''}`));
    const targets = [['ankle', ankleAsset], ['inhaler', INHALER_ASSET], ...vet.map((a) => [`vet ${a.id}`, a.id]), ...radio.map((a) => [`radiography ${a.id}`, a.id])];
    for (const [label, id] of targets) {
      if (!id) { check('AI1', `${label}: asset id unknown`, 'BLOCKED'); continue; }
      say(`  ${label} asset ${id}`);
      await section(`AI1 ${label}`, async () => { report.data.audit.dossiers[label] = await assetDossier(id); });
    }
  });
  await section('AI2 packs', async () => {
    const packs = await admin.get(PACKS);
    const rows = (Array.isArray(packs) ? packs : []).map((p) => ({ id: p.id, profession: p.profession, letterType: p.letterType, versionKey: p.versionKey, status: p.status, candidateFacing: p.candidateFacing, approvedAt: p.approvedAt }));
    report.data.audit.packs = rows;
    const live = rows.filter(isLive);
    check('AI2', `${rows.length} assessment pack(s), ${live.length} approved and candidate-facing`, 'INFO');
    const byProfession = {};
    for (const p of live) (byProfession[p.profession] ??= []).push(p.letterType);
    for (const [p, types] of Object.entries(byProfession).sort()) say(`    ${p}: ${[...new Set(types)].sort().join(', ')}`);
  });
  await section('AI3 speaking', speakingLiveTests);
}

// ───────────────────────── owner-review-check (free; owner request 10 Dec 2026) ─────────────────────────
// "Owner reviewed - ready for audio testing": proves on production that (a) a clean existing draft (status code_validated, no open
// critical/high finding) reports canMark, (b) a draft that has NOT passed the automatic checks, or has a blocking finding, is refused with
// 409, and (c) with QA_MARK_VERSION_ID (the owner's named clean draft) the mark unlocks a card test, which is started and at once abandoned
// (no model call, no turn). Without that variable nothing is written. Ids, statuses and counts only.
async function ownerReviewCheck() {
  const list = await admin.get(`${AICC}/assets?skill=speaking&assetType=speaking_scenario&take=200`);
  const items = list?.items ?? list ?? [];
  const rows = [];
  for (const a of items.slice(0, 60)) {
    const d = await adminTry(`${AICC}/assets/${a.id}`);
    for (const v of (d?.versions ?? []).slice(0, 3)) {
      const o = await adminTry(`${AICC}/speaking/versions/${v.id}/owner-review`);
      rows.push({ asset: a.id, title: String(a.title ?? ''), version: v.id, status: v.status, marked: o?.marked ?? null, canMark: o?.canMark ?? null, reason: o?.reason ?? o?.error ?? null });
    }
  }
  const clean = rows.filter((r) => r.status === 'code_validated' && r.canMark);
  const notReady = rows.filter((r) => r.status === 'draft' || r.status === 'blocked' || r.canMark === false && !r.marked && r.status !== 'pass' && r.status !== 'pass_with_minor_findings');
  report.data.ownerReview = { versions: rows.length, clean: clean.length, refusedSample: notReady.slice(0, 5).map((r) => ({ version: r.version, status: r.status, reason: r.reason })) };
  check('OR1', `${rows.length} Speaking versions read; ${clean.length} clean drafts could be marked now (automatic checks passed, no blocking finding)`, clean.length > 0 ? 'PASS' : 'INFO');
  const blockedRow = rows.find((r) => r.status !== 'code_validated' && r.canMark === false && !r.marked && !/already passed the independent review/.test(r.reason ?? ''));
  if (blockedRow) {
    let code = null;
    try { await admin.post(`${AICC}/speaking/versions/${blockedRow.version}/owner-review`, {}); } catch (error) { code = error?.status ?? null; }
    check('OR2', `a ${blockedRow.status} version cannot be marked: HTTP ${code ?? 'none (it was accepted)'}`, code === 409 ? 'PASS' : 'FAIL');
  } else check('OR2', 'no version that has not passed the automatic checks was found to try', 'INFO');
  // 'first' = the first clean draft listed (owner: "Mark the first clean draft and test it", 10 Dec 2026).
  const asked = (process.env.QA_MARK_VERSION_ID || '').trim();
  const pick = asked === 'first' ? clean[0] : null;
  const target = pick ? pick.version : asked;
  if (!target) return;
  if (pick) say(`  first clean draft: "${pick.title}" asset ${pick.asset} version ${pick.version} (${pick.status})`);
  const marked = await admin.post(`${AICC}/speaking/versions/${target}/owner-review`, {});
  check('OR3', `version ${target} marked: ${marked?.marked} by ${marked?.markedBy ?? '?'} at ${marked?.markedAt ?? '?'}`, marked?.marked === true);
  const started = await admin.post(`${AICC}/speaking/versions/${target}/card-tests`, {});
  check('OR4', `card test ${started?.id} started on the marked version (${started?.status}); no model call made`, started?.status === 'in_progress');
  if (started?.id) { await admin.post(`${AICC}/speaking/card-tests/${started.id}/abandon`, {}); check('OR5', 'the test was abandoned straight away (kept and audited, never a pass or fail)', 'INFO'); }
}

// ───────────────────────── coverage-sweep (paid; owner order 10 Dec 2026, cap USD 20) ─────────────────────────
// One full assessment of an INVENTED letter for every profession x letter type that has its own approved pack but no earlier full-score
// evidence: urgent referral (LT-UR), discharge (LT-DG), transfer (LT-TR). referral_to_gp is a pack/catalogue route with no assessment letter
// code, so it cannot be graded here. The letters are template-built from invented facts (no real patient or clinician), so the score is
// evidence that the pack resolves and scoring completes, not a judgement of letter quality. QA_MAX_USD is the spend ceiling (default 15).
const SWEEP_PROF = {
  medicine: { re: /^medicine$/i, role: 'General Practitioner', rd: ['Dr Priya Nair', 'Consultant Physician'], p: ['Mr', 'Harris', 'Daniel Harris', '4 June 1958', 'he', 'him', 'his'],
    hx: 'He has type 2 diabetes with poor glycaemic control and recent fatigue.', fd: 'His HbA1c was 78 mmol/mol on 2 December 2026 and his blood pressure was 148/92 mmHg.', tx: 'Metformin 1 g twice daily was continued and dietary advice was given.', bg: 'He also has ischaemic heart disease and takes aspirin 75 mg once daily.', ask: 'review his diabetes management' },
  nursing: { re: /^nursing$/i, role: 'Registered Nurse', rd: ['Ms Helen Cross', 'Community Nurse Manager'], p: ['Mrs', 'Doyle', 'Margaret Doyle', '17 March 1949', 'she', 'her', 'her'],
    hx: 'She has a venous leg ulcer on her left lower leg that has been present for eight weeks.', fd: 'The ulcer measured 3 cm by 2 cm on 8 December 2026, with a clean wound bed and no signs of infection.', tx: 'Compression bandaging was applied weekly and she was advised to elevate her legs.', bg: 'She has mild heart failure and takes furosemide 40 mg once daily.', ask: 'continue her wound care' },
  pharmacy: { re: /^pharmacy$/i, role: 'Pharmacist', rd: ['Dr Samuel Reid', 'General Practitioner'], p: ['Mr', 'Barnes', 'Peter Barnes', '22 August 1962', 'he', 'him', 'his'],
    hx: 'He has had poorly controlled asthma for three months.', fd: 'He collected a salbutamol inhaler every two weeks and reported night-time wheeze on 7 December 2026.', tx: 'Inhaler technique was reviewed and a spacer was supplied.', bg: 'He is also allergic to penicillin, which caused a rash.', ask: 'review his asthma treatment' },
  physiotherapy: { re: /^physio/i, role: 'Physiotherapist', rd: ['Ms Anna Webb', 'Senior Physiotherapist'], p: ['Mrs', 'Lowe', 'Janet Lowe', '9 January 1955', 'she', 'her', 'her'],
    hx: 'She had a right total knee replacement on 20 October 2026.', fd: 'Her knee flexion was 85 degrees on 8 December 2026 and she walks with a single crutch.', tx: 'Strengthening exercises and gait re-education were provided twice weekly.', bg: 'She has osteoarthritis of her left hip.', ask: 'continue her rehabilitation' },
  dentistry: { re: /^dentist/i, role: 'Dentist', rd: ['Dr Marcus Hale', 'Oral Surgeon'], p: ['Ms', 'Quinn', 'Laura Quinn', '30 May 1990', 'she', 'her', 'her'],
    hx: 'She has had pain from her lower right wisdom tooth for three weeks.', fd: 'An X-ray on 8 December 2026 showed a mesio-angular impaction with a radiolucency distal to the second molar.', tx: 'Chlorhexidine mouthwash and amoxicillin 500 mg three times daily for five days were prescribed.', bg: 'She is a non-smoker and has no allergies.', ask: 'assess and manage the impacted tooth' },
  radiography: { re: /^radiograph/i, role: 'Radiographer', rd: ['Ms Helen Ward', 'Superintendent Radiographer'], p: ['Mr', 'Lang', 'Peter Lang', '12 March 1961', 'he', 'him', 'his'],
    hx: 'He has a 9 mm solid nodule in the right lower lobe.', fd: 'A CT scan of his chest on 2 December 2026 showed that the nodule was unchanged.', tx: 'The respiratory team planned a repeat CT scan in three months.', bg: 'He had mild urticaria after iodinated contrast and has claustrophobia.', ask: 'arrange his follow-up imaging' },
  dietetics: { re: /^dietet/i, role: 'Dietitian', rd: ['Ms Karen Doyle', 'Senior Dietitian'], p: ['Mr', 'Ellis', 'Thomas Ellis', '14 July 1970', 'he', 'him', 'his'],
    hx: 'He has had unintentional weight loss of 8 kg over three months.', fd: 'His weight was 62 kg on 7 December 2026 and his body mass index was 19.', tx: 'Oral nutritional supplements twice daily and a high-energy diet were started.', bg: 'He has Crohn disease, which has been stable for two years.', ask: 'continue his nutritional support' },
  'occupational-therapy': { re: /^occupational/i, role: 'Occupational Therapist', rd: ['Ms Rachel Moss', 'Senior Occupational Therapist'], p: ['Mrs', 'Hart', 'Eileen Hart', '3 November 1944', 'she', 'her', 'her'],
    hx: 'She has had reduced hand function since a left wrist fracture on 1 October 2026.', fd: 'Her grip strength on the left was 6 kg on 8 December 2026 and she needs help with dressing.', tx: 'Splinting, hand exercises and adapted cutlery were provided.', bg: 'She lives alone in a first-floor flat.', ask: 'continue her therapy' },
  optometry: { re: /^optom/i, role: 'Optometrist', rd: ['Mr Adam Frost', 'Consultant Ophthalmologist'], p: ['Mrs', 'Ward', 'Susan Ward', '25 February 1957', 'she', 'her', 'her'],
    hx: 'She has noticed blurred vision in her right eye for two weeks.', fd: 'Her visual acuity was 6/18 on the right and 6/6 on the left on 8 December 2026, with an intraocular pressure of 26 mmHg on the right.', tx: 'A glaucoma assessment was carried out and she was advised to attend promptly.', bg: 'Her mother had glaucoma.', ask: 'assess her right eye' },
  podiatry: { re: /^podiatr/i, role: 'Podiatrist', rd: ['Dr Neil Grant', 'Consultant Diabetologist'], p: ['Mr', 'Boyd', 'Alan Boyd', '11 April 1953', 'he', 'him', 'his'],
    hx: 'He has a neuropathic ulcer under his right great toe.', fd: 'The ulcer measured 1.5 cm by 1 cm on 8 December 2026 with surrounding erythema.', tx: 'The wound was debrided and offloading footwear was provided.', bg: 'He has type 2 diabetes with peripheral neuropathy.', ask: 'review the ulcer' },
  'speech-pathology': { re: /^speech/i, role: 'Speech Pathologist', rd: ['Ms Fiona Lane', 'Senior Speech Pathologist'], p: ['Mr', 'Cole', 'Graham Cole', '19 September 1948', 'he', 'him', 'his'],
    hx: 'He has had difficulty swallowing since a stroke on 5 November 2026.', fd: 'A swallowing assessment on 8 December 2026 showed coughing with thin fluids.', tx: 'Thickened fluids and a soft diet were recommended.', bg: 'He has mild right-sided weakness.', ask: 'continue his swallowing therapy' },
  veterinary: { re: /^veterin/i, role: 'Veterinary Surgeon', rd: ['Dr Alan Pierce', 'Veterinary Orthopaedic Surgeon'], p: ['', 'Bella', 'Bella, a 7-year-old female spayed Labrador Retriever owned by Mrs Karen Hollis', '', 'she', 'her', 'her'],
    hx: 'She has had left hind limb lameness for six weeks.', fd: 'A drawer sign was positive in the left stifle on 8 December 2026.', tx: 'Meloxicam 1.5 mg once daily was given for 14 days and exercise was restricted.', bg: 'She has hypothyroidism and takes levothyroxine 0.6 mg twice daily.', ask: 'assess her left stifle' },
};
const short = (n) => { const w = n.split(' '); return `${w[0]} ${w[w.length - 1]}`; };
const SWEEP_TYPES = {
  'urgent_referral': { code: 'LT-UR', purpose: (P) => `requesting urgent assessment of ${P.p[2]}`,
    intro: (P, n) => `I am writing to request urgent assessment of ${n}, whose condition has worsened.`, close: (P) => `I would be grateful if you could see ${P.p[5]} within 48 hours to ${P.ask}.` },
  'discharge': { code: 'LT-DG', purpose: (P) => `informing ${short(P.rd[0])} of the discharge of ${P.p[2]}`,
    intro: (P, n) => `I am writing to inform you that ${n} was discharged from our service today.`, close: (P) => `I would be grateful if you could ${P.ask} after discharge.` },
  'transfer': { code: 'LT-TR', purpose: (P) => `transferring the care of ${P.p[2]}`,
    intro: (P, n) => `I am writing to transfer the care of ${n}, who is moving to your area on 15 December 2026.`, close: (P) => `I would be grateful if you could ${P.ask} on arrival.` },
};
function sweepCase(profKey, typeKey) {
  const P = SWEEP_PROF[profKey]; const T = SWEEP_TYPES[typeKey];
  const [title, surname, full, dob] = P.p;
  const animal = !title; const name = animal ? full : `${title} ${surname}`;
  const [dr, role] = P.rd; const dear = `Dear ${short(dr)},`;
  const org = 'Northfield Health Centre', addr = '18 Station Road', town = 'Northfield';
  const reLine = animal ? `Re: ${full}` : `Re: ${full}, DOB ${dob}`;
  const notes = [
    animal ? `Patient: ${full}` : `Patient: ${full}, DOB ${dob}`, 'Date: 10 December 2026', `Letter type: ${typeKey.replace('_', ' ')}`,
    `History: ${P.hx}`, `Findings: ${P.fd}`, `Treatment: ${P.tx}`, `Background: ${P.bg}`, `Request: ${P.ask}`,
    ...(typeKey === 'transfer' ? ['Moving to the area of the recipient on 15 December 2026'] : []),
    ...(typeKey === 'urgent_referral' ? ['Condition has worsened; urgent review requested within 48 hours'] : []),
    ...(typeKey === 'discharge' ? ['Discharged from the service on 10 December 2026'] : []),
  ].join('\n');
  const task = `Using the information in the case notes, write a letter to ${dr}, ${role}, ${org}, ${addr}, ${town}, ${T.purpose(P)}. In your answer: expand the relevant notes into complete sentences; do not use note form; use letter format. The body of the letter should be approximately 180-200 words.`;
  const letter = [dr, role, org, addr, town, '', '10 December 2026', '', dear, '', reLine, '',
    T.intro(P, animal ? full : `${name}`), '', `${P.hx} ${P.fd}`, '', `${P.tx} ${P.bg}`, '', T.close(P), '',
    'Should there be any queries, kindly do not hesitate to contact me.', '', 'Yours sincerely,', '', P.role ?? role].join('\n').replace('P.role', '');
  return { task, notes, letter: letter.replace(/\n[^\n]*$/, `\n${P.role}`), code: T.code };
}
// Pairings with their own approved pack and no full-score evidence on 10 Dec 2026 (Medicine routine etc. and the 9 Dec Veterinary and Radiography runs are excluded).
const SWEEP_PAIRS = [
  ...['dietetics', 'medicine', 'nursing', 'optometry', 'physiotherapy', 'radiography'].map((p) => [p, 'urgent_referral']),
  ...['dietetics', 'medicine', 'nursing', 'optometry', 'pharmacy', 'physiotherapy', 'podiatry'].map((p) => [p, 'discharge']),
  ...['dentistry', 'dietetics', 'medicine', 'nursing', 'optometry', 'pharmacy', 'physiotherapy', 'podiatry', 'veterinary'].map((p) => [p, 'transfer']),
];
async function coverageSweep() {
  const budget = Number(process.env.QA_MAX_USD || 15);
  const estimates = await admin.get(`${AICC}/writing/assess/estimates`);
  const each = Number(estimates?.full?.usd ?? 0);
  const names = estimates?.professions ?? [];
  const plan = SWEEP_PAIRS.filter(([p]) => names.some((n) => SWEEP_PROF[p].re.test(String(n))));
  check('CS0', `${plan.length} pairings; estimate ${usd(each)} each, ${usd(each * plan.length)} in all; ceiling ${usd(budget)}`, each * plan.length <= budget ? 'INFO' : 'BLOCKED');
  if (!(each > 0) || each * plan.length > budget) return;
  const results = []; let spent = 0;
  for (let i = 0; i < plan.length; i += 3) {
    if (spent > budget) { check('CS', `stopped before ${plan.slice(i).length} pairings: actual spend ${usd(spent)} passed the ceiling`, 'INFO'); break; }
    const batch = await Promise.allSettled(plan.slice(i, i + 3).map(([p, t]) => {
      const c = sweepCase(p, t); const profession = names.find((n) => SWEEP_PROF[p].re.test(String(n)));
      return assess(`CS-${p}-${t}`, { profession, letterType: c.code, taskText: c.task, caseNotes: c.notes, letterText: c.letter, label: `QA 10 Dec coverage ${p} ${t} ${RUN_KEY}` }).then((run) => ({ p, t, run }));
    }));
    batch.forEach((b, k) => {
      const [p, t] = plan[i + k];
      if (b.status !== 'fulfilled') { results.push({ profession: p, type: t, state: 'refused', code: b.reason?.code ?? message(b.reason) }); check('CS', `${p} ${t}: refused ${b.reason?.code ?? message(b.reason)}`, 'FAIL'); return; }
      const v = b.value.run.view; const r = v?.result; spent += Number(v?.cost?.actualUsd ?? each);
      results.push({ profession: p, type: t, state: v?.status, id: b.value.run.id, score: r?.estimatedScaledScore ?? null, raw: r?.rawTotal ?? null, review: r?.reviewStatus ?? null, cost: v?.cost?.actualUsd ?? null });
    });
  }
  report.data.coverageSweep = { results, spentUsd: spent };
  const ok = results.filter((r) => r.state === 'completed').length;
  check('CS9', `${ok}/${results.length} completed; spend ${usd(spent)}`, ok === results.length ? 'PASS' : 'INFO');
  for (const r of results) say(`    ${r.profession} ${r.type}: ${r.state} ${r.score ?? '-'}/500 raw ${r.raw ?? '-'} review ${r.review ?? '-'} ${r.cost != null ? usd(Number(r.cost)) : ''}`);
}

// ───────────────────────── final engineer handoff (10 Dec 2026): read-only evidence and the Pharmacy Stimulus PDFs ─────────────────────────
const mask = (id) => (id ? `${String(id).slice(0, 8)}...` : '-');

// S1/S2: per profession, the cards with a saved real-audio PASS and whether the two-card rule is met on today's live voice route.
// Read only. Card titles, versions, routes, voices, lengths and counts; never a transcript, the audio or a persona.
async function micEvidence() {
  const cov = await admin.get(`${AICC}/speaking/live-coverage`);
  report.data.micCoverage = cov;
  check('M0', `live voice route now ${cov.route}; ${cov.needed} different card(s) per profession need a passing real-audio check (rule ${cov.required ? 'on' : 'off'})`, 'INFO');
  for (const p of cov.professions ?? []) {
    check('M1', `${p.profession}: ${p.have}/${p.needed} card(s) with a passing check on the current route: ${p.satisfied ? 'covered, a real-audio check of any other card is optional' : 'not covered yet'}`, p.satisfied ? 'PASS' : 'INFO');
    for (const sample of p.samples ?? []) {
      say(`    ${sample.passed === false ? 'FAIL, ' : ''}${sample.counts ? 'counts' : 'does not count'}: "${clip(sample.cardTitle, 60)}" v${sample.versionNumber ?? '?'} (version ${mask(sample.versionId)}), ${sample.profile}, ${sample.onCurrentRoute ? 'current route' : 'EARLIER route'} ${sample.route}, model ${sample.model || '-'}, voice ${sample.voice || '-'}, ${sample.durationSeconds}s, ${sample.exchanges} exchanges, ended ${sample.endReason || '-'}, ${sample.finishedAt ?? '-'}`);
    }
  }
}

// S3: what the server and the provider themselves recorded about learners' real Speaking sessions (QA_VERSION_ID, when set, names one session id).
// Read only: provider, the provider's own echo of its model and voice, the endpoint host, fallback legs, billed seconds. No transcript, no audio.
async function liveVoiceTelemetry() {
  const query = VERSION_ID ? `sessionId=${encodeURIComponent(VERSION_ID)}&days=120` : 'days=30&limit=40';
  const out = await admin.get(`${AICC}/speaking/live-voice-sessions?${query}`);
  report.data.liveVoiceSessions = out;
  const items = out?.items ?? [];
  check('T0', `${items.length} learner live-voice session(s) recorded${VERSION_ID ? ' for the named session' : ' in the last 30 days'}`, 'INFO');
  for (const item of items) {
    const legs = (item.legs ?? []).map((l) => `${l.provider}/${l.model} at ${l.endpointHost ?? 'no endpoint recorded'}${l.requestedVoice ? ` (asked voice ${l.requestedVoice})` : ''}${l.mintEchoModel || l.mintEchoVoice ? ` (create-call answer: model ${l.mintEchoModel ?? '-'}, voice ${l.mintEchoVoice ?? '-'})` : ''}`).join(' -> ');
    const usage = (item.usage ?? []).map((u) => `${u.provider}: provider model ${u.providerModel ?? 'not echoed'}, provider voice ${u.providerVoice ?? 'not echoed'}${u.providerEvent ? ` (in ${u.providerEvent})` : ''}, billed ${u.billedSeconds || 0}s, ${u.responses} responses, basis ${u.basis}${u.providerEventTypes ? `, event types [${u.providerEventTypes}]` : ''}`).join('; ');
    say(`    session ${mask(item.sessionId)} (first ${String(item.firstAt ?? '').slice(0, 16)}Z): ${item.turns} turn(s), ${item.connectedSeconds}s connected, ${item.fellBack ? 'FELL BACK between providers' : 'one provider'}; legs ${legs || 'none'}; usage ${usage || 'none'}`);
    for (const gap of item.missing ?? []) say(`      not recorded: ${gap}`);
  }
  const gpt11 = items.filter((i) => (i.usage ?? []).some((u) => String(u.providerModel ?? u.requestedModel ?? '').includes('gpt-live-1.1')));
  check('T1', `${gpt11.length} of ${items.length} session(s) were served by GPT Live 1.1 according to the provider's own echo or the requested model; ${items.filter((i) => (i.missing ?? []).length === 0).length} have no telemetry gap`, 'INFO');
}

// W2: the learner-facing Stimulus PDF of the two published Pharmacy tasks. Without QA_CONFIRM_VET_APPROVE=yes it only reads. With it, it attaches the
// candidate case-notes sheet of each task's own approved version (once, by content hash, never over a different PDF) and reads everything back.
// (adminBytes, defined above for export-check, returns the raw bytes of a GET on the admin session.)
const rawPageCount = (bytes) => (bytes.toString('latin1').match(/\/Type\s*\/Page(?![s\w])/g) ?? []).length;

async function pharmacyStimulus() {
  report.data.stimulus = {};
  let learner = null;
  for (const [label, versionId] of PHARMACY_APPROVE) {
    await section(`SP ${label}`, async () => {
      const entry = (report.data.stimulus[label] = {});
      const WR = `${AICC}/writing/versions/${versionId}`;
      const plan = await admin.get(`${WR}/publish-plan`);
      entry.taskId = plan.scenarioId ?? null;
      entry.plan = { taskStatus: plan.taskStatus, signOff: plan.signOff?.state, modelAnswerVisible: plan.modelAnswerVisible, modes: plan.simulationModes };
      if (!plan.scenarioId) { check('SP1', `${label}: no learner task exists for this version; nothing to attach to`, 'BLOCKED'); return; }
      const task0 = await admin.get(`/v1/admin/writing/tasks/${plan.scenarioId}`);
      check('SP1', `${label}: task ${mask(plan.scenarioId)} ${plan.taskStatus}, ${plan.simulationModes} practice, Stimulus PDF before: ${task0.stimulusPdfMediaAssetId ? mask(task0.stimulusPdfMediaAssetId) : 'none'}, sign-off ${plan.signOff?.state}, Model Answer candidate-visible ${plan.modelAnswerVisible}`, 'INFO');
      if (VET_APPROVE) {
        try {
          const done = await admin.post(`${WR}/attach-stimulus-pdf`, {});
          entry.attach = done;
          check('SP2', `${label}: ${done.action}; PDF ${mask(done.mediaAssetId)} (${done.pages} page(s), ${done.sizeBytes} bytes, sha256 ${String(done.sha256).slice(0, 12)}); sign-off ${done.signOffBefore} -> ${done.signOffAfter}${done.signOffRebound ? ' (carried to the new source, no text changed)' : ''}`,
            (done.action === 'attached' || done.action === 'unchanged') && done.pages >= 1 && done.pages <= 2);
        } catch (error) {
          check('SP2', `${label}: attach refused: ${error?.code ?? 'error'} (HTTP ${error?.status ?? '?'}) ${error?.detail ?? message(error)}`, 'FAIL');
          return;
        }
      } else {
        check('SP2', `${label}: read only (confirm_vet_approve is no); nothing was attached`, 'INFO');
      }
      const task = await admin.get(`/v1/admin/writing/tasks/${plan.scenarioId}`);
      const pdfId = task.stimulusPdfMediaAssetId;
      entry.pdfId = pdfId ?? null;
      if (!pdfId) { check('SP3', `${label}: the task still has no Stimulus PDF`, VET_APPROVE ? 'FAIL' : 'INFO'); return; }
      const file = await adminBytes(`/v1/media/${pdfId}/content`);
      const pages = file.ok ? rawPageCount(file.bytes) : 0;
      check('SP3', `${label}: admin download HTTP ${file.status}${file.ok ? `, ${file.bytes.length} bytes, ${pages} page(s), starts ${file.bytes.subarray(0, 5).toString('latin1')}` : ` ${file.code}`}`,
        file.ok && file.bytes.subarray(0, 4).toString('latin1') === '%PDF' && pages >= 1 && pages <= 2);
      const after = await admin.get(`${WR}/publish-plan`);
      check('SP4', `${label}: after: task ${after.taskStatus}, sign-off ${after.signOff?.state} (allows publishing ${after.signOff?.allowsPublishing}), Model Answer candidate-visible ${after.modelAnswerVisible}`,
        after.taskStatus === 'published' && after.signOff?.allowsPublishing === true && after.modelAnswerVisible === true);
      // A disposable Pharmacy learner: what a candidate is shown and can download. Entitlement of the account is reported, never changed.
      if (!learner) learner = await provision('stimulus', 'pharmacy');
      const view = await learner.call('GET', `/v1/writing/tasks/${plan.scenarioId}`);
      const dl = await (async () => {
        const res = await fetch(`${API_URL}/v1/media/${pdfId}/content`, { headers: { ...learner.call.headers }, signal: AbortSignal.timeout(120_000) });
        return { status: res.status, type: res.headers.get('content-type') ?? '', bytes: Buffer.from(await res.arrayBuffer()) };
      })();
      entry.learner = { taskStatus: view.status, download: dl.status, pages: rawPageCount(dl.bytes) };
      check('SP5', `${label}: a disposable Pharmacy learner: task view HTTP ${view.status}; PDF download HTTP ${dl.status} ${dl.type.split(';')[0]}, ${dl.bytes.length} bytes, ${rawPageCount(dl.bytes)} page(s). ${view.ok ? '' : 'The account has no access to this task (entitlement is reported, never changed).'}`,
        view.ok && dl.status === 200 ? 'PASS' : 'INFO');
    });
  }
  const audit = await adminTry('/v1/admin/writing/tasks/answer-leak-audit?status=published');
  const taskIds = Object.values(report.data.stimulus).map((e) => e?.taskId).filter(Boolean);
  const rows = (Array.isArray(audit) ? audit : (audit?.items ?? audit?.rows ?? audit?.tasks ?? [])).filter((r) => taskIds.some((id) => sameId(id, r.scenarioId ?? r.taskId ?? r.id)));
  report.data.stimulus.leakAudit = rows;
  check('SP6', `answer-exposure scan: ${rows.length} of the ${taskIds.length} task(s) listed${rows.length ? `: ${rows.map((r) => `${mask(r.scenarioId ?? r.taskId ?? r.id)} ${r.verdict ?? r.status ?? r.state ?? '?'}`).join('; ')}` : ' (no row for them in the scan response; see the evidence file)'}`, 'INFO');
}

// W1 (owner in chat, 11 Dec 2026: "Set up the Paper-enabled QA account"; device check: "Exempt this account only"): the ONE persistent Paper QA learner.
// Idempotent. Found by its stored e-mail, created when missing (Medicine; password, e-mail and device id come from the PAPER_QA_LEARNER_* secrets, never printed),
// Writing credits set to exactly 4 for 180 days, Paper exam format when the audited endpoint allows it, the per-account device exemption only with
// QA_CONFIRM_DEVICE_EXEMPTION=yes, then proved by signing in as the learner and reading Paper availability. Never added to `learners` (those are purged at the end).
async function paperQaAccount() {
  const email = (process.env.PAPER_QA_LEARNER_EMAIL || '').trim().toLowerCase();
  const password = process.env.PAPER_QA_LEARNER_PASSWORD || '';
  const deviceId = (process.env.PAPER_QA_LEARNER_DEVICE_ID || '').trim();
  if (!email || !password || !deviceId) { check('Q0', 'the secrets PAPER_QA_LEARNER_EMAIL / _PASSWORD / _DEVICE_ID are not set: nothing was created', 'BLOCKED'); return; }
  const reason = 'Paper-enabled QA account (owner in chat, 11 Dec 2026)';
  const list = await admin.get(`/v1/admin/users?status=all&pageSize=50&page=1&search=${encodeURIComponent(email)}`);
  const found = (list?.items ?? []).filter((u) => String(u.email ?? '').trim().toLowerCase() === email);
  if (found.length > 1) { check('Q1', 'more than one account has the stored e-mail: nothing was changed', 'BLOCKED'); return; }
  let userId = found[0]?.id ?? null;
  if (userId && String(found[0].role ?? '').toLowerCase() !== 'learner') { check('Q1', 'the stored e-mail belongs to a non-learner account: nothing was changed', 'BLOCKED'); return; }
  if (userId) check('Q1', `the Paper QA learner ${mask(userId)} already exists; it is reused (password and device id are the secrets' values only if it was created by this phase)`, 'INFO');
  else {
    ({ userId } = await api.createLearner(admin, { email, name: 'WQA Paper QA account (persistent)', professionId: 'medicine', password }));
    check('Q1', `created the Paper QA learner ${mask(userId)} (Medicine, e-mail verified, no invite sent)`, 'PASS');
  }
  report.data.paperQa = { userId };
  if (process.env.QA_CONFIRM_DEVICE_EXEMPTION === 'yes') {
    const done = await admin.post(`/v1/admin/users/${userId}/security/device-exemption`, { exempt: true });
    check('Q2', `per-account device exemption set for this one account (audited; withdraw with the same admin control): ${done?.exempt === true ? 'exempt' : 'NOT confirmed by the server'}`, done?.exempt === true);
  } else check('Q2', 'device exemption not requested (confirm_device_exemption is no): the account may be stopped by the e-mail device check', 'INFO');
  await api.setWritingCredits(admin, userId, 4, iso(Date.now() + 180 * 86_400_000), reason);
  check('Q3', 'Writing credits set to exactly 4, valid 180 days (a re-run resets them to 4)', 'PASS');
  const fmt = await admin.get(`/v1/admin/users/${userId}/access/exam-format`).catch(() => null);
  if (fmt && fmt.currentFormat !== 'paper' && (fmt.allowedFormats ?? []).includes('paper')) {
    try {
      await admin.post(`/v1/admin/users/${userId}/access/exam-format`, { targetFormat: 'paper', ...(fmt.currentFormat ? { expectedCurrentFormat: fmt.currentFormat } : {}), reason });
      check('Q4', 'exam format set to Paper-Based through the audited Change Exam Format endpoint', 'PASS');
    } catch (error) { check('Q4', `exam format could not be set to Paper (${message(error)}); Paper Writing does not depend on it`, 'INFO'); }
  } else check('Q4', `exam format is ${fmt?.currentFormat ?? 'not recorded'} (allowed: ${(fmt?.allowedFormats ?? []).join(', ') || 'unknown'}); nothing changed`, 'INFO');
  try {
    const learner = await learnerSession(email, password, deviceId);
    const availability = await learner('GET', '/v1/writing/paper/availability');
    const a = availability.json ?? {};
    check('Q5', `signed in as the Paper QA learner; Paper availability HTTP ${availability.status}: enabled ${a.enabled}, ${a.creditsPerAssessment} credit(s) per letter, ${a.unlimited ? 'unlimited' : `${a.remainingAssessments} letter(s) fundable`}, max ${a.maxPages} page(s)${a.enabled ? '' : `, closed: ${a.disabledReason ?? 'no reason given'}`}`,
      availability.ok && a.enabled === true && (a.unlimited || Number(a.remainingAssessments ?? 0) >= 1) ? 'PASS' : 'FAIL');
  } catch (error) {
    check('Q5', `the learner could not sign in from this runner (${message(error)}); nothing else was changed`, 'FAIL');
  }
}

// ───────────────────────── Writing and Speaking closeout (owner brief 11 Dec 2026) ─────────────────────────
// Read only. No model call, no spend, nothing changed, no historical grade touched. The log carries ids, hashes, counts, scores, costs and finding codes;
// every text (letter, OCR, notes, finding wording) stays in the encrypted evidence file.
const sha = (text) => createHash('sha256').update(String(text ?? ''), 'utf8').digest('hex');
const parseJson = (text) => { try { return text ? JSON.parse(text) : null; } catch { return null; } };
const PAPER_QA_ATTEMPTS = ['131094fa-7eec-45c4-8fa4-9d1769343438', '492c1cef-5037-407c-a638-d11acf15acaf'];

/** Words and punctuation as separate tokens, a line break as its own token (so word order, punctuation and layout can each be told apart). */
const tokens = (text) => String(text ?? '').replace(/\r\n?/g, '\n').match(/\n|[\p{L}\p{N}\u0027\u2019-]+|[^\s\p{L}\p{N}]/gu) ?? [];
const tokenClass = (t) => (t === '\n' ? 'line-break' : /^[\p{L}\p{N}\u0027\u2019-]+$/u.test(t) ? 'word' : 'punctuation');

/** Longest-common-subsequence edit script between two token lists (a letter is a few hundred tokens). */
function tokenEdits(a, b) {
  const n = a.length;
  const m = b.length;
  const dp = Array.from({ length: n + 1 }, () => new Uint16Array(m + 1));
  for (let i = n - 1; i >= 0; i -= 1) for (let j = m - 1; j >= 0; j -= 1) dp[i][j] = a[i] === b[j] ? dp[i + 1][j + 1] + 1 : Math.max(dp[i + 1][j], dp[i][j + 1]);
  const edits = [];
  let i = 0;
  let j = 0;
  while (i < n && j < m) {
    if (a[i] === b[j]) { i += 1; j += 1; } else if (dp[i + 1][j] >= dp[i][j + 1]) { edits.push({ op: 'del', at: i, token: a[i] }); i += 1; } else { edits.push({ op: 'ins', at: j, token: b[j] }); j += 1; }
  }
  for (; i < n; i += 1) edits.push({ op: 'del', at: i, token: a[i] });
  for (; j < m; j += 1) edits.push({ op: 'ins', at: j, token: b[j] });
  return edits;
}
const editSummary = (edits) => {
  const out = { del: { word: 0, punctuation: 0, 'line-break': 0 }, ins: { word: 0, punctuation: 0, 'line-break': 0 } };
  for (const e of edits) out[e.op][tokenClass(e.token)] += 1;
  return out;
};
const minutesBetween = (a, b) => (a && b ? Math.round(((Date.parse(b) - Date.parse(a)) / 60_000) * 10) / 10 : null);
const spread = (values) => {
  const v = values.filter((x) => Number.isFinite(x)).sort((x, y) => x - y);
  if (!v.length) return 'n/a';
  const mean = v.reduce((s, x) => s + x, 0) / v.length;
  const median = v.length % 2 ? v[(v.length - 1) / 2] : (v[v.length / 2 - 1] + v[v.length / 2]) / 2;
  return `n=${v.length} mean ${usd(mean)} median ${usd(median)} min ${usd(v[0])} max ${usd(v[v.length - 1])}`;
};

// W1: why one source letter scored 460 as one page and 430 as two. Reads the two Paper attempts the persistent Paper QA learner still owns (run 48741085006), through the
// admin reads the Paper screen itself uses: the exact text each assessment graded, the task and case-note snapshots, the rule pack and model versions, the criterion scores,
// the secondary review's own before/after record and every finding. Nothing is graded again and no historical grade is changed.
async function paperCompare() {
  const ids = (VERSION_ID ? VERSION_ID.split(',') : PAPER_QA_ATTEMPTS).map((s) => s.trim()).filter(Boolean);
  const task = await pickTask(['medicine'], { paper: true });
  const source = String(task.text).replace(/\r\n?/g, '\n');
  const runs = [];
  report.data.compare = { task: taskMeta(task), sourceSha256: sha(norm(source)), sourceWords: words(source), runs };
  check('C0', `source letter ${task.code ?? mask(task.id)}: ${words(source)} words, normalised sha256 ${sha(norm(source)).slice(0, 12)}; ${ids.length} attempt(s) to compare`, 'INFO');
  for (const id of ids) {
    const run = { attemptId: id };
    runs.push(run);
    const detail = await adminTry(`/v1/admin/writing/paper/attempts/${id}`);
    if (detail?.error) { check('C1', `attempt ${mask(id)}: ${detail.error}`, 'BLOCKED'); continue; }
    run.detail = detail;
    const row = detail.attempt ?? {};
    const submissionId = detail.submission?.id ?? row.submissionId;
    run.submissionId = submissionId ?? null;
    const pages = (detail.pages ?? []).filter((p) => !p.removed);
    run.timeline = {
      attemptCreated: row.createdAt, uploadCompleted: row.uploadCompletedAt, processingCompleted: row.processingCompletedAt, submissionSubmitted: detail.submission?.submittedAt ?? null,
    };
    check('C1', `attempt ${mask(id)}: ${pages.length} page(s), status ${row.status}/${row.verificationState}, ocr version ${detail.ocrVersion ?? '-'}, OCR text ${words(detail.transcriptText)} words (sha256 ${sha(detail.transcriptText).slice(0, 12)})`, 'INFO');
    for (const p of pages) say(`    page ${p.pageNo}: ${p.bytes} bytes, quality ${p.quality}, ocr ${p.ocrState}, first read ${words(p.ocrPrimaryText)} words (${sha(p.ocrPrimaryText).slice(0, 8)}), second read ${words(p.ocrSecondaryText)} words (${sha(p.ocrSecondaryText).slice(0, 8)}), finish ${p.secondReadFinishReason ?? '-'} complete ${p.secondReadComplete ?? '-'}`);
    say(`    excluded as not the candidate's writing: ${(detail.excluded ?? []).length} span(s); flags ${(detail.flags ?? []).length}; crossed out ${(detail.crossedOut ?? []).length}`);
    if (!submissionId) { check('C2', `attempt ${mask(id)}: no assessment is linked`, 'BLOCKED'); continue; }
    const rep = await adminTry(`/v1/admin/writing/assessment-v11/reports/${submissionId}`);
    if (rep?.error) { check('C2', `attempt ${mask(id)}: report ${rep.error}`, 'BLOCKED'); continue; }
    run.report = rep;
    const feature = parseJson(rep.featureRecordJson) ?? {};
    const review = feature.review ?? null;
    run.review = review;
    run.timeline.reportUpdated = rep.updatedAt ?? null;
    say(`    assessment ${mask(submissionId)}: ${rep.status}, ${rep.profession} / ${rep.letterType}, rule pack ${rep.rulePackVersion}, model ${rep.modelVersion}, calibration ${rep.calibrationSetVersion}`);
    say(`    graded letter: ${words(rep.originalLetterSnapshot)} words, stored hash ${String(rep.originalLetterHash).slice(0, 12)}, snapshot sha256 ${sha(rep.originalLetterSnapshot).slice(0, 12)}; same as the OCR transcript: ${norm(rep.originalLetterSnapshot) === norm(detail.transcriptText)}`);
    say(`    task snapshot ${words(rep.taskSnapshot)} words (${sha(rep.taskSnapshot).slice(0, 12)}); case notes ${words(rep.caseNotesSnapshot)} words (${sha(rep.caseNotesSnapshot).slice(0, 12)})`);
    say(`    final ${rep.estimatedPracticeScore}/500 (${rep.scoreRange ?? '-'}, confidence ${rep.confidenceLabel ?? '-'} ${rep.confidenceRange ?? ''}); purpose ${rep.purposeScore}, content ${rep.contentScore}, conciseness ${rep.concisenessClarityScore}, genre ${rep.genreStyleScore}, organisation ${rep.organisationLayoutScore}, language ${rep.languageScore}`);
    if (review) {
      say(`    secondary review: ${review.status} (${review.mode ?? '-'}), decision ${review.decision ?? '-'}, ${review.provider ?? '-'} ${review.model ?? '-'} (primary model ${review.primaryModel ?? '-'}), ${review.passes ?? '-'} pass(es), version ${review.version ?? '-'}`);
      say(`      primary scores ${JSON.stringify(review.primary ?? null)}`);
      say(`      final scores   ${JSON.stringify(review.final ?? null)}`);
      say(`      flags [${(review.flags ?? []).join(', ')}] dispositions [${(review.dispositions ?? []).join(', ')}] rejected [${(review.rejected ?? []).join(', ')}] enhancedFailures [${(review.enhancedFailures ?? []).join(', ')}]`);
    } else say('    secondary review: no review record in the report');
    const errors = rep.errors ?? [];
    for (const e of errors) say(`    finding ${e.severity}/${e.confidence} ${e.category} criterion ${e.primaryCriterionCode} rule ${e.ruleSource ?? '-'} at ${e.startOffset ?? '-'}-${e.endOffset ?? '-'}${e.isGroupedDuplicate ? ' (grouped duplicate)' : ''}`);
    const criteriaText = (rep.criteria ?? []).map((c) => c.criterionCode + ' ' + c.score + '/' + c.maximumScore).join(', ');
    const callsText = (detail.gradingCalls ?? []).map((c) => c.stage + ' ' + c.provider + '/' + c.model + ' ' + c.outcome).join('; ');
    say(`    ${errors.length} finding(s), ${(rep.facts ?? []).length} fact row(s); criteria ${criteriaText}`);
    say(`    grading calls: ${callsText}`);
    const submittedAt = detail.submission?.submittedAt ?? row.uploadCompletedAt;
    check('C3', `attempt ${mask(id)}: server timestamps: upload finished ${row.uploadCompletedAt ?? '-'}, assessment submitted ${detail.submission?.submittedAt ?? '-'}, report last written ${rep.updatedAt ?? '-'}; submit to released ${minutesBetween(submittedAt, rep.updatedAt)} min`, 'INFO');
  }
  const [a, b] = runs;
  if (!a?.report || !b?.report) { check('C4', 'two assessments are needed to compare; one could not be read', 'BLOCKED'); return; }
  const same = (x, y) => (x === y ? 'same' : 'DIFFERENT');
  check('C4', `inputs: task snapshot ${same(sha(a.report.taskSnapshot), sha(b.report.taskSnapshot))}; case notes ${same(sha(a.report.caseNotesSnapshot), sha(b.report.caseNotesSnapshot))}; profession ${same(a.report.profession, b.report.profession)}; letter type ${same(a.report.letterType, b.report.letterType)}`, 'INFO');
  check('C5', `rubric and model: rule pack ${same(a.report.rulePackVersion, b.report.rulePackVersion)} (${a.report.rulePackVersion} / ${b.report.rulePackVersion}); model version ${same(a.report.modelVersion, b.report.modelVersion)} (${a.report.modelVersion} / ${b.report.modelVersion}); review version ${same(a.review?.version, b.review?.version)}; grading model ${same((a.detail.gradingCalls ?? []).find((c) => c.stage === 'grade')?.model, (b.detail.gradingCalls ?? []).find((c) => c.stage === 'grade')?.model)}`, 'INFO');
  const ta = tokens(a.report.originalLetterSnapshot);
  const tb = tokens(b.report.originalLetterSnapshot);
  const ts = tokens(source);
  const ab = tokenEdits(ta, tb);
  const as = tokenEdits(ts, ta);
  const bs = tokenEdits(ts, tb);
  report.data.compare.edits = { oneVsTwo: ab, sourceVsOne: as, sourceVsTwo: bs };
  const fmt = (s) => `del ${s.del.word} word / ${s.del.punctuation} punct / ${s.del['line-break']} line-break; ins ${s.ins.word} word / ${s.ins.punctuation} punct / ${s.ins['line-break']} line-break`;
  check('C6', `the exact text each grader received: 1-page ${words(a.report.originalLetterSnapshot)} words / ${ta.length} tokens, 2-page ${words(b.report.originalLetterSnapshot)} words / ${tb.length} tokens; identical ${a.report.originalLetterHash === b.report.originalLetterHash}`, 'INFO');
  say(`    source vs 1-page: ${ab.length === 0 && as.length === 0 ? 'identical' : fmt(editSummary(as))}`);
  say(`    source vs 2-page: ${fmt(editSummary(bs))}`);
  say(`    1-page vs 2-page: ${fmt(editSummary(ab))}`);
  for (const e of ab.slice(0, 40)) say(`      ${e.op} ${tokenClass(e.token)} at token ${e.at}`);
  const crit = (r) => Object.fromEntries((r.criteria ?? []).map((c) => [c.criterionCode, c.score]));
  const ca = crit(a.report);
  const cb = crit(b.report);
  const moved = [...new Set([...Object.keys(ca), ...Object.keys(cb)])].filter((k) => ca[k] !== cb[k]).map((k) => `${k} ${ca[k]} -> ${cb[k]}`);
  check('C7', `criteria that moved between the 1-page and the 2-page assessment: ${moved.join('; ') || 'none'}; final ${a.report.estimatedPracticeScore} -> ${b.report.estimatedPracticeScore}`, 'INFO');
  const key = (e) => `${e.category}|${e.primaryCriterionCode}|${e.severity}|${e.ruleSource ?? ''}`;
  const bag = (list) => { const m = new Map(); for (const e of list) m.set(key(e), (m.get(key(e)) ?? 0) + 1); return m; };
  const fa = bag(a.report.errors ?? []);
  const fb = bag(b.report.errors ?? []);
  const diffKeys = [...new Set([...fa.keys(), ...fb.keys()])].filter((k) => (fa.get(k) ?? 0) !== (fb.get(k) ?? 0));
  for (const k of diffKeys) say(`    finding group ${k}: 1-page ${fa.get(k) ?? 0}, 2-page ${fb.get(k) ?? 0}`);
  check('C8', `${diffKeys.length} finding group(s) differ between the two assessments (category | criterion | severity | rule)`, 'INFO');
  const pr = (r) => r.review?.primary ?? null;
  say(`    before review (primary grade): 1-page ${JSON.stringify(pr(a))}; 2-page ${JSON.stringify(pr(b))}`);
  say(`    after review (final): 1-page ${JSON.stringify(a.review?.final ?? null)}; 2-page ${JSON.stringify(b.review?.final ?? null)}`);
}

// W2 (learner side): both published Pharmacy tasks as a Pharmacy learner sees them: a disposable account, purged with the others. Nothing is started or
// submitted and no model is called. (The stored Paper QA learner is a Medicine account, which rightly gets 404 on profession-locked tasks.)
async function pharmacyLearner() {
  const learner = await qaLearner('phlearner', 'pharmacy');
  report.data.pharmacyLearner = {};
  await api.setWritingCredits(admin, learner.userId, 2, iso(Date.now() + 2 * 86_400_000));
  check('PL1', `disposable Pharmacy learner signed in; device exemption needed: ${Boolean(learner.exempt)}`, 'INFO');
  for (const [label, versionId] of PHARMACY_APPROVE) {
    await section(`PL ${label}`, async () => {
      const entry = (report.data.pharmacyLearner[label] = {});
      const plan = await admin.get(`${AICC}/writing/versions/${versionId}/publish-plan`);
      const taskId = plan.scenarioId;
      const task = await admin.get(`/v1/admin/writing/tasks/${taskId}`);
      entry.plan = { taskId, taskStatus: plan.taskStatus, modes: plan.simulationModes, pdf: task.stimulusPdfMediaAssetId ?? null };
      check('PL2', `${label}: task ${mask(taskId)} ${plan.taskStatus}, ${plan.simulationModes} practice, Stimulus PDF ${task.stimulusPdfMediaAssetId ? mask(task.stimulusPdfMediaAssetId) : 'none'}`, 'INFO');
      const view = await learner.call('GET', `/v1/writing/scenarios/${taskId}`);
      const keys = view.ok ? Object.keys(view.json ?? {}) : [];
      entry.view = { status: view.status, code: view.json?.code ?? null, keys };
      const viewNote = view.ok ? ', fields ' + keys.join(',') : ' ' + (view.json?.code ?? '');
      check('PL3', `${label}: learner task view HTTP ${view.status}${viewNote}`, view.ok ? 'PASS' : 'FAIL');
      entry.view.modelAnswerShownBeforeSubmission = /"modelAnswerText"\s*:\s*"[^"]/.test(JSON.stringify(view.json ?? {}));
      check('PL4', `${label}: the task view carries a Model Answer text before any submission: ${entry.view.modelAnswerShownBeforeSubmission}`, entry.view.modelAnswerShownBeforeSubmission ? 'FAIL' : 'PASS');
      if (!task.stimulusPdfMediaAssetId) { check('PL5', `${label}: the task has no Stimulus PDF`, 'FAIL'); return; }
      const res = await fetch(`${API_URL}/v1/media/${task.stimulusPdfMediaAssetId}/content`, { headers: { ...learner.call.headers }, signal: AbortSignal.timeout(120_000) });
      const bytes = Buffer.from(await res.arrayBuffer());
      entry.download = { status: res.status, bytes: bytes.length, pages: rawPageCount(bytes), sha256: sha(bytes.toString('latin1')).slice(0, 12) };
      check('PL5', `${label}: learner PDF download HTTP ${res.status}, ${bytes.length} bytes, ${rawPageCount(bytes)} page(s), starts ${bytes.subarray(0, 5).toString('latin1')}`, res.status === 200 && bytes.subarray(0, 4).toString('latin1') === '%PDF');
    });
  }
}

// W3: the state of the Veterinary Writing material, read only: Course Materials folders and who may see them, the Factory assets and versions, the practice tasks.
async function vetWritingStatus() {
  const out = (report.data.vet = {});
  const tree = await admin.get('/v1/admin/materials/folders');
  const found = [];
  const walk = (nodes, path) => {
    for (const n of Array.isArray(nodes) ? nodes : []) {
      const here = [...path, n.name];
      if (/veterin/i.test(here.join(' / '))) found.push({ path: here.join(' / '), id: n.id, audience: n.audienceMode ?? n.audience ?? null, status: n.status ?? null, audiences: n.audiences ?? null, fileCount: (n.files ?? []).length, keys: Object.keys(n) });
      walk(n.children ?? n.folders, here);
    }
  };
  walk(tree, []);
  out.folders = found;
  check('V1', `Course Materials folders whose path mentions Veterinary: ${found.length}`, 'INFO');
  for (const f of found) say(`    ${f.path}: id ${mask(f.id)}, status ${f.status ?? '-'}, audience ${JSON.stringify(f.audience)} ${f.audiences ? JSON.stringify(f.audiences) : ''}, ${f.fileCount} file(s)`);
  const hasWriting = found.some((f) => /veterin[^/]*\/\s*writing|writing[^/]*\/\s*veterin/i.test(f.path));
  check('V2', `a "Veterinary Science > Writing" Course Materials folder exists: ${hasWriting}`, hasWriting ? 'PASS' : 'BLOCKED');
  const course = await adminTry('/v1/admin/materials/course-map');
  out.courseMapVet = JSON.stringify(course ?? {}).match(/veterin[a-z]*/gi)?.length ?? 0;
  say(`    course map mentions Veterinary ${out.courseMapVet} time(s)`);
  const assets = await admin.get(`${AICC}/assets?skill=writing&take=500`);
  const vet = (assets?.items ?? []).filter((a) => /veterin/i.test(String(a.profession ?? '')) || /veterin/i.test(String(a.title ?? '')));
  out.assets = vet.map((a) => ({ id: a.id, assetType: a.assetType, status: a.currentStatus, version: a.currentVersionNumber, published: !!a.publishedVersionId, archived: a.isArchived }));
  check('V3', `Command Centre Writing assets for Veterinary: ${vet.length} (${vet.filter((a) => a.publishedVersionId).length} published, ${vet.filter((a) => a.isArchived).length} archived)`, 'INFO');
  for (const a of vet) {
    say(`    asset ${mask(a.id)}: ${a.assetType}, status ${a.currentStatus ?? '-'} v${a.currentVersionNumber ?? '?'}, ${a.publishedVersionId ? 'published' : 'not published'}${a.isArchived ? ', archived' : ''}`);
    if (!a.currentVersionId) continue;
    const st = await adminTry(`${AICC}/versions/${a.currentVersionId}/approval-status`);
    (out.assets.find((x) => x.id === a.id) ?? {}).approvalStatus = st;
    if (st?.error) { say(`      approval status: ${st.error}`); continue; }
    say(`      ${st.label}: open findings critical ${st.openCritical}, high ${st.openHigh}, medium ${st.openMedium}, low ${st.openLow}; latest review ${st.latestReview ? st.latestReview.status + '/' + (st.latestReview.result ?? '-') : 'none'}; approvals ${st.approvalsRecorded}/${st.approvalsRequired}`);
    for (const b of st.blockers ?? []) say(`      blocker${b.neverOverridable ? ' (never overridable)' : ''}: ${clip(b.message, 220)}`);
  }
  const tasks = await adminTry('/v1/admin/writing/tasks?profession=veterinary&pageSize=200');
  out.tasks = (tasks?.items ?? []).map((t) => ({ id: t.id, status: t.status, letterType: t.letterType, modes: t.simulationModes ?? null }));
  check('V4', `Veterinary Writing practice tasks on the website: ${out.tasks.length} (${out.tasks.filter((t) => String(t.status).toLowerCase() === 'published').length} published)`, 'INFO');
  const packs = await adminTry(`${PACKS}?profession=veterinary`);
  const list = Array.isArray(packs) ? packs : (packs?.items ?? packs?.packs ?? []);
  out.packs = list.map((p) => ({ letterType: p.letterType, status: p.status, version: p.versionKey }));
  check('V5', `Veterinary assessment packs: ${list.length} (${list.filter((p) => String(p.status).toLowerCase() === 'approved').length} approved)`, 'INFO');
}

// Read-only inventory for the Veterinary and Pharmacy closeout handoff (11 Dec 2026): material folders, root files, eligible plans, the free-practice
// catalogue, Speaking cards of the allied professions and the existing Veterinary and Pharmacy tasks. Titles and card text go to the encrypted evidence only.
const HANDOFF_PROFESSIONS = ['nursing', 'pharmacy', 'dentistry', 'dietetics', 'occupational-therapy', 'optometry', 'podiatry', 'radiography', 'speech-pathology', 'veterinary'];
const listOf = (value) => (Array.isArray(value) ? value : (value?.items ?? value?.rolePlayCards ?? value?.cards ?? value?.tasks ?? []));

async function handoffInventory() {
  await vetWritingStatus();
  const out = (report.data.handoff = {});
  const flat = [];
  const walk = (nodes, path) => {
    for (const n of Array.isArray(nodes) ? nodes : []) {
      const here = [...path, n.name];
      flat.push({
        id: n.id, depth: here.length, path: here.join(' / '), subtest: n.subtestCode, scope: n.scopeKind, profession: n.professionId, mode: n.audienceMode, status: n.status, sort: n.sortOrder,
        audiences: (n.audiences ?? []).map((a) => a.targetType + ':' + a.targetId),
        files: (n.files ?? []).map((f) => ({ id: f.id, title: f.title, kind: f.kind, status: f.status, subtest: f.subtestCode })),
      });
      walk(n.folders, here);
    }
  };
  walk(await admin.get('/v1/admin/materials/folders'), []);
  out.folders = flat;
  check('I1', 'Course Materials folders: ' + flat.length, 'INFO');
  for (const f of flat.filter((x) => x.depth <= 3)) {
    say('    ' + f.path + ' | ' + (f.subtest ?? '-') + ' | ' + (f.scope ?? '-') + ':' + (f.profession ?? '-') + ' | ' + f.status + '/' + f.mode + ' ' + f.audiences.join(',')
      + ' | ' + f.files.length + ' file(s), ' + f.files.filter((x) => x.status === 'Published').length + ' published | ' + f.id);
  }
  const rootFiles = [];
  for (let page = 1; page <= 40; page += 1) {
    const batch = await admin.get('/v1/admin/materials/files?page=' + page + '&pageSize=100');
    rootFiles.push(...listOf(batch).filter((f) => !f.folderId));
    if (listOf(batch).length < 100) break;
  }
  check('I2', 'root-level material files (visible to every entitled learner): ' + rootFiles.length, 'INFO');
  out.rootFiles = rootFiles;

  const plans = listOf(await admin.get('/v1/admin/billing/plans?status=all'));
  out.plans = plans.map((p) => ({ id: p.id, code: p.code, name: p.name, status: p.status, profession: p.profession, category: p.productCategory, subtests: p.includedSubtests, modules: p.dashboardModules, isDraft: p.isDraft }));
  check('I3', 'billing plans: ' + plans.length, 'INFO');
  for (const p of out.plans.filter((x) => x.status === 'active')) say('    plan ' + p.code + ' | id ' + p.id + ' | profession ' + (p.profession ?? '-') + ' | ' + (p.category ?? '-') + ' | ' + (p.subtests ?? []).join('+'));

  const content = listOf(await admin.get('/v1/admin/free-practice/trial/content'));
  out.catalogue = content;
  const usable = content.filter((i) => i.active && i.qualityApproved && i.published);
  check('I4', 'free-practice catalogue: ' + content.length + ' item(s), ' + usable.length + ' usable', 'INFO');
  for (const profession of HANDOFF_PROFESSIONS) {
    const mine = usable.filter((i) => i.professionId === profession);
    say('    ' + profession + ': writing ' + mine.filter((i) => i.skill === 'writing').length + ', speaking ' + mine.filter((i) => i.skill === 'speaking').length);
  }

  out.speaking = {};
  for (const profession of HANDOFF_PROFESSIONS) {
    const cards = listOf(await adminTry('/v1/admin/speaking/role-play-cards?professionId=' + profession + '&status=published'));
    out.speaking[profession] = cards;
    check('I5-' + profession, profession + ': ' + cards.length + ' published Speaking card(s)', 'INFO');
  }
  out.nursingFree = [];
  for (const item of usable.filter((i) => i.skill === 'speaking' && i.professionId === 'nursing')) {
    const card = await adminTry('/v1/admin/speaking/role-play-cards/' + item.contentId);
    out.nursingFree.push({ catalogueId: item.id, contentId: item.contentId, sortOrder: item.sortOrder, card });
    const c = card.card ?? card;
    say('    nursing free card ' + String(item.contentId).slice(0, 8) + ': role ' + c.candidateRole + ' / ' + c.interlocutorRole + ' | setting ' + c.setting + ' | topic ' + c.clinicalTopic);
  }

  // Every published Nursing card with its full text (evidence only), so a catalogue replacement is chosen from approved content.
  out.nursingPool = [];
  for (const card of out.speaking.nursing ?? []) out.nursingPool.push(await adminTry('/v1/admin/speaking/role-play-cards/' + card.cardId));

  out.tasks = {};
  for (const profession of ['veterinary', 'pharmacy']) {
    const tasks = listOf(await adminTry('/v1/admin/writing/tasks?profession=' + profession + '&pageSize=200'));
    out.tasks[profession] = tasks;
    check('I6-' + profession, profession + ' Writing tasks: ' + tasks.length, 'INFO');
    for (const t of tasks) say('    ' + t.id + ' | ' + t.status + ' | ' + t.letterType + ' | ' + (t.simulationModes ?? '-') + ' | ' + (t.internalCode ?? '-'));
  }
  const vetAssets = report.data.vet?.assets ?? [];
  for (const a of vetAssets) a.detail = await adminTry(AICC + '/assets/' + a.id);
  const paper = await adminTry('/v1/admin/writing/paper/settings');
  const rules = await adminTry('/v1/admin/writing/paper/rules');
  out.paper = { paper, rules };
  check('I7', 'Paper-Based Writing: global ' + (paper?.globalEnabled ?? paper?.settings?.globalEnabled ?? '?') + ', access rules ' + listOf(rules).length, 'INFO');
}

// W1 controlled check (owner approved in chat on 11 Dec 2026, about USD 3). The 1-page and 2-page Paper attempts of one letter reached the grader with the same
// words; the only difference was one extra blank line. This grades that exact stored text through the letter test (the website engine, no submission written):
// two runs with the blank line and two without, interleaved so the time of day cannot line up with one variant. It stops before any call if four assessments
// would exceed the cap (QA_MAX_USD, default 3.2). The text comes from the temporary secret QA_W1_INPUT { taskText, caseNotes, withBlank, withoutBlank }.
async function w1Repeat() {
  let input = null;
  try { input = JSON.parse(process.env.QA_W1_INPUT || 'null'); } catch { input = null; }
  if (!input || !input.taskText || !input.caseNotes || !input.withBlank || !input.withoutBlank) {
    check('W1R0', 'needs the temporary secret QA_W1_INPUT (taskText, caseNotes, withBlank, withoutBlank); nothing was called', 'BLOCKED');
    return;
  }
  const blankDiff = String(input.withBlank).split('\n').length - String(input.withoutBlank).split('\n').length;
  const sameWords = words(input.withBlank) === words(input.withoutBlank);
  check('W1R0', 'texts: ' + words(input.withBlank) + ' vs ' + words(input.withoutBlank) + ' words, ' + blankDiff + ' extra line break(s) in the first', sameWords && blankDiff === 1 ? 'PASS' : 'FAIL');
  if (!sameWords || blankDiff !== 1) return;
  const estimates = await admin.get(AICC + '/writing/assess/estimates');
  const each = Number(estimates?.full?.usd ?? 0);
  const cap = Number(process.env.QA_MAX_USD || 3.2);
  const affordable = each > 0 && each * 4 <= cap;
  check('W1R1', 'estimate per full assessment ' + usd(each) + '; four runs ' + usd(each * 4) + '; cap ' + usd(cap), affordable ? 'PASS' : 'BLOCKED');
  if (!affordable) return;
  const plan = [['A1', 'with blank line', input.withBlank], ['B1', 'without blank line', input.withoutBlank], ['A2', 'with blank line', input.withBlank], ['B2', 'without blank line', input.withoutBlank]];
  report.data.w1Repeat = { estimatePerRun: each, runs: [] };
  for (const [ref, variant, text] of plan) {
    say('--- ' + ref + ': ' + variant + ' ---');
    const run = await assess('W1-' + ref, { profession: 'medicine', letterType: 'LT-RR', taskText: input.taskText, caseNotes: input.caseNotes, letterText: text, label: 'QA W1 repeat ' + ref + ' ' + RUN_KEY });
    const r = run?.result;
    report.data.w1Repeat.runs.push({ ref, variant, id: run?.id, status: run?.status, score: r?.estimatedScaledScore, raw: r?.rawTotal, criteria: (r?.criteria ?? []).map((c) => c.code + ':' + c.score), primary: r?.primary ? { score: r.primary.estimatedScaledScore, raw: r.primary.rawTotal } : null, reviewStatus: r?.reviewStatus, findings: (r?.findings ?? []).map((f) => f.severity + '/' + f.criterion + '/' + f.category), cost: run?.cost });
  }
  say('--- summary (final score; first grade before the second review) ---');
  for (const x of report.data.w1Repeat.runs) say('  ' + x.ref + ' ' + x.variant + ': final ' + x.score + ' raw ' + x.raw + '; first grade ' + (x.primary ? x.primary.score + ' raw ' + x.primary.raw : 'n/a') + '; ' + x.criteria.join(' '));
}

// GP handover QA (owner in chat, 18 Dec 2026). gp-tasks is read only: published Medicine and Nursing tasks that look like a letter to a GP, with
// their full task export and Model Answer in the encrypted evidence. gp-handover grades matched letters from the temporary secret QA_GP_INPUT
// through the letter test (the website engine; no submission, grade, credit or learner row) while the credit guard keeps the paid API out.
const GP_LIKE = /\bG\.?P\b|general practitioner|discharge|follow[- ]?up|update/i;

async function gpTasks() {
  report.data.gpTasks = [];
  for (const profession of ['medicine', 'nursing']) {
    const list = await admin.get(`/v1/admin/writing/tasks?profession=${profession}&status=published&pageSize=200`);
    const items = list.items ?? list.tasks ?? (Array.isArray(list) ? list : []);
    let flagged = 0;
    for (const t of items) {
      const detail = await adminTry(`/v1/admin/writing/tasks/${t.id}`);
      const text = `${t.title ?? ''} ${t.letterType ?? ''} ${detail?.taskPromptMarkdown ?? ''} ${detail?.recipientRawText ?? ''}`;
      if (!GP_LIKE.test(text)) continue;
      flagged += 1;
      const exported = await adminTry(`/v1/admin/writing/tasks/${t.id}/export`);
      const answer = await adminTry(`/v1/admin/writing/tasks/${t.id}/model-answer`);
      // The case-note sentences have no admin read route; the discharge tasks' stimulus PDF carries them for writing the matched letters.
      const pdf = t.letterType === 'LT-DG' && detail?.stimulusPdfDownloadPath ? await adminBytes(detail.stimulusPdfDownloadPath) : null;
      report.data.gpTasks.push({ profession, id: t.id, code: t.internalCode, letterType: t.letterType, title: t.title, detail, exported, modelAnswer: answer?.modelAnswerText ?? null, stimulusPdfBase64: pdf?.ok ? pdf.bytes.toString('base64') : null });
      say(`  ${profession} ${t.internalCode ?? '-'} ${t.id} ${t.letterType}`);
    }
    check('GPT-' + profession, `${items.length} published tasks, ${flagged} look like a letter to a GP`, flagged >= 4 ? 'PASS' : 'FAIL');
  }
}

async function gpHandover() {
  let letters = null;
  try { letters = JSON.parse(process.env.QA_GP_INPUT || 'null'); } catch { letters = null; }
  if (!Array.isArray(letters) || !letters.length || !letters.every((l) => l?.ref && l?.letterText && (l.linkedTaskId || l.fromRef || (l.taskText && l.caseNotes)))) {
    check('GPH0', 'needs the temporary secret QA_GP_INPUT ([{ ref, check, profession, letterType, linkedTaskId | fromRef+taskReplace | taskText+caseNotes, letterText, expect }]); nothing was called', 'BLOCKED');
    return;
  }
  const pipelines = await admin.get('/v1/admin/ai/pipelines');
  const mode = String(pipelines?.creditGuard?.mode ?? '').toLowerCase();
  const apiOut = ['2', '3', 'skipped', 'unverified'].includes(mode);
  check('GPH1', `credit guard mode ${mode || 'unknown'}: the paid API hop is ${apiOut ? 'left out, so the subscription grades' : 'still in the plan'}`, apiOut ? 'PASS' : 'BLOCKED');
  if (!apiOut) return;
  const estimates = await admin.get(AICC + '/writing/assess/estimates');
  const each = Number(estimates?.full?.usd ?? 0);
  const cap = Number(process.env.QA_MAX_USD || 1);
  check('GPH2', `${letters.length} letters; estimate per assessment ${usd(each)} (subscription-equivalent, not billed while the API is left out); cap on billed spend ${usd(cap)}`, 'INFO');
  report.data.gpHandover = { mode, estimatePerRun: each, runs: [] };
  let billed = 0;
  const inputs = new Map();
  for (const l of letters) {
    say(`--- ${l.ref} (${l.check}) ---`);
    // A variant reuses the task and case notes an earlier run loaded, with exact text replacements in the task (for example, a new GP as the reader).
    const from = l.fromRef ? inputs.get(l.fromRef) : null;
    if (l.fromRef && !from) { check('GP-' + l.ref, `no completed earlier run ${l.fromRef} to reuse; skipped`, 'FAIL'); continue; }
    const replaced = from ? (l.taskReplace ?? []).reduce((text, [a, b]) => text.split(a).join(b), from.taskText) : null;
    if (from && (l.taskReplace ?? []).some(([a]) => !from.taskText.includes(a))) { check('GP-' + l.ref, 'a task replacement did not match the stored task text; skipped', 'FAIL'); continue; }
    const body = from
      ? { profession: from.profession, letterType: from.letterType, taskText: replaced, caseNotes: from.caseNotes, todayDate: from.todayDate ?? null, letterText: l.letterText }
      : l.linkedTaskId
      ? { linkedTaskId: l.linkedTaskId, profession: l.profession ?? 'auto', letterType: l.letterType ?? 'auto', letterText: l.letterText }
      : { profession: l.profession, letterType: l.letterType, taskText: l.taskText, caseNotes: l.caseNotes, todayDate: l.todayDate ?? null, letterText: l.letterText };
    // An assessment a cancelled run started finishes on the worker anyway; reuse it by id instead of grading again.
    const done = l.assessmentId ? await adminTry(`${AICC}/writing/assess/${l.assessmentId}/report?format=json`) : null;
    if (done?.id) { check('GP-' + l.ref, `reused completed assessment ${done.id} (${done.status})`, 'INFO'); printAssessment(done); }
    const run = done?.id ? { id: done.id, view: (({ createdBy, ...v }) => v)(done), usage: [] } : await assess('GP-' + l.ref, { ...body, label: `QA GP handover ${l.ref} ${RUN_KEY}` });
    const r = run?.view?.result;
    if (run?.view?.input?.caseNotes) inputs.set(l.ref, run.view.input);
    const paidApi = (run?.view?.route ?? []).some((s) => s.provider === 'anthropic' && /serv|success|ok/i.test(String(s.outcome)));
    const cost = (run?.usage ?? []).filter((u) => [u.providerId, u.providerCode, u.provider].includes('anthropic')).reduce((sum, u) => sum + Number(u.costEstimateUsd ?? 0), 0);
    billed += cost;
    report.data.gpHandover.runs.push({ ref: l.ref, check: l.check, expect: l.expect, id: run?.id, status: run?.view?.status, input: run?.view?.input ?? null, result: r ?? null, route: run?.view?.route ?? [], cost: run?.view?.cost ?? null, usage: run?.usage ?? [] });
    say(`  ${l.ref}: ${r ? `${r.estimatedScaledScore}/500 ${r.gradeLetter} ${(r.criteria ?? []).map((c) => c.code + ':' + c.score).join(' ')}` : 'no result'}`);
    // Other agents cancel runs in the shared admin group; saving after each letter keeps the finished grades.
    save();
    if (paidApi || billed > cap) {
      check('GPH3', paidApi ? 'the paid API served a grade; stopping' : `billed spend ${usd(billed)} passed the cap ${usd(cap)}; stopping`, 'BLOCKED');
      return;
    }
  }
  check('GPH3', `${letters.length} letters assessed on the subscription route; billed API spend ${usd(billed)}`, 'PASS');
}

// B + D live check (owner chose "Switch on and test" in chat on 12 Dec 2026). Turns on the repeat grade (writing.second_grade_enabled) and the reviewer evidence rule
// (writing.review_evidence_rule_enabled) through the audited tunable endpoint, waits for every process to pick them up, then grades the stored W1 letter text through the
// letter test (the website engine, no submission written) up to twice: the with-blank-line variant, then the without-blank-line variant, whose earlier scores sat on both
// sides of the 450 boundary. It reads how many grading calls each run made (a repeat grade shows as an extra grading call) and whether the review completed. The two switches
// are put back to their saved values when a run fails or a check is not clean, and are left on only when every check passes. Same temporary secret as w1-repeat.
async function bdCheck() {
  let input = null;
  try { input = JSON.parse(process.env.QA_W1_INPUT || 'null'); } catch { input = null; }
  if (!input || !input.taskText || !input.caseNotes || !input.withBlank || !input.withoutBlank) {
    check('BD0', 'needs the temporary secret QA_W1_INPUT (taskText, caseNotes, withBlank, withoutBlank); nothing was changed or called', 'BLOCKED');
    return;
  }
  const keys = ['writing.second_grade_enabled', 'writing.review_evidence_rule_enabled', 'writing.second_grade_below_margin', 'writing.second_grade_above_margin',
    'writing.second_grade_disagreement', 'writing.second_grade_min_window_left_minutes', 'writing.review_evidence_criteria'];
  const rows = await tunableRows(keys);
  const missing = keys.filter((k) => !rows[k]);
  check('BD1', missing.length ? 'tunables not found on the server: ' + missing.join(', ') : 'all seven tunables exist on the server', missing.length ? 'FAIL' : 'PASS');
  if (missing.length) return;
  for (const k of keys) say('    ' + k + ' = ' + rows[k].effectiveValue + (rows[k].storedValue ? ' (saved)' : ' (built-in default)'));
  const SWITCHES = [keys[0], keys[1]];
  const restore = Object.fromEntries(SWITCHES.map((k) => [k, rows[k].storedValue ?? '']));
  const restoreAll = async () => { for (const [k, v] of Object.entries(restore)) await setTunable(k, v).catch(() => {}); };
  const estimates = await admin.get(AICC + '/writing/assess/estimates');
  const each = Number(estimates?.full?.usd ?? 0);
  const cap = Number(process.env.QA_MAX_USD || 3.2);
  check('BD2', 'estimate per full assessment ' + usd(each) + '; cap ' + usd(cap) + '; the repeat grade adds up to two more grading calls per run', each > 0 && each <= cap ? 'PASS' : 'BLOCKED');
  if (!(each > 0 && each <= cap)) return;
  report.data.bdCheck = { estimatePerRun: each, runs: [] };
  let clean = true;
  try {
    for (const k of SWITCHES) await setTunable(k, 'true');
    const back = await tunableRows(SWITCHES);
    const on = SWITCHES.every((k) => String(back[k]?.effectiveValue) === 'true');
    check('BD3', 'both switches read back as on: ' + SWITCHES.map((k) => k + '=' + back[k]?.effectiveValue).join(', '), on ? 'PASS' : 'FAIL');
    if (!on) { clean = false; return; }
    say('  waiting 45 s so the API and the worker both pick the switches up');
    await sleep(45_000);
    let spent = 0;
    for (const [ref, variant, text] of [['C1', 'with blank line', input.withBlank], ['C2', 'without blank line', input.withoutBlank]]) {
      if (spent + each > cap) { check('BD-' + ref, 'skipped: spend so far ' + usd(spent) + ' plus the estimate ' + usd(each) + ' would pass the cap ' + usd(cap), 'INFO'); break; }
      say('--- ' + ref + ': ' + variant + ' (both switches on) ---');
      const run = await assess('BD-' + ref, { profession: 'medicine', letterType: 'LT-RR', taskText: input.taskText, caseNotes: input.caseNotes, letterText: text, label: 'QA B+D check ' + ref + ' ' + RUN_KEY });
      const r = run?.view?.result;
      const grading = (run?.usage ?? []).filter((u) => /grad/i.test(String(u.featureCode)) && !/review/i.test(String(u.featureCode)));
      const reviewing = (run?.usage ?? []).filter((u) => /review/i.test(String(u.featureCode)));
      const ok = run?.view?.status === 'completed' && r && Number.isFinite(Number(r.estimatedScaledScore));
      const runCost = (run?.usage ?? []).reduce((sum, u) => sum + Number(u.costEstimateUsd ?? 0), 0);
      spent += runCost;
      const primaryScore = r?.primary?.estimatedScaledScore;
      const near = Number.isFinite(Number(primaryScore)) && [450, 350, 300, 200, 100].some((b) => (primaryScore >= b && primaryScore - b <= 20) || (primaryScore < b && b - primaryScore <= 50));
      report.data.bdCheck.runs.push({ ref, variant, id: run?.id, status: run?.view?.status, finalScore: r?.estimatedScaledScore, primaryScore, reviewStatus: r?.reviewStatus, gradingCalls: grading.length, reviewCalls: reviewing.length, usageRows: (run?.usage ?? []).length, cost: runCost, nearBoundary: near, outcomes: (run?.usage ?? []).map((u) => String(u.featureCode) + '/' + u.outcome) });
      check('BD-' + ref + 'a', ref + ' completed with a score ' + r?.estimatedScaledScore + '; first grade ' + primaryScore + '; second review ' + r?.reviewStatus, ok ? 'PASS' : 'FAIL');
      check('BD-' + ref + 'b', ref + ' made ' + grading.length + ' grading call(s) and ' + reviewing.length + ' review call(s); a score near a band boundary should give at least two grading calls (near boundary: ' + near + ')', !near || grading.length >= 2 ? 'PASS' : 'FAIL');
      const bad = (run?.usage ?? []).filter((u) => !['success', 'cancelled'].includes(String(u.outcome).toLowerCase()));
      check('BD-' + ref + 'c', ref + ' no failed AI usage row (a cancelled hedged call is normal): ' + (bad.map((u) => u.featureCode + '/' + u.outcome + (u.errorCode ? '/' + u.errorCode : '')).join(', ') || 'none'), bad.length === 0 ? 'PASS' : 'FAIL');
      if (bad.length) clean = false;
      if (!ok || (near && grading.length < 2)) clean = false;
    }
    check('BD4', 'spend over the run(s): ' + usd(spent) + ' (cap ' + usd(cap) + ')', spent <= cap ? 'PASS' : 'FAIL');
    if (spent > cap) clean = false;
  } catch (error) {
    clean = false;
    check('BD5', 'the check stopped: ' + clip(message(error), 300), 'FAIL');
  } finally {
    if (!clean) {
      await restoreAll();
      const after = await tunableRows(SWITCHES).catch(() => ({}));
      say('  not clean: both switches put back to their saved values (' + SWITCHES.map((k) => k + '=' + after[k]?.effectiveValue).join(', ') + ')');
    } else {
      say('  clean: both switches left ON (' + SWITCHES.join(', ') + '); switch them off in Admin > Settings > All backend tunables, area Writing');
    }
    report.data.bdCheck.leftOn = clean;
  }
}

// W4: what a successfully reviewed Writing task cost, from the Command Centre's own ledger and job records. Read only. Billed (a provider-reported charge on a cash or credit
// account), subscription-equivalent (the API-equivalent price of a subscription call, not cash) and estimate (no provider charge recorded) are kept apart. Repeated work and
// failed calls are counted as retries; a step that was charged twice for the same successful call is listed as a possible duplicate.
async function writingCostReport() {
  const days = Math.min(Math.max(Number(process.env.QA_DAYS || 45), 1), 180);
  const end = Date.now();
  const from = iso(end - days * 86_400_000);
  const to = iso(end);
  const rows = [];
  let total = 0;
  let step = 200;
  for (let skip = 0; skip < 60_000; skip += step) {
    const page = await admin.get(`${AICC}/ledger/calls?from=${encodeURIComponent(from)}&to=${encodeURIComponent(to)}&skip=${skip}&take=200`);
    total = page?.total ?? total;
    step = Math.max(1, page?.take ?? 200);
    rows.push(...(page?.items ?? []));
    if ((page?.items ?? []).length === 0 || rows.length >= total) break;
  }
  const charge = (c) => Number(c.actualChargeUsd ?? c.estimatedCostUsd ?? 0);
  const label = (c) => (c.funding === 'subscription' ? 'subscription' : c.actualChargeUsd !== null && c.actualChargeUsd !== undefined ? 'billed' : 'estimate');
  const money = (list) => {
    const o = { billed: 0, subscription: 0, estimate: 0, total: 0, calls: list.length };
    for (const c of list) { const v = charge(c); o[label(c)] += v; o.total += v; }
    return o;
  };
  const fm = (m) => `${usd(m.total)} (billed ${usd(m.billed)}, subscription-equivalent ${usd(m.subscription)}, estimate ${usd(m.estimate)}; ${m.calls} call(s))`;
  const out = (report.data.cost = { from, to, calls: rows.length, total });
  // The raw material stays in the evidence file so the grouping below can be checked and redone offline (ids, kinds, steps, outcomes and costs only; no prompt or answer text).
  out.rows = rows.map((c) => ({
    id: c.id, createdAt: c.createdAt, jobId: c.jobId, stepName: c.stepName, reviewRunId: c.reviewRunId, assetId: c.assetId, assetVersionId: c.assetVersionId, kind: c.kind, operation: c.operation,
    reviewerRole: c.reviewerRole, provider: c.provider, model: c.model, requestedModel: c.requestedModel, outcome: c.outcome, errorCode: c.errorCode, retries: c.retries, funding: c.funding,
    estimatedCostUsd: c.estimatedCostUsd, actualChargeUsd: c.actualChargeUsd, batch: c.batch, fallbackServed: c.fallbackServed, agentId: c.agentId, correlationId: c.correlationId, latencyMs: c.latencyMs,
  }));
  const jobList = await adminTry(`${AICC}/jobs?take=200`);
  out.jobList = (jobList?.items ?? []).map((j) => ({ id: j.id, agentId: j.agentId, kind: j.kind, status: j.status, version: j.resultAssetVersionId, createdAt: j.createdAt, estimatedCostUsd: j.estimatedCostUsd }));
  const kinds = {};
  for (const j of out.jobList) kinds[`${j.kind}/${j.status}`] = (kinds[`${j.kind}/${j.status}`] ?? 0) + 1;
  say(`    jobs listed (newest 200): ${JSON.stringify(kinds)}`);
  const shape = {};
  for (const c of rows) { const k = [c.kind, c.operation, c.jobId ? 'job' : 'nojob', c.assetVersionId ? 'ver' : 'nover', c.reviewRunId ? 'run' : 'norun'].join('|'); shape[k] = (shape[k] ?? 0) + 1; }
  say(`    ledger call shapes: ${JSON.stringify(shape)}`);
  check('K0', `${rows.length} ledger call(s) of ${total} in the last ${days} day(s) (${from.slice(0, 10)} to ${to.slice(0, 10)})`, rows.length >= total ? 'INFO' : 'BLOCKED');

  // Which assets are Writing.
  const assetList = await admin.get(`${AICC}/assets?skill=writing&take=500`);
  const writingAssets = new Map((assetList?.items ?? []).map((a) => [a.id, a]));
  out.writingAssetCount = writingAssets.size;
  const types = {};
  for (const a of writingAssets.values()) types[a.assetType] = (types[a.assetType] ?? 0) + 1;
  const typesText = Object.entries(types).map(([k, v]) => k + ' ' + v).join(', ');
  say(`    Writing assets listed: ${writingAssets.size} (${typesText})`);
  const versionAsset = new Map();
  const assetOfVersion = async (versionId) => {
    if (!versionId) return null;
    if (!versionAsset.has(versionId)) versionAsset.set(versionId, (await adminTry(`${AICC}/versions/${versionId}`))?.version?.assetId ?? null);
    return versionAsset.get(versionId);
  };
  const inventory = new Map();
  for (const c of rows) { const k = `${c.kind}/${c.operation}`; const v = inventory.get(k) ?? []; v.push(c); inventory.set(k, v); }
  out.operations = [...inventory.entries()].map(([k, v]) => ({ key: k, ...money(v) }));
  for (const [k, v] of [...inventory.entries()].sort((x, y) => money(y[1]).total - money(x[1]).total)) say(`    ${k}: ${fm(money(v))}`);

  // Writing calls: those of a Writing asset, plus the Writing generation operations.
  const isWritingCall = (c) => String(c.operation ?? '').startsWith('wr_') || (c.assetId && writingAssets.has(c.assetId));
  const wcalls = rows.filter(isWritingCall);
  check('K1', `${wcalls.length} Writing call(s): ${fm(money(wcalls))}`, 'INFO');

  // Per job: the route (which generation steps ran), the version it produced.
  const jobs = new Map();
  for (const c of wcalls.filter((x) => x.jobId)) { const v = jobs.get(c.jobId) ?? []; v.push(c); jobs.set(c.jobId, v); }
  const jobInfo = new Map();
  for (const jobId of jobs.keys()) {
    const detail = await adminTry(`${AICC}/jobs/${jobId}`);
    jobInfo.set(jobId, { status: detail?.job?.status ?? null, kind: detail?.job?.kind ?? null, version: detail?.job?.resultAssetVersionId ?? null, steps: (detail?.steps ?? []).map((s) => ({ name: s.name, status: s.status, attempts: s.attemptCount, cost: s.costUsd })) });
  }
  out.jobs = [...jobs.entries()].map(([id, list]) => ({ id, ...jobInfo.get(id), ops: [...new Set(list.map((c) => c.operation))], ...money(list) }));

  // Per asset (a task): its generation jobs and its review runs.
  const perAsset = new Map();
  const slot = (assetId) => { if (!perAsset.has(assetId)) perAsset.set(assetId, { assetId, jobs: new Set(), versions: new Set(), generation: [], review: [], ops: new Set() }); return perAsset.get(assetId); };
  for (const [jobId, list] of jobs) {
    const assetId = (await assetOfVersion(jobInfo.get(jobId)?.version)) ?? list.find((c) => c.assetId)?.assetId ?? null;
    if (!assetId) continue;
    const s = slot(assetId);
    s.jobs.add(jobId);
    for (const c of list) { s.generation.push(c); s.ops.add(c.operation); }
  }
  for (const c of wcalls.filter((x) => !x.jobId && (x.kind === 'review' || x.reviewRunId))) {
    const assetId = c.assetId ?? (await assetOfVersion(c.assetVersionId));
    if (!assetId) continue;
    const s = slot(assetId);
    if (c.assetVersionId) s.versions.add(c.assetVersionId);
    s.review.push(c);
  }
  // Review outcome per version.
  const runsByVersion = new Map();
  for (const s of perAsset.values()) {
    for (const versionId of s.versions) {
      if (runsByVersion.has(versionId)) continue;
      const reviews = await adminTry(`${AICC}/versions/${versionId}/reviews`);
      runsByVersion.set(versionId, Array.isArray(reviews) ? reviews : (reviews?.runs ?? reviews?.items ?? []));
    }
  }
  const results = {};
  for (const runs of runsByVersion.values()) for (const r of runs) results[`${r.status}/${r.result ?? '-'}`] = (results[`${r.status}/${r.result ?? '-'}`] ?? 0) + 1;
  say(`    review runs by status/result: ${JSON.stringify(results)}`);
  const passed = (s) => [...s.versions].some((v) => (runsByVersion.get(v) ?? []).some((r) => /^pass/i.test(String(r.result ?? '')) && /complete|finish|done|settled/i.test(String(r.status ?? ''))));
  // Retry accounting: inside one (job, step, operation) or (run, role) group the last successful call is the productive one; every other call is a retry or a repeat.
  let repeats = 0;
  const split = (list, groupKey) => {
    const groups = new Map();
    for (const c of list) { const k = groupKey(c); const v = groups.get(k) ?? []; v.push(c); groups.set(k, v); }
    const productive = [];
    const retry = [];
    const duplicates = [];
    for (const g of groups.values()) {
      const ordered = [...g].sort((x, y) => String(x.createdAt).localeCompare(String(y.createdAt)));
      const ok = ordered.filter((c) => ['ok', 'success'].includes(String(c.outcome).toLowerCase()));
      if (ok.length > 1) repeats += 1; // correction loops and simulation turns land here too, so this is shown, not failed
      const last = ok[ok.length - 1];
      for (const c of ordered) (c === last ? productive : retry).push(c);
      const charged = ok.filter((c) => c.actualChargeUsd !== null && c.actualChargeUsd !== undefined && Number(c.actualChargeUsd) > 0 && c.funding !== 'subscription');
      if (charged.length > 1) duplicates.push({ key: groupKey(ordered[0]), charges: charged.map((c) => ({ id: c.id, at: c.createdAt, usd: Number(c.actualChargeUsd), model: c.model })) });
    }
    return { productive, retry, duplicates };
  };
  const rowsOut = [];
  for (const s of perAsset.values()) {
    const gen = split(s.generation, (c) => `${c.jobId}|${c.stepName ?? ''}|${c.operation}`);
    const rev = split(s.review, (c) => `${c.reviewRunId ?? c.id}|${c.reviewerRole ?? ''}`);
    const ops = [...s.ops].sort().join('+') || 'none';
    const route = s.ops.has('wr_case_notes') ? 'notes + answer' : s.ops.has('wr_model_answer') ? 'answer only' : s.ops.size ? 'other generation' : 'no generation (import or manual)';
    rowsOut.push({
      assetId: s.assetId, route, ops, passed: passed(s), jobs: s.jobs.size, reviewVersions: s.versions.size,
      generation: money(gen.productive), review: money(rev.productive), retries: money([...gen.retry, ...rev.retry]), total: money([...s.generation, ...s.review]),
      duplicates: [...gen.duplicates, ...rev.duplicates],
    });
  }
  out.perAsset = rowsOut;
  check('K2', `${rowsOut.length} Writing task(s) with recorded generation or review calls; ${rowsOut.filter((r) => r.passed).length} have a completed passing review`, 'INFO');
  const routes = [...new Set(rowsOut.map((r) => r.route))];
  for (const route of routes) {
    for (const [name, filter] of [['successfully reviewed (a completed passing review run)', (r) => r.passed], ['not (yet) successfully reviewed', (r) => !r.passed]]) {
      const set = rowsOut.filter((r) => r.route === route && filter(r));
      if (!set.length) continue;
      say(`    [${route}] ${name}: ${set.length} task(s)`);
      say(`        generation (productive calls) ${spread(set.map((r) => r.generation.total))}`);
      say(`        review (productive calls)     ${spread(set.map((r) => r.review.total))}`);
      say(`        retries and repeats           ${spread(set.map((r) => r.retries.total))}`);
      say(`        all-in per task               ${spread(set.map((r) => r.total.total))}`);
      const sum = (key, field) => set.reduce((s, r) => s + r[key][field], 0);
      say(`        labels over the cohort: billed ${usd(sum('total', 'billed'))}, subscription-equivalent ${usd(sum('total', 'subscription'))}, estimate ${usd(sum('total', 'estimate'))}`);
    }
  }
  const dup = rowsOut.flatMap((r) => r.duplicates.map((d) => ({ asset: r.assetId, ...d })));
  check('K3', `possible duplicate charges (two successful, separately BILLED calls for the same job step or review role): ${dup.length}`, dup.length === 0 ? 'PASS' : 'FAIL');
  say(`    job steps or review roles with more than one successful call (subscription or estimate, includes correction loops and simulations): ${repeats}`);
  for (const d of dup.slice(0, 30)) {
    const chargesText = d.charges.map((c) => usd(c.usd) + ' ' + c.at).join(' | ');
    say(`    ${mask(d.asset)} ${d.key.slice(0, 80)}: ${chargesText}`);
  }
  const nonSuccess = {};
  for (const c of wcalls) { const k = String(c.outcome) + (c.errorCode ? '/' + c.errorCode : ''); nonSuccess[k] = (nonSuccess[k] ?? 0) + 1; }
  say(`    Writing call outcomes: ${JSON.stringify(nonSuccess)}`);
  const interrupted = wcalls.filter((c) => /interrupt/i.test(String(c.outcome)));
  check('K4', `interrupted calls: ${interrupted.length}, charged ${usd(interrupted.reduce((s, c) => s + charge(c), 0))} in total`, interrupted.every((c) => charge(c) === 0) ? 'PASS' : 'INFO');
}

// lane-burst (owner "fix timing", 14 Dec 2026): does each Claude account's server answer calls side by side? Three tiny real calls at once per
// account. A call's durationMs includes its wait in the server's queue, so one-at-a-time shows as roughly 1x, 2x, 3x.
async function laneBurst() {
  report.data.laneBurst = {};
  for (const code of ['writing-claude-sub', 'writing-claude-sub-2']) {
    const calls = await Promise.all([1, 2, 3].map(() => admin.post(`/v1/admin/ai/pipelines/accounts/${code}/probe-model`, { model: 'claude-haiku-5-5', effort: 'low' })
      .catch((error) => ({ message: message(error) }))));
    report.data.laneBurst[code] = calls;
    say(`    ${code}: ${calls.map((c) => (c.accepted ? `ok ${c.durationMs} ms` : `FAILED ${c.status ?? ''} ${String(c.message ?? '').slice(0, 160)}`)).join(' | ')}`);
    const times = calls.map((c) => c.durationMs ?? 0);
    check('LB1', `${code}: three calls at once, slowest ${Math.max(...times)} ms, fastest ${Math.min(...times)} ms`, calls.every((c) => c.accepted === true) && Math.max(...times) < 2 * Math.min(...times));
  }
  // Codex (reviews): the saved-token check runs on the same queue as a review.
  const code = 'writing-codex-sub';
  const reviews = await Promise.all([1, 2, 3].map(async () => {
    const started = Date.now();
    const result = await admin.post(`/v1/admin/ai/pipelines/accounts/${code}/access-token/verify`, {}).catch((error) => ({ message: message(error) }));
    return { status: result.check?.status ?? null, ms: Date.now() - started, detail: result.message };
  }));
  report.data.laneBurst[code] = reviews;
  say(`    ${code}: ${reviews.map((r) => `${r.status ?? 'FAILED'} ${r.ms} ms ${String(r.detail ?? '').slice(0, 120)}`).join(' | ')}`);
  check('LB2', `${code}: three checks at once, slowest ${Math.max(...reviews.map((r) => r.ms))} ms`, reviews.every((r) => r.status === 'ok'));
}

// ───────────────────────── final-checks (owner acceptance brief 15 Dec 2026; read only, no model call, no write) ─────────────────────────
async function finalChecks() {
  const out = (report.data.finalChecks = {});
  await section('F1', async () => {
    const r = await admin.post('/v1/admin/speaking/scoring-alignment/self-check', {});
    out.alignment = r;
    check('F1', `Speaking scoring-alignment self-check ${r.passed}/${r.total} (grader ${r.graderVersion}, reviewer ${r.reviewerTemplate})`, r.failed === 0 && r.total > 0);
    for (const c of (r.cases ?? []).filter((x) => !x.ok)) say(`    FAIL ${c.id} ${c.name}: ${clip(c.detail, 200)}`);
    for (const b of (r.rulebooks ?? []).filter((x) => x.missingWording?.length)) say(`    ${b.profession} rulebook ${b.version}: ${b.missingWording.length} wording(s) missing`);
  });
  await section('F2', async () => {
    const since = '2026-12-12';
    const features = ['speaking.grade', 'speaking.grade.review', 'speaking.audio_assess', 'writing.grade', 'writing.grade.review', 'writing.canon.detect.v1',
      'writing.coach.v1', 'writing.paraphrase.v1', 'writing.ask.v1', 'writing.outline.v1', 'writing.rewrite.v1', 'recalls.revision_plan', 'ai_assistant.learner',
      'placement.speaking.listen', 'ocr.writing.handwriting', 'ocr.writing.verify_read', 'admin.aicc.generate', 'admin.aicc.review'];
    out.usage = {};
    for (const feature of features) {
      const rows = (await adminTry(`/v1/admin/ai/usage?featureCode=${feature}&pageSize=200`))?.rows ?? [];
      const by = {};
      let lastApiFailure = null;
      let lastRefusal = null;
      for (const x of rows.filter((u) => String(u.createdAt) >= since)) {
        const k = `${x.providerId ?? '-'} ${x.model ?? '-'} ${x.outcome}${x.errorCode ? '/' + x.errorCode : ''}`;
        by[k] = (by[k] ?? 0) + 1;
        if (x.providerId === 'anthropic' && x.errorCode && String(x.createdAt) > String(lastApiFailure ?? '')) lastApiFailure = x.createdAt;
        if (x.errorCode === 'feature_not_in_plan' && String(x.createdAt) > String(lastRefusal ?? '')) lastRefusal = x.createdAt;
      }
      out.usage[feature] = { since, by, lastApiFailure, lastRefusal, newest: rows[0] ? { at: rows[0].createdAt, providerId: rows[0].providerId, outcome: rows[0].outcome } : null };
      say(`    ${feature}: ${JSON.stringify(by)}${lastApiFailure ? ` | newest anthropic failure ${lastApiFailure}` : ''}${lastRefusal ? ` | newest plan refusal ${lastRefusal}` : ''}`);
    }
    const gemini = (await adminTry('/v1/admin/ai/usage?providerId=gemini-text&pageSize=30'))?.rows ?? [];
    out.gemini = gemini.map((x) => ({ at: x.createdAt, feature: x.featureCode, outcome: x.outcome, errorCode: x.errorCode, latencyMs: x.latencyMs, usd: x.costEstimateUsd }));
    for (const x of out.gemini.slice(0, 8)) say(`    gemini-text ${x.at} ${x.feature} ${x.outcome}${x.errorCode ? '/' + x.errorCode : ''} ${x.latencyMs}ms`);
    check('F2', `who served each AI feature since ${since} was read`, 'INFO');
  });
  await section('F3', async () => {
    out.paper = await admin.get('/v1/admin/writing/paper/overview?window=30d');
    check('F3', `Paper-Based overview, 30 days: ${JSON.stringify(Object.fromEntries(Object.entries(out.paper ?? {}).filter(([, v]) => typeof v !== 'object')))}`, 'INFO');
  });
  // F7 (final QA 16 Dec 2026, item 03): a graded letter must not stay "Assessing"; only the Writing sweep, which obeys the crons switch, moves it.
  await section('F7', async () => {
    const settings = await adminTry('/v1/admin/runtime-settings');
    const list = await admin.get('/v1/admin/writing/paper/attempts?status=assessing&pageSize=50');
    const rows = [];
    for (const row of list.items ?? []) {
      const d = await admin.get(`/v1/admin/writing/paper/attempts/${row.id}`);
      rows.push({ id: String(row.id).slice(0, 8), submission: d.submission?.status ?? null, failure: d.submission?.failureCode ?? null });
    }
    const finished = rows.filter((r) => r.submission === 'graded' || r.submission === 'failed');
    const crons = settings?.writing?.cronsEnabled;
    out.paperStuck = { cronsEnabled: crons ?? null, total: list.total, finished: finished.length, rows };
    check('F7', `Writing background jobs ${crons === true ? 'on' : crons === false ? 'OFF' : 'unknown'}; ${list.total} attempt(s) "assessing", ${finished.length} of them with a finished letter`, finished.length === 0);
    for (const r of finished.slice(0, 10)) say(`    ${r.id}: letter ${r.submission}${r.failure ? '/' + r.failure : ''}`);
  });
  const partBWindows = (partB, paper) => {
    const rows = [...partB].sort((a, b) => a.partCode.localeCompare(b.partCode));
    const length = (paper.assets ?? []).find((a) => a.part === 'B')?.media?.durationSeconds ?? null;
    const windowsUsable = rows.length === 6 && rows.every((e, i) => e.audioStartMs != null && e.audioEndMs != null
      && e.audioEndMs - e.audioStartMs >= 20000 && (i === 0 || e.audioStartMs >= rows[i - 1].audioEndMs)
      && (length == null || e.audioEndMs <= (length + 1) * 1000));
    const s = (ms) => (ms == null ? '-' : Math.round(ms / 1000));
    return { windowsUsable, partBAudio: length, windows: rows.map((e) => `${e.partCode} ${s(e.audioStartMs)}-${s(e.audioEndMs)}`).join(', ') };
  };
  // F8 (final QA 16 Dec 2026, item 01): published Listening papers with their audio lengths, section clocks and Part B cue times.
  await section('F8', async () => {
    const papers = (await admin.get('/v1/admin/papers?subtest=listening&status=Published&pageSize=100')).filter((p) => p.status === 'Published');
    out.listeningPapers = [];
    for (const p of papers) {
      const audio = (p.assets ?? []).filter((a) => a.media?.durationSeconds).map((a) => `${a.part || 'all'}=${a.media.durationSeconds}s`);
      const extracts = (await adminTry(`/v1/admin/papers/${p.id}/listening/extracts`))?.extracts ?? [];
      const partB = extracts.filter((e) => /^B/.test(e.partCode));
      out.listeningPapers.push({ id: p.id, title: clip(p.title, 40), audio, clocks: extracts.filter((e) => /^((A|C)[12]|B1?)$/.test(e.partCode)).map((e) => `${e.partCode}=${e.timeLimitSeconds ?? '-'}`), partB: partB.length, partBCues: partB.filter((e) => e.audioStartMs != null).length, ...partBWindows(partB, p) });
    }
    const cued = out.listeningPapers.filter((r) => r.partB === 6 && r.partBCues === 6).length;
    check('F8', `${out.listeningPapers.length} published Listening paper(s); ${cued} with a start time for each of the six Part B extracts`, 'INFO');
    // Forward-only windows are safe only where the six extracts follow each other inside the one Part B file.
    const usable = out.listeningPapers.filter((r) => r.windowsUsable);
    say(`    Part B windows in order, not overlapping, each 20 s or more and inside the audio: ${usable.length}/${out.listeningPapers.length}`);
    for (const r of out.listeningPapers.filter((x) => !x.windowsUsable).slice(0, 12)) say(`    unusable ${r.id}: ${r.windows} (audio ${r.partBAudio}s)`);
    for (const r of usable.slice(0, 4)) say(`    sample ${r.id}: ${r.windows} (audio ${r.partBAudio}s)`);
  });
  // F5 (16 Dec 2026 handover item 02): named Paper attempts (version_id = attempt ids, comma separated) are read back.
  await section('F5', async () => {
    out.paperAttempts = [];
    for (const id of VERSION_ID.split(',').map((x) => x.trim()).filter(Boolean)) {
      const d = await admin.get(`/v1/admin/writing/paper/attempts/${id}`);
      const holds = (d.creditHolds ?? []).map((h) => `${h.kind}:${h.state}:${h.units}`);
      const row = { id, status: d.attempt?.status, lastErrorCode: d.attempt?.lastErrorCode ?? null, submission: d.submission?.status ?? null, gradingCalls: (d.gradingCalls ?? []).length, holds };
      out.paperAttempts.push(row);
      check(`F5-${id.slice(0, 8)}`, `paper attempt ${JSON.stringify(row)}`,
        row.status === 'completed' && row.submission === 'graded' && holds.filter((h) => h.includes(':Committed:')).length <= 1);
    }
  });
  // F6 (item 04): the budget meter must equal this UTC month's usage without the subscription accounts.
  await section('F6', async () => {
    const policy = await admin.get('/v1/admin/ai/global-policy');
    const rows = (await admin.get('/v1/admin/ai/usage/summary?groupBy=provider')).rows ?? [];
    const isSubscription = (key) => /^writing-(claude|codex)-sub/.test(String(key));
    const total = (keep) => rows.filter(keep).reduce((sum, r) => sum + Number(r.costEstimateUsd ?? 0), 0);
    out.budget = {
      meterUsd: policy.currentSpendUsd, monthlyBudgetUsd: policy.monthlyBudgetUsd, enforceSpendCaps: policy.enforceSpendCaps,
      apiUsd: total((r) => !isSubscription(r.key)), subscriptionEquivalentUsd: total((r) => isSubscription(r.key)),
      providers: rows.map((r) => ({ key: r.key, calls: r.calls, failures: r.failures, usd: r.costEstimateUsd })),
    };
    check('F6', `budget meter ${usd(policy.currentSpendUsd)}; this month from usage rows: API ${usd(out.budget.apiUsd)}, subscription-equivalent ${usd(out.budget.subscriptionEquivalentUsd)}; caps ${policy.enforceSpendCaps ? 'on' : 'off'}, budget ${usd(policy.monthlyBudgetUsd)}`,
      Math.abs(Number(policy.currentSpendUsd) - out.budget.apiUsd) < 1);
  });
  // F9 (item 04): the 16 Nov to 16 Dec analytics total split by how it is paid, and the 30-day money block.
  await section('F9', async () => {
    const a = await admin.get('/v1/admin/ai-analytics/summary?from=2026-11-16&to=2026-12-16');
    const money = (await admin.get('/v1/admin/ai/pipelines/cost-breakdown?window=30d')).selected?.money;
    const total = (keep) => (a.byProvider ?? []).filter(keep).reduce((sum, r) => sum + Number(r.costUsd ?? 0), 0);
    const isSubscription = (r) => /^writing-(claude|codex)-sub/.test(String(r.provider));
    out.finance = { totalUsd: a.totalCostUsd, apiUsd: total((r) => !isSubscription(r)), subscriptionUsd: total(isSubscription), byProvider: a.byProvider, money };
    check('F9', `analytics 16 Nov to 16 Dec ${usd(a.totalCostUsd)} = API-priced estimate ${usd(out.finance.apiUsd)} + subscription-equivalent ${usd(out.finance.subscriptionUsd)}; 30-day gross API ${usd(money?.grossApiUsd)}, promo used ${usd(money?.promoConsumedUsd)}, out of pocket ${usd(money?.outOfPocketUsd)}`, 'INFO');
    for (const r of a.byProvider ?? []) say(`    ${r.provider}: ${r.calls} calls, ${usd(r.costUsd)}`);
  });
  // F10 (items 01 and 08): a saved Listening pause would override the built-in 0; Data health must report sent events.
  await section('F10', async () => {
    const pause = (await admin.get('/v1/admin/listening-policy'))?.betweenSectionTransitionMs ?? null;
    check('F10-pause', `saved Listening pause before Part B: ${pause == null ? 'none, built-in 0 applies' : `${pause} ms`}`, !pause);
    const rows = [];
    const walk = (x) => {
      if (Array.isArray(x) && /^(Purchase events sent|Delayed event delivery)/.test(String(x[0]))) rows.push(x.slice(0, 2).join(': '));
      else if (x && typeof x === 'object') Object.values(x).forEach(walk);
    };
    walk(await admin.get('/v1/admin/marketing-analytics/reports/health'));
    out.dataHealth = rows;
    check('F10-health', `data health: ${rows.join(' | ') || 'rows not found'}`, rows.length === 2 && !/not connected/i.test(rows.join(' ')));
  });
  await section('F4', async () => {
    const list = (await admin.get(`${AICC}/assets?skill=writing&assetType=writing_task&take=200`)).items ?? [];
    const published = list.find((a) => a.currentStatus === 'published');
    if (!published) { check('F4', 'no published Command Centre Writing asset to export', 'BLOCKED'); return; }
    out.cleanExport = { versionId: published.currentVersionId, files: [] };
    const dir = mkdtempSync(join(tmpdir(), 'aicc-clean-'));
    for (const kind of ['case-notes', 'model-answer', 'pack']) {
      const file = await adminBytes(`${AICC}/writing/versions/${published.currentVersionId}/pdf?kind=${kind}`);
      let marked = null;
      let pages = null;
      if (file.ok) {
        const path = join(dir, `${kind}.pdf`);
        writeFileSync(path, file.bytes);
        const text = pdfPages(path);
        pages = text.length;
        marked = /draft( -)?( for review[.,])? not approved/i.test(text.join(' '));
      }
      out.cleanExport.files.push({ kind, ok: file.ok, status: file.status, bytes: file.ok ? file.bytes.length : 0, pages, draftMark: marked });
      check(`F4-${kind}`, `clean ${kind} export of an approved, published version: ${file.ok ? `${file.bytes.length} bytes, ${pages} page(s), draft mark ${marked}` : `HTTP ${file.status} ${file.code}`}`, file.ok && marked === false);
    }
  });
}

// ───────────────────────── all professions (owner in chat, 15 Dec 2026: "run everything and make everything publish") ─────────────────────────
// prof-generate (paid) asks the Writing Factory for one new referral task per profession (version_id may limit them, "Nursing+Podiatry"; the word
// "speaking" adds one Medicine Speaking card). prof-review (paid) runs the standard independent review of the versions in version_id ("a+b").
// prof-publish (confirm_vet_approve=yes) approves only a clean review PASS (never an override) and runs each publish card's own steps.
const NEW_PROFESSIONS = ['Nursing', 'Dentistry', 'Pharmacy', 'Physiotherapy', 'Veterinary', 'Optometry', 'Radiography', 'OccupationalTherapy', 'SpeechPathology', 'Podiatry', 'Dietetics'];
const NEW_BRIEFS = {
  Nursing: 'Routine referral from a ward nurse to a community nurse for an older adult who needs wound care and medication support at home.',
  Dentistry: 'Routine referral from a general dentist to an oral surgeon for an impacted lower wisdom tooth causing repeated discomfort.',
  Pharmacy: 'Routine referral from a community pharmacist to a GP about poor blood pressure control and possible side effects of a current medicine.',
  Physiotherapy: 'Routine referral from a physiotherapist to a GP for persistent knee pain that is not improving with exercise therapy.',
  Veterinary: 'Routine referral from a general veterinarian to a veterinary dermatology specialist for a dog with recurrent itchy skin.',
  Optometry: 'Routine referral from an optometrist to an ophthalmologist for gradually worsening vision that suggests cataract.',
  Radiography: 'Routine referral from a radiographer to a GP about an incidental finding seen during a screening examination that needs follow-up.',
  OccupationalTherapy: 'Routine referral from a hospital occupational therapist to a community therapy service for home adaptations after a stroke.',
  SpeechPathology: 'Routine referral from a speech pathologist to an ear, nose and throat specialist for persistent hoarseness in a teacher.',
  Podiatry: 'Routine referral from a podiatrist to a GP for a patient with diabetes and reduced foot sensation who needs review.',
  Dietetics: 'Routine referral from a dietitian to a GP about unintentional weight loss and low food intake in an older adult.',
};
const OWNER_NOTE = 'Owner instruction in chat, 15 Dec 2026: "run everything and make everything publish".';
const listedVersions = () => String(VERSION_ID ?? '').split('+').map((x) => x.trim()).filter(Boolean);

async function claudeUse(ref) {
  const accounts = (await adminTry('/v1/admin/ai/pipelines/accounts'))?.accounts ?? [];
  const rows = accounts.filter((a) => /claude/.test(String(a.providerCode)));
  report.data[`claudeUse-${ref}`] = rows;
  check(ref, `Claude accounts: ${rows.map((a) => `${a.providerCode} ${a.standing} ${(a.windows ?? []).map((w) => `${w.label} ${w.usedPct ?? '?'}%`).join(', ')}`).join(' | ') || 'not read'}`, 'INFO');
}

async function waitJobs(started, out) {
  const open = new Set(started);
  const deadline = Date.now() + 210 * 60_000;
  while (open.size && Date.now() < deadline) {
    await sleep(30_000);
    for (const s of [...open]) {
      const detail = await adminTry(`${AICC}/jobs/${s.jobId}`);
      if (!['completed', 'failed', 'cancelled', 'blocked', 'paused'].includes(detail?.job?.status)) continue;
      open.delete(s);
      const versionId = detail.job.resultAssetVersionId;
      const status = versionId ? (await adminTry(`${AICC}/versions/${versionId}`))?.version?.status : null;
      out[s.name] = { jobId: s.jobId, status: detail.job.status, versionId, versionStatus: status, spentUsd: detail.spentUsd, job: detail };
      const minutes = Math.round((Date.now() - s.startedMs) / 60_000);
      check(`PG-${s.name}`, `job ${s.jobId} ${detail.job.status}; version ${versionId ?? '-'} ${status ?? ''}; cost ${usd(detail.spentUsd)}; ${minutes} min since start`, detail.job.status === 'completed' && Boolean(versionId));
    }
  }
  for (const s of open) check(`PG-${s.name}`, `job ${s.jobId} was still running after 210 minutes`, 'BLOCKED');
}

async function profGenerate() {
  const out = (report.data.profGenerate = {});
  await claudeUse('PG0');
  const only = listedVersions();
  const wanted = only.length ? NEW_PROFESSIONS.filter((p) => only.includes(p)) : NEW_PROFESSIONS;
  const started = [];
  const ask = async (name, path, body) => {
    await section(`PG ${name}`, async () => {
      const result = await withSpend(`PG-${name}`, (confirmSpend) => admin.post(`${AICC}${path}`, { ...body, count: 1, confirmSpend }));
      const job = (result.jobs ?? result.items)?.[0]?.job; // Writing answers with jobs, Speaking with items
      if (job?.id) started.push({ name, jobId: job.id, startedMs: Date.now() });
      check(`PG-${name}`, `job ${job?.id} ${job?.status}; estimate ${usd(result.estimate?.totalUsd)}`, job?.id ? 'INFO' : 'BLOCKED');
    });
  };
  for (const profession of wanted) await ask(profession, '/writing/generate-now', { profession, letterType: 'LT-RR', brief: NEW_BRIEFS[profession], itemSpendCapUsd: 8 });
  if (only.includes('speaking')) await ask('speaking-Medicine', '/speaking/generate-now', { profession: 'Medicine', idea: 'A routine outpatient follow-up where the patient is worried about starting a new blood pressure medicine.' });
  await waitJobs(started, out);
  await claudeUse('PG9');
}

async function skillOf(versionId) {
  const detail = await admin.get(`${AICC}/versions/${versionId}`);
  const asset = await admin.get(`${AICC}/assets/${detail.version.assetId}`);
  return { detail, version: detail.version, skill: String(asset.asset?.skill ?? asset.skill ?? '').toLowerCase(), profession: asset.asset?.profession ?? asset.profession };
}

async function profReview(ids = listedVersions()) {
  const out = (report.data.profReview = {});
  await claudeUse('PR0');
  const started = [];
  // "job:<jobId>" resumes a failed generation job from its failed step while the other reviews run, then reviews what it made.
  const resumed = ids.filter((v) => v.startsWith('job:')).map((v) => ({ name: `resumed ${v.slice(4, 12)}`, jobId: v.slice(4), startedMs: Date.now() }));
  for (const job of resumed) await section(`PR ${job.name}`, async () => { await admin.post(`${AICC}/jobs/${job.jobId}/resume`, {}); });
  const review = async (versionId) => {
    await section(`PR ${versionId}`, async () => {
      const v = await skillOf(versionId);
      FACTORY = v.skill === 'speaking' ? 'speaking_factory' : 'writing_generator';
      let status = v.version.status;
      if (status === 'draft') status = (await admin.post(`${AICC}/versions/${versionId}/validate`, {})).status;
      const existing = ((await admin.get(`${AICC}/versions/${versionId}/reviews`)).runs ?? []).filter((r) => r.profile === 'standard' && ['completed', 'queued', 'running'].includes(r.status));
      if (existing.length) { started.push({ versionId, runId: existing[0].id, name: `${v.profession} ${v.skill}` }); return; }
      if (status !== 'code_validated') { check(`PR-${v.profession}`, `${v.skill} ${versionId} is ${status}; no review was started`, 'BLOCKED'); return; }
      const bundleId = (await factoryPointer()).pointer?.bundleId;
      const run = await withSpend('PR', (confirmSpend) => admin.post(`${AICC}/versions/${versionId}/review`, { profile: 'standard', bundleId, confirmSpend, allowFallback: false, batch: false }));
      started.push({ versionId, runId: run.id, name: `${v.profession} ${v.skill}` });
    });
  };
  for (const versionId of ids.filter((v) => !v.startsWith('job:'))) await review(versionId);
  if (resumed.length) {
    await waitJobs(resumed, (report.data.profResumed = {}));
    for (const job of Object.values(report.data.profResumed)) if (job.versionId) await review(job.versionId);
  }
  const open = new Set(started);
  const deadline = Date.now() + 210 * 60_000;
  while (open.size && Date.now() < deadline) {
    for (const s of [...open]) {
      const view = await adminTry(`${AICC}/versions/${s.versionId}/reviews`);
      const run = (view?.runs ?? []).find((r) => r.id === s.runId);
      if (!run || run.status === 'queued' || run.status === 'running') continue;
      open.delete(s);
      const findings = (view.findings ?? []).filter((f) => f.reviewRunId === run.id);
      const status = (await admin.get(`${AICC}/versions/${s.versionId}`)).version?.status;
      out[s.versionId] = { name: s.name, run, findings, status };
      check('PR3', `${s.name} ${s.versionId}: review ${run.status}, result ${run.result ?? '-'}${run.degraded ? ' DEGRADED' : ''}; version ${status}; ${findings.length} finding(s); cost ${usd(run.costUsd)}; roles ${(run.requiredRoles ?? []).join(',')}`,
        ['pass', 'pass_with_minor_findings'].includes(status) ? 'PASS' : 'BLOCKED');
      printFindings(findings.filter((f) => f.status === 'open' && ['critical', 'high', 'medium'].includes(String(f.severity).toLowerCase())), '    open');
    }
    if (open.size) await sleep(30_000);
  }
  for (const s of open) check('PR3', `${s.name} ${s.versionId}: review was still running after 210 minutes`, 'BLOCKED');
  await claudeUse('PR9');
}

// prof-fix: with version_id "show:a+b" the versions' content and review findings are read into the evidence (free). Otherwise
// QA_VERSION_EDITS { versionId: [ops] } is applied to that version's own content, saved as a new draft version, code-validated and sent to
// the standard review. Ops: { old, next } replaces text in the one string that holds it; { remove } drops the one list entry whose text
// holds it; { after, text } adds a list entry after it; { set: "a.b.0.c", value } sets one field. Nothing is approved.
function applyOps(content, ops) {
  const strings = [];
  const entries = [];
  const walk = (node) => {
    for (const [key, value] of Object.entries(node)) {
      if (key.startsWith('_')) continue;
      if (typeof value === 'string') strings.push({ node, key });
      else if (value && typeof value === 'object') {
        if (Array.isArray(node) && typeof value.text === 'string') entries.push({ list: node, entry: value });
        walk(value);
      }
    }
  };
  for (const [i, op] of ops.entries()) {
    if (op.set !== undefined) {
      const path = op.set.split('.');
      const leaf = path.pop();
      const target = path.reduce((node, key) => node?.[key], content);
      if (!target) throw new Error(`edit ${i + 1}: no field ${op.set}`);
      target[leaf] = op.value;
      continue;
    }
    strings.length = 0;
    entries.length = 0;
    walk(content);
    if (op.old !== undefined) {
      const hits = strings.filter((s) => s.node[s.key].includes(op.old));
      if (hits.length !== 1) throw new Error(`edit ${i + 1} matches ${hits.length} strings`);
      hits[0].node[hits[0].key] = hits[0].node[hits[0].key].replace(op.old, () => op.next);
    } else {
      const hits = entries.filter((e) => e.entry.text.includes(op.remove ?? op.after));
      if (hits.length !== 1) throw new Error(`edit ${i + 1} matches ${hits.length} entries`);
      const { list, entry } = hits[0];
      const at = list.indexOf(entry);
      if (op.remove !== undefined) list.splice(at, 1);
      else list.splice(at + 1, 0, { ...entry, ...(entry.id && { id: `${entry.id}b${i}` }), ...(entry.n !== undefined && { n: Math.max(...list.map((x) => Number(x.n) || 0)) + 1 }), text: op.text });
    }
  }
}

async function profFix() {
  if (String(VERSION_ID ?? '').startsWith('show:')) {
    const out = (report.data.profShow = {});
    for (const versionId of VERSION_ID.slice(5).split('+').filter(Boolean)) {
      await section(`PS ${versionId}`, async () => {
        const { detail, content } = await versionContent(versionId);
        const view = await admin.get(`${AICC}/versions/${versionId}/reviews`);
        out[versionId] = { assetId: detail.version?.assetId, status: detail.version?.status, content, findings: (view.findings ?? []).filter((f) => f.status === 'open') };
        check('PS', `${versionId} read; nothing saved`, 'INFO');
      });
    }
    return;
  }
  let edits = {};
  // A large set of edits is stored gzipped ("gz:<base64>"), because one GitHub secret holds 48 KB.
  const raw = process.env.QA_VERSION_EDITS || '{}';
  try { edits = JSON.parse(raw.startsWith('gz:') ? gunzipSync(Buffer.from(raw.slice(3), 'base64')).toString('utf8') : raw) ?? {}; } catch { edits = {}; }
  const out = (report.data.profFix = {});
  const made = [];
  for (const [versionId, ops] of Object.entries(edits)) {
    await section(`PX ${versionId}`, async () => {
      const { detail, content } = await versionContent(versionId);
      applyOps(content, ops);
      const assetId = detail.version.assetId;
      const added = await admin.post(`${AICC}/assets/${assetId}/versions`, { contentJson: JSON.stringify(content) });
      const outcome = await admin.post(`${AICC}/versions/${added.id}/validate`, {});
      out[versionId] = { assetId, newVersionId: added.id, validation: outcome };
      check('PX', `${versionId} -> v${added.versionNumber} ${added.id}: ${ops.length} edit(s); code validation ${outcome.status}, ${outcome.issues} issue(s)`, outcome.status === 'code_validated' ? 'PASS' : 'BLOCKED');
      if (outcome.status === 'code_validated') made.push(added.id);
    });
  }
  const again = listedVersions();
  if (made.length || again.length) await profReview([...made, ...again]);
}

async function profPublish() {
  if (!VET_APPROVE) { check('PP', 'refused: prof-publish needs confirm_vet_approve=yes; nothing was published', 'BLOCKED'); return; }
  const out = (report.data.profPublish = {});
  let choices = {};
  try { choices = JSON.parse(process.env.QA_PUBLISH_CHOICES || '{}') ?? {}; } catch { choices = {}; }
  // Owner override (chat, 17 Dec 2026): QA_PUBLISH_CHOICES._owner carries the owner's words. A review that is not a PASS is then approved through the
  // platform's own audited override (the server still refuses an open serious clinical finding), and the website sign-off switch is off for this run only.
  const owner = String(choices._owner ?? '').trim();
  const SWITCH = 'writing.model_answer_signoff_required';
  const stored = owner ? (await tunableRows([SWITCH]))[SWITCH]?.storedValue ?? '' : '';
  try {
    if (owner) { await setTunable(SWITCH, 'false'); await sleep(30_000); check('PP0', 'website sign-off switch off for this run', 'INFO'); }
    for (const versionId of listedVersions()) {
      await section(`PP ${versionId}`, async () => {
        await profPublishOne(versionId, (out[versionId] = {}), choices[versionId] ?? {}, owner);
      });
    }
  } finally {
    if (owner) {
      await setTunable(SWITCH, stored);
      const now = (await tunableRows([SWITCH]))[SWITCH]?.effectiveValue;
      check('PP9', `website sign-off switch restored: ${now}`, String(now).toLowerCase() === 'true');
    }
  }
}

async function profPublishOne(versionId, entry, mine, owner) {
      const v = await skillOf(versionId);
      const label = `${v.profession} ${v.skill}`;
      entry.label = label;
      if (['pass', 'pass_with_minor_findings'].includes(v.version.status)) {
        const outcome = await admin.post(`${AICC}/versions/${versionId}/approve`, {});
        check('PP1', `${label}: ${outcome?.version?.status}, override ${outcome?.isOverride}`, outcome?.isOverride === false);
      } else if (owner && ['needs_revision', 'blocked'].includes(v.version.status)) {
        const outcome = await admin.post(`${AICC}/versions/${versionId}/approve`, { overrideReason: owner });
        check('PP1', `${label}: ${outcome?.version?.status}, override ${outcome?.isOverride}`, outcome?.version?.status === 'approved');
      } else if (!['approved', 'staged', 'published'].includes(v.version.status)) {
        check('PP1', `${label}: status ${v.version.status}, not a review PASS; not published`, 'BLOCKED');
        return;
      }
      if (v.skill !== 'speaking') { await publishLetter(label, versionId, entry, mine, OWNER_NOTE); return; }
      const path = `${AICC}/speaking/versions/${versionId}`;
      entry.plan = await admin.get(`${path}/publish-plan`);
      // The gate is read first: a refused version must not leave a draft card behind.
      if (!entry.plan.gatesPass) { check('PP2', `${label}: not published, no card created: ${clip(entry.plan.gateRefusal, 240)}`, 'BLOCKED'); return; }
      if (!entry.plan.cardId) { await admin.post(`${path}/prepare-card`, {}); entry.plan = await admin.get(`${path}/publish-plan`); }
      if ((await admin.get(`${AICC}/versions/${versionId}`)).version?.status === 'approved') await admin.post(`${AICC}/versions/${versionId}/stage`, {});
      const published = await admin.post(`${AICC}/versions/${versionId}/publish`, { targets: [{ kind: 'speaking_card', ref: entry.plan.cardId }] });
      check('PP2', `${label}: ${published?.status}; card ${entry.plan.cardId}`, published?.status === 'published');
}

// prof-card-test: "run:<versionId>" holds the text card test with the candidate lines in QA_PUBLISH_CHOICES[versionId].turns and leaves it open;
// "finish:<testId>" records it as passed only after the transcript in the evidence was read (QA_PUBLISH_CHOICES[testId].notes).
async function profCardTest() {
  const [mode, id] = String(VERSION_ID ?? '').split(':');
  let choices = {};
  try { choices = JSON.parse(process.env.QA_PUBLISH_CHOICES || '{}') ?? {}; } catch { choices = {}; }
  const out = (report.data.profCardTest = {});
  const blockers = (view) => (view?.body?.blockers ?? []).join(' | ') || 'none';
  if (mode === 'run') {
    const turns = choices[id]?.turns ?? [];
    if (!turns.length) { out.card = await admin.get(`${AICC}/versions/${id}`); check('CT0', 'no candidate lines yet: the card was read into the evidence; nothing was done', 'INFO'); return; }
    let view = await admin.post(`${AICC}/speaking/versions/${id}/card-tests`, {});
    for (const line of turns) view = await admin.post(`${AICC}/speaking/card-tests/${view.id}/turn`, { line });
    out.test = view;
    check('CT1', `card test ${view.id} held: ${view.body?.turns?.length ?? 0} lines, cost ${usd(view.body?.costUsd)}; left open until the transcript is read`, 'INFO');
  } else if (mode === 'finish') {
    out.test = await admin.post(`${AICC}/speaking/card-tests/${id}/finish`, { passed: true, notes: choices[id]?.notes ?? OWNER_NOTE });
    check('CT2', `card test ${id}: ${out.test.status}; blockers: ${clip(blockers(out.test), 300)}`, out.test.status === 'passed');
  } else check('CT0', 'version_id must be run:<versionId> or finish:<testId>', 'BLOCKED');
}

// ───────────────────────── owner-fixes (owner answers in chat, 15 Dec 2026; confirm_vet_approve=yes) ─────────────────────────
async function ownerFixes() {
  if (!VET_APPROVE) { check('OF', 'refused: owner-fixes needs confirm_vet_approve=yes; nothing was changed', 'BLOCKED'); return; }
  const out = (report.data.ownerFixes = {});
  await section('OF1', async () => {
    const key = 'ai.rate.live_voice_openai_per_minute_usd';
    out.voiceBefore = (await admin.get('/v1/admin/tunables')).items?.find((t) => t.key === key)?.effectiveValue;
    await admin.put(`/v1/admin/tunables/${encodeURIComponent(key)}`, { value: '0.05' });
    out.voiceAfter = (await admin.get('/v1/admin/tunables')).items?.find((t) => t.key === key)?.effectiveValue;
    check('OF1', `live voice price per minute shown in admin: ${out.voiceBefore} -> ${out.voiceAfter}`, Number(out.voiceAfter) === 0.05);
  });
  await section('OF2', async () => {
    const id = 'rpc-seed-nursing-06';
    const card = await admin.get(`/v1/admin/speaking/role-play-cards/${id}`);
    out.cardBefore = { professionId: card.professionId, candidateRole: card.candidateRole, status: card.status };
    if (card.professionId !== 'medicine' || !/nurse/i.test(String(card.candidateRole))) { check('OF2', `${id}: ${card.professionId} / ${card.candidateRole}; nothing to move`, 'INFO'); return; }
    const updated = await admin.patch(`/v1/admin/speaking/role-play-cards/${id}`, { professionId: 'nursing' });
    out.cardAfter = { professionId: updated?.professionId, candidateRole: updated?.candidateRole, status: updated?.status };
    check('OF2', `${id}: medicine -> ${updated?.professionId}; status ${updated?.status}`, updated?.professionId === 'nursing' && String(updated?.status).toLowerCase() === 'published');
  });
  await section('OF3', async () => {
    // The prompt-cache probe sends a short prompt with the stored key and writes only its own result (the capability probe would overwrite what routing reads).
    const probe = await admin.post('/v1/admin/ai/providers/gemini-text/probe-prompt-cache', { model: 'gemini-3.5-flash' });
    out.gemini = probe;
    const calls = probe.calls ?? [];
    check('OF3', `Gemini fallback answers: ${probe.model}, ${calls.filter((c) => c.accepted).length}/${calls.length} call(s) accepted, ${calls.map((c) => `${c.latencyMs} ms`).join(', ') || 'no call'}; ${clip(probe.summary, 160)}`, calls.some((c) => c.accepted));
  });
}

// task-access (owner's acceptance brief of 15 Dec 2026, "student access"): a disposable learner of the task's own profession opens each
// newly published task. No submission, no credit, no model call; the learner is purged with the others.
async function taskAccess() {
  const out = (report.data.taskAccess = {});
  for (const versionId of String(VERSION_ID ?? '').split('+').filter(Boolean)) {
    await section(`TA ${versionId.slice(0, 8)}`, async () => {
      const plan = await admin.get(`${AICC}/writing/versions/${versionId}/publish-plan`);
      const profession = String(plan.profession ?? '').toLowerCase();
      const learner = await qaLearner(`access-${profession}`, profession);
      const list = await learner.call('GET', '/v1/writing/scenarios?pageSize=100');
      const view = await learner.call('GET', `/v1/writing/scenarios/${plan.scenarioId}`);
      const model = await admin.get(`/v1/admin/writing/tasks/${plan.scenarioId}/model-answer`);
      const lines = answerLines(model?.modelAnswerText ?? model?.text ?? model?.answer?.modelAnswerText ?? '');
      const shown = lines.filter((l) => holdsLine(flatText(JSON.stringify(view.json ?? {})), l)).length;
      const listed = JSON.stringify(list.json ?? {}).includes(plan.scenarioId);
      out[versionId] = { profession, taskId: plan.scenarioId, list: list.status, listed, view: view.status, answerSentences: lines.length, shown };
      check('TA1', `${profession}: the new task is in the learner's list: ${listed} (HTTP ${list.status}); opens HTTP ${view.status}; Model Answer sentences shown before submission: ${shown} of ${lines.length}`,
        listed && view.ok && lines.length > 0 && shown === 0);
    });
  }
  // The Speaking drill once returned a made-up score: a saved recording must now come back unscored.
  await section('DS1', async () => {
    const learner = learners.at(-1);
    if (!learner) return;
    const list = await learner.call('GET', '/v1/speaking/drills');
    const drill = list.json?.items?.[0];
    if (!drill) { check('DS1', `no published drill is listed (HTTP ${list.status})`, 'BLOCKED'); return; }
    const started = await learner.call('POST', `/v1/speaking/drills/${encodeURIComponent(drill.drillId)}/attempts`, { source: 'ManualBrowse' });
    const attemptId = started.json?.attemptId;
    const form = new FormData();
    form.append('audio', new Blob([new Uint8Array(2048)], { type: 'audio/webm' }), 'drill.webm');
    const { 'Content-Type': _json, ...headers } = learner.call.headers;
    const upload = await fetch(`${API_URL}/v1/speaking/drills/attempts/${attemptId}/recordings`, { method: 'POST', headers, body: form, signal: AbortSignal.timeout(60_000) });
    const closed = await learner.call('POST', `/v1/speaking/drills/attempts/${attemptId}/score`);
    const comments = closed.json?.specificComments?.length;
    out.drill = { start: started.status, upload: upload.status, close: closed.status, score: closed.json?.score ?? null, comments };
    check('DS1', `speaking drill: start ${started.status}, upload ${upload.status}, close ${closed.status}; score ${JSON.stringify(closed.json?.score ?? null)}, ${comments ?? '-'} comment(s)`,
      upload.ok && closed.ok && closed.json?.score == null && comments === 0);
  });
}

// ───────────────────────── Speaking Library release and Writing release (owner engineering handoff, 19 Dec 2026) ─────────────────────────
// library-inventory is read only: the whole Speaking Library release list reconciled by stable asset id and current version (with the mock cards the
// release keeps out), the Writing release list, recorded live-route audio coverage and mock sets. Only ids, statuses, counts and costs are logged;
// titles and wording stay in the encrypted evidence.
// speaking-library-release / writing-release-demo preview only unless confirm_vet_approve=yes; then they release existing eligible content
// (no regeneration, no paid review/test, no model call), verify a disposable learner of the right profession and category sees only the
// candidate card or task, prove single/mixed-batch/retry safety and audit/withdraw/rollback. They never override a blocker and never touch a mock set.
const SP_LIB = `${AICC}/speaking/library`;
const WR_RELEASE = `${AICC}/writing/release`;
const SPEAKING_LIBRARY_TARGETS = [/unexpected soreness after a new denture/i, /explaining referral for root canal assessment/i];
const CANDIDATE_CARD_KEYS = ['allowedNotes', 'appliesToAllProfessions', 'background', 'cardId', 'candidateRole', 'criteriaFocus', 'disclaimer', 'interlocutorRole', 'patientAge', 'patientName', 'prepTimeSeconds', 'primaryCategory', 'professionId', 'rolePlayTimeSeconds', 'scenarioTitle', 'secondaryTags', 'setting', 'tasks'];
const WR_TASK_KEYS = ['active', 'caseNotesStructured', 'createdAt', 'difficulty', 'fixedInstructions', 'id', 'isDiagnostic', 'letterType', 'profession', 'readingTimeSeconds', 'simulationModes', 'status', 'stimulusPdfDownloadPath', 'stimulusPdfMediaAssetId', 'subDiscipline', 'taskPromptMarkdown', 'title', 'todayDate', 'topics', 'updatedAt', 'wordGuideMax', 'wordGuideMin', 'writerRole', 'writingTimeSeconds'];

const blockerCodes = (item) => (item?.blockers ?? []).map((b) => b.code);
const slugOfProfession = (name) => String(name ?? '').trim().toLowerCase().replace(/&/g, ' and ').replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');

function privateStringsFromScenario(content) {
  const pubRaw = flat(JSON.stringify({
    background: content?.candidateCard?.background ?? content?.candidateBackground ?? '',
    tasks: content?.candidateCard?.tasks ?? content?.tasks ?? '',
    title: content?.title ?? '',
  }));
  const out = [];
  for (const f of content?.hiddenFacts ?? []) if (typeof f?.fact === 'string') out.push(flat(f.fact));
  for (const p of content?.interlocutorCard?.prompts ?? []) if (typeof p?.text === 'string') out.push(flat(p.text));
  const persona = content?.persona ?? {};
  for (const k of ['openingLine', 'expectedProgress', 'ending', 'safetyNet', 'communicationStyle', 'healthLiteracy', 'emotionalStance']) {
    if (typeof persona[k] === 'string') out.push(flat(persona[k]));
  }
  if (typeof content?.interlocutorCard?.background === 'string') out.push(flat(content.interlocutorCard.background));
  return [...new Set(out.filter((n) => n.length >= 24 && !pubRaw.includes(n)))];
}

async function learnerBinary(learner, path) {
  let renewed = false;
  for (let attempt = 0; ; attempt += 1) {
    const res = await fetch(`${API_URL}${path}`, { headers: { ...learner.call.headers }, signal: AbortSignal.timeout(120_000) });
    if (res.status === 401 && !renewed) { renewed = true; await (learner.call.renew ?? learner.call.signIn)(); continue; }
    return { ok: res.ok, status: res.status, bytes: Buffer.from(await res.arrayBuffer()), contentType: res.headers.get('content-type') ?? '' };
  }
}

async function libraryInventory() {
  const out = (report.data.libraryInventory = {});
  await section('Speaking Library inventory', async () => {
    const sp = await admin.get(`${SP_LIB}/inventory?includeExcluded=true`);
    out.speaking = sp;
    const lib = sp.items.filter((i) => i.channel === 'library');
    const mock = sp.items.filter((i) => i.channel === 'mock');
    const legacy = sp.items.filter((i) => i.channel === 'legacy');
    const dates = lib.map((i) => String(i.assetCreatedAt ?? i.updatedAt).slice(0, 10)).sort();
    const codes = {};
    for (const i of lib) for (const b of i.blockers ?? []) codes[b.code] = (codes[b.code] ?? 0) + 1;
    out.speakingBlockerCodes = codes;
    out.speakingChannels = { library: lib.length, mock: mock.length, legacy: legacy.length, excludedMock: sp.excludedMock, excludedLegacy: sp.excludedLegacy };
    check('LI1', `Speaking Factory Library list: ${sp.total} Library card(s) reconciled by asset id and exact version (${lib.length} library channel, ${mock.length} mock excluded, ${legacy.length} older Factory cards outside the Library set; created ${dates[0] ?? '-'}..${dates.at(-1) ?? '-'}), eligible ${sp.eligible}, published ${sp.published}, held ${sp.held}; blocker codes ${JSON.stringify(codes)}`,
      lib.length === sp.total && sp.total > 0 && lib.every((i) => i.channel === 'library'));
    for (const c of sp.counts) say(`    ${c.profession || '-'} / ${c.category}: total ${c.total}, eligible ${c.eligible}, published ${c.published}, held ${c.held}`);
    const signals = {};
    for (const i of [...mock, ...legacy]) for (const s of i.mockSignals ?? []) signals[s] = (signals[s] ?? 0) + 1;
    if (mock.length || legacy.length) say(`    mock exclusion signals: ${JSON.stringify(signals)}`);
    const targets = SPEAKING_LIBRARY_TARGETS.map((re) => sp.items.find((i) => re.test(i.title ?? ''))).filter(Boolean);
    out.speakingTargets = targets;
    targets.forEach((t, idx) => check(`LI2-${idx + 1}`, `Dentistry target ${idx + 1}: asset ${t.assetId} version ${t.versionId} v${t.versionNumber} status ${t.versionStatus}; channel ${t.channel}; stage ${t.stage}; eligible ${t.eligible}; blockers [${blockerCodes(t).join(',') || 'none'}]; profession ${t.profession}; category ${t.category}; dialogueTestRequired ${t.dialogueTestRequired}; textTestPassed ${t.textTestPassed}; review ${t.reviewResult ?? t.reviewStatus ?? 'none'}${t.reviewDegraded ? '/degraded' : ''}; audio covered ${t.audioCovered}; exposure ${t.exposureOk}`, t.eligible || t.stage === 'published' ? 'PASS' : 'INFO'));
    if (targets.length < 2) check('LI2', `expected both Dentistry target cards in the Speaking inventory; found ${targets.length}`, 'BLOCKED');
    const coverage = await adminTry(`${AICC}/speaking/live-coverage`);
    if (coverage && !coverage.error) {
      const samples = (coverage.professions ?? []).flatMap((p) => p.samples ?? []);
      const est = samples.reduce((sum, s) => sum + (Number(s.estimatedCostUsd) || 0), 0);
      out.coverage = { route: coverage.route, required: coverage.required, needed: coverage.needed, professions: (coverage.professions ?? []).map((p) => ({ profession: p.profession, needed: p.needed, have: p.have, satisfied: p.satisfied })), samples: samples.length, estimatedCostUsd: Number(est.toFixed(4)) };
      check('LI3', `saved live-route audio checks: ${samples.length}; covered professions ${(coverage.professions ?? []).filter((p) => p.satisfied).length}/${(coverage.professions ?? []).length}; recorded estimated cost USD ${est.toFixed(4)} on route ${coverage.route}`, 'INFO');
    }
    const sets = await adminTry('/v1/admin/speaking/mock-sets');
    const mockSets = Array.isArray(sets) ? sets : sets?.mockSets ?? [];
    out.mockSets = { count: mockSets.length, ids: mockSets.map((m) => m.mockSetId ?? m.id) };
    check('LI4', `Speaking mock sets on record: ${mockSets.length} (the Library release never edits or places into any mock set)`, 'INFO');
    const bulk = await adminTry(`${AICC}/bulk?skill=speaking&take=50`);
    const summaries = Array.isArray(bulk) ? bulk : bulk?.items ?? [];
    const batches = [];
    for (const s of summaries) {
      const detail = await adminTry(`${AICC}/bulk/${s.id}`);
      if (detail && !detail.error) batches.push(detail);
    }
    const rows = batches.flatMap((b) => b.items ?? []);
    const batchAssetIds = new Set(rows.map((i) => i.assetId).filter(Boolean));
    const inLibrary = new Set(lib.map((i) => i.assetId));
    out.bulkBatches = {
      count: batches.length, rows: rows.length, distinctAssets: batchAssetIds.size,
      matchingLibraryAssets: [...batchAssetIds].filter((id) => inLibrary.has(id)).length,
      batches: batches.map((b) => ({ id: b.id, rows: (b.items ?? []).length, createdAt: b.createdAt, updatedAt: b.updatedAt })),
    };
    check('LI6', `Speaking bulk batches on record: ${batches.length} batch(es), ${rows.length} row(s), ${batchAssetIds.size} distinct asset id(s), ${out.bulkBatches.matchingLibraryAssets} matching the ${lib.length}-card Library source; the Library release reconciles by stable asset id and exact version, not by batch rows`, lib.length > 0);
  });
  await section('Writing release inventory', async () => {
    const wr = await admin.get(`${WR_RELEASE}/inventory`);
    out.writing = wr;
    const codes = {};
    for (const i of wr.items) for (const b of i.blockers ?? []) codes[b.code] = (codes[b.code] ?? 0) + 1;
    out.writingBlockerCodes = codes;
    check('LI5', `Writing Factory: ${wr.total} task(s), eligible ${wr.eligible}, published ${wr.published}, held ${wr.held}; blocker codes ${JSON.stringify(codes)}`, wr.total > 0 ? 'INFO' : 'FAIL');
    for (const c of wr.counts) say(`    ${c.profession || '-'} / ${c.letterType || '-'}: total ${c.total}, eligible ${c.eligible}, published ${c.published}, held ${c.held}`);
    for (const i of wr.items) {
      say(`    task ${i.assetId} v${i.versionNumber} (${i.versionId.slice(0, 12)}): ${i.profession || '-'} / ${i.letterType || '-'} / ${i.stage}; modes C=${i.computerAvailable ? 1 : 0} P=${i.paperAvailable ? 1 : 0}; blockers [${blockerCodes(i).join(',') || 'none'}]; material ${i.findings.materialBlockers}, wording ${i.findings.wordingSuggestions}; stimulus ${i.stimulusPdfPages}p ${i.stimulusPdfReady ? 'ready' : 'held'}; review ${i.reviewResult ?? i.reviewRunStatus ?? 'none'}${i.reviewDegraded ? '/degraded' : ''}; signoff ${i.signOffState}`);
    }
  });
}

async function speakingLibraryRelease() {
  const out = (report.data.speakingLibraryRelease = {});
  const before = await admin.get(`${SP_LIB}/inventory`);
  const targets = SPEAKING_LIBRARY_TARGETS.map((re) => before.items.find((i) => re.test(i.title ?? ''))).filter(Boolean);
  out.targetsBefore = targets;
  const targetSel = targets.map((i) => ({ assetId: i.assetId, versionId: i.versionId }));
  if (targetSel.length) {
    const preview = await admin.post(`${SP_LIB}/preview`, { items: targetSel });
    out.targetPreview = preview;
    preview.items.forEach((i, idx) => check(`SLR1-${idx + 1}`, `Dentistry target ${idx + 1} (asset ${i.assetId} v${i.versionNumber}, ${i.profession} / ${i.category}): stage ${i.stage}, eligible ${i.eligible}, blockers [${blockerCodes(i).join(',') || 'none'}], dialogueTestRequired ${i.dialogueTestRequired} (${i.dialogueTestReasons.length}), review ${i.reviewResult ?? i.reviewStatus ?? 'none'}`,
      i.eligible || i.stage === 'published' ? 'PASS' : 'BLOCKED'));
  } else check('SLR1', 'both Dentistry target cards were not found by stable id in the Library inventory', 'BLOCKED');
  if (!VET_APPROVE) { check('SLR-gate', 'preview only: releasing Library cards needs confirm_vet_approve=yes; nothing was changed', 'INFO'); return; }
  if (!targetSel.length) return;

  const mockSetsBeforeResp = await adminTry('/v1/admin/speaking/mock-sets');
  const mockSetsBefore = Array.isArray(mockSetsBeforeResp) ? mockSetsBeforeResp : mockSetsBeforeResp?.mockSets ?? [];
  const both = await admin.post(`${SP_LIB}/publish`, { items: targetSel, confirmed: true });
  out.targetsPublish = both;
  check('SLR2', `both Dentistry v9 target cards: ${both.message}; per-card ${both.results.map((r) => `${r.assetId.slice(0, 8)}:${r.ok ? (r.alreadyPublished ? 'already-published' : 'published') : 'held'}:${blockerCodes(r).join(',') || 'none'}`).join(' | ')}`,
    both.results.length === 2 && both.results.every((r) => r.ok) ? 'PASS' : 'FAIL');

  const after = await admin.get(`${SP_LIB}/inventory`);
  out.inventoryAfterTargets = after;
  const publishedTargets = targets.map((t) => after.items.find((i) => i.assetId === t.assetId && i.versionId === t.versionId)).filter((i) => i && i.stage === 'published');
  for (const t of targets) {
    const now = after.items.find((i) => i.assetId === t.assetId && i.versionId === t.versionId);
    check(`SLR3-${t.assetId.slice(0, 8)}`, `asset ${t.assetId} v${t.versionNumber}: now ${now?.stage}, linked card ${now?.linkedCardId?.slice(0, 12) ?? 'none'} (${now?.linkedCardStatus ?? '-'}), category ${now?.category}`, now?.stage === 'published' && Boolean(now?.linkedCardId));
  }

  let dentistry = null;
  try { dentistry = await qaLearner('sp-lib-dentistry', 'dentistry'); } catch (e) { check('SLR4', `disposable Dentistry learner failed: ${message(e)}`, 'BLOCKED'); }
  if (dentistry) {
    for (const item of publishedTargets) {
      const cardId = item.linkedCardId;
      const list = await dentistry.call('GET', `/v1/speaking/role-play-cards?primaryCategory=${encodeURIComponent(item.category)}`);
      const cards = list.json?.rolePlayCards ?? [];
      const found = cards.find((c) => c.cardId === cardId);
      check(`SLR4-${item.assetId.slice(0, 8)}`, `Dentistry learner (category ${item.category}): card ${cardId?.slice(0, 12)} listed ${Boolean(found)}, profession ${found?.professionId ?? '-'}, category ${found?.primaryCategory ?? '-'} (HTTP ${list.status})`,
        Boolean(found) && found.professionId === 'dentistry' && found.primaryCategory === item.category);
      if (!found) continue;
      const detail = await dentistry.call('GET', `/v1/speaking/role-play-cards/${encodeURIComponent(cardId)}`);
      const keys = Object.keys(detail.json ?? {}).sort();
      const extra = keys.filter((k) => !CANDIDATE_CARD_KEYS.includes(k));
      const { content } = await versionContent(item.versionId);
      const needles = privateStringsFromScenario(content);
      const body = flat(JSON.stringify(detail.json ?? {}));
      const leaked = needles.filter((n) => body.includes(n));
      (out.leakChecks ??= []).push({ cardId, keys, needles: needles.length, leaked });
      check(`SLR5-${item.assetId.slice(0, 8)}`, `candidate card detail ${cardId?.slice(0, 12)}: HTTP ${detail.status}; ${keys.length} fields, extra [${extra.join(',') || 'none'}]; ${needles.length} hidden persona/script strings checked, leaked ${leaked.length}`,
        detail.ok && extra.length === 0 && leaked.length === 0);
    }
  }
  let pharmacy = null;
  try { pharmacy = await qaLearner('sp-lib-pharmacy', 'pharmacy'); } catch (e) { check('SLR6', `disposable Pharmacy learner failed: ${message(e)}`, 'BLOCKED'); }
  if (pharmacy && publishedTargets[0]?.linkedCardId) {
    const other = await pharmacy.call('GET', `/v1/speaking/role-play-cards/${encodeURIComponent(publishedTargets[0].linkedCardId)}`);
    const otherList = await pharmacy.call('GET', '/v1/speaking/role-play-cards');
    const listed = (otherList.json?.rolePlayCards ?? []).some((c) => c.cardId === publishedTargets[0].linkedCardId);
    check('SLR6', `a Pharmacy learner cannot open or list a Dentistry released card: detail HTTP ${other.status}, listed ${listed}`, other.status === 404 && !listed);
  }

  const mockSetsAfterResp = await adminTry('/v1/admin/speaking/mock-sets');
  const mockSetsAfter = Array.isArray(mockSetsAfterResp) ? mockSetsAfterResp : mockSetsAfterResp?.mockSets ?? [];
  out.mockSets = { before: mockSetsBefore.length, after: mockSetsAfter.length };
  check('SLR7', `mock sets count ${mockSetsBefore.length} -> ${mockSetsAfter.length}; the Library release touched none`, mockSetsBefore.length === mockSetsAfter.length);
  for (const item of publishedTargets) {
    const card = await adminTry(`/v1/admin/speaking/role-play-cards/${item.linkedCardId}`);
    const contentId = card?.contentItemId ?? null;
    const inMock = contentId ? mockSetsAfter.some((m) => m.rolePlay1?.contentId === contentId || m.rolePlay2?.contentId === contentId) : false;
    const assetDetail = await adminTry(`${AICC}/assets/${item.assetId}`);
    const pubs = (assetDetail?.publications ?? []).filter((p) => p.assetVersionId === item.versionId && p.status === 'published');
    const kinds = [...new Set(pubs.map((p) => p.targetKind))];
    check(`SLR7-${item.assetId.slice(0, 8)}`, `asset ${item.assetId} publications: ${pubs.length} (${kinds.join(',') || 'none'}); in mock set ${inMock}`, pubs.length > 0 && kinds.length === 1 && kinds[0] === 'speaking_card' && !inMock);
  }
  for (const item of publishedTargets) {
    const h = await adminTry(`${SP_LIB}/versions/${item.versionId}/history`);
    const actions = (h?.items ?? []).map((x) => x.action);
    (out.histories ??= {})[item.versionId] = h;
    check(`SLR8-${item.assetId.slice(0, 8)}`, `audit trail of version ${item.versionId.slice(0, 12)}: ${actions.length} event(s); library publish ${actions.includes('speaking.library_published')}, approval ${actions.includes('version.approved')}`,
      actions.includes('speaking.library_published') && actions.includes('version.approved'));
  }

  // One eligible single card
  const single = after.items.find((i) => i.channel === 'library' && i.stage === 'eligible');
  out.single = single;
  if (single) {
    const singleSel = [{ assetId: single.assetId, versionId: single.versionId }];
    const pv = await admin.post(`${SP_LIB}/preview`, { items: singleSel });
    out.singlePreview = pv;
    const pvItem = pv.items[0];
    check('SLR9', `single eligible card asset ${single.assetId} (${single.profession} / ${single.category}, v${single.versionNumber}): preview stage ${pvItem?.stage}, blockers [${blockerCodes(pvItem).join(',') || 'none'}]`, pvItem?.stage === 'eligible');
    const singlePub = await admin.post(`${SP_LIB}/publish`, { items: singleSel, confirmed: true });
    out.singlePublish = singlePub;
    const sr = singlePub.results[0];
    check('SLR10', `single card release asset ${single.assetId}: ok ${sr?.ok}, alreadyPublished ${sr?.alreadyPublished}, card ${sr?.cardId?.slice(0, 12) ?? '-'}; ${singlePub.message}`, sr?.ok === true);
    const repeat = await admin.post(`${SP_LIB}/publish`, { items: singleSel, confirmed: true });
    out.singleRepeat = repeat;
    const rr = repeat.results[0];
    check('SLR11', `repeat release of asset ${single.assetId}: ok ${rr?.ok}, alreadyPublished ${rr?.alreadyPublished}, same card ${Boolean(rr?.cardId && rr?.cardId === sr?.cardId)}`, rr?.ok === true && rr?.alreadyPublished === true && rr?.cardId === sr?.cardId);
    const assetAfter = await adminTry(`${AICC}/assets/${single.assetId}`);
    const pubRows = (assetAfter?.publications ?? []).filter((p) => p.assetVersionId === single.versionId && p.status === 'published' && p.targetKind === 'speaking_card');
    check('SLR12', `repeat created no duplicate: published speaking_card rows for version ${single.versionId.slice(0, 12)} = ${pubRows.length}`, pubRows.length === 1);
    if (!sr?.alreadyPublished) {
      const unpub = await admin.post(`${AICC}/versions/${single.versionId}/unpublish`, { confirmedWhereUsed: true, reason: 'QA acceptance check: per-card withdraw and rollback of a Library card.' });
      check('SLR13', `per-card withdraw of asset ${single.assetId}: status ${unpub?.status}`, unpub?.status === 'unpublished');
      let singleLearner = null;
      try { singleLearner = await qaLearner(`sp-lib-${single.professionSlug || 'single'}`, single.professionSlug || 'medicine'); } catch (e) { check('SLR13-learner', `disposable learner failed: ${message(e)}`, 'BLOCKED'); }
      if (singleLearner) {
        const hiddenList = await singleLearner.call('GET', '/v1/speaking/role-play-cards');
        const stillListed = (hiddenList.json?.rolePlayCards ?? []).some((c) => c.cardId === sr.cardId);
        check('SLR13-learner', `withdrawn card hidden from the ${single.professionSlug} learner list: HTTP ${hiddenList.status}, listed ${stillListed} (the direct archived-card link stays resolvable by the platform's in-progress-session rule)`, hiddenList.ok && !stillListed);
      }
      const restored = await admin.post(`${AICC}/assets/${single.assetId}/rollback`, { targetVersionId: single.versionId, confirmedWhereUsed: true, reason: 'QA acceptance check: restore the withdrawn Library card.' });
      check('SLR14', `rollback restored asset ${single.assetId}: status ${restored?.status}`, restored?.status === 'published');
      if (singleLearner) {
        const d = await singleLearner.call('GET', `/v1/speaking/role-play-cards/${encodeURIComponent(sr.cardId)}`);
        check('SLR15-learner', `restored card ${sr.cardId?.slice(0, 12)} visible to a ${single.professionSlug} learner: HTTP ${d.status}, category ${d.json?.primaryCategory ?? '-'}`, d.ok && d.json?.primaryCategory === single.category && d.json?.professionId === single.professionSlug);
      }
    }
  } else check('SLR9', 'no second eligible Library card was available for the single-card demonstration', 'BLOCKED');

  // Mixed batch: one clean eligible item + one held blocked item
  const fresh = await admin.get(`${SP_LIB}/inventory`);
  const clean2 = fresh.items.find((i) => i.channel === 'library' && i.stage === 'eligible');
  const held = fresh.items.find((i) => i.channel === 'library' && !i.eligible && i.stage === 'held' && i.blockers.length > 0);
  out.mixedSelection = { clean: clean2 ?? null, held: held ?? null };
  if (clean2 && held) {
    const mixedSel = [{ assetId: clean2.assetId, versionId: clean2.versionId }, { assetId: held.assetId, versionId: held.versionId }];
    const pv = await admin.post(`${SP_LIB}/preview`, { items: mixedSel });
    out.mixedPreview = pv;
    const cleanPv = pv.items.find((i) => i.assetId === clean2.assetId);
    const heldPv = pv.items.find((i) => i.assetId === held.assetId);
    check('SLR16', `mixed batch preview: ${pv.eligible} eligible, ${pv.held} held; clean asset ${clean2.assetId} ${cleanPv?.stage}, blocked asset ${held.assetId} ${heldPv?.stage} [${blockerCodes(heldPv).join(',')}]`,
      cleanPv?.stage === 'eligible' && heldPv?.stage === 'held' && blockerCodes(heldPv).length > 0);
    const mixed = await admin.post(`${SP_LIB}/publish`, { items: mixedSel, confirmed: true });
    out.mixedPublish = mixed;
    const cleanRes = mixed.results.find((r) => r.assetId === clean2.assetId);
    const heldRes = mixed.results.find((r) => r.assetId === held.assetId);
    check('SLR17', `mixed batch release: clean asset ${clean2.assetId} ${cleanRes?.ok ? (cleanRes.alreadyPublished ? 'already-published' : 'published') : 'held'}; blocked asset ${held.assetId} held ${heldRes?.ok === false} [${blockerCodes(heldRes).join(',')}]`,
      cleanRes?.ok === true && heldRes?.ok === false && blockerCodes(heldRes).length > 0);
    const afterMixed = await admin.get(`${SP_LIB}/inventory`);
    const heldNow = afterMixed.items.find((i) => i.assetId === held.assetId && i.versionId === held.versionId);
    const cleanNow = afterMixed.items.find((i) => i.assetId === clean2.assetId && i.versionId === clean2.versionId);
    check('SLR18', `after mixed batch: clean asset ${clean2.assetId} ${cleanNow?.stage}; blocked asset ${held.assetId} still ${heldNow?.stage} (${heldNow?.versionStatus})`, cleanNow?.stage === 'published' && heldNow?.stage !== 'published' && !['approved', 'staged'].includes(String(heldNow?.versionStatus)));
  } else check('SLR16', `mixed batch needs an eligible card (${Boolean(clean2)}) and a held card (${Boolean(held)})`, 'BLOCKED');

  // Every published Library card has its own release audit entry; a repeat release of an older published card records any entry
  // missing from the earlier build (never a duplicate card or publication).
  const publishedBefore = (await admin.get(`${SP_LIB}/inventory`)).items.filter((i) => i.stage === 'published');
  let backfilled = 0;
  for (const p of publishedBefore) {
    const h0 = await adminTry(`${SP_LIB}/versions/${p.versionId}/history`);
    if (!(h0?.items ?? []).some((x) => x.action === 'speaking.library_published')) {
      const retry = await admin.post(`${SP_LIB}/publish`, { items: [{ assetId: p.assetId, versionId: p.versionId }], confirmed: true });
      if (retry.results?.[0]?.ok && retry.results[0].alreadyPublished) backfilled += 1;
    }
  }
  const publishedAfter = (await admin.get(`${SP_LIB}/inventory`)).items.filter((i) => i.stage === 'published');
  const missingAudit = [];
  for (const p of publishedAfter) {
    const h = await adminTry(`${SP_LIB}/versions/${p.versionId}/history`);
    if (!(h?.items ?? []).some((x) => x.action === 'speaking.library_published')) missingAudit.push(p.assetId);
  }
  out.publishedAudit = { published: publishedAfter.length, backfilled, missing: missingAudit.length };
  check('SLR20', `every published Library card carries its per-card release audit entry: ${publishedAfter.length} published, ${backfilled} earlier card(s) recorded on safe repeat, ${missingAudit.length} missing`, publishedAfter.length >= 4 && missingAudit.length === 0);

  const cov = await adminTry(`${AICC}/speaking/live-coverage`);
  const samples = (cov?.professions ?? []).flatMap((p) => p.samples ?? []);
  out.costs = {
    libraryItemsRecordedCostUsd: Number(after.items.filter((i) => i.channel === 'library').reduce((s, i) => s + Number(i.spentUsd || 0), 0).toFixed(4)),
    coverageChecks: samples.length,
    coverageEstimatedCostUsd: Number(samples.reduce((s, x) => s + Number(x.estimatedCostUsd || 0), 0).toFixed(4)),
  };
  check('SLR19', `recorded costs (estimates, no new model call in this phase): Library items ledger USD ${out.costs.libraryItemsRecordedCostUsd}; ${out.costs.coverageChecks} saved live-route audio checks estimated USD ${out.costs.coverageEstimatedCostUsd}`, 'INFO');
}

async function writingReleaseDemo() {
  const out = (report.data.writingReleaseDemo = {});
  const before = await admin.get(`${WR_RELEASE}/inventory`);
  out.before = before;
  const eligible = before.items.filter((i) => i.eligible);
  const alliedEligible = eligible.find((i) => /dentistry|occupational|physiotherapy|dietetics|pharmacy|podiatry|radiography|optometry|speech.?pathology|veterinary/i.test(String(i.profession ?? '')) && !i.paperAvailable && !i.paperEligibleProfession);
  const single = alliedEligible ?? eligible[0] ?? null;
  out.singleSelected = single;
  if (!single) { check('WRR0', 'no eligible Writing Factory task exists for a clean release; nothing was published', 'BLOCKED'); return; }
  const sel = [{ assetId: single.assetId, versionId: single.versionId }];
  const pv = await admin.post(`${WR_RELEASE}/preview`, { items: sel });
  out.singlePreview = pv;
  const pvi = pv.items[0];
  const modesOk = single.paperEligibleProfession ? true : (pvi.computerAvailable === true && pvi.paperAvailable === false);
  check('WRR1', `preview clean task asset ${single.assetId} v${single.versionNumber}: ${single.profession} / ${single.letterType} (${single.letterTypeLabel}), stage ${pvi.stage}, modes computer=${pvi.computerAvailable} paper=${pvi.paperAvailable} (profession Paper-eligible ${pvi.paperEligibleProfession}), stimulus ${pvi.stimulusPdfPages} page(s) ${pvi.stimulusPdfReady ? 'ready' : 'held'}, material blockers ${pvi.materialBlockers.length}, wording suggestions ${pvi.wordingSuggestions.length}, blockers [${blockerCodes(pvi).join(',') || 'none'}]`,
    pvi.stage === 'eligible' && modesOk && pvi.stimulusPdfPages >= 1 && pvi.stimulusPdfPages <= 2 && pvi.stimulusPdfReady);
  if (!VET_APPROVE) { check('WRR-gate', 'preview only: releasing to Writing Practice needs confirm_vet_approve=yes; nothing was changed', 'INFO'); return; }
  if (pvi.stage !== 'eligible') { check('WRR2', `single task asset ${single.assetId} is ${pvi.stage}, not eligible; nothing published`, 'BLOCKED'); return; }

  const pub = await admin.post(`${WR_RELEASE}/publish`, { items: sel, confirmed: true });
  out.singlePublish = pub;
  const pr = pub.results[0];
  check('WRR2', `single clean task released asset ${single.assetId} (${single.profession} / ${single.letterType}): ok ${pr?.ok}, alreadyPublished ${pr?.alreadyPublished}, scenario ${pr?.scenarioId ?? '-'}; ${pub.message}`, pr?.ok === true && Boolean(pr?.scenarioId));
  if (!pr?.ok) return;
  const scenarioId = pr.scenarioId;
  const plan = await admin.get(`${AICC}/writing/versions/${single.versionId}/publish-plan`);
  out.planAfter = plan;
  check('WRR3', `published exact version: status ${plan.versionStatus}, learner task ${plan.scenarioId} (${plan.taskStatus}), letter type ${plan.letterType}, modes ${plan.simulationModes}, Model Answer ${plan.modelAnswerStatus} candidate-visible ${plan.modelAnswerVisible}, stimulus attached ${plan.stimulusPdfAttached}`,
    plan.versionStatus === 'published' && plan.taskStatus === 'published' && plan.scenarioId === scenarioId && plan.modelAnswerStatus === 'Ready' && plan.modelAnswerVisible === true);
  const asset = await admin.get(`${AICC}/assets/${single.assetId}`);
  const approvals = (asset.approvals ?? []).filter((a) => a.assetVersionId === single.versionId);
  out.approvals = approvals.map((a) => a.decision);
  check('WRR4', `approval decisions for version ${single.versionId.slice(0, 12)}: [${out.approvals.join(',')}] (never an override)`, approvals.length > 0 && approvals.every((a) => a.decision !== 'override'));
  const audit = await adminTry(`${AICC}/audit?entityId=${single.versionId}&take=100`);
  const actions = (audit?.items ?? []).map((x) => x.action);
  out.auditActions = actions;
  check('WRR5', `audit history of version: ${actions.length} event(s); clean approval ${actions.includes('version.approved')}, no override ${!actions.includes('version.override_approved')}, task prepared ${actions.includes('writing.task_prepared')}, release recorded ${actions.includes('writing.library_published')}, published ${actions.includes('version.published')}`,
    actions.includes('version.approved') && !actions.includes('version.override_approved') && actions.includes('writing.task_prepared') && actions.includes('writing.library_published') && actions.includes('version.published'));

  const professionSlug = slugOfProfession(single.profession);
  let learner = null;
  try { learner = await qaLearner(`wr-release-${professionSlug}`, professionSlug); } catch (e) { check('WRR6', `disposable ${professionSlug} learner failed: ${message(e)}`, 'BLOCKED'); }
  if (learner) {
    const comp = await learner.call('GET', '/v1/writing/scenarios?pageSize=100&mode=computer');
    const paperList = await learner.call('GET', '/v1/writing/scenarios?pageSize=100&mode=paper');
    const compIds = (comp.json?.items ?? []).map((x) => x.id);
    const paperIds = (paperList.json?.items ?? []).map((x) => x.id);
    const inComputer = compIds.includes(scenarioId);
    const inPaper = paperIds.includes(scenarioId);
    const expectPaper = single.paperAvailable === true;
    check('WRR6', `${professionSlug} learner: task ${scenarioId} in Computer list ${inComputer}, in Paper list ${inPaper} (expected ${expectPaper}); list HTTP ${comp.status}/${paperList.status}, total ${comp.json?.total ?? '-'}`,
      comp.status === 200 && paperList.status === 200 && inComputer && inPaper === expectPaper);
    const view = await learner.call('GET', `/v1/writing/scenarios/${scenarioId}`);
    const answer = await adminTry(`/v1/admin/writing/tasks/${scenarioId}/model-answer`);
    const modelLines = answerLines(answer?.modelAnswerText ?? answer?.text ?? answer?.answer?.modelAnswerText ?? '');
    const viewText = flatText(JSON.stringify(view.json ?? {}));
    const shownLines = modelLines.filter((l) => viewText.includes(l)).length;
    const answerFields = /"modelanswer"|"answertext"|"expectedpurpose"|"expectedaction"/i.test(JSON.stringify(view.json ?? {}));
    const viewKeys = Object.keys(view.json ?? {});
    const extraKeys = viewKeys.filter((k) => !WR_TASK_KEYS.includes(k));
    out.learnerView = { status: view.status, keys: viewKeys.sort(), extraKeys, modelLines: modelLines.length, shownLines, answerFields, stimulusPath: view.json?.stimulusPdfDownloadPath ?? null };
    check('WRR7', `candidate task opens HTTP ${view.status}; keys ${viewKeys.length} (unexpected [${extraKeys.join(',') || 'none'}]); Model Answer sentences shown before submission ${shownLines}/${modelLines.length}; answer fields present ${answerFields}`,
      view.status === 200 && extraKeys.length === 0 && modelLines.length > 0 && shownLines === 0 && !answerFields);
    const pdfPath = view.json?.stimulusPdfDownloadPath;
    if (pdfPath) {
      const pdf = await learnerBinary(learner, pdfPath);
      out.stimulus = { ok: pdf.ok, status: pdf.status, bytes: pdf.bytes.length, contentType: pdf.contentType };
      if (pdf.ok) {
        const tmp = join(tmpdir(), `aicc-stimulus-${RUN_KEY}-${single.versionId.slice(0, 8)}.pdf`);
        writeFileSync(tmp, pdf.bytes);
        const pages = pdfPages(tmp);
        const flatPdf = flatText(pages.join(' '));
        const sc = await versionContent(single.versionId);
        const instr = flatText(String(sc.content?.task?.instruction ?? ''));
        const instrCount = occurrences(flatPdf, instr);
        const leaked = modelLines.filter((l) => flatPdf.includes(l)).length;
        const draftMark = /draft\s*-?\s*not approved/i.test(flatPdf);
        Object.assign(out.stimulus, { pages: pages.length, instructionLength: instr.length, instructionCount: instrCount, modelAnswerLines: leaked, draftMark });
        check('WRR8', `candidate stimulus PDF from the learner route: HTTP ${pdf.status}, ${pdf.bytes.length} bytes, ${pages.length} A4 page(s); task instruction printed ${instrCount} time(s); Model Answer lines ${leaked}; draft mark ${draftMark}`,
          pdf.bytes.subarray(0, 5).toString() === '%PDF-' && pages.length >= 1 && pages.length <= 2 && instr.length > 0 && instrCount === 1 && leaked === 0 && !draftMark);
      } else check('WRR8', `candidate stimulus PDF request failed HTTP ${pdf.status}`, 'FAIL');
    } else check('WRR8', 'learner task response has no stimulusPdfDownloadPath', 'FAIL');
  }

  const repeat = await admin.post(`${WR_RELEASE}/publish`, { items: sel, confirmed: true });
  out.singleRepeat = repeat;
  const rr = repeat.results[0];
  const tasks = await adminTry(`/v1/admin/writing/tasks?profession=${encodeURIComponent(professionSlug)}&pageSize=200`);
  const linked = (tasks?.items ?? tasks?.tasks ?? []).filter((t) => t.internalCode === single.internalCode);
  check('WRR9', `repeat task release: ok ${rr?.ok}, alreadyPublished ${rr?.alreadyPublished}, same scenario ${rr?.scenarioId === scenarioId}; learner tasks with internal code ${single.internalCode ?? '-'} = ${linked.length}`,
    rr?.ok === true && rr?.alreadyPublished === true && rr?.scenarioId === scenarioId && linked.length === 1);

  const un = await admin.post(`${AICC}/versions/${single.versionId}/unpublish`, { confirmedWhereUsed: true, reason: 'QA acceptance check: withdraw then rollback of a released Writing task.' });
  const afterUn = await adminTry(`${AICC}/writing/versions/${single.versionId}/publish-plan`);
  check('WRR10', `withdraw published version: status ${un?.status}; learner task now ${afterUn?.taskStatus ?? '-'}`, un?.status === 'unpublished' && afterUn?.taskStatus !== 'published');
  if (learner) {
    const hidden = await learner.call('GET', `/v1/writing/scenarios/${scenarioId}`);
    check('WRR10-learner', `withdrawn task hidden from the learner: detail HTTP ${hidden.status}`, hidden.status === 404);
    const hiddenList = await learner.call('GET', '/v1/writing/scenarios?pageSize=100&mode=computer');
    check('WRR10-list', `withdrawn task absent from the learner list: ${!(hiddenList.json?.items ?? []).some((x) => x.id === scenarioId)}`, hiddenList.ok && !(hiddenList.json?.items ?? []).some((x) => x.id === scenarioId));
  }
  const rb = await admin.post(`${AICC}/assets/${single.assetId}/rollback`, { targetVersionId: single.versionId, confirmedWhereUsed: true, reason: 'QA acceptance check: restore the released Writing task after the withdraw check.' });
  const afterRb = await adminTry(`${AICC}/writing/versions/${single.versionId}/publish-plan`);
  check('WRR11', `rollback restored asset ${single.assetId}: status ${rb?.status}; learner task ${afterRb?.taskStatus ?? '-'}`, rb?.status === 'published' && afterRb?.taskStatus === 'published');
  if (learner) {
    const shownAgain = await learner.call('GET', `/v1/writing/scenarios/${scenarioId}`);
    check('WRR11-learner', `restored task opens again for the learner: HTTP ${shownAgain.status}`, shownAgain.status === 200);
  }

  const fresh = await admin.get(`${WR_RELEASE}/inventory`);
  const clean2 = fresh.items.find((i) => i.eligible && i.assetId !== single.assetId) ?? fresh.items.find((i) => i.eligible);
  const defective = fresh.items.find((i) => !i.eligible && i.stage === 'held' && i.findings.materialBlockers > 0)
    ?? fresh.items.find((i) => !i.eligible && i.stage === 'held' && i.blockers.length > 0);
  out.mixed = { clean: clean2 ?? null, defective: defective ?? null };
  if (clean2 && defective) {
    const mixedSel = [clean2, defective].map((i) => ({ assetId: i.assetId, versionId: i.versionId }));
    const mpv = await admin.post(`${WR_RELEASE}/preview`, { items: mixedSel });
    out.mixedPreview = mpv;
    const cleanPv = mpv.items.find((i) => i.assetId === clean2.assetId);
    const badPv = mpv.items.find((i) => i.assetId === defective.assetId);
    check('WRR12', `mixed batch preview: clean asset ${clean2.assetId} stage ${cleanPv?.stage}; defective asset ${defective.assetId} stage ${badPv?.stage} [${blockerCodes(badPv).join(',')}]`,
      (cleanPv?.stage === 'eligible' || cleanPv?.stage === 'published') && badPv?.stage === 'held' && blockerCodes(badPv).length > 0);
    const mixed = await admin.post(`${WR_RELEASE}/publish`, { items: mixedSel, confirmed: true });
    out.mixedPublish = mixed;
    const cr = mixed.results.find((r) => r.assetId === clean2.assetId);
    const br = mixed.results.find((r) => r.assetId === defective.assetId);
    check('WRR13', `mixed batch release: clean asset ${clean2.assetId} ${cr?.ok ? (cr.alreadyPublished ? 'already-published' : 'published') : 'held'}; defective asset ${defective.assetId} held ${br?.ok === false} [${blockerCodes(br).join(',')}]`,
      cr?.ok === true && br?.ok === false && blockerCodes(br).length > 0);
    const afterMixed = await admin.get(`${WR_RELEASE}/inventory`);
    const badNow = afterMixed.items.find((i) => i.assetId === defective.assetId && i.versionId === defective.versionId);
    const badPlan = await adminTry(`${AICC}/writing/versions/${defective.versionId}/publish-plan`);
    check('WRR14', `defective answer remains a draft: version ${badNow?.versionStatus}, learner task ${badPlan?.scenarioId ? badPlan.taskStatus : 'not created'}`,
      !['published', 'approved', 'staged'].includes(String(badNow?.versionStatus)) && (!badPlan?.scenarioId || badPlan.taskStatus !== 'published'));
  } else check('WRR12', `mixed batch needs a clean item (${Boolean(clean2)}) and a held defective item (${Boolean(defective)})`, 'BLOCKED');

  const cost = Number(fresh.items.reduce((s, i) => s + Number(i.spentUsd || 0), 0).toFixed(4));
  out.recordedCostUsd = cost;
  check('WRR15', `recorded Factory ledger cost for the Writing tasks (estimate, no paid call in this phase): USD ${cost}`, 'INFO');
}

const PHASES = {
  'library-inventory': libraryInventory,
  'speaking-library-release': speakingLibraryRelease,
  'writing-release-demo': writingReleaseDemo,
  'final-checks': finalChecks,
  'prof-generate': profGenerate,
  'prof-review': profReview,
  'prof-publish': profPublish,
  'prof-card-test': profCardTest,
  'prof-fix': profFix,
  'owner-fixes': ownerFixes,
  'lane-burst': laneBurst,
  'paper-qa-account': paperQaAccount,
  'paper-compare': paperCompare,
  'pharmacy-learner': pharmacyLearner,
  'vet-writing-status': vetWritingStatus,
  'handoff-inventory': handoffInventory,
  'vet-import': vetImport,
  'vet-answer': vetAnswer,
  'vet-review': vetReview,
  'vet-edit': vetEdit,
  'vet-publish': vetPublish,
  'vet-materials': vetMaterials,
  'materials-access': materialsAccess,
  'speaking-cards': speakingCards,
  'vet-accept': vetAccept,
  'vet-diagnose': vetDiagnose,
  'factory-max': factoryMax,
  'pharmacy-paper': pharmacyPaper,
  'writing-cost-report': writingCostReport,
  'w1-repeat': w1Repeat,
  'gp-tasks': gpTasks,
  'gp-handover': gpHandover,
  'bd-check': bdCheck,
  sizing,
  inventory,
  'owner-review-check': ownerReviewCheck,
  'coverage-sweep': coverageSweep,
  'audit-inventory': auditInventory,
  'fix-pharmacy': fixPharmacy,
  bulk,
  'bulk-convert': bulkConvert,
  'bulk-retry': bulkRetry,
  'fix-inhaler': fixInhaler,
  review,
  'assess-full': assessFull,
  handwriting,
  'paper-learner': paperLearner,
  'vet-status': vetStatus,
  'vet-approve': vetApprove,
  'vet-grade': vetGrade,
  'packs-release': packsRelease,
  'approve-pharmacy': approvePharmacy,
  'publish-pharmacy': publishPharmacy,
  'radiography-grade': radiographyGrade,
  'rereview-reconcile': rereviewReconcile,
  repeatability,
  'export-check': exportCheck,
  'mic-evidence': micEvidence,
  'live-voice-telemetry': liveVoiceTelemetry,
  'pharmacy-stimulus': pharmacyStimulus,
  'task-access': taskAccess,
  'access-matrix': accessMatrix,
  'listening-sitting': listeningSitting,
  'library-admin': libraryAdminChecks,
  'checklist-checks': checklistChecks,
};

async function main() {
  report.data.health = await fetch(`${API_URL}/health/ready`).then(async (r) => ({ status: r.status, body: await r.json().catch(() => null) }));
  const run = PHASES[PHASE];
  if (!run) { check('phase', `unknown phase "${PHASE}"`, 'BLOCKED'); return; }
  if (PAID_PHASES.has(PHASE) && !PAID) {
    check(PHASE, 'refused: a paid phase needs confirm_paid=yes; no model was called and nothing was changed', 'BLOCKED');
    return;
  }
  say(`phase ${PHASE}, run ${RUN_KEY}`);
  await section(PHASE, run);
}

function save() {
  report.finishedAt = now();
  const key = randomBytes(32);
  const iv = randomBytes(12);
  const cipher = createCipheriv('aes-256-gcm', key, iv);
  const data = Buffer.concat([cipher.update(JSON.stringify(report), 'utf8'), cipher.final()]);
  const publicKey = Buffer.from(process.env.QA_EVIDENCE_PUBLIC_KEY, 'base64').toString('utf8');
  const wrapped = publicEncrypt({ key: publicKey, padding: constants.RSA_PKCS1_OAEP_PADDING, oaepHash: 'sha256' }, key);
  const box = JSON.stringify({ key: wrapped.toString('base64'), iv: iv.toString('base64'), tag: cipher.getAuthTag().toString('base64'), data: data.toString('base64') });
  writeFileSync('aicc-acceptance-7dec-evidence.enc.json', box);
  // The same ENCRYPTED box in the log too (artifact downloads can be refused by the account's egress limit); only the
  // dispatcher's private key opens it.
  const size = 8000;
  const parts = Math.ceil(box.length / size);
  for (let i = 0; i < parts; i += 1) console.log(`EVIDENCE-PART ${i + 1}/${parts} ${box.slice(i * size, (i + 1) * size)}`);
}

try {
  await main();
} finally {
  await cleanupTemporaryVideos();
  for (const learner of learners) {
    if (learner.exempt) {
      await admin.post(`/v1/admin/users/${learner.userId}/security/device-exemption`, { exempt: false })
        .catch((error) => console.log(`FAIL  cleanup: device exemption of ${learner.key} not withdrawn: ${message(error)}`));
    }
    try {
      await patient(() => api.deleteLearner(admin, learner.userId, RUN_KEY));
      report.cleanup.push({ key: learner.key, userId: learner.userId, removed: true });
    } catch (error) {
      report.cleanup.push({ key: learner.key, userId: learner.userId, removed: false, error: message(error) });
      console.log(`FAIL  cleanup ${learner.key}`);
    }
  }
  console.log(`removed ${report.cleanup.filter((c) => c.removed && !String(c.key ?? '').startsWith('video:')).length}/${learners.length} disposable accounts`);
  save();
  if (report.checks.some((c) => c.status === 'FAIL' || c.status === 'BLOCKED')) process.exitCode = 1;
}
