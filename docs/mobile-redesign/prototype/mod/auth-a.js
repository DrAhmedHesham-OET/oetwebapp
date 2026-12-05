/* Sign-in variant A, "Aurora sheet": the whole auth flow as a native-style bottom sheet over a flowing aurora. Prefix: aa- */
(function () {
  "use strict";
  const OET = window.OET;
  if (!OET) return;
  const $ = OET.$, $$ = OET.$$;
  const NAME = "auth-a";
  const R = () => OET.isReduced();
  const I = (n, px) => OET.icon(n, px);

  /* ---------- icons (24x24 stroke) ---------- */
  [
    ["aa-mail", '<rect x="2" y="4" width="20" height="16" rx="3"/><path d="m3 6.5 9 6.5 9-6.5"/>'],
    ["aa-lock", '<rect x="4" y="11" width="16" height="10" rx="2.5"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/>'],
    ["aa-eyeoff", '<path d="M3 3l18 18"/><path d="M10.6 5.1A10.7 10.7 0 0 1 12 5c7 0 10 7 10 7a17 17 0 0 1-3.2 4.2M6.6 6.6C3.6 8.4 2 12 2 12s3 7 10 7a9.8 9.8 0 0 0 5.4-1.6"/><path d="M9.9 9.9a3 3 0 0 0 4.2 4.2"/>'],
    ["aa-finger", '<path d="M12 10a2 2 0 0 0-2 2c0 1-.1 2.5-.3 4"/><path d="M14 13.1c0 2.4 0 6.4-1 8.9"/><path d="M17.3 21c.1-.6.4-2.3.5-3"/><path d="M2 12a10 10 0 0 1 18-6"/><path d="M2 16h.01"/><path d="M21.8 16c.2-2 .1-5.4 0-6"/><path d="M5 19.5C5.5 18 6 15 6 12a6 6 0 0 1 .3-2"/><path d="M8.7 22c.2-.7.4-1.3.6-2"/><path d="M9 6.8a6 6 0 0 1 9 5.2v2"/>'],
    ["aa-shield", '<path d="M12 22s8-3.5 8-10V5l-8-3-8 3v7c0 6.5 8 10 8 10z"/><path d="m9 12 2 2 4-4"/>'],
    ["aa-key", '<circle cx="7.5" cy="15.5" r="4.5"/><path d="m10.7 12.3 9.8-9.8M17 6l3 3M14.5 8.5 17 11"/>'],
    ["aa-wifioff", '<path d="M2 2l20 20"/><path d="M8.5 16.4a5 5 0 0 1 7 0M5 12.9a10 10 0 0 1 4.2-2.6M19 12.9a10 10 0 0 0-2.2-1.6M2 8.8a15 15 0 0 1 4.3-2.7M22 8.8a15 15 0 0 0-11.3-4.2"/><path d="M12 20h.01"/>'],
    ["aa-pause", '<path d="M9 5v14M15 5v14"/>'],
    ["aa-play", '<path d="M7 4.5v15l12-7.5z"/>'],
    ["aa-alert", '<circle cx="12" cy="12" r="10"/><path d="M12 7.5v5M12 16.5h.01"/>'],
    ["aa-p-dent", '<path d="M7 3C4.5 3 3 5 3 7.5c0 3 1.5 4.5 2 7 .5 2.5 1 6.5 2.5 6.5S9.5 17 10 15.5c.4-1.2 1-1.5 2-1.5s1.6.3 2 1.5c.5 1.5 1 5.5 2.5 5.5S18.5 17 19 14.5c.5-2.5 2-4 2-7C21 5 19.5 3 17 3c-2 0-3 1-5 1S9 3 7 3z"/>'],
    ["aa-p-diet", '<path d="M12 7c-1.5-1-3-1.5-4.5-1.5C4.5 5.5 3 8 3 11c0 5 3.5 10 6.5 10 1 0 1.5-.5 2.5-.5s1.5.5 2.5.5C17.5 21 21 16 21 11c0-3-1.5-5.5-4.5-5.5-1.5 0-3 .5-4.5 1.5z"/><path d="M12 7c0-2 1-4 3-5"/>'],
    ["aa-p-med", '<path d="M5 3H4a1 1 0 0 0-1 1v5a6 6 0 0 0 12 0V4a1 1 0 0 0-1-1h-1"/><path d="M9 15v1a5 5 0 0 0 10 0v-2"/><circle cx="19" cy="12" r="2"/>'],
    ["aa-p-nurse", '<path d="M19 14c1.5-1.5 3-3.2 3-5.5A5.5 5.5 0 0 0 16.5 3c-1.8 0-3 .5-4.5 2-1.5-1.5-2.7-2-4.5-2A5.5 5.5 0 0 0 2 8.5c0 2.3 1.5 4 3 5.5l7 7z"/><path d="M3.5 12H8l1.5-3 3 6 1.5-3h6"/>'],
    ["aa-p-ot", '<path d="M18 11V6a2 2 0 0 0-4 0v5"/><path d="M14 10V4a2 2 0 0 0-4 0v6"/><path d="M10 10.5V6a2 2 0 0 0-4 0v8"/><path d="M18 8a2 2 0 1 1 4 0v6a8 8 0 0 1-8 8h-2c-2.8 0-4.5-.9-6-2.4l-3.6-3.6a2 2 0 0 1 2.8-2.8L6 15"/>'],
    ["aa-p-opt", '<circle cx="6" cy="15" r="4"/><circle cx="18" cy="15" r="4"/><path d="M10 15a2 2 0 0 1 4 0"/><path d="M2.5 13 5 6c.3-.8 1-1 2-1M21.5 13 19 6c-.3-.8-1-1-2-1"/>'],
    ["aa-p-pharm", '<path d="m10.5 20.5 10-10a4.95 4.95 0 1 0-7-7l-10 10a4.95 4.95 0 1 0 7 7z"/><path d="m8.5 8.5 7 7"/>'],
    ["aa-p-physio", '<circle cx="14" cy="4" r="2"/><path d="m4 9 5-1 3 2"/><path d="M12 10 10 15l4 3v4"/><path d="m10 15-4 6"/><path d="m12 10 4 1 3-3"/>'],
    ["aa-p-pod", '<path d="M8 21c-2.5 0-4-1.8-4-4.5 0-3.5 2-5 2-8.5C6 5.5 7.5 4 9.5 4 12 4 13 6 13 8.5c0 3-1.5 4.5-1.5 7.5 0 3-1 5-3.5 5z"/><circle cx="16.5" cy="4.5" r="1.5"/><circle cx="19.5" cy="7.5" r="1.2"/><circle cx="20.5" cy="11" r="1"/>'],
    ["aa-p-radio", '<path d="M3 7V5a2 2 0 0 1 2-2h2M17 3h2a2 2 0 0 1 2 2v2M21 17v2a2 2 0 0 1-2 2h-2M7 21H5a2 2 0 0 1-2-2v-2"/><path d="M12 7v10M8.5 9.5h7M9 12.5h6M9.5 15.5h5"/>'],
    ["aa-p-speech", '<path d="M21 12a8 8 0 0 1-11.6 7.1L4 21l1.9-5.4A8 8 0 1 1 21 12z"/><path d="M9 10.5v3M12 9v6M15 10.5v3"/>'],
    ["aa-p-vet", '<circle cx="11" cy="4.5" r="2"/><circle cx="18" cy="8" r="2"/><circle cx="20" cy="15" r="2"/><circle cx="4" cy="8" r="2"/><path d="M9 10a5 5 0 0 1 5 5v3.5a3.5 3.5 0 0 1-6.8 1.2c-.3-.8-.9-1.4-1.7-1.7A3.5 3.5 0 0 1 6.7 11.2 5 5 0 0 1 9 10z"/>']
  ].forEach(([n, svg]) => OET.registerIcon(n, svg));

  /* ---------- styles ---------- */
  // Night palette for dark mode, applied under both the explicit and the system dark selectors.
  const DARK =
    "--aa-shade: color-mix(in srgb, var(--canvas) 80%, transparent);" +
    "--aa-sky-top: var(--canvas); --aa-sky-mid: color-mix(in srgb, var(--surface) 78%, var(--violet-deep)); --aa-sky-low: color-mix(in srgb, var(--canvas) 72%, var(--blue));" +
    "--aa-b1: color-mix(in srgb, var(--violet) 40%, transparent); --aa-b2: color-mix(in srgb, var(--blue) 34%, transparent);" +
    "--aa-b3: color-mix(in srgb, var(--green) 26%, transparent); --aa-b4: color-mix(in srgb, var(--violet-deep) 42%, transparent);" +
    "--aa-r1: color-mix(in srgb, var(--green) 34%, transparent); --aa-r2: color-mix(in srgb, var(--violet) 32%, transparent);" +
    "--aa-flash-c: color-mix(in srgb, var(--violet) 30%, transparent); --aa-star-o: .85;" +
    "--aa-glass: rgb(255 255 255 / .08); --aa-glass-line: rgb(255 255 255 / .2);" +
    "--aa-red-ink: color-mix(in srgb, var(--red) 80%, var(--ink)); --aa-ok: color-mix(in srgb, var(--green) 80%, var(--ink));" +
    "--aa-ecg-o: .5; --aa-ecg-hot: .9; --aa-ecg-glow: color-mix(in srgb, var(--aa-on) 75%, transparent); --aa-gl: 32%;";

  OET.css(`
/* In-flow with the shell's measured height (--aa-h, set from JS): in bare mode the scroller sits in the shell's auto-sized
   grid row, so a percentage or absolutely positioned root would collapse to zero height. */
.aa-root { position: relative; height: var(--aa-h, 640px); overflow: hidden; overflow: clip; container: aa / size; isolation: isolate; color: var(--ink); -webkit-tap-highlight-color: transparent;
  --aa-on: rgb(255 255 255); --aa-on-2: rgb(255 255 255 / .9);
  --aa-glass: rgb(255 255 255 / .15); --aa-glass-line: rgb(255 255 255 / .36);
  --aa-shade: color-mix(in srgb, var(--ink) 50%, transparent);
  --aa-sky-top: color-mix(in srgb, var(--violet-deep) 82%, var(--ink)); --aa-sky-mid: var(--violet-deep); --aa-sky-low: color-mix(in srgb, var(--violet) 55%, var(--blue));
  /* the light lavender and green glows are kept low so white text over them stays >= 4.5:1 */
  --aa-b1: color-mix(in srgb, var(--lavender) 30%, transparent); --aa-b2: color-mix(in srgb, var(--blue) 80%, transparent);
  --aa-b3: color-mix(in srgb, var(--green) 34%, transparent); --aa-b4: color-mix(in srgb, var(--violet) 85%, transparent);
  --aa-r1: color-mix(in srgb, var(--green) 40%, transparent); --aa-r2: color-mix(in srgb, var(--blue) 55%, transparent);
  --aa-flash-c: color-mix(in srgb, var(--lavender) 45%, transparent); --aa-star-o: 0;
  --aa-red-ink: color-mix(in srgb, var(--red) 72%, var(--ink)); --aa-ok: color-mix(in srgb, var(--green) 72%, var(--ink));
  /* heartbeat: aurora monitor trace strength and glow, and the amber-red tint of the sheet ECG's error wobble */
  --aa-ecg-o: .38; --aa-ecg-hot: .75; --aa-ecg-glow: color-mix(in srgb, var(--aa-on) 55%, transparent); --aa-warn: color-mix(in srgb, var(--amber) 60%, var(--red));
  /* focus glow ring strength: a 16% violet ring all but vanishes on the night surface, so dark mode raises it */
  --aa-gl: 16%;
  /* geometry: --aa-top is how much aurora shows above the sheet; the brand cluster sits at (--aa-cx, --aa-cy);
     the monitor baseline sits --aa-my (times --aa-cs) below it, so its R peak clears the tagline's letters */
  --aa-top: clamp(300px, 54cqh, 480px); --aa-cx: 50cqw; --aa-cy: calc(var(--aa-top) * .31); --aa-cs: 1; --aa-spread: 1; --aa-bk: 1; --aa-bscale: 1; --aa-my: 54px;
  --aa-px: 0; --aa-py: 0; }
:root[data-theme="dark"] .aa-root { ${DARK} }
@media (prefers-color-scheme: dark) { :root:not([data-theme="light"]) .aa-root { ${DARK} } }
.aa-root [hidden] { display: none !important; }
.aa-root[data-aa-mode="aa-form"] { --aa-top: clamp(200px, 33cqh, 300px); --aa-cy: calc(var(--aa-top) * .5); }
/* slim: the half-size trace drops below the Prototype button (ends 58px down) and stays above the step nodes (from ~85px) */
.aa-root[data-aa-mode="aa-slim"] { --aa-top: 168px; --aa-cy: 34px; --aa-cs: .5; --aa-bk: 0; --aa-my: 72px; }
.aa-root.aa-x[data-aa-mode="aa-welcome"], .aa-root.aa-x[data-aa-mode="aa-form"] { --aa-top: 104px; --aa-cy: 44px; --aa-cs: .52; --aa-bk: 0; }
.aa-root.aa-root[data-aa-mode="aa-done"] { --aa-top: calc(100cqh + 40px); --aa-cy: 42cqh; --aa-cs: 1.12; --aa-spread: 1; --aa-bscale: 1.3; }
.aa-sr { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); clip-path: inset(50%); white-space: nowrap; }

/* ---------- aurora ---------- */
.aa-sky { position: absolute; inset: 0; z-index: 0; overflow: hidden; background: linear-gradient(165deg, var(--aa-sky-top), var(--aa-sky-mid) 45%, var(--aa-sky-low)); }
.aa-sky::after { content: ""; position: absolute; inset: 0; background: linear-gradient(180deg, transparent 30%, color-mix(in srgb, var(--aa-sky-top) 42%, transparent)); }
.aa-blobs { position: absolute; inset: -20%; transform: translate3d(calc(var(--aa-px) * -12px), calc(var(--aa-py) * -9px), 0) scale(var(--aa-bscale)); transition: transform 1.4s var(--spring); }
.aa-blob { position: absolute; display: block; aspect-ratio: 1; border-radius: 50%; background: radial-gradient(closest-side, var(--aa-c), transparent); will-change: transform; }
.aa-b1 { --aa-c: var(--aa-b1); left: 48%; top: 2%; width: 78cqmin; animation: aa-flow1 19s ease-in-out infinite alternate; }
.aa-b2 { --aa-c: var(--aa-b2); left: 2%; top: 14%; width: 92cqmin; animation: aa-flow2 23s ease-in-out infinite alternate; }
.aa-b3 { --aa-c: var(--aa-b3); left: 34%; top: 30%; width: 80cqmin; animation: aa-flow3 27s ease-in-out infinite alternate; }
.aa-b4 { --aa-c: var(--aa-b4); left: 8%; top: 46%; width: 110cqmin; animation: aa-flow4 31s ease-in-out infinite alternate; }
.aa-rib { position: absolute; display: block; left: -30%; width: 160%; top: 16%; height: 24cqmin; border-radius: 50%; filter: blur(22px); opacity: .75;
  background: linear-gradient(90deg, transparent 6%, var(--aa-r1) 32%, var(--aa-r2) 58%, transparent 92%); animation: aa-sway 17s ease-in-out infinite alternate; }
.aa-rib2 { top: 28%; height: 16cqmin; opacity: .55; animation-duration: 23s; animation-direction: alternate-reverse; }
@keyframes aa-flow1 { 50% { transform: translate3d(-14%, 9%, 0) scale(1.12); } 100% { transform: translate3d(5%, 15%, 0) scale(.94); } }
@keyframes aa-flow2 { 50% { transform: translate3d(16%, -7%, 0) scale(1.14); } 100% { transform: translate3d(24%, 6%, 0) scale(.96); } }
@keyframes aa-flow3 { 50% { transform: translate3d(-18%, -10%, 0) scale(.9); } 100% { transform: translate3d(-6%, 8%, 0) scale(1.1); } }
@keyframes aa-flow4 { 50% { transform: translate3d(10%, -12%, 0) scale(1.08); } 100% { transform: translate3d(-12%, -4%, 0) scale(.95); } }
@keyframes aa-sway { from { transform: translate3d(-6%, 0, 0) rotate(-11deg) skewX(-14deg) scaleY(.8); } to { transform: translate3d(6%, 5%, 0) rotate(-4deg) skewX(10deg) scaleY(1.15); } }
.aa-stars { position: absolute; inset: 0; display: block; opacity: var(--aa-star-o); animation: aa-twinkle 5s ease-in-out infinite alternate;
  background-image: radial-gradient(circle 1.3px at 12% 14%, var(--aa-on) 60%, transparent), radial-gradient(circle 1px at 26% 32%, var(--aa-on) 60%, transparent),
    radial-gradient(circle 1.5px at 44% 9%, var(--aa-on) 60%, transparent), radial-gradient(circle 1px at 63% 22%, var(--aa-on) 60%, transparent),
    radial-gradient(circle 1.2px at 81% 12%, var(--aa-on) 60%, transparent), radial-gradient(circle 1px at 90% 34%, var(--aa-on) 60%, transparent),
    radial-gradient(circle 1.2px at 7% 41%, var(--aa-on) 60%, transparent), radial-gradient(circle 1px at 55% 40%, var(--aa-on) 60%, transparent),
    radial-gradient(circle 1.4px at 72% 47%, var(--aa-on) 60%, transparent), radial-gradient(circle 1px at 35% 52%, var(--aa-on) 60%, transparent); }
@keyframes aa-twinkle { to { opacity: calc(var(--aa-star-o) * .45); } }
.aa-flash { position: absolute; inset: 0; display: block; opacity: 0; background: radial-gradient(60% 45% at 50% 42%, var(--aa-flash-c), transparent 70%); transition: opacity 1.1s ease; }
.aa-root[data-aa-mode="aa-done"] .aa-flash { opacity: 1; }

/* ---------- heartbeat monitor: a faint ECG trace just beneath the lockup, swept like a patient monitor ---------- */
/* 2 x --aa-cx wide so it stays centred on the lockup (the phone width, the story panel on desktop) and scales with it;
   the middle beat's R peak stops just beneath the tagline's letters (they end ~34px below the brand centre), never crossing them */
.aa-mon { position: absolute; left: 0; top: 0; width: calc(var(--aa-cx) * 2 / var(--aa-cs)); height: 64px; pointer-events: none; transform-origin: 50% 40px;
  transform: translate3d(calc(var(--aa-cx) - 50%), calc(var(--aa-cy) + var(--aa-my) * var(--aa-cs) - 40px), 0) scale(var(--aa-cs));
  transition: transform .9s var(--spring), width .9s var(--spring), opacity .9s ease .35s; filter: drop-shadow(0 0 3px var(--aa-ecg-glow));
  /* mask stops: only their alpha matters */
  -webkit-mask-image: linear-gradient(90deg, transparent, var(--ink) 9%, var(--ink) 91%, transparent); mask-image: linear-gradient(90deg, transparent, var(--ink) 9%, var(--ink) 91%, transparent); }
.aa-root.aa-intro .aa-mon { opacity: 0; transition: none; }
.aa-mon-l { position: absolute; inset: 0; -webkit-mask-size: 300% 100%; mask-size: 300% 100%; -webkit-mask-repeat: repeat-x; mask-repeat: repeat-x; animation: aa-sweep 4.6s linear infinite; }
.aa-mon-l > svg { display: block; }
.aa-mon path { fill: none; stroke: var(--aa-on); stroke-linecap: round; stroke-linejoin: round; }
/* the sweep head sits at 2/3 of a 3x-wide mask tile: the trail fades out behind it, the old trace is wiped just ahead of it */
.aa-mon-base path { stroke-width: 1.6px; opacity: var(--aa-ecg-o); }
.aa-mon-base { -webkit-mask-image: linear-gradient(90deg, var(--ink) 66.7%, transparent 67%, transparent 68.4%, var(--ink) 69.6%); mask-image: linear-gradient(90deg, var(--ink) 66.7%, transparent 67%, transparent 68.4%, var(--ink) 69.6%); }
.aa-mon-hot path { stroke-width: 1.8px; }
.aa-mon-hot { opacity: var(--aa-ecg-hot); -webkit-mask-image: linear-gradient(90deg, transparent 46%, color-mix(in srgb, var(--ink) 30%, transparent) 58%, var(--ink) 66.4%, transparent 66.7%);
  mask-image: linear-gradient(90deg, transparent 46%, color-mix(in srgb, var(--ink) 30%, transparent) 58%, var(--ink) 66.4%, transparent 66.7%); }
.aa-mon-head path { stroke-width: 3px; }
.aa-mon-head { -webkit-mask-image: linear-gradient(90deg, transparent 65.7%, var(--ink) 66.5%, transparent 66.75%); mask-image: linear-gradient(90deg, transparent 65.7%, var(--ink) 66.5%, transparent 66.75%); }
/* head travels from just off the left edge to past the right one, so the trail fully leaves before the next sweep */
@keyframes aa-sweep { from { -webkit-mask-position: 102.5% 0; mask-position: 102.5% 0; } to { -webkit-mask-position: 18% 0; mask-position: 18% 0; } }
/* reduced motion: one still, fully drawn trace */
html.reduce-motion .aa-mon-hot, html.reduce-motion .aa-mon-head { display: none; }
html.reduce-motion .aa-mon-base { -webkit-mask: none; mask: none; animation: none; }
@media (prefers-reduced-motion: reduce) {
  .aa-mon-hot, .aa-mon-head { display: none; }
  .aa-mon-base { -webkit-mask: none; mask: none; animation: none; }
}

/* ---------- brand cluster and floating sub-test badges ---------- */
.aa-cluster { position: absolute; left: 0; top: 0; z-index: 2; pointer-events: none; color: var(--aa-on);
  transform: translate3d(calc(var(--aa-cx) - 50%), calc(var(--aa-cy) - 50%), 0) scale(var(--aa-cs)); transition: transform .9s var(--spring); will-change: transform; }
.aa-brand { margin: 0; display: grid; justify-items: center; gap: 4px; text-align: center; text-shadow: 0 2px 18px var(--aa-shade); }
.aa-oet { display: flex; font-family: var(--font-brand); font-weight: 700; font-size: 56px; line-height: .95; letter-spacing: -.02em; }
.aa-oet span { display: inline-block; }
.aa-with { font-size: 13.5px; font-weight: 800; letter-spacing: .06em; color: var(--aa-on-2); white-space: nowrap; transition: opacity .3s ease; }
/* the slim header shrinks the lockup to half size; the tagline would drop below 12px there, so it fades out */
.aa-root[data-aa-mode="aa-slim"] .aa-with, .aa-root.aa-x .aa-with { opacity: 0; }
.aa-play .aa-oet span { animation: aa-letter .9s var(--bounce) both; animation-delay: calc(var(--aa-i) * 90ms + 160ms); }
.aa-play .aa-with { animation: aa-fade .8s var(--spring) .55s both; }
.aa-play .aa-glass { animation: aa-pop .8s var(--bounce) both; animation-delay: calc(var(--aa-i) * 110ms + 480ms); }
@keyframes aa-letter { from { opacity: 0; transform: translateY(26px) rotate(-8deg) scale(.8); } }
@keyframes aa-fade { from { opacity: 0; transform: translateY(8px); } }
@keyframes aa-pop { from { opacity: 0; transform: scale(.4) rotate(-12deg); } }
.aa-badge { position: absolute; left: 50%; top: 50%; opacity: var(--aa-bk);
  transform: translate3d(calc(-50% + var(--aa-bx) * var(--aa-spread)), calc(-50% + var(--aa-by) * var(--aa-spread) * var(--aa-sy, 1)), 0) scale(calc(.3 + .7 * var(--aa-bk)));
  transition: transform .9s var(--spring), opacity .45s ease; }
.aa-par { transform: translate3d(calc(var(--aa-px) * var(--aa-d) * 1px), calc(var(--aa-py) * var(--aa-d) * 1px), 0); transition: transform .8s var(--spring); }
.aa-bob { animation: aa-bob var(--aa-t, 6s) ease-in-out infinite alternate; animation-delay: var(--aa-dl, 0s); }
@keyframes aa-bob { from { transform: translateY(-5px) rotate(calc(var(--aa-r, 4deg) * -1)); } to { transform: translateY(6px) rotate(var(--aa-r, 4deg)); } }
.aa-glass { display: flex; align-items: center; gap: 8px; padding: 12px; border-radius: 18px; color: var(--aa-on); background: var(--aa-glass); border: 1px solid var(--aa-glass-line);
  -webkit-backdrop-filter: blur(12px) saturate(1.5); backdrop-filter: blur(12px) saturate(1.5); box-shadow: 0 14px 30px -16px var(--aa-shade), inset 0 1px 0 var(--aa-glass-line); }
.aa-glass svg { width: 22px; height: 22px; }
.aa-glass span { display: none; font-size: 13px; font-weight: 800; white-space: nowrap; }
.aa-hello { position: absolute; left: 0; right: 0; top: 0; z-index: 2; display: grid; gap: 4px; padding: 0 24px; text-align: center; color: var(--aa-on); pointer-events: none; opacity: 0;
  transform: translate3d(0, calc(var(--aa-cy) + 92px), 0); transition: opacity .35s ease, transform .9s var(--spring); }
.aa-root[data-aa-mode="aa-done"] .aa-hello { opacity: 1; transition-delay: .3s, 0s; }
.aa-hello b { font-size: 22px; font-weight: 800; letter-spacing: -.01em; }
.aa-hello span { font-size: 14.5px; font-weight: 700; color: var(--aa-on-2); }

/* ---------- welcome carousel ---------- */
.aa-car { position: absolute; left: 0; right: 0; top: 0; z-index: 2; color: var(--aa-on); display: grid; grid-template-rows: minmax(0, 1fr) auto;
  transform: translate3d(0, calc(var(--aa-top) * .44), 0); height: calc(var(--aa-top) * .56 - 34px);
  transition: opacity .45s ease .15s, transform .9s var(--spring), visibility 0s; }
.aa-root:not([data-aa-mode="aa-welcome"]) .aa-car, .aa-root.aa-x .aa-car { opacity: 0; visibility: hidden; pointer-events: none; transition: opacity .2s ease, transform .9s var(--spring), visibility 0s linear .2s; }
.aa-car-vp { overflow: hidden; min-height: 0; }
.aa-car-drag { height: 100%; }
.aa-track { display: flex; height: 100%; transition: transform .65s var(--spring); }
.aa-slide { flex: 0 0 100%; min-width: 0; padding: 0 28px; display: grid; align-content: center; justify-items: center; gap: 6px; text-align: center; }
.aa-si { display: none; width: 44px; height: 44px; border-radius: 15px; place-items: center; background: var(--aa-glass); border: 1px solid var(--aa-glass-line); margin-bottom: 4px; }
.aa-slide h3 { margin: 0; font-size: 21px; font-weight: 800; letter-spacing: -.01em; line-height: 1.2; text-wrap: balance; text-shadow: 0 1px 10px var(--aa-shade); }
.aa-slide p { margin: 0; max-width: 36ch; font-size: 14.5px; line-height: 1.45; font-weight: 600; color: var(--aa-on-2); text-wrap: pretty; text-shadow: 0 1px 8px var(--aa-shade); }
.aa-dots { display: flex; justify-content: center; align-items: center; }
.aa-dot, .aa-carplay { width: 44px; height: 44px; padding: 0; border: 0; border-radius: 14px; background: none; color: var(--aa-on); display: grid; place-items: center; }
.aa-dot i { position: relative; display: block; width: 8px; height: 8px; border-radius: 99px; overflow: hidden; background: color-mix(in srgb, var(--aa-on) 55%, transparent); transition: width .45s var(--spring), background-color .3s; }
.aa-dot[aria-current="true"] i { width: 28px; background: color-mix(in srgb, var(--aa-on) 32%, transparent); }
.aa-dot[aria-current="true"] i::after { content: ""; position: absolute; inset: 0; border-radius: inherit; background: var(--aa-on); transform-origin: left; }
.aa-root.aa-auto .aa-dot[aria-current="true"] i::after { animation: aa-fill 6s linear both; }
.aa-root.aa-hold .aa-dot[aria-current="true"] i::after { animation-play-state: paused; }
@keyframes aa-fill { from { transform: scaleX(0); } }
.aa-carplay { opacity: .85; }
.aa-car :focus-visible, .aa-pbtn:focus-visible { outline-color: var(--aa-on); }

/* ---------- the sheet ---------- */
.aa-sheet { position: absolute; left: 0; right: 0; top: 0; height: 100%; z-index: 3; display: flex; flex-direction: column; background: var(--surface); color: var(--ink);
  border-radius: 30px 30px 0 0; box-shadow: 0 -20px 50px -24px var(--aa-shade); transform: translate3d(0, var(--aa-top), 0); transition: transform .8s var(--spring); }
.aa-root.aa-intro .aa-sheet { transform: translate3d(0, calc(100cqh + 30px), 0); transition: none; }
.aa-root.aa-dragging .aa-sheet { transition: none; }
.aa-root[data-aa-mode="aa-done"] .aa-sheet { transition: transform .75s cubic-bezier(.5, 0, .2, 1); }
.aa-grab { flex: none; width: 100%; height: 44px; margin-bottom: -6px; padding: 0; border: 0; border-radius: 30px 30px 0 0; background: none; display: grid; place-items: center; touch-action: none; cursor: grab; }
.aa-grab::before { content: ""; width: 44px; height: 5px; border-radius: 99px; background: var(--line); transition: background-color .2s, width .3s var(--spring); }
@media (hover: hover) { .aa-grab:not(:disabled):hover::before { background: color-mix(in srgb, var(--violet) 40%, var(--line)); width: 52px; } }
.aa-grab:disabled { cursor: default; }
.aa-scroll { flex: none; height: max(0px, calc(100cqh - var(--aa-top) - 38px)); overflow-x: hidden; overflow-y: auto; overscroll-behavior: contain; padding: 0 18px 28px; display: flex; flex-direction: column; }
.aa-col { width: 100%; }
/* sheet ECG accent: redraws on every step, resolves into a check on success, wobbles briefly on an error (never flatlines) */
.aa-ecg { display: block; width: 100%; height: auto; margin: 0 0 6px; overflow: visible; }
/* a 2-unit gap: with "1 1" the next dash starts exactly at the path end, and round caps can paint it as a stray dot */
.aa-ecg path { fill: none; stroke-linecap: round; stroke-linejoin: round; stroke-dasharray: 1 2; }
.aa-ecg .aa-e-base { stroke: var(--line); stroke-width: 1; stroke-dasharray: 2 5; }
.aa-ecg .aa-e-beat { stroke: var(--violet); stroke-width: 2; stroke-dashoffset: 1; transition: stroke-dashoffset 1.2s var(--spring), opacity .25s; }
.aa-ecg .aa-e-wob { stroke: var(--aa-warn); stroke-width: 2; stroke-dashoffset: 1; opacity: 0; transition: stroke-dashoffset .5s ease-out, opacity .2s; }
.aa-ecg .aa-e-ok { stroke: var(--aa-ok); stroke-width: 2.6; stroke-dashoffset: 1; transition: stroke-dashoffset .8s var(--spring) .1s; }
.aa-ecg[data-aa-ecg="aa-off"] path { transition: none; }
.aa-ecg[data-aa-ecg="aa-idle"] .aa-e-beat { stroke-dashoffset: 0; }
.aa-ecg[data-aa-ecg="aa-err"] .aa-e-beat { stroke-dashoffset: 0; opacity: .18; }
.aa-ecg[data-aa-ecg="aa-err"] .aa-e-wob { stroke-dashoffset: 0; opacity: 1; }
.aa-ecg[data-aa-ecg="aa-ok"] .aa-e-beat { stroke-dashoffset: 0; opacity: 0; }
.aa-ecg[data-aa-ecg="aa-ok"] .aa-e-ok { stroke-dashoffset: 0; }
.aa-off { display: none; gap: 10px; align-items: flex-start; padding: 12px 14px; margin-bottom: 12px; border-radius: 16px; font-size: 13.5px; line-height: 1.4;
  background: color-mix(in srgb, var(--amber) 14%, var(--surface)); border: 1px solid color-mix(in srgb, var(--amber) 40%, var(--line)); }
.aa-root.aa-offline .aa-off { display: flex; animation: aa-fade .45s var(--spring); }
.aa-off p { margin: 0; }
.aa-offi { flex: none; display: grid; margin-top: 1px; color: color-mix(in srgb, var(--amber) 70%, var(--ink)); }
.aa-bar { display: flex; align-items: center; gap: 10px; min-height: 44px; margin-bottom: 10px; }
.aa-back { flex: none; width: 44px; height: 44px; border-radius: 14px; border: 1px solid var(--line); background: var(--surface); color: var(--ink); display: grid; place-items: center; transition: transform .2s var(--spring), background-color .2s; }
.aa-back:active { transform: scale(.92); }
@media (hover: hover) { .aa-back:hover { background: var(--surface-2); } }
.aa-tabs { flex: 1; min-width: 0; }
.aa-root .aa-tabs button { min-height: 44px; font-size: 14px; }
.aa-stage { position: relative; }
.aa-pane { display: grid; gap: 14px; min-width: 0; }
.aa-pane > *, .aa-pane .aa-form > *, .aa-pane .aa-field { min-width: 0; }
.aa-pane .aa-em { overflow-wrap: anywhere; }
.aa-pane.aa-leaving { position: absolute; left: 0; right: 0; top: 0; pointer-events: none; }
.aa-head { display: grid; gap: 4px; justify-items: start; }
.aa-head.aa-c, .aa-c { justify-items: center; text-align: center; }
.aa-ht { width: 52px; height: 52px; margin-bottom: 8px; border-radius: 17px; display: grid; place-items: center; background: var(--lavender); color: var(--violet); position: relative; }
.aa-ht.aa-ping::after { content: ""; position: absolute; top: -4px; right: -4px; width: 14px; height: 14px; border-radius: 50%; background: var(--red); box-shadow: 0 0 0 3px var(--surface); }
.aa-in .aa-ht { animation: aa-pop .7s var(--bounce) .08s both; }
.aa-h { margin: 0; font-size: 24px; font-weight: 800; letter-spacing: -.02em; line-height: 1.15; text-wrap: balance; outline: none; border-radius: 6px; }
.aa-h:focus-visible { outline: 2px solid var(--violet); outline-offset: 4px; }
.aa-sub { margin: 2px 0 0; color: var(--muted); font-size: 14.5px; line-height: 1.45; text-wrap: pretty; }
.aa-sub b { color: var(--ink); font-weight: 800; word-break: break-all; }
.aa-form { display: grid; gap: 14px; }
.aa-2col { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 10px; }
.aa-2col > *, .aa-2col .input, .aa-2col input { min-width: 0; }
.aa-opt { font-weight: 600; color: var(--muted); }
.aa-hint { margin: 0; font-size: 12.5px; color: var(--muted); line-height: 1.4; }
.aa-lead { display: grid; flex: none; color: var(--muted); }
.aa-root .input.aa-bad { border-color: var(--red); box-shadow: 0 0 0 4px color-mix(in srgb, var(--red) 14%, transparent); }
.aa-err { margin: 0; display: flex; gap: 6px; align-items: flex-start; font-size: 13px; font-weight: 700; line-height: 1.35; color: var(--aa-red-ink); }
.aa-err:empty { display: none; }
.aa-err svg { width: 16px; height: 16px; flex: none; margin-top: 1px; }
.aa-root .input .aa-peek { width: 44px; height: 44px; margin-right: -10px; border-radius: 12px; color: var(--muted); }
.aa-root .input .aa-peek[aria-pressed="true"] { color: var(--violet); }
.aa-root input[type="date"] { min-height: 46px; }
/* floating labels: the label sits inside the field (after the icon or code picker, via .aa-flw) and rises to the top edge on focus or once filled */
.aa-root .aa-fl { position: relative; min-height: 58px; transition: border-color .2s, box-shadow .3s ease; }
.aa-root .aa-fl:focus-within { border-color: var(--violet); box-shadow: 0 0 0 4px color-mix(in srgb, var(--violet) var(--aa-gl), transparent), 0 12px 28px -14px color-mix(in srgb, var(--violet) 65%, transparent); }
.aa-root .aa-fl.aa-bad:focus-within { border-color: var(--red); box-shadow: 0 0 0 4px color-mix(in srgb, var(--red) var(--aa-gl), transparent), 0 12px 28px -14px color-mix(in srgb, var(--red) 50%, transparent); }
.aa-root .aa-fl .aa-lead { transition: color .2s; }
.aa-root .aa-fl:focus-within .aa-lead { color: var(--violet); }
.aa-root .aa-fl.aa-bad .aa-lead { color: var(--aa-red-ink); }
.aa-flw { position: relative; flex: 1; min-width: 0; display: flex; }
.aa-root .aa-flw input { height: 55px; padding: 19px 0 3px; }
.aa-root .aa-flw label { position: absolute; left: 0; top: 50%; max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; pointer-events: none;
  font-size: 15.5px; font-weight: 600; line-height: 1.25; color: var(--muted); transform: translateY(-50%); transform-origin: left center; transition: transform .3s var(--spring), color .2s; }
/* floated: 15.5px x .8 = 12.4px; max-width 125% so the scaled label can use the full width */
.aa-root .aa-flw input:focus + label, .aa-root .aa-flw input:not(:placeholder-shown) + label, .aa-root .aa-flw input.aa-has + label { max-width: 125%; font-weight: 800; transform: translateY(calc(-50% - 13px)) scale(.8); }
.aa-root .aa-flw input:-webkit-autofill + label { max-width: 125%; font-weight: 800; transform: translateY(calc(-50% - 13px)) scale(.8); }
.aa-root .aa-flw input:focus + label { color: var(--violet); }
.aa-root .aa-fl.aa-bad .aa-flw label { color: var(--aa-red-ink); }
/* hints such as "you@example.com" show only while the field is focused and empty */
.aa-root .aa-flw input::placeholder { color: transparent; opacity: 1; transition: color .2s; }
.aa-root .aa-flw input:focus::placeholder { color: var(--muted); }
/* the autofill animations are only hooks (see aa-has in the script): aa-af when autofill starts, aa-afx when it ends,
   so a cancelled preview (which also fills the form's other, unfocused fields) does not leave labels floating over empty boxes;
   the inset shadow keeps the field's own colours */
.aa-root .aa-flw input:-webkit-autofill { animation: aa-af 1ms; -webkit-text-fill-color: var(--ink); box-shadow: 0 0 0 40px var(--surface) inset; }
.aa-root .aa-flw input:not(:-webkit-autofill) { animation: aa-afx 1ms; }
@keyframes aa-af { from { opacity: 1; } }
@keyframes aa-afx { from { opacity: 1; } }
.aa-cc { position: relative; flex: none; display: flex; align-items: center; gap: 4px; min-height: 44px; padding-right: 10px; margin-right: 2px; border-right: 1px solid var(--line); font-size: 15px; font-weight: 800; border-radius: 10px; }
.aa-cc select { position: absolute; inset: 0; width: 100%; opacity: 0; cursor: pointer; font-size: 16px; }
.aa-cc:focus-within { outline: 2px solid var(--violet); outline-offset: 2px; }
.aa-cc svg { color: var(--muted); }
.aa-row2 { display: flex; align-items: center; justify-content: space-between; gap: 4px 8px; flex-wrap: wrap; }
.aa-link { min-height: 44px; padding: 0 4px; border: 0; background: none; color: var(--violet); font-size: 14px; font-weight: 800; border-radius: 10px; }
.aa-link:disabled { color: var(--muted); cursor: default; }
.aa-mid { justify-self: center; }
.aa-inl { padding: 0; border: 0; background: none; color: var(--violet); font: inherit; font-weight: 800; text-decoration: underline; text-underline-offset: 2px; }
.aa-foot { margin: 0; text-align: center; font-size: 14px; color: var(--muted); }
.aa-or { display: flex; align-items: center; gap: 12px; color: var(--muted); font-size: 12.5px; font-weight: 800; letter-spacing: .08em; text-transform: uppercase; }
.aa-or::before, .aa-or::after { content: ""; flex: 1; height: 1px; background: var(--line); }

/* switches */
.aa-swrow { display: flex; align-items: center; gap: 6px; min-height: 44px; }
.aa-swrow label { font-size: 14px; font-weight: 700; line-height: 1.35; cursor: pointer; }
.aa-sw { flex: none; width: 54px; height: 44px; margin-left: -4px; padding: 0; border: 0; background: none; display: grid; place-items: center; border-radius: 14px; }
.aa-trk { display: block; width: 48px; height: 28px; padding: 3px; border-radius: 99px; background: color-mix(in srgb, var(--muted) 70%, var(--surface-2)); transition: background-color .3s, box-shadow .2s; }
.aa-thumb { display: block; width: 22px; height: 22px; border-radius: 50%; background: var(--surface); box-shadow: var(--shadow); transition: transform .45s var(--bounce), background-color .3s; }
.aa-sw[aria-checked="true"] .aa-trk { background: var(--violet); }
.aa-sw[aria-checked="true"] .aa-thumb { transform: translateX(20px); background: var(--on-violet); }
.aa-sw.aa-bad .aa-trk { box-shadow: 0 0 0 2px var(--red); }

/* buttons */
.aa-root .aa-big { min-height: 52px; font-size: 16px; }
.aa-go { position: relative; }
.aa-go .aa-lbl { display: inline-flex; align-items: center; gap: 8px; transition: opacity .2s, transform .3s var(--spring); }
.aa-go .aa-spin, .aa-go .aa-ok { position: absolute; inset: 0; margin: auto; opacity: 0; transform: scale(.5); transition: opacity .2s, transform .4s var(--bounce); }
.aa-spin { display: block; width: 20px; height: 20px; border-radius: 50%; border: 2.5px solid color-mix(in srgb, currentColor 30%, transparent); border-top-color: currentColor; animation: aa-rot .7s linear infinite; }
@keyframes aa-rot { to { rotate: 360deg; } }
.aa-ok { display: grid; place-items: center; width: 24px; height: 24px; }
.aa-ok svg { width: 22px; height: 22px; stroke-width: 3; stroke-dasharray: 24; stroke-dashoffset: 24; transition: stroke-dashoffset .4s .1s ease; }
.aa-go.aa-busy .aa-lbl, .aa-go.aa-done .aa-lbl { opacity: 0; transform: scale(.9); }
.aa-go.aa-busy .aa-spin, .aa-go.aa-done .aa-ok { opacity: 1; transform: none; }
.aa-go.aa-done .aa-ok svg { stroke-dashoffset: 0; }
.aa-root .aa-go.aa-done { background: var(--aa-ok); color: var(--surface); box-shadow: 0 10px 22px -12px var(--aa-ok); }
.aa-root .btn:disabled { cursor: not-allowed; }
.aa-root .btn:disabled:not(.aa-busy):not(.aa-done) { opacity: .5; }
.aa-social { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; }
.aa-soc { min-width: 0; min-height: 48px; padding: 0 6px; border-radius: 14px; border: 1.5px solid var(--line); background: var(--surface); color: var(--ink); display: inline-flex; align-items: center; justify-content: center; gap: 7px;
  font-size: 13.5px; font-weight: 800; transition: border-color .2s, background-color .2s, transform .2s var(--spring); }
.aa-soc { background: color-mix(in srgb, var(--surface) 90%, var(--lavender)); box-shadow: 0 1px 2px rgb(15 23 42 / .06), 0 8px 18px -12px rgb(15 23 42 / .28); padding: 0 4px; gap: 6px; font-size: 12.5px; letter-spacing: -.01em; }
@container app (min-width: 900px) { .aa-soc { padding: 0 8px; gap: 8px; font-size: 13.5px; letter-spacing: 0; } }
.aa-soc svg { width: 20px; height: 20px; flex: none; transition: transform .35s var(--bounce); }
.aa-soc:active svg { transform: scale(.85) rotate(-6deg); }
@media (hover: hover) { .aa-soc:not(:disabled):hover svg { transform: translateY(-1px) scale(1.1); } }
.aa-pane:not([hidden]) .aa-soc { animation: aa-socin .55s var(--spring) backwards; animation-delay: .12s; }
.aa-pane:not([hidden]) .aa-soc:nth-child(2) { animation-delay: .19s; }
.aa-pane:not([hidden]) .aa-soc:nth-child(3) { animation-delay: .26s; }
@keyframes aa-socin { from { opacity: 0; transform: translateY(10px) scale(.96); } }
.aa-soc > span { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
.aa-soc .aa-spin { display: none; width: 18px; height: 18px; }
.aa-soc.aa-busy .aa-spin { display: block; }
.aa-soc.aa-busy svg { display: none; }
.aa-soc:active { transform: scale(.96); }
@media (hover: hover) { .aa-soc:not(:disabled):hover { border-color: color-mix(in srgb, var(--violet) 40%, var(--line)); background: var(--surface-2); } }
.aa-soc:disabled { opacity: .5; cursor: not-allowed; }

/* one-time code */
.aa-otp { display: flex; justify-content: center; gap: clamp(5px, 2cqw, 8px); min-width: 0; }
.aa-field { grid-template-columns: minmax(0, 1fr); }
/* width:0 + flex-grow: boxes share the row instead of forcing it wider than the phone */
.aa-otp input { flex: 1 1 0; width: 0; min-width: 0; max-width: 54px; height: 60px; padding: 0; border-radius: 16px; border: 1.5px solid var(--line); background: var(--surface); color: var(--ink);
  font: inherit; font-size: 24px; font-weight: 800; text-align: center; caret-color: var(--violet); font-variant-numeric: tabular-nums; transition: border-color .2s, box-shadow .2s, background-color .2s; }
.aa-otp input:nth-child(3) { margin-right: 6px; }
.aa-otp input:focus { outline: none; border-color: var(--violet); box-shadow: 0 0 0 4px color-mix(in srgb, var(--violet) 18%, transparent); }
.aa-otp input.aa-filled { border-color: color-mix(in srgb, var(--violet) 55%, var(--line)); background: color-mix(in srgb, var(--lavender) 45%, var(--surface)); animation: aa-tick .3s var(--bounce); }
.aa-otp.aa-bad input { border-color: var(--red); }
@keyframes aa-tick { 50% { transform: scale(1.08); } }
.aa-resend { margin: 0; display: flex; justify-content: center; align-items: center; flex-wrap: wrap; gap: 0 10px; font-size: 14px; color: var(--muted); }

/* lock-out ring */
.aa-ringwrap { position: relative; width: 132px; height: 132px; margin: 4px auto; }
.aa-ringwrap svg { width: 100%; height: 100%; transform: rotate(-90deg); }
.aa-ringwrap circle { fill: none; stroke-width: 8; }
.aa-rtrk { stroke: var(--surface-2); }
.aa-rval { stroke: var(--violet); stroke-linecap: round; transition: stroke-dashoffset .3s linear; }
.aa-rlbl { position: absolute; inset: 0; display: grid; place-content: center; text-align: center; }
.aa-rlbl b { font-size: 34px; font-weight: 800; line-height: 1; }
.aa-rlbl span { font-size: 12px; font-weight: 700; color: var(--muted); }

/* sign-up progress: in the aurora on phones, at the top of the form panel on desktop */
.aa-steps { position: absolute; left: 16px; right: 16px; bottom: calc(100% + 16px); margin: 0; padding: 0; list-style: none; display: grid; grid-template-columns: repeat(3, minmax(0, 1fr));
  --aa-st-trk: color-mix(in srgb, var(--aa-on) 35%, transparent); --aa-st-fill: var(--aa-on); --aa-st-on: var(--aa-sky-mid); --aa-st-txt: var(--aa-on-2); --aa-st-cur: var(--aa-on);
  opacity: 0; visibility: hidden; transition: opacity .25s ease, visibility 0s linear .25s; }
.aa-root[data-aa-mode="aa-slim"] .aa-steps { opacity: 1; visibility: visible; transition: opacity .5s ease .25s, visibility 0s; }
.aa-st { position: relative; display: grid; justify-items: center; align-content: start; gap: 6px; text-align: center; }
.aa-st + .aa-st::before, .aa-st + .aa-st::after { content: ""; position: absolute; top: 14px; right: calc(50% + 21px); width: calc(100% - 42px); height: 3px; border-radius: 3px; }
.aa-st + .aa-st::before { background: var(--aa-st-trk); }
.aa-st + .aa-st::after { background: var(--aa-st-fill); transform: scaleX(0); transform-origin: left; transition: transform .6s var(--spring) .1s; }
.aa-st.aa-cur::after, .aa-st.aa-done::after { transform: scaleX(1); }
.aa-node { position: relative; width: 31px; height: 31px; border-radius: 50%; display: grid; place-items: center; border: 2px solid var(--aa-st-trk); color: var(--aa-st-txt);
  font-size: 13px; font-weight: 800; transition: background-color .3s, border-color .3s, color .3s, transform .5s var(--bounce); }
.aa-node svg { position: absolute; width: 15px; height: 15px; stroke-width: 3; opacity: 0; transform: scale(.4); transition: opacity .2s, transform .4s var(--bounce); }
.aa-num { transition: opacity .2s; }
.aa-st.aa-cur .aa-node, .aa-st.aa-done .aa-node { background: var(--aa-st-fill); border-color: var(--aa-st-fill); color: var(--aa-st-on); }
.aa-st.aa-cur .aa-node { transform: scale(1.12); }
.aa-st.aa-done .aa-num { opacity: 0; }
.aa-st.aa-done .aa-node svg { opacity: 1; transform: none; }
.aa-stt { max-width: 13ch; font-size: 12.5px; font-weight: 800; line-height: 1.2; color: var(--aa-st-txt); }
.aa-st.aa-cur .aa-stt { color: var(--aa-st-cur); }

/* profession tiles and target chips (real radios underneath) */
.aa-fs { min-width: 0; margin: 0; padding: 0; border: 0; display: grid; gap: 8px; }
.aa-fs legend { padding: 0; margin-bottom: 8px; font-size: 13px; font-weight: 800; }
.aa-tiles { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; }
.aa-tile, .aa-cchip { position: relative; }
.aa-tile input, .aa-cchip input { position: absolute; inset: 0; width: 100%; height: 100%; margin: 0; opacity: 0; cursor: pointer; z-index: 1; }
.aa-tile label { position: relative; min-height: 88px; padding: 10px 6px; border-radius: 16px; border: 1.5px solid var(--line); background: var(--surface); display: grid; justify-items: center; align-content: center; gap: 6px;
  text-align: center; font-size: 12.5px; font-weight: 800; line-height: 1.2; transition: border-color .2s, background-color .2s, transform .25s var(--spring); }
.aa-ti { width: 38px; height: 38px; border-radius: 12px; display: grid; place-items: center; background: var(--surface-2); color: var(--violet); transition: background-color .25s, color .25s, transform .45s var(--bounce); }
.aa-tck { position: absolute; top: 6px; right: 6px; width: 20px; height: 20px; border-radius: 50%; display: grid; place-items: center; background: var(--violet); color: var(--on-violet); opacity: 0; transform: scale(.3); transition: opacity .2s, transform .4s var(--bounce); }
.aa-tck svg { width: 12px; height: 12px; stroke-width: 3.2; }
.aa-tile input:checked + label { border-color: var(--violet); background: color-mix(in srgb, var(--lavender) 55%, var(--surface)); }
.aa-tile input:checked + label .aa-ti { background: var(--violet); color: var(--on-violet); transform: scale(1.08) rotate(-6deg); }
.aa-tile input:checked + label .aa-tck { opacity: 1; transform: none; }
.aa-tile input:active + label, .aa-cchip input:active + label { transform: scale(.96); }
.aa-tile input:focus-visible + label, .aa-cchip input:focus-visible + label { outline: 2px solid var(--violet); outline-offset: 2px; }
.aa-chips { display: flex; flex-wrap: wrap; gap: 8px; }
.aa-cchip label { min-height: 44px; padding: 0 16px; border-radius: 99px; border: 1.5px solid var(--line); background: var(--surface); display: inline-flex; align-items: center; gap: 6px;
  font-size: 14px; font-weight: 800; transition: border-color .2s, background-color .2s, color .2s, transform .25s var(--spring); }
.aa-cchip label svg { width: 16px; height: 16px; stroke-width: 3; display: none; }
.aa-cchip input:checked + label { border-color: var(--violet); background: var(--violet); color: var(--on-violet); }
.aa-cchip input:checked + label svg { display: block; animation: aa-pop .4s var(--bounce); }
.aa-fs.aa-bad .aa-tile label, .aa-fs.aa-bad .aa-cchip label { border-color: color-mix(in srgb, var(--red) 55%, var(--line)); }

/* password strength */
.aa-meterbox { display: grid; gap: 8px; }
.aa-meter { display: grid; grid-template-columns: repeat(4, 1fr); gap: 5px; }
.aa-meter i { position: relative; height: 6px; border-radius: 99px; overflow: hidden; background: var(--surface-2); }
.aa-meter i::after { content: ""; position: absolute; inset: 0; border-radius: inherit; background: var(--aa-mc, var(--violet)); transform: scaleX(0); transform-origin: left; transition: transform .45s var(--spring), background-color .3s; }
.aa-meter i.aa-on::after { transform: scaleX(1); }
.aa-mrow { margin: 0; display: flex; justify-content: space-between; gap: 8px; font-size: 12.5px; font-weight: 800; color: var(--muted); }
.aa-mlbl { color: var(--aa-mt, var(--muted)); transition: color .3s; }
.aa-reqs { margin: 0; padding: 0; list-style: none; display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 6px 10px; font-size: 13px; font-weight: 700; color: var(--muted); }
.aa-reqs li { display: flex; align-items: center; gap: 6px; transition: color .25s; }
.aa-rq { flex: none; width: 18px; height: 18px; border-radius: 50%; border: 1.5px solid var(--line); display: grid; place-items: center; color: transparent; transition: background-color .25s, border-color .25s, color .25s, transform .4s var(--bounce); }
.aa-rq svg { width: 12px; height: 12px; stroke-width: 3.2; stroke-dasharray: 24; stroke-dashoffset: 24; transition: stroke-dashoffset .35s .05s ease; }
.aa-reqs li.aa-met { color: var(--ink); }
.aa-reqs li.aa-met .aa-rq { background: var(--aa-ok); border-color: var(--aa-ok); color: var(--surface); transform: scale(1.1); }
.aa-reqs li.aa-met .aa-rq svg { stroke-dashoffset: 0; }

/* success moments, quick unlock */
.aa-bigok { width: 92px; height: 92px; margin: 6px auto 2px; border-radius: 30px; display: grid; place-items: center; background: var(--aa-ok); color: var(--surface); box-shadow: 0 18px 40px -18px var(--aa-ok); }
.aa-bigok svg { width: 46px; height: 46px; stroke-width: 2.6; stroke-dasharray: 24; }
.aa-in .aa-bigok { animation: aa-pop .8s var(--bounce) both; }
.aa-in .aa-bigok svg { animation: aa-draw .6s ease .35s both; }
@keyframes aa-draw { from { stroke-dashoffset: 24; } }
.aa-av { width: 68px; height: 68px; margin: 0 auto 6px; border-radius: 24px; display: grid; place-items: center; background: linear-gradient(135deg, var(--aa-sky-mid), var(--aa-sky-low)); color: var(--aa-on);
  font-size: 22px; font-weight: 800; box-shadow: 0 14px 30px -16px var(--aa-sky-mid); }
.aa-scanwrap { position: relative; width: 120px; height: 120px; margin: 6px auto; }
.aa-scanwrap::before { content: ""; position: absolute; inset: 0; border-radius: 38px; border: 2px solid color-mix(in srgb, var(--violet) 45%, transparent); animation: aa-ping 2.4s var(--spring) infinite; }
@keyframes aa-ping { from { opacity: .9; transform: scale(1); } 70%, to { opacity: 0; transform: scale(1.22); } }
.aa-scan { position: relative; width: 100%; height: 100%; border-radius: 38px; overflow: hidden; display: grid; place-items: center; background: color-mix(in srgb, var(--lavender) 70%, var(--surface)); color: var(--violet); transition: background-color .4s, color .4s; }
.aa-fp, .aa-ok3 { grid-area: 1 / 1; display: grid; transition: opacity .3s, transform .5s var(--bounce); }
.aa-fp svg { width: 60px; height: 60px; stroke-width: 1.6; }
.aa-ok3 { opacity: 0; transform: scale(.4); }
.aa-ok3 svg { width: 52px; height: 52px; stroke-width: 2.6; }
.aa-scanline { position: absolute; left: 14%; right: 14%; top: 0; height: 3px; border-radius: 3px; background: var(--violet); box-shadow: 0 0 14px 2px color-mix(in srgb, var(--violet) 60%, transparent); opacity: 0; }
.aa-scan.aa-scanning .aa-scanline { opacity: 1; animation: aa-scanmv .65s ease-in-out infinite alternate; }
.aa-scan.aa-scanning .aa-fp { animation: aa-fpglow .65s ease-in-out infinite alternate; }
@keyframes aa-scanmv { from { transform: translateY(16px); } to { transform: translateY(100px); } }
@keyframes aa-fpglow { to { opacity: .5; } }
.aa-scan.aa-ok2 { background: var(--aa-ok); color: var(--surface); }
.aa-scan.aa-ok2 .aa-fp { opacity: 0; transform: scale(.6); }
.aa-scan.aa-ok2 .aa-ok3 { opacity: 1; transform: none; }
.aa-qlinks { display: flex; justify-content: center; }

/* prototype menu */
.aa-pbtn { position: absolute; top: calc(14px + env(safe-area-inset-top, 0px)); right: 14px; z-index: 6; min-height: 44px; padding: 0 14px 0 11px; border-radius: 99px; display: inline-flex; align-items: center; gap: 6px;
  border: 1px solid var(--aa-glass-line); background: color-mix(in srgb, var(--aa-sky-top) 50%, transparent); color: var(--aa-on); font-size: 12.5px; font-weight: 800;
  -webkit-backdrop-filter: blur(10px); backdrop-filter: blur(10px); transition: opacity .3s, transform .2s var(--spring); }
.aa-pbtn svg { width: 16px; height: 16px; }
.aa-pbtn:active { transform: scale(.95); }
.aa-root[data-aa-mode="aa-done"] .aa-pbtn { opacity: 0; pointer-events: none; }
.aa-pop { position: absolute; top: calc(66px + env(safe-area-inset-top, 0px)); right: 12px; z-index: 7; width: min(330px, calc(100% - 24px)); max-height: calc(100% - 76px); overflow-y: auto; padding: 14px; display: grid; gap: 10px;
  border-radius: 22px; border: 1px solid var(--line); background: var(--surface); color: var(--ink); box-shadow: var(--shadow-lift); transform-origin: top right; }
.aa-pop-h { margin: 0; font-size: 14px; font-weight: 800; }
.aa-pop-l { font-size: 12px; font-weight: 800; letter-spacing: .1em; text-transform: uppercase; color: var(--muted); }
.aa-pchips { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 6px; }
.aa-pchip { min-height: 44px; padding: 0 12px; border-radius: 99px; border: 1px solid var(--line); background: var(--surface); color: var(--ink); font-size: 13px; font-weight: 800; }
.aa-pchip[aria-pressed="true"] { background: var(--violet); border-color: var(--violet); color: var(--on-violet); }
.aa-hints { margin: 0; padding-left: 18px; display: grid; gap: 4px; font-size: 12.5px; line-height: 1.4; color: var(--muted); }
.aa-hints b { color: var(--ink); }

/* short screens (most phones once the browser bar is counted): flatten the badge ring so the top badges clear the
   Prototype button and the bottom ones clear the carousel, and tighten the slide copy so it is not clipped */
@container aa (max-height: 740px) {
  .aa-cluster { --aa-sy: .5; }
  .aa-slide h3 { font-size: 19px; }
  .aa-slide p { font-size: 13.5px; line-height: 1.4; }
}
/* desktop panels narrower than ~600px: the labelled badges would run off the left edge at the wide spread */
@container aa (max-width: 1099px) { .aa-root:not([data-aa-mode="aa-done"]) .aa-cluster { --aa-spread: 1; } }
/* short phones: below ~690px the carousel heading rises into the trace's S dip, so the monitor waits for the form steps
   (the expanded sheet hides the carousel, so the trace stays there) */
@container aa (max-width: 899px) and (max-height: 690px) { .aa-root:not(.aa-x)[data-aa-mode="aa-welcome"] .aa-mon { opacity: 0; } }

/* ---------- desktop: story panel left, form panel right ---------- */
@container app (min-width: 900px) {
  .aa-root[data-aa-mode] .aa-with { opacity: 1; }
  /* badges ride inside the scaled cluster (x 1.15); the 1.2 spread drops to 1 below 1100px, see the aa container query above */
  .aa-root, .aa-root[data-aa-mode], .aa-root.aa-x[data-aa-mode] { --aa-top: 0px; --aa-cx: 27.5cqw; --aa-cy: 33cqh; --aa-cs: 1.15; --aa-spread: 1.2; --aa-bk: 1; --aa-my: 54px; }
  .aa-root.aa-root.aa-root[data-aa-mode="aa-done"] { --aa-cx: 50cqw; --aa-cy: 40cqh; --aa-cs: 1.4; --aa-spread: 1.9; --aa-bscale: 1.3; }
  .aa-sheet { left: 55%; border-radius: 34px 0 0 34px; transform: none; box-shadow: -30px 0 70px -40px var(--aa-shade); transition: transform .8s var(--spring), opacity .5s ease; }
  .aa-root.aa-intro .aa-sheet { transform: translate3d(14%, 0, 0); opacity: 0; }
  .aa-root[data-aa-mode="aa-done"] .aa-sheet { transform: translate3d(105%, 0, 0); }
  .aa-grab { display: none; }
  .aa-scroll { flex: 1 1 auto; height: auto; min-height: 0; padding: 36px clamp(28px, 5cqw, 72px) 40px; }
  .aa-col { max-width: 420px; margin: auto; }
  .aa-steps { position: static; display: none; width: min(420px, calc(100% - 56px)); margin: 36px auto 0; opacity: 1; visibility: visible;
    --aa-st-trk: var(--line); --aa-st-fill: var(--violet); --aa-st-on: var(--on-violet); --aa-st-txt: var(--muted); --aa-st-cur: var(--ink); }
  .aa-root[data-aa-mode="aa-slim"] .aa-steps { display: grid; }
  .aa-car { right: 45%; transform: translate3d(0, 57cqh, 0); height: 33cqh; }
  .aa-root[data-aa-mode] .aa-car { opacity: 1; visibility: visible; pointer-events: auto; transition: opacity .4s ease, visibility 0s; }
  .aa-root.aa-root[data-aa-mode="aa-done"] .aa-car { opacity: 0; visibility: hidden; pointer-events: none; }
  .aa-si { display: grid; }
  .aa-slide h3 { font-size: 26px; }
  .aa-slide p { font-size: 16px; }
  .aa-glass { padding: 12px 16px 12px 12px; }
  .aa-glass span { display: inline; }
  .aa-pbtn { right: auto; left: 16px; }
  .aa-pop { right: auto; left: 16px; transform-origin: top left; }
  .aa-hello { right: 0; transform: translate3d(0, calc(var(--aa-cy) + 128px), 0); }
  .aa-hello b { font-size: 28px; }
}
`);
  OET.registerIcon("aa-chev", '<path d="m6 9 6 6 6-6"/>');

  /* ---------- data ---------- */
  const flag = (iso) => String.fromCodePoint(...[...iso].map((c) => 0x1f1e6 + c.charCodeAt(0) - 65));
  const CC = [["GB", "United Kingdom", "44"], ["IE", "Ireland", "353"], ["AU", "Australia", "61"], ["NZ", "New Zealand", "64"], ["IN", "India", "91"], ["PK", "Pakistan", "92"],
    ["PH", "Philippines", "63"], ["NG", "Nigeria", "234"], ["AE", "United Arab Emirates", "971"], ["SA", "Saudi Arabia", "966"], ["EG", "Egypt", "20"], ["KE", "Kenya", "254"],
    ["GH", "Ghana", "233"], ["ZA", "South Africa", "27"], ["ZW", "Zimbabwe", "263"], ["LK", "Sri Lanka", "94"], ["NP", "Nepal", "977"], ["MY", "Malaysia", "60"],
    ["SG", "Singapore", "65"], ["QA", "Qatar", "974"], ["OM", "Oman", "968"], ["KW", "Kuwait", "965"], ["JO", "Jordan", "962"], ["US", "United States", "1"], ["CA", "Canada", "1"]];
  const PROFS = [["Dentistry", "aa-p-dent"], ["Dietetics", "aa-p-diet"], ["Medicine", "aa-p-med"], ["Nursing", "aa-p-nurse"], ["Occupational Therapy", "aa-p-ot"], ["Optometry", "aa-p-opt"],
    ["Pharmacy", "aa-p-pharm"], ["Physiotherapy", "aa-p-physio"], ["Podiatry", "aa-p-pod"], ["Radiography", "aa-p-radio"], ["Speech Pathology", "aa-p-speech"], ["Veterinary Science", "aa-p-vet"]];
  const TARGETS = ["UK", "Ireland", "Australia", "New Zealand", "USA", "Canada", "Singapore", "Other"];
  const SLIDES = [
    ["layers", "All four sub-tests in one place", "Practise Listening, Reading, Writing and Speaking, then sit full mocks under real exam timing."],
    ["spark", "Feedback that shows what to fix", "AI feedback on your Writing and Speaking, plus expert tutor reviews when you want a closer look."],
    ["users", "Learn with Dr Ahmed Hesham", "Live classes, video lessons and recall vocabulary, with progress tracking towards Grade B in every sub-test."]
  ];
  // icon, label, x, y (px from the brand centre), parallax depth, bob period, bob delay, bob tilt
  const BADGES = [["head", "Listening", -128, -36, 14, "5.6s", "-1s", "5deg"], ["book", "Reading", 122, -46, 22, "6.4s", "-3s", "-4deg"],
    ["pen", "Writing", -112, 46, 18, "7s", "-2s", "-5deg"], ["mic", "Speaking", 128, 34, 26, "5.9s", "-4s", "4deg"]];
  const SOC = [
    // official brand marks keep their own colours (logos are the one place literal colours are allowed)
    ["Google", '<svg viewBox="0 0 24 24" aria-hidden="true"><path fill="#4285F4" d="M23.5 12.27c0-.85-.08-1.67-.22-2.45H12v4.64h6.45a5.5 5.5 0 0 1-2.39 3.61v3h3.87c2.26-2.09 3.57-5.17 3.57-8.8z"/><path fill="#34A853" d="M12 24c3.24 0 5.96-1.07 7.95-2.9l-3.87-3c-1.08.72-2.45 1.15-4.08 1.15-3.13 0-5.79-2.12-6.74-4.97H1.27v3.1A12 12 0 0 0 12 24z"/><path fill="#FBBC05" d="M5.26 14.28a7.2 7.2 0 0 1 0-4.56v-3.1H1.27a12 12 0 0 0 0 10.76l3.99-3.1z"/><path fill="#EA4335" d="M12 4.77c1.76 0 3.35.61 4.6 1.8l3.43-3.43A11.97 11.97 0 0 0 12 0 12 12 0 0 0 1.27 6.62l3.99 3.1C6.21 6.89 8.87 4.77 12 4.77z"/></svg>'],
    ["Facebook", '<svg viewBox="0 0 24 24" aria-hidden="true"><path fill="#1877F2" d="M24 12a12 12 0 1 0-13.88 11.85v-8.38H7.08V12h3.04V9.36c0-3 1.8-4.67 4.54-4.67 1.31 0 2.68.23 2.68.23v2.95h-1.51c-1.49 0-1.95.92-1.95 1.87V12h3.32l-.53 3.47h-2.79v8.38A12 12 0 0 0 24 12z"/><path fill="#fff" d="M16.67 15.47 17.2 12h-3.32V9.74c0-.95.46-1.87 1.95-1.87h1.51V4.92s-1.37-.23-2.68-.23c-2.74 0-4.54 1.66-4.54 4.67V12H7.08v3.47h3.04v8.38a12.1 12.1 0 0 0 3.76 0v-8.38z"/></svg>'],
    ["LinkedIn", '<svg viewBox="0 0 24 24" aria-hidden="true"><rect width="24" height="24" rx="4.5" fill="#0A66C2"/><path fill="#fff" d="M7.1 9.4H4.6V19h2.5V9.4zM5.85 5a1.45 1.45 0 1 0 0 2.9 1.45 1.45 0 0 0 0-2.9zM19.4 13.9c0-2.75-1.45-4.7-3.95-4.7-1.25 0-2.15.65-2.55 1.35V9.4h-2.4V19H13v-4.8c0-1.3.45-2.45 1.85-2.45s1.75 1.25 1.75 2.55V19h2.8v-5.1z"/></svg>']
  ];
  const socialRow = (label) => '<div class="aa-social" role="group" aria-label="' + label + '">' +
    SOC.map(([n, svg]) => '<button class="aa-soc" type="button" data-aa-net data-aa-soc="aa-' + n.toLowerCase() + '" aria-label="Continue with ' + n + '">' + svg + '<span class="aa-spin" aria-hidden="true"></span><span>' + n + "</span></button>").join("") + "</div>";
  const CHIPS = [["Welcome", "welcome"], ["Log in", "login"], ["Sign up", "signup1"], ["Verify", "verify"], ["Forgot", "forgot"], ["2-step", "mfa"], ["Quick unlock", "quick"]];
  const DEMO_EMAIL = "amira.k@example.com";
  // Aurora monitor: P-QRS-T beats every 220px with the middle QRS on the lockup's centre line, baseline y = 40 (R peak 16px, S dip 7px).
  // Drawn from -1100 to 1100 around the centre (a nested <svg x="50%">), wide enough for the slim header's 2x unscaled width.
  let MON = "M-1100 40";
  for (let c = -880; c <= 880; c += 220)
    MON += "H" + (c - 64) + "Q" + (c - 52) + " 30 " + (c - 40) + " 40H" + (c - 12) + "L" + (c - 7) + " 44L" + c + " 24L" + (c + 6) + " 47L" + (c + 11) + " 40H" + (c + 30) + "Q" + (c + 50) + " 28 " + (c + 70) + " 40";
  MON += "H1100";
  const monLayer = (k) => '<div class="aa-mon-l aa-mon-' + k + '"><svg width="100%" height="64" focusable="false"><svg x="50%" overflow="visible"><path d="' + MON + '"/></svg></svg></div>';
  // Sheet accent (viewBox 360 x 18, baseline y = 11): a normal beat, a gentle irregular wobble for errors, and a check for success.
  const ECG_BEAT = "M0 11H114Q126 5 138 11H162L167 13L176 1L185 16L190 11H208Q226 3 244 11H360";
  const ECG_WOB = "M0 11H102Q109 7 116 11L122 9L128 14L134 11H152L158 13L165 4L172 15L177 11L183 7L189 14L194 11H210Q218 7 226 11L232 9L238 13L244 11H360";
  const ECG_OK = "M0 11H164L174 16L192 1";

  /* ---------- markup helpers ---------- */
  function head(step, title, sub, icon, center, ping) {
    return '<div class="aa-head' + (center ? " aa-c" : "") + '">' +
      (icon ? '<span class="aa-ht' + (ping ? " aa-ping" : "") + '" aria-hidden="true">' + I(icon, 26) + "</span>" : "") +
      '<h2 class="aa-h" id="aa-h-' + step + '" tabindex="-1">' + title + "</h2>" + (sub ? '<p class="aa-sub">' + sub + "</p>" : "") + "</div>";
  }
  // o.fl: floating label. It follows the input inside .aa-flw so "input:focus + label" and :placeholder-shown can float it,
  // and it starts after the leading icon or the code picker. Floating inputs need a placeholder (" " when there is no hint).
  function field(id, label, input, o) {
    o = o || {};
    const lbl = '<label for="' + id + '">' + label + "</label>";
    return '<div class="field aa-field">' + (o.fl ? "" : lbl) +
      '<div class="input aa-input' + (o.fl ? " aa-fl" : "") + '">' + (o.lead ? '<span class="aa-lead" aria-hidden="true">' + I(o.lead, 18) + "</span>" : "") + (o.pre || "") +
        (o.fl ? '<span class="aa-flw">' + input + lbl + "</span>" : input) + (o.post || "") + "</div>" +
      '<p class="aa-err" id="' + id + '-err"></p>' + (o.after || "") + "</div>";
  }
  const emailField = (id) => field(id, "Email", '<input id="' + id + '" type="email" autocomplete="email" inputmode="email" autocapitalize="off" spellcheck="false" placeholder="you@example.com">', { lead: "aa-mail", fl: true });
  function pwField(id, label, ac, desc, after) {
    return field(id, label, '<input id="' + id + '" type="password" autocomplete="' + ac + '" autocapitalize="off" spellcheck="false" placeholder=" "' + (desc ? ' data-aa-desc="' + desc + '" aria-describedby="' + desc + '"' : "") + ">",
      { lead: "aa-lock", post: '<button type="button" class="aa-peek" aria-label="Show password" aria-pressed="false" aria-controls="' + id + '">' + I("eye", 20) + "</button>", after: after, fl: true });
  }
  function sw(id, label, on) {
    return '<div class="aa-swrow"><button type="button" class="aa-sw" role="switch" id="' + id + '" aria-checked="' + !!on + '" aria-labelledby="' + id + '-l"><span class="aa-trk"><span class="aa-thumb"></span></span></button>' +
      '<label for="' + id + '" id="' + id + '-l">' + label + "</label></div>";
  }
  function goBtn(id, label, net, icon) {
    return '<button class="btn primary block aa-big aa-go" type="submit" id="' + id + '"' + (net ? " data-aa-net" : "") + '><span class="aa-lbl">' + label + (icon ? I(icon, 18) : "") + "</span>" +
      '<span class="aa-spin" aria-hidden="true"></span><span class="aa-ok" aria-hidden="true">' + I("check") + "</span></button>";
  }
  function otp(id, label) {
    let boxes = "";
    for (let i = 0; i < 6; i++) boxes += '<input id="' + id + "-" + i + '" type="text" inputmode="numeric" pattern="[0-9]*" autocomplete="' + (i ? "off" : "one-time-code") + '"' + (i ? ' aria-label="Digit ' + (i + 1) + ' of 6"' : "") + ">";
    return '<div class="field aa-field"><label for="' + id + '-0">' + label + '</label><div class="aa-otp" id="' + id + '" role="group" aria-label="' + label + ', 6 digits">' + boxes + "</div>" +
      '<p class="aa-err" id="' + id + '-err"></p></div>';
  }
  function meter(p) {
    const REQ = ["8+ characters", "Upper &amp; lower case", "A number", "A symbol"];
    return '<div class="aa-meterbox"><div class="aa-meter" id="aa-' + p + '-meter" aria-hidden="true"><i></i><i></i><i></i><i></i></div>' +
      '<p class="aa-mrow" id="aa-' + p + '-mrow"><span>Strength</span><span class="aa-mlbl">Not set yet</span></p>' +
      '<ul class="aa-reqs" id="aa-' + p + '-reqs" aria-label="Your password needs">' +
      REQ.map((t) => '<li><span class="aa-rq" aria-hidden="true">' + I("check") + "</span><span>" + t + '</span><span class="aa-sr"> (not yet)</span></li>').join("") + "</ul></div>";
  }
  const pane = (step, inner, attrs) => '<section class="aa-pane" id="aa-pane-' + step + '" ' + (attrs || 'aria-labelledby="aa-h-' + step + '"') + " hidden>" + inner + "</section>";
  const bigOk = '<div class="aa-bigok" aria-hidden="true">' + I("check") + "</div>";
  const ccPicker = '<span class="aa-cc"><label class="aa-sr" for="aa-su-cc">Country code</label><span id="aa-ccv" aria-hidden="true">' + flag("GB") + " +44</span>" + I("aa-chev", 14) +
    '<select id="aa-su-cc" autocomplete="tel-country-code">' + CC.map((c) => '<option value="' + c[0] + '"' + (c[0] === "GB" ? " selected" : "") + ">" + flag(c[0]) + " " + c[1] + " (+" + c[2] + ")</option>").join("") + "</select></span>";

  /* ---------- markup ---------- */
  const PANES =
    pane("welcome",
      head("welcome", "Your OET prep starts here", "Practise, get feedback and track your way to Grade B in every sub-test.") +
      '<button class="btn primary block aa-big" type="button" data-aa-to="aa-signup1">Create free account</button>' +
      '<button class="btn ghost block aa-big" type="button" data-aa-to="aa-login">I already have an account</button>' +
      '<div class="aa-or">or continue with</div>' + socialRow("Sign up or log in with another account")) +
    pane("login",
      head("login", "Welcome back", "Log in to pick up where you left off.") +
      '<form class="aa-form" id="aa-f-login" novalidate>' + emailField("aa-li-email") + pwField("aa-li-pass", "Password", "current-password") +
        '<div class="aa-row2">' + sw("aa-li-rem", "Remember me", false) + '<button class="aa-link" type="button" data-aa-to="aa-forgot">Forgot password?</button></div>' +
        goBtn("aa-li-go", "Log in", true) + "</form>" +
      '<div class="aa-or">or</div>' + socialRow("Log in with another account"),
      'role="tabpanel" aria-labelledby="aa-tab-login"') +
    pane("locked",
      head("locked", "Too many attempts", "To keep your account safe, logging in is paused for 30 seconds.", "aa-lock", true) +
      '<div class="aa-ringwrap" role="timer" aria-label="Time until you can try again"><svg viewBox="0 0 120 120" aria-hidden="true"><circle class="aa-rtrk" cx="60" cy="60" r="52"/><circle class="aa-rval" id="aa-lk-ring" cx="60" cy="60" r="52"/></svg>' +
        '<div class="aa-rlbl"><b class="tnum" id="aa-lk-n">30</b><span>seconds</span></div></div>' +
      '<button class="btn primary block aa-big" type="button" id="aa-lk-retry" disabled>Try again</button>' +
      '<button class="aa-link aa-mid" type="button" data-aa-to="aa-forgot">Reset password instead</button>') +
    pane("mfa",
      head("mfa", "Two-step verification", 'For extra security, confirm it\'s you. Signing in as <b class="aa-em"></b>.', "aa-shield") +
      '<form class="aa-form" id="aa-f-mfa" novalidate>' +
        '<div id="aa-mfa-app">' + otp("aa-mfa-otp", "Code from your authenticator app") + "</div>" +
        '<div id="aa-mfa-rec" hidden>' + field("aa-mfa-rc", "Recovery code", '<input id="aa-mfa-rc" type="text" autocomplete="off" autocapitalize="characters" spellcheck="false" placeholder="e.g. 7KQ2-M9XD" data-aa-desc="aa-mfa-rc-hint" aria-describedby="aa-mfa-rc-hint">',
          { lead: "aa-key", fl: true, after: '<p class="aa-hint" id="aa-mfa-rc-hint">You saved these when you turned on two-step verification. Each one works once.</p>' }) + "</div>" +
        goBtn("aa-mfa-go", "Verify", true) + "</form>" +
      '<button class="aa-link aa-mid" type="button" id="aa-mfa-swap">Use a recovery code</button>') +
    pane("signup1",
      head("signup1", "About you", "Tell us who you are so your tutors know who they're helping.") +
      '<form class="aa-form" id="aa-f-su1" novalidate>' +
        '<div class="aa-2col">' + field("aa-su-first", "First name", '<input id="aa-su-first" type="text" autocomplete="given-name" autocapitalize="words" spellcheck="false" placeholder=" ">', { fl: true }) +
          field("aa-su-last", "Last name", '<input id="aa-su-last" type="text" autocomplete="family-name" autocapitalize="words" spellcheck="false" placeholder=" ">', { fl: true }) + "</div>" +
        emailField("aa-su-email") +
        field("aa-su-tel", 'Mobile number <span class="aa-opt">(optional)</span>', '<input id="aa-su-tel" type="tel" autocomplete="tel" inputmode="tel" placeholder="7700 900123">', { pre: ccPicker, fl: true }) +
        goBtn("aa-su1-go", "Continue", false, "right") + "</form>",
      'role="tabpanel" aria-labelledby="aa-tab-signup"') +
    pane("signup2",
      head("signup2", "Your exam", "We'll shape your practice around your profession and where you plan to work.") +
      '<form class="aa-form" id="aa-f-su2" novalidate>' +
        '<fieldset class="aa-fs" id="aa-su-prof" role="radiogroup" aria-labelledby="aa-su-prof-l"><legend id="aa-su-prof-l">Your profession</legend><div class="aa-tiles">' +
          PROFS.map(([n, ic], i) => '<div class="aa-tile"><input type="radio" name="aa-prof" id="aa-pr-' + i + '" value="' + n + '"><label for="aa-pr-' + i + '"><span class="aa-ti" aria-hidden="true">' + I(ic, 22) + "</span>" + n +
            '<span class="aa-tck" aria-hidden="true">' + I("check") + "</span></label></div>").join("") +
        '</div><p class="aa-err" id="aa-su-prof-err"></p></fieldset>' +
        '<fieldset class="aa-fs" id="aa-su-ctry" role="radiogroup" aria-labelledby="aa-su-ctry-l"><legend id="aa-su-ctry-l">Where do you plan to work?</legend><div class="aa-chips">' +
          TARGETS.map((t, i) => '<div class="aa-cchip"><input type="radio" name="aa-ctry" id="aa-ct-' + i + '" value="' + t + '"><label for="aa-ct-' + i + '">' + I("check") + t + "</label></div>").join("") +
        '</div><p class="aa-err" id="aa-su-ctry-err"></p></fieldset>' +
        field("aa-su-date", 'Exam date <span class="aa-opt">(optional)</span>', '<input id="aa-su-date" type="date" data-aa-desc="aa-su-date-hint" aria-describedby="aa-su-date-hint">',
          { after: '<p class="aa-hint" id="aa-su-date-hint">Not booked yet? Leave it blank and add it later.</p>' }) +
        goBtn("aa-su2-go", "Continue", false, "right") + "</form>") +
    pane("signup3",
      head("signup3", "Secure your account", "Pick a password you don't use anywhere else.") +
      '<form class="aa-form" id="aa-f-su3" novalidate>' +
        pwField("aa-su-pass", "Password", "new-password", "aa-su-mrow aa-su-reqs", meter("su")) +
        pwField("aa-su-pass2", "Confirm password", "new-password") +
        // real links: buttons are labelable, so they are not allowed inside the switch's <label>
        '<div class="aa-field">' + sw("aa-su-terms", 'I agree to the <a class="aa-inl" href="#" data-aa-doc="aa-terms">Terms of Use</a> and <a class="aa-inl" href="#" data-aa-doc="aa-privacy">Privacy Policy</a>', false) +
          '<p class="aa-err" id="aa-su-terms-err"></p></div>' +
        sw("aa-su-news", "Email me study tips and course news", false) +
        goBtn("aa-su3-go", "Create account", true) + "</form>") +
    pane("created",
      bigOk + head("created", "Account created", '<span id="aa-cr-sub"></span>', null, true) +
      '<button class="btn primary block aa-big" type="button" data-aa-to="aa-verify">Verify my email</button>') +
    pane("verify",
      head("verify", "Verify your email", 'Enter the 6-digit code we sent to <b class="aa-em"></b>.', "aa-mail") +
      '<form class="aa-form" id="aa-f-ver" novalidate>' + otp("aa-ver-otp", "6-digit code") + goBtn("aa-ver-go", "Verify email", true) + "</form>" +
      '<p class="aa-resend"><button class="aa-link" type="button" id="aa-ver-resend">Resend code</button><button class="aa-link" type="button" data-aa-to="aa-signup1" data-aa-focus="aa-su-email">Change email</button></p>') +
    pane("forgot",
      head("forgot", "Reset your password", "Enter the email you use for OET with Dr Ahmed Hesham and we'll send you a 6-digit code.", "aa-key") +
      '<form class="aa-form" id="aa-f-fg" novalidate>' + emailField("aa-fg-email") + goBtn("aa-fg-go", "Send code", true) + "</form>") +
    pane("forgotcheck",
      head("forgotcheck", "Check your email", 'We sent a 6-digit code to <b class="aa-em"></b>. It can take a minute to arrive, so check your spam folder too.', "aa-mail", true, true) +
      '<button class="btn primary block aa-big" type="button" data-aa-to="aa-forgotcode">Enter the code</button>') +
    pane("forgotcode",
      head("forgotcode", "Enter your code", 'Type the 6 digits from the email we sent to <b class="aa-em"></b>.', "aa-mail") +
      '<form class="aa-form" id="aa-f-fc" novalidate>' + otp("aa-fc-otp", "6-digit code") + goBtn("aa-fc-go", "Continue", true) + "</form>" +
      '<p class="aa-resend"><button class="aa-link" type="button" id="aa-fc-resend">Resend code</button></p>') +
    pane("forgotnew",
      head("forgotnew", "Create a new password", "You'll use it the next time you log in.", "aa-lock") +
      '<form class="aa-form" id="aa-f-fn" novalidate>' + pwField("aa-fn-pass", "New password", "new-password", "aa-fn-mrow aa-fn-reqs", meter("fn")) +
        pwField("aa-fn-pass2", "Confirm new password", "new-password") + goBtn("aa-fn-go", "Update password", true) + "</form>") +
    pane("forgotdone",
      bigOk + head("forgotdone", "Password updated", "You can now log in with your new password.", null, true) +
      '<button class="btn primary block aa-big" type="button" id="aa-fd-back">Back to log in</button>') +
    pane("quick",
      '<div class="aa-av" aria-hidden="true">AK</div>' + head("quick", "Welcome back, Amira", DEMO_EMAIL, null, true) +
      '<div class="aa-scanwrap" aria-hidden="true"><div class="aa-scan" id="aa-scan"><span class="aa-fp">' + I("aa-finger", 60) + '</span><span class="aa-ok3">' + I("check", 52) + '</span><i class="aa-scanline"></i></div></div>' +
      '<button class="btn primary block aa-big aa-go" type="button" id="aa-qu-go"><span class="aa-lbl">' + I("aa-finger", 18) + "Unlock</span>" +
        '<span class="aa-spin" aria-hidden="true"></span><span class="aa-ok" aria-hidden="true">' + I("check") + "</span></button>" +
      '<div class="aa-qlinks"><button class="aa-link" type="button" id="aa-qu-pw">Use password instead</button></div>');

  const HTML =
    '<div class="aa-root" data-aa-mode="aa-welcome">' +
      '<div class="aa-sky" aria-hidden="true"><div class="aa-blobs"><i class="aa-blob aa-b1"></i><i class="aa-blob aa-b2"></i><i class="aa-blob aa-b3"></i><i class="aa-blob aa-b4"></i>' +
        '<i class="aa-rib"></i><i class="aa-rib aa-rib2"></i></div><i class="aa-stars"></i>' +
        '<div class="aa-mon">' + monLayer("base") + monLayer("hot") + monLayer("head") + "</div>" +
        '<i class="aa-flash"></i></div>' +
      '<div class="aa-cluster" id="aa-cluster">' +
        '<h1 class="aa-brand" aria-label="OET with Dr Ahmed Hesham"><span class="aa-oet" aria-hidden="true"><span style="--aa-i:0">O</span><span style="--aa-i:1">E</span><span style="--aa-i:2">T</span></span>' +
          '<span class="aa-with" aria-hidden="true">with Dr Ahmed Hesham</span></h1>' +
        BADGES.map((b, i) => '<div class="aa-badge" aria-hidden="true" style="--aa-bx:' + b[2] + "px;--aa-by:" + b[3] + 'px"><div class="aa-par" style="--aa-d:' + b[4] + '">' +
          '<div class="aa-bob" style="--aa-t:' + b[5] + ";--aa-dl:" + b[6] + ";--aa-r:" + b[7] + '"><div class="aa-glass" style="--aa-i:' + i + '">' + I(b[0], 22) + "<span>" + b[1] + "</span></div></div></div></div>").join("") +
      "</div>" +
      '<div class="aa-hello" aria-hidden="true"><b id="aa-hello-t">You\'re in</b><span>Opening your Home</span></div>' +
      '<section class="aa-car" id="aa-car" aria-roledescription="carousel" aria-label="What you get">' +
        '<div class="aa-car-vp"><div class="aa-car-drag" id="aa-drag"><div class="aa-track" id="aa-track" aria-live="off">' +
          SLIDES.map((s, i) => '<div class="aa-slide" role="group" aria-roledescription="slide" aria-label="' + (i + 1) + ' of 3"><span class="aa-si" aria-hidden="true">' + I(s[0], 22) + "</span><h3>" + s[1] + "</h3><p>" + s[2] + "</p></div>").join("") +
        "</div></div></div>" +
        '<div class="aa-dots">' + SLIDES.map((s, i) => '<button class="aa-dot" type="button" aria-label="Show slide ' + (i + 1) + ' of 3" aria-current="' + (i === 0) + '"><i></i></button>').join("") +
          '<button class="aa-carplay" type="button" id="aa-carplay" aria-label="Pause slides">' + I("aa-pause", 18) + "</button></div>" +
      "</section>" +
      '<div class="aa-sheet" id="aa-sheet">' +
        '<button class="aa-grab" type="button" id="aa-grab" aria-label="Expand the form" aria-expanded="false"></button>' +
        '<ol class="aa-steps" id="aa-steps" aria-label="Create account progress">' +
          ["About you", "Your exam", "Secure your account"].map((t, i) => '<li class="aa-st"><span class="aa-node" aria-hidden="true"><span class="aa-num">' + (i + 1) + "</span>" + I("check") + "</span>" +
            '<span class="aa-stt">' + t + '</span><span class="aa-sr aa-sts"></span></li>').join("") + "</ol>" +
        '<div class="aa-scroll" id="aa-scroll"><div class="aa-col">' +
          '<svg class="aa-ecg" id="aa-ecg" data-aa-ecg="aa-off" viewBox="0 0 360 18" aria-hidden="true" focusable="false"><path class="aa-e-base" d="M0 11H360"/>' +
            '<path class="aa-e-beat" pathLength="1" d="' + ECG_BEAT + '"/><path class="aa-e-wob" pathLength="1" d="' + ECG_WOB + '"/><path class="aa-e-ok" pathLength="1" d="' + ECG_OK + '"/></svg>' +
          '<div class="aa-off" id="aa-off"><span class="aa-offi" aria-hidden="true">' + I("aa-wifioff", 20) + '</span><p id="aa-off-t"><b>You\'re offline.</b> Logging in and sending codes need a connection, so those buttons are paused. What you\'ve typed stays here.</p></div>' +
          '<div class="aa-bar" id="aa-bar" hidden><button class="aa-back" type="button" id="aa-back" aria-label="Back">' + I("left") + "</button>" +
            '<div class="seg aa-tabs" role="tablist" aria-label="Log in or create an account" id="aa-tabs"><span class="knob"></span>' +
              '<button type="button" role="tab" id="aa-tab-login" aria-selected="true" aria-controls="aa-pane-login" tabindex="0">Log in</button>' +
              '<button type="button" role="tab" id="aa-tab-signup" aria-selected="false" aria-controls="aa-pane-signup1" tabindex="-1">Create account</button></div></div>' +
          '<div class="aa-stage" id="aa-stage">' + PANES + "</div>" +
        "</div></div>" +
      "</div>" +
      '<button class="aa-pbtn" type="button" id="aa-pbtn" aria-expanded="false" aria-controls="aa-pop">' + I("sliders", 16) + "Prototype</button>" +
      '<div class="aa-pop" id="aa-pop" role="dialog" aria-labelledby="aa-pop-h" hidden>' +
        '<p class="aa-pop-h" id="aa-pop-h">Prototype: nothing is sent.</p>' +
        '<div><span class="aa-pop-l" id="aa-pop-l">Jump to a step</span><div class="aa-pchips" role="group" aria-labelledby="aa-pop-l">' +
          CHIPS.map((c) => '<button class="aa-pchip" type="button" data-aa-to="aa-' + c[1] + '" aria-pressed="false">' + c[0] + "</button>").join("") + "</div></div>" +
        '<ul class="aa-hints"><li>Password <b>wrong</b> shows the error; three tries pauses log in for 30 seconds.</li><li>An email containing <b>mfa</b> asks for a 2-step code.</li><li>Code <b>000000</b> is always rejected.</li></ul>' +
        sw("aa-p-off", "Simulate offline", false) +
      "</div>" +
      '<p class="aa-sr" id="aa-live" role="status" aria-live="polite"></p><p class="aa-sr" id="aa-alert" role="alert"></p>' +
    "</div>";

  const NOTES = ["Sign-in A: Aurora sheet", [
    "A slowly flowing violet aurora carries the brand and four floating sub-test badges that drift with your pointer or the phone's tilt; the form rides up in a native-style bottom sheet you can drag taller.",
    "Welcome carousel: swipe, tap a dot or let it play. Any touch pauses it, and there is a pause button.",
    "Create account is three short steps (About you, Your exam, Secure your account). The aurora shrinks into a step header so the form gets the room.",
    "Errors appear only after you press the button, sit under the field and are read out. Code boxes take paste, autofill and the number pad.",
    "Heartbeat line: a faint ECG trace sweeps across the aurora under the logo like a patient monitor. A violet ECG at the top of the sheet redraws on every step, turns into a check mark on success and gives a brief irregular wobble on a wrong password or code, never a flatline. Text fields use floating labels that sit inside the field and rise to the top edge on focus or once filled, with a soft violet focus glow. With reduced motion the trace is still and fully drawn.",
    "On success the sheet drops away and the aurora fills the screen before Home.",
    "Prototype menu (top right on phones): jump to any step, simulate offline, and try password \"wrong\", an email with \"mfa\" or code 000000.",
    "Desktop: the aurora becomes a story panel on the left, with the form on the right."
  ], "Fixes: plain sign-in card, keyboard-unreachable Sign Up tab, early 'required' errors, full-page reload when switching Log in/Sign up, duplicate 'Back to sign in' links"];

  const sec = OET.registerScreen({ name: NAME, mode: "bare", title: "Sign in", html: HTML, enter: enter, notes: NOTES });
  const root = $(".aa-root", sec);
  if (!root) return;
  // focusing a field must scroll only the form (#aa-scroll), never shift the whole aurora + sheet (browsers without overflow:clip)
  root.addEventListener("scroll", () => { if (root.scrollTop || root.scrollLeft) { root.scrollTop = 0; root.scrollLeft = 0; } });

  /* ---------- refs and state ---------- */
  const q = (id) => document.getElementById(id);
  const sheet = q("aa-sheet"), scroll = q("aa-scroll"), bar = q("aa-bar"), backBtn = q("aa-back"), tabs = q("aa-tabs"), grab = q("aa-grab"), cluster = q("aa-cluster");
  const tabBtns = $$('[role="tab"]', tabs), stepLis = $$(".aa-st", q("aa-steps"));
  const car = q("aa-car"), track = q("aa-track"), slides = $$(".aa-slide", track), dots = $$(".aa-dot", car), playBtn = q("aa-carplay");
  const pbtn = q("aa-pbtn"), pop = q("aa-pop"), live = q("aa-live"), alertEl = q("aa-alert");
  const ccSel = q("aa-su-cc"), ccVis = q("aa-ccv"), tel = q("aa-su-tel"), ecg = q("aa-ecg");

  /* ---------- native-app focus: the screen never shifts; only the form scrolls the field into view ---------- */
  function keepFieldVisible(el) {
    const sr = scroll.getBoundingClientRect(), r = el.getBoundingClientRect();
    if (!sr.height) return;
    if (r.bottom > sr.bottom - 16) scroll.scrollTop += r.bottom - sr.bottom + 28;
    else if (r.top < sr.top + 16) scroll.scrollTop -= sr.top - r.top + 28;
  }
  root.addEventListener("focusin", (e) => {
    if (!e.target.matches || !e.target.matches("input, select, textarea")) return;
    requestAnimationFrame(() => {
      root.scrollTop = 0; root.scrollLeft = 0;
      if (OET.current() === NAME && OET.viewport.scrollTop) OET.viewport.scrollTop = 0;
      keepFieldVisible(e.target);
    });
  });
  // the sign-in screen exactly fills the app viewport, so the outer page never needs to move while it is showing
  OET.viewport.addEventListener("scroll", () => { if (OET.current() === NAME && OET.viewport.scrollTop) OET.viewport.scrollTop = 0; }, { passive: true });

  const STEPS = {
    welcome: { mode: "welcome" },
    login: { mode: "form", back: "welcome", tab: "login" },
    locked: { mode: "form" },
    mfa: { mode: "form", back: "login" },
    signup1: { mode: "slim", back: "welcome", tab: "signup", n: 1 },
    signup2: { mode: "slim", back: "signup1", n: 2 },
    signup3: { mode: "slim", back: "signup2", n: 3 },
    created: { mode: "form" },
    verify: { mode: "form" },
    forgot: { mode: "form", back: "login" },
    forgotcheck: { mode: "form", back: "forgot" },
    forgotcode: { mode: "form", back: "forgotcheck" },
    forgotnew: { mode: "form", back: "forgotcode" },
    forgotdone: { mode: "form" },
    quick: { mode: "form" }
  };
  const ORDER = Object.keys(STEPS);
  const BACK_NAME = { welcome: "the start", login: "log in", signup1: "About you", signup2: "Your exam", forgot: "Reset password", forgotcheck: "Check your email", forgotcode: "Enter your code" };
  const CHIP_OF = { locked: "login", signup2: "signup1", signup3: "signup1", created: "signup1", forgotcheck: "forgot", forgotcode: "forgot", forgotnew: "forgot", forgotdone: "forgot" };
  const S = { step: "welcome", x: false, attempts: 0, lockUntil: 0, lockSaid: false, resendUntil: 0, email: "", first: "", offline: false,
    slide: 0, stopped: false, hold: false, carMs: 0, mfaRec: false };
  let sess = 0, tick = 0, raf = 0, tx = 0, ty = 0, dragEnd = 0;

  /* ---------- small helpers ---------- */
  // Timers belong to one visit: they do nothing once the screen is left or re-entered.
  function later(fn, ms) { const s = sess; return setTimeout(() => { if (s === sess && OET.current() === NAME) fn(); }, ms); }
  const wait = (ms) => new Promise((res) => later(res, ms));
  function speak(el, msg) { if (OET.current() !== NAME) return; el.textContent = ""; later(() => { el.textContent = msg; }, 60); }
  const say = (msg) => speak(live, msg), shout = (msg) => speak(alertEl, msg);
  function shake(el) {
    if (R() || !el || !el.animate) return;
    el.animate([{ transform: "none" }, { transform: "translateX(-9px)" }, { transform: "translateX(8px)" }, { transform: "translateX(-5px)" }, { transform: "translateX(3px)" }, { transform: "none" }], { duration: 440, easing: "ease-out" });
  }
  // Sheet ECG: aa-idle redraws the beat, aa-ok crossfades it into a check, aa-err swaps in a short irregular wobble.
  // CSS transitions draw it, so reduced motion simply snaps to each finished state.
  function ecgSet(s) {
    if (s === "aa-idle" || ecg.dataset.aaEcg === s) { ecg.dataset.aaEcg = "aa-off"; ecg.getBoundingClientRect(); } // restart from empty
    ecg.dataset.aaEcg = s;
  }
  // a repeat error within 1s restarts the wobble, so the earlier timer must not cut it short
  let ecgT = 0;
  function ecgErr() { clearTimeout(ecgT); ecgSet("aa-err"); ecgT = later(() => { if (ecg.dataset.aaEcg === "aa-err") ecgSet("aa-idle"); }, 1000); }
  const clamp = (v) => Math.max(-1, Math.min(1, v));
  const isWide = () => root.clientWidth >= 900;
  const val = (id) => q(id).value.trim();
  const emailOf = () => S.email || DEMO_EMAIL;
  const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]{2,}$/;
  // the "mfa" demo keyword is dropped so the 2-step demo never greets "Welcome back, Mfa"
  function nameOf(email) { const n = (email || "").replace(/mfa/gi, "").split("@")[0].split(/[._\-+\d]/)[0]; return n.length > 1 ? n[0].toUpperCase() + n.slice(1).toLowerCase() : ""; }

  /* ---------- validation: errors only after the button is pressed, then they follow your typing ---------- */
  function setErr(el, msg) {
    const err = q(el.id + "-err"), box = el.closest(".input") || el;
    if (err) { err.innerHTML = msg ? I("aa-alert", 16) + "<span></span>" : ""; if (msg) err.lastChild.textContent = msg; }
    (el.classList.contains("aa-otp") ? $$("input", el) : [el]).forEach((t) => {
      if (msg) t.setAttribute("aria-invalid", "true"); else t.removeAttribute("aria-invalid");
      const ids = ((el.dataset.aaDesc || "") + (msg && err ? " " + err.id : "")).trim();
      if (ids) t.setAttribute("aria-describedby", ids); else t.removeAttribute("aria-describedby");
    });
    box.classList.toggle("aa-bad", !!msg);
  }
  const reqs = (pw) => [pw.length >= 8, /[a-z]/.test(pw) && /[A-Z]/.test(pw), /\d/.test(pw), /[^A-Za-z0-9]/.test(pw)];
  const listJoin = (a) => a.length < 2 ? a.join("") : a.slice(0, -1).join(", ") + " and " + a[a.length - 1];
  const emailMsg = (v) => !v ? "Enter your email address" : EMAIL_RE.test(v) ? "" : "Enter an email like name@example.com";
  function newPwMsg(pw) {
    if (!pw) return "Create a password";
    const r = reqs(pw), miss = ["at least 8 characters", "upper and lower case letters", "a number", "a symbol"].filter((t, i) => !r[i]);
    return miss.length ? "Your password needs " + listJoin(miss) : "";
  }
  const confirmMsg = (a, b) => !b ? "Type your password again" : a === b ? "" : "The passwords don't match";
  const radio = (name) => root.querySelector('input[name="' + name + '"]:checked');
  const otpVal = (g) => $$("input", g).map((b) => b.value).join("");
  const otpMsg = (g) => otpVal(g).length === 6 ? "" : "Enter all 6 digits";
  const on = (id) => q(id).getAttribute("aria-checked") === "true";
  const RULES = new Map([
    ["aa-f-login", () => [[q("aa-li-email"), emailMsg(val("aa-li-email"))], [q("aa-li-pass"), q("aa-li-pass").value ? "" : "Enter your password"]]],
    ["aa-f-su1", () => {
      const t = val("aa-su-tel").replace(/[\s()-]/g, "");
      return [[q("aa-su-first"), val("aa-su-first") ? "" : "Enter your first name"], [q("aa-su-last"), val("aa-su-last") ? "" : "Enter your last name"],
        [q("aa-su-email"), emailMsg(val("aa-su-email"))], [tel, !t || /^\d{6,14}$/.test(t) ? "" : "Enter a mobile number using digits only, or leave it blank"]];
    }],
    ["aa-f-su2", () => [[q("aa-su-prof"), radio("aa-prof") ? "" : "Choose your profession"], [q("aa-su-ctry"), radio("aa-ctry") ? "" : "Choose where you plan to work"]]],
    ["aa-f-su3", () => [[q("aa-su-pass"), newPwMsg(q("aa-su-pass").value)], [q("aa-su-pass2"), confirmMsg(q("aa-su-pass").value, q("aa-su-pass2").value)],
      [q("aa-su-terms"), on("aa-su-terms") ? "" : "Please agree to the Terms of Use and Privacy Policy to continue"]]],
    ["aa-f-fg", () => [[q("aa-fg-email"), emailMsg(val("aa-fg-email"))]]],
    ["aa-f-fn", () => [[q("aa-fn-pass"), newPwMsg(q("aa-fn-pass").value)], [q("aa-fn-pass2"), confirmMsg(q("aa-fn-pass").value, q("aa-fn-pass2").value)]]],
    ["aa-f-ver", () => [[q("aa-ver-otp"), otpMsg(q("aa-ver-otp"))]]],
    ["aa-f-fc", () => [[q("aa-fc-otp"), otpMsg(q("aa-fc-otp"))]]],
    ["aa-f-mfa", () => S.mfaRec
      ? [[q("aa-mfa-rc"), /^[A-Za-z0-9]{8}$/.test(val("aa-mfa-rc").replace(/[\s-]/g, "")) ? "" : "Enter a recovery code like 7KQ2-M9XD"]]
      : [[q("aa-mfa-otp"), otpMsg(q("aa-mfa-otp"))]]]
  ]);
  function check(form, loud) {
    let first = null; const msgs = [];
    RULES.get(form.id)().forEach(([el, msg]) => { setErr(el, msg); if (msg) { msgs.push(msg); if (!first) first = el; } });
    if (first && loud) {
      OET.cue("error");
      shake(first.closest(".field, .aa-field, .aa-fs") || first);
      const f = first.matches("input, button") ? first : first.querySelector("input");
      if (f) f.focus();
      shout(msgs.length === 1 ? msgs[0] : msgs.length + " things to fix. " + msgs.join(". ") + ".");
    }
    return !first;
  }
  function submitCheck(form) { form.dataset.aaTried = "aa-yes"; return check(form, true); }
  function revalidate(e) {
    const f = e.target.closest && e.target.closest("form");
    if (f && f.dataset.aaTried && RULES.has(f.id)) check(f, false);
  }
  root.addEventListener("input", revalidate);
  root.addEventListener("change", (e) => { if (e.target.type === "radio") OET.cue("select"); revalidate(e); });
  // floating labels: autofill can paint a value before :placeholder-shown updates, so its animation hook holds the label up until the field is emptied
  root.addEventListener("animationstart", (e) => {
    if (e.animationName === "aa-af") e.target.classList.add("aa-has");
    else if (e.animationName === "aa-afx" && !e.target.value) e.target.classList.remove("aa-has"); // autofill ended or was cancelled
  });
  // also on blur: a cancelled autofill preview fires no input event and would leave the label floating over an empty field
  const unhas = (e) => { if (e.target.classList && e.target.classList.contains("aa-has") && !e.target.value) e.target.classList.remove("aa-has"); };
  root.addEventListener("input", unhas); root.addEventListener("focusout", unhas);

  /* ---------- buttons: spinner, then check ---------- */
  const busy = (btn) => btn.classList.contains("aa-busy") || btn.classList.contains("aa-done");
  async function load(btn, ms) {
    btn.classList.add("aa-busy"); btn.setAttribute("aria-busy", "true"); btn.disabled = true;
    await wait(R() ? 250 : ms);
    btn.classList.remove("aa-busy"); btn.removeAttribute("aria-busy"); btn.disabled = false;
    paintNet();
  }
  // Signature exit: the sheet drops away, the aurora fills the screen, then Home.
  function win(btn, name, msg, title) {
    if (btn) { btn.classList.add("aa-done"); btn.disabled = true; }
    ecgSet("aa-ok");
    OET.cue("success");
    q("aa-hello-t").textContent = title || (name ? "Welcome back, " + name : "You're in");
    say(msg + " Opening your Home.");
    later(() => { closePop(false); setX(false); root.dataset.aaMode = "aa-done"; }, R() ? 0 : 420);
    later(() => OET.go("home"), R() ? 350 : 1750);
  }
  function cheer() {
    if (R()) return;
    $$(".aa-glass", cluster).forEach((g, i) => g.animate && g.animate([{ transform: "none" }, { transform: "translateY(-16px) scale(1.14) rotate(-8deg)" }, { transform: "none" }],
      { duration: 700, delay: i * 90, easing: "cubic-bezier(.34,1.56,.64,1)" }));
  }

  /* ---------- step machine ---------- */
  const paneOf = (step) => q("aa-pane-" + step);
  function show(step, o) {
    o = o || {};
    const cfg = STEPS[step];
    if (!cfg) return;
    const a = paneOf(S.step), b = paneOf(step);
    const dir = o.dir || (ORDER.indexOf(step) < ORDER.indexOf(S.step) ? -1 : 1);
    S.step = step;
    if (cfg.mode !== "form") setX(false);
    root.dataset.aaMode = "aa-" + cfg.mode;
    grab.disabled = cfg.mode === "slim";
    const tabsShown = !bar.hidden && !tabs.hidden;
    backBtn.hidden = !cfg.back; tabs.hidden = !cfg.tab; bar.hidden = !cfg.back && !cfg.tab;
    if (cfg.back) backBtn.setAttribute("aria-label", "Back to " + BACK_NAME[cfg.back]);
    if (cfg.tab) { setTab(cfg.tab); placeKnob(!tabsShown); }
    paintSteps(cfg.n || 0);
    paintChips();
    ecgSet(step === "created" || step === "forgotdone" ? "aa-ok" : "aa-idle");
    swap(a, b, dir, o.instant);
    b.classList.remove("aa-in"); void b.offsetWidth; b.classList.add("aa-in");
    scroll.scrollTop = 0;
    arrive(step, o);
    if (!o.noFocus) { const f = (o.focus && q(o.focus)) || q("aa-h-" + step); if (f) f.focus({ preventScroll: true }); }
  }
  function swap(a, b, dir, instant) {
    $$(".aa-pane", root).forEach((p) => { if (p !== a && p !== b) { p.hidden = true; p.classList.remove("aa-leaving"); } });
    if (b.getAnimations) b.getAnimations().forEach((x) => x.cancel());
    b.hidden = false; b.classList.remove("aa-leaving");
    if (!a || a === b) return;
    if (instant || R() || !a.animate) { a.hidden = true; return; }
    a.classList.add("aa-leaving");
    const out = a.animate([{ opacity: 1, transform: "none" }, { opacity: 0, transform: "translateX(" + (-26 * dir) + "px)" }], { duration: 170, easing: "ease-in", fill: "forwards" });
    out.onfinish = () => { out.cancel(); a.classList.remove("aa-leaving"); if (paneOf(S.step) !== a) a.hidden = true; };
    b.animate([{ opacity: 0, transform: "translateX(" + (30 * dir) + "px)" }, { opacity: 1, transform: "none" }], { duration: 480, delay: 70, easing: "cubic-bezier(.22,1,.36,1)", fill: "backwards" });
  }
  function arrive(step, o) {
    $$(".aa-em", root).forEach((b) => { b.textContent = emailOf(); });
    if (step === "welcome") { S.carMs = 0; restartFill(); }
    if (step === "locked") { S.lockSaid = false; paintLock(); }
    if (step === "mfa") { setRec(false); clearOtp(q("aa-mfa-otp")); }
    if (step === "verify" || step === "forgotcode") { clearOtp(q(step === "verify" ? "aa-ver-otp" : "aa-fc-otp")); S.resendUntil = Date.now() + 30000; paintResend(); }
    if (step === "forgot" && !val("aa-fg-email")) q("aa-fg-email").value = S.email || (EMAIL_RE.test(val("aa-li-email")) ? val("aa-li-email") : "");
    if (step === "created") {
      q("aa-cr-sub").textContent = "Welcome aboard, " + (S.first || "Amira") + ". One last step: confirm your email so your account stays secure.";
      later(() => { OET.cue("success"); OET.burst($(".aa-bigok", paneOf("created")), { particleCount: 110, spread: 100, startVelocity: 34 }); cheer(); }, R() ? 0 : 380);
    }
    if (step === "forgotdone") later(() => OET.cue("success"), R() ? 0 : 300);
    if (step === "quick") {
      q("aa-scan").classList.remove("aa-scanning", "aa-ok2");
      const g = q("aa-qu-go"); g.classList.remove("aa-busy", "aa-done"); g.removeAttribute("aria-busy"); g.disabled = false;
    }
    if (o && o.fill) q("aa-li-email").value = o.fill;
  }
  function paintSteps(n) {
    if (!n) return;
    stepLis.forEach((li, k) => {
      const done = k + 1 < n, cur = k + 1 === n;
      li.classList.toggle("aa-done", done); li.classList.toggle("aa-cur", cur);
      if (cur) li.setAttribute("aria-current", "step"); else li.removeAttribute("aria-current");
      $(".aa-sts", li).textContent = done ? ", done" : cur ? ", current step" : "";
    });
  }
  function paintChips() { const c = CHIP_OF[S.step] || S.step; $$(".aa-pchip", pop).forEach((b) => b.setAttribute("aria-pressed", String(b.dataset.aaTo === "aa-" + c))); }
  function setX(x) {
    S.x = !!x; root.classList.toggle("aa-x", S.x);
    grab.setAttribute("aria-expanded", String(S.x)); grab.setAttribute("aria-label", S.x ? "Shrink the form" : "Expand the form");
  }
  function prefillLogin() { if (!val("aa-li-email") && S.email) q("aa-li-email").value = S.email; }

  // anything with data-aa-to moves the flow (buttons, links, the prototype chips)
  root.addEventListener("click", (e) => {
    const t = e.target.closest("[data-aa-to]");
    if (!t) return;
    const to = t.dataset.aaTo.replace(/^aa-/, "");
    const fromPop = pop.contains(t);
    if (fromPop) closePop(false);
    OET.cue("tap");
    if (to === "login") prefillLogin();
    if (to === S.step) { const h = q("aa-h-" + to); if (h) h.focus(); return; }
    show(to, t.dataset.aaFocus ? { focus: t.dataset.aaFocus } : {});
  });
  backBtn.addEventListener("click", () => {
    const b = STEPS[S.step].back;
    if (!b) return;
    OET.cue("tap");
    if (b === "login") prefillLogin();
    show(b, { dir: -1 });
  });

  /* ---------- Log in / Create account tabs ---------- */
  function setTab(which) { tabBtns.forEach((t) => { const sel = t.id === "aa-tab-" + which; t.setAttribute("aria-selected", String(sel)); t.tabIndex = sel ? 0 : -1; }); }
  function placeKnob(instant) {
    const knob = $(".knob", tabs);
    requestAnimationFrame(() => {
      if (instant) knob.style.transition = "none";
      OET.moveKnob(tabs);
      if (instant) { void knob.offsetWidth; knob.style.transition = ""; }
    });
  }
  function pickTab(t) {
    const to = t.id === "aa-tab-login" ? "login" : "signup1";
    if (S.step === to) { t.focus(); return; }
    OET.cue("tap");
    if (to === "login") prefillLogin();
    show(to, { focus: t.id });
  }
  tabs.addEventListener("click", (e) => { const t = e.target.closest('[role="tab"]'); if (t) pickTab(t); });
  tabs.addEventListener("keydown", (e) => {
    const i = tabBtns.indexOf(document.activeElement);
    if (i < 0) return;
    const j = e.key === "ArrowRight" || e.key === "ArrowLeft" ? 1 - i : e.key === "Home" ? 0 : e.key === "End" ? 1 : -1;
    if (j < 0) return;
    e.preventDefault(); pickTab(tabBtns[j]);
  });

  /* ---------- sheet handle: tap or drag up to give the form more room ---------- */
  (function () {
    let y0 = null, dy = 0;
    grab.addEventListener("pointerdown", (e) => {
      if (grab.disabled || e.button > 0 || isWide()) return;
      y0 = e.clientY; dy = 0;
      try { grab.setPointerCapture(e.pointerId); } catch (err) { /* capture is optional */ }
      root.classList.add("aa-dragging");
    });
    grab.addEventListener("pointermove", (e) => {
      if (y0 == null) return;
      dy = e.clientY - y0;
      const d = dy > 0 ? dy * .5 : Math.max(dy, -260);
      sheet.style.transform = "translate3d(0, calc(var(--aa-top) + " + d.toFixed(1) + "px), 0)";
    });
    const end = () => {
      if (y0 == null) return;
      y0 = null; root.classList.remove("aa-dragging"); sheet.style.transform = "";
      if (Math.abs(dy) > 6) { dragEnd = performance.now(); if (dy < -50) setX(true); else if (dy > 50) setX(false); OET.cue("swipe"); }
    };
    grab.addEventListener("pointerup", end); grab.addEventListener("pointercancel", end);
    grab.addEventListener("click", () => { if (performance.now() - dragEnd < 400) return; OET.cue("tap"); setX(!S.x); });
  })();

  /* ---------- welcome carousel ---------- */
  function goSlide(i, quiet) {
    S.slide = (i + slides.length) % slides.length; S.carMs = 0;
    track.style.transform = "translate3d(" + (-100 * S.slide) + "%, 0, 0)";
    slides.forEach((s, k) => { const cur = k === S.slide; s.setAttribute("aria-hidden", String(!cur)); s.inert = !cur; });
    dots.forEach((d, k) => d.setAttribute("aria-current", String(k === S.slide)));
    if (!quiet) OET.cue("select");
  }
  // auto-advance stops for good on any interaction, and never runs with reduced motion
  function paintAuto() {
    const auto = !S.stopped && !R();
    root.classList.toggle("aa-auto", auto);
    playBtn.hidden = R();
    playBtn.setAttribute("aria-label", auto ? "Pause slides" : "Play slides");
    playBtn.innerHTML = I(auto ? "aa-pause" : "aa-play", 18);
    track.setAttribute("aria-live", auto ? "off" : "polite");
  }
  function restartFill() { if (!root.classList.contains("aa-auto")) return; root.classList.remove("aa-auto"); void root.offsetWidth; root.classList.add("aa-auto"); }
  function stopAuto() { if (!S.stopped) { S.stopped = true; paintAuto(); } }
  function setHold(h) { S.hold = h; root.classList.toggle("aa-hold", h); }
  dots.forEach((d, k) => d.addEventListener("click", () => { stopAuto(); goSlide(k); }));
  playBtn.addEventListener("click", () => { OET.cue("tap"); S.stopped = !S.stopped; S.carMs = 0; paintAuto(); restartFill(); });
  OET.swipeable(q("aa-drag"), { onLeft: () => { stopAuto(); goSlide(S.slide + 1, true); }, onRight: () => { stopAuto(); goSlide(S.slide - 1, true); } });
  car.addEventListener("pointerdown", (e) => { if (!e.target.closest("#aa-carplay")) stopAuto(); });
  car.addEventListener("pointerenter", (e) => { if (e.pointerType === "mouse") setHold(true); });
  car.addEventListener("pointerleave", () => { if (!car.contains(document.activeElement)) setHold(false); });
  car.addEventListener("focusin", () => setHold(true));
  car.addEventListener("focusout", (e) => { if (!car.contains(e.relatedTarget)) setHold(false); });
  car.addEventListener("keydown", (e) => {
    if (e.key !== "ArrowRight" && e.key !== "ArrowLeft") return;
    e.preventDefault(); stopAuto(); goSlide(S.slide + (e.key === "ArrowRight" ? 1 : -1));
    if (dots.indexOf(document.activeElement) >= 0) dots[S.slide].focus();
  });
  function carVisible() { const m = root.dataset.aaMode; return isWide() ? m !== "aa-done" : m === "aa-welcome" && !S.x; }

  /* ---------- the one ticker: carousel, lock-out countdown, resend countdown ---------- */
  function onTick() {
    if (OET.current() !== NAME) { stop(); return; }
    if (!R() && root.classList.contains("aa-auto") && !S.hold && !document.hidden && carVisible()) { S.carMs += 250; if (S.carMs >= 6000) goSlide(S.slide + 1, true); }
    if (S.step === "locked") paintLock();
    if (S.step === "verify" || S.step === "forgotcode") paintResend();
  }
  const RING_C = 2 * Math.PI * 52;
  function paintLock() {
    const left = Math.max(0, Math.ceil((S.lockUntil - Date.now()) / 1000));
    q("aa-lk-n").textContent = left;
    const ring = q("aa-lk-ring"); ring.style.strokeDasharray = RING_C; ring.style.strokeDashoffset = RING_C * (1 - left / 30);
    q("aa-lk-retry").disabled = left > 0;
    if (!left && !S.lockSaid) { S.lockSaid = true; OET.cue("chime"); say("You can try logging in again."); }
  }
  function paintResend() {
    const btn = q(S.step === "verify" ? "aa-ver-resend" : "aa-fc-resend"), left = Math.max(0, Math.ceil((S.resendUntil - Date.now()) / 1000));
    btn.disabled = left > 0 || S.offline;
    btn.textContent = left > 0 ? "Resend code in 0:" + String(left).padStart(2, "0") : "Resend code";
  }
  ["aa-ver-resend", "aa-fc-resend"].forEach((id) => q(id).addEventListener("click", () => {
    S.resendUntil = Date.now() + 30000; paintResend();
    OET.cue("tap"); OET.toast("New code sent");
    say("We sent a new code to " + emailOf() + ".");
    q((id === "aa-ver-resend" ? "aa-ver-otp" : "aa-fc-otp") + "-0").focus();
  }));

  /* ---------- one-time code boxes ---------- */
  function paintOtp(g) { $$("input", g).forEach((b) => b.classList.toggle("aa-filled", !!b.value)); }
  function clearOtp(g) {
    $$("input", g).forEach((b) => { b.value = ""; });
    paintOtp(g); setErr(g, "");
    const f = g.closest("form"); if (f) delete f.dataset.aaTried;
  }
  $$(".aa-otp", root).forEach((g) => {
    const boxes = $$("input", g);
    const fill = (from, digits) => {
      let i = from;
      for (const d of digits) { if (i >= boxes.length) break; boxes[i].value = d; i++; }
      paintOtp(g); boxes[Math.min(i, boxes.length - 1)].focus();
      g.dispatchEvent(new Event("input", { bubbles: true }));
    };
    boxes.forEach((b, i) => {
      b.addEventListener("input", (ev) => {
        const f = g.closest("form");
        if (f && !f.dataset.aaTried && g.classList.contains("aa-bad")) setErr(g, ""); // a rejected code clears as you retype
        let d = b.value.replace(/\D/g, "");
        if (d.length > 1 && ev.inputType === "insertText") d = (ev.data || "").replace(/\D/g, "").slice(-1);
        if (d.length > 1) { fill(i, d); return; } // autofill or a long paste into one box
        b.value = d; paintOtp(g);
        // a letter typed into a filled box is dropped and the caret stays put
        if (d && i < boxes.length - 1 && !(ev.data && /\D/.test(ev.data))) boxes[i + 1].focus();
      });
      b.addEventListener("keydown", (e) => {
        if (e.key === "Backspace" && !b.value && i > 0) { e.preventDefault(); boxes[i - 1].value = ""; boxes[i - 1].focus(); paintOtp(g); }
        else if (e.key === "ArrowLeft" && i > 0) { e.preventDefault(); boxes[i - 1].focus(); }
        else if (e.key === "ArrowRight" && i < boxes.length - 1) { e.preventDefault(); boxes[i + 1].focus(); }
      });
      b.addEventListener("paste", (e) => {
        const d = ((e.clipboardData && e.clipboardData.getData("text")) || "").replace(/\D/g, "").slice(0, 6);
        e.preventDefault();
        if (!d) return; // nothing numeric to paste
        // a whole code fills every box; a partial paste fills from this box on
        if (d.length === boxes.length) { boxes.forEach((x) => { x.value = ""; }); fill(0, d); } else fill(i, d);
      });
      b.addEventListener("focus", () => b.select());
    });
  });
  async function codeSubmit(f, g, btn, ok) {
    if (busy(btn) || S.offline || !submitCheck(f)) return;
    await load(btn, 900);
    if (otpVal(g) === "000000") {
      const msg = "That code didn't work. Check the latest email and try again.";
      delete f.dataset.aaTried;
      setErr(g, msg); shake(g); ecgErr(); OET.cue("error"); shout(msg);
      $$("input", g).forEach((b) => { b.value = ""; }); paintOtp(g); q(g.id + "-0").focus();
      return;
    }
    ok(btn);
  }

  /* ---------- switches, password peek, doc links, strength meter, phone code ---------- */
  root.addEventListener("click", (e) => {
    const doc = e.target.closest("[data-aa-doc]");
    if (doc) { e.preventDefault(); OET.toast((doc.dataset.aaDoc === "aa-terms" ? "Terms of Use" : "Privacy Policy") + " open here"); return; }
    const s = e.target.closest(".aa-sw");
    if (!s) return;
    const now = s.getAttribute("aria-checked") !== "true";
    s.setAttribute("aria-checked", String(now)); OET.cue("tap");
    if (s.id === "aa-p-off") setOffline(now);
    const f = s.closest("form"); if (f && f.dataset.aaTried) check(f, false);
  });
  $$(".aa-peek", root).forEach((p) => p.addEventListener("click", () => {
    const inp = q(p.getAttribute("aria-controls")), reveal = inp.type === "password";
    inp.type = reveal ? "text" : "password"; p.setAttribute("aria-pressed", String(reveal)); p.innerHTML = I(reveal ? "aa-eyeoff" : "eye", 20); OET.cue("tap");
  }));
  function paintMeter(p, pw) {
    const r = reqs(pw), s = r.filter(Boolean).length + (r.every(Boolean) && pw.length >= 12 ? 1 : 0);
    const lvl = !pw ? 0 : Math.max(1, Math.min(4, s));
    const COL = ["var(--muted)", "var(--red)", "var(--amber)", "var(--blue)", "var(--green)"];
    const LBL = ["Not set yet", "Weak", "Fair", "Good", s > 4 ? "Very strong" : "Strong"];
    const m = q("aa-" + p + "-meter"), lbl = $(".aa-mlbl", q("aa-" + p + "-mrow"));
    $$("i", m).forEach((seg, k) => seg.classList.toggle("aa-on", k < lvl));
    m.style.setProperty("--aa-mc", COL[lvl]);
    lbl.textContent = LBL[lvl];
    // 60% keeps the green "Strong" label above 4.5:1 on white (72% measured about 4.3:1)
    lbl.style.setProperty("--aa-mt", lvl ? "color-mix(in srgb, " + COL[lvl] + " 60%, var(--ink))" : "var(--muted)");
    $$("li", q("aa-" + p + "-reqs")).forEach((li, k) => { li.classList.toggle("aa-met", r[k]); $(".aa-sr", li).textContent = r[k] ? " (done)" : " (not yet)"; });
  }
  [["su", "aa-su-pass"], ["fn", "aa-fn-pass"]].forEach(([p, id]) => q(id).addEventListener("input", () => paintMeter(p, q(id).value)));
  const paintCC = () => { const c = CC.find((x) => x[0] === ccSel.value) || CC[0]; ccVis.textContent = flag(c[0]) + " +" + c[2]; };
  ccSel.addEventListener("change", paintCC);
  // a pasted or autofilled "+44 7700..." moves its code into the picker
  tel.addEventListener("input", () => {
    const v = tel.value.replace(/[\s()-]/g, "");
    if (v[0] !== "+") return;
    const hit = CC.filter((c) => v.slice(1).startsWith(c[2])).sort((a, b) => b[2].length - a[2].length)[0];
    // wait for a digit after the code, so typing "+44" by hand does not vanish mid-word
    if (!hit || v.length <= 1 + hit[2].length) return;
    if (!(hit[2] === "1" && (ccSel.value === "US" || ccSel.value === "CA"))) ccSel.value = hit[0];
    paintCC(); tel.value = v.slice(1 + hit[2].length);
  });

  /* ---------- offline ---------- */
  function paintNet() {
    root.classList.toggle("aa-offline", S.offline);
    $$("[data-aa-net]", root).forEach((b) => {
      if (!busy(b)) b.disabled = S.offline;
      if (S.offline) b.setAttribute("aria-describedby", "aa-off-t"); else b.removeAttribute("aria-describedby");
    });
  }
  function setOffline(off) {
    S.offline = !!off; q("aa-p-off").setAttribute("aria-checked", String(S.offline)); paintNet();
    if (S.step === "verify" || S.step === "forgotcode") paintResend();
    say(S.offline ? "You're offline. Buttons that need a connection are paused." : "You're back online.");
  }
  addEventListener("offline", () => setOffline(true));
  addEventListener("online", () => setOffline(false));

  /* ---------- flows ---------- */
  const fLogin = q("aa-f-login");
  fLogin.addEventListener("submit", async (e) => {
    e.preventDefault();
    const btn = q("aa-li-go"), pass = q("aa-li-pass");
    if (busy(btn) || S.offline) return;
    if (Date.now() < S.lockUntil) { show("locked"); return; }
    if (!submitCheck(fLogin)) return;
    await load(btn, 950);
    const email = val("aa-li-email");
    S.email = email;
    if (pass.value.trim().toLowerCase() === "wrong") {
      S.attempts++;
      if (S.attempts >= 3) { S.attempts = 0; S.lockUntil = Date.now() + 30000; pass.value = ""; setErr(pass, ""); OET.cue("error"); show("locked"); ecgErr(); return; }
      const left = 3 - S.attempts, msg = "Email or password is incorrect. " + left + (left === 1 ? " try" : " tries") + " left before a 30-second pause.";
      setErr(pass, msg); shake(fLogin); ecgErr(); OET.cue("error"); shout(msg); pass.focus(); pass.select();
      return;
    }
    S.attempts = 0;
    if (/mfa/i.test(email)) { show("mfa"); return; }
    win(btn, nameOf(email), "Logged in.");
  });
  $$(".aa-soc", root).forEach((b) => b.addEventListener("click", async () => {
    if (S.offline || $(".aa-soc.aa-busy", root)) return;
    const n = b.getAttribute("aria-label").replace("Continue with ", "");
    b.classList.add("aa-busy"); b.setAttribute("aria-busy", "true"); OET.cue("tap");
    say("Connecting to " + n + ".");
    await wait(R() ? 250 : 1100);
    b.classList.remove("aa-busy"); b.removeAttribute("aria-busy");
    win(null, "", "Signed in with " + n + ".");
  }));
  q("aa-lk-retry").addEventListener("click", () => { OET.cue("tap"); show("login", { dir: -1, focus: "aa-li-pass" }); });

  q("aa-f-mfa").addEventListener("submit", async (e) => {
    e.preventDefault();
    const f = e.currentTarget, btn = q("aa-mfa-go");
    if (!S.mfaRec) { codeSubmit(f, q("aa-mfa-otp"), btn, (b) => win(b, nameOf(S.email), "Verified.")); return; }
    if (busy(btn) || S.offline || !submitCheck(f)) return;
    await load(btn, 900);
    win(btn, nameOf(S.email), "Verified.");
  });
  function setRec(rec) {
    S.mfaRec = rec; q("aa-mfa-app").hidden = rec; q("aa-mfa-rec").hidden = !rec;
    q("aa-mfa-swap").textContent = rec ? "Use your authenticator app instead" : "Use a recovery code";
    setErr(q("aa-mfa-otp"), ""); setErr(q("aa-mfa-rc"), ""); delete q("aa-f-mfa").dataset.aaTried;
  }
  q("aa-mfa-swap").addEventListener("click", () => { OET.cue("tap"); setRec(!S.mfaRec); q(S.mfaRec ? "aa-mfa-rc" : "aa-mfa-otp-0").focus(); });

  q("aa-f-su1").addEventListener("submit", (e) => {
    e.preventDefault();
    if (!submitCheck(e.currentTarget)) return;
    S.first = val("aa-su-first"); S.email = val("aa-su-email"); OET.cue("tap"); show("signup2");
  });
  q("aa-f-su2").addEventListener("submit", (e) => { e.preventDefault(); if (!submitCheck(e.currentTarget)) return; OET.cue("tap"); show("signup3"); });
  q("aa-f-su3").addEventListener("submit", async (e) => {
    e.preventDefault();
    const f = e.currentTarget, btn = q("aa-su3-go");
    if (busy(btn) || S.offline || !submitCheck(f)) return;
    await load(btn, 1200);
    show("created");
  });
  q("aa-f-ver").addEventListener("submit", (e) => {
    e.preventDefault();
    codeSubmit(e.currentTarget, q("aa-ver-otp"), q("aa-ver-go"), (btn) => win(btn, "", "Email verified.", "You're all set, " + (S.first || "Amira")));
  });

  q("aa-f-fg").addEventListener("submit", async (e) => {
    e.preventDefault();
    const f = e.currentTarget, btn = q("aa-fg-go");
    if (busy(btn) || S.offline || !submitCheck(f)) return;
    await load(btn, 900);
    S.email = val("aa-fg-email"); show("forgotcheck");
  });
  q("aa-f-fc").addEventListener("submit", (e) => { e.preventDefault(); codeSubmit(e.currentTarget, q("aa-fc-otp"), q("aa-fc-go"), () => show("forgotnew")); });
  q("aa-f-fn").addEventListener("submit", async (e) => {
    e.preventDefault();
    const f = e.currentTarget, btn = q("aa-fn-go");
    if (busy(btn) || S.offline || !submitCheck(f)) return;
    await load(btn, 1000);
    S.attempts = 0; S.lockUntil = 0; show("forgotdone");
  });
  q("aa-fd-back").addEventListener("click", () => {
    OET.cue("tap"); resetForm(fLogin);
    show("login", { dir: -1, focus: "aa-li-pass", fill: emailOf() });
  });

  q("aa-qu-go").addEventListener("click", () => {
    const btn = q("aa-qu-go"), scan = q("aa-scan");
    if (busy(btn)) return;
    btn.classList.add("aa-busy"); btn.setAttribute("aria-busy", "true");
    scan.classList.remove("aa-ok2"); scan.classList.add("aa-scanning");
    OET.cue("tap"); say("Scanning.");
    later(() => {
      scan.classList.remove("aa-scanning"); scan.classList.add("aa-ok2");
      btn.classList.remove("aa-busy"); btn.removeAttribute("aria-busy");
      win(btn, "Amira", "Unlocked.");
    }, R() ? 200 : 1500);
  });
  q("aa-qu-pw").addEventListener("click", () => { OET.cue("tap"); resetForm(fLogin); show("login", { focus: "aa-li-pass", fill: DEMO_EMAIL }); });

  /* ---------- prototype menu ---------- */
  function openPop() {
    pop.hidden = false; pbtn.setAttribute("aria-expanded", "true"); paintChips();
    if (!R() && pop.animate) pop.animate([{ opacity: 0, transform: "translateY(-8px) scale(.96)" }, { opacity: 1, transform: "none" }], { duration: 320, easing: "cubic-bezier(.34,1.56,.64,1)" });
    ($('.aa-pchip[aria-pressed="true"]', pop) || $(".aa-pchip", pop)).focus();
  }
  function closePop(restore) {
    if (pop.hidden) return;
    pop.hidden = true; pbtn.setAttribute("aria-expanded", "false");
    if (restore) pbtn.focus();
  }
  pbtn.addEventListener("click", () => { OET.cue("tap"); if (pop.hidden) openPop(); else closePop(true); });
  pop.addEventListener("focusout", (e) => { if (e.relatedTarget && !pop.contains(e.relatedTarget) && e.relatedTarget !== pbtn) closePop(false); });
  document.addEventListener("pointerdown", (e) => { if (!pop.hidden && !pop.contains(e.target) && !pbtn.contains(e.target)) closePop(false); }, true);
  document.addEventListener("keydown", (e) => { if (e.key === "Escape" && !pop.hidden && OET.current() === NAME) { e.preventDefault(); closePop(true); } });

  /* ---------- parallax: pointer on desktop, tilt on phones; one rAF handle ---------- */
  function aim(x, y) { tx = x; ty = y; if (!raf) raf = requestAnimationFrame(applyAim); }
  function applyAim() {
    raf = 0;
    const still = R() || OET.current() !== NAME;
    root.style.setProperty("--aa-px", still ? "0" : tx.toFixed(3));
    root.style.setProperty("--aa-py", still ? "0" : ty.toFixed(3));
  }
  root.addEventListener("pointermove", (e) => {
    if (e.pointerType !== "mouse") return;
    const r = root.getBoundingClientRect();
    aim(clamp(((e.clientX - r.left) / r.width) * 2 - 1), clamp(((e.clientY - r.top) / r.height) * 2 - 1));
  }, { passive: true });
  root.addEventListener("pointerleave", () => aim(0, 0));
  function onTilt(e) { if (e.gamma == null || e.beta == null) return; aim(clamp(e.gamma / 25), clamp((e.beta - 40) / 25)); }

  /* ---------- visits ---------- */
  function resetForm(f) {
    f.reset(); delete f.dataset.aaTried;
    $$("input, fieldset, .aa-otp, .aa-sw", f).forEach((el) => { if (el.id && q(el.id + "-err")) setErr(el, ""); });
    $$(".aa-otp", f).forEach(paintOtp);
    $$(".aa-has", f).forEach((x) => x.classList.remove("aa-has"));
  }
  function resetAll() {
    $$("form", root).forEach(resetForm);
    $$(".aa-go", root).forEach((b) => { b.classList.remove("aa-busy", "aa-done"); b.removeAttribute("aria-busy"); b.disabled = false; });
    $$(".aa-soc", root).forEach((b) => { b.classList.remove("aa-busy"); b.removeAttribute("aria-busy"); });
    $$(".aa-sw", root).forEach((s) => { if (s.id !== "aa-p-off") s.setAttribute("aria-checked", "false"); });
    $$(".aa-peek", root).forEach((p) => { q(p.getAttribute("aria-controls")).type = "password"; p.setAttribute("aria-pressed", "false"); p.innerHTML = I("eye", 20); });
    ccSel.value = "GB"; paintCC(); paintMeter("su", ""); paintMeter("fn", "");
    Object.assign(S, { attempts: 0, lockUntil: 0, email: "", first: "", stopped: false, carMs: 0 });
    setX(false); setHold(false); setRec(false); closePop(false);
  }
  // floored: a fractional shell height rounded up would overflow #viewport by a sub-pixel and show a scrollbar on desktop
  const fit = () => root.style.setProperty("--aa-h", Math.floor(parseFloat(getComputedStyle(OET.shell).height) || OET.shell.clientHeight) + "px");
  if (typeof ResizeObserver === "function") new ResizeObserver(fit).observe(OET.shell); else addEventListener("resize", fit);
  function enter() {
    sess++;
    fit();
    if (raf) { cancelAnimationFrame(raf); raf = 0; }
    resetAll();
    root.style.setProperty("--aa-px", "0"); root.style.setProperty("--aa-py", "0");
    show("welcome", { instant: true, noFocus: true });
    goSlide(0, true); paintAuto(); paintNet();
    cluster.classList.remove("aa-play"); void cluster.offsetWidth; cluster.classList.add("aa-play");
    if (!R()) { root.classList.add("aa-intro"); void root.offsetWidth; requestAnimationFrame(() => requestAnimationFrame(() => root.classList.remove("aa-intro"))); }
    if (!tick) tick = setInterval(onTick, 250);
    addEventListener("deviceorientation", onTilt);
  }
  function stop() {
    sess++;
    clearInterval(tick); tick = 0;
    if (raf) { cancelAnimationFrame(raf); raf = 0; }
    removeEventListener("deviceorientation", onTilt);
    closePop(false);
  }
  document.addEventListener("oet:screen", (e) => { if (e.detail && e.detail.from === NAME && e.detail.to !== NAME) stop(); });
})();
