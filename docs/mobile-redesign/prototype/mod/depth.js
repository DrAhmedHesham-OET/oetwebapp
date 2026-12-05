/* Depth, parallax and brand headline moments. Prefix: dp- */
(function () {
  "use strict";
  const OET = window.OET;
  if (!OET) return;
  const $ = OET.$, $$ = OET.$$, vp = OET.viewport, app = $("#app"), topbar = $("#topbar");
  const clamp = (v, a, b) => Math.max(a, Math.min(b, v));

  OET.css(`
/* ---------- depth: tilt, parallax, brand moments ---------- */
@property --dp-scroll { syntax: "<number>"; inherits: false; initial-value: 0; }
@property --dp-glass { syntax: "<number>"; inherits: false; initial-value: 0; }

/* tilt: the parent supplies perspective (origin moved to the active card); the sheen sits above the card background, under its content */
.dp-persp { perspective: 900px; perspective-origin: var(--dp-po, 50% 50%); }
.dp-t { position: relative; isolation: isolate; --dp-sheen: color-mix(in srgb, var(--violet) 16%, transparent); }
.dp-t.feature { --dp-sheen: rgb(255 255 255 / .26); }
.dp-t::before { content: ""; position: absolute; inset: 0; z-index: -1; border-radius: inherit; pointer-events: none; opacity: var(--dp-glow, 0);
  background: radial-gradient(circle 190px at var(--dp-mx, 50%) var(--dp-my, 50%), var(--dp-sheen), transparent); }

/* parallax blooms: the core keyframes own transform, so the scroll drift uses the independent translate property */
.app::before { --dp-scroll: inherit; translate: 0 clamp(-140px, calc(var(--dp-scroll, 0) * -0.18px), 0px); }

/* top bar frosts over as you scroll */
.topbar { backdrop-filter: blur(calc(14px + var(--dp-glass, 0) * 10px)) saturate(1.4); -webkit-backdrop-filter: blur(calc(14px + var(--dp-glass, 0) * 10px)) saturate(1.4); }
.topbar::before, .topbar::after { content: ""; position: absolute; inset: 0; z-index: -1; pointer-events: none; --dp-glass: inherit; }
.topbar::before { background: var(--canvas); opacity: calc(var(--dp-glass, 0) * .45); }
.topbar::after { box-shadow: var(--shadow-lift); opacity: var(--dp-glass, 0); }

/* brand moments. Utilities: .dp-brand (Fraunces headline) and .dp-mesh (drifting colour glow; uses the host's ::before and ::after) */
.dp-brand { font-family: var(--font-brand); font-weight: 600; letter-spacing: -.015em; line-height: 1.15; font-optical-sizing: auto; text-wrap: balance; }
.h1.dp-brand { font-size: 28px; line-height: 1.12; }
@container app (min-width: 900px) { .hello .h1.dp-brand { font-size: 36px; } }
:where(.dp-mesh) { position: relative; isolation: isolate; }
.dp-mesh::before, .dp-mesh::after { content: ""; position: absolute; inset: -10px 0; z-index: -1; border-radius: 999px; pointer-events: none; filter: blur(16px); }
.dp-mesh::before { background: radial-gradient(40% 75% at 20% 50%, color-mix(in srgb, var(--violet) 24%, transparent), transparent 70%),
    radial-gradient(34% 70% at 68% 34%, color-mix(in srgb, var(--blue) 16%, transparent), transparent 70%);
  animation: dp-mesh-a 16s ease-in-out infinite alternate; }
.dp-mesh::after { background: radial-gradient(36% 70% at 52% 78%, color-mix(in srgb, var(--green) 14%, transparent), transparent 70%),
    radial-gradient(30% 64% at 90% 58%, color-mix(in srgb, var(--violet) 14%, transparent), transparent 70%);
  animation: dp-mesh-b 21s ease-in-out infinite alternate; }
.dp-play.dp-mesh::before { animation: dp-glow-in 1.1s ease both, dp-mesh-a 16s ease-in-out infinite alternate; }
.dp-play.dp-mesh::after { animation: dp-glow-in 1.4s ease .15s both, dp-mesh-b 21s ease-in-out infinite alternate; }
/* drift stays within the 16px side gutter (no horizontal scroll at 360px) */
@keyframes dp-mesh-a { 0% { transform: translate3d(-7px, 3px, 0) scale(1); } 50% { transform: translate3d(5px, -5px, 0) scale(1.03); } 100% { transform: translate3d(7px, 2px, 0) scale(.98); } }
@keyframes dp-mesh-b { 0% { transform: translate3d(7px, -3px, 0) scale(1.02); } 100% { transform: translate3d(-7px, 4px, 0) scale(.97); } }
@keyframes dp-glow-in { from { opacity: 0; } }
.dp-w { display: inline-block; }
.dp-play > .dp-w { animation: dp-word .85s var(--spring) both; animation-delay: calc(var(--dp-wi, 0) * 60ms + 120ms); transform-origin: 0 100%; }
@keyframes dp-word { from { opacity: 0; transform: translateY(.55em) rotate(4deg); } }
`);

  /* ---------- tilt ----------
     The core owns `transform` on these cards (.press:active squish, .press:hover lift, .rise entry keyframes), so the
     tilt uses the independent `rotate` and `scale` properties, which compose with it (translate, rotate, scale, then
     transform) instead of overwriting it. `rotate` cannot carry perspective, so the card's parent gets perspective
     900px with its origin moved to the active card's centre (.dp-persp). A small JS spring drives every value, so no
     CSS transition clashes with the core ones, in one rAF loop that sleeps whenever nothing is moving. */
  const TILT = ".hero, .feature, .res-hero, .continue, .skill";
  const K = 240, D = 21; // spring stiffness and damping: quick, with a little overshoot
  const EPS = [0.02, 0.02, 0.004, 0.0004, 0.3, 0.3];
  const tilts = new Map(); // card -> { cur, vel, tgt } as [rotX, rotY, glow, scale, sheenX %, sheenY %]
  let hovered = null, touched = null, raf = 0, last = 0;

  function schedule() { if (!raf) raf = requestAnimationFrame(tick); }

  function aim(s) {
    const r = s.rect, base = s.touch ? 3 : 5;
    const nx = clamp(((s.px - r.left) / (r.width || 1)) * 2 - 1, -1, 1);
    const ny = clamp(((s.py - r.top) / (r.height || 1)) * 2 - 1, -1, 1);
    // Axis (-ny, nx): the edge under the pointer sinks, so the card turns to face it. Long sides get a smaller
    // angle so a wide desktop card's edges travel about as far as a phone card's.
    let ax = -ny * base * Math.min(1, 380 / (r.height || 1)), ay = nx * base * Math.min(1, 380 / (r.width || 1));
    const m = Math.hypot(ax, ay);
    if (m > base) { ax *= base / m; ay *= base / m; }
    s.tgt[0] = ax; s.tgt[1] = ay; s.tgt[2] = s.touch ? 0.6 : 1; s.tgt[3] = s.touch ? 1 : 1.012;
    s.tgt[4] = (nx + 1) * 50; s.tgt[5] = (ny + 1) * 50;
  }

  function paint(el, c) {
    const m = Math.hypot(c[0], c[1]);
    el.style.rotate = m < 0.003 ? "" : (c[0] / m).toFixed(4) + " " + (c[1] / m).toFixed(4) + " 0 " + m.toFixed(3) + "deg";
    el.style.scale = Math.abs(c[3] - 1) < 0.0003 ? "" : c[3].toFixed(4);
    el.style.setProperty("--dp-glow", clamp(c[2], 0, 1).toFixed(3));
    el.style.setProperty("--dp-mx", c[4].toFixed(1) + "%");
    el.style.setProperty("--dp-my", c[5].toFixed(1) + "%");
  }

  function drop(el) {
    tilts.delete(el);
    el.style.rotate = ""; el.style.scale = "";
    el.style.removeProperty("--dp-glow"); el.style.removeProperty("--dp-mx"); el.style.removeProperty("--dp-my");
    if (hovered === el) hovered = null;
    if (touched === el) touched = null;
  }

  function resetAll() {
    if (raf) cancelAnimationFrame(raf);
    raf = 0; last = 0;
    [...tilts.keys()].forEach(drop);
    hovered = null; touched = null;
  }

  function tick(now) {
    raf = 0;
    if (OET.isReduced()) { resetAll(); return; }
    const dt = last ? clamp((now - last) / 1000, 0.004, 0.032) : 1 / 60;
    last = now;
    let moving = false;
    tilts.forEach((s, el) => {
      if (!el.isConnected || !el.closest(".screen.active")) { drop(el); return; }
      if (s.on) aim(s); else { s.tgt[0] = 0; s.tgt[1] = 0; s.tgt[2] = 0; s.tgt[3] = 1; }
      if (s.fresh) { s.cur[4] = s.tgt[4]; s.cur[5] = s.tgt[5]; s.fresh = false; } // sheen appears where the pointer is
      let live = false;
      for (let i = 0; i < 6; i++) {
        s.vel[i] += (K * (s.tgt[i] - s.cur[i]) - D * s.vel[i]) * dt;
        s.cur[i] += s.vel[i] * dt;
        if (Math.abs(s.tgt[i] - s.cur[i]) > EPS[i] || Math.abs(s.vel[i]) > EPS[i] * 4) live = true;
      }
      if (!live) {
        if (!s.on) { drop(el); return; }
        for (let i = 0; i < 6; i++) { s.cur[i] = s.tgt[i]; s.vel[i] = 0; }
      }
      paint(el, s.cur);
      if (live) moving = true;
    });
    if (moving) raf = requestAnimationFrame(tick); else last = 0;
  }

  function activate(el, e, touch) {
    let s = tilts.get(el);
    if (!s) {
      s = { cur: [0, 0, 0, 1, 50, 50], vel: [0, 0, 0, 0, 0, 0], tgt: [0, 0, 0, 1, 50, 50] };
      tilts.set(el, s);
      el.classList.add("dp-t");
    }
    s.on = true; s.touch = touch; s.fresh = s.cur[2] < 0.05;
    s.rect = el.getBoundingClientRect(); s.px = e.clientX; s.py = e.clientY;
    const p = el.parentElement;
    if (p) {
      const pr = p.getBoundingClientRect();
      p.classList.add("dp-persp");
      p.style.setProperty("--dp-po", (s.rect.left - pr.left + s.rect.width / 2).toFixed(1) + "px " + (s.rect.top - pr.top + s.rect.height / 2).toFixed(1) + "px");
    }
    schedule();
  }

  function follow(el, e) { const s = tilts.get(el); if (s) { s.px = e.clientX; s.py = e.clientY; schedule(); } }
  function release(el) { const s = tilts.get(el); if (s) { s.on = false; schedule(); } }
  function unhover() { if (hovered) { release(hovered); hovered = null; } }
  function untouch(e) { if ((!e || (e.pointerType === "touch" && e.isPrimary)) && touched) { release(touched); touched = null; } }

  // the edge under the pointer sinks and can slide out from under it; judge "still on the card" by its untilted box
  function within(el, e) {
    const s = tilts.get(el), r = s && s.rect;
    return !!r && el.isConnected && e.clientX >= r.left && e.clientX <= r.right && e.clientY >= r.top && e.clientY <= r.bottom;
  }

  // a card being swiped, or inside a swiped list (the Practice panel), stays flat: the swipe owns its movement
  const swiping = (el) => !!(el && el.closest("[data-swipe]"));

  // mouse and pen: tilt follows the pointer while hovering
  vp.addEventListener("pointermove", (e) => {
    if (e.pointerType === "touch") {
      if (touched && e.isPrimary) { if (swiping(touched)) { release(touched); touched = null; } else follow(touched, e); }
      return;
    }
    let el = OET.isReduced() ? null : e.target.closest(TILT);
    if (!el && hovered && !OET.isReduced() && within(hovered, e)) el = hovered;
    if (swiping(el)) el = null;
    if (el === hovered) { if (el) follow(el, e); return; }
    unhover();
    if (el) { hovered = el; activate(el, e, false); }
  }, { passive: true });
  vp.addEventListener("pointerleave", (e) => { if (e.pointerType !== "touch") unhover(); });
  // touch: a gentle press-tilt while the finger is down (pointercancel arrives as soon as the page scrolls)
  vp.addEventListener("pointerdown", (e) => {
    if (e.pointerType !== "touch" || !e.isPrimary || OET.isReduced()) return;
    const el = e.target.closest(TILT);
    if (!el) return;
    if (touched && touched !== el) release(touched);
    touched = el; activate(el, e, true);
  }, { passive: true });
  document.addEventListener("pointerup", untouch, true);
  document.addEventListener("pointercancel", untouch, true);
  addEventListener("blur", () => { unhover(); untouch(); });
  // a card left tilted on a screen you navigated away from starts flat when you come back
  ["home", "practice", "mocks", "progress", "results"].forEach((n) => OET.onEnter(n, resetAll));

  /* ---------- parallax blooms and frosted top bar ---------- */
  let sRaf = 0, lastScroll = -1, lastGlass = -1;
  function syncScroll() {
    sRaf = 0;
    const top = Math.max(0, vp.scrollTop);
    const s = OET.isReduced() ? 0 : Math.min(800, Math.round(top)); // CSS clamps the drift at 140px anyway
    if (app && s !== lastScroll) { lastScroll = s; app.style.setProperty("--dp-scroll", String(s)); }
    const g = Math.round(Math.min(1, top / 160) * 40) / 40;
    if (topbar && g !== lastGlass) { lastGlass = g; topbar.style.setProperty("--dp-glass", String(g)); }
  }
  vp.addEventListener("scroll", () => { unhover(); if (!sRaf) sRaf = requestAnimationFrame(syncScroll); }, { passive: true });
  syncScroll();

  OET.onSettings(() => {
    if (OET.isReduced()) { resetAll(); $$(".dp-play").forEach((el) => el.classList.remove("dp-play")); }
    syncScroll();
  });

  /* ---------- brand headline moments ---------- */
  // Wrap each word in a span; spaces stay real text nodes so textContent and line wrapping are unchanged.
  function split(el) {
    if (el.querySelector(":scope > .dp-w")) return true;
    if (el.children.length) return false; // markup from elsewhere: keep it, skip the word reveal
    const words = el.textContent.trim().split(/\s+/).filter(Boolean);
    el.textContent = "";
    words.forEach((w, i) => {
      if (i) el.append(" ");
      const s = document.createElement("span");
      s.className = "dp-w"; s.style.setProperty("--dp-wi", String(i)); s.textContent = w;
      el.append(s);
    });
    return true;
  }

  function brandMoment(el, mesh, size) {
    if (!el || !mesh) return;
    el.classList.add("dp-brand");
    if (size) el.style.fontSize = size;
    mesh.classList.add("dp-mesh");
    el.classList.remove("dp-play"); mesh.classList.remove("dp-play");
    const words = split(el);
    if (OET.isReduced()) return;
    void el.offsetWidth; // restart the reveal on every visit
    if (words) el.classList.add("dp-play");
    mesh.classList.add("dp-play");
  }

  // queued so it runs after every module's enter hooks (one may rewrite the headline text first)
  OET.onEnter("home", () => queueMicrotask(() => {
    const h = $("#homePad > .hello > .h1");
    brandMoment(h, h && h.parentElement);
  }));
  OET.onEnter("results", () => queueMicrotask(() => {
    const b = $('.screen[data-screen="results"] .res-hero > b');
    brandMoment(b, b, "24px");
  }));

  OET.addNote("home", "Headline set in the brand serif over a slow colour glow; its words rise in one by one.");
  OET.addNote("home", "Cards lean toward your pointer with a soft light that follows it, dip gently under your finger, then spring back.");
  OET.addNote("home", "The background colour drifts as you scroll, and the top bar frosts over the further down you go. All of this switches off with Reduce motion.");
  OET.addNote("results", "The result headline gets the brand serif and a soft glow; the score card leans toward your pointer.");
})();
