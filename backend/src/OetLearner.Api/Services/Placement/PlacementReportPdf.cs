using OetLearner.Api.Services.Placement.Engine;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace OetLearner.Api.Services.Placement;

/// <summary>
/// The candidate's downloadable Placement Test report (owner brief 2 Dec 2026, C03). It is drawn from the SAME sanitised
/// report the result screen shows, so the two never disagree. It carries no method, ruleset, wording or beta label (those
/// stay in the stored report for audit), never shows a level for a skill without an assessed result, and states plainly
/// that it is an estimated English diagnostic, not an official OET score or a CEFR certificate.
/// </summary>
public static class PlacementReportPdf
{
    public const string Disclaimer =
        "This is an estimated English diagnostic to guide your study. It is not an official OET score or a CEFR certificate.";

    private static readonly string[] PrimarySkills = { "RD", "LSN", "SPK", "WRT" };

    private static readonly Dictionary<string, string> SkillLabels = new(StringComparer.Ordinal)
    {
        ["RD"] = "Reading",
        ["LSN"] = "Listening",
        ["SPK"] = "Speaking",
        ["WRT"] = "Writing",
    };

    static PlacementReportPdf()
    {
        // QuestPDF Community licence, accepted the same way WritingPdfService accepts it.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static byte[] Render(PlacementResultReport report)
    {
        var skills = PrimarySkills
            .Select(key => report.Skills.FirstOrDefault(s => string.Equals(s.Skill, key, StringComparison.Ordinal)))
            .Where(s => s is not null)
            .Select(s => s!)
            .ToList();
        var allMeasured = skills.Count == PrimarySkills.Length
            && skills.All(s => s.Status == "measured" && !string.IsNullOrWhiteSpace(s.Band));
        var headline = allMeasured ? HeadlineText(report.Headline) : null;
        var generated = DateTimeOffset.TryParse(report.GeneratedAt, out var at) ? at : DateTimeOffset.UtcNow;

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(42);
                // Ligatures off, as the other platform PDFs do: with them on the text layer cannot map "ti" and "tt" back.
                page.DefaultTextStyle(style => style.FontSize(10.5f).DisableFontFeature("clig").DisableFontFeature("liga"));

                page.Content().Column(column =>
                {
                    column.Spacing(10);

                    column.Item().Text("Placement Test report").FontSize(22).Bold().FontColor(Colors.Blue.Darken3);
                    column.Item().Text(text =>
                    {
                        text.DefaultTextStyle(style => style.FontSize(9.5f).FontColor(Colors.Grey.Darken1));
                        text.Span("Estimated English diagnostic | " + generated.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture));
                    });

                    column.Item().Border(1).BorderColor(Colors.Grey.Lighten1).Padding(10).Column(box =>
                    {
                        box.Spacing(3);
                        box.Item().Text(headline ?? "Overall level: shown once all four skills have an assessed result.")
                            .FontSize(13).Bold();
                        box.Item().Text("Confidence: " + (string.Equals(report.Confidence, "Moderate", StringComparison.OrdinalIgnoreCase) ? "Moderate" : "Low"))
                            .SemiBold();
                        foreach (var reason in report.ConfidenceReasons)
                        {
                            box.Item().Text("- " + reason).FontSize(9.5f).FontColor(Colors.Grey.Darken2);
                        }
                    });

                    column.Item().Text("Your four skills").FontSize(14).Bold();
                    foreach (var skill in skills)
                    {
                        column.Item().Element(c => SkillBlock(c, skill));
                    }

                    Bullets(column, "Your strengths", report.Strengths);
                    Bullets(column, "Your priorities", report.Priorities);

                    if (report.ActionPlan.Count > 0)
                    {
                        column.Item().Text("Your action plan").FontSize(14).Bold();
                        var number = 1;
                        foreach (var step in report.ActionPlan)
                        {
                            column.Item().Column(item =>
                            {
                                item.Item().Text($"{number}. {step.Title}").SemiBold();
                                if (!string.IsNullOrWhiteSpace(step.Detail))
                                {
                                    item.Item().PaddingLeft(14).Text(step.Detail).FontSize(9.5f).FontColor(Colors.Grey.Darken2);
                                }
                            });
                            number++;
                        }
                    }

                    var breakdown = report.Diagnostics.LanguageSystemsBreakdown;
                    var hasDiagnostics = breakdown is not null && (breakdown.Grammar.Total > 0 || breakdown.Vocabulary.Total > 0);
                    if (hasDiagnostics)
                    {
                        column.Item().Text("Grammar and Vocabulary").FontSize(14).Bold();
                        column.Item().Text("A separate diagnostic that guides your study plan. It is not part of the four skill levels.")
                            .FontSize(9.5f).FontColor(Colors.Grey.Darken2);
                        AreaLine(column, "Grammar", breakdown!.Grammar);
                        AreaLine(column, "Vocabulary", breakdown.Vocabulary);
                    }

                    var detail = report.Subskills
                        .Where(g => g.Items.Count > 0)
                        .OrderBy(g => Array.IndexOf(PrimarySkills, g.Skill))
                        .ToList();
                    if (detail.Count > 0)
                    {
                        column.Item().Text("Detailed breakdown").FontSize(14).Bold();
                        foreach (var group in detail)
                        {
                            column.Item().Column(g =>
                            {
                                g.Item().Text(SkillLabels.GetValueOrDefault(group.Skill, group.Skill)).SemiBold();
                                foreach (var item in group.Items)
                                {
                                    g.Item().PaddingLeft(14).Text(
                                        $"{item.Label}: {IndicatorText(item.Indicator)} ({BasisText(item)})").FontSize(9.5f);
                                }
                            });
                        }
                    }

                    if (report.Goal is { } goal && (!string.IsNullOrWhiteSpace(goal.Goal) || goal.Steps.Count > 0))
                    {
                        column.Item().Text("Guidance for your goal").FontSize(14).Bold();
                        if (!string.IsNullOrWhiteSpace(goal.Goal))
                        {
                            column.Item().Text(goal.Goal + (string.IsNullOrWhiteSpace(goal.Detail) ? "" : " - " + goal.Detail)).SemiBold();
                        }
                        foreach (var step in goal.Steps)
                        {
                            column.Item().Text("- " + step).FontSize(9.5f);
                        }
                    }

                    if (report.Readiness is { } readiness && !string.IsNullOrWhiteSpace(readiness.Text))
                    {
                        column.Item().Text("Next step").FontSize(14).Bold();
                        column.Item().Text(readiness.Text);
                    }
                    if (!string.IsNullOrWhiteSpace(report.RetestAdvice))
                    {
                        column.Item().Text(report.RetestAdvice).FontSize(9.5f).FontColor(Colors.Grey.Darken2);
                    }

                    column.Item().PaddingTop(6).Text(Disclaimer).FontSize(9).Italic().FontColor(Colors.Grey.Darken1);
                });

                page.Footer().AlignRight().Text(text =>
                {
                    text.DefaultTextStyle(style => style.FontSize(8).FontColor(Colors.Grey.Darken1));
                    text.Span("OET with Dr Ahmed Hesham | Placement Test report | page ");
                    text.CurrentPageNumber();
                    text.Span(" of ");
                    text.TotalPages();
                });
            });
        });

        document.WithMetadata(new DocumentMetadata
        {
            Title = "Placement Test report",
            Author = "OET with Dr Ahmed Hesham",
            Subject = "Estimated English diagnostic",
            Creator = "OET with Dr Ahmed Hesham",
            Producer = "OET with Dr Ahmed Hesham",
            CreationDate = DateTimeOffset.UtcNow,
            ModifiedDate = DateTimeOffset.UtcNow,
        });
        return document.GeneratePdf();
    }

    private static void SkillBlock(IContainer container, PlacementSkillResult skill)
    {
        var label = SkillLabels.GetValueOrDefault(skill.Skill, skill.Skill);
        var measured = skill.Status == "measured";
        var level = measured ? BandText(skill.Band, skill.Range) : null;
        var note = skill.Notes.FirstOrDefault(PlacementLimits.IsNoResultNote);
        // A technical outcome arrives with status "processing", so its note is read before the status (the download itself
        // is refused while any part is still processing, so this only labels a report that was stored with such a note).
        var state = measured && level is not null
            ? level
            : string.Equals(note, PlacementLimits.TechnicalNote, StringComparison.Ordinal)
                ? "Needs a retry"
                : string.Equals(note, PlacementLimits.AssessingNote, StringComparison.Ordinal) || skill.Status == "processing"
                    ? "Being assessed"
                    : string.Equals(note, PlacementLimits.NotAssessableNote, StringComparison.Ordinal)
                        ? "Could not be assessed"
                        : skill.Status == "not_measured" ? "Not taken yet" : "Not enough evidence yet";

        container.Border(1).BorderColor(Colors.Grey.Lighten2).Padding(8).Column(column =>
        {
            column.Spacing(2);
            column.Item().Row(row =>
            {
                row.RelativeItem().Text(label).SemiBold();
                row.AutoItem().Text(state).Bold().FontColor(measured ? Colors.Blue.Darken2 : Colors.Grey.Darken2);
            });
            if (!measured)
            {
                var why = note ?? skill.Notes.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(why))
                {
                    column.Item().Text(why).FontSize(9.5f).FontColor(Colors.Grey.Darken2);
                }
            }
            if (measured && skill.CanDo.Count > 0)
            {
                column.Item().Text("You can: " + string.Join("; ", skill.CanDo.Take(3))).FontSize(9.5f);
            }
            if (measured && skill.GrowthAreas.Count > 0)
            {
                column.Item().Text("Focus next: " + string.Join("; ", skill.GrowthAreas.Take(3))).FontSize(9.5f);
            }
        });
    }

    private static void Bullets(ColumnDescriptor column, string title, List<string> lines)
    {
        if (lines.Count == 0) return;
        column.Item().Text(title).FontSize(14).Bold();
        foreach (var line in lines)
        {
            column.Item().Text("- " + line).FontSize(9.5f);
        }
    }

    private static void AreaLine(ColumnDescriptor column, string label, PlacementLanguageSystemsArea area)
    {
        if (area.Total <= 0) return;
        column.Item().Text($"{label}: {area.Correct} of {area.Total} correct").SemiBold();
        if (area.Strengths.Count > 0)
        {
            column.Item().PaddingLeft(14).Text("Strengths: " + string.Join(", ", area.Strengths)).FontSize(9.5f);
        }
        if (area.Weaknesses.Count > 0)
        {
            column.Item().PaddingLeft(14).Text("Priorities: " + string.Join(", ", area.Weaknesses)).FontSize(9.5f);
        }
    }

    private static string? BandText(string? band, string[]? range) =>
        range is { Length: 2 } && !string.IsNullOrWhiteSpace(range[0]) && !string.IsNullOrWhiteSpace(range[1]) && range[0] != range[1]
            ? $"{range[0]} - {range[1]}"
            : band;

    private static string? HeadlineText(PlacementHeadline headline) => headline.Kind switch
    {
        "indicative_overall" when !string.IsNullOrWhiteSpace(headline.Band) => "Estimated overall level: " + headline.Band,
        "uneven" when BandText(null, headline.Range) is { } range => "Uneven profile: " + range,
        _ => null,
    };

    private static string IndicatorText(string indicator) => indicator switch
    {
        "strength" => "Strength",
        "developing" => "Developing",
        "priority" => "Priority",
        _ => "Not enough evidence",
    };

    private static string BasisText(PlacementSubskillIndicator item) =>
        item.Basis == "tasks"
            ? $"based on {item.Total} task{(item.Total == 1 ? "" : "s")}"
            : item.Total == 0 ? "no answered questions yet" : $"{item.Correct} of {item.Total} answered correctly";
}
