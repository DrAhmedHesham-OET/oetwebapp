# AI Command Centre: admin user guide

Written 13 Nov 2026 against the code in this repository (specification v2.1, 12 Nov 2026). It tells an administrator what each screen is for, who may
use it, how to switch the paid parts on step by step, what every status word means and how the critical journeys of specification section 11
run today.

**How to read the status of a screen.** A screen marked *built* exists in this repository and has not yet been demonstrated to the owner (the
requirements register `02-REQUIREMENTS-REGISTER.md` is the authority: nothing is "verified" without a recorded owner demonstration on staging). A
screen or feature marked *not built* is deliberately absent (the Reading and Listening generators). **No screenshots are included**:
they need a running staging copy and are owed at the owner demonstration (handover checklist, `05-HANDOVER-CHECKLIST.md`).

For the step-by-step walkthroughs see `06-WRITING-SPEAKING-HANDBOOK.html`; for the honest status see `07-STATUS-REPORT-2026-11-16.md`.

The Command Centre is one hub page: **Admin > AI > AI Command Centre** (`/admin/ai-command-centre`). Every tab has a deep link of the form
`/admin/ai-command-centre?view=<tab>`.

---

## 1. Roles: who can do what

Three roles, enforced by the API (the screens only mirror them; a hidden button is never the protection).

| Role (the built-in admin roles; assign them where you assign admin roles) | Permission | Summary |
| --- | --- | --- |
| Super Admin (`system_admin`) | everything | Approves, overrides, stages, publishes, activates agents and bundles, reads the audit log, decides candidate-data approvals, enters provider statement figures, edits governance records |
| AI Command Centre Editor (`aicc_content_editor`) | `aicc:edit` + `aicc:review` | Drafts, bundles in draft, jobs, assets and versions, validators, reviews, adjudicates findings, runs the Playground, records candidate issues. No approval, publishing or bundle activation |
| AI Command Centre Reviewer (`aicc_reviewer`) | `aicc:review` | Reads every screen except the audit log and the reviewer snapshots, and may start a model review. Cannot draft, validate or run the Playground |

| Action | Reviewer | Editor | Super Admin |
| --- | --- | --- | --- |
| Read Overview, Agents, Library, Review centre, Jobs, Usage ledger, Playground catalogue, Operations | yes | yes | yes |
| Start a model review | yes | yes | yes |
| Create bundles (draft), jobs, assets, new versions; run validators; adjudicate findings | no | yes | yes |
| Run the Playground, save a draft asset, request candidate-data approval, record and update candidate issues | no | yes | yes |
| Dismiss a critical or high finding (a labelled override) | no | no | yes |
| Approve, override, stage, publish, unpublish, roll back an asset | no | no | yes |
| Promote or roll back a bundle; activate or deactivate an agent | no | no | yes |
| Decide a candidate-data approval; enter or explain a provider statement; add or edit governance records | no | no | yes |
| Read the audit log and each reviewer's full input and output | no | no | yes |

Provider API keys are never shown to anyone in the Command Centre. The provider board says only whether a key exists; keys are managed on the
existing AI providers page by whoever holds that permission.

---

## 2. Switching on model reviews and paid generation, step by step

**Shortcut (since 17 Nov 2026): Fix setup.** Every factory screen (Writing Factory, Speaking Factory, Assess a candidate letter) starts with a **Readiness**
checklist that names the exact reason each item is blocked. After the provider keys are stored (step 1 below), a **Super Admin** can press **Fix setup**:
it shows what it will use, asks for a reason, then switches on generation, reviews and Writing paid calls, allows the providers that already hold a key,
sets a protective daily limit when none is set, creates the factory bundle (with a reviewer policy on two providers when two keys exist) and activates the
agent. It never calls a paid provider and never touches candidate marking. The manual steps below remain the way to do any of it by hand.

Everything ships **off**. Deploying the Command Centre changes nothing until you do the steps below. All switches are on the Tunables page
(**Admin > Settings > All backend tunables**, areas "AI Command Centre" and "AI Command Centre: Playground and operations"); a change applies within
about 20 seconds in every process.

1. **Store the provider keys and probe the models.** On the AI providers page make sure each provider you will use has its key stored, then run the
   capability probe for the models you intend to use. The probe records what each model really supports (tools, JSON mode, reasoning efforts and so
   on). Nothing is inferred from vendor documentation: a model that was never probed is shown as *not live-probed*.
