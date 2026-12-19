// One-shot production requests. The Command Centre worker owns all generation and spend controls.
import { createHash, createCipheriv, createPublicKey, publicEncrypt, randomBytes } from 'node:crypto';
import { writeFileSync } from 'node:fs';

const root = '/v1/admin/ai-command-centre';
let token;



async function request(path, body) {
  if (body && !['/v1/auth/sign-in'].includes(path)) throw Error();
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
    const targets = process.env.REVIEW_TARGETS.trim();
    requireValue(digest(targets)==='C4218B277F41AD6E796AF49FB7473AB8DC7A717FF34E448A56F853F6D0F50B82','selection');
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
    for (const id of targets.split(',')) {
      const v = await api('/versions/'+id);
      const part = evidence.parts[id] = {status:v.status,verdict:v.verdict,checks:v.checks,signoffs:v.signoffs.length,summaries:v.solverSummaries};
      if (v.status!=='draft' || v.verdict!=='HOLD' || v.signoffs.length) continue;
      for (const audience of ['candidate','tutor']) {
        part[audience+'Pdf'] = await api('/versions/'+id+'/export?audience='+audience+'&format=pdf');
      }
    }
    evidence.after = await budget();

  } catch(error) {
    evidence.error = error.cause??error.message;
    console.log('Operation incomplete. Inspect evidence before proceeding.');
    process.exitCode=1;
  } finally {seal(evidence,recipient);}
}
main().catch(()=>{console.log('Operation stopped. Check state.');process.exitCode=1;});
