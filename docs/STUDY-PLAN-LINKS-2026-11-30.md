# Study plan: 404 tasks, empty plans and other dead learner links (30 Nov 2026)

Report: "OET App: Study Plan Reading Error Investigation" (Trustpilot, 30 Nov 2026).

## Root causes

| # | Symptom | Cause |
| --- | --- | --- |
| A | Reading task shows "HTTP 404"; Listening and Speaking tasks show "not found" | `ContentPicker` picked from the legacy `ContentItems` table. The pages open `ContentPapers` ids (Reading, Listening) and `RolePlayCards` ids (Speaking). The Reading API also answered a bare 404 with no message. |
| B | Expert-review and pronunciation tasks show "404 Page not found" | `/reading`, `/listening`, `/speaking` + `/expert-request` and `/speaking/pronunciation` never existed. |
| C | "Plan being prepared", 0 tasks | The Goals page only saves goals (`PATCH /v1/learner/goals`); nothing built a plan. Separately, no template covered an exam more than 16 weeks away, which saved an empty plan. |
| D | Progress shows 0/500 | Blank papers. Read-only production check (owner OK, 30 Nov): the conversion tables are correct (0 marks = 0, 30 marks = 350); every shown 0 had 0 marks. 119 of 258 full Reading results and 46 of 290 Listening results had nothing answered: opened and submitted in seconds, or auto-submitted at the deadline (the account in the screenshot: 11 of 11). Owner decision: a blank paper is not a result (`performance.count_blank_papers`, default off). |

## Rules now

- `Services/StudyPlan/StudyPlanRoutes.cs` is the only place a study-plan link is built, and holds the one definition of
  what each page can open. `studyPlanRouteFailures` in `scripts/deploy/verify-pipeline-contract.mjs` fails the push
  when a route written there has no page, or when the plan code writes a route of its own.
- Links are resolved on every read: an old plan, or a paper hidden later, never opens a dead page.
- Opening the Study Plan replaces each open task whose paper or card cannot be opened (that task only; nothing else
  changes), and rebuilds a plan with no tasks, or whose planned weeks have passed, while the exam is still ahead.
- Saving goals (Goals page or Settings) builds the plan when something it is built from changed.
- Template choice: an exam date no active template covers takes the nearest general template. A plan that reaches the
  exam ends on the template's last (exam) week; a distant exam is planned `study_plan.max_planned_weeks` at a time
  without that week. The single-sub-test and 20-minute templates are used only if nothing general is active.
- Admin > Settings > All backend tunables, area "Study plan": `auto_repair` (default on), `repair_cooldown_hours` (24),
  `max_planned_weeks` (16).

## Management review of 8 Dec 2026 (decisions 2-5, built 8 Dec 2026)

- **Kept tasks (decision 3).** A rebuild keeps completed and in-progress tasks and every task the learner moved, swapped in
  or added with Sami (`StudyPlanItem.IsLearnerPlaced`) while it still falls inside the new plan. When one cannot be kept
  (it is dated past the new exam, for example) the learner gets the in-app notice "Your study plan has been refreshed" saying
  how many were not kept (`StudyPlanGenerator.LearnerTasksNotKeptMessage`; Sami's regenerate tool reports the count too).
  A swapped-away task is hidden from the plan page and from every count.
- **Accessible tasks only (decision 4).** The generator and the repair choose a Reading or Listening paper only when the
  learner may attempt it now (`ContentPicker.MayAttemptAsync`, the same rule as the paper lists' lock badge). Opening the plan
  replaces a paper the learner's access no longer opens (a package that ended) like a dead link, and tells the learner when it
  was one of their own tasks. Papers a package would open are listed apart as "Optional: more practice with a package"
  (`optionalUpgrades` on `GET /v1/study-plan`), never as blocked tasks.
- **Support reads a plan (decision 2).** Admin > Learner > Study plan shows a diagnostics card (open tasks, stale links,
  tasks the learner's access does not open, learner-chosen tasks, swapped tasks) and per-task badges; each read is audited
  (`study_plan.admin_read`). The page's "Private notice to this learner" box (`POST /v1/admin/study-plan/{userId}/notice`) sends a private
  in-app notice titled "A message from Support about your Study Plan" (audited `study_plan.admin_notice`, length only).
- **Database checks.** `GET /v1/admin/study-plan/stale-links` (read only, paged) counts the open tasks of every current plan
  whose stored link no longer opens, with the plan page's own rule; the templates are checked with the existing
  `POST /v1/admin/study-plan-templates/{id}/validate`.
- **Blank papers (decision 5).** A paper submitted with nothing answered no longer uses up the per-paper attempt limit
  (`Services/Performance/BlankPapers.cs`, same switch `performance.count_blank_papers`). Admin > Billing > Credit lifecycle >
  "Blank papers and paper credits" audits the credits behind blank papers. A paper is charged once per learner at its first start and
  every later attempt is free, so no refund is made (it would credit twice; owner decision 8 Dec 2026).

## Known limits

A task can still name a paper the learner's package does not include only between a package ending and the learner's next
visit to the plan, which repairs it. A locked task that has no accessible replacement falls back to the sub-test hub.
Only a real access refusal locks a task (`ContentPicker.PaperAccessAsync` = `Denied`): a frozen package or an access check that
failed is `Unknown`, so the task stays as it is (never rewritten) and the paper page itself explains the freeze; an old Listening
ContentItem with no ContentPaper row is not gated by the plan. A plan view by an admin, or a background rebuild, never creates the
learner's one-time free-trial wallet (only the learner's own request does). The Dashboard hides swapped-away tasks like the Study
Plan does; a task that became locked since the learner last opened the Study Plan can still show on the Dashboard until that visit
repairs it.

## Other dead links fixed in the same change

Private-speaking payment return (`/speaking/private`), Listening history and mock-repair links (`/listening/practice`,
`/listening/drills`), dashboard "View Latest Feedback" for Listening, Speaking and others, mock-report study tasks
(stored with no link), and Interleaved Practice (same ContentItem ids as cause A).

## Not tested

No automated QA exists by owner directive. Owner QA: set goals on a test account, open the Study Plan page, start one
task of each kind.
