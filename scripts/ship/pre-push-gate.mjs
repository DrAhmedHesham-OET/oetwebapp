#!/usr/bin/env node
/**
 * Seconds-long ship gate. Catches leftover rebase/merge syntax before
 * Build & Deploy spends minutes on Docker/Turbopack/.NET.
 *
 * Checks only changed files (staged, unstaged, origin/main...HEAD, or CI range):
 *   - conflict markers
 *   - leftover splice patterns (the 2026-08-24 payment-return / test-brace class)
 *   - brace / paren / bracket balance for .ts/.tsx/.cs/.js/.mjs/.cjs
 *   - TypeScript parseDiagnostics when `typescript` is resolvable
 *   - refuses a staged `.impeccable/` path
 *
 * Not a substitute for tsc / dotnet / next build.
 */
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync, statSync } from 'node:fs';
import { extname, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = resolve(fileURLToPath(new URL('../..', import.meta.url)));
const conflictRe = /^(<{7}|={7}|>{7})(?:\s|$)/;
// Claude Code reads AGENTS.md natively only when no CLAUDE.md exists in or above
// the working directory. A CLAUDE.md that does not import it silently hides the
// whole repo contract from Claude sessions.
const claudeImportsAgents = /(^|\s)@AGENTS\.md\b/;
const leftoverPatterns = [
  { name: 'cleanup-hook-splice', re: new RegExp(String.raw`return\s*\(\)\s*=>\s*\{\s*,`) },
  { name: 'block-open-trailing-comma', re: new RegExp(String.raw`\{\s*,`) },
  // Only a column-0 orphan `}` before [Fact] is a splice artifact. Normal
  // xUnit methods end with an indented `}` followed by a blank line and the
  // next [Fact], which must stay legal.
  { name: 'orphan-public-after-extra-brace', re: new RegExp(String.raw`^\}\s*\n\s*\[Fact\]`, 'm') },
];
const codeExt = new Set(['.ts', '.tsx', '.js', '.jsx', '.mjs', '.cjs', '.cs']);
const skipDir = new Set([
  'node_modules',
  '.git',
  '.impeccable',
  'bin',
  'obj',
  'dist',
  '.next',
  'coverage',
  'output',
]);

function gitLines(args) {
  try {
    const out = execFileSync('git', args, {
      encoding: 'utf8',
      cwd: root,
      stdio: ['ignore', 'pipe', 'pipe'],
    });
    return out.split(/\r?\n/).map((line) => line.trim()).filter(Boolean);
  } catch {
    return [];
  }
}

function isSkipped(relPath) {
  const parts = relPath.split(/[\\/]/);
  return parts.some((part) => skipDir.has(part));
}

function collectChangedFiles({ ci } = {}) {
  const files = new Set();
  const add = (list) => {
    for (const file of list) {
      if (!file || isSkipped(file)) continue;
      files.add(file.replaceAll('\\', '/'));
    }
  };

  if (ci || process.env.SHIP_GATE_CI === '1' || process.env.GITHUB_ACTIONS === 'true') {
    const before = process.env.GITHUB_EVENT_BEFORE || process.env.SHIP_GATE_BEFORE || '';
    const sha = process.env.GITHUB_SHA || process.env.SHIP_GATE_SHA || '';
    const empty = /^0+$/.test(before);
    if (before && sha && !empty) {
      add(gitLines(['diff', '--name-only', '--diff-filter=ACMRTUXB', before, sha]));
    } else {
      add(gitLines(['diff-tree', '--no-commit-id', '--name-only', '-r', 'HEAD']));
    }
    return [...files];
  }

  add(gitLines(['diff', '--name-only', '--diff-filter=ACMRTUXB']));
  add(gitLines(['diff', '--name-only', '--cached', '--diff-filter=ACMRTUXB']));
  add(gitLines(['diff', '--name-only', '--diff-filter=ACMRTUXB', 'origin/main...HEAD']));
  add(gitLines(['ls-files', '--others', '--exclude-standard']));
  return [...files];
}

function stagedImpeccable() {
  return gitLines(['diff', '--name-only', '--cached']).filter((file) =>
    file.replaceAll('\\', '/').split('/').includes('.impeccable'),
  );
}

async function loadTypescript() {
  try {
    return await import('typescript');
  } catch {
    return null;
  }
}

function countRawQuotes(source, i) {
  let count = 0;
  while (source[i + count] === '"') count += 1;
  return count;
}

// Splits the comma-separated generic argument list of a bracketed attribute
// ([Attr(a, b, ...)]) into top-level segments, ignoring commas inside
// strings, chars, nested brackets, and braces. Lets the balance scanner skip
// attribute argument lists (e.g. [InlineData("...{...}...")]) whose string
// payloads carry unbalanced delimiters by design.
function splitAttributeArgs(source, openParen) {
  const args = [];
  let depth = 0;
  let start = openParen + 1;
  let i = start;
  const n = source.length;
  let quote = null;
  while (i < n) {
    const ch = source[i];
    if (quote) {
      if (ch === '\\') { i += 2; continue; }
      if (ch === quote) quote = null;
      i += 1;
      continue;
    }
    if (ch === '"' || ch === "'") { quote = ch; i += 1; continue; }
    if (ch === '(' || ch === '[' || ch === '{') depth += 1;
    else if (ch === ')' || ch === ']' || ch === '}') {
      if (depth === 0) { args.push(source.slice(start, i)); return { args, close: i }; }
      depth -= 1;
    } else if (ch === ',' && depth === 0) {
      args.push(source.slice(start, i));
      start = i + 1;
    }
    i += 1;
  }
  return null;
}

function stripForBalance(source, ext) {
  let out = '';
  let i = 0;
  const n = source.length;
  const isCs = ext === '.cs';
  const isJsFamily = ['.ts', '.tsx', '.js', '.jsx', '.mjs', '.cjs'].includes(ext);
  while (i < n) {
    const ch = source[i];
    const next = i + 1 < n ? source[i + 1] : '';
    // #if false / #if 0: the compiler never sees this branch (preprocessed
    // out before compilation), so its content is real, arbitrary text — old
    // drafts, disabled experiments — that must not be balance-checked as
    // live code. Blank line-by-line (preserving newlines for line numbers)
    // up to the matching #endif at this nesting depth; an #else/#elif at
    // depth 0 is where LIVE code resumes, so stop blanking there instead.
    if (isCs && ch === '#') {
      const lineStart = out.lastIndexOf('\n') + 1;
      if (/^\s*$/.test(out.slice(lineStart))) {
        const firstLineEnd = source.indexOf('\n', i);
        const firstLine = source.slice(i, firstLineEnd === -1 ? n : firstLineEnd);
        if (/^#\s*if\s+(false|0)\b/.test(firstLine)) {
          // Consume the opening "#if false" line itself first — it must not
          // be mistaken for a nested #if by the depth counter below (it also
          // matches /^#\s*if\b/, which would push depth to 1 before the loop
          // even starts and make the real #endif never bring it back to 0).
          const firstHasNewline = firstLineEnd !== -1;
          out += ' '.repeat(firstLine.length);
          i += firstLine.length;
          if (firstHasNewline) {
            out += '\n';
            i += 1;
          }
          let depth = 0;
          while (i < n) {
            const lineEnd = source.indexOf('\n', i);
            const hasNewline = lineEnd !== -1;
            const line = source.slice(i, hasNewline ? lineEnd : n);
            const trimmed = line.trimStart();
            const isEndif = /^#\s*endif\b/.test(trimmed);
            const isElseAtTop = depth === 0 && /^#\s*(else|elif)\b/.test(trimmed);
            const isNestedIf = !isEndif && !isElseAtTop && /^#\s*if\b/.test(trimmed);
            out += ' '.repeat(line.length);
            i += line.length;
            if (hasNewline) {
              out += '\n';
              i += 1;
            }
            if (isEndif) {
              if (depth === 0) break;
              depth -= 1;
              continue;
            }
            if (isElseAtTop) break;
            if (isNestedIf) depth += 1;
          }
          continue;
        }
      }
    }
    if (ch === '/' && next === '/') {
      out += '  ';
      i += 2;
      while (i < n && source[i] !== '\n') {
        out += ' ';
        i += 1;
      }
      continue;
    }
    if (ch === '/' && next === '*') {
      out += '  ';
      i += 2;
      while (i < n && !(source[i] === '*' && source[i + 1] === '/')) {
        out += source[i] === '\n' ? '\n' : ' ';
        i += 1;
      }
      if (i < n) {
        out += '  ';
        i += 2;
      }
      continue;
    }
    // C# raw string literals: $".."{n} (interpolated) or """{n} (plain).
    // The delimiter is 3+ quotes; the opener may carry $/$$/$$$ prefixes
    // (interpolation-hole depth = number of $). The closer is a run of
    // EXACTLY quoteRun quotes (a longer run is content: the "" escape inside
    // $".." or the 4th quote at a $""".."""" boundary, which belongs to the
    // next token). Single/double-quote content (e.g. SQL '{id}') stays
    // inside and never reaches the brace counter.
    //
    // A bracketed attribute ([Attr(...)] / [Collection(...)]) is metadata,
    // not code: skip its whole span so string payloads inside (e.g.
    // [InlineData("...{...}...")]) can never leak delimiters into the
    // counter. Only [..] that opens with a name + paren (or a bare
    // [Name]) is an attribute — plain indexers/collections keep normal
    // scanning. The skip emits the brackets but blanks the inside.
    if (isCs && ch === '[') {
      let j = i + 1;
      // Attribute lists can stack ([A][B]) — only treat as attribute when
      // the bracket content starts with a name char, not a string/number.
      while (j < n && /[A-Za-z0-9_.]/.test(source[j])) j += 1;
      if (j > i + 1 && (source[j] === '(' || source[j] === ']')) {
        if (source[j] === ']') {
          out += source.slice(i, j + 1);
          i = j + 1;
          continue;
        }
        const split = splitAttributeArgs(source, j);
        if (split) {
          out += source.slice(i, j + 1);
          for (let a = 0; a < split.args.length; a += 1) {
            out += ' '.repeat(split.args[a].length);
            if (a < split.args.length - 1) out += ',';
          }
          out += ')';
          const closer = source[split.close + 1] === ']' ? ']' : '';
          out += closer;
          i = split.close + 1 + closer.length;
          continue;
        }
      }
    }
    if (isCs) {
      let prefixLen = 0;
      while (source[i + prefixLen] === '$') prefixLen += 1;
      const quoteRun = countRawQuotes(source, i + prefixLen);
      const openerLen = prefixLen + quoteRun;
      if (quoteRun >= 3 && (prefixLen > 0 || ch === '"')) {
        // C# raw strings close with a run of EXACTLY quoteRun quotes (a
        // longer run is content: "" escape inside $"..", or four quotes at
        // a $""".."""" boundary where the 4th belongs to the next token).
        out += ' '.repeat(openerLen);
        i += openerLen;
        while (i < n) {
          if (source[i] === '"' && countRawQuotes(source, i) === quoteRun) {
            out += ' '.repeat(quoteRun);
            i += quoteRun;
            break;
          }
          out += source[i] === '\n' ? '\n' : ' ';
          i += 1;
        }
        continue;
      }
    }
    if (isCs && ch === '@' && next === '"') {
      out += '  ';
      i += 2;
      while (i < n) {
        if (source[i] === '"' && source[i + 1] === '"') {
          out += '  ';
          i += 2;
          continue;
        }
        if (source[i] === '"') {
          out += ' ';
          i += 1;
          break;
        }
        out += source[i] === '\n' ? '\n' : ' ';
        i += 1;
      }
      continue;
    }
    if (isJsFamily && ch === '/' && !['/', '*'].includes(next)) {
      const prev = out.trimEnd().slice(-1);
      const canBeRegex = prev === '' || '=(:[{,;!?&|+-*%^~<>'.includes(prev);
      if (canBeRegex) {
        out += ' ';
        i += 1;
        let inClass = false;
        while (i < n) {
          if (source[i] === '\\') {
            out += '  ';
            i += 2;
            continue;
          }
          if (source[i] === '[' && !inClass) inClass = true;
          else if (source[i] === ']' && inClass) inClass = false;
          else if (source[i] === '/' && !inClass) {
            out += ' ';
            i += 1;
            break;
          }
          out += source[i] === '\n' ? '\n' : ' ';
          i += 1;
        }
        continue;
      }
    }
    if (ch === '"' || ch === "'" || ch === '`') {
      const quote = ch;
      out += ' ';
      i += 1;
      while (i < n) {
        if (source[i] === '\\') {
          out += '  ';
          i += 2;
          continue;
        }
        if (source[i] === quote) {
          out += ' ';
          i += 1;
          break;
        }
        out += source[i] === '\n' ? '\n' : ' ';
        i += 1;
      }
      continue;
    }
    out += ch;
    i += 1;
  }
  return out;
}

function findBalanceFault(source, ext) {
  const text = stripForBalance(source, ext);
  const stack = [];
  const pairs = { ')': '(', ']': '[', '}': '{' };
  const opens = new Set(['(', '[', '{']);
  for (let i = 0; i < text.length; i += 1) {
    const ch = text[i];
    if (opens.has(ch)) stack.push(ch);
    else if (ch in pairs) {
      if (stack.pop() !== pairs[ch]) {
        const line = text.slice(0, i).split(/\r?\n/).length;
        return `${ext} delimiter mismatch near line ${line}`;
      }
    }
  }
  if (stack.length) return `${ext} unclosed ${stack.join(' ')}`;
  return null;
}

export function inspectSource(relPath, source) {
  const findings = [];
  const ext = extname(relPath).toLowerCase();
  const lines = source.split(/\r?\n/);
  lines.forEach((line, idx) => {
    if (conflictRe.test(line)) {
      findings.push(`${relPath}:${idx + 1} conflict marker`);
    }
  });
  const baseName = relPath.replaceAll('\\', '/').split('/').pop();
  if (baseName === 'CLAUDE.md' && !claudeImportsAgents.test(source)) {
    findings.push(`${relPath}: CLAUDE.md must import AGENTS.md with an @AGENTS.md line, or Claude Code stops reading AGENTS.md`);
  }
  if (codeExt.has(ext)) {
    const isDetector =relPath.replaceAll('\\', '/').endsWith('scripts/ship/pre-push-gate.mjs');
    if (!isDetector) {
      for (const pattern of leftoverPatterns) {
        if (pattern.re.test(source)) {
          findings.push(`${relPath}: leftover splice (${pattern.name})`);
        }
      }
    }
    // The character-level balance check cannot parse JSX/TSX (quoted text in
    // markup trips it), and CI runs this gate on a bare checkout where the
    // real TypeScript parser is unavailable — so for .ts/.tsx the gate relies
    // on the leftover-splice patterns above plus the authoritative TS parse
    // (local) and the Next.js/Docker build (CI). Other code (e.g. .cs) keeps
    // the balance check. LearnerService.cs (and its LearnerService.<Part>.cs
    // partials) carry heavy $@" SQL interpolation that trips the naive C#
    // scanner — rely on dotnet build
    // instead. AiOperationLeaseTests.cs carries plain """ DDL payloads whose
    // SQL single-quote defaults the scanner mistakes for C# char literals —
    // dotnet build is authoritative there too.
    if (ext !== '.ts' && ext !== '.tsx' && !/LearnerService(\.[A-Za-z]+)?\.cs$/.test(relPath)) {
      const fault = findBalanceFault(source, ext);
      if (fault) findings.push(`${relPath}: ${fault}`);
    }
  }
  return findings;
}

async function inspectTypescript(relPath, source, tsMod) {
  if (!tsMod) return [];
  const ext = extname(relPath).toLowerCase();
  if (ext !== '.ts' && ext !== '.tsx') return [];
  const kind = ext === '.tsx' ? tsMod.ScriptKind.TSX : tsMod.ScriptKind.TS;
  const sf = tsMod.createSourceFile(relPath, source, tsMod.ScriptTarget.Latest, true, kind);
  const diags = sf.parseDiagnostics ?? [];
  return diags.map((diag) => {
    const pos = typeof diag.start === 'number' ? sf.getLineAndCharacterOfPosition(diag.start) : { line: 0, character: 0 };
    const msg = tsMod.flattenDiagnosticMessageText(diag.messageText, '\n');
    return `${relPath}:${pos.line + 1}:${pos.character + 1} ts-parse ${msg}`;
  });
}

const MAX_INSPECTED_BYTES = 50 * 1024 * 1024;

export async function runGate({ ci = false, files = null, readFile = null } = {}) {
  const findings = [];
  const impeccable = stagedImpeccable();
  if (impeccable.length) {
    findings.push(`refusing staged .impeccable path: ${impeccable.join(', ')}`);
  }

  const targets = files ?? collectChangedFiles({ ci });
  const reader = readFile ?? ((rel) => {
    const abs = resolve(root, rel);
    if (!existsSync(abs)) return null;
    // An untracked archive or recording is not source: node cannot read one past 512 MB into a string, and this gate has no check for it.
    if (statSync(abs).size > MAX_INSPECTED_BYTES) return null;
    return readFileSync(abs, 'utf8');
  });

  const tsNS = await loadTypescript();
  const tsMod = tsNS?.default ?? tsNS ?? null;

  for (const relPath of targets) {
    const source = reader(relPath);
    if (source == null) continue;
    findings.push(...inspectSource(relPath, source));
    findings.push(...await inspectTypescript(relPath, source, tsMod));
  }

  return {
    ok: findings.length === 0,
    findings,
    files: targets,
    usedTypescript: Boolean(tsMod),
  };
}

// Local-only advisory: surface a stale or dishonest state ledger without ever
// changing this gate's verdict. The hard failure lives in `pnpm run ax:check`.
// Not reachable in CI (guarded at the call site), so `build-images.yml`'s
// `--ci` step behaves exactly as before.
async function reportLedgerAdvisory() {
  try {
    const { readLedger, checkState } = await import('../agent/state.mjs');
    const { errors, warnings } = checkState(readLedger());
    for (const line of errors) console.log(`state-warn: ${line}`);
    for (const line of warnings) console.log(`state-warn: ${line}`);
    if (errors.length) console.log('state-warn: run `pnpm run ax:check` for the strict verdict');
  } catch {
    // The ledger is advisory here; it must never affect the gate.
  }
}

// Owner directive 2026-10-03: the CI/CD rules are part of the gate, so a change
// that bypasses the pipeline (a second rollout path, a re-added browser lane
// with an automatic trigger, an un-filtered build trigger) cannot even leave
// the workstation. Enforced in CI as well (the `guards` job of
// build-images.yml runs the same checker), so deleting this file does not help:
// that run fails and no image - and therefore no rollout - is produced.
export async function reportPipelineContract(repoRoot = root) {
  const modulePath = resolve(repoRoot, 'scripts/deploy/verify-pipeline-contract.mjs');
  if (!existsSync(modulePath)) {
    console.error('pipeline-contract: required checker is missing; refusing to ship');
    return false;
  }
  const { scanRepo } = await import(pathToFileURL(modulePath).href);
  const failures = scanRepo(repoRoot);
  // Smart AND fail-proof deploys (owner directive 2026-10-06): the build-input classifier, the push-path filter and the
  // real Docker contexts must agree, so no change can reuse a stale image and no test/docs edit starts a build.
  try {
    const parity = await import(pathToFileURL(resolve(repoRoot, 'scripts/deploy/release-manifest.mjs')).href);
    const files = execFileSync('git', ['ls-files'], { cwd: repoRoot, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 })
      .split(/\r?\n/).filter(Boolean);
    failures.push(...parity.buildInputParityFailures({
      files,
      readFile: (relative) => readFileSync(resolve(repoRoot, relative), 'utf8'),
    }));
  } catch (error) {
    failures.push(`build-input parity could not run: ${error instanceof Error ? error.message : error}`);
  }
  for (const failure of failures) console.error(`pipeline-contract: ${failure}`);
  return failures.length === 0;
}

async function main(argv) {
  const ci = argv.includes('--ci');
  const result = await runGate({ ci });
  console.log(`ship-gate files=${result.files.length} typescript=${result.usedTypescript ? 'yes' : 'no'}`);
  if (result.files.length) {
    for (const file of result.files) console.log(`  ${file}`);
  }
  if (!result.ok) {
    console.error('ship-gate FAILED');
    for (const line of result.findings) console.error(`  ${line}`);
    process.exit(1);
  }
  console.log('ship-gate OK');

  if (!(await reportPipelineContract())) {
    console.error('ship-gate FAILED (pipeline contract) - the CI/CD rules are not bypassable');
    process.exit(1);
  }

  // Admin route registry: every app/admin page is listed once (menu, tabs, search).
  const { adminRegistryFailures } = await import('../admin/verify-admin-registry.mjs');
  const registryFailures = adminRegistryFailures(root);
  for (const failure of registryFailures) console.error(`admin-registry: ${failure}`);
  if (registryFailures.length) {
    console.error('ship-gate FAILED (admin registry) - add the page to lib/admin/registry.tsx');
    process.exit(1);
  }

  // Owner directive 2026-10-23: every backend tunable is admin-panel configurable, so no NEW code-only config/env read.
  const { adminConfigurableFailures } = await import('../admin/verify-admin-configurable.mjs');
  const configurableFailures = adminConfigurableFailures(root);
  for (const failure of configurableFailures) console.error(`admin-configurable: ${failure}`);
  if (configurableFailures.length) {
    console.error('ship-gate FAILED (admin configurable) - add the setting to the admin panel, not to config/env');
    process.exit(1);
  }

  // Agent domain maps: every path a map points at exists, so no agent follows a stale map.
  const { agentMapFailures } = await import('../agent/verify-agent-maps.mjs');
  const mapFailures = agentMapFailures(root);
  for (const failure of mapFailures) console.error(`agent-maps: ${failure}`);
  if (mapFailures.length) {
    console.error('ship-gate FAILED (agent maps) - fix the path in docs/agent-maps/');
    process.exit(1);
  }

  // Anti-slop guard: blocks new UI/seed em dashes and decorative comment banners beyond the frozen baseline.
  const { antiSlopFailures } = await import('../anti-slop/verify-anti-slop.mjs');
  const slopFailures = antiSlopFailures(root);
  for (const failure of slopFailures) console.error(`anti-slop: ${failure}`);
  if (slopFailures.length) {
    console.error('ship-gate FAILED (anti-slop) - fix the reported violation or see scripts/anti-slop/verify-anti-slop.mjs');
    process.exit(1);
  }

  if (!ci && !process.env.CI && !process.env.GITHUB_ACTIONS) {
    // Owner directive 2026-10-07: stale agent worktrees/branches are a hard failure.
    const { sweep } = await import('./branch-hygiene.mjs');
    const hygiene = sweep();
    for (const n of hygiene.notes) console.log(`branch-hygiene: ${n}`);
    if (hygiene.failures.length) {
      for (const f of hygiene.failures) console.error(`branch-hygiene: ${f}`);
      console.error('ship-gate FAILED (branch hygiene) - remove or push the leftover worktrees/branches on purpose');
      process.exit(1);
    }
    await reportLedgerAdvisory();
  }
}

const invoked = process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href;
if (invoked) {
  main(process.argv.slice(2)).catch((err) => {
    console.error(err instanceof Error ? err.stack : err);
    process.exit(1);
  });
}
