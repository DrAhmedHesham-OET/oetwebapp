# Writing and Speaking Factories: status report, 16 November 2026

For Dr Ahmed Hesham. This answers the acceptance brief of 16 November 2026 point by point. Nothing below is "tested": the repository has no test runner by
your directive of 6 October 2026, and no paid provider call has ever been made by the Command Centre. "Deployed" means the code is live and the site health
checks pass (build `364a8324b`, 16 Nov 2026). The first time you use a feature is its first real test.

The step-by-step manual is `06-WRITING-SPEAKING-HANDBOOK.html` (open it in a browser; the same page is published as an Artifact with a Save as PDF button).

## 1. Your first question: is "OFF" waiting for activation, or unfinished development?

Almost all of it is **activation, not development**. The shipped state is deliberately safe: generation OFF, Writing paid calls OFF, model reviews OFF, no
providers allowed, both agents PLANNED, no bundle. A Super Admin switches these on (handbook section 2). The development that was missing is listed in
section 3 and was built on 16 November 2026. Activation spends money, so it was not done for you.

## 2. Implemented and deployed, not yet tested (owner QA)

| Your ask | What exists | Where |
| --- | --- | --- |
| 2. Case notes from an idea | Writing Factory > Generate, with profession, letter type, a plain-words idea box, speciality, setting, recipient, difficulty, batch size, spend cap; estimate, jobs, drafts, scoped edit, regenerate | Command Centre > Writing Factory |
| 3. Model answer on the real rulebook | Generation is grounded in the approved rulebook of the profession and letter type. Since 16 Nov the platform's own Model Answer rulebook gate (`WritingRuleEngine`) also runs inside validation and the repair loop | Writing Factory > Library and analysis |
| 4. Assess a candidate letter | New. The website's grader, rulebook, rule engine and secondary reviewer assess a pasted or uploaded letter. Nothing saved on any candidate; no candidate credit | Writing Factory > Assess a candidate letter |
| 5. PDFs | Case-notes sheet, model answer, practice pack (Writing); candidate card, interlocutor card, practice pack (Speaking); the letter-test correction report (PDF, Word, JSON) | Exports and library; the letter test |
| 6. Speaking cards from an idea | Speaking Factory > Generate scenarios: both cards, persona, hidden facts with disclosure rules | Command Centre > Speaking Factory |
| 7. Real-audio test | New. A spoken conversation with the patient on the live voice provider, in the live runtime's own voice for the card; the listener records a verdict | Speaking Factory > Test this card |
| 8. Independent reviewers | Light 2, Standard 3, Deep 5 reviewers; Standard and Deep need two providers; reports per reviewer; blindness proof for a Super Admin; critical or high findings block approval | Command Centre > Review centre |
| 9. Manual | Handbook with screens, flowcharts, walkthroughs A to H, acceptance checklist, troubleshooting | `06-WRITING-SPEAKING-HANDBOOK.html` |

## 3. Your specific questions, answered

**The Command Centre validator versus `WritingRuleEngine` (your point 3).** Before 16 Nov they were different: the factory had its own pure checker
(house style, dates, doses, word count) and did not call the platform's engine. They are now joined: every factory validation also runs the same Model
Answer gate the stored answers use, with the case notes and task as source, and every engine finding is High (blocks approval). The analysis screen prints the
validator, rulebook and rule-pack versions used. Two parts of the stored-answer gate are not repeated: its separate 180 to 200 word counter (the factory uses the
platform's candidate-grading counter, your decision D-03) and its sentence-grounding check (the factory has its own evidence map).

**Does "Assess Candidate Letter" exist (your point 4)?** Yes, since this release (it did not before). The existing Calibration harness and Re-review tools only worked
on stored letters. Paper booklets: the existing import removes printed booklet text before anything is assessed. Handwriting itself is read by the existing paid OCR
only when a person ticks the scan box.

**Which voice settings affect a live session (your point 7).** Only the patient's gender and age on the card. The platform picks one of four live voices
(female or male, younger or older) on OpenAI, with Gemini as fallback. A voice preset records your intent and checks the mapping. ElevenLabs voices are used only for
previews, the voice library and Listening audio. They do not speak in a live session.

**Is the old "Test This Card" real audio (your point 7)?** It was text. The real-audio test now exists next to it.

## 4. Partially implemented

* **PDFs.** The six exam-style layouts and the letter-test report are built. Not built: a Word version of the exam-style layouts (the shared Word export of the same content exists), a PDF of the reviewer reports. Not one PDF has been rendered and read by anyone yet.
* **Real-audio test.** Audio only. It has no automatic transcript, so no automatic hidden-fact trace: the listener ticks four fixed points. The text test (with its automatic trace) stays the publish gate unless you switch on `aicc.speaking.live_test_required`.
* **Manual.** The screenshots show the live Admin panel before activation. Screens that need real data (a finished draft, a review report, a letter result, a PDF) cannot be shown until the first real run. The PDF is made in the viewer's browser by the Save as PDF button.
* **Publishing a Writing task to the website.** Approval and staging are built. The website's own task importer takes the exported JSON; nothing is published to the live site automatically.
* **Reviewer independence.** Built and self-checked in code. Real independence needs two real providers; it has never been run with them.

## 5. Not implemented

* Consistency run through a staging Writing Assessment (AT-W8) and scoring drift and shadow assessment (F11, F12): they need pinned bundles in the live runtimes (your decision D-02).
* The learner-facing "Report a problem" control (F14) and explainable model answers for learners (F19): the learner UI freeze applies.
* The Reading and Listening factories: they wait for your rulebooks, blueprints and sources (D-06). Their foundations are built.
* A model adjudicator (adjudication is by a person).

## 6. What only you or an operator can do

1. Switch on the providers, switches and daily limit; create and activate the two bundles (handbook section 2). **This is what makes the first real test possible.**
2. Run the capability probe for the models you choose (Admin > AI > Providers).
3. Supply the hidden planted-error cases and the Writing Golden Set (D-05) if you want reviewer detection measured.
4. Decide whether the live runtimes adopt pinned bundles (D-02) and whether a real-audio pass should be a publish requirement.
5. Run the backup restore test (AT-X8) and record it.
6. Provide the ElevenLabs account and licences only if you want ElevenLabs voices on published cards (not needed for live voices).

## 7. Your five acceptance tests

None can be run yet, because each needs step 1 above. When you do step 1, the handbook's "The five acceptance tests" is the checklist. Test 2 (assess a letter)
needs no Command Centre switch, only that the platform's own grading providers are working.
