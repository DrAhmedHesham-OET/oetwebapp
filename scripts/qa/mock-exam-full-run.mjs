#!/usr/bin/env node
// Owner-ordered (8 Dec 2026: "create a test content set and run the full exam") production run of one complete Mock
// Examination Centre sitting (docs/MOCK-EXAM-CENTRE-2026-12-07.md section 7). Run on demand from Actions only, as phase
// `mock-exam-full` of the manual-dispatch workflow report-30nov-qa; never on a schedule, a push or a pull request.
// It needs the Centre in staff_only. It makes hidden "[MEC TEST]" copies of published practice content
// (POST /v1/admin/mock-exams/sets/test-copy; the sources are untouched), imports and publishes a test set, provisions one
// disposable learner (staff-listed) and one disposable mentor, and walks the whole sitting: Listening -> Reading ->
// Writing (personal route, marked by the admin as assessor, with a short voice file) -> Speaking (real-mentor route:
// booked, held, completed and scored by the admin), then checks the result, statement PDF and result e-mail. No AI
// provider is called and no payment is made. At the end it retires the set, purges both accounts and restores the
// settings it changed. Prints ids, states, scores and counts only.
//   node scripts/qa/mock-exam-full-run.mjs
import { randomBytes } from 'node:crypto';
import { pathToFileURL } from 'node:url';
import { writeFileSync } from 'node:fs';
import { API_URL, ENDPOINTS } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, checks: [], info: {}, cleanup: [] };
function check(ref, name, pass, detail = '') {
  report.checks.push({ ref, name, pass: Boolean(pass), detail });
  console.log(`${pass ? 'PASS' : 'FAIL'}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}
const code = (r) => r?.json?.code ?? r?.json?.errorCode ?? r?.json?.error?.code ?? '';
const brief = (r) => `HTTP ${r.status} ${code(r)}`.trim();

/** One signed-in session (admin or learner) with JSON and multipart calls; renews itself on 401. */
async function session(email, password, deviceId) {
  const base = { 'X-OET-Client-Platform': 'web', 'X-OET-Device-Id': deviceId };
  let token = null;
  async function signIn() {
    const r = await fetch(`${API_URL}${ENDPOINTS.signIn}`, {
      method: 'POST', headers: { ...base, 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password, rememberMe: false }),
    });
    const body = await r.json().catch(() => null);
    if (!r.ok || !body?.accessToken) throw new Error(`sign-in HTTP ${r.status} ${body?.code ?? ''}`.trim());
    token = body.accessToken;
  }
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

async function sitting(call, id) { return must(await call('GET', `/v1/mock-exams/sittings/${id}`), 'read sitting'); }
const section = (view, component) => (view.sections || []).find((s) => s.component === component) || {};

async function waitFor(what, fn, { tries = 40, every = 15_000 } = {}) {
  for (let i = 0; i < tries; i += 1) {
    const v = await fn();
    if (v) return v;
    await sleep(every);
  }
  throw new Error(`timed out waiting for ${what}`);
}

export async function main() {
  const admin = await session(process.env.OET_ADMIN_EMAIL, process.env.OET_ADMIN_PASSWORD, deriveDeviceId(`${RUN_KEY}:mec-admin`));
  const ciLearner = (process.env.OET_CI_LEARNER_EMAIL || '').trim();
  const users = [];
  const restore = [];
  let setId = null;
  let mentorId = null;
  let approverId = null;
  try {
    const status = await (await fetch(`${API_URL}/v1/mock-exams/status`)).json().catch(() => null);
    report.info.mode = status?.releaseMode ?? null;
    if (status?.releaseMode !== 'staff_only') throw new Error(`release mode is ${status?.releaseMode}; this run needs staff_only`);

    const tunables = async (key) => (await admin('GET', `/v1/admin/tunables`)).json;
    const setTunable = async (key, value) => must(await admin('PUT', `/v1/admin/tunables/${encodeURIComponent(key)}`, { value: String(value) }), `set ${key}`);
    const all = await tunables();
    const current = (key) => {
      const list = Array.isArray(all) ? all : all?.items ?? all?.tunables ?? [];
      const row = list.find((t) => t.key === key);
      return row ? (row.value ?? row.effectiveValue ?? row.current ?? null) : null;
    };

    // ── 1. Test content and set ───────────────────────────────────────────────
    // Approval is four-eyes: a different admin approves the set. The run reuses an approved/published test set, approves
    // one waiting in review, or prepares a new one.
    const setList = await must(await admin('GET', '/v1/admin/mock-exams/sets'), 'sets');
    const testSets = (setList.sets || []).map((x) => x.summary).filter((x) => String(x.code).startsWith('MEC-TEST-'));
    // Owner order (8 Dec 2026, "you can programmatically approve it"): the four-eyes approval is given by a disposable
    // second admin holding only mock_exams:manage, created for this one click and purged at the end.
    const approveAsSecondAdmin = async (id) => {
      const email = `wqa-mec-approver-${RUN_KEY}@example.invalid`;
      const password = `Qa-${randomBytes(18).toString('base64url')}`; console.log(`::add-mask::${password}`);
      const u = await must(await admin('POST', ENDPOINTS.users, {
        name: `WQA mock-exam approver ${RUN_KEY}`, email, role: 'admin', professionId: null, mobileNumber: null, targetExamDate: null, password, sendInvite: false,
      }), 'approver account');
      approverId = u.id;
      await must(await admin('PUT', `/v1/admin/permissions/${u.id}`, { permissions: ['mock_exams:manage'] }), 'approver permission');
      const second = await session(email, password, deriveDeviceId(`${RUN_KEY}:mec-approver`));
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

    // ── 2. Accounts, grants, mentor ───────────────────────────────────────────
    const pw = () => { const p = `Qa-${randomBytes(18).toString('base64url')}`; console.log(`::add-mask::${p}`); return p; };
    const learnerEmail = syntheticEmail(RUN_KEY, 'mec-full');
    const learnerPw = pw();
    const targetExamDate = new Date(Date.now() + 60 * 86_400_000).toISOString().slice(0, 10);
    const learner = await must(await admin('POST', ENDPOINTS.users, {
      name: `WQA mock-exam full ${RUN_KEY}`, email: learnerEmail, role: 'learner', professionId: 'medicine', mobileNumber: null, targetExamDate, password: learnerPw, sendInvite: false,
    }), 'create learner');
    users.push(learner.id);
    const mentorEmail = syntheticEmail(RUN_KEY, 'mec-mentor');
    const expert = await must(await admin('POST', ENDPOINTS.users, {
      name: `WQA mock-exam mentor ${RUN_KEY}`, email: mentorEmail, role: 'expert', professionId: 'medicine', mobileNumber: null, targetExamDate: null, password: pw(), sendInvite: false,
    }), 'create mentor account');
    users.push(expert.id);

    const prevStaff = current('mockexams.staff_emails');
    const prevLead = current('mockexams.mentor_lead_minutes');
    const prevReading = current('mockexams.writing_reading_seconds');
    restore.push(['mockexams.staff_emails', ciLearner], ['mockexams.mentor_lead_minutes', prevLead ?? 30], ['mockexams.writing_reading_seconds', prevReading ?? 300]);
    report.info.previous = { staffListed: Boolean(prevStaff), lead: prevLead, reading: prevReading };
    await setTunable('mockexams.staff_emails', [ciLearner, learnerEmail].filter(Boolean).join(','));
    await setTunable('mockexams.mentor_lead_minutes', 0);
    await sleep(25_000);

    const m = await must(await admin('POST', '/v1/admin/mock-exams/mentors', { expertUserId: expert.id, displayName: `Test mentor ${RUN_KEY}`, professions: ['medicine'], isActive: true }), 'mentor');
    mentorId = m.id ?? m.Id;
    const today = new Date();
    for (const d of [0, 1]) {
      const day = new Date(today.getTime() + d * 86_400_000).getUTCDay();
      await must(await admin('POST', `/v1/admin/mock-exams/mentors/${mentorId}/availability/rules`, { dayOfWeek: day, startTime: '00:00', endTime: '23:30' }), 'availability');
    }
    check('M1', 'disposable mentor with availability', Boolean(mentorId));

    for (const kind of ['full_mock', 'writing_personal', 'speaking_mentor']) {
      await must(await admin('POST', '/v1/admin/mock-exams/grants', { userIdOrEmail: learner.id, kind, quantity: 1, validityDays: 7, reason: `Mock Exam Centre full run ${RUN_KEY}` }), `grant ${kind}`);
    }

    // ── 3. Sitting ────────────────────────────────────────────────────────────
    const me = await session(learnerEmail, learnerPw, deriveDeviceId(`${RUN_KEY}:mec-full`));
    await must(await me('POST', '/v1/mock-exams/acknowledge-computer-based'), 'acknowledge');
    const created = await must(await me('POST', '/v1/mock-exams/sittings', { writingRoute: 'personal', speakingRoute: 'mentor', timezone: 'UTC' }), 'create sitting');
    const sid = created.id;
    check('X1', 'sitting created on the test set (Personal Writing + Real Mentor)', Boolean(sid) && created.writingRoute === 'personal' && created.speakingRoute === 'mentor');
    const tooEarly = await me('POST', `/v1/mock-exams/sittings/${sid}/start`);
    check('X2', 'start refused before the equipment check', !tooEarly.ok && code(tooEarly) === 'mock_exam_equipment_required', brief(tooEarly));
    await must(await me('POST', `/v1/mock-exams/sittings/${sid}/equipment-check`, {
      audioPlayed: true, headphonesConfirmed: true, microphoneWorking: true, screenSizeOk: true, connectionOk: true, userAgent: 'mec-harness', screenWidth: 1440, screenHeight: 900,
    }), 'equipment check');
    const started = await must(await me('POST', `/v1/mock-exams/sittings/${sid}/start`), 'start');
    check('X3', 'timed exam started; Listening open, the rest locked', started.state === 'in_progress'
      && section(started, 'listening').state === 'ready' && section(started, 'reading').state === 'locked', `${section(started, 'listening').state}/${section(started, 'reading').state}`);
    const outOfOrder = await me('POST', `/v1/mock-exams/sittings/${sid}/launch/reading`);
    check('X4', 'Reading cannot be opened before Listening (strict order)', !outOfOrder.ok, brief(outOfOrder));

    // Listening (a candidate passes the sound check first, as in the app)
    await must(await me('POST', '/v1/listening-pathway/audio-check', { outcome: 'clear', volumeLevel: 70 }), 'listening sound check');
    const lLaunch = await must(await me('POST', `/v1/mock-exams/sittings/${sid}/launch/listening`), 'launch listening');
    const lq = new URL(lLaunch.launchRoute, 'https://x').searchParams;
    const lAttempt = await must(await me('POST', `/v1/listening-papers/papers/${lq.get('paperId')}/attempts`, {
      mode: 'exam', mockAttemptId: lq.get('mockAttemptId'), mockSectionId: lq.get('mockSectionId'),
    }), 'start listening attempt');
    const lSubmit = await me('POST', `/v1/listening-papers/attempts/${lAttempt.attemptId}/submit`, { answers: {} }, { 'Idempotency-Key': `listening-submit:${lAttempt.attemptId}` });
    check('L1', 'Listening submitted; no score or answers shown at submission', lSubmit.ok && lSubmit.json?.reviewLocked === true, brief(lSubmit));
    const lReview = await me('GET', `/v1/listening-papers/attempts/${lAttempt.attemptId}/review`);
    check('L2', 'Listening review locked while the sitting is open', !lReview.ok && code(lReview) === 'mock_exam_review_locked', brief(lReview));
    const afterL = await waitFor('Listening score', async () => { const v = await sitting(me, sid); return section(v, 'listening').state === 'scored' ? v : null; }, { tries: 20, every: 6_000 });
    check('L3', 'Listening scored by the engine; Reading now open', section(afterL, 'reading').state === 'ready', `raw ${section(afterL, 'listening').rawScore}/${section(afterL, 'listening').rawMax}, scaled ${section(afterL, 'listening').scaledScore}`);

    // Reading
    const rLaunch = await must(await me('POST', `/v1/mock-exams/sittings/${sid}/launch/reading`), 'launch reading');
    const rq = new URL(rLaunch.launchRoute, 'https://x').searchParams;
    const rAttempt = await must(await me('POST', `/v1/reading-papers/papers/${rq.get('paperId')}/attempts?mockAttemptId=${encodeURIComponent(rq.get('mockAttemptId'))}&mockSectionId=${encodeURIComponent(rq.get('mockSectionId'))}`), 'start reading attempt');
    const rSubmit = await me('POST', `/v1/reading-papers/attempts/${rAttempt.attemptId}/submit`, undefined, { 'Idempotency-Key': `reading-submit:${rAttempt.attemptId}` });
    check('R1', 'Reading submitted', rSubmit.ok, brief(rSubmit) + (rSubmit.ok ? '' : ` ${rSubmit.json?.message ?? ''}`));
    const rReview = await me('GET', `/v1/reading-papers/attempts/${rAttempt.attemptId}/review`);
    check('R2', 'Reading review locked while the sitting is open', !rReview.ok, brief(rReview));
    const afterR = await waitFor('Reading score', async () => { const v = await sitting(me, sid); return section(v, 'reading').state === 'scored' ? v : null; }, { tries: 20, every: 6_000 });
    check('R3', 'Reading scored; Writing now open', section(afterR, 'writing').state === 'ready', `raw ${section(afterR, 'reading').rawScore}, scaled ${section(afterR, 'reading').scaledScore}`);

    // Writing (personal route)
    const wStart = await must(await me('POST', `/v1/mock-exams/sittings/${sid}/writing/start`), 'start writing');
    report.info.writingReadingSeconds = prevReading;
    const earlySave = await me('PUT', `/v1/mock-exams/sittings/${sid}/writing`, { text: 'x', baseRevision: 0 });
    check('W1', 'typing refused during the reading time', !earlySave.ok && code(earlySave) === 'mock_exam_writing_reading_time', brief(earlySave));
    const w = await me('GET', `/v1/mock-exams/sittings/${sid}/writing`);
    const readingEnds = Date.parse(w.json?.readingEndsAt ?? wStart?.readingEndsAt ?? '') || Date.now() + 305_000;
    await sleep(Math.max(0, readingEnds - Date.now()) + 3_000);
    const saved = await must(await me('PUT', `/v1/mock-exams/sittings/${sid}/writing`, { text: LETTER, baseRevision: 0 }), 'save letter');
    check('W2', 'letter autosaved', saved.revision === 1);
    await must(await me('POST', `/v1/mock-exams/sittings/${sid}/writing/submit`, { text: LETTER, baseRevision: saved.revision, trigger: 'manual' }), 'submit letter');
    const afterW = await sitting(me, sid);
    check('W3', 'Writing submitted to the personal assessor; L/R/W complete', section(afterW, 'writing').state === 'assessing' && Boolean(afterW.lrwCompletedAt), section(afterW, 'writing').state);
    check('W4', 'L and R scores are released once Listening, Reading and Writing are done (by design)', section(afterW, 'listening').scoreReleased === true && section(afterW, 'writing').scaledScore == null, `scoreReleased=${section(afterW, 'listening').scoreReleased}`);

    // Speaking (real mentor)
    const slots = await must(await me('GET', `/v1/mock-exams/sittings/${sid}/speaking/slots`), 'slots');
    const slot = (slots.slots || []).find((s) => s.mentorId === mentorId);
    check('S1', 'mentor slots offered after the written exam', Boolean(slot), `earliest ${slots.earliestUtc}, ${slots.slots?.length ?? 0} slots`);
    const noPolicy = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/book`, { mentorId, startUtc: slot.startUtc, acceptPolicy: false, policyVersion: null, timezone: 'UTC' });
    check('S2', 'booking refused without accepting the policy', !noPolicy.ok && code(noPolicy) === 'mock_exam_policy_not_accepted', brief(noPolicy));
    const policy = await must(await me('GET', '/v1/mock-exams/policy'), 'policy');
    const booked = await must(await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/book`, { mentorId, startUtc: slot.startUtc, acceptPolicy: true, policyVersion: policy.version ?? policy.policyVersion, timezone: 'UTC' }), 'book');
    const bookingId = booked.booking?.id;
    check('S3', 'Speaking appointment booked', Boolean(bookingId) && booked.booking?.status === 'confirmed', booked.booking?.startUtc);
    const again = await me('POST', `/v1/mock-exams/sittings/${sid}/speaking/book`, { mentorId, startUtc: slot.startUtc, acceptPolicy: true, policyVersion: policy.version ?? policy.policyVersion, timezone: 'UTC' });
    check('S4', 'a second booking is refused (no double booking)', !again.ok, brief(again));
    const earlyDone = await admin('POST', `/v1/admin/mock-exams/bookings/${bookingId}/complete`);
    check('S5', 'completion refused before the session has taken place', !earlyDone.ok && code(earlyDone) === 'mock_exam_booking_not_started', brief(earlyDone));

    // Writing assessment by the admin as personal assessor, while the appointment time arrives.
    const ref = afterW.reference;
    const wq = await must(await admin('GET', '/v1/admin/mock-exams/assessments?component=writing'), 'writing queue');
    const wa = (wq.items || []).find((a) => a.reference === ref);
    check('A1', 'personal Writing assessment queued for the assessor', Boolean(wa));
    await must(await admin('PUT', `/v1/admin/mock-exams/assessments/${wa.id}/draft`, {
      criteria: { purpose: 2, content: 5, conciseness_clarity: 5, genre_style: 5, organisation_layout: 5, language: 5 }, scaledScore: 300,
      writtenFeedback: 'Staff test feedback: the letter states its purpose but omits the clinical details from the case notes. Add the relevant findings and medication.',
    }), 'writing draft');
    const noVoice = await admin('POST', `/v1/admin/mock-exams/assessments/${wa.id}/publish`);
    check('A2', 'Writing feedback cannot be published without voice feedback', !noVoice.ok && code(noVoice) === 'mock_exam_voice_required', brief(noVoice));
    const form = new FormData();
    form.append('file', new Blob([silentWav()], { type: 'audio/wav' }), 'feedback.wav');
    const up = await admin.raw('POST', `/v1/admin/mock-exams/assessments/${wa.id}/files/voice?durationSeconds=1`, { body: form });
    check('A3', 'voice feedback uploaded', up.ok, `HTTP ${up.status}`);
    const wPub = await admin('POST', `/v1/admin/mock-exams/assessments/${wa.id}/publish`);
    check('A4', 'Writing assessment published', wPub.ok, brief(wPub));
    const midway = await sitting(me, sid);
    check('A5', 'no Writing/Speaking score or result shown while Speaking is still outstanding', (midway.sections || []).filter((s) => s.component === 'writing' || s.component === 'speaking').every((s) => s.scaledScore == null) && !midway.result, midway.state);

    const startMs = Date.parse(booked.booking.startUtc);
    const waitMs = startMs + 10.5 * 60_000 - Date.now();
    report.info.speakingWaitMinutes = Math.round(waitMs / 60_000);
    console.log(`waiting ${report.info.speakingWaitMinutes} min for the Speaking appointment to pass`);
    if (waitMs > 0) await sleep(waitMs);
    const done = await admin('POST', `/v1/admin/mock-exams/bookings/${bookingId}/complete`);
    check('S6', 'mentor session confirmed as completed', done.ok, brief(done));
    const sq = await must(await admin('GET', '/v1/admin/mock-exams/assessments?component=speaking'), 'speaking queue');
    const sa = (sq.items || []).find((a) => a.reference === ref);
    check('S7', 'Speaking assessment queued for the mentor', Boolean(sa));
    await must(await admin('PUT', `/v1/admin/mock-exams/assessments/${sa.id}/draft`, {
      criteria: { intelligibility: 4, fluency: 4, appropriateness: 4, grammar_expression: 4, relationship_building: 2, patient_perspective: 2, structure: 2, information_gathering: 2, information_giving: 2 },
      writtenFeedback: 'Staff test feedback: clear speech and good structure; explore the patient\'s concerns earlier and check understanding before closing.',
    }), 'speaking draft');
    const sPub = await admin('POST', `/v1/admin/mock-exams/assessments/${sa.id}/publish`);
    check('S8', 'Speaking assessment published (scaled score derived from the criteria)', sPub.ok, brief(sPub) + ` scaled ${sPub.json?.scaledScore ?? ''}`);

    // ── 4. Result ─────────────────────────────────────────────────────────────
    const final = await waitFor('published result', async () => { const v = await sitting(me, sid); return v.result ? v : null; }, { tries: 20, every: 6_000 });
    const res = final.result;
    report.info.result = { status: res.status, listening: res.listening, reading: res.reading, writing: res.writing, speaking: res.speaking };
    check('P1', 'whole Mock published with all four scores', final.state === 'published' && res.status === 'complete'
      && [res.listening, res.reading, res.writing, res.speaking].every((x) => Number.isFinite(x?.scaled)), `${final.state}/${res.status}`);
    check('P2', 'Writing and Speaking results equal the assessors\' scores', res.writing?.scaled === 300 && res.speaking?.scaled === sPub.json?.scaledScore);
    const fb = section(final, 'writing').feedback;
    check('P3', 'candidate sees written + voice feedback', Boolean(fb?.written) && fb?.hasVoice === true);
    const lOpen = await me('GET', `/v1/listening-papers/attempts/${lAttempt.attemptId}/review`);
    check('P4', 'Listening review opens once the Mock is complete', lOpen.ok, brief(lOpen));
    const pdf = await me.raw('GET', `/v1/mock-exams/sittings/${sid}/result/pdf`, {});
    const pdfBytes = Buffer.from(await pdf.arrayBuffer());
    check('P5', 'Statement PDF downloads', pdf.ok && pdfBytes.subarray(0, 4).toString() === '%PDF', `HTTP ${pdf.status}, ${pdfBytes.length} bytes`);
    const adminPdf = await admin.raw('GET', `/v1/admin/mock-exams/sittings/${sid}/statement.pdf`, {});
    check('P6', 'admin statement PDF downloads', adminPdf.ok, `HTTP ${adminPdf.status}`);
    const dash = await must(await me('GET', '/v1/mock-exams/dashboard'), 'dashboard');
    const full = (dash.balances || []).find((b) => b.kind === 'full_mock');
    check('P7', 'the Full Mock unit is spent (one sitting, one unit)', (full?.available ?? -1) === 0 && (full?.inUse ?? 0) === 1 && (full?.granted ?? 0) === 1, JSON.stringify(full ?? {}));
    const detail = await must(await admin('GET', `/v1/admin/mock-exams/sittings/${sid}`), 'admin detail');
    const msgs = detail.messages ?? detail.outbox ?? [];
    report.info.messages = msgs.map((x) => ({ kind: x.kind ?? x.type, status: x.status, attempts: x.attempts }));
    check('P8', 'result e-mail queued or sent once', msgs.filter((x) => String(x.kind ?? x.type ?? '').includes('result')).length === 1, JSON.stringify(report.info.messages));
    report.info.events = (detail.events || []).map((e) => e.kind ?? e.type).slice(0, 60);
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
    if (setId) {
      await admin('POST', `/v1/admin/mock-exams/sets/${setId}/transition`, { action: 'retire' })
        .then((r) => report.cleanup.push(r.ok ? 'test set retired' : `SET NOT RETIRED ${brief(r)}`));
    }
    if (mentorId && users[1]) {
      await admin('POST', '/v1/admin/mock-exams/mentors', { expertUserId: users[1], displayName: `Test mentor ${RUN_KEY}`, professions: ['medicine'], isActive: false })
        .then((r) => report.cleanup.push(r.ok ? 'test mentor deactivated' : `MENTOR NOT DEACTIVATED ${brief(r)}`));
    }
    for (const id of users) {
      await admin('POST', `/v1/admin/users/${id}/delete`, { reason: `Mock Exam Centre full run ${RUN_KEY} cleanup` })
        .then((r) => report.cleanup.push(r.ok ? 'disposable account purged' : `ACCOUNT NOT PURGED ${id}: ${brief(r)}`));
    }
    for (const [key, value] of restore) {
      await admin('PUT', `/v1/admin/tunables/${encodeURIComponent(key)}`, { value })
        .then((r) => report.cleanup.push(r.ok ? `${key} restored` : `${key} NOT RESTORED ${brief(r)}`));
    }
    const failed = report.checks.filter((c) => !c.pass);
    report.summary = { total: report.checks.length, failed: failed.length };
    writeFileSync('mock-exam-full-run-results.json', JSON.stringify(report, null, 2));
    console.log(`INFO ${JSON.stringify(report.info)}`);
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
