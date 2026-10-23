# Placement Test — Real-Device Production Checklist

Owner-run manual checks of the production Placement Test on real devices, before
broad student access. Wording in the **Expected** columns is the text the runner
(`components/placement/placement-test-runner.tsx`) and the result card
(`components/placement/result-report-card.tsx`) actually show.

- `Placement.BetaOnly` **stays enabled** until you finish this checklist and give
  final approval. The website PR (oetwebsite #2) stays unmerged until then.
- This is internal production approval, not psychometric validation.
- Context and admin steps: `docs/PLACEMENT-ROLLOUT-HANDOFF.md`.
- The journey now has these screens, in order: sign-up (new accounts) > goal >
  overview > device readiness check > practice tutorial > five scored parts
  (Language Systems, Reading, Listening, Speaking, Writing) > assessing > result.
  Only the five parts are scored. The goal, readiness check and tutorial never
  change a question or a level.

## Before you start

| Need | Detail |
|---|---|
| Build under test | Production web app (`https://app.oetwithdrhesham.co.uk`). Copy the oetwebapp commit id into the sign-off block at the end. |
| Account A | Standard learner listed in `Placement.BetaEmails`. |
| Account B | Learner with an admin-approved extra-time grant (handoff §6). Only needed for the timer rows marked **B**. |
| Account C | Optional: a learner outside the beta allowlist (row 14.2). |
| Account D | A brand-new email address you can read, for the sign-up rows (section 1). One sign-up per device you test it on is enough. |
| Kit | Headphones, working microphone, normal (not private / incognito) window, a way to go offline (airplane mode, or Chrome DevTools > Network > Offline). A second device or browser signed in to the same account for the resume rows (10.7 to 10.9). |
| Time | A full attempt takes about 60–85 minutes. Each attempt is a fresh attempt; history keeps them all. |

Devices (the columns of the results grid):

| Code | Device |
|---|---|
| D1 | Chrome, desktop/laptop (Windows or macOS) |
| D2 | Safari, macOS |
| D3 | Safari, iPhone (iOS) |
| D4 | Chrome, Android |
| D5 | Samsung Internet, Android |

Suggested order: one full attempt per device, ticking rows as you go; then the
extra-time rows (**B**) on one desktop and one phone; then the failure-injection
rows (3.2, 3.7, 6.9, 8.12, 9.5, 10.10) on desktop. Tick a group in the grid
(section 16) only when every row in it passed on that device; otherwise note the
row numbers.

## 1. Sign-up and entry (Account D)

| # | Check | Expected |
|---|---|---|
| 1.1 | Signed out, open `/placement-test` | You are sent to `/register?purpose=placement&next=%2Fplacement-test`. Eyebrow "Free English Placement Test", title "Create Your Free Account". |
| 1.2 | Read the panel above the form | A "Free English Placement Test" panel lists: an Indicative CEFR Placement Estimate from Pre-A1 to C2; Reading, Listening, Speaking and Writing plus grammar and vocabulary diagnostics; about 60–85 minutes with save and continue later; completely free; suitable for General English, IELTS, TOEFL, PTE and OET learners. No exam, profession or "OET enrollment" wording anywhere on the page. |
| 1.3 | Open `/register?purpose=placement` directly (no `next`), then look at the **Sign in** link at the bottom | The link still ends in `?next=%2Fplacement-test`. |
| 1.4 | Fill in the form and press **Create Free Account** | You land on `/verify-email?email=<the email you typed>&next=%2Fplacement-test`. It is **not** the "Account Created Successfully" page, and nothing says "your email", "OET" or "Not selected". A 6-digit code arrives by email. |
| 1.5 | Enter the code | The sign-in page opens with your email filled in and `next=%2Fplacement-test` in the address. After signing in you arrive at the placement test goal step, not the dashboard. |
| 1.6 | On the verify screen, press **Back to sign in** | The address keeps `?next=%2Fplacement-test`. |
| 1.7 | Existing account: on the sign-up page use **Sign in**, then sign in | You return to `/placement-test`. |

## 2. Goal and overview

| # | Check | Expected |
|---|---|---|
| 2.1 | First screen of a new attempt | "What are you preparing for?" with five options: General English (preselected), IELTS, TOEFL, PTE, OET, each with one line of guidance text. Text says the goal changes only the guidance in the result, never the questions, how hard they are, or the level estimate. |
| 2.2 | Optional target field | Label "Your target (optional)". Typing stops at 80 characters; the counter reads "N / 80 characters". |
| 2.3 | Press **Continue** | Overview. "Your target: <goal>" (with " · <your text>" if you typed one) and a **Change target** button that returns to the goal step with your choices kept. |
| 2.4 | Overview content | Heading "Free General English Placement Test", text naming the Indicative CEFR Placement Estimate from Pre-A1 to C2 and "Suitable for General English, IELTS, TOEFL, PTE and OET learners". Five parts with counts and times (Writing: "3 tasks"). "Total time: about 60–85 minutes. The test is adaptive...". "You can take a short break between parts." |
| 2.5 | Save and resume wording | "Your progress is saved on our servers after every answer. You can leave between parts and continue later from any device with the same account. A question or recording that is in progress must be finished first." |
| 2.6 | Notes list | Headphones/speakers, microphone, "Reading and Listening answers are scored automatically", and "Speaking and Writing are assessed automatically. A response that is unusual or fails technically may be reviewed by a person." There is no "Dr Hesham's team" line anywhere. |
| 2.7 **B** | Account B | "Extra time has been approved for your account (+N% on timed sections)." |
| 2.8 | Account with earlier results | A link "N previous result(s)" to the history page, with "Starting a new test creates a fresh attempt and your history keeps every attempt." |
| 2.9 | Button | One **Check my device and start** button; it opens the readiness check (no attempt is created yet). |

## 3. Device readiness check and tutorial

About a minute each. Nothing in this section is scored.

| # | Check | Expected |
|---|---|---|
| 3.1 | Open the check | "Check your device" with four rows: Browser, Connection, Sound, Microphone. Browser and Connection finish by themselves with a pass / warning / problem icon and a plain message. |
| 3.2 | Connection (failure injection, desktop) | Normal network: "Your connection is good (N ms to reach the server)." Chrome DevTools > Network > Slow 3G: a warning "Your connection is slow (N s to reach the server)." Offline: "You appear to be offline." with a fix hint, a **Check again** button, and **Continue** disabled with "The test needs a connection to our server." |
| 3.3 | Sound | **Play sound-check clip** plays the real recorded clip (not a computer voice from the browser). Then **Yes, I heard it** / **No, I did not**. Yes gives a pass; No gives a problem with hints (volume, silent switch, headphones) and **Play again**. |
| 3.4 | Microphone | **Record a 3 second clip**, allow access, speak. A level bar moves for 3 s, then "Your recording was uploaded and measured (N s)." and a player to hear yourself. |
| 3.5 | Microphone, stay silent | Warning: "...We could barely hear you." with a hint to speak louder. |
| 3.6 | Microphone, block access | Problem: "Microphone access was blocked." with the fix for your browser. **Continue anyway** is offered. |
| 3.7 | Microphone upload fails (go offline just after recording) | Warning: "Your microphone worked, but the recording could not be uploaded." Record again online. |
| 3.8 | Continue button | Everything pass or warning: **Continue**. Anything else (sound or microphone not confirmed, or a problem): **Continue anyway** plus the note that Listening needs working sound and Speaking a working microphone and you will be asked to check again before each. The connection problem is the only one that blocks. |
| 3.9 | Tutorial | "How the test works" with three sections, each marked "Practice - not scored": an example question, Listening audio and timer, and your microphone. Answering the example sends nothing (Network tab shows no placement request). |
| 3.10 | Tutorial Listening | Before playing: "Timer starts when the audio begins". **Play example audio** plays the real clip and an example timer counts down from 0:30. |
| 3.11 | Tutorial microphone | The clip you recorded in 3.4 plays back. If you skipped that step, the text says so. |
| 3.12 | **Start the test** | The attempt is created (Network: `POST /v1/placement/session` with `targetGoal`, and `targetDetail` only if you typed one). "Part 1 of 5 — Language Systems" opens. |

## 4. Language Systems (Part 1 of 5)

| # | Check | Expected |
|---|---|---|
| 4.1 | Press **Start Part 1** | Question 1 appears. |
| 4.2 | Question layout | The prompt sits inside its own card. Each option is a full-width row at least 44 px tall; tapping anywhere on the row selects it and highlights it. No horizontal scroll, in portrait and landscape. |
| 4.3 | Press Next with nothing selected | "Choose an answer to continue." Stays on the question. |
| 4.4 | Select an answer, press Next | The next question loads. The counter reads "Question N" and goes up by one. |
| 4.5 | Run to the end of the part | About 12–18 questions (adaptive, so it varies), then the "Language Systems complete" screen. |
| 4.6 | Reload the page mid-part | A "Welcome back" card names Language Systems; **Continue** returns you to a question, not the overview, and answered questions are not asked again. Note whether the question number restarts. |

## 5. Reading (Part 2 of 5)

| # | Check | Expected |
|---|---|---|
| 5.1 | Open a Reading unit | A "Read the text" card above the question cards. Text wraps, long words break, and it reads comfortably at phone width. |
| 5.2 | Question numbering | A text with several questions shows "Questions N–M". |
| 5.3 | Submit with one question unanswered | Button reads "Submit answers". Message: "Answer every question in this set before continuing." |
| 5.4 | Answer all, submit | The next text loads. |
| 5.5 | Finish the part | "Reading complete" screen (see section 11). |

## 6. Listening: audio check, autoplay, replay, failure

| # | Check | Expected |
|---|---|---|
| 6.1 | Audio Check screen ("Check Audio" from the Reading transition) | Heading "Part 3 of 5 — Listening". Text: "The audio will start automatically after you begin. Questions are visible while you listen." An "Audio check" box with **Play sample**, and "Each recording can be played a limited number of times; the audio card shows how many plays you have left. A replay never lowers your result." |
| 6.2 | Press Play sample | You hear the same real sound-check clip as in 3.3 (never a computer voice), and can set a comfortable volume. If it cannot play: "We could not play the sample on this device. You can still continue, but please check your sound." with **Try again**. Note it. |
| 6.3 | Press Start Listening | The first unit shows "Loading audio…" then "Playing — listen carefully". The audio **starts by itself**, with no extra tap. Questions are visible under the audio card. Record per device: autoplay worked (yes/no). |
| 6.4 | Tap-to-start fallback | If the browser blocks autoplay, the audio card says "Tap to start the audio" with a large **Tap to start audio** button. Tapping it plays the clip. Not a failure by itself, but record device, OS and browser: after the Start Listening tap autoplay is expected to work. |
| 6.5 | Playback quality | Audio is audible and clear. The "Audio progress" bar moves from left to right. Never silent with a frozen bar. |
| 6.6 | Replay counter | A "Plays left: N of M" line is visible in every phase (loading, blocked, playing, finished); M comes from the unit (normally 2). At the end: "Audio finished" and **Play again (N left)**; it replays from the start. After the last allowed play there is no replay button and the line reads "No plays left for this recording. Answer from what you heard." The audio area does not change height between phases (no jump). |
| 6.7 | Later units | Units 2, 3 and on start automatically, with no tap (Start Listening unlocked audio for the whole part). |
| 6.8 | Timer starts only when audio plays | While the audio card says "Loading audio…" the timer area reads "Timer starts when the audio begins". The countdown appears only once playback starts. Desktop: DevTools > Network > Slow 3G makes this easy to see. |
| 6.9 | Failed audio becomes a replacement item (desktop, throwaway attempt) | Chrome DevTools > Network > Network request blocking: add `*placement/audio*`, then start a Listening unit. You see "Technical audio problem — loading a replacement item. This item will not be scored." and the app moves on to another unit without hanging, marking nothing wrong. While the block stays on, each replacement fails too, and the third failure ends Listening with no level by design ("Not enough evidence yet" on the result). Remove the block afterwards. |
| 6.10 | Reload mid-Listening | You return to the Audio Check screen (autoplay needs a fresh tap; there is no "Welcome back" card for this part), not into a half-played unit. Start Listening carries on. |
| 6.11 | Offline as a Listening unit loads (any device; airplane mode is enough) | "The audio could not be loaded. Check your connection, then reload the audio." with **Reload audio**. Back online, press it: the audio loads and plays. |

## 7. Dynamic timers

Timer format is m:ss next to "Question N". It turns amber at 60 s or less and red
and bold at 10 s or less. Values come from the engine's timing table (decision
D-028). Allow about 2 s difference at the start.

