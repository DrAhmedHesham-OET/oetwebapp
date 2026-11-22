# Webinars Management System

Owner brief: *OET With Dr Hesham - Webinars Module Development Requirements* (21 Nov 2026, P0).
The web app is the registration and management system of record; Zoom is only the live delivery platform.

## Where things are

| What | Where |
| --- | --- |
| Public directory (Upcoming / Previous) | `https://app.oetwithdrhesham.co.uk/webinars` (no login) |
| Public event page + registration form | `/webinars/{slug}` (shareable) |
| Candidate area | sidebar **Webinars** -> `/my-webinars` (Upcoming, Past, My registrations, Join button) |
| Admin control centre | **Admin > More > Webinars** -> `/admin/webinars` (Overview, Webinars by status, Reports) and `/admin/webinars/{id}` |
| Marketing website menu | **Webinars** link after "OET Blog" (repo `Website`, `site/src/lib/webinars.mjs`); not on the two frozen landing pages |
| Settings (every default, limit and shared email wording) | Admin > Settings > All backend tunables, area **Webinars** (`webinars.*`) |
| Code | backend `Services/Webinars/**`, `Endpoints/WebinarEndpoints.cs`, `Domain/WebinarEntities.cs`, `ZoomMeetingService.Webinars.cs`; web `components/webinars/**`, `components/admin/webinars/**`, `lib/api/webinars.ts` |

Tables: `Webinars`, `WebinarRegistrations`, `WebinarMessages` (email outbox + send log), `WebinarAttendanceSegments` (Zoom evidence).
Migration `20270315090000_Webinars` adds only these four tables.

## One-time setup (owner)

1. **Permissions.** Give the people who run webinars the **Webinar Manager** role (Admin > People > roles), or the two
   permissions separately: `webinars:manage` (events, Zoom, emails; no personal data) and `webinars:registrants`
   (roster, CSV export, resend, cancel, attendance corrections, erase). System admins have both.
2. **Zoom (Server-to-Server OAuth, already used by live classes).** Admin > Settings > Zoom: account id, client id,
   client secret, default host user, webhook secret token. The Zoom Marketplace app needs (classic names; use the
   granular equivalents if the app uses granular scopes) `meeting:read:admin`, `meeting:write:admin`, `webinar:read:admin`,
   `webinar:write:admin` (only if you use Zoom Webinars) and `report:read:admin`.
   - Participant **reports** need a paid Zoom plan (Pro or higher); without them attendance stays **Unverified** (never "absent").
   - **Zoom Webinar** events need a Zoom Webinars licence on the host user; otherwise use **Zoom Meeting** (registration works for both).
   - Event subscription (optional, makes things faster): endpoint `https://api.oetwithdrhesham.co.uk/v1/webhooks/zoom` (the same URL
     as live classes), events `meeting.ended`, `webinar.ended`, `meeting.registration_approved`, `meeting.registration_denied`,
     `webinar.registration_approved`, `webinar.registration_denied`. Without webhooks the worker polls: nothing is lost.
3. **Email.** Webinar emails go on the transactional **Product** lane (`no-reply@oetwithdrhesham.co.uk` by default; Admin > Settings >
   Email) through the configured provider (Brevo / SMTP) with the domain's SPF/DKIM. They do not depend on the marketing
   campaign switch, and registering never counts as marketing consent. Set `webinars.support_email`, `webinars.reply_to`
   and `webinars.alert_email` (admin alerts) under the Webinars tunables.

## Running a webinar (no developer needed)

1. Admin > Webinars > **New webinar**.
2. **Content**: title, subtitle, description, agenda, presenter (+ title, bio, photo), poster, audience, professions, language.
3. **Schedule & registration**: date, exact start time and **event time zone** (stored in UTC; the preview shows UK, Egypt,
   Saudi and UTC times, with daylight saving), duration, optional registration open/close times, capacity, public or
   unlisted, featured, form fields (WhatsApp/mobile, profession, country: hidden / optional / required).
