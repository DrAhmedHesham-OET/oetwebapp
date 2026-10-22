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
    private static readonly TimeSpan BusyDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan IdleDelay = TimeSpan.FromMinutes(45);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(150, 300)), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = IdleDelay;
            try
            {
                if (configuration.GetValue("Reading:Reasoning:Enabled", true))
                {
                    var report = await RunOnceAsync(stoppingToken);
                    if (report.Generated > 0 || report.Superseded > 0 || report.SourceReextractions > 0) delay = BusyDelay;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Reading reasoning tick failed."); }

            try { await Task.Delay(delay, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    public async Task<ReadingReasoningRunReport> RunOnceAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IReadingReasoningService>();
        var report = await service.RunAsync(
            new ReadingReasoningRunOptions(
                PaperId: null,
                MaxQuestions: configuration.GetValue("Reading:Reasoning:MaxQuestionsPerPass", 240),
                Budget: TimeSpan.FromMinutes(configuration.GetValue("Reading:Reasoning:BudgetMinutes", 35)),
                MaxParallel: configuration.GetValue("Reading:Reasoning:MaxParallel", 4),
                // The feature's default route (reading.explanation.v1) lands on the `anthropic` row, whose stored key Anthropic
                // rejects (22 Oct 2026). The batch is pinned to a working paid row instead; set the key empty to use the default route.
                Provider: configuration.GetValue("Reading:Reasoning:Provider", "openai-platform"),
                Model: configuration.GetValue("Reading:Reasoning:Model", string.Empty)),
            ct);
        if (report.Generated > 0 || report.Superseded > 0 || report.SourceReextractions > 0)
        {
            logger.LogInformation(
                "{Event} papers={Papers} considered={Considered} generated={Generated} validated={Validated} flagged={Flagged} failed={Failed} superseded={Superseded} reextractions={Reextractions} budgetExhausted={BudgetExhausted}",
                "reading.reasoning.tick",
                report.PapersChecked,
                report.QuestionsConsidered,
                report.Generated,
                report.Validated,
                report.Flagged,
                report.Failed,
                report.Superseded,
                report.SourceReextractions,
                report.BudgetExhausted);
        }

        return report;
    }
}
