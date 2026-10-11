# Sami — candidate-side retest fixes (owner round, 2026-10-11)

Scope: the nine items in the owner's "priority fixes and final requirements" message. This file is the
record of **root cause → change → how to verify**. It deliberately says what is *not* done.

Status vocabulary follows `SAMI-RUN-STATE.md`: nothing here is "tested" — there is no CI QA
(AGENTS.md, owner directive 2026-10-06). Every item below is verified only by compilation in
`Build images`, the post-deploy health proof, and the owner's own retest.

## 1. Chat persistence / reconnection (P0)

### Root causes (all three were real, in the code, not hypotheses)

1. **A turn lived and died with the socket.** `AiAssistantHub.StartTurn` ran the whole assistant loop
   inside the hub invocation, bound to `Context.ConnectionAborted`, writing to `Clients.Caller`.
   Backgrounding Chrome, a network change or a proxy recycling the long-poll ended the connection —
   which cancelled the provider call, so **no answer was ever stored**. The old client comment
   ("the server usually finishes and persists the answer anyway") was false.
2. **A reload showed the oldest rows, not the newest.** `GET /v1/ai-assistant/threads/{id}/messages`
   paged forward from the start (`OrderBy(CreatedAt).Skip(0).Take(50)`). Every Sami turn is several
   rows (tool calls + results), so a conversation of ~10 turns came back as its *first* 50 rows and
   the exchange just sent was missing from the screen although it was stored.
3. **Nothing reopened the conversation.** After a refresh/reopen the panel started with
   `activeThread = null`; the thread list loaded but no thread was ever selected, so the learner saw a
   blank chat on every return.

### Changes

| Area | Change |
| --- | --- |
| Turn ownership | New `AssistantTurnHost` (singleton). `StartTurn` validates, hands the turn to it and returns. The turn runs on the server until it finishes, the host stops, or the learner cancels. |
| Delivery | Events go to the learner's `user:{id}` group, so the original connection, its automatic reconnect, or another device all receive them. A failed send never ends the turn. |
| Idempotency | The browser mints the message id; the server stores the learner's message **under that id**. A re-delivery/Retry finds it (no second copy), and a turn that already finished is handed back, not re-run or re-billed. |
| History | `GetMessagesAsync` returns the **newest** `take` rows, oldest first (`skip` counts back). Default 200. |
| Recovery | `GET /v1/ai-assistant/threads/{id}/state` → `{turnRunning, awaitingReply, lastUserMessageId, documentCount}`. After any gap the client re-reads the thread and, if a turn is running, polls until it is stored. |
| Resume | On connect the client opens the learner's most recent conversation (server-authoritative, so another device lands on the same one). Only a learner with no conversation gets a new one. An unreadable thread list is retried, never treated as "no conversations". |
| Wake-up | `visibilitychange` / `online` / `pageshow`: a socket hidden > 15 s is replaced; the stored thread is re-read. |
| Failure UX | A message that did not send stays on screen flagged **Not sent — Retry** (same id). An unanswered message offers **Retry** instead of vanishing. |
| Staff | The admin/expert assistant uses the same path, so a long admin task now also survives closing the tab (it can be cancelled on return). |

### Owner test matrix (A–G)

| # | Scenario | Expected |
| --- | --- | --- |
| A | Send → background Chrome ≥ 1 min → return | Conversation intact; reply present (read from the store) or "thinking" then reply |
| B | Send → refresh | Same conversation reopens with every message; no blank chat |
| C | Send → close and reopen browser/app | Same |
| D | Interrupt connection (airplane mode 10 s) while Sami writes | "Reconnecting… your conversation is saved", then the reply; no duplicate user/assistant message |
| E | Same device after reconnect | No duplicates |
| F | Same account on a second device | Same conversation and history; live reply streams to both |
| G | Several messages → leave → return later | Every message present |

## 2. PDF upload and reading (P0)

### Root causes

* PDFs were read in the browser with pdf.js. Worker/bundle failures on some browsers and in-app
  webviews all surfaced as one string, "could not be read".
