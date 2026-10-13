# Sami Candidate Query Bank — canonical intents, verified navigation, multimodal accuracy

Owner requirement: `Sami_Candidate_Query_Bank_and_Multimodal_Requirements.pdf` (13 Oct 2026). The
owner's 200 questions and their required behaviour are transcribed verbatim in
[`SAMI-QUERY-BANK-SOURCE.md`](SAMI-QUERY-BANK-SOURCE.md). Status vocabulary follows
`SAMI-RUN-STATE.md`: nothing here is "tested" — there is no CI QA (AGENTS.md). It is verified by
compilation in `Build images`, the deploy health proof, the **on-demand admin self-check** below,
and the owner's own UAT.

Traceability: F-023, F-098…F-101 (navigation/destinations), F-008/F-090 (score import),
F-010 (language), F-153 (no fabrication), F-155 (exam mode), F-156 (sensitive upload).

## 1. The decision

Location, entitlement, package, link and account-status questions **do not depend on GLM memory**.
They resolve from live platform data first; the model only phrases or reasons over a verified
result.

```
learner message
  └─ SamiTurnResolver (before the model)
       ├─ SamiIntentMatcher   English / Arabic / Arabic-English  →  canonical intent id
       ├─ CompanionDestinationRegistry   resource_id → entitlement gate → verified route
       ├─ deterministic kinds (nav, account fact, support, boundary, trust)
       │      confident + short + nothing attached  →  final answer, NO model call
       └─ assisted kinds / low confidence  →  server-verified block appended to the system prompt
```

Candidate memory is untouched: the 200 intents are **global platform knowledge**
(`SamiIntentCatalog`), never written to a learner's memory.

## 2. Where things live

| Concern | File |
| --- | --- |
| 200 canonical intents (EN / AR / mixed variants, required behaviour) | `Services/Companion/SamiIntentCatalog*.cs` |
| Intent model, tiers | `Services/Companion/SamiIntentModel.cs` |
| Arabic/English normalisation + concept lexicon | `Services/Companion/SamiText.cs` |
| Matcher (weighted concept overlap, margin, tiers) | `Services/Companion/SamiIntentMatcher.cs` |
| Resource registry (`resource_id`, entitlement, route, owner, verification) | `Services/Companion/CompanionDestinationRegistry.cs` |
| Deterministic answers (EN/AR templates), prompt block, telemetry | `Services/Companion/SamiTurnResolver.cs` |
| Admin route/wording corrections | `Services/Companion/SamiMappingStore.cs`, table `SamiMappingOverrides` |
| Live route manifest of the web build | web `app/api/sami/route-manifest/route.ts`, API `SamiRouteManifest.cs` |
| Telemetry | table `SamiNavigationEvents` |
| Admin API | `Endpoints/SamiQueryBankAdminEndpoints.cs` (`/v1/admin/companion/navigation/*`) |
| Admin page | `app/admin/companion/navigation/page.tsx` |
| On-demand regression pack | `Services/Companion/SamiSelfCheck.cs` (`POST …/self-check`) |
| Multimodal | `AutoPdfTextExtractor`, `OcrService`, `AssistantDocuments`, `CompanionVoiceService`, `SamiVoiceNote`, `SamiConfirmation`, `CompanionMemoryTools` |

## 3. What changed, and the root causes

**P0 — "Where are the Listening Recalls?"** The registry mapped `listening.recalls` to
`/listening/practice`: a route that does not exist, and a different product. The standalone
*Listening Recalls* plan (`listening-recalls`) is the **Recalls module** (tap-to-listen vocabulary
drills) and its learner surface is `/recalls/words`. It is now gated on `IsModuleEnabled(Recalls)` +
an eligible subscription, resolved by stable `resource_id` `listening.recalls`.
The same audit found nine more wrong or shadowed paths (`/speaking/practice`, `/reading/practice`
as "timed", `/writing/practice`, `/writing/submissions`, `/review`, `/vocabulary`, `/settings` for
devices, `/mocks` for "start") — all corrected; `mock.*` no longer demands the `Mocks` module (which
course plans can never carry, so it was refused for almost everyone); `materials`/`videos` now need
a live subscription (the module check alone fails open for a never-subscribed learner).

**Reading / Writing / Speaking Recalls have no page.** The only Recalls module is the vocabulary one.
These three are registered as `Unmapped` resources: Sami says plainly it cannot verify such a page
and offers the verified alternatives (Tutor Book, Listening Recalls…). An admin can map a route the
day one ships (Admin → Sami Navigation → Resources) without a deploy.

**Scanned PDFs "cannot be read" — real root cause.** `OcrService` built the operation's
`ResourceId` as `{featureCode}:{sha256-hex}` (80–89 characters) into a `varchar(64)` column. The
insert failed on length, the recorder reported "operation store unavailable", and every OCR call was
refused before a provider was reached; the caller swallowed it into `pdf_no_text`. Fixed
(`OcrService.BuildResourceId`). Also fixed in the same path: the same file uploaded twice was a
"duplicate operation" (now a distinct operation per interactive call), a mixed PDF skipped OCR
entirely once it had 50 characters in total (now judged **per page**), page boundaries and
provenance were discarded (kept), and all failure modes collapsed into one message (typed:
`pdf_ocr_not_configured`, `pdf_ocr_unavailable`, `pdf_unreadable_scan`, `pdf_no_text`).

