/* Motivation: daily goal ring, XP and level-up, exam-day countdown, Goals and streak screen. Prefix: mv- */
(function () {
  "use strict";
  const OET = window.OET;
  if (!OET) return;
  const $ = OET.$, $$ = OET.$$, I = OET.icon;

  /* ---------- icons ---------- */
  OET.registerIcon("mv-snow", '<path d="M12 2v20"/><path d="m4.93 7 14.14 10"/><path d="m4.93 17 14.14-10"/><path d="m9 4 3 3 3-3"/><path d="m9 20 3-3 3 3"/>');
  OET.registerIcon("mv-lock", '<rect x="4" y="11" width="16" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/>');
  OET.registerIcon("mv-plus", '<path d="M12 5v14M5 12h14"/>');
  OET.registerIcon("mv-minus", '<path d="M5 12h14"/>');
  OET.registerIcon("mv-cal", '<rect x="3" y="4" width="18" height="18" rx="2"/><path d="M16 2v4M8 2v4M3 10h18"/>');

  /* ---------- styles ---------- */
  OET.css(`
@property --mv-p { syntax: "<number>"; inherits: false; initial-value: 0; }
.mv-bump { animation: mv-bump .55s var(--bounce); }
@keyframes mv-bump { 40% { transform: scale(1.16); } }

/* Today card: goal ring + XP */
.mv-today { padding: 16px; container: mv-today / inline-size; }
.mv-today-in { display: grid; gap: 14px; }
.mv-today-main { display: grid; grid-template-columns: auto minmax(0, 1fr); gap: 16px; align-items: center; }
.mv-ring { width: 108px; height: 108px; position: relative; }
.mv-ring svg { width: 100%; height: 100%; transform: rotate(-90deg); overflow: visible; transition: filter .6s ease; }
.mv-ring circle { fill: none; stroke-width: 11; }
.mv-ring .mv-trk { stroke: color-mix(in srgb, var(--green) 16%, var(--surface-2)); }
.mv-ring .mv-val { stroke: url(#mv-grad); stroke-linecap: round; transition: stroke-dashoffset 1.2s var(--spring); }
.mv-done .mv-ring svg { filter: drop-shadow(0 0 9px color-mix(in srgb, var(--green) 60%, transparent)); }
.mv-ring-c { position: absolute; inset: 0; display: grid; place-items: center; }
.mv-pct { display: block; font-size: 20px; font-weight: 800; transition: opacity .25s, transform .4s var(--spring); }
.mv-ok { position: absolute; left: 50%; top: 50%; width: 44px; height: 44px; margin: -22px 0 0 -22px; border-radius: 50%; display: grid; place-items: center;
  background: var(--green); color: var(--on-violet); opacity: 0; transform: scale(.3) rotate(-60deg); transition: opacity .25s, transform .6s var(--bounce); }
.mv-done .mv-pct { opacity: 0; transform: scale(.5); }
.mv-done .mv-ok { opacity: 1; transform: none; }
.mv-today-txt { display: grid; justify-items: start; gap: 2px; min-width: 0; }
.mv-today-top { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; min-height: 26px; }
.mv-donepill[hidden] { display: none; }
.mv-donepill:not([hidden]) { animation: mv-bump .55s var(--bounce); }
.mv-mins { display: flex; align-items: baseline; gap: 6px; }
.mv-min { font-size: 32px; font-weight: 800; letter-spacing: -.02em; line-height: 1.1; }
.mv-mins .muted { font-weight: 700; }
.mv-left { font-size: 13px; font-weight: 600; }
.mv-log { min-height: 44px; padding: 0 14px; font-size: 14px; border-radius: 14px; margin-top: 8px; }
.mv-sep { height: 1px; background: var(--line); }
.mv-xp { display: grid; gap: 8px; }
.mv-xp-head { display: flex; align-items: center; justify-content: space-between; gap: 10px; flex-wrap: wrap; }
.mv-xp-num { font-size: 13.5px; font-weight: 700; color: var(--muted); }
.mv-xp-num b { color: var(--ink); font-weight: 800; }
.mv-xp-track { height: 10px; }
.mv-xp-fill { display: block; height: 100%; border-radius: inherit; background: linear-gradient(90deg, var(--violet), var(--blue)); transform-origin: 0 50%; transform: scaleX(0); transition: transform .9s var(--spring); }
.mv-xp-track.mv-flash { animation: mv-flash .8s ease-out; }
@keyframes mv-flash { from { box-shadow: 0 0 0 0 color-mix(in srgb, var(--violet) 50%, transparent); } to { box-shadow: 0 0 0 8px transparent; } }
.mv-xp-foot { display: flex; justify-content: space-between; gap: 10px; font-size: 12.5px; font-weight: 700; color: var(--muted); }
.mv-fly { position: absolute; left: 0; top: 0; z-index: 7; pointer-events: none; padding: 6px 11px; border-radius: 99px; background: var(--violet); color: var(--on-violet);
  font-size: 13px; font-weight: 800; white-space: nowrap; box-shadow: var(--shadow-lift); will-change: transform, opacity; }
/* side by side only when the card itself is wide enough (the Home main column is ~350px at a 900px app) */
@container mv-today (min-width: 540px) {
  .mv-today-in { grid-template-columns: minmax(0, 1.2fr) 1px minmax(0, 1fr); align-items: center; gap: 20px; }
  .mv-sep { height: auto; align-self: stretch; }
}

/* Results: XP for this mock */
.mv-res { margin-top: 14px; padding: 16px; display: grid; gap: 14px; }
.mv-res-top { display: flex; align-items: center; gap: 12px; }
.mv-res-t { flex: 1; min-width: 0; display: grid; }
.mv-res-t b { font-size: 16px; }
.mv-res-t .muted { font-size: 13px; }
.mv-plus { flex: none; }

/* Home side: countdown + streak */
.mv-side { display: grid; gap: 14px; }
.mv-count { padding: 16px; display: grid; gap: 14px; --mv-tone: var(--violet); --mv-soft: var(--lavender);
  background: linear-gradient(180deg, color-mix(in srgb, var(--mv-soft) 70%, var(--surface)), var(--surface) 55%); }
.mv-count.mv-ph-sharpen { --mv-tone: var(--blue); --mv-soft: var(--blue-soft); }
.mv-count.mv-ph-final { --mv-tone: var(--amber); --mv-soft: var(--amber-soft); }
.mv-count-top { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; }
.mv-count .tile.mv-tile { background: var(--mv-soft); color: var(--mv-tone); transition: background .4s, color .4s; }
.mv-count-t { display: grid; flex: 1; min-width: 0; }
.mv-count .mv-eb { color: var(--mv-tone); transition: color .4s; }
.mv-date { font-size: 16px; font-weight: 800; }
.mv-phase { background: var(--surface); color: var(--mv-tone); box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--mv-tone) 35%, transparent); transition: color .4s; }
.mv-digits { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; }
.mv-unit { display: grid; justify-items: center; gap: 2px; padding: 10px 4px 8px; border-radius: 16px; background: var(--surface); border: 1px solid var(--line); box-shadow: var(--shadow); }
.mv-num { display: flex; font-size: 30px; font-weight: 800; letter-spacing: -.02em; line-height: 1.15; color: var(--ink); }
.mv-unit small { font-size: 12px; font-weight: 800; color: var(--muted); text-transform: uppercase; letter-spacing: .06em; }
.mv-ch { position: relative; display: inline-block; height: 1.15em; overflow: hidden; }
.mv-cv { display: block; height: 1.15em; }
.mv-cv.mv-out { position: absolute; left: 0; top: 0; }
.mv-in-d { animation: mv-in-d .6s var(--spring) both; }
.mv-out-d { animation: mv-out-d .6s var(--spring) both; }
.mv-in-u { animation: mv-in-u .6s var(--spring) both; }
.mv-out-u { animation: mv-out-u .6s var(--spring) both; }
@keyframes mv-in-d { from { transform: translateY(-100%); opacity: 0; } }
@keyframes mv-out-d { to { transform: translateY(100%); opacity: 0; } }
@keyframes mv-in-u { from { transform: translateY(100%); opacity: 0; } }
@keyframes mv-out-u { to { transform: translateY(-100%); opacity: 0; } }
.mv-tip { margin: 0; font-size: 13.5px; line-height: 1.5; }
.mv-miles { list-style: none; margin: 0; padding: 0; display: grid; }
.mv-mile { position: relative; display: grid; grid-template-columns: 22px minmax(0, 1fr) auto; column-gap: 12px; align-items: start; padding-bottom: 14px; }
.mv-mile:last-child { padding-bottom: 0; }
.mv-mile::before { content: ""; position: absolute; left: 10px; top: 25px; bottom: 2px; width: 2px; border-radius: 2px; background: var(--line); }
.mv-mile:last-child::before { display: none; }
.mv-mile.mv-past::before { background: var(--green); }
.mv-dot { position: relative; width: 22px; height: 22px; margin-top: 1px; border-radius: 50%; border: 2px solid var(--line); background: var(--surface); display: grid; place-items: center; color: var(--on-violet); }
.mv-past .mv-dot { background: var(--green); border-color: var(--green); }
.mv-now .mv-dot { background: var(--mv-tone); border-color: var(--mv-tone); }
.mv-now .mv-dot::after { content: ""; position: absolute; inset: -2px; border-radius: 50%; border: 2px solid var(--mv-tone); animation: mv-ping 1.8s ease-out infinite; }
@keyframes mv-ping { to { transform: scale(1.9); opacity: 0; } }
.mv-mile b { display: block; font-size: 14px; }
.mv-past b { color: var(--muted); }
.mv-when { display: block; font-size: 12.5px; font-weight: 600; color: var(--muted); }
.mv-rel { padding-top: 2px; font-size: 12px; font-weight: 800; color: var(--muted); white-space: nowrap; }
.mv-now .mv-rel { color: var(--mv-tone); }
.mv-past .mv-rel { color: var(--green); }
.mv-prev { display: flex; align-items: center; gap: 6px; flex-wrap: wrap; padding-top: 10px; border-top: 1px dashed var(--line); }
.mv-prev > span { margin-right: 2px; font-size: 12px; font-weight: 800; color: var(--muted); }
.mv-prev button { min-height: 44px; padding: 0 12px; border-radius: 99px; border: 1px solid var(--line); background: var(--surface); font-size: 12.5px; font-weight: 800; color: var(--muted);
  transition: background .25s, color .25s, border-color .25s, transform .2s var(--spring); }
.mv-prev button:active { transform: scale(.94); }
.mv-prev button[aria-pressed="true"] { background: var(--mv-tone); border-color: var(--mv-tone); color: var(--on-violet); }
.mv-streak { width: 100%; padding: 14px 16px; display: grid; gap: 12px; text-align: left; }
.mv-streak-top { display: flex; align-items: center; gap: 12px; }
.mv-streak-top > svg { margin-left: auto; color: var(--muted); }
.mv-streak-t { display: grid; flex: 1; min-width: 0; }
.mv-streak-t b { font-size: 16px; }
.mv-streak-t .muted { font-size: 13px; font-weight: 600; }
.mv-flame svg, .mv-bigflame svg { animation: flicker 1.6s ease-in-out infinite; transform-origin: 50% 90%; }
.mv-week { display: grid; grid-template-columns: repeat(7, minmax(0, 1fr)); gap: 6px; }
.mv-wd { display: grid; justify-items: center; gap: 4px; font-size: 12px; font-weight: 800; color: var(--muted); }
.mv-wd i { width: 100%; max-width: 28px; aspect-ratio: 1; border-radius: 10px; display: grid; place-items: center; background: var(--surface-2); color: var(--on-violet); }
.mv-won i { background: var(--amber); }
.mv-wfrz i { background: var(--blue-soft); color: var(--blue); }
.mv-wtd { color: var(--ink); }
.mv-wtd i { box-shadow: 0 0 0 2px var(--surface), 0 0 0 4px var(--amber); }

/* Goals and streak screen */
.mv-gg { display: grid; gap: 14px; }
@container app (min-width: 900px) { .mv-gg { grid-template-columns: minmax(0, 1.3fr) minmax(0, 1fr); align-items: start; } }
.mv-cal, .mv-ms, .mv-goal, .mv-bd { padding: 16px; display: grid; gap: 14px; }
.mv-sum { display: flex; align-items: center; gap: 14px; }
.mv-bigflame { width: 60px; height: 60px; flex: none; border-radius: 20px; display: grid; place-items: center; background: var(--amber-soft); color: var(--amber); }
.mv-bigflame svg { width: 32px; height: 32px; }
.mv-sum-t { display: grid; min-width: 0; }
.mv-sum-n { display: flex; align-items: baseline; gap: 8px; }
.mv-sum-n b { font-size: 36px; font-weight: 800; line-height: 1; letter-spacing: -.02em; }
.mv-sum-n span { font-weight: 800; }
.mv-sum-sub { margin-top: 4px; font-size: 13px; font-weight: 600; }
.mv-cal-head { display: flex; align-items: baseline; justify-content: space-between; gap: 4px 10px; flex-wrap: wrap; }
.mv-cal-sum { font-size: 12.5px; font-weight: 700; }
.mv-dow, .mv-grid { display: grid; grid-template-columns: repeat(7, minmax(0, 1fr)); gap: 5px; }
.mv-dow span { text-align: center; font-size: 12px; font-weight: 800; color: var(--muted); }
.mv-day { position: relative; aspect-ratio: 1; border-radius: 10px; display: grid; place-items: center; font-size: 12px; font-weight: 800; background: var(--surface-2); color: var(--muted);
  animation: mv-cell .5s var(--bounce) backwards; animation-delay: calc(var(--mv-d, 0) * 12ms + 150ms); }
.mv-day.mv-pad { visibility: hidden; animation: none; }
@keyframes mv-cell { from { opacity: 0; transform: scale(.6); } }
.mv-l1 { background: color-mix(in srgb, var(--violet) 22%, var(--surface-2)); }
.mv-l2 { background: color-mix(in srgb, var(--violet) 45%, var(--surface-2)); }
.mv-l3 { background: color-mix(in srgb, var(--violet) 72%, var(--surface-2)); }
.mv-l4 { background: var(--violet); }
.mv-day.mv-l1, .mv-day.mv-l2 { color: var(--ink); }
.mv-day.mv-l3, .mv-day.mv-l4 { color: var(--on-violet); }
.mv-day.mv-fut { background: transparent; box-shadow: inset 0 0 0 1px var(--line); }
.mv-day.mv-frz { background: var(--blue-soft); color: var(--blue); }
.mv-day.mv-td { z-index: 1; box-shadow: 0 0 0 2px var(--surface), 0 0 0 4px var(--ink); }
.mv-legend { display: flex; align-items: center; gap: 5px; flex-wrap: wrap; font-size: 12px; font-weight: 700; color: var(--muted); }
.mv-sw { display: inline-block; width: 14px; height: 14px; border-radius: 4px; }
:where(.mv-sw) { background: var(--surface-2); }
.mv-lgap { display: inline-flex; align-items: center; gap: 4px; margin-left: 10px; }
.mv-lgap svg { color: var(--blue); }
.mv-msw { position: relative; }
.mv-tbg, .mv-tfill { position: absolute; top: 25px; left: 16.667%; height: 4px; border-radius: 99px; }
.mv-tbg { right: 16.667%; background: var(--surface-2); }
.mv-tfill { width: calc(66.667% * var(--mv-f, 0)); background: linear-gradient(90deg, var(--green), var(--violet)); transform-origin: 0 50%; animation: mv-grow 1.1s .3s var(--spring) backwards; }
@keyframes mv-grow { from { transform: scaleX(0); } }
.mv-nodes { list-style: none; margin: 0; padding: 0; position: relative; display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); }
.mv-node { display: grid; justify-items: center; gap: 2px; text-align: center; }
.mv-node b { margin-top: 6px; font-size: 14px; }
.mv-node small { font-size: 12px; font-weight: 700; color: var(--muted); }
.mv-medal { position: relative; width: 54px; height: 54px; border-radius: 50%; display: grid; place-items: center; font-size: 17px; font-weight: 800;
  background: var(--surface-2); color: var(--muted); box-shadow: 0 0 0 4px var(--surface); }
.mv-medal > span { position: relative; }
.mv-got .mv-medal { background: var(--green); color: var(--on-violet); }
.mv-got small { color: var(--green); }
.mv-next .mv-medal { background: conic-gradient(var(--violet) calc(var(--mv-p) * 1%), var(--surface-2) 0); color: var(--violet); animation: mv-conic 1.3s .35s var(--spring) backwards; }
.mv-next .mv-medal::before { content: ""; position: absolute; inset: 5px; border-radius: 50%; background: var(--surface); }
.mv-next small { color: var(--violet); }
@keyframes mv-conic { from { --mv-p: 0; } }
.mv-ms-tip, .mv-goal-note, .mv-bd-tip { margin: 0; font-size: 13px; }
.mv-stepper { display: grid; grid-template-columns: 52px minmax(0, 1fr) 52px; align-items: center; gap: 10px; padding: 6px; border-radius: 20px; background: var(--surface-2); }
.mv-step { width: 52px; height: 52px; border: 0; border-radius: 16px; display: grid; place-items: center; background: var(--surface); color: var(--violet); box-shadow: var(--shadow);
  transition: transform .2s var(--spring), opacity .2s; }
.mv-step:active { transform: scale(.9); }
.mv-step[aria-disabled="true"] { opacity: .4; cursor: default; transform: none; }
.mv-gv { display: grid; justify-items: center; line-height: 1.1; }
.mv-gv b { display: block; font-size: 32px; font-weight: 800; letter-spacing: -.02em; }
.mv-gv span { font-size: 12.5px; font-weight: 700; color: var(--muted); }
.mv-bd-c { font-size: 13px; font-weight: 700; }
.mv-badges { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 6px; }
.mv-bdg { min-height: 44px; padding: 8px 2px 6px; border: 0; border-radius: 16px; background: none; display: grid; justify-items: center; align-content: start; gap: 7px;
  text-align: center; font-size: 12px; font-weight: 800; line-height: 1.25; color: var(--ink); transition: transform .25s var(--spring), background .2s;
  animation: mv-cell .5s var(--bounce) backwards; animation-delay: calc(var(--i, 0) * 45ms + 250ms); }
.mv-bdg:active { transform: scale(.94); }
@media (hover: hover) { .mv-bdg:hover { background: var(--surface-2); } }
.mv-med { position: relative; width: 100%; max-width: 52px; aspect-ratio: 1; border-radius: 18px; display: grid; place-items: center; color: var(--on-violet);
  background: linear-gradient(135deg, var(--mv-a), var(--mv-b)); box-shadow: 0 10px 18px -10px var(--mv-a); }
.mv-t-violet { --mv-a: var(--violet); --mv-b: var(--blue); }
.mv-t-amber { --mv-a: var(--amber); --mv-b: color-mix(in srgb, var(--amber) 55%, var(--red)); }
.mv-t-green { --mv-a: var(--green); --mv-b: color-mix(in srgb, var(--green) 50%, var(--blue)); }
.mv-t-blue { --mv-a: var(--blue); --mv-b: var(--violet); }
.mv-lock .mv-med { background: var(--surface-2); color: var(--muted); box-shadow: inset 0 0 0 1px var(--line); }
.mv-lock .mv-bn { color: var(--muted); }
.mv-lockb { position: absolute; right: -5px; bottom: -5px; width: 22px; height: 22px; border-radius: 50%; display: grid; place-items: center; background: var(--surface); color: var(--muted); box-shadow: 0 0 0 1px var(--line); }
.mv-reset { justify-self: center; min-height: 44px; font-size: 13px; color: var(--muted); }

/* Level-up overlay */
.mv-lvl { position: absolute; inset: 0; z-index: 25; display: grid; place-items: center; padding: 24px 16px; overflow: hidden; text-align: center;
  background: radial-gradient(55% 40% at 50% 34%, color-mix(in srgb, var(--violet) 26%, transparent), transparent 70%),
    radial-gradient(50% 35% at 10% 95%, color-mix(in srgb, var(--blue) 16%, transparent), transparent 70%),
    radial-gradient(45% 35% at 95% 85%, color-mix(in srgb, var(--green) 14%, transparent), transparent 70%),
    color-mix(in srgb, var(--canvas) 88%, transparent);
  -webkit-backdrop-filter: blur(18px) saturate(1.3); backdrop-filter: blur(18px) saturate(1.3); opacity: 0; transition: opacity .35s ease; }
.mv-lvl[hidden] { display: none; }
.mv-lvl.mv-open { opacity: 1; }
.mv-lvl-body { position: relative; width: 100%; max-width: 340px; display: grid; justify-items: center; gap: 10px; }
.mv-bwrap { position: relative; width: 150px; height: 150px; margin-bottom: 4px; display: grid; place-items: center; }
.mv-rays { position: absolute; left: 50%; top: 50%; width: 380px; height: 380px; margin: -190px 0 0 -190px; border-radius: 50%; pointer-events: none;
  background: repeating-conic-gradient(from 0deg, color-mix(in srgb, var(--violet) 20%, transparent) 0deg 7deg, transparent 7deg 22.5deg);
  -webkit-mask: radial-gradient(closest-side, var(--ink) 25%, transparent); mask: radial-gradient(closest-side, var(--ink) 25%, transparent);
  opacity: 0; transition: opacity .8s ease .3s; }
.mv-open .mv-rays { opacity: 1; animation: mv-spin 30s linear infinite; }
@keyframes mv-spin { to { transform: rotate(360deg); } }
.mv-hex { position: relative; width: 132px; height: 132px; overflow: visible; filter: drop-shadow(0 14px 22px color-mix(in srgb, var(--violet) 45%, transparent)); }
.mv-hex-o { fill: url(#mv-hexg); stroke: url(#mv-hexg); stroke-width: 12; stroke-linejoin: round; }
.mv-hex-i { fill: none; stroke: color-mix(in srgb, var(--on-violet) 45%, transparent); stroke-width: 2; stroke-linejoin: round; }
.mv-hex-n { fill: var(--on-violet); font-family: var(--font-brand); font-size: 50px; font-weight: 700; }
.mv-open .mv-hex { animation: mv-badge 1s var(--spring) .1s backwards; }
@keyframes mv-badge { 0% { opacity: 0; transform: scale(.2) rotate(-150deg); } 65% { opacity: 1; transform: scale(1.1) rotate(10deg); } 100% { opacity: 1; transform: none; } }
.mv-lvl-h { margin: 0; font-family: var(--font-brand); font-size: 46px; font-weight: 700; line-height: 1.05; letter-spacing: -.02em; color: var(--ink); }
.mv-lvl-p { margin: 0; max-width: 30ch; font-size: 15px; }
.mv-lvl-perks { display: flex; flex-wrap: wrap; justify-content: center; gap: 8px; }
.mv-lvl-go { min-width: 220px; margin-top: 10px; }
.mv-open .mv-lvl-body > :not(.mv-bwrap) { animation: mv-up .6s var(--spring) backwards; animation-delay: calc(var(--mv-k, 0) * 70ms + 450ms); }
@keyframes mv-up { from { opacity: 0; transform: translateY(14px); } }
`);

  /* ---------- state ---------- */
  const load = (k) => { try { return localStorage.getItem(k); } catch (e) { return null; } };
  const store = (k, v) => { try { if (v == null) localStorage.removeItem(k); else localStorage.setItem(k, String(v)); } catch (e) {} };
  const int = (v, def, lo, hi) => { const n = parseInt(v, 10); return Number.isFinite(n) && n >= lo && n <= hi ? n : def; };
  const fmt = (n) => Math.round(n).toLocaleString("en-GB");
  const pad2 = (n) => String(n).padStart(2, "0");
  const hm = (m) => { const h = Math.floor(m / 60), r = m % 60; return h ? h + " h" + (r ? " " + r + " min" : "") : r + " min"; };
  const dfmt = (d, year) => d.toLocaleDateString("en-GB", year ? { weekday: "short", day: "numeric", month: "short", year: "numeric" } : { weekday: "short", day: "numeric", month: "short" });
  const make = (html) => { const t = document.createElement("template"); t.innerHTML = html.trim(); return t.content.firstElementChild; };
  const retrigger = (el, cls) => { el.classList.remove(cls); el.getBoundingClientRect(); el.classList.add(cls); };

  const XP0 = 1840, GOAL0 = 45, MINS0 = 32, DAY = 864e5;
  let xp = int(load("mv-xp"), XP0, 0, 1e7);
  // re-read on enter: the Settings module also writes mv-goal
  const readGoal = (def) => Math.round(int(load("mv-goal"), def, 15, 120) / 5) * 5;
  let goal = readGoal(GOAL0);
  let mins = MINS0; // example: minutes studied today
  let mockDone = load("mv-mock") === "1";
  let paid = new WeakSet(); // tasks that already earned XP, so un-tick and re-tick cannot farm it

  // level L runs from cap(L - 1) to cap(L) total XP: Level 7 is 1,400 to 2,000
  const LV = [0, 100, 250, 450, 700, 1000, 1400, 2000, 2600, 3300, 4100, 5000];
  const cap = (l) => (l < LV.length ? LV[l] : LV[LV.length - 1] + (l - LV.length + 1) * 1000);
  const levelOf = (v) => { let l = 1; while (v >= cap(l)) l++; return l; };

  // example study history, k = days ago: a 12-day streak (one day saved by a freeze), then a gap
  function dayInfo(k, date) {
    const n = date.getDate();
    if (k === 0) return { m: mins };
    if (k === 4) return { frz: true };
    if (k < 12) return { m: 15 + ((n * 37) % 50) };
    if (k === 12) return { m: 0 };
    return { m: (n * 53) % 7 < 3 ? 0 : 10 + ((n * 29) % 45) };
  }
  const lvl = (m) => (m <= 0 ? 0 : m <= 20 ? 1 : m <= 35 ? 2 : m <= 50 ? 3 : 4);

  /* ---------- motion helpers ---------- */
  const tweens = new WeakMap();
  function tween(el, from, to, ms, f) {
    f = f || String;
    cancelAnimationFrame(tweens.get(el) || 0);
    if (OET.isReduced() || from === to) { el.textContent = f(to); return; }
    const t0 = performance.now();
    const step = (now) => {
      const p = Math.min(1, (now - t0) / ms), e = 1 - Math.pow(1 - p, 3);
      el.textContent = f(Math.round(from + (to - from) * e));
      if (p < 1) tweens.set(el, requestAnimationFrame(step)); else tweens.delete(el);
    };
    tweens.set(el, requestAnimationFrame(step));
  }
  const C = 2 * Math.PI * 42;
  function ringTo(c, pct, fromZero) {
    c.style.strokeDasharray = C;
    if (fromZero) { c.style.transition = "none"; c.style.strokeDashoffset = C; c.getBoundingClientRect(); c.style.transition = ""; }
    c.style.strokeDashoffset = C * (1 - pct / 100);
  }
  function setFill(f, frac, fromZero) {
    if (fromZero) { f.style.transition = "none"; f.style.transform = "scaleX(0)"; f.getBoundingClientRect(); f.style.transition = ""; }
    f.style.transform = "scaleX(" + Math.max(0, Math.min(1, frac)).toFixed(4) + ")";
  }
  // a chip that arcs from src to target, positioned inside the shell
  function fly(src, target, text, done) {
    const sh = OET.shell.getBoundingClientRect(), a = src.getBoundingClientRect(), b = target.getBoundingClientRect(), vp = OET.viewport.getBoundingClientRect();
    const chip = document.createElement("span");
    chip.className = "mv-fly tnum"; chip.textContent = text; chip.setAttribute("aria-hidden", "true");
    OET.shell.append(chip);
    const w = chip.offsetWidth, h = chip.offsetHeight;
    const x0 = a.left + a.width / 2 - sh.left - w / 2, y0 = a.top + a.height / 2 - sh.top - h / 2;
    const top = vp.top - sh.top + 8, bottom = vp.bottom - sh.top - h - 8, ty = b.top + b.height / 2 - sh.top - h / 2;
    const offscreen = ty < top || ty > bottom;
    const x1 = Math.max(8, Math.min(sh.width - w - 8, b.right - sh.left - w / 2)), y1 = Math.max(top, Math.min(bottom, ty));
    const mx = (x0 + x1) / 2 + 36, my = (y0 + y1) / 2 - 30;
    const tr = (x, y, s) => "translate(" + x.toFixed(1) + "px," + y.toFixed(1) + "px) scale(" + s + ")";
    const anim = chip.animate([
      { transform: tr(x0, y0, 0.5), opacity: 0 },
      { transform: tr(x0, y0 - 30, 1.12), opacity: 1, offset: 0.22 },
      { transform: tr(mx, my, 1), opacity: 1, offset: 0.55 },
      { transform: tr(x1, y1, 0.5), opacity: 0.15 }
    ], { duration: 950, easing: "cubic-bezier(.45,0,.2,1)", fill: "forwards" });
    let over = false;
    const end = () => { if (over) return; over = true; chip.remove(); if (offscreen) OET.toast(text); done(); };
    anim.onfinish = end; anim.oncancel = end;
  }

  /* ---------- XP bars (Home and Results share one model) ---------- */
  const views = [];
  const xpHTML = () =>
    '<div class="mv-xp">' +
      '<div class="mv-xp-head"><span class="pill mv-lvlpill">' + I("spark", 14) + '<span class="mv-lvln">Level 7</span></span>' +
        '<span class="mv-xp-num tnum"><b class="mv-xpn">0</b> / <span class="mv-xpc">0</span> XP</span></div>' +
      '<div class="bar-track mv-xp-track" role="progressbar" aria-label="XP towards your next level"><i class="mv-xp-fill"></i></div>' +
      '<div class="mv-xp-foot"><span class="mv-xp-cap"></span><span>Example figures</span></div>' +
    "</div>";
  const bindXP = (root) => ({ pill: $(".mv-lvlpill", root), lvl: $(".mv-lvln", root), n: $(".mv-xpn", root), c: $(".mv-xpc", root), track: $(".mv-xp-track", root), fill: $(".mv-xp-fill", root), cap: $(".mv-xp-cap", root) });

  function paintXP(v, value, o) {
    o = o || {};
    const L = levelOf(value), lo = cap(L - 1), hi = cap(L);
    v.lvl.textContent = "Level " + L;
    v.c.textContent = fmt(hi);
    v.cap.textContent = fmt(hi - value) + " XP to Level " + (L + 1);
    v.track.setAttribute("aria-valuemin", lo); v.track.setAttribute("aria-valuemax", hi); v.track.setAttribute("aria-valuenow", value);
    v.track.setAttribute("aria-valuetext", "Level " + L + ", " + fmt(value) + " of " + fmt(hi) + " XP");
    setFill(v.fill, (value - lo) / (hi - lo), o.fromZero);
    tween(v.n, o.from != null ? o.from : value, value, 800, fmt);
  }

  function award(n, src, view) {
    const before = xp, after = xp + n;
    xp = after; store("mv-xp", xp);
    const L0 = levelOf(before), L1 = levelOf(after);
    const land = () => {
      retrigger(view.track, "mv-flash");
      if (L1 > L0) { // fill the old level to the brim, then celebrate once for this crossing
        views.forEach((v) => { setFill(v.fill, 1); tween(v.n, before, cap(L0), 700, fmt); v.c.textContent = fmt(cap(L0)); v.cap.textContent = "Level up!"; });
        setTimeout(() => openLevel(L1), OET.isReduced() ? 0 : 800);
      } else views.forEach((v) => paintXP(v, after, { from: before }));
    };
    if (src && !OET.isReduced()) fly(src, view.fill, "+" + n + " XP", land); else land();
  }

  /* ---------- level-up overlay ---------- */
  const O = { root: make(
    '<div class="mv-lvl" role="dialog" aria-modal="true" aria-labelledby="mv-lvl-h" aria-describedby="mv-lvl-p" hidden>' +
      '<div class="mv-lvl-body">' +
        '<div class="mv-bwrap"><span class="mv-rays" aria-hidden="true"></span>' +
          '<svg class="mv-hex" viewBox="0 0 120 120" aria-hidden="true"><defs><linearGradient id="mv-hexg" x1="0" y1="0" x2="1" y2="1"><stop offset="0" style="stop-color:var(--violet)"/><stop offset="1" style="stop-color:var(--blue)"/></linearGradient></defs>' +
            '<polygon class="mv-hex-o" points="60,8 105,34 105,86 60,112 15,86 15,34"/><polygon class="mv-hex-i" points="60,20 95,40 95,80 60,100 25,80 25,40"/>' +
            '<text class="mv-hex-n" x="60" y="62" text-anchor="middle" dominant-baseline="middle">8</text></svg></div>' +
        '<span class="eyebrow" style="--mv-k:0">Level up</span>' +
        '<div class="dp-mesh" style="--mv-k:1"><h2 class="mv-lvl-h" id="mv-lvl-h">Level 8</h2></div>' +
        '<p class="mv-lvl-p muted" id="mv-lvl-p" style="--mv-k:2"></p>' +
        '<div class="mv-lvl-perks" style="--mv-k:3"><span class="pill amber">' + I("mv-snow", 14) + '+1 streak freeze</span><span class="pill green">' + I("trophy", 14) + '<span class="mv-lvl-badge">Level 8 badge</span></span></div>' +
        '<button class="btn primary mv-lvl-go" type="button" style="--mv-k:4">Continue</button>' +
      "</div>" +
    "</div>") };
  OET.shell.append(O.root);
  Object.assign(O, { hex: $(".mv-hex", O.root), num: $(".mv-hex-n", O.root), h: $(".mv-lvl-h", O.root), p: $(".mv-lvl-p", O.root), badge: $(".mv-lvl-badge", O.root), btn: $(".mv-lvl-go", O.root) });
  let lvlFrom = null, hideT = 0, lvlOn = "";

  function openLevel(L) {
    clearTimeout(hideT);
    lvlOn = OET.current();
    O.num.textContent = L; O.h.textContent = "Level " + L; O.badge.textContent = "Level " + L + " badge";
    O.p.textContent = "You reached Level " + L + ". " + fmt(cap(L) - xp) + " XP to Level " + (L + 1) + ".";
    if (O.root.hidden) lvlFrom = document.activeElement;
    O.root.hidden = false;
    O.root.getBoundingClientRect();
    O.root.classList.add("mv-open");
    O.btn.focus({ preventScroll: true });
    OET.cue("levelup");
    if (!OET.isReduced()) setTimeout(() => { if (O.root.classList.contains("mv-open")) OET.burst(O.hex, { particleCount: 160, spread: 120, startVelocity: 42, scalar: 1 }); }, 700);
  }
  function closeLevel() {
    if (!O.root.classList.contains("mv-open")) return;
    O.root.classList.remove("mv-open");
    hideT = setTimeout(() => { O.root.hidden = true; }, OET.isReduced() ? 0 : 360);
    OET.cue("tap");
    views.forEach((v) => { paintXP(v, xp, { fromZero: true }); retrigger(v.pill, "mv-bump"); });
    if (lvlFrom && lvlFrom.isConnected && lvlFrom !== document.body) lvlFrom.focus({ preventScroll: true });
    lvlFrom = null;
  }
  O.btn.addEventListener("click", closeLevel);
  // A jump to another screen (e.g. a prototype chip outside the shell) closes it, so it never covers Listening's audio,
  // blocks the tour or hides hints there. Every screen exists once the core is ready.
  document.addEventListener("oet:ready", () => $$(".screen[data-screen]").forEach((s) => {
    const n = s.dataset.screen;
    OET.onEnter(n, () => { if (n !== lvlOn) closeLevel(); });
  }), { once: true });
  document.addEventListener("keydown", (e) => {
    if (!O.root.classList.contains("mv-open")) return;
    if (e.key === "Escape") { e.preventDefault(); closeLevel(); }
    else if (e.key === "Tab") { e.preventDefault(); O.btn.focus(); } // Continue is the only control
  });

  /* ---------- Home: Today card (goal ring + XP) ---------- */
  const T = {};
  const topSlot = OET.slot("home-top");
  if (topSlot) {
    const root = make(
      '<section class="card mv-today rise" style="--i:1" aria-labelledby="mv-today-h"><div class="mv-today-in">' +
        '<div class="mv-today-main">' +
          '<div class="mv-ring" aria-hidden="true"><svg viewBox="0 0 100 100"><defs><linearGradient id="mv-grad" x1="0" y1="0" x2="1" y2="1"><stop offset="0" style="stop-color:var(--green)"/><stop offset="1" style="stop-color:color-mix(in srgb, var(--green) 40%, var(--blue))"/></linearGradient></defs>' +
            '<circle class="mv-trk" cx="50" cy="50" r="42"/><circle class="mv-val" cx="50" cy="50" r="42"/></svg>' +
            '<span class="mv-ring-c"><b class="mv-pct tnum">0%</b><span class="mv-ok">' + I("check", 22) + "</span></span></div>" +
          '<div class="mv-today-txt">' +
            '<span class="mv-today-top"><span class="eyebrow" id="mv-today-h">Today</span><span class="pill green mv-donepill" hidden>' + I("check", 14) + "Goal complete</span></span>" +
            '<span class="mv-mins"><b class="mv-min tnum">0</b><span class="muted">/ <span class="mv-goaln tnum">45</span> min</span></span>' +
            '<span class="mv-left muted" aria-live="polite"></span>' +
            '<button class="btn ghost mv-log" type="button">' + I("mv-plus", 18) + "Log 15 min</button>" +
          "</div>" +
        "</div>" +
        '<div class="mv-sep" aria-hidden="true"></div>' +
        xpHTML() +
      "</div></section>");
    topSlot.append(root);
    Object.assign(T, { root, ring: $(".mv-ring", root), val: $(".mv-val", root), pct: $(".mv-pct", root), min: $(".mv-min", root), goalN: $(".mv-goaln", root),
      left: $(".mv-left", root), pill: $(".mv-donepill", root), log: $(".mv-log", root), xp: bindXP(root) });
    views.push(T.xp);
    T.log.addEventListener("click", logMinutes);
  }

  function setDone(done) {
    T.root.classList.toggle("mv-done", done);
    T.pill.hidden = !done;
    T.left.textContent = done ? "Daily goal complete. Nice work, Amira." : (goal - mins) + " min to reach your daily goal";
  }
  function paintToday(from, fromZero, hold) {
    const pct = Math.min(100, (mins / goal) * 100), p0 = Math.min(100, (from / goal) * 100);
    ringTo(T.val, pct, fromZero);
    tween(T.min, from, mins, 900);
    tween(T.pct, Math.round(p0), Math.round(pct), 900, (v) => v + "%");
    T.goalN.textContent = goal;
    if (!hold) setDone(mins >= goal);
  }
  let doneT = 0;
  function logMinutes() {
    const old = mins, closes = old < goal && old + 15 >= goal;
    mins += 15;
    OET.cue("tap");
    paintToday(old, false, closes);
    if (!closes) return;
    clearTimeout(doneT);
    doneT = setTimeout(() => { // the ring finishes closing first
      setDone(mins >= goal);
      if (OET.current() !== "home") return;
      retrigger(T.ring, "mv-bump");
      OET.cue("success");
      OET.burst(T.ring, { particleCount: 70, spread: 80, startVelocity: 30 });
    }, OET.isReduced() ? 0 : 950);
  }

  // +20 XP when a task in Today's plan becomes done (the core toggles .done in its own click handler)
  document.addEventListener("click", (e) => {
    const task = e.target.closest ? e.target.closest("#tasks .task") : null;
    if (!task || !T.xp) return;
    const was = task.classList.contains("done");
    setTimeout(() => {
      if (was || !task.classList.contains("done") || paid.has(task)) return;
      paid.add(task);
      if (OET.isReduced()) OET.toast("+20 XP");
      award(20, $(".check", task) || task, T.xp);
    }, 0);
  }, true);

  /* ---------- Home side: exam countdown + streak ---------- */
  const PHASES = {
    build: ["Build phase", "Learn each sub-test's format and build accuracy. Aim for one full mock every two weeks."],
    sharpen: ["Sharpen phase", "Timed sections and full mocks. Spend extra time on your lowest sub-test."],
    final: ["Final week", "Light review, early nights, and check your ID and test-day details."]
  };
  // exam starts 09:00; on the next 09:00 after n full days so the day digit reads n when the page opens
  function examAt(n) {
    const t = new Date(); t.setHours(9, 0, 0, 0); t.setDate(t.getDate() + n);
    if (t.getTime() - Date.now() < n * DAY) t.setDate(t.getDate() + 1);
    return t;
  }
  let cdDays = 81, exam = examAt(cdDays), cdTimer = 0, lastD = -1, lastPhase = "";
  const K = {};
  const sideSlot = OET.slot("home-side");
  if (sideSlot) {
    const root = make(
      '<div class="mv-side">' +
        '<section class="card mv-count mv-ph-build rise" style="--i:7" aria-labelledby="mv-count-h">' +
          '<div class="mv-count-top"><span class="tile mv-tile">' + I("mv-cal") + "</span>" +
            '<span class="mv-count-t"><span class="eyebrow mv-eb">Exam day · Example</span><b class="mv-date" id="mv-count-h"></b></span><span class="pill mv-phase"></span></div>' +
          '<div class="mv-digits" role="timer">' +
            '<span class="mv-unit"><span class="mv-num tnum" data-mv-u="d" aria-hidden="true"></span><small>Days</small></span>' +
            '<span class="mv-unit"><span class="mv-num tnum" data-mv-u="h" aria-hidden="true"></span><small>Hours</small></span>' +
            '<span class="mv-unit"><span class="mv-num tnum" data-mv-u="m" aria-hidden="true"></span><small>Min</small></span>' +
          "</div>" +
          '<p class="mv-tip muted"></p>' +
          '<ol class="mv-miles" aria-label="Key dates"></ol>' +
          '<div class="mv-prev" role="group" aria-label="Preview the countdown, example">' +
            '<span>Preview, example</span>' +
            '<button type="button" data-mv-days="81" aria-pressed="true">81 days</button>' +
            '<button type="button" data-mv-days="21" aria-pressed="false">21 days</button>' +
            '<button type="button" data-mv-days="5" aria-pressed="false">5 days</button>' +
          "</div>" +
        "</section>" +
        '<button class="card mv-streak press rise" style="--i:8" type="button" data-go="goals" aria-label="12-day streak, best 19 days. Open goals and streak.">' +
          '<span class="mv-streak-top"><span class="tile amber mv-flame">' + I("flame") + '</span><span class="mv-streak-t"><b>12-day streak</b><span class="muted">Best 19 days · 1 freeze left</span></span>' + I("right") + "</span>" +
          '<span class="mv-week" aria-hidden="true"></span>' +
        "</button>" +
      "</div>");
    sideSlot.append(root);
    const c = $(".mv-count", root);
    Object.assign(K, { root: c, date: $(".mv-date", c), phase: $(".mv-phase", c), digits: $(".mv-digits", c), d: $('[data-mv-u="d"]', c), h: $('[data-mv-u="h"]', c),
      m: $('[data-mv-u="m"]', c), tip: $(".mv-tip", c), miles: $(".mv-miles", c), prev: $(".mv-prev", c) });
    $(".mv-week", root).innerHTML = weekHTML();
    K.prev.addEventListener("click", (e) => {
      const b = e.target.closest("[data-mv-days]");
      if (!b || +b.dataset.mvDays === cdDays) return;
      cdDays = +b.dataset.mvDays; exam = examAt(cdDays);
      $$("[data-mv-days]", K.prev).forEach((x) => x.setAttribute("aria-pressed", String(x === b)));
      OET.cue("select");
      tickCountdown();
    });
  }

  function weekHTML() {
    const now = new Date();
    let h = "";
    for (let k = 6; k >= 0; k--) {
      const d = new Date(now.getFullYear(), now.getMonth(), now.getDate() - k), info = dayInfo(k, d);
      const cls = "mv-wd" + (info.frz ? " mv-wfrz" : info.m > 0 ? " mv-won" : "") + (k === 0 ? " mv-wtd" : "");
      h += '<span class="' + cls + '"><i>' + (info.frz ? I("mv-snow", 14) : info.m > 0 ? I("check", 14) : "") + "</i>" + "SMTWTFS"[d.getDay()] + "</span>";
    }
    return h;
  }

  // per-character roll: only the digits that changed slide out and in
  function roll(box, str) {
    const prev = box.dataset.mvV || "";
    if (prev === str) return;
    box.dataset.mvV = str;
    if (prev.length !== str.length || OET.isReduced()) {
      box.innerHTML = str.split("").map((ch) => '<span class="mv-ch"><span class="mv-cv">' + ch + "</span></span>").join("");
      return;
    }
    const dir = Number(str) < Number(prev) ? "d" : "u";
    str.split("").forEach((ch, i) => {
      const col = box.children[i];
      if (prev[i] === ch || !col) return;
      $$(".mv-out", col).forEach((o) => o.remove());
      const old = col.firstElementChild, nu = document.createElement("span");
      nu.className = "mv-cv mv-in-" + dir; nu.textContent = ch;
      if (old) { old.className = "mv-cv mv-out mv-out-" + dir; old.addEventListener("animationend", () => old.remove(), { once: true }); }
      col.append(nu);
    });
  }

  function paintPhase(d) {
    const key = d > 30 ? "build" : d > 7 ? "sharpen" : "final";
    K.root.classList.remove("mv-ph-build", "mv-ph-sharpen", "mv-ph-final");
    K.root.classList.add("mv-ph-" + key);
    K.phase.textContent = PHASES[key][0];
    K.tip.textContent = PHASES[key][1];
    if (lastPhase && lastPhase !== key) retrigger(K.phase, "mv-bump");
    lastPhase = key;
    K.date.textContent = dfmt(exam, true);
    let html = "", marked = false;
    [["Last full mock", 14], ["Final review week", 7], ["Exam day", 0]].forEach(([label, before]) => {
      const k = d - before, past = before === 14 && k < 0;
      let cls = "";
      if (past) cls = "mv-past"; else if (!marked) { cls = "mv-now"; marked = true; }
      const rel = past ? "Done" : before === 7 && k <= 0 ? "This week" : k > 1 ? "In " + k + " days" : k === 1 ? "Tomorrow" : "Today";
      html += '<li class="mv-mile ' + cls + '"><span class="mv-dot">' + (past ? I("check", 12) : "") + "</span>" +
        "<span><b>" + label + '</b><span class="mv-when">' + dfmt(new Date(exam.getTime() - before * DAY)) + "</span></span>" +
        '<span class="mv-rel">' + rel + "</span></li>";
    });
    K.miles.innerHTML = html;
  }

  function tickCountdown() {
    const ms = Math.max(0, exam.getTime() - Date.now());
    const d = Math.floor(ms / DAY), h = Math.floor((ms % DAY) / 36e5), m = Math.floor((ms % 36e5) / 6e4);
    roll(K.d, pad2(d)); roll(K.h, pad2(h)); roll(K.m, pad2(m));
    K.digits.setAttribute("aria-label", d + " days, " + h + " hours and " + m + " minutes to exam day");
    if (d !== lastD) { lastD = d; paintPhase(d); }
  }
  function startCountdown() {
    lastD = -1;
    tickCountdown();
    if (cdTimer) return;
    cdTimer = setInterval(() => {
      if (OET.current() !== "home") { clearInterval(cdTimer); cdTimer = 0; return; }
      tickCountdown();
    }, 1000);
  }

  OET.onEnter("home", () => {
    goal = readGoal(goal);
    if (T.root) { clearTimeout(doneT); paintToday(0, true, false); paintXP(T.xp, xp, { fromZero: true }); }
    if (K.root) startCountdown();
  });

  /* ---------- Results: +120 XP for this mock ---------- */
  const R = {};
  const resSlot = OET.slot("results-after-hero");
  if (resSlot) {
    const root = make(
      '<section class="card mv-res rise" style="--i:1" aria-label="XP for this mock">' +
        '<div class="mv-res-top"><span class="tile">' + I("spark") + "</span>" +
          '<span class="mv-res-t"><b>+120 XP for this mock</b><span class="muted">Finished mock +80 · Grade B +40</span></span>' +
          '<span class="pill tnum mv-plus">+120 XP</span></div>' +
        xpHTML() +
      "</section>");
    resSlot.append(root);
    Object.assign(R, { root, plus: $(".mv-plus", root), xp: bindXP(root) });
    views.push(R.xp);
  }
  function paintPlus(bump) {
    R.plus.className = "pill tnum mv-plus" + (mockDone ? " green" : "");
    R.plus.innerHTML = mockDone ? I("check", 14) + "Added" : "+120 XP";
    if (bump) retrigger(R.plus, "mv-bump");
  }
  let visit = 0;
  OET.onEnter("results", () => {
    if (!R.root) return;
    const v = ++visit;
    paintPlus(false);
    paintXP(R.xp, xp, { fromZero: true });
    if (mockDone) return; // awarded once; later visits only replay the bar
    setTimeout(() => { // after the score ring and grade pop
      if (v !== visit || mockDone || OET.current() !== "results") return;
      mockDone = true; store("mv-mock", "1");
      award(120, R.plus, R.xp);
      paintPlus(true);
    }, OET.isReduced() ? 0 : 1900);
  });

  /* ---------- Goals and streak screen ---------- */
  const BADGES = [
    { n: "First mock", i: "clip", t: "violet", got: "Earned 4 Oct", how: "Finish a full mock exam" },
    { n: "7-day streak", i: "flame", t: "amber", got: "Earned 6 Oct", how: "Study 7 days in a row" },
    { n: "Reading Grade B", i: "book", t: "green", got: "Earned 4 Oct", how: "Score 350+ in Reading" },
    { n: "Early bird", i: "clock", t: "blue", got: "Earned 2 Oct", how: "Study before 8 am, 5 times" },
    { n: "30-day streak", i: "flame", how: "Study 30 days in a row", prog: "12 of 30 days so far" },
    { n: "Letter pro", i: "pen", how: "Grade B on 5 letters", prog: "2 of 5 letters so far" },
    { n: "Clear speaker", i: "mic", how: "Finish 10 role-plays", prog: "6 of 10 so far" },
    { n: "Grade B in all four", i: "trophy", how: "350+ in all four sub-tests", prog: "2 of 4 sub-tests so far" }
  ];
  const badgesHTML = BADGES.map((b, i) =>
    '<button class="mv-bdg ' + (b.got ? "mv-got" : "mv-lock") + '" type="button" data-mv-b="' + i + '" style="--i:' + i + '" aria-label="' + b.n + (b.got ? ", earned" : ", locked") + '">' +
      '<span class="mv-med' + (b.got ? " mv-t-" + b.t : "") + '">' + I(b.i, 24) + (b.got ? "" : '<span class="mv-lockb">' + I("mv-lock", 12) + "</span>") + "</span>" +
      '<span class="mv-bn">' + b.n + "</span></button>").join("");

  const gsec = OET.registerScreen({
    name: "goals", title: "Goals and streak", tab: "progress", chip: "Goals & streak",
    html:
      '<div class="pad">' +
        '<div class="hello rise" style="--i:0"><span class="eyebrow">Goals and streak</span><h1 class="h1">12 days in a row. Keep it going.</h1></div>' +
        '<div class="mv-gg">' +
          '<div class="stack">' +
            '<section class="card mv-cal rise" style="--i:1" aria-labelledby="mv-month">' +
              '<div class="mv-sum"><span class="mv-bigflame" aria-hidden="true">' + I("flame") + "</span>" +
                '<span class="mv-sum-t"><span class="mv-sum-n"><b class="tnum" data-count="12">12</b><span>day streak</span></span>' +
                '<span class="muted mv-sum-sub">Best 19 days · 1 streak freeze left · Example</span></span></div>' +
              '<div class="mv-cal-head"><h2 class="h2" id="mv-month"></h2><span class="muted mv-cal-sum"></span></div>' +
              '<div class="mv-dow" aria-hidden="true"><span>M</span><span>T</span><span>W</span><span>T</span><span>F</span><span>S</span><span>S</span></div>' +
              '<div class="mv-grid" role="group" aria-label="Study days this month"></div>' +
              '<div class="mv-legend" aria-hidden="true"><span>Less</span><i class="mv-sw"></i><i class="mv-sw mv-l1"></i><i class="mv-sw mv-l2"></i><i class="mv-sw mv-l3"></i><i class="mv-sw mv-l4"></i><span>More</span>' +
                '<span class="mv-lgap">' + I("mv-snow", 14) + "Streak freeze</span></div>" +
            "</section>" +
            '<section class="card mv-ms rise" style="--i:2" aria-labelledby="mv-ms-h">' +
              '<div class="section-head"><h2 class="h2" id="mv-ms-h">Streak milestones</h2><span class="muted tnum mv-bd-c">12 of 30 days</span></div>' +
              '<div class="mv-msw"><i class="mv-tbg" role="progressbar" aria-label="Progress to the 30-day milestone" aria-valuemin="0" aria-valuemax="30" aria-valuenow="12"></i>' +
                '<i class="mv-tfill" style="--mv-f:.109" aria-hidden="true"></i>' +
                '<ol class="mv-nodes">' +
                  '<li class="mv-node mv-got"><span class="mv-medal"><span>7</span></span><b>1 week</b><small>Reached</small></li>' +
                  '<li class="mv-node mv-next"><span class="mv-medal" style="--mv-p:40"><span>30</span></span><b>1 month</b><small>18 days to go</small></li>' +
                  '<li class="mv-node"><span class="mv-medal"><span>100</span></span><b>100 days</b><small>Locked</small></li>' +
                "</ol></div>" +
              '<p class="muted mv-ms-tip">Study a little every day. A streak freeze covers one missed day.</p>' +
            "</section>" +
          "</div>" +
          '<div class="stack">' +
            '<section class="card mv-goal rise" style="--i:3" aria-labelledby="mv-goal-h">' +
              '<div class="section-head"><h2 class="h2" id="mv-goal-h">Daily study goal</h2><span class="pill tnum mv-wk"></span></div>' +
              '<div class="mv-stepper" role="group" aria-labelledby="mv-goal-h">' +
                '<button class="mv-step" type="button" data-mv-step="-5" aria-label="5 minutes less">' + I("mv-minus") + "</button>" +
                '<div class="mv-gv" aria-live="polite" aria-atomic="true"><b class="tnum">45</b><span>min a day</span></div>' +
                '<button class="mv-step" type="button" data-mv-step="5" aria-label="5 minutes more">' + I("mv-plus") + "</button>" +
              "</div>" +
              '<p class="muted mv-goal-note"></p>' +
            "</section>" +
            '<section class="card mv-bd rise" style="--i:4" aria-labelledby="mv-bd-h">' +
              '<div class="section-head"><h2 class="h2" id="mv-bd-h">Badges</h2><span class="muted mv-bd-c">4 of 8 earned</span></div>' +
              '<div class="mv-badges">' + badgesHTML + "</div>" +
              '<p class="muted mv-bd-tip">Tap a badge to see how to earn it.</p>' +
            "</section>" +
            '<button class="link mv-reset" type="button">Reset example progress</button>' +
          "</div>" +
        "</div>" +
      "</div>",
    notes: ["Goals and streak", [
      "This month's calendar shades each day by minutes studied, rings today and marks the day a streak freeze saved the streak.",
      "Milestones at 7, 30 and 100 days, with a progress ring towards the next one.",
      "Earned badges are in colour; tap a locked one to see how to earn it.",
      "Set a daily goal from 15 to 120 minutes. The goal ring on Home updates to match."
    ], "Fixes: a streak shown only as a number, with no history, rewards or goal setting."],
    enter: () => { goal = readGoal(goal); renderCal(); paintGoal(false); }
  });
  const G = { grid: $(".mv-grid", gsec), month: $("#mv-month", gsec), sum: $(".mv-cal-sum", gsec), gv: $(".mv-gv b", gsec), wk: $(".mv-wk", gsec),
    note: $(".mv-goal-note", gsec), minus: $('[data-mv-step="-5"]', gsec), plus: $('[data-mv-step="5"]', gsec) };

  function renderCal() {
    const now = new Date(), y = now.getFullYear(), mo = now.getMonth(), today = now.getDate();
    const lead = (new Date(y, mo, 1).getDay() + 6) % 7, dim = new Date(y, mo + 1, 0).getDate();
    let html = "", days = 0, total = 0;
    for (let i = 0; i < lead; i++) html += '<span class="mv-day mv-pad" aria-hidden="true"></span>';
    for (let d = 1; d <= dim; d++) {
      const date = new Date(y, mo, d);
      let cls = "mv-day", label = date.toLocaleDateString("en-GB", { weekday: "long", day: "numeric", month: "long" }), inner = String(d);
      if (d > today) cls += " mv-fut";
      else {
        const info = dayInfo(today - d, date);
        if (info.frz) { cls += " mv-frz"; label += ": streak freeze used"; inner = I("mv-snow", 16); }
        else {
          cls += " mv-l" + lvl(info.m);
          label += info.m ? ": " + info.m + " min studied" : ": no study";
          if (info.m) { days++; total += info.m; }
        }
      }
      if (d === today) { cls += " mv-td"; label += ", today"; }
      html += '<span class="' + cls + '" role="img" aria-label="' + label + '" style="--mv-d:' + (lead + d) + '">' + inner + "</span>";
    }
    G.grid.innerHTML = html;
    G.month.textContent = now.toLocaleDateString("en-GB", { month: "long", year: "numeric" });
    G.sum.textContent = "Example: " + days + " study days, " + hm(total);
  }

  function paintGoal(bump) {
    G.gv.textContent = goal;
    G.wk.textContent = hm(goal * 7) + " a week";
    G.note.textContent = "Today so far: " + mins + " of " + goal + " min. The ring on Home follows this goal.";
    G.minus.setAttribute("aria-disabled", String(goal <= 15));
    G.plus.setAttribute("aria-disabled", String(goal >= 120));
    if (bump) retrigger(G.gv, "mv-bump");
  }

  $(".mv-stepper", gsec).addEventListener("click", (e) => {
    const b = e.target.closest("[data-mv-step]");
    if (!b || b.getAttribute("aria-disabled") === "true") return;
    const next = Math.max(15, Math.min(120, goal + Number(b.dataset.mvStep)));
    if (next === goal) return;
    goal = next; store("mv-goal", goal);
    OET.cue("select");
    paintGoal(true);
  });

  $(".mv-badges", gsec).addEventListener("click", (e) => {
    const el = e.target.closest("[data-mv-b]"), b = el && BADGES[Number(el.dataset.mvB)];
    if (!b) return;
    OET.actionSheet(b.got ? {
      title: b.n,
      actions: [
        { label: b.got, icon: "check", tone: "green" },
        { label: b.how, icon: b.i },
        { label: "Share this badge", icon: "spark", tone: "blue", run: () => OET.toast("Sharing opens here") }
      ]
    } : {
      title: "Locked: " + b.n,
      actions: [
        { label: b.how, icon: "mv-lock", tone: "amber" },
        { label: b.prog, icon: "trend", tone: "blue" },
        { label: "Go to today's plan", icon: "right", run: () => OET.go("home") }
      ]
    });
  });

  $(".mv-reset", gsec).addEventListener("click", () => {
    ["mv-xp", "mv-mock", "mv-goal"].forEach((k) => store(k, null));
    xp = XP0; goal = GOAL0; mins = MINS0; mockDone = false; paid = new WeakSet();
    views.forEach((v) => paintXP(v, xp));
    paintGoal(true); renderCal();
    OET.toast("Example progress reset");
  });

  OET.addMoreItem({ label: "Goals", icon: "flame", tone: "amber", go: "goals" });

  /* ---------- notes ---------- */
  OET.addNote("home", "Today card: a goal ring fills as your minutes count up. Log 15 min closes it with a glow, a chime and confetti.");
  OET.addNote("home", "Tick a task in Today's plan and +20 XP flies into your level bar. Tick both open tasks and open Results to pass 2,000 XP and reach Level 8.");
  OET.addNote("home", "Exam-day countdown with rolling digits; the phase changes with the time left (Build, Sharpen, Final week). The preview chips show each one.");
  OET.addNote("home", "Streak card shows the last 7 days and opens Goals and streak.");
  OET.addNote("results", "+120 XP for this mock flies into your level bar once; coming back does not add it again.");
})();
