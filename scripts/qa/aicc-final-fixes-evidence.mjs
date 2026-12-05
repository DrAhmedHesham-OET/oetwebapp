#!/usr/bin/env node
// Read-only evidence collector for the owner brief "Writing & Speaking Factory - Final fixes and acceptance criteria" (5 Dec 2026, Rev 2).
// Signs in as the stored admin login and, against production:
//   - runs the on-demand admin self-checks (pure functions on the server: they write nothing and call no AI provider);
//   - runs the free, pure letter detector (POST .../writing/assess/detect) on invented fixtures with the expected answer written down first;
//   - reads the tunables, funding (credit grants, credit balance), the Command Centre ledger and its CSV, the agents, assets, card tests,
//     live tests, benchmarks, the audit chain and the existing-answers revalidation report;
//   - downloads the Writing and Speaking PDFs of stored versions (review copies of drafts, clean files of approved versions).
// It never validates, edits, approves, generates, assesses, benchmarks or publishes anything and makes no paid call. The only writes are the audit
// entries the server records for each PDF download. Output: evidence/ (uploaded as an artifact, never printed: Actions logs are public while the
// repository is public). Actor ids in the ledger CSV are replaced before writing. Env: OET_ADMIN_EMAIL, OET_ADMIN_PASSWORD, OET_API_BASE, LEDGER_DAYS.
import { mkdirSync, writeFileSync } from 'node:fs';
import { createHash } from 'node:crypto';

const base = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const aicc = '/v1/admin/ai-command-centre';
const days = Math.max(1, Math.min(365, Number(process.env.LEDGER_DAYS || 60)));
mkdirSync('evidence/pdfs', { recursive: true });
let token = '';

async function signIn() {
  const r = await fetch(`${base}/v1/auth/sign-in`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web' },
    body: JSON.stringify({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD, rememberMe: false }),
    signal: AbortSignal.timeout(30000),
  });
  const body = await r.json().catch(() => ({}));
  if (!r.ok || !body.accessToken) throw new Error(`Admin sign-in failed: HTTP ${r.status}`);
  token = body.accessToken;
}

async function call(path, { method = 'GET', body, raw = false } = {}) {
  const startedAt = new Date().toISOString();
  try {
    const r = await fetch(`${base}${path}`, {
      method,
      headers: { Authorization: `Bearer ${token}`, ...(body ? { 'Content-Type': 'application/json' } : {}) },
      body: body ? JSON.stringify(body) : undefined,
      signal: AbortSignal.timeout(120000),
    });
    if (raw && r.ok) return { ok: true, status: r.status, startedAt, headers: Object.fromEntries(r.headers), bytes: Buffer.from(await r.arrayBuffer()) };
    const text = await r.text();
    let data = text;
    try { data = JSON.parse(text); } catch { /* keep text */ }
    return { ok: r.ok, status: r.status, startedAt, data: r.ok ? data : String(text).slice(0, 600) };
  } catch (e) {
    return { ok: false, status: 0, startedAt, data: String(e?.message ?? e).slice(0, 300) };
  }
}

const out = { collectedAt: new Date().toISOString(), base, ledgerDays: days, reads: {}, detector: [], pdfs: [] };
const keep = async (name, path, opts) => { out.reads[name] = { path, method: opts?.method ?? 'GET', ...(await call(path, opts)) }; return out.reads[name]; };

await signIn();
const until = new Date();
const since = new Date(until.getTime() - days * 86400000);
const ymd = (d) => d.toISOString().slice(0, 10);

// 1. Release identity as the live API reports it.
out.reads.healthReady = { path: '/health/ready', ...(await fetch(`${base}/health/ready`).then(async (r) => ({ ok: r.ok, status: r.status, data: await r.text() })).catch((e) => ({ ok: false, status: 0, data: String(e) }))) };
await keep('aiccOverview', `${aicc}/overview`);

// 2. On-demand self-checks: pure functions on the server, no writes, no provider calls.
await keep('selfCheckAicc', `${aicc}/self-check`, { method: 'POST' });
await keep('selfCheckKnowledge', `${aicc}/knowledge/self-check`, { method: 'POST' });
await keep('selfCheckFoundations', `${aicc}/foundations/self-check`, { method: 'POST' });
await keep('selfCheckQaLab', `${aicc}/qa/self-check`, { method: 'POST' });
await keep('speakingExposureCheck', `${aicc}/speaking/exposure-check`, { method: 'POST' });
await keep('writingValidatorSelfCheck', '/v1/admin/writing/validator-self-check', { method: 'POST' });
await keep('speakingScoringAlignmentSelfCheck', '/v1/admin/speaking/scoring-alignment/self-check', { method: 'POST' });

