# Writing & Speaking Factory - Final fixes implementation record (5 Dec 2026)

Source: owner handover "Writing & Speaking Factory - Final fixes and acceptance criteria", Revision 2, 5 Dec 2026.
This file is the engineering record of what was changed. The owner-facing report is the PDF
`docs/reports/2026-12-05-writing-speaking-final/Writing-Speaking-Factory-Final-Implementation-Acceptance-Report.pdf`
with its CSV annex in the same folder. Nothing here is accepted until the owner approves the exact release.

Status words follow the brief: PASS / FAIL / BLOCKED / NOT RUN / N/A. A code change without an executed test is NOT RUN.

## Changed for this handover (engineering side)

### W-01 Separate generation modes
- New job kind `writing_case_notes` (Case Notes Only) with steps skeleton, case notes, relevance, validation: no `wr.model_answer` step, so no paid model-answer call (`AiccWrConstants.CaseNotesOnlySteps`, `JobKindOf`, `StepsOf`).
- Generate panel: one radio group with three modes (Case notes only / Case notes + model answer / Import existing case notes); Import opens the import section.
- Estimate: per-mode call count (`CallsOf`), measured average restricted to jobs of the same kind; the estimate now returns the resolved profession, letter type and the reasons (`Resolved`), shown before any paid work with "Put these in the form so I can change them".
- Auto profession with no signal in the idea now refuses with `aicc_profession_unclear` and asks the owner to name the writer, instead of a silent default.
- Model answer from a saved case: the blind relevance step reuses the saved relevance report of the source version instead of paying again.
- Unchanged and kept: idempotency key per batch item (repeated clicks create no second job), completed steps preserved, failed steps resumed only.

