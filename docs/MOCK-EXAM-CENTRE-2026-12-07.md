# OET Mock Examination Centre - build record and handover (7 Dec 2026)

Source: owner brief "OET Mock Examination System - Infrastructure Specification" v1.0, 7 Dec 2026.
Status: **built, shipped dark, NOT live.** The release mode is `coming_soon` and stays so until the owner signs off
(brief section 15 E and section 17). Nothing here was tested: **not tested - owner QA**.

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
base URL. Products (name, price, currency, units, validity, professions, status) are edited on Admin > Mock Examination
Centre > Products & release; an **active** product must have a price.

## 7. Acceptance tests (brief section 16) - evidence

None has been run. Every row is **not tested - owner QA**. Suggested method: set `staff_only`, list one test learner,
create Draft products with a test price, import one set, then walk each case.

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
