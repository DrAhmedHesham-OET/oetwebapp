using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.AiAssistant;

/// <summary>
/// Seeds default AI feature routes for the AI Assistant on startup.
/// Strictly additive — never overwrites existing rows.
/// </summary>
public sealed class AiAssistantFeatureRouteSeeder(
    IServiceScopeFactory scopeFactory,
    ILogger<AiAssistantFeatureRouteSeeder> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        // Wait briefly for DB to be ready
        await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftSeedStartupDelaySeconds.Value), ct);

        await SeedAsync(ct);
    }

    internal async Task SeedAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LearnerDbContext>();

        var defaultProvider = await db.AiProviders.AsNoTracking()
            .Where(provider => provider.IsActive
                               && provider.Category == AiProviderCategory.TextChat
                               && !string.IsNullOrWhiteSpace(provider.EncryptedApiKey)
                               // Never seed an assistant route onto a keyless subscription sidecar row.
                               && provider.EncryptedApiKey != OetLearner.Api.Services.Seeding.WritingSubscriptionProviderDefaults.MarkerKey
                               // Nor onto a row that does not participate in automatic selection
                               // (OpenCode, and every vendor row added since that column landed):
                               // reachable only by a deliberate pick, never as a seeded default.
                               && provider.ParticipatesInAutoSelection
                               // Nor onto the embeddings-only Voyage AI row: it has no chat endpoint.
                               && provider.Code != OetLearner.Api.Services.Seeding.VoyageProviderDefaults.ProviderCode)
            .OrderBy(provider => provider.FailoverPriority)
            .FirstOrDefaultAsync(ct);
        if (defaultProvider is null)
        {
            logger.LogInformation("AI Assistant feature route seeding skipped; no active credentialed text-chat provider exists yet.");
            return;
        }

        var providerCode = defaultProvider.Code;
        var model = defaultProvider.DefaultModel;

        // Seed default routes from the active text-chat provider row when one
        // exists. Leaving Model empty lets the gateway use the provider default.
        var featureCodes = new[]
        {
            AiFeatureCodes.AiAssistantAdmin,
            AiFeatureCodes.AiAssistantExpert,
            AiFeatureCodes.AiAssistantLearner,
        };

        foreach (var code in featureCodes)
        {
            var exists = await db.AiFeatureRoutes
                .AnyAsync(r => r.FeatureCode == code, ct);
            if (!exists)
            {
                db.AiFeatureRoutes.Add(new AiFeatureRoute
                {
                    Id = Guid.NewGuid().ToString("N"),
                    FeatureCode = code,
                    ProviderCode = providerCode,
                    Model = model,
                    IsActive = true,
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow,
                });
            }
            else
            {
                var route = await db.AiFeatureRoutes.FirstAsync(r => r.FeatureCode == code, ct);
                if (IsLegacyOpenAiAssistantRoute(route.ProviderCode, route.Model))
                {
                    route.ProviderCode = providerCode;
                    route.Model = model;
                    route.UpdatedAt = DateTimeOffset.UtcNow;
                }
            }
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation("AI Assistant feature routes seeded");
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    private static bool IsLegacyOpenAiAssistantRoute(string? providerCode, string? model)
    {
        var providerIsLegacy = string.Equals(providerCode, "openai", StringComparison.OrdinalIgnoreCase)
                               || string.Equals(providerCode, "openai-compatible", StringComparison.OrdinalIgnoreCase);
        var modelIsLegacy = !string.IsNullOrWhiteSpace(model)
                            && (model.StartsWith("gpt-4", StringComparison.OrdinalIgnoreCase)
                                || model.StartsWith("gpt-5", StringComparison.OrdinalIgnoreCase));
        return providerIsLegacy || modelIsLegacy;
    }
}
