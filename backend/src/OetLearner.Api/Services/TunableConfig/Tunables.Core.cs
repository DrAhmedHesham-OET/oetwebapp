using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;

namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Admin-configurable backend tunables (owner directive 2026-10-23, PERMANENT: every backend tunable is editable from the
/// admin panel UI, Admin &gt; Settings &gt; All backend tunables). Declare a tunable once with <see cref="Tunables"/>
/// (key, area, label, hint, built-in default, valid range) and read it with <c>Tunables.Foo.Value</c> at the point of use.
/// The built-in default is only the fallback: an admin value (row in <c>AdminTunables</c>) always wins, a blank admin
/// value resets to the default, and an unreadable store never changes behaviour. Other processes pick a change up within
/// <see cref="TunableRefreshWorker.Interval"/>. Secrets never belong here.
/// </summary>
public enum TunableKind { Int, Decimal, Bool, Text, Csv, Choice }

/// <summary>Everything the admin page needs to render and validate one tunable.</summary>
public sealed record TunableDefinition(
    string Key,
    string Area,
    string Label,
    string Hint,
    TunableKind Kind,
    string Default,
    double? Min = null,
    double? Max = null,
    string? Unit = null,
    IReadOnlyList<string>? Choices = null,
    bool RestartRequired = false)
{
    public const int MaxTextLength = 4000;

    /// <summary>Null when <paramref name="raw"/> is a valid value for this tunable, otherwise a plain-language reason.</summary>
    public string? Validate(string? raw)
    {
        if (raw is null) return "A value is required.";
        switch (Kind)
        {
            case TunableKind.Int:
                if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return "Enter a whole number.";
                return Range(i);
            case TunableKind.Decimal:
                if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return "Enter a number.";
                return Range(d);
            case TunableKind.Bool:
                return bool.TryParse(raw.Trim(), out _) ? null : "Choose on or off.";
            case TunableKind.Choice:
                return Choices is not null && Choices.Contains(raw.Trim(), StringComparer.OrdinalIgnoreCase)
                    ? null
                    : $"Choose one of: {string.Join(", ", Choices ?? [])}.";
            default:
                return raw.Length > MaxTextLength ? $"At most {MaxTextLength} characters." : null;
        }
    }

    private string? Range(double value)
    {
        if (Min is { } min && value < min) return $"Must be at least {min.ToString(CultureInfo.InvariantCulture)}.";
        if (Max is { } max && value > max) return $"Must be at most {max.ToString(CultureInfo.InvariantCulture)}.";
        return null;
    }
}

/// <summary>A declared tunable. <see cref="Value"/> is the admin value when set and valid, else the built-in default.</summary>
public sealed class Tunable<T>
{
    private readonly Func<string, T> _parse;
    private readonly T _default;

    internal Tunable(TunableDefinition definition, Func<string, T> parse)
    {
        Definition = definition;
        _parse = parse;
        _default = parse(definition.Default);
    }

    public TunableDefinition Definition { get; }

    public string Key => Definition.Key;

    /// <summary>The current effective value. Cheap (in-memory); safe to read on hot paths and in static code.</summary>
    public T Value
    {
        get
        {
            var raw = Tunables.Store?.TryGet(Definition.Key);
            return raw is not null && Definition.Validate(raw) is null ? _parse(raw) : _default;
        }
    }
}

/// <summary>Every declared tunable. A separate class so its list is always ready before any definition registers.</summary>
public static class TunableRegistry
{
    private static readonly object Gate = new();
    private static readonly List<TunableDefinition> Items = [];
    private static readonly List<string> DuplicateKeys = [];

    internal static void Add(TunableDefinition definition)
    {
        lock (Gate)
        {
            // A duplicate key keeps the first definition and is reported on the admin page; it never crashes startup.
            if (Items.Any(x => string.Equals(x.Key, definition.Key, StringComparison.Ordinal))) DuplicateKeys.Add(definition.Key);
            else Items.Add(definition);
        }
    }

    public static IReadOnlyList<TunableDefinition> All
    {
        get
        {
            Tunables.EnsureDeclared();
            lock (Gate) return Items.ToArray();
        }
    }

    public static IReadOnlyList<string> Duplicates
    {
        get
        {
            Tunables.EnsureDeclared();
            lock (Gate) return DuplicateKeys.ToArray();
        }
    }

    public static TunableDefinition? Find(string key) => All.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.Ordinal));
}

/// <summary>Where the process reads admin values from. Implemented by <see cref="TunableStore"/>.</summary>
public interface ITunableStore
{
    /// <summary>The raw admin value for <paramref name="key"/>, or null when none is set.</summary>
    string? TryGet(string key);

    Task RefreshAsync(CancellationToken ct);
}

/// <summary>In-memory snapshot of <c>AdminTunables</c>, refreshed every few seconds and right after an admin save.</summary>
public sealed class TunableStore : ITunableStore
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<TunableStore> _logger;
    private volatile IReadOnlyDictionary<string, string> _values = TunableBootstrap.Snapshot ?? new Dictionary<string, string>();

    public TunableStore(IServiceScopeFactory scopes, ILogger<TunableStore> logger)
    {
        _scopes = scopes;
        _logger = logger;
        Tunables.Attach(this);
    }

    public string? TryGet(string key) => _values.TryGetValue(key, out var value) ? value : null;

    public async Task RefreshAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
            var rows = await db.AdminTunables.AsNoTracking().ToListAsync(ct);
            _values = rows.ToDictionary(r => r.Key, r => r.ValueJson, StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // An unreadable store keeps the last snapshot (or the built-in defaults): it never switches a feature off.
            _logger.LogWarning(ex, "Admin tunables could not be refreshed; keeping the last values.");
        }
    }
}