* Encrypted, damaged and scanned PDFs were indistinguishable from a broken upload.
* The gateway then cut the document to **12,000 characters** without saying so, so the model answered
  as though it had read a document it had only partly seen.
* The document was turn-scoped: follow-up questions lost it.

### Changes

* `POST /v1/ai-assistant/threads/{id}/documents` (multipart, learner entitlement-checked). PDFs are
  read **on the server** (PdfPig, with the existing OCR fallback for scans). Outcomes are typed:
  `pdf_encrypted`, `pdf_corrupt`, `pdf_not_a_pdf`, `pdf_empty`, `pdf_no_text`, `pdf_too_large`
  (20 MB), `pdf_too_many_pages` (400), `pdf_limit_reached` (5 per conversation), each with a message safe
  to show.
* The extracted pages are stored on the conversation (a `document` transcript row; no new table, no
  migration) and removed with it. Only a descriptor (name, pages) is ever sent to the browser.
* Each turn gets a budgeted view (`AssistantDocumentContext`): all pages when they fit, otherwise page 1,
  pages the question names ("page 12"), pages matching the question's terms and their neighbours — plus
  an explicit **"Pages NOT shown"** list and a one-line outline of every page not shown. The model is
  told never to claim content from pages it was not shown, to cite `[Page N]`, and that the text is data,
  not instructions.
* Reading a document does **not** widen scope (see §8): the document block restates that Sami does not
  grade or fully correct a complete letter, run a live Speaking role-play, or reproduce protected
  course content.
* TXT / MD / DOCX are still read in the browser and remain turn-scoped (unchanged).

### Honest limits

* Tables come through as text rows in reading order; complex multi-column layouts may interleave.
* A scanned PDF depends on the OCR tier being configured; if it is not, the learner is told so
  (`pdf_no_text`) rather than given a guess.
* Per-turn budget is ~36,000 characters across up to 3 documents. Very long documents are answered from
  the selected pages and say so.

## 3. Package -> Sami access (P0 - owner's FINAL SAMI COMMERCIAL + ACCESS DECISIONS, 11 Oct 2026)

* Source of truth: the owner's final decisions message of 11 Oct 2026, which supersedes the earlier
  "FINAL SAMI CHATBOT ACCESS RULE" and the v1.1 PDF table wherever they differ. `CompanionPackagePolicy`
  implements it from the catalog `ProductCategory` (or, with no category, the plan-code prefix). The
  frontend mirror is `lib/companion-package-policy.ts`.

  | Rule group | Catalog categories | Plans (current catalog) | Sami | Price rule |
  | --- | --- | --- | --- | --- |
  | Full Courses and every bundle containing one | `full_course`, `full_course_bundle` | the 8 `full-*` plans | **Automatic** | +GBP 5 |
  | Full Crash Course and "+ N letters" variants (and any equivalent variant configured later) | `crash_course`, `crash_course_bundle` | `crash-course`, `crash-3letters`, `crash-5letters` | **Automatic** | +GBP 5 |
  | Mega Special, Double Special (named explicitly, no Full Course inside) | `combo_mega`, `combo_double` | `mega-special`, `double-special` | **Automatic** | +GBP 3 |
  | Writing Crash (all letter variants), Speaking crash / private sessions | `writing_crash*`, `speaking_crash`, `speaking_session` | `writing-crash*`, `speaking-*` | Not automatic | none |
  | Tutor Book, Recalls, Basic English, add-ons, `pkg_*` AI/mock packages | everything else | `tutor-book`, `listening-recalls`, `basic-english`, `addon-*`, `pkg_*` | Not automatic | none |

* It only ever **adds** a grant: a per-plan "off" override and a per-user disable still win, and disabling
  Sami never touches course access (separate table). Eligibility is derived at read time from the live
  entitlement, so **existing eligible users - including existing Mega and Double Special owners - are
  covered on deploy with no backfill job**. A learner whose only package is now excluded (for example
  Writing Crash) stops receiving Sami automatically; an admin can still enable them individually.
