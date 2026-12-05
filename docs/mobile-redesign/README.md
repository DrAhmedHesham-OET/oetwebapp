# Learner app redesign — binding design contract

> ⛔ **FROZEN since 2026-10-11 (owner directive).** No AI agent may work on this redesign until the owner personally says so in chat. Read `NEW-FRONTEND-DESIGNING-V2.md` for the full record and the resume steps.

The owner approved the clickable prototype in `prototype/` on 2026-10-11 (live copy: https://claude.ai/artifact/BhMr2LD5Epj2ukX6JJYj97).

**Rule: the real app must match the prototype's UI/UX exactly or improve on it. It must never drop in quality.**
This covers layout, tokens, type, spacing, copy tone, motion and timings, gestures (swipe, long-press, pull to refresh, drag-to-close sheets), sound and haptic cues, empty/loading/error states, light and dark themes, 360px phone fit, hidden scrollbars, and the Aurora sign-in flow (heartbeat line, floating labels, social sign-in with Google/Facebook/LinkedIn).

## Files
- `prototype/index.html` — app shell, design tokens, shared components and the `window.OET` extension API.
- `prototype/mod/*.js` — one module per feature: `auth-a.js` (sign-in), `charts.js` (Progress), `motivation.js` (goal ring, XP, streak, countdown, Goals screen), `gestures.js`, `depth.js`, `illustrations.js` (empty/error states + States gallery), `listening.js`, `speaking.js`, `notifications-settings.js`, `tour.js`.
- Open `prototype/index.html` in a browser to view it (modules load from `mod/`).

## How to use it
1. Before building or changing any learner or auth screen, read the matching prototype module and port its structure, values and behaviour.
2. Screens the prototype does not cover use the same tokens and components at the same quality bar.
3. Before a phase ships, run a parity review: the live screen side by side with the prototype at 360px, 390px and 1280px, light and dark, reduced motion on and off. Fix every gap or document an equal-or-better replacement.
4. Prototype-only shortcuts (simulated microphone, demo data, demo controls, "Prototype" chips) are not part of the contract; real data and real services replace them.

Audit of the current live app (issues each phase fixes): https://claude.ai/artifact/Lwc4YDRYJdRCYokvkdToVF
