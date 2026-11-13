using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>
/// Which credential funded an AI call.
/// <para>
/// - <c>Platform</c>: the platform's own provider key paid the call.<br/>
/// - <c>Byok</c>: the user's own key (OpenAI/Anthropic/OpenRouter/…) paid it.<br/>
/// - <c>PlatformFallback</c>: BYOK was attempted first but failed; platform
///   credits were used as fallback. Surfaced to the learner via a banner.<br/>
/// - <c>None</c>: the call was refused before any key was used
///   (kill-switch, quota-denied, ungrounded prompt, etc.).
/// </para>
/// See <c>docs/AI-USAGE-POLICY.md</c> §1 for the policy that decides this.
/// </summary>
public enum AiKeySource
{
    None = 0,
    Platform = 1,
    Byok = 2,
    PlatformFallback = 3,
}

/// <summary>
/// The assessment context a gateway call is made in. Used to enforce the
/// product rule: <b>in mock exams, Speaking and Writing must never be scored,
/// graded, or given feedback by AI</b> — they are marked by a human examiner.
/// <para>
/// - <c>None</c>: not an assessment call, or context not supplied (default).<br/>
/// - <c>Practice</c>: formative practice/coaching — AI assessment is allowed.<br/>
/// - <c>Mock</c>: an OET mock-exam section — the gateway hard-refuses any
///   Speaking/Writing scoring feature code (belt-and-suspenders backstop to the
///   pipeline-level branches). See <c>docs/AI-USAGE-POLICY.md</c>.
/// </para>
/// </summary>
public enum AiAssessmentContext
{
    None = 0,
    Practice = 1,
    Mock = 2,
}

/// <summary>
/// Final disposition of an AI call. Every call produces exactly one
/// <see cref="AiUsageRecord"/> regardless of outcome.
/// </summary>
public enum AiCallOutcome
{
    /// <summary>Provider returned a successful completion.</summary>
    Success = 0,
    /// <summary>Provider returned an error (4xx/5xx from the model vendor).</summary>
    ProviderError = 1,
    /// <summary>Call was refused by the gateway before any provider was contacted
    /// (quota, kill-switch, ungrounded prompt, disabled feature, etc.).</summary>
    GatewayRefused = 2,
    /// <summary>Call was cancelled by the caller before completion.</summary>
    Cancelled = 3,
    /// <summary>Call timed out waiting on the provider.</summary>
    Timeout = 4,
    /// <summary>Unexpected exception in platform code (bug). Alert-worthy.</summary>
    PlatformError = 5,
}

