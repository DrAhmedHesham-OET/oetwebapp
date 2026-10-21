# AI pipelines — flowchart, admin control guide and report

Owner order of **11 October 2026**, confirmed **FINAL and PERMANENT on 15 October 2026**: Gemini is the final
grading fallback and the grading order is the **paid Anthropic API first, then the Claude Max pool, then Gemini**.
The previously planned automatic reversal to "Claude Max first" on 25 October 2026 is **cancelled**. Everything
below is managed from **`/admin/ai-pipelines`** (no code change, no deploy).

> Honesty rule of the page: every USD figure is an internally tracked estimate (provider-reported tokens × list
> price), and every subscription figure comes from our own sidecar counters. Neither Anthropic nor OpenAI exposes a
> balance or usage API for consumer subscriptions or promotional credit, so nothing is "provider-verified".

---

## 1. What is configured now

### Grading (Writing grading and Speaking grading — the two stages this order changes)

| Period | 1st | 2nd | 3rd (final fallback) | Switched off (still listed) |
| --- | --- | --- | --- | --- |
| **Permanent (now and from 25 Oct 2026)** | Anthropic API (paid, spends the monthly credit) | Claude Max pool | **Google Gemini API** | Codex, Z.AI |
| ~~From 25 Oct 2026 00:00 UTC~~ | ~~Claude Max pool~~ | ~~Anthropic API~~ | ~~Google Gemini API~~ | ~~Codex, Z.AI~~ — **CANCELLED** |

* "Claude Max pool" = the Claude Max subscription accounts (`writing-claude-sub`, `writing-claude-sub-2`). The
  account with the most quota left is tried first inside the pool; an account that is not activated is skipped.
* Codex and Z.AI stay in the list **switched off** so you can see them, switch them back on, and prove with the
  self-check that they are no longer called.
* Reviewers (Writing reviewer, Speaking reviewer) and Speaking live voice are **unchanged**.

### Everything else (unchanged)

| Stage | Order |
| --- | --- |
| Writing reviewer | Codex subscription → Anthropic API → Z.AI (as saved on the page) |
| Speaking reviewer | Codex subscription → Anthropic API → Z.AI (as saved on the page) |
| Speaking live voice | OpenAI GPT Live → Gemini Live (as saved on the page) |

### Per-step limits (defaults, editable per step)

| Stage | Claude Max | Anthropic API | Gemini |
| --- | --- | --- | --- |
| Writing grading | 2 attempts × 420 s | 1 attempt × 300 s | 2 attempts × 240 s |
| Speaking grading | 1 attempt × 900 s | 1 attempt × 900 s | 1 attempt × 300 s |

Models: Claude steps send `claude-opus-5-5` at HIGH effort; the Gemini step sends `gemini-3.5-flash` (the model the
platform already calls for pronunciation scoring). Change a model in the step's **Model** field.

---

## 2. Flowchart — what happens to one submission

```mermaid
flowchart TD
    A([Candidate submits a letter / finishes a role-play]) --> B[Submission and transcript saved first<br/>nothing can be lost]
    B --> C[Read the SAVED order of the stage<br/>one uncached read per run]
    C --> D{Credit guard<br/>credit low and API ahead of Max?}
    D -- "balance above reserve ($20)" --> E
    D -- "at/below reserve" --> D1[API moved behind the Claude Max pool<br/>for this run only]
    D -- "at/below floor ($5)" --> D2[API left out of this run only]
    D1 --> E
    D2 --> E
    E[Account pool: inside each subscription group<br/>the account with most quota left goes first] --> F

    subgraph F [Grading steps in saved order - each only after the previous one failed]
        direction TB
        F1[Step 1<br/>attempts x time limit] -->|fails: error / quota / timeout| F2[Step 2]
        F2 -->|fails| F3[Step 3: Google Gemini API<br/>final fallback]
    end

    F1 -->|succeeds| G
    F2 -->|succeeds| G
    F3 -->|succeeds| G
    F3 -->|fails| H[Grade stays saved and retryable<br/>candidate is not charged twice]
    G[Grade saved] --> I{Reviewer stage on?}
    I -- yes --> J[Reviewer: Codex -> API -> Z.AI<br/>may adjust within controlled limits]
    I -- no --> K
    J --> K([Result shown])
    J -. "reviewer fails: grade kept as is" .-> K
```

Rules the flow keeps (all enforced in code):

