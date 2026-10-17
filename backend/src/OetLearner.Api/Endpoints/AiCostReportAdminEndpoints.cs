using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OetLearner.Api.Data;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiReporting;

namespace OetLearner.Api.Endpoints;

/// <summary>
/// Admin surface for the automated Daily AI Cost &amp; Usage Report (owner directive 2026-10-15): schedule and
/// recipients, manual generation and resend, report history, per-recipient delivery logs and PDF/CSV downloads.
/// Same permission as the other AI admin pages (<c>ai_config</c>).
/// </summary>
public static class AiCostReportAdminEndpoints
{
    public static IEndpointRouteBuilder MapAiCostReportAdminEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/v1/admin/ai/reports")
            .RequireAuthorization("AdminAiConfig")
            .RequireRateLimiting("PerUser");

        group.MapGet("/settings", async (IAiCostReportService reports, CancellationToken ct) =>
        {
            var settings = await reports.GetSettingsAsync(ct);
            return Results.Ok(new
            {
                enabled = settings.Enabled,
                sendHourCairo = settings.SendHourCairo,
                sendMinuteCairo = settings.SendMinuteCairo,
                timeZone = CairoTime.Name,
                recipients = reports.RecipientsOf(settings),
                updatedAt = settings.UpdatedAt,
                defaults = new { recipients = AiCostReportDefaults.Recipients, sendHourCairo = AiCostReportDefaults.SendHourCairo, sendMinuteCairo = AiCostReportDefaults.SendMinuteCairo },
            });
        });

        group.MapPut("/settings", async (
            ReportSettingsDto dto,
            IAiCostReportService reports,
            HttpContext http,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            try
            {
                var actor = Actor(http);
                var saved = await reports.SaveSettingsAsync(
                    dto.Enabled, dto.SendHourCairo, dto.SendMinuteCairo, dto.Recipients ?? [], actor.Id, ct);
                db.AuditEvents.Add(new AuditEvent
                {
                    Id = Guid.NewGuid().ToString("N"),
                    OccurredAt = DateTimeOffset.UtcNow,
                    ActorId = actor.Id,
                    ActorName = actor.Name,
                    Action = "AiCostReportSettingsUpdated",
                    ResourceType = "AiConfig",
                    ResourceId = "default",
                    Details = JsonSerializer.Serialize(new
                    {
                        enabled = saved.Enabled,
                        sendHourCairo = saved.SendHourCairo,
                        sendMinuteCairo = saved.SendMinuteCairo,
                        recipients = reports.RecipientsOf(saved),
                    }),
                });
                await db.SaveChangesAsync(ct);
                return Results.Ok(new
                {
                    enabled = saved.Enabled,
                    sendHourCairo = saved.SendHourCairo,
                    sendMinuteCairo = saved.SendMinuteCairo,
                    recipients = reports.RecipientsOf(saved),
                });
            }
            catch (ArgumentException ex)
            {
                return new ApiErrorResult(400, "ai_report_settings_invalid", ex.Message);
            }
        }).RequireRateLimiting("PerUserWrite");

        // Reviewer-subscription tokens and candidate-Sami routing for the chosen window (owner directive 2026-10-17).
        // Read-only evidence: nothing here changes a reviewer, a route or a quota.
        group.MapGet("/monitoring", async (string? window, IAiMonitoringService monitoring, CancellationToken ct) =>
        {
            var (start, end, label) = MonitoringWindows.Resolve(window, DateTimeOffset.UtcNow);
            var reviewer = await monitoring.BuildReviewerAsync(label, start, end, true, ct);
            var sami = await monitoring.BuildSamiAsync(label, start, end, ct);
            return Results.Ok(new { window = label, reviewer, sami });
        });

        group.MapGet("/history", async (LearnerDbContext db, int? take, CancellationToken ct) =>
        {
            var limit = Math.Clamp(take ?? 30, 1, 200);
            var runs = await db.AiCostReportRuns.AsNoTracking()
                .OrderByDescending(r => r.GeneratedAt)
                .Take(limit)
                .Select(r => new
                {
                    r.Id,
                    r.PeriodLabel,
                    r.PeriodStart,
                    r.PeriodEnd,
                    r.GeneratedAt,
                    r.DataFreshnessAt,
                    r.Status,
                    r.Trigger,
                    r.RequestedByAdminId,
                    r.Error,
                    hasPdf = r.Pdf != null,
                    hasCsv = r.Csv != null,
                    alerts = r.AlertsJson,
                })
                .ToListAsync(ct);

            var runIds = runs.Select(r => r.Id).ToList();
            var deliveries = await db.AiCostReportDeliveries.AsNoTracking()
                .Where(d => runIds.Contains(d.ReportRunId))
                .OrderBy(d => d.AttemptedAt)
                .ToListAsync(ct);

            return Results.Ok(new
            {
                runs = runs.Select(r => new
                {
                    r.Id,
                    r.PeriodLabel,
                    r.PeriodStart,
                    r.PeriodEnd,
                    r.GeneratedAt,
                    r.DataFreshnessAt,
                    r.Status,
                    r.Trigger,
                    r.RequestedByAdminId,
                    r.Error,
                    r.hasPdf,
                    r.hasCsv,
                    alertCount = CountAlerts(r.alerts),
                    deliveries = deliveries.Where(d => d.ReportRunId == r.Id).Select(ToDeliveryView).ToList(),
                }),
            });
        });

