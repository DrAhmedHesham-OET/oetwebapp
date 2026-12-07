# AI Command Centre - final acceptance checklist, production record (7 Dec 2026)

Source: the owner's "Send to AI Engineer" checklist of 7 Dec 2026 (Writing items 1-5, Speaking items 6-8), with the instruction
"A code push or a saved setting alone is not a pass" and "Use existing funded routes; flag extra spend for approval first".
This file is the engineering record. It follows `11-WRITING-SPEAKING-QA-FIXES-2026-12-06.md`.

Status words: PASS / FAIL / BLOCKED / NOT RUN. No automated test exists or was run (owner directive 2026-10-06); nothing was
compiled on the workstation. Nothing was approved, signed off, staged or published for the owner, no credit was bought, no
auto-reload was switched on and no routing order or billing setting was changed.

## 1. Releases and runs

| What | Commit | Build images | Deploy production | Serving proof |
| --- | --- | --- | --- | --- |
| Items 2, 6, 8 code (case-notes layout gate, short/long Speaking checks, live-voice billed seconds) | `78d9705fa` + build fix `f75ada0ee` | 47862696795 | 47864712920 | slot green carries `f75ada0ee` |
| Validator fix (section 3.1) and two self-check rows | `634cd8bfd` | 47870770080 | 47872247492 | slot blue carries `634cd8bfd` |
| Acceptance harness (`scripts/qa/aicc-acceptance-7dec.mjs`, workflow `aicc-acceptance-7dec`, manual dispatch only) | `7e851aeb9`, `d57fa8181`, `bdab20d06`, `548add180`, `1e5ee4723`, `7acb408fd` | none (no build input) | none | `SHIP-WATCH_NOTHING_TO_DEPLOY` |

Harness runs (Actions, workflow `aicc-acceptance-7dec`, stored admin login; the log carries ids, statuses, scores, counts and
costs only; the evidence is encrypted for the dispatcher):

| Run | Phase | Result |
| --- | --- | --- |
| 47870088553 | inventory (free) | state of both Pharmacy letters, Veterinary packs, self-check, Nursing card |
| 47870883684 | review of ankle-swelling v2 (paid) | BLOCKED on Gemini funding (section 2) |
| 47871401504 | assess-full (paid) | PASS (section 6) |
| 47871986843 | handwriting (paid) | BLOCKED on Gemini funding; run deleted (section 9) |
| 47872637544 | paper-learner, 1-page (paid) | graded; the harness lost its learner session while polling (section 4) |
| 47872984855 | fix-inhaler (free) | PASS (section 3.2) |
| 47881471935 | inventory (free) | self-checks 138/138 and 285/285; state unchanged |
| 47882053343 | paper-learner, 2-page (paid) | see section 4 |
| 47882092732 | vet-grade | cancelled while pending: another session's `report-30nov-qa` run took the shared queue slot |
| 47886573317 | vet-grade (paid only if a pack existed) | BLOCKED as expected, 0 USD (section 5) |
| 47887763574 | export-check (free) | PASS (section 3A) |

## 2. Item 1 - Pharmacy ankle-swelling letter v2

- Version `f0484ee3b7df432a8515e210c04c18cf`: v2, `code_validated`, one open finding (low, house style: a "so" linker,
  WA-05/WA-06, a preference). Publish plan: no blocker (the case-notes layout gate of item 2 found nothing), task not prepared,
  no sign-off.
- **Independent review: BLOCKED (funding).** Standard review `e9ec61599a3c4e53add5f76791cd7436` (estimate 0.1855 USD for three
  reviewers): the clinical reviewer answered (Anthropic API, `claude-opus-5-5`, 0.3940 USD token-priced, API credit). The
  blueprint reviewer's first choice is Google Gemini (`gemini-text`) and the platform paused it before anything was sent: no API
  credit grant is recorded for `gemini-text`, and it is not on `aicc.billing.authorised_providers` (that list holds only the three
  Codex subscription accounts, set on 6 Dec). Its fallback model was not used (it needs an admin's approval and would leave all
  three reviewers on one provider, which the review marks as degraded). The language reviewer was not reached. Starting the review
  again resumes this run and keeps the clinical answer.
- The pre-run estimate (0.0642 USD per clinical call, from earlier light reviews) was about six times below the real clinical call.
- **Learner check after publication: NOT RUN** - the letter is not approved or published. Package eligibility and Pharmacy Paper
  checkout were not touched.

## 3. Item 1 (second part) - Pharmacy inhaler letter

The inhaler v2 (`e06bf45914b84b90bb297eb54c3cced8`, made by the account "support" on 7 Dec at 00:19 UTC) was `blocked` by two
high findings of the platform Model Answer rulebook:

