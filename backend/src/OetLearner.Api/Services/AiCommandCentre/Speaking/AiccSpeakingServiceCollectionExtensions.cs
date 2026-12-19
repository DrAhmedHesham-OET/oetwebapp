namespace OetLearner.Api.Services.AiCommandCentre.Speaking;

public static class AiccSpeakingServiceCollectionExtensions
{
    /// <summary>Registers the Speaking Factory and Voice Studio of the AI Command Centre (spec section 07). Everything is request-scoped and admin-only. It adds
    /// the scenario validator and print mapper, the conversation QA runner, the two job steps (sp.scenario, sp.variant), the publication gate and the three
    /// publication targets, and the services behind the endpoints. Nothing runs until an admin uses it: paid calls need the Command Centre's generation
    /// switch, the review switch for reviews, an allowed provider and the daily dollar limit.</summary>
    public static IServiceCollection AddAiccSpeaking(this IServiceCollection services)
    {
        services.AddScoped<IAiccAssetValidator, AiccSpScenarioValidator>();
        services.AddScoped<IAiccPrintMapper, AiccSpPrintMapper>();
        services.AddScoped<IAiccDynamicRoleRunner, AiccSpSimulationRunner>();
        services.AddScoped<IAiccStepHandler, AiccSpScenarioStepHandler>();
        services.AddScoped<IAiccStepHandler, AiccSpVariantStepHandler>();

        services.AddScoped<AiccSpPublishGate>();
        services.AddScoped<IAiccPublishGate>(sp => sp.GetRequiredService<AiccSpPublishGate>());
        services.AddScoped<IAiccPublishTarget, AiccSpCardPublishTarget>();
        services.AddScoped<IAiccPublishTarget, AiccSpMockSetPublishTarget>();
        services.AddScoped<IAiccPublishTarget, AiccSpPracticePublishTarget>();

        services.AddScoped<IAiccSpDialogue, AiccSpDialogue>();
        services.AddScoped<IAiccSpSimulationService, AiccSpSimulationService>();
        services.AddScoped<IAiccSpVariantService, AiccSpVariantService>();
        services.AddScoped<IAiccSpScenarioService, AiccSpScenarioService>();
        services.AddScoped<IAiccSpVoiceService, AiccSpVoiceService>();
        services.AddScoped<IAiccSpCardTestService, AiccSpCardTestService>();
        services.AddScoped<IAiccSpOwnerReviewService, AiccSpOwnerReviewService>();
        services.AddScoped<IAiccSpLiveTestService, AiccSpLiveTestService>();
        services.AddScoped<IAiccSpPublishService, AiccSpPublishService>();
        services.AddScoped<IAiccSpLibraryService, AiccSpLibraryService>();
        return services;
    }
}
