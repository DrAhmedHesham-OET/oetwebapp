/* Listening exam player: sound check, simulated play-once audio with a live waveform, Part A note completion,
   Part B and C questions, a countdown between parts and a notes sheet. Prefix: ls- */
(function () {
  "use strict";
  const OET = window.OET;
  if (!OET) return;
  const $ = OET.$, $$ = OET.$$;
  const BOUNCE = "cubic-bezier(.34,1.56,.64,1)";

  OET.registerIcon("ls-vol", '<path d="M11 5 6 9H2v6h4l5 4z"/><path d="M15.5 8.5a5 5 0 0 1 0 7"/><path d="M19 5a10 10 0 0 1 0 14"/>');
  OET.registerIcon("ls-play", '<path d="M7 4v16l13-8z"/>');

  /* ---------- paper (fictional) ---------- */
  const PAPER = "Nova Practice 05";
  const SAMPLE = 3.2;          // seconds of the sound-check clip
  const GAP = 5, RESUME = 3;   // countdown before each part, and when coming back to the test
  const BARS = 40, SEGS = 20;  // waveform bars, level-meter segments
  const RING_C = 2 * Math.PI * 42;

  // One simulated audio track per progress chip. Durations are in seconds; Part B plays three short extracts.
  const TRACKS = [
    { chip: "A1", part: "Part A", label: "Extract 1 of 2", title: "Consultation: recurring headaches", dur: 130, kind: "notes",
      who: "Sofia Marsh, 34",
      intro: "You hear a GP talking to a patient called Sofia Marsh. Complete the notes with a word or short phrase.",
      brief: "A GP consultation about headaches. Questions 1 to 6.",
      notes: [
        ["Presenting complaint", ["Main symptom: __", "First noticed about __ ago", "Worse after long shifts at the __"]],
        ["History", ["Takes __ for the pain", "Sleep disturbed by __"]],
        ["Plan", ["Keep a __ for two weeks"]]
      ] },
    { chip: "A2", part: "Part A", label: "Extract 2 of 2", title: "Physiotherapy follow-up", dur: 125, kind: "notes",
      who: "Leon Varga, 67",
      intro: "You hear a physiotherapist talking to a patient called Leon Varga, two weeks after a knee replacement. Complete the notes with a word or short phrase.",
      brief: "A physiotherapy review after knee surgery. Questions 7 to 12.",
      notes: [
        ["Current problems", ["Stiffness is worst in the __", "Night pain scored __ out of 10", "Finds __ difficult"]],
        ["Exercise plan", ["Add __ to the daily routine", "Ice pack for __ minutes after exercise"]],
        ["Follow-up", ["Review in __"]]
      ] },
    { chip: "B", part: "Part B", title: "Workplace extracts", segs: [40, 38, 42], kind: "mcq",
      brief: "Three short workplace extracts, one question each. Questions 13 to 15.",
      qs: [
        { ctx: "Extract 1. You hear a ward manager briefing nurses about a change to handover.", q: "What is changing?",
          opts: ["Handover will take place at the patient's bedside", "Night staff will start handover half an hour earlier", "Only the nurse in charge will write handover notes"] },
        { ctx: "Extract 2. You hear a pharmacist talking to a junior doctor about a prescription.", q: "The pharmacist is concerned that",
          opts: ["the dose is too high for the patient's kidney function", "the new drug interacts with the patient's inhaler", "the prescription has not been signed"] },
        { ctx: "Extract 3. You hear two nurses discussing a patient's fluid balance chart.", q: "What do they agree to do?",
          opts: ["Stop the IV fluids straight away", "Ask the doctor to review the fluid plan", "Weigh the patient twice a day"] }
      ] },
    { chip: "C", part: "Part C", label: "Final extract", title: "Talk: inhaler technique", dur: 140, kind: "mcq",
      intro: "You hear a respiratory nurse specialist giving a talk about inhaler technique.",
      brief: "A talk on inhaler technique. Questions 16 to 18.",
      qs: [
        { q: "What does the speaker say about patients' views of their own technique?",
          opts: ["Most believe they use their inhaler correctly", "Few remember being shown how to use it", "Many would rather take tablets"] },
        { q: "The audit found that the most common error was",
          opts: ["forgetting to shake the inhaler", "breathing in too quickly", "not breathing out first"] },
        { q: "The speaker recommends that clinic staff",
          opts: ["check technique at every visit", "send patients a video to watch at home", "move everyone onto the same device"] }
      ] }
  ];
  let qn = 1;
  TRACKS.forEach((t) => {
    if (t.segs) t.dur = t.segs.reduce((a, b) => a + b, 0);
    t.first = qn;
    qn += t.kind === "notes" ? t.notes.reduce((a, g) => a + g[1].length, 0) : t.qs.length;
  });
  const TOTAL_Q = qn - 1;
  const before = (i) => TRACKS.slice(0, i).reduce((a, t) => a + t.dur, 0);
  const TOTAL = before(TRACKS.length);

  const segEnds = (t) => { let a = 0; return (t.segs || [t.dur]).map((d) => (a += d)); };
  const segAt = (t, e) => { const ends = segEnds(t), i = ends.findIndex((x) => e < x); return i < 0 ? ends.length - 1 : i; };
  const label = (t, e) => (t.segs ? "Extract " + (segAt(t, e) + 1) + " of " + t.segs.length : t.label);
  const short = (l) => l.replace(/ of \d+$/, "");
  const mmss = (s, pad) => { s = Math.max(0, Math.round(s)); const m = Math.floor(s / 60), r = s % 60; return (pad && m < 10 ? "0" : "") + m + ":" + (r < 10 ? "0" : "") + r; };
  // the question ranges in the briefs and the header copy assume these totals
  console.assert(TOTAL_Q === 18 && TOTAL === 515 && TRACKS[2].first === 13 && TRACKS[3].first === 16, "[ls] paper totals");
  console.assert(mmss(65) === "1:05" && mmss(TOTAL, true) === "08:35" && segAt(TRACKS[2], 40) === 1 && short("Extract 2 of 2") === "Extract 2", "[ls] time helpers");

  /* ---------- styles ---------- */
  OET.css(`
.ls-root [hidden], .ls-gap [hidden] { display: none !important; }
.ls-sr { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); white-space: nowrap; }
.ls-root .ls-exit, .ls-root .ls-back, .ls-sheet .ls-nclose { width: 44px; height: 44px; }

/* sound check */
.ls-cw { max-width: 600px; margin-inline: auto; display: grid; gap: 14px; }
.ls-top { justify-content: space-between; padding-top: 10px; }
.ls-sc { padding: 18px; display: grid; gap: 14px; }
.ls-head { display: flex; align-items: center; gap: 10px; }
.ls-step { width: 28px; height: 28px; flex: none; border-radius: 10px; display: grid; place-items: center; background: var(--lavender); color: var(--violet); font-weight: 800; font-size: 13px; }
.ls-ok { margin-left: auto; }
.ls-stage { display: flex; align-items: center; gap: 16px; padding: 4px 0; }
.ls-spk { position: relative; width: 64px; height: 64px; flex: none; border-radius: 22px; display: grid; place-items: center; background: var(--lavender); color: var(--violet); transition: transform .45s var(--bounce); }
.ls-spk::before, .ls-spk::after { content: ""; position: absolute; inset: 0; border-radius: inherit; border: 2px solid var(--violet); opacity: 0; pointer-events: none; }
.ls-playing .ls-spk { transform: scale(1.06); }
.ls-playing .ls-spk::before { animation: ls-ripple 1.4s var(--spring) infinite; }
.ls-playing .ls-spk::after { animation: ls-ripple 1.4s var(--spring) .7s infinite; }
@keyframes ls-ripple { from { opacity: .6; transform: scale(1); } to { opacity: 0; transform: scale(1.55); } }
.ls-meter { flex: 1; min-width: 0; height: 48px; display: flex; align-items: flex-end; gap: 3px; }
.ls-meter i { flex: 1; min-width: 0; border-radius: 99px; background: var(--surface-2); transform-origin: bottom; transform: scaleY(.7); transition: transform .14s var(--spring), background .14s; --ls-c: var(--green); }
.ls-meter i:nth-child(n+14) { --ls-c: var(--amber); }
.ls-meter i:nth-child(n+18) { --ls-c: var(--red); }
.ls-meter i.on { background: var(--ls-c); transform: scaleY(1); }
.ls-cap { margin: 0; font-weight: 700; min-height: 3em; }
.ls-btns { display: flex; flex-wrap: wrap; gap: 10px; }
.ls-btns .btn { flex: 1 1 150px; }
.ls-help { margin: 0; font-size: 13px; }
.ls-rules { padding: 16px 18px; display: grid; gap: 12px; }
.ls-rules ul { list-style: none; margin: 0; padding: 0; display: grid; gap: 10px; }
.ls-rules li { display: flex; align-items: center; gap: 12px; font-weight: 700; font-size: 14.5px; }
.ls-ic { width: 36px; height: 36px; flex: none; border-radius: 12px; display: grid; place-items: center; background: var(--lavender); color: var(--violet); }
.ls-ic.ls-blue { background: var(--blue-soft); color: var(--blue); }
.ls-ic.ls-green { background: var(--green-soft); color: var(--green); }
.ls-wait { display: flex; align-items: center; justify-content: center; flex-wrap: wrap; gap: 4px 10px; color: var(--muted); font-size: 13.5px; font-weight: 700; text-align: center; }
.ls-wait .link { min-height: 44px; }
.ls-go { display: grid; gap: 8px; justify-items: center; animation: ls-pop .6s var(--bounce) both; }
.ls-start { min-height: 60px; font-size: 17px; border-radius: 20px; }
.ls-gonote { font-size: 13px; font-weight: 700; }
@keyframes ls-pop { from { opacity: 0; transform: translateY(16px) scale(.96); } }

/* exam: part chips */
.ls-parts { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); gap: 6px; }
.ls-pc { position: relative; overflow: hidden; min-height: 34px; border-radius: 11px; border: 1px solid var(--line); background: var(--surface); display: flex; align-items: center; justify-content: center; gap: 4px; font-size: 13px; font-weight: 800; color: var(--muted); transition: background .3s, color .3s, border-color .3s; }
.ls-pc svg { display: none; }
.ls-pc > i { position: absolute; left: 0; right: 0; bottom: 0; height: 3px; background: var(--violet); transform-origin: left; transform: scaleX(0); }
.ls-pc[data-ls-s="now"] { background: var(--lavender); color: var(--violet); border-color: transparent; }
.ls-pc[data-ls-s="done"] { background: var(--green-soft); color: var(--green); border-color: transparent; }
.ls-pc[data-ls-s="done"] svg { display: block; animation: ls-pop .5s var(--bounce) both; }
.ls-pc[data-ls-s="done"] > i { opacity: 0; }

/* exam: audio card */
.ls-grid { display: grid; gap: 14px; align-items: start; }
.ls-audio { padding: 16px; display: grid; gap: 12px; }
.ls-arow, .ls-srow { display: flex; align-items: center; justify-content: space-between; flex-wrap: wrap; gap: 8px; }
.ls-at { font-size: 16px; outline: none; }
.ls-wave { height: 56px; display: flex; align-items: center; gap: 3px; }
.ls-wave i { flex: 1; min-width: 2px; height: 100%; border-radius: 99px; background: color-mix(in srgb, var(--muted) 30%, transparent); transform: scaleY(.3); transition: background .35s; }
.ls-wave i.on { background: var(--violet); }
.ls-trow { display: flex; align-items: center; gap: 10px; font-size: 12.5px; font-weight: 800; color: var(--muted); }
.ls-prog, .ls-mprog { flex: 1; height: 6px; border-radius: 99px; background: var(--surface-2); overflow: hidden; }
.ls-prog i, .ls-mprog i { display: block; height: 100%; background: linear-gradient(90deg, var(--violet), var(--blue)); transform-origin: left; transform: scaleX(0); }
.ls-state { display: inline-flex; align-items: center; gap: 8px; font-size: 13px; font-weight: 800; }
.ls-dot { width: 9px; height: 9px; border-radius: 50%; background: var(--muted); }
[data-ls-st="play"] .ls-dot { background: var(--green); animation: ls-blink 1.2s ease-in-out infinite; }
[data-ls-st="hold"] .ls-dot { background: var(--amber); }
[data-ls-st="end"] .ls-dot { background: var(--violet); }
@keyframes ls-blink { 50% { opacity: .3; transform: scale(.75); } }
.ls-skip { min-height: 44px; font-size: 13px; }
[data-ls-st="end"] .ls-skip, [data-ls-st="wait"] .ls-skip { visibility: hidden; }

/* exam: questions */
.ls-q { padding: 16px; display: grid; gap: 12px; scroll-margin: 132px 0 104px; transition: border-color .3s, box-shadow .3s; }
.ls-qhead { display: flex; align-items: flex-start; justify-content: space-between; gap: 10px; }
.ls-qhead b { display: block; font-size: 16px; }
.ls-mhead { padding: 0 4px; }
.ls-intro, .ls-ctx { margin: 0; font-size: 13.5px; }
.ls-saved { flex: none; transition: opacity .25s; }
.ls-saved.ls-saving { opacity: .5; }
.ls-notes h4 { margin: 12px 0 4px; font-size: 12px; letter-spacing: .1em; text-transform: uppercase; color: var(--violet); }
.ls-notes h4:first-child { margin-top: 0; }
.ls-notes ul { list-style: none; margin: 0; padding: 0; display: grid; gap: 4px; }
.ls-line { font-size: 15px; line-height: 1.5; }
.ls-blank { display: inline-flex; align-items: center; gap: 6px; max-width: 100%; vertical-align: middle; margin: 3px 0; }
.ls-n { width: 24px; height: 24px; flex: none; border-radius: 8px; display: grid; place-items: center; background: var(--lavender); color: var(--violet); font-size: 12px; font-weight: 800; }
.ls-blank input { width: 150px; min-width: 0; flex: 1 1 auto; min-height: 44px; padding: 8px 10px; font: inherit; font-size: 16px; font-weight: 700; color: var(--ink); background: var(--surface-2); border: 0; border-bottom: 2px solid var(--line); border-radius: 12px 12px 6px 6px; outline: none; transition: border-color .2s, background .2s, box-shadow .2s; }
.ls-blank input:focus { border-bottom-color: var(--violet); box-shadow: 0 0 0 3px color-mix(in srgb, var(--violet) 20%, transparent); }
.ls-blank input:not(:placeholder-shown) { border-bottom-color: var(--green); background: color-mix(in srgb, var(--green-soft) 70%, var(--surface)); }
.ls-blank .ls-tick { width: 18px; height: 18px; color: var(--green); opacity: 0; transform: scale(0); transition: transform .4s var(--bounce), opacity .2s; }
.ls-blank input:not(:placeholder-shown) ~ .ls-tick { opacity: 1; transform: scale(1); }
.ls-nowpill { display: none; }
.ls-q.ls-now { border-color: color-mix(in srgb, var(--violet) 55%, var(--line)); box-shadow: var(--shadow-lift); }
.ls-q.ls-now .ls-nowpill { display: inline-flex; }
.ls-qq { font-size: 16.5px; }
.ls-opts { display: grid; gap: 10px; }

/* footer (lives in the shell so it stays pinned however long the page is) */
.ls-foot { transition: transform .45s var(--spring), visibility 0s; }
.ls-foot.ls-off { transform: translateY(110%); visibility: hidden; transition: transform .35s var(--spring), visibility 0s .35s; }
.ls-fin.ls-ready { animation: ls-glow 1.8s ease-in-out infinite; }
@keyframes ls-glow { 50% { box-shadow: 0 0 0 6px color-mix(in srgb, var(--violet) 24%, transparent); } }

/* countdown between parts (z 7: above the exam footer, below the core sheets 8 to 11 so a menu opened over it stays on top) */
.ls-gap { position: absolute; inset: 0; z-index: 7; display: grid; place-items: center; padding: 16px; background: color-mix(in srgb, var(--canvas) 72%, transparent); backdrop-filter: blur(10px) saturate(1.2); -webkit-backdrop-filter: blur(10px) saturate(1.2); opacity: 0; visibility: hidden; transition: opacity .3s, visibility 0s .3s; }
.ls-gap.ls-open { opacity: 1; visibility: visible; transition: opacity .3s, visibility 0s; }
.ls-gcard { width: min(100%, 380px); padding: 24px 20px 20px; display: grid; justify-items: center; gap: 10px; text-align: center; box-shadow: var(--shadow-lift); transform: translateY(20px) scale(.94); transition: transform .55s var(--bounce); }
.ls-gap.ls-open .ls-gcard { transform: none; }
.ls-ring { position: relative; width: 132px; height: 132px; margin: 4px 0; }
.ls-ring svg { width: 100%; height: 100%; transform: rotate(-90deg); }
.ls-ring circle { fill: none; stroke-width: 7; }
.ls-rt { stroke: var(--surface-2); }
.ls-rv { stroke: var(--violet); stroke-linecap: round; }
.ls-gn { position: absolute; inset: 0; display: grid; place-items: center; font-size: 46px; font-weight: 800; letter-spacing: -.03em; }
.ls-gb { margin: 0; text-wrap: balance; }
.ls-gcard .btn { margin-top: 6px; }

/* notes sheet */
.ls-scrim { z-index: 6; background: color-mix(in srgb, var(--canvas) 50%, transparent); }
.ls-sheet { z-index: 7; display: grid; gap: 12px; max-height: 74%; touch-action: auto; transform: translateY(calc(100% + 40px)); visibility: hidden; transition: transform .5s var(--spring), visibility 0s .5s; }
.ls-sheet.open { transform: translateY(0); visibility: visible; transition: transform .5s var(--spring), visibility 0s; }
.ls-sheet.dragging { transition: none; }
.ls-grabzone { display: grid; gap: 10px; touch-action: none; cursor: grab; }
.ls-mini { display: block; font-size: 12.5px; font-weight: 700; }
.ls-mprog { flex: none; height: 4px; }
.ls-ta { width: 100%; min-height: 170px; resize: vertical; border: 1.5px solid var(--line); border-radius: 18px; background: var(--canvas); color: var(--ink); font: inherit; font-size: 16px; line-height: 1.6; padding: 12px 14px; outline: none; transition: border-color .2s, box-shadow .2s; }
.ls-ta:focus { border-color: var(--violet); box-shadow: 0 0 0 4px color-mix(in srgb, var(--violet) 16%, transparent); }
.ls-fine { margin: 0; font-size: 12px; }

@container app (min-width: 900px) {
  .ls-grid { grid-template-columns: minmax(0, 400px) minmax(0, 1fr); gap: 18px; }
  .ls-audio { position: sticky; top: 126px; }
  .ls-parts { max-width: 560px; width: 100%; margin-inline: auto; }
  .ls-foot { justify-content: flex-end; }
  .ls-foot .btn { flex: 0 0 200px; }
}
`);

  /* ---------- markup ---------- */
  const SAVED = '<span class="pill green ls-saved">' + OET.icon("check", 14) + "<span>Saved</span></span>";
  const TICK = '<svg class="i ls-tick" aria-hidden="true"><use href="#i-check"/></svg>';
  const meter = Array.from({ length: SEGS }, (_, i) => '<i style="height:' + Math.round(34 + i * 3.4) + '%"></i>').join("");
  const chipsHTML = TRACKS.map((t) => '<span class="ls-pc" role="listitem" data-ls-s="next">' + OET.icon("check", 14) + "<span>" + t.chip + '</span><span class="ls-sr">, not started</span><i></i></span>').join("");
  const mins = Math.round((TOTAL + GAP * TRACKS.length) / 60);

  const HTML =
    '<div class="pad ls-v-check"><div class="ls-cw">' +
      '<div class="row ls-top"><button class="iconbtn ls-exit" type="button" aria-label="Back to Practice">' + OET.icon("left") + "</button>" +
        '<span class="pill blue">' + OET.icon("head", 14) + "Listening</span></div>" +
      '<div class="hello rise" style="--i:0;margin:0"><span class="eyebrow">' + PAPER + '</span><h1 class="h1">Check your sound, then start.</h1>' +
        '<span class="muted" style="font-weight:700;font-size:13.5px">' + TOTAL_Q + " questions · about " + mins + " minutes · Example paper</span></div>" +
      '<section class="card ls-sc rise" style="--i:1" aria-labelledby="ls-sc-h">' +
        '<div class="ls-head"><span class="ls-step">1</span><b id="ls-sc-h">Sound check</b><span class="pill green ls-ok" hidden>' + OET.icon("check", 14) + "Sound OK</span></div>" +
        '<div class="ls-stage"><span class="ls-spk">' + OET.icon("ls-vol", 28) + '</span><div class="ls-meter" aria-hidden="true">' + meter + "</div></div>" +
        '<p class="ls-cap" aria-live="polite"></p>' +
        '<div class="ls-btns"><button class="btn primary ls-play" type="button">' + OET.icon("ls-play") + "<span>Play sample</span></button>" +
          '<button class="btn primary ls-heard" type="button" hidden>' + OET.icon("check") + "I can hear it</button></div>" +
        '<p class="muted ls-help">Can’t hear it? Turn your volume up or plug in headphones, then play it again.</p>' +
      "</section>" +
      '<section class="card ls-rules rise" style="--i:2" aria-labelledby="ls-rules-h"><b id="ls-rules-h">How it works</b><ul>' +
        '<li><span class="ls-ic">' + OET.icon("head", 18) + "</span>The audio plays once, like the real test.</li>" +
        '<li><span class="ls-ic ls-blue">' + OET.icon("pen", 18) + "</span>You can write while you listen.</li>" +
        '<li><span class="ls-ic ls-green">' + OET.icon("check", 18) + "</span>Answers save automatically.</li>" +
      "</ul></section>" +
      '<div class="ls-wait rise" style="--i:3"><span class="ls-step">2</span><span>Start appears once your sound works.</span><button class="link ls-skipcheck" type="button">Skip sound check</button></div>' +
      '<div class="ls-go" hidden><button class="btn primary block ls-start" type="button">Start the test' + OET.icon("right") + "</button>" +
        '<span class="muted ls-gonote">A 5-second countdown comes before each part.</span></div>' +
    "</div></div>" +
    '<div class="ls-v-exam" hidden>' +
      '<div class="examhead"><div class="row" style="justify-content:space-between">' +
        '<button class="iconbtn ls-back" type="button" aria-label="Leave the test">' + OET.icon("left") + "</button>" +
        '<div style="text-align:center;min-width:0"><b style="font-size:14px">' + PAPER + '</b><div class="muted ls-sub" style="font-size:12px;font-weight:700">Listening</div></div>' +
        '<span class="timer tnum ls-timer" role="timer" aria-label="Audio time left">' + OET.icon("clock", 16) + "<span>" + mmss(TOTAL, true) + "</span></span>" +
      '</div><div class="ls-parts" role="list" aria-label="Parts">' + chipsHTML + "</div></div>" +
      '<div class="exam-body"><div class="ls-grid">' +
        '<section class="card ls-audio rise" aria-label="Audio player" data-ls-st="wait">' +
          '<div class="ls-arow"><span class="eyebrow ls-xl"></span><span class="pill amber">' + OET.icon("head", 14) + "Plays once, like the real test</span></div>" +
          '<b class="ls-at" tabindex="-1"></b>' +
          '<div class="ls-wave" aria-hidden="true">' + "<i></i>".repeat(BARS) + "</div>" +
          '<div class="ls-trow"><span class="tnum ls-el">0:00</span><span class="ls-prog"><i></i></span><span class="tnum ls-tot">0:00</span></div>' +
          '<div class="ls-srow"><span class="ls-state"><span class="ls-dot"></span><span class="ls-stt">Starting soon</span></span>' +
            '<button class="link ls-skip" type="button">Skip ahead (prototype)</button></div>' +
        "</section>" +
        '<div class="ls-qs stack"></div>' +
      "</div></div>" +
    "</div>";

  function notesHTML(t) {
    let n = t.first;
    const body = t.notes.map((g) => "<h4>" + g[0] + "</h4><ul>" + g[1].map((line) => {
      const parts = line.split("__"), q = n++;
      return '<li class="ls-line">' + parts[0] + '<label class="ls-blank"><span class="ls-n">' + q + '</span><input type="text" data-ls-q="' + q +
        '" placeholder=" " autocomplete="off" autocapitalize="off" spellcheck="false" aria-label="Question ' + q + ": " + line.replace("__", "blank") + '">' +
        TICK + "</label>" + parts[1] + "</li>";
    }).join("") + "</ul>").join("");
    return '<section class="card ls-q rise" aria-labelledby="ls-qh"><div class="ls-qhead"><div><span class="eyebrow">Questions ' + t.first + " to " + (n - 1) +
      '</span><b id="ls-qh">' + t.who + "</b></div>" + SAVED + '</div><p class="muted ls-intro">' + t.intro + '</p><div class="ls-notes">' + body + "</div></section>";
  }

  function mcqHTML(t) {
    return '<div class="ls-qhead ls-mhead"><div><span class="eyebrow">Questions ' + t.first + " to " + (t.first + t.qs.length - 1) + "</span><b>" + t.title + "</b></div>" + SAVED + "</div>" +
      (t.intro ? '<p class="muted ls-intro ls-mhead">' + t.intro + "</p>" : "") +
      t.qs.map((x, i) => {
        const q = t.first + i;
        return '<section class="card qcard ls-q rise" style="--i:' + (i + 1) + '"' + (t.segs ? ' data-ls-seg="' + i + '"' : "") + ' aria-label="Question ' + q + '">' +
          '<div class="row" style="justify-content:space-between"><span class="eyebrow">Question ' + q + '</span><span class="pill ls-nowpill">' + OET.icon("head", 14) + "Now playing</span></div>" +
          (x.ctx ? '<p class="muted ls-ctx">' + x.ctx + "</p>" : "") + '<b class="ls-qq">' + x.q + "</b>" +
          '<div class="ls-opts" data-ls-q="' + q + '">' +
            x.opts.map((o, j) => '<button class="opt ls-opt" type="button" aria-pressed="false"><span class="key">' + "ABC"[j] + "</span><span>" + o + "</span></button>").join("") +
          "</div></section>";
      }).join("");
  }

  const sec = OET.registerScreen({
    name: "listening", title: "Listening exam", mode: "focus", chip: "Listening exam", html: HTML, enter,
    notes: ["Listening exam", [
      "A short sound check comes first: play a sample, watch the level meter, tap I can hear it, then a big Start button appears.",
      "Three plain rules before you begin: the audio plays once, you can write while you listen, answers save automatically.",
      "The audio card shows a moving waveform that fills as the extract plays, with time played, total time and the extract you are on.",
      "Part chips (A1, A2, B, C) and the timer stay pinned at the top. Part A note fields tick themselves off as you type, with a Saved pill.",
      "A countdown card introduces each new part, and a Notes sheet slides up for jotting while the audio keeps playing.",
      "No tab bar or chat button during the test. Leaving asks first, pauses the audio and keeps your answers."
    ], "Fixes: 3,800px start screen, Start button disabled with an unclear message, chat button over the exam."]
  });
  sec.classList.add("ls-root");
  OET.addNote("practice", "On the Listening tab, papers open the new Listening player, starting with a quick sound check.");

  const q1 = (s) => $(s, sec);
  const vCheck = q1(".ls-v-check"), vExam = q1(".ls-v-exam");
  const scCard = q1(".ls-sc"), meterBars = $$(".ls-meter i", sec), cap = q1(".ls-cap");
  const playBtn = q1(".ls-play"), playTxt = q1(".ls-play span"), heardBtn = q1(".ls-heard"), okPill = q1(".ls-ok");
  const waitRow = q1(".ls-wait"), goBox = q1(".ls-go"), startBtn = q1(".ls-start");
  const audio = q1(".ls-audio"), xl = q1(".ls-xl"), at = q1(".ls-at"), waveBars = $$(".ls-wave i", sec);
  const elT = q1(".ls-el"), totT = q1(".ls-tot"), prog = q1(".ls-prog i"), stt = q1(".ls-stt");
  const sub = q1(".ls-sub"), timerEl = q1(".ls-timer"), timerTxt = q1(".ls-timer > span");
  const chips = $$(".ls-pc", sec), chipBars = chips.map((c) => $("i", c)), qs = q1(".ls-qs");

  // Overlays live in the shell (position: absolute), never in document.body.
  function make(cls, html, attrs) {
    const el = document.createElement("div");
    el.className = cls; el.innerHTML = html || "";
    Object.keys(attrs || {}).forEach((k) => el.setAttribute(k, attrs[k]));
    OET.shell.append(el);
    return el;
  }
  const foot = make("examfoot ls-foot ls-off",
    '<button class="btn ghost ls-nbtn" type="button" aria-haspopup="dialog" aria-expanded="false">' + OET.icon("pen") + "Notes</button>" +
    '<button class="btn primary ls-fin" type="button"><span>Finish</span>' + OET.icon("right") + "</button>");
  const gapEl = make("ls-gap",
    '<div class="card ls-gcard"><span class="eyebrow ls-gk"></span>' +
      '<div class="ls-ring" aria-hidden="true"><svg viewBox="0 0 100 100"><circle class="ls-rt" cx="50" cy="50" r="42"/><circle class="ls-rv" cx="50" cy="50" r="42"/></svg><b class="tnum ls-gn"></b></div>' +
      '<h2 class="h2 ls-gt"></h2><p class="muted ls-gb"></p>' +
      '<span class="pill green ls-gsaved">' + OET.icon("check", 14) + "Answers saved</span>" +
      '<button class="btn primary block ls-gnow" type="button">Start now</button></div>',
    { role: "dialog", "aria-modal": "true", "aria-label": "Next part" });
  const scrim = make("scrim ls-scrim");
  const sheet = make("sheet ls-sheet",
    '<div class="ls-grabzone"><div class="grab"></div>' +
      '<div class="row" style="justify-content:space-between;align-items:flex-start"><div><h2 class="h2">Notes</h2><span class="muted tnum ls-mini"></span></div>' +
      '<button class="iconbtn ls-nclose" type="button" aria-label="Close notes">' + OET.icon("x") + "</button></div>" +
      '<div class="ls-mprog"><i></i></div></div>' +
    '<textarea class="ls-ta" aria-label="Your notes" placeholder="Jot down names, numbers and key words as you listen." spellcheck="false"></textarea>' +
    '<p class="muted ls-fine">Only you can see these notes. They clear when you finish the test.</p>',
    { role: "dialog", "aria-modal": "true", "aria-label": "Your notes" });

  const nbtn = $(".ls-nbtn", foot), fin = $(".ls-fin", foot), finTxt = $(".ls-fin span", foot);
  const gk = $(".ls-gk", gapEl), gn = $(".ls-gn", gapEl), gt = $(".ls-gt", gapEl), gb = $(".ls-gb", gapEl);
  const gsaved = $(".ls-gsaved", gapEl), gnow = $(".ls-gnow", gapEl), rv = $(".ls-rv", gapEl);
  const ta = $(".ls-ta", sheet), mini = $(".ls-mini", sheet), mprog = $(".ls-mprog i", sheet), zone = $(".ls-grabzone", sheet);
  rv.style.strokeDasharray = RING_C.toFixed(2);

  /* ---------- state ---------- */
  // phase: check (sound check) -> gap (countdown) -> play -> ... -> end -> done (reset on next visit)
  const fresh = (keep) => ({ phase: "check", sampled: !!(keep && keep.sampled), heard: !!(keep && keep.heard), ready: !!(keep && keep.heard), ti: 0, e: 0, gap: null, ans: {} });
  let S = fresh();
  let sampleT = -1, raf = 0, last = 0, notesOpen = false, wasActive = false, saveT = 0;
  let base = [], lit = -1, lastSec = -1, shownSeg = -1, shownKey = "", still = false, meterLit = 0, meterAt = 0, shownGap = -1;
  const STATE = { play: "Playing", wait: "Starting soon", hold: "Paused while the menu is open", end: "Audio finished" };
  const CAP = {
    idle: "Press play. You should hear a doctor greet a patient.",
    play: "Now playing: “Good morning, I’m Dr Rao. What brings you in today?”",
    asked: "Did you hear the doctor clearly?",
    ok: "Great, your sound is working."
  };

  /* ---------- one loop for the sample, the countdown and playback ---------- */
  function run() {
    if (!raf && OET.current() === "listening") { last = 0; raf = requestAnimationFrame(tick); }
  }
  function tick(now) {
    raf = 0;
    if (OET.current() !== "listening") return;
    const dt = last ? Math.min(0.25, (now - last) / 1000) : 0;
    last = now;
    const held = !!OET.shell.querySelector("#actionSheet.open, #sheet.open"); // audio waits while a menu is open
    if (sampleT >= 0) {
      sampleT += dt;
      if (sampleT >= SAMPLE) sampleEnd();
      else if (now - meterAt > 60) { meterAt = now; paintMeter(level(now)); }
    }
    if (S.phase === "gap") {
      if (!held) S.gap.left -= dt;
      if (S.gap.left <= 0) endGap(); else paintGap();
    } else if (S.phase === "play" && !held) {
      S.e += dt;
      if (S.e >= TRACKS[S.ti].dur) endTrack();
    }
    paint(now, held);
    if (!raf && (sampleT >= 0 || S.phase === "gap" || S.phase === "play")) raf = requestAnimationFrame(tick);
  }

  /* ---------- sound check ---------- */
  function level(now) {
    if (OET.isReduced()) return 0.6;
    const k = now / 1000;
    return Math.min(1, 0.3 + 0.42 * Math.abs(Math.sin(k * 5.3)) * (0.65 + 0.35 * Math.sin(k * 1.9)) + 0.2 * Math.random());
  }
  function paintMeter(v) {
    const n = Math.round(v * SEGS);
    if (n === meterLit) return;
    meterLit = n;
    meterBars.forEach((b, i) => b.classList.toggle("on", i < n));
  }
  function paintCheck() {
    const playing = sampleT >= 0;
    const txt = playing ? CAP.play : S.heard ? CAP.ok : S.sampled ? CAP.asked : CAP.idle;
    if (cap.textContent !== txt) cap.textContent = txt;
    playTxt.textContent = playing ? "Playing…" : S.sampled ? "Play again" : "Play sample";
    playBtn.classList.toggle("primary", !S.sampled);
    playBtn.classList.toggle("ghost", S.sampled);
    heardBtn.hidden = !S.sampled || S.heard || playing;
    okPill.hidden = !S.heard;
    waitRow.hidden = S.ready;
    goBox.hidden = !S.ready;
  }
  function playSample() {
    if (sampleT >= 0) return;
    sampleT = 0; meterAt = 0;
    scCard.classList.add("ls-playing");
    OET.cue("tap");
    paintCheck();
    run();
  }
  function sampleEnd() {
    sampleT = -1; S.sampled = true;
    scCard.classList.remove("ls-playing");
    paintMeter(0);
    paintCheck();
  }
  function confirmSound(heard) {
    if (heard) { S.heard = true; OET.cue("success"); }
    S.ready = true;
    paintCheck();
    if (heard && !OET.isReduced()) okPill.animate([{ transform: "scale(.4)", opacity: 0 }, { transform: "none", opacity: 1 }], { duration: 520, easing: BOUNCE });
    startBtn.focus({ preventScroll: true });
    goBox.scrollIntoView({ block: "nearest", behavior: OET.isReduced() ? "auto" : "smooth" });
  }

  /* ---------- exam ---------- */
  function showView() {
    const exam = S.phase !== "check", end = S.phase === "end";
    vCheck.hidden = exam; vExam.hidden = !exam;
    foot.classList.toggle("ls-off", !exam);
    fin.classList.toggle("ls-ready", end);
    finTxt.textContent = end ? "See my result" : "Finish";
  }
  function waveShape(seed) {
    let s = 7 + seed * 131;
    const r = () => (s = (s * 9301 + 49297) % 233280) / 233280;
    return Array.from({ length: BARS }, (_, i) => 0.22 + 0.7 * Math.abs(Math.sin(i * 0.47 + seed)) * (0.45 + 0.55 * r()));
  }
  function renderTrack() {
    const t = TRACKS[S.ti];
    sub.textContent = "Listening · " + t.part;
    at.textContent = t.title;
    totT.textContent = mmss(t.dur);
    base = waveShape(S.ti);
    qs.innerHTML = t.kind === "notes" ? notesHTML(t) : mcqHTML(t);
    shownKey = ""; shownSeg = -1; lastSec = -1; lit = -1; still = false;
    paintChips();
    paint(performance.now(), false);
  }
  function paintChips() {
    chips.forEach((c, i) => {
      const s = S.phase === "end" || i < S.ti ? "done" : i === S.ti ? "now" : "next";
      c.dataset.lsS = s;
      $(".ls-sr", c).textContent = s === "done" ? ", done" : s === "now" ? ", current part" : ", not started";
      if (s !== "now") chipBars[i].style.transform = "scaleX(0)";
    });
  }
  function paint(now, held) {
    if (S.phase === "check" || S.phase === "done") return;
    const t = TRACKS[S.ti], p = Math.min(1, S.e / t.dur);
    const st = S.phase === "end" ? "end" : S.phase === "gap" ? "wait" : held ? "hold" : "play";
    const sg = segAt(t, S.e);
    if (st + sg !== shownKey) {
      const moved = sg !== shownSeg;
      shownKey = st + sg; shownSeg = sg;
      audio.dataset.lsSt = st;
      stt.textContent = STATE[st];
      xl.textContent = label(t, S.e);
      if (t.segs) {
        $$(".ls-q[data-ls-seg]", qs).forEach((c) => c.classList.toggle("ls-now", st !== "end" && +c.dataset.lsSeg === sg));
        const cur = $('.ls-q[data-ls-seg="' + sg + '"]', qs);
        if (moved && sg > 0 && st === "play" && cur) cur.scrollIntoView({ block: "nearest", behavior: OET.isReduced() ? "auto" : "smooth" });
      }
    }
    const s = Math.floor(S.e);
    if (s !== lastSec) {
      lastSec = s;
      elT.textContent = mmss(s);
      const left = S.phase === "end" ? 0 : Math.ceil(TOTAL - before(S.ti) - S.e);
      timerTxt.textContent = mmss(left, true);
      timerEl.classList.toggle("low", left <= 60 && S.phase !== "end");
      mini.textContent = label(t, S.e) + " · " + mmss(s) + " of " + mmss(t.dur);
    }
    const sx = "scaleX(" + p.toFixed(4) + ")";
    prog.style.transform = sx; mprog.style.transform = sx; chipBars[S.ti].style.transform = sx;
    const n = Math.round(p * BARS);
    if (n !== lit) { lit = n; waveBars.forEach((b, i) => b.classList.toggle("on", i < n)); }
    const moving = st === "play" && !OET.isReduced();
    if (!moving && still) return;
    const k = now / 1000, head = p * BARS;
    waveBars.forEach((b, i) => {
      let v = base[i];
      if (moving) {
        const near = Math.max(0, 1 - Math.abs(i - head) / 6); // bars near the playhead jump higher
        v = Math.min(1, v * (0.8 + 0.2 * Math.sin(k * 5 + i * 0.8)) + near * 0.3 * (0.5 + 0.5 * Math.sin(k * 11 + i * 1.7)));
      }
      b.style.transform = "scaleY(" + v.toFixed(3) + ")";
    });
    still = !moving;
  }

  function startExam() {
    S.ti = 0; S.e = 0; S.ans = {};
    OET.cue("tap");
    openGap("Get ready", TRACKS[0].part + " begins in", TRACKS[0].brief, GAP, false);
    showView();
    renderTrack();
    OET.viewport.scrollTop = 0;
    run();
  }
  function endTrack() {
    const t = TRACKS[S.ti];
    S.e = t.dur;
    if (S.ti === TRACKS.length - 1) {
      S.phase = "end";
      showView(); paintChips();
      OET.cue("success");
      OET.toast("Audio finished. Check your answers.");
      return;
    }
    const nx = TRACKS[S.ti + 1], newPart = nx.part !== t.part;
    S.ti++; S.e = 0;
    openGap((newPart ? t.part : short(t.label)) + " complete", (newPart ? nx.part : short(nx.label)) + " begins in", nx.brief, GAP, true);
    renderTrack();
    OET.viewport.scrollTop = 0;
  }
  function skipAhead() {
    if (S.phase !== "play") return;
    const t = TRACKS[S.ti], target = segEnds(t).find((x) => x - 2.5 > S.e);
    S.e = target != null ? target - 2.5 : t.dur;
    OET.cue("swipe");
    run();
  }
  function pick(b) {
    const g = b.closest(".ls-opts"), opts = $$(".opt", g), i = opts.indexOf(b);
    S.ans[g.dataset.lsQ] = i;
    opts.forEach((o) => { o.classList.toggle("sel", o === b); o.setAttribute("aria-pressed", String(o === b)); });
    OET.cue("select");
    flashSaved();
  }
  function flashSaved() {
    const pill = $(".ls-saved", qs);
    if (!pill) return;
    pill.classList.add("ls-saving"); pill.lastChild.textContent = "Saving…";
    clearTimeout(saveT);
    saveT = setTimeout(() => { pill.classList.remove("ls-saving"); pill.lastChild.textContent = "Saved"; }, 650);
  }
  const answered = () => Object.keys(S.ans).filter((k) => String(S.ans[k]).trim() !== "").length;

  function askLeave() {
    OET.actionSheet({ title: "Leave the test?", actions: [
      { label: "Keep going", icon: "head", tone: "green" },
      { label: "Leave and save", icon: "out", danger: true, run: () => { OET.go("practice"); OET.toast("Answers saved for later"); } }
    ] });
  }
  function finish() {
    S.phase = "done";
    ta.value = "";
    if (OET.showResult) OET.showResult({ label: "Listening practice · Nova 05", subtest: "Listening", score: 340, detail: "29 of 42 correct. Example figures.", parts: [["Part A", "17 / 24", 71], ["Part B", "4 / 6", 67], ["Part C", "8 / 12", 67]] });
    else OET.go("results");
  }
  function askFinish() {
    if (S.phase === "end") { finish(); return; }
    const blank = TOTAL_Q - answered();
    OET.actionSheet({ title: blank ? "Finish now? " + blank + " left blank." : "Finish now?", actions: [
      { label: "Keep listening", icon: "head", tone: "green" },
      { label: "Finish and see my result", icon: "check", tone: "blue", run: finish }
    ] });
  }

  /* ---------- countdown overlay ---------- */
  function openGap(kicker, lead, brief, secs, saved) {
    S.phase = "gap";
    S.gap = { kicker, lead, brief, saved, left: secs, total: secs };
    closeNotes(true);
    showGap();
  }
  function showGap() {
    const g = S.gap;
    gk.textContent = g.kicker; gb.textContent = g.brief; gsaved.hidden = !g.saved;
    shownGap = -1;
    paintGap();
    gapEl.classList.add("ls-open");
    gnow.focus({ preventScroll: true });
  }
  function paintGap() {
    const g = S.gap;
    if (!g) return;
    const s = Math.max(0, Math.ceil(g.left));
    const f = OET.isReduced() ? s / g.total : Math.max(0, g.left) / g.total; // reduced motion: step once a second
    rv.style.strokeDashoffset = (RING_C * (1 - f)).toFixed(2);
    if (s === shownGap) return;
    const first = shownGap < 0;
    shownGap = s;
    gn.textContent = s;
    gt.textContent = g.lead + " 0:" + (s < 10 ? "0" : "") + s;
    if (!first && !OET.isReduced()) gn.animate([{ transform: "scale(1.4)", opacity: 0.25 }, { transform: "none", opacity: 1 }], { duration: 420, easing: BOUNCE });
  }
  function endGap() {
    if (S.phase !== "gap") return;
    S.phase = "play"; S.gap = null;
    gapEl.classList.remove("ls-open");
    OET.cue("chime");
    at.focus({ preventScroll: true });
    run();
  }

  /* ---------- notes sheet ---------- */
  function openNotes() {
    if (notesOpen || OET.current() !== "listening" || S.phase === "check") return;
    notesOpen = true;
    sheet.classList.add("open"); scrim.classList.add("open"); nbtn.setAttribute("aria-expanded", "true");
    OET.cue("tap");
    ta.focus({ preventScroll: true });
  }
  function closeNotes(silent) {
    if (!notesOpen) return;
    notesOpen = false;
    sheet.classList.remove("open", "dragging"); scrim.classList.remove("open"); nbtn.setAttribute("aria-expanded", "false");
    sheet.style.transform = ""; scrim.style.opacity = "";
    if (!silent) nbtn.focus({ preventScroll: true });
  }
  (function drag() {
    let y0 = null, dy = 0, t0 = 0;
    zone.addEventListener("pointerdown", (e) => {
      if (e.button > 0 || e.target.closest("button")) return;
      y0 = e.clientY; dy = 0; t0 = performance.now();
      sheet.classList.add("dragging");
      try { zone.setPointerCapture(e.pointerId); } catch (err) { /* pointer already gone */ }
    });
    zone.addEventListener("pointermove", (e) => {
      if (y0 == null) return;
      dy = Math.max(0, e.clientY - y0);
      sheet.style.transform = "translateY(" + dy + "px)";
      scrim.style.opacity = String(Math.max(0, 1 - dy / 300));
    });
    const end = () => {
      if (y0 == null) return;
      const v = dy / Math.max(1, performance.now() - t0);
      y0 = null;
      sheet.classList.remove("dragging"); sheet.style.transform = ""; scrim.style.opacity = "";
      if (dy > 90 || v > 0.6) closeNotes();
    };
    zone.addEventListener("pointerup", end);
    zone.addEventListener("pointercancel", end);
  })();

  /* ---------- events (bound once) ---------- */
  sec.addEventListener("click", (e) => {
    const b = e.target.closest("button");
    if (!b) return;
    const c = b.classList;
    if (c.contains("ls-opt")) pick(b);
    else if (c.contains("ls-exit")) { OET.cue("tap"); OET.go("practice"); }
    else if (c.contains("ls-play")) playSample();
    else if (c.contains("ls-heard")) confirmSound(true);
    else if (c.contains("ls-skipcheck")) confirmSound(false);
    else if (c.contains("ls-start")) startExam();
    else if (c.contains("ls-back")) askLeave();
    else if (c.contains("ls-skip")) skipAhead();
  });
  sec.addEventListener("input", (e) => {
    const inp = e.target;
    if (!inp.matches || !inp.matches("input[data-ls-q]")) return;
    S.ans[inp.dataset.lsQ] = inp.value;
    flashSaved();
  });
  sec.addEventListener("keydown", (e) => {
    if (e.key !== "Enter" || !e.target.matches || !e.target.matches("input[data-ls-q]")) return;
    e.preventDefault();
    const all = $$("input[data-ls-q]", qs), nx = all[all.indexOf(e.target) + 1];
    if (nx) nx.focus(); else e.target.blur();
  });
  gnow.addEventListener("click", endGap);
  nbtn.addEventListener("click", openNotes);
  fin.addEventListener("click", askFinish);
  scrim.addEventListener("click", () => closeNotes());
  $(".ls-nclose", sheet).addEventListener("click", () => closeNotes());

  // Escape and a Tab trap for the countdown and the notes sheet. Capture phase, so it runs before the core
  // Escape handler and can leave an open quick-action or More sheet (both stack above these layers) to the core.
  document.addEventListener("keydown", (e) => {
    if (OET.current() !== "listening" || OET.shell.querySelector("#actionSheet.open, #sheet.open")) return;
    const layer = gapEl.classList.contains("ls-open") ? gapEl : notesOpen ? sheet : null;
    if (!layer) return;
    if (e.key === "Escape") {
      e.preventDefault();
      if (layer === sheet) closeNotes(); else endGap();
      return;
    }
    if (e.key !== "Tab") return;
    const f = $$("button, textarea, input", layer), i = f.indexOf(document.activeElement);
    if (!f.length) return;
    if (i < 0 || (e.shiftKey && i === 0) || (!e.shiftKey && i === f.length - 1)) {
      e.preventDefault();
      f[e.shiftKey ? f.length - 1 : 0].focus();
    }
  }, true);

  /* ---------- enter and leave ---------- */
  function enter() {
    wasActive = true;
    if (S.phase === "done") S = fresh(S); // a finished attempt starts over; a passed sound check is remembered
    showView();
    if (S.phase === "check") paintCheck();
    else {
      if (S.phase === "play") openGap("Welcome back", "Audio resumes in", "Your answers are saved. Get ready to listen.", RESUME, true);
      else if (S.phase === "gap") { S.gap.left = S.gap.total; showGap(); }
      shownKey = ""; lastSec = -1; lit = -1; still = false;
      paintChips();
      paint(performance.now(), false);
    }
    run();
  }
  function leave() {
    if (raf) { cancelAnimationFrame(raf); raf = 0; }
    if (sampleT >= 0) { sampleT = -1; scCard.classList.remove("ls-playing"); paintMeter(0); paintCheck(); }
    closeNotes(true);
    gapEl.classList.remove("ls-open");
    foot.classList.add("ls-off");
  }
  // The core has no leave hook: watch the section's active class so shell overlays never linger on other screens.
  new MutationObserver(() => {
    const on = sec.classList.contains("active");
    if (on === wasActive) return;
    wasActive = on;
    if (!on) leave();
  }).observe(sec, { attributes: true, attributeFilter: ["class"] });

  /* ---------- Practice: Listening papers open this player ---------- */
  // Bubble phase on the panel (not capture on document) so the swipe and long-press click swallowing still wins.
  const panel = $("#skillPanel");
  if (panel) panel.addEventListener("click", (e) => {
    const t = e.target.closest('[data-go="reading"]');
    const tab = $('#skillSeg [aria-selected="true"]');
    if (!t || OET.current() !== "practice" || !tab || tab.dataset.skill !== "listening") return;
    e.stopPropagation(); e.preventDefault();
    OET.go("listening");
  });
})();
