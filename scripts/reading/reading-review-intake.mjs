import { createHash, createCipheriv, createPublicKey, publicEncrypt, randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';

const root = '/v1/admin/ai-command-centre';
let token;
import { isDeepStrictEqual } from 'node:util';

async function request(path, body) {
  if (body && path !== '/v1/auth/sign-in') {
    const target = targets.find(t => path.startsWith(t.path+'/'));
    requireValue(target && (path === target.path+'/submit-for-review' ||
      (/^\/reading\/questions\/[a-f0-9]{32}\/review-transition$/.test(path.slice(target.path.length)) &&
        body.toState === 'AcademicReview' && body.isAdminOverride === false)), 'review request');
  }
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
  if (response.status === 204) return;
  return response.json();
}
const api = path => request(root + '/reading' + path);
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

const targets = [];
const note = 'Submitted for independent academic review. Check the text, key, alternatives, difficulty and possible clues. No approval recorded.';

async function inventory(target) {
  const paper=await request(target.path);
  requireValue(paper.id===target.id && paper.subtestCode==='reading' && paper.tagsCsv==='aicc-draft' &&
    !paper.publishedAt && !paper.publishedRevisionId && !paper.archivedAt && paper.candidateVisible===false &&
    ['Draft','InReview'].includes(paper.status), 'hidden paper');
  const data=await request(target.path+'/reading/structure');
  requireValue(data.paperId===target.id && data.parts.length===3,'structure');
  const questions=[];
  const versions=[];
  for (const [i,version] of target.versions.entries()) {
    const part=data.parts[i];
    const v=await api('/versions/'+version);
    requireValue(v.status==='draft' && v.verdict==='HOLD' && v.signoffs.length===0 && v.matrix.length===183,'held source');
    const saved=JSON.parse(v.contentJson);
    requireValue(part.partCode==='ABC'[i] && part.texts.length===[4,6,2][i] &&
      part.texts.every(t=>t.source==='AI Command Centre draft '+version) &&
      part.questions.length===[20,6,16][i] && saved.items.length===part.questions.length,'part source');
    versions.push({version,checks:v.checks.filter(c=>c.result!=='PASS'),signoffs:v.signoffs.length});
    for (const [j,q] of part.questions.entries()) {
      const item=saved.items[j];
      requireValue(/^[a-f0-9]{32}$/.test(q.id) && q.displayOrder===j+1 && q.points===1 &&
        q.stem===item.revised.stem && JSON.parse(q.correctAnswerJson)===item.revised.key &&
        isDeepStrictEqual(JSON.parse(q.optionsJson),Object.entries(item.revised.options??{}).sort(([a],[b])=>a.localeCompare(b)).map(([,s])=>s)) &&
        isDeepStrictEqual(JSON.parse(q.acceptedSynonymsJson??'[]'),item.revised.accepted??[]),'question binding');
      requireValue((q.reviewState==='Draft' && !q.latestReviewNote) ||
        (q.reviewState==='AcademicReview' && q.latestReviewNote===note),'existing review');
      questions.push({id:q.id,part:part.partCode,number:item.number,state:q.reviewState});
    }
  }
  requireValue(new Set(questions.map(q=>q.id)).size===42,'question count');
  const validation=await request(target.path+'/reading/validate');
  requireValue(!validation.isPublishReady && validation.counts.totalPoints===42 &&
    validation.issues.length===42 && validation.issues.every(x=>x.code==='question_not_published'),'validation');
  return {id:paper.id,status:paper.status,visible:paper.candidateVisible,updatedAt:paper.updatedAt,versions,questions,
    issues:validation.issues.map(x=>x.code),counts:validation.counts};
}

async function main() {
  const recipient=recipientKey();
  const evidence={before:[],after:[],submitted:[],peers:[]};
  try {
    const requestBody=process.env.REVIEW_TARGETS.trim();
    requireValue(createHash('sha256').update(requestBody).digest('hex')==='cefee0c0d4c17994aeda322ca161d206fdeaf6855da500ddc94aa8e6f2cc2133','intake list');
    for (const t of JSON.parse(requestBody)) targets.push({...t,path:'/v1/admin/papers/'+t.id});
    token = (await request('/v1/auth/sign-in', {email:process.env.OET_ADMIN_EMAIL,password:process.env.OET_ADMIN_PASSWORD,rememberMe:false})).accessToken;
    requireValue(token,'login');
    evidence.budget=await budget();
    const {items,drafts}=await api('/jobs');
    evidence.jobs=items.map(({id,part,status,resultAssetVersionId})=>({id,part,status,resultAssetVersionId}));
    evidence.drafts=drafts.map(({versionId,part,createdAt})=>({versionId,part,createdAt}));
    for(const status of ['queued','running','run_requested','paused','blocked']) {
      const found=await request(root+'/jobs?agentId=reading_factory&take=1&status='+status);
      requireValue(found.items.length===0,'outstanding Reading work');
    }
    evidence.activation=(await request(root+'/agents/reading_factory')).agent.activation;
    requireValue(evidence.activation==='planned','activation');
    for(const target of targets) evidence.before.push(await inventory(target));
    const peers=await request('/v1/admin/papers?subtest=reading&search=AICC&pageSize=100');
    for (const p of peers) {
      if(p.tagsCsv!=='aicc-draft' || p.subtestCode!=='reading' || p.candidateVisible!==false ||
        !['Draft','InReview'].includes(p.status) || !/^[a-f0-9]{32}$/.test(p.id)) continue;
      const {parts}=await request('/v1/admin/papers/'+p.id+'/reading/structure');
      evidence.peers.push({id:p.id,status:p.status,parts:parts.map(t=>({code:t.partCode,source:t.texts[0]?.source,
        keys:t.partCode==='A'?null:t.questions.map(q=>JSON.parse(q.correctAnswerJson)).join('')}))});
    }
    for (const [i,target] of targets.entries()) {
      const current=await inventory(target);
      requireValue(isDeepStrictEqual(current,evidence.before[i]),'changed inventory');
      for(const q of current.questions.filter(x=>x.state==='Draft')) {
        await request(target.path+'/reading/questions/'+q.id+'/review-transition',
          {toState:'AcademicReview',note,isAdminOverride:false});
        evidence.submitted.push(q.id);
      }
      const ready=await inventory(target);
      requireValue(ready.questions.every(q=>q.state==='AcademicReview'),'intake');
      if (ready.status==='Draft') await request(target.path+'/submit-for-review',{});
      const result=await inventory(target);
      evidence.after.push(result);
      requireValue(result.status==='InReview' && result.questions.every(q=>q.state==='AcademicReview'),'readback');
      console.log('held',i,result.questions.length,result.status);
    }
    evidence.endBudget=await budget();
  } catch(error) {
    evidence.failure=error.cause??error.message;
    console.log('Operation incomplete. Inspect the encrypted record.');
    process.exitCode=1;
  } finally {seal(evidence,recipient);}
}
main().catch(()=>{console.log('Operation stopped. Check state.');process.exitCode=1;});
