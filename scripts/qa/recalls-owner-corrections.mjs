// Owner-approved Recall word corrections (29 Nov 2026), applied once through the audited admin endpoints. Manual
// workflow dispatch only. It renames the listed words, lets the platform's own spelling audit merge the ones that now
// duplicate an existing word (counts added, learner progress and favourites moved), re-records audio where the spoken
// words changed, and stops, restoring the renames, if the audit preview shows anything it was not asked to do.
import { signIn, sleep } from './test-login.mjs';

// [word id, current spelling, corrected spelling, extra]
const CORRECTIONS = [
  ['VOC-b651f0a4', 'Ear glue', 'Glue ear', { audio: true, definition: 'A build-up of sticky fluid in the middle ear that muffles hearing, common in children.' }],
  ['VOC-eb392941', 'chemical therapy', 'Chemotherapy', { audio: true, definition: 'Treatment with powerful medicines, most often to destroy cancer cells.' }],
  ['VOC-443da04d', 'heat burn', 'Heartburn', { into: 'VOC-10159ddc' }],
  ['VOC-b4ee8f23', 'Overactive thyroiditis', 'overactive thyroid', { into: 'VOC-26b99555' }],
  ['VOC-bb1dc6f0', 'Stationary life', 'Sedentary lifestyle', { into: 'VOC-d052097e' }],
  ['VOC-8bc108d7', 'Breathalyzer', 'breathalyser', { into: 'VOC-d4a08c60' }],
  ['VOC-79a48a29', 'Hypesthesia', 'Hypaesthesia', {}],
  ['VOC-fb81063c', 'Placenta previa', 'Placenta praevia', {}],
  ['VOC-0fad8b3b', 'Preeclampsia', 'Pre-eclampsia', {}],
  ['VOC-7209a2ed', 'Savory', 'Savoury', {}],
  ['VOC-7a8d56fb', 'Venipuncture', 'Venepuncture', {}],
  ['VOC-11861784', 'spatial awareness.', 'spatial awareness', {}],
];
const merges = CORRECTIONS.filter(([, , , x]) => x.into);
const ours = new Set(CORRECTIONS.flatMap(([id, , , x]) => (x.into ? [id, x.into] : [id])));

const admin = await signIn('ADMIN');
async function must(method, path, body) {
  const r = await admin(method, path, body);
  if (!r.ok) throw new Error(`${method} ${path} HTTP ${r.status} ${r.json?.code ?? ''} ${r.json?.message ?? ''}`.trim());
  return r.json;
}
const item = (id) => must('GET', `/v1/admin/vocabulary/items/${id}`);
const preview = () => must('POST', '/v1/admin/recalls/canonical-audit/preview', {});
const describe = (report) => {
  for (const m of report.merges) console.log(`  merge "${m.canonicalTerm}" keeps ${m.survivorId} <- ${m.members.map((x) => `${x.termId} "${x.term}" (${x.frequencyBefore})`).join(', ')} => ${m.frequencyAfter}`);
  for (const c of report.changes) console.log(`  change ${c.termId} ${c.field}: ${c.before ?? ''} -> ${c.after ?? ''} (${c.reason})`);
};

// The spelling audit would turn "computer programs" (correct British) into "programmes" in four of the new
// definitions, so those say "applications" instead.
for (const id of ['VOC-2fa631f8', 'VOC-25821414', 'VOC-c29f8416', 'VOC-0db6c9bc']) {
  const { definition } = await item(id);
  const reworded = definition.replace('computer programs and applications', 'computer applications').replace('computer programs', 'computer applications');
  if (reworded !== definition) await must('PUT', `/v1/admin/vocabulary/items/${id}`, { definition: reworded });
}

const before = new Map();
for (const [id, from] of CORRECTIONS) {
  const it = await item(id);
  if (it.term !== from) throw new Error(`${id} is "${it.term}", expected "${from}": nothing was changed`);
  before.set(id, it);
}

const baseline = await preview();
console.log(`baseline: ${baseline.totalMerges} merges, ${baseline.totalChanges} changes pending before this run`);
describe(baseline);
if (baseline.totalMerges || baseline.totalChanges) throw new Error('the spelling audit already has pending changes: nothing was changed');

async function restore() {
  for (const [id, from] of CORRECTIONS) {
    const old = before.get(id);
    await must('PUT', `/v1/admin/vocabulary/items/${id}`, {
      term: from, definition: old.definition ?? '', exampleSentence: old.exampleSentence ?? '', status: old.status,
    });
  }
  console.log('restored every word to how it was');
}

const swap = (text, from, to) => (text ?? '').replace(new RegExp(from.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'gi'), to.toLowerCase());
try {
  for (const [id, from, to, extra] of CORRECTIONS) {
    const old = before.get(id);
    const body = { term: to };
    const example = swap(old.exampleSentence, from.replace(/\.$/, ''), to);
    if (example !== (old.exampleSentence ?? '')) body.exampleSentence = example;
    if (extra.definition) body.definition = extra.definition;
    // The word that is about to be merged steps back to draft so the existing, correctly recorded word survives.
    if (extra.into) body.status = 'draft';
    await must('PUT', `/v1/admin/vocabulary/items/${id}`, body);
    console.log(`renamed "${from}" -> "${to}"`);
  }

  const planned = await preview();
  console.log(`preview: ${planned.totalMerges} merges, ${planned.totalChanges} changes`);
  describe(planned);
  const expected = merges.every(([id, , , x]) => planned.merges.some((m) => m.survivorId === x.into && m.members.length === 2 && m.members.some((y) => y.termId === id)));
  const strangers = planned.changes.filter((c) => !ours.has(c.termId));
  if (planned.totalMerges !== merges.length || !expected || strangers.length) throw new Error('the preview is not exactly the approved corrections');
} catch (error) {
  await restore();
  throw error;
}

const applied = await must('POST', '/v1/admin/recalls/canonical-audit/apply', {});
console.log(`applied: ${JSON.stringify(applied.summary)}`);
console.log(`verification: ${JSON.stringify({ ...applied.verification, approvedForms: undefined })}`);
if (!applied.verification.passed || applied.verification.progressLeftOnMergedRows !== 0) throw new Error('verification failed after apply');

const audio = CORRECTIONS.filter(([, , , x]) => x.audio).map(([id]) => id);
const queued = await must('POST', '/v1/admin/vocabulary/items/audio/generate', { itemIds: audio, forceRegenerate: true });
console.log(`audio queued for ${queued.enqueued} word(s)`);
let pending = audio;
for (let i = 0; i < 40 && pending.length; i++) {
  await sleep(10_000);
  const now = await Promise.all(pending.map(item));
  pending = pending.filter((id, n) => !now[n].audioMediaAssetId || now[n].audioMediaAssetId === before.get(id).audioMediaAssetId);
}
console.log(pending.length ? `FAIL audio still old for ${pending.join(', ')}` : 'audio re-recorded for the changed words');

for (const [id, , to, extra] of CORRECTIONS) {
  const it = await item(extra.into ?? id);
  console.log(`now ${it.term} | ${it.status} | frequency ${it.examFrequencyCount} | sets ${it.recallSetOccurrencesJson}`);
  if (it.term.toLowerCase() !== to.toLowerCase() || it.status !== 'active') throw new Error(`${to} is not live as expected`);
}
if (pending.length) process.exit(1);
console.log('all corrections applied');