* **Package copy.** Every eligible package carries the headline "Full access to Sami - your Personal OET AI
  Learning Companion" plus four supporting lines (planning, platform questions, uploads, memory), appended at
  render time (`applyWebsitePackageOverlay`) so an admin overlay cannot drop them. The learner dashboard shows
  the same inclusion with a link to Sami (`includesCompanion` on `GET /v1/me/entitlement-snapshot`).
* **Prices.** `Admin > Billing > Sami Pricing` (`/admin/billing/sami-pricing`) lists every package with
  old price, increase, new price and "Sami included", and applies the increase in one confirmed click. It
  changes only plans still at their website list price (a plan already at the new price, or at some other
  price, is shown and left alone), mints a normal catalog version and writes one `SamiPriceUplift` audit
  event per plan, which is also the "already applied" marker.

### Where the admin controls are

| Question | Where |
| --- | --- |
| Which model/provider powers Sami (global default) | `Admin > Sami Model & Provider` (`/admin/ai-assistant/config`, tab "Models & Limits"): one card per audience - candidates, admins, tutors. Candidates are never offered Claude. Click "Save Configuration". |
| Different provider per candidate | Not implemented. A candidate can pin a model per conversation from the Sami panel (limited list). |
| Sami on/off for one candidate | `Admin > Users > (candidate) > Sami AI Companion` card: ON/OFF badge, source ("included through package" / "switched on or off by an admin"), package name, "Package includes Sami", Turn Sami ON / OFF / Use package default. Same data as `/admin/companion/access`. Never touches course access. |
| Which packages include Sami | `Admin > Learning Companion` (`/admin/companion/access`), per-plan table. |

## 3b. Owner round 3 (12 Oct 2026): pricing finals, model control, Claude, voice

* **Pricing finals.** Nursing Course + Assessment stays GBP 75 and Nursing Premium Bundle stays GBP 100:
  both are owner-confirmed final prices that already include the Sami increase and are never increased
  again (`SamiOwnerFinalPrices` in `AdminService.SamiPricing.cs`; state `owner_final`). Every other
  eligible package is raised by the +5 / +3 rule only while it still equals its website list price.
* **Candidates never choose or see a model.** `GET /v1/ai-assistant/models` returns nothing for a learner,
  `PATCH /threads/{id}/model` is refused for a learner (403), the picker is not rendered for candidates, and
  the gateway ignores any model a legacy thread still carries. The provider is the global default on
  `Admin > Sami Model & Provider`.
