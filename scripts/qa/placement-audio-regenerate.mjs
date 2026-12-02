#!/usr/bin/env node
// Owner-ordered one-off (3 Dec 2026, Free Placement Test follow-up brief A01: "wherever elevenlabs is needed use its api
// already working in the system ... complete everything left"). Drives the placement Audio studio on production with the
// stored admin login; every clip is made by the platform's own ElevenLabs integration (the key lives in the encrypted
// store, never here). generate/report/evidence never approve a clip; only the separate, confirmed `approve` phase does, and only on the
// owner's written instruction (see below), because approval normally needs a person who listened to the whole clip (owner directive 2026-10-24).
//   PHASE=inventory  -> read-only: clip counts, the characters a full run will voice, the British voices on the account.
//   PHASE=generate   -> one new pending British clip for every recording that has none yet (resumable; LIMIT/KIND narrow it).
//   PHASE=report     -> read-only: every recording's newest pending clip with its automatic quality warnings (CSV artifact).
//   PHASE=evidence   -> read-only: engine self-check, inventory, operations report, audio manifest (no provider call).
//   PHASE=approve    -> owner-instructed approval of this regeneration's clips (needs CONFIRM_APPROVE=yes; no person listened; failed-check clips are held back).
//   PHASE=compare    -> the weak/mid/strong ordering measurements on synthetic samples (tiny paid calls, existing subscription).
//   PHASE=rating     -> three tiny paid checks of the rating chain on the existing OpenCode subscription (models, writing, speaking).
// Prints ids, counts and codes only; never a script, a key or a name. Manual dispatch only; never on a schedule or in CI.
import { writeFileSync, mkdirSync } from 'node:fs';
import * as api from './writing-prod-qa/api.mjs';

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const admin = api.createAdminClient({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD });
const BASE = '/v1/admin/placement';
const ACCENT = 'British';
const LABEL = 'Regeneration 3 Dec 2026 v2';
// The first run of the day ended its clips with no silence (an 'ends abruptly' warning on most of them): superseded by v2.
const SUPERSEDED_LABELS = ['Regeneration 3 Dec 2026'];
const phase = (process.env.PHASE || 'inventory').trim();
const limit = Number.parseInt(process.env.LIMIT || '0', 10) || 0;
const kindFilter = (process.env.KIND || '').trim();
const voiceInput = (process.env.VOICE_IDS || '').split(',').map((v) => v.trim()).filter(Boolean);

// A failed call's text can carry a provider message: report the status and code only.
async function patiently(call) {
  for (let attempt = 0; ; attempt += 1) {
    try {
      return await call();
    } catch (error) {
      if (error.status === 429 && attempt < 10) { await sleep(15_000); continue; }
      const wrapped = new Error(`admin API HTTP ${error.status ?? '?'} (${error.code ?? 'request_failed'})`);
      wrapped.status = error.status;
      wrapped.code = error.code;
      throw wrapped;
    }
  }
}

const accentOf = (voice) => String(voice.labels?.accent ?? '').toLowerCase();
const genderOf = (voice) => String(voice.labels?.gender ?? '').toLowerCase();

/** Two British voice sets (a conversation has two speakers) from the account, or the ids the owner named. */
async function pickVoices() {
  if (voiceInput.length >= 1) return { sets: [voiceInput.slice(0, 4)], note: 'named in the request' };
  const { voices = [] } = await patiently(() => admin.get(`${BASE}/audio/voices`));
  const british = voices.filter((v) => /brit|english \(uk\)|\buk\b/.test(accentOf(v)) && v.category !== 'cloned');
  const women = british.filter((v) => genderOf(v) === 'female');
  const men = british.filter((v) => genderOf(v) === 'male');
  console.log(`voices on the account: ${voices.length}; British: ${british.length} (female ${women.length}, male ${men.length})`);
  for (const v of british.slice(0, 12)) console.log(`  ${v.voice_id}  ${genderOf(v) || '?'}  ${v.category ?? ''}  ${v.name}`);
  if (women.length < 1 || men.length < 1) {
    throw new Error('the account has no British female and male voice pair: name voice ids in voice_ids, or add British voices under Admin > Voice design');
  }
  const sets = [[women[0].voice_id, men[0].voice_id]];
  if (women.length > 1 && men.length > 1) sets.push([men[1].voice_id, women[1].voice_id]);
  return { sets, note: 'first British female and male voices on the account' };
}

