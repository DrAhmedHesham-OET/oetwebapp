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
    private static readonly TimeSpan FailureDelay = TimeSpan.FromMinutes(20);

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
                    // A pass that produced nothing but provider failures (a spent subscription window, a refused model) waits
                    // longer before trying again instead of failing a handful of questions every two minutes.
                    if (report.Failed > 0 && report.Validated == 0) delay = FailureDelay;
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
                MaxQuestions: configuration.GetValue("Reading:Reasoning:MaxQuestionsPerPass", 400),
                Budget: TimeSpan.FromMinutes(configuration.GetValue("Reading:Reasoning:BudgetMinutes", 40)),
                MaxParallel: configuration.GetValue("Reading:Reasoning:MaxParallel", 4),
                // Owner decision 23 Oct 2026: the batch runs on the Claude subscription (the two Max accounts, spread by question)
                // with Sonnet 5.5 at extra-high thinking. The feature's default route (reading.explanation.v1) lands on the
                // `anthropic` API row, whose stored key Anthropic rejects, so the providers are always pinned.
                Providers: configuration.GetValue("Reading:Reasoning:Providers", "writing-claude-sub,writing-claude-sub-2")
                    .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
                Model: configuration.GetValue("Reading:Reasoning:Model", "claude-sonnet-5-5"),
                ThinkingEffort: configuration.GetValue("Reading:Reasoning:ThinkingEffort", "xhigh")),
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
