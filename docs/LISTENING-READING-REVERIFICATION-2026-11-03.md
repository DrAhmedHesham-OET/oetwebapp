# Listening and Reading: re-verification of the 22 Oct 2026 brief (3 Nov 2026)

Brief re-sent by the owner on 3 Nov 2026: "FINAL LISTENING SCRIPT RECOVERY + LISTENING & READING OUTSTANDING FIXES" (first sent 22 Oct 2026).
Owner's choices for this round: re-verify against production and report; fix only what is genuinely broken; **no device testing (not done: owner chose to skip)**; **no re-transcription** (nothing was sent to Gemini or Whisper today).

How this was checked: read-only SQL on the production database (`SET SESSION CHARACTERISTICS AS TRANSACTION READ ONLY`), read-only file hashes and text extraction of the stored script PDFs, the deployed code at `origin/main`, and the audit records the workers wrote. No account was signed in to, no password was entered and no production data was changed by hand.
Release live when the check started (3 Nov 2026, 00:13 UTC): `f07994141` (API and web, blue slot), web `/api/health`, API `/health/ready` (database, migrations, stuck jobs, storage all ok).
**Nothing here was tested by automation** (owner directive 2026-10-06); a green deploy proves only that the code runs.

## Summary

| # | Brief point | Status |
|---|---|---|
| 1 | Atlas 10-15 transcripts from their audio | **Verified** (two owner decisions open: uncertain-word marks, Atlas 10 legacy text) |
| 2 | Per-part script PDFs, structured text, Show Script scope, one player | **Verified** in data and code; not seen on a device (owner chose to skip) |
| 3 | Atlas 8 clean, Atlas 9 Part C2 unavailable | **Verified** |
| 4 | Honest 37/37 Listening library audit | **Fixed today** (the audit falsely showed 2 papers blocked) and verified |
| 5 | Approved alternatives credited; historical re-mark | **Verified** (176 / 394 / 13 confirmed; 3 more answers on 22 Oct) |
| 6 | Reading fixes | **Verified** in data and code; mobile not seen on a device (owner chose to skip) |
| 7 | Cost, failed jobs, deployed vs remaining | Reported below |

## 1. Atlas 10-15 transcripts

**Status: Verified.**

- All six papers (Atlas Sample Tests 10 to 15; Atlas 10 = Jahshan Practice Test 5, Atlas 11-15 = E2 Listening Tests I-V) carry a stored transcript with the header `source=audio-transcript engine=gemini model=gemini-3.8-flash revision=4 verification=5 generated=2026-10-22` and the five sections A1, A2, B, C1, C2. **All 30 sections were written by `gemini-3.8-flash`.**
- Each stored text is exactly the length the final stored run wrote (22 Oct 22:08-22:12 UTC). The only change since is the audited Atlas 15 name correction of 23 Oct 13:44 UTC ("Sarah Gleason" to "Sarah Gleeson", 2 places, event `listening.script.corrected`). No transcription call has been made since 22 Oct 22:12 UTC.
- Check against an independent second reading of the same audio (Whisper), from the stored run records: agreement 0.93 to 0.99 per section, mean 0.97, 25,262 words; Part A answers heard in the transcript 133 of 144 (92%; the supplied official scripts score 94.6%).
- **Speakers identified:** every turn is labelled (`Narrator`, `Doctor`, `Patient`, `Nurse`, named speakers such as `Dr Dean`, `Mr Berry`). 53 continuation paragraphs (in 6 of the 30 sections) carry no repeated label; the parser gives them the previous speaker, so the review and the PDFs show the label.
- **No invented announcements:** Part B "Now look at question NN" / "Question NN" lines are present only where the audio has them: Atlas 10 all six (Q25-30), Atlas 11 five (Q25-28, Q30), Atlas 12 and 13 none, Atlas 14 and 15 only Q25. This matches what the second reader heard (22 Oct record) and the fix of release `15e9c320b`.
- **Uncertain words:** the writing model marked **none** of its own doubts: `[?]` appears 0 times in the six scripts and every section's run record says `UncertainMarks: 0`. The doubts are therefore flagged outside the script, as places where the two independent readings disagree. The 22 Oct list (75 places) was delivered to the Desktop folder "Atlas 10-15 - Listening Script Recovery (21 Oct 2026)", which is no longer at that path on this workstation. It was regenerated today from the stored readings (no audio sent anywhere): **119 places** (7 numbers, 23 names, 89 other words), file `atlas-10-15-places-to-check-by-ear-2026-11-03.csv` (kept off the repository because it quotes exam text; ask for a copy). The ones that matter clinically and are worth a listen first: Atlas 11 A2 "prednisolone" (second reader: prednisone), Atlas 11 C1 "hypoglycaemia" (second reader: hyperglycaemia), Atlas 14 C1 "macular degeneration", Atlas 13 A1 "Braunstein" / "Amoxil" / "nitrofurantoin", Atlas 12 A1 "Berry" (Barry), Atlas 12 A2 "Colofac", Atlas 10 B "Tazocin" / "Omnipaque", Atlas 15 A1 "Monofeme".
- **Atlas 10 and the recovered legacy 13-page script:** the script shown for Atlas 10 is the transcript of its own audio, not the legacy text. The legacy "Practice Test 5 - Full Audio Script" was used as the independent cross-check on 22 Oct (78 to 93% of each section's words appear in it in order; it omits the announcer's lines). It was not re-measured today (the file is not on this workstation).