// 3. W-04 on the live detector (free and pure). The expected profession is written down before the call.
const fixtures = [
  { id: 'DET-01', label: 'Unsigned physiotherapy letter, last sentence names the GP', expect: 'Physiotherapy',
    letter: 'Dear Dr Reed,\nRe: Mr Tom Hart\nI am writing about Mr Hart, who has completed six sessions for his left knee. His range of movement has improved to 110 degrees of flexion and he now follows a home exercise programme.\nHe walks without a limp.\nIf you have any questions, please contact the GP.' },
  { id: 'DET-02', label: 'Sign-off "Dr A Khan, Pharmacist"', expect: 'Pharmacy',
    letter: "Dear Dr Reed,\nRe: Mrs Ann Lowe\nI reviewed Mrs Lowe's medicines today and found two products that both contain paracetamol. I have advised her to stop one of them.\nPlease review her pain relief at her next appointment.\nYours sincerely,\nDr A Khan, Pharmacist" },
  { id: 'DET-03', label: 'Handwritten sign-off cut short to "Physio"', expect: 'Physiotherapy',
    letter: 'Dear Dr Reed,\nRe: Mr Tom Hart\nThank you for seeing Mr Hart, whose knee pain has not settled after six weeks of treatment.\nYours sincerely,\nJ Patel\nPhysio' },
  { id: 'DET-04', label: 'Pharmacist writing to a GP (task names the writer)', expect: 'Pharmacy',
    task: 'You are a pharmacist at a community pharmacy. Your patient, Mrs Ann Lowe, has asked for advice. Write a letter to her GP, Dr Reed, about her medicines.',
    notes: 'Mrs Ann Lowe, 71\nTakes two paracetamol products',
    letter: 'Dear Dr Reed,\nRe: Mrs Ann Lowe\nMrs Lowe takes two products that both contain paracetamol. Please contact the GP practice nurse if a dose check is needed.\nYours sincerely,\nA Khan' },
  { id: 'DET-05', label: 'Physiotherapist writing to a GP (task names the writer)', expect: 'Physiotherapy',
    task: "You are a physiotherapist at a sports injury clinic. Write a letter to the patient's GP, Dr Reed.",
    notes: 'Mr Tom Hart, 34\nLeft knee sprain',
    letter: 'Dear Dr Reed,\nRe: Mr Tom Hart\nMr Hart has finished his treatment. His range of movement is now full, and the GP may review him if pain returns.\nYours sincerely,\nJ Patel' },
  { id: 'DET-06', label: 'GP writing to a pharmacist (reader is not the writer)', expect: 'Medicine',
    task: 'You are a GP at a city practice. Write a letter to the community pharmacist, Ms Shah, about Mr Lee\'s new medication.',
    letter: 'Dear Ms Shah,\nRe: Mr John Lee\nI have started Mr Lee on metformin 500 mg twice daily for newly diagnosed type 2 diabetes mellitus. Please provide him with counselling on his new medication.\nYours sincerely,\nDoctor' },
  { id: 'DET-07', label: 'Nurse discharge letter (task names the writer)', expect: 'Nursing',
    task: 'You are the charge nurse on a surgical ward. Write a letter to the district nurse about Mrs Green\'s wound care after discharge.',
    letter: 'Dear District Nurse,\nRe: Mrs Ella Green\nMrs Green is being discharged today after a right hip replacement. Her wound requires dressing changes every two days.\nYours sincerely,\nCharge Nurse' },
  { id: 'DET-08', label: 'Dentist referral (task names the writer)', expect: 'Dentistry',
    task: 'You are a general dental practitioner. Write a letter to the oral surgeon, Dr Hale, referring Mr Ward.',
    letter: 'Dear Dr Hale,\nRe: Mr Sam Ward\nI am referring Mr Ward for the surgical removal of an impacted lower left third molar.\nYours sincerely,\nDentist' },
  { id: 'DET-09', label: 'No signal of the writer at all (must not default to Medicine)', expect: null,
    letter: 'Dear Mr Reed,\nRe: Ms Ann Lowe\nThank you for seeing Ms Lowe.\nYours sincerely,\nA Khan' },
];
for (const f of fixtures) {
  const r = await call(`${aicc}/writing/assess/detect`, { method: 'POST', body: { taskText: f.task ?? null, caseNotes: f.notes ?? null, letterText: f.letter } });
  const p = r.ok ? r.data?.profession : null;
  const lt = r.ok ? r.data?.letterType : null;
  const actual = p?.value ?? null;
  // DET-09 passes when no profession is named or the confidence is low/none, so the assessment asks instead of defaulting.
  const pass = r.ok && (f.expect === null ? actual === null || ['low', 'none'].includes(String(p?.level).toLowerCase()) : actual === f.expect);
  out.detector.push({ id: f.id, label: f.label, expected: f.expect, actual, confidence: p?.confidence ?? null, level: p?.level ?? null,
    reasons: p?.reasons ?? [], source: p?.source ?? null, letterType: lt ? { code: lt.code, level: lt.level, confidence: lt.confidence } : null,
    httpStatus: r.status, ranAt: r.startedAt, result: pass ? 'PASS' : 'FAIL', error: r.ok ? null : r.data });
}