| Module | Start value for a standard account |
|---|---|
| Language Systems | 45 s per question, so 0:45 for a single question. It is under 60 s, so it shows amber from the start; that is expected. |
| Reading | Per two-question text, by level: Pre-A1 1:15, A1 1:30, A2 2:15, B1 2:45, B2 3:30, C1 4:00, C2 4:30. The level moves as you answer, so values differ between texts. |
| Listening | 2 x clip length + 30 s per question + 15 s, minimum 1:30 (a 60 s clip with two questions gives 3:15). Time the clip with a stopwatch. |

| # | Check | Expected |
|---|---|---|
| 7.1 | Language Systems questions | Each shows about 0:45 and counts down. |
| 7.2 | Reading texts | Each start value matches a value in the table. |
| 7.3 | Listening units | No countdown until the audio plays, then a start value near the formula. |
| 7.4 | Let one Language Systems timer reach 0:00 | The unit submits itself and the next question appears. No error banner. Only try this on Language Systems. |
| 7.5 | Reload with about 30 s left on a question | The timer resumes from the time left, not from the full allowance. |
| 7.6 | Safari (D2, D3) | Every question shows a real m:ss timer, never blank or "NaN". |
| 7.7 **B** | Repeat 7.1–7.3 on Account B | The test overview first shows "Extra time has been approved for your account (+N% on timed sections)." Start values are longer than Account A's for the same module and level: the standard value x (1 + N/100). Record N and the values. Speaking "Planning time" and Writing time limits should also be longer by N%; Speaking response caps stay the same. If the screen does not show those, record it. |
| 7.8 | Account A: look for any way to turn extra time on | None. No extra-time or accommodation control on the goal step, overview, readiness check or any test screen. |

