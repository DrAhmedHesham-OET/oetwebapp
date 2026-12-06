#!/usr/bin/env node
// Owner change request "Admin control of OET exam format" (Dr Ahmed Hesham, for Faisal, 5 Dec 2026), restricted appendix: move a
// short list of EXISTING paid Paper-Based accounts to Computer-Based, in place, through the audited admin endpoint
// (POST /v1/admin/users/{id}/access/exam-format, the same one the Change Exam Format button uses). Nothing is created, cancelled,
// re-granted, charged, extended or reactivated; the service itself changes only the saved exam format (and tops up the website
// Listening/Reading exams a Computer-Based learner earns, once).
//
// THE LIST NEVER LIVES IN THE REPOSITORY. The appendix says "do not post this appendix in GitHub, a public ticket or an unrestricted
// channel": the emails come only from the environment variable QA_CONVERT_ACCOUNTS =
//   base64(JSON array of { "email": "...", "profession": "pharmacy" | "physiotherapy" | "radiography" | "veterinary" }) in appendix order,
// supplied by the person running the job, and the log and the results file carry the row NUMBER (appendix order), reason codes and
// counts only: never an email, a name or a learner id.
//
// Per row, every check is repeated at run time (the brief's snapshot may be stale):
//   1. the EXACT registered email (case-insensitive) matches one and only one account, and it is a learner  -> else skipped
//   2. its registered profession is the one the appendix lists                                                  -> else skipped
//   3. it holds a live PAID package (Active, Frozen or freeze-requested, not expired; a trial is not paid)    -> else skipped
//   4. its current format is Paper-Based (already Computer-Based, or none set, is skipped)                      -> else skipped
// An eligible row is converted with expectedCurrentFormat "paper" (a stale view is refused by the server) and then read back:
// effective format, package ids / status / start / end dates, and the credit snapshot's numeric figures are compared with the
// values read just before. No new record is ever created and a mismatch is reported, never retried blindly.
//   QA_PHASE=preview|apply (default preview: reads only, writes nothing)
import { writeFileSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';

const PHASE = String(process.env.QA_PHASE || 'preview').trim();
const APPLY = PHASE === 'apply';
const RESULTS_FILE = 'exam-format-convert-results.json';
const REASON = 'Owner-requested legacy conversion (change request 5 Dec 2026, restricted appendix)';
const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });

/** Registered profession ids vs the appendix wording ("Veterinary Science" is stored as veterinary or veterinary-science). */
const norm = (value) => String(value ?? '').toLowerCase().replace(/[^a-z0-9]/g, '');
const sameProfession = (registered, expected) => {
  const a = norm(registered);
  const b = norm(expected);
  return a !== '' && b !== '' && (a === b || a.startsWith(b) || b.startsWith(a));
};

/** A short reason code for a failure. Never an API message: those can quote a learner. */
function failCode(error) {
  if (error?.status) return ('http_' + error.status + '_' + String(error.code ?? 'error')).replace(/[^\w.:+-]/g, '_').slice(0, 80);
  return String(error?.name || 'error').replace(/[^\w.:+-]/g, '_').slice(0, 80);
}

function parseList() {
  const raw = process.env.QA_CONVERT_ACCOUNTS?.trim();
  if (!raw) throw new Error('QA_CONVERT_ACCOUNTS is not set: the account list is supplied at run time and is never stored in the repository');
  const list = JSON.parse(Buffer.from(raw, 'base64').toString('utf8'));
  if (!Array.isArray(list) || list.length === 0 || list.some((r) => !r?.email || !r?.profession)) {
    throw new Error('QA_CONVERT_ACCOUNTS must be base64 of a non-empty JSON array of { email, profession }');
  }
  return list;
}

/** Numeric leaves of the credit snapshot, keyed by position, so a before/after difference is a count and key names, never a value dump. */
function numericLeaves(value, path = '', out = new Map()) {
  if (typeof value === 'number') out.set(path, value);
  else if (Array.isArray(value)) value.forEach((v, i) => numericLeaves(v, path + '[' + i + ']', out));
  else if (value && typeof value === 'object') for (const [k, v] of Object.entries(value)) numericLeaves(v, path ? path + '.' + k : k, out);
  return out;
}
const leafName = (path) => path.replace(/\[\d+\]/g, '').split('.').pop();

const packageKey = (p) => [p.subscriptionId, p.planCode, p.status, p.startedAt, p.expiresAt].join('|');
const packageSet = (state) => (state?.packages ?? []).map(packageKey).sort().join('\n');

/** A live PAID package, as the candidate directory counts it: Active, Frozen or freeze-requested; a trial is not paid. */
const hasPaidPackage = (state) => (state?.packages ?? []).some((p) => ['Active', 'Frozen', 'FreezeRequested'].includes(p.status));

