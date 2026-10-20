#!/usr/bin/env node
/**
 * Static guard (not a test): the agent domain maps in docs/agent-maps/ may only
 * point at files that exist, so a rename or deletion can never leave an agent
 * following a stale map.
 *
 * - every repo path in a map (a relative markdown link, or an inline-code span
 *   that starts with a known top-level folder or names a root file) exists;
 *   a glob or placeholder segment (`*`, `{`, `<`) is checked up to its parent;
 * - docs/agent-maps/README.md links every other map in the folder.
 *
 * Mention a deleted or planned file in plain text, never as a link or code span.
 * Run by `pnpm run ship:gate`. Standalone: node scripts/agent/verify-agent-maps.mjs
 * Compute policy: static file reads only.
 */
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { dirname, relative, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const MAP_DIR = 'docs/agent-maps';
const ROOT_DIRS = [
  '.github', 'agent-console', 'app', 'backend', 'components', 'contexts', 'data', 'docs', 'hooks',
  'lib', 'messages', 'platform', 'public', 'rulebooks', 'scripts', 'tools', 'types',
];
const ROOT_FILE = /^[A-Za-z0-9_.-]+\.(md|json|ts|mjs|yml|yaml)$/;

function cleanTarget(raw) {
  return raw.trim().replace(/#.*$/, '').replace(/:\d+(-\d+)?$/, '');
}

// Check up to the first wildcard or placeholder segment.
function checkablePath(path) {
  const segments = path.split('/');
  const cut = segments.findIndex((s) => /[*{<]/.test(s));
  return (cut === -1 ? segments : segments.slice(0, cut)).filter(Boolean).join('/');
}

export function mapReferences(source) {
  const refs = [];
  const withoutFences = source.replace(/^```[\s\S]*?^```/gm, '');
  for (const match of withoutFences.matchAll(/\]\(([^)\s]+)\)/g)) {
    const target = match[1];
    if (/^(https?:|mailto:|#)/.test(target)) continue;
    refs.push({ kind: 'link', target: cleanTarget(target) });
  }
  for (const match of withoutFences.matchAll(/`([^`\s]+)`/g)) {
    const target = cleanTarget(match[1]);
    const top = target.split('/')[0];
    const isRootFile = !target.includes('/') && ROOT_FILE.test(target) && /^[A-Z]/.test(target);
    if ((target.includes('/') && ROOT_DIRS.includes(top)) || isRootFile) {
      refs.push({ kind: 'code', target });
    }
  }
  return refs;
}

export function agentMapFailures(root) {
  const failures = [];
  const dir = resolve(root, MAP_DIR);
  if (!existsSync(dir)) return [`${MAP_DIR}/ is missing`];
  const maps = readdirSync(dir).filter((name) => name.endsWith('.md')).sort();
  for (const name of maps) {
    const file = resolve(dir, name);
    const source = readFileSync(file, 'utf8');
    for (const ref of mapReferences(source)) {
      const base = ref.kind === 'link' ? dirname(file) : root;
      const target = checkablePath(ref.target);
      if (!target) continue;
      const absolute = resolve(base, target);
      if (!absolute.startsWith(resolve(root) + sep) && absolute !== resolve(root)) {
        failures.push(`${MAP_DIR}/${name}: ${ref.target} points outside the repository`);
      } else if (!existsSync(absolute)) {
        const shown = relative(root, absolute).split(sep).join('/');
        failures.push(`${MAP_DIR}/${name}: ${shown} does not exist (update the map, or write a deleted file in plain text)`);
      }
    }
  }
  const index = maps.includes('README.md') ? readFileSync(resolve(dir, 'README.md'), 'utf8') : '';
  if (!index) failures.push(`${MAP_DIR}/README.md (the map index) is missing`);
  for (const name of maps) {
    if (name !== 'README.md' && index && !index.includes(`](${name})`)) {
      failures.push(`${MAP_DIR}/README.md does not link ${name}`);
    }
  }
  return failures;
}

const invoked = process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href;
if (invoked) {
  const root = resolve(fileURLToPath(new URL('../..', import.meta.url)));
  const failures = agentMapFailures(root);
  for (const failure of failures) console.error(`agent-maps: ${failure}`);
  console.log(failures.length ? 'agent-maps FAILED' : 'agent-maps OK');
  process.exit(failures.length ? 1 : 0);
}
