#!/usr/bin/env node
// Owner-approved Tutor Book close-out (owner popup answers, 9 Dec 2026, close-out brief of 8 Dec 2026 section 7). Manual
// dispatch only (phase `tutor-book-closeout` of report-30nov-qa), never a trigger. Two steps:
//   1. "Set it to £25 now": the subscriber add-on `tutor-book-addon` gets the price £25 through the audited admin path
//      (Admin > Billing > Pricing does the same PUT). Every other field is sent back exactly as read, and read again after.
//   2. "Simulated transfer on a test account": one disposable learner buys the £45 Tutor Book from the promotion
//      (`offer=tutorbook-digital`) with a manual bank-transfer claim that an admin approves with funds confirmed. No money
//      moves. It checks the one locked digital reservation, that a second approval and a second promotion order cannot add
//      another, and purges the learner. A £45 test order record may remain, labelled as this QA run.
// No e-mail address, password or token is printed.
import { randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';
import { API_URL } from './writing-prod-qa/contract.mjs';
import { deriveDeviceId, syntheticEmail } from './writing-prod-qa/lib.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const ADDON = 'tutor-book-addon';
const ADDON_PRICE = 25;
const PACKAGE = 'tutor-book';
const OFFER = 'tutorbook-digital';
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, checks: [], cleanup: [] };

function check(ref, name, pass, detail = '') {
  report.checks.push({ ref, name, pass: Boolean(pass), detail });
  console.log(`${pass ? 'PASS' : 'FAIL'}  ${ref} ${name}${detail ? ` - ${detail}` : ''}`);
}
const brief = (r) => `HTTP ${r.status}${r.json?.code ? ` ${r.json.code}` : r.json?.errorCode ? ` ${r.json.errorCode}` : ''}`;

