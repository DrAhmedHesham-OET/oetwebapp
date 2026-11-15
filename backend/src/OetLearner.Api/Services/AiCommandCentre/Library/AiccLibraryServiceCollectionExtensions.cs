namespace OetLearner.Api.Services.AiCommandCentre.Library;

public static class AiccLibraryServiceCollectionExtensions
{
    /// <summary>Registers the AI Command Centre content-library module (spec v2.1 sections 10 and 13): the export layer (one class that is both the
    /// <see cref="IAiccExportService"/> and the actor-aware <see cref="IAiccLibExporter"/>), the Tutor Book builder, the duplicate guard and its publish
    /// gate, the coverage map, clinical currency, the mock assembler and the library views. Everything is request-scoped and admin-only; none of it calls a
    /// provider. Call it next to <c>AddAiCommandCentre()</c>. The duplicate gate is on by default (see the Tunables page); the fidelity gate is off.</summary>
    public static IServiceCollection AddAiccLibrary(this IServiceCollection services)
    {
        services.AddScoped<AiccLibExportService>();
        services.AddScoped<IAiccLibExporter>(sp => sp.GetRequiredService<AiccLibExportService>());
        services.AddScoped<IAiccExportService>(sp => sp.GetRequiredService<AiccLibExportService>());
        services.AddScoped<IAiccOetPdfService, AiccOetPdfService>();
        services.AddScoped<IAiccLibTutorBook, AiccLibTutorBookService>();
        services.AddScoped<IAiccLibDuplicateGuard, AiccLibDuplicateGuard>();
        services.AddScoped<IAiccPublishGate, AiccLibDuplicatePublishGate>();
        services.AddScoped<IAiccPublishGate, AiccLibFidelityPublishGate>();
        services.AddScoped<IAiccLibCoverage, AiccLibCoverageService>();
        services.AddScoped<IAiccLibCurrency, AiccLibCurrencyService>();
        services.AddScoped<IAiccLibAssembler, AiccLibAssemblerService>();
        services.AddScoped<IAiccLibLibrary, AiccLibLibraryService>();
        return services;
    }
}
