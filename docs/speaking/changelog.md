# Speaking Module Changelog

Module-scoped change log. The repo-wide `CHANGELOG.md` references this file.

## Conventions

- One entry per plan phase landing in production (not per PR).
- Each entry records: date, plan phase, surfaces shipped, feature-flag state, rollback used (if any).
- New entries go at the top.

---

## 2026-11-19 — Scoring alignment (owner handover "Speaking AI critical scoring fixes")

- Grader `speaking.score.v7`, reviewer `speaking.grade.review.v5`, Speaking rulebooks 1.1.0 (all seven professions). Detail, item-by-item mapping to the handover and the
  steps that stay with the owner and the developer team: `docs/speaking/SCORING-ALIGNMENT-2026-11-19.md`.
- New: server-derived scenario context for the grader, principles 15 to 21, `SpeakingFeedbackGuard` (admin switch `speaking.feedback_guard_enabled`, default on), retired
  keyword-absence findings in the supplementary auditor (C# and TS), "immunisation"/"vaccination" never jargon, on-demand self-check T01-T16 on Admin > Speaking.
- Also: opt-in admin re-grade of old single-card attempts (Admin > Speaking), labelled "reassessed", never charged, old result kept.
- Rollback: `gh workflow run production-deploy.yml -f sha=<previous-sha>`; the feedback guard also switches off from Admin > Settings. Existing reports are not rewritten.

---

## 2026-05-21 — Plan finalized + fleet executed

- Plan file: `~/.claude/plans/1-oet-speaking-module-sequential-candy.md`.
- 20-agent fleet executed phases P1–P12 plus tooling, ops, governance, security packs.
- Feature flag: `Features__SpeakingV2 = false` (default). Cohort rollout pending operational sign-off.
