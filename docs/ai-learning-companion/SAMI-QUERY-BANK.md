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
       ├─ 1 exact      SamiIntentMatcher (fixed vocabulary)         English / Arabic / Egyptian / mixed
       ├─ 2 cache      remembered wording (SamiResolvedWordings)    no embedding, no model
       ├─ 3 embedding  SamiSemanticIndex (multilingual vectors)     intent chosen by similarity
       ├─ 4 model      SamiIntentClassifier (Sami model, closed list of <= 6 intents, rare)
       │      each stage only picks an INTENT; any stage that cannot decide hands on
       ├─ CompanionDestinationRegistry   resource_id → entitlement gate → verified route   (always)
       ├─ deterministic kinds (nav, account fact, support, boundary, trust)
       │      matched + short + nothing attached  →  final answer, NO answer-model call
       ├─ assisted kinds / low confidence  →  server-verified block appended to the system prompt
       └─ 5 unresolved  →  logged for the admin; the learner is told, in fixed wording, that the exact
                           destination could not be verified (plus the nearest places the registry CAN verify)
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

**Reading / Writing / Speaking Recalls are inside the Tutor Book of Recalls.** The website has no
Recalls page except Listening (owner decision, 13 Oct 2026). `reading.recalls`, `writing.recalls` and
`speaking.recalls` therefore resolve to the Tutor Book reader (`/learner/tutor-book`) for a learner
who owns it, and to the Tutor Book purchase page
(`tutor.book.purchase`, `/subscriptions?package=tutorbook-first-edition-2026`) for one who does not,
with the plain statement that the Recalls for that sub-test are inside the purchasable Tutor Book.
Never an invented page. An admin can still override any route without a deploy.

**Scanned PDFs "cannot be read" — real root cause.** `OcrService` built the operation's
`ResourceId` as `{featureCode}:{sha256-hex}` (80–89 characters) into a `varchar(64)` column. The
insert failed on length, the recorder reported "operation store unavailable", and every OCR call was
refused before a provider was reached; the caller swallowed it into `pdf_no_text`. Fixed
(`OcrService.BuildResourceId`). Also fixed in the same path: the same file uploaded twice was a
"duplicate operation" (now a distinct operation per interactive call), a mixed PDF skipped OCR
entirely once it had 50 characters in total (now judged **per page**), page boundaries and
provenance were discarded (kept), and all failure modes collapsed into one message (typed:
`pdf_ocr_not_configured`, `pdf_ocr_unavailable`, `pdf_unreadable_scan`, `pdf_no_text`).

## 3A. Hybrid matching (owner decision, 13 Oct 2026)

Candidates ask the same question in many forms: English, Arabic, Egyptian, Arabic and English mixed,
informal wording, spelling variants, paraphrases. One matcher cannot be both free and flexible, so the
order is cheapest first and each stage only hands on what it cannot settle:

| Stage | Cost | Decides | Logged `MatchMethod` |
| --- | --- | --- | --- |
| Fixed vocabulary (`SamiIntentMatcher`) | none | wording the registry already knows (200 questions, 7-8 variants each, admin variants, promoted wordings) | `exact` |
| Remembered wording (`SamiWordingCache`) | one indexed read | a wording an earlier learner already resolved | the original method, `MatchCached = true` |
| Embedding (`SamiSemanticIndex`) | one short embedding call | similarity >= 0.72 and a lead of >= 0.06 over any rival that would answer differently | `embedding` |
| Model (`SamiIntentClassifier`) | one small call, max 8 per learner per 10 minutes | only an ambiguous *platform* question: picks one of <= 6 deterministic intents or NONE; confidence >= 0.75 | `model` |
| Unresolved | one registry search | nothing settled a location-shaped question: logged to the Unresolved tab, and the learner is told in fixed wording that the exact destination could not be verified, with the nearest verified places and the support address. No model is involved, so the sentence is guaranteed. (A surface that does not allow actions goes to the model with a do-not-guess note instead.) | `unresolved` |

Guarantees (each is code, not policy):

* **A semantic or model match can never open anything.** It chooses an intent; the resource, the
  entitlement and the route are then resolved by the same registry gate as for an exact match, and
  the route must exist in the deployed web build or the link is withheld.
* **No model call for a clear match.** Exact, remembered and high-confidence embedding matches never
  reach the classifier, and a deterministic answer is built from templates, not generated.
* **Disagreement goes to the model, not to a guess.** If the fixed vocabulary has a moderate,
  different opinion (score >= 0.60) than the embedding, neither wins alone.
* **Visible reading.** An answer that came from embedding or model matching begins with
  "I read your question as: ...", so a wrong reading is obvious and reportable.
* **Cached wordings are fallible, so they are reversible.** A wrong-link report rejects the wording
  that produced it immediately; a wording that keeps resolving (3 turns, similarity or confidence >=
  0.78) with no report against it is promoted to an ordinary registry variant (`auto-promoted` note,
  visible and revocable in Admin > Sami Navigation > Matching).
* **Never hash vectors.** `IEmbeddingService.TryEmbedSemanticBatchAsync` returns null when only
  deterministic hash vectors are configured and throws on a provider failure, so non-semantic vectors
  are never stored or compared. With no semantic provider the stage reports itself inactive and the
  pipeline continues to the model stage.
