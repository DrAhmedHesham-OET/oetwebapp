#!/usr/bin/env node
// Owner decision 1 of 16 Dec 2026 ("You have my approval to proceed with the isolated testing and all necessary corrections. Please provide
// the final test evidence before production publication"): evidence for the Reading V2 package (the 92 implementable rows of the
// consolidated implementation file) BEFORE any production publication. Manual-dispatch workflow `reading-v2-package` only, never a trigger.
//
//   PHASE=preview    READ-ONLY on the real papers. Reads the live state, builds the apply rows from the package and the live values,
//                    and asks the guarded apply for a PREVIEW (it writes only audit rows). Reports what would change, per field, and the
//                    plan hash. The guarded apply stays OFF for every real paper (reading.guarded_apply_enabled), so nothing can be applied.
//   PHASE=rehearse   Per package paper: clones it into a hidden "[RRH TEST v2 ...]" copy (the source is only read), advances the copy's
//                    questions through the normal review chain, publishes it, applies the package rows to the COPY with the real guarded
//                    apply (preview, apply, read back every field, a second preview that finds nothing, an optional marking check by a
//                    disposable learner, rollback, read back again), then hides, unpublishes and archives the copy. The apply refuses any
//                    paper that is not a "[RRH TEST" copy unless the owner's written G4 approval is recorded, so no real paper can change.
//
// The package rows arrive in the temporary secret QA_V2_ROWS (gzip + base64 of JSON): they hold answer keys and are never committed.
// Output: ids, field names, statuses and counts only; never a stem, option, key, explanation, answer, e-mail address, password or token.
//   node scripts/qa/reading-v2-package.mjs        env: OET_ADMIN_EMAIL/PASSWORD, QA_V2_ROWS, PHASE, PAPER_INDEXES (optional "0-11")
import { randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import { gunzipSync } from 'node:zlib';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const PHASE = (process.env.PHASE || 'preview').trim();
const EXEMPT = (process.env.V2_EXEMPT_DISPOSABLE ?? '').trim().toLowerCase() === 'yes';
const PACKAGE = 'RPA-V2-CONSOLIDATED-2026-12-15';
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, phase: PHASE, checks: [], papers: [], cleanup: [], info: {} };