/// <summary>
/// Per-call audit + accounting row for the AI subsystem. One row per call,
/// regardless of whether the call succeeded, was denied, or errored.
///
/// <para>
/// This table is the foundation of:
/// <list type="bullet">
///   <item>Admin usage explorer (<c>/admin/ai-config/usage</c>).</item>
///   <item>Learner "AI credits used" dashboard widget.</item>
///   <item>Quota counters (aggregated per user per period).</item>
///   <item>Cost-vs-revenue analytics (aggregated per provider per day).</item>
///   <item>Anomaly detection (per-user daily vs trailing-7d median).</item>
/// </list>
/// </para>
///
/// <para>
/// Privacy: we do <b>not</b> persist full prompt or response bodies by default.
/// Hashes let us correlate retries and catch prompt-injection patterns without
/// retaining learner content. See <c>docs/AI-USAGE-POLICY.md</c> §8 for the
/// option that enables body retention with sampling + consent.
/// </para>
/// </summary>
[Index(nameof(UserId), nameof(CreatedAt))]
[Index(nameof(FeatureCode), nameof(CreatedAt))]
[Index(nameof(ProviderId), nameof(CreatedAt))]
[Index(nameof(AccountId), nameof(CreatedAt))]
[Index(nameof(CreatedAt))]
public class AiUsageRecord
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    /// <summary>Learner / admin / system user this call was made on behalf of.
    /// Nullable because some pre-auth paths (e.g. trial content generation)
    /// run without a user context.</summary>
    [MaxLength(64)]
    public string? UserId { get; set; }

    /// <summary>Auth-account FK where available. Lets admin explorer join to
    /// <see cref="ApplicationUserAccount"/> without guessing.</summary>
    [MaxLength(64)]
    public string? AuthAccountId { get; set; }

    /// <summary>Sponsor / organisation scope, if the learner is under a sponsorship.
    /// Null for individual learners.</summary>
    [MaxLength(64)]
    public string? TenantId { get; set; }

    /// <summary>Stable feature identifier — e.g. <c>writing.grade</c>,
    /// <c>conversation.reply</c>. Matches the feature-eligibility matrix in
    /// <c>docs/AI-USAGE-POLICY.md</c> §5. Never free text at call sites;
    /// call sites pass a constant from <c>AiFeatureCodes</c>.</summary>
    [MaxLength(64)]
    public string FeatureCode { get; set; } = default!;

    /// <summary>Provider ID that actually served the call (e.g.
    /// <c>digitalocean-serverless</c>, <c>openai-platform</c>, <c>anthropic</c>,
    /// <c>openrouter</c>, <c>mock</c>). Null if the call was refused.</summary>
    [MaxLength(64)]
    public string? ProviderId { get; set; }

    /// <summary>For multi-account providers (e.g. Copilot multi-PAT pool),
    /// the <see cref="AiProviderAccount.Id"/> that ultimately served the
    /// call. Null when the provider is single-credential or when the call
    /// was refused before account selection. Per Phase 3 invariant: this
    /// is the LAST account tried — failover hops are recorded in
    /// <see cref="FailoverTrace"/>, not as separate rows.</summary>
    [MaxLength(64)]
    public string? AccountId { get; set; }

    /// <summary>Compact human-readable failover trail when the provider
    /// retried across multiple accounts. Format
    /// <c>"primary:429 → backup:success"</c>. Null when no failover
    /// happened (single-shot call). Capped at 1024 chars; longer trails
    /// are truncated by the recorder.</summary>
    [MaxLength(1024)]
    public string? FailoverTrace { get; set; }

    /// <summary>Model identifier sent to the provider (e.g. <c>gpt-4o</c>,
    /// <c>claude-3-5-sonnet-latest</c>). Null if the call was refused.</summary>
    [MaxLength(128)]
    public string? Model { get; set; }

    /// <summary>Which credential funded this call. See <see cref="AiKeySource"/>.</summary>
    public AiKeySource KeySource { get; set; } = AiKeySource.None;

    /// <summary>Rulebook version stamped on the grounded prompt. Mirrors
    /// <c>AiGroundedPromptMetadata.RulebookVersion</c>.</summary>
    [MaxLength(32)]
    public string? RulebookVersion { get; set; }

    /// <summary>Prompt-template version — lets us correlate quality shifts to
    /// prompt changes in A/B rollouts.</summary>
    [MaxLength(64)]
    public string? PromptTemplateId { get; set; }

    /// <summary>SHA-256 (hex) of the system prompt. Never the raw text. Lets
    /// us detect drift without retaining content.</summary>
    [MaxLength(64)]
    public string? SystemPromptHash { get; set; }

    /// <summary>SHA-256 (hex) of the user message. See note above.</summary>
    [MaxLength(64)]
    public string? UserPromptHash { get; set; }

    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int TotalTokens => PromptTokens + CompletionTokens;

    /// <summary>Estimated cost in USD based on provider rate card at call time.
    /// Stored at the moment of the call so changing rate cards later does not
    /// rewrite history.</summary>
    public decimal CostEstimateUsd { get; set; }

    /// <summary>Final outcome — see <see cref="AiCallOutcome"/>.</summary>
    public AiCallOutcome Outcome { get; set; } = AiCallOutcome.Success;

    /// <summary>Short machine error code when <see cref="Outcome"/> != Success
    /// (e.g. <c>quota_exhausted</c>, <c>provider_429</c>, <c>ungrounded</c>,
    /// <c>kill_switch</c>, <c>byok_invalid</c>). Compact so it indexes cheaply.</summary>
    [MaxLength(64)]
    public string? ErrorCode { get; set; }

    /// <summary>One-line human reason for the outcome. Never a stack trace.</summary>
    [MaxLength(512)]
    public string? ErrorMessage { get; set; }

    /// <summary>End-to-end latency including retries, measured by the gateway.</summary>
    public int LatencyMs { get; set; }

    /// <summary>Number of retry attempts Polly / the provider loop made.</summary>
    public int RetryCount { get; set; }

    /// <summary>Resolver decision trace — which policy rule decided the
    /// credential source. Human readable, short, e.g.
    /// <c>"scoring-critical → platform-only"</c> or
    /// <c>"user.auto + byok valid → byok"</c>. Lets the admin explorer answer
    /// "why did this call route this way?" without replaying logic.</summary>
    [MaxLength(256)]
    public string? PolicyTrace { get; set; }

    /// <summary>Wall-clock time the call started.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Period key used for monthly/daily quota aggregation, e.g.
    /// <c>2026-04</c> for monthly, <c>2026-04-18</c> for daily. Denormalised
    /// so counter queries don't need date functions.</summary>
    [MaxLength(16)]
    public string PeriodMonthKey { get; set; } = default!;

    [MaxLength(16)]
    public string PeriodDayKey { get; set; } = default!;

    // Optional FK for admin explorer joins. Not required, because usage
    // records can exist for users whose accounts were later deleted.
    public ApplicationUserAccount? AuthAccount { get; set; }

    // ── W1 control-plane provenance (schema-only; all nullable, additive) ──
    // Backfilled by migration 20261103090000_ExtendAiUsageRecordProvenance for
    // historical rows. No call site sets these yet — the gateway keeps
    // recording exactly one AiUsageRecord per call exactly as before; a later
    // wave links each record to the AiOperation/AiOperationAttempt that
    // produced it and stops relying on estimated CostEstimateUsd alone.

    /// <summary>The <see cref="AiOperation"/> this record was produced by,
    /// once operations are wired up. Null for all pre-W1 rows and any call
    /// that still bypasses the control plane.</summary>
    [MaxLength(64)]
    public string? OperationId { get; set; }

    /// <summary>Which <see cref="AiOperationAttempt"/> (1-based) produced
    /// this record.</summary>
    public int? AttemptNumber { get; set; }

    /// <summary>Mirrors <see cref="AiOperationAttempt.ProviderInvoked"/> for
    /// records that originate from the control plane.</summary>
    public bool? ProviderInvoked { get; set; }

    /// <summary>Mirrors <see cref="AiOperationAttempt.ProviderRequestId"/>.</summary>
    [MaxLength(128)]
    public string? ProviderRequestId { get; set; }

    /// <summary>Mirrors <see cref="AiOperationAttempt.ProviderHttpStatus"/>.</summary>
    public int? ProviderHttpStatus { get; set; }

    /// <summary>Non-cached input tokens billed at the standard rate. Split
    /// out from <see cref="PromptTokens"/> once providers report cache
    /// read/write tokens separately, so historical totals stay comparable.</summary>
    public int? NormalInputTokens { get; set; }

    /// <summary>Non-cached output tokens billed at the standard rate.</summary>
    public int? NormalOutputTokens { get; set; }

    /// <summary>Tokens billed at the (higher) prompt-cache write rate.</summary>
    public int? CacheWriteTokens { get; set; }

    /// <summary>Tokens billed at the (lower) prompt-cache read rate.</summary>
    public int? CacheReadTokens { get; set; }

    /// <summary>Which billed-token pricing tier applied (e.g. <c>normal</c>,
    /// <c>cache_write</c>, <c>cache_read</c>, <c>mixed</c>).</summary>
    [MaxLength(32)]
    public string? BilledTokenClass { get; set; }

    /// <summary>Version tag of the rate card used to compute
    /// <see cref="CalculatedCostUsd"/>. Historical rows are backfilled with
    /// <c>legacy-pre-remediation</c> so a null value always means "never
    /// recalculated", never "used the current rate card".</summary>
    [MaxLength(32)]
    public string? PricingVersion { get; set; }

    /// <summary>Cost recomputed from actual billed token classes and
    /// <see cref="PricingVersion"/>, superseding the call-time
    /// <see cref="CostEstimateUsd"/> estimate once available.</summary>
    public decimal? CalculatedCostUsd { get; set; }

    /// <summary>Mirrors <see cref="AiOperationAttempt.RetryReason"/> for the
    /// attempt that produced this record.</summary>
    [MaxLength(64)]
    public string? RetryReason { get; set; }

    /// <summary>Mirrors <see cref="AiOperationAttempt.ErrorClass"/>.</summary>
    [MaxLength(64)]
    public string? ErrorClass { get; set; }
}