1. `BUILTIN.results_comma_splice` on the counselling sentence (four facts joined by commas). This is the real punctuation
   issue. Fixed by the studio's own direct edit (a new draft version; no model call): the sentence is split into two sentences
   joined by "and", with every fact kept. The sentence text travelled in a temporary secret (`QA_INHALER_EDITS`), deleted after
   the run, never in the repository or the log.
2. `BUILTIN.medication_list_punctuation` on a sentence of the form "<medicine>, <dose>, was added to <medicine>, <dose>, on
   <date>." This wording is correct (one medicine added to another, not a two-item list), so under the
   house rule "fix the validator, never reword the letter to dodge it" the validator was fixed (release `634cd8bfd`): "added" joins
   the narrative connectives that skip the list check, in both list detectors. Writing validator self-check, group "Medication
   list": the narrative sentence passes, a comma-only pair is still held, an "and" pair passes.

### 3.2 Inhaler edit result (run 47872984855): PASS for the fix, review NOT RUN

- New draft **v3 `31d133d90c2449428cf4a8a8feb2dd54`** (parent v2), saved by the studio's direct edit; no model was called.
  The counselling sentence went from 22 to 23 words (split, every fact kept).
- Code validation on the deployed validator: `code_validated`, **0 findings** (both v2 findings are gone: the comma splice by
  the edit, the medication-list finding by the validator fix). Writing validator self-check on production (run 47881471935):
  285/285, group "Medication list" 3/3.
- **Independent re-review: NOT RUN.** It would stop at the same reviewer as section 2 (the blueprint reviewer's provider,
  `gemini-text`, has no recorded API credit) after a paid clinical call of about 0.39 USD, so it is held until decision 1 below.
  Nothing was approved; v3 waits for the review and then the owner's decision.

## 3A. Item 2 - candidate case-notes export (run 47887763574, free)

- **Layout gate on the clean candidate copy: PASS.** The server measured all 21 Command Centre Writing versions in production
  (the same check that refuses publication): 0 need a third page or leave a nearly empty second page. Because none is flagged,
  the refusal itself was not exercised on production data; it is the release `f75ada0ee` gate (`aicc.wr.case_notes_layout_gate`, on).
- **Both Pharmacy letters (review copies, the only file an unapproved version can give):**

  | | ankle-swelling v2 | inhaler v3 |
  | --- | --- | --- |
  | A4 pages | 2 | 2 |
  | Last page | about 85% full | about 92% full |
  | Task box (heading, instruction opening, "In your answer", the four standard lines, the length line) | each printed once, all together on page 2 | same |
  | Draft marks | banner and footer on 2 of 2 pages | same |
  | Clean export of the draft | refused, HTTP 409 `aicc_export_not_approved` | same |

  (The 60 pt diagonal mark is drawn rotated behind the text and is not read back as words by the text tool; the banner and the
  footer line carry the draft label on every page.)
- **Clean PDF without a draft label, and the approved Model Answer's grounding: NOT RUN.** Production has no approved Command
  Centre Writing version (7 blocked, 11 code_validated, 1 draft, 2 needs revision), so no clean file can exist yet. Checked after
  the owner approves the first one.

## 4. Item 3 - handwriting proof

- **Factory (Assess candidate letter, page reader): BLOCKED (funding).** The page reader's first provider is `gemini-text`; the
  read was paused before anything was sent for the same reason as section 2 (HTTP 409 `aicc_funding_unverified`). Nothing was
  charged. Provider: Google Gemini (`gemini-text`). Missing: a recorded API credit grant for it, or the owner adding it to
  "Providers authorised without verified API credit" (`aicc.billing.authorised_providers`).
- **Learner Paper flow: PASS** on production, one disposable synthetic Medicine learner per run (purged afterwards), task
  WR-0091 (Medicine routine referral) with its case notes and task, the 221-word Model Answer written in a handwriting-style font:

  | | 1-page (run 47872637544) | 2-page (run 47882053343) |
  | --- | --- | --- |
  | Attempt | `1fcf7873-0984-4bbb-9234-372ba7292b48` | `d064bc10-2052-47ae-a807-fa3b50ba60fc` |
  | Extracted text | 221 of 221 words, 0 missing, 0 extra, nothing left out as booklet text | same |
  | Correction needed | none: no word review, no candidate step, no admin step | none |
  | Final score | 460/500, report CandidateReady (content 6/7, other criteria full) | 470/500, CandidateReady (all criteria full) |
  | OCR | Mistral `mistral-ocr-latest` read 1, Gemini `gemini-3.8-flash` verify read and source check | same, one read and one verify read per page |
  | Grading | Anthropic API `claude-opus-5-5` (API credit) | same |
  | Second review | Codex account 1, `gpt-6.1-sol` (ChatGPT Business subscription) | same |
  | Cost | OCR 0.0163, grading 0.4310, review 0.1280 (subscription); total 0.5755 USD, cash 0.4476 | OCR 0.0211, grading 0.4149, review 0.1267 (subscription); total 0.5630 USD, cash 0.4363 |

  Profession detection on the 2-page transcript alone (no profession, no task given): Medicine, high (0.83); letter type routine
  referral, medium (0.72). The harness's learner session expired while the 1-page letter was being assessed, so that run
  printed "not released" although the letter was graded (its score and usage above come from the admin side); the harness now
  renews the session (`1e5ee4723`) and the 2-page run saw its result released after 21 minutes.
