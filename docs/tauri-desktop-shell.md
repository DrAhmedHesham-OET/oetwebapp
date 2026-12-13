# Tauri Desktop Shell (`src-tauri/`)

The desktop app is a **Tauri 2** shell that is a **remote-only thin client**: it
loads the live web app (`https://app.oetwithdrhesham.co.uk`) over HTTPS. No
frontend source, .NET backend, or Node renderer is bundled — the installer ships
only the compiled Rust core plus a tiny splash/offline screen.

> Migrated from a prior Electron shell. The Electron pipeline has been fully
> removed; see the repo CHANGELOG / git history for the migration record.

## Architecture

```
oet-desktop (Rust core)
 ├─ WebviewWindow "splash" (640×520, borderless; 0.8.0+)
 │   └─ bundled splash (src-tauri/splash/) → probes reachability, offline/retry/quit
 ├─ WebviewWindow "main" (built hidden on the brand background; 0.8.0+)
 │   ├─ loads https://app.oetwithdrhesham.co.uk directly, in parallel with the probe
 │   └─ bridge calls window_ready after first paint → shown, splash closed (25 s fallback)
 ├─ navigation guard  → HTTPS + trusted origin + Bunny embed hosts; other links → system browser
 ├─ initialization_script → injects window.desktopBridge (inject/desktop-bridge.js)
 ├─ tray (Dashboard / Study Plan / Quit) · deep link (oet-prep://) · single-instance
 └─ updater (tauri-plugin-updater, minisign + VPS latest.json)
```

- The remote URLs come from `src-tauri/desktop-runtime-config.json` (bundled as a
  resource), overridable by `OET_DESKTOP_WEB_URL` / `OET_DESKTOP_API_URL` or a
  userData copy **in dev builds only** — packaged builds ignore overrides (0.7.10),
  otherwise a local page could obtain real video-playback attestations.
- **Offline UX:** if the remote is unreachable at launch, the splash shows a
  "You're offline — Retry" screen and auto-retries on the OS `online` event.
- **Engine gate:** the splash probes for the CSS/JS features the remote
  Next.js 16 + Tailwind v4 app actually needs (Safari 16.4+). macOS ships that
  engine with **Safari**, not with the OS version, so an un-updated Safari would
  otherwise render a half-broken UI. Instead the splash explains how to update
  and offers "Check again", plus a "Continue anyway" escape hatch so a
  misdetection can never permanently block the app. The splash's own CSS is held
  to a stricter Safari 15.0 floor — see `docs/APPLE_COMPATIBILITY_MATRIX.md`.
- No sidecars, no local SQLite, no bundled Node/.NET → near-instant cold start
  and a small installer (Rust shell only).

## Desktop feel (0.8.0, plan 14 Dec 2026)

- **No white flash:** splash window first, main window revealed only after the live app painted (`src/shell.rs`).
- **Window size/position remembered** (`tauri-plugin-window-state`; visible/maximised/fullscreen are applied by the shell, never
  by the plugin, so a hidden window is never shown early). Settings live in `<app_data>/desktop-settings.json`.
- **Close button:** the first X asks once (in-page dialog from the bridge) "keep running in the tray?"; the answer is saved and
  changeable from the tray. A second X while the question is open quits.
- **Tray:** Open, Continue where I left off (last page this run), Dashboard, Study Plan, Recalls, Course Materials, launch at
  login (`tauri-plugin-autostart`, off by default), Ctrl/Cmd+Shift+O global shortcut (`tauri-plugin-global-shortcut`), keep
  running when closed, Check for updates, Open support log folder, Quit. Tooltip shows the unread count; macOS also badges the Dock.
- **Shortcuts (bridge):** Ctrl/Cmd+1-4 Listening/Reading/Writing/Speaking, Ctrl/Cmd+D Dashboard, Ctrl/Cmd+R reload — on hub
  pages only, never inside a test or task. F11 fullscreen. Ctrl/Cmd +/-/0 zoom (native).
- **Reminders:** `DesktopShellBridge` (web) polls `GET /v1/me/desktop/nudges` while the app runs and shows native notifications
  for new unread notifications and the streak reminder, only while the window is in the background. Admin switch
  `desktop.nudges_enabled` (default OFF) and the other `desktop.*` tunables; the learner's own push switch and quiet hours apply.
- **Network drops:** a toast says so; the page is never reloaded automatically (unsaved answers).
- **Startup timing:** one `desktop_startup` analytics event (time to first paint, version, OS).
- **Compile check:** `tauri-desktop-release.yml` with `check_only=true` compiles Windows + macOS and publishes nothing.

## Bridge

`inject/desktop-bridge.js` (registered as `initialization_script`) implements
`window.desktopBridge` with the exact `types/desktop.d.ts` shape, so the frontend
consumers work unchanged. Its conformance test, `src-tauri/__tests__/desktop-bridge-conformance.test.ts`, was deleted 2026-10-08 with the rest of the test code (tag `last-commit-with-tests`).

- Window-state changes are delivered as DOM `CustomEvent`s (no event-plugin
  capability needed by the remote page).
- Speaking-audio blobs cross IPC as base64 and are rehydrated to `ArrayBuffer`s.
- Secrets use the OS keyring (`keyring` crate: Credential Manager / Keychain).

