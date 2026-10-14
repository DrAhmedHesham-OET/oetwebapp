namespace OetLearner.Api.Services.Seeding;

/// <summary>
/// Voyage AI embeddings provider registration values (owner directive 2026-10-14: "a Voyage AI API key
/// for all embeddings functionality").
///
/// <para>
/// <b>What it serves.</b> The semantic (multilingual, Arabic + English) embedding stages of the AI
/// Learning Companion: the companion knowledge index and its repair pass, the companion retriever, the
/// Sami hybrid intent matcher and the stored-embedding stores (codebase index, Writing scenarios,
/// recordings). Those callers reach it only through <c>IEmbeddingService.TryGetSemanticModelAsync</c> /
/// <c>TryEmbedSemanticBatchAsync</c> / <c>TryEmbedSemanticAsync</c>, which name and use the same provider;
/// the hash-fallback methods (<c>EmbedAsync</c> / <c>EmbedBatchAsync</c>) never use it and a vector they
/// produce is never stored under a semantic model tag.
/// </para>
///
/// <para>
/// <b>Row.</b> A TextChat / OpenAiCompatible registry row, like every other vendor row: in this design
/// embeddings "ride on a text-chat row" and the probed <c>SupportsEmbeddings</c> flag decides routing
/// (<see cref="OetLearner.Api.Services.Rulebook.AiFeatureCapabilityRequirements"/>), so no new category or
/// dialect enum value (and no CHECK-constraint migration) exists. Seeded INACTIVE, keyless and NOT
/// auto-selectable; the owner pastes the key on <c>/admin/ai-providers</c> (stored encrypted, never
/// returned) and switches the row on. Voyage has no chat endpoint, so the row can never usefully answer a
/// chat feature even if someone routed one at it.
/// </para>
/// </summary>
public static class VoyageProviderDefaults
{
    public const string ProviderCode = "voyage";
    public const string ProviderName = "Voyage AI (embeddings)";

    /// <summary>Embeddings are served at <c>POST {BaseUrl}/embeddings</c>.</summary>
    public const string BaseUrl = "https://api.voyageai.com/v1";

    /// <summary>
    /// Voyage's flagship general-purpose, multilingual (Arabic + English) retrieval model, the best quality
    /// of the Voyage 4 series (docs.voyageai.com/docs/embeddings, checked 2026-10-14; 32K context, 1024
    /// default dimension). Editable per row from <c>/admin/ai-providers</c>; changing it changes the
    /// stored-vector tag, so Sami re-embeds. All Voyage 4 models share one embedding space.
    /// </summary>
    public const string DefaultModel = "voyage-4-large";

    /// <summary>The model this row was first seeded with. A row still on it was never chosen by an owner,
    /// so <c>CoreAiProviderSeeder</c> moves it to <see cref="DefaultModel"/>; any other value is kept.</summary>
    public const string PreviousSeededModel = "voyage-3.5";

    /// <summary>
    /// Requested output dimension. The stored column is <c>vector(1536)</c>; a 1024-dimension vector is
    /// zero-padded to 1536 by <c>EmbeddingService</c>, which preserves cosine similarity exactly.
    /// </summary>
    public const int OutputDimension = 1024;

    /// <summary>Behind <c>opencode</c> (900): cosmetic only, the row is never auto-selected.</summary>
    public const int FailoverPriority = 950;

    /// <summary>
    /// Seed value of the row's <c>PricePer1kPromptTokens</c> (USD per 1K tokens; embeddings have no
    /// completion tokens): $0.12 per 1M tokens for <c>voyage-4-large</c>, read from
    /// docs.voyageai.com/docs/pricing on 2026-10-14. The vendor's free allowance (first 200M tokens per
    /// account for the Voyage 4 models) is not modelled, so cost estimates run high until it is used up.
    /// The row is the admin-overridable source of truth for cost estimates.
    /// </summary>
    public const decimal DefaultPricePer1kTokens = 0.00012m;

