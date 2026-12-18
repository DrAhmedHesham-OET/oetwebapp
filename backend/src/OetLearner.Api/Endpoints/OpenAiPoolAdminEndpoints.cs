using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OetLearner.Api.Configuration;
using OetLearner.Api.Data;
using OetLearner.Api.Services;
using OetLearner.Api.Services.AiPipeline;
using OetLearner.Api.Services.Rulebook;
using OetLearner.Api.Services.Seeding;
using OetLearner.Api.Services.Speaking;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>Admin control plane for the OpenAI funding pool: API credit grants, the approved funding order (gift accounts
/// first, the configured paid key last), Codex seat state, the read-only usage ledger and the single-recipient alert
/// controls. It never returns key material and never writes a saved pipeline order.</summary>
public static class OpenAiPoolAdminEndpoints
{
    public static IEndpointRouteBuilder MapOpenAiPoolAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/ai/openai-pool")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        group.MapGet("", async (
            IOpenAiPoolRegistry registry,
            LearnerDbContext db,
            ISubscriptionAccountPool pool,
            ISubscriptionAccountStateProvider state,
            ICodexAccessTokenStore tokens,
            IOptions<LiveVoiceOptions> liveVoice,
            CancellationToken ct) => Results.Ok(await OverviewAsync(registry, db, pool, state, tokens, liveVoice.Value, ct)));

        // Read only. Every figure is an estimate from the platform's own records; none comes from an invoice.
        group.MapGet("/ledger", async (
            IOpenAiPoolRegistry registry,
            LearnerDbContext db,
            ICostBreakdownService costs,
            string? from,
            string? to,
            string? format,
            CancellationToken ct) => await LedgerAsync(registry, db, costs, from, to, format, ct));

        group.MapPost("/grants", async (
            OpenAiGrantDto dto,
            IOpenAiPoolRegistry registry,
            LearnerDbContext db,
            ISubscriptionAccountPool pool,
            ISubscriptionAccountStateProvider state,
            ICodexAccessTokenStore tokens,
            IOptions<LiveVoiceOptions> liveVoice,
            HttpContext http,
            CancellationToken ct) =>
        {
            var actor = Actor(http);
            await registry.SaveGrantAsync(ToInput(null, dto), actor.Id, actor.Name, ct);
            return Results.Ok(await OverviewAsync(registry, db, pool, state, tokens, liveVoice.Value, ct));
        }).RequireRateLimiting("PerUserWrite");

        group.MapPut("/grants/{id}", async (
            string id,
            OpenAiGrantDto dto,
            IOpenAiPoolRegistry registry,
            LearnerDbContext db,
            ISubscriptionAccountPool pool,
            ISubscriptionAccountStateProvider state,
            ICodexAccessTokenStore tokens,
            IOptions<LiveVoiceOptions> liveVoice,
            HttpContext http,
            CancellationToken ct) =>
        {
            var actor = Actor(http);
            await registry.SaveGrantAsync(ToInput(id, dto), actor.Id, actor.Name, ct);
            return Results.Ok(await OverviewAsync(registry, db, pool, state, tokens, liveVoice.Value, ct));
        }).RequireRateLimiting("PerUserWrite");

        group.MapDelete("/grants/{id}", async (
            string id,
            IOpenAiPoolRegistry registry,
            HttpContext http,
            CancellationToken ct) =>
        {
            var actor = Actor(http);
            if (!await registry.DeleteGrantAsync(id, actor.Id, actor.Name, ct))
                throw ApiException.NotFound("openai_grant_missing", "That grant no longer exists.");
            return Results.Ok(new { deleted = id });
        }).RequireRateLimiting("PerUserWrite");

        return app;
    }

    private static OpenAiPoolGrantInput ToInput(string? id, OpenAiGrantDto dto) => new(
        id ?? dto.Id, dto.AccountId ?? string.Empty, dto.Label ?? string.Empty, dto.Kind ?? "promo", dto.AmountUsd,
        dto.StartsAt ?? DateTimeOffset.UtcNow, dto.ExpiresAt ?? DateTimeOffset.UtcNow, dto.Notes, dto.IsActive);

    private static (string Id, string Name) Actor(HttpContext http)
    {
        var id = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
        return (id, http.User.FindFirstValue(ClaimTypes.Name) ?? id);
    }

    private static async Task<object> OverviewAsync(
        IOpenAiPoolRegistry registry,
        LearnerDbContext db,
        ISubscriptionAccountPool pool,
        ISubscriptionAccountStateProvider state,
        ICodexAccessTokenStore tokens,
        LiveVoiceOptions liveVoice,
        CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var accounts = await (
            from a in db.AiProviderAccounts.AsNoTracking()
            join p in db.AiProviders.AsNoTracking() on a.ProviderId equals p.Id
            where p.Code == OpenAiFundingPool.ProviderCode
            select new
            {
                a.Id, a.Label, a.ApiKeyHint, a.IsActive, a.Priority, a.ExhaustedUntil, a.RequestsUsedThisMonth,
                a.LastTestedAt, a.LastTestStatus, a.LastTestError,
            })
            .ToListAsync(ct);
        var plan = await registry.GetOrderPlanAsync(ct);
        var order = plan.OrderedAccountIds;
        var skippedIds = plan.SkippedAccountIds.ToHashSet(StringComparer.Ordinal);
        var orderRank = order.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i, StringComparer.Ordinal);
        var grants = await registry.ListGrantsAsync(ct);
        var grantViews = grants.Select(g =>
        {
            var grantState = !g.IsActive ? "disabled" : g.ExpiresAt <= now ? "expired" : g.StartsAt > now ? "upcoming" : "active";
            return new
            {
                g.Id, g.AccountId, g.Label, g.Kind, g.AmountUsd, g.StartsAt, g.ExpiresAt, g.Notes, g.IsActive,
                state = grantState, g.UpdatedAt, g.UpdatedBy,
            };
        }).ToList();

        var apiAccounts = accounts
            .Select(a => new
            {
                a.Id, a.Label, a.ApiKeyHint, a.IsActive, a.Priority, a.ExhaustedUntil, a.RequestsUsedThisMonth,
                order = orderRank.TryGetValue(a.Id, out var rank) ? rank + 1 : accounts.Count + 1,
                parkedUntil = ParkedUntil(a.ExhaustedUntil, now),
                lastRefusalReason = RefusalReason(a.IsActive, a.ExhaustedUntil, a.LastTestStatus, a.LastTestError, now),
                lastCheckedAt = a.LastTestedAt,
                skippedByRule = skippedIds.Contains(a.Id),
                grants = grantViews.Where(g => g.AccountId == a.Id).ToList(),
            })
            .OrderBy(a => a.order).ThenBy(a => a.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Codex seats: refresh the read-only state, then pair it with the token status for each seeded/dedicated row.
        await pool.RefreshAsync(state, ct);
        var codexCodes = WritingSubscriptionProviderDefaults.CodexGroupCodes;
        var providerRows = await db.AiProviders.AsNoTracking()
            .Where(p => codexCodes.Contains(p.Code))
            .Select(p => new { p.Code, p.Name, p.IsActive })
            .ToListAsync(ct);
        var tokenStatuses = await tokens.GetAllStatusesAsync(ct);
        var seatStatuses = pool.Accounts.Where(a => codexCodes.Contains(a.ProviderCode, StringComparer.OrdinalIgnoreCase))
            .ToDictionary(a => a.ProviderCode, StringComparer.OrdinalIgnoreCase);
        var codexSeats = codexCodes.Select(code =>
        {
            seatStatuses.TryGetValue(code, out var status);
            var p = providerRows.FirstOrDefault(r => r.Code == code);
            var windows = (status?.Windows ?? Array.Empty<SubscriptionAccountWindow>())
                .Select(w => new { w.Label, w.UsedTokens, w.Cap, w.UsedPct, w.ResetsAt }).ToList();
            tokenStatuses.TryGetValue(code, out var token);
            return new
            {
                providerCode = code,
                name = p?.Name ?? status?.Name ?? code,
                isActive = p?.IsActive ?? false,
                standing = status?.Standing.ToString().ToLowerInvariant() ?? "unknown",
                reachable = status?.Reachable ?? false,
                cooldownUntil = status?.CooldownUntil,
                lastQuotaErrorAt = status?.LastQuotaErrorAt,
                lastQuotaErrorKind = status?.LastQuotaErrorKind,
                windows,
                accessToken = token,
            };
        }).ToList();

        var alertEmail = Tunables.OpenAiPoolResetAlertEmail.Value;
        var lastCodexAlertAt = await ReadLastAlertAsync(db, OpenAiPoolAlerts.CodexStateFlagKey, ct);
        var activeNowUsd = grantViews.Where(g => g.state == "active").Sum(g => g.AmountUsd);
        var nextExpiry = grantViews.Where(g => g.state == "active").OrderBy(g => g.ExpiresAt).Select(g => (DateTimeOffset?)g.ExpiresAt).FirstOrDefault();

        // Funding order as the pool really tries it: gift accounts that can serve, then the configured paid key.
        var poolEnabled = Tunables.SpeakingOpenAiFundingPoolEnabled.Value;
        var paidConfigured = !string.IsNullOrWhiteSpace(liveVoice.OpenAiApiKey);
        var approvedOrder = Tunables.OpenAiPoolAccountOrder.Value;
        var effectiveOrder = poolEnabled
            ? plan.Rows.Where(r => r.Tried).Select(r => r.Label).Append(OpenAiFundingPool.ConfiguredLabel).ToList()
            : new List<string> { OpenAiFundingPool.ConfiguredLabel };
        var orderDisclosure = plan.Rows
            .Select(r => new
            {
                rank = r.Rank,
                accountId = (string?)r.AccountId,
                label = r.Label,
                reason = r.Reason,
                listed = r.Listed,
                tried = poolEnabled && r.Tried,
                skipped = r.Skipped,
                parkedUntil = r.ParkedUntil,
                capReached = r.CapReached,
            })
            .Append(new
            {
                rank = plan.Rows.Count + 1,
                accountId = (string?)null,
                label = OpenAiFundingPool.ConfiguredLabel,
                reason = paidConfigured
                    ? "Always last. Serves only when no gift account above can, or when the pool is off."
                    : "Always last. No paid key is configured, so live voice has no route once every account above is unusable.",
                listed = false,
                tried = true,
                skipped = false,
                parkedUntil = (DateTimeOffset?)null,
                capReached = false,
            })
            .ToList();
        var orderMismatchReasons = new List<string>();
        if (approvedOrder.Count > 0)
        {
            if (!poolEnabled) orderMismatchReasons.Add("The live voice pool is off, so the approved order is not used.");
            foreach (var item in plan.UnmatchedApproved)
                orderMismatchReasons.Add($"\"{item}\" does not match an active pool account.");
            orderMismatchReasons.AddRange(plan.Notes ?? []);
            foreach (var row in plan.Rows.Where(r => r.Listed && !r.Tried))
                orderMismatchReasons.Add($"{row.Label} is in the approved order but is not tried now: {row.Reason}");
        }

        var warnings = new List<object>();
        if (!poolEnabled)
            warnings.Add(new { code = "pool_off", message = "The live voice pool is OFF. Every live voice session uses the configured paid key and no gift credit is used." });
        else if (accounts.Count > 0 && !plan.Rows.Any(r => r.Tried))
            warnings.Add(new { code = "no_gift_route", message = "No gift account can serve right now (expired, parked, at its request cap or switched off). Live voice uses the configured paid key." });

        return new
        {
            generatedAt = now,
            approvedOrder,
            effectiveOrder,
            orderDisclosure,
            orderMismatch = orderMismatchReasons.Count > 0,
            orderMismatchReasons,
            skipExpiredGrantAccounts = Tunables.OpenAiPoolSkipExpiredGrantAccounts.Value,
            warnings,
            spendAlerts = new
            {
                geminiMonthlyCapUsd = Tunables.AiGeminiMonthlyCapUsd.Value,
                geminiAlertPcts = Tunables.AiGeminiAlertPcts.Value,
                maxWindowAlertPct = Tunables.AiPoolMaxWindowAlertPct.Value,
            },
            switches = new
            {
                liveVoicePoolEnabled = poolEnabled,
                parkHours = Tunables.SpeakingOpenAiFundingParkHours.Value,
                resetAlertEnabled = Tunables.OpenAiPoolResetAlertEnabled.Value,
                resetAlertEmail = alertEmail,
                resetAlertRepeatHours = Tunables.OpenAiPoolResetAlertRepeatHours.Value,
                paidAlertEnabled = Tunables.OpenAiPoolPaidAlertEnabled.Value,
                paidAlertCooldownHours = Tunables.OpenAiPoolPaidAlertCooldownHours.Value,
                alertScanMinutes = Tunables.OpenAiPoolAlertScanMinutes.Value,
            },
            totals = new
            {
                activeCreditUsd = activeNowUsd,
                nextExpiry,
                apiAccountCount = apiAccounts.Count,
                codexSeatCount = codexSeats.Count,
                codexSeatsServing = codexSeats.Count(s => s.isActive && s.standing == "serving"),
                paidFallbackConfigured = paidConfigured,
            },
            apiAccounts,
            grants = grantViews,
            codexSeats,
            lastCodexAlertAt,
            alertsSingleRecipient = string.IsNullOrWhiteSpace(alertEmail) ? null : alertEmail.Trim(),
        };
    }

    private static async Task<DateTimeOffset?> ReadLastAlertAsync(LearnerDbContext db, string key, CancellationToken ct)
    {
        var description = await db.FeatureFlags.AsNoTracking()
            .Where(f => f.Key == key).Select(f => f.Description).FirstOrDefaultAsync(ct);
        if (string.IsNullOrWhiteSpace(description)) return null;
        try
        {
            using var doc = JsonDocument.Parse(description);
            if (doc.RootElement.TryGetProperty("lastSentAt", out var value) && value.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(value.GetString(), out var at)) return at;
        }
        catch (JsonException) { }
        return null;
    }

    private static DateTimeOffset? ParkedUntil(DateTimeOffset? exhaustedUntil, DateTimeOffset now)
        => exhaustedUntil is { } at && at > now ? at : null;

    // The pool stores no refusal text, only its effects, so the reason is derived from the stored state and the last admin check.
    private static string? RefusalReason(bool isActive, DateTimeOffset? exhaustedUntil, string? testStatus, string? testError, DateTimeOffset now)
    {
        if (!isActive)
        {
            var detail = string.IsNullOrWhiteSpace(testError) ? string.Empty : testError.Trim();
            if (detail.Length > 120) detail = detail[..120];
            return string.Equals(testStatus, "auth", StringComparison.OrdinalIgnoreCase)
                ? "Credential refused or missing" + (detail.Length > 0 ? ": " + detail : string.Empty)
                : "Switched off, by an admin or after the provider refused the credential";
        }

        return ParkedUntil(exhaustedUntil, now) is not null
            ? "Provider reported quota or billing exhausted; parked, tried again after the park time"
            : null;
    }

    private const string NotInvoice = "estimate, not invoice";
    private const int LedgerMaxDays = 366;

    private static async Task<IResult> LedgerAsync(
        IOpenAiPoolRegistry registry,
        LearnerDbContext db,
        ICostBreakdownService costs,
        string? from,
        string? to,
        string? format,
        CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var toDay = today;
        var fromDay = today.AddDays(-29);
        if (!string.IsNullOrWhiteSpace(to) && !DateOnly.TryParseExact(to.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out toDay))
            throw ApiException.Validation("openai_ledger_range", "Use the date form yyyy-MM-dd for the end of the range.");
        if (toDay < new DateOnly(2020, 1, 1) || toDay > today.AddDays(1))
            throw ApiException.Validation("openai_ledger_range", "The end of the range must be a recent date.");
        if (!string.IsNullOrWhiteSpace(from))
        {
            if (!DateOnly.TryParseExact(from.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out fromDay))
                throw ApiException.Validation("openai_ledger_range", "Use the date form yyyy-MM-dd for the start of the range.");
        }
        else
        {
            fromDay = toDay.AddDays(-29);
        }
        if (toDay > today.AddDays(1) || fromDay < new DateOnly(2020, 1, 1) || fromDay > toDay || toDay.DayNumber - fromDay.DayNumber + 1 > LedgerMaxDays)
            throw ApiException.Validation("openai_ledger_range", $"Pick a range of 1 to {LedgerMaxDays} days that ends on or after it starts.");

        var start = new DateTimeOffset(fromDay.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var end = new DateTimeOffset(toDay.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var now = DateTimeOffset.UtcNow;

        var live = await AiCostBreakdownService.LiveVoiceFundingLedgerAsync(db, start, end, ct);

        var providerCodes = new List<string> { AiProviderRegistry.SpeakingAudioProviderCode, "whisper-asr", "openai-embeddings", "openai" };
        var usageRows = await db.AiUsageRecords.AsNoTracking()
            .Where(u => u.CreatedAt >= start && u.CreatedAt < end && u.ProviderId != null && providerCodes.Contains(u.ProviderId))
            .GroupBy(u => new { u.PeriodDayKey, u.ProviderId, u.KeySource, u.AccountId })
            .Select(g => new
            {
                Day = g.Key.PeriodDayKey,
                Provider = g.Key.ProviderId,
                g.Key.KeySource,
                g.Key.AccountId,
                Calls = g.Count(),
                Successes = g.Count(x => x.Outcome == OetLearner.Api.Domain.AiCallOutcome.Success),
                Usd = g.Sum(x => x.CalculatedCostUsd ?? x.CostEstimateUsd),
            })
            .ToListAsync(ct);
        var accountIds = usageRows.Where(r => r.AccountId != null).Select(r => r.AccountId!).Distinct().ToList();
        var accountLabels = accountIds.Count == 0
            ? new Dictionary<string, string>()
            : await db.AiProviderAccounts.AsNoTracking()
                .Where(a => accountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Label, ct);
        var aiUsage = usageRows
            .OrderBy(r => r.Day, StringComparer.Ordinal).ThenBy(r => r.Provider, StringComparer.Ordinal)
            .Select(r => new
            {
                day = r.Day,
                providerId = r.Provider,
                keySource = r.KeySource.ToString(),
                accountId = r.AccountId,
                accountLabel = r.AccountId is null ? "no account recorded"
                    : accountLabels.TryGetValue(r.AccountId, out var label) ? label : "unknown account",
                calls = r.Calls,
                successes = r.Successes,
                estimatedUsd = Math.Round(r.Usd, 4),
                basis = NotInvoice,
            })
            .ToList();

        var grants = (await registry.ListGrantsAsync(ct))
            .OrderBy(g => g.ExpiresAt)
            .Select(g => new
            {
                g.Id, g.AccountId, g.Label, g.Kind,
                faceValueUsd = g.AmountUsd,
                g.StartsAt, g.ExpiresAt, g.IsActive,
                state = !g.IsActive ? "disabled" : g.ExpiresAt <= now ? "expired" : g.StartsAt > now ? "upcoming" : "active",
            })
            .ToList();

        var callsWithoutAccount = usageRows.Where(r => r.AccountId is null).Sum(r => r.Calls);
        var notRecorded = new
        {
            liveVoiceSessionsFundingNotRecorded = live.SessionsFundingNotRecorded,
            aiUsageCallsWithoutAccount = callsWithoutAccount,
            notes = new[]
            {
                "OpenAI invoices, card charges, auto-reload and the remaining balance are not read by the platform. Check the OpenAI billing console and the invoices.",
                "Live voice writes no AI usage rows. Its minutes come from the session audit; a session whose audit was cleared shows as 'not recorded'.",
                "Which OpenAI organisation or workspace a label belongs to is not stored. Match each label to the issuer's console by hand.",
                "Gemini text and Gemini Live share one key and one cap, so the Gemini figure below is one combined estimate.",
            },
        };

        var gemini = await AiSpendEstimates.GeminiMonthToDateAsync(db, costs, now, ct);
        var geminiCap = (decimal)Tunables.AiGeminiMonthlyCapUsd.Value;
        var geminiMonth = new
        {
            month = gemini.MonthStart.UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            textUsd = Math.Round(gemini.TextUsd, 2),
            liveUsd = Math.Round(gemini.LiveUsd, 2),
            totalUsd = Math.Round(gemini.TotalUsd, 2),
            capUsd = geminiCap,
            percentOfCap = geminiCap > 0m ? Math.Round(gemini.TotalUsd / geminiCap * 100m, 1) : (decimal?)null,
            basis = NotInvoice + ". The figure in Google AI Studio prevails. Alert only, nothing is gated.",
        };

        var rangeLabel = $"{fromDay:yyyy-MM-dd} to {toDay:yyyy-MM-dd} (UTC days)";
        if (string.Equals(format, "csv", StringComparison.OrdinalIgnoreCase))
        {
            var csv = BuildLedgerCsv(live, aiUsage.Select(r => (r.day, r.providerId + "/" + r.keySource, r.accountLabel, r.calls, r.estimatedUsd)).ToList(),
                grants.Select(g => (g.Label, g.Kind, g.AccountId, g.faceValueUsd, g.state, g.ExpiresAt)).ToList(),
                notRecorded.liveVoiceSessionsFundingNotRecorded, notRecorded.aiUsageCallsWithoutAccount, notRecorded.notes);
            return Results.File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"openai-pool-ledger-{fromDay:yyyyMMdd}-{toDay:yyyyMMdd}.csv");
        }

        return Results.Ok(new
        {
            generatedAt = now,
            range = rangeLabel,
            from = fromDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            to = toDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            basis = NotInvoice,
            statement = "Every USD figure here is an estimate from the platform's own records at the rates shown. None of it is an invoice, a card charge or a balance. Recorded grants are shown at face value and are never netted against usage.",
            liveVoice = new
            {
                title = "Live voice by funding label (" + NotInvoice + ")",
                rates = live.Rates,
                rows = live.Rows,
                truncated = live.Truncated,
            },
            aiUsage = new { title = "Other OpenAI usage records (" + NotInvoice + ")", rows = aiUsage },
            recordedGrants = new { title = "recorded grants (face value, never netted)", rows = grants },
            notRecorded = new { title = "not recorded", notRecorded.liveVoiceSessionsFundingNotRecorded, notRecorded.aiUsageCallsWithoutAccount, notRecorded.notes },
            geminiMonth,
        });
    }

    private static string BuildLedgerCsv(
        LiveVoiceFundingLedger live,
        IReadOnlyList<(string Day, string Source, string Label, int Calls, decimal Usd)> usage,
        IReadOnlyList<(string Label, string Kind, string AccountId, decimal FaceValue, string State, DateTimeOffset ExpiresAt)> grants,
        int sessionsNotRecorded,
        int callsWithoutAccount,
        IReadOnlyList<string> notes)
    {
        var sb = new StringBuilder("section,day,source,account_or_label,count,provider_billed_minutes,estimated_minutes,usd,basis,note\r\n");
        static string F(decimal v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        static string M(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        void Row(params string[] cells) => sb.Append(string.Join(',', cells.Select(Csv))).Append("\r\n");

        foreach (var r in live.Rows)
            Row("live_voice_estimate", r.Day, r.Provider, r.FundingLabel, r.Sessions.ToString(CultureInfo.InvariantCulture),
                M(r.ProviderBilledMinutes), M(r.EstimatedMinutes), F(r.EstimatedUsd), r.FundingBasis, NotInvoice);
        foreach (var r in usage)
            Row("ai_usage_estimate", r.Day, r.Source, r.Label, r.Calls.ToString(CultureInfo.InvariantCulture), string.Empty, string.Empty, F(r.Usd), "recorded_usage", NotInvoice);
        foreach (var g in grants)
            Row("recorded_grant", string.Empty, g.Kind, g.Label, string.Empty, string.Empty, string.Empty, F(g.FaceValue), g.State,
                $"recorded grants (face value, never netted); expires {g.ExpiresAt.UtcDateTime:yyyy-MM-dd}");
        Row("not_recorded", string.Empty, "live_voice", "funding account unknown", sessionsNotRecorded.ToString(CultureInfo.InvariantCulture), string.Empty, string.Empty, string.Empty, "not_recorded", "sessions whose audit was cleared or unreadable");
        Row("not_recorded", string.Empty, "ai_usage", "no account recorded", callsWithoutAccount.ToString(CultureInfo.InvariantCulture), string.Empty, string.Empty, string.Empty, "not_recorded", "calls with no funding account");
        foreach (var note in notes)
            Row("not_recorded", string.Empty, "note", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, "not_recorded", note);
        return sb.ToString();
    }

    // Quotes every cell and neutralises a leading formula character so a spreadsheet never runs a label as a formula.
    private static string Csv(string value)
    {
        var cell = value.Length > 0 && "=+-@\t\r".Contains(value[0]) ? "'" + value : value;
        return "\"" + cell.Replace("\"", "\"\"") + "\"";
    }

    public sealed record OpenAiGrantDto(
        string? Id,
        string? AccountId,
        string? Label,
        string? Kind,
        decimal AmountUsd,
        DateTimeOffset? StartsAt,
        DateTimeOffset? ExpiresAt,
        string? Notes,
        bool IsActive = true);
}
