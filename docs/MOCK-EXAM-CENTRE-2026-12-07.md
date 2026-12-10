# OET Mock Examination Centre - build record and handover (7 Dec 2026)

Source: owner brief "OET Mock Examination System - Infrastructure Specification" v1.0, 7 Dec 2026.
Status: **built, shipped dark, NOT live.** The release mode is `coming_soon` and stays so until the owner signs off
(brief section 15 E and section 17). Staff-only harness runs are recorded in section 7; everything else is
**not tested - owner QA**.

Addendum: owner brief "OET Mock Exams and Tutor Book - Final Implementation" v1.2, 8 Dec 2026 (sections 01-03 are
answered in sections 10-12 below; sections 04-05, the Tutor Book, in `docs/TUTOR-BOOK-DIGITAL-OFFER-2026-12-08.md`).

## 1. What it is

A separate Mock Examination Centre (MEC), apart from practice: one sitting = one Full OET Mock on computer
(Equipment check -> Listening -> Reading -> Writing -> Speaking -> Results) on an exclusive, unseen set chosen for the
candidate's profession. It has its own nav item, catalogue, dashboard, admin hub and entitlement ledger. The existing
practice mocks and the existing website "1 / 3 / 5 Full Mock" practice packages (Packages 48-50) are unchanged.

## 2. Release switch (brief section 02)

One server value drives every surface: Admin > Settings > All backend tunables > Mock Exams > **Release mode**
(`mockexams.release_mode`).

| Mode | Web app / apps | Checkout | Content and exam APIs | Ads page (go.) | Website |
| --- | --- | --- | --- | --- | --- |
| `coming_soon` (default) | Coming Soon page, nothing actionable | refused (`mock_exams_coming_soon`) | refused | Coming Soon card, no price, no link | Coming Soon block, no price, no link |
| `staff_only` | only accounts in **Staff test accounts** (`mockexams.staff_emails`) | same accounts only | same accounts only | Coming Soon | Coming Soon |
| `public` | open | open (approved price needed) | open | "OET Mock Examination Centre" card linking to the app | heading and link to the app |

Public status endpoint (no sign-in, no content): `GET /v1/mock-exams/status`. The website and the ads page read it;
the learner API, the quote and the catalogue read the same tunable.

## 3. Status by phase (brief section 15)

| Phase | Built | Not done / owner |
| --- | --- | --- |
| A. Foundation | Release mode + staff accounts; Coming Soon on web app, apps (same web app), ads page and website; products as one-off add-ons of kind `mock_exam_centre` (Draft, no price); dedicated entitlement ledger (lots + uses, advisory lock, unique per sitting/kind); data model and migration `20270327090000_MockExamCentre`; content import contract, validation and lifecycle; admin permissions `mock_exams:manage` / `mock_exams:assess`, roles Mock Exam Manager / Mock Exam Assessor | Prices and products (owner decision) |
| B. Examination | Computer-based acknowledgement; route selection (Writing Standard / Personal, Speaking Virtual / Mentor) with reservation; server-timed L and R on the existing exam players bound to a hidden `exam_centre` mock attempt (exam mode, one attempt, audio once, auto-submit); Writing with server timers (reading + writing time), autosave and auto-submit; Standard Writing through the normal Writing pipeline (mode "mock", no Writing credit); Personal Writing to Dr Ahmed Hesham with written + voice feedback; Live Virtual Patient two-card Speaking on the existing Speaking exam engine; strict order; no SAMI and no answer reveal until the sitting is final | Calibration of Mock-only content (owner/content) |
| C. Human delivery | Mentor availability (weekly rules, date overrides, time zones), slot generation shared with private Speaking so a mentor is never double-booked, booking with the verbatim policy warning, reschedule (limit + cut-off tunables), forfeit, admin rebook/close, Zoom meeting creation (switch `mockexams.zoom_enabled`), reminders, materials for the mentor, structured scoring and feedback with recorded or uploaded voice, SLA tracking and overdue alerts | Mentor roster and availability (owner/staff); Zoom switch on |
| D. Reporting | Progressive publication rules; one result record per sitting; dashboard with history and comparison; Mock-only Statement PDF; one-time result e-mail through a claimed, retried outbox; incomplete summary (Speaking forfeited / no-show) that keeps the other three scores; technical-failure invalidation that restores exactly one unit per kind used (upgrades included) | Final result-design reference (owner) |
| E. Release readiness | This document; self-describing admin hub | Approved inventory, prices, policies, owner QA and sign-off (section 8 checklist) |

