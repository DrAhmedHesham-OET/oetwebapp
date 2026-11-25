# Writing assessment: false-positive corrections (owner defect report 25 Nov 2026)

Source: `OET_Writing_Assessment_Grading_Fixes_25_Nov_2026.pdf` (rules WA-01..WA-04, regression matrix T01-T06, four developer actions).
Status: implemented in code; **not tested by automated QA** (the repo has none, `AGENTS.md` "NO AUTOMATED QA ANYWHERE"). The evidence the
brief asks for is produced by the on-demand admin Validator self-check on the deployed build (section 5) and by the owner's own paired runs
(section 7). This record says plainly what was done and what is still open.

## 1. What the reported card actually was

The owner's screenshot (Figure 1 of the PDF) shows one card, read from the PDF image:

| Field | Value |
| --- | --- |
| Label | Advisory, Genre & Style |
| Quote | "HBA1C at 10% ... LDLC at 3.7" (two stretches of the letter joined by an ellipsis) |
| Suggested fix | "an HbA1c of 10% and an LDL cholesterol level of 3.7" |
| Message | "The endocrinologist can understand these abbreviations. For conventional presentation, use 'HbA1c' and 'LDL cholesterol'." |

Findings from it (the card is an image, so only what it shows is claimed):

1. The card was already `Advisory` (stored severity `info`, zero score effect). The screenshot alone does not show a deduction, as the brief says.
2. It nevertheless presented a rewrite as a **Suggested fix**: it swapped the valid "at" for "of", dropped the conventional "LDL-C" for an expansion,
   and the message said the reader understands the abbreviations while still asking for the change. That is the false positive the owner saw.
3. The preposition complaint was **only in the Suggested fix**, not in the message, and the quote carried an **ellipsis**. The existing
   valid-wording guard could not have acted on it: it read only the message, and it required the whole quote to be one contiguous piece of the letter.

## 2. Root causes (code)

| # | Cause | Where |
| --- | --- | --- |
| C1 | The grader and the reviewer had no rule for at/of, HbA1c / LDL-C notation, family-history wording or "suggestive of / consistent with" introductions. | `WritingRev8HouseStyle.CandidateGradingRules` (firewall stopped at item 34) |
| C2 | The deterministic valid-wording backstop knew only person descriptors, ages and value+unit spacing. | `WritingValidWordingGuard` |
| C3 | The guard read the message only; a swap that exists only in the Suggested fix was invisible. | `WritingValidWordingGuard.Check` |
| C4 | The guard refused any quote that is not one contiguous piece of the letter, so every ellipsis-joined quote escaped it. | `WritingValidWordingGuard.Check` |
| C5 | The generated (Model Answer) HbA1c fix read "a HbA1c level at ...", wrong for the owner's wording. | `WritingRuleEngine.Rev8.cs` `DetectResultAtWording` |

Not reproduced: the actual submission, its task, case notes, rule-pack version and criterion scores were not available to this work (the brief says
the same). Whether any criterion score was lowered by such a card in production is therefore **not established**; section 6 says how to find out.

## 3. What changed

