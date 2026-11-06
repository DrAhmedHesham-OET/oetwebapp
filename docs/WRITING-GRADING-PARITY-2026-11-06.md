# Writing grading parity across professions (owner brief 5 Nov 2026)

Status: shipped and verified live on 6 Nov 2026 (release `f620f0d8a`, which contains the fix `2e63017f7` and its follow-up `a5acb5af2`).
The open items E1, X1 and X2 were closed the same day on the owner's order (section G, release `28953de91`); sections A to D describe the state before that.
Not tested by automated QA: the repo has none (AGENTS.md, "NO AUTOMATED QA ANYWHERE"). Every number below is either a read-only
production query or the output of the on-demand admin Validator self-check on the deployed build.

## 0. Verdict in five lines

1. The reported Pharmacy card was **not Pharmacy-specific**. The same finding exists on Medicine ("Pregnant lady", rule OW-017, Minor,
   Genre & Style). Medicine is not graded more kindly: it simply has 212 of the 408 stored reports.
2. Grader, reviewer, severity doctrine, false-positive firewall, scoring and release path are **one set of code for all 13 professions**.
   Only the rulebook reference rules differ (section B). The one real divergence, six professions on the legacy rulebook (E1), is closed (section G).
3. The structural cause of "preference shown as a deduction": the grader's reply format allowed `critical | major | minor` only, so an
   optional suggestion could only be filed as a scored Minor. The firewall had no rule for person descriptors, age notation, value and
   unit notation, or optional personal details, and one card could bundle a register point with a relevance point.
4. Fixed in code for every profession: a new firewall (items 29-34), `advisory` allowed in the grader reply, a deterministic
   `WritingValidWordingGuard` (primary grade, reviewer reply, read time), reviewer prompt v3 with computed checks.
5. Historical impact is small and measured (section D): 3 findings in 3 reports in the whole history. Those letters and every letter released without a review were re-reviewed on the owner's order (section G).

## A. Root-cause report

### The reported example (Pharmacy, submission `e64d92d6…`, report `f6a96f25…`, graded 4 Nov 2026 20:43 UTC, Paper-Based, routine referral)

| Question | Answer |
| --- | --- |
| What was flagged? | "a 20-year-old married lady": rule `OW-017` (formal register), Minor, Genre & Style. Message: "'Lady' is informal ... Her marital status is not relevant ...". |
| Who produced it? | The primary grader (`claude-opus-5-5`). Not a deterministic rule. |
| Was it a coaching suggestion or a deduction? | A **scored** Minor finding. The grader cannot file coaching as advisory (reply format), so it was score-bearing. |
| What did the reviewer do? | `gpt-6.1-sol` (account 2) ruled 27 of the 40 findings and did not list this one; an unlisted finding is confirmed by the contract. It raised Genre & Style 3 → 4 and Organisation 3 → 4 citing other findings (capitalisation, detached sentences). |
| Did it cause the 4/7? | It cannot be isolated. The 4/7 is the reviewed value; the criterion also carries capital-letter, register and "Yours Sincerely" faults. The card was a confirmed Minor in that criterion, so it was part of what the criterion score reflected. |
| What was wrong with the card? | It filed a register preference as an error, called "lady" informal without any reader impact, and bundled a relevance point (marital status) into a Genre & Style card. Age notation itself was never flagged. |

### Why the finding survived

1. Grader reply format (`AiGatewayService`, Writing Score reply): "Use severity critical | major | minor only". No advisory route at the first stage.
2. Firewall `CandidateGradingRules` items 1-28 had nothing on descriptors, age, value/unit notation or optional personal details.
3. Severity policy: a grader finding that cites a rulebook id absent from the check registry (`OW-017`) is "a detected mistake" and stays score-bearing at the grader's severity.
4. Reviewer prompt had no principle for it, and it only rules on the findings it chooses to list.

### Divergence points between Medicine and the other professions (all checked in code and in production)

