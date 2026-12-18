#!/usr/bin/env node
/**
 * Static pipeline contract (owner directive 2026-10-03) — the non-bypassable
 * half of the CI/CD rules. Runs in the always-executing `guards` job of
 * build-images.yml on every build, so drift fails the run BEFORE production
 * images exist and long before a rollout could touch the VPS.
 *
 * What it enforces:
 *   1. exactly ONE workflow performs the production rollout, and it is
 *      production-deploy.yml (the legacy deploy-production.yml path must stay
 *      empty — a stale GitHub registration shadows a same-named file);
 *   2. no workflow that runs Playwright may have a push / pull_request /
 *      schedule trigger (the "no automated e2e" hard rule);
 *   3. NO AUTOMATED QA IN CI (owner directive 2026-10-06, permanent; test code deleted 2026-10-08):
 *      no workflow may run a test / QA runner (vitest, dotnet test, Playwright, pytest, cargo test,
 *      node --test, k6 ...); qa-smoke.yml must stay deleted. CI runs only the language checks
 *      (typecheck + lint). The owner QAs manually and reports bugs; the agent fixes them on demand;
 *   4. build-images.yml stays path-filtered to build inputs (a push touching
 *      none of them must start no build and no rollout);
 *   5. production-deploy.yml keeps its identity, its serialized concurrency
 *      group and its immutable provenance/supersede gates, never runs on a
 *      PR, and never builds on the VPS;
 *   6. the rollout script stays pull-only (--no-build, no docker build);
 *   7. the measured accelerated build/reuse/cache/runtime contract survives;
 *   8. agent entrypoints inherit it and shipping cannot skip verified completion;
 *   9. only the audited workflows in PROD_SSH_WORKFLOWS may hold an SSH/VPS
 *      credential, so a new SSH workflow is always a visible edit of this file;
 *  10. Owner Fleet (owner directive 2026-10-05), every rule existence-conditional
 *      so nothing is required until the file/directory exists: a fleet.yml keeps
 *      its identity, serialization, own guards and a pull-only SSH block between
 *      BEGIN/END REMOTE FLEET ROLLOUT markers, stays BUILD-ONLY (rule 3 plus no
 *      benchmark/parity/conformance runner); platform/** never carries private
 *      keys or node/fleet token literals and fleet code never weakens SSH host-key
 *      trust; the release stays exactly four components;
 *  11. no tracked text file carries a high-confidence credential (private key block, live
 *      Stripe key, webhook signing secret, AWS access key id, GitHub token); see repoSecretFailures.
 *
 * Compute policy: static file reads only (plus a read-only `git ls-files`).
 */
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = resolve(fileURLToPath(new URL('../..', import.meta.url)));
const workflowDir = join(root, '.github', 'workflows');

export const PLAYWRIGHT_COMMAND =
  /(pnpm exec playwright|npx playwright|playwright install|playwright test|merge-reports|playwright@)/;

/**
 * The ONLY workflows that may hold a production/VPS SSH credential (owner directive
 * 2026-10-05, list re-audited 2026-10-06). The pull-only rollout rules are judged per
 * workflow, so a new SSH workflow must appear as a visible edit of this list in the same
 * commit instead of slipping in beside the audited ones. Adding to it also requires an
 * owner-written AGENTS.md exception. fleet.yml is the eighth (Owner Fleet exception (f)): only
 * its dispatch-only, main-only, pull-only `sync` job holds PROD_SSH_KEY and the pinned host key.
 */
export const PROD_SSH_WORKFLOWS = [
  'qa-runtime.yml',
  'agent-console.yml',
  'fleet.yml',
  'mobile-release.yml',
  'production-deploy.yml',
  'publish-existing-desktop-to-vps.yml',
  'publish-existing-mobile-to-vps.yml',
  'tauri-desktop-release.yml',
  'writing-ai.yml',
];
export const SSH_ACCESS =
  /(secrets\.(?:PROD|VPS|FLEET|HELPER)_[A-Z0-9_]+|secrets\.[A-Z0-9_]*SSH[A-Z0-9_]*|webfactory\/ssh-agent|appleboy\/(?:ssh|scp)-action|\bssh-keyscan\b|\bssh-add\b|StrictHostKeyChecking)/;

