using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiAssistant.Safety;
using OetLearner.Api.Services.AiTools;
using OetLearner.Api.Services.Settings;

namespace OetLearner.Api.Services.AiAssistant.Tools;

/// <summary>
/// Executes shell commands (admin only, heavily restricted).
/// Only allowlisted commands are permitted. Max timeout 120 seconds.
/// </summary>
public sealed class RunCommandTool : IAiToolExecutor
{
    public string Code => "run_command";
    public AiToolCategory Category => AiToolCategory.Write;
    public string JsonSchemaArgs => """
    {
      "type":"object",
      "properties":{
        "command":{"type":"string","minLength":1,"maxLength":500,"description":"The command to execute (must be in allowlist)"},
        "workingDirectory":{"type":"string","maxLength":500,"description":"Working directory (optional)"},
        "timeout":{"type":"integer","minimum":1,"maximum":120,"description":"Timeout in seconds (default 60, max 120)"}
      },
      "required":["command"],
      "additionalProperties":false
    }
    """;

    private const int MaxTimeoutSeconds = 120;
    // Admin > Settings > AI Assistant (command timeout); 60 s is the pre-wiring default. The 120 s cap still applies.
    private int DefaultTimeoutSeconds => _settings.CurrentSnapshot?.Effective.AiAssistant.CommandTimeoutSeconds ?? 60;

    /// <summary>
    /// Allowlist of commands. Only exact matches (or prefix matches for parameterized commands) are allowed.
    /// </summary>
    private static readonly string[] AllowedCommands =
    [
        "pnpm test",
        "pnpm run lint",
        "pnpm run build",
        "pnpm exec tsc --noEmit",
        "dotnet build",
        "dotnet test",
        "git status",
        "git log",
        "git diff",
    ];

    private readonly ISafetyGuard _safetyGuard;
    private readonly ICircuitBreaker _circuitBreaker;
    private readonly ILogger<RunCommandTool> _logger;
    private readonly IRuntimeSettingsProvider _settings;

    public RunCommandTool(
        ISafetyGuard safetyGuard,
        ICircuitBreaker circuitBreaker,
        ILogger<RunCommandTool> logger,
        IRuntimeSettingsProvider settings)
    {
        _settings = settings;
        _safetyGuard = safetyGuard;
        _circuitBreaker = circuitBreaker;
        _logger = logger;
    }

    public async Task<AiToolExecutionResult> ExecuteAsync(JsonElement args, AiToolContext ctx, CancellationToken ct)
    {
        // Owner directive 2026-09-10: the admin AI Assistant is project-wise
        // read only -- it may inspect the codebase but never execute
        // commands against it, even allowlisted ones (build/test output is
        // still a write). Registry-level filtering (AiToolRegistry) already
        // keeps this tool out of the admin assistant's resolved tool list;
        // this is defence-in-depth against a stray AiFeatureToolGrant row.
        if (string.Equals(ctx.FeatureCode, AiFeatureCodes.AiAssistantAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null,
                "read_only_assistant", "The AI Assistant has read-only project access and cannot run commands.");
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
        if (!args.TryGetProperty("command", out var cmdElem) || string.IsNullOrWhiteSpace(cmdElem.GetString()))
        {
            return new AiToolExecutionResult(AiToolOutcome.ArgsInvalid, null, "command_required", "command is required");
        }

        var command = cmdElem.GetString()!.Trim();
        var workingDir = args.TryGetProperty("workingDirectory", out var wdElem) ? wdElem.GetString() : null;
        var timeout = args.TryGetProperty("timeout", out var toElem) ? toElem.GetInt32() : DefaultTimeoutSeconds;
        timeout = Math.Clamp(timeout, 1, MaxTimeoutSeconds);

        // Allowlist check
        if (!IsCommandAllowed(command))
        {
            _logger.LogWarning("RunCommandTool: blocked command '{Command}' by {UserId}", command, ctx.UserId);
            return new AiToolExecutionResult(AiToolOutcome.RbacDenied, null,
                "command_not_allowed", $"Command '{command}' is not in the allowlist. Allowed: {string.Join(", ", AllowedCommands)}");
        }

        try
        {
            var (exitCode, stdout, stderr, timedOut) = await RunProcessAsync(command, workingDir, timeout, ct);

            await _circuitBreaker.RecordSuccessAsync(Code, ct);

            // Truncate output to avoid massive payloads
            var maxOutputLen = OetLearner.Api.Services.TunableConfig.Tunables.AiLeftToolCommandOutputMaxChars.Value;
            if (stdout.Length > maxOutputLen) stdout = stdout[..maxOutputLen] + "\n... [truncated]";
            if (stderr.Length > maxOutputLen) stderr = stderr[..maxOutputLen] + "\n... [truncated]";

            var result = new
            {
                exitCode,
                stdout,
                stderr,
                timedOut,
                command,
                timeout_seconds = timeout,
            };

            return new AiToolExecutionResult(AiToolOutcome.Success, ToJson(result));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _circuitBreaker.RecordFailureAsync(Code, ct);
            _logger.LogError(ex, "RunCommandTool: failed executing '{Command}'", command);
            return new AiToolExecutionResult(AiToolOutcome.ExecutionError, null,
                "execution_failed", $"Command execution failed: {ex.Message}");
        }
    }

    /// <summary>
    /// The command still runs through a real shell (cmd.exe /c / bin/sh -c), so even a command that
    /// starts with an allowlisted prefix must not contain shell metacharacters -- otherwise
    /// "git status &amp;&amp; rm -rf /" would pass the prefix check and chain an arbitrary second command.
    /// Allowlist the characters actual allowed commands and their args need (paths, flags, git refs)
    /// instead of trying to blocklist every dangerous one.
    /// </summary>
    private static readonly Regex SafeCommandCharacters = new(@"^[A-Za-z0-9 ._/\\:=~^-]+$", RegexOptions.Compiled);

    private static bool IsCommandAllowed(string command)
    {
        if (!SafeCommandCharacters.IsMatch(command))
        {
            return false;
        }

        return AllowedCommands.Any(allowed =>
            command.Equals(allowed, StringComparison.OrdinalIgnoreCase) ||
            command.StartsWith(allowed + " ", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr, bool TimedOut)> RunProcessAsync(
        string command, string? workingDirectory, int timeoutSeconds, CancellationToken ct)
    {
        var isWindows = OperatingSystem.IsWindows();
        var escapedCommand = command.Replace("\"", "\\\"");
        var psi = new ProcessStartInfo
        {
            FileName = isWindows ? "cmd.exe" : "/bin/sh",
            Arguments = isWindows ? $"/c {command}" : $"-c \"{escapedCommand}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        if (!string.IsNullOrEmpty(workingDirectory) && Directory.Exists(workingDirectory))
        {
            psi.WorkingDirectory = workingDirectory;
        }

        using var process = new Process { StartInfo = psi };
        process.Start();

        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);

        var completed = process.WaitForExit(timeoutSeconds * 1000);
        if (!completed)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            return (-1, stdout, stderr, true);
        }

        return (process.ExitCode, await stdoutTask, await stderrTask, false);
    }

    private static JsonElement ToJson(object payload) =>
        JsonDocument.Parse(JsonSerializer.Serialize(payload)).RootElement.Clone();
}
