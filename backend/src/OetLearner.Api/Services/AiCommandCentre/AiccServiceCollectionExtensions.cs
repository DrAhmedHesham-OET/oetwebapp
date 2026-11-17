namespace OetLearner.Api.Services.AiCommandCentre;

public static class AiccServiceCollectionExtensions
{
    /// <summary>Registers the AI Command Centre services (spec v2.1, 12 Nov 2026). Everything is request-scoped and admin-only. The one hosted
    /// worker (the review worker) is registered with the other cost-bearing workers and idles while model reviews are switched off, so deploying
    /// this changes nothing until an admin uses it.</summary>
    public static IServiceCollection AddAiCommandCentre(this IServiceCollection services)
    {
        services.AddScoped<IAiccTransaction, AiccTransaction>();
        services.AddScoped<IAiccAuditService, AiccAuditService>();
        services.AddScoped<IAiccRegistryService, AiccRegistryService>();
        services.AddScoped<IAiccLedgerService, AiccLedgerService>();
        services.AddScoped<IAiccJobService, AiccJobService>();
        services.AddScoped<IAiccAssetService, AiccAssetService>();
        services.AddScoped<IAiccReviewService, AiccReviewService>();
        services.AddScoped<IAiccSpendGuard, AiccSpendGuard>();
        // The Readiness / Fix setup checklist (owner brief 17 Nov 2026). Reading is open to every Command Centre role; applying a fix is Super Admin only.
        services.AddScoped<IAiccSetupService, AiccSetupService>();
        services.AddScoped<IAiccModelCaller, AiccModelCaller>();
        services.AddScoped<IAiccStepHandler, AiccNoopStepHandler>();
        return services;
    }
}