        group.MapGet("/deliveries", async (LearnerDbContext db, int? take, CancellationToken ct) =>
        {
            var limit = Math.Clamp(take ?? 50, 1, 500);
            var rows = await db.AiCostReportDeliveries.AsNoTracking()
                .OrderByDescending(d => d.AttemptedAt)
                .Take(limit)
                .ToListAsync(ct);
            return Results.Ok(new { deliveries = rows.Select(ToDeliveryView).ToList() });
        });

        group.MapGet("/runs/{id}", async (string id, LearnerDbContext db, CancellationToken ct) =>
        {
            var run = await db.AiCostReportRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
            if (run is null) return Results.NotFound();
            var deliveries = await db.AiCostReportDeliveries.AsNoTracking()
                .Where(d => d.ReportRunId == id).OrderBy(d => d.AttemptedAt).ToListAsync(ct);
            return Results.Ok(new
            {
                run = new
                {
                    run.Id, run.PeriodLabel, run.PeriodStart, run.PeriodEnd, run.GeneratedAt,
                    run.DataFreshnessAt, run.Status, run.Trigger, run.RequestedByAdminId, run.Error,
                    summary = run.SummaryJson, alerts = run.AlertsJson,
                },
                deliveries = deliveries.Select(ToDeliveryView).ToList(),
            });
        });

        group.MapGet("/runs/{id}/pdf", async (string id, LearnerDbContext db, CancellationToken ct) =>
        {
            var run = await db.AiCostReportRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
            if (run?.Pdf is not { Length: > 0 } pdf) return Results.NotFound();
            return Results.File(pdf, "application/pdf", $"ai-cost-report-{SafeName(run.PeriodLabel)}.pdf");
        });

        group.MapGet("/runs/{id}/csv", async (string id, LearnerDbContext db, CancellationToken ct) =>
        {
            var run = await db.AiCostReportRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
            if (run?.Csv is not { Length: > 0 } csv) return Results.NotFound();
            return Results.File(csv, "text/csv; charset=utf-8", $"ai-cost-report-{SafeName(run.PeriodLabel)}.csv");
        });

        // Manual generation. send=false (default) only builds and stores; send=true emails it as well.
        group.MapPost("/generate", async (
            ReportGenerateDto? dto,
            IAiCostReportService reports,
            HttpContext http,
            CancellationToken ct) =>
        {
            var actor = Actor(http);
            var recipients = dto?.Recipients is { Count: > 0 } r ? r : null;
            try
            {
                if (dto?.Send == true)
                {
                    var run = await reports.GenerateAndSendAsync(AiCostReportTriggers.Manual, actor.Id, recipients, ct);
                    return Results.Ok(new { run.Id, run.PeriodLabel, sent = true });
                }

                var built = await reports.GenerateAsync(AiCostReportTriggers.Manual, actor.Id, ct);
                return Results.Ok(new { built.Id, built.PeriodLabel, sent = false });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return new ApiErrorResult(500, "ai_report_generate_failed", ex.Message);
            }
        }).RequireRateLimiting("PerUserWrite");

        group.MapPost("/deliveries/{id}/resend", async (
            string id,
            IAiCostReportService reports,
            LearnerDbContext db,
            CancellationToken ct) =>
        {
            var original = await db.AiCostReportDeliveries.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct);
            if (original is null) return Results.NotFound();
            var deliveries = await reports.SendAsync(original.ReportRunId, [original.Recipient], ct);
            return Results.Ok(new { deliveries = deliveries.Select(ToDeliveryView).ToList() });
        }).RequireRateLimiting("PerUserWrite");

        return app;
    }

    private static object ToDeliveryView(AiCostReportDelivery d) => new
    {
        d.Id,
        d.ReportRunId,
        d.Recipient,
        d.Status,
        d.Provider,
        d.MessageId,
        d.ErrorCode,
        d.ErrorMessage,
        d.AttemptedAt,
        d.CompletedAt,
    };

    private static int CountAlerts(string? alertsJson)
    {
        if (string.IsNullOrWhiteSpace(alertsJson)) return 0;
        try { return JsonSerializer.Deserialize<List<string>>(alertsJson)?.Count ?? 0; }
        catch (Exception ex) when (ex is JsonException or NotSupportedException) { return 0; }
    }

    private static string SafeName(string label) => new(label.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_').ToArray());

    private static (string Id, string Name) Actor(HttpContext http)
    {
        var id = http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "system";
        return (id, http.User.FindFirstValue(ClaimTypes.Name) ?? id);
    }

    public sealed record ReportSettingsDto(bool Enabled, int SendHourCairo, int SendMinuteCairo, IReadOnlyList<string>? Recipients);

    public sealed record ReportGenerateDto(bool? Send, IReadOnlyList<string>? Recipients);
}