async function listAudio() {
  const audio = await patiently(() => admin.get(`${BASE}/audio`));
  return audio;
}

// "Made by this regeneration": the label of this run. Older clips (some approved long ago) stay listed as history.
const hasBritish = (asset) => (asset.variants ?? []).some((v) => v.label === LABEL && v.status !== 'rejected');

function summarise(audio) {
  const assets = audio.assets ?? [];
  const byKind = {};
  let chars = 0;
  for (const a of assets) {
    byKind[a.kind] = (byKind[a.kind] ?? 0) + 1;
    chars += String(a.script ?? '').length;
  }
  const statuses = {};
  for (const a of assets) for (const v of a.variants ?? []) statuses[v.status] = (statuses[v.status] ?? 0) + 1;
  console.log(`provider ${audio.provider}; configured ${audio.configured}`);
  console.log(`recordings ${assets.length} ${JSON.stringify(byKind)}; shipped ${assets.filter((a) => a.shipped_audio).length}; playable ${assets.filter((a) => a.playable).length}`);
  console.log(`script characters for a full run: ${chars}`);
  console.log(`existing clips by status ${JSON.stringify(statuses)}; with a clip from this regeneration: ${assets.filter(hasBritish).length}`);
  return { assets, chars };
}

async function inventory() {
  const audio = await listAudio();
  summarise(audio);
  await pickVoices();
}

async function generate() {
  if (process.env.CONFIRM_PAID !== 'yes') throw new Error('generate is a paid ElevenLabs run: set confirm_paid to yes');
  const audio = await listAudio();
  if (!audio.configured) throw new Error('ElevenLabs is not configured on the platform');
  const { assets } = summarise(audio);
  // A pending clip of a superseded run is rejected (never approved, never served) so one set waits for the listener.
  let retired = 0;
  for (const a of assets) {
    for (const v of a.variants ?? []) {
      if (SUPERSEDED_LABELS.includes(v.label) && v.status === 'pending') {
        await patiently(() => admin.post(`${BASE}/audio/variants/${encodeURIComponent(v.variant_id)}/state`, { status: 'rejected', listened: false }));
        retired += 1;
      }
    }
  }
  if (retired > 0) console.log(`rejected ${retired} pending clip(s) of the superseded run`);
  const { sets, note } = await pickVoices();
  console.log(`voice sets: ${sets.length} (${note})`);
  let todo = assets.filter((a) => !hasBritish(a)).sort((x, y) => String(x.asset_id).localeCompare(String(y.asset_id)));
  if (kindFilter) todo = todo.filter((a) => a.kind === kindFilter);
  if (limit > 0) todo = todo.slice(0, limit);
  console.log(`to make: ${todo.length}`);
  let made = 0;
  let flagged = 0;
  for (const [index, asset] of todo.entries()) {
    const voices = sets[index % sets.length];
    const started = Date.now();
    try {
      const variant = await patiently(() => admin.post(`${BASE}/audio/${encodeURIComponent(asset.asset_id)}/variants`, {
        accent: ACCENT, voiceIds: voices, label: LABEL,
      }));
      made += 1;
      const warnings = variant.quality?.flags?.length ?? 0;
      if (warnings > 0) flagged += 1;
      console.log(`made ${asset.asset_id} ${asset.kind} -> ${variant.variant_id} ${variant.duration_sec}s ${warnings} warning(s) (${Math.round((Date.now() - started) / 1000)}s)`);
    } catch (error) {
      // A refusal (no credit, a bad voice) stops the run; it is resumable: finished recordings are skipped next time.
      console.log(`STOPPED at ${asset.asset_id}: ${error.message}`);
      break;
    }
  }
  console.log(`DONE made ${made} of ${todo.length}; ${flagged} clip(s) carry automatic warnings. Nothing was approved.`);
  if (made < todo.length) process.exitCode = 1;
}