* A later step is tried **only inside the same submission and only after the earlier one actually failed**. Nothing
  carries over to the next submission; the next one starts at step 1 again.
* The saved order is read once per run. A change applies to the **next** run; a run in flight finishes on the order
  it started with.
* A skipped step costs nothing: switched off, provider inactive, or no credential → it is left out of the plan and
  shown with the reason.
* A control-plane refusal (candidate has no credits, feature policy, ungrounded prompt) is never failed over.

### How a scheduled change is applied (and why the 25 October reversal is cancelled)

```mermaid
sequenceDiagram
    participant Owner as Owner (11 Oct / 15 Oct)
    participant Table as AiPipelineScheduledChanges
    participant Worker as Schedule worker (every API slot and the worker, 30 s)
    participant Store as AiPipelineStore (the only writer)
    participant Stage as Saved order (versioned)

    Owner->>Table: one permanent change per grading stage (created once at deploy)
    Note over Table: "API first" due now<br/>the 25 Oct "Max first" reversal is retired and cancelled
    Worker->>Table: due and pending?
    Table-->>Worker: api-first (now)
    Worker->>Store: claim atomically, then apply
    Store->>Stage: new version, kind "scheduled", audited
    Note over Worker,Stage: ... API, Max pool, Gemini ... — this order is permanent
    Worker->>Table: due and pending? (25 Oct 00:00 UTC)
    Table-->>Worker: nothing due — the reversal row was cancelled on boot
```

On startup `AiPipelineStore.SeedOwnerSchedulesAsync` cancels any row whose fixed id is listed in
`AiPipelineOwnerSchedules.RetiredIds` (the two `owner-20261025-max-first-*` rows) while it is still **pending**, so
the permanent order can never be flipped on 25 Oct 2026. A row that is already applied is left as history.

---

## 3. What you can see and control on `/admin/ai-pipelines`

| You want to… | Where on the page | How |
| --- | --- | --- |
| See which provider/model is **first, second, final** | The pipeline card of each stage (Writing grading, Writing reviewer, Speaking grading, Speaking reviewer, Speaking live voice) | Numbered rows, top = tried first. "Next run starts on" names the first ready step. |
| See which **account / API / subscription** really served | Same card: **Last served by** and the **Model check** strip (models actually sent in the last 7 days); **Subscription accounts** section | Read from the call records, not from a setting. |
| **Change the order** | Pipeline card | Drag the grip or use ↑ ↓, type a reason, **Save order**. Applies to the next run on every server. |
| **Switch a provider on/off in one pipeline** | Pipeline card → the switch on the row | **Save order**. |
| **Switch a provider off everywhere** | **Keys & providers** → *Active* | Immediate. Every pipeline and feature skips it. |
| Add or rotate a **key**, test a connection, discover models | **Keys & providers** | *Add key / Update key*, *Test*, *Discover models*. Keys are encrypted and never shown again. |
| Add a new provider/model to grading | Pipeline card → *Add a step*; first run **Benchmark a model** | A model that leaves Claude needs a passing benchmark run id (see §6). |
| Keep **reviewer routing separate** from grader routing | Each reviewer is its own card with its own order and its own on/off switch | Independent of grading. |
| **Writing** and **Speaking** separately | Separate cards and separate versions | Each has its own history and rollback. |
| See **usage, quota and cost** | **Cost by stage**, **Usage by provider**, **Subscriptions**, **Subscription accounts**, **Credits & grants** | Windows: today / 7 days / 30 days / all time. |
| Understand **automatic fallback** | **How to manage AI pipelines** (diagrams drawn from your live order) and §2 above | |
| **Schedule a temporary change** | **Scheduled changes** (top of the page) | Arrange a card without saving, choose pipeline + time, **Schedule this order**. Cancel any pending one. |
| **Undo** | Card → *History* → *Restore this*, or *Restore built-in order* | Nothing is ever deleted. |
| **Prove it** | **Pipeline self-check** (optionally with live probe) | Plan follows saved order, disabled steps never called, what served since the change, scheduled changes. |
| **Change how deep a grade thinks** | Grading card → **Grading effort** | One value for the whole stage. Every step grades at it. **Save order**. |
| **Check that a model really works on an account** | **Subscription accounts** → a Claude Max card → **Test a model on this account** | One small live call on the model id you name. Writes nothing. |

