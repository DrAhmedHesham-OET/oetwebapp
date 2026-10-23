using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant.Tools;
using OetLearner.Api.Services.Companion;

namespace OetLearner.Api.Services.AiAssistant.Indexing;

/// <summary>
/// Background indexer that scans the repository for supported files, chunks them,
/// generates embeddings, and stores them in the database.
///
/// Supported file types: .ts, .tsx, .cs, .json, .md, .yaml, .yml
/// Skipped directories: node_modules, .git, dist, coverage, .next, bin, obj
///
/// Uses SHA-256 content hashing for deduplication — unchanged chunks are not re-indexed.
/// Processes files in batches of 10.
/// </summary>
public sealed class CodebaseIndexer : ICodebaseIndexer
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ICodeChunker _chunker;
    private readonly IEmbeddingService _embeddingService;
    private readonly IConfiguration _configuration;
    private readonly ILogger<CodebaseIndexer> _logger;

    // Logged once per process lifetime (not per 6-hour cycle) so a
    // permanently-missing root (e.g. the production image, which ships
    // compiled output only — see ResolveRepositoryRoot) reads as one informative
    // line instead of recurring "failure" spam in the logs.
    private static int _missingRootWarned;

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".cs", ".json", ".md", ".yaml", ".yml",
        ".ps1", ".py", ".sql", ".css", ".kt", ".kts", ".java", ".swift", ".m", ".mm", ".gradle"
    };

    private static readonly HashSet<string> SupportedRootPrefixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "app", "components", "lib", "hooks", "contexts", "types",
        "backend", "tests", "docs", "rulebooks", "scripts",
        "messages", "config", "public", "agent-gateway",
        "android", "ios", "capacitor-web", "tools", "ops", "agents",
    };

    // Admin-editable (Admin > Settings > All backend tunables); the defaults are the original list.
    private static HashSet<string> SkippedDirectories => new(
        OetLearner.Api.Services.TunableConfig.Tunables.AiIndexSkippedDirectories.Value, StringComparer.OrdinalIgnoreCase);

    private static int FileBatchSize => OetLearner.Api.Services.TunableConfig.Tunables.AiIndexFileBatchSize.Value;

    // In-memory progress tracking
    private volatile bool _isRunning;
    private int _totalFiles;
    private int _indexedFiles;
    private DateTimeOffset? _lastCompleted;

    public CodebaseIndexer(
        IServiceScopeFactory scopeFactory,
        ICodeChunker chunker,
        IEmbeddingService embeddingService,
        IConfiguration configuration,
        ILogger<CodebaseIndexer> logger)
    {
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _chunker = chunker ?? throw new ArgumentNullException(nameof(chunker));
        _embeddingService = embeddingService ?? throw new ArgumentNullException(nameof(embeddingService));
        _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task<IndexingStatus> GetStatusAsync(CancellationToken ct)
    {
        var resolution = ResolveRepositoryRoot();
        return Task.FromResult(new IndexingStatus(_isRunning, _totalFiles, _indexedFiles, _lastCompleted)
        {
            // Surfaced so an operator can tell "indexed nothing" from "there is nothing here to
            // index". Those were indistinguishable before: both reported 0 files.
            SourceAvailable = resolution.HasSource,
            SourceRootReason = resolution.Reason,
            SourceRoot = resolution.Root,
        });
    }

    public async Task IndexFullAsync(CancellationToken ct)
    {
        if (_isRunning)
        {
            _logger.LogWarning("Indexing already in progress — skipping.");
            return;
        }

        _isRunning = true;
        _indexedFiles = 0;

        try
        {
            var resolution = ResolveRepositoryRoot();
            if (!resolution.HasSource)
            {
                LogMissingRepositoryRootOnce(resolution.Reason);
                return;
            }

            var repoRoot = resolution.Root!;
            var files = DiscoverFiles(repoRoot);
            _totalFiles = files.Count;
            _logger.LogInformation("Starting full codebase indexing: {Count} files found.", files.Count);

            var fileBatchSize = FileBatchSize; // fixed for the whole pass so an admin edit cannot skip or repeat files
            for (int i = 0; i < files.Count; i += fileBatchSize)
            {
                ct.ThrowIfCancellationRequested();

                var batch = files.Skip(i).Take(fileBatchSize).ToList();
                await IndexBatchAsync(batch, repoRoot, ct);
                _indexedFiles += batch.Count;
            }

            _lastCompleted = DateTimeOffset.UtcNow;
            _logger.LogInformation("Full codebase indexing completed. {Count} files indexed.", _indexedFiles);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Codebase indexing was cancelled.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during full codebase indexing.");
        }
        finally
        {
            _isRunning = false;
        }
    }

    public async Task IndexFileAsync(string filePath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        var resolution = ResolveRepositoryRoot();
        if (!resolution.HasSource)
        {
            LogMissingRepositoryRootOnce(resolution.Reason);
            return;
        }

        var repoRoot = resolution.Root!;

        var fullPath = Path.IsPathRooted(filePath)
            ? filePath
            : Path.Combine(repoRoot, filePath);

        if (!File.Exists(fullPath))
        {
            _logger.LogWarning("File not found for indexing: {FilePath}", filePath);
            return;
        }

        await IndexBatchAsync(new[] { fullPath }, repoRoot, ct);
    }

    private async Task IndexBatchAsync(IReadOnlyList<string> filePaths, string repoRoot, CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var allChunks = new List<(CodeChunk chunk, string relativePath, string hash)>();

        foreach (var filePath in filePaths)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                if (!File.Exists(filePath))
                    continue;

                var content = await File.ReadAllTextAsync(filePath, ct);
                if (string.IsNullOrWhiteSpace(content))
                    continue;

                var relativePath = Path.GetRelativePath(repoRoot, filePath).Replace('\\', '/');
                var language = GetLanguageFromExtension(Path.GetExtension(filePath));
                var chunks = _chunker.ChunkFile(relativePath, content, language);

                foreach (var chunk in chunks)
                {
                    var hash = ComputeHash(chunk.Content);
                    allChunks.Add((chunk, relativePath, hash));
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to process file: {FilePath}", filePath);
            }
        }

        if (allChunks.Count == 0)
            return;

        // Check which chunks already exist with same hash (dedup)
        var hashes = allChunks.Select(c => c.hash).Distinct().ToList();
        var existingHashes = await db.AiCodebaseChunks
            .Where(c => hashes.Contains(c.ContentHash))
            .Select(c => c.ContentHash)
            .ToListAsync(ct);

        var existingHashSet = new HashSet<string>(existingHashes);

        var newChunks = allChunks.Where(c => !existingHashSet.Contains(c.hash)).ToList();
        if (newChunks.Count == 0)
            return;

        // Remove old chunks for files we're re-indexing
        var filesToReindex = newChunks.Select(c => c.relativePath).Distinct().ToList();
        var oldChunks = await db.AiCodebaseChunks
            .Where(c => filesToReindex.Contains(c.FilePath))
            .ToListAsync(ct);
        if (oldChunks.Count > 0)
        {
            db.AiCodebaseChunks.RemoveRange(oldChunks);
        }

        // Generate embeddings for new chunks: SEMANTIC vectors only, labelled with the model that
        // produced them. With no semantic provider (or a provider failure) the chunks are stored
        // without a vector and found by keyword; the embedding repair pass fills them in later.
        // A hash fallback is never stored: it ranks on noise.
        var texts = newChunks.Select(c => StoredEmbeddingRepair.ForEmbedding(c.chunk.Content)).ToList();
        string? semanticLabel = null;
        List<float[]>? embeddings = null;
        try
        {
            semanticLabel = CompanionIndexWriter.SemanticLabel(await _embeddingService.TryGetSemanticModelAsync(ct));
            if (semanticLabel is not null)
            {
                embeddings = await _embeddingService.TryEmbedSemanticBatchAsync(texts, ct);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // A registry/DB error or a provider timeout: the chunks are stored without vectors.
            _logger.LogWarning(ex, "Codebase chunks indexed without vectors; the repair pass will embed them.");
            embeddings = null;
        }

        // Store new chunks
        for (int i = 0; i < newChunks.Count; i++)
        {
            var (chunk, relativePath, hash) = newChunks[i];
            float[]? vector = embeddings is not null && i < embeddings.Count && embeddings[i] is { Length: > 0 } v
                ? v
                : null;
            var entity = new AiCodebaseChunk
            {
                Id = Guid.NewGuid().ToString("N"),
                FilePath = relativePath,
                StartLine = chunk.StartLine,
                EndLine = chunk.EndLine,
                Content = chunk.Content,
                Language = chunk.Language,
                ChunkType = "block",
                SymbolName = chunk.Symbol,
                Embedding = vector is null ? null : new Pgvector.Vector(vector),
                EmbeddingModelId = vector is null ? null : semanticLabel,
                EmbeddedAt = vector is null ? null : DateTimeOffset.UtcNow,
                ContentHash = hash,
                IndexedAt = DateTimeOffset.UtcNow
            };
            db.AiCodebaseChunks.Add(entity);
        }

        await db.SaveChangesAsync(ct);
        _logger.LogDebug("Indexed {Count} new chunks from {FileCount} files.", newChunks.Count, filesToReindex.Count);
    }

    private List<string> DiscoverFiles(string rootPath)
    {
        var files = new List<string>();
        var skippedDirectories = SkippedDirectories;
        var maxFileBytes = OetLearner.Api.Services.TunableConfig.Tunables.AiIndexMaxFileKb.Value * 1024L;

        try
        {
            foreach (var file in Directory.EnumerateFiles(rootPath, "*", SearchOption.AllDirectories))
            {
                var ext = Path.GetExtension(file);
                if (!SupportedExtensions.Contains(ext))
                    continue;

                // Check if any segment of the path is a skipped directory
                var relativePath = Path.GetRelativePath(rootPath, file);
                var segments = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Any(s => skippedDirectories.Contains(s)))
                    continue;

                // The admin chatbot has full codebase access: index the whole
                // platform surface, not just the original 4 folders.
                if (segments.Length == 0 || !SupportedRootPrefixes.Contains(segments[0]))
                    continue;

                // Skip very large files (default > 100KB)
                var fileInfo = new FileInfo(file);
                if (fileInfo.Length > maxFileBytes)
                    continue;

                files.Add(file);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error discovering files in {Root}", rootPath);
        }

        return files;
    }

    /// <summary>
    /// Resolves the source tree to scan, using the ONE shared definition
    /// (<see cref="RepoRootResolver"/>) rather than a second copy of the heuristic.
    ///
    /// <para>
    /// The duplicated resolver was the root cause of two contradictory behaviours: the filesystem
    /// tools fell back to the current directory and "worked" against the publish output while this
    /// returned null and the index silently never built. Both are now the same answer, and the
    /// reason is available for the status endpoint and the startup log.
    /// </para>
    ///
    /// <para>
    /// In production the source tree is mounted read-only at <c>/srv/source</c> and
    /// <c>CODEBASE_INDEX_ROOT</c> points at it. Without that mount this returns null and the
    /// indexing tools report that source is unavailable rather than pretending to be empty.
    /// </para>
    /// </summary>
    private RepoRootResolution ResolveRepositoryRoot()
        => RepoRootResolver.Resolve(_configuration);

    /// <summary>
    /// Warns once per process lifetime instead of every indexing cycle (every 6h, per
    /// CodebaseIndexerHostedService) when no source tree can be resolved. The reason is now the
    /// resolver's own, so the log says WHICH candidate failed rather than asserting that no
    /// CODEBASE_INDEX_ROOT and no .git ancestor exist — which was not the whole story.
    /// </summary>
    private void LogMissingRepositoryRootOnce(string reason)
    {
        if (Interlocked.Exchange(ref _missingRootWarned, 1) == 0)
        {
            _logger.LogWarning(
                "Codebase indexing is unavailable — no project source could be resolved. {Reason} " +
                "Mount a source checkout read-only and set CODEBASE_INDEX_ROOT to make the admin " +
                "codebase-search tools work. Until then they will report that source is unavailable " +
                "rather than returning empty results. This warning will not repeat.",
                reason);
        }
    }

    private static string GetLanguageFromExtension(string extension) => extension.ToLowerInvariant() switch
    {
        ".ts" => "typescript",
        ".tsx" => "tsx",
        ".cs" => "csharp",
        ".json" => "json",
        ".md" => "markdown",
        ".yaml" or ".yml" => "yaml",
        ".js" => "javascript",
        ".jsx" => "jsx",
        ".kt" or ".kts" => "kotlin",
        ".java" => "java",
        ".swift" => "swift",
        ".m" or ".mm" => "objective-c",
        ".gradle" => "gradle",
        _ => "unknown"
    };

    private static string ComputeHash(string content)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
