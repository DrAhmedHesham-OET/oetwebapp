#!/usr/bin/env node
/**
 * Static guard (not a test): owner directive 2026-10-23 - EVERY backend tunable is editable from the admin panel.
 * A new `IConfiguration` / environment read in the backend is a code-only knob, so it fails the gate unless it is already on
 * the recorded baseline (`scripts/admin/admin-configurable-baseline.json`: the legacy backlog, tracked in
 * docs/ADMIN-CONFIGURABILITY-BACKLOG.md). Convert the knob to an admin setting instead (AGENTS.md, "EVERYTHING ON THE
 * BACKEND IS ADMIN-PANEL CONFIGURABLE"). The baseline only shrinks: grow it only for a secret, path or infrastructure
 * value (never a tunable), and say why in the commit.
 *
 * Detects: configuration.GetValue("k"), configuration["k"], GetSection("k"), Environment.GetEnvironmentVariable("k").
 * Cannot detect hard-coded constants; those stay a review rule.
 *
 * Run by `pnpm run ship:gate`. Standalone: node scripts/admin/verify-admin-configurable.mjs [--write-baseline]
 */
import { existsSync, readFileSync, readdirSync, statSync, writeFileSync } from 'node:fs';
import { join, relative, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const API_ROOT = 'backend/src/OetLearner.Api';
const BASELINE = 'scripts/admin/admin-configurable-baseline.json';
const SKIP_DIRS = new Set(['bin', 'obj', 'Migrations', 'node_modules']);
// The DB-over-env resolver: its env keys are the FALLBACK behind admin settings, not code-only knobs.
const EXEMPT_FILES = new Set(['Services/Settings/RuntimeSettingsProvider.cs']);
const PATTERNS = [
  /\.GetValue(?:<[^>()]+>)?\(\s*"([^"]+)"/g,
  /\b(?:[Cc]onfiguration|_config|_configuration|config|cfg)\s*\[\s*"([^"]+)"\s*\]/g,
  /\.GetSection\(\s*"([^"]+)"/g,
  /Environment\.GetEnvironmentVariable\(\s*"([^"]+)"/g,
];

function csFiles(dir, out = []) {
  for (const name of readdirSync(dir)) {
    const full = join(dir, name);
    if (statSync(full).isDirectory()) {
      if (!SKIP_DIRS.has(name)) csFiles(full, out);
    } else if (name.endsWith('.cs')) out.push(full);
  }
  return out;
}

/** Every `relative/path.cs|key` code-only read currently in the backend. */
export function currentReads(root) {
  const base = resolve(root, API_ROOT);
  if (!existsSync(base)) return [];
  const found = new Set();
  for (const file of csFiles(base)) {
    const rel = relative(base, file).split(sep).join('/');
    if (EXEMPT_FILES.has(rel)) continue;
    const code = readFileSync(file, 'utf8')
      .split(/\r?\n/)
      .filter((line) => !/^\s*\/\//.test(line))
      .join('\n');
    for (const pattern of PATTERNS) {
      for (const match of code.matchAll(pattern)) found.add(`${rel}|${match[1]}`);
    }
  }
  return [...found].sort();
}

export function adminConfigurableFailures(root) {
  const baselinePath = resolve(root, BASELINE);
  if (!existsSync(baselinePath)) return [`${BASELINE} is missing; the admin-configurable guard cannot run`];
  const baseline = new Set(JSON.parse(readFileSync(baselinePath, 'utf8')).entries ?? []);
  return currentReads(root)
    .filter((entry) => !baseline.has(entry))
    .map((entry) => {
      const [file, key] = entry.split('|');
      return `${file} reads "${key}" from config/env only. Every backend tunable must be editable in the admin panel UI: add it as an admin runtime setting (AGENTS.md, owner directive 2026-10-23) instead of a code-only knob.`;
    });
}

const invoked = process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href;
if (invoked) {
  const root = resolve(fileURLToPath(import.meta.url), '../../..');
  if (process.argv.includes('--write-baseline')) {
    const entries = currentReads(root);
    writeFileSync(
      resolve(root, BASELINE),
      `${JSON.stringify({ note: 'Legacy code-only backend reads (backlog: docs/ADMIN-CONFIGURABILITY-BACKLOG.md). Only shrinks.', entries }, null, 2)}\n`,
    );
    console.log(`admin-configurable baseline written: ${entries.length} legacy reads`);
  } else {
    const failures = adminConfigurableFailures(root);
    for (const failure of failures) console.error(`admin-configurable: ${failure}`);
    console.log(`admin-configurable: ${failures.length === 0 ? 'OK' : `${failures.length} new code-only read(s)`}`);
    process.exit(failures.length === 0 ? 0 : 1);
  }
}