async function findLearner(email) {
  const wanted = email.trim().toLowerCase();
  const list = await admin.get('/v1/admin/users?status=all&pageSize=50&page=1&search=' + encodeURIComponent(wanted));
  const matches = (list?.items ?? []).filter((u) => String(u.email ?? '').trim().toLowerCase() === wanted);
  if (matches.length === 0) return { code: 'email_not_found' };
  if (matches.length > 1) return { code: 'email_ambiguous' };
  if (String(matches[0].role ?? '').toLowerCase() !== 'learner') return { code: 'not_a_learner' };
  return { id: matches[0].id };
}

async function processRow(row, index) {
  const entry = { row: index + 1, expectedProfession: norm(row.profession), outcome: null, code: null };
  try {
    const found = await findLearner(row.email);
    if (!found.id) return Object.assign(entry, { outcome: 'skipped', code: found.code });

    const before = await admin.get('/v1/admin/users/' + encodeURIComponent(found.id) + '/access/exam-format');
    if (!sameProfession(before.professionId, row.profession)) return Object.assign(entry, { outcome: 'skipped', code: 'profession_mismatch' });
    if (!hasPaidPackage(before)) return Object.assign(entry, { outcome: 'skipped', code: before.packages?.length ? 'not_paid_trial_only' : 'no_live_paid_package' });
    if (before.currentFormat === 'computer') return Object.assign(entry, { outcome: 'skipped', code: 'already_computer_based' });
    if (before.currentFormat !== 'paper') return Object.assign(entry, { outcome: 'skipped', code: 'format_not_paper' });

    const creditsBefore = numericLeaves(await admin.get('/v1/admin/users/' + encodeURIComponent(found.id) + '/ai-credits?pageSize=500'));
    if (!APPLY) return Object.assign(entry, { outcome: 'would_convert', code: null, packages: before.packages.length });

    const result = await admin.post('/v1/admin/users/' + encodeURIComponent(found.id) + '/access/exam-format', {
      targetFormat: 'computer', expectedCurrentFormat: 'paper', reason: REASON,
    });
    const after = await admin.get('/v1/admin/users/' + encodeURIComponent(found.id) + '/access/exam-format');
    const creditsAfter = numericLeaves(await admin.get('/v1/admin/users/' + encodeURIComponent(found.id) + '/ai-credits?pageSize=500'));

    const changed = [...new Set([...creditsBefore.keys(), ...creditsAfter.keys()])].filter((k) => creditsBefore.get(k) !== creditsAfter.get(k));
    const checks = {
      formatIsComputer: after.currentFormat === 'computer',
      packagesAndDatesUnchanged: packageSet(before) === packageSet(after),
      lastChangeAudited: Boolean(after.lastChange?.operator && after.lastChange?.changedAt),
    };
    return Object.assign(entry, {
      outcome: Object.values(checks).every(Boolean) ? 'converted' : 'converted_check_failed',
      code: null,
      checks,
      listeningReadingTopUpFailed: Boolean(result.listeningReadingTopUpFailed),
      // Additive figures only appear here: the Listening/Reading exams a Computer-Based learner earns. Names, never values.
      creditFiguresChanged: changed.length,
      creditFigureNames: [...new Set(changed.map(leafName))].slice(0, 12),
    });
  } catch (error) {
    return Object.assign(entry, { outcome: 'error', code: failCode(error) });
  }
}

const report = { startedAt: new Date().toISOString(), runKey: process.env.GITHUB_RUN_ID || 'adhoc-' + Date.now(), phase: PHASE, summary: {}, rows: [] };
const list = parseList();
for (const [index, row] of list.entries()) {
  const entry = await processRow(row, index);
  report.rows.push(entry);
  console.log(`row ${entry.row}: ${entry.outcome}${entry.code ? ' (' + entry.code + ')' : ''}`);
}

const count = (o) => report.rows.filter((r) => r.outcome === o).length;
report.summary = {
  listed: list.length,
  converted: count('converted'),
  convertedCheckFailed: count('converted_check_failed'),
  wouldConvert: count('would_convert'),
  skipped: count('skipped'),
  errors: count('error'),
  skipReasons: report.rows.filter((r) => r.outcome === 'skipped').reduce((a, r) => ({ ...a, [r.code]: (a[r.code] ?? 0) + 1 }), {}),
};
report.finishedAt = new Date().toISOString();
writeFileSync(RESULTS_FILE, JSON.stringify(report, null, 2));
console.log(JSON.stringify(report.summary));
if (report.summary.errors || report.summary.convertedCheckFailed) process.exitCode = 1;
