# Google and Apple sign-in in the native apps (10 Nov 2026)

Owner correction (Faisal, `OET_Faisal_Google_Apple_All_Apps_Black_Friday_Corrections_10Nov2026.pdf`, section A). Status: built, shipped
with the Black Friday corrections, **not tested - owner QA** (no device, store build or provider console is reachable from here).

## Flow (OAuth for native apps, RFC 8252 + PKCE RFC 7636)

1. The Login or Sign Up button (`SocialSignInButtons`) detects a native shell (`nativeAuthPlatform()`: Capacitor Android/iOS = `mobile`,
   the Tauri shell = `desktop`). The "need your phone's browser" notice is gone for our apps; it remains only for a third-party in-app
   browser (Facebook, Instagram, another app's WebView), which Google blocks.
2. The app makes a PKCE verifier (32 random bytes, kept in this device's storage for 15 minutes) and opens
   `/v1/auth/external/{google|apple}/start?platform=mobile|desktop&codeChallenge=<S256>&next=...` in the SYSTEM browser: Chrome Custom
   Tab (Android), SFSafariViewController (iOS) via `@capacitor/browser`; the default browser on Windows/macOS (the shell's navigation
   guard hands any URL outside the app origin to it, so the start URL uses the API origin from `desktopBridge.runtime.info()`).
   Never an embedded WebView.
3. The backend (`ExternalAuthService`) issues the `state` and an OIDC `nonce`, binds the PKCE challenge into the state ticket, sends the
   user to Google/Apple, and on the callback verifies the nonce in the provider's ID token (Google and Apple; strict for native, tolerant
   of a missing claim on the website so the live web sign-in cannot regress). The code exchange and the Apple client secret stay on the
   server; nothing secret is on a device.
4. The callback returns the user to the app: Android/iOS `oet-prep://open/auth/callback/{provider}#token=...` (the host the Android intent
   filter and the iOS URL scheme already claim), Windows/macOS `oet-prep:///auth/callback/{provider}#token=...` (Tauri deep-link plugin).
   The ticket is a 10-minute data-protection ticket carrying the PKCE challenge. `/exchange` redeems it only with the matching verifier
   (`external_auth_pkce_failed` otherwise), so another app that catches the deep link cannot sign in or pre-register an account.
5. The in-app callback page redeems the ticket, then the existing flow continues: signed in, or "One Last Step" (`/register/complete`) for
   phone, profession, exam mode and exam date, inside the app.

## Recoverable states

- Cancel or denial (Google `access_denied`, Apple `user_cancelled_authorize`): the callback reads the state first, so it returns to the app
  that started the sign-in (`/sign-in?externalError=external_auth_cancelled`), not to a web page in the browser. Closing the browser without
  returning shows "Sign-in was cancelled" on the buttons (Capacitor `browserFinished`).
- Other provider errors: `external_auth_failed`. Wrong or missing PKCE/nonce: "That sign-in could not be verified" with a restart hint.
- An existing account with the same email: the unchanged account-link flow (password proves control, link saved at that sign-in), also
  returned to the app. Apple's private relay email works: the account is matched by the Apple subject first, so a returning user is never
  duplicated, and Apple always supplies an email (real or relay).

## Not done, and why

- No native Google Sign-In SDK or native `ASAuthorizationController` Sign in with Apple. The brief allows "a secure system browser/auth
  sheet or native SDK"; a native SDK needs new Capacitor plugin dependencies (package.json + lockfile + `cap sync` + the iOS capability),
  which cannot be installed or built from this workstation. The system-browser flow meets the brief for all five clients.
- The return is a custom scheme with PKCE, not a verified https App Link / universal link: the callback is on the same origin as the
  site, so a verified link would not leave the browser; PKCE removes the interception risk of a custom scheme.
- Not exercised on any device. Owner QA (AUTH-01 to AUTH-05): Android Google, Android Apple, iOS Google, iOS Apple, Windows, macOS,
  cancel, denied, existing-email link and private-relay cases. Google and Apple console settings (redirect URI
  `https://app.oetwithdrhesham.co.uk/api/backend/v1/auth/external/{provider}/callback`, Apple Services ID) are unchanged and owner-held.