Open, owner decisions: (a) whether the 119 places should also be marked inside the scripts (that would be a stored-text change, made only after someone listens); (b) whether Atlas 10 should show the legacy text itself instead of the audio transcript.

## 2. Per-part PDFs, structured text, Show Script

**Status: Verified in production data and in the deployed code. Not seen on a phone, tablet or desktop browser: not done, owner chose to skip.**

- **Per-part PDFs:** 24 files (Atlas 8 to 15, Part A, B and C each) exist in production storage under `listening-script-pdfs/`; the SHA-256 of every file equals the one recorded when it was rendered (`listening.script.pdf_rendered`). Text extracted from four of them is readable and searchable: Atlas 15 Part A reads "Sarah Gleeson" (2 times, "Gleason" 0 times); Atlas 8 Part A has no "Practice Test 2" or "Sarah Croft"; Atlas 9 "Part C Script" holds extract C1 only and ends "That is the end of Part C"; Atlas 12 Part B is headed "Question 25 ... 30" by position. Atlas 10-15 are also on Materials > Listening > Jahshan > Jahshan Script for every profession (24 files, synced 23 Oct, after the Gleeson correction). Atlas 8 and 9 PDFs are reachable by an administrator through the transcript ZIP export. Atlas 1-7, Kaplan and the Nova papers have no per-part PDF (the 22 Oct brief covered Atlas 8 onward); their per-part text is still what Show Script shows.
- **Structured text:** the integrity snapshot (3 Nov 00:40 UTC) reads all 37 scripts as verified and split A1, A2, B, C1, C2 (Atlas 9: A1, A2, B, C).
- **Scope (code at `origin/main`):** `ListeningScriptAccessBuilder.Build` gives a separate Part A, B or C review only that part's sections and a full exam all three; the parts come from the attempt's own questions; the whole-paper script PDF is offered only to a full exam and `audioScriptUrl` is withheld from a part-scoped attempt (`ListeningLearnerService`). The script is sent only in the post-submission review.
- **Page (code):** `/listening/results/[id]` and `/listening/review/[id]` render the one component `ListeningPostSubmitReview`; it has one `<audio>` element with A1 / A2 / B / C1 / C2 tabs and one "Show Script" button that expands in place. "Accent not specified", "Extract Map" and "0 segments" appear nowhere in the learner code. Each question card has small "Replay section" and "Read script" buttons that drive that same player and panel ("Play evidence" never appears: 0 of 1,506 questions carry audio timings).
- **Observation, not changed (owner decision):** the top of the Listening result page still shows the score three ways (the score panel with its band graph, a "Score evidence / Owner-table mapping" card with a second graph, then a warning box), and "Practice Score - not an official OET result" appears three times. Removing the "Score evidence" card from this page (one component line) would make it as compact as the Reading result page. Say if you want it.

