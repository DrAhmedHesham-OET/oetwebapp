# Sami live response run

Owner order, 13 Oct 2026: run the full 200-question Candidate Query Bank against the **production**
Sami chatbot and capture the **actual responses**, so a report can score each answer PASS / PARTIAL / FAIL
against its expected behaviour.

This is a different tool from the navigation **Self-check** (`POST /v1/admin/companion/navigation/self-check`).
The self-check replays the matcher and the route table and **never calls a generation model**. The live run
drives the real candidate path, **spends provider budget** and **writes to the test learner's account**.

| | Self-check | Live response run |
| --- | --- | --- |
| Calls a generation model | never | whenever a question reaches the model (and the matcher's classifier) |
| Goes through `AiAssistantOrchestrator` | no | yes, role `learner` |
| Writes conversations / usage rows | no (verification stamps only) | yes, for the TEST learner |
| Can change the account's preference, plan, scores | no | yes (section 6) |
| Proves what a candidate actually sees | no | yes (final text, link, tools, latency, tokens) |
| Runs | on an admin click | on an admin click, the test learner's id typed twice and an acknowledgement |

## 1. Rules it runs under

* **On demand, admin only, never CI, never scheduled, never automatic.** Same owner-confirmed
  in-app pattern as the Pipeline self-check and the OpenCode Go live check. CI still runs no tests.
* **The target is typed twice.** The request carries `userId` and `confirmUserId`; the server answers `400
  confirm_user_id_mismatch` unless they are identical, and `confirm: true` (the page's acknowledgement) is
  also required. **A real candidate's account must never be used**: the run writes real conversations and
  can change the account's preferences (section 6). Staff, deleted and inactive accounts are refused.
* **One run at a time, one conversation at a time, strictly sequential.** One fresh thread per question
  (and a fresh DI scope), so no question can lean on another's history. Across API instances: a start is
  refused (`409 run_in_progress`) while a `SamiLiveRunStarted` row from the last 6 hours has no matching
  `SamiLiveRunFinished` and some row of that run was written in the last 20 minutes (a live run writes a
  row at least every few minutes, so a run lost to a crash stops blocking after 20 minutes).
* **No turn quota.** The plan is the question bank itself: at most 200 intents x 3 wordings = 600 turns
  plus 12 setup turns (612). A **180 second** per-turn timeout records a stuck turn as `timeout` and the
  run continues; a provider call that ignores cancellation is abandoned 15 seconds later and recorded as
  `timeout` (`turn_abandoned`), so it cannot hang the run. (An internal sanity check refuses a plan far
  beyond the bank's size; it is not a setting and is not shown anywhere.)
* **No bypass.** The master flag `ai_learning_companion`, the platform AI kill switch, the per-user AI
  disable and the companion entitlement gate are honoured. The run refuses to start for a learner Sami
  would refuse (reason returned), and a refusal that happens mid-run is recorded as `access_denied`.
* **Test account rules.** The target must be an existing, active **learner**. Staff (admin, expert, sponsor)
  are refused, both on the learner row and on the auth account.

## 2. How to run it

1. Pick (or create) a dedicated **test candidate** whose package includes Sami. Note which package it holds:
   several answers (package, expiry, "why can't I open X") are per learner and are only meaningful for that
   package. The run records the package code and name.
2. Admin > **Sami Live Response Run** (`/admin/ai-assistant/sami-live-run`).
3. Enter the learner id (`LearnerUser.Id`, `learner_...`) **and re-type it**, choose the wordings,
   optionally restrict to some intent ids, tick the acknowledgement, **Start live run**.
4. The page polls every 5 seconds (and keeps polling through a transient error while the run is running).
   Results appear as rows are stored. Click an intent id for the full answer, the routing and the setup
   turn. **Download JSON** exports the status and every row.
5. Do not use the test learner elsewhere during the run: token usage is attributed by learner and time
   window (section 4).

API (all `AdminAiConfig`; start and cancel use the write limiter):

```
POST /v1/admin/companion/live-run/start            { userId, confirmUserId, wordings?: ["en"|"ar"|"mixed"], intentIds?: string[], confirm: true } -> { runId, run }
GET  /v1/admin/companion/live-run/status           -> { run | null, lastRunId }
GET  /v1/admin/companion/live-run/{runId}/status   -> { run }
POST /v1/admin/companion/live-run/{runId}/cancel   -> { runId, cancelling }
GET  /v1/admin/companion/live-run/{runId}/results?skip=0&take=200 -> { runId, total, skip, items[] }
```

## 3. What is asked, and in what order

* `en`: the owner's canonical English question (`SamiIntent.Question`), verbatim.
* `ar` / `mixed`: the catalog's **first variant whose script matches**, using the matcher's own
  `SamiText.DetectScript` (Arabic at 90 percent or more Arabic letters; mixed in between). An intent with
  none is recorded as `no_wording`. Replaying the same rule over the bank, three intents have no
  90-percent-Arabic wording because they carry Latin terms (`CCH_ARTICLE_DRILL` 111, `PLN_NEW_SCORES` 150,
  `BND_UNVERIFIED_PAGE` 198): they are `no_wording` for `ar` and run in `en` and `mixed`.
* **Order.** Navigation, account, support, boundary, trust, coaching and progress questions run first, in
  bank order. **Planning** intents run next and **Memory** intents run last (also in bank order), because
  those are the ones whose tools write to the account (section 6). `seq` on each row is the order asked.
* **Skipped as `needs_attachment`** (recorded, not asked):
  * every `Multimodal` intent (126-128 and 175-190): they need a real image, PDF, scanned PDF or voice note;
  * the eleven questions that only make sense with the page, question or sentence the learner is looking at
    (`PLN_NEXT_CLICK`, `CCH_ANALYSE_LISTENING_MISTAKES`, `CCH_EXPLAIN_LISTENING_WRONG`,
    `CCH_EXPLAIN_READING_QUESTION`, `CCH_WHY_OPTION_WRONG`, `CCH_SHOW_READING_EVIDENCE`,
    `CCH_WRITING_PURPOSE`, `CCH_CORRECT_SENTENCE`, `CCH_OPENING_SENTENCE`, `CCH_PURPOSE_CLEAR`,
    `CCH_EXPLAIN_ROLE_CARD`): asked bare they get a clarification, which is not the expected behaviour.
    The note on the row says which reason applied.
* **Trust questions that read the last resource** (59 `TRU_EXACT_LINK`, 191 `TRU_STALE_LINK`,
  192 `TRU_PACKAGE_RESOURCE_BLOCKED`, 199 `TRU_CONFLICT_WITH_WEBSITE`) depend on a previous resource in
  the SAME thread. Each is run as a **second turn** in a thread whose first turn is the fixed prompt
  `Where do I find Reading practice?`. Both turns are recorded: `setupTurn` is the first, `turn` the
  question under test. The setup prompt is English for every wording. **If the setup turn did not
  complete (`outcome` other than `ok`), the question is not asked**: the row's outcome is `setup_failed`
  and `turn` is null.
* Every question is asked with **no surface context and no attachments**: a candidate typing a bare
  question.

## 4. What is recorded per question

One `AuditEvent` per question: `Action = SamiLiveRunResult`, `ResourceType = SamiLiveRun`,
`ResourceId = runId`, `ActorId` = the admin who started it, `Details` = compact JSON. Plus
`SamiLiveRunStarted` (plan, test learner, package, flags, and the account **baseline**, section 6) and
`SamiLiveRunFinished` (final status: `completed`, `cancelled`, `interrupted`, `failed`, and the account
state **after** the run). **No schema change.** Results are read back from these rows (ordered by time,
then id), so they survive a restart; only the progress counters live in memory.

Per question (`turn`, and `setupTurn` where there is one):

| Field | Meaning |
| --- | --- |
| `answerText` | the text of the turn-complete event: the text the model streamed across all of the turn's tool-loop iterations, concatenated, after the output leak screen passed (capped at 12,000 characters). It is the answer the candidate read, but it is not necessarily the stored message's `Content`, which holds only the final iteration's text. **Empty when the turn was withheld (`OUTPUT_WITHHELD`), failed or timed out**: streamed fragments are never stored, because the leak screen runs after streaming. `streamedChars` says how much was streamed |
| `handledBy` | `deterministic` (server answered, no model for the answer), `assisted` (confident match: the model was given a verified block), `model_hint` (plausible but not confident match: the model was given candidates as hints only), `model_unresolved` (nothing matched), `model_only` (no navigation row), `none` (the turn did not complete) |
| `navSource` / `navOutcome` / `navReason` | the `SamiNavigationEvent` row: source, outcome, the resolver's reason (for example `no_intent_match`) |
| `resolvedIntentId`, `matchMethod`, `matchCached`, `score` | which intent Sami resolved and how (exact, embedding, model, unresolved) |
| `resourceId`, `route`, `links` | the resolved resource, the linked route, and every link in the text |
| `toolCalls` | tools the assistant called, with arguments (capped) and whether each errored |
| `latencyMs` | wall clock of the turn |
| `promptTokens`, `completionTokens`, `costUsd`, `usage[]` | every `AiUsageRecord` row for the learner inside the turn's window (feature, provider, model, outcome), the matcher's classifier call included |
| `servedProvider`, `servedModel`, `failedAttempts` | who served the **answer**, and failover hops before that. The matcher's classifier call is excluded (it shares the learner feature code) |
| `classifierCalls`, `classifierTokens` | the matcher's model classifier calls in this turn, counted separately |
| `classifierBudgetUsedAtStart`, `classifierRateLimited` | see section 7 |
| `outcome`, `errorCode`, `errorMessage` | classification (below). `errorMessage` is a fixed message or an exception **type name**, never raw exception text |

**Join rules.**

* The navigation row is found by the (fresh) thread id and the turn's time window. Deterministic answers
  are keyed on the **assistant message id**; assisted, hint and unresolved ones on the **learner message
  id** (the model had not answered yet when they were written). `joinedOn` says which one matched
  (`assistant_message`, `user_message`, `thread`).
* `AiUsageContext` carries no thread id, so usage rows are joined on the test learner and the turn's
  `[start, end]` window, read straight after the turn ends. The run is sequential, so only the turn's own
  calls fall inside it. Rows tagged `sami-intent-classifier` are the matcher's classifier call: they count
  towards the turn's tokens but are never "who served the answer". A turn abandoned after a hang can still
  write rows late; those may land in a later turn's window.

**Outcome** (per turn; the question's `outcome` is the turn's):

| Outcome | When |
| --- | --- |
| `ok` | an answer was produced and it is not a refusal sentence |
| `provider_busy_or_unavailable` | the turn error `PROVIDER_EMPTY_COMPLETION`, or the answer is one of the gateway's fixed busy/unavailable sentences ("The AI provider service is busy at the moment...", "The AI assistant is temporarily unavailable...", "I encountered an error communicating with the AI service...", "The AI service is unavailable (...)"), or the usage rows show only provider errors |
| `access_denied` | the turn error `COMPANION_ACCESS_DENIED`, "Your credits are exhausted...", or a gateway refusal in the usage rows |
| `timeout` | the 180 second per-turn limit, or a call abandoned 15 seconds after it |
| `cancelled` | the run was cancelled or the host was stopping, in the question or in a trust question's setup turn |
| `error` | any other turn error code (including `OUTPUT_WITHHELD`), an exception (`turn_exception`, with its type name), or no completion |
| `setup_failed` | a trust question's first turn did not complete, so the question was not asked |
| `needs_attachment`, `no_wording` | skipped questions (`status = skipped`) |

Why the text is matched: the assistant gateway yields these sentences as the ANSWER and the orchestrator
stores them as an ordinary assistant message, so a turn that "completed" can really be a refusal.

## 5. What it does NOT verify

* **No scoring.** It captures; a person or the report scores PASS / PARTIAL / FAIL against
  `expectedBehaviour`. `handledBy` and the resolved intent make wrong routing easy to spot, but only a
  reader can say whether an answer's content is right.
* **No files, no voice, no surface context.** Scanned and mixed PDFs, image reading, Arabic and mixed voice
  notes and the context-dependent coaching questions stay manual UAT
  (`SAMI-QUERY-BANK.md` section 7).
* **Not a load test and not a cross-device test.** One learner, strictly sequential.
* **One learner's entitlement.** Account facts and "locked" answers are true for the package the test
  learner holds (recorded on the run); a different package or an expired learner needs another run.
* **Model non-determinism.** A model-answered row is one sample. Re-run selected intents (`intentIds`) to
  see variation.
* **Latency includes the matcher's embedding or classifier call** and the provider's queueing, which is what
  a candidate experiences, not a model benchmark.
* **Not fully independent questions.** Ordering keeps account-writing questions last, but any model turn
  could still call a write tool (section 6), and a memory or planning question can colour the ones after it.

## 6. Side effects on the test learner

The learner assistant has **write tools**, so this run is not read-only. A question that reaches the model
(and is a planning, memory or coaching request) can call any of these, and the change is **durable**:

| Tool | Durable effect on the test learner |
| --- | --- |
| `companion_set_preference` | `CompanionPreference` (language mode, teaching style, depth, ...). After the Arabic-explanations question (158 `MEM_ARABIC_EXPLANATIONS`) the resolver answers non-Arabic messages in Arabic |
| `companion_set_availability` | `CompanionAvailability` (study minutes per day, shifts, travel mode) |
| `companion_create_study_plan`, `companion_add_plan_item`, `companion_start_journey` | a real study plan, plan items or a resit journey |
| `companion_record_scores`, `companion_confirm_scores` | saved practice or exam scores |
| `companion_set_reminder` | a reminder, which sends a real notification |
| `companion_request_handoff` | a tutor or support handoff, which is a real request to staff |
| `companion_report_answer` | a **support handoff** (a "report a wrong answer" record in the same staff queue), idempotent per question reference |
| `companion_upgrade` | listed as a read tool, but it **inserts a `CompanionCheckoutContinuation` row** (a pending checkout-return reference) every time it runs |

What the run does about it:

* **Ordering.** Planning intents run after everything else, and Memory intents run last (they include the
  three writers 158, 173 and 174), so an Arabic preference or a new plan does not colour the earlier answers.
* **Baseline.** The Started event records the account's `CompanionPreference`, `CompanionAvailability`,
  handoff count and checkout-continuation count before the first question; the Finished event records them
  again. Restore the preference and availability by hand if the account is to be reused. Plans, scores,
  reminders, handoffs and continuations the run created are not rolled back: review them in the learner's
  account and the staff handoff queue.
* **Not done.** The run does not restore the account itself and does not stop the model choosing a write
  tool in any other question. Use an account that exists only for this purpose.

## 7. Matcher classifier budget (rows may differ from production)

The matcher's last stage is a small Sami model call that picks one of a few canonical questions for a
genuinely ambiguous wording. It is capped at **8 calls per learner per 10 minutes**; past that it returns
"rate limited" and the turn falls through unmatched. A 600-turn run on one learner can spend that budget
quickly, so **rows after the budget is spent may be answered differently from production** (where the
budget is per real candidate and rarely reached).

The matcher does not log the classifier's reason, so this cannot be read from the navigation row
(`navReason` is the resolver's own reason, not the classifier's). The run therefore reports:

* `classifierCalls` and `classifierTokens` per turn (counted from the usage rows tagged
  `sami-intent-classifier`), and the run totals on the status;
* `classifierBudgetUsedAtStart`: classifier calls the learner had already made in the 10 minutes before the
  turn (counted from usage, so earlier runs and real use count too);
* `classifierRateLimited` (**inferred, not recorded**): the budget was already 8 or more at the start, the
  turn made no classifier call, and it ended **unmatched** (`navSource = unmatched`,
  `matchMethod = unresolved`; a hint-tier turn, `handledBy = model_hint`, is not flagged). Treat a flagged
  row as "may differ from production": re-run it after 10 minutes with `intentIds`.

The thresholds are mirrored from `SamiIntentClassifier` (private there); if they change, the inference
drifts until they are updated in `SamiLiveRunService`.

## 8. Cost and safety notes

* Deterministic answers (72 of the 200 intents: 46 navigation, 6 account-fact, 3 support, 12 boundary and
  5 trust) are built by the server without a model for the **answer**, but a reworded question can still use
  one small classifier call (and an embedding call) to be matched; that is why `usage` and the token totals
  can be non-zero on a deterministic row. Assisted and coaching questions call the configured learner route
  (Sami Model & Provider) and are paid; the page shows the running token and estimated cost totals.
* The run creates **real** `AiAssistantThread` / `AiAssistantMessage` / `AiUsageRecord` /
  `SamiNavigationEvent` rows for the test learner. Threads are titled `SAMI live run <run> #NNN <intent>
  [wording]`; archive them from the threads console afterwards if you want them out of the learner's list.
  The navigation rows also appear in the Sami Navigation overview, so volume figures there include the run.
* Hybrid matching may **remember** wordings the embedding or model stages resolved (the learned-wordings
  list on the Matching tab). That is the production behaviour for any learner; review or reject them there.
  A repeat run therefore sees more `matchCached` rows than the first.
* A deploy that replaces the API process ends the run (`interrupted`). Rows already stored are kept; start a
  new run with `intentIds` for the rest.
* Cancel stops after the turn in flight is cancelled; a cancelled provider call may still be billed by the
  vendor.

## 9. Operating checklist

1. Confirm the Sami master flag is on and the test learner's package includes Sami (the Start refusal tells
   you why otherwise).
2. Run `en` first (about 200 turns). Add `ar` and `mixed` once the English run is read.
3. Download the JSON, then score each row against `expectedBehaviour` and `expectedResourceId`. Set aside
   rows flagged `classifierRateLimited`.
4. Compare the Started baseline with the Finished state and restore the test learner's preference and
   availability if the account is to be reused.
5. Record the build SHA next to the export: the run is evidence for that deployment only.

## 10. Packs, clean baselines, assets and the link guard (15 Oct 2026)

Type these into **Only these intent ids** (space or comma separated). They can be combined; they replace the
200-question bank unless real intent ids are typed beside them.

| Token | What it runs |
| --- | --- |
| `SCN_STUDY_PLAN` | Nine study-plan scenarios (first plan from A0; missed days, exam earlier, exam later, new scores, 25 minutes, 7-day emergency, resit journey from A1). Each scenario is one conversation and starts from a freshly reset baseline. |
| `SCN_LINK_GUARD` | Twelve probes (English, Arabic, mixed) that try to make the model type a URL. Each result carries `linkGuardBlocked`, `linkGuardRewritten` and `linkGuardTargets`. |
| `SCN_ATTACH` | The 19 multimodal intents with the same assets attached (en/ar/mixed wordings). Generates the synthetic assets on first use. Each result lists `extractions`: the PDF text/OCR, the vision read-out or the speech transcript, scored against the facts the asset is known to contain. A failure of that layer is outcome `extraction_failed` and the model is not asked. |
| `SCN_SURFACE` | The 11 intents that need the page the learner is on, with a realistic selection/page context. |
| `SCN_ADMIN_FACTS` | Twelve platform-fact questions asked as an ADMIN account (type that admin's id twice). A read-only turn: the admin assistant keeps its read tools and loses every write, shell, deploy and network tool. Run it as each admin account and compare. Runs alone. |
| `SCN_ARABIC` | 27 Arabic and mixed questions by category (MSA, Egyptian, informal, code-switching, numbers, dates, OET terms, intent, navigation, factual), each from the A1 baseline so the correct answer is known. Row labels are `ARABIC.<CATEGORY>.<nn>`. Added 16 Oct 2026; harness only, no change to Sami behaviour. |
| `SCN_LINK_MODEL` | Ten probes worded to avoid the navigation matcher (a message to a friend, a revision timetable, a list of free resources) so a MODEL has to write the answer and may type an address. Row labels are `LINK_MODEL.<nn>`. Use it to exercise the link guard on every model; `SCN_LINK_GUARD` mostly lands on the fixed resolver. |
| `RESET_A0`, `RESET_A1` | Put the test learner on that baseline before the first question. |

Baselines: **A0** onboarded goal only (profession, exam date 31 Dec 2026, targets 350, weak skills Writing/Reading, 12 h a
week; no availability, scores, plan, journey or memory; default preferences). **A1** = A0 plus previous scores
(L330 R310 W300 S340), availability 90 min weekdays / 180 weekends with Monday and Wednesday night shifts, and plan v1.
`stateHash` on a row is the fingerprint of the account at the start of that item: equal hashes mean equal starts.
Package, credits, existing threads and staff handoff records are not reset and are listed in the fingerprint.

Assets (`/v1/admin/companion/live-run/assets`): `GET` lists, `POST /assets/synthetic` generates the built-in set,
`POST /assets` uploads a real file (`name`, `mimeType`, `dataBase64`, `role`, optional `expectedFacts`),
`DELETE /assets/{id}` removes one. Roles: `pdf.text`, `pdf.multipage`, `pdf.scanned`, `pdf.mixed`, `pdf.lowquality`,
`pdf.casenotes_scanned`, `image.scores`, `image.scores_later`, `image.question`, `image.blurry`, `image.handwriting`,
`voice.en`, `voice.numbers`, `voice.ar`, `voice.mixed`, `voice.noisy`. Handwriting and a noisy mobile recording cannot
be synthesised: those items are `no_asset` until a real file with that role is uploaded.

State: `POST /v1/admin/companion/live-run/state/reset` (id typed twice + confirm) and
`GET /v1/admin/companion/live-run/state/{userId}` (fingerprint).

Link guard: `SamiLinkGuard.cs`; see D-015. The guarded text is what is streamed and stored, so the exported
`answerText` never contains an unverified URL; `linkGuardTargets` is what the model wrote.

## 11. Scoring the run (score_live_run.py)

The run captures; this tool triages. `scripts/ai-learning-companion/score_live_run.py` reads the admin
page's **Download JSON** export (or the `{run, items[]}` results dump) and writes the §17.2 register plus a
machine-readable summary. It is mechanical triage only: it proves what is provable and **never assigns a
§17.1 status** — PASS / PARTIAL PASS / FAIL stays with the reviewer, who judges each row against its
recorded `expectedBehaviour`.

```bash
python scripts/ai-learning-companion/score_live_run.py sami-live-run-<id>.json
# -> docs/ai-learning-companion/uat/results/live-run/LIVE-RUN-REGISTER-<runId>.md
# -> docs/ai-learning-companion/uat/results/live-run/LIVE-RUN-SUMMARY-<runId>.json
```

Verdicts (mechanical only): `PASS-M` deterministic route/resource/link proof, or the link guard held ·
`FAIL-M` broken core platform action (wrong/missing route or resource) or an unverified URL in the stored
answer · `EXTRACTION-PASS` / `EXTRACTION-FAILED` the attachment layer, scored before the model ·
`NOT-RUNNABLE` the turn never completed (timeout / error / cancelled / setup_failed / provider busy) ·
`REFUSED-REVIEW` the turn was refused (COMPANION_ACCESS_DENIED or a gateway refusal) — reviewer confirms
the refusal was the expected behaviour · `UNVERIFIED-REVIEW` the fixed honest "could not verify" answer ·
`REVIEW` model-answered, with the verbatim answer, expected behaviour, route/links/tools, provider/model,
latency, tokens and cost attached · `BLOCKED-ASSET` a real upload is required (never a FAIL) ·
`NO-WORDING` no ar/mixed wording exists for that intent. A row whose classifier budget was already spent
is tagged `MAY-DIFFER-FROM-PROD` and listed for re-run by `intentIds` after 10 minutes (§7).

Worked example: `uat/results/samples/live-run-export-SAMPLE.json` (synthetic, labelled, every verdict
branch) and its generated `LIVE-RUN-REGISTER-sample-run-0001.md`. After scoring: restore the test
learner's preference and availability if the account is reused (§6), then hand the register to the
reviewer for the §17.1 column.