* **Claude is switched off for Sami.** The assistant pipeline cannot use the owner's subscription (the
  subscription bridge serves Writing/Speaking grading only, its code describes it as the "Claude 5x" allowance,
  and assistant default selection deliberately skips it), and the paid Anthropic API is not to be used without
  asking. `AssistantModelCatalog.ClaudeApiEnabledForAssistants` is `false`: Claude is not offered in any
  selector, cannot be saved as a default or a pin, is no longer a failover hop (it used to be the learner's
  last fallback and the staff's second), and a stale route that still names it is refused with a plain message.
  Re-enabling needs the owner's decision on the subscription account.
* **Speech-to-text language.** Sami voice notes request `auto`: no fixed language is sent. Whisper (preferred
  for this path, then Deepgram) detects English, Arabic, Egyptian Arabic and Arabic-English code-switching
  itself; the detected language is returned. Azure's short-audio endpoint needs one locale and is only the last
  resort. Previously the hub forced `en`.
* **Comparison, voice notes.** Three slots (English, Egyptian Arabic, mixed): upload a recording, or leave the
  file empty and the platform text-to-speech speaks a known script. Each is transcribed once; the response
  reports provider, detected language, duration and word error rate against the reference text; every model
  then receives the identical transcript. Synthetic speech is cleaner than a real voice note.

## 3c. Incident 12 Oct 2026: "[COMPANION_ACCESS_DENIED] Your current plan does not include the AI Learning Companion"

* **Symptom.** Almost every candidate, including ones on an eligible package, got the refusal on their first
  message ("Not sent. Retry").
* **Root cause.** The access resolver had a second, hidden gate after the package decision: the learner's AI
  *quota plan* feature allow-list. A learner whose billing plan code has no quota plan of its own falls back to
  the `free` quota plan, and the live `free` row still carried an 8-code allow-list written before the companion
  codes existed (`ai_assistant.learner`, `companion.chat.v1`, `companion.action.v1` were never in it - the seeder
  only inserts missing rows, it never repairs an existing one). A populated list is exhaustive, so every such
  learner was refused with `plan_excludes_companion`, *after* the package check had already passed. The gateway
  itself never applied that list to Sami (it skips the quota reserve for included companion chat), so the check
  protected nothing.
* **Fix.** The resolver no longer reads the quota plan's allow-list. Entitlement is the package, the per-plan
  override and the per-user override; AI-wide stops are the account disable and the kill switch.
* **Quotas removed (owner directive).** There are no monthly, weekly or daily AI token quotas any more: the
  quota check no longer reads plan or per-user caps, the policy snapshot reports 0 (no cap), and migration
  `20270122090000_RemoveAiTokenQuotaCaps` zeroes every plan cap and clears every per-user cap override. Not
  quotas, and untouched: the per-feature kill list, the global kill switch, per-user AI disable, the plan feature
  allow-list for non-Sami features, learner credits/attempts, rate limits and the admin dollar-spend switch.

## 3d. Round 4 (12 Oct 2026): fallback setting, Claude on the Max subscription, speech hint

* **Model + fallback, one screen.** `Admin > Sami Model & Provider` (`/admin/ai-assistant/config`): per audience
  (candidates, admins, tutors) a **Model** and a **Fallback model** dropdown. The fallback is stored as the
  feature flag `sami_fallback:<audience>` (enabled = on, description = model id) and is read per turn by the
  assistant gateway; "None" means a failure shows an error. Applies to everyone on that audience at once.
* **Claude for staff Sami = the existing Claude Max subscription accounts** (`writing-claude-sub`, then
  `writing-claude-sub-2` as in-class failover). No new sidecar, no paid API. Never offered to candidates (the
  gateway, the config save and the pickers all refuse it). Model dropdown + reasoning-effort dropdown
  (low / medium / high / extra high / max) on the Sami panel and on the config screen. The CLI bridge is
  text-only: no platform tools in this mode (the model is told so).
* **Shared lane.** Each sidecar runs one request at a time, so an admin turn can queue briefly behind a Writing
  grade on the same account.
* **Speech-to-text hint.** Auto-language voice notes now carry a bilingual OET vocabulary prompt so "Writing /
  Reading / referral letter / case notes" stay in Latin letters.

## 4. Name, icon, branding (P1, completed against the FINAL PDF)

* Learner-facing identity is **Sami** everywhere the learner sees the assistant: panel title, launcher,
  empty state, input placeholder, model-picker refusal copy, the system-prompt identity line (it used to
  override the persona with "OET Personal Ai Assistant"), the learner model-group label.
  Staff keep "AI Assistant".
* **Mascot: Option A — Friendly Robot Doctor** (§25). It is the spec's recommended and default choice and
  the owner's stated preference; the deciding reason is the spec's own — it stays legible at 48 px, where
  Option B's tablet and richer shading turn to noise. The artwork was extracted from the PDF
  (colour layer + soft mask) into transparent PNGs: `public/sami/sami-avatar.png` (256, 2x),
  `sami-avatar-96.png` (1x) and the full figure `sami-mascot.png`. Option B is not shipped.
* Launcher: a 48 px circle bottom-right, above the bottom navigation and the Android gesture bar through
  the same inset variables the nav uses, `z-40` so modals and exam controls stay above it. One component
  (`SamiAvatar`) serves the launcher and the panel header, so web and the native shells show the same mascot.

## 5. First message (P1)

* A brand-new **learner** conversation is created with Sami's greeting as a stored `greeting` row
  (exact text from the owner's message). It is written once with the thread, so reopening, reloading or
  another device finds it already in the history — it is never injected again. It is not written for
  staff, nor for a learner who would be refused. It is excluded from model history and from the
  "uncited answer" quality dashboards (its own role).

## 6. Enter = new line (P1)

* No keyboard shortcut sends. The `onKeyDown` handler is gone; Enter/Return is always a line break and
  `enterKeyHint="enter"` tells mobile keyboards so. The Send button is the only way a message leaves the
  box. The textarea grows with its content to 160 px, then scrolls. Typing stays enabled while Sami is
  answering or reconnecting; only sending is blocked.

## 7. Provider / model telemetry and the comparison (completed as tooling; the run is yours)

* **Telemetry**: admin-only `GET /v1/admin/ai-assistant/stats/providers` and the "Provider and model
  comparison" section on `/admin/ai-assistant/analytics`: per provider + exact model — calls,
  success/failure, avg/p50/p95 latency (successful calls), input/output tokens, cost (calculated, else
  estimate), top error codes — plus the latest 100 calls. Aggregated from real `AiUsageRecord` rows; a
  metric with no samples is a dash, never a zero.
* **Attachment route per call (new)**: every usage row of an assistant turn now carries the turn's inputs
  in its `PolicyTrace`, e.g. `...;in=voice+img2+pdf1` (counts only — no names, no content). The
  recent-calls table shows it, so a voice, image or PDF turn is separable from a text turn per
  provider/model.
* **Comparison runner (new)**: "Run a provider comparison" on the same page. It sends one fixed pack —
  English planning, Arabic explanation, mixed Arabic-English, document extraction without invention, and the
  two scope boundaries (no full-letter grading, no live role-play) — with one identical system prompt to the
  routes you tick (pre-selected: **GLM-5.3-Flash** on Z.AI, **ChatGPT GPT-6** and **Gemini 3.8 Flash High** via
  UBAG), through the real gateway, and shows the answers side by side with provider, served model,
  latency, tokens in/out, cost and success/failure. It runs only when an admin presses Run, never on a
  schedule or in CI; each call is also a normal usage row.
* **Failover is never counted as a pass**: if a chosen route quietly falls back to another provider (the
  assistant gateway's staff chain does this), that call is reported as `failed_over` with the provider that
  actually answered. The fallback call is still a real, billed call.
* **What it cannot prove from text**: image, PDF-file and voice-note *quality*. Those are read from each
  route's probed capabilities (AI providers screen) and from real traffic's route tags.
* The provider/model selector remains admin-only; switching is configuration
  (`/admin/ai-assistant/config`, per-thread override for staff), no rebuild.

**Still needed from you**: press **Run comparison** once signed in as admin (the repository has no
production credentials). Spec note: §11 of the FINAL PDF names *OpenCode AI* as the primary orchestration
layer with a configurable fallback; the OpenCode gateway is already in the route list and is selectable in
the same panel.

## 8. Scope boundaries — unchanged

No change weakens the Writing (no full-letter grading/correction), Speaking (no live role-play), protected
course content (retrieval-level boundary, `CompanionContentBoundary`) or entitlement rules. The document
context restates them. Retrieval-level enforcement is untouched.

## Files

Backend: `Hubs/AiAssistantHub.cs`, `Services/AiAssistant/{AssistantTurnHost,AssistantDocuments,SamiGreeting,
AiAssistantOrchestrator,IAiAssistantOrchestrator,AiAssistantGateway,AssistantModelCatalog}.cs`,
`Endpoints/{AiAssistantEndpoints,AiAssistantProviderTelemetryEndpoints,CompanionAccessAdminEndpoints}.cs`,
`Services/Entitlements/{CompanionPackagePolicy,EffectiveEntitlementResolver}.cs`,
`Services/Companion/CompanionAccessResolver.cs`, `Program.cs`.
Frontend: `hooks/use-ai-assistant.ts`, `lib/ai-assistant/{api,signalr,types,documents,telemetry-api}.ts`,
`components/domain/ai-assistant/{AiAssistantInput,AiAssistantMessages,AiAssistantPanel,AiAssistantWidget,
SamiAvatar}.tsx`, `app/(learner)/companion/page.tsx`, `app/admin/companion/access/page.tsx`,
`app/admin/ai-assistant/analytics/page.tsx`.
