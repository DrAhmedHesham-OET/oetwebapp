#!/usr/bin/env node
// Rebuilds rulebooks/writing/<profession>/rulebook.v1.json from the canonical
// docs/canonical-rules/OET_AI_Rules_Master.jsonl registry: six professions from
// their registry rows, six more from Medicine's shared rows plus their own block. See
// docs/canonical-rules/README.md for the severity-mapping rationale and the
// optional owner Rev8 row fields (severity, applies_to, check_ids).
//
// Usage: node scripts/rulebooks/build-canonical-writing-rulebooks.mjs [--check]
//   --check   verify the working-tree files already match the build output
//             (exit 1 with a diff summary if not) instead of writing them.

import { createHash } from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..", "..");
const REGISTRY_PATH = path.join(ROOT, "docs/canonical-rules/OET_AI_Rules_Master.jsonl");
const CHECK_ONLY = process.argv.includes("--check");

// SHA-256 of the exact registry bytes this pack version was reviewed against
// (v1.1-rev8). The build refuses any other registry content, so an edited
// registry can never ship under a stale authoritySource hash again (the v1.0
// hash went stale silently after the 10 Sep 2026 G-W-116 amendment). After
// editing the registry: update this constant, the version fields in
// buildRulebook() and docs/canonical-rules/README.md, then rebuild.
const REGISTRY_SHA256 = "1653ad92ec9867294fb27b01da751ca43fe19c77a2b1935fdad5bf566f4f9e32";

// Registry `profession` value -> repo folder name. Only these six have live
// Writing tasks today; every other registry profession is intentionally
// dropped here (see README "What this is for").
const SUPPORTED_PROFESSIONS = {
  Medicine: "medicine",
  Nursing: "nursing",
  Dentistry: "dentistry",
  Pharmacy: "pharmacy",
  Physiotherapy: "physiotherapy",
  Radiography: "radiography",
};

// Professions with live Writing tasks but no rows in the registry (owner brief 5 Nov 2026, one grading standard for
// every profession). Their pack is the 359 profession-neutral rows of the Medicine pack, byte for byte, with their own
// derived PRD-* rows where Medicine has its MED-W block. The legacy R01-R16 block they used to carry is retired: every
// detector it wired runs anyway through the rule engine's always-on battery.
const SHARED_CORE_PROFESSIONS = {
  veterinary: "Veterinary",
  optometry: "Optometry",
  "occupational-therapy": "Occupational Therapy",
  "speech-pathology": "Speech Pathology",
  podiatry: "Podiatry",
  dietetics: "Dietetics",
};

// The owner clarification addenda (OA-01..OA-15, 14 Sep 2026; OA2-01..OA2-20,
// ADDENDUM TWO, same day) each declare "Scope: Global Model Answer" — they are
// letter-type scoped, never profession scoped. They are carried in the registry
// under a single `profession: "Medicine"` row rather than duplicated six times,
// so a plain profession filter shipped them to the Medicine pack alone while
// every other pack's authoritySource still CLAIMED them. Addendum Two §14 makes
// that a stop-gate item: "Background placement, request placement, sentence
// control, number style, medication-list punctuation and role-based salutation
// rules are active globally — not sample-only edits." Matching on the id keeps
// the registry untouched (so REGISTRY_SHA256 stays valid) and means a future
// OA3- addendum is global by construction.
const isGlobalOwnerRule = (rule) => /^(?:OA\d*|WA)-\d+$/.test(rule.id);

// Owner Rev8 (11 Sep 2026) classifications: "Owner Override" is critical;
// "Owner Clarification", "Exception", "Avoid", "Acceptable Alternative" and
// "Preferred Style" fall through to major. An explicit row `severity` wins.
const CRITICAL_CLASSIFICATIONS = new Set(["Safety", "Hard Rule", "Hard Strategy", "Validated Override", "Owner Override"]);
// Canonical packs have no minor/info tier (README "Severity mapping").
const ROW_SEVERITIES = new Set(["critical", "major"]);

function severityOf(rule) {
  if (rule.severity !== undefined) {
    if (!ROW_SEVERITIES.has(rule.severity)) {
      throw new Error(`${rule.profession} ${rule.id}: severity must be "critical" or "major", got ${JSON.stringify(rule.severity)}`);
    }
    return rule.severity;
  }
  if (rule.authority === "OET_OFFICIAL") return "critical";
  if (CRITICAL_CLASSIFICATIONS.has(rule.classification)) return "critical";
  return "major";
}