## 8. Speaking: recording, two attempts and upload

| # | Check | Expected |
|---|---|---|
| 8.1 | Microphone check ("Continue to Speaking", then the "Part 4 of 5 — Speaking" screen) | Text: "8 responses. You will see planning/response time for each task, and you can record each response up to two times." Press **Check microphone**, allow access, speak. The level bar moves for about 4 s, then "Your microphone is working." |
| 8.2 | Stay silent during the check | "We could not hear you. Check your microphone and try again — you can still continue." |
| 8.3 | Block microphone access, then check | "Microphone access was blocked. Allow it in your browser settings to record your responses." After allowing it in site settings, the check passes. |
| 8.4 | First task screen | "Response 1 of 8", "Attempt 1 of 2", and a task card with the prompt and "Planning time: N s · Response time: up to N s". Under the Start button: "You can record this response up to 2 times. The recording you submit is the one that is assessed." The engine sets planning of 10–30 s and response caps of 20–90 s depending on the task type (D-028). If planning time is missing, or every task says "up to 60 s", record it: the engine's timing did not reach the screen. |
| 8.5 | Press Start planning time | "Planning time — recording starts automatically in N s." counting down; recording starts by itself at zero. **Start recording now** skips the wait. If a microphone permission prompt appears again, note the device. |
| 8.6 | Recording | "Recording — N s left" with a pulsing dot. **Stop recording** ends it early; at zero it stops on its own. |
| 8.7 | After recording stops | "Saving your recording…", then a playback control that plays your voice, complete and audible, with **Submit response** and **Record again**. Network: one `POST /v1/placement/upload` (fields file, sessionId, taskId) returning 2xx with status `uploaded` and attempt 1 of 2. |
| 8.8 | Press Record again | The label reads "Attempt 2 of 2 (last)". The new recording replaces the first and uploads on its own (attempt 2 of 2). |
| 8.9 | After the second attempt | **Record again** is gone and the text reads "You have used both recordings for this response, so Record again is no longer available. Your last recording is the one that is submitted." |
| 8.10 | Submit response | "Saving your response…", then the next task with the banner "Response saved. It is being assessed." and "Response 2 of 8", "Attempt 1 of 2". After the last one: "Speaking complete". 'Assessing' never looks like an error. The submit (`.../speaking/.../submit`) returns 2xx. Any 415, 4xx or 5xx fails the row. |
| 8.11 | Browser formats | Chromium browsers (Chrome, Android Chrome, Samsung Internet) normally record webm (Opus). Safari normally records mp4 (uploaded as .m4a); a newer Safari may pick webm. Every format must upload and submit cleanly. Note the browser and version. |
| 8.12 | Retry state (failure injection) | Record, go offline just as it stops. You see "We could not upload your recording. Your recording is still saved on this device. Retry upload." Playback still works and the primary button reads **Retry upload**. Go online, press it: the recording uploads without re-recording, then **Submit response** appears. Retrying does not use up your second attempt. |
| 8.13 | Reload between uploading and Submitting | You return through the microphone check to the same response. The attempt label still counts the recording already uploaded (for example "Attempt 1 of 2" with "Your last recording is saved. You can submit it now."); **Submit response** works and **Record again** is offered only if an attempt is left. |
| 8.14 | Reload mid-Speaking after some responses were submitted | The submitted responses are not offered again; "Response N of M" counts the ones left. |
| 8.15 | Leave guard (desktop) | While planning, recording or uploading, the header **Back** / **Dashboard** opens "Leave this part?" with Stay and Leave. Closing the tab or reloading shows the browser's own confirmation. |

