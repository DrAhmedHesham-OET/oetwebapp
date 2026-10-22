# Listening script recovery (22 Oct 2026)

Owner brief: "Final Listening script recovery + Listening and Reading outstanding fixes" (folder `Atlas 10-15 - Listening Script Recovery (21 Oct 2026)`). Follows `docs/LISTENING-POST-SUBMISSION-FIX-2026-10-21.md` (section 12 there points here).

Everything below was measured in production (read-only) or comes from the build and deploy gates. **Nothing here was tested by automation** (owner directive 2026-10-06) and **no device, browser or real-candidate test was run**: that is owner QA (section 12). A green deploy or health check proves only that the code runs, not that a script is right; the evidence for each script is the comparison with its audio in sections 4 to 6.

## 1. Status in one paragraph

All 37 Listening papers now have a verified script (integrity snapshot 22 Oct 18:58 UTC, after the last script and answer-key change: 37 verified, 0 without text, 0 whole-only, 0 blocked, 0 printed-key mismatches; grading self-check 8,865 checks, 0 failed). The six that had none, **Atlas Sample Tests 10 to 15**, were written from their own audio, checked against an independent reading of the same audio, and are live with per-part PDFs. **All 30 of their sections are now written by full Gemini models** (3.5 to 3.8 Flash): 24 had first been written by Gemini's cheapest ("lite") model because the platform's key is on Google's free tier, and between 17:57 and 18:19 UTC on 22 Oct the job rewrote every one of them on the free quota (section 9). The key was on the free tier while that ran (Google's billing account was a free trial); by 18:37 UTC the owner had made it **paid Tier 1** (section 9). One defect of my own was found and fixed on the way (section 2, "Part B announcements").

## 2. How a missing script is written

`ListeningScriptTranscriptionService` (ai-worker only) writes a paper's script from the paper's **own audio**. It never invents a section, never borrows text from another paper, and never replaces a real script.

