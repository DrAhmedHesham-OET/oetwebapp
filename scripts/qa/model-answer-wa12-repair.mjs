#!/usr/bin/env node
// Owner-approved repair of the served Writing Model Answers (Dr Hesham in chat, 2 Dec 2026: "fix them and sign them also on
// my behalf ok -- i am allowing you"). Two house rules of the final audit, applied word for word and nothing else:
//   WA-12 (owner rule W-08): after the Re: line the patient is never named in full again. The full name (with or without its
//         title, middle name optional) becomes the approved form the deployed validator states (adult: title + surname,
//         child: first name). The Re: line is never changed. An untitled Re: line is the house form for a child, so the
//         validator's own fix (the first name) is used; without that fix such a letter is skipped (no_title).
//   WA-09 (owner rule W-05): a dose number word before a dose unit becomes digits ("two puffs" -> "2 puffs"). Alcohol units,
//         units of packed cells, a word that starts a sentence and everything else stay as they are.
// Each letter tries both changes, then the name change only, then the dose change only, and keeps the first text the live
// validator passes. Manual dispatch only (.github/workflows/model-answer-repair.yml); never on a trigger.
//   preview: validate + editorial check of every candidate text; writes nothing.
//   apply:   one canary letter first, then the rest one at a time: validate (must pass) -> editorial check (every flag carries
//            the old sign-off's written disposition) -> import -> sign-off on the exact new sha -> approve -> owner sign-off on
//            his behalf -> read back. A failure after the import restores the previous text (when the current validator
//            still passes it) or completes the new one; a letter that is still not served stops the run.
// The letters are exam content: no letter text, name, disposition or note is printed or uploaded. The log and the results
// file carry task codes, counts, reason codes and hashes only.
// The admin API does not return an old sign-off's flag dispositions or recipient human decision, so they come from the
// temporary secret QA_SIGNOFF_CARRY = base64(gzip(JSON array of { id, sha, at, rhd, note, flags: [{ key, disposition }] })),
// read once from the database. An entry counts only when its sha and time match the register's latest sign-off. apply
// refuses to start without it; preview without it reports the letters that would need it.
// QA_INCLUDE_STALE=true (owner chose "Fix and re-sign" in chat on 2 Dec 2026) runs ONLY the letters whose sign-off went stale
// when their case notes were corrected on 1 Dec 2026: same checks, run against the corrected notes, and a fresh sign-off whose
// note says so. A stale letter with nothing to change is never re-signed.
//   QA_PHASE=preview|apply [QA_INCLUDE_STALE=true] node scripts/qa/model-answer-wa12-repair.mjs
import { createHash } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import { gunzipSync } from 'node:zlib';
import * as api from './writing-prod-qa/api.mjs';

const PHASE = String(process.env.QA_PHASE || 'preview').trim();
const APPLY = PHASE === 'apply';
const BASE = '/v1/admin/writing';
const RESULTS_FILE = 'model-answer-repair-results.json';
const REVIEWER_A = 'Claude Opus 5.5 (AI agent): deterministic WA-12/WA-09 wording change, diff checked';
const REVIEWER_B = 'Deployed Writing validator and editorial check (automated)';
const SIGNOFF_NOTE = 'Owner approved in chat 2 Dec 2026';
const OWNER_NOTE = "Signed on Dr Hesham's behalf at his written instruction in chat on 2 Dec 2026 (owner authorisation: 'fix them and sign them also on my behalf')";
const RESTORE_NOTE = 'Previous text restored on 2 Dec 2026 after a failed automated WA-12/WA-09 change';
// WritingModelAnswerSignOffs.Recipients / Functions / SourceEvidenceKinds: the server refuses anything else ("unclear" too).
const RECIPIENTS = new Set(['known_treating_doctor', 'new_doctor', 'care_home_or_known_non_gp', 'other']);
const FUNCTIONS = new Set(['discharge_present', 'discharge_completed', 'update', 'referral', 'urgent_referral', 'transfer', 'other']);
const SOURCE_KINDS = new Set(['pdf_text', 'ocr_reading', 'page_image']);
const STALE_ONLY = /^(1|true|yes)$/i.test(String(process.env.QA_INCLUDE_STALE ?? '').trim());
const STALE_NOTE = " | re-signed against the case notes corrected on 1 Dec 2026 (owner chose 'Fix and re-sign' in chat on 2 Dec 2026)";
const PUBLISHABLE = new Set(['owner_signed', 'independently_reviewed', ...(STALE_ONLY ? ['stale'] : [])]);
const noteFor = (letter, note) => (letter.row.state === 'stale' ? note + STALE_NOTE : note);
// QA_ONLY=code,code,... limits the run to those task codes or scenario ids (owner "Yes, fix the 16", 2 Dec 2026).
const ONLY = new Set(String(process.env.QA_ONLY ?? '').split(',').map((s) => s.trim()).filter(Boolean));
// QA_EXTRA_EDITS = base64(JSON { "<code or scenario id>": [["exact phrase", "replacement"], ...] }), a temporary secret: wording
// the owner chose in chat for a letter whose name change alone leaves the body below 180 words (WR-0131, 2 Dec 2026). Each
// phrase must occur exactly once in the renamed body, or the letter is skipped (extra_edit_not_found).
const EXTRA = new Map(Object.entries(process.env.QA_EXTRA_EDITS?.trim()
  ? JSON.parse(Buffer.from(process.env.QA_EXTRA_EDITS.trim(), 'base64').toString('utf8')) : {}));