## 9. Writing: three tasks and autosave

| # | Check | Expected |
|---|---|---|
| 9.1 | Continue to Writing | "Task 1 of 3" (never a fourth or unscored task). Each task card shows the prompt and "Time limit: about N minutes · Aim for at least N words". If that line is empty, record it. |
| 9.2 | Type in the editor | The word count updates ("N words", plus "· X more suggested" until the minimum). On a phone the keyboard does not hide the editor, and you can scroll to Submit. |
| 9.3 | Pause typing for 1–2 s | "Saving draft…", then "Draft saved HH:MM". |
| 9.4 | Reload after "Draft saved" (normal window) | A "Welcome back" card names Writing; **Continue** returns you to the task and your text is in the editor. The copy is kept on the device; a private window may not keep it. |
| 9.5 | Offline (failure injection) | Go offline and keep typing. After 1–2 s: "Not saved to the server yet — kept on this device, retrying as you type". Text is not lost. Go online and type one more character: "Draft saved HH:MM". |
| 9.6 | Submit response | Disabled until there is at least one word. Submitting opens "Task 2 of 3" with an empty editor and the banner "Response saved. It is being assessed."; the last task goes to the assessing screen ("Being assessed - your result appears in a moment." / "This page updates by itself."). Submitting offline shows "Could not submit your response — your text is still here. Please try again." and keeps the text. |
| 9.7 | Reload after submitting Task 1 | Task 1 is not offered again; you come back to "Task 2 of 3". |
| 9.8 | Countdown | A countdown runs per task; at 0:00 the text is submitted by itself. |
| 9.9 | Leave guard (desktop) | The header **Back** / **Dashboard** opens "Leave this part?"; closing or reloading the tab shows the browser's confirmation. |