## 3. Atlas 8 and Atlas 9

**Status: Verified.**

- **Atlas 8:** three audited corrections of 21 Oct (`atlas8-stray-intro`, `atlas8-legacy-heading`, `atlas8-page-title`). The stored text today contains "Croft" 0 times and "Practice Test 2" 0 times and starts "OCCUPATIONAL ENGLISH TEST. SAMPLE TEST 8. LISTENING TEST."; the script against its audio: 0.97, 0.98, 0.80, 0.92, 0.96.
- **Atlas 9:** the paper has 36 questions, its title says "(Q37-42 unavailable)", its audio has A1, A2, B and C1 only, the script has no second Part C extract and its Part C PDF ends with C1. Nothing was fabricated. (Its supplied script is a non-verbatim study transcript, see point 4, and its Part C instructions still read "For questions 31 to 42" because that is the supplied wording.)

## 4. The 37/37 Listening library audit

**Status: Fixed today, then verified.**

- **Inventory:** 37 papers (36 published, plus the draft "Listening Sample 1"); every one has a primary audio, question paper, answer key and Audio Script asset. All 36 published papers now have relational questions: 1,506 questions (35 x 42, plus 36 for Atlas 9).
- **Script against audio:** the 31 supplied scripts were audited on 21 Oct (latest record per paper): 29 match their audio on every section (0.80 to 0.99); Atlas Sample Test 9 (0.38 to 0.64) and Nova 11 (0.18 to 0.37) are flagged because their scripts are non-verbatim study transcripts (their answers are present in both). The six transcribed papers: point 1.
- **Defect found today and fixed:** the latest integrity snapshot (27 Oct 16:34 UTC) showed **35 papers ok and 2 "blocked"**: Nova Test 15 Q2 and Nova Test 6 Q5, `printed_key_variant_missing`. Cause: those two papers' questions were moved into the relational tables on 26-27 Oct (first part practice), so the audit began checking them, and their accepted answers contain commas ("Vaginally delivered a 9 pound, 8 ounce", "All vital signs blood pressure, chest"); the audit split the printed key on every ", " and then could not find the pieces. **Grading was never affected:** every printed form is stored and the grading self-check marked all 1,405 authored forms correct. Fix (`2537ff575`): pieces that together spell a stored form count as that form; snapshot revision 3 makes the worker write a fresh snapshot after the deploy. Shipped: `Build images` run `41553268729`, `Deploy production` run `41553999609`, live on the green slot at 00:38 UTC (watcher `LIVE_SHA_OK 2537ff575`, web and API health 200, serving images matched). **Fresh snapshot, 3 Nov 00:40:38 UTC (revision 3): 37 papers, 37 scripts verified, 37 ok, 0 blocked, 0 printed-key mismatches; grading self-check 9,967 checks on 1,506 questions, 0 failed.** The worker wrote nothing else (one audit event; no PDF render, no correction, no AI call).
- Show Script, part restrictions and alternative grading: points 2 and 5.

## 5. Approved alternatives and the historical re-mark

**Status: Verified.**