const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const sha256 = (text) => createHash('sha256').update(text ?? '', 'utf8').digest('hex');
const report = {
  startedAt: new Date().toISOString(),
  runKey: process.env.GITHUB_RUN_ID || 'adhoc-' + Date.now(),
  commit: process.env.GITHUB_SHA ?? null,
  phase: PHASE,
  summary: {},
  letters: [],
};

class Stop extends Error {}

/** A short reason code for a failure. Never an API message: those can quote the letter. */
function failCode(error) {
  let raw;
  if (error?.step) raw = error.detail ? error.step + ':' + error.detail : error.step;
  else if (error?.status) raw = 'http_' + error.status + '_' + String(error.code ?? 'error');
  else raw = String(error?.name || 'error');
  return raw.replace(/[^\w.:+-]/g, '_').slice(0, 120);
}
const stepError = (step, detail) => Object.assign(new Error(step), { step, detail: detail == null ? null : String(detail) });

/** Retries a read (or a pure check) on a network error, a rate limit or a server error. Never used for a write. */
async function retry(run) {
  for (let attempt = 0; ; attempt += 1) {
    try {
      return await run();
    } catch (error) {
      const transient = !error?.status || error.status === 429 || error.status >= 500;
      if (!transient || attempt >= 4) throw error;
      await sleep(5_000 * (attempt + 1));
    }
  }
}

// ───────────────────────── admin API (WritingTaskModelAnswerAdminEndpoints.cs) ─────────────────────────
const answerPath = (id) => BASE + '/tasks/' + id + '/model-answer';
const register = () => retry(() => admin.get(BASE + '/model-answers/register'));
const getAnswer = (id) => retry(() => admin.get(answerPath(id)));
const getEditorial = (id) => retry(() => admin.get(answerPath(id) + '/editorial'));
const validate = (id, letterText) => retry(() => admin.post(answerPath(id) + '/validate', { letterText, includeSemantic: false }));
async function editorialCheck(id, letterText) {
  const result = await retry(() => admin.post(answerPath(id) + '/editorial-check', { letterText }));
  return result?.flags ?? [];
}

// ───────────────────────── the letter (WritingRuleEngine.ParseLetter / ResolvePatientName) ─────────────────────────
const DOB_LINE = /^\s*(?:DOB|D\.\s?O\.\s?B\.?|Date\s+of\s+birth)\b/i;

/** head = everything up to the Re: / DOB / Dear lines, body = up to "Yours ...", tail = the sign-off. */
function letterParts(text) {
  const lines = text.split('\n');
  const find = (pattern) => lines.findIndex((line) => pattern.test(line));
  const salutation = find(/^\s*Dear\b/i);
  const reIndex = find(/^\s*Re\s*:/i);
  const closing = find(/^\s*Yours\s+(?:sincerely|faithfully)\b/i);
  if (salutation < 0 || reIndex < 0 || closing < 0) return null;
  const dob = reIndex + 1 < lines.length && DOB_LINE.test(lines[reIndex + 1]);
  const start = Math.max(dob ? reIndex + 1 : reIndex, salutation) + 1;
  if (closing <= start) return null;
  return {
    head: lines.slice(0, start).join('\n'),
    body: lines.slice(start, closing).join('\n'),
    tail: lines.slice(closing).join('\n'),
    reLine: dob ? lines[reIndex] + ' ' + lines[reIndex + 1] : lines[reIndex],
  };
}

const NAME_TOKEN = "[A-Z][a-zA-Z'’\\-]+";
// Anchored to the start of the Re: line, so a doctor named later on the line ("referred by Dr ...") is never taken for the patient.
const TITLED_RE = new RegExp('^\\s*[Rr][Ee]\\s*:\\s*(Mr|Mrs|Ms|Miss|Master|Dr)\\.?\\s+(' + NAME_TOKEN + ')(?:\\s+(' + NAME_TOKEN + '))?(?:\\s+(' + NAME_TOKEN + '))?');
const UNTITLED_RE = new RegExp('^\\s*[Rr][Ee]\\s*:\\s*(' + NAME_TOKEN + ')\\s+(' + NAME_TOKEN + ')(?:\\s+(' + NAME_TOKEN + '))?\\b');
const NON_NAME = new Set(['referral', 'refer', 'medication', 'medications', 'review', 'urgent', 'discharge', 'transfer', 'update',
  'patient', 'letter', 'continuing', 'ongoing', 'follow', 'request', 'assessment', 'care', 'home', 'management', 'plan', 'your',
  'dietary', 'nursing', 'physiotherapy']);
