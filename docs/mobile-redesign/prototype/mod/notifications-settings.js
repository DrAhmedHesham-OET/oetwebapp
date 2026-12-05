/* Notifications centre and Settings. Prefix: ns- */
(function () {
  "use strict";
  const OET = window.OET;
  if (!OET) return;
  const $ = OET.$, $$ = OET.$$, I = OET.icon;
  const TH = 72; // swipe distance that commits an action (same as the core default)
  const SPRING = "cubic-bezier(.22,1,.36,1)", BOUNCE = "cubic-bezier(.34,1.56,.64,1)";

  function load(k, d) { try { const v = JSON.parse(localStorage.getItem(k)); return v == null ? d : v; } catch (e) { return d; } }
  function save(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch (e) {} }
  const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);
  const has = (name) => !!$('.screen[data-screen="' + name + '"]');
  const later = (fn, ms) => setTimeout(fn, OET.isReduced() ? 0 : ms);
  let jump = null; // settings group to scroll to on the next Settings visit

  /* ---------- icons ---------- */
  [
    ["ns-moon", '<path d="M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9z"/>'],
    ["ns-pause", '<circle cx="12" cy="12" r="10"/><path d="M10 15V9M14 15V9"/>'],
    ["ns-volume", '<path d="M11 5 6 9H2v6h4l5 4z"/><path d="M15.5 8.5a5 5 0 0 1 0 7"/><path d="M19 5a10 10 0 0 1 0 14"/>'],
    ["ns-vibrate", '<rect x="7" y="4" width="10" height="16" rx="2"/><path d="M3 9v6M21 9v6"/>'],
    ["ns-play", '<path d="M7 4.5v15l12-7.5z"/>'],
    ["ns-target", '<circle cx="12" cy="12" r="9"/><circle cx="12" cy="12" r="5"/><circle cx="12" cy="12" r="1"/>'],
    ["ns-lock", '<rect x="4" y="11" width="16" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/>'],
    ["ns-phone", '<rect x="6" y="2" width="12" height="20" rx="2"/><path d="M11 18h2"/>'],
    ["ns-user", '<circle cx="12" cy="8" r="4"/><path d="M4 21a8 8 0 0 1 16 0"/>'],
    ["ns-tag", '<path d="M20.6 13.4 13.4 20.6a2 2 0 0 1-2.8 0L3 13V3h10l7.6 7.6a2 2 0 0 1 0 2.8z"/><circle cx="7.5" cy="7.5" r="1.5"/>'],
    ["ns-checks", '<path d="M18 6 7 17l-5-5"/><path d="m22 10-7.5 7.5L13 16"/>'],
    ["ns-trash", '<path d="M3 6h18"/><path d="M8 6V4h8v2"/><path d="M19 6l-1 14H6L5 6"/>'],
    ["ns-mail", '<rect x="2" y="4" width="20" height="16" rx="2"/><path d="m22 7-10 6L2 7"/>'],
    ["ns-minus", '<path d="M5 12h14"/>'],
    ["ns-plus", '<path d="M12 5v14M5 12h14"/>']
  ].forEach((p) => OET.registerIcon(p[0], p[1]));

  /* ---------- styles ---------- */
  OET.css(`
.ns-sr { position: absolute !important; width: 1px; height: 1px; margin: -1px; padding: 0; overflow: hidden; clip-path: inset(50%); white-space: nowrap; border: 0; }
.ns-bell .dot { transition: transform .45s var(--bounce); }
.ns-bell.ns-clear .dot { transform: scale(0); }

/* ---------- notifications ---------- */
.ns-top { display: grid; gap: 2px; margin: 6px 0 4px; }
.ns-h1:focus { outline: none; }
.ns-tools { display: flex; align-items: center; gap: 8px; margin-top: 6px; }
.ns-sub { flex: 1; min-width: 0; font-size: 14px; font-weight: 700; }
.ns-mark { display: inline-flex; align-items: center; gap: 6px; min-height: 44px; padding: 0 14px; border: 0; border-radius: 14px; background: var(--lavender); color: var(--violet); font-weight: 800; font-size: 13.5px; white-space: nowrap; transition: transform .2s var(--spring), opacity .3s; }
.ns-mark:active { transform: scale(.95); }
.ns-mark[aria-disabled="true"] { opacity: .5; cursor: default; }
.ns-mark[aria-disabled="true"]:active { transform: none; }
.ns-ib { width: 44px; height: 44px; flex: none; }
.ns-segw { margin-top: 14px; overflow-x: auto; scrollbar-width: none; border-radius: 16px; }
.ns-segw::-webkit-scrollbar { display: none; }
/* content-sized tabs that stretch to fill; on very narrow screens the row scrolls instead of squashing */
.ns-seg { min-width: max-content; grid-auto-columns: auto; }
.ns-seg button { display: inline-flex; align-items: center; justify-content: center; gap: 5px; min-height: 44px; padding: 9px 8px; white-space: nowrap; }
.ns-ct { display: inline-block; min-width: 8px; font-size: 12px; font-weight: 800; color: var(--violet); }
.ns-ct[hidden] { display: none; }
.ns-ct.ns-pop { animation: ns-pop .5s var(--bounce); }
@keyframes ns-pop { from { transform: scale(.3); opacity: 0; } }

.ns-list { margin-top: 6px; }
.ns-gh { margin: 18px 4px 10px; font-size: 12px; font-weight: 800; letter-spacing: .1em; text-transform: uppercase; color: var(--muted); }
.ns-rows { list-style: none; margin: 0; padding: 0; }
.ns-wrap { display: grid; grid-template-rows: 1fr; transition: grid-template-rows .42s var(--spring), opacity .3s; }
.ns-wrap.ns-gone { grid-template-rows: 0fr; opacity: 0; pointer-events: none; }
.ns-clip { min-height: 0; }
.ns-wrap.ns-gone .ns-clip { overflow: hidden; }
.ns-in { position: relative; padding-bottom: 8px; overflow-x: clip; }

/* what shows behind a row while it is swiped */
.ns-under { position: absolute; inset: 0 0 8px 0; border-radius: 20px; display: flex; align-items: center; justify-content: space-between; padding: 0 20px; font-size: 13px; font-weight: 800; opacity: 0; pointer-events: none; transition: opacity .2s, background-color .2s, color .2s; }
.ns-wrap[data-ns-dir] .ns-under { opacity: 1; }
.ns-wrap[data-ns-dir="right"] .ns-under { background: var(--lavender); color: var(--violet); }
.ns-wrap[data-ns-dir="left"] .ns-under { background: color-mix(in srgb, var(--red) 14%, var(--surface)); color: var(--red); }
.ns-wrap[data-ns-dir="right"][data-ns-armed] .ns-under { background: var(--violet); color: var(--on-violet); }
.ns-wrap[data-ns-dir="left"][data-ns-armed] .ns-under { background: var(--red); color: var(--surface); }
.ns-ua, .ns-ud { display: inline-flex; align-items: center; gap: 8px; visibility: hidden; }
.ns-wrap[data-ns-dir="right"] .ns-ua, .ns-wrap[data-ns-dir="left"] .ns-ud { visibility: visible; }
.ns-under svg { transition: transform .35s var(--bounce); }
.ns-wrap[data-ns-armed] .ns-under svg { transform: scale(1.25) rotate(-8deg); }

.ns-item { position: relative; z-index: 1; border-radius: 20px; background: var(--surface); border: 1px solid var(--line); -webkit-user-select: none; user-select: none; }
.ns-item[data-ns-unread] { border-color: color-mix(in srgb, var(--violet) 26%, var(--line)); }
.ns-main { width: 100%; display: flex; align-items: flex-start; gap: 12px; padding: 14px; border: 0; border-radius: 19px; background: transparent; color: var(--ink); text-align: left; transition: background-color .45s var(--ns-d, 0ms), transform .22s var(--spring); }
.ns-main:active { transform: scale(.985); }
.ns-item[data-swipe] .ns-main { transform: none; }
.ns-main:focus-visible, .ns-x:focus-visible { outline-offset: -3px; }
.ns-item[data-ns-unread] .ns-main { background: color-mix(in srgb, var(--lavender) 55%, var(--surface)); }
.ns-tx { flex: 1; min-width: 0; display: grid; gap: 3px; }
.ns-ti { font-size: 15px; font-weight: 700; line-height: 1.35; }
.ns-item[data-ns-unread] .ns-ti { font-weight: 800; }
.ns-bd { font-size: 13.5px; line-height: 1.45; color: var(--muted); display: -webkit-box; -webkit-line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; }
.ns-mt { margin-top: 2px; font-size: 12px; font-weight: 700; color: var(--muted); }
.ns-dotw { width: 22px; flex: none; display: grid; justify-items: center; padding-top: 6px; transition: opacity .2s; }
.ns-dot { width: 10px; height: 10px; border-radius: 50%; background: var(--violet); box-shadow: 0 0 0 4px color-mix(in srgb, var(--violet) 18%, transparent); opacity: 0; transform: scale(0);
  transition: transform .45s var(--bounce) var(--ns-d, 0ms), opacity .3s var(--ns-d, 0ms); }
.ns-item[data-ns-unread] .ns-dot { opacity: 1; transform: scale(1); }
.ns-x { position: absolute; top: 6px; right: 2px; z-index: 1; width: 44px; height: 44px; border: 0; border-radius: 14px; background: none; color: var(--muted); display: grid; place-items: center; opacity: 0; pointer-events: none; transition: opacity .2s, background-color .2s, color .2s; }
.ns-item:has(:focus-visible) .ns-x { opacity: 1; pointer-events: auto; }
.ns-item:has(:focus-visible) .ns-dotw { opacity: 0; }
@media (hover: hover) {
  .ns-item:hover .ns-x { opacity: 1; pointer-events: auto; }
  .ns-item:hover .ns-dotw { opacity: 0; }
  .ns-x:hover { background: var(--surface-2); color: var(--ink); }
}
.ns-empty { margin-top: 12px; }
.ns-none { padding: 24px 18px; display: grid; justify-items: center; gap: 10px; text-align: center; }
.ns-none p { margin: 0; }
.ns-foot { margin-top: 18px; }

/* undo snackbar: sits above the tab bar, clear of the chat button */
.ns-snack { position: absolute; left: 16px; right: 84px; bottom: calc(92px + env(safe-area-inset-bottom, 0px)); z-index: 7; display: flex; align-items: center; gap: 10px; min-height: 56px; padding: 6px 6px 6px 16px; border-radius: 18px; background: var(--ink); color: var(--canvas); box-shadow: var(--shadow-lift); font-size: 14px; font-weight: 700; overflow: hidden;
  opacity: 0; visibility: hidden; transform: translateY(24px) scale(.96); transition: opacity .25s, transform .5s var(--spring), visibility 0s linear .5s; }
.ns-snack.ns-show { opacity: 1; visibility: visible; transform: none; transition: opacity .25s, transform .5s var(--spring), visibility 0s; }
.ns-snack-t { flex: 1; min-width: 0; }
.ns-undo { flex: none; display: inline-flex; align-items: center; gap: 6px; min-height: 44px; padding: 0 14px; border: 0; border-radius: 13px; background: color-mix(in srgb, var(--canvas) 14%, transparent); color: var(--lavender); font-weight: 800; font-size: 14px; transition: transform .2s var(--spring), background-color .2s; }
.ns-undo:active { transform: scale(.94); }
@media (hover: hover) { .ns-undo:hover { background: color-mix(in srgb, var(--canvas) 24%, transparent); } }
.ns-snack-bar { position: absolute; left: 0; right: 0; bottom: 0; height: 3px; background: var(--violet); transform-origin: left center; transform: scaleX(0); }
.ns-snack-bar.ns-drain { animation: ns-drain 5s linear forwards; }
@keyframes ns-drain { from { transform: scaleX(1); } to { transform: scaleX(0); } }

/* ---------- settings ---------- */
.ns-grps { display: grid; gap: 22px; }
.ns-gt { margin: 0 4px 8px; font-size: 12px; font-weight: 800; letter-spacing: .1em; text-transform: uppercase; color: var(--muted); }
.ns-card { overflow: clip; }
.ns-gf { margin: 8px 4px 0; font-size: 12.5px; }
.ns-row { position: relative; width: 100%; min-height: 56px; display: flex; align-items: center; gap: 12px; padding: 10px 14px; border: 0; background: none; color: var(--ink); text-align: left; font: inherit; transition: background-color .2s; }
.ns-card > .ns-row + .ns-row::before { content: ""; position: absolute; top: 0; left: 62px; right: 0; border-top: 1px solid var(--line); }
button.ns-row:active { background: var(--surface-2); }
@media (hover: hover) { button.ns-row:hover { background: color-mix(in srgb, var(--surface-2) 55%, transparent); } }
.ns-row:focus-visible { outline-offset: -3px; }
.ns-wrapr { flex-wrap: wrap; row-gap: 10px; padding-block: 12px; }
.ns-tile { width: 36px; height: 36px; border-radius: 12px; }
.ns-tile svg { width: 18px; height: 18px; }
.ns-txt { flex: 1 1 120px; min-width: 0; display: grid; gap: 1px; }
.ns-txt b { font-size: 15px; font-weight: 700; line-height: 1.3; }
.ns-txt label { cursor: pointer; }
.ns-desc { font-size: 12.5px; line-height: 1.4; color: var(--muted); }
.ns-desc:empty { display: none; }
.ns-chev { display: grid; color: var(--muted); transition: transform .25s var(--spring); }
@media (hover: hover) { button.ns-row:hover .ns-chev { transform: translateX(2px); } }
.ns-danger, .ns-danger .ns-txt b { color: var(--red); }
.ns-danger .tile { background: color-mix(in srgb, var(--red) 14%, var(--surface)); color: var(--red); }
.ns-test[aria-disabled="true"] .tile, .ns-test[aria-disabled="true"] b { opacity: .5; }

.ns-track { flex: none; width: 52px; height: 32px; padding: 3px; border-radius: 99px; background: color-mix(in srgb, var(--muted) 40%, var(--surface-2)); transition: background-color .3s; }
.ns-thumb { display: block; width: 26px; height: 26px; border-radius: 50%; background: var(--surface); box-shadow: var(--shadow); transition: transform .45s var(--bounce), background-color .3s; }
.ns-swrow[aria-checked="true"] .ns-track { background: var(--violet); }
.ns-swrow[aria-checked="true"] .ns-thumb { transform: translateX(20px); background: var(--on-violet); }
.ns-swrow:active .ns-thumb { transform: scale(.88); }
.ns-swrow[aria-checked="true"]:active .ns-thumb { transform: translateX(20px) scale(.88); }

.ns-tseg { flex: 1 1 100%; }
.ns-tseg button { min-height: 44px; }
.ns-step { margin-left: auto; display: inline-flex; align-items: center; gap: 4px; padding: 3px; border-radius: 16px; background: var(--surface-2); }
.ns-sb { width: 44px; height: 44px; border: 0; border-radius: 13px; background: var(--surface); color: var(--violet); display: grid; place-items: center; box-shadow: var(--shadow); transition: transform .2s var(--spring), opacity .2s; }
.ns-sb:active { transform: scale(.9); }
.ns-sb[aria-disabled="true"] { opacity: .4; box-shadow: none; cursor: default; }
.ns-sb[aria-disabled="true"]:active { transform: none; }
.ns-gv { min-width: 66px; display: grid; justify-items: center; line-height: 1.15; }
.ns-gv b { font-size: 17px; font-weight: 800; }
.ns-gv small { font-size: 12px; font-weight: 700; color: var(--muted); }
.ns-selw { position: relative; margin-left: auto; flex: none; display: grid; }
.ns-sel { appearance: none; -webkit-appearance: none; min-height: 44px; padding: 0 34px 0 14px; border: 1px solid var(--line); border-radius: 13px; background: var(--surface-2); color: var(--ink); font: inherit; font-size: 14px; font-weight: 800; cursor: pointer; }
.ns-selw svg { position: absolute; right: 10px; top: 50%; width: 16px; height: 16px; transform: translateY(-50%) rotate(90deg); color: var(--muted); pointer-events: none; }
.ns-card.ns-flash { animation: ns-flash 1.6s var(--spring) .25s both; }
@keyframes ns-flash { 40% { box-shadow: 0 0 0 4px color-mix(in srgb, var(--violet) 32%, transparent), var(--shadow-lift); } }

@container app (min-width: 900px) {
  .ns-col { max-width: 760px; margin-inline: auto; }
  .ns-scol { max-width: 1040px; }
  .ns-grps { grid-template-columns: 1fr 1fr; align-items: start; column-gap: 20px; }
  .ns-snack { left: auto; right: 24px; bottom: 24px; width: 380px; }
}
`);

  /* =====================================================================
     NOTIFICATIONS
     ===================================================================== */
  const TYPE = { feedback: "Feedback", reminders: "Reminder", billing: "Billing" };
  const FILTERS = [["all", "All", "You're all caught up"], ["feedback", "Feedback", "No feedback yet"], ["reminders", "Reminders", "No reminders"], ["billing", "Billing", "No billing messages"]];
  // ago = minutes since it arrived (example data)
  const DATA = [
    { id: "wfb", type: "feedback", icon: "pen", tone: "green", ago: 12, unread: true, to: ["writing"],
      title: "Your Writing feedback is ready", body: "Referral for Mr D. Okafor scored 350, Grade B. See the three changes that would lift it further." },
    { id: "draft", type: "reminders", icon: "book", tone: "blue", ago: 45, unread: true, to: ["reading"],
      title: "Pick up where you left off", body: "Nova Practice 07: Angina. Reading Part B, 3 questions left, about 18 minutes." },
    { id: "rmock", type: "feedback", icon: "trophy", tone: "green", ago: 160, unread: true, to: ["results"],
      title: "Reading mock result: 360 / 500", body: "Grade B, 31 of 42 correct. Part B was your strongest part." },
    { id: "live", type: "reminders", icon: "users", tone: "", ago: 240, unread: true, toast: "Reminder set for 6:45 pm tomorrow",
      title: "Live class tomorrow at 7 pm: Listening Part C", body: "Presentations and interviews, with note-taking tips. We'll remind you 15 minutes before it starts." },
    { id: "streak", type: "reminders", icon: "flame", tone: "amber", ago: 390, unread: false, to: ["goals", "home"],
      title: "12-day streak! Keep it going today", body: "A 10-minute Listening warm-up is enough to keep it alive." },
    { id: "renew", type: "billing", icon: "card", tone: "amber", ago: 1560, unread: false, toast: "Billing and receipts open here",
      title: "Your course access renews in 14 days", body: "No action needed. You can review your plan any time in Billing." },
    { id: "speak", type: "feedback", icon: "mic", tone: "", ago: 2950, unread: false, to: ["speaking", "practice"],
      title: "Speaking feedback: Asthma review", body: "Scored 370. Clear explanations; next time, check the patient's understanding before you close." },
    { id: "recall", type: "reminders", icon: "rotate", tone: "blue", ago: 4400, unread: false, to: ["home"],
      title: "20 recall words are due", body: "An 8-minute review keeps them fresh for exam day." },
    { id: "receipt", type: "billing", icon: "card", tone: "amber", ago: 8700, unread: false, toast: "Billing and receipts open here",
      title: "Payment received", body: "Your receipt is ready in Billing and has been emailed to you." }
  ];
  const savedRead = load("ns-unread", {});
  DATA.forEach((n) => { if (savedRead && typeof savedRead[n.id] === "boolean") n.unread = savedRead[n.id]; n.gone = false; });

  const byId = (id) => DATA.find((n) => n.id === id);
  const unreadCount = () => DATA.filter((n) => n.unread && !n.gone).length;
  function persistRead() { const m = {}; DATA.forEach((n) => { m[n.id] = n.unread; }); save("ns-unread", m); }
  function rel(m) {
    if (m < 60) return m + " min ago";
    if (m < 1440) return Math.round(m / 60) + " h ago";
    const d = Math.round(m / 1440);
    return d === 1 ? "Yesterday" : d + " days ago";
  }

  const NHTML =
    '<div class="pad"><div class="ns-col">' +
      '<div class="ns-top rise" style="--i:0"><span class="eyebrow">Inbox</span><h1 class="h1 ns-h1" tabindex="-1">Notifications</h1>' +
        '<div class="ns-tools"><span class="ns-sub muted" id="ns-sub"></span>' +
          '<button type="button" class="ns-mark" id="ns-mark">' + I("ns-checks", 18) + "Mark all read</button>" +
          '<button type="button" class="iconbtn ns-ib" data-go="settings" aria-label="Notification settings">' + I("gear") + "</button>" +
        "</div></div>" +
      '<div class="ns-segw rise" style="--i:1"><div class="seg ns-seg" role="tablist" aria-label="Show notifications" id="ns-seg"><span class="knob"></span>' +
        FILTERS.map((f) => '<button type="button" role="tab" id="ns-f-' + f[0] + '" aria-controls="ns-list" aria-selected="' + (f[0] === "all") + '" data-ns-f="' + f[0] + '"><span>' + f[1] + '</span><span class="ns-ct tnum" aria-hidden="true" hidden></span></button>').join("") +
      "</div></div>" +
      '<div class="ns-list" id="ns-list" role="tabpanel" aria-labelledby="ns-f-all"></div>' +
      '<p class="note ns-foot">Example notifications. Swipe left to dismiss, swipe right to mark read or unread, or press and hold for options.</p>' +
      '<span class="ns-sr" role="status" aria-live="polite" id="ns-live"></span>' +
    "</div></div>";

  const FIXES = "Fixes: staff template text in notifications, 268 tiny controls on notification settings, settings dead ends.";
  const nsec = OET.registerScreen({
    name: "notifications", title: "Notifications", chip: "Notifications", html: NHTML, enter: enterNotifications,
    notes: ["Notifications", [
      "Real messages: feedback ready, mock results, live classes, streaks and renewals, grouped Today and Earlier.",
      "Filter by type; unread counts update live and the bell dot follows.",
      "Swipe left to dismiss with Undo, swipe right to mark read or unread. Press and hold (or right-click) for the same actions.",
      "Mark all read clears every dot in one staggered pass."
    ], FIXES]
  });
  OET.openNotifications = () => OET.go("notifications");

  const list = $("#ns-list", nsec), seg = $("#ns-seg", nsec), sub = $("#ns-sub", nsec), mark = $("#ns-mark", nsec), live = $("#ns-live", nsec), h1 = $(".ns-h1", nsec);
  const bell = $("#bellBtn");
  if (bell) bell.classList.add("ns-bell");
  let filter = "all";

  function announce(text) { live.textContent = ""; requestAnimationFrame(() => { live.textContent = text; }); }
  function syncBell() {
    if (!bell) return;
    const u = unreadCount();
    bell.classList.toggle("ns-clear", !u);
    bell.setAttribute("aria-label", u ? "Notifications, " + u + " new" : "Notifications");
  }
  function paintCounts() {
    $$("[data-ns-f]", seg).forEach((b) => {
      const f = b.dataset.nsF, c = DATA.filter((n) => !n.gone && n.unread && (f === "all" || n.type === f)).length;
      const el = $(".ns-ct", b), txt = c ? String(c) : "";
      if (el.textContent !== txt) { el.textContent = txt; if (c) { el.classList.remove("ns-pop"); void el.offsetWidth; el.classList.add("ns-pop"); } }
      el.hidden = !c;
      b.setAttribute("aria-label", b.firstChild.textContent + (c ? ", " + c + " unread" : ""));
    });
    const u = unreadCount();
    sub.textContent = u ? u + " unread" : "All read";
    mark.setAttribute("aria-disabled", String(!u));
    if (OET.current() === "notifications") OET.moveKnob(seg); // counts change tab widths
  }

  const shown = () => DATA.filter((n) => !n.gone && (filter === "all" || n.type === filter));
  const wrapOf = (id) => $('.ns-wrap[data-ns-id="' + id + '"]', list);

  function rowHTML(n) {
    return '<div class="ns-clip"><div class="ns-in">' +
      '<div class="ns-under" aria-hidden="true"><span class="ns-ua"></span><span class="ns-ud"><span>Dismiss</span>' + I("ns-trash", 18) + "</span></div>" +
      '<div class="ns-item">' +
        '<button type="button" class="ns-main"><span class="tile ' + n.tone + '">' + I(n.icon) + "</span>" +
          '<span class="ns-tx"><span class="ns-sr ns-unl">Unread: </span><b class="ns-ti">' + esc(n.title) + '</b><span class="ns-bd">' + esc(n.body) + '</span><span class="ns-mt">' + TYPE[n.type] + " &middot; " + rel(n.ago) + "</span></span>" +
          '<span class="ns-dotw" aria-hidden="true"><span class="ns-dot"></span></span></button>' +
        '<button type="button" class="ns-x" aria-label="Dismiss: ' + esc(n.title) + '">' + I("x", 18) + "</button>" +
      "</div></div></div>";
  }
  function paintRow(w, n) {
    $(".ns-item", w).toggleAttribute("data-ns-unread", !!n.unread);
    $(".ns-unl", w).hidden = !n.unread;
  }

  // Rows are rebuilt on every render, so each new .ns-item gets its swipe once.
  const swiped = new WeakSet();
  function attachSwipe(w) {
    const item = $(".ns-item", w);
    if (!item || swiped.has(item)) return;
    swiped.add(item);
    let dragging = false, armed = false;
    const note = () => byId(w.dataset.nsId);
    OET.swipeable(item, {
      threshold: TH,
      onMove: (dx) => {
        clearTimeout(w.nsT);
        if (!dragging) {
          dragging = true;
          const n = note(), un = !!(n && n.unread);
          $(".ns-ua", w).innerHTML = I(un ? "check" : "ns-mail", 18) + "<span>" + (un ? "Mark read" : "Mark unread") + "</span>";
        }
        w.dataset.nsDir = dx < 0 ? "left" : "right";
        const a = Math.abs(dx) > TH;
        if (a !== armed) { armed = a; w.toggleAttribute("data-ns-armed", a); if (a) OET.cue("tap"); }
      },
      onLeft: () => dismiss(note(), true),
      onRight: () => { const n = note(); if (n) toggleRead(n); },
      onEnd: () => {
        dragging = false; armed = false;
        if (w.classList.contains("ns-gone")) return; // keep the red layer while the row collapses
        w.removeAttribute("data-ns-armed");
        w.nsT = setTimeout(() => { delete w.dataset.nsDir; }, 420);
      }
    });
  }

  function emptyEl() {
    const f = FILTERS.find((x) => x[0] === filter) || FILTERS[0];
    const o = filter === "all"
      ? { illustration: "no-notifications", title: f[2], body: "We'll tell you when feedback is ready, a result comes in or a live class is coming up.", action: { label: "Go to Practice", go: "practice" } }
      : { illustration: "no-notifications", title: f[2], body: "Nothing here right now. Everything else is under All.", action: { label: "Show all", onClick: () => { OET.cue("select"); setFilter("all"); $("#ns-f-all", seg).focus(); } } }; // the button is gone after the re-render
    let el;
    if (typeof OET.emptyState === "function") el = OET.emptyState(o);
    else {
      el = document.createElement("div");
      el.className = "card ns-none";
      el.innerHTML = '<span class="tile blue">' + I("bell") + '</span><h3 class="h2"></h3><p class="muted"></p><button class="btn primary" type="button"></button>';
      $("h3", el).textContent = o.title; $("p", el).textContent = o.body;
      const b = $("button", el); b.textContent = o.action.label;
      if (o.action.go) b.dataset.go = o.action.go; else b.addEventListener("click", o.action.onClick);
    }
    el.classList.add("rise", "ns-empty");
    return el;
  }

  function render(o) {
    o = o || {};
    const items = shown();
    list.replaceChildren();
    if (!items.length) { list.append(emptyEl()); return; }
    let i = 2;
    const stagger = () => Math.min(i++, 9);
    [["Today", (n) => n.ago < 1440], ["Earlier", (n) => n.ago >= 1440]].forEach((grp) => {
      const arr = items.filter(grp[1]);
      if (!arr.length) return;
      const hid = "ns-g-" + grp[0].toLowerCase();
      const g = document.createElement("section");
      g.className = "ns-group";
      g.setAttribute("aria-labelledby", hid);
      g.innerHTML = '<h2 class="ns-gh' + (o.quiet ? "" : " rise") + '" id="' + hid + '" style="--i:' + stagger() + '">' + grp[0] + '</h2><ul class="ns-rows" role="list"></ul>';
      const ul = $(".ns-rows", g);
      arr.forEach((n) => {
        const w = document.createElement("li");
        w.className = "ns-wrap" + (o.quiet ? "" : " rise");
        w.dataset.nsId = n.id;
        w.style.setProperty("--i", stagger());
        w.innerHTML = rowHTML(n);
        paintRow(w, n);
        attachSwipe(w);
        ul.append(w);
      });
      list.append(g);
    });
    const w = o.reveal && wrapOf(o.reveal);
    if (w && !OET.isReduced()) {
      w.classList.add("ns-gone");
      requestAnimationFrame(() => requestAnimationFrame(() => w.classList.remove("ns-gone")));
    }
  }

  function setFilter(f) {
    filter = f;
    $$("[data-ns-f]", seg).forEach((b) => b.setAttribute("aria-selected", String(b.dataset.nsF === f)));
    list.setAttribute("aria-labelledby", "ns-f-" + f);
    OET.moveKnob(seg);
    render();
    const sel = $('[aria-selected="true"]', seg);
    if (sel) sel.scrollIntoView({ inline: "nearest", block: "nearest", behavior: OET.isReduced() ? "auto" : "smooth" });
  }

  function setUnread(n, v) {
    n.unread = v; persistRead();
    const w = wrapOf(n.id);
    if (w) paintRow(w, n);
    paintCounts(); syncBell();
  }
  function toggleRead(n) { setUnread(n, !n.unread); announce(n.unread ? "Marked as unread" : "Marked as read"); }

  function neighbour(w) {
    const mains = $$(".ns-wrap:not(.ns-gone) .ns-main", list), i = mains.indexOf($(".ns-main", w));
    return mains[i + 1] || mains[i - 1] || null;
  }
  function dismiss(n, fly) {
    if (!n || n.gone) return;
    const w = wrapOf(n.id);
    n.gone = true;
    if (w) {
      const had = w.contains(document.activeElement), next = had ? neighbour(w) : null;
      clearTimeout(w.nsT);
      w.classList.remove("rise");
      const item = $(".ns-item", w);
      if (fly && !OET.isReduced()) { item.style.transition = "transform .3s var(--spring), opacity .3s"; item.style.transform = "translateX(-104%)"; item.style.opacity = "0"; }
      w.classList.add("ns-gone");
      later(() => {
        w.remove();
        if (!shown().length) render();
        else $$(".ns-group", list).forEach((g) => { if (!$(".ns-wrap", g)) g.remove(); });
        if (had) (next && next.isConnected ? next : h1).focus({ preventScroll: true });
      }, 440);
    }
    paintCounts(); syncBell();
    showSnack("Notification dismissed", (kb) => restore(n, kb));
    announce("Notification dismissed");
  }
  function restore(n, focus) {
    if (!n.gone) return;
    n.gone = false;
    render({ quiet: true, reveal: n.id });
    paintCounts(); syncBell();
    const w = focus && wrapOf(n.id); // Undo hides itself, so put focus back on the restored row
    if (w) $(".ns-main", w).focus({ preventScroll: true });
    announce("Notification restored");
  }

  function openItem(n) {
    OET.cue("tap");
    if (n.unread) setUnread(n, false);
    const to = (n.to || []).find(has);
    if (!to) { OET.toast(n.toast || "Opens here"); return; }
    hideSnack();
    later(() => { if (OET.current() === "notifications") OET.go(to); }, 200);
  }

  /* ---------- undo snackbar ---------- */
  let snack = null, snackT = 0, undoFn = null;
  function showSnack(text, onUndo) {
    if (!snack) {
      snack = document.createElement("div");
      snack.className = "ns-snack";
      snack.innerHTML = '<span class="ns-snack-t"></span><button type="button" class="ns-undo">' + I("rotate", 16) + 'Undo</button><i class="ns-snack-bar" aria-hidden="true"></i>';
      $(".ns-undo", snack).addEventListener("click", () => { const f = undoFn, kb = snack.contains(document.activeElement); hideSnack(); OET.cue("tap"); if (f) f(kb); });
      OET.shell.append(snack);
    }
    $(".ns-snack-t", snack).textContent = text;
    undoFn = onUndo;
    const bar = $(".ns-snack-bar", snack);
    bar.classList.remove("ns-drain"); void bar.offsetWidth; bar.classList.add("ns-drain");
    requestAnimationFrame(() => { if (undoFn) snack.classList.add("ns-show"); });
    clearTimeout(snackT); snackT = setTimeout(hideSnack, 5000);
  }
  function hideSnack() {
    clearTimeout(snackT); snackT = 0; undoFn = null;
    if (snack) snack.classList.remove("ns-show");
  }
  // Leaving the screen ends the undo window.
  new MutationObserver(() => { if (!nsec.classList.contains("active")) hideSnack(); }).observe(nsec, { attributes: true, attributeFilter: ["class"] });

  /* ---------- notifications events (bound once; rows are delegated) ---------- */
  seg.addEventListener("click", (e) => {
    const b = e.target.closest("[data-ns-f]");
    if (!b || b.dataset.nsF === filter) return;
    OET.cue("select"); setFilter(b.dataset.nsF);
  });
  list.addEventListener("click", (e) => {
    const w = e.target.closest(".ns-wrap");
    const n = w && byId(w.dataset.nsId);
    if (!n || n.gone) return;
    if (e.target.closest(".ns-x")) { OET.cue("tap"); dismiss(n, false); return; }
    if (e.target.closest(".ns-main")) openItem(n);
  });
  list.addEventListener("keydown", (e) => {
    if ((e.key !== "Delete" && e.key !== "Backspace") || !e.target.closest(".ns-main")) return;
    e.preventDefault();
    const w = e.target.closest(".ns-wrap");
    dismiss(w && byId(w.dataset.nsId), false);
  });
  mark.addEventListener("click", () => {
    if (mark.getAttribute("aria-disabled") === "true") return;
    const rows = $$(".ns-wrap", list).filter((w) => { const n = byId(w.dataset.nsId); return n && n.unread; });
    if (!OET.isReduced()) rows.forEach((w, i) => w.style.setProperty("--ns-d", i * 80 + "ms")); // reduce motion only shortens durations, not delays
    DATA.forEach((n) => { n.unread = false; });
    persistRead();
    rows.forEach((w) => paintRow(w, byId(w.dataset.nsId)));
    setTimeout(() => rows.forEach((w) => w.style.removeProperty("--ns-d")), rows.length * 80 + 600);
    paintCounts(); syncBell();
    OET.cue("success");
    OET.burst(mark, { particleCount: 24, spread: 55, startVelocity: 20 });
    announce("All notifications marked as read");
  });
  $(".ns-ib", nsec).addEventListener("click", () => { jump = "notif"; hideSnack(); });
  OET.onLongPress(".ns-item", (el) => {
    const w = el.closest(".ns-wrap"), n = w && byId(w.dataset.nsId);
    if (!n || n.gone) return;
    OET.actionSheet({ title: n.title, actions: [
      { label: n.unread ? "Mark as read" : "Mark as unread", icon: n.unread ? "check" : "ns-mail", run: () => toggleRead(n) },
      { label: "Dismiss", icon: "ns-trash", danger: true, run: () => dismiss(n, false) },
      { label: "Notification settings", icon: "gear", tone: "green", run: () => { jump = "notif"; OET.go("settings"); } }
    ] });
  });

  function enterNotifications() {
    $$("[data-ns-f]", seg).forEach((b) => b.setAttribute("aria-selected", String(b.dataset.nsF === filter)));
    render();
    paintCounts();
    OET.moveKnob(seg);
  }

  paintCounts();
  syncBell();

  /* =====================================================================
     SETTINGS
     ===================================================================== */
  const THEMES = [["system", "System"], ["light", "Light"], ["dark", "Dark"]];
  const TIMES = [["off", "Off"], ["07:00", "7:00 am"], ["12:30", "12:30 pm"], ["18:00", "6:00 pm"], ["19:30", "7:30 pm"], ["21:30", "9:30 pm"]];
  const prefs = Object.assign({ feedback: true, reminders: true, billing: true, offers: false }, load("ns-prefs", {}));
  let remind = load("ns-remind", "19:30");
  if (!TIMES.some((t) => t[0] === remind)) remind = "19:30";
  // mv-goal belongs to the motivation module: a plain number string, 15-120 minutes
  function readGoal() { let v = 45; try { const n = parseInt(localStorage.getItem("mv-goal"), 10); if (n >= 15 && n <= 120) v = n; } catch (e) {} return v; }
  let goal = readGoal();

  const tileH = (ic, tone) => '<span class="tile ns-tile ' + (tone || "") + '">' + I(ic) + "</span>";
  const txtH = (label, desc, id) => '<span class="ns-txt"><b' + (id ? ' id="ns-l-' + id + '"' : "") + ">" + label + "</b>" +
    (desc != null ? '<span class="ns-desc"' + (id ? ' id="ns-d-' + id + '"' : "") + ">" + desc + "</span>" : "") + "</span>";
  const swRow = (kind, key, label, desc, ic, tone) =>
    '<button type="button" class="ns-row ns-swrow" role="switch" aria-checked="false" data-ns-' + kind + '="' + key + '" aria-labelledby="ns-l-' + key + '" aria-describedby="ns-d-' + key + '">' +
    tileH(ic, tone) + txtH(label, desc, key) + '<span class="ns-track" aria-hidden="true"><span class="ns-thumb"></span></span></button>';
  const CHEV = '<span class="ns-chev">' + I("right", 18) + "</span>";
  const linkRow = (act, label, desc, ic, tone, cls, trail) =>
    '<button type="button" class="ns-row' + (cls ? " " + cls : "") + '" data-ns-act="' + act + '">' + tileH(ic, tone) + txtH(label, desc) + (trail == null ? CHEV : trail) + "</button>";
  const grp = (id, title, i, rows, foot) =>
    '<section class="ns-grp rise" id="ns-grp-' + id + '" style="--i:' + i + '" aria-labelledby="ns-gt-' + id + '"><h2 class="ns-gt" id="ns-gt-' + id + '">' + title + "</h2>" +
    '<div class="card ns-card">' + rows + "</div>" + (foot ? '<p class="ns-gf muted">' + foot + "</p>" : "") + "</section>";

  const themeRow = '<div class="ns-row ns-wrapr">' + tileH("ns-moon", "") + txtH("Theme", "System matches your device", "theme") +
    '<div class="seg ns-tseg" role="tablist" aria-labelledby="ns-l-theme"><span class="knob"></span>' +
    THEMES.map((t) => '<button type="button" role="tab" aria-selected="false" data-ns-theme="' + t[0] + '">' + t[1] + "</button>").join("") + "</div></div>";
  const goalRow = '<div class="ns-row ns-wrapr">' + tileH("ns-target", "") + txtH("Daily study goal", "", "goal") +
    '<div class="ns-step" role="group" aria-labelledby="ns-l-goal">' +
      '<button type="button" class="ns-sb" data-ns-step="-1" aria-label="15 minutes less">' + I("ns-minus") + "</button>" +
      '<output class="ns-gv" aria-live="polite" aria-atomic="true"><b class="tnum">45</b><small>min a day</small></output>' +
      '<button type="button" class="ns-sb" data-ns-step="1" aria-label="15 minutes more">' + I("ns-plus") + "</button>" +
    "</div></div>";
  const remindRow = '<div class="ns-row ns-wrapr">' + tileH("clock", "blue") +
    '<span class="ns-txt"><label for="ns-remind"><b>Study reminder</b></label><span class="ns-desc">Only if you have not studied yet that day</span></span>' +
    '<span class="ns-selw"><select class="ns-sel" id="ns-remind">' + TIMES.map((t) => '<option value="' + t[0] + '">' + t[1] + "</option>").join("") + "</select>" + I("right", 16) + "</span></div>";

  const SHTML =
    '<div class="pad"><div class="ns-scol">' +
      '<div class="hello rise" style="--i:0"><span class="eyebrow">Your account</span><h1 class="h1">Settings</h1></div>' +
      '<div class="ns-grps">' +
        grp("app", "Appearance", 1, themeRow +
          swRow("core", "reduceMotion", "Reduce motion", "Fewer animations and no confetti", "ns-pause", "blue")) +
        grp("snd", "Sound and touch", 2,
          swRow("core", "sound", "Sound effects", "Soft sounds for answers, streaks and results", "ns-volume", "green") +
          linkRow("test", "Play a test sound", "", "ns-play", "green", "ns-test", "") +
          swRow("core", "haptics", "Haptics", "Gentle vibrations, in the installed app", "ns-vibrate", "amber")) +
        grp("study", "Study", 3, goalRow + remindRow) +
        grp("notif", "Notifications", 4,
          swRow("pref", "feedback", "Feedback and results", "Writing and Speaking feedback, mock results", "chat", "green") +
          swRow("pref", "reminders", "Reminders", "Study reminders, live classes and your streak", "clock", "blue") +
          swRow("pref", "billing", "Billing", "Receipts and renewal notices", "card", "amber") +
          swRow("pref", "offers", "Offers", "New courses and occasional discounts", "ns-tag", ""),
          "Security messages and exam-day changes always reach you.") +
        grp("help", "Help", 5,
          linkRow("tour", "Replay the guided tour", "A one-minute walk through the app", "spark", "") +
          linkRow("help", "Help and support", "Guides, answers and chat with our team", "help", "blue")) +
        grp("acct", "Account", 6,
          linkRow("profile", "Profile", "Amira Khan &middot; Nurse", "ns-user", "") +
          linkRow("security", "Password and security", "Change password, two-step sign-in", "ns-lock", "green") +
          linkRow("devices", "Devices", "This phone and 1 laptop", "ns-phone", "blue") +
          linkRow("signout", "Sign out", null, "out", "", "ns-danger", "")) +
      "</div>" +
      '<p class="note ns-foot">Saved on this device. Account details are examples.</p>' +
    "</div></div>";

  const ssec = OET.registerScreen({
    name: "settings", title: "Settings", chip: "Settings", html: SHTML, enter: enterSettings,
    notes: ["Settings", [
      "Six plain groups with large rows: tap anywhere on a row to flip its switch.",
      "Theme, reduce motion, sound and haptics apply straight away and are remembered.",
      "Daily goal and reminder time sit next to four clear notification switches.",
      "Replay the guided tour, get help or sign out without hunting."
    ], FIXES]
  });

  const tseg = $(".ns-tseg", ssec), remindSel = $("#ns-remind", ssec), testBtn = $('[data-ns-act="test"]', ssec);

  function paintTheme() {
    const cur = document.documentElement.dataset.theme || "system";
    $$("[data-ns-theme]", tseg).forEach((b) => b.setAttribute("aria-selected", String(b.dataset.nsTheme === cur)));
    if (OET.current() === "settings") OET.moveKnob(tseg);
  }
  function paintGoal(dir) {
    const b = $(".ns-gv b", ssec);
    b.textContent = goal;
    const wk = goal * 7, h = Math.floor(wk / 60), m = wk % 60;
    $("#ns-d-goal", ssec).textContent = "About " + (h ? h + " h" : "") + (h && m ? " " : "") + (m ? m + " min" : "") + " a week";
    $('[data-ns-step="-1"]', ssec).setAttribute("aria-disabled", String(goal <= 15));
    $('[data-ns-step="1"]', ssec).setAttribute("aria-disabled", String(goal >= 120));
    if (dir && !OET.isReduced() && b.animate) b.animate([{ transform: "translateY(" + dir * 10 + "px)", opacity: 0 }, { transform: "none", opacity: 1 }], { duration: 380, easing: SPRING });
  }
  function paintSettings() {
    const s = OET.settings;
    $$("[data-ns-core]", ssec).forEach((b) => b.setAttribute("aria-checked", String(!!s[b.dataset.nsCore])));
    $$("[data-ns-pref]", ssec).forEach((b) => b.setAttribute("aria-checked", String(!!prefs[b.dataset.nsPref])));
    testBtn.setAttribute("aria-disabled", String(!s.sound));
    $(".ns-desc", testBtn).textContent = s.sound ? "The chime you hear when a result comes in" : "Turn on sound effects to hear it";
    const os = matchMedia("(prefers-reduced-motion: reduce)").matches;
    $("#ns-d-reduceMotion", ssec).textContent = os ? "Your device already asks for less motion" : "Fewer animations and no confetti";
    remindSel.value = remind;
    paintTheme();
    paintGoal(0);
  }

  function pickTheme(t) {
    if ((document.documentElement.dataset.theme || "system") === t) return;
    OET.cue("select");
    const apply = () => { OET.setTheme(t); paintTheme(); };
    // A plain crossfade: the core's slide animations only match data-dir fwd/back.
    if (!OET.isReduced() && document.startViewTransition) { document.documentElement.dataset.dir = "ns-theme"; document.startViewTransition(apply); }
    else apply();
  }
  function step(dir, btn) {
    if (btn.getAttribute("aria-disabled") === "true") return;
    const next = Math.max(15, Math.min(120, goal + dir * 15));
    if (next === goal) return;
    goal = next;
    try { localStorage.setItem("mv-goal", String(goal)); } catch (e) {}
    OET.cue("select");
    paintGoal(dir);
  }
  function act(a, el) {
    if (a === "test") {
      if (!OET.settings.sound) { OET.cue("error"); OET.toast("Turn on sound effects to hear it"); return; }
      OET.cue("chime");
      const tile = $(".tile", el);
      if (!OET.isReduced() && tile.animate) tile.animate([{ transform: "none" }, { transform: "scale(1.18) rotate(-8deg)" }, { transform: "none" }], { duration: 520, easing: BOUNCE });
      return;
    }
    OET.cue("tap");
    if (a === "tour") { if (typeof OET.startTour === "function") OET.startTour(); else OET.toast("The guided tour starts here"); return; }
    if (a === "signout") { OET.go(OET.$('.screen[data-screen="auth-a"]') ? "auth-a" : "signin"); return; }
    const T = { help: "Guides and chat with support open here", profile: "Your profile opens here", security: "Password and two-step sign-in open here", devices: "Your signed-in devices open here" };
    OET.toast(T[a] || "Opens here");
  }

  ssec.addEventListener("click", (e) => {
    const t = e.target.closest("[data-ns-core],[data-ns-pref],[data-ns-theme],[data-ns-step],[data-ns-act]");
    if (!t) return;
    const d = t.dataset;
    if (d.nsCore) { const p = {}; p[d.nsCore] = !OET.settings[d.nsCore]; OET.saveSettings(p); OET.cue("select"); } // onSettings repaints
    else if (d.nsPref) { prefs[d.nsPref] = !prefs[d.nsPref]; save("ns-prefs", prefs); paintSettings(); OET.cue("select"); }
    else if (d.nsTheme) pickTheme(d.nsTheme);
    else if (d.nsStep) step(+d.nsStep, t);
    else if (d.nsAct) act(d.nsAct, t);
  });
  remindSel.addEventListener("change", () => {
    remind = remindSel.value;
    save("ns-remind", remind);
    OET.cue("select");
    OET.toast(remind === "off" ? "Daily reminder turned off" : "We'll remind you at " + remindSel.options[remindSel.selectedIndex].textContent);
  });
  OET.onSettings(paintSettings);
  const themeToggle = $("#themeToggle");
  if (themeToggle) themeToggle.addEventListener("click", paintTheme); // the toolbar switch runs first, then we follow it

  function enterSettings() {
    goal = readGoal(); // the Goals screen may have changed it
    paintSettings();
    OET.moveKnob(tseg);
    if (!jump) return;
    const g = $("#ns-grp-" + jump, ssec);
    jump = null;
    if (!g) return;
    later(() => {
      if (OET.current() !== "settings") return;
      const vp = OET.viewport;
      const top = g.getBoundingClientRect().top - vp.getBoundingClientRect().top + vp.scrollTop - 24;
      vp.scrollTo({ top: Math.max(0, top), behavior: OET.isReduced() ? "auto" : "smooth" });
      const c = $(".ns-card", g);
      c.classList.remove("ns-flash"); void c.offsetWidth; c.classList.add("ns-flash");
    }, 90);
  }

  paintSettings();
})();
