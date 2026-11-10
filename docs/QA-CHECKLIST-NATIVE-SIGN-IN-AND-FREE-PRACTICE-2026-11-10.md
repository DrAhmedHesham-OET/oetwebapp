# Owner QA checklist: native Google/Apple sign-in and the Black Friday free practice (10 Nov 2026)

Release under test: the 11 Nov 2026 weighted-credits release (see the commit that adds `docs/FREE-PRACTICE-WEIGHTED-AND-CAMPAIGNS-2026-11-11.md`). Nothing below has been run by an agent: no device, store build or provider console is reachable
from the build workstation. IDs here are this checklist's own (`N-` = native sign-in, `B-` = Black Friday, `U-` = upgrade button); map
them to the PDF's AUTH-01..05 and BF-01..08 gates when reporting.

## Ground rules

- **Black Friday is ON in production by the owner's order (10 Nov 2026 21:28:32 UTC). Do not end it or create a competing active campaign to test.** Run the `B-`
  cases with controlled test learners (production is fine for them) and every `AUD-` case on staging, because those need a second campaign. The admin **Run self-check** (Admin > Marketing > Free practice campaign) writes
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

## B. Black Friday free practice (6 weighted credits, 11 Nov 2026 rules)

The campaign is LIVE in production (Wave 1, switched ON 10 Nov 2026 21:28:32 UTC). Use controlled test learners; every case below also
runs on staging. The pool is 6 credits per window: Listening 1, Reading 1, Writing letter 2, Speaking card 2 (a two-card exam 4).
The PDF's own gates are W01-W12 and AUD-01 to AUD-08; the admin **Run self-check** proves their pure rules.

| ID | Case | Expected |
| --- | --- | --- |
| B-01 | New learner, no purchase: six Listening starts, then a seventh | Six start; the seventh shows the limit state. Then a different learner: three Writing letters, a fourth is refused |
| B-02 | Mix 2 Reading + 1 Speaking card + 1 Writing letter (6 credits), then anything | All four start; the next is refused. Ledger: 4 rows, 6 credits |
| B-03 | Five credits used (3 Reading + 2 Listening); try a Writing letter and a Speaking card, then a Listening | Letter and Card refused with the 'not enough for this activity' message and the last credit is NOT consumed; Listening still starts |
| B-04 | One Speaking card, then a full two-card AI exam | Card costs 2; the exam reserves 4 at Card A and is refused whole when fewer than 4 remain; no mid-session paywall |
| B-05 | Learner with purchased Writing and Speaking credits | Free credits are used first; paid balances do not move until the free pool cannot cover the whole activity, then paid continues; one activity is never split across wallets; paid balances stay visible |
| B-06 | Double-click Start, two devices at the same moment, resume, reload, a failed start, paper re-submission | Never a duplicate or wrong-sized charge; a failed start gives back exactly what it cost (ledger outcome `reversed`) |
| B-07 | After the sixth credit, open the Listening paper detail, a Reading paper, Writing start and a Speaking start | The same dedicated state everywhere: 'Keep your momentum going', local date and time, live HH:MM:SS, 'Continue Practising - Explore Packages' (to Subscription & Packages) and 'Back to Practice'. Never 'Subscription required', never a UTC-only time |
| B-08 | Look at Dashboard, My Subscription, every practice hub, start screens and results | No promotional number, balance, badge, toast, 'credits consumed' or progress meter; normal paid balances remain visible |
| B-09 | Timing: the sixth credit used at 19:39 on day N | Free practice returns 19:39 on day N+1, not midnight. A partly used window refreshes 24 h after its FIRST debit; no top-up on login, refresh or purchase |
| B-10 | A learner whose window started before the deployment (eight-attempt rule) | Finishes that window as it was started (no surprise lockout, no retroactive debit); the next window uses 6 weighted credits. Wave 1 is never reset |
| B-11 | Admin: edit 6 to a test number on staging | Preview, version and audit behave; open windows keep their policy; no OFF/ON; the rate card is read-only |
| B-12 | Admin ledger and account audit | Credited cost per skill reconciles with the windows; the per-account audit shows timestamps, activity, cost, outcome and next eligible time; the package button's clicks are counted |

### AUD. Campaign audiences (staging)

| ID | Case | Expected |
| --- | --- | --- |
| AUD-01 | New campaign, audience New registrations only | An old account is excluded; an account registered after activation qualifies |
| AUD-02 | Existing learners only | An old account qualifies; registration after launch does not |
| AUD-03 | Both | Old and new qualify; staff and anonymous visitors never do |
| AUD-04 | Pause then Resume | Same audience, usage and 24-hour windows; no new credits |
| AUD-05 | End a campaign, create a new one for Existing or Both | Former beneficiaries are covered again by the new campaign |
| AUD-06 | Deploy and edit while Wave 1 runs | Wave 1 stays active with the same cohort |
| AUD-07 | Each audience with six weighted credits and paid fallback | Works; promo accounting stays hidden |
| AUD-08 | Preview, confirmation, roles, audit, notifications | Review shown before activation; only a system administrator writes; every change in the audit trail; no email or notification is sent |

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