/// <summary>
/// Canonical feature codes. Call sites pass one of these constants into the
/// gateway. The set matches the feature-eligibility matrix in
/// <c>docs/AI-USAGE-POLICY.md</c> §5. Adding a new code here without updating
/// that matrix is a bug caught by <c>AiFeatureEligibilityTests</c>.
/// </summary>
public static class AiFeatureCodes
{
    // Scoring-critical (platform-only by default)
    public const string WritingGrade = "writing.grade";
    public const string WritingSampleScore = "writing.sample_score";
    /// <summary>One-time, per-task pre-generation of the reusable Writing Model
    /// Answer (admin-triggered, never called from the candidate submit path).
    /// Scoring-adjacent but not itself a score — see AiCredentialResolver.</summary>
    public const string WritingModelAnswerPregenerate = "writing.model_answer_pregenerate";
    /// <summary>Secondary reviewer of a primary Writing grade (provider-pinned to the Codex subscription
    /// route, never credit-debited, proposals applied only by the deterministic applier). Scoring-critical
    /// and platform-only — see WritingGradeReviewer and docs/AI-USAGE-POLICY.md.</summary>
    public const string WritingGradeReview = "writing.grade.review";
    public const string SpeakingGrade = "speaking.grade";
    /// <summary>Secondary reviewer of a Speaking grade (GPT-6.1 Sol on the Codex subscription route, pinned in code,
    /// bounded +-1 band per criterion, never credit-debited). Scoring-critical and platform-only.</summary>
    public const string SpeakingGradeReview = "speaking.grade.review";
    /// <summary>The acoustic half of Speaking grading: an OpenAI audio model listens to the candidate's
    /// recording and judges Intelligibility and fluency evidence. Scoring-critical and platform-only;
    /// pinned to the <c>openai-audio</c> provider row, never routed through the grade chain.</summary>
    public const string SpeakingAudioAssess = "speaking.audio_assess";
    public const string MockFullGrade = "mock.full_grade";