1. **Candidates.** A paper whose cached script text is missing, weak, a "this part is missing" page or a practice-site printout (the E2Language printouts of Atlas 14 and 15 are recognised as such). The transcript replaces that cached text only once it passes every check; until then a full exam still opens the original PDF and a separate part shows "The script for this section is not available yet".
2. **One Gemini call per audio section** (A1, A2, B, C1, C2; Part B's six extracts are one file), native `generateContent` on the `gemini-text` row. The instruction asks for a word-for-word transcript, one speaker turn per line (`Speaker: words`), the announcer as `Narrator`, numbers and medical terms as spoken, `[?]` after a doubtful word, `[inaudible]`, `[pause: N seconds]` and `[beep]` on lines of their own. If the key can see other Flash models and one is out of quota, overloaded or gone (404), the next is used; the stored header names the models that wrote the script.
3. **Independent second reading.** Whisper reads the same audio (section 3) and the two texts are compared word by word (longest common subsequence, Dice agreement).
4. **Checks before anything is stored** (a section that fails is kept as a draft and reported):

| Check | Gate |
|---|---|
| Provider finished normally (`finishReason` STOP) | required |
| Minimum words (A at least 200, B and C at least 400); at least half the lines speaker-labelled | required |
| Whisper agreement | at least 0.75 (the sections finally stored measure 0.93 to 0.99) |
| Transcript words / Whisper words | 0.70 to 1.40 |
| Part A authored answers heard in the transcript | at least 60% of the 24 (existing official scripts score 94.6%) |
| Structure: a Part A consultation has two speakers besides the announcer and no turn averaging over 150 words; Part B at least 12 turns; Part C a speaker besides the announcer | required (added after a Part A written as one narrator line was stored) |
| The stored text parses as a verified script (A1, A2, B, C1, C2) | required |
| The paper's script was not replaced by a person meanwhile | re-read before the write |

Cleaning that never touches a word: markdown removed; a cue moves to a line of its own; a pause written in minutes above five is read as seconds, one under four seconds is dropped; "question twenty-five" in an announcement becomes "question 25"; a turn longer than 110 words is broken into paragraphs of about 70 words at sentence ends, each keeping its speaker label.

5. **Storage.** The text goes into the paper's script cache under `[[OET-LISTENING-SCRIPT v1 source=audio-transcript engine=gemini model=... revision=3 verification=5 generated=...]]` and `[[SECTION A1]]` ... `[[SECTION C2]]` markers (`ListeningScriptMarkers`, `ListeningScriptParser.ParseMarked`): speakers, uncertainty marks and section boundaries are explicit. The supplied PDF is untouched.
6. **Part-scope gating** is unchanged: a separate Part A / B / C review receives only that part's sections.
7. **Per-part PDFs.** `ListeningScriptPdfService` renders "Atlas N — Part A Script (A1, A2)", "Part B Script (B1–B6)", "Part C Script (C1, C2)" from the stored text (QuestPDF, ligatures off so the text layer stays searchable); a changed script is rendered again by fingerprint.

**Spending and safety bounds.** Six billed Gemini calls per section and prompt revision; six runs per paper and prompt revision (a pass that can only bring back the transcript the paper already has ends `skipped / no_better_transcript` and counts for nothing); a refusal by status (quota, overload, 404) is never billed or counted; every call is leased and has exactly one `AiUsageRecord` (feature `admin.listening.script_transcribe`, AdminBatch); every draft, call, cross-check and run is an audit event, so a restart resumes and no audio is paid for twice.

**Part B announcements (a defect of mine, found and fixed on 22 Oct).** The first version required all six "Now look at question NN" announcements in Part B (so the review could head each extract). Whisper's independent text of the six recordings shows that the audio of Atlas Sample Tests 12 and 13 contains **none** of them and that 14 and 15 contain only "Now look at question 25": those extracts just start "You hear a ...". The check made the retry loop run until a model wrote the missing lines, so four stored scripts carried 6, 6, 5 and 5 **invented** narrator lines (about 30 words in a 900-word section; Whisper agreement stayed above 0.96, so nothing flagged them). Fixed in `15e9c320b`: the announcements are no longer required, the instruction says to write one only when it is heard, and a leading announcement on a narrator line is removed when Whisper did not hear it and heard fewer than three of the six. Result on the stored scripts: Atlas 12 and 13 lose 6 lines each, 14 and 15 lose 5 each (Q26 to Q30), and Atlas 10 and 11, whose audio is announced (Whisper heard 4 and 5 of 6), keep theirs. Part B of a recording that is not announced is shown as one continuous section (the parser adds "Question 25 ... 30" headings only when it finds all six).

**Model tier.** A transcript written by a "lite" model is accepted when it passes every check, and is **written again by a full model as soon as one can answer** (a new key, a paid plan, or the daily quota reset): the header names the writers, and a lite one in it makes the paper a candidate while a full model is available. A different key clears the in-memory "model spent" marks at once; a spent model is tried again within twenty minutes whatever Google's own "retry in 3h" says. This is what happened on 22 Oct to every lite section once the allowances were restarted (section 9).

## 3. Why Whisper reads in 30-second pieces

The audit (section 4) found that Whisper loses its place after a long silence. Of 152 cached whole-file reads, 11 contained a loop: "You You You ..." for the rest of a Part C extract (the 90 seconds left for reading the questions), a run of ". . . . .", "Thank you." repeated, and "I've got a headache." eleven times in the middle of a consultation; later reads showed whole sentences repeated (up to 30 words). Left alone this makes correct scripts look wrong and holds correct transcripts at the cross-check.

- `Mp3Chunker` walks the MP3 frames (checked on real Atlas files: ID3 tag about 113 KB, 26,786 frames for 643 s, only the 128-byte ID3v1 tag unparsed) and cuts at frame boundaries into pieces of about 30 seconds, Whisper's own window. A file that is not a plain MP3 stream comes back whole.
- `ListeningWhisperSectionReader` reads piece by piece: **one lease and one usage record per physical call**, every piece's text kept as an audit event, three billed reads at most per piece, calls spaced 1.5 seconds. The script audit and the transcript cross-check share these pieces. One piece in 520 (Atlas 14 Part A1, piece 4) was refused as undecodable although its frames were valid: it is recorded and never asked for again, and the section is cut elsewhere (25-second pieces, then 45-second, then the whole file).
- `WhisperLoopGuard` removes a run of full stops and keeps a repeated phrase of up to 30 words once; the words after a loop are real speech and are kept.
- The script audit moved to revision 2: a kept whole-file read is reused unless it has a loop or fewer than 60 words a minute (the quietest real section was above 80); only those sections were read again (463 pieces, USD 1.37).

## 4. Script against audio: every existing script

For each of the 31 papers that already had a real script, and each audio section, the audit compares the script text with what Whisper hears (agreement, length ratio) and flags a section below 0.80 agreement or outside 0.75 to 1.30 length ratio. It changes nothing. Evidence: `Script against audio - every section of the 31 existing scripts.csv`.

**Result (revision 2, all 31 papers, 154 sections): 145 sections match; 29 papers match on every section (agreement 0.80 to 0.99).** The only papers flagged:

| Paper | Finding |
|---|---|
| Atlas Sample Test 9 (agreement 0.38 to 0.64) | the script is a branded **study transcript** ("Punctuation, paragraphing and a small amount of non-answer-bearing wording have been standardised"), not verbatim; its Part A answers are present in the script and in the audio |
| Nova 11 (0.18 to 0.37) | the same kind of non-verbatim study transcript; its answers are present in both |

The four sections first flagged (Nova 1 C2, Nova 4 C2, Nova 14 C1, Nova 19 C1) were Whisper loops, not script defects; read in pieces they match (0.96, 0.95, 0.88, 0.85).

## 5. Atlas 8 and Atlas 9

- **Atlas 8.** The script PDF opened with a page from another practice test (the Sarah Croft consultation) and the heading "PRACTICE TEST 2". `ListeningScriptMaintenance` corrected the cached text in place, once, with audit events `listening.script.corrected` (stray introduction removed; heading replaced by "OCCUPATIONAL ENGLISH TEST. SAMPLE TEST 8. LISTENING TEST."); the script now matches the audio (0.97, 0.98, 0.80, 0.92, 0.96) and its three per-part PDFs were rendered again.
- **Atlas 9.** Part C2 (Q37 to 42) has no audio and no question set (the paper has 36 questions). It is reported as an **unavailable source section** and nothing was fabricated; its Part C PDF is titled "Part C Script" (extract C1 only).

## 6. Atlas 10 to 15: evidence for each script

| Atlas | Written by | Whisper agreement per section (A1 A2 B C1 C2) | Part A answers heard | Part B announcements |
|---|---|---|---|---|
| 10 | 3.6-flash A1, 3.5-flash A2, 3.8-flash B C1 C2 | .97 .97 .93 .97 .94 | 22 of 24 | announced; all six written (the second reader heard four) |
| 11 | 3.7-flash A1 B C1 C2, 3.6-flash A2 | .98 .97 .95 .98 .97 | 23 of 24 | announced; Q25 to Q28 and Q30 written (the second reader heard the same five) |
| 12 | 3.5-flash A1 C1, 3.8-flash A2 C2, 3.7-flash B | .98 .97 .98 .98 .98 | 22 of 24 | none in the audio; none written |
| 13 | 3.8-flash (all five) | .94 .98 .97 .98 .95 | 22 of 24 | none in the audio; none written |
| 14 | 3.5-flash A1, 3.8-flash A2 C2, 3.6-flash B C1 | .98 .99 .95 .98 .98 | 21 of 24 | only "Now look at question 25" in the audio and in the transcript |
| 15 | 3.8-flash (all five) | .99 .99 .97 .94 .98 | 23 of 24 | only "Now look at question 25" in the audio and in the transcript |

(First written by the lite model and rewritten on 22 Oct evening, section 9; figures above are the final stored runs. 133 of 144 Part A answers are heard in the transcripts, 92%; the official scripts score 94.6%. Over the 30 sections the agreement with the second reader is 0.93 to 0.99, mean 0.97, on 25,236 transcript words.)

Independent checks beyond the second recogniser (re-measured on the final texts):

- **Alignment.** Each stored section was aligned with Whisper's reading of the same audio. Across all 30 sections there is **one** run of 10 or more transcript words that Whisper did not hear (Atlas 10 Part B, the announcer's "Question 30. You hear a surgeon talking to a member of his ...", which Whisper did not transcribe); no unexplained omission was found (the stretches only Whisper has are Whisper repeating a sentence three times or its known silence artefacts such as "for more UN videos visit www.un.org"; the one stretch worth a listen is Atlas 13 Part C2, where Whisper has an extra sentence, "a diet that is balanced by the amount of protein and fat that is in the food so let's take a look at the healthiest diet shall we", before "the healthiest diet is centred around fruit ..." and the transcript reads straight on).
- **Atlas 10 legacy transcript.** The 13-page file in the folder ("Jahshan Practice Test 5 - Full Audio Script", 4,163 words) is the transcript of Atlas 10's recordings: 80%, 91%, 78%, 91% and 93% of the stored words of A1, A2, B, C1 and C2 appear in it in order (A1 and B are lower because the legacy omits the announcer's lines). About 88% of the legacy's words appear in our transcript. The legacy file carries another publisher's brand and is **not** used as the script.
- **Atlas 14 and 15 web printouts** (E2Language, partial human transcripts of Part C): 70% of the words of each printout's "Part 2 + Transcript" pages appear in order in our Part C transcripts (the printouts are partial two-column PDFs with page furniture, so the figure is a lower bound).
- **Where the two recognisers disagree.** `Uncertain words - where the two recognisers disagree.csv` lists 71 places (7 numbers, 19 names, 45 other words) to check by ear. The writing models marked none of their own doubts (`[?]` appears nowhere in the six final scripts).

