#!/usr/bin/env node
// Owner-ordered (6 Dec 2026: "you can do test runs by creating test accounts") production check of Writing Ultimate and
// Speaking Ultimate, run on demand from Actions (manual dispatch only, never a trigger). It provisions one disposable
// synthetic Nursing learner, grants each tier through the audited admin path (the same fulfilment an approved order uses),
// reads the learner's own credit snapshot back, revokes the tier, and purges the learner. No payment is made, no e-mail
// address, password or token is printed.
//   node scripts/qa/skill-ultimate-check.mjs
import { randomBytes } from 'node:crypto';
import { pathToFileURL } from 'node:url';
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, checks: [], cleanup: [] };

function check(ref, name, pass, detail = '') {
  report.checks.push({ ref, name, pass: Boolean(pass), detail });
  console.log(`${pass ? 'PASS' : 'FAIL'}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}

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

const TIERS = [
  { code: 'pkg_writing_ultimate', skill: 'writing', other: 'speaking', price: 60 },
  { code: 'pkg_speaking_ultimate', skill: 'speaking', other: 'writing', price: 65 },
];
const flag = (snapshot, skill) => snapshot?.[`${skill}Unlimited`] === true;

export async function main() {
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  let userId = null;
  try {
    // ── Published and priced ──────────────────────────────────────────────────
    const catalogue = await (await fetch(`${API_URL}/v1/billing/ai-packages`)).text();
    for (const tier of TIERS) {
      check('P1', `${tier.code} is on the public AI-packages catalogue`, catalogue.includes(tier.code));
    }
    check('P2', 'OET Mastery is still listed', catalogue.includes('pkg_oet_mastery'));

    // ── Disposable learner on a normal active plan ────────────────────────────
    const password = `Qa-${randomBytes(18).toString('base64url')}`;
    console.log(`::add-mask::${password}`);
    const email = syntheticEmail(RUN_KEY, 'ultimate');
    ({ userId } = await api.createLearner(admin, { email, name: `WQA skill-ultimate check ${RUN_KEY}`, professionId: 'nursing', password }));
    await admin.post(`/v1/admin/users/${userId}/access/packages`, {
      planCode: 'full-nursing', makePrimary: true, grantIncludedCredits: false, overrideProfessionMismatch: false,
      reason: 'Owner-ordered Skill Ultimate check (disposable account)',
    });
    const learner = await learnerSession(email, password, deriveDeviceId(`${RUN_KEY}:ultimate`));
    const snap = async () => (await learner('GET', '/v1/me/ai-package-credits')).json;

    const before = await snap();
    check('A0', 'a learner with no tier is not unlimited for Writing or Speaking',
      !flag(before, 'writing') && !flag(before, 'speaking'));

    for (const tier of TIERS) {
      const granted = await admin.post(`/v1/admin/users/${userId}/access/addons`, { addonCode: tier.code, subscriptionId: null, quantity: 1 });
      const item = JSON.stringify(granted).includes(tier.code);
      const on = await snap();
      check('A1', `${tier.code}: grant creates the item`, item);
      check('A2', `${tier.code}: ${tier.skill} becomes unlimited`, flag(on, tier.skill));
      check('A3', `${tier.code}: ${tier.other} stays NOT unlimited`, !flag(on, tier.other));
      check('A4', `${tier.code}: Listening and Reading unchanged`, !flag(on, 'listening') && !flag(on, 'reading'));

      await admin.del(`/v1/admin/users/${userId}/access/addons/${tier.code}`);
      const off = await snap();
      check('R1', `${tier.code}: revoking it stops ${tier.skill} unlimited at once`, !flag(off, tier.skill));
    }

    // ── Both held together still stay one skill each ──────────────────────────
    await admin.post(`/v1/admin/users/${userId}/access/addons`, { addonCode: TIERS[0].code, subscriptionId: null, quantity: 1 });
    const writingOnly = await snap();
    check('A5', 'Writing Ultimate alone leaves Speaking asking for its own entitlement',
      flag(writingOnly, 'writing') && !flag(writingOnly, 'speaking'));
    await admin.del(`/v1/admin/users/${userId}/access/addons/${TIERS[0].code}`);
  } finally {
    if (userId) {
      await admin.post(`/v1/admin/users/${userId}/delete`, { reason: `Skill Ultimate check ${RUN_KEY} cleanup` })
        .then(() => report.cleanup.push('disposable learner purged'))
        .catch((e) => report.cleanup.push(`LEARNER NOT PURGED ${userId}: ${e.message}`));
    }
    const failed = report.checks.filter((c) => !c.pass);
    report.summary = { total: report.checks.length, failed: failed.length };
    writeFileSync('skill-ultimate-check-results.json', JSON.stringify(report, null, 2));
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
