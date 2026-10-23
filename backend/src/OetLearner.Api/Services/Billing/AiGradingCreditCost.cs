using OetLearner.Api.Domain;

namespace OetLearner.Api.Services.Billing;

/// <summary>
/// Cost of AI-graded Writing / Speaking exams. Single source of truth so the
/// start-of-exam gate and the submit-time debit stay in lockstep.
/// Owner directive 2026-10-23 (BL-06): the ADMIN AI credit-cost table
/// (<see cref="AiCreditCost"/>, /v1/admin/ai/credit-costs) wins. The in-code numbers below are only
/// the defaults used while the table has no enabled, positive row for an activity.
/// <see cref="WritingExam"/>, <see cref="SpeakingExam"/> and
/// <see cref="SpeakingCard"/> are ACTIVITY COUNTS (letters / cards), not credits;
/// credits = activities x <see cref="CreditsPerWritingOrSpeakingActivity"/>.
/// </summary>
public static class AiGradingCreditCost
{
    /// <summary>
    /// ACTIVITY COUNT, not a credit cost: one Writing letter (one AI-marked
    /// letter / case note) is one activity. Pass it as the debit
    /// <c>quantity</c>; the ledger charges
    /// <see cref="CreditsPerWritingOrSpeakingActivity"/> AI credits for it from
    /// any pool. FINAL 2026-09-06: 1 Writing letter = 2 AI credits.
    /// </summary>
    public const int WritingExam = 1;

    /// <summary>
    /// ACTIVITY COUNT, not a credit cost: a full AI Speaking exam is two cards
    /// (activities), one taken at each card reveal in <c>SpeakingExamService</c>.
    /// FINAL 2026-09-06: 2 cards = 4 AI credits
    /// (<c>SpeakingExam * CreditsPerWritingOrSpeakingActivity</c>). Single-card
    /// practice is <see cref="SpeakingCard"/>.
    /// </summary>
    public const int SpeakingExam = 2;

    /// <summary>
    /// ACTIVITY COUNT, not a credit cost: one AI Speaking card (practice or exam
    /// slot) is one activity, charged
    /// <see cref="CreditsPerWritingOrSpeakingActivity"/> AI credits.
    /// FINAL 2026-09-06: 1 Speaking card = 2 AI credits.
    /// </summary>
    public const int SpeakingCard = 1;

    /// <summary>
    /// FINAL 2026-09-06: one Writing letter or one Speaking card costs
    /// 2 AI credits from ANY pool (dedicated Writing/Speaking, Flexible W/S,
    /// or Shared). Single source of truth so the start-of-exam gate and the
    /// submit-time debit stay in lockstep.
    /// </summary>
    public static int CreditsPerWritingOrSpeakingActivity => CreditsPerWritingActivity;

    /// <summary>Credits for one Writing letter: admin row <c>writing.assessment</c>, default 2.</summary>
    public static int CreditsPerWritingActivity => Price(AiCreditCostService.WritingAssessment, 2);

    /// <summary>Credits for one Speaking card: admin row <c>speaking.role_card</c>, default 2.</summary>
    public static int CreditsPerSpeakingActivity => Price(AiCreditCostService.SpeakingRoleCard, 2);

    /// <summary>Credits for one activity of <paramref name="subtest"/> ("speaking" = a card, anything else = a Writing letter).</summary>
    public static int CreditsPerActivity(string? subtest)
        => string.Equals(subtest, "speaking", StringComparison.OrdinalIgnoreCase) ? CreditsPerSpeakingActivity : CreditsPerWritingActivity;

    /// <summary>
    /// Shared pool cost for one Writing letter or one Speaking card.
    /// Kept for compatibility; equals
    /// <see cref="CreditsPerWritingOrSpeakingActivity"/> since the FINAL
    /// 2026-09-06 uniform 2-credit rule.
    /// </summary>
    public static int SharedWritingOrSpeaking => CreditsPerWritingOrSpeakingActivity;

    /// <summary>One Listening exam / paper costs one Listening credit (a test count, never a price).</summary>
    public const int ListeningExam = 1;

    /// <summary>One Reading exam / paper costs one Reading credit (a test count, never a price).</summary>
    public const int ReadingExam = 1;

    /// <summary>Shared credits one Listening paper costs: admin row <c>listening.analysis</c>, default 1.</summary>
    public static int SharedCreditsPerListeningExam => Price(AiCreditCostService.ListeningAnalysis, ListeningExam);

    /// <summary>Shared credits one Reading paper costs: admin row <c>reading.analysis</c>, default 1.</summary>
    public static int SharedCreditsPerReadingExam => Price(AiCreditCostService.ReadingAnalysis, ReadingExam);

    // A sync, in-memory copy of the enabled, positive admin rows. Null until the first refresh: the defaults apply.
    private static volatile IReadOnlyDictionary<string, int>? _adminPrices;

    private static int Price(string actionCode, int fallback)
        => _adminPrices is { } prices && prices.TryGetValue(actionCode, out var credits) ? credits : fallback;

    /// <summary>Replaces the snapshot from the admin table. A disabled or non-positive row is ignored (the default applies).</summary>
    internal static void ApplyAdminTable(IEnumerable<AiCreditCost> rows)
    {
        var prices = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            if (row.Enabled && row.Credits > 0) prices[row.ActionCode] = row.Credits;
        _adminPrices = prices;
    }
}

/// <summary>Keeps <see cref="AiGradingCreditCost"/> current with the admin AI credit-cost table in every process.</summary>
public sealed class AiGradingCreditCostRefreshWorker(IServiceScopeFactory scopes, ILogger<AiGradingCreditCostRefreshWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopes.CreateScope();
                var rows = await scope.ServiceProvider.GetRequiredService<IAiCreditCostService>().GetAllAsync(stoppingToken);
                AiGradingCreditCost.ApplyAdminTable(rows);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // An unreadable table keeps the last snapshot (or the in-code defaults): it never blocks a debit.
                logger.LogWarning(ex, "AI credit-cost table could not be read; keeping the last prices.");
            }
            try { await Task.Delay(TimeSpan.FromSeconds(OetLearner.Api.Services.TunableConfig.Tunables.WorkerLeftCreditCostRefreshSeconds.Value), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}