## 7. Grading and the approved alternatives

Unchanged from the post-submission fix and re-verified: authored accepted alternatives always earn full credit; the grading self-check fed every authored alternative and every Part B/C option through the real grader (8,865 checks, 0 failed, stored as `listening.integrity.snapshot`; it was 8,584 at the 04:54 UTC snapshot: Nova Test 18's question set moved from the paper JSON into the relational question table in between, which added 272 checks and is not part of this work, and the nine printed-key forms added on 22 Oct evening added 9). The re-mark of the attempts that had lost credit ran once: **176 attempts, 394 answers newly credited, 13 attempts moved from below 350 to 350 or above**; the printed-key decision of 22 Oct evening re-marked two of those attempts again (3 more answers, 397 in all, none crossing 350; the record holds 178 rows). The before/after record is anonymised (`Listening re-mark - before and after (anonymised).csv`: paper, attempt reference, raw and scaled score before and after, date; no names or e-mail addresses).

Six questions have a printed key that lists alternatives the structured answer does not accept: Nova 12 Q10 "Yellow / Jaundiced", Nova 3 Q3 "Foreign body / anything", Q8 "Viral / adenovirus", Q10 "Medication / Antibiotics", Nova 20 Q21 (already three alternatives) and Nova 14 Q6 "146 / 102" (a two-number answer). A candidate who typed only "Jaundiced" was marked wrong.

**Owner decision of 22 Oct (evening): accept the printed-key variants for all but Nova 14 Q6, and mark them correct.** Done: `ListeningPrintedKeyAlternatives` (release `d0138bf16`, live 18:42 UTC) completes each accepted set from its own printed key and the authored-variant re-mark follows; at 18:45:22 UTC (audit events `listening.key.alternatives_completed`) it added Nova 3 Q3 "Foreign body" and "anything", Q8 "Viral" and "adenovirus", Q10 "Medication" and "Antibiotics", Nova 12 Q10 "Yellow" and "Jaundiced". Nova 20 Q21 already accepted every printed form (nothing to add). Nova 14 Q6 stays **one two-number answer** ("146" or "102" alone is not accepted); that release also let it accept the same pair typed without spaces, "146/102" (the blood-pressure way to write it), which is not one of the printed alternatives and can be removed if the owner does not want it. The re-mark (event `listening.marking.authored_variant_remark_run`) credited **2 attempts of one learner on Nova 3** (raw 14 to 16, scaled 163 to 187; raw 20 to 21, scaled 233 to 245; neither crossed 350), 0 failed. The question version is not bumped, so no attempt in flight is refused. The integrity report applies the same completion rule (the last release in section 13), so a key the rule would still extend is reported and a complete one is not; before it, the report cut a slash-list answer in the wrong place and kept flagging four papers.

## 8. Reading

- The audit-log row that credits an approved alternative used `"{attempt id}:{question id}"` as its `ResourceId` (72 characters in a `varchar(64)` column), the fault that aborted Listening grading on 21 Oct. Fixed in `ReadingGradingService` (the reference is the attempt id; the question stays in Details), so Reading approved-alternative marking can be turned on safely.
- **Reading approved-alternative marking itself is still off** (`ShortAnswerAcceptSynonyms = false`): turning it on is a marking-policy decision.
- **The separate Reading post-submission fixes document named in the brief was never received.** No Reading post-submission change has been made beyond the audit-row fix. Please send it.

## 9. The Gemini key and what is still pending

The key on the `gemini-text` row (Admin > AI Providers > "Google Gemini API (text grading fallback)", model `models/gemini-3.8-flash`, reasoning effort `high` saved; the transcriber sends no thinking setting, so the model's default applies) is accepted and used, but Google answers every full model with `generate_content_free_tier_requests, limit: 20` per model per day. Cause, read from the owner's Google account on 22 Oct (04:00 and 17:45 UTC): project "RULEBOOKS OET" is linked to billing account "My Billing Account" (019766-33B2C3-37AE48), which is still a **Free trial account**. The Cloud console banner reads "Your free trial requires a prepayment. If you've already made a payment, it should be credited to your account within 24 hours", and the postpay card (Mastercard ending 2274) shows "was declined ... Fix". The owner's USD 30 "Prepay - AI Studio" credit **is in the account** (balance USD 30.00, nothing spent, so it does not have to be paid again), but AI Studio's tier panel says "Set up and link an active billing account" and both keys stay "Payment required / Free tier" until the Cloud account itself is no longer a free trial. That last step (fix the declined card under Cloud console > Billing > Overview > How you pay, or complete the prepayment the banner names) is the owner's: an agent must not select or enter card details. When it is done AI Studio moves the key to paid by itself.

**Why the rewrite did not follow the 07:00 UTC quota reset (found 22 Oct 17:40 UTC).** Full models answered between 07:02 and 07:15 UTC (`gemini-3.7-flash` 4, `gemini-3.6-flash` 1) and Atlas Sample Test 11 was rewritten completely (no lite section left). Then the job made no call for ten hours although the day's free quota was nearly untouched: the other five papers had used the six runs the worker allows per paper and prompt revision (each pass that found a full model refused or overloaded wrote the lite transcript over itself and counted as a run), and Atlas Sample 12 and 14 Part B had used the six calls a section allows. Prompt revision 3 (instruction unchanged) restarts both allowances, and a pass that can only bring back the transcript the paper already has now ends `skipped / no_better_transcript` (not stored, not counted, the usual 10 to 30 minute wait). The 18 lite sections still standing at that point (Sample 10: 5, 12: 2, 13: 5, 14: 2, 15: 4) were rewritten as soon as a full model answered.

**Outcome (22 Oct, 17:55 to 18:19 UTC).** After release `73d7ddbf6` the job made 21 answered Gemini calls in 22 minutes on the **free quota** (`gemini-3.8-flash` 14, `gemini-3.6-flash` 3, `gemini-3.7-flash` 1, `gemini-3.5-flash` 1, lite 2 as a stop-gap that a later pass replaced; 8 refused, mostly "overloaded" on 3.8 and 3.7 Flash), stored the six scripts again under header `revision=3`, and the maintenance worker rendered the per-part PDFs again. **No lite section is left in any of the 30.** When this ran the key was still on the free tier (AI Studio listed both keys "Free tier" at 18:05 UTC and the USD 30 credit was unspent); the dollar figures in section 10 are the platform's own estimates at list price.

**Final rewrite on the paid key (22 Oct, 22:08 to 22:12 UTC; release `4182c452c`, prompt revision 4).** A transcript written by any model other than the provider row's own is now written again by it while it is available; the 13 sections that 3.5 to 3.7 Flash had written were rewritten by `gemini-3.8-flash` (15 calls, 0 refused, about USD 0.87 at list price) and every one passed the same checks. **All 30 sections of Atlas 10 to 15 are now `gemini-3.8-flash`**; agreement with the second reader 0.93 to 0.99 (mean 0.97, 25,262 words), Part A answers heard 133 of 144, one unheard run (an Atlas 10 Part B announcer line), 75 places in the uncertain-words file (7 numbers, 20 names, 48 other). The PDFs were rendered again and match the stored text word for word; integrity snapshot 22:20 UTC revision 2: 37 verified, 0 blocked, 0 printed-key mismatches, 8,865 checks, 0 failed. The per-model table in section 6 above shows the earlier models; every row is now `3.8-flash`.

**Paid tier confirmed (22 Oct, 18:37 UTC; the owner fixed the billing account between 18:05 and 18:37).** AI Studio lists both keys as "Tier 1" on "My Billing Account" ("Paid 1 - USD 250 Billing Account Tier Cap"), the prepay credit reads USD 29.58 (USD 0.42 billed, so calls are being charged to the USD 30), the Spend page shows a monthly spend cap of USD 10.00 with USD 0.36 spent (about ten minutes of reporting latency), and the rate limits are 1,000 requests a minute and 10,000 a day for `gemini-3.6-flash` and `gemini-3.8-flash` (the free tier allowed about 20 a day). The 14 `gemini-3.8-flash` calls of the 18:12 to 18:17 UTC burst are the platform's only recent use of the project, which is consistent with the credit movement; no call has been made since, because no paper needs a transcript. Note the **USD 10 monthly spend cap** (AI Studio > Spend > Edit spend cap): the platform's Writing and Speaking last-resort Gemini hop uses the same key.

## 10. Cost and failed jobs (production, to the time of writing)

| Provider | Calls | Result | Estimated cost |
|---|---|---|---|
| Gemini: `gemini-3.5-flash-lite` 56, `gemini-3.8-flash` 21, `gemini-3.6-flash` 5, `gemini-3.7-flash` 5, `gemini-3.5-flash` 4 | 91 | transcripts | USD 3.70 (estimate at list price) |
| Gemini, refused or failed | 239 | 49 x 429, 117 quota unavailable, 45 x 503, 25 x 404 (`gemini-2.5-flash` is not available to this key), 3 out of memory (fixed) | none billed |
| Whisper (script audit, cross-checks, 30-second pieces) | 701 (+1 refused as undecodable) | reads | USD 7.93 (estimate) |

Total estimated USD 11.63 (the lite calls include drafts a later pass replaced). Google charged nothing for Gemini while the key was on the free tier (until some time between 18:05 and 18:37 UTC); once it was paid Tier 1 the AI Studio prepay credit fell from USD 30.00 to USD 29.58 by 18:37 UTC.

## 11. Outstanding, and decisions for the owner

1. ~~Make the Google Cloud billing account a paid account~~ **Done by the owner (before 18:37 UTC, section 9):** the key is paid Tier 1 and the USD 30 credit is in use (USD 29.58 left). Still the owner's: AI Studio's **USD 10 monthly spend cap** (Spend > Edit spend cap) and, optionally, a rewrite of the 13 sections that a 3.5 to 3.7 Flash model wrote (everything is verified; 3.8 Flash was overloaded or out of free quota for them), about USD 1 at list price.
2. **Atlas Sample Test 9 and Nova 11 scripts are non-verbatim study transcripts** (section 4). Default taken: kept as supplied. Replace with a verbatim transcript from the audio?
3. ~~Six printed-key variants~~ **Decided and done 22 Oct** (section 7): accepted for all but Nova 14 Q6; the one extra form on Q6 ("146/102") is disclosed there.
4. **Reading:** send the post-submission fixes document; decide whether to turn on Reading approved-alternative marking.
5. Part B of a recording that announces no question (Atlas 12 and 13): confirm on screen that the review heads the six extracts "Question 25 ... 30" by position, from their "You hear ..." introductions (`0a9375ccb`).

## 12. Manual acceptance checklist (owner QA)

- Open each of Atlas 10 to 15: Show Script on a separate Part A, B and C review shows only that part; a full exam shows all three; one Show Script control, one audio player.
- Each per-part PDF opens, its text is selectable and searchable, speaker labels read `Doctor:` / `Patient:` / `Narrator:`.
- Listen to the 71 places in the "Uncertain words" file, to Atlas 13 Part C2 (the extra sentence Whisper hears, section 6) and to the start of one Part B of Atlas 12 (six "You hear ..." extracts, no question number spoken; the review heads them "Question 25 ... 30" by position).
- Atlas 8: the first line of Part A is the Robert Miller consultation, no "Practice Test 2" heading. Atlas 9: Part C shows extract C1 only.
- On a phone: no sideways scrolling in the review.

## 13. Rollback and where things are

Code: `gh workflow run production-deploy.yml -f sha=<previous-sha>`. Data: stored transcripts replace only the cached text of a paper whose script was missing (the supplied PDF is untouched; a forced re-read reproduces the old state); the Atlas 8 correction is an audited in-place text change; the audit and the reader write only audit events. Switches: `Listening:ScriptTranscription:Enabled` and `Listening:ScriptAudit:Enabled` (default on, ai-worker only; each has `MaxParallelPapers`).

Where to look: `AuditEvents` actions `listening.script.transcribe_run | _draft | _call | _crosscheck | _rejected`, `listening.script.audio_audit`, `listening.whisper.piece_text | piece_call`, `listening.script.corrected`, `listening.script.pdf_rendered`, `listening.integrity.snapshot`; usage in `AiUsageRecords` where `FeatureCode = 'admin.listening.script_transcribe'`.

Releases: `0a1bb0edc` (Whisper pieces, Gemini 404 hop), `674c6a057` (key-change reset, structure checks, lite-to-full upgrade), `15e9c320b` (Part B honesty fix, sentence-loop guard), `2cef8c856` (20-minute probe, model-id fix), `d52c0b076` (undecodable piece fallback), `a6201a3ca` (short pause cues), `0a9375ccb` (Part B extract headings by position for a recording that does not announce its questions), `02737cfdf` (a lite draft stands when the better model cannot rewrite a section), `73d7ddbf6` (the allowances restart, prompt revision 3; a pass that brings back the same transcript is not stored or counted: every lite section was rewritten within 22 minutes), `d0138bf16` (another session's release: `ListeningPrintedKeyAlternatives`, the printed-key forms accepted and the authored-variant re-mark run after it, live 18:42 UTC) and `cb65fc479` (the integrity audit reads a slash-list printed key correctly and writes a snapshot after a key completion; snapshot revision 2 written 18:58 UTC: 0 blocked papers, 0 printed-key mismatches).
