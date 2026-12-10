// Owner order (10 Dec 2026, "fix all issues found"): "Reading Sample 1" (paper 548393c4ed2448da8fca41fcdb7e853c, 20
// questions, hidden from candidates) is status Published, which package RPA-2026-12-09-v2 forbids for Sample 1. This
// unpublishes ONLY that paper through the audited admin endpoint (status Draft; it was never visible to candidates, has
// no published revision and its 13 submitted attempts keep their marks). It refuses unless the title, hidden visibility
// and Published status all still match, changes no question, key or attempt, and prints status words only.
import { signIn } from './test-login.mjs';

const ID = '548393c4ed2448da8fca41fcdb7e853c';
const call = await signIn('ADMIN');
const get = async () => (await call('GET', `/v1/admin/papers/${ID}`)).json;
const before = await get();
const title = before?.title ?? before?.paper?.title;
const status = before?.status ?? before?.paper?.status;
const visible = before?.candidateVisible ?? before?.paper?.candidateVisible;
console.log(`before: title="${title}" status=${status} candidateVisible=${visible}`);
if (title !== 'Reading Sample 1' || visible !== false) throw new Error('Refusing: title or visibility does not match');
if (String(status).toLowerCase() === 'draft') {
  console.log('already Draft; nothing to do');
  process.exit(0);
}
if (String(status).toLowerCase() !== 'published') throw new Error(`Refusing: unexpected status ${status}`);
const r = await call('POST', `/v1/admin/papers/${ID}/unpublish`);
console.log(`unpublish HTTP ${r.status} ${r.json?.code ?? ''}`.trim());
const after = await get();
console.log(`after: status=${after?.status ?? after?.paper?.status} candidateVisible=${after?.candidateVisible ?? after?.paper?.candidateVisible}`);
if (!r.ok) process.exit(1);
