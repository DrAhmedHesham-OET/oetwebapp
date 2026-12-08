# Mock Exams and Tutor Book: close-out matrix (9 Dec 2026)

Answer to the internal close-out brief "Mock Exams & Tutor Book, Close-out and acceptance v1.0" (8 Dec 2026).
Release position is unchanged: the Mock Examination Centre stays `staff_only` for testing and Coming Soon for everyone
else; the Tutor Book digital edition stays locked (`tutor_book.digital_released` off).

Status values: **PASS** (proven on production with the evidence named), **FAIL**, **BLOCKED** (waits on an owner
decision or input), **NOT VERIFIED** (not proven; the next action says who can prove it). Every live check ran on
production through the manual workflow `report-30nov-qa` with disposable synthetic accounts that were purged afterwards;
no real customer, real card or real credit purchase was used. Automated QA does not exist in CI (owner directive
2026-10-06); these are owner-ordered manual harness runs.

## Evidence index

| Ref | What | Result |
| --- | --- | --- |
| Run 47885507600 (7 Dec) | Staff-only release gate, roles, public surfaces, ledger grant | 28/28 |
| Run 48044456619 (8 Dec) | First full sitting, Personal Writing + Real Mentor | 41/41 |
| Runs 48117602506, 48129513084 (8 Dec) | Four-route run; found the Mock-only Writing refusal, the gateway debit and a reminder race | failed, fixed in 71e279314 and 38ea3e062 |
| Run 48157171470 (8 Dec) | Four routes, three fault stages, concurrency, booking, reminders, forfeit, overdue alert, e-mail, PDF, Tutor Book offer | 175/175 |
| Run 48178730648 (9 Dec) | Tutor Book close-out, first run: add-on price set to £25; found that an approved bank-transfer order recorded no digital reservation | 13/17, fixed in bdf2e12ed |
| Run 48180891660 (9 Dec) | Tutor Book close-out rerun after the fix: simulated £45 transfer, reservation, duplicates | 15/15 |
| Commits | 83a295611 (v1.2 build), 3aacc3b22, 4bad70b43, 71e279314 and 38ea3e062 (Mock-only Writing funding), dead8803f, 5eb189acd, d8db5992a, bdf2e12ed (this close-out) | deployed |

Check ids below (W4, SM-W6 and so on) are the harness lines in the run log. Route prefixes: none = Personal Writing +
Real Mentor, `SM` = Standard + Real Mentor, `SV` = Standard + Virtual, `PV` = Personal + Virtual, `INV-A/B/C` = fault
during Listening / after the written exam / after mentor booking, `CC` = concurrency.

## 1. Navigation (CLOSE-OUT / 01, section 2)

| Item | Status | Evidence | Remaining defect / next action | Owner |
| --- | --- | --- | --- | --- |
| Mock Exams after Speaking, before Recalls, Coming Soon pill | PASS (code) | `components/layout/sidebar.tsx`, 83a295611 | Screen check below | Claude |
| Tutor Book after Recalls, before Course Materials, Coming Soon pill | PASS (code) | same | Screen check below | Claude |
| Legacy Mocks menu entry and shortcuts removed | PASS (code) | menu 83a295611; last two shortcuts (AI Conversation empty state, Listening test rules) removed in dead8803f | none | Claude |
| `/mocks` still opens for learners with practice-mock history or entitlement; others go to the skill hub | PASS (code), NOT VERIFIED (screen) | 83a295611 | Open `/mocks` as a learner who owns a practice mock | Owner / QA |
| Free Practice entry kept in place | PASS (code) | `learner-dashboard-shell.tsx` unchanged | none | Claude |
| Old practice entitlements, attempts, results and source papers untouched | PASS | no migration or data change touches them | none | Claude |
| Web, desktop and mobile screens, with screenshots | NOT VERIFIED | Desktop and phone apps load the same web build, so the same menu ships to all three | Capture the three menus as an eligible learner. I cannot sign in to production screens with a password, so screenshots are an owner / QA step | Owner / QA |

## 2. Progressive results (CLOSE-OUT / 02)