* **Cost.** The first index build embeds about two thousand short wordings once; afterwards only
  newly added wordings. A turn costs one embedding call (a fraction of a cent) when stages 1-2 do
  not settle it and the message is short (18 words or fewer, no attachment).

**Embedding path repair (owner decision, 14 Oct 2026).** The platform's own embedding call opened its
operation with `ResourceId = "{model}:{sha256}"`, about 87 characters, into the
`AiOperations.ResourceId` `varchar(64)` column. The operation store refused the call before the provider
was reached and `EmbedBatchAsync` silently substituted deterministic hash vectors, so the companion
knowledge index probably held vectors with no meaning and the vector half of retrieval (70% of the
ranking) ranked on noise. Repaired:

* the companion index, its repair pass, the Sami matcher and the Matching probe give every embedding call its own short operation id, and so do the other stores below, which now use the same semantic-only methods;
* a chunk's `EmbeddingModelId` is `sem:{model}` only when its vector came from the semantic provider,
  and **vector search is restricted to such chunks**; everything else is found by keyword;
* the indexer and the query side never store or compare hash vectors (no semantic provider means
  keyword retrieval, honestly);
* a background pass (every 10 minutes, 30 batches of 100 per cycle) re-embeds every chunk that is not
  labelled for the current model, then stops. Admin > Sami Navigation > Matching shows
  "Knowledge index vectors" (verified / awaiting) and "Embedding calls, 30 days" (success / failed) so
  the repair can be watched. Reversible by reverting the commit: nothing is deleted.

**Other embedding stores (owner instruction, 14 Oct 2026).** The admin assistant's codebase index,
the Writing scenario exemplar embeddings and the live-class recording chunks had the same defect
(hash vectors; the recording pipeline's second fallback even asked a text model to write out a
"1536-number vector"). They now use the semantic-only methods too:

* each store records which model produced a vector: `AiCodebaseChunks.EmbeddingModelId` (new column),
  `WritingScenarioEmbeddings.ModelId`, `ClassRecordingEmbeddings.EmbeddingModel`, all `sem:{model}`;
* new vectors are stored only when a semantic provider answers; otherwise the row is stored without a
  vector (keyword retrieval) and filled in later; no hash vector and no model-written vector is stored;
* the codebase retriever compares only vectors labelled with the current model;
* a bounded background pass (every 10 minutes, 20 batches per store per cycle) re-embeds every row not
  labelled for the current model, so a switch of provider or model re-embeds again; **Re-embed now** on the
  Matching tab runs the same pass on a click, and the tab shows verified / awaiting counts per store;
* only the codebase index is read today (admin assistant code search); the Writing scenario and recording
  vectors have no reader yet, so re-embedding them is preparation, not a visible change.

## 4. Matching and answering rules

* Tiers (fixed vocabulary): **Confident** (score ≥ 0.78, margin ≥ 0.08 over a rival that would
  answer differently) → deterministic kinds are answered without the model; **Hint** (≥ 0.50) → the
  model gets the candidates and their verified lookups; below that the embedding and model stages
  (section 3A) get their turn before anything is left unresolved.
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

## 4A. Answer language and style (owner decision, 13 Oct 2026)

Fixed answers follow how the learner writes, in all three ways the owner asked for:

* **Modern Standard Arabic** for Arabic script with no colloquial markers (also the fallback for
  any string without a colloquial variant).
* **Egyptian dialect** when the Arabic message carries Egyptian markers.
* **Mirror the learner**: Arabic written in Latin letters and chat digits is answered in kind for
  the short answers; the long step lists (OTP, sign-out, password reset, boundary explanations)
  fall back to English, which a Latin-script writer reads.

Detection is conservative (`SamiArabicStyleDetector`): ordinary English is never read as Franco, and
a wrong guess changes only how a sentence reads, never a fact, a link or an entitlement. A saved
language preference (or a thread override) still applies when the message itself carries no signal.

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
| Matching | **Try a question** (any wording in, the spec's response object out: `intent_id`, `resource_id`, `route`, `action`, `answer_key`, `verified_at`, plus method, score and the candidates; no learner account needed, `entitled` is resolved per learner at answer time), semantic provider and index status, knowledge-vector repair status, build / rebuild, threshold calibration, learned wordings (promote / reject) |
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

## 7A. Addendum intents 201-206 (owner order D-016, 19 Oct 2026)

The bank is now 206 intents. 201 `PRD_TUTOR_BOOK_RECALLS` is the Tutor Book / latest recalls PRODUCT (never a missing page,
never the Listening Recalls page); 202-206 `BRD_*` are the brand and package-advisor questions answered by the model from
`companion_brand_profile` and `companion_catalog`. See `FREE-TRIAL.md`. Rows live in `SamiIntentCatalog.GroupsAddendum.cs`.

## 8. Honest limits

* Not compiled or executed by the author: the build and the self-check are the evidence.
* The embedding stage needs a real multilingual embedding provider. With only hash vectors (or none)
  it is inactive, and the Matching tab and the self-check say so; the fixed vocabulary and the model
  stage still run. The thresholds (0.72 / 0.06 / 0.50 / 0.75) are starting values: run Calibrate on
  the Matching tab and change the constants in `SamiSemanticThresholds` from its precision table.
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
