using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OetLearner.Api.Data;
using OetLearner.Api.Services.AiAssistant;
using OetLearner.Api.Services.Seeding;

namespace OetLearner.Api.Services.Seeding;

public sealed class UbagModelSyncHostedService : BackgroundService
{
    private readonly IHttpClientFactory _http;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<UbagModelSyncHostedService> _logger;

    public UbagModelSyncHostedService(IHttpClientFactory http, IServiceScopeFactory scopeFactory, ILogger<UbagModelSyncHostedService> logger)
    {
        _http = http;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Initial delay to let the app and UBAG come up.
        try { await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftUbagSyncStartDelaySeconds.Value), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SyncOnceAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "UBAG model sync failed; will retry.");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftUbagSyncIntervalSeconds.Value), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }

    private async Task SyncOnceAsync(CancellationToken ct)
    {
        var pat = Environment.GetEnvironmentVariable("UBAG_OET_PAT")?.Trim();
        if (string.IsNullOrWhiteSpace(pat)) return;

        using var client = _http.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", pat);
        var url = UbagProviderRouteDefaults.FacadeBaseUrl.TrimEnd('/') + "/models";
        using var resp = await client.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode) return;
        var json = await resp.Content.ReadAsStringAsync(ct);
        // Minimal JSON parse: extract "id" values.
        var ids = new List<string>();
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("id", out var idProp))
                {
                    var id = idProp.GetString();
                    if (string.Equals(id, UbagProviderRouteDefaults.DefaultModel, StringComparison.Ordinal))
                        ids.Add(id!);
                }
            }
        }
        if (ids.Count == 0) return;

        AssistantModelCatalog.SetDynamicUbagModels(ids);

        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();
        var provider = await db.AiProviders.FirstOrDefaultAsync(p => p.Code == UbagProviderRouteDefaults.ProviderCode, ct);
        if (provider is not null)
        {
            var csv = string.Join(",", ids);
            if (provider.AllowedModelsCsv != csv)
            {
                provider.AllowedModelsCsv = csv;
                provider.UpdatedAt = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
            }
        }
        _logger.LogInformation("UBAG model sync: {Count} models.", ids.Count);
    }
}
