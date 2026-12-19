# PROGRESS — Durable Checkpoint Ledger

Last updated: 2026-12-19

## How this file works

- Compact durable checkpoints only, newest first. One entry ≤ 10 lines, ideally with the real
  GitHub Actions run id that proved it.
- **This is not the current run's memory.** That is `SESSION_STATE.md` + `TASKS.json`.
  Verified evidence is `VERIFICATION.md` (machine-written — never hand-edit it).
- Do not paste historical ledgers here. Older history lives in git (`git log -- PROGRESS.md`).

## Reading and Listening factory evidence (2026-12-19)

- Deployment 50517149301 protected Part A sources and practice access, aligned multiple review responses and added tutor scoring sheets. Deployment 50518115842 includes the dependency and build repairs.
- Private register now covers 394 rules. The four clean media digests match. The 12 earlier exports cover 125 pages. New outputs and real device behavior are not tested - owner QA.
- No paper released or commissioned. Keep R1 and R2 separate pending independent review. Obtain the missing priority list, cost records, source and media evidence and specialist approval.

## Reading booklet and review evidence (2026-12-19)

- Deployment 50474008352 aligned the Admin response summaries and tutor labels. Run 50474506318 showed one remaining print overflow.
- Deployment 50475235696 fixed the return section. Run 50475658333 retrieved both two-page booklets and confirmed all six versions remain on hold.
- No paid request or publication. The read-only runner was retired. Independent decisions and specialist checks are pending. Not tested - owner QA.

## Separate Reading corrections (2026-12-19)

- Admin operation 50472617473 stored six corrections across four held drafts without changing either submitted assembly.
- New candidate and tutor exports retrieved. No new provider requests. Independent academic assignments still required.
- Temporary credential removed and operation retired. Not tested - owner QA.

## Reading academic intake (2026-12-19)

- Owner operation 50456461141 submitted both hidden papers for independent academic review.
- Deployment 50457294905, web and API verified on green. Missing responses are distinguished from disputes.
- Readback 50471616045 confirmed six held versions, 84 questions in academic review and no approvals.
- Temporary access and runner retired. No new paid call. Independent reviews and funding checks remain open. Not tested - owner QA.

## Reading recovery and Listening trial edits (2026-12-19)

- Deployments 50442710177 and 50444804388. Both serving images verified, latest 004018a72 on blue.
- Two complete hidden Reading drafts and separate corrected trial drafts. Both factories planned. No new provider calls.
- Retired both temporary runners and removed the packet secrets. Evidence and item details remain private.
- Independent acceptance blocked. See RL-01. No learner release. Not tested - owner QA.

## Reading and Listening draft safeguards (2026-12-19)

- Live 1f46babdc, Build images 50439914971 and Deploy production 50440486621. The watcher verified both blue images.
- All-part corrections, writer checkpoints, source and pattern checks. The supervised window closed and the temporary workflow was retired.
- Independent acceptance blocked. See RL-01. No learner release. Not tested - owner QA.

## Active checkpoint - Study Plan 404 tasks, empty plans, dead learner links and 0/500 live (2026-11-30)

- Report "Study Plan Reading Error Investigation". Doc: `docs/STUDY-PLAN-LINKS-2026-11-30.md`. Plan fix live `6d58bc696`: Build images 46463959131, Deploy production 46472234523.
- Cause: plan links used `ContentItems` ids; goals save built no plan; no template past 16 weeks. First build 46461559481 failed on one missing `using`; build-web hit the 30 min limit once, rerun passed.
- 0/500 = blank papers (read-only check, owner OK): live `4ac5079aa` (Build images 46478832238, Deploy production 46479576911); blank papers are no longer results (`performance.count_blank_papers`, off).
- Open: screens not tested - owner QA. Report with 5 owner decisions: `docs/reports/2026-11-30-study-plan-and-scores-report-for-dr-ahmed.pdf` (not committed).

## Active checkpoint - Writing marking accuracy fixes from the 30 Nov QA report (2026-11-30)

- Report "OET app: Writing marking and case-notes accuracy check" (Nursing - Adam White, 340/500). Doc: `docs/WRITING-MARKING-ACCURACY-2026-11-30.md`.
- Fixed: false "no address in the notes" claims (address class in the source-grounding proof, also applied at read time); quotes the candidate never wrote (only letter text is quoted, omissions labelled "Missing from your letter"); already-done requests Minor (firewall 39, reviewer v5); descriptor engine v2 (Content key information, Language band 6 for isolated slips, from the official OET descriptors); Re-review panel lists affected letters (`source_grounding`).
- Run ids: `VERIFICATION.md` (written by `ax:record`). Owner items: stored Adam White case-note text, self-check rows "QA 30 Nov", re-review of affected letters, calibration letters. Not tested - owner QA.

## Active checkpoint - New Nursing Course - G9 live and assignable (2026-11-29)

- Owner brief for Faisal's team. Doc: `docs/NURSING-COURSE-G9-2026-11-29.md`. Live at `02edd152b`: Build images 46221969403, Deploy production 46222407562, health green, slot blue.
- Read-only prod check: migration applied, hidden plan + 2 empty video folders + G9 materials folder exist, 0 of 690 subscriptions stamped, G8 plans unchanged; admin plan picker offers G9, public catalogue does not.
- Default for new nursing purchases stays `g8` (tunable `billing.nursing_default_course_version`). Acceptance run 46275365081: 29/29 as disposable G9/G8 learners, purged. Admin had already assigned 29 candidates. Not tested: screens, playback, a new G9 video (owner QA).

## Active checkpoint - Writing Model Answers P0 accuracy audit: 223 reviewed and live, status PARTIAL (2026-11-07)

- Owner handover 6 Nov 2026, then owner's order 7 Nov 2026: settle everything without waiting, publish, miss nothing. Return package: `docs/writing-model-answer-p0-audit-2026-11/` (start at `00-FINAL-STATUS.md`). Working folder with letter text, baseline and before/after page: `Writing Model Answers P0 audit 2026-11-07/` (excluded from git).
- Live: all 223 `independently_reviewed`, served hash = signed hash on 223, 177 letters changed, 221 note lines repaired on 90 tasks, no held letters or open exceptions. 38 clinical or source questions were decided by AI on the owner's order and are listed for him to overrule. Self-check 181/181, T01-T15 67/67. Production `8520d04bd` (Build 42330530275, Deploy 42330951675).
- 15 answer-sheet PDFs all failed review; `writing.results_show_answer_sheet` turned off on the owner's go-ahead.
- Not done: owner sign-off; candidate result pages not opened (not tested - owner QA).

## Active checkpoint - Writing end-to-end platform QA run by the agent on production (2026-11-06)

- Owner brief "Please complete and document the remaining end-to-end Writing QA". Docs: `docs/writing-gp-recipient-audit-2026-11/07-END-TO-END-QA-2026-11-06.md` (report); the eight clinical issues with case notes went to the owner separately for academic approval.
- Verified live on the named test account: submission prevention (Tab/Shift+Tab/Enter/Space, detail-0 clicks rejected, confirm dialog with pointer-only Yes), autosave (~9-10 s, HTTP 200), reload draft recovery, Computer-Based letter submitted and graded in ~1.6 min; Paper-Based letter uploaded and graded in ~1.6 min; result screens verified (370/500 Grade B, criteria 2-6-5-5-5-6, repaired Model Answer visible, mentor-designed-standards copy); 41/41 Pharmacy/Physiotherapy answers Ready; attempt/credit audit reviewed (22 charges pending owner decision, nothing restored); OCR visual check done (read 2 wins in the two regression letters; the 12 regrades stand).
- Not tested: Android/iOS/desktop apps and other breakpoints; screenshots/screen-capture impossible in this automation browser (`requestAnimationFrame` never fires; every `CountUp` stays at 0 - the headline `0/500` is an automation artefact; API payload and dashboard tile carry 370/500 for Evans and 390/500 for the paper letter). Shared test account kicked out 4x by a session elsewhere.
- Two production candidate letters were used (one each format, 271/240 words); OCR gate `passed` for the paper letter (`SubmittedLate=true`, against 24-hour LateGrace outcome, charged 2 credits once). Paper release at 15:00 after submission verified; result released ~14:11Z (390/500, Grade B).

## Active checkpoint - Paper-Based Writing OCR: second read, honest grader note, correct and regrade (2026-11-04)

- From the read-only grading audit of 4 Nov 2026 (D1-D3, D12). Doc: `docs/WRITING-PAPER-BASED.md` section 3.
- D1: on 4,000 tokens the second read stopped at 155-160 visible tokens on every 24-40 s call. The buffered path accepted `finish_reason=length`, so the gate reported the cut as 44-62% drift and 12 of 13 letters failed. Now 16,000 tokens plus one 32,000-token replay on an early stop (admin tunables), finish reason, budget and thinking recorded per call, and an incomplete read is its own flag and never adds drift. Whether thinking is the cause is confirmed by the first new usage row (`thinking=`).
- D2: the grader and the reviewer are told what really happened to the transcript and which readings were not confirmed (`WritingPaperGraderNote`).
- D3: admin **Correct and regrade** after the fact, in place on the same submission, no second charge, audited; still no admin step before grading. `Verified` is true only when two reads agreed or a person checked.
- No historical result changed; regrading is the owner's call per attempt. Not tested - owner QA.
- Live at `d802ae04e`: Build images 41733757821 (attempt 2; attempt 1 lost `build-web` to a full runner disk), Deploy production 41735585579, health green, slot green.

## Active checkpoint - Reading: independent tutor review merged, 23 Nova keys applied, final PASS/FAIL (2026-10-26)

