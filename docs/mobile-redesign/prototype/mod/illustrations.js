/* Illustrated empty states + loading / empty / error gallery. Prefix: il- */
(function () {
  "use strict";
  const OET = window.OET;
  if (!OET) return;
  const $ = OET.$, $$ = OET.$$, I = OET.icon;
  let uid = 0;

  OET.registerIcon("il-wifi-off", '<path d="M12 20h.01"/><path d="M8.5 16.4a5 5 0 0 1 7 0"/><path d="M5 12.6a10 10 0 0 1 5.2-2.8"/><path d="M15.4 10.3A10 10 0 0 1 19 12.6"/><path d="M2 8.8a15 15 0 0 1 4.2-2.6"/><path d="M10.7 5.1A15 15 0 0 1 22 8.8"/><path d="m2 2 20 20"/>');
  OET.registerIcon("il-copy", '<rect x="9" y="9" width="13" height="13" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/>');

  OET.css(`
/* ---------- illustrations ---------- */
.il-svg { --il-a: var(--violet); --il-soft: var(--lavender); display: block; max-width: 100%; height: auto; overflow: visible; }
.il-svg.il-green { --il-a: var(--green); --il-soft: var(--green-soft); }
.il-svg.il-amber { --il-a: var(--amber); --il-soft: var(--amber-soft); }
.il-svg.il-blue { --il-a: var(--blue); --il-soft: var(--blue-soft); }
.il-svg.il-red { --il-a: var(--red); --il-soft: color-mix(in srgb, var(--red) 14%, var(--surface)); }
.il-svg .il-bg { fill: var(--il-soft); }
.il-svg .il-sh { fill: color-mix(in srgb, var(--ink) 10%, transparent); }
.il-svg .il-pp { fill: var(--surface); stroke: color-mix(in srgb, var(--il-a) 22%, var(--line)); stroke-width: 2; stroke-linejoin: round; }
.il-svg .il-ac { fill: var(--il-a); }
.il-svg .il-sf { fill: var(--il-soft); }
.il-svg .il-sv { fill: var(--surface); }
.il-svg .il-mu { fill: color-mix(in srgb, var(--muted) 26%, var(--surface)); }
.il-svg .il-st, .il-svg .il-sl, .il-svg .il-ss, .il-svg .il-dash, .il-svg .il-crack, .il-svg .il-trk, .il-svg .il-arc { fill: none; stroke-linecap: round; stroke-linejoin: round; }
.il-svg .il-st { stroke: var(--il-a); stroke-width: 4; }
.il-svg .il-sl { stroke: color-mix(in srgb, var(--muted) 40%, var(--surface)); stroke-width: 3; }
.il-svg .il-ss { stroke: var(--surface); stroke-width: 6; }
.il-svg .il-dash { stroke: color-mix(in srgb, var(--il-a) 45%, var(--line)); stroke-width: 4; stroke-dasharray: 5 6.5; }
.il-svg .il-crack { stroke: color-mix(in srgb, var(--ink) 38%, var(--surface)); stroke-width: 2.5; }
.il-svg .il-lens { fill: color-mix(in srgb, var(--surface) 62%, transparent); stroke: var(--il-a); stroke-width: 5; }
.il-svg .il-pl { fill: color-mix(in srgb, var(--amber) 28%, var(--surface)); stroke: color-mix(in srgb, var(--amber) 55%, var(--surface)); stroke-width: 1.5; }
.il-svg .il-pad { fill: color-mix(in srgb, var(--amber) 48%, var(--surface)); }
.il-svg .il-pd { fill: color-mix(in srgb, var(--amber) 72%, var(--surface)); }
.il-svg .il-trk { stroke: var(--surface); stroke-width: 7; }
.il-svg .il-arc { stroke: var(--il-a); stroke-width: 7; stroke-dasharray: 28 100; }
.il-svg .il-rp { fill: none; stroke: var(--il-a); stroke-width: 2.5; opacity: .3; }
.il-svg .il-z { fill: var(--il-a); font: 800 13px var(--font-ui); }
.il-svg .il-cv { fill: var(--violet); } .il-svg .il-ca { fill: var(--amber); } .il-svg .il-cb { fill: var(--blue); } .il-svg .il-cg { fill: var(--green); }
/* resting pose = base state, so reduced motion leaves a calm still picture */
.il-svg .il-shadow, .il-svg .il-tw, .il-svg .il-pop, .il-svg .il-rp, .il-svg .il-pulse, .il-svg .il-dash, .il-svg .il-arc, .il-svg .il-beat, .il-svg .il-stk { transform-box: fill-box; transform-origin: center; }
.il-svg .il-fl { animation: il-float 4s ease-in-out infinite; }
.il-svg .il-shadow { animation: il-shade 4s ease-in-out infinite; }
.il-svg .il-tw { animation: il-twinkle 2.8s ease-in-out infinite; }
.il-svg .il-dr { stroke-dasharray: 100; animation: il-draw .8s .35s var(--spring) backwards; }
.il-svg .il-pop { animation: il-pop .6s var(--bounce) backwards; }
.il-svg .il-rp { animation: il-ripple 2.6s ease-out infinite; }
.il-svg .il-bl { opacity: .6; animation: il-blink 2.4s ease-in-out infinite; }
.il-svg .il-pulse { animation: il-pulse 2s ease-in-out infinite; }
.il-svg .il-dash { animation: il-rot 14s linear infinite; }
.il-svg .il-arc { animation: il-rot 1.1s linear infinite; }
.il-svg .il-beat { animation: il-pulse 1.8s ease-in-out infinite; }
.il-svg .il-stk { animation: il-stick .5s .85s var(--bounce) backwards; }
.il-svg .il-rock { transform-box: fill-box; transform-origin: 50% 0; animation: il-rock 3.2s ease-in-out infinite; }
.il-svg .il-z { animation: il-zz 3.2s ease-in-out infinite; }
.il-svg .il-scan { animation: il-scan 3.6s ease-in-out infinite; }
.il-svg .il-shk { transform-box: fill-box; transform-origin: 100% 100%; transition: transform .55s var(--bounce); }
.il-svg.il-open .il-shk { transform: translateY(-6px) rotate(-16deg); }
@keyframes il-float { 50% { transform: translateY(-5px); } }
@keyframes il-shade { 50% { transform: scaleX(.82); opacity: .55; } }
@keyframes il-twinkle { 50% { transform: scale(.45) rotate(30deg); opacity: .35; } }
@keyframes il-draw { from { stroke-dashoffset: 100; } }
@keyframes il-pop { from { transform: scale(.4); opacity: 0; } }
@keyframes il-ripple { from { transform: scale(.8); opacity: .55; } to { transform: scale(1.25); opacity: 0; } }
@keyframes il-blink { 0%, 40%, 100% { opacity: .95; } 60%, 85% { opacity: .2; } }
@keyframes il-pulse { 50% { transform: scale(1.08); } }
@keyframes il-rot { to { transform: rotate(360deg); } }
@keyframes il-stick { from { transform: scale(1.4); opacity: 0; } }
@keyframes il-rock { 0%, 100% { transform: rotate(-4deg); } 50% { transform: rotate(4deg); } }
@keyframes il-zz { 0% { opacity: 0; transform: translate(-3px, 6px); } 35%, 65% { opacity: 1; } 100% { opacity: 0; transform: translate(5px, -9px); } }
@keyframes il-scan { 0%, 100% { transform: translate(-12px, -6px); } 50% { transform: translate(2px, 0); } }
@keyframes il-in { from { opacity: 0; transform: translateY(8px); } }
@keyframes il-artin { from { opacity: 0; transform: translateY(10px) scale(.92); } }
@media (prefers-reduced-motion: reduce) { .il-svg *, .il-es *, .il-scr * { animation-delay: 0s !important; transition-delay: 0s !important; } }
html.reduce-motion .il-svg *, html.reduce-motion .il-es *, html.reduce-motion .il-scr * { animation-delay: 0s !important; transition-delay: 0s !important; }

/* ---------- empty state block ---------- */
.il-scr [hidden], .il-es[hidden] { display: none !important; }
.il-es { padding: 22px 18px 20px; display: grid; justify-items: center; align-content: start; text-align: center; gap: 8px; min-width: 0; }
.il-es:not(.card) { padding: 16px 4px 8px; }
.il-es.card, .il-err { background: linear-gradient(180deg, color-mix(in srgb, var(--surface-2) 75%, var(--surface)), var(--surface) 58%); }
.il-err > .il-es { padding: 22px 18px 20px; }
.il-es > * { animation: il-in .55s var(--spring) backwards; }
.il-es > :nth-child(2) { animation-delay: .06s; }
.il-es > :nth-child(3) { animation-delay: .12s; }
.il-es > :nth-child(n+4) { animation-delay: .18s; }
.il-es > .il-es-art { animation-name: il-artin; margin-bottom: 2px; max-width: 100%; }
.il-es-title { text-wrap: balance; overflow-wrap: anywhere; }
.il-es-title:focus { outline: none; }
.il-es-body { margin: 0; max-width: 36ch; font-size: 14.5px; text-wrap: pretty; }
.il-es-btn { margin-top: 8px; min-width: min(220px, 100%); }
.il-actions { display: flex; gap: 10px; width: 100%; max-width: 400px; margin-top: 8px; }
.il-actions .btn { flex: 1; padding: 0 12px; }
.il-chips { display: flex; flex-wrap: wrap; justify-content: center; gap: 8px; margin-top: 2px; }
.il-link { border: 0; background: none; color: var(--violet); font-weight: 800; font-size: 14px; min-height: 44px; padding: 0 12px; }
.il-spinner { width: 18px; height: 18px; border-radius: 50%; border: 2.5px solid color-mix(in srgb, currentColor 28%, transparent); border-top-color: currentColor; animation: spin .7s linear infinite; flex: none; }

/* ---------- gallery screen ---------- */
.il-sr { position: absolute; width: 1px; height: 1px; margin: -1px; padding: 0; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; border: 0; }
.il-lead { margin: 2px 0 0; font-size: 14.5px; max-width: 54ch; text-wrap: pretty; }
.il-tabs { max-width: 560px; }
.il-tabs button { min-height: 44px; }
.il-panel > .section:first-child { margin-top: 18px; }
.il-head { align-items: center; flex-wrap: wrap; }
.il-cap { margin: -4px 0 2px; font-size: 13.5px; text-wrap: pretty; }
.il-grid { display: grid; gap: 12px; min-width: 0; }
.il-solo { max-width: 560px; width: 100%; }
.il-mini { min-height: 44px; padding: 0 14px; border-radius: 14px; font-size: 13.5px; gap: 6px; flex: none; }
.il-scr button:disabled { cursor: default; }
.il-split { justify-content: space-between; }
.il-meta { font-size: 13px; font-weight: 600; }
@container app (min-width: 900px) {
  .il-grid { grid-template-columns: 1fr 1fr; }
  .il-grid > .il-wide { grid-column: 1 / -1; }
  .il-hello .h1 { font-size: 32px; }
}

/* skeleton demo */
.il-load { gap: 10px; }
.il-demo { padding: 16px; display: grid; gap: 12px; min-width: 0; align-content: start; }
.il-demo > .il-tx { justify-self: start; }
.il-lines { display: grid; gap: 4px; justify-items: start; min-width: 0; flex: 1; }
.il-tx { display: inline-block; max-width: 100%; border-radius: 8px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; vertical-align: middle; }
.il-track { height: 8px; border-radius: 99px; background: var(--surface-2); overflow: hidden; }
.il-fill { height: 100%; border-radius: inherit; background: linear-gradient(90deg, var(--violet), var(--blue)); transform-origin: left center; transform: scaleX(0); transition: transform 1s var(--spring) .2s; }
.il-load.il-in .il-fill { transform: scaleX(var(--w, .5)); }
.il-chart { height: 128px; display: grid; grid-template-columns: repeat(7, 1fr); gap: 8px; border-radius: 14px; }
.il-colw { display: grid; grid-template-rows: 1fr auto; gap: 6px; justify-items: center; min-height: 0; }
.il-col { align-self: end; width: 100%; max-width: 28px; border-radius: 8px 8px 4px 4px; background: linear-gradient(180deg, var(--violet), color-mix(in srgb, var(--violet) 50%, var(--blue))); transform-origin: bottom; transform: scaleY(0); transition: transform .8s var(--spring); transition-delay: calc(var(--i, 0) * 60ms + 150ms); }
.il-col.il-best { background: linear-gradient(180deg, var(--green), color-mix(in srgb, var(--green) 55%, var(--blue))); }
.il-load.il-in .il-col { transform: scaleY(1); }
.il-load.skel .il-col, .il-load.skel .il-fill { transition: none; }
.il-day { font-size: 12px; font-weight: 800; color: var(--muted); line-height: 1; }
.il-load.il-in .il-fade { animation: il-in .5s var(--spring) backwards; animation-delay: calc(var(--i, 0) * 70ms); }
.il-rows { display: grid; gap: 8px; min-width: 0; }
.il-row { display: flex; align-items: center; gap: 12px; padding: 12px 14px; border-radius: 20px; background: var(--surface); border: 1px solid var(--line); min-width: 0; }

/* search */
.il-search { padding: 14px; display: grid; gap: 10px; min-width: 0; }
.il-sico { display: grid; place-items: center; }
.il-search input { font-size: 16px; }
.il-clear { width: 44px; height: 44px; margin-right: -10px; border: 0; border-radius: 12px; background: none; color: var(--muted); display: grid; place-items: center; flex: none; }
.il-rlist { display: grid; gap: 8px; }
.il-sugs { display: flex; flex-wrap: wrap; justify-content: center; align-items: center; gap: 8px; margin-top: 4px; }
.il-sug { min-height: 44px; padding: 0 16px; border-radius: 99px; border: 1px solid var(--line); background: var(--surface); color: var(--violet); font-weight: 800; font-size: 13.5px; transition: transform .2s var(--spring), border-color .2s; }
.il-sug:active { transform: scale(.95); }
@media (hover: hover) { .il-sug:hover { border-color: color-mix(in srgb, var(--violet) 40%, var(--line)); } }

/* offline */
.il-off { overflow: hidden; }
.il-banner { display: flex; align-items: center; gap: 12px; padding: 12px 12px 12px 14px; background: var(--amber-soft); border-bottom: 1px solid color-mix(in srgb, var(--amber) 25%, var(--line)); transition: background .4s, border-color .4s; }
.il-bico { width: 36px; height: 36px; border-radius: 12px; display: grid; place-items: center; flex: none; color: var(--amber); background: color-mix(in srgb, var(--amber) 16%, var(--surface)); transition: color .4s, background .4s; }
.il-btxt { flex: 1; min-width: 0; display: grid; line-height: 1.3; }
.il-btxt b { font-size: 14.5px; }
.il-btxt span { font-size: 13px; color: var(--muted); }
.il-bbtn { min-height: 44px; min-width: 76px; padding: 0 14px; border-radius: 14px; border: 1px solid color-mix(in srgb, var(--amber) 35%, var(--line)); background: var(--surface); color: var(--ink); font-weight: 800; font-size: 14px; display: inline-flex; align-items: center; justify-content: center; gap: 6px; flex: none; transition: transform .2s var(--spring), border-color .4s; }
.il-bbtn:active { transform: scale(.95); }
.il-off[data-il-state="il-on"] .il-banner { background: var(--green-soft); border-bottom-color: color-mix(in srgb, var(--green) 25%, var(--line)); }
.il-off[data-il-state="il-on"] .il-bico { color: var(--green); background: color-mix(in srgb, var(--green) 16%, var(--surface)); animation: il-pop .5s var(--bounce); }
.il-off[data-il-state="il-on"] .il-bbtn { border-color: var(--line); }
.il-offlist { padding: 8px; display: grid; gap: 2px; }
.il-orow { display: flex; align-items: center; gap: 12px; padding: 10px; border-radius: 16px; min-width: 0; transition: opacity .4s; }
.il-otx { flex: 1; min-width: 0; display: grid; line-height: 1.35; }
.il-otx b { font-size: 14.5px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.il-otx span { font-size: 13px; }
.il-off:not([data-il-state="il-on"]) .il-need { opacity: .6; }
.il-off:not([data-il-state="il-on"]) .il-npill { background: var(--surface-2); color: var(--muted); }

/* error */
.il-err { overflow: hidden; }
.il-ref { display: flex; flex-wrap: wrap; justify-content: center; align-items: center; gap: 4px 10px; padding: 4px 4px 4px 14px; margin-top: 4px; max-width: 100%; border-radius: 16px; background: var(--surface-2); border: 1px dashed color-mix(in srgb, var(--muted) 35%, var(--line)); }
.il-ref span { font-size: 12px; font-weight: 800; letter-spacing: .08em; text-transform: uppercase; color: var(--muted); }
.il-ref code { font: 800 15px/1.2 var(--font-ui); letter-spacing: .06em; color: var(--ink); }
.il-ref button { width: 44px; height: 44px; border: 0; border-radius: 12px; background: var(--surface); color: var(--ink); display: grid; place-items: center; transition: transform .2s var(--spring); }
.il-ref button:active { transform: scale(.9); }

/* locked */
.il-lock { position: relative; overflow: hidden; isolation: isolate; }
.il-lock::before { content: ""; position: absolute; z-index: -1; left: 50%; top: -100px; width: 340px; height: 260px; margin-left: -170px; border-radius: 50%; background: radial-gradient(closest-side, color-mix(in srgb, var(--violet) 18%, transparent), transparent); pointer-events: none; }
.il-perks { list-style: none; margin: 6px 0 0; padding: 0; display: grid; gap: 8px; text-align: left; width: 100%; max-width: 320px; }
.il-perks li { display: flex; align-items: center; gap: 10px; font-weight: 700; font-size: 14.5px; }
.il-tick { width: 28px; height: 28px; border-radius: 10px; display: grid; place-items: center; background: var(--green-soft); color: var(--green); flex: none; }
`);

  /* ---------- illustration drawings (viewBox 160 x 128) ---------- */
  const spark = (x, y, s, d, cls) => '<g transform="translate(' + x + " " + y + ") scale(" + s + ')"><path class="' + (cls || "il-ac") + ' il-tw" style="animation-delay:' + d + 's" d="M0-7 1.8-1.8 7 0 1.8 1.8 0 7-1.8 1.8-7 0-1.8-1.8z"/></g>';
  const dot = (x, y, r, d, cls) => '<circle class="' + (cls || "il-ac") + ' il-tw" style="animation-delay:' + d + 's" cx="' + x + '" cy="' + y + '" r="' + r + '"/>';
  const conf = (x, y, r, cls, d) => '<g transform="translate(' + x + " " + y + ") rotate(" + r + ')"><rect class="' + cls + ' il-tw" style="animation-delay:' + d + 's" x="-4.5" y="-2" width="9" height="4" rx="2"/></g>';

  // name: [tone, default label, inner markup, hide floor shadow]
  const ART = {
    "empty-results": ["violet", "No results yet",
      '<g class="il-fl">' +
        '<rect class="il-pp" x="50" y="26" width="60" height="76" rx="10"/>' +
        '<rect class="il-ac" x="65" y="19" width="30" height="13" rx="5"/>' +
        '<circle class="il-dash" cx="80" cy="57" r="14"/>' +
        '<path class="il-sl" d="M74 57h12"/>' +
        '<rect class="il-mu" x="62" y="80" width="36" height="5" rx="2.5"/>' +
        '<rect class="il-mu" x="67" y="90" width="26" height="5" rx="2.5"/>' +
      "</g>" + spark(121, 34, 1, 0) + spark(38, 82, .7, .9) + dot(124, 88, 3, .5, "il-cb")],
    "all-done": ["green", "All done",
      '<circle class="il-rp" cx="80" cy="60" r="38"/>' +
      '<g class="il-fl">' +
        '<circle class="il-ac il-pop" cx="80" cy="60" r="30"/>' +
        '<path class="il-ss il-dr" pathLength="100" d="M66 61l9.5 9.5L95 51"/>' +
      "</g>" +
      conf(34, 36, 20, "il-cv", 0) + conf(126, 30, -30, "il-ca", .4) + conf(132, 80, 50, "il-cb", .8) + conf(28, 82, -15, "il-ca", 1.2) +
      dot(48, 18, 3, .6, "il-cb") + dot(116, 104, 3, 1, "il-cv") + spark(110, 14, .8, .3, "il-ca")],
    offline: ["amber", "You are offline",
      '<g class="il-fl">' +
        '<path class="il-pp" d="M54 88H108A16 16 0 0 0 110 56.1A24 24 0 0 0 64 52A19 19 0 0 0 54 88Z"/>' +
        '<path class="il-st il-bl" d="M69.2 65.2a21 21 0 0 1 29.7 0"/>' +
        '<path class="il-st il-bl" style="animation-delay:.35s" d="M76.2 72.2a11 11 0 0 1 15.6 0"/>' +
        '<circle class="il-ac" cx="84" cy="80" r="3.5"/>' +
        '<path class="il-ss" style="stroke-width:9" d="M70 54l30 32"/>' +
        '<path class="il-st" d="M70 54l30 32"/>' +
      "</g>" + dot(30, 40, 3, .3) + spark(132, 34, .8, .8) + dot(134, 96, 2.5, 1.2, "il-cv")],
    error: ["red", "Something went wrong",
      '<g class="il-fl">' +
        '<rect class="il-pp" x="42" y="30" width="76" height="64" rx="11"/>' +
        '<path class="il-sf" d="M42 41a11 11 0 0 1 11-11h54a11 11 0 0 1 11 11v3H42z"/>' +
        '<circle class="il-ac" cx="52" cy="37" r="2.2"/><circle class="il-ac" cx="59" cy="37" r="2.2" style="opacity:.6"/><circle class="il-ac" cx="66" cy="37" r="2.2" style="opacity:.35"/>' +
        '<rect class="il-mu" x="52" y="80" width="18" height="5" rx="2.5"/><rect class="il-mu" x="92" y="52" width="16" height="5" rx="2.5"/>' +
        '<path class="il-crack il-dr" pathLength="100" d="M70 46l9 13-7 8 11 15"/>' +
        '<g transform="rotate(-32 80 64)"><g class="il-stk">' +
          '<rect class="il-pl" x="56" y="57" width="48" height="15" rx="7.5"/>' +
          '<rect class="il-pad" x="72" y="57" width="16" height="15"/>' +
          '<circle class="il-pd" cx="62" cy="61.5" r="1.2"/><circle class="il-pd" cx="62" cy="67.5" r="1.2"/><circle class="il-pd" cx="67" cy="61.5" r="1.2"/><circle class="il-pd" cx="67" cy="67.5" r="1.2"/>' +
          '<circle class="il-pd" cx="93" cy="61.5" r="1.2"/><circle class="il-pd" cx="93" cy="67.5" r="1.2"/><circle class="il-pd" cx="98" cy="61.5" r="1.2"/><circle class="il-pd" cx="98" cy="67.5" r="1.2"/>' +
        "</g></g>" +
      "</g>" +
      '<g transform="translate(118 30)"><circle class="il-ac il-pulse" r="11"/><path class="il-ss" style="stroke-width:3" d="M0-5v4.5"/><circle class="il-sv" cy="4.6" r="1.7"/></g>' +
      dot(32, 96, 3, .7, "il-cv") + spark(34, 34, .7, .2, "il-ca")],
    "no-notifications": ["blue", "No new notifications",
      '<g class="il-fl"><g class="il-rock">' +
        '<path class="il-ac" d="M71 78a9 9 0 0 0 18 0z"/>' +
        '<path class="il-pp" d="M80 30c-14 0-24 10-24 25v13l-7 10h62l-7-10V55c0-15-10-25-24-25z"/>' +
        '<circle class="il-ac" cx="80" cy="27" r="4.5"/>' +
        '<path class="il-st" style="opacity:.45;stroke-width:3" d="M65 60c0-8 4-14 11-16"/>' +
      "</g></g>" +
      '<text class="il-z" x="108" y="46">z</text><text class="il-z" x="118" y="33" style="font-size:16px;animation-delay:.8s">z</text>' +
      spark(36, 40, .7, .4) + dot(124, 82, 3, 1, "il-cv")],
    "search-empty": ["blue", "No matches found",
      '<g class="il-fl">' +
        '<rect class="il-pp" x="40" y="24" width="60" height="76" rx="10"/>' +
        '<rect class="il-mu" x="50" y="38" width="40" height="5" rx="2.5"/>' +
        '<rect class="il-mu" x="50" y="50" width="30" height="5" rx="2.5"/>' +
        '<rect class="il-mu" x="50" y="62" width="36" height="5" rx="2.5"/>' +
        '<rect class="il-mu" x="50" y="74" width="22" height="5" rx="2.5"/>' +
        '<g class="il-scan">' +
          '<path class="il-st" style="stroke-width:8" d="M110 84l13 13"/>' +
          '<circle class="il-lens" cx="99" cy="73" r="16"/>' +
          '<path class="il-st" style="stroke-width:3" d="M94.5 69.5a4.5 4.5 0 1 1 6.3 4.1c-.9.4-1.8 1.2-1.8 2.4"/>' +
          '<circle class="il-ac" cx="99" cy="80.5" r="1.8"/>' +
        "</g>" +
      "</g>" + spark(124, 30, .9, .2) + dot(30, 86, 3, .9, "il-cv")],
    locked: ["violet", "Locked",
      '<g class="il-fl">' +
        '<path class="il-st il-shk" style="stroke-width:7" d="M67 60V47a13 13 0 0 1 26 0v13"/>' +
        '<rect class="il-ac" x="55" y="57" width="50" height="41" rx="12"/>' +
        '<path class="il-ss" style="stroke-width:3;opacity:.35" d="M63 66v20"/>' +
        '<circle class="il-sv" cx="80" cy="73" r="5.5"/>' +
        '<rect class="il-sv" x="77.5" y="75" width="5" height="11" rx="2.5"/>' +
      "</g>" + spark(122, 34, 1, 0) + spark(38, 46, .7, .7) + dot(128, 84, 3, 1.1, "il-ca") + dot(34, 90, 2.5, .4, "il-cb")],
    loading: ["violet", "Loading",
      '<circle class="il-trk" cx="80" cy="62" r="32"/>' +
      '<circle class="il-arc" cx="80" cy="62" r="32" pathLength="100"/>' +
      '<g class="il-beat">' +
        '<path class="il-pp" d="M62 52c6-3.5 12-3.5 18 0v24c-6-3.5-12-3.5-18 0z"/>' +
        '<path class="il-pp" d="M98 52c-6-3.5-12-3.5-18 0v24c6-3.5 12-3.5 18 0z"/>' +
        '<path class="il-sl" style="stroke-width:2" d="M66 59c3.5-1.4 7-1.4 10 0M66 65c3.5-1.4 7-1.4 10 0M84 59c3-1.4 6.5-1.4 10 0"/>' +
      "</g>" + dot(34, 34, 3, .2) + dot(128, 92, 3, .9, "il-cb") + spark(126, 30, .7, .5), true]
  };

  const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[c]);

  function illustration(name, opts) {
    const a = ART[name] || ART["empty-results"];
    const size = Math.max(40, Number(opts && opts.size) || 160);
    const id = "il-t-" + (++uid);
    return '<svg class="il-svg il-' + a[0] + '" viewBox="0 0 160 128" width="' + size + '" height="' + Math.round(size * .8) + '" role="img" aria-labelledby="' + id + '" focusable="false">' +
      '<title id="' + id + '">' + esc((opts && opts.title) || a[1]) + "</title>" +
      '<circle class="il-bg" cx="80" cy="62" r="50"/>' +
      (a[3] ? "" : '<ellipse class="il-sh il-shadow" cx="80" cy="117" rx="28" ry="4"/>') +
      a[2] + "</svg>";
  }

  // card = true gives the standalone centred card; false gives the same block for use inside another card
  function stateBlock(o, card) {
    o = o || {};
    const el = document.createElement("div");
    el.className = (card ? "card " : "") + "il-es";
    if (o.illustration) {
      const art = document.createElement("div");
      art.className = "il-es-art";
      art.setAttribute("aria-hidden", "true"); // the heading already says it
      art.innerHTML = illustration(o.illustration, { size: o.size || 156 });
      el.append(art);
    }
    const h = document.createElement("h3");
    h.className = "h2 il-es-title"; h.tabIndex = -1; h.textContent = o.title || "";
    el.append(h);
    if (o.body) { const p = document.createElement("p"); p.className = "muted il-es-body"; p.textContent = o.body; el.append(p); }
    const a = o.action;
    if (a && a.label) {
      const b = document.createElement("button");
      b.type = "button"; b.className = "btn primary il-es-btn"; b.textContent = a.label;
      if (a.go) b.dataset.go = a.go;
      else if (typeof a.onClick === "function") b.addEventListener("click", (e) => a.onClick(e, el));
      el.append(b);
    }
    return el;
  }
  function emptyState(o) { return stateBlock(o, true); }

  OET.illustration = illustration;
  OET.emptyState = emptyState;

  /* ---------- small helpers ---------- */
  function busy(btn, label, ms, done) {
    clearTimeout(btn._ilT);
    const hadFocus = document.activeElement === btn;
    btn.disabled = true; btn.setAttribute("aria-busy", "true");
    btn.innerHTML = '<span class="il-spinner" aria-hidden="true"></span><span></span>';
    btn.lastChild.textContent = label;
    btn._ilT = setTimeout(() => {
      if (OET.current() !== "states") return; // left the gallery: enterStates resets this button on the next visit
      btn.disabled = false; btn.removeAttribute("aria-busy");
      // disabling a focused button drops focus to <body>; give it back so keyboard users keep their place
      if (hadFocus && (!document.activeElement || document.activeElement === document.body)) btn.focus({ preventScroll: true });
      done();
    }, ms);
  }
  function unbusy(btn, label) { clearTimeout(btn._ilT); btn.disabled = false; btn.removeAttribute("aria-busy"); btn.textContent = label; }
  function swapViews(card, from, to) {
    const h0 = card.offsetHeight;
    from.hidden = true; to.hidden = false;
    const h = $(".il-es-title", to); if (h) h.focus({ preventScroll: true });
    if (OET.isReduced() || !card.animate) return;
    const h1 = card.offsetHeight;
    card.animate([{ height: h0 + "px" }, { height: h1 + "px" }], { duration: 460, easing: "cubic-bezier(.22,1,.36,1)" });
    to.animate([{ opacity: 0, transform: "scale(.96)" }, { opacity: 1, transform: "none" }], { duration: 460, easing: "cubic-bezier(.34,1.56,.64,1)" });
  }

  /* ---------- gallery markup ---------- */
  const DAYS = [["Mon", 42], ["Tue", 68], ["Wed", 30], ["Thu", 84], ["Fri", 56], ["Sat", 92], ["Sun", 14]];
  const ROWS = [["Atlas Series 21: Asthma", "Reading \u00b7 last score 330", "book", "blue", "Part A"], ["Discharge: Mrs L. Chen", "Writing \u00b7 Grade B", "pen", "green", "Letter"], ["Asthma review", "Speaking \u00b7 last score 370", "mic", "", "Role-play"]];
  const tabBtn = (k, label, on) => '<button type="button" role="tab" id="' + k + '-tab" aria-controls="' + k + '-panel" aria-selected="' + (on ? "true" : "false") + '" tabindex="' + (on ? "0" : "-1") + '" data-il-tab="' + k + '">' + label + "</button>";
  const offRow = (t, m, ic, tone, need) => '<div class="il-orow' + (need ? " il-need" : "") + '"><span class="tile ' + tone + '">' + I(ic) + '</span><span class="il-otx"><b>' + t + '</b><span class="muted">' + m + '</span></span><span class="pill ' + (need ? "il-npill" : "green") + '">' + (need ? "Needs internet" : "Saved") + "</span></div>";

  const LOAD_DEMO =
    '<div class="il-load il-grid" id="il-load-demo" aria-busy="false">' +
      '<div class="card il-demo il-fade" style="--i:0">' +
        '<span class="eyebrow il-tx sk">Continue</span>' +
        '<div class="row"><span class="tile blue sk">' + I("book") + '</span><span class="il-lines"><b class="il-tx sk">Nova Practice 08: Sepsis</b><span class="il-tx il-meta muted sk">Reading \u00b7 Part C \u00b7 16 questions</span></span></div>' +
        '<div class="il-track sk"><div class="il-fill" style="--w:.44"></div></div>' +
        '<div class="row il-split"><span class="il-tx il-meta muted sk">7 of 16 answered</span><span class="pill blue sk">' + I("clock", 14) + "22 min left</span></div>" +
      "</div>" +
      '<div class="card il-demo il-fade" style="--i:1">' +
        '<div class="row il-split"><b class="il-tx sk">Minutes practised</b><span class="il-tx il-meta muted sk">This week \u00b7 Example</span></div>' +
        '<div class="il-chart sk" role="img" aria-label="Example chart of minutes practised each day this week, highest on Saturday">' +
          DAYS.map((d, i) => '<div class="il-colw"><i class="il-col' + (d[1] === 92 ? " il-best" : "") + '" style="height:' + d[1] + "%;--i:" + i + '"></i><span class="il-day">' + d[0] + "</span></div>").join("") +
        "</div>" +
      "</div>" +
      '<div class="il-rows il-wide il-fade" style="--i:2">' +
        ROWS.map((r) => '<div class="il-row"><span class="tile ' + r[3] + ' sk">' + I(r[2]) + '</span><span class="il-lines"><b class="il-tx sk">' + r[0] + '</b><span class="il-tx il-meta muted sk">' + r[1] + '</span></span><span class="pill sk">' + r[4] + "</span></div>").join("") +
      "</div>" +
    "</div>";

  const OFF_CARD =
    '<div class="card il-off" id="il-off" data-il-state="il-off">' +
      '<div class="il-banner"><span class="il-bico" aria-hidden="true"></span><span class="il-btxt" role="status"><b></b><span></span></span><button class="il-bbtn" type="button" id="il-off-btn"></button></div>' +
      '<div class="il-offlist">' +
        offRow("Nova Practice 07: Angina", "Reading \u00b7 Part B", "book", "blue", false) +
        offRow("Referral: Mr D. Okafor", "Writing \u00b7 draft", "pen", "green", false) +
        offRow("Nova Practice 08: Sepsis", "Reading \u00b7 Part C", "book", "blue", true) +
        offRow("Atlas Series 13", "Listening \u00b7 audio", "head", "amber", true) +
      "</div>" +
    "</div>";

  const HTML =
    '<div class="pad il-scr">' +
      '<div class="hello rise il-hello" style="--i:0"><span class="eyebrow">States gallery</span><h1 class="h1">Never a blank screen</h1><p class="muted il-lead">What you see while things load, when there is nothing to show yet, and when something goes wrong.</p></div>' +
      '<div class="seg rise il-tabs" role="tablist" aria-label="Kind of state" style="--i:1"><span class="knob"></span>' +
        tabBtn("il-load", "Loading", true) + tabBtn("il-empty", "Empty") + tabBtn("il-problem", "Problems") + tabBtn("il-done", "Success") +
      "</div>" +

      '<div class="il-panel" id="il-load-panel" role="tabpanel" aria-labelledby="il-load-tab">' +
        '<section class="section rise" style="--i:2" aria-labelledby="il-h-skel">' +
          '<div class="section-head il-head"><h2 class="h2" id="il-h-skel">Skeleton loaders</h2><button class="btn ghost il-mini" type="button" id="il-replay">' + I("rotate", 16) + "Replay loading</button></div>" +
          '<p class="muted il-cap">Grey shapes hold the layout, so nothing jumps when your content arrives. Example content.</p>' +
          LOAD_DEMO +
          '<span class="il-sr" role="status" id="il-load-status"></span>' +
        "</section>" +
        '<section class="section rise" style="--i:3" aria-labelledby="il-h-wait">' +
          '<h2 class="h2" id="il-h-wait">Longer waits</h2>' +
          '<p class="muted il-cap">If something takes more than a moment, we say what is happening and roughly how long it takes.</p>' +
          '<div id="il-wait-slot"></div>' +
        "</section>" +
      "</div>" +

      '<div class="il-panel" id="il-empty-panel" role="tabpanel" aria-labelledby="il-empty-tab" hidden>' +
        '<section class="section rise" style="--i:0" aria-labelledby="il-h-empty"><h2 class="h2" id="il-h-empty">Nothing here yet</h2>' +
          '<p class="muted il-cap">An empty list says why it is empty and offers one clear next step.</p><div class="il-grid" id="il-empty-grid"></div></section>' +
        '<section class="section rise" style="--i:1" aria-labelledby="il-h-search"><h2 class="h2" id="il-h-search">Search with no results</h2>' +
          '<p class="muted il-cap">Type to search the example papers, or tap a suggestion.</p>' +
          '<div class="card il-search il-solo">' +
            '<div class="search"><span class="muted il-sico">' + I("search") + '</span><input id="il-q" type="text" enterkeyhint="search" autocomplete="off" spellcheck="false" placeholder="Search papers" aria-label="Search papers" aria-describedby="il-count"><button class="il-clear" type="button" id="il-clear" aria-label="Clear search">' + I("x", 18) + "</button></div>" +
            '<span class="il-meta muted" id="il-count" role="status"></span>' +
            '<div class="il-rlist" id="il-rlist"></div>' +
            '<div id="il-search-slot"></div>' +
          "</div>" +
        "</section>" +
      "</div>" +

      '<div class="il-panel" id="il-problem-panel" role="tabpanel" aria-labelledby="il-problem-tab" hidden>' +
        '<section class="section rise" style="--i:0" aria-labelledby="il-h-off"><h2 class="h2" id="il-h-off">Offline</h2>' +
          '<p class="muted il-cap">A banner at the top says what still works. Retry checks again without leaving the page.</p>' +
          '<div class="il-grid" id="il-off-grid">' + OFF_CARD + "</div></section>" +
        '<section class="section rise" style="--i:1" aria-labelledby="il-h-err"><h2 class="h2" id="il-h-err">Something went wrong</h2>' +
          '<p class="muted il-cap">Your work stays safe, the message is plain, and support gets a reference to find the problem fast.</p><div id="il-err-slot"></div></section>' +
        '<section class="section rise" style="--i:2" aria-labelledby="il-h-lock"><h2 class="h2" id="il-h-lock">Locked feature</h2>' +
          '<p class="muted il-cap">Shows what you would get, instead of a button that does nothing.</p><div id="il-lock-slot"></div></section>' +
      "</div>" +

      '<div class="il-panel" id="il-done-panel" role="tabpanel" aria-labelledby="il-done-tab" hidden>' +
        '<section class="section rise" style="--i:0" aria-labelledby="il-h-done"><h2 class="h2" id="il-h-done">All done</h2>' +
          '<p class="muted il-cap">Finishing something gets a moment of celebration, then a clear way forward.</p><div id="il-done-slot"></div></section>' +
      "</div>" +
    "</div>";

  const sec = OET.registerScreen({
    name: "states", title: "States gallery", chip: "States gallery", html: HTML, enter: enterStates,
    notes: ["States gallery", [
      "Skeletons hold the exact layout while content loads, then the real content fades in. Nothing jumps.",
      "Every empty list says why it is empty and gives one clear next step.",
      "Offline keeps saved papers usable and retries in place; errors keep your work safe and show a support reference.",
      "Locked features show what you would get instead of a dead button.",
      "Illustrations drift gently and stay still when reduce motion is on."
    ], "Fixes: blank gaps, endless \"Loading\u2026\", plain error boxes."]
  });
  OET.addMoreItem({ label: "States gallery", icon: "grid", tone: "blue", go: "states" });

  /* ---------- loading panel ---------- */
  const loadBox = $("#il-load-demo", sec), replayBtn = $("#il-replay", sec), loadStatus = $("#il-load-status", sec);
  let loadT = 0;
  function runSkeleton() {
    clearTimeout(loadT);
    // Replay stays enabled (pressing it again just restarts): disabling it would drop keyboard focus
    loadBox.classList.remove("il-in"); loadBox.classList.add("skel"); loadBox.setAttribute("aria-busy", "true");
    loadStatus.textContent = "Loading";
    loadT = setTimeout(() => {
      loadBox.classList.remove("skel"); void loadBox.offsetWidth; loadBox.classList.add("il-in");
      loadBox.setAttribute("aria-busy", "false"); loadStatus.textContent = "Content loaded";
    }, 1200);
  }
  replayBtn.addEventListener("click", () => { OET.cue("tap"); runSkeleton(); });
  $("#il-wait-slot", sec).replaceWith(stateBlock({
    illustration: "loading", size: 132, title: "Marking your answers",
    body: "This usually takes about 20 seconds. You can leave this page and we will tell you when your feedback is ready.",
    action: { label: "Keep practising", go: "practice" }
  }, true));

  /* ---------- empty panel ---------- */
  $("#il-empty-grid", sec).append(
    stateBlock({ illustration: "empty-results", title: "No results yet", body: "Finish a practice test and your score out of 500 appears here, with the Grade B line marked.", action: { label: "Start a Reading test", go: "reading" } }, true),
    stateBlock({ illustration: "no-notifications", title: "You're all caught up", body: "We'll let you know when feedback is ready or new papers arrive.", action: { label: "Go to Practice", go: "practice" } }, true)
  );

  const PAPERS = [
    ["Nova Practice 07: Angina", "Reading \u00b7 Part B \u00b7 in progress", "book", "reading", "blue"],
    ["Nova Practice 08: Sepsis", "Reading \u00b7 Part C", "book", "reading", "blue"],
    ["Atlas Series 21: Asthma", "Reading \u00b7 last score 330", "book", "reading", "blue"],
    ["Atlas Series 22: Falls", "Reading \u00b7 not started", "book", "reading", "blue"],
    ["Referral: Mr D. Okafor", "Writing \u00b7 referral letter", "pen", "writing", "green"],
    ["Discharge: Mrs L. Chen", "Writing \u00b7 discharge letter", "pen", "writing", "green"]
  ];
  const DEFAULT_Q = "cardiology referral";
  const input = $("#il-q", sec), list = $("#il-rlist", sec), countEl = $("#il-count", sec), clearBtn = $("#il-clear", sec);
  const clearSearch = () => { input.value = ""; renderSearch(); input.focus(); };
  const sEmpty = stateBlock({ illustration: "search-empty", size: 128, title: "", body: "Check the spelling, or search by topic or letter type instead.", action: { label: "Clear search", onClick: clearSearch } }, false);
  const sugs = document.createElement("div");
  sugs.className = "il-sugs";
  sugs.innerHTML = '<span class="il-meta muted">Try</span>';
  ["Referral", "Sepsis", "Asthma"].forEach((s) => {
    const b = document.createElement("button");
    b.type = "button"; b.className = "il-sug"; b.textContent = s;
    b.addEventListener("click", () => { OET.cue("tap"); input.value = s; renderSearch(); });
    sugs.append(b);
  });
  sEmpty.insertBefore(sugs, $(".il-es-btn", sEmpty));
  sEmpty.hidden = true;
  $("#il-search-slot", sec).replaceWith(sEmpty);
  function paperRow(p) {
    const b = document.createElement("button");
    b.type = "button"; b.className = "paper press"; b.dataset.go = p[3];
    b.innerHTML = '<span class="tile ' + p[4] + '">' + I(p[2]) + '</span><span class="grow"><b></b><span class="score-chip"></span></span><span class="muted">' + I("right") + "</span>";
    $("b", b).textContent = p[0]; $(".score-chip", b).textContent = p[1];
    return b;
  }
  function renderSearch() {
    const raw = input.value.trim(), words = raw.toLowerCase().split(/\s+/).filter(Boolean);
    const hits = PAPERS.filter((p) => words.every((w) => (p[0] + " " + p[1]).toLowerCase().indexOf(w) >= 0));
    const none = hits.length === 0;
    list.replaceChildren(...hits.map(paperRow));
    list.hidden = none;
    sEmpty.hidden = !none;
    if (none) $(".il-es-title", sEmpty).textContent = "No papers match \u201c" + raw + "\u201d";
    clearBtn.hidden = !raw;
    countEl.textContent = !raw ? PAPERS.length + " papers" : none ? "No results" : hits.length + (hits.length === 1 ? " result" : " results");
  }
  input.addEventListener("input", renderSearch);
  clearBtn.addEventListener("click", clearSearch);

  /* ---------- problems panel: offline ---------- */
  const offCard = $("#il-off", sec), offBtn = $("#il-off-btn", sec);
  const OFF = {
    "il-off": ["il-wifi-off", "You're offline", "Saved papers still work. Others need internet.", "Retry"],
    "il-on": ["check", "Back online", "Everything is available again.", "Go offline"]
  };
  function setOff(state) {
    const s = OFF[state];
    offCard.dataset.ilState = state;
    $(".il-bico", offCard).innerHTML = I(s[0]);
    $(".il-btxt b", offCard).textContent = s[1];
    $(".il-btxt span", offCard).textContent = s[2];
    unbusy(offBtn, s[3]);
    $$(".il-need .pill", offCard).forEach((p) => { p.textContent = state === "il-on" ? "Ready" : "Needs internet"; p.classList.toggle("green", state === "il-on"); });
  }
  offBtn.addEventListener("click", () => {
    if (offCard.dataset.ilState === "il-on") { OET.cue("tap"); setOff("il-off"); return; }
    $(".il-btxt b", offCard).textContent = "Reconnecting\u2026";
    $(".il-btxt span", offCard).textContent = "Checking your connection.";
    busy(offBtn, "Retrying", 1200, () => { setOff("il-on"); OET.cue("success"); });
  });
  setOff("il-off");

  const OFF_ES_BODY = "It isn't saved on this device yet. Connect to open it, or pick one of your saved papers.";
  const offEs = stateBlock({
    illustration: "offline", size: 132, title: "This paper needs internet", body: OFF_ES_BODY,
    action: { label: "Try again", onClick: (e) => {
      const b = e.currentTarget;
      busy(b, "Checking", 1000, () => {
        b.textContent = "Try again";
        $(".il-es-body", offEs).textContent = "Still no connection. We'll keep trying, and your saved papers work in the meantime.";
        OET.cue("error");
        const art = $(".il-es-art", offEs);
        if (!OET.isReduced() && art && art.animate) art.animate([{ transform: "none" }, { transform: "translateX(-6px)" }, { transform: "translateX(5px)" }, { transform: "translateX(-3px)" }, { transform: "none" }], { duration: 420, easing: "ease-out" });
      });
    } }
  }, true);
  $("#il-off-grid", sec).append(offEs);
  const offEsBtn = $(".il-es-btn", offEs);

  /* ---------- problems panel: error -> success ---------- */
  const REF = "OET-7F3K-29";
  const errCard = document.createElement("div");
  errCard.className = "card il-err il-solo";
  const errBad = stateBlock({ illustration: "error", size: 140, title: "We couldn't load your result", body: "Your answers are saved. Check your connection and try again. If it keeps happening, share this reference with support." }, false);
  const ref = document.createElement("div");
  ref.className = "il-ref";
  ref.innerHTML = "<span>Reference</span><code class=\"tnum\">" + REF + '</code><button type="button" aria-label="Copy support reference">' + I("il-copy", 18) + "</button>";
  const errActions = document.createElement("div");
  errActions.className = "il-actions";
  errActions.innerHTML = '<button class="btn ghost" type="button" data-toast="Support chat opens here with your reference attached">Get help</button><button class="btn primary" type="button" id="il-try">Try again</button>';
  errBad.append(ref, errActions);
  const errOk = stateBlock({ illustration: "all-done", size: 120, title: "Result ready", body: "Reading mock \u00b7 Nova 07. Example result." }, false);
  const okChips = document.createElement("div");
  okChips.className = "il-chips";
  okChips.innerHTML = '<span class="pill green">Grade B</span><span class="pill tnum">360 / 500</span>';
  const okActions = document.createElement("div");
  okActions.className = "il-actions";
  okActions.innerHTML = '<button class="btn primary" type="button" data-go="results">See result</button>';
  const errReset = document.createElement("button");
  errReset.type = "button"; errReset.className = "il-link"; errReset.textContent = "Show the error again";
  errOk.append(okChips, okActions, errReset);
  errOk.hidden = true;
  errCard.append(errBad, errOk);
  $("#il-err-slot", sec).replaceWith(errCard);
  const tryBtn = $("#il-try", errCard);
  tryBtn.addEventListener("click", () => busy(tryBtn, "Retrying", 1300, () => { tryBtn.textContent = "Try again"; swapViews(errCard, errBad, errOk); OET.cue("success"); }));
  errReset.addEventListener("click", () => { OET.cue("tap"); swapViews(errCard, errOk, errBad); });
  $("button", ref).addEventListener("click", () => {
    const fallback = () => OET.toast("Reference: " + REF);
    try { navigator.clipboard.writeText(REF).then(() => OET.toast("Reference copied"), fallback); } catch (err) { fallback(); }
  });
  function resetErr() { unbusy(tryBtn, "Try again"); errBad.hidden = false; errOk.hidden = true; }

  /* ---------- problems panel: locked ---------- */
  const lockCard = stateBlock({ illustration: "locked", size: 140, title: "Speaking mocks are locked", body: "Your plan covers Reading and Listening. Add Speaking to practise full role-plays with an AI patient and get feedback on every criterion." }, true);
  lockCard.classList.add("il-lock", "il-solo");
  const lockPill = document.createElement("span");
  lockPill.className = "pill"; lockPill.innerHTML = I("spark", 14) + "Upgrade";
  lockCard.insertBefore(lockPill, $(".il-es-title", lockCard));
  const perks = document.createElement("ul");
  perks.className = "il-perks";
  perks.innerHTML = ["Unlimited Speaking role-plays", "Feedback on every criterion in minutes", "Everything you have done so far stays"].map((t) => '<li><span class="il-tick">' + I("check", 16) + "</span>" + t + "</li>").join("");
  const lockActions = document.createElement("div");
  lockActions.className = "il-actions";
  lockActions.innerHTML = '<button class="btn ghost" type="button" data-toast="You can add Speaking any time from Billing">Not now</button><button class="btn primary" type="button" id="il-plans">See plans</button>';
  lockCard.append(perks, lockActions);
  $("#il-lock-slot", sec).replaceWith(lockCard);
  $("#il-plans", lockCard).addEventListener("click", () => {
    const svg = $(".il-svg", lockCard); if (svg) svg.classList.add("il-open");
    OET.cue("select"); OET.toast("Plans and prices open here");
  });

  /* ---------- success panel ---------- */
  const doneCard = stateBlock({ illustration: "all-done", size: 168, title: "All done for today", body: "You finished every task in today's plan and kept your streak going. Example figures." }, true);
  doneCard.classList.add("il-solo");
  const doneChips = document.createElement("div");
  doneChips.className = "il-chips";
  doneChips.innerHTML = '<span class="pill amber">' + I("flame", 14) + '12-day streak</span><span class="pill green">' + I("clock", 14) + '36 min practised</span><span class="pill blue">3 of 3 tasks</span>';
  const doneActions = document.createElement("div");
  doneActions.className = "il-actions";
  doneActions.innerHTML = '<button class="btn ghost" type="button" data-go="home">Back to Home</button><button class="btn primary" type="button" id="il-cheer">' + I("spark", 18) + "Celebrate</button>";
  doneCard.append(doneChips, doneActions);
  $("#il-done-slot", sec).replaceWith(doneCard);
  let doneT = 0;
  function celebrate(delay, replay) {
    clearTimeout(doneT);
    doneT = setTimeout(() => {
      if (OET.current() !== "states" || tab !== "il-done") return;
      const art = $(".il-es-art", doneCard);
      if (!art) return;
      if (replay) { art.innerHTML = illustration("all-done", { size: 168 }); OET.cue("success"); }
      OET.burst(art, { particleCount: 110, spread: 90, startVelocity: 34 });
    }, delay);
  }
  $("#il-cheer", doneCard).addEventListener("click", () => celebrate(0, true));

  /* ---------- tabs ---------- */
  const TABS = ["il-load", "il-empty", "il-problem", "il-done"];
  const tabsEl = $(".il-tabs", sec);
  let tab = "il-load";
  function showTab(t, user) {
    tab = t;
    $$('[role="tab"]', tabsEl).forEach((b) => { const on = b.dataset.ilTab === t; b.setAttribute("aria-selected", String(on)); b.tabIndex = on ? 0 : -1; });
    OET.moveKnob(tabsEl);
    TABS.forEach((k) => { $("#" + k + "-panel", sec).hidden = k !== t; });
    if (t === "il-load") runSkeleton(); else clearTimeout(loadT);
    if (t === "il-done") celebrate(user ? 280 : 480, false);
    if (user) OET.cue("tap");
  }
  tabsEl.addEventListener("click", (e) => {
    const b = e.target.closest('[role="tab"]');
    if (!b || b.dataset.ilTab === tab) return;
    showTab(b.dataset.ilTab, true);
  });
  tabsEl.addEventListener("keydown", (e) => {
    const i = TABS.indexOf(tab);
    let n = -1;
    if (e.key === "ArrowRight") n = (i + 1) % TABS.length;
    else if (e.key === "ArrowLeft") n = (i + TABS.length - 1) % TABS.length;
    else if (e.key === "Home") n = 0;
    else if (e.key === "End") n = TABS.length - 1;
    if (n < 0) return;
    e.preventDefault();
    showTab(TABS[n], true);
    $("#" + TABS[n] + "-tab", sec).focus();
  });

  /* ---------- every visit starts from a clean demo ---------- */
  function enterStates() {
    setOff("il-off");
    unbusy(offEsBtn, "Try again");
    $(".il-es-body", offEs).textContent = OFF_ES_BODY;
    resetErr();
    const lsvg = $(".il-svg", lockCard); if (lsvg) lsvg.classList.remove("il-open");
    input.value = DEFAULT_Q; renderSearch();
    showTab(tab, false);
  }
})();
