#!/usr/bin/env node
// Owner-ordered (10 Dec 2026, "Landing Page Payment & Google Tracking Implementation", directive of 9 Dec 2026, sections 02 and 06):
// finds, verifies and repairs landing-page (ads) orders that were PAID but are missing from the admin views, through the audited admin
// API with the stored admin login. It never asks a customer to pay again or upload a receipt, never grants twice, keeps the original
// source and timestamps, and prints order ids, statuses, counts and finding codes only: no names, e-mail addresses, receipts or tokens.
//   QA_PHASE=inspect          read-only: one order's payment, fulfilment, attribution, admin-notification and e-mail state, plus the summary counts.
//   QA_PHASE=verify-provider  asks the payment provider (server to server) whether the order's payment settled; the server grants nothing
//                             unless the provider itself reports it settled, and a second run grants nothing more.
//   QA_PHASE=preview          read-only reconcile of the order (or of every paid landing-page order of the last 120 days with QA_SCOPE=all).
//   QA_PHASE=apply            repairs what the preview listed (admin receipt, Admin Panel notification, an order whose customer registered but
//                             was never activated); QA_RESEND=yes also e-mails the registration link to customers who never received it.
//   QA_QUOTE_ID               the order id (quote-...); required unless QA_SCOPE=all.
import * as api from './writing-prod-qa/api.mjs';

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });

// A failed call's text can carry an address: report the status and code only.
async function patiently(call) {
  for (let attempt = 0; ; attempt += 1) {
    try {
      return await call();
    } catch (error) {
      if (error.status === 429 && attempt < 8) { await sleep(15_000); continue; }
      throw new Error(`admin API HTTP ${error.status ?? '?'} (${error.code ?? 'request_failed'})`);
    }
  }
}

const phase = process.env.QA_PHASE || 'inspect';
const everything = (process.env.QA_SCOPE ?? '').trim() === 'all';
const quoteId = (process.env.QA_QUOTE_ID ?? '').trim();
const resend = (process.env.QA_RESEND ?? '').trim() === 'yes';

function describeRow(row) {
  console.log(`order: ${row.orderId} | source ${row.source} | created ${row.createdAt} | paid ${row.paidAt ?? '-'}`);
  console.log(`payment: ${row.paymentStatus} | fulfilment: ${row.fulfilmentStatus} | account: ${row.accountStatus} | method ${row.method} | amount ${row.amount} ${row.currency}`);
  console.log(`gateway reference: ${row.gatewayReference ?? '-'} | admin receipt: ${row.proofId ? row.proofStatus : 'MISSING'} | admin notified: ${row.adminNotified}`);
  console.log(`registration e-mail: ${row.registrationEmail} | campaign recorded: ${row.attributionStatus} | analytics purchase (ga4/meta/tiktok): ${row.analytics.ga4}/${row.analytics.meta}/${row.analytics.tikTok}`);
  if (row.duplicatePayments > 0) console.log(`duplicate verified payments: ${row.duplicatePayments}`);
}

function describeReport(report) {
  console.log(`${report.applied ? 'applied' : 'preview'}: checked ${report.checked} | with findings ${report.withFindings} | repaired ${report.repaired}`);
  for (const item of report.items) {
    if (item.findings.length === 0 && item.actions.length === 0 && item.errors.length === 0) continue;
    console.log(`${item.orderId} | ${item.paymentStatus} / ${item.fulfilmentStatus} | found: ${item.findings.join(',') || '-'} | done: ${item.actions.join(',') || '-'} | errors: ${item.errors.join(',') || '-'}`);
  }
}

