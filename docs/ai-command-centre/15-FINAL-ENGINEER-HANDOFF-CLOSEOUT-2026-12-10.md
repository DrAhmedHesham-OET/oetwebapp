# Writing and Speaking Factories: final engineer handoff, close-out (10 Dec 2026)

Source: `Writing_and_Speaking_Final_Engineer_Handoff.pdf` (owner, 10 Dec 2026). Code commit: `d316fa1f9`.
Rule used for every row: **PASS** = proven on production by a recorded run; **BUILT** = code shipped, proof run still to be dispatched; **BLOCKED** = needs something only the owner can supply; **NOT VERIFIED** = nothing can be claimed yet.
Nothing was compiled or tested locally (project rule). Compilation is the `Build images` job; behaviour is the owner's QA ("not tested - owner QA").

Hard limits kept: no credits bought, no top-up enabled, no live provider routing changed, no historical grade changed or re-marked, no test content published. Incremental spend by this change: **USD 0.00** (the new endpoints and phases make no model call). The $17.7715 in W3 was spent by the earlier coverage run 48596899431, not by this change.

## 01 Writing Factory

| ID | Status | Evidence / what is left |
|---|---|---|
| W1 Paper-route handwriting | **PARTIAL** (QA account done 11 Dec 2026, run 48740565313: Medicine learner, Paper format, device exemption on this account only, 4 Writing credits = 2 letters, Paper availability enabled; secrets `PAPER_QA_LEARNER_*`; pen samples still owed) | Admin PASS already exists (1-page pen letter, Gemini read 292 words, 350/500 B, six criteria, secondary review, $0.9736 + $0.0100). The learner Paper route needs (a) a Paper-enabled QA account, and (b) anonymised GENUINE 1- and 2-page pen samples with their exact notes and tasks. Neither can be made by the engineer (the samples would be fabricated). Nothing was changed on real subscriptions. |
| W2 Pharmacy Stimulus PDFs | **BUILT** | Root cause: `AiccWrPublishService.PrepareTaskAsync` created the learner task with structured notes only and never set `StimulusPdfMediaAssetId`. New `AiccWrStimulusPdfService` renders the candidate sheet from the task's own approved version (clean file, same layout gate as publishing, 1-2 A4 pages), stores it once by content hash and attaches it. New factory tasks get it at creation. For the two live tasks (inhaler 19aa95ee, ankle-swelling ae488054): harness phase `pharmacy-stimulus` (read only by default; attach only with `confirm_vet_approve=yes`, the same Super Admin approval used for the Pharmacy publish steps). It also checks the learner preview/download on a disposable Pharmacy learner, the Model Answer visibility and the case-note answer guard. Product access is not touched. The editorial sign-off is bound to the PDF hash: an independently reviewed sign-off is carried to the new source as a new row; an owner-signed answer stops the attach (owner decision needed in that case). |
| W3 Coverage check | **PASS (22/22)** | Run 48596899431, phase `coverage-sweep`, finished success. 22 of 22 pairs graded, app-recorded spend **$17.7715** (estimate $11.2618, ceiling $20, no duplicate run). Grader `anthropic claude-opus-5-5` (api_credit; Max hops kept out), second review `writing-codex-sub-3 gpt-6.1-sol`. Table below. Per-pair cost is approximate: three assessments ran at once, so provider rows are attributed by time window. Generation coverage is separate (packs-release run 48592661113: 75 approved packs; own pack for every pair except the fallbacks listed below). Veterinary Routine Referral and Radiography Transfer were reused from earlier passes, not re-run. |

W3 results (pair, /500, grade, rule pack, app cost):

| Letter type | Profession | /500 | Grade | Pack | Cost |
|---|---|---|---|---|---|
| Urgent | Medicine | 390 | B | canonical-v1.0 | $0.4611 |
| Urgent | Nursing | 400 | B | canonical-v1.0 | $0.6214 |
| Urgent | Dietetics | 390 | B | case-notes-5-professions-v1 | $0.7218 |
| Urgent | Radiography | 450 | A | canonical-v1.0 | $0.5794 |
| Urgent | Physiotherapy | 420 | B | canonical-v1.0 | $0.7883 |
| Urgent | Optometry | 440 | B | case-notes-5-professions-v1 | $0.5794 |
| Discharge | Medicine | 440 | B | canonical-v1.0 | $0.9029 |
| Discharge | Dietetics | 430 | B | case-notes-5-professions-v1 | $0.8389 |
| Discharge | Nursing | 460 | A | canonical-v1.0 | $0.9064 |
| Discharge | Physiotherapy | 430 | B | canonical-v1.0 | $0.7337 |
| Discharge | Optometry | 440 | B | case-notes-5-professions-v1 | $0.7718 |
| Discharge | Pharmacy | 430 | B | canonical-v1.0 | $1.2278 |
| Discharge | Podiatry | 430 | B | case-notes-5-professions-v1 | $1.0840 |
| Transfer | Dietetics | 420 | B | case-notes-5-professions-v1 | $0.5991 |
| Transfer | Dentistry | 410 | B | final-audit-v1.6 | $1.0725 |
| Transfer | Optometry | 430 | B | case-notes-5-professions-v1 | $0.6941 |
| Transfer | Nursing | 450 | A | canonical-v1.0 | $0.9459 |
| Transfer | Medicine | 460 | A | canonical-v1.0 | $0.8420 |
| Transfer | Pharmacy | 420 | B | final-audit-v1.6 | $0.8767 |
| Transfer | Physiotherapy | 440 | B | canonical-v1.0 | $0.6233 |
| Transfer | Podiatry | 450 | A | case-notes-5-professions-v1 | $0.8320 |
| Transfer | Veterinary | 420 | B | final-audit-v1.6 | $1.0689 |

