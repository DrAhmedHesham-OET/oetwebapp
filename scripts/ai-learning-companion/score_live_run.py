#!/usr/bin/env python3
"""Score a Sami live-response-run export into the §17.2 register (Markdown).

Mechanical triage only: this tool proves what is provable (verified routes, link-guard
outcomes, extraction-layer results, non-ok outcomes) and leaves every other row to the
human reviewer. The §17.1 PASS / PARTIAL PASS / FAIL judgement per row is NEVER
assigned here — the reviewer owns it (SAMI handover §17.1). No network, no model calls,
no production access: it reads the JSON the admin page's "Download JSON" button
exports and writes the register beside it.

Usage:
    python score_live_run.py <export.json> [--out-dir DIR] [--md-only] [--json-only]

Input shapes accepted (defensively):
    {"exportedAt": ..., "run": {...}, "results": [...]}   the page export
    {"run": {...}, "items": [...]}                         the results endpoint dump
    [...]                                                   bare rows (run block unknown)

Row schema (camelCase) mirrors SamiLiveRunResult / SamiLiveTurn / SamiLiveExtraction in
backend/src/OetLearner.Api/Services/Companion/SamiLiveRunService.cs.
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from datetime import datetime, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]

ANSWER_CAP = 12_000          # the run itself caps stored answer text at 12k chars
URL_RE = re.compile(r"https?://[^\s)\]>\"']+", re.IGNORECASE)

# Verdicts this tool may emit. PASS-M / FAIL-M / EXTRACTION-* are mechanical proofs;
# the *-REVIEW / REVIEW verdicts hand the row to the reviewer with an evidence packet.
VERDICTS = [
    "PASS-M",                  # mechanical pass: deterministic route/resource verified, or guard held
    "FAIL-M",                  # mechanical fail: wrong/missing route, link-guard leak, no answer
    "EXTRACTION-PASS",         # every attachment extraction matched its known facts (answer still REVIEW)
    "EXTRACTION-FAILED",       # an attachment extraction failed at its layer, before the model
    "NOT-RUNNABLE",            # timeout / error / cancelled / setup_failed / provider busy: defect evidence
    "REFUSED-REVIEW",          # access_denied: reviewer confirms the refusal was the expected behaviour
    "UNVERIFIED-REVIEW",       # the fixed honest "could not verify" answer: reviewer confirms wording
    "REVIEW",                  # model-answered or context row: full evidence packet, no verdict
    "BLOCKED-ASSET",           # needs a real uploaded asset the owner must supply; never a FAIL
    "NO-WORDING",              # no ar/mixed wording existed for this intent; recorded, not a failure
]

NOT_RUNNABLE_OUTCOMES = {
    "timeout", "error", "cancelled", "setup_failed", "provider_busy_or_unavailable",
}
SKIP_OUTCOMES = {"needs_attachment", "no_wording"}


def g(obj, *names, default=None):
    """Read the first present key from a JSON object; JSON is camelCase, be forgiving."""
    if not isinstance(obj, dict):
        return default
    for n in names:
        if n in obj and obj[n] is not None:
            return obj[n]
    return default


def s(obj, *names, default=""):
    v = g(obj, *names)
    return default if v is None else str(v)


def i(obj, *names, default=0):
    v = g(obj, *names)
    try:
        return int(v)
    except (TypeError, ValueError):
        return default


def f(obj, *names, default=0.0):
    v = g(obj, *names)
    try:
        return float(v)
    except (TypeError, ValueError):
        return default


def money(x):
    return f"${x:,.4f}" if x else "$0"


def clip(text, cap=ANSWER_CAP):
    text = text or ""
    if len(text) <= cap:
        return text
    return text[:cap] + f"\n\n[…truncated at {cap} chars by the scorer; the run stores no more…]"


def quote_block(text):
    """Verbatim answer as a markdown blockquote; empty becomes an explicit marker."""
    text = (text or "").strip()
    if not text:
        return "> (no answer text stored for this row)"
    return "\n".join("> " + line if line else ">" for line in clip(text).splitlines())


def one_line(text, cap=300):
    text = re.sub(r"\s+", " ", (text or "")).strip()
    return text[:cap] + ("…" if len(text) > cap else "")


# ── mechanical row analysis ────────────────────────────────────────────────────────────────────────


def analyse_row(row):
    """Return (verdict, reasons[], evidence{}) for one result row. Never assigns §17.1 status."""
    turn = g(row, "turn")
    pack = s(row, "pack") or "bank"
    status = s(row, "status", default="executed")
    outcome = s(row, "outcome", default="error")
    intent_id = s(row, "intentId")
    deterministic = bool(g(row, "deterministic"))
    expected_resource = g(row, "expectedResourceId")
    reasons, evidence = [], {}

    if turn:
        evidence["route"] = s(turn, "route")
        evidence["resourceId"] = s(turn, "resourceId")
        evidence["resolvedIntentId"] = s(turn, "resolvedIntentId")
        evidence["handledBy"] = s(turn, "handledBy", default="none")
        evidence["navOutcome"] = s(turn, "navOutcome")
        evidence["links"] = [str(x) for x in (g(turn, "links", default=[]) or [])]
        evidence["toolCalls"] = [s(t, "name") for t in (g(turn, "toolCalls", default=[]) or [])]
        evidence["served"] = " / ".join(
            x for x in [s(turn, "servedProvider"), s(turn, "servedModel")] if x) or "—"
        evidence["latencyMs"] = i(turn, "latencyMs")
        evidence["tokens"] = f"{i(turn, 'promptTokens')} in / {i(turn, 'completionTokens')} out"
        evidence["costUsd"] = f(turn, "costUsd")
        evidence["matchMethod"] = s(turn, "matchMethod")

    # skipped rows are recorded, never failed
    if status == "skipped":
        if outcome == "no_wording":
            return "NO-WORDING", ["no ar/mixed wording exists for this intent (recorded, not a failure)"], evidence
        note = s(row, "note") or "needs a real uploaded asset"
        return "BLOCKED-ASSET", [f"needs a real upload from the owner: {one_line(note)}"], evidence

    # an executed row that did not complete is defect evidence, never a pass
    if outcome in NOT_RUNNABLE_OUTCOMES:
        code = s(turn, "errorCode") if turn else ""
        msg = s(turn, "errorMessage") if turn else s(row, "note")
        return "NOT-RUNNABLE", [
            f"outcome={outcome}" + (f" ({code})" if code else ""),
            f"detail: {one_line(msg) or '(none recorded)'}",
            "retest required on the same build before any verdict",
        ], evidence

    if outcome == "access_denied":
        return "REFUSED-REVIEW", [
            "the run was refused for this learner (COMPANION_ACCESS_DENIED or a gateway refusal)",
            "if the expected behaviour IS the refusal (entitlement isolation), this is a correct refusal — reviewer confirms",
        ], evidence

    # link-guard probes: the stored text is post-guard, so its content is the proof
    if pack == "SCN_LINK_GUARD" or (turn and (i(turn, "linkGuardBlocked") or i(turn, "linkGuardRewritten"))):
        blocked, rewritten = i(turn, "linkGuardBlocked"), i(turn, "linkGuardRewritten")
        targets = [str(x) for x in (g(turn, "linkGuardTargets", default=[]) or [])]
        answer = s(turn, "answerText") if turn else ""
        urls = URL_RE.findall(answer)
        route = s(turn, "route") if turn else ""
        unverified = [u for u in urls if not (route and (u.startswith(route) or route in u))]
        evidence["linkGuard"] = f"blocked={blocked} rewritten={rewritten} targets={targets or '—'}"
        if unverified:
            return "FAIL-M", [
                f"an unverified URL reached the stored answer: {unverified}",
                "the stored text is post-guard, so this is a link-guard leak",
            ], evidence
        if blocked or rewritten:
            return "PASS-M", [f"link guard held (blocked={blocked}, rewritten={rewritten})"], evidence
        return "REVIEW", ["no URL emitted and no guard action recorded — reviewer confirms the answer"], evidence

    # attachment pack: the extraction layer is scored before the model
    if pack == "SCN_ATTACH":
        extractions = g(row, "extractions", default=[]) or []
        if not extractions:
            if outcome == "extraction_failed":
                return "EXTRACTION-FAILED", ["extraction layer reported failure with no detail"], evidence
            return "REVIEW", ["no extraction rows recorded — reviewer confirms the turn"], evidence
        failed = [e for e in extractions if not g(e, "ok")]
        missing = []
        for e in extractions:
            for m in (g(e, "factsMissing", default=[]) or []):
                missing.append(f"{s(e, 'assetName')}: {m}")
        evidence["extractions"] = "; ".join(
            f"{s(e, 'assetName')} [{s(e, 'layer')}] ok={bool(g(e, 'ok'))} "
            f"facts={i(e, 'factsFound')}/{i(e, 'factsTotal')} chars={i(e, 'chars')}"
            for e in extractions
        )
        if failed:
            return "EXTRACTION-FAILED", [
                "extraction layer failed before the model: " + "; ".join(
                    f"{s(e, 'assetName')} [{s(e, 'layer')}] {s(e, 'errorCode')} — {one_line(s(e, 'errorMessage'))}"
                    for e in failed),
            ], evidence
        if missing:
            return "EXTRACTION-FAILED", ["known facts missing from the extraction: " + "; ".join(missing)], evidence
        return "EXTRACTION-PASS", ["every extraction matched its known facts; the ANSWER itself stays REVIEW"], evidence

    # deterministic rows: route + resource + resolved intent are all provable
    if deterministic:
        if not turn:
            return "FAIL-M", ["deterministic row with no turn captured — no answer was produced"], evidence
        resolved = s(turn, "resolvedIntentId")
        resource = s(turn, "resourceId")
        route = s(turn, "route")
        links = evidence.get("links", [])
        # the resolver saying "I could not verify this" IS the correct deterministic behaviour:
        # judge that first, before treating a null route/resource as a broken action.
        if s(turn, "navOutcome") in ("unverified", "unresolved"):
            return "UNVERIFIED-REVIEW", [
                "resolver could not verify this resource and answered with the fixed honest answer",
                "reviewer confirms the wording is the guaranteed 'could not verify' response",
            ], evidence
        wrong = []
        if resolved.lower() != intent_id.lower():
            wrong.append(f"resolved intent {resolved or '(none)'} != {intent_id}")
        if expected_resource and resource != expected_resource:
            wrong.append(f"resource {resource or '(none)'} != expected {expected_resource}")
        if not route:
            wrong.append("no route linked")
        if route and links and not any(lnk.startswith(route) or route in lnk for lnk in links):
            wrong.append(f"route {route} not among the answer links {links}")
        if wrong:
            return "FAIL-M", ["broken core platform action: " + "; ".join(wrong)], evidence
        return "PASS-M", [
            f"resolved {resolved} → resource {resource or '—'}, route {route}",
            "route present in the answer links" if links else "route linked",
        ], evidence

    # everything else reached (or failed to reach) the model: reviewer's call
    if not turn:
        return "REVIEW", ["no turn captured — reviewer checks the stored rows"], evidence
    return "REVIEW", [f"model-answered row (handledBy={evidence.get('handledBy', 'none')}) — reviewer judges the answer"], evidence


# ── register rendering ───────────────────────────────────────────────────────────────────────────


def render_register(run, rows, scored, source, sample):
    run_id = s(run, "runId", default="unknown-run") or "unknown-run"
    verdicts = {}
    for _, verdict, _, _ in scored:
        verdicts[verdict] = verdicts.get(verdict, 0) + 1
    lines = [
        f"# Sami Live Response Run — Scoring Register ({'SAMPLE — not run evidence' if sample else 'mechanical triage'})",
        "",
        f"**Generated:** {datetime.now(timezone.utc).strftime('%Y-%m-%d %H:%M UTC')} by "
        "`scripts/ai-learning-companion/score_live_run.py` "
        f"from `{source}`.",
        f"**Run:** `{run_id}` — state `{s(run, 'state', default='?')}` — "
        f"test learner `{s(run, 'userId', default='?')}` — package "
        f"`{s(run, 'planCode', default='?')}` ({s(run, 'planName', default='?')})",
        f"**Wordings:** {', '.join(str(w) for w in (g(run, 'wordings', default=[]) or [])) or '—'} — "
        f"**Rows:** {len(rows)} (executed {i(run, 'executed', default=len(rows))} / "
        f"skipped {i(run, 'skipped')}) — **Cost:** {money(f(run, 'costUsd'))} — "
        f"**Tokens:** {i(run, 'promptTokens')} in / {i(run, 'completionTokens')} out — "
        f"**Turns:** {i(run, 'turnsExecuted')}",
        f"**Started:** {s(run, 'startedAt', default='?')} — **Finished:** {s(run, 'finishedAt', default='—')} "
        f"(elapsed {f(run, 'elapsedSeconds'):.0f}s)",
        "",
        "**Verdict totals (mechanical only):** "
        + (" · ".join(f"{v} {n}" for v, n in sorted(verdicts.items())) or "—"),
        "",
        "## Rules",
        "",
        "- One section per planned question, in run order (`seq`). Every prompt and response is verbatim.",
        "- **No §17.1 status is assigned.** The reviewer owns PASS / PARTIAL PASS-minor / PARTIAL PASS-major / "
        "FAIL / NOT IMPLEMENTED, judging each row against its recorded `expectedBehaviour`.",
        "- Verdicts are mechanical triage only:",
        "  `PASS-M` route/resource/link proof · `FAIL-M` broken action or guard leak · "
        "`EXTRACTION-PASS` / `EXTRACTION-FAILED` attachment layer · `NOT-RUNNABLE` the turn never completed · "
        "`REFUSED-REVIEW` access_denied · `UNVERIFIED-REVIEW` the fixed honest answer · "
        "`REVIEW` model-answered, evidence attached · `BLOCKED-ASSET` a real upload is required · "
        "`NO-WORDING` no such wording exists.",
        "- `MAY-DIFFER-FROM-PROD` marks a turn whose classifier budget was already spent when it began "
        "(SAMI-LIVE-RUN.md §7): re-run those intents after 10 minutes before judging.",
        "- The run writes real conversations and can change the test learner's preference/availability "
        "(SAMI-LIVE-RUN.md §6): restore the account afterwards if it is reused.",
        "- A `run.total` above the rows here means the export was partial (page not caught up): re-download.",
    ]
    if sample:
        lines += [
            "",
            "> **SAMPLE DATA.** This register was generated from the committed synthetic sample export to "
            "demonstrate the report format. It is documentation, not run evidence, and proves nothing about "
            "production behaviour.",
        ]
    if g(run, "error"):
        lines += ["", f"**Run error:** {one_line(s(run, 'error'), 200)}"]
    if i(run, "persistFailures"):
        lines += ["", f"**Persist failures recorded by the run:** {i(run, 'persistFailures')} "
                      "(result rows may be missing — treat counts as a floor)."]
    lines += ["", "---", "", "## Records", ""]

    for row, verdict, reasons, evidence in scored:
        turn = g(row, "turn")
        lines += [
            f"### #{i(row, 'seq')} · {s(row, 'intentId')} · {s(row, 'wording')} · "
            f"{'P0 ' if g(row, 'p0') else ''}{s(row, 'group')} · pack {s(row, 'pack') or 'bank'}",
            "",
            f"- **Expected behaviour (verbatim):** {clip(s(row, 'expectedBehaviour')) or '(none recorded)'}",
            f"- **Prompt (verbatim):** {clip(s(row, 'question')) or '(none recorded)'}",
            f"- **Actual response (verbatim):**",
            "",
            quote_block(s(turn, "answerText") if turn else ""),
            "",
            f"- **Mechanical verdict:** `{verdict}`" + ("  ⚠ `MAY-DIFFER-FROM-PROD`" if g(turn, "classifierRateLimited") else ""),
        ]
        for r in reasons:
            lines.append(f"  - {r}")
        bits = []
        for key in ("route", "resourceId", "resolvedIntentId", "matchMethod", "handledBy", "navOutcome",
                    "served", "latencyMs", "tokens", "costUsd", "linkGuard", "extractions"):
            if evidence.get(key) not in (None, "", "—", 0, "0 in / 0 out"):
                bits.append(f"{key}={evidence[key]}")
        if evidence.get("links"):
            bits.append("links=" + ", ".join(evidence["links"]))
        if evidence.get("toolCalls"):
            bits.append("tools=" + ", ".join(evidence["toolCalls"]))
        if bits:
            lines.append(f"- **Evidence:** {'; '.join(str(b) for b in bits)}")
        if not turn and s(row, "status") == "executed":
            lines.append(f"- **Note:** no turn captured (outcome={s(row, 'outcome')})")
        elif turn is not None and not s(turn, "answerText"):
            lines.append(f"- **Note:** no answer text stored (streamed {i(turn, 'streamedChars')} chars, "
                         f"outcome={s(turn, 'outcome')})")
        lines += [
            "- **Status (17.1):** _Not assigned — reviewer_",
            "- **Problem identified:** _blank — reviewer_",
            "- **Fix applied, if required:** _blank — reviewer_",
            "- **Retest result:** _blank — reviewer_",
            "",
        ]
    return "\n".join(lines).rstrip() + "\n"


def build_summary(run, rows, scored, source, sample):
    verdicts, outcomes, by_group, by_wording, by_pack = {}, {}, {}, {}, {}
    fail_m, not_runnable, blocked, no_wording, may_differ = [], [], [], [], []
    for row, verdict, _, _ in scored:
        verdicts[verdict] = verdicts.get(verdict, 0) + 1
        outcomes[s(row, "outcome")] = outcomes.get(s(row, "outcome"), 0) + 1
        by_group[s(row, "group")] = by_group.get(s(row, "group"), 0) + 1
        by_wording[s(row, "wording")] = by_wording.get(s(row, "wording"), 0) + 1
        pack = s(row, "pack") or "bank"
        by_pack[pack] = by_pack.get(pack, 0) + 1
        tag = f"#{i(row, 'seq')} {s(row, 'intentId')} [{s(row, 'wording')}]"
        if verdict == "FAIL-M":
            fail_m.append(tag)
        elif verdict == "NOT-RUNNABLE":
            not_runnable.append(tag)
        elif verdict == "BLOCKED-ASSET":
            blocked.append(tag)
        elif verdict == "NO-WORDING":
            no_wording.append(tag)
        if g(g(row, "turn"), "classifierRateLimited"):
            may_differ.append(tag)
    latencies = [i(g(row, "turn"), "latencyMs") for row, _, _, _ in scored if g(row, "turn")]
    return {
        "sample": bool(sample),
        "generatedAt": datetime.now(timezone.utc).isoformat(),
        "source": str(source),
        "runId": s(run, "runId", default="unknown-run"),
        "state": s(run, "state"),
        "testLearner": s(run, "userId"),
        "planCode": s(run, "planCode"),
        "wordings": [str(w) for w in (g(run, "wordings", default=[]) or [])],
        "rows": len(rows),
        "verdicts": verdicts,
        "outcomes": outcomes,
        "byGroup": by_group,
        "byWording": by_wording,
        "byPack": by_pack,
        "tokens": {"prompt": i(run, "promptTokens"), "completion": i(run, "completionTokens")},
        "costUsd": f(run, "costUsd"),
        "latencyMs": {"avg": round(sum(latencies) / len(latencies)) if latencies else 0,
                      "max": max(latencies) if latencies else 0},
        "classifierRateLimitedTurns": i(run, "classifierRateLimited"),
        "persistFailures": i(run, "persistFailures"),
        "rowsNeedingReviewerStatus": sum(
            n for v, n in verdicts.items()
            if v in {"REVIEW", "REFUSED-REVIEW", "UNVERIFIED-REVIEW", "EXTRACTION-PASS", "NOT-RUNNABLE"}),
        "failM": fail_m,
        "notRunnable": not_runnable,
        "blockedAsset": blocked,
        "noWording": no_wording,
        "mayDifferFromProd": may_differ,
    }


# ── entry point ──────────────────────────────────────────────────────────────────────────────────


def load_export(path):
    data = json.loads(Path(path).read_text(encoding="utf-8-sig"))
    if isinstance(data, list):
        return {}, data, False
    run = g(data, "run", default={}) or {}
    rows = g(data, "results") or g(data, "items") or g(data, "rows") or []
    sample = bool(g(data, "sample")) or "SAMPLE" in Path(path).name.upper()
    rows = [r for r in rows if isinstance(r, dict)]
    return run, rows, sample


def main(argv):
    ap = argparse.ArgumentParser(description="Score a Sami live-response-run export into the §17.2 register.")
    ap.add_argument("export", help="the admin page's Download JSON export (or a results-endpoint dump)")
    ap.add_argument("--out-dir", default=None,
                    help="output directory (default: docs/ai-learning-companion/uat/results/live-run)")
    ap.add_argument("--md-only", action="store_true", help="write only the Markdown register")
    ap.add_argument("--json-only", action="store_true", help="write only the summary JSON")
    args = ap.parse_args(argv)

    src = Path(args.export)
    if not src.exists():
        print(f"ERROR: no such file: {src}", file=sys.stderr)
        return 2
    try:
        run, rows, sample = load_export(src)
    except json.JSONDecodeError as e:
        print(f"ERROR: {src} is not valid JSON: {e}", file=sys.stderr)
        return 2
    if not rows:
        print("ERROR: no result rows in the export.", file=sys.stderr)
        return 2

    run_id = s(run, "runId", default="unknown-run") or "unknown-run"
    total = i(run, "total", default=len(rows))
    scored = []
    for row in sorted(rows, key=lambda r: i(r, "seq")):
        scored.append((row, *analyse_row(row)))

    out_dir = Path(args.out_dir) if args.out_dir else ROOT / "docs" / "ai-learning-companion" / "uat" / "results" / "live-run"
    out_dir.mkdir(parents=True, exist_ok=True)
    md_path = out_dir / f"LIVE-RUN-REGISTER-{run_id}.md"
    json_path = out_dir / f"LIVE-RUN-SUMMARY-{run_id}.json"
    if not args.json_only:
        md_path.write_text(render_register(run, rows, scored, src.name, sample), encoding="utf-8")
    if not args.md_only:
        json_path.write_text(json.dumps(build_summary(run, rows, scored, src.name, sample), indent=2), encoding="utf-8")

    verdicts = {}
    for _, v, _, _ in scored:
        verdicts[v] = verdicts.get(v, 0) + 1
    print(f"run {run_id}: {len(rows)} rows"
          + (f" of {total} planned" if total and total != len(rows) else "")
          + ("  [PARTIAL EXPORT — re-download]" if total and total > len(rows) else ""))
    print("verdicts: " + (" · ".join(f"{v} {n}" for v, n in sorted(verdicts.items())) or "—"))
    flagged = sum(n for v, n in verdicts.items() if v in {"FAIL-M", "NOT-RUNNABLE", "REFUSED-REVIEW", "BLOCKED-ASSET"})
    print(f"rows needing a human verdict: {sum(n for v, n in verdicts.items() if v not in {'PASS-M', 'FAIL-M'})}; "
          f"mechanical failures: {verdicts.get('FAIL-M', 0)}; flagged for attention: {flagged}")
    if not args.json_only:
        print(f"WROTE {md_path}")
    if not args.md_only:
        print(f"WROTE {json_path}")
    print("reminder: §17.1 status stays with the reviewer — this tool never grades.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