## 4. Where it lives

Backend (`backend/src/OetLearner.Api/`):

- `Domain/MockExamCentreEntities.cs`, `Data/LearnerDbContext.MockExamCentre.cs`, migration `20270327090000_MockExamCentre`.
- `Services/MockExams/`: `MockExamRelease` (gate), `MockExamLedger` (units), `MockExamCommerce` (products, purchase gate,
  order grant, refund), `MockExamContentService` (import, validation, lifecycle, unseen assignment),
  `MockExamPaperAccess` (exclusive-paper access and the review lock), `MockExamService.*` (sittings, Writing, Speaking,
  assessments, results, operations, mentors, admin content), `MockExamWorker` (background loop).
- `Endpoints/MockExamEndpoints.cs`: learner `/v1/mock-exams/*`, mentor `/v1/expert/mock-exams/*`, admin
  `/v1/admin/mock-exams/*`, public `/v1/mock-exams/status`.
- Tunables: `Services/TunableConfig/Tunables.MockExams.cs` (section 6).
- Patches to existing code (each narrow, each only for `exam_centre` attempts or `mock_exam_centre` products):
  Reading/Listening attempt gates and review lock, media access for Centre papers, Speaking exam coverage and set
  exclusivity, private-Speaking slot conflicts, practice mock list and submit/cancel refusal, SAMI exam mode,
  quote/fulfilment/checkout/refund, admin add-on allocation refusal, ads landing payload.

Frontend: learner `app/(learner)/mock-exams/**`, mentor `app/expert/mock-exams/**`, admin `app/admin/mock-exams/**`
(registry entry, permissions, navigation), API helpers `lib/api/mock-exams*.ts` / `lib/api/admin-mock-exams.ts`,
shared `components/mock-exams/**`. Ads page: `components/ads-funnel/ads-landing-page.tsx`, `lib/api/ads-funnel.ts`.

Website (repo `oetwebsite`): `site/src/partials/oet-mock-test/main.html` (block `#mock-exam-centre`) and `tail.html`
(status script).

## 5. Content contract (brief section 12)