Every row ran the six criteria and the secondary review; the second review changed the score on 17 of the 22 (the other 5 kept their score, raw marks moved on some). One second-review row is recorded "Cancelled" at $0.
Generation fallbacks (no own approved pack, the profession's other pack was used): Dentistry urgent and discharge; Dietetics, Occupational Therapy, Optometry, Podiatry, Radiography, Speech Pathology non-medical referral; Radiography discharge.

## 02 Speaking Factory: microphone policy

| ID | Status | Evidence / what is left |
|---|---|---|
| S1 Two cards per profession | **BUILT** | Real-audio evidence is per profession, not per card: `aicc.speaking.live_cards_per_profession` (default 2, range 1-10) different cards, each with a saved PASS on the **current** live route (`AiccSpLive.RouteSignature`). The per-card and per-profession long-check publish requirements are retired; manual test control stays. A route change makes older passes count as "earlier route" (kept, not counted, never deleted). Read-only `GET /v1/admin/ai-command-centre/speaking/live-coverage` and a coverage panel on Test this card list each profession's samples (card, exact version id and hash, route, voice, finish time, length, exchanges; no transcript). The existing Nursing v4 PASS counts as one Nursing card only when its saved route equals the current route. Harness phase `mic-evidence` prints the matrix. The second distinct card per profession still has to be spoken by a person: **NOT VERIFIED** until then. |
| S2 Gate rules | **BUILT, self-check rows** | Exact-version validation, Candidate/Role-player alignment, persona, hidden-information protection, independent and text review, owner approval are unchanged (the publish gate still runs them). The Command Centre self-check now has the group "Speaking two-card audio rule (10 Dec 2026)": one pass, the same card twice and a different-route pass do NOT satisfy the gate; two valid passes do, without an individual audio result for a third card. No staging exists, so these are pure-function checks on the server (admin click), not a staging run. |
| S3 Learner audio and scoring | **BUILT, run pending** | Gap found: the server already stores provider, model, endpoint host and requested voice at mint, and the provider's own echo of model/voice, billed seconds and tokens at usage report, but there was no admin read path. New read-only `GET .../speaking/live-voice-sessions` and harness phase `live-voice-telemetry` (`QA_VERSION_ID` = one session id). Sessions recorded before the 7-8 Dec telemetry fixes will show explicit "not recorded" gaps. For the 7 Dec matched session: **NOT VERIFIED** until the phase is run and shows the fields; if gaps remain, a fresh check through the real learner flow is needed. Provider-billed USD stays on the Cost breakdown page (provider-billed seconds are shown next to the app's connected time; nothing is inferred from configuration). |

## 03 Close-out

| Item | Status | Evidence / what is left |
|---|---|---|
| Bulk Upload and Batch Review, restart behaviour | **BUILT** (no staging) | Single-item compatibility, valid/invalid input, error isolation, retries and persistent status already ran end to end on 8 Dec (`13-BULK-UPLOAD-E2E-2026-12-08.md`). New for the interrupted-call defect (BULK TEST 643969): `AiccReviewRecovery` + `AiccReviewService`. (a) A provider answer already saved on the call's snapshot is reused when the same run repeats the same call (same role, provider, model, exact input hash): settled once, no second charge, no duplicate result. (b) A call that was `running` with no ledger row after a hard stop is marked `interrupted`, given one ledger row at no cost and one audit event, and is **not** repeated automatically; the role fails with a stated reason and a person retries after reconciling the cost. (c) A call whose Anthropic batch is still waiting is excluded and polled again. Graceful shutdown already re-queued the run and kept answered reviewers. Self-check rows "Review recovery" prove the decisions. A hard restart of production was **not** performed (forbidden, no staging). |
| Historical reassessments | **Untouched** | Reconciled 38/38 (34 updated, 4 retained, none lowered). No re-mark, no grade change. A consistency decision needs a frozen sanitised fixture and stage-by-stage differences first. |
| Concurrent QA identity | **Not used** | The new phases are read only (or approval-gated) and run alone in the shared `writing-qa-admin-singleton` group. |

