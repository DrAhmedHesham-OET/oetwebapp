# SESSION STATE

Session: reading-closure-pass-fail-2026-10-24
Goal: Answer the owner's 24 Oct 2026 "Reading Reply" with a PASS/FAIL report: the 213 questions missing a passage split into real replacement PDFs and page-only gaps, the 66 key conflicts with quotations, the remaining validation failures with the technical ones fixed, four production candidate-mode tests with the QA account, and the Claude Max usage/paid-API position.
Mode: done
Updated: 2026-10-24T00:05:00Z
Branch: main
HEAD: 32f5794db

<!--
The current run's working memory. This is layer 2 of three:
  1. AGENTS.md / .github/instructions/**  permanent rules
  2. SESSION_STATE.md + TASKS.json         this run        <- you are here
  3. VERIFICATION.md / git / Actions runs  objective truth

Rules
- Header keys are required, and `Mode` must be plan | execute | verify | blocked | done.
- The seven H2 sections below are required and the order is load-bearing
  (`pnpm run ax:check` enforces it).
- Never tick a gate without evidence. A `PASS` row needs a run id, a workflow
  file, or `local:<command>`. Record real runs with `pnpm run ax:record`.
- Keep it short. It is working memory, not a history file.
- Two sessions writing this at once? Take the newer `Updated:` block wholesale —
  do not hand-merge. The durable, merge-safe ledger is PROGRESS.md.
-->

## Objective

Owner brief: "Reading Reply" (24 Oct 2026), five numbered asks. Delivered as
`docs/READING-PASS-FAIL-2026-10-24.md` with three appendices built from production:
the passage list (7 files / 85 questions need a replacement PDF, 57 parts / 128
questions need none), the 66 key conflicts (with a tutor CSV under
`docs/reading-reports/`), and the 38 remaining validation failures. Three checker
defects were fixed in the same round and proved in production (11 drafts
revalidated in one batch with no model call).

## Acceptance criteria

- [x] AC-1 Missing passages split into "replacement PDF needed" (7 files, 85 questions) and "page gap inside a readable part" (57 parts, 128 questions), with the exact file names.
- [x] AC-2 66 key conflicts listed with approved answer, the second reading's choice and the quotation; a CSV for the tutor; no key changed.
- [x] AC-3 Validation failures reviewed: 3 checker defects fixed (`forbidden_wording`, `evidence_garbled`, `quote_not_in_source`) plus contraction folding; 11 production drafts revalidated with no AI call; 38 remain, each listed.
- [x] AC-4 Four production attempts (Part A only, Part B only, Part C only, Full) with the QA account: scope, part-specific PDFs, saved highlights, correct/incorrect/unanswered, reasoning panels, historical attempts.
- [x] AC-5 Claude Max: no paid API path is structurally possible for Reading background work; the inert usage ceiling now has two admin estimates.

## Decisions (do not revisit)

- D-1 A key is never changed without owner/tutor approval. The 26 truncated Nova keys are listed for approval, not repaired.
- D-2 The `ChecksRevision` prompt version is deliberately NOT bumped: a bump resets attempts and would regenerate all 317 held questions. The re-check pass (`RecheckHeldDraftsAsync`) applies the fixed checks to held drafts with no model call, which is what the owner asked for.
- D-3 `ExpandContractions` lives inside `AnswerInEvidence` only, so the paper's stored text version and the question fingerprint never move.
- D-4 The two Claude Max estimates default to 0 (off): the plan's token allowance is not published and must come from the owner.
- D-5 Three Reading tests were granted to the single QA learner through the audited admin action, matching the Listening grant of 23 Oct.

## Touched files

| Path | Change |
| --- | --- |
| backend/.../Services/Reading/ReadingReasoningText.cs | letter-spacing ignores printed shorthand; meta wording no longer matches the paper's own words; ellipsis fragments verified instead of refused; accurate "too short" verdict |
| backend/.../Services/Reading/ReadingReasoningPrompts.cs | contraction folding for the answer check; new "too short" message |
| backend/.../Services/Reading/ReadingReasoningService.cs | the 75 % usage pause measures the admin estimate when the sidecar reports no cap |
| backend/.../Services/TunableConfig/Tunables.Reading.cs | two admin-owned Claude Max token estimates (5-hour, weekly) |
| docs/READING-PASS-FAIL-2026-10-24.md | the PASS/FAIL report |
| docs/reading-reports/reading-key-conflicts-2026-10-24.csv | the 66 conflicts for the tutor |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| ship-gate | pnpm run ship:gate | local:ship:gate | PASS |
| build (32f5794db) | build-images.yml | 40030863317 | PASS |
| deploy (32f5794db) | production-deploy.yml | 40031529172 | PASS |

## Blockers

- 85 questions need 7 PDFs only the owner can supply (Anna Hartford 2 Part A; Atlas 16/17/18 Parts B and C).
- 26 Nova questions store a truncated key, so a correct answer can be marked wrong until the owner approves the repair.
- The Claude Max usage pause cannot fire until the owner enters the two token estimates.
- Mobile rendering was not verified: this environment has no device, phone viewport or screenshot capability.

## Next action

Owner: (1) send the 7 PDFs, (2) rule on the 66 key conflicts in the CSV, (3) approve the 26 Nova key repairs,
(4) enter the two Claude Max token estimates. On approval of (3), repair the keys from the paper text and let the
accepted-answer re-mark credit the affected attempts.
