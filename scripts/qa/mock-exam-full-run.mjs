#!/usr/bin/env node
// Owner-ordered production run of the Mock Examination Centre (docs/MOCK-EXAM-CENTRE-2026-12-07.md sections 7 and 11).
// 8 Dec 2026 "create a test content set and run the full exam"; extended for the owner's final implementation brief v1.2
// (8 Dec 2026, sections 02-03: progressive results and release checks). Run on demand from Actions only, as phase
// `mock-exam-full` of the manual-dispatch workflow report-30nov-qa; never on a schedule, a push or a pull request.
// It needs the Centre in staff_only. It makes hidden "[MEC TEST]" copies of published practice content
// (POST /v1/admin/mock-exams/sets/test-copy; the sources are untouched), imports and publishes a test set, provisions
// disposable learners (staff-listed) and disposable mentors, and runs in parallel:
//   main  Personal Writing + Real Mentor: Listening answered from the approved key (30/42), Reading Part A answered
//         (18/42), so W4 asserts the exact raw, scaled and grade in the learner view; the personal Writing score shows
//         before Speaking; booking, Zoom, reminders, the overdue alert, then the final result, e-mail, PDF, dashboard.
//   SM    Standard Writing + Real Mentor (time zone, reschedule once, second refused, Writing visible before Speaking,
//         forfeit -> incomplete result).
//   SV    Standard Writing + Virtual Speaking (scores hidden while virtual Speaking waits or runs, launch route, closed by
//         admin -> incomplete result).
//   PV    Personal Writing + Virtual Speaking (a published Writing score stays hidden while virtual Speaking waits).
//   INV   technical failure at three stages (in Listening, after the written exam, after booking): a fresh Full Mock and
//         the upgrades are restored once, audited, never twice; an already-started set is never offered again.
//   CC    four simultaneous sitting requests on one Full Mock unit: exactly one succeeds, no duplicate debit.
// The two Standard Writing flows make two real Writing Assessment grades (the normal grading pipeline) on disposable
// learners; the personal assessments are marked by the admin. No payment is made. At the end it retires the set, purges
// every disposable account, deactivates the mentors and restores every setting it changed. Prints ids, states, scores
// and counts only.
//
// Completion flows (owner's development closeout brief of 10 Dec 2026, section 08 M1: "complete Standard + Virtual,
// Standard + Mentor, Personal + Virtual and Personal + Mentor integrations from entitlement to report ... use approved
// fixtures ... no fresh Speaking QA"). They run ONLY when named, with the environment variable MEC_FLOWS (comma list, e.g.
// MEC_FLOWS=smf,svf,pvf; unset = the nine flows above, exactly as before):
//   SMF   Standard Writing + Real Mentor taken to the FULL four-score result: mentor appointment, completion, published
//         Speaking assessment, final result, PDF, e-mail once, dashboard equal.
//   SVF   Standard Writing + Virtual Speaking taken to the full four-score result: the virtual session is started and then
//         completed with the staff test fixture POST /v1/admin/mock-exams/sittings/{id}/test-fixture/virtual-speaking
//         (admin-only, MEC-TEST sets only, refused while the Centre is public; it writes only what a finished session
//         writes and runs the real sync, so the score release, result record, PDF, e-mail and dashboard are the real ones).
//   PVF   Personal Writing + Virtual Speaking taken to the full four-score result the same way.
// SMF and SVF make two real Writing Assessment grades (the normal pipeline); PVF is marked by the admin. No live-voice
// session and no Speaking provider call is made.
//   node scripts/qa/mock-exam-full-run.mjs
import { randomBytes } from 'node:crypto';
import { pathToFileURL } from 'node:url';
import { writeFileSync } from 'node:fs';
import { API_URL, ENDPOINTS } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, checks: [], info: {}, notCovered: [], cleanup: [] };
function check(ref, name, pass, detail = '') {
  report.checks.push({ ref, name, pass: Boolean(pass), detail });
  console.log(`${pass ? 'PASS' : 'FAIL'}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}
const code = (r) => r?.json?.code ?? r?.json?.errorCode ?? r?.json?.error?.code ?? '';
const brief = (r) => `HTTP ${r.status} ${code(r)}`.trim();
const minutesBetween = (a, b) => (Date.parse(a) - Date.parse(b)) / 60_000;

// The approved calibration (docs/SCORING.md), re-derived here so the run checks the platform against it, not against itself.
const rawToScaled = (raw) => Math.round(raw <= 30 ? (raw * 350) / 30 : 350 + ((raw - 30) * 150) / 12);
const reported = (scaled) => Math.round(scaled / 10) * 10;
const gradeOf = (s) => (s >= 450 ? 'A' : s >= 350 ? 'B' : s >= 300 ? 'C+' : s >= 200 ? 'C' : s >= 100 ? 'D' : 'E');

/** One signed-in session (admin or learner) with JSON and multipart calls; renews itself on 401. `around` wraps every sign-in it makes
 *  (the first and each renewal): the disposable approver passes a wrapper that is on the device exemption list only while it signs in. */
async function session(email, password, deviceId, around = (run) => run()) {
  const base = { 'X-OET-Client-Platform': 'web', 'X-OET-Device-Id': deviceId };
  let token = null;
  const signIn = () => around(async () => {
    const r = await fetch(`${API_URL}${ENDPOINTS.signIn}`, {
      method: 'POST', headers: { ...base, 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password, rememberMe: false }),
    });
    const body = await r.json().catch(() => null);
    if (!r.ok || !body?.accessToken) throw new Error(`sign-in HTTP ${r.status} ${body?.code ?? ''}`.trim());
    token = body.accessToken;
  });
  await signIn();
  async function raw(method, path, init) {
    for (let attempt = 0; ; attempt += 1) {
      const r = await fetch(`${API_URL}${path}`, { method, ...init, headers: { ...base, ...(init.headers || {}), Authorization: `Bearer ${token}` } });
      if (r.status === 401 && attempt === 0) { await signIn(); continue; }
      if (r.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      return r;
    }
  }
  async function call(method, path, payload, headers = {}) {
    const r = await raw(method, path, {
      headers: { 'Content-Type': 'application/json', ...headers }, body: payload === undefined ? undefined : JSON.stringify(payload),
    });
    return { ok: r.ok, status: r.status, json: await r.json().catch(() => null) };
  }
  call.raw = raw;
  return call;
}

async function must(r, what) {
  if (!r.ok) throw new Error(`${what}: ${brief(r)} ${r.json?.message ?? r.json?.detail ?? ''}`.trim());
  return r.json;
}

/** One second of silence as a WAV (the voice-feedback file). */
function silentWav() {
  const rate = 8000; const n = rate; const b = Buffer.alloc(44 + n * 2);
  b.write('RIFF', 0); b.writeUInt32LE(36 + n * 2, 4); b.write('WAVE', 8); b.write('fmt ', 12); b.writeUInt32LE(16, 16);
  b.writeUInt16LE(1, 20); b.writeUInt16LE(1, 22); b.writeUInt32LE(rate, 24); b.writeUInt32LE(rate * 2, 28); b.writeUInt16LE(2, 32);
  b.writeUInt16LE(16, 34); b.write('data', 36); b.writeUInt32LE(n * 2, 40);
  return b;
}

const LETTER = [
  'Dear Doctor,', '',
  'Re: Test patient',
  'I am writing to refer this patient for your assessment and further management. This letter is a staff test of the Mock Examination Centre and contains no clinical content.',
  'The patient presented with the symptoms recorded in the case notes. Relevant findings, history and current medication are summarised in the case notes provided.',
  'I would be grateful if you could review the patient and advise on further management.',
  'Should there be any queries, kindly do not hesitate to contact me.', '',
  'Yours sincerely,', 'Doctor',
].join('\n');

/** A letter built from the task's own case notes, so the Standard route's real grader has something it can score. */
function letterFromTask(task) {
  const notes = (task?.caseNotes || []).map((n) => String(n).replace(/\s+/g, ' ').trim()).filter(Boolean);
  if (notes.length === 0) return LETTER;
  const recipient = String(task?.recipient || 'Doctor').split('\n')[0].trim() || 'Doctor';
  const sentence = (n) => (/[.!?]$/.test(n) ? n : `${n}.`);
  const body = [];
  let words = 0;
  for (const n of notes) {
    const s = sentence(n.charAt(0).toUpperCase() + n.slice(1));
    words += s.split(' ').length;
    body.push(s);
    if (words > 190) break;
  }
  const third = Math.max(1, Math.ceil(body.length / 3));
  return [
    `Dear ${recipient},`, '',
    'Re: Patient referral', '',
    'I am writing to refer this patient to you for further assessment and management.', '',
    body.slice(0, third).join(' '), '',
    body.slice(third, third * 2).join(' '), '',
    body.slice(third * 2).join(' '), '',
    'I would be grateful if you could assess the patient and advise on further management.', '',
    'Should there be any queries, kindly do not hesitate to contact me.', '',
    'Yours sincerely,', '', 'Doctor',
  ].filter((line, i, all) => !(line === '' && all[i - 1] === '')).join('\n');
}

async function sitting(call, id) { return must(await call('GET', `/v1/mock-exams/sittings/${id}`), 'read sitting'); }
const section = (view, component) => (view?.sections || []).find((s) => s.component === component) || {};
const hidden = (s) => s.scaledScore == null && s.rawScore == null && s.grade == null && s.scoreReleased !== true;

async function waitFor(what, fn, { tries = 40, every = 15_000 } = {}) {
  for (let i = 0; i < tries; i += 1) {
    const v = await fn();
    if (v) return v;
    await sleep(every);
  }
  throw new Error(`timed out waiting for ${what}`);
}
const settle = (promise) => promise.catch(() => null);

const DEFAULT_FLOWS = ['main', 'sm', 'sv', 'pv', 'inv1', 'inv2', 'inv3', 'cc', 'tb'];
const COMPLETION_FLOWS = ['smf', 'svf', 'pvf'];

export async function main() {
  const requested = (process.env.MEC_FLOWS || '').split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
  const unknownFlows = requested.filter((f) => ![...DEFAULT_FLOWS, ...COMPLETION_FLOWS].includes(f));
  if (unknownFlows.length) throw new Error(`unknown MEC_FLOWS entries: ${unknownFlows.join(', ')}`);
  const active = requested.length ? [...new Set(requested)] : DEFAULT_FLOWS;
  const runs = (name) => active.includes(name);
  report.info.flows = active;
  const admin = await session(process.env.OET_ADMIN_EMAIL, process.env.OET_ADMIN_PASSWORD, deriveDeviceId(`${RUN_KEY}:mec-admin`));
  const ciLearner = (process.env.OET_CI_LEARNER_EMAIL || '').trim();
  const users = [];
  const mentors = [];
  const restore = [];
  let setId = null;
  let approverId = null;
  const exemptedLearnerIds = [];
  // Declared outside the try so the cleanup in the finally block can use them too.
  const EXEMPT_DISPOSABLE = process.env.MEC_EXEMPT_DISPOSABLE === 'yes';
  const exemptList = async () => {
    const rs = await must(await admin('GET', '/v1/admin/runtime-settings'), 'read the device exemption list');
    return String(rs.security?.deviceVerificationExemptEmails ?? '').split(',').map((x) => x.trim()).filter(Boolean);
  };
  try {
    const status = await (await fetch(`${API_URL}/v1/mock-exams/status`)).json().catch(() => null);
    report.info.mode = status?.releaseMode ?? null;
    if (status?.releaseMode !== 'staff_only') throw new Error(`release mode is ${status?.releaseMode}; this run needs staff_only`);

    // Since the 10 Dec 2026 Free Trial launch, IP intelligence marks a GitHub runner's address as a high-risk network, so EVERY fresh
    // account (disposable learner or the second admin) is asked for a device e-mail code at its first sign-in. A throwaway account cannot
    // read mail, so the run can only proceed if its own disposable e-mail is on the device-verification exemption list. That list is a
    // security setting, so it is changed ONLY when the dispatcher chose exempt_disposable_accounts=yes (the owner's decision); each added
    // address is removed again in the cleanup. Without the choice the run stops at the first fresh sign-in and says so.
    // The saved list is ONE setting of at most 2000 characters. Learners go on it through the audited per-account control (one entry, one lock, no
    // rewrite of the rest of the list) and stay for the run, because their flows sign in fresh many times at once (every signIn call and each renewal
    // after a 401) and the exemption is read at every fresh sign-in; the cleanup withdraws them one at a time. The disposable approver is an admin, which
    // the per-account control does not cover, so it is put on the list by address and only while it signs in.
    if (EXEMPT_DISPOSABLE) {
      // Read only, counts only (never an address): how full the shared list is when the run starts.
      const csv = (await exemptList()).join(',');
      console.log(`INFO  device-exemption list: ${csv ? csv.split(',').length : 0} entries, ${csv.length} of 2000 characters`);
    }
    const exemptLearner = async (userId) => {
      if (!EXEMPT_DISPOSABLE) return;
      exemptedLearnerIds.push(userId); // recorded first, so the cleanup also withdraws a half-applied add
      await must(await admin('POST', `/v1/admin/users/${userId}/security/device-exemption`, { exempt: true }), 'add the disposable device exemption');
    };
    const approverOnList = (email) => async (run) => {
      if (!EXEMPT_DISPOSABLE) return run();
      const edit = async (add) => {
        const list = (await exemptList()).filter((x) => x.toLowerCase() !== email.toLowerCase());
        if (add) list.push(email);
        await must(await admin('PUT', '/v1/admin/runtime-settings', { security: { deviceVerificationExemptEmails: list.join(',') } }), `${add ? 'add' : 'withdraw'} the approver device exemption`);
      };
      try {
        await edit(true);
        return await run();
      } finally {
        await edit(false).catch((e) => report.cleanup.push(`APPROVER DEVICE EXEMPTION NOT WITHDRAWN: ${String(e?.message ?? e).slice(0, 120)}`));
      }
    };
    const signInExplained = async (email, password, deviceId, around) => {
      try {
        return await session(email, password, deviceId, around);
      } catch (e) {
        if (!/device_verification_required/.test(String(e.message))) throw e;
        const rs = await admin('GET', '/v1/admin/runtime-settings');
        const sec = rs.json?.security ?? {};
        console.log(`INFO  device-gate: riskMode=${sec.riskMode} trustedDeviceRequired=${sec.trustedDeviceRequired} countryMode=${sec.countryAllowListMode} exemptionRequested=${EXEMPT_DISPOSABLE}`);
        throw new Error(`a fresh disposable account met the device e-mail-code step (IP intelligence flags the runner network); re-dispatch with exempt_disposable_accounts=yes only if the owner approves exempting throwaway test addresses for the run (${e.message})`);
      }
    };
    const setTunable = async (key, value) => must(await admin('PUT', `/v1/admin/tunables/${encodeURIComponent(key)}`, { value: String(value) }), `set ${key}`);
    const all = (await admin('GET', '/v1/admin/tunables')).json;
    const current = (key) => {
      const list = Array.isArray(all) ? all : all?.items ?? all?.tunables ?? [];
      const row = list.find((t) => t.key === key);
      return row ? (row.value ?? row.effectiveValue ?? row.current ?? null) : null;
    };
    const num = (key, fallback) => { const v = Number(current(key)); return Number.isFinite(v) && current(key) !== null && current(key) !== '' ? v : fallback; };

    // ── 1. Test content and set ───────────────────────────────────────────────
    // Approval is four-eyes: a different admin approves the set. The run reuses an approved/published test set, approves
    // one waiting in review, or prepares a new one.
    const setList = await must(await admin('GET', '/v1/admin/mock-exams/sets'), 'sets');
    const testSets = (setList.sets || []).map((x) => x.summary).filter((x) => String(x.code).startsWith('MEC-TEST-'));
    // Owner order (8 Dec 2026, "you can programmatically approve it"): the four-eyes approval is given by a disposable
    // second admin holding only mock_exams:manage, created for this one click and stripped at the end.
    const approveAsSecondAdmin = async (id) => {
      const email = `wqa-mec-approver-${RUN_KEY}@example.invalid`;
      const password = `Qa-${randomBytes(18).toString('base64url')}`; console.log(`::add-mask::${password}`);
      const u = await must(await admin('POST', ENDPOINTS.users, {
        name: `WQA mock-exam approver ${RUN_KEY}`, email, role: 'admin', professionId: null, mobileNumber: null, targetExamDate: null, password, sendInvite: false,
      }), 'approver account');
      approverId = u.id;
      await must(await admin('PUT', `/v1/admin/permissions/${u.id}`, { permissions: ['mock_exams:manage'] }), 'approver permission');
      const second = await signInExplained(email, password, deriveDeviceId(`${RUN_KEY}:mec-approver`), approverOnList(email));
      const t = await second('POST', `/v1/admin/mock-exams/sets/${id}/transition`, { action: 'approve' });
      check('C5', 'test set approved by a disposable second admin (four-eyes kept)', t.ok, brief(t) + (t.ok ? '' : ` ${t.json?.message ?? ''}`));
      if (!t.ok) throw new Error('second-admin approval refused');
    };
    let ready = testSets.find((x) => x.status === 'approved') ?? testSets.find((x) => x.status === 'published');
    if (!ready) {
      const waiting = testSets.find((x) => x.status === 'review');
      if (waiting) { await approveAsSecondAdmin(waiting.id); ready = { ...waiting, status: 'approved' }; }
    }
    if (!ready) {
      const copy = await must(await admin('POST', '/v1/admin/mock-exams/sets/test-copy', { profession: 'medicine' }), 'test copy');
      check('C1', 'hidden test copies created from published content', Boolean(copy.listeningPaperId && copy.readingPaperId && copy.writingScenarioId && copy.speakingMockSetId));
      report.info.copy = copy;
      const setCode = `MEC-TEST-${String(RUN_KEY).slice(-10)}`;
      const imported = await must(await admin('POST', '/v1/admin/mock-exams/sets/import', {
        manifest: {
          code: setCode, title: `Staff test set ${RUN_KEY}`, professions: ['medicine'],
          listeningPaperId: copy.listeningPaperId, readingPaperId: copy.readingPaperId,
          forms: [{ profession: 'medicine', writingScenarioId: copy.writingScenarioId, speakingMockSetId: copy.speakingMockSetId }],
          scoringMappingVersion: 'oet-2026', calibrationReference: `staff-test-${RUN_KEY}`,
          rubrics: { writing: 'writing-current', speaking: 'speaking-current' }, notes: 'Mock Exam Centre staff test set (harness).',
        },
      }), 'import set');
      const newId = imported?.summary?.id;
      const issues = imported?.summary?.validation?.issues ?? [];
      report.info.validationErrors = issues.filter((i) => i.severity === 'error').map((i) => i.code);
      check('C2', 'test set imported with zero validation errors', Boolean(newId) && report.info.validationErrors.length === 0, report.info.validationErrors.join(','));
      const t = await admin('POST', `/v1/admin/mock-exams/sets/${newId}/transition`, { action: 'submit_review' });
      check('C3', 'test set submitted for review', t.ok, brief(t));
      if (!t.ok) throw new Error('submit for review refused');
      await approveAsSecondAdmin(newId);
      ready = { id: newId, code: setCode, status: 'approved' };
    }
    setId = ready.id;
    report.info.set = { code: ready.code, status: ready.status };
    if (ready.status === 'approved') {
      const t = await admin('POST', `/v1/admin/mock-exams/sets/${setId}/transition`, { action: 'publish' });
      check('C4', 'approved test set published', t.ok, brief(t) + (t.ok ? '' : ` ${t.json?.message ?? ''}`));
      if (!t.ok) throw new Error('set publish refused');
    }

    // ── 2. Accounts, settings, mentors ────────────────────────────────────────
    const pw = () => { const p = `Qa-${randomBytes(18).toString('base64url')}`; console.log(`::add-mask::${p}`); return p; };
    const targetExamDate = new Date(Date.now() + 60 * 86_400_000).toISOString().slice(0, 10);
    const newLearner = async (key) => {
      const email = syntheticEmail(RUN_KEY, `mec-${key}`);
      const password = pw();
      const u = await must(await admin('POST', ENDPOINTS.users, {
        name: `WQA mock-exam ${key} ${RUN_KEY}`, email, role: 'learner', professionId: 'medicine', mobileNumber: null, targetExamDate, password, sendInvite: false,
      }), `create learner ${key}`);
      users.push(u.id);
      await exemptLearner(u.id);
      return { key, id: u.id, email, password };
    };
    const L = {};
    for (const key of active.map((f) => (f === 'main' ? 'full' : f))) L[key] = await newLearner(key);

    const defaults = {
      'mockexams.staff_emails': ciLearner,
      'mockexams.mentor_lead_minutes': num('mockexams.mentor_lead_minutes', 30),
      'mockexams.writing_reading_seconds': num('mockexams.writing_reading_seconds', 300),
      'mockexams.reschedule_min_notice_hours': num('mockexams.reschedule_min_notice_hours', 24),
      'mockexams.mentor_session_minutes': num('mockexams.mentor_session_minutes', 30),
      'mockexams.mentor_speaking_sla_minutes': num('mockexams.mentor_speaking_sla_minutes', 60),
    };
    for (const [key, value] of Object.entries(defaults)) restore.push([key, value]);
    report.info.previous = { ...defaults, 'mockexams.staff_emails': Boolean(current('mockexams.staff_emails')) };
    const sla = {
      standardMinutes: num('mockexams.standard_writing_sla_minutes', 15),
      personalHours: num('mockexams.personal_writing_sla_hours', 24),
      speakingMinutes: 15,
    };
    const interimEmails = String(current('mockexams.interim_result_emails') ?? 'true').toLowerCase() !== 'false';
    const zoomEnabled = String(current('mockexams.zoom_enabled') ?? 'true').toLowerCase() !== 'false';
    report.info.sla = sla;
    report.info.zoomEnabled = zoomEnabled;
    await setTunable('mockexams.staff_emails', [ciLearner, ...Object.values(L).map((x) => x.email)].filter(Boolean).join(','));
    await setTunable('mockexams.mentor_lead_minutes', 0);
    await setTunable('mockexams.writing_reading_seconds', 30);
    await setTunable('mockexams.reschedule_min_notice_hours', 0);
    await setTunable('mockexams.mentor_session_minutes', 20);
    await setTunable('mockexams.mentor_speaking_sla_minutes', sla.speakingMinutes);
    await sleep(25_000);

    const newMentor = async (key) => {
      const expert = await must(await admin('POST', ENDPOINTS.users, {
        name: `WQA mock-exam mentor ${key} ${RUN_KEY}`, email: syntheticEmail(RUN_KEY, `mec-mentor-${key}`), role: 'expert', professionId: 'medicine',
        mobileNumber: null, targetExamDate: null, password: pw(), sendInvite: false,
      }), `create mentor account ${key}`);
      users.push(expert.id);
      const m = await must(await admin('POST', '/v1/admin/mock-exams/mentors', { expertUserId: expert.id, displayName: `Test mentor ${key} ${RUN_KEY}`, professions: ['medicine'], isActive: true }), `mentor ${key}`);
      const mentorId = m.id ?? m.Id;
      mentors.push({ mentorId, expertId: expert.id, key });
      for (const d of [0, 1]) {
        const day = new Date(Date.now() + d * 86_400_000).getUTCDay();
        await must(await admin('POST', `/v1/admin/mock-exams/mentors/${mentorId}/availability/rules`, { dayOfWeek: day, startTime: '00:00', endTime: '23:30' }), 'availability');
      }
      return mentorId;
    };
    const mentorA = await newMentor('a');
    const mentorB = await newMentor('b');
    const mentorC = await newMentor('c');
    check('M1', 'three disposable mentors with availability', Boolean(mentorA && mentorB && mentorC));
    const mentorD = runs('smf') ? await newMentor('d') : null;

    const grant = async (learner, kinds) => {
      for (const kind of kinds) {
        await must(await admin('POST', '/v1/admin/mock-exams/grants', { userIdOrEmail: learner.id, kind, quantity: 1, validityDays: 7, reason: `Mock Exam Centre full run ${RUN_KEY}` }), `grant ${kind}`);
      }
    };
    const signIn = (learner) => signInExplained(learner.email, learner.password, deriveDeviceId(`${RUN_KEY}:mec-${learner.key}`));
    const detailOf = async (sid) => must(await admin('GET', `/v1/admin/mock-exams/sittings/${sid}`), 'admin detail');
    /** Waits for the Standard Writing score; a failed grade ends the wait at once with its reason (admin view). */
    const standardWritingScored = async (me, sid) => {
      for (let i = 0; i < 70; i += 1) {
        const v = await sitting(me, sid);
        if (section(v, 'writing').state === 'scored') return v;
        const d = await detailOf(sid);
        const ws = (d.sections || []).find((x) => x.component === 'writing') || {};
        if (ws.failureReason || (d.events || []).some((e) => e.kind === 'writing_assessment_failed')) {
          throw new Error(`Standard Writing assessment failed: ${ws.failureReason ?? 'writing_assessment_failed'}`);
        }
        await sleep(30_000);
      }
      throw new Error('timed out waiting for Standard Writing score');
    };
    const messagesOf = async (sid, kind) => ((await detailOf(sid)).messages || []).filter((m) => m.kind === kind);
    // The policy endpoint sits behind the release gate, so a staff-listed learner reads it (an admin is not staff-listed).
    const policy = await must(await (await signIn(Object.values(L)[0]))('GET', '/v1/mock-exams/policy'), 'policy');
    const policyVersion = policy.version ?? policy.policyVersion;

    // ── Answer keys of the test papers (admin structure; the learner never sees them) ──
    const keyCache = new Map();
    const listeningKey = async (paperId, target) => {
      const cacheKey = `L:${paperId}:${target}`;
      if (keyCache.has(cacheKey)) return keyCache.get(cacheKey);
      const doc = await must(await admin('GET', `/v1/admin/papers/${encodeURIComponent(paperId)}/listening/structure`), 'listening structure');
      const qs = doc.questions || [];
      const simple = (a) => typeof a === 'string' && a.trim() !== '' && !/[/()[\]|;]/.test(a);
      const mcq = qs.filter((q) => q.type === 'multiple_choice_3' && simple(q.correctAnswer));
      const shortAnswer = qs.filter((q) => q.type !== 'multiple_choice_3' && simple(q.correctAnswer));
      // Keyed by question NUMBER: the attempt knows its questions by their relational ids, which differ from the authored
      // ids, so lrw maps each number to the learner's own question id. An MCQ answer is sent as its option KEY (A/B/C).
      const mcqKey = (q) => {
        const a = q.correctAnswer.trim();
        if (/^[A-Ca-c]$/.test(a)) return a.toUpperCase();
        const i = (q.options || []).findIndex((o) => String(typeof o === 'string' ? o : o?.text ?? '').trim().toLowerCase() === a.toLowerCase());
        return i >= 0 ? String.fromCharCode(65 + i) : null;
      };
      const answers = {};
      let raw = 0;
      for (const q of [...mcq, ...shortAnswer]) {
        const p = q.points ?? 1;
        if (raw + p > target || q.number == null) continue;
        const value = q.type === 'multiple_choice_3' ? mcqKey(q) : q.correctAnswer;
        if (!value) continue;
        answers[q.number] = value;
        raw += p;
        if (raw === target) break;
      }
      const key = { answers, raw, max: qs.reduce((s, q) => s + (q.points ?? 1), 0) };
      keyCache.set(cacheKey, key);
      return key;
    };
    const readingKey = async (paperId, target) => {
      const doc = await must(await admin('GET', `/v1/admin/papers/${encodeURIComponent(paperId)}/reading/structure`), 'reading structure');
      const parts = doc.parts || [];
      const partA = parts.find((p) => p.partCode === 'A');
      const all = parts.flatMap((p) => [...(p.sections || []).flatMap((s) => s.questions || []), ...(p.questions || [])]);
      const qs = partA ? [...(partA.sections || []).flatMap((s) => s.questions || []), ...(partA.questions || [])] : [];
      const answers = [];
      let raw = 0;
      for (const q of qs) {
        let v;
        try { v = JSON.parse(q.correctAnswerJson); } catch { v = q.correctAnswerJson; }
        if (Array.isArray(v)) v = v.find((x) => typeof x === 'string' && x.trim());
        if (typeof v !== 'string' || !v.trim()) continue;
        const p = q.points ?? 1;
        if (raw + p > target) continue;
        answers.push([q.id, JSON.stringify(v)]);
        raw += p;
        if (raw === target) break;
      }
      return { answers, raw, max: all.reduce((s, q) => s + (q.points ?? 1), 0) };
    };

    /**
     * One timed written exam: equipment check, Listening, Reading, Writing. Listening and Reading are answered from the
     * approved key up to the given raw scores (null = left blank). Checks that no score is shown while it runs.
     */
    const lrw = async (p, me, sid, { listenTarget = null, readTarget = null } = {}) => {
      const out = {};
      await must(await me('POST', `/v1/mock-exams/sittings/${sid}/equipment-check`, {
        audioPlayed: true, headphonesConfirmed: true, microphoneWorking: true, screenSizeOk: true, connectionOk: true, userAgent: 'mec-harness', screenWidth: 1440, screenHeight: 900,
      }), `${p}equipment check`);
      const started = await must(await me('POST', `/v1/mock-exams/sittings/${sid}/start`), `${p}start`);
      out.started = started;
      await must(await me('POST', '/v1/listening-pathway/audio-check', { outcome: 'clear', volumeLevel: 70 }), `${p}listening sound check`);
      const lLaunch = await must(await me('POST', `/v1/mock-exams/sittings/${sid}/launch/listening`), `${p}launch listening`);
      const lq = new URL(lLaunch.launchRoute, 'https://x').searchParams;
      const lAttempt = await must(await me('POST', `/v1/listening-papers/papers/${lq.get('paperId')}/attempts`, {
        mode: 'exam', mockAttemptId: lq.get('mockAttemptId'), mockSectionId: lq.get('mockSectionId'),
      }), `${p}start listening attempt`);
      out.lAttemptId = lAttempt.attemptId;
      out.lKey = listenTarget == null ? { answers: {}, raw: 0, max: 42 } : await listeningKey(lq.get('paperId'), listenTarget);
      const lSession = await must(await me('GET', `/v1/listening-papers/papers/${encodeURIComponent(lq.get('paperId'))}/session?mode=exam&attemptId=${encodeURIComponent(lAttempt.attemptId)}`), `${p}listening session`);
      const idByNumber = new Map((lSession.questions || []).map((q) => [String(q.number), q.id]));
      const lAnswers = {};
      for (const [number, value] of Object.entries(out.lKey.answers)) if (idByNumber.has(String(number))) lAnswers[idByNumber.get(String(number))] = value;
      if (listenTarget != null) check(`${p}L0`, `Listening answers mapped to the attempt's questions (${Object.keys(lAnswers).length} from the approved key)`, Object.keys(lAnswers).length === Object.keys(out.lKey.answers).length, `${Object.keys(lAnswers).length}/${Object.keys(out.lKey.answers).length}`);
      const lSubmit = await me('POST', `/v1/listening-papers/attempts/${lAttempt.attemptId}/submit`, { answers: lAnswers }, { 'Idempotency-Key': `listening-submit:${lAttempt.attemptId}` });
      check(`${p}L1`, 'Listening submitted; no score or answers shown at submission', lSubmit.ok && lSubmit.json?.reviewLocked === true, brief(lSubmit));
      const lReview = await me('GET', `/v1/listening-papers/attempts/${lAttempt.attemptId}/review`);
      check(`${p}L2`, 'Listening review locked while the sitting is open', !lReview.ok && code(lReview) === 'mock_exam_review_locked', brief(lReview));
      const afterL = await waitFor('Listening score', async () => { const v = await sitting(me, sid); return section(v, 'listening').state === 'scored' ? v : null; }, { tries: 20, every: 6_000 });
      check(`${p}L3`, 'Listening scored by the engine; Reading now open', section(afterL, 'reading').state === 'ready', section(afterL, 'reading').state);
      check(`${p}L4`, 'no Listening score shown while the timed exam runs', hidden(section(afterL, 'listening')), JSON.stringify({ s: section(afterL, 'listening').scaledScore, r: section(afterL, 'listening').scoreReleased }));

      const rLaunch = await must(await me('POST', `/v1/mock-exams/sittings/${sid}/launch/reading`), `${p}launch reading`);
      const rq = new URL(rLaunch.launchRoute, 'https://x').searchParams;
      const rAttempt = await must(await me('POST', `/v1/reading-papers/papers/${rq.get('paperId')}/attempts?mockAttemptId=${encodeURIComponent(rq.get('mockAttemptId'))}&mockSectionId=${encodeURIComponent(rq.get('mockSectionId'))}`), `${p}start reading attempt`);
      out.rAttemptId = rAttempt.attemptId;
      out.rKey = readTarget == null ? { answers: [], raw: 0, max: 42 } : await readingKey(rq.get('paperId'), readTarget);
      let saveFailures = 0;
      for (const [qid, value] of out.rKey.answers) {
        const s = await me('PUT', `/v1/reading-papers/attempts/${rAttempt.attemptId}/answers/${encodeURIComponent(qid)}`, { userAnswerJson: value });
        if (!s.ok) saveFailures += 1;
      }
      if (readTarget != null) check(`${p}R0`, `Reading answers saved (${out.rKey.answers.length} from the approved key)`, saveFailures === 0, `${saveFailures} refused`);
      const rSubmit = await me('POST', `/v1/reading-papers/attempts/${rAttempt.attemptId}/submit`, undefined, { 'Idempotency-Key': `reading-submit:${rAttempt.attemptId}` });
      check(`${p}R1`, 'Reading submitted', rSubmit.ok, brief(rSubmit) + (rSubmit.ok ? '' : ` ${rSubmit.json?.message ?? ''}`));
      const rReview = await me('GET', `/v1/reading-papers/attempts/${rAttempt.attemptId}/review`);
      check(`${p}R2`, 'Reading review locked while the sitting is open', !rReview.ok, brief(rReview));
      const afterR = await waitFor('Reading score', async () => { const v = await sitting(me, sid); return section(v, 'reading').state === 'scored' ? v : null; }, { tries: 20, every: 6_000 });
      check(`${p}R3`, 'Reading scored; Writing now open', section(afterR, 'writing').state === 'ready', section(afterR, 'writing').state);
      check(`${p}R4`, 'no Listening or Reading score shown while Writing is still to come', hidden(section(afterR, 'listening')) && hidden(section(afterR, 'reading')));

      const wStart = await must(await me('POST', `/v1/mock-exams/sittings/${sid}/writing/start`), `${p}start writing`);
      const earlySave = await me('PUT', `/v1/mock-exams/sittings/${sid}/writing`, { text: 'x', baseRevision: 0 });
      check(`${p}W1`, 'typing refused during the reading time', !earlySave.ok && code(earlySave) === 'mock_exam_writing_reading_time', brief(earlySave));
      const w = await me('GET', `/v1/mock-exams/sittings/${sid}/writing`);
      const task = w.json?.task ?? wStart?.task;
      const letter = letterFromTask(task);
      const readingEnds = Date.parse(w.json?.readingEndsAt ?? wStart?.readingEndsAt ?? '') || Date.now() + 35_000;
      await sleep(Math.max(0, readingEnds - Date.now()) + 3_000);
      const saved = await must(await me('PUT', `/v1/mock-exams/sittings/${sid}/writing`, { text: letter, baseRevision: 0 }), `${p}save letter`);
      check(`${p}W2`, 'letter autosaved', saved.revision === 1);
      await must(await me('POST', `/v1/mock-exams/sittings/${sid}/writing/submit`, { text: letter, baseRevision: saved.revision, trigger: 'manual' }), `${p}submit letter`);
      const afterW = await sitting(me, sid);
      check(`${p}W3`, 'Writing submitted for assessment; the written exam is complete', section(afterW, 'writing').state === 'assessing' && Boolean(afterW.lrwCompletedAt), section(afterW, 'writing').state);
      out.afterW = afterW;
      out.reference = afterW.reference;
      return out;
    };

    /** The expected Listening/Reading figures (approved mapping) and whether the learner view shows exactly them. */
    const expectLR = (view, run) => {
      const exp = (raw) => ({ raw, scaled: reported(rawToScaled(raw)), grade: gradeOf(reported(rawToScaled(raw))) });
      const eL = exp(run.lKey.raw);
      const eR = exp(run.rKey.raw);
      const sL = section(view, 'listening');
      const sR = section(view, 'reading');
      const ok = sL.scoreReleased === true && sL.rawScore === eL.raw && sL.scaledScore === eL.scaled && sL.grade === eL.grade
        && sR.scoreReleased === true && sR.rawScore === eR.raw && sR.scaledScore === eR.scaled && sR.grade === eR.grade;
      return { ok, eL, eR, detail: `Listening ${sL.rawScore}/${sL.rawMax} -> ${sL.scaledScore} ${sL.grade} (key ${eL.raw} -> ${eL.scaled} ${eL.grade}); Reading ${sR.rawScore}/${sR.rawMax} -> ${sR.scaledScore} ${sR.grade} (key ${eR.raw} -> ${eR.scaled} ${eR.grade})` };
    };

    const slotsFor = async (me, sid, mentorId) => {
      const slots = await must(await me('GET', `/v1/mock-exams/sittings/${sid}/speaking/slots`), 'slots');
      return (slots.slots || []).filter((s) => s.mentorId === mentorId);
    };
    const bookSlot = async (me, sid, mentorId, slot, timezone = 'UTC') => must(await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/book`,
      { mentorId, startUtc: slot.startUtc, acceptPolicy: true, policyVersion, timezone }), 'book');

    /** Admin marks a personal Writing assessment (draft, voice feedback, publish). */
    const markPersonalWriting = async (p, reference, scaledScore) => {
      const wq = await must(await admin('GET', '/v1/admin/mock-exams/assessments?component=writing'), 'writing queue');
      const wa = (wq.items || []).find((a) => a.reference === reference);
      check(`${p}A1`, 'personal Writing assessment queued for the assessor', Boolean(wa));
      if (!wa) throw new Error('personal Writing assessment missing');
      await must(await admin('PUT', `/v1/admin/mock-exams/assessments/${wa.id}/draft`, {
        criteria: { purpose: 2, content: 5, conciseness_clarity: 5, genre_style: 5, organisation_layout: 5, language: 5 }, scaledScore,
        writtenFeedback: 'Staff test feedback: the letter states its purpose but omits the clinical details from the case notes. Add the relevant findings and medication.',
      }), 'writing draft');
      const noVoice = await admin('POST', `/v1/admin/mock-exams/assessments/${wa.id}/publish`);
      check(`${p}A2`, 'Writing feedback cannot be published without voice feedback', !noVoice.ok && code(noVoice) === 'mock_exam_voice_required', brief(noVoice));
      const form = new FormData();
      form.append('file', new Blob([silentWav()], { type: 'audio/wav' }), 'feedback.wav');
      const up = await admin.raw('POST', `/v1/admin/mock-exams/assessments/${wa.id}/files/voice?durationSeconds=1`, { body: form });
      check(`${p}A3`, 'voice feedback uploaded', up.ok, `HTTP ${up.status}`);
      const pub = await admin('POST', `/v1/admin/mock-exams/assessments/${wa.id}/publish`);
      check(`${p}A4`, 'Writing assessment published', pub.ok, brief(pub));
      return wa.id;
    };

    const resultEmailSent = async (sid) => settle(waitFor('result e-mail sent', async () => {
      const m = await messagesOf(sid, 'result_ready');
      return m.length > 0 && m.every((x) => x.status === 'sent') ? m : null;
    }, { tries: 24, every: 15_000 }));
    const sameResult = (a, b) => Boolean(a && b) && a.status === b.status
      && ['listening', 'reading'].every((k) => a[k]?.raw === b[k]?.raw && a[k]?.scaled === b[k]?.scaled && a[k]?.grade === b[k]?.grade)
      && ['writing', 'speaking'].every((k) => a[k]?.scaled === b[k]?.scaled && a[k]?.grade === b[k]?.grade);
    const pdfOf = async (me, sid) => {
      const pdf = await me.raw('GET', `/v1/mock-exams/sittings/${sid}/result/pdf`, {});
      const bytes = Buffer.from(await pdf.arrayBuffer());
      return { ok: pdf.ok && bytes.subarray(0, 4).toString() === '%PDF', detail: `HTTP ${pdf.status}, ${bytes.length} bytes` };
    };
    const balance = async (me, kind) => ((await must(await me('GET', '/v1/mock-exams/dashboard'), 'dashboard')).balances || []).find((b) => b.kind === kind) || {};

    // ── 3a. Main: Personal Writing + Real Mentor, Listening/Reading answered from the approved key ─────────────────
    const flowMain = async () => {
      const learner = L.full;
      await grant(learner, ['full_mock', 'writing_personal', 'speaking_mentor']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const created = await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'personal', speakingRoute: 'mentor', timezone: 'UTC' }), 'create sitting');
      const sid = created.id;
      const setVersion = (await detailOf(sid)).view?.setVersion ?? '';
      check('X1', 'sitting created on the test set (Personal Writing + Real Mentor)', Boolean(sid) && created.writingRoute === 'personal' && created.speakingRoute === 'mentor' && setVersion.startsWith('MEC-TEST-'), setVersion);
      const tooEarly = await me('POST', `/v1/mock-exams/sittings/${sid}/start`);
      check('X2', 'start refused before the equipment check', !tooEarly.ok && code(tooEarly) === 'mock_exam_equipment_required', brief(tooEarly));
      const run = await lrw('', me, sid, { listenTarget: 30, readTarget: 18 });
      check('X3', 'timed exam started; Listening open, the rest locked', run.started.state === 'in_progress'
        && section(run.started, 'listening').state === 'ready' && section(run.started, 'reading').state === 'locked');
      report.info.keys = { listening: { raw: run.lKey.raw, max: run.lKey.max }, reading: { raw: run.rKey.raw, max: run.rKey.max } };

      // W4 (owner brief v1.2): the actual Listening/Reading raw and scaled scores against the approved key and mapping,
      // shown to the candidate straight after the written exam on the Real Mentor route.
      const lr = expectLR(run.afterW, run);
      check('W4', 'learner view shows the exact Listening and Reading raw, scaled score and grade straight after the written exam', lr.ok
        && run.lKey.raw === 30 && run.rKey.raw === 18, lr.detail);
      const adminSections = (await detailOf(sid)).sections || [];
      const aL = adminSections.find((s) => s.component === 'listening') || {};
      const aR = adminSections.find((s) => s.component === 'reading') || {};
      check('W5', 'the canonical section record holds the same figures', aL.rawScore === lr.eL.raw && aL.scaledScore === lr.eL.scaled && aR.rawScore === lr.eR.raw && aR.scaledScore === lr.eR.scaled,
        `admin L ${aL.rawScore}/${aL.scaledScore}, R ${aR.rawScore}/${aR.scaledScore}`);
      check('W6', 'no Writing or Speaking score yet', section(run.afterW, 'writing').scaledScore == null && section(run.afterW, 'speaking').scaledScore == null && !run.afterW.result);

      // Speaking appointment (real mentor)
      const slots = await slotsFor(me, sid, mentorA);
      check('S1', 'mentor slots offered after the written exam', slots.length > 0, `${slots.length} slots`);
      const noPolicy = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/book`, { mentorId: mentorA, startUtc: slots[0].startUtc, acceptPolicy: false, policyVersion: null, timezone: 'UTC' });
      check('S2', 'booking refused without accepting the policy', !noPolicy.ok && code(noPolicy) === 'mock_exam_policy_not_accepted', brief(noPolicy));
      const booked = await bookSlot(me, sid, mentorA, slots[0]);
      const bookingId = booked.booking?.id;
      check('S3', 'Speaking appointment booked', Boolean(bookingId) && booked.booking?.status === 'confirmed', booked.booking?.startUtc);
      const again = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/book`, { mentorId: mentorA, startUtc: slots[0].startUtc, acceptPolicy: true, policyVersion, timezone: 'UTC' });
      check('S4', 'a second booking is refused (no double booking)', !again.ok, brief(again));
      const earlyDone = await admin('POST', `/v1/admin/mock-exams/bookings/${bookingId}/complete`);
      check('S5', 'completion refused before the session has taken place', !earlyDone.ok && code(earlyDone) === 'mock_exam_booking_not_started', brief(earlyDone));
      const confirmations = await messagesOf(sid, 'booking_confirmed');
      check('B1', 'booking confirmation e-mails queued for candidate and mentor', confirmations.length >= 2, `${confirmations.length} (${confirmations.map((m) => m.status).join(',')})`);
      if (zoomEnabled) {
        const zoom = await settle(waitFor('Zoom meeting', async () => {
          const b = ((await detailOf(sid)).bookings || []).find((x) => x.id === bookingId);
          return b && (b.zoomStatus === 'created' || b.zoomStatus === 'failed') ? b : null;
        }, { tries: 16, every: 15_000 }));
        check('B2', 'a real Zoom meeting is created for the appointment', zoom?.zoomStatus === 'created' && zoom?.hasJoinUrl === true, zoom ? `${zoom.zoomStatus}${zoom.zoomError ? ` ${zoom.zoomError}` : ''}` : 'still pending');
      } else {
        report.notCovered.push('Zoom meeting creation: mockexams.zoom_enabled is off');
      }
      const minutesToStart = minutesBetween(booked.booking.startUtc, new Date().toISOString());
      if (minutesToStart <= 59) {
        const reminders = await settle(waitFor('reminder', async () => { const m = await messagesOf(sid, 'reminder'); return m.length >= 2 ? m : null; }, { tries: 16, every: 15_000 }));
        check('B3', 'appointment reminders queued for candidate and mentor', (reminders?.length ?? 0) >= 2, `${reminders?.length ?? 0}`);
      } else {
        report.notCovered.push(`appointment reminder: the booked slot starts in ${Math.round(minutesToStart)} min, after the 60-minute reminder window`);
      }

      // Personal Writing marked while the appointment time arrives: its score shows before Speaking (brief section 02).
      const waId = await markPersonalWriting('', run.reference, 300);
      const midway = await sitting(me, sid);
      const mw = section(midway, 'writing');
      check('A5', 'Writing score and feedback shown as soon as published, before Speaking; no final result yet', mw.scaledScore === 300 && mw.grade === 'C+'
        && Boolean(mw.feedback?.written) && mw.feedback?.hasVoice === true && !midway.result && section(midway, 'speaking').scaledScore == null && midway.state !== 'published',
        `${mw.scaledScore} ${mw.grade}, state ${midway.state}`);
      const stillLocked = await me('GET', `/v1/listening-papers/attempts/${run.lAttemptId}/review`);
      check('A6', 'answer keys stay locked until the final result', !stillLocked.ok && code(stillLocked) === 'mock_exam_review_locked', brief(stillLocked));
      if (interimEmails) {
        const ready = await messagesOf(sid, 'assessment_ready');
        check('A7', 'one "assessment ready" e-mail for the Writing score (no score in the e-mail)', ready.length === 1, `${ready.length}`);
      }
      const det = await detailOf(sid);
      const wAssess = (det.assessments || []).find((a) => a.id === waId) || {};
      check('A8', `personal Writing deadline is ${sla.personalHours} h after submission`, Math.abs(minutesBetween(wAssess.dueAt, wAssess.submittedAt) - sla.personalHours * 60) <= 2,
        `${Math.round(minutesBetween(wAssess.dueAt, wAssess.submittedAt))} min`);

      const startMs = Date.parse(booked.booking.startUtc);
      const waitMs = startMs + 10.5 * 60_000 - Date.now();
      report.info.speakingWaitMinutes = Math.round(waitMs / 60_000);
      console.log(`waiting ${report.info.speakingWaitMinutes} min for the Speaking appointment to pass`);
      if (waitMs > 0) await sleep(waitMs);
      const done = await admin('POST', `/v1/admin/mock-exams/bookings/${bookingId}/complete`);
      check('S6', 'mentor session confirmed as completed', done.ok, brief(done));
      const sq = await must(await admin('GET', '/v1/admin/mock-exams/assessments?component=speaking'), 'speaking queue');
      const sa = (sq.items || []).find((a) => a.reference === run.reference);
      check('S7', 'Speaking assessment queued for the mentor', Boolean(sa));
      const det2 = await detailOf(sid);
      const sAssess = (det2.assessments || []).find((a) => a.component === 'speaking') || {};
      const booking = (det2.bookings || []).find((b) => b.id === bookingId) || {};
      check('S9', `mentor Speaking deadline is ${sla.speakingMinutes} min after the appointment END`, Math.abs(minutesBetween(sAssess.dueAt, booking.endUtc) - sla.speakingMinutes) <= 1,
        `${minutesBetween(sAssess.dueAt, booking.endUtc).toFixed(1)} min after end`);
      // The notice is queued by the worker on its next pass, not in the request that completes the session.
      const notice = await settle(waitFor('mentor notice', async () => ((await messagesOf(sid, 'assessment_new')).length > 0 ? true : null), { tries: 12, every: 15_000 }));
      check('S10', 'the mentor is notified of the new assessment', notice === true);

      // Overdue alert: the assessment is left unpublished past its deadline.
      const overdueWait = Date.parse(sAssess.dueAt) + 30_000 - Date.now();
      console.log(`waiting ${Math.max(0, Math.round(overdueWait / 60_000))} min for the Speaking deadline to pass (overdue alert)`);
      if (overdueWait > 0) await sleep(overdueWait);
      const overdue = await settle(waitFor('overdue escalation', async () => {
        const d = await detailOf(sid);
        const a = (d.assessments || []).find((x) => x.component === 'speaking');
        return a?.overdueEscalatedAt ? d : null;
      }, { tries: 20, every: 15_000 }));
      check('O1', 'an overdue assessment raises one alert (event + e-mail to the assessor)', Boolean(overdue)
        && (overdue.events || []).some((e) => e.kind === 'speaking_assessment_overdue')
        && (overdue.messages || []).some((m) => m.kind === 'assessment_overdue'));
      const late = await sitting(me, sid);
      check('O2', 'the overdue state is visible on the sitting', section(late, 'speaking').overdue === true, String(section(late, 'speaking').overdue));

      await must(await admin('PUT', `/v1/admin/mock-exams/assessments/${sa.id}/draft`, {
        criteria: { intelligibility: 4, fluency: 4, appropriateness: 4, grammar_expression: 4, relationship_building: 2, patient_perspective: 2, structure: 2, information_gathering: 2, information_giving: 2 },
        writtenFeedback: 'Staff test feedback: clear speech and good structure; explore the patient\'s concerns earlier and check understanding before closing.',
      }), 'speaking draft');
      const sPub = await admin('POST', `/v1/admin/mock-exams/assessments/${sa.id}/publish`);
      check('S8', 'Speaking assessment published (scaled score derived from the criteria)', sPub.ok, brief(sPub) + ` scaled ${sPub.json?.scaledScore ?? ''}`);

      // ── Final result ──
      const final = await waitFor('published result', async () => { const v = await sitting(me, sid); return v.result ? v : null; }, { tries: 20, every: 6_000 });
      const res = final.result;
      report.info.result = { status: res.status, listening: res.listening, reading: res.reading, writing: res.writing, speaking: res.speaking };
      check('P1', 'whole Mock published with all four scores', final.state === 'published' && res.status === 'complete'
        && [res.listening, res.reading, res.writing, res.speaking].every((x) => Number.isFinite(x?.scaled)), `${final.state}/${res.status}`);
      check('P2', 'Writing and Speaking results equal the assessors\' scores', res.writing?.scaled === 300 && res.writing?.grade === 'C+' && res.speaking?.scaled === sPub.json?.scaledScore);
      check('P2b', 'final Listening/Reading equal the figures shown after the written exam', res.listening?.raw === lr.eL.raw && res.listening?.scaled === lr.eL.scaled && res.listening?.grade === lr.eL.grade
        && res.reading?.raw === lr.eR.raw && res.reading?.scaled === lr.eR.scaled && res.reading?.grade === lr.eR.grade);
      const fb = section(final, 'writing').feedback;
      check('P3', 'candidate sees written + voice feedback', Boolean(fb?.written) && fb?.hasVoice === true);
      const lOpen = await me('GET', `/v1/listening-papers/attempts/${run.lAttemptId}/review`);
      check('P4', 'Listening review opens once the Mock is complete', lOpen.ok, brief(lOpen));
      const pdf = await pdfOf(me, sid);
      check('P5', 'Statement PDF downloads', pdf.ok, pdf.detail);
      const adminPdf = await admin.raw('GET', `/v1/admin/mock-exams/sittings/${sid}/statement.pdf`, {});
      check('P6', 'admin statement PDF downloads', adminPdf.ok, `HTTP ${adminPdf.status}`);
      const dash = await must(await me('GET', '/v1/mock-exams/dashboard'), 'dashboard');
      const full = (dash.balances || []).find((b) => b.kind === 'full_mock');
      check('P7', 'the Full Mock unit is spent (one sitting, one unit)', (full?.available ?? -1) === 0 && (full?.inUse ?? 0) === 1 && (full?.granted ?? 0) === 1, JSON.stringify(full ?? {}));
      const sent = await resultEmailSent(sid);
      check('P8', 'result e-mail delivered once (status sent)', sent?.length === 1, sent ? `${sent.length} ${sent.map((m) => m.status).join(',')}` : JSON.stringify((await messagesOf(sid, 'result_ready')).map((m) => m.status)));
      const direct = await must(await me('GET', `/v1/mock-exams/sittings/${sid}/result`), 'result');
      check('P9', 'the result page record equals the sitting result', sameResult(direct.result, res));
      const histRow = (dash.history || []).find((h) => h.sittingId === sid);
      check('P10', 'the dashboard history (and its chart) shows the same scores', sameResult(histRow, res));
      check('P11', 'the result carries the practice disclaimer', /not an official OET result/i.test(res.label || ''), res.label);
      const detFinal = await detailOf(sid);
      report.info.messages = (detFinal.messages || []).map((x) => ({ kind: x.kind, status: x.status, attempts: x.attempts }));
      report.info.events = (detFinal.events || []).map((e) => e.kind).slice(0, 80);
    };

    // ── 3b. Standard Writing + Real Mentor: time zone, reschedule once, Writing before Speaking, forfeit ─────────────
    const flowSM = async () => {
      const p = 'SM-';
      const learner = L.sm;
      await grant(learner, ['full_mock', 'speaking_mentor']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const created = await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'standard', speakingRoute: 'mentor', timezone: 'Africa/Cairo' }), 'create sitting');
      const sid = created.id;
      const run = await lrw(p, me, sid);
      const lr = expectLR(run.afterW, run);
      check(`${p}W4`, 'blank Listening/Reading shown straight after the written exam as 0 -> 0, grade E', lr.ok && lr.eL.scaled === 0 && lr.eL.grade === 'E', lr.detail);
      const ws = section(run.afterW, 'writing');
      check(`${p}W5`, `Standard Writing deadline is ${sla.standardMinutes} min after submission`, Math.abs(minutesBetween(ws.assessmentDueAt, ws.submittedAt) - sla.standardMinutes) <= 1.5,
        `${minutesBetween(ws.assessmentDueAt, ws.submittedAt).toFixed(1)} min`);

      const slots = await slotsFor(me, sid, mentorB);
      const booked = await bookSlot(me, sid, mentorB, slots[0], 'Africa/Cairo');
      check(`${p}B1`, 'appointment booked in the candidate\'s own time zone', booked.booking?.status === 'confirmed' && booked.booking?.timezone === 'Africa/Cairo', booked.booking?.timezone);
      check(`${p}B2`, 'booking confirmation e-mails queued', (await messagesOf(sid, 'booking_confirmed')).length >= 2);
      const later = slots.find((s) => Date.parse(s.startUtc) > Date.parse(slots[0].startUtc) + 60 * 60_000) ?? slots[slots.length - 1];
      const moved = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/reschedule`, { mentorId: mentorB, startUtc: later.startUtc, acceptPolicy: true, policyVersion, timezone: 'Africa/Cairo' });
      check(`${p}B3`, 'appointment rescheduled once', moved.ok && moved.json?.booking?.rescheduleCount === 1 && moved.json?.booking?.startUtc !== booked.booking.startUtc, brief(moved));
      check(`${p}B4`, 'reschedule e-mails queued', (await messagesOf(sid, 'booking_rescheduled')).length >= 2);
      const slots2 = await slotsFor(me, sid, mentorB);
      const another = slots2.find((s) => s.startUtc !== later.startUtc) ?? slots2[0];
      const twice = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/reschedule`, { mentorId: mentorB, startUtc: another?.startUtc, acceptPolicy: true, policyVersion, timezone: 'Africa/Cairo' });
      check(`${p}B5`, 'a second reschedule is refused (limit 1)', !twice.ok && code(twice) === 'mock_exam_reschedule_limit', brief(twice));

      const scored = await standardWritingScored(me, sid);
      const sw = section(scored, 'writing');
      check(`${p}W6`, 'Standard Writing score shown when ready, before Speaking; no final result', Number.isFinite(sw.scaledScore) && sw.scaledScore % 10 === 0 && sw.grade === gradeOf(sw.scaledScore)
        && !scored.result && section(scored, 'speaking').scaledScore == null, `${sw.scaledScore} ${sw.grade}`);
      check(`${p}W7`, 'Standard Writing released within its deadline', minutesBetween(new Date().toISOString(), sw.submittedAt) <= sla.standardMinutes + 5,
        `${Math.round(minutesBetween(new Date().toISOString(), sw.submittedAt))} min after submission`);
      const locked = await me('GET', `/v1/listening-papers/attempts/${run.lAttemptId}/review`);
      check(`${p}W8`, 'answer keys still locked before the final result', !locked.ok && code(locked) === 'mock_exam_review_locked', brief(locked));

      const noConfirm = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/forfeit`, { acceptWarning: true, confirm: 'yes', policyVersion });
      check(`${p}F1`, 'forfeit refused without typing FORFEIT', !noConfirm.ok && code(noConfirm) === 'mock_exam_forfeit_confirm', brief(noConfirm));
      const forfeit = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/forfeit`, { acceptWarning: true, confirm: 'FORFEIT', policyVersion });
      check(`${p}F2`, 'Speaking forfeited by the candidate', forfeit.ok, brief(forfeit));
      const final = await waitFor('incomplete result', async () => { const v = await sitting(me, sid); return v.result ? v : null; }, { tries: 20, every: 6_000 });
      const res = final.result;
      check(`${p}F3`, 'an incomplete Mock summary is issued (Speaking not completed / forfeited), never a full statement', final.state === 'incomplete' && res.status === 'incomplete'
        && res.speakingStatus === 'not_completed_forfeited' && res.isFullStatement === false && res.speaking?.scaled == null && /incomplete/i.test(res.label || '')
        && res.writing?.scaled === sw.scaledScore, `${final.state}/${res.status}/${res.speakingStatus}`);
      const opened = await me('GET', `/v1/listening-papers/attempts/${run.lAttemptId}/review`);
      check(`${p}F4`, 'answer keys open once the Mock is closed', opened.ok, brief(opened));
      const pdf = await pdfOf(me, sid);
      check(`${p}F5`, 'incomplete summary PDF downloads', pdf.ok, pdf.detail);
      const sent = await resultEmailSent(sid);
      check(`${p}F6`, 'incomplete-result e-mail delivered once', sent?.length === 1);
      const det = await detailOf(sid);
      check(`${p}F7`, 'appointment marked forfeited and both parties told', (det.bookings || []).some((b) => b.status === 'forfeited') && (det.messages || []).filter((m) => m.kind === 'booking_forfeited').length >= 1);
      const sm = await balance(me, 'speaking_mentor');
      check(`${p}F8`, 'the forfeited mentor Speaking unit is not returned', (sm.available ?? -1) === 0, JSON.stringify(sm));
    };

    // ── 3c. Standard Writing + Virtual Speaking: hidden while virtual Speaking waits or runs ────────────────────────
    const flowSV = async () => {
      const p = 'SV-';
      const learner = L.sv;
      await grant(learner, ['full_mock']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const created = await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'standard', speakingRoute: 'virtual', timezone: 'UTC' }), 'create sitting');
      const sid = created.id;
      const run = await lrw(p, me, sid);
      const v1 = run.afterW;
      check(`${p}V1`, 'straight to virtual Speaking: no score shown before it', v1.state === 'awaiting_speaking' && section(v1, 'speaking').state === 'ready'
        && ['listening', 'reading', 'writing'].every((c) => hidden(section(v1, c))), `${v1.state}/${section(v1, 'speaking').state}`);
      const ws = section(v1, 'writing');
      check(`${p}V2`, `Standard Writing deadline is ${sla.standardMinutes} min after submission`, Math.abs(minutesBetween(ws.assessmentDueAt, ws.submittedAt) - sla.standardMinutes) <= 1.5);
      const start = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/virtual/start`);
      const route = start.json?.launchRoute ?? '';
      check(`${p}V3`, 'virtual Speaking opens the exam-centre Speaking exam directly', start.ok && route.startsWith('/speaking/exam/') && route.includes('examCentre=1') && route.includes(`sittingId=${sid}`), brief(start));
      const running = await sitting(me, sid);
      check(`${p}V4`, 'scores stay hidden while virtual Speaking runs', section(running, 'speaking').state === 'in_progress' && ['listening', 'reading', 'writing'].every((c) => hidden(section(running, c))),
        section(running, 'speaking').state);
      report.notCovered.push('virtual Speaking scoring and its 15-minute deadline: needs a real live-voice session (the run closes Speaking instead)');
      const closed = await admin('POST', `/v1/admin/mock-exams/sittings/${sid}/close-speaking`, { reason: `Mock Exam Centre full run ${RUN_KEY}: virtual Speaking not taken (harness)` });
      check(`${p}V5`, 'admin closes an unfinished virtual Speaking', closed.ok, brief(closed));
      const after = await sitting(me, sid);
      const lr = expectLR(after, run);
      check(`${p}V6`, 'Listening and Reading appear once virtual Speaking is no longer pending', lr.ok, lr.detail);
      await standardWritingScored(me, sid);
      const final = await waitFor('incomplete result', async () => { const v = await sitting(me, sid); return v.result ? v : null; }, { tries: 20, every: 6_000 });
      const res = final.result;
      check(`${p}V7`, 'incomplete Mock summary once Writing is scored (Speaking not completed)', final.state === 'incomplete' && res.status === 'incomplete' && res.speakingStatus === 'not_completed'
        && Number.isFinite(res.writing?.scaled) && res.writing?.scaled === section(final, 'writing').scaledScore, `${final.state}/${res.status}/${res.writing?.scaled}`);
      const sent = await resultEmailSent(sid);
      check(`${p}V8`, 'incomplete-result e-mail delivered once', sent?.length === 1);
    };

    // ── 3d. Personal Writing + Virtual Speaking: a published Writing score waits for the virtual Speaking ───────────
    const flowPV = async () => {
      const p = 'PV-';
      const learner = L.pv;
      await grant(learner, ['full_mock', 'writing_personal']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const created = await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'personal', speakingRoute: 'virtual', timezone: 'UTC' }), 'create sitting');
      const sid = created.id;
      const run = await lrw(p, me, sid);
      check(`${p}V1`, 'straight to virtual Speaking: no score shown before it', run.afterW.state === 'awaiting_speaking' && ['listening', 'reading'].every((c) => hidden(section(run.afterW, c))));
      await markPersonalWriting(p, run.reference, 300);
      const waiting = await sitting(me, sid);
      check(`${p}V2`, 'a published Writing score stays hidden while virtual Speaking is still to be taken', ['listening', 'reading', 'writing'].every((c) => hidden(section(waiting, c))),
        JSON.stringify(section(waiting, 'writing').scaledScore));
      if (interimEmails) check(`${p}V3`, 'no "assessment ready" e-mail interrupts the pending virtual Speaking', (await messagesOf(sid, 'assessment_ready')).length === 0);
      const closed = await admin('POST', `/v1/admin/mock-exams/sittings/${sid}/close-speaking`, { reason: `Mock Exam Centre full run ${RUN_KEY}: virtual Speaking not taken (harness)` });
      check(`${p}V4`, 'admin closes the virtual Speaking', closed.ok, brief(closed));
      const final = await waitFor('incomplete result', async () => { const v = await sitting(me, sid); return v.result ? v : null; }, { tries: 20, every: 6_000 });
      const res = final.result;
      check(`${p}V5`, 'incomplete Mock summary with the Writing score and feedback', final.state === 'incomplete' && res.status === 'incomplete' && res.writing?.scaled === 300
        && section(final, 'writing').feedback?.hasVoice === true && res.speakingStatus === 'not_completed', `${final.state}/${res.status}`);
    };

    // ── 3e. Technical failure at three stages: one replacement Full Mock and upgrades each, audited ───────────────────
    const invalidate = (sid, label) => admin('POST', `/v1/admin/mock-exams/sittings/${sid}/invalidate`, { reason: `Mock Exam Centre full run ${RUN_KEY}: simulated technical failure ${label}` });
    const restoredKinds = (r) => (r.json?.restored || []).map((x) => x.kind ?? x.Kind).sort().join(',');
    const ALL_KINDS = 'full_mock,speaking_mentor,writing_personal';
    const checkRestored = async (p, me, sid, r, label) => {
      check(`${p}1`, `invalidated ${label}: one fresh Full Mock and both upgrades restored`, r.ok && restoredKinds(r) === ALL_KINDS, `${brief(r)} restored ${restoredKinds(r)}`);
      const v = await sitting(me, sid);
      check(`${p}2`, 'the candidate sees the closure note and no score', v.state === 'invalidated' && Boolean(v.invalidationNote) && ['listening', 'reading', 'writing', 'speaking'].every((c) => hidden(section(v, c))) && !v.result);
      const det = await detailOf(sid);
      check(`${p}3`, 'the invalidation is recorded in the sitting audit trail', (det.events || []).some((e) => e.kind === 'sitting_invalidated'));
      const again = await invalidate(sid, `${label} (again)`);
      check(`${p}4`, 'a second invalidation is refused (never two replacements)', !again.ok && code(again) === 'mock_exam_already_closed', brief(again));
      const bal = await Promise.all(['full_mock', 'writing_personal', 'speaking_mentor'].map((k) => balance(me, k)));
      check(`${p}5`, 'exactly one unit of each kind is available again', bal.every((b) => b.available === 1), JSON.stringify(bal.map((b) => `${b.kind}:${b.available}`)));
      return det;
    };
    const flowInv1 = async () => {
      const learner = L.inv1;
      await grant(learner, ['full_mock', 'writing_personal', 'speaking_mentor']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const sid = (await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'personal', speakingRoute: 'mentor', timezone: 'UTC' }), 'create sitting')).id;
      await must(await me('POST', `/v1/mock-exams/sittings/${sid}/equipment-check`, {
        audioPlayed: true, headphonesConfirmed: true, microphoneWorking: true, screenSizeOk: true, connectionOk: true, userAgent: 'mec-harness', screenWidth: 1440, screenHeight: 900,
      }), 'equipment check');
      await must(await me('POST', `/v1/mock-exams/sittings/${sid}/start`), 'start');
      await must(await me('POST', `/v1/mock-exams/sittings/${sid}/launch/listening`), 'launch listening');
      await checkRestored('INV-A', me, sid, await invalidate(sid, 'during Listening'), 'during Listening');
      // Unseen sets: a set already started is never given again, so the replacement waits for another unseen set.
      const next = await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'personal', speakingRoute: 'mentor', timezone: 'UTC' });
      let unseenOk = !next.ok && code(next) === 'mock_exam_no_unseen_set';
      if (next.ok) {
        const v = (await detailOf(next.json.id)).view?.setVersion ?? '';
        unseenOk = !v.startsWith(report.info.set.code);
        await me('POST', `/v1/mock-exams/sittings/${next.json.id}/cancel`);
      }
      check('INV-A6', 'an already-started set is never offered again (unseen sets)', unseenOk, brief(next));
    };
    const flowInv2 = async () => {
      const learner = L.inv2;
      await grant(learner, ['full_mock', 'writing_personal', 'speaking_mentor']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const sid = (await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'personal', speakingRoute: 'mentor', timezone: 'UTC' }), 'create sitting')).id;
      await lrw('INV-B-', me, sid);
      const det = await checkRestored('INV-B', me, sid, await invalidate(sid, 'after the written exam'), 'after the written exam');
      check('INV-B6', 'the pending personal Writing assessment is cancelled', (det.assessments || []).filter((a) => a.component === 'writing').every((a) => a.state === 'cancelled'));
    };
    const flowInv3 = async () => {
      const learner = L.inv3;
      await grant(learner, ['full_mock', 'writing_personal', 'speaking_mentor']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const sid = (await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'personal', speakingRoute: 'mentor', timezone: 'UTC' }), 'create sitting')).id;
      await lrw('INV-C-', me, sid);
      const slots = await slotsFor(me, sid, mentorC);
      await bookSlot(me, sid, mentorC, slots[0]);
      const det = await checkRestored('INV-C', me, sid, await invalidate(sid, 'after booking'), 'after booking');
      check('INV-C6', 'the appointment is cancelled by the platform and both parties told', (det.bookings || []).every((b) => b.status === 'cancelled_platform')
        && (det.messages || []).some((m) => m.kind === 'booking_cancelled_platform'), JSON.stringify((det.bookings || []).map((b) => b.status)));
    };

    // ── 3f. Concurrency: four simultaneous requests for one Full Mock unit ──────────────────────────────────────────
    const flowCC = async () => {
      const learner = L.cc;
      await grant(learner, ['full_mock']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const tries = await Promise.all([0, 1, 2, 3].map(() => me('POST', '/v1/mock-exams/sittings', { writingRoute: 'standard', speakingRoute: 'virtual', timezone: 'UTC' })));
      const won = tries.filter((r) => r.ok);
      check('CC1', 'four simultaneous requests on one Full Mock unit: exactly one sitting', won.length === 1, tries.map((r) => brief(r)).join(' | '));
      const held = await balance(me, 'full_mock');
      check('CC2', 'one unit reserved, no duplicate debit', held.available === 0 && held.inUse === 1 && held.granted === 1, JSON.stringify(held));
      if (won[0]) {
        const cancel = await me('POST', `/v1/mock-exams/sittings/${won[0].json.id}/cancel`);
        const back = await balance(me, 'full_mock');
        check('CC3', 'cancelling before the start returns the unit', cancel.ok && back.available === 1 && back.inUse === 0, `${brief(cancel)} ${JSON.stringify(back)}`);
      }
    };

    // ── 3g. Tutor Book promotion (addendum v1.2 sections 04-05): read-only plus one unpaid quote ─────────────────────
    const flowTB = async () => {
      const me = await signIn(L.tb);
      const offer = await me('GET', '/v1/tutor-book/offer');
      const o = offer.json || {};
      check('TB1', 'Tutor Book promotion offers the existing GBP 45 package to a new learner; digital access not released', offer.ok && o.offerOpen === true && o.canBuy === true
        && Number(o.price) === 45 && o.currency === 'GBP' && o.planCode === 'tutor-book' && o.digitalReserved === false && o.released === false,
        JSON.stringify({ open: o.offerOpen, canBuy: o.canBuy, price: o.price, currency: o.currency, released: o.released }));
      const q = await me('GET', '/v1/billing/quote?productType=plan_purchase&priceId=tutor-book&quantity=1&offer=tutorbook-digital');
      check('TB2', 'the promotion quote is the GBP 45 package at full price (no subscriber discount)', q.ok && q.json?.planCode === 'tutor-book'
        && Number(q.json?.totalAmount) === 45 && Number(q.json?.discountAmount) === 0 && q.json?.currency === 'GBP', `${brief(q)} ${q.json?.planCode} ${q.json?.totalAmount} ${q.json?.currency}`);
      const list = await admin('GET', '/v1/admin/tutor-book/digital-reservations');
      check('TB3', 'admin sees the digital reservations list, locked until the owner releases', list.ok && list.json?.released === false, brief(list));
      report.notCovered.push('Tutor Book digital reservation on a PAID order: needs a real payment (recorded in the same transaction as the order)');
    };

    // ── 3h. Completion flows (closeout brief of 10 Dec 2026, M1): each Writing/Speaking route pair taken to the FULL four-score result ──
    const applyFixture = (sid, scaled, reason) => admin('POST', `/v1/admin/mock-exams/sittings/${sid}/test-fixture/virtual-speaking`, { combinedScaled: scaled, reason });
    /**
     * Waits for the published four-score result of a completed Mock and checks it, end to end, against the figures every earlier
     * step showed: the two assessors' scores, the Listening/Reading figures after the written exam, the dashboard, the Statement
     * PDF (candidate and admin), the result e-mail (once) and the unit balances.
     */
    const assertFullResult = async (p, me, sid, run, lr, want) => {
      const final = await waitFor('published result', async () => { const v = await sitting(me, sid); return v.result ? v : null; }, { tries: 24, every: 10_000 });
      const res = final.result;
      (report.info.results ??= {})[p.replace(/-$/, '')] = { state: final.state, status: res.status, listening: res.listening, reading: res.reading, writing: res.writing, speaking: res.speaking };
      check(`${p}P1`, 'whole Mock published with all four scores (a complete statement)', final.state === 'published' && res.status === 'complete' && res.isFullStatement !== false
        && [res.listening, res.reading, res.writing, res.speaking].every((x) => Number.isFinite(x?.scaled)), `${final.state}/${res.status}`);
      check(`${p}P2`, 'Writing and Speaking results equal the scores shown when each was released', res.writing?.scaled === want.writingScaled && res.writing?.grade === gradeOf(want.writingScaled)
        && res.speaking?.scaled === want.speakingScaled && res.speaking?.grade === gradeOf(want.speakingScaled),
        `W ${res.writing?.scaled} ${res.writing?.grade} (want ${want.writingScaled}); S ${res.speaking?.scaled} ${res.speaking?.grade} (want ${want.speakingScaled})`);
      check(`${p}P2b`, 'final Listening/Reading equal the figures shown after the written exam (30/42 and 18/42 against the approved mapping)', res.listening?.raw === lr.eL.raw && res.listening?.scaled === lr.eL.scaled && res.listening?.grade === lr.eL.grade
        && res.reading?.raw === lr.eR.raw && res.reading?.scaled === lr.eR.scaled && res.reading?.grade === lr.eR.grade);
      if (want.writingFeedback) {
        const fb = section(final, 'writing').feedback;
        check(`${p}P3`, 'candidate sees written + voice Writing feedback', Boolean(fb?.written) && fb?.hasVoice === true);
      }
      const lOpen = await me('GET', `/v1/listening-papers/attempts/${run.lAttemptId}/review`);
      check(`${p}P4`, 'Listening review opens once the Mock is complete', lOpen.ok, brief(lOpen));
      const pdf = await pdfOf(me, sid);
      check(`${p}P5`, 'Statement PDF downloads', pdf.ok, pdf.detail);
      const adminPdf = await admin.raw('GET', `/v1/admin/mock-exams/sittings/${sid}/statement.pdf`, {});
      check(`${p}P6`, 'admin statement PDF downloads', adminPdf.ok, `HTTP ${adminPdf.status}`);
      const dash = await must(await me('GET', '/v1/mock-exams/dashboard'), 'dashboard');
      const fullMock = (dash.balances || []).find((b) => b.kind === 'full_mock');
      check(`${p}P7`, 'the Full Mock unit is spent (one sitting, one unit)', (fullMock?.available ?? -1) === 0 && (fullMock?.inUse ?? 0) === 1 && (fullMock?.granted ?? 0) === 1, JSON.stringify(fullMock ?? {}));
      if (want.mentorUnit) {
        const unit = (dash.balances || []).find((b) => b.kind === 'speaking_mentor');
        check(`${p}P7b`, 'the Real Speaking Mentor unit is spent (not returned)', (unit?.available ?? -1) === 0, JSON.stringify(unit ?? {}));
      }
      const sent = await resultEmailSent(sid);
      check(`${p}P8`, 'result e-mail delivered once (status sent)', sent?.length === 1, sent ? `${sent.length} ${sent.map((m) => m.status).join(',')}` : JSON.stringify((await messagesOf(sid, 'result_ready')).map((m) => m.status)));
      const direct = await must(await me('GET', `/v1/mock-exams/sittings/${sid}/result`), 'result');
      check(`${p}P9`, 'the result page record equals the sitting result', sameResult(direct.result, res));
      const histRow = (dash.history || []).find((h) => h.sittingId === sid);
      check(`${p}P10`, 'the dashboard history (and its chart) shows the same scores', sameResult(histRow, res));
      check(`${p}P11`, 'the result carries the practice disclaimer', /not an official OET result/i.test(res.label || ''), res.label);
    };

    // Standard Writing + Real Mentor, to the full result.
    const flowSMF = async () => {
      const p = 'SMF-';
      const learner = L.smf;
      await grant(learner, ['full_mock', 'speaking_mentor']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const sid = (await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'standard', speakingRoute: 'mentor', timezone: 'UTC' }), 'create sitting')).id;
      const run = await lrw(p, me, sid, { listenTarget: 30, readTarget: 18 });
      const lr = expectLR(run.afterW, run);
      check(`${p}W4`, 'learner view shows the exact Listening and Reading raw, scaled score and grade straight after the written exam', lr.ok && run.lKey.raw === 30 && run.rKey.raw === 18, lr.detail);
      const slots = await slotsFor(me, sid, mentorD);
      check(`${p}S1`, 'mentor slots offered after the written exam', slots.length > 0, `${slots.length} slots`);
      const booked = await bookSlot(me, sid, mentorD, slots[0]);
      const bookingId = booked.booking?.id;
      check(`${p}S2`, 'Speaking appointment booked', Boolean(bookingId) && booked.booking?.status === 'confirmed', booked.booking?.startUtc);

      const scored = await standardWritingScored(me, sid);
      const sw = section(scored, 'writing');
      check(`${p}W6`, 'Standard Writing score shown when ready, before Speaking; no final result', Number.isFinite(sw.scaledScore) && sw.scaledScore % 10 === 0 && sw.grade === gradeOf(sw.scaledScore)
        && !scored.result && section(scored, 'speaking').scaledScore == null, `${sw.scaledScore} ${sw.grade}`);

      const waitMs = Date.parse(booked.booking.startUtc) + 10.5 * 60_000 - Date.now();
      console.log(`${p}waiting ${Math.max(0, Math.round(waitMs / 60_000))} min for the Speaking appointment to pass`);
      if (waitMs > 0) await sleep(waitMs);
      const done = await admin('POST', `/v1/admin/mock-exams/bookings/${bookingId}/complete`);
      check(`${p}S3`, 'mentor session confirmed as completed', done.ok, brief(done));
      const sq = await must(await admin('GET', '/v1/admin/mock-exams/assessments?component=speaking'), 'speaking queue');
      const sa = (sq.items || []).find((a) => a.reference === run.reference);
      check(`${p}S4`, 'Speaking assessment queued for the mentor', Boolean(sa));
      if (!sa) throw new Error('speaking assessment missing');
      await must(await admin('PUT', `/v1/admin/mock-exams/assessments/${sa.id}/draft`, {
        criteria: { intelligibility: 4, fluency: 4, appropriateness: 4, grammar_expression: 4, relationship_building: 2, patient_perspective: 2, structure: 2, information_gathering: 2, information_giving: 2 },
        writtenFeedback: 'Staff test feedback: clear speech and good structure; explore the patient\'s concerns earlier and check understanding before closing.',
      }), 'speaking draft');
      const sPub = await admin('POST', `/v1/admin/mock-exams/assessments/${sa.id}/publish`);
      check(`${p}S5`, 'Speaking assessment published (scaled score derived from the criteria)', sPub.ok && Number.isFinite(sPub.json?.scaledScore), brief(sPub) + ` scaled ${sPub.json?.scaledScore ?? ''}`);
      await assertFullResult(p, me, sid, run, lr, { writingScaled: sw.scaledScore, speakingScaled: sPub.json?.scaledScore, mentorUnit: true });
    };

    // Standard Writing + Virtual Speaking, to the full result (virtual session completed by the staff test fixture).
    const flowSVF = async () => {
      const p = 'SVF-';
      const learner = L.svf;
      await grant(learner, ['full_mock']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const sid = (await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'standard', speakingRoute: 'virtual', timezone: 'UTC' }), 'create sitting')).id;
      const run = await lrw(p, me, sid, { listenTarget: 30, readTarget: 18 });
      check(`${p}V1`, 'straight to virtual Speaking: no score shown before it', run.afterW.state === 'awaiting_speaking' && ['listening', 'reading', 'writing'].every((c) => hidden(section(run.afterW, c))), run.afterW.state);
      const notRunning = await applyFixture(sid, 350, 'fixture before the virtual session started');
      check(`${p}X0`, 'the fixture is refused before the virtual session has started', !notRunning.ok && code(notRunning) === 'mock_exam_fixture_not_running', brief(notRunning));
      const start = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/virtual/start`);
      const route = start.json?.launchRoute ?? '';
      check(`${p}V2`, 'virtual Speaking opens the exam-centre Speaking exam directly', start.ok && route.startsWith('/speaking/exam/') && route.includes(`sittingId=${sid}`), brief(start));
      const running = await sitting(me, sid);
      check(`${p}V3`, 'scores stay hidden while virtual Speaking runs', section(running, 'speaking').state === 'in_progress' && ['listening', 'reading', 'writing'].every((c) => hidden(section(running, c))), section(running, 'speaking').state);

      const byLearner = await me('POST', `/v1/admin/mock-exams/sittings/${sid}/test-fixture/virtual-speaking`, { combinedScaled: 350, reason: 'a candidate must not be able to do this' });
      check(`${p}X1`, 'a candidate cannot call the fixture', !byLearner.ok && byLearner.status >= 400 && byLearner.status < 500, brief(byLearner));
      const noReason = await applyFixture(sid, 350, '');
      check(`${p}X2`, 'the fixture is refused without a reason', !noReason.ok && code(noReason) === 'mock_exam_reason_required', brief(noReason));
      const badScore = await applyFixture(sid, 355, 'invalid figure');
      check(`${p}X3`, 'the fixture is refused for a score that is not 0-500 in steps of 10', !badScore.ok && code(badScore) === 'mock_exam_fixture_score', brief(badScore));
      const applied = await applyFixture(sid, 350, `Mock Exam Centre completion run ${RUN_KEY}: staff test fixture, no live-voice session`);
      check(`${p}X4`, 'staff test fixture completes the running virtual Speaking session (350)', applied.ok && applied.json?.fixture === true, brief(applied));
      const twice = await applyFixture(sid, 350, 'second application');
      check(`${p}X5`, 'a second application is refused (the session is finished)', !twice.ok && code(twice) === 'mock_exam_fixture_not_running', brief(twice));
      const det = await detailOf(sid);
      check(`${p}X6`, 'the fixture is recorded in the sitting audit trail', (det.events || []).some((e) => e.kind === 'speaking_virtual_fixture'));

      const afterS = await waitFor('virtual Speaking scored', async () => { const v = await sitting(me, sid); return section(v, 'speaking').state === 'scored' ? v : null; }, { tries: 12, every: 5_000 });
      check(`${p}V4`, 'Speaking scored at 350 (grade B) straight from the finished session', section(afterS, 'speaking').scaledScore === 350 && section(afterS, 'speaking').grade === 'B', `${section(afterS, 'speaking').scaledScore} ${section(afterS, 'speaking').grade}`);
      const lr = expectLR(afterS, run);
      check(`${p}V5`, 'Listening and Reading appear once virtual Speaking is no longer pending, with the exact figures', lr.ok && run.lKey.raw === 30 && run.rKey.raw === 18, lr.detail);
      const scored = await standardWritingScored(me, sid);
      const sw = section(scored, 'writing');
      check(`${p}V6`, 'Standard Writing score shown once ready', Number.isFinite(sw.scaledScore) && sw.scaledScore % 10 === 0 && sw.grade === gradeOf(sw.scaledScore), `${sw.scaledScore} ${sw.grade}`);
      await assertFullResult(p, me, sid, run, lr, { writingScaled: sw.scaledScore, speakingScaled: 350 });
    };

    // Personal Writing + Virtual Speaking, to the full result (virtual session completed by the staff test fixture).
    const flowPVF = async () => {
      const p = 'PVF-';
      const learner = L.pvf;
      await grant(learner, ['full_mock', 'writing_personal']);
      const me = await signIn(learner);
      await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
      const sid = (await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'personal', speakingRoute: 'virtual', timezone: 'UTC' }), 'create sitting')).id;
      const run = await lrw(p, me, sid, { listenTarget: 30, readTarget: 18 });
      check(`${p}V1`, 'straight to virtual Speaking: no score shown before it', run.afterW.state === 'awaiting_speaking' && ['listening', 'reading'].every((c) => hidden(section(run.afterW, c))), run.afterW.state);
      await markPersonalWriting(p, run.reference, 300);
      const waiting = await sitting(me, sid);
      check(`${p}V2`, 'a published Writing score stays hidden while virtual Speaking is still to be taken', ['listening', 'reading', 'writing'].every((c) => hidden(section(waiting, c))), JSON.stringify(section(waiting, 'writing').scaledScore));
      const start = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/virtual/start`);
      check(`${p}V3`, 'virtual Speaking started', start.ok && String(start.json?.launchRoute ?? '').startsWith('/speaking/exam/'), brief(start));
      const applied = await applyFixture(sid, 350, `Mock Exam Centre completion run ${RUN_KEY}: staff test fixture, no live-voice session`);
      check(`${p}X1`, 'staff test fixture completes the running virtual Speaking session (350)', applied.ok && applied.json?.fixture === true, brief(applied));
      const afterS = await waitFor('virtual Speaking scored', async () => { const v = await sitting(me, sid); return section(v, 'speaking').state === 'scored' ? v : null; }, { tries: 12, every: 5_000 });
      check(`${p}V4`, 'Speaking scored at 350 (grade B)', section(afterS, 'speaking').scaledScore === 350 && section(afterS, 'speaking').grade === 'B', `${section(afterS, 'speaking').scaledScore} ${section(afterS, 'speaking').grade}`);
      const lr = expectLR(afterS, run);
      check(`${p}V5`, 'Listening and Reading appear with the exact figures once virtual Speaking is no longer pending', lr.ok && run.lKey.raw === 30 && run.rKey.raw === 18, lr.detail);
      await assertFullResult(p, me, sid, run, lr, { writingScaled: 300, speakingScaled: 350, writingFeedback: true });
    };

    const flows = { main: flowMain, sm: flowSM, sv: flowSV, pv: flowPV, inv1: flowInv1, inv2: flowInv2, inv3: flowInv3, cc: flowCC, tb: flowTB, smf: flowSMF, svf: flowSVF, pvf: flowPVF };
    const picked = Object.entries(flows).filter(([name]) => active.includes(name));
    const outcomes = await Promise.allSettled(picked.map(([, fn]) => fn()));
    picked.forEach(([name], i) => {
      if (outcomes[i].status === 'rejected') check(`${name}-ABORT`, `flow ${name} ran to the end`, false, outcomes[i].reason?.message ?? String(outcomes[i].reason));
    });
    if (COMPLETION_FLOWS.some(runs)) {
      report.notCovered.push('virtual Speaking in the completion flows is finished by the admin-only staff test fixture (no live-voice session, no Speaking provider call); a real session, its scoring by the Speaking engine and its 15-minute deadline stay live UAT');
    }

    // ── 4. Scoring self-check (every 0-500 mapping, canonical record) ─────────────────────────────────────────────
    const sc = await admin('POST', '/v1/admin/mock-exams/scoring-self-check');
    const failedRows = (sc.json?.checks || []).filter((c) => !c.pass);
    check('SC1', 'scoring self-check: every raw 0-42 and 0-500 mapping and grade band, one canonical result record', sc.ok && sc.json?.passed === true,
      failedRows.map((c) => `${c.check}: ${c.detail}`).join(' | ') || brief(sc));
    report.notCovered.push(
      'purchases of the 1/3/5 Full Mock packs and upgrades: no Mock prices are set (owner decision)',
      'expiry of a lot: needs the validity period to pass',
      ...(runs('main') ? ['personal Writing overdue alert: the shortest deadline is 1 hour (the Speaking overdue alert is checked)'] : ['the main flow was not part of this run: its Speaking overdue alert, booking reminders and Zoom checks were not repeated']),
      'Statement PDF and e-mail layout: rendered from the same result record checked in P9/P10; their visual layout is owner QA',
    );
  } finally {
    // Admin accounts cannot be deleted: strip every permission and revoke the sessions of each disposable approver (this run's and any
    // left by an earlier run).
    const found = await admin('GET', `${ENDPOINTS.users}?search=wqa-mec-approver-&pageSize=50`);
    const rows = [found.json?.items, found.json?.users, found.json].find(Array.isArray) ?? [];
    const approvers = new Set([approverId, ...rows.filter((r) => String(r.email ?? '').startsWith('wqa-mec-approver-') && (r.permissions ?? ['?']).length > 0).map((r) => r.id)].filter(Boolean));
    for (const id of approvers) {
      const p = await admin('PUT', `/v1/admin/permissions/${id}`, { permissions: [] });
      const st = await admin('POST', `/v1/admin/users/${id}/sessions/revoke`, {});
      report.cleanup.push(p.ok && st.ok ? 'approver admin stripped of every permission, sessions revoked' : `APPROVER NOT CLOSED ${id}: ${brief(p)} / ${brief(st)}`);
    }
    // One entry at a time through the audited per-account control (never a rewrite of the whole list); each account still exists here, the purge comes next.
    let withdrawn = 0;
    for (const id of exemptedLearnerIds) {
      const r = await admin('POST', `/v1/admin/users/${id}/security/device-exemption`, { exempt: false }).catch((e) => ({ ok: false, status: 0, json: { code: String(e?.message ?? e).slice(0, 80) } }));
      if (r.ok) withdrawn += 1;
      else report.cleanup.push(`DEVICE EXEMPTION NOT WITHDRAWN ${id}: ${brief(r)}`);
    }
    if (exemptedLearnerIds.length) report.cleanup.push(`${withdrawn} of ${exemptedLearnerIds.length} disposable device exemptions withdrawn`);
    // Safety net for the disposable approver (an admin address, handled through the whole-list save): if its own withdrawal failed, remove any leftover wqa-mec-approver- entry now.
    if (EXEMPT_DISPOSABLE) {
      try {
        const left = (await exemptList()).filter((x) => x.toLowerCase().startsWith('wqa-mec-approver-'));
        if (left.length) {
          const keep = (await exemptList()).filter((x) => !x.toLowerCase().startsWith('wqa-mec-approver-'));
          const r = await admin('PUT', '/v1/admin/runtime-settings', { security: { deviceVerificationExemptEmails: keep.join(',') } });
          report.cleanup.push(r.ok ? `${left.length} leftover approver device exemption(s) withdrawn` : `APPROVER DEVICE EXEMPTION STILL LISTED: ${brief(r)}`);
        }
      } catch (e) {
        report.cleanup.push(`APPROVER DEVICE EXEMPTION CHECK FAILED: ${String(e?.message ?? e).slice(0, 120)}`);
      }
    }
    if (setId) {
      await admin('POST', `/v1/admin/mock-exams/sets/${setId}/transition`, { action: 'retire' })
        .then((r) => report.cleanup.push(r.ok ? 'test set retired' : `SET NOT RETIRED ${brief(r)}`));
    }
    for (const m of mentors) {
      await admin('POST', '/v1/admin/mock-exams/mentors', { expertUserId: m.expertId, displayName: `Test mentor ${m.key} ${RUN_KEY}`, professions: ['medicine'], isActive: false })
        .then((r) => report.cleanup.push(r.ok ? `test mentor ${m.key} deactivated` : `MENTOR ${m.key} NOT DEACTIVATED ${brief(r)}`));
    }
    for (const id of users) {
      await admin('POST', `/v1/admin/users/${id}/delete`, { reason: `Mock Exam Centre full run ${RUN_KEY} cleanup` })
        .then((r) => report.cleanup.push(r.ok ? 'disposable account purged' : `ACCOUNT NOT PURGED ${id}: ${brief(r)}`));
    }
    for (const [key, value] of restore) {
      await admin('PUT', `/v1/admin/tunables/${encodeURIComponent(key)}`, { value: String(value) })
        .then((r) => report.cleanup.push(r.ok ? `${key} restored` : `${key} NOT RESTORED ${brief(r)}`));
    }
    const failed = report.checks.filter((c) => !c.pass);
    report.summary = { total: report.checks.length, failed: failed.length };
    writeFileSync('mock-exam-full-run-results.json', JSON.stringify(report, null, 2));
    console.log(`INFO ${JSON.stringify(report.info)}`);
    console.log(`NOT COVERED BY THIS RUN: ${report.notCovered.join(' | ')}`);
    console.log(`\n${report.checks.length - failed.length}/${report.checks.length} passed; cleanup: ${report.cleanup.join('; ')}`);
    if (failed.length) process.exitCode = 1;
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  main().catch((error) => {
    console.error(`ABORTED: ${error.message}`);
    process.exitCode = 1;
  });
}