/// <summary>Loads the tunables at startup and keeps every process (API and ai-worker) current.</summary>
public sealed class TunableRefreshWorker(ITunableStore store) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(20);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await store.RefreshAsync(stoppingToken);
            try { await Task.Delay(Interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}

/// <summary>
/// Declare tunables as static fields in <c>Tunables.&lt;Area&gt;.cs</c> partial files (one file per area):
/// <c>public static readonly Tunable&lt;int&gt; AiPlatformMaxInFlight = Int("ai.platform_max_in_flight", "AI", "Platform AI concurrency", "...", 5, 1, 64);</c>
/// </summary>
public static partial class Tunables
{
    internal static ITunableStore? Store { get; private set; }

    internal static void Attach(ITunableStore store) => Store = store;

    /// <summary>Runs every area's field initialisers so the registry is complete.</summary>
    internal static void EnsureDeclared() => RuntimeHelpers.RunClassConstructor(typeof(Tunables).TypeHandle);

    private static TunableDefinition Register(TunableDefinition definition)
    {
        TunableRegistry.Add(definition);
        return definition;
    }

    private static string Inv(double value) => value.ToString(CultureInfo.InvariantCulture);

    public static Tunable<int> Int(string key, string area, string label, string hint, int @default, int min, int max, string? unit = null, bool restartRequired = false)
        => new(Register(new(key, area, label, hint, TunableKind.Int, @default.ToString(CultureInfo.InvariantCulture), min, max, unit, null, restartRequired)),
            raw => int.Parse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture));

    public static Tunable<double> Decimal(string key, string area, string label, string hint, double @default, double min, double max, string? unit = null, bool restartRequired = false)
        => new(Register(new(key, area, label, hint, TunableKind.Decimal, Inv(@default), min, max, unit, null, restartRequired)),
            raw => double.Parse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture));

    public static Tunable<bool> Bool(string key, string area, string label, string hint, bool @default, bool restartRequired = false)
        => new(Register(new(key, area, label, hint, TunableKind.Bool, @default ? "true" : "false", null, null, null, null, restartRequired)),
            raw => bool.Parse(raw.Trim()));

    public static Tunable<string> Text(string key, string area, string label, string hint, string @default, bool restartRequired = false)
        => new(Register(new(key, area, label, hint, TunableKind.Text, @default, null, null, null, null, restartRequired)), raw => raw);

    public static Tunable<string> Choice(string key, string area, string label, string hint, string @default, IReadOnlyList<string> choices, bool restartRequired = false)
        => new(Register(new(key, area, label, hint, TunableKind.Choice, @default, null, null, null, choices, restartRequired)), raw => raw.Trim());

    /// <summary>A comma-separated list (provider codes, feature fragments, hosts ...), read as trimmed non-empty items.</summary>
    public static Tunable<IReadOnlyList<string>> Csv(string key, string area, string label, string hint, string @default, bool restartRequired = false)
        => new(Register(new(key, area, label, hint, TunableKind.Csv, @default, null, null, null, null, restartRequired)),
            raw => raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>
/// Loads the admin tunables ONCE before the host is built, so values that are only read while the application starts
/// (Kestrel and SignalR limits, rate-limiter policies, HTTP client timeouts) see the admin value after a restart. Reads the
/// <c>AdminTunables</c> table directly; any failure (no database yet, table not migrated) leaves the built-in defaults.
/// The live <see cref="TunableStore"/> replaces this snapshot as soon as the host starts.
/// </summary>
public static class TunableBootstrap
{
    /// <summary>The values read before the host was built (null when none could be read).</summary>
    internal static IReadOnlyDictionary<string, string>? Snapshot { get; private set; }

    public static void Preload(IConfiguration configuration, bool isDevelopment)
    {
        try
        {
            var connectionString = OetLearner.Api.Data.DatabaseConfiguration.ResolveConnectionString(configuration, isDevelopment);
            if (!OetLearner.Api.Data.DatabaseConfiguration.IsPostgresConnectionString(connectionString)) return;

            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            using var connection = new Npgsql.NpgsqlConnection(connectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT \"Key\", \"ValueJson\" FROM \"AdminTunables\"";
            command.CommandTimeout = 5;
            using var reader = command.ExecuteReader();
            while (reader.Read()) values[reader.GetString(0)] = reader.GetString(1);
            Snapshot = values;
            Tunables.Attach(new SeedStore(values));
        }
        catch
        {
            // The built-in defaults apply; the live store loads again once the host is running.
        }
    }

    private sealed class SeedStore(IReadOnlyDictionary<string, string> values) : ITunableStore
    {
        public string? TryGet(string key) => values.TryGetValue(key, out var value) ? value : null;

        public Task RefreshAsync(CancellationToken ct) => Task.CompletedTask;
    }
}
