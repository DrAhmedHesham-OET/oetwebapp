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

## 3. Package → Sami access (P0, completed against the FINAL PDF)

* Source of truth: **SAMI Final Production Handover & Acceptance Specification v1.1 FINAL, §10.1**
  ("Final pricing decision"). `CompanionPackagePolicy` now implements that table exactly, from the
  catalog `ProductCategory` (or, with no category, the plan-code prefix):

  | Spec group | Spec examples | Catalog categories | Plans (current catalog) |
  | --- | --- | --- | --- |
  | Full / core courses | Full Medicine, Pharmacy, Physiotherapy, Allied Health, Nursing; Nursing Premium Bundle; Full Nursing + Assessment; Full Crash Course variants | `full_course`, `full_course_bundle`, `crash_course`, `crash_course_bundle` | the 8 `full-*` plans, `crash-course`, `crash-3letters`, `crash-5letters` |
  | Specialised / lighter | Writing Crash Course variants (3/5/7/10 letters); any Speaking Course; Mega Special Packages | `writing_crash`, `writing_crash_bundle`, `speaking_crash`, `combo_mega` | `writing-crash`, `writing-crash-2/3/5/7/10`, `speaking-crash`, `mega-special` |
  | Excluded unless separately approved | Recalls-only and other non-mentioned mini products | everything else | `basic-english`, `tutor-book`, `listening-recalls`, `speaking-1session`, `speaking-2sessions`, `double-special`, add-ons, `pkg_*` |

* It only ever **adds** a grant: a per-plan "off" override and a per-user disable still win, and
  disabling Sami never touches course access (separate table). Eligibility is derived at read time, so
  **existing eligible users are covered immediately** on deploy — no backfill. It clears on course expiry.
* Admin: the per-plan screen shows `Full Course` as the source for category-eligible plans; per-plan
  grant/revoke/reset write `AuditEvent` rows; per-user enable/disable were already audited.

Interpretation calls to confirm (each is one click in `/admin/companion/access` to change):

* `writing-crash` (no letters) and `writing-crash-2` are **included** — the spec says "Writing Crash Course
  variants" and lists 3/5/7/10 as examples.
* `double-special` (Writing + Speaking) is **excluded** — not named in §10.1 (only "Mega Special Packages").
* `speaking-1session` / `speaking-2sessions` (private assessment sessions) are **excluded** — the spec says
  "any Speaking *Course*", and these are session products.

Not applied (needs your decision, not a code change): §10.1's **+£5 / +£3 price uplift** and §10.2's mandatory
"Full access to Sami AI Chatbot" bullet in package descriptions and the learner dashboard. Prices and public
package copy are commercial content owned by the admin overlay (`docs/BILLING.md` §11); they were not
changed here.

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
