# Writing reliability, Listening counter and package hierarchy (5 Nov 2026)

Three owner briefs: "Writing reliability & Reading/Listening interface fixes" (3 Nov), "Listening Question Counter - Global Fix & Audit" (1 Nov) and "Package Card Visual Hierarchy & Candidate-Facing Copy" (1 Nov).

## Causes found

**Premature submission.** In the typed Writing exam, the Submit button came straight after the letter editor in the Tab order and had no confirmation. Pressing Tab (a common reflex to indent a paragraph) moved focus onto it, and the next Space or Enter submitted the letter with no prompt. This fits the report (Enter or Space while typing), but it was found by reading the code: no recorded event proves it for that one candidate, because submissions did not store what triggered them. They do now.

Two further paths could end an attempt or lose a letter:
- A device clock jump or a sleeping laptop could take the practice timer to zero and auto-submit.
- A mock whose clock was already at zero on reopening could submit before the draft had loaded, which is an empty letter. A mock's own timer submission arrived after the deadline, the server refused it as "expired", and the page retried in a tight loop.

**Fresh 45-minute timer on a submitted case.** Opening a task whose letter was already graded started a new attempt and charged for it. The attempt history links to that exam page. Production shows the result: start charges with no letter behind them, several on tasks that already had a graded letter.

## What changed

- **Allowed submission paths only.** Submit for Grading is mouse or touch only, out of the Tab order, and ignores Enter and Space. It opens the exact confirmation; `Yes, Submit for Grading` is also pointer only. Ctrl+Enter is gone. Tab inside the letter stays in the letter (Shift+Tab leaves it).
- **Server state.** The request carries `submitTrigger` (`manual_confirmed` or `timer_expired`). A timer claim with more than 60 s left on the saved clock is refused (`writing_timer_not_expired`) and the page returns to writing; a submit during the reading window is refused. The trigger is recorded as the `timer_expired` or `submit_clicked` attempt event. Pages loaded before this release send no trigger and pass as before.
- **One key per letter**, so a double click, a retry or the timer firing mid-submit all resolve to one submission.
- **Auto-save** about 2.5 s after the last edit and at most every 9 s while typing. Ordinary saves show nothing; only a save that cannot complete shows a notice. The save engine (versioned writes, retries, device copy, keepalive) is unchanged.
- **New attempts are deliberate.** A submitted letter opens in review. `Start New Attempt` shows the balance use, and only then does the eligibility call charge. In-progress drafts resume on their saved clock.
- **Independent scrolling.** From the `lg` breakpoint the case notes and the letter are two fixed-height panes, each with its own contained scroll.
- **Confidence widget removed** from Reading question controls and results. Listening never had it. Stored ratings and the API field are untouched.
- **One yellow highlighter** in the shared question-paper viewer and the practice passage. Older rectangle and freehand marks still display and can be removed.
- **Listening counter** always shows the global number out of 42; a Part A notes page shows its range (`Questions 1-12 of 42`). Part-size tiles are unchanged. Atlas Sample Test 9, whose source ends at Q36, also reads "of 42", as the brief's "always of 42" requires.
- **Package cards.** `lib/catalog-benefits.ts` derives the emphasis level, and `PackageBenefitList` renders it on every storefront surface. Copy is in the static defaults, the admin overlay and the add-on rows (migration `20270303090000`). Prices, codes and entitlements are unchanged.
- **Attempt and credit audit** on Admin > Writing (`/v1/admin/writing/attempt-audit`).

## Evidence for "Within 15 Minutes"

Grade landed after submission, typed letters, read from production on 5 Nov 2026. The candidate sees the result at the 15:00 release, so a grade landing inside 15 minutes meets the promise.

| Week of | Letters | p50 min | p95 min | Max min | Over 15 |
| --- | --- | --- | --- | --- | --- |
| 2026-10-12 | 27 | 2.1 | 2.5 | 2.6 | 0 |
| 2026-10-19 | 40 | 2.0 | 2.9 | 5.9 | 0 |
| 2026-10-26 | 31 | 1.7 | 2.6 | 2.6 | 0 |
| 2026-11-02 | 21 | 2.4 | 3.3 | 4.1 | 0 |

Earlier weeks did miss it: 2026-10-05 had 7 of 74 over 15 minutes (max 654). The result appears exactly at 15:00, so "within 15" has no margin if a page is slow to refresh.

**Open:** Paper-Based letters are not proven. Every grade row from 28 Oct to 3 Nov was rewritten by the 4 Nov read-again regrade, so those timestamps measure the regrade, not the service. No Paper letter has been submitted since. Do not treat the promise as proven for Paper until new letters are measured.

## Audit results (read-only, 5 Nov 2026)

- 275 Writing start charges on record; 37 with no letter behind them. 6 of the 37 are one test account; several others are on tasks that already had a graded letter. Use Admin > Writing > Attempt and credit audit to restore a charge.
- 39 early letters with no sign-off, of which 15 are one test batch and 3 are QA accounts. These are listed for a human decision, because a short letter can be a choice.

## Not done or not tested

Not tested - owner QA. Nothing here has been run in a browser; acceptance tests A-J and the visual checklist need real timed attempts on desktop, mobile and native apps, as does the screen recording the brief asks for.

Keyboard-only and some screen-reader users cannot submit manually under the owner's pointer-only rule; the timer still submits for them.