## 10. Save & exit, leave guard and resume

| # | Check | Expected |
|---|---|---|
| 10.1 | "Language Systems complete" screen | Besides **Continue to Reading** there is a secondary **Save & exit** and the line "Your progress is saved. Come back any time from your dashboard." Press it: you land on the dashboard, where the placement card says "In progress" with **Continue**. |
| 10.2 | "Reading complete" screen | Same: **Check Audio** and **Save & exit**. |
| 10.3 | "Foundation section complete" screen | A "Core checkpoint" label above the heading, the foundation profile card, **Continue to Speaking** and **Save & exit**. |
| 10.4 | "Speaking complete" screen | **Continue to Writing** and **Save & exit**. |
| 10.5 | No Save & exit during an item | None of these has a Save & exit button: a question, a Listening unit, Speaking planning or recording, a Writing task. |
| 10.6 | Leave guard on a question | In the middle of a question the header **Back** / **Dashboard** opens "Leave this part?" with Stay and Leave. Closing or reloading the tab shows the browser's own confirmation. |
| 10.7 | Resume on the same device | After 10.1 reopen `/placement-test`: "Welcome back" naming Reading, with **Continue to Reading**. After 10.2: the Audio Check. After 10.3: the Microphone check. After 10.4: "Welcome back" naming Writing. |
| 10.8 | Resume on another device | Sign in to the same account on a second device or browser. `/placement-test` and the dashboard card offer the same attempt and the same resume screen. |
| 10.9 | Resume without this browser's saved data | Clear this site's data (or use another browser profile), sign in, open `/placement-test`: the attempt is still found. The server, not local storage, decides. |
| 10.10 | A stale attempt (failure injection, desktop) | With no unfinished attempt on the account, set Local storage `oet_placement_active_session` to a made-up id and reload `/placement-test`: "Your previous attempt is no longer available" with **Start a new attempt** and **View result history**. It must not silently show the overview. |
| 10.11 | All parts done, still assessing | Reopen `/placement-test`: the assessing screen ("Being assessed - your result appears in a moment."), not an earlier part. |

## 11. Section transitions and the "Part X of 5" header

Tick these while you work through sections 4–9.

| # | Check | Expected |
|---|---|---|
| 11.1 | Overview screen | See section 2. |
| 11.2 | Header on every part screen | "Part X of 5 — Name", "N of 5 parts complete" and a progress bar. At 640 px wide and up a five-step list shows a check mark on finished parts; on a narrow phone it is hidden (expected). No header on the goal step, overview, readiness check, tutorial or final profile. |
| 11.3 | Every transition button works on the first tap, and the new part opens at its top. | See the table below. |
| 11.4 | Rotate the phone and back on any screen | The screen and your progress are unchanged. No horizontal scroll anywhere. |

| After | Heading | Text | Buttons | Header reads |
|---|---|---|---|---|
| Tutorial | Part 1 of 5 — Language Systems | Grammar and vocabulary in context. Approx. 8–12 minutes. | Start Part 1 | Part 1, 0 of 5 complete |
| Language Systems | Language Systems complete | Next: Reading — approx. 10–15 minutes. | Continue to Reading, Save & exit | Part 1, 1 of 5 complete |
| Reading | Reading complete | Next: Listening. Please use headphones if available. | Check Audio, Save & exit | Part 2, 2 of 5 complete |
| Audio Check | Part 3 of 5 — Listening | (see 6.1) | Start Listening | Part 3, 2 of 5 complete |
| Listening | Foundation section complete (label: Core checkpoint) | Language Systems, Reading and Listening are done. Next: Speaking. You will check your microphone first. Includes a "Your foundation profile" card. | Continue to Speaking, Save & exit | Part 3, 3 of 5 complete |
| Mic check | Part 4 of 5 — Speaking | (see 8.1) | Start Speaking | Part 4, 3 of 5 complete |
| Speaking | Speaking complete | Next: Writing — 3 tasks. Desktop/laptop recommended for longer upper-level responses. | Continue to Writing, Save & exit | Part 4, 4 of 5 complete |
| Writing | Being assessed - your result appears in a moment. | See section 12. | Save & exit | Part 5, 5 of 5 complete |

The foundation profile card (after Listening) shows Reading and Listening levels;
Speaking and Writing read "Not taken yet".

## 12. Assessing and the final result

