// One-shot production requests. The Command Centre worker owns all generation and spend controls.
import { createHash, createCipheriv, createPublicKey, publicEncrypt, randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';

const root = '/v1/admin/ai-command-centre';
let token;
import { gunzipSync } from 'node:zlib';
import { isDeepStrictEqual } from 'node:util';

async function request(path, body) {
  if (body && !['/v1/auth/sign-in',root+'/reading/editorial-drafts'].includes(path)) throw Error();
  const response = await fetch('https://api.oetwithdrhesham.co.uk' + path, {
    method: body ? 'POST' : 'GET', redirect: 'error', signal: AbortSignal.timeout(180000),
    headers: { 'Content-Type': 'application/json', 'X-OET-Client-Platform': 'web',
      ...(token ? { Authorization: 'Bearer ' + token } : {}) },
    body: JSON.stringify(body),
  });
  if (!response.ok) {
    const error = await response.json().catch(() => null);
    console.log('HTTP',response.status, /^[a-z0-9_]+$/i.test(error?.code ?? '') ? error.code : 'request refused');
    throw new Error('Refused', {cause:error});
  }
  if (path.endsWith('format=pdf')) return Buffer.from(await response.arrayBuffer()).toString('base64');
  return response.json();
}
const api = (path, body) => request(root + '/reading' + path, body);
function requireValue(value, label) {
  if (!value) { console.log('Stopped:', label); throw Error(); }
}
async function budget() {
  const limits = {};
  const {items} = await request('/v1/admin/tunables');
  const cap = (key) => Number(items.find(i => i.key === 'aicc.' + key)?.effectiveValue);
  const utc = new Date().toISOString().slice(0,10);
  for (const [period,date,limit] of [['monthly',utc.slice(0,8)+'01',600],['daily',utc,100]]) {
    const {report} = await request(root + '/ledger?since=' + date + 'T00:00:00Z');
    const spent = report.total.costUsd;
    const max = cap('spend.'+period+'_cap_usd');
    limits[period] = {spent,max};
    requireValue(!report.truncated && max > 0 && max <= limit && Number.isFinite(spent), period);
  }
  return {...limits,jobCap:cap('job.default_spend_cap_usd')};
}
function recipientKey() {
  const recipient = createPublicKey({key:Buffer.from(process.env.EVIDENCE_PUBLIC_KEY, 'base64'),format:'der',type:'spki'});
  requireValue(recipient.asymmetricKeyType === 'rsa' && recipient.asymmetricKeyDetails.modulusLength >= 3072, 'recipient');
  return recipient;
}

function seal(evidence, recipient) {
  const key = randomBytes(32);
  const iv = randomBytes(12);
  const cipher = createCipheriv('aes-256-gcm', key, iv);
  const data = Buffer.concat([cipher.update(JSON.stringify(evidence)), cipher.final()]);
  const wrapped = publicEncrypt({key:recipient,oaepHash:'sha256'}, key);
  writeFileSync('draft-evidence.enc.json', JSON.stringify({key:wrapped.toString('base64'),iv:iv.toString('base64'),
    tag:cipher.getAuthTag().toString('base64'),data:data.toString('base64')}));
}

async function main() {
  const recipient = recipientKey();
  const digest = bytes => createHash('sha256').update(bytes).digest('hex').toUpperCase();
  requireValue(digest(recipient.export({format:'der',type:'spki'}))==='A9774953BE168E26B8DD553BAB5DF97345E5D72B074A73159E97B573AB8DFA1D','recipient');
  const evidence = {parts:{},saved:{},errors:{}};
  try {
    const data = gunzipSync(Buffer.from(process.env.REVIEW_TARGETS,'base64'));
    requireValue(digest(data)==='A68A355A2E8227E47F7230D24D3BFEBDB824A689E24D39597550B1704C9461DD','packet');
    const packet = JSON.parse(data);
    token = (await request('/v1/auth/sign-in', {email:process.env.OET_ADMIN_EMAIL,password:process.env.OET_ADMIN_PASSWORD,rememberMe:false})).accessToken;
    requireValue(token,'login');
    evidence.budget = await budget();
    const {items:jobs,drafts} = await api('/jobs');
    requireValue(Array.isArray(drafts),'editorial API');
    evidence.jobs = jobs.map(({id,part,status,resultAssetVersionId})=>({id,part,status,resultAssetVersionId}));
    evidence.drafts = drafts;
    requireValue(evidence.budget.jobCap>0 && evidence.budget.jobCap<=20,'job limit');
    for(const status of ['queued','running','run_requested','paused','blocked']) {
      const {items} = await request(root+'/jobs?agentId=reading_factory&take=1&status='+status);
      requireValue(items.length===0,'outstanding Reading job');
    }
    evidence.activation = (await request(root+'/agents/reading_factory')).agent.activation;
    requireValue(evidence.activation==='planned','activation');
    const versions = new Map();
    for (const draft of drafts) {
      const view = await api('/versions/'+draft.versionId);
      versions.set(draft.versionId,{view,content:JSON.parse(view.contentJson)});
    }
    for (const [slot,p] of packet.entries()) {
      const id = p.versionId;
      const base = versions.get(id);
      requireValue(base && base.view.verdict==='HOLD' && base.view.status==='draft' && !base.view.signoffs.length,'source');
      const original = base.content;
      requireValue(original.items.length===[6,20,6,16][slot] && p.edits.every(e=>
        original.items.find(i=>i.number===e.number)?.revised.key===e.revised.key),'base');
      try {
        const priorVersions = [...versions].filter(([,v])=>v.content.previous_version===id);
        const found = priorVersions.find(([,v])=>p.edits.every(e=>{
          const q = v.content.items.find(i=>i.number===e.number);
          return q && ['revised','rationale','evidence','distractors'].every(k=>isDeepStrictEqual(q[k],e[k]))
            && isDeepStrictEqual(q.gs.evidence_record,e.evidence_record);
        }));
        requireValue(found || !priorVersions.length,'other revision');
        const versionId = found ? found[0] : (await api('/editorial-drafts',p)).versionId;
        requireValue(versionId && versionId!==id,'distinct draft');
        evidence.saved[slot] = versionId;
        const v = await api('/versions/'+versionId);
        const paper = JSON.parse(v.contentJson);
        requireValue(v.verdict==='HOLD' && v.signoffs.length===0 && v.status==='draft' && v.matrix.length===183,'hold');
        requireValue(isDeepStrictEqual(paper.texts,original.texts) && paper.previous_version===id &&
          paper.paper_id===original.paper_id && paper.items.length===[6,20,6,16][slot],'stored content');
        for(const item of paper.items) {
          const change = p.edits?.find(e=>e.number===item.number);
          const prior = change??original.items.find(q=>q.number===item.number);
          requireValue(prior && ['revised','rationale','evidence','distractors'].every(k=>isDeepStrictEqual(item[k],prior[k])) &&
            (!change || isDeepStrictEqual(change.evidence_record,item.gs.evidence_record)),'edited fields');
        }
        const path = '/versions/'+versionId+'/export?audience=';
        const part = evidence.parts[versionId] = {};
        for(const audience of ['candidate','tutor']) {
          part[audience] = await api(path+audience+'&format=json');
          part[audience+'Pdf'] = await api(path+audience+'&format=pdf');
        }
        const {questions} = part.candidate;
        requireValue(part.candidate.texts?.length===paper.texts.length,'texts');
        const texts = paper.texts.map(({label,body})=>({label,body}));
        requireValue(questions.length===paper.items.length && questions.every(q=>!('key' in q)),'candidate');
        part.blind = {questions};
        part.solver = {questions,texts};
        console.log('slot',slot,'held',paper.items.length);
      } catch(error) {
        evidence.errors[slot] = error.cause??error.message;
        console.log('held',slot,'inspect encrypted result');
      }
    }
    evidence.after = await budget();
    requireValue(!Object.keys(evidence.errors).length,'partial operation');
  } catch(error) {
    evidence.error = error.cause??error.message;
    console.log('Operation incomplete. Inspect evidence before proceeding.');
    process.exitCode=1;
  } finally {seal(evidence,recipient);}
}
main().catch(()=>{console.log('Operation stopped. Check state.');process.exitCode=1;});