2. **Allow the providers.** Set `aicc.review.allowed_providers` to the provider codes the Command Centre may call, comma separated (for example the
   code of your Anthropic row and of your OpenAI row). The shipped default is empty = no provider is allowed. Standard and Deep reviews need at least two
   different providers.
3. **Set the daily dollar limit.** `aicc.spend.daily_cap_usd` (shipped 25 US dollars, 0 = no limit). When the Command Centre's own ledger reaches it,
   every new generation, simulation and review call is refused until the next UTC day or until you raise it. There are no token quotas anywhere.
4. **Give each agent's bundle a review policy** (Agents and bundles tab, new draft bundle). The review policy names, for each reviewer role, the
   provider, model, optional effort and an optional fallback, and may set `correctionLoops` from 0 to 3, for example
   `{"correctionLoops":2,"reviewers":{"clinical":{"provider":"anthropic","model":"claude-opus-5-5","effort":"high","fallback":{"provider":"openai","model":"..."}}}}`.
   A review refuses to start when a role has no reviewer, a provider is not allowed, or the plan needs more providers than the policy uses.
5. **Switch on model reviews.** `aicc.review.enabled` = on. Until then a review cannot be started and the review worker idles; the deterministic
   validators and human approval always work.
6. **Switch on paid generation (only when you want it).** `aicc.generation.enabled` = on. This lets the Playground and the factories make
   paid generation and simulation calls. Playground **Compare** mode needs **both** switches: generation for the outputs and `aicc.review.enabled`
   (step 5) for the independent review of each output, which is a review call.
7. **Writing has its own switch.** On 13 Nov 2026 the owner lifted the repository's $0 Writing rule for the Command Centre ONLY (decision D-01). Turn on
   `aicc.writing.paid_calls_allowed` when you want paid Writing generation or review; it is off by default and live candidate grading is never affected. While it is off a Writing asset cannot be sent to a model
   reviewer and a Writing Playground run is refused.
8. **Check it worked.** The Review centre shows the readiness badges (reviews on or off, allowed providers, Writing paid calls, correction loops). The
   Playground header shows paid generation, model reviews, allowed providers and today's spend against the limit. Operations > Providers and models
   shows each provider's key, circuit and last probe. The Review centre's **Self-check** proves the review rules through the real code without calling
   any provider.

### The tunables, with shipped defaults

