# App startup "Can't reach" screen: root cause and fix (6 Dec 2026)

## Report

Candidates whose internet works (the website opens in their browser) see
"Can't reach OET with Dr. Hesham ... Try again / Open the web version instead"
in the app. The report says Windows; the screenshot is a phone or tablet.

## Which app shows that screen

The screen in the screenshot is `capacitor-web/error.html`: the **phone and
tablet app** (Capacitor, iOS and Android). The Windows and macOS app (Tauri)
never shows it. Its own screen is `src-tauri/splash/index.html`, titled
"You're offline" with one "Retry" button. So either the candidate was on the
phone/tablet app, or the report mixed two problems. Both screens were fixed.

The Windows download route (`app/api/download/[platform]`) only redirects to
the published desktop installer. Nothing serves the Capacitor build to Windows.

## Root cause 1: phone/tablet app (the screen in the screenshot)

The app loads the live site (`server.url`). If that first page load fails,
Capacitor shows `error.html` from the app's **local** origin. A failed load can
be a short network drop, slow DNS, a TLS problem or (we believe, not confirmed
on a device) an HTTP error page such as a 502/503 while a deploy switches over.

"Try again" called `window.location.reload()`. That reloads the **local error
page itself**. It never asks the server again. One short failure therefore
trapped the candidate on this screen until they force-closed the app. The code
comment claimed reload "re-runs the native launch path"; it does not.

## Root cause 2: Windows/macOS app (likely contributor)

The splash made **one** request to `/api/health` with an **8-second** limit and
showed the offline screen on any failure. It also showed it without trying at
all when `navigator.onLine` was false. That flag can be wrong behind some VPNs
or virtual network adapters. A cold WebView2 start, slow DNS, a proxy or
antivirus HTTPS scanning can push a first request past 8 seconds. There was no
way past the screen except "Retry", which ran the same single 8-second check.

## Fix (commit 919ac297f)

Phone/tablet (`capacitor-web/error.html`):
- "Try again" now goes to the app URL, so it really retries.
- Automatic retries after 2, 5 and 10 seconds (counted on the device and
  reset after 2 minutes). It also reconnects by itself when the network returns.

Windows/macOS (`src-tauri/splash/splash.js`, `index.html`):
- 3 attempts at 15 seconds each, 1.5 s and 4 s apart.
- `navigator.onLine` is a hint only; the request is always tried.
- **Open anyway**: goes straight to the app even if the check failed.
- **Copy details for support**: copies time, platform, `navigator.onLine`, the
  user agent (it includes the WebView2/Edge version) and each attempt's error
  and duration.
- Title changed from "You're offline" to "Can't reach OET with Dr. Hesham".

## Request items: status

| # | Item | Status |
|---|------|--------|
| 1 | Download links serve the latest installer | Not checked against live. The route only redirects; check the live release manifest. |
| 2 | Installed version vs manifest and SHA-256 | Not checked. Needs a candidate's installed version (now in Copy details for Windows/macOS). |
| 3 | Retries, longer timeout, direct navigation fallback | Done (both apps). |
| 4 | WebView2 auto install | Already handled: the NSIS installer uses Tauri's default WebView2 bootstrapper. Without WebView2 the app shows no page at all, not this screen. |
| 5 | DNS, SSL, proxy, firewall, cross-origin | The check uses `no-cors`, so CORS cannot fail it. DNS/TLS/proxy problems now show up in Copy details. Not tested on such networks. |
| 6 | Diagnostics with copy | Done for Windows/macOS. The phone page cannot see the error (Capacitor does not pass it). |
| 7 | Updates reachable when the check fails | Already true: the update check runs in the Rust shell at start-up, separately from the splash. |
| 8 | Fresh install and upgrade tests on Windows 10/11, slow networks | **Not done.** No test was run (owner QA). |

## What candidates need

These files are packed **inside** the apps. Candidates get the fix only after
a new release: `tauri-desktop-release.yml` (Windows/macOS) and
`mobile-release.yml` plus store submission (Android/iOS). Until then:
Windows/macOS candidates can press Retry again; phone/tablet candidates must
fully close and reopen the app (Try again does nothing in the current build).
