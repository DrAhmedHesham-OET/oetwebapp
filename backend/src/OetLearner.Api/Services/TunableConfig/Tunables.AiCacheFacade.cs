namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Gateway result cache (owner programme 2026-10-24): an allow-listed content-hash cache for deterministic, non-grading features that go through the AI gateway, and the Jev response-review skip list. One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaAiGatewayCache = "AI gateway result cache";
    private const string AreaAiResponseReview = "AI response review";

    public static readonly Tunable<IReadOnlyList<string>> AiResultCacheFeatures = Csv(
        "ai.result_cache.features", AreaAiGatewayCache, "Features whose answers are reused",
        "Feature codes, separated by commas, whose AI answers are stored and reused when exactly the same request is asked again, so the provider is not paid a second time. Default: empty, so nothing is reused and every call goes to the provider exactly as before. Use it only for a feature whose answer depends on nothing but the request text, for example vocabulary.gloss (a word explained without any learner context) or class.recording.summarize.v1 (a summary of a class recording). Enter the code exactly as the AI usage pages show it; codes are matched exactly, ignoring capital letters. A repeat is served only when the instructions, the input, the provider, the model and the thinking settings are all identical. The stored answer is then returned without calling the provider and without a usage row, and the Cache tab in AI Pipelines counts it as a hit. Never reused, whatever this list says: Writing and Speaking, grading and scoring, conversation, the assistants, Jev, OCR and speech, placement, mock exams, pronunciation, any feature that spends a learner credit, any request made inside a mock or practice assessment, any request with audio or tools, the Reading and Listening explanations (they have their own cache), and any answer that came from a fallback route, a backup account or an unfinished reply. The main 'Result cache' switch turns this off too.",
        "");

    public static readonly Tunable<int> AiResultCacheTtlHours = Int(
        "ai.result_cache.ttl_hours", AreaAiGatewayCache, "Reused answers: how long they are kept",
        "A stored answer is reused for this long (default 168 hours, which is 7 days; 1 to 8760), then the provider is asked again the next time it is needed. Answers already stored keep the time they were stored with.",
        168, 1, 8760, "hours");

    public static readonly Tunable<IReadOnlyList<string>> AiResultCacheUserScopedFeatures = Csv(
        "ai.result_cache.user_scoped_features", AreaAiGatewayCache, "Reused answers that stay with one learner",
        "Feature codes, separated by commas, whose answers are built from one learner's own data (for example recalls.revision_plan, a revision plan made from that learner's mistakes). For these the learner is part of the stored answer's identity, so one learner's answer is never shown to another. Default: recalls.revision_plan. It matters only for a feature that is also in 'Features whose answers are reused'. A feature in this list is not reused at all when the request has no learner. Remove a code only when its answer is the same for everyone. Codes are matched exactly, ignoring capital letters.",
        "recalls.revision_plan");

    public static readonly Tunable<IReadOnlyList<string>> AiResultCacheExtraExcludedFragments = Csv(
        "ai.result_cache.extra_excluded_fragments", AreaAiGatewayCache, "Extra words that block reuse",
        "Words, separated by commas, added to the built-in list of feature-code words that can never be reused (writing, speaking, conversation, ai_assistant, jev, ocr, stt, tts, placement, mock, grading, pronunciation, score). A feature whose code contains any listed word, ignoring capital letters, is never reused. Default: empty, so only the built-in list applies. The built-in list cannot be shortened here.",
        "");

    public static readonly Tunable<IReadOnlyList<string>> AiJevResponseReviewExcludedTemplates = Csv(
        "ai.jev.response_review_excluded_templates", AreaAiResponseReview, "Prompts that skip the Jev response review",
        "Prompt template ids, separated by commas, whose answers are not sent to the Jev response review, the extra advisory check that otherwise follows every Reading and Listening explanation. The advisory is not used for the Reading reasoning batch, so the check only added a second provider call for each question. Default: reading.reasoning.v1, reading.reasoning-check.v1 (the Reading reasoning batch). Remove an id to put the review back for that prompt. Ids are matched exactly, ignoring capital letters. Every other Reading and Listening explanation keeps the review.",
        "reading.reasoning.v1,reading.reasoning-check.v1");
}