Content is produced elsewhere (the AI engineer's agent) and imported here. Listening and Reading papers, Writing tasks
and Speaking mock sets are first uploaded through the existing admin content tools, kept **hidden from practice**
(Listening/Reading: Published with Candidate visible OFF; Writing task: not published to practice, with case notes,
task and a Ready model answer; Speaking set: two candidate cards with role-player cards and personas). The set manifest
(Admin > Mock Examination Centre > Content sets > Import) then references them:

```json
{
  "code": "MEC-2027-001",
  "title": "Mock Exam Set 1",
  "professions": ["medicine", "nursing"],
  "listeningPaperId": "<ContentPaper id>",
  "readingPaperId": "<ContentPaper id>",
  "forms": [
    { "profession": "medicine", "writingScenarioId": "<guid>", "speakingMockSetId": "<id>" },
    { "profession": "nursing",  "writingScenarioId": "<guid>", "speakingMockSetId": "<id>" }
  ],
  "scoringMappingVersion": "oet-2026",
  "calibrationReference": "<reference>",
  "rubrics": { "writing": "<rulebook/version>", "speaking": "<rulebook/version>" },
  "notes": "optional"
}
```

Validation refuses: a missing or practice-visible paper, a paper or form already used by another set, a profession
with no form, a Writing task from another profession or without case notes, task or Ready model answer, missing audio
or question papers, and a duplicate code/version. Lifecycle: Draft -> Review -> Approved -> Published -> Retired; a set
changed after approval is caught by its content fingerprint. Versions are immutable once a sitting uses them. Each
sitting gets a Published set the candidate has never sat; inventory per profession is shown to admins, and a purchase
is refused when no unseen set exists for the candidate's profession (no selling beyond validated inventory).

Staff test content: `POST /v1/admin/mock-exams/sets/test-copy` (admin, refused while `public`) makes hidden "[MEC TEST]" copies of published
practice content (Listening paper with its structure, Reading paper, Writing task with case notes and Ready model answer, a Draft
Speaking set over two published cards) for a staff test set; the sources are untouched. Harness: phase `mock-exam-full` of
`report-30nov-qa` (`scripts/qa/mock-exam-full-run.mjs`) runs one whole sitting on it.

## 6. Admin settings (all on Admin > Settings > All backend tunables > Mock Exams)

Release mode; staff test accounts; Speaking policy version; reschedules allowed and cut-off (owner approval); no-show
handling (`admin_review` default, or `forfeit`) and grace; mentor appointment length and gap after the written exam;
booking window; default validity and completion window; SLA targets (Standard Writing 15 min, Personal Writing 24 h,
Virtual Speaking 15 min, Mentor Speaking 1 h after the session); personal assessor e-mails; alert e-mails; reminder
offsets; worker interval; e-mail retry cap; Writing reading/writing seconds; submit grace; Zoom on/off; brand name; app
base URL; **E-mail each assessed part before the final result** (`mockexams.interim_result_emails`, default on: a short
"your assessment is ready" e-mail with a dashboard link and no score, sent only when that score may be shown). Products (name, price, currency, units, validity, professions, status) are edited on Admin > Mock Examination
Centre > Products & release; an **active** product must have a price.

## 7. Acceptance tests (brief section 16) - evidence

Staff-only harness evidence (owner order 8 Dec 2026; `scripts/qa/mock-exam-full-run.mjs`, phase `mock-exam-full` of the
manual-dispatch workflow `report-30nov-qa`; disposable accounts, purged afterwards):

- Run 48044456619 (8 Dec 2026): one Personal + Mentor sitting end to end, 41/41 checks.
- The v1.2 extension (section 12) runs the four routes, failures at three stages, concurrency, booking, reminders, Zoom,
  overdue alert and e-mail delivery in one dispatch; its result is in `VERIFICATION.md` / the run log once dispatched.

Rows the harness cannot reach (purchases with real prices, lot expiry, DST across a real change, phones, the visual
layout of the PDF and e-mail) stay **not tested - owner QA**. Suggested method for those: set `staff_only`, list one
test learner, create Draft products with a test price, import one set, then walk each case.

| # | Case | How to check |
| --- | --- | --- |
| 1 | Coming Soon consistent; direct URLs, checkout and content APIs blocked; practice unaffected | `coming_soon`: open `/mock-exams`, ads page, website mock-test page; call `/v1/mock-exams/catalogue` and a quote with a Mock product (expect `mock_exams_coming_soon`); open a Centre paper id in the practice player (expect refusal) |
| 2 | 1/3/5 purchase and entitlement | Buy each product as the staff learner (card and manual transfer); ledger shows lots; refund reverses unused units only |
| 3 | Four route combinations | Standard+Virtual, Standard+Mentor, Personal+Virtual, Personal+Mentor |
| 4 | Profession, exclusive content, timers, auto-submit, no duplicate debit or booking | Two tabs starting the same sitting; let timers expire; double-click booking |
| 5 | Immediate L/R results; all deadlines; voice feedback; mentor scoring | Publication rules per section 10; upload and record voice on desktop and phone |
| 6 | Time zone / DST, slot concurrency, Zoom links, reminders, reschedule/forfeit | Mentor in another zone across a DST change; two candidates booking one slot |
| 7 | Simulated platform failure at each stage | Admin > Mock Examination Centre > Sittings > a sitting > Invalidate at each stage: one replacement unit per kind, upgrades included, no charge, audit kept, next sitting on a fresh set |
| 8 | No-show, invalid score, missing feedback, failed e-mail and retries | Mentor records no-show; publish without feedback (refused); break SMTP and watch retries |
| 9 | PDF, e-mail, grades and dashboard agree; incomplete never shown as full | Compare all four for one published and one incomplete sitting |
| 10 | Authorised access, mobile admin recording/upload, cross-platform | Another learner's sitting id (404); assessor role without manage; phone browser |

## 8. Release-readiness checklist (sign-off gate)

- [ ] Owner decisions in section 9 recorded.
- [ ] Products created with approved prices and terms; status Active only after approval.
- [ ] At least one Published set per profession on sale, with calibration signed off; inventory covers the 1/3/5 packages sold.
- [ ] Mentor roster, availability and the personal assessor e-mails set; Zoom switch on and a test meeting created.
- [ ] Alert e-mails set; result e-mail checked in Gmail and Outlook.
- [ ] Every row of section 7 passed by the owner on a staff account.
- [ ] Decision on the existing practice "1 / 3 / 5 Full Mock" packages (section 9, last item).
- [ ] Owner says "go live" in chat; only then set release mode to `public`.

## 9. Owner decisions still open (brief section 17 and found during the build)

1. Prices of 1 / 3 / 5 Full Mocks and of the two premium upgrades (personal Writing, real-mentor Speaking).
2. Package validity and maximum completion window (placeholders: 180 days validity; completion window 0 = limited only by the expiry).
3. Rescheduling limit and cut-off (defaults 1 and 24 h) and no-show policy (default: admin review, no automatic penalty).
4. Final result-design reference for the statement and dashboard.
5. Calibration and inventory sign-off.
6. Supported devices.
7. Staffing for the 15-minute and one-hour SLAs.
8. Future Ultimate inclusion (deferred by the brief).
9. The existing website practice packages "1 / 3 / 5 Full Mock" (Packages 48-50) keep their names and benefits as
   instructed ("no existing package benefits or prices are to be changed"). Their names are close to the new Centre
   products; decide whether they are renamed, retired or kept beside the Centre before it goes public.

## 10. Navigation and the legacy Mocks page (addendum v1.2 section 01)

- The learner menu order is exactly: Free English Placement Test, My Study Plan, Listening, Reading, Writing, Speaking,
  **Mock Exams** (Coming Soon pill), Recalls, **Tutor Book** (Coming Soon pill), Course Materials, Videos, Webinars,
  Progress, History (`components/layout/sidebar.tsx`, `learnerMainNavItems`; Dashboard stays first, Subscriptions and
  Billing stay last). The same list feeds the desktop rail, the phone sheet and the four apps (one web app).
- The pill is `NavItem.statusLabel`. `useLearnerNavComingSoon` (`components/layout/learner-dashboard-shell.tsx`) drops it
  when the Centre's release mode is `public` or the Tutor Book digital edition is released, so going live needs no code.
- The legacy "Mocks" entry and its skill-switcher chip are removed. Nothing behind it was deleted: practice mocks, history,
  entitlements, packages and admin controls are unchanged.
- `/mocks` (owner popup 8 Dec 2026: "Menu + smart redirect"): a learner with practice-mock history, a resumable attempt or
  any practice-mock entitlement still opens the practice Mock centre; anyone else is sent to that skill's practice hub (or
  the dashboard). Any lookup failure keeps the page open, so a paid learner is never sent to a Coming Soon page.

