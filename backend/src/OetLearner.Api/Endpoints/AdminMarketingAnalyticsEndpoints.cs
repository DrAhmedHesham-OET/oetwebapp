using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using OetLearner.Api.Services.AiReporting;
using OetLearner.Api.Services.Marketing;
using OetLearner.Api.Services.TunableConfig;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin Marketing Analytics (owner brief 2026-11-01). Mounted at <c>/v1/admin/marketing-analytics</c>.
/// Viewing needs <c>marketing:analytics_read</c>; every download needs <c>marketing:analytics_export</c> and writes an audit row.
/// The internal level (order-level records) additionally needs <c>billing:read</c>; everyone else gets the aggregated agency level,
/// which the server enforces, not the page. Files are generated per request and streamed with no-store, so there is no stored file or
/// copyable link that outlives the caller's session.
/// </summary>
public static class AdminMarketingAnalyticsEndpoints
{
    private static readonly string[] Granularities = ["day", "week", "month"];

    public static IEndpointRouteBuilder MapAdminMarketingAnalyticsEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/marketing-analytics")
            .RequireAuthorization("AdminMarketingAnalyticsRead")
            .RequireRateLimiting("PerUser");

        group.MapGet("/catalogue", GetCatalogue);
        group.MapGet("/filters", async (MarketingAnalyticsService svc, CancellationToken ct) => Results.Ok(await svc.GetFilterOptionsAsync(ct)));
        group.MapGet("/reports/{key}", GetReport);
        // Aggregated ads-page funnel (owner spec v1.2, 1 Dec 2026): same agency read permission, never billing access.
        group.MapGet("/ads-funnel", AdminAdsFunnelReportEndpoints.GetAdsFunnel);
        group.MapGet("/export/{key}", ExportOne).WithAdminWrite("AdminMarketingAnalyticsExport");
        group.MapGet("/export-all", ExportAll).WithAdminWrite("AdminMarketingAnalyticsExport");
        return app;
    }

    private static async Task<bool> CanSeeInternalAsync(HttpContext http, IAuthorizationService auth)
        => (await auth.AuthorizeAsync(http.User, "AdminMarketingAnalyticsInternal")).Succeeded;

    private static async Task<(bool Internal, IResult? Error)> ResolveLevelAsync(HttpContext http, IAuthorizationService auth)
    {
        var internalOk = await CanSeeInternalAsync(http, auth);
        var requested = http.Request.Query["level"].ToString().Trim().ToLowerInvariant();
        var wantInternal = requested == "internal" || (requested.Length == 0 && internalOk);
        if (wantInternal && !internalOk)
            return (false, new ApiErrorResult(403, "marketing_internal_forbidden", "The internal level needs billing access. Use the agency level."));
        return (wantInternal, null);
    }

    private static IResult? ReadFilter(HttpContext http, TimeProvider clock, out MarketingFilter filter)
    {
        var query = http.Request.Query;
        string? Q(string name)
        {
            var text = query[name].ToString().Trim();
            return text.Length == 0 ? null : text.Length <= 100 ? text : text[..100];
        }

        var end = CairoTime.DayOf(clock.GetUtcNow());
        var start = end.AddDays(-29);
        filter = new MarketingFilter(start, end, "day", null, null, null, null, null, null, null);

        if (Q("from") is { } fromText)
        {
            if (!DateOnly.TryParseExact(fromText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out start))
                return new ApiErrorResult(400, "marketing_bad_date", "from must be a date like 2026-11-01.");
        }

        if (Q("to") is { } toText)
        {
            if (!DateOnly.TryParseExact(toText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out end))
                return new ApiErrorResult(400, "marketing_bad_date", "to must be a date like 2026-11-30.");
        }

        if (start > end) return new ApiErrorResult(400, "marketing_bad_range", "from must not be after to.");
        if (end.DayNumber - start.DayNumber + 1 > Tunables.MarketingMaxRangeDays.Value)
            return new ApiErrorResult(400, "marketing_range_too_long", $"A report can cover at most {Tunables.MarketingMaxRangeDays.Value} days.");

        var granularity = (Q("granularity") ?? "day").ToLowerInvariant();
        if (!Granularities.Contains(granularity)) return new ApiErrorResult(400, "marketing_bad_granularity", "granularity must be day, week or month.");

        filter = new MarketingFilter(start, end, granularity, Q("source"), Q("medium"), Q("campaign"), Q("profession"), Q("sku"), Q("provider"), Q("currency"));
        return null;
    }

    private static async Task<IResult> GetCatalogue(HttpContext http, IAuthorizationService auth)
    {
        var internalOk = await CanSeeInternalAsync(http, auth);
        var canExport = (await auth.AuthorizeAsync(http.User, "AdminMarketingAnalyticsExport")).Succeeded;
        return Results.Ok(new
        {
            level = internalOk ? "internal" : "agency",
            canExport,
            timezone = CairoTime.Name,
            version = MarketingAnalyticsService.ReportVersion,
            maxRangeDays = Tunables.MarketingMaxRangeDays.Value,
            reports = MarketingAnalyticsService.Catalogue
                .Where(r => internalOk || !r.InternalOnly)
                .Select(r => new { r.Key, r.Number, r.Title, r.Description, r.DateBasis, r.InternalOnly }),
        });
    }

    private static async Task<(MarketingReportInfo? Info, MarketingFilter Filter, bool Internal, IResult? Error)> PrepareAsync(
        string? key, HttpContext http, IAuthorizationService auth, TimeProvider clock)
    {
        var filterError = ReadFilter(http, clock, out var filter);
        if (filterError is not null) return (null, filter, false, filterError);

        var (internalLevel, levelError) = await ResolveLevelAsync(http, auth);
        if (levelError is not null) return (null, filter, false, levelError);

        MarketingReportInfo? info = null;
        if (key is not null)
        {
            info = MarketingAnalyticsService.Find(key);
            if (info is null) return (null, filter, internalLevel, new ApiErrorResult(404, "marketing_report_unknown", "No such report."));
            if (info.InternalOnly && !internalLevel)
                return (null, filter, internalLevel, new ApiErrorResult(403, "marketing_internal_forbidden", "That report is internal only."));
        }

        return (info, filter, internalLevel, null);
    }

    private static async Task<IResult> GetReport(
        string key, HttpContext http, IAuthorizationService auth, MarketingAnalyticsService svc, TimeProvider clock, CancellationToken ct)
    {
        var (info, filter, internalLevel, error) = await PrepareAsync(key, http, auth, clock);
        if (error is not null || info is null) return error ?? new ApiErrorResult(404, "marketing_report_unknown", "No such report.");

        var (tables, generatedAt) = await svc.BuildAsync(filter, internalLevel, [info.Key], ct);
        var table = tables[0];
        var context = new MarketingExportContext(filter, internalLevel ? "internal" : "agency", generatedAt, Tunables.MarketingExportMaxRows.Value);
        return Results.Ok(new
        {
            info = table.Info,
            headers = table.Headers,
            rows = table.Rows,
            status = table.Status,
            notes = table.Notes,
            level = context.Level,
            generatedAt,
            meta = MarketingExportWriter.MetaLines(table, context, false).Select(l => new { key = l.Key, value = l.Value }),
        });
    }

    private static async Task<IResult> ExportOne(
        string key, HttpContext http, IAuthorizationService auth, MarketingAnalyticsService svc, TimeProvider clock, CancellationToken ct)
    {
        var (info, filter, internalLevel, error) = await PrepareAsync(key, http, auth, clock);
        if (error is not null || info is null) return error ?? new ApiErrorResult(404, "marketing_report_unknown", "No such report.");

        var format = http.Request.Query["format"].ToString().Trim().ToLowerInvariant();
        if (format.Length == 0) format = "csv";

        var (tables, generatedAt) = await svc.BuildAsync(filter, internalLevel, [info.Key], ct);
        var table = tables[0];
        var context = new MarketingExportContext(filter, internalLevel ? "internal" : "agency", generatedAt, Tunables.MarketingExportMaxRows.Value);

        byte[] bytes;
        string contentType;
        switch (format)
        {
            case "csv":
                bytes = MarketingExportWriter.Csv(table, context);
                contentType = "text/csv; charset=utf-8";
                break;
            case "xlsx":
                bytes = MarketingExportWriter.Xlsx(table, context);
                contentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
                break;
            case "pdf":
                bytes = MarketingExportWriter.Pdf("Marketing Analytics", [table], context);
                contentType = "application/pdf";
                break;
            default:
                return new ApiErrorResult(400, "marketing_bad_format", "format must be csv, xlsx or pdf.");
        }

        var fileName = $"OET_{MarketingExportWriter.BaseName(table)}_{filter.From:yyyy-MM-dd}_{filter.To:yyyy-MM-dd}.{format}";
        await svc.RecordExportAsync(AdminId(http), AdminName(http), "marketing_analytics.export", info.Key,
            new { report = info.Key, format, level = context.Level, filters = filter.Describe(), from = filter.From, to = filter.To, rows = table.Rows.Count, bytes = bytes.Length }, ct);

        http.Response.Headers.CacheControl = "no-store";
        return Results.File(bytes, contentType, fileName);
    }

    private static async Task<IResult> ExportAll(
        HttpContext http, IAuthorizationService auth, MarketingAnalyticsService svc, TimeProvider clock, CancellationToken ct)
    {
        var (_, filter, internalLevel, error) = await PrepareAsync(null, http, auth, clock);
        if (error is not null) return error;

        var (tables, generatedAt) = await svc.BuildAsync(filter, internalLevel, null, ct);
        var context = new MarketingExportContext(filter, internalLevel ? "internal" : "agency", generatedAt, Tunables.MarketingExportMaxRows.Value);
        var bytes = MarketingExportWriter.ExportAll(tables, context);

        await svc.RecordExportAsync(AdminId(http), AdminName(http), "marketing_analytics.export_all", "all",
            new { level = context.Level, filters = filter.Describe(), from = filter.From, to = filter.To, reports = tables.Count, bytes = bytes.Length }, ct);

        http.Response.Headers.CacheControl = "no-store";
        return Results.File(bytes, "application/zip", $"OET_Marketing_{context.Level}_pack_{filter.From:yyyy-MM-dd}_{filter.To:yyyy-MM-dd}.zip");
    }

    private static string AdminId(HttpContext http)
        => http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? throw new InvalidOperationException("Authenticated admin id is required.");

    private static string AdminName(HttpContext http) => http.User.FindFirstValue(ClaimTypes.Name) ?? "Admin";
}