const IDENTIFIERS = new Set(['dob', 'age', 'aged', 'nhs', 'mrn', 'hospital', 'no', 'born', 'date', 'year', 'years', 'yrs']);
const isNonName = (token) => NON_NAME.has(token.toLowerCase());

/** The patient's name tokens from the Re: line, read the way the validator reads them. */
function patientName(reLine) {
  const titled = TITLED_RE.exec(reLine);
  if (titled) {
    const tokens = [titled[2], titled[3], titled[4]].filter(Boolean);
    while (tokens.length > 1 && (isNonName(tokens.at(-1)) || IDENTIFIERS.has(tokens.at(-1).toLowerCase()))) tokens.pop();
    const first = tokens.length > 1 && !isNonName(tokens[0]) ? tokens[0] : null;
    return { title: titled[1], first, middle: first && tokens.length === 3 ? tokens[1] : null, last: tokens.at(-1) };
  }
  const untitled = UNTITLED_RE.exec(reLine);
  if (untitled && !isNonName(untitled[1]) && !isNonName(untitled[2])) {
    // "Re: Sophia Joe Patrick, aged 15": the third name word is the surname (WritingRuleEngine.ResolvePatientName).
    const third = untitled[3] && !isNonName(untitled[3]) && !IDENTIFIERS.has(untitled[3].toLowerCase()) ? untitled[3] : null;
    return third
      ? { title: null, first: untitled[1], middle: untitled[2], last: third }
      : { title: null, first: untitled[1], middle: null, last: untitled[2] };
  }
  return null;
}

const escapeRe = (s) => s.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
/** The full name with or without its title; the middle name is optional. Group 1 = the title used. */
function fullNameRegex(name, exact = false) {
  const middle = name.middle ? '(?:' + escapeRe(name.middle) + '\\s+)?' : '';
  const core = '(?:(Mr|Mrs|Ms|Miss|Master|Dr)\\.?\\s+)?' + escapeRe(name.first) + '\\s+' + middle + escapeRe(name.last);
  return exact ? new RegExp('^' + core + '$') : new RegExp('\\b' + core + '\\b', 'g');
}

/**
 * The approved form: the validator's own WA-12 fix (DetectFullNameRepeated: quote = exactly the repeated full name,
 * fixSuggestion = first name for a child, title + surname for an adult), else derived from the Re: line age.
 */
