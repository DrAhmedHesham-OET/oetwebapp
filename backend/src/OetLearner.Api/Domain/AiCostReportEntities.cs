using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace OetLearner.Api.Domain;

/// <summary>Lifecycle of one generated report.</summary>
public static class AiCostReportStatuses
{
    public const string Succeeded = "succeeded";
    public const string Partial = "partial";
    public const string Failed = "failed";
}

/// <summary>What caused a report to be generated.</summary>
public static class AiCostReportTriggers
{
    public const string Scheduled = "scheduled";
    public const string Manual = "manual";
}

/// <summary>Per-recipient delivery outcome.</summary>
public static class AiCostReportDeliveryStatuses
{
    public const string Sent = "sent";
    public const string Failed = "failed";
}

/// <summary>
/// Singleton settings row for the automated Daily AI Cost &amp; Usage Report (owner directive 2026-10-15).
/// Defaults to enabled at 09:00 Africa/Cairo to the two owner addresses; every field is admin-editable from
/// <c>/admin/ai-pipelines</c>. The two default recipients must each independently receive the full report.
/// </summary>
public class AiCostReportSettings
{
    [Key]
    [MaxLength(32)]
    public string Id { get; set; } = "default";

    public bool Enabled { get; set; } = true;

    /// <summary>Local Cairo hour (0-23) at which the report is sent.</summary>
    public int SendHourCairo { get; set; } = 23;

    /// <summary>Local Cairo minute (0-59) at which the report is sent.</summary>
    public int SendMinuteCairo { get; set; } = 59;

    /// <summary>JSON array of recipient addresses; defaults to the two owner addresses.</summary>
    [MaxLength(2048)]
    public string RecipientsJson { get; set; } =
        "[\"drahmedhesham222@gmail.com\",\"support@oetwithdrhesham.co.uk\"]";

    public DateTimeOffset UpdatedAt { get; set; }

    [MaxLength(64)]
    public string? UpdatedByAdminId { get; set; }
}

/// <summary>
/// One generated Daily AI Cost &amp; Usage Report. The PDF and CSV are stored so the report can be downloaded
/// again or re-sent without regenerating, and <see cref="PeriodStart"/>/<see cref="PeriodEnd"/> are the UTC
/// instants of the covered Cairo calendar day so the exact reporting period is always reproducible.
/// </summary>
[Index(nameof(PeriodStart))]
public class AiCostReportRun
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    public DateTimeOffset PeriodStart { get; set; }

    public DateTimeOffset PeriodEnd { get; set; }

    /// <summary>Human label of the covered period, e.g. "2026-10-14 (Africa/Cairo)".</summary>
    [MaxLength(64)]
    public string PeriodLabel { get; set; } = default!;

    public DateTimeOffset GeneratedAt { get; set; }

    /// <summary>Newest usage-row timestamp the report saw; the data-freshness stamp shown in the email.</summary>
    public DateTimeOffset DataFreshnessAt { get; set; }

    /// <summary><see cref="AiCostReportStatuses"/>.</summary>
    [MaxLength(32)]
    public string Status { get; set; } = AiCostReportStatuses.Succeeded;

    /// <summary><see cref="AiCostReportTriggers"/>.</summary>
    [MaxLength(32)]
    public string Trigger { get; set; } = AiCostReportTriggers.Scheduled;

    [MaxLength(64)]
    public string? RequestedByAdminId { get; set; }

    public byte[]? Pdf { get; set; }

    public byte[]? Csv { get; set; }

    /// <summary>The executive summary / section payload as JSON (what the email body is rendered from).</summary>
    public string? SummaryJson { get; set; }

    /// <summary>The alerts raised with this report, as a JSON string array.</summary>
    public string? AlertsJson { get; set; }

    [MaxLength(256)]
    public string? Error { get; set; }
}

/// <summary>One per-recipient delivery attempt of one report. Both recipients are logged independently.</summary>
[Index(nameof(ReportRunId))]
public class AiCostReportDelivery
{
    [Key]
    [MaxLength(64)]
    public string Id { get; set; } = default!;

    [MaxLength(64)]
    public string ReportRunId { get; set; } = default!;

    [MaxLength(256)]
    public string Recipient { get; set; } = default!;

    /// <summary><see cref="AiCostReportDeliveryStatuses"/>.</summary>
    [MaxLength(32)]
    public string Status { get; set; } = default!;

    [MaxLength(64)]
    public string? Provider { get; set; }

    [MaxLength(256)]
    public string? MessageId { get; set; }

    [MaxLength(128)]
    public string? ErrorCode { get; set; }

    [MaxLength(512)]
    public string? ErrorMessage { get; set; }

    public DateTimeOffset AttemptedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}
