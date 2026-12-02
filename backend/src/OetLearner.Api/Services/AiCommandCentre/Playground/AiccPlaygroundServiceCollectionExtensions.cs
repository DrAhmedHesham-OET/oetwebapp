namespace OetLearner.Api.Services.AiCommandCentre.Playground;

public static class AiccPlaygroundServiceCollectionExtensions
{
    /// <summary>Registers the AI Command Centre Playground, operations and governance services. Everything is request-scoped and admin-only; nothing here is a hosted worker, so
    /// deploying it changes nothing until an administrator uses it (paid calls stay behind the Command Centre's own switches and the daily dollar limit).</summary>
    public static IServiceCollection AddAiccPlayground(this IServiceCollection services)
    {
        // Compare mode's review call (task mode RateContent). Registered as the concrete type on purpose: IAiccModelCaller stays the one shared caller for every other module.
        services.AddScoped<AiccPgRatingCaller>();
        services.AddScoped<IAiccPgDataApprovalService, AiccPgDataApprovalService>();
        services.AddScoped<IAiccPgOperationsService, AiccPgOperationsService>();
        services.AddScoped<IAiccPgPlaygroundService, AiccPgPlaygroundService>();
        services.AddScoped<IAiccPgReconciliationService, AiccPgReconciliationService>();
        services.AddScoped<IAiccPgGovernanceService, AiccPgGovernanceService>();
        services.AddScoped<IAiccPgIntakeService, AiccPgIntakeService>();
        // The cost benchmark: the start, list and export. Its runs happen in AiccPgBenchmarkWorker, registered with the other cost-bearing ai-worker services.
        services.AddScoped<IAiccPgBenchmarkService, AiccPgBenchmarkService>();
        return services;
    }
}
