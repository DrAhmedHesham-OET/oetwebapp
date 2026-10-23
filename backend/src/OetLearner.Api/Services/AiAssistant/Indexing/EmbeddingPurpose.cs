using System.Collections.Concurrent;

namespace OetLearner.Api.Services.AiAssistant.Indexing;

/// <summary>
/// Names the job a physical embeddings call serves, so the usage records can be split by source.
///
/// <para>
/// Every embeddings call is recorded under the single feature code <c>embeddings.generate</c>; before this, nothing in a
/// record said whether it came from knowledge indexing, a Sami question, the codebase index, Writing scenarios or class
/// recordings. A caller wraps its work in <c>using var _ = EmbeddingPurpose.Begin(...)</c> and
/// <see cref="EmbeddingService"/> writes the name into the call's policy trace (<c>embeddings.n=20;src=codebase.repair</c>).
/// </para>
/// </summary>
public static class EmbeddingPurpose
{
    public const string CompanionIndex = "companion.index";
    public const string CompanionRepair = "companion.repair";
    public const string CompanionQuery = "companion.query";
    public const string SamiWordings = "sami.wordings";
    public const string SamiQuery = "sami.query";
    public const string CodebaseIndex = "codebase.index";
    public const string CodebaseRepair = "codebase.repair";
    public const string CodebaseQuery = "codebase.query";
    public const string WritingScenarioRepair = "writing.scenario.repair";
    public const string WritingScenarioWrite = "writing.scenario.write";
    public const string RecordingRepair = "recording.repair";
    public const string RecordingWrite = "recording.write";

    private static readonly AsyncLocal<string?> Current = new();

    /// <summary>The purpose of the work in flight, or null when a caller did not name one.</summary>
    public static string? Name => Current.Value;

    public static IDisposable Begin(string name)
    {
        var previous = Current.Value;
        Current.Value = name;
        return new Scope(previous);
    }

    private sealed class Scope(string? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}

/// <summary>
/// Backs a background embedding job off after a pass that achieved nothing, so a job that is billed and cannot save its
/// result (or is refused every time) is not repeated every cycle. The wait doubles from 30 minutes to a 12-hour ceiling
/// and clears on the first pass that works. In-memory per process: a restart starts clean, which is the safe direction.
/// </summary>
public static class BackgroundEmbeddingGate
{
    private static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(12);

    private sealed record State(int Failures, DateTimeOffset RetryAt);

    private static readonly ConcurrentDictionary<string, State> States = new(StringComparer.Ordinal);

    public static bool IsDue(string job, DateTimeOffset now)
        => !States.TryGetValue(job, out var state) || now >= state.RetryAt;

    private static readonly ConcurrentDictionary<string, int> LastRemaining = new(StringComparer.Ordinal);

    public static void Succeeded(string job) => States.TryRemove(job, out _);

    /// <summary>
    /// Records one repair pass. It counts as a failure when it was billed and failed (an error with nothing repaired) or when it
    /// repaired items yet left at least as many pending as the pass before - the same text being embedded again and again.
    /// </summary>
    public static void Record(string job, int repaired, int remaining, bool hadError, DateTimeOffset now)
    {
        var previous = LastRemaining.TryGetValue(job, out var p) ? p : int.MaxValue;
        LastRemaining[job] = remaining;
        if ((hadError && repaired == 0) || (repaired > 0 && remaining > 0 && remaining >= previous)) Failed(job, now);
        else Succeeded(job);
    }

    public static void Failed(string job, DateTimeOffset now)
    {
        var failures = States.TryGetValue(job, out var state) ? state.Failures + 1 : 1;
        var wait = TimeSpan.FromTicks(Math.Min(MaxWait.Ticks, FirstWait.Ticks << Math.Min(failures - 1, 10)));
        States[job] = new State(failures, now + wait);
    }

    /// <summary>For the admin report: jobs currently waiting, with failures and the time they will run again.</summary>
    public static IReadOnlyList<(string Job, int Failures, DateTimeOffset RetryAt)> Waiting(DateTimeOffset now)
        => States.Where(s => s.Value.RetryAt > now)
            .Select(s => (s.Key, s.Value.Failures, s.Value.RetryAt))
            .ToList();
}
