#!/usr/bin/env node
// Owner-ordered one-off (2 Dec 2026, production payment QA note: "REJECT it. DO NOT APPROVE it, as no actual payment was
// made"): rejects the QA test receipt(s) waiting for verification through the audited admin endpoint. It NEVER approves.
//   QA_PHASE=list   -> prints the waiting receipts (id, status, method, amount, whether it is a QA/test account). No names, no e-mails.
//   QA_PHASE=reject -> rejects only the ids in QA_REJECT_IDS, and only when the row is waiting AND is a QA/test account
//                      (name, e-mail or note says qa/test). Anything else is refused and left untouched.
import * as api from './writing-prod-qa/api.mjs';

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
const BASE = '/v1/admin/billing/manual-payments';
const WAITING = ['pending', 'needs_review'];
const REASON = 'QA test receipt. No actual payment was made, so this proof is rejected. Nothing was activated.';

// A failed call's text can carry an id or an address: report the status and code only.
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

const isQa = (row) => /\bqa\b|test|adstest/i.test(`${row.candidateFullName ?? ''} ${row.candidateEmail ?? ''} ${row.adminNotes ?? ''}`);

async function waitingRows() {
  const rows = [];
  for (const status of WAITING) {
    const list = await patiently(() => admin.get(`${BASE}/?status=${status}&page=1&pageSize=200`));
    rows.push(...(list.items ?? []));
  }
  return rows;
}

async function main() {
  const phase = process.env.QA_PHASE || 'list';
  const rows = await waitingRows();
  console.log(`waiting receipts: ${rows.length}`);
  for (const r of rows) {
    console.log(`${r.id} | ${r.status} | ${r.method} | ${r.amountAmount} ${r.currency} | proof=${r.hasProof} | qaAccount=${isQa(r)} | submitted ${r.submittedAt}`);
  }
  if (phase === 'list') {
    // Read-only: the last 3 days across every status, so a receipt in an unexpected status is visible. No names, no e-mails.
    const all = await patiently(() => admin.get(`${BASE}/?page=1&pageSize=200`));
    const since = Date.now() - 3 * 86_400_000;
    const recent = (all.items ?? []).filter((r) => Date.parse(r.submittedAt) >= since);
    console.log(`rows in the last 3 days (all statuses): ${recent.length} of ${all.total}`);
    for (const r of recent) {
      console.log(`${r.id} | ${r.status} | ${r.method} | ${r.amountAmount} ${r.currency} | proof=${r.hasProof} | qaAccount=${isQa(r)} | submitted ${r.submittedAt}`);
    }
  }
  if (phase !== 'reject') return;

  const ids = (process.env.QA_REJECT_IDS ?? '').split(',').map((s) => s.trim()).filter(Boolean);
  if (!ids.length) throw new Error('QA_REJECT_IDS is empty: nothing was changed');
  for (const id of ids) {
    const row = rows.find((r) => r.id === id);
    if (!row) { console.log(`REFUSED ${id}: not a waiting receipt`); continue; }
    if (!isQa(row)) { console.log(`REFUSED ${id}: not marked as a QA or test account`); continue; }
    const done = await patiently(() => admin.post(`${BASE}/${id}/reject`, { notes: REASON }));
    console.log(`REJECTED ${id}: status now ${done.status}`);
  }
  const after = await waitingRows();
  console.log(`waiting receipts after: ${after.length}`);
  for (const r of after) console.log(`${r.id} | ${r.status} | ${r.method} | qaAccount=${isQa(r)}`);
}

main().catch((error) => { console.error(error.message); process.exit(1); });