## Decisions that belong to Dr Ahmed (not made by the engineer)

1. **QA access:** a dedicated Paper-enabled QA account plus anonymised genuine 1- and 2-page pen samples with notes and tasks (W1).
2. **Secondary review route:** the second review runs on `writing-codex-sub-3` (`gpt-6.1-sol`, subscription). Confirm the subscription route, or ask for an approved API alternative with a cost comparison. Nothing was changed.
3. **Academic tolerance and release:** the 22 pair scores above are evidence for the tolerance decision; no grade was altered and nothing was released.
4. **Owner-signed Pharmacy answers:** if either Pharmacy task's Model Answer carries an owner signature, the Stimulus PDF attach refuses and his decision is needed.

## What to run after the deploy (all manual dispatch of `aicc-acceptance-7dec`, no model call)

1. `mic-evidence` (per-profession matrix).
2. `live-voice-telemetry` (7 Dec matched session id in `version_id`).
3. `pharmacy-stimulus` read only; with `confirm_vet_approve=yes` to attach the two PDFs once he agrees.

## Proof runs (production, manual dispatch of `aicc-acceptance-7dec`, read only, no model call, no spend)

The runs finished their phases; each run is marked failed only because GitHub's artifact storage quota was full, so the encrypted evidence file was not stored. The log carries the results.

| Run | Phase | Result |
|---|---|---|
| 48662110554 | `mic-evidence` | Current live route `openai:gpt-live-1.1>gemini:models/gemini-4-live`; rule on, 2 cards per profession. **Nursing 1/2** (Discharge Home with a Lower-Leg Dressing v4, long check, vesper, 122 s, 7 exchanges, ended by tester, counts on the current route). **Every other profession 0/2** (Dentistry, Dietetics, Medicine, Occupational Therapy, Optometry, Pharmacy, Physiotherapy, Podiatry, Radiography, Speech Pathology, Veterinary). So S1 is **NOT MET** for any profession yet: a person still has to speak two different cards per profession (one more for Nursing). |
| 48666731619 | `live-voice-telemetry` | 40 learner sessions in the last 30 days, 8 on GPT Live 1.1 (the rest `gpt-live-1`, before the model change). **Gap, not closed:** in none of the 40 did the provider echo its own model or voice name (`provider model not echoed`, `provider voice not echoed`), so the served model is proven only by the requested route, not by the provider. Billed seconds are recorded for most (about 260-299 s per session); sessions before the 8 Dec 2026 evidence fields show no endpoint host; two sessions fell back OpenAI to Gemini (`gemini-4-live`, `gemini-3.8-live`) and some have no usage report because the page closed first. S3 stays **NOT VERIFIED** for provider-reported model/voice. Next step for the engineer: find why the usage report does not carry the provider's model/voice echo (likely the event the browser reads), then re-run on a fresh session. |
| 48666914404 | `pharmacy-stimulus` (read only) | Inhaler 19aa95ee and ankle-swelling ae488054: both published, both practice, **no Stimulus PDF** (confirmed), sign-off `independently_reviewed`, Model Answer candidate-visible true. Nothing attached. The attach is a state change and waits for the owner's go (`confirm_vet_approve=yes`). |

### W2 attach (owner: "Yes, attach both", 11 Dec 2026)

Run 48707840770, `pharmacy-stimulus` with `confirm_vet_approve=yes`. **PASS, attached:**

- Inhaler 19aa95ee: Stimulus PDF `med_61e2...`, 2 A4 pages, 101,112 bytes, sha256 1358e3264182. Admin download HTTP 200, starts `%PDF-`, 2 pages.
- Ankle-swelling ae488054: Stimulus PDF `med_16b8...`, 2 A4 pages, 96,686 bytes, sha256 382185512eb3. Admin download HTTP 200, `%PDF-`, 2 pages.
- Both tasks still published (practice), sign-off `independently_reviewed` before and after (carried to the new source hash, no text changed, an independent sign-off, not an owner signature), Model Answer visibility unchanged.
- Answer-exposure scan after the attach: both tasks clean.
- No duplicate PDF, no product access change, no spend.

**BLOCKED (not verified):** the learner-side preview and download check on a disposable Pharmacy learner did not run. Inhaler: learner sign-in refused `403 device_verification_required` (since the 10 Dec Free Trial launch the GitHub runner network is flagged, so a fresh disposable account is asked for an e-mail device code). Ankle: the disposable account name collided (`email_already_exists`, 409) because the first account was still being cleaned up. The only way past the first block is the device-verification exemption for the run's own throwaway addresses, which is a security setting and is the owner's decision (the same switch the Mock Exam run needs, `exempt_disposable_accounts=yes`). Nothing was changed to get around it. The learner view of both PDFs therefore stays for the owner's QA (open each task as a Pharmacy learner and download the PDF).