// Owner Fleet: required identity and gates of .github/workflows/fleet.yml, once it exists.
const FLEET_REQUIRED = [
  ['name: Fleet (build + rollout)', 'distinct workflow name (watchers, triage and docs match it; never Build images or Deploy production)'],
  ['group: fleet', 'serialized fleet concurrency group'],
  ['cancel-in-progress: false', 'fleet rollouts must never cancel each other mid-rollout'],
  ["github.ref == 'refs/heads/main'", 'the SSH rollout runs from main only'],
  ['environment: production', 'the protected environment that holds the SSH secret'],
  ['node scripts/deploy/verify-pipeline-contract.mjs', 'its own pipeline-contract guard (build-images guards do not run for a platform-only push)'],
  ['bash scripts/deploy/verify-compute-offload.sh', 'its own pull-only rollout guard (neither ship:gate nor build-images runs it for a platform-only push)'],
];
// The VPS rollout script of fleet.yml: command-position tools only, so words like "node" in a
// log message are not mistaken for a source build.
const FLEET_REMOTE_COMMAND =
  /(?:^|[;&|(]|\$\()\s*(?:sudo\s+)?(?:[A-Za-z_][A-Za-z0-9_]*=\S*\s+)*(?:npm|npx|pnpm|yarn|node|dotnet|tsc|make|pip3?|cargo|ansible(?:-[a-z]+)?)(?:\s|$)/m;
const FLEET_REMOTE_BUILD =
  /docker\s+(?:build|buildx|builder)(?:\s|$)|docker\s+image\s+build|compose[^#\n]*\sbuild(?:\s|$)|git\s+(?:clone|fetch|pull|checkout|reset|submodule)(?:\s|$)/im;
const FLEET_REMOTE_DESTRUCTIVE =
  /docker\s+volume\s+(?:rm|prune)|docker\s+system\s+prune|compose[^#\n]*\sdown\s[^#\n]*(?:-v|--volumes)(?:\s|$)/m;
// fleet.yml is BUILD-ONLY (owner directive 2026-10-06). QA_COMMAND (rule 3) already bars every test
// runner; this adds the benchmark / parity / conformance runners it does not name.
const FLEET_QA_EXTRA = /(\bbenchmark\w*|\bparity\b|\bconformance\b|\bhyperfine\b|\bBenchmarkDotNet\b)/i;

// platform/** is public while work ships: never private keys or live credentials.
const PRIVATE_KEY_BLOCK = /-----BEGIN (?:[A-Z0-9]+ )*PRIVATE KEY-----/;
const WIREGUARD_PRIVATE_KEY = /^\s*PrivateKey\s*=\s*[A-Za-z0-9+\/]{43}=\s*$/;
const FLEET_TOKEN_LITERAL = /(?:orw1|ofs1)_[0-9a-f]{16}_[A-Za-z0-9_-]{43}/;
const WEAK_HOST_KEY_TRUST =
  /StrictHostKeyChecking[=\s"']+(?:accept-new|no|off)\b|UserKnownHostsFile[=\s"']+\/dev\/null|host_key_checking[=:\s"']+(?:false|no|0)\b/i;
const SCAN_SKIP_DIRS = new Set(['node_modules', '.git', 'bin', 'obj', 'dist', '.next', 'TestResults']);
const SCAN_BINARY = /\.(?:png|jpe?g|gif|ico|webp|woff2?|ttf|otf|eot|dll|exe|so|dylib|zip|gz|tgz|tar|7z|pdf|db|sqlite3?|nupkg|snk)$/i;
const SCAN_MAX_BYTES = 2_000_000;

/**
 * Test / QA runners. Owner directive 2026-10-06 (permanent): CI never runs automated QA - the owner
 * tests the product by hand and reports bugs, and the agent fixes them on demand.
 */
export const QA_COMMAND =
  /(\bvitest\b|\bjest\b|\bpytest\b|playwright|dotnet\s+test\b|cargo\s+(?:test|clippy)\b|\b(?:npm|pnpm|yarn)\s+(?:run\s+|exec\s+)?test\b|node\s+--test\b|\bk6\s+run\b|xunit)/i;

/** No workflow may run a test: the test code was deleted 2026-10-08 (owner directive 2026-10-06). */
export const QA_ALLOWED_WORKFLOWS = new Set();

/** Comment-free source: a rule must be judged on what the file DOES. */
export function activeLines(source) {
  return String(source ?? '')
    .split(/\r?\n/)
    .filter((line) => !/^\s*#/.test(line))
    .map((line) => {
      let quote = '';
      for (let i = 0; i < line.length; i += 1) {
        const char = line[i];
        if (char === '\\' && quote !== "'") { i += 1; continue; }
        if (char === quote) quote = '';
        else if (!quote && (char === "'" || char === '"')) quote = char;
        else if (!quote && char === '#' && (i === 0 || /\s/.test(line[i - 1]))) {
          return line.slice(0, i).trimEnd();
        }
      }
      return line;
    })
    .join('\n');
}

/** The `on:` block: from the top-level `on:` line to the next top-level key. */
export function onBlock(source) {
  const lines = String(source ?? '').split(/\r?\n/);
  const start = lines.findIndex((line) => /^on:/.test(line));
  if (start === -1) return '';
  const collected = [lines[start]];
  for (let i = start + 1; i < lines.length; i += 1) {
    if (/^\S/.test(lines[i]) && !/^#/.test(lines[i])) break;
    collected.push(lines[i]);
  }
  return collected.join('\n');
}

/** This repository's job keys use two-space indentation. Reject missing jobs. */
export function jobBlock(source, name) {
  const lines = activeLines(source).split('\n');
  const start = lines.findIndex((line) => line.trimEnd() === `  ${name}:`);
  if (start === -1) return '';
  const collected = [lines[start]];
  for (let i = start + 1; i < lines.length; i += 1) {
    if (/^(?:\S|  \S)/.test(lines[i])) break;
    collected.push(lines[i]);
  }
  return collected.join('\n');
}

/**
 * The SSH rollout script of an out-of-band workflow: the text between its
 * `# BEGIN REMOTE <NAME> ROLLOUT` and `# END REMOTE <NAME> ROLLOUT` marker lines,
 * comment-free. Markers are comments, so this reads the RAW workflow source.
 * Returns null when either marker is missing or they are out of order.
 */
export function remoteRolloutBlock(source, name) {
  const begin = `# BEGIN REMOTE ${name} ROLLOUT`;
  const end = `# END REMOTE ${name} ROLLOUT`;
  const raw = String(source ?? '');
  if (!raw.includes(begin) || !raw.includes(end) || raw.indexOf(end) < raw.indexOf(begin)) return null;
  const collected = [];
  let inside = false;
  for (const line of raw.split(/\r?\n/)) {
    if (line.includes(begin)) inside = true;
    else if (line.includes(end)) inside = false;
    else if (inside) collected.push(line);
  }
  return activeLines(collected.join('\n'));
}

/** Rules for .github/workflows/fleet.yml. Called only when that file exists. */
export function fleetWorkflowFailures(source) {
  const failures = [];
  const fleet = activeLines(source);
  for (const [needle, why] of FLEET_REQUIRED) {
    if (!fleet.includes(needle)) failures.push(`fleet.yml is missing ${needle} (${why})`);
  }
  const on = onBlock(fleet);
  if (!on) failures.push('fleet.yml must declare its triggers in a top-level on: block');
  for (const trigger of ['pull_request_target', 'schedule']) {
    if (new RegExp(`^\\s+${trigger}:`, 'm').test(on)) {
      failures.push(`fleet.yml must not run on ${trigger} (push to main and workflow_dispatch only)`);
    }
  }
  if (/:latest(?![\w.-])/.test(fleet)) {
    failures.push('fleet.yml must not publish or consume mutable :latest (helpers pull by immutable digest only)');
  }
  const qaExtra = FLEET_QA_EXTRA.exec(fleet);
  if (qaExtra) {
    failures.push(`fleet.yml is BUILD-ONLY: it must not run a benchmark, parity or conformance job (${qaExtra[0]}); the owner QAs the fleet manually (owner directive 2026-10-06)`);
  }
  const remote = remoteRolloutBlock(source, 'FLEET');
  if (remote === null) {
    failures.push('fleet.yml must delimit its SSH rollout script with "# BEGIN REMOTE FLEET ROLLOUT" / "# END REMOTE FLEET ROLLOUT"');
    return failures;
  }
  if (!/compose[^#\n]*\spull(\s|$)/m.test(remote)) {
    failures.push('the fleet VPS rollout must pull prebuilt GHCR images (compose pull)');
  }
  if (!/(^|\s)up\s[^#\n]*--no-build/m.test(remote)) {
    failures.push('the fleet VPS rollout must start containers with up --no-build');
  }
  if (remote.split('\n').some((line) => /(^|\s)up\s+-/.test(line) && !line.includes('--no-build'))) {
    failures.push('every compose up in the fleet VPS rollout must pass --no-build');
  }
  if (FLEET_REMOTE_COMMAND.test(remote) || FLEET_REMOTE_BUILD.test(remote)) {
    failures.push('the fleet VPS rollout contains a build/test/install or source-sync command');
  }
  if (FLEET_REMOTE_DESTRUCTIVE.test(remote)) {
    failures.push('the fleet VPS rollout must never remove or prune volumes, or compose down -v');
  }
  return failures;
}

/**
 * platform/** is public while work ships (owner directive 2026-10-05): no private keys, no
 * node/fleet token literals, and fleet code never weakens SSH host-key trust. A deliberate
 * test fixture opts out per line with a `secret-scan:allow` marker.
 */
export function platformSourceFailures(files, readFile) {
  const failures = [];
  for (const file of files) {
    const parts = file.split('/');
    const isDoc = /\.md$/i.test(file);
    const isTest = parts.some((part) => /^tests?$/i.test(part) || /\.tests?$/i.test(part));
    const isFleetCode = parts[1] === 'fleet' && !isDoc && !isTest;
    readFile(file).split(/\r?\n/).forEach((line, index) => {
      if (/secret-scan:allow/.test(line)) return;
      const where = `${file}:${index + 1}`;
      if (PRIVATE_KEY_BLOCK.test(line) || WIREGUARD_PRIVATE_KEY.test(line)) {
        failures.push(`${where}: private key material must never be committed (the repository is public while work ships)`);
      } else if (FLEET_TOKEN_LITERAL.test(line)) {
        failures.push(`${where}: a node/fleet token literal must never be committed`);
      } else if (isFleetCode && WEAK_HOST_KEY_TRUST.test(line)) {
        failures.push(`${where}: fleet code must pin host keys (StrictHostKeyChecking=yes with a pinned file); accept-new, no and a /dev/null known_hosts are forbidden`);
      }
    });
  }
  return failures;
}

/**
 * Repo-wide secret guard (owner request 18 Dec 2026). The repository is public while work ships, so a
 * committed credential is exposed. Only high-confidence token shapes are checked, over every tracked text
 * file; platformSourceFailures above stays the stricter rule for platform/**. No pattern matches its own
 * source (each is broken by a character class). A deliberate fixture opts out per line with the same
 * `secret-scan:allow` marker. Values are never printed, only file and line.
 */
const REPO_SECRET_PATTERNS = [
  // Header plus a base64 body: a bare header (a UI placeholder, a PEM parser constant) is not a key.
  { label: 'a private key block', pattern: /-----BEGIN (?:[A-Z0-9]+ )*PRIVATE KEY-----(?:\s|\\[rn])*[A-Za-z0-9+\/]{40,}/g, placeholders: false },
  { label: 'a live Stripe key', pattern: /\b[sr]k_live_[A-Za-z0-9]{20,}/g },
  { label: 'a webhook signing secret', pattern: /\bwhsec_[A-Za-z0-9+\/=]{24,}/g },
  { label: 'a Google API key', pattern: /\bAIza[0-9A-Za-z_-]{35}\b/g },
  { label: 'an AWS access key id', pattern: /\bAKIA[0-9A-Z]{16}\b/g },
  { label: 'a GitHub token', pattern: /\b(?:gh[po]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9]{22}_[A-Za-z0-9]{59})/g },
];
// Documentation and example values: a run of one repeated character, or an obvious stand-in word.
const SECRET_PLACEHOLDER = /(.)\1{7,}|example|placeholder|your|change-?me|dummy|fake|sample|redacted/i;
// Example env files and lockfiles are not scanned (binary files are skipped by extension, size and NUL bytes).
const SECRET_SCAN_SKIP_FILE =
  /(?:^|\/)(?:[^/]*\.example(?:\.[^/]*)?|[^/]*\.lock|pnpm-lock\.yaml|package-lock\.json|npm-shrinkwrap\.json|packages\.lock\.json)$/i;
// The owner reply (DEC-032, 18 Dec 2026) keeps the repo private and requires local/CI scanning without
// pretending the known exposed Firebase key is gone. Allow only that exact value by one-way fingerprint in
// its own file; a new/rotated value is not the fingerprint and fails this guard. Rotation/restriction is ACC-006.
const KNOWN_PRE_ROTATION_SECRET_SHA256 = new Set([
  'efc2175dc0251bb739930e28691518c52aac1488fae6c8238d836b94aa4b70d5',
]);

export function repoSecretFailures(files, readText) {
  const failures = [];
  for (const file of files) {
    if (SECRET_SCAN_SKIP_FILE.test(file) || SCAN_BINARY.test(file)) continue;
    const text = readText(file);
    if (!text) continue;
    for (const { label, pattern, placeholders = true } of REPO_SECRET_PATTERNS) {
      for (const match of text.matchAll(pattern)) {
        if (placeholders && SECRET_PLACEHOLDER.test(match[0])) continue;
        if (file === 'android/app/google-services.json'
            && KNOWN_PRE_ROTATION_SECRET_SHA256.has(createHash('sha256').update(match[0]).digest('hex'))) continue;
        const line = text.slice(0, match.index).split('\n').length;
        if (/secret-scan:allow/.test(text.split('\n')[line - 1])) continue;
        failures.push(`${file}:${line}: ${label} must never be committed (the repository is public while work ships)`);
        break;
      }
    }
  }
  return failures;
}

/** Tracked files (git ls-files), so ignored local files such as .env never fail the gate. */
export function listTrackedFiles(rootDir) {
  try {
    return execFileSync('git', ['ls-files', '-z'], {
      cwd: rootDir,
      encoding: 'utf8',
      maxBuffer: 64 * 1024 * 1024,
      stdio: ['ignore', 'pipe', 'ignore'],
    }).split('\0').filter(Boolean);
  } catch {
    // ponytail: without git, scan every file on disk (stricter, never weaker); use git ls-files whenever it works.
    return listTextFiles(rootDir, '.').map((file) => file.replace(/^\.\//, ''));
  }
}

/** File text, or null for a missing (deleted but still indexed), oversized or binary file. */
export function readTrackedText(rootDir, file) {
  try {
    const path = join(rootDir, file);
    const stats = statSync(path);
    if (!stats.isFile() || stats.size > SCAN_MAX_BYTES) return null;
    const bytes = readFileSync(path);
    return bytes.subarray(0, 8000).includes(0) ? null : bytes.toString('utf8');
  } catch {
    return null;
  }
}

export function checkContract({ readWorkflow, listWorkflows, readFile, listFiles = () => [] }) {
  const failures = [];
  const files = listWorkflows();
  const requireTokens = (label, source, tokens) => {
    for (const token of tokens) {
      if (!source.includes(token)) failures.push(`${label} must keep ${token}`);
    }
  };
  const requireNeeds = (source, name, expected) => {
    const job = jobBlock(source, name);
    const match = /^    needs:\s*\[([^\]]*)\]/m.exec(job);
    if (/^    needs:/m.test(job) && !match) {
      failures.push(`${name} must use the explicit inline needs list`);
      return;
    }
    const actual = (match?.[1] ?? '')
      .split(',').map((value) => value.trim()).filter(Boolean).sort();
    if (!job || JSON.stringify(actual) !== JSON.stringify([...expected].sort())) {
      failures.push(`${name} must keep exactly needs: [${expected.join(', ')}] (no extra critical-path jobs)`);
    }
  };

  // 1. Every Playwright lane is dispatch-only.
  for (const file of files) {
    const source = activeLines(readWorkflow(file));
    if (!PLAYWRIGHT_COMMAND.test(source)) continue;
    const on = onBlock(source);
    for (const trigger of ['push', 'pull_request', 'schedule']) {
      if (new RegExp(`^\\s+${trigger}:`, 'm').test(on)) {
        failures.push(
          `${file}: runs Playwright but has an '${trigger}' trigger - every browser lane must be workflow_dispatch only`,
        );
      }
    }
  }

  // 1b. SSH/VPS credentials are an allow-list: a new SSH workflow is a visible edit here.
  for (const file of files) {
    if (PROD_SSH_WORKFLOWS.includes(file)) continue;
    if (SSH_ACCESS.test(activeLines(readWorkflow(file)))) {
      failures.push(
        `${file}: holds an SSH/VPS credential but is not in PROD_SSH_WORKFLOWS - a new SSH workflow needs a visible edit of scripts/deploy/verify-pipeline-contract.mjs and an owner-written AGENTS.md exception`,
      );
    }
  }

  // 2. Exactly one rollout workflow, at the intended path.
  const rolloutRefs = files.filter((file) => activeLines(readWorkflow(file))
    .replace(/^[ \t]*bash -n scripts\/deploy\/auto-deploy-ghcr\.sh[ \t]*$/gm, '')
    .includes('auto-deploy-ghcr.sh'));
  if (rolloutRefs.length !== 1 || rolloutRefs[0] !== 'production-deploy.yml') {
    failures.push(
      `the production rollout must live in exactly production-deploy.yml (found: ${rolloutRefs.join(', ') || 'none'})`,
    );
  }
  if (files.includes('deploy-production.yml')) {
    failures.push(
      'deploy-production.yml must stay absent: a stale GitHub workflow registration at that path shadows the file',
    );
  }

  // 3. No automated QA in CI (owner directive 2026-10-06, permanent).
  if (files.includes('qa-smoke.yml')) {
    failures.push('qa-smoke.yml must stay deleted: CI never runs automated QA (owner directive 2026-10-06)');
  }
  for (const file of files) {
    if (QA_ALLOWED_WORKFLOWS.has(file)) continue;
    const hit = QA_COMMAND.exec(activeLines(readWorkflow(file)));
    if (hit) {
      failures.push(
        `${file}: runs a test/QA runner (${hit[0]}) - CI never runs automated QA (owner directive 2026-10-06); `
        + 'the owner tests manually and reports bugs, the agent fixes them on demand',
      );
    }
  }

  // 4. build-images is path-filtered to build inputs.
  const build = activeLines(readWorkflow('build-images.yml'));
  const buildOn = onBlock(build);
  if (!/^\s+paths:/m.test(buildOn)) {
    failures.push('build-images.yml must keep a `paths:` filter on push (runtime inputs only)');
  }
  if (/paths-ignore:/.test(buildOn)) {
    failures.push('build-images.yml must use `paths:` (not `paths-ignore:`) so the trigger list is provable');
  }
  for (const canary of ["'app/**'", "'backend/**'", "'rulebooks/**'", "'Dockerfile'"]) {
    if (!build.includes(canary)) failures.push(`build-images.yml must keep ${canary} in its push paths filter`);
  }

  // 5. The rollout workflow keeps its identity, gates and serialization.
  const deploy = activeLines(readWorkflow('production-deploy.yml'));
  const required = [
    ['name: Deploy production', 'workflow name (the watcher, triage and docs match it)'],
    ['run-name:', 'run-name that carries the deployed SHA'],
    ['group: production-deploy', 'serialized rollout concurrency group'],
    ['cancel-in-progress: false', 'rollouts must never cancel each other mid-flip'],
    ['needs: [resolve, apply-migrations]', 'the migration gate before the rollout'],
    ['release-manifest.mjs resolve', 'successful exact-SHA image and migration provenance'],
    ['release-manifest.mjs verify-api', 'source-run SQL checksum verification'],
    ['release-manifest.mjs superseded', 'immediate and safe pre-cutover descendant checks'],
    ['deploy_phase prepare', 'the health-gated preparation boundary'],
    ['deploy_phase promote', 'promotion only after CI rechecks eligibility'],
    ['name: promotion-proof', 'actual promotion evidence, not merely a successful stand-down'],
  ];
  for (const [needle, why] of required) {
    if (!deploy.includes(needle)) failures.push(`production-deploy.yml is missing ${needle} (${why})`);
  }
  if (/^\s+pull_request:/m.test(onBlock(deploy))) {
    failures.push('production-deploy.yml must never run on pull_request');
  }
  if (/(^|\s)--build(\s|$)/m.test(deploy)) {
    failures.push('production-deploy.yml must never pass --build (the VPS does not build)');
  }
  if (/sleep 30|setup-dotnet|dotnet (?:build|publish|restore|tool)/.test(activeLines(deploy))) {
    failures.push('production-deploy.yml must not recompile the API or keep a fixed settle delay');
  }
  for (const needle of ['migrations script --idempotent --no-build', 'release-manifest.mjs create',
    '--prefer-index=false', 'needs: [syntax-gate, guards, changes]', 'name: release-manifest']) {
    if (!activeLines(build).includes(needle)) failures.push(`build-images.yml must keep ${needle}`);
  }
  if (/:(?:latest)\s*$|\s(?:SRC|SOURCE)=.*:latest/m.test(activeLines(build))) {
    failures.push('build-images.yml must not publish/consume mutable latest as release provenance');
  }

  // 6. The rollout script stays pull-only.
  const rolloutScript = readFile('scripts/deploy/auto-deploy-ghcr.sh');
  const active = rolloutScript
    .split(/\r?\n/)
    .filter((line) => !/^\s*#/.test(line))
    .join('\n');
  if (!active.includes('--no-build')) failures.push('auto-deploy-ghcr.sh must keep --no-build on every start');
  if (/(docker\s+build|docker\s+compose[^\n]*\sbuild(\s|$))/m.test(active)) {
    failures.push('auto-deploy-ghcr.sh must never build on the VPS');
  }
  for (const needle of ['--pull never', 'nginx -t', 'nginx -s reload', 'rollback_routers',
    'DEPLOY_LIVE', 'prepared-', 'live-release.env']) {
    if (!active.includes(needle)) failures.push(`auto-deploy-ghcr.sh must keep ${needle}`);
  }

  // Job-scoped checks prevent a token in a comment or unrelated job masking drift.
  for (const name of ['changes', 'syntax-gate', 'guards']) {
    requireNeeds(build, name, []);
    if (/^    if:/m.test(jobBlock(build, name))) failures.push(`${name} must remain unconditional`);
  }
  for (const [name, output] of [['build-web', 'web'], ['build-api', 'api'],
    ['build-backup', 'backup'], ['build-agent-gateway', 'gateway']]) {
    requireNeeds(build, name, ['syntax-gate', 'guards', 'changes']);
    requireTokens(name, jobBlock(build, name), [
      `if: needs.changes.outputs.${output} == 'true'`,
      "push: ${{ github.event_name != 'pull_request' && !inputs.benchmark }}",
    ]);
  }
  requireNeeds(build, 'retag', ['syntax-gate', 'guards', 'changes']);
  requireNeeds(build, 'release-manifest', ['changes', 'syntax-gate', 'guards', 'retag',
    'build-web', 'build-api', 'build-backup', 'build-agent-gateway', 'language-checks']);
  requireNeeds(deploy, 'apply-migrations', ['resolve']);
  requireNeeds(deploy, 'deploy', ['resolve', 'apply-migrations']);
  if (/qa-smoke|qa-gate|QA Smoke/.test(build + deploy)) {
    failures.push('QA Smoke must remain outside the production critical path');
  }
  requireTokens('build-images.yml', build, ['group: build-${{ github.sha }}', 'cancel-in-progress: false']);
  requireTokens('changes', jobBlock(build, 'changes'), [
    'release-manifest.mjs detect', 'reuse_matrix: ${{ steps.detect.outputs.reuse_matrix }}',
    'REBUILD_ALL: ${{ inputs.rebuild_all || inputs.benchmark || false }}',
  ]);
  if (!/^\s*run: node scripts\/deploy\/release-manifest\.mjs detect\s*$/m.test(jobBlock(build, 'changes'))) {
    failures.push('changes must execute successful-ancestor detection, not merely mention it');
  }
  requireTokens('syntax-gate', jobBlock(build, 'syntax-gate'), [
    'fetch-depth: 2', 'node scripts/ship/pre-push-gate.mjs --ci',
  ]);
  requireTokens('guards', jobBlock(build, 'guards'), [
    'node scripts/deploy/verify-pipeline-contract.mjs',
  ]);
  if (QA_COMMAND.test(jobBlock(build, 'guards'))) {
    failures.push('guards must remain static deployment checks, with no automated test runner');
  }
  const retag = jobBlock(build, 'retag');
  requireTokens('retag', retag, [
    "needs.changes.outputs.reuse_count != '0'", "!inputs.benchmark",
    'matrix: ${{ fromJSON(needs.changes.outputs.reuse_matrix) }}',
    'imagetools create --prefer-index=false', 'test "$actual" = "$EXPECTED_DIGEST"',
  ]);
  if (/docker (?:pull|build\b|buildx build)/.test(retag)) {
    failures.push('retag must remain registry-only (no image download or rebuild)');
  }
  requireTokens('build-web', jobBlock(build, 'build-web'), [
    "if: ${{ github.event_name != 'pull_request' && !inputs.benchmark }}",
    'cache-source: .build-cache/pnpm', 'cache-target: /root/.local/share/pnpm/store',
    'cache-source: .build-cache/next', 'cache-target: /app/.next/cache',
    'skip-extraction: true', 'type=gha,scope=web', 'type=gha,mode=max,scope=web',
    'cleanup: ${{ runner.environment != \'github-hosted\' }}',
    '--output type=local,dest=.build-cache/next,platform-split=false',
  ]);
  const api = jobBlock(build, 'build-api');
  requireTokens('build-api', api, [
    'dotnet publish backend/src/OetLearner.Api/OetLearner.Api.csproj',
    '/p:UseAppHost=false', '/p:ProduceReferenceAssembly=true',
    'migrations script --idempotent --no-build --configuration Release',
    'referencesChecksum:$referencesChecksum', 'name: api-release-${{ github.sha }}',
    'file: ./backend/Dockerfile.runtime', 'type=gha,scope=api', 'type=gha,mode=max,scope=api',
  ]);
  if (/dotnet build backend\/src\/OetLearner\.Api|setup-node|pnpm .*build/.test(api)) {
    failures.push('build-api must publish once, not rebuild the API or frontend separately');
  }
  // CI runs only the language checks (owner directive 2026-10-08); the Writing test gates are gone.
  requireTokens('language-checks', jobBlock(build, 'language-checks'), [
    'pnpm exec tsc --noEmit', 'pnpm run lint',
  ]);
  if (/writing-model-answer-gate|writing-regression-gate/.test(build)) {
    failures.push('the removed Writing test gates must not return to build-images.yml');
  }
  requireTokens('release-manifest', jobBlock(build, 'release-manifest'), [
    "github.event_name != 'pull_request' && !inputs.benchmark",
    "!contains(needs.*.result, 'failure')", "!contains(needs.*.result, 'cancelled')",
    'release-manifest.mjs create', 'name: release-manifest',
  ]);

  requireTokens('Dockerfile', activeLines(readFile('Dockerfile')), [
    'RUN --mount=type=cache,target=/root/.local/share/pnpm/store',
    'RUN --mount=type=cache,target=/app/.next/cache pnpm run build',
    'COPY --from=builder --exclude=server.js --exclude=.next /app/.next/standalone ./',
    'COPY --from=builder --chown=nextjs:nodejs /app/.next/standalone/.next ./.next',
    'sha256sum -cs /tmp/standalone.sha256', 'WEB_RUNTIME_BYTES_AND_OWNERS_OK',
  ]);
  requireTokens('backend/Dockerfile.runtime', activeLines(readFile('backend/Dockerfile.runtime')), [
    'COPY --exclude=OetLearner.Api.* backend/publish ./',
    'COPY backend/publish/OetLearner.Api.* ./',
    'RUN --mount=type=bind,source=backend/publish,target=/published',
    'sha256sum --check --quiet /tmp/published.sha256',
  ]);
  requireTokens('auto-deploy-ghcr.sh', active, [
    'service_matches()', 'config --hash "$service"',
    '[ "$desired_hash" = "$actual_hash" ]', '[ "$actual_image" = "$desired_image" ]',
    'if service_matches "$service" "$container" "$image"; then', 'DEPLOY_REUSE service=',
    'compose "$target_slot" config | sha256sum',
    'head -n1 "$pending")" = "$identity"',
  ]);

  const ship = readFile('scripts/ship/ship.mjs').replace(/^\s*\/\/.*$/gm, '');
  requireTokens('ship.mjs', ship, [
    'validateReleaseOptions(flags);', 'if (lockIsActive(existing))', 'await waitForLock(paths);',
    'requireKnownVisibility(repoVisibility())',
    'requireActiveRunList(ghJson(', 'let watchStatus = runWatcher(pushed.sha,',
    'const recorded = recordEvidence(pushed.sha);', 'if (!recorded)',
    // Private by default + parallel shipping (owner directive 2026-12-01).
    'await maybeFlipPrivate()', 'joinWindow(SESSION);', 'startGuard();', 'SHIP_STAYS_PRIVATE', 'SHIP_PUSH_STARTED_AT',
    "writeJson(paths.lock, lock, { exclusive: true })", 'renameSync(temporary, file)',
    'refusing to treat unreadable state as absent', 'SHIP_REMOTE_HOLDER_REGISTERED',
    'if (readRemoteHolders().length)', 'releaseRemoteHolder(SESSION)',
  ]);
  const watcher = activeLines(readFile('scripts/ship/watch-deploy.ps1'));
  requireTokens('watch-deploy.ps1', watcher, [
    "throw 'SkipVpsSsh is forbidden:", "Only Deploy production can verify",
    'SHIP-WATCH_NOTHING_TO_DEPLOY', 'SHIP-WATCH_PUSH_TO_VERIFIED_LIVE',
    'SERVING_IMAGE_OK=', 'wrapper must own the visibility lease and evidence.',
  ]);
  for (const entrypoint of ['CLAUDE.md', 'GEMINI.md']) {
    if (!/^@(?:\.\/)?AGENTS\.md\s*$/m.test(readFile(entrypoint))) {
      failures.push(`${entrypoint} must import the canonical AGENTS.md contract`);
    }
  }
  for (const entrypoint of ['.github/copilot-instructions.md', 'CONTRIBUTING.md', 'agent-console/etc/MANUAL.md']) {
    if (!readFile(entrypoint).includes('AGENTS.md')) failures.push(`${entrypoint} must reference AGENTS.md`);
  }
  requireTokens('agent-console/src/config.ts', readFile('agent-console/src/config.ts'), [
    "deployWorkflowFile !== 'production-deploy.yml'", 'alternate rollout paths are forbidden',
  ]);
  requireTokens('agent-console/src/ship.ts', readFile('agent-console/src/ship.ts'), [
    'if (holders.length > 0 || await this.activeRunCount(env) > 0)',
    'Cannot verify ${status} Actions; refusing a private flip.',
    'Cannot verify repository visibility.', 'Cannot verify lease holders;',
  ]);
  requireTokens('AGENTS.md', readFile('AGENTS.md'), [
    'Mandatory accelerated baseline', '510.240', 'pnpm run ship', 'PRIVATE BY DEFAULT',
  ]);

  // 10. Owner Fleet (owner directive 2026-10-05). The release stays exactly four components: a
  // fifth would break every historical manifest (validateManifest requires all four) and the
  // measured 510.240 s graph. Changing that is a visible edit of this line, with the owner.
  requireTokens('scripts/deploy/release-manifest.mjs', readFile('scripts/deploy/release-manifest.mjs'), [
    "export const COMPONENTS = ['web', 'api', 'db-backup', 'agent-gateway'];",
  ]);
  // The rules below are existence-conditional: nothing is required until fleet.yml or
  // platform/** exists, so this checker passes before the fleet does.
  const platformFiles = listFiles('platform');
  if (files.includes('fleet.yml')) failures.push(...fleetWorkflowFailures(readWorkflow('fleet.yml')));
  if (files.includes('fleet.yml') || platformFiles.length > 0) {
    requireTokens('AGENTS.md', readFile('AGENTS.md'), ['Owner Fleet exception']);
  }
  failures.push(...platformSourceFailures(platformFiles, readFile));

  return failures;
}

/** Text files under a repo-relative directory, forward-slash paths. Empty when it does not exist. */
export function listTextFiles(rootDir, relativeDir) {
  const found = [];
  const walk = (relative) => {
    const absolute = join(rootDir, relative);
    if (!existsSync(absolute) || !statSync(absolute).isDirectory()) return;
    for (const entry of readdirSync(absolute, { withFileTypes: true })) {
      const child = `${relative}/${entry.name}`;
      if (entry.isDirectory()) {
        if (!SCAN_SKIP_DIRS.has(entry.name)) walk(child);
      } else if (entry.isFile() && !SCAN_BINARY.test(entry.name) && statSync(join(rootDir, child)).size <= SCAN_MAX_BYTES) {
        found.push(child);
      }
    }
  };
  walk(relativeDir);
  return found.sort();
}

/** Scan a checkout. Shared by the CLI and the pre-push gate. */
/**
 * Claude Max route, as static source scans (owner directive 2026-10-02, HARD ENFORCED). Ported on
 * 2026-10-08 from the deleted xUnit source scans (WritingMaxAlwaysOnTests, SpeakingMaxAlwaysOnTests),
 * so the rule still fails the gate without a test runner. The runtime selector and circuit tests
 * were deleted with the rest of the test code and are no longer enforced by CI.
 */
export function maxRouteFailures(repoRoot = root) {
  const failures = [];
  const apiRoot = join(repoRoot, 'backend', 'src', 'OetLearner.Api');
  const markerWrite = /WritingAiClaudeQuotaExceededUntil\s*=(?!=)\s*([^;,}\r\n]*)/g;
  const removedApis = /RecordClaudeQuotaSignal|RecordClaudeCooldown|GetClaudeReadiness/;
  for (const file of listCsFiles(apiRoot)) {
    const relativePath = relative(apiRoot, file).split(sep).join('/');
    const source = readFileSync(file, 'utf8');
    const migration = relativePath.startsWith('Data/Migrations/');
    for (const write of source.matchAll(markerWrite)) {
      const value = write[1].trim();
      if (migration) continue;
      // The admin endpoint may only CLEAR the retired marker, never set it.
      if (relativePath === 'Endpoints/AiUsageAdminEndpoints.cs' && value === 'null') continue;
      failures.push(`${relativePath}: writes WritingAiClaudeQuotaExceededUntil = ${value} (the retired Max marker)`);
    }
    const removed = source.match(removedApis);
    if (removed) failures.push(`${relativePath}: ${removed[0]} (a removed Max routing API)`);
  }

  const selector = join(apiRoot, 'Services', 'Writing', 'WritingSubscriptionSelector.cs');
  const selectorText = existsSync(selector) ? readFileSync(selector, 'utf8') : '';
  const selectorAt = selectorText.indexOf('public sealed class WritingSubscriptionSelector');
  if (selectorAt < 0) {
    failures.push('WritingSubscriptionSelector.cs: the selector class is missing');
  } else {
    // Utilisation can only come from the quota snapshot, so "Snapshot" covers the weekly estimate.
    const selectorClass = selectorText.slice(selectorAt);
    for (const forbidden of ['Codex', 'ProviderMode', 'QuotaExceeded', 'Snapshot', 'FailoverPct', 'WarnPct',
      'Readiness', 'ClaudeApi', 'RuntimeSettings', 'IRuntimeSettingsProvider']) {
      if (selectorClass.includes(forbidden)) failures.push(`WritingSubscriptionSelector routes on ${forbidden} (Max is never skipped)`);
    }
  }

  // The Speaking pin: blank means Max, never "off".
  const options = readFileSync(join(apiRoot, 'Configuration', 'SpeakingGradingOptions.cs'), 'utf8');
  if (!/_pinnedProviderCode\s*=\s*WritingSubscriptionProviders\.Claude\s*;/.test(options)) {
    failures.push('SpeakingGradingOptions.cs: the pin backing field must start on writing-claude-sub');
  }
  if (!/IsNullOrWhiteSpace\(value\)\s*\?\s*WritingSubscriptionProviders\.Claude/.test(options)) {
    failures.push('SpeakingGradingOptions.cs: a blank pin must map to writing-claude-sub');
  }
  if (/PinnedProviderCode\s*\{\s*get;\s*set;\s*\}/.test(options)) {
    failures.push('SpeakingGradingOptions.cs: an auto-property would let a blank pin turn Max off');
  }
  if (/_pinnedProviderCode\s*=\s*(string\.Empty|"")/.test(options)) {
    failures.push('SpeakingGradingOptions.cs: an empty initialiser would let a blank pin turn Max off');
  }
  const appsettings = readFileSync(join(apiRoot, 'appsettings.json'), 'utf8');
  if (!/"PinnedProviderCode"\s*:\s*"writing-claude-sub"/.test(appsettings)) {
    failures.push('appsettings.json: PinnedProviderCode must be writing-claude-sub');
  }

  // Owner-set order (amended rule, 2026-10-09; permanent order confirmed 2026-10-15). The saved order has exactly
  // ONE writer, nothing a run observes may reach it, and the built-in default order starts with the paid Anthropic
  // API while keeping a Claude Max hop present AND enabled (API first, Max never off).
  const orderWriter = /AiPipelineStages\.(Add|Remove|Update)\s*\(|AiPipelineStageRevisions\.(Add|Remove|Update)\s*\(|\.ChainJson\s*=(?!=)/;
  for (const file of listCsFiles(apiRoot)) {
    const relativePath = relative(apiRoot, file).split(sep).join('/');
    if (relativePath.startsWith('Data/Migrations/') || relativePath === 'Services/AiPipeline/AiPipelineStore.cs') continue;
    if (orderWriter.test(readFileSync(file, 'utf8'))) {
      failures.push(`${relativePath}: writes the saved AI pipeline order (only Services/AiPipeline/AiPipelineStore.cs may)`);
    }
  }
  const pipelineModels = join(apiRoot, 'Services', 'AiPipeline', 'AiPipelineModels.cs');
  const modelsText = existsSync(pipelineModels) ? readFileSync(pipelineModels, 'utf8') : '';
  for (const stage of ['WritingGrade', 'SpeakingGrade']) {
    if (!new RegExp(`AiPipelineStageKeys\\.${stage}\\s*=>\\s*\\[\\s*new\\(ClaudeApiProvider`).test(modelsText)) {
      failures.push(`AiPipelineModels.cs: the built-in ${stage} order must start with the Anthropic API (ClaudeApiProvider)`);
    }
    const blockMatch = modelsText.match(new RegExp(`AiPipelineStageKeys\\.${stage}\\s*=>\\s*\\[([\\s\\S]*?)\\]`));
    const block = blockMatch ? blockMatch[1] : '';
    if (!/new\(MaxProvider,\s*ClaudeModel,\s*true,/.test(block)) {
      failures.push(`AiPipelineModels.cs: the built-in ${stage} order must keep an enabled Claude Max hop (MaxProvider)`);
    }
  }
  const storeText = existsSync(join(apiRoot, 'Services', 'AiPipeline', 'AiPipelineStore.cs'))
    ? readFileSync(join(apiRoot, 'Services', 'AiPipeline', 'AiPipelineStore.cs'), 'utf8') : '';
  if (/AiUsageRecords|AiCircuit|WritingSubscriptionQuota|RuntimeSettings/.test(storeText)) {
    failures.push('AiPipelineStore.cs: the order store must not read usage, circuit, quota or runtime-settings data');
  }
  return failures;
}

/**
 * The checkout model, as static source scans (owner directive 2026-10-25, payment checkout incident;
 * PERMANENT, HARD ENFORCED). The incident: a candidate saw only "Card & wallet - Whop (MAIN), Fawaterak" with no
 * Pay inside Egypt and no UK bank transfer, because the checkout page branched the whole payment structure on the
 * product being bought. This scan runs in `pnpm run pipeline:check` (the `guards` job and `ship:gate`), so no push
 * can reintroduce it. It is a static source scan, not a test runner: CI still runs no tests of any kind.
 *
 * The model: Pay globally, Pay inside Egypt and UK bank transfer are ALWAYS offered, for every product; the
 * primary-gateway setting controls the order and default selection inside a category and nothing else.
 */
export function checkoutRouteFailures(repoRoot = root) {
  const failures = [];
  const read = (relativePath) => {
    const path = join(repoRoot, ...relativePath.split('/'));
    return existsSync(path) ? readFileSync(path, 'utf8') : null;
  };

  const model = read('lib/billing/checkout-routes.ts');
  const region = read('components/checkout/checkout-pay-region.tsx');
  const page = read('app/checkout/review/page.tsx');
  if (model === null) failures.push('lib/billing/checkout-routes.ts: the checkout route model is missing');
  if (region === null) failures.push('components/checkout/checkout-pay-region.tsx: the route component is missing');
  if (page === null) failures.push('app/checkout/review/page.tsx: the checkout page is missing');

  if (model !== null) {
    for (const [id, title] of [['global', 'Pay globally'], ['egypt', 'Pay inside Egypt'], ['uk', 'UK bank transfer']]) {
      if (!new RegExp(`id:\\s*'${id}',\\s*title:\\s*'${title}'`).test(model)) {
        failures.push(`checkout-routes.ts: CHECKOUT_ROUTES must define the "${title}" category (id '${id}')`);
      }
    }
    if (/\.(filter|find)\([^)]*(whop|fawaterak|isPrimary|badge)/i.test(model.replace(/\/\*[\s\S]*?\*\//g, ''))) {
      failures.push('checkout-routes.ts: a payment category must never be decided by a gateway name, MAIN or priority');
    }
  }

  if (region !== null) {
    if (!/CHECKOUT_ROUTES\.map\(/.test(region)) {
      failures.push('checkout-pay-region.tsx: must render every category from CHECKOUT_ROUTES');
    }
    for (const retired of ['hideOfflineRoutes', 'isAiPackage', 'return <div>{children}</div>']) {
      if (region.includes(retired)) {
        failures.push(`checkout-pay-region.tsx: "${retired}" would hide payment categories (the 25 Oct 2026 card-only incident)`);
      }
    }
    if (!/<UkBankTransfer[^>]*defaultOpen/.test(region) || !/<EgyptPaymentMethods/.test(region)) {
      failures.push('checkout-pay-region.tsx: must render the UK bank transfer and the Egypt local methods');
    }
  }

  if (page !== null) {
    if (!/from '@\/lib\/billing\/checkout-routes'/.test(page)) {
      failures.push('checkout/review/page.tsx: must take the payment categories from lib/billing/checkout-routes');
    }
    if (!/<CheckoutPayRegion/.test(page)) {
      failures.push('checkout/review/page.tsx: must render <CheckoutPayRegion> for every product');
    }
    for (const retired of ['isAiPackageCheckout', 'hideOfflineRoutes']) {
      if (page.includes(retired)) {
        failures.push(`checkout/review/page.tsx: "${retired}" branches the payment structure on the product (the 25 Oct 2026 card-only incident)`);
      }
    }
    if (/startsWith\(\s*['"]pkg_['"]\s*\)/.test(page)) {
      failures.push("checkout/review/page.tsx: must not branch on a 'pkg_' product code; every product gets every category");
    }
    if (/\bcatch\s*\{\s*return \[\];/.test(page)) {
      failures.push('checkout/review/page.tsx: a failed gateway lookup must be reported, not swallowed as "no gateways"');
    }
  }

  const catalog = read('backend/src/OetLearner.Api/Services/Billing/PaymentGatewayCatalog.cs');
  if (catalog !== null) {
    const at = catalog.indexOf('public static List<PaymentGatewayToggle> LiveInOrder(');
    const block = at < 0 ? '' : catalog.slice(at, at + 700);
    if (at < 0) failures.push('PaymentGatewayCatalog.cs: the shared LiveInOrder rule is missing');
    if (/IsPrimary/.test(block)) failures.push('PaymentGatewayCatalog.cs: the live gateway list must never be decided by the IsPrimary flag (priority is order only)');
  }

  const manual = read('backend/src/OetLearner.Api/Services/Billing/ManualPaymentService.cs');
  if (manual !== null) {
    if (manual.includes('cannot be purchased via bank transfer or payment proof')) {
      failures.push('ManualPaymentService.cs: AI packages must be payable offline too (owner directive 2026-10-25)');
    }
    if (!manual.includes('IOfflineOrderFulfilment')) {
      failures.push('ManualPaymentService.cs: an approved offline payment for a package must be fulfilled through IOfflineOrderFulfilment');
    }
  }
  const program = read('backend/src/OetLearner.Api/Program.cs');
  if (program !== null && !program.includes('IOfflineOrderFulfilment')) {
    failures.push('Program.cs: IOfflineOrderFulfilment must be registered');
  }

  // Gateway of record (owner bug report 9 Dec 2026, docs/BILLING.md section 19): a payment is recorded on the gateway that
  // CONFIRMED the money. The webhook path must apply the one pure rule, look the transaction up by the event's own gateway first,
  // fail closed on a gateway mismatch, and void the abandoned attempt once the order is paid.
  const services = 'backend/src/OetLearner.Api/Services/';
  const gatewayOfRecord = read(`${services}Billing/PaymentGatewayOfRecord.cs`);
  const webhooks = read(`${services}LearnerService.PaymentWebhooks.cs`);
  const billingPartial = read(`${services}LearnerService.Billing.cs`);
  const fulfilmentPartial = read(`${services}LearnerService.Fulfillment.cs`);
  if (gatewayOfRecord === null) failures.push('PaymentGatewayOfRecord.cs: the gateway-of-record rule is missing');
  if (webhooks !== null) {
    if (!webhooks.includes('ApplyGatewayOfRecordAsync(')) {
      failures.push('LearnerService.PaymentWebhooks.cs: ApplyVerifiedPaymentWebhookEventAsync must apply the gateway-of-record rule (a Whop payment was recorded as Fawaterak, 9 Dec 2026)');
    }
    if (!webhooks.includes('FindWebhookPaymentTransactionAsync(')
      || /FirstOrDefaultAsync\(\s*x\s*=>\s*x\.GatewayTransactionId\s*==\s*gatewayTransactionId/.test(webhooks)) {
      failures.push('LearnerService.PaymentWebhooks.cs: the transaction of a webhook event must be found by FindWebhookPaymentTransactionAsync (the event\'s own gateway first), never an unordered first match');
    }
  }
  if (billingPartial !== null && !billingPartial.includes('payment_gateway_mismatch')) {
    failures.push('LearnerService.Billing.cs: EnsureWebhookMatchesAuthoritativeOrder must fail closed (payment_gateway_mismatch) when the event gateway is not the transaction gateway');
  }
  if (fulfilmentPartial !== null && !fulfilmentPartial.includes('VoidSupersededIntentsAsync(')) {
    failures.push('LearnerService.Fulfillment.cs: ApplyCheckoutCompletionAsync must void the other open checkout attempts of a paid order');
  }

  const sw = read('public/sw.js');
  if (sw !== null && !/CHECKOUT_CONFIG_API\s*=\s*\/[^\n]*payment-gateways/.test(sw)) {
    failures.push('public/sw.js: the payment gateway lists must never be cached (a stale list decides which routes a learner sees)');
  }
  return failures;
}

/**
 * Study-plan links must open a real page (30 Nov 2026 incident: every Reading task of a study plan opened "HTTP 404",
 * and expert-review and pronunciation tasks pointed at pages that never existed). Every route written in
 * StudyPlanRoutes.cs must match an app/**\/page.tsx, and the plan code may not write routes of its own.
 * A static source scan, not a test runner.
 */
export function studyPlanRouteFailures(repoRoot = root) {
  const failures = [];
  const services = join(repoRoot, 'backend', 'src', 'OetLearner.Api', 'Services');
  const routesPath = join(services, 'StudyPlan', 'StudyPlanRoutes.cs');
  const appDir = join(repoRoot, 'app');
  if (!existsSync(services) || !existsSync(appDir)) return failures;
  if (!existsSync(routesPath)) return ['StudyPlanRoutes.cs: the one place study-plan links are built is missing'];

  const pages = [];
  const walk = (folder, segments) => {
    for (const entry of readdirSync(folder, { withFileTypes: true })) {
      if (entry.isDirectory()) {
        walk(join(folder, entry.name), /^\(.*\)$/.test(entry.name) ? segments : [...segments, entry.name]);
      } else if (entry.name === 'page.tsx') {
        pages.push(segments);
      }
    }
  };
  walk(appDir, []);
  const opens = (route) => {
    const wanted = route.split('/').filter(Boolean);
    return pages.some((page) => page.length === wanted.length && page.every((part, i) => part.startsWith('[') || part === wanted[i]));
  };

  // The Retired() map lists the dead links older plans stored, so it is the one block allowed to name missing pages.
  const routes = readFileSync(routesPath, 'utf8').split('private static string? Retired(')[0];
  for (const [, literal] of routes.matchAll(/"(\/[^"\s]*)"/g)) {
    if (!opens(literal.replace(/\{[^}]*\}/g, 'x'))) {
      failures.push(`StudyPlanRoutes.cs: "${literal}" has no page under app/; a plan task would open a 404`);
    }
  }
  for (const file of [
    'StudyPlan/ContentPicker.cs',
    'StudyPlan/StudyPlanGenerator.cs',
    'LearnerService.StudyPlan.cs',
    '../Endpoints/StudyPlanTemplateAdminEndpoints.cs',
  ]) {
    const path = join(services, ...file.split('/'));
    if (existsSync(path) && /"\/(reading|listening|writing|speaking|mocks?|recalls|vocabulary|pronunciation)\b/.test(readFileSync(path, 'utf8'))) {
      failures.push(`${file}: build study-plan links in StudyPlanRoutes.cs, not here`);
    }
  }
  return failures;
}

function listCsFiles(dir) {
  const out = [];
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.isDirectory()) {
      if (entry.name === 'bin' || entry.name === 'obj') continue;
      out.push(...listCsFiles(join(dir, entry.name)));
    } else if (entry.name.endsWith('.cs')) {
      out.push(join(dir, entry.name));
    }
  }
  return out;
}

export function scanRepo(rootDir = root) {
  const workflows = join(rootDir, '.github', 'workflows');
  const readFile = (relativeFile) => {
    const path = join(rootDir, relativeFile);
    return existsSync(path) ? readFileSync(path, 'utf8') : '';
  };
  return [...checkContract({
    listWorkflows: () =>
      readdirSync(workflows)
        .filter((file) => file.endsWith('.yml') || file.endsWith('.yaml'))
        .sort(),
    readWorkflow: (file) => readFile(join('.github', 'workflows', file)),
    readFile,
    listFiles: (relativeDir) => listTextFiles(rootDir, relativeDir),
  }), ...maxRouteFailures(rootDir), ...checkoutRouteFailures(rootDir), ...studyPlanRouteFailures(rootDir),
  ...repoSecretFailures(listTrackedFiles(rootDir), (file) => readTrackedText(rootDir, file))];
}

export function main() {
  const failures = scanRepo(root);

  if (failures.length) {
    console.error('[pipeline-contract] FAILED');
    for (const failure of failures) console.error(`  - ${failure}`);
    return 1;
  }
  console.log(
    '[pipeline-contract] OK: mandatory accelerated reuse/cache/runtime path, verified ship completion, inherited agent contract, single pull-only rollout.',
  );
  return 0;
}

const invoked = process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href;
if (invoked) process.exitCode = main();
