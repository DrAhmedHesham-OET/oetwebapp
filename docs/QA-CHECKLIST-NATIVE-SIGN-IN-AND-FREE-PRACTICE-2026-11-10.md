# Owner QA checklist: native Google/Apple sign-in and the Black Friday free practice (10 Nov 2026)

Release under test: `881385939` (live). Nothing below has been run by an agent: no device, store build or provider console is reachable
from the build workstation. IDs here are this checklist's own (`N-` = native sign-in, `B-` = Black Friday, `U-` = upgrade button); map
them to the PDF's AUTH-01..05 and BF-01..08 gates when reporting.

## Ground rules

- **Never switch Black Friday ON in production to test it.** The first ON enrols every existing account and cannot be undone. Run every
  `B-` case on staging or with a disposable environment. The admin **Run self-check** (Admin > Marketing > Free practice campaign) writes
  nothing and is safe on production.
- Use throwaway Google and Apple accounts, and one Apple account with "Hide My Email" for N-02/N-04.
- For each case record: device and OS version, app version, PASS/FAIL, and a screen recording or screenshots (listed under Evidence).

## N. Google and Apple sign-in in the apps

| ID | Case | Expected |
| --- | --- | --- |
| N-01 | Android, Login: Continue with Google (new Google account) | System browser (Chrome Custom Tab) opens, not an in-app page; no "need your phone's browser" notice; after choosing the account the app comes to the front and lands on the in-app profile step (phone, profession, exam mode, exam date), then the dashboard |
| N-02 | Android, Login: Continue with Apple, once with a real email and once with Hide My Email | Same as N-01; the relay-email account is created once; signing in with Apple again returns to the SAME account (no duplicate) |
| N-03 | iOS, Login: Google | Safari view opens (not a WebView), returns to the app, profile step, dashboard. Note any "Open in app?" prompt |
| N-04 | iOS, Login: Apple (including Hide My Email, second sign-in) | As N-03; no duplicate account |
| N-05 | Windows desktop app, Google and Apple | Default browser opens; the "open OET with Dr. Hesham" prompt appears; the app comes to the front (one window only) and signs in |
| N-06 | macOS desktop app, Google and Apple | As N-05 |
| N-07 | Repeat one provider on the **Sign Up** screen of every client | Same behaviour as Login; onboarding fields are asked inside the app |
| N-08 | An account created with email and password, then Google or Apple with the same email | The app returns to Sign In with the "link" notice; entering the account password links the provider; still ONE account with the same entitlements and history |
| N-09 | Existing social user signs in again on another client | Same account, same entitlements, no second account |
| N-10 | Cancel: close the browser or tap Cancel on the Google or Apple screen | App shows "Sign-in was cancelled" (or the sign-in page with that message); tapping the button again works |
| N-11 | Deny consent / provider error | Recoverable message, no crash, no half-signed-in state; retry works |
| N-12 | Cold start: start sign-in, send the app to the background (or let the OS stop it), finish in the browser | The app reopens and still completes the sign-in (valid for 15 minutes) |
| N-13 | Wrong device: take the `oet-prep://...#token=...` return link from one sign-in and open it where the sign-in was NOT started | "This sign-in could not be verified": no session is created |
| N-14 | Website regression: Google and Apple in a normal desktop and phone browser; open the page inside Facebook or Instagram | Web sign-in works as before; the in-app browser shows the note to open Safari or Chrome |
| N-15 | Inspect the start request of a native sign-in (any proxy or the address bar of the system browser) | Contains `platform`, `codeChallenge` and `next` only; no client secret anywhere in the app |

Also confirm once with Google and Apple console owners: redirect URI `https://app.oetwithdrhesham.co.uk/api/backend/v1/auth/external/{provider}/callback`
is registered and the Apple Services ID is the one in Admin (unchanged by this release).

## B. Black Friday free practice (staging only)

| ID | Case | Expected |
| --- | --- | --- |
| B-01 | Switch ON; one new learner with no purchase starts 8 Writing attempts | All 8 start; the 9th shows the limit card |
| B-02 | Another learner mixes skills (for example 3 Listening, 2 Reading, 2 Writing, 1 Speaking) | 8 in total across the four skills; the 9th is blocked whichever skill it is |
| B-03 | Look at Dashboard, My Subscription, every practice hub, start screens and results throughout B-01/B-02 | No promo count, badge, toast, "1 credit consumed" / "2 credits consumed", remaining balance or progress bar for the free practice |
| B-04 | A learner with purchased Writing and Speaking credits runs free practice | Free allowance is used first; the paid balances do not move; they stay visible as normal; after the 8th, matching skills continue on the paid package and the limit card is NOT shown to them |
| B-05 | Existing free samples | Do not use a free-practice attempt |
| B-06 | Resume, refresh, retry, autosave, reconnect, double-click Start, and Start on two devices at the same moment | Never takes a second attempt for the same session; two devices cannot both take the last one |
| B-07 | An attempt that fails to be created (for example an invalid paper) | The attempt is given back (check the ledger: outcome `released`) |
| B-08 | Limit card, on the next attempt to START a new session after the 8th (and from an exhausted practice entry) | Title "Today's free practice limit reached"; body "You have reached your free practice limit for today. You can resume free practice on {date} at {time}."; "Free practice resumes in: HH:MM:SS" ticking live; View Subscription & Packages and Back to Practice; no number or "credits" word |
| B-09 | Timing: the 8th attempt at 19:39 on day N | Next free start 19:39 on day N+1, not midnight. A partly used window refreshes 24 h after its FIRST use; no top-up on login, refresh or purchase |
| B-10 | Waves: first ON, then OFF, register a new account, ON again | First ON covers existing accounts and registrations during it; the second ON covers only accounts registered after it; an account registered while OFF is not covered |
| B-11 | Paper-Based Writing | The attempt is taken when the upload is accepted, once; re-submitting the same upload does not take another |
| B-12 | Admin page | ON/OFF with confirmation, wave history, usage by skill, no candidate-facing ledger; **Run self-check** all rows pass |

## U. Upgrade button and catalogue

| ID | Case | Expected |
| --- | --- | --- |
| U-01 | Learner home for a Classic holder | One button "Explore Upgrade Options" (no "pay £35" text) opening Subscription & Packages |
| U-02 | Catalogue for each profession | Eligible tiers shown at the live server prices (£140 / £165 / £220 where offered); each card says "Upgrade for £X" or "New purchase at the full price. No upgrade credit applies." |
| U-03 | £35 | Appears only for the Classic £105 to Full £140 path |
| U-04 | Buy or upgrade, then check free practice | The free allowance is not topped up or revealed |

## Evidence to send back

1. A screen recording per N- case (Android, iOS, Windows, macOS), showing the system browser and the return into the app.
2. Device and OS list: Android version and browser, iPhone model and iOS, Windows build, macOS version, app versions.
3. Staging results for B-01 to B-12 with screenshots of the limit card (including the live countdown) and the dashboard, subscription and hub screens.
4. Ledger excerpts for B-01, B-04, B-06, B-07: `FreePracticeUsages` rows (funding PROMO / PAID / PERMANENT_FREE, outcome) for the test learners.
5. The admin Run self-check result, the wave history screenshot and the usage-by-skill view.
6. Catalogue screenshots for U-02 and U-03 per profession.
7. Written confirmation of the Google redirect URI and the Apple Services ID.