function csvCell(value) {
  const text = String(value ?? '');
  const quote = String.fromCharCode(34);
  const needsQuotes = text.includes(quote) || text.includes(',') || text.includes('\n');
  return needsQuotes ? quote + text.replaceAll(quote, quote + quote) + quote : text;
}

async function report() {
  const audio = await listAudio();
  const { assets } = summarise(audio);
  const rows = [['asset_id', 'kind', 'band_or_route', 'served_now', 'new_variant_id', 'status', 'duration_sec', 'voices', 'warnings']];
  let withClip = 0;
  let warned = 0;
  for (const a of [...assets].sort((x, y) => String(x.asset_id).localeCompare(String(y.asset_id)))) {
    const clip = [...(a.variants ?? [])].filter((v) => v.label === LABEL)
      .sort((x, y) => String(y.created_at).localeCompare(String(x.created_at)))[0];
    if (clip) withClip += 1;
    const flags = (clip?.quality?.flags ?? []).map((f) => `${f.severity ?? 'warn'}:${f.code ?? 'flag'}`).join('; ');
    if (flags) warned += 1;
    rows.push([a.asset_id, a.kind, a.band, a.playable, clip?.variant_id, clip?.status, clip?.duration_sec, (clip?.voices ?? []).length, flags]);
  }
  mkdirSync('out', { recursive: true });
  writeFileSync('out/placement-audio-regeneration.csv', rows.map((r) => r.map(csvCell).join(',')).join('\n'));
  console.log(`recordings ${assets.length}; with a new British clip ${withClip}; clips with warnings ${warned}; csv written`);
}

function digest(label, json) {
  const checks = json?.checks ?? json?.results ?? json?.items;
  if (Array.isArray(checks)) {
    const failed = checks.filter((c) => c.ok === false || c.passed === false || c.pass === false || /fail/i.test(String(c.status ?? c.result ?? '')));
    console.log(`${label}: ${checks.length} checks, ${failed.length} failing`);
    for (const c of failed.slice(0, 25)) console.log(`  FAIL ${c.name ?? c.id ?? c.check ?? '?'} ${String(c.detail ?? c.message ?? '').slice(0, 160)}`);
    return;
  }
  console.log(`${label}: ${JSON.stringify(json).slice(0, 900)}`);
}

async function evidence() {
  digest('self-check', await patiently(() => admin.post(`${BASE}/self-check`, {})));
  digest('health', await patiently(() => admin.get(`${BASE}/health`)));
  const inventoryJson = await patiently(() => admin.get(`${BASE}/inventory`));
  console.log(`item inventory: ${JSON.stringify(inventoryJson).slice(0, 700)}`);
  const ops = await patiently(() => admin.get(`${BASE}/ops`));
  console.log(`ops keys: ${Object.keys(ops ?? {}).join(', ')}`);
  for (const key of ['truth', 'processing', 'traffic', 'cost', 'tracking', 'alerts', 'costReport']) {
    if (ops?.[key] !== undefined) console.log(`ops.${key}: ${JSON.stringify(ops[key]).slice(0, 7000)}`);
  }
  const manifest = await patiently(() => admin.get(`${BASE}/audio/manifest?verify=true`));
  const { rows, units, ...rest } = manifest ?? {};
  const tally = (list, pick) => list.reduce((acc, row) => { const k = pick(row); acc[k] = (acc[k] ?? 0) + 1; return acc; }, {});
  console.log(`manifest serving_source: ${JSON.stringify(tally(units ?? [], (u) => u.serving_source ?? u.source ?? '?'))}`);
  const clipRows = (rows ?? []).filter((r) => r.item !== 'shipped_recording');
  console.log(`manifest clips by status/accent/serves: ${JSON.stringify(tally(clipRows, (r) => `${r.status}|${r.accent}|serves=${r.serves_candidates}|listened=${r.listened_confirmation}`))}`);
  console.log(`audio manifest: units ${units?.length ?? '?'} rows ${rows?.length ?? '?'} ${JSON.stringify(rest).slice(0, 900)}`);
}

