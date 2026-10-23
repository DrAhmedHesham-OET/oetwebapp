namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI leftovers (wave 2): the code-only numbers that were still left in Services/Ai, Services/AiPipeline, Services/AiAssistant
/// and Services/AiReporting after wave 1. Every default equals the value the code carried before. None of these is a token
/// quota or an order/Max rule: they are time boxes, batch sizes, per-call caps, probe budgets and report thresholds.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiLeft = "AI leftovers";
    private const string AreaAiLeftJev = "TypeSafe / Jev limits";

    // ── Jev (TypeSafe) time boxes and per-call caps. Each surface is default OFF; these bound it once it is on. ──────

    public static readonly Tunable<int> AiLeftJevBaseBackoffMs = Int(
        "ai.typesafe.base_backoff_ms", AreaAiLeftJev, "Jev retry back-off start",
        "Wait before the first retry of a rate-limited Jev call when the provider gives no Retry-After. It doubles on each further retry, up to 16 times this value.",
        500, 50, 10000, "milliseconds");

    public static readonly Tunable<int> AiLeftJevAnswerKeyTimeBoxSeconds = Int(
        "ai.typesafe.answer_key_time_box_seconds", AreaAiLeftJev, "Jev answer-key triage time box",
        "Wall-clock cap for the one Jev call that triages answer-key reports; the admin queue waits at most this long.",
        5, 1, 120, "seconds");

    public static readonly Tunable<int> AiLeftJevAnswerKeyMaxReports = Int(
        "ai.typesafe.answer_key_max_reports", AreaAiLeftJev, "Jev answer-key triage: reports per call",
        "Answer-key reports judged in one Jev call (bounds the state well under the Jev context cap).",
        6, 1, 50, "reports");

    public static readonly Tunable<int> AiLeftJevAnswerKeyMaxEvidenceChars = Int(
        "ai.typesafe.answer_key_max_evidence_chars", AreaAiLeftJev, "Jev answer-key triage: longest evidence",
        "Evidence longer than this is dropped rather than truncated: Jev never judges against a partial source.",
        8000, 500, 60000, "characters");

    public static readonly Tunable<double> AiLeftJevAnswerKeyPrioritiseThreshold = Decimal(
        "ai.typesafe.answer_key_prioritise_threshold", AreaAiLeftJev, "Jev answer-key triage: prioritise at",
        "Equivalence probability needed (with a confident dispute cause) before a report is prioritised in the admin queue.",
        0.75, 0, 1);

    public static readonly Tunable<int> AiLeftJevConversationTimeBoxSeconds = Int(
        "ai.typesafe.conversation_time_box_seconds", AreaAiLeftJev, "Jev conversation cross-check time box",
        "Wall-clock cap for the conversation evaluation cross-check call.",
        3, 1, 120, "seconds");

    public static readonly Tunable<double> AiLeftJevLowAsrConfidence = Decimal(
        "ai.typesafe.low_asr_confidence", AreaAiLeftJev, "Jev conversation: low ASR confidence",
        "Learner turns whose speech-recognition confidence is below this are asked about in the cross-check.",
        0.80, 0, 1);

    public static readonly Tunable<int> AiLeftJevMaxFlaggedTurns = Int(
        "ai.typesafe.max_flagged_turns", AreaAiLeftJev, "Jev conversation: turns asked about",
        "Most low-confidence learner turns sent to Jev in one conversation cross-check.",
        6, 1, 30, "turns");

    public static readonly Tunable<int> AiLeftJevTranscriptMaxChars = Int(
        "ai.typesafe.transcript_max_chars", AreaAiLeftJev, "Jev Speaking / conversation: longest transcript",
        "A transcript longer than this makes the Speaking advisory and the conversation cross-check decline (the existing path runs). Keeps the state well under the Jev context cap.",
        12000, 1000, 80000, "characters");

    public static readonly Tunable<int> AiLeftJevExtractionTimeBoxSeconds = Int(
        "ai.typesafe.extraction_time_box_seconds", AreaAiLeftJev, "Jev extraction verify time box",
        "Wall-clock cap for all Jev calls of one extraction draft (chunks run in parallel under it).",
        5, 1, 120, "seconds");

    public static readonly Tunable<int> AiLeftJevExtractionItemsPerCall = Int(
        "ai.typesafe.extraction_items_per_call", AreaAiLeftJev, "Jev extraction verify: items per call",
        "Items per Jev call; every call re-pays the key text, so keep chunks few but bounded.",
        14, 1, 100, "items");

    public static readonly Tunable<int> AiLeftJevExtractionMaxKeyChars = Int(
        "ai.typesafe.extraction_max_key_chars", AreaAiLeftJev, "Jev extraction verify: longest answer key",
        "A longer answer key is skipped rather than truncated: Jev never judges support against a partial key.",
        16000, 1000, 100000, "characters");

    public static readonly Tunable<double> AiLeftJevExtractionOcrFlagThreshold = Decimal(
        "ai.typesafe.extraction_ocr_flag_threshold", AreaAiLeftJev, "Jev extraction verify: OCR corruption flag",
        "OCR-corruption probability at or above which an extracted item is flagged.",
        0.75, 0, 1);

    public static readonly Tunable<int> AiLeftJevListeningGapTimeBoxSeconds = Int(
        "ai.typesafe.listening_gap_time_box_seconds", AreaAiLeftJev, "Jev Listening gap verdict time box",
        "Wall-clock cap for the one Jev call that judges Listening Part A gaps.",
        3, 1, 120, "seconds");

    public static readonly Tunable<int> AiLeftJevListeningMaxGaps = Int(
        "ai.typesafe.listening_max_gaps", AreaAiLeftJev, "Jev Listening gap verdict: gaps per call",
        "Part A has at most 24 gaps; more than this is unexpected, so the advisory declines and the existing path runs.",
        30, 1, 200, "gaps");

    public static readonly Tunable<int> AiLeftJevMockWeaknessTimeBoxSeconds = Int(
        "ai.typesafe.mock_weakness_time_box_seconds", AreaAiLeftJev, "Jev mock weakness time box",
        "Wall-clock cap for the mock weakness ranking call.",
        3, 1, 120, "seconds");

    public static readonly Tunable<int> AiLeftJevMockWeaknessMaxTags = Int(
        "ai.typesafe.mock_weakness_max_tags", AreaAiLeftJev, "Jev mock weakness: tags shown",
        "Most weaknesses ranked and shown in one mock report.",
        3, 1, 10, "tags");

    public static readonly Tunable<double> AiLeftJevMockWeaknessMinScore = Decimal(
        "ai.typesafe.mock_weakness_min_score", AreaAiLeftJev, "Jev mock weakness: least score reported",
        "A weakness must reach this position on the 0 to 3 evidence scale (between slight and clear) to be reported.",
        1.5, 0, 3);

    public static readonly Tunable<int> AiLeftJevSpeakingTimeBoxSeconds = Int(
        "ai.typesafe.speaking_time_box_seconds", AreaAiLeftJev, "Jev Speaking advisory time box",
        "Wall-clock cap for one Speaking readiness or cross-check Jev call. Callers wait at most this long.",
        3, 1, 120, "seconds");

    public static readonly Tunable<int> AiLeftJevDevelopmentMaxInputChars = Int(
        "ai.typesafe.development_max_input_chars", AreaAiLeftJev, "Jev owner console triage: longest message",
        "An owner message longer than this is scrubbed to this length before it is triaged.",
        20000, 1000, 100000, "characters");

    public static readonly Tunable<int> AiLeftJevWritingCoachTimeBoxSeconds = Int(
        "ai.typesafe.writing_coach_time_box_seconds", AreaAiLeftJev, "Jev Writing helper time box",
        "Wall-clock cap for the Writing coach need-routing call. A coach hint is latency-sensitive.",
        3, 1, 120, "seconds");

    public static readonly Tunable<int> AiLeftJevWritingCoachMinDraftChars = Int(
        "ai.typesafe.writing_coach_min_draft_chars", AreaAiLeftJev, "Jev Writing helper: shortest draft asked about",
        "Drafts shorter than this are never asked about: a near-empty draft always needs coaching.",
        40, 1, 2000, "characters");

    public static readonly Tunable<int> AiLeftJevWritingCoachMaxDraftChars = Int(
        "ai.typesafe.writing_coach_max_draft_chars", AreaAiLeftJev, "Jev Writing helper: longest draft sent",
        "Drafts longer than this are truncated before Jev sees them (bounds the state well under the Jev token cap).",
        6000, 500, 40000, "characters");

    public static readonly Tunable<int> AiLeftJevModelReviewTimeBoxSeconds = Int(
        "ai.typesafe.model_review_time_box_seconds", AreaAiLeftJev, "Jev Model Answer review time box",
        "Wall-clock cap for the Model Answer review call (admin batch path, not learner-facing).",
        60, 5, 600, "seconds");

    public static readonly Tunable<int> AiLeftJevModelReviewMaxStateChars = Int(
        "ai.typesafe.model_review_max_state_chars", AreaAiLeftJev, "Jev Model Answer review: largest input",
        "Task, case notes and letter together. Over this the review is skipped (unavailable), never run on truncated notes. Keep it well under the 32k-token Jev cap.",
        60000, 5000, 110000, "characters");

    public static readonly Tunable<int> AiLeftJevRerankMaxCandidates = Int(
        "ai.typesafe.rerank_max_candidates", AreaAiLeftJev, "Jev Sami rerank: candidates per call",
        "Hard cap on reranked candidates per call (one parallel question each). Candidates beyond the cap keep their hybrid ordering.",
        16, 1, 64, "candidates");

    // ── Everything else left in Services/Ai, AiPipeline, AiAssistant and AiReporting ─────────────────────────────────

    public static readonly Tunable<int> AiLeftInFlightRetryAfterSeconds = Int(
        "ai.in_flight_retry_after_seconds", AreaAiLeft, "Retry-After for a duplicate in-flight AI call",
        "Seconds a client is told to wait when its request lost the race to an identical request that is still running.",
        5, 1, 300, "seconds");

    public static readonly Tunable<int> AiLeftCoordinatorPollMs = Int(
        "ai.coordinator_poll_ms", AreaAiLeft, "Duplicate-wait poll interval",
        "How often a duplicate AI request checks whether the identical in-flight request has finished. Together with the attempts below it bounds the wait (default 100 ms x 40 = about 4 seconds).",
        100, 10, 2000, "milliseconds");

    public static readonly Tunable<int> AiLeftCoordinatorPollAttempts = Int(
        "ai.coordinator_poll_attempts", AreaAiLeft, "Duplicate-wait poll attempts",
        "How many times a duplicate AI request checks for the original to finish before it is told the work already exists.",
        40, 1, 600, "checks");

    public static readonly Tunable<int> AiLeftBudgetRetryDelayMs = Int(
        "ai.budget_retry_delay_ms", AreaAiLeft, "Budget store retry delay",
        "Base wait (multiplied by the attempt number) before a transient AI budget store failure is retried. 0 retries immediately.",
        25, 0, 2000, "milliseconds");

    public static readonly Tunable<IReadOnlyList<string>> AiLeftBudgetAlertLadderPct = Csv(
        "ai.budget_alert_ladder_pct", AreaAiLeft, "AI budget alert ladder",
        "Comma-separated percentages of an AI dollar budget used at which one admin alert fires per period. Whole numbers from 1 to 1000; an unusable list falls back to 50,75,90,100.",
        "50,75,90,100");

    public static readonly Tunable<int> AiLeftOcrMaxRetries = Int(
        "ai.ocr_max_retries", AreaAiLeft, "OCR retries",
        "How many times a Mistral OCR call is retried after HTTP 429, 502, 503 or 504 before it fails.",
        2, 0, 6, "retries");

    public static readonly Tunable<double> AiLeftOcrRetryBackoffSeconds = Decimal(
        "ai.ocr_retry_backoff_seconds", AreaAiLeft, "OCR retry wait step",
        "Wait before OCR retry n is this value times n when the provider gives no Retry-After.",
        1.5, 0, 30, "seconds");

    public static readonly Tunable<int> AiLeftOcrRetryCapSeconds = Int(
        "ai.ocr_retry_cap_seconds", AreaAiLeft, "OCR longest retry wait",
        "Any OCR retry wait (including a provider Retry-After) is capped to this.",
        4, 1, 120, "seconds");

    public static readonly Tunable<double> AiLeftOcrCostPerPageUsd = Decimal(
        "ai.ocr_cost_per_page_usd", AreaAiLeft, "OCR cost estimate per page",
        "USD per page used to meter the OCR budget until a price row exists. It is also the least cost booked for one OCR call.",
        0.001, 0, 1, "USD per page");

    public static readonly Tunable<int> AiLeftJevPinProbeDelaySeconds = Int(
        "ai.typesafe.pin_probe_delay_seconds", AreaAiLeft, "Jev model-pin check start delay",
        "Seconds after startup before the one-off check that the pinned Jev model still exists (waits for the admin switches to load).",
        30, 0, 3600, "seconds");

    public static readonly Tunable<int> AiLeftBenchMaxTokens = Int(
        "ai.bench.max_tokens", AreaAiLeft, "Route benchmark: max_tokens",
        "The max_tokens request parameter sent on every route benchmark case.",
        900, 100, 16000, "tokens");

    public static readonly Tunable<int> AiLeftScheduleRetryWindowMinutes = Int(
        "ai.schedule.retry_window_minutes", AreaAiLeft, "Scheduled change retry window",
        "A scheduled order change that cannot be applied yet (for example its provider row is not seeded for a few seconds after a deploy) is retried this long before it is recorded as failed.",
        15, 1, 1440, "minutes");

    public static readonly Tunable<int> AiLeftScheduleListMax = Int(
        "ai.schedule.list_max", AreaAiLeft, "Scheduled changes listed",
        "Most scheduled order changes the AI Pipelines page lists (newest first).",
        100, 10, 1000, "changes");

    public static readonly Tunable<int> AiLeftScheduleMinLeadMinutes = Int(
        "ai.schedule.min_lead_minutes", AreaAiLeft, "Scheduled change minimum lead",
        "A scheduled order change must be at least this far in the future (otherwise use Save order).",
        1, 0, 1440, "minutes");

    public static readonly Tunable<int> AiLeftCodexTokenExpiringSoonDays = Int(
        "ai.codex_token.expiring_soon_days", AreaAiLeft, "Codex token expiring warning",
        "A pasted Codex access token shows as expiring this many days before it runs out.",
        14, 1, 90, "days");

    public static readonly Tunable<int> AiLeftCodexTokenFallbackWriteGapMinutes = Int(
        "ai.codex_token.fallback_write_gap_minutes", AreaAiLeft, "Codex token fallback note spacing",
        "Least time between two stored notes that an account fell back to the device login.",
        5, 1, 1440, "minutes");

    public static readonly Tunable<int> AiLeftCodexTokenServedWriteGapMinutes = Int(
        "ai.codex_token.served_write_gap_minutes", AreaAiLeft, "Codex token last-served spacing",
        "Least time between two stored stamps that a token served a call.",
        5, 1, 1440, "minutes");

    public static readonly Tunable<int> AiLeftLiveVoiceRefreshSeconds = Int(
        "ai.live_voice_refresh_seconds", AreaAiLeft, "Live voice order reload interval",
        "How often each process re-reads the saved live-voice provider order (reading only; the order is still written only from the AI Pipelines page).",
        5, 1, 300, "seconds");

    public static readonly Tunable<double> AiLeftReviewerWritingSignificantDelta = Decimal(
        "ai.reviewer_writing_significant_delta", AreaAiLeft, "Reviewer report: Writing significant change",
        "Reviewer-versus-grader scaled-score change (0-500 scale) counted as significant in the reviewer performance report.",
        25, 1, 500, "points");

    public static readonly Tunable<double> AiLeftReviewerSpeakingSignificantDelta = Decimal(
        "ai.reviewer_speaking_significant_delta", AreaAiLeft, "Reviewer report: Speaking significant change",
        "Reviewer-versus-grader raw-score change counted as significant in the reviewer performance report.",
        0.5, 0.1, 10, "points");

    public static readonly Tunable<int> AiLeftReviewerRowCap = Int(
        "ai.report.reviewer_row_cap", AreaAiLeft, "Reviewer report: rows scanned",
        "Most reviewer runs read for one reviewer performance or monitoring view. Newest first; older rows beyond the cap are left out of the view.",
        50000, 1000, 1000000, "rows");

    public static readonly Tunable<int> AiLeftLiveSessionRowCap = Int(
        "ai.report.live_session_row_cap", AreaAiLeft, "Live voice cost report: rows scanned",
        "Most live-voice session records read per cost or overview view. Newest first.",
        20000, 1000, 500000, "rows");

    public static readonly Tunable<int> AiLeftMonitorUsageRowCap = Int(
        "ai.monitor.usage_row_cap", AreaAiLeft, "AI monitoring: usage rows scanned",
        "Most AI usage rows the OCR and Sami monitoring views read for the selected window. Newest first.",
        100000, 1000, 1000000, "rows");

    public static readonly Tunable<int> AiLeftMonitorOcrAttemptRowCap = Int(
        "ai.monitor.ocr_attempt_row_cap", AreaAiLeft, "AI monitoring: paper attempts scanned",
        "Most Paper-Based Writing attempts the OCR monitoring view reads for the selected window.",
        20000, 1000, 500000, "rows");

    public static readonly Tunable<int> AiLeftMonitorTopErrorsShown = Int(
        "ai.monitor.top_errors_shown", AreaAiLeft, "AI monitoring: error lines shown",
        "Most distinct OCR error lines listed on the monitoring page.",
        25, 1, 200, "lines");

    public static readonly Tunable<int> AiLeftMonitorHeldRowCap = Int(
        "ai.monitor.held_row_cap", AreaAiLeft, "AI monitoring: held letters scanned",
        "Most held Paper-Based letters read when computing how long they have waited.",
        1000, 10, 100000, "rows");

    public static readonly Tunable<int> AiLeftMonitorAbnormalShown = Int(
        "ai.monitor.abnormal_reviews_shown", AreaAiLeft, "AI monitoring: abnormal reviews listed",
        "Most abnormal reviewer runs listed on the monitoring page.",
        10, 1, 100, "reviews");

    public static readonly Tunable<int> AiLeftAssistantMaxPdfMb = Int(
        "ai.assistant.max_pdf_mb", AreaAiLeft, "Assistant: PDF size",
        "Largest PDF a user may attach to an assistant conversation.",
        20, 1, 200, "MB");

    public static readonly Tunable<int> AiLeftAssistantMaxPdfPages = Int(
        "ai.assistant.max_pdf_pages", AreaAiLeft, "Assistant: PDF pages",
        "A PDF with more pages than this is refused (the user is asked to upload the part they need).",
        400, 1, 5000, "pages");

    public static readonly Tunable<int> AiLeftAssistantMaxCharsPerPage = Int(
        "ai.assistant.max_chars_per_page", AreaAiLeft, "Assistant: text kept per PDF page",
        "Characters kept from each page of an attached PDF (a scanned page that was read by OCR uses the total limit instead).",
        20000, 1000, 200000, "characters");

    public static readonly Tunable<int> AiLeftAssistantMaxTotalChars = Int(
        "ai.assistant.max_total_chars", AreaAiLeft, "Assistant: text kept per PDF",
        "Characters kept from one attached PDF in total.",
        1500000, 10000, 10000000, "characters");

    public static readonly Tunable<int> AiLeftAssistantMaxDocuments = Int(
        "ai.assistant.max_documents", AreaAiLeft, "Assistant: documents per conversation",
        "Documents one conversation may hold, and the most shown to the model on one turn. Kept equal on purpose: a document the model is never shown must not be accepted.",
        3, 1, 10, "documents");

    public static readonly Tunable<int> AiLeftAssistantDocumentCharBudget = Int(
        "ai.assistant.document_char_budget", AreaAiLeft, "Assistant: document text shown per turn",
        "Characters of document text given to the model on one turn across all attached documents (about 9,000 tokens at the default).",
        36000, 2000, 300000, "characters");

    public static readonly Tunable<int> AiLeftAssistantMaxPageChars = Int(
        "ai.assistant.max_page_chars", AreaAiLeft, "Assistant: text shown per page",
        "Characters of one page shown to the model when a page is selected (a single-page or scanned document may use the whole budget).",
        6000, 500, 100000, "characters");

    public static readonly Tunable<int> AiLeftAssistantMaxOutlinePages = Int(
        "ai.assistant.max_outline_pages", AreaAiLeft, "Assistant: outline pages",
        "Most pages listed in the outline the model sees for a long document.",
        150, 10, 2000, "pages");

    public static readonly Tunable<int> AiLeftAssistantMaxForcedPages = Int(
        "ai.assistant.max_forced_pages", AreaAiLeft, "Assistant: pages read on request",
        "Most pages shown when a user asks for specific pages of a document.",
        12, 1, 100, "pages");

    public static readonly Tunable<int> AiLeftAssistantSendTimeoutSeconds = Int(
        "ai.assistant.send_timeout_seconds", AreaAiLeft, "Assistant: live delivery timeout",
        "One live event to the browser is abandoned after this long, so a frozen background tab cannot hold the whole stream. The stored thread is always authoritative.",
        10, 1, 300, "seconds");

    public static readonly Tunable<int> AiLeftAssistantFoldedDocumentMaxChars = Int(
        "ai.assistant.folded_document_max_chars", AreaAiLeft, "Assistant: document text folded into one prompt",
        "Ceiling on attached-document text added to one provider prompt (the orchestrator already budgets what it hands over, so this is only a backstop).",
        64000, 1000, 500000, "characters");

    public static readonly Tunable<int> AiLeftComparisonRetainedRuns = Int(
        "ai.compare.retained_runs", AreaAiLeft, "Provider comparison: runs kept",
        "Most provider-comparison runs kept in memory; the oldest are dropped first.",
        20, 1, 200, "runs");

    public static readonly Tunable<int> AiLeftComparisonExcerptChars = Int(
        "ai.compare.excerpt_chars", AreaAiLeft, "Provider comparison: answer excerpt",
        "Characters of each model answer kept on the comparison panel.",
        6000, 500, 60000, "characters");

    public static readonly Tunable<int> AiLeftComparisonCallTimeoutSeconds = Int(
        "ai.compare.call_timeout_seconds", AreaAiLeft, "Provider comparison: call timeout",
        "Time one comparison call may take. Browser-backed routes can be slow; a timeout is reported as such, never as a score.",
        120, 10, 900, "seconds");

    public static readonly Tunable<int> AiLeftComparisonMaxAudioMb = Int(
        "ai.compare.max_audio_mb", AreaAiLeft, "Provider comparison: audio size",
        "Largest audio clip accepted by the provider comparison.",
        15, 1, 100, "MB");

    public static readonly Tunable<int> AiLeftOpenCodeCheckConcurrency = Int(
        "ai.opencode_check.concurrency", AreaAiLeft, "OpenCode live check: parallel models",
        "How many models the OpenCode Go live check measures at once.",
        3, 1, 16, "models");

    public static readonly Tunable<int> AiLeftOpenCodeCheckProbeMaxTokens = Int(
        "ai.opencode_check.probe_max_tokens", AreaAiLeft, "OpenCode live check: probe max_tokens",
        "The max_tokens request parameter of the live check probe calls.",
        2048, 256, 32768, "tokens");

    public static readonly Tunable<int> AiLeftToolQueryMaxRows = Int(
        "ai.tools.query_max_rows", AreaAiLeft, "Admin assistant: query rows",
        "Most rows the admin assistant database query tool returns.",
        100, 1, 10000, "rows");

    public static readonly Tunable<int> AiLeftToolQueryTimeoutSeconds = Int(
        "ai.tools.query_timeout_seconds", AreaAiLeft, "Admin assistant: query timeout",
        "Time one admin assistant database query may take.",
        15, 1, 300, "seconds");

    public static readonly Tunable<int> AiLeftToolReadMaxLines = Int(
        "ai.tools.read_max_lines", AreaAiLeft, "Admin assistant: lines per file read",
        "Most lines the file read tool returns in one call.",
        500, 10, 20000, "lines");

    public static readonly Tunable<int> AiLeftToolCommandDefaultTimeoutSeconds = Int(
        "ai.tools.command_default_timeout_seconds", AreaAiLeft, "Admin assistant: command timeout",
        "Time an allow-listed command may take when the assistant does not ask for a timeout (the tool still caps any request at 120 seconds).",
        60, 1, 120, "seconds");

    public static readonly Tunable<int> AiLeftToolCommandOutputMaxChars = Int(
        "ai.tools.command_output_max_chars", AreaAiLeft, "Admin assistant: command output size",
        "Characters of command output returned to the assistant; the rest is marked truncated.",
        8000, 500, 200000, "characters");

    public static readonly Tunable<int> AiLeftToolGitOutputMaxChars = Int(
        "ai.tools.git_output_max_chars", AreaAiLeft, "Admin assistant: git output size",
        "Characters of git output returned to the assistant; the rest is marked truncated.",
        8000, 500, 200000, "characters");

    public static readonly Tunable<int> AiLeftToolListMaxEntries = Int(
        "ai.tools.list_max_entries", AreaAiLeft, "Admin assistant: directory entries",
        "Most entries one directory listing returns.",
        200, 10, 5000, "entries");

    public static readonly Tunable<int> AiLeftToolSearchDefaultResults = Int(
        "ai.tools.search_default_results", AreaAiLeft, "Admin assistant: code search results",
        "Matches a code search returns when the assistant does not ask for a number (the tool still caps any request at 50).",
        20, 1, 50, "results");

    public static readonly Tunable<int> AiLeftToolWebDefaultResults = Int(
        "ai.tools.web_default_results", AreaAiLeft, "Admin assistant: web search results",
        "Results a web search returns when the assistant does not ask for a number (the tool still caps any request at 10).",
        5, 1, 10, "results");

    public static readonly Tunable<int> AiLeftToolBreakerFailures = Int(
        "ai.tools.breaker_failures", AreaAiLeft, "Assistant tool breaker: failures",
        "Consecutive failures of one assistant tool before its circuit opens. Note: the older Runtime Settings circuit-breaker fields are not read by this breaker.",
        5, 1, 100, "failures");

    public static readonly Tunable<int> AiLeftToolBreakerProbes = Int(
        "ai.tools.breaker_probes", AreaAiLeft, "Assistant tool breaker: probes to close",
        "Successful probe calls needed to close an open assistant tool circuit.",
        3, 1, 20, "probes");

    public static readonly Tunable<int> AiLeftToolBreakerHalfOpenSeconds = Int(
        "ai.tools.breaker_half_open_seconds", AreaAiLeft, "Assistant tool breaker: open time",
        "How long an assistant tool circuit stays open before one probe call is allowed.",
        60, 5, 3600, "seconds");

    public static readonly Tunable<int> AiLeftToolMaxMutationsPerMinute = Int(
        "ai.tools.max_mutations_per_minute", AreaAiLeft, "Admin assistant: writes per minute",
        "Most file writes or other changes one admin may make through the assistant per minute.",
        10, 1, 1000, "per minute");

    public static readonly Tunable<int> AiLeftBackupCleanupDays = Int(
        "ai.tools.backup_cleanup_days", AreaAiLeft, "Assistant file backups kept",
        "File backups older than this are removed when backups are listed. Note: the Runtime Settings backup-retention field is not read by this clean-up.",
        30, 1, 3650, "days");

    public static readonly Tunable<int> AiLeftReportFailingProviderMinCalls = Int(
        "ai.report.failing_provider_min_calls", AreaAiLeft, "Cost report: failure alert minimum calls",
        "A provider needs at least this many calls in the report period before a high failure rate is flagged.",
        10, 1, 10000, "calls");

    public static readonly Tunable<double> AiLeftReportFailingProviderPct = Decimal(
        "ai.report.failing_provider_pct", AreaAiLeft, "Cost report: failure alert rate",
        "Failure rate at or above which the daily cost report flags a provider.",
        20, 1, 100, "%");

    // <<END-AI-LEFT>>
}