### Grading effort — one depth for the whole stage (owner directive 2026-10-21)

* **Grading effort** on a grading card sets ONE value for that stage (default `high`, or `low` / `medium` / `high` /
  `xhigh` / `max`). Every step of the stage grades at it, so the same candidate is **never** graded at a different
  depth depending on which route happened to serve the run.
* The value is sent to the route as the request's reasoning effort, and the **Claude Max sidecar now honours it**
  (before, the API hop was pinned in code and the sidecar was pinned by its own environment variable, so the two could
  disagree). One place, one value, both routes.
* **Max** can spend the whole answer budget and answer nothing. When that happens the sidecar retries the same call once
  at the safe effort (`high`) instead of failing the grade, and the API logs the fallback
  (`x-oet-effort-fallback`) so it is never silent.
* The stage's effort is saved on every step of that stage and shown in the step rows.

### Testing a model on one subscription account (owner directive 2026-10-21)

* Each **Claude Max** account card has **Test a model on this account**: one small live call on the model id you name
  (blank = the model that account already uses) at the effort you choose. It answers which model **really** served the
  call, so a model your plan does not include is visible instead of guessed.
* Use it **before** saving a cheaper model as a step: e.g. `claude-haiku-5-5` is only proven on the Max plan once a
  probe says so. A refusal is a normal answer ("Model refused"), not a platform failure.
* It writes nothing, costs a few output tokens of that account's subscription, runs only when an admin clicks it, and
  never runs on a schedule or in CI.

### Which model for which job (owner guidance, 2026-10-21)

* **Opus (`claude-opus-5-5`) grades the letters and the speaking assessments.** It is the approved grading model; the
  card's *Model check* keeps it that way.
* **Haiku is the cheap, fast tier.** It is a good fit for non-scoring work (explanations, vocabulary cards, assistant
  chat, first-pass triage) and for a cheap extra hop, but it should not silently replace the grader on a scored
  assessment. If you want it on a scoring step, probe it first and expect a benchmark run id only if the model leaves
  Claude (Haiku is still Claude, so it does not need one).

### Scheduled changes — details

* A scheduled change is only a request until its time. At its time the server saves it as an ordinary new version of the
  stage (History kind **scheduled**, actor "Scheduled change", with an audit event), exactly like a manual save.
* It changes **order and on/off switches**. Model, attempts and time limit stay as saved for steps that already exist,
  so tuning you do later is never reverted.
* A manual change made before the time does **not** cancel the schedule; the schedule still applies at its time.
  Cancel it from the table if you no longer want it.
* Creating one runs the same checks as *Save order*: at least one working step, Claude Max off needs the typed
  confirmation, and a model that leaves Claude needs a passing benchmark run id.
* If a change cannot be applied (for example a provider row was deleted) it is retried for 15 minutes, then marked
  **Failed** with the reason, and the self-check shows it. The saved order is left exactly as it was.
* Apply happens in every process every 30 seconds, and also when the page is opened; each change is claimed
  atomically so exactly one process applies it.

### The credit guard (permanent-order clarification)

The permanent order puts the paid Anthropic API **first**, so the guard is active by design: it protects the
monthly credit by moving the API **behind the Claude Max pool** at or below the reserve ($20), and by leaving it
out entirely at or below the floor ($5). The saved order is never changed — this is a runtime layer only. The
guard stands down when a Max hop already precedes the API hop (its own earlier demotion, or a deliberate admin
reorder). The page says so under *Credits & grants*. Reserve and floor are `AiPipeline:CreditGuard:ReserveUsd`
and `FloorUsd`; the grant and its spend are on *Credits & grants*.

---

## 4. Gemini — how the key and the model are wired

* Registry row **`gemini-text`** ("Google Gemini API (text grading fallback)"), OpenAI-compatible endpoint
  `https://generativelanguage.googleapis.com/v1beta/openai`, default model `gemini-3.5-flash`, TextChat category,
  active, **not** auto-selected (it answers only where a pipeline names it).
* **Key:** the row has no key of its own. It uses the Gemini API key that already funds live voice
  (`LiveVoice:GeminiApiKey`), exactly as the Speaking audio judge shares the OpenAI live-voice key. A key pasted on the
  row (**Keys & providers → Add key**) wins. If neither exists the step shows **"no credential"** and is skipped; grading
  continues on the other steps.