    // Non-scoring (BYOK-eligible)
    public const string WritingCoachSuggest = "writing.coach.suggest";
    public const string WritingCoachExplain = "writing.coach.explain";

    // ── Writing Module V2 (OET_WRITING_MODULE_PATHWAY.md §12 + §13) ──
    // Templates registered in WritingPromptTemplateRegistrar; every call site
    // MUST pass the matching constant via AiGatewayRequest.PromptTemplateId so
    // the AI usage explorer can correlate cost/quality with prompt version.
    // Routing tier (per spec §12.2):
    //   - Sonnet 4.6   → coach grading-adjacent + rewrite + scenario generation
    //   - Haiku 4.5    → coach + canon detect + drill grade + outline + paraphrase + ask
    //   - GPT-5.5 med  → independent appeal second-opinion
    //   - embed-3-small→ exemplar embedding
    public const string WritingCoachV1 = "writing.coach.v1";
    public const string WritingRewriteV1 = "writing.rewrite.v1";
    public const string WritingScenarioGenerateV1 = "writing.scenario.generate.v1";
    public const string WritingExemplarEmbedV1 = "writing.exemplar.embed.v1";
    public const string WritingAppealV1 = "writing.appeal.v1";
    public const string WritingCanonDetectV1 = "writing.canon.detect.v1";
    public const string WritingDrillGradeV1 = "writing.drill.grade.v1";
    public const string WritingOutlineV1 = "writing.outline.v1";
    public const string WritingParaphraseV1 = "writing.paraphrase.v1";
    public const string WritingAskV1 = "writing.ask.v1";

    public const string ConversationReply = "conversation.reply";
    public const string ConversationOpening = "conversation.opening";
    public const string PronunciationTip = "pronunciation.tip";
    public const string SummarisePassage = "summarise.passage";
    public const string VocabularyGloss = "vocabulary.gloss";

    // Recalls (vocabulary + spaced-repetition unified surface).
    // BYOK-eligible — non-scoring explanatory feedback.
    public const string RecallsMistakeExplain = "recalls.mistake_explain";
    public const string RecallsRevisionPlan = "recalls.revision_plan";