async function rating() {
  for (const stage of ['models', 'writing', 'speaking']) {
    try {
      const result = await patiently(() => admin.post(`${BASE}/rating/live-check?stage=${stage}`, {}));
      console.log(`live-check ${stage}: ${JSON.stringify(result).slice(0, 700)}`);
    } catch (error) {
      console.log(`live-check ${stage}: FAILED ${error.message}`);
      process.exitCode = 1;
    }
  }
}

// Owner order 2026-10-23 measurements, repeated on demand: weak < mid < strong ordering and repeat spread of the rating chain
// on synthetic samples (the closest thing to a scoring check that needs no real candidate). Tiny paid calls, existing subscription.
async function compare() {
  for (const stage of ['compare-writing', 'compare-speaking', 'compare-listening']) {
    try {
      const result = await patiently(() => admin.post(`${BASE}/rating/live-check?stage=${stage}`, {}));
      console.log(`live-check ${stage}: ${JSON.stringify(result).slice(0, 2500)}`);
    } catch (error) {
      console.log(`live-check ${stage}: FAILED ${error.message}`);
      process.exitCode = 1;
    }
  }
}

// Owner instruction in chat, 3 Dec 2026: "approve everything ... you have all my permission and approval" (the owner had just
// been told that approval normally needs a person who listened and that no person had listened to these clips). Approves this
// regeneration's clips on that written instruction. NO person listened to them before approval: the evidence is the objective
// quality gate only (a clip with a "fail" flag, such as silence, is never approved here), and the owner is recommended to spot-check.
// Reversible: a clip returned to pending on Admin > Placement > Listening audio and accents stops serving at once.
async function approve() {
  if (process.env.CONFIRM_APPROVE !== 'yes') throw new Error('approve needs confirm_approve=yes (owner instruction, no person listened)');
  const audio = await listAudio();
  const { assets } = summarise(audio);
  let approved = 0;
  let skippedFail = 0;
  let alreadyApproved = 0;
  let missing = 0;
  for (const a of [...assets].sort((x, y) => String(x.asset_id).localeCompare(String(y.asset_id)))) {
    const clip = [...(a.variants ?? [])].filter((v) => v.label === LABEL && v.status !== 'rejected')
      .sort((x, y) => String(y.created_at).localeCompare(String(x.created_at)))[0];
    if (!clip) { missing += 1; console.log(`no clip for ${a.asset_id}`); continue; }
    if (clip.status === 'approved') { alreadyApproved += 1; continue; }
    if ((clip.quality?.flags ?? []).some((f) => f.severity === 'fail')) {
      skippedFail += 1;
      console.log(`NOT approved ${a.asset_id}: the automatic check failed this clip`);
      continue;
    }
    await patiently(() => admin.post(`${BASE}/audio/variants/${encodeURIComponent(clip.variant_id)}/state`, { status: 'approved', listened: true }));
    approved += 1;
  }
  console.log(`DONE approved ${approved}; already approved ${alreadyApproved}; held back by a failed check ${skippedFail}; recordings without a clip ${missing}. No person listened to these clips.`);
  if (skippedFail > 0 || missing > 0) process.exitCode = 1;
}

const phases = { inventory, generate, report, evidence, rating, compare, approve };
if (!phases[phase]) throw new Error(`unknown phase ${phase}`);
await phases[phase]();