function approvedForm(name, findings, reLine) {
  const finding = findings.find((f) => f.fixSuggestion && fullNameRegex(name, true).test(f.quote ?? ''));
  let form = finding?.fixSuggestion ?? null;
  if (!form) {
    const aged = /\baged\s+(\d{1,3})\b/i.exec(reLine);
    if (name.title === 'Master' || (aged && Number(aged[1]) < 18)) form = name.first;
    else if (aged && name.title) form = name.title + ' ' + name.last;
  }
  if (!form) return { reason: name.title ? 'name_form_unknown' : 'no_title' };
  if (!/^[A-Z][A-Za-z'’ .-]*$/.test(form) || form.split(/\s+/).length > 2) return { reason: 'name_form_invalid' };
  return { form };
}

function renameInBody(body, name, form) {
  let count = 0;
  let mismatch = false;
  const text = body.replace(fullNameRegex(name), (match, title) => {
    if (title && title !== name.title) mismatch = true;
    count += 1;
    return form;
  });
  return { text, count, mismatch };
}
const DOUBLED_TITLE = /\b(?:Mr|Mrs|Ms|Miss|Master|Dr)\.?\s+(?:Mr|Mrs|Ms|Miss|Master|Dr)\b/g;
const doubledTitles = (text) => (text.match(DOUBLED_TITLE) ?? []).length;

const NUMBER_WORDS = ['one', 'two', 'three', 'four', 'five', 'six', 'seven', 'eight', 'nine', 'ten', 'eleven', 'twelve'];
const NUM = NUMBER_WORDS.join('|');
const DOSE_UNIT = 'tablets?|capsules?|puffs?|drops?|sachets?|patch(?:es)?|sprays?|inhalations?|ampoules?|injections?';
// Lower-case number words only: a capitalised word starts a sentence and stays. "units" is not a dose unit here.
const DOSE_RE = new RegExp('\\b(?:(' + NUM + ')(\\s*(?:to|or|-|–)\\s*))?(' + NUM + ')(\\s+)(' + DOSE_UNIT + ')\\b', 'g');
const SENTENCE_START = /(?:^|[.!?]["'’”)]?\s+|\n\s*)$/;
const CAPITAL_RANGE_BEFORE = /\b(?:One|Two|Three|Four|Five|Six|Seven|Eight|Nine|Ten|Eleven|Twelve)\s*(?:to|or|-|–)\s*$/;
const DROP_NOT_DOSE = /^\s+(?:in|of)\s+(?:(?:her|his|the|their)\s+)?(?:blood|BP|pressure|weight|saturation|oxygen|haemoglobin|level)/i;
const PATCH_NOT_DOSE = /^\s+of\s+(?:[a-z]+\s+)?(?:eczema|redness|skin|psoriasis|dermatitis|rash|erythema|bruising|hair|alopecia|dryness|scaling)/i;
const digitOf = (word) => String(NUMBER_WORDS.indexOf(word) + 1);

function dosesInBody(body) {
  let count = 0;
  const text = body.replace(DOSE_RE, (match, first, separator, second, space, unit, offset) => {
    const before = body.slice(Math.max(0, offset - 40), offset);
    const after = body.slice(offset + match.length, offset + match.length + 80);
    if (before.endsWith('-') || SENTENCE_START.test(before) || CAPITAL_RANGE_BEFORE.test(before)) return match;
    if (unit.startsWith('drop') && DROP_NOT_DOSE.test(after)) return match;
    if (unit.startsWith('patch') && PATCH_NOT_DOSE.test(after)) return match;
    count += first ? 2 : 1;
    return (first ? digitOf(first) + separator : '') + digitOf(second) + space + unit;
  });
  return { text, count };
}

/** The candidate texts in the order they are tried: both changes, the name only, the dose only. */
function candidatesFor(text, originalFindings, extra = []) {
  const parts = letterParts(text);
  if (!parts) return { error: 'letter_structure_unknown', list: [] };
  const rebuild = (body) => [parts.head, body, parts.tail].join('\n');
  const name = { body: null, count: 0, reason: null };
  const patient = patientName(parts.reLine);
  if (patient?.first && fullNameRegex(patient).test(parts.body)) {
    const approved = approvedForm(patient, originalFindings, parts.reLine);
    if (approved.reason) name.reason = approved.reason;
    else {
      const renamed = renameInBody(parts.body, patient, approved.form);
      if (renamed.mismatch) name.reason = 'title_mismatch';
      else if (doubledTitles(renamed.text) > doubledTitles(parts.body)) name.reason = 'doubled_title';
      else Object.assign(name, { body: renamed.text, count: renamed.count });
    }
  }
  for (const [from, to] of name.body === null ? [] : extra) {
    if (name.body.split(from).length !== 2) {
      Object.assign(name, { body: null, reason: 'extra_edit_not_found' });
      break;
    }
    name.body = name.body.replace(from, () => to);
  }
  const doses = dosesInBody(parts.body);
  const list = [];
  if (name.body !== null) {
    const both = dosesInBody(name.body);
    const added = extra.length;
    if (both.count) list.push({ kind: 'both', text: rebuild(both.text), names: name.count, doses: both.count, added });
    list.push({ kind: 'name', text: rebuild(name.body), names: name.count, doses: 0, added });
  }
  if (doses.count) list.push({ kind: 'dose', text: rebuild(doses.text), names: 0, doses: doses.count });
  return { list, nameReason: name.reason };
}

function validationReason(result) {
  if (!result) return 'validate_no_answer';
  switch (result.holdReason) {
    case 'model_answer_word_count_out_of_range':
      return (result.bodyWordCount ?? 0) < 180 ? 'body_words_below_min' : 'body_words_above_max';
    case 'model_answer_unmapped_sentence':
      return 'unmapped_sentence';
    case 'model_answer_rule_violations':
      return 'finding_' + [...new Set((result.deterministicFindings ?? []).map((f) => f.ruleId))].join('+');
    default:
      return result.holdReason || 'not_passed';
  }
}

// ───────────────────────── the previous sign-off (WritingModelAnswerSignOffs.Refusals) ─────────────────────────
function defectsOf(row) {
  try {
    const list = JSON.parse(row.defectsJson || '[]');
    return Array.isArray(list) ? list : null;
  } catch {
    return null;
  }
}

/** Why the previous sign-off cannot be copied onto a new text, or null. */
function rowProblem(row) {
  if (!row.answerSha256) return 'no_answer_sha';
  if (row.decision !== 'approved') return 'previous_signoff_not_approved';
  if (!PUBLISHABLE.has(row.state)) return 'state_' + row.state;
  if (row.exceptionRef) return 'previous_signoff_exception_open';
  if (!RECIPIENTS.has(row.recipientRelationship)) return 'previous_recipient_unusable';
  if (!FUNCTIONS.has(row.functionalType)) return 'previous_function_unusable';
  if (!SOURCE_KINDS.has(row.sourceEvidence)) return 'previous_source_evidence_unusable';
  const required = [row.recipientEvidence, row.functionEvidence, row.sourceComparison, row.reviewerA, row.reviewerB];
  if (!required.every((v) => typeof v === 'string' && v.trim())) return 'previous_signoff_incomplete';
  if (defectsOf(row) === null) return 'previous_defects_unreadable';
  return null;
}

/** Microseconds since the epoch of an ISO time with any number of fractional digits (NaN when unreadable). */
function instant(value) {
  const match = /^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d+))?(Z|[+-]\d\d:\d\d)$/.exec(String(value ?? ''));
  if (!match) return Number.NaN;
  return Date.parse(match[1] + match[3]) * 1000 + Number((match[2] ?? '').padEnd(6, '0').slice(0, 6));
}

function loadCarry() {
  const raw = process.env.QA_SIGNOFF_CARRY;
  if (!raw || !raw.trim()) return null;
  const rows = JSON.parse(gunzipSync(Buffer.from(raw.trim(), 'base64')).toString('utf8'));
  const byId = new Map();
  for (const entry of rows ?? []) {
    const flags = {};
    for (const flag of entry.flags ?? []) if (flag?.key && flag.disposition) flags[flag.key] = flag.disposition;
    byId.set(entry.id, { sha: entry.sha, at: entry.at, rhd: entry.rhd ?? null, note: entry.note ?? null, flags });
  }
  return byId;
}

/** The carried copy of the register row's latest sign-off, only when it is that very sign-off. */
function carryFor(carry, row) {
  const entry = carry?.get(row.scenarioId);
  if (!entry || entry.sha !== row.answerSha256) return null;
  const at = instant(entry.at);
  return Number.isFinite(at) && at === instant(row.recordedAt) ? entry : null;
}

/** Every flag on the text needs the old written disposition for the same key; an unclear reader needs the old decision. */
function dispositionsFor(carried, flags) {
  const dispositions = {};
  for (const flag of flags) {
    const text = carried?.flags?.[flag.key];
    if (!text) return { reason: carried ? 'new_editorial_flag' : 'no_carried_disposition' };
    dispositions[flag.key] = text;
  }
  if (flags.some((f) => f.code === 'reader_unclear') && !carried?.rhd) return { reason: 'no_carried_human_decision' };
  return { dispositions };
}

function fixSummaryFor(row, candidate) {
  const parts = [];
  if (candidate.names) parts.push('WA-12 (owner rule W-08): the patient\'s full name after the Re: line replaced by the approved name form in ' + candidate.names + ' place(s)');
  if (candidate.doses) parts.push('WA-09 (owner rule W-05): ' + candidate.doses + ' dose number word(s) written as digits');
  if (candidate.added) parts.push(candidate.added + ' wording change(s) the owner chose in chat so the body stays within 180-200 words');
  const added = '2 Dec 2026, owner approved in chat: ' + parts.join('; ');
  return row.fixSummary ? row.fixSummary + ' | ' + added : added;
}

function signOffBody(letter, sha, plan) {
  const row = letter.row;
  return {
    decision: 'approved',
    expectedAnswerSha256: sha,
    recipientRelationship: row.recipientRelationship,
    recipientEvidence: row.recipientEvidence,
    recipientHumanDecision: letter.carry?.rhd ?? null,
    functionalType: row.functionalType,
    functionEvidence: row.functionEvidence,
    sourceEvidence: row.sourceEvidence,
    sourceComparison: row.sourceComparison,
    defects: letter.defects,
    fixSummary: plan.fixSummary,
    flagDispositions: plan.dispositions,
    reviewerA: plan.reviewerA,
    reviewerB: plan.reviewerB,
    semanticReview: row.semanticReview ?? null,
    exceptionRef: row.exceptionRef ?? null,
    note: plan.note,
  };
}

// ───────────────────────── one letter ─────────────────────────
function setOutcome(letter, outcome, reason = null) {
  letter.record.outcome = outcome;
  if (reason) letter.record.reason = reason;
  return null;
}

function logLetter(record) {
  const detail = record.kind ? record.kind + ' (names ' + record.names + ', doses ' + record.doses + ')' : record.reason ?? '';
  console.log(String(record.outcome ?? 'stopped').padEnd(13) + ' ' + record.code + ' ' + detail);
}

async function evaluate(letter, candidate) {
  const validation = await validate(letter.id, candidate.text);
  if (!validation?.passed) return { reason: validationReason(validation) };
  const flags = await editorialCheck(letter.id, candidate.text);
  return dispositionsFor(letter.carry, flags);
}

async function prepare(letter, carry) {
  const { row, record } = letter;
  const problem = rowProblem(row);
  if (problem) return setOutcome(letter, 'skipped', problem);
  letter.defects = defectsOf(row);
  letter.carry = carryFor(carry, row);
  if (carry && !letter.carry) return setOutcome(letter, 'skipped', 'carried_signoff_missing_or_changed');

  const answer = await getAnswer(letter.id);
  const text = answer?.modelAnswerText ?? '';
  if (sha256(text) !== row.answerSha256) return setOutcome(letter, 'skipped', 'text_changed_since_register');
  letter.text = text;

  const original = await validate(letter.id, text);
  record.originalPassed = Boolean(original?.passed);
  if (!original?.passed) record.originalReason = validationReason(original);
  const restore = original?.passed ? dispositionsFor(letter.carry, original.editorial ?? []) : {};
  letter.restorePlan = restore.dispositions
    ? {
      dispositions: restore.dispositions,
      fixSummary: row.fixSummary ?? null,
      reviewerA: row.reviewerA,
      reviewerB: row.reviewerB,
      note: noteFor(letter, letter.carry?.note ? letter.carry.note + ' | ' + RESTORE_NOTE : RESTORE_NOTE),
    }
    : null;
  record.restorable = Boolean(letter.restorePlan);

  const extra = EXTRA.get(row.code) ?? EXTRA.get(row.scenarioId) ?? [];
  const { list, nameReason, error } = candidatesFor(text, original?.deterministicFindings ?? [], extra);
  if (error) return setOutcome(letter, 'skipped', error);
  if (nameReason) record.nameReason = nameReason;
  if (!list.length) return nameReason ? setOutcome(letter, 'skipped', nameReason) : setOutcome(letter, 'unchanged');

  const tried = [];
  for (const candidate of list) {
    const verdict = await evaluate(letter, candidate);
    if (verdict.dispositions) {
      letter.choice = candidate;
      letter.newSha = sha256(candidate.text);
      letter.plan = {
        dispositions: verdict.dispositions,
        fixSummary: fixSummaryFor(row, candidate),
        reviewerA: REVIEWER_A,
        reviewerB: REVIEWER_B,
        note: noteFor(letter, SIGNOFF_NOTE),
      };
      Object.assign(record, { kind: candidate.kind, names: candidate.names, doses: candidate.doses, added: candidate.added, candidateSha: letter.newSha });
      if (tried.length) record.tried = tried;
      return null;
    }
    tried.push(candidate.kind + ':' + verdict.reason);
  }
  record.tried = tried;
  return setOutcome(letter, 'skipped', nameReason ?? tried[0].slice(tried[0].indexOf(':') + 1));
}

/** Served, candidate-visible, owner-signed, and (when given) exactly this text. */
async function confirm(letter, text) {
  const answer = await getAnswer(letter.id);
  const view = await getEditorial(letter.id);
  if (!answer?.isCandidateVisible || answer.verificationStatus !== 'verified_published') return { ok: false, reason: 'not_served' };
  if (text !== undefined && answer.modelAnswerText !== text) return { ok: false, reason: 'text_differs' };
  if (view?.answerSha256 !== sha256(answer.modelAnswerText)) return { ok: false, reason: 'sha_differs' };
  if (view.state !== 'owner_signed') return { ok: false, reason: 'state_' + view.state, sha: view.answerSha256 };
  return { ok: true, sha: view.answerSha256 };
}

/** import -> sign-off on the exact stored sha -> approve -> owner sign-off -> read back. Throws a step code on any failure. */
async function publish(letter, text, plan) {
  const id = letter.id;
  const imported =await admin.post(answerPath(id) + '/import', { letterText: text, includeSemantic: false });
  if (imported?.status !== 'Ready') throw stepError('import_held', imported?.holdReason);
  if (imported.modelAnswerText !== text) throw stepError('import_text_differs');
  const view = await getEditorial(id);
  if (view?.answerSha256 !== sha256(text)) throw stepError('stored_sha_differs');
  const signed = await admin.post(answerPath(id) + '/sign-off', signOffBody(letter, view.answerSha256, plan));
  if (signed?.state !== 'independently_reviewed') throw stepError('signoff_state', signed?.state);
  const approved = await admin.post(answerPath(id) + '/approve', {});
  if (!approved?.isCandidateVisible) throw stepError('approve_not_visible');
  const owner = await admin.post(BASE + '/model-answers/owner-sign-off', { scenarioIds: [id], note: noteFor(letter, OWNER_NOTE) });
  if (owner?.signed !== 1) throw stepError('owner_signoff', owner?.signed);
  letter.record.ownerSigned = true;
  const check = await confirm(letter, text);
  if (!check.ok) throw stepError('confirm', check.reason);
  return check.sha;
}

/** After a failed change: the previous text when the current validator still passes it, else the new text. */
async function recover(letter) {
  const settled = await confirm(letter).catch(() => ({ ok: false }));
  if (settled.ok) {
    if (settled.sha === letter.newSha) return 'served_new';
    if (settled.sha === letter.row.answerSha256) return 'served_original';
  }
  // A stale letter whose import never happened is still served on its original text: leave it, never re-sign it unchanged.
  if (settled.reason === 'state_stale' && letter.row.state === 'stale' && settled.sha === letter.row.answerSha256) return 'served_original';
  const attempts = [];
  if (letter.restorePlan) attempts.push(['restored_original', () => publish(letter, letter.text, letter.restorePlan)]);
  attempts.push(['rolled_forward', () => publish(letter, letter.choice.text, letter.plan)]);
  for (const [outcome, run] of attempts) {
    try {
      await run();
      return outcome;
    } catch (error) {
      letter.recovery.push(outcome + ':' + failCode(error));
    }
  }
  return null;
}

async function verifyCanary(letter) {
  const now = await register();
  const rows = now.rows ?? [];
  const row = rows.find((r) => r.scenarioId === letter.id);
  const served = rows.filter((r) => r.servedToCandidates).length;
  const answer = await getAnswer(letter.id);
  const ok = Boolean(row?.servedToCandidates && row.isCandidateVisible) && row.servedSha256 === letter.newSha
    && row.state === 'owner_signed' && served === report.summary.servedAtStart && answer?.modelAnswerText === letter.choice.text;
  letter.record.canaryVerified = ok;
  console.log((ok ? 'PASS' : 'FAIL') + '  canary ' + letter.code + ' on the register: served, new sha, owner_signed, '
    + served + '/' + report.summary.servedAtStart + ' served');
  if (!ok) throw new Stop('canary ' + letter.code + ' did not verify on the register');
}

async function applyOne(letter, isCanary) {
  letter.record.canary = isCanary || undefined;
  try {
    await publish(letter, letter.choice.text, letter.plan);
    letter.record.newSha = letter.newSha;
    setOutcome(letter, 'changed');
  } catch (error) {
    letter.record.failure = failCode(error);
    const outcome = await recover(letter);
    if (letter.recovery.length) letter.record.recovery = letter.recovery;
    if (!outcome) {
      setOutcome(letter, 'not_served', letter.record.failure);
      throw new Stop(letter.code + ' is not served after the failed change and the rollback (' + letter.record.failure + ')');
    }
    letter.record.recovered = outcome;
    if (outcome === 'served_new' || outcome === 'rolled_forward') {
      letter.record.newSha = letter.newSha;
      setOutcome(letter, 'changed');
    } else {
      setOutcome(letter, 'rolled_back', 'failed_' + letter.record.failure);
    }
    if (isCanary) throw new Stop('canary ' + letter.code + ' failed (' + letter.record.failure + '), recovered: ' + outcome);
  }
  if (isCanary) await verifyCanary(letter);
}

// ───────────────────────── the run ─────────────────────────
async function run() {
  if (PHASE !== 'preview' && PHASE !== 'apply') throw new Stop('unknown phase ' + PHASE);
  const carry = loadCarry();
  if (APPLY && !carry) throw new Stop('QA_SIGNOFF_CARRY is not available: apply needs the previous sign-offs\' dispositions');
  const start = await register();
  const rows = start.rows ?? [];
  const servedAll = rows.filter((r) => r.servedToCandidates);
  const served = ONLY.size ? servedAll.filter((r) => ONLY.has(r.code) || ONLY.has(r.scenarioId))
    : STALE_ONLY ? servedAll.filter((r) => r.state === 'stale') : servedAll;
  Object.assign(report.summary, {
    validatorVersion: start.validatorVersion ?? null,
    staleOnly: STALE_ONLY,
    servedAtStart: servedAll.length,
    visibleAtStart: rows.filter((r) => r.isCandidateVisible).length,
    carriedSignOffs: carry ? carry.size : 0,
  });
  console.log('phase ' + PHASE + (ONLY.size ? ' (' + ONLY.size + ' named letters' + (STALE_ONLY ? ', stale allowed' : '') + ')' : STALE_ONLY ? ' (stale sign-offs only)' : '') + ': ' + served.length + ' of ' + servedAll.length
    + ' served Model Answers; carried sign-offs: ' + (carry ? carry.size : 'none'));
  served.sort((a, b) => String(a.code ?? a.scenarioId).localeCompare(String(b.code ?? b.scenarioId)));

  let canary = true;
  for (const row of served) {
    const record = { code: row.code ?? row.scenarioId, scenarioId: row.scenarioId, oldSha: row.answerSha256, stateBefore: row.state };
    report.letters.push(record);
    const letter = { id: row.scenarioId, code: record.code, row, record, recovery: [] };
    try {
      try {
        await prepare(letter, carry);
      } catch (error) {
        letter.choice = null;
        setOutcome(letter, 'skipped', 'prepare_' + failCode(error));
      }
      if (letter.choice && !APPLY) setOutcome(letter, 'would_change');
      if (letter.choice && APPLY) {
        await applyOne(letter, canary);
        canary = false;
        await sleep(800);
      }
    } finally {
      logLetter(record);
    }
  }
}

/** The register again: nothing served may be lost, and every changed letter is served on its new sha, owner-signed. */
async function finish() {
  const end = await register();
  const rows = end.rows ?? [];
  const served = rows.filter((r) => r.servedToCandidates);
  const byId = new Map(rows.map((r) => [r.scenarioId, r]));
  const notVerified = report.letters
    .filter((l) => l.outcome === 'changed')
    .filter((l) => {
      const r = byId.get(l.scenarioId);
      return !(r?.servedToCandidates && r.isCandidateVisible && r.servedSha256 === l.newSha && r.state === 'owner_signed');
    })
    .map((l) => l.code);
  Object.assign(report.summary, {
    servedAtEnd: served.length,
    visibleAtEnd: rows.filter((r) => r.isCandidateVisible).length,
    ownerSignedServedAtEnd: served.filter((r) => r.state === 'owner_signed').length,
    changedNotVerified: notVerified,
  });
  const ok = served.length >= report.summary.servedAtStart && notVerified.length === 0;
  console.log((ok ? 'PASS' : 'FAIL') + '  served at start ' + report.summary.servedAtStart + ', at end ' + served.length
    + '; changed letters not verified on the register: ' + notVerified.length + (notVerified.length ? ' [' + notVerified.join(', ') + ']' : ''));
  return ok;
}

function printSummary() {
  const letters = report.letters;
  const label = APPLY ? 'changed' : 'would_change';
  const changed = letters.filter((l) => l.outcome === label);
  const kinds = { both: 0, name: 0, dose: 0 };
  for (const l of changed) kinds[l.kind] += 1;
  const skipped = {};
  for (const l of letters.filter((x) => x.outcome && x.outcome !== label && x.outcome !== 'unchanged')) {
    const key = l.outcome + ' ' + (l.reason ?? '');
    if (!skipped[key]) skipped[key] = [];
    skipped[key].push(l.code);
  }
  const nameKept = {};
  for (const l of changed.filter((x) => x.nameReason)) {
    if (!nameKept[l.nameReason]) nameKept[l.nameReason] = [];
    nameKept[l.nameReason].push(l.code);
  }
  Object.assign(report.summary, {
    [label]: { total: changed.length, ...kinds },
    skipped: Object.fromEntries(Object.entries(skipped).map(([k, v]) => [k, v.length])),
    unchanged: letters.filter((l) => l.outcome === 'unchanged').length,
    ownerSignedThisRun: letters.filter((l) => l.ownerSigned).length,
    originalsPassingValidator: letters.filter((l) => l.originalPassed).length,
  });
  console.log('');
  console.log(label + ': ' + changed.length + ' (both ' + kinds.both + ', name only ' + kinds.name + ', dose only ' + kinds.dose + ')');
  for (const [key, codes] of Object.entries(skipped).sort((a, b) => b[1].length - a[1].length)) {
    console.log('  ' + key + ': ' + codes.length + ' [' + codes.join(', ') + ']');
  }
  for (const [reason, codes] of Object.entries(nameKept)) {
    console.log('  dose changed, name kept (' + reason + '): ' + codes.length + ' [' + codes.join(', ') + ']');
  }
  console.log('unchanged (nothing to change): ' + report.summary.unchanged);
  console.log('owner-signed in this run: ' + report.summary.ownerSignedThisRun);
  console.log('originals the current validator passes: ' + report.summary.originalsPassingValidator + '/' + letters.length);
}

let exitCode = 0;
try {
  await run();
} catch (error) {
  exitCode = 1;
  report.stopped = error instanceof Stop ? error.message : 'error ' + failCode(error);
  console.log('STOP  ' + report.stopped);
}
if (report.summary.servedAtStart !== undefined) {
  try {
    if (!(await finish())) exitCode = 1;
  } catch (error) {
    exitCode = 1;
    report.finishError = failCode(error);
    console.log('FAIL  final register check: ' + report.finishError);
  }
}
printSummary();
report.finishedAt = new Date().toISOString();
writeFileSync(RESULTS_FILE, JSON.stringify(report, null, 2) + '\n');
process.exit(exitCode);
