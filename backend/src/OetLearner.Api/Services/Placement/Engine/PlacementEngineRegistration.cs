namespace OetLearner.Api.Services.Placement.Engine;

/// <summary>
/// Dependency-injection wiring of the native placement engine. Called once from Program.cs
/// (<c>builder.Services.AddPlacementEngine()</c>).
/// </summary>
public static class PlacementEngineRegistration
{
    public static IServiceCollection AddPlacementEngine(this IServiceCollection services)
    {
        // The item bank loads once, lazily, on first use (never at API boot).
        services.AddSingleton<PlacementSeedBankProvider>();

        // Persistence. Sessions share the request's DbContext (scoped); recordings sit on the
        // singleton platform file storage, so their store is a singleton too.
        services.AddScoped<IPlacementSessionStore, EfPlacementSessionStore>();
        services.AddSingleton<IPlacementRecordingStore, PlacementRecordingStore>();

        // Which content packs a new attempt may use (an admin can switch one off).
        services.AddScoped<IPlacementPackGate, EfPlacementPackGate>();

        // Audio variants (accent-varied recordings of the same scripts): the shared catalogue lives on the
        // singleton file storage; the studio that makes and approves variants is admin-only and scoped.
        services.AddSingleton<PlacementAudioCatalog>();
        services.AddScoped<PlacementAudioStudioService>();
        services.AddHostedService<PlacementAudioCatalogWorker>();

        // Engine services.
        services.AddScoped<IPlacementRatingService, PlacementRatingService>();
        services.AddScoped<PlacementAssessmentService>();
        services.AddScoped<PlacementProductiveService>();

        // Operations report and launch alert rules (admin only, read-only).
        services.AddScoped<PlacementOpsService>();

        // Account deletion: removes a learner's recordings, attempts, results and grants.
        services.AddScoped<PlacementErasureService>();

        // Retention sweep (recordings and result-less sessions).
        services.AddHostedService<PlacementRetentionWorker>();

        // Rating sweep: restarts lost background ratings, retries held ones and marks the ones past the retry window as retryable.
        services.AddHostedService<PlacementRatingSweepWorker>();

        // Launch alerts delivered to the admins (in-app + email) for the critical rules.
        services.AddHostedService<PlacementAlertWorker>();

        // Item-exposure ledger rebuilt from the persisted attempts (survives deploys and both slots).
        services.AddHostedService<PlacementExposureWorker>();

        return services;
    }
}
