// Runs inside a disposable container. Only the signed-out OpenCode provider is eligible.
import { spawnSync } from 'node:child_process';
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
const args = ['run', '--pure', '--format', 'json', '--model', id, '--thinking', '--title', 'QA action'];
if (effort !== 'default') {
  if (!Object.hasOwn(item.variants ?? {}, effort)) process.exit(44);
  args.push('--variant', effort);
}
const input = readFileSync(0);
console.error('catalog-ready');
const result = spawnSync('opencode', [...args, '--print-logs', '--log-level', 'DEBUG'], {
  input, timeout: 42000, killSignal: 'SIGKILL', maxBuffer: 4194304,
});
// Never forward provider logs, which may contain private inputs.
const logs = result.stderr?.toString().toLowerCase() ?? '';
for (const tag of ['429', 'rate limit', 'quota', '403', '401', '502', '503', 'retry', 'certificate',
                   'eacces', 'erofs', 'permission denied', 'connection', 'service=llm', 'session.created']) {
  if (logs.includes(tag)) console.error(tag);
}
if (result.stdout) process.stdout.write(result.stdout);
if (result.error?.code === 'ETIMEDOUT') process.exit(46);
process.exit(result.status ?? 45);
