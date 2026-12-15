using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Rulebook;

namespace OetLearner.Api.Services.Seeding;

// Writing AI subscription sidecars (owner directive 2026-09-29).
//
// Seeds the AiProvider rows that front the Claude Max subscriptions (primary)
// and the Codex/ChatGPT subscriptions (fallback) for Writing and Speaking. All
// are plain HTTP facades over the vendor CLIs, reachable only on the internal
// compose network — the SSRF guard must allowlist every host via
// OET_INTERNAL_AI_HOSTS.
//
// No API keys: consumer subscriptions have no API access (verified 21 Sep 2026
// benchmark). The rows therefore carry no EncryptedApiKey; auth lives entirely
// inside the sidecar containers. A non-empty marker key is stored so the
// feature-route key-guard (`IsProviderUsableAsync`) treats the rows as usable
// and the admin connectivity probe can run.
//
// Additive, plus two self-heals on every boot (see SeedAsync): the primary Max
// row is kept active (owner rule MAX-ALWAYS-ON, 2 Oct 2026) and a Codex row
// still on the old gpt-6-sol default moves to GPT-6.1 Sol. Anything else an
// admin tuned via /admin/ai-providers is left alone.
//
// ACCOUNT POOL (owner directives 2026-10-10 + 2026-10-09): one container — and one provider
// row — per subscription account. TWO Claude Max accounts (the primary plus one extra) and
// three ChatGPT Business accounts are seeded here, the extra rows INACTIVE so nothing changes
// until an admin enables an account whose sidecar has completed its device-code login.
// `SubscriptionAccountPool`
// (Services/AiPipeline) orders the accounts of one engine group at run time by remaining
// quota; the saved stage order in AiPipelineStages is never written by it.

/// <summary>Canonical Writing subscription provider registration values.</summary>
public static class WritingSubscriptionProviderDefaults
{
    public const string ClaudeCode = "writing-claude-sub";
    public const string ClaudeName = "Writing Claude (dedicated Max 20x subscription)";
    public const string ClaudeBaseUrl = "http://oet-writing-claude:8080";
    public const string ClaudeModel = "claude-opus-5-5";

    // Extra Claude Max accounts (own credential volume, own serial lane).
    // Owner decision 2026-10-09: the pool is TWO Max accounts (primary + slot 2);
    // the former slot 3 was removed from the compose project and its seeded row
    // deleted, so no ClaudeCode3 exists any more.
    public const string ClaudeCode2 = "writing-claude-sub-2";
    public const string ClaudeName2 = "Writing Claude account 2 (Max subscription)";
    public const string ClaudeBaseUrl2 = "http://oet-writing-claude-2:8080";

    public const string CodexCode = "writing-codex-sub";
    public const string CodexName = "Writing Codex (subscription fallback)";
    public const string CodexBaseUrl = "http://oet-writing-codex:8080";
    // Owner decision 15 Dec 2026: GPT-6.3 Astra at Medium reasoning is the default for every Codex seat.
    // GPT-6.1 Sol was the previous default (and gpt-6-sol before it).
    public const string CodexModel = "gpt-6.3-astra";
    public const string CodexReasoningEffort = "medium";
    // Same notional token rates the existing Codex rows use; the route-benchmark cost baseline refuses a zero price.
    public const decimal CodexPricePer1kPromptTokens = 0.002m;
    public const decimal CodexPricePer1kCompletionTokens = 0.008m;
    public const string PreviousCodexModel = "gpt-6.1-sol";
    public const string LegacyCodexModel = "gpt-6-sol";

    // Extra ChatGPT Business (Codex) accounts.
    public const string CodexCode2 = "writing-codex-sub-2";
    public const string CodexName2 = "Writing Codex account 2 (ChatGPT Business subscription)";
    public const string CodexBaseUrl2 = "http://oet-writing-codex-2:8080";
    public const string CodexCode3 = "writing-codex-sub-3";
    public const string CodexName3 = "Writing Codex account 3 (ChatGPT Business subscription)";
    public const string CodexBaseUrl3 = "http://oet-writing-codex-3:8080";
    public const string CodexCode4 = "writing-codex-sub-4";
    public const string CodexName4 = "Writing Codex account 4 (ChatGPT Business subscription)";
    public const string CodexBaseUrl4 = "http://oet-writing-codex-4:8080";

