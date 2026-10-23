using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Ai;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.AiAssistant.Indexing;

/// <summary>
/// Generates embeddings via the OpenAI-compatible embeddings endpoint.
/// Falls back to a deterministic hash-based local embedding when no
/// embedding provider is configured.
///
/// The SEMANTIC-only methods (<see cref="TryGetSemanticModelAsync"/>, <see cref="TryEmbedSemanticBatchAsync"/>)
/// prefer the Voyage AI registry row (<see cref="VoyageProviderDefaults"/>) when it is active AND holds a
/// key, and are otherwise exactly the gateway path. The hash-vector methods never use Voyage.
///
/// Docker/Migration Notes:
/// - PostgreSQL needs pgvector extension: CREATE EXTENSION IF NOT EXISTS vector;
/// - Docker image should be pgvector/pgvector:pg17 instead of postgres:17-alpine
/// - NuGet package needed: Pgvector.EntityFrameworkCore
/// - The embedding column type in EF migration should be: .HasColumnType("vector(1536)")
/// </summary>
public sealed class EmbeddingService : IEmbeddingService
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IOptions<AiProviderOptions> _options;
    private readonly IRuntimeSettingsProvider _settingsProvider;
    private readonly IAiProviderRegistry _providerRegistry;
    private readonly ILogger<EmbeddingService> _logger;
    private readonly IDirectAiCallRecorder? _usageRecorder;

    /// <summary>The <c>vector(1536)</c> column width; shorter provider vectors are zero-padded to it.</summary>
    internal const int DefaultDimension = 1536;
    // Texts per embeddings request (admin tunable ai.embedding_batch_size; Voyage accepts up to 1000 inputs / 120K tokens).
    private static int BatchSize => OetLearner.Api.Services.TunableConfig.Tunables.AiEmbeddingBatchSize.Value;

    // The registry client refuses redirects, so a 30x can never leave the host the SSRF guard checked.
    private static readonly TimeSpan VoyageTimeout = TimeSpan.FromSeconds(60);

    public EmbeddingService(
        IHttpClientFactory httpClientFactory,
        IOptions<AiProviderOptions> options,
        IRuntimeSettingsProvider settingsProvider,
        IAiProviderRegistry providerRegistry,
        ILogger<EmbeddingService> logger,
        IDirectAiCallRecorder? usageRecorder = null)
    {
        _httpClientFactory = httpClientFactory ?? throw new ArgumentNullException(nameof(httpClientFactory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _settingsProvider = settingsProvider ?? throw new ArgumentNullException(nameof(settingsProvider));
        _providerRegistry = providerRegistry ?? throw new ArgumentNullException(nameof(providerRegistry));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _usageRecorder = usageRecorder;
    }

    /// <summary>The Voyage row as resolved for one call: base URL, decrypted key, model, and the row's
    /// per-1K-token price (admin-editable on /admin/ai-providers).</summary>
    private sealed record VoyageTarget(string BaseUrl, string ApiKey, string Model, decimal PricePer1kTokens);

    /// <summary>
    /// The Voyage row when it is ACTIVE and holds a readable key, else null (the registry returns only
    /// active rows and null for a keyless or undecryptable one). Never logs or returns the key beyond
    /// the in-memory target.
    /// </summary>
    private async Task<VoyageTarget?> TryResolveVoyageAsync(CancellationToken ct)
    {
        var row = await _providerRegistry.FindByCodeAsync(VoyageProviderDefaults.ProviderCode, ct);
        // The keyless/inactive case is the common one until the owner pastes the key: one cheap query.
        if (row is null || string.IsNullOrWhiteSpace(row.BaseUrl) || string.IsNullOrWhiteSpace(row.EncryptedApiKey))
            return null;

        var apiKey = await _providerRegistry.GetPlatformKeyAsync(row.Code, ct);
        if (string.IsNullOrWhiteSpace(apiKey)) return null;

        var model = string.IsNullOrWhiteSpace(row.DefaultModel)
            ? VoyageProviderDefaults.DefaultModel
            : row.DefaultModel.Trim();
        return new VoyageTarget(row.BaseUrl.Trim(), apiKey, model, row.PricePer1kPromptTokens);
    }

    public async Task<float[]> EmbedAsync(string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new float[DefaultDimension];

        var results = await EmbedBatchAsync(new[] { text }, ct);
        return results[0];
    }

    // One query text through the SAME provider TryGetSemanticModelAsync names (Voyage when its row is active
    // and keyed, else the gateway), so a vector from here is always comparable with vectors stored under
    // that model tag. Retrieval must never compare a hash vector as semantic evidence; API failures
    // propagate to the caller's keyword fallback.
    public async Task<float[]?> TryEmbedSemanticAsync(string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var vectors = await TryEmbedSemanticBatchAsync(new[] { text }, ct, isQuery: true);
        return vectors is { Count: 1 } ? vectors[0] : null;
    }

    public async Task<string?> TryGetSemanticModelAsync(CancellationToken ct)
    {
        // An active Voyage row WITH a key is the semantic provider. Its tag carries provider + model +
        // output dimension, so vectors from another provider or model are never compared with these.
        if (await TryResolveVoyageAsync(ct) is { } voyage)
            return VoyageProviderDefaults.ModelTag(voyage.Model);

        var effective = await _settingsProvider.GetAsync(ct);
        var baseUrl = effective.AiGateway.BaseUrl;
        if (string.IsNullOrWhiteSpace(baseUrl)
            || string.IsNullOrWhiteSpace(_options.Value.ApiKey)
            || IsUbagEmbeddingsBaseUrl(baseUrl))
        {
            return null;
        }

        var model = effective.AiAssistant.EmbeddingModel;
        return string.IsNullOrWhiteSpace(model) ? null : model.Trim();
    }

    public async Task<List<float[]>?> TryEmbedSemanticBatchAsync(
        IReadOnlyList<string> texts, CancellationToken ct, bool isQuery = false, bool plain = false)
    {
        if (texts == null || texts.Count == 0)
            return new List<float[]>();

        // Voyage when its row is active and keyed; otherwise exactly the gateway path below. A Voyage
        // failure propagates (never hash vectors, never a silent switch to the gateway): the caller
        // stores these vectors under the tag TryGetSemanticModelAsync returned for the same provider.
        var voyage = await TryResolveVoyageAsync(ct);
        string baseUrl;
        string apiKey;
        string model;
        if (voyage is not null)
        {
            baseUrl = voyage.BaseUrl;
            apiKey = voyage.ApiKey;
            model = voyage.Model;
        }
        else
        {
            var effective = await _settingsProvider.GetAsync(ct);
            var gatewayBaseUrl = effective.AiGateway.BaseUrl;
            var gatewayKey = _options.Value.ApiKey;
            if (string.IsNullOrWhiteSpace(gatewayBaseUrl) || string.IsNullOrWhiteSpace(gatewayKey)
                || IsUbagEmbeddingsBaseUrl(gatewayBaseUrl))
                return null;

            baseUrl = gatewayBaseUrl;
            apiKey = gatewayKey;
            model = effective.AiAssistant.EmbeddingModel;
        }

        // The same question is never embedded (and billed) twice within the cache window.
        string? cacheKey = null;
        if (texts.Count == 1 && (isQuery || plain))
        {
            cacheKey = $"{(voyage is null ? "gw" : "vy")}|{model}|{(isQuery ? 'q' : 'd')}{(plain ? 'p' : 'n')}|{texts[0]}";
            if (EmbeddingQueryCache.TryGet(cacheKey, out var cached)) return new List<float[]> { cached };
        }

        var all = new List<float[]>(texts.Count);
        var batchSize = BatchSize;
        for (var i = 0; i < texts.Count; i += batchSize)
        {
            ct.ThrowIfCancellationRequested();
            var batch = texts.Skip(i).Take(batchSize).ToList();
            var vectors = await CallEmbeddingApiAsync(
                batch, baseUrl, apiKey, model, ct, uniqueOperation: true, voyage: voyage, isQuery: isQuery, plain: plain);
            if (vectors.Count != batch.Count)
                throw new InvalidOperationException("The embedding provider returned an unexpected number of vectors.");
            all.AddRange(vectors);
        }

        if (cacheKey is not null && all.Count == 1) EmbeddingQueryCache.Store(cacheKey, all[0]);
        return all;
    }

    public async Task<List<float[]>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        if (texts == null || texts.Count == 0)
            return new List<float[]>();

        var opts = _options.Value;
        // DB-over-env: BaseUrl + embedding model come from the merged runtime
        // view (admin-configurable). The provider API key stays env/registry-
        // managed via AiProviderOptions — never overridden from RuntimeSettings.
        var effective = await _settingsProvider.GetAsync(ct);
        var baseUrl = effective.AiGateway.BaseUrl;
        var embeddingModel = effective.AiAssistant.EmbeddingModel;
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(opts.ApiKey))
        {
            _logger.LogWarning("No embedding provider configured — falling back to local hash-based embeddings.");
            return texts.Select(t => GenerateLocalEmbedding(t)).ToList();
        }

        // UBAG divert: the ubag facade serves POST /embeddings in the exact
        // OpenAI shape with deterministic hash vectors. When the configured
        // embedding BaseUrl points at the UBAG facade (same host the ubag
        // provider row uses), call {base}/embeddings directly instead of the
        // configured provider — zero call-site changes for every consumer
        // (CodebaseIndexer, CodebaseRetriever, recording embed, exemplars).
        if (IsUbagEmbeddingsBaseUrl(baseUrl))
        {
            return await CallUbagEmbeddingsAsync(texts, baseUrl, opts.ApiKey, embeddingModel, ct);
        }

        var allEmbeddings = new List<float[]>(texts.Count);

        var batchSize = BatchSize;
        for (int i = 0; i < texts.Count; i += batchSize)
        {
            ct.ThrowIfCancellationRequested();

            var batch = texts.Skip(i).Take(batchSize).ToList();
            try
            {
                var batchResults = await CallEmbeddingApiAsync(batch, baseUrl, opts.ApiKey, embeddingModel, ct);
                allEmbeddings.AddRange(batchResults);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Embedding API call failed for batch starting at index {Index}. Falling back to local embeddings.", i);
                allEmbeddings.AddRange(batch.Select(t => GenerateLocalEmbedding(t)));
            }
        }

        return allEmbeddings;
    }

    /// <summary>True when the configured embedding BaseUrl targets the UBAG
    /// OpenAI facade (same internal host as the ubag provider row). The
    /// facade serves <c>POST {base}/embeddings</c> in the OpenAI shape, so the
    /// standard embeddings call below works unchanged — this only switches
    /// the response parsing/recorded provider id to the facade contract.
    /// Matching is host-based (SSRF guard already constrains the row), so
    /// admins point embeddings at UBAG by setting the embedding BaseUrl to
    /// the facade URL in the runtime settings.</summary>
    private static bool IsUbagEmbeddingsBaseUrl(string baseUrl)
        => baseUrl.Contains("ubag-vps-gateway-1", StringComparison.OrdinalIgnoreCase)
        || baseUrl.TrimEnd('/').EndsWith("/v1/openai", StringComparison.OrdinalIgnoreCase);

    /// <summary>Calls the UBAG facade <c>POST /embeddings</c> (OpenAI shape,
    /// deterministic hash vectors) and parses the indexed float arrays. Same
    /// batching, lease, usage-recording, and hash-fallback semantics as the
    /// standard path — only the provider id and response contract differ.
    /// Vectors are deterministic, NOT semantic (documented on the facade).</summary>
    private async Task<List<float[]>> CallUbagEmbeddingsAsync(
        IReadOnlyList<string> texts, string baseUrl, string apiKey, string model, CancellationToken ct)
    {
        var allEmbeddings = new List<float[]>(texts.Count);
        var batchSize = BatchSize;
        for (int i = 0; i < texts.Count; i += batchSize)
        {
            ct.ThrowIfCancellationRequested();
            var batch = texts.Skip(i).Take(batchSize).ToList();
            try
            {
                var batchResults = await CallEmbeddingApiAsync(batch, baseUrl, apiKey, model, ct);
                allEmbeddings.AddRange(batchResults);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "UBAG embeddings call failed for batch starting at index {Index}. Falling back to local embeddings.", i);
                allEmbeddings.AddRange(batch.Select(t => GenerateLocalEmbedding(t)));
            }
        }

        return allEmbeddings;
    }

    /// <param name="uniqueOperation">
    /// True gives the call its own short random operation id. The legacy key,
    /// <c>{model}:{sha256-hex}</c>, is 70+ characters in a <c>varchar(64)</c> column, so the
    /// operation store refuses the call before the provider is reached (the embedding then
    /// falls back to a meaningless hash vector), and an identical request would be refused as a
    /// duplicate even if it fit. Only the semantic-only methods (<see cref="TryEmbedSemanticBatchAsync"/>,
    /// used by the companion index, its repair pass and the Sami matcher) pass true; the other
    /// callers (codebase tools, Writing scenarios, live-class recordings) keep their existing
    /// behaviour on purpose, because their stored vectors are hash vectors and giving them real
    /// query vectors would make their similarity ranking worse, not better.
    /// </param>
    /// <param name="voyage">
    /// Non-null sends the Voyage-shaped request (<see cref="VoyageProviderDefaults.BuildEmbeddingsPayload"/>)
    /// and records the call under provider id <c>voyage</c> with its billed tokens and the row's price.
    /// Null is the existing OpenAI-shaped request, unchanged. <paramref name="isQuery"/> only matters
    /// to Voyage (<c>input_type</c>).
    /// </param>
    private async Task<List<float[]>> CallEmbeddingApiAsync(
        List<string> texts, string baseUrl, string apiKey, string model, CancellationToken ct,
        bool uniqueOperation = false, VoyageTarget? voyage = null, bool isQuery = false, bool plain = false)
    {
        // Same guard every registry row obeys (https, no loopback / IP literal / private address),
        // run immediately before provider traffic.
        if (voyage is not null)
        {
            var unsafeBaseUrlReason = AiProviderConnectionTester.GetUnsafeBaseUrlReason(baseUrl);
            if (unsafeBaseUrlReason is not null)
                throw new InvalidOperationException(unsafeBaseUrlReason);
        }

        // A provider that is known to be refusing work is not called again until it has had time to recover.
        if (voyage is not null) EmbeddingProviderHealth.ThrowIfBlocked(EmbeddingPurpose.Name, DateTimeOffset.UtcNow);

        var providerId = voyage is null ? "openai-embeddings" : VoyageProviderDefaults.ProviderCode;

        var client = _httpClientFactory.CreateClient(voyage is null ? "AiEmbedding" : "AiRegistryClient");
        if (voyage is not null) client.Timeout = VoyageTimeout;
        var normalizedBaseUrl = baseUrl.TrimEnd('/');
        client.BaseAddress = new Uri(normalizedBaseUrl + "/");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        // Voyage rejects OpenAI's `dimensions` and needs `input_type` / `output_dimension`.
        object payload = voyage is null
            ? new
            {
                model,
                input = texts,
                dimensions = DefaultDimension
            }
            : VoyageProviderDefaults.BuildEmbeddingsPayload(model, texts, isQuery, plain);

        var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });

        var request = new HttpRequestMessage(HttpMethod.Post, "embeddings")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

        DirectAiOperationLease? lease = null;
        if (_usageRecorder is not null)
        {
            var requestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
            lease = await _usageRecorder.BeginOperationAsync(new DirectAiOperationRequest
            {
                FeatureCode = AiFeatureCodes.EmbeddingsGenerate,
                Module = "embeddings",
                ResourceId = uniqueOperation ? Guid.NewGuid().ToString("N") : $"{model}:{requestHash}",
                ResourceType = "embedding_batch",
                RequestHash = requestHash,
                OperationClass = AiOperationClass.AdminBatch,
                AllowRetryAfterFailure = true,
            }, ct, uniqueOperation ? 0.0001m : null);
            if (!lease.CanProceed)
                throw new InvalidOperationException($"Embeddings are unavailable ({lease.Reason}).");
        }

        var startedAt = DateTimeOffset.UtcNow;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        HttpResponseMessage response;
        try
        {
            if (_usageRecorder is not null && lease is not null)
            {
                response = await DirectAiOperationReconciler.RunAsync(
                    _usageRecorder,
                    lease,
                    providerId,
                    async () => await client.SendAsync(request, ct),
                    ct);
            }
            else
            {
                response = await client.SendAsync(request, ct);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException or TimeoutException)
        {
            // A timeout or a connection failure was never recorded before, so the daily report undercounted failures.
            sw.Stop();
            if (voyage is not null) EmbeddingProviderHealth.Failed(null, null, DateTimeOffset.UtcNow);
            if (_usageRecorder is not null && lease is not null)
            {
                await _usageRecorder.RecordFailureAsync(
                    new AiUsageContext(
                        UserId: null, AuthAccountId: null, TenantId: null,
                        FeatureCode: AiFeatureCodes.EmbeddingsGenerate,
                        RulebookVersion: null, PromptTemplateId: null,
                        SystemPrompt: null, UserPrompt: null, StartedAt: startedAt),
                    providerId, model, AiCallOutcome.ProviderError,
                    ex is HttpRequestException ? "network_error" : "timeout", ex.GetType().Name,
                    (int)sw.ElapsedMilliseconds, $"embeddings.failed;src={EmbeddingPurpose.Name ?? "other"}", CancellationToken.None,
                    operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
            }

            throw;
        }

        if (!response.IsSuccessStatusCode)
        {
            sw.Stop();
            if (voyage is not null)
                EmbeddingProviderHealth.Failed(response.StatusCode, response.Headers.RetryAfter?.Delta, DateTimeOffset.UtcNow);

            // WHY it failed, in the usage record: the provider's own one-line reason (never our input).
            string detail = "embedding_http_error";
            try
            {
                var body = await response.Content.ReadAsStringAsync(CancellationToken.None);
                var oneLine = body.ReplaceLineEndings(" ").Trim();
                if (oneLine.Length > 0) detail = "embedding_http_error: " + (oneLine.Length <= 300 ? oneLine : oneLine[..300]);
            }
            catch
            {
                // The status code alone is already recorded.
            }

            if (_usageRecorder is not null && lease is not null)
            {
                await _usageRecorder.RecordFailureAsync(
                    new AiUsageContext(
                        UserId: null, AuthAccountId: null, TenantId: null,
                        FeatureCode: AiFeatureCodes.EmbeddingsGenerate,
                        RulebookVersion: null, PromptTemplateId: null,
                        SystemPrompt: null, UserPrompt: null, StartedAt: startedAt),
                    providerId, model, AiCallOutcome.ProviderError,
                    $"http_{(int)response.StatusCode}", detail,
                    (int)sw.ElapsedMilliseconds, $"embeddings.failed;src={EmbeddingPurpose.Name ?? "other"}", ct,
                    operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);

                // Close the Voyage operation so a rate-limited bulk build does not leave a leased
                // operation and its budget hold behind for every refused batch.
                if (voyage is not null && lease.OperationId is not null)
                {
                    await _usageRecorder.CompleteOperationAsync(
                        lease.OperationId,
                        AiOperationState.FailedTerminal,
                        null,
                        providerId,
                        model,
                        CancellationToken.None,
                        lease.BudgetReservation);
                }
            }
            response.EnsureSuccessStatusCode();
        }

        var responseJson = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(responseJson);

        var data = doc.RootElement.GetProperty("data");
        var results = new List<float[]>(texts.Count);

        foreach (var item in data.EnumerateArray().OrderBy(e => e.GetProperty("index").GetInt32()))
        {
            var embeddingArray = item.GetProperty("embedding");
            var embedding = new float[embeddingArray.GetArrayLength()];
            int idx = 0;
            foreach (var val in embeddingArray.EnumerateArray())
            {
                embedding[idx++] = val.ValueKind == JsonValueKind.Number ? val.GetSingle() : 0f;
            }
            results.Add(embedding);
        }

        // A Voyage vector wider than the column would be silently truncated below, which is not a
        // meaning-preserving operation; refuse it instead (the capability probe reports the same).
        if (voyage is not null && results.Any(r => r.Length > DefaultDimension))
            throw new InvalidOperationException(
                $"The embedding model '{model}' returned vectors wider than {DefaultDimension}; choose a model/dimension that fits.");

        // UBAG facade serves deterministic hash vectors (same contract shape,
        // float arrays). Pad/truncate defensively so a dimension drift can
        // never corrupt a vector column — the failure mode is a padded row,
        // never a short write. (Zero padding preserves cosine similarity.)
        for (var i = 0; i < results.Count; i++)
        {
            if (results[i].Length != DefaultDimension)
            {
                var normalized = new float[DefaultDimension];
                Array.Copy(results[i], normalized, Math.Min(results[i].Length, DefaultDimension));
                results[i] = normalized;
            }
        }

        sw.Stop();
        if (voyage is not null) EmbeddingProviderHealth.Succeeded();
        if (_usageRecorder is not null && lease is not null)
        {
            var approxTokens = texts.Sum(t => Math.Max(1, t.Length / 4));
            var costUsd = Math.Max(0.00001m, approxTokens * 0.00000002m);
            AiUsage? usage = null;
            if (voyage is not null)
            {
                // Voyage reports the billed tokens; the chars/4 estimate only covers an absent field.
                // Cost is the row's own per-1K price (seeded as an estimate to verify, admin-editable).
                var billedTokens = approxTokens;
                if (doc.RootElement.TryGetProperty("usage", out var usageElement)
                    && usageElement.ValueKind == JsonValueKind.Object
                    && usageElement.TryGetProperty("total_tokens", out var totalTokens)
                    && totalTokens.TryGetInt32(out var reported)
                    && reported > 0)
                {
                    billedTokens = reported;
                }

                usage = new AiUsage { PromptTokens = billedTokens };
                costUsd = billedTokens / 1000m * voyage.PricePer1kTokens;
            }

            var usageId = await _usageRecorder.RecordSuccessAsync(
                new AiUsageContext(
                    UserId: null, AuthAccountId: null, TenantId: null,
                    FeatureCode: AiFeatureCodes.EmbeddingsGenerate,
                    RulebookVersion: null, PromptTemplateId: null,
                    SystemPrompt: null, UserPrompt: null, StartedAt: startedAt),
                providerId, model, usage,
                (int)sw.ElapsedMilliseconds, $"embeddings.n={texts.Count};src={EmbeddingPurpose.Name ?? "other"}", costUsd, ct,
                operationId: lease.OperationId, attemptNumber: lease.AttemptNumber);
            if (lease.OperationId is not null)
            {
                await _usageRecorder.CompleteOperationAsync(
                    lease.OperationId,
                    AiOperationState.Completed,
                    usageId,
                    providerId,
                    model,
                    CancellationToken.None,
                    lease.BudgetReservation);
            }
        }

        return results;
    }

    /// <summary>
    /// Generates a deterministic local embedding using SHA-512 hash expanded
    /// to the target dimension. Not semantically meaningful but provides a
    /// stable vector for deduplication and basic distance calculations.
    /// </summary>
    private static float[] GenerateLocalEmbedding(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return new float[DefaultDimension];

        var embedding = new float[DefaultDimension];
        var bytes = Encoding.UTF8.GetBytes(text.ToLowerInvariant().Trim());

        // Generate enough hash bytes to fill the embedding
        int offset = 0;
        int iteration = 0;
        while (offset < DefaultDimension)
        {
            var input = new byte[bytes.Length + 4];
            Buffer.BlockCopy(bytes, 0, input, 0, bytes.Length);
            BitConverter.GetBytes(iteration).CopyTo(input, bytes.Length);

            var hash = SHA256.HashData(input);
            for (int i = 0; i < hash.Length && offset < DefaultDimension; i += 4)
            {
                // Convert 4 bytes to float in [-1, 1] range
                var intVal = BitConverter.ToInt32(hash, i);
                embedding[offset++] = intVal / (float)int.MaxValue;
            }
            iteration++;
        }

        // Normalize to unit vector
        var magnitude = MathF.Sqrt(embedding.Sum(x => x * x));
        if (magnitude > 0)
        {
            for (int i = 0; i < embedding.Length; i++)
                embedding[i] /= magnitude;
        }

        return embedding;
    }
}
