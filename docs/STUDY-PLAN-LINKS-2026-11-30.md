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

## Known limits (unchanged behaviour)

A full rebuild (goal change, graded attempt, manual) keeps only completed and in-progress tasks: reschedules, swaps and
tasks added by Sami are replaced. A task can name a paper the learner's package does not include; the paper page then
shows the locked notice.

## Other dead links fixed in the same change

Private-speaking payment return (`/speaking/private`), Listening history and mock-repair links (`/listening/practice`,
`/listening/drills`), dashboard "View Latest Feedback" for Listening, Speaking and others, mock-report study tasks
(stored with no link), and Interleaved Practice (same ContentItem ids as cause A).

## Not tested

No automated QA exists by owner directive. Owner QA: set goals on a test account, open the Study Plan page, start one
task of each kind.
