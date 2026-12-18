#!/usr/bin/env node
/**
 * Static guard (not a test): prevents anti-slop regressions (R-02 em dashes in UI/seed text,
 * decorative comment separator banners) without slowing down ship:gate.
 *
 * Baseline entries live in `scripts/anti-slop/anti-slop-baseline.json` (legitimate exceptions
 * such as exam-player strings, R-16 owner package copy, regexes, and the #248 API grade-letter
 * check). The baseline only shrinks.
 *
 * Run by `pnpm run ship:gate`. Standalone: node scripts/anti-slop/verify-anti-slop.mjs [--write-baseline]
 */
import { existsSync, readFileSync, readdirSync, statSync, writeFileSync } from 'node:fs';
import { join, relative, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const BASELINE = 'scripts/anti-slop/anti-slop-baseline.json';
const UI_DIRS = ['app', 'components', 'lib', 'hooks', 'contexts'];
const UI_EXT = new Set(['.ts', '.tsx', '.css']);
const SKIP_DIRS = new Set(['node_modules', '.next', 'bin', 'obj', 'Migrations', 'dist', 'coverage']);

const CLEANED_SEED_FILES = [
  'backend/src/OetLearner.Api/Services/Listening/ListeningScriptPdfService.cs',
  'backend/src/OetLearner.Api/Services/Listening/ListeningScriptMaterialsSync.cs',
  'backend/src/OetLearner.Api/Services/Seeding/MockSampleSeeder.cs',
  'backend/src/OetLearner.Api/Services/StudyPlan/SamiPlanTemplateSeeder.cs',
  'backend/src/OetLearner.Api/Services/SeedData.Catalogs.cs',
  'backend/src/OetLearner.Api/Services/SeedData.GrammarCatalog.cs',
  'backend/src/OetLearner.Api/Services/SeedData.GrammarSpecs1.cs',
  'backend/src/OetLearner.Api/Services/SeedData.GrammarSpecs2.cs',
  'backend/src/OetLearner.Api/Services/SeedData.GrammarSpecs3.cs',
  'backend/src/OetLearner.Api/Services/SeedData.GrammarSpecs4.cs',
  'backend/src/OetLearner.Api/Services/SeedData.ReferenceData.cs',
  'backend/src/OetLearner.Api/Services/SeedData.VocabularyBank.cs',
  'backend/src/OetLearner.Api/Services/SeedData.VocabularyBank.Part2.cs',
  'backend/src/OetLearner.Api/Services/ConversationSeedData.cs',
  'backend/src/OetLearner.Api/Services/Seeding/SpeakingCardTypeSeed.cs',
  'backend/src/OetLearner.Api/Services/Seeding/SpeakingDrillSeed.cs',
];

const DOC_SEED_DIR = 'backend/src/OetLearner.Api/Services/Seeding/DocumentationContent';
const BANNER_RE = /(?:\/\/|\/\*|\*)\s*([=\-*#─━═])\1{7,}/;

function walk(dir, exts, out = []) {
  if (!existsSync(dir)) return out;
  for (const name of readdirSync(dir)) {
    const full = join(dir, name);
    const st = statSync(full);
    if (st.isDirectory()) {
      if (!SKIP_DIRS.has(name)) walk(full, exts, out);
    } else if ([...exts].some((ext) => name.endsWith(ext))) {
      out.push(full);
    }
  }
  return out;
}

function keyOf(rel, rule, line) {
  return `${rel}|${rule}|${line.trim().slice(0, 100)}`;
}

function scanEmDashes(src, rel, rule, found) {
  const lines = src.split(/\r?\n/);
  let inBlockComment = false;
  for (const raw of lines) {
    const trimmed = raw.trim();
    if (inBlockComment) {
      if (trimmed.includes('*/')) inBlockComment = false;
      continue;
    }
    if (trimmed.startsWith('/*') || trimmed.startsWith('{/*')) {
      if (!trimmed.includes('*/')) inBlockComment = true;
      continue;
    }
    if (trimmed.startsWith('//') || trimmed.startsWith('*')) continue;
    // Strip trailing single-line comment outside URLs.
    const codePart = raw.replace(/(?<!:)\/\/.*$/, '');
    if (codePart.includes('\u2014')) {
      found.add(keyOf(rel, rule, codePart));
    }
  }
}

export function currentFindings(root) {
  const found = new Set();

  for (const dir of UI_DIRS) {
    for (const file of walk(resolve(root, dir), UI_EXT)) {
      const rel = relative(root, file).replaceAll('\\', '/');
      const src = readFileSync(file, 'utf8');
      scanEmDashes(src, rel, 'em-dash-ui', found);
      for (const line of src.split(/\r?\n/)) {
        if (BANNER_RE.test(line)) found.add(keyOf(rel, 'comment-banner', line));
      }
    }
  }

  const seedPaths = [...CLEANED_SEED_FILES.map((p) => resolve(root, p))];
  for (const docFile of walk(resolve(root, DOC_SEED_DIR), new Set(['.cs']))) seedPaths.push(docFile);

  for (const file of seedPaths) {
    if (!existsSync(file)) continue;
    const rel = relative(root, file).replaceAll('\\', '/');
    const src = readFileSync(file, 'utf8');
    scanEmDashes(src, rel, 'em-dash-seed', found);
  }

  return [...found].sort();
}

export function antiSlopFailures(root) {
  const baselinePath = resolve(root, BASELINE);
  if (!existsSync(baselinePath)) {
    return [`${BASELINE} is missing (run: node scripts/anti-slop/verify-anti-slop.mjs --write-baseline)`];
  }
  const baseline = new Set(JSON.parse(readFileSync(baselinePath, 'utf8')).entries ?? []);
  return currentFindings(root)
    .filter((entry) => !baseline.has(entry))
    .map((entry) => {
      const [file, rule, text] = entry.split('|');
      return `${file} [${rule}]: ${text}`;
    });
}

const invoked = process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href;
if (invoked) {
  const root = resolve(fileURLToPath(new URL('../..', import.meta.url)));
  if (process.argv.includes('--write-baseline')) {
    const entries = currentFindings(root);
    writeFileSync(
      resolve(root, BASELINE),
      JSON.stringify({
        note: 'Frozen anti-slop exceptions (exam-player text, R-16 owner package copy, regexes, #248 grade-letter check, comments). Only shrink this list.',
        entries,
      }, null, 2) + '\n',
      'utf8',
    );
    console.log(`wrote ${BASELINE} (${entries.length} entries)`);
  } else {
    const failures = antiSlopFailures(root);
    if (failures.length) {
      for (const f of failures) console.error(`anti-slop: ${f}`);
      process.exit(1);
    }
    console.log('anti-slop OK');
  }
}
