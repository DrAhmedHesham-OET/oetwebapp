#!/usr/bin/env node
/**
 * One-command ship, safe for several AI agents shipping in parallel.
 *
 *   pnpm run ship                       full flow (lock -> rebase -> gate -> window
 *                                       -> push -> unlock -> watch -> record -> private)
 *   pnpm run ship -- --no-push          lock + rebase + gate, without release
 *   pnpm run ship -- --dry-run          gate + report, no git/visibility mutation
 *   pnpm run ship -- --sha <sha>        watch an existing SHA (skip rebase/push)
 *   pnpm run ship -- --status           show lock / holders / visibility state
 *   pnpm run ship -- --open-window      public for a manual workflow dispatch (10 min, auto-closes)
 *   pnpm run ship -- --close-window     private now, if nobody and no run still needs public
 *   pnpm run ship -- --release-lease    release this session's public-window holder
 *
 * Concurrency model (owner directives 2026-10-03 and 2026-12-01):
 * - One ship LOCK per repository (shared by every linked worktree through
 *   <git-common-dir>/ax-ship/) covers only the short critical sections: rebase,
 *   gate, push, evidence and every visibility change. Other sessions QUEUE for
 *   it; the deploy watch runs without it, so several agents ship at once.
 * - PRIVATE BY DEFAULT: the repo is public only while a push or dispatch needs
 *   hosted runners. A push that starts no workflow never goes public.
 * - Every session that needs public adds itself to PUBLIC_WINDOW_HOLDERS
 *   (shared with the console). The last one out flips private, and only when no
 *   Actions run is queued, pending or in progress.
 * - A detached guard closes the window when a ship is killed or a run outlives it.
 * - GitHub itself serializes production rollouts (workflow concurrency);
 *   builds of different SHAs run in parallel by design. A push may therefore be
 *   SUPERSEDED by a newer push before its deploy runs - the newer commit contains
 *   it, and watch-deploy.ps1 follows the newer run instead of failing.
 *
 * Compute policy (AGENTS.md): this script performs git/gh/host commands and the
 * seconds-long static ship gate. It never builds, tests, lints or installs.
 */
