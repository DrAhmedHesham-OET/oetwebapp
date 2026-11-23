# Course Materials downloads and invoice company identity (owner brief, 23 Nov 2026)

Brief: `OET_Course_Materials_Downloads_And_Invoice_Identity_Fixes_23Nov2026.pdf` (Afzet Studio / Faisal team). Two parts: P0 download reliability, P1 invoice identity.

## 1. Downloads - root cause (measured on production, read-only, 23 Nov 2026)

The brief says the screen recording does not by itself establish the server-side cause. These were the checks:

| Check | Result |
| --- | --- |
| Every `MaterialFiles` row joined to its `MediaAssets` row, then `stat` of the stored object inside the live API container | 650 of 650 present, 0 missing, 0 size mismatches |
| Failing files by name | "Listening Jahshan OET Collection" 63,603,062 B, "Part A only listening jahshan" 10,170,267 B, "Listening Sample Test 5" 34,502,263 B: all `Published`, `Ready`, correct MIME |
| Edge proxy log (`app.oetwithdrhesham.co.uk`), requests for those exact media ids | Status 200 with the FULL byte count (`[Length]` equals the stored size) on every attempt, including the 22 Nov 18:51-19:00 UTC Android 16 WebView session on the recording (about 10 attempts at the 60.7 MB file) |
| Other 200s on the same route | Up to 197 MB served in full to other devices; 4,059 successful media downloads in the log |
| Truncated transfers | Only iPhone Safari sessions (46 MB and 35 MB of a 68 MB file), i.e. the page stopped reading |
| 401s | 24 on `/v1/media/{id}/content` and `/v1/materials` from the same Android WebView at 17:32-18:42 UTC (expired session); the old code showed the same generic "Download failed" |

Conclusion: storage, authorisation and transport were delivering the bytes. The failure was the client save step in `components/domain/materials/material-file-row.tsx` and `lib/mobile/file-download.ts`:

1. The whole file was fetched into a JS `Blob` (fetch had no progress and the BFF proxy strips `Content-Length`).
2. In the phone app the Blob was then converted to base64 with `FileReader` (about 85 MB of string for the 60 MB PDF) and pushed across the Capacitor bridge in one `Filesystem.writeFile` call. That is what fails for tens of MB, and it is why 10 MB files "spin" and small files succeed.
3. A folder download fetched every file into memory and zipped them with JSZip in the browser, which cannot work for a multi-GB folder.
4. A 401 (expired token) and any thrown error collapsed into the same "Download failed - try again" with no reason.

Successful playback does not prove a download works (the brief is right): playback uses a blob URL only and never reaches the base64 step.

## 2. What changed

**API (`backend/src/OetLearner.Api`)**

- `Endpoints/MaterialsLearnerEndpoints.cs`
  - `POST /v1/materials/files/{fileId}/download-ticket`: checks the file against the SAME visible tree the Materials page shows, checks the stored object exists, and returns a short-lived signed link with `sizeBytes` (the real stored length), `etag`, `fileName`, `url` (same-origin proxy path) and `directUrl` (public API address for the browser or phone download manager).
  - `GET|HEAD /v1/materials/downloads/{ticket}`: anonymous (the signed ticket is the credential). Streams with `enableRangeProcessing` (HTTP 206 / `Content-Range`), a strong `ETag`, `Last-Modified`, `Content-Length` and `Content-Disposition: attachment`. A browser sent straight to an expired link is redirected back to `/materials?downloadError=...` with a reason instead of a raw JSON page.
  - `POST /v1/materials/folders/{folderId}/archive` and `GET /v1/materials/archives/{archiveId}`: start or reuse a folder ZIP and report its status.
- `Services/Content/MaterialDownloads.cs`
  - `MaterialDownloadTicketService`: ASP.NET Data Protection time-limited tickets (kind, id, user).
  - `MaterialArchiveService`: builds the ZIP in the background (store-only, so media is not recompressed; ZIP64 is written automatically past 4 GB or 65,535 entries), writes it under `material-archives/` through `IFileStorage`, tracks `queued / preparing / ready / failed` with a files-done and bytes-done counter, refuses a folder over the size limit or when free disk would drop below the reserve, never loses a build silently (an interrupted build says so after 3 minutes without a heartbeat), and includes a `_FILES-NOT-INCLUDED.txt` note if a stored object is unreadable. `MaterialArchiveCleanupWorker` deletes expired and abandoned archives every 20 minutes. No database change.