| Point | Result |
| --- | --- |
| Grader prompt builder, rubric request, parser, severity policy, report builder | One implementation (`WritingSubmissionEvaluationPipeline`, `WritingCandidateSeverityPolicy`). No profession branch. |
| Saved provider order | One stage `writing.grade` (paid API → Claude Max ×2 → Gemini) and one `writing.grade.review` (Codex ×3 → API). No per-profession route. |
| Model actually used (live, since 12 Oct 2026) | Grader `claude-opus-5-5` for every profession; reviewer `gpt-6.1-sol` (Codex accounts 1-3) or `claude-opus-5-5` (API fallback). |
| Reviewer gating | No profession condition anywhere. Coverage since enforcement began (8 Oct): Medicine 111 of 124 reports reviewed, Pharmacy 28 of 36, Physiotherapy 8 of 8, Nursing 6 of 7, every other profession 1 of 1. The gaps are blank letters and `review_unavailable` outages, not a rule. |
| Rulebook | Six canonical packs (Medicine, Pharmacy, Physiotherapy, Nursing, Dentistry, Radiography) share the same 346 rules; each adds 5, 15, 15, 12, 12, 12 profession rules. Six other professions run the legacy 1.2.0 pack (exception E1). |
| Deterministic validator | Profession enters only through `NonPrescribingProfessions` (a dose check) and one optometry `OD` exception. |
| Rule-pack resolution | A label only (`WritingAssessmentPackVersions`); it changes no prompt text. |

## B. Shared-rules proof

* One candidate contract: `WritingRev8HouseStyle.CandidateGradingRules` (firewall items 1-34, source-grounding check, Addendum Five R1-R9, severity calibration) is placed in the system prompt (guardrail 11) and in the user input for every profession and letter type.
* One reviewer: `WritingReviewPrompt` v3 + `WritingReviewApplier`; one guard: `WritingValidWordingGuard`; one severity doctrine: `WritingCandidateSeverityPolicy`.
* Proof on the live build: the admin Validator self-check, group **Parity**, builds the real grounded grading prompt for each of the 13 professions across the six letter types and asserts the part from "## Guardrails (STRICT)" to the end is byte-identical and carries items 28-34; it prints the rulebook version and applied rule count per letter type.

## C. Regression report

Run on the deployed build (admin Writing hub, Validator self-check). Cases T01-T08 are run once against the real guard; T09/T10 (reviewer applier) and T11 (real grading prompt contract) are run once **per profession**. T12 is covered by the same code path for typed and Paper-Based letters (the paper transcript is the letter the grader and the guard see; a quote is only demoted when it appears in that transcript). No AI provider is called by any row. See "Live evidence" at the end.

| Test | What the row proves |
| --- | --- |
| T01 a-d | "lady" register note → coaching; the relevance point moves to Conciseness; a descriptor shown to be demeaning, or next to an invented fact, keeps its finding. |
| T02 a-f | "a 20-year-old woman", "a 20-year-old lady", "Mrs Aoki, aged 20", "she is 20 years old" accepted; "a 20 years old woman" (real hyphen fault) and an age that contradicts the DOB keep their findings. |
| T03 a-c | "70 kg", "37.8 °C" accepted; "70kg" (real spacing fault) keeps its finding. |
| T07 a-b | Wrong dose and unsupported fact keep their findings. |
| T08 a-d | A quote that is in neither the letter, the notes nor the task is flagged for the reviewer; real quotes and omission markers are not. |
| T09/T10 per profession | The real `WritingReviewApplier` turns the descriptor finding into coaching, keeps the genuine spelling defect, accepts the justified Genre & Style rise, and the raw total, band and rows agree. |
| T11 per profession | Real grading prompt contract identical; rulebook version and rule counts listed. |
| T04, T05, T06 | T04 (known GP vs new specialist) is the existing `Reader` probe group (13 rows) plus firewall item 28; T05 is firewall item 32 plus the T01a relevance routing; T06 is firewall items 1-27, unchanged. |


### Live result (admin Writing hub, Validator self-check, run 6 Nov 2026 05:42 local on release `f620f0d8a`)

**111 of 111 rows passed, 0 failed** (48 of them are the Parity group; the rest are the earlier abbreviation, source-grounding and known-reader rows, which still pass). The check never calls an AI provider.

Per-profession contract row (real grounded grading prompt, six letter types each). Every profession returned the **same contract hash `D3074ABBA3E3`**, and the "All professions" row confirms one hash.

