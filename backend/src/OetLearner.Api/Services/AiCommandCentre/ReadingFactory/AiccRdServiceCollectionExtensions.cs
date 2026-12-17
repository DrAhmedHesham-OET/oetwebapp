namespace OetLearner.Api.Services.AiCommandCentre.ReadingFactory;

/// <summary>Registers the Reading Factory (Part A). Its job steps are found by name through <see cref="IAiccStepHandler"/>.</summary>
public static class AiccRdServiceCollectionExtensions
{
    public static IServiceCollection AddAiccReading(this IServiceCollection services)
    {
        services.AddScoped<IAiccRdSourceService, AiccRdSourceService>();
        services.AddScoped<IAiccRdService, AiccRdService>();
        services.AddScoped<IAiccRdDraftPaperService, AiccRdDraftPaperService>();
        services.AddScoped<IAiccStepHandler, AiccRdPlanStep>();
        services.AddScoped<IAiccStepHandler, AiccRdPassagesStep>();
        services.AddScoped<IAiccStepHandler, AiccRdItemsStep>();
        services.AddScoped<IAiccStepHandler, AiccRdSolveStep>();
        services.AddScoped<IAiccStepHandler, AiccRdLeakStep>();
        services.AddScoped<IAiccStepHandler, AiccRdValidateStep>();
        services.AddScoped<IAiccStepHandler, AiccRdAudioStep>();
        services.AddScoped<IAiccRdAudioService, AiccRdAudioService>();
        services.AddScoped<IAiccAssetValidator, AiccRdValidator>();
        return services;
    }
}
