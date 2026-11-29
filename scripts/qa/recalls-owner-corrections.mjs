// Owner-approved Recall word corrections (29 Nov 2026). Manual workflow dispatch only, through the audited admin
// endpoints. Ten corrections are already applied (renames plus the spelling audit's merges). The two left are words
// whose SPOKEN form changes, so each is renamed only if its audio can be re-recorded; otherwise it is put back, because
// a candidate must hear exactly what they are asked to type. Safe to run again.
import { signIn, sleep } from './test-login.mjs';

const WORDS = [
  {
    id: 'VOC-b651f0a4',
    from: { term: 'Ear glue', definition: 'A general OET vocabulary item used in healthcare communication.', exampleSentence: 'The term ear glue was reviewed as part of OET vocabulary practice.' },
    to: { term: 'Glue ear', definition: 'A build-up of sticky fluid in the middle ear that muffles hearing, common in children.', exampleSentence: 'The term glue ear was reviewed as part of OET vocabulary practice.' },
  },
  {
    id: 'VOC-eb392941',
    from: { term: 'chemical therapy', definition: 'A clinical test, procedure, treatment, or intervention used in healthcare.', exampleSentence: 'The clinician discussed chemical therapy with the patient before proceeding.' },
    to: { term: 'Chemotherapy', definition: 'Treatment with powerful medicines, most often to destroy cancer cells.', exampleSentence: 'The clinician discussed chemotherapy with the patient before proceeding.' },
  },
];

const admin = await signIn('ADMIN');
async function must(method, path, body) {
  const r = await admin(method, path, body);
  if (!r.ok) throw new Error(`${method} ${path} HTTP ${r.status} ${r.json?.code ?? ''} ${r.json?.message ?? ''}`.trim());
  return r.json;
}
const item = (id) => must('GET', `/v1/admin/vocabulary/items/${id}`);
const put = (id, body) => must('PUT', `/v1/admin/vocabulary/items/${id}`, body);

const todo = [];
for (const w of WORDS) {
  const it = await item(w.id);
  // Skipping renamed words keeps a re-run from putting the old spelling over audio that says the new one.
  if (it.term !== w.to.term) todo.push({ ...w, oldAudio: it.audioMediaAssetId });
}
if (!todo.length) {
  console.log('all corrections already applied');
  process.exit(0);
}
for (const w of todo) await put(w.id, w.to);
await must('POST', '/v1/admin/vocabulary/items/audio/generate', { itemIds: todo.map((w) => w.id), forceRegenerate: true });

let pending = todo;
for (let i = 0; i < 18 && pending.length; i++) {
  await sleep(10_000);
  const now = await Promise.all(pending.map((w) => item(w.id)));
  pending = pending.filter((w, n) => !now[n].audioMediaAssetId || now[n].audioMediaAssetId === w.oldAudio);
}
for (const w of pending) await put(w.id, w.from);

for (const w of todo) {
  const it = await item(w.id);
  console.log(`now ${it.term} | ${it.status} | ${pending.includes(w) ? 'put back: audio could not be recorded' : 'renamed with new audio'}`);
}
if (pending.length) process.exit(1);
console.log('all corrections applied');