Rule ids (the brief's proposed ids, kept as the names of firewall items 35-38; the registry rows are in section 8):

| Rule | Candidate grading (grader and reviewer) | Deterministic backstop (guard kind) |
| --- | --- | --- |
| WA-01 at / of | Firewall item 35: both prepositions are valid before an investigation or vital-sign value; never ask for a universal swap; a changed value or unit is a real error | `clinical_value_wording` |
| WA-02 HbA1c, LDL-C, article | Item 36: "HbA1c at 10%", "an HbA1c level of 10%", "an HbA1c of 10%" all correct; HBA1C / LDLC accepted; expansion never forced on a clinician reader; notation is an advisory tip only | `clinical_value_wording` (with the notation tip as the Suggested fix) |
| WA-03 family history | Item 37: "in", "related to", "through" a clear relative; never automatically non-concise | `family_history_wording` |
| WA-04 introductions | Item 38: the four "symptoms / features suggestive of / consistent with" forms; keep the uncertainty; "consistent with" only where supported | `diagnostic_introduction` |

Per layer:

1. **Grader and reviewer prompts**: `WritingRev8HouseStyle.CandidateGradingRules` items 35-38 (the same text reaches the grader and the reviewer, both built by
   `AiGatewayService` guardrail 11); reviewer prompt `writing-review.v4` adds the same principle and passes the Suggested fix to its computed wording check.
2. **Guard** (`WritingValidWordingGuard`): four new decisions, all behind the existing admin switch `writing.valid_wording_guard_enabled`
   (no new knob: the hint text now lists the new coverage).
   - It reads the Suggested fix, so a swap that lives only there is recognised.
   - Ellipsis-joined quotes are accepted when **every** stretch is in the letter.
   - A demoted card becomes `info` (Advisory, zero score effect, never a Top Priority) with a neutral message; for a notation tip the Suggested fix is the
     candidate's **own** wording in conventional notation ("HbA1c at 10% ... LDL-C at 3.7"), never a unit that the quote lacks.
   - It acts only when the quote holds a recognised, valid construction and the message complains only about that construction. It never acts when the message names
     a different number or unit, a spelling, punctuation or other grammar fault, a source contradiction, an ambiguous or unclear wording, a lay or non-clinical reader,
     irrelevant information, or a certainty problem. An `of` frame needs a determiner and the noun phrase right before it; "remained of 140/90 mmHg" is never covered.
3. **Primary grade, reviewer reply, read time**: the same guard runs in all three places (`DemoteValidWording`, `WritingReviewApplier`, `WritingAssessmentV11ResultService`),
   so the Paper-Based and Computer-Based paths, every profession and every stored report get one answer. Paper-Based letters are graded on the verified transcript,
   so a transcription slip is never confused with the candidate's wording; nothing paper-specific was needed.
4. **Model Answer (generation only)**: rule 22a now states "HbA1c at 10%" or "an HbA1c level of 10%" and standard HbA1c / LDL-C notation; the validator's HbA1c fix reads
   "HbA1c at ...". A candidate is never held to it (the detector is Model Answer only).
5. **Versions** (so no earlier grade or review stage is reused): `WritingRev8HouseStyle.Version` = `owner-false-positive-wa-2026-11-25.1`; the candidate-grading
   reuse tag `CandidateGradingVersion` = `2026-11-25.1`; reviewer `writing-review.v4`. `WritingRuleEngine.ValidatorVersion` is deliberately **not** bumped (it keys every stored
   Model Answer; nothing that decides a Model Answer's validity changed). The rulebook pack version is bumped with the registry rows (section 8).
6. **Self-check**: section 5.

Separation of errors, optional coaching and accepted variants (developer action 2): an accepted variant is shown as Advisory with a neutral message that says no change is
needed; optional advice carries zero score effect on the criterion scores, the /500 estimate, the grade and the overall feedback (the reviewer may raise the criterion the
card had lowered, within its existing limits); no Model Answer phrase is matched anywhere.

## 4. Regression matrix (acceptance criteria) and where each is checked

All rows run in Admin > Writing hub > Validator self-check (group "Parity" and "Result wording"). They call no AI provider and write nothing.

| Brief | Row ids | What it proves |
| --- | --- | --- |
| T01 at vs of | `WA-T01a`-`WA-T01f` | investigation and vital-sign examples (at / of both ways, a swap that is only in the Suggested fix, a "grammatically incorrect preposition" claim) all come back as coaching |
| T02 HbA1c forms | `WA-T02a`-`WA-T02c` | no forced insertion or deletion of "level" or the article |
| T03 notation | `WA-T03a`-`WA-T03d` | the reported card becomes a notation tip that keeps "at"; HBA1C / LDLC / expansion requests are optional tips only (for a clinician recipient) |
| T04 family history | `WA-T04a`-`WA-T04c` | "in / related to / through her mother" never a conciseness finding |
| T05 introductions | `WA-T05a`-`WA-T05d` | the four introductions keep their uncertainty |
| T06 negative controls | `WA-T06a`-`WA-T06m` | changed value, changed unit, wrong relative, suspected-as-confirmed diagnosis, unclear abbreviation, ungrammatical frame, lay reader (said in the message, or a non-clinical recipient in the letter), ambiguous / irrelevant / unnecessary family history, a bundled second grammar claim, a capitalisation claim about something else: all keep their finding |
| Reviewer agrees with the grader | `<profession>: WA-T07` (13 rows) | the real reviewer applier turns the reported card into coaching, keeps the Suggested fix as the conventional-notation tip, raises Genre & Style when it is justified and keeps a changed-value finding |
| One contract for every profession | `<profession>: one candidate-grading contract (firewall 28-38 ...)` and the reviewer-contract row | the real grading prompt carries items 35-38 byte-identically for every profession and letter type |
| Generated wording | "Result wording" rows (4) | Model Answer HbA1c: "an HbA1c of 10%" and headless "HbA1c 10%" are held with the "HbA1c at ..." fix; "HbA1c at 10%" and "an HbA1c level of 10%" pass |

## 5. How to run the gate

Admin > Writing > Run self-check. Expect every row green. A red row names the case. These rows are the permanent regression set: add a row here before changing the guard.

## 6. Historical letters (developer action 3)

- The Re-review panel (Admin > Writing hub) lists letters whose **stored, score-bearing** grader findings the guard now recognises as accepted variants (it now also reads
  each stored Suggested fix). Nothing is recalculated automatically; a re-review is an admin click that runs the reviewer on the stored first-stage grade, spends no credit and
  never lowers a score unless the admin setting allows it.
- This release changes **no** stored mark. Stored cards are repaired at read time (the same guard), so existing result pages show the neutral message immediately.
- Number of affected letters and any mark change: **not measured here** (no production query was run for this work). Read it from the Re-review panel after the deploy.

## 7. Still open (owner or later work)

1. Live paired grading runs on both assessment modes and all professions (before / after screenshots, criterion scores): manual owner QA. The guard and the prompt cannot prove what a
   model will score, only that an accepted variant is never shown as an error and a negative control is still caught.
2. A lay or non-clinical reader: the deterministic guard keeps the whole finding when the message says the reader may not know the abbreviation, or when the letter's recipient
   block (the text before "Dear") names a non-clinician (school, employer, manager, council, human services ...). Any other recipient is treated as a clinician, for whom HbA1c and
   LDL-C are established abbreviations (the brief's T03 case is an endocrinologist). The task text itself is not passed to the guard; the grader prompt keeps the clarity judgement
   for an unclear abbreviation or a lay reader.
3. If a candidate letter really does write a changed value, a wrong relative or a suspected diagnosis as confirmed, the finding is kept at the grader's severity.

## 8. Canonical registry rows (added 26 Nov 2026, on the owner's instruction)

The brief proposed mapping WA-01..WA-04 into the canonical rule registry; the owner asked for it after the first release. Done:

- `docs/canonical-rules/OET_AI_Rules_Master.jsonl`: four rows appended (`WA-01` "Investigation and vital-sign grammar, no rigid preposition", `WA-02` "Results grammar", `WA-03` "Conciseness & Clarity",
  `WA-04` "Modality and certainty"), all `Owner Override`, `DR_HESHAM_DIRECT`, explicit `major`, `applies_to: "all"`, in existing sections (no section added). Registry release
  `v1.5-wa-false-positive`, 2587 lines, SHA-256 `cfe6b8bb...c797b`. A read-only check of every existing Medicine row found nothing that conflicts (OA2-08, OA3-04, OA-13, DH-W-046,
  OWN-W-035 and G-W-060 are consistent with WA-01..WA-04).
- `scripts/rulebooks/build-canonical-writing-rulebooks.mjs`: `REGISTRY_SHA256` pin, `isGlobalOwnerRule` (matches `WA-nn`), version `2.6.0-wa-false-positive`, `publishedAt` 2026-11-25, `authoritySource`, "350 profession-neutral rules".
- All 13 `rulebooks/writing/<profession>/rulebook.v1.json` (six registry-built, six shared-core, Modified Allied Health by hand after `OA6-02`): the four rows, the new version, `publishedAt`
  and `authoritySource`. Counts: Medicine 355, Nursing 362, Dentistry 362, Pharmacy 365, Physiotherapy 365, Radiography 362, Veterinary 351, Optometry / Occupational Therapy /
  Speech Pathology / Podiatry 358, Dietetics 359, Modified Allied Health 430.
- `WritingGradingParityCheck.SharedRuleLine` now includes `WA`, so the self-check's "same shared rule text word for word" row also proves the four rows are identical in all 13 packs.

How it was applied: generator runs stay off the workstation (AGENTS.md compute rule), so the builder was **not run**. The four rule objects were written by hand in the exact shape the builder emits and
spliced into the twelve generated files. A read-only comparison of every file against the registry mapping and the previous commit confirmed: the four objects equal the registry mapping, every other rule and
every other key equals the previous commit, and the file bytes equal `JSON.stringify(book, null, 2) + "\n"`. Not run: the builder's own `--check`; run it wherever compute is allowed.

Effect and risk: the grounded grading and reviewer prompts now list WA-01..WA-04 (severity `major`) beside the firewall items, so an applied-rule count rises by four in every profession and the rulebook version in
AI usage records and reuse keys changes. A stored Model Answer is not affected (its visibility depends on the validator version, which is unchanged). `WritingAssessmentPackVersions` is a release-governance table and is
not tied to the rulebook file content, so no migration was needed. Not changed: the seeded platform documentation text (`Doc09SourceOfTruth`), which still quotes the Revision 8 counts as a historical statement.
