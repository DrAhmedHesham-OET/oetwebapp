#!/usr/bin/env node
// Owner-ordered Fawaterak API v3 migration checks (owner instruction 14 Dec 2026; docs/BILLING.md section 20.3). Manual
// dispatch only, as phases of the report-30nov-qa workflow, never a trigger. It never pays.
//   fawaterak-inspect       read only: admin ping, version tunables, open Fawaterak payments (v2 / v3), recent webhooks.
//   fawaterak-checkout      puts the QA learner alone on v3, opens ONE unpaid GBP 4 Listening Starter checkout for it, and
//                           restores the tunable. The owner pays it; the payment address is only in the encrypted evidence.
//   fawaterak-verify        read only until the last step: proves each stage of that payment.
//   fawaterak-switch        only on the owner's final approval: sets the version to v3 for everyone, proves it with one unpaid
//                           GBP 4 checkout with no pilot override, and goes back to v2 itself if that proof fails.
//   fawaterak-reconcile-v2  asks Fawaterak about every PENDING v2 payment through the audited admin reconcile, which grants
//                           only what the provider reports as paid.
// Logs carry statuses, counts and amounts only: a transaction key opens its payment page, so ids stay in the evidence.
import { createCipheriv, publicEncrypt, randomBytes, constants } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import { signIn, sleep } from './test-login.mjs';

const RUN_KEY = process.env.GITHUB_RUN_ID || `adhoc-${Date.now()}`;
const ACCOUNT = 'CI';
const PACKAGE = 'pkg_listening_starter';
const PILOT = 'billing.fawaterak_v3_pilot_user_ids';
const VERSION = 'billing.fawaterak_api_version';
const PHASES = new Set((process.env.QA_PHASES || '').split(',').map((s) => s.trim()));
const report = { startedAt: new Date().toISOString(), runKey: RUN_KEY, commit: process.env.GITHUB_SHA, checks: [], data: {} };

function check(name, pass, detail = '') {
  report.checks.push({ name, pass: Boolean(pass), detail });
  console.log(`${pass ? 'PASS' : 'FAIL'}  ${name}${detail ? ` - ${detail}` : ''}`);
  if (!pass) process.exitCode = 1;
}
const brief = (r) => `HTTP ${r.status}${r.json?.code ? ` ${r.json.code}` : ''}`;
const items = (r) => (Array.isArray(r.json) ? r.json : (r.json?.items ?? []));
const isV2 = (id) => /^\d+$/.test(id ?? '');

async function payments(admin, query) {
  const rows = [];
  for (let page = 1; page <= 100; page += 1) {
    const r = await admin('GET', `/v1/admin/billing/payment-transactions?gateway=fawaterak&pageSize=100&page=${page}${query}`);
    if (!r.ok) throw new Error(`payment-transactions ${brief(r)}`);
    rows.push(...items(r));
    if (items(r).length < 100) break;
  }
  return rows;
}

async function webhooks(admin) {
  const r = await admin('GET', '/v1/admin/webhooks?gateway=fawaterak&page=1&pageSize=100');
  if (!r.ok) throw new Error(`webhooks ${brief(r)}`);
  return items(r);
}

async function tunables(admin) {
  const r = await admin('GET', '/v1/admin/tunables');
  if (!r.ok) throw new Error(`tunables ${brief(r)}`);
  return Object.fromEntries(items(r).filter((t) => t.key?.startsWith('billing.fawaterak')).map((t) => [t.key, t]));
}