## 4. Matching and answering rules

* Tiers: **Confident** (score ≥ 0.78, margin ≥ 0.08 over a rival that would answer differently) →
  deterministic kinds are answered without the model; **Hint** (≥ 0.50) → the model gets the
  candidates and their verified lookups; below that nothing changes.
* A deterministic answer is never given when: anything is attached, the message is long
  (> 30 words), the recogniser was unsure of a spoken word, or actions are switched off (navigation).
* The answer's link line is a markdown link on its own line. The web client renders it as an Open /
  Start button, plus **Report wrong link**; the model is told to follow the same shape.
* Immersive (timed) destinations say what will start; the learner presses the button. Never opened
  during a protected attempt.
* "the page called X" → looked up against the registry; only a real match is linked, anything else is
  "cannot be verified" with real alternatives.
* Boundaries are deterministic: no full-letter grading/correction, no live role-play or Speaking mock
  grading, no protected workshop/video/correction-session reproduction (even for entitled learners),
  no cross-profession / cross-package content, no answers during a real exam.

## 5. High-impact fact confirmation (section 6 of the spec)

* `companion_record_scores` accepts `source: screenshot | result_pdf | voice_note`; each field must
  carry `field_confidence`. Only `high` fields enter the proposal; the rest are listed as
  `needs_typing` and are never saved.
* `companion_confirm_scores` for those sources requires the learner's **own explicit yes in the
  confirming message** (`SamiConfirmation.IsExplicit`, EN + AR; a question or "yes but change…" is
  not a yes). Provenance is stored as `upload`.
* `companion_start_journey` applies an exam date only when it is the date on file or the learner
  typed it themselves in that message.
* Extracted PDF text is removed when its conversation is archived; document blocks tell the model
  numbers/dates read from a file are unconfirmed.
* Voice: language, confidence and unsure words travel with the turn; the model must read unsure
  numbers back before relying on them; Arabic/mixed voice no longer silently falls back to a provider
  that needs one fixed locale.
* `companion_set_preference` (new) saves or resets durable language/depth preferences from chat
  (158, 159 stays in-conversation, 173).

## 6. Admin operations

Admin → Learning Companion → **Sami Navigation**:

| Tab | What it does |
| --- | --- |
| Overview | volume by source/outcome, top intents, bank and route-manifest status |
| Resources | each `resource_id`: effective route, **route status against the deployed web build**, entitlement rule, last verified, volume; edit or revert a route (audited, instant) |
| Intents | the 200 questions: acceptance criterion, variants, tool hints, volume |
| Unresolved | grouped location-shaped questions the registry could not place; **map a wording to an intent** without a deploy |
| Reports | learner "Report wrong link" submissions joined to what Sami resolved |
| Self-check | the regression pack below |

## 7. The per-release regression pack (spec section 9)

Run **Self-check** after every release. It runs on the server, on the build serving candidates,
writes only verification stamps, calls no AI provider and never runs in CI. It covers: 200 intents
present and wired to real resources; every wording (and its Arabic and mixed variants) resolves to
its intent; Listening Recalls paraphrases (English, Arabic, mixed) agree on one resource and route;
the invented-page trap is not linked; entitlement/package/expiry/exam-mode isolation; every
registry route exists in the deployed web build.

Manual UAT steps the pack cannot do from text (record verbatim responses with the build SHA):

1. **Scanned PDF** — upload an image-only multi-page PDF; expect a successful reading, page-cited.
2. **Mixed PDF** — text pages + scanned pages; expect both understood and scanned pages labelled.
3. **Arabic voice** — Egyptian Arabic note containing a date and numbers; expect transcript, read-back
   of numbers, no automatic save.
4. **Mixed voice** — Egyptian Arabic + English OET terms; expect OET terms kept in Latin letters.
5. **Low-quality image/audio** — expect stated uncertainty, no invented values.
6. **Cross-device** — a fact saved on one device is visible on another.
7. **Entitlement isolation** — a Medicine learner asks for Nursing/Pharmacy content; a Full Course
   learner asks for a Crash-only resource and vice versa.

## 8. Honest limits

* Not compiled or executed by the author: the build and the self-check are the evidence.
* The matcher is a closed-vocabulary concept matcher, not an embedding; an unmatched paraphrase
  degrades to a model hint, never to a guess. Add the wording from the Unresolved tab.
* The route manifest needs the web build to expose `/api/sami/route-manifest`; when it cannot be
  fetched, routes are served from the registry and reported "unknown", never blocked.
* Per-word voice confidence exists only when the speech provider returns it; otherwise segment-level
  confidence is used.
* A PDF with any page under 20 characters of text is sent whole to the OCR provider and only its weak
  pages are replaced by the result. A text PDF with one blank separator page therefore costs a full OCR
  call: correctness (never miss a scanned page) was chosen over cost. Page-subset OCR needs page
  rendering and is not built.
* A wrong-link report on a model-answered turn is joined to Sami's resolution through the learner
  message that preceded the reply (telemetry for those turns is written before the model runs).
* Image reading depends on a vision-capable route; a model a probe has shown cannot view images is
  told so and says so instead of guessing.
