# Map: Writing

Pass marks, rulebook loading and provider order are in [scoring-and-grounding.md](scoring-and-grounding.md).

## Rules (read before any Writing change)

- `docs/WRITING-MODEL-ANSWER-RULES.md` — the owner's permanent Writing directives; newest owner clarification wins;
  case notes / source PDF outrank the Model Answer (§4A). Compulsory per `AGENTS.md`.
- `docs/canonical-rules/README.md` — the rule registry, its supersession table; never hand-edit `rulebook.v1.json`.
- `docs/WRITING-PAPER-BASED.md` — Paper-Based format (confidence gate §3, manual UAT §8).
- `docs/WRITING-FINAL-FIX-PACK-2026-10-17.md` — candidate-facing wording (no "AI") and the answer-leak guard; dated, but
  its wording rules are restated as permanent in `AGENTS.md`.
- `docs/ops/WRITING-AI-PROVIDERS.md` — providers, sidecars, Codex access tokens.
- Dated records, historical only (archived in git): WRITING-FINAL-SOURCE-AUDIT-2026-10-09.md, WRITING-CONTENT-DATA-ENTRY-ANALYSIS.md, and writing-rev8.

## Versions: read the code, not the prose

- Active validator id: `ValidatorVersion` in `backend/src/OetLearner.Api/Services/Rulebook/WritingRuleEngine.Rev8.cs`.
  Validator ids quoted in `AGENTS.md` and the rule docs are the id each rule round introduced, not the current one.
  A stored Model Answer is Ready only for the id it was verified under
  (`backend/src/OetLearner.Api/Services/Writing/WritingTaskModelAnswerService.cs`).
- Rulebook version: the `"version"` field inside `rulebooks/writing/<profession>/rulebook.v1.json` (the filename
  never changes). `scripts/rulebooks/build-canonical-writing-rulebooks.mjs` rebuilds six professions from the registry.
- Rule-pack version on a report: the released pack row in the database (`WritingAssessmentPackVersion`), resolved by
  `backend/src/OetLearner.Api/Services/Writing/WritingAssessmentPreflightService.cs`.

## Backend

- `backend/src/OetLearner.Api/Services/Writing/WritingSubmissionEvaluationPipeline.cs` — **the** candidate grading
  pipeline (submit, idempotency, grade, report). `WritingEvaluationPipeline.cs` beside it is only a compatibility
  adapter; never add a second paid grading path there.
- `backend/src/OetLearner.Api/Services/Writing/WritingGradeChain.cs` — in-run provider failover;
  `backend/src/OetLearner.Api/Services/Writing/Review/WritingGradeReviewer.cs` — the second-pass reviewer.
- `backend/src/OetLearner.Api/Services/Writing/WritingValidWordingGuard.cs` — the valid-wording firewall in code (a person
  descriptor, a correctly written age, a correctly spaced value and unit are never a fault), applied on the primary grade,
  the reviewer's reply and at read time; `WritingReReviewService.cs` + `WritingSubmissionEvaluationPipeline.ReReviewAsync` — the Writing hub's Re-review panel (reviewer on the stored first-stage grade, admin click only); `WritingGradingParityCheck.cs` — the per-profession parity rows of the admin
  validator self-check. Record: `docs/WRITING-GRADING-PARITY-2026-11-06.md`. The owner-taught wording (at/of, HbA1c and LDL-C, family history,
  "suggestive of / consistent with", WA-01..WA-04, firewall items 35-38) is also decided by the guard's `clinical_value_wording`,
  `family_history_wording` and `diagnostic_introduction` kinds; record: `docs/WRITING-FALSE-POSITIVE-WA-2026-11-25.md`. The owner
  final-audit house rules (additive linkers and "To add,", Re:/DOB layout, word count, doses in digits, date family, urgent referrals,
  patient reference and neutral observations, professional output; WA-05..WA-13, firewall items 41-49, never double-counting) are
  decided by the kinds `additive_linker`, `reference_line_layout`, `word_count_guide`, `dose_digits`, `date_format_family` and
  `neutral_observation`; record: `docs/WRITING-SPEAKING-FINAL-AUDIT-2026-12-01.md`.
- `backend/src/OetLearner.Api/Services/Writing/WritingResultRelease.cs` — the 15-minute release hold;
  `WritingGradePriority.cs` — the OET Mastery priority lane (never shortens the hold).
- `backend/src/OetLearner.Api/Services/Rulebook/WritingRuleEngine.cs` and its partial files — the deterministic
  validator. A validator that misses a visible defect is fixed here, never by rewording the letter.
- `backend/src/OetLearner.Api/Services/Rulebook/WritingReaderKnowledge.cs` — who the reader is to the patient (known reader rule, rules doc §3A).
- `backend/src/OetLearner.Api/Services/Rulebook/ClinicalAbbreviationGlossary.cs` — QD / QID / QOD / OD meanings.
- `backend/src/OetLearner.Api/Services/Writing/Paper/WritingPaperConfidenceGate.cs` — Paper-Based handwriting gate.
- `backend/src/OetLearner.Api/Services/Writing/WritingCaseNoteAnswerGuard.cs` — strips answer pages from case notes
  for non-admins; `WritingAnswerLeakAuditService.cs` — the admin scan.
- Endpoints: `backend/src/OetLearner.Api/Endpoints/WritingSubmissionEndpoints.cs`,
  `backend/src/OetLearner.Api/Endpoints/WritingPaperEndpoints.cs`,
  `backend/src/OetLearner.Api/Endpoints/WritingTaskAdminEndpoints.cs`,
  `backend/src/OetLearner.Api/Endpoints/WritingTaskModelAnswerAdminEndpoints.cs` (validator self-check).

- `backend/src/OetLearner.Api/Services/Writing/WritingSourcePresence.cs` + `WritingSourceAddress.cs` — the "fact is in the
  case notes" proof (dates, measurements, addresses) used by the pipeline, the reviewer and the candidate projection;
  `WritingLetterQuote.cs` — only letter text is quoted back to a candidate, omissions are "Missing from your letter".
  Record: `docs/WRITING-MARKING-ACCURACY-2026-11-30.md`.

## Frontend

- `app/(learner)/writing/page.tsx` — Writing hub; `app/(learner)/writing/submissions/[id]/grading/page.tsx` — the one
  post-submit screen for Paper-Based and Computer-Based (countdown from server `releaseAt` / `serverNow`).
- `components/domain/writing/` — exam components; `components/domain/writing/paper/` — Paper-Based.
- `lib/writing/api.ts`, `lib/writing/release.ts` (server-anchored countdown), `lib/writing/paper-api.ts`.
- `lib/rulebook/check-ids.ts` — the frozen Writing check-id registry.
- Admin: `app/admin/writing/page.tsx` (validator self-check), `app/admin/writing/paper/page.tsx`,
  `app/admin/writing/tasks/case-note-audit/page.tsx`.

## Known stale references

The regression test classes that older Writing docs and `AGENTS.md` name (Rev8, Addendum Two, Clarifications Three,
Senior Audit G1-G7) were deleted with all test code on 2026-10-08. The rules they encoded still bind; agents enforce
them by reading the rule docs and the validator, and the admin validator self-check is the in-product evidence.
