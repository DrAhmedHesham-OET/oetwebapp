import { execFileSync } from 'node:child_process';
import { classifyInputs } from '../scripts/deploy/release-manifest.mjs';

const git = (...args) => execFileSync('git', args, { encoding: 'utf8', maxBuffer: 32 * 1024 * 1024 }).trim();
const env = process.env;
const api = 'https://api.oetwithdrhesham.co.uk';
const oidc = new URL(env.ACTIONS_ID_TOKEN_REQUEST_URL);
oidc.searchParams.set('audience', 'oet-owner-qa');
const { value } = await (await fetch(oidc, { headers: { Authorization: 'Bearer ' + env.ACTIONS_ID_TOKEN_REQUEST_TOKEN } })).json();
if (!value) throw Error('No GitHub identity');
async function send(body) {
  const r = await fetch(api + '/v1/qa/intake', {
    method: 'POST', redirect: 'error', signal: AbortSignal.timeout(30000),
    headers: { 'Content-Type': 'application/json', 'X-QA-Identity': value },
    body: JSON.stringify(body),
  });
  // The first push installs the endpoint. Deployment completion replays it.
  if (r.status === 404 && env.GITHUB_EVENT_NAME === 'push') process.exit(0);
  if (!r.ok) throw Error('QA inbox returned ' + r.status);
  return r.json();
}

// Replay from installation, including pushes superseded by a later rollout.
const baseline = '7b7062374c1bbe640363dd1de74fc1065435d824';
const history = (sha) => git('rev-list', '--first-parent', baseline + '..' + sha).split('\n').filter(Boolean);
const ancestors = history('HEAD');
const known = new Set((await send({ ancestors })).known);
const relevant = /^(?:(?:app|pages|components|contexts|hooks|lib|public|messages|types|backend|data|rulebooks|agent-console|agent-gateway|writing-ai-sidecars|qa|scripts\/deploy)\/|[^/]+\.(?:ts|props|targets)$|package\.json|pnpm-|Dockerfile|docker-compose\.production|\.github\/workflows\/(?:production-deploy|build-images|qa-))/;
const changes = [];
for (const sha of ancestors.reverse()) {
  if (known.has(sha)) continue;
  const files = git('diff', '--name-only', '--no-renames', sha + '^', sha).split('\n')
    .filter(f => (relevant.test(f) || Object.values(classifyInputs([f])).some(Boolean)) && !/\.md$/i.test(f));
  const msg = git('show', '-s', '--format=%B', sha);
  const notes = msg.split('\n').filter(s => /^QA(?:-Role|-Expected)?:\s*\S/i.test(s));
  if (!files.length && !notes.length) continue;
  const title = msg.split('\n')[0].slice(0, 200) || 'Web app change';
  const area = files.join(' ').match(/\b(writing|reading|listening|speaking|billing|payments|admin|auth|dashboard|placement|videos|qa)\b/i)?.[0] || 'Web app';
  const author = msg.match(/^QA-Agent:\s*(.+)$/im)?.[1] || git('show', '-s', '--format=%an', sha);
  const fix = msg.match(/^QA-Fix:\s*([a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12})\s*$/im)?.[1];
  const views = files.some(f => /\.(tsx|css|scss)$/.test(f)) ? 'Check desktop and mobile.' : '';
  const instructions = [title, ...notes, 'Verify the change and adjacent user journey, including a negative or recovery case.', views, ...files.slice(0, 40)].filter(Boolean).join('\n').slice(0, 6000);
  changes.push({ sha, title, area, author: author.slice(0, 100), instructions, fix });
  if (changes.length >= 40) await send({ changes: changes.splice(0) });
}
if (changes.length) await send({ changes });
const live = async url => (await fetch(url, { cache: 'no-store' })).headers.get('x-oet-release');
const web = await live('https://app.oetwithdrhesham.co.uk/api/health');
if (/^[0-9a-f]{40}$/.test(web) && web === await live(api + '/health/ready') && ancestors.includes(web)) {
  const status = await send({ release: web, ancestors: history(web) });
  console.log('Registered serving revision', web);
  if (typeof status.connected === 'boolean') {
    console.log('Recent QA worker heartbeat:', status.connected);
    console.log('OpenCode Go route configured:', status.configured);
  }
} else if (env.GITHUB_EVENT_NAME !== 'push') throw Error('No matching web and API release yet');
