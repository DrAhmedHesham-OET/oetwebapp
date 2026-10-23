using System.Text;
using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant.Safety;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.AiAssistant.Tools;

/// <summary>
/// Writes or edits files on disk (admin only). Creates a backup before writing.
/// Security: directory whitelist, blocked filenames, max 100KB, secret scanning.
/// </summary>
public sealed class WriteFileTool : IAiToolExecutor
{
    public string Code => "write_file";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "path":{"type":"string","minLength":1,"maxLength":500,"description":"Relative file path within the project"},
        "content":{"type":"string","minLength":1,"description":"File content to write"},
        "createBackup":{"type":"boolean","description":"Whether to create a backup before writing (default true)"}
      },
      "required":["path","content"],
      "additionalProperties":false
    }
    """;

    // Admin > Settings > AI Assistant (max write size); 100 KB is the pre-wiring default.
    private long MaxFileSizeBytes => _settings.CurrentSnapshot?.Effective.AiAssistant.MaxWriteFileSizeBytes ?? 102_400;

    private static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".env", ".pem", ".key", ".pfx", ".p12",
    };

    private readonly ISafetyGuard _safetyGuard;
    private readonly IBackupService _backupService;
    private readonly ICircuitBreaker _circuitBreaker;
    private readonly IConfiguration _configuration;
    private readonly ILogger<WriteFileTool> _logger;
    private readonly IRuntimeSettingsProvider _settings;

    public WriteFileTool(
        ISafetyGuard safetyGuard,
        IBackupService backupService,
        ICircuitBreaker circuitBreaker,
        IConfiguration configuration,
        ILogger<WriteFileTool> logger,
        IRuntimeSettingsProvider settings)
    {
        _settings = settings;
        _safetyGuard = safetyGuard;
        _backupService = backupService;
        _circuitBreaker = circuitBreaker;
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        // Owner directive 2026-09-10: the admin AI Assistant is project-wise
        // read only -- it may inspect the codebase but never write to it.
        // Registry-level filtering (AiToolRegistry) already keeps this tool
        // out of the admin assistant's resolved tool list; this is
        // defence-in-depth against a stray AiFeatureToolGrant row.
        if (string.Equals(ctx.FeatureCode, AiFeatureCodes.AiAssistantAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null,
                "read_only_assistant", "The AI Assistant has read-only project access and cannot write files.");
        }

        // Circuit breaker check
        if (await _circuitBreaker.IsOpenAsync(Code, ct))
        {
            return new AiToolExecutionResult(AiToolOutcome.ExecutionError, null,
                "circuit_open", "Tool temporarily disabled due to repeated failures.");
        }

        // Safety guard check
        var safety = await _safetyGuard.CheckAsync(Code, args, ctx, ct);
        if (!safety.IsAllowed)
        {
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null, "safety_denied", safety.DenialReason);
        }

        // Parse args
        if (!args.TryGetProperty("path", out var pathElem) || string.IsNullOrWhiteSpace(pathElem.GetString()))
        {
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "path_required", "path is required");
        }
        if (!args.TryGetProperty("content", out var contentElem) || contentElem.GetString() is null)
        {
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "content_required", "content is required");
        }

        var relativePath = pathElem.GetString()!.Trim();
        var content = contentElem.GetString()!;
        var createBackup = !args.TryGetProperty("createBackup", out var backupFlag) || backupFlag.GetBoolean();

        // File size check
        var maxFileSizeBytes = MaxFileSizeBytes;
        if (Encoding.UTF8.GetByteCount(content) > maxFileSizeBytes)
        {
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null,
                "content_too_large", $"Content exceeds maximum size of {maxFileSizeBytes / 1024}KB.");
        }

        // Block dangerous extensions
        var extension = Path.GetExtension(relativePath);
        if (BlockedExtensions.Contains(extension))
        {
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null,
                "blocked_extension", $"Writing files with extension '{extension}' is not allowed.");
        }

        try
        {
            // Resolve full path anchored to the repo root -- same
            // RepoRootResolver every sibling read tool uses -- and re-check
            // containment after resolution. Unlike ReadFileTool/
            // ListDirectoryTool, this previously resolved a bare
            // Path.GetFullPath(relativePath) against the process's current
            // working directory with no root and no post-resolution check,
            // so filesystem safety depended entirely on SafetyGuard with no
            // second line of defense inside the tool that actually writes.
            var resolution = RepoRootResolver.Resolve(_configuration);
            if (!resolution.HasSource)
            {
                return new AiToolExecutionResult(AiToolOutcome.ProviderError, null,
                    "codebase_source_unavailable",
                    "No project source is available in this deployment. " + resolution.Reason);
            }

            var repoRoot = resolution.Root!;
            var fullPath = Path.GetFullPath(Path.Combine(repoRoot, relativePath));
            if (!fullPath.StartsWith(repoRoot, StringComparison.OrdinalIgnoreCase))
            {
                return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null,
                    "path_escape", "Resolved path escapes the repository root.");
            }

            // Create backup if file exists
            string? backupId = null;
            if (createBackup && File.Exists(fullPath))
            {
                backupId = await _backupService.BackupFileAsync(fullPath, ctx.UserId ?? "system", ct);
            }

            // Ensure directory exists
            var dir = Path.GetDirectoryName(fullPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // Write file
            await File.WriteAllTextAsync(fullPath, content, Encoding.UTF8, ct);

            await _circuitBreaker.RecordSuccessAsync(Code, ct);

            _logger.LogInformation("WriteFileTool: wrote {Path} ({Bytes} bytes) by {UserId}",
                relativePath, Encoding.UTF8.GetByteCount(content), ctx.UserId);

            var result = new
            {
                success = true,
                path = relativePath,
                bytes_written = Encoding.UTF8.GetByteCount(content),
                backup_id = backupId,
                created_new = backupId is null,
            };

            return new AiToolExecutionResult(AiToolOutcome.Success, ToJson(result));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _circuitBreaker.RecordFailureAsync(Code, ct);
            _logger.LogError(ex, "WriteFileTool: failed to write {Path}", relativePath);
            return new AiToolExecutionResult(AiToolOutcome.ExecutionError, null,
                "write_failed", $"Failed to write file: {ex.Message}");
        }
    }

    private static JsonElement ToJson(object payload) =>
        JsonDocument.Parse(JsonSerializer.Serialize(payload)).RootElement.Clone();
}
