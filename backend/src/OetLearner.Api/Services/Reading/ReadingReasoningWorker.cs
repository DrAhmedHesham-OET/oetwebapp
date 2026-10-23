using OetLearner.Api.Services.Settings;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Services.Reading;

/// <summary>
/// Keeps every Reading question's "Source Evidence &amp; Reasoning" generated, validated and current. Registered through
/// <see cref="Ai.AiCostBearingHostedServiceRegistration"/> because every generation is a paid provider call: in
/// production only the ai-worker runs it. A pass over papers that are already covered costs a few small queries; work is
/// resumable (rows are written one question at a time) and bounded per pass. Switch off with
/// <c>Reading:Reasoning:Enabled=false</c>.
/// </summary>
public sealed class ReadingReasoningWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<ReadingReasoningWorker> logger) : BackgroundService
{
    // Read on every loop iteration, so an admin change applies live.
    private static TimeSpan BusyDelay => TimeSpan.FromMinutes(Tunables.ReadingReasoningBusyMinutes.Value);
    private static TimeSpan IdleDelay => TimeSpan.FromMinutes(Tunables.ReadingReasoningIdleMinutes.Value);
    private static TimeSpan FailureDelay => TimeSpan.FromMinutes(Tunables.ReadingReasoningFailureMinutes.Value);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(150, 300)), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = IdleDelay;
            try
            {
                if (await AdminEnabledAsync(stoppingToken))
                {
                    var report = await RunOnceAsync(stoppingToken);
                    if (report.Generated > 0 || report.Superseded > 0 || report.SourceReextractions > 0 || report.Revalidated > 0) delay = BusyDelay;
                    // A pass that produced nothing but provider failures (a spent subscription window, a refused model) waits
                    // longer before trying again instead of failing a handful of questions every two minutes.
                    if (report.Failed > 0 && report.Validated == 0) delay = FailureDelay;
                    // Every Max account is at its usage ceiling (or none is configured): Writing and Speaking keep the headroom.
                    if (report.Paused) delay = FailureDelay;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Reading reasoning tick failed."); }

            try { await Task.Delay(delay, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>The admin switch (Admin > Settings > AI Gateway). Unreadable settings keep the built-in default (on).</summary>
    private async Task<bool> AdminEnabledAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var settings = await scope.ServiceProvider.GetRequiredService<IRuntimeSettingsProvider>().GetAsync(ct);
            return settings.AiGateway.ReadingReasoningEnabled;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Reading reasoning admin settings could not be read; using the built-in default.");
            return true;
        }
    }

    public async Task<ReadingReasoningRunReport> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IReadingReasoningService>();
        AiGatewaySettings gateway;
        try { gateway = (await scope.ServiceProvider.GetRequiredService<IRuntimeSettingsProvider>().GetAsync(ct)).AiGateway; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Reading reasoning admin settings could not be read; using the built-in defaults.");
            gateway = new AiGatewaySettings(string.Empty, string.Empty, string.Empty, string.Empty, 0, 0, 0, 0, string.Empty, [], 0, 0, 0);
        }

        var report = await service.RunAsync(
            new ReadingReasoningRunOptions(
                PaperId: null,
                MaxQuestions: gateway.ReadingReasoningMaxQuestionsPerPass,
                Budget: TimeSpan.FromMinutes(gateway.ReadingReasoningBudgetMinutes),
                // Provider, model, effort and parallelism are admin settings (Admin > Settings > AI Gateway). Owner decision
                // 23 Oct 2026: by default the Claude subscription (the two Max accounts, spread by question) with Sonnet 5.5 at
                // extra-high thinking. The feature's default route (reading.explanation.v1) lands on the `anthropic` API row,
                // whose stored key Anthropic rejects, so the providers are always pinned.
                MaxParallel: gateway.ReadingReasoningMaxParallel,
                Providers: gateway.ReadingReasoningProvidersCsv
                    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                Model: gateway.ReadingReasoningModel,
                ThinkingEffort: gateway.ReadingReasoningEffort),
            ct);
        if (report.Generated > 0 || report.Superseded > 0 || report.SourceReextractions > 0 || report.Revalidated > 0)
        {
            logger.LogInformation(
                "{Event} papers={Papers} considered={Considered} generated={Generated} validated={Validated} flagged={Flagged} failed={Failed} superseded={Superseded} reextractions={Reextractions} revalidated={Revalidated} budgetExhausted={BudgetExhausted}",
                "reading.reasoning.tick",
                report.PapersChecked,
                report.QuestionsConsidered,
                report.Generated,
                report.Validated,
                report.Flagged,
                report.Failed,
                report.Superseded,
                report.SourceReextractions,
                report.Revalidated,
                report.BudgetExhausted);
        }

        return report;
    }
}
