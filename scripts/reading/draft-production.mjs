// One-shot production requests. The Command Centre worker owns all generation and spend controls.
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
