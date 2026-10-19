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

        // Engine services.
        services.AddScoped<IPlacementRatingService, PlacementRatingService>();
        services.AddScoped<PlacementAssessmentService>();
        services.AddScoped<PlacementProductiveService>();

        // Retention sweep (recordings and result-less sessions).
        services.AddHostedService<PlacementRetentionWorker>();

        return services;
    }
}
