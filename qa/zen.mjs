// Check the signed-out catalog before passing credentials to the local client.
import { spawn, spawnSync } from 'node:child_process';
import { readFileSync } from 'node:fs';

const [model, effort] = process.argv.slice(2);
const id = 'opencode/' + model;
const list = spawnSync('opencode', ['models', 'opencode', '--refresh', '--verbose'], {
  encoding: 'utf8', timeout: 35000, maxBuffer: 4194304,
});
if (list.status !== 0) process.exit(41);
const block = list.stdout.split(/^opencode\//m).find(s => s.startsWith(model + '\n'));
if (!block) process.exit(42);
const item = JSON.parse(block.slice(model.length));
if (item.id !== model || item.providerID !== 'opencode' || item.cost?.input !== 0 || item.cost?.output !== 0)
  process.exit(43);
if (effort !== 'default' && !Object.hasOwn(item.variants ?? {}, effort)) process.exit(44);

const {prompt, key} = JSON.parse(readFileSync(0,'utf8'));
if (!key || !item.api?.url?.startsWith('https://opencode.ai/')) process.exit(43);
const server = spawn('opencode', ['serve', '--hostname', '127.0.0.1', '--port', '4096'], {
  stdio: 'ignore', env: {...process.env, OPENCODE_API_KEY:key}
});
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
const api = async (path, body, timeout = 5000) => {
  const res = await fetch('http://127.0.0.1:4096' + path, {
    method: body ? 'POST' : 'GET', headers: {'content-type': 'application/json'},
    body: body ? JSON.stringify(body) : undefined, signal: AbortSignal.timeout(timeout)
  });
  if (!res.ok) throw new Error('http-' + res.status);
  return res.json();
};
function fail(status, next) {
  const retryAt = Number.isSafeInteger(next) && next > Date.now() ? new Date(next).toISOString() : undefined;
  console.log(JSON.stringify({type:'failure', status, retryAt}));
  process.exitCode = 1;
}
function classify(error) {
  const msg = JSON.stringify(error ?? '').toLowerCase();
  return ['429', 'rate limit', 'quota', 'free usage', 'region', '403', '401', '502', '503',
    'unavailable', 'overload', 'api key', 'unsupported', 'capacity', 'not found',
    'permission', 'invalid', 'timeout', 'connection', 'certificate'].find(s => msg.includes(s)) ?? 'unknown';
}
let stage = 'startup';
try {
  for (let attempt = 0; attempt < 50; attempt++) {
    if (await api('/global/health').catch(() => false)) break;
    await delay(200);
  }
  stage = 'session';
  const session = await api('/session', {title:'QA action'});
  if (!session.id) throw new Error('missing');
  stage = 'prompt';
  const answer = api('/session/' + session.id + '/message', {
    model: {providerID:'opencode', modelID:model},
    variant: effort === 'default' ? undefined : effort,
    parts:[{type:'text',text:prompt}]
  }, 42000).then(result => ({result}), error => ({error}));
  while (true) {
    const response = await Promise.race([answer, delay(1500)]);
    if (!response) {
      const status = (await api('/session/status'))[session.id];
      if (status?.type === 'retry') {
        fail(status.action?.reason === 'free_tier_limit' ? 'retry-free usage' : 'retry-' + classify(status), status.next);
        break;
      }
      stage = status?.type === 'busy' ? 'busy' : 'waiting';
      continue;
    }
    if (response.error) throw response.error;
    const {info, parts} = response.result;
    if (info?.error) fail('provider-' + classify(info.error));
    else if (info?.modelID !== model || info?.providerID !== 'opencode') fail('unexpected-model');
    else {
      const text = parts.filter(p => p.type === 'text').map(p => p.text).join('');
      const observed = parts.some(p => p.type === 'reasoning' && p.text) || info.tokens?.reasoning > 0;
      if (!text) fail('empty');
      else console.log(JSON.stringify({type:'text', part:{text, tokens:{reasoning:observed ? 1 : 0}}}));
    }
    break;
  }
} catch (error) {
  fail(stage + '-' + (/^http-\d+$/.test(error.message) ? error.message : error.name));
} finally {
  server.kill('SIGKILL');
}