// Optional row `applies_to`: "all" (default) or a non-empty array of the legacy
// letter-type tokens WritingLetterTypeTaxonomy.ToLegacyLetterType produces.
function appliesToOf(rule) {
  const value = rule.applies_to;
  if (value === undefined || value === "all") return "all";
  if (Array.isArray(value) && value.length > 0 && value.every((t) => typeof t === "string" && t.length > 0)) return value;
  throw new Error(`${rule.profession} ${rule.id}: applies_to must be "all" or a non-empty string array, got ${JSON.stringify(value)}`);
}

// Optional row `check_ids`: the WritingRuleEngine detectors that enforce the
// rule. Carried as params.checkIds for audit only — never a top-level checkId,
// so those detectors keep running as the always-on BUILTIN battery and their
// BUILTIN.<checkId> finding ids stay stable.
function checkIdsOf(rule) {
  const value = rule.check_ids;
  if (value === undefined) return undefined;
  if (!Array.isArray(value) || !value.every((t) => typeof t === "string" && t.length > 0)) {
    throw new Error(`${rule.profession} ${rule.id}: check_ids must be a string array, got ${JSON.stringify(value)}`);
  }
  return value.length ? value : undefined;
}

function slugSection(title) {
  return title
    .toLowerCase()
    .replace(/&/g, "and")
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/^-+|-+$/g, "");
}

function loadRegistry() {
  const raw = fs.readFileSync(REGISTRY_PATH);
  const sha256 = createHash("sha256").update(raw).digest("hex");
  if (sha256 !== REGISTRY_SHA256) {
    throw new Error(
      `Registry sha256 ${sha256} != REGISTRY_SHA256 ${REGISTRY_SHA256}: the registry was edited. ` +
        "Update REGISTRY_SHA256, the version fields and docs/canonical-rules/README.md, then rebuild.",
    );
  }
  const lines = raw.toString("utf8").split(/\r?\n/).filter(Boolean);
  return lines.map((line) => JSON.parse(line));
}

function buildRulebook(profession, folder, rules, existing) {
  const sections = [];
  const seenSection = new Set();
  for (const r of rules) {
    if (!seenSection.has(r.section)) {
      seenSection.add(r.section);
      sections.push({ id: slugSection(r.section), title: r.section, order: sections.length + 1 });
    }
  }

  const mappedRules = rules.map((r) => {
    const params = {
      classification: r.classification,
      authority: r.authority,
      evidence: r.evidence || undefined,
      aiGradingLogic: r.ai_grading_logic || undefined,
      sourceRefs: r.source_refs && r.source_refs.length ? r.source_refs : undefined,
      notes: r.notes || undefined,
      checkIds: checkIdsOf(r),
    };
    const exemplarPhrases = r.good_example && r.good_example.trim() ? [r.good_example.trim()] : undefined;
    return {
      id: r.id,
      section: r.section,
      severity: severityOf(r),
      title: r.title,
      body: r.canonical_rule,
      appliesTo: appliesToOf(r),
      enforcement: "ai-grounded",
      ...(exemplarPhrases ? { exemplarPhrases } : {}),
      params,
    };
  });

  return {
    version: "2.7.0-final-audit",
    kind: "writing",
    profession: folder,
    publishedAt: "2026-12-01T00:00:00Z",
    authoritySource:
      "OET AI Rules Master — Canonical Registry v1.6-final-audit (2026-12-01: v1.1-rev8 + owner " +
      "clarifications OA-01..OA-15, OA2-01..OA2-20, OA3-01..OA3-05, OA4-01..OA4-03, the Senior " +
      "Assessor Release Audit OA5-01..OA5-38, the cross-model audit OA6-01..OA6-02, the owner " +
      "false-positive rules WA-01..WA-04 and the owner final-audit rules WA-05..WA-13), " +
      `sha256:${REGISTRY_SHA256}`,
    sections,
    rules: mappedRules,
    // Layout/structural tables and profession-specific display metadata are not
    // modelled in the canonical registry — carry the existing file's copies
    // forward unchanged so nothing that other code/tests read is silently lost.
    ...(existing && existing.tables !== undefined ? { tables: existing.tables } : {}),
    ...(existing && existing.professionSpecific !== undefined ? { professionSpecific: existing.professionSpecific } : {}),
  };
}

