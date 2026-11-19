# Speaking AI scoring alignment (owner handover, 19 Nov 2026)

Source: `OET_Speaking_AI_Critical_Scoring_Fixes_19Nov2026.pdf` (priority P0: candidate scoring fairness and coaching consistency).
Scope: remove false deductions and misleading feedback in AI-graded Speaking and align the grader, the published rulebooks, the card context, the secondary reviewer
and the displayed feedback with the nine official OET Speaking criteria. The nine criteria stay the only scoring model.

Versions: grader `speaking.score.v7` (Full Mock `speaking.score.v7-combined`), reviewer `speaking.grade.review.v5`, Speaking rulebooks `1.1.0` (all seven professions).
The grader version string stored with every assessment (`GraderVersion`) and shown in the self-check header is the version-visibility record.

## What was wrong (root causes found in the source)

| Reported behaviour | Cause in the code | Fix |
| --- | --- | --- |
| Valid empathy called "robotic" | RULE_15 "ALWAYS express empathy" (critical) with a narrow example; the auditor's regex knew four phrases and flagged absence as a critical finding | RULE_15 rewritten; principle 15; the auditor no longer raises a keyword-absence finding; the feedback guard removes a "robotic" claim about recognised empathy |
| First-visit introduction demanded after an examination | RULE_13 applied to every card; `RulebookCardToken` had no post-examination signal; the v1.1 assessor never saw the card background | `SpeakingScenarioContext` + token `post_examination`; RULE_13 conditional; principle 16 |
| "I can see from my notes" rejected for a known patient | RULE_36/13 wording; no scenario context | RULE_36/13 rewritten; known/follow-up guidance in the scenario context |
| "Immunisation" treated as jargon | Any published rulebook token list, or an authored lay-language list, would be matched by the keyword detectors | `SpeakingScoringGuardrails.IsNeverJargon` in the auditor (C# and TS) and in the v1.1 jargon count; RULE_06 sentence; principle 19 |
| Irrelevant questions demanded before routine results | RULE_37 "check the support system" applied to every follow-up card | RULE_37 scoped to sensitive news; routine-results guidance; guard |
| One order forced for concerns and recap | RULE_20 critical, exemplar placed the question after the recap | RULE_20 rewritten (either order, course-preferred order is questions then recap); principle 18; guard |
| Unfinished task list or missing farewell penalised | RULE_21 critical "standard closing phrase"; RULE_52 | RULE_21/52 rewritten; principle 20; guard |

## Mapping to the handover

| Handover item | Where it is handled |
| --- | --- |
| 01 Empathy not inherently robotic | RULE_15 (all professions); principle 15; `SpeakingFeedbackGuard`; auditor keyword-absence check retired |
| 02 Examination already happened | `SpeakingCardClassifier.ExaminationCompleted` + `SpeakingScenarioContext`; token `post_examination`; RULE_13; principle 16 |
| 03 Known / returning patient | `SpeakingScenarioContext` (`known_patient`, `follow_up`); RULE_13/36; principle 16 |
| 04 Second visit, test results | `results: routine_results` in the scenario context; RULE_37; principle 17 |
| 05 "Immunisation" | `IsNeverJargon`; RULE_06; principle 19; v1.1 jargon count |
| 06 Concerns before the final recap | RULE_20; principle 18; guard |
| 07 Timing and closing | RULE_21/52; principle 20; guard |
| Repository finding RULE_13/15/20/21/37 | Rewritten in all seven profession rulebooks (RULE_36, RULE_52, RULE_06 as well) |
| `SpeakingCardTypeSeed` lines 60-65 | The seed is a one-off bootstrap (never reseeded), so the distinction does not depend on it: the scenario context derives `post_examination` vs `examination_planned` from the card text |
| `RulebookCardToken` lines 738-747 | Adds `post_examination` (needs an explicit completed-examination cue, never the word "examination" alone) |
| `SpeakingRuleEngine.cs` / `speaking-rules.ts` empathy regex | Stage-coverage detector retired in both (raises nothing); absence of a keyword is not a scoring error |
| RULE_21 standard closing | Rewritten; no required phrase |
| `DbBackedRulebookLoader` | Principles 15-21 live in code and win over rule wording, so a stale published rulebook cannot reintroduce the errors; the self-check reports which published profession still has older wording |
| `SpeakingEvaluationPipeline` / `SpeakingGradeReviewer` parity | One auditor, one set of guardrails (`SpeakingScoringGuardrails`) in the grader prompt, the reviewer instructions and the user message; the v1.1 assessor gets the same scenario context |
| Patch step 5, separate scoring from coaching | Principle 21; coaching rule in the user message; `SpeakingFeedbackGuard` |
| Patch step 6, version and release | v7 / v5 / rulebooks 1.1.0; rollback below |

## Golden regression T01-T16

Admin > Speaking > "Scoring alignment self-check (T01-T16)" (`POST /v1/admin/speaking/scoring-alignment/self-check`, `SpeakingScoringAlignmentSelfCheck`). On demand, no AI call,
nothing written, never in CI (owner-requested carve-out recorded in `AGENTS.md`). It runs the real scenario derivation, the real auditor on every profession's active
rulebook (a published database version where one exists), the real feedback guard, the real grounded grading prompt and the reviewer instructions. A profession whose
published rulebook still carries the older wording fails T15 and is named: re-publish it in Admin > Rulebooks. **Run it before and after the release and keep both outputs.**

## What this change cannot do (still owner / developer steps)

The handover's release gate says a changed prompt alone is not acceptance. These are evidence steps that need production access, human raters or the owner; none of them can be
done from a code change, and none is claimed as done:

1. **Runtime evidence first.** Deployed commit SHA, published Speaking rulebook version per profession (the self-check lists what the grader reads), active prompt, grader
   model/provider, review mode (`speaking.review_mode`, advisory by default, so the reviewer records proposals but does not move scores), feature flags and the feedback generated
   for at least six reported cases.
2. **Active database rulebooks.** Export and diff every published Speaking rulebook (Admin > Rulebooks), then publish the 1.1.0 text for each profession. Until then the code
   principles protect grading, but the rule text the model reads may be old.
3. **Human-checked before/after grades** on the reported cases and a stratified sample of historical affected attempts, compared with blinded human OET ratings. The tool for the
   re-grade side is built (next section); the human comparison itself is yours.
4. **Cross-platform check.** Web, Android and iOS read the backend assessment and its feedback; no client-side wording or scoring was changed.
5. **Owner acceptance**, monitoring of candidate disputes, and the decision to switch the new grading version on for everyone.

## Re-grade of old attempts (admin-controlled, opt-in)

Admin > Speaking > "Re-grade old Speaking attempts" (`GET /v1/admin/speaking/reassessment/candidates`, `POST /v1/admin/speaking/reassessment/{sessionId}`,
`SpeakingAiAssessmentService.Reassessment.cs`). It lists recent single-card grades, those whose stored weaknesses or drills claim one of the reported false findings first, and re-grades
only the sessions an admin ticks, one at a time, with a written reason.

- The same transcript and the same stored audio verdict are graded with the current prompt. A NEW assessment row is added, stamped `_reassessed` (when, by whom, why, which grade it
  follows); the old row and its report are never changed. The learner then sees the new result as the latest, labelled "Reassessed with our updated marking standards on <date>".
- No credit or plan gate applies and the credit settlement is never called, so the candidate is not charged. Every re-grade writes an audit event `speaking.assessment.reassessed`.
- A grade already made with the current version, a Full Mock combined grade and a Simulation v1.1 grade are not re-graded here. A failed re-grade changes nothing.
- It calls the paid grader (the saved pipeline order) once per session, on an admin click only; it never runs on a schedule.

## Rollback

`gh workflow run production-deploy.yml -f sha=<previous-sha>` (images are in GHCR). The feedback guard can also be switched off alone from Admin > Settings (`speaking.feedback_guard_enabled`).
An assessment already stored keeps the version it was graded under; a finished operation is never re-run by the new version.

## Known limits

- The feedback guard is a set of high-precision text patterns. It removes only coaching entries that claim one of the seven false findings and keeps any that give specific evidence
  (repeated empathy that ignored the patient, a patient who was visibly confused, a new concern left unaddressed, a real structure or timing problem). It cannot judge a rationale
  sentence or a score: those depend on the prompt, the scenario context and the rulebook.
- The scenario context is derived from card text with the classifier's cue patterns. A card that implies a completed examination without saying so is read as `unspecified`, and the
  grader is told to read the background and never to demand a first-visit introduction by default.
- The Simulation v1.1 assessor keeps its own ten-criterion practice rubric (including closure/time management); only its scenario context, the shared principles and the jargon count changed.