- Observations: the same 221-word letter scored 460 and 470 (one Content band); and each run's house-style detector call
  (`writing.canon.detect.v1`, coaching only, 0 USD) was refused by the synthetic learner's AI plan allow-list
  (`feature_not_in_plan`). Neither changed the result path; both are noted for the owner, nothing was changed.
- The pages are a synthetic handwriting-style FONT (Caveat), not real handwriting. Real handwriting needs a person to write and
  photograph a letter.

## 5. Item 4 - Veterinary

- **BLOCKED (owner approval).** Production has **0** Veterinary assessment packs (`/v1/admin/writing/assessment-v11/packs?profession=veterinary`).
  The six professions of the 7 Sep 2026 migration carry approved packs with the owner's approval evidence; Veterinary was never
  added. Every Veterinary assessment, candidate or Command Centre, is refused before a job exists with
  `profession_pack_not_approved` (`letter_type_pack_not_approved` for transfer and referral_to_gp). Enabled Veterinary letter
  types today: none.
- Production proof (run 47886573317): a full assessment of a synthetic Veterinary routine referral (10 invented case-note
  lines, a 199-word letter; estimate 0.5063 USD) was refused before any job or model call: HTTP 409
  `writing_assess_not_gradable`, `profession_pack_not_approved`. Cost 0 USD. So the unvalidated profession stays blocked.