### W-02 Clinical integrity (Pellow regression)
- New pure check `AiccWrClinicalTimeline.Find`: an urgent problem term in the case notes (admin list, default: foot ulcer, foot ulceration, gangrene, critical limb ischaemia, spreading foot infection) dated more than N working days (default 1) before the letter date raises a HIGH finding `clinical_safety`. Dates of birth, healed/historical problems and problems more than a year old are ignored; wording that frames the delay as a lapse is reported as framed (still needs a clinician).
- The finding text quotes the admin-configured reference (default NICE NG19 1.4.1-1.4.2 text) and never adds guideline detail. A HIGH finding blocks approval; it is set aside only by a Super Admin with a recorded reason of at least 20 characters (the clinician's decision and reference), kept as an adjudication record. `clinical_safety` is not in the never-overridable list, so a clinician-confirmed lapse can still be approved.
- Tunables: `aicc.wr.urgent_problem_terms`, `aicc.wr.urgent_referral_max_working_days`, `aicc.wr.urgent_referral_reference`.
- Fixed after the evidence run of 5 Dec 2026: the stored Pellow draft says "superficial ulcer over R 1st metatarsal head" under 26/02/26 and only says "foot ulcer" in the 12/03 plan, so the live analysis raised nothing. A term may now be words joined by `+` that must all start a word on the same line (`ulcer+metatarsal`; "sole" does not match "isolated"), the default list adds foot-location pairs (ulcer+foot, toe, heel, metatarsal, plantar, sole), and one dated entry gives at most one finding. Self-check rows use the stored Pellow wording with the configured list, plus a mouth-ulcer negative.
- Fixed after the final evidence pass of 5 Dec 2026: the finding quoted the search rule ("records 'ulcer+metatarsal'"); it now quotes the case-note line's own words (up to 110 characters). Self-check row: "The finding quotes the case-note words, not the configured term".

### W-03 / W-08 Model answer fidelity, one word counter
- One canonical counter everywhere: the Model Answer publish gate's counter (`WritingModelAnswerWordCounter.CountWords`) is now used by the factory validator, the screen and the PDF. The earlier factory counter split on spaces only, so "37.8" or "mg/dL" counted as one word in one place and two in another: the source of the 200 vs 201 disagreement.
- The PDF prints the count with its definition ("body only: the address, date, salutation, Re: line, closing and signature are not counted").
- Layout check: a missing recipient block, date, salutation, Re: line, closing or sign-off is now HIGH (blocks approval); a Re: line without the DOB the notes record is MEDIUM.
- Revalidation report relabelled: "Canonical count" and "Whitespace count".
- Fixed after the evidence run of 5 Dec 2026: the case-notes PDF printed the recipient's name and role and then the stored address that already starts with them ("Write to" block twice). An address that holds the recipient's name is now printed as the whole block.
- Already present and kept: draft watermark "DRAFT - NOT APPROVED" on review copies, clean files only for an approved version, Case Notes / Model Answer / internal pack downloads, edit with previewed scope, revalidate.

### W-04 Profession and letter-type detection (Assess a candidate letter)
- Text check fixes: an unsigned letter's last short lines are read as the sign-off; "pharm..." counts as a pharmacy role; a specific role wins over a generic Medicine match; a placeholder letter-type guess is recognised as low confidence.
- When Auto is on and the profession or letter type is low/none confidence, one low-cost model check (operation `detect_context`, through the Command Centre caller: spend guard, allowed providers, funding gate, ledger) confirms it after the cost question. An agreeing answer with evidence is used and marked "confirmed by a model check"; anything else refuses the assessment and asks the admin to choose. Nothing defaults to Medicine.
- The reports and screen show the detected profession and letter type, confidence and how each was found.
- Tunables: `aicc.wr.assess_professions` (all 13 rulebook professions), `aicc.wr.detect_model_fallback`, `aicc.wr.detect_model_body_chars`, `aicc.wr.detect_signoff_max_words`.
- Fixed after the final evidence pass of 5 Dec 2026 (fixture DET-17): an unsigned dietetics letter without a task ("food diary", "carbohydrate intake", "meal plan"; last sentence names the GP) was read as Medicine (low). The dietetics signal now includes what a dietitian's letter is about, as a weaker signal than a title, so a signed doctor's letter about a meal plan stays Medicine. Self-check rows in "Letter detection".
- Known limit: in a full assessment the paid model check runs before the rule-pack readiness check (the rule pack needs the profession), so a test may pay a few cents for detection and then be refused for an unreleased rule pack.

### W-05 Transcript completeness
- Free page checks on each handwritten letter page: possible skipped lines (line gap more than N times the usual spacing) and possible truncated lines (a wide line read as one or two words); the printed page number is reported.
- In the browser across pages: a page that ends mid-sentence, a last page with no closing, printed pages out of order.
- The report shows "OCR words -> confirmed N (+/-)" beside the original reading, so original OCR and confirmed text stay distinguishable.
- Both page readers (vision and Mistral OCR) now pass the A-01 funding gate; the second reader still runs only on the admin's click.
- Not built: an optional paid transcript photo check.
- Tunables: `aicc.wr.completeness_gap_multiple`, `aicc.wr.completeness_wide_line_share`, `aicc.wr.completeness_wide_line_min_words`.

### W-06 Coverage reconciliation
- `WritingFactMapService.Reconcile` (admin path only; candidate grading never calls it): a case-note line marked "included accurately" whose sentence carries a Content, Purpose or Conciseness error becomes "Included, but altered" and the finding is linked to the line (`SourceReference`); a compound line only partly covered becomes "Partly included" naming the missing part; a figure in the notes that the letter lacks makes the line "Included, but altered". Scores, grades and finding text are unchanged.

### W-07 Rule IDs per run
- The full result stores the rule ids the grading prompt carried (`RuleIds`); the report prints them and "WA-05..WA-13 present: yes / missing X".

### S-01 Three outputs aligned
- A persona that is the patient must have the candidate card's patient name and age: a difference is a HIGH `inconsistency` finding.
- Candidate and role-player cards are scaled to fit one A4 page; boxes keep their heading with the body (`EnsureSpace`); the persona prints name and age; the reviewer section is a separate "REVIEW ONLY - clinical reviewer" box at the end.
- All three Speaking PDFs print the same short "Version ID" on every page.
- The Tutor Book prints the candidate and role-player cards only, never the persona, hidden facts or review notes.

### S-02 Clinical and conversation integrity
- A safety topic (admin list `aicc.speaking.safety_topics`: insulin, hypoglycaemia, driving, DVLA, warfarin and others) or a stated dose/result (10 units, 5 mg, 4.2 mmol/L, 8%) that the scenario's clinical review notes do not list is a HIGH finding. The platform card cannot be prepared until a clinical reviewer confirms it and lists it in the notes of a new version. No guideline content is supplied by the platform.
- Live patient prompt: a disclosure rule names a topic, so any equivalent wording or natural follow-up unlocks the fact; a jargon line asks what an unknown medical word means.
- Not built: a recorded clinical sign-off role/record for Speaking (needs a new record, endpoint and admin screen).

### S-03 Real-audio acceptance
- Once the platform card has been prepared from the exact version, the real-audio test uses the learner runtime's own patient instructions (`LiveVoiceService.BuildInstructions`); the audit records which prompt was used.
- Finish and Abandon also hang up the provider call on the server (best effort, status logged), so a session left open by the browser stops.
- Publishing needs a passing candidate exposure check (`aicc.speaking.exposure_check_required`, default on) and, by default now, a passing real-audio test (`aicc.speaking.live_test_required` changed to on; an admin value already saved is kept).
- The learner role-play timer warning moves from 30 to 60 seconds.
- The real-audio test itself must be run by a person with a microphone; it cannot be run by the engineer.

### A-01 Funding mechanisms
- Funding gate on every Command Centre provider path (generation, review, playground rating): before a call, the provider's funding is read from the recorded API credit grants. Unverified, spent (cash) or subscription funding pauses the call with `aicc_funding_unverified` unless the owner lists the provider in `aicc.billing.authorised_providers`. Default ON (`aicc.billing.require_verified_funding`). Nothing is sent and nothing is charged when it pauses.
- Full assessment (with case notes), added after the evidence run of 5 Dec 2026: it runs on the live grading order (paid API, the Claude Max pool, Gemini; the credit guard was in `demoted` mode, so Claude Max served first), which the platform cannot verify as API credit. It paused with `aicc_funding_unverified` before a job existed. **Corrected 6 Dec 2026 (see `11-WRITING-SPEAKING-QA-FIXES-2026-12-06.md`):** that first gate checked the label `writing-grading-order`, which is not a provider, so the owner could never clear it by listing it. The gate now reads the real hops, checks each hop's funding by its own provider code and refuses only when none passes. Gemini and Mistral page reads pause the same way while no credit grant is recorded for them.
- No silent provider fallback: Speaking generation, Speaking simulation and Foundations reviewers try only the configured provider unless `aicc.routing.allow_provider_fallback` is turned on (default OFF). When it is on, every fallback call records the requested provider and the reason.
- Ledger CSV adds `requested_provider`, `credential_type` (platform_api_key / subscription_account / no_key_found) and `fallback_reason` beside the existing provider, model, billing account, funding source, estimated cost and actual charge.

### A-02 Cost benchmark with an approved cap
- New tunable `aicc.bench.max_total_usd` (default $5): a benchmark whose estimate is above it is refused before it starts; a running one stops before the run that would pass it.

## Owner-facing behaviour changes to know before testing
1. Factories now pause on any provider without a recorded, unexpired API credit grant until a grant is recorded or the provider is authorised on the Tunables page.
2. Provider fallback is off by default.
3. Auto profession refuses an idea that does not say who writes the letter.
4. The factory word count is now the publish gate's count; a few existing answers can move by a word or two.
5. Missing date or sign-off now blocks approval of a generated model answer.
6. Dentistry is in the default profession list of the factory.
7. Speaking publishing now needs a passing real-audio test and a passing exposure check by default.
8. Speaking scenarios that mention insulin, driving, doses and similar now need those listed in the clinical review notes before the platform card can be prepared.
9. Letter assessment page reads pause on an unfunded reader provider in the same way as generation.

## Self-check rows added (Admin > AI Command Centre > Self-check)
Groups "Final fixes W-01", "Final fixes W-02", "Final fixes W-03", "Final fixes W-08", "Final fixes A-01" (funding gate and no silent fallback), "Final fixes A-02" (approved benchmark budget), "Speaking final fixes (5 Dec 2026)" and the Writing assessment groups (letter detection, transcript completeness, coverage reconciliation, rule ids). They run the real pure functions on invented fixtures, write nothing and call no provider.