async function inspect(admin) {
  const ping = await admin('POST', '/v1/admin/billing/payment-gateways/fawaterak/ping');
  check('admin ping signs in on v3', ping.json?.reason === 'ok_v3', `${ping.json?.reason ?? brief(ping)} ${ping.json?.environment ?? ''}`);
  report.data.tunables = await tunables(admin);
  for (const [key, t] of Object.entries(report.data.tunables)) {
    console.log(`tunable ${key}: ${key === PILOT ? (t.effectiveValue ? 'set' : 'empty') : t.effectiveValue}`);
  }
  for (const status of ['pending', 'failed', 'voided', 'completed']) {
    const rows = await payments(admin, `&status=${status}`);
    report.data[`payments_${status}`] = rows;
    const v2 = rows.filter((p) => isV2(p.gatewayTransactionId));
    console.log(`fawaterak payments ${status}: ${rows.length} (v2 ${v2.length}, other ${rows.length - v2.length})`);
  }
  const events = await webhooks(admin);
  report.data.webhooks = events;
  const tally = {};
  for (const e of events) {
    const kind = e.gatewayEventId?.startsWith('fawaterak-v3-') ? 'v3' : e.gatewayEventId?.startsWith('fawaterak-verify-') ? 'status-poll' : 'v2';
    const key = `${kind} ${e.verificationStatus}/${e.processingStatus}/${e.normalizedStatus ?? '-'}`;
    tally[key] = (tally[key] ?? 0) + 1;
  }
  console.log(`last ${events.length} fawaterak webhook rows: ${JSON.stringify(tally)}`);
  // Payments refused only because their order was cancelled: since 14 Dec 2026 a settled payment revives the order, so the
  // reconciliation sweep can now grant these. Each needs a look (refunded or granted by hand already?) before that ships.
  const blocked = [];
  for (const status of ['failed', 'dead_letter', 'ignored']) {
    for (let page = 1; page <= 100; page += 1) {
      const r = await admin('GET', `/v1/admin/webhooks?status=${status}&page=${page}&pageSize=100`);
      if (!r.ok) throw new Error(`webhooks ${brief(r)}`);
      blocked.push(...items(r).filter((e) => e.normalizedStatus === 'completed' && /cancel/i.test(e.errorMessage ?? '')));
      if (items(r).length < 100) break;
    }
  }
  report.data.blockedByCancelledOrder = blocked;
  console.log(`paid events blocked by a cancelled order: ${blocked.length} ${JSON.stringify(blocked.reduce((a, e) => ({ ...a, [`${e.gateway}/${e.processingStatus}`]: (a[`${e.gateway}/${e.processingStatus}`] ?? 0) + 1 }), {}))}`);
}

async function checkout(admin, usePilot = true) {
  const learner = await signIn(ACCOUNT);
  const me = await learner('GET', '/v1/me');
  const userId = me.json?.userId;
  if (!userId) throw new Error(`/v1/me ${brief(me)}`);
  report.data.userId = userId;
  const credits = await learner('GET', '/v1/me/ai-package-credits?pageSize=50');
  report.data.creditsBefore = credits.json;

  const before = (await tunables(admin))[PILOT];
  if (!before) throw new Error('the pilot tunable is not deployed yet');
  if (usePilot) {
    const set = await admin('PUT', `/v1/admin/tunables/${PILOT}`, { value: userId });
    if (!set.ok) throw new Error(`set pilot list ${brief(set)}`);
  }
  try {
    if (usePilot) await sleep(30_000); // every API process picks a tunable up within 20 s
    const created = await learner('POST', '/v1/billing/checkout-sessions', {
      productType: 'addon_purchase', quantity: 1, priceId: PACKAGE, gateway: 'fawaterak', idempotencyKey: `fawaterak-v3-live-${RUN_KEY}`,
    });
    report.data.checkout = created.json;
    const c = created.json ?? {};
    check('checkout opened', created.ok, brief(created));
    check('amount is GBP 4', c.totalAmount === 4 && c.currency === 'GBP', `${c.currency} ${c.totalAmount}`);
    check('gateway is fawaterak', c.gateway === 'fawaterak', c.gateway);
    check('it is a v3 transaction (authentication and createTransaction worked)', c.checkoutSessionId && !isV2(c.checkoutSessionId),
      isV2(c.checkoutSessionId) ? 'numeric id: an open v2 checkout was reused; wait 15 minutes and run again' : '');
    if (c.checkoutUrl) console.log(`payment page host: ${new URL(c.checkoutUrl).host}`);
  } finally {
    if (usePilot) {
      const restore = await admin('PUT', `/v1/admin/tunables/${PILOT}`, { value: before.storedValue ?? '' }); // blank = reset
      check('pilot list restored', restore.ok, brief(restore));
    }
  }
}

async function switchToV3(admin) {
  const failed = () => report.checks.filter((c) => !c.pass).length;
  const failedBefore = failed();
  const set = await admin('PUT', `/v1/admin/tunables/${VERSION}`, { value: 'v3' });
  if (!set.ok) throw new Error(`switch to v3 ${brief(set)}`);
  let proven = false;
  try {
    await sleep(30_000);
    const after = await tunables(admin);
    report.data.tunablesAfterSwitch = after;
    check('version is v3 for everyone', after[VERSION]?.effectiveValue === 'v3', after[VERSION]?.effectiveValue);
    check('no pilot override in force', !after[PILOT]?.effectiveValue);
    await checkout(admin, false);
    proven = failed() === failedBefore;
  } finally {
    if (!proven) {
      const back = await admin('PUT', `/v1/admin/tunables/${VERSION}`, { value: 'v2' });
      check('rolled back to v2', back.ok, brief(back));
    }
  }
}