- `Services/Content/MaterialAccessService.cs`: the visible-tree computation moved into `LoadVisibleAsync` so the tree, a single-file ticket and a folder archive can never disagree about what a learner may have.
- `Services/Content/MaterialDownloadAudit.cs` + `GET /v1/admin/materials/download-audit?deep=`: the inventory for the release gate (section 4).
- `Services/TunableConfig/Tunables.MaterialsDownloads.cs`: link lifetime, in-page limit, ZIP switch, ZIP size limit, retention, parallel builds, free-disk reserve. All editable in Admin > Settings > All backend tunables.

**Web / app (`lib/materials-download.ts`, `components/domain/materials/*`)**

- Separate observable states: queued, preparing (ZIP, with "12 of 40 files added" and a bar), downloading (percent, `1.48 GB / 2.30 GB`, rolling-average speed, time left), interrupted (auto-resume attempts), handed to the browser, completed, failed (specific reason and Retry).
- Phone / tablet app: `Filesystem.downloadFile` streams to disk natively with byte progress (no JS memory, no base64), the size is verified, then the Save / Share sheet opens. The old blob path is gone.
- Web browser: files up to the in-page limit (default 200 MB) download inside the page with real progress and resume with `Range` + `If-Range: <etag>` after an interruption (never stitches mismatched bytes; restarts and says so). Bigger files and every big ZIP are handed to the browser's own download manager (streams to disk, own progress, own resume) with plain guidance on where to watch it. If the device cannot hold a file in memory it falls back to the same hand-off.
- Errors are specific and actionable: session expired, offline, not enough space, link expired (a new one is requested automatically and the transfer carries on), folder too large or switched off, file unavailable on the server.

## 3. Admin settings (Admin > Settings > All backend tunables, area "Materials")

| Key | Default | Meaning |
| --- | --- | --- |
| `materials.download_ticket_minutes` | 15 | Link lifetime to START or resume (a running transfer is not cut off) |
| `materials.in_page_max_mb` | 200 | Largest web file downloaded inside the page |
| `materials.archive_enabled` | on | Offer folder ZIPs |
| `materials.archive_max_gb` | 8 | Largest folder that is zipped (ZIP64 above 4 GB is automatic) |
| `materials.archive_retention_hours` | 6 | How long a finished ZIP is kept |
| `materials.archive_max_parallel` | 2 | ZIPs built at once |
| `materials.archive_max_per_user` | 2 | Folder ZIPs one learner can have waiting or being prepared |
| `materials.archive_min_free_gb` | 5 | Disk space always kept free |

A ready ZIP is only re-issued as a download link while the learner still has exactly the folder it holds (re-checked against the visible tree), so a plan that ended or a folder that was revoked stops new links at once.

## 4. Release gate and evidence

- **Inventory report:** Admin > Content > Materials > "Download audit" (quick, seconds; deep re-hashes). Totals, passed / failed, exceptions with reason, by skill and file type, biggest folders (flags the ones needing ZIP64), biggest files. Read only. Production state on 23 Nov 2026 before this change: 650 files, 650 resolve and match their recorded size; 389 PDF (465 MB), 118 MP3 (2.46 GB), 119 JPG, 10 DOCX, 9 PNG, 3 TXT, 1 WAV (188 MB), 1 MP4.
- **Not produced by the build, owner / QA must do these (per the repo rule that the owner QAs by hand; nothing here was run in a browser or a phone):** screen recordings of the progress UI, a successful single-file download on each platform, a successful folder download over 2 GB, the throttle / disconnect / expired-link / no-space scenarios, and the cross-device matrix below. Say "not tested - owner QA" until they pass.

Acceptance matrix for the owner:

| Scenario | Do | Pass |
| --- | --- | --- |
| Inventory | Run the quick audit | 0 exceptions, or each exception explained |
| Small / 10 MB / 60 MB file | Download "Part A only listening jahshan", "Listening Jahshan OET Collection" | Right name, right size, opens |
| Audio | "Listening Sample Test 5" | Right name, plays after saving |
| Largest file | The 188 MB WAV | Progress shown, complete |
| Folder | A big Listening folder | "Preparing ZIP archive" with file counter, then transfer, ZIP opens with every member |
| Over 2 GB / over 4 GB | Folder whose audit row shows the size | ZIP opens, all members present |
| Slow / unstable | Throttle, switch network off and on | "Connection interrupted", resumes from the same byte, final size correct |
| Expired link | Leave the hand-off link 20 min then tap it | Returns to Materials with a plain message, Retry works |
| Cross-platform | Chrome, Safari (iPhone / iPad), Android app, iOS app, desktop app | Same states; app opens the Save sheet |
| No space | Fill the device, download | "Not enough free space" message, no loop |
| Session expired | Let the session lapse | "Your session has expired. Sign in again" |