| # | Check | Expected |
|---|---|---|
| 12.1 | After the last Writing task | "Being assessed - your result appears in a moment." with "This page updates by itself.", a spinner, a progress bar and lines such as "Speaking: 3 of 8 assessed" and "Writing: 1 of 3 assessed", plus **Save & exit**. It reads as normal waiting, never as an error. After about 3 minutes it becomes "Still assessing your responses" with **Keep waiting**, **Show results so far**, **Save & exit** and a link to your test history. |
| 12.2 | Wait | Network: `.../result/status` repeats about every 3 s. When it reports assessed, the result opens by itself (a `.../result/full` request follows). |
| 12.3 | Still waiting after about 3 minutes (if it happens) | "Still assessing your responses", with **Keep waiting**, **Show results so far** and **Save & exit**. |
| 12.4 | A result that is still being assessed | The header badge "Being assessed", a banner "Being assessed - your result appears in a moment. This page updates by itself.", and each unfinished tile reads "Being assessed". When the assessment finishes the tiles fill in without a reload. |
| 12.5 | Card header | "Indicative CEFR Placement Estimate · Diagnostic English Profile", title "Your placement profile", and "Confidence: Low" or "Confidence: Moderate". Never "High". No percentages in the confidence text. |
| 12.6 | Skill tiles | Four tiles only: Reading, Listening, Speaking, Writing. Language Systems is not a fifth tile. |
| 12.7 | A measured skill | A level such as "B1", or a range such as "B1–B2", with short "You can" and "Focus next" lists (three items at most each). |
| 12.8 | Skill details | A "Skill details" section: for each skill, sub-skill rows with a label, a three-segment bar and one of Strength, Developing, Priority or Not enough evidence, plus "based on N items" (Reading, Listening) or "based on N tasks" (Speaking, Writing). |
| 12.9 | Strengths and priorities | "Your strengths" and "Your priorities" lists. |
| 12.10 | Action plan | "Your action plan": numbered steps, each with a title, one line of detail and a skill label. |
| 12.11 | Goal guidance | "Guidance for your goal": the goal you chose in 2.1, "Your target: <your text>" if you typed one, numbered steps and a note. It states that the target changes only this guidance. |
| 12.12 | Speaking or Writing queued for a person | Only when the engine says so: the tile reads "Queued for human review" with "This response is queued for human review and is not yet scored. It is added to your profile when that is done." No level, no score, no error. A "Partial profile" badge shows while any of the four is not measured, and the headline reads "Overall profile shown once all four skills are measured". Nothing mentions Dr Hesham's team. |
| 12.13 | Missing evidence | "Not enough evidence yet" with a reason, or "Not taken yet" for a part that was skipped. Never a default level. |
| 12.14 | Grammar and Vocabulary | A separate section titled "Grammar & Vocabulary diagnostics": "A diagnostic from Part 1. It guides your study plan and is not part of the skill levels above." Grammar and Vocabulary each show "(X of Y correct)" with Strengths and Priorities. |
| 12.15 | About this estimate | A short list of the reasons behind the Low or Moderate confidence, in plain words. |
| 12.16 | Wording | None of these anywhere: "validated", "certified", "CEFR-aligned", "your level is", "High confidence", a predicted exam score, an IELTS band, a TOEFL or PTE score or an OET grade. The word "AI" never appears. A "Next step" card shows the readiness text with its disclaimer and the retest advice. |
| 12.17 | Buttons | **View result history** opens the history page. **Start a new attempt** returns to the goal step; the old attempt stays in history. |
| 12.18 | Layout | Skill tiles stack in one column on a narrow phone and sit two across at 640 px wide and up. |
| 12.19 | Older result without the new sections | Open a result taken before this release (history): it shows the tiles, diagnostics and next step, with no skill details, strengths, priorities, action plan or goal sections, and no errors. |

## 13. Test history and result page

| # | Check | Expected |
|---|---|---|
| 13.1 | Open `/placement-test/history` (or **View result history**) | The attempt you just finished is listed: "Attempt of <date>", a status line ("All four skills measured" or "Partial profile"), "Method version <version>", a confidence badge, a "Goal: <goal>" badge, the headline when there is one, and four chips: "Reading B1", ... or "Reading: Not measured". |
| 13.2 | Second attempt | Under "Change since your previous attempt (<date>)": lines such as "Reading up from A2 to B1", "Writing unchanged", "Speaking: first measurement". A skill that cannot be compared reads "not enough evidence to compare". |
| 13.3 | An attempt still being assessed | A "Being assessed" badge. Opening it shows the assessing state, and it fills in by itself. |
| 13.4 | Advice | A one-line retest advice on the row, and under the list "Retest after focused study. A retake gives you a fresh attempt, and your history keeps every attempt." |
| 13.5 | Buttons | **View result** opens the result; **Retake** opens `/placement-test`. |
| 13.6 | New account with no attempts | "No placement attempts yet. Start the free placement test and your results will be saved here." |
| 13.7 | Press View result | `/placement-test/results/<id>` shows the same report as section 12 under the title "Your placement result", with **Retake the placement test**, "Back to your placement history" and the retest note. |
| 13.8 | Compare with the profile you saw at the end of the test | Same levels, badges and diagnostics. |
| 13.9 | Overview when history exists | A link "N previous result(s)" to the history page. |
| 13.10 | Open a result URL while signed in as a different learner | "That result does not exist or belongs to another account." with a link back to the history. |

## 14. Dashboard card and sidebar item

