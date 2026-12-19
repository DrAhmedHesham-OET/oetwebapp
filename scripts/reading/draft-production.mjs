// One-shot production requests. The Command Centre worker owns all generation and spend controls.
import { createCipheriv, createPublicKey, publicEncrypt, randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';

const root = '/v1/admin/ai-command-centre';
const source = 'ab75f76dd4d2480d9c65dbbd45a79397';
const action = process.env.ACTION;
let token, topics;

async function request(path, body) {
  const response = await fetch('https://api.oetwithdrhesham.co.uk' + path, {
    method: body ? 'POST' : 'GET', redirect: 'error', signal: AbortSignal.timeout(180000),
    headers: { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web',
      ...(token ? { Authorization: 'Bearer ' + token } : {}) },
    body: JSON.stringify(body),
  });
  if (!response.ok) {
    const error = await response.json().catch(() => null);
    console.log('HTTP',response.status, /^[a-z0-9_]+$/i.test(error?.code ?? '') ? error.code : 'request refused');
    throw Error();
  }
  if (path.endsWith('format=pdf')) return Buffer.from(await response.arrayBuffer()).toString('base64');
  return response.json();
}
const api = (path, body) => request(root + '/reading' + path, body);
function requireValue(value, label) {
  if (!value) { console.log('Stopped:', label); throw Error(); }
}
async function budget() {
  const {items} = await request('/v1/admin/tunables');
  const cap = (key) => Number(items.find(i => i.key === 'aicc.' + key)?.effectiveValue);
  const utc = new Date().toISOString().slice(0,10);
  for (const [period,date,limit] of [['monthly',utc.slice(0,8)+'01',600],['daily',utc,100]]) {
    const {report} = await request(root + '/ledger?since=' + date + 'T00:00:00Z');
    const spent = report.total.costUsd;
    const max = cap('spend.'+period+'_cap_usd');
    console.log(period, spent, 'USD of', max);
    if (action === 'advance') requireValue(!report.truncated && max > 0 && max <= limit && Number.isFinite(spent) && spent < max, period);
  }
  if (action === 'advance') requireValue(cap('job.default_spend_cap_usd') === 20, 'job cap');
}
async function main() {
  const packet = JSON.parse(process.env.READING_PACKET);
  topics = packet.topics;
  const edits = packet.edits;
  requireValue(topics.length === 6 && new Set(topics).size === 6 && edits.map(e => e.number).join() === '7,11,12,13,16,19,22', 'packet');
  token = (await request('/v1/auth/sign-in', { email:process.env.OET_ADMIN_EMAIL,
    password:process.env.OET_ADMIN_PASSWORD, rememberMe:false })).accessToken;
  requireValue(token, 'login');
  await budget();
  const {items:jobs} = await api('/jobs');
  const original = await api('/versions/'+source);
  const paper = JSON.parse(original.contentJson);
  requireValue(paper.paper_id === 'READING-C-98e0c8d6' && paper.items.length === 16, 'trial version');
  if (action === 'evidence' || action === 'assemble-first') return collect(jobs, paper);
  const revised = 'Revision of ' + paper.title;
  for (const j of jobs.filter(j => topics.includes(j.topic) || j.topic === revised)) {
    const detail = await request(root+'/jobs/'+encodeURIComponent(j.id));
    const cost = detail.steps.reduce((n,s)=>n+(s.costUsd??0),0);
    console.log('slot',topics.indexOf(j.topic),j.part,j.kind,j.id,j.status,j.verdict,detail.job.errorCode,cost,'USD',j.resultAssetVersionId);
    if (j.resultAssetVersionId) {
      const v = await api('/versions/'+encodeURIComponent(j.resultAssetVersionId));
      const parsed = JSON.parse(v.contentJson);
      const counts = parsed.items.length;
      for (const c of v.checks.filter(x => ['leakage_diagnostic','solver_agreement'].includes(x.key))) {
        const match = c.detail?.match(/question\(s\) ([0-9]+(?:, [0-9]+)*)\./);
        if (match) console.log('items', c.key, match[1]);
      }
      console.log('items',counts, 'rules',v.matrix.length, 'checks',v.checks.map(c=>c.key+'='+c.result).join(' '));
      if (j.topic === revised) console.log('changes matched', edits.filter(e=>parsed.items.some(i=>i.number==e.number && i.revised.stem===e.revised.stem)).length);
    }
  }
  if (action === 'advance') {
    requireValue((await api('/readiness')).ready, 'factory readiness');
    const resumed = new Set();
    for (const j of jobs.filter(j => topics.includes(j.topic) || j.topic === revised)) {
      if (j.status !== 'paused' || resumed.has(j.id)) continue;
      const detail = await request(root+'/jobs/'+encodeURIComponent(j.id));
      if (detail.job?.errorCode !== 'interrupted' || detail.job?.spendCapUsd !== 20) continue;
      if (detail.job.status !== 'paused' || !detail.steps.every(s => ['running','pending','succeeded'].includes(s.status))) continue;
      const cost = detail.steps.reduce((n,s)=>n+(s.costUsd??0),0);
      if (!(cost < 20)) continue;
      resumed.add(j.id);
      console.log('resume steps', j.id, detail.steps.map(s => s.status));
      await request(root+'/jobs/'+encodeURIComponent(j.id)+'/resume', {});
    }
    await advance(resumed.size ? (await api('/jobs')).items : jobs, edits);
  }
  if (action === 'restore') {
    requireValue(!jobs.some(j=>['running','queued','run_requested'].includes(j.status)), 'busy');
    await request(root+'/agents/reading_factory/activation',{activation:'planned',reason:'End supervised R26 Reading draft run.'});
    console.log('Restored planned state');
  }
}
main().catch(()=>{console.log('Operation incomplete. No automatic retries.');process.exitCode=1;});

async function collect(jobs, original) {
  const recipient = createPublicKey({key:Buffer.from(process.env.EVIDENCE_PUBLIC_KEY, 'base64'),format:'der',type:'spki'});
  requireValue(recipient.asymmetricKeyType === 'rsa' && recipient.asymmetricKeyDetails.modulusLength >= 3072, 'recipient');
  const ids = [
    '07a8a7db531740a598f3cc7a8e5d203e', '80649919a7ad42a1a8afc3acbe68f822', '1973cc42ec1c4c2a9ea21ae847e03bc1',
    'e6cf9e27f91c42358bf6066ed7f58eb5', 'e70a39072a7f4e4b9dee77ad37f3f692', 'f73c3f14144b4465983a8620debaac60',
    'e0128100de3745dcbd2c7a3306303d72',
  ];
  const drafts = ids.map((id, i) => {
    const job = jobs.find(j => j.id === id);
    requireValue(job?.kind === 'reading_part_a_write' && job.part === (i === 6 ? 'C' : 'ABC'[i%3]) &&
      job.topic === (i === 6 ? 'Revision of ' + original.title : topics[i]), 'draft identity');
    return job;
  });
  const listening = root+'/listening';
  const trials = ['2f77407937cb4691babba86f4bd66319','4017e4f314204f1dae628e58eba20243','9f29b40de23f424482b0a113b764bf89'];
  const listeningJobs = (await request(listening+'/jobs')).items;
  const evidence = { original, parts: {}, sources: {}, calls: [], jobs: [] };
  for (const job of [...drafts,...listeningJobs.filter(j => trials.includes(j.resultAssetVersionId))]) {
    const {steps, spentUsd} = await request(root+'/jobs/'+job.id);
    evidence.jobs.push({id:job.id, steps, spentUsd, status:job.status, version:job.resultAssetVersionId});
  }
  const to = new Date().toISOString();
  for (let skip = 0; ; ) {
    const page = await request(root+'/ledger/calls?from=2026-12-18T00:00:00Z&to='+to+'&take=200&skip='+skip);
    for (const c of page.items.filter(c => ids.includes(c.jobId) || jobs.some(j => j.id === c.jobId && topics.includes(j.topic)))) {
      const {id, jobId, stepName, provider, model, funding, estimatedCostUsd, actualChargeUsd, fallbackServed, outcome, errorCode, stopReason} = c;
      evidence.calls.push({id, jobId, stepName, provider, model, funding, estimatedCostUsd, actualChargeUsd, fallbackServed, outcome, errorCode, stopReason});
    }
    skip += page.items.length;
    if (skip >= page.total || !page.items.length) break;
  }
  evidence.listeningJobs = listeningJobs.map(({id,part,status,resultAssetVersionId}) => ({id,part,status,resultAssetVersionId}));
  evidence.audioRuns = (await request(listening+'/audio')).items.length;
  for (const skill of ['reading','listening']) {
    const {files} = await request(root+'/'+skill+'/source');
    evidence.sources[skill] = files.map(({name,sha256,sizeBytes}) => ({name,sha256,sizeBytes}));
    const versions = skill === 'reading' ? drafts.map(j => j.resultAssetVersionId) : trials;
    for (const id of versions.filter(Boolean)) {
      const path = root+'/'+skill+'/versions/'+encodeURIComponent(id)+'/export?audience=';
      const part = evidence.parts[id] = {};
      for (const audience of ['candidate','tutor']) {
        part[audience] = await request(path+audience+'&format=json');
        part[audience+'Pdf'] = await request(path+audience+'&format=pdf');
      }
      const {questions} = part.candidate;
      part.blind = {questions};
      part.solver = {questions, texts:part.tutor.paper.texts.map(({label,title,body}) => ({label,title,body}))};
    }
  }
  if (action === 'assemble-first') {
    const first = drafts.slice(0,3);
    requireValue(first.every((j,i) => j.status === 'completed' &&
      evidence.parts[j.resultAssetVersionId]?.candidate.questions.length === [20,6,16][i]), 'first paper');
    const [versionA,versionB,versionC] = first.map(j => j.resultAssetVersionId);
    const result = await api('/draft-paper',{versionA,versionB,versionC});
    const path = '/v1/admin/papers/'+encodeURIComponent(result.paperId);
    evidence.assembly = {result, versionA, versionB, versionC, paper:await request(path),
      structure:await request(path+'/reading/structure'), validation:await request(path+'/reading/validate')};
    const {paper,structure} = evidence.assembly;
    requireValue(paper.candidateVisible === false && paper.status === 'Draft', 'hidden draft');
    requireValue(structure.paperId === result.paperId && structure.parts.length === 3 &&
      structure.parts.every((p,i) => p.questions.length === [20,6,16][i]), 'stored questions');
    console.log('assembled',0,result.paperId,result.created,result.issues.length);
  }
  const key = randomBytes(32);
  const iv = randomBytes(12);
  const cipher = createCipheriv('aes-256-gcm', key, iv);
  const data = Buffer.concat([cipher.update(JSON.stringify(evidence)), cipher.final()]);
  const wrapped = publicEncrypt({key:recipient,oaepHash:'sha256'}, key);
  writeFileSync('draft-evidence.enc.json', JSON.stringify({key:wrapped.toString('base64'),iv:iv.toString('base64'),
    tag:cipher.getAuthTag().toString('base64'),data:data.toString('base64')}));
}

async function advance(jobs, edits) {
  function match(topic, kind) {
    const matches = jobs.filter(j => j.topic === topic && j.kind === 'reading_part_a_' + kind);
    requireValue(matches.length <= 1,'ambiguous job');
    return matches[0];
  }
  const drafts = topics.map(t => match(t,'write'));
  const plans = topics.map(t => match(t,'plan'));
  const result = await api('/versions/'+source+'/correct-part-c',edits);
  console.log('correction',result.jobId);
  for (let i=3; i<6; i++) {
    const j = plans[i];
    const part = 'ABC'[i-3];
    if (drafts[i] || j?.status !== 'completed' || j.blueprintStatus !== 'proposed') continue;
    const b = JSON.parse(j.blueprintJson);
    const spec = b['part_'+part.toLowerCase()];
    const range = r => Array.isArray(r) && r.length===2 && r.every(Number.isFinite) && r[0]>0 && r[1]>=r[0];
    const counts = Object.values(spec?.item_mix ?? {});
    if (j.part!==part || (b.part && b.part!==part) || (b.paper_id && b.paper_id!=='R26-02') ||
        !range(spec?.word_range) || !range(spec?.per_text_range) ||
        !counts.every(n=>Number.isInteger(n)&&n>=0) || counts.reduce((a,b)=>a+b,0)!==[20,6,16][i-3]) {
      console.log('held',i,'plan structure');
      continue;
    }
    const {jobId} = await api('/plan/'+encodeURIComponent(j.id)+'/accept',{blueprintJson:null});
    console.log('accepted',i,jobId);
  }
  for (const start of [0,3]) {
    const parts = drafts.slice(start,start+3);
    if (!parts.every((j,i)=>j?.status==='completed' && j.part==='ABC'[i] && j.resultAssetVersionId)) continue;
    const [versionA,versionB,versionC] = parts.map(j=>j.resultAssetVersionId);
    const r = await api('/draft-paper',{versionA,versionB,versionC});
    console.log('assembled',start,r.paperId,r.created,r.issues.length);
  }
}
