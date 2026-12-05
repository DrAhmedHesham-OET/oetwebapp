/* Gestures module: swipe and long-press quick actions for Home tasks, Practice and the Reading exam. Prefix: gs- */
(function () {
  "use strict";
  const OET = window.OET;
  if (!OET) return;
  const $ = OET.$, $$ = OET.$$;

  const SKILLS = ["listening", "reading", "writing", "speaking"];
  const NAMES = { listening: "Listening", reading: "Reading", writing: "Writing", speaking: "Speaking" };
  const CORE_SCREENS = ["signin", "home", "practice", "mocks", "progress", "reading", "writing", "results"];
  const SPRING = "cubic-bezier(.22,1,.36,1)", BOUNCE = "cubic-bezier(.34,1.56,.64,1)";
  const TIMES = [["Early evening", "18:00", "gs-sun", "amber"], ["After dinner", "19:30", "clock", "blue"], ["Before bed", "21:30", "gs-moon", ""]];
  const GOALS = [[350, "Grade B pass mark", "green"], [400, "Grade B, safer margin", "blue"], [450, "Grade A", ""]];

  function load(k, d) { try { const v = JSON.parse(localStorage.getItem(k)); return v == null ? d : v; } catch (e) { return d; } }
  function save(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch (e) {} }
  const wide = () => OET.shell.clientWidth >= 900;
  // An open sheet, the guided tour, a level-up overlay or a refresh would cover a hint (read-only peek at their classes).
  const busy = () => !!OET.shell.querySelector(".sheet.open, .tr-root:not([hidden]), .mv-lvl.mv-open, #homePad.skel");
  const motion = (el) => !!el && typeof el.animate === "function" && !OET.isReduced();
  const hasScreen = (n) => !!$('.screen[data-screen="' + n + '"]');
  // Let the action sheet start sliding away before the list animates underneath it.
  const later = (fn) => setTimeout(fn, OET.isReduced() ? 0 : 240);

  /* ---------- icons ---------- */
  OET.registerIcon("gs-play", '<path d="M7 4.5v15l12-7.5z"/>');
  OET.registerIcon("gs-bookmark", '<path d="M19 21l-7-4-7 4V5a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2z"/>');
  OET.registerIcon("gs-share", '<circle cx="18" cy="5" r="3"/><circle cx="6" cy="12" r="3"/><circle cx="18" cy="19" r="3"/><path d="m8.6 13.5 6.8 4M15.4 6.5l-6.8 4"/>');
  OET.registerIcon("gs-eyeoff", '<path d="M9.9 4.24A9.1 9.1 0 0 1 12 4c7 0 10 8 10 8a13.2 13.2 0 0 1-1.67 2.68"/><path d="M6.61 6.61A13.5 13.5 0 0 0 2 12s3 8 10 8a9.7 9.7 0 0 0 5.39-1.61"/><path d="M14.12 14.12a3 3 0 1 1-4.24-4.24"/><path d="m2 2 20 20"/>');
  OET.registerIcon("gs-target", '<circle cx="12" cy="12" r="9"/><circle cx="12" cy="12" r="5"/><circle cx="12" cy="12" r="1"/>');
  OET.registerIcon("gs-moon", '<path d="M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9z"/>');
  OET.registerIcon("gs-sun", '<circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M6.34 17.66l-1.41 1.41M19.07 4.93l-1.41 1.41"/>');
  OET.registerIcon("gs-hourglass", '<path d="M5 22h14M5 2h14"/><path d="M17 22v-4.17a2 2 0 0 0-.59-1.42L12 12l-4.41 4.41A2 2 0 0 0 7 17.83V22"/><path d="M7 2v4.17a2 2 0 0 0 .59 1.42L12 12l4.41-4.41A2 2 0 0 0 17 6.17V2"/>');
  OET.registerIcon("gs-swipe", '<path d="M3 12h18"/><path d="m7 8-4 4 4 4"/><path d="m17 8 4 4-4 4"/>');

  /* ---------- styles ---------- */
  OET.css(`
.gs-clip { overflow-x: clip; }
.gs-gone { display: none !important; }

.gs-tasks { position: relative; isolation: isolate; }
.gs-reveal { position: absolute; left: 0; top: 0; z-index: -1; border-radius: 18px; display: flex; align-items: center; justify-content: space-between; padding: 0 20px; font-size: 13px; font-weight: 800; letter-spacing: .01em; pointer-events: none; opacity: 0; transition: opacity .25s, background-color .2s, color .2s; }
.gs-reveal.gs-on { opacity: 1; }
.gs-reveal[data-gs-dir="right"] { background: var(--green-soft); color: var(--green); }
.gs-reveal[data-gs-dir="left"] { background: var(--amber-soft); color: var(--amber); }
.gs-reveal[data-gs-dir="right"][data-gs-armed] { background: var(--green); color: var(--surface); }
.gs-reveal[data-gs-dir="left"][data-gs-armed] { background: var(--amber); color: var(--surface); }
.gs-rv { display: inline-flex; align-items: center; gap: 8px; visibility: hidden; opacity: var(--gs-p, 0); transform: translateX(calc((1 - var(--gs-p, 0)) * var(--gs-o, 0px))); }
.gs-rv-done { --gs-o: -12px; }
.gs-rv-snooze { --gs-o: 12px; }
.gs-reveal[data-gs-dir="right"] .gs-rv-done, .gs-reveal[data-gs-dir="left"] .gs-rv-snooze { visibility: visible; }
.gs-rv svg { transition: transform .35s var(--bounce); }
.gs-reveal[data-gs-armed] .gs-rv svg { transform: scale(1.25) rotate(-6deg); }

.gs-hint { position: absolute; left: 50%; top: 0; z-index: 6; width: max-content; max-width: calc(100% - 32px); display: flex; align-items: center; gap: 8px; padding: 6px 14px 6px 6px; border-radius: 99px; background: var(--ink); color: var(--canvas); font-size: 13px; font-weight: 800; line-height: 1.3; box-shadow: var(--shadow-lift); pointer-events: none; opacity: 0; transform: translate(-50%, 8px) scale(.92); transition: opacity .25s, transform .5s var(--bounce); }
.gs-hint.gs-show { opacity: 1; transform: translate(-50%, 0) scale(1); }
.gs-hint-hand { width: 28px; height: 28px; border-radius: 50%; flex: none; display: grid; place-items: center; background: var(--violet); color: var(--on-violet); }
.gs-hint-hand svg { animation: gs-sway 1.6s ease-in-out infinite; }
@keyframes gs-sway { 0%, 100% { transform: translateX(0); } 30% { transform: translateX(-3px); } 65% { transform: translateX(3px); } }

.gs-snack { position: absolute; left: 16px; right: 84px; bottom: calc(92px + env(safe-area-inset-bottom, 0px)); z-index: 7; display: flex; align-items: center; gap: 10px; min-height: 56px; padding: 6px 6px 6px 14px; border-radius: 18px; background: var(--ink); color: var(--canvas); box-shadow: var(--shadow-lift); font-size: 14px; font-weight: 700; line-height: 1.35; overflow: hidden; opacity: 0; transform: translateY(24px) scale(.96); transition: opacity .25s, transform .5s var(--spring); }
.gs-snack.gs-show { opacity: 1; transform: none; }
.gs-snack-ic { display: grid; place-items: center; flex: none; opacity: .8; }
.gs-snack-t { flex: 1; min-width: 0; }
.gs-undo { flex: none; display: inline-flex; align-items: center; gap: 6px; min-height: 44px; padding: 0 14px; border: 0; border-radius: 13px; background: color-mix(in srgb, var(--canvas) 14%, transparent); color: var(--lavender); font-weight: 800; font-size: 14px; transition: transform .2s var(--spring), background .2s; }
.gs-undo:active { transform: scale(.94); }
@media (hover: hover) { .gs-undo:hover { background: color-mix(in srgb, var(--canvas) 24%, transparent); } }
.gs-snack-bar { position: absolute; left: 0; right: 0; bottom: 0; height: 3px; background: var(--violet); transform-origin: left center; animation: gs-drain 4s linear forwards; }
@keyframes gs-drain { to { transform: scaleX(0); } }
@container app (min-width: 900px) { .gs-snack { left: auto; right: 24px; bottom: 24px; width: 380px; } }

.gs-saved { width: 24px; height: 24px; flex: none; display: grid; place-items: center; color: var(--violet); }
.gs-saved svg { fill: currentColor; }
.gs-goal { justify-self: start; max-width: 100%; padding: 3px 9px; border-radius: 99px; background: var(--lavender); color: var(--violet); font-size: 12px; font-weight: 800; line-height: 1.35; }
.gs-goal.gs-met { background: var(--green-soft); color: var(--green); }

.screen.gs-untimed .timer { color: var(--muted); border-color: var(--line); animation: none; }
.screen.gs-untimed .timer > span { display: none; }
.screen.gs-untimed .timer::after { content: "Untimed"; }
`);

  /* ---------- swipe wrapper: haptic tick when a swipe arms, hides any hint ---------- */
  function swipe(el, o) {
    let was = false;
    OET.swipeable(el, {
      onMove: (dx) => {
        hideHint();
        if (nudgeAnim) { nudgeAnim.cancel(); nudgeAnim = null; } // a running demo nudge would freeze the drag
        const armed = el.dataset.swipe === "left" || el.dataset.swipe === "right";
        if (armed && !was) OET.cue("tap");
        was = armed;
        if (o.onMove) o.onMove(dx, armed);
      },
      onLeft: o.onLeft,
      onRight: o.onRight,
      onEnd: (dx) => { was = false; if (o.onEnd) o.onEnd(dx); }
    });
  }

  /* ---------- one-time hints ---------- */
  let hintEl = null, hintT = 0, hintAt = 0;
  function hideHint() {
    clearTimeout(hintT); hintT = 0;
    const h = hintEl; hintEl = null;
    if (!h) return;
    h.classList.remove("gs-show");
    setTimeout(() => h.remove(), 400);
  }
  function queueHint(screen, key, delay, fn) {
    if (load(key, false) || wide()) return;
    clearTimeout(hintT);
    hintT = setTimeout(() => { hintT = 0; if (OET.current() === screen && !wide() && !busy()) fn(); }, delay);
  }
  // Lives in the shell (not the card) so section stacking contexts cannot cover it.
  function showHint(key, target, text, below) {
    if (!target || !target.getClientRects().length) return false;
    hideHint();
    const h = document.createElement("div");
    h.className = "gs-hint"; h.setAttribute("role", "status");
    h.innerHTML = '<span class="gs-hint-hand">' + OET.icon("gs-swipe", 16) + "</span><span></span>";
    h.lastChild.textContent = text;
    OET.shell.append(h);
    // Next to the target, inside the visible area and clear of the tab bar; if neither side fits, try again next visit.
    const s = OET.shell.getBoundingClientRect(), v = OET.viewport.getBoundingClientRect(), r = target.getBoundingClientRect(), hh = h.offsetHeight;
    const tb = $("#tabbar"), floor = (tb && tb.getClientRects().length ? tb.getBoundingClientRect().top : v.bottom) - 8;
    const fits = (y) => y >= v.top + 4 && y + hh <= floor;
    const under = r.bottom + 10, over = r.top - hh - 12;
    const y = below ? (fits(under) ? under : over) : (fits(over) ? over : under);
    if (!fits(y)) { h.remove(); return false; }
    save(key, true);
    h.style.top = Math.round(y - s.top) + "px";
    hintEl = h; hintAt = performance.now();
    requestAnimationFrame(() => { if (hintEl === h) h.classList.add("gs-show"); });
    hintT = setTimeout(hideHint, 3800);
    return true;
  }
  let nudgeAnim = null;
  function nudge(el) {
    if (!motion(el)) return;
    nudgeAnim = el.animate([{ transform: "none" }, { transform: "translateX(-22px)", offset: .4 }, { transform: "translateX(5px)", offset: .75 }, { transform: "none" }], { duration: 950, easing: SPRING });
  }
  // The hint is positioned once, so scrolling (after the entry scroll settles) dismisses it.
  OET.viewport.addEventListener("scroll", () => { if (hintEl && performance.now() - hintAt > 500) hideHint(); }, { passive: true });

  /* ---------- undo snackbar ---------- */
  let snackEl = null, snackT = 0, snackOn = null;
  function hideSnack(now) {
    clearTimeout(snackT); snackT = 0;
    const s = snackEl; snackEl = null;
    if (!s) return;
    if (now) { s.remove(); return; }
    s.classList.remove("gs-show");
    setTimeout(() => s.remove(), 450);
  }
  function snack(text, ic, undo) {
    hideSnack(true);
    const s = document.createElement("div");
    s.className = "gs-snack"; s.setAttribute("role", "status");
    s.innerHTML = '<span class="gs-snack-ic">' + OET.icon(ic, 18) + '</span><span class="gs-snack-t"></span><button type="button" class="gs-undo">' + OET.icon("rotate", 16) + 'Undo</button><i class="gs-snack-bar"></i>';
    $(".gs-undo", s).addEventListener("click", () => { hideSnack(); OET.cue("tap"); undo(); });
    OET.shell.append(s);
    $(".gs-snack-t", s).textContent = text; // after insertion, so screen readers announce it
    snackEl = s; snackOn = OET.current();
    void s.offsetWidth;
    s.classList.add("gs-show");
    snackT = setTimeout(() => hideSnack(), 4000);
  }

  // Set by "Practice untimed" just before opening the exam; consumed (or dropped) on the next screen entry.
  let untimed = null;
  // Leaving a screen clears its hint, its snackbar and a stale untimed request. Registered first so per-screen hooks run after it.
  function leaveOthers(n) { hideHint(); if (snackEl && snackOn !== n) hideSnack(); if (untimed !== n) untimed = null; }
  CORE_SCREENS.forEach((n) => OET.onEnter(n, () => leaveOthers(n)));
  // Screens added by later modules (Settings, Listening, Speaking...) all exist once the core is ready.
  document.addEventListener("oet:ready", () => $$(".screen[data-screen]").forEach((sec) => {
    const n = sec.dataset.screen;
    if (CORE_SCREENS.indexOf(n) < 0) OET.onEnter(n, () => leaveOthers(n));
  }), { once: true });

  /* ---------- collapse out / spring back in (tasks and papers) ---------- */
  const running = new WeakMap();
  function stopAnims(el) { (running.get(el) || []).forEach((a) => a.cancel()); running.delete(el); }
  function boxOf(el) {
    const cs = getComputedStyle(el);
    return { height: el.offsetHeight + "px", minHeight: cs.minHeight === "auto" ? "0px" : cs.minHeight, paddingTop: cs.paddingTop, paddingBottom: cs.paddingBottom, borderTopWidth: cs.borderTopWidth, borderBottomWidth: cs.borderBottomWidth, marginBottom: cs.marginBottom };
  }
  function flatOf(el, box) {
    const gap = el.parentElement ? parseFloat(getComputedStyle(el.parentElement).rowGap) || 0 : 0;
    return { height: "0px", minHeight: "0px", paddingTop: "0px", paddingBottom: "0px", borderTopWidth: "0px", borderBottomWidth: "0px", marginBottom: (parseFloat(box.marginBottom) || 0) - gap + "px" };
  }
  function collapse(el) {
    stopAnims(el);
    el.classList.add("gs-out");
    if (!motion(el)) { el.classList.add("gs-gone"); return; }
    const box = boxOf(el), flat = flatOf(el, box), from = getComputedStyle(el).transform, list = [];
    running.set(el, list);
    // Read the dragged position first, then drop the swipe spring-back / .press transition so it cannot fight the fly-out.
    el.style.transition = "none";
    el.style.pointerEvents = "none";
    const fly = el.animate([{ transform: from === "none" ? "translateX(0px)" : from, opacity: 1 }, { transform: "translateX(" + -Math.round(el.offsetWidth * 1.08) + "px)", opacity: 0 }], { duration: 280, easing: "cubic-bezier(.55,0,.75,.2)", fill: "forwards" });
    list.push(fly);
    fly.onfinish = () => {
      const shrink = el.animate([box, flat], { duration: 320, easing: SPRING, fill: "forwards" });
      list.push(shrink);
      shrink.onfinish = () => { el.classList.add("gs-gone"); el.style.pointerEvents = ""; stopAnims(el); };
    };
  }
  function restore(el) {
    stopAnims(el);
    el.style.pointerEvents = ""; el.style.transition = "";
    el.classList.remove("gs-out", "gs-gone");
    if (!motion(el)) return;
    const box = boxOf(el), flat = flatOf(el, box), off = { opacity: 0, transform: "translateX(-24px)" };
    running.set(el, [el.animate([Object.assign({}, flat, off), Object.assign({}, box, off, { offset: .45 }), Object.assign({}, box, { opacity: 1, transform: "none" })], { duration: 640, easing: SPRING })]);
  }

  /* ---------- Home: today's tasks ---------- */
  const tasksBox = $("#tasks"), reveal = document.createElement("div");
  let peekAnim = null, peekT = 0;
  const titleOf = (t) => ($(".tt", t) || t).textContent.trim();
  const liveTasks = () => $$("#tasks .task:not(.gs-out)");

  // Returns true when every remaining task is done.
  function syncCount() {
    const live = liveTasks(), done = live.filter((t) => t.classList.contains("done")).length, c = $("#taskCount");
    if (c) c.textContent = live.length ? done + " of " + live.length + " done" : "All clear for today";
    return live.length > 0 && done === live.length;
  }
  function paintReveal(task, dx, armed) {
    reveal.style.cssText = "left:" + task.offsetLeft + "px;top:" + task.offsetTop + "px;width:" + task.offsetWidth + "px;height:" + task.offsetHeight + "px;--gs-p:" + Math.min(1, Math.abs(dx) / 72).toFixed(3);
    reveal.dataset.gsDir = dx < 0 ? "left" : "right";
    reveal.toggleAttribute("data-gs-armed", armed);
    reveal.classList.add("gs-on");
  }
  function stopPeek() {
    clearTimeout(peekT); peekT = 0;
    if (peekAnim) { peekAnim.cancel(); peekAnim = null; }
  }
  // First-visit demo: the card slides right (Done) then left (Tomorrow) and settles.
  function peek(task) {
    if (!motion(task)) return;
    stopPeek();
    const kf = (x, o, e) => ({ transform: "translateX(" + x + "px)", offset: o, easing: e || SPRING });
    paintReveal(task, 64, false);
    peekAnim = task.animate([kf(0, 0), kf(64, .2, "linear"), kf(64, .36), kf(0, .5), kf(-64, .7, "linear"), kf(-64, .86), kf(0, 1)], { duration: 2400 });
    peekT = setTimeout(() => paintReveal(task, -64, false), 1200);
    peekAnim.onfinish = () => { peekAnim = null; reveal.classList.remove("gs-on"); };
  }
  function dropTask(task, msg, ic) {
    if (task.classList.contains("gs-out")) return;
    collapse(task);
    syncCount();
    snack(msg, ic, () => { restore(task); syncCount(); });
  }
  function openPractice(k) {
    OET.go("practice");
    const b = $('#skillSeg [data-skill="' + k + '"]');
    if (b) b.click();
  }
  function startTask(task) {
    const s = titleOf(task).toLowerCase(), k = SKILLS.find((x) => s.includes(x));
    if (k && (k === "reading" || k === "writing" || hasScreen(k))) OET.go(k);
    else if (k) openPractice(k);
    else if (s.includes("recall") && hasScreen("recalls")) OET.go("recalls");
    else OET.toast("Recalls live in the More menu");
  }
  function setTime(task, time) {
    const pill = $(".pill", task);
    if (!pill) return;
    if (!pill.dataset.gsDur) pill.dataset.gsDur = pill.textContent.trim();
    pill.textContent = time + " · " + pill.dataset.gsDur;
    pill.classList.add("blue");
    if (motion(pill)) pill.animate([{ transform: "scale(.6)", opacity: 0 }, { transform: "none", opacity: 1 }], { duration: 480, easing: BOUNCE });
    OET.toast("Moved to " + time);
  }
  function pickTime(task) {
    OET.actionSheet({ title: "When will you do it?", actions: TIMES.map(([label, time, icon, tone]) => ({ label: label + " · " + time, icon, tone, run: () => setTime(task, time) })) });
  }

  if (tasksBox) {
    tasksBox.classList.add("gs-tasks");
    const homePad = $("#homePad");
    if (homePad) homePad.classList.add("gs-clip");
    reveal.className = "gs-reveal";
    reveal.setAttribute("aria-hidden", "true");
    reveal.innerHTML = '<span class="gs-rv gs-rv-done">' + OET.icon("check", 20) + 'Done</span><span class="gs-rv gs-rv-snooze">Tomorrow' + OET.icon("clock", 20) + "</span>";
    tasksBox.append(reveal);
    // A mouse drag can end in a click aimed at the task itself, where the core swallow (stopPropagation
    // at the same node) cannot stop the task's own toggle listener. Swallow it one level up instead.
    let swallowUntil = 0;
    tasksBox.addEventListener("click", (e) => { if (e.isTrusted && performance.now() < swallowUntil) { swallowUntil = 0; e.stopPropagation(); e.preventDefault(); } }, true);
    // While a task is being swiped sideways, keep the same drag from also pulling Home down to refresh.
    ["touchmove", "mousemove"].forEach((t) => tasksBox.addEventListener(t, (e) => { if (e.target.closest && e.target.closest("[data-swipe]")) e.stopPropagation(); }, { passive: true }));
    // Tasks are static core elements, so this runs (and attaches) exactly once.
    $$(".task", tasksBox).forEach((task) => {
      swipe(task, {
        onMove: (dx, armed) => { stopPeek(); paintReveal(task, dx, armed); },
        onRight: () => { if (task.classList.contains("done")) OET.toast("Already ticked off"); else task.click(); },
        onLeft: () => dropTask(task, "Moved to tomorrow", "gs-moon"),
        onEnd: (dx) => {
          if (Math.abs(dx) > 10) swallowUntil = performance.now() + 350;
          reveal.classList.remove("gs-on");
          // Hand transitions back to .press once the spring-back is over.
          setTimeout(() => { if (!task.dataset.swipe && !task.classList.contains("gs-out")) task.style.transition = ""; }, 450);
        }
      });
      // Runs after the core toggle: keeps the count right when tasks were snoozed or removed.
      task.addEventListener("click", () => {
        const coreCelebrated = $$("#tasks .task.done").length === $$("#tasks .task").length;
        if (syncCount() && task.classList.contains("done") && !coreCelebrated) {
          setTimeout(() => { OET.toast("Today's plan complete. Streak saved!"); OET.burst($("#taskCount"), { particleCount: 90, spread: 90 }); }, 300);
        }
      });
    });
  }

  OET.onLongPress("#tasks .task", (task) => {
    OET.actionSheet({ title: titleOf(task), actions: [
      { label: "Start now", icon: "gs-play", run: () => startTask(task) },
      { label: "Snooze to tomorrow", icon: "gs-moon", tone: "amber", run: () => later(() => dropTask(task, "Moved to tomorrow", "gs-moon")) },
      { label: "Change time", icon: "clock", tone: "blue", run: () => pickTime(task) },
      { label: "Remove from today", icon: "x", danger: true, run: () => later(() => dropTask(task, "Removed from today", "x")) }
    ] });
  });

  // After the first-run tour's 1.2 s auto-start, so the hint is not spent underneath it. Placed above the list:
  // below it usually lands behind the tab bar on phones.
  OET.onEnter("home", () => queueHint("home", "gs-hint-tasks", 1700, () => {
    const t = liveTasks().find((x) => !x.classList.contains("done"));
    if (t && showHint("gs-hint-tasks", tasksBox, "Swipe right to tick, left to snooze", false)) peek(t);
  }));

  /* ---------- Home: sub-test cards and targets ---------- */
  const targets = (() => { const t = load("gs-targets", {}); return t && typeof t === "object" && !Array.isArray(t) ? t : {}; })();
  function paintGoal(card, pop) {
    const v = Math.round(+targets[card.dataset.skill] || 0);
    let g = $(".gs-goal", card);
    if (v <= 0) { if (g) g.remove(); return; }
    if (!g) { g = document.createElement("span"); g.className = "gs-goal"; card.append(g); }
    const sc = $("[data-count]", card), gap = v - (sc ? +sc.dataset.count || 0 : 0);
    g.classList.toggle("gs-met", gap <= 0);
    g.textContent = gap <= 0 ? "Target " + v + " met" : gap + " to reach " + v;
    if (pop && motion(g)) g.animate([{ transform: "scale(.6)", opacity: 0 }, { transform: "none", opacity: 1 }], { duration: 480, easing: BOUNCE });
  }
  function setGoal(card, v) {
    const k = card.dataset.skill;
    if (v) targets[k] = v; else delete targets[k];
    save("gs-targets", targets);
    paintGoal(card, true);
    OET.toast(v ? "Target set: " + v + " in " + NAMES[k] : "Target cleared");
  }
  function pickGoal(card) {
    const k = card.dataset.skill;
    const acts = GOALS.map(([v, why, tone]) => ({ label: v + " · " + why, icon: "gs-target", tone, run: () => setGoal(card, v) }));
    if (targets[k]) acts.push({ label: "Clear target", icon: "x", danger: true, run: () => setGoal(card, 0) });
    OET.actionSheet({ title: NAMES[k] + " target", actions: acts });
  }
  $$(".skill[data-skill]").forEach((c) => { if (NAMES[c.dataset.skill]) paintGoal(c, false); });

  OET.onLongPress(".skill", (card) => {
    const known = !!NAMES[card.dataset.skill];
    OET.actionSheet({ title: known ? NAMES[card.dataset.skill] : "Sub-test", actions: [
      { label: "Open practice", icon: "layers", run: () => card.click() },
      { label: "See progress", icon: "trend", tone: "blue", run: () => OET.go("progress") },
      known ? { label: "Set a target", icon: "gs-target", tone: "green", run: () => pickGoal(card) } : null
    ].filter(Boolean) });
  });

  /* ---------- Practice: switch sub-test by swiping, paper quick actions ---------- */
  const panel = $("#skillPanel"), seg = $("#skillSeg");
  const hiddenPapers = new Set();
  const savedPapers = new Set([].concat(load("gs-saved", [])).filter((x) => typeof x === "string"));
  const paperKey = (p) => (($("b", p) || p).textContent || "").trim().slice(0, 80);

  function markSaved(p, on, pop) {
    let m = $(".gs-saved", p);
    if (!on) { if (m) m.remove(); return; }
    if (!m) {
      m = document.createElement("span");
      m.className = "gs-saved"; m.setAttribute("role", "img"); m.setAttribute("aria-label", "Saved");
      m.innerHTML = OET.icon("gs-bookmark", 18);
      const last = p.lastElementChild; // the trailing arrow (an svg, or a span around one)
      p.insertBefore(m, last && !last.classList.contains("grow") ? last : null);
    }
    if (pop && motion(m)) m.animate([{ transform: "scale(0) rotate(-20deg)" }, { transform: "none" }], { duration: 520, easing: BOUNCE });
  }
  // Practice papers are re-rendered on every sub-test change, so saved/hidden state is re-applied.
  function decoratePapers() {
    $$(".screen .paper").forEach((p) => {
      const k = paperKey(p);
      if (hiddenPapers.has(k) && !p.classList.contains("gs-out")) p.classList.add("gs-out", "gs-gone");
      markSaved(p, savedPapers.has(k), false);
    });
  }
  function toggleSaved(p, k) {
    const on = !savedPapers.has(k);
    if (on) savedPapers.add(k); else savedPapers.delete(k);
    save("gs-saved", [...savedPapers]);
    markSaved(p, on, true);
    OET.toast(on ? "Saved for later" : "Removed from saved");
  }
  function hidePaper(p, k) {
    hiddenPapers.add(k);
    collapse(p);
    snack("Paper hidden", "gs-eyeoff", () => {
      hiddenPapers.delete(k);
      const cur = p.isConnected ? p : $$(".screen .paper").find((x) => paperKey(x) === k);
      if (cur) restore(cur);
    });
  }
  // Only offered for papers that open the Reading or Writing exam (Listening and Speaking follow the audio / role-play clock).
  function canUntime(p) {
    const tab = p.closest("#skillPanel") ? $('#skillSeg [aria-selected="true"]') : null;
    if (tab && (tab.dataset.skill === "listening" || tab.dataset.skill === "speaking")) return false;
    return ["reading", "writing", "results"].indexOf(p.dataset.go) >= 0;
  }
  function startUntimed(p) {
    const t = p.dataset.go;
    untimed = t === "writing" ? "writing" : "reading";
    if (t === "results") OET.go("reading"); else p.click();
  }
  function share(k) {
    const msg = 'Let\'s both practise "' + k + '" on OET with Dr Ahmed Hesham this week.';
    const tell = (ok) => OET.toast(ok ? "Invite copied for your study buddy" : "Sharing opens here in the app");
    try { navigator.clipboard.writeText(msg).then(() => tell(true), () => tell(false)); } catch (e) { tell(false); }
  }
  function stepSkill(d) {
    const btns = $$("[data-skill]", seg), i = btns.findIndex((b) => b.getAttribute("aria-selected") === "true"), j = i + d;
    if (i < 0 || j < 0 || j >= btns.length) return;
    panel.style.transition = "none"; // the new list slides in; the drag's spring-back would fight it
    btns[j].click();
    if (motion(panel)) panel.animate([{ transform: "translateX(" + d * 48 + "px)", opacity: 0 }, { transform: "none", opacity: 1 }], { duration: 440, easing: SPRING });
  }

  if (panel && seg) {
    const pad = panel.closest(".pad");
    if (pad) pad.classList.add("gs-clip");
    // Dragging inside the search field selects text; it should not switch sub-test.
    panel.addEventListener("pointerdown", (e) => { if (e.target.closest("input, textarea, select")) e.stopPropagation(); }, true);
    swipe(panel, { onLeft: () => stepSkill(1), onRight: () => stepSkill(-1) });
    seg.addEventListener("click", decoratePapers); // after the core re-render (registered later)
  }

  OET.onLongPress(".screen .paper", (p) => {
    const k = paperKey(p);
    OET.actionSheet({ title: k || "Paper", actions: [
      { label: p.dataset.go === "results" ? "Open result" : "Start now", icon: "gs-play", run: () => p.click() },
      canUntime(p) ? { label: "Practice untimed", icon: "gs-hourglass", tone: "blue", run: () => startUntimed(p) } : null,
      { label: savedPapers.has(k) ? "Remove from saved" : "Save for later", icon: "gs-bookmark", tone: "green", run: () => toggleSaved(p, k) },
      { label: "Share with a study buddy", icon: "gs-share", tone: "amber", run: () => share(k) },
      { label: "Hide this paper", icon: "gs-eyeoff", danger: true, run: () => later(() => hidePaper(p, k)) }
    ].filter(Boolean) });
  });

  OET.onEnter("practice", () => {
    decoratePapers();
    queueHint("practice", "gs-hint-practice", 900, () => {
      if (showHint("gs-hint-practice", seg, "Swipe the list to switch sub-test", true)) nudge(panel);
    });
  });
  ["reading", "writing"].forEach((n) => OET.onEnter(n, (sec) => {
    const on = untimed === n;
    untimed = null;
    sec.classList.toggle("gs-untimed", on);
    if (on) OET.toast("Untimed practice: no clock");
  }));

  /* ---------- Reading exam: swipe or arrow keys between questions ---------- */
  const qcard = $("#qcard"), examBody = $('.screen[data-screen="reading"] .exam-body');
  if (examBody) examBody.classList.add("gs-clip");
  function stepQ(d) {
    const R = OET.reading;
    if (!R) return;
    if (d > 0 && R.index() >= R.count - 1) { OET.toast("Last question. Tap Finish to end"); return; }
    if (d < 0 && R.index() <= 0) return;
    if (qcard) qcard.style.transition = "none"; // the next question slides in; the drag's spring-back would fight it
    if (d > 0) R.next(); else R.prev();
  }
  // #qcard persists (only its innerHTML changes), so one attach covers every question.
  if (qcard) swipe(qcard, { onLeft: () => stepQ(1), onRight: () => stepQ(-1) });

  document.addEventListener("keydown", (e) => {
    if (e.defaultPrevented || e.altKey || e.ctrlKey || e.metaKey || OET.current() !== "reading") return;
    if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") return;
    const t = e.target;
    if (t && t.closest && t.closest("input, textarea, select, [contenteditable]")) return;
    if (OET.shell.querySelector(".sheet.open")) return;
    e.preventDefault();
    stepQ(e.key === "ArrowRight" ? 1 : -1);
  });

  OET.onEnter("reading", (sec) => queueHint("reading", "gs-hint-reading", 700, () => {
    if (!qcard || !qcard.getClientRects().length) return;
    if (showHint("gs-hint-reading", $(".examfoot", sec), "Swipe to change question", false)) nudge(qcard);
  }));

  /* ---------- notes ---------- */
  OET.addNote("home", "Swipe a task right to tick it off or left to move it to tomorrow, with Undo.");
  OET.addNote("home", "Press and hold a task or sub-test card for quick actions, including setting a score target (right-click on desktop).");
  OET.addNote("practice", "Swipe the paper list sideways to switch sub-test.");
  OET.addNote("practice", "Press and hold a paper to start it untimed, save it, share it or hide it, with Undo.");
  OET.addNote("reading", "Swipe the question card, or use the arrow keys, to move between questions.");
})();