// 4. Configuration: Command Centre / billing / routing tunables (values only, no secrets are tunables).
const tun = await call('/v1/admin/tunables');
out.reads.tunables = { path: '/v1/admin/tunables', ok: tun.ok, status: tun.status,
  data: tun.ok
    ? (tun.data.items ?? []).filter((t) => /^(aicc\.|ai\.|billing\.ai|aipipeline)/i.test(t.key ?? ''))
      // Who changed a value is personal data: only the value, its default and when it changed are kept.
      .map(({ key, area, label, defaultValue, storedValue, deploymentValue, effectiveValue, min, max, unit, updatedAt }) =>
        ({ key, area, label, defaultValue, storedValue, deploymentValue, effectiveValue, min, max, unit, updatedAt }))
    : tun.data };
await keep('agents', `${aicc}/agents`);
await keep('setupWriting', `${aicc}/setup?factory=writing`);
await keep('setupSpeaking', `${aicc}/setup?factory=speaking`);

// 5. Funding and cost.
await keep('creditGrants', '/v1/admin/ai/pipelines/credit-grants');
await keep('creditBalance', `${aicc}/ops/credit-balance`);
await keep('reconciliationPeriod', `${aicc}/ops/reconciliation/period?from=${ymd(since)}&to=${ymd(until)}`);
for (const g of ['operation', 'provider', 'model', 'funding', 'day']) {
  await keep(`ledger_${g}`, `${aicc}/ledger?groupBy=${g}&since=${since.toISOString()}&until=${until.toISOString()}`);
}
await keep('benchmarks', `${aicc}/ops/benchmarks?take=50`);
await keep('auditVerify', `${aicc}/audit/verify`);
const csv = await call(`${aicc}/ledger/export.csv?from=${since.toISOString()}&to=${until.toISOString()}`, { raw: true });
if (csv.ok) {
  const lines = csv.bytes.toString('utf8').split(/\r?\n/);
  const head = (lines[0] ?? '').split(',');
  const actor = head.indexOf('actor_id');
  // A plain split is enough to find the column; quoted cells with commas only occur after actor_id is located per line from the right.
  const redacted = lines.map((line, i) => {
    if (i === 0 || actor < 0 || !line) return line;
    const cells = splitCsv(line);
    if (cells.length === head.length && cells[actor]) cells[actor] = 'actor-' + createHash('sha256').update(cells[actor]).digest('hex').slice(0, 8);
    return cells.map(quoteCsv).join(',');
  });
  writeFileSync('evidence/aicc-ledger-redacted.csv', redacted.join('\n'));
  out.reads.ledgerCsv = { ok: true, status: csv.status, rows: Math.max(0, lines.filter(Boolean).length - 1), file: 'aicc-ledger-redacted.csv', actorIds: 'replaced by a short hash' };
} else out.reads.ledgerCsv = { ok: false, status: csv.status, data: csv.data };

// 6. Assets, versions and PDFs. Drafts are downloaded as review copies (watermarked); approved/staged/published versions as clean files.
const approvedLike = new Set(['approved', 'staged', 'published']);
async function versionPdfs(skill, asset, versionId, status) {
  const clean = approvedLike.has(String(status).toLowerCase());
  const kinds = skill === 'writing' ? ['case-notes', 'model-answer', 'pack', 'review-pack'] : ['candidate', 'interlocutor', 'persona'];
  for (const kind of kinds) {
    const reviewCopy = !clean || kind === 'review-pack';
    const path = `${aicc}/${skill}/versions/${versionId}/pdf?kind=${kind}${reviewCopy ? '&reviewCopy=true' : ''}`;
    const r = await call(path, { raw: true });
    const file = `pdfs/${skill}-${String(asset.title ?? asset.id).replace(/[^A-Za-z0-9]+/g, '-').slice(0, 40)}-${versionId.slice(0, 8)}-${kind}${reviewCopy ? '-review' : ''}.pdf`;
    if (r.ok) writeFileSync(`evidence/${file}`, r.bytes);
    out.pdfs.push({ skill, assetId: asset.id, title: asset.title, versionId, status, kind, reviewCopy, ok: r.ok, httpStatus: r.status,
      file: r.ok ? file : null, bytes: r.ok ? r.bytes.length : 0, sha256: r.ok ? createHash('sha256').update(r.bytes).digest('hex') : null,
      contentDisposition: r.ok ? r.headers['content-disposition'] ?? null : null, error: r.ok ? null : r.data, ranAt: r.startedAt });
  }
}

