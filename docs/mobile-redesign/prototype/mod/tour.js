/* Guided tour module: first-run spotlight coach marks on Home. Prefix: tr- */
(function () {
  "use strict";
  const OET = window.OET;
  if (!OET) return;
  const $ = OET.$, $$ = OET.$$;
  const shell = OET.shell, viewport = OET.viewport;
  const KEY = "tr-done", PAD = 6, GAP = 14;

  OET.registerIcon("tr-compass", '<circle cx="12" cy="12" r="10"/><path d="m16.2 7.8-2.1 6.3-6.3 2.1 2.1-6.3z"/>');

  /* ---------- styles ---------- */
  OET.css(`
.tr-root { position: absolute; inset: 0; z-index: 30; overflow: hidden; touch-action: none; -webkit-user-select: none; user-select: none; -webkit-tap-highlight-color: transparent; }
.tr-root[hidden], .tr-root [hidden] { display: none !important; }
.tr-root.tr-closing { pointer-events: none; }

.tr-spot { position: absolute; left: 0; top: 0; width: 0; height: 0; border-radius: 18px; pointer-events: none; opacity: 0;
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--violet) 85%, transparent), 0 0 0 7px color-mix(in srgb, var(--violet) 16%, transparent), 0 0 0 200vmax color-mix(in srgb, var(--frame) 58%, transparent);
  transition: left .6s var(--spring), top .6s var(--spring), width .6s var(--spring), height .6s var(--spring), border-radius .6s var(--spring), opacity .35s ease; }
.tr-spot.tr-in { opacity: 1; }
.tr-spot.tr-snap { transition: none; }
.tr-spot::after { content: ""; position: absolute; inset: 0; border-radius: inherit; border: 2px solid var(--violet); opacity: 0; }
.tr-spot.tr-live::after { animation: tr-pulse 2.2s var(--spring) .55s infinite; }
@keyframes tr-pulse { 0% { opacity: .8; transform: scale(1); } 70%, 100% { opacity: 0; transform: scale(var(--tr-sx, 1.06), var(--tr-sy, 1.06)); } }
html.reduce-motion .tr-spot::after { display: none; }
@media (prefers-reduced-motion: reduce) { .tr-spot::after { display: none; } }

.tr-bubble { position: absolute; left: 16px; top: 16px; width: min(340px, calc(100% - 32px)); display: grid; gap: 4px; padding: 12px 16px 14px; border-radius: 22px; background: var(--surface); color: var(--ink); border: 1px solid var(--line); box-shadow: var(--shadow-lift); outline: none;
  transform-origin: var(--tr-ox, 50%) var(--tr-oy, 0%); transition: opacity .2s ease, transform .5s var(--bounce); }
.tr-bubble.tr-hide { opacity: 0; transform: scale(.88); pointer-events: none; }
.tr-below { --tr-ox: var(--tr-ax, 50%); --tr-oy: 0%; }
.tr-above { --tr-ox: var(--tr-ax, 50%); --tr-oy: 100%; }
.tr-right { --tr-ox: 0%; --tr-oy: var(--tr-ay, 50%); }
.tr-left { --tr-ox: 100%; --tr-oy: var(--tr-ay, 50%); }

.tr-arrow { position: absolute; width: 14px; height: 14px; border-radius: 3px; background: var(--surface); border: 1px solid var(--line); transform: rotate(45deg); }
.tr-below .tr-arrow { top: -8px; left: calc(var(--tr-ax, 50%) - 7px); border-right-color: transparent; border-bottom-color: transparent; }
.tr-above .tr-arrow { bottom: -8px; left: calc(var(--tr-ax, 50%) - 7px); border-left-color: transparent; border-top-color: transparent; }
.tr-right .tr-arrow { left: -8px; top: calc(var(--tr-ay, 50%) - 7px); border-top-color: transparent; border-right-color: transparent; }
.tr-left .tr-arrow { right: -8px; top: calc(var(--tr-ay, 50%) - 7px); border-bottom-color: transparent; border-left-color: transparent; }

.tr-top { display: flex; align-items: center; gap: 8px; min-height: 28px; }
.tr-tag { display: inline-flex; align-items: center; gap: 6px; font-size: 12px; font-weight: 800; letter-spacing: .08em; text-transform: uppercase; color: var(--violet); }
.tr-count { font-size: 12px; font-weight: 800; color: var(--muted); }
.tr-skip { margin: -8px -6px -8px auto; min-height: 44px; padding: 0 8px; border: 0; border-radius: 12px; background: none; color: var(--muted); font-size: 13px; font-weight: 800; transition: color .2s, background-color .2s; }
@media (hover: hover) { .tr-skip:hover { color: var(--ink); background: var(--surface-2); } }

.tr-title { margin: 2px 0 0; font-size: 18px; font-weight: 800; letter-spacing: -.01em; line-height: 1.25; text-wrap: balance; }
.tr-body { margin: 2px 0 0; font-size: 14.5px; line-height: 1.5; color: var(--muted); text-wrap: pretty; }
.tr-sr { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; }

.tr-foot { display: flex; align-items: center; gap: 8px; margin-top: 10px; }
.tr-dots { flex: 1; min-width: 0; display: flex; align-items: center; gap: 7px; padding-left: 2px; }
.tr-dots i { width: 7px; height: 7px; border-radius: 50%; flex: none; background: var(--line); transition: transform .4s var(--bounce), background-color .25s; }
.tr-dots i.tr-past { background: color-mix(in srgb, var(--violet) 40%, var(--line)); }
.tr-dots i.tr-on { background: var(--violet); transform: scale(1.45); }
.tr-bubble .tr-btn { min-height: 44px; padding: 0 16px; border-radius: 14px; font-size: 14.5px; }
.tr-bubble .tr-next svg { transition: transform .3s var(--bounce); }
@media (hover: hover) { .tr-bubble .tr-next:hover svg { transform: translateX(2px); } }
`);

  /* ---------- steps ---------- */
  function vis(el) { if (!el) return false; const r = el.getBoundingClientRect(); return r.width > 0 && r.height > 0; }
  // first selector whose element is on screen (tab bar on phones, sidebar on desktop)
  function pick() { for (let i = 0; i < arguments.length; i++) { const el = $(arguments[i]); if (vis(el)) return el; } return null; }

  const STEPS = [
    { id: "continue", find: () => pick('.screen[data-screen="home"] .continue'),
      title: "Pick up where you left off", body: "Your last paper is saved at the exact question. Tap the card to jump straight back in." },
    { id: "plan", find: () => pick("#tasks"),
      title: "Today's plan", body: "Tick a task, or swipe it right to complete and left to snooze. Press and hold a task for more options." },
    { id: "practice", find: () => pick('#shell > .tabbar [data-nav="practice"]', '#shell > .sidebar [data-nav="practice"]'),
      title: "All four sub-tests live here", body: "Listening, Reading, Writing and Speaking: full exams, single parts and every paper you have tried." },
    { id: "more", find: () => pick("#shell > .tabbar [data-more]", "#shell > .sidebar [data-more]"),
      title: "Recalls, videos, classes and settings", body: "They sit under More so Home stays focused. Your profile and billing are there too." },
    { id: "ai", find: () => pick("#shell > .fab"),
      title: "Ask the AI companion anything", body: "Stuck on a phrase or a Writing criterion? Ask in plain words, any time." },
    { id: "bell", find: () => pick("#bellBtn"),
      title: "Feedback and reminders arrive here", body: "Tutor feedback on your letters, new results and study reminders. A red dot means something new." }
  ];

  /* ---------- overlay ---------- */
  const root = document.createElement("div");
  root.className = "tr-root";
  root.hidden = true;
  root.setAttribute("role", "dialog");
  root.setAttribute("aria-modal", "true");
  root.setAttribute("aria-label", "Guided tour");
  root.setAttribute("aria-describedby", "tr-body");
  root.innerHTML =
    '<div class="tr-spot" aria-hidden="true"></div>' +
    '<div class="tr-bubble tr-hide tr-below" tabindex="-1">' +
      '<span class="tr-arrow" aria-hidden="true"></span>' +
      '<div class="tr-top"><span class="tr-tag">' + OET.icon("tr-compass", 15) + 'Quick tour</span><span class="tr-count tnum" aria-hidden="true"></span>' +
        '<button class="tr-skip" type="button">Skip tour</button></div>' +
      '<div class="tr-copy" aria-live="polite"><span class="tr-sr"></span><h2 class="tr-title" id="tr-title"></h2><p class="tr-body" id="tr-body"></p></div>' +
      '<div class="tr-foot"><span class="tr-dots" aria-hidden="true"></span>' +
        '<button class="btn ghost tr-btn tr-back" type="button">Back</button>' +
        '<button class="btn primary tr-btn tr-next" type="button"></button></div>' +
    "</div>";
  shell.append(root);
  const spot = $(".tr-spot", root), bubble = $(".tr-bubble", root);
  const countEl = $(".tr-count", root), srEl = $(".tr-sr", root), titleEl = $(".tr-title", root), bodyEl = $(".tr-body", root), dots = $(".tr-dots", root);
  const skipBtn = $(".tr-skip", root), backBtn = $(".tr-back", root), nextBtn = $(".tr-next", root);

  let open = false, seq = 0, idx = 0, steps = [], lastFocus = null;
  let hideT = 0, autoT = 0, settleRaf = 0, rafId = 0, rafFull = false, autoTried = false, doneMem = false;

  function isDone() { if (doneMem) return true; try { return localStorage.getItem(KEY) === "1"; } catch (e) { return false; } }
  function markDone() { doneMem = true; try { localStorage.setItem(KEY, "1"); } catch (e) {} }
  function clamp(v, a, b) { return Math.max(a, Math.min(b, v)); }

  /* ---------- geometry ---------- */
  function rel(el) {
    const s = shell.getBoundingClientRect(), r = el.getBoundingClientRect();
    return { x: r.left - s.left, y: r.top - s.top, w: r.width, h: r.height, W: s.width, H: s.height };
  }
  function radius(el) { return Math.max(16, (parseFloat(getComputedStyle(el).borderTopLeftRadius) || 0) + PAD); }
  function setSpot(R, pad, rad) {
    const w = R.w + pad * 2, h = R.h + pad * 2;
    spot.style.left = (R.x - pad) + "px"; spot.style.top = (R.y - pad) + "px";
    spot.style.width = w + "px"; spot.style.height = h + "px";
    spot.style.borderRadius = rad + "px";
    // the pulse ring grows about 12px on every side, whatever the target's shape
    spot.style.setProperty("--tr-sx", (1 + 24 / Math.max(1, w)).toFixed(3));
    spot.style.setProperty("--tr-sy", (1 + 24 / Math.max(1, h)).toFixed(3));
  }
  // first appearance: snap to a wide hole, then close in on the target
  function iris(R, el) {
    spot.classList.add("tr-snap"); spot.classList.remove("tr-in");
    setSpot(R, PAD + 48, radius(el) + 48);
    void spot.offsetWidth;
    spot.classList.remove("tr-snap"); spot.classList.add("tr-in");
    setSpot(R, PAD, radius(el));
  }
  function placeBubble(R) {
    const W = R.W, H = R.H, M = 16, V = 12;
    const t = { l: R.x - PAD, t: R.y - PAD, r: R.x + R.w + PAD, b: R.y + R.h + PAD };
    const bw = bubble.offsetWidth, bh = bubble.offsetHeight, cx = (t.l + t.r) / 2, cy = (t.t + t.b) / 2;
    let side;
    if (W >= 900 && t.r + GAP + bw + M <= W) side = "right";
    else if (W >= 900 && t.l - GAP - bw - M >= 0) side = "left";
    else if (H - t.b - GAP - V >= bh) side = "below";
    else if (t.t - GAP - V >= bh) side = "above";
    else side = H - t.b >= t.t ? "below" : "above";
    let x, y;
    if (side === "right" || side === "left") {
      x = side === "right" ? t.r + GAP : t.l - GAP - bw;
      y = clamp(cy - bh / 2, V, H - bh - V);
    } else {
      x = clamp(cx - bw / 2, M, W - bw - M);
      y = clamp(side === "below" ? t.b + GAP : t.t - GAP - bh, V, H - bh - V);
    }
    ["above", "below", "left", "right"].forEach((s) => bubble.classList.toggle("tr-" + s, s === side));
    bubble.style.left = Math.round(x) + "px";
    bubble.style.top = Math.round(y) + "px";
    bubble.style.setProperty("--tr-ax", Math.round(clamp(cx - x, 24, bw - 24)) + "px");
    bubble.style.setProperty("--tr-ay", Math.round(clamp(cy - y, 24, bh - 24)) + "px");
  }
  // Scrolls a Home target into the part of the viewport the tab bar does not cover. Returns the scroll goal, or null.
  function ensureVisible(el) {
    if (!el || !viewport.contains(el)) return null;
    const vr = viewport.getBoundingClientRect(), r = el.getBoundingClientRect();
    const bar = $("#shell > .tabbar"), br = bar && bar.getClientRects().length ? bar.getBoundingClientRect() : null;
    const top = vr.top + 12, bottom = Math.min(vr.bottom, br ? br.top : vr.bottom) - 12;
    // stay put only if the bubble also fits above or below; otherwise short phones get the bubble on top of the target
    const need = Math.max(bubble.offsetHeight, 220) + GAP + PAD + 12;
    if (r.top >= top && r.bottom <= bottom && (vr.bottom - r.bottom >= need || r.top - vr.top >= need)) return null;
    // align the target near the top so the bubble gets the most room below it
    const goal = Math.round(clamp(viewport.scrollTop + r.top - top, 0, viewport.scrollHeight - viewport.clientHeight));
    if (Math.abs(goal - viewport.scrollTop) < 2) return null;
    viewport.scrollTo({ top: goal, behavior: OET.isReduced() ? "auto" : "smooth" });
    return goal;
  }
  function settle(s, goal, cb) {
    cancelAnimationFrame(settleRaf);
    const t0 = performance.now();
    let last = NaN, still = 0;
    const tick = () => {
      settleRaf = 0;
      if (s !== seq || !open) return;
      if (OET.current() !== "home") { close(false, true); return; }
      const y = viewport.scrollTop;
      still = Math.abs(y - last) < 0.5 ? still + 1 : 0; last = y;
      if (Math.abs(y - goal) < 2 || still > 8 || performance.now() - t0 > 1000) cb();
      else settleRaf = requestAnimationFrame(tick);
    };
    settleRaf = requestAnimationFrame(tick);
  }

  /* ---------- rendering ---------- */
  function render() {
    const st = steps[idx], n = steps.length, last = idx === n - 1;
    countEl.textContent = (idx + 1) + " of " + n;
    srEl.textContent = "Step " + (idx + 1) + " of " + n + ". ";
    titleEl.textContent = st.title;
    bodyEl.textContent = st.body;
    if (dots.childElementCount !== n) dots.innerHTML = "<i></i>".repeat(n);
    Array.prototype.forEach.call(dots.children, (d, k) => { d.className = k === idx ? "tr-on" : k < idx ? "tr-past" : ""; });
    backBtn.hidden = idx === 0;
    skipBtn.hidden = last;
    nextBtn.innerHTML = "<span>" + (last ? "Done" : "Next") + "</span>" + OET.icon(last ? "check" : "right", 18);
  }
  function focusIn() {
    const a = document.activeElement;
    if (!a || !root.contains(a) || a.hidden) bubble.focus({ preventScroll: true });
  }
  // Follows the target; the bubble only moves while it is showing (it is re-placed before every reveal).
  function place(force) {
    if (!open || !steps.length) return;
    if (OET.current() !== "home") { close(false, true); return; }
    const el = steps[idx] && steps[idx].find();
    if (!el) return;
    const R = rel(el);
    setSpot(R, PAD, radius(el));
    if (force || !bubble.classList.contains("tr-hide")) placeBubble(R);
  }
  function refresh() {
    if (!open || !steps.length) return;
    if (OET.current() !== "home") { close(false, true); return; }
    const id = steps[idx] && steps[idx].id;
    const now = STEPS.filter((st) => st.find());
    if (!now.length) { close(false, true); return; }
    steps = now;
    const j = steps.findIndex((st) => st.id === id);
    idx = j >= 0 ? j : Math.min(idx, steps.length - 1);
    render();
    ensureVisible(steps[idx].find());
    place(false);
    focusIn();
  }
  function schedule(full) {
    if (!open) return;
    rafFull = rafFull || full;
    if (rafId) return;
    rafId = requestAnimationFrame(() => { rafId = 0; const f = rafFull; rafFull = false; if (f) refresh(); else place(false); });
  }

  function show(i, first) {
    if (!open) return;
    const s = ++seq;
    cancelAnimationFrame(settleRaf); settleRaf = 0;
    idx = clamp(i, 0, steps.length - 1);
    let el = steps[idx] && steps[idx].find();
    if (!el) {
      steps = STEPS.filter((st) => st.find());
      if (!steps.length) { close(false, true); return; }
      idx = Math.min(idx, steps.length - 1);
      el = steps[idx].find();
    }
    bubble.classList.add("tr-hide");
    spot.classList.remove("tr-live");
    const goal = ensureVisible(el);
    if (!first) setSpot(rel(el), PAD, radius(el)); // start gliding now; the scroll listener keeps it on target
    const land = () => {
      if (s !== seq || !open) return;
      if (OET.current() !== "home") { close(false, true); return; }
      const t = steps[idx] && steps[idx].find();
      if (!t) { show(idx, first); return; }
      render();
      const R = rel(t);
      if (first) iris(R, t); else setSpot(R, PAD, radius(t));
      placeBubble(R);
      void spot.offsetWidth;
      spot.classList.add("tr-live");
      const reveal = () => { if (s === seq && open) { bubble.classList.remove("tr-hide"); focusIn(); } };
      if (OET.isReduced()) reveal(); else setTimeout(reveal, first ? 240 : 90);
      // re-measure once Home's entrance animations have settled
      setTimeout(() => { if (s === seq && open) place(false); }, 520);
    };
    if (goal != null) settle(s, goal, land);
    else if (first || OET.isReduced()) land();
    else setTimeout(land, 150); // let the old bubble fade before its text changes
  }

  /* ---------- open / close ---------- */
  function startTour() {
    clearTimeout(autoT); autoT = 0;
    autoTried = true; // auto-start at most once per session, even if this run is interrupted
    if (open) { if (steps.length) show(0); return; }
    hookLeaves();
    open = true; steps = []; idx = 0;
    const s = ++seq;
    clearTimeout(hideT); hideT = 0;
    root.classList.remove("tr-closing");
    const a = document.activeElement;
    lastFocus = a && a !== document.body && !root.contains(a) ? a : null;
    OET.closeActions(); OET.closeSheet();
    const wasHome = OET.current() === "home";
    OET.go("home");
    root.hidden = false;
    spot.className = "tr-spot tr-snap";
    bubble.classList.add("tr-hide");
    bubble.focus({ preventScroll: true });
    setTimeout(() => {
      if (s !== seq || !open) return;
      if (OET.current() !== "home") { close(false, true); return; }
      steps = STEPS.filter((st) => st.find());
      if (!steps.length) { close(false, true); return; }
      show(0, true);
    }, wasHome ? 0 : OET.isReduced() ? 60 : 450);
  }
  // finished: Done pressed. silent: interrupted by navigation (not marked done, no toast).
  function close(finished, silent) {
    if (!open) return;
    open = false; seq++;
    cancelAnimationFrame(settleRaf); settleRaf = 0;
    cancelAnimationFrame(rafId); rafId = 0; rafFull = false;
    if (!silent) markDone();
    root.classList.add("tr-closing"); // taps reach the app while the dim fades out
    bubble.classList.add("tr-hide");
    spot.classList.remove("tr-live", "tr-in");
    const st = steps[idx], el = st && st.find();
    if (el && !OET.isReduced()) setSpot(rel(el), PAD + 40, radius(el) + 40); // iris out
    clearTimeout(hideT);
    hideT = setTimeout(() => { hideT = 0; if (!open) root.hidden = true; }, OET.isReduced() ? 0 : 420);
    const f = lastFocus; lastFocus = null;
    if (root.contains(document.activeElement)) document.activeElement.blur();
    if (f && f.isConnected && !f.closest(".sheet") && f.getClientRects().length) f.focus({ preventScroll: true });
    if (!silent) {
      // the core toast does not wrap, so keep these short enough for a 360px phone
      const msg = finished ? "Tour done. Replay it from More" : "Tour skipped. Replay it from More";
      setTimeout(() => OET.toast(msg), OET.isReduced() ? 0 : 280);
    }
  }
  function next(viaSwipe) {
    if (!open || !steps.length) return;
    if (idx >= steps.length - 1) { finish(); return; }
    if (!viaSwipe) OET.cue("tap");
    show(idx + 1);
  }
  function back(viaSwipe) {
    if (!open || !steps.length || idx <= 0) return;
    if (!viaSwipe) OET.cue("tap");
    show(idx - 1);
  }
  function finish() {
    OET.cue("success");
    OET.burst(nextBtn, { particleCount: 70, spread: 80, startVelocity: 30 });
    close(true);
  }
  function skip() { OET.cue("tap"); close(false); }
  function nudge() {
    if (OET.isReduced() || typeof bubble.animate !== "function" || bubble.classList.contains("tr-hide")) return;
    bubble.animate([{ transform: "none" }, { transform: "translateX(-6px)" }, { transform: "translateX(5px)" }, { transform: "translateX(-2px)" }, { transform: "none" }], { duration: 380, easing: "ease-out" });
  }

  /* ---------- input (bound once) ---------- */
  nextBtn.addEventListener("click", () => next());
  backBtn.addEventListener("click", () => back());
  skipBtn.addEventListener("click", skip);
  // tap inside the spotlight moves on; tap on the dimmed area nudges the bubble
  root.addEventListener("click", (e) => {
    if (!open || bubble.contains(e.target)) return;
    const r = spot.getBoundingClientRect();
    if (steps.length && spot.classList.contains("tr-in") && e.clientX >= r.left && e.clientX <= r.right && e.clientY >= r.top && e.clientY <= r.bottom) next();
    else nudge();
  });
  OET.swipeable(bubble, {
    onLeft: () => next(true),
    onRight: () => back(true),
    // hand transitions back to the stylesheet now, so the step change still fades and the bubble springs back
    onEnd: () => { bubble.style.transition = ""; }
  });
  function trap(e) {
    // stop it too, so another layer's Tab trap (the level-up dialog sits under the tour) cannot pull focus out
    e.preventDefault(); e.stopPropagation();
    const f = [skipBtn, backBtn, nextBtn].filter((b) => !b.hidden);
    const i = f.indexOf(document.activeElement);
    const j = e.shiftKey ? (i <= 0 ? f.length - 1 : i - 1) : (i + 1) % f.length;
    f[j].focus();
  }
  // Capture phase, so Escape and the arrows do not also reach the core or other modules while the tour is open.
  document.addEventListener("keydown", (e) => {
    if (!open) return;
    const k = e.key;
    if (k === "Tab") { trap(e); return; }
    const onBtn = !!(e.target && e.target.closest && e.target.closest("button"));
    let act = null;
    if (k === "Escape") act = skip;
    else if (k === "ArrowRight" || (k === "Enter" && !onBtn)) act = next;
    else if (k === "ArrowLeft") act = back;
    if (!act) return;
    e.preventDefault(); e.stopPropagation();
    if (!e.repeat) act();
  }, true);
  viewport.addEventListener("scroll", () => schedule(false), { passive: true });
  if (typeof ResizeObserver === "function") new ResizeObserver(() => schedule(true)).observe(shell);
  else addEventListener("resize", () => schedule(true));

  /* ---------- auto-start once, replay from More and the toolbar ---------- */
  OET.onEnter("home", () => {
    if (autoTried || open || isDone()) return;
    clearTimeout(autoT);
    autoT = setTimeout(() => {
      autoT = 0;
      if (autoTried || open || isDone() || OET.current() !== "home") return;
      if (shell.querySelector(".sheet.open, .mv-lvl.mv-open, #homePad.skel")) return;
      startTour();
    }, 1200);
  });
  // Leaving Home by any route ends the tour quietly. Hooked on each start, so screens registered late are covered too.
  const hooked = new Set(["home"]);
  function hookLeaves() {
    $$(".screen[data-screen]").forEach((sec) => {
      const n = sec.dataset.screen;
      if (hooked.has(n)) return;
      hooked.add(n);
      OET.onEnter(n, () => { if (open) close(false, true); });
    });
  }

  OET.startTour = startTour;
  OET.addJumpChip("Guided tour", () => startTour());
  OET.addMoreItem({ label: "Take the tour", icon: "tr-compass", tone: "blue", onClick: startTour });

  OET.addNote("home", "First visit opens a short guided tour: a spotlight glides between Continue, Today's plan, the tabs, the AI companion and notifications.");
  OET.addNote("home", "Move through it with Next, a swipe on the card, a tap on the highlight or the arrow keys; Esc skips. Replay it any time from More.");
})();
