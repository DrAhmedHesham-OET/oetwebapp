namespace OetLearner.Api.Services.AiCommandCentre.Qa;

public static class AiccQaServiceCollectionExtensions
{
    /// <summary>Registers the QA Lab services (golden and regression cases, evaluation runs, release incidents, disagreement mining and the human sampling policy).
    /// Everything is request-scoped and admin-only. Nothing here calls a provider directly: an evaluation only creates QA assets and queues reviews through the
    /// existing review engine, whose switches, allowed-provider list and daily dollar limit apply unchanged.</summary>
    public static IServiceCollection AddAiccQa(this IServiceCollection services)
    {
        services.AddScoped<IAiccQaCaseService, AiccQaCaseService>();
        services.AddScoped<IAiccQaEvaluationService, AiccQaEvaluationService>();
        services.AddScoped<IAiccQaIncidentService, AiccQaIncidentService>();
        services.AddScoped<IAiccQaSamplingService, AiccQaSamplingService>();
        services.AddScoped<IAiccQaDisagreementService, AiccQaDisagreementService>();
        // The asset service runs every registered gate before it publishes or rolls back; this one refuses a QA Lab test fixture.
        services.AddScoped<IAiccPublishGate, AiccQaPublishGate>();
        return services;
    }
}
