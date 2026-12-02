using System.Runtime.ExceptionServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// FX rate provider. Resolves the most-recent LIVE stored rate and refreshes from the configured upstream
/// (openexchangerates.org-compatible JSON endpoint) when none is fresh enough.
/// Owner directive 2 Dec 2026: a made-up offline table (the old May 2026 "seed") is never used for a payment or a price.
/// With no key, a failing provider or only old rates there is NO rate: callers show "unavailable" instead of a wrong amount.
/// </summary>
public interface IFxRateService
{
    Task<decimal> GetRateAsync(string fromCurrency, string toCurrency, CancellationToken ct);
    Task<decimal> ConvertAsync(decimal amount, string fromCurrency, string toCurrency, CancellationToken ct);
    Task<int> RefreshRatesAsync(CancellationToken ct);
}

public sealed class FxRateService : IFxRateService
{
    /// <summary>Source of every rate this service writes. Rows with the retired offline source are ignored on read.</summary>
    public const string LiveSource = "open_exchange_rates";
    /// <summary>Source of the rows read from the keyless backup provider (billing.fx_secondary_*); used only when the main provider has no fresh rate.</summary>
    public const string BackupSource = "open_er_api";

    // One provider call at a time per process; an on-demand refresh does not repeat within a minute (protects the provider quota).
    private static readonly SemaphoreSlim RefreshGate = new(1, 1);
    private static DateTimeOffset _lastAttemptUtc = DateTimeOffset.MinValue;
    private static DateTimeOffset _lastBackupAttemptUtc = DateTimeOffset.MinValue;

    private readonly LearnerDbContext _db;
    private readonly HttpClient _http;
    private readonly IOptions<FxOptions> _options;
    private readonly IRuntimeSettingsProvider _runtimeSettings;
    private readonly ILogger<FxRateService> _logger;

    // Currencies we care about for the launch regions + global fallback (admin tunable billing.fx_supported_currencies).
    private static IReadOnlyList<string> SupportedCurrencies => Tunables.BillingFxSupportedCurrencies.Value;

    public FxRateService(LearnerDbContext db, HttpClient http, IOptions<FxOptions> options, IRuntimeSettingsProvider runtimeSettings, ILogger<FxRateService> logger)
    {
        _db = db;
        _http = http;
        _options = options;
        _runtimeSettings = runtimeSettings;
        _logger = logger;
    }