## Security & capabilities (least privilege)

- **Origin lock:** `lib.rs::is_allowed_origin` permits only the bundled splash,
  the trusted HTTPS origin (and same-origin SPA routes), the Bunny player embed
  hosts (`iframe.`/`player.mediadelivery.net`) plus `about:blank`/`about:srcdoc`
  child frames, and — in dev builds — `localhost`. Everything else opens in the
  system browser. **macOS caveat:** wry's WKWebView guard also sees *iframe* loads
  (WebView2 only reports main-frame navigations), so any other cross-origin iframe
  the page embeds (reCAPTCHA, PayPal/Whop checkout, Zoom) is still cancelled and
  opened in the browser on macOS until its host is added here.
- **Screen-capture protection (macOS, 0.7.10):** the window is built
  `content_protected(true)` (NSWindow.sharingType = None) and
  `set_capture_protection(false)` is refused; WKWebView picture-in-picture is
  switched off natively; video fullscreen fills the same window + native window
  fullscreen (`capabilities/app-remote-macos.json`), never WebKit element
  fullscreen (a separate, unprotected NSWindow). Apple documents sharingType as a
  legacy hint that ScreenCaptureKit recorders ignore — only FairPlay DRM reliably
  blacks out video. Windows keeps per-playback WDA_EXCLUDEFROMCAPTURE.
- **CSP** for the bundled splash is set in `tauri.conf.json`
  (`app.security.csp`); `connect-src` allows only the app + API origins for the
  reachability probe.
- **DevTools** are disabled in release (the `devtools` Cargo feature is not on).
- **ACL:** the remote page is semi-trusted. `capabilities/app-remote.json` grants
  it `core:default` plus seven commands: `runtime_info`, `sign_video_challenge`,
  `updater_check`, `updater_install`, `app_relaunch`, `hard_reload` and
  `set_capture_protection`. Each one is justified in that file's description.
  `capabilities/app-remote-macos.json` adds `core:window:allow-set-fullscreen` on
  macOS only. The 16 privileged commands (keyring secrets, offline cache,
  speaking-audio temp files, dropped-file probe, notifications, open-external)
  stay registered (`build.rs` declares them) but are **not** granted to the
  remote origin or to any other capability. `capabilities/dev-localhost.json`
  grants only `runtime_info` and `sign_video_challenge` to the dev server. The
  plan to harden and grant them lives in
  [desktop/NATIVE-CAPABILITIES-PLAN.md](desktop/NATIVE-CAPABILITIES-PLAN.md).

## Dev & build

```bash
# Dev — loads the production URL by default. To target a local web build,
# run `pnpm dev` and set OET_DESKTOP_WEB_URL=http://localhost:3000 first.
pnpm run desktop:dev          # = node scripts/tauri-dev.cjs (cargo run)

# Production bundle — just `tauri build` (no backend/next/node staging).
pnpm run desktop:dist         # = node scripts/tauri-dist.cjs build  → NSIS + dmg
```

## Versions (pinned exact, verified June 2026)

`tauri 2.11.3` · `tauri-build 2.6.3` · `@tauri-apps/cli 2.11.3` · plugins:
`single-instance 2.4.2`, `deep-link 2.4.9`, `notification 2.3.3`, `opener 2.5.4`,
`updater 2.10.1` (no dialog plugin; see `src-tauri/Cargo.toml`). The frontend uses the injected raw-JS bridge,
not `@tauri-apps/api`.

## Updater

Configured in `tauri.conf.json` (`plugins.updater`): minisign `pubkey` +
the production feed at `https://app.oetwithdrhesham.co.uk/desktop/updates/latest.json`.
CI signs updater artifacts with `TAURI_SIGNING_PRIVATE_KEY` and publishes only
the latest desktop build to the VPS. Round-trip test without installing:

```bash
OET_UPDATER_TEST=1 <run the built app>
# logs: "UPDATER-TEST: download+verify finished (signature valid)"
```

## CI

- `.github/workflows/tauri-ci.yml` — Rust gate (fmt, clippy `-D warnings`, test,
  build) on Windows + the bridge conformance test. On macOS it runs **two native
  lanes**, `macos-latest` (Apple Silicon) and `macos-15-intel` (Intel), each
  asserting the runner's real CPU family and the binary's slices — so the
  `x86_64` half of the Universal build is executed, not merely cross-compiled.
  GitHub retires the x86_64 macOS images in August 2027.
- `.github/workflows/tauri-desktop-release.yml` — Windows (NSIS) + macOS (dmg)
  build matrix, checksums, artifact upload, and publish of the latest signed
  feed/installers to the production VPS. On macOS it additionally runs the
  recursive Universal 2 architecture gate and, when Apple secrets are present,
  `codesign` / `stapler` / `spctl` verification of both the `.app` and the
  `.dmg`. **Installers are unsigned unless the `APPLE_*` secrets are set** — see
  the README "Desktop signing" section.
- `.github/workflows/apple-compatibility.yml` — keeps the declared Apple floors
  (`apple-compatibility.json`) consistent with `project.pbxproj`, `Podfile`,
  `Info.plist` and `tauri.conf.json`, and fails if the emitted CSS outgrows the
  declared WebView floor.