    // Mocks V2 — Wave 5 remediation plan AI personalisation.
    // Optional enrichment over the deterministic 7-day plan; classified as
    // non-scoring + BYOK-eligible (no candidate score is produced — the AI
    // only generates a personalised intro/summary string for the plan).
    public const string MockRemediationDraft = "mock.remediation_draft";

    // Pronunciation analysis (platform-only by default — scoring-critical)
    public const string PronunciationScore = "pronunciation.score";
    public const string PronunciationLinguisticScore = "pronunciation.linguistic.score.v1";
    public const string PronunciationFeedback = "pronunciation.feedback";

    // Conversation evaluation (platform-only — scoring-critical)
    public const string ConversationEvaluation = "conversation.evaluation";

    // Admin tooling (platform-only always)
    public const string AdminContentGeneration = "admin.content_generation";
    public const string AdminGrammarDraft = "admin.grammar_draft";
    public const string AdminPronunciationDraft = "admin.pronunciation_draft";
    public const string AdminVocabularyDraft = "admin.vocabulary_draft";
    public const string AdminConversationDraft = "admin.conversation_draft";
    public const string AdminListeningDraft = "admin.listening_draft";
    public const string AdminReadingDraft = "admin.reading_draft";
    public const string AdminWritingDraft = "admin.writing_draft";

    // Listening V2 admin tooling (platform-only — admin authoring assist).
    // Reserved up-front by PRD-LISTENING-V2.md §5.2 / §5.4 so that any future
    // AI-assisted skill-tag classification or transcript time-coding routes
    // through IAiGatewayService with grounding + IAiUsageRecorder, never
    // through a learner BYOK key. Manual tagging today; constants exist to
    // prevent the most common mission-critical drift (critic HIGH #4).
    public const string AdminListeningSkillTag = "admin.listening.skill_tag";
    public const string AdminListeningTranscriptSegment = "admin.listening.transcript_segment";

    // Listening script recovery (owner brief 21 Oct 2026): a paper whose Audio Script was never supplied gets its
    // script transcribed from the paper's own audio (Gemini) and cross-read by a second recogniser (Whisper). Direct
    // calls made by ListeningScriptTranscriptionService, never feature-routed, admin-batch budget class.
    public const string AdminListeningScriptTranscribe = "admin.listening.script_transcribe";

    // AI Assistant (multi-role conversational agent — Phases A–H)
    public const string AiAssistantAdmin = "ai_assistant.admin";
    public const string AiAssistantExpert = "ai_assistant.expert";
    public const string AiAssistantLearner = "ai_assistant.learner";

    // Reading Module — WS4 (learner-facing, non-scoring, BYOK-eligible)
    public const string ReadingExplanation = "reading.explanation.v1";
    public const string ReadingVocabularyCard = "reading.vocabulary.card";
    /// <summary>W9 — passage Q&amp;A is a distinct InteractiveLearning code so cost, limits, and cache do not collide with explanations.</summary>
    public const string ReadingPassageQna = "reading.passage_qna.v1";

    // Listening Module — learner-facing, post-submit, grounded advisory only.
    public const string ListeningExplanation = "listening.explanation.v1";

    // ── Live Class Recording AI Pipeline (Wave A2) ─────────────────
    // Platform-only — server-side background processing of class recordings.
    // No learner BYOK key applies: these calls run inside the background-job
    // processor after a class ends, and consume cached system prompts where
    // applicable (per the Zoom integration plan §14.1 / §14.3).

    /// <summary>Whisper Large-v3 audio-to-text on a class recording. No caching.</summary>
    public const string ClassRecordingTranscribe = "class.recording.transcribe.v1";

    /// <summary>Sonnet-4.6 summarisation of the transcript into JSON
    /// {summary, summaryAr, chapters, actionItems, keyTopics}. Cached system prompt.</summary>
    public const string ClassRecordingSummarize = "class.recording.summarize.v1";

    /// <summary>Sonnet-4.6 EN→AR translation of the AI summary. Cached system prompt.</summary>
    public const string ClassRecordingTranslate = "class.recording.translate.v1";

    /// <summary>Haiku-4.5 transcript Q&amp;A with per-session cached transcript chunks.</summary>
    public const string ClassAssistantQna = "class.assistant.qna.v1";

    /// <summary>Haiku-4.5 next-class recommendation after attendance / post-class email.</summary>
    public const string TutorRecommendation = "tutor.recommendation.v1";

