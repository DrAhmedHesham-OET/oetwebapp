# SESSION STATE

Session: final-dashboard-primary-email-studyplan
Goal: Deliver the 21 Oct 2026 final brief: one always-present package card with the Admin-designated Primary featured with its genuine details, the two never-delivered access e-mails diagnosed and fixed with honest delivery status, the Placement card moved to the side menu, and one Study Plan entry with verified four-subtest progress shared with Sami.
Mode: verify
Updated: 2026-10-21T20:30:00Z
Branch: main
HEAD: edebbadc

<!--
The current run's working memory. This is layer 2 of three:
  1. AGENTS.md / .github/instructions/**  permanent rules
  2. SESSION_STATE.md + TASKS.json         this run        <- you are here
  3. VERIFICATION.md / git / Actions runs  objective truth

Rules
- Header keys are required, and `Mode` must be plan | execute | verify | blocked | done.
- The seven H2 sections below are required and the order is load-bearing
  (`pnpm run ax:check` enforces it).
- Never tick a gate without evidence. A `PASS` row needs a run id, a workflow
  file, or `local:<command>`. Record real runs with `pnpm run ax:record`.
- Keep it short. It is working memory, not a history file.
- Two sessions writing this at once? Take the newer `Updated:` block wholesale —
  do not hand-merge. The durable, merge-safe ledger is PROGRESS.md.
-->

## Objective

Owner brief `OET_Final_Candidate_Dashboard_Primary_Package_Email_StudyPlan_Brief.pdf` (21 Oct 2026). Two candidates received no access e-mail: production audit (read-only) showed both are verified accounts with a legacy GLOBAL `brevo_unsubscribed` suppression that swallowed the policy-protected access e-mail. Acceptance bar: Build images and Deploy production green, live release headers on the SHA, the wrongly suppressed e-mail re-sent, the dashboard and Study Plan changes live. QA is the owner's.

## Acceptance criteria

- [x] AC-1 An essential service e-mail ignores marketing / legacy suppressions and honours only address-safety blocks, event-specific rows and admin suppressions; the one wrongly suppressed e-mail per learner is re-sent once.
- [x] AC-2 Admin > Notices > Access shows Held / Queued / Suppressed / Failed / Provider accepted / Delivered / Bounced with times, the provider message id and retry history; provider delivery events update the exact attempt (SMTP relay `X-Mailin-custom`, message id, then the old fallback).
- [x] AC-3 `GET /v1/me/active-access` returns the Admin-designated Primary first with its own genuine details and honest status; the dashboard card always renders, no price, the separate subscription strip is gone; purchases and legacy grants no longer move a designated Primary.
- [x] AC-4 The Placement card left the dashboard (side menu: Free English Placement Test, My Study Plan); one "My Study Plan" section with one dynamic CTA and verified four-subtest progress (`GET /v1/study-plan/summary`) shared with the Study Plan page and Sami; Sami saves target scores only on confirmation.

## Decisions (do not revisit)

- D-1 Production e-mail goes through MailKit SMTP (Brevo relay), not the Brevo HTTP API: delivery correlation must work on SMTP (`X-Mailin-custom` = attempt id, SMTP reply kept as evidence) — the first release matched only Brevo message ids and stopped recording delivered events until the hotfix (`edebbadcd`). Reversing this loses delivered / bounced evidence.
- D-2 A suppression applies to an essential (policy-protected) service event only when it is for that exact event, was made by an admin, or is an address-safety reason (hard bounce, blocked, spam, invalid, error). Reversing this re-opens the incident.
- D-3 The Primary is `Users.PrimaryPlanCode` only; a purchase, a payment approval or a legacy grant only FILLS an empty Primary. A paused / expired Primary is shown with its honest status; draft, pending and cancelled rows are never featured.
- D-4 Progress counts full 42-question Listening / Reading papers only, Writing released graded letters only, Speaking the History page's results; weak areas come from the learner's own evidenced errors.

## Touched files

| Path | Change |
| --- | --- |
| backend/.../Services/{EmailLane,NotificationService.Consent,NotificationService.Delivery,NotificationService.BrevoWebhooks,BrevoEmailSender,SmtpEmailSender,EmailSendReceipt}.cs | essential-event suppression rule, receipts, correlation header, webhook matching |
| backend/.../Services/AccessActivation/{LearnerAccessActivationService,LearnerAccessEmailTemplate}.cs | active-access Primary + features, honest e-mail stages, repair sweep, resend cooldown, brief copy |
| backend/.../Services/StudyPlan/StudyPlanSummaryService.cs, Endpoints/LearnerEndpoints.cs, Program.cs | the one study-plan summary + endpoint |
| backend/.../Services/AiTools/Tools/CompanionStudyPlanTools.cs | Sami reads saved goals / progress, saves target scores on confirmation |
| backend/.../Domain/Entities.cs, AdminService.Subscriptions.cs, LearnerService.Fulfillment.cs, ManualPaymentService.cs, BillingExpansionEndpoints.cs | Primary only filled, never overridden |
| app/(learner)/page.tsx, study-plan/page.tsx, components/domain/dashboard/*, components/layout/sidebar.tsx, components/learner/learner-dashboard-details.tsx | unified package card, Study Plan section, side menu, removed duplicates |
| components/admin/notifications/access-activations-panel.tsx, lib/api/{access-activations,study-plan}.ts, lib/query/keys.ts | honest e-mail stages, summary client |
| docs/CANDIDATE-ACCESS-CONFIRMATION.md | incident evidence and the final-brief section |

## Verification gates

| Gate | Command / workflow | Evidence | Result |
| --- | --- | --- | --- |
| static gate | pnpm run ship:gate | local:ship:gate | PASS |
| build (first release e5591648) | build-images.yml | 39664115507 | PASS |
| deploy (first release e5591648) | production-deploy.yml | 39665512364 | PASS |
| build (hotfix edebbadcd) | build-images.yml | 39667507253 | PASS |
| deploy (hotfix edebbadcd) | production-deploy.yml | 39668058402 | PASS |

## Blockers

- Not tested - owner QA. Inbox receipt proof for the two recipients needs the owner's inboxes: their repair e-mails were sent at 19:55 UTC on release `e5591648` (SMTP accepted); that release matched delivery events only by Brevo message id, so no delivered event was recorded for them. Use Admin > Notices > Access > Resend email on both rows (60 s cooldown) to get a delivered event on the corrected release.
- "Unavailable days" is not a stored goal field (Sami's availability service shapes the plan; the Goals page keeps weekly hours).

## Next action

1. Owner: open Admin > Notices > Access, check the two repaired rows, click Resend email on each, and confirm the rows reach "Delivered" and the inboxes show the e-mail; then walk the dashboard with a multi-package test learner (Primary switch, paused / expired Primary, 360 px).