async function verify(admin) {
  const learner = await signIn(ACCOUNT);
  const userId = (await learner('GET', '/v1/me')).json?.userId;
  const rows = await payments(admin, `&search=${encodeURIComponent(userId)}`);
  const payment = rows.filter((p) => p.learnerUserId === userId && !isV2(p.gatewayTransactionId) && p.productId?.includes(PACKAGE))
    .sort((a, b) => String(b.createdAt).localeCompare(String(a.createdAt)))[0];
  report.data.payments = rows;
  if (!payment) { check('v3 payment row for the QA learner', false, 'none found'); return; }
  report.data.payment = payment;

  // Webhook rows are read before anything that could itself fulfil the order (the learner status poll below).
  const events = (await webhooks(admin)).filter((e) => e.gatewayTransactionId === payment.gatewayTransactionId);
  report.data.webhooks = events;
  for (const e of events) console.log(`  webhook ${e.eventType} ${e.verificationStatus}/${e.processingStatus}/${e.normalizedStatus}${e.errorMessage ? ' with an error' : ''}`);
  // "completed" here means: signature verified, getTransactionData said paid, and amount and currency matched the order.
  check('paid webhook delivered, verified, confirmed with Fawaterak and applied', events.some((e) =>
    /^fawaterak-v3-.+-paid$/.test(e.gatewayEventId) && e.verificationStatus === 'verified'
    && e.processingStatus === 'completed' && e.normalizedStatus === 'completed'));
  check('payment completed at GBP 4', payment.status === 'completed' && payment.amount === 4 && payment.currency === 'GBP',
    `${payment.status} ${payment.currency} ${payment.amount}`);

  const evidence = await admin('GET', `/v1/admin/billing/invoices/inv-${payment.quoteId}/evidence`);
  report.data.invoiceEvidence = evidence.json;
  const item = evidence.json?.subscriptionItems?.find((s) => s.itemCode === PACKAGE && s.quoteId === payment.quoteId);
  check('package activated on the subscription', item?.status === 'active', item ? item.status : brief(evidence));

  const credits = await learner('GET', '/v1/me/ai-package-credits?pageSize=50');
  report.data.creditsAfter = credits.json;
  const granted = (credits.json?.transactions ?? []).filter((t) => JSON.stringify(t).includes(payment.quoteId));
  check('listening credits allocated once', granted.length === 1 && granted[0].listeningTestsDelta > 0,
    `${granted.length} row(s), listening tests ${granted.map((t) => t.listeningTestsDelta).join(',') || '0'}`);

  const status = await learner('GET', `/v1/billing/payment-status?quoteId=${encodeURIComponent(payment.quoteId)}`);
  report.data.paymentStatus = status.json;
  check('learner return page shows it paid', status.json?.status === 'completed', status.json?.status ?? brief(status));
}

async function reconcileV2(admin) {
  const open = (await payments(admin, '&status=pending')).filter((p) => isV2(p.gatewayTransactionId));
  console.log(`pending v2 payments to reconcile: ${open.length}`);
  report.data.reconcile = [];
  const tally = {};
  for (const p of open) {
    const r = await admin('POST', `/v1/admin/billing/gateways/fawaterak/payments/${p.gatewayTransactionId}/reconcile`);
    report.data.reconcile.push({ payment: p, status: r.status, result: r.json });
    const key = r.ok ? String(r.json?.outcome).split(' ')[0] : brief(r); // the rest of an outcome can name an id
    tally[key] = (tally[key] ?? 0) + 1;
    await sleep(8_000); // a faster pass on 14 Dec 2026 left 45 of 68 unanswered, which looked like provider throttling
  }
  console.log(`reconcile results: ${JSON.stringify(tally)}`);
}

function save() {
  report.finishedAt = new Date().toISOString();
  const key = randomBytes(32);
  const iv = randomBytes(12);
  const cipher = createCipheriv('aes-256-gcm', key, iv);
  const data = Buffer.concat([cipher.update(JSON.stringify(report), 'utf8'), cipher.final()]);
  const publicKey = Buffer.from(process.env.QA_EVIDENCE_PUBLIC_KEY, 'base64').toString('utf8');
  const wrapped = publicEncrypt({ key: publicKey, padding: constants.RSA_PKCS1_OAEP_PADDING, oaepHash: 'sha256' }, key);
  // The name the workflow uploads.
  writeFileSync('report-30nov-evidence.enc.json', JSON.stringify({ key: wrapped.toString('base64'), iv: iv.toString('base64'), tag: cipher.getAuthTag().toString('base64'), data: data.toString('base64') }));
}

export async function main() {
  const admin = await signIn('ADMIN');
  try {
    if (PHASES.has('fawaterak-inspect')) await inspect(admin);
    if (PHASES.has('fawaterak-checkout')) await checkout(admin);
    if (PHASES.has('fawaterak-verify')) await verify(admin);
    if (PHASES.has('fawaterak-switch')) await switchToV3(admin);
    if (PHASES.has('fawaterak-reconcile-v2')) await reconcileV2(admin);
  } finally {
    save();
  }
}
