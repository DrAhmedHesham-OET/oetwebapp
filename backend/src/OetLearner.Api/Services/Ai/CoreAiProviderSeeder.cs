using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.Ai;

/// <summary>
/// Idempotent startup hook that guarantees the canonical AI provider
/// rows exist so an admin only has to paste a key in <c>/admin/ai-providers</c>
/// for the integration to start working — no hand-creating rows with magic
/// codes, no redeploy.
/// <list type="bullet">
///   <item><c>anthropic</c> — Claude Sonnet 4.6, the default contextual-
///   understanding model across every LLM feature route.</item>
///   <item><c>mistral-ocr</c> — document OCR used everywhere OCR is needed
///   (Listening Part A extraction + scanned-PDF fallback for all imports).</item>
///   <item><c>whisper-asr</c> — one STT key covering Speaking, Pronunciation,
///   and Conversation transcription.</item>
///   <item><c>typesafe-jev</c> — TypeSafe Jev typed-judgment API (Judgment
///   category, seeded INACTIVE; activate after the key + connection test pass).</item>
///   <item><c>opencode</c> — OpenCode inference gateway (OpenAI-compatible text chat, seeded
///   INACTIVE and keyless; explicit-only, reached solely through the learner chatbot's model
///   picker — see <see cref="AiProviderDefaultEligibility"/>).</item>
///   <item><c>z-ai</c> — Z.AI / GLM international platform (OpenAI-compatible text chat, seeded
///   INACTIVE, keyless and NOT auto-selectable; reached only where a capability-gated route points
///   at it). See <c>ZaiProviderDefaults</c> and <c>docs/ops/ZAI-PROVIDER.md</c>.</item>
///   <item><c>voyage</c> — Voyage AI embeddings for the companion/Sami semantic stages (seeded
///   INACTIVE, keyless and NOT auto-selectable). See <c>VoyageProviderDefaults</c> and
///   <c>docs/ops/VOYAGE-EMBEDDINGS.md</c>.</item>
/// </list>
/// <para>
/// Safety: strictly additive. Rows are seeded <b>keyless</b>
/// (<see cref="AiProvider.EncryptedApiKey"/> empty) and are NEVER overwritten
/// once present, so an admin-pasted key or a row already created by
/// <see cref="OetLearner.Api.Services.Voice.AiVoiceProviderSeeder"/> (which may
/// have created <c>whisper-asr</c> from conversation env options) is preserved.
/// Register this hook AFTER the voice seeder so the env-derived whisper row
/// wins creation.
/// </para>
/// <para>
/// Tolerates DB unavailable / migration pending — logs a warning and lets the
/// API boot, mirroring <see cref="OetLearner.Api.Services.Voice.AiVoiceProviderSeeder"/>.
/// </para>
/// </summary>
public sealed class CoreAiProviderSeeder(
    IServiceProvider services,
    ILogger<CoreAiProviderSeeder> logger) : IHostedService
{
    /// <summary>
    /// Single source of truth for the "no <c>AiProvider.DefaultModel</c>
    /// configured" fallback used by every direct-call Anthropic caller
    /// (Listening Part A/B/C extraction + advisory scoring). Was previously
    /// duplicated as a private literal in three separate files — kept here so
    /// all three definitively agree with the value this seeder itself writes
    /// into new <c>anthropic</c> rows. This is a safe configured fallback
    /// (used only when a row legitimately has a blank <c>DefaultModel</c>),
    /// not a hard-coded route the registry/pricing configuration could
    /// otherwise resolve — it is deliberately NOT removed.
    /// </summary>
    public const string AnthropicDefaultModel = "claude-sonnet-5-5";

    /// <summary>Claude API ids the chatbot picker may offer. Kept next to
    /// the default so seeder + picker cannot drift.</summary>
    public const string AnthropicAllowedModelsCsv =
        "claude-sonnet-5-5,claude-haiku-5-5,claude-opus-5-5,claude-fable-5-1";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

            var seeds = BuildSeeds();
            var existingCodes = await db.AiProviders.AsNoTracking()
                .Where(p => seeds.Select(s => s.Code).Contains(p.Code))
                .Select(p => p.Code)
                .ToListAsync(cancellationToken);
            var existing = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);

            var now = DateTimeOffset.UtcNow;
            var inserted = 0;
            foreach (var s in seeds)
            {
                if (existing.Contains(s.Code)) continue;
                db.AiProviders.Add(new AiProvider
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Code = s.Code,
                    Name = s.Name,
                    Dialect = s.Dialect,
                    Category = s.Category,
                    BaseUrl = s.BaseUrl,
                    DefaultModel = s.DefaultModel,
                    EncryptedApiKey = string.Empty,   // admin pastes the key in the UI
                    ApiKeyHint = s.ApiKeyHint,
                    AllowedModelsCsv = s.AllowedModelsCsv,
                    ReasoningEffort = s.ReasoningEffort,
                    PricePer1kPromptTokens = s.PricePer1kPromptTokens,
                    PricePer1kCompletionTokens = s.PricePer1kCompletionTokens,
                    RetryCount = 2,
                    CircuitBreakerThreshold = 5,
                    CircuitBreakerWindowSeconds = 30,
                    FailoverPriority = s.FailoverPriority,
                    IsActive = s.IsActive,
                    // Every seeded row is registered-but-not-auto-selected. Seeding a row must never
                    // be the thing that makes a vendor the implicit provider for features nobody
                    // routed; opting in is an explicit owner action on the row.
                    ParticipatesInAutoSelection = false,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
                inserted++;
            }

            // Refresh only the requested Claude catalog/preferences; keys and pricing stay owned by the operator.
            var upgrades = new Dictionary<string, string>
            {
                ["claude-sonnet-5"] = "claude-sonnet-5-5",
                ["claude-haiku-5"] = "claude-haiku-5-5",
                ["claude-haiku-4-5-20251001"] = "claude-haiku-5-5",
                ["claude-fable-5"] = "claude-fable-5-1",
                ["claude-opus-4-8"] = "claude-opus-5-5",
            };
            var anthropic = await db.AiProviders.FirstOrDefaultAsync(p => p.Code == "anthropic", cancellationToken);
            if (anthropic is not null)
            {
                // Admin wins (owner directive 2026-10-23): the catalog is seeded only while blank, so an edit made on
                // Admin > AI Providers is never overwritten at boot.
                if (string.IsNullOrWhiteSpace(anthropic.AllowedModelsCsv))
                {
                    anthropic.AllowedModelsCsv = AnthropicAllowedModelsCsv;
                    inserted++;
                }
                if (upgrades.TryGetValue(anthropic.DefaultModel ?? "", out var updated))
                {
                    anthropic.DefaultModel = updated;
                    inserted++;
                }
            }
            // Mistral OCR: project rule pins OCR to Mistral's latest OCR model
            // (mistral-ocr-latest = Mistral OCR 4.1). Any row still carrying an
            // older/blank model is normalised on boot. Admin-pasted keys and the
            // Active flag are left alone.
            var mistralOcr = await db.AiProviders.FirstOrDefaultAsync(p => p.Code == "mistral-ocr", cancellationToken);
            if (mistralOcr is not null
                && !string.Equals(mistralOcr.DefaultModel?.Trim(), "mistral-ocr-latest", StringComparison.OrdinalIgnoreCase))
            {
                mistralOcr.DefaultModel = "mistral-ocr-latest";
                mistralOcr.UpdatedAt = DateTimeOffset.UtcNow;
                inserted++;
            }

            // Voyage embeddings: a row still on the model it was first seeded with was never chosen by an
            // owner, so it moves to the current flagship (and its price) once. The key, the Active flag and
            // any model the owner picked are left alone. The vector tag changes with the model, so the
            // repair passes re-embed every store under it.
            var voyage = await db.AiProviders.FirstOrDefaultAsync(
                p => p.Code == VoyageProviderDefaults.ProviderCode, cancellationToken);
            if (voyage is not null
                && string.Equals(voyage.DefaultModel?.Trim(), VoyageProviderDefaults.PreviousSeededModel, StringComparison.OrdinalIgnoreCase))
            {
                voyage.DefaultModel = VoyageProviderDefaults.DefaultModel;
                if (voyage.PricePer1kPromptTokens == VoyageProviderDefaults.PreviousSeededPricePer1kTokens)
                    voyage.PricePer1kPromptTokens = VoyageProviderDefaults.DefaultPricePer1kTokens;
                voyage.UpdatedAt = DateTimeOffset.UtcNow;
                inserted++;
            }

            foreach (var (oldModel, newModel) in upgrades)
            {
                await db.AiAssistantThreads.Where(t => t.ModelOverride == oldModel)
                    .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.ModelOverride, newModel), cancellationToken);
            }

            if (inserted > 0)
            {
                await db.SaveChangesAsync(cancellationToken);
                logger.LogInformation(
                    "CoreAiProviderSeeder: inserted {Count} canonical provider rows ({Codes}).",
                    inserted, string.Join(",", seeds.Where(s => !existing.Contains(s.Code)).Select(s => s.Code)));
            }
            else
            {
                logger.LogInformation("CoreAiProviderSeeder: all canonical provider rows already exist.");
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "CoreAiProviderSeeder: skipped (DB unavailable or migration pending).");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>Pure seed list — public for unit testing, no DB/DI.</summary>
    public static IReadOnlyList<CoreProviderSeed> BuildSeeds() => new[]
    {
        new CoreProviderSeed(
            Code: "anthropic",
            Name: "Anthropic (Claude)",
            Category: AiProviderCategory.TextChat,
            Dialect: AiProviderDialect.Anthropic,
            BaseUrl: AnthropicProvider.DefaultBaseUrl + "/v1",
            DefaultModel: AnthropicDefaultModel,
            PricePer1kPromptTokens: 0.003m,
            PricePer1kCompletionTokens: 0.015m,
            FailoverPriority: 20,
            AllowedModelsCsv: AnthropicAllowedModelsCsv),
        new CoreProviderSeed(
            Code: "mistral-ocr",
            Name: "Mistral OCR",
            Category: AiProviderCategory.Ocr,
            Dialect: AiProviderDialect.OpenAiCompatible,
            BaseUrl: "https://api.mistral.ai",
            DefaultModel: "mistral-ocr-latest",
            PricePer1kPromptTokens: 0m,
            PricePer1kCompletionTokens: 0m,
            FailoverPriority: 25),
        new CoreProviderSeed(
            Code: "whisper-asr",
            Name: "Whisper (Speech-to-Text)",
            Category: AiProviderCategory.Asr,
            Dialect: AiProviderDialect.WhisperAsr,
            BaseUrl: "https://api.openai.com/v1",
            DefaultModel: "whisper-1",
            PricePer1kPromptTokens: 0m,
            PricePer1kCompletionTokens: 0m,
            FailoverPriority: 27),
        // Speaking acoustic judge (owner spec 4 Oct 2026): an OpenAI audio-chat model hears the candidate's
        // clips. Keyless on purpose — AiProviderRegistry.GetPlatformKeyAsync falls back to the OpenAI account
        // that already funds live voice (LIVEVOICE__OPENAIAPIKEY); a key pasted here overrides it. Category
        // Asr keeps it out of every text-chat failover list; it is reached only by an explicit pin. The
        // model is editable in the admin UI. Prices are blended text+audio per 1k prompt tokens.
        new CoreProviderSeed(
            Code: AiProviderRegistry.SpeakingAudioProviderCode,
            Name: "OpenAI audio (Speaking acoustic judge)",
            Category: AiProviderCategory.Asr,
            Dialect: AiProviderDialect.OpenAiCompatible,
            BaseUrl: "https://api.openai.com/v1",
            DefaultModel: "gpt-audio-1.5",
            PricePer1kPromptTokens: 0.01m,
            PricePer1kCompletionTokens: 0.01m,
            FailoverPriority: 95),
        // OpenAI funding sources for live voice (owner addendum 11 Dec 2026). A CONTAINER row only: it owns the funding
        // accounts an admin adds under Accounts (each its own encrypted key, priority and park state; lowest number first, the
        // configured paid key always last, see OpenAiFundingPool). Judgment category, never auto-selected and keyless, so no
        // feature, failover list or default can resolve to it. Active only because the account picker requires an active row.
        // Inert until the admin tunable speaking.openai_funding_pool_enabled is switched on.
        new CoreProviderSeed(
            Code: OetLearner.Api.Services.Speaking.OpenAiFundingPool.ProviderCode,
            Name: "OpenAI funding sources (live voice key pool)",
            Category: AiProviderCategory.Judgment,
            Dialect: AiProviderDialect.OpenAiCompatible,
            BaseUrl: "https://api.openai.com/v1",
            DefaultModel: "gpt-live-1.1",
            PricePer1kPromptTokens: 0m,
            PricePer1kCompletionTokens: 0m,
            FailoverPriority: 99,
            IsActive: true,
            ApiKeyHint: "see Accounts"),
        // TypeSafe Jev (typed judgments): keyless AND inactive. Not a chat provider
        // (Judgment category, no IAiModelProvider adapter); the row only holds the
        // admin-pasted key (read via GetPlatformKeyAsync, which ignores inactive rows
        // and falls back to TypeSafe__ApiKey) so the admin activates it after the
        // key + connection test pass. Code must equal TypeSafeOptions.ProviderCode.
        new CoreProviderSeed(
            Code: OetLearner.Api.Configuration.TypeSafeOptions.ProviderCode,
            Name: "TypeSafe Jev (typed judgments)",
            Category: AiProviderCategory.Judgment,
            Dialect: AiProviderDialect.TypeSafeJev,
            BaseUrl: "https://api.typesafe.ai",
            DefaultModel: "jev-1.13.0",
            PricePer1kPromptTokens: 0m,
            PricePer1kCompletionTokens: 0m,
            FailoverPriority: 28,
            IsActive: false),
        // OpenCode inference gateway (owner directive 2026-10-04, docs/AI-USAGE-POLICY.md §21): keyless AND
        // inactive. The OpenCode terms ("own internal use only") and the TV-029 provider inventory are owner
        // gates, so the admin pastes the key and ticks Active only after both. Even once active it is never
        // an implicit default (AiProviderDefaultEligibility): it is reached only through the learner
        // chatbot's per-thread model picker. Zen base URL; the admin applies the Go preset if the connection
        // test says the key belongs to that plan. AllowedModelsCsv is informational (the picker catalog
        // is code-owned).
        new CoreProviderSeed(
            Code: OpenCodeProviderDefaults.ProviderCode,
            Name: OpenCodeProviderDefaults.ProviderName,
            Category: AiProviderCategory.TextChat,
            Dialect: AiProviderDialect.OpenAiCompatible,
            BaseUrl: OpenCodeProviderDefaults.GoBaseUrl,
            DefaultModel: OpenCodeProviderDefaults.DefaultModel,
            PricePer1kPromptTokens: OpenCodeProviderDefaults.DefaultPricePer1kPromptTokens,
            PricePer1kCompletionTokens: OpenCodeProviderDefaults.DefaultPricePer1kCompletionTokens,
            FailoverPriority: OpenCodeProviderDefaults.FailoverPriority,
            IsActive: false,
            AllowedModelsCsv: OpenCodeProviderDefaults.AllowedModelsCsv,
            ReasoningEffort: OpenCodeProviderDefaults.DefaultReasoningEffort),

        // Z.AI / GLM (owner directive 2026-10-09). Keyless and INACTIVE: the row exists so the admin
        // screen offers the correct name, base URL, model list and REAL prices, and so the capability
        // probe has a row to write against. It ships not-auto-selectable for the same reason OpenCode
        // does, plus one more: adding a vendor must not silently change who serves Reading
        // explanations or vocabulary cards (AiProviderDefaultEligibility).
        //
        // Prices are the researched Z.AI rates per 1K. The env bootstrapper used to hardcode
        // 0.015/0.075 per 1K = $15/$75 per 1M, which is 100x too high for every current Z.AI model.
        new CoreProviderSeed(
            Code: ZaiProviderDefaults.ProviderCode,
            Name: ZaiProviderDefaults.ProviderName,
            Category: AiProviderCategory.TextChat,
            Dialect: AiProviderDialect.OpenAiCompatible,
            BaseUrl: ZaiProviderDefaults.BaseUrl,
            DefaultModel: ZaiProviderDefaults.DefaultModel,
            PricePer1kPromptTokens: ZaiProviderDefaults.RatesFor(ZaiProviderDefaults.DefaultModel).PromptPer1k,
            PricePer1kCompletionTokens: ZaiProviderDefaults.RatesFor(ZaiProviderDefaults.DefaultModel).CompletionPer1k,
            FailoverPriority: ZaiProviderDefaults.FailoverPriority,
            IsActive: false,
            AllowedModelsCsv: ZaiProviderDefaults.AllowedModelsCsv,
            ReasoningEffort: ZaiProviderDefaults.DefaultReasoningEffort),

        // Google Gemini API as a TEXT grading route (owner directive 2026-10-11): the final grading fallback of Writing
        // and Speaking grading, after the Claude Max pool and the paid Anthropic API. The Gemini API's OpenAI-compatible
        // endpoint is served by the registry-backed provider, so no new adapter exists. The row is keyless on purpose:
        // AiProviderRegistry.GetPlatformKeyAsync falls back to the Gemini key that already funds live voice (the key is
        // not pasted twice); a key pasted on this row wins. Active, but never auto-selected: it answers only where a
        // pipeline names it. Prices are the published Gemini 3.5 Flash list rates per 1K tokens (editable on the row).
        new CoreProviderSeed(
            Code: AiPipelineDefaults.GeminiProvider,
            Name: "Google Gemini API (text grading fallback)",
            Category: AiProviderCategory.TextChat,
            Dialect: AiProviderDialect.OpenAiCompatible,
            BaseUrl: "https://generativelanguage.googleapis.com/v1beta/openai",
            DefaultModel: AiPipelineDefaults.GeminiModel,
            PricePer1kPromptTokens: 0.0015m,
            PricePer1kCompletionTokens: 0.009m,
            FailoverPriority: 110,
            IsActive: true,
            ApiKeyHint: "live-voice key"),

        // Voyage AI embeddings (owner directive 2026-10-14): the semantic (multilingual) embedding provider for
        // the AI Learning Companion and the Sami matcher. Keyless AND inactive: the owner pastes the key here on
        // /admin/ai-providers and switches the row on. Never auto-selected, and it has no chat endpoint, so no
        // chat feature can resolve to it. Embeddings ride on a TextChat row in this registry (the probed
        // SupportsEmbeddings flag decides routing), so no new category/dialect exists. The price is a seeded
        // estimate to verify (VoyageProviderDefaults.DefaultPricePer1kTokens); the admin can correct it on the row.
        new CoreProviderSeed(
            Code: VoyageProviderDefaults.ProviderCode,
            Name: VoyageProviderDefaults.ProviderName,
            Category: AiProviderCategory.TextChat,
            Dialect: AiProviderDialect.OpenAiCompatible,
            BaseUrl: VoyageProviderDefaults.BaseUrl,
            DefaultModel: VoyageProviderDefaults.DefaultModel,
            PricePer1kPromptTokens: VoyageProviderDefaults.DefaultPricePer1kTokens,
            PricePer1kCompletionTokens: 0m,
            FailoverPriority: VoyageProviderDefaults.FailoverPriority,
            IsActive: false),
    };
}

/// <summary>Pure DTO describing a canonical AI provider row to seed.</summary>
public sealed record CoreProviderSeed(
    string Code,
    string Name,
    AiProviderCategory Category,
    AiProviderDialect Dialect,
    string BaseUrl,
    string DefaultModel,
    decimal PricePer1kPromptTokens,
    decimal PricePer1kCompletionTokens,
    int FailoverPriority,
    bool IsActive = true,
    string AllowedModelsCsv = "",
    string? ReasoningEffort = null,
    string ApiKeyHint = "");
