// Owner-ordered (10 Dec 2026): which Sample 1 papers of package RPA-2026-12-09-v2 are visible or Published in production.
// READ-ONLY: one POST /v1/admin/reading/revision-export (comparator shape) for the 20 question ids in the temporary secret
// QA_RPA_HIDDEN_IDS (comma separated, deleted after the run). Prints paper ids, titles, status, visibility, revision ids and
// attempt COUNTS only; no stem, key, variant or learner data.
import { signIn } from './test-login.mjs';

const ids = (process.env.QA_RPA_HIDDEN_IDS ?? '').split(/[,\s]+/).filter(Boolean);
if (!ids.length) throw new Error('QA_RPA_HIDDEN_IDS is missing');
const call = await signIn('ADMIN');
const r = await call('POST', '/v1/admin/reading/revision-export', { questionIds: ids });
if (!r.ok) {
  console.log(`HTTP ${r.status} ${r.json?.code ?? ''}`);
  process.exit(1);
}
const d = r.json;
console.log(`environment=${d.export_context.environment} questions=${d.questions.length} not_found=${d.export_context.question_ids_not_found.length}`);
const papers = new Map();
for (const q of d.questions) {
  const p = papers.get(q.paper_id) ?? { n: 0, status: q.paper_status, vis: q.visibility, rev: q.paper_revision_id };
  p.n++;
  papers.set(q.paper_id, p);
}
for (const rev of d.paper_revisions.filter((x) => x.is_current && papers.has(x.paper_id))) {
  const p = papers.get(rev.paper_id);
  console.log(`paper ${rev.paper_id} "${rev.paper_title}" questions=${p.n} status=${p.status} visibility=${p.vis} revision=${p.rev} snapshot=${rev.snapshot_present}`);
}
const counts = {};
for (const c of d.attempt_counts.filter((x) => papers.has(x.paper_id))) {
  const k = `${c.status}${c.held ? '/held' : ''}${c.is_current_revision ? '' : '/older-revision'}`;
  counts[k] = (counts[k] ?? 0) + c.count;
}
console.log('attempt counts on these papers', JSON.stringify(counts));
