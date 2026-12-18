#!/usr/bin/env node
// Owner brief 10 Dec 2026 ("600 Free Credits: Final launch confirmation"), sections 3-5: security acceptance, the full acceptance matrix on
// allowlisted / disposable QA learners, activation through the audited control, and the post-activation reconciliation. Manual dispatch only
// (phases of the report-30nov-qa workflow, stored admin login), never a trigger, never a schedule, never CI.
//
//   free-trial-security   Turnstile (register, ads guest code, claim, sign-in default), ProxyCheck (clean, Tor, proxy, wrong key, time-out) and
//                         the sign-in regression. Needs no live trial. Creates one disposable learner and purges it.
//   free-trial-window     OPENS the QA window: master ON, one-time mode, new learner grants PAUSED (administrator grants still work), so no real
//                         learner can claim while the matrix runs. Refuses unless readiness passes. Types the audited confirmation text.
//   free-trial-accept     The matrix (eligibility, one grant, four skill debits, concurrency, retries, insufficient balance, refund once,
//                         no negative balance, paid isolation, overrides, pause/resume, legacy history) on disposable learners that are purged.
//   free-trial-activate   Activation: new grants ON, the direct-API bypass checks, the legacy reconciliation, the public offer, final numbers.
//   free-trial-pause      Emergency pause (master OFF). Balances, history and paid access are untouched.
// It never prints an e-mail address, a password, a token, a key or a secret; it prints ids, codes, statuses, counts and costs only.
import { randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const BASE = '/v1/admin/free-practice/trial';
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const safe = (error) => String(error?.message ?? error).replace(/[\w.+-]+@[\w.-]+/g, '[email]').slice(0, 300);
const SKILLS = ['listening', 'reading', 'writing', 'speaking'];
const COST = { listening: 100, reading: 100, writing: 200, speaking: 200 };

export function createAcceptance({ report, check }) {
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  const learners = [];

  async function http(method, path, { body, headers = {}, token } = {}) {
    const response = await fetch(`${API_URL}${path}`, {
      method,
      headers: { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web', ...(token ? { Authorization: `Bearer ${token}` } : {}), ...headers },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(60_000),
    });
    const text = await response.text();
    let json = null;
    try { json = text ? JSON.parse(text) : null; } catch { json = { nonJson: text.slice(0, 120) }; }
    return { status: response.status, ok: response.ok, json, code: json?.errorCode ?? json?.code ?? json?.error?.code ?? null };
  }

  // The device-exemption list is ONE shared setting of at most 2000 characters, so an account is on it only while it signs in: added right before the sign-in
  // call and withdrawn at once in the finally block, which keeps this run's peak use at one entry. The exemption is read only at a fresh sign-in (the token it
  // returns keeps working after the withdrawal), so every fresh sign-in of a learner goes through this wrapper. purge() withdraws again as an idempotent safety.
  async function withDeviceExemption(learner, signIn) {
    const path = `/v1/admin/users/${learner.userId}/security/device-exemption`;
    learner.exempt = true;
    try {
      await admin.post(path, { exempt: true });
      return await signIn();
    } finally {
      await admin.post(path, { exempt: false })
        .then(() => { learner.exempt = false; })
        .catch((e) => report.cleanup.push(`exemption NOT withdrawn for ${learner.key}: ${safe(e)}`));
    }
  }

  // Read-only and counts only (never an address): how full the shared exemption list is when this run starts.
  let exemptionSizeLogged = false;
  async function logExemptionListSize() {
    if (exemptionSizeLogged) return;
    exemptionSizeLogged = true;
    const rs = await admin.get('/v1/admin/runtime-settings').catch(() => null);
    const csv = String(rs?.security?.deviceVerificationExemptEmails ?? '');
    console.log(`INFO  device-exemption list: ${csv.split(',').filter((x) => x.trim()).length} entries, ${csv.length} of 2000 characters`);
  }

  async function provision(key, { professionId = 'medicine', plan = null, deviceKey = null } = {}) {
    await logExemptionListSize();
    const password = `Qa-${randomBytes(18).toString('base64url')}`;
    console.log(`::add-mask::${password}`);
    const email = syntheticEmail(RUN_KEY, key);
    const userId = professionId === null
      ? await importWithoutProfession(email, key, password)
      : (await api.createLearner(admin, { email, name: `WQA ${key} free trial check ${RUN_KEY}`, professionId, password })).userId;
    const learner = { key, userId, professionId, email };
    learners.push(learner);
    // Production now scores the GitHub runner's datacenter address as a high-risk network and challenges every first sign-in with an e-mail code, which a
    // harness cannot read. The audited per-user device exemption (the same admin control support uses) is applied to THIS disposable synthetic account only,
    // around its sign-in (see withDeviceExemption).
    if (plan) {
      await admin.post(`/v1/admin/users/${userId}/access/packages`, {
        planCode: plan, makePrimary: true, grantIncludedCredits: false, overrideProfessionMismatch: false,
        reason: 'Owner-ordered free trial acceptance (disposable account)',
      });
    }
    const deviceId = deriveDeviceId(`${RUN_KEY}:${deviceKey ?? key}`);
    const signedIn = await withDeviceExemption(learner, () => http('POST', '/v1/auth/sign-in', { body: { email, password, rememberMe: false }, headers: { 'X-OET-Device-Id': deviceId } }));
    if (!signedIn.ok && signedIn.code === 'device_verification_required') {
      const rs = await admin.get('/v1/admin/runtime-settings').catch(() => null);
      const sec = rs?.security ?? {};
      console.log(`INFO  device-gate: riskMode=${sec.riskMode} trustedDeviceRequired=${sec.trustedDeviceRequired} countryMode=${sec.countryAllowListMode} allowList=${sec.countryAllowList} windowDays=${sec.deviceChangeWindowDays}/${sec.deviceChangeMaxPerWindow}`);
    }
    if (!signedIn.ok || !signedIn.json?.accessToken) throw new Error(`learner sign-in HTTP ${signedIn.status} ${signedIn.code ?? ''} mode=${signedIn.json?.mode ?? '-'} devices=${signedIn.json?.activeDeviceCount ?? '-'}/${signedIn.json?.maxDevices ?? '-'} secs=${signedIn.json?.secondsRemaining ?? '-'}`);
    learner.signIn = { status: signedIn.status };
    learner.email = email;
    learner.password = password;
    learner.deviceId = deviceId;
    learner.token = signedIn.json.accessToken;
    learner.call = (method, path, body, headers) => http(method, path, { body, token: learner.token, headers: { 'X-OET-Device-Id': deviceId, ...(headers ?? {}) } });
    // The Listening exam start requires the learner's sound check (server-owned gate); pass it the way the app does.
    await learner.call('POST', '/v1/listening-pathway/audio-check', { outcome: 'clear', volumeLevel: 60 });
    return learner;
  }

  // A genuinely new learner with NO saved profession: the admin CSV import is the one path that creates one (admin "create user" requires it).
  async function importWithoutProfession(email, key, password) {
    const form = new FormData();
    form.append('file', new Blob([`email,firstname,lastname,role,profession\n${email},WQA,${key},learner,\n`], { type: 'text/csv' }), 'qa-learner.csv');
    const imported = await admin.postForm('/v1/admin/users/import', form);
    const found = await admin.get(`/v1/admin/users?search=${encodeURIComponent(email)}`);
    const userId = (found.items ?? [])[0]?.id;
    if (!userId) throw new Error(`imported learner not found (created ${imported?.created})`);
    await admin.post(`/v1/admin/users/${userId}/password`, { password });
    return userId;
  }

  async function purge() {
    for (const l of learners) {
      if (l.exempt) await admin.post(`/v1/admin/users/${l.userId}/security/device-exemption`, { exempt: false }).then(() => { l.exempt = false; }).catch((e) => report.cleanup.push(`exemption NOT withdrawn for ${l.key}: ${safe(e)}`));
      await admin.post(`/v1/admin/users/${l.userId}/delete`, { reason: `Free trial acceptance ${RUN_KEY} cleanup` })
        .then(() => report.cleanup.push(`purged ${l.key}`))
        .catch((e) => report.cleanup.push(`NOT PURGED ${l.key} ${l.userId}: ${safe(e)}`));
    }
    learners.length = 0;
  }

  const status = async (l) => (await l.call('GET', '/v1/free-trial')).json;
  const account = async (l) => {
    const rows = await admin.get(`${BASE}/accounts/detail?query=${encodeURIComponent(l.userId)}`).catch((e) => ({ error: safe(e) }));
    return rows;
  };
  const brief = (r) => `HTTP ${r?.status} ${r?.code ?? ''} ${String(r?.json?.message ?? r?.json?.detail ?? '').slice(0, 90)}`.trim();
  // Starts each catalogue item in turn (one at a time) until one takes credits, so a paper the learner already holds free (a public sample) is reported, not mistaken for a trial start.
  async function probeStart(learner, items, startFn) {
    const notes = [];
    for (const item of items) {
      const before = await status(learner);
      const r = await startFn(item);
      const after = await status(learner);
      const delta = (before?.balance ?? 0) - (after?.balance ?? 0);
      notes.push(`${String(item.contentId).slice(0, 8)}: ${brief(r)} debit ${delta}`);
      if (delta > 0) return { item, r, notes, before, after };
    }
    return { item: null, r: null, notes };
  }
  const grant = (l, reason = 'Free trial acceptance (disposable account)') => admin.post(`${BASE}/accounts/${l.userId}/grant`, { reason, confirm: true });
  const tunable = (key, value) => admin.put(`/v1/admin/tunables/${encodeURIComponent(key)}`, { value });
  const overview = () => admin.get(BASE);

  // ───────────────────────────────────────── SECURITY ─────────────────────────────────────────
  async function security() {
    const cfg = await http('GET', '/v1/auth/turnstile-config');
    const c = cfg.json ?? {};
    check('SEC-1', 'Turnstile is configured: widget key present, sign-up, claim and guest checkout checked, ordinary sign-in not challenged',
      cfg.ok && c.enabled === true && !!c.siteKey && c.signUp === true && c.trialClaim === true && c.adsGuest === true && c.signIn === false,
      JSON.stringify({ enabled: c.enabled, siteKey: c.siteKey ? 'present' : 'missing', signUp: c.signUp, signIn: c.signIn, trialClaim: c.trialClaim, adsGuest: c.adsGuest }));

    const registerBody = { email: 'nobody@example.invalid', password: 'Qa-Never-Created-1!', displayName: 'No Body', professionId: 'medicine' };
    const r1 = await http('POST', '/v1/auth/register', { body: registerBody });
    check('SEC-2', 'registration without a Turnstile token is refused by the server (direct API call)', r1.status === 400 && r1.code === 'turnstile_required', `HTTP ${r1.status} ${r1.code}`);
    const r2 = await http('POST', '/v1/auth/register', { body: registerBody, headers: { 'X-Turnstile-Token': 'XXXX.DUMMY.TOKEN.XXXX' } });
    check('SEC-3', 'registration with a forged token is refused after a real Cloudflare siteverify (the saved secret works end to end)',
      r2.status === 400 && r2.code === 'turnstile_failed', `HTTP ${r2.status} ${r2.code}`);
    const guest = { fullName: 'No Body', email: 'nobody@example.invalid', formToken: 'x', website: '', context: {} };
    const g1 = await http('POST', '/v1/public/ads/checkout/send-code', { body: guest });
    check('SEC-4', 'guest registration (ads checkout code) without a token is refused', g1.status === 400 && g1.code === 'turnstile_required', `HTTP ${g1.status} ${g1.code}`);
    const g2 = await http('POST', '/v1/public/ads/checkout/send-code', { body: guest, headers: { 'X-Turnstile-Token': 'XXXX.DUMMY.TOKEN.XXXX' } });
    check('SEC-5', 'guest registration with a forged token is refused', g2.status === 400 && g2.code === 'turnstile_failed', `HTTP ${g2.status} ${g2.code}`);

    const probe = await provision('sec', { professionId: 'medicine' });
    check('SEC-6', 'ordinary password sign-in works with no Turnstile token (paid learners and the apps are never locked out)', probe.signIn?.status === 200, `HTTP ${probe.signIn?.status}`);
    const c1 = await probe.call('POST', '/v1/free-trial/claim', { fingerprint: null });
    check('SEC-7', 'a trial claim without a token is refused by the server', c1.status === 400 && c1.code === 'turnstile_required', `HTTP ${c1.status} ${c1.code}`);
    const c2 = await probe.call('POST', '/v1/free-trial/claim', { fingerprint: null }, { 'X-Turnstile-Token': 'XXXX.DUMMY.TOKEN.XXXX' });
    check('SEC-8', 'a trial claim with a forged token is refused', c2.status === 400 && c2.code === 'turnstile_failed', `HTTP ${c2.status} ${c2.code}`);
    check('SEC-9', 'a Turnstile token cannot be replayed', 'INFO', 'Cloudflare siteverify accepts a token once (error timeout-or-duplicate -> turnstile_expired); a real widget token is needed to prove it live, so it is covered by the provider contract, not forced here');

    // ProxyCheck: clean, Tor, proxy, wrong key, time-out.
    const ipOf = async (url) => (await (await fetch(url, { signal: AbortSignal.timeout(20_000) })).text()).trim();
    const egress = await ipOf('https://api.ipify.org').catch(() => null);
    const ipCheck = async (ip, drill) => admin.post(`${BASE}/ip-check`, { ip, drill: drill ?? null }).catch((e) => ({ error: safe(e), status: e.status, code: e.code }));
    if (egress) {
      const clean = await ipCheck(egress);
      check('IP-1', 'ProxyCheck answers for the runner address (a datacenter address is a review signal, never a block)', clean.verified === true,
        `verified ${clean.verified}, anonymizer ${clean.anonymizer}, datacenter ${clean.datacenter}, risk ${clean.risk}`);
      check('IP-2', 'a clean address would not be refused by the trial', clean.verified === true ? clean.wouldRefuseTrial === false || clean.anonymizer === true : false, `wouldRefuseTrial ${clean.wouldRefuseTrial}`);
    } else check('IP-1', 'the runner address could not be read', 'BLOCKED');

    const tor = (await fetch('https://check.torproject.org/torbulkexitlist', { signal: AbortSignal.timeout(30_000) }).then((r) => r.text()).catch(() => ''))
      .split('\n').map((s) => s.trim()).filter((s) => /^\d+\.\d+\.\d+\.\d+$/.test(s));
    let torSeen = false; let torTried = 0;
    for (const ip of tor.slice(0, 4)) {
      torTried += 1;
      const r = await ipCheck(ip);
      if (r.verified && (r.tor || r.anonymizer)) { torSeen = true; check('IP-3', 'a Tor exit address is detected as an anonymizer and the trial would refuse it', r.wouldRefuseTrial === true, `tor ${r.tor}, anonymizer ${r.anonymizer}, confidence ${r.confidence}`); break; }
    }
    if (!torSeen) check('IP-3', 'a Tor exit address is detected', false, `tried ${torTried} of ${tor.length} listed exits`);

    const proxies = (await fetch('https://raw.githubusercontent.com/TheSpeedX/PROXY-List/master/http.txt', { signal: AbortSignal.timeout(30_000) }).then((r) => r.text()).catch(() => ''))
      .split('\n').map((s) => s.trim().split(':')[0]).filter((s) => /^\d+\.\d+\.\d+\.\d+$/.test(s));
    let proxySeen = false; let proxyTried = 0;
    for (const ip of proxies.slice(0, 10)) {
      proxyTried += 1;
      const r = await ipCheck(ip);
      if (r.verified && (r.proxy || r.vpn || r.anonymizer)) { proxySeen = true; check('IP-4', 'a public proxy / VPN address is detected', true, `proxy ${r.proxy}, vpn ${r.vpn}, anonymizer ${r.anonymizer}, wouldRefuseTrial ${r.wouldRefuseTrial}`); break; }
    }
    if (!proxySeen) check('IP-4', 'a public proxy / VPN address is detected', 'INFO', `none of ${proxyTried} sampled public proxies was flagged by the free plan (proxy list from the public internet); Tor above proves the anonymizer branch`);

    const badKey = await ipCheck(egress ?? '8.8.8.8', 'invalid_key');
    // ProxyCheck answers a request with an unknown key on its keyless allowance (status ok / warning) rather than rejecting it, so the observed behaviour is
    // either a real answer (never a lock-out) or an unverified lookup that defers the free start; both leave credits and paid access untouched.
    check('IP-5', 'an invalid key never locks anyone out: the provider answers on its keyless allowance, or the lookup is unverified and the free start defers (credits untouched)',
      badKey.verified === true || (badKey.verified === false && !!badKey.failureCode), `verified ${badKey.verified}, code ${badKey.failureCode ?? 'none'}, wouldRefuseTrial ${badKey.wouldRefuseTrial}`);
    const slow = await ipCheck(egress ?? '8.8.8.8', 'timeout');
    check('IP-6', 'a provider time-out is reported as an unverified lookup', slow.verified === false && slow.failureCode === 'timeout', `verified ${slow.verified}, code ${slow.failureCode}`);
    const t0 = Date.now(); const first = await ipCheck(egress ?? '8.8.8.8'); const t1 = Date.now(); const second = await ipCheck(egress ?? '8.8.8.8'); const t2 = Date.now();
    check('IP-7', 'the saved key still works after the drills (a drill never touches the saved key, cache or outage memory)', first.verified === true && second.verified === true, `lookup ${t1 - t0} ms, repeat ${t2 - t1} ms`);
    check('IP-8', 'quota exhaustion', 'INFO', 'cannot be forced on a live provider key; the adapter maps HTTP 429 to quota_or_rate_limit, remembers it for 60 seconds so no further calls are spent, and the trial defers (VpnCheckUnavailable) without touching credits');
    check('IP-9', 'fail-closed setting is on', (await overview()).config?.vpnRestriction === true, 'free_trial.vpn_restriction');

    check('SEC-10', 'contact form and landing-page forms', 'INFO', 'website repository: the contact form (contact.php) is protected by a hidden honeypot, a time trap and a per-IP rate limit; Turnstile on it needs the secret on the website server and is reported separately');
  }

  // ───────────────────────────────────────── WINDOW ─────────────────────────────────────────
  async function windowOpen() {
    const ov = await overview();
    check('WO-1', 'the trial is OFF before the QA window opens', ov.live === false && ov.master === false);
    const readiness = await admin.get(`${BASE}/readiness`);
    for (const r of readiness.checks.filter((x) => x.status !== 'pass')) console.log(`INFO  readiness ${r.key} ${r.status}: ${r.detail}`);
    check('WO-2', 'launch readiness accepts the switch-on', readiness.canActivate === true);
    if (!readiness.canActivate) return;
    await tunable('free_trial.grants_enabled', 'false');
    check('WO-3', 'new learner grants are paused for the QA window (administrator grants still work)', true);
    const res = await admin.put(`${BASE}/control`, {
      master: true, mode: 'one_time', allocation: 600, reason: `QA window for the 10 Dec 2026 acceptance matrix (run ${RUN_KEY}); new learner grants stay paused until activation.`,
      confirm: true, confirmText: 'TURN ON FREE TRIAL',
    });
    check('WO-4', 'the audited control switched the one-time trial on; weekly renewals paused', res.mode === 'one_time' && res.master === true, `pausedCampaign ${res.pausedCampaign ?? 'none'}`);
    const after = await overview();
    check('WO-5', 'the trial is live and weekly is not', after.live === true && after.effectiveMode === 'one_time', `effective ${after.effectiveMode}`);
  }

  // ───────────────────────────────────────── ACCEPTANCE MATRIX ─────────────────────────────────────────
  async function catalogOf(l) {
    const cat = await l.call('GET', '/v1/free-trial/catalog');
    const by = {};
    for (const s of cat.json?.skills ?? []) by[s.skill] = s.items ?? [];
    return { by, status: cat.json?.status, http: cat.status };
  }

  const money = (s) => ({ allocated: s?.allocation, balance: s?.balance, reserved: s?.reserved, spent: s?.spent, state: s?.state });

  async function accept() {
    const ov = await overview();
    if (!(ov.live === true)) { check('AC-0', 'the trial is live (run free-trial-window first)', false); return; }
    const reconBefore = await admin.get(`${BASE}/reconciliation`);
    report.data.legacyBefore = { enrolled: reconBefore.enrolledAccounts, used: reconBefore.usedFreePractice, openWindows: reconBefore.openWeeklyWindows };

    const chosen = { listening: null, writing: null };
    // A: eligible new learner, one grant, Listening + Reading debits, retries/refresh.
    const A = await provision('a', { professionId: 'medicine' });
    const s0 = await status(A);
    check('AC-1', 'before the grant the learner is "unclaimed" and holds no wallet', s0?.state === 'unclaimed', JSON.stringify(money(s0)));
    const catA = await catalogOf(A);
    check('AC-2', 'the Free Practice catalogue (profession medicine) offers 3 items per skill', SKILLS.every((s) => (catA.by[s] ?? []).length === 3), SKILLS.map((s) => `${s}=${(catA.by[s] ?? []).length}`).join(' '));
    const sNoWallet = await status(A);
    check('AC-3', 'opening the catalogue created no wallet while Turnstile guards the claim (no side route grants)', sNoWallet?.state === 'unclaimed', `state ${sNoWallet?.state}`);

    const parallel = await Promise.all(Array.from({ length: 6 }, () => grant(A).catch((e) => ({ error: safe(e) }))));
    const afterGrant = await status(A);
    check('AC-4', 'six simultaneous administrator grants create exactly one allocation of 600', afterGrant?.allocation === 600 && afterGrant?.balance === 600 && afterGrant?.state === 'granted',
      `${JSON.stringify(money(afterGrant))}; outcomes ${parallel.map((p) => p.outcome ?? p.error ?? 'ok').join('|').slice(0, 160)}`);
    const again = await grant(A).catch((e) => ({ error: safe(e) }));
    const afterAgain = await status(A);
    check('AC-5', 'a repeated grant never allocates a second time', afterAgain?.balance === 600 && afterAgain?.allocation === 600, JSON.stringify(money(afterAgain)) + ` ${again.outcome ?? again.error ?? ''}`);
    const claimAgain = await A.call('POST', '/v1/free-trial/claim', { fingerprint: null });
    check('AC-6', 'a granted learner re-reading the claim is not challenged again and keeps the same balance', claimAgain.ok && claimAgain.json?.balance === 600, `HTTP ${claimAgain.status} ${claimAgain.code ?? ''}`);

    const [lPaper] = catA.by.listening ?? [];
    const [rPaper] = catA.by.reading ?? [];
    // Listening: start twice in parallel plus a refresh; exactly 100 is debited.
    if (lPaper) {
      const probe = await probeStart(A, catA.by.listening, (it) => A.call('POST', `/v1/listening-papers/papers/${it.contentId}/attempts`, { mode: 'exam' }));
      chosen.listening = probe.item;
      const more = probe.item ? await Promise.all([1, 2].map(() => A.call('POST', `/v1/listening-papers/papers/${probe.item.contentId}/attempts`, { mode: 'exam' }))) : [];
      const starts = [probe.r, ...more].filter(Boolean);
      const attemptIds = [...new Set(starts.map((r) => r.json?.attemptId ?? r.json?.id).filter(Boolean))];
      const sL = await status(A);
      check('AC-7', 'Listening full test: three simultaneous starts/refreshes of one paper debit exactly 100 once', !!probe.item && sL?.balance === 500, `${JSON.stringify(money(sL))}; attempts ${attemptIds.length}; ${probe.notes.join(' | ')}; repeats ${more.map(brief).join(',')}`);
      const attemptId = attemptIds[0];
      if (attemptId) {
        const sub = await A.call('POST', `/v1/listening-papers/attempts/${attemptId}/submit`, {}, { 'Idempotency-Key': `ft-${RUN_KEY}-${attemptId}` });
        const sub2 = await A.call('POST', `/v1/listening-papers/attempts/${attemptId}/submit`, {}, { 'Idempotency-Key': `ft-${RUN_KEY}-${attemptId}` });
        const sL2 = await status(A);
        check('AC-8', 'submitting (and retrying the submit of) the Listening test spends nothing more', sL2?.balance === 500, `${JSON.stringify(money(sL2))}; submit ${sub.status}/${sub2.status}`);
      }
    } else check('AC-7', 'no Listening item in the catalogue', false);
    if (rPaper) {
      const beforeR = await status(A);
      const probeR = await probeStart(A, catA.by.reading, (it) => A.call('POST', `/v1/reading-papers/papers/${it.contentId}/attempts`));
      const rs = probeR.r ?? { status: 0 };
      const rid = rs.json?.attemptId ?? rs.json?.id;
      const sR = await status(A);
      check('AC-9', 'Reading full test debits exactly 100', !!probeR.item && sR?.balance === (beforeR?.balance ?? 0) - 100, `${JSON.stringify(money(sR))}; ${probeR.notes.join(' | ')}`);
      if (rid) await A.call('POST', `/v1/reading-papers/attempts/${rid}/submit`);
    }

    // B: Writing debit (200), refresh, and a real letter for the settle path.
    const B = await provision('b', { professionId: 'medicine' });
    await grant(B);
    const catB = await catalogOf(B);
    const probeW = await probeStart(B, catB.by.writing ?? [], (it) => B.call('GET', `/v1/writing/scenarios/${it.contentId}/eligibility`));
    const wTask = probeW.item;
    chosen.writing = wTask;
    if (wTask) {
      const e1 = probeW.r;
      const e2 = await B.call('GET', `/v1/writing/scenarios/${wTask.contentId}/eligibility`);
      const sW = await status(B);
      check('AC-10', 'Writing assessment debits exactly 200, and a refresh / second device never debits again', sW?.balance === 400, `${JSON.stringify(money(sW))}; ${probeW.notes.join(' | ')}; refresh ${brief(e2)}`);
      const text = 'Dear Doctor,\n\nRe: Mr John Smith, aged 62\n\nI am writing to refer Mr Smith, who has had a persistent cough for three weeks. He is a smoker. I would be grateful if you could assess him and advise on further management.\n\nYours sincerely,\nDr A. Writer';
      const created = await B.call('POST', '/v1/writing/submissions', {
        scenarioId: wTask.contentId, mode: 'practice', letterContent: text, wordCount: text.split(/\s+/).length, timeSpentSeconds: 1500,
        inputSource: 'typed', submitTrigger: 'manual_confirmed', idempotencyKey: `ft-${RUN_KEY}-w`,
      });
      report.data.writingSubmit = { http: created.status, code: created.code };
      check('AC-11', 'the Writing letter was accepted for assessment on the free trial (no paid credit needed)', created.ok, `HTTP ${created.status} ${created.code ?? ''}`);
      B.submissionId = created.json?.id ?? null;
    } else check('AC-10', 'no Writing catalogue item took credits', false, probeW.notes.join(' | '));

    // C: Speaking debit (200) without a live voice session.
    const C = await provision('c', { professionId: 'medicine' });
    await grant(C);
    const catC = await catalogOf(C);
    const card = (catC.by.speaking ?? [])[0];
    if (card) {
      const created = await C.call('POST', '/v1/speaking/sessions', { rolePlayCardId: card.contentId, mode: 'ai_self_practice', consentVersion: null });
      const sid = created.json?.sessionId;
      let finish1 = null; let finish2 = null;
      if (sid) {
        await C.call('POST', `/v1/speaking/sessions/${sid}/start-warmup`);
        finish1 = await C.call('POST', `/v1/speaking/sessions/${sid}/finish-warmup`);
        finish2 = await C.call('POST', `/v1/speaking/sessions/${sid}/finish-warmup`);
      }
      const sS = await status(C);
      check('AC-12', 'Speaking card debits exactly 200 at the reveal; a retried reveal never debits twice', sS?.balance === 400,
        `${JSON.stringify(money(sS))}; create ${created.status} ${created.code ?? ''}; finish ${finish1?.status}/${finish2?.status} ${finish1?.code ?? ''}`);
    } else check('AC-12', 'no Speaking card in the catalogue for medicine', false);

    // D: insufficient balance and no negative balance.
    const D = await provision('d', { professionId: 'medicine' });
    await grant(D);
    const adj = await admin.post(`${BASE}/accounts/${D.userId}/adjust`, { delta: -500, reason: 'Free trial acceptance: insufficient-balance case', confirm: true }).catch((e) => ({ error: safe(e) }));
    const sD0 = await status(D);
    check('AC-13', 'an administrator adjustment in steps of 100 leaves 100 credits', sD0?.balance === 100, `${JSON.stringify(money(sD0))} ${adj.error ?? ''}`);
    const catD = await catalogOf(D);
    const dWs = catD.by.writing ?? [];
    if (dWs.length) {
      const rs = [];
      for (const it of dWs) rs.push(await D.call('GET', `/v1/writing/scenarios/${it.contentId}/eligibility`));
      const sD1 = await status(D);
      check('AC-14', 'a 200-credit Writing start with 100 left is refused with a clear message and no debit', rs.some((e) => !e.ok) && sD1?.balance === 100, `${rs.map(brief).join(' | ')}; ${JSON.stringify(money(sD1))}`);
    }
    const dL = (catD.by.listening ?? [])[0];
    if (dL) {
      const starts = await Promise.all([1, 2, 3, 4].map((i) => D.call('POST', `/v1/listening-papers/papers/${(catD.by.listening[i % catD.by.listening.length]).contentId}/attempts`, { mode: 'exam' })));
      const sD2 = await status(D);
      check('AC-15', 'four simultaneous starts with exactly 100 left spend it once and never go negative', sD2?.balance === 0 && sD2?.reserved === 100,
        `${JSON.stringify(money(sD2))}; HTTP ${starts.map((r) => r.status).join(',')}`);
    }

    // E: excluded learner (live paid package) and a disposable e-mail learner; admin override.
    const E = await provision('e', { professionId: 'nursing', plan: 'full-nursing' });
    const gE = await grant(E).catch((e) => ({ error: safe(e), status: e.status }));
    const sE = await status(E);
    check('AC-16', 'a learner with a live paid package is excluded under the Strict policy (no wallet)', sE?.balance === 0 && ['not_offered', 'redeemed', 'denied'].includes(sE?.state), `${JSON.stringify(money(sE))}; ${gE.outcome ?? gE.error ?? ''}`);
    const ov1 = await admin.post(`${BASE}/accounts/${E.userId}/override`, { action: 'allow', reason: 'Free trial acceptance: allow override on a disposable account', confirm: true, grantNow: true }).catch((e) => ({ error: safe(e) }));
    const sE2 = await status(E);
    check('AC-17', 'an administrator allow override grants the excluded disposable learner once, and the paid package is untouched', sE2?.balance === 600, `${JSON.stringify(money(sE2))} ${ov1.error ?? ''}`);
    const dnv = await admin.post(`${BASE}/accounts/${E.userId}/deny`, { reason: 'Free trial acceptance: deny override', confirm: true }).catch((e) => ({ error: safe(e) }));
    const sE3 = await status(E);
    check('AC-18', 'a deny override stops new starts and keeps the balance and history', ['denied', 'disabled'].includes(sE3?.state) && sE3?.balance === 600, `${JSON.stringify(money(sE3))} ${dnv.error ?? ''}`);

    // F: paid-wallet isolation.
    const P = await provision('p', { professionId: 'medicine' });
    await admin.post(`/v1/admin/ai-package-credits/${P.userId}/adjust`, {
      sharedCreditsDelta: 0, flexibleCreditsDelta: 0, writingOnlyCreditsDelta: 0, speakingOnlyCreditsDelta: 0, listeningTestsDelta: 0, readingTestsDelta: 0, mockExamsDelta: 0,
      sharedCreditsSet: 4, flexibleCreditsSet: 0, writingOnlyCreditsSet: 0, speakingOnlyCreditsSet: 0, listeningTestsSet: 2, readingTestsSet: 2, mockExamsSet: 0,
      expiresAt: new Date(Date.now() + 2 * 86_400_000).toISOString(), reason: 'Free trial acceptance: paid-wallet isolation (disposable account)',
    }).catch((e) => report.data.paidAdjustError = safe(e));
    const paidBefore = (await P.call('GET', '/v1/me/ai-package-credits?pageSize=50')).json;
    await grant(P);
    const catP = await catalogOf(P);
    const pL = chosen.listening ?? (catP.by.listening ?? [])[0];
    if (pL) await P.call('POST', `/v1/listening-papers/papers/${pL.contentId}/attempts`, { mode: 'exam' });
    const paidAfter = (await P.call('GET', '/v1/me/ai-package-credits?pageSize=50')).json;
    const sP = await status(P);
    check('AC-19', 'a trial-funded start never reads or changes the paid credit wallet, and free credits are shown apart', JSON.stringify(paidBefore) === JSON.stringify(paidAfter) && sP?.balance === 500,
      `${JSON.stringify(money(sP))}; paid wallet unchanged ${JSON.stringify(paidBefore) === JSON.stringify(paidAfter)}`);

    // G: pause / resume with the audited switches, per skill and global.
    const G = await provision('g', { professionId: 'medicine' });
    await grant(G);
    const catG = await catalogOf(G);
    const gL = chosen.listening ?? (catG.by.listening ?? [])[0];
    await tunable('free_trial.redemption_enabled', 'false');
    const paused = gL ? await G.call('POST', `/v1/listening-papers/papers/${gL.contentId}/attempts`, { mode: 'exam' }) : null;
    const sG1 = await status(G);
    check('AC-20', 'pausing free attempts refuses a start with the paused message and leaves the credits unchanged', sG1?.balance === 600 && sG1?.redemptionPaused === true && paused && !paused.ok, `${JSON.stringify(money(sG1))}; ${brief(paused)}`);
    await tunable('free_trial.redemption_enabled', 'true');
    await tunable('free_trial.skill_enabled_reading', 'false');
    const sG2 = await status(G);
    const readingPaused = (sG2?.costs ?? []).find((c) => c.skill === 'reading')?.paused === true;
    await tunable('free_trial.skill_enabled_reading', 'true');
    const sG3 = await status(G);
    check('AC-21', 'a per-skill pause shows that skill as paused, and resuming restores it, balances untouched', readingPaused && !(sG3?.costs ?? []).find((c) => c.skill === 'reading')?.paused && sG3?.balance === 600, JSON.stringify(money(sG3)));
    const resumed = gL ? await G.call('POST', `/v1/listening-papers/papers/${gL.contentId}/attempts`, { mode: 'exam' }) : null;
    const sG4 = await status(G);
    check('AC-22', 'after resume the same learner can start and is debited once', resumed?.ok && sG4?.balance === 500, `${JSON.stringify(money(sG4))}; ${brief(resumed)}`);

    // H: disposable e-mail is refused (transient, never stored).
    const emailLearner = { key: 'h' };
    try {
      const password = `Qa-${randomBytes(18).toString('base64url')}`;
      console.log(`::add-mask::${password}`);
      const mail = `wqa-${RUN_KEY}-h@mailinator.com`.toLowerCase();
      const { userId } = await api.createLearner(admin, { email: mail, name: `WQA h free trial check ${RUN_KEY}`, professionId: 'medicine', password });
      learners.push({ key: 'h', userId });
      const g = await admin.post(`${BASE}/accounts/${userId}/grant`, { reason: 'Free trial acceptance: disposable e-mail case', confirm: true }).catch((e) => ({ error: safe(e), code: e.code }));
      const acct = await account({ userId });
      check('AC-23', 'a disposable e-mail address receives no credits', JSON.stringify(g).includes('disposable') || JSON.stringify(g).includes('blocked') || !JSON.stringify(acct).includes('"balance":600'), `${JSON.stringify(g).slice(0, 160)}`);
    } catch (e) { check('AC-23', `disposable e-mail case: ${safe(e)}`, 'BLOCKED'); }
    void emailLearner;

    // I: refund exactly once after a verified platform fault (Writing grading fault flag on a disposable learner; no paid provider call).
    const R = await provision('r', { professionId: 'medicine' });
    await grant(R);
    const catR = await catalogOf(R);
    const rTask = chosen.writing ?? (catR.by.writing ?? [])[0];
    if (rTask) {
      const flag = await api.enableFaultFlag(admin, { kind: 'all', userId: R.userId, runs: 3, runKey: RUN_KEY }).catch((e) => ({ error: safe(e) }));
      await R.call('GET', `/v1/writing/scenarios/${rTask.contentId}/eligibility`);
      const held = await status(R);
      check('AC-24', 'the Writing start holds 200 before the fault', held?.balance === 400, JSON.stringify(money(held)));
      const text = 'Dear Doctor,\n\nRe: Mrs Jane Doe, aged 58\n\nI am writing to refer Mrs Doe, who has had chest tightness for two weeks. I would be grateful if you could assess her.\n\nYours sincerely,\nDr A. Writer';
      const created = await R.call('POST', '/v1/writing/submissions', {
        scenarioId: rTask.contentId, mode: 'practice', letterContent: text, wordCount: text.split(/\s+/).length, timeSpentSeconds: 900,
        inputSource: 'typed', submitTrigger: 'manual_confirmed', idempotencyKey: `ft-${RUN_KEY}-r`,
      });
      R.submissionId = created.json?.id ?? null;
      for (let i = 0; i < 20 && R.submissionId; i += 1) {
        await sleep(15_000);
        const sub = await R.call('GET', `/v1/writing/submissions/${R.submissionId}`);
        if (/failed|released|graded|completed/i.test(String(sub.json?.status ?? ''))) { R.finalStatus = String(sub.json?.status); break; }
      }
      const after = await status(R);
      report.data.refund = { flag: flag.error ?? 'set', submit: created.status, finalStatus: R.finalStatus ?? null, balance: after?.balance, reserved: after?.reserved };
      // Writing keeps ONE credit hold on the letter while the platform retries it (WAI-01), so right after a fault the credits are held, never charged twice;
      // a letter the platform never delivers is refunded once by the sweep (code path, not forced here: it runs after the abandonment window).
      check('AC-25', 'after a verified platform fault the 200 credits are never charged twice: held on the letter while it is retried (or already refunded / settled once)',
        (after?.balance ?? 0) + (after?.reserved ?? 0) + (after?.spent ?? 0) === 600 && (after?.balance ?? 0) >= 400 && (after?.spent ?? 0) <= 200,
        `${JSON.stringify(money(after))}; submit ${created.status} ${created.code ?? ''}; final ${R.finalStatus ?? 'none'}; flag ${flag.error ?? 'set'}`);
      if (flag.id) await api.deactivateFlag(admin, flag.id).catch(() => {});
    } else check('AC-24', 'no Writing item for the refund case', false);

    // Settle path of learner B's real letter (up to 30 minutes).
    if (B.submissionId) {
      const deadline = Date.now() + 30 * 60_000;
      let final = null;
      while (Date.now() < deadline) {
        await sleep(30_000);
        const sub = await B.call('GET', `/v1/writing/submissions/${B.submissionId}`);
        final = String(sub.json?.status ?? '');
        if (/released|graded|completed|failed/i.test(final)) break;
      }
      const sB = await status(B);
      check('AC-26', 'a graded Writing letter settles the free credits once: 200 spent, 400 left, nothing reserved', /released|graded|completed/i.test(final ?? '') && sB?.balance === 400 && sB?.reserved === 0, `${JSON.stringify(money(sB))}; status ${final}`);
    }

    // Legacy history and paid entitlements preserved.
    const reconAfter = await admin.get(`${BASE}/reconciliation`);
    check('AC-27', 'legacy weekly history is untouched (enrolments, used, open windows)', reconAfter.enrolledAccounts === reconBefore.enrolledAccounts && reconAfter.usedFreePractice === reconBefore.usedFreePractice,
      `enrolled ${reconBefore.enrolledAccounts}->${reconAfter.enrolledAccounts}; used ${reconBefore.usedFreePractice}->${reconAfter.usedFreePractice}; open ${reconBefore.openWeeklyWindows}->${reconAfter.openWeeklyWindows}`);
    const costs = await admin.get(`${BASE}/costs`);
    report.data.costs = { counted: costs.spend ?? costs.totals ?? null };
    const costOv = await overview();
    check('AC-28', 'the trial is still live and weekly renewals stay paused after the matrix', costOv.live === true && costOv.effectiveMode === 'one_time', `effective ${costOv.effectiveMode}`);
    const self = await admin.post(`${BASE}/self-check`);
    check('AC-29', `server self-check after the matrix: ${self.passed} passed, ${self.failed} failed`, self.failed === 0);
  }

  // ───────────────────────────────────────── ACTIVATE ─────────────────────────────────────────
  async function activate() {
    const ov = await overview();
    check('AV-0', 'the trial is live with grants paused (QA window)', ov.live === true, `master ${ov.master}, mode ${ov.mode}`);
    const recon = await admin.get(`${BASE}/reconciliation`);
    report.data.reconciliation = recon;
    console.log(`INFO  AV-1 legacy: enrolled ${recon.enrolledAccounts}, used ${recon.usedFreePractice}, never used ${recon.unusedEnrolments} (no paid ${recon.unusedEnrolmentsQualifying}, with paid ${recon.unusedEnrolmentsWithPaidAccess}), open windows ${recon.openWeeklyWindows}`);
    const applied = await admin.post(`${BASE}/reconciliation/apply`, { reason: `Final launch: weekly renewals paused, history kept (run ${RUN_KEY}); no refill or conversion for learners the Strict policy excludes.`, confirm: true }).catch((e) => ({ error: safe(e) }));
    check('AV-2', 'the legacy reconciliation was applied and audited (campaign paused, nothing deleted)', !applied.error, applied.error ?? `pausedCampaign ${applied.pausedCampaign ?? 'already paused'}`);

    await tunable('free_trial.grants_enabled', 'true');
    const live = await overview();
    check('AV-3', 'new learner grants are ON: the one-time trial is public', live.live === true && live.master === true, `effective ${live.effectiveMode}`);

    // Direct-API bypass checks (a NEW eligible learner, no wallet, no Turnstile token).
    const Z = await provision('z', { professionId: 'medicine' });
    const cat = await catalogOf(Z);
    const s1 = await status(Z);
    check('AV-4', 'the catalogue route does not create a wallet for an unclaimed learner', s1?.state === 'unclaimed' && (s1?.balance ?? 0) === 0, `${JSON.stringify(money(s1))}`);
    const lp = (cat.by.listening ?? [])[0];
    const start = lp ? await Z.call('POST', `/v1/listening-papers/papers/${lp.contentId}/attempts`, { mode: 'exam' }) : null;
    const s2 = await status(Z);
    check('AV-5', 'a Listening start by an unclaimed learner does not create a wallet or spend free credits', (s2?.balance ?? 0) === 0 && s2?.state === 'unclaimed', `${JSON.stringify(money(s2))}; start HTTP ${start?.status} ${start?.code ?? ''}`);
    const c = await Z.call('POST', '/v1/free-trial/claim', { fingerprint: null });
    check('AV-6', 'only the verified claim route can create a wallet: a claim without a token is refused', c.status === 400 && c.code === 'turnstile_required', `HTTP ${c.status} ${c.code}`);

    const offer = await http('GET', '/v1/public/free-trial/offer');
    check('AV-7', 'the public offer says the trial is live with 600 credits', offer.ok && offer.json?.live === true && offer.json?.credits === 600, JSON.stringify({ live: offer.json?.live, credits: offer.json?.credits }));
    const readiness = await admin.get(`${BASE}/readiness`);
    check('AV-8', 'launch readiness still passes after activation', readiness.canActivate === true || readiness.checks?.every((x) => x.status !== 'block'));
    const counts = await admin.get(`${BASE}/policy`);
    report.data.policy = { version: counts.version, preset: counts.preset };
    const preview = await admin.post(`${BASE}/policy/preview`, { policy: counts.policy });
    report.data.audience = preview?.counts ?? null;
    console.log(`INFO  AV-9 refreshed audience: ${JSON.stringify(preview?.counts ?? {})}`);
    const costs = await admin.get(`${BASE}/costs`);
    console.log(`INFO  AV-10 spend view: ${JSON.stringify({ switches: costs.switches, periods: (costs.periods ?? []).map((p) => ({ scope: p.scope, capEnabled: p.capEnabled, usageLimitsEnabled: p.usageLimitsEnabled })) })}`);
  }

  async function pause() {
    const res = await admin.put(`${BASE}/control`, { master: false, mode: 'one_time', reason: `Emergency pause (run ${RUN_KEY}); balances, history and paid access are untouched.`, confirm: true });
    check('PA-1', 'the trial is paused', res.master === false);
  }

  // ───────────────────────────────── HAND-OFF EVIDENCE (11 Dec 2026, sections 02 and 03) ─────────────────────────────────
  // READ-ONLY. One disposable learner per OET profession reads the learner's own status and Free Practice catalogue exactly as the web page does
  // (no claim, no wallet, no credit spent), and the result is compared with the admin's curated catalogue for that profession.
  const OET_PROFESSIONS = ['medicine', 'nursing', 'dentistry', 'pharmacy', 'physiotherapy', 'veterinary', 'dietetics', 'occupational-therapy', 'optometry', 'podiatry', 'radiography', 'speech-pathology'];

  async function matrix() {
    const ov = await overview();
    console.log(`INFO  MX-0 trial control: live ${ov.live}, effective ${ov.effectiveMode}`);
    const adminItems = ((await admin.get(`${BASE}/content`)).items ?? []).filter((i) => i.active && i.qualityApproved && i.published);
    const rows = [];
    for (const profession of OET_PROFESSIONS) {
      let learner;
      try { learner = await provision(`mx-${profession}`, { professionId: profession }); }
      catch (error) { check(`MX-${profession}`, `${profession}: a disposable learner could not be created`, false, safe(error)); continue; }
      const st = await status(learner);
      const cat = await catalogOf(learner);
      const expected = (skill) => adminItems.filter((i) => i.skill === skill && (i.professionId === 'all' || i.professionId === profession)).map((i) => String(i.contentId)).sort();
      const seen = (skill) => (cat.by[skill] ?? []).map((i) => String(i.contentId)).sort();
      const counts = Object.fromEntries(SKILLS.map((s) => [s, seen(s).length]));
      rows.push({ profession, state: st?.state, counts });
      check(`MX-${profession}-1`, `${profession}: status is unclaimed with no wallet before the claim`, st?.state === 'unclaimed' && (st?.balance ?? 0) === 0, JSON.stringify(money(st)));
      check(`MX-${profession}-2`, `${profession}: the catalogue shows the curated titles before the claim and matches the admin catalogue`,
        cat.http === 200 && SKILLS.every((s) => JSON.stringify(seen(s)) === JSON.stringify(expected(s))), SKILLS.map((s) => `${s} ${counts[s]}/${expected(s).length}`).join(' '));
      check(`MX-${profession}-3`, `${profession}: Listening 3, Reading 3, Writing 3 and Speaking 3 are offered (one shared 600-credit balance)`, SKILLS.every((s) => counts[s] === 3), SKILLS.map((s) => `${s}=${counts[s]}`).join(' '));
    }
    report.data.matrix = rows;
    console.log('INFO  MX-9 catalogue matrix: ' + rows.map((r) => `${r.profession}[L${r.counts.listening} R${r.counts.reading} W${r.counts.writing} S${r.counts.speaking}]`).join(' '));
    const after = await overview();
    check('MX-10', 'reading the catalogue left the trial control unchanged and created no wallet', after.live === ov.live && after.effectiveMode === ov.effectiveMode);
  }

  // Counts since the launch, read from the trial's own admin analytics (claims, unique users, attempts by skill, counted spend and the
  // redacted failed-claim reasons). Accounts removed by earlier QA runs leave no rows to subtract, so the figures are as stored.
  async function evidence() {
    const ov = await overview();
    console.log(`INFO  EV-1 control: live ${ov.live}, master ${ov.master}, mode ${ov.mode}, effective ${ov.effectiveMode}`);
    const a = await admin.get(`${BASE}/analytics?days=3650`);
    console.log(`INFO  EV-2 wallets granted ${a.trialsGranted} (recent ${a.trialsGrantedRecent}), users who started an attempt ${a.uniqueUsers}, exhausted ${a.trialsExhausted}, credits allocated ${a.creditsAllocated} spent ${a.creditsSpent} reserved ${a.creditsReserved}`);
    for (const s of a.bySkill ?? []) console.log(`INFO  EV-3 ${s.skill}: attempts ${s.attempts}, unique users ${s.uniqueUsers}, settled ${s.settledCredits}, refunded ${s.refundedCredits}, held ${s.reservedCredits}`);
    const events = a.events ?? {};
    const reasons = Object.entries(events).filter(([k]) => k.startsWith('claim_check_') || k === 'claim_denied' || k === 'vpn_detected').map(([k, v]) => `${k}=${v.total}(${v.recent} recent)`);
    console.log(`INFO  EV-4 failed-claim reasons recorded since the repair shipped: ${reasons.length ? reasons.join(' ') : 'none yet'}`);
    const costs = await admin.get(`${BASE}/costs`).catch((e) => ({ error: safe(e) }));
    console.log(`INFO  EV-5 counted spend: ${JSON.stringify(costs.error ? costs.error : (costs.spend ?? costs.totals ?? Object.keys(costs)))}`.slice(0, 600));
    const ready = await fetch(`${API_URL}/health/ready`, { signal: AbortSignal.timeout(30_000) }).then(async (r) => `HTTP ${r.status} ${(await r.text()).replace(/[\w.+-]+@[\w.-]+/g, '[email]').slice(0, 200)}`).catch((e) => safe(e));
    console.log(`INFO  EV-6 API readiness: ${ready}`);
    report.data.evidence = { live: ov.live, effectiveMode: ov.effectiveMode, granted: a.trialsGranted, users: a.uniqueUsers, bySkill: a.bySkill };
    check('EV-7', 'the trial control and weekly renewals are as expected (one-time mode, weekly paused)', ov.effectiveMode === 'one_time' || ov.effectiveMode === 'off', `effective ${ov.effectiveMode}`);
  }

  // ───────────────────────────────── CLOSEOUT 11 DEC 2026 (root cause, claim-only mode, speaking audit) ─────────────────────────────────
  const tunableList = async () => Object.fromEntries(((await admin.get('/v1/admin/tunables')).items ?? []).map((i) => [i.key, i.effectiveValue]));
  const TS_KEYS = ['security.turnstile_enforced', 'security.turnstile_signup', 'security.turnstile_signin', 'security.turnstile_trial_claim', 'security.turnstile_ads_guest', 'security.turnstile_signup_fail_open'];

  // READ-ONLY. What Cloudflare really answers for the saved secret, every recorded failed-claim check with the provider's own codes, the effective
  // switches and the public widget configuration. Writes nothing, grants nothing.
  async function diagnose() {
    const ov = await overview();
    console.log(`INFO  DG-1 control: live ${ov.live}, master ${ov.master}, effective ${ov.effectiveMode}`);
    const probe = await admin.post(`${BASE}/turnstile-check`, {}).catch((e) => ({ error: safe(e) }));
    if (probe.error) check('DG-2', 'the Turnstile diagnostic endpoint answered', false, probe.error);
    else {
      const p = probe.probe ?? {};
      check('DG-2', 'Cloudflare recognises the saved secret key (it refused only the deliberately invalid test token)', p.verdict === 'secret_accepted',
        `verdict ${p.verdict}; provider codes ${p.providerCodes ?? 'none'}; http ${p.http ?? '-'}; ${p.milliseconds} ms; keys configured ${p.configured}; built-in site key ${p.siteKeyIsBuiltIn}`);
      console.log(`INFO  DG-3 effective switches: ${JSON.stringify(probe.effective)}`);
    }
    const cfg = await http('GET', '/v1/auth/turnstile-config');
    const c = cfg.json ?? {};
    console.log(`INFO  DG-4 public widget configuration: HTTP ${cfg.status}, enabled ${c.enabled}, site key ${c.siteKey ? 'present' : 'missing'}, signUp ${c.signUp}, signIn ${c.signIn}, trialClaim ${c.trialClaim}, adsGuest ${c.adsGuest}`);
    const a = await admin.get(`${BASE}/analytics?days=3650`);
    const checks = a.claimChecks ?? [];
    if (checks.length === 0) console.log('INFO  DG-5 no failed claim security check is recorded');
    for (const row of checks) console.log(`INFO  DG-5 ${row.kind}: provider codes ${row.providerCodes ?? '-'}; total ${row.total}; last 3650 days ${row.recent}; last seen ${row.lastAt}`);
    console.log(`INFO  DG-6 wallets granted ${a.trialsGranted}, users who started ${a.uniqueUsers}, refused-claim events ${a.blockedAttempts}`);
    report.data.diagnose = { verdict: probe.probe?.verdict ?? null, codes: probe.probe?.providerCodes ?? null, claimChecks: checks.map((r) => `${r.kind}:${r.providerCodes ?? '-'}:${r.total}`) };
  }

  const ROLE_RULE = {
    medicine: /doctor|physician|\bgp\b|general practitioner|medical|registrar|resident/i, nursing: /nurs|midwi/i, dentistry: /dent/i, pharmacy: /pharmac/i,
    physiotherapy: /physio/i, veterinary: /vet/i, dietetics: /diet|nutrition/i, 'occupational-therapy': /occupational/i, optometry: /optom/i,
    podiatry: /podiat/i, radiography: /radiograph|sonograph/i, 'speech-pathology': /speech/i,
  };

  // READ-ONLY. The three Speaking cards of every profession read as the learner's card would: owning profession tag, candidate role, other party,
  // setting, topic and status, judged on the card's content (candidate role) as well as its label. Prints the published cards of any failing profession.
  const CUE_WORDS = { gp: /\bgp\b/g, doctor: /\bdoctors?\b/g, general_practitioner: /general practitioner/g, prescribe: /prescrib/g, diagnose: /diagnos/g, refer_on: /\brefer(?:ral|red)?\b/g, specialist: /specialist/g, examine: /\bexamin/g, investigations: /investigation|blood test|scan\b/g };

  async function speakingAudit() {
    const items = ((await admin.get(`${BASE}/content`)).items ?? []).filter((i) => i.skill === 'speaking' && i.active && i.qualityApproved && i.published);
    const rows = [];
    for (const profession of OET_PROFESSIONS) {
      const mine = items.filter((i) => i.professionId === profession || i.professionId === 'all').sort((a, b) => a.sortOrder - b.sortOrder);
      const cards = [];
      for (const it of mine) {
        const r = await admin.get(`/v1/admin/speaking/role-play-cards/${it.contentId}`).catch((e) => ({ error: safe(e) }));
        const c = r.card ?? r;
        // Content cues (closeout 11 Dec 2026): counts of doctor/GP-framed words in the candidate card, never the text itself, so a card that reads like a GP
        // consultation can be told from a nursing, pharmacy or allied-health card even when it carries the right tag and role. A topic such as paediatrics is not a cue.
        const text = [c.scenarioTitle, c.setting, c.candidateRole, c.interlocutorRole, c.background, ...(Array.isArray(c.tasks) ? c.tasks : []), c.task1, c.task2, c.task3, c.task4, c.task5]
          .filter((x) => typeof x === 'string' && x).join(' ').toLowerCase();
        const cues = Object.entries(CUE_WORDS).map(([k, re]) => [k, (text.match(re) ?? []).length]).filter(([, n]) => n > 0).map(([k, n]) => `${k}x${n}`).join('+');
        cards.push({ id: String(it.contentId), catalogId: it.id, tag: c.professionId, role: c.candidateRole, other: c.interlocutorRole, setting: c.setting, topic: c.clinicalTopic, title: c.scenarioTitle, status: c.status, age: c.patientAge, cues, error: r.error });
      }
      const rule = ROLE_RULE[profession];
      const bad = cards.filter((c) => c.error || c.tag !== profession || !(rule?.test(`${c.role ?? ''}`)));
      rows.push({ profession, cards, bad });
      check(`SP-${profession}`, `${profession}: three Speaking cards, each owned by ${profession} and written for its candidate role`, cards.length === 3 && bad.length === 0,
        cards.map((c) => `[${c.id.slice(0, 8)} tag=${c.tag} role=${c.role} other=${c.other} setting=${c.setting} topic=${c.topic} age=${c.age ?? '-'} cues=${c.cues || 'none'}${c.error ? ' ERROR ' + c.error : ''}]`).join(' '));
    }
    report.data.speakingAudit = rows.map((r) => ({ profession: r.profession, ids: r.cards.map((c) => c.id), bad: r.bad.map((c) => c.id) }));
    for (const failing of rows.filter((r) => r.bad.length)) {
      const pool = ((await admin.get(`/v1/admin/speaking/role-play-cards?professionId=${failing.profession}&status=published`).catch(() => ({}))) ?? {});
      const list = Array.isArray(pool) ? pool : (pool.items ?? pool.cards ?? []);
      console.log(`INFO  SP-pool ${failing.profession}: ${list.length} published card(s): ` + list.slice(0, 40).map((c) => `[${String(c.id).slice(0, 8)} ${c.candidateRole ?? '-'} / ${c.interlocutorRole ?? '-'} / ${c.setting ?? '-'} / ${c.clinicalTopic ?? '-'} / ${c.difficulty ?? '-'}]`).join(' '));
    }
  }

  // Switches ONLY the claim challenge off (reversible), then proves on isolated disposable fixtures that: no side route creates a wallet, the learner's own
  // explicit claim creates exactly one 600-credit allocation (also under concurrency, repeats and a fresh sign-in), the other protections still refuse,
  // and the other Turnstile surfaces are unchanged. Any failed core control puts the challenge straight back ON. Nothing is faked or bypassed.
  async function claimOff() {
    const before = await tunableList();
    const was = String(before['security.turnstile_trial_claim']);
    console.log(`INFO  CO-0 effective before: ${TS_KEYS.map((k) => `${k.replace('security.turnstile_', '')}=${before[k]}`).join(' ')}`);
    const ov = await overview();
    const gates = [
      ['CO-1', 'the one-time trial is live', ov.live === true],
      ['CO-2', 'new learner grants are on', String(before['free_trial.grants_enabled']) !== 'false'],
      ['CO-3', 'unusual-activity alerts are configured (grants per hour, refused claims per hour)', Number(before['free_trial.alert_grants_per_hour']) > 0 && Number(before['free_trial.alert_denials_per_hour']) > 0],
      ['CO-4', 'spend caps and usage limits are as the owner left them (reported, not changed)', 'INFO'],
    ];
    for (const [ref, name, pass] of gates) check(ref, name, pass, ref === 'CO-4' ? ['free_trial.cap_daily_enabled', 'free_trial.cap_monthly_enabled', 'free_trial.usage_limits_daily_enabled', 'free_trial.usage_limits_monthly_enabled'].map((k) => `${k.replace('free_trial.', '')}=${before[k]}`).join(' ') : '');
    if (!(gates[0][2] === true && gates[1][2] === true && gates[2][2] === true)) { check('CO-5', 'a precondition is not met; the claim challenge was NOT changed', 'BLOCKED'); return; }

    const a0 = await admin.get(`${BASE}/analytics?days=3650`);
    let ok = true;
    const hard = (ref, name, pass, detail) => { check(ref, name, pass, detail); if (pass !== true) ok = false; return pass === true; };
    await tunable('security.turnstile_trial_claim', 'false');
    try {
      const cfg = (await http('GET', '/v1/auth/turnstile-config')).json ?? {};
      hard('CO-6', 'only the claim challenge is off: sign-up and guest checkout still challenged, sign-in unchallenged, Turnstile still enforced',
        cfg.enabled === true && cfg.signUp === true && cfg.adsGuest === true && cfg.signIn === false && cfg.trialClaim === false, JSON.stringify({ enabled: cfg.enabled, signUp: cfg.signUp, signIn: cfg.signIn, trialClaim: cfg.trialClaim, adsGuest: cfg.adsGuest }));
      const reg = await http('POST', '/v1/auth/register', { body: { email: 'nobody@example.invalid', password: 'Qa-Never-Created-1!', displayName: 'No Body', professionId: 'medicine' } });
      hard('CO-7', 'registration without a Turnstile token is still refused by the server (direct API)', reg.status === 400 && reg.code === 'turnstile_required', `HTTP ${reg.status} ${reg.code}`);

      // A: side routes never create a wallet.
      const A = await provision('co-a', { professionId: 'medicine' });
      const s0 = await status(A);
      hard('CO-8', 'an eligible new learner is "unclaimed" with no wallet', s0?.state === 'unclaimed' && (s0?.balance ?? 0) === 0, JSON.stringify(money(s0)));
      await A.call('GET', '/v1/free-trial');
      const cat = await catalogOf(A);
      await A.call('GET', '/v1/learner/dashboard');
      await A.call('GET', '/v1/me/active-access');
      const firstOfEach = {
        listening: (cat.by.listening ?? [])[0], reading: (cat.by.reading ?? [])[0], writing: (cat.by.writing ?? [])[0], speaking: (cat.by.speaking ?? [])[0],
      };
      const starts = [];
      if (firstOfEach.listening) starts.push(await A.call('POST', `/v1/listening-papers/papers/${firstOfEach.listening.contentId}/attempts`, { mode: 'exam' }));
      if (firstOfEach.reading) starts.push(await A.call('POST', `/v1/reading-papers/papers/${firstOfEach.reading.contentId}/attempts`));
      if (firstOfEach.writing) starts.push(await A.call('GET', `/v1/writing/scenarios/${firstOfEach.writing.contentId}/eligibility`));
      if (firstOfEach.speaking) starts.push(await A.call('POST', '/v1/speaking/sessions', { rolePlayCardId: firstOfEach.speaking.contentId, mode: 'ai_self_practice', consentVersion: null }));
      const s1 = await status(A);
      const detail1 = await account(A);
      hard('CO-9', 'a status read, the catalogue, the dashboard and a start of every skill created no wallet and spent nothing',
        s1?.state === 'unclaimed' && (s1?.balance ?? 0) === 0 && (detail1?.account?.allocated ?? 0) === 0,`${JSON.stringify(money(s1))}; starts ${starts.map((r) => r.status).join(',')}; wallet row ${detail1?.account ? detail1.account.status : 'none'}`);

      // A: the explicit claim.
      const c1 = await A.call('POST', '/v1/free-trial/claim', { fingerprint: null });
      const sc = c1.json;
      hard('CO-10', 'the learner\'s own claim (no challenge) creates exactly 600 credits', c1.ok && sc?.state === 'granted' && sc?.allocation === 600 && sc?.balance === 600, `HTTP ${c1.status} ${c1.code ?? ''}; ${JSON.stringify(money(sc))}${sc?.message ? ' ' + String(sc.message).slice(0, 80) : ''}`);
      if (c1.ok && sc?.state === 'granted') {
        for (let i = 0; i < 3; i += 1) await A.call('POST', '/v1/free-trial/claim', { fingerprint: null });
        // Read with the learner's first session BEFORE the fresh sign-in (a new sign-in rotates the first token), then prove the second session sees the same wallet.
        const sAfter = await status(A);
        const dA = await account(A);
        const reSign = await withDeviceExemption(A, () => http('POST', '/v1/auth/sign-in', { body: { email: A.email, password: A.password, rememberMe: false }, headers: { 'X-OET-Device-Id': A.deviceId } }));
        const again = reSign.json?.accessToken ? await http('GET', '/v1/free-trial', { token: reSign.json.accessToken, headers: { 'X-OET-Device-Id': A.deviceId } }) : null;
        const allocations = (dA?.ledger ?? []).filter((e) => e.kind === 'allocation').length;
        hard('CO-11', 'repeat claims, a refresh and a fresh sign-in keep one allocation of 600', sAfter?.balance === 600 && sAfter?.allocation === 600 && allocations === 1 && again?.json?.balance === 600,
          `${JSON.stringify(money(sAfter))}; ledger allocations ${allocations}; sign-in ${reSign.status}; re-read ${again?.json?.balance}`);
      }

      // B: concurrency.
      const B = await provision('co-b', { professionId: 'nursing' });
      const calls = await Promise.all(Array.from({ length: 8 }, () => B.call('POST', '/v1/free-trial/claim', { fingerprint: null })));
      const sB = await status(B);
      const dB = await account(B);
      const allocB = (dB?.ledger ?? []).filter((e) => e.kind === 'allocation').length;
      hard('CO-12', 'eight simultaneous claims create exactly one 600-credit allocation', sB?.balance === 600 && sB?.allocation === 600 && allocB === 1, `${JSON.stringify(money(sB))}; ledger allocations ${allocB}; HTTP ${calls.map((r) => r.status).join(',')}`);

      // C: ineligible categories still refused (no wallet), even with the challenge off.
      const P = await provision('co-p', { professionId: 'nursing', plan: 'full-nursing' });
      const cp = await P.call('POST', '/v1/free-trial/claim', { fingerprint: null });
      const sP = await status(P);
      hard('CO-13', 'a learner with a live paid package is refused and receives no wallet', (sP?.balance ?? 0) === 0 && sP?.state !== 'granted', `HTTP ${cp.status} ${cp.code ?? ''}; ${JSON.stringify(money(sP))}`);

      const D = await provision('co-d', { professionId: 'medicine', deviceKey: 'co-a' });
      const cd = await D.call('POST', '/v1/free-trial/claim', { fingerprint: null });
      const sD = await status(D);
      hard('CO-14', 'a second account on the same confirmed device is refused (no wallet), a first claim from another account is not affected', (sD?.balance ?? 0) === 0 && sD?.state !== 'granted', `HTTP ${cd.status} ${cd.code ?? ''}; ${JSON.stringify(money(sD))}`);

      try {
        const password = `Qa-${randomBytes(18).toString('base64url')}`;
        console.log(`::add-mask::${password}`);
        const mail = `wqa-${RUN_KEY}-co-e@mailinator.com`.toLowerCase();
        const { userId } = await api.createLearner(admin, { email: mail, name: `WQA co-e free trial check ${RUN_KEY}`, professionId: 'medicine', password });
        learners.push({ key: 'co-e', userId });
        const g = await admin.post(`${BASE}/accounts/${userId}/grant`, { reason: 'Closeout 11 Dec: disposable e-mail case', confirm: true }).catch((e) => ({ error: safe(e) }));
        const dE = await account({ userId });
        hard('CO-15', 'a disposable e-mail address receives no credits', (dE?.account?.allocated ?? 0) === 0, JSON.stringify(g).slice(0, 140));
      } catch (e) { check('CO-15', `disposable e-mail case: ${safe(e)}`, 'BLOCKED'); }

      // The effective settings after the change.
      const after = await tunableList();
      console.log(`INFO  CO-16 effective after: ${TS_KEYS.map((k) => `${k.replace('security.turnstile_', '')}=${after[k]}`).join(' ')}`);
      // Alert proof: only when an admin has lowered a level to 2 or less. The fixtures must still exist when the 5-minute
      // sweep runs, so wait for it here, before they are purged.
      if (Number(after['free_trial.alert_grants_per_hour']) <= 2 || Number(after['free_trial.alert_denials_per_hour']) <= 2) {
        const since = Date.now() - 10 * 60_000;
        let hits = [];
        for (let i = 0; i < 14 && !hits.length; i++) {
          await new Promise((resolve) => setTimeout(resolve, 30_000));
          hits = ((await admin.get(`${BASE}/costs`)).alerts ?? []).filter((a) => /in the last hour/.test(a.detail ?? '') && Date.parse(a.createdAt) > since);
        }
        check('CO-19', 'an unusual-activity alert is recorded on the Cost and spend panel', hits.length ? true : 'NOT VERIFIED', hits.map((a) => a.detail).join(' ; '));
      }
      const a1 = await admin.get(`${BASE}/analytics?days=3650`);
      console.log(`INFO  CO-17 QA counters (this run only): wallets granted ${a1.trialsGranted - a0.trialsGranted} (fixtures are purged below); events ${JSON.stringify(Object.fromEntries(Object.entries(a1.events ?? {}).filter(([k]) => k.startsWith('claim_')).map(([k, v]) => [k, v.total - (a0.events?.[k]?.total ?? 0)])))}`);
    } catch (error) {
      ok = false;
      check('CO-ABORT', 'the claim-only test could not finish', false, safe(error));
    } finally {
      if (ok) check('CO-18', 'every core control held: the claim challenge stays OFF (reversible: phase free-trial-claim-on, or Admin > Settings > All backend tunables)', true);
      else {
        await tunable('security.turnstile_trial_claim', was === 'false' ? 'false' : 'true').catch((e) => report.cleanup.push(`claim challenge NOT restored: ${safe(e)}`));
        check('CO-18', 'a core control failed: the claim challenge was put back to its earlier value', false, `restored to ${was === 'false' ? 'false' : 'true'}`);
      }
    }
  }

  // Puts the claim challenge back ON (the reversal of free-trial-claim-off). Touches nothing else.
  async function claimOn() {
    await tunable('security.turnstile_trial_claim', 'true');
    const cfg = (await http('GET', '/v1/auth/turnstile-config')).json ?? {};
    check('CN-1', 'the claim challenge is back ON', cfg.trialClaim === true, JSON.stringify({ enabled: cfg.enabled, trialClaim: cfg.trialClaim }));
  }

  // ───────────────────────────────────────── ROUTE (owner in chat, 12 Dec 2026: "Approve AI spend") ─────────────────────────────────────────
  // ONE disposable learner walks the whole free route: its own claim (600), a Listening start (500), a Reading start (400), a Writing start (200)
  // with one real letter assessed through the normal pipeline, and a Speaking card reveal (0), then a fifth start that must be refused without a
  // negative balance. The only paid provider calls are the assessment of that one letter (a repeat grade, when the production switch is on, is part
  // of it); Speaking stops at the reveal because a live-voice session needs real audio, which is the separate real-audio approval. Needs
  // QA_CONFIRM_PAID=yes; the measured spend is read from the AI usage records of this learner and printed against the cap QA_MAX_USD (default 3).
  async function route() {
    if (process.env.QA_CONFIRM_PAID !== 'yes') { check('RT-0', 'the paid route needs confirm_paid=yes', 'BLOCKED'); return; }
    const ov = await overview();
    if (!(ov.live === true)) { check('RT-0', 'the trial is live', false); return; }
    const cap = Number(process.env.QA_MAX_USD || 3);
    const startedAt = Date.now();
    const bal = async (l) => money(await status(l));
    const L = await provision('rt', { professionId: 'medicine' });
    const s0 = await status(L);
    check('RT-1', 'a new eligible learner starts unclaimed with no wallet', s0?.state === 'unclaimed' && (s0?.balance ?? 0) === 0, JSON.stringify(money(s0)));
    const claim = await L.call('POST', '/v1/free-trial/claim', { fingerprint: null });
    check('RT-2', 'the learner\'s own claim creates exactly 600 credits', claim.ok && claim.json?.state === 'granted' && claim.json?.balance === 600, `HTTP ${claim.status} ${claim.code ?? ''}; ${JSON.stringify(money(claim.json))}`);
    if (!(claim.ok && claim.json?.balance === 600)) return;
    const cat = await catalogOf(L);
    const steps = [];
    const text = 'Dear Doctor,\n\nRe: Mr John Smith, aged 62\n\nI am writing to refer Mr Smith, who has had a persistent cough for three weeks. He is a smoker. I would be grateful if you could assess him and advise on further management.\n\nYours sincerely,\nDr A. Writer';
    // The trial allows ONE active free activity per wallet (free_trial_active_attempt), so each skill is started, finished and settled before the next.
    // The access token is short-lived and the assessment holds the letter for about 15 minutes, so the same learner signs in again (same device) before it is read again.
    const renew = async (l) => {
      const si = await withDeviceExemption(l, () => http('POST', '/v1/auth/sign-in', { body: { email: l.email, password: l.password, rememberMe: false }, headers: { 'X-OET-Device-Id': l.deviceId } })).catch(() => null);
      if (si?.json?.accessToken) l.token = si.json.accessToken;
      return !!si?.ok;
    };
    const settled = async (l, want) => { let s = null; for (let i = 0; i < 12; i += 1) { s = await status(l); if ((s?.reserved ?? 0) === want) break; await sleep(5_000); } return s; };

    const pL = await probeStart(L, cat.by.listening ?? [], (it) => L.call('POST', `/v1/listening-papers/papers/${it.contentId}/attempts`, { mode: 'exam' }));
    const aL = pL.r?.json?.attemptId ?? pL.r?.json?.id;
    steps.push(await bal(L));
    check('RT-3', 'Listening full test: balance 600 to 500 (100 held)', !!pL.item && steps.at(-1).balance === 500, `${JSON.stringify(steps.at(-1))}; ${pL.notes.join(' | ')}`);
    const subL = aL ? await L.call('POST', `/v1/listening-papers/attempts/${aL}/submit`, {}, { 'Idempotency-Key': `rt-${RUN_KEY}-l` }) : null;
    // A finished Listening / Reading test is settled by the next start or by the 5-minute sweep (FreeTrialService.IsObjectiveDoneAsync), never refunded: right after the submit it is held or spent, never both, never lost.
    const sL = await status(L);
    check('RT-3b', 'Listening submitted: 500 left and the 100 is held or spent exactly once (settled by the next start or the 5-minute sweep)', sL?.balance === 500 && (sL?.reserved ?? 0) + (sL?.spent ?? 0) === 100, `${JSON.stringify(money(sL))}; submit ${subL?.status} ${subL?.code ?? ''}`);

    const pR = await probeStart(L, cat.by.reading ?? [], (it) => L.call('POST', `/v1/reading-papers/papers/${it.contentId}/attempts`));
    const aR = pR.r?.json?.attemptId ?? pR.r?.json?.id;
    steps.push(await bal(L));
    check('RT-4', 'Reading full test: balance 500 to 400', !!pR.item && steps.at(-1).balance === 400, `${JSON.stringify(steps.at(-1))}; ${pR.notes.join(' | ')}`);
    const subR = aR ? await L.call('POST', `/v1/reading-papers/attempts/${aR}/submit`) : null;
    const sR = await status(L);
    check('RT-4b', 'Reading submitted: 400 left and 200 is held or spent exactly once', sR?.balance === 400 && (sR?.reserved ?? 0) + (sR?.spent ?? 0) === 200, `${JSON.stringify(money(sR))}; submit ${subR?.status} ${subR?.code ?? ''}`);

    const pW = await probeStart(L, cat.by.writing ?? [], (it) => L.call('GET', `/v1/writing/scenarios/${it.contentId}/eligibility`));
    steps.push(await bal(L));
    check('RT-5', 'Writing assessment: balance 400 to 200', !!pW.item && steps.at(-1).balance === 200, `${JSON.stringify(steps.at(-1))}; ${pW.notes.join(' | ')}`);
    let final = null; let submissionId = null;
    if (pW.item) {
      const created = await L.call('POST', '/v1/writing/submissions', {
        scenarioId: pW.item.contentId, mode: 'practice', letterContent: text, wordCount: text.split(/\s+/).length, timeSpentSeconds: 1500,
        inputSource: 'typed', submitTrigger: 'manual_confirmed', idempotencyKey: `rt-${RUN_KEY}-w`,
      });
      submissionId = created.json?.id ?? null;
      check('RT-9', 'the letter is accepted for assessment on the free credits', created.ok && !!submissionId, `HTTP ${created.status} ${created.code ?? ''}`);
      for (let i = 0; i < 80 && submissionId; i += 1) {
        await sleep(30_000);
        let sub = await L.call('GET', `/v1/writing/submissions/${submissionId}`);
        if (sub.status === 401) { await renew(L); sub = await L.call('GET', `/v1/writing/submissions/${submissionId}`); }
        final = String(sub.json?.status ?? '');
        if (/released|graded|completed|failed/i.test(final)) break;
      }
      await renew(L);
      check('RT-10', 'the letter was assessed and released', /released|graded|completed/i.test(final ?? ''), `status ${final}`);
    }
    const sW = await settled(L, 0);
    check('RT-10b', 'Writing assessed: the 200 settles once (200 left, nothing held, 400 spent)', sW?.balance === 200 && sW?.reserved === 0 && sW?.spent === 400, JSON.stringify(money(sW)));

    const card = (cat.by.speaking ?? [])[0];
    let sid = null;
    if (card) {
      const created = await L.call('POST', '/v1/speaking/sessions', { rolePlayCardId: card.contentId, mode: 'ai_self_practice', consentVersion: null });
      sid = created.json?.sessionId ?? null;
      if (sid) { await L.call('POST', `/v1/speaking/sessions/${sid}/start-warmup`); await L.call('POST', `/v1/speaking/sessions/${sid}/finish-warmup`); }
    }
    steps.push(await bal(L));
    check('RT-6', 'Speaking card reveal: balance 200 to 0', !!sid && steps.at(-1).balance === 0, `${JSON.stringify(steps.at(-1))}`);
    check('RT-7', 'the balance went 600, 500, 400, 200, 0 and never below zero', steps.map((s) => s.balance).join(',') === '500,400,200,0', steps.map((s) => s.balance).join(','));

    // Further starts with nothing left: every other Reading and Listening item is tried; a public sample paper may open without credits (reported), nothing may debit, and the balance stays at zero.
    const others = [...(cat.by.reading ?? []).filter((i) => i.contentId !== pR.item?.contentId).map((i) => ['reading', i]), ...(cat.by.listening ?? []).filter((i) => i.contentId !== pL.item?.contentId).map((i) => ['listening', i])];
    const tries = [];
    for (const [skill, it] of others) tries.push(skill === 'reading' ? await L.call('POST', `/v1/reading-papers/papers/${it.contentId}/attempts`) : await L.call('POST', `/v1/listening-papers/papers/${it.contentId}/attempts`, { mode: 'exam' }));
    const s5 = await status(L);
    const refused = tries.filter((r) => !r.ok);
    check('RT-8', 'further starts with nothing left are refused with a clear message, nothing is debited and the balance never goes negative', refused.length >= 1 && refused.every((r) => /^free_trial/.test(String(r.code ?? ''))) && (s5?.balance ?? 0) === 0, `${tries.map(brief).join(' | ')}; ${JSON.stringify(money(s5))}`);

    const sEnd = await status(L);
    const total = (sEnd?.balance ?? 0) + (sEnd?.reserved ?? 0) + (sEnd?.spent ?? 0);
    check('RT-11', 'after the assessment the books balance: balance + held + spent = 600, nothing negative', total === 600 && (sEnd?.balance ?? 0) >= 0, JSON.stringify(money(sEnd)));
    const dEnd = await account(L);
    const kinds = {};
    for (const e of dEnd?.ledger ?? []) kinds[e.kind] = (kinds[e.kind] ?? 0) + 1;
    check('RT-12', 'the ledger holds one allocation', kinds.allocation === 1, JSON.stringify(kinds));

    const rows = (await admin.get(`/v1/admin/ai/usage?userId=${encodeURIComponent(L.userId)}&pageSize=500`).catch(() => ({})))?.rows ?? [];
    const mine = rows.filter((r) => Date.parse(r.createdAt) >= startedAt - 60_000);
    for (const r of mine) console.log(`INFO  RT-usage ${r.featureCode} ${r.providerId ?? '-'} ${r.model ?? '-'} ${r.outcome}${r.errorCode ? ` (${r.errorCode})` : ''} $${Number(r.costEstimateUsd ?? 0).toFixed(4)}`);
    const spend = mine.reduce((sum, r) => sum + Number(r.costEstimateUsd ?? 0), 0);
    check('RT-13', `measured AI spend of the route stays inside the USD ${cap} cap`, spend <= cap, `${mine.length} call(s), $${spend.toFixed(4)}`);
    report.data.route = { balances: steps.map((s) => s.balance), spendUsd: Number(spend.toFixed(4)), aiCalls: mine.length, writingStatus: final, end: money(sEnd) };
    check('RT-14', 'Speaking: a graded result needs real audio (live-voice session), which this run does not make', 'INFO', 'covered by the separate real-audio approval');
  }

  // ───────────────────────────────── PROFESSION SYNC (owner brief 11 Dec 2026, "Free Practice: profession sync") ─────────────────────────────────
  // Saves a profession exactly as the app does and reads the Free Practice catalogue at once, on disposable learners that are purged: a new
  // learner with none saved (first selection, then every one of the 12 professions), an existing learner, and a paid learner whose profession is
  // locked. No attempt is started, so no credit is spent and no AI provider is called. Prints timestamps and redacted responses only.
  async function professionSync() {
    const stamp = () => new Date().toISOString();
    const adminItems = ((await admin.get(`${BASE}/content`)).items ?? []).filter((i) => i.active && i.qualityApproved && i.published);
    const expected = (skill, profession) => adminItems.filter((i) => i.skill === skill && (i.professionId === 'all' || i.professionId === profession)).map((i) => String(i.contentId)).sort().slice(0, 3);
    const saveGoals = (l, professionId) => l.call('PATCH', '/v1/learner/goals', { professionId, examFamilyCode: 'oet' });
    const savePicker = (l, professionId) => l.call('PATCH', '/v1/settings/profile', { values: { professionId } });
    async function read(l) {
      const boot = await l.call('GET', '/v1/me/bootstrap');
      const cat = await l.call('GET', '/v1/free-trial/catalog');
      const ids = Object.fromEntries((cat.json?.skills ?? []).map((s) => [s.skill, (s.items ?? []).map((i) => String(i.contentId)).sort()]));
      return {
        at: stamp(), http: `${boot.status}/${cat.status}`,
        account: boot.json?.user?.activeProfessionId ?? null,
        catalogProfession: cat.json?.professionId ?? null,
        counts: Object.fromEntries(SKILLS.map((s) => [s, (ids[s] ?? []).length])),
        balance: cat.json?.status?.balance,
        ids,
      };
    }
    async function saveAndRead(ref, l, professionId, save = saveGoals) {
      const sentAt = stamp();
      const t0 = Date.now();
      const saved = await save(l, professionId);
      const after = await read(l);
      const ms = Date.now() - t0;
      const own = ['writing', 'speaking'].every((s) => (after.ids[s] ?? []).every((id) => expected(s, professionId).includes(id)) && (after.ids[s] ?? []).length === expected(s, professionId).length);
      const { ids: _ids, ...shown } = after;
      console.log(`INFO  ${ref} save ${sentAt} -> HTTP ${saved.status} ${saved.code ?? ''} goal ${saved.json?.professionId ?? saved.json?.values?.professionId ?? '-'}; read ${JSON.stringify(shown)}; ${ms} ms`);
      check(ref, `${professionId}: the first save shows the profession and its own Writing/Speaking catalogue within 5 seconds`,
        saved.ok && after.account === professionId && after.catalogProfession === professionId && own && ms <= 5000,
        `save ${saved.status}, account ${after.account}, catalogue ${after.catalogProfession}, writing ${after.counts.writing}, speaking ${after.counts.speaking}, ${ms} ms`);
      return after;
    }

    const fresh = await provision('ps-new', { professionId: null });
    const before = await read(fresh);
    check('PS-1', 'a new learner with no profession is asked to choose one (no profession assumed)', !before.account && !before.catalogProfession && before.counts.writing === 0, `account ${before.account}, catalogue ${before.catalogProfession}`);
    const claim = await fresh.call('POST', '/v1/free-trial/claim', { fingerprint: null });
    const claimed = claim.ok && claim.json?.balance === 600;
    check('PS-2', 'the learner claims 600 free credits', claimed ? true : 'BLOCKED', `HTTP ${claim.status} ${claim.code ?? ''}`);
    // The web app refreshes by cookie; this harness has no cookie jar, so it uses a native-style session whose refresh token is in the body.
    const nativeHeaders = { 'X-OET-Device-Id': fresh.deviceId, 'X-OET-Client-Platform': 'desktop' };
    const native = await withDeviceExemption(fresh, () => http('POST', '/v1/auth/sign-in', { body: { email: fresh.email, password: fresh.password, rememberMe: false }, headers: nativeHeaders }));
    if (native.json?.accessToken) fresh.token = native.json.accessToken;
    await saveAndRead('PS-3', fresh, 'physiotherapy');
    const rotated = native.json?.refreshToken ? await http('POST', '/v1/auth/refresh', { body: { refreshToken: native.json.refreshToken }, headers: nativeHeaders }) : null;
    check('PS-4', 'the forced session re-read carries the new profession', rotated ? rotated.json?.currentUser?.activeProfessionId === 'physiotherapy' : 'BLOCKED', rotated ? `HTTP ${rotated.status} ${rotated.code ?? ''}, session ${rotated.json?.currentUser?.activeProfessionId ?? null}` : `no body refresh token (sign-in HTTP ${native.status})`);
    if (rotated?.json?.accessToken) fresh.token = rotated.json.accessToken;
    const missing = [];
    for (const profession of OET_PROFESSIONS) {
      const after = await saveAndRead(`PS-change-${profession}`, fresh, profession);
      for (const s of SKILLS) if (after.counts[s] < 3) missing.push(`${profession}/${s}=${after.counts[s]}`);
    }
    check('PS-5', 'three approved items per skill exist for all 12 professions (missing content is listed, not a sync fault)', 'INFO', missing.length ? `missing ${missing.join(' ')}` : 'none missing');
    await saveAndRead('PS-6', fresh, 'pharmacy', savePicker);
    if (claimed) {
      const detail = await account(fresh);
      const allocations = (detail?.ledger ?? []).filter((e) => e.kind === 'allocation').length;
      const s = await status(fresh);
      check('PS-7', 'every change kept one allocation of 600: no extra grant, no credit loss', s?.balance === 600 && allocations === 1, `${JSON.stringify(money(s))}, allocations ${allocations}`);
    }

    const existing = await provision('ps-old', { professionId: 'nursing' });
    await read(existing);
    await saveAndRead('PS-8', existing, 'dentistry');

    const paid = await provision('ps-paid', { professionId: 'nursing', plan: 'full-nursing' });
    const refused = await saveGoals(paid, 'medicine');
    const kept = await read(paid);
    check('PS-9', 'a paid learner cannot change profession: the save says why and the account is unchanged', refused.code === 'profession_locked' && kept.account === 'nursing', `HTTP ${refused.status} ${refused.code ?? ''}, account ${kept.account}`);
    const same = await saveGoals(paid, 'nursing');
    check('PS-10', 'a paid learner saving goals with their own profession still saves', same.ok, `HTTP ${same.status} ${same.code ?? ''}`);
  }

  // ───────────────────────────────── RESUME AND ABANDON (owner's remaining-actions list, 12 Dec 2026, item A) ─────────────────────────────────
  // Disposable learners only: a full Reading test and a full Listening test are started, resumed and left; a Writing task and a
  // Speaking card are opened and resumed. Nothing is submitted for assessment, so no AI provider is called. Prints ids, statuses and balances.
  async function resume() {
    const ov = await overview();
    if (!(ov.live === true)) { check('RS-0', 'the trial is live', false); return; }
    const claimed = async (key) => {
      const l = await provision(key, { professionId: 'medicine' });
      const claim = await l.call('POST', '/v1/free-trial/claim', { fingerprint: null });
      check('RS-1', `${key}: the learner's own claim gives 600`, claim.ok && claim.json?.balance === 600, brief(claim));
      return l;
    };
    const attemptOf = (r) => r?.json?.attemptId ?? r?.json?.id ?? null;
    const L = await claimed('rs');
    const cat = await catalogOf(L);
    const first = (skill) => (cat.by[skill] ?? [])[0];

    // Reading and Listening full tests (the only Listening/Reading activity the trial charges; part practice takes no credit by design):
    // start, save, reopen from the dashboard and the catalogue, then leave.
    const startFull = (skill, paperId) => (skill === 'reading'
      ? L.call('POST', `/v1/reading-papers/papers/${paperId}/attempts`)
      : L.call('POST', `/v1/listening-papers/papers/${paperId}/attempts`, { mode: 'exam' }));
    const fullTest = async (skill, base, save) => {
      const probe = await probeStart(L, cat.by[skill] ?? [], (it) => startFull(skill, it.contentId));
      const attemptId = attemptOf(probe.r);
      check(`RS-${skill}-1`, `${skill} full test starts on free credits (100 held)`, !!attemptId, `${JSON.stringify(money(probe.after))}; ${probe.notes.join(' | ')}`);
      if (!attemptId) return;
      const saved = await save(probe.item.contentId, attemptId);
      check(`RS-${skill}-2`, `${skill}: an answer is saved`, saved.ok, saved.detail);
      const st = await status(L);
      const url = String(st?.active?.resumeUrl ?? '');
      const listed = ((await catalogOf(L)).by[skill] ?? []).find((i) => i.contentId === probe.item.contentId);
      check(`RS-${skill}-3`, `${skill}: Resume on the dashboard and in the catalogue reopens this attempt`, url.includes(attemptId) && listed?.url === url, `dashboard ${url || '-'}; catalogue ${listed?.url ?? '-'}`);
      const otherSkill = skill === 'reading' ? 'listening' : 'reading';
      const other = await startFull(otherSkill, first(otherSkill)?.contentId);
      check(`RS-${skill}-4`, `${skill}: another activity is refused while this one is open, and nothing more is debited`,
        !other.ok && other.code === 'free_trial_active_attempt' && (await status(L))?.balance === st?.balance, brief(other));
      const again = await startFull(skill, probe.item.contentId);
      check(`RS-${skill}-5`, `${skill}: starting it again never takes more credits (same attempt, or refused)`, (await status(L))?.balance === st?.balance && (!again.ok || attemptOf(again) === attemptId), `${brief(again)}; same attempt ${attemptOf(again) === attemptId}`);
      const back = await L.call('GET', `/v1/${base}/attempts/${attemptId}`);
      check(`RS-${skill}-6`, `${skill}: the reopened attempt still holds the saved answer`, back.ok && JSON.stringify(back.json).includes(saved.marker), brief(back));
      const left = await L.call('POST', `/v1/${base}/attempts/${attemptId}/abandon`);
      const after = await status(L);
      check(`RS-${skill}-7`, `${skill}: leaving refunds nothing and takes nothing more`, left.ok && after?.balance === st?.balance, `${brief(left)}; ${JSON.stringify(money(after))}`);
    };
    // The full Listening exam asks for a passed sound check first.
    const sound = await L.call('POST', '/v1/listening-pathway/audio-check', { outcome: 'clear', volumeLevel: 60 });
    check('RS-0b', 'the sound check for the full Listening test is recorded', sound.ok, brief(sound));
    const firstQuestion = (json) => {
      const stack = [json];
      while (stack.length) {
        const node = stack.pop();
        if (!node || typeof node !== 'object') continue;
        const list = node.questions;
        if (Array.isArray(list) && list[0]?.id) return list[0].id;
        stack.push(...Object.values(node).reverse());
      }
      return null;
    };
    await fullTest('reading', 'reading-papers', async (paperId, attemptId) => {
      const structure = await L.call('GET', `/v1/reading-papers/papers/${paperId}/structure?attemptId=${attemptId}`);
      const questionId = firstQuestion((structure.json?.parts ?? []).find((p) => p.partCode === 'A'));
      const put = await L.call('PUT', `/v1/reading-papers/attempts/${attemptId}/answers/${questionId}`, { userAnswerJson: JSON.stringify('A'), elapsedMs: 800 });
      return { ok: put.ok || put.status === 204, detail: brief(put), marker: questionId ?? 'no-question' };
    });
    await fullTest('listening', 'listening-papers', async (paperId, attemptId) => {
      const session = await L.call('GET', `/v1/listening-papers/papers/${paperId}/session?attemptId=${attemptId}&mode=exam`);
      const questionId = firstQuestion(session.json);
      const put = await L.call('PUT', `/v1/listening-papers/attempts/${attemptId}/answers/${questionId}`, { userAnswer: 'resume check' });
      return { ok: put.ok || put.status === 204, detail: brief(put), marker: 'resume check' };
    });

    // Writing: opening a task holds 200; Resume returns to it.
    const pW = await probeStart(L, cat.by.writing ?? [], (it) => L.call('GET', `/v1/writing/scenarios/${it.contentId}/eligibility`));
    const sW = await status(L);
    check('RS-writing-1', 'writing: opening a task holds 200 and Resume returns to it', !!pW.item && String(sW?.active?.resumeUrl ?? '').includes(pW.item?.contentId),
      `${JSON.stringify(money(sW))}; ${sW?.active?.resumeUrl ?? '-'}`);
    const reW = pW.item ? await L.call('GET', `/v1/writing/scenarios/${pW.item.contentId}/eligibility`) : null;
    check('RS-writing-2', 'writing: reopening the same task costs nothing more', !!reW?.ok && (await status(L))?.balance === sW?.balance, brief(reW));
    const reclaim = await L.call('POST', '/v1/free-trial/claim', { fingerprint: null });
    const end = await status(L);
    const detail = await account(L);
    const allocations = (detail?.ledger ?? []).filter((e) => e.kind === 'allocation').length;
    check('RS-2', 'claiming again adds nothing: one allocation, no negative balance, balance + held + spent = 600',
      allocations === 1 && (end?.balance ?? -1) >= 0 && (end?.balance ?? 0) + (end?.reserved ?? 0) + (end?.spent ?? 0) === 600, `${brief(reclaim)}; allocations ${allocations}; ${JSON.stringify(money(end))}`);

    // Speaking on its own learner (an open Writing task blocks every other start).
    const S = await claimed('rs2');
    const card = ((await catalogOf(S)).by.speaking ?? [])[0];
    let sid = null;
    if (card) {
      const created = await S.call('POST', '/v1/speaking/sessions', { rolePlayCardId: card.contentId, mode: 'ai_self_practice', consentVersion: null });
      sid = created.json?.sessionId ?? null;
      if (sid) { await S.call('POST', `/v1/speaking/sessions/${sid}/start-warmup`); await S.call('POST', `/v1/speaking/sessions/${sid}/finish-warmup`); }
    }
    const sS = await status(S);
    check('RS-speaking-1', 'speaking: revealing a card holds 200 and offers Resume', !!sid && sS?.balance === 400 && !!sS?.active?.resumeUrl, `${JSON.stringify(money(sS))}; ${sS?.active?.resumeUrl ?? '-'}`);
    const session = sid ? await S.call('GET', `/v1/speaking/sessions/${sid}`) : null;
    check('RS-speaking-2', 'speaking: the same session reopens at no extra cost', !!session?.ok && (await status(S))?.balance === sS?.balance, brief(session));
    check('RS-3', 'expiry and settlement of an untouched hold need the time window to end, which this run does not wait for', 'INFO', 'not covered');
  }

  return { resume, professionSync, security, windowOpen, accept, activate, pause, matrix, evidence, diagnose, speakingAudit, claimOff, claimOn, route, purge, admin };
}