## 11. Progressive results (addendum v1.2 section 02)

One rule, `Services/MockExams/MockExamScoreRelease.cs`, decides what a candidate sees before the final result:

| Moment | Shown |
| --- | --- |
| During timed Listening, Reading, Writing | nothing |
| Real Mentor route, straight after the written exam | Listening and Reading raw, scaled score and grade |
| Virtual route, while the Live Virtual Patient is still to be taken or running | nothing (scores never interrupt it); the sitting page goes straight to "Start Speaking" |
| Writing assessment ready (Standard about 15 min, Personal within 24 h) | the Writing Assessment Score and feedback (Personal: written + voice), without waiting for Speaking |
| Speaking assessment ready (virtual about 15 min; mentor within 1 h of the appointment END) | the Speaking Assessment Score |
| All four complete | the final result: dashboard, branded e-mail with the graph, Statement PDF |

- Answer keys, Model Answers and reviews stay locked until the sitting is final (published, incomplete or closed).
- A scored section is shown or published only with a valid score (0-500 in steps of 10, the grade that score maps to,
  raw within its maximum). Anything else holds the result and logs `result_held_invalid_score`; a missing score is never
  shown as 0.
- One canonical record: the section scores, then one `MockExamResults` row that feeds the dashboard, history chart,
  result page, e-mail and PDF.
- Admin > Mock Examination Centre > **Scoring self-check** (`POST /v1/admin/mock-exams/scoring-self-check`) re-derives
  every raw 0-42 -> 0-500 mapping and grade band from docs/SCORING.md and compares the platform's `OetScoring`, then
  checks every published Mock result against its sections. Admin click only, writes nothing, calls no provider.

## 12. Release-check run (addendum v1.2 section 03)

`scripts/qa/mock-exam-full-run.mjs` (staff_only only) runs these flows in parallel on disposable accounts:

| Flow | What it proves |
| --- | --- |
| main: Personal + Mentor | Listening answered from the approved key to 30/42 and Reading Part A to 18/42; W4 asserts 350/B and 210/C in the learner view and the canonical record; Writing score + voice feedback before Speaking; booking, confirmation, Zoom meeting, reminders; mentor deadline = appointment end + SLA; overdue alert; final result, PDF, e-mail sent once, result page and dashboard equal |
| SM: Standard + Mentor | candidate time zone; reschedule once, second refused; Standard Writing score before Speaking; forfeit -> incomplete summary (Speaking "not completed / forfeited") |
| SV: Standard + Virtual | scores hidden while virtual Speaking waits or runs; launch goes straight to the Speaking exam; closed Speaking -> incomplete summary |
| PV: Personal + Virtual | a published Writing score stays hidden (and no interim e-mail) while virtual Speaking is pending |
| INV: failure in Listening, after the written exam, after booking | one fresh Full Mock and both upgrades restored once, audit event, second invalidation refused, appointment cancelled and parties told; a started set is never offered again |
| CC: concurrency | four simultaneous sitting requests on one unit -> exactly one; cancel returns the unit |