| Item | Status | Evidence | Remaining defect / next action | Owner |
| --- | --- | --- | --- | --- |
| No result or answer key during timed Listening, Reading, Writing; timer, autosave, order kept | PASS | 48157171470: L1-L4, R1-R4, `*-L2`/`*-R2` review locked, W1 reading time, W2 autosave; 48044456619 X4 strict order | none | Claude |
| Real Mentor: Listening and Reading /500 with grade straight after the written exam; Writing and Speaking pending | PASS | W4 (Listening 30/42 = 350 B from the approved key), W5 canonical record, W6 | none | Claude |
| Real Mentor: appointment and join information shown | PASS | S1-S4, B2 real Zoom meeting; booking card shows the Join button from 15 min before; Speaking part shows "Booked: <date>" (dead8803f) | Screen check | Claude |
| Virtual route goes straight to the two-card session, nothing interrupts | PASS | SV-V1, SV-V3, SV-V4, PV-V2, PV-V3 | none | Claude |
| Writing ready: Standard 15 min, Personal 24 h with written and voice feedback, not waiting for Speaking | PASS | SM-W5-W7 (released 15 min after submission), A1-A8, PV-A2-A4 | none | Claude |
| Speaking ready: Real Mentor deadline from appointment END | PASS | S9 (run used a 15 min setting; production default is the admin tunable) | none | Claude |
| Speaking ready: Virtual within 15 min of a real session | NOT VERIFIED | Virtual sessions were closed by the admin in the run; no live voice session | One real microphone session per profession | Owner / QA |
| All four ready: result published automatically; dashboard, e-mail with graph, Statement PDF | PASS | P1-P11, P8 e-mail status `sent` once | Inbox rendering of the e-mail not seen | Owner / QA |
| Fast route 15-20 min from the last sub-test | NOT VERIFIED | needs a real virtual Speaking session | as above | Owner / QA |
| Four status cards, progress timeline, deadlines, next action, no fake zero | PASS (code) | four part cards with status, time left, "Expected by", overdue note, Open/Continue; progress timeline added in d8db5992a (Score ready / Submitted / Pending / Booked); W6 and PV-V2 prove no score is shown before release | Screen review | Claude |
| Forfeited Speaking gives an explicitly incomplete summary | PASS | SM-F1-F8, SV-V7-V8, PV-V5 | none | Claude |
| One canonical record for grades, graph, dashboard, history, e-mail, PDF; L/R against the approved key and calibration | PASS | L0, R0, W4, W5, P2b, P9, P10, SC1 scoring self-check | none | Claude |
| Unmistakable unofficial Mock label | PASS | P11 statement line "practice mock only, not an official OET result"; sitting page line added in dead8803f | none | Claude |

## 3. Acceptance gates (CLOSE-OUT / 03)

| Gate | Status | Evidence | Remaining defect / next action | Owner |
| --- | --- | --- | --- | --- |
| P0 Four routes: Personal + Mentor to final result | PASS | 48157171470 X, L, R, W, A, S, P (and 48044456619) | none | Claude |
| P0 Four routes: Standard + Mentor | PASS to Writing score; final four-score result NOT VERIFIED | SM-W6/W7 Writing 190 D released, then the forfeit path SM-F1-F8 | One Standard + Mentor sitting to a full result (same Speaking pipeline as the PASS row) | Owner / QA |
| P0 Four routes: Standard + Virtual and Personal + Virtual with real microphone, profession two cards, real SLA | NOT VERIFIED | SV and PV reach the exam-centre Speaking session (SV-V3) and an incomplete summary; no real voice session | One real virtual session per route and profession, timed | Owner / QA |
| P0 Mock-only Standard Writing: no subscription, no Writing credits, funded by the Mock unit, no extra debit or refusal | PASS | SM-W6/W7 and SV-V7 on disposable learners with no package; P7 one unit spent; fixes 71e279314 (plan refusal) and 38ea3e062 (gateway debit) | none | Claude |
| P0 Failed-letter retry is safe | PASS (code), NOT VERIFIED (live) | admin "Retry Writing assessment" re-queues the same reserved `mec:` key funded by the same unit; a learner cannot use that key (`writing_idempotency_key_reserved`) | Live proof needs a deliberately failed grade | Owner / QA |
| P0 Fault recovery at each stage incl. after booking | PASS | INV-A1-A6 (Listening), INV-B1-B6 (after written exam), INV-C1-C6 (after booking): one fresh Full Mock plus both upgrades, audit trail, second restoration refused, unseen set only, appointment cancelled by the platform | none | Claude |
| P0 Access: no public checkout or exam access in Coming Soon; direct URLs; roles | PASS | 47885507600 G1-G4, R1-R5, S1-S3, E1-E7 | none | Claude |
| P0 Exclusive unseen approved content and inventory for 1/3/5 | BLOCKED | Only hidden "[MEC TEST]" copies exist; unseen-set rule proven (INV-A6) | Owner to supply and approve the exclusive sets per profession | Owner |
| P0 Regular practice unaffected | PASS | 47885507600 P1; Centre papers are Published with Candidate visible off | none | Claude |
| P1 Zoom link, confirmations, reminders, time zones | PASS (queued/sent) | B1-B3, SM-B1 (Africa/Cairo), SM-B2/B4 | Inbox rendering not seen | Owner / QA |
| P1 Slot concurrency | PASS for one unit (CC1-CC3); NOT VERIFIED for two candidates on one mentor slot | per-mentor lock in code | Two learners booking one slot at once | Owner / QA |
| P1 Overdue alerts, reschedule, voluntary forfeit, no penalty for platform/mentor fault | PASS | O1-O2, SM-B3-B5, SM-F1-F8, INV-C6 | none | Claude |
| P1 1/3/5 purchases, premium upgrades, expiry | BLOCKED | No approved prices; products cannot be sold (47885507600 R5) | Owner approves prices, validity and upgrade prices | Owner |
| P1 No duplicate charge or debit under concurrency | PASS | CC1-CC3 | none | Claude |
| P1 Final e-mail actually delivered | PASS (SMTP `sent`) | P8, SV-V8, SM-F6 | Inbox check | Owner / QA |
| P1 PDF, graph and score equality; incomplete results | PASS | P5, P9, P10, SM-F5 | none | Claude |
| P1 Human UI review on supported devices | NOT VERIFIED | Not possible from here | Owner / QA review of candidate, mentor and admin screens | Owner / QA |