| Profession | Rulebook | Applied rules (routine / urgent / discharge / transfer / non-medical / other) |
| --- | --- | --- |
| Medicine | 2.5.0-cross-model-audit | 345 / 349 / 345 / 345 / 345 / 345 |
| Pharmacy | 2.5.0-cross-model-audit | 355 / 359 / 355 / 355 / 355 / 355 |
| Physiotherapy | 2.5.0-cross-model-audit | 355 / 359 / 355 / 355 / 355 / 355 |
| Nursing | 2.5.0-cross-model-audit | 352 / 356 / 352 / 352 / 352 / 352 |
| Dentistry | 2.5.0-cross-model-audit | 352 / 356 / 352 / 352 / 352 / 352 |
| Radiography | 2.5.0-cross-model-audit | 352 / 356 / 352 / 352 / 352 / 352 |
| Other allied health | 2.5.0-cross-model-audit | 405 / 412 / 408 / 402 / 411 / 402 |
| Veterinary | 1.2.0-ultimate-final (E1) | 167 / 183 / 181 / 165 / 174 / 165 |
| Optometry, Occupational Therapy | 1.2.0-ultimate-final (E1) | 174 / 190 / 188 / 172 / 181 / 172 |
| Speech Pathology, Podiatry | 1.2.0-ultimate-final (E1) | 174 / 190 / 188 / 172 / 181 / 172 |
| Dietetics | 1.2.0-ultimate-final (E1) | 175 / 191 / 189 / 173 / 182 / 173 |

Medicine applies the fewest rules of the six canonical professions (its profession-specific set is 5 rules; Pharmacy and Physiotherapy add 15). No profession is held to a stricter canonical rule set than Medicine; the legacy-pack professions are the only ones with different wording (E1).

Reviewer applier row, every one of the 13 professions: the valid-wording finding became coaching, the genuine spelling defect stayed Minor, Genre & Style 3 → 4 was accepted, raw total 23/38, grade C+. Reviewer prompt row: one doctrine hash for all 13 professions.

## D. Historical impact

Read-only queries on production (6 Nov 2026), all `AI` findings in the 378 stored reports that carry findings (8,384 findings):

| Class | Findings | Reports | Professions |
| --- | --- | --- | --- |
| Person descriptor register note (score-bearing Minor) | 3 | 3 | Medicine 1, Pharmacy 2 |
| Correct age called a number-format fault | 0 | 0 | none |
| Correct value/unit called a number-format fault | 0 | 0 | none |

Reviewer outcome (reports with a completed review): Medicine 111, Pharmacy 28, Physiotherapy 8, Nursing 6, others 1 each. The reviewer **raised** the score in 76/111 (Medicine, +16.6 points on average over all reviewed letters) and 18/28 (Pharmacy, +12.5) and lowered it once in total. So the first-pass grader systematically over-penalises, and a letter released **without** a review is on the lower number. 15 letters were released unreviewed after a reviewer outage (`review_unavailable`): Medicine 11, Pharmacy 4. This is not profession-specific.

Decisions:
* Labels: the three corrections now render as optional coaching on every result page (read-time repair). Scores stay as stored: the guard never recalculates a grade.
* No regrade performed. The evidence does not isolate a deduction (the criterion score also carries other faults), and a regrade re-runs a model that moved one letter by up to 80 points on an unchanged transcript. A regrade of the 3 attempts, or a re-review of the 15 unreviewed letters, is an owner decision (exceptions register X1, X2). No credit was charged or refunded.

## E. Deployment proof

