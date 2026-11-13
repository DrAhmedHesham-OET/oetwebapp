using OetLearner.Api.Services.AiCommandCentre.Foundations;

namespace OetLearner.Api.Services.AiCommandCentre.Knowledge;

public static class AiccKnowledgeServiceCollectionExtensions
{
    /// <summary>Registers the Knowledge centre and the Reading and Listening foundations of the AI Command Centre. Everything is request-scoped and admin-only,
    /// and it adds no hosted worker. Call it next to <c>AddAiCommandCentre</c> in every process that registers the review service (the API and the ai-worker),
    /// because the blind-solver and question-only runners are picked up by the review service as dynamic roles and the publish gate by the asset service.
    /// Deploying it changes nothing until an admin uses it: no model is called while model reviews are switched off.</summary>
    public static IServiceCollection AddAiccKnowledge(this IServiceCollection services)
    {
        // Knowledge centre (spec section 10): the document importer, the source register and the rule class register.
        services.AddScoped<IAiccDocumentImporter, AiccKbDocumentImporter>();
        services.AddScoped<IAiccKnowledgeService, AiccKnowledgeService>();
        services.AddScoped<IAiccKbRuleService, AiccKbRuleService>();

        // Reading and Listening foundations (spec sections 08 and 09): round trip and readiness, the two solver roles, and the publication guard.
        services.AddScoped<IAiccFdService, AiccFdService>();
        services.AddScoped<IAiccAssetValidator, AiccFdAssetValidator>();
        services.AddScoped<IAiccDynamicRoleRunner, AiccFdBlindSolverRunner>();
        services.AddScoped<IAiccDynamicRoleRunner, AiccFdQuestionOnlyRunner>();
        services.AddScoped<IAiccPublishGate, AiccFdPublishGate>();
        return services;
    }
}