- **Marking rule (code):** a Listening short answer is correct when it equals the key or an authored accepted form after trimming, collapsing spaces and ignoring case; nothing fuzzy. The policy flag can no longer switch alternatives off (`acceptSynonyms = true`).
- **Grading self-check** (real grader, every question; 27 Oct snapshot, repeated with the same result in the 3 Nov 00:40 UTC snapshot): 9,967 checks, 0 failed: 1,405 authored forms marked correct, 864 case/spacing variants correct, 834 deliberate misspellings refused, 864 answers with extra words refused, 864 blanks refused, 1,926 option keys and 1,926 option texts mark the same option, 642 unknown keys refused, 642 questions with exactly one correct option.
- **Live marking:** 694 audit rows `listening.marking.accepted_variant_used` between 21 Oct and 2 Nov 20:53 UTC: new submissions are credited for alternatives.
- **Historical re-mark (audit events `listening.marking.authored_variant_remark`):** 178 events, **176 distinct attempts, 394 answers newly credited on 21 Oct** (plus 3 answers on 22 Oct when the printed-key forms of Nova 3 and Nova 12 were added: 397 in all), **13 attempts moved from below 350 to 350 or above**, 66 full-paper scaled scores changed, 48 learners, 18 papers. The current raw score of every one of the 176 attempts equals its "after" value.
- **No eligible attempt omitted:** across all 667 submitted attempts, 0 answers on an eligible attempt are still marked wrong while equal to the key or an authored form. One answer (Atlas Sample Test 1 Q20, "malignant melanoma") on one attempt held for administrator review since 17 Sep (`audio_playback_error`) is left alone by design.
- **No wrong matches:** every credited answer equals an authored form exactly; the self-check proves misspellings and longer answers are still refused. Printed-key forms completed later: 5 questions on 22 Oct and 3 more on 27 Oct (Nova 16 Q1, Nova 7 Q16, Nova 15 Q8, when those papers moved to the relational tables; no submitted answer needed re-marking). Still as disclosed on 22 Oct: Nova 14 Q6 accepts "146 102" and "146/102" (the second is not a printed form; remove it if you do not want it).
- **Anonymised before/after record, retained:** `docs/listening/listening-remark-before-after-anonymised-2026-10-21.csv` (178 rows, regenerated today from the audit events: date, paper, an 8-character attempt reference, raw and scaled before and after, crossed 350, question numbers; no names, e-mail addresses or user ids). The 22 Oct copy in the Desktop folder is no longer at that path.

## 6. Reading

**Status: Verified in production data and code. Mobile presentation not seen on a device: not done, owner chose to skip.**

