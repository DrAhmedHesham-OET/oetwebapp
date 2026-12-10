// Owner-ordered (10 Dec 2026) dry run of the Reading Part A correction package RPA-2026-12-09-v2 against production.
// Manual-dispatch workflow only (reading-correction-dryrun). READ-ONLY: it posts the proposal rows to
// POST /v1/admin/reading/correction-dry-run, which has no apply path. The rows come from the temporary secrets
// QA_RPA_ROWS_1..3 (gzip + base64, deleted after the run). Output: counts, reason codes and question ids only; never
// a stem, key, variant or any learner data.
import { gunzipSync } from 'node:zlib';
import { signIn } from './test-login.mjs';

const parts = [1, 2, 3].map((i) => process.env[`QA_RPA_ROWS_${i}`] ?? '').join('');
if (!parts) throw new Error('QA_RPA_ROWS_* secrets are missing');
const { rows } = JSON.parse(gunzipSync(Buffer.from(parts, 'base64')).toString('utf8'));
console.log(`rows loaded: ${rows.length}`);

const call = await signIn('ADMIN');
const r = await call('POST', '/v1/admin/reading/correction-dry-run', { rows, package_version: 'RPA-2026-12-09-v2' });
if (!r.ok) {
  console.log(`HTTP ${r.status} ${r.json?.code ?? ''}`);
  process.exit(1);
}
const d = r.json;
console.log(`environment=${d.environment} apply_allowed=${d.apply_allowed} applied_writes=${d.applied_writes}`);
console.log('summary', JSON.stringify(d.summary));
console.log('automatic_remarking', JSON.stringify(d.automatic_remarking ?? null));
const hidden = {};
for (const i of d.items) if (i.status === 'hidden_not_verified') { const k = i.reasons.join('+'); hidden[k] = (hidden[k] ?? 0) + 1; }
console.log('sample1 not hidden/unpublished', JSON.stringify(hidden));
// Counts only (no learner data): snapshot coverage of every published Reading paper, open / moved / held attempts.
const safety = await call('GET', '/v1/admin/reading/revision-safety');
console.log('revision-safety', safety.ok ? JSON.stringify(safety.json) : `HTTP ${safety.status}`);
const byPaper = new Map();
for (const i of d.items) {
  if (i.status !== 'blocked') continue;
  const e = byPaper.get(i.paper_id) ?? [];
  e.push(`${i.question_id}:${i.reasons.map((x) => x.split(':')[0]).join('+')}`);
  byPaper.set(i.paper_id, e);
}
console.log(`blocked papers: ${byPaper.size}`);
for (const [p, e] of [...byPaper].slice(0, 80)) console.log(`  ${p} (${e.length}) ${e.slice(0, 3).join(' ')}`);
const fields = {};
for (const i of d.items) if (i.status === 'would_change') for (const f of i.changed_fields) fields[f] = (fields[f] ?? 0) + 1;
console.log('would_change fields', JSON.stringify(fields));