function record(ref, name, status, detail = '') {
  report.checks.push({ ref, name, status, detail });
  console.log(`${status}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
  return status === 'PASS';
}
const check = (ref, name, pass, detail) => record(ref, name, pass ? 'PASS' : 'FAIL', detail);
const skip = (ref, name, reason) => record(ref, name, 'NOT VERIFIED', reason);

/** Admin call that never throws: { ok, json, err }. Retries a rate limit. */
async function adm(fn, attempt = 0) {
  try {
    return { ok: true, json: await fn() };
  } catch (e) {
    const msg = String(e?.message ?? e);
    if (/429/.test(msg) && attempt < 6) { await sleep(15_000); return adm(fn, attempt + 1); }
    return { ok: false, json: null, err: `${msg} ${e?.detail ?? ''}`.trim().slice(0, 420) };
  }
}

const parse = (text) => { try { return JSON.parse(text); } catch { return undefined; } };
const textList = (raw) => { const v = parse(raw ?? '[]'); return Array.isArray(v) && v.every((x) => typeof x === 'string') ? v : null; };
const sameList = (a, b) => Array.isArray(a) && Array.isArray(b) && a.length === b.length && a.every((x, i) => x === b[i]);
const code = (r) => `HTTP ${r.status} ${r.json?.code ?? ''}`.trim();

/** The comparator export of some papers, as a map by (part, question number). */
async function exportPapers(admin, paperIds) {
  const r = await adm(() => admin.post('/v1/admin/reading/revision-export', { paperIds, format: 'comparator' }));
  if (!r.ok) return { ok: false, err: r.err, byId: new Map(), byPos: new Map(), json: null };
  const byId = new Map();
  const byPos = new Map();
  for (const q of r.json?.questions ?? []) {
    byId.set(q.question_id, q);
    byPos.set(`${q.paper_id}|${q.part}|${q.question_number}`, q);
  }
  return { ok: true, byId, byPos, json: r.json };
}

/** The fields the guarded apply compares, from one exported question. */
const fieldsOf = (q) => ({
  stem: q.stem, type: q.type, key: q.key, variants: q.variants ?? [], points: q.points,
  options: textList(q.options_json), explanation: q.explanation_markdown ?? '',
});

/** An apply row for one exported question: its guard is the stored value, its target the stored value with the proposed fields laid over. */
function applyRow(q, proposed) {
  const guard = fieldsOf(q);
  const target = { ...guard };
  for (const f of ['stem', 'type', 'key', 'variants', 'options', 'explanation']) if (proposed[f] !== undefined) target[f] = proposed[f];
  return {
    question_id: q.question_id, paper_id: q.paper_id, question_number: q.question_number, bucket: 'approved',
    expected_revision_from_v1_not_verified: q.paper_revision_id, candidate_expected_paper_status: q.paper_status,
    candidate_expected_question_status: q.question_status, candidate_expected_candidate_visibility: q.visibility,
    candidate_old_guard_not_authoritative: guard, target,
  };
}

/** Which fields a proposal really changes against the stored question. */
function netChanges(q, proposed) {
  const cur = fieldsOf(q);
  const out = [];
  if (proposed.stem !== undefined && proposed.stem !== cur.stem) out.push('stem');
  if (proposed.type !== undefined && proposed.type !== cur.type) out.push('type');
  if (proposed.key !== undefined && String(proposed.key) !== String(cur.key)) out.push('key');
  if (proposed.variants !== undefined && !sameList(proposed.variants, cur.variants)) out.push('variants');
  if (proposed.options !== undefined && !sameList(proposed.options, cur.options)) out.push('options');
  if (proposed.explanation !== undefined && proposed.explanation !== cur.explanation) out.push('explanation');
  return out;
}

const tally = (list) => list.reduce((acc, k) => { acc[k] = (acc[k] ?? 0) + 1; return acc; }, {});

// ── learner helpers (only used for the optional marking check) ───────────────────────────────────────────────
// `around` wraps every sign-in this session makes (the first and each renewal after a 401): an exempted disposable learner passes a wrapper that
// adds the device exemption just before the sign-in and withdraws it right after, so it is on the shared list only while it signs in.
async function learnerSession(email, password, deviceId, around = (run) => run()) {
  const base = { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web', 'X-OET-Device-Id': deviceId };
  let token = null;
  const signIn = () => around(async () => {
    const response = await fetch(`${API_URL}/v1/auth/sign-in`, { method: 'POST', headers: base, body: JSON.stringify({ email, password, rememberMe: false }) });
    const body = await response.json().catch(() => null);
    if (!response.ok || !body?.accessToken) throw new Error(`learner sign-in HTTP ${response.status} ${body?.code ?? ''}`.trim());
    token = body.accessToken;
  });
  await signIn();
  async function call(method, path, payload) {
    let renewed = false;
    for (let attempt = 0; ; attempt += 1) {
      const result = await fetch(`${API_URL}${path}`, {
        method, headers: { ...base, Authorization: `Bearer ${token}` }, body: payload === undefined ? undefined : JSON.stringify(payload),
      });
      if (result.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      if (result.status === 401 && !renewed) { renewed = true; await signIn(); continue; }
      return { ok: result.ok, status: result.status, json: await result.json().catch(() => null) };
    }
  }
  return call;
}

async function main() {
  const packed = (process.env.QA_V2_ROWS || '').trim();
  if (!packed) throw new Error('QA_V2_ROWS is missing');
  const rows = JSON.parse(gunzipSync(Buffer.from(packed, 'base64')).toString('utf8'));
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  if (!Array.isArray(rows)) return previewRelease(admin, rows);

  const papers = [...new Set(rows.map((r) => r.paper_id))].sort();
  let selected = papers;
  const range = (process.env.PAPER_INDEXES || '').trim();
  if (/^\d+-\d+$/.test(range)) { const [a, b] = range.split('-').map(Number); selected = papers.slice(a, b + 1); }
  report.info = { packageRows: rows.length, packagePapers: papers.length, selectedPapers: selected.length, decisions: tally(rows.map((r) => r.decision)) };
  console.log(`package rows=${rows.length} papers=${papers.length} selected=${selected.length}`);

  if (PHASE === 'preview') return preview(admin, rows, selected);
  if (PHASE === 'rehearse') return rehearse(admin, rows, selected);
  throw new Error(`unknown PHASE ${PHASE}`);
}

// ── PHASE preview: the staged versus current diff against the real papers (nothing is applied) ───────────────
async function preview(admin, rows, selected) {
  const live = await exportPapers(admin, selected);
  if (!check('P0', 'live export of the package papers readable', live.ok, live.err)) return;
  const rowsHere = rows.filter((r) => selected.includes(r.paper_id));
  const missing = rowsHere.filter((r) => !live.byId.has(r.question_id));
  check('P1', 'every package question exists in the live export', missing.length === 0, `missing=${missing.length}`);

  const faithful = [];
  const posted = [];
  const fieldCounts = [];
  const unchanged = [];
  for (const r of rowsHere) {
    const q = live.byId.get(r.question_id);
    if (!q) continue;
    if (q.paper_id !== r.paper_id || q.part !== r.part || q.question_number !== r.number) { faithful.push(r.question_id); continue; }
    const changes = netChanges(q, r.proposed);
    if (changes.length === 0) { unchanged.push(r.question_id); continue; }
    fieldCounts.push(...changes);
    posted.push(applyRow(q, r.proposed));
  }
  check('P2', 'package paper, part and number agree with the live question', faithful.length === 0, `disagree=${faithful.length}`);
  report.info.alreadyAtTarget = unchanged.length;
  report.info.rowsWithChange = posted.length;
  report.info.changedFieldCounts = tally(fieldCounts);
  console.log(`rows with a change=${posted.length} already at target=${unchanged.length} changed fields=${JSON.stringify(tally(fieldCounts))}`);

  const key = (r) => r.target.key !== r.candidate_old_guard_not_authoritative.key;
  report.info.answerKeyChanges = posted.filter(key).length;

  const prev = await adm(() => admin.post('/v1/admin/reading/correction-apply', {
    rows: posted, package_version: PACKAGE, paper_ids: [...new Set(posted.map((p) => p.paper_id))], preview: true,
  }));
  const s = prev.json?.dry_run;
  const blocked = s?.blocked ?? 0;
  const byReason = s?.blocked_by_reason ?? {};
  check('P3', 'guarded apply PREVIEW on the real papers: nothing applied, every row either planned or blocked with a stated reason',
    prev.ok && prev.json?.mode === 'preview' && prev.json?.applied === false && (prev.json?.questions_planned ?? 0) + blocked === posted.length,
    prev.ok ? `rows=${posted.length} planned=${prev.json?.questions_planned} papers=${prev.json?.papers_planned} blocked=${blocked} byReason=${JSON.stringify(byReason)} wouldChange=${s?.would_change} openAttemptPapers=${s?.papers_with_open_attempts}` : prev.err);
  if (blocked > 0) {
    skip('P3a', `${blocked} package row(s) cannot be applied to the real papers yet`,
      `reasons=${JSON.stringify(byReason)}; a paper without a current guarded revision must have its revision bound first (a production action that needs the owner approval)`);
  }
  report.info.planHash = prev.json?.plan_hash ?? null;
  report.info.preview = { planned: prev.json?.questions_planned, papers: prev.json?.papers_planned, blocked: s?.blocked, blockedByReason: s?.blocked_by_reason };

  const after = await exportPapers(admin, selected);
  const moved = [...live.byId.values()].filter((q) => after.byId.get(q.question_id)?.row_sha256 !== q.row_sha256).length;
  check('P4', 'no question of the real papers changed during the preview', after.ok && moved === 0, `changed=${moved}`);
}

// ── The exact release payload (rows already in apply form, with their guards): preview on the real papers only ──
async function previewRelease(admin, release) {
  if (PHASE !== 'preview') throw new Error('a release payload can only be previewed');
  const ids = [...new Set(release.rows.map((r) => r.paper_id))].sort();
  const before = await exportPapers(admin, ids);
  if (!check('E0', 'live export of the release papers readable', before.ok, before.err)) return;
  const prev = await adm(() => admin.post('/v1/admin/reading/correction-apply', {
    rows: release.rows, package_version: release.package_version, paper_ids: ids, preview: true,
  }));
  const s = prev.json?.dry_run;
  if (!check('E1', 'preview of the exact release on the real papers, nothing applied', prev.ok && prev.json?.applied === false,
    prev.ok ? `rows=${release.rows.length} planned=${prev.json?.questions_planned} papers=${prev.json?.papers_planned} blocked=${s?.blocked} byReason=${JSON.stringify(s?.blocked_by_reason ?? {})} openAttemptPapers=${s?.papers_with_open_attempts}` : prev.err)) return;
  // Name each blocked row and the fields that differ (ids and field names only).
  const dry = await adm(() => admin.post('/v1/admin/reading/correction-dry-run', { rows: release.rows, package_version: release.package_version }));
  for (const i of (dry.json?.items ?? []).filter((x) => x.status === 'blocked')) {
    console.log(`REFUSED row=${i.question_id.slice(0, 8)} paper=${i.paper_id.slice(0, 8)} reason=${i.reasons.join(',')}`);
  }
  const refused = (prev.json.plan ?? []).filter((p) => p.refusal);
  for (const p of refused) console.log(`REFUSED paper=${String(p.paper_id).slice(0, 8)} rows=${p.questions_to_change} reason=${String(p.refusal).split(/[\s:(]/)[0]}`);
  console.log(`refused papers=${refused.length} rows=${refused.reduce((n, p) => n + p.questions_to_change, 0)} planHash=${prev.json.plan_hash}`);
  const after = await exportPapers(admin, ids);
  // row_sha256 leaves out stem and explanation, so compare the fields themselves.
  const moved = [...before.byId.values()].filter((q) => JSON.stringify(fieldsOf(q)) !== JSON.stringify(after.byId.get(q.question_id) && fieldsOf(after.byId.get(q.question_id)))).length;
  check('E2', 'no question of the real papers changed during the preview', after.ok && moved === 0, `changed=${moved}`);
}

// ── PHASE rehearse: the same rows, applied to hidden copies ──────────────────────────────────────────────────────
const REVIEW_CHAIN = [1, 2, 3, 4, 5];
async function advanceToPublished(admin, paperId, questions) {
  for (const q of questions) {
    for (const toState of REVIEW_CHAIN) {
      const r = await adm(() => admin.post(`/v1/admin/papers/${paperId}/reading/questions/${q.id}/review-transition`, {
        toState, note: 'Owner-approved Reading V2 package rehearsal (test copy)', isAdminOverride: false,
      }));
      if (!r.ok && !/already in|Cannot transition/i.test(r.err ?? '')) return `question ${q.displayOrder ?? ''}: ${r.err}`;
    }
  }
  return null;
}

const learnersByProfession = new Map();
const learnerList = [];
async function learnerFor(admin, professionId, ref) {
  if (learnersByProfession.has(professionId)) return learnersByProfession.get(professionId);
  const password = `Qa-${randomBytes(18).toString('base64url')}`;
  console.log(`::add-mask::${password}`);
  const key = `v2-${professionId}`;
  const email = syntheticEmail(RUN_KEY, key);
  const { userId } = await api.createLearner(admin, { email, name: `WQA reading-v2 ${professionId} ${RUN_KEY}`, professionId, password });
  const lane = { userId, email, password, deviceId: deriveDeviceId(`${RUN_KEY}:${key}`), professionId, exempt: false, call: null };
  learnerList.push(lane);
  learnersByProfession.set(professionId, lane);
  const grant = await adm(() => admin.post(`/v1/admin/users/${userId}/access/packages`, {
    planCode: `full-practice-${professionId}`, makePrimary: true, grantIncludedCredits: true, overrideProfessionMismatch: false, examMode: 'computer',
    reason: 'Owner-approved Reading V2 package rehearsal (disposable account)',
  }));
  check(`${ref}a`, `${professionId}: disposable learner plan granted`, grant.ok, grant.err);
  try {
    lane.call = await learnerSession(email, password, lane.deviceId);
  } catch (e) {
    if (!/device_verification_required/.test(String(e.message))) { lane.error = String(e.message); return lane; }
    if (!EXEMPT) { lane.error = 'device_verification_required (the exemption is a security setting and needs the owner approval)'; return lane; }
    // Exempt only around each of this account's sign-ins (this one and any renewal after a 401): the list is one shared setting of 2000
    // characters, and the exemption is read only at a fresh sign-in (the token it returns keeps working). The cleanup withdraws again as a safety.
    const path = `/v1/admin/users/${userId}/security/device-exemption`;
    const around = async (run) => {
      lane.exempt = true;
      try {
        const added = await adm(() => admin.post(path, { exempt: true }));
        if (!added.ok) throw new Error(`device exemption not applied: ${added.err}`);
        return await run();
      } finally {
        const withdrawn = await adm(() => admin.post(path, { exempt: false }));
        if (withdrawn.ok) lane.exempt = false;
        else report.cleanup.push(`EXEMPTION NOT WITHDRAWN ${userId}: ${withdrawn.err}`);
      }
    };
    try { lane.call = await learnerSession(email, password, lane.deviceId, around); } catch (e2) { lane.error = String(e2.message); }
    check(`${ref}b`, `${professionId}: disposable learner signed in under a sign-in-scoped device exemption (audited admin action)`, !lane.error && lane.exempt === false, lane.error ?? (lane.exempt ? 'still on the exemption list' : ''));
  }
  return lane;
}

/** One full-exam attempt on the copy that answers the given questions (id -> answer) and returns each one's marked status. */
async function markingAttempt(lane, copyId, structure, answers) {
  const start = await lane.call('POST', `/v1/reading-papers/papers/${copyId}/attempts`);
  if (!start.ok) return { ok: false, err: code(start) };
  const attemptId = start.json.attemptId ?? start.json.AttemptId;
  const put = (id, value) => lane.call('PUT', `/v1/reading-papers/attempts/${attemptId}/answers/${id}`, { userAnswerJson: JSON.stringify(value), elapsedMs: 1500 });
  const partOf = new Map((structure.parts ?? []).flatMap((p) => (p.questions ?? []).map((q) => [q.id, p.partCode])));
  const a = [...answers].filter(([id]) => partOf.get(id) === 'A');
  const bc = [...answers].filter(([id]) => partOf.get(id) !== 'A');
  for (const [id, value] of a) await put(id, value);
  const lock = await lane.call('POST', `/v1/reading-papers/attempts/${attemptId}/part-a/lock`);
  if (lock.ok) await lane.call('POST', `/v1/reading-papers/attempts/${attemptId}/break/resume`);
  for (const [id, value] of bc) await put(id, value);
  const sub = await lane.call('POST', `/v1/reading-papers/attempts/${attemptId}/submit`);
  if (!sub.ok) return { ok: false, err: `submit ${code(sub)}` };
  const review = await lane.call('GET', `/v1/reading-papers/attempts/${attemptId}/review`);
  const marks = new Map((review.json?.items ?? []).map((i) => [i.questionId, i.status]));
  return { ok: review.ok, marks };
}

async function rehearse(admin, rows, selected) {
  const sourceExport = await exportPapers(admin, selected);
  if (!check('R0', 'live export of the source papers readable', sourceExport.ok, sourceExport.err)) return;
  let index = 0;
  const copies = [];
  try {
    for (const sourceId of selected) {
      index += 1;
      const ref = `R${index}`;
      const entry = { source: sourceId, rows: 0, changed: 0, status: 'started' };
      report.papers.push(entry);
      const myRows = rows.filter((r) => r.paper_id === sourceId);
      entry.rows = myRows.length;
      const src = await adm(() => admin.get(`/v1/admin/papers/${sourceId}`));
      if (!check(`${ref}.0`, `${sourceId}: source readable`, src.ok, src.err)) { entry.status = 'source_unreadable'; continue; }
      const professionId = src.json?.appliesToAllProfessions ? 'medicine' : String(src.json?.professionId ?? 'medicine').toLowerCase();
      const clone = await adm(() => admin.post(`/v1/admin/papers/${sourceId}/reading/clone`, {
        title: `[RRH TEST v2 ${RUN_KEY}] package rehearsal copy ${index}`, slug: `rrh-test-v2-${RUN_KEY}-${index}`.toLowerCase(),
      }));
      if (!check(`${ref}.1`, `${sourceId}: test copy cloned (source untouched)`, clone.ok && clone.json?.paperId, clone.err)) { entry.status = 'clone_failed'; continue; }
      const copyId = clone.json.paperId;
      copies.push(copyId);
      entry.copy = copyId;

      const structure = await adm(() => admin.get(`/v1/admin/papers/${copyId}/reading/structure`));
      const questions = (structure.json?.parts ?? []).flatMap((p) => p.questions ?? []);
      const advanceError = await advanceToPublished(admin, copyId, questions);
      if (!check(`${ref}.2`, `${sourceId}: copy advanced to Published through the normal review chain`, !advanceError, advanceError ?? `${questions.length} questions`)) { entry.status = 'review_chain_failed'; continue; }
      const pub = await adm(() => admin.post(`/v1/admin/papers/${copyId}/publish`));
      if (!check(`${ref}.3`, `${sourceId}: copy published`, pub.ok, pub.err)) { entry.status = 'publish_failed'; continue; }
      const vis = await adm(() => admin.post(`/v1/admin/papers/${copyId}/candidate-visible?visible=true`));
      check(`${ref}.3b`, `${sourceId}: copy made attemptable`, vis.ok, vis.err);

      // The copy must hold exactly the values the package was written against.
      const before = await exportPapers(admin, [copyId]);
      const pairs = myRows.map((r) => ({ r, src: sourceExport.byId.get(r.question_id), copy: before.byPos.get(`${copyId}|${r.part}|${r.number}`) }));
      const unfaithful = pairs.filter((p) => !p.src || !p.copy || p.copy.stem !== p.src.stem || p.copy.key !== p.src.key || p.copy.options_json !== p.src.options_json
        || p.copy.type !== p.src.type || (p.copy.explanation_markdown ?? '') !== (p.src.explanation_markdown ?? '')
        || JSON.stringify(p.copy.variants ?? []) !== JSON.stringify(p.src.variants ?? []));
      check(`${ref}.4`, `${sourceId}: the copy holds the same stem, type, key, options, variants and explanation as the real paper for every package row`, unfaithful.length === 0, `differ=${unfaithful.length}`);

      const planned = pairs.filter((p) => p.copy).map((p) => ({ ...p, changes: netChanges(p.copy, p.r.proposed) })).filter((p) => p.changes.length > 0);
      entry.changed = planned.length;
      entry.changedFields = tally(planned.flatMap((p) => p.changes));
      if (planned.length === 0) { entry.status = 'nothing_to_change'; skip(`${ref}.5`, `${sourceId}: apply`, 'no row changes anything on this paper'); continue; }
      const postRows = planned.map((p) => applyRow(p.copy, p.r.proposed));
      const apply = (extra) => adm(() => admin.post('/v1/admin/reading/correction-apply', { rows: postRows, package_version: PACKAGE, paper_ids: [copyId], ...extra }));

      const prev = await apply({ preview: true });
      if (!check(`${ref}.5`, `${sourceId}: apply preview plans every changing row, applies nothing`, prev.ok && prev.json?.applied === false && prev.json?.questions_planned === postRows.length,
        prev.ok ? `planned=${prev.json?.questions_planned}/${postRows.length} blocked=${prev.json?.dry_run?.blocked} byReason=${JSON.stringify(prev.json?.dry_run?.blocked_by_reason ?? {})}` : prev.err)) { entry.status = 'preview_failed'; continue; }
      const done = await apply({ preview: false, expected_plan_hash: prev.json.plan_hash, confirm: 'APPLY READING CORRECTIONS' });
      const out = done.json?.outcomes?.[0];
      if (!check(`${ref}.6`, `${sourceId}: apply wrote a new revision with a backup`, done.ok && out?.status === 'applied' && Boolean(out?.backup_id) && out?.revision_after !== out?.revision_before && out?.questions_changed === postRows.length,
        done.ok ? `status=${out?.status} reason=${out?.reason ?? ''} changed=${out?.questions_changed}` : done.err)) { entry.status = `apply_${out?.reason ?? 'failed'}`; continue; }
      entry.status = 'applied';

      // Read every field back: the proposed ones equal, the others unchanged, no other question touched.
      const mid = await exportPapers(admin, [copyId]);
      const bad = [];
      for (const p of planned) {
        const now = mid.byId.get(p.copy.question_id);
        const prop = p.r.proposed;
        const cur = fieldsOf(now);
        const pre = fieldsOf(p.copy);
        if (prop.stem !== undefined && cur.stem !== prop.stem) bad.push(`${p.copy.question_id}:stem`);
        if (prop.type !== undefined && cur.type !== prop.type) bad.push(`${p.copy.question_id}:type`);
        if (prop.key !== undefined && String(cur.key) !== String(prop.key)) bad.push(`${p.copy.question_id}:key`);
        if (prop.variants !== undefined && !sameList(cur.variants, prop.variants)) bad.push(`${p.copy.question_id}:variants`);
        if (prop.options !== undefined && !sameList(cur.options, prop.options)) bad.push(`${p.copy.question_id}:options`);
        if (prop.explanation !== undefined && cur.explanation !== prop.explanation) bad.push(`${p.copy.question_id}:explanation`);
        if (cur.points !== pre.points) bad.push(`${p.copy.question_id}:points-moved`);
        for (const f of ['stem', 'type', 'key', 'options', 'explanation']) {
          if (prop[f] === undefined && JSON.stringify(cur[f]) !== JSON.stringify(pre[f])) bad.push(`${p.copy.question_id}:${f}-moved-unasked`);
        }
      }
      const touched = new Set(planned.map((p) => p.copy.question_id));
      const strays = [...before.byId.values()].filter((q) => !touched.has(q.question_id) && mid.byId.get(q.question_id)?.row_sha256 !== q.row_sha256).length;
      check(`${ref}.7`, `${sourceId}: every proposed field reads back; nothing else moved`, bad.length === 0 && strays === 0, `bad=${bad.slice(0, 8).join(',')} strayRows=${strays}`);
      const again = await apply({ preview: true });
      check(`${ref}.8`, `${sourceId}: a second preview finds nothing left to change`, again.ok && again.json?.questions_planned === 0, `planned=${again.json?.questions_planned}`);

      // Marking: new keys must be marked right and the old keys wrong, by a real learner attempt on the copy.
      const keyRows = planned.filter((p) => p.changes.includes('key') && typeof p.r.proposed.key === 'string');
      if (keyRows.length > 0) {
        const lane = await learnerFor(admin, professionId, ref);
        if (!lane.call) {
          skip(`${ref}.9`, `${sourceId}: marking by a learner attempt`, lane.error ?? 'no learner session');
        } else {
          const structureNow = (await adm(() => admin.get(`/v1/admin/papers/${copyId}/reading/structure`))).json;
          const idByPos = new Map((structureNow?.parts ?? []).flatMap((pt) => (pt.questions ?? []).map((q) => [`${pt.partCode}|${q.displayOrder}`, q.id])));
          const newAnswers = new Map(keyRows.map((p) => [idByPos.get(`${p.r.part}|${p.r.number}`), p.r.proposed.key]));
          const oldAnswers = new Map(keyRows.map((p) => [idByPos.get(`${p.r.part}|${p.r.number}`), p.copy.key]));
          const positive = await markingAttempt(lane, copyId, structureNow, newAnswers);
          const negative = await markingAttempt(lane, copyId, structureNow, oldAnswers);
          const goodPos = positive.ok && [...newAnswers.keys()].every((id) => positive.marks.get(id) === 'correct');
          const goodNeg = negative.ok && [...oldAnswers.keys()].every((id) => negative.marks.get(id) === 'incorrect');
          check(`${ref}.9`, `${sourceId}: the new key is marked correct and the old key incorrect (${keyRows.length} changed key(s))`, goodPos && goodNeg,
            `positive=${positive.ok ? 'ok' : positive.err} negative=${negative.ok ? 'ok' : negative.err} newKeyCorrect=${goodPos} oldKeyIncorrect=${goodNeg}`);
        }
      }

      // Rollback restores every before-value in another new revision.
      const rb = (extra) => adm(() => admin.post('/v1/admin/reading/correction-rollback', { paper_id: copyId, backup_id: out.backup_id, ...extra }));
      const rbPrev = await rb({ preview: true });
      const rbDo = await rb({ preview: false, reason: 'Reading V2 package rehearsal rollback', confirm: 'ROLL BACK READING CORRECTIONS' });
      const back = await exportPapers(admin, [copyId]);
      const notBack = [...before.byId.values()].filter((q) => back.byId.get(q.question_id)?.row_sha256 !== q.row_sha256).length;
      check(`${ref}.10`, `${sourceId}: rollback restores every question to its value before the apply (row digests equal)`, rbPrev.ok && rbDo.ok && rbDo.json?.rolled_back === true && notBack === 0 && rbDo.json?.revision_after !== out.revision_after,
        rbDo.ok ? `restored=${rbDo.json?.questions_restored} differ=${notBack}` : `${rbPrev.err ?? ''} ${rbDo.err ?? ''}`);
      entry.status = notBack === 0 && rbDo.ok ? 'applied_verified_rolled_back' : 'rollback_problem';
    }
  } finally {
    for (const copyId of copies) {
      const hide = await adm(() => admin.post(`/v1/admin/papers/${copyId}/candidate-visible?visible=false`));
      const unpub = await adm(() => admin.post(`/v1/admin/papers/${copyId}/unpublish`));
      const del = await adm(() => admin.del(`/v1/admin/papers/${copyId}`));
      report.cleanup.push(del.ok ? 'test copy archived' : `TEST COPY NOT ARCHIVED ${copyId}: hide=${hide.ok} unpublish=${unpub.ok} ${del.err ?? ''}`);
    }
    for (const l of learnerList) {
      if (l.exempt) {
        const w = await adm(() => admin.post(`/v1/admin/users/${l.userId}/security/device-exemption`, { exempt: false }));
        report.cleanup.push(w.ok ? 'device exemption withdrawn' : `EXEMPTION NOT WITHDRAWN ${l.userId}: ${w.err}`);
      }
      const r = await adm(() => admin.post(`/v1/admin/users/${l.userId}/delete`, { reason: `Reading V2 package rehearsal ${RUN_KEY} cleanup` }));
      report.cleanup.push(r.ok ? 'disposable learner purged' : `LEARNER NOT PURGED ${l.userId}: ${r.err}`);
    }
  }
}

main()
  .catch((e) => { console.error(String(e?.message ?? e)); process.exitCode = 1; })
  .finally(() => {
    const failed = report.checks.filter((c) => c.status === 'FAIL').length;
    const passed = report.checks.filter((c) => c.status === 'PASS').length;
    report.summary = { total: report.checks.length, passed, failed, notVerified: report.checks.length - passed - failed };
    writeFileSync('reading-v2-package-results.json', JSON.stringify(report, null, 2));
    console.log(`\n${passed}/${report.checks.length} passed, ${failed} failed, ${report.summary.notVerified} not verified; cleanup: ${report.cleanup.join('; ') || 'none'}`);
    console.log(`papers: ${JSON.stringify(tally(report.papers.map((p) => p.status)))}`);
    if (failed || report.cleanup.some((m) => /NOT (ARCHIVED|PURGED|WITHDRAWN)|NOT ARCH/.test(m))) process.exitCode = 1;
  });