| Item | Value |
| --- | --- |
| Fix commits | `2e63017f7` (fix), `a5acb5af2` (follow-up after an independent code review) |
| First release carrying the fix | `ec100ca12`: Build images green, Deploy production run 42134393965 success, `X-Oet-Release` on web and API, serving image check OK, `/health/ready` and `/health/live` 200 |
| Release carrying the follow-up (live now) | `f620f0d8a`: Build images run 42137320046 success, Deploy production run 42138379019 success |
| Failed intermediate build | Run 42135273459 for `a5acb5af2` failed in `CandidateEndpoints.cs` (another session's registration code, missing `ExecuteUpdateAsync`); no Writing file was in the error list. The deploy was skipped and production stayed on `ec100ca12`; the other session fixed it in `f620f0d8a`. |
| Migration | None |
| Rollback | Admin switch (section "Rollback"), or `gh workflow run production-deploy.yml -f sha=bcb655929` (the release before the fix) |
| Screenshots | Not taken: the browser screenshot call timed out. The evidence is the live self-check text above. Real-account result pages were not opened (no learner session). |

## F. Exceptions register

| Id | Item | Status |
| --- | --- | --- |
| E1 | Six professions (Veterinary, Optometry, Occupational Therapy, Speech Pathology, Podiatry, Dietetics) ran the legacy 1.2.0 rulebook (172 R-series rules, no OW/DH/G/OA families), older and stricter in wording. | **Closed** (section G): every pack now carries Medicine's shared rows word for word. |
| X1 | Three stored corrections (1 Medicine, 2 Pharmacy) were scored Minor before the fix. | **Closed** (section G): the three letters were re-reviewed; each rose. |
| X2 | 15 letters were released without a review. The reviewer raises scores on average. | **Closed** (section G): the 15 and 2 older flagged letters were re-reviewed. The cause was not an outage. |
| X3 | The guard is deliberately narrow (three classes). Other "preference as error" patterns are handled by the firewall text and the reviewer, not by code. | By design. Extend only from evidence. |
| X4 | A Paper-Based transcript can differ from the handwriting; the guard and reviewer see the transcript only. | Existing Paper-Based rules (`docs/WRITING-PAPER-BASED.md`). |
| X5 | The paid Anthropic API, the reviewer's fallback, has answered `provider_quota_exhausted` since 31 Oct 2026 11:57 UTC (111 failures in the 7 days to 6 Nov). Grading still works through Claude Max; the reviewer has no working fallback until the account is topped up. | **Owner action.** |
| X6 | 37 letters of 400 characters or more (9 Sep to 6 Oct 2026, before the reviewer began) never had a review, plus 112 blank or very short reports. None of that length since 8 Oct is missing one. Of the 37: 29 are test accounts (20 `WQA ...`, 7 `Rev8 Writing QA Nursing`, 2 `Writing QA Spotcheck`), 5 are the owner's own account, and 3 are from 2 other learners (`6dc0daf2` and `14b3d987` at 111 words, `e4cb8ceb` at 70 words; no payment on either). | **Owner decision** on the 3 learner letters only. The 34 test and owner letters need nothing. |
| X7 | The /500 figure is a holistic estimate inside a corridor around the raw total, not a function of it (raw 22 stands at 280, 300 and 320). A 5-word letter, raw 0/38, moved 0 to 20/500, still Grade E. | Existing behaviour, not changed. |

## G. Closing E1, X1 and X2 (owner order 6 Nov 2026: "fix all these issues, make sure nothing is left behind")

### E1: one rulebook core

* `scripts/rulebooks/build-canonical-writing-rulebooks.mjs` (`SHARED_CORE_PROFESSIONS`) now builds Veterinary, Optometry, Occupational Therapy, Speech Pathology, Podiatry and Dietetics from Medicine's 346 shared rows word for word, plus each profession's own `PRD-*` rows. All are `2.5.0-cross-model-audit`.
* Other Allied Health keeps its other R-series rows (16 Oct owner decision); three that contradicted firewall items 29 and 30 (R06.9, R07.9, R12.21) were retired.
* Applied rules, live (routine / urgent / other letter types): Veterinary 341 / 345 / 341; Optometry, Occupational Therapy, Speech Pathology, Podiatry 348 / 352 / 348; Dietetics 349 / 353 / 349. The six canonical packs are byte-identical to before.
* Model Answers are not hidden by the move (the candidate gate reads status, visibility and validator version). A read-only dry run under the new packs passed 30 of 30 (Dietetics 10, the other four with tasks 5 each; Veterinary has none). The stored rule-pack label and hash on those answers stay as they were: they are not a gate.

### Why letters lost their review: not an outage

The reviewer was being cut off. A Codex attempt had 240 s in the saved order and the sidecar killed the CLI at 300 s, while a letter with many findings needs longer. So the **weakest letters, which gain most from a review, were the ones that lost it.**

| Findings on the letter | 20 or fewer | 21-30 | 31-40 | 41-50 | 51-60 | 61-70 |
| --- | --- | --- | --- | --- | --- | --- |
| Review attempts cut off | 0% (9 runs) | 3% (66) | 14% (43) | 26% (23) | 78% (9) | 100% (1) |

Fix, all admin-configurable: Codex attempts 420 s (saved stage `writing.grade.review` version 3, audited, order and on/off unchanged), Writing phase budget `writing.review_phase_seconds` 600, Codex sidecars `WRITING_CODEX_CLI_TIMEOUT_MS` 900000 (Claude Max stays at 300 s), subscription sidecar client `ai.subscription_sidecar_timeout_seconds` 900.

### X1 and X2: the re-review tool

Admin > Writing > "Re-review finished letters" (`GET|POST /v1/admin/writing/re-review`, `ReReviewAsync`, `WritingReReviewWorker` in the ai-worker). It runs the reviewer on the stored first-stage grade: no new first-stage grade, no credit, the current result stays until the review succeeds, one letter at a time, and it never parks Codex for live letters. A result is never lowered unless `writing.re_review_may_lower` is on (default off). The candidate is told only when a score changes. The previous grade and findings are kept in the `writing.rereview.applied` audit row.

### Result: 20 letters, 14 learners, 0 failed, 0 retries, 0 kept, 0 refused

All on `writing-codex-sub-3`; average 272 s, longest 478 s (would have been cut off before the fix). Every letter kept its visibility and its place in the learner's history, has one report, six criteria, one Model Answer, and raw equal to the sum of its criteria. All 20 notices reached the in-app inbox; 19 e-mails were delivered and 1 was suppressed because that learner has unsubscribed.

| Letter | Profession | Why | Score /500 | Raw /38 | Grade change |
| --- | --- | --- | --- | --- | --- |
| `f76aa533` | Nursing | Unreviewed (older) | 330 → 360 | 26 → 30 | C+ → **B** |
| `c93f32e1` | Medicine | Unreviewed | 270 → 320 | 20 → 22 | C → C+ |
| `6c902439` | Medicine | Unreviewed | 260 → 300 | 19 → 22 | C → C+ |
| `cc8d3394` | Medicine | Unreviewed | 270 → 300 | 20 → 24 | C → C+ |
| `9f138677` | Medicine | Unreviewed | 280 → 300 | 20 → 23 | C → C+ |
| `e1338def` | Medicine | Unreviewed | 300 → 330 | 23 → 26 | |
| `f0063e05` | Medicine | Valid wording | 310 → 330 | 24 → 26 | |
| `72572915` | Medicine | Unreviewed | 290 → 290 | 24 → 25 | |
| `15a07274` | Medicine | Unreviewed | 260 → 290 | 20 → 23 | |
| `2fdece35` | Pharmacy | Unreviewed | 250 → 280 | 18 → 22 | |
| `17cb419c` | Pharmacy | Unreviewed | 240 → 280 | 15 → 19 | |
| `db8bc4b0` | Medicine | Unreviewed | 240 → 270 | 16 → 19 | |
| `50686653` | Pharmacy | Unreviewed | 230 → 270 | 16 → 20 | |
| `ba56b52d` | Medicine | Unreviewed (pilot) | 250 → 260 | 18 → 19 | |
| `2a47130a` | Medicine | Unreviewed | 220 → 250 | 17 → 20 | |
| `49bde060` | Pharmacy | Valid wording | 230 → 250 | 16 → 18 | |
| `e64d92d6` | Pharmacy | Valid wording (the reported card) | 230 → 250 | 16 → 17 | |
| `9b36186a` | Medicine | Unreviewed | 180 → 190 | 15 → 17 | |
| `f70b7432` | Pharmacy | Unreviewed | 140 → 160 | 11 → 13 | |
| `9bc5ead3` | Pharmacy | Unreviewed (older, 5 words) | 0 → 20 | 0 → 0 | |

Average rise 26 points; none fell. For comparison, the reviewer's average on Medicine letters generally is +16.6: these were weak letters with many findings. The rises are the reviewer's judgement within the applier's bounds; nobody read the 20 letters against them.

Medicine `0b0066d5` ("housekeeper lady") was not re-reviewed: that finding is a real invented fact, not valid wording.

A related guard defect found while building the list, fixed in `f109df7b1`: "no space after commas" and "use the space for..." were being read as age-format complaints and shown as "the age is written correctly" at read time on two letters. No stored row had changed.

### Live proof (6 Nov 2026)

| Item | Value |
| --- | --- |
| Releases | `6d50143c0` (rulebooks, tool), `f109df7b1` (guard), `28953de91` (reviewer limits, own worker; live now) |
| Runs for `28953de91` | Build images 42211502341, Writing AI sidecars 42211502306, Deploy production 42212152030: success. `X-Oet-Release` carries this SHA; `/api/health`, `/health/ready`, `/health/live` 200 |
| Validator self-check on `28953de91` | **114 of 114 passed**. One contract hash `D3074ABBA3E3` and one rulebook version with one shared rule text across all 13 professions |
| Admin panel after the batch | "No letter needs a re-review." |
| Query: unreviewed letters still flagged `rv_unresolved` | 0 |
| Live reviews since the fix | 22 of 22 succeeded with no cut-off. 2 new candidate letters, both reviewed, none flagged |
| Migration | None |
| Not checked | Real learner result pages were not opened. Not tested - owner QA |

## Rollback

* Switch: Admin > Settings > All backend tunables > Writing > "Valid-wording guard (every profession)" off.
* Code: `gh workflow run production-deploy.yml -f sha=<previous-sha>`. No migration was added.
* A re-reviewed result: the previous grade and findings are in that letter's `writing.rereview.applied` audit row.
