// Owner order 13 Dec 2026 (close every outstanding Reading item). READ-ONLY capture of the live Reading state, run only by the manual
// workflow `reading-closeout` (AGENTS.md scoped exception for Reading revision safety). It reads the revision export, safety and hold
// reports, reasoning coverage and, for the papers named in PAPER_IDS, the paper record, structure, validation, audit entries and PDF
// assets. It writes nothing on the platform (the export records its own audit event). The export holds answer keys, so everything is
// written ONLY to an AES-256-GCM box whose key is wrapped with QA_EVIDENCE_PUBLIC_KEY; the log carries counts and ids only.
import { createCipheriv, publicEncrypt, randomBytes, constants } from 'node:crypto';
import { writeFileSync } from 'node:fs';
const API = process.env.OET_API_BASE || 'https://api.oetwithdrhesham.co.uk';
const sleep = (ms) => new Promise((res) => setTimeout(res, ms));

const publicKey = Buffer.from((process.env.QA_EVIDENCE_PUBLIC_KEY || '').trim(), 'base64').toString('utf8');
if (!publicKey.includes('PUBLIC KEY')) { console.log('QA_EVIDENCE_PUBLIC_KEY is missing'); process.exit(2); }
const paperIds = (process.env.PAPER_IDS || '').split(',').map((s) => s.trim()).filter(Boolean);
// Course Materials titles (official source books with their printed keys), matched exactly, case-insensitive.
const materialTitles = (process.env.MATERIAL_TITLES || '').split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);

// ONE sign-in for the whole run: a second admin sign-in revokes the first session.
const session = await fetch(`${API}/v1/auth/sign-in`, {
  method: 'POST', headers: { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web' },
  body: JSON.stringify({ email: process.env.OET_ADMIN_EMAIL, password: process.env.OET_ADMIN_PASSWORD, rememberMe: false }),
});
const signedIn = await session.json().catch(() => null);
if (!session.ok || !signedIn?.accessToken) { console.log(`sign-in HTTP ${session.status} ${signedIn?.code ?? ''}`); process.exit(1); }
const headers = { Authorization: `Bearer ${signedIn.accessToken}` };

const evidence = { capturedAt: new Date().toISOString(), api: API, papers: {}, files: {} };
const problems = [];

async function request(name, path, attempt = 0) {
  const r = await fetch(`${API}${path}`, { headers });
  if (r.status === 429 && attempt < 8) { await sleep(15_000); return request(name, path, attempt + 1); }
  if (!r.ok) { problems.push(`${name}: HTTP ${r.status}`); return null; }
  return r;
}
async function get(name, path) {
  const r = await request(name, path);
  return r ? r.json() : { __error: true };
}

evidence.safety = await get('safety', '/v1/admin/reading/revision-safety');
evidence.holdPlan = await get('hold plan', '/v1/admin/reading/revision-hold/plan');
evidence.listeningRisk = await get('listening risk', '/v1/admin/listening/integrity/revision-risk');
const tunables = await get('tunables', '/v1/admin/tunables');
const items = tunables.__error ? [] : (tunables.items ?? tunables.tunables ?? tunables);
evidence.tunables = (Array.isArray(items) ? items : []).filter((x) => String(x.key).startsWith('reading.'));
evidence.coverage = await get('reasoning coverage', '/v1/admin/reading/reasoning/coverage?flaggedOnly=true');
evidence.export = await get('revision export', '/v1/admin/reading/revision-export');
evidence.policy = await get('reading policy', '/v1/admin/reading-policy');
evidence.scoreTables = await get('score tables', '/v1/admin/assessment-governance/score-tables?assessment=reading');
evidence.releaseStatus = await get('release status', '/v1/admin/assessment-governance/release-status?assessment=reading');

for (const id of paperIds) {
  const paper = await get(`paper ${id}`, `/v1/admin/papers/${id}`);
  evidence.papers[id] = {
    paper,
    structure: await get(`structure ${id}`, `/v1/admin/papers/${id}/reading/structure`),
    validate: await get(`validate ${id}`, `/v1/admin/papers/${id}/reading/validate`),
    audit: await get(`audit ${id}`, `/v1/admin/audit-logs?search=${id}&pageSize=100`),
  };
  for (const a of paper.assets ?? []) {
    const media = a.mediaAssetId;
    if (!media || evidence.files[media]) continue;
    const r = await request(`media ${media}`, `/v1/media/${media}/content`);
    if (r) evidence.files[media] = { paperId: id, role: a.role, part: a.part, title: a.title, name: a.media?.originalFilename, data: Buffer.from(await r.arrayBuffer()).toString('base64') };
    await sleep(800);
  }
}

// Folder-path substrings (for example a whole answer-key folder), matched case-insensitively.
const materialFolders = (process.env.MATERIAL_FOLDERS || '').split(',').map((s) => s.trim().toLowerCase()).filter(Boolean);
if (materialTitles.length || materialFolders.length) {
  const wanted = [];
  const walk = (nodes, path) => {
    for (const f of nodes ?? []) {
      const here = `${path}/${f.name}`;
      for (const m of f.files ?? []) {
        if (materialTitles.includes(String(m.title).trim().toLowerCase()) || materialFolders.some((x) => here.toLowerCase().includes(x))) wanted.push({ ...m, folder: here });
      }
      walk(f.folders, here);
    }
  };
  walk(await get('material folders', '/v1/admin/materials/folders'), '');
  for (const m of wanted.slice(0, 120)) {
    if (!m.mediaAssetId || evidence.files[m.mediaAssetId]) continue;
    const r = await request(`material ${m.mediaAssetId}`, `/v1/media/${m.mediaAssetId}/content`);
    if (r) evidence.files[m.mediaAssetId] = { role: 'material', title: m.title, folder: m.folder, data: Buffer.from(await r.arrayBuffer()).toString('base64') };
    await sleep(800);
  }
  console.log(`materials matched=${wanted.length} captured=${Object.values(evidence.files).filter((f) => f.role === 'material').length}`);
}

const key = randomBytes(32);
const iv = randomBytes(12);
const cipher = createCipheriv('aes-256-gcm', key, iv);
const data = Buffer.concat([cipher.update(JSON.stringify(evidence), 'utf8'), cipher.final()]);
const wrapped = publicEncrypt({ key: publicKey, padding: constants.RSA_PKCS1_OAEP_PADDING, oaepHash: 'sha256' }, key);
writeFileSync('reading-closeout-evidence.enc.json', JSON.stringify({ key: wrapped.toString('base64'), iv: iv.toString('base64'), tag: cipher.getAuthTag().toString('base64'), data: data.toString('base64') }));

const s = evidence.safety ?? {};
console.log(`export questions=${evidence.export?.questions?.length ?? 'ERR'} revisions=${evidence.export?.paper_revisions?.length ?? 'ERR'}`);
console.log(`safety published=${s.published_reading_papers} withSnapshot=${s.published_with_current_snapshot} inProgress=${s.in_progress_attempts} onMoved=${s.in_progress_on_moved_revision} held=${s.held_attempts} autoRemark=${s.automatic_remarking?.effective_enabled}`);
console.log(`papers captured=${Object.keys(evidence.papers).length} files=${Object.keys(evidence.files).length} bytes=${data.length}`);
const table = Array.isArray(evidence.scoreTables) ? evidence.scoreTables : [];
console.log(`policy normalisation=${evidence.policy?.shortAnswerNormalisation} onExpiry=${evidence.policy?.onExpirySubmitPolicy} scoreTables=${table.length}`);
for (const p of problems) console.log(`PROBLEM ${p}`);
process.exitCode = evidence.export?.questions ? 0 : 1;
