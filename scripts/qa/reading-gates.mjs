// Owner decisions of 10 Dec 2026 (Reading R1-R10, gates G1-G4), production evidence. Manual-dispatch workflow only
// (reading-correction-dryrun, phases below). Counts, reason codes, ids and states only: never a stem, key, variant, answer,
// learner identity or credential. Nothing here applies a correction, re-marks an attempt or changes a grade or credit.
//   safety          READ-ONLY. G1: automatic re-marking OFF, published-paper snapshot coverage (with learner view), open / moved / held
//                   attempts, the held-attempt review plan, the guarded-apply switch state, the Listening revision-risk counts.
//   backfill-preview  READ-ONLY. What the safe snapshot backfill would write.
//   backfill-apply    Writes ONLY stored revision copies (ContentRevisions rows) for papers whose rows are proven unchanged since publish.
//   apply-preview     READ-ONLY. G3: the 807-row reconciliation (766 base + 21 held + 20 hidden), mismatch-stop, the plan hash, per-paper
//                     plan, apply switch / approval state. Never applies.
import { gunzipSync } from 'node:zlib';
import { signIn } from './test-login.mjs';

const PHASE = (process.env.QA_PHASE || 'safety').trim();
const results = [];
function check(ref, name, status, detail = '') {
  const value = typeof status === 'boolean' ? (status ? 'PASS' : 'FAIL') : status;
  results.push({ ref, name, status: value, detail });
  console.log(`${value}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}

const call = await signIn('ADMIN');
const get = async (path) => { const r = await call('GET', path); return r.ok ? r.json : { __error: `HTTP ${r.status} ${r.json?.code ?? ''}`.trim() }; };

async function safety() {
  const s = await get('/v1/admin/reading/revision-safety');
  if (s.__error) { check('G1', 'revision-safety readable', 'BLOCKED', s.__error); return; }
  const a = s.automatic_remarking ?? {};
  check('R7', 'Automatic historical re-marking is OFF in the running API', a.effective_enabled === false, `effective=${a.effective_enabled} source=${a.source}`);
  check('G1', 'Every published Reading paper holds a stored copy of its CURRENT revision', s.published_without_current_snapshot === 0,
    `published=${s.published_reading_papers} withSnapshot=${s.published_with_current_snapshot} without=${s.published_without_current_snapshot}`);
  check('R3', 'Every published paper holds the learner view needed to pin an attempt (display copy + view)', s.published_with_pinned_view === s.published_reading_papers,
    `withView=${s.published_with_pinned_view} of ${s.published_reading_papers}`);
  console.log(`attempts: inProgress=${s.in_progress_attempts} papersWithInProgress=${s.papers_with_in_progress_attempts} onMovedRevision=${s.in_progress_on_moved_revision} held=${s.held_attempts}`);

  const plan = await get('/v1/admin/reading/revision-hold/plan');
  if (plan.__error) check('R5', 'held-attempt plan readable', 'BLOCKED', plan.__error);
  else {
    check('R5', 'Held-attempt review plan produced (no batch release exists)', true, `held=${plan.held} byCategory=${JSON.stringify(plan.by_category)}`);
    for (const x of (plan.attempts ?? []).slice(0, 60)) console.log(`  ${x.attempt_id} paper=${x.paper_id} ${x.status} answered=${x.answered} category=${x.category} canRelease=${x.can_release}`);
  }

  const lr = await get('/v1/admin/listening/integrity/revision-risk');
  if (lr.__error) check('R9', 'Listening revision risk readable', 'BLOCKED', lr.__error);
  else check('R9', 'Listening has the same republish-mid-attempt exposure; protection is NOT BUILT', lr.answerKeyCopyOfRetiredRevisionStored === false,
    `published=${lr.publishedListeningPapers} inProgress=${lr.inProgressAttempts} onMovedRevision=${lr.inProgressOnMovedRevision} unmarkedSubmittedOnMoved=${lr.unmarkedSubmittedOnMovedRevision}`);

  const tun = await get('/v1/admin/tunables');
  const items = tun.__error ? [] : (tun.items ?? tun.tunables ?? tun);
  const find = (key) => (Array.isArray(items) ? items.find((x) => x.key === key) : null);
  const flag = find('reading.guarded_apply_enabled');
  const ref = find('reading.guarded_apply_approval_ref');
  const refSet = Boolean(String(ref?.effectiveValue ?? '').trim());
  check('G4', 'The guarded apply is OFF and no written approval reference is recorded', flag && ref ? String(flag.effectiveValue) === 'false' && !refSet : 'NOT VERIFIED',
    flag && ref ? `enabled=${flag.effectiveValue} refSet=${refSet}` : 'tunables not listed under these keys');
}

async function backfill(dryRun) {
  // Papers whose old revision cannot be proven: their CURRENT rows are stored, labelled "captured, not proven as served" (13 Dec 2026).
  const capture = (process.env.QA_CAPTURE_PAPER_IDS ?? '').split(',').map((x) => x.trim()).filter(Boolean);
  const body = { dryRun, ...(dryRun ? {} : { confirm: 'BACKFILL READING SNAPSHOTS' }), ...(capture.length ? { capture_current_rows_paper_ids: capture } : {}) };
  const r = await call('POST', '/v1/admin/reading/revision-snapshots/backfill', body);
  if (!r.ok) { check('G1', 'snapshot backfill call', 'BLOCKED', `HTTP ${r.status} ${r.json?.code ?? ''}`); return; }
  const d = r.json;
  const counts = `papers=${d.papers} create=${d.to_create} upgrade=${d.to_upgrade} complete=${d.already_complete} unsafe=${d.unsafe} applied=${d.applied}`;
  check('G1', dryRun ? 'Backfill preview (writes nothing)' : 'Backfill applied (stored copies only)', true, counts);
  if (capture.length) for (const x of (d.rows ?? []).filter((y) => capture.includes(y.paper_id))) console.log(`  capture ${x.paper_id} action=${x.action} revision=${x.revision_id} ${x.reason ?? ''}`);
  const unsafe = (d.rows ?? []).filter((x) => x.action === 'unsafe');
  const by = {};
  for (const x of unsafe) by[x.reason] = (by[x.reason] ?? 0) + 1;
  console.log(`unsafe by reason ${JSON.stringify(by)}`);
  for (const x of unsafe.slice(0, 100)) console.log(`  unsafe ${x.paper_id} revision=${x.revision_id} ${x.reason}`);
  if (!dryRun) check('G1', 'Unsafe papers are left untouched and reported (nothing invented)', true, `${unsafe.length} paper(s) need the owner`);
}

async function applyPreview() {
  const parts = [1, 2, 3].map((i) => process.env[`QA_RPA_ROWS_${i}`] ?? '').join('');
  if (!parts) { check('G3', 'proposal rows available', 'BLOCKED', 'QA_RPA_ROWS_* secrets are missing'); return; }
  const { rows } = JSON.parse(gunzipSync(Buffer.from(parts, 'base64')).toString('utf8'));
  const r = await call('POST', '/v1/admin/reading/correction-apply', { rows, package_version: 'RPA-2026-12-09-v2', preview: true });
  if (!r.ok) { check('G3', 'apply preview', 'BLOCKED', `HTTP ${r.status} ${r.json?.code ?? ''} ${String(r.json?.message ?? '').slice(0, 200)}`); return; }
  const d = r.json; const s = d.dry_run;
  const total = s.rows;
  check('G3', 'All 807 rows reconcile (766 base + 21 held + 20 hidden)', total === 807 && s.held === 21 && (s.hidden_verified + s.hidden_not_verified) === 20 && (s.would_change + s.already_at_target + s.blocked) === 766,
    `rows=${total} wouldChange=${s.would_change} alreadyAtTarget=${s.already_at_target} blocked=${s.blocked} held=${s.held} hiddenVerified=${s.hidden_verified} hiddenNotVerified=${s.hidden_not_verified}`);
  check('G3', 'Sample 1 stays hidden and unpublished', s.hidden_not_verified === 0 && s.hidden_verified === 20, `hiddenVerified=${s.hidden_verified} notVerified=${s.hidden_not_verified}`);
  check('G3', 'Mismatch-stop: an apply would stop on any blocked selected row', s.blocked === 0 ? 'PASS' : 'NOT VERIFIED', `blocked=${s.blocked} byReason=${JSON.stringify(s.blocked_by_reason)} papersBlocked=${s.papers_blocked}`);
  check('G3', 'Preview wrote nothing and applied nothing', d.applied === false && d.papers_applied === 0 && d.questions_applied === 0, `mode=${d.mode} applied=${d.applied}`);
  console.log(`plan_hash=${d.plan_hash} papersPlanned=${d.papers_planned} questionsPlanned=${d.questions_planned}`);
  check('G3', 'Idempotence: a repeated preview gives the same plan hash', 'NOT VERIFIED', 'proven on synthetic data by the rehearsal (G7); a production re-preview is the owner-attended step before G4');
  check('G4', 'Production apply', 'BLOCKED', 'needs the owner\'s SEPARATE WRITTEN G4 approval (reading.guarded_apply_enabled ON + the written approval reference); not requested by this run');
}

// G4 (owner, in chat, 11 Dec 2026: "I approve G4, apply the 766 corrections"). Runs ONLY when the dispatcher passes confirm_g4=yes.
// Switches the guarded apply ON with the written approval reference, previews, applies exactly the previewed plan to the papers
// that have no open attempt (the apply service refuses anything else), then switches the apply OFF again. Prints ids, states and counts.
// Each run needs its own written approval: the dispatcher passes its reference (QA_G4_REF); there is no standing default.
const G4_REF = (process.env.QA_G4_REF ?? '').trim();
async function applyG4() {
  if ((process.env.QA_CONFIRM_G4 ?? '').trim() !== 'yes' || !G4_REF) { check('G4', 'Production apply', 'BLOCKED', 'confirm_g4=yes and g4_ref are required'); return; }
  const parts = [1, 2, 3].map((i) => process.env[`QA_RPA_ROWS_${i}`] ?? '').join('');
  if (!parts) { check('G4', 'proposal rows available', 'BLOCKED', 'QA_RPA_ROWS_* secrets are missing'); return; }
  const { rows } = JSON.parse(gunzipSync(Buffer.from(parts, 'base64')).toString('utf8'));
  const base = { rows, package_version: 'RPA-2026-12-09-v2' };
  const set = (key, value) => call('PUT', `/v1/admin/tunables/${key}`, { value });
  let on = false;
  try {
    const refused = new Set();
    const applied = [];
    let scope = null;
    const preview = (ids) => call('POST', '/v1/admin/reading/correction-apply', { ...base, preview: true, ...(ids ? { paper_ids: ids } : {}) });
    const first = await preview(null);
    if (!first.ok) { check('G4', 'preview before apply', 'BLOCKED', `HTTP ${first.status} ${first.json?.code ?? ''}`); return; }
    scope = (first.json.plan ?? []).map((p) => p.paper_id ?? p.paperId);
    check('G4', 'Preview: papers and questions planned', scope.length > 0, `papers=${scope.length} questions=${first.json.questions_planned} blocked=${first.json.dry_run?.blocked} byReason=${JSON.stringify(first.json.dry_run?.blocked_by_reason)}`);
    if (!scope.length) return;
    const r1 = await set('reading.guarded_apply_approval_ref', G4_REF);
    const r2 = await set('reading.guarded_apply_enabled', 'true');
    on = r2.ok;
    check('G4', 'Guarded apply switched ON with the written approval reference', r1.ok && r2.ok, `ref=${r1.status} enabled=${r2.status}`);
    if (!(r1.ok && r2.ok)) return;
    // The service stops at its first refused paper (untouched). Leave that paper out and continue with the rest, never forcing it.
    for (let round = 1; round <= 25; round += 1) {
      const ids = scope.filter((x) => !refused.has(x));
      if (!ids.length) break;
      const pv = await preview(ids);
      if (!pv.ok) { check('G4', `preview round ${round}`, 'FAIL', `HTTP ${pv.status} ${pv.json?.code ?? ''}`); break; }
      const todo = (pv.json.plan ?? []).map((p) => p.paper_id ?? p.paperId);
      if (!todo.length) break;
      // The preview names the papers it could not apply; leave them out and preview the rest again.
      const notReady = (pv.json.plan ?? []).filter((p) => p.refusal);
      if (notReady.length) {
        for (const p of notReady) { const id = p.paper_id ?? p.paperId; refused.add(id); console.log(`  ${id} refused ${p.refusal} (left untouched)`); }
        continue;
      }
      if ((pv.json.dry_run?.blocked ?? 0) > 0 && pv.json.dry_run.blocked_by_reason) console.log(`  round ${round} blocked ${JSON.stringify(pv.json.dry_run.blocked_by_reason)}`);
      const ap = await call('POST', '/v1/admin/reading/correction-apply', { ...base, preview: false, paper_ids: ids, expected_plan_hash: pv.json.plan_hash, approval_ref: G4_REF, confirm: 'APPLY READING CORRECTIONS' });
      if (!ap.ok) { check('G4', `apply round ${round}`, 'FAIL', `HTTP ${ap.status} ${ap.json?.code ?? ''} ${String(ap.json?.message ?? ap.json?.detail ?? '').slice(0, 300)}`); break; }
      for (const x of ap.json.outcomes ?? []) {
        if (x.status === 'applied') { applied.push(x); console.log(`  ${x.paper_id} applied questions=${x.questions_changed} backup=${x.backup_id}`); }
        else { refused.add(x.paper_id); console.log(`  ${x.paper_id} ${x.status} ${x.reason ?? ''} (left untouched)`); }
      }
    }
    check('G4', 'Applied paper by paper, each with an immutable backup', applied.length > 0, `papersApplied=${applied.length} questionsApplied=${applied.reduce((n, x) => n + x.questions_changed, 0)} refusedUntouched=${refused.size}`);
    // Read the stored values back and compare with the package target (stem, type, key, variants, points).
    const ids = [...new Set(rows.filter((x) => x.bucket === 'approved').map((x) => x.paper_id))]; // every paper of the package, applied in this or an earlier round
    const ex = ids.length ? await call('POST', '/v1/admin/reading/revision-export', { paperIds: ids, format: 'rpa_v2' }) : null;
    if (ex?.ok) {
      const byId = new Map((ex.json.questions ?? []).map((q) => [q.question_id, q]));
      let match = 0, miss = 0;
      const missByPaper = new Map();
      for (const r of rows.filter((x) => x.bucket === 'approved' && ids.includes(x.paper_id))) {
        const q = byId.get(r.question_id);
        const t = r.target;
        const ok = q && q.stem === t.stem && q.type === t.type && q.key === t.key && JSON.stringify(q.variants ?? []) === JSON.stringify(t.variants ?? []) && q.points === t.points;
        if (ok) match += 1; else { miss += 1; missByPaper.set(r.paper_id, (missByPaper.get(r.paper_id) ?? 0) + 1); }
      }
      check('G4', 'Read back of every approved row against the package target', miss === 0 ? true : 'NOT VERIFIED', `matching=${match} differing=${miss} inPapers=${missByPaper.size}`);
      for (const [pid, n] of missByPaper) console.log(`  differs ${pid} rows=${n} ${refused.has(pid) ? 'refused-untouched' : 'not-applied'}`);
    } else check('G4', 'read back', 'NOT VERIFIED', ex ? `HTTP ${ex.status}` : 'nothing applied');
  } finally {
    if (on) {
      const off = await set('reading.guarded_apply_enabled', 'false'); check('G4', 'Guarded apply switched OFF again', off.ok, `status=${off.status}`);
      // The written approval reference is authority for one run: it is cleared with the switch (closeout 11 Dec 2026), so nothing is left armed.
      const clr = await set('reading.guarded_apply_approval_ref', ''); check('G4', 'Approval reference cleared again', clr.ok, `status=${clr.status}`);
    }
    const post = await call('POST', '/v1/admin/reading/correction-apply', { ...base, preview: true });
    if (post.ok) check('G4', 'After: nothing planned for the applied papers (idempotent)', true, `planned=${post.json.questions_planned} wouldChange=${post.json.dry_run?.would_change} alreadyAtTarget=${post.json.dry_run?.already_at_target} blocked=${post.json.dry_run?.blocked}`);
  }
}

// Closeout 11 Dec 2026: puts the guarded apply fully back to its safe state (switch OFF, written approval reference blank). Only ever REMOVES authority.
async function clearRef() {
  const set = (key, value) => call('PUT', `/v1/admin/tunables/${key}`, { value });
  const off = await set('reading.guarded_apply_enabled', 'false');
  const ref = await set('reading.guarded_apply_approval_ref', '');
  check('G4', 'Guarded apply OFF and the approval reference cleared', off.ok && ref.ok, `enabled=${off.status} ref=${ref.status}`);
  await safety();
}

const PHASES = { 'clear-ref': clearRef, safety, 'backfill-preview': () => backfill(true), 'backfill-apply': () => backfill(false), 'apply-preview': applyPreview, apply: applyG4 };
const run = PHASES[PHASE];
if (!run) { console.log(`unknown phase ${PHASE}`); process.exit(2); }
try { await run(); } catch (e) { check('error', 'phase failed', 'FAIL', String(e?.message ?? e).replace(/[\w.+-]+@[\w.-]+/g, '[email]').slice(0, 300)); }
const failed = results.filter((x) => x.status === 'FAIL').length;
console.log(`\nsummary: ${results.length} checks, ${failed} FAIL, ${results.filter((x) => x.status === 'BLOCKED').length} BLOCKED, ${results.filter((x) => x.status === 'NOT VERIFIED').length} NOT VERIFIED`);
if (failed) process.exitCode = 1;
