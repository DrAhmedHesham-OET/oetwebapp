# Writing and Speaking Factory final acceptance audit: close-out (9 Dec 2026)

Source: the independent audit "Writing and Speaking Factory Final Acceptance Audit" (8 Dec 2026, verdict HOLD FINAL SIGN-OFF),
attached by the owner with "implement 100% --- leave nothing behind". Owner answers in popups and chat on 9 Dec 2026:
budget "Up to USD 6", Veterinary/Radiography packs "i am approving them --- ok", Pharmacy "Yes, correct both", human tests "you do it please".

Harness: `scripts/qa/aicc-acceptance-7dec.mjs`, workflow `aicc-acceptance-7dec` (manual dispatch only). Evidence is encrypted for the
dispatcher; logs carry ids, states, scores and costs only. Not tested in CI (no CI QA exists); results below come from production runs.

## Code changes

| Change | Where | Why |
| --- | --- | --- |
| Comma-splice detector stops at the first comma (thousands separators excepted) | `WritingRuleEngine.Rev8.cs` (`ResultsCommaSpliceRe`), self-check rows "Comma splice" | The Veterinary draft was blocked by a false positive: the span crossed ", and" and skipped its exclusion |
| Live-voice provider evidence | `LiveVoiceService.cs`, `LiveVoiceContracts.cs`, `hooks/useSpeakingRealtimeVoice.ts`, `lib/api/speaking-live-voice.ts` | The audit asked for provider proof: each session now stores the endpoint called (scheme, host and path, never a query), the voice the server asked for, and with the usage report the model, voice and event GPT-Live itself echoed, next to the requested model and the provider's billed seconds |
| Harness phases | `audit-inventory`, `fix-pharmacy`, `packs-release`, `radiography-grade`, `rereview-reconcile`, `repeatability` | Evidence for each audit row below |

## Results

Total paid spend: about USD 5.50 of the owner's USD 6 (Pharmacy reviews 3.17, Radiography grade 0.51, repeatability 1.82). No credit was bought.

| Audit row | Was | Now | Evidence (run ids, `aicc-acceptance-7dec`) |
| --- | --- | --- | --- |
| Veterinary full assessment | BLOCKED (`profession_pack_not_approved`) | **PASS**: packs routine referral, urgent referral, discharge, non-medical referral and other created and approved on the owner's chat approval (9 Dec 2026, "i am approving them --- ok", stored as each pack's approval evidence); four full assessments ran on rule pack `final-audit-v1.6-2026-12-09`, rulebook `2.7.0-final-audit` | 48366865374 (packs), 48375177017 (grades) |
| Radiography transfer | BLOCKED (`letter_type_pack_not_approved`) | **PASS**: own transfer pack approved; an invented transfer letter graded 480/500 (raw 38/38), second review by gpt-6.1-sol, USD 0.51 | 48366865374, 48374627009 |
| Veterinary draft in the Writing Factory | blocked by `results_comma_splice` | **PASS**: false positive fixed (the span stopped crossing ", and"); the same text saved as v2 `d391ee28...` is code-validated with 0 findings | 48377939040 |
| Pharmacy inhaler | FAIL (2 critical, 1 high, 3 medium, 1 low) | **PASS with 2 low findings**: v14 `d9274549...` (supplies counted since October, ibuprofen started 3 March and advised today to stop, personal best "at the pharmacy", patient-specific opening, paragraph by time). Ten drafts were needed: each 200-word trim surfaced a new wording point | review 48374141985 |
| Pharmacy ankle | FAIL (1 medium, 2 low) | **PASS, 0 findings**: v6 `cfba9c44...` (ibuprofen taken from 1 March until today, when he agreed to stop) | review 48370371647 |
| Coverage matrix | 54 packs, Veterinary none | 60 approved packs. Still BLOCKED: transfer for Dentistry, Pharmacy and Veterinary, and `referral_to_gp` for every profession (they need their own pack and the owner's approval) | 48366865374 |
| 38 re-reviewed letters | not joined | **PASS**: 34 applied, 4 kept existing, 0 refused, 0 without an outcome; every letter has a stored six-criterion array whose sum equals the recorded raw score (38/38); all frozen on rule pack `canonical-v1.0-2026-08-31`, model `claude-opus-5-5`, calibration `unreleased`. No stored grade was lowered: the two kept letters whose re-review scored lower kept their original result. No job queued, no grade changed | 48377347502 |
| Repeatability | not shown | The same letter graded twice: identical, 470/500 with the same six criteria. A version missing the 3 kg weight gain lost one Content mark in both runs (470 and 440; the 440 also lost one Conciseness mark). The grader treated the detail as relevant, so this is a consistency result, not proof of a harmless omission. Too few runs for tolerances: the blinded two-marker study stays with the owner | 48375177017 |
| Bulk review estimate | USD 0.40 estimate vs 1.20 actual | Estimates now come from the same factory: USD 0.55 estimated vs 0.58 / 0.28 / 0.25 to 0.31 actual for these reviews | review runs above |
| Bulk restart recovery | evidence asked after the fix | Not re-shown in this session (no review overlapped a deploy). The 8 Dec live bulk test is the only evidence (requeue on shutdown, resume with the reviewers that already answered) | `13-BULK-UPLOAD-E2E-2026-12-08.md` |
| Live-voice provider proof | NOT VERIFIED | Code shipped: every new session records the endpoint, requested model and voice, and the model, voice and event GPT-Live echoes, with the billed seconds. **Needs one real session** to produce the first record | commit 4e3b0f6f9 |
| Approval → learner, clean PDF, publication | **DONE for both Pharmacy letters (10 Dec 2026)** | Owner in chat: "approve both pharmacy letters", then "Yes, publish both". Clean Super Admin approval, no override (run 48466523954). Publish card steps (run 48516735694): learner tasks `19aa95ee-dca7-4898-aad9-271def6a0b6e` (inhaler, reader known_treating_doctor) and `ae488054-757e-4805-8737-f51a4d769c15` (ankle, reader new_doctor), function referral, website sign-off state independently_reviewed, staged, published, Model Answer candidate-visible. No owner sign-off was recorded. AT-W8 (staging marking) stays not built (D-02) | 48466523954, 48516735694 |


## What only the owner (or a person) can do

- **Nursing v4 short and long microphone tests (Speaking).** A person must speak; synthetic or text-to-speech audio is not human evidence and was not used.
- **Real pen handwriting.** A photo of a letter written by hand on paper, with its original case notes and task, run through Paper-Based Writing.
- ~~Approve and publish the two corrected Pharmacy letters~~: done 10 Dec 2026 on the owner's word (see the table). A learner-side look at the two new tasks stays owner QA.
- **Blinded two-marker comparison and the agreed tolerances** for repeatability.
- **Live voice rate**: the rate tunable is USD 0.12/min against OpenAI's published USD 0.05/min (owner decision 5 is still open).