    // ── Direct (non-gateway) AI calls — recorded for traceability ──────────
    // These codes are NOT in AiFeatureRouteResolver.KnownFeatureCodes because
    // they are not gateway-routable LLM features: OCR/STT have no chat route
    // and Listening Part A drives Mistral OCR + a forced-tool Claude call
    // directly. They exist purely so IDirectAiCallRecorder can stamp one
    // AiUsageRecord per call, surfacing them in /admin/ai-usage + ai-analytics.

    /// <summary>Mistral OCR pass for Listening Part A extraction.</summary>
    public const string OcrListeningPartA = "ocr.listening.parta";
    /// <summary>Mistral OCR fallback for scanned/native-text-poor content PDFs.</summary>
    public const string OcrContentPdfFallback = "ocr.content.pdf_fallback";
    /// <summary>Mistral OCR pass on a learner's handwritten Writing submission.</summary>
    public const string OcrWritingHandwriting = "ocr.writing.handwriting";
    /// <summary>Independent vision read of an uploaded handwritten Writing page (Paper-Based Writing, second read). Direct call, never gateway-routed.</summary>
    public const string OcrWritingVerifyRead = "ocr.writing.verify_read";
    /// <summary>Independent photo check of a handwritten Writing transcript against the page photographs (Paper-Based Writing, incident 10 Nov 2026). Direct call, never gateway-routed.</summary>
    public const string OcrWritingSourceCheck = "ocr.writing.source_check";
    /// <summary>Anthropic Claude manifest-structuring call in Listening Part A.</summary>
    public const string ListeningPartAExtract = "listening.parta.extract";
    /// <summary>Anthropic Claude per-gap AI marking of a Listening Part A attempt.</summary>
    public const string ListeningPartAScore = "listening.parta.score";
    /// <summary>Mistral OCR pass for Listening Part B/C extraction.</summary>
    public const string OcrListeningPartBC = "ocr.listening.partbc";
    /// <summary>Anthropic Claude answer-key structuring call in Listening Part B/C.</summary>
    public const string ListeningPartBCExtract = "listening.partbc.extract";
    /// <summary>Whisper speech-to-text for a Speaking attempt transcription.</summary>
    public const string SttSpeakingTranscribe = "stt.speaking.transcribe";
    /// <summary>Whisper speech-to-text for Pronunciation ASR scoring.</summary>
    public const string SttPronunciationTranscribe = "stt.pronunciation.transcribe";
    /// <summary>Whisper speech-to-text for Conversation ASR turns.</summary>
    public const string SttConversationTranscribe = "stt.conversation.transcribe";
    /// <summary>OpenAI-compatible embeddings generation (non-Claude).</summary>
    public const string EmbeddingsGenerate = "embeddings.generate";
    /// <summary>ElevenLabs text-to-speech for Listening extract audio (admin-triggered, AdminBatch). One usage row per real
    /// provider call, with the characters sent in the policy trace; audio served from the speech audio cache records nothing.</summary>
    public const string ListeningTtsSynthesize = "tts.listening.synthesize";
    /// <summary>AI Command Centre independent reviewer call (admin-triggered, AdminBatch): one isolated reviewer role per call, provider-pinned by the release
    /// bundle's review policy. One usage row per real provider call.</summary>
    public const string AiccReview = "admin.aicc.review";
    /// <summary>AI Command Centre content generation (case notes, model answers, scenarios ...). Admin-triggered, AdminBatch, behind its own
    /// switch and daily dollar cap. One usage row per real provider call.</summary>
    public const string AiccGenerate = "admin.aicc.generate";
    /// <summary>AI Command Centre simulations (simulated candidates and test conversations for Speaking scenarios). Admin-triggered, AdminBatch.</summary>
    public const string AiccSimulate = "admin.aicc.simulate";

    // ── General English Placement (GEPA) — direct rating calls ──────────────
    // Native placement engine (Services/Placement/Engine/PlacementRatingService). Placement is a
    // General English assessment with NO OET rulebook, so these two are direct calls (never
    // gateway-routed, not in AiFeatureRouteResolver.KnownFeatureCodes), exempt from rulebook
    // grounding (the "placement." prefix in AiFeaturePolicyDefaults) and platform-only (a learner
    // BYOK key must never serve them). The codes avoid the "grade"/"score" substrings on purpose:
    // they are indicative placement ratings, not OET scoring, so the budget-class heuristics land
    // on InteractiveLearning.