for (const skill of ['writing', 'speaking']) {
  const list = await keep(`assets_${skill}`, `${aicc}/assets?skill=${skill}&take=200`);
  const assets = Array.isArray(list.data) ? list.data : (list.data?.items ?? []);
  const picked = [];
  // The Pellow case (W-02 regression) and the insulin-anxiety scenario (S-01/S-02 example) by title, then the newest draft and the newest approved one.
  const byTitle = (re) => assets.find((a) => re.test(a.title ?? ''));
  if (skill === 'writing') { const p = byTitle(/pellow/i); if (p) picked.push(p); }
  if (skill === 'speaking') { const p = byTitle(/insulin/i); if (p) picked.push(p); }
  const newest = [...assets].sort((a, b) => String(b.updatedAt).localeCompare(String(a.updatedAt)));
  const approved = newest.find((a) => approvedLike.has(String(a.currentStatus).toLowerCase()) || a.publishedVersionId);
  const draft = newest.find((a) => !approvedLike.has(String(a.currentStatus).toLowerCase()) && !picked.includes(a));
  for (const a of [approved, draft]) if (a && !picked.includes(a)) picked.push(a);
  out[`picked_${skill}`] = picked.map((a) => ({ id: a.id, title: a.title, status: a.currentStatus, version: a.currentVersionNumber, published: a.publishedVersionId }));

  for (const a of picked) {
    const detail = await keep(`asset_${skill}_${a.id}`, `${aicc}/assets/${a.id}`);
    const versions = detail.data?.versions ?? [];
    const current = versions.find((v) => v.id === a.currentVersionId) ?? versions[versions.length - 1];
    const approvedVersion = versions.filter((v) => approvedLike.has(String(v.status).toLowerCase())).pop();
    for (const v of [current, approvedVersion].filter(Boolean).filter((v, i, all) => all.findIndex((x) => x.id === v.id) === i)) {
      await keep(`version_${v.id}`, `${aicc}/versions/${v.id}`);
      await keep(`approvalStatus_${v.id}`, `${aicc}/versions/${v.id}/approval-status`);
      await keep(`reviews_${v.id}`, `${aicc}/versions/${v.id}/reviews`);
      await keep(`fidelityLast_${v.id}`, `${aicc}/export/${v.id}/fidelity/last`);
      if (skill === 'writing') await keep(`analysis_${v.id}`, `${aicc}/writing/versions/${v.id}/analysis`);
      if (skill === 'speaking') {
        await keep(`spAnalysis_${v.id}`, `${aicc}/speaking/versions/${v.id}/analysis`);
        await keep(`cardTests_${v.id}`, `${aicc}/speaking/versions/${v.id}/card-tests`);
        await keep(`liveTests_${v.id}`, `${aicc}/speaking/versions/${v.id}/live-tests`);
        await keep(`simulations_${v.id}`, `${aicc}/speaking/versions/${v.id}/simulations`);
        await keep(`publishPlan_${v.id}`, `${aicc}/speaking/versions/${v.id}/publish-plan`);
        await keep(`voiceCheck_${v.id}`, `${aicc}/speaking/versions/${v.id}/voice-check`);
      }
      await versionPdfs(skill, a, v.id, v.status);
    }
  }
}

// 7. W-08: the existing Model Answers revalidated with the canonical counter (reads only).
await keep('revalidateExisting', `${aicc}/writing/revalidate-existing?take=500`);
// W-04..W-06: the stored letter assessments (list only: ids, dates, detection, word counts).
await keep('assessList', `${aicc}/writing/assess?take=30`);

writeFileSync('evidence/evidence.json', JSON.stringify(out, null, 2));
const failed = Object.entries(out.reads).filter(([, v]) => !v.ok).map(([k, v]) => `${k}:${v.status}`);
console.log(`Collected ${Object.keys(out.reads).length} reads, ${out.detector.length} detector cases, ${out.pdfs.length} PDFs. Not ok: ${failed.length}`);
console.log(failed.join(' ') || 'none');

function splitCsv(line) {
  const cells = []; let cur = ''; let q = false;
  for (let i = 0; i < line.length; i++) {
    const c = line[i];
    if (q) { if (c === '"' && line[i + 1] === '"') { cur += '"'; i++; } else if (c === '"') q = false; else cur += c; }
    else if (c === '"') q = true; else if (c === ',') { cells.push(cur); cur = ''; } else cur += c;
  }
  cells.push(cur);
  return cells;
}

function quoteCsv(v) {
  const needsQuotes = (/[",\n\r]/).test(v);
  return needsQuotes ? `"${v.replace(/"/g, '""')}"` : v;
}