- Reply to the independent reviewer's workbook. Docs: `docs/READING-TUTOR-REVIEW-2026-10-26.md`, `docs/READING-FINAL-PASS-FAIL-2026-10-26.md`; sheet `docs/reading-reports/reading-tutor-review-final-2026-10-26.csv` (37 rows, approval column blank). Not tested - owner QA.
- Applied (Actions plan run 40339966504, apply run 40340134036, manifest `scripts/reading/approved-corrections-nova-2026-10-26.json`): 23 Nova keys, 12 answers credited in 9 attempts, +12 marks, 0 lost, 12 governed re-mark jobs. Nova 12 Q8, 13 Q12, 16 Q11 wait for the printed key.
- Not applied by design: IRS 5 C18/C21/C22, IRS 2 A19, Atlas 19 C7 and every tutor ruling (owner approval and a qualified tutor). Platform limit found: MCQ and Part A matching grade one letter, so "accept both" needs a platform change.
- Owner decision same day: IRS 5 Part C Q18 (B to A) and IRS 2 Part A Q19 (stem restored, key Tuberculosis, 2 swelling answers credited) applied (runs 40348185586 plan, 40348314144 apply; +5 marks, 0 lost); Jahshan key pages rebuilt (run 40349031435, asset 8e98adfa). Q21, Q22, Atlas 19 C7 held for the tutor.
- Tutor round 26 Oct (owner Dr Ahmed Hesham named himself the tutor and ordered completion): all 37 rows ruled; 9 key decisions applied (Atlas 26 Q20/Q21/Q22, Atlas 19 Q7, Atlas 23 Q18/Q19, Atlas 16 Q17, Atlas 18 A10, Atlas 20 A8; runs plan 40372181078 + apply 40372277258, plan 40373550372 + apply 40373642438; 11 governed re-marks, 6 credited / 5 removed, net +1); 28 keys kept with reasons; Jahshan key pages rebuilt twice more (40372495066, 40373775590, asset b3c19d8b). Open: Nova 12 Q8, 13 Q12, 16 Q11 (printed key not available), 66 Atlas 16-18 Part B/C panels (no passage text), 8 panels awaiting the ai-worker.
- Source Evidence (26 Oct): 3,014 validated, 296 held of 3,352; the 66 Part B/C questions of Atlas 16-18 needed a tutor read or an approved vision read (the platform OCR re-read already ran). 23 Nova panels waited for the ai-worker.
- 27 Oct (owner: apply the reviewer's 3 Nova keys, recover the 66 panels, final PASS/FAIL): Nova 12 Q8 / 13 Q12 / 16 Q11 applied from the passage (manifest `approved-corrections-nova3-2026-10-26.json`; plan 40399897666, apply 40399996232; no attempts, no re-mark; ai-worker panels validated 21:20 UTC). 66 Atlas 16-18 Part B/C panels written from the original pages and saved via the existing admin route (workflow `reading-reviewed-panels`, plan 40401579444, apply 40401953712; 65 with the quotation check overridden because the passages are page images, every quotation cross-checked against a Tesseract reading from run 40401571810); Atlas 26 Q20 reviewed panel (run 40403350126). Production 3,089 validated, 221 held. Not tested - owner QA. Report: `docs/READING-FINAL-PASS-FAIL-2026-10-26.md` section 5.

## Active checkpoint - Reading recovery: 121 gaps classified, 26 Nova keys prepared, 36 validation failures confirmed (2026-10-24)

- Owner follow-up to the Reading PASS/FAIL report. Reference: `docs/READING-RECOVERY-2026-10-24.md`; sheets `docs/reading-reports/nova-key-corrections-2026-10-24.csv` and `reading-evidence-gaps-2026-10-24.csv`. No model call, no OCR, no key change, no panel written.
- Production 17:23 UTC: 3,005 of 3,310 validated, 305 held (206 source-text gaps, 63 key conflicts, 32 answer/evidence, 2 quote, 2 unreadable). The 121 isolated gaps split into 46 text-present candidates and 75 page/table gaps; all 54 parts already had the page-by-page re-read (38 `still_unusable`, 16 `replaced`), so the missing region is a whole text section, table or figure.
- 26 truncated Nova keys: 23 high-confidence proposals, 3 need the original combined printed key; 21 historical answers on record, 13 answers in 10 attempts would flip. No key changed.
- The 38 validation failures are now 36: 34 manual (26 independent + 6 blocked on the Nova repair) and 2 automatic retries. Two cleared since the report. The 63 key conflicts remain untouched for the tutor; the 7 missing PDFs still hold 85 questions.
- Next (owner): approve the 23 key repairs, send the printed key for the 3 uncertain rows, approve a bounded OCR of the missing pages (or have a human author them), and rule on the 63 conflicts.

## Active checkpoint - Reading completion round: coverage by part, controlled re-mark, mixed-PDF read, Max guard (2026-10-23)

- Owner reply of 23 Oct 2026; report: `docs/READING-COMPLETION-REPORT-2026-10-23.md` (figures read from production with the owner's sign-in; appendices list papers and question numbers). Not tested - owner QA; compile proof is the Build images runs below.
- Production 17:01 UTC: 2,951 of 3,310 questions validated (A 1,406/1,580, B 410/474, C 1,135/1,256), 359 held (213 passage missing from the PDF on 64 paper-parts, 79 key conflicts, 67 failed a check), 0 not generated; backfill continues in the ai-worker on the two Max accounts. Re-mark: 66 attempts, 110 marks, 0 outstanding.
- Fixed: mixed PDFs read page by page; OCR outage retried; failed calls retryable (resource slot); blank provider list no longer falls through to the paid API; Max usage guard; held drafts re-checked without a model call across the library; widened answer check (a regex bug in the first version was found by reading production and fixed in 3b47d0d86); valid answers kept when a text is replaced; Reading mock results no longer send the legacy explanation.
- Releases (Build images / Deploy production): 88be718fe 39963568531 / 39964957686; 9f6db2208 39967101542 / 39967914564; b01931d4b 39968493751 / 39969352578; 91918e04a 39978608247 / 39979400774; 3b47d0d86 39987203412 / 39987837452.
- Open (owner): source PDFs for Atlas 16/17/18 Part B and C, Anna Hartford 2 Part A and the other gaps; garbled Nova keys (Nova 2-5); 79 key conflicts; per-account Max usage estimates on AI Pipelines.

## Active checkpoint - AI cost and reliability: Voyage waste, provider failures, reviewer health, report accuracy (2026-10-23)

- Owner order of 23 Oct 2026 (Voyage ~30,000 calls and $9.3/day; Gemini 64% failed; Anthropic API 26/26 failed; Writing reviewer 1 of 5). Not tested - owner QA; compile proof is the Build images run for the SHA. Reference: `docs/ops/VOYAGE-EMBEDDINGS.md`, `docs/ops/AI-COST-RELIABILITY-2026-10-23.md`.
- Voyage: one leader across API slots and ai-worker (advisory lock), no single-text fan-out on 429/5xx/timeout/key errors, provider health memory with backoff and jitter, hash reuse, query cache, failures recorded with reason, optional daily budget, free allowance as a setting. Gemini: spend-cap/depleted-balance 429s are not retried, array-shaped error bodies are classified, retry waits have jitter, OCR read-2 failures keep their real class; every OpenAI-compatible 429 now carries its typed class (a daily quota is no longer retried as a rate limit). Reviewer: Codex health memory (parked after repeated failed passes, one probe reopens it), later saved-plan API steps (e.g. Z.AI) are tried when the first is dead. Report: day-over-day, failure reasons by error code, Voyage free allowance and cash, recurring vs one-off cost, cost per candidate, spike alerts.
- Not measured from this session: production call counts, Gemini/Anthropic/Voyage billing and the root cause of the Anthropic failures (no production access); see the report doc for the exact checks.

## Active checkpoint - Readiness, Progress and Dashboard: fix the facts first (2026-10-23)

- Owner brief `OET_Readiness_Progress_Dashboard_Fixes_Short_Brief.pdf` (22 Oct 2026). Not tested - owner QA; compile proof is the Build images run for the SHA. Reference: `docs/READINESS-PROGRESS-DASHBOARD-2026-10-22.md`.
- Root causes: Readiness and Progress read only the legacy Attempts/Evaluations tables (Listening, Reading, Writing, Speaking results live elsewhere), targets defaulted to a fixed 70 with a forecast probability, `EngagementService.UpdateStreakAsync` had no caller (three streak pipelines, three numbers), and nothing expired the 24 h readiness snapshot on grading.
- Shipped: one performance service (`GET /v1/me/performance`) for Dashboard, Progress, Readiness, Study Plan summary and Sami; readiness as Target met / Below target / Insufficient evidence (gauge, 70%, probability, forecast endpoints retired); one derived Daily Learning Streak in the saved time zone; live no-store views plus snapshot expiry on grading; minimal Dashboard with My OET Performance and the live "Improve Your OET Practice" card; Progress rewritten with the Weekly Study Recommendation; admin reconciliation endpoint `GET /v1/admin/readiness/learners/{userId}/performance`.
- Live: `c1c4ed449` (Build images 39880667703, Deploy production 39881340405; web and API report `x-oet-release c1c4ed449`, blue slot). Open: owner QA of acceptance 01-05 and the before/after screenshots (need the owner sign-in).
## Active checkpoint - Embedding cost: sources tagged, code-search index made incremental, pause switch, transcript ZIP (2026-10-23)

- Owner order of 23 Oct 2026 (Voyage ~30,000 calls a day; E2 Listening transcripts). Not tested - owner QA; compile proof is the Build images run for the SHA. Reference: `docs/ops/VOYAGE-EMBEDDINGS.md` ("Cost control and call sources").
- Found in code: the admin code-search index (`CodebaseIndexer`) deleted every stored chunk of a file when one chunk changed and re-added only the changed one, so unchanged chunks were embedded again each cycle (every API start and every 6 h). Now reconciled per file (kept / removed / added), identical text reuses a held vector. Every embeddings call now carries `src=<job>` in its usage record; Admin > AI Providers > Embedding usage and `GET /v1/admin/ai/embeddings/usage` show calls, tokens, estimated cost and pending vectors per source. Repair jobs back off (30 min doubling to 12 h) after a pass that was billed and failed or left as many pending; admin settings (tunables): Background embedding jobs (pause), minutes between passes, hours between code-search refreshes. No spending cap (owner: report only).
- Admin > Content > Listening > integrity: "Download E2 transcripts (ZIP)" (`GET /v1/admin/listening/integrity/script-export`) renders Atlas 11-15 as E2 Listening Test I-V (complete + Part A/B/C PDFs) from the stored verified text; no AI, nothing stored.
- Not measured from this session: production call counts, Voyage billing, Reading reasoning coverage (no production access here).

## Active checkpoint - Reading post-submission review: part-scoped results, Source Evidence & Reasoning (2026-10-22)

- Owner brief `OET_Reading_Review_Fixes_With_Video_Screenshots.pdf` (21 Oct 2026). Not tested - owner QA; compile proof is the Build images run for the SHA. Reference: `docs/READING-REVIEW-FIX-2026-10-22.md`.
- Cross-part defect: the results page always rendered the A, B and C papers and the paper-wide highlights. The review endpoint now returns `scope` (A_ONLY / B_ONLY / C_ONLY / FULL), `paperAssets` and `annotations` of the submitted parts only, read at the data layer; unanswered is its own status and is never counted or shown as incorrect; the page is two areas (one performance summary, one question-by-question review with Part tabs only for a full exam and All / Incorrect / Unanswered / Correct filters). The per-view AI explanation endpoint and the repeated score / skill / "marks lost" panels are removed.
- Explanations: production held 3,352 questions on 80 published papers whose stored explanation was a key-only placeholder ("Printed key ... = B", 513 evidence strings under four characters). New table `ReadingQuestionReasonings` + ai-worker `ReadingReasoningWorker`: per question, verbatim evidence from the paper's own PDF text, meaning and why the approved option follows; quotation checked against the text, multiple choice confirmed by a blind second reading, otherwise held `NeedsReview` (admin panel on Admin > Content > Reading). Stored once, served to everyone, superseded when the question, key or paper text changes; never changes a mark.
- Listening leftovers: five Nova printed keys written "A / B" now accept each part (`ListeningPrintedKeyAlternatives`, audited, version not bumped); the Reading approved-alternative audit-row length fix stays as released.
- Live: seven releases on 22 Oct (feature `d0138bf16`, Build images 39832263282, Deploy production 39833261445; last `8df4d30d8`; each proved live by the ship watcher). Production sampling found three defects that were fixed in turn: the default route for `reading.explanation.v1` is the `anthropic` row whose stored key Anthropic rejects (401 invalid x-api-key; OWNER ACTION: replace it in Admin > AI Providers; the batch is pinned to `openai-platform`), the grounded prompt adds "AI-generated advisory (R05.1)" labels and disclaimers (stripped, never served), and a first-draft cleaning order deleted whole meanings. Coverage at 21:58 UTC: 712 of 3,310 questions valid, 391 held, backfill still running (about ten a minute); not complete. Source defects to repair by upload: Anna Hartford 2 Part A (no text booklet), scanned Atlas 06-08, Part C of Atlas 19-21.

## Active checkpoint - Final candidate dashboard brief: one package card, real access e-mails, one Study Plan (2026-10-22)

- Owner brief of 21 Oct 2026 (`OET_Final_Candidate_Dashboard_Primary_Package_Email_StudyPlan_Brief.pdf`). Not tested - owner QA; compile proof is the Build images run for the SHA.
- P0 e-mail root cause (production, read-only): the two learners whose access e-mail never arrived are verified accounts with a legacy GLOBAL `brevo_unsubscribed` suppression (Brevo webhook rows of 8 and 20 Aug); `SuppressionAppliesToEvent` let it swallow the policy-protected access e-mail (attempt status Suppressed, reason `brevo_unsubscribed`). Fixed: essential service events honour only address-safety blocks, event-specific rows and admin suppressions; the wrongly suppressed e-mail is re-sent once by the activation worker; Brevo message ids are stored on the attempt and the webhook updates that exact attempt; Admin > Notices > Access shows Held / Queued / Suppressed / Failed / Provider accepted / Delivered / Bounced with times, message id and retries.
- Dashboard: ONE always-present "My Active Courses & Packages" card, the Admin-designated Primary featured with its own genuine details (per-package counters, plan modules, Tutor Book, Basic English, Sami only when eligible), honest status for a paused / expired Primary, other products compact, no price; the separate subscription strip is gone. Purchases, payment approvals and legacy admin grants no longer move a designated Primary (`LearnerUser.AdoptPrimaryPlanWhenNone`).
- Navigation and Study Plan: the Placement card left the dashboard (side menu: Free English Placement Test second, My Study Plan third; bottom nav unchanged); ONE "My Study Plan" section with one dynamic CTA and a verified four-subtest progress summary (`GET /v1/study-plan/summary`, shared with the Study Plan page and Sami); Sami reads saved goals and progress and saves target scores only after the learner confirms.
- Live: first release `e5591648` (Build images 39664115507, Deploy production 39665512364), then hotfix `edebbadcd` (Build images 39667507253, Deploy production 39668058402; web + API report `x-oet-release edebbadcd`, blue slot, health ok). The first release matched Brevo delivery events by message id only, but production sends through MailKit SMTP (Brevo relay): the hotfix tags every e-mail with `X-Mailin-custom` = attempt id, stores the SMTP reply and matches id, then message id, then the old fallback. The two repaired e-mails (sent 19:55 UTC, SMTP accepted) therefore stay "Sent"; Admin > Notices > Access > Resend email gets a Delivered event.
- Docs: `docs/CANDIDATE-ACCESS-CONFIRMATION.md` ("Final brief of 21 Oct 2026"). Open: inbox receipt proof for the two recipients needs the owner's inboxes; "unavailable days" is not a stored goal field.

## Active checkpoint - Listening script recovery: Atlas 10-15 from the audio, audit of every script (2026-10-22)

- Owner brief of 22 Oct 2026 (folder "Atlas 10-15 - Listening Script Recovery"). The ai-worker writes a missing script from the paper's own audio (Gemini per section, Whisper cross-read in 30-second pieces, answer-key coverage, structure checks) and stores it only when every check passes; real scripts and the supplied PDFs are never touched. Per-part PDFs "Atlas N — Part A/B/C Script" are rendered from the stored text.
- Measured in production: all 31 real scripts audited against their audio (29 match on every section, 0.80-0.99; Atlas Sample 9 and Nova 11 are non-verbatim study transcripts). Whisper loses its place after long silences (11 of 152 reads), so audio is read in pieces (one lease and usage row per call). All six missing scripts (Atlas Sample Tests 10-15) are written from their audio and live (Whisper agreement 0.93-0.99 per section, 133 of 144 Part A answers heard); integrity snapshot 37 of 37 verified. 24 of the 30 sections were first written by Gemini's cheapest ("lite") model because the key is on Google's free tier; all of them were rewritten by full models on the evening of 22 Oct (below).
- Defect of mine found and fixed: the Part B "all six announcements" check made models invent "Now look at question NN" lines in Atlas 12-15 (the audio has none, or only Q25); removed using Whisper's own reading. Cause of the free tier (read from the owner's Google account at 17:45 UTC): billing account "My Billing Account" was a Free trial account (postpay card declined; the owner's USD 30 AI Studio prepay credit was in and unspent). The owner fixed it between 18:05 and 18:37 UTC: both keys are now paid Tier 1, credit USD 29.58, monthly spend cap USD 10.
- 22 Oct evening: the rewrite had stalled after 07:15 UTC (five papers at the six-runs-per-revision cap, two Part B sections at the six-calls cap, lite transcripts written over themselves) although the day's free quota was untouched; 18 lite sections remained. Prompt revision 3 (`73d7ddbf6`, live 17:54 UTC) restarts the allowances and a pass that cannot write anything better ends `skipped / no_better_transcript` (not stored, not counted). Result: all 18 rewritten 17:55-18:19 UTC on the free quota (21 answered Gemini calls), per-part PDFs re-rendered (24 of 24 re-fetched, SHA-256 and text match), no lite section left. Printed-key decision (owner, 22 Oct evening: accept all but Nova 14 Q6, mark correct): `d0138bf16` (another session) completed Nova 3 Q3/Q8/Q10 and Nova 12 Q10 (and let Q6 accept "146/102") at 18:45 UTC and re-marked 2 Nova 3 attempts; `cb65fc479` makes the integrity audit read slash-list keys correctly and write a snapshot after a key completion: snapshot 18:58 UTC revision 2, 37 of 37 verified, 0 blocked, 0 printed-key mismatches, self-check 8,865 checks 0 failed.
- Live: `0a1bb0edc`, `674c6a057`, `15e9c320b`, `2cef8c856`, `d52c0b076`, `a6201a3ca`, `0a9375ccb` (Part B extract headings by position), `02737cfdf`, `73d7ddbf6` (Build images run 39826444453) and `cb65fc479` (Build images 39834347413, Deploy production 39834948523, live 18:53 UTC; every deploy proved live by the ship watcher). Atlas 8 corrected in place and Atlas 9 reported (C2 unavailable, never fabricated). Estimated cost USD 11.63 (Gemini 3.70 at list price, not charged; Whisper 7.93); 239 refused or failed Gemini calls billed nothing.
- Open: the Atlas 9 / Nova 11 study transcripts await the owner's decision; Nova 14 Q6's extra "146/102" form (removable on request); optional rewrite of the 13 sections written by 3.5-3.7 Flash on 3.8 Flash (about USD 1); the AI Studio USD 10 monthly spend cap is the owner's to set; Reading post-submission fixes document never received. Reference: `docs/LISTENING-SCRIPT-RECOVERY-2026-10-22.md`. Not tested - owner QA; no device or candidate test was run.

## Active checkpoint - Listening post-submission review: scripts, accepted answers, one player (2026-10-21)

- Owner brief "Listening Post-Submission Review - Complete Fix" (21 Oct 2026, LIS-01..08). Production audited read-only: no script was removed; a separate-part review never got the whole-paper PDF and the text cached on each paper was never shown; the policy flag ShortAnswerAcceptSynonyms=false marked 393 authored-alternative answers wrong in 176 attempts.
- One post-submit page (`ListeningPostSubmitReview`, both routes): one audio player (A1|A2|B|C1|C2 tabs), one inline Show Script (plain text from the paper's own script PDF, gated to the submitted parts), "C - option text", Part A note lines, Unanswered vs Incorrect. Accepted answers always count in both graders; audited re-mark worker; script re-read worker (OCR for scans); publish gate. Admin > Content > Listening > Post-submission integrity.
- Live at `c95cdeabe` (Build images 39598480890, Deploy production 39599406174; first release `32276a856`: 39595491175 / 39596597487). Measured: 31 of 37 papers show a script; 176 attempts re-marked (394 answers credited, 13 attempts moved to 350+). Two defects found by production use and fixed: scanner-watermark pages never recognised, and a 72-char audit ResourceId in a varchar(64) that failed every credited alternative.
- Open: Atlas ST10-13 (PDF says script missing), ST14-15 (web printouts), ST8 (page from Practice Test 2) need proper script PDFs; Reading has the same overlong audit row behind its off switch. Reference: `docs/LISTENING-POST-SUBMISSION-FIX-2026-10-21.md`. Not tested - owner QA.

## Active checkpoint - Claude Max: one grading effort per stage, empty-answer fallback, model probe (2026-10-21)

- Owner order: fix the five caveats raised about running a cheaper Claude model at a deeper effort on the Max subscription (Haiku + max thinking).
- Depth parity: the grading effort is ONE value per grading stage (Admin > AI Pipelines > "Grading effort"; default `high`, or low/medium/high/xhigh/max), saved on every hop and resolved once per run; the request carries it to every hop and the Claude Max sidecar honours `output_config.effort` instead of a second pinned value. The same candidate is never graded at a different depth depending on which route served the run.
- Empty answers: a sidecar call that answers nothing at the requested effort retries ONCE at the safe effort (`WRITING_CLAUDE_SAFE_EFFORT`, high) instead of failing the grade - for grading, not only for chat - and reports the fallback in `x-oet-effort-fallback` (logged by the gateway).
- Model probe: an admin-click probe (`POST /v1/admin/ai/pipelines/accounts/{code}/probe-model`, sidecar `POST /v1/model/check`) runs ONE tiny real call on a named model id and effort on that account's own subscription and names the model that really served it, so a model id is proven before it is saved as a step. Writes nothing, never in CI.
- Live at `2177f75` (Build images 39596235310, Deploy production 39596597487, Writing AI sidecars 39596235170; web + API both report `x-oet-release 2177f757`, green slot, health ok). Not tested - owner QA: the probe needs one admin click.
- Docs: `docs/ops/AI-PIPELINE-ADMIN-GUIDE.md` (effort, probe, cheap-tier vs grader-tier), `docs/ops/WRITING-AI-PROVIDERS.md`; the stale three-account Claude Max list in `AGENTS.md` corrected to two (the pool is primary + slot 2).

## Active checkpoint - Placement test: second closure pass, content packs / retest forms / accent audio (2026-10-21)

- Owner order "IMPLEMENT 100% - LEAVE NOTHING BEHIND" on the same specification. Answer: addendum in `docs/PLACEMENT-CLOSURE-2026-10-20.md`; mechanism in `docs/PLACEMENT-NATIVE-ENGINE.md` 6B/6C. Method `2.1.0-beta`, the routing ruleset and all scoring unchanged; no AI provider is called.
- Content packs (`Data/Placement/packs/`, SHA-256 index, each validated whole, per-pack on/off on Admin > Placement): `ls-blueprint-1` (54 LS items), `rd-parallel-1` (14 texts / 28 items), `wrt-form-b` (second Writing set per route), `lsn-parallel-1` (14 Listening recordings / 28 items) and `spk-form-b` (second Speaking set per route), both serve once their heard prompts / recordings have an approved clip (one click: "Make and approve every clip").
- Retest: last 3 attempts / 180 days remembered, unseen then least-exposed items preferred, one Writing/Speaking set per attempt, same-stimulus mates only, exposure ledger rebuilt every 15 min (60-day window). Accent-variant studio (ElevenLabs, admin click only, a person must listen and approve). Speaking dead end fixed.
- Live at `f4827cd22` (Build images 39503520663, Deploy production 39504360112), `f632c1ef1` (39505440051 / 39506221644), `4651da908` (39510757607 / 39511386061) and `0df446162` (39511883359 / 39512521121) and `dd5756562` (39517800370 / 39518480778; one-click "Make and approve every clip" plus owner approval of the five packs); health ok, serving digests match. Not tested - owner QA. Beta only was turned OFF and the one-click clip run completed in the admin on 2026-10-21 (38 clips approved, 19 British + 19 American). Owner steps left: Gemini rater key, real-device UAT.

## Active checkpoint - Candidate access confirmation + multi-package dashboard (2026-10-21)

- Owner brief "Candidate Access Confirmation & Multi-Package Dashboard" (20 Oct 2026). Every activation path (auto payment, approval, Mark Fulfilled, manual/Quick Grant, add-ons, restores, future start) writes an outbox row in the grant's own transaction via an EF SaveChanges interceptor; a worker delivers one branded email + a bell entry per item after commit.
- Learner: one-time server-acknowledged dashboard popup, live toast + query invalidation, "My Active Courses & Packages" under the Primary strip (`GET /v1/me/active-access`). Admin: Notices > Access tab with delivery status and safe resend.
- Migration `20270215090000_AddLearnerAccessActivations` (one new table, no backfill). Reference and owner QA script: `docs/CANDIDATE-ACCESS-CONFIRMATION.md`. Not tested - owner QA.

## Active checkpoint - Placement test: closure specification applied (2026-10-20)

- Owner order: implement the 17-page "Complete User Journey & Functional Specification" (19 Oct 2026) 100 percent. Answer: `docs/PLACEMENT-CLOSURE-2026-10-20.md` (PASS/FAIL by section, issues fixed, retention, cost, deferred calibration list).
- Engine: assessment method `2.1.0-beta` (six traits per productive skill, the owner's sub-skill taxonomy, routing ruleset unchanged); results versioned and a finished result frozen; server-anchored Writing clock + draft restore; idempotent module start; rating sweep; honest-evidence fixes; history compares only comparable attempts; claims scanner extended.
- Ops/privacy: Admin > Placement operations report + six launch alerts in the alert center, browser telemetry, `Placement.RetentionDays` runtime setting (migration `20270213090000`), review queue resolves, audited staff actions, account deletion erases placement data. Candidate UI (attribution, resume, readiness, Reading split view, plays-left, assessing copy, slow-request states, a11y) and admin UI (operations card, inventory flags, Placement settings section).
- Live at `c427923f0` (Build images 39349505192, Deploy production 39350091544, green slot, readiness migrations ok; new routes answer 401 without a session); follow-up `acd185667` (critical alerts pushed to admins via `PlacementAlertWorker`, Speaking audio minutes on the cost card; Build images 39360490727, Deploy production 39361127596, blue slot). The first push `006271334` failed only the script-parse step because of another session's `grader-calibration.mjs` (fixed in `66c3c0de9`). Not tested - owner QA: real-device UAT (checklist sections 1-14A) is the owner's.
- Owner steps: Gemini key + price on the `gemini-pronunciation-audio` row; keep `Beta only` ON until UAT passes; read median/p95 and cost per attempt on the Operations card after real traffic.

## Active checkpoint - Placement test: GEPA engine merged into the API, journey closed (2026-10-20)

- Owner order: merge GEPA into this project and finish the 19 Oct 2026 closure brief. The standalone engine (gepa.polytronx.com, Rust) answered 502, so the test could not run in production at all.
- Native C# engine under `Services/Placement/Engine/` (adaptive locator + confirmation blocks, scoring, claims scanner, audio probe, pilot bank + audio in `Data/Placement`, sessions in `PlacementEngineSessions` via migration `20270212090000`). No service token, no second repo. Journey: goal (guidance only), readiness check, tutorial, Save & Exit, two server-counted Speaking attempts, three Writing tasks, sub-skills + action plan, history with change since previous.
- Automated rating on the direct AI path (`placement.speaking.rate`, `placement.writing.rate`); no configured rater = `pending_review`, never a simulated score. Owner step: key on the `gemini-pronunciation-audio` row. Admin > Placement has an on-demand self-check.
- Live at `c80f6953e` (Build images 39316388942, Deploy production 39317381539, blue slot, readiness migrations ok). Reference: `docs/PLACEMENT-NATIVE-ENGINE.md`. Not tested - owner QA.
- Follow-up shipped: the inert GEPA deploy wiring (env entries, API-slot `platform` network, env validation, network creation) removed at `72811f16e` (Build images 39339118910, Deploy production 39339509988, green slot, readiness ok).

## Active checkpoint - Ultimate OET Course implemented, seeded hidden (2026-10-15)

- Owner brief "Ultimate OET Course Premium Package" (15 Oct 2026): four plans `ultimate-medicine|nursing|physiotherapy|allied-health`, GBP 220 once, 12 calendar months, `full_course` category, 3 personal Writing reviews + 1 private Speaking session as the normal counters, TutorBook bundled, no gifted credits. Code `0937914de`; docs/go-live/UAT in `docs/ULTIMATE-OET-COURSE.md`.
- Unlimited L/R/W/S is a plan property (`UltimateCoursePolicy`, `AiPackageCreditService.HasActiveUltimateAsync`): no debit, no quota, revokes with the subscription. The 12 months are the ONE exception to the 180-day automatic-access ceiling (by plan code). Priority = the Writing priority lane. Admin AI analytics splits per-candidate API vs subscription-funded cost.
- Rows are inserted HIDDEN (`IsVisible = false`) by migration `20270202090000_SeedUltimateOetCourse`: the brief forbids publishing before the owner's UAT. Going live = visible + Active per plan in Admin > Billing > Pricing. Not tested - owner QA.

## Active checkpoint - Ship visibility fix CLOSED (2026-10-15)

- `5e7c9d149`: the repo stayed PUBLIC after ships because the dead holder `DESKTOP-ISMR85K#5232` blocked the close and an injected non-admin `GH_TOKEN` made the flip fail silently with HTTP 404.
- `maybeFlipPrivate()` now re-reads the visibility and prints `SHIP_VISIBILITY_FLIP_FAILED` with an admin-login hint and recovery steps (non-zero exit) instead of claiming success; `acquireLease()` prunes only dead same-host `host#pid` holders (`SHIP_REMOTE_HOLDER_PRUNED`) and never touches other hosts, `agent-console:*` entries or odd shapes.
- Shipped live: `pnpm run ship` ended `SHIP_VISIBILITY_PRIVATE`; repo PRIVATE, `PUBLIC_WINDOW_HOLDERS` `[]`, `--may-flip-private` exit 0. Watcher ended `SHIP-WATCH_NOTHING_TO_DEPLOY RELEASE_NO_DEPLOYMENT_INPUTS` — the diff touched no build input, so no image was rebuilt and production is unchanged.
- Also removed the five stale "tests" lines from the always-on instructions (AGENTS.md, .github/copilot-instructions.md, agentic-workflow.instructions.md) and rewrote six local gitignored `.claude/commands` files. Not tested - owner QA.

## Active checkpoint - SAMI completion plan P01-P06 COMPLETE (2026-10-13)

- Plan of record: `docs/ai-learning-companion/REMAINING-WORK-AUDIT-AND-COMPLETION-PLAN-2026-10-12.md` (P01-P13). Executing in plan order.
- P01-P04 COMPLETE (see SAMI-RUN-STATE.md slice table; migrations 20270123090000..20270124110000).
- P05 COMPLETE: indexer slice `57c197a91` (Deploy production 38283910366) — CompanionPaperIndexer from the extraction cache, candidate-facing roles only, answer keys never indexed, lands as PendingApproval so the proposals pipeline IS the governance pipeline (pending queue + /sources/{key}/approve with recorded reason); inventory slice `dc90c6674` (Deploy production 38299977516) — GET /ops/paper-inventory reconciles eligible/by-role/cached/indexed-by-state from the ONE shared IngestableRoleSet.
- P06a `f5e5e309e` live (Deploy production 38302870546, migration 20270125090000): F-051 ExaminerMode + F-053 MethodologyEmphasis preference modes with boundaries in the prompt (never award marks; workshops excluded regardless); F-095 bounded SelectionText/Anchor in the envelope, clamped server-side, data-not-instructions.
- P06b `ed160ee89` live (Deploy production 38307429332): F-096 server-verified Speaking context (ownership-filtered, permitted fields only), F-068 per-part Reading accuracy + distractor susceptibility, F-069 per-part Listening coaching (accent declared unmeasured), server exam-mode refusal in the fingerprint tool.
- P07 first slice `061cbf1d9` live (Deploy production 38315839945): CompanionEvidenceProjection = ONE source behind handoff summary + tutor brief (score trend, evidenced errors, recommended focus); companion_set_reminder (LearnerCompanionReminder event, thread:turn dedup ref); companion_report_answer (support-handoff workflow, idempotent per learner+question+open).
- Register after P07 slice: 119 EXISTS / 33 PARTIAL / 21 MISSING / 11 DEFERRED = 184 (F-105/F-108/F-109 → EXISTS). Remaining P07: tutor notes provenance, adherence/open-question tracking. NEXT: P08 (eligible upgrade + checkout return), then P09-P13. All behavioural changes not tested — owner QA.

## Active checkpoint - Direct OpenCode gateway (2026-10-08)

- Compatibility release 8956f7f489 live: Build images 37678854057; Deploy production 37679851932; exact serving web/API SHA and images verified.
- AddAssistantProviderState migration applied. Private readiness returns HTTP 200 with shared DeepSeek v4.1 Flash/max; use API router service alias learner-api (container alias oet-api fails host filtering).
- Console native inference/runtime/SDK and credential controls replaced with guarded direct transport, root-only encrypted reasoning state and bounded legacy continuation. Replacement application live at 4669e7d5c (build 37684748782, deploy 37685674010); console live at a80ae47ac (37686649325).
- All functional acceptance remains **not tested—owner QA**; scenario matrix: docs/ops/DIRECT-OPENCODE-GATEWAY.md. Final build skips both legacy regression jobs; no functional QA run.
## Active checkpoint - Writing-AI urgent production patch (2026-10-07) — CLOSED, all acceptance checks live-proven

- P0 RESOLVED: the codex sidecar's ChatGPT workspace was out of credits (every gpt-6.1-sol call 502'd; the owner's 2 letters had burned retries into failed/grading_delayed with grades intact). Owner topped up; the 2 letters requeued via DB → both graded → released instantly (allowlisted exemption) — visible on their accounts now.
- GPT-6.1 Sol reviewer SUCCESS proven live (run 37570275041, zero problems): fresh submission → writing-claude-sub grade (Success, single call, no dup charge) → writing-codex-sub/gpt-6.1-sol review **Success** → review accepted/stored → released at the exact server instant. Acceptance #1 server-side + #3 + #4 all evidenced.
- 15-minute release acceptance PASSED twice live (runs 37547511993 and 37570275041): 14:59 at submit → falls across reload and close+75 s reopen → auto-release exactly at the server instant → results open untouched.
- ALL 8 photo-scanned/raster Writing stimuli REPLACED and live-verified: Adam White (swap 37549715914) + Erika Stone, Jonathon Apple, Sarah Day, Robert Smithson, James Andresen, Roger Stanton, Trevor Evans (swap 37576079008 — 7 uploads, pointer moved, read-back + publishReady gates passed). Each rebuild = human-verified per-line transcript (scripts/materials/retype-transcripts/) drawn as real text; full 14-page visual pass done; DB reclassification confirms all 8 live assets are vector (0 images, embedded fonts).
- Phone clarity acceptance PASSED (run 37576351413, zero problems): the Nursing Free Sample renders sharp on an iPhone-14 viewport through the real learner path; zoom re-rasterises from text (no raster to blur). Screenshots + facts in the run artifact.
- 217 other stimuli: 136 vector + 81 crisp digital rasters all PASS legibility (sampled visually across all 5 professions + OCR-confidence ranking). QA tooling parked in .github/manual-workflows/ (writing-release-qa.yml, sample-clarity-qa.yml; dispatch recipe in the README there). Repo to be flipped PRIVATE now that the Actions wave is done.

## Active checkpoint - Writing AI-Final handoff (2026-10-06)

- Owner handoff implemented in one change set: candidate Writing shows no internal ids, no Revise & Resubmit, "Criteria score N/38", advisory never scores or ranks, Top Priorities distinct and impact-ordered.
- Secondary reviewer (Codex gpt-6.1-sol, feature code writing.grade.review) runs before publication; deterministic applier, soft uncapped 400+ verification; mode from FeatureFlags writing_ai_reviewer_shadow / writing_ai_reviewer and the writing-codex-sub row; Enforce holds on outage.
- 15-minute release window derived from SubmittedAt at read time (no schema change); five owner accounts exempt from the delay and from copy/paste; countdown is server-anchored.
- Hashed regression inputs, ValidatorVersion and the Model Answer lane untouched. Nothing compiled or tested locally: first compile is Build images, then owner QA (Medicine C/C+/B sweep, shadow reviewer first).

## Active checkpoint - Package sync, linked pricing, mobile multiline fix, website Login CTA (2026-10-06)

- Owner spec 06 Oct 2026. Root causes: overlay merge applied only `featured`; the whole-blob presentation PUT let the Storefront and Packages editors wipe each other; one-per-line textareas re-derived their value from a trimmed array (Enter/space lost on desktop too); the website CTA lived only in the hamburger / >=1500px nav.
- Master = `CatalogPresentationJson.websitePackages` keyed by plan code (static TS copy = factory default); Name/Description/bullets mirror onto BillingPlan/BillingAddOn/ContentPackage without a new version; price/currency/interval/status edit the same row (one version). Section-scoped PUTs with hash revisions (409 on stale), audit, no-store, public prune. Supersedes the 14 Aug "never overlay" rule.
- No schema/migration. Reviewed twice by independent static reviewers; not compiled or run locally (owner directive 2026-10-06) - compilation happens in Build images, everything else is owner QA.
- Website CTA + `oet_signed_in` hint cookie: Website branch `feat/website-login-cta` (root HTML via that repo's CI); VPS deploy needs the owner's go-ahead.

## Previous checkpoint - Compulsory accelerated release enforcement (2026-10-04)

- Owner requires every contributor/agent to retain the live510.240s architecture and explicitly authorizes scoped commit/main push/deploy; no duration guarantee or weakened gates.
- Live Jev approved guard/lifecycle/inheritance/console corrections (all p/confidence/margin1); Claude/Gemini imports and contributor/Copilot guidance inherit one baseline. Console engines remain isolated agent-branch/PR-only.
- Guarded controls reject completion/visibility/workflow bypasses, missing checkers and unknown native data; scoped mutations protect proven reuse/cache/SQL/Writing/runtime contracts. Console expiry retries safely, never force-private over holders/runs.
- Exclusive local locks/atomic state and the existing native workstation/console holder channel prevent missing-shaped state or one-way lease coverage; variable writes are not claimed as a global mutex. Additional live Jev approved both corrections; runnable boundary checks remain Actions-only.
- Native full e748QA37180577741 finished cancelled, not green; focused67/67 and actual production37180764537 proof are unchanged. Preserve the additional Writing/retired-worktree checkpoints.
- Privacy: native May25907015352 and its check-suite remain queued/zero jobs/checks, no pending-deployment approval; age exceeds GitHub30-day rerun limit. Exact deletion request unavailable, no grant; no history exclusion or bypass.
- First441 build37193948006 failed69/70 only on native PowerShell presentation; approved stdlib-only correction327 passed70/70 at37194323785. Deploy37194396337 public/physical blue proof284.177s (4m44.18, four unchanged proven digest reuses). AX37193948034 native matrices and441/327 frontend QA green; backend skipped.
- Console469 tests/images green, but six idle checks and final11:22:41Z remainoldc81/2 active. Restart approval unavailable, no grant. Refined live protected_pending boundary validated1 after uncertain preference paused. Main9e2 QA37197421291 frontend/placement/gate passed, backend skipped; real evidence recorded, console/private gates still BLOCKED.
- Owner issued the fresh specific grant for exactly the two blocked gates (2026-10-04 ~11:45Z): interrupt the two active console owner turns and apply the console update, and delete the stale May record for privacy restoration.
- Exact deletion executed with the verified owner credential: DELETE actions/runs/25907015352 returned HTTP 204 and native GET now 404; the phantom queued record left the Actions queue.
- Console apply=true dispatch 37199930253 passed all eight jobs; runtime recreated on exact main fde751378e3e39aeaa861560c5be6c807d09890e images with /healthz ok/activeTurns 0/draining false and the update-pending marker cleared; interrupted turns remain resumable.
- Privacy restoration goes through the guarded ship close only: flip private when no holder and no queued/in-progress run remains (unrelated Writing Rev8 37199702750 was in flight during the round, not owned by it).

## Previous checkpoint - Verified API correction and measured deployment closeout (2026-10-04)

- E7485ce2f is actually live in green: build37180577765 passed38 protocol/original-byte checks; production37180764537 verified/applied same-publish SQL and exact physical/public serving.
- Inclusive push-to-verified-live510.240s; driver460.272s, image pull22.908s, initial readiness68.965s, recheck13.755s and router cutover7.464s. Five-minute target remains unmet under approved free-runner scope.
- One forced QA 37177363819 passed frontend, all six default backend builds and shards 1/2/3/5/6; only shard4/dependent gate failed.
- Raw397/public400 regression repaired in one source using selected persisted tuple scores; readiness/holds preserved and assertions unchanged. Native37180640839 TRX executed/passed67/67, zero skipped, including exact regression/hold/classic/clean cases.
- Whole-solution compile111372344831/frontend111372344713 green; scoped Vitest12 cases in report-view file only. Manual lane regenerates canonical rulebooks, not a substitute for actual production-byte proof.
- Source owner independently confirmed/released correction. Live validated Jev p/confidence1 selected truthful best-effort closeout, not speculative startup rewrites or weakened gates.
- FullQA37180577741 later ended cancelled (recorded above), not whole-suite green. PUBLIC restoration is blocked by empty May25907015352 lacking specific deletion approval; native guard/lease never bypassed.

## Previous checkpoint - Deployment acceleration, measured free-runner target misses (2026-10-04)

- Wrote immutable component reuse, same-publish SQL/Writing references, persisted caches, lean contexts and health/config-aware service reuse; bound paired router recovery/serving identity remain enforced.
- Added inclusive ship timing, actual-promotion/no-op proof and offline provenance/driver/watcher/registry regressions.
- Existing owner authentication is verified process-scoped; shared CLI defaults/credentials remain unchanged.
- SHA 66458ca821: Build images 37170176749 passed 31 protocol checks and 26 real Writing tests; production 37170535406 served exact images in green.
- Inclusive push-to-verified-live was 744.784 seconds, not 300; cold build-only benchmark 37170735127 passed in about 322 seconds without promotion.
- Follow-up f13b93bd4: build 37172887015 passed 37 protocol tests, native cache persistence and complete runtime bytes; deploy 37173143817 served blue at 569.457 seconds inclusive (driver 543.109).
- AX 37174084749 passed actual-source cases on native Windows 5.1/Linux 7.6.6; forced-Writing benchmark 37173946904 passed 3/666 evaluated sources and 26 tests in 310 seconds build-only.
- Genuine changed-web/reused-API e96: build 37174218390 passed, deploy 37174402463 verified green at 582.880 seconds inclusive (driver 528.521); Next compile 5.7s, image pull 91.524s, native readiness 94.649s.
- Corrected web-layer release 0689edfd0: build 37176154885 passed 38 tests and actual byte/owner assertions; deploy 37176403559 verified blue at 529.552s inclusive (driver 491.713s). Cold Next 89s, pull 54.659s, reused-API readiness 14.482s.
- Frontend QA 37176154904 passed; preserved backend correction evidence is now recorded above. Target unmet and full cold/Writing-live unmeasured; private restoration faces the inconsistent empty May queue.

## Previous checkpoint - Writing journey repairs (2026-10-03)

- Fixed canon detail links and E2E session recovery through inert `/api/health` before fresh auth hydration; application auth remains unchanged.
- Completed the isolated demo's existing authored case notes, finite expiring three-credit Writing package and published mock; first-creation guards prevent replenishment or real-user backfills.
- Strict browser run `37084164663`, job `111090886562`, at `b17603b10`: nine passed (auth setup plus all six Writing journeys), zero skips/retries; drills cover selection/feedback/reset and mocks require a real locked-reading start.
- Scoped Writing/critical-flow backend, whole-solution compile, canonical rulebooks and frontend checks passed in `37084166890` at the same code SHA.
- CountUp exposed an intermediate score to the live check; exact-text waiting alone fixed it. Final code `fbcc5943236dc69a7f6f61eb768dcf74dce33e63` deployed successfully in `37087118739`, job `111102432795`; exact web/API images are healthy and all three public health endpoints return 200.
- Final post-deploy read-only browser `37088569322`, job `111103802960`: normal sign-in, grading-to-results redirect, six criteria, same saved grade/report on desktop and mobile refresh, zero Writing mutations.
- Removed both owned temporary learner secrets and verified their names absent; unrelated credentials and the other session's goal/tasks remain untouched.
- No further assessment, paid call, provider forcing or production data mutation; original submission untouched and current Max-always-on policy preserved.

## Previous checkpoint — AX: externalized agent working memory (2026-10-01)

- `.github/agent-state.local.md` was named as the current-task handoff in 21 files but did not
  exist and is gitignored, so every "read the handoff" gate pointed at nothing.
- Replaced with a tracked `SESSION_STATE.md` ledger + `TASKS.json` queue + machine-written
  `VERIFICATION.md` evidence index, driven by `scripts/agent/state.mjs` (`pnpm run ax:*`).
  The old path is now the gitignored raw evidence journal.
- `pnpm run ax:check` fails a `PASS` gate with no run id, workflow file or `local:<command>`,
  so a gate can no longer be ticked without evidence.
- Retired the stale local-Docker validation rule from the `.github/agents/**` and
  `.codex/skills/**` surfaces; they now point at the single Actions-only ladder instead of
  restating it, which removes the drift class.
- `PROGRESS.md` compacted; the retrospective checkpoints moved verbatim to
  `docs/PROGRESS-ARCHIVE-2026.md`.

## Previous checkpoint — Writing grading failure recovery

- Fixed misleading exemplar progress and failure visibility without refresh; focused UI/backend Actions checks passed.
- Diagnosed Codex HTTP 404: seeded root BaseUrl posts `/chat/completions`, while the sidecar accepted only `/v1/chat/completions`. The shared handler accepts both routes; red/green protocol evidence is in runs `36785645083` / `36785869736`.
- Fixed the large-prompt Codex argv transport with the existing stdin path; offline red/green runs `36814911854` / `36815163321`, including actual-image CLI checks with no network or inference. Sidecars at `2be1986a5385b83c4702e1869e5d1811c9ace5c1` are Healthy; credential volumes preserved.
- Preserved concurrent Speaking PR #305. Main deploy `36824151971` succeeded at `ed834765d4c6548e778f3cc52ad3a50503800e35` with exact web/API image tags and public health gates.
- Real Codex-only recovery passed in `36825878639`, job `110251344304`: same QA submission `8af5d137-6f43-4e28-b278-af936d6bf165`, saved grade `b9cd9019-e6e3-43f7-a34f-0009fd6bea62`, visible six-criterion report `4e1b550c-1e1d-41f3-bb00-122a1226d4e2`. Already-graded retry reused the grade with no new provider call; prior `auto` mode restored. Scoped frontend/backend/compile/canonical gates passed.
- User authorized one subscription-only QA assessment and incident-specific Jev waiver; paid Writing APIs remain forbidden. Original user submission untouched.

## Older checkpoints

Verbatim, newest first: `docs/PROGRESS-ARCHIVE-2026.md`
(UBAG provider board → FINAL Speaking brief → AI Packages conformance → Master Catalogue wave 1 →
Antigravity integration → Firebase OTP → answer-key reports → Atlas/Reading waves → billing checkout
→ AI packages → the 2026 PR-#38 portfolio work).
Older still: `git log -- PROGRESS.md`.

## Next-Step Protocol For New Agent Runs

1. Read `AGENTS.md`, `.github/copilot-instructions.md`, `SESSION_STATE.md`, `TASKS.json`, this file, and the domain doc for the surface you touch.
2. Non-trivial work: `pnpm run ax:status`, then continue from `SESSION_STATE.md` when its Goal matches the newest request; otherwise re-goal it with `pnpm run ax:init`.
3. Pick work with `pnpm run ax:next`.
4. Compute (build / test / lint / typecheck) runs on GitHub Actions only. `pnpm run ship:gate` and `pnpm run ax:check` are the only local checks — see `.github/instructions/validation.instructions.md`.
5. Production deploy uses GitHub Actions + GHCR images; never build on the VPS.
6. After this SHA's deploy is green: `pnpm run ax:record`, then `pnpm run ax:verify`, then update `SESSION_STATE.md` with validation, blockers and the next concrete step.

## Active Risks

- `SESSION_STATE.md` and `TASKS.json` are tracked and rewritten per task, so two parallel agent sessions can conflict. Take the newer `Updated:` block wholesale rather than hand-merging; `PROGRESS.md` remains the merge-safe durable ledger.
- State enforcement is warn-only inside `ship:gate` by design, so a session can still push a stale ledger. `pnpm run ax:verify` is what makes a false evidence claim detectable after the fact.
- Never stage unrelated untracked paths; `git add` explicit paths only.

- 2026-10-08 learner-personal-assistant: restricted learner discovery/selection/inference to direct DeepSeek v4.1 Flash, removed learner provider selector and branded OET Personal Ai Assistant. Fixed recorder ResourceId overflow confirmed in production logs (SQLSTATE 22001); retained learner-safe tool allowlist and added OET-study scope. Deployment pending; functional QA not tested—owner QA.

- learner-personal-assistant deployed: f7ae11a35d5cfebf18f46313ae8c21cd025f9166; build 37692008180 and deploy 37692695925 successful. Exact blue serving image/headers verified; web/API health green. Functional acceptance not tested—owner QA.

- 2026-10-08 staff-chatbot-access: all admin accounts already have the chatbot; enabled expert launcher and direct gateway catalogue/selection/inference for all experts. Role-specific tools retained. Owner-console privilege expansion awaiting clarification. Deployment pending; functional QA not tested—owner QA.

- staff-chatbot-access live: 3b17f4f7bf7241f99e290a40c0867d1a20034224; build 37694493229 and deploy 37695201719 successful. Green serving images and release headers verified. All admin/expert dashboard chatbot roles allowed; separate owner console privileges unchanged pending clarification. Functional acceptance not tested—owner QA.

- 2026-10-08 admin-chat-long-tasks: production admin hub poll/negotiate HTTP429 traced to shared 30/min HubConnect. Separate assistant transport bucket, stable token-refresh connection, scoped events, single-turn guard, durable tool progress and interrupted-history normalization implemented. Compilation/deployment pending; functional QA not tested—owner QA.

- admin-chat-long-tasks live: c47c016a9945061af309ab6875068a7b490ced90; build 37697195438 and deploy 37697783219 success. Blue serving-image proof and web/API HTTP200 verified. Functional acceptance not tested-owner QA. Separate Speaking CI 37697195500 reports model drift; this release changes no model/migration.

- 2026-10-08 admin-task-auto-continuation: exact ten-step cutoff traced to runtime iteration exhaustion. Admin turns now continue within a separate 30-minute/1000-round budget, followed by a tool-free results summary. Bounded context with original task/progress preserves stored tool history. Compilation/deployment pending; functional QA not tested-owner QA.

- admin-task-auto-continuation checkpoint: fix committed 65742ee15, preserved by current HEAD709e7ddc0. Shipping blocked by verified live shared owner pid28032; preceding deployment37699935412 is green but its watcher retains lock. No bypass used. New fix compilation/deployment pending.

- admin-task-auto-continuation LIVE: 0482ca9bfe86ee57dbe5c97a2e1bb0bee5ef73d8 blue contains the fix65742ee15 and all release changesfc9bd8268. Build37703188463 / Deploy37703776299 success; exact serving-image proof and web/API HTTP200 verified. Functional QA not tested-owner QA. Watcher now rechecks delayed proof, follows cancelled-run replacements and waits for active candidates before reporting old failures.

- 2026-10-11 UBAG admin integration: production selection of ChatGPT Sol silently served Anthropic because UBAG was excluded from the assistant chain. Retain explicit UBAG selection; bounded external-tool JSON bridge sends declared schemas, preserves history and passes validated requests to existing AiToolInvoker authorization/argument/approval guards. Reject malformed/unknown/multi-call envelopes; do not automatically replay browser calls. Only three production-canary-verified chat IDs remain in assistant and UBAG-board choices; provider credentials/activation gate offers and saves. Mock connection default replaced by real DuckAI model. Synthetic protocol calls passed for DeepSeek (1069), ChatGPT (1070), DuckAI (1071). Gemini's submitted job1065 failed and remains excluded without replay. Deployment and actual signed-in admin tool-loop acceptance pending. Unrelated SESSION_STATE/VERIFICATION and private tool directories preserved.

- 2026-10-11 first UBAG integration release LIVE: bde333655ecbc45239a78f3aa85345471b7424f4; Build images38136489416 and Deploy38136795270 passed, blue serves API91af2737/web1ea4263d; public health200. Clean CI TypeScript/lint/compilation passed; local tsc failed on stale .next generated references and missing local dependencies. Actual admin acceptance is running. Owner correction now requires ChatGPT GPT-6: live menu verified, production synthetic job1072 completed with the exact model and valid external-tool JSON. Catalog/default6 update migrates ChatGPT thread/route preferences without rewriting historical message provenance. Preserve audio transcription's existing whisper compatibility alias outside chat model lists. Obsolete effort control is removed in UBAG; no Power/Medium guarantee. Corrected release pending.

### 2026-10-11 — Admin acceptance follow-up
- GPT-6 correction0f6cab15 is serving green; Build38137571149 and Deploy38137914045 passed with exact serving-image/health proof. DuckAI full loop failed extraction1075 and fresh model configuration1076; remove it from selectable catalogs and upgrade its provider default to GPT-6. Historical conversations remain intact; a removed saved override requires choosing a current model.
- QueryDatabaseTool now accepts exactly one trailing semicolon before existing multiple-statement/forbidden-keyword/read-only transaction guards. The earlier valid SELECT marker was incorrectly denied; chained statements remain rejected. Actual GPT-6 and DeepSeek tool-loop acceptance is in progress.

- Release observer repair: the local PowerShell RTK profile wrapper injected warnings into machine-readable GitHub JSON, preventing ship-watch from observing valid build progress. Launch the watcher with -NoProfile; the release/visibility/serving-image gates remain intact. No deployment lock is force-released.

### 2026-10-11 — Honest admin source retrieval
- Production logs confirm no semantic embedding credential is configured. Codebase retrieval previously ranked deterministic hash vectors as semantic similarity. Add a dedicated semantic-query path that returns unavailable for missing credentials and UBAG hash embeddings; actual embedding API failures fall back to keyword search. Physical AI-call accounting is preserved. Existing index/storage APIs and unrelated companion consumers are unchanged. Semantic provider configuration and reindexing remain a separate operational gate; keyword/source tools are the supported current path.

### 2026-10-11 — Final signed-in UBAG admin acceptance
- Releaseb16f3c062c563ae08d304667d9bd7e6f03ea1018 live on blue: Build38138773010 and Deploy38139115427 passed, exact web/API serving images and public health200 verified by ship. Shared deployment queue made push-to-live671.9s; no performance target claim.
- DeepSeek1079/1080 and ChatGPT1081/1082 completed full real admin tool loops using fresh synthetic SELECT markers. Both emitted one query_database call with a trailing semicolon; both tool audits succeeded and both final answers reported the actual result. Four AiUsageRecords identify ProviderId=ubag (provider code, not provider-row GUID) with the intended model, Outcome0. ChatGPT jobs persist provider_config.model=GPT-6 and final assistant message Model=chatgpt_web|GPT-6. No silent fallback. Gateway queue/in-flight0.
- Dropdown and provider default now expose only the accepted UBAG choices GPT-6 and DeepSeek; stale/mock/settings-only models, Gemini and DuckAI are absent. Non-UBAG provider catalogs remain intact. Width320/375/414/768 checks show model control and no horizontal overflow. Screenshot saved locally with GPT-6 selected and final marker visible.
- No semantic embedding credential is configured. Keyword source retrieval returned2 matches for UbagProviderSeeder across over97,000 indexed chunks; semantic ranking from hash vectors is disabled. Configure a semantic embedding provider and reindex before claiming semantic retrieval.
- Helper transport/remote profiles and acceptance remain blocked as recorded in UBAG ledger; dispatchOFF. This verifies the primary admin integration, not every OET feature or remote helper/voice path. Keep earlier restricted history-reset snapshot and all post-cutoff jobs.

### 2026-10-11 — Friendly UBAG choices and Gemini High
- Display names are ChatGPT6 Sol, Gemini3.8 Flash High and Deepseek; canonical request/provenance IDs stay compatible. Admin chatbot/options and UBAG board labels share one display mapper. Group/provider display is UBAG. Existing layouts and learner branch preserved.
- Gemini accepted by fresh primary production marker1085 and external-tool protocol1086/1088; both model3.8 Flash and thinkingHigh are persisted. Add only the verified combined ID to the curated provider allowlist/board.
- Deepseek browser-prep failure1083 correlated with Chrome watchdog restart; UBAG now bounds attachment recovery by25s before submission. Fresh real OET tool loop1087/1089 and read-only query audit succeeded after repair. No failed/ambiguous prompt was replayed.
- Touched-file ESLint and label-helper TypeScript check passed. Full local tsc fails on stale generated route imports and missing unrelated Whop/LiveKit packages; no unrelated production diagnosis is inferred. Paired CI rollout and final signed-in Gemini acceptance pending.

### 2026-10-11 — Friendly-name/Gemini final production acceptance
- Source4eed53b93e8fb71eddcb899052162dab44f70c8d live green. Build38144412385 and Deploy38144746674 succeeded; physical serving images and public web/API ready/live200 passed. API340c46391acd5b44d69009cebcb5ca8c920d04f7d1c3ea70a4e23d7eb7af285c; web0a59e2104ac805ddd8aed2fe05ee5fdbf74ed4cf5edceed213cd7aa1ec421e4d. Push-to-verified-live589.3s; no target-performance claim.
- Actual admin Gemini1090/1091 completed with3.8 Flash+High undertenant_oet. Successfulquery_database audit13:56:10Z, two physical usage rows ubag/combined-model/Outcome0, final assistant persistedgemini_web|3.8 Flash High and visiblemarkerOET_GEMINI38_HIGH_LIVE_OK. Deepseek1087/1089 completed after browser-attach repair and successfulaudit13:42:40Z. GPT-6 earlier full acceptance preserved.
- Live UBAG picker now shows ChatGPT6 Sol, Gemini3.8 Flash High and Deepseek. ModelIDs staycanonical; no native Sol/power-mode claim beyond owner display label. Allfourmobile widths320/375/414/768 show no horizontaloverflow. New proof screenshot saved locally. Learner UI untouched; otherprovidercatalogs preserved.
- UBAG gatewaye1adf8b healthy with exactly3 curated models; CI38144388500 and Gateway38144388524 passed. Priorhelper transport/remote-profile gates remain open, dispatchOFF. No additional historical reset or ambiguousjob replay. Documentation checkpoint only; unrelatedstatefiles excluded.

### 2026-10-11 — Current Claude API catalog and conversation effort
- Official Anthropic model/effort documentation now listsSonnet5.5,Haiku5.5,Opus5.5,Fable5.1 and five levels(low,medium,high,xhigh,max). Replace old staffcatalog with those nativeIDs and friendlylabels; oldknownthreadpreferences migrate while immutable messageprovenance remains intact. Active/key/allowlistchecks gate choices.
- Separate effort control uses atomic existingthreadModelOverride (`native|effort=level`); nativeID and validatedeffort become request.Model and ThinkingEffort at the gateway. Uses adaptive thinking and existing bounded tokenlimit; selected Claude cannot silently failover. Model default effortHigh(Sonnet/Fable) orMedium(Haiku/Opus) isexplicit.
- NativeAnthropic /models discovery previously sentBearer instead of x-api-key+anthropic-version; repair auth andnormalize/v1 path with URLguard. Configured credential remains encrypted, unchanged. Production model discovery and canaries pending rollout.
- Preserve signed native responseblocks in protected conversation-bound providerstate for toolcontinuations; metadata never enters public chat text. UI keepscurrentdesign andlearnerbranch unchanged. TargetedESLint,label-helpertsc,diffcheck passed; API compile runs inCI. No unrelateddirty state included.

### 2026-10-11 — Claude catalog release and provider editor correction

- Claude model/effort release `c82389b31a6ac9391ff7b0024599fc9e78376c4b` deployed through `pnpm run ship`; build 38151285692 and deployment 38151579269 succeeded. Public web and API readiness/liveness returned 200 with that exact SHA, green slot, and verified pinned image digests.
- Initial CI run caught a missing namespace import; corrected before production rollout. Actual chatbot canaries remain in progress.
- Live provider editor displayed stored numeric Anthropic dialect 1 as the first OpenAI option, and numeric categories excluded chat providers from capability selection. Normalize registry response enums at the client boundary for fetch/create/update; reject unknown values instead of guessing. Touched-file ESLint passed. No credential or provider configuration was changed.

### 2026-10-11 — Owner expands student chatbot models

- Explicit owner request enables the three curated UBAG models (ChatGPT 6 Sol, Gemini 3.8 Flash High, Deepseek) and Claude Haiku 5.5 with reasoning effort alongside GLM 5.3 Flash. GLM remains the learner default and current learner styling/Sami identity are retained; no paused redesign work.
- Reuse the shared credential/active/allowlist-gated catalog, filtering learner Claude to Haiku and learner Z.AI to Flash. Student thread PATCH and execution validate the learner allowlist, including validated Haiku effort suffixes. Remove the learner UBAG execution exclusion only for approved model IDs. Existing thread ownership, entitlement, tool grants and provider-specific handling remain intact.
- Expose existing model/effort controls in the learner panel; friendly GLM name added. Haiku effort choices are Default (Medium), Low, Medium, High, Extra High, Max and persist through the existing conversation preference. No schema migration or public endpoint added.
- Owner chose "Deploy now; I’ll verify the student chatbot myself." No automated student-chat QA or new test suites. Standard ship compilation, health and physical serving-image checks pending. Unrelated state files are excluded from the commit.
- Production release `86777be656c4c35b79793d78f55637feb51cbb3b` is live in blue. Build images 38154041773 and Deploy production 38154350470 succeeded. Public web, API ready and API live returned 200 with the exact release SHA; physical serving-image checks passed. Web digest `51043e9de1f9bfb9214adfc033d2954ca1933ce900ea595a96c563c3ea4f6ab1`; API digest `8cba5ac0ddbf00c44d6b29c937c51a9fc0b78ccee37cbf7e51b2a75ed42d1306`.
- Production registry inspection confirmed ubag, anthropic and z-ai active, credentialed, and allowlisting all requested model IDs; the active learner default remains z-ai / glm-5.3-flash. Credential values were neither printed nor modified. Student conversation responses and effort persistence are not tested — owner QA by explicit choice. No broad automated QA or learner redesign performed.

### 2026-10-11 — Student UBAG response waiting repair
- Owner-reported ChatGPT6Sol turn produced UBAG job1096; no readable answer, facade504 at240s, eventual post-submit terminal failure at393s. Browser restarted during job preparation; noOOM evidence. Subsequent owner turn1097 completed and persisted a Sami response. Do not replay submitted1096 or infer a permanent selector break.
- Preserve UBAG's allowlisted error tokens through the existing typed provider exception; classify facade/provider timeout separately. Learner/staff UBAG errors now explain unresolved processing/session failure and no automatic resubmission. Shared assistant waiting indicator displays elapsed time and a slow-model label after30s using current styles.
- Companion UBAG change shares one response deadline, detects closed browser sessions and records failed response timing/classification. No catalog/settings/user credentials changed.
- Standard ship compilation/health/physical serving-image proof pending; not tested - owner QA. No automated OET QA or paused learner redesign. Unrelated dirty session/verification files excluded.
- Production17bfa1450249598c294d5f75187683bcc41be4d0 serves blue. Build38156590190/Deploy38156947937 succeeded; public web/API-ready/API-live200 and exact serving-image proof passed. API651911fa31666117e9998cf81e6958b063c14836f49632c019f23db1d151e966; web5a655c69a4f2f74d8159027b6f22e6707c5a7f525ffa1f0ce85bbbb54d1b5897. Not tested - ownerQA. Fresh UBAG connectivity/protocol canary1098, using production OET credential, completed HTTP200 in28.9s with exact synthetic marker and GPT-6 settings. It does not substitute for full learner UI QA. Chrome exit cause/missing first provider answer remain unresolved external evidence; no universal reliability claim and no submitted-request replay.

### 2026-10-12 — Sami repeated conversation archiving repair
- Owner reported Failed to archive thread while deleting several Sami conversations. Production API logs show the exact DELETE /v1/ai-assistant/threads/{threadId} endpoint rejected by the rate limiter. Source confirms it inherited the group AiInteractive policy (six requests/minute), despite performing only database archiving. Other thread CRUD already overrides the group with ordinary CRUD policies.
- Set the shared DELETE endpoint to existing PerUserWrite. This applies to all authenticated callers/roles and separates archiving from model-call admission. Existing user ownership, soft archive behavior, repeat-request behavior and authorization remain intact. No UI redesign, no unrelated Writing/gateway changes.
- Not tested - owner QA. Standard ship compilation/deployment/serving proof pending.

- Production repair f9cf957472a435283d491f2718763deb75f71b8c deployed to green. Build images38181674062 and Deploy production38181915966 succeeded. Ship watcher verified public web/API-ready/API-live HTTP200, exact release headers and physical serving-image proof. API digest97f4e4795c129cad140ec81b436d5787a2ee3bfae58fcbfb2eb33e54c873caa4; reused web643e9ce6d7109137a7c0c95cf2dcb74c3823e8c6c7a42f1a05c56f9ea370f68e. Not tested - owner QA. Unrelated concurrent changes excluded from the repair commit.

### 2026-10-12 — Sami screenshot send/retry repair
- Owner screenshot shows the hook's attachment retry refusal. Correlated learner thread38ae5c3b02eb4b4c87831b476d0f27e4: the reported text was never stored. Proxy access logs show hub POST404 at23:01:49Z and23:02:30Z with reconnects around the production cutover. No UBAG jobs exist after22:45Z; preceding stored answers use GLM-5.3-Flash. This report failed before provider admission; no UBAG selector change is indicated.
- Input clears its attachment after handing it to the hook, but the hook kept only hadAttachments metadata and explicitly refused retries. Retain one bounded, account-scoped pending wire payload in memory, tied to its original thread/message ID/context. Manual Retry sends the same image(s)/attachment and same idempotency ID; image-only sends are retryable too. Never silently fall back to text. Clear on completion/recovery, account change, unmount or matching archive, and replace on the next send. No disk/localStorage retention and no automatic provider resubmission.
- Existing hub attachment validation, ownership and stored-answer/running-turn idempotency are retained. Previously discarded image bytes cannot be recovered; the old failed screenshot must be attached once again. Not tested - owner QA. Standard frontend image compilation and production serving proof pending.

- Repair efc8fdf19ff6ee295289ba6062c0ddbb43ba1e19 is serving production green. Build images38183371146 and Deploy production38183691705 succeeded. Ship verified web/API-ready/API-live HTTP200, exact release headers and physical serving images. Web digest855e4b3b50b5531d7c029d387b63a1f00556b739f00afc435b56c313dd7c6e5f; reused API f5f973c623f7daaeaba087528f92474d69cb283c5eba5c50a32d925a20446bb1. Not tested - owner QA. Refresh for the new client, then reattach the previously discarded screenshot once. Future explicit retries in the same tab retain the pending image.

### 2026-10-13 - Sami candidate query bank, verified navigation and multimodal accuracy
- Owner supplied the 200-question Candidate Query Bank. Built a global canonical intent registry (English/Arabic/mixed matcher), deterministic-first resolution through resource_id, entitlement gate and verified route, admin correction loop with telemetry and an on-demand self-check, learner Open buttons with Report wrong link, per-page OCR with provenance for scanned/mixed PDFs, voice confidence tags and high-impact fact confirmation. Root causes: Listening Recalls pointed at a non-existent route; OCR operation id overflowed varchar(64).
- Release c0ee1fc1050d4ab23f153822124cb56cbd99ab59 is live. Build images 38349658372 (attempt 2 after the known web-mounts cache OOM, all web-mounts caches deleted) and Deploy production 38350530561 succeeded; web, API ready, API live and route-manifest returned 200. Not tested - owner QA; self-check and manual UAT pending (docs/ai-learning-companion/SAMI-QUERY-BANK.md).

### 2026-10-13 - Sami hybrid intent matching, Tutor Book Recalls, Egyptian and Franco answers
- Owner chose a hybrid matcher: fixed vocabulary, remembered wording, multilingual embedding, Sami model classifier (closed list, rare), registry verification, unresolved. Every stage only picks an intent; entitlement and route verification are unchanged. Match method, score and cached flag are logged; learned wordings are promoted after three turns by two learners with no wrong-link report, and a report rejects them at once.
- Owner decisions applied: Reading, Writing and Speaking Recalls point to the purchasable Tutor Book of Recalls (only Listening has a Recalls page); fixed answers follow Modern Standard, Egyptian or Franco writing; OCR trade-off kept. Device-limit answer corrected to TrustedDeviceService. Finding recorded, not changed: the legacy embedding operation key overflows varchar(64).
- Release b93d23158d8b5389555f11d5daba45ba9a0a0d17 is live on the green slot. Build images 38449186313 and Deploy production 38449943663 succeeded; web, API ready and API live returned 200 and serving-image proof passed. Not tested - owner QA; semantic provider status to be read from the Matching tab.

### 2026-10-14 - Sami embedding repair, guaranteed could-not-verify answer, admin probe
- Owner approved: repair the companion embedding path (the legacy operation key overflowed varchar(64), so embeddings were hash vectors and vector retrieval ranked on noise), answer unsettled location questions in fixed wording after a server registry search, and add a Try a question admin probe. Vector search is now limited to chunks labelled with the semantic model; a bounded background pass re-embeds the rest; no hash vector is stored or compared.
- Live in release 7fe8f8adf8d75339b6dc7eddff4634b9a765a42a (contains 87003015c): Build images 38465949317 and Deploy production 38467116505 succeeded; web, API ready and API live 200, serving-image proof passed. All 74 registry routes exist in the live route manifest. Not tested - owner QA; read Matching > Knowledge index vectors to watch the re-embed.

### 2026-10-14 - Owner decisions, learner Google Calendar, Voyage voyage-4-large
- Owner answered the Sami decision pack (D-014): package-only, boundary confirmed, practice/review-only confidence, exam-eve equivalence, Google Calendar busy times only, pricebook as-is, 14-day window, named support owner. Register now 143 EXISTS / 38 DEFERRED_BY_SOURCE / 3 PARTIAL.
- F-117 shipped in `a639ec9cd` (Build images 38573884884, Deploy production 38574668072): learner Google Calendar via the tutor calendar's redirect URI, `calendar.freebusy` only, busy time shrinks study capacity. Not tested - owner QA.
- Voyage defaults to `voyage-4-large` (`c329a185f`); provider-save HTTP 400 fixed (`dcfac7a0d`); matcher index rebuilt and calibrated. Not tested - owner QA.

### 2026-10-14 - Forced re-embed for the other embedding stores
- Owner asked for the same repair on the remaining embedding callers. Codebase index, Writing scenario exemplars and live-class recording chunks now store only semantic vectors labelled `sem:{model}` (new `AiCodebaseChunks.EmbeddingModelId`); a bounded background pass plus a Re-embed now button on Matching re-embeds the rest, and the codebase retriever compares only current-model vectors.
- Release: `d1545916a` failed to compile (staging slip); fix `c50060c3f` is live: Build images 38479741717, Deploy production 38480311416, health and serving-image proof passed. Not tested - owner QA.

### 2026-10-14 - Agents consolidated to OET Orchestrator plus four specialists
- Owner asked for one orchestrator and a handful of agents, with the rest deleted. `.github/agents/` now holds OET Orchestrator (the only agent in the picker) and hidden OET Explorer, Planner, Implementer and Reviewer. None has a `tools` key, so each gets every tool.
- Deleted 4 repo agents, all 20 user-level agents (backup in the session folder), the `oet-security-reviewer` Codex skill and the `tdd` prompt. Nine prompts now run on OET Orchestrator, `plan` and `refactor` follow the no-tests contract, and `proxy.ts` is in the security and frontend applyTo lists.
- Open for the owner: the test lines in `.github/copilot-instructions.md` (Jev uncertain, left unchanged) and `.claude/commands/new-migration.md`, which targets nonexistent `OetWebApp.*` projects. Not tested - owner QA.

### 2026-10-15 - Live-run scoring report (owner presses Start)
- Owner decided to run the production live response run personally, so the remaining engineering was the report that scores a finished run. `scripts/ai-learning-companion/score_live_run.py` reads the admin page's Download JSON export and writes the §17.2 register plus a JSON summary; mechanical triage only, §17.1 status always left to the reviewer.
- Ten mechanical verdicts (PASS-M, FAIL-M, EXTRACTION-PASS/FAILED, NOT-RUNNABLE, REFUSED-REVIEW, UNVERIFIED-REVIEW, REVIEW, BLOCKED-ASSET, NO-WORDING); classifier-budget rows tagged MAY-DIFFER-FROM-PROD for re-run by intentId. Worked example under `docs/ai-learning-companion/uat/results/samples/` (synthetic, labelled) proves every branch; dry run only, no production live run executed.
- Docs: `SAMI-LIVE-RUN.md` §11 scoring recipe, `SAMI-RUN-STATE.md` slice record, handoff §8 points at the generator. Register unchanged: 146 EXISTS / 0 PARTIAL / 38 DEFERRED_BY_SOURCE = 184. Not tested - owner QA.
### 2026-10-16 - Ultimate profession mapping hardening (owner review items 1-6)
- Ultimate now inherits its Full Course's content: package content rules and strategy guides by plan (`UltimateCoursePolicy.IncludedFullCourseCodes`), Materials folders restricted to the Full Course plan, per-plan video/folder overrides copied by migration `20270205090000`.
- Private Speaking has separate Physiotherapy and Modified Allied Health tracks (form pre-selects the candidate's own profession; tutor sees the track; live-tutor exam draws that profession's cards, blank/Other uses the candidate's own profession). Sami asks to confirm a missing profession (`ProfessionConfirmed`); Writing coach no longer falls back to Medicine.
- New read-only admin report `/admin/ultimate-readiness` (PASS/WARN/FAIL per profession). Open: Modified Allied Health Writing rulebook has 210 rules, no allied-specific block and lacks the shared G-W/DH-W/OW/OWN-W/OA families (owner decision; nothing copied). Not tested - owner QA.

- 2026-10-16 follow-up: ported the 346 shared Writing rule families into `rulebooks/writing/other-allied-health` (518 rules, tables aligned, legacy R-block kept). Allied-specific block still owed by the owner. Not tested - owner QA.

- 2026-10-16 follow-up 2: Allied rulebook R01-R16 reconciled: 82 redundant/conflicting rules removed, R11.5 kept, 89 prose rules retained and classified (A53/B24/C5/D7, none re-severitied); final 436 rules, 0 check-id wirings. Not tested - owner QA.

- 2026-10-16 follow-up 3: applied the A/B/C/D classification to the Allied rulebook (7 D retired, 16 lowered to info, R15.7 scoped; 429 rules). Live readiness run: four professions PASS, Modified Allied Health FAILS on missing content (0 Writing tasks/pack/cards). Validator self-check 45/45. Not tested - owner QA.

- 2026-10-16 follow-up 4: Modified Allied Health treated as an umbrella: umbrella plans accept every allied profession at checkout/quote/admin grant (`AlliedUmbrellaPolicy`), Private Speaking has a track per allied profession, readiness reports an inventory row per allied profession. Not tested - owner QA.

### 2026-10-24 - Reading closure: PASS/FAIL for the owner's 24 Oct reply
- Report: `docs/READING-PASS-FAIL-2026-10-24.md` (snapshot 2026-10-23 22:28 UTC). 2,993 of 3,310 questions validated (90.4 %), 317 held, down from 2,951/359.
- The 213 missing-passage questions split: 7 part-files really need a replacement PDF (85 questions: Anna Hartford 2 Part A, Atlas 16/17/18 Parts B and C); 57 parts (128 questions) only need a page-level gap closed and no new file.
- 66 key conflicts listed with the approved answer, the second reading's choice and the quotation, plus `docs/reading-reports/reading-key-conflicts-2026-10-24.csv` for the tutor. No key changed.
- Three checker defects fixed (`forbidden_wording` matched the paper's own "extraction"/"garbled"; `evidence_garbled` counted "(e.g." and "SP-B"; `quote_not_in_source` refused a bullet list's one-word heading) plus contraction folding for "isn't"/"is not". Production: 11 held drafts validated in one batch four minutes after the deploy with no model call.
- Found and escalated (owner approval needed): 26 Nova questions store a truncated sentence instead of the answer key, so a correct short answer is marked wrong ("incomplete").
- Item 5: no paid API path exists for Reading background work (calls are pinned, so the platform-key Max retry cannot fire). The 75 % usage pause was inert because the sidecar reports no cap; two admin-owned Claude Max token estimates (5-hour, weekly; default 0 = off) now give it real numbers.
- Item 4: four real production attempts with the QA account (Atlas 10): A_ONLY 20, B_ONLY 6, C_ONLY 16, FULL 42 with a real scaled score; part-specific PDFs, scoped highlights and reasoning panels all verified; historical attempts re-checked. Mobile rendering not verified (no device/viewport here).
- Release `32f5794db`: Build images 40030863317, Deploy production 40031529172, LIVE_SHA_OK, 534 s. Not tested - owner QA.

### 2026-10-26 - Reading accuracy audit (Atlas 11-26)
- Report `docs/READING-ACCURACY-AUDIT-2026-10-26.md` plus five CSVs in `docs/reading-reports/`. All 672 questions of E2Language I-V, OET Online 1-6 and IRS 1-5 compared with the printed Jahshan key; every Part B/C question re-solved blind from the passage.
- Result: 590 confirmed, 24 where the printed key is wrong, **14 production keys wrong** (e.g. Atlas 19 Part C Q15 should be C; IRS 2 Part B Q3 stem is "fails to give"), 15 tutor, 18 retained with dissent, 11 source unreadable. Atlas 13 Q16 (B) retained, not confirmed.
- The "missing" Atlas 16/17/18 B/C and Anna Hartford 2 Part A passages exist as readable images in the Jahshan collection and `Anna Hartford.pdf`; OCR of 31 pages is the only step still needed for panels (not run, cap needs approval).
- No production write, no model or OCR spend. Corrections, Materials key-page sync and the governed re-mark (+14/-3 marks, 9 attempts) wait for owner approval. Not tested - owner QA.

### 2026-10-26 - Reading approved corrections applied
- Owner approved 8 high-confidence key corrections and 62 accepted alternatives (IRS 5 C18/C21/C22 and IRS 2 Q19 held). Applied through the admin API by workflow `reading-approved-corrections` (published papers are immutable: unpublish, save, republish per paper); 70 questions changed on 16 papers and read back.
- Governed re-mark: 6 jobs plus the variant re-mark, 10 attempts, +12 marks, none lost. Found and fixed a latent bug: the re-mark execute endpoint injected the unregistered concrete `ReadingGradingService` (always HTTP 400); now `IReadingGradingService` (`476950e3f`, live). Not tested - owner QA.
- Open: reasoning panels for the 70 changed questions regenerate on the worker's next pass; Materials key pages, tutor packet, OCR cap and Nova keys await the owner.

### 2026-10-26 - Jahshan key pages: preview built
- Owner approved the in-place corrected Reading Jahshan collection (plain regenerated key pages), preview first. Workflow `reading-jahshan-keys` mode=preview rebuilt the collection from the production keys: 554 pages kept, 32 key pages replaced, 10 untouched pages sampled render byte-identical, file 67.7 MB (was 122.6 MB; identical objects merged). Preview PDF: `docs/reading-reports/jahshan-key-pages-preview-2026-10-26.pdf`.
- Nothing changed in Materials yet; mode=apply swaps the Materials row in place (original asset kept) on the owner's go-ahead.

### 2026-10-26 - Jahshan key pages: swapped into Materials
- Corrected collection live in Materials (row `mfl_55bf...` -> asset `7525b77b...`, original kept). Fixed the Materials asset-swap 500 (EF re-inserted the asset). Panels for the 70 changed questions are regenerating (Validated 3,014). Open: tutor packet, held items, OCR cap, Nova keys, owner download check.

### 2026-12-01 - Listening Recalls: counts, duplicates, word lists
- Live `b96f2475b` (Build images 46497918591, Deploy production 46499839449). Filter numbers now come from the list request (2026 Symptom 58, was 156). 57 same-set, same-category pairs merged (1,908 to 1,851 words, 4,196 occurrences unchanged, no learner data lost, access tables identical). Compound Words 66, Hyphenated Words 23.
- Live checks: counts 336/336 (46503308779), Resume Learning 34/34 (46503644749). Report: `docs/reports/2026-11-30-listening-recalls-counts-duplicates-word-lists-report.pdf` (untracked). Open: owner screen check; 37 look-alikes, compound borderline words and "US-Crown" await the owner.

### 2026-12-01 - Listening Recalls: 1 Oct to 30 Nov occurrences added
- Live `2fb80f40e` (Build images 46509762662, Deploy production 46510676236). New add-only import (Admin > Content > Vocabulary > Add recall occurrences). Applied: 119 existing words +156, 54 new words (73), total 4,196 to 4,425, 2026 1,110 to 1,339, active words 1,905, Compound 69, Hyphenated 26; learner data and access unchanged.
- Runs: preview 46511667940, apply 46511819208 (repeat refused 409), counts check 336/336 (46512418516). Change list: `docs/reports/2026-12-01-listening-recalls-increment-oct-nov-2026.csv` (untracked). Open: owner screen check.

### 2026-12-18 - Final engineering closeout (owner instruction of 18 Dec)
- Live `609734358`. Five commits: `0d41a95e9` Fawaterak sweep and Whop secret display, `5a289a403` checkout attribution and consent, `32edf2840` credit guard and OpenAI pool, `2133c8fd6` closeout reads, device exemptions, Speaking register, Listening ceilings, `609734358` Whop signature mandatory. Build images 50234273737 and 50236677147, Deploy production 50235318277 and 50237328021 (all success; push to live 719 s and 531 s against a 300 s target). Nothing was compiled or tested here, behaviour is owner QA.
- Read-only production reads (workflow `closeout-reads`, logs only, encrypted artifacts not downloaded): whop-state 50235925935 (secret readable, 64 of 64 callbacks verified), writing-export 50235967960 (18 letters, served text equals registered text), order-trace 50236122706 (order ..5e9320: callback 17:07 UTC, admin approval 20:24 UTC, 3 h 17 min), marketing-state 50236149095 (preview: 2 orders unrecoverable for no recorded consent, nothing applied), tunables 50236219358, ai-credit-audit 50236263403 (no reviewer send after the guard), ai-routing-acceptance 50236331356, reading-closeout 50236389239.
- GitHub settings: Dependabot alerts and secret scanning switched on (239 open dependency alerts, 1 open secret alert in android/app/google-services.json). Nothing changed at any provider, issuer, payment or auto-reload setting.
- Open: every owner answer, Dot's files, the downloads, reviewers. Register with implemented/deployed/verified/evidence/blocker per item: `docs/ops/CLOSEOUT-REGISTER-2026-12-18.md`. Report with the decision questionnaire: `Reports/PROJECT_COMPLETION_AND_PENDING_DECISIONS_REPORT.pdf` (outside the repository).