| # | Check | Expected |
|---|---|---|
| 14.1 | Account A, desktop sidebar and phone menu | A "Placement Test" item opens `/placement-test` and is highlighted while you are on it. |
| 14.2 | Account C (outside the allowlist) | No sidebar item and no dashboard card. `/placement-test` says "Placement test unavailable". |
| 14.3 | Card, no attempt yet | Status "Not started", title "Free English placement test", "About 60–85 minutes", "Headphones", "Microphone", button **Start Placement Test**. |
| 14.4 | Card, attempt in progress | Status "In progress", title "Continue your placement test", "Your answers are saved. Pick up where you left off.", button **Continue** (and **View Placement Test Results** if an earlier result exists). |
| 14.5 | Card, finished | Status "Completed" or "Partial result", title "Your placement test results", **View Placement Test Results** and **Retake**. |
| 14.6 | Card, latest result still being assessed | Status "Being assessed", title "Your placement test is being assessed", **View Placement Test Results**. |
| 14.7 | "In progress" on another device | The card is driven by the server: a second device or browser signed in to the same account also shows **Continue** for the same attempt. |
| 14.8 | Phone bottom navigation | Each slot opens the page it is labelled with (the sidebar item did not shift any slot). |

## 14A. Admin and operations (run once, signed in as an admin)