* **Prices** on the row ($0.0015 / $0.009 per 1K tokens, from the published Gemini 3.5 Flash list price) feed the
  usage and cost figures; edit them on the row if Google's price differs.
* Use **Test** to confirm key + model, and the capability probe (AI Providers) to record JSON mode, streaming and
  context limits for the model.

---

## 5. How to verify it live (10 minutes)

1. `/admin/ai-pipelines` → **Scheduled changes**: the API-first change shows **Applied** (one per grading stage)
   and the 25 Oct "Max first" reversal shows **Cancelled** (never Scheduled/Applied).
2. Writing grading and Speaking grading cards: version moved up by one, rows read **Claude API → Claude Max →
   (Max account 2) → Google Gemini API**, with Codex and Z.AI **Off**. "Next run starts on" = Claude API.
3. **Keys & providers**: *Google Gemini API* shows a key (or add one) and **Test** answers *ok*.
4. **Pipeline self-check → Run with live probe**: every enabled step answers; `plan_follows_saved_order` passes;
   `scheduled_changes` shows no pending 25 Oct entry (it is cancelled).
5. After the next real submission: **Last served by** names Claude API and the exact model.
   Optional fallback proof: switch the first two steps off for one Writing run you submit yourself, confirm
   **Last served by** names Google Gemini API, and switch them back on.
6. The order never flips: nothing is scheduled on or after 25 Oct 00:00 UTC; the grading order stays
   Claude API → Claude Max → Gemini.

---

## 6. Decisions and caveats you should know

1. **Benchmark gate.** A model that leaves Claude in a scoring stage normally needs a passing benchmark run id
   (owner decision D2). The Gemini step was added by your direct order and therefore **has no benchmark run**. It only
   answers after Claude Max and the API have both failed. To record evidence, use *Benchmark a model* (stage
   *Writing grading*, provider *Google Gemini API*, model `gemini-3.5-flash`). Note that the benchmark caps replies at
   900 tokens; a thinking model can spend that on reasoning and read as `invalid_completion:length` — that is a
   benchmark-cap artefact, not a grading failure.
2. **Z.AI** was the 4th grading step (2026-10-09). It is switched off in the two grading stages so that Gemini is
   truly final; it is untouched in the reviewers. Re-enabling it needs a benchmark run id like any non-Claude model.
3. **Codex** is off in the two grading stages only. The Codex accounts still serve both reviewers.
4. **Gemini 3.5 Flash price** is from third-party price trackers (Google's pricing page was not retrievable); confirm it.
5. **Not tested by CI** (there is none by owner directive); the verification above is the evidence.

---

## 7. Reference

* Admin API (all under `/v1/admin/ai/pipelines`, permission `ai_config`): `GET ""` (stages, providers, schedules),
  `PUT /{stage}`, `GET /{stage}/history`, `POST /{stage}/rollback`, `POST /{stage}/restore-default`,
  `POST /schedules`, `DELETE /schedules/{id}`, `POST /self-check`, `GET /overview`, `GET /cost-breakdown`,
  `GET|PUT /accounts…`, `POST /accounts/{providerCode}/probe-model`, `GET|POST|DELETE /credit-grants…`.
* Table `AiPipelineScheduledChanges` (migration `20270121090000_AddAiPipelineScheduledChanges`): `Id`, `StageKey`,
  `EffectiveAt`, `ChainJson`, `StageEnabled`, `Status` (`pending|applying|applied|cancelled|failed`), `Title`,
  `Reason`, `Outcome`, `AppliedVersion`, `AppliedAt`, `CreatedBy*`, `CreatedAt`.
* Code: `Services/AiPipeline/AiPipelineStore.cs` (single writer, also applies due schedules),
  `AiPipelineOwnerSchedules.cs` (the two seeded changes), `AiPipelineScheduleWorker.cs`, `AiCreditGuard.cs`,
  `SubscriptionAccountPool.cs`, `ClaudeSidecarModelProbe.cs` (the admin model probe);
  `Services/Writing/WritingGradeChain.cs`, `Services/Speaking/SpeakingGradeChain.cs`;
  `writing-ai-sidecars/claude/server.mjs` (the sidecar: the request's effort, the empty-answer fallback, the model check).
* Related: `docs/ops/ZAI-PROVIDER.md`, `docs/ops/AI-PIPELINE-COST-BREAKDOWN.md`, `docs/ops/WRITING-AI-PROVIDERS.md`.