    /// <summary>The price the row was first seeded with (<see cref="PreviousSeededModel"/>); a row still
    /// carrying it is moved to <see cref="DefaultPricePer1kTokens"/> together with the model.</summary>
    public const decimal PreviousSeededPricePer1kTokens = 0.00006m;

    /// <summary>Appended to every "no semantic provider" message so an admin knows the one fix.</summary>
    public const string AdminHint =
        "Add the Voyage AI key on the \"voyage\" row at /admin/ai-providers and switch it on.";

    /// <summary>
    /// Models documented as honouring <c>output_dimension</c>. For any other model the parameter is
    /// omitted (a model that does not support it answers 400) and the vendor default dimension applies;
    /// anything up to 1536 is zero-padded, anything larger is refused by the capability probe.
    /// </summary>
    private static readonly string[] OutputDimensionModelPrefixes =
        ["voyage-4", "voyage-3.5", "voyage-3-large", "voyage-code-4", "voyage-code-3"];

    public static bool SupportsOutputDimension(string? model)
    {
        if (string.IsNullOrWhiteSpace(model)) return false;
        var m = model.Trim();
        foreach (var prefix in OutputDimensionModelPrefixes)
        {
            if (m.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>
    /// The tag stored beside every vector this provider produced (<c>voyage:voyage-4-large:1024</c>): the
    /// provider, the model and the output dimension, so vectors from another provider, model or
    /// dimension are never compared with these. Capped to fit the 64-character model-id columns once the
    /// companion's <c>sem:</c> prefix is added.
    /// </summary>
    public static string ModelTag(string? model)
    {
        var name = string.IsNullOrWhiteSpace(model) ? DefaultModel : model.Trim();
        var dimension = SupportsOutputDimension(name) ? OutputDimension.ToString() : "default";
        var tag = $"{ProviderCode}:{name}:{dimension}";
        return tag.Length <= 60 ? tag : tag[..60];
    }

    /// <summary>
    /// Voyage's <c>POST /embeddings</c> body. It is NOT the OpenAI shape: it takes <c>input_type</c> and
    /// <c>output_dimension</c> and rejects OpenAI's <c>dimensions</c>. <c>document</c> is for text that is
    /// stored and searched; <c>query</c> is for the text a learner types. A dictionary, so the snake_case
    /// keys are exact whatever naming policy the serializer carries.
    /// </summary>
    public static Dictionary<string, object?> BuildEmbeddingsPayload(
        string model, IReadOnlyList<string> input, bool isQuery, bool plain = false)
    {
        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["input"] = input,
            ["truncation"] = true,
        };

        // `plain` omits input_type: both sides of a comparison are the same kind of short text (a
        // learner's question against stored questions), so Voyage's query/document prompts would only
        // push every similarity down. Embeddings made with and without input_type are compatible.
        if (!plain) payload["input_type"] = isQuery ? "query" : "document";
        if (SupportsOutputDimension(model)) payload["output_dimension"] = OutputDimension;
        return payload;
    }

    /// <summary>True for <c>voyageai.com</c> and any subdomain of it.</summary>
    public static bool IsVoyageHost(string? host)
        => !string.IsNullOrWhiteSpace(host)
           && (host.Equals("voyageai.com", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".voyageai.com", StringComparison.OrdinalIgnoreCase));

    public static bool IsVoyageBaseUrl(string? baseUrl)
        => Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && IsVoyageHost(uri.Host);

    /// <summary>
    /// True for the embeddings-only Voyage row, by registry code or by host. Voyage has no
    /// <c>/chat/completions</c>, so no chat feature, grading hop or implicit default may ever resolve to
    /// it; the capability gate, the default-eligibility rule and the pipeline hop picker all ask this.
    /// </summary>
    public static bool IsEmbeddingsOnlyProvider(string? code, string? baseUrl)
        => string.Equals(code?.Trim(), ProviderCode, StringComparison.OrdinalIgnoreCase)
           || IsVoyageBaseUrl(baseUrl);
}