During the run it sets Writing reading time 30 s, reschedule cut-off 0 h, mentor lead 0 min, appointment 20 min and
mentor Speaking deadline 15 min, and restores them at the end. The two Standard Writing flows make two real Writing
Assessment grades. Not covered by the run (stays owner QA): purchases and prices, lot expiry, virtual Speaking scoring
(needs a live voice session), the personal Writing overdue alert (shortest deadline 1 h), PDF/e-mail visual layout.

### 12.1 Completion flows (development closeout brief of 10 Dec 2026, M1)

The 175/175 run above ended Standard + Mentor in a forfeit and Standard + Virtual / Personal + Virtual in a closed, incomplete
summary, so those three routes had never reached a full four-score result. Phase `mock-exam-complete` of the manual-dispatch
workflow `report-30nov-qa` (the same script with `MEC_FLOWS=smf,svf,pvf`; unset = the flows above) adds:

| Flow | What it proves |
| --- | --- |
| SMF: Standard + Mentor | exact Listening 30/42 and Reading 18/42 figures after the written exam; Standard Writing score before Speaking; booking, mentor completion, published Speaking assessment; full result: published/complete, four scores, Writing and Speaking equal the released scores, PDF (candidate and admin), result e-mail once, dashboard equal, both units spent |
| SVF: Standard + Virtual | scores hidden until the virtual session finishes; the staff test fixture (below) completes it at 350; Speaking scored B; Listening/Reading appear with the exact figures; Standard Writing; full result and the same end checks |
| PVF: Personal + Virtual | a published Writing score stays hidden while virtual Speaking is pending; fixture completes it at 350; Writing 300 with voice feedback; full result and the same end checks |

**Staff test fixture** — `POST /v1/admin/mock-exams/sittings/{id}/test-fixture/virtual-speaking` (`mock_exams:manage`,
`MockExamService.AdminApplyVirtualSpeakingFixtureAsync`): only on a sitting of a `MEC-TEST-` set whose virtual Speaking
session has started and not finished; refused while the Centre is `public`, without a reason, or for a score that is not
0-500 in steps of 10; writes only what a finished session writes, then runs the real sitting sync (audit event
`speaking_virtual_fixture`). It calls no provider and never touches a real learner (a real set code is refused). The SVF
flow also proves the refusals (before the session starts, by a candidate, no reason, invalid score, second application).
Real live-voice scoring and its 15-minute deadline remain live UAT. SMF and SVF make two real Writing Assessment grades.

Defects the first full run found (8 Dec 2026, fixed the same day):

- **Standard Writing was never graded for a candidate without Writing credits or a course.** The Mock letter goes
  through the normal Writing Assessment, which reserves no credit for a mock letter and then asked the AI gateway to
  check the candidate's plan: a Mock-only candidate was refused before any provider call ("feature_not_in_plan"), the
  letter failed and the section stayed "assessing"; past that check, the gateway's own Writing-credit debit refused it too
  ("ai_credits_insufficient"). The grade is now a paid grant funded by the Mock unit, and the grading request names the
  Mock unit as what funded it, so no Writing credit is checked or taken
  (`WritingSubmissionEvaluationPipeline.IsMockExamCentreGradeAsync`: the letter carries the Centre's key
  "mec:{section id}" and that Standard Writing section belongs to the same candidate). The key is reserved: a learner's
  own Writing submit that uses it is refused (`writing_idempotency_key_reserved`), so a practice letter can never be
  bound to a Mock or graded on its unit. An already failed letter is rerun from the sitting's admin page ("Retry Writing
  assessment").
- **Reminder queueing raced between processes.** Every API process and the worker queue reminders; when two queued the
  same one, the unique dedupe key refused the second and its whole pass was lost until the next loop. Each booking is now
  saved on its own and a duplicate is dropped quietly (the first row stands).
- The harness itself answered Listening with the authored question ids; it now maps the approved key to the attempt's
  own question ids by question number and sends a multiple-choice answer as its option letter.
