#!/usr/bin/env node
// Owner-ordered (7 Dec 2026: "switch it to staff_only and test it with harness accounts") production check of the Mock
// Examination Centre (docs/MOCK-EXAM-CENTRE-2026-12-07.md section 7). Run on demand from Actions only, as phase
// `mock-exams` of the manual-dispatch workflow report-30nov-qa; never on a schedule, a push or a pull request.
// It switches the release mode to staff_only, provisions two disposable synthetic learners (one listed as a staff test
// account, one not), checks the release gate, the computer-based confirmation, the admin grant and ledger, sitting
// creation, role separation and the public surfaces, then purges both learners. It leaves the release mode on
// staff_only with only the stored CI test learner listed. No payment is made; no e-mail address, password, token or
// content text is printed.
//   node scripts/qa/mock-exam-centre-check.mjs
import { randomBytes } from 'node:crypto';
import { pathToFileURL } from 'node:url';
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, checks: [], info: {}, cleanup: [] };

function check(ref, name, pass, detail = '') {
  report.checks.push({ ref, name, pass: Boolean(pass), detail });
  console.log(`${pass ? 'PASS' : 'FAIL'}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}
const code = (r) => r?.json?.code ?? r?.json?.errorCode ?? r?.json?.error?.code ?? '';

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

async function setTunable(admin, key, value) {
  await admin.put(`/v1/admin/tunables/${encodeURIComponent(key)}`, { value });
}

/** Tunables reach every API process within about 20 s; wait until the public status shows the mode. */
async function waitForMode(mode) {
  for (let i = 0; i < 12; i += 1) {
    const s = await (await fetch(`${API_URL}/v1/mock-exams/status`)).json().catch(() => null);
    if (s?.releaseMode === mode) return true;
    await sleep(5_000);
  }
  return false;
}

/** The staff list is read per request; give every process time to pick up a new list. */
const settle = () => sleep(25_000);

export async function main() {
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  const ciLearner = (process.env.OET_CI_LEARNER_EMAIL || '').trim();
  const users = [];
  try {
    // ── 1. Coming Soon before the switch, then staff_only ─────────────────────
    const before = await (await fetch(`${API_URL}/v1/mock-exams/status`)).json().catch(() => null);
    report.info.modeBefore = before?.releaseMode ?? null;

    const pw = () => {
      const p = `Qa-${randomBytes(18).toString('base64url')}`;
      console.log(`::add-mask::${p}`);
      return p;
    };
    const staffEmail = syntheticEmail(RUN_KEY, 'mec-staff');
    const otherEmail = syntheticEmail(RUN_KEY, 'mec-other');
    const staffPw = pw();
    const otherPw = pw();
    const staff = await api.createLearner(admin, { email: staffEmail, name: `WQA mock-exam staff ${RUN_KEY}`, professionId: 'medicine', password: staffPw });
    users.push(staff.userId);
    const other = await api.createLearner(admin, { email: otherEmail, name: `WQA mock-exam other ${RUN_KEY}`, professionId: 'medicine', password: otherPw });
    users.push(other.userId);

    await setTunable(admin, 'mockexams.staff_emails', [ciLearner, staffEmail].filter(Boolean).join(','));
    await setTunable(admin, 'mockexams.release_mode', 'staff_only');
    check('G1', 'release mode reaches staff_only on the public status', await waitForMode('staff_only'));
    await settle();

    const status = await (await fetch(`${API_URL}/v1/mock-exams/status`, { headers: { Origin: 'https://oetwithdrhesham.co.uk' } }));
    const statusJson = await status.json().catch(() => null);
    check('G2', 'anonymous status still says Coming Soon (website keeps its Coming Soon block)', statusJson?.comingSoon === true && statusJson?.available === false);
    check('G3', 'status answers the website origin (CORS)', (status.headers.get('access-control-allow-origin') || '') !== '');

    const landing = await (await fetch(`${API_URL}/v1/public/ads/landing`)).json().catch(() => null);
    check('G4', 'ads page keeps Mock Exams as Coming Soon in staff_only', landing?.mocks?.enabled === false);

    const staffCall = await learnerSession(staffEmail, staffPw, deriveDeviceId(`${RUN_KEY}:mec-staff`));
    const otherCall = await learnerSession(otherEmail, otherPw, deriveDeviceId(`${RUN_KEY}:mec-other`));

    // ── 2. The release gate ───────────────────────────────────────────────────
    const blocked = await otherCall('GET', '/v1/mock-exams/catalogue');
    check('R1', 'a learner NOT on the staff list is refused (Coming Soon)', !blocked.ok && code(blocked) === 'mock_exams_coming_soon', `HTTP ${blocked.status} ${code(blocked)}`);
    const blockedSit = await otherCall('POST', '/v1/mock-exams/sittings', { writingRoute: 'standard', speakingRoute: 'virtual' });
    check('R2', 'a learner NOT on the staff list cannot create a sitting', !blockedSit.ok && code(blockedSit) === 'mock_exams_coming_soon', `HTTP ${blockedSit.status} ${code(blockedSit)}`);

    const cat = await staffCall('GET', '/v1/mock-exams/catalogue');
    check('R3', 'a staff test learner opens the catalogue', cat.ok, `HTTP ${cat.status} ${code(cat)}`);
    check('R4', 'catalogue says computer-based only, profession medicine', cat.json?.computerBasedOnly === true && cat.json?.profession === 'medicine');
    check('R5', 'no Mock product is on sale (no approved price yet)', Array.isArray(cat.json?.products) && cat.json.products.length === 0, `products=${cat.json?.products?.length}`);
    const policy = await staffCall('GET', '/v1/mock-exams/policy');
    check('R6', 'the Speaking policy warning is the brief\'s wording', String(policy.json?.warning || '').startsWith('Your Speaking Mock appointment may be rescheduled')
      && String(policy.json?.warning || '').includes('No replacement Speaking session or credit refund'));
    report.info.policy = { rescheduleLimit: policy.json?.rescheduleLimit, noticeHours: policy.json?.rescheduleMinNoticeHours, noShow: policy.json?.noShowPolicy, sla: policy.json?.sla };

    // ── 3. Role separation ────────────────────────────────────────────────────
    const asAdmin = await staffCall('GET', '/v1/admin/mock-exams/overview');
    check('S1', 'a learner cannot open the admin Mock endpoints', asAdmin.status === 401 || asAdmin.status === 403, `HTTP ${asAdmin.status}`);
    const asMentor = await staffCall('GET', '/v1/expert/mock-exams/me');
    check('S2', 'a learner cannot open the mentor Mock endpoints', asMentor.status === 401 || asMentor.status === 403, `HTTP ${asMentor.status}`);
    const anon = await fetch(`${API_URL}/v1/mock-exams/dashboard`);
    check('S3', 'signed-out callers are refused', anon.status === 401, `HTTP ${anon.status}`);

    // ── 4. Confirmation, entitlement and ledger ───────────────────────────────
    const noAck = await staffCall('POST', '/v1/mock-exams/sittings', { writingRoute: 'standard', speakingRoute: 'virtual' });
    check('E1', 'a sitting is refused before the computer-based confirmation', !noAck.ok && code(noAck) === 'mock_exam_computer_based_ack_required', `HTTP ${noAck.status} ${code(noAck)}`);
    const ack = await staffCall('POST', '/v1/mock-exams/acknowledge-computer-based');
    check('E2', 'the computer-based confirmation is recorded', ack.ok, `HTTP ${ack.status}`);

    const dash0 = await staffCall('GET', '/v1/mock-exams/dashboard');
    const full0 = (dash0.json?.balances || []).find((b) => b.kind === 'full_mock');
    check('E3', 'a new learner holds no Full Mock', dash0.ok && (full0?.available ?? 0) === 0, `available=${full0?.available}`);

    const sets = await admin.get('/v1/admin/mock-exams/sets');
    report.info.inventory = sets?.inventory ?? null;
    report.info.setCount = Array.isArray(sets?.sets) ? sets.sets.length : null;
    const noEntitlement = await staffCall('POST', '/v1/mock-exams/sittings', { writingRoute: 'standard', speakingRoute: 'virtual' });
    check('E4', 'a sitting is refused without a Full Mock entitlement', !noEntitlement.ok, `HTTP ${noEntitlement.status} ${code(noEntitlement)}`);

    await admin.post('/v1/admin/mock-exams/grants', { userIdOrEmail: staff.userId, kind: 'full_mock', quantity: 1, validityDays: 7, reason: `Mock Exam Centre harness check ${RUN_KEY}` });
    const dash1 = await staffCall('GET', '/v1/mock-exams/dashboard');
    const full1 = (dash1.json?.balances || []).find((b) => b.kind === 'full_mock');
    check('E5', 'an admin grant shows one Full Mock on the candidate dashboard', (full1?.available ?? 0) === 1, `available=${full1?.available}`);
    const ledger = await admin.get(`/v1/admin/mock-exams/candidates/ledger?q=${encodeURIComponent(staff.userId)}`);
    check('E6', 'the admin ledger shows the grant and the confirmation', Array.isArray(ledger?.lots) && ledger.lots.length === 1 && Boolean(ledger?.acknowledgedAt));
    const premium = await staffCall('POST', '/v1/mock-exams/sittings', { writingRoute: 'personal', speakingRoute: 'virtual' });
    check('E7', 'the personal Writing route is refused without its upgrade', !premium.ok, `HTTP ${premium.status} ${code(premium)}`);

    // ── 5. Sitting creation (needs a Published content set for medicine) ──────
    const sit = await staffCall('POST', '/v1/mock-exams/sittings', { writingRoute: 'standard', speakingRoute: 'virtual', timezone: 'Europe/London' });
    if (sit.ok) {
      const sittingId = sit.json?.id ?? sit.json?.sittingId ?? sit.json?.sitting?.id;
      check('X1', 'a staff learner with a Full Mock creates a sitting on an unseen set', Boolean(sittingId));
      const dash2 = await staffCall('GET', '/v1/mock-exams/dashboard');
      const full2 = (dash2.json?.balances || []).find((b) => b.kind === 'full_mock');
      check('X2', 'the Full Mock is held (not yet spent) by the sitting', (full2?.available ?? -1) === 0 && (full2?.inUse ?? 0) === 1);
      const second = await staffCall('POST', '/v1/mock-exams/sittings', { writingRoute: 'standard', speakingRoute: 'virtual' });
      check('X3', 'a second open sitting is refused', !second.ok, `HTTP ${second.status} ${code(second)}`);
      const view = await staffCall('GET', `/v1/mock-exams/sittings/${sittingId}`);
      check('X4', 'no exam content is exposed before the start', view.ok && !JSON.stringify(view.json || {}).match(/caseNotes|modelAnswer|correctAnswer/i));
      const cancel = await staffCall('POST', `/v1/mock-exams/sittings/${sittingId}/cancel`);
      const dash3 = await staffCall('GET', '/v1/mock-exams/dashboard');
      const full3 = (dash3.json?.balances || []).find((b) => b.kind === 'full_mock');
      check('X5', 'cancelling before the start returns the Full Mock', cancel.ok && (full3?.available ?? 0) === 1, `HTTP ${cancel.status}`);
    } else {
      report.info.sittingBlockedBy = code(sit);
      check('X0', 'without a Published medicine set the sitting is refused honestly (no content imported yet)',
        code(sit) === 'mock_exam_no_unseen_set', `HTTP ${sit.status} ${code(sit)}`);
      const dashAfter = await staffCall('GET', '/v1/mock-exams/dashboard');
      const fullAfter = (dashAfter.json?.balances || []).find((b) => b.kind === 'full_mock');
      check('X6', 'a refused sitting holds no entitlement', (fullAfter?.available ?? 0) === 1 && (fullAfter?.inUse ?? 0) === 0);
    }

    // ── 6. Practice is untouched ──────────────────────────────────────────────
    const practice = await staffCall('GET', '/v1/mocks');
    check('P1', 'the practice mock list does not show Centre attempts', !JSON.stringify(practice.json || {}).includes('exam_centre'), `HTTP ${practice.status}`);

    // ── 7. Admin hub reads ────────────────────────────────────────────────────
    for (const path of ['/overview', '/sittings', '/mentors', '/products', '/sets']) {
      const ok = await admin.get(`/v1/admin/mock-exams${path}`).then(() => true).catch((e) => { report.info[`admin${path}`] = e.message; return false; });
      check('A1', `admin ${path} opens`, ok);
    }
  } finally {
    for (const id of users) {
      await admin.post(`/v1/admin/users/${id}/delete`, { reason: `Mock Exam Centre check ${RUN_KEY} cleanup` })
        .then(() => report.cleanup.push('disposable learner purged'))
        .catch((e) => report.cleanup.push(`LEARNER NOT PURGED ${id}: ${e.message}`));
    }
    // Owner order: leave the Centre on staff_only; only the stored CI test learner stays listed.
    await setTunable(admin, 'mockexams.staff_emails', ciLearner).then(() => report.cleanup.push('staff list = stored CI test learner only'))
      .catch((e) => report.cleanup.push(`STAFF LIST NOT RESET: ${e.message}`));
    await setTunable(admin, 'mockexams.release_mode', 'staff_only').catch(() => {});
    const failed = report.checks.filter((c) => !c.pass);
    report.summary = { total: report.checks.length, failed: failed.length };
    writeFileSync('mock-exam-centre-check-results.json', JSON.stringify(report, null, 2));
    console.log(`INFO ${JSON.stringify({ modeBefore: report.info.modeBefore, setCount: report.info.setCount, inventory: report.info.inventory, sittingBlockedBy: report.info.sittingBlockedBy, policy: report.info.policy })}`);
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
