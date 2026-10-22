# AI monitoring: Paper-Based OCR, reviewer tokens, candidate Sami (owner directive 2026-10-17)

Read-only evidence. Nothing here blocks, reorders or caps a call, changes Writing scoring, the reviewer logic, the approved
grading priority or the OCR confidence gate, or adds an AI token quota. Code: `Services/AiReporting/AiMonitoringService*.cs`
(one service, three partials), shared by the admin pages, `/v1/admin/alerts` and the daily report.

## Where to look (Admin)

| What | Where | API |
| --- | --- | --- |
| OCR status (ON/OFF, Read 1 + Read 2 provider, fallback, self-check) and OCR monitoring | Admin > Writing > Paper-Based Writing (`/admin/writing/paper`): "OCR monitoring" section, switches in "Settings", gate self-check at the bottom | `GET /v1/admin/writing/paper/ocr-monitor?window=today\|7d\|30d\|all` |
| Reviewer tokens and subscription usage, candidate Sami routing | Admin > AI Pipelines (`/admin/ai-pipelines`): "Reviewer & Sami monitoring" | `GET /v1/admin/ai/reports/monitoring?window=...` |
| Per-model Sami telemetry and recent calls | Admin > AI Assistant > Analytics | existing |
| Alerts | `/admin/alerts` | `AdminAlertService` |
| Daily report | Admin > AI Pipelines > Daily AI Cost & Usage Report; emailed 23:59 Africa/Cairo | `/v1/admin/ai/reports/*` |

`today` is the Cairo calendar day so far, matching the report.

## OCR

Feature codes `ocr.writing.handwriting` (Read 1, Mistral OCR) and `ocr.writing.verify_read` (Read 2, `gemini-text`). Per window:
submissions, reads, success/failure rate, gate pass rate, retakes, held, unreadable, retries, fallbacks (Read 2 stood in for a failed
Read 1), average and P95 latency, cost, cost per submission and per read, by provider, failures by provider and error code.

Second read ("quality first", it is never removed or made conditional from this evidence): the unchanged `WritingPaperConfidenceGate`
is re-run over the stored reads of the newest attempts (cap 400 on the admin page, 300 per period in the report) to report how often
the reads agree, how often Read 2 disagreed enough that the gate held the letter, how often Read 1 alone would have been held
(second read required) or would have passed (second read added no safety), admin-corrected transcripts, and the second read's
incremental cost. Read 2 never edits the transcript; "materially changes" is reported as a disagreement the gate acted on.

Alerts: failure rate >= 20% (critical >= 40%) over >= 10 reads; a provider failing >= 30% over >= 10 reads; OCR cost per submission
>= 2x the previous 7 days (>= 3 submissions each side, >= $0.01). Held letters (2026-10-22): `paper_held_too_long` on `/admin/alerts` when
any letter has sat in the gate's `held` state for >= 30 minutes (critical at >= 2 hours; `AiMonitoringService.PaperHeldAlertsAsync`, age from the
attempt's `UpdatedAt`). Since the owner's no-admin-step order (2026-10-22) the paper sweep auto-approves a held letter within about a minute,
so this alert means the release is stuck (an admin hold, or the sweep failing), not that an admin is slow.

## Reviewers

Rows of `writing.grade.review` / `speaking.grade.review` per account (`writing-codex-sub*`, Claude Max, or a paid-API fallback):
requests, success/failure, retries, input/output tokens, average and P95 tokens per review, abnormal reviews, Codex window
utilisation when the sidecar reports it, fallback activity from `AiReviewerRun`.

**Cash and subscription are never mixed.** A subscription review's dollar figure is an INTERNAL ESTIMATED EQUIVALENT of flat-rate
usage (for example the ~$0.27 of the 17 Oct Paper-Based test). It is labelled "estimate (NOT cash)" everywhere and is never added to
cash. Cash is only the paid per-request API spend (including a reviewer fallback to the paid API).

Abnormal review: >= 250,000 tokens, or with 10+ reviews of the same type (Writing / Speaking) in the window >= 50,000 tokens and
>= 2.5x that type's median (a normal Writing review is ~105k tokens, so a shared median would flag all of them). Alerts: any
abnormal review; average tokens per review of a type >= 2x the previous 7 days; Codex window >= 75% (critical >= 90%). Thresholds are
heuristics in `AiMonitoringService.Reviewer.cs`; tune them from real data. The reviewer prompt is not changed to save tokens.

## Candidate Sami

Production routing (owner order; last read back from the live admin config on 17 Oct 2026): primary `opencode|deepseek-v4.1-flash|effort=high`,
fallback `opencode|glm-5.3-flash|effort=high`, no third hop, no Claude/Max for candidates (`AssistantModelCatalog`, gateway refuses
it). The monitor reads the live routing every time and shows it. Per model: role (Primary / Fallback / Other), requests,
success/failure, average and P95 latency, tokens, estimated cost, throttling/quota errors. Failover rate = failed primary calls that
the configured fallback answered for the same candidate within two minutes, over primary calls. Models marked Other (comparison,
benchmark or pinned threads) share the learner feature code and are never counted as a failover; test traffic (for example the
Sami live run) is not separable from candidate traffic.

Allowance: OpenCode exposes no usage API, so it is ESTIMATED from recorded cost against the Go Plus per-model limits in
`SamiOpenCodePlan` (DeepSeek $160/mo, GLM $180/mo; 5-hour = 20%, weekly = 50% of monthly). Warning at 75%, critical at 90% of the
tightest limit, plus throttling, failed-request, fallback-rate and usage-spike alerts. The OpenCode console is the truth. Alert-only:
no AI token quotas (see AGENTS.md).

Factual guard (High, not Max): the learner system prompt now requires exam timing and structure, pass thresholds and bands,
country rules, package/entitlement/credit/access/expiry facts, links, saved scores and exam date to come from a lookup tool or the
platform's own answer, and to say "I can't verify that right now" when no verified source answers. No fact was hard-coded into the
prompt.

## Daily report additions

Section E (Paper-Based OCR: today, month to date, cumulative), second-read table, Section F (reviewer accounts, fallback activity,
allowance), Section G (candidate Sami models and allowance), and a "cash versus subscription" table at the top of the financial
sections. A section whose source fails is left out with a note; the report still sends.
