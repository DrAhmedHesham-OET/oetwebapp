# Registration, first-time Welcome and candidate database (owner brief, 6 Nov 2026)

Source: `OET_Registration_Candidate_Admin_Visual_Handoff_FINAL_v4.pdf`. The public website is untouched; the dashboard layout is untouched; no redesign-freeze item is used (this is the current auth shell and components, not the frozen "Aurora" work).

## What a candidate sees

| Who | Path | Result |
| --- | --- | --- |
| New, email | `/register` one page: Google, Apple, First Name, Last Name (optional), Email, Mobile, Password, two optional unticked marketing boxes | Session, then the Welcome once, then where they were heading |
| New, Google or Apple | Provider, then `/register/complete` (One Last Step): name and email from the provider, mandatory mobile, marketing boxes. No password, no Skip | Account is created only here, then the Welcome |
| Existing, already linked | Provider or password | Dashboard. No phone prompt, no Welcome |
| Existing email, not yet linked | Provider returns to `/sign-in` with a notice. The correct password writes the link | Same account, same id, subscriptions and credits. Never merged on the email alone |

- The Welcome (`/welcome`) asks the 12 professions and the three booking answers. Only "booked" reveals the date and format. It can be skipped; the mobile cannot.
- `LearnerRegistrationProfile.WelcomeEligible` is true only for accounts from the one-page signup. Every older row stays false, so a legacy member can never see the Welcome or be forced to give a phone number. These accounts are also exempt from the old exam-date gate, because Not booked and Not sure are real answers.
- Answers go to the fields the platform already reads: `LearnerUser.ActiveProfessionId` and `LearnerGoal` (through `PatchGoalsAsync`, so bundle top-ups still run). Only the booking status is new.
- Settings > Profile has a Contact and exam details card for correcting the mobile and booking and for turning each marketing channel on or off.

## Mobile numbers

`PhoneNumberPolicy` (libphonenumber) validates on the server and stores E.164 plus the ISO region. The country is suggested from the browser's time zone and language, then the admin fallback (`registration.default_phone_country`, built in `gb`). It never defaults to +92. The candidate can always change it. The client only checks shape; the server decides.

## Sign-in providers

Google and Apple show only when they can really complete a sign-in. Set them up at Admin > Users > Candidate Database > Sign-in providers, which also shows the exact redirect URLs to register with each provider.

- Google: client ID and secret in Admin > Settings.
- Apple: Services ID, Team ID, Key ID and the `.p8` key. The key is encrypted (`AppleSignInStore`) and never returned.

State on 6 Nov 2026: both are saved and live, and each start URL reaches the provider's sign-in screen. The Google client is in project `oet-prep-learner`. Apple uses its own App ID `uk.co.oetwithdrhesham.web` and Services ID `uk.co.oetwithdrhesham.web.signin`, so the iOS app `com.oetprep.learner` is untouched.

Apple's private email relay needs every sending source registered at Apple Developer > Sign in with Apple for Email Communication. Registered: `oetwithdrhesham.co.uk`, `auth@`, `no-reply@`, `updates@` and `support@`. A new sending domain must be added there too.

Inside an embedded browser (Facebook, Instagram, a native app WebView) the buttons give way to a note, because the providers refuse to run there, and email stays available. Existing app builds keep working: the old register and sign-in requests are unchanged.

## Admin > Users > Candidate Database

`CandidateDirectoryService` joins the live tables in memory, so the list, the counters and every export read the same rows and no page size can limit an export. Tabs: Candidates, Overview, Live Activity, Saved Views, Export History, Sign-in providers. The list masks email and mobile; the row opens the user page, which has a Candidate summary above the existing grant, extend and freeze controls.

Permissions (grant on Admin > Users > Admins & Permissions):

| Role | Can |
| --- | --- |
| `system_admin` (owner) | Any export, one click after sign-in |
| `users:export` | Operational exports. Needs MFA unless `candidates.export_require_mfa` is off |
| `users:export_marketing` | Consented contacts for one channel, contact columns only |
| `users:read` only | Masked list and single records, no bulk export |

Every export writes an `AuditEvent` (`candidates.export`: who, when, scope, purpose, count, columns, filters). No file is kept. XLSX stores numbers as text; CSV is UTF-8 with a BOM and keeps the + sign, though Excel itself strips it when opening a CSV directly, which the wizard says. Cells pass the existing formula guard. Missing values read Not provided. Over the row limit the export is refused, never cut.

## Online Now

`PresenceHeartbeat` posts `/v1/me/presence` while a learner's tab is visible, on open and on return. `CandidatePresenceTracker` keeps expiring state in API process memory and counts distinct learner ids. Staff cannot post (learner-only route); test accounts (`marketing.test_accounts`) are left out. Off or failed reads as Unavailable, never 0. After a release the count refills within one interval, and the 24-hour history restarts.

## Admin settings (Admin > Settings > All backend tunables, area "Registration & candidates")

`registration.candidate_signup` (rollback to the three-step form), `registration.welcome`, `registration.default_phone_country`, `presence.enabled`, `presence.heartbeat_seconds`, `presence.online_window_seconds`, `presence.active_window_minutes`, `candidates.export_enabled`, `candidates.export_require_mfa`, `candidates.export_max_rows`.

## Not in the system, so not exported

Mobile verification (no SMS check exists; the column reads Not provided), declared country of residence, last-touch source, device category, tutor assessment credits, Listening and Reading credits used (remaining only). Signup starts and public website visitors stay in Marketing analytics.

The old "Send me preparation reminders" opt-in was not converted into either new consent. It is exported as its own column.

## Owner decisions still open

- Legal review of mandatory mobile for free candidates and the privacy wording, which the brief itself requires. The privacy notice text was not changed.
- A complete Google sign-in, a complete Apple sign-in and one email delivered to a Hide My Email address: not yet proven, because they need the owner's own accounts.
- The brief's staging, two-device and release-recording checks: there is no staging, and the owner tests on production.