    /// <summary>Placement Speaking rating: DeepSeek V4.1 Flash (max reasoning; GLM-5.3 Flash as the second rater) rates the
    /// listening report of the candidate's recording against the placement rubric (provider row <c>opencode</c>). Direct call; a
    /// missing or failing provider holds the task for the automatic retry, never a fabricated rating.</summary>
    public const string PlacementSpeakingRate = "placement.speaking.rate";
    /// <summary>Placement Speaking listening step (owner order 2026-10-23): DeepSeek cannot hear audio, so MiMo V2.6 Flash
    /// (backup MiMo V2.5, provider row <c>opencode</c>) hears the recording first and returns a structured listening report
    /// (exact words, pauses, fillers, unclear words, intelligibility, pronunciation, delivery and fluency notes) that
    /// <see cref="PlacementSpeakingRate"/> then rates. Direct call, one usage row
    /// per physical call. The report is transient: it is never stored.</summary>
    public const string PlacementSpeakingListen = "placement.speaking.listen";
    /// <summary>Placement Writing rating: a text rating of the candidate's response against the placement rubric
    /// (provider row <c>opencode</c>, DeepSeek V4.1 Flash at max reasoning; GLM-5.3 Flash as the second rater). Direct call; a
    /// missing or failing provider holds the task for the automatic retry, never a fabricated rating.</summary>
    public const string PlacementWritingRate = "placement.writing.rate";

    // ── TypeSafe SystemOne (model "Jev") — direct judgment calls ────────────
    // Typed Choice/Noul/Score judgments (NO text generation) served by
    // Services/Ai/TypeSafe/TypeSafeJudgmentService through IDirectAiCallRecorder.
    // Jev is a judgment layer, never a grader: guard/route/verify/advisory only.
    // It must never override the rulebook-grounded gateway verdicts, the
    // deterministic WritingRuleEngine, or the GEPA placement engine. Codes
    // deliberately avoid "grade"/"score" substrings so the budget-class
    // heuristics (AiFeaturePolicyDefaults / AiBudgetClasses) both land on
    // InteractiveLearning — advisory signals must not eat the scoring budget.
    // Not in AiFeatureRouteResolver.KnownFeatureCodes (no chat route).

    /// <summary>Pre-gateway Writing submission guard: parallel Nouls for
    /// prompt-injection / rule-evasion / abusive or gibberish content.
    /// Negative gate only — it may block or flag, never auto-pass.</summary>
    public const string JevWritingGuard = "jev.writing.guard";

    /// <summary>Pre-gateway Writing request routing: Choice over
    /// grade / coach suggest / coach explain / sample-score (+ "unclear").
    /// Confidence-gated: low confidence falls back to the default path.</summary>
    public const string JevWritingRoute = "jev.writing.route";

    /// <summary>Post-gateway Writing citation verification: per finding,
    /// Choice supported / contradicted / not-in-evidence against the letter
    /// and the cited rule. Low-confidence or contradicted findings go to the
    /// tutor review queue instead of the learner.</summary>
    public const string JevWritingVerify = "jev.writing.verify";

    /// <summary>Post-gateway Writing advisory per-criterion signals (purpose,
    /// content, conciseness, genre, organisation, language) as parallel Score
    /// questions in one call. Combined with code-owned weights; display-only
    /// radar — never a grade input.</summary>
    public const string JevWritingCriteria = "jev.writing.criteria";

    /// <summary>Companion retrieval rerank: one Score per hybrid-search
    /// candidate (downstream of the entitlement prefilter) reorders evidence
    /// by semantic relevance to the query. Ordering-only, advisory — never a
    /// filter of record, never a grading path.</summary>
    public const string JevCompanionRerank = "jev.companion.rerank";

    /// <summary>Advisory judgment of the LEARNER's latest AI-patient
    /// role-play turn (stays-in-role / clinically-appropriate / unsafe
    /// Nouls, one parallel call). Informational only — never gates, scores,
    /// or ends a session.</summary>
    public const string JevConversationTurn = "jev.conversation.turn";

    public const string JevResponseVerify = "jev.response.verify";
    public const string JevDevelopmentTriage = "jev.development.triage";