- The normal approval process is API-only: create the pack version with its rules and the owner's approval evidence (`POST
  /v1/admin/writing/assessment-v11/packs`), then approve it (`POST .../packs/{id}/approve`, content-publish right, audited). The
  admin Writing calibration panel only lists packs. An agent does not write the owner's approval evidence without his written
  instruction, so this waits for the owner. The harness phase `vet-approve` (needs `confirm_vet_approve=yes`) and the synthetic
  Veterinary routine referral of `vet-grade` are ready for the run after his approval.

## 6. Item 5 - routing and cost

- **Saved order (read from production, `AiPipelineStages`): PASS.** `writing.grade` v10: Anthropic API `claude-opus-5-5` ->
  Claude Max account 1 -> Claude Max account 2 -> Gemini `gemini-3.5-flash`; Codex and Z.AI listed but off. No OpenAI API step.
  `writing.grade.review` v3: Codex subscription accounts 1-3, then the Anthropic API. Nothing was changed.
- **Route used on one new full Writing test: PASS.** Assessment `2b80075d1eb04189acb2fe33aa7aceb0` (task WR-0091, Medicine
  routine referral, its own 221-word Model Answer): 460/500, grade A, raw 37/38; second review confirmed it with no repair.
  Route used: grade step 1 Anthropic API served (API credit); steps 2-4 kept out; second review: Codex accounts 1 and 2 allowed
  but did not serve, account 3 (`gpt-6.1-sol`, subscription) served.
  Cost: grading 0.4199 USD (Anthropic API credit), second review 0.1243 USD (API-equivalent price; paid by the ChatGPT Business
  subscription), OCR 0 (typed letter), total 0.5442 USD against an estimate of 0.5036 USD.
- **Finding:** inside the Command Centre the Claude Max hops are kept out ("a subscription account, used only where the owner
  has confirmed the vendor permits it") and Gemini is kept out (no credit grant). So a Command Centre assessment has no fallback
  if the Anthropic API fails. Candidate grading is not affected: it runs the saved order above.
- **Adding the OpenAI API before Gemini** needs, in this order: an `openai` provider row with its key; a live capability probe
  of the model for the grading feature; the scoring benchmark that any model leaving Claude in a scoring stage must pass
  (`IAiProviderRouteApprovalService`); a recorded OpenAI API credit grant (or the owner's funding authorisation) so the cost
  is visible; then the owner's own order change on Admin > AI Pipelines (audited, new version). None of it was started.

## 7. Items 6 and 7 - Speaking audio checks

- **Built and live (item 6):** release `f75ada0ee` (section 1). The 90-second blanket gate is replaced by a short check
  (`aicc.speaking.live_test_min_seconds`, reused, now 30; length `aicc.speaking.live_short_check_seconds` 45) and a long check
  (`aicc.speaking.live_long_min_seconds` 90), both needing two genuine exchanges counted from the provider's own transcription,
  a transcribed microphone, an audible patient reply and a normal finish; the long check also needs disclosure and a natural
  close and is required once per profession and live-voice route within 30 days. The text card test is unchanged. The gate is
  not disabled; a connection probe cannot pass.
- Self-check on production (run 47870088553): Command Centre self-check 137 of 138; the one failure was the self-check ROW
  for the long check (it looked for "closed naturally"; the real blocker says "did not close naturally"). The rule itself was
  right; the row is fixed in `634cd8bfd`. After that release (run 47881471935): **138/138**, group "Speaking audio checks
  (7 Dec 2026)" 7/7 (a 29-second short check, a call the provider never transcribed, one-word noises, a broken connection and a
  long check without disclosure or a natural close all fail; a 30-second call with two genuine exchanges passes the short check).
- **Item 7, Nursing v4 "Discharge Home with a Lower-Leg Dressing" (`70adfd83c46d4668a4b1c245582aff27`, status staged):
  BLOCKED (needs a person with a microphone).** Its only live test, `c61097d12fd74bdab6b6d9ea93b268df`, is still failed
  (85 s, judged under the old rule); it was not converted. Publishing stays refused until a short check of v4 passes AND a long
  Nursing check passes on the current route `openai:gpt-live-1.1>gemini:models/gemini-4-live`. Learner visibility (only the
  Candidate Card) is checked after that pass.

## 8. Item 8 - GPT Live 1.1 on the owner's fish-bone session (no new paid session)

Session `sps_0f321dd8fbd545bfb598606b2ee7f915`, 7 Dec 2026 10:57-11:03 UTC, correlated read-only:

| Evidence | Value |
| --- | --- |
| Served model | `live_session` record: provider `openai`, model `gpt-live-1.1`, connected 10:57:58 UTC; provider session id stored as a hash (redacted here) |
| Provider change / fallback | none: one live session record, no Gemini Live record |
| Voice id, endpoint | NOT recorded per session (gap; the server reads them from the live-voice setting) |
| Turns | 7 realtime turns 10:58:12-11:00:59 UTC, each with a Jev advisory |
| Transcript | `spt_cab6f20169bb4ad58dd9a2795a7a1972`, `realtime-openai`, 455 words, 15 segments, latest |
| Assessment | `spa_48ec7df54f0d44ac9f19f7dea2b27ba2`: Anthropic `claude-opus-5-5`, 370 (exam ready), advisory |
| AI usage | audio assessment `openai-audio` `gpt-audio-1.5` 0.0909 USD; grading Anthropic 0.2077 USD; review Codex account 3 0.0774 USD (subscription); Jev under 0.001 USD |
| Live-voice usage and cost | NOT stored: 0 `live_usage` rows ever (the row id was 81 characters against a 64-character column). Fixed in `f75ada0ee`, which also stores GPT-Live's own billed seconds. Estimate from the turns: about 3 minutes, 0.15 USD at OpenAI's published 0.05 USD per minute, or 0.36 USD at the platform's cost assumption `ai.rate.live_voice_openai_per_minute_usd` (0.12) |

## 9. Incident: letter text in one run log

Run 47871986843 (handwriting) failed while drawing page 1 of the two-page set, and ImageMagick's error message repeated the
start of the WR-0017 Model Answer (a published Nursing letter) in the Actions log while the repository was public for the run.
The run, with its log, was deleted a few minutes later (the API now answers 404 for it). The harness no longer prints any
ImageMagick message and uses a fixed pen size (`bdab20d06`). No credential or learner data was in the log.

## 10. Decisions for the owner

1. Gemini funding in the Command Centre: record a Gemini API credit grant, or add `gemini-text` to "Providers authorised
   without verified API credit". This unblocks the review of both Pharmacy letters, the Factory page reader and Gemini as the
   Command Centre's grading fallback.
2. Claude Max in the Command Centre: add the two Max accounts to the same list only if Anthropic's terms permit this use;
   otherwise the Command Centre's assessments have no fallback behind the Anthropic API.
3. Veterinary: written approval of the Veterinary pack and the letter types it covers.
4. A person to run the short check of Nursing v4 and one long Nursing check.
5. The live-voice cost assumption: set `ai.rate.live_voice_openai_per_minute_usd` to OpenAI's published 0.05 USD per minute
   (now 0.12), so the cost view matches the price.
6. After the reviews: the owner's own approval and Publish of the two Pharmacy letters; then the learner check (Pharmacy ->
   Routine Referral in each eligible mode) and the clean-PDF check run on the published versions.
