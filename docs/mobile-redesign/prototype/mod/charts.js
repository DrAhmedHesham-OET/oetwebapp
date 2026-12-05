/* Progress analytics module: animated score trend, sub-test bars, radar and weekly minutes. Prefix: ch- */
(function () {
  "use strict";
  const OET = window.OET;
  if (!OET) return;
  const $ = OET.$, $$ = OET.$$;

  /* ---------- example data ---------- */
  const KEYS = ["listening", "reading", "writing", "speaking"];
  const META = {
    listening: { name: "Listening", c: "var(--violet)", tone: "", icon: "head" },
    reading: { name: "Reading", c: "var(--blue)", tone: "blue", icon: "book" },
    writing: { name: "Writing", c: "var(--green)", tone: "green", icon: "pen" },
    speaking: { name: "Speaking", c: "var(--amber)", tone: "amber", icon: "mic" }
  };
  // Weekly practice scores; the last week matches the sub-test cards on Home.
  const DATA = {
    listening: [318, 315, 322, 326, 329, 333, 336, 340],
    reading: [280, 286, 284, 292, 297, 301, 306, 310],
    writing: [310, 312, 309, 316, 320, 323, 327, 330],
    speaking: [346, 343, 349, 353, 357, 361, 366, 370]
  };
  const WEEKS = ["1 Sep", "8 Sep", "15 Sep", "22 Sep", "29 Sep", "6 Oct", "13 Oct", "20 Oct"];
  const MINUTES = [["Mon", 35], ["Tue", 50], ["Wed", 20], ["Thu", 65], ["Fri", 40], ["Sat", 80], ["Sun", 25]];
  const PASS = 350, YMIN = 250, YMAX = 450, GOAL = 45, MMAX = 90, AGO = 3, EXAM_DAYS = 81;
  const N = WEEKS.length, LAST = N - 1;
  const RAD = { cx: 165, cy: 130, R: 84 };
  const ANG = { listening: -Math.PI / 2, reading: 0, writing: Math.PI / 2, speaking: Math.PI };
  const RLBL = { listening: [165, 22, "middle"], reading: [261, 126, "start"], writing: [165, 236, "middle"], speaking: [69, 126, "end"] };

  const last = (k) => DATA[k][LAST];
  const gain = (k) => last(k) - DATA[k][0];
  const r1 = (n) => Math.round(n * 10) / 10;
  const clamp = (n, a, b) => Math.max(a, Math.min(b, n));
  const sg = (n) => (n >= 0 ? "+" : "") + n;
  const swatch = (c) => '<i class="ch-key" style="background:' + c + '"></i>';
  const names = (ks) => { const n = ks.map((k) => META[k].name); return n.length > 1 ? n.slice(0, -1).join(", ") + " and " + n[n.length - 1] : n.join(""); };

  let filter = "all";
  try { const f = localStorage.getItem("ch-filter"); if (f === "all" || KEYS.includes(f)) filter = f; } catch (e) {}
  let geo = null, focusVals = null, tweenRaf = 0, introT = 0, tipIdx = -1, rover = LAST, scrubbing = false;

  /* ---------- styles ---------- */
  OET.css(`
.ch-eyerow { justify-content: space-between; }
.ch-sub { margin: 2px 0 0; font-size: 14.5px; font-weight: 600; }
.ch-seg { grid-auto-columns: auto; margin-bottom: 16px; }
.ch-seg button { min-height: 44px; min-width: 44px; padding: 9px 6px; font-size: 13px; white-space: nowrap; }
@container app (max-width: 400px) { .ch-seg button { padding-inline: 3px; font-size: 12.5px; } }
.ch-grid { display: grid; grid-template-columns: minmax(0, 1fr); gap: 14px; }
.ch-card { padding: 16px; display: grid; gap: 12px; align-content: start; min-width: 0; }
@container app (min-width: 900px) {
  .ch-grid { grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 16px; }
  .ch-wide { grid-column: 1 / -1; }
  .ch-card { padding: 20px; }
}
.ch-cardhead { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; }
.ch-titles { display: grid; gap: 2px; min-width: 0; }
.ch-small { font-size: 12.5px; font-weight: 600; color: var(--muted); }
.ch-cap { margin: 0; font-size: 12px; font-weight: 600; color: var(--muted); display: flex; align-items: center; gap: 8px; }
.ch-key { display: inline-block; width: 10px; height: 10px; border-radius: 4px; flex: none; }
.ch-legend { display: flex; flex-wrap: wrap; gap: 6px 14px; font-size: 12.5px; font-weight: 700; color: var(--muted); }
.ch-legend > span { display: inline-flex; align-items: center; gap: 6px; transition: opacity .3s ease; }
.ch-legend > .ch-off { opacity: .4; }
.ch-dash { display: inline-block; width: 16px; height: 0; border-top: 2px dashed color-mix(in srgb, var(--ink) 55%, transparent); flex: none; }
.ch-dash.ch-old { border-top-style: dotted; border-top-color: var(--muted); }
.ch-tick { display: inline-block; width: 3px; height: 14px; border-radius: 3px; background: var(--ink); flex: none; }
.ch-now { display: grid; justify-items: end; gap: 4px; text-align: right; flex: none; }
.ch-nowlab { font-size: 12px; font-weight: 700; color: var(--muted); }
.ch-now b { font-size: 26px; font-weight: 800; line-height: 1; letter-spacing: -.02em; }
.ch-nowrow { display: flex; align-items: center; gap: 8px; }
.ch-unit { font-size: 13px; font-weight: 700; color: var(--muted); margin-left: 1px; letter-spacing: 0; }
.ch-reset, .ch-reset * { transition: none !important; }

/* trend line chart */
.ch-plot { position: relative; user-select: none; -webkit-user-select: none; }
.ch-svg { display: block; width: 100%; height: auto; overflow: visible; }
.ch-svg text { font-family: var(--font-ui); font-size: 12px; font-weight: 700; fill: var(--muted); }
.ch-svg .ch-xnow { fill: var(--ink); font-weight: 800; }
.ch-gl { stroke: var(--line); stroke-width: 1; }
.ch-pass { stroke: color-mix(in srgb, var(--ink) 55%, transparent); stroke-width: 1.5; stroke-dasharray: 5 5; }
.ch-svg .ch-passlab { fill: var(--ink); font-weight: 800; paint-order: stroke; stroke: var(--surface); stroke-width: 4px; stroke-linejoin: round; }
.ch-ln, .ch-fl { fill: none; stroke-width: 2.5; stroke-linecap: round; stroke-linejoin: round; stroke-dasharray: 1 2; stroke-dashoffset: 0;
  transition: stroke-dashoffset 1.2s var(--spring) var(--ch-d, 0ms), opacity .35s ease, stroke .5s ease; }
.ch-fl { stroke: var(--ch-c); stroke-width: 3; }
.ch-d0 { stroke-dashoffset: 1; }
.ch-area { fill: url(#ch-areag); transition: opacity .6s ease .15s; }
.ch-s0 { stop-color: var(--ch-c); stop-opacity: .28; transition: stop-color .5s ease; }
.ch-s1 { stop-color: var(--ch-c); stop-opacity: 0; transition: stop-color .5s ease; }
.ch-end, .ch-fdot { transform-box: fill-box; transform-origin: center; transition: opacity .3s ease, transform .5s var(--bounce), fill .5s ease; }
.ch-end { stroke: var(--surface); stroke-width: 2; }
.ch-fdot { fill: var(--ch-c); stroke: var(--surface); stroke-width: 2.5; }
.ch-fend { transition: opacity .3s ease; }
.ch-pulse { fill: var(--ch-c); opacity: 0; transform-box: fill-box; transform-origin: center; animation: ch-pulse 2s ease-out 1.2s infinite; }
@keyframes ch-pulse { 0% { transform: scale(1); opacity: .45; } 80%, 100% { transform: scale(3.4); opacity: 0; } }
.ch-svg.ch-one .ch-ln, .ch-svg.ch-one .ch-end { opacity: 0; }
.ch-svg.ch-all .ch-fl, .ch-svg.ch-all .ch-area, .ch-svg.ch-all .ch-fend { opacity: 0; }
.ch-svg.ch-one .ch-epulse { display: none; }
.ch-svg.ch-pre .ch-area, .ch-svg.ch-pre .ch-fend, .ch-svg.ch-pre .ch-end { opacity: 0; }
.ch-svg.ch-pre .ch-end, .ch-svg.ch-pre .ch-fdot { transform: scale(0); }
.ch-svg.ch-intro .ch-area { transition-delay: .6s; }
.ch-svg.ch-intro .ch-end, .ch-svg.ch-intro .ch-fend, .ch-svg.ch-intro .ch-fdot { transition-delay: 1s; }
.ch-guide { stroke: var(--muted); stroke-width: 1; stroke-dasharray: 3 4; opacity: 0; transition: opacity .15s ease, transform .3s var(--spring); }
.ch-guide.ch-on { opacity: .8; }
.ch-hdg { transition: transform .3s var(--spring); }
.ch-hd { opacity: 0; stroke: var(--surface); stroke-width: 2.5; transform: scale(.3); transform-box: fill-box; transform-origin: center; transition: opacity .15s ease, transform .3s var(--bounce); }
.ch-hd.ch-on { opacity: 1; transform: none; }
.ch-hits { position: absolute; inset: 0; touch-action: pan-y; }
.ch-hit { position: absolute; padding: 0; border: 0; background: none; border-radius: 12px; cursor: crosshair; }
.ch-hit:focus-visible { outline: 2px solid var(--violet); outline-offset: -2px; }
.ch-tip { position: absolute; left: 0; top: 0; z-index: 2; pointer-events: none; display: grid; gap: 4px; min-width: 120px; padding: 9px 11px; border-radius: 14px;
  background: var(--ink); color: var(--canvas); font-size: 12.5px; font-weight: 700; white-space: nowrap; box-shadow: var(--shadow-lift);
  opacity: 0; transform: translate(var(--ch-tx, 0px), var(--ch-ty, 0px)) scale(.94); transition: opacity .18s ease, transform .32s var(--spring); }
.ch-tip.ch-on { opacity: 1; transform: translate(var(--ch-tx, 0px), var(--ch-ty, 0px)); }
.ch-tiph, .ch-tipd { font-size: 12px; font-weight: 700; color: color-mix(in srgb, var(--canvas) 70%, transparent); }
.ch-tiprow { display: flex; align-items: center; gap: 8px; }
.ch-tiprow b { margin-left: auto; padding-left: 12px; font-weight: 800; }

/* sub-test bars */
.ch-bars { display: grid; gap: 4px; margin-inline: -10px; }
.ch-brow { display: grid; gap: 8px; width: 100%; padding: 10px; border: 0; border-radius: 16px; background: none; text-align: left; min-height: 44px;
  transition: background .2s ease, opacity .3s ease, transform .22s var(--spring); }
.ch-brow:active { transform: scale(.985); }
@media (hover: hover) { .ch-brow:hover { background: var(--surface-2); } }
.ch-brow[aria-pressed="true"] { background: color-mix(in srgb, var(--lavender) 75%, var(--surface)); }
.ch-bars.ch-f .ch-brow:not([aria-pressed="true"]) { opacity: .5; }
.ch-bhead { display: flex; align-items: center; justify-content: space-between; gap: 8px; min-width: 0; }
.ch-bname { display: inline-flex; align-items: center; gap: 8px; font-weight: 800; }
.ch-bright { display: inline-flex; align-items: center; gap: 8px; }
.ch-bval { font-size: 13px; font-weight: 700; color: var(--muted); white-space: nowrap; }
.ch-bval b { color: var(--ink); font-size: 15px; font-weight: 800; }
.ch-trackwrap { position: relative; display: block; }
.ch-track { position: relative; display: block; height: 10px; border-radius: 99px; background: color-mix(in srgb, var(--ink) 8%, transparent); overflow: hidden; }
.ch-fill { position: absolute; inset: 0; border-radius: inherit; transform: translateX(-100%); transition: transform 1.1s var(--spring); transition-delay: calc(var(--i, 0) * 110ms + 200ms); }
.ch-in .ch-fill { transform: translateX(calc(var(--ch-w) - 100%)); }
.ch-mark { position: absolute; left: 70%; top: -4px; bottom: -4px; width: 3px; margin-left: -1.5px; border-radius: 3px; background: var(--ink); box-shadow: 0 0 0 2px var(--surface); }

/* radar */
.ch-radar { display: block; width: 100%; max-width: 340px; height: auto; margin: 0 auto; overflow: visible; }
.ch-radar text { font-family: var(--font-ui); }
.ch-ring { fill: none; stroke: var(--line); stroke-width: 1; }
.ch-ring.ch-ringb { stroke: color-mix(in srgb, var(--ink) 55%, transparent); stroke-width: 1.5; stroke-dasharray: 5 5; }
.ch-spoke { stroke: var(--line); stroke-width: 1; }
.ch-rad-old polygon { fill: color-mix(in srgb, var(--muted) 10%, transparent); stroke: var(--muted); stroke-width: 1.5; stroke-dasharray: 2 4; stroke-linecap: round; }
.ch-rad-now polygon { fill: color-mix(in srgb, var(--violet) 20%, transparent); stroke: var(--violet); stroke-width: 2.5; stroke-linejoin: round; }
.ch-rad-old { opacity: 0; transform: scale(.7); transform-origin: 165px 130px; transition: opacity .5s ease .1s, transform .8s var(--spring) .1s; }
.ch-rad-now { transform: scale(0); transform-origin: 165px 130px; transition: transform 1s var(--bounce) .35s; }
.ch-in .ch-rad-old { opacity: 1; transform: none; }
.ch-in .ch-rad-now { transform: none; }
.ch-rv { stroke: var(--surface); stroke-width: 2.5; transform-box: fill-box; transform-origin: center; transition: transform .45s var(--bounce); }
.ch-rv.ch-hl { transform: scale(1.45); }
.ch-rl { transition: opacity .3s ease; }
.ch-radar.ch-f .ch-rl:not(.ch-hl) { opacity: .4; }
.ch-rname { font-size: 13.5px; font-weight: 700; fill: var(--muted); }
.ch-rl.ch-hl .ch-rname { fill: var(--ink); }
.ch-rval { font-size: 14.5px; font-weight: 800; fill: var(--ink); }
.ch-up { fill: var(--green); font-size: 14px; }
.ch-down { fill: var(--amber); font-size: 14px; }

/* minutes column chart */
.ch-cols { display: grid; gap: 6px; }
.ch-colarea { position: relative; height: 120px; margin-top: 20px; display: grid; grid-template-columns: repeat(7, minmax(0, 1fr)); grid-template-rows: 100%; gap: 8px; }
.ch-col { position: relative; height: 100%; display: flex; justify-content: center; align-items: flex-end; }
.ch-colbar { display: block; width: 100%; max-width: 30px; border-radius: 9px 9px 5px 5px; background: color-mix(in srgb, var(--violet) 30%, var(--surface-2));
  transform: scaleY(0); transform-origin: 50% 100%; transition: transform .8s var(--bounce); transition-delay: calc(var(--i, 0) * 60ms + 150ms); }
.ch-met .ch-colbar { background: var(--violet); }
.ch-in .ch-colbar { transform: none; }
.ch-colval { position: absolute; left: 0; right: 0; text-align: center; font-size: 12px; font-weight: 800; color: var(--muted); opacity: 0; transform: translateY(6px);
  transition: opacity .3s ease, transform .5s var(--spring); transition-delay: calc(var(--i, 0) * 60ms + 550ms); }
.ch-met .ch-colval { color: var(--ink); }
.ch-in .ch-colval { opacity: 1; transform: none; }
.ch-goal { position: absolute; left: -2px; right: -2px; height: 0; border-top: 1.5px dashed color-mix(in srgb, var(--ink) 50%, transparent); z-index: 1; pointer-events: none; }
.ch-days { display: grid; grid-template-columns: repeat(7, minmax(0, 1fr)); gap: 8px; text-align: center; font-size: 12px; font-weight: 700; color: var(--muted); }
.ch-days .ch-today { color: var(--violet); font-weight: 800; }

/* next step */
.ch-next { grid-template-rows: auto 1fr auto; }
.ch-nexthead { display: flex; align-items: center; gap: 12px; min-width: 0; }
.ch-nextbody { margin: 0; font-size: 14px; }
.ch-next .btn { justify-self: start; }
`);

  /* ---------- markup ---------- */
  function radarSVG() {
    const { cx, cy, R } = RAD;
    const pt = (k, v) => { const r = (v - YMIN) / (YMAX - YMIN) * R; return [r1(cx + r * Math.cos(ANG[k])), r1(cy + r * Math.sin(ANG[k]))]; };
    const poly = (f) => KEYS.map((k) => pt(k, f(k)).join(",")).join(" ");
    console.assert(pt("reading", YMAX)[0] === cx + R && pt("listening", PASS)[1] === cy - R / 2, "[ch] radar scale");
    const moved = (d) => (d >= 0 ? "up " + d : "down " + -d);
    const label = "Sub-test balance. " + KEYS.map((k) => META[k].name + " " + last(k) + ", " + moved(last(k) - DATA[k][AGO]) + " in 4 weeks").join("; ") + ". Grade B is 350.";
    let s = '<svg class="ch-radar" id="ch-radar" viewBox="0 0 330 260" width="330" height="260" role="img" aria-label="' + label + '">';
    [300, 350, 400, 450].forEach((v) => { s += '<polygon class="ch-ring' + (v === PASS ? " ch-ringb" : "") + '" points="' + poly(() => v) + '"/>'; });
    KEYS.forEach((k) => { const p = pt(k, YMAX); s += '<line class="ch-spoke" x1="' + cx + '" y1="' + cy + '" x2="' + p[0] + '" y2="' + p[1] + '"/>'; });
    s += '<g class="ch-rad-old"><polygon points="' + poly((k) => DATA[k][AGO]) + '"/></g>';
    s += '<g class="ch-rad-now"><polygon points="' + poly(last) + '"/>';
    KEYS.forEach((k) => { const p = pt(k, last(k)); s += '<circle class="ch-rv" data-ch-k="' + k + '" cx="' + p[0] + '" cy="' + p[1] + '" r="5" style="fill:' + META[k].c + '"/>'; });
    s += "</g>";
    KEYS.forEach((k) => {
      const L = RLBL[k], d = last(k) - DATA[k][AGO];
      s += '<g class="ch-rl" data-ch-k="' + k + '"><text class="ch-rname" x="' + L[0] + '" y="' + L[1] + '" text-anchor="' + L[2] + '">' + META[k].name + "</text>" +
        '<text class="ch-rval" x="' + L[0] + '" y="' + (L[1] + 16) + '" text-anchor="' + L[2] + '">' + last(k) + ' <tspan class="' + (d >= 0 ? "ch-up" : "ch-down") + '">' + sg(d) + "</tspan></text></g>";
    });
    return s + "</svg>";
  }

  function barsHTML() {
    return KEYS.map((k, i) => {
      const v = last(k), gap = PASS - v, m = META[k];
      const status = gap <= 0 ? '<span class="pill green">Grade B</span>' : '<span class="pill amber">' + gap + " to go</span>";
      const aria = m.name + " " + v + " out of 500, " + (gap <= 0 ? "Grade B" : gap + " points to Grade B") + ". Show only " + m.name + ".";
      return '<button type="button" class="ch-brow" data-ch-k="' + k + '" aria-pressed="false" aria-label="' + aria + '" style="--i:' + i + '">' +
        '<span class="ch-bhead"><span class="ch-bname">' + swatch(m.c) + m.name + '</span><span class="ch-bright">' + status +
        '<span class="ch-bval"><b class="tnum" data-count="' + v + '">0</b> / 500</span></span></span>' +
        '<span class="ch-trackwrap"><span class="ch-track"><span class="ch-fill" style="--ch-w:' + (v / 5) + "%;background:" + m.c + '"></span></span><span class="ch-mark"></span></span>' +
        "</button>";
    }).join("");
  }

  function colsHTML() {
    const aria = "Minutes studied this week: " + MINUTES.map((d) => d[0] + " " + d[1]).join(", ") + ". Daily goal " + GOAL + " minutes.";
    let s = '<div class="ch-cols" id="ch-cols" role="img" aria-label="' + aria + '"><div class="ch-colarea"><span class="ch-goal" style="bottom:' + r1(GOAL / MMAX * 100) + '%"></span>';
    MINUTES.forEach((d, i) => {
      const pct = r1(d[1] / MMAX * 100);
      s += '<span class="ch-col' + (d[1] >= GOAL ? " ch-met" : "") + '" style="--i:' + i + '"><span class="ch-colbar" style="height:' + pct + '%"></span><span class="ch-colval tnum" style="bottom:calc(' + pct + '% + 4px)">' + d[1] + "</span></span>";
    });
    s += '</div><div class="ch-days">' + MINUTES.map((d, i) => '<span class="' + (i === MINUTES.length - 1 ? "ch-today" : "") + '">' + d[0] + "</span>").join("") + "</div></div>";
    return s;
  }

  const total = MINUTES.reduce((a, d) => a + d[1], 0);
  const metDays = MINUTES.filter((d) => d[1] >= GOAL).length;
  const tabs = ["all"].concat(KEYS).map((k) => '<button type="button" role="tab" aria-selected="' + (k === filter) + '" tabindex="' + (k === filter ? 0 : -1) + '" data-ch-f="' + k + '">' + (k === "all" ? "All" : META[k].name) + "</button>").join("");

  const html =
    '<div class="pad" data-slot="progress">' +
      '<div class="hello rise" style="--i:0">' +
        '<div class="row ch-eyerow"><span class="eyebrow">Progress</span><span class="pill">Example data</span></div>' +
        '<h1 class="h1" id="ch-head"></h1>' +
        '<p class="muted ch-sub" id="ch-sub" aria-live="polite"></p>' +
      "</div>" +
      '<div class="seg ch-seg rise" role="tablist" aria-label="Show sub-test" id="ch-seg" style="--i:1"><span class="knob"></span>' + tabs + "</div>" +
      '<div class="ch-grid">' +
        '<section class="card ch-card ch-wide rise" style="--i:2" aria-labelledby="ch-t-trend">' +
          '<div class="ch-cardhead"><div class="ch-titles"><h2 class="h2" id="ch-t-trend">Score trend</h2><span class="ch-small">Weekly practice scores, last 8 weeks</span></div><div class="ch-now" id="ch-now"></div></div>' +
          '<div class="ch-legend" id="ch-legend">' + KEYS.map((k) => '<span data-ch-k="' + k + '">' + swatch(META[k].c) + META[k].name + "</span>").join("") + "</div>" +
          '<div class="ch-plot" id="ch-plot"></div>' +
          '<p class="ch-cap">Tap or drag along the chart to see each week.</p>' +
        "</section>" +
        '<section class="card ch-card rise" style="--i:3" aria-labelledby="ch-t-bars">' +
          '<div class="ch-titles"><h2 class="h2" id="ch-t-bars">Where you are now</h2><span class="ch-small">Score out of 500. Tap one to focus the page on it.</span></div>' +
          '<div class="ch-bars" id="ch-bars">' + barsHTML() + "</div>" +
          '<p class="ch-cap"><i class="ch-tick"></i>The dark line on each bar is Grade B (350).</p>' +
        "</section>" +
        '<section class="card ch-card rise" style="--i:4" aria-labelledby="ch-t-radar">' +
          '<div class="ch-titles"><h2 class="h2" id="ch-t-radar">Balance across sub-tests</h2><span class="ch-small">Now compared with 4 weeks ago</span></div>' +
          radarSVG() +
          '<div class="ch-legend"><span>' + swatch("var(--violet)") + 'Now</span><span><i class="ch-dash ch-old"></i>4 weeks ago</span><span><i class="ch-dash"></i>Grade B (350)</span></div>' +
          '<p class="ch-cap">Centre is 250, outer edge is 450.</p>' +
        "</section>" +
        '<section class="card ch-card rise" style="--i:5" aria-labelledby="ch-t-min">' +
          '<div class="ch-cardhead"><div class="ch-titles"><h2 class="h2" id="ch-t-min">Minutes studied</h2><span class="ch-small">This week, goal met on ' + metDays + " of 7 days</span></div>" +
            '<div class="ch-now"><span class="ch-nowlab">Total</span><b class="tnum">' + Math.floor(total / 60) + '<span class="ch-unit">h</span> ' + (total % 60) + '<span class="ch-unit">min</span></b></div></div>' +
          colsHTML() +
          '<div class="ch-legend"><span>' + swatch("var(--violet)") + "Goal met</span><span><i class=\"ch-dash\"></i>Daily goal " + GOAL + " min</span></div>" +
        "</section>" +
        '<section class="card ch-card ch-next rise" id="ch-next" style="--i:6" aria-labelledby="ch-next-title">' +
          '<div class="ch-nexthead"><span class="tile" id="ch-next-tile"></span><div class="ch-titles"><span class="eyebrow">Next step</span><h2 class="h2" id="ch-next-title"></h2></div></div>' +
          '<p class="muted ch-nextbody" id="ch-next-body"></p>' +
          '<button type="button" class="btn primary" id="ch-next-btn"></button>' +
        "</section>" +
      "</div>" +
    "</div>";

  const sec = OET.registerScreen({
    name: "progress", title: "Progress", tab: "progress", html, chip: "Progress",
    notes: ["Progress", [
      "Plain-language headline and one sub-test filter that updates every chart at once.",
      "Score trend draws itself on open; tap, drag or use the arrow keys along it to read each week.",
      "Grade B 350 is marked the same way everywhere: dashed line on the trend and radar, a dark tick on each bar.",
      "Radar compares now with 4 weeks ago and grows out from the centre.",
      "Tap a sub-test bar to focus the page on it; Next step turns the gap into a plan.",
      "Minutes studied rise day by day against a 45-minute daily goal."
    ], "Fixes: endless \"Loading…\" and empty trend cards."]
  });

  /* ---------- copy ---------- */
  function headline() {
    if (filter === "all") {
      const best = KEYS.reduce((a, k) => (gain(k) > gain(a) ? k : a));
      const atB = KEYS.filter((k) => last(k) >= PASS);
      const below = KEYS.filter((k) => last(k) < PASS).sort((a, b) => last(b) - last(a));
      let sub = atB.length ? names(atB) + (atB.length === 1 ? " is" : " are") + " at Grade B. " : "";
      sub += below.length ? META[below[0]].name + " is next, " + (PASS - last(below[0])) + " points away." : "All four are at Grade B.";
      return ["Up " + gain(best) + " points in " + META[best].name + " since September.", sub];
    }
    const k = filter, g = gain(k), nm = META[k].name, v = last(k);
    const head = g > 0 ? nm + " is up " + g + " points since September." : g < 0 ? nm + " is down " + -g + " points since September." : nm + " is steady since September.";
    return [head, v >= PASS ? "Now " + v + ": Grade B with " + (v - PASS) + " points to spare." : "Now " + v + ", " + (PASS - v) + " points to Grade B."];
  }

  function nextStep() {
    const k = filter === "all" ? KEYS.reduce((a, b) => (last(b) < last(a) ? b : a)) : filter;
    const nm = META[k].name, gap = PASS - last(k), g = gain(k);
    if (gap <= 0) return { k, title: nm + ": Grade B with " + -gap + " points to spare", body: "One timed " + nm + " practice a week keeps it steady." };
    const weeks = g > 0 ? Math.ceil((gap * LAST) / g) : 0;
    return {
      k, title: (filter === "all" ? "Focus next: " + nm + ", " : nm + ": ") + gap + " points to Grade B",
      body: weeks ? "At about " + Math.max(1, Math.round(g / LAST)) + " points a week, you'd reach 350 in about " + weeks + " weeks" + (weeks * 7 <= EXAM_DAYS ? ", before exam day." : ". A little extra practice each week gets you there sooner.") : "Short, regular practice is the quickest way to move this score."
    };
  }

  /* ---------- trend chart ---------- */
  function linePath(vals) {
    // monotone cubic (Fritsch-Butland): smooth, passes through every point, never overshoots between weeks
    const p = vals.map((v, i) => [geo.x(i), geo.y(v)]), n = p.length, s = [], m = [];
    for (let i = 0; i < n - 1; i++) s.push((p[i + 1][1] - p[i][1]) / (p[i + 1][0] - p[i][0]));
    m[0] = s[0]; m[n - 1] = s[n - 2];
    for (let i = 1; i < n - 1; i++) m[i] = s[i - 1] * s[i] <= 0 ? 0 : 2 / (1 / s[i - 1] + 1 / s[i]);
    let d = "M" + r1(p[0][0]) + "," + r1(p[0][1]);
    for (let i = 0; i < n - 1; i++) {
      const h = (p[i + 1][0] - p[i][0]) / 3;
      d += "C" + r1(p[i][0] + h) + "," + r1(p[i][1] + m[i] * h) + " " + r1(p[i + 1][0] - h) + "," + r1(p[i + 1][1] - m[i + 1] * h) + " " + r1(p[i + 1][0]) + "," + r1(p[i + 1][1]);
    }
    return d;
  }

  const shown = () => (filter === "all" ? KEYS : [filter]);
  const trendLabel = () => "Score trend, weeks of " + WEEKS[0] + " to " + WEEKS[LAST] + ". " + shown().map((k) => META[k].name + " from " + DATA[k][0] + " to " + last(k)).join(", ") + ". Grade B is 350.";
  const hitLabel = (i) => "Week of " + WEEKS[i] + ": " + shown().map((k) => META[k].name + " " + DATA[k][i]).join(", ");

  function setFocusVals(vals) {
    focusVals = vals;
    const svg = $("#ch-plot .ch-svg");
    if (!svg || !geo) return;
    const d = linePath(vals), bx = r1(geo.bottom);
    $(".ch-fl", svg).setAttribute("d", d);
    $(".ch-area", svg).setAttribute("d", d + "L" + r1(geo.x(LAST)) + "," + bx + "L" + r1(geo.x(0)) + "," + bx + "Z");
    $$(".ch-fend circle", svg).forEach((c) => { c.setAttribute("cx", r1(geo.x(LAST))); c.setAttribute("cy", r1(geo.y(vals[LAST]))); });
  }

  function renderTrend(animate) {
    const plot = $("#ch-plot");
    if (!plot) return;
    cancelAnimationFrame(tweenRaf); tweenRaf = 0; clearTimeout(introT);
    const W = Math.max(240, Math.round(plot.clientWidth || 300));
    const H = W >= 560 ? 270 : 230;
    const m = { l: 38, r: 24, t: 14, b: 30 };
    const pw = W - m.l - m.r, ph = H - m.t - m.b, bottom = m.t + ph;
    const x = (i) => m.l + (i * pw) / LAST;
    const y = (v) => m.t + ((YMAX - v) / (YMAX - YMIN)) * ph;
    geo = { W, H, m, pw, ph, bottom, x, y };
    console.assert(y(YMAX) === m.t && y(YMIN) === bottom && x(LAST) === W - m.r, "[ch] trend scale");
    const step = pw / LAST < 46 ? 2 : 1, xl = r1(x(LAST)), x0 = m.l, x1 = W - m.r;

    let s = '<svg class="ch-svg ' + (filter === "all" ? "ch-all" : "ch-one") + '" viewBox="0 0 ' + W + " " + H + '" width="' + W + '" height="' + H + '" role="img" aria-label="' + trendLabel() + '" style="--ch-c:' + META[filter === "all" ? "listening" : filter].c + '">';
    s += '<defs><linearGradient id="ch-areag" x1="0" y1="0" x2="0" y2="1"><stop offset="0" class="ch-s0"/><stop offset="1" class="ch-s1"/></linearGradient></defs>';
    [250, 300, 400, 450].forEach((v) => { const yy = r1(y(v)); s += '<line class="ch-gl" x1="' + x0 + '" x2="' + x1 + '" y1="' + yy + '" y2="' + yy + '"/>'; });
    [250, 300, 350, 400, 450].forEach((v) => { s += '<text x="' + (m.l - 8) + '" y="' + r1(y(v)) + '" dy=".35em" text-anchor="end">' + v + "</text>"; });
    WEEKS.forEach((w, i) => { if ((LAST - i) % step === 0) s += '<text class="' + (i === LAST ? "ch-xnow" : "") + '" x="' + r1(x(i)) + '" y="' + (H - 9) + '" text-anchor="middle">' + w + "</text>"; });
    s += '<line class="ch-pass" x1="' + x0 + '" x2="' + x1 + '" y1="' + r1(y(PASS)) + '" y2="' + r1(y(PASS)) + '"/>';
    s += '<path class="ch-area" d=""/>';
    KEYS.forEach((k) => { s += '<path class="ch-ln" data-ch-k="' + k + '" pathLength="1" style="stroke:' + META[k].c + '" d="' + linePath(DATA[k]) + '"/>'; });
    s += '<path class="ch-fl" pathLength="1" d=""/>';
    s += '<text class="ch-passlab" x="' + (m.l + 8) + '" y="' + r1(y(PASS) - 8) + '">Grade B 350</text>';
    s += '<line class="ch-guide" x1="0" x2="0" y1="' + m.t + '" y2="' + r1(bottom) + '" style="transform:translateX(' + xl + 'px)"/>';
    // All view: each line's latest point pulses too (the focus pulse below covers the single sub-test view)
    KEYS.forEach((k) => { const ey = r1(y(last(k))); s += '<circle class="ch-pulse ch-epulse" r="4" cx="' + xl + '" cy="' + ey + '" style="fill:' + META[k].c + '"/><circle class="ch-end" data-ch-k="' + k + '" r="4" cx="' + xl + '" cy="' + ey + '" style="fill:' + META[k].c + '"/>'; });
    s += '<g class="ch-fend"><circle class="ch-pulse" r="5"/><circle class="ch-fdot" r="5"/></g>';
    KEYS.forEach((k) => { s += '<g class="ch-hdg" data-ch-k="' + k + '" style="transform:translate(' + xl + "px," + r1(y(last(k))) + 'px)"><circle class="ch-hd" r="5.5" style="fill:' + META[k].c + '"/></g>'; });
    s += "</svg>";

    const half = pw / LAST / 2;
    let h = '<div class="ch-hits" role="group" aria-label="Scores by week. Use the arrow keys to move between weeks.">';
    for (let i = 0; i < N; i++) {
      h += '<button type="button" class="ch-hit" data-ch-i="' + i + '" tabindex="' + (i === rover ? 0 : -1) + '" aria-label="' + hitLabel(i) + '" style="left:' + r1(x(i) - half) + "px;width:" + r1(half * 2) + "px;top:" + m.t + "px;height:" + r1(ph) + 'px"></button>';
    }
    h += '</div><div class="ch-tip" aria-hidden="true"></div>';
    plot.innerHTML = s + h;
    tipIdx = -1;

    const svg = $(".ch-svg", plot);
    setFocusVals((filter === "all" ? DATA.listening : DATA[filter]).slice());
    if (!animate || OET.isReduced()) return;
    // freshly inserted, so these start states apply without a transition; the class removals below then animate
    const paths = filter === "all" ? $$(".ch-ln", svg) : [$(".ch-fl", svg)];
    svg.classList.add("ch-pre", "ch-intro");
    paths.forEach((p) => p.classList.add("ch-d0"));
    svg.getBoundingClientRect();
    svg.classList.remove("ch-pre");
    paths.forEach((p, i) => { p.style.setProperty("--ch-d", i * 90 + "ms"); p.classList.remove("ch-d0"); });
    introT = setTimeout(() => svg.classList.remove("ch-intro"), 1800);
  }

  function tweenFocus(from, to) {
    cancelAnimationFrame(tweenRaf); tweenRaf = 0;
    if (OET.isReduced()) { setFocusVals(to.slice()); return; }
    const t0 = performance.now(), D = 700;
    const ease = (p) => { const q = p - 1; return 1 + 2.15 * q * q * q + 1.15 * q * q; }; // back-out, slight overshoot
    const tick = (now) => {
      if (OET.current() !== "progress") { setFocusVals(to.slice()); tweenRaf = 0; return; }
      const p = Math.min(1, (now - t0) / D), e = ease(p);
      setFocusVals(from.map((v, i) => v + (to[i] - v) * e));
      tweenRaf = p < 1 ? requestAnimationFrame(tick) : 0;
    };
    tweenRaf = requestAnimationFrame(tick);
  }

  // apply a change with transitions switched off for these elements only
  function snap(els, fn) {
    els.forEach((e) => { if (e) e.style.transition = "none"; });
    fn();
    if (els[0]) els[0].getBoundingClientRect();
    els.forEach((e) => { if (e) e.style.transition = ""; });
  }

  function switchTrend(prev) {
    const plot = $("#ch-plot"), svg = plot && $(".ch-svg", plot);
    if (!svg || !geo) return;
    hideTip();
    clearTimeout(introT); svg.classList.remove("ch-intro", "ch-pre");
    svg.setAttribute("aria-label", trendLabel());
    $$(".ch-hit", plot).forEach((b) => b.setAttribute("aria-label", hitLabel(+b.dataset.chI)));
    const ln = (k) => $('.ch-ln[data-ch-k="' + k + '"]', svg);
    const setMode = () => { svg.classList.toggle("ch-all", filter === "all"); svg.classList.toggle("ch-one", filter !== "all"); };
    const focusEls = [$(".ch-fl", svg), $(".ch-fend", svg), $(".ch-fdot", svg)].concat($$("stop", svg));

    if (filter !== "all" && prev !== "all") {
      // one sub-test to another: the line morphs into the new shape while its colour shifts
      svg.style.setProperty("--ch-c", META[filter].c);
      tweenFocus((focusVals || DATA[prev]).slice(), DATA[filter]);
      return;
    }
    cancelAnimationFrame(tweenRaf); tweenRaf = 0;
    if (filter !== "all") {
      // all to one: the focus line takes over in place, the other three fade out, the area fades in
      snap(focusEls.concat(ln(filter)), () => { svg.style.setProperty("--ch-c", META[filter].c); setFocusVals(DATA[filter].slice()); setMode(); });
      return;
    }
    // one to all: the current line stays, the other three draw themselves in
    const others = KEYS.filter((k) => k !== prev).map(ln);
    if (!OET.isReduced()) {
      others.forEach((p) => { p.style.transition = "none"; p.classList.add("ch-d0"); });
      svg.getBoundingClientRect();
      others.forEach((p, i) => { p.style.transition = ""; p.style.setProperty("--ch-d", 80 + i * 90 + "ms"); p.classList.remove("ch-d0"); });
    }
    snap(focusEls.concat(ln(prev)), setMode);
  }

  /* ---------- tooltip ---------- */
  function hideTip() {
    tipIdx = -1;
    const plot = $("#ch-plot");
    if (plot) $$(".ch-on", plot).forEach((e) => e.classList.remove("ch-on"));
  }

  function showTip(i) {
    const plot = $("#ch-plot"), svg = plot && $(".ch-svg", plot), tip = plot && $(".ch-tip", plot);
    if (!svg || !tip || !geo) return;
    tipIdx = i;
    const ks = shown(), x = r1(geo.x(i));
    const guide = $(".ch-guide", svg), groups = $$(".ch-hdg", svg).filter((g) => ks.includes(g.dataset.chK));
    let body = '<span class="ch-tiph">Week of ' + WEEKS[i] + "</span>";
    ks.forEach((k) => { body += '<span class="ch-tiprow">' + swatch(META[k].c) + META[k].name + '<b class="tnum">' + DATA[k][i] + "</b></span>"; });
    if (ks.length === 1 && i > 0) {
      const d = DATA[ks[0]][i] - DATA[ks[0]][i - 1];
      body += '<span class="ch-tipd">' + (d > 0 ? "Up " + d + " on the week before" : d < 0 ? "Down " + -d + " on the week before" : "Same as the week before") + "</span>";
    }
    tip.innerHTML = body;
    const w = tip.offsetWidth, h = tip.offsetHeight;
    const ys = ks.map((k) => geo.y(DATA[k][i])), mid = (Math.min.apply(null, ys) + Math.max.apply(null, ys)) / 2;
    const tx = clamp(x > geo.W / 2 ? x - w - 14 : x + 14, 2, geo.W - w - 2);
    const ty = clamp(mid - h / 2, 2, geo.H - h - 2);
    const place = () => {
      guide.style.transform = "translateX(" + x + "px)";
      groups.forEach((g) => { g.style.transform = "translate(" + x + "px," + r1(geo.y(DATA[g.dataset.chK][i])) + "px)"; });
      tip.style.setProperty("--ch-tx", Math.round(tx) + "px"); tip.style.setProperty("--ch-ty", Math.round(ty) + "px");
    };
    // appearing: jump straight to the week; already showing: glide to it
    if (tip.classList.contains("ch-on")) place(); else snap([guide, tip].concat(groups), place);
    guide.classList.add("ch-on"); tip.classList.add("ch-on");
    $$(".ch-hdg", svg).forEach((g) => $(".ch-hd", g).classList.toggle("ch-on", groups.includes(g)));
  }

  function idxAt(clientX) {
    const r = $("#ch-plot").getBoundingClientRect();
    const px = (clientX - r.left) * (geo.W / (r.width || geo.W));
    return clamp(Math.round((px - geo.m.l) / (geo.pw / LAST)), 0, LAST);
  }

  function focusHit(i) {
    const plot = $("#ch-plot");
    rover = i;
    $$(".ch-hit", plot).forEach((b) => { b.tabIndex = +b.dataset.chI === i ? 0 : -1; });
    const b = $('.ch-hit[data-ch-i="' + i + '"]', plot);
    if (b) b.focus();
  }

  /* ---------- page state ---------- */
  function renderHead(animate) {
    const hEl = $("#ch-head"), sEl = $("#ch-sub");
    if (!hEl || !sEl) return;
    const t = headline();
    hEl.textContent = t[0]; sEl.textContent = t[1];
    if (animate && !OET.isReduced()) [hEl, sEl].forEach((el, i) => el.animate([{ opacity: 0, transform: "translateY(8px)" }, { opacity: 1, transform: "none" }], { duration: 420, delay: i * 50, easing: "cubic-bezier(.22,1,.36,1)", fill: "backwards" }));
  }

  function renderNow(animate) {
    const el = $("#ch-now");
    if (!el) return;
    if (filter === "all") {
      el.innerHTML = '<span class="ch-nowlab">At Grade B</span><b class="tnum">' + KEYS.filter((k) => last(k) >= PASS).length + " of 4</b>";
    } else {
      const g = gain(filter);
      el.innerHTML = '<span class="ch-nowlab">Week of ' + WEEKS[LAST] + '</span><span class="ch-nowrow"><span class="pill ' + (g >= 0 ? "green" : "amber") + ' tnum">' + sg(g) + '</span><b class="tnum">' + last(filter) + "</b></span>";
    }
    if (animate && !OET.isReduced()) el.animate([{ opacity: 0, transform: "scale(.9)" }, { opacity: 1, transform: "none" }], { duration: 450, easing: "cubic-bezier(.34,1.56,.64,1)" });
  }

  function renderNext() {
    const n = nextStep(), m = META[n.k];
    const tile = $("#ch-next-tile"), btn = $("#ch-next-btn");
    if (!tile || !btn) return;
    $("#ch-next-title").textContent = n.title;
    $("#ch-next-body").textContent = n.body;
    tile.className = "tile " + m.tone;
    tile.innerHTML = OET.icon(m.icon);
    btn.dataset.chK = n.k;
    btn.innerHTML = "<span></span>" + OET.icon("right");
    btn.firstChild.textContent = "Practise " + m.name;
  }

  function syncAll(animate) {
    const seg = $("#ch-seg");
    if (seg) {
      $$("[data-ch-f]", seg).forEach((b) => { const on = b.dataset.chF === filter; b.setAttribute("aria-selected", String(on)); b.tabIndex = on ? 0 : -1; });
      OET.moveKnob(seg);
    }
    renderHead(animate);
    renderNow(animate);
    $$("#ch-legend [data-ch-k]").forEach((s) => s.classList.toggle("ch-off", filter !== "all" && s.dataset.chK !== filter));
    const bars = $("#ch-bars");
    if (bars) {
      bars.classList.toggle("ch-f", filter !== "all");
      $$(".ch-brow", bars).forEach((b) => b.setAttribute("aria-pressed", String(b.dataset.chK === filter)));
    }
    const radar = $("#ch-radar");
    if (radar) {
      radar.classList.toggle("ch-f", filter !== "all");
      $$("[data-ch-k]", radar).forEach((el) => el.classList.toggle("ch-hl", el.dataset.chK === filter));
    }
    renderNext();
  }

  function setFilter(k) {
    if (k === filter || (k !== "all" && !KEYS.includes(k))) return;
    const prev = filter;
    filter = k;
    try { localStorage.setItem("ch-filter", k); } catch (e) {}
    OET.cue("select");
    syncAll(true);
    switchTrend(prev);
  }

  // restart a class-driven entrance: jump to the start state with transitions off, then animate to the end state
  function replay(el) {
    if (!el) return;
    el.classList.add("ch-reset");
    el.classList.remove("ch-in");
    if (!OET.isReduced()) el.getBoundingClientRect();
    el.classList.remove("ch-reset");
    el.classList.add("ch-in");
  }

  /* ---------- events (bound once; the markup above is static) ---------- */
  const seg = $("#ch-seg", sec), plot = $("#ch-plot", sec);
  seg.addEventListener("click", (e) => { const b = e.target.closest("[data-ch-f]"); if (b) setFilter(b.dataset.chF); });
  seg.addEventListener("keydown", (e) => {
    const t = $$("[data-ch-f]", seg), i = t.findIndex((b) => b.dataset.chF === filter);
    const j = e.key === "ArrowRight" ? (i + 1) % t.length : e.key === "ArrowLeft" ? (i - 1 + t.length) % t.length : e.key === "Home" ? 0 : e.key === "End" ? t.length - 1 : -1;
    if (j < 0) return;
    e.preventDefault();
    setFilter(t[j].dataset.chF);
    t[j].focus();
  });
  $("#ch-bars", sec).addEventListener("click", (e) => { const b = e.target.closest(".ch-brow"); if (b) setFilter(b.dataset.chK === filter ? "all" : b.dataset.chK); });
  $("#ch-next-btn", sec).addEventListener("click", (e) => {
    const k = e.currentTarget.dataset.chK;
    OET.cue("tap");
    OET.go("practice");
    const b = $('#skillSeg [data-skill="' + k + '"]');
    if (b) b.click();
  });

  plot.addEventListener("pointerdown", (e) => {
    if (!geo || !e.target.closest(".ch-hits")) return;
    e.stopPropagation(); // keep page-level swipe and long-press gestures off the chart
    scrubbing = e.pointerType !== "mouse";
    showTip(idxAt(e.clientX));
  });
  plot.addEventListener("pointermove", (e) => {
    if (!geo || !(e.pointerType === "mouse" || scrubbing)) return;
    const i = idxAt(e.clientX);
    if (i === tipIdx) return;
    if (scrubbing) OET.cue("tap");
    showTip(i);
  });
  ["pointerup", "pointercancel"].forEach((t) => plot.addEventListener(t, () => { scrubbing = false; }));
  plot.addEventListener("pointerleave", (e) => { if (e.pointerType === "mouse") hideTip(); });
  plot.addEventListener("focusin", (e) => {
    const b = e.target.closest(".ch-hit");
    if (!b) return;
    rover = +b.dataset.chI;
    $$(".ch-hit", plot).forEach((x) => { x.tabIndex = x === b ? 0 : -1; });
    showTip(rover);
  });
  plot.addEventListener("focusout", (e) => { if (!plot.contains(e.relatedTarget)) hideTip(); });
  plot.addEventListener("keydown", (e) => {
    const b = e.target.closest(".ch-hit");
    if (!b) return;
    const i = +b.dataset.chI;
    if (e.key === "Escape") { hideTip(); return; }
    const j = e.key === "ArrowRight" || e.key === "ArrowUp" ? i + 1 : e.key === "ArrowLeft" || e.key === "ArrowDown" ? i - 1 : e.key === "Home" ? 0 : e.key === "End" ? LAST : null;
    if (j === null) return;
    e.preventDefault();
    focusHit(clamp(j, 0, LAST));
  });
  document.addEventListener("pointerdown", (e) => { if (tipIdx >= 0 && !(e.target.closest && e.target.closest("#ch-plot"))) hideTip(); }, true);

  if (window.ResizeObserver) {
    new ResizeObserver(() => {
      if (OET.current() !== "progress" || !geo) return;
      const w = Math.round(plot.clientWidth);
      // a scrollbar appearing mid-intro resizes the plot: restart the draw-in rather than cutting it short
      if (w > 0 && Math.abs(w - geo.W) > 1) renderTrend(!!$(".ch-intro", plot));
    }).observe(plot);
  }
  // filter tabs size to their text, so re-place the knob once the web font has swapped in
  if (document.fonts && document.fonts.addEventListener) document.fonts.addEventListener("loadingdone", () => { if (OET.current() === "progress") OET.moveKnob(seg); });

  OET.onEnter("progress", () => {
    syncAll(false);
    renderTrend(true);
    replay($("#ch-bars"));
    replay($("#ch-radar"));
    replay($("#ch-cols"));
  });
})();