| # | Check | Expected |
|---|---|---|
| 14A.1 | Admin > Review > Quality > Placement | The **Operations** card loads: Enabled, Beta only (allowlist size), Retention days, ruleset version `2.0.0-beta`, method version `2.1.0-beta`, Engine ready, Manifest checksums, Speaking / Writing rater configured. A failed load shows an error on that card only. |
| 14A.2 | **Run self-check** | Every check green, including taxonomy (six traits), claims, frozen result, retention and history-comparability checks. |
| 14A.3 | Admin > Runtime settings > Placement test | Placement enabled, Beta only, Beta emails and Retention days are editable. Beta emails may be separated by commas, semicolons or line breaks. Save a Retention days value (for example 90): the Operations card shows the same number after a refresh. A value outside 7-730 is refused. The rater, listener, backup listener and second-rater models/efforts are on Admin > Settings > All backend tunables > Placement. |
| 14A.4 | After a full candidate attempt | Operations: pending tasks 0; median and p95 seconds from submission to rating are filled; cost per completed attempt is filled (recorded at the OpenCode row's per-token price). A Speaking recording is heard by MiMo V2.6 Flash and rated by DeepSeek V4.1 Flash: press **Check OpenCode**, **Check Writing rating**, **Check Speaking rating** and **Check second rater** on the Operations card and expect four Passed rows, then check the first real recording reaches a rating. While the provider has a temporary problem, responses show as waiting for the automatic retry (every 15 minutes) instead of going to review. |
| 14A.5 | A response queued for review (no rater key, or a bad recording) | It appears in the review queue with its reason. Open it, record a **human score** (six traits for the module): the queue entry disappears and the candidate's result updates. |
| 14A.6 | **Rescore** a task | The task is re-rated, its queue entry disappears, the new rating shows the current rubric version (the rescore form has no rubric field). |
| 14A.7 | Play a candidate recording in the console | It plays. (Playback, rescore and human score are audited; ask the developer for the audit entries if you need to see them.) |
| 14A.8 | Admin alert center (`/admin/system/health?view=alerts`) | No placement alert while healthy. Turn the placement flag on without a Speaking rater key: a "rater not configured" warning appears. |
| 14A.9 | Inventory | Empty cells, thin cells, duplicated constructs, repeated topics, parallel-form depth, the task-type matrix, over-represented domains and the Listening voices note are all shown; the sub-skill matrix shows explicit zeros; the "thin bands" KPI agrees with the list. |
| 14A.10 | History | Two attempts under different method versions: Reading and Listening still show up / down / same; Speaking and Writing show "not compared" with the reason. |
| 14A.11 | Delete a TEST learner account (self-service delete, or admin permanent delete) | Their placement recordings, attempts, results and grants are gone (the admin delete report lists `PlacementEngineSession` and `PlacementResult`). Never use a real learner. |
| 14A.12 | Admin > Placement > Content packs | Five packs are listed (`ls-blueprint-1`, `rd-parallel-1`, `wrt-form-b`, `lsn-parallel-1`, `spk-form-b`), each "loaded" with its review record (`expert_signoff: pending`); none is "skipped". **Switch off** one pack (for example `rd-parallel-1`): its items drop out of the band table's active counts after a refresh; **Switch on** restores them. A switch applies to attempts started after it. |
| 14A.13 | Retest, Writing | As a TEST learner finish one attempt, then start a second one: the second attempt's three Writing tasks are the other set (different prompts, the same three task types). Reading and Language Systems prefer questions the first attempt did not show. |
| 14A.14 | Admin > Placement > Listening audio and accents | The Listening recordings, the heard Speaking prompts and the pack recordings ("Waiting for audio") are listed. Without an ElevenLabs key the card says so. With a key: open one shipped recording, choose a voice for each speaker and an accent, **Make the clip**; it appears as "Pending" with a player. **Approve** stays disabled until "I listened to the whole clip" is ticked. |
| 14A.14b | **Make every clip** (the bulk run) | With the ElevenLabs key set, choose one or two voice sets (an accent and a voice for speakers A and B) and press the button: the page works through the recordings that had no audio (two at a time, with a count) and ends with "Finished". It **never approves**: each new clip is pending in the list below. Listen to each one (the whole clip) and press **Approve for candidates**. A clip nobody listened to is never served. Stopping the page mid-run and pressing the button again continues where it stopped. |
| 14A.14c | Clips approved without listening | Any clip approved without the "I listened" confirmation (the retired bulk-approve run) is tagged **Approved without listening - not served**. It is not played to candidates: the recording keeps its shipped voice, and a pack recording stays held. Listen to it and approve it properly. |
| 14A.15 | An approved clip is what a candidate hears | After approving a clip of a shipped Listening recording, a new attempt that reaches that recording plays the approved clip (the same clip after a reload). **Withdraw approval** returns it to the shipped voice. |
| 14A.16 | Held-back packs | `lsn-parallel-1` and `spk-form-b` are served only once each recording has a clip a person listened to and approved; the audio card lists every recording still waiting and the self-check lists pack stimuli as waiting. Speaking set B is offered on a route only after all four heard prompts of that route have such a clip; a retest on that route is then asked the other eight questions. Do not withdraw an approval while someone is mid-test on that prompt: that attempt would have no audio for it (report it as a technical issue). |
| 14A.17 | Exposure | After real traffic the Item exposure block lists the attempts counted, never-served items and any "hot" item (met by 35 percent or more of the attempts once 20 attempts back the figure). |

## 15. If something fails: what to capture

| Capture | How |
|---|---|
| Row number and device code | For example "8.12, D3". |
| Device | Model and OS version (for example "iPhone 15, iOS 18.x"). |
| Browser and version | Chrome: chrome://version. Safari: Safari > About Safari (macOS) or the iOS version. Samsung Internet: Settings > About. |
| Screenshot or screen recording | The whole screen, including the clock. |
| Time | Local time and time zone, within a minute. |
| Account | The email used and whether it was Account A, B, C or D. |
| Session id | Desktop: DevTools > Application > Local Storage > `oet_placement_active_session` (kept until you start a new attempt). On a phone without DevTools, the account email and the time are enough to trace it. |
| Console | Screenshot of red errors (Chrome DevTools; Safari > Develop > Show Web Inspector; iPhone via a Mac with Settings > Safari > Advanced > Web Inspector on; Android via chrome://inspect over USB). |
| Network status | Method, path and status code of the failing request (for example `POST /v1/placement/upload 409`). Error codes you may see: `placement_attempt_limit`, `placement_stale_submission`, `placement_concurrent_update`, `placement_not_ready`, `placement_not_found`, `placement_audio_unavailable`. **Do not share HAR files or screenshots that show the Authorization header or a token.** |

## 16. Results grid and sign-off

| Group | D1 Chrome | D2 Safari Mac | D3 Safari iPhone | D4 Chrome Android | D5 Samsung |
|---|---|---|---|---|---|
| 1 Sign-up and entry | ☐ | ☐ | ☐ | ☐ | ☐ |
| 2 Goal and overview | ☐ | ☐ | ☐ | ☐ | ☐ |
| 3 Readiness check and tutorial | ☐ | ☐ | ☐ | ☐ | ☐ |
| 4 Language Systems | ☐ | ☐ | ☐ | ☐ | ☐ |
| 5 Reading | ☐ | ☐ | ☐ | ☐ | ☐ |
| 6 Listening audio | ☐ | ☐ | ☐ | ☐ | ☐ |
| 7 Timers (7.7 with Account B) | ☐ | ☐ | ☐ | ☐ | ☐ |
| 8 Speaking | ☐ | ☐ | ☐ | ☐ | ☐ |
| 9 Writing | ☐ | ☐ | ☐ | ☐ | ☐ |
| 10 Save & exit and resume | ☐ | ☐ | ☐ | ☐ | ☐ |
| 11 Transitions and header | ☐ | ☐ | ☐ | ☐ | ☐ |
| 12 Assessing and final result | ☐ | ☐ | ☐ | ☐ | ☐ |
| 13 History and result page | ☐ | ☐ | ☐ | ☐ | ☐ |
| 14 Dashboard card and sidebar | ☐ | ☐ | ☐ | ☐ | ☐ |
| 14A Admin and operations (desktop admin, once) | ☐ | n/a | n/a | n/a | n/a |

| Sign-off | |
|---|---|
| oetwebapp commit tested | |
| Tester and date | |
| Failures (row, device, note) | |
| Final approval for broad student access (yes / no) | |
| Approved by and date | |

Until "yes": `Placement.BetaOnly` stays on and oetwebsite #2 stays unmerged.