async function learnerSession(email, password, deviceId) {
  const base = { 'X-OET-Client-Platform': 'web', 'X-OET-Device-Id': deviceId };
  const signedIn = await fetch(`${API_URL}/v1/auth/sign-in`, {
    method: 'POST', headers: { ...base, 'Content-Type': 'application/json' }, body: JSON.stringify({ email, password, rememberMe: false }),
  });
  const body = await signedIn.json().catch(() => null);
  if (!signedIn.ok || !body?.accessToken) throw new Error(`learner sign-in HTTP ${signedIn.status}`);
  const auth = { ...base, Authorization: `Bearer ${body.accessToken}` };
  const send = async (method, path, init) => {
    for (let attempt = 0; ; attempt += 1) {
      const res = await fetch(`${API_URL}${path}`, { method, ...init });
      if (res.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      return { ok: res.ok, status: res.status, json: await res.json().catch(() => null) };
    }
  };
  return {
    call: (method, path, payload) => send(method, path, {
      headers: payload === undefined ? auth : { ...auth, 'Content-Type': 'application/json' },
      body: payload === undefined ? undefined : JSON.stringify(payload),
    }),
    upload: (path, bytes, name, type) => {
      const form = new FormData();
      form.append('file', new Blob([bytes], { type }), name);
      return send('POST', path, { headers: auth, body: form });
    },
  };
}

// A real 1x1 PNG (the proof upload checks the file's leading bytes).
const PNG = Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==', 'base64');

/** Step 1: the subscriber add-on price, through the Subscriptions & Packages save the admin Pricing > Packages page sends
 *  for an add-on package's price (one audited, versioned commercial update in the same transaction as the package copy).
 *  The stored package copy is sent back exactly as read; the save is refused before it starts if any entry looks unknown.
 *  (The Pricing > Add-ons editor refuses this row: it is a parent-eligibility add-on with no compatible-plan list.) */
async function setAddOnPrice(admin) {
  const addOns = async () => { const r = await admin.get('/v1/admin/billing/add-ons'); return Array.isArray(r) ? r : r?.items ?? []; };
  const before = (await addOns()).find((r) => r.code === ADDON);
  if (!before) { check('P0', `${ADDON} exists`, false); return; }
  check('P0', `${ADDON} read: live price before`, true, `${before.currency} ${before.price}`);
  if (Number(before.price) === ADDON_PRICE) { check('P1', `${ADDON} is already £${ADDON_PRICE}; nothing changed`, true); await addOnEditorSave(admin, addOns); return; }

  const pres = await admin.get('/v1/admin/billing/catalog/presentation');
  const stored = pres?.presentation?.websitePackages ?? { byCode: {}, sections: {} };
  const revision = pres?.revisions?.websitePackages;
  // Mirrors CatalogPackageCodes.Normalize/Candidates: lower-case codes plus the two aliased Speaking plan codes.
  const bare = (c) => String(c ?? '').trim().toLowerCase();
  const aliases = { 'speaking-1session': 'speaking-1session-plan', 'speaking-2sessions': 'speaking-2sessions-plan' };
  const known = new Set([...(pres?.plans ?? []), ...(pres?.addOns ?? [])].map((r) => bare(r.code)));
  for (const [canonical, legacy] of Object.entries(aliases)) { if (known.has(canonical) || known.has(legacy)) { known.add(canonical); known.add(legacy); } }
  const keys = Object.keys(stored.byCode ?? {});
  const unknown = keys.filter((k) => !known.has(bare(k)));
  if (!revision || unknown.length) {
    check('P1', 'package copy can be sent back unchanged (no unknown entries) - nothing saved', false, unknown.join(',') || 'no revision');
    return;
  }
  const res = await admin.put('/v1/admin/billing/catalog/website-packages', {
    expectedRevision: revision,
    websitePackages: { byCode: stored.byCode ?? {}, sections: stored.sections ?? {} },
    commercialUpdates: [{ kind: 'addon', code: ADDON, price: ADDON_PRICE, currency: null, interval: null, status: null, isVisible: null, isDraft: null }],
  });
  const commercial = (res?.commercial ?? []).find((c) => c.kind === 'addon');
  const after = (await addOns()).find((r) => r.code === ADDON) ?? {};
  check('P1', `${ADDON} price is now £${ADDON_PRICE} (audited admin update, new version)`, Number(after.price) === ADDON_PRICE && after.currency === 'GBP'
    && commercial?.changed === true, `${after.currency} ${after.price}`);
  const afterKeys = Object.keys(res?.presentation?.websitePackages?.byCode ?? {});
  check('P2', 'package copy unchanged by the save (nothing dropped)', (res?.droppedCodes ?? []).length === 0 && afterKeys.length === keys.length,
    `${keys.length} -> ${afterKeys.length} entries; dropped ${(res?.droppedCodes ?? []).length}`);
  const fields = ['currency', 'interval', 'status', 'durationDays', 'appliesToAllPlans', 'requiresEligibleParent', 'eligibilityFlag', 'addonKind', 'originalPriceGbp', 'grantCredits'];
  const changed = fields.filter((k) => JSON.stringify(after[k]) !== JSON.stringify(before[k]));
  check('P3', 'no other add-on field changed', changed.length === 0, changed.join(',') || 'unchanged');
  await addOnEditorSave(admin, addOns);
}

/** The Pricing > Add-ons editor can save this row again (it refused every save before the 9 Dec fix): every field sent back as
 *  read, so nothing changes except a new audited version. */
async function addOnEditorSave(admin, addOns) {
  const row = (await addOns()).find((r) => r.code === ADDON);
  try {
    await admin.put(`/v1/admin/billing/add-ons/${encodeURIComponent(row.id)}`, {
      code: row.code, name: row.name, description: row.description, price: row.price, currency: row.currency, interval: row.interval,
      durationDays: row.durationDays, grantCredits: row.grantCredits, displayOrder: row.displayOrder, isRecurring: row.isRecurring,
      appliesToAllPlans: row.appliesToAllPlans, isStackable: row.isStackable, quantityStep: row.quantityStep, maxQuantity: row.maxQuantity,
      status: row.status, compatiblePlanCodesJson: JSON.stringify(row.compatiblePlanCodes ?? []),
      grantEntitlementsJson: JSON.stringify(row.grantEntitlements ?? {}), originalPriceGbp: row.originalPriceGbp, addonKind: row.addonKind,
      requiresEligibleParent: row.requiresEligibleParent, eligibilityFlag: row.eligibilityFlag, lettersGranted: row.lettersGranted,
      sessionsGranted: row.sessionsGranted, aiPackageGroup: row.aiPackageGroup, aiFeaturesJson: JSON.stringify(row.aiFeatures ?? []),
    });
    const again = (await addOns()).find((r) => r.code === ADDON) ?? {};
    check('P4', 'the Pricing > Add-ons editor saves this add-on (no compatible-plan refusal); price still £25', Number(again.price) === ADDON_PRICE,
      `${again.currency} ${again.price}`);
  } catch (error) {
    check('P4', 'the Pricing > Add-ons editor saves this add-on (no compatible-plan refusal)', false, `HTTP ${error.status ?? ''} ${error.code ?? error.message}`);
  }
}

/** Step 2: the simulated £45 transfer on a disposable learner. */
async function simulatedPurchase(admin) {
  let userId = null;
  try {
    const password = `Qa-${randomBytes(18).toString('base64url')}`;
    console.log(`::add-mask::${password}`);
    const email = syntheticEmail(RUN_KEY, 'tutor-book');
    ({ userId } = await api.createLearner(admin, { email, name: `WQA Tutor Book close-out ${RUN_KEY}`, professionId: 'medicine', password }));
    const me = await learnerSession(email, password, deriveDeviceId(`${RUN_KEY}:tutor-book`));

    const offer0 = (await me.call('GET', '/v1/tutor-book/offer')).json ?? {};
    check('T1', 'promotion open for a new learner at the live £45 package price; digital edition still locked',
      offer0.offerOpen === true && offer0.canBuy === true && Number(offer0.price) === 45 && offer0.currency === 'GBP' && offer0.released === false,
      JSON.stringify({ open: offer0.offerOpen, canBuy: offer0.canBuy, price: offer0.price, released: offer0.released }));

    const quote = await me.call('GET', `/v1/billing/quote?productType=plan_purchase&priceId=${PACKAGE}&quantity=1&offer=${OFFER}`);
    const q = quote.json ?? {};
    check('T2', 'the £45 button quotes the standard Tutor Book package (not the £25 add-on), full price', quote.ok && q.planCode === PACKAGE
      && Number(q.totalAmount) === 45 && Number(q.discountAmount ?? 0) === 0 && q.currency === 'GBP' && !JSON.stringify(q).includes(ADDON),
      `${brief(quote)} ${q.planCode} ${q.currency} ${q.totalAmount}`);
    if (!q.quoteId) throw new Error('the quote returned no quoteId');

    const methods = (await me.call('GET', '/v1/billing/payment-methods')).json ?? [];
    const usable = (Array.isArray(methods) ? methods : []).filter((m) => m.isActive !== false && !/egypt/i.test(m.category ?? ''));
    const method = usable.find((m) => /uk|bank/i.test(`${m.key} ${m.label}`)) ?? usable[0];
    check('T3', 'an active UK / international transfer method is offered', Boolean(method), method ? `${method.key} (${method.category})` : 'none');
    if (!method) return;

    const order = await me.call('GET', `/v1/billing/manual-payments/order?quoteId=${encodeURIComponent(q.quoteId)}`);
    const proof = await me.upload('/v1/billing/manual-payments/proofs', PNG, 'qa-transfer.png', 'image/png');
    check('T4', 'transfer receipt uploaded privately', proof.ok && Boolean(proof.json?.proofId), brief(proof));
    const claim = await me.call('POST', '/v1/billing/manual-payments', {
      quoteId: q.quoteId, amountAmount: Number(order.json?.totalAmount ?? q.totalAmount), currency: order.json?.currency ?? q.currency,
      method: method.key, reference: `QA ${RUN_KEY} - simulated transfer, no money`, candidateFullName: `WQA Tutor Book close-out ${RUN_KEY}`,
      candidateEmail: email, courseName: (order.json?.items ?? []).map((i) => i.name).join(' + ') || 'TutorBook - First Edition 2026',
      courseId: null, paymentCategory: method.category, proofId: proof.json?.proofId,
    });
    check('T5', 'manual transfer claim submitted and pending verification (nothing granted yet)', claim.ok && Boolean(claim.json?.id), brief(claim));
    const pending = (await me.call('GET', '/v1/tutor-book/offer')).json ?? {};
    check('T6', 'no reservation while the transfer is unverified', pending.digitalReserved === false);
    if (!claim.json?.id) return;

    const approve = () => admin.post(`/v1/admin/billing/manual-payments/${encodeURIComponent(claim.json.id)}/approve`, {
      notes: `QA ${RUN_KEY}: owner-approved simulated transfer on a disposable test account (9 Dec 2026). No money moved.`, fundsConfirmed: true,
    });
    await approve();
    let offer1 = {};
    for (let i = 0; i < 10; i += 1) {
      offer1 = (await me.call('GET', '/v1/tutor-book/offer')).json ?? {};
      if (offer1.digitalReserved) break;
      await sleep(3_000);
    }
    check('T7', 'the approved £45 order records one locked digital reservation; digital content stays locked',
      offer1.digitalReserved === true && offer1.released === false, JSON.stringify({ reserved: offer1.digitalReserved, released: offer1.released }));
    const mine = async () => ((await admin.get('/v1/admin/tutor-book/digital-reservations'))?.items ?? []).filter((r) => r.userId === userId);
    const rows1 = await mine();
    check('T8', 'Admin > Tutor Book > Digital edition reservations lists it once, for £45 of the tutor-book package',
      rows1.length === 1 && rows1[0].planCode === PACKAGE && Number(rows1[0].amountPaid) === 45 && rows1[0].currency === 'GBP' && rows1[0].quoteId === q.quoteId,
      JSON.stringify(rows1.map((r) => ({ plan: r.planCode, paid: r.amountPaid, currency: r.currency, status: r.status }))));
    check('T9', 'the learner owns the Tutor Book (standard package granted)', offer1.ownsTutorBook === true);

    let second = 'refused';
    try { await approve(); second = 'accepted again'; } catch (e) { second = `refused (${e.status ?? ''} ${e.code ?? ''})`.trim(); }
    const rows2 = await mine();
    check('T10', 'approving the same order again cannot add a second reservation', rows2.length === 1, `${second}; ${rows2.length} reservation(s)`);
    const again = await me.call('GET', `/v1/billing/quote?productType=plan_purchase&priceId=${PACKAGE}&quantity=1&offer=${OFFER}`);
    check('T11', 'a second promotion order is refused (already reserved / already owned), so no second payment is taken',
      !again.ok && ['tutor_book_digital_already_reserved', 'tutor_book_already_owned'].includes(again.json?.code ?? again.json?.errorCode), brief(again));
    const rows3 = await mine();
    check('T12', 'still exactly one reservation', rows3.length === 1);
  } finally {
    if (userId) {
      await admin.post(`/v1/admin/users/${userId}/delete`, { reason: `Tutor Book close-out ${RUN_KEY} cleanup` })
        .then(() => report.cleanup.push('disposable learner purged'))
        .catch((e) => report.cleanup.push(`LEARNER NOT PURGED ${userId}: ${e.message}`));
    }
  }
}

export async function main() {
  const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
  try {
    await setAddOnPrice(admin);
    await simulatedPurchase(admin);
  } catch (error) {
    if (error?.detail) console.error(`DETAIL: ${String(error.detail).replace(/[w.+-]+@[w.-]+/g, '[email]')}`);
    throw error;
  } finally {
    const failed = report.checks.filter((c) => !c.pass);
    report.summary = { total: report.checks.length, failed: failed.length };
    writeFileSync('tutor-book-closeout-results.json', JSON.stringify(report, null, 2));
    console.log(`\n${report.checks.length - failed.length}/${report.checks.length} passed; cleanup: ${report.cleanup.join('; ') || 'none'}`);
    if (failed.length) process.exitCode = 1;
  }
}