async function main() {
  if (!['inspect', 'verify-provider', 'preview', 'apply'].includes(phase)) throw new Error('QA_PHASE must be inspect, verify-provider, preview or apply: nothing was changed');
  if (!everything && !/^quote-[0-9a-f]{32}$/.test(quoteId)) throw new Error('QA_QUOTE_ID must be an order id (quote-...), or set QA_SCOPE=all: nothing was changed');

  if (phase === 'inspect') {
    if (everything) {
      const summary = await patiently(() => admin.get('/v1/admin/billing/orders-ledger/summary?source=ads_page&scope=paid'));
      console.log(`landing-page orders: ${summary.orders} | paid ${summary.paidOrders} | awaiting registration ${summary.awaitingRegistration} | pending verification ${summary.pendingVerification} | campaign not recorded ${summary.missingAttribution} | duplicate payments ${summary.duplicatePayments}`);
      for (const t of summary.totals) console.log(`totals ${t.currency}: paid orders ${t.paidOrders} | sales ${t.totalSales} | attributed ${t.attributedSales} | not attributed ${t.unattributedSales} | refunds ${t.refunds} | net ${t.netReceipts}`);
      return;
    }
    const detail = await patiently(() => admin.get(`/v1/admin/billing/orders-ledger/${quoteId}`));
    describeRow(detail.row);
    for (const t of detail.transactions) console.log(`payment attempt: ${t.gateway} | ${t.status} | ${t.amount} ${t.currency} | ${t.gatewayTransactionId} | updated ${t.updatedAt}`);
    for (const p of detail.proofs) console.log(`receipt row: ${p.kind} | ${p.status} | ${p.method} | submitted ${p.submittedAt}`);
    for (const e of detail.emails) console.log(`customer e-mail: ${e.code} | ${e.status} | ${e.sentAt ?? e.createdAt}${e.failureReason ? ` | ${e.failureReason}` : ''}`);
    for (const h of detail.timeline) console.log(`history: ${h.at} | ${h.action}${h.detail ? ` | ${h.detail}` : ''}`);
    for (const a of detail.alerts) console.log(`admin alert: ${a.kind} | ${a.channel} | ${a.status} | ${a.createdAt}`);
    return;
  }

  if (phase === 'verify-provider') {
    if (everything) throw new Error('verify-provider checks one order: set QA_QUOTE_ID');
    const detail = await patiently(() => admin.get(`/v1/admin/billing/orders-ledger/${quoteId}`));
    const completed = detail.transactions.filter((t) => t.status === 'completed' && t.gateway !== 'manual');
    if (completed.length === 0) throw new Error('this order has no completed online payment to verify: nothing was changed');
    for (const t of completed) {
      const result = await patiently(() => admin.post(`/v1/admin/billing/gateways/${encodeURIComponent(t.gateway)}/payments/${encodeURIComponent(t.gatewayTransactionId)}/reconcile`, {}));
      console.log(`provider check: ${t.gateway} | ${t.gatewayTransactionId} | ${result.outcome ?? JSON.stringify(result)}`);
    }
    return;
  }

  const body = {
    apply: phase === 'apply',
    resendRegistrationEmails: resend,
    orderIds: everything ? undefined : [quoteId],
    source: everything ? 'ads_page' : undefined,
    sinceDays: 120,
  };
  const report = await patiently(() => admin.post('/v1/admin/billing/orders-ledger/reconcile', body));
  describeReport(report);
  if (phase === 'apply' && !everything) {
    // Read it back: the order must now be visible and consistent, and a second run must find nothing left to do.
    const again = await patiently(() => admin.post('/v1/admin/billing/orders-ledger/reconcile', { ...body, apply: false }));
    const left = again.items.flatMap((item) => item.findings.filter((f) => !f.startsWith('duplicate_payments') && !['registration_email_not_delivered', 'ga4_purchase_failed', 'amount_differs_from_order'].includes(f)));
    const detail = await patiently(() => admin.get(`/v1/admin/billing/orders-ledger/${quoteId}`));
    describeRow(detail.row);
    const ok = left.length === 0 && Boolean(detail.row.proofId) && detail.row.adminNotified;
    console.log(ok ? 'PASS  the order is visible in Admin > Billing > Orders > All orders and Payment proofs, with its Admin Panel notification' : `FAIL  still open: ${left.join(',') || 'receipt or notification'}`);
    if (!ok) process.exit(1);
  }
}

main().catch((error) => { console.error('Landing order reconciliation stopped:', error.message); process.exit(1); });
