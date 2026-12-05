/* Speaking role-play: role card, timed prep, AI role-player conversation, criteria feedback. Prefix: sp- */
(function () {
  "use strict";
  const OET = window.OET;
  if (!OET) return;
  const $ = OET.$, $$ = OET.$$;

  /* ---------- content (fictional people, example figures) ---------- */
  const CARDS = {
    A: {
      key: "A", name: "Asthma review", setting: "General practice", role: "Patient",
      person: "Ms Laila Haddad, 34", first: "Laila", full: "Laila Haddad", initials: "LH",
      about: "Ms Haddad has asthma. She booked this appointment because she is using her blue reliever inhaler more often than usual.",
      tasks: [
        "Find out how often she uses her reliever and what sets it off.",
        "Ask whether she takes her brown preventer inhaler every day.",
        "Explain in plain words why the preventer matters.",
        "Respond to her worry about steroid side effects.",
        "Agree a simple action plan and a review date."
      ],
      script: [
        "Hello, doctor. My inhaler doesn't seem to work like it used to. I'm using the blue one almost every day now.",
        "I'm sorry to hear that. Can you tell me when you usually need the blue inhaler, and what seems to set it off?",
        "Mostly at night, and when I walk to work in the cold. To be honest, I stopped the brown one a few weeks ago.",
        "Thank you for telling me. May I ask what made you decide to stop the brown inhaler?",
        "I read that steroids make you put on weight. I really don't want that.",
        "That's a very understandable worry. The brown inhaler is a tiny dose that goes straight to your lungs, so weight gain is very unlikely. It calms the swelling in your airways, which is why you need the blue one so often now.",
        "Oh, I didn't know that. So I should use it every day, even when I feel fine?",
        "Yes, twice a day, even on good days. Shall we write a simple action plan together? I'd also like to see you again in four weeks.",
        "That sounds good. Thank you, doctor, that really helps."
      ]
    },
    B: {
      key: "B", name: "Hip surgery discharge", setting: "Hospital ward", role: "Carer",
      person: "Mr Tomas Novak, the patient's son", first: "Tomas", full: "Tomas Novak", initials: "TN",
      about: "Mrs Ivana Novak, 78, goes home tomorrow after a hip replacement. Her son Tomas lives with her and will be her main carer.",
      tasks: [
        "Find out what he already knows about the operation.",
        "Explain the pain relief plan for home.",
        "Describe the warning signs that need urgent help.",
        "Respond to his worry about caring for her alone.",
        "Explain follow-up and who to contact."
      ],
      script: [
        "Hi, doctor. Mum is coming home tomorrow and, honestly, I'm a bit nervous about looking after her.",
        "That's completely understandable. Before I go through the plan, could you tell me what you already know about her operation?",
        "Only that the hip went well. Nobody has really explained what happens next.",
        "I'm sorry about that. Let me go through it step by step. She'll take paracetamol regularly, and a stronger painkiller only if she needs it.",
        "What if something goes wrong at night? I live with her, but I work some evenings.",
        "If her leg becomes hot, swollen or very painful, or she feels short of breath, call 999 straight away. We can also arrange a carer to visit on the evenings you work.",
        "That would really help. And who do I call with smaller questions?",
        "The ward phone number is on her discharge letter, and a physiotherapist will visit on Thursday. Is there anything else you're worried about?",
        "No, I feel much better now. Thank you for explaining everything."
      ]
    }
  };
  // [criterion, example score, tip shown when it is among the weakest in its group]
  const LING = [
    ["Intelligibility", 5, ""],
    ["Fluency", 5, ""],
    ["Appropriateness of language", 4, "Swap medical terms for everyday words, for example “swelling in your airways” for “inflammation”."],
    ["Resources of grammar and expression", 4, "Vary how you ask and explain: “Could you tell me…”, “What usually happens is…”."]
  ];
  const CLIN = [
    ["Relationship building", 3, ""],
    ["Understanding and incorporating the patient's perspective", 2, "Ask what worries them most early on, then link your advice back to that worry."],
    ["Providing structure", 2, "Signpost each step: “First I'll ask about your symptoms, then we'll agree a plan.”"],
    ["Information gathering", 3, ""],
    ["Information giving", 2, "Give one idea at a time, then check: “Does that make sense so far?”"]
  ];
  const STEP = { card: 0, prep: 1, play: 2, scoring: 3, feedback: 3 };
  const LABEL = { card: "Role card", prep: "Preparation", play: "Role-play", scoring: "Feedback", feedback: "Feedback" };
  // Which stage each action button belongs to; stale clicks (double taps, sliding-out footer) are ignored.
  const NEED = { prep: "card", skip: "prep", mic: "play", end: "play", swap: "feedback", practice: "feedback" };
  const PREP_MS = 180000, PLAY_MS = 300000, BARS = 40, C44 = 2 * Math.PI * 44;
  const PASS = (function () { // 350/500 pass line on the r=42 score ring
    const a = 0.7 * 2 * Math.PI, p = (r) => [(50 + r * Math.cos(a)).toFixed(2), (50 + r * Math.sin(a)).toFixed(2)];
    const s = p(35), e = p(49);
    return '<line class="sp-pass" x1="' + s[0] + '" y1="' + s[1] + '" x2="' + e[0] + '" y2="' + e[1] + '"/>';
  })();

  OET.registerIcon("sp-stop", '<rect x="6" y="6" width="12" height="12" rx="2.5" fill="currentColor"/>');

  OET.css(`
/* ---------- speaking role-play (sp-) ---------- */
.sp-head .iconbtn { width: 44px; height: 44px; }
.sp-head > * { width: 100%; max-width: 760px; justify-self: center; }
.sp-ttl { flex: 1; min-width: 0; display: grid; text-align: center; }
.sp-ttl b { font-size: 14px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.sp-ttl span { font-size: 12px; font-weight: 700; color: var(--muted); }
.sp-timer { flex: none; transition: opacity .3s, transform .45s var(--bounce); }
.sp-timer.sp-hide { opacity: 0; transform: scale(.8); pointer-events: none; }

.sp-steps { list-style: none; margin: 0; padding: 0; display: grid; grid-template-columns: repeat(4, 1fr); gap: 6px; }
.sp-steps li { display: grid; gap: 5px; min-width: 0; font-size: 12px; font-weight: 800; color: var(--muted); transition: color .3s; }
.sp-steps li span { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.sp-steps i { display: block; height: 4px; border-radius: 99px; background: var(--surface-2); overflow: hidden; position: relative; }
.sp-steps i::after { content: ""; position: absolute; inset: 0; border-radius: inherit; background: linear-gradient(90deg, var(--violet), var(--blue)); transform: scaleX(0); transform-origin: 0 50%; transition: transform .6s var(--spring); }
.sp-steps li.sp-on i::after { transform: scaleX(1); }
.sp-steps li.sp-on { color: var(--violet); }
.sp-steps li[aria-current="step"] { color: var(--ink); }

/* role-player strip: pinned in the header during the role-play */
.sp-strip { display: none; align-items: center; gap: 12px; }
.sp-head.sp-playing .sp-strip { display: flex; animation: rise .5s var(--spring) both; }
.sp-who-box { flex: 1; min-width: 0; display: grid; }
.sp-who-box b { font-size: 15px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.sp-who-box span { font-size: 12px; font-weight: 700; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.sp-turn { flex: none; transition: background .3s, color .3s; }
.sp-turn i { width: 8px; height: 8px; border-radius: 50%; background: currentColor; flex: none; }
.sp-turn.sp-live i { animation: sp-blink 1.2s ease-in-out infinite; }
.sp-ava { width: 56px; height: 56px; border-radius: 50%; flex: none; position: relative; display: grid; place-items: center; background: linear-gradient(135deg, var(--violet), var(--blue)); color: var(--on-violet); font-weight: 800; font-size: 19px; letter-spacing: .02em; box-shadow: var(--shadow-lift); }
.sp-ini { transform: translateY(-4px); }
.sp-mouth { position: absolute; left: 0; right: 0; bottom: 9px; display: flex; justify-content: center; align-items: flex-end; gap: 2px; height: 8px; }
.sp-mouth i { width: 3px; height: 100%; border-radius: 2px; background: currentColor; opacity: .85; transform: scaleY(.3); transform-origin: 50% 100%; }
.sp-talking .sp-mouth i { animation: sp-eq .38s ease-in-out infinite alternate; }
.sp-talking .sp-mouth i:nth-child(2) { animation-delay: -.12s; }
.sp-talking .sp-mouth i:nth-child(3) { animation-delay: -.26s; }
.sp-talking .sp-mouth i:nth-child(4) { animation-delay: -.07s; }
.sp-ava::before, .sp-ava::after { content: ""; position: absolute; inset: -3px; border-radius: 50%; border: 2px solid var(--violet); opacity: 0; pointer-events: none; }
.sp-talking .sp-ava::before { animation: sp-ring 1.5s ease-out infinite; }
.sp-talking .sp-ava::after { animation: sp-ring 1.5s ease-out .75s infinite; }

/* stage body (the section clips sideways so the slide-in never flashes a horizontal scrollbar) */
.sp-screen { overflow-x: clip; }
.sp-body.exam-body { max-width: 760px; margin-inline: auto; width: 100%; }
.sp-body.sp-st-play { padding-bottom: calc(200px + env(safe-area-inset-bottom, 0px)); }
.sp-in { animation: sp-in .5s var(--spring) both; }
.sp-cols, .sp-cols2 { display: grid; gap: 14px; align-items: start; }
.sp-cols > *, .sp-cols2 > * { min-width: 0; }

/* 1. role card */
.sp-hero { padding: 18px; display: grid; gap: 14px; position: relative; overflow: hidden; isolation: isolate; }
.sp-hero::after { content: ""; position: absolute; z-index: -1; width: 220px; height: 220px; right: -80px; top: -100px; border-radius: 50%; background: radial-gradient(circle, color-mix(in srgb, var(--violet) 18%, transparent), transparent 70%); pointer-events: none; }
.sp-hero-top { align-items: flex-start; }
.sp-hero-t { display: grid; gap: 4px; min-width: 0; }
.sp-h { font-family: var(--font-brand); font-weight: 700; letter-spacing: -.01em; }
.sp-facts { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; margin: 0; }
.sp-facts div { background: var(--surface-2); border-radius: 16px; padding: 10px 12px; min-width: 0; }
.sp-facts dt { font-size: 12px; font-weight: 800; letter-spacing: .08em; text-transform: uppercase; color: var(--muted); }
.sp-facts dd { margin: 2px 0 0; font-weight: 800; font-size: 14.5px; line-height: 1.35; }
.sp-about { margin: 0; line-height: 1.6; }
.sp-timing { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; }
.sp-tm { display: grid; grid-template-columns: auto 1fr; column-gap: 10px; align-items: center; padding: 10px 12px; border-radius: 16px; border: 1px solid var(--line); background: var(--surface); }
.sp-tm svg { grid-row: span 2; color: var(--violet); }
.sp-tm + .sp-tm svg { color: var(--green); }
.sp-tm b { font-size: 17px; line-height: 1.15; }
.sp-tm span { font-size: 12.5px; font-weight: 700; color: var(--muted); }
.sp-tasks { padding: 16px; display: grid; gap: 12px; }
.sp-ol { list-style: none; margin: 0; padding: 0; counter-reset: sp-t; display: grid; gap: 10px; }
.sp-ol li { counter-increment: sp-t; display: grid; grid-template-columns: 28px 1fr; gap: 10px; align-items: start; line-height: 1.5; }
.sp-ol li::before { content: counter(sp-t); width: 28px; height: 28px; border-radius: 10px; background: var(--lavender); color: var(--violet); font-weight: 800; font-size: 13px; display: grid; place-items: center; }

/* 2. preparation */
.sp-prep { padding: 20px 18px; display: grid; justify-items: center; gap: 10px; text-align: center; }
.sp-prep-p { margin: 0; font-size: 14px; }
.sp-pring, .sp-sring { position: relative; width: 156px; height: 156px; }
.sp-sring { width: 176px; height: 176px; }
.sp-pring svg, .sp-sring svg { width: 100%; height: 100%; transform: rotate(-90deg); overflow: visible; }
.sp-trk { fill: none; stroke: var(--surface-2); stroke-width: 8; }
.sp-val { fill: none; stroke: url(#gradV); stroke-width: 8; stroke-linecap: round; transition: stroke .4s; }
.sp-pring.sp-low .sp-val { stroke: var(--amber); }
.sp-sring .sp-val { transition: stroke-dashoffset 1.4s var(--spring), stroke .4s; }
.sp-pass { stroke: var(--ink); stroke-width: 2.5; stroke-linecap: round; }
.sp-ring-lbl { position: absolute; inset: 0; display: grid; place-content: center; text-align: center; }
.sp-ring-lbl b { font-size: 38px; font-weight: 800; line-height: 1; letter-spacing: -.02em; }
.sp-ring-lbl span { font-size: 12.5px; font-weight: 700; color: var(--muted); margin-top: 4px; }
.sp-skip { min-height: 44px; padding: 0 12px; }
.sp-notes-card { padding: 14px; display: grid; gap: 8px; }
.sp-lbl { font-size: 13px; font-weight: 800; }
.sp-notes { width: 100%; min-height: 120px; resize: vertical; border: 1.5px solid var(--line); border-radius: 16px; background: var(--surface-2); color: var(--ink); font: inherit; font-size: 16px; line-height: 1.6; padding: 12px 14px; outline: none; transition: border-color .2s, box-shadow .2s, background .2s; }
.sp-notes:focus { border-color: var(--violet); background: var(--surface); box-shadow: 0 0 0 4px color-mix(in srgb, var(--violet) 18%, transparent); }
.sp-notes::placeholder { color: var(--muted); }
.sp-nhint { font-size: 12.5px; }
.sp-det > summary { list-style: none; display: flex; align-items: center; gap: 12px; padding: 12px 14px; min-height: 64px; cursor: pointer; border-radius: 24px; }
.sp-det > summary::-webkit-details-marker { display: none; }
.sp-sum { flex: 1; min-width: 0; display: grid; text-align: left; }
.sp-sum span { font-size: 12.5px; font-weight: 700; color: var(--muted); white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
.sp-chev { color: var(--muted); display: grid; transition: transform .35s var(--spring); }
.sp-det[open] .sp-chev { transform: rotate(90deg); }
.sp-det-body { padding: 0 16px 16px; display: grid; gap: 12px; }
.sp-det[open] .sp-det-body { animation: sp-drop .4s var(--spring) both; }
.sp-det-body p { margin: 0; line-height: 1.6; color: var(--muted); }

/* 3. role-play captions */
.sp-log { display: grid; gap: 12px; align-content: start; }
.sp-sys { justify-self: center; margin: 4px 0; display: inline-flex; align-items: center; gap: 6px; padding: 6px 12px; border-radius: 99px; background: var(--surface-2); color: var(--muted); font-size: 12.5px; font-weight: 800; text-align: center; }
.sp-sys.sp-ok { background: var(--green-soft); color: var(--green); animation: sp-msg .5s var(--bounce) both; }
.sp-msg { justify-self: start; display: flex; align-items: flex-end; gap: 8px; max-width: min(90%, 560px); animation: sp-msg .45s var(--spring) both; transform-origin: 0 100%; }
.sp-msg.sp-me { justify-self: end; flex-direction: row-reverse; transform-origin: 100% 100%; }
.sp-mini { width: 30px; height: 30px; border-radius: 50%; flex: none; display: grid; place-items: center; background: linear-gradient(135deg, var(--violet), var(--blue)); color: var(--on-violet); font-size: 12px; font-weight: 800; }
.sp-bub { position: relative; min-width: 0; padding: 10px 14px; border-radius: 20px 20px 20px 6px; background: var(--surface); border: 1px solid var(--line); box-shadow: var(--shadow); line-height: 1.55; overflow-wrap: anywhere; }
.sp-me .sp-bub { border-radius: 20px 20px 6px 20px; background: color-mix(in srgb, var(--lavender) 75%, var(--surface)); border-color: color-mix(in srgb, var(--violet) 22%, var(--line)); }
.sp-who { display: flex; align-items: center; gap: 6px; font-size: 12px; font-weight: 800; color: var(--muted); margin-bottom: 2px; }
.sp-rec .sp-who::before { content: ""; width: 7px; height: 7px; border-radius: 50%; background: var(--red); animation: sp-blink 1s ease-in-out infinite; }
.sp-typing .sp-tx::after { content: ""; display: inline-block; width: 2px; height: 1em; margin-left: 2px; vertical-align: -2px; background: currentColor; animation: sp-blink 1s steps(1) infinite; }
.sp-dots { display: inline-flex; gap: 4px; padding: 6px 0 4px; }
.sp-dots i { width: 7px; height: 7px; border-radius: 50%; background: var(--muted); opacity: .45; animation: sp-dot 1s ease-in-out infinite; }
.sp-dots i:nth-child(2) { animation-delay: .15s; }
.sp-dots i:nth-child(3) { animation-delay: .3s; }
.sp-sr { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); white-space: nowrap; }

/* footer (lives in the shell so it stays pinned however long the captions get) */
.sp-foot { transition: transform .45s var(--spring), visibility 0s; }
.sp-foot.sp-off { transform: translateY(110%); visibility: hidden; transition: transform .35s var(--spring), visibility 0s .35s; }
.sp-foot.sp-dock { display: grid; grid-template-columns: 1fr auto 1fr; align-items: center; column-gap: 10px; row-gap: 6px; }
.sp-wave { grid-column: 1 / -1; display: flex; align-items: center; gap: 3px; height: 40px; }
.sp-wave i { flex: 1; min-width: 2px; height: 100%; border-radius: 99px; background: var(--violet); transform: scaleY(.06); transition: transform .09s linear, background .3s; }
.sp-wave.sp-pt i { background: var(--blue); }
.sp-end { justify-self: start; min-height: 44px; padding: 0 12px; font-size: 13px; border-radius: 14px; line-height: 1.15; text-align: center; }
.sp-hint { justify-self: end; text-align: right; font-size: 12.5px; font-weight: 700; color: var(--muted); line-height: 1.3; }
.sp-sim { grid-column: 1 / -1; margin: 0; text-align: center; font-size: 12px; font-weight: 700; color: var(--muted); }
.sp-mic { width: 72px; height: 72px; border-radius: 50%; border: 0; position: relative; display: grid; place-items: center; background: var(--violet); color: var(--on-violet); box-shadow: 0 14px 28px -12px var(--violet); transition: transform .3s var(--bounce), background .25s, opacity .25s, box-shadow .25s; }
.sp-mic:active { transform: scale(.9); }
.sp-mic[aria-disabled="true"] { opacity: .4; box-shadow: none; cursor: not-allowed; }
.sp-mic[aria-pressed="true"] { background: var(--red); color: var(--surface); box-shadow: 0 14px 28px -12px var(--red); }
.sp-mic::before, .sp-mic::after { content: ""; position: absolute; inset: -2px; border-radius: 50%; border: 2px solid var(--violet); opacity: 0; pointer-events: none; }
.sp-mic.sp-invite::before { animation: sp-ring 1.6s ease-out infinite; }
.sp-mic[aria-pressed="true"]::before, .sp-mic[aria-pressed="true"]::after { border-color: var(--red); animation: sp-ring 1.4s ease-out infinite; }
.sp-mic[aria-pressed="true"]::after { animation-delay: .7s; }

/* 4. scoring and feedback */
.sp-scoring { padding: 26px 18px; display: grid; justify-items: center; gap: 16px; text-align: center; }
.sp-spin { width: 52px; height: 52px; border-radius: 50%; border: 4px solid var(--surface-2); border-top-color: var(--violet); animation: spin .8s linear infinite; }
.sp-checks { list-style: none; margin: 0; padding: 0; display: grid; gap: 12px; width: 100%; max-width: 320px; text-align: left; }
.sp-checks li { display: flex; align-items: center; gap: 10px; font-weight: 700; color: var(--muted); transition: color .3s; }
.sp-ck { width: 26px; height: 26px; border-radius: 9px; border: 2px solid var(--line); display: grid; place-items: center; flex: none; color: transparent; transition: background .25s, border-color .25s, color .25s, transform .45s var(--bounce); }
.sp-checks li.sp-ok { color: var(--ink); }
.sp-checks li.sp-ok .sp-ck { background: var(--green); border-color: var(--green); color: var(--surface); transform: scale(1.08); }
.sp-score { padding: 22px 18px; display: grid; justify-items: center; gap: 10px; text-align: center; }
.sp-score .h2 { font-size: 20px; }
.sp-sum-p { margin: 0; max-width: 46ch; }
.sp-flag { margin: 0; }
.sp-grade { opacity: 0; transform: scale(.4) rotate(-12deg); font-size: 13.5px; padding: 6px 14px; }
.sp-grade.sp-pop { animation: sp-pop .7s var(--bounce) forwards; }
.sp-crit { padding: 16px; display: grid; gap: 14px; }
.sp-crit-h { display: flex; justify-content: space-between; align-items: baseline; gap: 4px 12px; flex-wrap: wrap; }
.sp-crit-h .muted { font-size: 12.5px; font-weight: 700; }
.sp-crow { display: grid; gap: 6px; }
.sp-crow-h { display: flex; justify-content: space-between; align-items: baseline; gap: 12px; }
.sp-crow-h > b { font-size: 14.5px; line-height: 1.35; min-width: 0; }
.sp-crow-h > span { flex: none; font-size: 13px; font-weight: 700; color: var(--muted); }
.sp-crow-h > span b { font-size: 15px; color: var(--ink); }
.bar-fill.sp-amber { background: linear-gradient(90deg, var(--amber), color-mix(in srgb, var(--amber) 55%, var(--red))); }
.sp-tip { margin: 2px 0 0; display: flex; gap: 8px; align-items: flex-start; padding: 8px 10px; border-radius: 12px; background: var(--amber-soft); font-size: 13px; line-height: 1.5; }
.sp-tip svg { color: var(--amber); margin-top: 2px; }

@container app (min-width: 900px) {
  .sp-cols { grid-template-columns: minmax(260px, 320px) 1fr; }
  .sp-cols2 { grid-template-columns: 1fr 1fr; }
  .sp-body.exam-body { max-width: 860px; }
  .sp-head > * { max-width: 860px; }
  .sp-foot { padding-inline: max(28px, calc(50% - 430px)); }
  .sp-foot:not(.sp-dock) { justify-content: flex-end; }
  .sp-foot:not(.sp-dock) .btn { flex: 0 0 220px; }
  .sp-foot.sp-dock { padding-inline: max(28px, calc(50% - 300px)); }
}
@keyframes sp-in { from { opacity: 0; transform: translateX(28px); } }
@keyframes sp-ring { 0% { opacity: .6; transform: scale(1); } 100% { opacity: 0; transform: scale(1.6); } }
@keyframes sp-eq { to { transform: scaleY(1); } }
@keyframes sp-dot { 30% { transform: translateY(-4px); opacity: 1; } }
@keyframes sp-blink { 50% { opacity: .25; } }
@keyframes sp-msg { from { opacity: 0; transform: translateY(10px) scale(.96); } }
@keyframes sp-drop { from { opacity: 0; transform: translateY(-8px); } }
@keyframes sp-pop { to { opacity: 1; transform: none; } }
`);

  /* ---------- screen ---------- */
  const HTML =
    '<div class="examhead sp-head">' +
      '<div class="row" style="justify-content:space-between">' +
        '<button class="iconbtn" type="button" aria-label="Leave role-play" data-back="practice">' + OET.icon("left") + "</button>" +
        '<div class="sp-ttl"><b class="sp-title">Asthma review</b><span class="sp-sub">Card A · Role card</span></div>' +
        '<span class="timer tnum sp-timer sp-hide" aria-hidden="true">' + OET.icon("clock", 16) + "<span>05:00</span></span>" +
      "</div>" +
      '<ol class="sp-steps" aria-label="Role-play steps">' +
        ["Card", "Prepare", "Role-play", "Feedback"].map((s) => "<li><i></i><span>" + s + "</span></li>").join("") +
      "</ol>" +
      '<div class="sp-strip">' +
        '<div class="sp-ava" aria-hidden="true"><span class="sp-ini">LH</span><span class="sp-mouth"><i></i><i></i><i></i><i></i></span></div>' +
        '<div class="sp-who-box"><b class="sp-name">Laila Haddad</b><span class="sp-role">AI patient</span></div>' +
        '<span class="pill blue sp-turn" role="status"><i></i><span>Patient speaking</span></span>' +
      "</div>" +
    "</div>" +
    '<div class="exam-body sp-body"></div>';

  const sec = OET.registerScreen({
    name: "speaking", title: "Speaking role-play", mode: "focus", chip: "Speaking role-play", html: HTML, enter,
    notes: ["Speaking role-play", [
      "Starts with the role card: setting, who you are talking to, five tasks, and the 3 + 5 minute timing up front.",
      "Preparation shows a 3-minute ring, a notes pad and a fold-away role card. The role-play starts by itself at 0:00.",
      "The AI role-player's lines type in as captions while the avatar pulses. A pinned pill shows whose turn it is.",
      "Tap the big mic to answer and tap again to stop. The waveform and transcript are simulated in this prototype.",
      "Feedback: overall score against the 350 pass line, then every OET Speaking criterion with a tip on the weakest."
    ], "Aim: one clear flow from role card to criteria feedback, with the clock and whose turn it is always on screen."]
  });
  sec.classList.add("sp-screen");
  OET.addNote("practice", "On the Speaking tab, cards and papers open the AI role-play: role card, 3-minute prep, a timed conversation, then criteria feedback.");

  const q = (s) => sec.querySelector(s);
  const head = q(".sp-head"), titleEl = q(".sp-title"), subEl = q(".sp-sub"), timerEl = q(".sp-timer"), timerTxt = q(".sp-timer > span");
  const stepEls = $$(".sp-steps li", sec), strip = q(".sp-strip"), turnEl = q(".sp-turn"), body = q(".sp-body");
  // Footer lives in the shell (position: absolute), never in document.body.
  const foot = document.createElement("div");
  foot.className = "examfoot sp-foot sp-off";
  OET.shell.append(foot);

  const S = { card: "A", stage: "", t0: 0, end: 0, total: 0, lastSec: -1, lastH: 0, si: 0, phase: "", at: 0, typ: null,
    pBubble: null, cBubble: null, step: 0, popAt: 0, popped: true, wave: [], waveAt: 0, waveIdle: true };
  const notes = { A: "", B: "" };
  let ui = {}, pending = null, loopId = 0, loopRaf = false, wasActive = false;
  const script = () => CARDS[S.card].script;

  /* ---------- stage markup ---------- */
  function taskList(c, rise) {
    return '<ol class="sp-ol">' + c.tasks.map((t, i) => "<li" + (rise ? ' class="rise" style="--i:' + (i + 2) + '"' : "") + ">" + t + "</li>").join("") + "</ol>";
  }
  function details(c, open, withNotes, i) {
    return '<details class="card sp-det rise" style="--i:' + i + '"' + (open ? " open" : "") + ">" +
      '<summary><span class="tile">' + OET.icon("clip") + '</span><span class="sp-sum"><b>' + (withNotes ? "Role card and notes" : "Role card") + "</b><span>" +
        c.setting + " · " + c.person + '</span></span><span class="sp-chev">' + OET.icon("right") + "</span></summary>" +
      '<div class="sp-det-body"><p>' + c.about + "</p>" + taskList(c, false) +
        (withNotes ? '<label class="sp-lbl" for="sp-notes">Your notes</label><textarea class="sp-notes" id="sp-notes" rows="4" placeholder="Nothing noted yet"></textarea>' : "") +
      "</div></details>";
  }
  function critCard(title, scale, rows, max, i) {
    const low = Math.min.apply(null, rows.map((r) => r[1]));
    return '<div class="card sp-crit rise" style="--i:' + i + '"><div class="sp-crit-h"><h2 class="h2">' + title + '</h2><span class="muted">' + scale + "</span></div>" +
      rows.map((r) => {
        const weak = r[1] === low;
        return '<div class="sp-crow"><div class="sp-crow-h"><b>' + r[0] + '</b><span class="tnum"><b>' + r[1] + "</b> / " + max + "</span></div>" +
          '<div class="bar-track"><div class="bar-fill' + (weak ? " sp-amber" : "") + '" data-sp-w="' + Math.round(r[1] / max * 100) + '"></div></div>' +
          (weak ? '<p class="sp-tip">' + OET.icon("spark", 16) + "<span>" + r[2] + "</span></p>" : "") + "</div>";
      }).join("") + "</div>";
  }
  const RENDER = {
    card: (c) =>
      '<div class="sp-cols2">' +
        '<div class="card sp-hero rise" style="--i:0">' +
          '<div class="row sp-hero-top"><span class="tile">' + OET.icon("mic") + '</span><div class="sp-hero-t"><span class="eyebrow">Card ' + c.key + " · Doctor and " + c.role.toLowerCase() + "</span>" +
            '<h1 class="h1 sp-h" tabindex="-1" data-sp-focus>' + c.name + "</h1></div></div>" +
          '<dl class="sp-facts"><div><dt>Setting</dt><dd>' + c.setting + "</dd></div><div><dt>" + c.role + "</dt><dd>" + c.person + "</dd></div></dl>" +
          '<p class="sp-about">' + c.about + "</p>" +
          '<div class="sp-timing"><div class="sp-tm">' + OET.icon("clock") + "<b>3 min</b><span>preparation</span></div>" +
            '<div class="sp-tm">' + OET.icon("mic") + "<b>5 min</b><span>role-play</span></div></div>" +
        "</div>" +
        '<div class="card sp-tasks rise" style="--i:1"><h2 class="h2">Your tasks</h2>' + taskList(c, true) + "</div>" +
      "</div>" +
      '<p class="note rise" style="--i:3">The AI ' + c.role.toLowerCase() + " speaks first. Talk to them as you would in clinic. Prototype: the role-player and microphone are simulated.</p>",
    prep: (c) =>
      '<div class="sp-cols">' +
        '<div class="card sp-prep rise" style="--i:0">' +
          '<div class="sp-pring"><svg viewBox="0 0 100 100" aria-hidden="true"><circle class="sp-trk" cx="50" cy="50" r="44"/><circle class="sp-val" cx="50" cy="50" r="44"/></svg>' +
            '<div class="sp-ring-lbl"><b class="tnum sp-ptime">3:00</b><span>to prepare</span></div></div>' +
          '<h2 class="h2" tabindex="-1" data-sp-focus>Plan what you will say</h2>' +
          '<p class="muted sp-prep-p">Read your tasks, then note questions to ask and plain words for medical terms. The role-play starts by itself at 0:00.</p>' +
          '<button class="link sp-skip" type="button" data-sp="skip">Skip prep (prototype)</button>' +
        "</div>" +
        '<div class="stack">' + details(c, true, false, 1) +
          '<div class="card sp-notes-card rise" style="--i:2"><label class="sp-lbl" for="sp-notes">Your notes</label>' +
            '<textarea class="sp-notes" id="sp-notes" rows="6" placeholder="Opening line, key questions, plain words for medical terms"></textarea>' +
            '<span class="muted sp-nhint">Your notes stay with you during the role-play.</span></div>' +
        "</div>" +
      "</div>",
    play: (c) =>
      details(c, false, true, 0) +
      '<div class="sp-log" role="log" aria-label="Role-play captions">' +
        '<p class="sp-sys" tabindex="-1" data-sp-focus>' + OET.icon("clock", 14) + "<span>Role-play started. The " + c.role.toLowerCase() + " speaks first.</span></p>" +
      "</div>",
    scoring: () =>
      '<div class="card sp-scoring rise"><span class="sp-spin" aria-hidden="true"></span>' +
        '<h2 class="h2" tabindex="-1" data-sp-focus>Scoring your role-play</h2>' +
        '<ul class="sp-checks">' + ["Transcribing what you said", "Checking clinical communication", "Rating your language"]
          .map((t) => '<li><span class="sp-ck">' + OET.icon("check", 16) + "</span>" + t + "</li>").join("") + "</ul>" +
      "</div>",
    feedback: (c) =>
      '<div class="card sp-score rise" style="--i:0">' +
        '<span class="eyebrow">Card ' + c.key + " · " + c.name + "</span>" +
        '<div class="sp-sring"><svg viewBox="0 0 100 100" aria-hidden="true"><circle class="sp-trk" cx="50" cy="50" r="42"/><circle class="sp-val" cx="50" cy="50" r="42"/>' + PASS + "</svg>" +
          '<div class="sp-ring-lbl"><b class="tnum sp-score-n">0</b><span>out of 500</span></div></div>' +
        '<span class="pill green sp-grade">' + OET.icon("trophy", 14) + "Grade B</span>" +
        '<h2 class="h2" tabindex="-1" data-sp-focus>Above the 350 pass line</h2>' +
        '<p class="muted sp-sum-p">Warm and clear, with good questions. To move up, explore concerns earlier and signpost each step.</p>' +
        '<p class="note sp-flag">The dark mark on the ring is the 350 pass line. Practice score, not official. Example figures.</p>' +
      "</div>" +
      '<div class="sp-cols2">' + critCard("Linguistic criteria", "Scored 0 to 6", LING, 6, 1) + critCard("Clinical communication criteria", "Scored 0 to 3", CLIN, 3, 2) + "</div>"
  };

  function dockHTML() {
    let bars = "";
    for (let i = 0; i < BARS; i++) bars += '<i style="opacity:' + (0.3 + 0.7 * i / (BARS - 1)).toFixed(2) + '"></i>';
    return '<div class="sp-wave" aria-hidden="true">' + bars + "</div>" +
      '<button class="btn ghost sp-end" type="button" data-sp="end">End role-play</button>' +
      '<button class="sp-mic" type="button" data-sp="mic" aria-label="Speak your answer" aria-pressed="false" aria-disabled="true">' + OET.icon("mic", 28) + "</button>" +
      '<span class="sp-hint">Wait for the patient</span>' +
      '<p class="sp-sim">Prototype: mic simulated</p>';
  }
  function renderFoot(stage) {
    let html = "";
    if (stage === "card") html = '<button class="btn primary block rise" type="button" data-sp="prep">Start preparation' + OET.icon("right") + "</button>";
    else if (stage === "play") html = dockHTML();
    else if (stage === "feedback") html = '<button class="btn ghost rise" type="button" data-sp="swap">Try card ' + (S.card === "A" ? "B" : "A") + "</button>" +
      '<button class="btn primary rise" style="--i:1" type="button" data-sp="practice">Back to Practice</button>';
    foot.classList.toggle("sp-off", !html);
    if (!html) return; // keep the old buttons while the footer slides away
    foot.classList.toggle("sp-dock", stage === "play");
    foot.innerHTML = html;
  }
  function fillNotes() { const ta = $("#sp-notes", body); if (ta) ta.value = notes[S.card]; }

  /* ---------- stages ---------- */
  const INIT = {
    prep: (c, now) => {
      S.total = PREP_MS; S.end = now + PREP_MS;
      ui.ring = $(".sp-pring", body); ui.val = $(".sp-pring .sp-val", body); ui.time = $(".sp-ptime", body);
      ui.val.style.strokeDasharray = C44.toFixed(2); ui.val.style.strokeDashoffset = "0";
      fillNotes();
    },
    play: (c, now) => {
      S.total = PLAY_MS; S.end = now + PLAY_MS; S.si = 0; S.cBubble = null;
      ui.log = $(".sp-log", body);
      ui.mic = $(".sp-mic", foot); ui.hint = $(".sp-hint", foot); ui.end = $(".sp-end", foot);
      ui.wave = $(".sp-wave", foot); ui.bars = $$(".sp-wave i", foot);
      S.wave = ui.bars.map(() => 0); S.waveIdle = true; S.waveAt = 0;
      q(".sp-ini").textContent = c.initials; q(".sp-name").textContent = c.full; q(".sp-role").textContent = "AI " + c.role.toLowerCase();
      fillNotes();
      waitForReply(now + 1200);
    },
    scoring: () => { S.step = 0; ui.checks = $$(".sp-checks li", body); },
    feedback: (c, now) => {
      OET.setRing($(".sp-sring .sp-val", body), 74, 42);
      OET.countUp($(".sp-score-n", body), 370, 1400);
      const fills = $$("[data-sp-w]", body);
      requestAnimationFrame(() => requestAnimationFrame(() => fills.forEach((f, i) => { f.style.transitionDelay = 250 + i * 90 + "ms"; f.style.width = f.dataset.spW + "%"; })));
      ui.grade = $(".sp-grade", body);
      S.popped = false; S.popAt = now + (OET.isReduced() ? 0 : 1300);
    }
  };

  function setStage(stage, focus) {
    const c = CARDS[S.card], now = performance.now();
    S.stage = stage; S.t0 = now; S.lastSec = -1; S.lastH = 0; S.typ = null; S.phase = ""; S.popped = true; ui = {};
    titleEl.textContent = c.name;
    subEl.textContent = "Card " + c.key + " · " + LABEL[stage];
    stepEls.forEach((li, i) => {
      li.classList.toggle("sp-on", i <= STEP[stage]);
      if (i === STEP[stage]) li.setAttribute("aria-current", "step"); else li.removeAttribute("aria-current");
    });
    const timed = stage === "prep" || stage === "play";
    timerEl.classList.toggle("sp-hide", !timed);
    timerEl.classList.remove("low");
    timerEl.setAttribute("aria-hidden", String(!timed));
    timerTxt.textContent = stage === "prep" ? "03:00" : "05:00";
    head.classList.toggle("sp-playing", stage === "play");
    strip.classList.remove("sp-talking");

    body.className = "exam-body sp-body sp-st-" + stage;
    body.innerHTML = RENDER[stage](c);
    void body.offsetWidth; // restart the slide-in
    body.classList.add("sp-in");
    renderFoot(stage);
    if (INIT[stage]) INIT[stage](c, now);
    OET.viewport.scrollTop = 0;
    if (focus) { const f = $("[data-sp-focus]", body); if (f) f.focus({ preventScroll: true }); }
    if (needsLoop()) startLoop();
  }
  function startPlay() { OET.cue("select"); setStage("play", true); }
  function endPlay(timeUp) {
    if (S.stage !== "play") return;
    if (timeUp) OET.toast("Time is up. Scoring your role-play");
    setStage("scoring", true);
  }

  /* ---------- the one loop: clocks, captions, waveform, reveal ---------- */
  function schedule() {
    if (OET.isReduced()) { loopRaf = false; loopId = setTimeout(tick, 200); }
    else { loopRaf = true; loopId = requestAnimationFrame(tick); }
  }
  function startLoop() { if (!loopId) schedule(); }
  function stopLoop() {
    if (!loopId) return;
    if (loopRaf) cancelAnimationFrame(loopId); else clearTimeout(loopId);
    loopId = 0;
  }
  function needsLoop() { return S.stage === "prep" || S.stage === "play" || S.stage === "scoring" || (S.stage === "feedback" && !S.popped); }
  function tick() {
    loopId = 0;
    if (OET.current() !== "speaking" || !S.stage) return;
    const now = performance.now();
    if (S.stage === "prep") tickPrep(now);
    else if (S.stage === "play") tickPlay(now);
    else if (S.stage === "scoring") tickScoring(now);
    else if (S.stage === "feedback") tickFeedback(now);
    if (!loopId && needsLoop()) schedule(); // a stage change inside the tick may already have scheduled
  }
  function fmt(sec, pad) { const m = String(Math.floor(sec / 60)); return (pad ? m.padStart(2, "0") : m) + ":" + String(sec % 60).padStart(2, "0"); }
  function clock(rem, lowAt) {
    const sec = Math.ceil(rem / 1000);
    if (sec === S.lastSec) return -1;
    S.lastSec = sec;
    timerTxt.textContent = fmt(sec, true);
    timerEl.classList.toggle("low", sec < lowAt);
    return sec;
  }
  function tickPrep(now) {
    const rem = Math.max(0, S.end - now), sec = clock(rem, 30);
    ui.val.style.strokeDashoffset = (C44 * (1 - rem / S.total)).toFixed(2);
    if (sec >= 0) { ui.time.textContent = fmt(sec, false); ui.ring.classList.toggle("sp-low", sec < 30); }
    if (rem <= 0) { OET.toast("Prep time is over. The role-play starts now"); startPlay(); }
  }
  function tickPlay(now) {
    const rem = Math.max(0, S.end - now);
    clock(rem, 60);
    if (rem <= 0) { endPlay(true); return; }
    if (S.phase === "p-wait" && now >= S.at) startReply(now);
    if (S.typ) stepTyping(now);
    wave(now);
  }
  function tickScoring(now) {
    const k = Math.min(ui.checks.length, Math.floor((now - S.t0) / 550));
    while (S.step < k) ui.checks[S.step++].classList.add("sp-ok");
    if (now - S.t0 >= 2100) setStage("feedback", true);
  }
  function tickFeedback(now) {
    if (S.popped || now < S.popAt) return;
    S.popped = true;
    ui.grade.classList.add("sp-pop");
    OET.cue("chime");
    OET.burst(ui.grade, { particleCount: 90, spread: 80, startVelocity: 30 });
  }

  /* ---------- conversation ---------- */
  function keepBottom(force) {
    const vp = OET.viewport, h = vp.scrollHeight;
    if (!force && h === S.lastH) return;
    S.lastH = h;
    // Follow the captions, but never yank a learner who scrolled up to reread or is typing notes.
    // Only their own mic taps (force) jump straight to the bottom.
    const typing = document.activeElement && document.activeElement.id === "sp-notes";
    if (force || (!typing && h - vp.scrollTop - vp.clientHeight < 320)) vp.scrollTop = h;
  }
  function addMsg(me) {
    const c = CARDS[S.card], m = document.createElement("div");
    m.className = "sp-msg" + (me ? " sp-me" : "");
    m.innerHTML = (me ? "" : '<span class="sp-mini" aria-hidden="true">' + c.initials + "</span>") +
      '<div class="sp-bub"><span class="sp-who">' + (me ? "You" : c.first) + '</span><span class="sp-sr"></span><span class="sp-tx" aria-hidden="true">' +
      (me ? "" : '<span class="sp-dots"><i></i><i></i><i></i></span>') + "</span></div>";
    ui.log.append(m);
    keepBottom(me);
    return m;
  }
  function setTurn(who) {
    const t = who === "you" ? ["green", "Your turn"] : who === "done" ? ["", "Finished"] : ["blue", CARDS[S.card].role + " speaking"];
    turnEl.className = "pill sp-turn" + (t[0] ? " " + t[0] : "") + (who === "done" ? "" : " sp-live");
    turnEl.lastChild.textContent = t[1];
  }
  function setMic(pressed, enabled) {
    const mic = ui.mic;
    mic.setAttribute("aria-pressed", String(pressed));
    mic.setAttribute("aria-disabled", String(!enabled));
    mic.innerHTML = OET.icon(pressed ? "sp-stop" : "mic", pressed ? 26 : 28);
    mic.classList.remove("sp-invite");
    // reduced motion: a still waveform instead of a moving one
    if (OET.isReduced()) ui.bars.forEach((b, i) => { b.style.transform = pressed ? "scaleY(" + (0.25 + 0.55 * Math.abs(Math.sin(i * 0.9))).toFixed(2) + ")" : ""; });
  }
  function waitForReply(at) {
    if (S.si >= script().length) { finish(); return; }
    S.phase = "p-wait"; S.at = at;
    S.pBubble = addMsg(false);
    setTurn("patient");
    setMic(false, false);
    ui.hint.textContent = "Wait for the " + CARDS[S.card].role.toLowerCase();
  }
  function startReply(now) {
    const m = S.pBubble, line = script()[S.si], tx = $(".sp-tx", m);
    $(".sp-sr", m).textContent = line;
    tx.textContent = "";
    m.classList.add("sp-typing");
    strip.classList.add("sp-talking");
    S.phase = "p-type";
    S.typ = { who: "p", el: tx, text: line, t0: now, rate: 0.026, words: false, instant: OET.isReduced(), n: -1 };
  }
  function stepTyping(now) {
    const T = S.typ, len = T.text.length;
    let n = T.instant ? len : Math.min(len, Math.floor((now - T.t0) * T.rate));
    if (T.words && n < len) n = Math.max(0, T.text.lastIndexOf(" ", n)); // transcripts arrive word by word
    if (n !== T.n) { T.n = n; T.el.textContent = T.text.slice(0, n); keepBottom(false); }
    if (n < len) return;
    S.typ = null;
    if (T.who === "c") { S.cBubble.classList.remove("sp-typing"); ui.hint.textContent = "Tap to stop when you finish"; return; }
    S.pBubble.classList.remove("sp-typing");
    strip.classList.remove("sp-talking");
    S.si++;
    if (S.si >= script().length) { finish(); return; }
    S.phase = "c-ready";
    setTurn("you");
    setMic(false, true);
    ui.mic.classList.add("sp-invite");
    ui.hint.textContent = "Tap the mic to answer";
    OET.cue("select");
  }
  function toggleMic() {
    const now = performance.now();
    if (S.phase === "c-ready") {
      const m = addMsg(true), line = script()[S.si];
      S.phase = "c-rec"; S.cBubble = m;
      m.classList.add("sp-typing", "sp-rec");
      $(".sp-who", m).textContent = "You · live transcript";
      $(".sp-sr", m).textContent = line;
      S.typ = { who: "c", el: $(".sp-tx", m), text: line, t0: now, rate: 0.019, words: true, instant: OET.isReduced(), n: -1 };
      setMic(true, true);
      ui.hint.textContent = "Recording. Tap to stop";
      OET.cue("select");
    } else if (S.phase === "c-rec") {
      const m = S.cBubble;
      if (S.typ) { S.typ.el.textContent = S.typ.text; S.typ = null; } // the transcript catches up with what was said
      m.classList.remove("sp-typing", "sp-rec");
      $(".sp-who", m).textContent = "You";
      setMic(false, false);
      OET.cue("tap");
      S.si++;
      keepBottom(true);
      waitForReply(now + 900);
    } else {
      OET.toast(S.phase === "done" ? "All done. Tap End role-play" : "Wait for the " + CARDS[S.card].role.toLowerCase() + " to finish");
    }
  }
  function finish() {
    S.phase = "done";
    setTurn("done");
    setMic(false, false);
    ui.hint.textContent = "Role-play complete";
    const p = document.createElement("p");
    p.className = "sp-sys sp-ok";
    p.innerHTML = OET.icon("check", 14) + "<span>Role-play complete. End it to see your feedback.</span>";
    ui.log.append(p);
    keepBottom(false);
    ui.end.classList.replace("ghost", "primary");
    OET.cue("success");
  }
  function wave(now) {
    if (OET.isReduced() || now - S.waveAt < 70) return;
    S.waveAt = now;
    const pt = S.phase === "p-type";
    let lvl = 0;
    if (pt || (S.phase === "c-rec" && S.typ)) lvl = (pt ? 0.75 : 1) * (0.3 + 0.7 * Math.random()) * (0.45 + 0.55 * Math.abs(Math.sin(now / 120)));
    else if (S.phase === "c-rec") lvl = 0.04 + Math.random() * 0.06; // mic still open, quiet room
    if (!lvl && S.waveIdle) return;
    S.wave.shift(); S.wave.push(lvl);
    S.waveIdle = !lvl && S.wave.every((v) => !v);
    if (lvl) ui.wave.classList.toggle("sp-pt", pt);
    ui.bars.forEach((b, i) => { b.style.transform = "scaleY(" + Math.max(0.06, S.wave[i]).toFixed(3) + ")"; });
  }

  /* ---------- enter / leave / events ---------- */
  function enter() {
    S.card = pending || "A"; pending = null;
    setStage("card", false);
  }
  function leave() {
    stopLoop();
    S.stage = ""; S.typ = null; S.phase = "";
    foot.classList.add("sp-off");
    strip.classList.remove("sp-talking");
    body.innerHTML = "";
  }
  // The core has no leave hook: watch the section's active class so the footer never lingers on other screens.
  new MutationObserver(() => {
    const on = sec.classList.contains("active");
    if (on === wasActive) return;
    wasActive = on;
    if (!on) leave();
  }).observe(sec, { attributes: true, attributeFilter: ["class"] });

  function act(e) {
    const b = e.target.closest("[data-sp]");
    if (!b || OET.current() !== "speaking" || NEED[b.dataset.sp] !== S.stage) return;
    const a = b.dataset.sp;
    if (a === "prep") { OET.cue("tap"); setStage("prep", true); }
    else if (a === "skip") startPlay();
    else if (a === "mic") toggleMic();
    else if (a === "end") { OET.cue("tap"); endPlay(false); }
    else if (a === "swap") { S.card = S.card === "A" ? "B" : "A"; OET.cue("swipe"); setStage("card", true); }
    else if (a === "practice") OET.go("practice");
  }
  sec.addEventListener("click", act);
  foot.addEventListener("click", act);
  sec.addEventListener("input", (e) => { if (e.target.id === "sp-notes") notes[S.card] = e.target.value; });

  /* ---------- Practice: Speaking cards and papers open this role-play ---------- */
  // Bubble phase on the panel (not capture on document) so swipe and long-press click swallowing still wins.
  const panel = $("#skillPanel");
  if (panel) panel.addEventListener("click", (e) => {
    const t = e.target.closest('[data-go="reading"]'), tab = $('#skillSeg [aria-selected="true"]');
    if (!t || e.defaultPrevented || OET.current() !== "practice" || !tab || tab.dataset.skill !== "speaking") return;
    e.stopPropagation(); e.preventDefault();
    pending = /card b|post-op/i.test(t.textContent) ? "B" : "A";
    OET.go("speaking");
  });
})();
