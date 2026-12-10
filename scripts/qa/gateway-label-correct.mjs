#!/usr/bin/env node
// Owner order (9 Dec 2026, "Correct the live order's gateway label"; docs/BILLING.md section 19): records ONE order on the gateway
// that confirmed its payment, through the audited admin endpoint. The gateway is read by the server from the stored verified
// payment event; this script cannot type one. It refuses anything but a quote id.
//   QA_PHASE=preview (default) -> prints what would change; writes nothing.
//   QA_PHASE=apply             -> corrects it; prints the result and the order as it reads afterwards.
//   QA_QUOTE_ID                -> the order id (quote-...).
// Prints order, gateway and receipt references only: no names, no e-mail addresses.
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

const show = (label, result) => console.log(`${label}: ${result.outcome} | ${result.fromGateway ?? '-'} -> ${result.toGateway ?? '-'} | ${result.detail}`);

async function main() {
  const phase = process.env.QA_PHASE || 'preview';
  if (phase === 'scan') {
    // Read-only audit of every completed order (owner request 10 Dec 2026): order ids and gateway names only.
    const scan = await patiently(() => admin.get('/v1/admin/billing/orders/gateway-scan'));
    console.log(`scan: ${scan.completedChecked} completed payments checked | correctable ${scan.correctable} | needs review ${scan.needsReview}`);
    for (const r of scan.rows) console.log(`${r.verdict} | ${r.quoteId} | ${r.recordedGateway} -> ${r.confirmingGateway} (${r.reference}) | ${r.detail}`);
    return;
  }
  const quoteId = (process.env.QA_QUOTE_ID ?? '').trim();
  if (!/^quote-[0-9a-f]{32}$/.test(quoteId)) throw new Error('QA_QUOTE_ID must be an order id (quote-...): nothing was changed');
  if (!['preview', 'apply'].includes(phase)) throw new Error('QA_PHASE must be preview or apply: nothing was changed');

  const preview = await patiently(() => admin.post(`/v1/admin/billing/orders/${quoteId}/correct-gateway`, {}));
  show('preview', preview);
  if (phase === 'preview') return;
  if (preview.outcome === 'already_correct') { console.log('PASS  already recorded on the confirming gateway; nothing changed'); return; }
  if (preview.outcome !== 'would_correct') throw new Error(`refused: ${preview.detail}`);

  const applied = await patiently(() => admin.post(`/v1/admin/billing/orders/${quoteId}/correct-gateway?apply=true`, {}));
  show('apply', applied);
  const again = await patiently(() => admin.post(`/v1/admin/billing/orders/${quoteId}/correct-gateway`, {}));
  show('check', again);
  const ok = applied.outcome === 'corrected' && applied.applied === true && again.outcome === 'already_correct';
  console.log(ok ? `PASS  ${applied.fromGateway} -> ${applied.toGateway}; receipts updated: ${applied.receiptsUpdated}` : 'FAIL  unexpected state after the change');
  if (!ok) process.exit(1);
}

main().catch((error) => { console.error('Gateway label correction stopped:', error.message); process.exit(1); });
