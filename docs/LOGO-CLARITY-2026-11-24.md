# Logo clarity fix (owner brief 23 Nov 2026)

Brief: `OET_Logo_Clarity_Enhancement_Developer_Brief_23Nov2026.pdf` (sign-in, sign-up, admin sidebar and every shared brand placement).

## Root cause (measured on production, 24 Nov 2026)

1. **Low-resolution source.** Every placement used `public/brand/oet-with-dr-hesham-logo.png` at **400 x 200 px**; the artwork itself
   fills only about 385 x 99 px of it. The sign-in page shows it at up to 380 CSS px wide, the learner/admin sidebar at 240 CSS px,
   the top bar at 176 CSS px. On a 2x screen the browser had to enlarge it about 2x: the soft emblem edges and the blurred
   "with DR AHMED HESHAM" line in the brief's screenshots.
2. **Lossy re-encode.** `next/image` served it through `/_next/image?...&q=75` (WebP at quality 75), which adds ringing to the thin
   lettering and gradient edges.
3. **Wrong intrinsic size.** The sign-in shell and the sidebar declared it as 400 x 140 (the file is 2:1).
4. **Transform on the link.** The sidebar and top-bar logo links had `pressable`, which moves the logo by 1 px on hover; at 125%/150%
   zoom that is a fractional device-pixel offset that resamples the logo.

## Correction

- **Asset:** `public/brand/oet-with-dr-hesham-logo.png` (same path, served at `/brand/oet-with-dr-hesham-logo.png`), now a
  **1200 x 600 transparent PNG = 3.16x the largest display size (380 CSS px)**, built by downscaling from the 2000 x 2000 brand
  master `public/brand/oet-square-logo.png` (the master every app icon is generated from). Emblem, "OET" and the tagline are each
  placed in exactly the box they occupy in the approved 400 x 200 lock-up, with their own aspect ratio kept (no stretching).
  Nothing was upscaled, sharpened, traced or redrawn. Check: downscaled back to 400 x 200 the new file differs from the approved
  logo by about 2 of 255 per channel on average (over white and over the sign-in lavender).
- **Rendering:** all six placements (`components/auth/auth-screen-shell.tsx` = sign-in/sign-up/password screens,
  `components/layout/sidebar.tsx` = learner and admin sidebar, `components/layout/top-nav.tsx`, `components/auth/auth-guard.tsx`,
  `app/catalog/page.tsx`, `components/webinars/webinar-ui.tsx`) declare the true 1200 x 600 size and use `unoptimized`, so the
  browser receives the PNG unchanged and only downscales it. Existing CSS heights/widths, `w-auto`/`h-auto` and `object-fit: contain`
  are unchanged, so layout, alignment and spacing stay the same.
- **No stale copy:** the server sends `Cache-Control: public, max-age=0` and the service worker is network-first for images, so the
  next page load fetches the new file.

- **Invoice PDF (owner request 24 Nov 2026):** `backend/src/OetLearner.Api/Assets/oet-with-dr-hesham-logo.png` (embedded resource used
  by `InvoicePdfService`) is the same 1200 x 600 file. The header box is 68 pt tall and QuestPDF keeps images at 288 dpi, so the
  logo is stored in the PDF at about 544 x 272 px instead of 400 x 200. Invoices are drawn on every download, so old invoices get it too.

- **App and store icons (owner request 24 Nov 2026):** `scripts/generate-all-app-icons.py` rebuilds the Play Store listing icon,
  the iOS icon, every Android launcher icon and the desktop icons (PNG, .ico, .icns) from the master. Fixed: faint grey smudges
  from the master's white box (up to 6/255, removed), the Play/desktop icons' transparent corners around a white box (now one white
  square), and the Android adaptive icon, whose tagline was cut by round launchers (it now fits the 66 dp safe circle). Below 128 px
  the desktop icons use the emblem only, like the web favicon, because the tagline cannot be read there. Web/PWA icons were already
  clean and are unchanged. Released 24 Nov 2026: Android 1.4.23/18, desktop 0.7.15, iOS build uploaded to App Store
  Connect (App Review submission is manual); the Play listing icon is live (release `R-2026-11-24-ICONS`).

## Not done / needs the owner

- **Vector SVG (brief item 1, check A1):** no vector master exists in this repository, the website repository or this workstation
  (searched for .svg/.ai/.eps/.pdf logo files). **Owner decision (24 Nov 2026): no SVG exists; the 1200 x 600 PNG is the final
  asset** (brief item 4 fallback). Do not trace or redraw the logo into an SVG.
- Browser coverage beyond Chrome (Edge, Safari, a phone browser) and the 100% sign-off are owner QA.