Known limits (stated, not hidden): in a plain browser the hand-off path shows progress in the browser's own downloads list, not inside the page (a browser cannot report that transfer to a web page). The phone apps use the Capacitor `Filesystem.downloadFile` API, which is marked deprecated in plugin 7.1 but is present in the installed 7.x binaries; moving to `@capacitor/file-transfer` needs a new store release.

### Follow-up, 23 Nov 2026 evening: Android app still failed (proved from the edge log)

The owner's phone (Android 17, native app) showed "Download failed" on every file after the first release. The edge log for that session had one native request (`Dalvik/2.1.0` user agent) per tap that sent 7-10 MB and then stopped, and a second ticket minted about a second after the first. Cause: `Filesystem.downloadFile` was given `path: material-downloads/<name>` with `recursive: true`, but the Capacitor 7.1.8 Android implementation (`LegacyFilesystemImplementation.kt`) never creates parent folders: it opens the connection, then `FileOutputStream` throws "No such file or directory" a second later, and the half-open connection lingers for 10-40 s. Fix: write straight into the cache root (no sub-folder, no `recursive`). The failure panel now also prints the raw device error in small text for any unrecognised failure, so a screenshot names the real cause. Web-only change: the app loads the live site, so no store release is needed.

## 5. Invoice company identity

- **Where the old name came from:** one place only, `InvoicePdfService` footer line "OET with Dr Ahmed Hesham - Tutor Commerce Academy". No other source file, email template, notification text, seed or document contained "Tutor Commerce Academy" (repository-wide search).
- **Historical invoices:** an invoice PDF is never stored. Every download (learner `GET /v1/billing/invoices/{id}/download`, admin billing download) draws a fresh PDF from the immutable `Invoices` row, so the one change corrects new and old invoices at once and no stored copy, cache or attachment exists to re-render. Invoice emails do not attach or quote the PDF footer.
- **New footer line (matches the public website footer, no address):** "OET with Dr Hesham is a digital education platform supported by ProHealth Digital LLC, Wyoming, USA." It is the admin tunable `billing.invoice_footer_line` (Admin > Settings > All backend tunables > Billing; blank returns to this default), so it has one source of truth and an audit trail of who changed it.
- **Unchanged:** invoice number, issue date, buyer, items, quantity, price, total, currency, paid status and the `Reference:` id are read from the stored row exactly as before. "TutorBook" (a product name) is untouched.
- **Production read-only counts (23 Nov 2026):** 83 invoices, one currency. Paid: 22 admin grants (1 Jun - 2 Sep), 55 gateway (3 Jul - 22 Nov), 5 manual-proof (20 Jun - 12 Nov). Pending: 1 gateway (8 Oct; not downloadable, the download gate is Paid only). Searched every text / JSON column of every table under 100,000 rows (4,586 columns): the old name appears in one row only, the admin assistant's source-code index chunk of `InvoicePdfService.cs` (not an invoice surface; it refreshes on the next source index). No `Invoices.Description` mentions it.
- **Legal issuer - needs finance and legal, not decided here:** the new wording says the platform is "supported by" ProHealth Digital LLC. That is the website's own wording and does not claim ProHealth is the seller or merchant of record. The brief asks to confirm whether historical payments were billed by Tutor Commerce Academy before any invoice calls ProHealth the legal issuer. Until finance confirms, the PDF makes no issuer or tax-registration claim, and no invoice number, date, tax or total was altered, so nothing needs a correction note. If finance decides some older invoices must keep a different issuer line, that is a per-invoice rule to add on their written instruction.
- **External providers (cannot be changed from here):** hosted receipts or invoices issued by a payment gateway (Stripe, Whop, PayTabs, bank transfer confirmations) show the gateway's own account name. Only the platform's own PDF is under our control.
- **Evidence still to capture by hand:** a new test invoice and a representative historical invoice (learner and admin) before / after screenshots, and the finance review note.