| Key | Shipped | Range | What it does |
| --- | --- | --- | --- |
| `aicc.review.enabled` | off | on/off | Master switch for paid model reviews |
| `aicc.review.allowed_providers` | empty | provider codes | Providers the Command Centre may call at all (generation, review, simulation) |
| `aicc.generation.enabled` | off | on/off | Master switch for paid generation and simulation |
| `aicc.spend.daily_cap_usd` | 25 | 0 to 100000 | Daily dollar limit from the Command Centre ledger; 0 = none |
| `aicc.writing.paid_calls_allowed` | off | on/off | Lifts the $0 Writing rule for the Command Centre |
| `aicc.review.max_correction_loops` | 2 | 0 to 3 | Automatic correct-and-re-review loops before a version is BLOCKED |
| `aicc.review.minor_findings_limit` | 5 | 0 to 50 | Low-priority comments allowed on a PASS WITH MINOR FINDINGS |
| `aicc.review.call_timeout_seconds` | 240 | 30 to 900 | Time one reviewer or Playground call may take |
| `aicc.review.stale_minutes` | 120 | 5 to 720 | A review still running after this long is stopped and its version BLOCKED |
| `aicc.review.poll_seconds` | 15 | 5 to 300 | How often the ai-worker looks for queued reviews |
| `aicc.job.max_step_attempts` | 3 | 1 to 10 | Attempts per job step |
| `aicc.job.default_spend_cap_usd` | 0 | 0 to 1000 | Default spend cap for a new job (0 = none) |
| `aicc.playground.max_input_chars` | 40000 | 1000 to 400000 | Largest Playground input |
| `aicc.playground.compare_max_configs` | 3 | 2 to 6 | Models in one comparison |
| `aicc.playground.compare_reviewer` | blank | `provider\|model\|effort` | Default independent reviewer for Compare mode |
| `aicc.playground.compare_reviewer_other_provider` | off | on/off | Require the compare reviewer to be from another provider |
| `aicc.playground.smart_simple_profile` | blank | `provider\|model\|effort` | Smart mode profile for simple tasks |
| `aicc.playground.smart_standard_profile` | blank | `provider\|model\|effort` | Smart mode profile for standard tasks |
| `aicc.playground.smart_complex_profile` | blank | `provider\|model\|effort` | Smart mode profile for complex tasks |
| `aicc.playground.smart_standard_min_chars` | 1500 | 100 to 200000 | Length from which a task is at least standard |
| `aicc.playground.smart_complex_min_chars` | 6000 | 200 to 400000 | Length from which a task is complex |
| `aicc.playground.smart_complex_keywords` | differential, contradiction, reconcile, multi-step, clinical reasoning, adversarial, evaluate and compare | phrases | Words that signal multi-step reasoning |
| `aicc.playground.smart_constraint_lines` | 8 | 1 to 100 | Constraint lines that add to a task's complexity |
| `aicc.playground.approval_valid_days` | 7 | 1 to 90 | How long a candidate-data approval stays valid |
| `aicc.ops.estimate_window_calls` | 50 | 5 to 500 | Recent calls behind a batch estimate |
| `aicc.ops.alert_ladder_pct` | 50,75,90,100 | 1 to 1000 each | Spend alert thresholds, percent of the daily limit |
| `aicc.ops.alert_history_days` | 14 | 1 to 90 | Days of spend alert history |
| `aicc.ops.reconcile_tolerance_pct` | 5 | 0.1 to 100 | Provider reconciliation tolerance (the specification's AT-G3 gate is 5) |
| `aicc.ops.error_view_rows` | 50 | 10 to 500 | Rows in the error and trace view |

The shipped Smart mode profiles are blank on purpose: no model id is hard-coded, so Smart mode says "not configured" until you set a profile.

---

## 3. The screens

### Overview (built)
Agent health, the queue, the approval inbox, spend and release state in one glance: how many versions wait for approval, open critical or high findings,
jobs queued or running, provider calls and estimated cost in the last 24 hours, and each agent's Draft, Staging and Production bundle. Reading and
Listening show PLANNED with the named owner dependencies still missing. The **Spend alerts** card (today's spend as a percentage of the daily limit, and any
day that crossed a threshold) is on the Operations tab (Spend and reconciliation), not on the Overview.

### Agents and bundles (built)
The registry of agents (Writing Assessment live, Writing Factory, Speaking Live, Speaking Factory, Reading Factory, Listening Factory) and their
**immutable release bundles**: provider and model configuration, prompt, rulebook version, review policy, output schema and knowledge sources. A bundle
never changes: any change is a new bundle with the next number and a content hash. Each agent has three pointers (Draft, Staging, Production).
**Promote** moves a pointer (Staging first, then Production, and Production accepts only the bundle that is staged); **Rollback** swaps a pointer back to
the previous bundle in one action. Both are Super Admin only, need a written reason and are audited. **Compare** two bundles to see what changed field
by field and how many prompt lines were added or removed. A planned agent (Reading, Listening, and the Writing and Speaking factories until their
milestones ship) cannot be promoted or run jobs, and cannot be activated while owner or build dependencies are open. The two live agents are
registered **observe only**: the candidate-facing Writing Assessment and Speaking Live runtimes keep their own pipelines until you adopt a pinned
bundle (owner decision D-02).

### Library and publishing (built)
Every asset (case notes and model answers, Speaking scenarios, Reading and Listening exams later) and its immutable versions. Search by skill, status,
title or topic. A version's content never changes; only its status moves, through the server-side state machine (section 5). From here a Super Admin
**approves**, **stages**, **publishes**, **unpublishes** and **rolls back**: unpublishing and rollback first show the **where-used** list (every mock or
practice target the version appears in) and need you to confirm you have read it. A high-impact asset can require two different Super Admin approvals.
A new asset starts as a DRAFT; a version that is not a clean PASS can be approved only by a labelled Super Admin override with a written reason of at
least 20 characters, and never when an unresolved clinical error, wrong answer key, leaked hidden fact or missing listening evidence remains.

### Review centre (built; model reviews ship OFF)
The **review inbox** lists versions that need a validator run, a review, a revision or a decision. **Validate** runs the deterministic checks first
(JSON schema, placeholder text, duplicate identifiers, and per-skill validators as they ship). **Start review** queues an independent model review at the
chosen profile: Light (two reviewers), Standard (three specialist reviewers on at least two providers) or Deep (five reviewers on at least two
providers). Each reviewer is a separate call that sees only the rubric, the rulebook-grounded prompt and the asset (the generator's private notes are
removed); it returns findings with an exact anchor and a verbatim quotation, which the software verifies (a quotation it cannot find is flagged). Findings
are merged without voting: one supported critical or high finding stays critical or high however many reviewers saw nothing. Adjudicate each finding
(uphold, resolve, dismiss). A Super Admin can open each reviewer's full input and output (reviewer snapshots) to prove blindness. **Self-check** proves
the rules through the real code and calls no provider.

### Writing Factory (built; not yet demonstrated)
**Simplified 17 Nov 2026.** Generate: describe the case in one sentence and press **Generate Case Notes** (profession, letter type, specialist, care setting,
difficulty and recipient are optional; letter type defaults to Auto-detect; the job is created, run and retried for you). Edit each of the four parts
(writing task, recipient block, case notes, model answer) directly. **Assess a candidate letter** takes photos (JPG, PNG, HEIC, WEBP), PDF, Word or text, many
pages, with thumbnails, reorder, rotate and preview; reads them one page at a time; lets you correct the text; auto-detects the letter type; and assesses
either in full (with case notes) or letter-only (language, organisation and genre, no overall score). See `09-OWNER-FIXES-STATUS-2026-11-17.md` and the flow
`08-FACTORIES-SIMPLIFIED-FLOW-2026-11-17.html`.

Generates case notes and model answers from a fact skeleton, shows source mapping, takes Arabic scoped edit instructions with a preview, and reuses the existing
Model Answer validator and booklet-text filter. It also imports existing Writing assets as drafts, re-validates them and exports. Every paid call it makes is
behind the same switches, the allowed providers, the daily dollar limit and the ledger; Writing paid calls stay refused until `aicc.writing.paid_calls_allowed` is switched on (the owner lifted the $0 Writing rule for the Command Centre only, D-01).
None of it has been demonstrated to you yet.

### Speaking Factory (built; not yet demonstrated)
**Simplified 17 Nov 2026.** Generate cards from an idea: describe the patient problem in a sentence and press **Generate Candidate and Interlocutor cards**
(profession defaults, card type and setting default to Auto, advanced options are collapsed). Both cards, the persona, the facts that may be disclosed and the
conditional response rules are created in one click; then review, assign a voice, run the spoken test, approve and publish.

Structured scenarios, paired cards, simulated-candidate runs, a validator and exposure check, the live card test and publication records. The real-audio live
card test has not been run by this build.

### Voice Studio (built; not yet demonstrated)
Voice presets, licence and consent records and the live card test. There is no live ElevenLabs route in the platform today (the live runtime is OpenAI or
Gemini), so the per-card voice is chosen from the current live voices (owner decision D-04, 13 Nov 2026: OpenAI GPT-Live primary, Gemini Live fallback, ElevenLabs only for previews, the voice library and Listening audio); no voice feature is claimed verified.

### QA Lab (built; not yet demonstrated)
Golden cases, reviewer evaluations and benchmarks, disagreement tracking, sampling, regressions and incidents, with a publish gate. The hidden planted-error
cases and the Writing Golden Set are owner-held and have not been supplied (D-05), so reviewer detection performance is not measured. The QA Lab's own cases
are assets of type `qa_case`. It does **not** read the candidate issues recorded in Operations: a person copies a confirmed issue's fixture text into a QA Lab case.

### Knowledge centre (built; not yet demonstrated)
Import of PDF, DOCX and text as untrusted data with injection signals reported, rulebook classes (official criterion, house style, unverified) and diffs.

### Reading and Listening (foundations built; generators not built)
The shared foundations (schemas, importer hooks, the 20/6/16 and 24/6/12 validators, publish gate and a self-check) are built and wired into the **Reading and
Listening** tab, and have not been demonstrated to you yet. The Reading and Listening **factories** are **not built**: their agents are PLANNED with the owner
dependencies listed (approved rulebooks, blueprints 20/6/16 and 24/6/12, source materials, voices). Generation, voice casting, audio production and publication stay
disabled until you supply and approve the source package and activate them. The Playground refuses Reading and Listening for the same reason.

### Jobs (built)
Ordered, resumable, idempotent jobs pinned to the exact bundle they started with. A failed job **resumes from the failed step**: steps that already
succeeded are never repeated, so no duplicate asset or ledger entry is created. A job stops as **blocked** when its recorded cost reaches its spend cap.
Only an ACTIVE agent can run jobs. The built-in step `noop` proves the wiring without a provider call.

### Usage ledger (built)
One entry per actual generation, review or audio call: job, step, provider, the model the provider reported, effort, input, output and cached units,
retries, latency, status and cost. Group by day, provider, model, agent, asset, job, kind, user or reviewer. **Estimated** is the platform's
calculation; **Actual** appears only where a provider reported a charge. A chat or app subscription is never API usage.

### Playground (built)
Try a task on one model, on several models side by side, or let rules pick the model. Every run is a real, paid, ledgered call and is refused when the
switches are off, the provider is not allowed or the daily limit is reached. **Nothing from the Playground is kept**: only the ledger entry and a SHA-256
fingerprint of the input are recorded.

* **The task.** Choose the skill (it grounds the call in that skill's rulebook), an optional profession and optional agent (you may add the agent's
  draft-bundle prompt to the instructions), output type (text or JSON), output language (British English or Arabic) and write the task in English or
  Arabic. Source material is treated as data, never as instructions. Four task presets fill the box for you.
* **Privacy gate (AT-X1).** Candidate scripts, recordings and personal information must not be used here unless anonymised and, for candidate material,
  approved. The gate scans for email addresses, phone numbers, long numbers, national-ID-like numbers, payment-card-like numbers and candidate or
  attempt identifiers, and you confirm "this input is anonymised". If the scan finds anything and you have not confirmed, the run is blocked before any
  provider is called. **Payment-card-like and national-ID-like numbers are never allowed**, confirmed or approved: remove them. If the input is candidate data
  (a candidate or attempt identifier, an email address or phone number, or you declared candidate material) a **Super Admin approval** is also required: you
  request it with a description of how the material was anonymised and the consent basis; it is bound to the exact input fingerprint (the task, constraints and
  source material), expires (default 7 days) and a Super Admin decides it at the bottom of the screen. A decision needs a written reason; if the deciding Super
  Admin also requested the approval it is a **self-approval**, which needs a reason of at least 30 characters that says why no other Super Admin decided it and is
  flagged "self-approved" on the record and in the audit log (a sole owner may be the only Super Admin, so self-approval is allowed but never silent). The scan
  cannot recognise a name, so your own confirmation matters. Recordings cannot be entered at all (text only). A word such as "candidate" or "account" in
  ordinary text does not trip the identifier check: it needs a digit in the identifier that follows.
* **Manual mode.** Choose provider, model and effort. The model list is what the capability probe recorded; any other id is accepted but marked *not
  live-probed*. The effort choices are low, medium, high, xhigh and max; blank sends no effort (an old `none` is read as blank). An effort is sent **only to an
  Anthropic-family provider** (where it turns on extended thinking); for any other provider the run is made with no effort and the result says so, and the usage
  ledger records the effort that was actually sent. An agent can be added only if it is **active** and belongs to the chosen skill. The result shows the output,
  cost, runtime, input, output and cached units, the ledger entry id and the usage record id. Every run writes an audit entry; if that entry cannot be written the
  result says so (the call is still in the usage ledger).
* **Compare mode.** Two or more configurations (up to the Tunables limit, default 3; the screen and the server both stop at it, the server counting the
  generations already recorded for the same comparison) get the same task, one paid call each. It needs `aicc.generation.enabled` **and** `aicc.review.enabled`.
  Each output is then reviewed **independently** by a separate reviewer model that is not told which model wrote it and never sees another output; a model can
  never review its own output. The review is a **quality rating** (1 to 5 on accuracy, completeness, follows instructions and clarity, plus a verdict): it is not an
  OET score, grade or pass mark. The output under review may repeat personal data that is already in the approved input, but new personal or candidate data that
  appears only in the output is refused. The screen shows each output with its exact configuration, runtime and usage, and a comparable score table (accuracy,
  completeness, follows instructions, clarity, verdict, defects, cost, runtime). The reviewer's quotations are checked against the output. No winner is chosen for you. A
  **combined output** is a new asset: write or paste it and **Save as draft asset**; it carries no review from the outputs it came from and must pass its
  own validation, independent review and human approval. Text that looks like personal data is refused when saving.
* **Smart mode.** Rules choose the route from the task's size, number of constraints, JSON output and reasoning keywords, using the three profiles on the
  Tunables page. **Preview the route** shows the complexity, the score, the reasons and the chosen profile before any money is spent. This is rules-based
  routing only: benchmark-driven routing is not available until representative evaluation data exists.
* **Estimates.** "Estimate one call" and the Batch estimate use the average cost of recent successful calls from the ledger; they are labelled estimates.

### Operations (built)
Six sections.

* **Providers and models.** The **provider status board** lists every active provider row with whether a key exists (never the key), whether the Command
  Centre may call it, the circuit state, the age of the last capability probe, the status of the last connection test (never the provider's error text,
  which can echo part of a request or a key) and the calls and failures of the last 24 hours. The **model catalogue** shows what the live probe recorded for each model (tools, vision, documents, JSON mode, embeddings, streaming, thinking,
  reasoning efforts, limits) and marks every unprobed model.
* **Spend and reconciliation.** **Spend alerts** show today's spend against the daily limit at the 50, 75, 90 and 100 percent thresholds and any past day
  that crossed one (alerts are shown only; the limit itself stops calls). The **batch estimate** helper multiplies a call count by the recent average.
  **Reconciliation** puts the ledger total by provider and day beside a place for a Super Admin to enter the figure read off the provider's own dashboard
  or invoice; the difference in percent is flagged above the tolerance (5 percent) and needs a written explanation (specification gate AT-G3).
* **Governance records.** Retention policy register, third-party processor register, backup records and restore-test records (the AT-X8 evidence log).
  Backup and restore records are never edited: a correction is a new record.
* **Candidate issues.** Record a problem a candidate reported about an exam item or a Speaking card. It opens a managed candidate issue (open, investigating,
  resolved, won't fix; stored as an `AiccDocuments` row of kind `candidate_issue`) with notes and a resolution. A confirmed bug can be **flagged for a regression
  case** by recording its fixture text; that is a handoff record only: the QA Lab does not read it yet, so a person builds the regression case in the QA Lab from
  it. A record describes the item, never the person: emails, phone and ID numbers are refused in every field, and the fixture text is also checked for candidate
  and attempt identifiers (the scan cannot recognise a name). The learner-facing "Report a problem" control is **not built**: the learner UI redesign freeze
  applies until you lift it (Reading and Listening answer-key reports already exist separately).
* **Errors and traces.** Failed and blocked jobs with the step that failed, and every failed provider call from the ledger with its job, agent and version.
* **Deferred features.** F11 (shadow assessment) and F12 (scoring drift monitor) are listed as deferred with the reason: they need staging-safe access to
  candidate marking, which stays closed until staging acceptance and your written release approval. They are not built.

### Audit (built; Super Admin only)
The append-only, hash-chained log of every edit, approval, override, promotion, rollback and publication, and (from the Playground and Operations) every
Playground run (a run whose audit entry could not be written says so on its result), candidate-data decision, statement entry and governance change. **Verify the chain** re-computes every hash and reports the first broken
sequence number, if any. A database trigger refuses any row update or delete.

---

## 4. What every status means

**Agent activation.** `active`: can run jobs and be promoted. `planned`: cannot generate, run jobs, be promoted or publish; shows what is still
missing. `disabled`: switched off. **Runtime binding.** `observe_only`: the registry records the agent but the candidate-facing runtime still uses its own
pipeline. `pinned`: the runtime reads its pinned bundle (not used yet). `not_applicable`.

**Bundle.** `draft`, `staging`, `production` (the pointer it is on) or `retired` (never promotable again).

**Asset version.** `draft`, `generated`, `schema_validated`, `code_validated` (deterministic checks passed), `in_review` (queued or running),
`revising`, `re_review`, then the review outcome: `pass`, `pass_with_minor_findings` (only low-priority comments, at most the controlled limit),
`needs_revision`, `blocked`; then `approved` (a human signed off the exact content hash), `staged`, `published`, `unpublished`, `archived`. Only the
platform sets a review outcome: even a Super Admin cannot force a PASS. A restored (archived) version returns to `draft` and travels the whole chain
again.

**Review result and degradation.** A review is **degraded** when a required reviewer role failed or fewer providers answered than the profile needs. A
degraded review is always BLOCKED and can never be a clean approval.

**Finding severity.** `critical`: wrong answer, unsafe clinical content, an undisclosed contradiction with the source, two defensible answers, a leaked
hidden fact or missing listening evidence. `high`: a mandatory rule violation, an unsupported clinical fact, or a question answerable from its stem.
`medium`: a style breach, weak distractor or avoidable ambiguity. `low`: cosmetic. House-style preferences are tagged and never rated above medium.
**Finding status.** `open`, `resolved`, `dismissed`, `overridden` (set aside by a labelled Super Admin override), `duplicate` (merged into the primary
finding).

**Job.** `queued`, `running`, `paused`, `completed`, `failed`, `cancelled`, `blocked` (spend cap reached). **Step.** `pending`, `running`, `succeeded`,
`failed`, `skipped`.

**Publication.** `staged`, `published`, `unpublished`, `rolled_back`.

**Ledger status.** `ok` or a failure (`error`, with an error code such as `timeout`).

**Provider board.** Circuit `closed` (healthy), `open` (calls refused until the open-until time), `half_open` (one probe call allowed), `always on` (the
Claude Max route, which is never switched off automatically). Probe status `ok`/`partial` (capabilities usable), `auth`, `rate_limited`, `network`,
`unknown` (fail closed: nothing is assumed).

**Playground privacy decisions (error codes).** `aicc_pg_privacy_unanonymised`: personal or candidate-looking data found, or candidate material declared,
and "anonymised" not confirmed. `aicc_pg_candidate_data_needs_approval`: a Super Admin approval is needed for this exact input. `aicc_pg_scan_incomplete`:
the scan could not finish; shorten the input. `aicc_pg_skill_planned`: Reading or Listening generation is not built. `aicc_pg_reviewer_not_independent`:
a model cannot review its own output. `aicc_pg_privacy_never_allowed`: a payment-card-like or national-ID-like number was found (never allowed, never approvable).
`aicc_pg_output_new_personal_data`: the output to review holds personal data that is not in the approved input. `aicc_pg_agent_not_active` and
`aicc_pg_agent_skill_mismatch`: the chosen agent is not active, or belongs to another skill. `aicc_pg_compare_limit`: the comparison already has the most models
Tunables allow. `aicc_pg_self_approval_reason`: a self-approval needs a fuller written reason.

**Candidate issue.** `open`, `investigating`, `resolved`, `wont_fix`; closing needs a written resolution.

**Reconciliation.** `within_tolerance`, `flagged_unexplained`, `flagged_explained`.

---

## 5. Critical guided journeys (specification section 11) and what runs today

| Journey | Steps | Today |
| --- | --- | --- |
| Writing | Choose profession, letter type and topic; create notes and answer; reviewers; inspect source mapping; Arabic scoped edit; re-review; approve; export or stage and publish | Reviewers, re-review rules, approval, staging and publication are built (reviews ship OFF; Writing paid calls need your D-01 decision). The Writing Factory tab (creation, source mapping, Arabic scoped edit, import, re-validation, export) is built but not yet demonstrated. An asset can also be imported or saved as a draft (the Playground can do it) and then validated, reviewed and approved |
| Speaking | Create scenario; render paired cards; multi-review and four simulations; choose and preview voice; Test This Card Live; approve; publish to selected mocks and the Live Virtual Patient | Multi-review, approval and publication records are built, and so are the Speaking Factory and Voice Studio tabs (scenarios, simulations, voice presets, the live card test, publish records); none of it has been demonstrated, and the real-audio live card test is built on 16 Nov 2026 and has never been run |
| Reading (after rulebook activation) | Select an approved blueprint; generate passages and 42 items; validators; blind, question-only and adversarial review; manual QA; PDF and online preview; approve and publish | Not built. The agent is PLANNED until you supply and approve the rulebook, blueprint (20/6/16) and source package |
| Listening (after rulebook activation) | Select blueprint; script and items; text QA; voice mapping; segment audio; alignment and audio QA; human listening sign-off; approve and publish | Not built. The agent is PLANNED until you supply and approve the rulebook, blueprint (24/6/12), sources and voices |

The admin screens use responsive layouts so approvals and previews are reachable on a phone; complex authoring and comparative review are laid out for
desktop. Mobile behaviour has not been demonstrated.

---

## 6. Where to look when something is wrong

* A run or review is refused: the message names the switch or limit (Tunables) that blocked it.
* A call failed: Operations > Errors and traces, then the Usage ledger entry for the call.
* The spend number looks wrong: Operations > Spend and reconciliation, and the runbook in `04-RUNBOOKS.md`.
* Something published should not be: Library and publishing > unpublish or roll back (read the where-used list first), then see the incident runbook.
* The audit log looks altered: Audit > Verify the chain, then the runbook.
