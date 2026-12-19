namespace OetLearner.Api.Services.AiCommandCentre.Writing;

public static class AiccWrServiceCollectionExtensions
{
    /// <summary>Registers the Writing Factory (owner specification v2.1, section 06): the five generation steps, the code validator, the print
    /// mapper, and the services behind the Writing studio. Everything is request-scoped and admin-only; nothing here is a hosted worker, nothing runs
    /// by itself, and no paid call can be made unless the Command Centre's own switches allow it. Register after <c>AddAiCommandCentre</c>.</summary>
    public static IServiceCollection AddAiccWriting(this IServiceCollection services)
    {
        // Job steps (found by name) and the deterministic validator of the code-validation stage.
        services.AddScoped<IAiccStepHandler, AiccWrSkeletonStep>();
        services.AddScoped<IAiccStepHandler, AiccWrCaseNotesStep>();
        services.AddScoped<IAiccStepHandler, AiccWrModelAnswerStep>();
        services.AddScoped<IAiccStepHandler, AiccWrRelevanceStep>();
        services.AddScoped<IAiccStepHandler, AiccWrValidateStep>();
        services.AddScoped<IAiccAssetValidator, AiccWrValidators>();
        services.AddScoped<IAiccPrintMapper, AiccWrPrintMapper>();

        // The factory's link to the platform's own Model Answer rulebook gate (WritingRuleEngine, registered by the platform).
        services.AddScoped<AiccWrRulebookCheck>();
        services.AddScoped<AiccWrStepSupport>();
        services.AddScoped<IAiccWrExampleService, AiccWrExampleService>();
        services.AddScoped<IAiccWrGenerationService, AiccWrGenerationService>();
        services.AddScoped<IAiccWrEditService, AiccWrEditService>();
        services.AddScoped<IAiccWrImportService, AiccWrImportService>();
        services.AddScoped<IAiccWrAnalysisService, AiccWrAnalysisService>();
        services.AddScoped<IAiccWrRevalidationService, AiccWrRevalidationService>();
        services.AddScoped<IAiccWrExportService, AiccWrExportService>();
        services.AddScoped<IAiccWrAssessService, AiccWrAssessService>();
        // The funding gate's reading of the providers a full assessment would really use (A-01). Reads the saved orders and the credit grants only.
        services.AddScoped<IAiccWrFullRouteResolver, AiccWrFullRouteResolver>();
        // Letter upload (photos, PDF, Word, text) and the letter-only assessment. Both are admin-only, make no paid call by themselves and store nothing about a candidate.
        services.AddScoped<IAiccWrLetterReader, AiccWrLetterReader>();
        services.AddScoped<IAiccWrLetterOnlyAssessor, AiccWrLetterOnlyAssessor>();
        // Self-service publication: an approved version becomes a learner Writing Task through the website's own approve and publish gates.
        services.AddScoped<IAiccWrPublishService, AiccWrPublishService>();
        services.AddScoped<IAiccWrReleaseService, AiccWrReleaseService>();
        services.AddScoped<AiccWrStimulusPdfService>();
        services.AddScoped<IAiccWrStimulusPdfService>(sp => sp.GetRequiredService<AiccWrStimulusPdfService>());
        services.AddScoped<IAiccPublishTarget, AiccWrTaskPublishTarget>();
        services.AddScoped<IAiccPublishGate, AiccWrLayoutPublishGate>();
        return services;
    }
}
