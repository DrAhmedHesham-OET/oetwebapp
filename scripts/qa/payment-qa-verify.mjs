#!/usr/bin/env node
// Owner-ordered live evidence for the 2 Dec 2026 payment QA note (read-mostly; manual-dispatch workflow `payment-qa-reject`,
// phase `verify`). It uses the stored TEST accounts only and prints booleans, counts and method keys: no names, no e-mails.
//   1. admin: the two seeded Whop / Fawaterak "manual" methods are switched off (migration 20270321100000);
//   2. learner: the list the manual-receipt form reads holds no automatic gateway;
//   3. learner: opening the same checkout twice answers with ONE open order (quote reuse), and a different package a different one.
// The learner test account may end with one open, unpaid order. Nothing is paid, submitted or approved.
import { signIn, configured } from './test-login.mjs';

const GATEWAY = /whop|fawaterak|stripe|paypal/i;

async function main() {
  if (configured('ADMIN')) {
    const admin = await signIn('ADMIN');
    const res = await admin('GET', '/v1/admin/billing/payment-methods');
    const rows = Array.isArray(res.json) ? res.json : (res.json?.items ?? []);
    console.log(`admin payment methods: HTTP ${res.status}, ${rows.length} rows`);
    for (const m of rows.filter((r) => GATEWAY.test(r.key ?? ''))) console.log(`  automatic-gateway row: key=${m.key} active=${m.isActive}`);
    console.log(`  active automatic-gateway rows: ${rows.filter((r) => GATEWAY.test(r.key ?? '') && r.isActive).length} (expected 0)`);
    console.log(`  active manual rows: ${rows.filter((r) => r.isActive && !GATEWAY.test(r.key ?? '')).length}`);
  } else console.log('admin login not configured: step 1 skipped');

  if (!configured('CI')) { console.log('CI learner login not configured: steps 2-3 skipped'); return; }
  const learner = await signIn('CI');

  const methods = await learner('GET', '/v1/billing/payment-methods');
  const list = Array.isArray(methods.json) ? methods.json : (methods.json?.items ?? []);
  console.log(`learner manual-receipt list: HTTP ${methods.status}, ${list.length} methods, automatic gateways in it: ${list.filter((m) => GATEWAY.test(m.key ?? '')).length} (expected 0)`);

  const plans = await learner('GET', '/v1/billing/plans');
  const candidates = (plans.json?.items ?? []).filter((p) => p.status === 'active' && p.isVisible && p.price?.amount > 0 && !/ultimate/i.test(p.code));
  let first = null;
  let usedPlan = null;
  for (const plan of candidates.slice(0, 8)) {
    const body = { productType: 'plan_purchase', quantity: 1, priceId: plan.code };
    const q = await learner('POST', '/v1/billing/quote', body);
    if (q.ok && q.json?.quoteId) { first = q.json.quoteId; usedPlan = { plan, body }; break; }
  }
  if (!first) { console.log('quote reuse: no plan could be quoted by the test account: step 3 not proven'); return; }
  const again = await learner('POST', '/v1/billing/quote', usedPlan.body);
  const third = await learner('POST', '/v1/billing/quote', usedPlan.body);
  console.log(`quote reuse: same request three times -> ids equal: ${again.json?.quoteId === first && third.json?.quoteId === first}`);
  const other = candidates.find((p) => p.code !== usedPlan.plan.code);
  if (other) {
    const o = await learner('POST', '/v1/billing/quote', { productType: 'plan_purchase', quantity: 1, priceId: other.code });
    console.log(`control: a different package gets its own order: ${Boolean(o.ok && o.json?.quoteId && o.json.quoteId !== first)} (HTTP ${o.status}, code ${o.json?.code ?? 'none'}, same id as the first: ${o.json?.quoteId === first})`);
  }
}

main().catch((error) => { console.error(error.message); process.exit(1); });