- **ResourceId length problem:** `AuditEvents.ResourceId` is `varchar(64)`; the Reading audit row now uses the attempt id (`ReadingGradingService`, `ResourceId = attempt.Id`). Production: 180 rows `reading.marking.accepted_variant_used` (22 Oct 23:33 to 2 Nov 15:58 UTC), longest ResourceId 32 characters, no failed saves.
- **Approved alternatives on:** `AcceptsAuthoredVariants` is always true (owner decision 23 Oct). The historical re-mark ran 22-25 Oct (70 audited changes on 69 attempts). Today **0 answers** on submitted Reading attempts are marked wrong while equal to the key or an authored form. (Separate observation: 3 answers are marked wrong only because an extra space was typed inside the answer, because Reading's captured policy is `trim_only` while Listening collapses spaces: Anna Hartford 1 Part A Q13, Anna Hartford 3 Part A Q14, Kaplan asthma and ECT Part A Q17. That is a strict-marking policy choice, not part of this brief.)
- **Part scope (code):** the review returns `A_ONLY` / `B_ONLY` / `C_ONLY` / `FULL` and reads only the in-scope questions, question papers and highlights at the data layer. Last production learner check: run `40572516772` (27 Oct, Atlas 16 and 17, 66 of 66 checks: scope, 20/6/16 counts, no other part's question or paper, unanswered never incorrect) and run `40571307012` (full exam: scope FULL, 42 of 42). Not re-run today (it writes attempts on the QA learner, and that account has no Reading credit left).
- **No key-only explanations:** 3,310 candidate-visible questions: **3,244 have a validated "Source Evidence & Reasoning" panel, 66 are held** (64 the source document lacks the passage, 2 the second reading disagrees with the key), 0 have none. 0 validated panels contain "printed / official / sample / answer key" wording or an AI label (the one search hit is the passage's own phrase "consumer advisory groups"). The review and the mock results no longer send the stored key-only strings (code). Unchanged since 28 Oct (last change 28 Oct 10:07 UTC).
- **Duplicate components:** the Reading result page at `origin/main` has one score panel, one question-by-question review and one `SourceEvidenceReasoning` module; no band graph, conversion card, time card, skill cards or second explanation box.
- **Was a separate Reading fixes PDF received?** **Yes.** `OET_Reading_Review_Fixes_With_Video_Screenshots.pdf` (dated 21 Oct 2026) reached the parallel Reading session and is answered in `docs/READING-REVIEW-FIX-2026-10-22.md` (release `d0138bf16`, 22 Oct 18:31 UTC). The line "never received" in `docs/LISTENING-SCRIPT-RECOVERY-2026-10-22.md` section 8 was written by the Listening session before it knew; it is superseded. The PDF itself is not on this workstation today.
- Still open from 28 Oct (`docs/READING-FINAL-COMPLETION-2026-10-28.md` section 7): the 66 held questions need source documents the platform does not hold (59) or an owner ruling (3 arguable items, 4 empty stems).

## 7. Cost and failed jobs

Usage records `AiUsageRecords`, feature `admin.listening.script_transcribe` (all transcription work, 21-22 Oct; nothing since):

| Provider | Answered calls | Platform estimate (list price) | Refused or failed (never billed) |
|---|---|---|---|
| Gemini (`gemini-text`) | 106: 3.8-flash 36, 3.5-flash-lite 56, 3.6-flash 5, 3.7-flash 5, 3.5-flash 4 | **USD 4.57** (3.8-flash 2.18, lite 1.53, 3.7 0.35, 3.6 0.31, 3.5 0.21) | 239: 117 quota unavailable, 49 HTTP 429, 45 HTTP 503, 25 HTTP 404 (`gemini-2.5-flash` not available to the key), 3 out of memory (fixed 22 Oct) |
| Whisper (second reader) | 701 | USD 7.93 | 1 (undecodable piece) |
| **Total** | 807 | **USD 12.50** | 240 |

**What Google actually charged for Gemini:** nothing while the key was on the free tier (until between 18:05 and 18:37 UTC on 22 Oct). After the owner made it paid Tier 1, AI Studio showed USD 0.42 charged at 18:37 UTC; the only Gemini transcription calls after that are the 15 of 22:08-22:12 UTC (estimate USD 0.87). So the expected Gemini charge is about USD 1.29 of the USD 30 prepay credit. The exact billed figure was **not re-read today** (it needs the owner's Google sign-in): AI Studio > Spend. Other Gemini use since 21 Oct is unrelated to this brief (Writing handwriting verification, 14 calls, USD 0.04).

**Transcription jobs:** 121 runs: 55 stored, 18 skipped (script already usable), 48 incomplete (quota, overload, 404, out of memory, the per-section call limit, or the withdrawn announcement check). Every incomplete run was followed by a stored one; no paper is left without a script and no job is pending.

## Deployed and verified vs remaining

**Deployed and verified in production (data, code and stored files):** the six Atlas 10-15 transcripts (all `gemini-3.8-flash`, cross-checked, no invented announcements); 24 per-part PDFs (Atlas 8-15) plus the Materials copies of Atlas 10-15; 37 of 37 scripts parsed and split; part-scoped Show Script and one audio player (code); Atlas 8 cleaned and Atlas 9 C2 marked unavailable; alternative answers credited live and historically (176 / 394 / 13, nothing eligible left); the anonymised before/after record; Reading length fix, alternatives, part scope, 3,244 validated explanations; today's audit fix `2537ff575` (runs `41553268729` / `41553999609`; snapshot 00:40 UTC: 37 of 37 ok).

**Not verified, by the owner's choice:** any device or browser view (phone, tablet, desktop) of the Listening and Reading result pages, and listening by ear.

**Remaining (owner decisions or source documents):**
1. Listen to the 119 places where the two readings disagree (priority list in point 1); decide whether doubts should be marked inside the scripts.
2. Atlas 10: keep the audio transcript (current) or show the legacy Practice Test 5 text.
3. Atlas Sample Test 9 and Nova 11 scripts are non-verbatim study transcripts; replace with verbatim scripts?
4. Listening result page: remove the duplicate "Score evidence" card (proposal in point 2).
5. Nova 14 Q6: keep or remove the extra form "146/102".
6. Reading: the 66 held questions (source documents / rulings, 28 Oct list) and, optionally, whether an extra space inside a Reading answer should be ignored as Listening does.
7. Gemini: read the actual charge and the USD 10 monthly spend cap on AI Studio > Spend.