function buildSharedCoreRulebook(folder, label, medicine, existing) {
  const sectionTitle = `${label}-specific`;
  // A profession row is "major" in every canonical pack (README "Severity mapping"); the renderer only shows critical and
  // major rows, so the two minor PRD rows were invisible to the grader. The info row is a scope note, not a rule.
  const own = existing.rules
    .filter((r) => r.id.startsWith("PRD-"))
    .map((r) => ({ ...r, section: sectionTitle, severity: r.severity === "info" ? "info" : "major" }));
  if (own.length === 0) throw new Error(`${folder}: no PRD-* rows found, refusing to drop the profession block.`);

  const rules = [];
  let placed = false;
  for (const r of medicine.rules) {
    if (!r.id.startsWith("MED-W-")) {
      rules.push(r);
    } else if (!placed) {
      rules.push(...own);
      placed = true;
    }
  }

  return {
    version: medicine.version,
    kind: "writing",
    profession: folder,
    publishedAt: medicine.publishedAt,
    authoritySource:
      `${medicine.authoritySource} | ${label}: the 359 profession-neutral rules are ported by id from the Medicine book ` +
      "(owner brief 5 Nov 2026, one grading standard for every profession) and the legacy R01-R16 block is retired. The " +
      "profession block PRD-* stays PROFESSION_RESOURCE_DERIVED from the ULTIMATE FINAL handoff: it is not official OET or " +
      "Dr Hesham direct teaching, and a later approved source pack supersedes it.",
    sections: medicine.sections.map((s) =>
      s.title === "Medicine-specific" ? { ...s, id: slugSection(sectionTitle), title: sectionTitle } : s,
    ),
    rules,
    tables: medicine.tables,
    professionSpecific: existing.professionSpecific,
  };
}

function main() {
  const registry = loadRegistry();
  const activeWriting = registry.filter((r) => r.skill === "Writing" && r.active_for_ai === true);
  if (activeWriting.length === 0) throw new Error("No active Writing rules found in registry — refusing to write empty rulebooks.");

  let failures = 0;
  const emit = (folder, book, count) => {
    const targetPath = path.join(ROOT, "rulebooks/writing", folder, "rulebook.v1.json");
    const serialized = JSON.stringify(book, null, 2) + "\n";
    if (CHECK_ONLY) {
      const current = fs.existsSync(targetPath) ? fs.readFileSync(targetPath, "utf8") : null;
      if (current !== serialized) {
        console.error(`STALE: ${folder} — working-tree file does not match canonical build output. Re-run without --check.`);
        failures++;
      } else {
        console.log(`OK: ${folder} (${count} active rules, up to date)`);
      }
      return;
    }

    fs.writeFileSync(targetPath, serialized);
    console.log(`wrote ${targetPath} (${count} active rules)`);
  };

  let medicine = null;
  for (const [regProfession, folder] of Object.entries(SUPPORTED_PROFESSIONS)) {
    const rules = activeWriting.filter((r) => r.profession === regProfession || isGlobalOwnerRule(r));
    if (rules.length === 0) {
      console.error(`FATAL: zero active Writing rules for ${regProfession} — refusing to overwrite ${folder} with an empty set.`);
      failures++;
      continue;
    }

    const targetPath = path.join(ROOT, "rulebooks/writing", folder, "rulebook.v1.json");
    const existing = fs.existsSync(targetPath) ? JSON.parse(fs.readFileSync(targetPath, "utf8")) : null;
    const book = buildRulebook(regProfession, folder, rules, existing);
    if (folder === "medicine") medicine = book;
    emit(folder, book, rules.length);
  }

  for (const [folder, label] of Object.entries(SHARED_CORE_PROFESSIONS)) {
    const targetPath = path.join(ROOT, "rulebooks/writing", folder, "rulebook.v1.json");
    const book = buildSharedCoreRulebook(folder, label, medicine, JSON.parse(fs.readFileSync(targetPath, "utf8")));
    emit(folder, book, book.rules.length);
  }

  if (failures > 0) {
    console.error(`${failures} profession(s) failed.`);
    process.exit(1);
  }
}

main();