    public async Task<decimal> GetRateAsync(string fromCurrency, string toCurrency, CancellationToken ct)
    {
        var from = fromCurrency.ToUpperInvariant();
        var to = toCurrency.ToUpperInvariant();
        if (from == to) return 1m;

        if (await FreshRateAsync(from, to, ct) is { } rate)
        {
            return rate;
        }

        // Nothing fresh and live → refresh once and re-read. A rate older than billing.fx_rate_max_age_hours is never returned.
        try { await RefreshWhenDueAsync(ct); } catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "FX refresh failed"); }
        return await FreshRateAsync(from, to, ct)
            ?? throw new InvalidOperationException($"No live FX rate available for {from}->{to}.");
    }

    /// <summary>Direct row, else from->pivot * pivot->to through the FX base; both legs live and no older than the freshness limit.</summary>
    private async Task<decimal?> FreshRateAsync(string from, string to, CancellationToken ct)
    {
        if (await DirectRateAsync(from, to, ct) is { } direct)
        {
            return direct;
        }

        // Refresh only stores base<->currency pairs, so a cross pair (e.g. GBP->EGP with a USD base) never has a direct row.
        var pivots = await FreshRows()
            .Where(r => r.FromCurrency == from)
            .Select(r => r.ToCurrency)
            .Distinct()
            .ToListAsync(ct);
        foreach (var pivot in pivots)
        {
            if (await DirectRateAsync(from, pivot, ct) is { } first && await DirectRateAsync(pivot, to, ct) is { } second)
            {
                return decimal.Round(first * second, 8);
            }
        }
        return null;
    }

    /// <summary>
    /// Rows young enough to use: the main provider's within <c>billing.fx_rate_max_age_hours</c>, and (when the backup provider is
    /// on) the backup's within <c>billing.fx_secondary_max_age_hours</c>. The retired offline "seed" rows are never included.
    /// </summary>
    private IQueryable<ExchangeRate> FreshRows()
    {
        var now = DateTimeOffset.UtcNow;
        var primaryCutoff = now.AddHours(-Tunables.BillingFxRateMaxAgeHours.Value);
        if (!Tunables.BillingFxSecondaryEnabled.Value)
        {
            return _db.ExchangeRates.Where(r => r.Source == LiveSource && r.EffectiveFrom >= primaryCutoff);
        }

        var backupCutoff = now.AddHours(-Tunables.BillingFxSecondaryMaxAgeHours.Value);
        return _db.ExchangeRates.Where(r => (r.Source == LiveSource && r.EffectiveFrom >= primaryCutoff)
                                            || (r.Source == BackupSource && r.EffectiveFrom >= backupCutoff));
    }

    /// <summary>The main provider's rate when it has a fresh one, otherwise the backup's.</summary>
    private Task<decimal?> DirectRateAsync(string from, string to, CancellationToken ct)
        => FreshRows()
            .Where(r => r.FromCurrency == from && r.ToCurrency == to)
            .OrderBy(r => r.Source == LiveSource ? 0 : 1)
            .ThenByDescending(r => r.EffectiveFrom)
            .Select(r => (decimal?)r.Rate)
            .FirstOrDefaultAsync(ct);

    public async Task<decimal> ConvertAsync(decimal amount, string fromCurrency, string toCurrency, CancellationToken ct)
    {
        var rate = await GetRateAsync(fromCurrency, toCurrency, ct);
        return decimal.Round(amount * rate, 4);
    }

    public async Task<int> RefreshRatesAsync(CancellationToken ct)
    {
        await RefreshGate.WaitAsync(ct);
        try { return await FetchAndStoreAsync(ct); }
        finally { RefreshGate.Release(); }
    }

    private async Task RefreshWhenDueAsync(CancellationToken ct)
    {
        await RefreshGate.WaitAsync(ct);
        try
        {
            if (DateTimeOffset.UtcNow - _lastAttemptUtc < TimeSpan.FromSeconds(60)) return;
            await FetchAndStoreAsync(ct);
        }
        finally { RefreshGate.Release(); }
    }

    /// <summary>
    /// Refreshes the main provider and keeps the backup provider's rates warm. A failure of the main provider is still thrown
    /// (after the backup was tried) so callers keep their retry behaviour; checkout meanwhile reads the backup's fresh rates.
    /// </summary>
    private async Task<int> FetchAndStoreAsync(CancellationToken ct)
    {
        _lastAttemptUtc = DateTimeOffset.UtcNow;

        // FX base currency / API key / base URL are DB-overridable (Admin > Settings > FX / Currency).
        var fx = (await _runtimeSettings.GetAsync(ct)).Fx;
        var baseCurrency = (string.IsNullOrWhiteSpace(fx.BaseCurrency) ? _options.Value.BaseCurrency : fx.BaseCurrency).ToUpperInvariant();

        var inserted = 0;
        Exception? primaryFailure = null;
        if (string.IsNullOrWhiteSpace(fx.ApiKey) || string.IsNullOrWhiteSpace(fx.ApiBaseUrl))
        {
            _logger.LogWarning("No FX provider key is configured, so the main exchange-rate provider cannot be refreshed. Set the Open Exchange Rates App ID in Admin > Settings > FX / Currency.");
        }
        else
        {
            try { inserted += await FetchPrimaryAsync(fx.ApiBaseUrl, fx.ApiKey, baseCurrency, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { primaryFailure = ex; }
        }

        try { inserted += await FetchBackupAsync(baseCurrency, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "The backup FX provider did not answer."); }

        if (primaryFailure is not null)
        {
            _logger.LogError(primaryFailure, "The main FX provider did not answer; the backup provider's rates (if fresh) are used until it does.");
            ExceptionDispatchInfo.Capture(primaryFailure).Throw();
        }
        return inserted;
    }

    private async Task<int> FetchPrimaryAsync(string apiBaseUrl, string apiKey, string baseCurrency, CancellationToken ct)
    {
        // The key travels in the Authorization header, never in the URL (HTTP client logs print URLs).
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{apiBaseUrl.TrimEnd('/')}/latest.json?base={baseCurrency}");
        request.Headers.TryAddWithoutValidation("Authorization", $"Token {apiKey}");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var resp = await _http.SendAsync(request, timeout.Token);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(timeout.Token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
        var root = doc.RootElement;

        if (root.TryGetProperty("base", out var providerBase) && !string.Equals(providerBase.GetString(), baseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"FX provider answered base {providerBase.GetString()} instead of {baseCurrency}.");
        }

        // The rates' own timestamp is their age (a cached answer must not look fresh).
        var stampedAt = root.TryGetProperty("timestamp", out var stamp) && stamp.TryGetInt64(out var unix)
            ? DateTimeOffset.FromUnixTimeSeconds(unix)
            : DateTimeOffset.UtcNow;
        return await StoreAsync(LiveSource, baseCurrency, stampedAt, root.GetProperty("rates"), ct);
    }

    /// <summary>
    /// Keyless second provider (open.er-api.com format, billing.fx_secondary_*). Read at most every billing.fx_secondary_refresh_hours to
    /// keep its rates warm, or every 5 minutes while it holds nothing fresh, so an outage of the main provider never leaves checkout without a rate.
    /// </summary>
    private async Task<int> FetchBackupAsync(string baseCurrency, CancellationToken ct)
    {
        if (!Tunables.BillingFxSecondaryEnabled.Value) return 0;
        var address = (Tunables.BillingFxSecondaryUrl.Value ?? string.Empty).Trim().TrimEnd('/');
        if (!address.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("The backup FX provider address must start with https:// (Admin > Settings > All backend tunables > billing.fx_secondary_url).");
            return 0;
        }

        var now = DateTimeOffset.UtcNow;
        var backupCutoff = now.AddHours(-Tunables.BillingFxSecondaryMaxAgeHours.Value);
        var haveFresh = await _db.ExchangeRates.AnyAsync(r => r.Source == BackupSource && r.EffectiveFrom >= backupCutoff, ct);
        var wait = haveFresh ? TimeSpan.FromHours(Tunables.BillingFxSecondaryRefreshHours.Value) : TimeSpan.FromMinutes(5);
        if (now - _lastBackupAttemptUtc < wait) return 0;
        _lastBackupAttemptUtc = now;

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{address}/{baseCurrency}");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var resp = await _http.SendAsync(request, timeout.Token);
        resp.EnsureSuccessStatusCode();
        await using var stream = await resp.Content.ReadAsStreamAsync(timeout.Token);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
        var root = doc.RootElement;

        if (!root.TryGetProperty("result", out var result) || !string.Equals(result.GetString(), "success", StringComparison.OrdinalIgnoreCase)
            || !root.TryGetProperty("base_code", out var providerBase) || !string.Equals(providerBase.GetString(), baseCurrency, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"The backup FX provider did not return a successful {baseCurrency} rate table.");
        }
        var stampedAt = root.TryGetProperty("time_last_update_unix", out var stamp) && stamp.TryGetInt64(out var unix)
            ? DateTimeOffset.FromUnixTimeSeconds(unix)
            : now;
        return await StoreAsync(BackupSource, baseCurrency, stampedAt, root.GetProperty("rates"), ct);
    }

    /// <summary>Stores both directions of every supported currency's rate under <paramref name="source"/>, stamped with the provider's own time.</summary>
    private async Task<int> StoreAsync(string source, string baseCurrency, DateTimeOffset stampedAt, JsonElement rates, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (stampedAt > now) stampedAt = now;

        var supported = SupportedCurrencies;
        var latest = rates.EnumerateObject()
            .Where(p => supported.Contains(p.Name, StringComparer.OrdinalIgnoreCase)
                        && p.Value.ValueKind == JsonValueKind.Number
                        && p.Value.GetDecimal() > 0m)
            .ToDictionary(p => p.Name.ToUpperInvariant(), p => p.Value.GetDecimal());
        if (latest.Count == 0)
        {
            throw new InvalidOperationException("FX provider returned no usable rates.");
        }

        if (await _db.ExchangeRates.AnyAsync(r => r.FromCurrency == baseCurrency && r.Source == source && r.EffectiveFrom >= stampedAt, ct))
        {
            return 0; // the provider has not published newer rates than the ones already stored
        }

        int inserted = 0;
        foreach (var (currency, rate) in latest)
        {
            if (currency == baseCurrency) continue;
            _db.ExchangeRates.Add(new ExchangeRate
            {
                Id = Guid.NewGuid().ToString("N"),
                FromCurrency = baseCurrency,
                ToCurrency = currency,
                Rate = rate,
                EffectiveFrom = stampedAt,
                Source = source,
                CreatedAt = now,
            });
            _db.ExchangeRates.Add(new ExchangeRate
            {
                Id = Guid.NewGuid().ToString("N"),
                FromCurrency = currency,
                ToCurrency = baseCurrency,
                Rate = decimal.Round(1m / rate, 8),
                EffectiveFrom = stampedAt,
                Source = source,
                CreatedAt = now,
            });
            inserted += 2;
        }
        await _db.SaveChangesAsync(ct);
        return inserted;
    }
}

/// <summary>Background worker — refreshes FX rates (admin tunable billing.fx_refresh_hours, default hourly).</summary>
public sealed class FxRateRefreshWorker : BackgroundService
{
    private readonly IServiceProvider _services;
    private readonly ILogger<FxRateRefreshWorker> _logger;

    public FxRateRefreshWorker(IServiceProvider services, ILogger<FxRateRefreshWorker> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftFxStartDelaySeconds.Value), stoppingToken); } catch { }

        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = TimeSpan.FromHours(Tunables.BillingFxRefreshHours.Value);
            try
            {
                using var scope = _services.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<IFxRateService>();
                var n = await svc.RefreshRatesAsync(stoppingToken);
                _logger.LogInformation("Refreshed {N} FX rates.", n);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "FxRateRefreshWorker iteration failed.");
                // A failed fetch is retried in 10 minutes, not after a full interval (rates must stay fresh for payments).
                if (wait > TimeSpan.FromMinutes(10)) wait = TimeSpan.FromMinutes(10);
            }

            try { await Task.Delay(wait, stoppingToken); } catch { }
        }
    }
}
