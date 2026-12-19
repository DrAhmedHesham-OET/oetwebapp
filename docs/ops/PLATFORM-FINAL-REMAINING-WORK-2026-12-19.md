# Platform final remaining work — 19 December 2026

Response to `OET_Platform_Final_Remaining_Work_19_Dec_2026.pdf`.
No completed work was reopened, no human review was claimed, no learner record, payment, subscription, top-up,
auto-reload, paid QA or live credential was touched by this pass.

## Code changes in this pass

| Area | Change | Commit | Status |
| --- | --- | --- | --- |
| GP discharge | Removed the false existing-GP `discharge_plan_present` warning that demanded unchanged medicines/doses (WR-0130-B / WR-0020-B shapes). The candidate pipeline now supplies the reader profile; known GP omission is left to the semantic grader and WR-GP-01 / R4 guard. New and unconfirmed GPs still get the deterministic warning. Added self-check rows W01/W02. | `541756353` | Built / deployed — see verification below. Not tested - owner QA. |
| Speaking retry | DEC-012 option C: retryable Speaking evaluation failures now re-queue through the persistent job row with Speaking-specific minute waits (`speaking.grade_max_auto_retries` default 4; `speaking.grade_backoff_minutes` default `2,5,15,30`). Learner Retry compare-and-swaps the failed evaluation to Queued before queueing one job, so double clicks cannot create two grades; no second credit is charged. | `23646844f` | Built / deployed — see verification below. Not tested - owner QA. |
| Payments / Fawaterak | Provider-paid Fawaterak v2/v3 records are now matched to the order reference (`reference_mismatch` / `reference_unverifiable` park pending, grant nothing). Signed callbacks and status-poll events carrying a quote id must match the transaction quote id. Checkout self-check gained `fawaterak-reference`. Existing 30-day sweep and nightly reconciliation scope retained. | `07560b9c6` | Built / deployed — see verification below. Not tested - owner QA. |
| Mock Centre / legacy mocks | DEC-024 option A: added `mockexams.legacy_verified_bundle_gate` (default **off**) so the legacy list/start paths can require an approved, source-verified published bundle whose sections all point to published content papers. Off preserves every owner-accepted mock. No Centre publication, bridge or content change. | `12fa0bf6e` | Built / deployed — see verification below. Not tested - owner QA. |

## Work that remains external, held or blocked

These are not code defects and were not faked or self-approved by this pass.

| Workstream | State | Exact dependency / owner |
| --- | --- | --- |
| Existing Reading batches (Q1–Q14, G1–G4) | **NOT APPLIED — BLOCKED** | Named qualified independent human Reading reviewer for the 90-row pack; exact corrected booklet pages/source pages; restricted `OET Academic Closeout - Restricted` folder and handover ZIP custody; missing VDRE 22 B4 chart never guessed; G4 batch authority/evidence. No paper, key, learner score or historical result was touched. |
| Writing Factory nine model answers | **BLOCKED — ACADEMIC REVIEW** | Dot and qualified clinical/OET reviewers must review the exact nine served revisions and 30 blind fixtures (freeze results before gold key). No model answer was regenerated or rewritten here, and no clinical sign-off was invented. |
| GP 24 saved primary assessments | **BLOCKED — REVIEWER ELIGIBILITY / HUMAN REVIEW** | No re-grade and no fabricated review. Saved primary grades stand; restoring the independent secondary review needs a verified eligible reviewer route and the named reviewer's evidence. |
| AI routing / funding | **BLOCKED — UNVERIFIED ACCOUNT/EVIDENCE** | Business Premium gift (~USD 130 / USD 100 ref) must be checked in the correct OpenAI organisation/project as API-eligible credit before it becomes first Speaking priority; 222 → Hager → Mercury mapping and balances remain unverified; live Writing OpenAI/reviewer order activation and gift-funded text calls remain pending that verification. Nothing was enabled on assumption and no credential or balance was exposed. |
| Tracking (GA4/Meta) | **EXISTING CODE; LIVE PROOF EXTERNAL** | One genuine consented order matched across Admin, GA4 and Meta and replay/idempotency proof needs owner browser access (ACC-004); TikTok stays deferred. |
| Free Practice / Free Trial | **EXISTING EVIDENCE RETAINED** | 58/58 and 24/24 deterministic evidence not rebuilt. Only unproved QA-specialist items remain (Radiography/Speech Pathology and exemption snapshot/restore if still unproved). |
| Paper Writing, OCR, timers, device/library scope | **QA SPECIALIST / OWNER** | Genuine anonymised handwriting samples, real-device/mobile-data, listening timer lengths, video 12-profession/library scope and controlled payment replay (DEC-030) are controlled QA actions, not code changes here. |
| Mock Centre launch / audited bridge | **NOT OPENED** | Centre stays off-public/staff-only as before; the legacy gate ships off until the controlled production readback and QA. No unapproved future exam published. |
| Repository security / credentials | **EXISTING GUARDS** | Keep private; rotation/restriction and native private plan quote remain owner/security actions. |

## Verification

- Static pre-push gate: passed (`node scripts/ship/pre-push-gate.mjs`).
- GitHub Actions `Build images`: run `50518651151` — success for `12fa0bf6e83e5c3dc6441f67c1df5f0a99741665`.
- GitHub Actions `Deploy production`: run `50519330192` — success; green slot `blue`.
- Live readback at 2026-12-19 17:50:40 UTC: web health HTTP 200, API ready HTTP 200 (`database`, `migrations`, `stuck_jobs`, `storage` all `ok`), API live HTTP 200; both serving headers `X-Oet-Release: 12fa0bf6e83e5c3dc6441f67c1df5f0a99741665`; serving images verified as `web@sha256:20aa85af9548588d92e3f9413ed204170e87e47b55e308be0cd07622f00013f3` and `api@sha256:c82da5c644aad1d729712ee312539d1e295633ac231dbacf17f3749513eb49c5`.
- No local build, test, typecheck or lint was run (owner rule). No paid provider call, payment, learner edit or manual data change was made.
- The separate `Speaking Module CI` workflow already failed on the three preceding main commits on its EF pending-model check; the production `Build images` and `Deploy production` runs for this SHA are green. Not tested - owner QA.
