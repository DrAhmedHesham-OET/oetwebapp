# Reading and Listening reliability fix (17 December 2026)

High-priority production defect: Listening and Reading practice failing on Wi-Fi across devices and browsers while working on mobile data.

## What the production evidence showed

Read-only inspection of the live VPS (`185.252.233.186`, Nginx Proxy Manager, `oet-api`/`oet-web` containers, 13-17 December logs) and the source found these concrete defects:

1. **Listening autosave raced and returned HTTP 500.** The web access log contained 36 HTTP 500s on Listening answer-save endpoints. API logs showed `23505: duplicate key value violates unique constraint "UX_ListeningAnswer_Attempt_Question"`. `ListeningLearnerService.SaveRelationalAnswerAsync` did a non-atomic SELECT-then-INSERT, while `lib/api/client.ts` automatically retries 5xx writes. On a slower or lossy Wi-Fi link the retry overlapped the first request and collided.
2. **Audio and Reading papers were whole-body downloads with no resume and no body timeout.** `/v1/media/{id}/content` streamed the whole object and explicitly sent `Accept-Ranges: none` for scored Listening audio. Reading PDFs were fetched as complete blobs by `ReadingPdfViewer`. `fetchWithTimeout` stopped timing once response headers arrived. A mid-body stall on Wi-Fi therefore left audio at `00:00` or a paper on "Loading document..." with no recovery.
3. **A loading failure was treated like an integrity violation.** The Listening player logged `audio_error`, which the server interprets as an admin-review hold, and locked/auto-submitted as the local clock ran down while the server deadline kept running.
4. **No server-authoritative technical pause existed.** Reading and Listening deadlines are server-owned, but only local timers paused for buffering.
5. **Topology checked:** `app.` and `api.` resolve directly to the VPS origin (A records only, no AAAA); there is no Cloudflare proxy/WAF/CDN in front of the app or API. Cloudflare WAF/IP-reputation blocking and CDN audio failures are not part of this path.

## What changed

### Atomic, ordered Listening saves

- `backend/src/OetLearner.Api/Services/Listening/ListeningLearnerService.cs`: a unique conflict on `UX_ListeningAnswer_Attempt_Question` now re-reads the winning row and updates it in place (up to three rounds), returning success instead of 500. The conflict is detected specifically, not by swallowing arbitrary database errors.
- `app/(learner)/listening/paper/[paperId]/page.tsx` and `app/(learner)/listening/player/[id]/page.tsx`: one serialized save chain per `(attempt, question)`; overlapping keystrokes coalesce to the latest value and a delayed older request cannot overwrite a newer answer.
- `lib/api/client.ts`: every logical write carries one `Idempotency-Key` across its automatic retries, so a request that succeeded server-side is not applied or charged twice after a timeout/5xx.

### Resumable audio and Reading document delivery

- `backend/src/OetLearner.Api/Endpoints/MediaEndpoints.cs`: seekable media is served with real HTTP Range support (`206`, `Content-Range`, `ETag` + `If-Range`). Listening audio keeps its inline/no-generic-download contract while supporting transport-level resume; Reading PDFs use the same range path. Non-seekable stores say `Accept-Ranges: none` honestly.
- `lib/network/resumable-download.ts`: stall-aware resumable download with idle and header timeouts, `Range` continuation from confirmed bytes, `ETag` consistency, jittered retries, and completion checks.
- `lib/api/binary.ts`: `fetchAuthorizedObjectUrlResumable` / `fetchAuthorizedBlobResumable` expose the helper with fresh auth/device headers per attempt.
- Used by `lib/listening/audio-prebuffer.ts`, both Listening players and `components/domain/reading-pdf-viewer.tsx`. The Reading viewer now shows download progress and a **Retry loading** button instead of a dead error line.

### Server-authoritative technical holds

- `backend/src/OetLearner.Api/Services/Assessment/AssessmentTechnicalHoldService.cs`: a confirmed loading failure can open a bounded, audited hold stored as paired `AuditEvents` (no schema change). While open, the attempt clock (including Reading's `StartedAt`, `DeadlineAt`, `PartALockedAt` and `PartBCTimerPausedAt`) is shifted forward by the allowed pause so expiry workers cannot expire the attempt. Closing the hold trims the unused part; the net extension is exactly the time lost, capped per interruption and per attempt. Stale holds self-close at the cap on the next request.
- `backend/src/OetLearner.Api/Endpoints/AssessmentReliabilityEndpoints.cs`: learner start/end endpoints and the admin recovery endpoint. Every submit path closes an open hold before grading so unused pause time is trimmed.
- Listening player/paper pages and Reading's `ReadingPdfViewer` open a hold only after resumable retries are exhausted; success ends it. A loading failure no longer logs scored `audio_error` or halts the attempt, and it blocks auto-submit while the audio is unreachable. The Reading clock is frozen while the hold is active and resumes without losing or gaining time.
- Admin tunables (Admin > Settings > All backend tunables, area **Assessment reliability**):
  - `assessment.technical_hold_max_seconds` (default 300, range 30-900)
  - `assessment.technical_hold_max_total_seconds` (default 900, range 60-3600)

### Controlled recovery and funding restoration

`POST /v1/admin/assessment-reliability/{listening|reading}/attempts/{attemptId}/recover` (admin permission `AdminBillingRefundWrite`; body `{ "reason": "...", "restorePaidCredit": true }`):

- Refuses with `technical_failure_not_confirmed` unless the attempt has a server-recorded technical hold.
- Refunds the free-practice / trial reservation by attempt key (idempotent) and, unless disabled, refunds the paid objective-practice debit for that paper through `IAiPackageCreditService.RefundAsync` with a per-attempt refund reference.
- Records one `assessment.technical_failure_recovered` audit event per attempt (repeat calls are no-ops).
- Never changes the original attempt's answers, mark, score or status. Recovery restores the funding so a fresh attempt can be taken; the original remains as audit evidence.

## QA status

- Compilation evidence (17 Dec 2026): nothing was built locally. The first API build, run `49882367915`, failed on two compile errors in the new hold code (wrong field names and a class-local learner-id helper). Corrected in `ac6f9fc10`. `Build images` run `49890578881` (at descendant `ee695ad91`, including both our commits) passed Typecheck + lint, the syntax and contract guards, `build-api` and `build-web`. `Deploy production` run `49892341800` passed and promoted that release.
- Live proof at 20:10 UTC: `api.oetwithdrhesham.co.uk/health/ready` and `/health/live` returned HTTP 200 (`database`, `migrations`, `stuck_jobs`, `storage` all `ok`); `app.oetwithdrhesham.co.uk/api/health` returned HTTP 200. `X-Oet-Release` was `ee695ad9159fd165e032486736761e2d09ce3129`; unauthenticated calls to the new learner hold and admin recovery routes returned 401 (mapped and auth-protected) rather than 404.
- Not yet executed by a person: the full cross-platform / multi-ISP matrix (Windows, macOS, Android, iOS; Chrome, Edge, Safari; web, desktop and mobile apps; two independent Wi-Fi ISPs plus mobile data/hotspot; Listening A1/A2/B/C1/C2 and Reading A/B/C with packet loss, stalls, MTU/PPPoE and DNS failures).
- **Not tested - owner QA.** Real user Wi-Fi captures were not available in this repository; the fixes above address the confirmed server write race, the confirmed whole-download/no-resume transport, and the timer/recovery gap. The issue stays open until QA completes the matrix on real Wi-Fi networks and confirms the affected user's account.