Owner decisions still required before public launch (brief section 5): 1/3/5 and upgrade prices, validity and completion
window, reschedule cut-off and no-show policy, supported devices, staffing and SLAs, scoring calibration sign-off,
exclusive content inventory, final report design, naming of the existing practice packages. Ultimate inclusion stays
deferred. The Centre is not marked ready and stays `staff_only`.

## 4. Tutor Book (CLOSE-OUT / 04)

| Item | Status | Evidence | Remaining defect / next action | Owner |
| --- | --- | --- | --- | --- |
| Page copy and four preview tiles; no best-seller claim | PASS (code) | `app/(learner)/tutor-book/page.tsx`, 83a295611 | Screen check (responsive, CTA visible) | Owner / QA |
| Live package price £45 | PASS | 48157171470 TB1; 48180891660 T1 | none | Claude |
| £45 CTA quotes the standard Tutor Book package, never the £25 add-on, full price | PASS | TB2; 48180891660 T2 | none | Claude |
| Quote, manual bank-transfer claim with a private receipt upload, admin approval with funds confirmed, package granted | PASS | 48180891660 T3-T6, T9 | none | Claude |
| One paid order = one persistent locked reservation, listed in Admin > Content > Tutor Book > Digital edition reservations | PASS after fix | 48178730648 T7/T8 FAIL (no reservation on the bank-transfer path); fixed bdf2e12ed; 48180891660 T7, T8 (£45, tutor-book, reserved) | none; no real offer order existed, so no backfill | Claude |
| Duplicate events cannot duplicate it; no second payment | PASS | 48180891660 T10 (second approval is a no-op), T11 (second order refused `tutor_book_digital_already_reserved`), T12 | none | Claude |
| Subscriber add-on is £25 now | PASS | 48178730648 P0-P3: was £32, now £25 through the audited Packages save, package copy unchanged (38 entries, 0 dropped); P4 in both runs: the Add-ons editor saves it (5eb189acd) | none | Claude |
| Receipt and invoice e-mail to the buyer | NOT VERIFIED | The run checked the claim and the grant, not the buyer's inbox | Check the receipt e-mail on the next real order | Owner / QA |
| Gateway (card) payment and paper dispatch | NOT VERIFIED | No real charge allowed | One owner test purchase if wanted; paper dispatch is a staff step from Admin > Billing > Fulfilment | Owner / QA |
| Promotion does not advertise the subscriber discount | PASS (code) | the page and Buy button carry no £25 or discount text | none | Claude |
| £32 stays deferred | PASS | no change made | Owner changes it in Admin when approved; either editor now saves it (5eb189acd) | Owner |
| Prior buyers | BLOCKED | separate owner decision | Owner decides | Owner |
| Release switch off, no AI charges | PASS | `released` false (TB1, 48180891660 T1 and T7); nothing digital opens and no AI call is made | none | Claude |

## 5. Defects found and fixed during this close-out

1. Two leftover shortcuts to the legacy Mocks page (AI Conversation empty state, Listening test rules). Removed, dead8803f.
2. The sitting page had no unofficial-score line and no Real Mentor booking line on the Speaking part. Added, dead8803f.
3. No progress timeline on the sitting page. Added, d8db5992a.
4. The live subscriber add-on was still £32, and the Pricing > Add-ons editor refused every save of it (a parent-
   eligibility add-on with an empty compatible-plan list). Validator fixed in 5eb189acd; price set to £25 on the owner's
   popup order through the Packages save (run 48178730648).
5. An admin-approved bank-transfer order from the promotion granted the Tutor Book but recorded no digital reservation (the
   plan-only approval branch never ran the checkout completion). Fixed in bdf2e12ed; proven by run 48180891660.

## 6. Screenshots

None are attached. Production screens need a signed-in learner, and I may not type a password into a production sign-in
page; the platform has no automated browser lane by owner directive. Owner / QA to capture: the learner menu (web,
desktop, phone), a sitting page after the written exam on the Real Mentor route, the result page, the Tutor Book page,
Admin > Content > Tutor Book > Digital edition reservations and Admin > Billing > Pricing.