import { execFileSync, spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { hostname } from 'node:os';
import { dirname, isAbsolute, join, posix, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { onBlock } from '../deploy/verify-pipeline-contract.mjs';

const self = fileURLToPath(import.meta.url);
const root = resolve(dirname(self), '../..');
let workdir = root; // the guard moves to the primary checkout, so a worktree can still be removed
const LOCK_TTL_MS = 30 * 60 * 1000;
const LOCK_WAIT_MS = 20 * 60 * 1000;
const LOCK_POLL_MS = 5 * 1000;
const HEARTBEAT_MS = 60 * 1000;
const RUN_CREATION_MS = 60 * 1000; // GitHub must have created a push's runs before a private flip
const DISPATCH_WINDOW_MS = 10 * 60 * 1000;
const GUARD_POLL_MS = 60 * 1000;
const GUARD_MAX_MS = 12 * 60 * 60 * 1000;
const BASE_BRANCH = 'main';
const HOLDERS_VARIABLE = 'PUBLIC_WINDOW_HOLDERS';
const SESSION = process.env.AX_SHIP_SESSION || `${hostname()}#${process.pid}`;
const ADMIN_LOGIN_HINT = 'Visibility changes need an admin gh login: a GH_TOKEN environment variable overrides the stored login, and a non-admin token gets HTTP 404.';

// ------------------------------------------------------------------ helpers

export function parseRepoSlug(remoteUrl) {
  const value = String(remoteUrl ?? '').trim();
  const match = /github\.com[:/]([^/]+\/[^/]+?)(?:\.git)?$/i.exec(value);
  return match ? match[1] : null;
}

export function parseUpdatedAt(source) {
  const match = /^Updated:\s*(\S+)/m.exec(String(source ?? ''));
  if (!match) return null;
  const parsed = new Date(match[1]);
  return Number.isNaN(parsed.getTime()) ? null : parsed;
}

/**
 * The documented ledger conflict rule: keep the side with the newer
 * `Updated:` block wholesale (scripts/agent/README.md). Returns the winning
 * source plus which side won, or null when neither side is parseable.
 */
export function pickNewerLedger(a, b) {
  const aDate = parseUpdatedAt(a);
  const bDate = parseUpdatedAt(b);
  if (!aDate && !bDate) return null;
  if (aDate && (!bDate || aDate >= bDate)) return { source: a, side: 'a' };
  return { source: b, side: 'b' };
}

export function leaseIsActive(lease, now = Date.now()) {
  if (!lease || typeof lease !== 'object') return false;
  const expires = Date.parse(String(lease.expiresAt ?? ''));
  return Number.isFinite(expires) && expires > now;
}

// --------------------------------------------------------------- git / gh

function git(args, { allowFail = false, cwd = workdir } = {}) {
  try {
    return execFileSync('git', args, {
      cwd,
      windowsHide: true,
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'pipe'],
      maxBuffer: 64 * 1024 * 1024,
    }).trim();
  } catch (error) {
    if (allowFail) return null;
    throw new Error(`git ${args.join(' ')} failed: ${String(error.stderr ?? error.message).trim()}`);
  }
}

function gh(args, { allowFail = true, allowNotFound = false } = {}) {
  const result = spawnSync('gh', args, {
    cwd: workdir,
    windowsHide: true,
    encoding: 'utf8',
    stdio: ['ignore', 'pipe', 'pipe'],
    maxBuffer: 64 * 1024 * 1024,
  });
  if (result.status !== 0) {
    if (allowNotFound && /\bHTTP 404\b/.test(String(result.stderr))) return null;
    if (allowFail) return null;
    throw new Error(`gh ${args.join(' ')} failed: ${String(result.stderr ?? '').trim()}`);
  }
  return String(result.stdout ?? '').trim();
}

function ghJson(args, { allowNotFound = false } = {}) {
  const raw = gh(args, { allowFail: false, allowNotFound });
  if (raw === null && allowNotFound) return undefined;
  try {
    return JSON.parse(raw);
  } catch {
    throw new Error(`gh ${args.join(' ')} returned invalid JSON; refusing an unverified visibility decision`);
  }
}

export function statePaths() {
  const common = git(['rev-parse', '--git-common-dir']);
  const base = isAbsolute(common) ? common : resolve(workdir, common);
  const stateDir = join(base, 'ax-ship');
  return {
    dir: stateDir,
    lock: join(stateDir, 'lock.json'),
    primary: dirname(base),
  };
}

export function readJson(file) {
  try {
    const value = JSON.parse(readFileSync(file, 'utf8'));
    if (!value || typeof value !== 'object' || Array.isArray(value)
      || !['session', 'host'].every((key) => typeof value[key] === 'string' && value[key].length > 0)
      || !Number.isInteger(value.pid) || value.pid <= 0
      || typeof value.expiresAt !== 'string'
      || !Number.isFinite(Date.parse(value.expiresAt))) {
      throw new Error('Invalid ship-state fields');
    }
    return value;
  } catch (error) {
    if (error?.code === 'ENOENT') return null;
    throw new Error(`Cannot verify ship state ${file}; refusing to treat unreadable state as absent.`);
  }
}

export function writeJson(file, value, { exclusive = false } = {}) {
  mkdirSync(dirname(file), { recursive: true });
  const contents = `${JSON.stringify(value, null, 2)}\n`;
  if (exclusive) {
    writeFileSync(file, contents, { flag: 'wx' });
    return;
  }
  const temporary = `${file}.${process.pid}.tmp`;
  writeFileSync(temporary, contents, { flag: 'wx' });
  try {
    renameSync(temporary, file);
  } finally {
    if (existsSync(temporary)) rmSync(temporary, { force: true });
  }
}

// ------------------------------------------------------------------- lock

/** Is a process with this pid alive on THIS host? EPERM means "alive, not ours". */
function processIsAlive(pid) {
  if (!Number.isInteger(pid) || pid <= 0) return false;
  try {
    process.kill(pid, 0);
    return true;
  } catch (error) {
    return error?.code === 'EPERM';
  }
}

export function lockIsActive(lock, { host = hostname(), alive = processIsAlive, now = Date.now() } = {}) {
  if (!lock || typeof lock !== 'object') return false;
  return lock.host === host ? alive(Number(lock.pid)) : leaseIsActive(lock, now);
}

export function deadLocalHolders(holders, { host = hostname(), alive = processIsAlive, own = SESSION, now = Date.now() } = {}) {
  // ponytail: a WSL distro shares the Windows hostname but has its own pid namespace,
  // so its live ship would look dead here; give WSL ships a distinct AX_SHIP_SESSION if that is ever used.
  return holders.filter((holder) => {
    if (holder === own) return false;
    const dispatch = /^window:(\d+):/.exec(holder);
    if (dispatch) return Number(dispatch[1]) <= now;
    const match = /^(.+)#(\d{1,10})$/.exec(holder);
    return Boolean(match) && match[1] === host && Number(match[2]) > 0 && !alive(Number(match[2]));
  });
}

/** One attempt: the lock when taken (or already ours), null while someone else holds or recovers it. */
export function tryLock(paths) {
  const existing = readJson(paths.lock);
  // Synchronous git commands can delay the heartbeat; a live local owner retains
  // its lock even after the TTL.
  if (existing) {
    if (existing.session === SESSION && existing.pid === process.pid) return existing;
    if (lockIsActive(existing)) return null;
    // A verified dead owner is recovered under a second exclusive file, re-reading
    // inside it, so nobody can delete a lock another session has just taken.
    const recovery = `${paths.lock}.recover`;
    try {
      writeFileSync(recovery, `${process.pid}\n`, { flag: 'wx' });
    } catch (error) {
      if (error?.code === 'EEXIST') return null;
      throw error;
    }
    try {
      const current = readJson(paths.lock);
      if (current && !lockIsActive(current)) {
        rmSync(paths.lock, { force: true });
        console.log(`SHIP_LOCK_RECOVERED dead owner ${current.session}`);
      }
    } finally {
      rmSync(recovery, { force: true });
    }
  }
  const now = Date.now();
  const lock = {
    session: SESSION,
    pid: process.pid,
    host: hostname(),
    startedAt: new Date(now).toISOString(),
    expiresAt: new Date(now + LOCK_TTL_MS).toISOString(),
  };
  try {
    writeJson(paths.lock, lock, { exclusive: true });
  } catch (error) {
    if (error?.code === 'EEXIST') return null;
    throw error;
  }
  return lock;
}

/** Queue for the lock; another session's critical section takes seconds to a few minutes. */
async function waitForLock(paths, waitMs = LOCK_WAIT_MS) {
  const deadline = Date.now() + waitMs;
  let unreadable = 0;
  let announced = '';
  for (;;) {
    try {
      const lock = tryLock(paths);
      if (lock) return lock;
      const holder = readJson(paths.lock)?.session ?? 'a recovering session';
      if (holder !== announced) console.log(`SHIP_LOCK_WAIT queued behind ${holder}`);
      announced = holder;
    } catch (error) {
      // A lock being written right now reads as invalid for a moment; a corrupt one stays so.
      unreadable += 1;
      if (unreadable > 3) throw error;
    }
    if (Date.now() >= deadline) {
      throw new Error(`ship lock still busy (${announced}). A running ship cannot be force-released; check ${paths.lock} and its .recover file.`);
    }
    await sleep(LOCK_POLL_MS);
  }
}

function refreshLock(paths) {
  const lock = readJson(paths.lock);
  if (!lock || lock.session !== SESSION || lock.pid !== process.pid) return;
  lock.expiresAt = new Date(Date.now() + LOCK_TTL_MS).toISOString();
  writeJson(paths.lock, lock);
}

function releaseLock(paths) {
  const lock = readJson(paths.lock);
  if (lock && lock.session === SESSION && lock.pid === process.pid) rmSync(paths.lock, { force: true });
}

// ---------------------------------------------------------- public window

export function requireHolderValue(value) {
  if (typeof value !== 'string') throw new Error('Native visibility holders are unverified.');
  const text = value.trim();
  if (!text) return [];
  let holders;
  if (/^[\[{"']/.test(text) || /^(?:null|true|false)$/.test(text)) {
    try { holders = JSON.parse(text); } catch { throw new Error('Native visibility holders have invalid JSON.'); }
  } else {
    holders = text.split(',');
  }
  if (!Array.isArray(holders) || holders.some((holder) => typeof holder !== 'string' || !holder.trim())) {
    throw new Error('Native visibility holders must be a verified string list.');
  }
  return [...new Set(holders.map((holder) => holder.trim()))];
}

function readRemoteHolders() {
  const variable = ghJson(['api', `repos/{owner}/{repo}/actions/variables/${HOLDERS_VARIABLE}`], { allowNotFound: true });
  if (variable === undefined) {
    const repo = ghJson(['api', 'repos/{owner}/{repo}']);
    if (repo?.permissions?.admin !== true) throw new Error('Native holder absence is unverified without repository administration access.');
    return [];
  }
  return requireHolderValue(variable?.value);
}

function writeRemoteHolders(holders) {
  // ponytail: GitHub variables have no CAS, so this is holder coordination, not
  // a distributed commit mutex. Keep local locking/queue checks; use a CAS-backed
  // lease if multi-host contention grows.
  gh(['variable', 'set', HOLDERS_VARIABLE, '--body', JSON.stringify(holders)], { allowFail: false });
  const verified = readRemoteHolders();
  if (holders.some((holder) => !verified.includes(holder))) throw new Error('Native visibility-holder update is unverified.');
}

function releaseRemoteHolder(holder) {
  const holders = readRemoteHolders();
  if (holders.includes(holder)) writeRemoteHolders(holders.filter((value) => value !== holder));
  if (readRemoteHolders().includes(holder)) throw new Error('Native visibility holder was not released; retain recovery state.');
}

function pruneDeadHolders() {
  const holders = readRemoteHolders();
  const dead = deadLocalHolders(holders);
  if (!dead.length) return;
  writeRemoteHolders(holders.filter((holder) => !dead.includes(holder)));
  console.log(`SHIP_REMOTE_HOLDER_PRUNED ${dead.join(',')}`);
}

/** Register a holder, make the repo public and start the guard. Caller holds the lock. */
function joinWindow(holder) {
  pruneDeadHolders();
  const holders = readRemoteHolders();
  if (!holders.includes(holder)) writeRemoteHolders([...holders, holder]);
  console.log('SHIP_REMOTE_HOLDER_REGISTERED');
  if (requireKnownVisibility(repoVisibility()) === 'PRIVATE') {
    // Public BEFORE the push: a queued run that starts while the repo is
    // private is refused by hosted runners.
    console.log('SHIP_VISIBILITY_PUBLIC');
    if (!setVisibility('public')) {
      throw new Error(`could not make the repo public - hosted Actions runs will be refused. ${ADMIN_LOGIN_HINT} Unset GH_TOKEN or log in as an admin, then re-run.`);
    }
    if (requireKnownVisibility(repoVisibility()) !== 'PUBLIC') {
      throw new Error('Public-before-push verification failed; refusing the release.');
    }
  }
  startGuard();
}

/** Spawned through a short-lived middle process, so killing a ship's process tree leaves the guard alive. */
function startGuard() {
  spawnSync(process.execPath, [self, '--guard-spawn'], { cwd: workdir, stdio: 'ignore', windowsHide: true });
}

/** Every minute until private: close the window once no live holder and no run needs it. */
async function guard(paths) {
  workdir = paths.primary;
  process.chdir(workdir);
  const deadline = Date.now() + GUARD_MAX_MS;
  while (Date.now() < deadline) {
    await sleep(GUARD_POLL_MS);
    try {
      if (repoVisibility() === 'PRIVATE') return 0;
      if (!tryLock(paths)) continue;
      try {
        await maybeFlipPrivate();
      } finally {
        releaseLock(paths);
      }
    } catch {
      // Transient gh/network failure: try again next minute.
    }
  }
  return 1;
}

/**
 * Would pushing these files to main start any workflow? Unknown syntax answers
 * yes and exclusions are ignored: a doubt costs a public window, never a refused run.
 */
export function pushNeedsRunners(files, workflows) {
  const matches = (file, pattern) => posix.matchesGlob(file, pattern)
    || posix.matchesGlob(file.replace(/(^|\/)\./g, '$1_'), pattern);
  return workflows.some((source) => {
    const block = onBlock(source);
    if (!block) return true;
    const lines = block.split(/\r?\n/);
    if (/^on:[ \t]*[^\s#]/.test(lines[0])) return true;
    const start = lines.findIndex((line) => /^  push:/.test(line));
    // A push trigger written any other way (list form, odd indentation) also counts.
    if (start < 0) return lines.some((line) => /^\s*(- +)?['"]?push['"]?\s*(:|$)/.test(line));
    if (!/^  push:\s*(#.*)?$/.test(lines[start])) return true;
    const rest = lines.slice(start + 1);
    const end = rest.findIndex((line) => /^ {0,2}[^\s#]/.test(line));
    const push = end < 0 ? rest : rest.slice(0, end);
    const at = push.findIndex((line) => /^    paths:\s*(#.*)?$/.test(line));
    if (at < 0) {
      const tagsOnly = push.some((line) => /^    tags:/.test(line))
        && !push.some((line) => /^    (branches|paths)/.test(line));
      return !tagsOnly;
    }
    for (const line of push.slice(at + 1)) {
      if (!line.trim() || /^\s*#/.test(line)) continue;
      if (!/^\s*- /.test(line)) break;
      const pattern = /^\s*- +(['"]?)([^'"#\s]+)\1\s*(?:#.*)?$/.exec(line)?.[2];
      if (!pattern) return true;
      if (!pattern.startsWith('!') && files.some((file) => matches(file, pattern))) return true;
    }
    return false;
  });
}

/** What this push adds to main, and whether any of it needs hosted runners (committed content only). */
function outgoing() {
  const lines = (args) => git(args).split(/\r?\n/).filter(Boolean);
  const range = `origin/${BASE_BRANCH}`;
  const files = lines(['diff', '--name-only', '--no-renames', range, 'HEAD']);
  const workflows = lines(['ls-tree', '-r', '--name-only', 'HEAD', '--', '.github/workflows'])
    .filter((file) => /\.ya?ml$/.test(file))
    .map((file) => git(['show', `HEAD:${file}`]));
  return {
    commits: lines(['log', '--oneline', `${range}..HEAD`]),
    needsPublic: pushNeedsRunners(files, workflows),
  };
}

function repoVisibility() {
  const raw = gh(['repo', 'view', '--json', 'visibility', '--jq', '.visibility']);
  return raw ? raw.toUpperCase() : null;
}

export function requireKnownVisibility(value) {
  if (value !== 'PUBLIC' && value !== 'PRIVATE') {
    throw new Error('Repository visibility is unverified; refusing to push or change visibility.');
  }
  return value;
}

export function requireActiveRunList(value) {
  if (!Array.isArray(value) || value.some((run) => !Number.isSafeInteger(run?.databaseId) || run.databaseId <= 0)) {
    throw new Error('GitHub Actions queue is unverified; refusing a private flip.');
  }
  return value;
}

function setVisibility(visibility) {
  const result = spawnSync(
    'gh',
    ['repo', 'edit', '--visibility', visibility, '--accept-visibility-change-consequences'],
    { cwd: workdir, stdio: 'inherit', windowsHide: true },
  );
  return result.status === 0;
}

// A run still "queued" after this long is a stale ghost (e.g. run 47900454958: queued since 7 Dec, no jobs, cannot be
// cancelled or deleted) and must not hold the repo public forever. Real runs start or finish well inside it.
const STALE_RUN_MS = 24 * 60 * 60 * 1000;

function activeRuns() {
  const list = (status) => requireActiveRunList(ghJson(['run', 'list', '--status', status, '--limit', '20', '--json', 'databaseId,createdAt']));
  const queued = list('queued');
  const running = list('in_progress');
  // A rollout waiting for its concurrency group is "pending" and still needs public.
  const pending = list('pending');
  const now = Date.now();
  return [...queued, ...running, ...pending].filter((run) => {
    const created = Date.parse(run.createdAt);
    // An unreadable date keeps the run (fail closed); only a verifiably old run is ignored.
    return !Number.isFinite(created) || now - created < STALE_RUN_MS;
  });
}

// ------------------------------------------------------------------- ship

function runGate() {
  const script = join(root, 'scripts', 'ship', 'pre-push-gate.mjs');
  const result = spawnSync(process.execPath, [script], { cwd: root, stdio: 'inherit' });
  return result.status === 0;
}

function resolveLedgerConflicts() {
  const unmerged = git(['diff', '--name-only', '--diff-filter=U'], { allowFail: true });
  if (!unmerged) return true;
  const files = unmerged.split(/\r?\n/).filter(Boolean);
  if (!files.length) return true;

  const ledger = new Set(['SESSION_STATE.md', 'TASKS.json']);
  for (const file of files) {
    if (!ledger.has(file)) {
      console.error(`ship: unresolved conflict in ${file} - resolve by hand (never -X ours/theirs blindly)`);
      return false;
    }
    const ours = git(['show', `:2:${file}`], { allowFail: true });
    const theirs = git(['show', `:3:${file}`], { allowFail: true });
    const winner = pickNewerLedger(ours, theirs);
    if (!winner) {
      console.error(`ship: cannot order both sides of ${file} by "Updated:" - resolve by hand`);
      return false;
    }
    writeFileSync(join(root, file), winner.source);
    git(['add', '--', file]);
    console.log(`ship: auto-resolved ${file} (kept the newer Updated: block)`);
  }
  return true;
}

function rebaseOntoMain() {
  console.log('SHIP_FETCH origin main');
  git(['fetch', 'origin', BASE_BRANCH]);
  const before = git(['rev-parse', 'HEAD']);
  const upstream = git(['rev-parse', `origin/${BASE_BRANCH}`]);
  const alreadyContains = (() => {
    const result = spawnSync('git', ['merge-base', '--is-ancestor', upstream, before], { cwd: root, stdio: 'ignore' });
    return result.status === 0;
  })();
  if (alreadyContains) {
    console.log(`SHIP_REBASE up-to-date (${before.slice(0, 9)})`);
    return { ok: true, head: before };
  }

  console.log(`SHIP_REBASE onto origin/${BASE_BRANCH}`);
  let result = spawnSync('git', ['rebase', '--autostash', `origin/${BASE_BRANCH}`], { cwd: root, stdio: 'inherit' });
  if (result.status !== 0) {
    if (!resolveLedgerConflicts()) {
      spawnSync('git', ['rebase', '--abort'], { cwd: root, stdio: 'inherit' });
      return { ok: false };
    }
    result = spawnSync('git', ['rebase', '--continue'], { cwd: root, stdio: 'inherit' });
    if (result.status !== 0) {
      spawnSync('git', ['rebase', '--abort'], { cwd: root, stdio: 'inherit' });
      console.error('ship: rebase could not be completed automatically - rebase by hand');
      return { ok: false };
    }
  }
  return { ok: true, head: git(['rev-parse', 'HEAD']) };
}

function pushWithRetry() {
  const pushStartedAt = new Date().toISOString();
  console.log(`SHIP_PUSH_STARTED_AT ${pushStartedAt}`);
  for (let attempt = 1; attempt <= 3; attempt += 1) {
    const beforePush = git(['ls-remote', 'origin', `refs/heads/${BASE_BRANCH}`], { allowFail: true });
    const pushBaseSha = beforePush ? beforePush.split(/\s+/)[0] : '';
    console.log(`SHIP_PUSH_ATTEMPT_STARTED_AT ${new Date().toISOString()}`);
    const result = spawnSync('git', ['push', 'origin', `HEAD:${BASE_BRANCH}`], { cwd: root, stdio: 'inherit' });
    if (result.status === 0) return { ok: true, sha: git(['rev-parse', 'HEAD']), pushStartedAt, pushBaseSha };
    console.warn(`ship: push rejected (attempt ${attempt}/3) - another agent pushed; fetching + rebasing`);
    if (attempt === 3) break;
    const rebase = rebaseOntoMain();
    if (!rebase.ok) return { ok: false };
    if (!runGate()) {
      console.error('ship: ship:gate failed after rebase');
      return { ok: false };
    }
  }
  return { ok: false };
}

function startHeartbeat(paths) {
  const timer = setInterval(() => {
    try {
      refreshLock(paths);
    } catch (error) {
      console.warn('ship: lock heartbeat skipped: ' + error.message); // a live pid keeps the lock anyway
    }
  }, HEARTBEAT_MS);
  timer.unref();
  return () => clearInterval(timer);
}

function runWatcher(sha, { workflow, pushStartedAt, pushBaseSha } = {}) {
  const script = join(root, 'scripts', 'ship', 'watch-deploy.ps1');
  const candidates = process.platform === 'win32' ? ['powershell'] : ['pwsh', 'powershell'];
  // Keep user profile command wrappers out of machine-readable git/gh proof.
  const args = ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script, '-Sha', sha, '-SkipPublic', '-SkipPrivateFlip'];
  if (workflow) args.push('-Workflow', workflow);
  if (pushStartedAt) args.push('-PushStartedAt', pushStartedAt);
  if (pushBaseSha) args.push('-PushBaseSha', pushBaseSha);
  for (const bin of candidates) {
    const result = spawnSync(bin, args, { cwd: root, stdio: 'inherit' });
    if (result.error && result.error.code === 'ENOENT') continue;
    return result.status ?? 1;
  }
  console.error('ship: PowerShell is required; install/restore it before verified wrapper recovery.');
  return 1;
}

function recordEvidence(sha) {
  // Pinned to this SHA: another agent may have committed on top during the watch.
  const result = spawnSync(process.execPath, [join(root, 'scripts', 'agent', 'state.mjs'), 'record', '--sha', sha], {
    cwd: root,
    stdio: 'inherit',
  });
  return result.status === 0;
}

async function sleep(ms) {
  await new Promise((resolvePromise) => setTimeout(resolvePromise, ms));
}

/** Flip private only when nobody else can be affected. Caller holds the lock. Returns false only when a private flip was attempted and did not stick. */
async function maybeFlipPrivate() {
  if (repoVisibility() === 'PRIVATE') {
    console.log('SHIP_VISIBILITY_PRIVATE');
    return true;
  }
  const blocker = () => {
    pruneDeadHolders();
    if (readRemoteHolders().length) return 'another agent, workstation or the console still holds the public window';
    const runs = activeRuns();
    return runs.length ? `${runs.length} Actions run(s) queued/in progress` : null;
  };
  let reason = blocker();
  if (!reason) {
    // Re-check after a short settle: a console ship or a new run may appear in between.
    await sleep(5000);
    reason = blocker();
  }
  if (reason) {
    console.log(`SHIP_VISIBILITY_KEPT_PUBLIC ${reason}`);
    return true;
  }
  const edited = setVisibility('private');
  for (let attempt = 1; attempt <= 3; attempt += 1) {
    if (repoVisibility() === 'PRIVATE') {
      console.log('SHIP_VISIBILITY_PRIVATE');
      return true;
    }
    if (!edited || attempt === 3) break;
    await sleep(2000);
  }
  console.error(`SHIP_VISIBILITY_FLIP_FAILED the repo is not verified private; the push and watch results above stand. ${ADMIN_LOGIN_HINT} Recover with an admin login: node scripts/ship/ship.mjs --close-window (safe to re-run).`);
  return false;
}

// ------------------------------------------------------------------- cli

export function parseArgs(argv) {
  const flags = { _: [] };
  for (let i = 0; i < argv.length; i += 1) {
    const token = argv[i];
    // `pnpm run ship -- --sha <sha>` passes the `--` separator through as an
    // argument; ignoring it keeps the flags after it working.
    if (token === '--') continue;
    if (!token.startsWith('--')) {
      flags._.push(token);
      continue;
    }
    const name = token.slice(2);
    if (['dry-run', 'no-push', 'no-watch', 'no-visibility', 'no-record', 'status', 'release-lease', 'force-release', 'may-flip-private', 'self-test', 'verify', 'open-window', 'close-window', 'guard', 'guard-spawn'].includes(name)) {
      flags[name] = true;
      continue;
    }
    const value = argv[i + 1];
    if (!['sha', 'workflow'].includes(name)) throw new Error(`unknown ship option --${name}`);
    if (value === undefined || value.startsWith('--')) throw new Error(`missing value for --${name}`);
    flags[name] = value;
    i += 1;
  }
  return flags;
}

export function validateReleaseOptions(flags) {
  for (const name of ['no-watch', 'no-visibility', 'no-record', 'force-release']) {
    if (flags[name]) throw new Error(`--${name} is forbidden: the accelerated release contract cannot be bypassed.`);
  }
  if (flags._.length) throw new Error(`unexpected ship arguments: ${flags._.join(' ')}`);
  if (flags.workflow && flags.workflow !== 'Deploy production') {
    throw new Error('Only Deploy production can verify a production release.');
  }
  if (flags.sha && (flags['no-push'] || flags['dry-run'])) {
    throw new Error('--sha is a verified recovery watch, not a no-push/dry-run diagnostic.');
  }
}

function printStatus(paths) {
  const lock = readJson(paths.lock);
  const holders = readRemoteHolders();
  console.log(`session    ${SESSION}`);
  console.log(`lock       ${lock ? `${lock.session} pid=${lock.pid} active=${lockIsActive(lock)}` : 'free'}`);
  console.log(`holders    ${holders.length ? holders.join(', ') : 'none'}`);
  console.log(`visibility ${repoVisibility() ?? 'unknown'}`);
  const runs = activeRuns();
  console.log(`runs       ${runs.length ? runs.map((run) => run.databaseId).join(', ') : 'none queued/in progress'}`);
  return 0;
}

export async function main(argv) {
  const flags = parseArgs(argv);
  validateReleaseOptions(flags);

  if (flags['self-test']) {
    const result = selfTest();
    if (!result.ok) {
      console.error('ship self-test FAILED');
      for (const failure of result.failures) console.error(`  ${failure}`);
      return 1;
    }
    console.log('ship self-test OK');
    return 0;
  }

  const paths = statePaths();

  if (flags['guard-spawn']) {
    spawn(process.execPath, [self, '--guard'], { cwd: paths.primary, detached: true, stdio: 'ignore', windowsHide: true }).unref();
    return 0;
  }
  if (flags.guard) return guard(paths);
  if (flags.status) return printStatus(paths);
  if (flags['may-flip-private']) {
    const holders = readRemoteHolders();
    const dead = deadLocalHolders(holders);
    const live = holders.filter((holder) => !dead.includes(holder));
    if (live.length) {
      console.log(`blocked: public-window holder(s) ${live.join(', ')}`);
      return 1;
    }
    const runs = activeRuns();
    if (runs.length) {
      console.log(`blocked: ${runs.length} run(s) queued/in progress`);
      return 1;
    }
    return 0;
  }
  if (flags['release-lease'] || flags['open-window'] || flags['close-window']) {
    await waitForLock(paths);
    try {
      if (flags['release-lease']) {
        releaseRemoteHolder(SESSION);
        console.log('SHIP_LEASE_RELEASED');
        return 0;
      }
      if (flags['open-window']) {
        joinWindow(`window:${Date.now() + DISPATCH_WINDOW_MS}:${SESSION}`);
        console.log('SHIP_WINDOW_OPEN dispatch within 10 minutes; the guard makes the repo private once no run is queued or in progress.');
        return 0;
      }
      // One close pairs with one open: drop this host's earliest-expiring dispatch hold.
      const [oldest] = readRemoteHolders()
        .filter((holder) => holder.startsWith('window:') && holder.includes(`:${hostname()}#`))
        .sort();
      if (oldest) releaseRemoteHolder(oldest);
      if (!(await maybeFlipPrivate())) return 1;
      if (repoVisibility() === 'PRIVATE') return 0;
      startGuard();
      return 3;
    } finally {
      releaseLock(paths);
    }
  }

  const branch = git(['rev-parse', '--abbrev-ref', 'HEAD'], { allowFail: true });
  if (!branch || branch === 'HEAD') {
    console.error('ship: refusing to ship from a detached HEAD');
    return 1;
  }

  await waitForLock(paths);
  const stopHeartbeat = startHeartbeat(paths);
  console.log(`SHIP_START session=${SESSION} branch=${branch} head=${git(['rev-parse', '--short', 'HEAD'])}`);

  let joined = false;
  let pushedAt = 0;

  const ship = async () => {
    if (flags['dry-run']) {
      const needsRebase = !(() => {
        const upstream = git(['rev-parse', `origin/${BASE_BRANCH}`], { allowFail: true });
        if (!upstream) return false;
        const result = spawnSync('git', ['merge-base', '--is-ancestor', upstream, 'HEAD'], { cwd: root, stdio: 'ignore' });
        return result.status === 0;
      })();
      const gate = runGate();
      console.log(`SHIP_DRY_RUN rebase_needed=${needsRebase} needs_public=${outgoing().needsPublic} visibility=${repoVisibility() ?? 'unknown'} gate=${gate ? 'PASS' : 'FAIL'}`);
      return gate ? 0 : 1;
    }

    let recoverySha;
    if (flags.sha) {
      recoverySha = git(['rev-parse', '--verify', `${flags.sha}^{commit}`], { allowFail: true });
      if (!recoverySha || !/^[0-9a-f]{40}$/.test(recoverySha)) {
        console.error(`ship: cannot resolve ${flags.sha}`);
        return 1;
      }
    } else {
      const rebase = rebaseOntoMain();
      if (!rebase.ok) return 1;
    }
    if (!runGate()) {
      console.error('ship: ship:gate failed - fix the findings above before releasing');
      return 1;
    }

    if (flags['no-push']) {
      console.log('SHIP_NO_PUSH stopping before visibility, push or deployment');
      return 0;
    }

    requireKnownVisibility(repoVisibility());
    const plan = recoverySha ? { commits: [], needsPublic: true } : outgoing();
    for (const commit of plan.commits) console.log(`SHIP_PUSHING ${commit}`);
    if (plan.needsPublic) {
      joined = true;
      joinWindow(SESSION);
    } else {
      console.log('SHIP_STAYS_PRIVATE this push starts no workflow');
    }

    const pushed = recoverySha ? { ok: true, sha: recoverySha } : pushWithRetry();
    if (!pushed.ok) return 1;
    if (recoverySha) {
      console.log(`SHIP_WATCH_ONLY ${recoverySha}`);
    } else {
      pushedAt = Date.now();
      const remote = git(['ls-remote', 'origin', `refs/heads/${BASE_BRANCH}`], { allowFail: true });
      const remoteSha = remote ? remote.split(/\s+/)[0] : null;
      console.log(`SHIP_PUSHED ${pushed.sha}`);
      if (remoteSha && remoteSha !== pushed.sha) console.log(`SHIP_SUPERSEDED_IN_FLIGHT origin/main now ${remoteSha}`);
    }

    // Other agents may push now; our holder keeps the window open for our runs.
    releaseLock(paths);
    let watchStatus = runWatcher(pushed.sha, { workflow: flags.workflow, pushStartedAt: pushed.pushStartedAt, pushBaseSha: pushed.pushBaseSha });
    await waitForLock(paths);
    if (watchStatus === 0) {
      // Production is live and proven here; evidence and the private flip follow. Report the release from this line.
      console.log(`SHIP_LIVE ${pushed.sha} - production serves this SHA; recording evidence and closing the window next.`);
      const recorded = recordEvidence(pushed.sha);
      if (!recorded) {
        console.error('ship: ax:record failed; this release is not complete.');
        watchStatus = 1;
      }
      if (flags.verify) {
        const verified = spawnSync(process.execPath, [join(root, 'scripts', 'agent', 'state.mjs'), 'verify'], { cwd: root, stdio: 'inherit' });
        if (verified.status !== 0) watchStatus = 1;
      }
    }
    return watchStatus;
  };

  let status = 1;
  try {
    status = await ship();
  } finally {
    // Runs on success AND failure: a ship never leaves its own window open.
    try {
      if (joined || pushedAt) {
        const settle = joined && pushedAt ? pushedAt + RUN_CREATION_MS - Date.now() : 0;
        if (settle > 0) await sleep(settle);
        await waitForLock(paths);
        if (joined) releaseRemoteHolder(SESSION);
        if (!(await maybeFlipPrivate()) && status === 0) status = 1;
      }
    } finally {
      stopHeartbeat();
      releaseLock(paths);
    }
  }
  return status;
}

// --------------------------------------------------------------- self-test

export function selfTest() {
  const failures = [];
  const expect = (name, condition, detail = '') => {
    if (!condition) failures.push(`${name}${detail ? `: ${detail}` : ''}`);
  };

  expect('https slug', parseRepoSlug('https://github.com/jerryboganda/oetwebapp.git') === 'jerryboganda/oetwebapp');
  expect('ssh slug', parseRepoSlug('git@github.com:jerryboganda/oetwebapp.git') === 'jerryboganda/oetwebapp');
  expect('no slug', parseRepoSlug('not-a-remote') === null);

  const oldState = '# SESSION STATE\n\nUpdated: 2026-10-01T00:00:00Z\n';
  const newState = '# SESSION STATE\n\nUpdated: 2026-10-03T00:00:00Z\n';
  expect('newer ledger wins', pickNewerLedger(oldState, newState)?.side === 'b');
  expect('newer ledger wins reversed', pickNewerLedger(newState, oldState)?.side === 'a');
  expect('unparseable ledger refused', pickNewerLedger('no header', 'also none') === null);
  expect('equal timestamps keep ours', pickNewerLedger(newState, newState)?.side === 'a');

  const now = Date.now();
  expect('active lease', leaseIsActive({ expiresAt: new Date(now + 60000).toISOString() }, now));
  expect('expired lease', !leaseIsActive({ expiresAt: new Date(now - 60000).toISOString() }, now));
  expect('empty lease', !leaseIsActive(null, now));

  const parsed = parseArgs(['--sha', 'abc', '--verify']);
  expect('flags parse', parsed.sha === 'abc' && parsed.verify === true);

  // `pnpm run ship -- --sha <sha>` forwards the separator; it must not swallow
  // the flag that follows it (that once turned a watch-only run into a ship).
  const withSeparator = parseArgs(['--', '--sha', 'abc', '--verify']);
  expect(
    'a bare -- separator is ignored',
    withSeparator.sha === 'abc' && withSeparator.verify === true && withSeparator._.length === 0,
    JSON.stringify(withSeparator),
  );

  const rejects = (action) => {
    try { action(); return false; } catch { return true; }
  };
  for (const flag of ['no-watch', 'no-visibility', 'no-record', 'force-release']) {
    expect(`${flag} cannot bypass shipping`, rejects(() => validateReleaseOptions(parseArgs([`--${flag}`]))));
  }
  expect('alternate workflow rejected', rejects(() => validateReleaseOptions(parseArgs(['--workflow', 'QA Smoke']))));
  expect('unknown argument rejected', rejects(() => parseArgs(['--unrecognised', 'true'])));
  expect('missing value rejected', rejects(() => parseArgs(['--sha', '--status'])));
  expect('recovery cannot be a dry run', rejects(() => validateReleaseOptions(parseArgs(['--sha', 'abc', '--dry-run']))));
  expect('unknown visibility refused', rejects(() => requireKnownVisibility(null)));
  expect('private/public visibility accepted', requireKnownVisibility('PRIVATE') === 'PRIVATE' && requireKnownVisibility('PUBLIC') === 'PUBLIC');
  expect('unknown queue refused', rejects(() => requireActiveRunList(null)));
  expect('invalid queue refused', rejects(() => requireActiveRunList([{}])));
  expect('known queue accepted', requireActiveRunList([{ databaseId: 123 }]).length === 1);
  expect('known empty queue accepted', requireActiveRunList([]).length === 0);
  const localLock = { host: 'fixture', pid: 123, expiresAt: new Date(now - 60000).toISOString() };
  expect('live local lock survives delayed heartbeat', lockIsActive(localLock, { host: 'fixture', alive: () => true, now }));
  expect('dead local lock reclaimed', !lockIsActive(localLock, { host: 'fixture', alive: () => false, now }));
  expect('expired remote lock reclaimed', !lockIsActive(localLock, { host: 'another-host', now }));

  const pruned = deadLocalHolders(['fixture#1', 'fixture#2', 'agent-console:x', `window:${now - 1}:a`, `window:${now + 1000}:b`],
    { host: 'fixture', alive: (pid) => pid === 2, own: 'me', now });
  expect('only dead and expired holders pruned', pruned.join() === `fixture#1,window:${now - 1}:a`, pruned.join());

  const filtered = "on:\n  push:\n    branches: [main]\n    paths:\n      # note\n      - 'app/**'\n      - '!app/x'\njobs:\n";
  expect('matching path needs public', pushNeedsRunners(['app/a/page.tsx'], [filtered]));
  expect('dot file under a listed folder needs public', pushNeedsRunners(['app/.hidden'], [filtered]));
  expect('docs push stays private', !pushNeedsRunners(['docs/x.md', 'AGENTS.md'], [filtered]));
  expect('unfiltered push needs public', pushNeedsRunners(['docs/x.md'], ['on:\n  push:\n    branches: [main]\njobs:\n']));
  expect('inline push needs public', pushNeedsRunners(['docs/x.md'], ['on: [push]\njobs:\n']));
  expect('tag-only push stays private', !pushNeedsRunners(['app/a'], ["on:\n  push:\n    tags:\n      - 'v*'\njobs:\n"]));
  expect('dispatch-only stays private', !pushNeedsRunners(['app/a'], ['on:\n  workflow_dispatch:\njobs:\n']));

  return { ok: failures.length === 0, failures };
}

const invoked = process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href;
if (invoked) {
  main(process.argv.slice(2))
    .then((code) => {
      process.exitCode = code ?? 0;
    })
    .catch((error) => {
      console.error(error instanceof Error ? error.stack : error);
      process.exitCode = 1;
    });
}
