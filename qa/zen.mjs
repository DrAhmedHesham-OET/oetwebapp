// Runs inside a disposable container. Only the signed-out OpenCode provider is eligible.
import { spawnSync } from 'node:child_process';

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
const result = spawnSync('opencode', args, { stdio: 'inherit' });
process.exit(result.status ?? 45);