    /// <summary>Writing pass/fail cross-check: one Noul "does this letter reach
    /// OET grade B" next to the grader's verdict. A flip goes to tutor review;
    /// code keeps the 350/500 threshold. Advisory only.</summary>
    public const string JevWritingOutcome = "jev.writing.outcome";

    /// <summary>Writing helper routing: Choice of what a learner paragraph needs
    /// (purpose / structure / length / style / none) so a code-owned hint can be
    /// used or the coach LLM call skipped when nothing is needed.</summary>
    public const string JevWritingCoachNeed = "jev.writing.coachneed";

    /// <summary>Conversation evaluation cross-check: per-criterion Score and an
    /// ASR-artifact-vs-candidate-error Choice. Advisory only.</summary>
    public const string JevConversationCrosscheck = "jev.conversation.crosscheck";

    /// <summary>Pronunciation word-level Choice for the text-only refinement path.
    /// Acoustic truth stays with Azure / Gemini audio. Advisory only.</summary>
    public const string JevPronunciationWords = "jev.pronunciation.words";

    /// <summary>Writing Model Answer semantic review: parallel Nouls over the
    /// checklist (admin authoring tool, AdminBatch). Replaces the paid free-text
    /// semantic validator when explicitly enabled by the owner.</summary>
    public const string JevWritingModelReview = "jev.writing.modelreview";

    /// <summary>Listening Part A per-gap advisory verdict (Choice per gap) for the
    /// expert review surface. Never changes IsCorrect or any mark.</summary>
    public const string JevListeningGaps = "jev.listening.gaps";

    /// <summary>Mock report weakness ranking: Choice/Score over the closed
    /// remediation catalogue. Text is rendered from templates; no pass claims.</summary>
    public const string JevMockWeakness = "jev.mock.weakness";

    /// <summary>Answer-key dispute triage for the tutor queue (AdminBatch).
    /// Annotates only; marks change solely through the existing tutor recalc.</summary>
    public const string JevAnswerKeyTriage = "jev.answerkey.triage";

    /// <summary>Content extraction verification for admin drafts (AdminBatch):
    /// key-support Choice and OCR-corruption Noul. Humans still approve.</summary>
    public const string JevExtractionVerify = "jev.extraction.verify";

    /// <summary>Writing finding classification: per AI finding, Choice of the
    /// OET criterion plus severity / valid-alternative Nouls. Advisory only.</summary>
    public const string JevWritingFindings = "jev.writing.findings";

    /// <summary>Speaking pre-grade readiness Nouls (on-task / not gibberish /
    /// not injection) over the transcript. Negative flag only, never skips or
    /// reroutes the pinned Max grade.</summary>
    public const string JevSpeakingReadiness = "jev.speaking.readiness";

    /// <summary>Speaking post-grade cross-check: per-criterion Score and
    /// quote-support Choice beside the grader's result. Divergence lowers the
    /// confidence band and queues tutor review; never changes a number.</summary>
    public const string JevSpeakingCrosscheck = "jev.speaking.crosscheck";
    // ── AI Learning Companion (persona "Sami") — Stage 1 ───────────────────
    // Learner-facing grounded OET mentor. See docs/ai-learning-companion/.
    // All three are NON-SCORING but PLATFORM-ONLY: the companion reads learner
    // performance history, entitlements and credit state, so a learner-supplied
    // BYOK key must never see that context. This mirrors the privacy reasoning
    // already applied to conversation.reply and writing.coach.* in
    // docs/AI-USAGE-POLICY.md §5, and is enforced by
    // AiCredentialResolver.PlatformOnlyFeatures (locked by AiFeatureEligibilityTests).

    /// <summary>Companion conversational turn: grounded, cited, entitlement-filtered.</summary>
    public const string CompanionChat = "companion.chat.v1";

    /// <summary>Companion knowledge retrieval (embedding + hybrid search over approved sources).</summary>
    public const string CompanionRetrieval = "companion.retrieval.v1";

    /// <summary>Companion typed platform action proposal/execution (server-resolved targets only).</summary>
    public const string CompanionAction = "companion.action.v1";

    // Catch-all for calls that pre-date feature classification. Tolerated only
    // during the Slice 1 rollout; future slices will validate against this set.
    public const string Unclassified = "unclassified";
}