4. **Zoom**: first press **Check Zoom connection** (Zoom tab; `GET /v1/admin/webinars/zoom-account`) to see the host email, licence type
   and meeting capacity exactly as Zoom reports them (needs the Zoom app scope `user:read:admin`; without it the panel says so and the
   rest still works). Then *Create in Zoom* (recommended: registration on, automatic approval, Zoom's own emails off), or link an existing
   meeting/webinar ID (recurring: the occurrence at this start is picked automatically), or the **manual link** fallback
   (marked "attendance tracking limited").
5. **Emails**: edit the confirmation subject, preview text, message (must contain `{{join_url}}`), button label and optional
   sender name; preview desktop/mobile; **Send test**; set reminders (default 24 h and 1 h before) and the optional
   thank-you email. Variables: `{{first_name}} {{last_name}} {{webinar_title}} {{presenter}} {{webinar_date}} {{webinar_time}}
   {{timezone}} {{duration}} {{join_url}} {{support_email}} {{calendar_url}} {{account_url}} {{recording_url}} {{starts_in}}
   {{previous_time}} {{admin_message}}`.
6. **Save**, fix anything listed under "Before you can publish", then **Publish**. Share `/webinars/{slug}` (add
   `?utm_source=whatsapp&utm_campaign=...` to track the source).
7. Watch **Registrants** (search, filter, per-person detail, resend, cancel, retry Zoom) and **Send log**.
8. Need to move it? **Reschedule** (moves Zoom too; optional email to registrants). Need to stop it? **Cancel** (typed
   confirmation; optional cancellation email; Join links stop).
9. After the end the attendance sync runs automatically (first try 45 min after the scheduled end, then hourly). Use
   **Report > Re-sync attendance from Zoom** at any time. Export the roster with **CSV**.
10. Publish the replay: **Replay & notes** > recording link / resources > tick *Replay published*.
11. Archive when done. **Duplicate** to run it again (a copy never reuses the old Zoom registrants).

## What the candidate sees

- Cards show title, presenter, date, time with explicit time zone (and the visitor's own time), duration, summary and state:
  Registration open / opens soon / closed / Fully booked / Live now / Completed / Cancelled.
- Registration: first + last name, email (required), optional/required phone, profession, country, unticked marketing
  opt-in, required privacy acknowledgement (version logged). One registration per email per webinar (case-insensitive):
  a repeat shows "already registered" and offers a safe resend (same answer whether or not an address is registered; the
  email only ever goes to that address; at most 3 per day, 5 minutes apart by default).
- Success message says exactly what happened: confirmed (email sent), confirmed (email on its way / retrying), pending
  approval, or "saved, preparing your link" while Zoom is unavailable. It never claims confirmed when it is not.
- Signed-in candidates with a **verified** email see registrations made with that address (linked on first view); a typed
  email alone never reveals anything. The **Join on Zoom** button appears 15 minutes before the start until 30 minutes
  after the end (tunable) and returns only the candidate's own link.

## Public join link (owner brief 22 Nov 2026)

Zoom cannot give one meeting both a plain link that admits strangers and per-person registration links: with registration on,
`zoom.us/j/{id}` redirects every stranger to Zoom's registration form (checked 22 Nov). So each webinar has a **public join link**
`/webinars/{slug}/join` (Admin > Webinars > Zoom tab > Copy public join link). The page POSTs `/v1/public/webinars/{slug}/public-join`
(never a GET: WhatsApp/Facebook/Telegram link previews must not register guests), which creates a Zoom registrant behind the scenes
(first name "Guest", a made-up address `<key>@webinars.public_join_email_domain`, source `public_join`) and sends the visitor straight
to that personal link: no form, no passcode, no waiting room. The browser keeps a guest key, so a refresh reuses the same Zoom link.
Rules: published webinars only; opens `webinars.public_join_hours_before` (12) before the start and closes at the end plus
`webinars.join_minutes_after_end`; `webinars.public_join_per_ip_per_hour` (60) new guests per network; `webinars.public_join_enabled`
switches it off. Guest rows never get an email (`Applicability`, reminders, reschedule, cancel), do not use website seats or the
registration rate limit, and are reported on their own line (`PublicLinkOpened/Attended`), never as registrations. Website
registrants' personal links and attendance matching are unchanged.

## Attendance rules (brief section 4.3)

| Status | Rule |
| --- | --- |
| Registered | Stored; no attendance decision yet (before the event or before the first sync). |
| Attended | Matched to Zoom evidence by **Zoom registrant id**, or by an **exact registered email**. Never by display name. Join/leave times kept; duration = merged time across rejoins and devices. |
| Not attended | Only when the report is **complete**: API mode (personal links) and every participant in the report is matched or is known staff (`webinars.attendance_staff_emails`, the host). |
| Unverified | Report unavailable/incomplete, manual link mode, or anyone unmatched in the report. |

Reports are read per Zoom **instance** whose start falls in this event's window, so recurring or reused meeting IDs map to
the right occurrence. Manual corrections need a reason, are audited, are labelled "manual" and survive later syncs.

## Reliability

- A registration is committed before Zoom or email is contacted. Zoom registrant creation is retried with growing waits
  (up to `webinars.zoom_max_attempts`), then marked failed with an admin alert and a **Retry Zoom** button.
- Every email is an outbox row claimed before sending (no duplicate invitations across servers). Temporary failures retry;
  a provider that stops answering mid-send is marked **Unconfirmed** and never re-sent automatically; failures raise an
  admin alert email and show in Overview, Registrants and Send log with **Send again**.
- Each Zoom registrant call is time-boxed (`webinars.zoom_call_timeout_seconds`, default 15) and retried once on a fresh connection,
  so one stuck call to Zoom cannot hold a visitor on the public join link or a registration lease for minutes (seen 22 Nov 2026).
- Reschedules bump a schedule version: reminders queued for the old time are skipped; new reminders follow the new time.
- Replacing the Zoom session re-creates every registrant's personal link and (optionally) emails it.

## Privacy and retention

Only the fields above are collected. Personal links are never shown publicly (the fallback address is a random token).
The roster and CSV need `webinars:registrants`; every export, correction, cancellation, erasure and significant change
(schedule, Zoom/link, email template, status) is in the webinar's **Audit** tab. Personal data is removed automatically
`webinars.registrant_retention_days` (default 730) after the webinar; **Erase** removes one person now. Account hard
deletion removes registrations linked to that account.

## Acceptance tests (brief section 7) - how to demonstrate

| # | Demonstration |
| --- | --- |
| 01 | Open `/webinars` signed out on desktop and phone: Upcoming and Previous tabs, open an event page. |
| 02 | Admin: New webinar, edit, Duplicate, Publish, Unpublish, Reschedule, Cancel, Archive/Restore. |
| 03 | Schedule tab (date, time, zone, duration, window), Content (poster), Zoom tab. |
| 04 | Register signed out; sign in with the same verified email: it appears under My registrations. |
| 05 | Register twice with the same email (any case): one row, "already registered", resend is rate-limited. |
| 06 | Inbox: admin wording, correct variables, time with zone and conversions, Join on Zoom opens the personal link. |
| 07 | Emails tab: preview desktop/mobile, Send test, edit, Save; Registrants > Resend; Send log > Send again. |
| 08 | Reschedule/cancel with notify on: registrants get the update; the page shows the new time / Cancelled state. |
| 09 | Public API returns no names/links; `/v1/me/webinars/registrations/{other id}/join` is refused; roster/CSV need the permission. |
| 10 | Join, leave, rejoin; after the end Re-sync: Attended with merged duration on the right occurrence. |
| 11 | A non-attendee is Not attended only with a complete report; manual link or unmatched guests leave them Unverified. |
| 12 | Report tab counts and CSV export. |
| 13 | Turn Zoom off (or break credentials) and register: "saved, preparing your link"; alert email; fix and the worker (or Retry Zoom) completes it. Same for email (Unconfirmed / Failed + Send again). |
| 14 | Set capacity reached, close the window, cancel one, let one finish: each shows its own CTA/state. |
| 15 | Phone: website menu Webinars, form validation, time zone shown, privacy acknowledgement, unticked marketing opt-in. |
| 16 | Record the admin flow end to end (owner). |

Testing: there is no automated QA in this repo (owner directive 2026-10-06); acceptance is the owner's manual run above
against a real Zoom account.

## Not built (P1 items the brief says must not delay the core, or out of scope)

- Waitlists, multilingual email templates, reminder-impact / CTA-click / replay-view / course-conversion analytics.
- Candidate self-cancellation (not requested; admins can cancel).
- Cancelling a webinar does not delete the Zoom meeting (do it in Zoom if wanted); a reschedule moves it.