    /// <summary>The Claude Max subscription accounts, primary first. The pool rotates inside this
    /// group only; the Max class is never skipped (owner directive 2026-10-10). ONE account only since the owner's acceptance of
    /// 15 Dec 2026: <see cref="ClaudeCode2"/> stays a preserved, inactive record but is out of capacity sampling and routing.</summary>
    public static readonly IReadOnlyList<string> ClaudeGroupCodes = [ClaudeCode];

    /// <summary>The Codex / ChatGPT Business subscription accounts, primary first.</summary>
    public static readonly IReadOnlyList<string> CodexGroupCodes = [CodexCode, CodexCode2, CodexCode3, CodexCode4];

    /// <summary>Hosts that must appear in OET_INTERNAL_AI_HOSTS for these rows'
    /// plain-HTTP internal base URLs to pass the SSRF guard.</summary>
    public const string RequiredInternalHosts =
        "oet-writing-claude,oet-writing-claude-2," +
        "oet-writing-codex,oet-writing-codex-2,oet-writing-codex-3,oet-writing-codex-4";

    /// <summary>Literal stored in <c>AiProvider.EncryptedApiKey</c> of the keyless subscription
    /// sidecar rows. It is NOT Data Protection ciphertext and not a secret: the sidecars ignore
    /// the key header, so the registry hands it back as the key instead of failing to decrypt.</summary>
    public const string MarkerKey = "subscription-sidecar";

    public static bool IsMarkerKey(string? storedKey)
        => string.Equals(storedKey, MarkerKey, StringComparison.Ordinal);

    /// <summary>Request header the provider adapters send to a keyless subscription sidecar (marker-key rows ONLY) when the
    /// call belongs to the Package 32 / OET Mastery priority lane (owner directive 13 Oct 2026). The sidecar lane serves such
    /// a job ahead of standard jobs; only the exact value <see cref="LanePriorityValue"/> counts, anything else is standard.</summary>
    public const string LaneHeaderName = "x-oet-lane";

    public const string LanePriorityValue = "priority";

    /// <summary>Request header that carries an admin-pasted Codex access token to a Codex sidecar (marker-key rows ONLY,
    /// owner directive 2026-10-21). The sidecar uses it for that one call, never stores or logs it, and falls back to its
    /// own stored device-code login when it is absent or refused.</summary>
    public const string AccessTokenHeaderName = "x-oet-access-token";

    /// <summary>Response header a Codex sidecar sets to name the credential that served the call:
    /// <see cref="CredentialAccessToken"/> or <see cref="CredentialStoredLogin"/>.</summary>
    public const string CredentialHeaderName = "x-oet-credential";

    /// <summary>Response header the Claude Max sidecar sets when it had to retry the call at a safe effort
    /// because the effort it ran at answered nothing (owner directive 2026-10-21). The value is the effort the
    /// retry actually used.</summary>
    public const string EffortFallbackHeaderName = "x-oet-effort-fallback";

    public const string CredentialAccessToken = "access_token";

    public const string CredentialStoredLogin = "login";
}

/// <summary>Idempotent startup seeder for the two Writing subscription provider rows.</summary>
public static class WritingSubscriptionProviderSeeder
{
    public static async Task<int> SeedAsync(LearnerDbContext db, CancellationToken ct = default)
    {
        var inserted = 0;

        if (!await db.AiProviders.AnyAsync(p => p.Code == WritingSubscriptionProviderDefaults.ClaudeCode, ct))
        {
            db.AiProviders.Add(new AiProvider
            {
                Id = Guid.NewGuid().ToString("N"),
                Code = WritingSubscriptionProviderDefaults.ClaudeCode,
                Name = WritingSubscriptionProviderDefaults.ClaudeName,
                Dialect = AiProviderDialect.Anthropic,
                Category = AiProviderCategory.TextChat,
                BaseUrl = WritingSubscriptionProviderDefaults.ClaudeBaseUrl,
                DefaultModel = WritingSubscriptionProviderDefaults.ClaudeModel,
                // Marker only — the sidecar authenticates with the subscription,
                // not a key. Present so the route key-guard + probe treat the row
                // as credentialed.
                EncryptedApiKey = WritingSubscriptionProviderDefaults.MarkerKey,
                ApiKeyHint = "claude-max-20x",
                AllowedModelsCsv = WritingSubscriptionProviderDefaults.ClaudeModel,
                PricePer1kPromptTokens = 0m,
                PricePer1kCompletionTokens = 0m,
                RetryCount = 1,
                CircuitBreakerThreshold = 5,
                CircuitBreakerWindowSeconds = 60,
                FailoverPriority = 1,
                IsActive = true, // initial setup only; the owner may switch it off and a boot never switches it back on
            });
            inserted++;
        }

        if (!await db.AiProviders.AnyAsync(p => p.Code == WritingSubscriptionProviderDefaults.CodexCode, ct))
        {
            db.AiProviders.Add(new AiProvider
            {
                Id = Guid.NewGuid().ToString("N"),
                Code = WritingSubscriptionProviderDefaults.CodexCode,
                Name = WritingSubscriptionProviderDefaults.CodexName,
                Dialect = AiProviderDialect.OpenAiCompatible,
                Category = AiProviderCategory.TextChat,
                BaseUrl = WritingSubscriptionProviderDefaults.CodexBaseUrl,
                DefaultModel = WritingSubscriptionProviderDefaults.CodexModel,
                ReasoningEffort = WritingSubscriptionProviderDefaults.CodexReasoningEffort,
                EncryptedApiKey = WritingSubscriptionProviderDefaults.MarkerKey,
                ApiKeyHint = "codex-chatgpt",
                AllowedModelsCsv = WritingSubscriptionProviderDefaults.CodexModel,
                PricePer1kPromptTokens = WritingSubscriptionProviderDefaults.CodexPricePer1kPromptTokens,
                PricePer1kCompletionTokens = WritingSubscriptionProviderDefaults.CodexPricePer1kCompletionTokens,
                RetryCount = 1,
                CircuitBreakerThreshold = 5,
                CircuitBreakerWindowSeconds = 60,
                FailoverPriority = 2,
                IsActive = false, // admin enables after sidecars deploy
            });
            inserted++;
        }

        // Owner directive 2026-10-09: a saved decision is never undone by a boot. The Max row is NOT re-activated here
        // any more (insert-only above). Level 3 moves to GPT-6.1 Sol: a Codex row still on the old default is
        // retargeted; a model an admin chose deliberately is left alone.
        var changed = false;

        // Account pool (owner directive 2026-10-10): the extra Claude Max and Codex accounts. Insert-only,
        // inactive until an admin enables them. A Codex account row is dialect OpenAiCompatible; a Claude
        // account row is Anthropic. Both keep the marker key so the keyless-row probe works.
        foreach (var (code, name, baseUrl, dialect, model, hint) in new (string, string, string, AiProviderDialect, string, string)[]
                 {
                     (WritingSubscriptionProviderDefaults.ClaudeCode2, WritingSubscriptionProviderDefaults.ClaudeName2,
                         WritingSubscriptionProviderDefaults.ClaudeBaseUrl2, AiProviderDialect.Anthropic,
                         WritingSubscriptionProviderDefaults.ClaudeModel, "claude-max-20x-2"),
                     (WritingSubscriptionProviderDefaults.CodexCode2, WritingSubscriptionProviderDefaults.CodexName2,
                         WritingSubscriptionProviderDefaults.CodexBaseUrl2, AiProviderDialect.OpenAiCompatible,
                         WritingSubscriptionProviderDefaults.CodexModel, "codex-chatgpt-2"),
                     (WritingSubscriptionProviderDefaults.CodexCode3, WritingSubscriptionProviderDefaults.CodexName3,
                         WritingSubscriptionProviderDefaults.CodexBaseUrl3, AiProviderDialect.OpenAiCompatible,
                         WritingSubscriptionProviderDefaults.CodexModel, "codex-chatgpt-3"),
                     (WritingSubscriptionProviderDefaults.CodexCode4, WritingSubscriptionProviderDefaults.CodexName4,
                         WritingSubscriptionProviderDefaults.CodexBaseUrl4, AiProviderDialect.OpenAiCompatible,
                         WritingSubscriptionProviderDefaults.CodexModel, "codex-chatgpt-4"),
                 })
        {
            if (await db.AiProviders.AnyAsync(p => p.Code == code, ct)) continue;
            var accountRow = AccountRow(code, name, baseUrl, dialect, model, hint);
            if (dialect == AiProviderDialect.OpenAiCompatible)
            {
                accountRow.ReasoningEffort = WritingSubscriptionProviderDefaults.CodexReasoningEffort;
                accountRow.PricePer1kPromptTokens = WritingSubscriptionProviderDefaults.CodexPricePer1kPromptTokens;
                accountRow.PricePer1kCompletionTokens = WritingSubscriptionProviderDefaults.CodexPricePer1kCompletionTokens;
            }
            db.AiProviders.Add(accountRow);
            inserted++;
        }

        // Owner decision 15 Dec 2026: every Codex row moves to GPT-6.3 Astra at Medium when it still sits on the
        // previous default (gpt-6.1-sol) or the legacy gpt-6-sol, and when no effort was chosen or it was the old
        // high default. A deliberately chosen different model / effort is left alone.
        var oldCodexModels = new[]
        {
            WritingSubscriptionProviderDefaults.LegacyCodexModel,
            WritingSubscriptionProviderDefaults.PreviousCodexModel,
        };
        var codexRows = await db.AiProviders
            .Where(p => WritingSubscriptionProviderDefaults.CodexGroupCodes.Contains(p.Code))
            .ToListAsync(ct);
        foreach (var row in codexRows)
        {
            var oldModel = oldCodexModels.Contains(row.DefaultModel, StringComparer.OrdinalIgnoreCase);
            if (oldModel) { row.DefaultModel = WritingSubscriptionProviderDefaults.CodexModel; changed = true; }
            if (oldCodexModels.Contains(row.AllowedModelsCsv, StringComparer.OrdinalIgnoreCase))
            {
                row.AllowedModelsCsv = WritingSubscriptionProviderDefaults.CodexModel;
                changed = true;
            }
            if (string.IsNullOrWhiteSpace(row.ReasoningEffort)
                || string.Equals(row.ReasoningEffort, "high", StringComparison.OrdinalIgnoreCase))
            {
                row.ReasoningEffort = WritingSubscriptionProviderDefaults.CodexReasoningEffort;
                changed = true;
            }
            if (row.PricePer1kPromptTokens <= 0m)
            {
                row.PricePer1kPromptTokens = WritingSubscriptionProviderDefaults.CodexPricePer1kPromptTokens;
                changed = true;
            }
            if (row.PricePer1kCompletionTokens <= 0m)
            {
                row.PricePer1kCompletionTokens = WritingSubscriptionProviderDefaults.CodexPricePer1kCompletionTokens;
                changed = true;
            }
            row.UpdatedAt = DateTimeOffset.UtcNow;
        }

        // The owner upgraded the Claude Max subscription to 20x (2026-10-29): relabel rows seeded as "5x".
        // Display text only; the order, on/off state and credentials of a row are never touched.
        var staleLabels = await db.AiProviders
            .Where(p => p.Code.StartsWith("writing-claude-sub")
                && ((p.Name != null && p.Name.Contains("5x")) || (p.ApiKeyHint != null && p.ApiKeyHint.Contains("max-5x"))))
            .ToListAsync(ct);
        foreach (var row in staleLabels)
        {
            if (row.Name.Contains("5x")) row.Name = row.Name.Replace("5x", "20x");
            if (row.ApiKeyHint is not null && row.ApiKeyHint.Contains("max-5x"))
                row.ApiKeyHint = row.ApiKeyHint.Replace("max-5x", "max-20x");
            changed = true;
        }

        if (inserted > 0 || changed)
            await db.SaveChangesAsync(ct);
        return inserted;
    }

    /// <summary>One extra account row of one engine. Insert-only and seeded INACTIVE: an account
    /// becomes usable when its sidecar has a device-code login and an admin enables the row (or adds
    /// it as a hop on /admin/ai-pipelines, which the resolver checks against this same row).</summary>
    private static AiProvider AccountRow(
        string code, string name, string baseUrl, AiProviderDialect dialect, string model, string hint) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Code = code,
        Name = name,
        Dialect = dialect,
        Category = AiProviderCategory.TextChat,
        BaseUrl = baseUrl,
        DefaultModel = model,
        EncryptedApiKey = WritingSubscriptionProviderDefaults.MarkerKey,
        ApiKeyHint = hint,
        AllowedModelsCsv = model,
        PricePer1kPromptTokens = 0m,
        PricePer1kCompletionTokens = 0m,
        RetryCount = 1,
        CircuitBreakerThreshold = 5,
        CircuitBreakerWindowSeconds = 60,
        FailoverPriority = 2,
        IsActive = false,
    };
}
